#!/usr/bin/env bash
# scripts/build_release.sh -- Local Signed Multi-Platform Release Builder (Linux x64 + Windows x64)
# Zero GitHub Actions required: builds, cross-links native PE32+ Win64 .exe via rootless lld-link-18,
# smoke-tests standalone bundles, computes SHA256SUMS.txt, and signs with Ed25519 release key.
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"

SIGN_KEY="${ALIEN_RELEASE_KEY:-$HOME/.config/alien-beaker/release_ed25519}"
VERSION="${ALIEN_RELEASE_VERSION:-0.5.0}"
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
mkdir -p "$STAGE_LNX/bin/llama" "$STAGE_LNX/apps/hello_drive" "$STAGE_LNX/build" "$STAGE_LNX/docs" "$STAGE_LNX/lib" "$STAGE_LNX/skills"
cp "$OUT_DIR/pub-linux/AlienBeaker.Desktop" "$STAGE_LNX/AlienBrowser"
cp build/alien-beaker-desktopd "$STAGE_LNX/alien-browser-desktopd"
cp build/alien-beaker-mcp "$STAGE_LNX/alien-browser-mcp"
cp build/alien-touch-export "$STAGE_LNX/alien-touch-export"
cp vendor/alien/build/alien "$STAGE_LNX/bin/alien"
cp vendor/alien/build/alien-compiler "$STAGE_LNX/bin/alien-compiler"
cp -a vendor/llama-server/linux-x64/. "$STAGE_LNX/bin/llama/"
cp apps/hello_drive/* "$STAGE_LNX/apps/hello_drive/"
cp build/hello_drive.wasm "$STAGE_LNX/build/"
cp docs/ALIEN_LLM_CHEATSHEET.md "$STAGE_LNX/docs/"
cp -r skills/alien-browser "$STAGE_LNX/skills/"
chmod +x "$STAGE_LNX/AlienBrowser" "$STAGE_LNX/alien-browser-desktopd" "$STAGE_LNX/alien-browser-mcp" \
         "$STAGE_LNX/alien-touch-export" "$STAGE_LNX/bin/alien" "$STAGE_LNX/bin/alien-compiler" "$STAGE_LNX/bin/llama/llama-server"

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

clang-18 --target=x86_64-pc-windows-msvc -O2 -fno-stack-protector -mno-stack-arg-probe \
  -c scripts/win64_entry.c -o "$OUT_DIR/win64_entry.obj"

nice -n 10 ./vendor/alien/build/alien --target win64 --lib-dir build/lib -O1 \
  --file src/desktop_cli.aln --out-obj "$OUT_DIR/desktopd.win64.obj"
nice -n 10 ./vendor/alien/build/alien --target win64 --lib-dir build/lib -O1 \
  --file src/mcp_cli.aln --out-obj "$OUT_DIR/mcp.win64.obj"
nice -n 10 ./vendor/alien/build/alien --target win64 --lib-dir build/lib -O1 \
  --file src/touch_export_cli.aln --out-obj "$OUT_DIR/touch_export.win64.obj"

"$LLD_LINK" /nologo /subsystem:console /entry:_alien_win_entry /out:"$OUT_DIR/alien-browser-desktopd.exe" \
  "$OUT_DIR/win64_entry.obj" "$OUT_DIR/desktopd.win64.obj" \
  "$MLIB/libkernel32.a" "$MLIB/libws2_32.a" "$MLIB/libbcrypt.a"

"$LLD_LINK" /nologo /subsystem:console /entry:_alien_win_entry /out:"$OUT_DIR/alien-browser-mcp.exe" \
  "$OUT_DIR/win64_entry.obj" "$OUT_DIR/mcp.win64.obj" \
  "$MLIB/libkernel32.a" "$MLIB/libws2_32.a" "$MLIB/libbcrypt.a"

"$LLD_LINK" /nologo /subsystem:console /entry:_alien_win_entry /stack:16777216 /out:"$OUT_DIR/alien-touch-export.exe" \
  "$OUT_DIR/win64_entry.obj" "$OUT_DIR/touch_export.win64.obj" \
  "$MLIB/libkernel32.a" "$MLIB/libws2_32.a" "$MLIB/libbcrypt.a"

python3 scripts/build_win_wasmc.py "$OUT_DIR/alien-wasmc.exe"

file "$OUT_DIR/alien-browser-desktopd.exe" "$OUT_DIR/alien-browser-mcp.exe" "$OUT_DIR/alien-touch-export.exe" "$OUT_DIR/alien-wasmc.exe"

echo "[4/5] Publishing Avalonia Windows x64 single-file GUI & staging zip..."
nice -n 10 dotnet publish desktop/AlienBeaker.Desktop/AlienBeaker.Desktop.csproj \
  -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
  -o "$OUT_DIR/pub-win" --nologo

STAGE_WIN="$OUT_DIR/stage-win"
mkdir -p "$STAGE_WIN/bin/llama" "$STAGE_WIN/shims" "$STAGE_WIN/apps/hello_drive" "$STAGE_WIN/build" "$STAGE_WIN/docs" "$STAGE_WIN/lib" "$STAGE_WIN/skills"
cp "$OUT_DIR/pub-win/AlienBeaker.Desktop.exe" "$STAGE_WIN/AlienBrowser.exe"
cp "$OUT_DIR/alien-browser-desktopd.exe" "$STAGE_WIN/alien-browser-desktopd.exe"
cp "$OUT_DIR/alien-browser-mcp.exe" "$STAGE_WIN/alien-browser-mcp.exe"
cp "$OUT_DIR/alien-touch-export.exe" "$STAGE_WIN/alien-touch-export.exe"
cp "$OUT_DIR/alien-wasmc.exe" "$STAGE_WIN/bin/alien-wasmc.exe"
cp -a vendor/llama-server/win-x64/. "$STAGE_WIN/bin/llama/"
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
"%~dp0..\alien-browser-mcp.exe" %*
popd
EOF

cat > "$STAGE_WIN/bin/alien-wasm.cmd" <<'EOF'
@echo off
"%~dp0alien-wasmc.exe" -- %*
EOF

# Live Wine64 execution smoke test on the staged Windows bundle (including REAL Agent prompt -> native alien-wasmc.exe -> WASM sandbox -> PNG!)
if command -v podman >/dev/null 2>&1 && podman image exists localhost/alien-wine:latest 2>/dev/null; then
  echo "[4a/5] Running LIVE Wine64 E2E smoke test (desktopd + native alien-wasmc.exe Agent compile + mcp)..."
  python3 - "$STAGE_WIN" <<'PY'
import base64, json, shutil, subprocess, sys
from pathlib import Path

stage = Path(sys.argv[1]).resolve()
work = stage / "build" / "desktop_work"
work.mkdir(parents=True, exist_ok=True)

proc = subprocess.Popen(
    ["podman", "run", "--rm", "-i", "-v", f"{stage}:/app:Z", "-w", "/app",
     "localhost/alien-wine:latest", "wine64", "/app/alien-browser-desktopd.exe"],
    stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE, text=True
)

def rpc(req_id, method, params=None):
    frame = json.dumps({"jsonrpc": "2.0", "id": req_id, "method": method, "params": params or {}}) + "\r\n"
    proc.stdin.write(frame)
    proc.stdin.flush()
    while True:
        line = proc.stdout.readline()
        if not line:
            raise RuntimeError(f"Win64 EOF on {method}: {proc.stderr.read()!r}")
        line = line.strip()
        if line:
            return json.loads(line)

r1 = rpc(1, "desktop/i2p_status")
assert r1["result"]["ok"] is True and r1["result"]["clearnet_policy"] == "DENIED"
r2 = rpc(2, "desktop/list_drives")
seed_addr = r2["result"]["drives"][0]["drive_addr"]
assert r2["result"]["drives"][0]["name"] == "welcome"
r3 = rpc(3, "desktop/open_drive", {"drive_addr": seed_addr, "event_input": "win64-release-smoke"})
assert r3["result"]["ok"] is True and r3["result"]["png_b64"].startswith("iVBOR")
r4 = rpc(4, "desktop/fork_drive", {"src_addr": seed_addr, "new_name": "win_smoke", "key_seed": "win-rel-seed"})
fork_addr = r4["result"]["drive_addr"]

# REAL END-TO-END WINDOWS AGENT FLOW: synthesize_prompt -> native bin/alien-wasmc.exe -> apply_compiled_wasm!
r5 = rpc(5, "desktop/synthesize_prompt", {"drive_addr": fork_addr, "prompt": "Build a dark theme encrypted i2p chat"})
assert r5["result"]["ok"] is True and r5["result"]["used_lora"] is True
gen_aln = r5["result"]["app_aln"]
(work / "win_smoke_app.aln").write_text(gen_aln)

cproc = subprocess.run(
    ["podman", "run", "--rm", "-v", f"{stage}:/app:Z", "-w", "/app",
     "localhost/alien-wine:latest", "wine64", "/app/bin/alien-wasmc.exe",
     "--", "--target", "wasm32-unknown-unknown", "-O1", "--wasm-embedded", "--strict-types",
     "--file", "build/desktop_work/win_smoke_app.aln", "--out-obj", "build/desktop_work/win_smoke_app.wasm"],
    capture_output=True, text=True, timeout=60
)
assert cproc.returncode == 0, f"Win64 alien-wasmc.exe failed: rc={cproc.returncode} err={cproc.stderr!r}"
compiled_wasm = (work / "win_smoke_app.wasm").read_bytes()
assert len(compiled_wasm) > 10000 and compiled_wasm[:4] == b"\x00asm"
wasm_b64 = base64.b64encode(compiled_wasm).decode("ascii")

r6 = rpc(6, "desktop/apply_compiled_wasm", {
    "drive_addr": fork_addr, "new_version": "0.5.0", "new_aln": gen_aln,
    "wasm_b64": wasm_b64, "compile_ms": 120, "event_input": "win64-agent-live"
})
assert r6["result"]["ok"] is True and r6["result"]["gen"] == 2
assert "CAP-I2P-MSG" in r6["result"]["aml"] and r6["result"]["png_b64"].startswith("iVBOR")

r7 = rpc(7, "desktop/new_tab", {"drive_addr": seed_addr, "title": "WinTab2", "event_input": "win64-newtab"})
assert r7["result"]["ok"] is True and r7["result"]["shell_tab_count"] >= 2
r8 = rpc(8, "desktop/switch_tab", {"tab_idx": 0, "drive_addr": seed_addr, "event_input": "win64-swtab"})
assert r8["result"]["ok"] is True and r8["result"]["shell_slot_idx"] == 0
r9 = rpc(9, "desktop/close_tab", {"tab_idx": 1})
assert r9["result"]["ok"] is True
proc.stdin.close()
assert proc.wait(timeout=10) == 0

mcp = subprocess.run(
    ["podman", "run", "--rm", "-i", "-v", f"{stage}:/app:Z", "-w", "/app",
     "localhost/alien-wine:latest", "wine64", "/app/alien-browser-mcp.exe"],
    input='{"jsonrpc":"2.0","id":1,"method":"initialize","params":{}}\r\n{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}\r\n',
    capture_output=True, text=True, timeout=20
)
assert mcp.returncode == 0 and "alien-browser-mcp" in mcp.stdout and "hot_reload_and_seed" in mcp.stdout and "export_mobile_native" in mcp.stdout
texp = subprocess.run(
    ["podman", "run", "--rm", "-i", "-v", f"{stage}:/app:Z", "-w", "/app",
     "localhost/alien-wine:latest", "wine64", "/app/alien-touch-export.exe"],
    input=json.dumps({"target": "both", "app_name": "WinExportSmoke", "mode": "eject", "aml": r6["result"]["aml"]}),
    capture_output=True, text=True, timeout=20
)
assert texp.returncode == 0
texp_d = json.loads(texp.stdout)
assert texp_d["ok"] is True and len(texp_d["android_files"]) >= 10 and len(texp_d["ios_files"]) >= 6
# Verify bundled Win64 llama-server.exe + every runtime DLL it imports are present and valid PE32+ binaries
llama_dir = stage / "bin" / "llama"
for req_file in ("llama-server.exe", "llama-server-impl.dll", "llama.dll", "llama-common.dll",
                 "mtmd.dll", "ggml.dll", "ggml-base.dll", "libomp.dll", "ggml-cpu-x64.dll", "ggml-cpu-haswell.dll"):
    p = llama_dir / req_file
    assert p.exists() and p.read_bytes()[:2] == b"MZ", f"Missing or invalid Win64 PE file: {p}"
shutil.rmtree(stage / "build" / "drives", ignore_errors=True)
shutil.rmtree(stage / "build" / "desktop_work", ignore_errors=True)
print(f"[PASS] Standalone Windows x64 LIVE Wine64 E2E OK (Agent -> alien-wasmc.exe {len(compiled_wasm)} B .wasm -> PNG + 8-slot tabs + MCP + bundled Win64 llama-server.exe!)")
PY
fi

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
  echo "[4b/5] Building native Windows Installer (${MSI_NAME}) with interactive Setup Wizard UI via wixl..."
  MSI_LD_PATH="$MSITOOLS/usr/lib/x86_64-linux-gnu${LD_LIBRARY_PATH:+:$LD_LIBRARY_PATH}"
  LD_LIBRARY_PATH="$MSI_LD_PATH" \
  XDG_DATA_DIRS="$MSITOOLS/usr/share:${XDG_DATA_DIRS:-/usr/local/share:/usr/share}" \
    "$WIXL" -a x64 --ext ui --extdir "$MSITOOLS/usr/share/wixl-0.103/ext" \
      -D "Version=${VERSION}" -D "StageDir=${STAGE_WIN}" \
      -o "$OUT_DIR/$MSI_NAME" "$ROOT/scripts/alien-browser.wxs"

  # Verify MSI UI wizard tables are populated (WelcomeDlg -> VerifyReadyDlg -> ProgressDlg -> ExitDialog + Launch)
  MSIINFO="$MSITOOLS/usr/bin/msiinfo"
  if [ -x "$MSIINFO" ]; then
    MSI_TMP="$(mktemp -d)"
    MSI_DIALOGS="$(cd "$MSI_TMP" && LD_LIBRARY_PATH="$MSI_LD_PATH" "$MSIINFO" export "$OUT_DIR/$MSI_NAME" Dialog)"
    MSI_BINARY="$(cd "$MSI_TMP" && LD_LIBRARY_PATH="$MSI_LD_PATH" "$MSIINFO" export "$OUT_DIR/$MSI_NAME" Binary)"
    MSI_CA="$(cd "$MSI_TMP" && LD_LIBRARY_PATH="$MSI_LD_PATH" "$MSIINFO" export "$OUT_DIR/$MSI_NAME" CustomAction)"
    MSI_AT="$(cd "$MSI_TMP" && LD_LIBRARY_PATH="$MSI_LD_PATH" "$MSIINFO" export "$OUT_DIR/$MSI_NAME" ActionText)"
    rm -rf "$MSI_TMP"
    grep -q "^WelcomeDlg" <<< "$MSI_DIALOGS"
    grep -q "^VerifyReadyDlg" <<< "$MSI_DIALOGS"
    grep -q "^ProgressDlg" <<< "$MSI_DIALOGS"
    grep -q "^ExitDialog" <<< "$MSI_DIALOGS"
    grep -q "^WixUI_Bmp_Dialog" <<< "$MSI_BINARY"
    grep -q "^LaunchAlienBrowser" <<< "$MSI_CA"
    grep -q "^InstallFiles" <<< "$MSI_AT"
    echo "[PASS] MSI UI Wizard tables verified (Welcome -> VerifyReady -> Progress -> ExitDialog + Launch checkbox)"
  fi

  # Live Wine64 msiexec install verification
  if command -v podman >/dev/null 2>&1 && podman image exists localhost/alien-wine:latest 2>/dev/null; then
    echo "[4c/5] Verifying live ${MSI_NAME} installation under Wine64 msiexec..."
    podman run --rm --network=none -v "$OUT_DIR:/rel:ro" localhost/alien-wine:latest sh -lc "
      set -e
      export WINEPREFIX=/tmp/wp_msi_verify
      export WINEDEBUG=-all
      wine64 msiexec /i Z:\\\\rel\\\\${MSI_NAME} /qn
      test -f \"\$WINEPREFIX/drive_c/users/root/AppData/Local/AlienBrowser/AlienBrowser.exe\"
      test -f \"\$WINEPREFIX/drive_c/users/root/AppData/Local/AlienBrowser/alien-browser-desktopd.exe\"
      test -f \"\$WINEPREFIX/drive_c/users/root/AppData/Local/AlienBrowser/alien-touch-export.exe\"
      test -f \"\$WINEPREFIX/drive_c/users/root/AppData/Local/AlienBrowser/bin/alien-wasmc.exe\"
      test -f \"\$WINEPREFIX/drive_c/users/root/AppData/Local/AlienBrowser/bin/llama/llama-server.exe\"
      test -f \"\$WINEPREFIX/drive_c/users/root/Desktop/Alien Browser.lnk\"
      echo '[PASS] Live Wine64 msiexec install + Desktop shortcut OK'
    "
  fi
fi

APK_NAME="AlienBrowser-${VERSION}-android.apk"
JAVA21="${JAVA_HOME:-/usr/lib/jvm/java-21-openjdk-amd64}"
ANDROID_SDK="${ANDROID_HOME:-$HOME/software/android-sdk}"
if [ -x "$ROOT/mobile/gradlew" ] && [ -d "$JAVA21" ] && [ -d "$ANDROID_SDK" ]; then
  echo "[4d/5] Testing Kotlin KMP cross-stack E2E & building signed Android APK (${APK_NAME})..."
  (
    cd "$ROOT/mobile"
    JAVA_HOME="$JAVA21" ANDROID_HOME="$ANDROID_SDK" nice -n 10 ./gradlew :shared:jvmTest :androidApp:assembleRelease --no-daemon
  )
  RAW_APK="$ROOT/mobile/androidApp/build/outputs/apk/release/androidApp-release.apk"
  if [ -f "$RAW_APK" ]; then
    cp "$RAW_APK" "$OUT_DIR/$APK_NAME"
    APKSIGNER="$ANDROID_SDK/build-tools/35.0.0/apksigner"
    if [ -x "$APKSIGNER" ]; then
      JAVA_HOME="$JAVA21" "$APKSIGNER" verify --verbose "$OUT_DIR/$APK_NAME" | head -n 8
      echo "[PASS] Signed Android APK verified (${APK_NAME})"
    fi
  fi
fi

echo "[5/5] Generating SHA256SUMS.txt & signing with Ed25519 release key..."
(
  cd "$OUT_DIR"
  TARGETS="alien-browser-linux-x64.tar.gz alien-browser-win-x64.zip"
  if [ -f "$MSI_NAME" ]; then TARGETS="$TARGETS $MSI_NAME"; fi
  if [ -f "$APK_NAME" ]; then TARGETS="$TARGETS $APK_NAME"; fi
  if [ "${ALIEN_INCLUDE_GGUF:-0}" = "1" ] && [ -f "$ROOT/build/models/alien-coder-1.5b-q4_k_m.gguf" ]; then
    ln -f "$ROOT/build/models/alien-coder-1.5b-q4_k_m.gguf" "$OUT_DIR/alien-coder-1.5b-q4_k_m.gguf"
    TARGETS="$TARGETS alien-coder-1.5b-q4_k_m.gguf"
  fi
  sha256sum $TARGETS > SHA256SUMS.txt
  rm -f SHA256SUMS.txt.sig
  ssh-keygen -Y sign -f "$SIGN_KEY" -n alien-beaker-release SHA256SUMS.txt
  ssh-keygen -Y verify -f "$ROOT/RELEASE_SIGNING_KEY.pub" -I release@alien-beaker -n alien-beaker-release -s SHA256SUMS.txt.sig < SHA256SUMS.txt
  cp "$ROOT/RELEASE_SIGNING_KEY.pub" "$OUT_DIR/RELEASE_SIGNING_KEY.pub"
  cp "$ROOT/build/desktop_welcome.png" "$OUT_DIR/desktop_welcome.png"
  cp "$ROOT/build/desktop_preview.png" "$OUT_DIR/desktop_preview.png"
  if [ -f "$ROOT/build/desktop_model_picker.png" ]; then cp "$ROOT/build/desktop_model_picker.png" "$OUT_DIR/desktop_model_picker.png"; fi
  if [ -f "$ROOT/build/desktop_pair_mobile.png" ]; then cp "$ROOT/build/desktop_pair_mobile.png" "$OUT_DIR/desktop_pair_mobile.png"; fi
  if [ -f "$ROOT/build/desktop_export_mobile.png" ]; then cp "$ROOT/build/desktop_export_mobile.png" "$OUT_DIR/desktop_export_mobile.png"; fi
  if [ -f "$ROOT/build/desktop_real_ai_blackjack.png" ]; then cp "$ROOT/build/desktop_real_ai_blackjack.png" "$OUT_DIR/desktop_real_ai_blackjack.png"; fi
  ls -lh $TARGETS SHA256SUMS.txt SHA256SUMS.txt.sig
  cat SHA256SUMS.txt
)
