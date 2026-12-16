"""Run the automated test suites in the open s&box editor in ONE call and wait for their RESULT lines.

Before this a session started a suite with one tool call and then polled the console a dozen times; each poll is a
model round trip, so a 100 s suite cost many minutes (Mark 2026-12-02: "speed them up so its not like a 40 minute
process to test"). This script does the whole thing over one MCP connection:

    python Tools/run_tests.py combat_test                       # one suite
    python Tools/run_tests.py combat_test anim_test             # several, back to back, one play session
    python Tools/run_tests.py combat_test --clear <session id>  # clear that suite's gate marker on ALL PASS
    python Tools/run_tests.py anim_test --retry 1               # run a failing suite once more (editor stalls move single failures)

What it does: waits for the compiler (fails on a compile error), starts play if nothing is playing (and stops it again
at the end unless --keep; a play session that was already running is left running - it may be someone else's),
runs each suite's console command, follows the editor log until `[Tag] RESULT`, prints the RESULT line, every FAIL
line and the seconds it took. Exit code 0 only when every suite printed ALL PASS.

Never start it while another session holds the editor (CLAUDE.md commandment 6).
"""
import argparse
import json
import os
import subprocess
import sys
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from sbox_film import Mcp  # noqa: E402

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))

# console command -> (log tag, gate script that owns its marker, seconds before giving up)
SUITES = {
    "combat_test": ("[CombatTest]", "combat_test_gate.py", 420),
    "anim_test": ("[AnimTest]", "anim_test_gate.py", 420),
    "grapple_test": ("[GrappleTest]", "grapple_test_gate.py", 420),
    "blade_test": ("[BladeTest]", "blade_test_gate.py", 1200),
    "inventory_test": ("[InventoryTest]", "inventory_test_gate.py", 420),
    "dig_test": ("[DigTest]", "dig_test_gate.py", 900),
}


def status(mcp):
    return json.loads(mcp.text("editor_status"))


def wait_compiled(mcp, timeout=240):
    end = time.time() + timeout
    while time.time() < end:
        s = status(mcp)
        if not s.get("IsCompiling"):
            return s
        time.sleep(1.0)
    raise RuntimeError("the editor is still compiling after %d s" % timeout)


def follow(log_path, offset, tag, timeout):
    """Read the editor log from offset until `tag RESULT`; returns (result line or None, fail lines, new offset)."""
    fails, end = [], time.time() + timeout
    buf = b""
    with open(log_path, "rb") as f:
        f.seek(offset)
        while time.time() < end:
            chunk = f.read()
            if not chunk:
                time.sleep(0.5)
                continue
            buf += chunk
            *lines, buf = buf.split(b"\n")
            for raw in lines:
                line = raw.decode("utf-8", "replace").strip()
                if tag not in line:
                    continue
                text = line[line.index(tag):]
                if text.startswith(tag + " FAIL"):
                    fails.append(text)
                elif text.startswith(tag + " RESULT"):
                    return text, fails, f.tell()
        return None, fails, f.tell()


def wait_joined(log_path, offset, timeout):
    """True once the editor log shows a player joining after offset."""
    end = time.time() + timeout
    buf = b""
    with open(log_path, "rb") as f:
        f.seek(offset)
        while time.time() < end:
            chunk = f.read()
            if not chunk:
                time.sleep(0.25)
                continue
            buf += chunk
            if b"has joined the game" in buf:
                return True
            buf = buf[-200:]
    return False


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("suites", nargs="+", help="console commands: " + ", ".join(SUITES))
    ap.add_argument("--clear", metavar="SESSION", help="on ALL PASS clear each suite's gate marker for this session id")
    ap.add_argument("--retry", type=int, default=0, help="extra runs for a suite that did not pass")
    ap.add_argument("--keep", action="store_true", help="leave the play session this script started running")
    args = ap.parse_args()
    # Suite lines carry arrows and dashes: a redirected Windows console defaults to cp1252 and crashed on "→" (2026-12-16)
    for stream in (sys.stdout, sys.stderr):
        try:
            stream.reconfigure(encoding="utf-8", errors="replace")
        except (AttributeError, ValueError):
            pass
    for name in args.suites:
        if name.split()[0] not in SUITES:
            ap.error(f"unknown suite '{name}'")

    mcp = Mcp()
    started_play = False
    ok = True
    try:
        s = wait_compiled(mcp)
        if not s.get("LastCompileSucceeded"):
            print("COMPILE FAILED - fix the code first (read_console shows the errors).")
            return 2
        log_path = os.path.join(s["Paths"]["Logs"], "sbox-dev.log")
        # Tests play as the test character (players/test_<key>/), never the real one: a test's kit must not
        # land in the character that every world carries (Mark 2026-12-16: "Tests use their own character").
        mcp.tool("console_command", {"command": "test_character 1"})
        if not s.get("IsPlaying"):
            join_offset = os.path.getsize(log_path)
            mcp.tool("play_start")
            started_play = True
            # Wait for the local player to join, not a fixed time: a 4.8 s scene load once started combat_test before
            # the pawn existed ("could not equip club_wood from the hotbar", 2026-12-16).
            if not wait_joined(log_path, join_offset, 45.0):
                print("no 'has joined the game' line within 45 s - running anyway")
            time.sleep(2.0)   # the pawn spawns and the first frames settle
        print(f"scene {s.get('ActiveScene')}, play session {'started here' if started_play else 'was already running'}")

        for name in args.suites:
            tag, gate, timeout = SUITES[name.split()[0]]
            passed = False
            for attempt in range(args.retry + 1):
                offset = os.path.getsize(log_path)
                t0 = time.time()
                mcp.tool("console_command", {"command": name})
                result, fails, _ = follow(log_path, offset, tag, timeout)
                took = time.time() - t0
                if result is None:
                    print(f"{name}: NO RESULT after {took:.0f} s (suite hung, play stopped, or the editor stalled)")
                else:
                    print(f"{name}: {result}   ({took:.0f} s)")
                for line in fails:
                    print("   " + line)
                passed = result is not None and "ALL PASS" in result
                if passed or attempt == args.retry:
                    break
                print(f"{name}: running it again ({attempt + 2}/{args.retry + 1})")
            ok = ok and passed
            if passed and args.clear:
                out = subprocess.run([sys.executable, os.path.join(ROOT, ".claude", "hooks", gate), "clear", args.clear],
                                     capture_output=True, text=True)
                print("   " + (out.stdout.strip() or out.stderr.strip()))
    finally:
        if started_play and not args.keep:
            try:
                mcp.tool("play_stop")
                print("play stopped")
            except Exception as e:  # noqa: BLE001
                print(f"play_stop failed: {e}")
        mcp.close()
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main())
