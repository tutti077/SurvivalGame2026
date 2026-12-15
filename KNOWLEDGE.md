# Knowledge base

What we figured out the hard way, so nobody has to check it again (Mark 2026-11-24: "when we finally figure something
out we can record it for the future instead of you having to check on it").

**How to use it**

- **Before starting work**, search this file for the tag of the area you are about to touch (`[model]`, `[networking]` …)
  and read those entries.
- **When something is finally figured out** — a cause found, an approach that worked, an approach that failed — add one
  bullet under its tag: `- [tag] - what we did and what it showed. (date)`. Say what was measured or seen, and where the
  code or script lives. One or two sentences; the detail stays in `AGENTS.md` and the subsystem docs.
- An entry that turns out wrong is corrected or removed, not left beside a newer one that contradicts it.
- Tags are free-form but reuse one that exists before inventing another.

---

## [save]

- [save] - World save load order: `TerrainWorldManager.BeginWorldLoad` (in the manager's OnStart) can run before or after the day cycle's OnStart and the weather / wind OnEnabled, so a saved sky value must be pushed to a component that already runs and pulled by one that starts later, and taken once (`WorldClockSave`). A save from OnDestroy can find those components already gone, so it falls back to the last saved values. Untested in the editor yet. (2026-12-14)
- [save] - Bases restore once at the end of the world load, but only the chunks around the stream point have colliders then, so a saved base far away would probe no ground and collapse in the structural solve. The save keeps each piece's grounded state and seeds `BuildStructuralIntegrity`'s cache before the solve. Circuit wires store target GameObject ids, which change on respawn, so the save keeps each node's old id and remaps. Untested in the editor yet. (2026-12-14)
- [save] - The s&box whitelist blocks `Array.Clone` and does not promise `System.IO.Compression`, so the packed save
  (`SaveArchive.cs`) uses its own LZ4 block codec and CRC-32 and copies arrays by hand. That file has no engine code and was
  tested in a plain .NET 8 project: round trips at every size, all truncations and 4999 of 5000 bit flips refused (the one
  accepted flip decoded to identical bytes), 20000 garbage inputs never threw, 2.3 MB of save-like JSON packed 3.4x in
  10 ms. Not yet checked against the reference lz4 library or inside s&box. (2026-12-14)
- [save] - Generated camps, POI structures and underground chests are re-stamped from the seed every session, so their
  saved state (`WorldLootSave`) is keyed by generation (site / cell / room + layout row) and handed to the piece right after
  the generator places it; the generator must skip its own loot roll when the save had contents (an empty list means
  looted). A generated piece that went invalid is counted as gone, which is only right because camp and POI pieces stay for
  the whole session and are destroyed only by `UnloadAll` (no save runs between that and the next load's `Forget`). If those
  pieces ever unload with their chunk, the save has to tell an unload from a break. Untested in the editor yet. (2026-12-14)
- [save] - Saved creatures go back through `EntityChunkMemory` instead of being cloned at load: the memory already waits
  for a viewer in range and a live chunk collider, and marking their population slots `Remembered` is what stops the
  chunk's population and camps from spawning a second one. Raiders and bosses never enter the memory, so they are cloned
  live at the end of the load; one far from the stream point relies on going dormant (locomotion off) before it can fall
  through a chunk that has no collider yet. Untested in the editor yet. (2026-12-14)
- [save] - Save files (`WorldSaveSlots.cs`) are snapshots, not a second save system: the world folder stays the live save,
  every autosave / manual save also packs world.sav's sections plus the live files the game appends outside it (voxel log,
  players' position files) into `saves/<name>.sav`. Loading one copies it back over the live files in
  `TerrainWorldManager.OnAwake` of the new scene, never on the menu click: the world being left still writes its last save
  (GameSceneLoader's autosave, then OnDestroy's world.sav and WorldPlayerSpawn's position files) and would overwrite a
  restore made earlier. The file is read into memory when it is picked, because that leaving autosave can prune it. Relies on
  the old scene's OnDestroy running before the new scene's OnAwake; untested in the editor yet. (2026-12-14)
- [save] - The player's character (`PlayerCharacterState`, `WorldPlayerSpawn.Character.cs`): four traps found reading the code.
  (1) The player prefab's NetworkOrphaned is Destroy, so a joiner's pawn is gone by the time the host notices the leave;
  the host captures every pawn in memory each 5 s position tick and writes that on a leave. (2) A pawn's parts register
  and fill their own defaults on start, and an early save would write that empty pawn over the real file: nothing is
  written for a player until the saved character was put on (0.5 s after spawn). (3) The owner's `RpcRegisterPlayerDefaults`
  sent its base caps and a late arrival clamped a restored, fed pool to them; it now registers with the host's caps
  (`HostRecalculatePoolMaxes`). (4) Food and status expiries are on the host's `Time.NowDouble`, which a client's clock does
  not match, so a client's own copy leaves them out. Untested in the editor yet. (2026-12-14)

## [model]

- [model] - moss on a lofted log (`Blender/scripts/create_fallen_logs.py`): picking up-facing quads gives straight blocky stripes along the trunk; triangulate the bark first and pick per triangle with 3D noise on the threshold, then extrude the picked region 3-5 cm as one cushion (delete the originals the extrude leaves behind) - the edge zig-zags along the diagonals and reads as a layer, not paint. (2026-12-02)
- [model] - A skin-tight garment needs no new mesh: a vmdl can read the ENGINE's own body FBX files
  (`models/citizen_human/bodies/male/citizen_human_body_male.fbx` + LOD files, objects `human_male_chest` / `_legs` /
  `_underwear` / `_feet`) with a material remap, and bone-merge onto the body with the body's own Chest / Legs / Feet
  groups off (the empty choice carries no mask bit: 21761 -> 4097). The stasis suit is built this way
  (`Blender/scripts/create_stasis_suit.py`). (2026-12-01)
- [model] - A loose (not skin-tight) garment can be SKINNED to the engine human rig from Blender: import the engine body FBX with `automatic_bone_orientation=False`, parent the new mesh to that armature, export armature + mesh with `add_leaf_bones=False`, axes `-Z` / `Y`, `apply_unit_scale`, `FBX_SCALE_NONE`, and give the vmdl the body's `ScaleAndMirror` 0.3937. The compiled model keeps only the weighted bones but their frames equal `human_male_sword.vmdl`'s to 1e-4 (checked with `Model.GetBoneTransform`), so it bone-merges onto the body. The scav loin cloth is built this way (`Blender/scripts/create_scav_loincloth.py`). (2026-12-02)
- [model] - A `SkinnedModelRenderer` with `BodyGroups` 0 draws NOTHING when its model has no body groups (all meshes count as group choice 0, bit off); a groupless model wants the all-ones default `18446744073709551615` (what a fresh renderer and nearly every prefab carry). The scav garment was invisible on the prefab until this was fixed. (2026-12-02)
- [model] - A `RenderMeshFile` with `parent_bone` set is read IN THAT BONE'S FRAME, not in model space: boots written
  round the feet in model space landed rotated beside them. Write the mesh in the bone's bind frame
  (`Model.GetBoneTransform` gives it; Blender's FBX importer re-orients bones, so its bone matrices are not the engine's).
  Engine model space = (-y, x, z) of Blender's, 39.37 in / m. (2026-12-01)
- [model] - Painting on a body in its own UV layout: rasterise the mesh's triangles into the texture with their 3D
  positions and decide each texel in 3D (distance to an open edge loop, angle round a bone). A 256 px grid gives
  stair-stepped lines at 2 texels / cm; keep the fabric on the 256 grid and write the file 4x larger so only the edges
  use the fine grid. (2026-12-01)
- [model] - `ClothingContainer.Apply` adds NOTHING to `models/player/human_male_sword.vmdl` on engine 26.11.24a (it still
  resets the body groups); on `models/citizen_human/citizen_human_male.vmdl` the same call adds the pieces and the
  underwear. Measured in play 2026-12-01 with the polo shirt and with the referee outfit: worn armor is not drawn on
  the pawn. Cause not found. (2026-12-01)
- [model] - A `.blend` per model is written with `bpy.data.libraries.write` (a temp scene + collection holding just the
  exported objects) so the generator's session is untouched; that partial write keeps a collection exporter's settings
  but drops its `filepath`, and an exporter with an empty path writes `//<collection name>.<ext>`, so the collection is
  named exactly after the model file. `Blender/scripts/blend_beside.py` (2026-11-27)
- [model] - Importing a generated FBX back into Blender loses frames and bones unless `anim_offset=0` (the importer's
  default shifts clips +1 frame per round trip) and `ignore_leaf_bones=False` (the generators export
  `add_leaf_bones=False`, so the tips are real bones: the badger lost 4 of 16, the human 16 of 94). With both, all 519
  backfilled models re-export to the same counts, bounds and clip length. `Blender/scripts/backfill_blend_beside.py` (2026-11-27)

- [model] - Far tree cards baked from the tree's own LOD3 mesh beat hand-drawn cards for the LOD pop: each variant gets
  two side views and a top view (colour, cut-out, tangent-space normals) on crossed quads, so the card has that tree's
  silhouette at the same spot and size. Elm: `Blender/scripts/create_elm_far_views.py`; conifers:
  `create_conifer_far_views.py`; both feed `create_far_card_atlas.py`. (2026-11-24)
- [model] - A baked card still needs a colour key per sun hour: a flat card averages its normals at a distance and a
  crown of leaf cards does not, so they split sun and sky differently. The baked elm needs 0.58-1.28x; the hand-drawn
  one needed 1.1-2.07x. Measure with `far_tree_match cards apply elm|conifer`, keys in `Assets/data/far_card_light.json`. (2026-11-24)
- [model] - Bake a far card from the mesh the player saw a moment before (the LOD3 ring), not from LOD0: the hand-over
  is card vs LOD3, so that is the shape to match. (2026-11-24)
- [model] - A bake needs no renderer: read the fbx in Blender, rasterise the triangles in numpy with the real textures.
  The result is the textures' own texels, unlit. Blender X is engine Y: engine = (-y, x, z). (2026-11-24)
- [model] - Any change to a leaf or card material (specular, reflection, roughness, normal-up) makes the far card colour
  keys stale; re-measure them afterwards. (2026-11-24)
- [model] - The human model's `BodyGroups` mask has one bit per body-group choice (16 mesh groups: `Head_@0..7`, then
  Chest / Legs / Hands / Feet `_@0/_@1`), so a raw mask can switch on two heads at once: the scav and player prefabs had
  head_01 (dark) + head_07 (light) and drew both - the light-and-dark shards over head, neck and shoulder. The model default
  is 21761 (head_01). Each engine head pairs with one body material (head 02/03/05/07 light, 01/04/06 dark; the vmdl's
  `body_0N` material groups, `skin_light` = head_03). (2026-11-24)
- [model] - `ClothingContainer.Apply` (the Dresser) resets a human body to `Parts.DefaultMask` + material group `default`
  on every dress, so a prefab's skin is lost; and the underwear it adds carries its own legs in the default dark body
  material, re-skinned only through the `skin` material attribute (`SetMaterialOverride( m, "skin" )`). The player's
  authored skin is put back after each dress by `PlayerAnimation.ApplyBodySkin` (`PlayerAnimation.WornClothing.cs`). (2026-11-24)
- [model] - A build piece's hitbox is not the prefab's `BoxCollider`: `BuildPiece` re-sizes it at start to an origin-centred
  box of the `BuildModuleDimensions.SizesMeters` row. The chest row was still the old box1pack chest's (0.83 x 0.71 x 0.93 m),
  and Rumple's split chest kept the OPEN model's origin, so the shut chest's top sat at the origin and the box stuck 0.44 m
  above the lid. Fix: `split_chest_lid.py` bbox-centres the shut chest and prints the size row and the root shift; the
  testscene1 FishChest had also been "fixed" with a +6 u `Visual` override that sank its lid into the body (the squashed
  one). After any re-centre, move placed instances' roots by the printed shift (rotated by their yaw). A centred piece
  sits on flat ground at root z = half height + `SurfaceContactBias` (chest: 9.82 + 0.25). Measured in the editor
  2026-11-26: collider vs renderer bounds within 0.003 u on all five chests. (2026-11-25)
- [model] - A build piece with NO `SizesMeters` row (and not a `build_wood_` piece) is placed with the FLOOR size: the
  beehive box (feet origin) got an invisible 2 x 2 x 0.25 m plate around its feet and nothing above. Fix: `create_camp_props.py -- hive`
  bbox-centres it and prints its row (0.489 x 0.733 x 0.929 m). The wild hives (`create_beehive.py`) had no `PhysicsShapeList`, so
  `ResourceItemDefinition`'s auto ModelCollider was empty: they now carry a hull plus an authored ModelCollider, and a depleted
  node turns its static solids off with the renderer. A hotloaded `SizesMeters` edit stayed OLD until editor restart; since
  2026-11-30 the table is `[Sandbox.SkipHotload]` and the hub_portal row read True on the next hotload. (2026-11-30)
- [model] - Build menu icons are renders of the pieces' own prefabs, made offline: `Blender/scripts/create_build_icons.py`
  walks each prefab's ModelRenderers, reads vmdl remaps / import filter / first LOD and the vmat `TextureColor`, places
  the parts in engine space (engine = (-y, x, z) of the reimported FBX / OBJ) and writes `Assets/ui/build/<id>.png`
  (256 px, transparent). A kit piece's root renderer is untinted in game (`BuildPieceVisual.Ensure` replaces it), so the
  script drops the prefab's 0.62 grey tint there. The 45 deg roofs read edge-on from the default front-right view;
  the script switches to a back-quarter view only when it shows 25 % more lit-side area. (2026-11-30)
- [model] - In Blender, `mesh.materials.clear()` resets every face's material index to 0: re-slotting a reimported mesh
  that way drew every multi-material model in its first material (the first build icons had plank roofs and plank
  mattresses). Replace the slots in place (`mesh.materials[i] = m`). (2026-11-30)
- [model] - `BuildBed` lays the sleeper on the TOP of the piece's collider, and `BuildPiece` sizes that collider from
  `BuildModuleDimensions.SizesMeters`, so a bed model's mattress top must sit at +half height (the bed row is 0.4 m tall
  for that; the headboard rises above the box). (2026-11-30)
- [model] - Arrows in flight are only ~4 px wide at range, so the types are told apart by fletching colour and shape first and the head second (`Tools/item_models/itemgen/items_arrows.py`: one shaft, vanes from `polygon_fill` outlines - shield / swept / straight / rag). `AttachArrowVisual` scales any arrow model to the 0.95 m shaft, so a longer head shortens the shaft on screen. (2026-11-30)

- [model] - An OBJ written by the itemgen exporter comes into the engine with V flipped: the ring gate's liquid sheet, whose UV
  is its own disc coordinate, drew as an off-centre crescent until the generator wrote `(x, 1 - y)`. Write UVs a shader reads
  as coordinates pre-flipped. `Tools/hub/generate_hub.py` (2026-11-30)
- [model] - `pixel_lit.shader` ignores a renderer's `Tint` (nothing reads the instance tint): the stasis suit's colour stayed grey. A per-renderer colour goes in as the `PixelTint` attribute (`renderer.Attributes.Set( "PixelTint", linear rgb )`, default white, multiplied into the albedo) - `PlayerAnimation.SetSuitTint`, used for the pawn, the first-person sleeves and the menu previews. (2026-12-02)
- [ui] - Opening the game menu onto a Settings sub-page from code: both `SetMenuOpen( true )` and `SetPanelVisible( true )` of `GameSettingsMenuSection` reset to the root, in either order, so a jump taken in one of them is undone by the other. `OpenSubPageWhenShown` parks the page and `TickMenu` takes it on the next tick. And `PlayerGameMenuController.SetActivePage` on the page already open CLOSES the menu (the tab hotkey toggle) - check `IsActivePage` first. (2026-12-02)
- [model] - A renderer `Tint` is 8 bits per channel and wraps above 1: an HDR violet (1.5, 0.85, 3.0) drew yellow-orange on
  `vfx_unlit_tint`, and that shader's dark tints also drew pale lilac in daylight. For a glow brighter than 1, set a material
  attribute per renderer instead (`hub_portal_lamp.shader` `PortalLampGlow`, `renderer.Attributes.Set`). (2026-11-30)

- [environment] - The aerial perspective is exponential height fog (scale height 1200 m), so anything built far under the map
  sits in fog e^(depth/1200) times as thick as at sea level: ~12x at the hub's -3000 m, enough to fade a 1000 m hall into the
  sky's colour. Enclosed spaces down there skip the pass (`HubWorld.Encloses` in `AerialPerspective.OnPreRender`), and the
  water-depth probe skips them too, or a lake 3 km overhead reads as 3 km of water. (2026-11-30)

- [model] - Texel density (px of texture per metre of surface) is set by the UV layout, not by the image size alone: the
  player body's 2048 px image gave 1,249 px/m (about 2 m2 of skin, 76% of the image used), five times the 256 target, and
  power-of-two sizes only move it in doublings (512 px = 312). Shrinking the whole layout into a corner of a 512 px image
  hit the number but his (Tripo) unwrap packs its 26 islands edge to edge, so at that size every seam pixel mixed with the
  neighbouring island. What worked then (`relay_uvs`, since replaced by `lay_uvs`, see the mirror-symmetric entry below) / `write_texture` in `Blender/scripts/create_player_model.py`: scale each
  island to 256 px/m (they ran 295-387 at 512 px), repack with `uv.pack_islands(scale=False, margin_method="ADD")` (works
  in background mode from edit mode) with a 4 px gap, then carry the painting across per triangle (4x4 samples per pixel,
  only samples inside the pixel's own island) and grow the edge colours into the gaps. No re-unwrap, no repaint, clips
  untouched. His source file's packed 4096 + 2048 px images ride into the rig file (50 MB) unless removed before the
  save. (2026-12-07)

- [model] - A painted edge goes zig-zag on reduced LODs (the player's underwear, Mark 2026-12-08): the edge is in the
  texture, so it bends when Decimate moves a triangle it runs across. `cloth_edge_verts` in `create_player_model.py`
  finds every triangle that shows both cloth and skin (texture read at a grid of points) and those vertices join the
  protected group; the ears (`EAR_BOX`) too, which collapsed into spikes at LOD3. LOD3 has 322 vertices and the
  protected parts add up to more, so LOD3 shares are 0.3-0.6, not 0. (2026-12-08)

- [model] - The player body is built from scratch in code, not fitted from a sculpt (2026-12-08, `Blender/scripts/player_body_build.py`;
  Mark: Rumple's geometry "is trash", "redo all the geometry per industry standards"). Patching the sculpt (reshape by
  weights, pull the thumb web in, smooth the hands) fixed one thing and bent the next. What worked: half rings of 16
  for torso and head, rings of 10 for limbs, 4 for fingers, lofted straight into each other (pelvis ring + one crotch
  vertex = the two leg loops; ten chest-ring vertices stood in a ring = the arm opening; finger loops share the palm's
  last ring), a ring on each bending joint with one close either side, weights written per ring, triangulate the left
  half THEN mirror (`lay_uvs` needs every triangle's twin). 2,428 triangles, closed, 1.750 m, existing clips play on it. Later the same day the head went to rings of 32 from the jaw up (a ring of 16 meets a ring of 32 with three triangles a face) with the face shaped by one function of (x, z), `face_relief()`, and the trunk got a ring every 3 cm: 3,476 triangles; the LODs now let the face give up some triangles from LOD1 on (`LOD_SHARE`). Then the whole body: the cage is mirrored, subdivided once with a Subdivision Surface modifier (weights ride along as vertex groups), cut back to the left half, the seat relaxed, and the head built on the neck's 17-vertex ring: 9,672 triangles, LODs 4,834 / 2,416 / 966. A finger's ring of 4 shrinks when subdivided (`FINGER_FAT`). Skin grain is off (Mark: "static") and the baked shade uses smooth normals so no facet prints into the texture. Legs are 51% of the height. 2026-12-09: cutting each four-sided face along its SHORTER diagonal (`triangulate` SHORT_EDGE) made rings of diamonds around the navel, because the cut flips wherever the body goes from narrowing to widening (Mark: "built from his bellybutton outward"); `cut_diagonals()` now spreads one diagonal direction from face to face. Checked against measured men (NC State ergonomics centre tables, mean stature 1.756 m): the upper arm bone was 4 cm short (now 0.306 m, forearm 0.257 m), the upper arm 0.39 m round against a real 0.33 m ("chubby"), the neck and calf thin; the measured crotch height is 48% of the height; ours went from 51% to 49% and then, on his word, to the measured 48% the same day (Mark: "a bit off still, can we shrink them"; at 48.4% on 2026-12-08 he had called the torso too long). The back has a hollow at the waist, shoulder blades and a spine groove (`BLADE`, `SPINE_GROOVE`); no hair or brows are painted; the crown is an 8 x 8 grid instead of a fan. `sed -i` in Git Bash strips CRLF: patch `player_body_build.py` with Python. The "triangles in the texture" Mark saw the same day were lighting, not paint: `SHADE_SMOOTH` 0.5 gives every triangle its own shade; it is 1.0 now, and the baked shade is averaged over 1.5 cm (`AO_BLUR`) because rays cast from flat triangles come out in triangle-shaped patches. Later that day the body became separate closed pieces per augment part (torso, head, arm, hand, leg, foot) with a heavy build. Two traps found: (1) `bm.from_mesh()` of the subdivided cage brings the cage's vertex-group layer along, and its group NUMBERS then name other bones on the finished object (thigh vertices came out weighted to `toe_l` and `hand_r`, which also broke the UV layout) - `subdivide()` now removes the deform layer; (2) a cap that closes a limb's end cannot be unrolled around the bone, `lay_uvs` lays faces that look along the bone flat (`E0` / `E1`). The closed pieces were dropped the same day (Mark: the pieces' meshes should blend in, "the geometry just lines up"): the skin is continuous again and pieces meet on shared edge rings, carried through the subdividing as each face's material slot and stored in the `piece` face attribute. Mark also rejected a waist narrower than the hips ("i dont want the hips to go inward at all"): the torso's half widths only grow from the pelvis ring to the chest. That in turn read as "fat ... like mr incredible" with shoulders too wide; what stands is a lean build: hips 0.32 m, waist 0.30 m (a slight dip), chest 0.40 m, shoulder joints 0.40 m apart, with muscles as bumps on the subdivided skin (`muscles()` in player_body_build.py, strength `MUSCLE`). Even that read as "completely jacked" with arms "a tad long": the chest went to 0.37 m, shoulder joints to 0.38 m apart, the arm 5% shorter and about a tenth thinner, `MUSCLE` from 1.7 to 1.0. Trunks that stopped at the hip crease left the crotch and the seat's cleft as bare skin, which read as genitals from below: the leg piece now starts at the thigh's first ring, level with the crotch, so the crotch underneath is on the torso piece (Mark: "the bottom of the crotch should be part of the torso") and the trunks are simply the torso piece below the waistband; three bumps fill the cleft, the crotch and the front. That ring is slanted (`LEG_SEAM`: just under the crotch inside, 0.955 m on the hip outside, 13 cm of slant; a shallow 8 cm one was rejected as not like a real hip; the ring's outer verts are half thigh, half hips). Mark then named the target, the inguinal crease: the ring now peaks at the front-outer corner (hip bone, 0.97 m), sits at 0.915 m outside and at the fold under the buttock (0.83 m) behind, all verts half and half, with the buttock above it weighted 12-30% to the thigh. In the crouch clip this changed the folded shape only slightly; the remaining hip shape is not yet accepted). What made the visible difference was the weights' width, not the seam's place: Mark wanted the hip to pivot, not curve, and raising each hips / thigh weight to the 4th power and renormalising (`HIP_PIVOT`) after the subdividing gives a sharp crease on the seam in the crouch so the trunks end in a V and the leg joins at a slant. Mark: "it still folds". Industry practice for this (looked up 2026-12-09: Polycount body topology threads, helper-joint write-ups, the engine human's own AnimConstraintList with twist and knee helpers): two bones blended across a joint always pull the skin on the fold toward the joint, and games fix it with a helper bone that takes half the rotation, loops that follow the fold, a joint at the real pivot, and corrective shapes only where bones run out. Done here: `hipfold_l/r` (child of hips at the hip joint, Copy Rotation 0.5 of the thigh, baked into clips); the hips / thigh blend is remapped hips -> fold -> thigh, the middle line gets both folds equally (one side only gave spikes at the crotch), and the sharpening applies in front only - behind, a wide blend lets the buttock round into a lifted thigh in place of a hard corner. Checked in the crouch clip and a 90 degree knee lift in Blender; clips exported before this lack the bone, so in game the fold stays with the hips until they are re-exported. The same day the shoulder, elbow and knee got the same bone (`shoulderfold`, `elbowfold`, `kneefold`; one loop in `build()` hands any skin shared by the bone above and the bone below to above -> fold -> below). Before / after renders at 115-125 degree bends: rounder elbow and knee points and a fuller armpit, a small change next to the hip's. asset_qa cannot see any of it: it turns each FBX bone alone, so the fold bones stay still there (0 fail, 1 warn, chest X-60 1.5% as before). Mark: elbow / knee / wrist / ankle good, "shoulder looks rough as hell still" and the hip bad with the knee raised. Cause: a ball joint whose blend sits on one or two rings breaks along that ring whichever way it turns; the fold bone alone does not widen it. Fix: `spread()` in `build()` averages every weight with its edge neighbours' (9 rounds within 21 cm of the shoulder, 8 rounds within 24 cm of the hip but only behind and below the joint so the front fold stays narrow; middle-line verts share each _l weight with _r). Arm overhead and arm forward then bend without the ring crease or the armpit notch, and the buttock rounds under a 90 degree raised thigh. Test bends with FK and the IK constraints muted (`jointview2.py` pattern): turning one bone about a world axis through its head. Mark then: "the shoulder looks like a lego character". Two causes, neither a weight problem: (1) the body had almost no shoulder muscle (a 1.4 cm bump), so the neck sloped straight into the arm and a raised arm read as a peg in a dome - now a 3.2 cm cap (`DELTOID`) weighted 95% to the arm and kept out of `spread()`, so it rides up beside the neck when the arm lifts; (2) the test turned only the upper arm, but a real overhead reach takes about a third from the collarbone - with `clavicle` turned 30 of the 115 degrees the joint rises 7 cm and the shoulder line stays level with the chin. The clips key the clavicle by hand; an automatic lift from the hand's height is not built. Mark then: "the armpit area is wrong" with the arm high. Seen close with a wireframe: the skin under the arm was a taut flat sheet from the ribs to the arm, no hollow. Leaving that strip out of the fold bone and out of `spread()` changed nothing; a rigid turn about the joint can only carry under-arm skin outward. What makes a hollow is the very sinking the fold bones were added to stop: skin weighted half chest, half upper arm is pulled toward the joint as the arm rises. So the under-arm skin is set to that blend on purpose (`ARMPIT`: centre 7.5 cm under the joint, 11 cm reach, squared falloff, then 3 rounds of `spread()` on the rim - a 9.5 cm reach with a plain falloff gave a pocket with a hard lip). Volume loss is a tool: use it where the body really caves in. Mark: still weird, front-on and back-on most. Front-on the fault was above the arm, not under it: the top of the shoulder (rings D, E) was mostly chest-weighted, so with the clavicle lifted 35 degrees it stayed a dome with a deep notch between it and the arm. Weighted to the clavicle (`CLAV_E` 0.9 over the shoulder falling to 0.2 by the neck, `CLAV_D` 0.5) the line from the neck now climbs to the arm. Capping how far below the joint `spread()` reaches (`SHOULDER_SPREAD[3]`) made no visible difference to the ribs' flare. Hip (Mark: "the hip folding is so bad and shouldnt be happening"): a BVH self-overlap count on the posed mesh (scratch `hipmeasure.py`) showed the thigh's front skin passing through the lower belly from a 70 degree lift (13 / 27 / 55 crossing triangle pairs at 70 / 95 / 120). Cause: the hips-thigh blend ran by ring height, sharpened to a hinge. Fix: in front of the joint the blend goes by the angle round the joint, evenly over `HIP_FOLD[0]` = 120 degrees centred on the crease, so the skin gathers onto the crease line; 0 crossings to 95, still crossing at 120. Round the outside of the hip the blend is spread instead (a fold there left a notch). Raised arm (Mark: the shoulder ends up more on the back than the side): the test pose lifted the arm in the flat side plane; a real arm rises forward of that, which leaves the upper arm turned about 65 degrees about its length at the top (biceps toward the head, armpit to the front, deltoid behind), with the collarbone up about 45 degrees. Posed that way the same mesh reads like an overhead press; clips must be keyed that way. Mark then: "the hip still folds weird, see that fat crease?" - the gathered skin stayed at its rest distance from the joint (about 8 cm) while the corner where the top of a 90 degree thigh meets the belly is 12.7 cm out, so the fold was a pocket 4 cm deep. Fix: bone `hipcrease_l/r` under `hipfold`, pointing along the fold, slid outward by a driver `0.09 * (1 / cos(flex / 2) - 1)` on the thigh's forward swing; the crease's skin rides it at `HIP_CREASE[1]` = 0.6 (1.0 left a lip standing over a slit). The pocket became a thin line; a short slit stays at the outer end and the squat shows a soft ridge. Mark: "Still weird", check the mesh. The wireframe showed it: the fold I made ran level across the front (crease centre clamped to 75-105 degrees of arc) while the mesh's seam ring there runs diagonally along the groin, 20 degrees of arc by the crotch to 106 by the hip bone, so the fold cut across the edge loops and came out as a lumpy ledge with a pocket at the outer end. Centring the angle blend on the seam ring itself (`crease_arc(x)`, read off the seam verts), applying it only within `HIP_FOLD[5]` of that ring, and keeping the hipcrease slide off the part under the crotch gave a clean thin line: 0 crossing pairs to 95 degrees, 46 at 120. Rule: a fold must run along the mesh's edge loops; check the wireframe in the pose before tuning weights. Mark then sent the viewer flat shaded ("heres without smoothing so you can see how bad it looks") and Valheim's body, which hinges with little overlapping geometry. Flat shaded, the 120 degree gather was a pile of thin triangles in the fold: smooth normals had been hiding it from me. What worked: a hinge (`HIP_FOLD[0]` = 24 degrees of arc on the seam ring, the thigh's top simply passes into the belly and the crease is their clean meeting line), `hipcrease` and its driver deleted, and `GROIN_RELAX`, which slides the verts round the hip along the surface to even out the thin triangles the slanted seam ring leaves. Rule: judge deformation FLAT SHADED (the game is faceted), scratch `hipflat.py`; the crossing-pairs count is the wrong score for a hinge. Neck and head (Mark 2026-12-09: "not enough space near the players chin, like the neck is too short", "head seems too small as well, like 5%"): measured, the front of the neck was 3-4 cm from under the chin to the chest, where a real one is about 9; the torso's top rings were level, so the neck's base sat at chin height all round. `NECK_DIP` drops the front columns of rings D / E / N0 (to 5.8 cm at the neck's base) and leaves the back. The head is enlarged 5% at the end of `build()` about the top of the skull (`HEAD_GROW`, height stays 1.75 m); every face height in the builder, the painter, `FACE_BOX`, `EAR_BOX` and `EYE` is still written for the head as first built and goes through `head_ungrown` / `head_grown`.
  The texture is painted per pixel from each pixel's place on the body (ray-cast shade, grain hashed on |x| so both
  sides match). A finger tube wound against its base loop renders dark and takes full shade: check loop order first.
  Corner normals half way between face and vertex (`set_normals`) give the faceted-but-not-harsh look Mark asked for.
- [model] - The player body is mirror-symmetric with an upright pixel grid (Mark 2026-12-08, Valheim as the reference:
  "everything on the model should be symmetrical", no diamond pixels, no grids that half overlap). Scaling and repacking
  Rumple's Tripo islands kept the density but not the grid: his islands lie at any angle and the face is warped around
  the eyes, and his two painted eyes are not mirror images. Now in `create_player_model.py`: `mirror_body` cuts the mesh
  at x = 0 and mirrors the left half with its weights; `lay_uvs` unwraps by bone - head / torso / foot seen flat from
  front, back, side, top, bottom, hands from back and palm, arm and leg segments unrolled round their bone - lays out the
  left half only, gives the right half the mirror image and moves pieces by whole pixels only, so every pixel has its
  twin. Decimate runs with `use_symmetry`. Eyes are `EYE_PIXELS` (7 x 3) drawn on the face piece. Measured: a front
  render differs from its own mirror image only along 1-pixel edge lines; QA median 257 px/m, UV overlap 0.2%.
  The leather armour shells were cut from the old mesh (`create_leather_armor.py`) and were not rebuilt. (2026-12-08)

- [model] - "One eye is like closed" on the player's LODs (Mark 2026-12-07): the Decimate modifier collapsed edges in the
  face. A vertex group on the modifier steers it: weight 0 = never reduced, 1 = reduced like the rest
  (`vertex_group_factor` changed nothing here). Face weights per level 0 / 0 / 0.3 / 0.6 (`LOD_SHARE`, `FACE_BOX`, which reaches under the chin);
  fully protecting the face at LOD3 (150 of 322 vertices) wrecked the skull and neck instead. The group is removed before
  `vertex_group_limit_total`, which would count it as a bone. Also: `player_body_v3.blend` holds all four LODs on one
  spot, so opened in Blender they z-fight into polygon-shaped patches; `player_rig_v1.blend` has LOD0 only. (2026-12-07)
- [model] - Panel normals only reach the screen with `PixelFlatShading 0`: the shader's flat mode takes each TRIANGLE's own plane from screen derivatives (`cross( ddy, ddx )` in `pixel_lit.shader`), so a twisted four-sided panel shows its diagonal again whatever normals the OBJ carries. The panel-built mushrooms write `quadkit.panelize`'s one-normal-per-panel into the OBJ (`s 1`) and set `PixelFlatShading 0` (`itemgen/export.py` `panel_shaded`); the faceted look then comes from the panels, not the shader. Not yet seen in the engine. (2026-12-15)
- [model] - A ring sweep whose rings all share the same angles and the same per-column bulge gives flat panels (each panel is a trapezoid: its two ring edges are parallel), also with every ring shifted sideways (a bent stem with level rings) or the whole part turned; per-vertex jitter is what twists them. A squashed ball (the clod under the item mushroom) or a thin flange (the skirt on the red mushroom's stem) puts all its curvature into one ring of corners and fails rule 5 (corners of 75-107 deg); spreading the rounded edge over three or more rings brought every corner under 40 without `settle_peaks`, which here twisted panels by up to 37 deg. `Tools/item_models/itemgen/quad_mushroom.py`. (2026-12-15)
- [model] - Radial lines painted by position (mushroom gills) break into blotches once they are closer than about 3 px at the texel density: the gill count is set from the cap's size and px/m (`gill_paint`). (2026-12-15)
- [model] - Ending a panel sweep (skiff hull, wings; `Tools/item_models/skiff_models.py`, 2026-12-15): round the end off with a few extra rings that are copies of the end ring either uniformly SCALED about any point or INSET (every edge of a convex ring moved in by the same distance, `inset`): both keep each edge parallel to the one it came from, so every panel stays flat. Offsetting each corner toward the centroid by its own amount twisted the panels 15 degrees. A thin board (a wing) must be inset, not scaled: scaling about the middle shrinks the 1 m chord far more than the 6 cm thickness and leaves 50-80 degree corners (rule 5). A corner where three near-square faces meet stays over 40 degrees whatever the rounding, so a board's section needs octagon-like (135 degree) edges and a hull's gunwale lip needs a sloped inner wall.
- [model] - Big panel models overflow `PanelModel.finish`'s shelf packer (the skiff hull's skin is one 1112 x 974 px piece beside hundreds of small ones and did not fit 2048 x 1024); `finish( packer="skyline" )` (lowest-skyline placement) fits it. The default stays "shelf" so the mushrooms come out byte-identical. (2026-12-15)
- [vehicles][model] - A part hinged on a flared hull side and swung in that side's plane can only fold flush UNDER the flare (the Skiff's wings, 31 degrees from horizontal): from above and from eye height it is all but hidden, and anything fixed to the hull side under it (the runner posts) must lean in clear of it. Check clearance as distance along the hinge normal from the hull's vertices to the wing plane inside the wing's outline. (2026-12-15)

- [model] - Thin flat parts on a panel model (the queen bee's wings, `Tools/item_models/itemgen/items_nature.py`): a lump squashed to 7 % thickness came out with 143 twisted panels (worst 63.6 degrees), because `settle_peaks` moves the sharp corners such a lump is full of. A flattened `_x_sweep` (a revolve laid along +x, ends rounded over extra rings, then scaled thin) brought it to 28 twisted panels, worst 16.8 degrees. `add_rod` grid caps need `sides` a multiple of 4 (6 asserts; 8 works). (2026-12-15)
## [networking]

- [networking] - A joined client does not know other players' health: pools go only to the host and the pawn's owner
  (`RpcVitalsSync` is `Rpc.Owner`), so `PlayerVitals.CurrentHealth` reads 0 for every other player on a client. A
  client-side "is the target alive" check silently blocks the feature; that was why clients could not grapple anyone.
  Skip the check on the client and let the host decide. (2026-11-24)
- [networking] - The automated suites (`grapple_test`, `combat_test` …) drive host-owned pawns, so they cannot catch a
  bug that only exists on a joined client. Those need a real second client. (2026-11-24)
- [networking] - A joined local client can be driven over MCP: launch it like `network_spawn_instance` does
  (`sbox.exe -joinlocal +net_local_port 55333 +instanceid N`) plus `-mcp`, then `sbox-cli --connect <pid>` has run_csharp,
  instance_console_command and read_console on the client (`Tools/client_test/Start-McpClient.ps1`, AGENTS "Testing a joined
  client"). `network_spawn_instance` itself passes no `-mcp`, so its client cannot be driven. (2026-11-25)
- [networking] - A test pawn cloned `NetworkMode.Never` and network-spawned afterwards never appears on a client (its RPCs
  log "Unknown GameObject"); use a scav (`EnemySpawnButton.HostSpawn` + `EntityBrain.HostProvoke`) as an attacker a client
  can see. (2026-11-25)
- [input] - On the editor host (2026-11-25, play mode, game view not focused) `GameInput.Simulate( "Attack2" )` never read
  as down from run_csharp or the `block` console command, while the same call on a joined `-mcp` client did. combat_test
  is unaffected (it submits guard intents directly). Not chased. (2026-11-25)
- [networking] - A client can only parent its own networked object under a GameObject that is not a separate network object, or one it controls: `GameObject.SetParent` checks `CanChangeParent` (engine, decompiled) and does nothing otherwise - no warning. Prefab children authored `NetworkMode` Object are each spawned as their own network object owned by the spawner (`NetworkSpawnRecursive`), so a client pawn could not sit in a host-spawned vehicle's `Seat_*` child; the code went on to zero `LocalPosition` against the scene and put it at the world origin (= spawn). Seats are now Snapshot children (all three vehicle prefabs + `create_pod_scooter.py`); verified with a joined client on buggy driver / passenger, scooter and hover platform. Reproduce client bugs like this with `Tools/client_test` and compare the host's and the client's view of the pawn. (2026-12-02)
- [networking] - A local joined client writes the host's UI bundle to `data/local/survivalgamebasics/SyncedUi/`, the same
  data folder the editor host uses, and `SyncedUiContent` used to prefer any copy found there: the editor showed the old
  64 px build icons after they were re-rendered, and the host's UI theme could go stale the same way. It now only reads
  files written this session (`WrittenPaths`; clients re-download everything on join). (2026-11-30)
- [networking] - An authority object the code makes with `new GameObject` at play (`RuntimeAuthorities`) is machine-local: every peer makes its own with its own id, so a host `[Rpc.Broadcast]` on its components never reaches a client and a client reading its `[Sync]` reads its own defaults. main.scene had no authored WorldNetworkSession / CombatAuthority / VitalsAuthority: joiners waited forever for "host world ready" (no ground, no pawn), and host swing / scatter broadcasts never reached them. Networked scenes must author these objects (main.scene's `NetworkManager`, Snapshot like testscene1). (2026-12-14)
- [networking] - A joining client must never resolve world data from its own disk: `WorldSaves/<host's world name>/` on the client may be a different world (or the latest preview bundle), and the old code even rewrote the client's recipe. The host sends its generation settings, voxel strokes and scatter memory in the join answer (`WorldPlayerSpawn.Join.cs`). (2026-12-14)
- [networking] - Local test clients (`-joinlocal`, `network_spawn_instance`) share the host's Steam id, so anything keyed by Steam id (player saves, `QuestTracker.PlayerKey`) collides with the host; key by connection id for those, or skip saving. Scene JSON `NetworkMode`: 0 Never, 1 Object, 2 Snapshot. (2026-12-14)
- [networking] - The repo has no engine pre-accept hook in use (no `INetworkListener` / `AcceptConnection`), and a joiner connects through the engine's lobby before any game code runs on its side, so the world password (`WorldPlayerSpawn.Password.cs`) is checked at the start of the join handshake: nothing of the world is sent and no pawn spawns before it passes, and a refused connection disconnects itself and is `Connection.Kick`ed by the host 6 s later. Rate-cap keys are Steam ids, so local `-joinlocal` test clients share the host's window. Untested in the editor yet. (2026-12-15)

## [editor]

- [editor] - Engine 26.12.08a (Steam update 2026-12-09) made Slang the `.shader` format and every material failed with `FileNotFoundException ... core\shaders\legacy\common\features.hlsl` (also `classes\Light.hlsl`, `classes\Depth.hlsl`). Cause is an engine bug, not our shaders: the old headers (`common/*.hlsl`, `postprocess/*.hlsl`) now ship packed inside the engine (`Borealis.Slang.LegacyShaders.Embedded`) and the install's `core/shaders/legacy/` folder is empty, but `Editor.SlangMaterialCompiler.FileChecksum` still opens them as files. The editor's *Upgrade to Slang* (run 2026-12-09, originals kept as `*.shader.legacy`) keeps those include names, so upgrading does not avoid it. Workaround: the packed texts were written into `core/shaders/legacy/` (dump them with `run_csharp`: call `LegacyShaders.Embedded(name)` by reflection; all are one-line forwards to `sbox/*.slangh` except `common/utils/Material.CommonInputs.hlsl`), then each vmat recompiled with the `asset_compile` tool (`Asset.Compile` from `run_csharp` is refused: `a content build is running`). A Steam update or file verify empties the folder again: if the errors return and Facepunch has not fixed it, repeat. Do not rename our includes to `sbox/*.slangh` by hand: the compiler keys several fixes on the old names (it adds the Material.CommonInputs declarations before `common/pixel.hlsl`). (2026-12-10)
- [environment] - Under the Borealis renderer a world has ONE primary sun, the last enabled directional light added (engine `SceneDirectionalLight.ShadowStatus`): only it fills `g_DirectionalLight*`, cascades and contact shadows; any other directional light is an "extra sun" in the light list with one short shadow map. Our moon was added after the sun, so by day the black moon was the primary and pixel_lit / grass_blade skipped every listed directional light, so the sun never lit them (2026-12-15 audit: noon darker than midnight). Fix: the shaders skip only the listed light that matches the fast sun's direction (as the water did), and `EnvironmentDayNightCycle.KeepLitLightPrimary` re-adds whichever of sun / moon is up. Also `DirectionalLight.SkyColor` no longer reaches the renderer (obsolete); the fill now goes to `Scene.SceneWorld.AmbientLightColor`. Untested in the editor yet. (2026-12-15)
- [editor] - When `editor_status` says `LastCompileErrors 1` but `read_console` shows no C# error, the MCP tool `compile_status`
  (via `call_tool`) lists every diagnostic with file and line. One broken file stops the whole project hotloading for every
  session sharing the editor (2026-11-30: a tuple element named `Rest`, CS8126 - `Rest` is reserved on ValueTuple). (2026-11-30)
- [editor] - Saving a shader (or a material that recompiles one) while someone is playing stops their play session.
  Check the editor is idle first, and never save shaders mid-play. (2026-11-24)
- [editor] - Swapping a texture atlas together with the mesh UVs that read it cannot be done under a running play
  session: geometry already built keeps the old UVs on the new atlas. Stop play, switch both, play again. (2026-11-24)
- [editor] - The day cycle has no console command for an arbitrary hour (only `cycle_day` / `cycle_night`). In play,
  `run_csharp` with reflection sets `EnvironmentDayNightCycle.CycleTimeSeconds` and calls `ApplyVisuals( true )`; wait
  ~25 s for exposure before measuring. (2026-11-24)
- [editor] - When the in-app sbox MCP shows "failed to connect" the editor is usually still reachable through
  `sbox-cli.exe --call <tool> '<json>'` from the project folder. `run_csharp` only sees a scene while play is running. (2026-11-24)
- [editor] - Saving a prefab during play re-instances the clones the terrain spawned from it badly: the crashed pods jumped
  to chunk-local positions and lost their runtime children (no smoke). Restart play after a prefab edit before judging. (2026-11-24)
- [editor] - `Input.SetAction` from a `run_csharp` loop never reaches a component's `OnFixedUpdate` input reads (it writes
  only the current input context). Since 2026-11-25 drive held keys with `GameInput.Simulate( action, seconds )` (console
  `input_hold`, `swing`, `sneak`, `jump_press`): every reader, frame or tick, ours or the engine controller, sees it. (2026-11-24)
- [editor] - Hotload keeps a `static readonly` array's old contents: a row added to `ControlActions.All` did not appear
  (the 64-slot array held the old 63 rows plus the last one twice) until the editor restarts. `[Sandbox.SkipHotload]` on the
  field fixes it - the new type keeps its own freshly built array - and the caches built from it (`ControlActions._byName`,
  `ControlBindings` slots) compare the array reference, not its length: the Feint row arrived with the count unchanged at 65
  (the stale array had a duplicate in that slot), so a length check never rebuilt them. (2026-11-25)
- [editor] - `camera_screenshot` renders the scene's UI panels at the size you ask for, but the HUD drawn on `cam.Overlay`
  (crosshair, incoming-attack arrow) stays in the real viewport's pixels: a 1280x720 shot put the arrow in its bottom-right
  corner. Ask for `Screen.Size` (2560x1288 on Mark's editor) to see overlay lines where they are. (2026-11-25)
- [editor] - Shared play sessions can leave the scene slowed: `block_demo` restores the `Scene.TimeScale` it captured at its
  start, so one that overlaps a slowed film (0.2) puts 0.2 back after the film's own teardown. combat_test at 0.2 fails the
  heavy-stamina cases (regen runs on real time: "spent 6.46, want 20"). Read `Game.ActiveScene.TimeScale` (run_csharp)
  before trusting a suite run in a session someone else touched. (2026-11-25)
- [editor] - Most data catalogs (bosses, food, sky presets, item attachments, drying rack, time trials ...) read their JSON once into a
  static, and the editor keeps statics across play sessions, so a hand edit of `Assets/data/*.json` did not reach play until an editor
  restart; only a few (animals, equipment, recipes, resources, melee classes ...) re-hash the file every 2 s. `TuningDataReload`
  (`Code/Hacks/`) now re-reads saved files on play start: proven 2026-11-30 with `food_items.json` (10 stayed 10 without it, 25 after). (2026-11-30)

- [editor] - A hotload hands back a static `HashSet<string>` / `Dictionary<string, bool>` (BCL-only types, with a comparer)
  **empty**, while a static string beside it keeps its value and collections that hold game-assembly types (`List<Group>`,
  `Dictionary<string, Group>`, a Group's own `List<string>`) come through intact. The recipe store looked "loaded" with empty
  sets and its next save would have wiped the player's file. Fix that held over four later hotloads (assembly v253 -> v257):
  ids live in a game type (`Code/Crafting/RecipeIdSet.cs`), the loaded key sits in the same object as the sets
  (`RecipeKnowledge.State`, so they reset together and a reset reloads from disk), and saves merge the file in first. A
  comment-only edit does not hotload (same IL); change a string to force one. (2026-11-30)

- [editor] - Writing a prefab from a generator right before `play_start` can land after play has begun: the editor
  re-instances the placed clone at the origin under the prefab's own name (`build_hub_portal` -> `hub_portal` at 0,0,0). Wait
  for the asset to compile before playing, or re-place after. Find a placed piece by its component, not its name. (2026-11-30)
- [editor] - To film a timed effect frame by frame, set the component's phase by reflection, call its visual update, then
  `play_pause` before `camera_screenshot` (one `call_tools` batch); MCP round trips are ~1-3 s, so an unpaused shot lands
  seconds late. A `CameraComponent` made in run_csharp with `IsMainCamera = false` is a free test camera. (2026-11-30)


## [performance]

- [performance] - Travel speeds to design pop-in for: the terrainTest fly camera is 55 m/s (277 m/s with shift), which
  Mark treats as the players' top wingsuit speed; the wingsuit's coded max is 120 m/s. At 55 m/s grass (77 m) is
  on screen 1.4 s before you reach it, props (128 m) 2.3 s, tree objects (330 m) 6 s. (2026-11-24)
- [performance] - Object pooling (2026-12-15): s&box has no GameObject pool API that we could find, so `LocalObjectPool` (`Code/Vfx/`, a per-scene `GameObjectSystem`) parks switched-off local objects per kind and hands them out again; pooled so far are rock debris / hit chips and arrow trails, the only local objects spawned per action. Networked objects are never pooled (their network identity cannot be reused). A pooled component cannot rely on `OnStart` (once per lifetime) and nothing may hold a pooled object after its use ends - an arrow still holding its ended trail could end or push to the trail once another arrow reused it, so `ArrowProjectile.EndTrail` drops the reference. Read from code only, not measured in the editor yet; the big remaining churn is the vegetation scatter (hundreds of clones per chunk). (2026-12-15)

## [player]

- [player] - "Over-pixelated" suit and hair on our own player body (Mark 2026-12-02) came from three things, none of them
  the shader: a 1024 px texture, colour decided in 4-12 mm noise cells (blocky grain, stair-stepped hairline and collar),
  and hair that was only paint. `pixel_lit` always point-samples, so the fix stayed asset-side and needed no shader
  recompile: 2048 px, grain in 0.4-1.1 mm cells plus a sine drift, edges cut exactly on the fine grid, `PixelTexelLighting`
  0 in the vmat, and a hair mesh over the scalp. The stasis suit's design is position-based in `create_stasis_suit.py`
  (panels by arm angle / flank / leg line, band by distance to a ray-cast path), so it ports to any body by swapping the
  joints: `suit_panels` / `band_path` in `create_player_model.py`. (2026-12-02)

- [player] - A human body built in code from lofted tubes, ellipsoids and a voxel fuse cannot reach "real" anatomy at any
  triangle count (5k to 44k all read as a mannequin; Mark rejected v1 and five v2 candidates 2026-12-02), and fitted
  Blender Studio base meshes with heat weights (v2) bent badly at the shoulders. What worked: an artist's body that is
  already skinned (Rumple's human on a Mixamo rig) moved onto our skeleton without re-skinning - per bone
  `our joint + turn @ stretch_along_bone @ (p - his joint)`, limbs turned by the smallest rotation onto our bone
  (carrying the parent's turn), the hand by its full frame, the trunk only shifted, blended by his weights, then the
  vertex groups renamed. `fit_source()` in `Blender/scripts/create_player_model.py`. Two traps: objects appended with
  `libraries.load` have identity world matrices until they are linked to the scene and the view layer updates (his rig
  is scaled 1.746), and vertex groups live on the mesh data, so a copied mesh already has them. (2026-12-03)

- [player] - Our own player model reaches the engine with its bone frames intact: a Blender bone's local axes are the engine bone's
  (export `axis_forward -Z, axis_up Y`, `use_armature_deform_only`). `grip_r` was authored +Y = blade, +Z = edge and reads
  `Rotation.Left` = blade, `Rotation.Up` = edge in the engine; the existing weapon models (butt at the origin, long +Y, edge Z)
  sit on its bone object with identity rotation. Weightless bones (grip, root) survive with `BoneMarkupList bone_cull_type "None"`;
  give them `use_deform` so the deform-only export keeps them while the IK controls drop out. `create_player_model.py` (2026-12-02)
- [player] - Posing a weapon hand through Blender's IK: a hand rotation chosen freely bent the wrist up to 80 deg (the elbow goes where
  the pole says, not where the hand needs it). What worked: solve the edge's turn about the blade and the elbow's swing together for
  the straightest wrist (free to tilt the blade toward the forearm, a hammer grip sits near 75 deg; stiff across), each frame starting
  from the last frame's answer. The IK pole angle calibrated at rest drifts ~10 deg in other poses, so the pole is corrected against
  the solved elbow (`settle_pole`). A sword path whose consecutive blade directions are near opposite flips mid-way: add a row
  between. `create_player_anims.py` (2026-12-02)
- [player] - A hand-written minimal `.vanmgrph` compiles and runs: `CSequenceAnimNode` per clip -> `CSelectorAnimNode`
  (`SelectionSource_Int`, `m_bResetOnChange`) -> `CRootAnimNode`, one `CIntAnimParameter`, empty tag / motor / activity lists.
  `renderer.Set( "clip", n )` cross-fades. `create_player_anims.write_graph` (2026-12-02)
- [player] - On-guard stance (2026-12-01, `COMBAT_READY` in `create_sword_anims.py`): a closed fist keeps the blade 40-95 deg
  off the forearm, so a blade pointing forward AND down only comes from a low, nearly straight arm. The grip solver
  (`["grip", fist, blade]`) lifts the elbow to shoulder height for it (a chicken wing) whatever the elbow hint. A first
  joint-angle version held the fist at the belly with pronation 118 against humeral +26: fine in the Blender render,
  "elbow is cranked inside out" in engine (Mark) - the engine's twist bones show the forearm roll, and `check` does not
  limit the `arm` op's pronation column. A search over the joints inside natural limits gave the same blade with
  pronation 12 and the elbow turned out: `["arm", [38, 52], -29, 14, 12, 42]`. Judge arm poses on a body in engine
  (a `SkinnedModelRenderer` with `UseAnimGraph` off playing the clip, lit, far above the scene), not in Blender.
- [player] - Engine 26.12.01 removed `citizen_human/citizen_human_male.vmdl` (there is one `human.vmdl` now), so
  `Tools/make_human_sword_assets.py` can no longer clone the pawn model: it keeps the existing `human_male_sword.vmdl` and
  rebuilds only its `99_Sword` clip folder. The graph sources it clones are still there. (2026-12-01)
- [player] - Grapple thwip (`Tools/grapple_sounds/generate_grapple_sounds.py`), what Mark rejected: swept noise with a sine on it = "too electronic"; noise only (air, clack + zip + bite) = "static"; the engine's recorded swish = not wanted (no engine sounds for this). a plucked-cord string model = "a rubber band". What worked: a whispered "thwip" by formant synthesis (the grunt's method); four takes approved ("thats perfect"), `TAKES` in the generator. He picked by hearing takes side by side in one clip - send a comparison clip instead of guessing one sound at a time. `DetectGrappleAttachEdge` runs on the movement driver only, so sounds for all peers hang off their own compare of the synced `GrappleAttached` (`PlayerMovement.GrappleAudio.cs`). (2026-12-01)

- [player] - The look-up body hide (`PlayerAnimation.TickLookUpBodyHide`) fades with a tint alpha, so the body is translucent
  for the whole fade and transparent surfaces draw through it. At the old -35 deg gate the camera was still 3.4 m back on flat
  ground (measured boom, eye to camera: -45 deg 2.26 m, -55 1.90 m, -65 1.68 m, -75 1.55 m, -88 1.47 m), so it faded in normal
  play. Now it also needs the boom within 1.6 m (`HideBodyCameraDistanceMeters`), about a 70 deg look-up, and fades in 0.3 s.
  A terrainTest `pawn_toggle` pawn starts inside its stasis pod: move it out before measuring the camera. (2026-12-01)
- [player] - The pitch + boom-distance gate above never fired in normal play (it needed ~70 deg look-up) and the "only the
  head invisible" Mark saw was the camera near plane cutting the head, not code. Replaced 2026-12-02 by a screen-coverage
  rule: `PlayerAnimation.MeasureBodyScreenCoverage` takes the convex hull of a tapered body shape (4 rings x 8 points,
  `PointToScreenNormal`, edges cut at the camera plane, clipped to the screen) and fades from 0.18 to 0.30 of the screen.
  A plain screen rect around the collider cylinder read 3x too high (0.65 at -55 deg) and jumped to 1 once the feet went
  behind the lens. Measured on flat ground (testscene1): real body pixels 7 / 10 / 14 % at -50 / -60 / -70 deg, the hull
  0.11 / 0.14 / 0.19, then 0.24 at -75 and 0.37 at -80, so the body is gone from about -78 deg. All the old gate knobs and
  `PlayerMovement.CameraBumpingGround` / `CameraBoomDistance` are gone. (2026-12-02)

- [player] - Anything that raises the pawn's run speed must also raise `PlayerMovement.DesignGroundMaxSpeed()`: the jump and
  landing scrub (`SanitizeHorizontalToDesignRun`) caps flat speed to it. The sprint build-up (`SprintRampMultiplier`, 3 s
  delay, 5 s rise, 2x) scales both; measured in testscene1 5.85 m/s until 3 s, 11.70 m/s from 8 s, kept through a jump. To
  drive a sprint from `run_csharp`, `GameInput.Simulate` "Forward" and "Run" together (`input_hold` holds one action). (2026-12-01)

- [player] - `TryGetBoneTransformAnimation` world poses belong to the scene model's transform at its last update, not
  to the object's current transform: at wingsuit speed (50+ units a frame) a pose converted with
  `body.Transform.World` put overridden bones a metre off on some frames (the chest stretched away from the hips).
  Rebase through `body.SceneModel.Transform` first (`PlayerAnimation.TryGetWingsuitPose`). (2026-12-01)
- [player] - Wingsuit body placement: the laid body used to pivot about its hips along the ROOT's up (0.95 m), while the
  glide turns about a point 1 m straight above the feet (world up) - in a bank or dive the body swung off the nose line.
  Now `PlayerAnimation.LayWingsuitBody` puts it on that line, head `WingsuitHeadAheadMeters` ahead of the centre. Measured on
  `human_male_sword.vmdl` in `Wingsuit_Glide`: head bone 59.6 u above the model origin, skull top 69 u (1.72 m, not the 72 u
  `BodyHeight`), spine within 1 u of the line, hands only 26 u out. The in-flight look was not checked (editor in use). (2026-12-01)
- [player] - `Angles.NormalizeAngle` is not a signed wrap: a root roll of -40 came back as a huge twist. Wrap by hand
  (`d - 360 * round(d / 360)`). A prefab [Property] that references a child component and was written before the code
  compiled loaded as null until the prefab file changed again. (2026-12-01)
- [player] - Snares (2026-11-30, T-010): foot trap, bear trap, bola, Sonic Burst and Medusa Eye each pinned the body
  with their own timer (`HostSetTrapped` + a release list); now the `snared` status IS the hold - players read it from
  the synced stack (`PlayerMovement.IsSnared`, owner pins XY on the status edge), creatures through the ticker's entry
  (`EntityLocomotion.HostSetSnared`, internal). Two sources can no longer free each other's victim early. Why the bola
  "never caught": a 6 u sweep against a 7 x 7 x 23.5 u model drawn 2x (a 47 u spread), with the legs test on the contact
  point; the sweep is now the model's half-extent x 2 (23.5 u) tested at the spread's lowest point, plus one overlap at
  the landing. Measured in testscene1: flank throw and a drop at a fox's feet both snare, pawn on a bear trap moves 0 u.

- [player] - Status effects (2026-11-30, T-001): a pawn standing on a lit campfire sits ON its solid 25 u sphere collider
  (dz 25 u, horizontal 0), so the burn zone has to reach above the fire (`Campfire` Burn height 1.2 m) - a flat trigger at
  the base would never touch the pawn. `Scene.FindInPhysics(BBox)` 4x/s while lit finds both the pawn and creatures. A
  status burn tick must not go through `ApplyDamageAfterArmor` (it breaks the guard and wakes a sleeper every second):
  `PlayerVitals.HostApplyStatusDamage` goes straight to `VitalsAuthority.TryApplyDeltas`. Measured in testscene1: player and
  fox both lose exactly 2 x 5 = 10 to onFire; a "water"-tagged trigger at chest height puts it out within one wet probe. (2026-11-30)

- [player] - Full-body moves (leaps, a somersault) on the human rig: `pelvis` has no parent bone, so a whole-body lift, pitch or
  roll is one transform on the pelvis about the hips, and the clip stays in place while the controller moves the pawn. Solving
  every frame from keys (two-bone arms and legs in the body frame, planted feet on the ground) beats slerping solved key poses:
  slerp takes the short way round a 360° flip. Plain Catmull-Rom unfolded a tuck held over two keys early; clamped tangents
  (zero at a turning point or a hold) fixed it. `Blender/scripts/create_dodge_leap_anims.py` (now only the Acrobatic Shot clips). (2026-11-25)
- [player] - `anim_test` failed at setup from 2026-11-25 to 2026-12-02 ("pawn stands on the floor — still airborne ... z 30014
  (floor at 30010)"). Cause: the suite pins its clone with `Rigidbody.MotionEnabled = false` 4 u over the floor top, and the
  engine's ground probe (`PlayerController.CategorizeGround` -> `TryFindGround(pos, 4*scale, 2*scale)`, decompiled with
  `ilspycmd -t Sandbox.PlayerController`) only reaches 2 u below the feet, so it never fell into range. Fixed 2026-12-02 by
  spawning 1 u over the floor (`AnimTest.Spawn`). Once past setup the scenarios showed 7 FAILs: every strike's peak runs two
  frames at hand ~24 m/s / chest ~1230 deg/s against the suite's 22 m/s / 1200 deg/s ceilings (a bell peak from the
  2026-11-30 `retime_strikes`, not a one-frame snap), and looking sideways twists the chest 68 deg (max 65). (2026-12-02)
- [player] - Keeping the model's facing through a move without touching the root or camera: hold the body tracker
  (`PlayerMovement.TickBodyYaw`) while the move's broadcast window runs on that peer; the look keeps counting, so the body turns
  the right way afterwards. Used by the Acrobatic Shot (the dodge leap it was built for was removed 2026-12-03). (2026-11-25)
- [player] - Engine walk mode (`MoveModeWalk`, decompiled with `ilspycmd -t Sandbox.Movement.MoveModeWalk` on
  `sbox/bin/managed/Sandbox.Engine.dll`): on the ground `AddVelocity` keeps only the HORIZONTAL velocity, runs friction +
  accelerate toward the wish on it, then lays it on the slope plane; `PlayerController.InputMove` rewrites `WishVelocity`
  every fixed update and `UpDirection` / `TraceMovement` are internal. So a velocity added to the body is fought by the
  friction every step: the steep-slope slide (`PlayerMovement.SteepSlope.cs`) moves the body POSITION along the slope
  instead (box sweep lifted radius x tan(slope) clear of the face), which also keeps it grounded = never a fall. Measured: a
  fixed 5 m/s slide netted walk -0.6 on 47 deg but walk +0.33 on 58 deg (the walk mode's step-up gives back ~1 m/s of the
  slide when pushing uphill on steep faces); carrying last step's shortfall into the next step made every angle -0.6 / +0.7.
  The lifted sweep tunnels through a floor the slope runs into (fell 700 m at a 58 deg crease) - a centre ray clamps it.
  Jump gating in `PreInput` alone misses: the fixed tick takes the press first, so undo it in `OnJumped` too. (2026-12-02)
- [player] - Player fall damage exists since 2026-12-02 (`PlayerMovement.FallDamage.cs` measures, `PlayerVitals.FallDamage.cs`
  tunes + the host applies; AGENTS *Player fall damage*). The prefab Rigidbody's `EnableImpactDamage` still goes nowhere (no
  `IDamageable` on the pawn) - fall damage does not use it. (2026-12-02)
- [player] - `PlayerController.IEvents.OnLanded`'s `impactVelocity` arrives as **0,0,0** on our pawn (a 10 m teleport drop: distance
  400 right, impact and body velocity both zero at the callback). Anything that needs the landing speed must keep the last
  airborne step's `Rigidbody.Velocity` itself (`TickFallVelocityTrack`). `TryGrappleLandingSkip` also reads that impact. (2026-12-02)
- [player] - The airborne pawn still gains about one tick of gravity per physics step with `Rigidbody.Gravity` off: a
  flight mode that re-reads `body.Velocity` each tick drifts (drag suit settled at 16.7 m/s instead of 10, idle hoverboard
  sank 0.25 m/s). Carry the mode's own velocity between ticks and hold a target height when idle; pre-cancelling the
  gravity overshot to +0.2 m/s (`PlayerMovement.WingsuitLevels.cs`). The glide re-reads `body.Velocity` too, so a wingsuit
  climb really costs about (1 + climb cost scale) x g x sin(pitch), plus ~0.17 x speed of drag (rigidbody linear damping 0.1,
  base drag, nose-up bleed) - size anything that must out-climb it (powered thrust 55 m/s²) on that, not on the coded cost.
  Level flight and dives top out at ~87.5 m/s in practice (coded max 120); the 50° powered climb passed it (92). (2026-11-24)

- [player] - Where a blocked swing meets the guard cannot come from the host's arc share: the host's block test catches the
  swing's pivot -> tip line on its first tick (0.02-0.09 of the arc in `block_demo`, at 0.55 and 1.0 reach alike), and the
  strike clips cross the arc in 0.30 s (`STRIKE_SWOOP_S`) against a 0.2 s release. Freezing at "strike start + share x 0.30 s"
  stopped the club on its cocked pose, a hand short of the guard. What worked: record the rendered weapon every strike frame
  and stop on the frame it touches / passes closest to the defender's rendered weapon (`SwordDeflectPose`, film 2026-11-25:
  the clubs stop 2.5-3.6 u apart on side swings). (2026-11-25)
- [player] - Sword tip speed through a swing, measured offline from the baked clips (Blender, `blade_tip` per frame): the
  wind-up clips put ~78 % of a lateral draw (R 3.2 m, L 3.0 m, overhead 4.5 m of tip travel) in the waist -> wind half,
  so the old clip-time ease-out threw the tip out of the carry at ~22 m/s for 0.1 s and then crawled - faster than the
  strike, whose path runs ~8.5 m/s (with a 1-frame 17 m/s step every few frames from rounding the 1.67-frame key spacing)
  after a 31-62 m/s entry burst. A draw that reads as weight has to ease over tip distance, not clip time:
  `SwordWindArc` + `data/sword_wind_arc.json` (`create_sword_anims.py -- windarc`). (2026-11-25)
- [player] - `SwordWindArc` caches the table in statics, which survive hotload and play restarts: after P11 re-exported the
  wind-up clips the editor still eased over the old table (R wind frame 0.791 vs the new 0.633). After a re-export of
  `Sword_Cocked_*`, run `Survival.SwordWindArc.ForceReload()` in run_csharp or restart the editor. (2026-11-26)
- [player] - The charged light (2026-11-28) moved the heavy's extra stamina from the light windup (0.6 s) to the heavy
  windup (0.9 s). The 0.75 s after-attack regen delay therefore ran out mid-hold, and combat_test's stamina cases came up
  ~3 short (20/s regen). Fix: `VitalsAuthority` treats `PlayerCombat.IsHoldingSwingForAuthority` like a raised guard and
  re-arms the delay each tick, so it counts from the let-go. (2026-11-28) Widened 2026-12-03 to the whole swing
  (`IsSwingInFlightForAuthority`): the delay ran from the click, so regen came back mid-swing.
- [player] - "Spear heavies trigger automatically" (2026-12-03): no spear code - a swing held to the heavy windup with a bar
  under the heavy's extra cost was let go as a charged light (owner `TickOwnerHeavyHold` + host `ServerMeleeAttackRuntime`),
  and the prefab's sprint at 10/s kept the bar that low. Now it keeps charging until release. Saving `basicplayer.prefab`
  during play also removed the live pawn again (see the prefab-recompile entry).
- [player] - testscene1 overrides the melee class JSON (2026-12-03): its `MeleeWeaponTimingLibrary` carries its own class rows
  (stamina costs included; no fist row, so fist reads the JSON), and an editor scene with unsaved changes ignores edits
  to the .scene file on disk. Change tuning there in the open editor scene (`Editor.SceneEditorSession.Active.Scene` in
  run_csharp, play stopped) AND in the file; `GetPrimaryAttackStaminaCost()` on the live pawn shows which value won.
- [player] - "Stamina hangs after sprinting" (2026-12-03) was testscene1's `VitalsAuthority` serializing a stale
  `StaminaRegenDelaySeconds` 3 over the code default; scene values win over defaults, so check the scene before the code.
- [player] - combat_test is unreliable while the editor stalls (other sessions hotloading / recompiling assets: 100-600 ms
  frames): a frame longer than the 0.2 s release jumps `ServerMeleeAttackRuntime.Tick` straight to the release end, which
  closes the swing without sweeping the rest of the arc, so heavy / chamber / interrupt / turn cases read "dealt 0" at
  random. Check `[Perf] frame spike` lines before treating a timing FAIL as a regression; failures that move between runs
  are stalls. (2026-11-25)
- [player] - The human rig does support shoulder motion: `clavicle_R` / `clavicle_L` (sternum -> shoulder joint, 17 cm) are
  real bones no sword clip animated, and the arm / forearm twist bones are driven by the model's AnimConstraints
  (`human_animconstraintlist.vmdl_prefab`), so clips only key upper arm / forearm / hand. Rotating the clavicle about the
  chest's up axis protracts the shoulder (~6 cm forward at 20 deg). `create_sword_anims.py` `["shoulder", fwd, up]` op
  (`shoulder_girdle`: follows the fist like a scapula). Measure upper-arm roll against the clavicle as the spine carries it,
  not the turned one: against the turned clavicle the same arm read 83 -> 119 deg roll and broke the limit. (2026-11-25)
- [player] - Why the sword strikes looked like "the attack just goes further" (Mark 2026-11-25): the path solver maximises
  tip distance along the host line, so every PATH frame sat with the wrist at its deviation limit (blade 33 deg off the
  forearm from first frame to last: no lag, no snap), the clavicle never moved, and the overhead never got the elbow past
  120 deg. A soft wrist preference in the grip score is ignored there (reach wins); it has to be a hard band
  (`WRIST_BAND`). The visible tip still stops ~1.5 m from the shoulder while the one-handed hit sphere in front sits ~2.0 m
  out (reach 1.54 m from a pivot 0.42 m ahead): the host reached ~0.3 m past the blade - fixed the same day by pivoting
  the arcs over the body (`MeleeAttackPivotForwardShare` 0). (2026-11-25)
- [player] - Strike PATH frames solved one by one at the edge of reach flip between arm placements for the same smooth tip
  track (elbow 150 <-> 170 every other 60 fps frame, there since the path solver existed). Backing 2.5 cm inside the edge
  and carrying the previous frame's elbow direction as the hint both changed nothing (one feasible root per frame); a
  1/4-1/2-1/4 per-bone filter over consecutive PATH keys at bake time (`smooth_path_keys`) fixed it. (2026-11-25)
- [player] - A swing that opens like a spiral from behind the shoulder needs the hit pivot over the body: from the old
  pivot 0.42 m in front of the chest any tip behind the shoulder is already ~full reach away (a 1 m blade on a bent arm
  cannot put its tip closer), so a spiral there barely spirals. `MeleeAttackPivotForwardShare` 0 + spiral start 0.62 x
  reach lets the solved clip sit on the start spheres; the far end of a 270 deg forehand (arm across the chest) stays
  ~0.12-0.16 m inside the spheres. The hand-placed backhand entry (`ENTRY_L`, upper-arm roll flipping +80 -> -82) is gone
  with the old 150 deg path. (2026-11-25)
- [player] - The grip solver's elbow hint (`hint_score * 2.5`) is too weak to pick a pose's arm: with the fist and blade fixed
  the wrist cone leaves ~2 elbow placements and roll / pronation costs choose, so the backhand cock kept its elbow at face
  height (armpit ~150 deg) whatever the hint. `["elbow_pull", 30]` (hint weight) put it across the chest at shoulder height
  (armpit 96) inside every limit. Path frames had their hints pointing the elbow DOWN onto the torso - Mark's "armpit angle
  and elbow angle to torso" complaint; they now hint up / out with pull 8. (2026-11-26)
- [player] - Solving the arm so a blade tip lands on a geometric hit arc is what made the strikes unnatural (Mark 2026-11-27,
  "do you know anatomy?"): at the top of the overhead the fist sat dead centre in front of the face, and the arc ran left of
  the head while the club came over the right shoulder (measured in play: the held renderer's model-bounds ends in pawn space
  while `swing_demo 0.1 1 3` plays, polled by `run_csharp` from Python with `Tools/sbox_film.py`'s `Mcp`). The backhand and the
  overhead are now authored by joint angles (`["arm", ...]`, `solve_arm`) and the host follows the clip (see [combat]). (2026-11-27)
- [player] - Strike smoothness (Mark 2026-11-28: "the left/right attacks arent smooth anymore"): six key poses blended
  piecewise put a corner at every key, and the tip-solved forehand jittered because each frame was solved alone. Fix:
  the strikes are tables of joint angles (`CHAINS`), each column a monotone cubic (PCHIP) sampled once per 60 fps frame.
  Judge it by the tip's per-frame step sizes - they should form one bell; a dip means several joints hit an extremum at
  the same key (elbow extension ending exactly where the forearm roll starts), so stagger those keys or add one.
  The scratch harness printed fist / blade / tip azimuth-height-radius per frame for a 24 u club and a 40 u sword. (2026-11-28)
- [player] - A hammer grip keeps the blade on a 40-95 deg cone about the forearm: wrist flexion / extension only rolls the
  blade about its own axis, so the blade's direction comes from radial / ulnar deviation (`cock`) and forearm roll alone.
  A natural forehand is therefore palm-up with the blade LAGGING ~45 deg behind the hand through the front (the knuckle
  edge leads), and the wrap to the far side needs the forearm to roll over - which lifts the tip unless the hand sinks
  at the same time. Describing each key as upper-arm / forearm / blade directions and inverting them to the six angles
  (scratch `fit.py`) is quick, but a near-straight elbow leaves the humeral / pronation split free: set the humeral
  rotation by hand there or the pronation lands 100 deg outside human range. (2026-11-28)
- [player] - Third pass on the strikes (Mark 2026-11-28: "not really even acceptable"). What was wrong and what fixed it:
  the overhead's cock had the upper arm at 158 deg (a back scratch) - an axe-chop cock (elbow forward-right at face height,
  fist by the ear, elev 111) reads natural; the forehand's follow-through tucked the elbow into the ribs and folded the
  forearm across the stomach (elev 58, azim 138, flex 45) - keep the arm long (flex <= 20, azim <= 114) and let the hand
  sink instead; the backhand held the club palm-down with the blade level behind the neck and snapped the wrist 95 -> 40 -
  hold it with the item grip (cock ~72, pronation ~0, humeral -70 so the forearm folds in across the chest) and let the
  shoulder and elbow do the work. Mark's `overhead path` reference disc (testscene1, deleted 2026-11-30 when the path was done) fixed the overhead's shape: a near-full circle
  about the chest. To get past the bottom the arm must roll in ~150 deg (humeral -35 -> -70, pronation -38 -> +81) while it
  swings across: with a hammer grip the blade sits >= 40 deg off the forearm, so it goes round the forearm on a cone and
  passes ~15-20 u left of the hand, then points back at the left hip. World-space direction keys + the chest's twist / lean
  inverted to joint angles (scratch `fit.py`) made each pass a 6 s Blender run. (2026-11-28)
- [player] - Posing an arm by aiming the upper arm, the forearm and the blade (three directions) flips the forearm roll by
  ~200 deg between keys whenever the elbow is near straight: the hinge (upper x forearm) is undefined there, so the "neutral
  thumb" swaps sides. True forward kinematics - upper-arm direction, humeral rotation carried along the shortest swing from
  straight forward, elbow flex, pronation, wrist cock - keeps every angle continuous. With humeral rotation 0 the forearm folds
  UP on an arm raised in front and BACK on an arm raised overhead, which is the natural overhead cock; raising the arm out to
  the side (abduction) instead needs ~150 deg of external rotation for the same pose. (2026-11-27)
- [player] - The grip solver's `roll` / `pronation` measures (swing-twist against the item pose) blow up for an arm raised
  overhead: near a 180 deg swing the twist part is ill-defined, so a natural overhead cock read roll 148. `solve_arm` reports
  its own angles and the limits are kept by authoring (humeral -30..30, pronation 0..100, cock 38..95); the blade / arm /
  elbow clearance checks still run on every frame and blend. (2026-11-27)
- [player] - The strike "bumps" (Mark 2026-11-30) had two causes. (1) PCHIP gives each joint column a zero slope wherever
  it turns, so the tip slowed at nearly every key (forehand 36 -> 32 -> 36 -> 31 -> 40 m/s, overhead 35 -> 16 m/s over the
  top and 60 -> 15 at the bottom); staggering keys only moves the dips. Retiming the baked frames along the chain's own path
  so the 32 u tip's travel follows one beta bell (`retime_strikes`, shape from the authored timing's mean / spread, floored
  at 2 with the mean kept) removed them and changed no pose. (2) In-engine probe (`run_csharp` sampling the held prop's
  `HeldModelFit` head + edge in pawn space every frame during `swing_demo 0.25 1 0 axe_stone`): every strike started with a
  10-20 u jump in ~0.016 s - a tapped light fires ~85 % drawn while the strike clip starts on the cocked frame, and the
  stock Idle -> Attack cut is 0.04 s. `ATTACK_ENTRY_BLEND_SECONDS` 0.1 in `make_human_sword_assets.py`. (2026-11-30)
- [player] - Axe edge = `hold_R` local +X (knuckles) in engine exactly as in Blender (probe above): the backhand's edge
  leads ~0.9 (cos to the head's travel) from the cocked pose to the end; the forehand's forearm roll-over started before
  contact, so the edge was only 0.3-0.5 in front of the body (a tree hit with the flat) and -0.65 through the held
  follow-through. `HeldModelFit` picks the side of the head furthest from the haft as the edge, right for stone / reforged
  axes. Pronation alone cannot keep the edge leading into the wrap: easing the late roll lifted the follow-through tip
  32 -> 57 u. Holding the roll to 0.25 s (-65 / -50 / -50, cock 55 at 0.21) and rolling after took the worst lead from
  az 60 to -15 from 0.27 to 0.79 (follow-through -0.59 -> -0.25) with the end pose unchanged; a scratch grid over the
  pronation / cock keys with `pose_metrics` + `violations` per frame found it in two Blender runs. (2026-11-30)
- [player] - A clip key reached by `smooth` and left by `smooth` is a dead stop: the strike settles (follow-through ->
  settle pose -> waist) stopped on the settle pose and whipped on (overhead 46 -> 12 -> 46 m/s). `in` into the middle key and
  `out` from it pass through it as one bell (forehand / overhead); the backhand's per-bone slerps turn sharply there
  (12 -> 45 m/s), so it keeps smooth / smooth. (2026-11-30)
- [combat] - Side windup scales move the timed chamber (2026-12-03): the timed rule needs the mirrored swing's release within `ChamberToleranceSeconds` of the contact, so a 0.54 s left tap chambers a right swing when tapped 0.465-0.615 s before contact (it was 0.525-0.675 at 0.6 s), leaving only a 0.065 s gap above the 0.4 s tap window. `combat_test`'s early-tap case reads that gap from the live numbers. Also: testscene1's `MeleeWeaponTimingLibrary` rows win over the JSON and an editor save rewrites them from the open copy, so new timing keys go in with `set_component` on the open scene AND the file.
- [combat] - With damage volumes on (`combat_volumes damage 1` + `swing_demo 0.12 1 0 axe_reforged`) the host's sweep ran
  up to 94 u (2.3 m) / 0.14 s ahead of the visible axe: `sword_strike_blade.json` rows were evenly spaced in tip travel
  from the 135 deg shoulder line and swept linearly over the 0.2 s release, while the clip played a 0.30 s swoop that
  started by unwinding behind the head (forehand reached 135 deg 0.14 s in). Fix: the swoop = the 0.2 s release
  (`STRIKE_SWOOP_S`, chain keys kept as the path's shape over `CHAIN_S` 0.30), rows evenly spaced in clip time with
  `fromSeconds` / `swoopSeconds`, the host maps its release time through `SwordStrikeBlade.TryReleaseProgress`; Blender
  probe gap 0-4 u per 60 fps frame. The retime bell is solved so the tip is in front of the chest 0.115 s in, where
  the old sweep put contact, and combat_test stayed 170/170. (2026-11-30)
- [combat] - Swing pitch follow (T-048, 2026-12-02): a committed swing's pitch = the click's cursor-aligned pitch + the
  synced `EyeAngles` pitch change since the click, rate-capped (`MeleeSwingPitchFollowDegreesPerSecond` 180) and frozen
  at the release end (`PlayerCombat.AdvanceSwingPitchFollow`). Following the eye DELTA (not the absolute pitch) keeps the
  owner's cursor-aligned start and makes host / replays agree. A mid-run combat_test with 19 heavy / chamber FAILs was not
  this: a debug log showed the test pawns' eye pitch never moved; a clean rerun was 180/180. Other sessions' hotloads during
  the suite are the suspect (one hotload landed 2 s before a chamber FAIL).
- [combat] - The forehand's "bump in the middle" (Mark 2026-11-30, damage volumes on) was the SWING PITCH, not the clip:
  `GetMeleeCursorAlignedPitchDegrees` gives ~-10 deg standing still in third person (camera pitch 0; the crosshair ray
  meets the reach sphere above the shoulder pivot), and the host tilts the whole sweep by it about the pivot (height 54):
  what is in front rises ~8 u, the sides drop ~5 u. A level clip (60-62 u, my first fix) was swept 55 -> 68 -> 32; the
  backhand slopes down by itself so its sweep comes out straight. The offline model (table row -> tilt about the pivot)
  reproduced the measured sweep exactly. Fix: forehand rows 2-6 refitted as the backhand's mirror (coordinate descent,
  cost = mirrored backhand tip height at 32 / 48 u + any climb at 0 / -10 / -15 deg pitch + edge lead + `violations`),
  7 min of Blender. Real pawn after: forehand 69 -> 40 climbing back 0.3, backhand 64 -> 46 climbing back 0, sweep 3 u
  mean from the visible blade. Past ~-15 deg of aim both swings get a 5-9 u hump back. Do not judge this from `swing_demo`
  (its clone swings at pitch 0); use `swing_path_watch 1` on the real pawn. Reading the held weapon inside the swing tick
  gives LAST frame's placement (PlayerAnimation places it pre-render): pair it with the previous sample. (2026-11-30)
- [player] - Why the backhand looked clean and the forehand did not (Mark 2026-11-30 "is it the bones"): one right arm.
  Opening it away from the body the HAND carries the backhand (45 % of the tip's travel, hand height 54 -> 49, blade
  turns 70 deg against the arm). Closing it across the chest the hand ran out of reach halfway, parked in front of the
  left chest and sank 24 u while the forearm roll (and humeral rotation, which reads as the same roll on a straight
  arm) swung the blade 170 deg through the rest - the sweep folded like a fan about a point. Fix: chest twist 46 deg
  (was 18) so the hand keeps travelling, rows fitted to the MIRRORED backhand's fist path + blade direction matched by
  tip azimuth, pronation / humeral pinned from contact to the end, torso columns set by hand (free, the descent zigzagged
  lean 11 -> -4 -> 15). Numbers to compare two cuts from `sword_strike_blade.json`: fist path / tip path, fist height
  range, unwrapped blade-yaw-minus-fist-yaw turn. The mirror also copies the backhand's reach (front ~50 u for a 36 u
  blade, old forehand 56): watch AI spacing. (2026-11-30)
- [combat] - combat_test single failures that move to a different case each run are editor stalls, not regressions: grep
  the engine log for the FAIL line and look one line up - "[Perf] frame spike 1600-2000 ms" / "ToolsStallMonitor: Stall
  detected" sat right before every one (2026-11-30, ~1 stall per 100 s run; a run where it landed on a tolerant case
  passed 170/170). Also: a second suite in the same play session fails the special (cooldown), a suite run after a
  mid-play hotload fails punch cases, and case 5b now restores the defender's yaw (left turned 55-70 deg it made the
  next case latch the wrong side). (2026-11-30)
