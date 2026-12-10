"""Leather wear and scrap knuckles, round 2 (Mark 2026-12-10, on round 1):
  - Cowl: a hooded wrap like his photo - a hood round the head, the leather wound round the neck and over the shoulders,
    and a long end hanging down the front. Shaped as worn, so it can become the player's clothing: the hood fits over a head.
  - Headdress: the beads strung on proper thongs, knotted under the last bead.
  - Leather cap: a leather helmet like his picture - a round skull, a brow band with a nose guard and leather rims round
    the eyes, cheek flaps hanging down at the sides. No metal anywhere.
  - Leather pants: folded clothes - a neat folded stack with the two legs folded over the top, so it reads as pants.
  - Leather chest: folded up into a flattish bundle, the laced front on top.
  - Bandana: the round 1 shape, its texture cleaned up.
  - Scrap knuckles (replacing the hand wraps): a pair of knuckle-dusters cut from scrap steel - four finger rings welded
    in a row, a grip bar with leather wound round it. Flat rust, not flaky.
All leather is now one shared, better leather: the leather item's tones, a fine grain, soft worn patches, darker creases
and cut edges, and cream thread for the stitching.
Run: python Tools/item_models/armor_round2.py   Nothing is written to Assets."""
import math, os, sys
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import quadkit  # noqa: E402
import tools_round1 as tr  # noqa: E402
import armor_round1 as a1  # noqa: E402
from armor_round1 import B, sheet, lathe, finish  # noqa: E402

vn = quadkit.vnoise
THREAD = np.array([168, 142, 104.0])


def leather(P, seed, tone=1.0):
	"""The shared leather: the leather item's dark / base / light, in broad soft patches; a fine pebbled grain; scuffs a
	shade lighter where it has rubbed; never blotchy."""
	d, b, l = a1.LDARK * tone, a1.LBASE * tone, a1.LLIGHT * tone
	x, y, z = P[:, 0], P[:, 1], P[:, 2]
	broad = vn(x * 7, y * 7, z * 7, seed)                                   # hand-sized patches
	mid = vn(x * 26, y * 26, z * 26, seed + 1)
	grain = vn(x * 140, y * 140, z * 140, seed + 2)                          # one pixel or two: the pebble of the hide
	t = 0.55 + 0.30 * (broad - 0.5) + 0.16 * (mid - 0.5) + 0.10 * (grain - 0.5)
	col = d + (b - d) * np.clip(t / 0.62, 0, 1)[:, None]
	col = col + (l - col) * np.clip((t - 0.62) / 0.25, 0, 1)[:, None] * 0.8
	scuff = vn(x * 60 + y * 9, y * 60 - z * 7, z * 60, seed + 3)
	scuff = np.clip(1 - np.abs(scuff - 0.5) * 22, 0, 1) * (broad > 0.55)
	return col + (l * 1.08 - col) * scuff[:, None] * 0.35


def thread(col, s):
	"""Stitches: cream thread where s = 1, each with a dark hole shadow where s = -1."""
	col = np.where((s > 0.5)[:, None], THREAD, col)
	return np.where((s < -0.5)[:, None], col * 0.55, col)


def stitches(d, along, dash=0.008, w=0.0016):
	"""Along a seam line (d = distance from it): +1 on the thread, -1 in the holes at each end of a stitch."""
	ph = np.mod(along, dash) / dash
	on = (np.abs(d) < w)
	return np.where(on & (ph < 0.55), 1.0, np.where(on & ((ph >= 0.55) & (ph < 0.70)), -1.0, 0.0))


def dark_edges(col, e, k=0.55):
	"""Darken toward edges and creases: e = 1 at the edge, 0 away from it."""
	return col * (1 - (1 - k) * np.clip(e, 0, 1))[:, None]


def strap(b, path, across, w, thick=0.0026, n=None):
	"""A leather strap lying along a path (u in 0..1 -> point), across(u) the unit sideways direction, w its width."""
	def F(u, v):
		p = path(u); a = across(u)
		dp = path(min(1.0, u + 1e-3)) - path(max(0.0, u - 1e-3)); dp /= np.linalg.norm(dp)
		nrm = np.cross(dp, a); nrm /= np.linalg.norm(nrm)
		return p + a * (v - 0.5) * w, nrm, thick
	return sheet(b, F, np.linspace(0, 1, n or 12), np.linspace(0, 1, 5))


