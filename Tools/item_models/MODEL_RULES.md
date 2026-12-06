# Model design rules (item models)

## No visible triangles (Mark, 2026-12-06)

"I want all textures to look like squares stretched instead of any triangles at all."

The graphics card always draws triangles; the rule is that nobody can ever see one.

1. **Every face is a flat four-sided panel.** A model is built from panels (ring-swept skins, grids), never from loose
   triangles. The two triangles the card draws for a panel share one normal, so the diagonal never shows in the shading.
2. **One piece of texture per panel.** A panel's texture is a rectangle of the image stretched over it. The two
   triangles of a panel never sample different places.
3. **Whole pixels.** At the item's texel density (256 px/m for players, weapons and entities; 128 px/m for environment)
   a panel's texture rectangle starts and ends on pixel boundaries, so no pixel is cut in half by a panel edge. Where
   the shape is straight, the panel's real size is that many pixels too; where it tapers or bends, the rectangle is
   stretched to fit ("squares stretched").
4. **No standalone triangular faces.** No fans to a centre point, no cone tips, no triangle-shaped plates. A shape that
   comes to a point ends in a small flat instead (which is also the no-pointed-weapons rule). The only triangles allowed
   are those that lie in one flat polygon with one continuous (or one flat-coloured) texture, e.g. a flat end cap -
   there they cannot be seen.

`quadkit.py` checks all of this: `quadkit.panelize(mesh)` pairs the triangles into panels, gives each panel one normal
(the viewer and the exporter use it) and returns a report - panels, twisted panels, standalone triangles, and how many
panels sit on whole pixels. A model is not finished while it reports standalone triangles.
