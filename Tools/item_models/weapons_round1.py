"""Simple bow and bola, round 1 (Mark 2026-12-09: "Make the bow match the leather texture, the wood texture and the rope
texture ... Can you make the bola rope/stone match our other uses? I also want the bola object to be less triangular and
just the drooping pile of them").
  - Simple bow (1.26 m): a stave of the club's Clover Hills wood, curving back to its tips and tapering toward them; a
    grip of the leather item's leather wound round the middle; a string of the rope item's cord, tied round each tip.
  - Bola: three stones of the stone item (its shape and its painted rock, a little smaller each and turned its own way)
    lying in a loose heap, their cords - the rope item's cord - drooping in curls between them to a rope knot.
All four-sided panels; nothing sticks out. Run: python Tools/item_models/weapons_round1.py   Nothing is written to Assets."""
import math, os, sys
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import quadkit  # noqa: E402
import resource_items_round1 as r1  # noqa: E402
import resource_items_round7 as stone7  # noqa: E402
import resource_items5_round1 as rp  # noqa: E402
import tools_round1 as tr  # noqa: E402
from make_viewer import write_viewer  # noqa: E402

vn = quadkit.vnoise
LEATHER = (np.array([76, 44, 24.0]), np.array([110, 66, 37.0]), np.array([142, 94, 56.0]))   # the leather item's dark, base, light


def frames(P):
	"""Tangents and a frame carried along the path without turning (no twist, whichever way the path runs)."""
	T = np.gradient(P, axis=0); T /= np.linalg.norm(T, axis=1, keepdims=True)
	a = np.eye(3)[np.argmin(np.abs(T.mean(0)))]
	n = a - (a @ T[0]) * T[0]; N = [n / np.linalg.norm(n)]
	for t in T[1:]:
		n = N[-1] - (N[-1] @ t) * t; N.append(n / np.linalg.norm(n))
	N = np.array(N); return T, N, np.cross(T, N)


def cord_texture(Lp, rows, seed, turns):
	"""The rope item's cord: three strands twisting along it."""
	u = (np.arange(Lp) + 0.5)[None, :]; v = (np.arange(rows) + 0.5)[:, None]
	q = np.mod(3 * (v / rows - u / max(Lp, 1) * turns), 1.0)
	b = np.sin(np.pi * q) ** 0.6
	col = tr.ROPE_DARK + (tr.ROPE_BASE - tr.ROPE_DARK) * b[..., None]
	return col + (np.random.default_rng(seed).random((rows, Lp, 1)) - 0.5) * 8


def leather_texture(h, w, seed):
	"""The leather item's leather: its dark, base and light, mottled; here a strip wound round, its edges a shade darker."""
	yy, xx = np.mgrid[0:h, 0:w]
	n = vn(xx * 0.09, yy * 0.09, np.full_like(xx, 0.3, dtype=float), seed) * 0.6 + vn(xx * 0.3, yy * 0.3, np.full_like(xx, 1.1, dtype=float), seed + 1) * 0.4
	dark, base, light = LEATHER
	col = dark + (base - dark) * np.clip(0.3 + n, 0, 1)[..., None]
	col = col + (light - col) * np.clip((n - 0.62) / 0.2, 0, 1)[..., None] * 0.5
	return col


