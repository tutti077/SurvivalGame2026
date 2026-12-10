"""Round 4 (Mark 2026-12-10: "cowl looks like trash, just has horrible style to it" - "bandana ... should be made of deer
hide (not leather)" - "scrap knuckles look like trash too, weird shape, clipping model, bad texture. Fix fix fix").
  - Cowl: a ranger's hood - close round the head, its back drawn out into a point that falls behind, the face edge
    turned back in a roll, running on into a short shoulder cape whose hem is cut in rounded scallops. One piece.
  - Bandana: round 1's shape in deer hide - the deer hide item's short tan coat, a few pale spots, the yellow-tan flesh
    side inside.
  - Scrap knuckles: each ONE solid piece cut from a scrap steel plate - four finger holes in a row (each with its knuckle
    bump on top), the palm slot below them and the grip bar under that, its edges rounded. Nothing overlaps anything.
    Flat rust with the knuckles worn to grey steel. A pair, lying apart.
Run: python Tools/item_models/armor_round4.py   Nothing is written to Assets."""
import math, os, sys
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import quadkit  # noqa: E402
import armor_round1 as a1  # noqa: E402
import armor_round3 as a3  # noqa: E402
from armor_round1 import B, sheet, finish  # noqa: E402
from armor_round3 import smoothstep, close_crown, leather  # noqa: E402

vn = quadkit.vnoise


# ---------------------------------------------------------------- cowl: a ranger's hood and scalloped shoulder cape
CROWN = np.array([0.27, 0.0, 0.0])


def cowl():
	b = B(1024, 512)
	NU, NV = 37, 19
	def F(u, v):
		g = 36 * smoothstep(0.16, 0.30, v) * (1 - smoothstep(0.44, 0.54, v))   # half the face opening; closed again under the chin
		a = math.radians(-180 + g + (360 - 2 * g) * u)                          # 0 at the back (+y)
		if v < 0.55:
			t = v / 0.55
			ph = math.radians(16 + 100 * t)
			r = 0.116 + 0.006 * math.cos(a) * math.sin(ph) * (1 - t)
			p = CROWN + np.array([r * math.cos(ph), r * math.sin(ph) * math.cos(a), r * math.sin(ph) * math.sin(a)])
			# the point: the back of the hood drawn out and down behind
			k = max(0.0, math.cos(a)) ** 10 * math.exp(-((t - 0.30) / 0.17) ** 2)
			p += np.array([0.020, 0.095, 0.0]) * k
			n = p - CROWN; n /= np.linalg.norm(n)
		else:                                                                   # the cape, sloping down over the shoulders
			t = (v - 0.55) / 0.45
			phn = math.radians(116); rh = 0.116; r0 = rh * math.sin(phn)                   # exactly where the hood ends
			r = (r0 + 0.088 * t ** 0.9) * (1.0 + 0.20 * abs(math.sin(a)) * smoothstep(0.1, 0.6, t))
			x = CROWN[0] + rh * math.cos(phn) - 0.14 * t
			x += 0.016 * max(0.0, math.sin(a * 5)) ** 2 * smoothstep(0.80, 1.0, t)     # the hem cut in rounded scallops
			fold = 0.006 * math.sin(a * 10 + 0.4) * smoothstep(0.35, 1.0, t)
			p = np.array([x, (r + fold) * math.cos(a), (r + fold) * math.sin(a)])
			n = np.array([0.55 * (1 - t) + 0.2, math.cos(a), math.sin(a)]); n /= np.linalg.norm(n)
		roll = 0.0022 * max(0.0, 1 - min(u, 1 - u) * 14) * (g > 1)              # the turned-back face edge
		return p, n, 0.0026 + roll
	g = sheet(b, F, np.linspace(0, 1, NU), np.linspace(0, 1, NV))
	close_crown(b, g, NU, NV, dome_out=0.004, dome_in=0.002)
	def field(P):
		col = leather(P, 23, tone=0.86)
		hem = np.clip((CROWN[0] - 0.19 - P[:, 0]) / 0.03, 0, 1)                 # the cape's hem and the point a touch darker
		return col * (1 - 0.18 * hem[:, None])
	m, t = finish(b, field)
	lo = m.tris.reshape(-1, 3)[:, 0].min(); m.tris = m.tris - np.array([lo, 0, 0])
	return m, t


