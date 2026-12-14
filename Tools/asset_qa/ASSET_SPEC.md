# Two Track Games asset specification

Living document. It says what a finished asset is, per category, and how we get there. The numbers live in
`Tools/asset_qa/profiles.json` (the tools read them from there); this page explains them. When a number changes, change
it in `profiles.json` and note why in the lessons log at the bottom.

Version 0.1, 2026-12-07. Every budget in section 5 is a draft until real assets have been through it with Mark.

## 1. Who decides what

| | Mark (director) | Claude (modeller) |
|---|---|---|
| Decides | Look, shape, colour, style, gameplay needs, final approval | Topology, UVs, texturing method, rig, weights, animation mechanics, optimisation, export |
| Supplies | A brief per asset: what it is, references, must-haves, never-dos | The model, its QA report, review pictures, a recommendation |
| Does not need to | Read triangle counts or open Blender | Guess at taste: ask, or show options |

**The look rule.** A technical fix must not change an approved look. Every finding in a report carries a look risk:

- **none / low** - Claude fixes it and says so.
- **high** - Claude stops and asks. The report lists these under "Mark's call".

After Mark approves a revision, every later change is compared against it (outline, size, shading, texture). If the
comparison says the look changed, it goes back to Mark even if the change was meant to be invisible.

## 2. Art direction (what "ours" means)

- Stylised low-poly, flat shading where it suits the material; made-by-a-person feel, never machine-even.
- Point-filtered textures. Texel density **256 px/m** for players, weapons, tools, wearables, entities and items;
  **128 px/m** for environment and building pieces. A model's median must be within **10%** of its target (Mark
  2026-12-07, to be tightened later); a texture size alone only moves the density in doublings, so the UV islands
  are scaled to the target and repacked inside the image with a 4 px gap (the player body, 512 px).
- Limited, cohesive palette. Wood is Clover Hills American elm everywhere it shows (`claude/model-design-rules.md`).
- Scrap metal is flat rust, not flaky. Bindings are one tight piece of leather, no straggling ends.
- Parts are blended into one form; nothing looks dropped on. Rounded things have enough faces not to read as boxy.
- No high-contrast detail repeating at perfectly even spacing.
- Lighting and mood reference: Valheim. Distinct look per biome and per equipment tier.
- No generative-AI art in the game. Models come from conventional procedural and hand tools.

## 3. House modelling rules

Full text: `Tools/item_models/MODEL_RULES.md`. Checked by `quadkit` and reported under "house rules".

1. Every face is a flat four-sided panel. No visible triangles.
2. One rectangle of texture per panel.
3. Panels start and end on whole pixels at the asset's texel density.
4. No standalone triangular faces; flat ends are closed with a grid of four-sided faces, not one big polygon.
5. Where a shape is meant to be rounded, no lone vertex sticks out: the furthest any part reaches is a face (limit 34 degrees, the approved stone). The point is to avoid a spiky, uneven look like the first stone and flint; it does not apply to hard-edged shapes such as boxes and planks (Mark, 2026-12-07).
6. No pointed tips on weapons except spears and daggers (there is no stabbing).

Rules 1-4 are for built models. Sculpted characters (humanoids, creatures) are exempt (Mark 2026-12-07): their pixel look
comes from the texture at the house texel density, not from flat four-sided panels.

## 4. Technical baseline (all categories)

| | Rule |
|---|---|
| Units | Authored in metres, Z up. The `.vmdl` imports at 40 units per metre. |
| Files | `<name>.obj` or `.fbx`, `.vmdl`, `.vmat`, `.png`, and `<name>.blend` beside it. |
| Geometry | Closed parts, outward faces, no zero-area faces, no edges shared by three faces. Double-sided cards are allowed for thin sheets. |
| Frame | Items: centred, standing on z = 0. Held items: handle along +X, butt at the origin. Build pieces: bounding box centred on the origin. |
| Materials | One material and one texture unless the category says otherwise. |
| Collision | One hull from the render mesh unless the category says otherwise. |
| Skinning | At most 4 bones per vertex, weights add to 1, no unweighted vertices. |

## 5. Categories (draft budgets)

| Category | Triangles | Longest side | px/m | Materials | LODs | Rigged | Notes |
|---|---|---|---|---|---|---|---|
| Inventory resource / dropped item | 40 - 800 | 0.04 - 0.9 m | 256 | 1 | no | no | One fixed model per item |
| Fish | up to 1,200 | 0.1 - 1.0 m | 256 | 1 | no | no | |
| Held weapon / tool | 300 - 3,000 | 0.2 - 2.2 m | 256 | 1 | above 2,500 tris | no | Judged upright, in hand, in a swing |
| Wearable (display model) | up to 2,500 | 0.1 - 1.2 m | 256 | 1 | no | no | |
| Trophy | up to 2,500 | 0.15 - 1.5 m | 256 | 1 | no | no | |
| Build piece / station | up to 3,000 | 0.2 - 8 m | 128 | 2 | above 2,500 tris | no | Tiling textures allowed; rule 5 off |
| Environment prop | up to 2,500 | 0.1 - 30 m | 128 | 2 | above 1,200 tris | no | |
| Tree | up to 8,000 | 2 - 60 m | 128 | 3 | always, 3+ levels | no | Open cards allowed; LOD lighting must match |
| Grass / bush / plant | up to 600 | 0.05 - 4 m | 128 | 2 | above 300 tris | no | No collision |
| Humanoid | 2,500 - 12,000 | 1.5 - 2.3 m | 256 | 3 | above 6,000 tris | yes, up to 80 bones | Full stress set + every clip |
| Creature | 400 - 8,000 | 0.1 - 12 m | 256 | 2 | above 4,000 tris | yes, up to 60 bones | Full stress set + every clip |
| Vehicle | up to 15,000 | 1 - 12 m | 256 | 4 | above 6,000 tris | no | |

