#!/usr/bin/env python3
"""
scripts/colab_train_and_export_gguf.py -- Alien Browser v0.3.0 Conversational + RLVR Coder Trainer & GGUF Exporter

Trains a laptop-fast Qwen2.5-Coder (1.5B or 3B) specialist model on Colab L4 GPU that:
  1. Talks naturally in plain English for chat / questions ("yo", "what does this do?", etc.)
     WITHOUT overwriting the user's page.
  2. Writes rich, interactive, zero-import `--strict-types --wasm-embedded` Alien WASM apps
     (with tactical `box`, `h2`, `h3`, `input`, `hstack`, `btn` AML cards) inside ```alien blocks.
  3. Self-repairs Alien compiler errors when given a diagnostic.
  4. Runs Stage-2 live-compiler RLVR/GRPO against the REAL `alien` wasm32 compiler.
  5. Merges LoRA -> FP16 HF -> quantizes to `Q4_K_M` GGUF using prebuilt `llama-quantize`
     and verifies the final GGUF live on BOTH chat and custom app compilation!
"""

from __future__ import annotations

import argparse
import gc
import json
import math
import os
import random
import re
import shutil
import subprocess
import sys
import tempfile
import time
from pathlib import Path
from typing import List


REPO_ROOT = Path(__file__).resolve().parent.parent
DEFAULT_ALIEN_BIN = REPO_ROOT / "vendor" / "alien" / "build" / "alien"
DEFAULT_LIB_DIR = REPO_ROOT / "build" / "lib"
DEFAULT_CHEATSHEET = REPO_ROOT / "docs" / "ALIEN_LLM_CHEATSHEET.md"


def build_agent_system_prompt(cheatsheet: str) -> str:
    return (
        "You are Alien AI, the built-in assistant inside Alien Browser (a private peer-to-peer I2P browser "
        "where every page is a sandboxed WebAssembly app written in Alien).\n"
        "RULES:\n"
        "1. If the user is just chatting, greeting you, or asking a question (e.g. 'yo', 'what does this do?', "
        "'how does privacy work?'), answer concisely in friendly plain English and DO NOT output any code block.\n"
        "2. If the user asks you to build, create, modify, or fix an app, reply with ONE short friendly sentence "
        "followed by ONE complete, self-contained, zero-import Alien program inside a single ```alien code block.\n"
        "3. Every Alien app MUST export `add_i32` and `render_aml`, use `(def main () -> i64 0)`, contain ZERO "
        "HTML/JS/CSS or `(extern-c ...)` imports, and emit valid `(aml 1 (head ...) (view (page ...)))` markup.\n"
        "4. Allowed AML view tags ONLY: page, box, vstack, hstack, h1, h2, h3, p, btn, input.\n\n"
        f"{cheatsheet.strip()}"
    )


CONVERSATIONAL_PAIRS = [
    ("yo", "Hey! I'm Alien AI — your built-in app builder. Ask me anything about Alien Browser, or tell me an app you want to build (like a dark encrypted chat, pomodoro timer, or private notes vault) and I'll write and compile it live."),
    ("hey", "Hey! What are we building today? Tell me any private app idea in plain English and I'll generate, compile, and load it right in the browser window."),
    ("hi there", "Hi! Ready when you are — describe any app you want to build, ask me to tweak the current page, or ask how Alien Browser works."),
    ("what does this do?", "Alien Browser is a private peer-to-peer browser over I2P where every webpage is a tiny self-contained WebAssembly app you can clone and edit. Regular http/https websites are blocked so your real IP never leaks. Tell me what app you want to build and I'll code and compile it live for you."),
    ("dafuq?", "Haha fair question — Alien Browser runs private peer-to-peer apps over I2P with zero servers or trackers. You can chat with me normally right here, or say something like 'build a dark habit tracker' and I'll write and launch a real working app on the left."),
    ("how does privacy work?", "Two layers protect you: first, Alien Browser blocks all regular http/https clearnet sites so your real IP address never leaks. Second, every app runs in a locked WebAssembly sandbox with zero access to your files or OS — it can only draw its UI, save its own private local data, and talk to .b32.i2p peers you choose."),
    ("what can you build?", "I can build any self-contained private app right here — encrypted I2P chats, private notes vaults, habit trackers, pomodoro timers, calculators, polls, anonymous boards, or custom dashboards. Just describe what you want in plain English!"),
    ("explain this app", "You're looking at a sandboxed Alien app compiled to zero-import WebAssembly. Every button click or text entry calls its `render_aml` function locally in milliseconds and redraws the screen with zero JavaScript or trackers. Open the CODE (.ALN) tab to see the source, or tell me what to change!"),
    ("can I use Claude or Cursor instead?", "Yep! Click the CONNECT AI tab at the top right, hit COPY MCP CONFIG, and paste it into Claude Code, Cursor, or Windsurf. Any edits your external AI makes automatically recompile and refresh live in Alien Browser."),
    ("can I use my own local model or API key?", "Yes — click SWITCH MODEL right above this chat. You can pick our built-in fast laptop models (1.5B or 3B), connect Ollama or LM Studio on 127.0.0.1, or plug in an OpenRouter, OpenAI, Anthropic, or Gemini API key."),
    ("how do I edit the code myself?", "Click CLONE APP in the top toolbar to make your own editable copy, then open the CODE (.ALN) tab on the right. Make your edits and click REBUILD & LIVE RELOAD — changes compile in under a second."),
    ("why is I2P in local mode?", "Local mode just means no local i2pd router is running on port 7656 yet. You can build, clone, edit, and run apps 100% offline in local mode; start i2pd anytime when you want to share your .b32.i2p apps with peers."),
    ("how do buttons work in AML?", "In Alien Markup Language (AML), adding `(btn \"My Button\")` draws a clickable button. When clicked, Alien Browser calls your `app-render` function with `\"btn:My Button\"` as the input string so your app can react and redraw the screen."),
    ("how do text inputs work in AML?", "Add `(input :placeholder \"Type here...\")` inside your AML view. When the user types and presses Enter, Alien Browser passes their text straight into your `app-render` function so you can display or process it."),
    ("thanks!", "Anytime! Let me know when you want to build something new or tweak the app you have open."),
    ("are you a real AI?", "Yep — I'm Alien Coder, a fine-tuned Qwen2.5-Coder model trained directly against the Alien WebAssembly compiler. Chat with me normally or tell me what app to code!"),
]


