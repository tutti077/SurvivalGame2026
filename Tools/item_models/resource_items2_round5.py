"""Flint and bone, round 5 (Mark 2026-12-06: "The flint has a weird discoloration. Can you make the bone a pile of bones
instead? Also make them skinnier").
Flint: round 4's long nodule without the chalk-white rind patch - one even pale grey all over, glassy shine.
Bone: a small pile of four bones instead of one. Each is round 4's femur (knuckles at both ends, the bone sword's
texture) made 40 % slimmer and given its own length, and each is turned about its own length before it is laid down so
the four show different sides of the painting. Two lie on the ground, two lie across them. Every bone is let down onto
what is under it and settles - each end comes down until it touches the ground or a bone - so a bone lying across another
tilts down to the ground instead of hovering, and none passes into another (checked on a 4 mm height grid).
Both pass rule 5 (no corner sticks out) and have no stray triangles. Run: python Tools/item_models/resource_items2_round5.py"""
import math, os, sys
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import quadkit  # noqa: E402
import resource_items2_round3 as b3  # noqa: E402
import resource_items2_round4 as b4  # noqa: E402
import resource_items_view as v1  # noqa: E402
from make_viewer import write_viewer  # noqa: E402

SLIM = 0.60
# each bone: length (m), turn about its own length (deg), heading on the ground (deg), where its middle lies (m, m)
PILE = [(0.40, 0, 8, (0.000, -0.072)), (0.36, 110, -14, (0.020, 0.074)),
		(0.38, 215, 74, (0.010, 0.006)), (0.30, 300, 118, (-0.030, -0.004))]
GRID = 0.004


def flint():
	b4.RIND_LIMIT = 9.0
	return b4.flint()


def one_bone():
	m, tex = b4.bone()
	quadkit.settle_peaks(m, 35.0)
	return m, tex


def lay(tris, length, roll, heading, at):
	"""A bone (x along it, y and z across) -> lying on the ground: x up, its length level, turned to `heading`."""
	t = tris.reshape(-1, 3).copy()
	lo, hi = t[:, 0].min(), t[:, 0].max()
	t[:, 0] = (t[:, 0] - (lo + hi) / 2) * (length / (hi - lo))
	t[:, 1:] *= SLIM
	c, s = math.cos(math.radians(roll)), math.sin(math.radians(roll))
	y, z = t[:, 1] * c - t[:, 2] * s, t[:, 1] * s + t[:, 2] * c
	along = t[:, 0]
	h = math.radians(heading)
	out = np.stack([y, along * math.cos(h) - z * math.sin(h) + at[0], along * math.sin(h) + z * math.cos(h) + at[1]], -1)
	out[:, 0] -= out[:, 0].min()
	return out.reshape(-1, 3, 3)


def heightfield(tri_sets):
	"""The highest point of what is already in the pile, on a GRID grid, spread one cell so nothing slips between."""
	field = {}
	for T in tri_sets:
		for tri in T:
			ps = [tri[0], tri[1], tri[2], tri.mean(0), (tri[0] + tri[1]) / 2, (tri[1] + tri[2]) / 2, (tri[2] + tri[0]) / 2]
			for p in ps:
				k = (int(math.floor(p[1] / GRID)), int(math.floor(p[2] / GRID)))
				for dy in (-1, 0, 1):
					for dz in (-1, 0, 1):
						kk = (k[0] + dy, k[1] + dz)
						field[kk] = max(field.get(kk, -1.0), p[0])
	return field


def drop(T, placed, heading):
	"""Lay a bone onto the pile and let it settle: each end comes down until it touches the ground or a bone under it,
	so a bone lying across another tilts down to the ground instead of hovering (the lowest resting tilt wins)."""
	h = math.radians(heading)
	pts = np.concatenate([T, (T[:, [0, 1, 2]] + T[:, [1, 2, 0]]) / 2], 1).reshape(-1, 3)
	along = pts[:, 1] * math.cos(h) + pts[:, 2] * math.sin(h)
	along -= (along.min() + along.max()) / 2
	need = -pts[:, 0]                                          # never below the ground
	if placed:
		field = heightfield(placed)
		for i, p in enumerate(pts):
			under = field.get((int(math.floor(p[1] / GRID)), int(math.floor(p[2] / GRID))))
			if under is not None:
				need[i] = max(need[i], under + 0.0015 - p[0])
	best = None
	for k in np.linspace(-0.45, 0.45, 91):                    # tilt (rise per metre along the bone)
		c = float(np.max(need - k * along))
		if best is None or c < best[0]:
			best = (c, k)
	c, k = best
	tv = np.concatenate([T, np.zeros_like(T[..., :1])], -1)[..., :3]
	a3 = (T[..., 1] * math.cos(h) + T[..., 2] * math.sin(h)) - ((pts[:, 1] * math.cos(h) + pts[:, 2] * math.sin(h)).min() + (pts[:, 1] * math.cos(h) + pts[:, 2] * math.sin(h)).max()) / 2
	out = T.copy(); out[..., 0] += c + k * a3
	return out


def pile():
	base, tex = one_bone()
	placed, uvs = [], []
	for length, roll, heading, at in PILE:
		placed.append(drop(lay(base.tris, length, roll, heading, at), placed, heading))
		uvs.append(base.uv)
	m = quadkit.to_mesh([(np.zeros((0, 3, 3)), np.zeros((0, 3, 2)))]) if False else None
	from itemgen.mesh import Mesh
	m = Mesh(np.concatenate(placed), np.zeros(sum(len(p) for p in placed), int))
	m.uv = np.concatenate(uvs)
	return m, tex


def main():
	fm, ft = flint(); pm, pt = pile(); om, ot = b4.bone()
	for nm, m in (("flint", fm), ("bone pile", pm)):
		sharp, pos, bad, _, _ = quadkit.peaks(m, 40.0)
		quadkit.panelize(m, name=nm); lo, hi = m.bounds(); print(f"   size {np.round(hi - lo, 3)}, corners sticking out {len(bad)}")
	quadkit.panelize(om, quiet=True)
	import resource_items_round7 as st
	sm, stt = st.stone(); quadkit.panelize(sm, quiet=True)
	write_viewer(os.path.join(HERE, "preview", "variants", "resource_items2_viewer.html"), "Flint, bone, animal fat viewer",
				 [("Flint: even grey", fm, ft, 1.0, 0.5), ("Bone pile: four slim bones", pm, pt), ("Stone, for comparison", sm, stt), ("Previous single bone", om, ot)])
	print("wrote viewer")


if __name__ == "__main__":
	main()
