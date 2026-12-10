# Task list

A local browser page with three tabs: the **Development** and **Art** task lists, and **Overall**, the status of
everything, with a subtab per side (Development, Art, Sound, Clerical).

Double-click **`TaskList.bat`** at the project root, or:

```
python Tools/task_list/server.py
```

It opens http://127.0.0.1:8770 (only this PC can reach it; `--port N`, `--no-browser`). Closing the window stops it.

## The pages

**Development / Art** - the two task lists. An ordered table, the top row is the highest priority.

- Add a task with the boxes at the top (title, folder, who), or from a row of the Overall page with its *Assign to* box.
- Change the priority by dragging a row by its grip (☰), or with the arrows (⤒ to the top, ▲ ▼).
- *Open folder* opens that folder in Explorer. Folders are stored relative to the project, so the link works on every PC.
- Columns: #, priority, picture, name, task, who, status, notes, folder, stage. *Task* shows a red **!!** and how many
  tasks are still to do ("2 Tasks"); click it to open the row's task list in the side panel: bullets you add (Enter, or
  paste several lines), tick off when done, and remove. *Notes* is the number of notes; notes are just notes, no ticks.
- Click the title or the *Who* cell to edit it. *Status* is To do / In progress / Needs review / Done.
- A task made from an Overall row shares that row's picture, stage and notes.

**Overall** - the status of everything, one subtab per side. Any row can go on either task list with *Assign to*.

- **Art** is a table that fills itself in from the project each time the page loads: items (`resources.json`, the recipes,
  the equipment and world-model tables), build pieces (`build_pieces.json`), entities (`animal_behaviors.json`,
  `bosses.json`), animation clips (`<rig>@<clip>.fbx`) and every model (`.vmdl`) under `Assets/models`. A new model
  shows up by itself. A row whose object was deleted moves to *Gone from the project* with its notes, until it is removed.
  - *Biomes*: every row has a biome when its files sit in a biome's environment folder, or it is an animal (with its
    model and clips) that the biome spawns. Click a biome to hide or show it, *only* to see just that one; *No biome*
    holds everything else. *Order: By biome* lists Clover Hills first, then Redwood Forest, Amber Dunes, Mountain.
- **Development**, **Sound** and **Clerical** are outlines kept by hand: a system, the parts under it, the parts under
  those (Fishing > Design > Upgrades). Every level has its own stage and notes and can be assigned on its own.
  - *+ sub* on a row adds a row under it (Enter adds and stays open for the next one, Esc closes).
  - *Paste a list* takes a whole outline: one row per line, nested by indentation or written as `Fishing > Bait > Worms`.
    Rows that are already there are reused, so pasting the same list twice adds nothing.
  - *Inside it* shows the stages of everything under a row. Removing a row removes what is under it.
- Tick rows and use *Set stage of N ticked* to change many at once.

**Notes and pictures** - click a picture or a notes cell to open the side panel.

- Write a note (Ctrl+Enter adds it); it is signed with the name in *I am* (starts as your git user name).
- The table shows how many notes a row has.
- Drop a picture on the big picture, paste a screenshot (Ctrl+V) or click it to pick a file: that becomes the row's picture.

## Stages

`data/stages.json` holds both lists (name, colour, what it means). Development: Not started, Prototype, Feature complete,
Design locked, Content ready, Pending QA tests, Release ready. Art: N/A, Placeholder, In progress, Ready for review,
Look locked, Game ready, Release ready. Sound: as Art, with Sound locked. Clerical: N/A, Not started, In progress,
Waiting on someone, Done. A row nobody has set yet shows *Not set*.

## Pictures of the models

```
python Tools/task_list/render_previews.py            (missing or out-of-date pictures)
python Tools/task_list/render_previews.py --all
python Tools/task_list/render_previews.py player/body
```

Starts Blender once, headless, and renders every model that has its `.blend` beside it to
`previews/auto/<path below Assets/models>.png` (256 px). Items show their inventory icon, which is a render of the
item's own model (`python Blender/scripts/create_item_icons.py`, 256 px into `Assets/ui/items/`; item models are left
out of `previews/auto/`), entities their bestiary picture. A picture dropped on a row is saved to `previews/` and wins over all of these.

## Files (commit these so the other person sees the changes)

| File | Holds |
|------|-------|
| `data/dev_tasks.json`, `data/art_tasks.json` | the two task lists, in priority order |
| `data/<side>_progress.json` (dev, art, sound, clerical) | stage, notes and picture of each Overall row that has any; the rows added by hand, with their parent |
| `data/stages.json` | the stage lists |
| `previews/` | pictures dropped on rows; `previews/auto/` the Blender renders |

Every change is written the moment it is made. The **not committed yet** badge in the header means these files differ
from the last commit. The files are written one value per line with sorted keys, so two people editing different rows
merge without conflicts. *Refresh* (or clicking back into the page) reads the files again after a pull.
