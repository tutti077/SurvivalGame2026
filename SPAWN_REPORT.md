# World Spawn Census

**Build 0.8.3416 · 2026-11-30 · queue task T-004 · read from the code, no game code changed.**

Mark asked how often everything spawns across the world and which system spawns it, as the starting data for standardising
spawning. Every number here comes from the code or the scene files (`main.scene` and `terrainTest.scene` agree on every value
quoted). Where a scene overrides a code default, the scene value is the one that runs, marked **[scene]**. Densities are the
**upper bound inside the right biome** (cells × chance × group size) before land, water and biome rejection thin them, so the
real counts are lower. "Avg gap" turns a density into "about one every N metres" (1000 / √per-km²).

Short paths: `TWM` = `Code/World/Terrain/TerrainWorldManager*.cs`, `Scatter` = `Code/World/Terrain/TerrainVegetationScatter.cs`.

---

## 1. The spawn systems at a glance

Nine separate systems put things in the world. They use four different placement models, three different trigger ranges
and five different respawn rules.

| # | System | What it spawns | Trigger | Placement model | Spawns on | Respawn | Saved |
|---|--------|----------------|---------|-----------------|-----------|---------|-------|
| 1 | **Vegetation scatter** (`Scatter`) | trees, saplings, rocks, pebbles, sticks, boulders, spires, all forage, nests, beehives, crashed-pod landmark | chunk enters a distance tier (330 m trees, 128 m props) | seeded hash grid **per chunk** (cell ≤ 64 m), clusters | every peer, locally, not networked | forage: 1 game day, only when re-planted · trees: never in session | only mined spires |
| 2 | **Grass** (`TWM.Grass.cs`) | grass clumps | engine clutter ring | engine `ClutterComponent`, 1.5 clumps/m² | every peer, local render | n/a | no |
| 3 | **Biome population** (`BiomePopulationScatter`) | scavs + 7 animals | chunk collider comes online (≈240 m from host camera) | seeded hash grid **anchored at world origin**, spacing 110–320 m, herds | host, networked | timer (90–420 s) | no |
| 4 | **Entity memory** (`EntityChunkMemory`) | re-clones any creature that walked out of range | 2 Hz viewer check | the record's own position | host | n/a (it is the return path) | no |
| 5 | **Scav camps** (`EnemyCampSites`) | camp pieces + 6 guards | same pass as 3 | origin-anchored 500 m cells + site rules (flat, dry, clearing) | host, networked | guards 300 s, pieces never | no |
| 6 | **Structure POIs** (`PoiSites`) | abandoned shack / cabin / lean-to + loot chest | same pass as 3 | origin-anchored 450 m cells + the camp site rules | host, networked | no; restamped fresh every session | no (loot refills every session) |
| 7 | **Pipe systems** (`TWM.Pipes.cs`) | cyber pipe runs | every chunk load, any distance | origin-anchored 2000 m cells | every peer, local | n/a (pure function of seed) | n/a |
| 8 | **Underground loot rooms** (`TWM.Underground.cs`) | carved room + chest | after a chunk is dug | one roll per 64 m voxel chunk per 100 m layer | host, networked | never once found | "found" list only |
| 9 | **Arrival pods / player spawn** (`StasisPodSpawner`, `WorldPlayerSpawn`) | stasis pod per first spawn | player's first pawn of session | **unseeded** random within 25 m of origin | host, networked | n/a | pod serial counter |

Plus event and debug spawners that never run on their own in the world: base raid (L key), boss (H key), enemy / animal / camp
buttons (K / I), `spawnPatrolBot`, `scav_brawl`, `poi_spawn`, `pod_test` (section 9). Arena, dungeons and POIs spawn **no**
creatures.

---

## 2. Distance rings (what exists how far from you)

Everything streams on **64 m chunks** (2560 u), measured from the chunk **centre**, horizontally, from the **host camera**
(`TWM.cs:116`, `TWM.cs:1543`). Ranges are re-checked only when the camera crosses into a new chunk or moves 48 m vertically
(`TWM.cs:747-758`).

