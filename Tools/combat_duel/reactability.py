"""reactability.py - can a person react to each attack in the game, from the tuned timings alone.

    python Tools/combat_duel/reactability.py [--class oneHanded] [--all] [--out file.md]

Reads the weapon class rows from combat_timings.csv (repo root) and the people from Assets/data/duel_bots.json
(`humans`, the same rows the in-game duel bots use, and `offline` for the few exchange numbers the script cannot read
from the game). For every attack situation it works out the time a defender has from the moment the swing can be
seen (the red marker comes up at the windup start, or the side change of a morph) to the last moment the guard can be
pressed and still stand in time (contact - guard rise), then samples each person's reaction time (ex-Gaussian simple
RT + Hick's-law choice cost for the 3-way side read + mouse + system lag) and reports how often the guard is up on
the right side in time.

    trivial      the casual player makes it 95 % of the time or more
    skill check  in between
    guess only   the experienced player makes it under 30 % of the time (it can only be answered by a read)
    true combo   no reaction can make it: the guard cannot be up before contact even with a 0 s reaction

The in-game duel (duel_bots / duel_matrix, Code/Playtest/Duel) measures the same thing with the real strike clips and
host timing; Tools/combat_duel/duel_report.py prints its numbers. Plain Python, no deps.
"""
from __future__ import annotations

import argparse
import csv
import json
import math
import os
import random
import sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
SAMPLES = 20000
LOG2_3 = math.log2(3)


def strip_json_comments(text: str) -> str:
    """Drop // comments outside strings (the game's data files carry them) and trailing commas."""
    out = []
    i, n, in_str = 0, len(text), False
    while i < n:
        c = text[i]
        if in_str:
            out.append(c)
            if c == "\\" and i + 1 < n:
                out.append(text[i + 1])
                i += 2
                continue
            if c == '"':
                in_str = False
            i += 1
            continue
        if c == '"':
            in_str = True
            out.append(c)
            i += 1
            continue
        if c == "/" and i + 1 < n and text[i + 1] == "/":
            while i < n and text[i] != "\n":
                i += 1
            continue
        out.append(c)
        i += 1
    cleaned = "".join(out)
    # trailing commas before } or ]
    import re
    return re.sub(r",(\s*[}\]])", r"\1", cleaned)


def load_duel_data(path: str | None = None) -> dict:
    path = path or os.path.join(ROOT, "Assets", "data", "duel_bots.json")
    with open(path, encoding="utf-8") as f:
        return json.loads(strip_json_comments(f.read()))


def load_classes(path: str | None = None) -> dict[str, dict[str, float]]:
    path = path or os.path.join(ROOT, "combat_timings.csv")
    rows = {}
    with open(path, encoding="utf-8") as f:
        for row in csv.DictReader(f):
            cid = row["classId"]
            vals = {}
            for k, v in row.items():
                if k in ("classId", "displayName"):
                    continue
                try:
                    vals[k] = float(v)
                except (TypeError, ValueError):
                    pass
            vals["displayName"] = row.get("displayName", cid)
            rows[cid] = vals
    return rows


class Human:
    def __init__(self, row: dict, rng: random.Random):
        self.name = row["name"]
        self.mu = row["rtMuSeconds"]
        self.sigma = row["rtSigmaSeconds"]
        self.tau = row["rtTauSeconds"]
        self.hick = row["hickSecondsPerBit"]
        self.motor = row["motorSeconds"]
        self.lag = row["systemLagSeconds"]
        self.wrong_base = row["wrongSideBase"]
        self.wrong_pressure = row["wrongSidePressure"]
        self.lapse = row["lapseChance"]
        self.rng = rng

    def simple_rt(self) -> float:
        """Ex-Gaussian: normal(mu, sigma) + exponential(tau), floored at 0.1 s (no anticipation here)."""
        return max(0.1, self.rng.gauss(self.mu, self.sigma) + self.rng.expovariate(1.0 / self.tau))

    def side_read_rt(self) -> float:
        """See the marker, pick one of three sides, move the mouse there and press: tell -> press reaching the game."""
        return self.simple_rt() + self.hick * LOG2_3 + self.motor + self.lag

    def click_rt(self) -> float:
        """An expected event answered with one click (a riposte after your own block): no side choice."""
        return self.simple_rt() + self.motor * 0.5 + self.lag

    def mean_side_read(self) -> float:
        return self.mu + self.tau + self.hick * LOG2_3 + self.motor + self.lag

    def wrong_side(self, slack: float) -> bool:
        """Speed-accuracy: a rushed read (under 0.15 s of slack) goes to the wrong side more often."""
        pressure = max(0.0, min(1.0, 1.0 - slack / 0.15))
        return self.rng.random() < self.wrong_base + self.wrong_pressure * pressure


