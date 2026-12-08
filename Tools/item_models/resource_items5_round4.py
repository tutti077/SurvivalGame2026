"""Rope, bone glue and leather, round 4 (Mark: "make all the rope pieces touch and hug and then we can easily hide the inside...
theres massive cracks and i can see right through it. Just fill in the cracks with rope-shaped modeling and rope-texture").
No face is guessed away any more: every cord is whole, packed so they hug, and a solid rope-coloured core runs through
the bundle just inside the cords' centre lines - under every crack and filling every loop's eye - so there is nothing
to see through. Only cord faces wholly inside that solid core are deleted. Then ("make the center part see through, so it almost looks
like a figure 8" / "should be rope through and through"): the core sits wholly under the wraps, never seen; the loops'
eyes are open and line up through the bundle. Round 3: the hank pulled tight (Mark: "tighten the rope bundle so theres like no space in
between all the rope strands that run the same direction? You should then dissolve the intersecting faces so just the
exterior is visible"). Cords running side by side now sit closer than their own thickness, so they press into each
other - through the middle, round the lobes, and the wraps bite into the bundle - and every face that lies wholly
inside a neighbouring cord is deleted, leaving only the outside. Round 2: the rope is now a round 3D hank (Mark: "the rope looks terrible. The bundle is FAR
too perfect, rope doesnt work like that. more like this, right bundle, not flat") - 11 mm cord, a thick round bundle
bound by a wide band of seven wraps, its loops puffing out at both ends, up and sideways, squashed where they meet the
ground. The loops lie in slices side by side, two or three nested in each; the slices fan apart in the lobes, so no
cord ever passes through another, and every slice has its own lobe length, size and lean. Glue and leather are round 1's.
Round 1: (Mark 2026-12-07: "can you make the rope model more like this? [a hank of twisted
cord: loops gathered in the middle by a few tight wraps, two loose lobes, one end trailing] Make the leather piece one big
piece just folded over on itself nicely. bone glue shouldnt be an elmers bottle anymore, can you make it look like an
irregular amber-brown resin lump").
  - Rope: a hank of 9 mm three-strand cord. Five loops, nested so they never pass through each other, gathered through
    the middle; five tight wraps bind them there, and the cord's end leaves the last wrap and trails off along the
    ground. The strands are painted twisting round the cord, one lay every ~4 cm. Every tube is a ring of eight flat faces.
  - Bone glue: an irregular amber-brown lump, glossy and a little see-through, darker deep in it, lighter at the thin bits.
  - Leather: one tanned sheet (36 x 24 cm), folded over on itself with a soft round fold, the top layer a little short of
    the bottom and lying slightly askew; a few soft creases near the fold, cut edges a shade lighter.
Run: python Tools/item_models/resource_items5_round4.py   Nothing is written to Assets."""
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
RR = 0.0055                       # cord radius (11 mm cord)
D = 1.75 * RR               # centre-to-centre spacing that just clears
DZ = D                   # spacing between the side-by-side slices of the hank
YW = 0.050                        # loops run straight under the wraps for |y| < YW
SPREAD = 0.050                    # how far past the wraps the loops take to puff out
FAN = 0.0                        # the slices fan apart this much (x their spacing) out in the lobes
RW = math.hypot(DZ, 2.5 * D) + 0.88 * D         # wraps' centre line round the bundle's axis
XA = RW + RR                      # the bundle's axis height: the wraps sit on the ground
SIDES = 6


def slices(rng):
	"""The hank seen end-on in the middle: slices side by side (z), each holding 2-3 nested loops (x), packed round."""
	out = []
	for k in range(-2, 3):
		z = k * DZ
		rows = 3 if abs(k) <= 1 else 2
		out.append(dict(z=z, rows=rows, Lr=rng.uniform(0.090, 0.104), Ll=rng.uniform(0.086, 0.100), scale=rng.uniform(0.92, 1.08),
						tilt_r=rng.uniform(-0.03, 0.03), tilt_l=rng.uniform(-0.03, 0.03), seed=int(rng.integers(1000))))   # lobes vary in length and size; the eyes still line up through the bundle
	return out


