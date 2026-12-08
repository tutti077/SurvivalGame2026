"""Bone and flint, round 4 (Mark 2026-12-06: "Make that 2 bone nubs on both side. Flint looks worse, you just flattened
that side out instead of adding more faces overall ... elongate it a little ... make it stand out from stone more.
Animal fat good commit it"). Animal fat is round 3's, approved.
Bone: both ends now carry the two knuckles with the groove between them.
Flint: rebuilt rather than flattened. 150 faces (5 x 5 a patch) instead of 54, so it is round where it should be round
with no big flat side; the only flat is the one it rests on. Longer and slimmer (33 cm), thicker at one end and
tapering to the other, so its outline is nothing like the stone's squat round. And it is told apart from stone at a
glance: the pale glassy grey of Mark's photo over most of it, with a patch of chalk-white rind left on one shoulder,
the way a flint nodule comes out of the ground, and a stronger shine than the matt stone.
Both pass rule 5 (no corner sticks out) and have no stray triangles. Run: python Tools/item_models/resource_items2_round4.py"""
import math, os, sys
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import quadkit  # noqa: E402
import resource_items_round7 as r7  # noqa: E402
import resource_items2_round1 as b1  # noqa: E402
import resource_items2_round2 as b2  # noqa: E402
import resource_items2_round3 as b3  # noqa: E402
import resource_items_view as v1  # noqa: E402
from make_viewer import write_viewer  # noqa: E402

PPM = 256.0


def bone():
	b3.B_PX = [0, 4, 10, 19, 29, 41, 56, 75, 90, 102, 112, 121, 127, 131]
	b3.B_R = [.030, .042, .046, .040, .030, .024, .022, .022, .024, .030, .040, .046, .042, .030]
	b3.B_LOBE = [1.0, 1.0, 0.95, 0.65, 0.28, 0.06, 0, 0, 0.06, 0.28, 0.65, 0.95, 1.0, 1.0]
	b3.B_DROP = [0.024, 0.012, 0.003, 0, 0, 0, 0, 0, 0, 0, 0, -0.003, -0.012, -0.024]   # negative = the knuckles reach further up, at the top end
	b3.B_OVAL = [0] * 14
	return b3.bone()


F_HALF = np.array([0.046, 0.165, 0.078])                # 33 cm long, slim, low
N, CELL = 5, 10
CORTEX = np.array([0.55, -0.45, 0.70]) / np.linalg.norm([0.55, -0.45, 0.70])   # which shoulder still has its chalk rind
RIND = np.array([234, 228, 214.0])
RIND_LIMIT = 0.62                                       # round 5 turns the rind off (Mark: "weird discoloration")


