# Alien-Beaker v0.2: Decentralized `.b32.i2p` Model & LoRA Mesh

## 1. Thesis: Intelligence as Forkable P2P Drives (Zero Cloud APIs)

In **Alien-Beaker v0.1**, any external LLM (Claude, GPT, local Ollama) connects over stdio MCP (`build/alien-beaker-mcp`) to inspect, fork, compile (`~85 ms` `--strict-types` `wasm32`), hot-reload, and seed `.b32.i2p` apps.

In **Alien-Beaker v0.2**, **models and LoRA adapters are themselves content-addressed `.b32.i2p` Beaker Drives**:
- **Zero Python, zero Docker, zero clearnet API keys** inside the browser.
- Pure-Alien GGUF v3 streaming (`ml_mobile.gguf_stream`) + bit-exact `Q8_0 x A8_32` quantized inference (`ml_mobile.kernels_q8`) wired in `src/local_llm.aln`.
- **1 Base Model + Swappable ~50 MB Domain LoRAs** per tab/app (e.g., `alien-wasm-ui`, `i2p-crypto-audit`, `aml-design`), verified by SHA-256 content root and strict `.b32.i2p` provenance before loading.

---

## 2. Two-Tier Decentralized Inference Topology

```
┌─────────────────────────────────────────────────────────────────────────┐
│  LOCAL ALIEN-BEAKER NODE (Zero Clearnet — Loopback SAMv3 127.0.0.1:7656)│
│                                                                         │
│  [1] Local CPU Tier (Always Offline)                                    │
│      src/local_llm.aln                                                  │
│        ├── ml_mobile.gguf_stream  (GGUF v3 header + tensor streaming)   │
│        ├── ml_mobile.kernels_q8   (Q8_0 x A8_32 bit-exact GEMV)         │
│        └── Hot-swapped `.b32.i2p` LoRA adapter (~50 MB Q8_0 GGUF)       │
│              └── Drives MCP `fork_drive` -> `hot_reload_and_seed`       │
│                                                                         │
│  [2] Anonymous I2P GPU Peer Tier (Optional Heavyweight 32B Coding)      │
│      src/i2p_sam.aln (SAMv3 STREAM CONNECT -> <gpu-peer>.b32.i2p)       │
│        └── Remote Alien Peer running `lib/ml/awq_gptq_serve.aln`        │
│              ├── W4A16 AWQ/GPTQ Tensor-Core decode (`awq-decode-step!`) │
│              ├── FP8-E4M3FN paged KV cache (`ml.cuda_paged_attn`)       │
│              └── Returns raw `.aln` candidate -> verified locally by    │
│                  `alien --target wasm32-web --strict-types` (zero trust)│
└─────────────────────────────────────────────────────────────────────────┘
```

### Why Zero-Trust Remote Inference Actually Works Here
An anonymous `.b32.i2p` GPU peer serving `Qwen3-32B-AWQ` via `vendor/alien/lib/ml/awq_gptq_serve.aln` **does not need to be trusted**:
1. The remote GPU peer NEVER touches your private drive keys or executes code.
2. It only returns untrusted `.aln` text over an end-to-end encrypted I2P tunnel.
3. Your local `Alien-Beaker` node compiles that text locally (`--target wasm32-web --wasm-embedded --strict-types`), verifies **0 ambient host imports** (`src/host_caps.aln`), and executes it inside a fuel-metered WASM sandbox with strictly 3 gated capabilities (`ui_patch_aml`, `drive_kv_rw`, `i2p_msg`).

---

## 3. Model & LoRA Drive Wire Spec (`ABDRV1` + `GGUF v3`)

| Field | Value / Rule |
|---|---|
| Addressing | Canonical 52-char RFC 4648 lowercase base32 `.b32.i2p` (`drive_schema/b32-i2p-from-pubkey`) |
| Persistence | Dual-slot crash-atomic `AOSOPFS1` with Castagnoli CRC-32C (`src/drive_store.aln`) |
| Model Format | Standard `GGUF v3` parsed incrementally via `ml_mobile.gguf_stream/gguf-parse-header` |
| Quantization | `Q8_0` (dtype `8`, 34 B/block) × AMPK `A8_32` (36 B/block) via `ml_mobile.kernels_q8/q8-0-gemv` |
| Provenance Gate | `local_llm/local-llm-attach-lora` rejects non-`.b32.i2p` URLs, architecture mismatches, or shape mismatches **fail-closed** |

---

## 4. Training & Seeding New Specialist LoRAs (`scripts/colab_train_alien_lora.py`)

Because Alien is an emerging language not heavily represented in base LLM weights, `scripts/colab_train_alien_lora.py` uses **RLVR (Reinforcement Learning with Verifiable Rewards / GRPO)** with the real Alien compiler as the exact oracle:
1. **Stage 1 (QLoRA SFT):** Harvests clean `.aln` modules from `vendor/alien/` (`lib/browser`, `lib/ml_mobile`, `examples/alien_browser`, `lib`) + cheatsheet-grounded guest app examples.
2. **Stage 2 (GRPO / RLVR):** Generates candidate Alien guest apps and grades each with `alien --target wasm32-web -O1 --wasm-embedded --strict-types`:
   - `+0.5`: balanced S-expressions
   - `+1.0`: compiles cleanly to `wasm32` under `--strict-types`
   - `+1.0`: exports `render_aml` with valid `(aml 1 ...)` UI markup
   - `-0.5`: any forbidden `(extern-c ...)` / `(wasm-import ...)` ambient import attempt
3. **Export & Seed:** Convert adapter to `Q8_0` GGUF (`convert_lora_to_gguf.py --outtype q8_0`), pack into an `ABDRV1` drive, and seed over `scripts/run_i2pd.sh` (`127.0.0.1:7656`).

---

## 5. Verification Commands

```bash
# Pure-Alien GGUF v3 + Q8_0 LoRA + 100% offline Fork-by-Prompt -> wasm32 -> PNG -> AOSOPFS1 E2E:
./vendor/alien/build/alien-run --lib-dir build/lib tests/test_local_llm.aln

# CPU-only sanity verification of Colab corpus harvesting + real Alien wasm32 RLVR oracle:
python3 scripts/colab_train_alien_lora.py --dry-run
```
