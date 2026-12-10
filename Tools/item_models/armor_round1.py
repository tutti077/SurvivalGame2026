"""Leather wear, round 1 (Mark 2026-12-09): cowl, headdress, leather cap, leather chest, leather pants, bandana, hand
wraps - remade by our rules (four-sided panels only, nothing sticking out, the leather item's leather, the rope item's cord).
Every piece but the headdress is what lies on the ground when dropped (study: +x up, real size). The headdress is also worn:
it is built in the old headdress's own frame (z up, back toward +y, the same band size and the same offset) so the
feathers a player adds still stand in their places on it (itemgen/items_wearables.py, HEADDRESS_FEATHER_PLACES).
Leather is painted by position (quadkit.paint_by_position), so no seams show where faces meet.
Run: python Tools/item_models/armor_round1.py   Nothing is written to Assets."""
import math, os, sys
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import quadkit  # noqa: E402
import tools_round1 as tr  # noqa: E402
from make_viewer import write_viewer  # noqa: E402

vn = quadkit.vnoise
W, H, PPM = 512, 256, 256.0
LDARK, LBASE, LLIGHT = np.array([76, 44, 24.0]), np.array([110, 66, 37.0]), np.array([142, 94, 56.0])   # the leather item's


class B:
	"""Parts and the texture room they take (whole pixels at 256 px/m)."""
	def __init__(self, W=W, H=H): self.parts, self.x, self.y, self.h, self.W, self.H = [], 0, 0, 0, W, H
	def take(self, w, h):
		w, h = int(w) + 1, int(h) + 1
		if self.x + w > self.W: self.x, self.y, self.h = 0, self.y + self.h + 2, 0
		x, y = self.x, self.y; self.x += w + 2; self.h = max(self.h, h)
		assert y + h <= self.H, "out of texture room"
		return x, y

	def tube(self, g, closed_rows=False):
		"""Skin a grid g[i][j] (rows along, corners round, the last corner repeating the first); whole-pixel steps."""
		g = np.asarray(g, float)
		if closed_rows: g = np.concatenate([g, g[:1]], 0)
		du = np.linalg.norm(np.diff(g, axis=0), axis=2).mean(1); dv = np.linalg.norm(np.diff(g, axis=1), axis=2).max(0)
		ux = np.concatenate([[0], np.cumsum(np.maximum(1, np.round(du * PPM)))]).astype(int)
		vy = np.concatenate([[0], np.cumsum(np.maximum(1, np.round(dv * PPM)))]).astype(int)
		X, Y = self.take(ux[-1], vy[-1])
		self.parts.append(quadkit.skin(g, list(X + ux), list(Y + vy)))
		return g

	def flat_end(self, ring, outward, e1, e2):
		ring = np.asarray(ring, float); c = ring.mean(0)
		ext = max(np.abs((ring - c) @ np.asarray(e1)).max(), np.abs((ring - c) @ np.asarray(e2)).max()) * PPM
		X, Y = self.take(2 * ext + 2, 2 * ext + 2)
		self.parts.append(quadkit.cap(ring, outward, (X + ext + 1, Y + ext + 1), PPM, e1, e2))

	def gcap(self, ring, out, dome=0.0, up=(1, 0, 0)):
		ring = np.asarray(ring, float); k = len(ring) // 4
		side = np.linalg.norm(ring - ring.mean(0), axis=1).max() * 2 / k * PPM
		cell = max(1, int(round(side)))
		X, Y = self.take(cell * k, cell * k)
		self.parts.append(quadkit.grid_cap(ring, out, (X, Y), cell, dome=dome, up=up))


def sheet(b, F, us, vs, closed_u=False):
	"""A leather sheet with real thickness: F(u, v) -> (centre point, normal, half thickness). Each row (fixed u) is the
	sheet's section - along the top face and back along the underside - so its edges are rounded and every face has four
	sides. Open ends are closed flat."""
	rows = []
	for u in us:
		top, bot = [], []
		for v in vs:
			p, n, h = F(u, v); top.append(p + n * h); bot.append(p - n * h)
		ring = top + bot[::-1]
		rows.append(ring + [ring[0]])
	g = b.tube(rows, closed_rows=closed_u)
	if not closed_u:
		for end, sgn in ((0, -1), (-1, 1)):
			ring = g[end, :-1]; c = ring.mean(0)
			along = g[1 if end == 0 else -2, :-1].mean(0) - c; along = -along / np.linalg.norm(along)
			e1 = ring[len(vs) - 1] - ring[0]; e1 = e1 - (e1 @ along) * along; e1 /= np.linalg.norm(e1); e2 = np.cross(along, e1)
			b.flat_end(ring, along, e1, e2)
	return g