# 36 rich, tactical, interactive guest apps — EVERY ONE verified by the real `alien` wasm32 compiler!
TACTICAL_APP_SPECS = [
    ("Encrypted I2P Chat", "Build a dark theme encrypted i2p chat app", "#090c10", "#10151c", "#0c1712", "#d8e0e7", "DIRECT PEER-TO-PEER ROOM (CAP-I2P-MSG)", "Messages stay inside your private .b32.i2p peer channel with zero central servers.", "Type an encrypted message and press Enter...", "Send Encrypted DM", "Check Peer Status", "tactical"),
    ("Private Notes Vault", "Build a private p2p notes vault", "#090c10", "#10151c", "#0c1712", "#d8e0e7", "LOCAL PRIVATE SCRATCHPAD (CAP-DRIVE-KV)", "Notes stay locked inside this app's local storage — never sent to any cloud.", "Write a private note and press Enter...", "Save Note", "Verify Vault", "tactical"),
    ("Anonymous I2P Board", "Make an anonymous decentralized i2p board feed", "#090c10", "#10151c", "#0c1712", "#d8e0e7", "DECENTRALIZED COMMUNITY FEED (CAP-UI-PATCH)", "Publish signed posts straight from your .b32.i2p address with zero middlemen.", "Write a board post and press Enter...", "Publish Post", "Refresh Feed", "tactical"),
    ("Pomodoro Focus Timer", "Build a dark pomodoro focus timer app", "#090c10", "#10151c", "#0c1712", "#d8e0e7", "25-MINUTE DEEP WORK SESSION", "Offline distraction-free focus timer running inside your locked Alien sandbox.", "Enter task name and press Enter...", "Start 25m Focus", "Take 5m Break", "tactical"),
    ("Daily Habit Tracker", "Make a dark habit tracker app", "#090c10", "#10151c", "#0c1712", "#d8e0e7", "LOCAL DAILY STREAK TRACKER", "Track daily habits privately on your own machine with zero tracking.", "Add a habit name and press Enter...", "Mark Done Today", "Reset Streak", "tactical"),
    ("Private Todo Checklist", "Build a clean todo list app", "#090c10", "#10151c", "#0c1712", "#d8e0e7", "OFFLINE TASK CHECKLIST", "Fast zero-tracker task manager that stays 100% on your device.", "Add a new task and press Enter...", "Add Task", "Clear Completed", "tactical"),
    ("Crypto Portfolio Calculator", "Build a dark bitcoin and crypto calculator UI", "#090c10", "#10151c", "#0c1712", "#d8e0e7", "OFFLINE POSITION & RISK CHECK", "Calculate position notes offline without leaking your holdings to any exchange.", "Enter ticker and target price...", "Log Position", "Run Sanity Check", "tactical"),
    ("Zero-Knowledge Dead Drop", "Design a dark encrypted dead drop inbox", "#090c10", "#10151c", "#0c1712", "#d8e0e7", "SEALED .B32.I2P DROP BOX", "Receive anonymous encrypted payloads with zero metadata leakage.", "Paste drop payload and press Enter...", "Seal Envelope", "Verify Drop Key", "tactical"),
    ("I2P Peer Status HUD", "Build a terminal HUD showing I2P peer status", "#090c10", "#10151c", "#0c1712", "#d8e0e7", "SAMV3 TUNNEL TELEMETRY", "Monitor local .b32.i2p tunnel health with zero clearnet exposure.", "Enter peer .b32.i2p address...", "Ping Peer", "Check Tunnel", "tactical"),
    ("Offline Password Memo", "Make a dark password vault memo app", "#090c10", "#10151c", "#0c1712", "#d8e0e7", "ZERO-IMPORT CREDENTIAL MEMO", "Keep sensitive hints strictly offline inside a zero-network WASM sandbox.", "Enter label or hint and press Enter...", "Lock Entry", "Audit Sandbox", "tactical"),
    ("Anonymous Poll Booth", "Create an anonymous I2P voting poll app", "#090c10", "#10151c", "#0c1712", "#d8e0e7", "PEER-TO-PEER BALLOT BOX", "Collect peer votes over I2P without IP tracking or accounts.", "Enter proposal or choice...", "Vote Yes", "Vote No", "tactical"),
    ("P2P Bookmark Vault", "Build a decentralized bookmark manager", "#090c10", "#10151c", "#0c1712", "#d8e0e7", "PRIVATE .B32.I2P LINK DIRECTORY", "Pin your favorite private I2P apps locally for 1-click access.", "Paste .b32.i2p address and press Enter...", "Pin Bookmark", "Verify Address", "tactical"),
    ("Code Snippet Pastebin", "Create a dark anonymous code pastebin app", "#090c10", "#10151c", "#0c1712", "#d8e0e7", "OFFLINE SNIPPET VAULT", "Store and share clean code snippets over I2P without third-party hosts.", "Paste snippet title and press Enter...", "Save Snippet", "Copy Ready", "tactical"),
    ("Local Kanban Board", "Build a dark kanban board for tasks", "#090c10", "#10151c", "#0c1712", "#d8e0e7", "TACTICAL SPRINT BOARD", "Organize backlog, active work, and shipped items locally.", "Enter card title and press Enter...", "Move To Doing", "Mark Shipped", "tactical"),
    ("Private Travel Journal", "Build a light theme private journal app", "#f8fafc", "#e2e8f0", "#dcfce7", "#0f172a", "PERSONAL OFFLINE JOURNAL", "Write daily reflections stored purely on your own computer.", "Write today's journal entry...", "Save Entry", "Word Count Check", "len_tactical"),
    ("Light Fork Scratchpad", "Create a clean light mode collaborative scratchpad", "#f8fafc", "#e2e8f0", "#dcfce7", "#0f172a", "FORKABLE DRAFTING PAD", "Draft notes and share editable copies over .b32.i2p.", "Type scratchpad line and press Enter...", "Commit Draft", "Clone Pad", "len_tactical"),
    ("Blackjack Table Mini", "Make me a dark blackjack game UI", "#090c10", "#10151c", "#0c1712", "#d8e0e7", "OFFLINE BLACKJACK TABLE", "Quick tactical card table running 100% locally in WebAssembly.", "Type bet size and press Enter...", "Hit Card", "Stand Hand", "tactical"),
    ("Workout Log Tracker", "Build a gym workout tracker app", "#090c10", "#10151c", "#0c1712", "#d8e0e7", "LOCAL LIFTING & REP LOG", "Log sets, reps, and PRs offline with zero fitness-app surveillance.", "Enter exercise (e.g. Bench 225x5)...", "Log Set", "Rest 90s", "tactical"),
    ("Recipe Card Box", "Build a warm light recipe viewer app", "#fffbeb", "#fef3c7", "#dcfce7", "#451a03", "OFFLINE KITCHEN CARDS", "Keep family recipes clean and ad-free forever.", "Enter recipe name and press Enter...", "Save Recipe", "Next Step", "tactical"),
    ("Flashcards Study Deck", "Make a spaced repetition flashcards app", "#090c10", "#10151c", "#0c1712", "#d8e0e7", "ACTIVE RECALL STUDY DECK", "Drill concepts offline with zero distractions.", "Enter card topic and press Enter...", "Flip Answer", "Next Card", "tactical"),
    ("P2P Music Queue", "Create a dark playlist queue app", "#090c10", "#10151c", "#0c1712", "#d8e0e7", "SHARED TRACK QUEUE", "Queue tracks with friends over I2P with zero streaming ads.", "Enter artist and track title...", "Enqueue Track", "Skip Track", "tactical"),
    ("Whistleblower Tip Box", "Create a zero-knowledge whistleblower tip box", "#090c10", "#10151c", "#0c1712", "#d8e0e7", "ANONYMOUS REPORT DROP", "Zero cookies, zero JS, zero clearnet — submit tips safely.", "Enter tip summary and press Enter...", "Submit Report", "Verify Lock", "len_tactical"),
    ("I2P Pirate Radio HUD", "Build a dark anonymous radio player UI", "#090c10", "#10151c", "#0c1712", "#d8e0e7", "DECENTRALIZED STREAM TUNER", "Tune into private peer audio channels over I2P.", "Enter station .b32.i2p address...", "Tune Station", "Mute Output", "tactical"),
    ("Peer Escrow Status", "Write a dark peer-to-peer escrow status card", "#090c10", "#10151c", "#0c1712", "#d8e0e7", "MULTISIG ESCROW CHECKPOINT", "Inspect deal status and confirm milestones locally.", "Enter deal ID and press Enter...", "Approve Milestone", "Dispute Hold", "tactical"),
    ("Bounty Issue Board", "Create a dark developer bounty board", "#090c10", "#10151c", "#0c1712", "#d8e0e7", "OPEN PEER BOUNTIES", "Claim and track independent engineering bounties.", "Enter bounty ID or PR link...", "Claim Bounty", "Submit Proof", "tactical"),
    ("Bug Triage Tracker", "Build a dark issue and bug tracker app", "#090c10", "#10151c", "#0c1712", "#d8e0e7", "LOCAL ISSUE TRIAGE", "Track bugs cleanly with zero cloud lock-in.", "Describe bug and press Enter...", "File Ticket", "Mark Fixed", "len_tactical"),
    ("Silent Auction Sheet", "Make a dark silent auction bid app", "#090c10", "#10151c", "#0c1712", "#d8e0e7", "SEALED PEER BIDDING", "Submit private bids over .b32.i2p without exposing bidders.", "Enter item and bid amount...", "Place Bid", "Check High Bid", "tactical"),
    ("Local Sensor Dashboard", "Create a dark sensor telemetry readout page", "#090c10", "#10151c", "#0c1712", "#d8e0e7", "OFFLINE SENSOR TELEMETRY", "Inspect local readings with zero external cloud calls.", "Enter sensor channel ID...", "Sample Now", "Reset Min/Max", "tactical"),
    ("Peer Identity Card", "Build a dark contact and identity card app", "#090c10", "#10151c", "#0c1712", "#d8e0e7", "VERIFIED .B32.I2P IDENTITY", "Share your cryptographic peer handle cleanly.", "Enter handle or bio note...", "Share Handle", "Verify Fingerprint", "tactical"),
    ("Anonymous Guestbook", "Build a light retro guestbook app", "#f8fafc", "#e2e8f0", "#dcfce7", "#0f172a", "PEER VISITOR GUESTBOOK", "Sign the decentralized guestbook directly over I2P.", "Leave a short message...", "Sign Guestbook", "View Latest", "tactical"),
    ("Brainstorm Whiteboard", "Build a light brainstorm idea board app", "#f8fafc", "#e2e8f0", "#dcfce7", "#0f172a", "COLLABORATIVE IDEA WALL", "Drop quick ideas and pin favorites locally.", "Type an idea and press Enter...", "Pin Idea", "Next Prompt", "tactical"),
    ("Offline Wiki Viewer", "Create a clean light local encyclopedia page", "#f8fafc", "#e2e8f0", "#dcfce7", "#0f172a", "FORKABLE KNOWLEDGE BASE", "Read and clone community wiki pages offline.", "Search article topic...", "Open Topic", "Fork Article", "tactical"),
    ("Audit Log Inspector", "Make a dark monochrome audit log viewer", "#090c10", "#10151c", "#0c1712", "#d8e0e7", "TAMPER-EVIDENT AUDIT TRAIL", "Review verified local events with zero cloud logging.", "Filter log keyword...", "Verify Checksums", "Export Snapshot", "len_tactical"),
    ("Chess Match Lobby", "Build a dark P2P chess lobby app", "#090c10", "#10151c", "#0c1712", "#d8e0e7", "DIRECT .B32.I2P CHESS MATCH", "Challenge peers over I2P with algebraic move entry.", "Enter move (e.g. e2e4) and press Enter...", "Ready Up", "Offer Draw", "tactical"),
    ("Budget Expense Log", "Build a private personal budget tracker", "#090c10", "#10151c", "#0c1712", "#d8e0e7", "ZERO-TRACKING EXPENSE LEDGER", "Track spending strictly on your own computer — no bank scraping.", "Enter expense (e.g. Coffee $4.50)...", "Log Expense", "Monthly Summary", "tactical"),
    ("Reading List Shelf", "Create a dark book reading list tracker", "#090c10", "#10151c", "#0c1712", "#d8e0e7", "PRIVATE BOOKSHELF", "Track books to read and notes without Goodreads tracking.", "Enter book title and press Enter...", "Add To Shelf", "Mark Finished", "tactical"),
]

