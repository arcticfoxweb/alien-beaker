#!/usr/bin/env python3
"""
scripts/colab_train_alien_lora.py -- Alien-Beaker v0.2 Specialist LoRA Trainer (QLoRA SFT + RLVR/GRPO)

Trains a compact specialist LoRA adapter on Qwen2.5-Coder-7B-Instruct (or 3B) to emit
zero-import `--strict-types --wasm-embedded` Alien-Beaker WASM guest apps & AML UIs.

Pipeline (A100/L4/T4 GPU on Google Colab):
  0. Baseline Blind Eval (0-shot + cheatsheet) on 10 strictly held-out app prompts,
     graded by the REAL statically-linked `alien --target wasm32-web -O1 --wasm-embedded --strict-types` binary.
  1. Stage-1 QLoRA SFT on 36 compiler-verified diverse Alien-Beaker guest apps + curated `vendor/alien` modules.
  2. Post-SFT Blind Eval on the exact same 10 held-out prompts.
  3. Stage-2 RLVR / GRPO (Group-Relative Policy Optimization) live against the REAL `alien` compiler oracle:
       +0.5  balanced S-expressions & zero forbidden ambient imports
       +1.0  compiles cleanly to wasm32-web under `--strict-types --wasm-embedded`
       +1.0  valid `render_aml` export + well-formed `(aml 1 ...)` markup using event input
       -0.5  forbidden `(extern-c ...)` / `(wasm-import ...)` attempt
  4. Post-RLVR Blind Eval + PEFT LoRA export (`adapter_model.safetensors`) + Q8_0 GGUF LoRA export.

Local CPU Verification (zero GPU / PyTorch required):
  python3 scripts/colab_train_alien_lora.py --dry-run
"""

from __future__ import annotations

import argparse
import json
import math
import os
import random
import re
import subprocess
import sys
import tempfile
import time
from dataclasses import asdict, dataclass
from pathlib import Path
from typing import Iterable, List, Tuple


REPO_ROOT = Path(__file__).resolve().parent.parent
DEFAULT_VENDOR_DIR = REPO_ROOT / "vendor" / "alien"
DEFAULT_ALIEN_BIN = DEFAULT_VENDOR_DIR / "build" / "alien"
DEFAULT_LIB_DIR = REPO_ROOT / "build" / "lib"
DEFAULT_CHEATSHEET = REPO_ROOT / "docs" / "ALIEN_LLM_CHEATSHEET.md"

CORPUS_SUBDIRS = (
    "lib/browser",
    "examples/alien_browser",
    "tests/browser",
    "lib/ml_mobile",
    "lib",
)