# ---------------------------------------------------------------- cowl (worn shape: hood, neck wrap, hanging end)
CROWN = np.array([0.20, 0.0, 0.0])                                         # the head's middle (study +x up, face toward -y)


def cowl():
	b = B(1024, 512)
	# the hood: round the head with room to spare (inside radius > 0.105 m); closed over the crown and forehead, open for
	# the face lower down, its front edge rolled. The two front edges meet over the forehead, so no point sticks out on top.
	NU, NV = 25, 11
	def hood(u, v):
		g = 38 * min(1.0, max(0.0, (v - 0.28) / 0.25)) ** 0.8               # half the face opening, in degrees
		a = math.radians(-180 + g + (360 - 2 * g) * u)                       # 0 at the back (+y)
		ph = math.radians(16 + 94 * v)                                       # from near the top of the head down to the neck
		r = 0.128 + 0.012 * math.cos(a) * math.sin(ph)                       # roomier at the back
		peak = 0.026 * max(0.0, math.cos(a)) ** 2 * max(0.0, 1 - v * 2.2)
		p = CROWN + np.array([r * math.cos(ph), (r + peak) * math.sin(ph) * math.cos(a), r * math.sin(ph) * math.sin(a)])
		p[0] -= 0.035 * max(0.0, v - 0.6) / 0.4                             # gathering in toward the neck
		n = p - CROWN; n /= np.linalg.norm(n)
		roll = 0.0016 * max(0.0, 1 - min(u, 1 - u) * 12) * (g > 1)
		return p, n, 0.0026 + roll
	gh = sheet(b, hood, np.linspace(0, 1, NU), np.linspace(0, 1, NV))
	top = gh[:NU - 1, 0]; inner = gh[:NU - 1, 2 * NV - 1]                    # the sheet's crown edge, outside and inside
	b.gcap(top, (1, 0, 0), dome=0.010); b.gcap(inner[::-1], (-1, 0, 0), dome=0.004)
	# the wrap: a thick roll of the leather wound round the neck and onto the shoulders (two turns, a little askew)
	for k, (h, R0, tilt, sw) in enumerate(((0.082, 0.116, 0.10, 0.095), (0.040, 0.146, -0.07, 0.090))):
		def wrap(u, v, h=h, R0=R0, tilt=tilt, sw=sw, k=k):
			a = 2 * math.pi * u
			c = np.array([h + tilt * 0.4 * math.sin(a) + 0.006 * math.sin(3 * a + k), R0 * math.cos(a) * 1.05, R0 * math.sin(a)])
			out = np.array([0.0, math.cos(a), math.sin(a)])
			p = c + np.array([1.0, 0, 0]) * (v - 0.5) * sw + out * (0.010 * math.sin(v * math.pi) + 0.004 * math.sin(v * math.pi * 3 + a * 2))   # soft, folded
			n = out + np.array([1.0, 0, 0]) * (v - 0.5) * 1.2; n /= np.linalg.norm(n)
			return p, n, 0.0045
		sheet(b, wrap, np.linspace(0, 1, 33)[:-1], np.linspace(0, 1, 7), closed_u=True)
	# the hanging end: from the wrap at the front left, falling down the chest to the waist, swaying a little
	def end(u, v):
		y = -0.120 - 0.035 * u - 0.006 * math.sin(u * 7)
		z = -0.085 - 0.025 * u + 0.012 * math.sin(u * 5)
		x = 0.045 - 0.52 * u
		w = 0.17 - 0.03 * u
		across = np.array([0.08 * math.sin(u * 4), 0.35, 0.93]); across /= np.linalg.norm(across)
		p = np.array([x, y, z]) + across * (v - 0.5) * w + np.array([0, -1.0, 0]) * 0.008 * math.sin(v * math.pi * 2 + u * 6)
		n = np.cross(np.array([-1.0, 0, 0]), across); n /= np.linalg.norm(n)
		return p, n, 0.0028
	sheet(b, end, np.linspace(0, 1, 15), np.linspace(0, 1, 9))
	def field(P):
		col = leather(P, 21, tone=0.9)
		r = np.linalg.norm(P - CROWN, axis=1)
		a = np.arctan2(P[:, 2], P[:, 1]); face = np.abs(np.abs(a) - math.radians(35))
		s = stitches(r * 0 + np.minimum(face * 0.13, 1), P[:, 0] * 1.0) * ((P[:, 0] > 0.11) & (r > 0.12) & (P[:, 1] < 0))
		col = thread(col, s)
		hem = stitches(np.abs(P[:, 0] + 0.462), P[:, 2]) * (P[:, 1] < -0.1)      # a stitched hem at the hanging end
		return thread(col, hem)
	return finish(b, field)