- [combat] - What ended the forehand "bump" for Mark (2026-11-30, "looks good"): the forehand's HOST rows are the
  backhand's blade mirrored (`HIT_MIRROR_OF = {"R": "L"}` in `create_sword_anims.py`), each row taking the mirrored pose
  at the azimuth the forehand's visible tip has at that row's time - identical sweep shape (0.3 u), 3 u mean / 8.5 u max
  from the visible blade, same front reach (52 u). Four refits of the forehand's own path (level, mirrored heights,
  hand-carried, no roll) each measured better and still read wrong to him; when a damage volume must LOOK like another,
  copy the volume and let the clip be close. (2026-11-30)

- [player] - The cultivator (T-016): a non-melee tool is never drawn in the hand - `PlayerAnimation` builds the held model only for melee items (and the pickaxe its own), so a `heldModel` on a `Sow` / `Till` profile changes nothing (tried, then removed). One click's seeds are checked one by one on the host: `FarmPlant` registers in `OnEnabled`, so a seed planted earlier in the same loop already counts for the next one's 0.3 m spacing. Driving it in a test: aim at the plant's `BoxCollider` centre (`PointToWorld( Center )`) from the camera and re-aim a few frames, since the third-person camera moves after `EyeAngles` changes - aiming at a radish's base hits the soil 10 u away. `Code/Player/ToolCultivator.cs`, `Code/Farming/FarmingAuthority.cs`. (2026-11-30)