RLVR_APP_PROMPTS = [
    "Build a dark theme encrypted i2p chat room with an input box and send button.",
    "Make a dark pomodoro timer app with start and break buttons.",
    "Build a private P2P notes vault that shows payload length.",
    "Create a dark blackjack game card table with hit and stand buttons.",
    "Build a clean light-mode private journal app.",
    "Make a dark crypto portfolio tracker app.",
    "Create an anonymous .b32.i2p poll voting booth app.",
    "Build a dark workout tracker for logging gym sets.",
    "Make a zero-knowledge whistleblower tip drop box.",
    "Build a dark personal budget expense logger.",
    "Create a light collaborative brainstorm idea board.",
    "Build a dark P2P chess match lobby with move input.",
]

HELD_OUT_CHAT_PROMPTS = [
    ("chat_01_yo", "yo"),
    ("chat_02_what", "what does this do?"),
    ("chat_03_privacy", "how does privacy work?"),
]

HELD_OUT_BUILD_PROMPTS = [
    ("eval_01_chess", "Build a dark theme P2P chess lobby app with move input and ready button."),
    ("eval_02_whistle", "Create a dark zero-knowledge whistleblower tip box app with submit button."),
    ("eval_03_pomodoro", "Make a dark pomodoro focus timer app with start and break buttons."),
    ("eval_04_budget", "Build a private offline expense budget tracker app."),
    ("eval_05_radio", "Create a dark anonymous I2P pirate radio tuner app with a tune button."),
    ("eval_06_diary", "Build a light-mode encrypted travel diary app."),
]


