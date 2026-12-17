#!/usr/bin/env bash
# scripts/build_release.sh -- Local Signed Multi-Platform Release Builder (Linux x64 + Windows x64)
# Zero GitHub Actions required: builds, cross-links native PE32+ Win64 .exe via rootless lld-link-18,
# smoke-tests standalone bundles, computes SHA256SUMS.txt, and signs with Ed25519 release key.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"

SIGN_KEY="${ALIEN_RELEASE_KEY:-$HOME/.config/alien-beaker/release_ed25519}"
VERSION="${ALIEN_RELEASE_VERSION:-0.2.1}"
OUT_DIR="$ROOT/build/release"
WINLINK="$ROOT/vendor/winlink"
LLD_LINK="$WINLINK/usr/bin/lld-link-18"
MLIB="$WINLINK/usr/x86_64-w64-mingw32/lib"
MSITOOLS="$ROOT/vendor/msitools"
WIXL="$MSITOOLS/usr/bin/wixl"

if [ ! -f "$SIGN_KEY" ]; then
  echo "[ERR] Release signing key not found at $SIGN_KEY" >&2
  exit 1
fi
if [ ! -x "$LLD_LINK" ]; then
  echo "[ERR] Rootless lld-link-18 not found at $LLD_LINK (install vendor/winlink first)" >&2
  exit 1
fi

rm -rf "$OUT_DIR"
mkdir -p "$OUT_DIR"

echo "[1/5] Running full Alien + Avalonia test suites..."
nice -n 10 make test
nice -n 10 make desktop-test
rm -rf scripts/__pycache__

echo "[2/5] Building & staging Linux x64 release archive..."
nice -n 10 dotnet publish desktop/AlienBeaker.Desktop/AlienBeaker.Desktop.csproj \
  -c Release -r linux-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
  -o "$OUT_DIR/pub-linux" --nologo

