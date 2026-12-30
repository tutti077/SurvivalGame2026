# CLAUDE.md — SurvivalGame2026

Engine: **s&box** (C#, `Component` / `GameObject` / prefab model, Source-2 units).
Assembly: `survivalgamebasics` (`Code/`), editor tools in `Editor/`.
Namespace: `Survival` (a few `Game` / `Sandbox` roots).

This file holds the rules, Mark's guidelines and the paths Claude needs to build things inside the
project's boundaries and art style. How a system works lives in **`AGENTS.md`** (read it before
touching player pawn gameplay, movement, pools or combat) and in subsystem docs:
`Code/Environment/docs/ENVIRONMENT.md` (wind, grass, sky, lighting, terrain look),
`Code/World/TerrainPreview/docs/TERRAIN_PREVIEW.md`, `Code/World/Voxel/docs/VOXEL.md`,
`Code/UI/docs/UI_THEME.md` (the UI theme: every colour / font / radius comes from it).

---

## The seven commandments

### 1. Player feature umbrellas

All player-facing behavior in these domains is owned and **tuned through** these components.
Add properties, hooks and call paths **here**. Do not invent parallel systems.

| Domain | Owner | Scope |
|--------|-------|-------|
| Movement | `Code/Player/PlayerMovement.cs` | Locomotion, modes, motion rules for the pawn (grapple / wingsuit / augment abilities are partials of this class) |
| Vitals | `Code/Player/PlayerVitals.cs` | Loss/gain of health, stamina, oxygen. Host bookkeeping may live on `VitalsAuthority`; per-pawn tuning stays here |
| Combat | `Code/Player/PlayerCombat.cs` | Attacks and blocks — input, phases, weapon tuning, client vs server flow. Host validation may live on `CombatAuthority`; designer-facing combat params stay here |
| Animation | `Code/Player/PlayerAnimation.cs` | Citizen hold poses, attack anim triggers, left-swing mirror, demo held props, **hit reaction** |
| Augments | `Code/Player/PlayerAugments.cs` | Crafted body augments: 6 parts × 3 sockets + bank. Enhance (augment cores) opens sockets, placing is free/pending, Augment (gold coins) commits — costs in `Code/Augments/AugmentSlot.cs` (`AugmentBodyParts`) |

Other subtrees (environment, AI, networking, building, inventory) are their own systems — this
rule is about **this player prefab's** movement, vitals, combat and animation.

### 2. End every reply with the footer

Every **final** assistant reply in this repo ends with, in this order:

1. `Build label — vX.Y.Z (Assistant)` — the current `GameBuildLabel.Display` value.
2. A blank line, then a section headed exactly **`What's needed from you`**: concrete follow-ups
   (prefab/scene edits, tests to run, settings to verify, decisions only the user can make).
   If nothing applies, use one bullet: **Nothing required on your side for this change.**

### 3. Deprecate cleanly

When you replace or remove behavior, **delete the old path in the same change**.

- Delete superseded types and one-line facade wrappers.
- Remove settings properties, editor tab entries and `CloneForGenerate` copies that no longer
  affect output.
- Remove call sites that existed only for the old path.
- Update `AGENTS.md` and subsystem docs.

Old preview JSON may still carry removed keys — keep those as **plain fields** (no `[Property]`)
in `Code/World/TerrainPreview/TerrainPreviewSettings.Legacy.cs`. Never keep a designer toggle
that no longer runs code.

Before closing: can you grep the old type name and get zero runtime callers? Does every remaining
setting change something visible in `Sample()` or the editor preview?

### 4. No `Ensure*` bandage components

When a prefab or scene object is missing what it needs, **fix the asset**.

Forbidden: components named `Ensure*` / `AutoWire*` / `Bootstrap*` whose job is to create missing
gameplay components on other objects at start; folder scripts that walk children and
`Components.Create<T>()`; "it works in play mode" while the prefab still lacks the components.

Required instead: author the real components on the prefab (`ChopableTree` + `DamageReceiver` on
tree prefabs, etc.); for non-prefab scene instances add them in the scene; repair bad prefab
instance patches (`RemovedObjects`) rather than compensating in code.

Allowed (not this commandment): catalog `EnsureLoaded()` for JSON caches; private helpers that
build transient UI / preview / physics for an object that already owns the feature; one-time
migrations the user explicitly asked for.

### 5. Meters are the design language; convert once, at the read site

**Designer-facing values are written in meters.** A property named `…Meters` holds exactly the
number the user said: 100 m → **100**. Never pre-scale that number in the property, in JSON, or in
a scene transform you type by hand.

**The world is not 1:1.** s&box inherits Source units, and this project has two factors:

| Space | Factor | Converter |
|-------|--------|-----------|
| Terrain, environment, sky, fly-cam, harvest, containers, grapple | 40 u/m | `TerrainWorldUnits.MetersToEngine` |
| Pawn distances (shove, bow range, wingsuit) | ≈40 u/m | `BodyHeight / 1.8` (Citizen `BodyHeight` 72 ≈ 1.8 m) |
| Build pieces — snap math, piece colliders, camp layouts | 40 u/m | `BuildModuleDimensions.UnitsPerMeter` (kit vmdls import at 0.4) |

Convert **once**, inside the system that owns the value. A number that has already been converted —
a mesh AABB, a `BuildPieceModelCache` extent, a `BoxCollider.Scale` — is in final world units;
**do not scale it a second time.** That double-scale is what put the build snap points in the wrong
place.