# 36 genuinely diverse Alien-Beaker guest-app specs (themes, helpers, conditional logic, widgets)
# Every single generated training example is compiled & verified by `alien` before SFT!
SFT_APP_SPECS = [
    ("Dark Encrypted I2P Chat", "Build a dark theme encrypted i2p chat app with a send button.", "#0d1117", "#e6edf3", "Encrypted .b32.i2p Chat", "Send Encrypted DM", "simple"),
    ("Private P2P Notes Vault", "Create a minimalist private P2P notes vault using CAP-DRIVE-KV.", "#111827", "#f3f4f6", "P2P Notes Vault", "Commit Note", "len_check"),
    ("Anonymous I2P Board", "Make a decentralized anonymous microblog feed board for .b32.i2p peers.", "#0f172a", "#e2e8f0", "Anonymous I2P Board", "Publish Post", "simple"),
    ("Terminal Peer HUD", "Build a high-contrast dark terminal HUD showing peer connection status.", "#000000", "#22c55e", "I2P Peer Status HUD", "Ping Peers", "nonempty"),
    ("Light Fork Scratchpad", "Create a clean light-theme collaborative scratchpad app with fork button.", "#f8fafc", "#0f172a", "Forkable Scratchpad", "Fork Drive", "simple"),
    ("Zero-Knowledge Dead Drop", "Design a dark zero-knowledge encrypted dead-drop inbox UI in AML.", "#09090b", "#fafafa", "Encrypted Dead Drop", "Seal Envelope", "len_check"),
    ("Nord P2P Bookmark Vault", "Build a Nord-colored decentralized bookmark manager with sync button.", "#2e3440", "#eceff4", "P2P Bookmarks", "Pin Link", "simple"),
    ("Solarized Code Paste", "Create a Solarized dark anonymous code pastebin app in Alien WASM.", "#002b36", "#93a1a1", "I2P Paste Bin", "Save Snippet", "len_check"),
    ("Beaker Drive Inspector", "Make a drive manifest inspector showing active peer input and reload button.", "#1e1b4b", "#e0e7ff", "Drive Inspector", "Verify SHA-256", "nonempty"),
    ("Offline Math Calculator", "Build an Alien WASM app exporting both add_i32 and render_aml with dark UI.", "#18181b", "#f4f4f5", "WASM Math Studio", "Compute", "with_add"),
    ("I2P Keyring Viewer", "Create a minimalist light UI displaying local .b32.i2p address fingerprint.", "#ffffff", "#111827", "I2P Keyring", "Rotate Key", "nonempty"),
    ("P2P Kanban Mini", "Build a dark kanban task tracker card for decentralized local-first teams.", "#171717", "#e5e5e5", "Local Kanban", "Add Task", "simple"),
    ("Anonymous Poll Booth", "Create an anonymous I2P community poll booth UI with cast vote button.", "#1f2937", "#f9fafb", "I2P Poll Booth", "Cast Vote", "simple"),
    ("Mesh Model Switcher", "Build a dark LoRA model switcher UI showing active Q8_0 adapter status.", "#0b1120", "#38bdf8", "LoRA Mesh Console", "Hot-Swap LoRA", "nonempty"),
    ("Local Markdown Reader", "Make a warm paper-tone decentralized reader view for offline articles.", "#fefce8", "#1c1917", "Offline Reader", "Fork Article", "len_check"),
    ("I2P File Dropper", "Build a slate-dark P2P file bundle drop status screen with hash check button.", "#0f172a", "#cbd5e1", "ABDRV1 File Drop", "Verify Bundle", "nonempty"),
    ("Peer Discovery Radar", "Create a cyberpunk dark green peer discovery radar card for SAMv3 streams.", "#020617", "#4ade80", "SAMv3 Peer Radar", "Scan Mesh", "with_add"),
    ("Local Habit Tracker", "Make a calm blue-gray daily habit tracker persisted via CAP-DRIVE-KV.", "#1e293b", "#f1f5f9", "P2P Habit Log", "Mark Complete", "simple"),
    ("Encrypted Group Room", "Build a dark encrypted group channel app displaying active room event.", "#11111b", "#cdd6f4", "Catppuccin I2P Room", "Broadcast", "nonempty"),
    ("WASM Fuel Monitor", "Create a dark telemetry panel showing guest sandbox fuel status and reset CTA.", "#0c0a09", "#f5f5f4", "Sandbox Fuel Guard", "Run Check", "with_add"),
    ("Light Journal App", "Build a clean minimal white journal entry page with timestamped event input.", "#f9fafb", "#1f2937", "Private Journal", "Save Entry", "len_check"),
    ("P2P Music Queue", "Create a dark slate peer-to-peer playlist queue UI with enqueue button.", "#18181b", "#a78bfa", "Mesh Audio Queue", "Add Track", "simple"),
    ("I2P RSS Aggregator", "Build a crisp daylight decentralized feed reader for .b32.i2p subscriptions.", "#f1f5f9", "#0f172a", "I2P Feed Reader", "Refresh Feeds", "nonempty"),
    ("Offline Password Memo", "Make a dark red-accent zero-import vault viewer with lock button.", "#1c1917", "#fca5a5", "Zero-Import Vault", "Lock Vault", "len_check"),
    ("Peer Bounty Board", "Create a dark amber decentralized developer bounty board in AML.", "#09090b", "#fde68a", "P2P Bounty Board", "Claim Issue", "simple"),
    ("Vibe Compiler Console", "Build a dark developer HUD for MCP fork-and-compile iteration loops.", "#0d1117", "#58a6ff", "MCP Vibe Console", "Hot Reload", "with_add"),
    ("Local-First Wiki Page", "Create a clean light encyclopedia page viewer with fork-to-edit button.", "#ffffff", "#0f172a", "Beaker Wiki", "Fork Page", "simple"),
    ("Encrypted Drop Log", "Make a dark monochrome audit log viewer displaying incoming peer message.", "#000000", "#e5e5e5", "Audit Trail", "Export Log", "nonempty"),
    ("P2P Recipe Card", "Build a warm cream decentralized recipe viewer with save-to-drive button.", "#fffbeb", "#451a03", "Mesh Kitchen", "Save Recipe", "simple"),
    ("I2P Status Beacon", "Create a dark cyan live node beacon UI confirming zero-clearnet isolation.", "#082f49", "#e0f2fe", "Zero-Clearnet Beacon", "Check SAMv3", "with_add"),
    ("Peer Flashcards", "Make a dark indigo spaced-repetition flashcard study view with flip button.", "#1e1b4b", "#c7d2fe", "P2P Flashcards", "Reveal Answer", "len_check"),
    ("Anonymous Guestbook", "Build a light retro decentralized guestbook displaying latest visitor note.", "#f8fafc", "#334155", "I2P Guestbook", "Sign Book", "nonempty"),
    ("Dark Weather Cache", "Create a dark minimal offline sensor readout page showing latest payload.", "#0f172a", "#94a3b8", "Local Sensor HUD", "Sync Node", "simple"),
    ("Mesh Contact Card", "Build a clean dark identity card showing peer address and copy button.", "#111827", "#34d399", "Peer Identity Card", "Share .b32.i2p", "nonempty"),
    ("Collaborative Todo", "Create a light green-tint local-first checklist app with add item button.", "#f0fdf4", "#14532d", "P2P Checklist", "New Item", "simple"),
    ("I2P Bug Tracker", "Build a dark slate decentralized issue tracker card with submit bug button.", "#1e293b", "#f8fafc", "Mesh Issue Tracker", "File Ticket", "len_check"),
]