def lathe(b, prof, n=16, up=np.array([1.0, 0, 0]), e1=np.array([0, 1.0, 0]), centre=np.zeros(3), rad=None):
	"""Turn a profile [(radius, height)] round `up`: rows along the profile, n corners round. rad(a, i) scales radii."""
	e2 = np.cross(up, e1); g = []
	for i, (r, h) in enumerate(prof):
		ring = []
		for j in range(n):
			a = 2 * math.pi * j / n
			rr = r * (rad(a, i) if rad else 1.0)
			ring.append(centre + up * h + rr * (math.cos(a) * e1 + math.sin(a) * e2))
		g.append(ring + [ring[0]])
	return b.tube(g)


def leather(P, seed, dark=LDARK, base=LBASE, light=LLIGHT, k=1.0):
	"""The leather item's leather by position: soft mottling with a few lighter worn patches."""
	x, y, z = P[:, 0] * 22 * k, P[:, 1] * 22 * k, P[:, 2] * 22 * k
	n = vn(x, y, z, seed) * 0.6 + vn(x * 3.1, y * 3.1, z * 3.1, seed + 1) * 0.4
	col = dark + (base - dark) * np.clip(0.62 + 0.55 * (n - 0.5), 0, 1)[:, None]
	return col + (light - col) * (np.clip((n - 0.62) / 0.2, 0, 1) * 0.35)[:, None]


def stitch(P, d, along, width=0.0016, dash=0.009):
	"""1 where a run of stitches lies: d = distance from the seam line, along = position along it (m)."""
	return ((np.abs(d) < width) & (np.mod(along, dash) < dash * 0.55)).astype(float)


def finish(b, field, smooth=True):
	m = quadkit.to_mesh(b.parts, (b.W, b.H))
	quadkit.settle_peaks(m, 40.0)
	img = quadkit.paint_by_position(m, field, (b.W, b.H), fill=tuple(LBASE))
	t = Image.fromarray(np.clip(np.round(img), 0, 255).astype(np.uint8), "RGB")
	return m, t


# ---------------------------------------------------------------- leather cap (on the ground, opening down)
def leather_cap():
	b = B()
	Rc, Hc, T = 0.094, 0.105, 0.005
	outer = [(Rc * math.cos(a) ** 0.85, Hc * math.sin(a)) for a in np.linspace(0, math.pi / 2 * 0.86, 8)]
	inner = [(max(0.0, r - T), max(0.0, h - T)) for r, h in outer]
	prof = inner[::-1] + [(Rc - T * 0.5, -0.001), (Rc + 0.0015, 0.004)] + outer
	seams = lambda a, i: 1.0 + (0.035 * max(0.0, math.cos(2 * a)) ** 30 if i > 10 else 0.0)   # four raised seams over the crown
	g = lathe(b, prof, n=16, rad=seams)
	b.gcap(g[0, :-1], (-1, 0, 0), dome=-0.004); b.gcap(g[-1, :-1], (1, 0, 0), dome=0.008)
	# a cord tie at the back, hanging down the side to the ground
	def field(P):
		col = leather(P, 11)
		r = np.linalg.norm(P[:, 1:], axis=1) + 1e-9; a = np.arctan2(P[:, 2], P[:, 1])
		s = np.zeros(len(P))
		for k in range(4):
			s = np.maximum(s, stitch(P, r * np.sin(a - k * math.pi / 2), P[:, 0]))
		s *= (P[:, 0] > 0.02)
		rim = (P[:, 0] < 0.012) & (P[:, 0] > 0.006)
		s = np.maximum(s, (rim & (np.mod(a * 0.094 * 1, 0.009) < 0.005)).astype(float))
		return col * (1 - 0.45 * s[:, None]) + np.array([196, 170, 130.0]) * 0.0
	return finish(b, field)