def cord(k, P, r, row_y, seed, sides=6, cap=True, closed=False, width=512):
	"""A cord along path P (the rope item's look), its own texture row."""
	if closed: P = np.concatenate([P, P[:1]])
	if k.cord_x + int(np.linalg.norm(np.diff(P, axis=0), axis=1).sum() * 256) + len(P) + 12 > width:
		k.cord_x = 0; k.cord_row = getattr(k, 'cord_row', 0) + 26
	row_y += getattr(k, 'cord_row', 0)
	T, N, B = frames(P)
	if closed:
		T = np.roll(P, -1, 0) - np.roll(P, 1, 0); T[0] = T[-1] = P[1] - P[-2]; T /= np.linalg.norm(T, axis=1, keepdims=True)
		pn = np.linalg.svd(P - P.mean(0))[2][2]                         # the loop's plane: round it, the cord's frame never turns over
		N = np.cross(pn, T); N /= np.linalg.norm(N, axis=1, keepdims=True); B = np.cross(T, N)
	g = np.array([[P[i] + r * (math.cos(2 * math.pi * j / sides) * N[i] + math.sin(2 * math.pi * j / sides) * B[i]) for j in range(sides)] for i in range(len(P))])
	g = np.concatenate([g, g[:, :1]], 1)
	ux = list(k.cord_x + np.concatenate([[0], np.cumsum(np.maximum(1, np.round(np.linalg.norm(np.diff(P, axis=0), axis=1) * 256)))]).astype(int))
	vy = [row_y + 2 * j for j in range(sides + 1)]
	k.parts.append(quadkit.skin(g, ux, vy))
	if cap and not closed:
		k.parts += [quadkit.cap(g[0, :sides], tuple(-T[0]), (k.cord_x + 2.0, row_y + 20.0), 256.0, tuple(N[0]), tuple(B[0])),
					quadkit.cap(g[-1, :sides], tuple(T[-1]), (k.cord_x + 2.0, row_y + 20.0), 256.0, tuple(N[-1]), tuple(B[-1]))]
	k.cord_parts = getattr(k, 'cord_parts', set()) | {len(k.parts) - 1}
	Lp = ux[-1] - k.cord_x
	k.tex[row_y:row_y + 2 * sides, k.cord_x:k.cord_x + Lp] = __import__("resource_items5_round6").paint_cords(2 * sides, Lp, Lp, 1, 9.0, seed, tr.ROPE_BASE, tr.ROPE_DARK)   # the rope item's own cord painter
	k.tex[row_y + 16:row_y + 24, k.cord_x:k.cord_x + 8] = tr.ROPE_BASE * 0.85
	k.cord_x += Lp + 4


def finish_keeping_cords(k):
	"""Kit.finish settles anything that sticks out - and it would pull a cord's ends back out of the lashing or knot they
	are tied into. So the cords are put back exactly where they were drawn; their ends are hidden inside what they tie to."""
	before = quadkit.to_mesh(k.parts, (tr.TW, tr.TH)).tris.copy()
	m, t = k.finish()
	at = 0
	for i, part in enumerate(k.parts):
		n = len(quadkit.to_mesh([part], (tr.TW, tr.TH)).tris)
		if i in getattr(k, "cord_parts", set()): m.tris[at:at + n] = before[at:at + n]
		at += n
	return m, t


# ---------------------------------------------------------------- simple bow
def simple_bow(string=True):
	"""string=False: the held bow, whose string the game draws itself from tip to nock (PlayerAnimation.Bow)."""
	k = tr.Kit(); k.cord_x = 0
	L, draw = 1.24, 0.17                                       # tip to tip, how far the tips sit back from the grip
	xs = np.linspace(0, L, 41)
	c = lambda x: draw * ((2 * x / L - 1) ** 2)                # the stave's curve (tips back)
	P = np.array([[x, 0.0, c(x)] for x in xs])
	T, N, B = frames(P)
	g = []
	for i, x in enumerate(xs):
		t = abs(2 * x / L - 1)                                 # 0 at the grip, 1 at the tips
		a, b = 0.0145 * (1 - 0.55 * t ** 1.3), 0.011 * (1 - 0.45 * t ** 1.3)   # thick across, thinner front to back
		ring = [P[i] + a * math.cos(0.3 + 2 * math.pi * j / 12) * np.array([0, 1.0, 0]) + b * math.sin(0.3 + 2 * math.pi * j / 12) * B[i] for j in range(12)]
		g.append(ring + [ring[0]])
	g = np.array(g)
	ux = [0]
	for i in range(1, len(P)): ux.append(ux[-1] + max(1, int(round(np.linalg.norm(P[i] - P[i - 1]) * 256))))
	if ux[-1] >= k.bark.shape[1]:                              # the bark strip is ~496 px: the stave runs 1.3 m, so its rings sit at 256 px/m on a squeezed strip
		ux = [int(round(u * (k.bark.shape[1] - 2) / ux[-1])) for u in ux]
	k.parts.append(quadkit.skin(g, ux, [j * 5 for j in range(13)]))
	k.tex[0:60, :ux[-1] + 1] = k.bark[:, :ux[-1] + 1]
	for end, kk in ((0, -1), (-1, 1)):
		cx = k.cap_x; k.cap_x += 20
		k.parts.append(quadkit.cap(g[end, :12], tuple(T[end] * kk), (cx + 8.0, 70.0), 256.0, (0, 1, 0), tuple(B[end])))
		k.tex[62:78, cx:cx + 16] = k.endg[56:72, 56:72]
	# the grip: the leather item's leather wound round the middle
	gx0, gx1 = L / 2 - 0.065, L / 2 + 0.065
	xs_g = np.linspace(gx0, gx1, 11)
	gg = []
	for x in xs_g:
		i = int(round(x / L * 40)); a = 0.0145 + 0.0028; b = 0.011 + 0.0028
		bump = 0.0009 * (1 if int((x - gx0) / 0.013) % 2 else 0)
		ring = [np.array([x, 0, c(x)]) + (a + bump) * math.cos(2 * math.pi * j / 12) * np.array([0, 1.0, 0]) + (b + bump) * math.sin(2 * math.pi * j / 12) * B[i] for j in range(12)]
		gg.append(ring + [ring[0]])
	gg = np.array(gg)
	GX, GY = 0, 140
	gux = [GX + int(round((x - gx0) * 256)) for x in xs_g]
	for i in range(1, len(gux)): gux[i] = max(gux[i], gux[i - 1] + 1)
	k.parts += [quadkit.skin(gg, gux, [GY + 5 * j for j in range(13)]),
				quadkit.grid_cap(gg[0, :12], (-1, 0, 0), (GX + 40, GY), 3), quadkit.grid_cap(gg[-1, :12], (1, 0, 0), (GX + 52, GY), 3)]
	k.tex[GY:GY + 60, GX:GX + 64] = leather_texture(60, 64, 5)
	# the string: the rope item's cord, tied round each tip
	tip0, tip1 = np.array([0.02, 0.0, c(0.02)]), np.array([L - 0.02, 0.0, c(L - 0.02)])   # 2 cm in from each end, where the game hangs its drawn string
	k.cord_x = 0
	if string: cord(k, np.array([tip0 + (tip1 - tip0) * s for s in np.linspace(0, 1, 30)]), 0.0022, 210, 3, cap=False)   # tip to tip, its open ends hidden inside the lashings (a capped end is a point the settling would pull back)
	for xt in (0.02, L - 0.02):
		k.lashing(xt - 0.012, xt + 0.012, 0.0145 * 0.45 + 0.001, 2, centre=(0, 0, c(xt)))
	return finish_keeping_cords(k)


