"""Rope, bone glue and leather, round 6: the lobes get the same rounded ridges as the wraps - one per cord, running
along the loop, the painted cords lined up on them - and the glue is painted as one smooth amber, lighter toward the
top, with soft swirls through it (Mark: "the bone glue ... doesnt know how to blend the top to the bottom").
Then a little slimmer ("seems too thick"). Round 5: the rope rebuilt simple (Mark: "i just want the inner most ring to be able to see
through it ... the rope doesnt need to make sense and be all interconnected, i just want it to have the same look it has
now but WAY decreased lighting complexity and model complexity"). Each lobe is one thick band of cord round a single
hole - the only see-through, so it reads as a figure 8 - and the middle is one short drum with a low ridge for each
turn of the wraps; the cords and their twisted strands are painted on (at 512 px/m so each cord gets a few pixels).
Round 4 (Mark: "make all the rope pieces touch and hug and then we can easily hide the inside...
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
Run: python Tools/item_models/resource_items5_round6.py   Nothing is written to Assets."""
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


# ---------------------------------------------------------------- rope (round 5: simple solid hank, cords painted)
RPPM = 512.0                      # the rope's texture is painted at twice our usual density so each cord gets a few pixels
CORD = 0.011                      # cord thickness the paint follows
NC = 32                           # corners round each cross-section: a valley and a ridge for each of 16 cords
RIDGE = 0.0026


def superellipse(n, a, b, p=4.0):
	t = 2 * math.pi * np.arange(n) / n
	return np.stack([a * np.sign(np.cos(t)) * np.abs(np.cos(t)) ** (2 / p), b * np.sign(np.sin(t)) * np.abs(np.sin(t)) ** (2 / p)], 1)


def lobe(e, L, seed):
	"""One lobe: a single thick band of cord running out from under the wraps, round the end and back - one hole through
	the middle (the innermost loop's eye). The band runs round a stadium: straight sides, and a round end exactly as wide
	as the band itself, so the eye ends in a smooth half-circle and no face can fold at the tip."""
	def opening(y):
		k = min(1.0, max(0.0, (y - 0.040) / 0.045)); return k * k * (3 - 2 * k)
	band_of = lambda o: 0.0110 + 0.0085 * o
	eye = 0.0085
	half_of = lambda y: band_of(opening(y)) + eye * opening(y) + 0.0006 * math.sin(y * 90 + seed) * opening(y)
	hmax = band_of(1.0) + eye
	yc = L - hmax                                                    # centre of the round end
	pts = []
	for y in np.linspace(0.004, yc, 60): pts.append((half_of(y), y))
	for a in np.linspace(math.pi / 2, -math.pi / 2, 31)[1:-1]: pts.append((hmax * math.sin(a), yc + hmax * math.cos(a)))
	for y in np.linspace(yc, 0.004, 60): pts.append((-0.94 * half_of(y), y))
	h0 = band_of(0.0)
	for a in np.linspace(-math.pi / 2, -3 * math.pi / 2, 13)[1:-1]: pts.append((h0 * math.sin(a), 0.004 + h0 * math.cos(a)))   # (deep inside the drum)
	P2 = resample(np.array([(x, y, 0.0) for x, y in pts]), 0.011, closed=True)
	P = np.stack([P2[:, 0], e * P2[:, 1], P2[:, 2]], 1)
	sec = []
	for p in P2:
		o = 1.0 if p[1] > yc else opening(p[1])
		f = max(0.0, (p[1] - 0.040) / (L - 0.040))
		sec.append((band_of(o), 0.019 + 0.008 * o * (1 - 0.3 * f ** 3)))          # slimmer side to side
	sec = np.array(sec)
	S = len(P)
	T = np.roll(P, -1, 0) - np.roll(P, 1, 0); T /= np.linalg.norm(T, axis=1, keepdims=True)
	Z = np.array([0, 0, 1.0]); N = np.cross(T, Z); N /= np.linalg.norm(N, axis=1, keepdims=True)
	g = []
	for i in range(S):
		E = superellipse(NC, sec[i, 0], sec[i, 1], 2.6)
		dE = np.roll(E, -1, 0) - np.roll(E, 1, 0); out2 = np.stack([dE[:, 1], -dE[:, 0]], 1)
		out2 /= np.linalg.norm(out2, axis=1, keepdims=True); out2 *= np.sign((out2 * E).sum(1, keepdims=True) + 1e-12)
		E = E + out2 * (RIDGE * (np.arange(NC) % 2))[:, None] - out2 * RIDGE * 0.35         # odd corners: the top of a cord
		ring = [P[i] + N[i] * a + Z * b for a, b in E]
		g.append(ring + [ring[0]])
	g.append(g[0])
	return np.array(g), P