def hank_loop(sl, j):
	"""Loop j (0 innermost) of slice sl: straight through the wraps above and below the axis, then out into a lobe at
	each end - puffing up and out, squashed down where it meets the ground."""
	xj = (j + 0.5) * D
	wt = 0.017 * sl["scale"]; wb = 0.008                       # nested loops stay pressed together
	def side(e, up):
		L = (sl["Lr"] if e > 0 else sl["Ll"]) + j * D; tilt = sl["tilt_r"] if e > 0 else sl["tilt_l"]
		pts = []
		for y in np.linspace(0, YW, 6):
			pts.append((XA + up * xj, e * y, sl["z"]))
		for t in np.linspace(0, 1, 150)[1:]:
			v = 1 - (1 - t) ** 2
			y = YW + (L - YW) * v
			k = min(1.0, (y - YW) / SPREAD); h = k * k * (3 - 2 * k)
			mid = (wt - wb) / 2 * h; half = xj + (wt + wb) / 2 * h
			X = mid + up * half * math.sqrt(max(0.0, 1 - v ** 8)) + tilt * (y - YW) * h
			wob = 0.003 * (vn(np.array([y * 25 * e]), np.array([sl["seed"] * 0.1]), np.array([up * 0.5]), 9)[0] - 0.5) * h
			pts.append((XA + X, e * y, sl["z"] * (1 + FAN * h) + wob))
		return pts
	rt, rb, lb, lt = side(+1, +1), side(+1, -1), side(-1, -1), side(-1, +1)
	P = rt + rb[::-1][1:] + lb[1:] + lt[::-1][1:-1]
	return resample(P, 0.011, closed=True)


def hank_wraps():
	turns = 8; y0, y1 = -0.0415, 0.0415
	ts = np.linspace(-math.pi / 2, -math.pi / 2 + turns * 2 * math.pi, 1600)          # starts and ends underneath, out of sight
	ys = y0 + (y1 - y0) * (ts - ts[0]) / (ts[-1] - ts[0])
	W = np.stack([XA + RW * np.sin(ts), ys, RW * np.cos(ts)], 1)
	return resample(W, 0.014)