# ---------------------------------------------------------------- bola
def outer(T, c, d):
	"""How far from c, along each unit direction in d, the mesh T's outside lies (rays out from inside)."""
	A, E1, E2 = T[:, 0], T[:, 1] - T[:, 0], T[:, 2] - T[:, 0]; out = []
	for dd in d:
		h = np.cross(dd, E2); det = (E1 * h).sum(1); ok = np.abs(det) > 1e-14; f = np.where(ok, 1 / np.where(ok, det, 1), 0)
		sv = c - A; u = f * (sv * h).sum(1); q = np.cross(sv, E1); v = f * (q @ dd); t = f * (E2 * q).sum(1)
		hit = ok & (u >= 0) & (v >= 0) & (u + v <= 1) & (t > 0)
		out.append(t[hit].max() if hit.any() else 0.02)
	return np.array(out)


def band(T, c, e1, e2, off, n=36):
	"""A loop of cord round the stone T in the plane (e1, e2) through c, riding off its outside by `off`."""
	th = np.linspace(0, 2 * math.pi, n, endpoint=False)
	d = np.cos(th)[:, None] * e1 + np.sin(th)[:, None] * e2
	r = outer(T, c, d)
	r = np.maximum(r, (np.roll(r, 1) + np.roll(r, -1)) / 2)          # never dips into a hollow between two bumps
	off = off(th) if callable(off) else np.full(n, off)
	return c + d * (r + off)[:, None]


