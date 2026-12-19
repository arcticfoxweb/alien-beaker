#!/usr/bin/env bash
# scripts/install_server.sh -- One-command headless Alien Browser server installer (Linux x64)
# Installs Alien Browser, creates a user systemd service running `AlienBrowser --server`,
# prints the terminal QR code + 8-char pairing code, and saves chmod 600 ~/.config/alien-browser/pair.uri.
set -euo pipefail

REPO="${ALIEN_REPO:-arcticfoxweb/alien-browser}"
INSTALL_DIR="${ALIEN_INSTALL_DIR:-$HOME/.local/share/alien-browser}"
BIN_DIR="${ALIEN_BIN_DIR:-$HOME/.local/bin}"
RELAY="${ALIEN_NOSTR_RELAY:-wss://relay.damus.io}"
FALLBACK_RELAY="${ALIEN_NOSTR_FALLBACK_RELAY:-wss://nos.lol}"
HOST_NAME="${ALIEN_HOST_NAME:-$(hostname)}"

echo "[1/4] Fetching latest Alien Browser Linux x64 release from github.com/${REPO}..."
mkdir -p "$INSTALL_DIR" "$BIN_DIR"
TMP_DIR="$(mktemp -d)"
trap 'rm -rf "$TMP_DIR"' EXIT

BASE_URL="https://github.com/${REPO}/releases/latest/download"
curl -fsSL "${BASE_URL}/alien-browser-linux-x64.tar.gz" -o "$TMP_DIR/alien-browser-linux-x64.tar.gz"
curl -fsSL "${BASE_URL}/SHA256SUMS.txt" -o "$TMP_DIR/SHA256SUMS.txt"

echo "[2/4] Verifying SHA-256 checksum..."
EXPECTED="$(grep 'alien-browser-linux-x64.tar.gz' "$TMP_DIR/SHA256SUMS.txt" | awk '{print $1}')"
ACTUAL="$(sha256sum "$TMP_DIR/alien-browser-linux-x64.tar.gz" | awk '{print $1}')"
if [ -n "$EXPECTED" ] && [ "$EXPECTED" != "$ACTUAL" ]; then
  echo "[ERR] SHA-256 mismatch! expected=$EXPECTED actual=$ACTUAL" >&2
  exit 1
fi

tar -xzf "$TMP_DIR/alien-browser-linux-x64.tar.gz" -C "$INSTALL_DIR"
ln -sf "$INSTALL_DIR/AlienBrowser" "$BIN_DIR/alien-browser"
ln -sf "$INSTALL_DIR/alien-browser-mcp" "$BIN_DIR/alien-browser-mcp"

echo "[3/4] Installing systemd user service (alien-browser-server.service)..."
UNIT_DIR="$HOME/.config/systemd/user"
mkdir -p "$UNIT_DIR"
cat > "$UNIT_DIR/alien-browser-server.service" <<EOF
[Unit]
Description=Alien Browser Headless Server (I2P + Local AI + NIP-44 Nostr Mobile Bridge)
After=network-online.target

[Service]
Type=simple
WorkingDirectory=${INSTALL_DIR}
Environment=ALIEN_BROWSER_ROOT=${INSTALL_DIR}
ExecStart=${INSTALL_DIR}/AlienBrowser --server --relay ${RELAY} --fallback-relay ${FALLBACK_RELAY} --name "${HOST_NAME}"
Restart=on-failure
RestartSec=3

[Install]
WantedBy=default.target
EOF

if command -v systemctl >/dev/null 2>&1 && systemctl --user status >/dev/null 2>&1; then
  systemctl --user daemon-reload
  systemctl --user enable --now alien-browser-server.service
  echo "[4/4] Service started! Waiting 3s for QR code + pairing URI..."
  sleep 3
  journalctl --user -u alien-browser-server.service -n 45 --no-pager || true
  if [ -f "$HOME/.config/alien-browser/pair.uri" ]; then
    echo ""
    echo "Saved chmod 600 pairing URI: $HOME/.config/alien-browser/pair.uri"
    echo "View logs anytime: journalctl --user -u alien-browser-server.service -f"
  fi
else
  echo "[4/4] systemd user bus not active — run interactively:"
  echo "  ALIEN_BROWSER_ROOT=${INSTALL_DIR} ${INSTALL_DIR}/AlienBrowser --server --relay ${RELAY} --name \"${HOST_NAME}\""
fi
