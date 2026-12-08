"""Rope, bone glue and leather, round 1 (Mark 2026-12-07: "can you make the rope model more like this? [a hank of twisted
cord: loops gathered in the middle by a few tight wraps, two loose lobes, one end trailing] Make the leather piece one big
piece just folded over on itself nicely. bone glue shouldnt be an elmers bottle anymore, can you make it look like an
irregular amber-brown resin lump").
  - Rope: a hank of 9 mm three-strand cord. Five loops, nested so they never pass through each other, gathered through
    the middle; five tight wraps bind them there, and the cord's end leaves the last wrap and trails off along the
    ground. The strands are painted twisting round the cord, one lay every ~4 cm. Every tube is a ring of eight flat faces.
  - Bone glue: an irregular amber-brown lump, glossy and a little see-through, darker deep in it, lighter at the thin bits.
  - Leather: one tanned sheet (36 x 24 cm), folded over on itself with a soft round fold, the top layer a little short of
    the bottom and lying slightly askew; a few soft creases near the fold, cut edges a shade lighter.
Run: python Tools/item_models/resource_items5_round1.py   Nothing is written to Assets."""
import math, os, sys
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import quadkit  # noqa: E402
import resource_items_round1 as r1  # noqa: E402
import resource_items2_round1 as b1  # noqa: E402
import resource_items3_round4 as m4  # noqa: E402
import resource_items3_round5 as m5  # noqa: E402
from make_viewer import write_viewer  # noqa: E402

vn = quadkit.vnoise
PPM = 256.0


def resample(P, step, closed=False):
	P = np.asarray(P, float)
	if closed: P = np.vstack([P, P[:1]])
	seg = np.linalg.norm(np.diff(P, axis=0), axis=1); cum = np.concatenate([[0], np.cumsum(seg)])
	n = max(2, int(round(cum[-1] / step)))
	d = np.linspace(0, cum[-1], n + 1)
	if closed: d = d[:-1]
	out = np.array([np.interp(d, cum, P[:, k]) for k in range(3)]).T
	return out


def tube(P, r, closed, sides=8):
	"""Rings of `sides` corners round the centre line P, carried along it without twisting (and, for a closed loop, the
	small leftover turn spread evenly round it so the loop closes cleanly)."""
	N = len(P)
	if closed:
		T = np.roll(P, -1, 0) - np.roll(P, 1, 0)
	else:
		T = np.gradient(P, axis=0)
	T /= np.linalg.norm(T, axis=1, keepdims=True)
	up = np.array([1.0, 0, 0])
	n = up - (up @ T[0]) * T[0]
	if np.linalg.norm(n) < 1e-6: n = np.array([0, 0, 1.0]) - T[0, 2] * T[0]
	n /= np.linalg.norm(n)
	ns = [n]
	for i in range(1, N):
		n = ns[-1] - (ns[-1] @ T[i]) * T[i]; n /= np.linalg.norm(n); ns.append(n)
	ns = np.array(ns)
	if closed:
		nN = ns[-1] - (ns[-1] @ T[0]) * T[0]; nN /= np.linalg.norm(nN)
		ang = math.atan2(np.cross(nN, ns[0]) @ T[0], nN @ ns[0])
		for i in range(N):
			a = ang * i / N; b = np.cross(T[i], ns[i])
			ns[i] = math.cos(a) * ns[i] + math.sin(a) * b
	bs = np.cross(T, ns)
	g = []
	for i in list(range(N)) + ([0] if closed else []):
		g.append([P[i] + r * (math.cos(-2 * math.pi * j / sides) * ns[i] + math.sin(-2 * math.pi * j / sides) * bs[i]) for j in range(sides + 1)])
	return np.array(g), (np.vstack([P, P[:1]]) if closed else P)


# ---------------------------------------------------------------- rope
RR = 0.0045                       # cord radius (9 mm cord)
D = 2 * RR + 0.0004               # centre-to-centre spacing that just clears
NL = 5                            # loops in the hank
YW = 0.036                        # loops run straight through the middle for |y| < YW
XB = 0.0150                       # height of the bottom row of loops where they pass through the wraps
ROW = 0.866 * D