def bola():
	"""Mark 2026-12-09 (with a picture): three near-round stones grouped together, each caught in two crossed loops of the
	rope item's cord, their cords all running the same way - side by side - to a bound rope grip, the bola laid down."""
	k = tr.Kit(); k.cord_x = 0
	sm, st = stone7.stone(); quadkit.panelize(sm, quiet=True)
	k.tex[0:256, 256:512] = np.asarray(st).astype(float)               # the stone item's own painted rock, shared by the three
	V0 = sm.tris.reshape(-1, 3); cen = (V0.min(0) + V0.max(0)) / 2
	D = V0 - cen; rad = np.linalg.norm(D, axis=1); R = rad.mean()
	ball = (cen + D / rad[:, None] * (0.82 * R + 0.18 * rad)[:, None]).reshape(sm.tris.shape)   # the stone made nearly round, its bumps kept a little
	puv = np.stack([sm.uv[..., 0] * 256 + 256, (1 - sm.uv[..., 1]) * 256], -1)
	rr = 0.0026                                                         # the cords' radius
	X, U = np.array([1.0, 0, 0]), np.array([0, 1.0, 0])                 # up; the way every cord runs, to the grip
	# the grip: the three cords bound together in wound turns, lying on the ground along +y
	G0, G1, GR = 0.300, 0.370, 0.0095
	ys = np.linspace(G0, G1, 9); gr = [GR * (0.62 if j in (0, 8) else 0.92 if j in (1, 7) else 1.0) * (1 + 0.05 * (j % 2)) for j in range(9)]
	gk = np.array([k.ring((GR, y, 0), 1, r, 16, 0.2) for y, r in zip(ys, gr)])
	gk = np.concatenate([gk, gk[:, :1]], 1)
	KX, KY = 150, 100
	k.parts += [quadkit.skin(gk, [KX + int(round((y - G0) * 256)) + j for j, y in enumerate(ys)], [KY + 4 * j for j in range(17)]),
				quadkit.grid_cap(gk[0, :16], (0, -1, 0), (KX + 40, KY), 2), quadkit.grid_cap(gk[-1, :16], (0, 1, 0), (KX + 50, KY), 2)]
	k.tex[KY:KY + 64, KX:KX + 30] = np.transpose(__import__("resource_items5_round6").paint_cords(30, 64, 64, 8, 25.6, 4, tr.ROPE_BASE, tr.ROPE_DARK), (1, 0, 2))
	k.tex[KY:KY + 10, KX + 40:KX + 60] = tr.ROPE_BASE * 0.8
	# the stones: grouped side by side, a little staggered, each turned its own way
	for i, (y0, z0, s, turn) in enumerate(((0.012, -0.047, 0.19, 0.4), (-0.006, 0.0, 0.205, 2.3), (0.018, 0.046, 0.185, 4.4))):
		Rm = np.array([[1, 0, 0], [0, math.cos(turn), -math.sin(turn)], [0, math.sin(turn), math.cos(turn)]])
		T = ((ball - cen) * s) @ Rm.T
		T = T + np.array([-T.reshape(-1, 3)[:, 0].min() + 2.2 * rr, y0, z0])   # resting on the loop under it
		k.parts.append((T, puv.copy()))
		Vs = T.reshape(-1, 3); c = (Vs.min(0) + Vs.max(0)) / 2; W = np.cross(X, U)
		# two loops crossing on the side toward the grip (where the cord ties on) and on the far side
		g1 = band(T, c, U, X, rr * 1.05)                                                                   # lengthwise, over the top
		g2 = band(T, c, U, W, lambda th: rr * (1.05 + 2.1 * np.abs(np.cos(th)) ** 10))                    # round the sides, over the first where they cross
		cord(k, g1, rr, 170, 21 + i, closed=True, width=256); cord(k, g2, rr, 170, 31 + i, closed=True, width=256)
		# its cord: from the tie straight on toward the grip, easing in beside the other two, a slight sag and sway
		a0 = band(T, c, U, X, rr * 3.0, n=4)[0]
		b0 = np.array([GR, G0 + 0.012, (i - 1) * 2.05 * rr])
		pts = []
		for t in np.linspace(0, 1, 70):
			e = t * t * (3 - 2 * t)
			p = a0 + (b0 - a0) * np.array([t, t, e])
			p[2] += 0.004 * math.sin(t * math.pi * (1.3 + 0.3 * i) + i) * math.sin(t * math.pi)
			p[0] = max(rr, p[0] - 0.006 * math.sin(t * math.pi))
			pts.append(p)
		cord(k, rp.resample(np.array(pts), 0.008), rr, 170, 11 + i, width=256, cap=False)   # ends hidden in the loops and in the grip
	return finish_keeping_cords(k)


def main():
	items = [("Simple bow", *simple_bow()), ("Bola", *bola())]
	for label, m, _ in items:
		_, _, bad, _, _ = quadkit.peaks(m, 40.0)
		quadkit.panelize(m, tex_size=(tr.TW, tr.TH) if m.uv is not None else None, name=label); lo, hi = m.bounds()
		print(f"   size {np.round(hi - lo, 3)}, corners sticking out {len(bad)}")
	write_viewer(os.path.join(HERE, "preview", "variants", "weapons_viewer.html"), "Simple bow and bola viewer", items)
	print("wrote viewer")


if __name__ == "__main__":
	main()