def flint():
	turn = r7.rot(0, 9)
	def place(p):
		d = turn @ (p / np.linalg.norm(p))
		thick = 1 - 0.30 * d[1]                              # thicker at one end, tapering to the other
		v = d * F_HALF * np.array([thick, 1.0, thick])
		v *= 1 + 0.035 * math.sin(5.0 * d[1] + 0.7) * math.cos(4.0 * d[2]) + 0.025 * math.sin(7.0 * d[2] + 3.0 * d[0])
		v[2] += 0.012 * math.sin(d[1] * 1.6)                 # a slight bow along its length
		floor = -0.80 * F_HALF[0]                            # the one flat: what it rests on
		if v[0] < floor: v = v * (floor / v[0])
		return v, d
	tris, uvs, cells = [], [], []
	k = 0
	for axis in range(3):
		for sign in (-1, 1):
			a, b = [(1, 2), (0, 2), (0, 1)][axis]
			grid = np.zeros((N + 1, N + 1, 3)); dirs = np.zeros((N + 1, N + 1, 3))
			for i in range(N + 1):
				for j in range(N + 1):
					p = np.zeros(3); p[axis] = sign; p[a] = math.tan(math.radians(-45 + 90 * i / N)); p[b] = math.tan(math.radians(-45 + 90 * j / N))
					grid[i, j], dirs[i, j] = place(p)
			ox, oy = 4 + (k % 3) * (N * CELL + 6), 4 + (k // 3) * (N * CELL + 6)
			for i in range(N):
				for j in range(N):
					q = [grid[i, j], grid[i + 1, j], grid[i + 1, j + 1], grid[i, j + 1]]
					u0, v0 = ox + i * CELL, oy + j * CELL
					quadkit._quad(q, [(u0, v0), (u0 + CELL, v0), (u0 + CELL, v0 + CELL), (u0, v0 + CELL)], sum(q) / 4, tris, uvs)
					dm = (dirs[i, j] + dirs[i + 1, j] + dirs[i + 1, j + 1] + dirs[i, j + 1]) / 4
					cells.append((u0, v0, dm / np.linalg.norm(dm)))
			k += 1
	m = quadkit.to_mesh([(np.array(tris), np.array(uvs, float))])
	before, after, sharpest = quadkit.settle_peaks(m, 30.0)
	print(f"flint: corners sticking out before {before}, after {after}; sharpest corner now {sharpest:.0f} deg")
	rng = np.random.default_rng(41)
	tex = np.zeros((256, 256, 3)) + b1.F_BASE
	for f, (u0, v0, d) in enumerate(cells):
		t0, t1 = m.tris[2 * f], m.tris[2 * f + 1]
		nr = np.cross(t0[1] - t0[0], t0[2] - t0[0]) + np.cross(t1[1] - t1[0], t1[2] - t1[0]); nr /= np.linalg.norm(nr)
		lit = 0.5 + 0.5 * nr[0] + 0.12 * float(nr @ r7.SUN) * (1 - abs(nr[0]))
		tone = b1.F_SHADOW * (1 - min(lit / 0.6, 1)) + b1.F_BASE * min(lit / 0.6, 1) if lit < 0.6 else b1.F_BASE * (1 - (lit - 0.6) / 0.4 * 0.55) + b1.F_LIGHT * (lit - 0.6) / 0.4 * 0.55
		yy, xx = np.mgrid[0:CELL, 0:CELL]
		ripple = np.sin(np.hypot(xx - rng.choice([-6, CELL + 6]), yy - rng.choice([-6, CELL + 6])) * 1.15) * 0.018
		blk = tone[None, None, :] * (1 + ripple)[..., None] + (rng.random((CELL, CELL, 1)) - 0.5) * 3
		if rng.random() < 0.3:
			blk[int(rng.integers(1, CELL - 1)), int(rng.integers(1, CELL - 1))] *= 0.62
		rind = float(d @ CORTEX) + 0.10 * math.sin(9.0 * d[1] + 4.0 * d[2])        # an uneven-edged patch round one shoulder
		if rind > RIND_LIMIT:                                                     # chalk rind: matt cream-white, pitted
			blk = RIND[None, None, :] * (0.86 + 0.16 * (0.5 + 0.5 * nr[0])) + (rng.random((CELL, CELL, 1)) - 0.5) * 12
			for _ in range(3):
				blk[int(rng.integers(0, CELL)), int(rng.integers(0, CELL))] *= 0.86
		tex[v0:v0 + CELL, u0:u0 + CELL] = blk
	lo = m.tris.reshape(-1, 3)[:, 0].min(); m.tris = m.tris - np.array([lo, 0, 0])
	return m, b1.img(tex)


def main():
	fm, ft = flint(); bm, bt = bone(); am, at = b3.fat(); pf, pft = b2.flint()
	b, a, s = quadkit.settle_peaks(bm, 35.0); print(f"bone: corners sticking out before {b}, after {a}; sharpest now {s:.0f} deg")
	quadkit.settle_peaks(am, 35.0)
	for nm, m in (("flint", fm), ("bone", bm), ("animal fat", am)):
		quadkit.panelize(m, name=nm); lo, hi = m.bounds(); print("   size", np.round(hi - lo, 3))
	quadkit.panelize(pf, quiet=True)
	quadkit.smooth(am, crease_deg=62)
	import resource_items_round7 as st
	sm, stt = st.stone(); quadkit.panelize(sm, quiet=True)
	write_viewer(os.path.join(HERE, "preview", "variants", "resource_items2_viewer.html"), "Flint, bone, animal fat viewer",
				 [("Flint: longer, more faces, chalk rind", fm, ft, 1.0, 0.5), ("Bone: knuckles at both ends", bm, bt), ("Animal fat (approved)", am, at, 1.0, 0.07),
				  ("Stone, for comparison", sm, stt), ("Previous flint", pf, pft, 1.0, 0.35)])
	print("wrote viewer")


if __name__ == "__main__":
	main()