The build kit's old 50 u/m was retired 2026-11-08 (Valheim scale: a 2 m wall is 80 units, just over the
72-unit pawn). A floor meets other pieces at its **face**, never its mid-plane
(`BuildSnapPlacement.ApplyFloorFaceOffset`), so a 0.25 m deck does not eat the room's headroom.

### 6. One prompt at a time on the editor — take turns in the MCP queue

The s&box editor serves **one prompt at a time**. Before any editor call (play start / stop, open
scene, `run_csharp`, console commands, screenshots), check that no other session is using it
(`list_sessions`: nothing running; a play session you did not start belongs to someone else). If it
is busy, do the work that needs no editor and **wait** for it to go idle. Never stop, restart or
re-scene another prompt's play session, never open a second editor, and never retry a denied
`play_start` more than once. Mark 2026-11-09: "One prompt can't stop on another and steal the MCP."

**The MCP queue** (Mark 2026-11-18). When several sessions need the editor, they take turns in a
queue so it is in use nonstop until all the work is done. Priority 1 = first.

- **A session never asks for its priority or slot — it works it out** (Mark 2026-11-24). If Mark's
  first prompt to the session names a priority ("priority 2"), that is its number. If not, the order
  the first prompts were sent decides: the session started earliest ranks highest. Named numbers stay
  put; unnumbered sessions fill the free numbers in start order. Read the other sessions and their
  start times from `list_sessions`.

- **Slot 1 holds the editor. Slot 2 is next. Slot 3 and beyond wait** — they do editor-free work
  and do not touch the MCP.
- **Hold the editor only while you are using it.** The moment the holder goes back to code (fixing
  what the test showed) it **releases**: let a running suite print `RESULT`, stop its own play
  session, put temporary settings back, leave the editor idle. Releasing drops it to slot 2 and
  moves slot 2 up to slot 1. So the top two sessions swap back and forth, each testing while the
  other codes.
- **A session leaves the queue** when its work is completely finished or it is waiting on Mark. It
  releases the editor first. Everyone behind moves up one slot, so the first waiting session joins
  the top pair.
- **A session Mark answers takes its old priority back.** The top pair is always the two
  lowest-numbered sessions that have work: priority 3 never works the MCP while priority 1 sits
  behind it. The returning session does not interrupt — if a higher-numbered session holds the
  editor, wait for it to release, then flip; that session goes back to waiting.
- **Take the editor only when you are in slot 1 and it is idle.** In slot 2, wait for the holder to
  release — never take it from them. Say in your reply when you take and when you release.

```
1 2 3  →  1 releases  →  2 1 3  →  2 releases  →  1 2 3  …  1 finishes  →  2 3  →  3 2  →  2 3  …
1 waits on Mark  →  2 3  →  3 2  →  Mark answers 1  →  3 releases  →  1 2 3
```

### 7. Never take the mouse while Mark is at the PC

Computer use (taking over the mouse, keyboard or screen - it also hides his open windows) is off
while Mark is sitting at the PC using it. Mark 2026-12-07: do "not steal the mouse while im actively
sitting here and using my pc".

- **Allowed only** when the prompt was sent remotely (he is away from the PC) or the machine is idle
  and unattended (his example: 5 am).
- **When he is there** and a step can only be done with the mouse (launching a `.bat` or a Windows
  program from a session that has no Windows shell): do not request control. Say exactly what needs
  clicking and let him do it, or leave that step for an unattended run.
- If it is unclear whether he is at the PC, assume he is.

---

## Working rules

### Ask before assuming

Ask when requirements, naming, data shape or ownership are not explicitly stated. Do not guess at
item stats, slot layouts, component hierarchy or migration strategy. Summarise your understanding
and list open questions when a request spans multiple systems. Exception: follow patterns already
established in the same subsystem. When Mark reports something "doesn't work", fix the exact thing
he named; when he proposes a mechanism ("it's like X"), test that against the code first.

### Infrequent validation

Default to doing **less work, less often**. Checks exist to keep the game inside defined bounds and
stop cheating — not to re-prove correctness every frame.

| Moment | Validate? |
|--------|-----------|
| Client preview / UI / local feedback | Light, cached, approximate is fine |
| Player commits an action (place, craft, spend) | Yes — once, on the path that matters |
| Server / host authority | Yes — full rules; anti-cheat lives here |
| Every frame / ray / neighbour | **No** — use cached or incremental state |

Cache immutable or slow-changing data (prefab bounds, snap locals, catalogs) once per piece or
version. Never clone/spawn/trace the world in a loop to "verify" what a cached value already
answers. Invalidate only on real change. Prefer incremental updates over full-scene scans. Client
RPC sends intent; the host re-validates once.

If you cannot say what cheat or boundary failure a check stops, it does not belong in a hot path.

### Live editor (sbox MCP) and finishing work

- After any C# edit, confirm the editor compiled it (`LastCompileSucceeded`) before measuring or
  claiming a result.
- Inspect every case Mark named in the editor before calling visual work done; list what still
  looks wrong.