def guard_success(human: Human, deadline: float, ready_at: float = 0.0) -> bool:
    """One sample: the tell is at 0, the guard must be pressed by `deadline`; it cannot rise before `ready_at`
    (stun / lockout end - the press is held and the guard comes up then)."""
    if human.rng.random() < human.lapse:
        return False
    press = human.side_read_rt()
    effective = max(press, ready_at)
    slack = deadline - effective
    if slack < 0:
        return False
    return not human.wrong_side(slack)


def rate(human: Human, deadline: float, ready_at: float = 0.0, samples: int = SAMPLES) -> float:
    ok = 0
    for _ in range(samples):
        if guard_success(human, deadline, ready_at):
            ok += 1
    return ok / samples


def riposte_rate(attacker_victim: Human, riposter: Human, c: dict, off: dict, samples: int = SAMPLES) -> tuple[float, float]:
    """The blocked attacker guarding the blocker's riposte. Time 0 = the block. The riposter clicks after its own
    reaction (a buffered click fires when its 0.1 s lock ends); the victim is locked recoveryBlockedSeconds."""
    ok = 0
    tried = 0
    windows = []
    for _ in range(samples):
        start = max(off["lightBlockReactionSeconds"], riposter.click_rt())
        if start > off["lightBlockReactionSeconds"] + off["riposteWindowSeconds"]:
            continue  # too slow for the window: a plain swing, not a riposte
        tried += 1
        contact = start + c["riposteWindupSeconds"] + off["contactLeadSeconds"]
        deadline_from_tell = contact - off["guardRiseSeconds"] - start
        ready_from_tell = max(0.0, c["recoveryBlockedSeconds"] - start)
        windows.append(deadline_from_tell)
        if guard_success(attacker_victim, deadline_from_tell, ready_from_tell):
            ok += 1
    return (ok / tried if tried else float("nan")), (sum(windows) / len(windows) if windows else float("nan"))


def ceiling(h: Human) -> float:
    """The best this person does with all the time in the world (lapses and plain wrong-side slips)."""
    return (1 - h.lapse) * (1 - h.wrong_base)


def verdict(p_casual: float, p_exp: float, combo: bool, casual: Human, exp: Human) -> str:
    """Judged against each person's own ceiling, so a casual player's lapses do not make everything a skill check."""
    if combo:
        return "true combo"
    if p_casual / ceiling(casual) >= 0.95:
        return "trivial"
    if p_exp / ceiling(exp) < 0.30:
        return "guess only"
    return "skill check"