STAGE_LNX="$OUT_DIR/stage-linux"
mkdir -p "$STAGE_LNX/bin" "$STAGE_LNX/apps/hello_drive" "$STAGE_LNX/build" "$STAGE_LNX/docs" "$STAGE_LNX/lib" "$STAGE_LNX/skills"
cp "$OUT_DIR/pub-linux/AlienBeaker.Desktop" "$STAGE_LNX/AlienBrowser"
cp build/alien-beaker-desktopd "$STAGE_LNX/alien-browser-desktopd"
cp build/alien-beaker-mcp "$STAGE_LNX/alien-browser-mcp"
cp vendor/alien/build/alien "$STAGE_LNX/bin/alien"
cp vendor/alien/build/alien-compiler "$STAGE_LNX/bin/alien-compiler"
cp apps/hello_drive/* "$STAGE_LNX/apps/hello_drive/"
cp build/hello_drive.wasm "$STAGE_LNX/build/"
cp docs/ALIEN_LLM_CHEATSHEET.md "$STAGE_LNX/docs/"
cp -r skills/alien-browser "$STAGE_LNX/skills/"
chmod +x "$STAGE_LNX/AlienBrowser" "$STAGE_LNX/alien-browser-desktopd" "$STAGE_LNX/alien-browser-mcp" \
         "$STAGE_LNX/bin/alien" "$STAGE_LNX/bin/alien-compiler"

# Smoke-test the standalone staged Linux release bundle completely outside the git tree!
(
  cd "$STAGE_LNX"
  OUT=$(printf '%s\n' \
    '{"jsonrpc":"2.0","id":1,"method":"desktop/list_drives","params":{}}' \
    | ./alien-browser-desktopd)
  echo "$OUT" | grep -q '"name":"welcome"'
  SEED_ADDR=$(echo "$OUT" | python3 -c 'import json,sys; d=json.loads(sys.stdin.read().strip().splitlines()[0]); print(d["result"]["drives"][0]["drive_addr"])')
  printf '{"jsonrpc":"2.0","id":2,"method":"desktop/open_drive","params":{"drive_addr":"%s","event_input":"linux-bundle-smoke"}}\n' "$SEED_ADDR" \
    | ./alien-browser-desktopd | grep -q '"png_b64":"iVBOR'
  echo "[PASS] Standalone Linux release bundle smoke test OK (seed=${SEED_ADDR})"
)

tar -czf "$OUT_DIR/alien-browser-linux-x64.tar.gz" -C "$STAGE_LNX" .

echo "[3/5] Cross-compiling & linking native Windows x64 PE32+ daemons locally..."
export LD_LIBRARY_PATH="$WINLINK/usr/lib/x86_64-linux-gnu:$WINLINK/usr/lib/llvm-18/lib${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"

nice -n 10 ./vendor/alien/build/alien --target win64 --lib-dir build/lib -O1 \
  --file src/desktop_cli.aln --out-obj "$OUT_DIR/desktopd.win64.obj"
nice -n 10 ./vendor/alien/build/alien --target win64 --lib-dir build/lib -O1 \
  --file src/mcp_cli.aln --out-obj "$OUT_DIR/mcp.win64.obj"

"$LLD_LINK" /nologo /subsystem:console /entry:main /out:"$OUT_DIR/alien-browser-desktopd.exe" \
  "$OUT_DIR/desktopd.win64.obj" \
  "$MLIB/libkernel32.a" "$MLIB/libws2_32.a" "$MLIB/libbcrypt.a" "$MLIB/libmsvcrt.a"

"$LLD_LINK" /nologo /subsystem:console /entry:main /out:"$OUT_DIR/alien-browser-mcp.exe" \
  "$OUT_DIR/mcp.win64.obj" \
  "$MLIB/libkernel32.a" "$MLIB/libws2_32.a" "$MLIB/libbcrypt.a" "$MLIB/libmsvcrt.a"

file "$OUT_DIR/alien-browser-desktopd.exe" "$OUT_DIR/alien-browser-mcp.exe"

echo "[4/5] Publishing Avalonia Windows x64 single-file GUI & staging zip..."
nice -n 10 dotnet publish desktop/AlienBeaker.Desktop/AlienBeaker.Desktop.csproj \
  -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
  -o "$OUT_DIR/pub-win" --nologo

STAGE_WIN="$OUT_DIR/stage-win"
mkdir -p "$STAGE_WIN/bin" "$STAGE_WIN/shims" "$STAGE_WIN/apps/hello_drive" "$STAGE_WIN/build" "$STAGE_WIN/docs" "$STAGE_WIN/lib" "$STAGE_WIN/skills"
cp "$OUT_DIR/pub-win/AlienBeaker.Desktop.exe" "$STAGE_WIN/AlienBrowser.exe"
cp "$OUT_DIR/alien-browser-desktopd.exe" "$STAGE_WIN/alien-browser-desktopd.exe"
cp "$OUT_DIR/alien-browser-mcp.exe" "$STAGE_WIN/alien-browser-mcp.exe"
cp vendor/alien/build/alien "$STAGE_WIN/bin/alien-linux"
cp vendor/alien/build/alien-compiler "$STAGE_WIN/bin/alien-compiler-linux"
cp apps/hello_drive/* "$STAGE_WIN/apps/hello_drive/"
cp build/hello_drive.wasm "$STAGE_WIN/build/"
cp docs/ALIEN_LLM_CHEATSHEET.md "$STAGE_WIN/docs/"
cp -r skills/alien-browser "$STAGE_WIN/skills/"

cat > "$STAGE_WIN/shims/alien-browser.cmd" <<'EOF'
@echo off
set "ALIEN_BROWSER_ROOT=%~dp0.."
start "" "%~dp0..\AlienBrowser.exe" %*
EOF

cat > "$STAGE_WIN/shims/alien-browser-mcp.cmd" <<'EOF'
@echo off
pushd "%~dp0.."
"%~dp0..\alien-browser-mcp.exe" --call xa-cli-main %*
popd
EOF

cat > "$STAGE_WIN/bin/alien-wasm.cmd" <<'EOF'
@echo off
where wsl >nul 2>&1
if errorlevel 1 (
  echo [ERR] Live .aln -^> .wasm compilation on Windows requires WSL2 (run: wsl --install). 1>&2
  exit /b 1
)
wsl ./bin/alien-linux %*
EOF

python3 - "$STAGE_WIN" "$OUT_DIR/alien-browser-win-x64.zip" <<'PY'
import sys, zipfile
from pathlib import Path
src = Path(sys.argv[1])
dst = Path(sys.argv[2])
with zipfile.ZipFile(dst, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=6) as zf:
    for p in sorted(src.rglob("*")):
        if p.is_file():
            zf.write(p, p.relative_to(src).as_posix())
PY

MSI_NAME="AlienBrowser-${VERSION}-x64.msi"
if [ -x "$WIXL" ]; then
  echo "[4b/5] Building native Windows Installer (${MSI_NAME}) via wixl..."
  LD_LIBRARY_PATH="$MSITOOLS/usr/lib/x86_64-linux-gnu${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}" \
  XDG_DATA_DIRS="$MSITOOLS/usr/share:${XDG_DATA_DIRS:-/usr/local/share:/usr/share}" \
    "$WIXL" -a x64 -D "Version=${VERSION}" -D "StageDir=${STAGE_WIN}" \
      -o "$OUT_DIR/$MSI_NAME" "$ROOT/scripts/alien-browser.wxs"
fi

echo "[5/5] Generating SHA256SUMS.txt & signing with Ed25519 release key..."
(
  cd "$OUT_DIR"
  TARGETS="alien-browser-linux-x64.tar.gz alien-browser-win-x64.zip"
  if [ -f "$MSI_NAME" ]; then TARGETS="$TARGETS $MSI_NAME"; fi
  sha256sum $TARGETS > SHA256SUMS.txt
  ssh-keygen -Y sign -f "$SIGN_KEY" -n alien-beaker-release SHA256SUMS.txt
  ssh-keygen -Y verify -f "$ROOT/RELEASE_SIGNING_KEY.pub" -I release@alien-beaker -n alien-beaker-release -s SHA256SUMS.txt.sig < SHA256SUMS.txt
  cp "$ROOT/RELEASE_SIGNING_KEY.pub" "$OUT_DIR/RELEASE_SIGNING_KEY.pub"
  cp "$ROOT/build/desktop_welcome.png" "$OUT_DIR/desktop_welcome.png"
  cp "$ROOT/build/desktop_preview.png" "$OUT_DIR/desktop_preview.png"
  ls -lh $TARGETS SHA256SUMS.txt SHA256SUMS.txt.sig
  cat SHA256SUMS.txt
)
