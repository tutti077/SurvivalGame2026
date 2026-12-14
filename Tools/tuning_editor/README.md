# Tuning editor

A local browser page for every value in `Assets/data/*.json`, laid out as spreadsheet tabs.

Double-click **`tuning_editor.bat`** at the project root, or:

```
python Tools/tuning_editor/server.py
```

It opens http://127.0.0.1:8765 (only this PC can reach it; `--port N`, `--no-browser`). Ctrl+C in the window stops it.

## Using it

- **Tabs** along the top are systems (Combat, Animals & AI, Items & Loot, Crafting & Building, World, Quests & Hub, UI);
  the second row is the data files of that system. Each file says what it tunes and which C# classes load / use it.
- **Click a cell** to edit it. Enter saves and moves down, Tab saves and moves right, Esc cancels. True / false cells are
  a drop-down. The cell flashes green when it is saved.
- **Grey striped cell** = that row does not have the field yet: click to add it. A striped cell in a group column (an
  animal with no `loot`) adds the group, starting as a copy of another row's first entry.
- **Group cells** (a loot list, a recipe's ingredients) open in a side panel; edit them the same way. Hover a row
  header there for ⧉ (duplicate the row right below it) and ✕ (delete it).
- **rows ↔ columns** flips a table (handy for animals: one column per species).
- **Pictures:** every row that is an item, recipe, build piece, augment or status effect shows its icon on the left;
  cells holding an item id get a small icon too. Entities (animals, scav, boss) show their bestiary picture from
  `Assets/ui/bestiary/<key>.png`; a species without a model yet has none.
- **Combat:** `melee_weapon_classes.json` shows one chart per weapon type (fields in the same order, side by side), with
  the weapons of that type (`equipment_profiles.json` `weaponClass`) along the top. Any file can do this: add
  `"cards": ["<list name>"]` to its row in `tabs.json`.
- **Find** box: matching column names show only those columns, otherwise it keeps the rows that contain the text.
- **Change note** box: written into the history with every save until you clear it.
- Underlined column headers / row names carry the comment written next to that field in the JSON (hover).

## What a save does

1. Replaces exactly that value in the JSON file. Comments, layout and key order stay as they were.
2. Refuses a save when the file changed under the page (another tool or session), a decimal in a field the game code
   reads as a whole number (it would stop the whole file loading), or text in a number cell.
3. Appends one line to `tuning_history.jsonl` here: number, time, file, path, row, old, new, build, note. The
   **History** tab lists every change; **revert** puts the old value back (as a new change).
4. For `melee_weapon_classes.json`, updates the matching cells of `combat_timings.csv` (the two must mirror).
5. Bumps `Assets/data/tuning/reload_stamp.json`. The game (`Code/Hacks/TuningDataReload.cs`) re-reads the saved file on
   every play start and within 2 s while playing. Things already spawned (an animal, a placed piece) keep the old value
   until they respawn. `tuning_reload [file]` in the console does it by hand.

## Files

- `server.py` - the local server (standard library only).
- `jsonc_edit.py` - reads the JSON-with-comments data files and edits one value in place.
- `tabs.json` - the tab layout and the one-line description of each file. A data file not listed shows under *Other*.
- `web/` - the page.
- `render_bestiary.csx` - renders the bestiary pictures: start play in any scene, then sbox MCP
  `run_csharp {"path": "<repo>/Tools/tuning_editor/render_bestiary.csx"}`. Add a line to its list for a new entity
  prefab (the file name is the key the data files use).
- `tuning_history.jsonl` - the change log (created on the first save; append-only).