# ---------------------------------------------------------------- headdress (round 1 band; strung, knotted beads)
def headdress():
	b = B(); Z = np.array([0, 0, 1.0]); Xa = np.array([1.0, 0, 0])
	sec = [(0.100, 0.0), (0.104, -0.002), (0.112, 0.0), (0.116, 0.004), (0.117, 0.03), (0.116, 0.056), (0.112, 0.06), (0.104, 0.062), (0.100, 0.06)]
	rows = []
	for j in range(25):
		a = 2 * math.pi * j / 24; d = np.array([math.cos(a), math.sin(a), 0])
		rows.append([d * r + Z * h for r, h in sec] + [d * sec[0][0] + Z * sec[0][1]])
	b.tube(rows)
	BEADS = (-0.034, -0.056, -0.078)
	for sx in (-1, 1):
		a = math.radians(90 + sx * 28); d = np.array([math.cos(a), math.sin(a), 0])
		# the thong: from inside the band's lower edge, out and down, through the beads, to a knot
		pts = [d * (0.108 + 0.011 * min(1.0, t * 3)) + Z * (0.012 - 0.104 * t) for t in np.linspace(0, 1, 16)]
		P = np.array(pts); T = np.gradient(P, axis=0); T /= np.linalg.norm(T, axis=1, keepdims=True)
		g = []
		for i, p in enumerate(P):
			e1 = d - T[i] * (d @ T[i]); e1 /= np.linalg.norm(e1); e2 = np.cross(T[i], e1)
			ring = [p + 0.0022 * (math.cos(2 * math.pi * j / 6) * e1 + math.sin(2 * math.pi * j / 6) * e2) for j in range(6)]
			g.append(ring + [ring[0]])
		g = b.tube(g)
		e1 = d - T[0] * (d @ T[0]); e1 /= np.linalg.norm(e1)
		b.flat_end(g[0, :-1], tuple(-T[0]), tuple(e1), tuple(np.cross(-T[0], e1)))
		bottom = P[-1]
		# the knot under the last bead
		gk = lathe(b, [(0.0016, 0.0), (0.0042, 0.0016), (0.0046, 0.0040), (0.0030, 0.0062)], n=8, up=-Z, e1=Xa, centre=bottom + Z * 0.0062)
		b.gcap(gk[0, :-1], tuple(Z)); b.gcap(gk[-1, :-1], tuple(-Z))
		for zc in BEADS:                                                      # beads threaded on it, their holes round the thong
			c = d * 0.119 + Z * zc
			prof = [(0.0030, -0.0085), (0.0075, -0.0062), (0.0096, 0.0), (0.0075, 0.0062), (0.0030, 0.0085)]
			gb = lathe(b, prof, n=8, up=Z, e1=Xa, centre=c)
			b.gcap(gb[0, :-1], (0, 0, -1)); b.gcap(gb[-1, :-1], (0, 0, 1))
	bead_cols = np.array([[60, 140, 132], [222, 210, 180], [170, 52, 40]], float)
	def field(P):
		col = leather(P, 71)
		r = np.linalg.norm(P[:, :2], axis=1); a = np.arctan2(P[:, 1], P[:, 0]); z = P[:, 2]
		outer = r > 0.108
		stripe = outer & (z > 0.022) & (z < 0.040)
		k = np.floor((a + math.pi) / (2 * math.pi) * 64).astype(int) % 4
		beads = np.array([[60, 140, 132], [170, 52, 40], [222, 210, 180], [60, 140, 132]], float)[k]
		col = np.where(stripe[:, None], beads * (0.88 + 0.12 * np.cos(a * 64 * math.pi)[:, None] ** 2), col)
		cordz = outer & (z >= 0) & ((z < 0.007) | (z > 0.053))
		col = np.where(cordz[:, None], tr.ROPE_BASE * (0.75 + 0.25 * np.abs(np.sin(a * 140 + z * 300)))[:, None], col)
		# beads: whatever sits within a bead's radius of a bead's middle
		on = np.zeros(len(P), bool); bc = np.zeros((len(P), 3))
		for sx in (-1, 1):
			ang = math.radians(90 + sx * 28); d = np.array([math.cos(ang), math.sin(ang), 0])
			for j, zc in enumerate((-0.034, -0.056, -0.078)):
				c = d * 0.119 + np.array([0, 0, zc]); hit = np.linalg.norm(P - c, axis=1) < 0.0099
				bc[hit] = bead_cols[j] * (0.85 + 0.15 * np.clip((P[hit, 2] - zc) / 0.009 + 0.5, 0, 1))[:, None]; on |= hit
		thong = (z < 0.0) & ~on & (r > 0.104)
		col = np.where(thong[:, None], col * 0.78, col)
		return np.where(on[:, None], bc, col)
	return finish(b, field)


