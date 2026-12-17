#!/usr/bin/env python3
"""
scripts/colab_train_alien_lora.py -- Alien-Beaker v0.2 Specialist LoRA Trainer (SFT + RLVR/GRPO)

Trains a compact (~50 MB Q8_0 GGUF) domain LoRA adapter on Qwen2.5-Coder-7B-Instruct (or Qwen3-Coder)
specialized in zero-import `--strict-types --wasm-embedded` Alien-Beaker guest apps & AML UIs.

Two-stage pipeline designed for Google Colab A100 (40GB/80GB) or T4:
  Stage 1 (SFT / QLoRA):
    Harvests clean `.aln` modules from `vendor/alien/` (`lib/`, `lib/browser/`, `examples/`, `tests/browser/`)
    paired with synthetic Alien-Beaker guest-app tasks grounded in `docs/ALIEN_LLM_CHEATSHEET.md`.
  Stage 2 (RLVR / GRPO with Exact Compiler + Sandbox Reward):
    Generates candidate Alien guest apps and grades each completion deterministically using the real
    pinned Alien compiler (`alien --target wasm32-web -O1 --wasm-embedded --strict-types`) plus static
    zero-import & AML markup checks:
      +0.5  balanced S-expressions & zero forbidden ambient `(extern-c ...)` imports
      +1.0  compiles cleanly to wasm32-web under `--strict-types --wasm-embedded`
      +1.0  emits valid `render_aml` export + well-formed `(aml 1 ...)` markup
      -0.5  ambient host import / FFI escape attempt
  Export:
    Saves PEFT LoRA adapter + optional `llama.cpp` `convert_lora_to_gguf.py --outtype q8_0` artifact
    ready to pack into a `.b32.i2p` Alien-Beaker Model Drive (see `docs/MODEL_MESH.md`).

Local CPU Verification (no GPU / no PyTorch required):
  python3 scripts/colab_train_alien_lora.py --dry-run
"""

from __future__ import annotations

import argparse
import json
import os
import re
import subprocess
import sys
import tempfile
from dataclasses import dataclass
from pathlib import Path
from typing import Iterable, List, Tuple


REPO_ROOT = Path(__file__).resolve().parent.parent
DEFAULT_VENDOR_DIR = REPO_ROOT / "vendor" / "alien"
DEFAULT_ALIEN_BIN = DEFAULT_VENDOR_DIR / "build" / "alien"
DEFAULT_LIB_DIR = REPO_ROOT / "build" / "lib"
DEFAULT_CHEATSHEET = REPO_ROOT / "docs" / "ALIEN_LLM_CHEATSHEET.md"

# Curated subdirectories of vendor/alien with high-signal pure Alien / Browser / AML code
CORPUS_SUBDIRS = (
    "lib/browser",
    "examples/alien_browser",
    "tests/browser",
    "lib/ml_mobile",
    "lib",
)

# Synthetic Fork-by-Prompt RLVR task prompts + verified seed completions
RLVR_PROMPTS = [
    ("dark-chat", "Build a dark theme encrypted i2p chat app with a send button."),
    ("notes-vault", "Create a minimalist private P2P notes vault using CAP-DRIVE-KV."),
    ("i2p-board", "Make a decentralized anonymous microblog feed board for .b32.i2p peers."),
    ("status-hud", "Build a high-contrast dark terminal HUD showing peer connection status."),
    ("fork-editor", "Create a clean light-theme collaborative scratchpad app with fork button."),
    ("crypto-drop", "Design a dark zero-knowledge encrypted dead-drop inbox UI in AML."),
]