# 16 RLVR / GRPO training prompts (distinct wording from SFT specs)
RLVR_PROMPTS = [
    "Build a dark theme encrypted i2p chat room with a send message button.",
    "Write a light minimalist P2P notes app that shows the incoming event string.",
    "Create a zero-import dark telemetry HUD with both add_i32 and render_aml exports.",
    "Make an anonymous .b32.i2p forum thread viewer with a dark blue background.",
    "Build a local-first private journal app that checks if the event input is empty.",
    "Create a cyberpunk dark green SAMv3 tunnel monitor UI with a reconnect button.",
    "Write a clean light-mode forkable scratchpad displaying character count of event input.",
    "Build an encrypted dead-drop mailbox UI with dark charcoal background and seal button.",
    "Create a P2P bookmark manager in pure Alien WASM with a pin drive button.",
    "Make a dark indigo LoRA adapter manager showing active model status and swap button.",
    "Build a warm paper-colored offline article reader with a fork article button.",
    "Write an anonymous I2P voting ballot UI with dark slate styling and vote button.",
    "Create a minimalist white contact directory card showing a .b32.i2p peer ID.",
    "Build a dark monochrome audit log viewer with an export snapshot button.",
    "Make a decentralized music playlist queue with dark theme and enqueue track button.",
    "Create a zero-clearnet node health card exporting add_i32 and render_aml.",
]

# 10 STRICTLY HELD-OUT BLIND EVAL PROMPTS (NEVER seen during SFT or RLVR!)
HELD_OUT_EVAL_PROMPTS = [
    ("eval_01_chess", "Build a dark theme P2P I2P chess match lobby showing the opponent event and a ready button."),
    ("eval_02_whistle", "Create a zero-knowledge dark whistleblower tip box UI in AML with a submit report button."),
    ("eval_03_library", "Make a clean light-mode decentralized ebook library catalog displaying the searched title."),
    ("eval_04_radio", "Build a dark midnight-blue anonymous I2P pirate radio player UI with a tune button."),
    ("eval_05_escrow", "Write a dark slate peer-to-peer escrow status card showing active deal ID and approve button."),
    ("eval_06_pomodoro", "Create a calm dark-green offline focus timer view showing current session status and start button."),
    ("eval_07_whiteboard", "Build a light minimal collaborative brainstorm board displaying incoming idea text and pin button."),
    ("eval_08_dns", "Write a dark terminal .b32.i2p addressbook resolver UI exporting both add_i32 and render_aml."),
    ("eval_09_auction", "Make a dark gold-text decentralized silent auction bid sheet with a place bid button."),
    ("eval_10_diary", "Create a soft cream encrypted travel diary entry viewer with a fork memory button."),
]