def passes(i, s):
	"""Where loop i crosses the middle on side s (+1/-1): packed in two rows, inner loops nearest the middle."""
	if i % 2 == 0: z, x = D / 2 + (i // 2) * D, XB
	else: z, x = D / 2 + D / 2 + (i // 2) * D, XB + ROW
	return s * z, x


def lobe_side(i, s, e, L, w):
	"""One side (s) of loop i's lobe on end e (+1 right, -1 left): from the middle out to the lobe's tip. Every loop
	spreads by the same amount at the same distance from the middle (scaled by its own width), so they stay nested."""
	pz, px = passes(i, s)
	pts = [(px, e * y, pz) for y in np.linspace(0, YW, 8)]
	for t in np.linspace(0, 1, 200)[1:]:
		v = 1 - (1 - t) ** 2
		y = YW + (L - YW) * v
		k = min(1.0, (y - YW) / 0.14); h = k * k * (3 - 2 * k)                       # spread gently, the same for all loops
		wob = 0.003 * (vn(np.array([y * 18 * e]), np.array([s * 0.7]), np.array([0.3]), 7)[0] - 0.5) * h
		z = s * (abs(pz) + w * h + wob) * math.sqrt(max(0.0, 1 - v ** 4))
		k2 = min(1.0, max(0.0, (h - 0.40) / 0.5)); sm = k2 * k2 * (3 - 2 * k2)
		x = RR + (px - RR) * (1 - sm)
		pts.append((x, e * y, z))
	return pts


def loop(i, rng):
	Lr = 0.158 + i * 0.0105 + rng.uniform(-0.0004, 0.0004); Ll = 0.142 + i * 0.0105 + rng.uniform(-0.0004, 0.0004)
	wa, wb = 0.026 + i * 0.0118, 0.022 + i * 0.0118
	right_top = lobe_side(i, +1, +1, Lr, wa); right_bot = lobe_side(i, -1, +1, Lr, wb)
	left_bot = lobe_side(i, -1, -1, Ll, wb * 0.95); left_top = lobe_side(i, +1, -1, Ll, wa * 1.05)
	P = right_top + right_bot[::-1][1:] + left_bot[1:] + left_top[::-1][1:-1]
	return resample(P, 0.012, closed=True)


def wraps_and_tail():
	Az = D / 2 + 2 * D + RR + RR + 0.0016        # round the packed loops, with a hair of room
	xc = XB + ROW / 2
	Ax = ROW / 2 + RR + RR + 0.0016
	turns, y0, y1 = 5, -0.024, 0.024
	ts = np.linspace(-math.pi / 2 - 0.6, -math.pi / 2 + turns * 2 * math.pi, 1400)
	se = lambda c: np.sign(c) * np.abs(c) ** (1 / 3)        # squarer: clears the outer loops' corners
	ys = y0 + (y1 - y0) * (ts - ts[0]) / (ts[-1] - ts[0])
	W = np.stack([xc + Ax * se(np.sin(ts)), ys, Az * se(np.cos(ts))], 1)
	W[:, 0] = np.maximum(W[:, 0], RR)
	tail = []
	for z in np.linspace(0.0, 0.24, 120)[1:]:                     # out along the ground, under the gathered loops, then off to one side
		y = y1 + 0.002 + (-0.05 * max(0.0, (z - 0.10) / 0.14) ** 1.6) + 0.004 * math.sin(z / 0.03)
		tail.append((RR, y, z))
	return resample(np.vstack([W, tail]), 0.011)


def rope():
	rng = np.random.default_rng(61)
	loops = [loop(i, rng) for i in range(NL)]
	wt = wraps_and_tail()
	TW, TH = 512, 64
	parts, rows, row = [], [], 0
	for P, closed in [(L, True) for L in loops] + [(wt, False)]:
		g, Pc = tube(P, RR, closed)
		ux = r1.steps(Pc); vy = [row * 9 + 1 + j for j in range(9)]
		assert ux[-1] < TW - 12, ux[-1]
		parts.append(quadkit.skin(g, list(ux), vy)); rows.append((row, int(ux[-1]), closed, float(np.linalg.norm(np.diff(Pc, axis=0), axis=1).sum())))
		if not closed:
			parts.append(quadkit.grid_cap(g[0, :8], -(Pc[1] - Pc[0]), (TW - 10, row * 9 + 1), 2))
			parts.append(quadkit.grid_cap(g[-1, :8], Pc[-1] - Pc[-2], (TW - 5, row * 9 + 1), 2))
		row += 1
	m = quadkit.to_mesh(parts, (TW, TH))
	# texture: three strands twisting round the cord
	base, dark = np.array([158, 118, 88.0]), np.array([92, 64, 46.0])
	tex = np.zeros((TH, TW, 3)) + base * 0.8
	for row, Lp, closed, length in rows:
		turns = max(1, round(length / 0.04))
		u = (np.arange(Lp) + 0.5)[None, :]; v = (np.arange(8) + 0.5)[:, None]
		s = u / Lp * turns if closed else u / (0.04 * PPM)
		q = np.mod(3 * (v / 8 - s), 1.0)
		bright = np.sin(np.pi * q) ** 0.6
		slow = vn(np.arange(Lp)[None, :] * 0.05, np.full((1, Lp), row * 3.1), np.zeros((1, Lp)), 62 + row) if Lp else 0
		col = dark + (base - dark) * bright[..., None]
		col *= (0.92 + 0.14 * slow)[..., None]
		col += (np.random.default_rng(row).random((8, Lp, 1)) - 0.5) * 10        # fibre fuzz
		tex[row * 9 + 1:row * 9 + 9, :Lp] = col
		tex[row * 9 + 1:row * 9 + 5, TW - 10:TW - 1] = np.array([186, 152, 118.0])  # the cut ends: lighter frayed fibre
	quadkit.settle_peaks(m, 40.0)
	return m, b1.img(tex), loops + [wt]


def clearance(paths):
	"""Smallest distance between centre lines of different cords (and of far-apart parts of the same cord)."""
	worst = 9.0
	for a in range(len(paths)):
		for b in range(a, len(paths)):
			A, B = paths[a], paths[b]
			d = np.linalg.norm(A[:, None, :] - B[None, :, :], axis=2)
			if a == b:
				i, j = np.indices(d.shape); k = np.abs(i - j); k = np.minimum(k, len(A) - k)
				d[k < 4] = 9.0
			worst = min(worst, float(d.min()))
	return worst


# ---------------------------------------------------------------- bone glue
def glue():
	n, R, seed, height = 16, 0.040, 71, 0.042
	levels = [(0.0, 0.62), (0.04, 0.95), (0.18, 1.0), (0.38, 0.93), (0.58, 0.78), (0.76, 0.55)]
	out = m4.outline_from([(0.046, 0.004), (0.030, 0.036), (-0.010, 0.040), (-0.044, 0.016), (-0.036, -0.026), (0.004, -0.038), (0.036, -0.026)], n)
	lumps = m4.lumpy(n, levels, seed, 0.22); lumps[0] = 1.0
	shift = np.array([-0.010, 0.008])
	g = np.array([[(h * height, k * lumps[i, j % n] * out[j % n][0] + shift[0] * h * h, k * lumps[i, j % n] * out[j % n][1] + shift[1] * h * h)
				   for j in range(n + 1)] for i, (h, k) in enumerate(levels)])
	prof = np.array([[h * height, k * R, 0] for h, k in levels])
	ux = r1.steps(prof); vy = r1.steps(np.array([(0, y, z) for y, z in out + [out[0]]]))
	W, H = int(ux[-1]), int(vy[-1]); cell = 6; k = n // 4
	m = quadkit.to_mesh([quadkit.skin(g, list(ux), list(vy)),
						 quadkit.grid_cap(g[-1, :n], (1, 0, 0), (W + 4, 4), cell, dome=0.30 * height),
						 quadkit.grid_cap(g[0, :n], (-1, 0, 0), (W + 4, 8 + k * cell), cell)])
	T = m.tris.reshape(-1, 3); c = np.array([0.012, 0.0, 0.0]); d = T - c; d /= np.linalg.norm(d, axis=1, keepdims=True)
	amt = 0.016 * (vn(T[:, 0] * 22, T[:, 1] * 22, T[:, 2] * 22, seed) - 0.5) + 0.005 * (vn(T[:, 0] * 50, T[:, 1] * 50, T[:, 2] * 50, seed + 4) - 0.5)
	d[T[:, 0] < 1e-6, 0] = 0
	m.tris = (T + d * amt[:, None]).reshape(-1, 3, 3)
	quadkit.settle_peaks(m, 35.0)
	lo = m.tris.reshape(-1, 3)[:, 0].min(); m.tris = m.tris - np.array([lo, 0, 0])
	deep, amber, light = np.array([58, 28, 10.0]), np.array([124, 66, 22.0]), np.array([176, 112, 44.0])

	def field(P):
		r = np.linalg.norm((P - np.array([height * 0.4, 0, 0])) * np.array([1.6, 1, 1]), axis=1) / R
		swirl = vn(P[:, 0] * 40, P[:, 1] * 40 + 3 * vn(P[:, 0] * 15, P[:, 1] * 15, P[:, 2] * 15, seed + 1), P[:, 2] * 40, seed + 2)
		t = np.clip(0.25 + 0.55 * r + 0.35 * (swirl - 0.5), 0, 1)[:, None]     # darker deep in, lighter where it is thin
		col = deep * (1 - t) + amber * t
		col = col + (light - col) * np.clip((t - 0.78) / 0.2, 0, 1) * 0.8
		return col
	return m, b1.img(quadkit.paint_by_position(m, field, fill=tuple(amber)))


# ---------------------------------------------------------------- leather
def leather():
	t, Wd, seed = 0.0032, 0.120, 81
	Rf = 0.009
	pts = [(t / 2, y, 0.0) for y in np.linspace(-0.100, 0.085, 16)]                 # bottom layer
	for a in np.linspace(-math.pi / 2, math.pi / 2, 10)[1:-1]:                       # the soft round fold
		pts.append((t / 2 + Rf + Rf * math.sin(a), 0.085 + Rf * math.cos(a), 0.0))
	top_end = -0.078
	for y in np.linspace(0.085, top_end, 15):                                         # top layer, settling down onto the bottom
		k = (0.085 - y) / 0.06; drop = (2 * Rf - t - 0.0012) * (1 - math.exp(-k * k * 2.2))
		pts.append((t / 2 + 2 * Rf - drop, y, 0.0))
	P = np.array(pts)
	S = len(P)
	Tn = np.gradient(P, axis=0); Tn /= np.linalg.norm(Tn, axis=1, keepdims=True)
	N = np.stack([Tn[:, 1], -Tn[:, 0], np.zeros(S)], 1)                             # normal in the fold's plane (bottom layer: +x)
	N *= np.sign(N[0, 0])
	cum = np.concatenate([[0], np.cumsum(np.linalg.norm(np.diff(P, axis=0), axis=1))]); total = cum[-1]
	across = [-1.0, -0.71, -0.43, -0.14, 0.14, 0.43, 0.71, 1.0]
	g = []
	for i in range(S):
		f = cum[i] / total
		w = Wd * (1 + 0.035 * (vn(np.array([f * 6]), np.array([0.2]), np.array([0.4]), seed)[0] - 0.5))
		skew = 0.010 * max(0.0, (f - 0.55) / 0.45)                                   # top layer lies a little askew
		zc = skew
		ring = [(u * w, t / 2) for u in across] + [(u * w, -t / 2) for u in reversed(across)]     # square cut edges
		g.append([P[i] + N[i] * v + np.array([0, 0, zc + u]) for u, v in ring + [ring[0]]])
	g = np.array(g)
	ux = r1.steps(g[:, 3]); vy = r1.steps(g[S // 3])
	Wt, Ht = int(ux[-1]), int(vy[-1])
	n0 = N[0]; n1 = N[-1]
	m = quadkit.to_mesh([quadkit.skin(g, list(ux), list(vy)),
						 quadkit.cap(g[0, :16], -Tn[0], (Wt + 40, 10), PPM, (0, 0, 1), tuple(n0)),
						 quadkit.cap(g[-1, :16], Tn[-1], (Wt + 40, 30), PPM, (0, 0, 1), tuple(n1))])
	quadkit.settle_peaks(m, 40.0)
	lo = m.tris.reshape(-1, 3)[:, 0].min(); m.tris = m.tris - np.array([lo, 0, 0])
	base, dark, light = np.array([110, 66, 37.0]), np.array([76, 44, 24.0]), np.array([142, 94, 56.0])

	def field(P):
		b = 0.6 * vn(P[:, 0] * 14, P[:, 1] * 14, P[:, 2] * 14, seed + 1) + 0.4 * vn(P[:, 0] * 45, P[:, 1] * 45, P[:, 2] * 45, seed + 2)
		col = dark + (base - dark) * np.clip(0.3 + b, 0, 1)[:, None]
		col = col + (light - col) * np.clip((b - 0.62) / 0.2, 0, 1)[:, None] * 0.5
		fold = np.exp(-((P[:, 1] - 0.075) / 0.02) ** 2)                             # soft creases running along the fold
		cr = np.sin(P[:, 1] / 0.0045 + 2.0 * vn(P[:, 2] * 12, P[:, 1] * 12, P[:, 0] * 12, seed + 3)) > 0.86
		edge = np.clip((np.abs(P[:, 2] - np.clip((P[:, 1] + 0.1) / 0.2, 0, 1) * 0.0) - (Wd * 0.985)) / 0.002, 0, 1)
		col = col + (np.array([170, 120, 80.0]) - col) * edge[:, None] * 0.7             # cut edges a shade lighter
		return col
	return m, b1.img(quadkit.paint_by_position(m, field, fill=tuple(base)))


def main():
	rm, rt, paths = rope()
	print(f"rope: closest approach between cords {clearance(paths) * 1000:.1f} mm (cord {2 * RR * 1000:.1f} mm)")
	gm, gt = glue(); lm, lt = leather()
	items = [("Rope: hank of twisted cord", rm, rt), ("Bone glue: amber lump", gm, gt, 0.9, 0.5), ("Leather: one sheet, folded", lm, lt, 1.0, 0.12)]
	for it in items:
		label, m = it[0], it[1]
		_, _, bad, _, _ = quadkit.peaks(m, 40.0)
		quadkit.panelize(m, tex_size=it[2].size, name=label); lo, hi = m.bounds()
		print(f"   size {np.round(hi - lo, 3)}, corners sticking out {len(bad)}, biggest face {m5.face_sizes(m):.1f}x typical")
		quadkit.smooth(m, crease_deg=80)
	write_viewer(os.path.join(HERE, "preview", "variants", "resource_items5_viewer.html"), "Rope, bone glue, leather viewer", items)
	print("wrote viewer")


if __name__ == "__main__":
	main()