## [vfx]

- [vfx] - A translucent (alpha-blended, no depth write) surface in the world gets the grass drawn OVER it: the ring gate's
  liquid sheet showed vivid grass blades from behind the gate. Opaque + alpha test (`clip`) with a `Depth` mode, writing
  depth, fixed it. `shaders/hub_portal_surface.shader` (2026-11-30)
- [vfx] - Soft see-through effects (smoke) are engine particle sprites driven by hand: one `ParticleEffect` with Apply
  Color / Alpha / Shape / Rotation off, no emitter, `Emit` N particles once and write `Position` / `Size` (Vector3, units)
  / `Color` / `Alpha` / `Angles.roll` every frame; a `ParticleSpriteRenderer` (Point filter, Lighting on, DepthFeather,
  ByDistance sort) draws them. The opaque faceted blob meshes it replaced read as stacked rocks. `Code/Props/SmokeColumn.cs`,
  sprite from `Tools/small_textures/make_smoke_puff.py`. (2026-11-24)
- [vfx] - Lit particle sprites come out ~2-4x brighter than their colour in full sun (strongest with the sun behind the
  camera): smoke albedo 0.1 at the foot -> 0.45 at the top reads mid grey; the old blob tints (0.22 -> 0.8) went white.
  At night the same sprites go dark on their own, no glow. (2026-11-24)
