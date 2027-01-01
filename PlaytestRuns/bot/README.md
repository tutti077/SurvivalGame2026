# Playtest bot runs

Every bot run, filed by `python Tools/bot_runs.py import <bot data folder> [--logs <editor log or logs folder>]`, so runs can be
compared now and months from now (Mark 2027-01-01).

- `<stamp>_v<build>/` - one run: `report.md` / `report.json` (the game's report), `telemetry.jsonl.gz` (every sample and event,
  one JSON object a line), `playtest_log.jsonl.gz` (the host-wide playtest log of the run), `summary.json` (the run in a fixed
  shape), `analysis.md` (the run against the last one, and the likely gameplay gaps and bugs, most serious first).
- `index.csv` - one row a run.
- `TRENDS.md` - every run side by side: jobs, deaths by cause, problems per hour.

The bot's files on the PC: `<sbox>/data/local/survivalgamebasics#local/2Tgames/playtest/bot/`. `bot_live.json` there says what the
run that is going is doing now. See AGENTS.md, "Playtest bot", for what each file holds.