def wrap_core(n_wraps=8, pitch=0.0105, R=0.029):
	"""The wrapped middle: a short drum, one low round ridge for every turn of cord, closed at both ends."""
	half = n_wraps * pitch / 2
	ys, rs = [], []
	for k in range(2 * n_wraps + 1):
		y = -half + k * pitch / 2
		ys.append(y); rs.append(R + (0.0028 if k % 2 == 1 else 0.0))
	ys[0] += 0.002; ys[-1] -= 0.002; rs[0] -= 0.004; rs[-1] -= 0.004   # the first and last turn round over
	ang = 2 * math.pi * np.arange(16) / 16
	g = np.array([[(r * math.sin(a), y, r * math.cos(a)) for a in list(ang) + [ang[0]]] for y, r in zip(ys, rs)])
	return g, np.array(ys), np.array(rs)


def paint_cords(h, w, along_px, cords, lay_px, seed, base, dark, across=True):
	"""Cords side by side (across the rows), each rounded - bright on top, dark where it meets the next - with its three
	strands twisting along it."""
	v = (np.arange(h) + 0.5)[:, None] / h * cords
	u = (np.arange(w) + 0.5)[None, :]
	ci = np.floor(v); q = v - ci
	shape = np.sin(np.pi * q) ** 0.7
	strand = np.sin(np.pi * np.mod(3 * (q - u / lay_px) + 0.37 * ci, 1.0)) ** 0.6
	k = 0.18 + 0.32 * shape + 0.62 * strand * shape
	col = dark + (base - dark) * np.clip(k, 0, 1.15)[..., None]
	col += (np.random.default_rng(seed).random((h, w, 1)) - 0.5) * 8
	return col


