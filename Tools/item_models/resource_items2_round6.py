"""Flint round 6 (Mark 2026-12-06: "Can we make the object seem kinda textured to look like the arrow heads?").
The flint arrow and flint spear heads read as knapped stone because they are a few broad, flat struck facets, each one
clean even grey, the facets told apart only by how each catches the light. Round 5's flint was round and painted face by
face with ripples and specks, so it read as a smooth pebble.
Now the nodule is knapped: 14 struck planes, each taking a shallow slice off the rounded shape (the deeper ones near the
thin end and the edges, as a knapper works), so its surface is made of flat facets meeting at ridges. Every face that
lies in one facet shares that facet's tilt and so its tone; inside a facet the paint is one clean grey with only the
faintest grain running along the stone, like the arrowhead's. Mark's photo greys, the long tapered shape and the shine
are kept. Bone pile is round 5's.
Passes rule 5 (no corner sticks out) and has no stray triangles. Run: python Tools/item_models/resource_items2_round6.py"""
import math, os, sys
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import quadkit  # noqa: E402
import grapple_round1 as gr  # noqa: E402
import resource_items_round7 as r7  # noqa: E402
import resource_items2_round1 as b1  # noqa: E402
import resource_items2_round4 as b4  # noqa: E402
import resource_items2_round5 as b5  # noqa: E402
from make_viewer import write_viewer  # noqa: E402

N, CELL = 6, 9
rng0 = np.random.default_rng(73)
# struck planes: (direction, how deep - 1 just touches the surface, lower slices more off)
PLANES = [(np.array([0.0, 0.0, 0.0]), 0.0)]
PLANES = []
for i in range(14):
	el = rng0.uniform(-35, 70) if i % 3 else rng0.uniform(10, 85)
	az = 360 * i / 14 + rng0.uniform(-10, 10)
	e, a = math.radians(el), math.radians(az)
	d = np.array([math.sin(e), math.cos(e) * math.cos(a), math.cos(e) * math.sin(a)])
	depth = 0.80 + 0.07 * rng0.random() - 0.06 * max(0.0, d[1])         # deeper slices toward the thin end
	PLANES.append((d, depth))


def flint():
	turn = r7.rot(0, 9)
	H = b4.F_HALF
	def place(p):
		d = turn @ (p / np.linalg.norm(p))
		thick = 1 - 0.30 * d[1]
		v = d * H * np.array([thick, 1.0, thick])
		v *= 1 + 0.02 * math.sin(5.0 * d[1] + 0.7) * math.cos(4.0 * d[2])
		v[2] += 0.012 * math.sin(d[1] * 1.6)
		for nrm, depth in PLANES:                             # knapped: each struck plane takes its slice
			reach = depth * math.sqrt(((nrm * H * np.array([thick, 1.0, thick])) ** 2).sum())   # depth x how far the uncut stone reaches that way
			if v @ nrm > reach: v = v * (reach / (v @ nrm))
		floor = -0.80 * H[0]
		if v[0] < floor: v = v * (floor / v[0])
		return v
	tris, uvs, cells = [], [], []
	k = 0
	for axis in range(3):
		for sign in (-1, 1):
			a, b = [(1, 2), (0, 2), (0, 1)][axis]
			grid = np.zeros((N + 1, N + 1, 3))
			for i in range(N + 1):
				for j in range(N + 1):
					p = np.zeros(3); p[axis] = sign; p[a] = math.tan(math.radians(-45 + 90 * i / N)); p[b] = math.tan(math.radians(-45 + 90 * j / N))
					grid[i, j] = place(p)
			ox, oy = 4 + (k % 3) * (N * CELL + 6), 4 + (k // 3) * (N * CELL + 6)
			for i in range(N):
				for j in range(N):
					q = [grid[i, j], grid[i + 1, j], grid[i + 1, j + 1], grid[i, j + 1]]
					u0, v0 = ox + i * CELL, oy + j * CELL
					quadkit._quad(q, [(u0, v0), (u0 + CELL, v0), (u0 + CELL, v0 + CELL), (u0, v0 + CELL)], sum(q) / 4, tris, uvs)
					cells.append((u0, v0))
			k += 1
	m = quadkit.to_mesh([(np.array(tris), np.array(uvs, float))])
	before, after, sharpest = quadkit.settle_peaks(m, 30.0)
	print(f"flint: corners sticking out before {before}, after {after}; sharpest corner now {sharpest:.0f} deg")
	rng = np.random.default_rng(41)
	tex = np.zeros((256, 256, 3)) + b1.F_BASE
	grain = gr.noise(rng, 256, 256, 40)                       # the faintest grain, shared, so it runs on across faces
	for f, (u0, v0) in enumerate(cells):
		t0, t1 = m.tris[2 * f], m.tris[2 * f + 1]
		nr = np.cross(t0[1] - t0[0], t0[2] - t0[0]) + np.cross(t1[1] - t1[0], t1[2] - t1[0]); nr /= np.linalg.norm(nr)
		lit = 0.5 + 0.5 * nr[0] + 0.12 * float(nr @ r7.SUN) * (1 - abs(nr[0]))
		w = float(np.clip((lit - 0.25) / 0.75, 0, 1))         # wider spread than before, so each facet reads apart from its neighbours
		tone = (b1.F_SHADOW * (1 - w) + b1.F_LIGHT * w * 0.92 + b1.F_BASE * w * 0.08) * 0.86   # a touch down, so lit facets don't wash out to white
		tex[v0:v0 + CELL, u0:u0 + CELL] = tone[None, None, :] * (0.985 + 0.03 * grain[v0:v0 + CELL, u0:u0 + CELL, None])
	lo = m.tris.reshape(-1, 3)[:, 0].min(); m.tris = m.tris - np.array([lo, 0, 0])
	return m, b1.img(tex)


def main():
	fm, ft = flint(); pm, pt = b5.pile(); om, ot = b5.flint()
	sharp, pos, bad, _, _ = quadkit.peaks(fm, 40.0)
	quadkit.panelize(fm, name="flint"); lo, hi = fm.bounds(); print(f"   size {np.round(hi - lo, 3)}, corners sticking out {len(bad)}")
	for m in (pm, om): quadkit.panelize(m, quiet=True)
	import resource_items_round7 as st
	sm, stt = st.stone(); quadkit.panelize(sm, quiet=True)
	import resource_items_view as v1
	arrow = v1.wv.read_obj(os.path.join(HERE, "..", "..", "Assets", "models", "weapons", "flint_spear", "flint_spear.obj"))
	from PIL import Image
	write_viewer(os.path.join(HERE, "preview", "variants", "resource_items2_viewer.html"), "Flint, bone, animal fat viewer",
				 [("Flint: knapped like the arrowheads", fm, ft, 1.0, 0.3), ("Bone pile", pm, pt), ("Previous flint", om, ot, 1.0, 0.5), ("Stone, for comparison", sm, stt),
				  ("Flint spear (the look)", arrow, Image.open(os.path.join(HERE, "..", "..", "Assets", "models", "weapons", "flint_spear", "flint_spear.png")).convert("RGB"))])
	print("wrote viewer")


if __name__ == "__main__":
	main()