| Ring | Distance | What lives there | Cite |
|------|----------|------------------|------|
| Pickup visible | 60 m (3D, 0.5 s fade) | pebbles, sticks, forage, small rocks drawn; **also redwood slabs and mineable rock_break rocks** (see bugs) | `TWM.cs:149` |
| Animal despawn / return | 100 m / 90 m | animals leave to memory / come back | `EntityChunkMemory.cs:68-71` |
| Prop objects | 128 m | prop clusters planted (rocks, pebbles, sticks, forage, ferns) | `TWM.cs:152` |
| Full mesh detail | 128 m (demote at 256 m) | near terrain mesh | `TWM.cs:163-167` |
| Saplings | planted ≤ 198 m, drawn ≤ 150 m | elm saplings | `TWM.cs:146` |
| Camp pieces drawn | 185 m show / 200 m hide | camp huts, fences | `CampPieceDistanceCull.cs:18-21` |
| **Collision range** | 192 m (+¾ chunk = **≈240 m**) | colliders on; **creatures, camps and structure POIs spawn here** | `TWM.cs:138`, `TWM.cs:2084` |
| Enemy return (effective) | 192 m (capped to collision range, not the documented 300 m) | remembered scavs come back | `EntityChunkMemory.cs:255-258` |
| Enemy despawn | 350 m | scavs leave to memory | `EntityChunkMemory.cs:62` |
| Tree objects | 330 m plant / 394 m remove | real trees, boulders, spires, landmarks, per-tree nests/sticks/pebbles | `TWM.cs:140` |
| Tree LODs | 180 / 270 / 330 m | LOD1 / LOD2 / LOD3 | `TWM.TreeLod.cs:15-26` |
| POI far proxy | 380 m show / 400 m hide | render-only shack stand-ins | `PoiFarView.cs:23-25` |
| Terrain load / unload | ±544 m / ±672 m (17×17 / 21×21 chunks) | chunks exist | `TWM.cs:124-126` |
| Far LOD3 tree ring | 1200 m (planned to 2200 m) | instanced far trees, crashed-pod smoke | `TWM.FarTrees.cs:34-45` |
| Far impostor cards | 944 m → 8000 m | baked tree cards in far-tier chunks | `TWM.FarImpostors.cs:364-389` |
| Grass | engine ring, 12 tiles of 77 m | grass | `TWM.Grass.cs:35,72` |

---

## 3. Vegetation scatter (system 1): trees, rocks, forage

One planner (`TerrainVegetationScatter`) makes `SpawnPlan`s for a chunk from `WorldSeed`. A queue clones them at
**2 ms / max 16 clones per frame**, nearest chunk first (`TWM.VegetationQueue.cs:22-26`). Every peer plans the same thing
locally. Clones are `NetworkMode.Never` and not saved. Chop, mine and pick changes go through the host by `StableKey`
(`WorldScatterIdentity.cs:168-196`). The far views re-run the same planner on worker threads.

Filters on every type: land disc, on land, `OceanHeight01 ≤ 0.5`, biome match. **No planned type has a slope or river
filter.** Grass is the only thing with a slope limit.

### 3a. Trees and things hung on trees

