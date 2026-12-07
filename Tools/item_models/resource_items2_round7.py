"""Bone pile round 2 (Mark 2026-12-06, then "Some of those bones are TINY ..." - it was the ribs: "It's the curved rib
pieces I don't like, too thin. Don't make the others thicker" - ribs now about 3.3 cm wide, the rest as first built; "Have some bones be skinnier and smaller, some shattered. These bones will be
dropped by so many different kinds of entities so they need to be generic and not all femurs really"). Flint is round 6's.
A generic heap of bones, seven pieces, so it reads as "bones" for any animal:
  - one slim long bone (the femur, knuckles at both ends)
  - two small, skinny long bones with little knobs
  - two curved ribs, thin and flat in section, tapering at both ends
  - two shattered pieces: half a long bone snapped across the shaft, and a short splinter snapped at both ends.
    A snapped end is cut on a slant with a small step in it (no splinter points: rule 5 holds) and shows the inside of
    the bone - a pale rim of hard bone round a darker spongy middle.
All one texture, the bone sword's bone (round 5). Every piece is let down onto the heap and settles (each end comes down
to the ground or onto the piece below), and no piece passes into another (every edge tested against every other piece).
Run: python Tools/item_models/resource_items2_round7.py   Nothing is written to Assets."""
import math, os, sys
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import quadkit  # noqa: E402
import resource_items2_round1 as b1  # noqa: E402
import resource_items2_round4 as b4  # noqa: E402
import resource_items2_round5 as b5  # noqa: E402
import resource_items2_round6 as b6  # noqa: E402
from itemgen.mesh import Mesh  # noqa: E402
from make_viewer import write_viewer  # noqa: E402

PPM = 256.0
MARROW = (22.0, 70.0)                                    # where the snapped-bone inside is painted
KNOB = (160.0, 24.0)                                     # the knuckle end painting (from the femur's texture)


