# Asset QA pipeline

Inspects an asset, measures it against its category's acceptance criteria (`ASSET_SPEC.md`, `profiles.json`), and writes
a report with pictures. Keeps revision history so a fix can always be compared with, or rolled back to, the look Mark approved.

## Two ways to run it

**With Blender (everything):** drag a `.blend`, `.fbx` or `.obj` onto `asset_qa.bat`. The report opens when it finishes.
Covers rigs, animation clips, stress poses, heatmaps and the review pictures. Options go after the file name:
`--profile weapon`, `--no-render`, `--no-stress`, `--fix`, `--scale 0.025` (file is in engine units).

**Without Blender (OBJ models, numbers only):**

```
python Tools/asset_qa/qa.py check Assets/models/weapons/bone_sword/bone_sword.obj
python Tools/asset_qa/qa.py batch                      # every OBJ, then reports/index.html
python Tools/asset_qa/qa.py snapshot <model> -m "before thinning the blade"
python Tools/asset_qa/qa.py approve  <model> -m "Mark: this is the one"
python Tools/asset_qa/qa.py compare  <model>           # did the look change since approval?
python Tools/asset_qa/qa.py restore  <model> --rev r002
python Tools/asset_qa/qa.py history  <model>
python Tools/asset_qa/tests/test_core.py               # self-test on shapes with known answers
```

## What comes out

`reports/<asset>/report.html` (and `.json`):

- **Mark's call** - findings whose fix would change the look.
- **Measured by code** - FAIL / WARN / INFO, each with the number, the limit, whether it is exact or an estimate, and the fix.
- **Needs eyes** - the category's visual checklist.
- **Pictures** (Blender run): turntable as the engine draws it (back faces culled), silhouette, form (matcap), wireframe,
  UV checker, one sheet per heatmap, icon sizes 256 / 128 / 64 / 32, size on screen at 2 / 5 / 15 / 40 m, noon / dusk / night,
  worst stress poses.
- `<name>_qa.blend` - the model with every heatmap stored as a colour attribute named `QA_...`. Open it, switch the
  viewport to Attribute colour, and pick one.
- `<name>_fixed.blend` (with `--fix`) - a copy with the look-safe fixes applied. The asset itself is never overwritten.

`revisions/<asset>/` - every snapshot, and which one is approved.

## What is checked

| Area | Checks |
|---|---|
| Geometry | n-gons, coincident and loose vertices, zero-area and sliver triangles, open edges, edges shared by 3+ faces, winding conflicts, inside-out parts, stray parts, buried faces, self-intersection, flat interior vertices |
| House rules | no visible triangles, twisted panels, whole-pixel panels (via `quadkit`), lone corners |
| UV / texture | texel density and its spread, stretch, overlap, range, seams, texture use, bleed risk, size, power of two, material count |
| Rig | unweighted vertices, influences per vertex, normalisation, bone count, idle bones |
| Deformation | surface collapse, stretch, volume loss and new clipping per pose (range-of-motion sweep of every bone + sampled clip frames) |
| Animation | frame-to-frame jitter, loop pose gap, loop speed hitch, foot sliding |
| Game readiness | triangle budget, size, origin / frame, `.vmdl` scale, collision, missing files, LOD levels, attachments |
| LODs | reduction per level, outline match, brightness shift between levels |
| Blender scene | unapplied or negative scale, extra UV maps, missing images, bone names, orphan vertex groups |
| Revisions | outline, size, shading and texture against the approved revision |

## Layout

```
profiles.json        acceptance criteria per category, path -> category map, per-asset exceptions
ASSET_SPEC.md        the living specification
qa.py                command line (no Blender)
asset_qa.bat         one-click Blender run
ttqa/                the checks: plain numpy, no Blender imports, shared by both paths
blender/             reading files, posing, heatmaps, rendering, safe fixes
tests/               self-test
reports/  revisions/ output
```

## Adding a check

1. Write it in `ttqa/checks_*.py`: record numbers with `c.m(...)`, problems with `c.add(...)`, and a per-vertex 0..1
   score in `c.vertex_scores[...]` if it should become a heatmap.
2. Put its limit in `profiles.json`.
3. Add a shape with a known answer to `tests/test_core.py`.
4. Add a line to the lessons log in `ASSET_SPEC.md`.

## Status

- `ttqa/`, `qa.py`: tested (self-test passes; run over all 289 OBJ models, findings spot-checked by hand).
- `blender/`, `asset_qa.bat`: run on Blender 5.1.1 against the player body (`test_player.bat`, 2026-12-07): the report,
  every picture sheet and the `_qa.blend` are produced. A file whose LODs are `<name>_lodN` objects is checked on its
  top level and the others are compared against it. Not yet run: `.blend` and `.obj` input, `--fix`, a file with
  animation clips in it (the player's clips are separate FBX files and are not read), held items (`up_x`).
  The LOD outline match is empty in the Blender run (Blender's Python has no PIL). The log is `reports/last_run.log`.