| Type | Grid | Chance | Cap / chunk | Rate | Cite |
|------|------|--------|-------------|------|------|
| Clover elm (6 variants) | 10 m cells **[scene]** (code 5 m), ±35% jitter → 36 cells / chunk | only inside forest-patch noise (wave 100 m **[scene]**, threshold 0.5 **[scene]**); chance 0.7 **[scene]** × (0.65–1.0 by forest depth) × clump | 40 **[scene]** (code 96), shared with redwoods | up to 40 / chunk ≈ **9,800 / km²** in a forest core (≈10 m gap) | `TWM.cs:186-194,294-312`; `Scatter:666-766` |
| Redwood / fir (5 + 4 variants) | own 12.8 m grid → 25 cells / chunk, ±20% | 0.225 × clump (≥ 0.85), no forest-patch noise | shared 40 | ≈ 5 / chunk ≈ **1,200–1,350 / km²** (≈28 m gap) | `TWM.Redwood.cs:35-52` |
| Elm saplings | 8 m → 64 cells | 0.5 within 10 m of a trunk (same chunk only), 0.03 elsewhere | 64 | varies with tree cover | `TWM.cs:197-228`; `Scatter:545-638` |
| Near-tree sticks (Clover) | ring 2.5–6 m round each tree | 0.5 per tree, 1–2 sticks | none | ≈ 0.75 per tree | `TWM.cs:255,276-285` |
| Near-tree pebbles (Clover) | same ring | 0.5 per tree, 1–3 (hard-coded) | none | ≈ 1 per tree | `TWM.cs:2627-2629` |
| Tree nest | 2.8–4 m up the trunk | 0.03 per Clover tree | — | 3 per 100 trees | `TWM.Forage.cs:73-92` |
| Beehive | 3.2–4.4 m up | code 0.02 per tree, **0 in both scenes** (prefab list is null) | — | **none spawn** | `main.scene:683-688` |

### 3b. Clusters (rocks, forage, ferns, landmarks)

All clusters share one cell planner: jitter ±42.5% of the cell, a chance roll, members around the centre (member 0 within ¼ of
the radius). **A cell can never be larger than a chunk** (`ClusterCell` clamps spacing to 8–64 m, `Scatter:1204`), so any
spacing written above 64 m really rolls once per 64 m chunk. Densities below use that effective cell. Forage chances are also
× Forage Density (1).

| Kind | Biome | Spacing → real cell | Chance | Per cluster | Cap / chunk | Clusters / km² | Items / km² | Avg gap | Pass | Cite |
|------|-------|---------------------|--------|-------------|-------------|----------------|-------------|---------|------|------|
| pebble | Clover | 11 m (hard-coded) | 0.7 | 2–5 | 110 | 4,270 | ~15,000 | 8 m | prop | `TWM.cs:2665-2684` |
| stick | Clover | 15 m | 0.7 (×0.5 in clearings) | 2–4 | 40 | ≤2,730 | ≤8,200 | 11 m | prop | `TWM.cs:2685-2703` |
| rock (pebbles + 4 breakable rocks) | Clover | 30 m | 0.7 | 3–7 | 64 | 680 | ~3,400 | 17 m | prop | `TWM.Stones.cs:50-75` |
| bush | Clover | 32 m | 0.6 | 1–3 | 40 | 590 | ~1,170 | 29 m | prop | `TWM.Forage.cs:146` |
| daisy | Clover | 35 m (1 cell, **covers only ~24% of each chunk**) | 0.6 | 1–3 | 40 | 146 | ~290 | 58 m | prop | `TWM.Forage.cs:140` |
| nightcrawler | Clover | 110 → **64 m** | 0.4 | 2–4 | 40 | 98 | ~290 | 58 m | prop | `TWM.Forage.cs:135` |
| mushroom | Clover | 60 m | 0.5 | 1–3 | 40 | 122 | ~240 | 64 m | prop | `TWM.Forage.cs:148` |
| blueberry | Clover | 150 → **64 m** | 0.4 | 1–2 | 40 | 98 | ~150 | 83 m | prop | `TWM.Forage.cs:141` |
| ground nest | Clover | 120 → **64 m** | 0.35 | 1 | 40 | 85 | ~85 | 108 m | prop | `TWM.Forage.cs:94-98,150` |
| wild wheat (+ tilled bed) | Clover | 90 → **64 m** | 0.025 | 3–6 | 40 | 6 | ~27 | 190 m | prop | `TWM.Forage.cs:134,153-163` |
| boulder (landmark) | Clover | 64 m | 0.12 | 1–2 | 4 | 29 | ~44 | 150 m | trees | `TWM.Stones.cs:104-130` |
| spire (landmark, far ring) | Clover | 64 m | 0.3, needs 16 m clearing | 1 | 1 | ≤73 | ≤73 | ≥117 m | trees | `TWM.Stones.cs:131-166` |
| fallen log (mossy, static) | Clover | 64 m | 0.5 (×0.4 in clearings), 4.5 m off trunks | 1 | 2 | ≤122 | ≤122 | ~90 m | trees | `TWM.FallenLogs.cs` |
| crashed stasis pod (landmark) | Clover | 64 m | 0.02 (pois.json) | 1 | 1 | ~4.9 | ~4.9 | 450 m | trees | `pois.json:28`; `TWM.Pois.cs:48-62` |
| sword fern | Redwood | 16 m | 0.7 | 2–5 | 60 | 2,730 | ~9,600 | 10 m | prop | `TWM.Redwood.cs:90` |
| fiddlehead | Redwood | 40 m (1 cell, corner only) | 0.45 | 1–3 | 12 | 110 | ~220 | 67 m | prop | `TWM.Redwood.cs:91` |
| raspberry | Redwood | 90 → **64 m** | 0.35 | 1–2 | 6 | 85 | ~130 | 88 m | prop | `TWM.Redwood.cs:92` |
| redwood slab (landmark) | Redwood | 64 m | 0.3 | 1–2 | 4 | 73 | ~110 | 95 m | trees | `TWM.Redwood.cs:93-121` |