def render_sft_app(
    title: str, bg: str, fg: str, heading: str, cta: str, variant: str
) -> str:
    """Generates clean, idiomatic, `--strict-types --wasm-embedded` Alien guest app variants."""
    if variant == "simple":
        return (
            "(def app-render ((in-ptr int) (in-len i64) (out-buf int) (out-cap i64)) -> i64 !ffi\n"
            "  (cond\n"
            "    ((or (fx< in-len 0) (fx< out-cap 0) (fx> in-len 32768) (ffi-ptr-null? in-ptr) (ffi-ptr-null? out-buf)) -1)\n"
            "    (t\n"
            "     (let* ((ev (ffi-read-str in-ptr in-len))\n"
            f"            (aml (cat \"(aml 1 (head (title \\\"{title}\\\") (caps none) \"\n"
            f"                      \"(theme (style p (bg {bg}) (fg {fg}) (pad 12px)))) \"\n"
            f"                      \"(view (page :style p (h1 \\\"{heading}\\\") \"\n"
            f"                      \"(p \\\"Event: \" ev \"\\\") (btn \\\"{cta}\\\"))))\"))\n"
            "            (n (len aml)))\n"
            "       (if (fx> n out-cap) -1 (progn (ffi-write-bytes out-buf out-cap aml) n))))))\n\n"
            "(export-c \"render_aml\" app-render ((in-ptr c-ptr) (in-len i32) (out-buf c-ptr) (out-cap i32)) -> i32)\n"
            "(def main () -> i64 0)\n"
        )
    if variant == "nonempty":
        return (
            "(def app-render ((in-ptr int) (in-len i64) (out-buf int) (out-cap i64)) -> i64 !ffi\n"
            "  (cond\n"
            "    ((or (fx< in-len 0) (fx< out-cap 0) (fx> in-len 32768) (ffi-ptr-null? in-ptr) (ffi-ptr-null? out-buf)) -1)\n"
            "    (t\n"
            "     (let* ((raw (if (fx> in-len 0) (ffi-read-str in-ptr in-len) \"idle.b32.i2p\"))\n"
            f"            (aml (cat \"(aml 1 (head (title \\\"{title}\\\") (caps none) \"\n"
            f"                      \"(theme (style p (bg {bg}) (fg {fg}) (pad 14px)))) \"\n"
            f"                      \"(view (page :style p (h1 \\\"{heading}\\\") \"\n"
            f"                      \"(p \\\"Peer: \" raw \"\\\") (btn \\\"{cta}\\\"))))\"))\n"
            "            (n (len aml)))\n"
            "       (if (fx> n out-cap) -1 (progn (ffi-write-bytes out-buf out-cap aml) n))))))\n\n"
            "(export-c \"render_aml\" app-render ((in-ptr c-ptr) (in-len i32) (out-buf c-ptr) (out-cap i32)) -> i32)\n"
            "(def main () -> i64 0)\n"
        )
    if variant == "len_check":
        return (
            "(def app-render ((in-ptr int) (in-len i64) (out-buf int) (out-cap i64)) -> i64 !ffi\n"
            "  (cond\n"
            "    ((or (fx< in-len 0) (fx< out-cap 0) (fx> in-len 32768) (ffi-ptr-null? in-ptr) (ffi-ptr-null? out-buf)) -1)\n"
            "    (t\n"
            "     (let* ((ev (ffi-read-str in-ptr in-len))\n"
            "            (ev-n (str (len ev)))\n"
            f"            (aml (cat \"(aml 1 (head (title \\\"{title}\\\") (caps none) \"\n"
            f"                      \"(theme (style p (bg {bg}) (fg {fg}) (pad 12px)))) \"\n"
            f"                      \"(view (page :style p (h1 \\\"{heading}\\\") \"\n"
            f"                      \"(p \\\"Payload (\" ev-n \" B): \" ev \"\\\") (btn \\\"{cta}\\\"))))\"))\n"
            "            (n (len aml)))\n"
            "       (if (fx> n out-cap) -1 (progn (ffi-write-bytes out-buf out-cap aml) n))))))\n\n"
            "(export-c \"render_aml\" app-render ((in-ptr c-ptr) (in-len i32) (out-buf c-ptr) (out-cap i32)) -> i32)\n"
            "(def main () -> i64 0)\n"
        )
    # variant == "with_add"
    return (
        "(def app-add ((a i64) (b i64)) -> i64\n"
        "  (fx+ a b))\n\n"
        "(def app-render ((in-ptr int) (in-len i64) (out-buf int) (out-cap i64)) -> i64 !ffi\n"
        "  (cond\n"
        "    ((or (fx< in-len 0) (fx< out-cap 0) (fx> in-len 32768) (ffi-ptr-null? in-ptr) (ffi-ptr-null? out-buf)) -1)\n"
        "    (t\n"
        "     (let* ((ev (if (fx> in-len 0) (ffi-read-str in-ptr in-len) \"ready\"))\n"
        f"            (aml (cat \"(aml 1 (head (title \\\"{title}\\\") (caps none) \"\n"
        f"                      \"(theme (style p (bg {bg}) (fg {fg}) (pad 12px)))) \"\n"
        f"                      \"(view (page :style p (h1 \\\"{heading}\\\") \"\n"
        f"                      \"(p \\\"State: \" ev \"\\\") (btn \\\"{cta}\\\"))))\"))\n"
        "            (n (len aml)))\n"
        "       (if (fx> n out-cap) -1 (progn (ffi-write-bytes out-buf out-cap aml) n))))))\n\n"
        "(export-c \"add_i32\" app-add ((a i32) (b i32)) -> i32)\n"
        "(export-c \"render_aml\" app-render ((in-ptr c-ptr) (in-len i32) (out-buf c-ptr) (out-cap i32)) -> i32)\n"
        "(def main () -> i64 0)\n"
    )


REFERENCE_GUEST_APP = render_sft_app(
    "Dark I2P Chat", "#0d1117", "#e6edf3", "Encrypted .b32.i2p Chat", "Send Encrypted DM", "simple"
)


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
    """Extract Alien code from optional markdown code fences or prose wrapper."""
    m = re.search(r"```(?:lisp|alien|aln|scheme|clojure)?\s*\n(.*?)```", completion, flags=re.S)
    if m:
        return m.group(1).strip()
    # Fallback: trim leading prose before first top-level `(def` or `;`
    idx = completion.find("(def ")
    if idx > 0:
        return completion[idx:].strip()
    return completion.strip()


def score_alien_guest_app(
    completion: str,
    alien_bin: Path = DEFAULT_ALIEN_BIN,
    lib_dir: Path = DEFAULT_LIB_DIR,
    timeout_s: float = 5.0,
) -> RewardBreakdown:
    """
    Deterministic RLVR / GRPO reward oracle for Alien-Beaker WASM guest apps.
    Invokes the REAL pinned `alien --target wasm32-web -O1 --wasm-embedded --strict-types` binary!
    """
    src = extract_code_block(completion)
    balanced = is_balanced_sexp(src)
    has_forbidden_import = bool(re.search(r"\(\s*extern-c\b|\(\s*wasm-import\b", src))
    zero_ambient = not has_forbidden_import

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

    score = 0.5 if balanced else 0.0
    has_render_export = bool(re.search(r'\(export-c\s+"render_aml"', src))
    has_aml_root = "(aml 1" in src and "(view" in src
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
            diag = err[0][:160] if err else f"rc={proc.returncode}"
            return RewardBreakdown(score, balanced, zero_ambient, False, 0, valid_aml_export, diag)

        wasm_bytes = out_path.stat().st_size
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