- **Always use the sbox MCP — autonomously** (Mark 2026-10-27: "DO ATTEMPT to use it, that's what
  makes it awesome"). Compile-check, open scenes, play and screenshot without asking. If it is not
  answering, try to get it back yourself: the `sbox-cli --call` bridge, and launching `sbox-dev.exe`
  on the project if no editor is running (check `sbox-cli --list` first so you never open a second one).
- **Only if that still fails, pause and tell Mark what is blocked.** Never branch the work off or land
  it untested. Work that needs no editor (docs, JSON, Blender) can continue meanwhile.
- Autonomous never means grabbing a busy editor: commandment 6 — wait for your turn in the MCP queue.

### Shared main, several sessions

Mark runs several sessions on `main` at once (2026-10-27). Keep the work on `main` — no extra
branches or worktrees unless he asks. Stage and commit **only the files your session changed**;
never sweep another session's edits into your commit.

### Commit messages

Every commit subject starts with one of the lowercase bracket tags below, then a short lowercase
summary: `[terrain] river trough carve, flowing clear water …`. No untagged subjects, merges included.

- **`[environment]`** for ALL things pertaining to the environment (Mark, 2026-10-21): trees, rocks,
  ground foliage, grass, wind, sky, day/night, environment asset moves — anything under
  `Code/Environment/`, `Code/World/Environment/` or `Assets/*/environment/`.
- Other tags in use: `[terrain]` `[building]` `[vehicles]` `[weapons]` `[items]` `[ui]` `[player]`
  `[ai]` `[lighting]` `[assets]` `[hacks]` `[extras]` (small misc). Reuse one of these before
  inventing a new tag.

### Patch bump

Every user prompt bumps the semver **patch** of the build label in `Assets/data/build_label.txt`
(read by `GameBuildLabel.Display`; a data file, so the bump never recompiles the game — never put the
number back in C#) **once**, at the end of the reply — code, asset / Blender work and chat-only answers alike (Mark,
2026-09-28: the label counts prompts). **Never commit a label bump on its own** (Mark 2026-10-27):
the bumped file rides along in the next real commit.

### Human verification log

**`VERIFY.md`** at the repo root holds only what Mark explicitly asks to have added ("add this to the
verify list"). Claude never adds V-rows on its own initiative — things it could not check by eye go in
that reply's **What's needed from you** as plain text. When Mark asks for a row: ID, date, build,
area, what to check, how to reproduce in under a minute, status; cite it in the footer
(`VERIFY V-003`). Only Mark closes or clears rows. The *Fable review queue* section is separate:
work by Opus gets an `F-NNN` row there for Fable to re-check, cited in the footer.

### Knowledge base

**`KNOWLEDGE.md`** at the repo root records what we figured out, one bullet per finding under an area tag
(`- [model] - baked far cards from the LOD3 mesh … (date)`), so it is not checked twice (Mark 2026-11-24). **Before
starting work, search it for the tags of the area you are about to touch** (`[model]` before model work, `[networking]`
before netcode …) and read those entries. **When something is finally figured out** - a cause found, an approach that
worked or one that failed - add a bullet in the same change: what was done, what it showed, where the code lives, one or
two sentences. Correct or remove an entry that turns out wrong. Reuse an existing tag before inventing one.

### Cool ideas list

When Mark says "remember this idea for later" (or similar), append it to **`IDEAS.md`** at the repo
root in his own words: sequential `I-NNN`, date, the idea, one optional context line. Record, don't
design: no plan, estimate or counter-proposal. Only Mark reorders, merges or removes ideas; when one
is picked up he moves it to *Picked up*. Mention the new ID in **What's needed from you** (`IDEAS I-003`).

### Automated tests

A **test** is a regression guard that runs by itself whenever its system is touched — unlike a
routine (below), nobody asks for it. Each suite is a play-mode console command that fights / drives
real prefabs through the host path, reads its expected numbers from the live tuning (so retuning
never fails it, broken behaviour does), and logs `[Tag] PASS|FAIL <case>` then one `RESULT` line.

| Suite | Command | Code | Gate scope (edits that make it owed) |
|-------|---------|------|--------------------------------------|
| Combat | `combat_test` | `Code/Combat/Tests/CombatTest.cs` | `Code/Combat/**`, `PlayerCombat*.cs`, `Melee*.cs`, `SwordStrikeBlade.cs` + `sword_strike_blade.json` (the ferals' strike hit path), `PlayerStrikeBlade.cs` + `player_strike_blade.json` (the players', rewritten by every `create_player_anims.py` export), combat types, `PlayerAnimation.HitReaction.cs`, `VitalsAuthority` / `ArmorMitigation`, `melee_weapon_classes.json`, `melee_block_outcomes.json`, `combat_timings.csv` |
| Sword animation | `anim_test` + offline `create_sword_anims.py -- check` | `Code/Player/Tests/AnimTest.cs`, `Blender/scripts/create_sword_anims.py` | `PlayerAnimation*.cs`, `Code/Player/Tests/AnimTest.cs`, `Assets/models/player/{animations,animgraphs}/**`, `human_male_sword.vmdl`, `create_sword_anims.py`, `sword_pose_tuning.json`, `make_human_sword_assets.py` (gate `.claude/hooks/anim_test_gate.py`) |
| Grapple on players + vehicle tow | `grapple_test` | `Code/Player/Tests/GrappleTest.cs` | `PlayerMovement.Grapple*.cs`, `Code/Player/Tests/GrappleTest.cs` (gate `.claude/hooks/grapple_test_gate.py`) |
| Scav dig + tunnel nav | `dig_test` (terrainTest / main) | `Code/Entity/Tests/DigTest.cs` | `EntityBrain.Dig.cs`, `DigRoutePlanner.cs`, `BuildNavMeshSync.cs`, `Code/Entity/Tests/DigTest.cs` (gate `.claude/hooks/dig_test_gate.py`) |
| Weapon alignment (drawn blade = hit path = crosshair) | `blade_test` | `Code/Player/Tests/BladeTest.cs` | `PlayerStrikeBlade.cs`, `MeleeAttackPath.cs`, `HeldModelFit.cs`, `PlayerAnimation.OwnModel*.cs`, `PlayerCombat.SwingPathWatch.cs`, `Code/Player/Tests/BladeTest.cs`, `player_strike_blade.json`, `equipment_profiles.json`, `Assets/models/player/body/**` (gate `.claude/hooks/blade_test_gate.py`) |
| Item authority | `inventory_test` | `Code/Inventory/Tests/InventoryTest.cs` | `Code/Inventory/{PlayerInventory*,PlayerHotbar*,ContainerInventory*,InventoryStackRules,InventoryCursorStack,IInventoryGridHost,HeldStackWorldDrop,DeathLootBag,*GridHost}.cs`, `Code/Inventory/Tests/**`, `PlayerEquipment.cs`, `PlayerAugments.cs`, `PlayerInventoryInteraction.cs` (gate `.claude/hooks/inventory_test_gate.py`) |

**Run suites with `python Tools/run_tests.py <suite> [<suite> …] --clear <session id>`** (Mark 2026-12-02: testing must not
be a 40 minute process): one call waits for the compile, starts play if nothing is playing (and stops it after), runs the
suites back to back, follows the editor log to each `RESULT`, prints the FAIL lines and clears the gate markers on ALL PASS.
Never start a suite and poll the console by hand. `--retry 1` re-runs a failing suite once.
**Test play uses the test character** (Mark 2026-12-16: "Tests use their own character"): run_tests.py sends
`test_character 1` first, and any manual test play on the PC (main.scene, the hub, a test scene) starts with `test_character 1`
in the console at the main menu. Every player-scoped save then goes to `players/test_<key>/`, so a test kit never lands in the
real character that every world carries; the build label shows "test character" while it is on. At the end of a manual test
round, back at the main menu, `test_character 0` turns it off so Mark's own play is his real character again.

The gate is `.claude/hooks/combat_test_gate.py`, wired in `.claude/settings.json`: an edit in scope
marks the test owed for that session (and runs the offline `combat_timings.csv` ↔ JSON mirror check);
the Stop hook blocks the end of the reply (once — a second stop goes through so a dead editor can't
trap the session; then say so in the footer) until the suite printed **ALL PASS** and the marker was
cleared (`python .claude/hooks/combat_test_gate.py clear <session id>` — the hook message carries the id).
Run it in whatever scene is playing — the suite brings a temporary `CombatAuthority` if the scene has
none and fights 300 m up — so never stop a play session someone else is using. A FAIL is either a real
regression (fix it) or a rule Mark deliberately changed (update the case, say so in the reply). Quote the
`RESULT` line in the reply. A new suite gets a row here, its own `*_test_gate.py` scope list, and a
`ConsoleHelp` row under *Tests*.

### Console commands

Every new `[ConCmd]` gets a row in `Code/Hacks/ConsoleHelp.cs` (`help [filter]`) in the same change.
Dev hacks are console toggles on the static `GameHacks` class.

### Terrain preview tuning

Cite designer knobs as **`Tab - Knob Name`** using the exact Terrain Noise Preview tab and property
titles (e.g. **Lakes - Shore Detail (0–1)**, **Water - Min Speck Diameter (m)**).

Each *Generate Preview* writes `Assets/terrain/preview/<NNN>_seed<seed>/` with `biomes.png`,
`world.png`, `generation_metrics.json`, `preview_settings.json`, `water_coverage.json`.
`Assets/terrain/preview/.latest_preview.json` points at the newest bundle. When the user says
"check the latest generate", read the pointer, then the PNG + metrics — tune from metrics, not
from re-explanation.

Targets: `lakePatchCount` ≤ 24 · `medianLakeDiameterMeters` ≥ 600 · `lakeArchipelagoScore` ≤ 1.6 ·
`mountainLandFraction` ≤ 0.38.

---

## Mark's guidelines

### Art style

- **Lighting is the Valheim recipe** (2026-10-02): the pixel look is asset-side — low-res textures
  (256×256 for routine work; terrain ground tiles 512 px over 4 m = 128 texels / m, Mark 2026-11-03), point filtering, faceted normals baked in the mesh
  or `PixelFlatShading` on `pixel_lit.shader` — then the engine's normal sun, shadows, SSAO, fog,
  bloom and tonemap. **Never** a screen-space pixelation, dither or cel / toon filter (all tried and
  rejected). Local lights (fires, torches, lanterns) are steppy (`PixelLightSteps`); the sun stays
  smooth. Detail: `Code/Environment/docs/ENVIRONMENT.md`.
- **Environment textures are never smaller than 128×128 and never one solid colour** (Mark 2026-11-23): every
  surface carries grain, and a ground piece matches the terrain's texel size (~128 texels / m; the crashed pod's 9.6 m
  crater is 1024 px). A flat tint over a surface (the old tilled-soil brown) counts as a solid colour. A palette
  texture is no exception: `plants_palette.png` is 128 px of grained swatches and each face spreads its UVs over its swatch.
- **Low-poly models:** varied face sizes, no primitive-readable silhouettes, foliage = layered alpha
  leaf cards. Elm bark that was accepted: a sparse connected crack net, varied line weight, 3–4
  low-contrast grey-brown tones — hue shifts, moss, dither and speckle read as creepy.
- **Scatter / foliage** (plants, mushrooms, ferns, weeds, rocks …) is always **one standalone object
  per model**, never a baked cluster; clusters come from several instances with varied height / tilt /
  yaw. Small plants are 2.5–5× life size so they read at distance.
- **Water:** no pattern lines, no mirrored objects — the bed shows through shallow water and is bent a little by
  the ripples, deep water goes to a deep blue (Mark 2026-11-23: "deeper and bluer the deeper we get"), the sky comes
  in by Fresnel, silhouettes mask the sky.
- **Generated models:** LODs switch at 100 / 200 / 300 m (vmdl `switch_threshold` 400 / 800 / 1200).
  Each iteration gets new versioned names (`…_v2`) and the previous version's files are deleted.
  Inspect every variant's render yourself before sending, then send one individual render per model.
  **Every model file gets its `.blend` beside it** (Mark 2026-11-27, so Rumple can edit it): Blender generators export
  through `blend_beside.export_fbx(...)`, plain-Python ones finish with `Tools/write_blends.py` (`Blender/README.md`).
- **Trees:** type 1 (elm) fells into a log that splits; type 2 (Rumple's clover tree) drops its crown
  as one body that splits on landing — never an explosion. Both on `ChopableTree`.

### Gameplay and UI

- Combat code never writes the pawn root rotation, `EyeAngles` or the camera — model facing goes
  through the Body renderer child only.
- Melee damage never comes from weapon colliders — only from the phased server attack on
  `PlayerCombat` (windup → charge → active → recovery, `AGENTS.md`). Timings live in
  `Assets/data/melee_weapon_classes.json`; every timing edit also updates `combat_timings.csv` at the
  repo root.
- Hit reaction lives on `PlayerAnimation` and ticks from both `OnUpdate` and `OnPreRender`.
- Tools and weapons lose durability only when the action actually did something.
- Traps and similar placeables are build-hammer pieces in `build_pieces.json`, never inventory items.
- World-event systems (time trials, arena, future stations) are wired entirely onto their
  interactable button / sign object.
- Player data (crews, quests, map, character state) is player-scoped and scene-independent, saved
  under `2Tgames/players/<steamid>/` in `FileSystem.Data` and written through on change.
- Host authority: `CombatAuthority` (melee), `VitalsAuthority` (pools), `BuildAuthority` (placement).
  Clients send intent; the host validates and broadcasts.
- **Menus:** clicks are screen-rect hit tests through the soft-cursor overlay (no real mouse
  events), one click never hold-to-confirm, nothing scrolled out of view is hittable, panels never
  reflow when content changes, body text ≈ 17 px, headers ≈ 20 px, icon buttons ≈ 52 px.

### Performance

The target is **5.0 ms (200 fps) on Mark's RTX 4090** in every `perf_suite` row. When Mark says
"FPS is bad", run the **fps routine** below — the same tests every time.

---

## Routines (hand-off jobs)

A routine is a job Claude runs and works inside — playing, rendering, measuring — to see how the game
has to change to meet Mark's specs (Mark 2026-10-27). Mark starts one and walks away; it is not a
pass/fail check (those are *Automated tests* above). They live in `.claude/skills/*/SKILL.md` and are
indexed, with the shared contract and a template, in `.claude/ROUTINES.md`:

- **art routine** (`/art-routine`) — redesign one model / texture / material from real-life source
  material; 256×256 textures; verified in lightingTest.
- **code qc routine** (`/code-qc-routine`) — audit a code scope for bloat and per-frame hazards.
- **bug test routine** (`/bug-test-routine`) — reproduce, instrument, fix, pass three runs in the live editor.
- **work queue** (`/work-queue`, "run the queue") — the master for AFK runs: empties `next_prompt_for_claude.txt` into
  `.claude/queue/state.json`, starts worker sessions a few at a time, starts more as they finish or the 5-hour usage
  window resets, and halts for Mark when weekly usage runs ahead of pace (`.claude/queue/queue.py`).
- **fps routine** — caps lifted (`fps_max 0`, `fps_max_inactive 0`), run `perf_suite` (six fly-camera
  rows: hover 3 m, 2 m at 55 m/s turning, 2 m at 5 m/s, 500 m up at 55 m/s, 500 m straight down, pawn
  standing), then `perf_bisect` (`Code/World/Terrain/TerrainPerfBench.Bisect.cs`) as the pawn and as
  the fly camera; the two should land at about the same frame time. `perf_scenario N` holds one row,
  `hud_profile 1` splits the pawn HUD.

---

## Paths

```
Code/
  Player/          the five umbrella owners + partials, equipment (+ .Armor), tools (ToolBuildHammer, ToolHoe + HoeMode menu,
                   ToolCultivator + seed menu, ToolPickaxe, ToolWireStripper), PlayerTerraform (pickaxe chip / hoe grade + paint intent to the host), PlayerInventoryInteraction (+ .Bed / .Vehicle / .DevSupply / .TimeTrial), PlayerFarming
  Combat/          CombatAuthority, ArrowProjectile, StuckArrow, Tests/CombatTest (combat_test),
                   MeleeArcDesign (designed attack paths per weapon class, data/melee_arc_designs.json) + WeaponDesign (the live designer object in testscene1)
  Vitals/          VitalsAuthority, regen gates, ArmorMitigation, StatusEffectCatalog
  Entity/          EntityBrain (+ .Breach / .Raid / .Dormancy / .Swim: water chase), EntityLocomotion (+ .Swim: float, dive, wade out), EntityCombat (+ .OwnBody: ferals drawn as their own body on our skeleton), EntityEnemySetup, Animals/
  Building/        catalog, snap layout / placement (BuildSnapPlacement, BuildColliderSnap, BuildModuleDimensions),
                   BuildAuthority, piece health, BuildStructuralIntegrity, ShelterProbe, BuildBed, BuildDoor, nav bake
  Inventory/       PlayerInventory (+ .HostCursor: the host's copy of a remote owner's cursor stack), PlayerHotbar, containers,
                   ItemAttachmentCatalog (+ ItemVariants: `headdress#5` ids; data/item_attachments.json: feathers dropped on the headdress),
                   resource + equipment catalogs, Tests/InventoryTest (inventory_test)
  Crafting/ Food/ Quests/ Skills/ Augments/   JSON-backed catalogs
  Crew/ Arena/ Camps/ Boss/ Raids/ Farming/ Circuits/ Map/ TimeTrial/   one system each (see AGENTS.md)
  Pois/            points of interest from data/pois.json: PoiCatalog, PoiData (structure rows, layouts, landmark rows, loot tables),
                   PoiSites (seeded sites for the abandoned structures), PoiSpawner (stamps a layout + chest loot; BuildFarProxy), PoiFarView (render-only far version out to 380 m), PoiDevCommands (poi_spawn)
  Dungeon/         BoxDungeonGenerator + DungeonLayout / Geometry / MapModel; CaveDungeonGenerator + CaveLayout / CaveGeometry
  Vehicles/        Vehicle (+ .Physics / .Seats / .Fuel / .Health / .Hover / .HoverEngine: crank-started hover (the Skiff) / .Construction: staged vehicle blueprints / .Bike: two-wheel pod scooter / .Stow: fold into an item), VehicleSeat, VehicleDevCommands
  Props/           StasisPod (arrival flight, landing sequence, lamps / screens / light, serial plates), StasisPodSpawner (first-spawn arrivals within 25 m of the spawn centre, pod_test),
                   StasisPodSerials (per-world counter from 885922), StasisPodPuff, StasisPodDevCommands (pod_spawn / pod_door / pod_test); the pawn's side is PlayerMovement.StasisPod.cs;
                   SmokeColumn (a far-visible smoke column of soft lit particle sprites: the crashed stasis pod POI, prefabs/props/crashed_pod_v1, a landmark row of data/pois.json scattered by World/Terrain/TerrainWorldManager.Pois.cs)
  Environment/     WindSystem (+ grass gust orbs), grass, ChopableTree, MineableRock, FireLightFlicker, BearTrap, traps   (docs/ENVIRONMENT.md)
  World/Environment/  WeatherSystem (data/weather.json: wind + sky per state, `weather`), EnvironmentDayNightCycle, SkyDome, AerialPerspective (distance fog pass + the camera biome's mist / shade), BiomeAtmosphere (data/biome_atmosphere.json: per-biome air, `atmosphere`), CalderaRing (the far mountain wall), SkyPresetCatalog, SunShadowDistance
  World/Terrain/   streaming, chunk mesh, biome population, sea, rivers, grass, world save IO, TerrainPerfBench
  World/TerrainPreview/  offline world generation pipeline + settings   (docs/TERRAIN_PREVIEW.md)
  World/Terrain/TerrainWorldManager.Levite.cs   levite vein sites (vein + rocks + pebbles, every land biome; prefabs/environment/shared/rocks/levite_*)
  World/Pipes/     pipe systems, the first cyber layer: PipeSystemCatalog (data/pipe_systems.json), PipeRoutePlanner (one seeded route per world cell);
                   spawned per chunk by TerrainWorldManager.Pipes.cs (pipe_info); kit in {models,materials,prefabs}/environment/cyber/pipes/
  World/Voxel/     voxel digging: field, mesher, chunk set, edit log; prototype scene + live-world columns (TerrainWorldManager.Voxel.cs);
                   Underground (data/underground.json: 100 m layers, pockets, pickaxe tiers, bedrock, loot rooms; TerrainWorldManager.Underground.cs)   (docs/VOXEL.md)
  Hub/             HubWorld (prefab root, returns), HubPortal (to hub / back / teleport pads), HubKiosk, HubBetBoard (bets +
                   arena records), StratagemMachine (+ StratagemGame) + StratagemCatalog, HubArenaScreen, HubStore (Steam-ID records)
  Controls/        the key binding layer: ControlActions (the action table), ControlBindings (2 keys per action, per player), GameInput
                   (gameplay reads actions here, never Input.Down), GameInputSystem (feeds the engine controller); page UI/Menu/ControlsMenuPage
  Audio/           AudioVolumeSettings (music / sound effects sliders), BackgroundMusic (one looping track on a scene object), BiomeMusic (data/biome_music.json: the camera biome's track, BiomeMusicSystem)
  Hacks/           GameHacks, ConsoleHelp, DevToolsSettings (host-wide dev flags), DevPlayerControls (dev tools: bring / go to / respawn players)
  Playtest/        PlaytestLog (playtest_log / playtest_mark host telemetry → data/2Tgames/playtest/*.jsonl; Tools/playtest_report.py reads it)
                   Bot/ (the playtest bot: bot_start / bot_stop / bot_report, Dev tools > Playtest bot; plays the local pawn like a person, counts what it sees, report → data/2Tgames/playtest/bot/; AGENTS "Playtest bot")
  BugReports/      BugReports (settings bug icon form → host → data/2Tgames/bugReports/*.json; editor host also copies to bugReports/ at the root with a host log tail, Editor/BugReportProjectMirror.cs)
  UI/              PlayerScreenHud, HUDs, Menu/ sections, Circuits/, Theme/ (UiTheme + UiStyle + UiThemeStyleSheet; themes in data/ui_themes.json; docs/UI_THEME.md)
  Networking/      host spawn, synced UI content, connection identity
  Vfx/             UnlitVfxGeometry (cross-line / quad helpers), HeartsVfx, LocalObjectPool (one shared pool for local, un-networked objects spawned often: rock debris, arrow trails; pool_stats)
  GameBuildLabel.cs   (reads the label from Assets/data/build_label.txt)
Editor/            Terrain Noise Preview tool, world manager widget, MeleeArcDesignProjectWriter (writes WeaponDesign edits to the JSON)
Assets/
  data/            catalog JSON (*Catalog.EnsureLoaded) — adding content is usually a JSON edit
  prefabs/         player/basicplayer · entity/scavT1 · entity/bonebackT1 · entity/feralChieftainT1 · build/* (incl. vehicle_*) · environment/* · props/stasis_pod
  models/player/   body/ (the project's OWN player model, a prototype not yet on the pawn: player_body_v3 (built from scratch on our skeleton, player_body_build.py) + player.vanmgrph + animations/player@*.fbx, and player_rig_v1.blend, the animation file Mark and Claude both edit; AGENTS "The project's own player model") · stasis_suit/ (the suit the player prefab wears as a bone-merged Body child; scavs wear models/entity/scav_loincloth/) · leather_armor/ (the leather set the own body wears: cap, chest, pants as bone-merged shells) · wingsuit/ (membrane material) · human_male_sword.vmdl (pawn body: engine human + sword clips + animgraphs/human_sword.vanmgrph),
                   animations/human@sword_*.fbx (Blender/scripts/create_sword_anims.py)
  {models,materials,prefabs}/environment/<biome>/<category>/
                   biomes cloverHills · redwoodForest · amberDunes · mountain;
                   categories trees · rocks · groundFoliage · resources (+ tests, blenderFiles for models);
                   shared materials in materials/environment/shared/, sky / sun / moon in materials/environment/sky/;
                   a Tripo FBX keeps its textures/ folder beside the model
  materials/terrain/   terrain_ground.vmat (+ _far), ground_*.png tiles
  shaders/         pixel_lit (F_WIND, F_TERRAIN_SPLAT), grass_blade, sea_waves.hlsl, riverwater, environment/sky_dome
  scenes/          main (the menu's world, saves persist) · terrainTest (scratch copy, save wiped each play) · testscene1 · lightingTest (look playground) · dungeonBoxTest · caveVertTest · voxelTest
  terrain/preview/ Generate Preview bundles + .latest_preview.json
Tools/             hub/generate_hub.py (the hub: textures, materials, barrel, prefabs/hub/hub.prefab + the ring gate build/hub_portal.prefab and its models)
                   item_icons/draw_status_icons.py (the status effect icons; item icons are renders of the item models: Blender/scripts/create_item_icons.py)
                   combat_sounds/generate_combat_sounds.py (synthesised melee hit / block / heavy block / parry WAVs + .sound events in Assets/sounds/combat/)
                   grapple_sounds/generate_grapple_sounds.py (the synthesised grapple thwip: 4 WAVs + the .sound event in Assets/sounds/grapple/)
                   make_human_sword_assets.py (regenerates the sword model + graph from the engine's citizen_human sources)
                   item_models/ (generate_item_models.py: the 51 inventory item models - resources, tools, weapons, armor, food, seeds, trophies -
                   built from faceted primitives in plain Python, OBJ + vmdl + 256 px texture per item under Assets/models/<category>/<name>/; README there;
                   skiff_models.py: the Skiff's eleven panel models (hull, two wings, Levite Drive frame + rotor, crank, brake lever + shoe, steering post,
                   tiller, trestles) in Assets/models/vehicles/skiff/ + preview/skiff_v2_*.png; the prefab is hand-edited from the numbers it prints)
Tools/tuning_editor/server.py, started by tuning_editor.bat at the root (the tuning editor: a localhost page of spreadsheet tabs over Assets/data/*.json with item icons + bestiary pictures from Assets/ui/bestiary, render_bestiary.csx; saves one value in place, logs tuning_history.jsonl, keeps combat_timings.csv mirrored; the game re-reads through Code/Hacks/TuningDataReload.cs)
Tools/task_list/server.py, started by TaskList.bat at the root (the task list: a localhost page with the Development and Art task lists in priority order and an Overall tab of stages + notes with Development / Art / Sound / Clerical subtabs; Art fills itself in from the item / build piece / entity data, the clips and every vmdl, the others are hand-kept outlines (system > part > part); state in Tools/task_list/data/*.json, committed; render_previews.py renders each model's .blend to previews/auto/; README there)
Tools/run_tests.py (runs the automated test suites in the open editor in one call: compile wait, play, RESULT lines, gate clear)
Tools/client_test/Start-McpClient.ps1 (a joined local client started with -mcp, driven with sbox-cli --connect; scripts/*.csx run_csharp bodies; AGENTS "Testing a joined client")
Tools/sound_import/slice_recordings.py (cuts Mark's recordings in Tools/sound_import/source/ into the feral alert / spot / hurt clips, the player hurt takes, the sword swing and the wood footsteps, with their .sound events; runs in Blender's Python for its MP3 decoder)
Tools/sound_import/slice_grass_steps.py (cuts Mark's ripped grass walk, source/footsteps_grass.mp3, into footsteps/grass_01..06 + footstep_grass.sound; ffmpeg or Blender's aud)
Tools/small_textures/make_clovertree_cap.py (the clover tree's cut-face colour + roughness, 128 px)
Tools/small_textures/make_smoke_puff.py (the smoke column's 128 px puff sprite, materials/environment/shared/smoke_puff.png)
Tools/small_textures/make_wingsuit_membrane.py (the wingsuit membrane's 256 px vinyl texture + vmat, models/player/wingsuit/)
Blender/scripts/   create_* / split_* generators; create_player_model.py (our own player body: skeleton with palm grip bones, 512 px texture at 256 px/m on an unwrap of upright pieces placed on whole pixels, pixel-drawn eyes, LODs that keep the face, ears and underwear edge, vmdl, the rig file) + player_body_build.py (the body itself, built from scratch for a 1.75 m man: rings of faces around the joints, a ring on every bending joint, weights written per ring, left half mirrored, the painted texture, normals half way between flat and smooth) + create_player_anims.py (blockout / cock / export / check / sheet / render of the clips in player_rig_v1.blend, the animgraph) + player_clip_tables.py (the hand-keyed clips' key tables: whole-body moves, the five weapon sets, bow) + create_player_mocap.py (movement cycles retargeted from the CMU captures in Blender/mocap/cmu/, baked at game speeds); create_stasis_pod.py (spawn pod: models, textures, vmdls, prefab, previews); create_levite.py (levite: bismuth-like ore, rocks, vein + ground patch, textures, prefabs); create_pod_scooter.py (pod scooter: parts, folded package, atlas, prefab, item icon); create_sword_anims.py (human-rig sword clips); create_mineable_rocks.py (stone drops, breakable rocks, sectioned boulders + spires: models, LODs, prefabs); import_artist_pack.py for Rumple's Tripo packs; create_twig.py (pick-up twig); split_chest_lid.py (Rumple's chest → body + closed lid); create_camp_props.py (thatch huts, fences, campfire, hive box, roasting spit + textures + prefabs; `-- spit` builds only the spit); create_crashed_pod.py (the crashed stasis pod POI: crushes create_stasis_pod.py's hull, sections, scorch, shards, prefab); create_bird_nests.py (nests + egg); create_pipe_kit.py (pipe systems kit: models, LODs, textures, vmdls, prefabs, renders); create_grapple_gear.py (forearm gauntlet, hook head, rope segment); create_stasis_suit.py (the stasis suit every player wears, players only: fabric texture in the body's UV layout with collar / wrist lines, dark panels and the wingsuit band, boots, vmdl over the engine's body meshes); create_leather_armor.py (the own player body's leather set: shells cut from the body mesh in player_rig_v1.blend, three 256 px leather textures, three vmdls); create_player_variants.py (the female body, the hair models and the ferals' bodies: `-- scav | boneback | chieftain` write models/entity/<feral>_body/) + create_feral_gear.py (what each feral wears on that body: shells cut from it plus hair, skirt strips, bone spikes, ribs, mask, crest; models/entity/<feral>_gear/; drawn by Code/Entity/EntityCombat.OwnBody.cs); create_scav_loincloth.py (the loin cloth on the scavs' engine human, shown while a scav is limp or far: hide hip wrap, front + back flaps with a straw fringe, cord belt, skinned to the engine human rig re-exported from Blender, bone-merged on scavT1's Body); create_build_icons.py (build menu icons: renders each piece's prefab to Assets/ui/build/<id>.png); create_item_icons.py (item icons: plain Python starts Blender and renders every item_world_models.json model to the item's icon path in Assets/ui/items/, 256 px; the task list shows the same file); create_build_props.py (bed, bear traps with hinged jaws, circuit lever + light: models, props textures, prefab children); create_elm_tree_test.py (the Clover Hills TEST elms v77 in trees/elmTest/: a wrapper over create_elm_tree.py that never touches the v76 set); create_elm_far_views.py (the elm far cards: three views of each elm's LOD3 baked to tiles) + create_far_card_atlas.py (plain Python: those tiles and the redwood into the far card atlas)
                   (Blender X → engine Y, weapons origin at the butt, build pieces bbox-centred + SizesMeters row)
                   Blender 5.1: "C:/Program Files/Blender Foundation/Blender 5.1/blender.exe" -b --python <script>
combat_timings.csv · VERIFY.md · IDEAS.md · KNOWLEDGE.md · AGENTS.md · .claude/ROUTINES.md · .claude/skills/
.claude/settings.json + .claude/hooks/   automated-test gates (combat_test_gate.py, anim_test_gate.py, inventory_test_gate.py)
next_prompt_for_claude.txt + .claude/queue/   the AFK work queue: Mark's inbox, queue.py (tasks, usage pacing, wait), state.json (not committed)
```

---

## Removed from this file (2026-10-27 slim-down)

- **Layout mechanics for wind, grass, tree wind, chopping stages, sky / day-night, lighting shader
  knobs, terrain sea / load screen / fly camera / ground splat** → moved word for word to
  `Code/Environment/docs/ENVIRONMENT.md`.
- **Layout mechanics for dungeon, cave, vehicles, hover platform, map, circuits, camps, bosses, raids,
  farming, armor, doors, beds** → dropped here; `AGENTS.md` already has a section for each.
- **Voxel prototype detail** → already in `Code/World/Voxel/docs/VOXEL.md`.
- **Dated design quotes** inside the layout (e.g. "Mark 2026-10-13: …") → kept only where they are
  still a rule, now under *Mark's guidelines*.
- **Long fps routine paragraph** → shortened; the measured history stays in `AGENTS.md`.
- **The Cursor setup intro and the csproj `<Version>` note** → Cursor rules deleted, project is Claude-only.
- **`[extras]` as the tag for build label bump commits** → label bumps are no longer committed alone.
- **"Working notes" section** → its rules moved under *Mark's guidelines* and *Paths*.
