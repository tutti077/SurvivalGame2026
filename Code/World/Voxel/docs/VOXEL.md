# Voxel terrain (2026-10-26 → 2026-10-29)

Mark: "I want this game to be a digging game for sure" — **true voxels**: caves, tunnels, overhangs, digging straight
down (not Valheim-style height deltas). Later: **simulated water** that flows into dug holes. The field, mesher and
brushes started standalone in `Assets/scenes/voxelTest.scene`; since 2026-10-29 the live heightfield world digs too
(**voxel columns**, below): terrainTest swaps each 64 m chunk the player touches for voxel ground.

## What is here

| File | Role |
|------|------|
| `VoxelField.cs` | One dense grid of "solidness" samples (float, metres: > 0 ground, < 0 air, capped ±4 m), any cell count per axis (mesh chunks of 32³, the last one partial). Seeded from a height function; the puck brushes dig / fill, `ApplyPlane` lays a rake plane; reports the dirty chunks. `VoxelRake.Plan` (static) is the rake's planner over any surface function. |
| `VoxelMesher.cs` | Naive **surface nets** per chunk (no marching-cubes tables): one vertex per cell that straddles the surface at the mean of its edge crossings, one quad per crossing grid edge. Normals from the field gradient; splat colour / extras from an optional `VoxelSurfaceStyle`; an optional `Clip` square (see columns). Runs on a worker thread, returns arrays. |
| `VoxelChunkSet.cs` | The chunk objects over one field: a child object per mesh chunk (`ModelRenderer` + static `ModelCollider`, both from one `ModelBuilder` with a collision + trace mesh), a dirty queue, 6 builds in flight, 3 models made per frame. Shared by the prototype and the world's columns; the owner calls `Tick()`. |
| `VoxelEditLog.cs` | `VoxelEdit` (one stroke: centre, radius, mode, and for a rake stroke the plane it laid), the `voxel_edits.json` reader / writer, `IVoxelBrushTarget` (what the digger and the console brush: the prototype or the world) and `VoxelBrushTargets.Find`. |
| `VoxelTerrain.cs` | The standalone prototype component (voxelTest): seeds one square field on a worker thread, owns a `VoxelChunkSet`, host-authoritative brushes (`RequestBrush` → `[Rpc.Host]` check → `[Rpc.Broadcast]` apply), the edit log for World Name. |
| `VoxelCommands.cs` | The `voxel_*` console commands, on whichever target the active scene has. |
| `VoxelDigger.cs` | Fly-camera input: Attack1 digs, Attack2 fills, Reload (R) rakes where the scene camera looks, within Reach; F swaps the rake flat / slope; a ring shows the circle the rake will level. On the VoxelWorld object in voxelTest and the TerrainWorld object in terrainTest. Stands down while a playable pawn is up (`TerrainTestPlayerSpawn.PlayableActive`): then the pawn's tools dig (*Tools*, below). |
| `VoxelBrushRings.cs` | The debug-overlay circles: the rake's ring on the plane it will lay (blue flat / orange slope / red nothing to level) and a disc outline lying on a surface (the pickaxe's chip, the hoe's paint). Digger and tools share it. |
| `../../Player/PlayerTerraform.cs`, `ToolPickaxe.cs`, `ToolHoe.cs`, `../../UI/Build/HoeMenuHud.cs` | The pawn side: tools aim and preview on the client, `PlayerTerraform` carries the stroke to the host (reach + tool check, one durability tick when the ground changed) and into the scene's `IVoxelBrushTarget`. |
| `../Terrain/TerrainWorldManager.Voxel.cs` | The live world's side: voxel columns per touched chunk, the swap, the world-wide rake plan, RPCs, the edit log and restore on chunk load. |

## Tools (2026-11-02)

Mark: "I want the pickaxe tool to work like the tool we used in the voxeltest scene, where it removes just a little bit at a
time in a circle projected onto the surface of where youre looking. not a sphere! Thats how pickaxes work. Hoes should open
up a menu like the build menu and one of them is for creating grass for that biome, bare ground for that biome, tilled
soil, or the grading tool which flattens the surface which we worked on previously."

- **Pickaxe** (`ToolPickaxe`, equipment action `Mine`; `equipment_profiles.json` rows for `pickaxe_scrap / reforged / iron /
  steel / titanium`, all on `prefabs/tools/pickaxe_tool.prefab`). Aim at the ground within **Reach (m)** 4: a yellow ring
  shows the circle the pick will take, drawn ON the surface (flat on a floor, upright on a cliff). Attack1 chips it:
  `VoxelBrushMode.Chip` = the dig puck with its axis along the hit normal (`VoxelField.ApplyChip`: the offset is expressed
  in the frame (tangent, bitangent, normal) and fed to the same `PuckDistance`), **Chip Radius (m)** 0.6 wide and **Chip
  Depth (m)** 0.3 deep under the surface, reaching max( 2 depth, r ) out on the air side so ground rising above the disc
  inside the circle is cut too (no lip - the same lesson as the dig puck). Holding the button swings again every **Swing
  Interval (s)** 0.5. Only the world's ground takes a chip (`ToolPickaxe.IsGround`: tags `terrain` / `voxel`), never a
  build piece or a rock prop. The edit row carries the normal (`Nx Ny Nz`) and depth (`D`) so the replay and every peer cut
  the same disc; the host clamps the radius to Max Brush Radius and the depth to (0.05 m .. r).
