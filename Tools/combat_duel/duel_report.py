"""duel_report.py - sum one or more duel bot runs (duel_bots / duel_matrix / duel_people / duel_feral).

    python Tools/combat_duel/duel_report.py <file.jsonl | folder> [more ...]

A folder reads every duel_*.jsonl in it. The game writes them to the s&box data folder:
<sbox>/data/local/survivalgamebasics#local/2Tgames/playtest/duel/ (FileSystem.Data), beside each run's own .md report.
Prints: rounds per matchup and style, whether spamming wins, and every kind of swing against every kind of person
(guard attempts, blocked share, late / wrong side, true combos, time to press, reaction) with the same verdicts as
reactability.py and the in-game report. Plain Python, no deps.
"""
from __future__ import annotations

import json
import os
import statistics
import sys
from collections import defaultdict

HERE = os.path.dirname(__file__)
sys.path.insert(0, HERE)
from reactability import load_duel_data  # noqa: E402

MIN_ATTEMPTS = 4


def load(paths: list[str]) -> list[dict]:
    files = []
    for p in paths:
        if os.path.isdir(p):
            files += sorted(os.path.join(p, f) for f in os.listdir(p) if f.startswith("duel_") and f.endswith(".jsonl"))
        else:
            files.append(p)
    events = []
    for i, f in enumerate(files):
        with open(f, encoding="utf-8") as fh:
            for line in fh:
                line = line.strip()
                if not line:
                    continue
                try:
                    e = json.loads(line)
                except json.JSONDecodeError:
                    continue
                e["_file"] = i
                events.append(e)
    return events


def style_of(label: str | None) -> str:
    if not label:
        return "?"
    if label.lower().startswith("feral"):
        return "feral"
    return label.split("/", 1)[0]


def median(values):
    vals = [v for v in values if isinstance(v, (int, float))]
    return statistics.median(vals) if vals else None


def fmt_s(v):
    return "-" if v is None else f"{v:.3f} s"


def fmt_p(num, den):
    return "-" if den == 0 else f"{100 * num / den:.0f} %"


def guard_attempt(e: dict) -> bool:
    d = e.get("readDecision") or ""
    return not e.get("readAnticipated") and (d.startswith("guard") or d == "gone")


def verdict(blocked: int, attempts: int, swings: int, combos: int, wrong_base: float) -> str:
    if swings and combos * 2 >= swings:
        return "true combo"
    if attempts < MIN_ATTEMPTS:
        return "too few"
    share = blocked / attempts
    ceiling = 1 - wrong_base
    if share >= 0.95 * ceiling:
        return "trivial"
    if share < 0.30 * ceiling:
        return "guess only"
    return "skill check"


def main(argv: list[str]) -> int:
    if not argv:
        print(__doc__)
        return 2
    events = load(argv)
    if not events:
        print("no duel events found")
        return 1
    humans = {h["name"]: h for h in load_duel_data().get("humans", [])}

    rounds = [e for e in events if e.get("ev") == "round"]
    swings = [e for e in events if e.get("ev") == "swing" and e.get("outcome") not in ("feinted", "cancelled")]
    out = [f"# Duel runs: {len({e['_file'] for e in events})} file(s), {len(rounds)} rounds, {len(swings)} swings", ""]

    # Matchups.
    out += ["## Matchups", "", "| Matchup | Rounds | A wins | B wins | Draws | Mean round |", "|---|---:|---:|---:|---:|---:|"]
    by_match = defaultdict(list)
    for r in rounds:
        by_match[f"{r.get('a')} vs {r.get('b')}"].append(r)
    for k, rs in sorted(by_match.items()):
        a = sum(1 for r in rs if r.get("winner") == r.get("a"))
        b = sum(1 for r in rs if r.get("winner") == r.get("b"))
        d = len(rs) - a - b
        out.append(f"| {k} | {len(rs)} | {a} | {b} | {d} | {statistics.mean(r.get('seconds') or 0 for r in rs):.1f} s |")
    out.append("")

    # Spam.
    spam = [r for r in rounds if (style_of(r.get("a")) == "spammer") != (style_of(r.get("b")) == "spammer")]
    if spam:
        wins = sum(1 for r in spam if style_of(r.get("winner")) == "spammer")
        losses = sum(1 for r in spam if r.get("winner") not in (None, "draw") and style_of(r.get("winner")) != "spammer")
        out.append(f"**Spam:** the spammer won {wins}, lost {losses} of {len(spam)} rounds against other styles.")
        out.append("")

    # Styles.
    out += ["## Styles", "", "| Style | Rounds | Win share | Swings | Hit | Blocked | Whiff |", "|---|---:|---:|---:|---:|---:|---:|"]
    st_rounds = defaultdict(lambda: [0, 0])
    for r in rounds:
        for side in ("a", "b"):
            s = style_of(r.get(side))
            st_rounds[s][0] += 1
            if r.get("winner") == r.get(side):
                st_rounds[s][1] += 1
    st_sw = defaultdict(list)
    for e in swings:
        st_sw[style_of(e.get("who"))].append(e)
    for s in sorted(set(st_rounds) | set(st_sw)):
        n, w = st_rounds.get(s, [0, 0])
        sw = st_sw.get(s, [])
        out.append(f"| {s} | {n} | {fmt_p(w, n)} | {len(sw)} | {fmt_p(sum(1 for e in sw if e.get('outcome') == 'hit'), len(sw))} | "
                   f"{fmt_p(sum(1 for e in sw if e.get('outcome') in ('blocked', 'chambered')), len(sw))} | "
                   f"{fmt_p(sum(1 for e in sw if e.get('outcome') == 'whiff'), len(sw))} |")
    out.append("")

    # Kinds x people.
    out += ["## Every kind of swing against every kind of person", "",
            "| Swing | Defender | Swings | Guard attempts | Blocked | True combo | Time to press | Reaction | Verdict |",
            "|---|---|---:|---:|---:|---:|---:|---:|---|"]
    groups = defaultdict(list)
    for e in swings:
        groups[(e.get("kind"), e.get("defHuman"))].append(e)
    for (kind, human), es in sorted(groups.items(), key=lambda kv: (str(kv[0][0]), str(kv[0][1]))):
        att = [e for e in es if guard_attempt(e)]
        blocked = sum(1 for e in att if e.get("outcome") in ("blocked", "chambered"))
        combos = sum(1 for e in es if e.get("trueCombo"))
        wb = humans.get(human, {}).get("wrongSideBase", 0.04)
        v = verdict(blocked, len(att), len(es), combos, wb)
        out.append(f"| {kind} | {human} | {len(es)} | {len(att)} | {fmt_p(blocked, len(att))} | {combos} | "
                   f"{fmt_s(median(e.get('availS') for e in es))} | {fmt_s(median(e.get('readRtS') for e in att))} | {v} |")
    out.append("")

    # Measured windows.
    leads = defaultdict(list)
    for e in swings:
        if e.get("contactLeadS") is not None:
            leads[("heavy " if e.get("heavy") else "") + str(e.get("type"))].append(e["contactLeadS"])
    if leads:
        out += ["## Release start to contact (measured)", ""]
        for k, v in sorted(leads.items()):
            out.append(f"- {k}: median {statistics.median(v):.3f} s over {len(v)} contacts")
        out.append("")

    print("\n".join(out))
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
