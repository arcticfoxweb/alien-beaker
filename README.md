# Alien Browser

A decentralized P2P WebAssembly app-net browser built on **Alien** (`alienlang/alien`) + **C# Avalonia 11** + an embedded **I2P** (`i2pd` SAMv3) sidecar, featuring a **Cursor-style AI Dev Agent Chat sidebar**, a forkable **Welcome** landing app, and a built-in **MCP "100ms Vibe-Compiler"** server.

## Install Signed Binaries (Linux & Windows)

**Linux (`x86_64`):**
```sh
curl -fsSL https://raw.githubusercontent.com/arcticfoxweb/alien-browser/main/install.sh | sh
```

**Windows (`x64` — MSI Installer or PowerShell One-Liner):**
- **MSI Installer (Double-Click Setup Wizard, zero UAC admin prompt):** Download [`AlienBrowser-0.3.0-x64.msi`](https://github.com/arcticfoxweb/alien-browser/releases/latest) (full Welcome -> Install -> Progress -> Complete + Launch wizard; bundles native `alien-wasmc.exe` + `llama-server.exe` with 1-click built-in `Alien Coder 1.5B` fast laptop AI (`941 MB`, SHA-256 verified), custom `.gguf` loader, Ollama/LM Studio, Cloud API key, and MCP support).
- **PowerShell (`irm`):**
```powershell
irm https://raw.githubusercontent.com/arcticfoxweb/alien-browser/main/install.ps1 | iex
```

Both installers verify the Ed25519 detached signature (`SHA256SUMS.txt.sig` against pinned `RELEASE_SIGNING_KEY.pub`) and SHA-256 checksum fail-closed before extracting, and automatically install the portable **Agent Skill Pack** to `~/.agents/skills/alien-browser/SKILL.md` (compatible with Claude Code, Cursor, Windsurf, Codex, and Antigravity).

## Core Design
- **Forkable Landing App (`apps/hello_drive/`):** First screen every user gets explains Alien Browser, tests live zero-import WASM events, and can be forked & rewritten immediately via the sidebar.
- **Cursor-Style Agent Sidebar + Live Disk Hot-Reload (`desktop/`):** Zero-network, zero-XAML-RCE **Avalonia 11 / `.NET 8`** desktop chrome with `Agent Chat`, `Source (.aln)` editor, `MCP Setup`, and a debounced `FileSystemWatcher` on `build/drives/` so external `alien-browser-mcp` edits or direct IDE saves (`Ctrl+S` on `app.aln`) **auto-compile to `wasm32` and live hot-reload the open window in ~100 ms**.
- **Portable Agent Skill Pack (`skills/alien-browser/SKILL.md`):** Teaches any local LLM agent exact `--strict-types --wasm-embedded` Alien templates, whitelisted AML grammar, compiler pitfalls, and the 4-tool MCP dev loop, with verified starter apps in `skills/alien-browser/examples/`.
- **Zero-Ambient-Authority Sandbox:** Guest `.wasm` applets execute inside Alien's fuel-metered `lib/wasm.aln` interpreter with **0** raw OS/socket/DNS imports — only 3 gated capabilities (`ui_patch_aml`, `drive_kv_rw`, `i2p_msg`).
- **Transport:** Embedded `i2pd` sidecar (`127.0.0.1:7656` SAMv3) driven by a pure-Alien TCP client (`src/i2p_sam.aln`). Zero clearnet fallback.
- **Storage & MCP:** Content-addressed `.b32.i2p` app drives persisted in dual-slot crash-atomic `AOSOPFS1` (CRC-32C), plus standalone `alien-browser-mcp` JSON-RPC 2.0 server for external LLMs (Claude Desktop, Cursor, Windsurf).

## Quickstart (Build from Source)
```bash
make bootstrap        # shallow-clone pinned alienlang/alien and build native compiler
make bootstrap-i2pd   # rootless userspace install of i2pd 2.49.0 into vendor/i2pd/ (no sudo)
make test             # run all core Alien gates (wasm32, drive store, SAMv3, sandbox, MCP, Q8_0 LoRA E2E)
make test-live-i2pd   # run pure-Alien --acr --strict-types two-peer WASM drive transfer over live i2pd SAMv3
make desktop-test     # build alien-browser-desktopd + run Avalonia headless E2E & security suite
make desktop-run      # launch the Avalonia 11 desktop browser window (Linux/Windows/macOS)
```
