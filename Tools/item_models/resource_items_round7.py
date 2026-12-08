"""Stone round 7 and resin (Mark 2026-12-06 on round 6: "Can you make the top portion not centered? I think that's why it
looks so bad ... Still not too big on the shape of the rock, the faces seem to pop in and out too"; resin: "IS see
through, you can remove that thing from the middle of it").
Stone: rebuilt on a different layout so nothing is centred on the top. Round 6 was rings closing to a point on top (an
umbrella of wedge faces). This one starts from a tilted block rounded off into a ball - six patches of sixteen faces -
so the faces are all much the same size and their pattern runs skew across the stone. Then: flattened a little,
swollen unevenly, and trimmed flat in a few places (shallower than before, with a flat base to sit on).
Faces popping in and out: round 6 gave every face a random lighter or darker grey, so neighbours looked raised and
sunk, and its deep breaks bent the faces that crossed them. Now a face's grey comes only from how it tilts, with the
warm/cool grey drifting slowly across the stone, and the breaks are shallow enough that no face bends much.
Resin: round 5's glossy bead, the dark heart removed, clear in the middle and denser at the rim.
Run: python Tools/item_models/resource_items_round7.py   Nothing is written to Assets."""
import math, os, sys
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import quadkit  # noqa: E402
import resource_items_round2 as r2  # noqa: E402
import resource_items_round5 as r5  # noqa: E402
import resource_items_round6 as r6  # noqa: E402
import resource_items_view as now  # noqa: E402
from make_viewer import write_viewer  # noqa: E402

PPM, N, CELL = 256.0, 4, 15                             # 4 x 4 faces a patch, 15 px a face
HALF = np.array([0.108, 0.150, 0.138])                  # half height (x is up), half length, half width
BREAKS = [(-90, 0, 0.80), (20, 30, 0.93), (-5, 140, 0.94), (35, 215, 0.92), (60, 320, 0.95), (10, 275, 0.95)]   # (up from level, round, depth); the first is the base
SUN = np.array([0.0, -0.6, 0.8])


def rot(axis, deg):
	c, s = math.cos(math.radians(deg)), math.sin(math.radians(deg))
	m = np.eye(3); i, j = [(1, 2), (0, 2), (0, 1)][axis]
	m[i, i], m[i, j], m[j, i], m[j, j] = c, -s, s, c
	return m


# Faces squared up and down (Mark 2026-12-06: "Don't make the faces diamond angled ... squared up/down wise"): the block is
# only turned about the upright axis, so its rows run level and its columns run upright. The top stays off-centre because the
# upper half leans to one side (LEAN), not because the block is tipped.
TILT = rot(0, 20)
LEAN = np.array([0.0, 0.034, -0.020])                   # how far the very top sits to the side of the base


def place(p):
	"""A point of the block -> the stone's surface."""
	d = TILT @ (p / np.linalg.norm(p))
	v = d * HALF
	v *= 1 + 0.05 * math.sin(7.0 * d[1] + 1.0) * math.cos(5.0 * d[2]) + 0.04 * math.sin(6.0 * d[0] - 2.0 * d[2] + 0.5)   # uneven swelling
	for el, az, depth in BREAKS:
		e, a = math.radians(el), math.radians(az)
		nrm = np.array([math.sin(e), math.cos(e) * math.cos(a), math.cos(e) * math.sin(a)])
		reach = depth / math.sqrt(((nrm / HALF) ** 2).sum())
		if v @ nrm > reach:
			v = v * (reach / (v @ nrm))
	h = np.clip((v[0] / HALF[0] + 1) / 2, 0, 1)             # 0 at the base, 1 at the top
	return v + LEAN * h * h


def stone():
	tris, uvs = [], []
	tex = np.zeros((256, 256, 3)) + (r2.STONE_A + r2.STONE_B) / 2 * 0.8
	rng = np.random.default_rng(2026 + sum(map(ord, "resource_stone")))
	k = 0
	for axis in range(3):
		for sign in (-1, 1):
			a, b = [(1, 2), (0, 2), (0, 1)][axis]
			grid = np.zeros((N + 1, N + 1, 3))
			for i in range(N + 1):
				for j in range(N + 1):
					p = np.zeros(3); p[axis] = sign; p[a] = math.tan(math.radians(-45 + 90 * i / N)); p[b] = math.tan(math.radians(-45 + 90 * j / N))   # even angles, so the faces come out even
					grid[i, j] = place(p)
			ox, oy = 4 + (k % 3) * (N * CELL + 6), 4 + (k // 3) * (N * CELL + 6)
			for i in range(N):
				for j in range(N):
					q = [grid[i, j], grid[i + 1, j], grid[i + 1, j + 1], grid[i, j + 1]]
					u0, v0 = ox + i * CELL, oy + j * CELL
					uv = [(u0, v0), (u0 + CELL, v0), (u0 + CELL, v0 + CELL), (u0, v0 + CELL)]
					centre = sum(q) / 4
					quadkit._quad(q, uv, centre, tris, uvs)
					nr = np.cross(q[2] - q[0], q[3] - q[1]); nr /= np.linalg.norm(nr)
					if nr @ centre < 0: nr = -nr
					warm = 0.5 + 0.5 * math.sin(9.0 * centre[1] + 6.0 * centre[2] + 1.0)             # warm / cool grey drifts slowly across the stone
					tone = (r2.STONE_A * warm + r2.STONE_B * (1 - warm)) * (0.80 + 0.24 * nr[0] + 0.07 * float(nr @ SUN) * (1 - abs(nr[0])))
					blk = np.zeros((CELL, CELL, 3)) + tone + (rng.random((CELL, CELL, 1)) - 0.5) * 5
					if rng.random() < 0.25:
						blk[int(rng.integers(0, CELL)), int(rng.integers(0, CELL))] *= 0.8                # the odd pit
					tex[v0:v0 + CELL, u0:u0 + CELL] = blk
			k += 1
	lo = np.array(tris).reshape(-1, 3).min(0)
	m = quadkit.to_mesh([(np.array(tris) - np.array([lo[0], 0, 0]), np.array(uvs, float))])
	return m, Image.fromarray(np.clip(np.round(tex), 0, 255).astype(np.uint8), "RGB")


def main():
	sm, st = stone(); rm, rt = r5.resin(); pm, pt = r6.stone()
	quadkit.panelize(sm, name="stone"); quadkit.panelize(pm, quiet=True)
	keep = rm.vertex_normals; quadkit.panelize(rm, quiet=True); rm.vertex_normals = keep
	lo, hi = sm.bounds(); print(np.round(hi - lo, 3))
	write_viewer(os.path.join(HERE, "preview", "variants", "resource_items_viewer.html"), "Stone, resin, plant fiber viewer",
				 [("Stone: nothing centred on top", sm, st), ("Resin: glossy, see-through", rm, rt, 0.42, 0.9), ("Previous stone", pm, pt), now.stones()[0],
				  now.obj_item("resin", "resin", "Resin, in game now")])
	print("wrote viewer")


if __name__ == "__main__":
	main()