# ---------------------------------------------------------------- bandana in deer hide
DEER_BASE, DEER_ROOT, DEER_TIP, FLESH = np.array([172, 112, 66.0]), np.array([104, 66, 40.0]), np.array([196, 160, 118.0]), np.array([206, 168, 108.0])
SPOTS = [(0.7, 0.024, 0.0065), (3.6, 0.020, 0.006)]


def deer(P, seed=53):
	"""The deer hide item's coat, by position: short tan hair lying along the band (dark roots, pale tips), a few pale spots."""
	a = np.arctan2(P[:, 2], P[:, 1]); s = a * 0.085                                # along the band, in metres
	strands = 0.7 * vn(s * 16, P[:, 0] * 150, P[:, 0] * 0 + 0.3, seed + 10) + 0.3 * vn(s * 40, P[:, 0] * 320, P[:, 0] * 0 + 1.7, seed + 15)
	col = DEER_ROOT + (DEER_BASE - DEER_ROOT) * np.clip((strands - 0.10) / 0.45, 0, 1)[:, None]
	col = col + (DEER_TIP - col) * np.clip((strands - 0.62) / 0.25, 0, 1)[:, None] * 0.6
	col *= (0.9 + 0.18 * vn(P[:, 0] * 11, P[:, 1] * 11, P[:, 2] * 11, seed + 12))[:, None]
	d = np.full(len(P), 9.0)
	for ang, x, r in SPOTS:
		da = np.angle(np.exp(1j * (a - ang))) * 0.085
		d = np.minimum(d, np.hypot(da, P[:, 0] - x) / r)
	d = d + 0.3 * (vn(P[:, 0] * 160, P[:, 1] * 160, P[:, 2] * 160, 57) - 0.5)
	w = np.clip((1.05 - d) / 0.45, 0, 1)[:, None] * 0.55
	return col * (1 - w) + np.array([236, 222, 196.0]) * w


def bandana():
	saved = a1.finish
	def field(P):
		r = np.linalg.norm(P[:, 1:] / np.array([0.085, 0.078]), axis=1)            # inside the ring: the flesh side
		mid = 1 + 0.004 * np.sin(np.pi * np.clip((P[:, 0] - 0.004) / 0.042, 0, 1)) / 0.082
		inside = (r < mid) & (P[:, 1] > -0.088)
		flesh = FLESH * (0.94 + 0.08 * vn(P[:, 0] * 120, P[:, 1] * 120, P[:, 2] * 120, 14))[:, None]
		return np.where(inside[:, None], flesh, deer(P))
	a1.finish = lambda b, f, smooth=True: saved(b, field)
	try:
		return a1.bandana()
	finally:
		a1.finish = saved


# ---------------------------------------------------------------- scrap knuckles: one solid plate each
CW, RH, SH, TH = 0.026, 0.0102, 0.034, 0.011          # finger cell (square), finger hole radius, slot block height, thickness


