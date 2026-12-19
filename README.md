# Alien Browser

A decentralized P2P WebAssembly app-net browser built on **Alien** (`alienlang/alien`) + **C# Avalonia 11** + an embedded **I2P** (`i2pd` SAMv3) sidecar + a **Kotlin Multiplatform / Jetpack Compose & SwiftUI Mobile Companion** paired end-to-end over **Nostr NIP-44 v2 + BIP-340**.

## Install Signed Binaries (Linux, Windows & Android)

**Linux (`x86_64` Desktop):**
```sh
curl -fsSL https://raw.githubusercontent.com/arcticfoxweb/alien-browser/main/install.sh | sh
```

**Linux Headless Server (`--server` + systemd + Terminal QR):**
```sh
curl -fsSL https://raw.githubusercontent.com/arcticfoxweb/alien-browser/main/scripts/install_server.sh | bash
```

**Windows (`x64` — MSI Installer or PowerShell One-Liner):**
- **MSI Installer (Double-Click Setup Wizard, zero UAC admin prompt):** Download [`AlienBrowser-0.5.0-x64.msi`](https://github.com/arcticfoxweb/alien-browser/releases/latest) (full Welcome -> Install -> Progress -> Complete + Launch wizard; bundles native `alien-wasmc.exe`, `alien-touch-export.exe`, and `llama-server.exe` with 1-click built-in `Alien Coder 1.5B` fast laptop AI (`941 MB`, SHA-256 verified), custom `.gguf` loader, Ollama/LM Studio, Cloud API key, 5-tool MCP, 1-click native Android/iOS export, and opt-in Nostr `PAIR MOBILE`).
- **PowerShell (`irm`):**
```powershell
irm https://raw.githubusercontent.com/arcticfoxweb/alien-browser/main/install.ps1 | iex
```

**Android (`mobile/` — Kotlin Multiplatform + Jetpack Compose):**
- Download signed [`AlienBrowser-0.5.0-android.apk`](https://github.com/arcticfoxweb/alien-browser/releases/latest), tap **OPEN QR SCANNER** (or type the 8-char pairing code from Desktop **PAIR MOBILE** / `AlienBrowser --server`).
- **iOS (`mobile/iosApp/`):** SwiftUI + `AVCaptureSession` QR scanner sharing `mobile/shared/` KMP core (Apple App Store Rule 2.5.2 compliant — zero `.wasm` downloaded or executed on phone).

All desktop installers verify the Ed25519 detached signature (`SHA256SUMS.txt.sig` against pinned `RELEASE_SIGNING_KEY.pub`) and SHA-256 checksum fail-closed before extracting, and automatically install the portable **Agent Skill Pack** to `~/.agents/skills/alien-browser/SKILL.md` (compatible with Claude Code, Cursor, Windsurf, Codex, and Antigravity).

## Core Design
- **1-Click Native iOS (Swift 6 SwiftUI) & Android (Jetpack Compose) Export (`EXPORT APP` & MCP `export_mobile_native`):** Powered by **Alien `f187a491` + AlienTouch Wave-3**, click **EXPORT APP** (or call MCP tool #5 `export_mobile_native`) on *any* `.b32.i2p` app to emit standalone, zero-Alien-runtime **Android Gradle Jetpack Compose M3** and **iOS Swift 6 SwiftUI + XcodeGen** projects in `< 10 ms` — natively on both Windows and Linux with zero C compiler needed.
- **Opt-In Nostr Mobile Pairing (`PAIR MOBILE` & `--server`):** Pair Android/iOS to your Desktop or VPS over E2E-encrypted **NIP-44 v2 + BIP-340 Schnorr** (`kind: 24133` ephemeral RPC + 5-min TTL `kind: 30078` short-code rendezvous wiped on claim). Zero port forwarding, zero clearnet to guest apps, 1-click `REVOKE` kill switch. All I2P, WASM sandboxes, and local AI stay on your host; the phone renders strictly whitelisted 12-tag native AML controls (zero WebView/JS).
- **Real Built-In Laptop AI + 4-Mode Model Picker:** Ships bundled `llama-server` (`127.0.0.1` only) with 1-click SHA-256 verified **Alien Coder 1.5B** (`941 MB`, `26+ tok/s` CPU), custom `.gguf`, Ollama/LM Studio auto-scan, Cloud API keys, and external MCP (`alien-browser-mcp`).
- **Forkable Landing App (`apps/hello_drive/`):** First screen explains Alien Browser, tests live zero-import WASM events, and stays read-only while cloning cleanly into your own `.b32.i2p` app on demand.
- **Tactical Avalonia 11 Desktop + Live Disk Hot-Reload (`desktop/`):** Sharp `0px` matte obsidian/amber/green HUD, 8 isolated `BrowserShell` tabs, `AI BUILDER` / `CODE (.ALN)` / `CONNECT AI`, and debounced `FileSystemWatcher` on `build/drives/` so IDE saves or external MCP edits auto-compile & refresh live in ~100 ms.
- **Zero-Ambient-Authority Sandbox:** Guest `.wasm` applets execute inside Alien's fuel-metered `lib/wasm.aln` interpreter with **0** raw OS/socket/DNS imports — only 3 gated capabilities (`ui_patch_aml`, `drive_kv_rw`, `i2p_msg`).
- **Transport & Storage:** Embedded `i2pd` sidecar (`127.0.0.1:7656` SAMv3, zero clearnet fallback) + crash-atomic dual-slot `AOSOPFS1` (CRC-32C) storage.

## Quickstart (Build from Source)
```bash
make bootstrap        # shallow-clone pinned alienlang/alien and build native compiler
make bootstrap-i2pd   # rootless userspace install of i2pd 2.49.0 into vendor/i2pd/ (no sudo)
make test             # run all core Alien gates (wasm32, drive store, SAMv3, sandbox, MCP)
make desktop-test     # build alien-browser-desktopd + run Avalonia headless E2E, Nostr & security suites
make desktop-run      # launch the Avalonia 11 desktop browser window (Linux/Windows/macOS)
cd mobile && ./gradlew :shared:jvmTest :androidApp:assembleRelease  # Kotlin KMP cross-stack E2E + Android APK
```