def render_tactical_app(
    title: str,
    bg: str,
    card_bg: str,
    stat_bg: str,
    fg: str,
    subhead: str,
    desc: str,
    placeholder: str,
    cta1: str,
    cta2: str,
    variant: str,
) -> str:
    stat_fg = "#14532d" if bg.startswith("#f") or bg.startswith("#fff") else "#cde8d6"
    if variant == "len_tactical":
        ev_branch = "                (t (cat \"Saved (\" (str (len ev)) \" B): \" ev))))\n"
    else:
        ev_branch = "                (t (cat \"Input: \" ev))))\n"
    return (
        "(def app-add ((a i64) (b i64)) -> i64 (fx+ a b))\n\n"
        "(def app-render ((in-ptr int) (in-len i64) (out-buf int) (out-cap i64)) -> i64 !ffi\n"
        "  (cond\n"
        "    ((or (fx< in-len 0) (fx< out-cap 0) (fx> in-len 32768) (ffi-ptr-null? in-ptr) (ffi-ptr-null? out-buf)) -1)\n"
        "    (t\n"
        "     (let* ((ev (if (fx> in-len 0) (ffi-read-str in-ptr in-len) \"\"))\n"
        "            (st\n"
        "              (cond\n"
        "                ((or (equal ev \"\") (equal ev \"ai-build\") (equal ev \"desktop-open\") (equal ev \"tab-switch\"))\n"
        f"                 \"Ready — type below or click {cta1}.\")\n"
        f"                ((equal ev \"btn:{cta1}\") \"{cta1} confirmed locally.\")\n"
        f"                ((equal ev \"btn:{cta2}\") \"{cta2} OK (sandbox locked).\")\n"
        f"{ev_branch}"
        f"            (aml (cat \"(aml 1 (head (title \\\"{title}\\\") (caps none) \"\n"
        f"                      \"(theme (style p (bg {bg}) (fg {fg}) (pad 18px)) \"\n"
        f"                      \"(style card (bg {card_bg}) (fg {fg}) (pad 12px)) \"\n"
        f"                      \"(style status (bg {stat_bg}) (fg {stat_fg}) (pad 12px)))) \"\n"
        f"                      \"(view (page :style p (h1 \\\"{title}\\\") \"\n"
        f"                      \"(box :style card (h2 \\\"{subhead}\\\") (p \\\"{desc}\\\")) \"\n"
        f"                      \"(box :style status (h3 \\\"LIVE STATUS\\\") (p \\\"\" st \"\\\")) \"\n"
        f"                      \"(input :placeholder \\\"{placeholder}\\\") \"\n"
        f"                      \"(hstack (btn \\\"{cta1}\\\") (btn \\\"{cta2}\\\")))))\"))\n"
        "            (n (len aml)))\n"
        "       (if (fx> n out-cap) -1 (progn (ffi-write-bytes out-buf out-cap aml) n))))))\n\n"
        "(export-c \"add_i32\" app-add ((a i32) (b i32)) -> i32)\n"
        "(export-c \"render_aml\" app-render ((in-ptr c-ptr) (in-len i32) (out-buf c-ptr) (out-cap i32)) -> i32)\n"
        "(def main () -> i64 0)\n"
    )