def ring_bone(rings, sides, break_end=None, slant=0.0):
	"""rings: (x m, radius m, lobe 0..1, band column px, flatten). Knuckle shape as the femur's (lobe), cross-section
	squashed by `flatten`. break_end: 'start' / 'end' / 'both' - those ends are snapped (slanted, stepped, marrow cap)."""
	th = [math.pi / 2 + 2 * math.pi * (j + 0.5) / sides for j in range(sides + 1)]
	g = []
	for x, R, lobe, col, flat in rings:
		ring = []
		for t in th:
			s = abs(math.sin(t))
			rad = R * ((1 - lobe) + lobe * (0.42 + 0.98 * s ** 0.7))
			ring.append((x - 0.6 * lobe * R * s ** 1.5 * (1 if x < rings[len(rings) // 2][0] else -1), rad * 0.92 * math.cos(t) * flat, rad * math.sin(t)))
		g.append(ring)
	g = np.array(g)
	snapped = {"start": [0], "end": [len(rings) - 1], "both": [0, len(rings) - 1]}.get(break_end, [])
	for i in snapped:                                     # a snapped end: cut on a slant, with a step across the middle of it
		sgn = 1 if i == 0 else -1
		for j in range(sides + 1):
			y, z = g[i, j, 1], g[i, j, 2]
			g[i, j, 0] += sgn * (slant * z + (0.004 if y > 0 else -0.002))
	v_step = 48 // sides
	parts = [quadkit.skin(g, [r[3] for r in rings], [j * v_step for j in range(sides + 1)])]
	for i, out in ((0, (-1, 0, 0)), (len(rings) - 1, (1, 0, 0))):
		centre = MARROW if i in snapped else KNOB
		parts.append(quadkit.cap(g[i, :sides], out, centre, PPM, (0, 1, 0), (0, 0, 1)))
	return quadkit.to_mesh(parts)


def small_long_bone(length, R):
	n = 9
	xs = np.linspace(0, length, n)
	prof = [1.7, 2.05, 1.35, 1.0, 0.9, 1.0, 1.35, 2.05, 1.7]
	lobe = [1.0, 1.0, 0.35, 0, 0, 0, 0.35, 1.0, 1.0]
	cols = [int(round(c)) for c in np.linspace(0, 131, n)]
	return ring_bone([(x, R * p, l, c, 1.0) for x, p, l, c in zip(xs, prof, lobe, cols)], 8)


def rib(length, bend):
	n = 9
	rings = []
	for i in range(n):
		a = i / (n - 1)
		R = 0.0165 * (0.70 + 0.30 * math.sin(math.pi * a) ** 0.5)   # the ribs were too thin (Mark: "It's the curved rib pieces I don't like, too thin")
		rings.append((a * length, R, 0.0, int(round(40 + 50 * a)), 0.72))
	m = ring_bone(rings, 8)
	T = m.tris.reshape(-1, 3)
	a = T[:, 0] / length
	T[:, 1] += bend * (4 * a * (1 - a))                  # the rib's curve
	m.tris = T.reshape(-1, 3, 3)
	return m


def shattered_half(R):
	px = [0, 4, 10, 19, 29, 41, 56, 66]                  # the femur's first half, snapped across the shaft
	rr = [.030, .042, .046, .040, .030, .024, .022, .022]
	lb = [1.0, 1.0, 0.95, 0.65, 0.28, 0.06, 0, 0]
	k = R / 0.030
	return ring_bone([(p / PPM, r * k, l, p, 1.0) for p, r, l in zip(px, rr, lb)], 12, "end", slant=0.55)


def splinter(length, R):
	n = 5
	xs = np.linspace(0, length, n)
	return ring_bone([(x, R * (0.95 + 0.08 * math.sin(i * 1.7)), 0, int(round(45 + 40 * i / (n - 1))), 0.85) for i, x in enumerate(xs)], 8, "both", slant=0.7)


# each piece: (builder, length to scale to or None, slimness, roll, heading, where its middle lies)
def pieces(femur):
	return [
		(femur, 0.34, 0.55, 0, 12, (0.000, -0.060)),
		(shattered_half(0.017), None, 1.0, 40, -38, (-0.050, 0.075)),
		(small_long_bone(0.21, 0.0085), None, 1.0, 90, 64, (0.060, 0.050)),
		(rib(0.27, 0.048), None, 1.0, 90, 104, (-0.090, -0.005)),
		(small_long_bone(0.16, 0.0068), None, 1.0, 200, -70, (0.035, -0.010)),
		(rib(0.22, 0.038), None, 1.0, 270, 22, (0.050, 0.105)),
		(splinter(0.095, 0.0095), None, 1.0, 120, 150, (-0.010, 0.025)),
	]


def lay(m, length, slim, roll, heading, at):
	t = m.tris.reshape(-1, 3).copy()
	lo, hi = t[:, 0].min(), t[:, 0].max()
	k = (length / (hi - lo)) if length else 1.0
	t[:, 0] = (t[:, 0] - (lo + hi) / 2) * k
	t[:, 1:] *= slim
	c, s = math.cos(math.radians(roll)), math.sin(math.radians(roll))
	y, z = t[:, 1] * c - t[:, 2] * s, t[:, 1] * s + t[:, 2] * c
	h = math.radians(heading)
	out = np.stack([y, t[:, 0] * math.cos(h) - z * math.sin(h) + at[0], t[:, 0] * math.sin(h) + z * math.cos(h) + at[1]], -1)
	out[:, 0] -= out[:, 0].min()
	return out.reshape(-1, 3, 3)


def crossings(A, B):
	E = np.concatenate([A[:, [0, 1]], A[:, [1, 2]], A[:, [2, 0]]])
	P0, d = E[:, 0], E[:, 1] - E[:, 0]
	v0 = B[:, 0]; e1 = B[:, 1] - v0; e2 = B[:, 2] - v0
	hits = 0
	for i in range(len(P0)):
		h = np.cross(d[i], e2); a = (e1 * h).sum(1); ok = np.abs(a) > 1e-14
		f = np.where(ok, 1 / np.where(ok, a, 1), 0); s = P0[i] - v0; u = f * (s * h).sum(1)
		q = np.cross(s, e1); v = f * (q * d[i]).sum(1); t = f * (e2 * q).sum(1)
		hits += int((ok & (u >= 0) & (v >= 0) & (u + v <= 1) & (t > 0) & (t < 1)).sum())
	return hits


def pile():
	femur, tex = b4.bone()
	t = np.asarray(tex, float).copy()
	yy, xx = np.mgrid[0:40, 0:40]
	r = np.hypot(xx - 18, yy - 18)
	marrow = np.where(r < 9, 1.0, 0.0)[..., None]
	t[52:92, 4:44] = np.array([226, 214, 186.0]) * (1 - marrow) + np.array([150, 112, 78.0]) * marrow   # hard pale rim, spongy dark middle
	placed, uvs = [], []
	for m, length, slim, roll, heading, at in pieces(femur):
		quadkit.settle_peaks(m, 35.0)
		T = b5.drop(lay(m, length, slim, roll, heading, at), placed, heading)
		for _ in range(40):                                      # the height grid can miss a thin piece lying on a slant: lift until clear
			if not any(crossings(T, P) or crossings(P, T) for P in placed):
				break
			T = T + np.array([0.002, 0, 0])
		placed.append(T)
		uvs.append(m.uv)
	hits = sum(crossings(placed[i], placed[j]) for i in range(len(placed)) for j in range(len(placed)) if i != j)
	print("edges passing into another bone:", hits)
	m = Mesh(np.concatenate(placed), np.zeros(sum(len(p) for p in placed), int))
	m.uv = np.concatenate(uvs)
	return m, b1.img(t)


def main():
	pm, pt = pile(); fm, ft = b6.flint(); om, ot = b5.pile()
	sharp, pos, bad, _, _ = quadkit.peaks(pm, 40.0)
	quadkit.panelize(pm, name="bone pile"); lo, hi = pm.bounds(); print(f"   size {np.round(hi - lo, 3)}, corners sticking out {len(bad)}")
	for m in (fm, om): quadkit.panelize(m, quiet=True)
	write_viewer(os.path.join(HERE, "preview", "variants", "resource_items2_viewer.html"), "Flint, bone, animal fat viewer",
				 [("Bone pile: mixed, some shattered", pm, pt), ("Flint: knapped", fm, ft, 1.0, 0.3), ("Previous bone pile", om, ot)])
	print("wrote viewer")


if __name__ == "__main__":
	main()