def knuckle_plan():
	"""The knuckle's outline in its own plane (s along it, t across, t = 0 where finger row meets slot block): a list of
	four-sided cells (each four 2D corners) covering the plate - rings of cells round each finger hole, and round the slot."""
	cells = []
	Kc = 16
	ang = [2 * math.pi * k / Kc for k in range(Kc)]
	cols = []
	for i in range(4):
		sc, tc = (i - 1.5) * CW, CW / 2
		outer = []
		for k, th in enumerate(ang):                          # a ray from the hole's middle to the cell's edge
			c, s_ = math.cos(th), math.sin(th); m = max(abs(c), abs(s_))
			ds, dt = c / m * CW / 2, s_ / m * CW / 2
			if k in (5, 6, 7): ds, dt = 0.0168 * c, 0.0168 * s_                  # each ring's round top: the knuckles scalloped
			if k in (2, 6 - 4 + 0) and False: pass
			if k == 2: ds, dt = CW / 2, 0.0072                                   # the dip between two rings (shared with the next)
			if k == 6: ds, dt = -CW / 2, 0.0072
			if k == 4: ds, dt = 0.0, 0.0168
			if k == 3: ds, dt = 0.0168 * math.cos(math.radians(55)), 0.0168 * math.sin(math.radians(55))
			if k == 5: ds, dt = -0.0168 * math.cos(math.radians(55)), 0.0168 * math.sin(math.radians(55))
			if k == 7: ds, dt = -CW / 2, 0.0035
			if k == 1: ds, dt = CW / 2, 0.0035
			outer.append((sc + ds, tc + dt))
		hole = [(sc + RH * math.cos(th), tc + RH * math.sin(th)) for th in ang]
		for k in range(Kc):
			k2 = (k + 1) % Kc
			for L in range(2):                                # two rows of cells from the hole out to the cell's edge
				f0, f1 = L / 2, (L + 1) / 2
				P = lambda q, f: (hole[q][0] + (outer[q][0] - hole[q][0]) * f, hole[q][1] + (outer[q][1] - hole[q][1]) * f)
				cells.append([P(k, f0), P(k2, f0), P(k2, f1), P(k, f1)])
		cols.append(outer)
	# the slot block below: its top edge is the finger cells' bottom edges; a stadium-shaped palm slot in it
	top = []
	for i in range(4):
		ob = cols[i]
		pts = [ob[k] for k in (10, 11, 12, 13, 14)]            # 225 .. 315 degrees: the cell's bottom edge, left to right
		top += pts if i == 0 else pts[1:]
	S0, S1 = -2 * CW, 2 * CW
	tb = -SH
	right = [(S1, tb * f) for f in (0.25, 0.5, 0.75)]
	bottom = [(S1 - (S1 - S0) * f, tb - 0.007 * math.sin(math.pi * f) ** 1.5) for f in np.linspace(0, 1, 17)]   # the palm rest bowed out
	left = [(S0, tb * f) for f in (0.75, 0.5, 0.25)]
	outer = top + right + bottom + left                       # clockwise from the top left
	def rounded(p, rad=0.009):                                 # round the slot block's two bottom corners
		s, t = p
		for cs, ct in ((S1 - rad, tb + rad), (S0 + rad, tb + rad)):
			if (s - cs) * (1 if cs > 0 else -1) > 0 and t < ct:
				d = math.hypot(s - cs, t - ct); return (cs + (s - cs) / d * rad, ct + (t - ct) / d * rad)
		return p
	outer = [rounded(p) for p in outer]
	sp_t, sp_r, sp_h = -0.0155, 0.0075, 0.030                  # the slot: its middle line, radius, half length of the straight
	inner = []
	for s, t in outer:
		q = (min(max(s, -sp_h), sp_h), sp_t); d = (s - q[0], t - q[1]); n = math.hypot(*d)
		inner.append((q[0] + d[0] / n * sp_r, q[1] + d[1] / n * sp_r))
	n = len(outer)
	for k in range(n):
		k2 = (k + 1) % n
		for L in range(2):
			f0, f1 = L / 2, (L + 1) / 2
			P = lambda q, f: (inner[q][0] + (outer[q][0] - inner[q][0]) * f, inner[q][1] + (outer[q][1] - inner[q][1]) * f)
			cells.append([P(k, f0), P(k2, f0), P(k2, f1), P(k, f1)])
	return cells


def knuckle(b, place):
	"""Extrude the plan: its top and bottom faces, and a rounded wall wherever an edge belongs to one cell only."""
	cells = knuckle_plan()
	key = lambda p: (round(p[0] / 1e-6), round(p[1] / 1e-6))
	count = {}
	for c in cells:
		for j in range(4):
			e = tuple(sorted((key(c[j]), key(c[(j + 1) % 4]))))
			count[e] = count.get(e, 0) + 1
	tris, uvs = [], []
	X, Y = b.take(140, 140)
	UVp = lambda s, t: (X + 70 + s * 256, Y + 70 - t * 256)
	h = TH / 2
	bev = [(1.0, -1.0), (1.0, 1.0)]                                           # the wall: straight up the plate's edge
	walls = []
	for c in cells:
		for sgn in (1, -1):                                    # top and bottom faces
			q = [place(np.array([sgn * h, s, t])) for s, t in c]
			quadkit._quad(q, [UVp(s, t) for s, t in c], np.asarray(place(np.array([sgn, 0, 0])) - place(np.zeros(3))), tris, uvs)
		cs = np.mean(c, 0)
		for j in range(4):
			p0, p1 = c[j], c[(j + 1) % 4]
			if count[tuple(sorted((key(p0), key(p1))))] == 1:
				d = np.array(p1) - np.array(p0); nrm = np.array([d[1], -d[0]]); nrm /= np.linalg.norm(nrm)
				if nrm @ (np.array(p0) - cs) < 0: nrm = -nrm
				walls.append((np.array(p0), np.array(p1), nrm))
	WX, WY = b.take(400, 40)
	u = 0
	for p0, p1, nrm in walls:
		L = max(1, int(round(np.linalg.norm(p1 - p0) * 256)))
		for (o0, z0), (o1, z1) in zip(bev[:-1], bev[1:]):
			inset0, inset1 = (1 - o0) * 0.006, (1 - o1) * 0.006
			# a rounded edge: the wall bows out at mid-height, tucked in toward the faces
			a0 = p0 - nrm * (0.0012 * (1 - o0) / 0.18 * 0 + 0.0)
			q = [place(np.array([z0 * h, *(p0 - nrm * 0.0)])), place(np.array([z0 * h, *(p1 - nrm * 0.0)])),
				 place(np.array([z1 * h, *(p1 - nrm * 0.0)])), place(np.array([z1 * h, *(p0 - nrm * 0.0)]))]
			out = place(np.array([0, *nrm])) - place(np.zeros(3))
			vy0, vy1 = WY + int(round((z0 + 1) * h * 256)) * 2, WY + int(round((z1 + 1) * h * 256)) * 2
			quadkit._quad(q, [(WX + u % 380, vy0), (WX + u % 380 + L, vy0), (WX + u % 380 + L, vy1), (WX + u % 380, vy1)], out, tris, uvs)
		u += L
	b.parts.append((np.array(tris), np.array(uvs, float)))