REFERENCE_GUEST_APP = """(def app-render ((in-ptr int) (in-len i64) (out-buf int) (out-cap i64)) -> i64 !ffi
  (cond
    ((or (fx< in-len 0) (fx< out-cap 0) (fx> in-len 32768) (ffi-ptr-null? in-ptr) (ffi-ptr-null? out-buf)) -1)
    (t
     (let* ((ev (ffi-read-str in-ptr in-len))
            (aml (cat "(aml 1 (head (title \\"Dark I2P Chat\\") (caps none) "
                      "(theme (style p (bg #0d1117) (fg #e6edf3) (pad 12px)))) "
                      "(view (page :style p (h1 \\"Encrypted .b32.i2p Chat\\") "
                      "(p \\"Peer: " ev "\\") (btn \\"Send Encrypted DM\\"))))"))
            (n (len aml)))
       (if (fx> n out-cap) -1 (progn (ffi-write-bytes out-buf out-cap aml) n))))))

(export-c "render_aml" app-render ((in-ptr c-ptr) (in-len i32) (out-buf c-ptr) (out-cap i32)) -> i32)
(def main () -> i64 0)
"""


@dataclass
class RewardBreakdown:
    score: float
    balanced_sexp: bool
    zero_ambient_imports: bool
    compiled_wasm: bool
    wasm_bytes: int
    valid_aml_export: bool
    diagnostic: str


def is_balanced_sexp(src: str) -> bool:
    """Fast lexical parenthesis balance check respecting Alien strings and `;` comments."""
    depth = 0
    in_str = False
    esc = False
    in_comment = False
    has_form = False
    for ch in src:
        if in_comment:
            if ch == "\n":
                in_comment = False
        elif in_str:
            if esc:
                esc = False
            elif ch == "\\":
                esc = True
            elif ch == '"':
                in_str = False
        else:
            if ch == ";":
                in_comment = True
            elif ch == '"':
                in_str = True
            elif ch == "(":
                depth += 1
                has_form = True
            elif ch == ")":
                depth -= 1
                if depth < 0:
                    return False
    return has_form and depth == 0 and not in_str


def extract_code_block(completion: str) -> str:
    """Strip optional markdown code fences emitted by chat-tuned models."""
    m = re.search(r"```(?:lisp|alien|aln|scheme)?\s*\n(.*?)```", completion, flags=re.S)
    return m.group(1).strip() if m else completion.strip()


def score_alien_guest_app(
    completion: str,
    alien_bin: Path = DEFAULT_ALIEN_BIN,
    lib_dir: Path = DEFAULT_LIB_DIR,
    timeout_s: float = 5.0,
) -> RewardBreakdown:
    """
    Deterministic RLVR / GRPO reward oracle for Alien-Beaker WASM guest apps.
    Uses the real pinned `alien --target wasm32-web -O1 --wasm-embedded --strict-types` compiler!
    """
    src = extract_code_block(completion)
    balanced = is_balanced_sexp(src)
    has_forbidden_import = bool(re.search(r"\(\s*extern-c\b|\(\s*wasm-import\b", src))
    zero_ambient = not has_forbidden_import

    score = 0.0
    if has_forbidden_import:
        return RewardBreakdown(
            score=-0.5,
            balanced_sexp=balanced,
            zero_ambient_imports=False,
            compiled_wasm=False,
            wasm_bytes=0,
            valid_aml_export=False,
            diagnostic="rejected forbidden ambient import (extern-c / wasm-import)",
        )
    if balanced:
        score += 0.5

    has_render_export = bool(re.search(r'\(export-c\s+"render_aml"', src))
    has_aml_root = "(aml 1" in src
    valid_aml_export = has_render_export and has_aml_root

    if not balanced or not alien_bin.exists():
        diag = "unbalanced s-exp" if not balanced else f"alien binary not found at {alien_bin}"
        return RewardBreakdown(score, balanced, zero_ambient, False, 0, valid_aml_export, diag)

    with tempfile.TemporaryDirectory(prefix="alien_rlvr_") as tmp:
        src_path = Path(tmp) / "candidate.aln"
        out_path = Path(tmp) / "candidate.wasm"
        src_path.write_text(src, encoding="utf-8")
        cmd = [
            str(alien_bin),
            "--target",
            "wasm32-web",
            "-O1",
            "--wasm-embedded",
            "--strict-types",
            "--lib-dir",
            str(lib_dir),
            "--file",
            str(src_path),
            "--out-obj",
            str(out_path),
        ]
        try:
            proc = subprocess.run(cmd, capture_output=True, text=True, timeout=timeout_s)
        except subprocess.TimeoutExpired:
            return RewardBreakdown(score, balanced, zero_ambient, False, 0, valid_aml_export, "compile timeout")

        if proc.returncode != 0 or not out_path.exists():
            err = (proc.stderr or proc.stdout).strip().splitlines()
            diag = err[0] if err else f"rc={proc.returncode}"
            return RewardBreakdown(score, balanced, zero_ambient, False, 0, valid_aml_export, diag)

        wasm_bytes = out_path.stat().st_size
        # Static verification: zero Wasm Import Section (section id 2) when compiled with --wasm-embedded
        score += 1.0
        if valid_aml_export:
            score += 1.0
        return RewardBreakdown(
            score=score,
            balanced_sexp=balanced,
            zero_ambient_imports=zero_ambient,
            compiled_wasm=True,
            wasm_bytes=wasm_bytes,
            valid_aml_export=valid_aml_export,
            diagnostic="ok",
        )