# ---------------------------------------------------------------- leather cap (leather helmet: brow band, eye rims, cheek flaps)
def leather_cap():
	b = B(512, 512)
	R, Hd, T = 0.106, 0.122, 0.0055
	# the skull: rounded, deeper at the back; its rim a rolled edge
	outer = [(R * math.cos(t) ** 0.9, Hd * math.sin(t)) for t in np.linspace(0, math.pi / 2 * 0.88, 9)]
	inner = [(max(0.0, r - T), max(0.0, h - T)) for r, h in outer]
	prof = inner[::-1] + [(R - T * 0.4, -0.002), (R + 0.002, 0.003)] + outer
	g = []
	for r, h in prof:                                                        # the back and sides come down lower than the brow
		ring = []
		for j in range(24):
			a = 2 * math.pi * j / 24; cb = max(0.0, math.cos(a))               # a = 0 at the back (+y)
			low = 0.040 * cb ** 1.3 * max(0.0, 1 - h / 0.05)
			ring.append(np.array([h - low, r * math.cos(a), r * math.sin(a)]))
		g.append(ring + [ring[0]])
	gs = b.tube(g)
	b.gcap(gs[0, :-1], (-1, 0, 0), dome=-0.004); b.gcap(gs[-1, :-1], (1, 0, 0), dome=0.010)
	surf = lambda a, x, off: np.array([x, -(R + off) * math.cos(a), (R + off) * math.sin(a)])   # a point on the skull's side (a from the front)
	# the brow band: round the front and sides, just above the eyes
	strap(b, lambda u: surf(math.radians(-118 + 236 * u), 0.020 + 0.004 * math.sin(u * math.pi), 0.0032),
		  lambda u: np.array([1.0, 0, 0]), 0.026, n=17)
	# the nose guard and the rims round the eyes: down the middle, then under each eye and back up to the band
	strap(b, lambda u: np.array([0.026 - 0.082 * u, -(R + 0.0046) - 0.012 * u, 0.0]), lambda u: np.array([0, 0, 1.0]), 0.022 - 0.004 * 0, n=6)
	for s in (-1, 1):
		def rim(u, s=s):
			a = s * math.radians(4 + 70 * u)
			x = -0.046 + 0.072 * (u ** 1.4) - 0.014 * math.sin(u * math.pi)
			return surf(a, x, 0.0052)
		strap(b, rim, lambda u: np.array([1.0, 0, 0]), 0.019, n=12)
	# the cheek flaps: hanging from the sides, curving in under the cheek and turning out a little at the bottom
	for s in (-1, 1):
		def flap(u, v, s=s):
			a = s * math.radians(84 + 26 * (v - 0.5) * 2 * 0.7)
			x = 0.010 - 0.115 * u
			inn = 0.012 * math.sin(u * math.pi * 0.8) - 0.010 * max(0.0, u - 0.75) / 0.25
			p = np.array([x, -(R + 0.002 - inn) * math.cos(a), (R + 0.002 - inn) * math.sin(a)])
			n = np.array([0, -math.cos(a), math.sin(a)])
			return p, n, 0.0030
		sheet(b, flap, np.linspace(0, 1, 9), np.linspace(0, 1, 7))
	def field(P):
		col = leather(P, 11, tone=0.92)
		r = np.linalg.norm(P[:, 1:], axis=1) + 1e-9; a = np.arctan2(P[:, 2], -P[:, 1])
		top = P[:, 0] > 0.035
		seam = np.zeros(len(P))
		for k in (-1, 0, 1):                                                  # three seams over the crown, front to back and side to side
			seam = np.where(seam != 0, seam, stitches(r * np.sin(a - k * math.pi / 2) if k else P[:, 2], P[:, 0] + r * np.cos(a)))
		col = thread(col, seam * top)
		strapped = r > R + 0.0055
		col = np.where(strapped[:, None], col * 0.82, col)                     # the straps a darker, thicker hide
		edge = stitches(np.abs(P[:, 0] - 0.020) - 0.009, a * R) * strapped
		return thread(col, edge)
	return finish(b, field)