AmberDunes, Mountain, AzureCoast and Blackwater have **no scatter rows** apart from what the shared tree and pipe passes put there.

### 3c. Grass (system 2)

One engine `ClutterComponent` (Infinite mode, `Seed = WorldSeed`). **1.5 clumps / m²** (≈0.82 m apart), jitter 0.9, max slope
40°, scale 0.8–1.25, Clover only (8 m mask cells), no shadows or physics. Kept off tilled-wheat beds. Rebuilt on a chunk's first
mesh and on terraform. It uses the engine `Random`, so it may not match between peers (not checked). (`TWM.Grass.cs:35-47,147-155`;
`GrassScatterer.cs:55-74`)

---

## 4. Creatures (systems 3 and 4)

### 4a. How they spawn

`TryPopulateEntitiesOnChunk` (`TWM.cs:1916-1935`) runs once per chunk, **host only**, when the chunk is inside collision range
(≈240 m) and its collider is on. The spawn ring is centred on the **host's camera** only. Each row of
`Assets/data/biome_population.json` lays a world grid anchored at the origin, one cell per `spacingMeters`. The point is the
cell centre ± 17.5% jitter. A cell spawns if a seeded roll is ≤ `spawnWeight`. With `groupChance` it becomes a herd of
`groupMin–groupMax` within `groupRadiusMeters`. Creatures are snapped to ground and navmesh and network-spawned. They are
reparented to the scene, so **unloading a chunk never removes creatures**; despawn is distance-based (4c).
(`BiomePopulationScatter.cs:54-213`)

**There is no per-frame budget and no global cap** on creature clones. They are cloned synchronously during chunk finish,
outside the scatter queue's 16-per-frame limit.

### 4b. Rates (`biome_population.json`)

| Biome | Creature | Spacing | Weight | Herd (chance, size, radius) | Respawn | Max / km² | Avg gap |
|-------|----------|---------|--------|-----------------------------|---------|-----------|---------|
| CloverHills | Scav T1 | 250 m | 1.0 | — | 90 s | 16 | 250 m |
| CloverHills | scav camp (6 guards) | 500 m | 0.85 | — | 300 s (guards) | 3.4 camps (≤20 guards) | ≥540 m |
| CloverHills | fox | 226 m | 0.8 | — | 240 s | 15.7 | 250 m |
| CloverHills | whitetail deer | 184 m | 0.9 | 0.75, 2–4, 9 m | 300 s | ~66 | 123 m |
| CloverHills | badger | 245 m | 0.75 | — | 300 s | 12.5 | 283 m |
| CloverHills | blue jay | 110 m | 0.6 | — | 150 s | 49.6 | 142 m |
| RedwoodForest | whitetail deer | 150 m | 1.0 | 0.75, 2–4, 9 m | 300 s | ~111 | 95 m |
| RedwoodForest | black bear | 320 m | 0.6 | — | 420 s | 5.9 | 412 m |
| RedwoodForest | lynx | 260 m | 0.7 | — | 300 s | 10.4 | 310 m |
| RedwoodForest | giant spider | 220 m | 0.7 | 0.3, 2–3, 8 m | 300 s | ~21 | 218 m |