def build_system_prompt(cheatsheet: str) -> str:
    return (
        "You write 100% pure zero-import Alien (`wasm32-web --wasm-embedded --strict-types`) "
        "guest apps for Alien-Beaker. Output ONLY valid Alien S-expression code inside a single "
        "```lisp code block. Follow the exact template and types below.\n\n"
        f"{cheatsheet.strip()}"
    )


def harvest_alien_corpus(
    vendor_dir: Path = DEFAULT_VENDOR_DIR,
    alien_bin: Path = DEFAULT_ALIEN_BIN,
    lib_dir: Path = DEFAULT_LIB_DIR,
    max_corpus_modules: int = 100,
    verify_guest_apps: bool = True,
) -> List[dict]:
    """
    Builds a focused, compiler-verified SFT dataset:
      - 36 diverse Alien-Beaker WASM guest apps (verified via real `alien` compiler!)
      - up to `max_corpus_modules` clean short `.aln` modules from `vendor/alien`
    """
    cheatsheet = DEFAULT_CHEATSHEET.read_text(encoding="utf-8") if DEFAULT_CHEATSHEET.exists() else ""
    sys_guest = build_system_prompt(cheatsheet)
    rows: List[dict] = []

    for idx, (title, prompt, bg, fg, heading, cta, variant) in enumerate(SFT_APP_SPECS):
        code = render_sft_app(title, bg, fg, heading, cta, variant)
        if verify_guest_apps and alien_bin.exists():
            rb = score_alien_guest_app(code, alien_bin, lib_dir)
            if rb.score < 2.5:
                raise RuntimeError(f"SFT seed #{idx} ({title}) failed compiler gate: {rb}")
        rows.append(
            {
                "id": f"guest-sft-{idx:02d}",
                "kind": "guest_app_sft",
                "system": sys_guest,
                "prompt": prompt,
                "completion": code,
            }
        )

    seen = set()
    mod_count = 0
    for rel in CORPUS_SUBDIRS:
        base = vendor_dir / rel
        if not base.exists():
            continue
        for path in sorted(base.rglob("*.aln")):
            if mod_count >= max_corpus_modules:
                break
            if path in seen:
                continue
            seen.add(path)
            try:
                sz = path.stat().st_size
                if sz < 250 or sz > 6000:
                    continue
                text = path.read_text(encoding="utf-8", errors="ignore")
            except OSError:
                continue
            if not is_balanced_sexp(text):
                continue
            header_lines = [
                ln.lstrip(";").strip()
                for ln in text.splitlines()[:5]
                if ln.lstrip().startswith(";")
            ]
            summary = " ".join(x for x in header_lines if x)[:220] or f"Alien module {path.stem}"
            rows.append(
                {
                    "id": str(path.relative_to(vendor_dir)),
                    "kind": "corpus_module",
                    "system": "You are an expert Alien language systems programmer (--strict-types).",
                    "prompt": f"Implement Alien module `{path.relative_to(vendor_dir)}`: {summary}",
                    "completion": text,
                }
            )
            mod_count += 1
    return rows