def rope():
	rng = np.random.default_rng(64)
	paths = []
	for sl in slices(rng):
		for j in range(sl["rows"]):
			paths.append((hank_loop(sl, j), True))
	paths.append((hank_wraps(), False))
	TW, TH = 640, 320
	parts, rows, owner = [], [], []
	for row, (P, closed) in enumerate(paths):
		g, Pc = tube(P, RR, closed, SIDES)
		ux = r1.steps(Pc); vy = [row * 14 + 1 + 2 * j for j in range(SIDES + 1)]
		assert ux[-1] < TW - 12, ux[-1]
		parts.append(quadkit.skin(g, list(ux), vy)); owner.append(row); rows.append((row, int(ux[-1]), closed, float(np.linalg.norm(np.diff(Pc, axis=0), axis=1).sum())))
		if not closed:
			owner += [row, row]
			parts.append(quadkit.cap(g[0, :SIDES], -(Pc[1] - Pc[0]), (TW - 7, row * 14 + 6), PPM, tuple(np.cross(Pc[1] - Pc[0], [1, 0, 0]) / np.linalg.norm(np.cross(Pc[1] - Pc[0], [1, 0, 0]))), (1, 0, 0)))
			parts.append(quadkit.cap(g[-1, :SIDES], Pc[-1] - Pc[-2], (TW - 7, row * 14 + 6), PPM, tuple(np.cross(Pc[-1] - Pc[-2], [1, 0, 0]) / np.linalg.norm(np.cross(Pc[-1] - Pc[-2], [1, 0, 0]))), (1, 0, 0)))
	cg, st, cen, rad, U = rope_core([p for p, c in paths if c])
	cy0 = 15 * 14 + 2
	cux = r1.steps(cg[:, 0] * 0 + np.stack([np.zeros(len(st)), st, np.zeros(len(st))], 1)); cvy = [cy0 + int(round(v)) for v in r1.steps(cg[len(st) // 2])]
	assert cvy[-1] < TH - 30, cvy[-1]
	core_parts = [quadkit.skin(cg, list(cux), cvy),
				  quadkit.grid_cap(cg[0, :16], (0, -1, 0), (int(cux[-1]) + 4, cy0), 3),
				  quadkit.grid_cap(cg[-1, :16], (0, 1, 0), (int(cux[-1]) + 20, cy0), 3)]
	m = quadkit.to_mesh(parts + core_parts, (TW, TH))
	quadkit.settle_peaks(m, 40.0)
	_, _, bad, _, _ = quadkit.peaks(m, 40.0)
	ncord = sum(len(p[0]) for p in parts)
	hid = inside_core(m.tris.reshape(-1, 3), st, cen, rad, U).reshape(-1, 3).all(1)
	hid[ncord:] = False
	pair = hid.reshape(-1, 2).all(1); keep = np.repeat(~pair, 2)
	print(f"rope: {len(m.tris)} triangles with the core, {int(keep.sum())} after deleting cord faces wholly inside it; corners sticking out {len(bad)}")
	m.tris, m.uv, m.mat = m.tris[keep], m.uv[keep], m.mat[keep]
	base, dark = np.array([196, 150, 104.0]), np.array([118, 84, 54.0])
	tex = np.zeros((TH, TW, 3)) + base * 0.85
	for row, Lp, closed, length in rows:
		turns = max(1, round(length / 0.05))
		u = (np.arange(Lp) + 0.5)[None, :]; v = (np.arange(2 * SIDES) + 0.5)[:, None]
		s = u / Lp * turns if closed else u / (0.05 * PPM)
		q = np.mod(3 * (v / (2 * SIDES) - s), 1.0)
		bright = np.sin(np.pi * q) ** 0.6
		slow = vn(np.arange(Lp)[None, :] * 0.05, np.full((1, Lp), row * 3.1), np.zeros((1, Lp)), 62 + row)
		col = dark + (base - dark) * bright[..., None]
		col *= (0.92 + 0.14 * slow)[..., None]
		col += (np.random.default_rng(row).random((2 * SIDES, Lp, 1)) - 0.5) * 10
		tex[row * 14 + 1:row * 14 + 1 + 2 * SIDES, :Lp] = col
	cyy, cxx = np.mgrid[0:TH - 15 * 14 - 2, 0:TW]
	q = np.mod(cyy / 2.5 - cxx / 3.2, 1.0)
	core = dark + (base - dark) * (0.45 + 0.4 * np.sin(np.pi * q) ** 0.6)[..., None]
	tex[15 * 14 + 2:, :] = core * 0.85                                     # the core: rope in shadow, strands along the hank
	tex[:, TW - 12:] = np.array([206, 168, 124.0])                                       # the cut ends: lighter frayed fibre
	return m, b1.img(tex), [p for p, _ in paths]


def rope_core(paths, K=16, nst=14, shrink=0.65):
	"""A solid core through the bundle, just inside the cords' centre lines: at each step along the hank its outline is
	the loops' outline pulled in by about half a cord, so it sits under every crack between cords and fills each loop's
	eye. Rope-coloured; any cord face lying wholly inside it can never be seen and is deleted."""
	F = np.vstack([resample(P, 0.002, closed=True) for P in paths])
	ys = F[:, 1]
	st = np.linspace(-0.037, 0.037, nst)                               # wholly under the wraps, never seen: every visible surface is cord, and the loops' eyes stay open
	ang = 2 * math.pi * np.arange(K) / K
	U = np.stack([np.cos(ang), np.sin(ang)], 1)                       # directions in the (x, z) cross-section
	cen, rad = [], []
	for y in st:
		sel = F[np.abs(ys - y) < 0.005][:, [0, 2]]
		c = sel.mean(0)
		h = ((sel - c) @ U.T).max(0) - shrink * RR                     # the loops' outline there, pulled in
		cen.append(c); rad.append(np.maximum(h, 0.003))
	cen, rad = np.array(cen), np.array(rad)
	for _ in range(2):                                                # soften it a little along and around
		rad = (np.roll(rad, 1, 1) + 2 * rad + np.roll(rad, -1, 1)) / 4
		rad[1:-1] = (rad[:-2] + 2 * rad[1:-1] + rad[2:]) / 4
	g = []
	for i, y in enumerate(st):
		ring = [(max(0.0015, cen[i][0] + rad[i][j] * U[j, 0]), y, cen[i][1] + rad[i][j] * U[j, 1]) for j in range(K)]
		g.append(ring + [ring[0]])
	return np.array(g), st, cen, rad, U


def inside_core(V, st, cen, rad, U, margin=0.0008):
	y = np.clip(V[:, 1], st[0], st[-1]); within = (V[:, 1] > st[0]) & (V[:, 1] < st[-1])
	i = np.clip(np.searchsorted(st, y) - 1, 0, len(st) - 2); t = (y - st[i]) / (st[i + 1] - st[i])
	c = cen[i] * (1 - t[:, None]) + cen[i + 1] * t[:, None]
	d = V[:, [0, 2]] - c; r = np.linalg.norm(d, axis=1)
	a = np.mod(np.arctan2(d[:, 1], d[:, 0]), 2 * math.pi) / (2 * math.pi) * len(U)
	j0 = np.floor(a).astype(int) % len(U); j1 = (j0 + 1) % len(U); f = a - np.floor(a)
	R0 = rad[i, j0] * (1 - t) + rad[i + 1, j0] * t; R1 = rad[i, j1] * (1 - t) + rad[i + 1, j1] * t
	Rc = R0 * (1 - f) + R1 * f                                        # (the polygon edge is a touch inside this: margin covers it)
	return within & (r < (Rc * math.cos(math.pi / len(U)) - margin))


def clearance(paths):
	worst = 9.0
	fine = [resample(P, 0.002, closed=(k < len(paths) - 1)) for k, P in enumerate(paths)]
	for a in range(len(fine)):
		for b in range(a, len(fine)):
			A, B = fine[a], fine[b]
			d = np.linalg.norm(A[:, None, :] - B[None, :, :], axis=2)
			if a == b:
				i, j = np.indices(d.shape); k = np.abs(i - j); k = np.minimum(k, len(A) - k)
				d[k < 12] = 9.0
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
	gm, gt = glue(); lm, lt = leather()
	items = [("Rope: round hank, wrapped middle", rm, rt), ("Bone glue: amber lump", gm, gt, 0.9, 0.5), ("Leather: one sheet, folded", lm, lt, 1.0, 0.12)]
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
