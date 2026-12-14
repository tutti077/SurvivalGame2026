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

## [model]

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

## [networking]

- [networking] - A joined client does not know other players' health: pools go only to the host and the pawn's owner
  (`RpcVitalsSync` is `Rpc.Owner`), so `PlayerVitals.CurrentHealth` reads 0 for every other player on a client. A
  client-side "is the target alive" check silently blocks the feature; that was why clients could not grapple anyone.
  Skip the check on the client and let the host decide. (2026-11-24)
- [networking] - The automated suites (`grapple_test`, `combat_test` …) drive host-owned pawns, so they cannot catch a
  bug that only exists on a joined client. Those need a real second client. (2026-11-24)

## [editor]

- [editor] - Saving a shader (or a material that recompiles one) while someone is playing stops their play session.
  Check the editor is idle first, and never save shaders mid-play. (2026-11-24)
- [editor] - Swapping a texture atlas together with the mesh UVs that read it cannot be done under a running play
  session: geometry already built keeps the old UVs on the new atlas. Stop play, switch both, play again. (2026-11-24)
- [editor] - The day cycle has no console command for an arbitrary hour (only `cycle_day` / `cycle_night`). In play,
  `run_csharp` with reflection sets `EnvironmentDayNightCycle.CycleTimeSeconds` and calls `ApplyVisuals( true )`; wait
  ~25 s for exposure before measuring. (2026-11-24)
- [editor] - When the in-app sbox MCP shows "failed to connect" the editor is usually still reachable through
  `sbox-cli.exe --call <tool> '<json>'` from the project folder. `run_csharp` only sees a scene while play is running. (2026-11-24)

## [performance]

- [performance] - Travel speeds to design pop-in for: the terrainTest fly camera is 55 m/s (277 m/s with shift), which
  Mark treats as the players' top wingsuit speed; the wingsuit's coded max is 120 m/s. At 55 m/s grass (77 m) is
  on screen 1.4 s before you reach it, props (128 m) 2.3 s, tree objects (330 m) 6 s. (2026-11-24)

## [player]

- [player] - Players take **no fall damage** today: `basicplayer.prefab`'s Rigidbody has `EnableImpactDamage` on, but nothing on
  the pawn implements `Component.IDamageable`, so the impact goes nowhere (only `EntityLocomotion` has a fall-damage rule). A
  feature that "reduces fall damage" (the level 1 drag suit) only lowers the landing speed until a player fall-damage rule
  exists. (2026-11-24)
- [harvest] A picked plant's drop takes the plant's renderer object transform (rotation and per-axis WorldScale), not a clamped float. A 4x cap on the drop scale made any plant scaled past 4x drop smaller than it stood. If a picked plant still drops the wrong size, the console warning `[PlayerHandHarvest] '...' is not listed` names the model that needs a row in data/item_world_models.json. (2026-12-14)
- [networking][terrain] Anything the host traces or resolves by key near a client (building support, drops, chopping, mining, digging, grapple, scatter keys) needs that chunk loaded and enabled on the host; streaming must not be centred on the host camera alone. Disabled scatter unregisters from `WorldScatterIdentity.ByKey`, so hide it with a render-excluded tag, not `Enabled = false`. (2026-12-14)
- [animation] Host melee, block and arrow logic is procedural and collider-based; don't add host gameplay that reads bones of far pawns. (2026-12-14)
- [hub] `generate_hub.py` writes positions with `%.4g`, so anything past 1000 units (25 m) from the hub origin snaps to 10 units (≤ 12.5 cm). Sizes are exact; raise the precision if fine geometry ever misaligns. (2026-12-14)
