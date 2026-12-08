"""Stone round 2 (Mark 2026-12-06 on round 1's long faceted rock: "I want it to be more like a flat basketball shape ...
rounded not oval or pointy and the texture should look like that of the stone axe"). Resin is round 1's.
The stone is now a flattened ball: round seen from above (twelve equal sides, 0.30 m across), squashed to a little over
half that in height, rolling over evenly with a small flat facet top and bottom. Every ring is the same twelve-sided
shape only scaled, so every panel is flat (MODEL_RULES.md) and takes a whole-pixel rectangle.
Its texture is the stone axe head's knapped flint: flat struck facets in the same greys, each its own shade as if lit
from one side, with a thin bright ridge where two facets meet. Painted so it runs unbroken round the stone.
Run: python Tools/item_models/resource_items_round2.py   Nothing is written to Assets."""
import math, os, sys
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import quadkit  # noqa: E402
import resource_items_round1 as r1  # noqa: E402
import resource_items_view as now  # noqa: E402
from make_viewer import write_viewer  # noqa: E402

PPM, SIDES, SIDE_PX = 256.0, 12, 20
RAD = SIDE_PX / PPM / (2 * math.sin(math.pi / SIDES))   # 0.151 m: 0.30 m across
HALF_H = RAD * 0.56                                     # squashed: 0.17 m tall
PHI = [10, 34, 62, 90, 118, 146, 170]                   # where the rings sit, degrees from the bottom pole
STONE_A, STONE_B = np.array([134, 128, 118.0]), np.array([116, 117, 118.0])   # the axe head's two greys
LIGHT = np.array([-0.52, -0.62, 0.59]) / np.linalg.norm([-0.52, -0.62, 0.59])


def flint(rng, W, H, nx, ny):
	"""Knapped flint that wraps top to bottom: facets (the nearest of a loose grid of strike points), each a flat plane
	tilted its own way and shaded as that plane, a thin bright ridge where two meet, the axe head's greys and grit."""
	yy, xx = np.mgrid[0:H, 0:W]
	best = np.full((H, W), 1e9); who = np.zeros((H, W), int)
	tilt = []
	for i in range(nx):
		for j in range(ny):
			sx = (i + 0.5 + rng.uniform(-0.32, 0.32)) * W / nx
			sy = (j + 0.5 + rng.uniform(-0.32, 0.32)) * H / ny
			dy = (yy + 0.5 - sy + H / 2) % H - H / 2
			d = (xx + 0.5 - sx) ** 2 * rng.uniform(0.8, 1.3) + dy ** 2
			k = len(tilt); tilt.append(rng.uniform(0.18, 0.5) * np.array([math.cos(a := rng.uniform(0, 2 * math.pi)), math.sin(a)]))
			who = np.where(d < best, k, who); best = np.minimum(best, d)
	tilt = np.array(tilt)
	gx, gy = tilt[who][..., 0], tilt[who][..., 1]
	nrm = np.stack([-gx * 1.3, -gy * 1.3, np.ones_like(gx)], -1); nrm /= np.linalg.norm(nrm, axis=-1)[..., None]
	shade = 0.70 + 0.46 * np.clip(nrm @ LIGHT, 0, 1)
	ridge = (who != np.roll(who, 1, 0)) | (who != np.roll(who, 1, 1) * 0 + np.concatenate([who[:, :1], who[:, :-1]], 1))
	shade = np.where(ridge, shade + 0.07, shade)
	from grapple_round1 import noise
	tone = noise(rng, H, W, 2)[..., None]
	col = (STONE_A * tone + STONE_B * (1 - tone)) * shade[..., None]
	return col + (rng.random((H, W, 1)) - 0.5) * 5


def stone():
	phi = [math.radians(p) for p in PHI]
	th = [2 * math.pi * j / SIDES for j in range(SIDES + 1)]
	g = np.array([[(HALF_H - HALF_H * math.cos(p), RAD * math.sin(p) * math.cos(t), RAD * math.sin(p) * math.sin(t)) for t in th] for p in phi])
	ux = r1.steps(g[:, 0])                                   # whole pixels up the side of the stone
	caps = [(140.0, 20.0), (170.0, 20.0)]
	parts = [quadkit.skin(g, list(ux), [j * SIDE_PX for j in range(SIDES + 1)]),
			 quadkit.cap(g[0, :SIDES], (-1, 0, 0), caps[0], PPM, (0, 1, 0), (0, 0, 1)),
			 quadkit.cap(g[-1, :SIDES], (1, 0, 0), caps[1], PPM, (0, 1, 0), (0, 0, 1))]
	rng = np.random.default_rng(2026 + sum(map(ord, "resource_stone")))
	W, H = int(ux[-1]), SIDES * SIDE_PX
	tex = np.zeros((256, 256, 3)) + (STONE_A + STONE_B) / 2 * 0.9
	tex[:H, :W] = flint(rng, W, H, 3, 9)
	tex[8:32, 128:152] = (STONE_A * 0.6 + STONE_B * 0.4) * 0.80   # the facet it rests on, in shadow
	tex[8:32, 158:182] = (STONE_A * 0.6 + STONE_B * 0.4) * 1.08   # the top facet, catching the light
	return quadkit.to_mesh(parts), Image.fromarray(np.clip(np.round(tex / 3) * 3, 0, 255).astype(np.uint8), "RGB")


def main():
	sm, st = stone(); rm, rt = r1.resin(); pm, pt = r1.stone()
	quadkit.panelize(sm, name="stone"); quadkit.panelize(pm, quiet=True)
	lo, hi = sm.bounds(); print(np.round(hi - lo, 3))
	st.save(os.path.join(HERE, "preview", "variants", "stone_round2.png"))
	write_viewer(os.path.join(HERE, "preview", "variants", "resource_items_viewer.html"), "Stone, resin, plant fiber viewer",
				 [("New stone: flat round, axe flint", sm, st), ("Resin (see-through)", rm, rt, 0.72), ("Previous stone", pm, pt), now.stones()[0],
				  now.obj_item("resin", "resin", "Resin, in game now"), now.obj_item("plant_fiber", "plant_fiber", "Plant fiber, in game now")])
	print("wrote viewer")


if __name__ == "__main__":
	main()