def rope():
	base, dark = np.array([200, 154, 108.0]), np.array([104, 74, 48.0])
	TW, TH = 512, 512
	tex = np.zeros((TH, TW, 3)) + (base + dark) / 2
	parts, lobes_n = [], 0
	ypx = 0
	for e, L, sd in ((+1, 0.128, 3), (-1, 0.118, 4)):
		g, P = lobe(e, L, sd)
		Pc = np.vstack([P, P[:1]])
		ux = list(r1.steps(Pc) * 0 + np.concatenate([[0], np.cumsum(np.maximum(1, np.round(np.linalg.norm(np.diff(Pc, axis=0), axis=1) * RPPM)))]).astype(int))
		vy = [ypx + 4 * j for j in range(NC + 1)]                                    # 4 px per corner: 8 px per cord
		parts.append(quadkit.skin(g, ux, vy)); lobes_n += 1
		Wl, Hl = int(ux[-1]), int(vy[-1] - ypx)
		tex[ypx:ypx + Hl, :Wl] = np.roll(paint_cords(Hl, Wl, Wl, NC // 2, 0.05 * RPPM, sd, base, dark), 0, 0)
		ypx += Hl + 2
	gc, ys, rs = wrap_core()
	cux = list(np.concatenate([[0], np.cumsum(np.maximum(1, np.round(np.linalg.norm(np.diff(gc[:, 0], axis=0), axis=1) * RPPM)))]).astype(int))
	ring = gc[len(gc) // 2]
	cvy = list(ypx + np.concatenate([[0], np.cumsum(np.maximum(1, np.round(np.linalg.norm(np.diff(ring, axis=0), axis=1) * RPPM)))]).astype(int))
	Wc, Hc = int(cux[-1]), int(cvy[-1] - ypx)
	parts.append(quadkit.skin(gc, cux, cvy))
	parts.append(quadkit.grid_cap(gc[0, :16], (0, -1, 0), (Wc + 4, ypx), 4))
	parts.append(quadkit.grid_cap(gc[-1, :16], (0, 1, 0), (Wc + 24, ypx), 4))
	# wraps: cords run round the drum, side by side along it - so the cords lie across the texture's columns
	tex[ypx:ypx + Hc, :Wc] = np.transpose(paint_cords(Wc, Hc, Hc, 8, 0.05 * RPPM, 7, base, dark), (1, 0, 2))
	tex[ypx:ypx + 20, Wc + 4:Wc + 44] = dark * 1.1
	assert ypx + Hc < TH, (ypx, Hc)
	m = quadkit.to_mesh(parts, (TW, TH))
	quadkit.settle_peaks(m, 40.0)
	# the lobes' faces hidden inside the drum are dropped (the drum is closed, so nothing opens up)
	nl = sum(len(p[0]) for p in parts[:lobes_n])
	V = m.tris.reshape(-1, 3)
	rad = np.interp(V[:, 1], ys, rs) * math.cos(math.pi / 16) - 0.0008
	inside = ((np.hypot(V[:, 0], V[:, 2]) < rad) & (np.abs(V[:, 1]) < ys[-1] - 0.001)).reshape(-1, 3).all(1)
	inside[nl:] = False
	keep = np.repeat(~inside.reshape(-1, 2).all(1), 2)
	m.tris, m.uv, m.mat = m.tris[keep], m.uv[keep], m.mat[keep]
	lo = m.tris.reshape(-1, 3)[:, 0].min(); m.tris = m.tris - np.array([lo, 0, 0])
	return m, b1.img(tex), []


# ---------------------------------------------------------------- bone glue
def glue():
	n, R, seed, height = 16, 0.040, 71, 0.042
	levels = [(0.0, 0.62), (0.04, 0.95), (0.18, 1.0), (0.38, 0.93), (0.58, 0.78), (0.76, 0.55)]
	out = m4.outline_from([(0.046, 0.004), (0.030, 0.036), (-0.010, 0.040), (-0.044, 0.016), (-0.036, -0.026), (0.004, -0.038), (0.036, -0.026)], n)
	lumps = m4.lumpy(n, levels, seed, 0.16); lumps[:] = lumps[2]      # one wobble round it, the same at every height: the bands can never cross and fold
	shift = np.array([-0.005, 0.004])
	g = np.array([[(h * height, k * lumps[i, j % n] * out[j % n][0] + shift[0] * h * h, k * lumps[i, j % n] * out[j % n][1] + shift[1] * h * h)
				   for j in range(n + 1)] for i, (h, k) in enumerate(levels)])
	prof = np.array([[h * height, k * R, 0] for h, k in levels])
	ux = r1.steps(prof); vy = r1.steps(np.array([(0, y, z) for y, z in out + [out[0]]]))
	W, H = int(ux[-1]), int(vy[-1]); cell = 6; k = n // 4
	m = quadkit.to_mesh([quadkit.skin(g, list(ux), list(vy)),
						 quadkit.grid_cap(g[-1, :n], (1, 0, 0), (W + 4, 4), cell, dome=0.30 * height),
						 quadkit.grid_cap(g[0, :n], (-1, 0, 0), (W + 4, 8 + k * cell), cell)])
	T = m.tris.reshape(-1, 3); c = np.array([0.012, 0.0, 0.0]); d = T - c; d /= np.linalg.norm(d, axis=1, keepdims=True)
	amt = 0.011 * (vn(T[:, 0] * 18, T[:, 1] * 18, T[:, 2] * 18, seed) - 0.5)                  # broad lumps only: no face folds over
	d[T[:, 0] < 1e-6, 0] = 0
	m.tris = (T + d * amt[:, None]).reshape(-1, 3, 3)
	quadkit.settle_peaks(m, 35.0)
	lo = m.tris.reshape(-1, 3)[:, 0].min(); m.tris = m.tris - np.array([lo, 0, 0])
	Tt = m.tris; nn = np.cross(Tt[:, 1] - Tt[:, 0], Tt[:, 2] - Tt[:, 0]); cc = Tt.mean(1) - Tt.reshape(-1, 3).mean(0)
	print(f"   glue: faces pointing inward {int(((nn * cc).sum(1) < 0).sum())}")
	deep, amber, light = np.array([58, 28, 10.0]), np.array([124, 66, 22.0]), np.array([176, 112, 44.0])

	def field(P):
		up = np.clip(P[:, 0] / height, 0, 1)
		swirl = vn(P[:, 0] * 22 + 2 * vn(P[:, 0] * 9, P[:, 1] * 9, P[:, 2] * 9, seed + 1), P[:, 1] * 22, P[:, 2] * 22, seed + 2)
		t = np.clip(0.30 + 0.40 * up + 0.30 * (swirl - 0.5), 0, 1)[:, None]    # one smooth amber: darker low down, lighter on top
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
	items = [("Rope: simple hank, figure 8", rm, rt), ("Bone glue: amber lump", gm, gt, 0.9, 0.5), ("Leather: one sheet, folded", lm, lt, 1.0, 0.12)]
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