# ---------------------------------------------------------------- folded clothes
def stack(b, layers, W, D, seed=0):
	"""A neat pile of folded leather: each layer a soft slab with rounded folded edges, a little smaller and askew."""
	x = 0.0
	for k, (h, s, dy, dz, rot) in enumerate(layers):
		def F(u, v, x=x, h=h, s=s, dy=dy, dz=dz, rot=rot, k=k):
			yy, zz = (v - 0.5) * W * s, (u - 0.5) * D * s
			c, sn = math.cos(rot), math.sin(rot)
			y, z = yy * c - zz * sn + dy, yy * sn + zz * c + dz
			bulge = h * 0.5 * (math.sin(u * math.pi) * math.sin(v * math.pi)) ** 0.25
			return np.array([x + h * 0.5 + 0.002 * math.sin(u * 9 + v * 7 + k), y, z]), np.array([1.0, 0, 0]), max(0.0018, bulge)
		sheet(b, F, np.linspace(0, 1, 11), np.linspace(0, 1, 11))
		x += h * 0.92
	return x


def leather_pants():
	"""Folded clothes: a pile of folded leather, the two legs folded back over the top side by side, cuffs to the front."""
	b = B(1024, 512)
	W, D = 0.26, 0.22
	top = stack(b, [(0.020, 1.0, 0, 0, 0.0), (0.018, 0.985, 0.002, -0.003, 0.012), (0.016, 0.97, -0.002, 0.002, -0.01)], W, D)
	for s in (-1, 1):                                                         # each leg: over the back fold, along the top, its cuff near the front
		def leg(u, v, s=s):
			w = 0.118 - 0.012 * u
			yc = s * (0.0635 - 0.004 * u)
			if u < 0.25:                                                       # round the back edge
				t = u / 0.25; ang = math.pi / 2 * (1 - t)
				Rf = top * 0.5 + 0.004
				p = np.array([top * 0.5 + Rf * math.sin(math.pi / 2 - ang) * 0 + Rf * math.cos(ang) * 0 + Rf * (1 - math.cos(math.pi / 2 * t)) * 0 + top * 0.5 * (1 - math.cos(ang)) * 0, 0, 0])
				p = np.array([top * 0.5 + Rf * math.sin(math.pi / 2 * t), 0, D / 2 + 0.006 + Rf * math.cos(math.pi / 2 * t) - Rf * 0.0])
				n = np.array([math.sin(math.pi / 2 * t), 0, math.cos(math.pi / 2 * t)])
			else:
				t = (u - 0.25) / 0.75
				p = np.array([top + 0.0045 + 0.002 * math.sin(t * 9 + s), 0, D / 2 + 0.006 - (D - 0.03) * t]); n = np.array([1.0, 0, 0])
			p[0] += 0.0055 * math.sin(v * math.pi) ** 0.5 * (u >= 0.25)
			return p + np.array([0, yc + (v - 0.5) * w, 0]), n, 0.0026
		sheet(b, leg, np.linspace(0, 1, 13), np.linspace(0, 1, 7))
	def field(P):
		col = leather(P, 41)
		on_top = P[:, 0] > top - 0.002
		cuff = (P[:, 2] < -D / 2 + 0.05) & on_top
		hem = stitches(P[:, 2] - (-D / 2 + 0.040), P[:, 1]) * on_top
		col = thread(col, hem)
		inseam = stitches(np.abs(P[:, 1]) - 0.118, P[:, 2]) * on_top
		col = thread(col, inseam)
		layer = np.clip(1 - np.abs(np.mod(P[:, 0] + 0.002, 0.0172) - 0.0086) / 0.0025, 0, 1) * (P[:, 0] < top - 0.004)
		col = dark_edges(col, 1 - layer * 0 + 0 * layer if False else layer, 0.6)
		return dark_edges(col, (cuff & (P[:, 2] < -D / 2 + 0.032)).astype(float) * 0.3, 0.7)
	return finish(b, field)