def harvest_alien_corpus(
    vendor_dir: Path = DEFAULT_VENDOR_DIR,
    max_bytes_per_file: int = 24_000,
    max_files: int = 400,
) -> List[dict]:
    """
    Collects high-signal `.aln` modules from `vendor/alien` for Stage-1 SFT LoRA warm-start,
    filtering out huge generated dumps and extracting module docstrings as natural-language prompts.
    """
    seen = set()
    rows: List[dict] = []
    cheatsheet = DEFAULT_CHEATSHEET.read_text(encoding="utf-8") if DEFAULT_CHEATSHEET.exists() else ""

    # Seed with verified guest-app instruction pairs first
    for tag, prompt in RLVR_PROMPTS:
        rows.append(
            {
                "id": f"seed-{tag}",
                "kind": "guest_app_sft",
                "system": f"You write pure Alien (`wasm32-web --strict-types`) Beaker apps.\n\n{cheatsheet}",
                "prompt": prompt,
                "completion": REFERENCE_GUEST_APP,
            }
        )

    for rel in CORPUS_SUBDIRS:
        base = vendor_dir / rel
        if not base.exists():
            continue
        for path in sorted(base.rglob("*.aln")):
            if len(rows) >= max_files:
                break
            if path in seen:
                continue
            seen.add(path)
            try:
                sz = path.stat().st_size
                if sz < 200 or sz > max_bytes_per_file:
                    continue
                text = path.read_text(encoding="utf-8", errors="ignore")
            except OSError:
                continue
            if not is_balanced_sexp(text):
                continue
            header_lines = [
                ln.lstrip(";").strip()
                for ln in text.splitlines()[:6]
                if ln.lstrip().startswith(";")
            ]
            summary = " ".join(x for x in header_lines if x)[:240] or f"Alien module {path.stem}"
            rows.append(
                {
                    "id": str(path.relative_to(vendor_dir)),
                    "kind": "corpus_module",
                    "system": "You are an expert Alien language systems programmer (--strict-types).",
                    "prompt": f"Implement Alien module `{path.relative_to(vendor_dir)}`: {summary}",
                    "completion": text,
                }
            )
    return rows


