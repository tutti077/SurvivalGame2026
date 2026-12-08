"""Stone round 6 (Mark 2026-12-06 on round 5's dark rock: "I want more individual faces on the rock and I hate the
texture, I didn't mean match it ... I wanted it to be that grey we had but this kinda shape. Overall rounded but with
blemishes"). Resin is round 5's.
Shape: the photo's boulder - rounded overall, but knocked about. A squashed round of 84 faces (twelve round by seven
up) that swells unevenly, with seven flat spots where pieces have broken off: wherever the rock sticks out past one of
seven cutting planes it is trimmed back onto that plane, which leaves a flat scar with a crisp rim, as on a real stone.
Texture: the grey we had (the stone axe head's two greys). Each face one plain tone from how it tilts - paler toward
the sky, darker underneath - with grit and the odd dark pit. No outlines, no ochre, no streaks.
The faces are hard (not smoothed). Because corners are moved one by one, panels are no longer exactly flat; each panel
still takes one normal and one whole-pixel rectangle, so no triangle shows (MODEL_RULES.md; the script prints the twist).
Run: python Tools/item_models/resource_items_round6.py   Nothing is written to Assets."""
import math, os, sys
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import quadkit  # noqa: E402
import resource_items_round1 as r1  # noqa: E402
import resource_items_round2 as r2  # noqa: E402
import resource_items_round5 as r5  # noqa: E402
import resource_items_view as now  # noqa: E402
from make_viewer import write_viewer  # noqa: E402

PPM = 256.0
HALF = np.array([0.112, 0.152, 0.142])                  # half height, half length, half width
PHI = [12, 35, 58, 80, 102, 124, 146, 168]              # rings, degrees up from the underside
THETA = [0, 27, 62, 91, 118, 152, 181, 207, 243, 270, 301, 333]   # twelve sides, not evenly spaced
# breaks: (degrees up from level, degrees round, how deep: 1 = just touching the surface, lower = a bigger piece gone)
BREAKS = [(24, 18, 0.86), (-8, 96, 0.91), (38, 172, 0.84), (6, 248, 0.88), (52, 304, 0.90), (-28, 332, 0.91), (80, 110, 0.93)]
SUN = np.array([0.0, -0.6, 0.8])


def shape():
	g = np.zeros((len(PHI), len(THETA) + 1, 3))
	for i, p in enumerate(PHI):
		for j, t in enumerate(THETA + [THETA[0] + 360]):
			pr, tr = math.radians(p), math.radians(t)
			v = np.array([-math.cos(pr), math.sin(pr) * math.cos(tr), math.sin(pr) * math.sin(tr)]) * HALF
			v *= 1 + 0.05 * math.sin(2 * tr + 1.0 + 0.8 * pr) + 0.035 * math.sin(3 * tr - 1.3 * pr) + 0.03 * math.cos(2 * pr + tr)   # uneven swelling
			if True:
				for el, az, depth in BREAKS:
					e, a = math.radians(el), math.radians(az)
					nrm = np.array([math.sin(e), math.cos(e) * math.cos(a), math.cos(e) * math.sin(a)])
					reach = depth / math.sqrt(((nrm / HALF) ** 2).sum())
					if v @ nrm > reach:
						v = v * (reach / (v @ nrm))                  # trimmed back onto the break
			g[i, j] = v + np.array([HALF[0], 0, 0])
	return g