def scrap_knuckles():
	b = B(1024, 512)
	places = []
	for (oy, oz, rot) in ((0.0, -0.040, 0.18), (0.015, 0.048, 2.9)):
		c, s = math.cos(rot), math.sin(rot)
		def place(p, oy=oy, oz=oz, c=c, s=s):
			x, ss, tt = p
			return np.array([x + TH / 2, oy + ss * c - tt * s, oz + ss * s + tt * c])
		knuckle(b, place); places.append(place)
	def field(P):
		x, y, z = P[:, 0], P[:, 1], P[:, 2]
		n = 0.65 * vn(x * 30, y * 30, z * 30, 91) + 0.35 * vn(x * 90, y * 90, z * 90, 92)
		rust_d, rust, rust_l = np.array([92, 52, 32.0]), np.array([124, 70, 40.0]), np.array([150, 92, 52.0])
		col = rust_d + (rust - rust_d) * np.clip(0.2 + n * 1.1, 0, 1)[:, None]
		col = col + (rust_l - col) * np.clip((n - 0.6) / 0.15, 0, 1)[:, None] * 0.6
		# worn to grey steel on the knuckle bumps and the upper face's edges, where it hits
		worn = np.zeros(len(P))
		for place in places:
			o = place(np.zeros(3)); e_s = place(np.array([0, 1.0, 0])) - o; e_t = place(np.array([0, 0, 1.0])) - o
			s_, t_ = (P - o) @ e_s, (P - o) @ e_t
			near = (np.abs(s_) < 2 * CW + 0.004) & (t_ > -SH - 0.012) & (t_ < CW + 0.01)
			worn = np.maximum(worn, np.clip((t_ - (CW / 2 + 0.010)) / 0.004, 0, 1) * near)
		worn = np.clip(worn * (0.6 + 0.6 * vn(x * 60, y * 60, z * 60, 93)), 0, 1)
		steel = np.array([112, 108, 100.0]) * (0.92 + 0.12 * n)[:, None]
		return col + (steel - col) * worn[:, None]
	return finish(b, field)


ITEMS = (("Cowl: ranger hood", cowl), ("Headdress", __import__("armor_round2").headdress), ("Leather cap: one piece", a3.leather_cap),
		 ("Leather chest: folded", __import__("armor_round2").leather_chest), ("Leather pants: one piece", a3.leather_pants),
		 ("Bandana: deer hide", bandana), ("Scrap knuckles (pair)", scrap_knuckles))


def built(only=None):
	out = []
	for label, fn in ITEMS:
		if only and label not in only: continue
		m, t = fn()
		_, _, bad, _, _ = quadkit.peaks(m, 40.0)
		quadkit.panelize(m, tex_size=t.size, name=label); lo, hi = m.bounds()
		print(f"   size {np.round(hi - lo, 3)}, corners sticking out {len(bad)}")
		quadkit.smooth(m, crease_deg=70 if "knuckles" not in label else 55)
		out.append((label, m, t))
	return out
