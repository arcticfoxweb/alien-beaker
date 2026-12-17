#!/usr/bin/env bash
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
DATA_DIR="${I2PD_DATA_DIR:-$ROOT/.i2pd}"
SAM_PORT="${I2PD_SAM_PORT:-7656}"
VENDOR_I2PD="$ROOT/vendor/i2pd/usr/sbin/i2pd"
VENDOR_LIB="$ROOT/vendor/i2pd/usr/lib/x86_64-linux-gnu"
VENDOR_CERTS="$ROOT/vendor/i2pd/usr/share/i2pd/certificates"

if command -v i2pd >/dev/null 2>&1; then
  I2PD_BIN="$(command -v i2pd)"
elif [ -x "$VENDOR_I2PD" ]; then
  I2PD_BIN="$VENDOR_I2PD"
  export LD_LIBRARY_PATH="${VENDOR_LIB}${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"
else
  echo "[ERR] i2pd binary not found in PATH or $VENDOR_I2PD." >&2
  echo "      Install on Ubuntu/Debian: sudo apt-get update && sudo apt-get install -y i2pd" >&2
  echo "      Or run: make bootstrap-i2pd (rootless userspace install into vendor/i2pd/)" >&2
  exit 1
fi

mkdir -p "$DATA_DIR"
if [ ! -d "$DATA_DIR/certificates" ] && [ -d "$VENDOR_CERTS" ]; then
  cp -r "$VENDOR_CERTS" "$DATA_DIR/certificates"
fi

CONF="$DATA_DIR/i2pd.conf"
cat > "$CONF" <<EOF
# Alien-Beaker Managed I2P Sidecar Config (Zero Clearnet Fallback)
datadir = $DATA_DIR
daemon = false
ipv4 = true
ipv6 = false
notransit = true
log = file
logfile = $DATA_DIR/i2pd.log
loglevel = warn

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

echo "[i2pd] Starting zero-clearnet SAMv3 sidecar ($I2PD_BIN) on 127.0.0.1:${SAM_PORT} (datadir=${DATA_DIR})"
exec "$I2PD_BIN" --conf="$CONF" --tunconf=/dev/null
