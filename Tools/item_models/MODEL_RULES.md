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

**Rule 4 tightened (Mark, 2026-12-06: "both the meats have nonogons? check our rules. the center piece shouldn't be
massive compared to all the others").** A flat end must not be one big many-sided face either, even cut into strips
underneath: it reads as one face that is not four-sided and is far bigger than its neighbours. Close an opening with a
grid of four-sided faces about the size of the faces round it (`quadkit.grid_cap`). The flat cut ends of the log and
the club are the same fault and are to be redone the same way.

## No corner sticks out on its own (Mark, 2026-12-06)

"There should never be vertices pointing out on their own. At most a whole face is the furthest any part of the object
can go ... Our stone doesn't do that ... Make that a rule for all modeling you do from now on, can't have vertices that
stick out."

5. **The furthest any part of a shape reaches is a face, never a lone corner.** No corner may stand proud of the faces
   round it. A corner's sharpness is how far the faces meeting at it fall short of lying flat (360 degrees minus the
   angles that meet there): 0 on a flat face, 90 at the corner of a box. The approved stone's sharpest corner is 34
   degrees; that is the bar. `quadkit.peaks(mesh)` lists the corners over the limit and `quadkit.settle_peaks(mesh)`
   pulls them back toward their neighbours until none is.

`quadkit.py` checks all of this: `quadkit.panelize(mesh)` pairs the triangles into panels, gives each panel one normal
(the viewer and the exporter use it) and returns a report - panels, twisted panels, standalone triangles, and how many
panels sit on whole pixels. A model is not finished while it reports standalone triangles.

**Shading a panel model.** `pixel_lit`'s flat mode (`PixelFlatShading 1`) lights each triangle by its own plane, so a
panel that is not perfectly flat shows its diagonal however the OBJ's normals are written. A model built of panels
writes `panelize`'s one normal per panel into the OBJ and sets `PixelFlatShading 0` (`itemgen/export.py` does both when
the mesh carries `face_normals`). Ring sweeps stay flat by giving every ring the same angles and the same bulge per
column (`itemgen/quad_mushroom.py`).