def leather_chest():
	"""Folded up into a flattish bundle: a pile of folded leather, the laced front on top with its collar at the back fold."""
	b = B(1024, 512)
	W, D = 0.29, 0.25
	top = stack(b, [(0.020, 1.0, 0, 0, 0.0), (0.019, 0.99, -0.002, 0.003, -0.01), (0.017, 0.975, 0.002, -0.002, 0.015)], W, D)
	def front(u, v):
		y, z = (v - 0.5) * (W - 0.02), (0.5 - u) * (D - 0.02)
		return np.array([top + 0.0035 + 0.003 * (math.sin(u * math.pi) * math.sin(v * math.pi)) ** 0.5, y, z]), np.array([1.0, 0, 0]), 0.0024
	sheet(b, front, np.linspace(0, 1, 11), np.linspace(0, 1, 11))
	gc = lathe(b, [(0.010, -0.085), (0.013, -0.06), (0.014, 0.0), (0.013, 0.06), (0.010, 0.085)], n=8, up=np.array([0, 1.0, 0]), e1=np.array([1.0, 0, 0]),
			   centre=np.array([top + 0.010, 0.0, D / 2 - 0.022]))
	b.gcap(gc[0, :-1], (0, -1, 0)); b.gcap(gc[-1, :-1], (0, 1, 0))
	def field(P):
		col = leather(P, 31)
		on_top = P[:, 0] > top + 0.002
		y, z = P[:, 1], P[:, 2]
		lace = on_top & (np.abs(np.abs(y) - np.abs(np.mod(z + 0.2, 0.034) - 0.017) * 0.9) < 0.0024) & (np.abs(y) < 0.017) & (z < D / 2 - 0.04) & (z > -D / 2 + 0.03)
		col = np.where(lace[:, None], tr.ROPE_BASE * 1.0, col)
		holes = on_top & (np.abs(np.abs(y) - 0.018) < 0.003) & (np.abs(np.mod(z + 0.2, 0.034) - 0.017) < 0.003)
		col = np.where(holes[:, None], col * 0.45, col)
		col = thread(col, stitches(np.abs(y) - 0.028, z) * on_top * (z < D / 2 - 0.04))
		col = thread(col, stitches(np.abs(z + D / 2 - 0.03), y) * on_top)
		layer = np.clip(1 - np.abs(np.mod(P[:, 0] + 0.002, 0.0175) - 0.0087) / 0.0025, 0, 1) * (P[:, 0] < top - 0.004)
		return dark_edges(col, layer, 0.6)
	return finish(b, field)