def stone():
	g = shape(); n = len(THETA)
	ref = np.array([[-math.cos(math.radians(p)) * HALF[0], math.sin(math.radians(p)) * HALF[1], 0] for p in PHI])
	ux = r1.steps(ref)                                       # whole pixels up the side
	eq = np.array([[0, math.cos(math.radians(t)) * HALF[1], math.sin(math.radians(t)) * HALF[2]] for t in THETA + [THETA[0] + 360]])
	vy = r1.steps(eq)                                        # ... and round the middle
	W, H = int(ux[-1]), int(vy[-1])
	caps = [(W + 40.0, 30.0), (W + 40.0, 100.0)]
	parts = [quadkit.skin(g, list(ux), list(vy)), quadkit.cap(g[0, :n], (-1, 0, 0), caps[0], PPM, (0, 1, 0), (0, 0, 1)), quadkit.cap(g[-1, :n], (1, 0, 0), caps[1], PPM, (0, 1, 0), (0, 0, 1))]
	rng = np.random.default_rng(2026 + sum(map(ord, "resource_stone")))
	centre = np.array([HALF[0], 0, 0])

	def face(h, w, nr):
		t = rng.uniform(0, 1)
		tone = (r2.STONE_A * t + r2.STONE_B * (1 - t)) * (0.80 + 0.24 * nr[0] + 0.07 * float(nr @ SUN) * (1 - abs(nr[0])) + rng.uniform(-0.03, 0.03))
		blk = np.zeros((h, w, 3)) + tone + (rng.random((h, w, 1)) - 0.5) * 5
		if rng.random() < 0.3:                               # the odd pit
			for _ in range(int(rng.integers(1, 4))):
				blk[int(rng.integers(0, h)), int(rng.integers(0, w))] *= 0.78
		return blk

	tex = np.zeros((256, 256, 3)) + (r2.STONE_A + r2.STONE_B) / 2 * 0.8
	for i in range(len(PHI) - 1):
		for j in range(n):
			q = [g[i, j], g[i, j + 1], g[i + 1, j + 1], g[i + 1, j]]
			nr = np.cross(q[2] - q[0], q[3] - q[1]); nr /= np.linalg.norm(nr)
			if nr @ (sum(q) / 4 - centre) < 0: nr = -nr
			tex[int(vy[j]):int(vy[j + 1]), int(ux[i]):int(ux[i + 1])] = face(int(vy[j + 1] - vy[j]), int(ux[i + 1] - ux[i]), nr)
	tex[0:60, W + 10:W + 70] = face(60, 60, np.array([-1.0, 0, 0])); tex[70:130, W + 10:W + 70] = face(60, 60, np.array([1.0, 0, 0]))
	return quadkit.to_mesh(parts), Image.fromarray(np.clip(np.round(tex), 0, 255).astype(np.uint8), "RGB")


def resin():
	"""Round 5's glossy bead made visibly see-through (Mark: "Resin isn't see through at all as far as I can tell!"). A
	plain orange ball in front of its own orange back looks solid, so there is now something to see through TO: a darker
	heart of resin deep inside it, and the bead itself is clearer in the middle and denser toward its rim."""
	import resource_items_round4 as r4
	R = r4.RES_R
	def ball(rad, sides, arcs_deg, ux, vy):
		th = [2 * math.pi * j / sides for j in range(sides + 1)]
		g = np.array([[(R - rad * math.cos(math.radians(p)), rad * math.sin(math.radians(p)) * math.cos(t), rad * math.sin(math.radians(p)) * math.sin(t)) for t in th] for p in arcs_deg])
		return g, [quadkit.skin(g, ux, vy)]
	gi, core = ball(R * 0.46, 12, [12, 38, 64, 90, 116, 142, 168], [148, 150, 152, 154, 156, 158, 160], [40 + j for j in range(13)])   # the heart, drawn first so the bead is seen over it
	core += [quadkit.cap(gi[0, :12], (-1, 0, 0), (154.0, 46.0), 8.0, (0, 1, 0), (0, 0, 1)), quadkit.cap(gi[-1, :12], (1, 0, 0), (154.0, 46.0), 8.0, (0, 1, 0), (0, 0, 1))]
	om, tex = r5.resin()
	t = np.asarray(tex, float).copy()
	t[36:60, 144:168] = (104, 22, 10)
	uvpx = np.stack([om.uv[..., 0] * 256, (1 - om.uv[..., 1]) * 256], -1)
	m = quadkit.to_mesh(core + [(om.tris, uvpx)])
	return quadkit.smooth(m, crease_deg=60), Image.fromarray(np.round(t).astype(np.uint8), "RGB")


def main():
	sm, st = stone(); rm, rt = resin(); pm, pt = r5.rock()
	quadkit.panelize(sm, name="stone"); quadkit.panelize(pm, quiet=True)
	lo, hi = sm.bounds(); print(np.round(hi - lo, 3))
	write_viewer(os.path.join(HERE, "preview", "variants", "resource_items_viewer.html"), "Stone, resin, plant fiber viewer",
				 [("Stone: grey, many faces, broken spots", sm, st), ("Resin: glossy, see-through", rm, rt, 0.42, 0.9), ("Previous stone (dark)", pm, pt), now.stones()[0],
				  now.obj_item("resin", "resin", "Resin, in game now")])
	print("wrote viewer")


if __name__ == "__main__":
	main()