AmberDunes, Mountain, AzureCoast and Blackwater have **no creature rows**, so nothing spawns there. `animal_behaviors.json`
already defines 13 more species (coyote, jackrabbit, snow hare, wolf, dune wyrm, wild boar, raven, vulture, eagle, seagull,
otter, stingray, crab) with no population row and no prefab.

### 4c. Despawn, sleep and return (`EntityChunkMemory`)

| Kind | Leaves past | Comes back within | Notes |
|------|-------------|-------------------|-------|
| Enemies (all scavs) | 350 m | 300 m documented, **192 m real** (capped at collision range) | raiders never leave; bosses sleep instead |
| Animals | 100 m | 90 m | an animal that is not calm, or is tamed or trapped, sleeps in place instead |

The check runs at 2 Hz on every player (not just the host). A creature that leaves becomes a memory record (prefab, health,
yaw, home, leash) and is re-cloned at most **2 per 0.5 s tick**, the only creature spawn budget in the code.
(`EntityChunkMemory.cs:62-79,255-264`)

### 4d. Death and respawn

On death the slot starts its `respawnDelaySeconds` timer. Two mechanisms can bring it back, and both check the same
`ShouldSpawnNow` gate so they cannot double up:

1. **Respawn queue** (ticks every frame on the host): at the creature's original spawn spot once the timer is up
   (`BiomePopulationRespawnQueue.cs:153-186`).
2. **Registry on chunk reload**: at the grid cell point (`BiomePopulationRegistry.cs:27-93`).

A bird that flies away counts as a death and starts the timer. Nothing about creatures is saved; kills reset every session.

---

## 5. Camps, structures and landmarks (systems 5 and 6)

Camps and structure POIs share one site planner (`EnemyCampSites.TryPlanCell`):
- one roll per origin-anchored world cell;
- up to 4 seeded candidate points in the inner 70% of the cell;
- the site must be ≥ 300 m from the **world origin**, in a 14 m forest clearing and dry (no river, Wet / Beach < 0.02);
- 8 points at 12 m within 1.5 m of the centre height (≈7° flat);
- 8 points at 35 m on dry land.

| Thing | Cell | Chance | Content | Respawn / lifetime | Cite |
|-------|------|--------|---------|--------------------|------|
| **Scav camp** `scav_camp_clover` | 500 m (row) | 0.85 | 20 pieces (fire, 3 huts, 16 fences) + **6 Scav T1** within 3.6 m of the fire; leash 20 m wander / 70 m max | pieces stay for the session; guards respawn after 300 s at their spot | `enemy_camps.json:36-70` |
| **Abandoned structure** (shack / cabin / lean-to) | 450 m (pois.json; code default 640) | 0.85 (code 0.7) | build-piece layout + bed, fire, spit, chest with **2–4 stacks** from `abandoned_shelter` (weighted, no duplicates) | stamped once per session, never respawns; **chest refills every session** (same seeded loot) | `pois.json:14-130`; `PoiSites.cs`; `PoiSpawner.cs` |
| **Crashed stasis pod** (landmark) | 64 m chunk cell (scatter system 1) | 0.02 | mineable wreck, scrap 1–2 per section, smoke column visible to 1200 m | mined state is session-only; whole again next session (spires persist) | `pois.json:27-31` |

Structure density: upper bound ≈ 4.2 / km²; AGENTS.md measured 19–22 sites within 3 km on seed 1337. Render-only far proxies
draw them out to 380 m on every machine.

---

## 6. Pipes and underground (systems 7 and 8)

