#!/usr/bin/env sh
# Alien Browser Installer for Linux (x86_64)
# Usage: curl -fsSL https://raw.githubusercontent.com/arcticfoxweb/alien-browser/main/install.sh | sh
# Optional env: ALIEN_BROWSER_VERSION=v0.2.0  ALIEN_BROWSER_INSTALL_DIR=$HOME/.local/share/alien-browser
set -eu

REPO="arcticfoxweb/alien-browser"
SIGNER_ID="release@alien-beaker"
SIGN_NAMESPACE="alien-beaker-release"
PINNED_PUBKEY="release@alien-beaker ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAICluZO6gQVosjhHyltSH49l+uy5MDYyuOh/XtuNC1R1B"

OS="$(uname -s)"
ARCH="$(uname -m)"

case "$OS" in
  Linux) ;;
  *)
    echo "[ERR] Unsupported OS: $OS (this script installs Linux x86_64 binaries; on Windows use install.ps1)." >&2
    exit 1
    ;;
esac

case "$ARCH" in
  x86_64|amd64) ASSET="alien-browser-linux-x64.tar.gz" ;;
  *)
    echo "[ERR] Unsupported architecture: $ARCH (currently shipping linux-x64)." >&2
    exit 1
    ;;
esac

VERSION="${ALIEN_BROWSER_VERSION:-latest}"
if [ "$VERSION" = "latest" ]; then
  BASE_URL="https://github.com/${REPO}/releases/latest/download"
else
  BASE_URL="https://github.com/${REPO}/releases/download/${VERSION}"
fi

INSTALL_DIR="${ALIEN_BROWSER_INSTALL_DIR:-$HOME/.local/share/alien-browser}"
BIN_DIR="${ALIEN_BROWSER_BIN_DIR:-$HOME/.local/bin}"

TMP_DIR="$(mktemp -d)"
trap 'rm -rf "$TMP_DIR"' EXIT INT TERM

echo "[alien-browser] Downloading ${ASSET} (${VERSION})..."
curl -fsSL "${BASE_URL}/${ASSET}" -o "${TMP_DIR}/${ASSET}"
curl -fsSL "${BASE_URL}/SHA256SUMS.txt" -o "${TMP_DIR}/SHA256SUMS.txt"
curl -fsSL "${BASE_URL}/SHA256SUMS.txt.sig" -o "${TMP_DIR}/SHA256SUMS.txt.sig"

# 1. Verify Ed25519 detached signature over SHA256SUMS.txt against pinned release key
if command -v ssh-keygen >/dev/null 2>&1; then
  printf '%s\n' "$PINNED_PUBKEY" > "${TMP_DIR}/allowed_signers"
  echo "[alien-browser] Verifying Ed25519 release signature..."
  if ! ssh-keygen -Y verify \
        -f "${TMP_DIR}/allowed_signers" \
        -I "$SIGNER_ID" \
        -n "$SIGN_NAMESPACE" \
        -s "${TMP_DIR}/SHA256SUMS.txt.sig" \
        < "${TMP_DIR}/SHA256SUMS.txt" >/dev/null 2>&1; then
    echo "[FAIL] Ed25519 signature verification FAILED for SHA256SUMS.txt! Aborting install." >&2
    exit 1
  fi
  echo "[OK] Ed25519 signature verified (${SIGNER_ID})."
else
  echo "[WARN] ssh-keygen not found; skipping Ed25519 check (install openssh-client for full signature verification)." >&2
fi

# 2. Verify SHA-256 digest of downloaded archive fail-closed
EXPECTED_SHA="$(awk -v f="$ASSET" '$2 == f || $2 == ("*" f) { print $1; exit }' "${TMP_DIR}/SHA256SUMS.txt")"
if [ -z "$EXPECTED_SHA" ]; then
  echo "[FAIL] ${ASSET} missing from SHA256SUMS.txt! Aborting." >&2
  exit 1
fi

if command -v sha256sum >/dev/null 2>&1; then
  ACTUAL_SHA="$(sha256sum "${TMP_DIR}/${ASSET}" | awk '{print $1}')"
elif command -v shasum >/dev/null 2>&1; then
  ACTUAL_SHA="$(shasum -a 256 "${TMP_DIR}/${ASSET}" | awk '{print $1}')"
else
  echo "[FAIL] Neither sha256sum nor shasum found; cannot verify archive integrity." >&2
  exit 1
fi

if [ "$ACTUAL_SHA" != "$EXPECTED_SHA" ]; then
  echo "[FAIL] SHA-256 mismatch for ${ASSET}!" >&2
  echo "       expected: ${EXPECTED_SHA}" >&2
  echo "       actual:   ${ACTUAL_SHA}" >&2
  exit 1
fi
echo "[OK] SHA-256 verified (${ACTUAL_SHA})."

# 3. Extract atomically into INSTALL_DIR and create launcher shims in BIN_DIR
rm -rf "${INSTALL_DIR}.new"
mkdir -p "${INSTALL_DIR}.new" "$BIN_DIR"
tar -xzf "${TMP_DIR}/${ASSET}" -C "${INSTALL_DIR}.new"
rm -rf "$INSTALL_DIR"
mv "${INSTALL_DIR}.new" "$INSTALL_DIR"

chmod +x "${INSTALL_DIR}/AlienBrowser" \
         "${INSTALL_DIR}/alien-browser-desktopd" \
         "${INSTALL_DIR}/alien-browser-mcp" \
         "${INSTALL_DIR}/bin/alien" \
         "${INSTALL_DIR}/bin/alien-compiler" 2>/dev/null || true

cat > "${BIN_DIR}/alien-browser" <<EOF
#!/usr/bin/env sh
export ALIEN_BROWSER_ROOT="${INSTALL_DIR}"
exec "${INSTALL_DIR}/AlienBrowser" "\$@"
EOF
chmod +x "${BIN_DIR}/alien-browser"

cat > "${BIN_DIR}/alien-browser-mcp" <<EOF
#!/usr/bin/env sh
cd "${INSTALL_DIR}" || exit 1
exec "${INSTALL_DIR}/alien-browser-mcp" --call xa-cli-main "\$@"
EOF
chmod +x "${BIN_DIR}/alien-browser-mcp"

# 4. Install portable Agent Skill Pack for local AI agents (~/.agents/skills/alien-browser)
SKILL_DIR="${ALIEN_BROWSER_SKILL_DIR:-$HOME/.agents/skills/alien-browser}"
if [ -d "${INSTALL_DIR}/skills/alien-browser" ]; then
  rm -rf "$SKILL_DIR"
  mkdir -p "$(dirname "$SKILL_DIR")"
  cp -r "${INSTALL_DIR}/skills/alien-browser" "$SKILL_DIR"
fi

echo ""
echo "[OK] Alien Browser installed to: ${INSTALL_DIR}"
echo "     Launch GUI:  alien-browser"
echo "     MCP Server:  alien-browser-mcp"
echo "     Agent Skill: ${SKILL_DIR}/SKILL.md"
case ":${PATH}:" in
  *":${BIN_DIR}:"*) ;;
  *) echo "     NOTE: Add ${BIN_DIR} to your PATH (e.g. export PATH=\"\$HOME/.local/bin:\$PATH\")" ;;
esac