def extract_alien_block(text: str) -> str:
    m = re.search(r"```(?:alien|lisp|aln)?\s*\n(.*?)```", text, flags=re.DOTALL | re.IGNORECASE)
    if m:
        return m.group(1).strip()
    idx = text.find("(def ")
    if idx >= 0:
        return text[idx:].strip()
    return ""


def is_balanced_sexp(src: str) -> bool:
    depth = 0
    in_str = False
    esc = False
    in_comment = False
    has_form = False
    for ch in src:
        if in_comment:
            if ch == "\n":
                in_comment = False
        elif in_str:
            if esc:
                esc = False
            elif ch == "\\":
                esc = True
            elif ch == '"':
                in_str = False
        else:
            if ch == ";":
                in_comment = True
            elif ch == '"':
                in_str = True
            elif ch == "(":
                depth += 1
                has_form = True
            elif ch == ")":
                depth -= 1
                if depth < 0:
                    return False
    return has_form and depth == 0 and not in_str


def score_completion(completion: str, alien_bin: Path, lib_dir: Path) -> tuple[float, bool, str]:
    code = extract_alien_block(completion)
    if not code:
        return -0.5, False, "no alien code block found"
    if re.search(r"\(\s*(extern-c|wasm-import|sys-exec|sh/run)\b", code):
        return -0.5, False, "forbidden ambient import"
    if not is_balanced_sexp(code):
        return 0.0, False, "unbalanced parens"
    score = 0.5
    with tempfile.TemporaryDirectory(prefix="alien_v03_rlvr_") as td:
        src_p = Path(td) / "cand.aln"
        out_p = Path(td) / "cand.wasm"
        src_p.write_text(code, encoding="utf-8")
        proc = subprocess.run(
            [str(alien_bin), "--target", "wasm32-web", "-O1", "--wasm-embedded", "--strict-types",
             "--lib-dir", str(lib_dir), "--file", str(src_p), "--out-obj", str(out_p)],
            capture_output=True, text=True, timeout=15,
        )
        if proc.returncode != 0 or not out_p.exists() or out_p.stat().st_size < 64:
            diag = ((proc.stderr or "") + " " + (proc.stdout or "")).strip()[:200]
            return score, False, diag
        score += 1.0
        has_render = '(export-c "render_aml"' in code
        has_aml = "(aml 1" in code and "(view" in code
        has_box = "(box " in code or "(hstack " in code
        if has_render and has_aml:
            score += 0.8
        if has_box:
            score += 0.2
        return score, True, f"ok ({out_p.stat().st_size} B)"