# ---------------------------------------------------------------- cowl (a leather hood with a short cape, set down)
def cowl():
	"""A hood that keeps its shape - an opening for the face at the front (-y) - on a short cape that falls round the
	shoulders to the ground, open down the front."""
	b = B()
	def F(u, v):
		gap = math.radians(42 if v < 0.45 else 42 - 30 * min(1.0, (v - 0.45) / 0.2))   # half the opening: wide at the face, closing to the cape
		a = -math.pi + gap + (2 * math.pi - 2 * gap) * u                  # a = 0 at the back (+y)
		if v < 0.55:                                                     # the hood, crown to neck
			t = v / 0.55
			r = 0.018 + 0.078 * math.sin(min(1.0, t / 0.6) * math.pi / 2) - 0.012 * max(0.0, (t - 0.75) / 0.25)
			hgt = 0.27 - 0.15 * t ** 1.2
		else:                                                            # the cape, falling from the neck
			t = (v - 0.55) / 0.45
			r = 0.084 + 0.085 * t ** 1.1
			hgt = 0.12 * (1 - t) ** 1.1
		pull = 0.022 * max(0.0, math.cos(a)) ** 3 * max(0.0, 1 - v / 0.3)   # a soft point at the back of the crown
		p = np.array([hgt + 0.003, (r + pull) * math.cos(a), r * math.sin(a)])
		n = np.array([0.5 if v < 0.25 else 0.15, math.cos(a), math.sin(a)]); n /= np.linalg.norm(n)
		edge = min(u, 1 - u, v, 1 - v)
		return p, n, 0.0018 + 0.0010 * min(1.0, edge * 20)
	sheet(b, F, np.linspace(0, 1, 21), np.linspace(0, 1, 13))
	def field(P):
		col = leather(P, 21, dark=np.array([64, 40, 24.0]), base=np.array([96, 62, 36.0]), light=np.array([128, 88, 54.0]))
		hem = P[:, 0] < 0.015
		return col * np.where(hem, 0.85, 1.0)[:, None]
	return finish(b, field)


# ---------------------------------------------------------------- leather chest (a laced jerkin, folded flat)
def leather_chest():
	b = B()
	Lc, Wb, Ws = 0.50, 0.40, 0.42
	def F(u, v):
		# u from the hem (0) to the shoulders (1), v across
		w = Wb - 0.04 * math.sin(min(1.0, u / 0.7) * math.pi) + 0.05 * min(1.0, u / 0.7) ** 2 - 0.19 * max(0.0, (u - 0.68) / 0.32) ** 0.7   # waist in, chest out, cut in for the arms
		y = (v - 0.5) * w
		puff = 0.016 * math.sqrt(max(0.0, 1 - (2 * v - 1) ** 2)) * math.sqrt(max(0.0, math.sin(min(1.0, u * 1.05) * math.pi * 0.98 + 0.05)))
		x = 0.016 + 0.004 * math.sin(u * 7 + v * 5) * math.sin(v * math.pi)
		return np.array([x, y, (u - 0.5) * Lc]), np.array([1.0, 0, 0]), 0.0028 + puff
	sheet(b, F, np.linspace(0, 1, 13), np.linspace(0, 1, 15))
	# two shoulder straps over the top edge
	for sy in (-1, 1):
		def S(u, v, sy=sy):
			z = Lc / 2 - 0.05 + 0.07 * math.sin(u * math.pi * 0.85)
			y = sy * (0.095 + (v - 0.5) * 0.06)
			x = 0.021 + 0.016 * math.sin(u * math.pi) - 0.006 * u
			return np.array([x, y, z]), np.array([1.0, 0, 0]), 0.0024
		sheet(b, S, np.linspace(0, 1, 5), np.linspace(0, 1, 5))
	# the collar: a rolled band at the neck between the straps
	gc = lathe(b, [(0.016, -0.055), (0.02, -0.03), (0.021, 0.0), (0.02, 0.03), (0.016, 0.055)], n=8, up=np.array([0, 1.0, 0]), e1=np.array([1.0, 0, 0]),
			   centre=np.array([0.016, 0.0, Lc / 2 - 0.035]))
	b.gcap(gc[0, :-1], (0, -1, 0)); b.gcap(gc[-1, :-1], (0, 1, 0))
	def field(P):
		col = leather(P, 31)
		y, z = P[:, 1], P[:, 2]
		# lacing down the front: rope-coloured crosses, and the lace holes either side
		lace = (np.abs(np.abs(y) - np.abs(np.mod(z + 0.2, 0.05) - 0.025) * 0.8) < 0.0022) & (np.abs(y) < 0.02) & (z > -0.05)
		col = np.where(lace[:, None], tr.ROPE_BASE * (0.85 + 0.15 * np.sin(z * 400))[:, None], col)
		seam = stitch(P, np.abs(y) - 0.027, z) * (z > -0.06)
		seam = np.maximum(seam, stitch(P, z + 0.22, y))                           # a stitched hem
		return col * (1 - 0.45 * seam[:, None])
	return finish(b, field)