- [vfx] - A puff column beads into separate balls when the puffs climb fastest at the foot: ease the climb gently
  (1 - (1 - t)^1.25), swell early (t^0.6) and draw the sprite square ~1.25x the puff (the smoke fills ~80 % of it). (2026-11-24)
- [vfx] - Smoke "clipping" through tree crowns is the classic billboard problem: a puff is one FLAT camera-facing quad
  (up to ~14 m: 11 m top x 1.25 fill), depth-tested per pixel against the elm canopy, which is alpha-tested and writes
  depth (`pixel_lit` `clip()`, so the leaves are not the bug). Where the column rises past or leans into a crown, part
  of the plane is behind leaves and part in front, so the leaves cut hard leaf-shaped notches into what should read as
  a soft volume, and puffs blink out as they slide behind. `DepthFeather` does not cover it: the engine fades alpha by
  `clamp(|scene pos - sprite pixel| / feather)` (`sbox/core/shaders/sprite/sprite_ps.shader` ~l.479), and at 1.5 m
  over a 14 m quad against noisy leaf depth that only adds speckled leaf-shaped holes. Fixes, cheapest first: (1) a
  feather on the order of the puff radius (one value per renderer, so ~3-5 m for this column) so a puff fades smoothly
  into whatever is close behind it; (2) keep the quads out of the canopy - small puffs / little lean below crown
  height, full swell only above it; (3) a custom sprite shader with spherical-billboard soft particles (fade by how
  much of a sphere around the puff lies in front of the scene depth - Umenhoffer 2005, NVIDIA "Soft Particles" 2007),
  which removes both the plane cut and the holes. Never make the leaves translucent to "fix" it (see the grass row
  above). Researched from the shader + screenshots, not yet applied. `Code/Props/SmokeColumn.cs` (2026-11-30)
