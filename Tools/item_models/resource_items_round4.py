"""Resin and stone, round 4 (Mark 2026-12-06: resin - "more of a sphere? Smooth it out? I don't really want it to be rigid
like that"; stone round 3 - "I don't really like how it looks, at all"; plant fiber - "good don't even bother with it").
Resin: a truer, finer sphere (sixteen sides by nine bands) and shaded smooth, so it reads as one glossy bead with no
facets. Still flat panels on whole pixels underneath (MODEL_RULES.md) and still drawn see-through.
Stone: three shapes side by side to choose a direction from:
  A  smooth rock     - a lumpy rounded rock, shaded smooth like the resin, weathered stone in the axe head's greys
                       (the one aimed at Valheim's stone, which Mark gave as the example)
  B  angular chunk   - a few big flat faces, crisp, each face shaded by its slope
  C  round 3's stone - kept for comparison
Run: python Tools/item_models/resource_items_round4.py   Nothing is written to Assets."""
import math, os, sys
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import quadkit  # noqa: E402
import grapple_round1 as gr  # noqa: E402
import resource_items_round1 as r1  # noqa: E402
import resource_items_round2 as r2  # noqa: E402
import resource_items_round3 as r3  # noqa: E402
import resource_items_view as now  # noqa: E402
from make_viewer import write_viewer  # noqa: E402

PPM = 256.0


# ---------------------------------------------------------------- resin
SIDES, SIDE_PX = 16, 8
RES_R = SIDE_PX / PPM / (2 * math.sin(math.pi / SIDES))   # 0.080 m
ARC_PX = [2, 8, 15, 22, 29, 36, 43, 50, 57, 62]


def resin():
	phi = [a / (RES_R * PPM) for a in ARC_PX]
	th = [2 * math.pi * j / SIDES for j in range(SIDES + 1)]
	g = np.array([[(RES_R - RES_R * math.cos(p), RES_R * math.sin(p) * math.cos(t), RES_R * math.sin(p) * math.sin(t)) for t in th] for p in phi])
	caps = [(150.0, 20.0), (170.0, 20.0)]
	parts = [quadkit.skin(g, ARC_PX, [j * SIDE_PX for j in range(SIDES + 1)]),
			 quadkit.cap(g[0, :SIDES], (-1, 0, 0), caps[0], PPM, (0, 1, 0), (0, 0, 1)),
			 quadkit.cap(g[-1, :SIDES], (1, 0, 0), caps[1], PPM, (0, 1, 0), (0, 0, 1))]
	rng = np.random.default_rng(31)
	W, H = 66, SIDES * SIDE_PX
	up = (np.arange(W) / (W - 1))[None, :]
	deep, body, glow = np.array([150, 34, 16.0]), np.array([222, 86, 28.0]), np.array([255, 164, 70.0])
	col = deep * (1 - up[..., None]) + body * up[..., None]
	n = gr.noise(rng, H, W, 3)
	g01 = np.clip((up - 0.45) / 0.4, 0, 1) * (0.35 + 0.65 * n)
	col = col * (1 - 0.55 * g01[..., None]) + glow * 0.55 * g01[..., None]
	for _ in range(8):                                       # trapped bubbles
		y, x = int(rng.integers(0, H)), int(rng.integers(8, W - 10))
		col[y, x] = glow + 20; col[(y + 1) % H, x] = col[(y + 1) % H, x] * 0.82
	tex = np.zeros((256, 256, 3)) + body
	tex[:H, :W] = col
	tex[10:30, 140:160] = col[:, 0].mean(0); tex[10:30, 160:180] = col[:, -1].mean(0)   # the two tiny end facets take the colour of the band they close, so no disc shows
	m = quadkit.to_mesh(parts)
	return m, Image.fromarray(np.clip(np.round(tex), 0, 255).astype(np.uint8), "RGB")