# ---------------------------------------------------------------- leather pants (folded in half, one leg on the other)
def leather_pants():
	"""Laid out flat: the hips and seat, and two legs running down from them a little apart; a drawcord at the waist."""
	b = B()
	zw, zc, zf = 0.20, 0.02, -0.40                                       # waist, crotch, cuffs
	def hip(u, v):
		w = 0.30 + 0.03 * math.sin(u * math.pi)
		puff = 0.012 * math.sqrt(max(0.0, 1 - (2 * v - 1) ** 2))
		return np.array([0.017 + 0.002 * math.sin(u * 7 + v * 5), (v - 0.5) * w, zc - 0.03 + (zw - zc + 0.03) * u]), np.array([1.0, 0, 0]), 0.0028 + puff
	sheet(b, hip, np.linspace(0, 1, 7), np.linspace(0, 1, 13))
	for sy in (-1, 1):
		def leg(u, v, sy=sy):
			w = 0.145 - 0.03 * u
			yc = sy * (0.072 + 0.035 * u)
			puff = 0.010 * math.sqrt(max(0.0, 1 - (2 * v - 1) ** 2))
			x = 0.012 + 0.003 * math.sin(u * 13 + v * 3 + sy) * math.sin(v * math.pi) + 0.004 * (1 - u) ** 4
			return np.array([x, yc + (v - 0.5) * w, zc + 0.01 + (zf - zc - 0.01) * u]), np.array([1.0, 0, 0]), 0.0026 + puff
		sheet(b, leg, np.linspace(0, 1, 11), np.linspace(0, 1, 9))
	# the waistband's drawcord: rope, across the top and out in two short tails
	g = []
	zc2 = zw - 0.012
	path = [np.array([0.037, y, zc2 + 0.003 * math.sin(y * 60)]) for y in np.linspace(-0.13, 0.03, 13)]
	path += [np.array([0.036 - 0.024 * t, 0.03 + 0.05 * t, zc2 + 0.06 * t * (1 + 0.3 * math.sin(t * 3))]) for t in np.linspace(0.1, 1, 7)]
	P = np.array(path); T = np.gradient(P, axis=0); T /= np.linalg.norm(T, axis=1, keepdims=True)
	for i, p in enumerate(P):
		nrm = np.array([1.0, 0, 0]) - T[i] * T[i][0]; nrm /= np.linalg.norm(nrm); bnm = np.cross(T[i], nrm)
		ring = [p + 0.0028 * (math.cos(2 * math.pi * j / 6) * nrm + math.sin(2 * math.pi * j / 6) * bnm) for j in range(6)]
		g.append(ring + [ring[0]])
	g = b.tube(g)
	for end, d in ((0, -T[0]), (-1, T[-1])):
		e1 = np.array([1.0, 0, 0]) - d * d[0]; e1 /= np.linalg.norm(e1)
		b.flat_end(g[end, :-1], tuple(d), tuple(e1), tuple(np.cross(d, e1)))
	def field(P):
		col = leather(P, 41)
		band = (P[:, 2] > zw - 0.03)
		col = col * np.where(band, 0.84, 1.0)[:, None]
		seam = stitch(P, P[:, 2] - (zw - 0.03), P[:, 1])
		seam = np.maximum(seam, stitch(P, np.abs(P[:, 1]) - (0.072 + 0.035 * np.clip((zc - P[:, 2]) / (zc - zf), 0, 1)), P[:, 2]) * (P[:, 2] < zc - 0.02))
		col = col * (1 - 0.45 * seam[:, None])
		cord = (P[:, 0] > 0.031) & ((np.abs(P[:, 2] - zc2) < 0.0065) | ((P[:, 2] > zc2 + 0.003) & (P[:, 1] > 0.025)))
		return np.where(cord[:, None], tr.ROPE_BASE * (0.8 + 0.2 * np.sin(P[:, 1] * 900 + P[:, 2] * 900))[:, None], col)
	return finish(b, field)