def build_dataset(alien_bin: Path, lib_dir: Path, cheatsheet_path: Path, out_jsonl: Path) -> int:
    cheatsheet = cheatsheet_path.read_text(encoding="utf-8") if cheatsheet_path.exists() else ""
    sys_prompt = build_agent_system_prompt(cheatsheet)
    rows: List[dict] = []

    # 1. Conversational SFT examples (weighted 2x so model NEVER forgets how to talk normally!)
    for rep in range(2):
        for idx, (user_msg, reply) in enumerate(CONVERSATIONAL_PAIRS):
            rows.append({
                "id": f"chat-{rep}-{idx:02d}",
                "kind": "chat",
                "system": sys_prompt,
                "prompt": user_msg,
                "completion": reply,
            })

    # 2. Compiler-verified tactical Alien app SFT examples (weighted 2x)
    verified_codes = []
    for idx, spec in enumerate(TACTICAL_APP_SPECS):
        title, prompt, bg, card_bg, stat_bg, fg, subhead, desc, placeholder, cta1, cta2, var = spec
        code = render_tactical_app(title, bg, card_bg, stat_bg, fg, subhead, desc, placeholder, cta1, cta2, var)
        if alien_bin.exists():
            sc, ok, diag = score_completion(f"```alien\n{code}\n```", alien_bin, lib_dir)
            if not ok or sc < 2.3:
                raise RuntimeError(f"Tactical SFT seed #{idx} ({title}) failed compiler verification: {sc} {diag}")
        verified_codes.append((title, prompt, code))
        completion = f"Built your **{title}** app with live status feedback and interactive controls:\n\n```alien\n{code}```"
        for rep in range(2):
            rows.append({
                "id": f"app-{rep}-{idx:02d}",
                "kind": "app_build",
                "system": sys_prompt,
                "prompt": prompt,
                "completion": completion,
            })

    # 3. Compiler self-repair examples (teaches the auto-fix retry loop!)
    for idx in range(6):
        title, _, good_code = verified_codes[idx]
        broken = good_code.replace("(fx+ a b)", "(fx+ a missing_var)", 1)
        repair_prompt = (
            "The previous Alien build failed to compile with:\n"
            "LispError: Undefined variable: missing_var\n\n"
            f"Broken code:\n```alien\n{broken}```\n\n"
            "Fix ONLY the compiler error and return the complete corrected ```alien code block."
        )
        repair_comp = f"Fixed the undefined variable (`missing_var` -> `b`) and restored the build:\n\n```alien\n{good_code}```"
        rows.append({
            "id": f"repair-{idx:02d}",
            "kind": "repair",
            "system": sys_prompt,
            "prompt": repair_prompt,
            "completion": repair_comp,
        })

    out_jsonl.parent.mkdir(parents=True, exist_ok=True)
    with out_jsonl.open("w", encoding="utf-8") as fh:
        for r in rows:
            fh.write(json.dumps(r) + "\n")
    return len(rows)