# ---------------------------------------------------------------- stones
def stone(outline, rings, paint, seed):
	loop = np.array(list(outline) + [outline[0]])
	n = len(outline)
	g = np.array([[(x, sy + k * y, sz + k * z) for (y, z) in loop] for x, k, (sy, sz) in rings])
	ux = r1.steps(g[:, np.argmax(np.linalg.norm(loop[:-1], axis=1))]); vy = r1.steps(loop)
	W, H = int(ux[-1]), int(vy[-1])
	caps = [(W + 40.0, 30.0), (W + 40.0, 110.0)]
	parts = [quadkit.skin(g, list(ux), list(vy)), quadkit.cap(g[0, :n], (-1, 0, 0), caps[0], PPM, (0, 1, 0), (0, 0, 1)), quadkit.cap(g[-1, :n], (1, 0, 0), caps[1], PPM, (0, 1, 0), (0, 0, 1))]
	rng = np.random.default_rng(seed)
	mid = r2.STONE_A * 0.55 + r2.STONE_B * 0.45
	tex = np.zeros((256, 256, 3)) + mid * 0.9
	if paint == "mottle":                                    # plain weathered stone: slow cloudy patches of the two greys, a darker fleck here and there
		def mottle(h, w):
			t = (0.6 * gr.noise(rng, h, w, 3) + 0.4 * gr.noise(rng, h, w, 7))[..., None]
			c = (r2.STONE_A * t + r2.STONE_B * (1 - t)) * (0.80 + 0.34 * gr.noise(rng, h, w, 4)[..., None])   # worn pale patches and darker hollows
			c *= 1 - 0.13 * np.clip((gr.noise(rng, h, w, 9) - 0.5) / 0.35, 0, 1)[..., None]                   # darker hollows, soft-edged (no hard shapes)
			c[rng.random((h, w)) > 0.985] *= 0.86
			return c + (rng.random((h, w, 1)) - 0.5) * 4
		tex[:H, :W] = mottle(H, W)
		tex[0:60, W + 10:W + 70] = mottle(60, 60) * 0.9; tex[76:144, W + 6:W + 74] = mottle(68, 68)
	else:                                                    # every panel one struck face, shaded by how it tilts (round 3)
		sun = np.array([0.0, -0.6, 0.8])
		shade = lambda nr: 0.80 + 0.26 * nr[0] + 0.07 * float(nr @ sun) * (1 - abs(nr[0]))
		for i in range(len(rings) - 1):
			for j in range(n):
				q = [g[i, j], g[i, j + 1], g[i + 1, j + 1], g[i + 1, j]]
				nr = np.cross(q[2] - q[0], q[3] - q[1]); nr /= np.linalg.norm(nr)
				if nr @ (sum(q) / 4 - g[i:i + 2, :n].mean((0, 1))) < 0: nr = -nr
				t = rng.uniform(0, 1)
				blk = np.zeros((int(vy[j + 1] - vy[j]), int(ux[i + 1] - ux[i]), 3)) + (r2.STONE_A * t + r2.STONE_B * (1 - t)) * (shade(nr) + rng.uniform(-0.035, 0.035))
				blk[:, -1] *= 1.08; blk[0, :] *= 1.045
				tex[int(vy[j]):int(vy[j + 1]), int(ux[i]):int(ux[i + 1])] = blk + (rng.random(blk.shape[:2] + (1,)) - 0.5) * 5
		tex[0:60, W + 10:W + 70] = mid * shade(np.array([-1.0, 0, 0])); tex[76:144, W + 6:W + 74] = mid * shade(np.array([1.0, 0, 0]))
	return quadkit.to_mesh(parts), Image.fromarray(np.clip(np.round(tex), 0, 255).astype(np.uint8), "RGB")


def cobble():
	"""A lumpy rounded rock, taller than round 3's disc and bulging unevenly (Mark pointed at Valheim's stone)."""
	rad = 0.140
	out = []
	for j in range(16):
		a = 2 * math.pi * j / 16
		k = 1 + 0.09 * math.sin(2 * a + 1.0) + 0.06 * math.sin(3 * a - 0.4) + 0.03 * math.sin(5 * a + 2.0)
		out.append((rad * k * math.cos(a), rad * k * math.sin(a)))
	rings = [(0.000, 0.24, (-0.010, 0.006)), (0.012, 0.56, (-0.006, 0.004)), (0.036, 0.84, (-0.002, 0.002)), (0.066, 0.98, (0.0, 0.0)), (0.100, 1.00, (0.004, -0.003)),
			 (0.132, 0.93, (0.010, -0.008)), (0.160, 0.80, (0.020, -0.014)), (0.182, 0.60, (0.030, -0.018)), (0.196, 0.34, (0.038, -0.020)), (0.202, 0.10, (0.041, -0.021))]   # closes to a facet too small to see
	m, t = stone(out, rings, "mottle", 5)
	return quadkit.smooth(m), t


def chunk():
	out = [(0.150, -0.020), (0.084, 0.118), (-0.050, 0.136), (-0.158, 0.030), (-0.116, -0.104), (0.036, -0.134)]
	rings = [(0.000, 0.58, (0.012, -0.006)), (0.050, 1.00, (0.0, 0.0)), (0.118, 0.88, (-0.010, 0.012)), (0.168, 0.46, (-0.030, 0.024))]
	return stone(out, rings, "faces", 9)


def main():
	rm, rt = resin(); quadkit.panelize(rm, name="resin"); quadkit.smooth(rm)
	a, at = cobble(); b, bt = chunk(); c, ct = r3.stone()
	for nm, m in (("stone A", a), ("stone B", b)):
		keep = getattr(m, "vertex_normals", None); quadkit.panelize(m, name=nm)
		if keep is not None: m.vertex_normals = keep
	quadkit.panelize(c, quiet=True)
	write_viewer(os.path.join(HERE, "preview", "variants", "resource_items_viewer.html"), "Stone, resin, plant fiber viewer",
				 [("Resin: smooth sphere", rm, rt, 0.72), ("Stone A: smooth lumpy rock", a, at), ("Stone B: angular chunk", b, bt), ("Stone C: last one", c, ct),
				  now.stones()[0], now.obj_item("resin", "resin", "Resin, in game now")])
	print("wrote viewer")


if __name__ == "__main__":
	main()
