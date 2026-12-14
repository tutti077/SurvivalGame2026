#!/usr/bin/env python3
"""Work queue for AFK runs: task state, usage pacing and the master's wait.

The master session (.claude/skills/work-queue/SKILL.md) is the only caller of every
command except `done`, which each worker session runs as its last step.

  add      --title T [--area A] [--editor] [--size S|M|L] --prompt-file F   new task (F holds Mark's words)
  list     [--all]                                                          tasks and the run state
  start    ID --session local_...                                           a worker session was started
  done     ID --status done|needs-mark|failed --note "..."                  worker: finished (wakes the master)
  set      ID --status pending|done|needs-mark|failed|paused [--note ..]    master: correct a task
  sample   --five P --five-reset ISO --weekly P --weekly-reset ISO [--fable P]
                                                                            record plan usage, print the decision
  wait     [--seconds N]                                                    block until a worker finishes or N seconds
  override [--weekly-ceiling N] [--clear]                                   Mark confirmed: lift a weekly halt
  config   KEY VALUE                                                        change a setting

`sample` prints one decision line first:
  GO n            start up to n more sessions now
  HOLD <iso>      start nothing; nothing fits before the 5-hour window resets at <iso>
  STOP_WORKERS <iso>  the 5-hour window is nearly spent: stop running workers, resume them after <iso>
  HALT <reason>   weekly usage is ahead of the allowed pace: stop everything and wait for Mark
"""
import argparse
import json
import math
import os
import sys
import time
from datetime import datetime, timedelta, timezone

ROOT = os.path.dirname(os.path.abspath(__file__))
STATE = os.path.join(ROOT, "state.json")
LOCK = os.path.join(ROOT, "state.lock")
DONE_DIR = os.path.join(ROOT, "done")

DEFAULTS = {
    "max_parallel": 3,            # worker sessions at once
    "five_hour_ceiling": 90,      # never plan past this % of the 5-hour window
    "five_hour_stop": 95,         # at this % running workers are stopped until the reset
    "weekly_margin": 30,          # weekly % allowed above the even pace line (elapsed share of the week)
    "weekly_ceiling": 85,         # weekly % never crossed without Mark's override
    "default_session_cost": 10,   # 5-hour % one session is assumed to cost until two samples measured it
}
WEEK = timedelta(days=7)


def now():
    return datetime.now(timezone.utc)


def parse_iso(text):
    return datetime.fromisoformat(text.replace("Z", "+00:00")).astimezone(timezone.utc)


