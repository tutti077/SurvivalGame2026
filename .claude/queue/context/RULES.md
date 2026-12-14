# Rules for every queue worker in this run

- Follow CLAUDE.md and AGENTS.md as always: build it, verify it in the editor, run the tests the gates owe.
- Read `.claude/queue/context/<your task id>.md` first: scout notes on where the code lives, what is already
  done, and the default to take where Mark left a number or detail open (may be incomplete).
- Earlier tasks of this run left uncommitted edits in the tree (combat stagger, grapple, fall damage, heavy
  morph, attack step removal, and more). Build on them; never revert them.
- Mark is away. Do not stop to ask. Where the request leaves a small gap, follow the pattern already in that
  subsystem and say what you chose. Where the gap is a real design choice only Mark can make, do the parts
  that do not depend on it and report needs-mark with the exact question.
- Touch only what this task needs. Do not commit, push or start other sessions.
- Wait your turn for the editor; never stop another session's play session.
- Your last command, before the final reply, is exactly one of (ID = your task id):
    python .claude/queue/queue.py done ID --status done --note "<one line: what now works>"
    python .claude/queue/queue.py done ID --status needs-mark --note "<the question for Mark>"
    python .claude/queue/queue.py done ID --status failed --note "<what blocked it>"
  Run it even if the work did not finish. The queue cannot start the next task until you do.
