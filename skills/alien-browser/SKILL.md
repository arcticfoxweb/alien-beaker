---
name: alien-browser
description: Build, fork, compile, and live hot-reload zero-import WebAssembly (.wasm) apps for Alien Browser over I2P (.b32.i2p) using the alien-browser-mcp server and Alien (--strict-types --wasm-embedded) + AML markup. Load whenever creating, modifying, debugging, or auditing Alien Browser decentralized apps.
---

# Alien Browser Developer Skill Pack (`alien-browser-mcp`)

You are building decentralized, zero-clearnet, zero-import WebAssembly apps for **Alien Browser** using the **Alien** language (`--target wasm32-web -O1 --wasm-embedded --strict-types`) and **AML** (Alien Markup Language).

When you run `hot_reload_and_seed` via `alien-browser-mcp` (or edit `build/drives/<addr>.b32.i2p/app.aln` on disk), any open **Alien Browser** desktop window automatically detects the crash-atomic `AOSOPFS1` update and **live hot-reloads in ~100 ms**.

---

## 1. Security & Sandbox Invariants (Fail-Closed)
1. **Zero Host Imports:** NEVER emit `(extern-c ...)` or `(wasm-import ...)`. Alien Browser refuses to instantiate any `.wasm` module with non-empty imports.
2. **Zero Clearnet / HTML / JS:** NEVER emit HTML (`<div>`, `<script>`, `onclick`), CSS strings, or `http://` / `https://` URLs. Only declarative `(aml 1 ...)` S-expressions are rendered.
3. **Strictly 3 Host Capabilities:** Apps operate solely within `ui_patch_aml` (declarative AML UI), `drive_kv_rw` (origin-scoped `AOSOPFS1` KV), and `i2p_msg` (canonical 52-char `.b32.i2p` messaging).

---

## 2. Standard MCP Development Loop (`alien-browser-mcp`)

Configure your agent client (`Claude Desktop`, `Cursor`, `Windsurf`, `Claude Code`) with:
```json
{
  "mcpServers": {
    "alien-browser": {
      "command": "alien-browser-mcp",
      "args": []
    }
  }
}
```

Always follow this 5-tool loop:
1. **`inspect_drive(drive_addr)`** — Read the drive's manifest, existing `app.aln`, `ui.aml`, and built-in cheatsheet.
2. **`fork_drive(src_addr, new_name, key_seed)`** — If the target drive is read-only (or you want a clean branch), fork it into a writable local `.b32.i2p` drive first.
3. **`compile_verify(new_aln, event_input)`** — Compiles in `~80 ms` with `--target wasm32-web -O1 --wasm-embedded --strict-types`, verifies 0 imports, and runs `render_aml(event_input)` in the fuel-metered sandbox. If it returns `ok: false`, read `diagnostics` and fix immediately.
4. **`hot_reload_and_seed(drive_addr, new_version, new_aln, event_input)`** — Compiles, verifies, writes crash-atomic dual-slot `AOSOPFS1` to `build/drives/<drive_addr>/`, and triggers **automatic live hot-reload** in the open Alien Browser window!
5. **`export_mobile_native(drive_addr, target, app_name, package, mode)`** — Exports any `.b32.i2p` app (or native AlienTouch `(def view ...)` source) in `<15 ms` directly to standalone, zero-Alien-runtime **Android (Kotlin + Jetpack Compose M3)** and/or **iOS (Swift 6 + SwiftUI)** Gradle + Xcode projects under `build/exports/<AppName>/`!

---

## 3. Canonical Alien Guest App Template (`--strict-types`)

Every guest app MUST export `render_aml` with exact C-ABI pointer/length signature (`in-ptr int` — never `any`!) and `(def main () -> i64 0)`:

