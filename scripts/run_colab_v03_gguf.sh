#!/usr/bin/env bash
# scripts/run_colab_v03_gguf.sh -- Train & export conversational + RLVR Alien Coder 1.5B & 3B Q4_K_M GGUFs on Colab L4
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"

COLAB="/home/tangled/Software/maria-hl-bot/.venv/bin/colab"
SESS="alien-v03-gguf-$$"
OUT_MODELS="$ROOT/build/models"
TMP_DIR="$(mktemp -d)"
mkdir -p "$OUT_MODELS"

cleanup() {
  echo "[COLAB] Stopping session $SESS..."
  "$COLAB" stop -s "$SESS" >/dev/null 2>&1 || true
  rm -rf "$TMP_DIR"
}
trap cleanup EXIT

run_py() {
  local name="$1"
  local f="$TMP_DIR/${name}.py"
  cat > "$f"
  "$COLAB" exec -s "$SESS" -f "$f" --timeout 0
}

echo "[1/6] Preparing verified SFT dataset locally..."
python3 scripts/colab_train_and_export_gguf.py --build-dataset-only

echo "[2/6] Starting Colab L4 GPU session ($SESS)..."
"$COLAB" new -s "$SESS" --gpu L4

echo "[3/6] Uploading trainer, verified dataset, cheatsheet, and pinned alien compiler..."
run_py mkdirs <<'PY'
import os
os.makedirs("/content/work/empty_lib", exist_ok=True)
os.makedirs("/content/out", exist_ok=True)
print("[MKDIRS OK]")
PY
"$COLAB" upload -s "$SESS" scripts/colab_train_and_export_gguf.py /content/work/colab_train_and_export_gguf.py
"$COLAB" upload -s "$SESS" docs/ALIEN_LLM_CHEATSHEET.md /content/work/ALIEN_LLM_CHEATSHEET.md
"$COLAB" upload -s "$SESS" build/v03_train/v03_conversational_sft.jsonl /content/work/v03_conversational_sft.jsonl
"$COLAB" upload -s "$SESS" vendor/alien/build/alien /content/work/alien
"$COLAB" upload -s "$SESS" vendor/alien/build/alien-compiler /content/work/alien-compiler

echo "[4/6] Installing Python deps + prebuilt llama-quantize + llama.cpp converter on Colab VM..."
run_py prep <<'PY'
import os, subprocess, sys
os.chmod("/content/work/alien", 0o755)
os.chmod("/content/work/alien-compiler", 0o755)
subprocess.run([sys.executable, "-m", "pip", "install", "-q", "peft", "bitsandbytes", "accelerate", "gguf", "sentencepiece", "mistral-common"], check=True)
p = subprocess.run(["bash", "-lc", """
set -euo pipefail
mkdir -p /content/llama_bin
if [ ! -x /content/llama_bin/llama-quantize ]; then
  curl -fsSL -o /tmp/llama.tar.gz "https://github.com/ggml-org/llama.cpp/releases/download/b13432/llama-b13432-bin-ubuntu-x64.tar.gz"
  tar -xzf /tmp/llama.tar.gz -C /content/llama_bin --strip-components=1
  rm -f /tmp/llama.tar.gz
fi
rm -rf /content/llama.cpp
git clone --depth 1 https://github.com/ggml-org/llama.cpp.git /content/llama.cpp
ls -lh /content/llama_bin/llama-quantize /content/llama.cpp/convert_hf_to_gguf.py
python3 /content/llama.cpp/convert_hf_to_gguf.py --help >/dev/null
echo "[LLAMA TOOLS VERIFIED]"
"""], capture_output=True, text=True)
print(p.stdout)
if p.returncode != 0:
    print(p.stderr, file=sys.stderr)
    raise SystemExit(p.returncode)
print("[COLAB PREP OK]")
PY

echo "[5/6] Training & exporting Alien Coder 1.5B (Fast Laptop Q4_K_M GGUF)..."
run_py train_1_5b <<'PY'
import subprocess, sys
cmd = [
    sys.executable, "-u", "/content/work/colab_train_and_export_gguf.py",
    "--base-model", "Qwen/Qwen2.5-Coder-1.5B-Instruct",
    "--alien-bin", "/content/work/alien",
    "--lib-dir", "/content/work/empty_lib",
    "--cheatsheet", "/content/work/ALIEN_LLM_CHEATSHEET.md",
    "--dataset", "/content/work/v03_conversational_sft.jsonl",
    "--output-dir", "/content/out/coder_1_5b",
    "--lora-rank", "16",
    "--sft-epochs", "3",
    "--grpo-steps", "10",
    "--grpo-group", "4",
    "--gguf-out", "/content/out/alien-coder-1.5b-q4_k_m.gguf",
    "--llama-convert-script", "/content/llama.cpp/convert_hf_to_gguf.py",
    "--llama-quantize-bin", "/content/llama_bin/llama-quantize",
]
p = subprocess.Popen(cmd, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, bufsize=1)
for ln in p.stdout:
    print(ln, end="", flush=True)
rc = p.wait()
if rc != 0:
    raise SystemExit(rc)
PY
"$COLAB" download -s "$SESS" /content/out/alien-coder-1.5b-q4_k_m.gguf "$OUT_MODELS/alien-coder-1.5b-q4_k_m.gguf"
"$COLAB" download -s "$SESS" /content/out/coder_1_5b/v03_report.json "$OUT_MODELS/alien-coder-1.5b-report.json"
echo "[DOWNLOADED 1.5B]" && ls -lh "$OUT_MODELS/alien-coder-1.5b-q4_k_m.gguf"

echo "[6/6] Training & exporting Alien Coder 3B (Smarter Laptop Q4_K_M GGUF)..."
run_py train_3b <<'PY'
import subprocess, sys
cmd = [
    sys.executable, "-u", "/content/work/colab_train_and_export_gguf.py",
    "--base-model", "Qwen/Qwen2.5-Coder-3B-Instruct",
    "--alien-bin", "/content/work/alien",
    "--lib-dir", "/content/work/empty_lib",
    "--cheatsheet", "/content/work/ALIEN_LLM_CHEATSHEET.md",
    "--dataset", "/content/work/v03_conversational_sft.jsonl",
    "--output-dir", "/content/out/coder_3b",
    "--lora-rank", "16",
    "--sft-epochs", "3",
    "--grpo-steps", "10",
    "--grpo-group", "4",
    "--gguf-out", "/content/out/alien-coder-3b-q4_k_m.gguf",
    "--llama-convert-script", "/content/llama.cpp/convert_hf_to_gguf.py",
    "--llama-quantize-bin", "/content/llama_bin/llama-quantize",
]
p = subprocess.Popen(cmd, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, bufsize=1)
for ln in p.stdout:
    print(ln, end="", flush=True)
rc = p.wait()
if rc != 0:
    raise SystemExit(rc)
PY
"$COLAB" download -s "$SESS" /content/out/alien-coder-3b-q4_k_m.gguf "$OUT_MODELS/alien-coder-3b-q4_k_m.gguf"
"$COLAB" download -s "$SESS" /content/out/coder_3b/v03_report.json "$OUT_MODELS/alien-coder-3b-report.json"

echo "=== FINAL TRAINED GGUF MODELS & SHA-256 ==="
sha256sum "$OUT_MODELS/alien-coder-1.5b-q4_k_m.gguf" "$OUT_MODELS/alien-coder-3b-q4_k_m.gguf"
cat "$OUT_MODELS/alien-coder-1.5b-report.json"
cat "$OUT_MODELS/alien-coder-3b-report.json"