def situations(c: dict, off: dict) -> list[dict]:
    """(name, deadline from the tell, guard ready-at from the tell, needs a switch instead of a rise)."""
    lead = off["contactLeadSeconds"]
    rise = off["guardRiseSeconds"]
    switch = off["guardSwitchSeconds"]
    sides = [("left", c.get("windupScaleLeft", 1.0) or 1.0), ("right", c.get("windupScaleRight", 1.0) or 1.0),
             ("overhead", c.get("windupScaleOverhead", 1.0) or 1.0)]
    out = []
    for side, scale in sides:
        w = c["windupSeconds"] * scale
        out.append({"name": f"opener light {side}", "deadline": w + lead - rise, "ready": 0.0,
                    "why": f"windup {w:.3f} + contact {lead:.2f} - guard rise {rise:.2f}"})
    fastest = min(s for _, s in sides)
    w_fast = c["windupSeconds"] * fastest
    # Chained after a whiff: guard already up on some side -> a switch.
    out.append({"name": "chained light (after a whiff, guard switch)", "deadline": w_fast + lead - switch, "ready": 0.0,
                "why": f"fastest side windup {w_fast:.3f} + contact - switch {switch:.2f}"})
    # Chained after a landed light: the victim is stunned from the first contact.
    stun_end = (lead - c["activeSeconds"]) + c["hitStunSeconds"]
    out.append({"name": "chained light after a landed light", "deadline": w_fast + lead - rise, "ready": max(0.0, stun_end),
                "why": f"stun {c['hitStunSeconds']:.2f} from contact ends {stun_end:+.3f} s from the chain's tell"})
    stun_end_h = (lead - c["heavyActiveSeconds"]) + c["heavyHitStunSeconds"]
    out.append({"name": "chained light after a landed heavy", "deadline": w_fast + lead - rise, "ready": max(0.0, stun_end_h),
                "why": f"heavy stun {c['heavyHitStunSeconds']:.2f} from contact ends {stun_end_h:+.3f} s from the chain's tell"})
    # A blocked heavy stuns the blocker heavyBlockStunSeconds; the attacker is free recoveryBlockedHeavySeconds later.
    blocked_heavy_ready = c["heavyBlockStunSeconds"] - c["recoveryBlockedHeavySeconds"]
    out.append({"name": "opener light after your block of a heavy", "deadline": w_fast + lead - rise,
                "ready": max(0.0, blocked_heavy_ready),
                "why": f"blocker stunned {c['heavyBlockStunSeconds']:.2f}, attacker free at {c['recoveryBlockedHeavySeconds']:.2f}: the swing starts {blocked_heavy_ready:+.2f} s before the blocker can raise the guard"})
    hw = c["heavyWindupSeconds"] * fastest
    out.append({"name": "heavy (released at the glint)", "deadline": hw + lead - rise, "ready": 0.0,
                "why": f"heavy windup {hw:.3f}"})
    out.append({"name": "heavy morphed late, released as a light", "deadline": off["morphSettleSeconds"] + lead - switch,
                "ready": 0.0, "why": f"side change -> release {off['morphSettleSeconds']:.2f} (settle) + contact - switch"})
    out.append({"name": "heavy morphed late, released as a heavy", "deadline": off["morphRearmSeconds"] + lead - switch,
                "ready": 0.0, "why": f"side change -> release {off['morphRearmSeconds']:.2f} (re-arm) + contact - switch"})
    out.append({"name": "feint into another side", "deadline": w_fast + lead - switch, "ready": 0.0,
                "why": f"the new swing's windup {w_fast:.3f}, guard already up on the feinted side"})
    staggered = w_fast * off["staggerTempo"]
    out.append({"name": "opener light while the attacker is staggered", "deadline": staggered + lead * off["staggerTempo"] - rise,
                "ready": 0.0, "why": f"windup x{off['staggerTempo']} = {staggered:.3f}"})
    for s in out:
        s["combo"] = s["ready"] > s["deadline"]  # guard cannot stand before contact even with a 0 s reaction
    return out


def class_table(cid: str, c: dict, humans: list[Human], off: dict) -> tuple[list[str], list[dict]]:
    lines = []
    rows = []
    names = [h.name for h in humans]
    lines.append(f"### {c.get('displayName', cid)} ({cid})")
    lines.append("")
    lines.append("| Situation | Time to press | " + " | ".join(names) + " | Verdict | Why |")
    lines.append("|---|---:|" + "---:|" * len(names) + "---|---|")
    for s in situations(c, off):
        probs = [rate(h, s["deadline"], s["ready"]) for h in humans]
        v = verdict(probs[0], probs[-1], s["combo"], humans[0], humans[-1])
        avail = s["deadline"] - s["ready"]
        lines.append(f"| {s['name']} | {avail:.3f} s | " + " | ".join(f"{p * 100:.0f} %" for p in probs)
                     + f" | {v} | {s['why']} |")
        rows.append({"situation": s["name"], "available": avail, "probs": dict(zip(names, probs)), "verdict": v})
    # Riposte (needs two people: the riposter clicks on its own reaction).
    probs = []
    window = float("nan")
    for h in humans:
        p, window = riposte_rate(h, h, c, off)
        probs.append(p)
    v = verdict(probs[0], probs[-1], False, humans[0], humans[-1])
    lines.append(f"| riposte at the blocked attacker | {window:.3f} s | " + " | ".join(f"{p * 100:.0f} %" for p in probs)
                 + f" | {v} | riposte windup {c['riposteWindupSeconds']:.2f} after a {off['lightBlockReactionSeconds']:.2f} lock, attacker locked {c['recoveryBlockedSeconds']:.2f} (same person both sides) |")
    rows.append({"situation": "riposte at the blocked attacker", "available": window, "probs": dict(zip(names, probs)), "verdict": v})
    lines.append("")
    return lines, rows


