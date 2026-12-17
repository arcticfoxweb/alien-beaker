# Alien-Beaker v0.2 Colab GPU LoRA Run Report (`NVIDIA L4`)

## Run Summary
- **Hardware:** Google Colab `NVIDIA L4` (`23,034 MiB`, `torch.bfloat16`)
- **Base Model:** `Qwen/Qwen2.5-Coder-7B-Instruct` (4-bit NF4 QLoRA, `r=16`, `lora_alpha=32`, all 7 attention+MLP projections, `392` LoRA tensors)
- **Compiler Oracle on Colab VM:** Pinned statically-linked `alien` + `alien-compiler` ELF x86-64 binaries uploaded directly to `/content/work/` (`--target wasm32-web -O1 --wasm-embedded --strict-types`)
- **Corpus:** 76 records (`36` locally compiler-verified diverse Alien-Beaker guest apps weighted 3x + `40` clean `vendor/alien` modules = `148` weighted SFT sequences)
- **Wall Time:** `1308.3 s` (~21.8 min; Colab session terminated immediately on completion)
- **Saved Local Adapter (`build/colab_artifacts/stage2_rlvr_lora/`, gitignored):** `adapter_model.safetensors` (`161.5 MB`, `392` tensors, `sha256: 93ef3a1f62fd60b69cbfa034...`)

---

## Results: Before vs After

| Stage | Held-Out Blind Eval (`n=10`) | Live RLVR Rollouts (`12 × G=4 = 48`) | Hallucinated HTML/JS/CSS |
|---|---|---|---|
| **0. Baseline 0-Shot (`+ cheatsheet`)** | `6/10` (`60%`), mean `1.50` | — | **3/4 failures** (`</script>`, `:onclick`, CSS `'background-color...'`) |
| **1. Stage-1 QLoRA SFT (`2 ep`, loss `0.4028 -> 0.2326`)** | `6/10` compiled at `360`-tok cap (`0` syntax/HTML hallucinations!) | — | **0/10** |
| **2. Stage-2 RLVR/GRPO (`max_new_tokens=420`, `temp=0.75`)** | `6/10` at `360`-tok cap; **4/4 misses were pure truncation at token 360** | **`48/48` (`100.0%`, mean `2.50`)** | **0/48 (`0%`)** |

### Key Finding (Eval Token Budget Bug Caught & Fixed)
- Baseline 0-shot genuinely failed by leaking web/JS idioms (`</script>`, `(button :style '...')`, `:onclick "resolveAddr()"`).
- After SFT, the adapter completely eliminated HTML/JS hallucinations (**`48/48` = `100%` compile pass at `max_new_tokens=420` across all 12 GRPO steps!**).
- All 4 misses in the held-out eval (`eval_04_radio`, `eval_05_escrow`, `eval_06_pomodoro`, `eval_08_dns`) emitted valid dual-export (`add_i32` + `render_aml`) Alien WASM apps that simply clipped right at `max_new_tokens=360` on the closing `)` of `(export-c "render_aml" ...)`. Fixed to `max_new_tokens=512` in `scripts/colab_train_alien_lora.py`.

---

## Live End-to-End Verification Through `build/alien-beaker-mcp`

Feeding the LoRA's blind held-out output for `eval_02_whistle` (where 0-shot base Qwen hallucinated `</script>`!) directly into our standalone zero-libc `build/alien-beaker-mcp` stdio server (`compile_verify`):

```text
[LIVE MCP VERIFY eval_02_whistle] ok=True stage=verified compile_ms=108 wasm_bytes=19294 fuel=2919
  preview_aml: (aml 1 (head (title "I2P Whistleblower Box") (caps none) (theme (style p (bg #09090b) (fg #fafafa) (pad 12px)))) (view (page :style p (h1 "Zero-Knowledge Tip Box") (p "Payload (14 B): tip-42.b32.i2p") (btn "Submit Report"))))
```
