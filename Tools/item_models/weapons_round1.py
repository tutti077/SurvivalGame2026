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


def cord(k, P, r, row_y, seed, sides=6, cap=True):
	"""A cord along path P (the rope item's look), its own texture row."""
	T, N, B = frames(P)
	g = np.array([[P[i] + r * (math.cos(2 * math.pi * j / sides) * N[i] + math.sin(2 * math.pi * j / sides) * B[i]) for j in range(sides)] for i in range(len(P))])
	g = np.concatenate([g, g[:, :1]], 1)
	ux = list(k.cord_x + np.concatenate([[0], np.cumsum(np.maximum(1, np.round(np.linalg.norm(np.diff(P, axis=0), axis=1) * 256)))]).astype(int))
	vy = [row_y + 2 * j for j in range(sides + 1)]
	k.parts.append(quadkit.skin(g, ux, vy))
	if cap:
		k.parts += [quadkit.cap(g[0, :sides], tuple(-T[0]), (k.cord_x + 2.0, row_y + 20.0), 256.0, tuple(N[0]), tuple(B[0])),
					quadkit.cap(g[-1, :sides], tuple(T[-1]), (k.cord_x + 2.0, row_y + 20.0), 256.0, tuple(N[-1]), tuple(B[-1]))]
	Lp = ux[-1] - k.cord_x
	k.tex[row_y:row_y + 2 * sides, k.cord_x:k.cord_x + Lp] = __import__("resource_items5_round6").paint_cords(2 * sides, Lp, Lp, 1, 9.0, seed, tr.ROPE_BASE, tr.ROPE_DARK)   # the rope item's own cord painter
	k.tex[row_y + 16:row_y + 24, k.cord_x:k.cord_x + 8] = tr.ROPE_BASE * 0.85
	k.cord_x += Lp + 4


# ---------------------------------------------------------------- simple bow
def simple_bow():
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
	tip0, tip1 = np.array([0.03, 0.0, c(0.03)]), np.array([L - 0.03, 0.0, c(L - 0.03)])
	k.cord_x = 0
	cord(k, np.array([tip0 + (tip1 - tip0) * s for s in np.linspace(0, 1, 30)]) + np.array([0, 0, 0.012]), 0.0022, 210, 3)
	for xt in (0.03, L - 0.03):
		k.lashing(xt - 0.012, xt + 0.012, 0.0145 * 0.45 + 0.001, 2, centre=(0, 0, c(xt)))
	return k.finish()


# ---------------------------------------------------------------- bola
def bola():
	k = tr.Kit(); k.cord_x = 0
	sm, st = stone7.stone(); quadkit.panelize(sm, quiet=True)
	src = np.asarray(st).astype(float)
	k.tex[0:256, 256:512] = src                                 # the stone item's own painted rock, once, shared by the three stones
	V0 = sm.tris.reshape(-1, 3); lo, hi = V0.min(0), V0.max(0); cen = (lo + hi) / 2
	puv = np.stack([sm.uv[..., 0] * 256 + 256, (1 - sm.uv[..., 1]) * 256], -1)
	R0 = 0.056; stones = [((0.010, R0 * math.cos(a), R0 * math.sin(a)), s_, t_) for a, s_, t_ in ((-0.88, 0.20, 0.4), (0.0, 0.215, 2.3), (0.88, 0.19, 4.4))]   # a curved heap, each stone against the next, round the knot
	tips = []
	for (x0, y0, z0), s, turn in stones:
		R = np.array([[1, 0, 0], [0, math.cos(turn), -math.sin(turn)], [0, math.sin(turn), math.cos(turn)]])
		T = ((sm.tris - np.array([lo[0], cen[1], cen[2]])) * s) @ R.T + np.array([0.0, y0, z0])
		k.parts.append((T, puv.copy()))
		tips.append(np.array([0.010, y0, z0]))
	# the knot: the rope item's cord wound into a small lump, lying between them
	knot = np.array([0.0, 0.0, 0.0])
	# the knot: a round lump of the rope's cord - wound turns that swell in the middle and close over at the top
	xs = [0.0, 0.004, 0.009, 0.014, 0.019, 0.023, 0.026]; rs = [0.006, 0.0105, 0.0125, 0.0135, 0.0125, 0.0100, 0.0055]
	gk = np.array([k.ring((x, knot[1], knot[2]), 0, r * (1 + 0.06 * (j % 2)), 16, 0.2) for j, (x, r) in enumerate(zip(xs, rs))])
	gk = np.concatenate([gk, gk[:, :1]], 1)
	KX, KY = 150, 100
	k.parts += [quadkit.skin(gk, [KX + 5 * i for i in range(len(xs))], [KY + 4 * j for j in range(17)]),
				quadkit.grid_cap(gk[0, :16], (-1, 0, 0), (KX + 40, KY), 2), quadkit.grid_cap(gk[-1, :16], (1, 0, 0), (KX + 50, KY), 2)]
	k.tex[KY:KY + 64, KX:KX + 30] = np.transpose(__import__("resource_items5_round6").paint_cords(30, 64, 64, 6, 25.6, 4, tr.ROPE_BASE, tr.ROPE_DARK), (1, 0, 2))
	k.tex[KY:KY + 10, KX + 40:KX + 60] = tr.ROPE_BASE * 0.8
	# the cords: from the knot, drooping in curls across the ground to each stone, each in its own sector so none crosses
	rr = 0.0042
	for i, tp in enumerate(tips):
		a = np.array([0.0, knot[1], knot[2]]); b = np.array([0.0, tp[1], tp[2]])
		d = b - a; side = np.array([0.0, -d[2], d[1]]) / max(np.linalg.norm(d), 1e-6)
		pts = []
		for t in np.linspace(0, 1, 40):
			w = 0.008 * math.sin(t * math.pi * 2.0 + i) * math.sin(t * math.pi)       # short cords, a lazy curl, none at the ends
			p = a + d * t + side * w
			p[0] = rr + 0.012 * (1 - t) ** 3                                          # rises out of the knot, then lies on the ground
			pts.append(p)
		cord(k, rp.resample(np.array(pts), 0.008), rr, 210, 11 + i)
	return k.finish()


def main():
	items = [("Simple bow", *simple_bow()), ("Bola: a drooping pile", *bola())]
	for label, m, _ in items:
		_, _, bad, _, _ = quadkit.peaks(m, 40.0)
		quadkit.panelize(m, tex_size=(tr.TW, tr.TH) if m.uv is not None else None, name=label); lo, hi = m.bounds()
		print(f"   size {np.round(hi - lo, 3)}, corners sticking out {len(bad)}")
	write_viewer(os.path.join(HERE, "preview", "variants", "weapons_viewer.html"), "Simple bow and bola viewer", items)
	print("wrote viewer")


if __name__ == "__main__":
	main()