def spam_table(c: dict, humans: list[Human], off: dict, data: dict) -> list[str]:
    """Is clicking as fast as the game allows the best plan against each person? Per spammed swing: the defender
    blocks with its opener / chain rate p and ripostes with its style's riposteChance; the spammer guards the riposte
    with its own guardChance."""
    styles = {s["name"]: s for s in data.get("styles", [])}
    spammer = styles.get("spammer", {"guardChance": 0.15})
    lines = ["### Spamming one-handed lights against each person", ""]
    sides = [c.get("windupScaleLeft", 1.0), c.get("windupScaleRight", 1.0), c.get("windupScaleOverhead", 1.0)]
    avg_w = c["windupSeconds"] * sum(sides) / 3
    cadence = c["activeSeconds"] + avg_w
    lines.append(f"A chain skips the recovery, so a spammer swings every {cadence:.2f} s on average "
                 f"({60 / cadence:.0f} swings a minute) and player swings cost no stamina, so nothing else slows it.")
    lines.append("")
    lines.append("| Defender | Style | Blocks a spammed swing | Riposte lands | Spammer hits per swing | Defender hits per spammed swing | Spam wins the trade? |")
    lines.append("|---|---|---:|---:|---:|---:|---|")
    for h in humans:
        # The spammer's next swing comes after a whiff/hit or a block; take the plain chained read (guard switch).
        lead, switch = off["contactLeadSeconds"], off["guardSwitchSeconds"]
        p_block = rate(h, avg_w + lead - switch)
        p_rip_victim, _ = riposte_rate(h, h, c, off)  # how often a person of this level guards a riposte
        for sname in ("blocker", "counter", "mixed"):
            st = styles.get(sname)
            if st is None:
                continue
            p = p_block * st["guardChance"]
            r = st["riposteChance"]
            rip_lands = r * (1 - spammer["guardChance"] * p_rip_victim)
            spam_hits = 1 - p
            def_hits = p * rip_lands
            wins = "yes" if spam_hits > def_hits else "no"
            lines.append(f"| {h.name} | {sname} | {p * 100:.0f} % | {rip_lands * 100:.0f} % | {spam_hits:.2f} | {def_hits:.2f} | {wins} |")
    lines.append("")
    lines.append("Spam breaks even when the defender's block share p satisfies 1 - p = p x riposte-lands, so against a "
                 "defender who always ripostes (and a spammer who never guards) p must be at least 50 %.")
    lines.append("")
    return lines


def main(argv: list[str]) -> int:
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("--class", dest="cls", default="oneHanded", help="weapon class id (default oneHanded)")
    ap.add_argument("--all", action="store_true", help="every weapon class")
    ap.add_argument("--out", help="also write the markdown here")
    ap.add_argument("--seed", type=int, default=1230)
    args = ap.parse_args(argv)

    data = load_duel_data()
    classes = load_classes()
    off = data["offline"]
    rng = random.Random(args.seed)
    humans = [Human(row, rng) for row in data["humans"]]

    lines = ["# Combat reactability (offline, from the tuned timings)", ""]
    lines.append("Reaction time = simple visual RT (ex-Gaussian) + Hick's law for the 3-way side read + mouse + system lag. "
                 "Mean tell-to-press: " + ", ".join(f"{h.name} {h.mean_side_read():.3f} s" for h in humans) + ".")
    lines.append(f"Guard rise {off['guardRiseSeconds']} s, switch {off['guardSwitchSeconds']} s, contact {off['contactLeadSeconds']} s "
                 "into the release (estimate; the in-game duel measures the real one). 'Time to press' is the window from "
                 "the tell (or from the stun end, whichever is later) to the last press that still stands in time.")
    lines.append("Verdicts are judged against each person's ceiling (what they manage with time to spare, after lapses and "
                 "plain slips): " + ", ".join(f"{h.name} {ceiling(h) * 100:.0f} %" for h in humans) + ". trivial = the casual "
                 "player makes 95 % of their ceiling; guess only = the experienced player makes under 30 % of theirs; true "
                 "combo = the guard cannot stand before contact even with an instant reaction.")
    lines.append("")
    ids = list(classes) if args.all else [args.cls]
    for cid in ids:
        if cid not in classes:
            print(f"unknown class {cid}; have {', '.join(classes)}", file=sys.stderr)
            return 2
        table, _ = class_table(cid, classes[cid], humans, off)
        lines += table
    if "oneHanded" in classes:
        lines += spam_table(classes["oneHanded"], humans, off, data)
    text = "\n".join(lines)
    print(text)
    if args.out:
        with open(args.out, "w", encoding="utf-8") as f:
            f.write(text + "\n")
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