# ---------------------------------------------------------------- bandana (a band of leather tied in a ring, set down)
def bandana():
	b = B()
	Ra, Rb, Wd = 0.085, 0.078, 0.042
	def F(u, v):
		a = 2 * math.pi * u
		c = np.array([0.0, Ra * math.cos(a), Rb * math.sin(a)])
		out = np.array([0, math.cos(a), math.sin(a)])
		x = Wd * (0.55 + 0.45 * (v - 0.5) * 2) * 0.5 + 0.004 + 0.002 * math.sin(a * 3 + v * 4)
		w = Wd * (1.0 + 0.35 * max(0.0, math.cos(a)) ** 6)              # wider at the front, where the triangle folds
		return np.array([0.004 + v * w, c[1], c[2]]) + out * 0.004 * math.sin(v * math.pi) * (1 + max(0.0, math.cos(a)) ** 6), out, 0.0022
	sheet(b, F, np.linspace(0, 1, 25)[:-1], np.linspace(0, 1, 7), closed_u=True)
	# the knot at the back and its two tails lying out on the ground
	ys = [0.0, 0.006, 0.012, 0.018, 0.024]; rs = [0.010, 0.016, 0.018, 0.016, 0.010]
	g = lathe(b, [(r, y) for r, y in zip(rs, ys)], n=12, up=np.array([0, -1.0, 0]), e1=np.array([1.0, 0, 0]), centre=np.array([0.022, -Ra - 0.004, 0.0]))
	b.gcap(g[0, :-1], (0, 1, 0)); b.gcap(g[-1, :-1], (0, -1, 0))
	for sz in (-1, 1):
		def T(u, v, sz=sz):
			y = -Ra - 0.012 - 0.06 * u
			z = sz * (0.006 + 0.045 * u + 0.01 * math.sin(u * 5))
			w = 0.030 * (1 - 0.55 * u)
			x = 0.016 * (1 - u) ** 2 + 0.003 + (v - 0.5) * 0.002
			return np.array([x, y, z + (v - 0.5) * w]), np.array([1.0, 0, 0]), 0.0018
		sheet(b, T, np.linspace(0, 1, 7), np.linspace(0, 1, 5))
	def field(P):
		col = leather(P, 51, dark=np.array([96, 60, 34.0]), base=np.array([134, 92, 56.0]), light=np.array([168, 124, 80.0]))
		a = np.arctan2(P[:, 2], P[:, 1])
		pattern = (np.abs(P[:, 0] - 0.024) < 0.004) & (np.mod(a * 12, 2) < 1)       # a band of burned diamonds round it
		edge = (P[:, 0] < 0.008) | (np.abs(P[:, 0] - 0.044) < 0.003)
		col = np.where(pattern[:, None], col * 0.55, col)
		return col * np.where(edge, 0.8, 1.0)[:, None]
	return finish(b, field)


# ---------------------------------------------------------------- hand wraps (two rolls of leather strip)
def hand_wraps():
	b = B()
	Wd = 0.040
	for side, (oy, oz, turn) in enumerate(((0.0, -0.040, 0.3), (0.02, 0.045, -0.4))):
		ax = np.array([0, math.cos(turn), math.sin(turn)])               # the roll's axis, lying on the ground
		e1 = np.array([1.0, 0, 0]); e2 = np.cross(ax, e1)
		o = np.array([0.0, oy, oz])
		turns, r0, gap = 2.6, 0.014, 0.0032
		def F(u, v, ax=ax, e1=e1, e2=e2, o=o, side=side):
			s = u * (turns + 0.45)
			if s <= turns:
				a = 2 * math.pi * s; r = r0 + gap * s
				c = o + ax * (v - 0.5) * Wd + np.array([r0 + gap * turns + 0.002, 0, 0]) + r * (math.cos(a) * -e1 + math.sin(a) * e2)
				n = math.cos(a) * -e1 + math.sin(a) * e2
			else:                                                           # the loose end, peeling off and lying flat
				t = (s - turns) / 0.45
				rr = r0 + gap * turns
				c = o + ax * (v - 0.5) * Wd + np.array([0.003 + (rr + 0.002) * (1 - t) ** 2, 0, 0]) + e2 * (rr * 0.2 + 0.07 * t) * (1 if side else 1)
				n = np.array([1.0, 0, 0]) * (0.4 + 0.6 * t) + e2 * (1 - t) * 0.6; n /= np.linalg.norm(n)
			return c, n, 0.0012
		sheet(b, F, np.linspace(0, 1, 46), np.linspace(0, 1, 5))
	def field(P):
		col = leather(P, 61, dark=np.array([104, 70, 44.0]), base=np.array([146, 108, 70.0]), light=np.array([178, 140, 98.0]), k=1.6)
		return col
	return finish(b, field)


