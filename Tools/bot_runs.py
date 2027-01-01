"""bot_runs.py - file every playtest bot run in the repo, compare it with the runs before it, and list likely gameplay gaps and bugs.

    python Tools/bot_runs.py import <bot folder | bot_<stamp>_v<build>.json> [--logs <editor log file or folder> ...] [--force]
    python Tools/bot_runs.py trends
    python Tools/bot_runs.py show <stamp>

Mark 2027-01-01: "you definitely need to be logging as much information from these runs as you possibly can. Just so you can
compare now and in 6 months, and report on any gameplay gaps or bugs".

The bot writes to the s&box data folder, FileSystem.Data/2Tgames/playtest/bot/ (on the PC:
<sbox>/data/local/survivalgamebasics#local/2Tgames/playtest/bot/): bot_<stamp>_v<build>.md / .json (the report, rewritten every
5 minutes and on stop), bot_<stamp>_v<build>_telemetry.jsonl (samples and events, one JSON object a line) and bot_live.json (what
the run that is going is doing now). The playtest log the bot turns on for the run sits one folder up (2Tgames/playtest/).

`import` copies each run not yet filed into PlaytestRuns/bot/<stamp>_v<build>/ in the repo:
    report.md, report.json          the game's own report
    telemetry.jsonl.gz              every sample and event (gzip)
    playtest_log.jsonl.gz           the host-wide playtest log of the run, when it was on
    summary.json                    the run in one fixed shape (SUMMARY_SCHEMA), the thing later runs are compared against
    analysis.md                     the run, how it compares with the runs before it, and the likely gaps and bugs
then rewrites PlaytestRuns/bot/index.csv (one row a run) and PlaytestRuns/bot/TRENDS.md (every run side by side). The commit is
found from the build label ("label 0.8.3999" in the commit subjects). Runs from before telemetry schema 2 (0.8.3999 and older) are
read too: their deaths are rebuilt from the journal's death lines and the last "hurt" line before each, whose source was only the
nearest creature within 8 m ("fall or other" when none) - those causes are marked as guessed.

--logs takes the editor log (sbox-dev.log) or its folder (every *.log in it, rotated ones included: the log rotates when another
editor starts); warnings and errors inside the run's time window are grouped and counted.

Plain Python 3.9+, no dependencies. Commit what it writes with a "[bot] ..." message.
"""
from __future__ import annotations

import argparse
import csv
import datetime as dt
import gzip
import json
import os
import re
import shutil
import statistics
import subprocess
import sys
from collections import Counter, defaultdict

SUMMARY_SCHEMA = 1
REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
RUNS = os.path.join(REPO, "PlaytestRuns", "bot")
REPORT_RE = re.compile(r"^bot_(\d{8}_\d{6})_v(.+)\.json$")

# ------------------------------------------------------------------ reading


def read_jsonl(path: str) -> list[dict]:
    if not path or not os.path.exists(path):
        return []
    opener = gzip.open if path.endswith(".gz") else open
    out = []
    with opener(path, "rt", encoding="utf-8", errors="replace") as fh:
        for line in fh:
            line = line.strip()
            if not line:
                continue
            try:
                out.append(json.loads(line))
            except json.JSONDecodeError:
                pass  # a line cut short by a crash
    return out


def g(d, *keys, default=None):
    """First present key (the report is PascalCase, the telemetry camelCase)."""
    if not isinstance(d, dict):
        return default
    for k in keys:
        if k in d and d[k] is not None:
            return d[k]
    return default


def git(*args) -> str:
    try:
        return subprocess.run(["git", "-C", REPO, *args], capture_output=True, text=True, timeout=30).stdout.strip()
    except (OSError, subprocess.SubprocessError):
        return ""


def commit_for_build(build: str) -> str:
    if not build:
        return ""
    sha = git("log", "--all", "-n", "1", "--format=%H", "--fixed-strings", f"--grep=label {build}")
    return sha or ""


def parse_time(s: str | None):
    if not s:
        return None
    try:
        s = re.sub(r"(\.\d{6})\d+", r"\1", s)  # .NET writes 7 fraction digits
        # The game writes local time with its offset; the editor log and file times are local and naive.
        return dt.datetime.fromisoformat(s).replace(tzinfo=None)
    except ValueError:
        return None


def stamp_time(stamp: str):
    try:
        return dt.datetime.strptime(stamp, "%Y%m%d_%H%M%S")
    except ValueError:
        return None


# ------------------------------------------------------------------ one run -> summary


def job_id(status_line: str) -> str:
    """'job 10/18 rack (18.2 of 45 min)' -> 'rack'."""
    m = re.search(r"job \d+/\d+ (\S+)", status_line or "")
    return m.group(1) if m else ""


