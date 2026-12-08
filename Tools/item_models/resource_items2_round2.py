"""Flint round 2 (Mark 2026-12-06 on round 1: "There should never be vertices pointing out on their own. At most a whole
face is the furthest any part of the object can go ... look at the flint ... quite a few vertices on that stand alone as
the furthest point. Our stone doesn't do that ... Make that a rule for all modeling"). MODEL_RULES.md rule 5.
The flint is built as before (pale grey nodule, broad struck faces), with more faces (4 x 4 a patch, as the stone), and
then every corner that stuck out is pulled back toward its neighbours until none is sharper than the stone's corners
(quadkit.settle_peaks). Faces are painted after that, from the shape as it ends up. Bone and animal fat are round 1's.
Run: python Tools/item_models/resource_items2_round2.py   Nothing is written to Assets."""
import math, os, sys
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import quadkit  # noqa: E402
import resource_items_round7 as r7  # noqa: E402
import resource_items2_round1 as b1  # noqa: E402
import resource_items_view as v1  # noqa: E402
from make_viewer import write_viewer  # noqa: E402

N, CELL, LIMIT = 4, 12, 30.0
BREAKS = [(-90, 0, 0.78), (90, 0, 0.90), (18, 40, 0.88), (-6, 165, 0.90), (30, 250, 0.87), (8, 320, 0.92)]


def flint():
	turn = r7.rot(0, 14)
	def place(p):
		d = turn @ (p / np.linalg.norm(p))
		v = d * b1.F_HALF * (1 + 0.04 * math.sin(6.0 * d[1] + 0.7) * math.cos(4.0 * d[2]))
		for el, az, depth in BREAKS:
			e, a = math.radians(el), math.radians(az)
			nrm = np.array([math.sin(e), math.cos(e) * math.cos(a), math.cos(e) * math.sin(a)])
			reach = depth / math.sqrt(((nrm / b1.F_HALF) ** 2).sum())
			if v @ nrm > reach: v = v * (reach / (v @ nrm))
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
	before, after, sharpest = quadkit.settle_peaks(m, LIMIT)
	print(f"flint: corners sticking out before {before}, after {after}; sharpest corner now {sharpest:.0f} deg")
	rng = np.random.default_rng(41)
	tex = np.zeros((256, 256, 3)) + b1.F_BASE
	for f, (u0, v0) in enumerate(cells):                      # paint each face from the shape as it ended up
		t0, t1 = m.tris[2 * f], m.tris[2 * f + 1]
		nr = np.cross(t0[1] - t0[0], t0[2] - t0[0]) + np.cross(t1[1] - t1[0], t1[2] - t1[0]); nr /= np.linalg.norm(nr)
		lit = 0.5 + 0.5 * nr[0] + 0.12 * float(nr @ r7.SUN) * (1 - abs(nr[0]))
		tone = b1.F_SHADOW * (1 - min(lit / 0.6, 1)) + b1.F_BASE * min(lit / 0.6, 1) if lit < 0.6 else b1.F_BASE * (1 - (lit - 0.6) / 0.4 * 0.55) + b1.F_LIGHT * (lit - 0.6) / 0.4 * 0.55
		yy, xx = np.mgrid[0:CELL, 0:CELL]
		ripple = np.sin(np.hypot(xx - rng.choice([-6, CELL + 6]), yy - rng.choice([-6, CELL + 6])) * 1.15) * 0.018
		blk = tone[None, None, :] * (1 + ripple)[..., None] + (rng.random((CELL, CELL, 1)) - 0.5) * 3
		if rng.random() < 0.3:
			blk[int(rng.integers(1, CELL - 1)), int(rng.integers(1, CELL - 1))] *= 0.62
		tex[v0:v0 + CELL, u0:u0 + CELL] = blk
	lo = m.tris.reshape(-1, 3)[:, 0].min(); m.tris = m.tris - np.array([lo, 0, 0])
	return m, b1.img(tex)


def main():
	fm, ft = flint(); bm, bt = b1.bone(); am, at = b1.fat(); pm, pt = b1.flint()
	for nm, m in (("flint", fm), ("bone", bm), ("animal fat", am)):
		quadkit.panelize(m, name=nm)
	quadkit.panelize(pm, quiet=True)
	quadkit.smooth(am, crease_deg=62)
	write_viewer(os.path.join(HERE, "preview", "variants", "resource_items2_viewer.html"), "Flint, bone, animal fat viewer",
				 [("Flint: no corner sticks out", fm, ft, 1.0, 0.35), ("Bone", bm, bt), ("Animal fat", am, at, 1.0, 0.2), ("Previous flint", pm, pt, 1.0, 0.35),
				  v1.obj_item("flint", "flint", "Flint, in game now"), v1.obj_item("bone", "bone", "Bone, in game now"), v1.obj_item("animal_fat", "animal_fat", "Animal fat, in game now")])
	print("wrote viewer")


if __name__ == "__main__":
	main()
