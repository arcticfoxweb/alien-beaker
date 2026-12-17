#!/usr/bin/env python3
"""Build a standalone, zero-WSL2 native Windows x64 Alien-to-WASM32 compiler (`alien-wasmc.exe`).

Extracts the minimal code-reachable wasm32-only compiler subset from `vendor/alien/src/xa_compiler_all.aln`,
stubs the 3 unused JIT sandbox calls (zero JIT is ever invoked for AOT wasm32 compilation), cross-compiles
to Win64 COFF, and links with our zero-CRT `scripts/win64_entry.c` Win32 argv trampoline via rootless lld-link-18.
Caches the resulting binary by SHA-256 of inputs under `build/cache/alien-wasmc.exe` for instant rebuilds.
"""
import hashlib
import os
import re
import shutil
import subprocess
import sys
from collections import deque
from pathlib import Path


def parse_top_forms(src: str) -> list[str]:
    forms: list[str] = []
    n = len(src)
    i = 0
    while i < n:
        while i < n and (src[i] in " \t\r\n" or src[i] == ";"):
            if src[i] == ";":
                j = src.find("\n", i)
                i = n if j < 0 else j + 1
            else:
                i += 1
        if i >= n:
            break
        st = i
        if src[i] == "(":
            d = 0
            in_str = False
            esc = False
            while i < n:
                c = src[i]
                if in_str:
                    if esc:
                        esc = False
                    elif c == "\\":
                        esc = True
                    elif c == '"':
                        in_str = False
                    i += 1
                else:
                    if c == ";":
                        j = src.find("\n", i)
                        i = n if j < 0 else j + 1
                    elif c == '"':
                        in_str = True
                        i += 1
                    elif c == "(":
                        d += 1
                        i += 1
                    elif c == ")":
                        d -= 1
                        i += 1
                        if d == 0:
                            break
                    else:
                        i += 1
            forms.append(src[st:i])
        else:
            j = src.find("\n", i)
            i = n if j < 0 else j + 1
    return forms