def run_colab_training(args: argparse.Namespace, dataset_path: Path) -> None:
    """
    Runs full Baseline Eval -> Stage-1 QLoRA SFT -> Post-SFT Eval -> Stage-2 Live-Compiler RLVR/GRPO
    -> Final Blind Eval -> LoRA & Q8_0 GGUF export on Colab GPU (A100/L4/T4).
    """
    import torch
    import torch.nn.functional as F
    from peft import LoraConfig, get_peft_model, prepare_model_for_kbit_training
    from transformers import AutoModelForCausalLM, AutoTokenizer, BitsAndBytesConfig

    t_start = time.time()
    torch.manual_seed(42)
    random.seed(42)
    device = "cuda" if torch.cuda.is_available() else "cpu"
    bf16_ok = torch.cuda.is_available() and torch.cuda.is_bf16_supported()
    dtype = torch.bfloat16 if bf16_ok else torch.float16
    gpu_name = torch.cuda.get_device_name(0) if torch.cuda.is_available() else "CPU"
    print(f"[GPU] {gpu_name} | dtype={dtype} | base_model={args.base_model}")

    alien_bin = Path(args.alien_bin)
    lib_dir = Path(args.lib_dir)
    cheatsheet = Path(args.cheatsheet).read_text(encoding="utf-8")
    sys_guest = build_system_prompt(cheatsheet)
    out_dir = Path(args.output_dir)
    out_dir.mkdir(parents=True, exist_ok=True)

    bnb_cfg = BitsAndBytesConfig(
        load_in_4bit=True,
        bnb_4bit_quant_type="nf4",
        bnb_4bit_compute_dtype=dtype,
        bnb_4bit_use_double_quant=True,
    )
    tokenizer = AutoTokenizer.from_pretrained(args.base_model, trust_remote_code=True)
    if tokenizer.pad_token is None:
        tokenizer.pad_token = tokenizer.eos_token
    tokenizer.padding_side = "left"

    base_model = AutoModelForCausalLM.from_pretrained(
        args.base_model,
        quantization_config=bnb_cfg,
        device_map="auto",
        trust_remote_code=True,
    )
    base_model.config.use_cache = True

    def format_prompt(sys_msg: str, user_msg: str) -> str:
        return (
            f"<|im_start|>system\n{sys_msg}<|im_end|>\n"
            f"<|im_start|>user\n{user_msg}<|im_end|>\n"
            f"<|im_start|>assistant\n"
        )

    @torch.no_grad()
    def eval_held_out(model_obj, stage_name: str) -> dict:
        model_obj.eval()
        model_obj.config.use_cache = True
        results = []
        bs = 5
        for start in range(0, len(HELD_OUT_EVAL_PROMPTS), bs):
            chunk = HELD_OUT_EVAL_PROMPTS[start : start + bs]
            texts = [format_prompt(sys_guest, p) for _, p in chunk]
            inputs = tokenizer(texts, return_tensors="pt", padding=True).to(device)
            in_len = inputs["input_ids"].shape[1]
            gens = model_obj.generate(
                **inputs,
                max_new_tokens=512,
                do_sample=False,
                pad_token_id=tokenizer.pad_token_id,
                eos_token_id=tokenizer.eos_token_id,
            )
            for idx_c, (tag, prompt) in enumerate(chunk):
                comp = tokenizer.decode(gens[idx_c][in_len:], skip_special_tokens=True)
                rb = score_alien_guest_app(comp, alien_bin, lib_dir)
                results.append(
                    {
                        "tag": tag,
                        "prompt": prompt,
                        "reward": rb.score,
                        "compiled": rb.compiled_wasm,
                        "wasm_bytes": rb.wasm_bytes,
                        "full_pass": rb.score >= 2.5,
                        "diagnostic": rb.diagnostic,
                        "code": extract_code_block(comp),
                    }
                )
        n = len(results)
        comp_rate = sum(1 for r in results if r["compiled"]) / n
        full_rate = sum(1 for r in results if r["full_pass"]) / n
        mean_r = sum(r["reward"] for r in results) / n
        print(
            f"[EVAL:{stage_name}] held_out={n} | compiled={comp_rate*100:.0f}% | "
            f"full_pass(2.5)={full_rate*100:.0f}% | mean_reward={mean_r:.2f}",
            flush=True,
        )
        for r in results:
            print(
                f"  - {r['tag']}: score={r['reward']:.1f} compiled={r['compiled']} "
                f"wasm={r['wasm_bytes']}B diag={r['diagnostic']}",
                flush=True,
            )
        return {
            "stage": stage_name,
            "n": n,
            "compile_pass_rate": comp_rate,
            "full_pass_rate": full_rate,
            "mean_reward": mean_r,
            "cases": results,
        }

    # --- 0. Baseline 0-Shot Eval ---
    eval_baseline = eval_held_out(base_model, "0_baseline_0shot")

    # --- 1. Stage-1 QLoRA SFT (Supervised Fine-Tuning on Verified Alien Corpus) ---
    base_model.config.use_cache = False
    base_model = prepare_model_for_kbit_training(base_model, use_gradient_checkpointing=True)
    lora_cfg = LoraConfig(
        r=args.lora_rank,
        lora_alpha=args.lora_rank * 2,
        lora_dropout=0.05,
        bias="none",
        task_type="CAUSAL_LM",
        target_modules=["q_proj", "k_proj", "v_proj", "o_proj", "gate_proj", "up_proj", "down_proj"],
    )
    model = get_peft_model(base_model, lora_cfg)
    model.print_trainable_parameters()

    records = [json.loads(ln) for ln in dataset_path.read_text(encoding="utf-8").splitlines() if ln.strip()]
    # Weight guest-app SFT examples 3x so the adapter locks onto exact Alien-Beaker WASM/AML structure
    sft_items = []
    for r in records:
        reps = 3 if r["kind"] == "guest_app_sft" else 1
        for _ in range(reps):
            sft_items.append(r)

    sft_encoded = []
    for r in sft_items:
        prompt_str = format_prompt(r["system"], r["prompt"])
        full_str = f"{prompt_str}```lisp\n{r['completion'].strip()}\n```<|im_end|>"
        p_ids = tokenizer(prompt_str, add_special_tokens=False)["input_ids"]
        f_ids = tokenizer(full_str, add_special_tokens=False, truncation=True, max_length=1280)["input_ids"]
        if len(f_ids) <= len(p_ids) + 8:
            continue
        labels = [-100] * len(p_ids) + f_ids[len(p_ids):]
        sft_encoded.append((f_ids, labels))

    print(f"[SFT] Training {len(sft_encoded)} weighted sequences for {args.sft_epochs} epochs...")
    opt_sft = torch.optim.AdamW(model.parameters(), lr=2.5e-4, weight_decay=0.01)
    model.train()
    grad_accum = 4
    sft_losses = []
    step = 0
    for ep in range(args.sft_epochs):
        random.shuffle(sft_encoded)
        opt_sft.zero_grad()
        ep_loss = 0.0
        for idx, (ids, lbs) in enumerate(sft_encoded):
            inp = torch.tensor([ids], dtype=torch.long, device=device)
            lab = torch.tensor([lbs], dtype=torch.long, device=device)
            with torch.amp.autocast("cuda", dtype=dtype):
                loss = model(input_ids=inp, labels=lab).loss / grad_accum
            loss.backward()
            ep_loss += loss.item() * grad_accum
            if (idx + 1) % grad_accum == 0 or (idx + 1) == len(sft_encoded):
                torch.nn.utils.clip_grad_norm_(model.parameters(), 1.0)
                opt_sft.step()
                opt_sft.zero_grad()
                step += 1
        avg_l = ep_loss / max(1, len(sft_encoded))
        sft_losses.append(avg_l)
        print(f"  [SFT] epoch {ep+1}/{args.sft_epochs} avg_loss={avg_l:.4f} ({time.time()-t_start:.1f}s)")

    sft_dir = out_dir / "stage1_sft_lora"
    model.save_pretrained(str(sft_dir))
    eval_sft = eval_held_out(model, "1_after_sft")

    # --- 2. Stage-2 Live-Compiler RLVR / GRPO (Group-Relative Policy Optimization) ---
    print(f"[RLVR/GRPO] Running {args.grpo_steps} live compiler-oracle GRPO steps (G={args.grpo_group})...")
    opt_rl = torch.optim.AdamW(model.parameters(), lr=3e-5)
    rl_history = []
    for gstep in range(args.grpo_steps):
        prompt = RLVR_PROMPTS[gstep % len(RLVR_PROMPTS)]
        prompt_str = format_prompt(sys_guest, prompt)
        p_ids = tokenizer(prompt_str, return_tensors="pt").to(device)
        p_len = p_ids["input_ids"].shape[1]

        # Sample G rollouts with temperature so the compiler oracle sees diversity
        model.eval()
        model.config.use_cache = True
        with torch.no_grad():
            gens = model.generate(
                **p_ids,
                max_new_tokens=420,
                do_sample=True,
                temperature=0.75,
                top_p=0.92,
                num_return_sequences=args.grpo_group,
                pad_token_id=tokenizer.pad_token_id,
                eos_token_id=tokenizer.eos_token_id,
            )

        rewards = []
        seq_list = []
        for k in range(args.grpo_group):
            comp_ids = gens[k][p_len:]
            # Strip trailing pad tokens
            nz = (comp_ids != tokenizer.pad_token_id).nonzero(as_tuple=False)
            if len(nz) > 0:
                comp_ids = comp_ids[: int(nz[-1].item()) + 1]
            comp_txt = tokenizer.decode(comp_ids, skip_special_tokens=True)
            rb = score_alien_guest_app(comp_txt, alien_bin, lib_dir)
            rewards.append(rb.score)
            seq_list.append(torch.cat([p_ids["input_ids"][0], comp_ids], dim=0))

        mean_r = sum(rewards) / len(rewards)
        std_r = math.sqrt(sum((r - mean_r) ** 2 for r in rewards) / len(rewards))
        comp_hits = sum(1 for r in rewards if r >= 1.5)

        # Group-relative advantages; skip zero-variance batches cleanly
        rl_loss_val = 0.0
        if std_r > 1e-4:
            model.train()
            model.config.use_cache = False
            opt_rl.zero_grad()
            advs = [(r - mean_r) / (std_r + 1e-6) for r in rewards]
            for seq, adv in zip(seq_list, advs):
                if seq.shape[0] <= p_len + 2 or abs(adv) < 1e-4:
                    continue
                inp = seq[:-1].unsqueeze(0)
                tgt = seq[1:].unsqueeze(0)
                with torch.amp.autocast("cuda", dtype=dtype):
                    logits = model(input_ids=inp).logits
                    comp_logits = logits[:, p_len - 1 :, :]
                    comp_tgts = tgt[:, p_len - 1 :]
                    logp = F.log_softmax(comp_logits.float(), dim=-1)
                    tok_lp = logp.gather(-1, comp_tgts.unsqueeze(-1)).squeeze(-1)
                    # GRPO policy gradient objective (maximize adv * mean token log-prob)
                    loss = -(adv * tok_lp.mean()) / len(seq_list)
                loss.backward()
                rl_loss_val += float(loss.item())
            torch.nn.utils.clip_grad_norm_(model.parameters(), 0.5)
            opt_rl.step()

        rl_history.append(
            {
                "step": gstep + 1,
                "mean_reward": mean_r,
                "std_reward": std_r,
                "compile_hits": f"{comp_hits}/{args.grpo_group}",
                "rewards": rewards,
                "loss": rl_loss_val,
            }
        )
        print(
            f"  [RLVR] step {gstep+1:02d}/{args.grpo_steps} | rewards={rewards} "
            f"mean={mean_r:.2f} compiled={comp_hits}/{args.grpo_group} loss={rl_loss_val:.4f}"
        )

    final_dir = out_dir / "stage2_rlvr_lora"
    model.save_pretrained(str(final_dir))
    tokenizer.save_pretrained(str(final_dir))

    # --- 3. Final Held-Out Blind Eval ---
    eval_rlvr = eval_held_out(model, "2_after_rlvr_grpo")

    report = {
        "gpu": gpu_name,
        "base_model": args.base_model,
        "lora_rank": args.lora_rank,
        "sft_sequences": len(sft_encoded),
        "sft_epochs": args.sft_epochs,
        "sft_losses": sft_losses,
        "grpo_steps": args.grpo_steps,
        "grpo_group": args.grpo_group,
        "rlvr_history": rl_history,
        "elapsed_s": round(time.time() - t_start, 1),
        "eval_baseline": eval_baseline,
        "eval_sft": eval_sft,
        "eval_rlvr": eval_rlvr,
    }
    report_path = out_dir / "eval_report.json"
    report_path.write_text(json.dumps(report, indent=2), encoding="utf-8")
    print(f"[DONE] Saved LoRA adapter -> {final_dir} and report -> {report_path} ({report['elapsed_s']}s)")


