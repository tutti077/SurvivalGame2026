# Shader audit 2026-12-15 (look only, no edits)

Taken in the open editor through the s&box MCP, main at 37787251 (label 0.8.3737), scene terrainTest, 1280x720,
fly camera (the main camera, with its Tonemapping / ColorAdjustments / Bloom / AmbientOcclusion), weather Clear,
day/night cycle paused at 0.25 (noon), 0.485 (sunset) and 0.75 (midnight).

- Engine version: 26.12.11.
- `core/shaders/legacy/` in the install: all 19 header files present, every one dated 2026-12-10 00:38.
- `asset_compile` cannot recompile shaders: "can't be recompiled - it has no source file" (asset_info: CanRecompile false).
  The warnings in `console_warnings.txt` are from today's editor log (sbox-dev.log), counted and sorted.
  No warning lines for hub_surface, seawater, riverwater, grass_blade or sky_dome.

What the pictures show:
- 01 / 02 / 04: at noon, clear sky, sun light on (colour 2.59, 2.35, 2.04), every lit surface is very dark. The sky is lit.
- 05 / 07: the same views at midnight are brighter on the ground than at noon.
- 12: the far hill across the lake is a flat brown with no ground texture.
- 14: `thermalView true` made no visible change on the fly camera (no pawn in terrainTest).
- 17: the big screen was shot from 16 m; the frame shows the arena with a cyan / magenta border.
- The hub was spawned by script at its default spot and viewed with the fly camera; the ring gate in 15 / 18 / 19 is a
  `prefabs/build/hub_portal.prefab` placed 5 m in front of the arrival point.
- The small box top left in each picture is the fly camera's altimeter.
