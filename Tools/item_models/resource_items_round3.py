"""Stone round 3 (Mark 2026-12-06 on round 2's flattened ball: "it's too perfectly round, can you make it like uneven on
the top and not so perfect"). Still a flat, rounded cobble in the axe head's flint, but no longer turned on a lathe:
- its outline seen from above is lumpy - twelve corners at unequal angles and distances, so it bulges on one side and is
  flatter on another;
- it does not rise evenly: the rings above the middle slide off to one side as they climb, so one shoulder is steep and
  the other a long slope, and the top facet sits off-centre and is bigger than the one underneath;
- the bands are unequal heights.
Every ring is still the same outline only scaled and shifted, so every panel stays flat and four-sided (MODEL_RULES.md).
Texture (Mark, same day: "The texture should line up with the model of it, maybe you can make it like slope dependent"):
the painted flint faces ARE the model's faces now. Each panel is painted as one struck face whose shade comes from the
way that panel really tilts - faces turned up are pale, steep sides mid grey, the underside dark, a little lighter on
the side the light comes from - with a thin bright chipped edge exactly along the panel's upper and leading edges.
Resin is round 1's. Run: python Tools/item_models/resource_items_round3.py   Nothing is written to Assets."""
import math, os, sys
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import quadkit  # noqa: E402
import resource_items_round1 as r1  # noqa: E402
import resource_items_round2 as r2  # noqa: E402
import resource_items_view as now  # noqa: E402
from make_viewer import write_viewer  # noqa: E402

PPM, RAD = 256.0, 0.150
# the stone seen from above: (angle in degrees, distance as a fraction of RAD) for each of its twelve corners
PLAN = [(4, 1.02), (31, 1.09), (63, 0.97), (88, 1.00), (121, 1.10), (152, 0.99), (178, 0.90), (212, 0.96), (239, 1.07), (272, 0.95), (301, 1.03), (334, 0.94)]
OUTLINE = [(RAD * k * math.cos(math.radians(a)), RAD * k * math.sin(math.radians(a))) for a, k in PLAN]
# each ring: height (m), scale, sideways shift (m). Widest a little below the middle; the upper rings lean to one side.
RINGS = [(0.000, 0.24, (-0.010, 0.006)), (0.022, 0.66, (-0.004, 0.002)), (0.058, 0.93, (0.0, 0.0)), (0.092, 1.00, (0.003, -0.002)),
		 (0.124, 0.90, (0.012, -0.008)), (0.148, 0.70, (0.026, -0.016)), (0.164, 0.44, (0.040, -0.022))]


def stone():
	loop = np.array(OUTLINE + [OUTLINE[0]])
	g = np.array([[(x, sy + k * y, sz + k * z) for (y, z) in loop] for x, k, (sy, sz) in RINGS])
	ux = r1.steps(g[:, 4])                                   # whole pixels up the side of the stone, measured on its fullest side
	vy = r1.steps(loop * 1.0)
	caps = [(150.0, 24.0), (214.0, 40.0)]
	n = len(OUTLINE)
	parts = [quadkit.skin(g, list(ux), list(vy)),
			 quadkit.cap(g[0, :n], (-1, 0, 0), caps[0], PPM, (0, 1, 0), (0, 0, 1)),
			 quadkit.cap(g[-1, :n], (1, 0, 0), caps[1], PPM, (0, 1, 0), (0, 0, 1))]
	rng = np.random.default_rng(2026 + sum(map(ord, "resource_stone")))
	W, H = int(ux[-1]), int(vy[-1])
	mid = r2.STONE_A * 0.55 + r2.STONE_B * 0.45
	sun = np.array([0.0, -0.6, 0.8])                          # the side the light comes from (round the stone)

	def face_shade(normal):
		up = normal[0]                                        # +x is up for this stone
		return 0.80 + 0.26 * up + 0.07 * float(normal @ sun) * (1 - abs(up))

	tex = np.zeros((256, 256, 3)) + mid * 0.9
	for i in range(len(RINGS) - 1):
		for j in range(n):
			q = [g[i, j], g[i, j + 1], g[i + 1, j + 1], g[i + 1, j]]
			nrm = np.cross(q[2] - q[0], q[3] - q[1]); nrm /= np.linalg.norm(nrm)
			if nrm @ (sum(q) / 4 - g[i:i + 2, :n].mean((0, 1))) < 0: nrm = -nrm
			u0, u1, v0, v1 = int(ux[i]), int(ux[i + 1]), int(vy[j]), int(vy[j + 1])
			tone = rng.uniform(0, 1)
			cell = (r2.STONE_A * tone + r2.STONE_B * (1 - tone)) * (face_shade(nrm) + rng.uniform(-0.035, 0.035))
			block = np.zeros((v1 - v0, u1 - u0, 3)) + cell
			block[:, -1] *= 1.08                                  # the chipped edge along the top of the face
			block[0, :] *= 1.045                                  # ... and down its leading side
			block += (rng.random(block.shape[:2] + (1,)) - 0.5) * 5   # the grit of the stone
			tex[v0:v1, u0:u1] = block
	for (cx, cy), half, nrm in ((caps[0], 20, np.array([-1.0, 0, 0])), (caps[1], 30, np.array([1.0, 0, 0]))):
		blk = np.zeros((2 * half, 2 * half, 3)) + mid * face_shade(nrm)
		blk += (rng.random((2 * half, 2 * half, 1)) - 0.5) * 5
		tex[int(cy) - half:int(cy) + half, int(cx) - half:int(cx) + half] = blk
	return quadkit.to_mesh(parts), Image.fromarray(np.clip(np.round(tex / 3) * 3, 0, 255).astype(np.uint8), "RGB")


def main():
	sm, st = stone(); rm, rt = r1.resin(); pm, pt = r2.stone()
	quadkit.panelize(sm, name="stone"); quadkit.panelize(pm, quiet=True)
	lo, hi = sm.bounds(); print(np.round(hi - lo, 3))
	write_viewer(os.path.join(HERE, "preview", "variants", "resource_items_viewer.html"), "Stone, resin, plant fiber viewer",
				 [("New stone: uneven cobble", sm, st), ("Resin (see-through)", rm, rt, 0.72), ("Previous stone: perfect round", pm, pt), now.stones()[0],
				  now.obj_item("resin", "resin", "Resin, in game now"), now.obj_item("plant_fiber", "plant_fiber", "Plant fiber, in game now")])
	print("wrote viewer")


if __name__ == "__main__":
	main()