def iso(dt):
    return dt.astimezone(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")


class Locked:
    """One writer at a time: workers and the master share state.json."""

    def __enter__(self):
        deadline = time.time() + 30
        while True:
            try:
                self.fd = os.open(LOCK, os.O_CREAT | os.O_EXCL | os.O_WRONLY)
                return self
            except FileExistsError:
                if time.time() > deadline:   # a crashed writer left the lock behind
                    os.remove(LOCK)
                else:
                    time.sleep(0.2)

    def __exit__(self, *exc):
        os.close(self.fd)
        os.remove(LOCK)


def load():
    if os.path.exists(STATE):
        with open(STATE, encoding="utf-8") as f:
            state = json.load(f)
    else:
        state = {"settings": {}, "tasks": [], "samples": [], "override": None, "halt": None}
    for key, value in DEFAULTS.items():
        state["settings"].setdefault(key, value)
    return state


def save(state):
    tmp = STATE + ".tmp"
    with open(tmp, "w", encoding="utf-8") as f:
        json.dump(state, f, indent=2)
    os.replace(tmp, STATE)


def find(state, task_id):
    for task in state["tasks"]:
        if task["id"].lower() == task_id.lower():
            return task
    sys.exit(f"no task {task_id}")


def running(state):
    return [t for t in state["tasks"] if t["status"] == "running"]


# ---------------------------------------------------------------- commands

def cmd_add(args):
    with open(args.prompt_file, encoding="utf-8") as f:
        prompt = f.read().strip()
    with Locked():
        state = load()
        number = 1 + max([int(t["id"][2:]) for t in state["tasks"]], default=0)
        task = {
            "id": f"T-{number:03d}", "title": args.title, "area": args.area, "needs_editor": args.editor,
            "size": args.size, "status": "pending", "prompt": prompt, "session": None,
            "added": iso(now()), "started": None, "finished": None, "note": "",
        }
        state["tasks"].append(task)
        save(state)
    print(task["id"])


def cmd_list(args):
    state = load()
    for t in state["tasks"]:
        if t["status"] == "done" and not args.all:
            continue
        editor = "editor" if t["needs_editor"] else "no-editor"
        print(f'{t["id"]}  {t["status"]:<10} {t["size"]} {editor:<9} [{t["area"]}] {t["title"]}'
              + (f'  ({t["session"]})' if t["session"] else "") + (f'  - {t["note"]}' if t["note"] else ""))
    counts = {}
    for t in state["tasks"]:
        counts[t["status"]] = counts.get(t["status"], 0) + 1
    print("totals: " + ", ".join(f"{k} {v}" for k, v in sorted(counts.items())))
    if state["halt"]:
        print("HALTED: " + state["halt"])
    if state["override"]:
        print("override: weekly ceiling " + str(state["override"]["weekly_ceiling"]))


def cmd_start(args):
    with Locked():
        state = load()
        task = find(state, args.id)
        task.update(status="running", session=args.session, started=iso(now()), finished=None)
        save(state)
    print(f'{task["id"]} running in {args.session}')


def finish(task_id, status, note):
    with Locked():
        state = load()
        task = find(state, task_id)
        task.update(status=status, note=note or task["note"])
        if status != "pending":
            task["finished"] = iso(now())
        save(state)
    return task


def cmd_done(args):
    task = finish(args.id, args.status, args.note)
    os.makedirs(DONE_DIR, exist_ok=True)
    with open(os.path.join(DONE_DIR, task["id"]), "w", encoding="utf-8") as f:
        f.write(args.status)
    print(f'{task["id"]} {args.status}: the queue master has been told')


def cmd_set(args):
    task = finish(args.id, args.status, args.note)
    print(f'{task["id"]} {args.status}')


def session_rate(state):
    """5-hour % one session burns per hour, measured over this window's samples (None until measured)."""
    spent = hours = 0.0
    samples = state["samples"]
    for a, b in zip(samples, samples[1:]):
        if b["five_reset"] != a["five_reset"] or b["five"] < a["five"] or a["running"] == 0:
            continue
        spent += b["five"] - a["five"]
        hours += (parse_iso(b["t"]) - parse_iso(a["t"])).total_seconds() / 3600 * a["running"]
    return spent / hours if hours >= 0.25 and spent > 0 else None


def cmd_sample(args):
    with Locked():
        state = load()
        s = state["settings"]
        t = now()
        five_reset, weekly_reset = parse_iso(args.five_reset), parse_iso(args.weekly_reset)
        weekly = max(args.weekly, args.fable or 0)
        active = len(running(state))
        state["samples"].append({"t": iso(t), "five": args.five, "five_reset": iso(five_reset),
                                 "weekly": weekly, "running": active})
        state["samples"] = state["samples"][-400:]

        # Weekly: stay within the even pace line plus a margin, and under the ceiling.
        elapsed = min(1.0, max(0.0, 1 - (weekly_reset - t) / WEEK))
        allowed = min(s["weekly_ceiling"], elapsed * 100 + s["weekly_margin"])
        if state["override"]:
            allowed = state["override"]["weekly_ceiling"]
        first = state["samples"][0]
        span = (t - parse_iso(first["t"])).total_seconds() / 3600
        burn = (weekly - first["weekly"]) / span if span >= 1 and weekly > first["weekly"] else None
        runout = iso(t + timedelta(hours=(100 - weekly) / burn)) if burn else None

        rate = session_rate(state)
        hours_left = max(0.0, (five_reset - t).total_seconds() / 3600)
        cost = rate * hours_left if rate else s["default_session_cost"]   # one session to the end of the window
        free = s["five_hour_ceiling"] - args.five - (active * rate * hours_left if rate else 0)
        slots = max(0, min(s["max_parallel"] - active, math.floor(free / cost) if cost > 0.01 else s["max_parallel"]))

        if weekly >= allowed:
            state["halt"] = (f"weekly usage {weekly:.0f}% is at the allowed {allowed:.0f}% "
                             f"({elapsed * 100:.0f}% of the week gone + margin {s['weekly_margin']}, ceiling {s['weekly_ceiling']})")
            decision = "HALT " + state["halt"]
        elif args.five >= s["five_hour_stop"]:
            decision = "STOP_WORKERS " + iso(five_reset)
        elif slots == 0 and active == 0:
            decision = "HOLD " + iso(five_reset)
        else:
            state["halt"] = None
            decision = f"GO {slots}"
        save(state)

    print(decision)
    print(f"5-hour {args.five:.0f}% (resets in {hours_left:.1f} h), weekly {weekly:.0f}% of allowed {allowed:.0f}%, "
          f"{active} running, one session costs about {cost:.1f}% of this window"
          + ("" if rate else " (assumed, not measured yet)"))
    if runout:
        print(f"at this run's burn rate ({burn:.1f} weekly %/h) the week would run out at {runout}; it resets {iso(weekly_reset)}")
    pending = [x for x in state["tasks"] if x["status"] == "pending"]
    print(f"{len(pending)} pending, {len([x for x in state['tasks'] if x['status'] == 'paused'])} paused")


def cmd_wait(args):
    os.makedirs(DONE_DIR, exist_ok=True)
    deadline = time.time() + args.seconds
    while True:
        signals = sorted(os.listdir(DONE_DIR))
        if signals:
            for name in signals:
                with open(os.path.join(DONE_DIR, name), encoding="utf-8") as f:
                    print(f"FINISHED {name} {f.read().strip()}")
                os.remove(os.path.join(DONE_DIR, name))
            return
        if time.time() >= deadline:
            print("TIMEOUT")
            return
        time.sleep(2)


def cmd_override(args):
    with Locked():
        state = load()
        if args.clear:
            state["override"] = None
        else:
            state["override"] = {"weekly_ceiling": args.weekly_ceiling, "set": iso(now())}
            state["halt"] = None
        save(state)
    print("override cleared" if args.clear else f"weekly ceiling now {args.weekly_ceiling}% until cleared")


def cmd_config(args):
    if args.key not in DEFAULTS:
        sys.exit("settings: " + ", ".join(DEFAULTS))
    with Locked():
        state = load()
        state["settings"][args.key] = float(args.value) if "." in args.value else int(args.value)
        save(state)
    print(f"{args.key} = {args.value}")


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = parser.add_subparsers(dest="command", required=True)

    p = sub.add_parser("add")
    p.add_argument("--title", required=True)
    p.add_argument("--area", default="misc")
    p.add_argument("--editor", action="store_true")
    p.add_argument("--size", choices="SML", default="M")
    p.add_argument("--prompt-file", required=True)
    p.set_defaults(run=cmd_add)

    p = sub.add_parser("list")
    p.add_argument("--all", action="store_true")
    p.set_defaults(run=cmd_list)

    p = sub.add_parser("start")
    p.add_argument("id")
    p.add_argument("--session", required=True)
    p.set_defaults(run=cmd_start)

    p = sub.add_parser("done")
    p.add_argument("id")
    p.add_argument("--status", choices=["done", "needs-mark", "failed"], required=True)
    p.add_argument("--note", default="")
    p.set_defaults(run=cmd_done)

    p = sub.add_parser("set")
    p.add_argument("id")
    p.add_argument("--status", choices=["pending", "done", "needs-mark", "failed", "paused"], required=True)
    p.add_argument("--note", default="")
    p.set_defaults(run=cmd_set)

    p = sub.add_parser("sample")
    p.add_argument("--five", type=float, required=True)
    p.add_argument("--five-reset", required=True)
    p.add_argument("--weekly", type=float, required=True)
    p.add_argument("--weekly-reset", required=True)
    p.add_argument("--fable", type=float)
    p.set_defaults(run=cmd_sample)

    p = sub.add_parser("wait")
    p.add_argument("--seconds", type=int, default=570)
    p.set_defaults(run=cmd_wait)

    p = sub.add_parser("override")
    p.add_argument("--weekly-ceiling", type=float, default=95)
    p.add_argument("--clear", action="store_true")
    p.set_defaults(run=cmd_override)

    p = sub.add_parser("config")
    p.add_argument("key")
    p.add_argument("value")
    p.set_defaults(run=cmd_config)

    args = parser.parse_args()
    args.run(args)


if __name__ == "__main__":
    main()