# ---------------------------------------------------------------- bandana (round 1 shape, clean texture)
def _bandana_field(P):
	col = leather(P, 51, tone=1.12)
	a = np.arctan2(P[:, 2], P[:, 1]); x = P[:, 0]
	band = (np.linalg.norm(P[:, 1:], axis=1) > 0.07) & (P[:, 1] > -0.088)
	col = thread(col, stitches(x - 0.0090, a * 0.085) * band)
	col = thread(col, stitches(x - 0.0410, a * 0.085) * band * (np.cos(a) < 0.5))
	edge = band & ((x < 0.0055) | (x > 0.0445 + 0.012 * np.clip(-np.cos(a), 0, 1) ** 6))
	return dark_edges(col, edge.astype(float) * 0.5, 0.75)


def bandana():
	"""Round 1's bandana, built the same way, painted with the clean field above."""
	saved = a1.finish
	a1.finish = lambda b, f, smooth=True: saved(b, _bandana_field)
	try:
		return a1.bandana()
	finally:
		a1.finish = saved


# ---------------------------------------------------------------- scrap knuckles (a pair)
RUST = (np.array([96, 54, 32.0]), np.array([132, 78, 44.0]), np.array([158, 100, 58.0]), np.array([88, 86, 82.0]))


def knuckle(b, o, rot, flip):
	"""One knuckle-duster lying flat: four finger rings welded in a row, two struts down to a grip bar wound in leather."""
	c, s = math.cos(rot), math.sin(rot)
	def at(p):                                                               # its plane is the ground (y, z); thickness along x
		y, z = p[1], p[2]
		return np.array([p[0], o[1] + y * c - z * s, o[2] + y * s + z * c])
	Xa = np.array([1.0, 0, 0]); th = 0.0065
	for i in range(4):                                                       # the finger rings: a rounded-square band bent round
		zc = (i - 1.5) * 0.0255
		sec = [(0.0112, -th), (0.0150, -th), (0.0168, -th * 0.6), (0.0172, 0.0), (0.0168, th * 0.6), (0.0150, th), (0.0112, th), (0.0104, 0.0)]
		rows = []
		for j in range(17):
			a = 2 * math.pi * j / 16
			d = np.array([0, math.cos(a), math.sin(a)])
			rows.append([at(np.array([th + 0.0005 + h, 0, zc]) + np.array([0, *(at(np.array([0, d[1] * r, d[2] * r])) - at(np.zeros(3)))[1:]])) for r, h in sec] +
						[at(np.array([th + 0.0005 + sec[0][1], 0, zc]) + np.array([0, *(at(np.array([0, d[1] * sec[0][0], d[2] * sec[0][0]])) - at(np.zeros(3)))[1:]]))])
		b.tube(rows)
	# the struts and the grip bar, below the rings (toward -y)
	def bar(p0, p1, r0, r1, n=6, caps=True):
		p0, p1 = np.asarray(p0, float), np.asarray(p1, float); ax = p1 - p0; L = np.linalg.norm(ax); ax /= L
		e1 = Xa - ax * (Xa @ ax); e1 /= np.linalg.norm(e1); e2 = np.cross(ax, e1)
		g = []
		for t in np.linspace(0, 1, n):
			p = p0 + ax * L * t
			ring = [p + (r0 * math.cos(2 * math.pi * j / 8) * e1 + r1 * math.sin(2 * math.pi * j / 8) * e2) for j in range(8)]
			g.append(ring + [ring[0]])
		g = b.tube(g)
		if caps:
			b.flat_end(g[0, :-1], tuple(-ax), tuple(e1), tuple(e2)); b.flat_end(g[-1, :-1], tuple(ax), tuple(e1), tuple(e2))
		return g
	for zz in (-0.040, 0.040):
		bar(at(np.array([th + 0.0005, -0.014, zz])), at(np.array([th + 0.0005, -0.040, zz * 0.92])), th * 0.95, 0.0055, n=4)
	bar(at(np.array([th + 0.0005, -0.043, -0.056])), at(np.array([th + 0.0005, -0.043, 0.056])), th * 1.05, 0.0085, n=10)
	# leather wound round the grip
	g = []
	zs = np.linspace(-0.032, 0.032, 13)
	for k, z in enumerate(zs):
		r = 0.0018 + (0.0009 if k % 2 else 0.0003)
		ring = [at(np.array([th + 0.0005, -0.043, z])) + (r + th * 1.05) * math.cos(2 * math.pi * j / 8) * Xa + (r + 0.0085) * math.sin(2 * math.pi * j / 8) * (at(np.array([0, 1.0, 0])) - at(np.zeros(3))) for j in range(8)]
		g.append(ring + [ring[0]])
	b.tube(g)
	return at