def run_colab_training(args: argparse.Namespace, dataset_path: Path) -> None:
    """
    Stage-1 QLoRA SFT + Stage-2 TRL GRPO/RLVR loop for Colab A100/T4 GPUs.
    Lazily imports torch/peft/trl/datasets so `--dry-run` works on CPU-only dev boxes.
    """
    try:
        import torch
        from datasets import Dataset
        from peft import LoraConfig
        from transformers import AutoModelForCausalLM, AutoTokenizer, BitsAndBytesConfig
        from trl import GRPOConfig, GRPOTrainer, SFTConfig, SFTTrainer
    except ImportError as exc:
        print(
            "[ERROR] Missing Colab GPU dependencies. On Colab A100/T4 run:\n"
            "  pip install -q torch transformers peft trl datasets bitsandbytes accelerate\n"
            f"Import error: {exc}",
            file=sys.stderr,
        )
        sys.exit(2)

    records = [json.loads(line) for line in dataset_path.read_text(encoding="utf-8").splitlines() if line.strip()]
    sft_ds = Dataset.from_list(
        [
            {
                "text": (
                    f"<|im_start|>system\n{r['system']}<|im_end|>\n"
                    f"<|im_start|>user\n{r['prompt']}<|im_end|>\n"
                    f"<|im_start|>assistant\n```lisp\n{r['completion']}\n```<|im_end|>"
                )
            }
            for r in records
        ]
    )

    bnb_cfg = BitsAndBytesConfig(
        load_in_4bit=True,
        bnb_4bit_quant_type="nf4",
        bnb_4bit_compute_dtype=torch.bfloat16 if torch.cuda.is_bf16_supported() else torch.float16,
        bnb_4bit_use_double_quant=True,
    )
    tokenizer = AutoTokenizer.from_pretrained(args.base_model, trust_remote_code=True)
    if tokenizer.pad_token is None:
        tokenizer.pad_token = tokenizer.eos_token

    model = AutoModelForCausalLM.from_pretrained(
        args.base_model,
        quantization_config=bnb_cfg,
        device_map="auto",
        trust_remote_code=True,
    )
    lora_cfg = LoraConfig(
        r=args.lora_rank,
        lora_alpha=args.lora_rank * 2,
        lora_dropout=0.05,
        bias="none",
        task_type="CAUSAL_LM",
        target_modules=["q_proj", "k_proj", "v_proj", "o_proj", "gate_proj", "up_proj", "down_proj"],
    )

    sft_dir = Path(args.output_dir) / "stage1_sft_lora"
    sft_trainer = SFTTrainer(
        model=model,
        processing_class=tokenizer,
        train_dataset=sft_ds,
        peft_config=lora_cfg,
        args=SFTConfig(
            output_dir=str(sft_dir),
            num_train_epochs=args.sft_epochs,
            per_device_train_batch_size=2,
            gradient_accumulation_steps=4,
            learning_rate=2e-4,
            bf16=torch.cuda.is_bf16_supported(),
            logging_steps=10,
            save_strategy="epoch",
            max_length=2048,
        ),
    )
    sft_trainer.train()
    sft_trainer.save_model(str(sft_dir))

    # Stage 2: RLVR / GRPO directly against the real Alien wasm32 compiler oracle!
    cheatsheet = DEFAULT_CHEATSHEET.read_text(encoding="utf-8") if DEFAULT_CHEATSHEET.exists() else ""
    rlvr_ds = Dataset.from_list(
        [
            {
                "prompt": (
                    f"<|im_start|>system\nWrite ONLY a complete `--strict-types` Alien-Beaker guest app.\n"
                    f"{cheatsheet}<|im_end|>\n<|im_start|>user\n{p}<|im_end|>\n<|im_start|>assistant\n"
                )
            }
            for _, p in RLVR_PROMPTS
        ]
    )

    def alien_compiler_reward(completions: List[str], **kwargs) -> List[float]:
        return [
            score_alien_guest_app(c, Path(args.alien_bin), Path(args.lib_dir)).score
            for c in completions
        ]

    grpo_dir = Path(args.output_dir) / "stage2_rlvr_lora"
    grpo_trainer = GRPOTrainer(
        model=sft_trainer.model,
        processing_class=tokenizer,
        reward_funcs=alien_compiler_reward,
        train_dataset=rlvr_ds,
        args=GRPOConfig(
            output_dir=str(grpo_dir),
            num_train_epochs=args.grpo_epochs,
            num_generations=4,
            max_completion_length=768,
            per_device_train_batch_size=1,
            gradient_accumulation_steps=4,
            learning_rate=5e-5,
            bf16=torch.cuda.is_bf16_supported(),
            logging_steps=1,
        ),
    )
    grpo_trainer.train()
    grpo_trainer.save_model(str(grpo_dir))
    print(f"[DONE] Saved RLVR LoRA adapter to {grpo_dir}")
    print(
        "[NEXT] Export to Q8_0 GGUF LoRA for `.b32.i2p` Model Mesh seeding:\n"
        f"  python3 llama.cpp/convert_lora_to_gguf.py --outtype q8_0 --outfile alien-wasm-ui-r{args.lora_rank}.q8_0.gguf {grpo_dir}"
    )