def summarize(report: dict, tele: list[dict], ptlog: list[dict], stamp: str, build: str, log_findings: dict) -> dict:
    header = next((e["data"] for e in tele if e.get("type") == "run"), {})
    end = next((e["data"] for e in tele if e.get("type") == "run_end"), {})
    schema = g(header, "schema", default=g(report, "Schema", default=1))
    minutes = float(g(report, "Minutes", default=0) or 0)
    if tele:
        minutes = max(minutes, max(float(e.get("t", 0)) for e in tele) / 60.0)
    hours = max(minutes / 60.0, 1e-6)

    by_type = defaultdict(list)
    for e in tele:
        by_type[e.get("type")].append(e)

    # --- deaths
    deaths = []
    if by_type.get("death"):
        for e in by_type["death"]:
            d = e["data"]
            deaths.append({
                "minutes": round(e["t"] / 60.0, 2), "cause": g(d, "Cause", "cause", default="unknown"),
                "causeKind": g(d, "CauseKind", default=""), "damageKind": g(d, "DamageKind", default=""),
                "activity": g(d, "Activity", default=""), "job": g(d, "Job", default=""), "biome": g(d, "Biome", default=""),
                "x": g(d, "X"), "y": g(d, "Y"), "aliveMinutes": g(d, "AliveMinutes"), "damageLast15s": g(d, "DamageLast15s"),
                "recentHits": g(d, "RecentHits", default=[]), "downedFirst": g(d, "WasDowned", default=False),
                "held": g(d, "Held", default=""), "guessed": False,
            })
    else:
        # Schema 1: the journal's death line and the last hurt line before it (nearest creature within 8 m, else "fall or other").
        hurts = [e for e in by_type.get("hurt", [])]
        samples = by_type.get("sample", [])
        journal_deaths = [e for e in by_type.get("journal", []) if g(e["data"], "kind") == "death"]
        last_death_t = 0.0
        for e in journal_deaths:
            t = e["t"]
            before = [h for h in hurts if t - 20 <= h["t"] <= t]
            last = before[-1] if before else None
            text = g(e["data"], "text", default="")
            m = re.match(r"died in (\S+) while (.*)", text)
            pos = min(samples, key=lambda s: abs(s["t"] - t), default=None)
            deaths.append({
                "minutes": round(t / 60.0, 2),
                "cause": (g(last["data"], "source", default="unknown") if last else "unknown (no hurt line in the 20 s before)"),
                "causeKind": "guessed", "damageKind": "",
                "activity": m.group(2) if m else text, "job": job_id(g(pos["data"], "jobs", default="") if pos else ""),
                "biome": m.group(1) if m else "", "x": g(pos["data"], "x") if pos else None, "y": g(pos["data"], "y") if pos else None,
                "aliveMinutes": round((t - last_death_t) / 60.0, 2),
                "damageLast15s": round(sum(float(g(h["data"], "amount", default=0)) for h in before if t - h["t"] <= 15), 1),
                "recentHits": [f'{g(h["data"], "source")} {g(h["data"], "amount")} at hp {g(h["data"], "hp")}' for h in before[-4:]],
                "downedFirst": False, "held": "", "guessed": True,
            })
            last_death_t = t
    death_count = max(len(deaths), int(g(report, "Deaths", default=0) or 0))

    # --- jobs
    jobs = []
    for j in g(report, "Jobs", default=[]) or []:
        jobs.append({
            "id": g(j, "Id"), "label": g(j, "Label"), "status": g(j, "Status"), "minutes": round(float(g(j, "Minutes", default=0)), 2),
            "start": g(j, "StartMinutes"), "end": g(j, "EndMinutes"), "deaths": g(j, "Deaths"), "damage": g(j, "DamageTaken"),
            "kills": g(j, "Kills"), "lowestHealth": g(j, "LowestHealthPercent"), "problems": g(j, "Problems"),
            "detail": g(j, "Detail", default=""),
        })
    # A job still running at the last report (the run was stopped or crashed) is listed as unfinished.
    started = [e["data"].get("id") for e in by_type.get("job_start", [])]
    listed = by_type.get("job_list", [])
    planned = listed[0]["data"].get("jobs", []) if listed else []
    done_ids = {j["id"] for j in jobs}
    for jid in planned or started:
        if jid not in done_ids:
            jobs.append({"id": jid, "label": "", "status": "running at the end" if jid in started else "not reached", "minutes": None,
                         "start": None, "end": None, "deaths": None, "damage": None, "kills": None, "lowestHealth": None,
                         "problems": None, "detail": ""})

    # --- vitals over time (5-minute buckets)
    buckets = defaultdict(lambda: {"hp": [], "st": [], "frame": [], "feral": [], "animal": []})
    for e in by_type.get("sample", []):
        d = e["data"]
        b = int(e["t"] // 300)
        hp, hpm = g(d, "hp", default=0), g(d, "hpMax", default=0)
        st, stm = g(d, "stamina", default=0), g(d, "staminaMax", default=0)
        if hpm:
            buckets[b]["hp"].append(100.0 * hp / hpm)
        if stm:
            buckets[b]["st"].append(100.0 * st / stm)
        if g(d, "frameMsAvg") is not None:
            buckets[b]["frame"].append(g(d, "frameMsAvg"))
        buckets[b]["feral"].append(g(d, "feralsInSight", default=0))
        buckets[b]["animal"].append(g(d, "animalsInSight", default=0))
    timeline = []
    for b in sorted(buckets):
        v = buckets[b]
        timeline.append({
            "fromMinute": b * 5,
            "healthAvg": round(statistics.mean(v["hp"]), 0) if v["hp"] else None,
            "healthMin": round(min(v["hp"]), 0) if v["hp"] else None,
            "staminaAvg": round(statistics.mean(v["st"]), 0) if v["st"] else None,
            "frameMs": round(statistics.mean(v["frame"]), 1) if v["frame"] else None,
            "feralsInSight": round(statistics.mean(v["feral"]), 1) if v["feral"] else None,
        })
    hp_all = [x for v in buckets.values() for x in v["hp"]]

    # --- progress gaps: the longest stretches with nothing gained, crafted, built, killed or passed
    marks = sorted(
        [e["t"] for t in ("gain", "craft", "build", "kill", "job_end") for e in by_type.get(t, [])]
        + [e["t"] for e in by_type.get("journal", []) if g(e["data"], "kind") in ("milestone", "quest", "job")]
    )
    gaps = []
    prev = 0.0
    for t in marks + [minutes * 60.0]:
        if t - prev >= 600:
            doing = Counter(g(e["data"], "activity", default="") for e in by_type.get("sample", []) if prev <= e["t"] <= t)
            gaps.append({"fromMinute": round(prev / 60, 1), "toMinute": round(t / 60, 1), "minutes": round((t - prev) / 60, 1),
                         "mostlyDoing": [a for a, _ in doing.most_common(3) if a] or ["(no samples)"]})
        prev = t
    gaps.sort(key=lambda x: -x["minutes"])

    # --- problems with where (schema 2), stuck hotspots
    problem_events = by_type.get("problem", [])
    problem_positions = defaultdict(list)
    for e in problem_events:
        d = e["data"]
        if d.get("x") is not None:
            problem_positions[d.get("kind")].append((d["x"], d["y"]))
    stuck = g(report, "StuckSpots", default=None)
    if stuck is None:
        # Schema 1 kept the position only in the detail of the first five stuck lines: "at (x, y, z) heading for ..."
        stuck_pts = []
        for e in by_type.get("journal", []):
            text = g(e["data"], "text", default="")
            m = re.match(r"stuck: at \(?(-?[\d.]+),\s*(-?[\d.]+)", text)
            if m:
                stuck_pts.append((float(m.group(1)), float(m.group(2))))
        cells = Counter((int(x // 10), int(y // 10)) for x, y in stuck_pts)
        stuck = [{"X": (cx + 0.5) * 10, "Y": (cy + 0.5) * 10, "Count": n} for (cx, cy), n in cells.most_common(15)]

    # --- combat from the playtest log when the report has none (and kill times either way)
    combat = g(report, "Combat", default=None) or []
    kills_pt = [e for e in ptlog if e.get("type") == "kill" or e.get("ev") == "kill"]

    # --- activities
    activities = []
    for a in g(report, "Activities", default=[]) or []:
        started_n = g(a, "Started", default=0) or 0
        bad = (g(a, "Failed", default=0) or 0) + (g(a, "TimedOut", default=0) or 0)
        reasons = g(a, "Reasons", default={}) or {}
        activities.append({"kind": g(a, "Kind"), "started": started_n, "done": g(a, "Done", default=0), "failed": g(a, "Failed", default=0),
                           "timedOut": g(a, "TimedOut", default=0), "cutOff": g(a, "CutOff", default=0),
                           "minutes": round((g(a, "Seconds", default=0) or 0) / 60.0, 1),
                           "failRate": round(bad / started_n, 2) if started_n else 0.0,
                           "topReasons": sorted(reasons.items(), key=lambda p: -p[1])[:5]})

    inv = by_type.get("inventory", [])
    final_inventory = inv[-1]["data"].get("items", {}) if inv else {}
    worn = inv[-1]["data"].get("wear", {}) if inv else {}

    started_local = g(header, "startedLocal", default=g(report, "StartedLocal"))
    if not started_local and stamp_time(stamp):
        started_local = stamp_time(stamp).isoformat()
    ended_local = g(end, "endedLocal", default=g(report, "EndedLocal"))

    return {
        "summarySchema": SUMMARY_SCHEMA,
        "telemetrySchema": schema,
        "stamp": stamp,
        "build": build,
        "commit": commit_for_build(build),
        "world": g(header, "world", default=g(report, "World", default="")),
        "seed": g(report, "WorldSeed"),
        "startedLocal": started_local,
        "endedLocal": ended_local,
        "reportReason": g(report, "Reason"),
        "minutes": round(minutes, 1),
        "distanceMeters": g(report, "DistanceMeters"),
        "playtestMode": g(report, "PlaytestMode"),
        "stayIn": g(report, "StayIn"),
        "rulesChanged": g(report, "RulesChanged", default=[]),
        "jobs": jobs,
        "jobsPassed": sum(1 for j in jobs if j["status"] == "passed"),
        "jobsTotal": len(jobs),
        "deaths": deaths,
        "deathCount": death_count,
        "deathsPerHour": round(death_count / hours, 2),
        "deathsFirst30Min": sum(1 for d in deaths if d["minutes"] <= 30),
        "deathCauses": dict(Counter(d["cause"] for d in deaths).most_common()),
        "downs": g(report, "Downs", default=0),
        "damageTaken": g(report, "DamageTakenTotal", default=round(sum((g(report, "DamageTakenBySource", default={}) or {}).values()), 0)),
        "damageBySource": g(report, "DamageTakenBySource", default={}),
        "damageByKind": g(report, "DamageTakenByKind", default={}),
        "healthAveragePercent": g(report, "HealthAveragePercent", default=round(statistics.mean(hp_all), 0) if hp_all else None),
        "lowestHealthPercent": g(report, "LowestHealthPercent", default=round(min(hp_all), 0) if hp_all else None),
        "exhaustions": g(report, "Exhaustions", default=0),
        "exhaustionsPerHour": round((g(report, "Exhaustions", default=0) or 0) / hours, 1),
        "combat": combat,
        "kills": sum(int(g(c, "Kills", default=0) or 0) for c in combat) if combat else len([k for k in kills_pt]),
        "blocksBySource": g(report, "BlocksBySource", default={}),
        "itemsGained": g(report, "ItemsGained", default={}),
        "itemsGainedBySource": g(report, "ItemsGainedBySource", default={}),
        "crafted": g(report, "Crafted", default={}),
        "built": g(report, "Built", default={}),
        "finalInventory": final_inventory,
        "wornTools": worn,
        "problems": g(report, "Problems", default={}),
        "problemsPerHour": {k: round(v / hours, 1) for k, v in (g(report, "Problems", default={}) or {}).items()},
        "problemPositions": {k: v[:200] for k, v in problem_positions.items()},
        "stuckSpots": stuck,
        "activities": activities,
        "blocked": g(report, "Blocked", default={}),
        "quests": g(report, "Quests", default={}),
        "firsts": g(report, "FirstsMinutes", default={}),
        "neverSeen": g(report, "NeverSeen", default=[]),
        "encounters": [{"category": g(e, "Category"), "type": g(e, "Type"), "distinct": g(e, "Distinct"),
                        "perHour": g(e, "EncountersPerHour"), "firstSeenMinutes": g(e, "FirstSeenMinutes")}
                       for e in g(report, "Encounters", default=[]) or []],
        "frames": {"averageMs": g(report, "FrameMsAverage"), "p95Ms": g(report, "FrameMsP95"), "worstMs": g(report, "FrameMsWorst"),
                   "hitches": g(report, "Hitches", default=0), "hitchesPerHour": round((g(report, "Hitches", default=0) or 0) / hours, 1)},
        "timeline5min": timeline,
        "progressGaps": gaps[:5],
        "botErrors": g(report, "BotErrors", default={}),
        "logFindings": log_findings,
    }


# ------------------------------------------------------------------ editor log


LOG_LINE = re.compile(r"\b(error|warning|exception|assert|failed)\b", re.I)
LOG_TIME = re.compile(r"^\s*\[?(\d{1,2}):(\d{2}):(\d{2})")


def scan_logs(paths: list[str], start, end) -> dict:
    files = []
    for p in paths or []:
        if os.path.isdir(p):
            files += [os.path.join(p, f) for f in os.listdir(p) if f.endswith(".log") or ".log." in f]
        elif os.path.exists(p):
            files.append(p)
    if not files:
        return {}
    groups: dict[str, dict] = {}
    scanned = []
    for f in files:
        try:
            mtime = dt.datetime.fromtimestamp(os.path.getmtime(f))
        except OSError:
            continue
        if start and mtime < start - dt.timedelta(minutes=5):
            continue  # last written before the run
        scanned.append(os.path.basename(f))
        with open(f, encoding="utf-8", errors="replace") as fh:
            for line in fh:
                if not LOG_LINE.search(line):
                    continue
                m = LOG_TIME.match(line)
                if m and start and end:
                    tod = dt.time(int(m.group(1)) % 24, int(m.group(2)), int(m.group(3)))
                    s_t, e_t = start.time(), end.time()
                    inside = (s_t <= tod <= e_t) if s_t <= e_t else (tod >= s_t or tod <= e_t)
                    if not inside:
                        continue
                text = LOG_TIME.sub("", line).strip()
                key = re.sub(r"0x[0-9a-f]+|[-\d.]{2,}|\b\d\b", "#", text)[:160]
                grp = groups.setdefault(key, {"count": 0, "example": text[:300], "level": "error" if re.search(r"error|exception|assert", text, re.I) else "warning"})
                grp["count"] += 1
    top = sorted(groups.values(), key=lambda x: (x["level"] != "error", -x["count"]))[:40]
    return {"files": scanned, "errors": sum(x["count"] for x in groups.values() if x["level"] == "error"),
            "warnings": sum(x["count"] for x in groups.values() if x["level"] == "warning"), "top": top}


# ------------------------------------------------------------------ comparing and calling out gaps


def pct(a, b):
    return (a - b) / b * 100.0 if b else float("inf") if a else 0.0


def previous_runs(current_stamp: str) -> list[dict]:
    out = []
    if not os.path.isdir(RUNS):
        return out
    for name in sorted(os.listdir(RUNS)):
        path = os.path.join(RUNS, name, "summary.json")
        if os.path.exists(path):
            with open(path, encoding="utf-8") as fh:
                s = json.load(fh)
            if s.get("stamp") and s["stamp"] < current_stamp:
                out.append(s)
    return out


def findings(s: dict, prev: list[dict]) -> list[tuple[str, str]]:
    """(severity, text) - the likely gameplay gaps and bugs, most serious first."""
    out = []
    last = prev[-1] if prev else None
    hours = max(s["minutes"] / 60.0, 1e-6)

    for j in s["jobs"]:
        if j["status"] not in ("passed",):
            out.append(("high", f'Job **{j["id"]}** {j["status"]}' + (f' after {j["minutes"]:.1f} min' if j["minutes"] else "")
                        + (f': {j["detail"]}' if j["detail"] else "")))
        elif prev:
            past = [pj["minutes"] for p in prev for pj in p["jobs"] if pj["id"] == j["id"] and pj["status"] == "passed" and pj["minutes"]]
            if past and j["minutes"] and j["minutes"] > 1.5 * statistics.median(past) and j["minutes"] - statistics.median(past) > 2:
                out.append(("medium", f'Job **{j["id"]}** took {j["minutes"]:.1f} min against a usual {statistics.median(past):.1f} min'))
    if last:
        for j in s["jobs"]:
            lj = next((x for x in last["jobs"] if x["id"] == j["id"]), None)
            if lj and lj["status"] == "passed" and j["status"] != "passed":
                out.append(("high", f'Job **{j["id"]}** passed in the last run ({last["build"]}) and did not pass now: a regression'))

    n = s["deathCount"]
    if n:
        for cause, k in s["deathCauses"].items():
            if n >= 3 and k / n >= 0.3:
                guessed = " (cause guessed from the nearest creature)" if any(d.get("guessed") for d in s["deaths"]) else ""
                out.append(("high", f"**{cause}** caused {k} of {n} deaths{guessed}"))
        if s["deathsFirst30Min"] >= 3:
            out.append(("medium", f'{s["deathsFirst30Min"]} deaths in the first 30 minutes: the early game may be too hard for a fresh character'))
        by_job = Counter(d["job"] for d in s["deaths"] if d.get("job"))
        for job, k in by_job.items():
            if k >= 3:
                out.append(("medium", f"{k} deaths during job **{job}**"))
        by_act = Counter(re.sub(r"\s+\S+$", "", d["activity"] or "") for d in s["deaths"])
        for act, k in by_act.most_common(2):
            if act and k >= 3:
                out.append(("low", f"{k} deaths while {act}"))
    if last and last["deathsPerHour"] and s["deathsPerHour"] > 1.5 * last["deathsPerHour"] and s["deathCount"] >= 3:
        out.append(("medium", f'Deaths per hour rose from {last["deathsPerHour"]} to {s["deathsPerHour"]}'))

    for a in s["activities"]:
        if a["started"] >= 5 and a["failRate"] >= 0.3:
            reasons = ", ".join(f"{r} x{c}" for r, c in a["topReasons"][:3])
            out.append(("medium", f'**{a["kind"]}** failed or timed out {a["failRate"] * 100:.0f} % of {a["started"]} tries ({reasons})'))

    for kind, count in sorted(s["problems"].items(), key=lambda p: -p[1]):
        per_h = count / hours
        if count >= 10:
            trend = ""
            if last and kind in last.get("problemsPerHour", {}):
                before = last["problemsPerHour"][kind]
                if before and per_h > 2 * before:
                    trend = f", up from {before}/h last run"
            out.append(("low" if not trend else "medium", f"Problem **{kind}** {count} times ({per_h:.0f}/h{trend})"))

    for spot in (s.get("stuckSpots") or [])[:5]:
        c = spot.get("Count", spot.get("count", 0))
        if c >= 3:
            out.append(("medium", f'Stuck {c} times around ({spot.get("X", spot.get("x")):.0f}, {spot.get("Y", spot.get("y")):.0f}) m'
                        + (f': {spot["LastDetail"]}' if spot.get("LastDetail") else "")))

    for c in s["combat"] or []:
        swings, hits, kills = g(c, "Swings", default=0), g(c, "Hits", default=0), g(c, "Kills", default=0)
        if swings >= 20 and hits / swings < 0.5:
            out.append(("medium", f'Hit rate on **{g(c, "Target")}** only {hits * 100 / swings:.0f} % ({hits} of {swings} swings)'))
        if hits >= 10 and not kills:
            out.append(("medium", f'{hits} hits on **{g(c, "Target")}** and no kill'))

    for gap in s["progressGaps"][:3]:
        out.append(("medium", f'No progress for {gap["minutes"]:.0f} min ({gap["fromMinute"]:.0f}-{gap["toMinute"]:.0f}), mostly '
                    + ", ".join(gap["mostlyDoing"])))

    if s["exhaustionsPerHour"] >= 20:
        out.append(("low", f'Stamina ran out {s["exhaustionsPerHour"]:.0f} times an hour'))
    f = s["frames"]
    if f.get("hitchesPerHour", 0) >= 30:
        out.append(("low", f'{f["hitches"]} frame hitches of 100 ms or more ({f["hitchesPerHour"]:.0f}/h), worst {f.get("worstMs")} ms'))
    if f.get("p95Ms") and f["p95Ms"] > 16.7:
        out.append(("low", f'95th percentile frame {f["p95Ms"]} ms (the target is 5 ms)'))

    for key, why in (s.get("blocked") or {}).items():
        out.append(("medium", f"Held up on **{key}**: {why}"))
    if s.get("neverSeen"):
        out.append(("low", "Never seen: " + ", ".join(s["neverSeen"])))
    for msg, k in (s.get("botErrors") or {}).items():
        out.append(("high", f"Bot error x{k}: {msg}"))
    lf = s.get("logFindings") or {}
    if lf.get("errors"):
        out.append(("high", f'{lf["errors"]} error line(s) in the editor log during the run'))
    order = {"high": 0, "medium": 1, "low": 2}
    out.sort(key=lambda x: order[x[0]])
    return out


def fmt(x, nd=1, dash="-"):
    if x is None:
        return dash
    if isinstance(x, float):
        return f"{x:.{nd}f}"
    return str(x)


def analysis_md(s: dict, prev: list[dict]) -> str:
    L = []
    L.append(f'# Bot run {s["stamp"]} on {s["build"]}\n')
    L.append(f'World {s["world"] or "?"} (seed {s["seed"]}), {s["minutes"]} min, started {s["startedLocal"] or "?"}, '
             f'ended {s["endedLocal"] or "(no end line: stopped early or crashed)"}. Commit {s["commit"][:10] or "unknown"}. '
             f'Telemetry schema {s["telemetrySchema"]}.\n')
    L.append(f'**{s["jobsPassed"]} of {s["jobsTotal"]} jobs passed · {s["deathCount"]} deaths ({s["deathsPerHour"]}/h) · '
             f'{s["kills"]} kills · {fmt(s["damageTaken"], 0)} damage taken · health {fmt(s["healthAveragePercent"], 0)} % on average**\n')

    L.append("## Likely gaps and bugs\n")
    fs = findings(s, prev)
    if fs:
        for sev, text in fs:
            L.append(f"- [{sev}] {text}")
    else:
        L.append("- Nothing stood out.")
    L.append("")

    if prev:
        last = prev[-1]
        L.append(f'## Against the last run ({last["stamp"]} on {last["build"]})\n')
        L.append("| | Last run | This run |\n|---|---:|---:|")
        rows = [("Minutes", "minutes"), ("Jobs passed", "jobsPassed"), ("Deaths", "deathCount"), ("Deaths per hour", "deathsPerHour"),
                ("Kills", "kills"), ("Damage taken", "damageTaken"), ("Stamina outs per hour", "exhaustionsPerHour")]
        for label, key in rows:
            L.append(f"| {label} | {fmt(last.get(key))} | {fmt(s.get(key))} |")
        L.append(f'| Frame p95 ms | {fmt(last["frames"].get("p95Ms"))} | {fmt(s["frames"].get("p95Ms"))} |')
        L.append("")
        L.append("| Job | Last run | This run |\n|---|---|---|")
        ids = list(dict.fromkeys([j["id"] for j in last["jobs"]] + [j["id"] for j in s["jobs"]]))
        for jid in ids:
            a = next((j for j in last["jobs"] if j["id"] == jid), None)
            b = next((j for j in s["jobs"] if j["id"] == jid), None)
            cell = lambda j: "-" if not j else f'{j["status"]}' + (f' {j["minutes"]:.1f} min' if j.get("minutes") else "")
            L.append(f"| {jid} | {cell(a)} | {cell(b)} |")
        L.append("")

    if s["deaths"]:
        L.append("## Deaths\n")
        L.append("| Min | Cause | Doing | Job | Where | Alive min | Damage last 15 s |\n|---:|---|---|---|---|---:|---:|")
        for d in s["deaths"]:
            where = f'{fmt(d["x"], 0)}, {fmt(d["y"], 0)}' if d.get("x") is not None else "-"
            cause = d["cause"] + (" (guessed)" if d.get("guessed") else "") + (" (downed first)" if d.get("downedFirst") else "")
            L.append(f'| {d["minutes"]:.1f} | {cause} | {d["activity"]} | {d["job"] or "-"} | {where} | {fmt(d["aliveMinutes"])} | {fmt(d["damageLast15s"], 0)} |')
        L.append("")
        L.append("By cause: " + ", ".join(f"{c} {k}" for c, k in s["deathCauses"].items()) + "\n")

    if s["damageBySource"]:
        L.append("## Damage taken\n")
        L.append("By source: " + ", ".join(f"{k} {fmt(v, 0)}" for k, v in s["damageBySource"].items()) + "\n")
        if s["damageByKind"]:
            L.append("By kind: " + ", ".join(f"{k} {fmt(v, 0)}" for k, v in s["damageByKind"].items()) + "\n")

    if s["combat"]:
        L.append("## Combat\n")
        L.append("| Target | Swings | Hits | Kills | Seconds per kill |\n|---|---:|---:|---:|---:|")
        for c in s["combat"]:
            k = g(c, "Kills", default=0)
            L.append(f'| {g(c, "Target")} | {g(c, "Swings")} | {g(c, "Hits")} | {k} | {fmt(g(c, "KillSecondsTotal", default=0) / k) if k else "-"} |')
        L.append("")

    if s["activities"]:
        L.append("## Activities\n")
        L.append("| Activity | Tries | Done | Failed | Timed out | Fail rate | Minutes | Top reasons |\n|---|---:|---:|---:|---:|---:|---:|---|")
        for a in sorted(s["activities"], key=lambda a: -a["minutes"]):
            L.append(f'| {a["kind"]} | {a["started"]} | {a["done"]} | {a["failed"]} | {a["timedOut"]} | {a["failRate"] * 100:.0f} % | {a["minutes"]} | '
                     + "; ".join(f"{r} x{c}" for r, c in a["topReasons"][:3]) + " |")
        L.append("")

    if s["timeline5min"]:
        L.append("## Every 5 minutes\n")
        L.append("| From min | Health avg | Health min | Stamina avg | Ferals in sight | Frame ms |\n|---:|---:|---:|---:|---:|---:|")
        for t in s["timeline5min"]:
            L.append(f'| {t["fromMinute"]} | {fmt(t["healthAvg"], 0)} | {fmt(t["healthMin"], 0)} | {fmt(t["staminaAvg"], 0)} | {fmt(t["feralsInSight"])} | {fmt(t["frameMs"])} |')
        L.append("")

    if s["itemsGained"] or s["crafted"] or s["built"]:
        L.append("## Items\n")
        if s["itemsGained"]:
            L.append("- Gained: " + ", ".join(f"{k} {v}" for k, v in s["itemsGained"].items()))
        if s["crafted"]:
            L.append("- Crafted: " + ", ".join(f"{k} {v}" for k, v in s["crafted"].items()))
        if s["built"]:
            L.append("- Built: " + ", ".join(f"{k} {v}" for k, v in s["built"].items()))
        if s["finalInventory"]:
            L.append("- Carried at the end: " + ", ".join(f"{k} {v}" for k, v in s["finalInventory"].items()))
        L.append("")

    lf = s.get("logFindings") or {}
    if lf.get("top"):
        L.append(f'## Editor log ({lf["errors"]} errors, {lf["warnings"]} warnings in {", ".join(lf["files"])})\n')
        for x in lf["top"][:20]:
            L.append(f'- {x["level"]} x{x["count"]}: {x["example"]}')
        L.append("")
    return "\n".join(L) + "\n"


# ------------------------------------------------------------------ index and trends

INDEX_FIELDS = ["stamp", "build", "commit", "world", "startedLocal", "minutes", "jobsPassed", "jobsTotal", "deathCount", "deathsPerHour",
                "topDeathCause", "kills", "damageTaken", "healthAveragePercent", "exhaustionsPerHour", "framesP95Ms", "hitches",
                "problemsTotal", "stuckJobs"]


def all_summaries() -> list[dict]:
    out = []
    if not os.path.isdir(RUNS):
        return out
    for name in sorted(os.listdir(RUNS)):
        path = os.path.join(RUNS, name, "summary.json")
        if os.path.exists(path):
            with open(path, encoding="utf-8") as fh:
                out.append(json.load(fh))
    return sorted(out, key=lambda s: s["stamp"])


def write_index_and_trends():
    runs = all_summaries()
    os.makedirs(RUNS, exist_ok=True)
    with open(os.path.join(RUNS, "index.csv"), "w", newline="", encoding="utf-8") as fh:
        w = csv.DictWriter(fh, fieldnames=INDEX_FIELDS)
        w.writeheader()
        for s in runs:
            w.writerow({
                "stamp": s["stamp"], "build": s["build"], "commit": s["commit"][:10], "world": s["world"], "startedLocal": s["startedLocal"],
                "minutes": s["minutes"], "jobsPassed": s["jobsPassed"], "jobsTotal": s["jobsTotal"], "deathCount": s["deathCount"],
                "deathsPerHour": s["deathsPerHour"], "topDeathCause": next(iter(s["deathCauses"]), ""), "kills": s["kills"],
                "damageTaken": s["damageTaken"], "healthAveragePercent": s["healthAveragePercent"],
                "exhaustionsPerHour": s["exhaustionsPerHour"], "framesP95Ms": s["frames"].get("p95Ms"), "hitches": s["frames"].get("hitches"),
                "problemsTotal": sum((s.get("problems") or {}).values()),
                "stuckJobs": " ".join(j["id"] for j in s["jobs"] if j["status"] != "passed"),
            })

    L = ["# Bot runs side by side\n", "Written by `python Tools/bot_runs.py` from every `summary.json` here. Newest last.\n"]
    L.append("| Run | Build | Min | Jobs passed | Deaths/h | Top death cause | Kills | Damage taken | Health avg % | Frame p95 ms |")
    L.append("|---|---|---:|---:|---:|---|---:|---:|---:|---:|")
    for s in runs:
        L.append(f'| [{s["stamp"]}]({s["stamp"]}_v{s["build"]}/analysis.md) | {s["build"]} | {s["minutes"]} | {s["jobsPassed"]}/{s["jobsTotal"]} | '
                 f'{s["deathsPerHour"]} | {next(iter(s["deathCauses"]), "-")} | {s["kills"]} | {fmt(s["damageTaken"], 0)} | '
                 f'{fmt(s["healthAveragePercent"], 0)} | {fmt(s["frames"].get("p95Ms"))} |')
    jobs = list(dict.fromkeys(j["id"] for s in runs for j in s["jobs"]))
    if jobs:
        L.append("\n## Jobs by run (minutes, or what happened)\n")
        L.append("| Job | " + " | ".join(s["stamp"] for s in runs) + " |")
        L.append("|---|" + "---|" * len(runs))
        for jid in jobs:
            cells = []
            for s in runs:
                j = next((x for x in s["jobs"] if x["id"] == jid), None)
                cells.append("" if not j else (f'{j["minutes"]:.1f}' if j["status"] == "passed" and j["minutes"] else j["status"]))
            L.append(f"| {jid} | " + " | ".join(cells) + " |")
    causes = list(dict.fromkeys(c for s in runs for c in s["deathCauses"]))
    if causes:
        L.append("\n## Deaths by cause and run\n")
        L.append("| Cause | " + " | ".join(s["stamp"] for s in runs) + " |")
        L.append("|---|" + "---:|" * len(runs))
        for c in causes:
            L.append(f"| {c} | " + " | ".join(str(s["deathCauses"].get(c, "")) for s in runs) + " |")
    kinds = list(dict.fromkeys(k for s in runs for k in (s.get("problems") or {})))
    if kinds:
        L.append("\n## Problems per hour by run\n")
        L.append("| Problem | " + " | ".join(s["stamp"] for s in runs) + " |")
        L.append("|---|" + "---:|" * len(runs))
        for k in sorted(kinds):
            L.append(f"| {k} | " + " | ".join(str((s.get("problemsPerHour") or {}).get(k, "")) for s in runs) + " |")
    with open(os.path.join(RUNS, "TRENDS.md"), "w", encoding="utf-8") as fh:
        fh.write("\n".join(L) + "\n")


# ------------------------------------------------------------------ import


def gz_copy(src: str, dst: str):
    with open(src, "rb") as fi, gzip.open(dst, "wb", compresslevel=9) as fo:
        shutil.copyfileobj(fi, fo)


def import_report(report_path: str, logs: list[str], force: bool) -> str | None:
    name = os.path.basename(report_path)
    m = REPORT_RE.match(name)
    if not m:
        return None
    stamp, build = m.group(1), m.group(2)
    folder = os.path.dirname(os.path.abspath(report_path))
    out_dir = os.path.join(RUNS, f"{stamp}_v{build}")
    if os.path.exists(os.path.join(out_dir, "summary.json")) and not force:
        print(f"  {stamp} already filed (use --force to redo)")
        return None

    with open(report_path, encoding="utf-8") as fh:
        report = json.load(fh)
    tele_path = os.path.join(folder, f"bot_{stamp}_v{build}_telemetry.jsonl")
    tele = read_jsonl(tele_path)
    header = next((e["data"] for e in tele if e.get("type") == "run"), {})
    pt_name = header.get("playtestLog") or report.get("PlaytestLogFile")
    pt_path = os.path.join(os.path.dirname(folder), os.path.basename(pt_name)) if pt_name else None
    ptlog = read_jsonl(pt_path) if pt_path else []

    start = parse_time(header.get("startedLocal") or report.get("StartedLocal")) or stamp_time(stamp)
    end = parse_time(report.get("EndedLocal")) or (start + dt.timedelta(minutes=float(report.get("Minutes") or 0)) if start else None)
    log_findings = scan_logs(logs, start, end)

    summary = summarize(report, tele, ptlog, stamp, build, log_findings)
    prev = previous_runs(stamp)
    os.makedirs(out_dir, exist_ok=True)
    shutil.copyfile(report_path, os.path.join(out_dir, "report.json"))
    md = report_path[:-5] + ".md"
    if os.path.exists(md):
        shutil.copyfile(md, os.path.join(out_dir, "report.md"))
    if os.path.exists(tele_path):
        gz_copy(tele_path, os.path.join(out_dir, "telemetry.jsonl.gz"))
    if pt_path and os.path.exists(pt_path):
        gz_copy(pt_path, os.path.join(out_dir, "playtest_log.jsonl.gz"))
    with open(os.path.join(out_dir, "summary.json"), "w", encoding="utf-8") as fh:
        json.dump(summary, fh, indent=1, ensure_ascii=False)
    with open(os.path.join(out_dir, "analysis.md"), "w", encoding="utf-8") as fh:
        fh.write(analysis_md(summary, prev))
    print(f"  filed {stamp} ({build}): {summary['jobsPassed']}/{summary['jobsTotal']} jobs, {summary['deathCount']} deaths -> {os.path.relpath(out_dir, REPO)}")
    return out_dir


def main():
    for stream in (sys.stdout, sys.stderr):
        try:
            stream.reconfigure(encoding="utf-8", errors="replace")
        except (AttributeError, ValueError):
            pass
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = ap.add_subparsers(dest="cmd", required=True)
    imp = sub.add_parser("import", help="file the runs of a bot folder (or one report .json) in the repo")
    imp.add_argument("path")
    imp.add_argument("--logs", nargs="*", default=[], help="editor log file(s) or folder(s) to scan for warnings and errors")
    imp.add_argument("--force", action="store_true", help="file a run again even if it is already filed")
    sub.add_parser("trends", help="rewrite index.csv and TRENDS.md from the filed runs")
    show = sub.add_parser("show", help="print a filed run's analysis")
    show.add_argument("stamp")
    args = ap.parse_args()

    if args.cmd == "import":
        paths = []
        if os.path.isdir(args.path):
            paths = sorted(os.path.join(args.path, f) for f in os.listdir(args.path) if REPORT_RE.match(f))
        else:
            paths = [args.path]
        if not paths:
            sys.exit(f"no bot_<stamp>_v<build>.json in {args.path}")
        filed = [p for p in (import_report(p, args.logs, args.force) for p in paths) if p]
        write_index_and_trends()
        print(f"{len(filed)} run(s) filed; index.csv and TRENDS.md rewritten in {os.path.relpath(RUNS, REPO)}")
        for p in filed:
            print(f"  read {os.path.relpath(os.path.join(p, 'analysis.md'), REPO)}")
    elif args.cmd == "trends":
        write_index_and_trends()
        print(f"rewrote {os.path.relpath(RUNS, REPO)}/index.csv and TRENDS.md")
    elif args.cmd == "show":
        hits = [d for d in os.listdir(RUNS) if d.startswith(args.stamp)] if os.path.isdir(RUNS) else []
        if not hits:
            sys.exit(f"no filed run starts with {args.stamp}")
        with open(os.path.join(RUNS, hits[-1], "analysis.md"), encoding="utf-8") as fh:
            print(fh.read())


if __name__ == "__main__":
    main()