def _unused_scrap_knuckles():
	b = B()
	ats = [knuckle(b, np.array([0, 0.0, -0.035]), 0.15, False), knuckle(b, np.array([0, 0.055, 0.040]), 2.95, True)]
	def field(P):
		x, y, z = P[:, 0], P[:, 1], P[:, 2]
		d, m, l, steel = RUST
		n = vn(x * 40, y * 40, z * 40, 91) * 0.6 + vn(x * 120, y * 120, z * 120, 92) * 0.4
		col = d + (m - d) * np.clip(n * 1.4 - 0.15, 0, 1)[:, None]
		col = col + (l - col) * np.clip((n - 0.62) / 0.15, 0, 1)[:, None] * 0.6
		bare = vn(x * 25 + 3, y * 25, z * 25, 93) > 0.66                     # worn to bare grey steel on the knuckles' faces
		col = np.where((bare & (x > 0.010))[:, None], steel * (0.9 + 0.2 * n[:, None]), col)
		return col
	m, t = finish(b, field)
	# the grip leather: repaint those faces with the shared leather
	return m, t, ats


def scrap_knuckles_painted():
	b = B(512, 512)
	ats = [knuckle(b, np.array([0, 0.0, -0.035]), 0.15, False), knuckle(b, np.array([0, 0.055, 0.040]), 2.95, True)]
	grips = [(at(np.array([0, -0.043, -0.033])), at(np.array([0, -0.043, 0.033]))) for at in ats]
	def field(P):
		x, y, z = P[:, 0], P[:, 1], P[:, 2]
		d, m, l, steel = RUST
		n = vn(x * 40, y * 40, z * 40, 91) * 0.6 + vn(x * 120, y * 120, z * 120, 92) * 0.4
		col = d + (m - d) * np.clip(n * 1.4 - 0.15, 0, 1)[:, None]
		col = col + (l - col) * np.clip((n - 0.62) / 0.15, 0, 1)[:, None] * 0.6
		bare = vn(x * 25 + 3, y * 25, z * 25, 93) > 0.64
		col = np.where((bare & (x > 0.010))[:, None], steel * (0.92 + 0.16 * n[:, None]), col)
		for a0, a1_ in grips:                                                 # the leather wound on each grip
			ax = a1_ - a0; L = np.linalg.norm(ax); ax /= L
			t = (P - a0) @ ax; q = P - a0 - np.outer(t, ax); q[:, 0] = 0
			on = (t > -0.001) & (t < L + 0.001) & (np.linalg.norm(q, axis=1) > 0.0085) & (x > 0.0)
			lc = leather(P, 61) * (0.85 + 0.15 * (np.mod(t, 0.0053) / 0.0053))[:, None]
			col = np.where(on[:, None], lc, col)
		return col
	return finish(b, field)


ITEMS = (("Cowl: hooded wrap", cowl), ("Headdress", headdress), ("Leather cap: leather helmet", leather_cap),
		 ("Leather chest: folded", leather_chest), ("Leather pants: folded", leather_pants), ("Bandana", bandana),
		 ("Scrap knuckles (pair)", scrap_knuckles_painted))


def built(only=None):
	out = []
	for label, fn in ITEMS:
		if only and label not in only: continue
		m, t = fn()
		_, _, bad, _, _ = quadkit.peaks(m, 40.0)
		quadkit.panelize(m, tex_size=t.size, name=label); lo, hi = m.bounds()
		print(f"   size {np.round(hi - lo, 3)}, corners sticking out {len(bad)}")
		quadkit.smooth(m, crease_deg=70 if "knuckles" not in label else 50)
		out.append((label, m, t))
	return out
