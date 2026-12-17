# Alien-Beaker

A Beaker-Browser-style decentralized P2P WASM app-net built natively in **Alien** (`alienlang/alien`) over an embedded **I2P** (`i2pd` SAMv3) router, with a built-in **MCP "60ms Vibe-Compiler"** that lets an LLM inspect, fork, mutate, compile to `wasm32`, sandbox-verify, hot-reload, and re-seed `.i2p` apps live.

## Core Design
- **Transport:** Embedded `i2pd` sidecar (`127.0.0.1:7656` SAMv3) driven by a pure-Alien TCP client (`lib/acr_net.aln`). No custom I2P crypto rewrite. Zero clearnet fallback.
- **App Format:** Forkable content-addressed Beaker drives (`manifest.json`, `app.aln`, `app.wasm`, `ui.aml`) addressed by `.b32.i2p` pubkey + SHA-256 root.
- **Sandbox & Renderer:** Pure-Alien `lib/browser/` AML renderer + `lib/browser/wasm_plugin.aln` zero-ambient-authority WASM runner exposing only 3 gated host capabilities (`ui_patch_aml`, `drive_kv_rw`, `i2p_msg`).
- **MCP Vibe-Compiler:** Pure-Alien JSON-RPC MCP server (`lib/jsonrpc.aln`) exposing `inspect_drive`, `fork_drive`, `compile_verify`, and `hot_reload_and_seed`.
- **v0.2 Offline Single-Binary AI:** Native GGUF / LoRA streaming via `lib/ml_mobile/gguf_stream.aln` with Colab-trained 7B Alien-WASM specialist LoRAs seeded over I2P.
- **Cross-Platform Desktop Shell (`desktop/`):** Zero-network, zero-XAML-RCE **C# .NET 8 / Avalonia 11** browser chrome communicating strictly over stdio JSON-RPC pipes to `build/alien-beaker-desktopd`, with dual Native Whitelist AML + Alien Pixel Buffer rendering and a live Vibe-Compiler drawer.

## Install Signed Binaries (Linux & Windows)

**Linux (`x86_64`):**
```sh
curl -fsSL https://raw.githubusercontent.com/arcticfoxweb/alien-beaker/main/install.sh | sh
```

**Windows (`x64` PowerShell):**
```powershell
irm https://raw.githubusercontent.com/arcticfoxweb/alien-beaker/main/install.ps1 | iex
```

Both installers verify the Ed25519 signature (`SHA256SUMS.txt.sig` against pinned `RELEASE_SIGNING_KEY.pub`) and SHA-256 digest fail-closed before extracting. Archives also carry GitHub Sigstore SLSA provenance attestations (`gh attestation verify <archive> --repo arcticfoxweb/alien-beaker`).

## Quickstart (Build from Source)
```bash
make bootstrap        # shallow-clone pinned alienlang/alien and build native compiler
make bootstrap-i2pd   # rootless userspace install of i2pd 2.49.0 into vendor/i2pd/ (no sudo)
make test             # run all AB-T1..AB-T6 gates (wasm32, drive store, SAMv3, sandbox, MCP, Q8_0 LoRA E2E, Colab dry-run)
make test-live-i2pd   # run pure-Alien --acr --strict-types two-peer WASM drive transfer over live i2pd SAMv3
make mcp-bin          # build standalone zero-libc MCP stdio server (build/alien-beaker-mcp)
make desktop-test     # build alien-beaker-desktopd + run full Avalonia headless E2E & security suite (writes build/desktop_preview.png)
make desktop-run      # launch the Avalonia 11 desktop browser window (Linux/Windows/macOS)
```