- **Hoe menu** (`HoeMenuHud`, Attack2, the build menu's overlay and tile styling; `hoe_menu` / `hoe_mode <till|grass|bare|grade>`
  from the console): four `HoeMode`s, click to pick and close, right-click / Escape / a click beside the panel closes.
  - **Grass** / **Bare ground**: a green / brown ring of **Paint Radius (m)** 1.5 on the ground; Attack1 (hold to keep
    painting, every **Paint Interval (s)** 0.25) paints the circle. **F** swaps the patch for an axis-aligned **square** of
    side 2 r whose centre snaps to the 0.5 m voxel grid, so its edges land exactly on sample columns (Mark 2026-11-02:
    "should be like a circle for the most part but i want players to be able to make a perfect square patch"); the menu has
    the same toggle as a checkbox, and the edit row carries it (`Sq`). `VoxelField.ApplyPaint` keeps two **coverage** floats
    per xy column (`_bare`, `_grass`, beside `_groundZ`): a circle's rim gets fractional coverage over one cell (an
    anti-aliased edge), a square's edge is hard; bare raises bare and lowers grass, grass the opposite, so the strokes undo
    each other. The mesher samples both bilinearly at the vertex (`PaintAt`) and blends over the seed style and the depth
    rule, so the outline reads round instead of the 0.5 m stair-steps the first per-column byte gave (Mark: "adds dirt to
    the ground in squares"): **Grass** fades sand, dirt and rock out (a pit floor can be grassed); **Bare** fades the dirt
    tile in (the one dug walls show, *Dirt* below; sand under Amber Dunes). "For that biome" is the seeded biome mix at that
    spot; one dirt tile serves every biome but the dunes.
    Grass clutter: `SampleGrassGround` now stands clumps on a swapped column's voxel surface (`VoxelField.TrySurface`, the
    field gradient for the normal) and returns none where the paint is Bare; the chunk's splat grid (Clover ground only,
    `IsGrassAllowedAt`) still decides where clutter grows at all, so Grass in a redwood chunk is texture only. A paint stroke makes a column like a dig does
    (the seed is the chunk's own mesh, so the swap is invisible) and invalidates only the grass tiles under the stroke
    (`NotifyGrassAreaChanged`): an invalidated clutter tile drops its clumps at once and the engine refills 8 tiles a
    frame, so the old whole-chunk invalidate (~36 tiles) blinked the chunk's grass for several frames (Mark 2026-11-03);
    a stroke's 1–4 tiles refill in the frame after, before the batches rebuild.
    **Only the clumps inside the stroke change (Mark 2026-11-30: "it only removes the grass that is inside the circle?
    right now its like changing what grass is there.. same thing with tilled soil")**: `GrassScatterer` took its jitter,
    yaw, model and scale from one running random sequence per tile, so a probe the stroke filtered out shifted every clump
    after it in the tile. Each clump is now a hash of (world seed, world cell, channel) (`GrassScatterer.CellRandom`, the
    cells on a world grid of the tile spacing), so a regenerated tile is identical outside the stroke.
  - **Dug ground has no grass until it regrows** (Mark 2026-11-30: "when we dig into the ground with the pickaxe i dont
    want to see grass underneath it. grass should only be on ground that was generated through the procedural
    generation, placed by the player, or it grew on dirt after 3 days of game time"). `VoxelField` keeps, per sample
    column, the game hour (`EnvironmentDayNightCycle.TryGetGameHours`) of the last stroke that moved the column's top
    surface by more than 0.1 m (`_exposedAtHour`, NaN = generated): `VoxelReplay.Apply` wraps every non-paint stroke in
    `BeginSurfaceTracking` / `EndSurfaceTracking`, the field notes a column's top before its first write and compares after.
    A tunnel under the top leaves the column alone; a moved column also loses its hoe grass paint. The host stamps the
    hour on the edit (`VoxelEdit.H`, logged and broadcast; rows from before 2026-11-30 count as hour 0). For
    **Vegetation - Grass — Regrow On Dug Ground (game days)** (3) the column is *fresh*: the mesher paints it soil all over
    and `SampleGrassGround` plants no clumps. Then it is *regrown*: upward faces go back to the biome's ground and clumps
    stand on it where `VoxelMesher.RockAt` < 0.5 (dirt, not rock — the 2 m dirt layer to come counts through that);
    walls keep the depth rule. Hoe grass paint always grows clumps; bare / tilled / cobble paint never does and never
    regrows. `TerrainWorldManager.TickGrassRegrowth` moves each column's clock once a second (`VoxelField.AdvanceClock`:
    one compare unless a regrowth is due or the regrow time was retuned), remeshes the chunks over columns that turned and
    regenerates the grass tiles there. Checked in terrainTest 2026-11-30 (regrow set to 0.25 days, `cycle_night`).
  - **Tilled soil** (Mark 2026-11-02: "Tilled ground should work the same as the bare ground just be dark brown, also
    have no grass there"): on the world's voxel ground a third paint, `PaintTilled` / `VoxelPaint.Tilled` (`_tilled`
    coverage), the same circle / square stroke as bare; the mesher writes it to TexCoord1.x (the splat's darkening channel,
    which `pixel_lit` now lerps toward **SplatTilledColor** earth brown where the ground is sand under it, and toward the
    far canopy colour elsewhere as before), no grass clutter on it, and seeds sow
    on it: `FarmingRules.IsTilledGroundAt` asks `IVoxelBrushTarget.TilledAt` (0.5 coverage or more), `CanSowAt` accepts it
    with no `TilledSoil` tile, the plant spawns at the aim point. On a `dirt`-tagged plane (testscene1) the hoe still lays
    the old 1 m `TilledSoil` tile. Uproot on plants is unchanged.
  - **Grade**: the rake from the digger, on the pawn: **Grade Radius (m)** 2.5, the ring on the planned plane, Attack1 lays
    it (`Flatten` / `Slope`), **F** (`Flashlight`) swaps flat / slope.
  - **Raise ground** (Mark 2026-11-02: "a way to build upward a little bit ... make it cost some dirt ... only like a thin
    layer of it gets increased per action"): `VoxelBrushMode.Raise`, `VoxelField.ApplyRaise`: every column inside the paint
    circle / square comes up by **Raise Layer (m)** 0.25 (the edit row's `D`), following the ground it sits on; a circle's
    rim fades the layer out over half a metre, a square is a hard step. Fill only (never cuts), through the same
    `LayColumn` the rake uses (the two samples bracketing the new surface take its exact signed height, air below fills
    down to existing ground). One layer per press. Costs **Raise Dirt Cost** 1 `resource_dirt` (a new resource) and the
    pickaxe's chip hands back what it hit, per stroke that changed the ground: **Chip Stone Yield** 1 `resource_stone` where the
    surface is rock (`IVoxelBrushTarget.RockAt` >= 0.5, read just under the hit before the chip - the same `VoxelMesher.RockShare`
    rule that paints the rock tile: mountain weight, 4-8 m under the original surface, cobblestone paint; Mark 2026-11-02: "when i
    destroy rock i should get stone"), else **Chip Dirt Yield** 1 dirt - both on `PlayerTerraform`.
    **Free while everything else is** (Mark 2026-11-02): `PlayerTerraform.MaterialsAreFree` = the prefab flag **Free
    Materials** (on, like the hammer's Free Build Enabled) OR the owner's `allCrafting` hack (the console command that
    already makes crafting and augments free, read through `PlayerCrafting.AllCraftingHack` so the host honours it).
  - **Cobblestone** (Mark 2026-11-02: "add a cobblestone setting in the hoe? should require 1 rock per action"):
    `PaintCobble` / `VoxelPaint.Cobble` (`_cobble` coverage), the same circle / square footprint, one press per patch; the
    mesher drives the mountain weight to 1 (the rock tile) and sand to 0 under it, no grass clutter. Costs **Cobble Stone
    Cost** 1 `resource_stone`, waived while materials are free.
  - **Stamina** (Mark 2026-11-02: "the hoe and the pickaxe take stamina when used"): tuning on `PlayerVitals` (the vitals
    owner) - **Pickaxe Swing Stamina Cost** 4, **Hoe Paint Stamina Cost** 1 (per grass / bare / tilled stroke; a held
    paint repeats 4 a second), **Hoe Grade Stamina Cost** 3, **Hoe Raise Stamina Cost** 3; the old tile till and the uproot
    take the paint cost. The tool checks `PlayerTerraform.CanAffordStroke` for the preview (the ring turns red when too
    tired or short of dirt) and the host spends only when the ground actually changed.
  - **F to punch**: F always throws the punch (at thin air too since 2026-11-05) - never while the hoe is out
    (its F is the mode swap).
- **Host path**: `PlayerTerraform` on `basicplayer.prefab` (the farming pattern: owner intent -> `[Rpc.Host]` -> caller is
  the owner -> target ready, tool not broken, point within reach + 1.5 m slack -> `IVoxelBrushTarget.RequestChip` /
  `RequestBrush`, which now return whether the stroke landed -> `ToolDurability.HostAddWearToActiveTool` only then).
  Both targets build the stroke as a `VoxelEdit` (`VoxelEdit.FromWire`), validate once in `HostBrush` / `HostVoxelBrush`,
  broadcast the row's fields (`mode, plane, normal, depth`) and apply through the one `VoxelReplay.Apply`.

Units: the field is in **metres** (the design language); positions become engine units (× 40) only when the mesh
and the chunk objects are made — one conversion, at the read site.

## Decisions

- **Cell 0.5 m, chunk 32³ cells = 16 m.** 0.5 m keeps a 1.5 m brush round and a 1-wide tunnel walkable; 1 m cells read
  as lumpy for hand digging. A 128 m × 128 m × 64 m prototype field is 257 × 257 × 129 samples = 8.5 M floats (34 MB),
  65 chunks per layer — fine for a test; the real world will stream chunks and keep only edited ones in memory.
- **One global array, not per-chunk arrays.** A brush writes each sample once; every chunk reads its borders from the
  same array, so chunk borders can never disagree (no cracks). Each chunk also meshes the ring of cells one past its
  own on the low sides, so border quads find their four vertices locally (border vertices are duplicated, never shared).
- **Surface nets over marching cubes**: no 256-entry tables to get wrong, smooth results, watertight, and the vertex
  placement handles sharp dig edges well enough. Dual contouring (sharper features) can replace it later behind the
  same `MeshData` output.
- **Edit log over chunk snapshots** for persistence: exact, tiny, order-preserving. A rake row carries the plane it
  laid (`HasPlane`, `PlaneZ`, `PlaneGx/Gy`), so a replay lands the same ground whatever the surroundings look like by
  then (planning again on load would read neighbours that are not voxel yet, or were edited later). When edits get
  numerous (thousands), switch to saving the samples of edited chunks (sparse: chunk coord → float[33³], compressed) and
  keep the log only as the network replay for late joiners.
- **Puck brush, a true signed distance** (Mark 2026-10-29: "there's still tears in our terrain. When we remove or add it
  should do it in a circle but not a perfect sphere"): the dig / fill shape is a rounded puck — a circle of the brush
  radius on the ground with a flat floor h = radius × **Brush Flatness** (0.55) under the centre, edges rounded by a
  cell — and the brush writes its own signed distance (`VoxelField.PuckDistance`, metres): dig = `min( f, d )`, fill =
  `max( f, −d )`, so the field stays distance-like on both sides of the cut and the surface nets find every crossing on
  a clean curve. The puck is lopsided on purpose: a dig's top reaches 2 h up, so where the ground surface rises above
  the brush centre the well still cuts straight up through it. **That lip was the tearing**: every earlier shape
  (sphere, ellipsoid, block style) stopped under a higher surface and left a thin overhanging skin round the rim that
  read as black cracks from above, and block style's hard jump beside continuous ground added paper-thin shards on top.
  A fill is the mirror (flat top at h, reaching 2 h down) so a mound sits into the ground instead of hanging its edge
  over it. Block style, and the sphere before it (Mark 2026-10-27: "too spherical"; "a flattened sphere, not a perfect
  sphere"), are gone. After **every** stroke (dig, fill, rake)
  `VoxelField.RemoveFloating` flood-fills the ground in the brush box grown by 16 cells (8 m — at 8 cells a ledge cut
  loose by a second stroke beside the first still reached the box and survived, Mark 2026-10-28) and turns any piece
  that never reaches the box boundary into air, six-connected so corner-touching ground counts as hanging — a pure
  function of the field, so the replayed edit log and every peer agree.
- **The rake: flatten and slope** (Mark 2026-10-29: "it should work EXACTLY like enshrouded … either smooth it out
  horizontally or swap modes and smooth it slanted like, at a max of the max walkable slope, so I think that's 45
  degrees … displays a circle on the terrain where it will be adjusted and then when you click it just fills the hole
  into the same height as the surrounding terrain or flattens out a lump to the surrounding terrain"). Reload / R
  (`VoxelBrushMode.Flatten` / `Slope`, `voxel_flatten` / `voxel_slope`), F swaps the mode. `VoxelField.TryPlanFlatten`
  reads the surface height on a ring just outside the brush (two radii × 24 directions, `SurfaceZ` = the highest
  air-over-ground crossing of the column within 2 r + 2 m of the aim): **flat** lays a horizontal plane at their
  median (a hole or lump inside the circle never pulls it); **slope** fits a least-squares plane through them with the
  grade capped at `MaxSlopeGrade` (1 = 45°), so a hole on a hillside fills to the hillside. Fewer than six ring
  surfaces (hanging over a cliff) = no stroke, red ring. `VoxelField.Flatten` then writes the plane's signed height
  inside the circle: above it ground is cut (up to 2 r + 1 m — a taller lump keeps its top), below it air is filled
  **down to the first sample that was already ground**, so a hole fills to its own floor and a cave under the plane
  keeps its roof instead of getting a slab bridged over it; full inside the radius, fading over 0.5 m. The digger draws
  the ring on the planned plane every frame (blue flat, orange slope) so it shows exactly what the click does. The
  previous R brushes — a blur, Valheim-style levelling to the aimed height ("just seems to smooth it horizontally"), and
  a grid tighten — are gone. The edit log carries the mode (`Mode`; older rows fall back to `Dig`; old `2` rows replay as
  Flatten). The two samples bracketing the plane take its exact signed height (min / max alone against the old values
  left the floor a shallow dish, 5 cm high at 1 m from the centre — probed in terrainTest 2026-10-29).
- **Material**: `materials/terrain/terrain_ground.vmat` (pixel_lit `F_TERRAIN_SPLAT`). The mesher fills the splat inputs
  by depth under the ORIGINAL surface (bilinear between sample columns, `VoxelField.GroundZAt`): the **dirt** tile on a
  dug wall from 0.1 m down (full by 0.5 m), on a fresh dig and under the hoe's bare / tilled paint; the style's beach / bed
  sand in TexCoord0.x; rock in Color.a where the underground puts it (the prototype: past ~4–8 m).
- **Dirt** (Mark 2026-11-30: "can you add a dirt material? It should be the brownish layer just under the surface of
  clover hills, redwood forest, azure coast, ivory alps ... That layer can be dug up with just pickaxes, same as rock, the
  layer directly beneath it"; depth "2 m"). `materials/terrain/ground_dirt.png` (512 px over 4 m like the other ground
  tiles, `Blender/scripts/create_ground_textures.py dirt`: lumpy brown earth, crumbs, grit, sunk stones, root hairs) is
  pixel_lit's **TextureSplatDirt**, sampled only where a vertex carries dirt. The vertex has no free channel, so voxel
  ground writes its dirt share into TexCoord1.y — the tier slot, which is 0 on near ground and read only when > 1.5 (the
  horizon burial) — as a **negative** (`-dirt`; the shader takes `saturate( -w )`). The layer goes on after sand and
  before the darkening, its edge broken by the same noise as sand, and the tilled brown keeps the dirt tile's grain
  where dirt is under it. The 2 m band and what lies under it are the underground's (*The underground*, topsoil).
  Steep dug walls get the tiles face-on and their shadows read at the right spot since the splat went triplanar
  (pixel_lit, 2026-10-29 — the picket-fence stripes on pit walls were the top-projected texel walk of the per-texel
  lighting flying along the wall, one stripe per texel column).
- **Relief: modelled bumps on dug ground** (Mark 2026-11-30: "can you make the other terrain types under clover hills have
  more texture? they seem like a png wrapped onto a flat object but i want it to have like bumps or whatever through
  modeling. look at flint in enshrouded!"). `VoxelMesher.ReliefOffset` pushes every dug-ground vertex in / out along the
  field normal by value noise (lumps of **lumpMeters** 1.1 with a 0.6 m grain, sharpened toward plateaus) plus a small
  slide along the surface that breaks the 0.5 m grid's rows; how far by what the face is (`underground.json` `relief`:
  **rockMeters** 0.2, **dirtMeters** 0.14, **sandMeters** 0.03; ore counts as rock; clamped to 0.24). "Dug" = deeper than
  0.1 m under the original surface (full from 0.5 m), a fresh dig, or a generated cliff's body; undug ground, cobblestone
  and tilled beds never move, so a column swap stays invisible and a farm plot flat. Faces that look up only dip, so a
  room's chest or the pawn never stands over a hollow. `FacetReliefQuads` then facets every quad with a pushed corner -
  about half split round a pushed centre vertex into four triangles, the rest on a random diagonal (a centre on every
  quad quilted steep walls into a grid of pyramids) - with per-triangle vertices whose normals lean to the triangle's
  plane by the facet weight (rock 1, dirt 0.85), the Valheim recipe's faceted normals in the mesh. The clip edge never
  moves (both columns land the same edge; the skirt is built before faceting), and every push is a pure function of the
  world point, so border vertices duplicated across chunks move alike. Collision is the same mesh, so a chip lands on
  the bump it hits. Per-facet normals flip the triplanar mix per facet: kept on dug faces (reads as chips), never on
  undug terrain. Redwood ledge cliffs carved below their seed get rock relief too.
- **Stone** (same request): dug rock - a rock layer or a stone pocket, never a cliff body or the mountain surface - shows
  `materials/terrain/ground_stone.png` (`create_ground_textures.py stone`: knapped dark-grey chips with conchoidal ripples,
  lit rims, cracks, chalky patches), pixel_lit's **TextureSplatStone**, instead of the mountain scree tile that read as
  snow on a pit floor. It rides the dirt channel past the dirt's range: the mesher writes -TexCoord1.y = **2** on a stone
  vertex, the shader takes dirt = `saturate( -w )`, stone = `saturate( -w - 1 )`, so a triangle from a dirt vertex to a
  stone one blends dirt into stone; stone goes on over the dirt with its edge broken by noise and skips the warm macro
  drift. `RockAt` and the pickaxe's stone yield are unchanged.
- **Seed**: `ProceduralHills` (a fixed formula) by default; `WorldRecipe` samples the real world's pipeline
  (`TerrainHeightQuery`) for World Name, so the dug ground matches terrainTest at the same x,y. The recipe path resolves
  the full settings (lake fields etc.) the first time, which can take seconds.

## Console

`voxel_dig [r] [x y z]`, `voxel_fill [r] [x y z]`, `voxel_flatten [r] [x y z]`, `voxel_slope [r] [x y z]` (the rake; metres; without x y z: where the camera looks), `voxel_chip [r] [depth]` (the pickaxe's disc where the camera looks), `voxel_paint <grass|bare> [r] [x y z]` (the hoe's paint), `voxel_brush <r>`,
`voxel_info` (the prototype's field, or the world's columns: chunks, vertices, queue, last worker build ms), `voxel_reset`
(the prototype reseeds; the world drops every column and puts the heightfield chunks back), `voxel_probe <x> <y> [axis]`
(trace straight down either side of a line and log the hit object, z and normal — for checking a seam). They work in
voxelTest and terrainTest alike (`VoxelBrushTargets.Find`). In both scenes **L** spawns the playable pawn
(TerrainTestPlayerSpawn); with a pawn up the digger stands down and the pawn's pickaxe / hoe do the digging (*Tools*).

## In the live world: voxel columns (2026-10-29, Mark: "implement the voxel terrain in our terrain test")

`TerrainWorldManager.Voxel.cs`. The heightfield sampler stays the authority for undug ground; a 64 m chunk the player
digs, fills or rakes gets a **voxel column**:

- **Seed = the chunk's own mesh.** The field (0.5 m cells, 128 + 2 × 2 margin cells a side, from Depth Below Ground
  (24 m) under the chunk's lowest meshed point to Head Room (8 m) above its highest) is seeded by bilinear sampling of
  the loaded chunk's `HeightsZ` grid — the mesh the player sees, smoothing and LOD included — and the margin from the
  neighbours' grids (the sampler where none is loaded yet). The splat weights / extras come from the same vertices
  (`BuildResult.Colors` / `Splat`, kept on `LoadedChunk`), baked per sample column on the main thread so the worker-side
  mesher reads only those arrays (~6 ms). The field itself — seed, wild-wheat tilled beds, every logged stroke replayed —
  is built off the main thread when a chunk with strokes loads (`TryRestoreVoxelColumn` → `BuildVoxelField` on a worker,
  landed by `LandPendingVoxelColumns`): a column with 222 strokes took 2.1 s on the main thread at load (2026-11-03). A
  stroke on a chunk with no column builds it inline (one stroke: ~60 ms) and drops a restore still on its worker.
- **The swap.** The column's chunks are a `VoxelChunkSet` under a `VoxelColumn (x,y)` root (tags `voxel` + `terrain`).
  Once its first meshes have all landed (`Settled`) the heightfield chunk's renderer and collider switch off
  (`LoadedChunk.Voxel.Swapped`; `UpdateChunkColliders` / `ApplyChunkRemesh` keep them off, tree colliders keep following
  Collision Range through `LoadedChunk.VegetationNear`) and the grass tiles under the strokes applied before the swap
  (`VoxelColumn.GrassAreas`) regenerate on the voxel surface (`SampleGrassGround` reads the field once swapped). Trees, props, saplings and scavs stay where they were — a tree
  over a pit floats until scatter reads the voxel surface (step 3 below). Nav catches up 10 s after the digging in an area
  stops (`BuildNavMeshSync.NotifyGroundEdited`, console `nav_dig_delay`); until then entities stand on the dug floor
  (`TrySampleVoxelWalkGroundMeters`) and scavs walk / dig their tunnels off nav (`EntityBrain.Dig.cs`, AGENTS).
- **Seams.** The field carries a two-cell margin past the square, so a brush at a chunk border writes the same samples
  into both columns, and `VoxelMesher.Clip` moves every vertex of a cell outside the square onto the square's edge —
  along one axis by interpolating toward the inside neighbour, at a corner to the corner itself — so both columns land
  identical edge vertices (probed 2026-10-29: 2 mm across the border, the pit floor flat through it). Against an
  undug neighbour the column's edge sits on the heightfield's border line (bilinear = linear along the edge) and the
  neighbour's 1.5 m skirt hides any hairline.
- **Strokes.** `RequestBrush` (digger, console) → the host clamps the radius (Max Brush Radius 4 m), needs a loaded
  chunk under the centre, and for a rake stroke plans the plane ONCE over the whole world surface
  (`WorldSurfaceZMeters`: a column's `SurfaceZ` where one stands, else the chunk mesh) so a stroke across a border lays
  one plane; then `[Rpc.Broadcast]` → every peer applies the stroke to every loaded chunk its reach (radius + 4 m clamp
  band) overlaps, creating columns as needed. Dig / fill replay the puck per column (same signed distance → same
  samples), rake strokes lay the logged plane.
- **Persistence.** `WorldSaves/<WorldName>/voxel_edits.json` (`VoxelEditLog`). A chunk load (`FinishChunkLoad`) that
  finds logged strokes on it makes its column at once and replays them; a column dies with its chunk (`DestroyChunk`,
  `UnloadAll`). Clients do not read the log — a late joiner only gets strokes made after it joined (same gap as the
  prototype; the host should replay its log to joiners).
- **Shading.** Voxel ground uses the same vertex contract as the heightfield (`Color` = land shares + mountain,
  `TexCoord0` = sand / wet), so it is painted by `terrain_ground.vmat` unchanged; dug walls add sand and rock by depth
  under the seed surface. A faint brightness step along a chunk border where two columns meet is the terrain's own
  crease (the heightfield smooths interiors only, so slopes change at chunk edges; the voxel seed reproduces it and the
  faceted shading shows it) — the probes found no step in the geometry.

Properties on `TerrainWorldManager` (group **Voxel**): Voxel Digging, Depth Below Ground (m), Head Room (m), Max
Brush Radius (m), Brush Flatness, Save Edits, Log Edits. `voxel_info` lists the columns; `voxel_reset` drops them and
clears the log.

## Generated columns: Redwood cliffs (2026-11-16)

Not every column is dug: a chunk holding a Redwood ledge cliff within 128 m of the camera gets one too, with the cliff carved into the field between the seed and the stroke replay (`TerrainLedgeCliffs.Sculpt` through `VoxelField.RewriteColumns`, which also sets a per-column **rock floor**: below it a cut shows no soil and `RockAt` says stone). Such a column goes again out of range unless strokes touch it. Two changes every column gets from this: the seed's grid sampling runs on the worker (`ChunkGrid` snapshots, `FillSeedSamples`; main thread 6–17 ms → ~3 ms per column), and the mesher hangs a 1.5 m skirt from the clip edge (`AddClipSkirt`) so a column beside a heightfield chunk shows no hairline. Detail: `Code/World/TerrainPreview/docs/TERRAIN_PREVIEW.md`, *Redwood ledge cliffs as voxel ground*.

## The underground (2026-11-18)

Mark: "When players dig underground I want them to be able to find a variety of things. Some rock scattered around, very
rarely occurring we can have some scrap. We can then have the rock type change to something that requires a different level
pickaxe ... each layer can be 100 meters and the final layer is to the bottom of the world which can just be unbreakable ...
Every layer should have varying kinds of loot rooms that can spawn, just a box of empty space with a chest in the middle."

Data: `Assets/data/underground.json`. Rules: `Underground.cs` (pure functions of world seed + position + depth under the
ORIGINAL surface, so nothing about the ground itself is saved). World side: `TerrainWorldManager.Underground.cs`.

- **Topsoil** (2026-11-30, `topsoil` in the JSON): the first **2 m** under the original surface are dirt for any pickaxe
  (`UndergroundLook.Dirt`, the dirt tile; one chip = **Chip Dirt Yield** dirt), in every biome - the Ivory Alps' mountain
  weight is a surface look only (Mark: "Ivory alps should have like a foot of snow but for now just treat it like the
  other biomes"), so `RockAt` ignores it in the band and the pickaxe gets dirt there, not stone. Under **Amber Dunes**,
  the one land biome Mark did not name, the band is sand (`Underground.InBiome` / `DuneShare` on the vertex's splat
  weights: the sand tile, one chip = `dunesResourceId` sand). Raised ground above the original surface is topsoil too.
  Grass regrowth on dug ground (`RockAt` < 0.5) therefore happens in the band and never on the rock below it.
- **Layers** (100 m each, top down): `upper` - any pickaxe, **rock** under the topsoil (Mark: "same as rock, the layer
  directly beneath it"; it was soil with 16 % stone pockets before 2026-11-30) with rare scrap (0.8 %, from 6 m
  down); `deep` - `pickaxe_reforged` or better (tier 2), stone all through with scrap (5 %) and sand (12 %) pockets. Under the
  last layer (200 m) is **bedrock**: `VoxelField.BedrockDepthMeters` makes every cut (dig, chip, rake) leave those samples
  alone, so it is unbreakable for the console brushes too. Adding a layer = one more object in the JSON; tiers come from
  `pickaxeTiers` (scrap 1, reforged 2, iron 3, steel 4, titanium 5).
- **Pockets** are two octaves of 3-D value noise thresholded to the share of the layer they should fill. `Underground.Sample`
  returns the layer, the tier it needs, the pocket's resource and its look. The mesher paints the look on dug faces with the
  splat channels: stone = the rock tile, sand = the sand tile, scrap = the sand tile darkened to rust-brown through the
  tilled channel. **This replaces the old "rock from 4-8 m down" depth rule in the live world** (the prototype scene keeps
  it): rock is where the layers and pockets are - under the 2 m topsoil, the upper layer is rock. A `"soil"` base layer
  would be dirt all through.
- **Pickaxe** (`PlayerTerraform.CanChipGround`, asked by the tool for its ring and again by the host): bedrock or a layer
  above the held pickaxe's tier = red ring, no swing. The yield is the pocket's resource (**Chip Pocket Yield** 1), else
  stone in rock / dirt in soil as before.
- **Depth on demand.** A column still starts **Depth Below Ground (m)** 24 deep. A stroke that comes within 24 m of its floor
  first grows the field two mesh chunks (32 m) down: `VoxelField.Deepened` copies the samples into a taller field,
  `VoxelChunkSet.AdoptDeepened` shifts the chunk indices and adds the new rows - nothing above is meshed again. Growth stops
  8 m under the bedrock line of the column's lowest ground. A column restored from the edit log is built that deep at once
  (`UndergroundOriginZ`: the same rule on the lowest logged stroke, so the same sample lattice). A column dug to the bottom
  is ~133 x 133 x 500 samples = 35 MB; plan item 6 (sparse storage) matters more now.
- **Loot rooms.** `Underground.TryRoom`: each 64 m chunk has, per layer, a `roomChance` (0.35 / 0.5) of one room: `cache`
  4 x 4 x 3 m, `hall` 8 x 5 x 3.5 m or `vault` 5 x 5 x 6 m, at least 8 m inside the chunk (it never crosses into a
  neighbour's column) and 12 m inside its layer, walls on the half-metre lattice. It is carved (`VoxelField.CarveBox`, a box
  signed distance written with min, like a dig) as soon as the column's field reaches 2 m under its floor - always before a
  digger gets there. The host puts the build system's `chest` piece on the floor and fills it from the layer's `loot` list
  (the first stack is always the first entry: gold coins). A chest spawns once per session and is part of the world save
  (`WorldLootSave`, key `room:<room key>`): it comes back with what was left in it, and one broken up never comes back.
- Console: `underground_info [reload]` - the layers, the rooms of the chunk under the camera, how deep its column reaches.
- **Pipe systems** (2026-11-19, `AGENTS.md` *Pipe systems*): the buried ends of a pipe - the crushed end ~2-6 m down, the cement cube
  20 m down - are static props inside the ground, not part of the field. Nothing carves round them; a chip stops on them because
  the pickaxe only takes `terrain` / `voxel`.
- **Dark underground** (2026-12-02, Mark: "it should be dark underground because the ground is covering the sun ... if the
  player digs a deep vertical hole it shouldnt be pitch black at the bottom (unless really really deep)"). The sun was
  already shadowed by the dug walls; the sky's ambient fill was not. `VoxelSkyLight` (one per field, `VoxelField.SkyLight`)
  walks the sky's light through the **dug air** - air under the column's generated surface (`VoxelField.GeneratedTopZ`: the
  seed after the cliff rewrite, so a generated ledge is open air) - from every dug air sample next to open air: sideways
  costs `skyLight.sidewaysCost` (6) m per m, up / down costs 0-1 m per m by how many of 8 directions hit ground within 3 m
  (`EnclosureMeters`: a 2 m shaft pays the full metre, a wide pit or a graded cut nearly nothing). The share of the sky left
  is `1 / (1 + cost / halfLightMeters)` faded to 0 by `darkMeters` (`underground.json` `skyLight`: 5 m / 100 m): a 2 m shaft
  is ~50 % at 5 m, ~14 % at 30 m, black past ~100 m; a tunnel 10 m in from a shaft's foot is near black. Computed lazily per
  `VoxelField.GeometryVersion` on the first mesh build that asks (worker thread, under a lock; Dial's algorithm on integer
  costs), never per frame. The mesher writes `1 - share` per vertex (`MeshData.SkyDark`, from the cheapest air corner round
  the vertex - a pure function of position, so chunk borders match) into a **TEXCOORD4** stream (`VoxelChunkSet.SkyVertex` =
  the engine `Vertex` + one float4); `pixel_lit` scales the sun / moon AND the indirect diffuse + specular by `1 - vSkyDark`.
  The sun has to be in it: the sun's cascades do NOT shadow the foot of a deep shaft or a tunnel (the walls above drop out of
  the cascade - checked at noon, a 30 m shaft's floor stood in full sun while its upper walls were shadowed), and the sky fill
  is only ~1/14 of the sun, so an ambient-only fix changed nothing visible. An open pit keeps a share near 1 and its own
  shadows decide. Meshes without the stream (heightfield chunks, every model) read 0 = the full sky. Torches and other local
  lights are untouched. The light walk scans only sample columns that can hold dug air (`VoxelField.MayHaveDugAir`: a write
  touched it, or the cliff rewrite left air under its top): 1-9 ms per stroke on the worker where a full scan took 35-60 ms.
  A recompute
  that changes light outside the stroke's own chunks (a tunnel's mouth opened) lists those chunks (`TakeRelitChunks`) and
  `VoxelChunkSet.QueueRelit` meshes them again once. **Not covered:** the pawn, props and items standing in a tunnel still get
  the full sky fill (they are not voxel meshes).
- **Not there yet:** caves and ravines (Mark: "idk what layers yet"), a distinct rock tile per layer (one stone tile serves
  every layer since 2026-11-30, *Stone*). Rooms are not found by anything but digging into them.

## What is left of the plan

The live world is a pure (x, y) sampler (`TerrainPreviewPipeline.Sample`) feeding `TerrainMeshBuilder` and thirteen
other readers; the voxel layer coexists with it as above. Done: streaming columns (1) and collision / traces (2, nav
rebaked 10 s after digging stops). Next, in order:

3. **Height readers → 3-D queries**: scatter / vegetation placement, grass clutter, saplings, camps, the minimap
   altimeter, `TerrainHeightQuery`. Each needs "top solid z at x,y" (`VoxelField.SurfaceZ`) or "is this point solid"
   (`VoxelField.IsSolidAt`) where a column stands. Rivers and the sea keep their carve in the sampler; digging below sea
   level near a coast should *flood* — the water system's job (next item).
4. **Water that flows into holes** (Mark's choice): a cell automaton on the same grid (water volume per air cell,
   pressure / flow to lower neighbours, source cells at sea level and river beds, evaporation off). The field's API
   already answers air / solid per cell; water becomes a second sparse grid over the same chunks, rendered as a
   separate surface mesh per chunk.
5. **Caves authored by the generator**: carve tunnels / caverns into the seed density (`SeedFromHeights` + 3-D noise
   and the CaveLayout tubes from `Code/Dungeon`) so caves exist without digging, and the far tier draws the surface only.
6. **Memory**: a column is 133 × 133 × ~75 samples (5 MB); hundreds of dug chunks want sparse storage (edited 16 m
   chunks only) and the edit log swapped for chunk snapshots.

## Open questions for Mark

- Cell size: 0.5 m (default) or 0.25 m near the player for finer sculpting (4× the memory)?
- Max dig depth per world: answered 2026-11-18 - layers of 100 m, bedrock under the last one (*The underground*).
- Tool: the pickaxe chips (2026-11-02, durability through `PlayerTerraform`). Still open: a shovel (the big dig / fill puck as an item?), and whether tiers change radius / depth / swing rate.
- Bare ground per biome: one dirt tile today (sand under the dunes); does each biome want its own bare tile? The dunes'
  sand band shows the pale beach sand tile, not the orange dune tile.
- The Ivory Alps' "foot of snow" over the dirt (Mark 2026-11-30, for later).