```lisp
(def app-add ((a i64) (b i64)) -> i64
  (fx+ a b))

(def app-render ((in-ptr int) (in-len i64) (out-buf int) (out-cap i64)) -> i64 !ffi
  (cond
    ((or (fx< in-len 0) (fx< out-cap 0) (fx> in-len 32768) (ffi-ptr-null? in-ptr) (ffi-ptr-null? out-buf)) -1)
    (t
     (let* ((ev (if (fx> in-len 0) (ffi-read-str in-ptr in-len) "init"))
            (body
              (cond
                ((equal ev "btn:Refresh Status") "Status refreshed inside zero-import WASM sandbox!")
                (t (cat "Active Event: " ev))))
            (aml (cat "(aml 1 (head (title \"My I2P App\") (caps none) "
                      "(theme (style p (bg #0d1117) (fg #e6edf3) (pad 16px)))) "
                      "(view (page :style p "
                      "(h1 \"My Decentralized App\") "
                      "(p \"" body "\") "
                      "(btn \"Refresh Status\"))))"))
            (n (len aml)))
       (if (fx> n out-cap)
         -1
         (progn
           (ffi-write-bytes out-buf out-cap aml)
           n))))))

(export-c "add_i32" app-add ((a i32) (b i32)) -> i32)
(export-c "render_aml" app-render ((in-ptr c-ptr) (in-len i32) (out-buf c-ptr) (out-cap i32)) -> i32)
(def main () -> i64 0)
```

---

## 4. Whitelisted AML 1 UI Grammar & Interactive Events

Both Alien's native `BrowserShell` pixel renderer, the Avalonia desktop native AML renderer, AND the Kotlin Multiplatform / SwiftUI mobile companion enforce a strict whitelist:
- **Root:** `(aml 1 (head (title "...") (caps none) (theme (style <name> (bg #RRGGBB) (fg #RRGGBB) (pad 16px)))) (view (page :style <name> ...)))`
- **Allowed View Tags:** `page`, `box`, `vstack`, `hstack`, `vbox`, `hbox`, `h1`, `h2`, `h3`, `p`, `btn`, `input`
- **Colors:** Strictly `#RRGGBB` or `#RGB` hex (no `rgb()`, no CSS strings).
- **Interactive Buttons:** Clicking `(btn "Send Message")` invokes your WASM `render_aml` with `ev = "btn:Send Message"` and repaints live!
- **Performance & Size Tips (Alien `f187a491`+):**
  - Mark private helpers `def-` (unlocks guard elision, unboxed calls, and dead-code pruning).
  - Use `!strbuf` instead of repeated `cat` inside loops (`O(n)` vs `O(n^2)`), and `(len m)` instead of `(len (map-keys m))`.
  - Use `--wasm-strip --wasm-compact --wasm-no-eh` for ultra-lean standalone `.wasm` builds.
- **Native Mobile Export (AlienTouch Wave-3):** Standalone native Alien UI apps (using `init`/`update`/`view`) can also be emitted directly to zero-runtime Kotlin Jetpack Compose (`examples/touch/emit_kotlin.aln`) or Swift 6 SwiftUI (`examples/touch/emit_swift.aln`).
- **Compatibility Tip:** Avoid `:id` attributes on `(btn ...)` so your AML renders identically in both **Native AML** mode and **Alien Pixels (`BrowserShell`)** mode.

---

## 5. Top Alien `--strict-types` Pitfalls & Instant Fixes

| Pitfall | Fix |
|---|---|
| `(begin ...)` unbound | Use `(progn ...)` |
| `(fx+ x 1)` type error (`int` vs `i64`) | Annotate arithmetic params as `(x i64)`, only `c-ptr` params as `(in-ptr int)` |
| `any` type forbidden under `--strict-types` | Use concrete types (`i64`, `int`, `str`, `bool`) |
| `ERR_UNKNOWN_KEY: unknown style key id` | Omit `:id` on `(btn "Label")` — match on `(equal ev "btn:Label")` |
| `vectorp` or `keys` unbound | Use `vecp` and `map-keys` |
| Unescaped `"` inside AML strings | Always escape quotes inside `(cat ...)` as `\"` |
| Ambient host import rejected | Never emit `(extern-c ...)` — pure logic + `ffi-read-str`/`ffi-write-bytes` only |

See `examples/dark_i2p_chat.aln` and `examples/p2p_notes_vault.aln` alongside this skill for verified, compile-ready starting templates.