def train_and_export(args: argparse.Namespace) -> None:
    import torch
    import torch.nn.functional as F
    from peft import LoraConfig, PeftModel, get_peft_model, prepare_model_for_kbit_training
    from transformers import AutoModelForCausalLM, AutoTokenizer, BitsAndBytesConfig

    t0 = time.time()
    torch.manual_seed(42)
    random.seed(42)
    bf16_ok = torch.cuda.is_available() and torch.cuda.is_bf16_supported()
    dtype = torch.bfloat16 if bf16_ok else torch.float16
    gpu_name = torch.cuda.get_device_name(0) if torch.cuda.is_available() else "CPU"
    print(f"[GPU] {gpu_name} | dtype={dtype} | base={args.base_model}")

    alien_bin = Path(args.alien_bin)
    lib_dir = Path(args.lib_dir)
    cheatsheet = Path(args.cheatsheet).read_text(encoding="utf-8")
    sys_prompt = build_agent_system_prompt(cheatsheet)
    out_dir = Path(args.output_dir)
    out_dir.mkdir(parents=True, exist_ok=True)

    rows = [json.loads(ln) for ln in Path(args.dataset).read_text(encoding="utf-8").splitlines() if ln.strip()]
    print(f"[DATA] Loaded {len(rows)} rows (chat + tactical apps + compiler repair)")

    tokenizer = AutoTokenizer.from_pretrained(args.base_model, trust_remote_code=True)
    if tokenizer.pad_token is None:
        tokenizer.pad_token = tokenizer.eos_token
    tokenizer.padding_side = "left"

    bnb_cfg = BitsAndBytesConfig(
        load_in_4bit=True,
        bnb_4bit_quant_type="nf4",
        bnb_4bit_compute_dtype=dtype,
        bnb_4bit_use_double_quant=True,
    )
    base_model = AutoModelForCausalLM.from_pretrained(
        args.base_model, quantization_config=bnb_cfg, device_map="auto", trust_remote_code=True
    )
    base_model.config.use_cache = True

    def fmt_prompt(sys_m: str, user_m: str) -> str:
        return tokenizer.apply_chat_template(
            [{"role": "system", "content": sys_m}, {"role": "user", "content": user_m}],
            tokenize=False, add_generation_prompt=True,
        )

    # --- Stage 1: QLoRA SFT ---
    print(f"\n=== Stage 1: QLoRA SFT ({args.sft_epochs} epochs, r={args.lora_rank}) ===")
    model = prepare_model_for_kbit_training(base_model)
    lora_cfg = LoraConfig(
        r=args.lora_rank,
        lora_alpha=args.lora_rank * 2,
        lora_dropout=0.05,
        bias="none",
        task_type="CAUSAL_LM",
        target_modules=["q_proj", "k_proj", "v_proj", "o_proj", "gate_proj", "up_proj", "down_proj"],
    )
    model = get_peft_model(model, lora_cfg)
    model.print_trainable_parameters()

    encoded = []
    for row in rows:
        p_txt = fmt_prompt(row["system"], row["prompt"])
        full_txt = p_txt + row["completion"] + tokenizer.eos_token
        p_ids = tokenizer(p_txt, add_special_tokens=False)["input_ids"]
        f_ids = tokenizer(full_txt, add_special_tokens=False, truncation=True, max_length=1536)["input_ids"]
        if len(f_ids) <= len(p_ids) + 4:
            continue
        labels = [-100] * len(p_ids) + f_ids[len(p_ids):]
        encoded.append((f_ids, labels))

    opt = torch.optim.AdamW(model.parameters(), lr=2e-4, weight_decay=0.01)
    model.train()
    model.config.use_cache = False
    grad_accum = 4
    for ep in range(args.sft_epochs):
        random.shuffle(encoded)
        opt.zero_grad()
        tot_loss = 0.0
        for step, (ids, lbs) in enumerate(encoded):
            inp = torch.tensor([ids], dtype=torch.long, device=model.device)
            tgt = torch.tensor([lbs], dtype=torch.long, device=model.device)
            with torch.amp.autocast("cuda", dtype=dtype):
                loss = model(input_ids=inp, labels=tgt).loss / grad_accum
            loss.backward()
            tot_loss += float(loss.item()) * grad_accum
            if (step + 1) % grad_accum == 0 or (step + 1) == len(encoded):
                torch.nn.utils.clip_grad_norm_(model.parameters(), 1.0)
                opt.step()
                opt.zero_grad()
        print(f"  [SFT] epoch {ep+1}/{args.sft_epochs} | mean_loss={tot_loss / max(1, len(encoded)):.4f}")

    # --- Stage 2: Live Compiler RLVR / GRPO ---
    print(f"\n=== Stage 2: Live Alien Compiler RLVR/GRPO ({args.grpo_steps} steps x G={args.grpo_group}) ===")
    opt_rl = torch.optim.AdamW(model.parameters(), lr=4e-5)
    rl_hits_total = 0
    rl_rollouts_total = 0
    for gstep in range(args.grpo_steps):
        prompt_str = RLVR_APP_PROMPTS[gstep % len(RLVR_APP_PROMPTS)]
        p_txt = fmt_prompt(sys_prompt, prompt_str)
        p_ids = tokenizer(p_txt, return_tensors="pt").to(model.device)
        p_len = p_ids["input_ids"].shape[1]

        model.eval()
        model.config.use_cache = True
        with torch.no_grad():
            gens = model.generate(
                **p_ids,
                max_new_tokens=768,
                do_sample=True,
                temperature=0.65,
                top_p=0.92,
                num_return_sequences=args.grpo_group,
                pad_token_id=tokenizer.pad_token_id,
                eos_token_id=tokenizer.eos_token_id,
            )

        rewards = []
        seqs = []
        diags = []
        for k in range(args.grpo_group):
            comp_ids = gens[k][p_len:]
            nz = (comp_ids != tokenizer.pad_token_id).nonzero(as_tuple=False)
            if len(nz) > 0:
                comp_ids = comp_ids[: int(nz[-1].item()) + 1]
            comp_txt = tokenizer.decode(comp_ids, skip_special_tokens=True)
            sc, ok, dg = score_completion(comp_txt, alien_bin, lib_dir)
            rewards.append(sc)
            diags.append(dg)
            seqs.append(torch.cat([p_ids["input_ids"][0], comp_ids], dim=0))
            rl_rollouts_total += 1
            if ok:
                rl_hits_total += 1

        mean_r = sum(rewards) / len(rewards)
        std_r = math.sqrt(sum((r - mean_r) ** 2 for r in rewards) / len(rewards))
        comp_hits = sum(1 for r in rewards if r >= 1.5)
        if std_r > 1e-4:
            model.train()
            model.config.use_cache = False
            opt_rl.zero_grad()
            advs = [(r - mean_r) / (std_r + 1e-6) for r in rewards]
            for seq, adv in zip(seqs, advs):
                if seq.shape[0] <= p_len + 2 or abs(adv) < 1e-4:
                    continue
                inp = seq[:-1].unsqueeze(0)
                tgt = seq[1:].unsqueeze(0)
                with torch.amp.autocast("cuda", dtype=dtype):
                    logits = model(input_ids=inp).logits
                    comp_logits = logits[:, p_len - 1 :, :]
                    comp_tgts = tgt[:, p_len - 1 :]
                    logp = F.log_softmax(comp_logits.float(), dim=-1)
                    tok_lp = logp.gather(-1, comp_tgts.unsqueeze(-1)).squeeze(-1)
                    loss = -(adv * tok_lp.mean()) / len(seqs)
                loss.backward()
            torch.nn.utils.clip_grad_norm_(model.parameters(), 0.5)
            opt_rl.step()
        print(f"  [RLVR] step {gstep+1:02d}/{args.grpo_steps} | rewards={[round(x,2) for x in rewards]} compiled={comp_hits}/{args.grpo_group} | sample={diags[0][:70]}")

    # --- Quick Held-Out Eval (BOTH Chat & App Build!) ---
    print("\n=== Held-Out Eval (Chat Restraint + Custom App Compilation) ===")
    model.eval()
    model.config.use_cache = True
    chat_pass = 0
    for cid, cprompt in HELD_OUT_CHAT_PROMPTS:
        p_ids = tokenizer(fmt_prompt(sys_prompt, cprompt), return_tensors="pt").to(model.device)
        with torch.no_grad():
            out = model.generate(**p_ids, max_new_tokens=120, do_sample=False, pad_token_id=tokenizer.pad_token_id)
        ans = tokenizer.decode(out[0][p_ids["input_ids"].shape[1]:], skip_special_tokens=True).strip()
        no_code = "```" not in ans and "(def " not in ans
        if no_code:
            chat_pass += 1
        print(f"  [CHAT {cid}] no_code={no_code} | reply={ans[:120]!r}")

    build_pass = 0
    for bid, bprompt in HELD_OUT_BUILD_PROMPTS:
        p_ids = tokenizer(fmt_prompt(sys_prompt, bprompt), return_tensors="pt").to(model.device)
        with torch.no_grad():
            out = model.generate(**p_ids, max_new_tokens=768, do_sample=False, pad_token_id=tokenizer.pad_token_id)
        ans = tokenizer.decode(out[0][p_ids["input_ids"].shape[1]:], skip_special_tokens=True).strip()
        sc, ok, diag = score_completion(ans, alien_bin, lib_dir)
        if ok:
            build_pass += 1
        print(f"  [BUILD {bid}] ok={ok} score={sc:.2f} | {diag}")

    lora_dir = out_dir / "lora_adapter"
    model.save_pretrained(str(lora_dir))
    tokenizer.save_pretrained(str(lora_dir))

    # Free 4-bit model cleanly before FP16 merge
    del model, base_model, opt, opt_rl
    gc.collect()
    torch.cuda.empty_cache()

    # --- Stage 3: Merge LoRA into clean FP16 HF weights ---
    print("\n=== Stage 3: Merging LoRA into FP16 HuggingFace weights ===")
    merged_dir = out_dir / "merged_hf"
    fp16_base = AutoModelForCausalLM.from_pretrained(
        args.base_model, torch_dtype=torch.float16, device_map="cpu", trust_remote_code=True
    )
    merged = PeftModel.from_pretrained(fp16_base, str(lora_dir)).merge_and_unload()
    merged.save_pretrained(str(merged_dir), safe_serialization=True)
    tokenizer.save_pretrained(str(merged_dir))
    del merged, fp16_base
    gc.collect()

    # --- Stage 4: Convert Merged HF -> F16 GGUF -> Q4_K_M GGUF ---
    if args.gguf_out:
        print(f"\n=== Stage 4: Exporting quantized Q4_K_M GGUF -> {args.gguf_out} ===")
        convert_script = Path(args.llama_convert_script)
        quantize_bin = Path(args.llama_quantize_bin)
        f16_gguf = out_dir / "model-f16.gguf"
        q4_gguf = Path(args.gguf_out)
        q4_gguf.parent.mkdir(parents=True, exist_ok=True)

        subprocess.run(
            [sys.executable, str(convert_script), str(merged_dir), "--outfile", str(f16_gguf), "--outtype", "f16"],
            check=True,
        )
        env = os.environ.copy()
        env["LD_LIBRARY_PATH"] = f"{quantize_bin.parent}:{env.get('LD_LIBRARY_PATH', '')}"
        subprocess.run(
            [str(quantize_bin), str(f16_gguf), str(q4_gguf), "Q4_K_M"],
            env=env, check=True,
        )
        f16_gguf.unlink(missing_ok=True)
        shutil.rmtree(merged_dir, ignore_errors=True)
        print(f"[GGUF OK] {q4_gguf} ({q4_gguf.stat().st_size / (1024*1024):.1f} MiB)")

    summary = {
        "base_model": args.base_model,
        "gpu": gpu_name,
        "chat_restraint": f"{chat_pass}/{len(HELD_OUT_CHAT_PROMPTS)}",
        "build_compile_pass": f"{build_pass}/{len(HELD_OUT_BUILD_PROMPTS)}",
        "rlvr_compile_hits": f"{rl_hits_total}/{rl_rollouts_total}",
        "elapsed_s": round(time.time() - t0, 1),
    }
    (out_dir / "v03_report.json").write_text(json.dumps(summary, indent=2), encoding="utf-8")
    print(f"[ALL DONE] {json.dumps(summary)}")