# ---------------------------------------------------------------- headdress (worn; the old band's frame and size)
def headdress():
	"""In the old headdress's frame (z up, the back toward +y): a leather band 0.06 m tall round a 0.11 m radius, a beaded
	stripe round it, rope cord bound at its top and bottom edges, and two beaded ties hanging at the back."""
	b = B(); Z = np.array([0, 0, 1.0]); Xa = np.array([1.0, 0, 0])
	sec = [(0.100, 0.0), (0.104, -0.002), (0.112, 0.0), (0.116, 0.004), (0.117, 0.03), (0.116, 0.056), (0.112, 0.06), (0.104, 0.062), (0.100, 0.06)]
	ring_g = []
	for j in range(24 + 1):                                           # rows round the band; each row the band's closed section
		a = 2 * math.pi * j / 24
		d = np.array([math.cos(a), math.sin(a), 0]); row = [d * r + Z * h for r, h in sec] + [d * sec[0][0] + Z * sec[0][1]]
		ring_g.append(row)
	b.tube(ring_g)
	for sx in (-1, 1):                                                  # the ties at the back, beads strung on them
		a = math.radians(90 + sx * 28); d = np.array([math.cos(a), math.sin(a), 0]); t = np.cross(Z, d)
		def S(u, v, d=d, t=t):
			p = d * (0.118 + 0.004 * u) + Z * (0.02 - 0.10 * u) + t * (v - 0.5) * 0.016
			return p, d, 0.0016
		sheet(b, S, np.linspace(0, 1, 7), np.linspace(0, 1, 3))
		for j in range(3):
			c = d * 0.124 + Z * (-0.035 - 0.022 * j)
			prof = [(0.0035, -0.0095), (0.0085, -0.006), (0.0105, 0.0), (0.0085, 0.006), (0.0035, 0.0095)]
			gb = lathe(b, [(r, h) for r, h in prof], n=8, up=Z, e1=Xa, centre=c)
			b.gcap(gb[0, :-1], (0, 0, -1)); b.gcap(gb[-1, :-1], (0, 0, 1))
	def field(P):
		col = leather(P, 71)
		r = np.linalg.norm(P[:, :2], axis=1); a = np.arctan2(P[:, 1], P[:, 0]); z = P[:, 2]
		outer = r > 0.108
		stripe = outer & (z > 0.022) & (z < 0.040)
		k = np.floor((a + math.pi) / (2 * math.pi) * 64).astype(int) % 4
		beads = np.array([[60, 140, 132], [170, 52, 40], [222, 210, 180], [60, 140, 132]], float)[k]
		col = np.where(stripe[:, None], beads * (0.85 + 0.15 * np.sin(a * 64 * math.pi)[:, None] ** 2), col)
		cordz = outer & ((z < 0.007) | (z > 0.053))
		col = np.where(cordz[:, None], tr.ROPE_BASE * (0.75 + 0.25 * np.abs(np.sin(a * 140 + z * 300)))[:, None], col)
		tie_bead = (r > 0.112) & (z < -0.02)
		bk = np.clip(np.floor((-z - 0.024) / 0.022).astype(int), 0, 2)
		bc = np.array([[60, 140, 132], [222, 210, 180], [170, 52, 40]], float)[bk]
		ring_r = np.linalg.norm(P[:, :2] - (P[:, :2] / np.maximum(r[:, None], 1e-9)) * 0.124, axis=1)
		return np.where((tie_bead & (ring_r < 0.0115) & (np.abs(np.mod(-z - 0.035 + 0.011, 0.022) - 0.011) < 0.0105))[:, None], bc, col)
	return finish(b, field)


def headdress_offset():
	"""The old headdress's offset (itemgen): its frame is the one the feather models were built in."""
	from itemgen import items_wearables as iw
	return np.array(iw._headdress_base()[1])


ITEMS = (("Cowl", cowl), ("Headdress", headdress), ("Leather cap", leather_cap), ("Leather chest", leather_chest),
		 ("Leather pants", leather_pants), ("Bandana", bandana), ("Hand wraps", hand_wraps))


def built():
	out = []
	for label, fn in ITEMS:
		m, t = fn()
		_, _, bad, _, _ = quadkit.peaks(m, 40.0)
		quadkit.panelize(m, tex_size=(W, H), name=label); lo, hi = m.bounds()
		print(f"   size {np.round(hi - lo, 3)}, corners sticking out {len(bad)}")
		quadkit.smooth(m, crease_deg=70)
		out.append((label, m, t))
	return out


if __name__ == "__main__":
	items = built()
	write_viewer(os.path.join(HERE, "preview", "variants", "armor_viewer.html"), "Leather wear viewer", items)
	print("wrote viewer")
