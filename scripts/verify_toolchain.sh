#!/usr/bin/env bash
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"

ALIEN="./vendor/alien/build/alien"
ALIEN_RUN="./vendor/alien/build/alien-run"
ALIEN_LIB="./vendor/alien/lib"

if [ ! -x "$ALIEN" ] || [ ! -x "$ALIEN_RUN" ]; then
  echo "[ERR] Alien toolchain missing; run 'make bootstrap' first." >&2
  exit 1
fi

mkdir -p build

t0=$(date +%s%3N)
nice -n 10 "$ALIEN" --target wasm32-web -O1 --wasm-embedded \
  --lib-dir "$ALIEN_LIB" --file apps/hello_drive/app.aln --out-obj build/hello_drive.wasm
t1=$(date +%s%3N)
wasm_ms=$((t1 - t0))
wasm_bytes=$(wc -c < build/hello_drive.wasm | tr -d ' ')
echo "[OK] wasm32 compile: build/hello_drive.wasm (${wasm_bytes} B) in ${wasm_ms} ms"

nice -n 10 "$ALIEN_RUN" --lib-dir "$ALIEN_LIB" tests/test_toolchain_gate.aln