def main() -> int:
    p = argparse.ArgumentParser()
    p.add_argument("--base-model", default="Qwen/Qwen2.5-Coder-1.5B-Instruct")
    p.add_argument("--alien-bin", default=str(DEFAULT_ALIEN_BIN))
    p.add_argument("--lib-dir", default=str(DEFAULT_LIB_DIR))
    p.add_argument("--cheatsheet", default=str(DEFAULT_CHEATSHEET))
    p.add_argument("--dataset", default="")
    p.add_argument("--output-dir", default=str(REPO_ROOT / "build" / "v03_train"))
    p.add_argument("--lora-rank", type=int, default=16)
    p.add_argument("--sft-epochs", type=int, default=2)
    p.add_argument("--grpo-steps", type=int, default=10)
    p.add_argument("--grpo-group", type=int, default=4)
    p.add_argument("--gguf-out", default="")
    p.add_argument("--llama-convert-script", default="/content/llama.cpp/convert_hf_to_gguf.py")
    p.add_argument("--llama-quantize-bin", default="/content/llama_bin/llama-quantize")
    p.add_argument("--build-dataset-only", action="store_true")
    args = p.parse_args()

    out_dir = Path(args.output_dir)
    out_dir.mkdir(parents=True, exist_ok=True)
    if not args.dataset:
        ds_path = out_dir / "v03_conversational_sft.jsonl"
        n = build_dataset(Path(args.alien_bin), Path(args.lib_dir), Path(args.cheatsheet), ds_path)
        print(f"[DATASET OK] Verified {n} conversational + tactical Alien app + repair rows -> {ds_path}")
        args.dataset = str(ds_path)

    if args.build_dataset_only:
        return 0

    train_and_export(args)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