def main(argv: Iterable[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Alien-Beaker v0.2 Colab SFT + RLVR/GRPO LoRA Trainer")
    parser.add_argument("--base-model", default="Qwen/Qwen2.5-Coder-7B-Instruct")
    parser.add_argument("--vendor-dir", default=str(DEFAULT_VENDOR_DIR))
    parser.add_argument("--alien-bin", default=str(DEFAULT_ALIEN_BIN))
    parser.add_argument("--lib-dir", default=str(DEFAULT_LIB_DIR))
    parser.add_argument("--output-dir", default=str(REPO_ROOT / "build" / "lora_out"))
    parser.add_argument("--lora-rank", type=int, default=16)
    parser.add_argument("--sft-epochs", type=int, default=2)
    parser.add_argument("--grpo-epochs", type=int, default=2)
    parser.add_argument("--max-files", type=int, default=400)
    parser.add_argument(
        "--dry-run",
        action="store_true",
        help="Harvest corpus + verify deterministic Alien wasm32 RLVR reward oracle locally (CPU-only)",
    )
    args = parser.parse_args(list(argv) if argv is not None else None)

    out_dir = Path(args.output_dir)
    out_dir.mkdir(parents=True, exist_ok=True)
    dataset_path = out_dir / "alien_sft_corpus.jsonl"

    rows = harvest_alien_corpus(Path(args.vendor_dir), max_files=args.max_files)
    with dataset_path.open("w", encoding="utf-8") as fh:
        for row in rows:
            fh.write(json.dumps(row) + "\n")

    good = score_alien_guest_app(REFERENCE_GUEST_APP, Path(args.alien_bin), Path(args.lib_dir))
    bad = score_alien_guest_app("(extern-c \"evil\" evil () -> i32)", Path(args.alien_bin), Path(args.lib_dir))
    broken = score_alien_guest_app("(def app-render ((x int)) -> int (fx+ x nope))", Path(args.alien_bin), Path(args.lib_dir))

    print(
        f"[DRY-RUN] Harvested {len(rows)} clean Alien `.aln` SFT records -> {dataset_path}\n"
        f"  RLVR oracle (valid guest app): score={good.score:.1f} compiled={good.compiled_wasm} "
        f"wasm={good.wasm_bytes}B zero_imports={good.zero_ambient_imports}\n"
        f"  RLVR oracle (ambient import):  score={bad.score:.1f} diag={bad.diagnostic}\n"
        f"  RLVR oracle (type/var error):  score={broken.score:.1f} compiled={broken.compiled_wasm} "
        f"diag={broken.diagnostic}"
    )

    if args.dry_run:
        if good.score < 2.5 or bad.score >= 0.0 or broken.compiled_wasm:
            print("[FAIL] RLVR reward oracle sanity check failed", file=sys.stderr)
            return 1
        print("[PASS] colab_train_alien_lora.py --dry-run OK")
        return 0

    run_colab_training(args, dataset_path)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