A single asset can have an agreed exception (`asset_overrides` in `profiles.json`), always with the reason written down.

## 6. How an asset gets made

Models are revised one at a time, with Mark. A new or changed rule is never applied across existing models in bulk; the batch report only shows where each model stands.

1. **Brief** - Mark describes it; Claude restates it as a short list of must-haves and never-dos.
2. **Build** - Claude builds or edits. Before touching an existing asset: `qa.py snapshot`.
3. **QA** - `asset_qa.bat` (Blender) or `qa.py check` (plain OBJ). Report + review pictures.
4. **Self-review** - Claude looks at the pictures against the "needs eyes" list and fixes what is objectively wrong.
5. **Director review** - Mark looks at the pictures (and the live 3D view) and gives notes. Loop to 2.
6. **Approve** - `qa.py approve`. That revision is now the look of record.
7. **Harden** - remaining technical fixes, each followed by `qa.py compare`. Look changed -> back to Mark.
8. **In engine** - compile in s&box, look at it under game lighting and in the player's hand. Blender is not the game's shader.

## 7. Reading a report

| Label | Meaning |
|---|---|
| FAIL | Breaks a rule in this spec. Not approvable as is. |
| WARN | Probably a problem; fix it or accept it knowingly. |
| INFO | Measured, no action. |
| LOOK | Code cannot judge this. Someone has to look at the pictures. |
| exact / estimate | Whether the number is computed exactly from the data or is a heuristic that can be wrong. |

**Code can judge:** counts, closed / open, facing, buried and intersecting faces, texel density, stretch, overlap,
texture bleed, weights, how much a surface collapses or stretches in a pose, loop gaps, jitter, foot speed, size,
origin, budgets, `.vmdl` contents, whether two revisions have the same outline.

**Code cannot judge:** whether it looks good, reads as the right thing, matches its siblings, feels hand-made, has
the right weight in a swing. Heatmaps and renders exist to make those quick to judge, not to replace the judgement.

## 8. Where the existing assets stand (2026-12-07)

First run over the 289 OBJ models in `Assets/models` (the FBX models - player, creatures, environment, vehicles - need
the Blender run, which has not been done yet):

- 286 of 289 fail the no-visible-triangles rule. Expected: the shipped generator predates the rule.
- 67 are off the texel-density target: 41 trophies, 8 build stations (as low as 25 px/m against 128), 7 wearables.
- 12 have faces wound against their neighbours (10 are the sword / greatsword / spear family).
- 4 have a part that is inside out (eel, raspberry seed, both dunewyrm trophies).
- 31 have edges shared by three or more faces.
- 126 have more than 5% of their triangles buried inside other parts.
- 6 break their frame rule (barrel, portal gate, lantern, bola, both fists).
- 2 hub pieces have no collision.

Full list: `Tools/asset_qa/reports/index.html`.

## 9. Open questions for Mark

1. The category budgets in section 5 are Claude's drafts. Any that feel wrong?
2. Trophies and stations are far below their texel density. Raise them to the target (bigger textures, pixels get smaller) or set a lower target for those categories?
3. Wearable display models have open sleeves and necks. Cap them, or accept as is?

## 10. Lessons log

Each time a new kind of problem turns up: what happened, and which check now catches it.

| Date | Problem | Now caught by |
|---|---|---|
| 2026-12-06 | Triangles visible in shading and texture | `rule.triangles`, `rule.twisted`, `rule.pixels` |
| 2026-12-06 | Lone corners sticking out (first flint) | `rule.peaks` |
| 2026-12 | LODs lit differently from the full model | `lod.lighting` (shading signature compared across levels) |
| 2026-12-07 | Feathers and cloth flagged as broken geometry | Double-sided cards recognised and exempted |
| 2026-12-07 | Headdress feathers flagged for not standing on the ground | Per-asset exceptions with a written reason |
| 2026-12-07 | Player FBX holds four LOD objects; measured together they read as 322 shared edges, 313 winding conflicts, 97% UV overlap | Blender run splits `<name>_lodN` objects: top level checked, the rest compared (`lods`) |
| 2026-12-07 | Player body at 1,249 px/m (2048 px image), five times the target | `uv.density`; fixed in `create_player_model.py` (first by scaling and repacking his islands; replaced 2026-12-08 by `mirror_body` + `lay_uvs`: a mirrored body on a new unwrap of upright pieces placed on whole pixels in a 512 px image, paint carried across) |
| 2026-12-07 | `.vmdl` scale failed on an FBX that is 100 u/m x a 0.4 ScaleAndMirror | `sbox.scale` judges the resulting units per metre |
| 2026-12-08 | Patching a sculpted body (reshape, thumb web, smoothing) fixed one fault and bent the next; joints did not sit on the bones | The player body is built from scratch around the skeleton (`player_body_build.py`): rings on the joints, weights per ring; `geo.*` and `skin.*` checks run on it as before |