- [vfx] - Anything drawn by a camera command list at BeforePostProcess (the far-tree ring, after the fog pass) comes AFTER
  every translucent, and translucents write no depth: the ring's trees behind a smoke column were painted straight over the
  smoke, crisp and unsmoked, while the ground around them was veiled (Mark 2026-12-15: "TOO clearly through it like i have
  some ir vision" - only from a distance, where the trees behind are ring trees, past Tree Objects Range 330 m). Fixed by
  handing the ring the live puffs (GpuBuffer `RingSmokeData`) and screening a ring pixel out by the puffs' coverage in
  front of it (`pixel_lit` `RingSmokeTransmittance`, TreeFade dither). The same applies to any new translucent effect
  that must cover the ring. Also measured offline (time-averaged coverage of the column's centre line, 48 puffs, 100 m):
  sprite core alpha 0.8 x Opacity 0.8 x `(1-t)^1.3` peaked at 0.76 - a third of the world showed through the thickest
  part; a solid sprite core + Opacity 1 + `(1-t)` gives ~0.93 from 30 to 70 m and still thins to nothing at the top.
  Not yet verified in the editor. `Code/Props/SmokeColumn.cs`, `TerrainWorldManager.FarSmoke.cs` (2026-12-15)
- [vfx] - Combat sparks are coloured by outcome: the host picks a `CombatSparkKind` in `ServerApplyBlockOutcome` and sends it in the spark RPC, because `IsRiposteSwing` on a peer is a synced flag that can clear (a block ends the swing) before the RPC lands. Each spark carries its own colour in `MeleeSwingVfx` (one shared `SparkColor` would recolour bursts still fading). `PlayerCombat.SwingVfx.cs`. (2026-11-25)
- [vfx] - Fire is layered flame sprites, not geometry (Mark 2026-11-30: one kind of teardrop tongue "looks really bad", copy Valheim's layers): `FireFlames` drives glow / core / bulk / licks / embers / smoke as separate unlit, point-filtered `ParticleSpriteRenderer`s by hand like the smoke column, from flipbooks in `materials/environment/shared/fire/`. A sprite renderer plays a multi-frame `Sprite` on one clock for all its particles and ignores `Particle.Frame` (it is a frame counter the effect writes), so per-flame flipbooks are one renderer per frame with the off-frame copies at size 0. `Components.Create<T>()` runs `OnEnabled` at once: properties set after it are too late for anything built there (every small fire first came up with the default 3 cores spread over a 45 cm bed - side-by-side spikes); create it disabled, set, enable. An eased smoke climb parks the puffs at the top as a cloud; a steady one keeps a column. Put its effect object under the scene, not the owner: a scaled parent (arrow visual, torch stick, lantern box) would stretch the sprites. Tongues that climb `t^0.85` and fade slowly drift apart into floating wisps; `t^1.2` with an alpha of `(1-t)^1.1` keeps the body of the fire at its base. A moving source (an arrow at ~18 m/s) needs Follow 0.9 - at 0.75 the tongues strung out along the whole shaft. Additive flames read faint in full sun and right at night. A solid lantern box hid its own glow: an open cage of posts shows the flame. `Code/Environment/FireFlames.cs`. (2026-11-30)

- [vfx][audio] - The bee buzz loops (`Tools/bee_sounds/generate_bee_sounds.py`) carry a RIFF `smpl` loop chunk over the whole 4 s clip, and `BeeBuzzLoop` (`Code/Environment/WildBeehive.cs`) sets its own volume falloff with the `.sound` events' `DistanceAttenuation` off. Whether s&box honours the `smpl` loop, and whether `SoundHandle.IsValid` turns false when a clip ends (the restart fallback relies on it), was not verified - no editor here. The bee swarm reuses the smoke column's hand-written particles (`BeeSwarm.cs`); also unverified in the editor. (2026-12-15)
## [items]

- [items] - There is no one item catalog: "every item" is the union of resources.json, food_items.json,
  equipment_profiles.json, crafting outputs + ingredients and augment_definitions.json (318 ids on 2026-11-30; each file
  alone misses dozens - 26 equipment ids and 84 crafted ids are in no resources.json row). Nothing carries a category, so
  `DevItemList` groups by data (equipment profile / ammo / stack of 1 = gear). item_world_models.json also has ids that
  are models only (arrow_iron, arrow_poison ...), not items. (2026-11-30)
- [items] - Recipe discovery (2026-11-30): what a player has ever held is taken from an inventory / hotbar / equipment scan
  on their change events (only the pawn whose `PlayerController` is enabled, so combat_test / inventory_test clones never
  teach the host's player), not from the pickup notice, which misses chest drags and cursor moves. Groups and defaults are
  `Assets/data/recipe_discovery.json`; history + awards in `2Tgames/players/<steamid>/recipes.json` (`RecipeKnowledge`).
  Verified in play: wood revealed the 36-piece primitive group, a 22-recipe award showed one banner plus "21 more recipes
  unlocked", and the host refused an unknown craft / placement / augment until Show all recipes was on. (2026-11-30)

- [items] - Per-stack data (wear, crafter, tier) is passed field by field through ~100 call sites in 20 files, so a new
  per-item fact is cheapest in the id itself: `headdress#5` (`ItemVariants`). `ResourceCatalog.NormalizeResourceId` leaves
  the suffix alone (stored ids keep it), and only the catalog lookups strip it (`ResourceCatalog.BaseId`). Feathers on the
  headdress ride this way through bag, cursor, paperdoll, world drop and back; inventory_test 20/20. (2026-11-29)
- [items] - Item icons are renders of the items' own models since 2026-12-10 (`Blender/scripts/create_item_icons.py`, 256 px, written to
  each item's data `icon` path, so no code or JSON changed except the stone's .jpg -> .png). In the build icons' engine frame
  (engine = (-y, x, z) of the reimported OBJ) a held item's handle runs along engine Y, not X as the item README says for the
  generator frame, so the script takes the longer level axis as the handle and the end away from the origin as the head. Models
  without a `.blend` (29, the approved studies) render fine this way because it reads the vmdl's mesh file, not the .blend.
  The red field mushroom was one flat red (forage palette) then, not a missing texture; since 2026-12-15 it has its own texture
  (`Tools/item_models/field_mushrooms.py`) and its icon wants re-rendering. (2026-12-10)
- [items] - An item model the generator must not move: a builder that returns its mesh without `ground()` keeps its own
  origin (`generate_item_models.py` never re-centres), which is how the headdress feathers are authored in the band's frame
  and drawn with no transform. A helper two items share needs its own fixed-seed rng, not the per-item one. (2026-11-29)
- [items] - Per-dropper pickup delay (2026-12-02): the dropper is kept host-only as the pawn's GameObject id, not the
  Connection - inventory_test's scripted pawns (and local split players) share the host connection, so a connection id
  could not tell them apart. Look + E pickup focuses drops from `WorldDroppedResourceRegistry` by view-ray angle, since
  settled drops have no collider (`PlayerHandHarvest.FindFocusedDrop`, `HostTryPickupDrop`).
- [items][harvest] - Harvest drops spinning and flipping on spawn (2026-12-15) had three causes, found by reading the code (not yet measured in the editor). (1) `ApplyScatterBurst` set `AngularVelocity` to ±40 per axis, and that is rad/s (as `FallingCrush` notes), so every burst single whirled at up to ~70 rad/s (~11 turns a second) - the main "spin around and flip about"; now a 1.5-5 rad/s roll over the toss. (2) Mark's guess, partly underground: only the origin was snapped, 3 u over the ground under the middle, so a turned or tilted model, a 2 m wood log on a slope, or a hand-picked plant with its pivot sunk (the old 0.1 m lift) started with part of its collider in the terrain; `HeldStackWorldDrop.RestOnSurface` now rests the collider's lowest point on the ground. (3) Drops collided with each other and with the local debris: a tree's burst of 80-u logs within 55 u spawned overlapping, and the clover crown's pieces flew apart through the wood dropped at the landing; `worlddrop` now ignores `worlddrop` and `debris` in Collision.config. The burst toss also no longer drives into an uphill slope (it runs along the surface normal).
- [items][player] - Carry weight limit (2026-12-15, read from the code, not yet run in the editor): the host and the owner both hold a pawn's slots (owner copies arrive by `RpcOwner*Sync`), so both can sum `CarryWeight` from the change events; third peers cannot, so the overweight state every peer needs (the shuffle anim) is one host-decided `[Sync(FromHost)]` bool, `PlayerMovement.IsOverweight`. Movement is owner-simulated, so the half speed, the jump / sprint / grapple gates and the stuck latch run on the owner from that flag; the 3/s drain copies the sprint / sneak pattern (owner preview debt, a start / stop report for the host's regen gate) because the host never sees a client's move keys. The own body's blend space is laid out in real m/s (walk_f 1.6, run_f 4.5), so a shuffle with no new clip is just the move parameters scaled down onto the walk ring (`OverweightAnimMoveScale`); the feet glide a little at 2.25 m/s. `PlayerMovement.CarryWeight.cs`.

- [items] - `resource_beehive` was removed outright when `resource_queenBee` replaced it (row, icon, world model; trees brief 2026-12-15). What an old save holding a `resource_beehive` stack does on load was not checked: the catalog no longer knows the id. (2026-12-15)
## [combat]

- [animation] - Keyed weapon moves instead of new clips (2026-12-02): posing the weapon on a `melee_arc_designs.json` row (fist on the hilt point, snap to the cocked pose, left hand sliding) read as a flat robotic fan with the hands off the pole (Mark rejected it; `PlayerAnimation.DesignPath.cs` deleted). What works: key the two HAND points + weapon direction per swing as a wind-up track and a strike track (`data/weapon_moves.json`, `Code/Combat/WeaponMoves.cs`), IK both arms onto them, lay the weapon through the solved fists, and let the host hit read the same strike track (`PlayerAnimation.WeaponMoves.cs`, `MeleeAttackPath`). The wind-up track is driven by the wind-up share so the weapon never waits in a pose. Hand points must stay within ~0.55 m of their shoulder or the fist falls short. The clip weapon transform must come from the ANIMATED fist (`ResolveHeldStickTransform`), not the bone as it stands (last frame's override feeds back), and an overridden arm must be re-solved every frame (overrides persist). `swing_demo` ends ~a windup after its last swing starts: film a fast weapon over 2 rounds (`swing_demo 0.1 2 0 <id>`), and restart play between two films or the second loses its camera.
- [animation] - Two-handed look without new clips (2026-12-02): left-arm IK alone onto the handle lets go at the cocked pose (the one-handed clips cock the weapon ~0.2-0.3 m past the left arm's reach). Drawing the right fist + weapon toward the left shoulder by the shortfall (cap 0.3 m, `PlayerAnimation.TwoHandGrip.cs`) keeps both hands on the greatclub through wind-up, cocked pose and follow-through; filmed with `swing_demo 0.1 1 0 greatclub_wood`. A bone override persists until rewritten: solving the right arm only while drawn in froze it at the first drawn pose, so it is solved every gripping frame.
- [tests] - Suites are ~85-105 s each (anim_test 84 s, combat_test 103 s); the long test rounds were console polling and reruns, not the suites. `python Tools/run_tests.py anim_test combat_test --clear <session id>` runs them back to back in one call, follows the editor log to each RESULT and clears the gate markers on ALL PASS. anim_test's standing "attack while looking sideways" failure was the 65 deg chest limit against a designed 68 deg pose (40 aim + 28 strike twist); limit is 70 since 2026-12-02, suite 28/28. (2026-12-02)
- [combat] - Weapon damage budget (2026-12-02): one-handed 1.5x heavy damage for 1.5x windup (0.6 / 0.9 s) is the same damage per windup second
  (58.3) as a light, so heavies never kill faster - their reward is stun and initiative; Mark wanted exactly that. Every class weapon is
  priced on it (58.3 x class windup, x1.15 short reach, x0.85 long; AGENTS *Clover Hills weapon set*). A class the testscene1
  `MeleeWeaponTimingLibrary` has no row for (`fist`) resolves from the JSON there, checked live. A per-weapon attack pattern is cheapest
  as a profile field read in `ResolveAttackTypeFromCursorDir` (`upAttack: stab`): every caller - owner, host, scav AI, tests - goes through it.
- [combat] - Last Oasis numbers (T-046, 2026-12-02). Sources read in a browser (fandom 402s automated fetches):
  Beat Stick damage 35, penetration 10, speed 110 (https://lastoasis.fandom.com/wiki/Beat_Stick); Bonespike Sword damage
  45, penetration 21, speed 110 (https://lastoasis.fandom.com/wiki/Bonespike_Sword, same in /wiki/Weapon_Comparisons).
  Base HP 100 is inferred: +3 HP per Health point (https://lastoasis.fandom.com/wiki/Attributes) and "10 points in health
  is 130hp" (https://steamcommunity.com/app/903950/discussions/0/3103512548363411367/). Not found anywhere: base stamina,
  attack stamina costs, weapon length, and what "speed 110" means in seconds - both weapons share it, so they share
  one timing row. Until T-046 every player melee weapon hit for the pawn's flat `MeleeWeaponBaseDamage` (10) and the
  profile `statModifiers.damage` was only a tooltip number; `PlayerCombat.GetMeleeWeaponBaseDamage` now reads it for
  players (entities keep their prefab value, so scavs holding `club_wood` still hit for 10).
- [combat] - Directional windups + small-weapon stun lock (2026-12-03). A per-side windup is a second per-swing scale beside
  the stagger's `WindupScale` (`ServerMeleeAttackRuntime.DirectionScale`, `PlayerCombat.DirectionTiming.cs`): windup-only
  (light, chained, heavy), may be under 1 (`WindupScale` is clamped >= 1 everywhere and also stretches the release, so the
  side scale could not ride in it). A replay is handed the host's finished windup and must not scale it again. The "stun
  lock" against daggers was never the stun length: hits land 0.85 s apart and the victim's staggered swing needs stun 0.3 +
  0.72 s, so it was cut every time; even a 0 s stun loses to the fist. What breaks the lock is not interrupting again
  (`lightStunProtectionSeconds` on the striker's class row, read in `HostTryStun`), not a shorter stun.
- [combat] - Priority stagger / initiative (2026-12-02, `PlayerCombat.Stagger.cs`). The slow is a per-swing windup
  scale decided where the host starts the swing (`ServerStartMeleeAttackAction` -> runtime `WindupScale`), not a
  change to the class row: the light AND the heavy windup of that swing must scale together, or (at the first x1.5 tuning; x1.2 / 2 s since Mark's retune the same day) a one-handed light
  (0.9 s) lands exactly on the unscaled heavy windup (0.9 s) and a held staggered swing turns heavy with no charge phase.
  The owner keeps its own copy of the scale per swing for the heavy turn and the morph floor. The flag is an until-time
  on each machine's own clock (the riposte window pattern), sent to the owner by RPC before the block's defence windows so
  the riposte after a resetting block is predicted at the class speed. `TestResetExchange` clears it, or every case after
  a landed hit would wind up slower.

- [combat] - Attack step / sticky combat (2026-12-01) was removed 2026-12-02 at Mark's request: no melee swing moves the pawn.
  Do not bring back a swing-driven velocity (step, lunge, sticky aim). (2026-12-02)

- [combat] - Designed attack paths (2026-11-28): every hit, guard test and the slash ribbon read one function,
  `MeleeAttackPath.EvaluateLocalBlade`, so a per-class authored path (`MeleeArcDesign`, `data/melee_arc_designs.json`) only had to
  be asked there before the clip table. Game code cannot write into the project, so the live designer (`WeaponDesign` in
  testscene1) saves through a delegate the editor assembly fills (`MeleeArcDesignCatalog.ProjectWriter`, same pattern as
  `BugReports.ProjectMirror`); the component reads the JSON at start, so play-mode edits survive without a scene save.
  `Object.MemberwiseClone` is not whitelisted (SB500). combat_test 179/179 with no design enabled.
- [combat] - "A punch doesn't stop a scav's attack" + "after a punch the player skates" (Mark 2026-11-28). The punch's
  victim reaction only went through `PlayerAnimation.ServerBeginHitReaction`, and a scav carries `PlayerCombat` +
  `EntityCombat` but no `PlayerAnimation`: a scav took the damage and nothing else. `ServerLandPunch` now staggers it the
  way `ApplyMeleeStunToVictim` does (`HostTryStun` + `HostOnStunned`). The skating: the punch clip is a
  `UseAnimGraph=false` sequence (~0.83 s) and nothing held the feet, so walking through it slid the frozen legs. The
  puncher is rooted instead (`PlayerCombat.IsPunchRootActive`, read in `PlayerMovement.PreInput` + the walk / run mute). (2026-11-28)

- [combat] - The cyan guard bar in the block debug volumes is the host's real physical-guard test (`MeleeGuardGeometry`), not
  a debug-only shape. It "rotated differently" from the sword because the overhead bar ran left -> right while the sword's
  hilt is on the right, and rise / switch lerped the two ends straight (blade shrinks, and side <-> overhead swings the bar
  the opposite way). Fix: every bar hilt -> tip, rest bar from REST_WAIST, transitions turn the blade about the hilt
  (`TurnBar`). Then Mark asked for the bars on the pose itself: all three guard bars and the rest bar are now constants
  mirrored from the `create_sword_anims.py` grip ops (fist x 39.37/40 - the rig metre is 39.37 u, the pawn metre 40 u;
  Blender (-Y, -X, Z) -> forward / right / up; tip = fist + blade dir x 1 m, the 40 u sword). (2026-11-25)
- [combat] - No model in the project carries hitboxes (no `ModelHitboxes` / `ManualHitbox` on any prefab), so the melee
  sweep's `UseHitboxes()` pass never finds a pawn and the fallback solid trace hits the pawn's **colliders**: the
  `PlayerController` capsule + box under `Colliders` and any solid collider on a held item (it resolves up to the root's
  `DamageReceiver`). The real hit volume of a swing is two capsules (tip and heel, last frame to this one, radius
  `MeleeHitVolumeThickness`, 2 u by default) plus the zero-thick pivot -> tip ray. Dev tools > combat debug draws all of it
  (`PlayerCombat.DebugVolumes.cs`, `combat_volumes`). (2026-11-25)
- [combat] - Inside a `Component`, `Transform` is the component's `GameTransform` property: pass `global::Transform.Zero`
  to the `DebugOverlay` overloads that take a transform (`Capsule`, `Box`, `Sphere`, `Line`, last bool = draw on top). (2026-11-25)
- [combat] - Feint is its own action since 2026-11-25 (`ControlActions` row `Feint`, MOUSE2 like Block): the owner feints on
  the Feint press (`PlayerCombat.cs` guard-button block, `OwnerTryFeint` -> `RpcHostFeint`); heavy morph is its own action
  too (`Morph`, MOUSE2), and a Morph press on a held heavy wins over a feint on the shared key. The host used to also feint a player's swing when its
  guard report arrived mid-windup (`HostAcceptBlockState`); that inference now lives only in `HostSubmitGuard`, the scav
  intake, so a player whose right click is no longer Feint does not feint by guarding. (2026-11-25)
- [combat] - The riposte window (the old counter window) lives on the same `PlayerCombat` for the owner prediction and the
  host intake. On the listen-server host's own pawn `BeginOwnerSwingTimeline` cleared it before the click reached
  `HostSubmitPlayerSwing`, so the host player's counter never got the faster windup; only a remote owner clears its
  predicted window now, the host intake consumes the real one (`PlayerCombat.Riposte.cs`, combat_test "the host's own
  click in the riposte window is a riposte"). Any other owner-predicted window shared with the host has the same trap. (2026-11-25)

- [combat] - Why the timed chamber was "far too hard to land": the defender's release must start within +-0.075 s of the
  contact (release start + ~0.08 s), so with equal one-handed windups the press falls 0.005-0.155 s after the attacker's
  own click - before the red arrow can be read (vs a scav 0.10-0.25 s). The fix is a press window measured back from the
  contact (`PlayerCombat.ChamberWindow.cs`), not a wider tolerance. (2026-11-25)
- [combat] - A chambered blow's strike is held with a floor on the host swing runtime (`HoldStrikeUntil`, re-applied in
  `Tick` after the heavy-hold rules, which would otherwise reset `_windup`) plus an owner RPC that moves the cocked pose's
  strike (`RescheduleOwnerStrike`); peers need nothing, they strike on the host's strike cue. The host must also move its
  OWN copy of that pawn's strike clip: the host sweep samples the rendered blade (`MeleeBladeTip`), so a clip that struck on
  the old schedule had swung through before the delayed release opened and the blow never landed. (2026-11-25)
- [combat] - The timed parry (2026-11-25) needs no new timestamp: the host's `ServerBlockStartedAtSandbox` already carries
  a client's round-trip credit, so "press within activation + 0.15 s of the contact" is the same test for host and client
  (`PlayerCombat.ParryWindow.cs`). The client's arrow window then sits one trip LATER on the shared clock (it sees the blow
  a trip late, its press counts a trip early). Side effect: combat_test 5a's attacker guarding the riposte 0.15 s after
  its lockout lands in the window, so a quick reacting guard parries a riposte. (2026-11-25)
- [combat] - That parry rule was far too easy (Mark 2026-11-28: "i pretty much only hit parries"): any press up to rise +
  window = 0.30 s early parried, and the yellow arrow covered only the first half. The arrow hides at the attacker's
  RELEASE, 0.08 s (`ChamberContactLeadSeconds`) before the contact - a window measured back from the contact left the
  yellow 0.02 s on screen (combat_test: "cue Plain at the press, 0.047 s before the predicted contact"). So the window is
  the last `ParryWindowSeconds` (0.1 s) before the release (`ReleasedAtSandbox`), yellow = the same window, and a parry
  press covers its side without the guard rise (`MeleeBlockResolution.TryResolveCore`). (2026-11-28)
- [combat] - 0.1 s was still about half of Mark's blocks (2026-12-01); his read was "it processes during the damage phase,
  0.2 s, so the last 0.1 s is half" - the window is not in the release at all, it is the press time measured back from the
  attacker's release, but 0.1 s of a ~0.25 s reaction to the arrow is the same half. Now `ParryWindowSeconds` 0.02 (one
  frame at 60 fps; the yellow arrow shows for the same 0.02 s). The counter after a parry is a heavy decided in the swing
  runtime's constructor, the same way a special is (`isCounter`): no new branches for the heavy rules, and the owner must
  drop `_ownerSwingHolding` and report the release at once or its timeline hangs as a held heavy
  (`PlayerCombat.TryFirePrimaryAttack`, `PlayerCombat.ParryWindow.cs`). (2026-12-01)

- [combat] - "Holding block but it doesn't block" (Rumple, 2026-11-25) was no timer: a blocked blow ran `HostBreakGuard` ->
  `ConsumeAuthoritativeMeleeBlock`, which needs a release and fresh press. Now `HostLowerGuardAfterBlock` (PlayerCombat.Block.cs)
  drops it for `GuardRecoveryAfterBlockSeconds` (0.5 s, light or heavy; parry 0) and a held guard re-rises by itself;
  the pose, shield and P13 debug shell need no change because they read `IsGuardShown` / `IsAuthoritativeMeleeBlocking`. A remote
  owner's stale "held" report must be cleared at the lowering or the host re-raises it from that report before the client's own
  drop arrives (flicker at ping > the recovery). Any new per-pawn window like this must also be cleared in
  `TestResetExchange`, or combat_test's next round raises a guard that stays down (3 false FAILs). (2026-11-25)

- [combat] - Heavy feint (2026-11-27): on the shared right click a Morph press always wins over Feint, so the heavy feint
  is "attack button up while Feint is still held" (`TickOwnerHeavyHold`, checked before the let-go), which sends the feint
  RPC before the release RPC; the host's `CanFeint` takes any `_heavyHolding` swing. A cancelled cocked pose used to cut to
  the waist in one 0.125 s `sword_pose` blend; it now runs `sword_wind` back down to 0 on the same clip (the wind clips
  start on REST_WAIST), then switches to Rest unseen (`PlayerAnimation.StartSwordLower`). (2026-11-27)
- [combat] - A morph across the face takes 0.25 s to arrive (Swap_Mid hold 0.125 + a 0.125 blend) but the strike was
  allowed at the 0.15 s settle, and the Idle -> Attack transition is only 0.04 s: the strike clip popped in from the
  half-way pose. The settle is now max(settle, `PlayerAnimation.MorphTravelSeconds`) on owner and host. (2026-11-27)
- [combat] - combat_test round 1 sets `contactDelay`, which the interrupt and every chamber case time their clicks from: one
  missed first swing (a 1.4-2 s editor frame spike swallowing the 0.2 s release) fails ~14 cases at once. Read the first
  FAIL, not the count. (2026-11-27)
- [combat] - After regenerating `sword_strike_blade.json` / `sword_wind_arc.json` in a running editor, the static tables stay the OLD ones (the `_loaded` flag survives hotload and play restarts): combat_test then fails the new clip's cases ("0 rows for the stab"). Run `tuning_reload` (or restart the editor) before the suite. The same run's "correct guard blocks" cluster sat on a 686 ms frame spike and passed 173/173 on a fresh play session - an editor stall, not a regression (2026-12-02).
- [combat] - The cursor's down side (T-047's stab for sword / club) was removed the same day (Mark 2026-12-02: "It will only be
  left right up forever"): `SwingDirs.Down` and `allowDown` are gone, three sides for attack and guard. `MeleeAttackTypes.Stab` (3)
  stays only as the Wrist Blade's jab (`ResolveAttackTypeFromCursorDir` returns it for every side while the blades are out), with
  its clips in graph slots `sword_pose` 5 / `sword_attack` 3 and its host rows sampled from the baked clip
  (`create_sword_anims.strike_blade_rows_from_clip`). With no Down side the "any guard stops a jab from the front" rule is keyed on
  the contact's attack type: `ResolveIncomingSide` returns Up for a front jab and `MeleeBlockResolution` swaps Up for the guard's own
  side when the contact is a `Stab`. The parry counter (`_counter`) is still a heavy decided at the start. (2026-12-02)
- [combat] - combat_test failing ONLY in testscene1 on "a blocked heavy keeps the attacker's initiative" / "the block stun lasts the
  class time" (stun 0.25 s) was the scene, not the code: testscene1 has a `MeleeWeaponTimingLibrary` whose rows win over
  `melee_weapon_classes.json` (`MeleeWeaponClassCatalog.Resolve`: library first), and the stagger -> stun property rename left its
  `HitStunSeconds` / `HeavyHitStunSeconds` / `HeavyBlockStunSeconds` at the C# defaults when the scene was next saved. Restored
  in the scene text from the committed values. After renaming a timing property, re-enter the library rows too. (2026-12-02)
- [combat] - Feint through the whole windup (Mark 2026-12-02): the only thing that stopped a late feint was the 75 % cutoff on a
  TAPPED light (`FeintCutoffFraction`, owner `OwnerTryFeint` + host `CanFeint`); held and charging swings already feinted at any
  point, and `_ownerSwingHeavy` flips exactly at the heavy windup (the glint), which is when the shared right click becomes the
  Morph press. The cutoff is deleted; host `CanFeint` is just "still in the windup phase". Scavs feint through `HostSubmitGuard`,
  so a scav raising its guard late in its own windup now cancels that swing too. (2026-12-02)
- [player] - The human-rig grip solver (`create_sword_anims.solve_grip`) keeps the item grip (~75 degrees forearm -> blade) unless
  a pose passes a wrist angle, and only searches 25-110 degrees: a level blade pointing forward from the hip forces the forearm
  vertical and the elbow up and out ("chicken wing"). The lunge chamber needed wrist 30 AND the fist in front of the hip (with the
  fist behind it the elbow cannot sit behind a level forearm - out of the upper arm's reach). A wrist under 25 makes the search
  empty and `solve_grip` crashes unpacking None. A blade level along a fully extended arm (the thrust) and a club pointing
  at the ground after a chop both break the 95-degree forearm-twist limit whatever the fist / elbow: the thrust passes with
  the blade ~28 degrees up (elbow 113), the chop ends on the normal overhead's follow-through (`STRIKE_ENDS["O"]`; the solved `PATH_O_<last>` until 2026-11-27). A brute-force
  search over fist / blade / elbow in one Blender run (`apply_pose` + `pose_metrics` + `violations`) found these in minutes.
  `Blender/scripts/create_special_attack_anims.py`. (2026-11-25/26)
- [player] - A move that sets the pawn's flat velocity once per frame (PreInput) loses ~9 % of its distance to the
  controller's friction between frames (the sword lunge, removed 2026-12-01, covered 3.64 m of 4). Track the distance actually covered along the move
  and add `(curve distance - covered) x 12 / s` to the curve's speed, capped at 2x the average: 4.06 m
  (the attack step that reused it was removed 2026-12-02). (2026-11-26)
- [augments] - A new augment row (or an edited `effectScale`) is not seen by a running play session: `AugmentCatalog` keeps the
  JSON it loaded, and a missing field reads as its C# default (`EffectScale` 1), so Acrobatic Shot first rose 53 u (1x the jump)
  instead of 79 u. Run `tuning_reload augment_definitions` before testing an augment edit. (2026-12-02)
- [animation] - `sword_pose` / `sword_attack` are positions in `make_human_sword_assets.py` POSE_CLIPS / ATTACK_CLIPS, so taking a
  clip out of the middle renumbers every clip after it: deleting the lunge draw (6) moved on guard from 7 to 6, and
  `PlayerAnimation.SwordPose` has to move in the same change (`EntityCombat` and `anim_test` read the constants). The editor
  rebuilt the graph and the model while a play session was running. (2026-12-02)
- [player] - A move scheduled at a press but run later (the lunge dives ~1 s after Q) must take its direction when it starts:
  a press-time direction let the pawn turn in the wind-up and dive backwards ("moonwalk", Mark 2026-11-28). The dive now reads
  `BodyYawDegrees` on its first motion tick; the stab's hit already follows the body (`GetMeleeCombatBasisRotation` = press
  yaw + `GetSwingTurnDegrees`), so the two stay lined up (the lunge itself was removed 2026-12-01; the rule stands for any delayed move). (2026-11-28)
- [player] - A grapple surface hook kept only a world point, so nothing noticed its tree / rock / piece going away. The host now
  keeps the collider under the hook and checks it 5x/s (gone, inactive, or > 0.75 m off the hook point - a felled elm keeps its
  collider as the stump, so only the drift check catches it); teleports are caught on the movement driver as a position jump
  > 6 m past 2x velocity*dt, which covers every teleport path, and the driver's rope constraint must stand down until the
  host detach syncs back or it drags the pawn to the old anchor. Slack reel stops one unit outside the constraint's taut band
  so it never triggers the winch momentum transfer. `PlayerMovement.GrappleAnchor.cs` / `GrappleSlack.cs`, grapple_test 32/32. (2026-12-02)
- [combat] - combat_test "a charged light is a light (light stamina)", "heavy spends heavy stamina in total" and "holding a
  heavy past the drain point drains stamina" fail (spent ~2-3 less than wanted) since another session's 01:35 edit of
  melee_weapon_classes.json / CombatTest.cs on 2026-11-28: they already failed in a 01:42 run, before the new strike clips
  existed, so the swing path is not the cause (stamina regen starts 0.75 s after the click and the blow now lands after
  that). 175/178 with the new clips; the other 175 pass. (2026-11-28)
- [combat] - Reading the strike clip frame for frame is wrong for the HOST path twice over (2026-11-28, combat_test
  171/173): the forehand's blade starts wrapped behind the left shoulder, so its ~330 deg clip hit a target standing
  behind the attacker; and the clip's bell-shaped speed reached a target in front 0.13 s into the 0.2 s release while the
  incoming marker / chamber window assume 0.08 s (`ChamberContactLeadSeconds`). The bake (`strike_blade_rows`) now trims a
  side cut to where the tip is inside azimuth 135 deg (the guard's edge) and resamples to 25 rows of equal tip travel:
  constant-speed sweep, evenly spaced damage volumes, contact at ~0.08-0.09 s, blind spot behind restored; 173/173.
  "the chambered blow strikes after the chamber delay" can miss its 0.03 s floor by a frame - it passed on a re-run. (2026-11-28)
- [combat] - Charged light (2026-11-28): the heavy decision moved from the light windup's end to the heavy windup. In
  between the host runtime is `_charging` (still "windup", feintable, release unknown to the chamber window) and strikes
  on the release at the time the release reached the host (`HostPrimaryAttackReleasedAtSandbox`, not the tick that read
  it - at low fps the tick would round a release just before the heavy windup into a heavy). The draw is a function of
  hold time (`PlayerAnimation.WindDraw01`), so a tapped light now fires from ~85 % of the draw, not the cocked frame.
- [combat] - The melee hit path follows the strike clips (2026-11-27): `create_sword_anims.py` bakes each strike's
  fist + blade direction to `data/sword_strike_blade.json` (rows: see the 2026-11-28 bullet above), `SwordStrikeBlade` samples it by
  damage-window progress and `MeleeAttackPath` puts the tip one held-weapon blade out (`HeldModelFit` length x (1 - grip along
  0.12): club 23.9 u, reforged sword 40.5 u). The analytic arc (class arc degrees, tilt, spiral, forward-plane knobs) is gone;
  every class plays the sword clips, so per-class arc widths never matched what was drawn. Scavs lost their -24 u path offset
  (it only lowered the analytic arc - they play the same clips); the training dummy keeps one through
  `MeleeAttackPathVerticalOffset`. combat_test's "behind the shoulder" target now sits in the widest bearing gap the forehand's
  tip never sweeps (`UnsweptBearingDegrees`); 173/173 passed. (2026-11-27)
- [combat] - A weapon's length used to live in two places: the strike tip came from the held model (`SwordStrikeBlade.
  HeldBladeUnits`, length x 0.88) while `meleeOverrides` reach in `equipment_profiles.json` was typed by hand and fed the
  lunge thrust, the scav engage distance and the tooltip. They drifted (bone sword row 0.83 m for a 1.05 m model, scrap
  sword 0.94 m for 1.12 m). Reach is now derived from the same measured blade (`ReachUnitsForBlade` = (0.53 m + blade)
  / 1.14, in `PlayerCombat.GetMeleeAttackRangeUnits`); the typed rows and override fields are deleted, the class reach
  only serves weapons with no measurable model. Resizing a weapon model now moves every arc with no data edit. (2026-11-28)
- [combat] - Downward Strike (T-033, 2026-12-02): a host-only AOE that is not a `_serverMeleeAttack` swing still reads as a heavy to the block path and the stagger rules through a `_hostDownwardStrikeResolving` flag (`TryGetServerSwingInfo`, `ApplyMeleeStunToVictim`). A held "strike on cue" cock lets go after 2 s (`StrikeCueTimeoutSeconds`): the owner re-cocks every 1.25 s and peers keep it through `HeavyHoldShown` (measured: a 3 s dive held the pose 3.017 s). Testing it with `NetworkMode.Never` player clones hits nothing - `MayApplyMeleeDamageFromAttackerToReceiver` refuses a networked attacker on a non-networked player; use scavs (`prefabs/entity/scavT1.prefab`, brain off). (2026-12-02)

## [input]

- [combat] - Heavy charge on the crosshair (T-045, 2026-12-02): `PlayerCombat.HeavyCharge01` / `HeavyReadyBlink01`
  (PlayerCombat.HeavyMorph.cs) are owner-only reads of the held swing - 0 at the click (or the last morph) to 1 at
  `OwnerHeavyArmedAt`, the blink timed from `_ownerHeavyFlashAt` over `HeavyReadyFlashSeconds` (the glint's length).
  `PlayerCrosshair` fills the centre ring yellow bottom-up (`_heavyFill`, the bow's RingFillUi) and blinks it white x2.
  Sampled in play: fill 0->1 over 0.9 s on sword_reforged, blink 0.3 s, -1 for taps/specials/counters and after release.
- [combat] - Wrist Blade (T-035, 2026-12-02): a temporary weapon is cheapest as a main-hand equipment profile, not a parallel attack path - `PlayerEquipment.AugmentHand.cs` puts `wrist_blade` (no item, `hotbarEquipable` false) in the hand on owner and host, and validation, timings, hold pose and the hit sweep all follow it. Things that read the HOTBAR instead of the hand had to be guarded: durability and tier (`ToolDurability` uses the active hotbar slot, so jabs wore the stowed club) and the held-prop builder (an empty `heldModel` falls back to the box demo stick). Owner end re-equips through the normal draw; the host of a remote pawn restores from its hotbar copy 0.5 s after the owner should have. (2026-12-02)
- [combat] - testscene1 carries a `MeleeWeaponTimingLibrary` (inspector class rows: oneHanded, twoHanded, spear, trainingDummy, dagger) that `MeleeWeaponClassCatalog.Resolve` reads before the JSON. A class added only to melee_weapon_classes.json used to resolve to the library's oneHanded row there (0.6 s windup) - now a class the library lacks falls through to the JSON, and only a class neither knows takes the default. Catalogs edited during a play session are cached: `AugmentCatalog.ForceReload()` / `EquipmentCatalog.ForceReload()` from run_csharp (the melee JSON re-hashes itself every 2 s). (2026-12-02)
- [input] - The engine packs input actions into a 64-bit mask (`1L << index`), so action 64+ wraps onto action 0+: the old
  67-action Input.config had ArrowDown / ArrowLeft / ArrowRight aliased onto Forward / Backward / Left. Our actions live in
  `ControlActions` (no limit); Input.config keeps only the ones engine code reads. (2026-11-25)
- [input] - Escape: `InputRouter` sets `Input.EscapePressed`; the menu DLL opens the s&box pause menu only after the game
  frame, only if the press is still unclaimed, and never in the editor (Shift+Escape is the editor's pause, not consumable).
  Panel `OnEscape` fires at the key press, before the frame, so a FinishUpdate system sees only leftovers
  (`MenuEscapeSystem`). (2026-11-25)
- [input] - Game code cannot edit the engine's own binds (`BindCollection` / `InputBinds` are reachable only from the menu
  DLL), so rebinding is ours: `Input.Keyboard.Capture( keys => ... )` takes the next key / mouse button / wheel (Escape and
  F-keys never), and `Input.Keyboard.Down / Pressed / Released` read KeyTranslation names ("SPACE", "CTRL", "MOUSE1",
  "MWHEELUP", "=", "KP_PLUS") per input context - the frame context and `Scene.FixedUpdate` each flip their own key sets,
  so edges are right in OnUpdate and OnFixedUpdate. "leftshift" / "leftctrl" are not names (always false). (2026-11-25)
- [input] - The built-in PlayerController reads engine actions itself (Jump, `DuckButton`, `AltMoveButton` run, `UseButton`,
  view) and `Input.AnalogMove`, which `Input.Process` computes once per frame before the scene ticks. `Input.SetAction` /
  `SetLastAction` write only the current context, so `GameInputSystem` sets them at StartFixedUpdate (inside the fixed
  context push) and at StartUpdate, and adds WASD to `Input.AnalogMove` there. (2026-11-25)
- [input] - Never read a `Pressed` edge inside a throttled scan: it is true for one frame, so the hub tick's 0.1 s scan read E
  on ~1 frame in 20 at 200 fps and the ring gate's dial seemed dead. Scan focus on the throttle, read the press every frame
  against the cached focus (`PlayerInventoryInteraction.Hub.cs` `TickHubAccess` / `ScanHubAccess`). A test that calls the
  owner method directly (`OwnerDialPortal` by reflection) skips this; go through `GameInput.Simulate( "Use", 0.1f )`. (2026-11-30)

## [lighting]

- [lighting] - Underground was lit by the SUN, not the sky fill: the sun's shadow cascades do not shadow the foot of a deep dug shaft or a tunnel (2026-12-02, terrainTest noon: a 30 m x 2.4 m shaft's floor in full sun while its upper walls were shadowed; sun object off = black, sky fill black = unchanged). The fill is ~1/14 of the sun, so occluding only the ambient showed nothing. Fix: a per-vertex sky share baked by the voxel mesher (`VoxelSkyLight`, TEXCOORD4 via `VoxelChunkSet.SkyVertex`) scales the sun / moon and the indirect light in `pixel_lit`. Auto exposure (terrainTest FlyCamera Tonemapping, 1-3x) brightens a dark tunnel up to 3x - turn it off when judging absolute darkness. (2026-12-02)
- [lighting] - A code mesh can carry an extra vertex stream into a project shader: a struct `{ Vertex Base; Vector4 Extra; }` with layout `Vertex.Layout` + `new VertexAttribute( TexCoord, Float32, 4, 4 )`, `mesh.CreateVertexBuffer<T>( n, layout, span )`, and in the shader's VertexInput `float4 v : TEXCOORD4 < Semantic( None ); >`. Meshes and models without the stream read 0 (pixel_lit heightfield chunks and every model kept rendering unchanged). `Sandbox.Vertex`'s TexCoord0/1 are Vector4 in the buffer but the common vertex input reads only .xy. (2026-12-02)

- [lighting] - s&box 26.11.24a (installed 2026-11-25 19:52) swapped the sun's `DirectionalLight.ContactShadows` for Bend
  Studio screen-space shadows (`core/shaders/common/thirdparty/bend_sss_gpu.hlsl`). On our scenes it draws contour streaks
  across far ground and dark smudges on pawns once the sun is low; the shadow maps are fine. Contact shadows were on for
  the Sun in every scene since July. Turned off in all 8 scenes with a Sun (2026-11-25); turning it off removed the
  streaks in testscene1 at a 20° sun. Re-test before turning it back on after an engine update. To repro: play, `cycle_day`,
  `cycle_pause`, then disable `EnvironmentDayNightCycle` and set the Sun rotation to pitch 20 from `run_csharp` (the cycle
  rewrites the sun every frame, and re-enabling it mid-play leaves `cycle_day` saying "no cycle"). (2026-11-25)
- [sessions] - an AFK master cannot be woken by a timer to start work: the app refuses `start_session` on a turn begun by a scheduled task, a wakeup or another session's message, and it only continues a parent once all its sessions are idle. The work queue master (`.claude/skills/work-queue`) therefore holds one long turn and waits in it with `queue.py wait` (foreground, under the 10 minute command cap), which returns when a worker's `queue.py done` drops a file. (2026-11-30)
- [spawning] - `SPAWN_REPORT.md` (repo root) is the 2026-11-30 census of every world spawner: nine systems, their rates per km², trigger rings, respawn and persistence, with file:line cites. Read it before changing any spawner; it lists the inconsistencies and bugs found. (2026-11-30)
- [spawning] - a vegetation cluster cell can never exceed a 64 m chunk (`TerrainVegetationScatter.ClusterCell` clamps 8-64 m), so forage rows written at 90-150 m spacing roll once per chunk and spawn several times denser than their numbers say; floored cell counts also leave empty bands at chunk seams. (2026-11-30)
- [spawning] - a new prop cluster kind is a 60 m PICKUP unless its `KindLabel` is listed in `TerrainWorldManager.IsPickupPlan` (VegetationQueue.cs: tree / beehive / treenest / boulder / fallenlog + the spire kinds + POI landmarks): every other kind is spawned disabled and only shown within Pickup Visible Range, even with `WithTrees`. The fallen logs were all planted and all off until `fallenlog` joined the list. (2026-12-02)
- [spawning] - `VoxelEdit.ReachMeters` is the field reach (brush radius + `VoxelField.ClampMeters` 4 m), not what a stroke carves: a 1.5 m dig "reaches" 5.5 m. For "did this stroke touch X" use `edit.R` (a chip: max of R and D) - the fallen-log undermine hook (`TerrainWorldManager.Voxel.cs` → `FallenLog.HostOnGroundRemoved`) broke logs 8 m away until it did. (2026-12-02)
- [spawning] - creature slot keys are `{entityId}:g:{cx}:{cy}` with no biome or spacing (`BiomePopulationScatter.cs:123`), so whitetail rows in two biomes share slots; and remembered enemies return at Collision Range (192 m), not the 300 m const, because `EntityChunkMemory` caps the wake range there. (2026-11-30)
- [environment] - a hoe / pickaxe stroke reshuffled the grass round it because `GrassScatterer` drew jitter, yaw, model and scale from one random sequence per tile: a probe the stroke filtered out shifted every later clump in the tile. Every clump is now a hash of (world seed, world cell) (`GrassScatterer.CellRandom`); checked in terrainTest by screenshots before / after a bare and a tilled stroke - the clumps outside the circle were identical. (2026-11-30)
- [environment] - grass on dug ground keys off `VoxelField._exposedAtHour` (the game hour a stroke moved a column's top surface, NaN = generated), stamped by the host on `VoxelEdit.H`; fresh = soil + no clumps, after **Grass — Regrow On Dug Ground** (3 days) = biome ground + clumps where `RockAt` < 0.5. A regrow time retuned mid-play needs the field to compare against the old one (`_clockRegrowHours`) or nothing turns until the cached next-regrowth hour. Test it with the regrow days at 0.25 and `cycle_night` (4 h → 18 h). (2026-11-30)
- [environment] - pixel_lit's terrain vertex has no free channel (TexCoord0 = sand / wet, TexCoord1 = darkening / tier, COLOR0 = land shares + mountain), so the dirt tile's share on voxel ground rides in TexCoord1.y as a NEGATIVE (`-dirt`; the tier is only read `> 1.5` for the horizon burial, near ground is 0). Shader: `saturate( -vSplat.w )`, sampled only where it is > 0. `VoxelChunkSet.ApplyMesh` / `VoxelMesher.MeshData.Dirt`; checked in terrainTest pits (Clover, Amber Dunes, Ivory Alps). (2026-11-30)
- [environment] - a dug wall's top half metre showed the slope-rock tile because the mesher measured depth under the original surface at the ROUNDED sample column and faded soil in over 1.5 m; measuring against the bilinear original surface (`VoxelField.GroundZAt`) keeps undug vertices within cm of 0, so dirt can come in from 0.1 m and be full by 0.5 m. A thin half-dirt rim (the rim vertex's exposure is ~0.5) is still there by design. (2026-11-30)
- [environment] - after editing `Assets/data/underground.json` while the editor is open, `Underground` keeps the old file (statics survive hotload): run `underground_info reload` (or `Underground.Reload()`) before testing. (2026-11-30)
- [environment] - modelled bumps on dug voxel ground (`VoxelMesher.ReliefOffset` / `FacetReliefQuads`, heights in `underground.json` `relief`): each dug vertex is pushed along its field normal by value noise, up-facing faces only dip (nothing set on a floor floats), clip-edge vertices never move (column seams and the heightfield border stay closed - checked across a chunk border in terrainTest), and the quads touching a pushed vertex get per-triangle normals. A centre-fan split on EVERY quad quilted a steep wall into a regular grid of little pyramids; splitting only about half round a centre and the rest on a random diagonal fixed it. At 0.07 m the dirt relief was invisible from 10 m; 0.14 dirt / 0.20 rock reads. (2026-11-30)
- [environment] - faceted normals on voxel ground flip pixel_lit's triplanar mix and slope tiles per facet (the weights come from the vertex normal); on dug dirt and stone that reads as chipped faces and is kept, but never facet undug terrain (that is the 2026-10-30 zigzag). (2026-11-30)
- [environment] - dug rock shows its own stone tile (`ground_stone.png`, `create_ground_textures.py stone`) through the dirt channel: the mesher writes -TexCoord1.y = 2 on a rock-layer / stone-pocket vertex and pixel_lit takes stone = saturate( -w - 1 ), so a dirt-to-stone triangle blends dirt into stone with no gap; the mountain scree tile those faces used read as snow on a pit floor. A new `TextureSplat*` input drew the purple missing-texture checker until `terrain_ground.vmat` was recompiled (`asset_compile` full) with play stopped. (2026-11-30)

## [ui]

- [ui] - Settings-page pause (2026-12-15, `Code/World/WorldPause.cs`): `Scene.TimeScale` 0 stops what runs on the scene clock (fixed updates, `Time.Delta` / `Time.Now`) but not what runs on `RealTime` - the autosave timer (`WorldSave.HostTickAutosave`) and the vitals regen delay deadlines (`VitalsAuthority`, `RealTime.GlobalNow`) kept counting. The autosave now reads `WorldPause.RealNow` (real time minus the paused seconds); the regen delays were left on real time (a pause can shorten a pending few-second delay). Dev slow motion used to write `Scene.TimeScale` itself and would have unpaused the world; it now goes through `WorldPause.SetTimeScale`. Not yet run in the editor when written. (2026-12-15)
- [ui] - The UI rounds every panel size and gap UP to whole screen pixels: at the 0.894 scale of a 1756x965 editor
  viewport a 86.4 px build tile drew 78 px and a 6.75 px gap 7 px, so a row was ~2 % longer and taller than the design
  numbers - a `flex-wrap` grid sized exactly for eight tiles wrapped at seven, and arithmetic row pitches drifted a row
  off deep in a list. Fixed-count rows are explicit row panels with a little spare width, and row picks / hit gating use
  laid-out offsets relative to the content box (`UiScrollView`, `QuestMenuSection.TrySelectQuestAtScreen`,
  `BuildMenuHud.UpdateSlotHittability`). A panel's Width already includes its border (the 1 px theme border sat inside the
  78 px), and `Styles` has no `BoxSizing`. (2026-11-30)
- [ui] - Soft-cursor menu lists can get one wheel notch by more than one route in a frame (panel `OnMouseWheel` + the
  captured `Input.MouseWheel` flush); the quest and augment lists had no same-frame guard and scrolled up to a page per
  notch. `UiScrollView.ApplyWheel` takes one notch per frame and moves half the visible rows. A row scrolled out of a
  clipped list keeps its Box.Rect: OS-cursor lists (build picker) set `pointer-events: none` on rows outside the window on
  each scroll, soft-cursor ones check `UiScrollView.ViewContains` before a pick. (2026-11-30)
- [ui] - Judge scroll end-positions from a `camera_screenshot` at the live viewport size (`Screen.Size`): a screenshot at
  another size re-lays the rows at another rounding, so the scrolled-to-end quest list looked one row short at 1280x720
  while the live 1756x965 viewport showed the last quest whole. (2026-11-30)
- [ui] - A sub-page added to `GameSettingsMenuSection`'s page table did not open after a hotload: the table was a
  `static readonly` array, and hotload keeps static values, so the rebuilt HUD still had the old list (the button hit, the
  page id was unknown). The table is an instance field now; any list a HUD builds its pages from must not be static.
  The same hotload keeps `ResourceDefinitionCatalog` on the file it first read (another session's new feathers were
  missing until `ResourceDefinitionCatalog.ForceReload()`). (2026-11-30)
- [ui] - The in-game map / minimap and the Terrain Noise Preview tool share `TerrainPreviewBiomeColors`; a palette edit
  there recolours both, so the game map takes `TerrainBiomeMapPalette.Game` (mellow ground-sampled colours, lagoon water in
  Azure Coast patches) and the tool keeps `Tool`. The game map is re-rasterised every session by `TerrainWorldPreviewJob`
  (never read back from `biome_map.png`), so a palette change shows on the next play without touching saves. Map pin art is
  `Tools/map_pins/draw_map_pins.py` (4x supersampled, bevel + rim + drop shadow). (2026-12-02)
- [quests] - Quest tracking is event-gated, never polled: `QuestTracker` keeps the event ids of active quests' unfinished
  objectives (`IsListening`), the owner reports that set to the host (`PlayerQuests.RpcHostListened`), and
  `PlayerQuests.Wants` / `HostReport` / `OwnerReport` drop everything else before any RPC; the biome poll samples no terrain
  while no quest waits on `biome_entered`. Verified in terrainTest by driving the whole starter chain through its real paths
  (craft, pickups, reports): the set went item_crafted -> log_chopped -> resource_collected -> ... and a locked quest's event
  was ignored. The set is a `RecipeIdSet`, not a bare static HashSet (hotload empties those). (2026-11-30)
- [quests] - A `"disabled": true` quest used to be stripped from `requires`, which left the next quest with an empty
  `requires` - active from the start, splitting the chain. `QuestCatalog.SkipDisabled` now re-links through it (A -> [B] -> C
  becomes A -> C). Rewards are paid once per quest: the save's `Rewarded` flag on the owner, and a per-host-session
  "steamid:questId" claim set on the host (`quests_reset` clears it), so an older save's completed quests pay on the next
  pawn bind without double-paying. Testing on the editor player's real save: back up `2Tgames/players/<id>/quests.json` +
  `recipes.json`, and after restoring null `RecipeKnowledge._state` - its saves merge the disk file with memory, so a
  stale in-memory test state would leak into the restored file. (2026-11-30)

## [ai]

- **Animal sight aims at the player's eyes** (2026-12-15 noise audit): `AnimalBrain.TickPerception` passed the animal's own `EyeHeight` as the *target* height to `EntitySight.HasClearLos`, so a 0.3 m jay traced to the player's shins and a crab to their ankles - grass, rocks or a bump hid the player. It now passes `PlayerEyeHeight` (64 u), like the stare check. Also: a fly-away bird switches its locomotion off, so `IsAirborne` can be stale; `OnUpdate` skips the airborne early-out while `_flyingAway`, or the flight froze mid-air. Still open from the audit (not changed): scavs count walking and sneaking twice (the polled meter in `TickAmbientAlert` plus the bus `Footstep` in `TryHearNoise`, so about 2x the JSON fill); animals treat every noise kind alike (no loudness per kind); no AI noise from mining, the bow, building, landing, vehicles or crafting; footsteps fire on WASD intent, even seated or airborne.
- **Action noise system** (2026-12-15, Mark's spec): animals (`AnimalBrain`) go by sound only - `TickPerception` (sight) is no longer called; ferals (scavs, `EntityBrain`) and ascended keep sight. Each `EntityNoiseKind` has a hearing range in whole metres per group in `Assets/data/action_noise.json` (`ActionNoiseCatalog`, hot-reloads via `TuningDataReload`): bird sneak 2 / walk 7, prey walk 6, hunter walk 5, water (fish, crab, stingray) only hears `Swim`/walk at 3 m; run, landing, swing, bow, craft 15/12/10/6; chop (tree standing or falling - same volume), mine, build 25/20/18/10; skiff engine 30/24/21/12. Prey, hunters and fish never hear a sneak. Species not in the json's `species` map count as prey. Emit sites: footsteps (gated off when seated, in bed, pod-locked, wingsuit, grapple, snared or airborne; `Swim` when swimming), `RpcHostLandNoise` (0.3 s throttle), bow fire, crafting, `ChopableTree.ApplyChopDamage`, `PlayerTerraform.HostMine`, `BuildAuthority` place / repair / blueprint finish / destroy, `Vehicle.HostTickEngineNoise` (hover engine running, every 0.5 s, null source). Scavs ignore the new kinds (range 0 in their own tables). Still open: the scav walk/sneak double count above; a remote client's walking may read zero velocity on the host (needs a 2-player test).
- **Bola in the hand** (2026-12-15, Mark: "click and hold left click and itll lift it over the players head and start spinning them. Theyll be thrown when i let go. They should also hang down when not being spun, not a stiff rope"; "reward the longer spin, it should top out at a certain speed which dictates its distance"): the wind-up is left click now (`PrimaryAttackAction`, was the block button); the range curve is unchanged (1 s minimum, 4 m up to 12 m at the 3 s full charge, where the spin also tops out). `PlayerAnimation.Bola.cs` builds the held bola from itemgen parts `bola_knot` / `bola_stone` / `bola_cord` (`items_held.py`; the cord is 1 m along +X, stretched per frame): each stone is a Verlet pendulum on a rigid cord from the knot in the hand, so it hangs and swings; while spinning the right arm is solved overhead (`SolveTwoBoneArm`, released with `ClearBoneOverrides` like the pickaxe) and the stones are pulled onto a flat ring turning at 360-1260 °/s by charge. Other players see it: owner-synced `PlayerCombat.BolaSpinSynced` and `BolaThrowCounter` (the hand shows empty for 0.5 s after a throw). `CancelBowCharge` also drops a bola spin, so the combat early-outs (menu, hands off) stop it. The flying projectile still uses `models/weapons/bola_basic.vmdl`. Players are drawn with the own body (`player_body_v3`), so the arm solve and the parts on the engine body were never seen (its `HideEngineBody` swept the parts, and the own body drew the stiff `bola_basic` held model in its grip as a one-handed weapon): the own body now takes no weapon set for a bola, the sweep skips the parts (`IsBolaPartObject`), `ApplyOwnBolaArm` lifts the own body's right arm (before the grapple arm, so its clear never wipes the left), and `PlaceBolaProp` hangs the knot from the drawn `grip_r` after `TickOwnModel`; ferals and first person keep the engine hand. Untested on the PC.
- **Wingsuit on the player model** (2026-12-15, Mark: "We also dont have a wingsuit model for the player anymore!"): the wing was built only on the engine human (membrane parented to it, from its bones `spine_1` / `arm_upper_L` / `ankle_L`, the band painted on its stasis suit), which `HideEngineBody` sweeps on players, so neither band nor membrane showed since the player model swap. `PlayerAnimation.WingsuitMembrane.cs` now builds the sheet on the player model when it is drawn (`WingsuitOwnRig`: `spine_02`, `upperarm_*`, `forearm_*`, `foot_*`, `thigh_*`), parented under it so the sweep leaves it, shadows-only in first person like the body; stowed it stays as a 4.5 cm band along the old band line (`WingsuitBandWidthMeters`), deploying unrolls it to the ankles. The turn twist is applied to the player model too (`ApplyOwnWingsuitTwist`, every bone of chest / arm / leg written, children of an override do not follow; cleared on release). Ferals keep the engine path. Untested on the PC.
- **Torch and lantern on the player model** (2026-12-15, found while fixing the bola): the held-light prop (`PlayerAnimation.HeldLight.cs`, stick / cage pieces / flame child) was placed on the engine human's hand and its renderers were swept hidden by `HideEngineBody`, so on players only the flame sprites and light showed, floating at the hidden body's hand. The sweep now skips it (`IsHeldLightObject`) and `PlaceHeldLightProp` runs after `TickOwnModel` on the drawn `grip_r` (`TryGetOwnRightGrip`); ferals and first person keep the engine hand. Untested on the PC.
- **Bow string, nocked arrow and hoverboard on the player model** (2026-12-15, same sweep): the held bow model has no string; the string segments and the nocked arrow were built on the engine bow and swept hidden, so players' bows showed no string or arrow, and the hoverboard (a child of the engine body) did not draw. `PlaceBowOnDrawnBody` (after `TickOwnModel`) puts the string on the player model's own bow (`_ownHeld` on `grip_l`, same model so `_bowStringTopLocal` / `_bowStringBottomLocal` hold) and, while nocked, back to the drawn `grip_r`, the arrow along it through the bow grip; the board is just left drawn (same root). `MatchOwnViewRenderType` makes every prop the sweep leaves drawn shadow-only in first person, like the player model's own held model. Still hidden on players and not fixed: the Hand Wraps (fist set: `PlaceOwnHeld` draws nothing for weapon 5, and the off-hand piece sits on the engine hand) and the Wrist Blades (engine forearms). Untested on the PC.

- [ai] - Ragdolls (T-029, 2026-12-02): the engine `ModelPhysics` builds the ragdoll from the model's physics shapes - the human
  and citizen bodies have them, none of the animal vmdls do. Author it disabled on the Body child; `CopyBonesFrom(renderer)`
  then `Enabled = true` starts it from the animated pose (16 bones on the human). Disabling it does not clear the bone
  overrides: `SceneModel.ClearBoneOverrides()` after. `EntityRagdoll` (`Code/Entity/EntityRagdoll.cs`). (2026-12-02)
- [ai] - A moving rigidbody (dune buggy, falling log, clover crown) passes straight through a standing scav: the scav's capsule
  sits on a kinematic (MotionEnabled off) Rigidbody and no contact / `ICollisionListener` event happens - the buggy drove
  through at 15 m/s with 6 u clearance. Big-hit detection is an overlap check while the hitter moves fast
  (`EntityRagdoll.SweepCreatures`). A falling crown's bounding box covers the ground under its leaves, so the check also
  needs one of the hitter's colliders within reach of the body. (2026-12-02)
- [player] - Player ragdoll (2026-12-02): the pawn's `ModelPhysics` simulates on the network OWNER (the engine streams
  `BodyTransforms` to proxies), so the host asks the owner (`[Rpc.Owner]`) and the owner broadcasts limp / standing. The
  bone GameObjects are `Absolute`, so the root can ease onto the ground under the pelvis without dragging them, and the
  stock third-person camera just follows. Every pose pass that calls `ClearBoneOverrides` (bow, shield, grapple, wingsuit,
  guard meet ...) would stand the body up for a frame, so `PlayerAnimation` skips them all while limp. `UseAnimatorControls`
  is already always off on this pawn (`LookAim` drives the graph). A non-networked basicplayer clone needs the
  `test_pawn` tag or `PlayerSpawnSeparation` destroys it, and a networked attacker cannot melee it
  (`MayApplyMeleeDamageFromAttackerToReceiver`). `PlayerAnimation.Ragdoll.cs`, `PlayerMovement.Ragdoll.cs`. (2026-12-02)

- [ai] - `Scene.FindInPhysics` does not return trigger volumes: a sphere inside testscene1's `waterSample` box (and a runtime
  `water`-tagged trigger) came back empty, while `Trace.Ray(...).HitTriggersOnly().WithTag("water")` hit the top face. So
  `WaterProbe.TryGetSurfaceZ` uses the trigger ray; `WaterProbe.IsPointUnderWater`'s trigger fallback still uses FindInPhysics
  and cannot see a test-scene swim box. (2026-12-01)
- [ai] - The nav mesh under water is patchy: in terrainTest a scav 1 m deep, 10 m off the shore, had no nav within 5 m (nearest
  412 u away, in another tile), and handing it back to its agent there froze it. Scavs in water are steered directly
  (`EntityLocomotion.Swim.cs`) until the water is 0.25 m deep, and get into the water by a swept manual step, never a nav path. (2026-12-01)
- [ai] - Swim movement that skips the vertical target while `IsMovementLocked` (a committed swing) let a diving scav drift
  back up 6 u/s during a fight and never get level; the height is followed through the swing, only the flat step is planted. (2026-12-01)
- [ai] - A scav stood still in melee for two reasons, both in `EntityBrain`: `StepInToRing` stopped the agent once inside its
  ring, and `BackOffFromTarget` stopped it at the backstep distance. Between swings both now go through `CircleOnRing` (a goal
  a short arc ahead on the ring, toward the player's back plus a sway). A hit's backstep has to be started AFTER
  `OnDamaged`'s `EnterState( Chasing )`: that state change runs `EntityCombat.ResetCycle`, which zeroes the backstep clock. (2026-12-01)
- [ai] - Scavs dig to an underground player (`EntityBrain.Dig.cs` + `DigRoutePlanner`): a 1 m grid search out from the player,
  air 1/m, dirt 20/cell, rock 30/cell, bedrock + tier-2 rock walls, time-sliced at 1 ms a frame shared. In terrainTest a scav reached a
  sealed room 7 m down in ~30 s (12 cells, 2 530 nodes searched) and later plans from three other surface spots reused its tunnel
  (0 cells). The entity feet glue read the original heightfield, so in a tunnel it snapped to the surface over it: it now reads the
  voxel column first (`TrySampleVoxelWalkGroundMeters`). A dug 45° ramp is 1 m risers and the body-height wall sweep in
  `StepBodyToward` stopped the climb out (descending was fine); sweeping at head height while the next node is higher fixed it. (2026-12-02)
- [ai] - Dug-ground nav (2026-12-02): `RequestTilesGeneration` over a voxel stroke's box does mesh dug ground (a 2.5 m brush room
  had nav 3 s later), but never a scav-chipped tunnel: its floor drops 1-2 m between 1 m nodes (agent step 40 u, slope 55), so the
  room is a nav island and room-to-surface paths are Partial. Scavs leave such holes off nav with the dig planner run in reverse
  (`EntityBrain.Dig.cs` `TickDigExit`). Raiders dug to a buried bed and destroyed it in ~100 s; a plan by a third raider reused the
  tunnel (0 cells). Open: the final climb out of a 4 m open pit at a tunnel entry loops. A leftover bed at the world origin from a
  failed `HostPlacePiece` (`new Transform( pos )` has a NaN rotation - pass `Rotation.Identity`) pulled the raid into a second dig. (2026-12-02)
- [ai] - Scav tunnels Recast will mesh (2026-12-02, `dig_test`): flat dig pucks per node do NOT work on a slope - each puck's flat floor reaches ~0.9 m past its centre at its own height, so overlapping pucks cut the ramp ~0.9 m low and left 1-2 m ledges at the surface and the room; a zigzag route folded them into a pit. What works: one rake plane stroke per dug node through both nodes' feet (`TerrainWorldManager.HostRequestPlane`: cut above + fill below makes the floor exactly the ramp), straight ramps (planner turn cost - any turn on a slope dips the next plane past the nav's 55 deg), the ramp run on 1 m in its own plane into the room (a stroke turned toward the next node steepened the join to 55 deg). Then surface-to-room paths are Complete 2-5 s after the scav breaks in. Also: an alerted scav lost a player at the hole (trail end / lost sight before the 5 s dig decision) - fixed by `DigHoldsChase`.
- [environment] - "no bushes in clover hills" was a visibility range, not a missing scatter: the leafy bushes were planted (4.1 per 64 m chunk) but as pickups they were only drawn within 60 m (Pickup Visible Range), and blueberry bushes rolled one cluster per chunk at 0.4. Bushes now ride the small-tree pass (`PropClusterOptions.WithSaplings`, drawn to 150 m), 9.4 per chunk against 8.3 saplings, then raised on request: 29.9 at chance 0.225, 60.3 at 0.45 (Mark: too many), settled at 0.3, about 40 (the scatter caps a kind at 96 per chunk), one in ten a blueberry bush (`RarePrefabs`); counted in terrainTest by object name per chunk root. Code: `TerrainWorldManager.Forage.cs`, `TerrainVegetationScatter.ScatterPropClusters`. (2026-12-01)
- [environment] - the hand-pickup stones (pebble1-3 + rockpickup1 prefabs, `veg_pebble` and the hand members of `veg_rock`) have no collider at all: the prefabs carry none and `AutoEnsureTraceCollider` is off, so nothing (pawn, vehicle body, wheel ray) touches them - 163 live ones in terrainTest had 0 colliders and a ray down through each hit only the terrain. A dropped stone item is tagged `worlddrop`, which `ProjectSettings/Collision.config` sets to Ignore against `vehicle` / `player` and every vehicle trace skips: six dropped onto a dune buggy fell through it to the ground. What a vehicle does hit in clover hills: the pickaxe rocks in the same clusters (`rock_break*`, 0.64 m wide at the smallest scale, ModelCollider), boulders, spires and the bushes (solid ModelCollider). (2026-12-01)
- [environment] - grass spilled onto sand and into water because world grass was masked by an 8×8 biome grid per chunk (8 m cells, biome only: it knew nothing of beach or bed). The mask is gone: `TerrainWorldManager.IsGrassAllowedAt` reads the chunk's own splat grid (`LoadedChunk.SplatWeights` / `SplatExtras`, what pixel_lit F_TERRAIN_SPLAT draws from) bilinearly per clump, with limits on the grass side of the shader's noise-broken edges (clover lead 0.2, mountain 0.35, sand 0.06, wet 0.35). Checked on a clover lake shore in terrainTest: clumps stop a few metres before the sand, none in the water. (2026-12-01)
- [environment] - grass LOD = a second infinite clutter ring (153 m, 0.5 clumps / m²) of low-poly twins (`grass_clump<N>_v2_far`, same blades without the midrib, built by create_grass_clump.py from the same random sequence). One material for both: the twins bake vertex colour B = 1 and grass_blade.shader's Far LOD distances apply to them, so colours can not drift. Widening the single ring instead would have quadrupled the full-detail clumps. A flat far stalk vanished edge-on: it is two crossed strips. Cost at 60 Hz vsync: ClutterBatch GPU 0.50 → 0.90 ms. (2026-12-01)
- [model] - the v76 elm's "limbs end on a stump" is by construction: `split_limbs` keeps only trunk + leaders and each tree ends up with 2-4 leaders that stop 66-76 cm across inside the leaves (the rest are dropped as unfed or too low). The test set (v77, `Blender/scripts/create_elm_tree_test.py`, a wrapper that monkeypatches the imported v76 generator and writes to `trees/elmTest/`) carries each end on along the heaviest fine limb the skeleton already grew there, tapering to 4 cm with up to three side twigs; 5200 wood tris hold the points. The "brown at the bottom" was the stem drawn into the leaf card (bottom 20 %); the test card starts its leaf sleeves at the base and seeds the connectivity fill from a leaf tuft instead of the stem. (2026-12-01)
- [environment] - a tree drawn at a per-prefab scale needs the scale in the PLAN, not on the object: `BiomeScatterProfile.PrefabScaleMul` → `ResolvedProfile.PathScale` feeds ScatterTrees and `EnumerateTrees`, so the objects, the LOD3 ring and the far cards agree (a prefab root scale is read only by the object path, `AuthoredScale`). 3x elms on the 10 m grid would stand trunk to trunk, so the test widens Tree Cell Spacing 3x; a felled tree's log and halves take `WorldScale.z` (`ChopableTree`): checked in terrainTest, a 3.2x elm left a 1.6 m stump and a 32 m log. Tree LOD distances and the far card atlas are not scale-aware. (2026-12-01)
- [editor] - a scene file edited on disk while its tab is open: the first close + open after the edit can still give the play session the OLD component values (the toggle read true in the editor scene, false in play, and false in the editor scene after play stop); a second close + open then play read true everywhere. Read the value in the play scene before trusting a test. (2026-12-01)
- [model] - a rock cut into mineable sections is cheapest drawn as its UNCUT skin: the whole mesh the sections were cut from (triangulated before the cut, so both share one surface, UVs and facets) as one renderer on the prefab root, the section renderers authored switched off, `MineableRock` swapping to the sections at the first break. A spire went from ten draws and 1 100 triangles to one draw and 390; 163 rocks in view cost ~63 draw calls against ~370. Section bounds must then come from `Model.Bounds` × the transform, a switched-off renderer has none. `Blender/scripts/create_mineable_rocks.py` `write_sections`, `Code/Environment/MineableRock.cs`. (2026-12-01)
- [model] - planar dissolve (`dissolve_limit`) is fine for a first LOD (9°: no vertex moves) but at 18° / 32° it chains merges and irons whole bumps flat: the stout spire lost its waist at lod3. Collapse decimation of lod0 to 55 % / 28 % keeps the outline (`skin_lods` in create_mineable_rocks.py). (2026-12-01)
- [model] - a prefab component reference written as JSON by a generator (`{"_type": "component", "component_id": ..., "go": ...}` for a new `[Property] ModelRenderer`) came through null on every clone and on the prefab template, also after the file content changed again. Not chased further: the rock now takes the renderer on its own object (`MineableRock.WholeRenderer`), no serialized link. (2026-12-01)
- [environment] - a prop cluster kind can stand round another kind's member without a new planner: give it the leader's seed for the centre hashes (`PropClusterOptions.CentreSeedSalt`: same jitter, and the chance roll nests, so a lower chance = a share of the leader's clusters), the same spacing / clearing / meadow rule, and `ClusterInnerRadiusMeters` to keep the middle free. The small spires and foot boulders round a stone spire, `TerrainWorldManager.Stones.cs`. (2026-12-01)
- [environment] - how far the ground is from a grapple target is measurable without flying: `TerrainVegetationScatter.EnumerateTrees` per chunk lists every planned tree and far-ring landmark, a 10 m grid of Clover Hills points takes the nearest. Seed 1337, 2.24 km² round spawn, grapple range 60 m: trees alone leave 6.7 % of the ground further than 60 m from any (widest hole 121 m); with 86 spire clusters / km² in the clearings it is 0.8 % (99 m), the rest being the meadows kept open on purpose. (2026-12-01)
- [environment] - felled-tree plant fiber is baked on each tree prefab (`ChopableTree` Fiber Drop Min / Max, code default 0), written by the generators (`elm_felling.TREE_FIBER`, `create_elm_sapling.py` FIBER, `create_redwood_trees.py`); the redwood / fir prefabs had no fiber keys at all until 2026-12-02 (now 8-12 like the elms, saplings 2-4). Change prefab and generator together or the next regenerate reverts it. (2026-12-02)
- [editor] - a `terrain_cam` or a scene query sent in the first ~30 s of a terrainTest play lands before the world-ready snap and before the spawn queue has run: the camera jumps back and `MineableRock` counts read 0. Wait until the scatter objects exist before judging what spawned. (2026-12-01)
- [player] - "Pawn crouches going through a door" was never the colliders: the engine's `MoveMode.UpdateAnimator` sets the
  `duck` graph parameter from `Headroom.Remap(25, 0, 0, 0.5)`, so any ceiling within 25 u of the head half-crouches the
  pose (the 1.9 m doorway leaves the 72 u hull 4 u -> duck 0.42; the hull walks through standing, `IsDucking` stays false).
  `PlayerAnimation.LookAim.cs` now writes `duck` 0 right after its `UpdateAnimation` call unless the controller is really
  ducked. Measured in testscene1: door on ground, on a floor plate and from the other swing side, duck 0.00 at 4 u headroom;
  held crouch still 1.00. Engine source: `ilspycmd -t Sandbox.Movement.MoveMode .../bin/managed/Sandbox.Engine.dll`. (2026-12-02)
- [player] - Stasis pod screen shake + whizz (T-027): a whole-flight one-shot clip (`sounds/pod/pod_whizz.sound`, synthesized by
- [player] - Own player model, movement from mocap (2026-12-02): CMU BVH captures retarget cleanly only by joint POSITIONS (trunk frames from hip line / shoulder line / spine line) - the captures' joint angles carry a stooped zero pose. The pawn moves far faster than a person in a capture room (jog 4.5 m/s, sprint 5.85 vs a 3.4 m/s captured run, 0.9 m/s walk), so each cycle is baked at its game speed: stride x up to 1.3, the rest playback rate, and the graph's blend is laid out in real m/s. No CMU capture runs backward or sideways fast: `76_11` (quick steps back) and `102_27` (basketball defensive slide) are the closest. `Blender/scripts/create_player_mocap.py`.
- [player] - Own player model, fast back-pedal and strafe (2026-12-03): no CMU capture moves backwards or sideways at the pawn's 4.5 m/s (the fastest back-pedal reaches 2.5 and slides, the side shuffles sit low and wide near 2). What worked instead is the forward jog itself: played BACKWARDS with the trunk rotated upright about the hip line for the back-pedal, and turned 80 degrees about the vertical with the chest, arms and head turned 55 back for the strafe (legs run sideways, body faces ahead; the mirror is the other side). Both keep the jog's foot speed, so the feet plant. `reversed_cycle` / `turned_cycle` in `Blender/scripts/create_player_mocap.py`.
- [player] - Own player model, swings (2026-12-03): the legs belong to the movement layer (bone mask `upper_body`), so a swing only gets weight from the chest turn and the empty hand. A wider chest wind and turn (`TWIST`) plus the off hand as a counterweight that moves through the sweep (`OFF_HAND`) read as a body swing; a static guard hand reads as arm-only. Left and overhead strike paths still ask for grip points 4-9 cm past the arm's reach (measured the same before and after) - the path tables, not the twist, are the cause. `Blender/scripts/player_clip_tables.py`.
- [player] - Own player model, two-handed swings and spear wind-ups (2026-12-03): a two-hander cannot reuse the one-handed sweep (it ends with the hilt at the far hip and the blade trailing behind: broken wrists, arms round the body) - it has its own arcs with the hilt kept in a box in front of the chest (`TWO_WIND` / `TWO_STRIKE`, literal positions). A spear shaft is held with the forearm well in line behind it: solved as a hammer grip (forearm across the weapon) the rear elbow stood up behind the back like a wing, so spear clips carry `lean` 50 for `weapon_hand`; the cocked rear hand sits beside the ribs, and the high thrust starts beside the cheek in front of the shoulder (a true overhand needs the shaft reversed in the hand - the arm wrapped over the head). `Blender/scripts/player_clip_tables.py`.
- [player] - Own player model, arms through the body (2026-12-03): Mark saw sword, two-handed and spear arms inside the torso; measured on the deformed mesh they were 10-19 cm in. Fix in the solver, not the tables: `Poser.refresh_body` builds a BVH of every non-arm face of the posed body each frame, `weapon_hand` / `free_hand` cost the forearm and fist (a row of balls, `ARM_RADIUS` / `HAND_RADIUS`) for being inside it and push a hand that still sits inside out along the surface normal (the weapon goes with it), an elbow folds no further than `FOLDED`, and a last pass keys empty hands that glide through the body between two keys. After it every weapon clip is within ~3 cm (skin contact). Two-handed grips stay in front of the body (`Weapon(front=...)`). `Blender/scripts/create_player_anims.py`.
- [player] - Own player model, bow draw elbow behind the head (2026-12-03): with the chest turned 55 degrees the draw shoulder is so far back that a hand at the jaw leaves the elbow only two places, up over the head or wrapped behind it. Chest turn 35, hand a little in front of the chin, elbow hint straight out to its own side: the elbow sits level beside the shoulder. `BOW_TURN`, `STRING_FULL` in `Blender/scripts/player_clip_tables.py`.
- [player] - Own player model, wringing waist in walk and run (2026-12-03): the captured pelvis and ribcage counter-swing reads as the abs twisting on a bare body. The bake keeps 15% / 30% of each one's swing about its own average over the cycle (`TRUNK_SWING` in `Blender/scripts/create_player_mocap.py`), 40% of the pelvis's side-to-side travel and 60% of its bob (`HIPS_SWAY`), and takes the pelvis's lean from the whole trunk (`HIPS_LEAN`: the capture's own pelvis line tips back and gave a hollow back); feet are IK so they do not move. 35% / 50% with the travel untouched still read as the hips going crazy in the engine. Trap: `Vector.normalized()` on a 4-vector normalises only the first three components, so a quaternion average must be normalised as a `Quaternion` (the first try turned every cycle ~30 degrees).
- [player] - Own player model, belly crease (2026-12-03): standing the pelvis upright (`HIPS_LEAN` 0.35) under a chest that kept the captured 20 degree lean creased the belly and read worse than before. The trunk is now ONE line: pelvis 0.85 of the whole hip-to-neck lean, ribcage all of it, lean capped at 11 degrees (`MAX_LEAN`); strafe turn 22 / counter 14.
- [player] - Own player model, walk / run "looks fucked" was the rig, in two places (2026-12-03, Mark: "the balls are above the waistline"). (1) Rumple's source auto-rig pivots the legs 17.6 cm above the crotch, at the waistband, and our skeleton copied that (hip joint 0.886 over a crotch at 0.725); a real hip joint is ~9 cm above the crotch. `HIP` is now z 0.816 and `fit_source` treats his thigh joint as `HIP_DROP` 0.07 lower, so the mesh stays where it was. (2) His weights give the whole pelvis up to the waist to the two thigh bones and almost nothing to the hips bone; `fit_source` hands thigh weight above the leg line to `hips` (see the next bullet). A changed rest joint needs every clip rebuilt: `create_player_mocap.py -- --force`, then `create_player_anims.py -- blockout --force`, `export`. Code: `Blender/scripts/create_player_model.py`.
- [player] - Own player model, feet on one line (2026-12-03): the CMU walk / run captures plant both feet almost on the centre line, which read as a tightrope gait from behind. `widened()` in `create_player_mocap.py` shifts each leg outward until its mean track is under its hip joint (`STANCE`), forward and backward cycles only.
- [player] - Own player model, cuts landing on the flat (2026-12-03): the solver only held the edge on the blade's travel inside the clip's `dense` window; in the follow-through hold the edge was free and rolled. The blockout now keeps the last travel direction (`led`) until the hold row. `SKIN_MARKS` in `create_player_model.py` paints two line drawings (back, belly) out of the body texture from each patch's own border.
- [player] - Own player model, stretched buttocks and hip crests (2026-12-03, Mark: "see how the asscheeks get stretched? the hip bone does as well"): a height fade around the hip joint still left half of each cheek on the thigh. The leg now starts where a real one does: behind at the fold under the buttock (`FOLD`), in front at the groin crease, which climbs from the crotch out to the hip (`GROIN`); above that line a thigh's weight goes to `hips` across a 6 cm band (`PELVIS_BAND`). Checked with posed renders (thigh 60 / 90 forward, 30 back) and engine films: the cheeks ride the pelvis whole. `fit_source` in `create_player_model.py`; a weight change needs only the model script, not a clip rebuild.
- [player] - Own player model, run strafe (2026-12-03): a forward run turned 22 degrees with each leg's stride laid straight sideways gave 1.4 m sideways splits and scissoring legs. At 45 / 45 (`run_l` in `create_player_mocap.py`) the pelvis runs diagonally and the chest is turned back to the front, the twist spread over spine_01 / spine_02 / chest (15 degrees each); with the lower hip joint and the new pelvis weights the waist no longer wrings. The per-frame arm travel in the strafe clips is smooth (max 8 cm a frame), so an arm "clicking" while strafing is not in the clips.
- [player] - Own player model, held models (2026-12-03): most held models run up the handle along +Y from the butt at the origin; `spear_flint.vmdl` runs along +X, which put it sideways / backwards on the grip bone. `PlaceOwnHeld` turns a model whose longest side is X by 90 yaw. The bow's draw and release clips are side-on (target off the left shoulder, +X) because the game stands the body 90 right of the aim only while `_bowStanceWanted`; the pawn shows them exactly then and the forward aim clip otherwise.
- [player] - Own player model, wind-ups snapped (2026-12-03): `wind` is the wind-up clip's playhead, so setting it to 1 at once jumps to the cocked frame. The demo ramps it over 0.5 s; on the pawn `PlayerAnimation.OwnModel.cs` feeds `_windShown`.
- [player] - Own player model, blade rolling in a cut (2026-12-03): the solver only honoured `edge` at key rows and gave way to a straight wrist, so the sword rolled through the swing. A clip marked `cut` asks, on every frame of the sweep, for the edge to face the blade tip's travel with weight 2.0 (`weapon_hand(edge_weight)`); measured 5-35 degrees off the travel through the sweep. Bone sword teeth are model +Z = grip bone Z = the solver's edge.
- [player] - Own player model, judge clips in the ENGINE, not Blender (2026-12-03): Blender stills and the mesh checks passed while the engine film showed the faults at once. `player_model_demo_hold <step> <rate>` holds one clip slowed down; film it with `Tools/sbox_film.py` from cameras parked round a `PlayerModelDemo` object at z 3000 (front for hips, top for a shaft through the body). A static table in C# keeps its old values through a hotload: the demo's held-weapon table is a method for that reason.
- [player] - Own player model, fast strafe (2026-12-03): the forward jog turned 80 degrees with the chest wrung 55 back ran side-on with the waist twisted in two. `turned_cycle` now turns the body 38 degrees, lays each leg's reach along the old travel straight sideways (so the feet still plant along the real travel) and turns the chest 28 back.
- [player] - Own player model, spear through the body (2026-12-03): the clip checks only tested the shaft AHEAD of the grip; held 0.6 m up the shaft, the part behind the rear hand ran through the chest and head on every thrust. The rear hand now holds a hand's width from the butt (demo `HeldModels` 5 units) and the thrusts end 10 cm further out. The pawn swap must grip the spear the same way.
- [player] - Own player model, one-handed cut endings and the dagger (2026-12-03): the L/R sweep carried on to the far hip and left the blade pointing behind the player; the last two `STRIKE` rows now stop with the point forward and down on the far side (the off hand moved clear of the sword arm). The dagger is its own class (`Dagger`): no overhead attack (graph `STAND_IN` plays the thrust there), thrust level and straight from beside the ribs.
- [player] - Own player model, hands that fall short of the weapon (2026-12-03): three causes, all fixed in the blockout of `Blender/scripts/create_player_anims.py`, reach error now <= 0.2 cm on all 123 hand-keyed clips (was up to 9 cm). (1) A grip point past a straight arm: `weapon_hand` now ends the hand at arm length and the weapon comes in with it. (2) Controls gliding between keys on every third frame: a frame where the arm is over 86% extended gets its own key, and a last pass keys any control that still lies past the arm back in (the dodges' free hands). (3) The second hand of a two-handed weapon too far away: the weapon hand is solved again, moved over by the missing distance. `check` prints the reach error per clip.
- [player] - Own player model, spear thrusts (2026-12-03): with the two hands a fixed distance apart on the shaft a thrust can only travel as far as the chest turns (0.3 m, all three looked alike). Letting the shaft SLIDE through the front hand - the hands' distance is keyed per clip, wide at the cocked frame (0.48 m), close at the hit (0.19 m) - gives the rear hand a half-metre stroke while the front hand stays out as the guide, and makes room for four different thrusts (right hip, crossed to the left hip, overhand, low straight). A clip's `off` may be (time, metres) keys (`off_at` in `create_player_anims.py`); tables in `Spear` in `Blender/scripts/player_clip_tables.py`. Crossed to the left hip the front arm only has room for 0.36 m.
- [player] - Own player model, layered graph (2026-12-02): a generated `.vanmgrph` with Blend2D (movement), CBlendAnimNode (duck), int selectors, `CCycleControlAnimNode` (a float parameter as a clip's playhead - the wind-up) and one `CBoneMaskAnimNode` over a vmdl `WeightListList` entry works in play: attacks play on spine + arms while the legs run. A selector child that is the body itself makes "no weapon" a pass-through. Hips are outside the mask, so upper-body clips must carry their twist in the spine. `Blender/scripts/create_player_anims.py` `write_graph`.
- [player] - Two hands on one weapon in Blender (2026-12-02): solve the weapon hand first, read the real grip bone matrix back, then solve the other hand onto a point along the shaft with the same solver - reach errors stay under ~7 cm. A spear's forward hand only reaches while the shaft crosses in front of the chest, so spear attacks are thrusts, not sweeps. `player_clip_tables.py` (`off`).
  `Tools/pod_sounds/generate_pod_sounds.py`) is enough - s&box has no loop flag on a .sound, so keep the `SoundHandle`, move its
  `Position` onto the pod every frame and `Stop` it at impact. The shake is an offset on the finished camera at the end of
  `PostCameraSetup` (`PlayerMovement.PodShake.cs`), so it covers the pod camera and the normal camera alike. Measured in
  testscene1 with a run_csharp launch: camera step peaks 2.6 deg/frame for the rider, 1.2 deg/frame watching from 15 m, whizz
  playing from launch to impact on the pod. (2026-12-02)
- [environment] - the deep sea's "ramps" (steep faces for a future speedboat) are set by where `SeaWaves.Spectrum` puts its peak wavelength and how narrow it is, not by Swell Amplitude: the old 35 / 70 / 160 m peak with width 0.9 spread ~8 m of height over long swells, so a 6 m boat saw 9.5° faces at the 95th percentile. 28 / 45 / 90 m with width 0.6 gives 14° (storm 25°) at almost the same height. Raising the crest budget instead would need `SEA_CREST_BUDGET` in sea_waves.hlsl changed too (the shader caps the published Q with its own constant); the spectrum alone is C#-only. Measured with a throwaway Python copy of `WaveSum` (deep water, no travel field): Hs, zero-crossing wavelength, face-slope percentiles along 2 km wind transects; the live check is `SeaWaves.SurfaceHeightMeters` sampled by run_csharp. (2026-12-02)
- [combat] - stun vs stagger (Mark 2026-12-02): the hit-reaction lock is the stun (HitStunSeconds, HostTryStun, ApplyMeleeStunToVictim, melee_block_outcomes.json); the old "initiative" is the stagger (PlayerCombat.Stagger.cs: IsStaggered / HostStagger). A staggered swing's release is slowed by the same tempo: host _active x WindupScale, the blade read on the clip clock (elapsed / tempo), the strike clip at body.PlaybackRate 1/tempo (whole graph, legs too, for the ~0.77 s clip), peers through the synced SwingTempoShown. (2026-12-02)
- [player] - Dodge leap / dodge roll removed 2026-12-03 at Mark's request ("remove the dodge, dodge leap, roll, any of those mechanics and remove the button binds for them and the combat tests for them"): `PlayerMovement.DodgeLeap.cs`, `PlayerAnimation.DodgeLeap.cs`, the i-frames (`IsDodgeLeapInvulnerable`), the combat lock, `leap_test` and the four `Dodge_Leap_*` clips are gone. Jump is a plain jump with Block or Crouch held too; no key combination rolls. It had no control action of its own (it read Block / Crouch + Jump + WASD) and no test case. The Acrobatic Shot augment is kept, with the grounded grace it shared (`PlayerMovement.AcrobaticShot.cs` `WasGroundedWithinGrace`); its clips still come from `Blender/scripts/create_dodge_leap_anims.py`. (2026-12-03)
- [animation] - Own player model, wind-up standing still (2026-12-03): the body was fed the engine body's `sword_wind`, a share of the ENGINE clip's tip distance (`SwordWindArc`) that does 70 % of the draw early and then creeps; on our clips, which have a different shape, that left stretches with almost no movement, and a light fired from ~85 % then popped to the fully cocked frame. Our body now gets its own playhead (`OwnWindShare`): even pace, on the light's cocked frame (clip share 0.75) exactly at the release. A light and a heavy need different cocked frames in ONE wind clip, so the heavy's sits at the end.
- [animation] - Own player model, robotic swings (2026-12-03): measured per frame in `player_rig_v1.blend`, a strike's hips stood still for 8 frames after contact, the chest and empty hand parked, and the return to guard ran on one curve ending on one frame; a wind-up moved every part in lockstep. Cause: every part is keyed on the same table frames. Fix is a re-timing pass on the body channels only (`loosen_body`, `LOOSE_STRIKE` springs / `LOOSE_WIND` time shares in `create_player_anims.py`): chest swings ~11 deg past and settles, head follows ~20 deg then recovers, the empty hand drags ~3 frames. A spring with its steady lag led out of the target time keeps the trunk on time under the blow; tight springs (30+ rad/s) changed almost nothing because the authored stop is not a step.
- [animation] - Own player model on the pawn (2026-12-03): the F punch never showed because it is a one-shot sequence of the engine body, which the own graph does not have; `PlayerAnimation.OwnModel.cs` now maps it to the fist set's left punch. Hand Wraps (`weaponClass` fist) had fallen into the one-handed default. A weapon set fully masks the run's upper body, so a carried weapon looked frozen while jogging: the graph blends the legs' own upper body back in by the `loose` parameter.
- [animation] - anim_test is frame-rate sensitive (2026-12-03): the engine body's right strike reads 23.8 m/s at 60 fps against the 22 m/s hand limit (f40-f42, chest 35 to 20 degrees in one frame at the strike start: the right wind-up is still travelling when the strike is released), yet the same clips and code passed 28/28 at 02:05 and 03:03. Cause not found; nothing in `player_model_new` runs with the toggle off. `anim_test attack` logs every frame of the attack scenarios.
- [model] - Bone sword length (2026-12-03): `bone_sword.obj` is 0.75 m since `Tools/item_models/itemgen/items_held.py` regenerated it (its note: 10 % longer than the 0.68 m club); the committed model was 1.05 m. The wooden club is unchanged at 0.68 m.
- [model] - Clothes for a skinned body are cheapest cut from the body itself (2026-12-03, `Blender/scripts/create_leather_armor.py`): copy the LOD0 mesh, `bmesh.ops.bisect_plane` the hems (new verts get interpolated bone weights), push out along the normals 0.7-2.4 cm, close each hem back to 4 mm under the skin. No fitting or weight transfer, and it followed the pawn's pose in the engine on the first build. A cut plane is infinite: limit its `geom` to one limb's faces (or pre-delete by face centre) or an arm plane also slices the hips. In the engine each piece is a child `SkinnedModelRenderer` with `BoneMergeTarget` = the body (`PlayerModelDemo.Dress`).
- [animation] - Attack clips looked robotic because only spine and arms of them reach the game (the `upper_body` mask); the fix is the graph's `planted` blend (whole weapon-set pose while standing still to attack), not bigger chest twists (2026-12-03). A regenerated `player.vanmgrph` with a new parameter DID take effect on a body created afterwards in a running play session, no restart. When the body lunges, a hand row left at its cocked spot ends up inside the chest and the solver throws it sideways for a frame: add a hand row at the hips-lead key. A level stab at full arm stretch folds the wrist ~80 degrees; keep the elbow bent under the fist. `create_player_anims.py` prints `wrist flexed` per clip - anything over ~30 is one of these.
- [model] - Clothes cut as a skin-offset shell read as tights wherever muscles show (legs); push those verts out to a smooth tube around the limb's axis instead (`trousers` in `create_leather_armor.py`, 2026-12-03). The torso shell was fine as is.
- [animation] - "The dagger's arm just sticks out" (Mark 2026-12-03) was the EMPTY left hand with no key: `Dagger` had a method named `off`, but `Weapon.__init__` sets the instance attribute `self.off = None` (the other hand's place on a shaft), which shadows the method, so `wind_body(..., self.off)` passed None and the hand was never keyed. Renamed `empty_hand`. Seen only on the pawn at 900 px - at 420 px the frames misread as missing trousers. `swing_dir U` used to do nothing with a thrust-on-up weapon (dagger, fist, spear: no cursor side resolves to Forward), so the film showed the previous side; U now means the cursor's up side.
- [combat] - Scav armor (2026-12-03): `EntityArchetype` default profile `ArmorFlat` 10 (and `scavT1.prefab`); entity armor is a plain subtraction (`EntityVitals`, `amount - ArmorFlat`), so the club's 35 lands as 25 = exactly four lights on the scav's 100 health (raised from 80 the same day), Bone Sword 45 -> 35 = three, a club heavy 52.5 -> 42.5 = three.
- [combat] - grapple lockout after a block or a hit: one synced end time (`PlayerMovement.GrappleLockoutEndsAt`, was the hooked-victim cooldown) serves both, extended by `HostApplyCombatGrappleLockout` from `ServerApplyBlockOutcome` and `NotifyGrappleDamaged`; stamina regen waits 2 s after an attack or a block (`VitalsAuthority` defaults + testscene1). A tried "light that misses costs no stamina" (pay on contact) was rejected by Mark the same day as bad design. (2026-12-03)
- [animation] - A wind-up only read standing still (Mark 2026-12-03: "only blends when standing perfectly still"): moving, the weapon set reaches the body through the `upper_body` bone mask, which blended bone-to-parent - the clip's hip turn was dropped and the walk's hip sway turned the whole trunk. The mask now blends rotations in model space (`BlendSpace_Model_RotationOnly`, `create_player_anims.py` write_graph; spine weights 0.5 / 0.85 in `create_player_model.py`), so trunk, arms and head keep the weapon set's direction over any legs. Checked on a strafing heavy in testscene1.
- [combat] - Player hit path = the player model's own strike clips (2026-12-03): `create_player_anims.py` samples grip_r (fists: the punching hand) per strike action into `data/player_strike_blade.json`; `PlayerStrikeBlade.cs` picks the clip the way `PlayerAnimation.OwnModel.cs` does (class prefix, heavy, side; thrust clips only for dagger and spear). Ferals keep `SwordStrikeBlade`. Character space to pawn units: x = -Y*40, y up = Z*40, z right = -X*40.
- [combat] - "Club attacks dont actually follow the path" (Mark 2026-12-03) - the drawn blade and the host's swept blade were two clocks and two poses. Fixed in five parts, each found with `blade_test` (drawn tip vs swept tip per frame): (1) the strike clip no longer plays by itself: the graph's `swing` float is its playhead, set by `PlayerAnimation.OwnModel.cs` from the host's release clock (`PlayerCombat.TryGetHostReleaseClock`, zero = `_startedAtSandbox + _windup`, never the tick time); (2) graph parameters are set in `OnUpdate` (`PreBonesOwnModel`, also called right after the host swing tick) because bones are made between OnUpdate and OnPreRender - set in OnPreRender they show a frame late; (3) a newly selected strike shows its first frame for one update, so the upcoming strike is pre-warmed during the wind-up at weight 0.001; (4) the engine's blend between two 30 fps keys swung blades up to 30 u off (arm and hand twist trade places), so strike clips are baked at 120 keys / s (`create_player_anims.py` `STRIKE_BAKE_FPS`, scene time remap) and `player_strike_blade.json` has one row per baked key; (5) the host tips the hit path by the aim pitch, so the drawn chest and everything on it is turned by the same pitch about the same pivot (`PlayerAnimation.OwnModelTilt.cs`, bone overrides; children of an overridden bone do not follow, the held weapon is placed on the drawn grip). Hotload keeps the cached table objects: after adding a field run `PlayerStrikeBlade.ForceReload()`.
- [combat] - "Crosshair alignment with where the weapons are landing needs serious work" (Mark 2026-12-03) had four causes, measured by `blade_test` as the distance between the swept damaging part and the crosshair's line: (1) the third-person camera sits 12 u to the RIGHT of the body (`PlayerController.CameraOffset` z is a side shift, not height - measured on a live pawn), so a thrust or overhead straight down the body's centre line landed 12 u left of the crosshair: a swing now carries an aim yaw (`AttackReleaseIntent.CombatAimYawDegrees`, owner solves it, host clamps to 25 degrees, `PlayerCombat.GetMeleeAimYawDegrees`) applied to the path and to the drawn upper body; (2) the pitch solve took the tip to land level with the pitch pivot, a club's cut lands 10 u under it: `MeleeAttackPath.Landing` (radius, elevation, the strike's own yaw onto the centre line) is scanned once per weapon / attack / light-heavy; (3) pitch and yaw are solved together (`PlayerCombat.SolveCursorAim`: the yaw comes first in the path's placement, the pitch after it) - solved apart they left 2-4 u looking up; (4) a swing is aimed as a light on the click, one that turns heavy is re-aimed by the difference in landing elevation. The pawn's look-up cap was -40 and clipped a club at a level look: `basicplayer.prefab` `MeleeSwingMinPitchDegrees` is -55. Result: 0-1.9 u on all 144 swings. A measure over per-frame samples reads up to 6 u off a line the blade cut straight through - sweep between samples.
- [combat] - The crosshair aim of 2026-12-03 (entry above) was retired 2026-12-13: Mark wants the crosshair for the grapple (dead centre, just above the head, camera on the body's centre line: `CameraOffset` 256, 18, 0) and the same swing at any look near level. `PlayerCombat.MeleeLookPitchDegrees` gives swing pitch 0 within 12 degrees of the resting chase camera (20 degrees down - a band centred on a camera level with the world felt stiff, "like it doesnt know what level is": his usual view already looks down on the player) and a degree per degree past that band; `SolveCursorAim`, the intent's aim turn, the heavy re-aim and blade_test's crosshair-line measure were deleted. Do not bring back a swing that tips with every small look change.
- [combat] - A spear damages with its metal head only (Mark 2026-12-03): `equipment_profiles.json` `strikeHeadMeters` 0.3 on `spear_flint` -> `PlayerCombat.MeleeStrikeHeadUnits` -> `MeleeAttackPath.BladeFromFist` puts the swept segment's heel that far under the tip instead of at the fist. `blade_test` checks the swept length is the head length.
- [combat] - The 3-hit combo cap, the chained-swing speed-up and the combo-end recovery were removed for good (Mark 2026-12-03); chaining itself (a click in the recovery skips it) stays. Do not bring them back.
- [animation] - "Weapons float in the air for half a second on equip" (Mark 2026-12-03) was the hidden engine body's own held prop: `PlayerAnimation.OwnModel.cs` `HideEngineBody` rebuilt its hidden-renderer list only every 0.5 s, so a newly spawned prop drew in that body's hand until the next rebuild. A change of the held model now rebuilds the list every frame for 0.6 s (`_ownSweepEveryFrame`).
- [animation] - On guard after a swing / hit / guard is 1 s for players (`PlayerAnimation.CombatStanceDefaultSeconds`, was 5; Mark 2026-12-03 "1s at most after an attack"); scavs keep 5 s on their own constant in `EntityCombat`.
- [animation] - Snaps on the player model (Mark 2026-12-03: "blend between every action. EVERY action") had three sources, all in the generated graph / `PlayerAnimation.OwnModel.cs`: (1) one selector held pose + strikes with a single 0.06 s fade, so LEAVING a strike (next wind-up, guard, stun) was a cut - the strike is now a layer over the pose with its own weight (graph float `strike`: up in 0.05 s, smoothstepped out over 0.28 s; `attack` only picks which strike, and stays on the last one while it fades); (2) a cancelled wind-up set `wind` to 0 while its clip was still fading out, so it jumped to its first frame - the playhead is now held unless a wind-up pose is showing; (3) every selector fade was linear - all ease in/out now ([0.5,0],[0.5,1]) and are longer (pose 0.18, body 0.2, weapon 0.25, upper 0.15). Not yet confirmed by eye: films from the MCP camera came out too distant to judge.
- [animation] - "Our rigging is stretching the player when we look up and perform actions" (Mark 2026-12-04): the swing aim turned chest, head and arms by the FULL swing pitch (45-50 degrees at a 25 degree look-up) about the host's pivot, a point in the air, with the two spine bones turned part-way about that same point: a folded-back trunk and the chest 1.4-3.6 u off the spine. What works (`PlayerAnimation.OwnModelTilt.cs`): trunk leans 20 % (max 10 degrees) with each spine bone about its own joint, head 60 % at the neck, arms turned about the shoulder by the full aim then two-bone solved onto the host's path, clavicle raise (max 40 degrees) when an arm is short. Tried and dropped: full aim through the spine joints (arms 8-10 u short of the path), an adaptive trunk lean that searched for reach (lean flipped 60 degrees between frames; the shoulder needs to go UP, which a lean cannot give). `blade_test` now fails any bone length change over 0.1 u; result 0.00 u on all 144 swings, drawn tip within 2.1 u of the hit path.
- [animation] - A clip can pass every key and still break between keys (2026-12-04, `spear_heavy_l`): the rear hand was keyed 0.24 m from the shoulder on frames 5 and 6 but on opposite sides of it, so the interpolated hand ran through the shoulder (5 cm), the arm folded and the elbow swivelled 145 degrees in 8 ms - a one-frame blade jump of 9-10 u that `blade_test` only caught in slow motion (more frames land between keys; run `blade_test` at `TimeScale` 1/6 to stress clips). Fixed in `player_rig_v1.blend` with seven sub-keys carrying the hand round the shoulder at its keyed distance, and that clip is baked at 240 keys / s (`STRIKE_BAKE_FPS_BY_CLIP`). A scan of all 32 strike clips at 1/8 frame steps found no other arm that closes to under 75 % of its keyed reach between keys.
- [animation] - "The spear is like animating twice" (Mark 2026-12-04) was every HELD swing, all classes: `PlayerCombat.TryGetHostReleaseClock` said "releasing" on the frame a light's windup ran out, before the swing's tick turned the still-held swing into a charge; `PlayerAnimation.OwnModel.cs` latched the light strike for that frame and its layer then eased out over 0.28 s on top of the wind-up, so a heavy showed light thrust, re-cock, heavy thrust. Found by logging the graph parameters per frame (pose / wind / attack / strike), not by looking at clips. Fixed with `StrikesWhenWindupEnds` on the host swing; blade_test now fails on any strike weight while the swing is held.
- [animation] - Held weapon turned the wrong way round (Mark 2026-12-04, "weapon is exactly backwards during the damage phase"): `PlaceOwnHeld` only pointed the model's head up the grip bone; the turn about the handle came from each model's export, right for the stone axe and bone sword, 180 degrees off for the reforged axe and reforged sword. `HeldModelFit.EdgeDir` now goes onto the grip's +Z (`OwnGripEdge`), the axis the cut clips lead with. Measure, do not eyeball: blade_test's "edge leads the cut" is the cosine between the drawn edge and the tip's travel across the blade.
- [model] - Player body shading (Mark 2026-12-09, "faceted in game"): shaded flat per triangle the diagonal cuts show as a zigzag ("so triangular"); `player_body_build.quad_normals` pairs the triangles back into four-sided faces (bmesh `join_triangles`) and both halves get the one normal, baked as custom normals (`SHADE_SMOOTH` 0). The painted texture never had triangles in it: check with lighting off before repainting.
- [model] - Rumple's sculpt on our skeleton (2026-12-09): `Blender/scripts/create_rumple_body.py` poses his Mixamo rig joint on joint with ours (limbs turned to our bone directions, trunk / head / feet only moved), applies it, renames his vertex groups to our bones and copies `player_body_v3.vmdl` with the mesh swapped -> `models/player/rumple_body/rumple_body_v1`. His weights are kept as they are. Console `rumple_body 0|1` (`GameHacks.RumpleBody`, off by default) draws players with it; `PlayerAnimation.TickOwnModel` rebuilds the body when the path changes.
- [animation] - Bone sword held backwards (Mark 2026-12-09): the round 11 model was exported with its teeth on obj -Y (the old one had them on +Y = engine +Z, the side the cut clips lead with), and `HeldModelFit` takes the side of the head that reaches furthest from the handle as the edge, which on a blade that sweeps back is its back. The model is turned half a turn about its length (`BONE_SWORD` in `Tools/item_models/export_approved.py`) and its profile carries `heldEdgeFlip` (`EquipmentCatalog.HeldEdgeFlipped`, read in `HeldModelFit.FromModel`). Any swept one-edged blade needs that key.

- [animation] - Bone sword still backwards after that fix (Mark 2026-12-09): the model and JSON were right, the running editor was not. `equipment_profiles.json` and the C# that reads `heldEdgeFlip` were written in the same second; `EquipmentCatalog` re-read the JSON (hash check) with the OLD code, then the hotload added an empty `EdgeFlippedModels` set and the unchanged hash never refilled it, so `HeldEdgeFlipped` stayed false and the sword was held by its back in every attack. `EquipmentCatalog.ForceReload()` (run_csharp) fixed it live; blade_test then showed the teeth leading every bone sword cut (L 0.94, R 0.97, U 0.99). A new JSON key plus its new reader in one change needs a ForceReload or an editor restart before judging.
- [player] - "I dont see the grapple or the rope shoot out from the player" (Mark 2026-12-09): the player model swap hid them. `PlayerAnimation.OwnModel.cs` `HideEngineBody` turns off every other renderer of the pawn, and the gauntlet, hook and rope segments are plain pawn children, so they were swept too; they were also still strapped to the hidden engine body's forearm. Now the sweep skips them (`IsGrappleGearObject`) and `PlaceGrappleGear` runs after `TickOwnModel`, on the player model's drawn left wrist / elbow (`TryGetOwnLeftForearm`; ferals and first person keep the engine arm). Any new prop parented to the pawn needs the same exemption or it never draws on players.
- [animation] - Bone sword teeth sideways through the wind-up (Mark 2026-12-09): the strike clips hold the edge on the blade's travel (blade_test 0.94-0.99), but the `onehand_wind_*` clips left the edge free, so the cocked frame sat 25-105 deg off the strike's first frame and rolled over at the release. `create_player_anims.py -- cock onehand_wind_r ...` now ends the weapon hand + elbow of a wind-up on the first frame of its light strike (at `LIGHT_AT`) and its heavy strike (last frame), turning there from on guard; 0 deg left on all six. Filmed with `swing_demo 0.25 1 2 sword_bone` + `Tools/sbox_film.py`. The light left strike itself still rolls ~50 deg in its first two frames.
- [animation] - A `blockout --force` of the one-handed swing clips on 2026-12-09 (new body mesh, lowered side-cut rows) came out rough: `onehand_wind_r` moves the empty left hand 95 cm in one frame (f18-22, `fix_hands` keys), the edge turns up to 47 deg a frame, and `onehand_light_l` / `onehand_heavy_l` trail the edge in part of the cut (lead min -0.96 / -1.00 offline); the clips stored on 2026-12-04 move 1-3 cm a frame. Compare per-frame hand / elbow / edge motion before and after any re-block, and prefer a pass over the stored keys (`cock`, `loosen`) for a small change. A full `export` also rewrites `player_strike_blade.json` from the rig file as it stands, so after exporting only non-strike clips put the table back. Order when re-blocking wind-ups or strikes: blockout -> `cock` -> export.
- [animation] - Two sessions wrote `player_rig_v1.blend` at once (2026-12-09): another session's Blender had the file open for minutes and saved it one second after this session did, carrying an older state of nine clips. Before saving the rig file check no other Blender is running (`tasklist`), keep a copy first, and repair single actions by appending them from the copy rather than restoring the whole file.
- [animation] - The cause of that rough re-block, and the lowered side cuts (2026-12-09): the body the solver keeps hands out of (`Poser.solid_faces` in `create_player_anims.py`) is every face not weighted to an arm bone, and the new body's `shoulderfold_*` / `elbowfold_*` skin was not in the arm list, so the arm's own skin counted as body and `fix_hands` pushed the empty hand out of it (95 cm in a frame, 17-28 cm reach errors). With the fold bones in the list the same clips have 0 cm reach error and the empty hand moves at most 12 cm a frame. Any new helper bone on the arm must go in that list. The `STRIKE` / `WIND` "l" and "r" rows now start with the blade laid back at shoulder height (tip 1.47 m, was 1.95 m over the head) and come down evenly to 0.83 m; order is blockout -> cock -> export.
- [animation] - Run feet toed in (Mark 2026-12-10: "the feet look to be in bad orientation"): the CMU captures' ankle frame sits 19-28 degrees off our foot bone (46 on walk_b's left), so every baked cycle planted its feet 6-23 degrees toe-in. `foot_fix` in `create_player_mocap.py` measures that offset per foot on the flat-footed frames (outliers dropped) and bakes it out, leaving `TOE_OUT` 5 degrees; `RUN_FIST` closes the hands above 3 m/s. Measured after: stance yaw 6-10 degrees out on both feet. (2026-12-13)
- [animation] - "The biceps are like swaying" in the run (Mark 2026-12-13): the bake damps the chest's captured twist (`TRUNK_SWING`) but placed the arms in world space, so the arms kept the whole twist against a chest that no longer made it - each elbow flared 0-22 degrees and the upper arm rolled 45-49 degrees a stride. `bake` in `create_player_mocap.py` now takes elbow and wrist in the captured chest's frame and sets them on our chest, keeps `ARM_SWAY` 0.2 of their sideways travel, and eases the elbow poles round the loop (`POLE_SMOOTH`; the 5 degree elbow ring and the push out of the body made single-frame jumps). After: roll 9 degrees right / 23 left, flare 6-16. Running Blender bakes while blade_test runs starves it of frames ("1/1 frames" FAILs) - bake first, test after.
- [animation] - A value the game already eases must not go through the graph's Spring damping as well: the duck blend and the grapple dangle Blend2D did (tension 60 / damping 8, about 1 s to settle), which was Mark's slow crouch and slow sway. Both nodes are `NoDamping` in `write_graph` now; crouch is fully down in 0.17 s on film, the lean value crosses from -0.5 to +1 in 0.25 s. The lean also had to be bigger to read from the chase camera: feet lag 0.40 / 0.42 m and 18-20 degrees of hip in `grapple_dangle(lean)`. (2026-12-13)
- [animation] - Own body, heavy morph: `OwnModel.cs` picked pose 3/4/5/9 straight from the side, so a morph was a cross-fade of two cocked poses ("blends the 2 attacks together"). `_cockViaMid` / `_cockMidUntil` now put pose 10 (`<set>_swap_mid`) in between when the side crosses the body, every class; `MorphTravelSeconds` uses `OwnPoseBlendSeconds` 0.18 s for players (settle 0.18 s same side, 0.305 s across). To film a morph from a script the owner's `PlayerAnimation.MorphCockedSwing` has to be called too: `HostTryHeavyMorph` alone skips the local driver's pose. (2026-12-13)
- [animation] - Grapple arm "cranked behind us": `SolveGrappleArm` only posed the hidden engine body, the own body played `grapple_dangle`'s arm straight up. `ApplyOwnGrappleArm` (`PlayerAnimation.OwnModelTilt.cs`) solves the left arm to the anchor on the own body after the swing tilt. Filming a hang from run_csharp: lift the pawn in one call and hook (`TestHostHookSurface` by reflection, a `grapple`-tagged static box) in the next - a hook in the same call as the lift is dropped as a teleport. (2026-12-13)
- [model] - The leather set's shells are cut from the body mesh, so a body rebuild leaves them stale: after the 2026-12-08/10 rebuilds the Dec 3 shells let skin through at the back, knees and arms. Re-run `create_leather_armor.py` after every `create_player_model.py` build. Never rebuild a model a playing scene is drawing: doing that under play crashed the editor (mimalloc heap overflow, 2026-12-13).
- [lighting] - "Pixels all one colour" on the player body (Mark 2026-12-09, Valheim screenshot): `PixelTexelLighting 1` in `player_body_v3.vmat` (written by `create_player_model.py` `write_vmat`) lights once per texture pixel; `PixelFlatShading` stays 0 because the per-quad flat normals are baked in the mesh.
- [model] - Eyes on the own player body (Mark 2026-12-09): `sink_eyes` in `create_player_model.py` runs BEFORE `lay_uvs`, takes out the head faces under each eye and puts in a grid: one four-sided face per letter of `EYE_PIXELS` (6 x 3: white, brown, black only), a ring `EYE_SLOPE` wide that slopes down to it (`EYE_SUNK` 2 mm, `EYE_BULGE` 0.8 mm), and triangles (constrained Delaunay) out to the hole's edge; the right eye is built as the exact mirror. Tried and dropped: a 5 mm box with walls ("sunken in far too much"), and cutting the eye's lines through the head's own faces with `bisect_plane` (left slivers thinner than a pixel that no pixel can lie on). `draw_eyes` paints by where each pixel sits on the body, not by image position.
- [model] - Face edges on pixel edges (Mark 2026-12-09: "the edge of a face is the edge of a pixel", "the WHOLE requirement"): `lay_uvs` `snap()` joins the corners an upright edge links into one image column and those a level edge links into one row, each on a whole pixel, spaced by the face's real width in whole pixels (min 1). Only edges of four-sided faces draw lines; a four-sided face = two triangles sharing the longest edge of both (`bmesh.ops.join_triangles` pairs them wrongly: it took diagonals for edges and merged neighbouring columns). A piece whose faces run askew to the image is retried at 22 / 12 degrees, then plain corner rounding. Result: 80 % of edge length exactly on pixel edges; torso front / back, arms, legs, head front fully gridded; feet, thumb, pinky only rounded; 130 of 4,952 half-body triangles have no pixel of their own.
- [combat] - "Stamina drains too fast by far" (Mark 2026-12-09) was not the swing costs alone: no regen runs during a swing and the after-attack / after-block delay (then 2 s) restarts on every swing or blocked blow, so the bar never refilled inside a fight. Mark's target: 20 attacks or blocks to empty. Costs went from a quarter to a seventh of the damage budget (oneHanded 9 / 13 -> 5 / 8, block 8 / 18 -> 5 / 10) and both delays to 1 s (`VitalsAuthority` defaults + testscene1, which carries its own copies of the class rows and the delays). Scav `staminaReserve` rows in `scav_combat_styles.json` were left as they were.
- [model] - Valheim-style eyes and folded faces in the pixel layout (Mark 2026-12-09): a 6 x 3 block of square eye pixels read as "minecraft eyes"; the eye is now `EYE_PIXELS` one row of 5 (white, brown, black) whose faces are stretched into a narrow almond slanting down toward the nose (`EYE_HALF`, `EYE_SLANT`, `eye_shape`), still one face per pixel. `lay_uvs` `snap()` also folded a few faces over at the top of the thigh (striped briefs edge on the buttocks): corners of a folded or squeezed-out face are now let off the lines and placed by the average of all their neighbours (first-neighbour placement kept folding them); the eye grids' vertices (`EYE_VERTS`) are never let off. Per-piece result is printed as `[player]   piece ...`. (The lips looked wavy in one flat-lit render after this change; straight again after the next regenerate.)
- [model] - Face planes on the own player body (Mark 2026-12-09): an eye slanting up 2.2 mm at the outer corner under a level brow "looks asian". The eye is now near level (`EYE_SLANT` 0.5 mm) and the BROW slants: `player_body_build.brow_line(x)` (low by the nose, peak two thirds out, short fall to the temple) drives the brow ridge, the socket hollow under it (deepest by the nose) and the painted socket shade plus a darker band right under the brow; cheekbone moved up and out (x 0.054, z 1.618, 5 mm). Reference used: the sculptors' planes of the head (Asaro) and Mark's Valheim screenshots. The head's rings are about 1 cm apart there, so the slant is carried mostly by the paint.
- [model] - Own player face, 2026-12-10 (Mark's marked-up wireframe): eyes raised 1 cm (`EYE` z 1.640, `brow_line` +9 mm, nose ridge top to 1.666 or the brow overhangs the bridge and the AO paints a dark patch there); the eyeball stands upright (each column's top and bottom share one depth, `sink_eyes`); the nose's underside runs straight back and meets the face flush at the ring under the nose (it stopped 9 mm proud). Pixel layout: a piece can hold several sets of lines that no four-sided face joins (the eye grid in the face); laid independently they landed on top of each other after the eye moved (eye pixels unpainted, 4 of 10). `snap()` now lays the largest set first and hangs each other set on it by the edges that join them.
- [model] - Own player eyes, 2026-12-10: Mark sketched a four-sided eye (tall at the outer side, top edge running down to the nose, sides leaning out) and called the almond too small. `EYE_QUAD` holds its four corners, `EYE_PIXELS` is 7 x 2 (26 mm wide), `eye_point(u, v)` stretches the grid to it. A leaning grid laid inside the head's front piece folded the faces around it over the eye's pixels (jagged eyes); the eye grid is now its own texture piece (`("eye", "F")` in `lay_uvs`), which fixed it. Same day Mark asked for the eyes all blue (no white, brown or black): `EYE_COLOURS` holds one blue. The eye piece is picked by position (`in_eye`, the quad grown by the slope), not by `EYE_VERTS`: those vertex numbers do not survive to `lay_uvs` (only 22 of 72 triangles matched, which left skin-coloured notches in the eye). The nose then looked blotchy in flat light: unrolled at real width it is wider than its footprint from the front, so its pixels were shared with the cheek's. Mark also asked for a tighter nose: `player_body_build.nose_shape` (tip 16 mm out, wings 26 mm wide; Mark found 24 / 36 and 18 / 28 too big and 14 / 23 a bit small), and the faces inside it are their own piece (`("nose", "F")`, only 4 triangles a side at this size). The flat-lit nose is clean again; the slimmer nose did most of that.
- [tools] - Python `ThreadingHTTPServer` on Windows lets several copies listen on the same port (it sets SO_REUSEADDR, which there means sharing): three TaskList servers ran at once on 8770 and the page reached old code at random, so a row added under a system landed at the top level (2026-12-10). `Tools/task_list/server.py` now binds with SO_EXCLUSIVEADDRUSE and a new start asks the running copy to quit (`/api/quit`). The tuning editor server has the same stock bind.
- [model] - Own player nose, 2026-12-10 (after 24 / 18 / 14 / 16 mm tries Mark: "not pointy enough, like they got hit in the face", underside "diagonally downward to the face"): the tip is on the HEAD ring `NT` (`NOSE_TIP_Z`) and stands 24 mm out; the ring `NB` was raised to 4 mm under it and gets no relief, so the underside is one level plane back to the face (`player_body_build.nose_shape`). The nose's faces (22 a side) are their own texture piece, `in_nose` in `lay_uvs`, or its pixels are shared with the cheek's (blotchy in flat light). Limit: the head's columns are 1 cm apart there, so the tip is one vertex wide and the nose has no modelled wings. The viewer's pose files (lod4-7, rig4-7) must be re-exported with every body regenerate or the poses show the texture on the wrong faces.
- [vehicles] - Vehicle blueprints (2026-12-13): a vehicle's parts are its prefab's direct children named in `build_pieces.json` `vehicleParts[].object`; the scaffold child is DISABLED in the prefab and `Vehicle.ApplyConstructionLook` enables it only while `IsUnderConstruction` (so `vehicle_spawn` and the build icon render never show it). Hover visuals are found by child NAME (since the Skiff look v2, 2026-12-15: `Rotor`, `Crank`, `Tiller`, `Wing_L`, `Wing_R`; the flower petals, core, linkage and drive lean are gone).
- [vehicles] - A pawn's rigidbody weighs 500. The hover lift spring is set by frequency, so its stiffness scales with the hull's mass: the 400-mass Skiff sagged 0.7 m with one player standing on the deck, 2500 (the hover platform's mass) sags 0.1 m (measured in testscene1, 2026-12-13). Give any hover vehicle players stand on a mass of a few thousand.
- [vehicles] - The vehicle focus ray starts at the third-person camera (`BuildViewCamera.TryGetViewRay`), about 0.7 m in front of and above the pawn's eye line, so a 3 m reach falls short of a big hull: a vehicle BLUEPRINT is traced at Blueprint Build Reach (6 m), a finished vehicle at its Use Reach (`PlayerInventoryInteraction.Vehicle.cs`, 2026-12-13).
- [ui] - A HUD class added by a hotload is never built in a play session that started before it (`PlayerScreenHud` builds its panels once): a new HUD panel needs a fresh play start before it can be judged.
- [harvest] A picked plant's drop takes the plant's renderer object transform (rotation and per-axis WorldScale), not a clamped float. A 4x cap on the drop scale made any plant scaled past 4x drop smaller than it stood. If a picked plant still drops the wrong size, the console warning `[PlayerHandHarvest] '...' is not listed` names the model that needs a row in data/item_world_models.json. (2026-12-14)
- [networking][terrain] Anything the host traces or resolves by key near a client (building support, drops, chopping, mining, digging, grapple, scatter keys) needs that chunk loaded and enabled on the host; streaming must not be centred on the host camera alone. Disabled scatter unregisters from `WorldScatterIdentity.ByKey`, so hide it with a render-excluded tag, not `Enabled = false`. (2026-12-14)
- [animation] Host melee, block and arrow logic is procedural and collider-based; don't add host gameplay that reads bones of far pawns. (2026-12-14)
- [hub] testscene1's `JungleGymParent`, measured from the scene JSON at 40 u/m (2026-12-14): 1729 `models/dev/box.vmdl` boxes, every one 25 m x 0.625 m x 0.625 m with a BoxCollider, tagged `grapple` on their parent; a 25 m lattice of 18 x 8 nodes, 5 levels (z 0..100 m, the bottom level half in the ground); x / y bars are centred ON the nodes (12.5 m past the end posts, 450 x 200 m = 90,000 m2 footprint) while posts run node to node, and two posts sit off the grid overlapping others. The hub's trial gym is that lattice rebuilt clean in `generate_hub.py` (`GYM_*`). (2026-12-14)
- [hub] `generate_hub.py` writes positions with `%.4g`, so anything past 1000 units (25 m) from the hub origin snaps to 10 units (≤ 12.5 cm). Sizes are exact; raise the precision if fine geometry ever misaligns. (2026-12-14)
- [vehicles] - The world save (`WorldBaseSave`) wrote a vehicle's pose, health, hover height and storage but not its blueprint state, so a half-built Skiff came back complete after a reload. `VehicleRecord.BuiltParts` / `PaidParts` (only on a blueprint) and `Vehicle.HostApplySavedConstruction` put it back; the ground hold in `Vehicle.Save.cs` leaves a blueprint's body frozen. Checked in terrainTest: 2 of 4 parts built, save, reload, still 2 of 4 on its supports. (2026-12-14)
- [vehicles] - Skiff pull start (2026-12-15): the rotor speed used to be advanced separately on the simulating machine and on every viewer from the engine flag, so a client driver, the host and the viewers could disagree on when it lifted; it is now one host-synced `HoverRotorSpin01` that the lift (`cruise x speed` while not running) and every visual read, and holds on a handle are one begin + one end RPC with the host timing them (`Vehicle.HoverEngine.cs`). The brake parts' axes come from `Tools/item_models/skiff_models.py`: model axes = engine axes, the lever's and the shoe arm's pins lie along Y, so both swing by `Rotation.FromPitch` (+ tips the lever top toward the bow; + presses the shoe into the drum). `HostApplySaved` clamps a saved hover height up to the minimum, which is harmless for a crank hull only because a stopped one takes `min( target, cruise x speed )` on its first step. Not yet checked in the editor. (2026-12-15)
- [terrain] - Testing a save and reload in terrainTest: the scene is a scratch world and wipes its save at every play start, and a `ScratchWorld = false` set on the editor scene does not reach play. Call `Survival.WorldSessionState.BeginLoadWorld( "TestWorld" )` in edit mode right before `play_start` (the main menu's path): the wipe is skipped once. `BuildAuthority.HostPlacePiece` from a script does not set `BuildPiece.InWorldSave` (only a player's placement does), so set it or the piece is not saved. (2026-12-14)
- [hub] - The arena stands never actually sat anyone: a stands seat has no seat object, and `PlayerMovement.EnterSeatLocal` ran `SetParent( null )` then compared `Parent` (the Scene, never null) with it, fell into the "could not parent" warning and threw on `seatGo.Name`. The host flag said seated while the pawn stood free with colliders on. Parenting is now skipped for a pinned seat (`PlayerMovement.Vehicle.cs`). Checked with a scripted 1v1 of two `basicplayer` clones queued through `ArenaSession.HostTryQueue` and the host pawn in a row zone: seated 4.1 s after the countdown, pinned on the seat, look and camera still turn, Jump / Use put the feet 0.9 m in front, released when the match ends. (2026-12-14)
- [hub] - After a merge lands while the editor is open, the editor can keep serving the assets it had loaded: `hub` spawned the old hub (layouts off, no stands) until `asset_compile prefabs/hub/hub.prefab`, and a joining client was told to fetch a shader the merge had deleted (`jungle_gym_depth.shader_c`) and loaded with error materials. Restart the editor (or recompile the asset) before judging merged content. (2026-12-14)

- [hub] - A seat against a wall jams the third-person camera: the stands' benches were 0.9 m in front of the 2.5 m riser of the next tier, so a seated spectator's camera had 0.7 m of room and sat inside their own head. A trace back from the seated eye gives 0.7 / 1.3 / 1.8 / 2.2 m of room with the seat 2.1 / 1.5 / 1.0 / 0.6 m from the tier's front edge. The bench line is now 1 m from the front (`generate_hub.py` `bench_front`), the stand-up step 0.55 m so the feet stay 0.45 m short of the edge; measured seated: camera 1.9-2.1 m behind the head, over 6 m looking 30 deg down. (2026-12-14)
- [voxel][building] Voxel strokes change the field synchronously on the host, but the chunk colliders arrive later (`VoxelChunkSet` builds meshes on workers; the heightfield collider stays until the column is `Swapped`). Anything that physics-probes the ground right after a stroke sees the old ground: wait for `column.Swapped && column.Set.Settled`, or read the field (`IsGroundSolidMeters`). (2026-12-14)
- [terrain] Clover forest spacing lives in the scenes (main.scene, terrainTest.scene), not the C# defaults; changing the tree grid or patch wavelength moves felled-tree save keys, so start a fresh world after such a change. (2026-12-14)
- [networking][seats] `GameObject.SetParent( null )` parents to the scene, so `Parent != null` is always true afterwards; a pinned (unparented) seat must skip the parent step. (2026-12-14)
- [ai][arena] - Nav XY bounds (2026-12-14): no nav generates outside `NavMesh.Bounds` XY, so a tile rebake there comes back empty. A hand-built scene's nav bubble (±150 m round the first pawn) never reaches the hub (3 km under the map, coliseum at hub-local (0, 270 m)), so every arena layout stamp / clear rebaked an empty area, `TickTileVerify` read that as a broken tile rebake and switched the session to full regenerates (~0.55 s each, "structure outside nav XY bounds"). Structure bakes are now clipped to the XY bounds and dropped when wholly outside (`BuildNavMeshSync.TryClipToNavXY`); arena layouts bake as one group (`OnStructureGroupChanged`). Not run in the editor yet.
- [networking] - The client's `requested missing file: shaders/environment/jungle_gym_depth.shader_c` warning survives a full recompile of the material (which now uses `hub_surface`) and does not block the join; the 13 Dec editor still lists the deleted shader somewhere, an editor restart is the untested fix. (2026-12-14)
- [grapple][vehicles] - The hook left a driven Skiff behind because `FindGrappleRideCarrier` looked for colliders on the hit object only. `Scene.FindInPhysics` and traces return the object that owns the physics body (the Skiff root with the `Rigidbody`), and every Skiff collider sits on a `Part_*` child, so the root had none and the anchor stayed a fixed world point. Both ride lookups (`PlayerMovement.GrappleRide.cs`, `HostBindGrappleAnchor`) now search descendants; measured on a Skiff at 400 u/s the anchor stays at one skiff-local point. `grapple_test`'s sled had its box on the root, which is why the suite passed; the sled's box is now on a child. (2026-12-14)
- [grapple] - A hook only followed what it hit when that was a simulated `Rigidbody` (the ride lookup walked up to one); on anything else - a keyframed / scripted object, an animated or skinned one - the anchor was a world point, so a moving object left the rope tied to the air until the 0.75 m drift check dropped it. Every surface hook is now tied on the host to what carries its collider (ridden body, else nearest bone of a skinned model, else the collider's own object; `Collider.Static` and `terrain` keep the world point) and synced as object id + bone name + local offset, re-evaluated on every read on every machine (`PlayerMovement.GrappleAnchor.cs`, one lookup replaces the separate ride probe). A non-body object anchor keeps the fixed-anchor swing while still and uses the tow rope while it moves, so static feel is unchanged. Written without the editor: `grapple_test` has new cases (moving block, static collider) that have not been run yet. (2026-12-15)
- [building] - `pixel_lit.shader` ignores `ModelRenderer.Tint` (it reads only its `PixelTint` attribute) and writes opacity 1, so the old blueprint tint with alpha below 1 only moved the piece to the translucent pass: solid wood that other objects drew through. Blueprints now swap every renderer to `materials/building/blueprint_ghost.vmat` through `BuildPiece.ApplyBlueprintGhost`, vehicles under construction included. (2026-12-14)
- [harvest][model] - The hand-harvest stone's size is owned by its model: prefab scale 1, scatter 0.8-1.3. `Tools/item_models/export_approved.py` writes it with `STONE_SCALE` 1.0 (0.31 m, `stone_drop1-4_v3`), the other drops keep `DROP_SCALE` 2. The same four models are the inventory drop and the mined rocks' `ChipModels`, so those halved too. (2026-12-14)
- [animation][vehicles] - The own player body played `sit` in every seat; `VehicleSeat.Standing` was read only by the engine human path (`PlayerAnimation.Vehicle.cs`). `PlayerAnimation.OwnModel.cs` now keeps the idle in a standing seat and zeroes the move parameters while seated, because the controller reports the vehicle's speed and that played a walk cycle on the Skiff. (2026-12-14)
- [networking] - Joining main.scene works since c0f95f5b (checked 2026-12-14 through mainmenu > Create World with the lobby up and `-joinlocal` clients): the joiner gets the host's seed, voxel strokes and scatter rows, its own networked pawn by pod, ground under it on both machines 400 m from the host, and its saved spot on a return. From launch to pawn took 130 to 160 s on a first visit and 50 s on a return. Before that commit a joiner got no pawn and no ready world (no networked session object in the scene).
- [networking] - Test traps with joined clients: `Start-McpClient.ps1` picks the instance id from the count of running `sbox` processes, so a relaunch while another client is up reuses that client's fake Steam id and is treated as a session-only new player (close all clients first to come back as the same player). Dropping a pawn from 60 m kills it by fall damage and the respawn at its pod landing looks like a failed teleport; place it 1.5 m over `TerrainWorldManager.TopSurfaceZMeters` and set the position on the owner's machine. (2026-12-14)
- [player] - Unstuck, fall rescue and respawn without a bed go to that player's pod landing spot in main.scene (host and joiner, checked 2026-12-14); with a claimed bed Unstuck goes to the bed's respawn point. Second use answers `Unstuck is used up in this world.`
- [save] - Loading a world used to reset its autosave settings to 5 min / 10 kept (e8471b08: `TerrainWorldManager.BuildWorldRecipe` did not copy `AutosaveMinutes` / `AutosavesKept`). Fixed upstream in 0fc88416; re-checked 2026-12-14 on 82ff9fe7: `world_save_settings 1 3`, pause-menu Save, quit to menu, Continue, world.json still 1 / 3.
- [testing] - Static catalogs keep their old rows across a merge + hotload: after pulling the commit that renamed the hub race to `hub_jungle_gym`, the long-running editor still had `hub_grapple_bars` and `HostTryStart` rejected the race until `TimeTrialVariationCatalog.Reload()` (or `tuning_reload`). After a merge that changes data JSON, reload the catalog or restart the editor before judging a result (2026-12-14).
- [testing][save] - The host's character is player-scoped since f550374e and follows it into every scene, testscene1 included. A test character left with a full hotbar made `combat_test` fail its setup there (`could not equip club_wood from the hotbar`, 7/8); the state is `2Tgames/players/<steamid>/character_state.json` in the sbox data folder (2026-12-14).
- [save][building] - Test traps: `BuildAuthority.HostPlacePiece( scene, ... )` does not set `BuildPiece.InWorldSave` (only the hammer path does), so a piece placed that way from a script is never written to bases.json; set the flag by hand. `BuildNavMeshSync.RebakeMode` is a static that survives play sessions in the editor: after one "falling back to full regenerate" it stays Full until `nav_mode tiles`.
- [ai] - `dig_test` `tunnel_nav` fails on 83fb6311 (2026-12-14, twice on fresh terrainTest sessions: both paths Partial, ends 282-516 u off) and fails the same with 21d0901b's five files put back to their parent, so the arena nav commit is not the cause. Cause not found. Start play and wait ~45 s for the terrain before `run_tests.py dig_test`, or setup fails.
- [building][vfx] - The first blueprint ghost (alpha-blended `hub_glass.shader`, no depth write) showed in testscene1 and was completely invisible in terrainTest: a Skiff blueprint 6 m from the camera drew nothing, and probe boxes with `hub_glass.vmat` and `vfx_unlit_tint` vanished the same way, against grass, trees and sky alike. Turning off the fog pass, the sea, far trees, AO, bloom and tonemapping changed nothing, and flagging the scene objects translucent did not help: the grass, leaves and sky draw after such a pane and paint it out (same as the hub portal row under [vfx]). A blended pane that writes depth shows, but as a flat pale fill, because those late draws are cut out behind it. What works: `shaders/blueprint_ghost.shader`, opaque + `clip` + depth, keeping only world-grid lines (10 u apart, 0.7 u wide) and the edge-on rim of each face, so the real scene shows through the holes. Test see-through materials in terrainTest, never only in testscene1. (2026-12-15)
- [ai] - `EntityBrain.HostProvoke( player )` writes `_target` before it checks the state, so calling it on a feral that is already Attacking someone else switches its target anyway. The party raid director (`Code/Raids/PartyRaidDirector.cs`) re-provokes its pack every second only while a feral is Idle / Wander / Searching (`EntityBrain.CurrentState`). Read from the code, not tested in the editor yet. (2026-12-15)
- [combat] - There is no single host "attack started" hook: melee swings (`ServerStartMeleeAttackAction`, also used by entities and the training dummy), bow shots, bola throws, the shove, the Deadshot volley and the Downward Strike dive each have their own host path. Party raids note an attack in all six (`PartyRaidDirector.HostNoteAttack`); a new attack kind needs the same one line. (2026-12-15)
- [items][harvest] - The 1.5-5 rad/s scatter roll was not the whole spin (PC test 2026-12-15): elm wood and resin still turned at 2-22 rad/s because a round piece tossed along the ground at 25-55 u/s rolls (spin = speed / radius, ~18 rad/s for a 3 u radius), and a picked mushroom popped upright onto a 20-36° slope pivots on its uphill edge and tips (109-178°). Fix: no spin on the toss, and the first collision zeroes the spin and sets angular damping 30, so the piece slides to a stop on friction and the rest check freezes it. (2026-12-15)
- [networking] - A loose file read through `FileSystem.Mounted` reaches a joining client only if the `.sbproj` **Resources** list names it (the host sends compiled `_c` files by itself, nothing else). The PC test 2026-12-15 showed a joined client with the label `v0.0.0` (`data/build_label.txt` is not `data/*.json`) and "no puff texture" for `smoke_puff.png` (also the bees' `bee_dot.png` and the fire sprites). Added `data/*.txt`, `materials/environment/shared/*.png` and `.../fire/*.png`. A new loose file a client must read goes on that list. (2026-12-15)
- [ui] - `$"v{global::Game.GameBuildLabel.Display}"` does not compile: inside an interpolation the ':' of `global::` starts a format specifier (error "The name 'global' does not exist", reported on a generated line number). Build the string outside the braces (`Code/UI/GameBuildLabelHud.cs`). (2026-12-15)
- [testing] - After a `git pull` the editor keeps the scene tabs it already had open: playing testscene1 ran the pre-pull scene (no `BuildLabel` object) until the tab was closed and opened again (`close_scene` + `open_scene`). A joined `-joinlocal` test client cannot read raw data files: its build label shows `v0.0.0` and `SmokeColumn` logs "no puff texture" for `smoke_puff.png`. (2026-12-15)
- [networking] - Engine source (Facepunch/sbox-public): `Networking.CreateLobby` sets the network system synchronously (`IsActive` true straight away); a lobby's privacy and visibility cannot change after it is created (LobbyConfig: Privacy Public / Private / FriendsOnly, Hidden = off the server list only, MaxPlayers, Password, DestroyWhenHostLeaves - default false hands the game to another player); in the editor the privacy is replaced by the editor's own lobby privacy (Private by default). `GameObject.NetworkSpawn` works offline (offline `Connection.Local.CanSpawnObjects` is true: `Networking.IsHost` is true with no system) and registers the object with the scene; `Connection.Local` keeps its id when a host opens a lobby (only a joining client's handshake replaces it). `Component.INetworkListener.AcceptConnection( conn, ref reason )` returning false refuses a joiner. (2026-12-15)
- [networking] - Rocks, sticks and levite rocks are not networked: every machine plants them from the seed around its own camera (Prop Objects Range 128 m, small ones drawn within Pickup Visible Range 60 m). The host also plants around each remote player (RemoteGround), so a host-vs-client count past ~50 m differs by design; within 40 m they match (PC test 2026-12-15). A count mismatch there is not a sync bug. (2026-12-15)
