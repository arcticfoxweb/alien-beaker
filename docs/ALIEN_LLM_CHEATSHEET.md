# Alien-Beaker LLM Guest App Cheatsheet (`wasm32-web --wasm-embedded --strict-types`)

Write 100% pure S-expression Alien guest apps with ZERO host imports.
The browser invokes your exported `render_aml` inside a fuel-metered Wasm sandbox and renders the returned AML string directly to pixels.

## Required Guest App Template
```lisp
(def app-render ((in-ptr int) (in-len i64) (out-buf int) (out-cap i64)) -> i64 !ffi
  (cond
    ((or (fx< in-len 0) (fx< out-cap 0) (fx> in-len 32768) (ffi-ptr-null? in-ptr) (ffi-ptr-null? out-buf)) -1)
    (t
     (let* ((ev (ffi-read-str in-ptr in-len))
            (aml (cat "(aml 1 (head (title \"My App\") (caps none) "
                      "(theme (style p (bg #0d1117) (fg #e6edf3) (pad 12px)))) "
                      "(view (page :style p (h1 \"Title\") (p \"Event: " ev "\"))))"))
            (n (len aml)))
       (if (fx> n out-cap) -1 (progn (ffi-write-bytes out-buf out-cap aml) n))))))

(export-c "render_aml" app-render ((in-ptr c-ptr) (in-len i32) (out-buf c-ptr) (out-cap i32)) -> i32)
(def main () -> i64 0)
```

## Rules & Idioms
- Fixnum ops: `fx+`, `fx-`, `fx*`, `fx=`, `fx<`, `fx<=`, `fx>`, `fx>=`.
- Strings: `(cat a b ...)`, `(len s)`, `(sub s start end)`, `(str n)`, `(equal a b)`.
- Bindings: `(let ((a 1)) ...)` or sequential `(let* ((a 1) (b (fx+ a 1))) ...)`.
- Control flow: `(if cond then else)`, `(cond (c1 e1) (c2 e2) (t fallback))`, tail-recursive helpers (no mutable loops needed).
- AML markup: `(aml 1 (head (title "...") (caps none) (theme (style p (bg #090c10) (fg #d8e0e7) (pad 20px)) (style card (bg #10151c) (fg #d8e0e7) (pad 12px)) (style status (bg #0c1712) (fg #cde8d6) (pad 12px)))) (view (page :style p (h1 "...") (box :style card (h2 "...") (p "...")) (box :style status (h3 "LIVE STATUS") (p "...")) (input :placeholder "...") (hstack (btn "...") (btn "...")))))`.
- Allowed AML view tags ONLY: `page`, `box`, `vstack`, `hstack`, `h1`, `h2`, `h3`, `p`, `btn`, `input`. Clicking `(btn "Foo")` sends `"btn:Foo"` to `render_aml`; pressing Enter in `(input ...)` sends the typed string.
- Security: NEVER emit `(extern-c ...)`, HTML, JS, CSS, or host imports; zero ambient imports are enforced fail-closed before execution.