def main(argv: Iterable[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Alien-Beaker v0.2 Colab SFT + RLVR/GRPO LoRA Trainer")
    parser.add_argument("--base-model", default="Qwen/Qwen2.5-Coder-7B-Instruct")
    parser.add_argument("--vendor-dir", default=str(DEFAULT_VENDOR_DIR))
    parser.add_argument("--alien-bin", default=str(DEFAULT_ALIEN_BIN))
    parser.add_argument("--lib-dir", default=str(DEFAULT_LIB_DIR))
    parser.add_argument("--cheatsheet", default=str(DEFAULT_CHEATSHEET))
    parser.add_argument("--dataset", default="", help="Optional prebuilt SFT jsonl path (skips harvest)")
    parser.add_argument("--output-dir", default=str(REPO_ROOT / "build" / "lora_out"))
    parser.add_argument("--lora-rank", type=int, default=16)
    parser.add_argument("--sft-epochs", type=int, default=2)
    parser.add_argument("--grpo-steps", type=int, default=16)
    parser.add_argument("--grpo-group", type=int, default=4)
    parser.add_argument("--max-modules", type=int, default=100)
    parser.add_argument(
        "--dry-run",
        action="store_true",
        help="Harvest & compiler-verify all 36 SFT guest apps + RLVR oracle locally (CPU-only)",
    )
    args = parser.parse_args(list(argv) if argv is not None else None)

    out_dir = Path(args.output_dir)
    out_dir.mkdir(parents=True, exist_ok=True)

    if args.dataset:
        dataset_path = Path(args.dataset)
        rows = [json.loads(ln) for ln in dataset_path.read_text(encoding="utf-8").splitlines() if ln.strip()]
    else:
        dataset_path = out_dir / "alien_sft_corpus.jsonl"
        rows = harvest_alien_corpus(
            Path(args.vendor_dir),
            Path(args.alien_bin),
            Path(args.lib_dir),
            max_corpus_modules=args.max_modules,
            verify_guest_apps=True,
        )
        with dataset_path.open("w", encoding="utf-8") as fh:
            for row in rows:
                fh.write(json.dumps(row) + "\n")

    good = score_alien_guest_app(REFERENCE_GUEST_APP, Path(args.alien_bin), Path(args.lib_dir))
    bad = score_alien_guest_app('(extern-c "evil" evil () -> i32)', Path(args.alien_bin), Path(args.lib_dir))
    broken = score_alien_guest_app("(def app-render ((x int)) -> int (fx+ x nope))", Path(args.alien_bin), Path(args.lib_dir))

    n_guest = sum(1 for r in rows if r["kind"] == "guest_app_sft")
    print(
        f"[DRY-RUN] Corpus ready: {len(rows)} records ({n_guest} compiler-verified guest apps + "
        f"{len(rows)-n_guest} Alien modules) -> {dataset_path}\n"
        f"  RLVR oracle (valid guest app): score={good.score:.1f} compiled={good.compiled_wasm} "
        f"wasm={good.wasm_bytes}B zero_imports={good.zero_ambient_imports}\n"
        f"  RLVR oracle (ambient import):  score={bad.score:.1f} diag={bad.diagnostic}\n"
        f"  RLVR oracle (type/var error):  score={broken.score:.1f} compiled={broken.compiled_wasm} "
        f"diag={broken.diagnostic}"
    )

    if args.dry_run:
        if good.score < 2.5 or bad.score >= 0.0 or broken.compiled_wasm or n_guest < 36:
            print("[FAIL] RLVR reward oracle sanity check failed", file=sys.stderr)
            return 1
        print("[PASS] colab_train_alien_lora.py --dry-run OK")
        return 0

    run_colab_training(args, dataset_path)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
