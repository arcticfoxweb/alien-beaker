#!/usr/bin/env bash
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"

SAM_PORT="${I2PD_SAM_PORT:-17656}"
DATA_DIR="${I2PD_DATA_DIR:-$ROOT/.i2pd}"
LOG_OUT="$ROOT/build/live_i2pd_stdout.log"
mkdir -p "$ROOT/build"

# Ensure toolchain + overlay + live test binary exist
make -s verify lib-overlay
nice -n 10 ./vendor/alien/build/alien --acr --strict-types --lib-dir build/lib -O1 \
  --file tests/test_i2pd_live.aln --bin build/test_i2pd_live

# Launch real managed zero-clearnet i2pd sidecar on 127.0.0.1:$SAM_PORT
I2PD_DATA_DIR="$DATA_DIR" I2PD_SAM_PORT="$SAM_PORT" ./scripts/run_i2pd.sh >"$LOG_OUT" 2>&1 &
I2PD_PID=$!
trap 'kill "$I2PD_PID" 2>/dev/null || true; wait "$I2PD_PID" 2>/dev/null || true' EXIT

# Wait up to 15s for SAMv3 TCP port to bind on loopback
READY=0
for _ in $(seq 1 75); do
  if python3 -c "import socket; s=socket.create_connection(('127.0.0.1', ${SAM_PORT}), 0.2); s.close()" 2>/dev/null; then
    READY=1
    break
  fi
  sleep 0.2
done

if [ "$READY" -ne 1 ]; then
  echo "[FAIL] i2pd did not open SAMv3 on 127.0.0.1:${SAM_PORT}" >&2
  cat "$LOG_OUT" >&2 || true
  exit 1
fi

# Verify NO clearnet HTTP/SOCKS proxy ports were accidentally opened
if python3 -c "import socket; s=socket.create_connection(('127.0.0.1', 4444), 0.1); s.close()" 2>/dev/null; then
  echo "[FAIL] HTTP proxy 4444 unexpectedly open!" >&2
  exit 1
fi

./build/test_i2pd_live --call xa-cli-main