def main() -> int:
    if len(sys.argv) != 2:
        print("Usage: build_win_wasmc.py <out-exe-path>", file=sys.stderr)
        return 2

    root = Path(__file__).resolve().parent.parent
    out_exe = Path(sys.argv[1]).resolve()
    comp_src = root / "vendor/alien/src/xa_compiler_all.aln"
    comp_bin = root / "vendor/alien/build/alien-compiler"
    entry_c = root / "scripts/win64_entry.c"
    winlink = root / "vendor/winlink"
    lld_link = winlink / "usr/bin/lld-link-18"
    mlib = winlink / "usr/x86_64-w64-mingw32/lib"

    # Content-addressed cache key so repeated release builds reuse alien-wasmc.exe in 0.1s
    h = hashlib.sha256()
    for p in (comp_src, entry_c, Path(__file__)):
        h.update(p.read_bytes())
    cache_key = h.hexdigest()[:16]
    cache_dir = root / "build/cache"
    cache_exe = cache_dir / f"alien-wasmc-{cache_key}.exe"

    if cache_exe.is_file():
        out_exe.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(cache_exe, out_exe)
        print(f"[CACHE HIT] Reused native Win64 {out_exe.name} ({out_exe.stat().st_size:,} B)")
        return 0

    work = root / "build/win_wasmc_work"
    work.mkdir(parents=True, exist_ok=True)

    src = comp_src.read_text()
    # 1. Stub the 3 unused JIT sandbox calls
    src = src.replace(
        "(res (xa-jit-sandbox (nth 0 spec) (nth 1 spec) (nth 2 spec) (nth 3 spec) (nth 4 spec) (nth 5 spec)))",
        '(res (if (null spec) (vec \'ok (cons nil nil)) (vec \'err "JIT disabled")))',
    )
    src = src.replace(
        '(fx= (len (xa-jit-sandbox-stats nil (cat "__xam_probe" (bytes-byte 0)) nil "none" 1 1)) 2)',
        "nil",
    )
    src = src.replace(
        "(xa-jit-sandbox-stats bundle fn args (xa-umac-scratch-caps) 67108864 cap)",
        '(if (fx< cap -999999) (vec \'ok (cons nil (cons nil nil)) 0 0) (vec \'err "User defmacro JIT disabled" 0 0))',
    )
    # 2. Prune x86-64, aarch64, and freestanding dispatch arms
    src = src.replace(
        "(xa-obj-finish-x64 (nth 0 prep) (nth 1 prep) (nth 2 prep) (nth 3 prep) (nth 4 prep)\n"
        "         lib-p pfx (nth 5 prep) (nth 6 prep) td nursery-bytes check-p)",
        '(error "wasm32-only compiler")',
    )
    src = src.replace(
        "(xa-obj-finish-a64 (nth 0 prep) (nth 1 prep) (nth 2 prep) (nth 3 prep) (nth 4 prep)\n"
        "         lib-p pfx minos sdk (nth 5 prep) (nth 6 prep) td nursery-bytes check-p)",
        '(error "wasm32-only compiler")',
    )
    src = src.replace("(xa-fs-compile-cli av)", '(error "freestanding not supported")')

    # 3. Strip explicit !jit effect annotations from def headers
    out_lines = []
    for line in src.splitlines():
        if "!jit" in line and not line.lstrip().startswith(";"):
            line = re.sub(r"\s*!jit\b", "", line)
            line = re.sub(r"(\(def-?\s+\S+\s+\([^)]*\))\s+\(\s*\)", r"\1", line)
        # Replace parallel worker-pool `(pmap-vec ...)` calls with sequential `(xa-win-seq-map-vec ...)`
        # so standalone Win64 AOT wasm32 compilation never touches the OS thread pool.
        if "(pmap-vec " in line and not line.lstrip().startswith(";"):
            line = line.replace("(pmap-vec ", "(xa-win-seq-map-vec ")
        out_lines.append(line)
    cleaned = "\n".join(out_lines) + "\n"

    # 4. Shake unreachable defs (keeping macros, non-defs, and complete xa-std-* embedded stdlib)
    forms = parse_top_forms(cleaned)
    str_com_re = re.compile(r'"(?:\\.|[^"\\])*"|;[^\n]*')
    ident_re = re.compile(r"[A-Za-z_][A-Za-z0-9_?!/+*<>=.-]*")
    def_re = re.compile(r"^\(\s*(def-?|defun|defun-local|defmacro)\s+([^\s()]+)")

    def_map: dict[str, list[int]] = {}
    always_keep: list[int] = []
    for idx, f in enumerate(forms):
        m = def_re.match(f)
        if m and m.group(1) != "defmacro":
            nm = m.group(2)
            def_map.setdefault(nm, []).append(idx)
            if nm.startswith("xa-std-"):
                always_keep.append(idx)
        else:
            always_keep.append(idx)

    visited = set(always_keep)
    q = deque(always_keep)
    for idx in def_map.get("xa-compile-air-obj-cli", []):
        if idx not in visited:
            visited.add(idx)
            q.append(idx)

    while q:
        idx = q.popleft()
        code_only = str_com_re.sub(" ", forms[idx])
        for tok in set(ident_re.findall(code_only)):
            if tok in def_map:
                for nxt in def_map[tok]:
                    if nxt not in visited:
                        visited.add(nxt)
                        q.append(nxt)

    slim_aln = work / "xa_compiler_wasm_slim.aln"
    slim_aln.write_text("\n".join(forms[k] for k in sorted(visited)) + "\n")

    main_aln = work / "win_wasm_main.aln"
    main_aln.write_text(
        "(def xa-win-seq-map-vec-go (fn v i n acc)\n"
        "  (if (fx>= i n)\n"
        "    (xa-air-list-to-vec (reverse acc))\n"
        "    (xa-win-seq-map-vec-go fn v (fx+ i 1) n (cons (funcall fn (at v i)) acc))))\n"
        "(def xa-win-seq-map-vec (fn v)\n"
        "  (xa-win-seq-map-vec-go fn v 0 (vec-len v) nil))\n"
        "(def xa-cli-main () -> i64 (!io !fs !exec !try)\n"
        "  (let ((_ (xa-compile-air-obj-cli))) 0))\n"
        "(def main () -> i64 (!io !fs !exec !try)\n"
        "  (xa-cli-main))\n"
    )
    manifest = work / "slim.manifest"
    manifest.write_text(f"{slim_aln.resolve()}\n{main_aln.resolve()}\n")

    entry_obj = work / "win64_entry.obj"
    wasmc_obj = work / "alien-wasmc.win64.obj"
    subprocess.run(
        [
            "clang-18",
            "--target=x86_64-pc-windows-msvc",
            "-O2",
            "-fno-stack-protector",
            "-mno-stack-arg-probe",
            "-c",
            str(entry_c),
            "-o",
            str(entry_obj),
        ],
        check=True,
    )

    print(f"[win-wasmc] Cross-compiling slim wasm32-only compiler ({len(visited)}/{len(forms)} forms)...")
    subprocess.run(
        [
            "nice",
            "-n",
            "10",
            str(comp_bin),
            "--call",
            "xa-compile-air-obj-cli",
            "--",
            "--target",
            "x86-64-pc-windows-msvc",
            "-O0",
            "--no-typecheck",
            "--shake",
            "--aln-manifest",
            str(manifest),
            "--out-obj",
            str(wasmc_obj),
        ],
        check=True,
    )

    env = os.environ.copy()
    ld_extra = f"{winlink}/usr/lib/x86_64-linux-gnu:{winlink}/usr/lib/llvm-18/lib"
    env["LD_LIBRARY_PATH"] = f"{ld_extra}:{env['LD_LIBRARY_PATH']}" if env.get("LD_LIBRARY_PATH") else ld_extra

    out_exe.parent.mkdir(parents=True, exist_ok=True)
    subprocess.run(
        [
            str(lld_link),
            "/nologo",
            "/subsystem:console",
            "/entry:_alien_win_entry",
            "/stack:16777216",
            f"/out:{out_exe}",
            str(entry_obj),
            str(wasmc_obj),
            str(mlib / "libkernel32.a"),
            str(mlib / "libws2_32.a"),
            str(mlib / "libbcrypt.a"),
        ],
        env=env,
        check=True,
    )

    cache_dir.mkdir(parents=True, exist_ok=True)
    shutil.copy2(out_exe, cache_exe)
    print(f"[OK] Built native Win64 {out_exe.name} ({out_exe.stat().st_size:,} B) & cached at {cache_exe.name}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
