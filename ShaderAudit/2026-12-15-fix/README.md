# Shader audit 2026-12-15, after the sunlight fix

Retakes of shots 01, 02, 04, 05, 10 and 12 with `claude/shaders-borealis` (d130f86e, label 0.8.3739) merged locally and
`pixel_lit.shader_c` + `grass_blade.shader_c` recompiled by the editor. Scene terrainTest, 1280x720, fly camera, weather
Clear, cycle paused at 0.25 (noon), 0.485 (sunset), 0.75 (midnight). Same camera commands as the first audit.

What the pictures show:
- 01 / 04: noon ground is sunlit with tree shadows on it. The rock in 01 is seen from its shaded side.
- 02: grass close up at noon, in tree shade, still dark; a sunlit patch at the left edge.
- 05: midnight is moonlit, with shadows, and darker than noon.
- 10: sunset, warm light on the trunk at the right, ground dim.
- 12: the far hill across the lake is now lit (bright orange) but still shows no ground texture.
- The wood wall, workbench and chest sit behind the rock this time (the script paired the rock with a different tree).
- The blue ring on the ground in 01 / 05 / 10 was not in the first audit; terrainTest now spawns a playable pawn.

Light status (run_csharp):
- Noon: Sun = "Primary sun, as the last enabled directional light added: cascades and contact shadows. 4 cascades of 2048²",
  colour 2.59, 2.35, 2.04. Moon = "Extra sun ... No shadow: its color is black, so it lights nothing".
  AmbientLightColor 0.180, 0.230, 0.329.
- Sunset: Sun primary, colour 0.25, 0.16, 0.10. AmbientLightColor 0.167, 0.214, 0.309.
- Midnight: Moon = "Primary sun ... 2 cascades of 2048²", colour 0.59, 0.69, 0.92. Sun = extra sun, black.
  AmbientLightColor 0.132, 0.168, 0.252.

Compile: both shaders compiled with no errors. Warnings: `DoAtmospherics` deprecated (pixel_lit 1063, 1181;
grass_blade 369, 387) and seven "legacy shim" include warnings in grass_blade (lines 51, 53, 57, 64, 72, 280, 281).
