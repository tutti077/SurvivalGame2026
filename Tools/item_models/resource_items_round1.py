"""Stone and resin, round 1 (Mark 2026-12-06).
Stone - "the stone that drops when I pick up an item ... should be the same model every time I think and also it doesn't
follow our rules": ONE stone model in place of the four random variants, built under MODEL_RULES.md. A chunky faceted
rock: one irregular eight-sided outline swept through six rings that only scale and shift (so every panel is flat),
closing in two small flat facets. Its texture is the Clover Hills rock's own (rock_gunmetal.png, what the mineable
rocks it comes from wear), every panel a whole-pixel rectangle of it.
Resin - "like a sphere and be kinda orange red and see through. Like resin in grounded": one round amber bead, twelve
sides by six bands with a small flat facet top and bottom (all panels flat), painted orange-red with a paler glow
through the upper half, deeper red underneath and a few trapped bubbles. Drawn see-through in the viewer; in the game
that needs a translucent material, which this study does not write.
Run: python Tools/item_models/resource_items_round1.py   Nothing is written to Assets."""
import math, os, sys
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, HERE)
import quadkit  # noqa: E402
import grapple_round1 as gr  # noqa: E402
import resource_items_view as now  # noqa: E402
from make_viewer import write_viewer  # noqa: E402

PPM = 256.0
steps = lambda pts: np.concatenate([[0], np.cumsum(np.maximum(1, np.round(np.linalg.norm(np.diff(pts, axis=0), axis=1) * PPM)))]).astype(int)


def swept(outline, ring_px, scale, shift, v0, caps):
	"""A closed outline (y, z) swept along x: rings that only scale and shift, flat cuts at both ends."""
	loop = np.array(list(outline) + [outline[0]], float)
	g = np.array([[(p / PPM, sy + k * y, sz + k * z) for (y, z) in loop] for p, k, (sy, sz) in zip(ring_px, scale, shift)])
	vy = v0 + steps(loop)
	n = len(outline)
	parts = [quadkit.skin(g, ring_px, list(vy)),
			 quadkit.cap(g[0, :n], (-1, 0, 0), caps[0], PPM, (0, 1, 0), (0, 0, 1)),
			 quadkit.cap(g[-1, :n], (1, 0, 0), caps[1], PPM, (0, 1, 0), (0, 0, 1))]
	return parts, int(vy[-1] - v0)


# ---------------------------------------------------------------- stone
STONE_OUTLINE = [(0.098, -0.020), (0.070, 0.052), (0.012, 0.078), (-0.060, 0.064), (-0.102, 0.014), (-0.088, -0.050), (-0.020, -0.074), (0.058, -0.066)]
STONE_PX = [0, 14, 36, 58, 78, 92]                      # 0.36 m long
STONE_SCALE = [0.34, 0.80, 1.0, 0.93, 0.66, 0.30]
STONE_SHIFT = [(0.010, -0.012), (0.004, -0.004), (0.0, 0.0), (-0.004, 0.004), (0.006, 0.002), (0.014, -0.008)]


def stone():
	caps = [(120.0, 30.0), (160.0, 30.0)]
	parts, rows = swept(STONE_OUTLINE, STONE_PX, STONE_SCALE, STONE_SHIFT, 0, caps)
	rock = np.asarray(Image.open(os.path.join(ROOT, "Assets", "materials", "environment", "cloverHills", "rocks", "rock_gunmetal.png")).convert("RGB"), float)
	tex = np.zeros((256, 256, 3)) + rock.reshape(-1, 3).mean(0)
	band = rock[20:20 + rows, 40:40 + 92].copy()
	for i in range(8):                                      # the last rows fade into what comes before the first: no seam round the stone
		w = (i + 1) / 9
		band[rows - 8 + i] = band[rows - 8 + i] * (1 - w) + rock[20 - 8 + i, 40:132] * w
	tex[:rows, :92] = band
	for k, (cx, cy) in enumerate(caps):
		tex[int(cy) - 18:int(cy) + 18, int(cx) - 18:int(cx) + 18] = rock[150:186, 150 + 40 * k:186 + 40 * k]
	return quadkit.to_mesh(parts), Image.fromarray(np.round(tex).astype(np.uint8), "RGB")


# ---------------------------------------------------------------- resin
SIDES, SIDE_PX = 12, 11
RES_R = SIDE_PX / PPM / (2 * math.sin(math.pi / SIDES))   # 0.083 m: a bead 17 cm across
ARC_PX = [3, 11, 22, 33, 45, 56, 64]                    # where the rings sit, in pixels of arc from the bottom pole


def resin():
	phi = [a / (RES_R * PPM) for a in ARC_PX]
	th = [2 * math.pi * j / SIDES for j in range(SIDES + 1)]
	g = np.array([[(RES_R - RES_R * math.cos(p), RES_R * math.sin(p) * math.cos(t), RES_R * math.sin(p) * 0.97 * math.sin(t)) for t in th] for p in phi])
	caps = [(150.0, 20.0), (170.0, 20.0)]
	parts = [quadkit.skin(g, ARC_PX, [j * SIDE_PX for j in range(SIDES + 1)]),
			 quadkit.cap(g[0, :SIDES], (-1, 0, 0), caps[0], PPM, (0, 1, 0), (0, 0, 1)),
			 quadkit.cap(g[-1, :SIDES], (1, 0, 0), caps[1], PPM, (0, 1, 0), (0, 0, 1))]
	rng = np.random.default_rng(31)
	W, H = 68, SIDES * SIDE_PX                               # columns = bottom -> top, rows = round the bead
	up = (np.arange(W) / (W - 1))[None, :]
	deep, body, glow = np.array([150, 34, 16.0]), np.array([222, 86, 28.0]), np.array([255, 164, 70.0])
	col = deep * (1 - up[..., None]) + body * up[..., None]
	n = gr.noise(rng, H, W, 3)                               # slow clouding inside the bead (wraps round it)
	g01 = np.clip((up - 0.45) / 0.4, 0, 1) * (0.35 + 0.65 * n)
	col = col * (1 - 0.55 * g01[..., None]) + glow * 0.55 * g01[..., None]
	for _ in range(9):                                       # trapped bubbles: a pale dot with a darker rim under it
		y, x = int(rng.integers(0, H)), int(rng.integers(8, W - 10))
		col[y, x] = glow + 20; col[(y + 1) % H, x] = col[(y + 1) % H, x] * 0.82
	tex = np.zeros((256, 256, 3)) + body
	tex[:H, :W] = col
	tex[10:30, 140:160] = deep; tex[10:30, 160:180] = glow * 0.9 + body * 0.1
	return quadkit.to_mesh(parts), Image.fromarray(np.clip(np.round(tex / 3) * 3, 0, 255).astype(np.uint8), "RGB")


def main():
	sm, st = stone(); rm, rt = resin()
	quadkit.panelize(sm, name="stone"); quadkit.panelize(rm, name="resin")
	for nm, m in (("stone", sm), ("resin", rm)):
		lo, hi = m.bounds(); print(nm, np.round(hi - lo, 3))
	old = now.stones() + [now.obj_item("resin", "resin", "Resin, in game now")]
	write_viewer(os.path.join(HERE, "preview", "variants", "resource_items_viewer.html"), "Stone, resin, plant fiber viewer",
				 [("New stone (one model)", sm, st), ("New resin (see-through)", rm, rt, 0.72), old[0], old[4], now.obj_item("plant_fiber", "plant_fiber", "Plant fiber, in game now")])
	print("wrote viewer")


if __name__ == "__main__":
	main()