| Thing | Grid | Chance | Shape / content | Lifetime | Cite |
|-------|------|--------|-----------------|----------|------|
| **Pipe system** | 2000 m origin-anchored cells (0.25–0.75 inset) | 0.5, 8 candidates | 90–220 m run of 8 m segments, 6 biomes, ≥ 370 m from origin and ≤ land radius − 300 m; trees keep 3 m off | child of its chunk: streams in and out with terrain, every peer, pure seed function | `pipe_systems.json`; `PipeRoutePlanner.cs:80-196` |
| **Underground loot room** | one roll per 64 m voxel chunk per 100 m layer | upper layer 0.35, deep 0.5 | cache / hall / vault; upper 2–4 stacks (gold, scrap, stone, silica), deep 3–5 (+ augment core); first stack always gold, duplicates allowed | appears only after you dig there; "found" (player within 6 m) is saved to `underground_rooms.json` and never refills; contents not saved | `underground.json:19-62`; `TWM.Underground.cs` |

Pipes: ≈ 0.125 / km² upper bound; AGENTS.md measured 41 systems in 81 cells within 8 km. Loot rooms: up to ~85 / km² per upper
layer, ~120 / km² per deep layer, but only where dug.

---

## 7. Players and arrival (system 9)

- **Stasis pod.** One per player's first pawn of the session. It lands within 25 m of the spawn centre, ≥ 4 m from other pods,
  picked with **unseeded** `Random.Shared` (16 tries). The centre is `CentreOverride`, else the first `SpawnPoint`, else the
  origin. Neither world scene has a SpawnPoint, so it is the origin. The pod stays all session. (`StasisPodSpawner.cs:22-183`)
- **Main scene pawn.** First visit to a save: the pod picks it up. Later visits: the saved position, written every 5 s if moved
  ≥ 0.5 m. (`WorldPlayerSpawn.cs:142-166`; `PlayerWorldSave.cs`)
- **Death respawn.** Claimed bed, else `RespawnPointOverride`, else the first SpawnPoint. The prefab override is null and the
  world scenes have no SpawnPoint, so **without a bed you respawn where you died** (with a warning). (`PlayerVitals.cs:811-851`)
- **Multiplayer.** `PlayerSpawnSeparation` offsets pawns 96 u (≈2.4 m) × connection index. How a joining client's pawn spawns
  in main.scene was not found.

---

## 8. Drops and bags

| Thing | Lifetime | Cite |
|-------|----------|------|
| World item drop (rock-prefab stand-in) | **never despawns** (`DespawnAfterSeconds` 0, no prefab sets it); merges with others within 3 m after 5 s; pickup delay 1 s, 5 s for inventory drops | `WorldDroppedResource.cs:17-45` |
| Arrow / bola | 60 s / 120 s | `ArrowProjectile.cs:367`; `BolaProjectile.cs:207` |
| Death loot bag | **no timeout**; destroys itself when emptied; 30 m beacon | `DeathLootBag.cs:199-221` |
| Felled log | networked object | `ChopableTree.cs:205-213` |

None of these are saved.

---

## 9. Event and debug spawners (not in the world on their own)

| Spawner | Trigger | Rate | Notes |
|---------|---------|------|-------|
| Base raid `scav_raid_test` | **L key only** (testscene1) | 20 raiders total, 5 at start, 1 every 3 s, from a 60–80 m ring round the bed | unseeded random; survivors removed 30–120 s after the raid; code defaults (10 / 5 / 30 s) disagree with the JSON |
| Boss `scav_warlord` | **H key only** (testscene1) | 1 | despawns after 60 s with nobody within 500 m; "biome / quest" triggers in the comments are not built |
| Enemy / animal / camp buttons | K / animal key / I (testscene1) | 1 each | no slot, never respawn, but do go to memory when far |
| `spawnPatrolBot`, `scav_brawl` | console | 1 / champion + 1–8 | |
| `poi_spawn`, `pod_test` | console | 1 / N | |

---

## 10. Respawn and persistence side by side

