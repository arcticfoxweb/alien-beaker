#!/usr/bin/env bash
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
DATA_DIR="${I2PD_DATA_DIR:-$ROOT/.i2pd}"
SAM_PORT="${I2PD_SAM_PORT:-7656}"

if ! command -v i2pd >/dev/null 2>&1; then
  echo "[ERR] i2pd binary not found in PATH." >&2
  echo "      Install on Ubuntu/Debian: sudo apt-get update && sudo apt-get install -y i2pd" >&2
  echo "      (Unit tests run against our pure-Alien loopback SAMv3 harness without requiring system i2pd.)" >&2
  exit 1
fi

mkdir -p "$DATA_DIR"
CONF="$DATA_DIR/i2pd.conf"
cat > "$CONF" <<EOF
# Alien-Beaker Managed I2P Sidecar Config (Zero Clearnet Fallback)
datadir = $DATA_DIR
daemon = false
ipv4 = true
ipv6 = false
notransit = true

[http]
enabled = false

[httpproxy]
enabled = false

[socksproxy]
enabled = false

[i2cp]
enabled = false

[i2pcontrol]
enabled = false

[sam]
enabled = true
address = 127.0.0.1
port = $SAM_PORT
EOF

echo "[i2pd] Starting zero-clearnet SAMv3 sidecar on 127.0.0.1:${SAM_PORT} (datadir=${DATA_DIR})"
exec i2pd --conf="$CONF" --tunconf=/dev/null
