---
name: work-queue
description: The WORK QUEUE — the master process for AFK runs. Takes the work in next_prompt_for_claude.txt (plus anything in the message), starts worker sessions a few at a time, and keeps starting more for 10-15 hours as the Claude plan limits allow; halts for Mark when weekly usage runs ahead of pace. Triggers on "run the queue", "work the queue", "queue this up", "resume the queue", "queue status".
---

# Work queue

## Goal

Mark sends one prompt with a lot of work and walks away. This session is the **master**: it does none
of the work itself. It splits the work into tasks, starts each task in its own worker session, starts
the next ones as workers finish or as the 5-hour usage window resets, and stops everything for Mark
when the weekly usage is running ahead of pace.

## Brief format

- **"run the queue"** — work everything in `next_prompt_for_claude.txt` (repo root, Mark's inbox).
- **"queue this up: …"** — the same, plus the work written in the message.
- **"resume the queue"** — a master died or was halted; pick the state back up (step 1, then the loop).
- **"override"** / **"keep going"** after a halt — Mark confirmed: `queue.py override`, then the loop.
- **"queue status"** — print `queue.py list` and the latest usage, nothing else.

Defaults Mark can change in the brief or with `queue.py config`: 3 workers at once, plan to 90 % of the
5-hour window, weekly usage at most 30 points above the even pace line and never past 85 %.

## Files

| File | What |
|------|------|
| `next_prompt_for_claude.txt` | Mark's inbox: free text, one bullet per job. The master empties it into the state. |
| `.claude/queue/queue.py` | Task state, pacing decision, the wait. `python .claude/queue/queue.py -h` lists the commands. |
| `.claude/queue/state.json` | The tasks (Mark's words verbatim), usage samples, halt / override. Not committed. |
| `.claude/queue/done/` | One file per finished worker; `queue.py wait` returns on it. |

## Why the master holds one long turn

The app refuses `start_session` on a turn that a timer, a scheduled task or another session's message
started, and it only continues a parent once **all** its sessions are idle. So the master never ends
its turn while work remains: it waits inside the turn with `queue.py wait` (a foreground command, at
most 10 minutes a call), which returns the moment a worker reports. Every start then happens in
Mark's own turn. Keep the master's context small: do not read task files, diffs or worker transcripts.

## Procedure

1. **Set up.** `request_keep_awake` (`until: "session_idle"`). `queue.py list`: tasks still `running`
   from a dead master are checked against `list_sessions {"linked": true}` — a session that is not
   running any more goes to `paused` (`queue.py set`).
2. **Take in the inbox.** For each bullet in `next_prompt_for_claude.txt` and each job in the message:
   write Mark's words, unchanged, to a scratchpad file and `queue.py add` it with a title, the area
   (a commit tag from CLAUDE.md: `ui`, `player`, `environment` …), `--editor` when it needs the s&box
   editor to build or verify (most gameplay and art does; docs, data and reports do not) and a size.
   - Bullets about the same thing become one task (the prompt file holds all of them).
   - A bullet that only says more detail is coming, or that cannot be done without a choice only Mark
     can make, is added and set `needs-mark` with the question as the note. Do not guess.
   - A bullet that `git log` shows already shipped is added and set `needs-mark` with the commit in
     the note. Do not re-do it and do not drop it silently.
   - Remove each taken bullet from the inbox file. Leave its header.
3. **Loop** until no task is `pending`, `running` or `paused`:
   1. `get_usage`, then `queue.py sample --five … --five-reset … --weekly … --weekly-reset … --fable …`
      (the 5-hour, "Weekly · all models" and "Weekly · Fable" rows). Act on the first line:
      - **`GO n`** — start up to `n` tasks (step 4). Paused tasks first, then inbox order.
      - **`HOLD <time>`** — start nothing. Wait (step 5) until `<time>`, then sample again.
      - **`STOP_WORKERS <time>`** — `stop_session` every running worker, `queue.py set <id> --status
        paused`, wait until `<time>`, then sample again.
      - **`HALT <reason>`** — `stop_session` every running worker and set them `paused`,
        `PushNotification` ("Queue halted: weekly usage …"), write the report (step 6) and **end the
        turn**. Nothing restarts until Mark answers.
   2. Wait (step 5), then go to 3.1.
4. **Start a task.**
   - Never run two tasks with the same area at once (they would edit the same files on `main`).
   - At most two running tasks may need the editor (the MCP queue's top pair, commandment 6); fill
     the other slots with tasks that do not.
   - `start_session` with `initiation: "user_asked"`, `context: "fresh"`, `use_worktree: false`, the
     worker brief below as `prompt`, and the `background` line. Then
     `queue.py start <id> --session <local_…>`.
   - A paused task is resumed, not restarted: `SendMessage` to its session ("The usage window reset.
     Carry on with <id> from where you stopped.") and `queue.py start` it again.
5. **Wait.** `python .claude/queue/queue.py wait --seconds 570` in the foreground with a 600000 ms
   timeout.
   - `FINISHED <id> <status>` — a worker reported. Go to 3.1 at once: there is room for another.
   - `TIMEOUT` — wait again. Every third timeout in a row (about 30 minutes) go to 3.1 instead, and
     check `list_sessions {"linked": true}`: a worker that is no longer running but never reported
     ended on a question or an error — read its last message (`get_session`), then set it
     `needs-mark` or `failed` with one line in the note.
   - While holding for a reset, only wait; sample again once the clock has passed the reset time.
6. **Report** when the queue is empty or halted. `PushNotification` one line. Then one table: task,
   status, session link, the worker's note. Under it: what is waiting on Mark (every `needs-mark`
   and `failed` task with its question), the usage spent by the run (first and last sample), and
   that nothing was committed.

## Worker brief

`background`: "You are one worker of an AFK work queue on the SurvivalGame2026 repo. Mark is away and
cannot answer. Other worker sessions are editing other areas of the same `main` checkout right now."

`prompt`:

```
Queue task <id> — priority <n> in the MCP queue (CLAUDE.md commandment 6).

Mark's request, in his words:
<the prompt text from state.json, unchanged>

Rules for this run:
- Follow CLAUDE.md and AGENTS.md as always: build it, verify it in the editor, run the tests the gates owe.
- Mark is away. Do not stop to ask. Where the request leaves a small gap, follow the pattern already
  in that subsystem and say what you chose. Where the gap is a real design choice only Mark can make,
  do the parts that do not depend on it and report needs-mark with the exact question.
- Touch only what this task needs. Do not commit, push or start other sessions.
- Wait your turn for the editor; never stop another session's play session.
- Your last command, before the final reply, is exactly one of:
    python .claude/queue/queue.py done <id> --status done --note "<one line: what now works>"
    python .claude/queue/queue.py done <id> --status needs-mark --note "<the question for Mark>"
    python .claude/queue/queue.py done <id> --status failed --note "<what blocked it>"
  Run it even if the work did not finish. The queue cannot start the next task until you do.
```

## In scope / Out of scope

- In: the inbox file, `.claude/queue/**`, starting / stopping / messaging the sessions it started.
- Out: doing a task itself, editing game code or assets, committing, touching sessions it did not
  start, changing permission modes, raising its own limits without Mark's "override".

## Quality bar

- Mark's words reach the worker unchanged.
- No task starts when the pacing line says `HOLD`, `STOP_WORKERS` or `HALT`.
- Every task ends `done`, `needs-mark` or `failed` with a note; none is lost between the inbox and the state.
- The master's turn ends only on a finished queue or a halt, with the report and a push notification.