| Thing | Comes back? | When | Saved across sessions? |
|-------|-------------|------|------------------------|
| Forage, pebbles, sticks, nests (41 prefabs, `RegrowAfterDays 1`) | yes | ≥ 1 game day **and** the chunk re-planted (in practice: walk > 672 m away and back) | no |
| Felled trees | no (stump / gone) | — | no; whole again next session |
| Breakable rocks, boulders, slabs, crashed pod | no | — | no; whole again next session |
| Spires | no | — | **yes** (`mined_rocks.json`) |
| Scavs and animals | yes | 90–420 s timer | no |
| Camp guards | yes | 300 s | no |
| Camp and POI pieces | n/a | restamped each session | no |
| POI chest loot | yes | every session (same seeded loot) | no |
| Underground room chest | **never** after it is found | — | found list yes, contents no |
| Item drops, death bags | no | never despawn | no |

---

## 11. Where the tuning lives

| System | Tuning home | Unit |
|--------|-------------|------|
| Trees, saplings, near-tree extras, beehives, nests | `[Property]` on `TerrainWorldManager`, saved in each scene | metres |
| Rock, pebble, boulder, spire, every forage and fern row | **hard-coded** in the `Build*Clusters` methods (`TWM.Stones/Forage/Redwood.cs`) | metres |
| Grass | `[Property]` + `GrassScatterer` | per m² |
| Creatures | `Assets/data/biome_population.json` | metres, seconds |
| Despawn / return ranges | C# consts (`EntityChunkMemory.cs:62-71`) | metres |
| Camps | `enemy_camps.json` (layout) + C# consts (site rules) | metres |
| Structure POIs, crashed pod | `pois.json` (+ C# consts for site rules and far view) | metres |
| Pipes | `pipe_systems.json` (+ hard-coded 300 m land margin) | metres |
| Underground rooms | `underground.json` (+ hard-coded margins) | metres |
| Raids, bosses | `raids.json`, `bosses.json` | metres (straggler and raider AI in raw units) |
| Regrow | `ResourceItemDefinition.RegrowAfterDays` on each prefab | game days |
| Dungeon chest loot | hard-coded C# tables | — |

---

## 12. Inconsistencies

### Different models for the same job
- **Four placement grids.** (a) Per-chunk cells anchored at −world radius, cell ≤ 64 m (scatter, landmarks, loot rooms).
  (b) World cells anchored at the origin, with ±17.5% jitter (creatures), the camp site rules (camps, POIs) or a 0.25–0.75 inset
  (pipes). (c) Engine clutter (grass). (d) Unseeded `Random` (pods, raids, drops).
- **Three trigger rings for world content.** 330 m on every peer (trees, landmarks), 240 m on the host (creatures, camps,
  structures), any loaded chunk (pipes). Turning off `EntityPopulationEnabled` also silently removes all structure POIs.
- **Spawn clearance** is measured from the world origin, never from the real spawn centre: camps and POIs 300 m, pipes 370 m,
  landmarks and loot rooms none.
- **Five respawn rules** (section 10), and two separate respawn paths for a single creature slot.
- **Three loot-roll rules.** POI: weighted, no duplicates. Underground: uniform with duplicates, first entry forced. Dungeons:
  hard-coded C#.
- **Tuning is split** between JSON (creatures, camps, POIs, pipes, underground), scene `[Property]` (trees), and hard-coded C#
  (all rock and forage rows, site rules, despawn ranges).
- **Raw engine units where metres are the rule.** Raid straggler sight 4000 u, raider AI 480 / 720 / 1000 u, spawn separation
  96 u, time-trial offsets, loot burst 6–20 u, several ground traces, `HandHarvestRange` 80 u.

### Bugs found while reading (none fixed: this was read-only)
1. **Deer slot clash.** Creature slot keys are `{entityId}:g:{cx}:{cy}` with no biome or spacing in them
   (`BiomePopulationScatter.cs:123`). Whitetail is in both CloverHills (184 m grid) and Redwood (150 m grid), so two different
   places share one slot: a live or dead deer in one blocks the other.
2. **Shared hash salts.** Every creature row uses the same salts (4101 / 4102 / 4110 / 4120), so two rows with the same spacing
   would pick identical points and rolls.
3. **Forage denser than written, with empty seams.** The 64 m cell clamp makes the 90–150 m rows (wheat, nightcrawler, ground
   nest, blueberry, raspberry) roll once per chunk. The ground nest "one per 120 m cell, one in three" intent is about 3.5×
   denser than intended. Floored cell counts leave a ~7 m tree-free band at every chunk seam (10 m tree cell → 6 cells cover
   60 of 64 m). Daisy and fiddlehead centres land in only ~24% of each chunk. The density table in the `TWM.Forage.cs` header
   is wrong for 4 rows.
4. **Big rocks pop at 60 m.** `IsPickupPlan` treats redwood slabs (4–8.5 m boulders) and the breakable `rock_break` rocks as
   pickups, so they are drawn only within 60 m (`TWM.VegetationQueue.cs:154`).
5. **Felled trees come back in the far views.** The far LOD3 ring skips only landmarks that are gone (tree entries carry no
   key), and impostor cards have no felled check, so a cut tree draws full again past 330 m (`TWM.FarTrees.cs:526`).
6. **Possible duplicates on tree re-entry** (from reading the code, not checked in the editor). When trees leave past 394 m,
   only the LOD trees are destroyed. Tree nests, near-tree sticks and pebbles and stumps stay. Coming back re-plans them, which
   would make a second set with the same key.
7. **Redwood slabs probably missing in main.scene.** `VegetationRedwoodBouldersEnabled` is not serialized in `main.scene`, so
   by the known "new [Property] loads as default" trap it reads `false` (terrainTest has `true`). Beehives are 0 in both scenes.
8. **Scratch-world wipe misses `underground_rooms.json`** (`WorldSaveIO.cs:437-445`), so terrainTest keeps its found rooms.
9. **Stale 50 u/m** in the nav-bake bounds fallback (`TWM.cs:2074`, `chunkSize * 50f`).
10. **No late-join snapshot** of felled, mined or picked scatter was found. Mined spires load on the host only, so a joining
    client sees them whole.
11. **Dead config.** The creature row `near` field is parsed but ignored, and the 13 animal species above have no row or prefab.

### Stale docs
- AGENTS.md:563 says the pod spawner is terrainTest-only; main.scene has it too.
- Comments: `TWM.Redwood.cs:22` (15 m block, really 12.8 m), `TWM.Stones.cs:16-18` (rock 50 m / spire 12 m, really 30 m / 16 m),
  `TWM.Forage.cs:71` and `TWM.Redwood.cs:15` (timed respawns, replaced by regrow-on-replant), ENVIRONMENT.md line 58 (spire v1,
  really v3).
- `EntityBrain.Dormancy.cs:15` says console spawns only sleep; every spawner passes a prefab path, so they go to memory too.

---

## 13. Decisions for Mark (to steer the standard)

These are the choices the data raises. Nothing below is decided.

1. **One spawn table or several?** Should every world spawn (scatter, creatures, camps, POIs, landmarks, pipes, rooms) become
   rows in one JSON schema, or should scatter stay in scene properties / code and only creatures and POIs move to JSON?
2. **One density language.** Express every row the same way: "spacing m + chance + group" (today's creature rows), "count per
   km²", or "avg gap m"? And should cells be allowed to be larger than a 64 m chunk (fixes bug 3)?
3. **One trigger ring per class.** For example: small pickups 128 m, big static things 330 m, creatures 240 m. Should structures
   and camps follow the 330 m static ring (every peer) or stay with creatures on the host?
4. **One respawn rule.** Game-day regrow everywhere (forage today), timers (creatures today), or by class? Should regrow need a
   chunk re-plant, or tick while loaded?
5. **Persistence.** Which of felled trees, mined rocks, the crashed pod, POI loot and kills should survive a session?
   Today only spires and found loot rooms do.
6. **Spawn clearance origin.** Measure from the actual spawn centre or pod landing, not world (0,0)?
7. **Global caps.** Should creatures get a max-alive cap and a per-frame clone budget like the scatter queue has?
8. **Empty biomes.** AmberDunes, Mountain, AzureCoast and Blackwater have no creatures and almost no scatter. Fill them under the
   new standard, or later?
