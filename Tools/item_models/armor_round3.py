"""Leather wear, round 3 (Mark 2026-12-10: "cowl looks terrible, can you make it one coherent piece? same with leather cap.
same with leather pants" - "texture on bandana and the leather cap look like shit").
Each of the three is now ONE piece of leather, one continuous surface:
  - Cowl: a hood that runs on, without a break, into a short cape over the shoulders; open for the face, closed again
    under the chin, the cape falling in soft folds.
  - Leather cap: the helmet as one shaped shell - the skull, a brow ridge raised in the same leather, the edge running
    down into a nose guard at the front, cut up over each eye, down again into long cheek guards, and low at the back.
  - Leather pants: one folded bundle whose top shows the two legs - a fold down the middle between them, the cuffs
    stepped down at the front, the waistband across the back.
Texture: the leather item's own leather (resource_items5_round6.leather), the one already approved - no stitching drawn
on the cap or the bandana.
Run: python Tools/item_models/armor_round3.py   Nothing is written to Assets."""
import math, os, sys
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import quadkit  # noqa: E402
import armor_round1 as a1  # noqa: E402
import armor_round2 as a2  # noqa: E402
from armor_round1 import B, sheet, finish  # noqa: E402

vn = quadkit.vnoise
BASE, DARK, LIGHT = np.array([110, 66, 37.0]), np.array([76, 44, 24.0]), np.array([142, 94, 56.0])


def leather(P, seed, tone=1.0):
	"""The leather item's leather, exactly: two scales of soft mottling, the lighter worn spots."""
	b = 0.6 * vn(P[:, 0] * 14, P[:, 1] * 14, P[:, 2] * 14, seed + 1) + 0.4 * vn(P[:, 0] * 45, P[:, 1] * 45, P[:, 2] * 45, seed + 2)
	col = DARK * tone + (BASE - DARK) * tone * np.clip(0.3 + b, 0, 1)[:, None]
	return col + (LIGHT * tone - col) * np.clip((b - 0.62) / 0.2, 0, 1)[:, None] * 0.5


def smoothstep(e0, e1, x):
	t = min(1.0, max(0.0, (x - e0) / (e1 - e0))); return t * t * (3 - 2 * t)


def close_crown(b, g, NU, NV, dome_out=0.010, dome_in=0.004):
	"""Close a sheet's crown edge (v = 0, all the way round) with grid caps, outside and inside."""
	top = g[:NU - 1, 0]; inner = g[:NU - 1, 2 * NV - 1]
	b.gcap(top, (1, 0, 0), dome=dome_out); b.gcap(inner[::-1], (-1, 0, 0), dome=dome_in)


# ---------------------------------------------------------------- cowl: hood and cape, one piece
CROWN = np.array([0.30, 0.0, 0.0])


def cowl():
	b = B(1024, 512)
	NU, NV = 33, 17
	def F(u, v):
		g = 40 * smoothstep(0.16, 0.30, v) * (1 - smoothstep(0.42, 0.52, v))   # half the face opening, closed again under the chin
		a = math.radians(-180 + g + (360 - 2 * g) * u)                          # 0 at the back (+y)
		if v < 0.55:                                                            # the hood, round the head
			t = v / 0.55
			ph = math.radians(16 + 100 * t)
			r = 0.128 + 0.010 * math.cos(a) * math.sin(ph) - 0.022 * smoothstep(0.75, 1.0, t)   # drawn in at the neck
			peak = 0.026 * max(0.0, math.cos(a)) ** 2 * max(0.0, 1 - t * 2.2)
			p = CROWN + np.array([r * math.cos(ph), (r + peak) * math.sin(ph) * math.cos(a), r * math.sin(ph) * math.sin(a)])
			n = p - CROWN; n /= np.linalg.norm(n)
		else:                                                                   # the cape, falling from the neck over the shoulders
			t = (v - 0.55) / 0.45
			r0 = 0.106 * math.sin(math.radians(116))
			r = r0 + 0.105 * t ** 0.85
			r *= 1.0 + 0.22 * abs(math.sin(a)) * smoothstep(0.1, 0.6, t)        # wider over the shoulders than front and back
			fold = 0.012 * math.sin(a * 9 + 0.6) * smoothstep(0.25, 1.0, t)       # soft folds round the hem
			x0 = CROWN[0] + 0.128 * math.cos(math.radians(116)) - 0.0
			x = x0 - 0.17 * t - 0.035 * smoothstep(0.4, 1.0, t) * (1 - abs(math.sin(a)))   # sloping straight down over the shoulders, a little lower front and back
			p = np.array([x, (r + fold) * math.cos(a), (r + fold) * math.sin(a)])
			n = np.array([0.5 * (1 - t) + 0.15, math.cos(a), math.sin(a)]); n /= np.linalg.norm(n)
		roll = 0.0015 * max(0.0, 1 - min(u, 1 - u) * 14) * (g > 1)
		return p, n, 0.0026 + roll
	g = sheet(b, F, np.linspace(0, 1, NU), np.linspace(0, 1, NV))
	close_crown(b, g, NU, NV)
	m, t = finish(b, lambda P: leather(P, 21, tone=0.92))
	lo = m.tris.reshape(-1, 3)[:, 0].min(); m.tris = m.tris - np.array([lo, 0, 0])
	return m, t


# ---------------------------------------------------------------- leather cap: the helmet as one shell
def leather_cap():
	b = B(1024, 512)
	R, TOP = 0.104, 0.128
	NU, NV = 49, 15
	def low(a):
		"""How far down the edge comes (m below the brow line), round the head: a = 0 at the front (the face, -y)."""
		d = abs(math.degrees(a))
		nasal = (0.048 + 0.014 * math.cos(min(1.0, d / 12) * math.pi / 2)) * (1 - smoothstep(11, 14, d))   # a strap-wide nose guard, its end rounded
		eye = 0.004
		cheek = 0.098 * smoothstep(38, 52, d) * (1 - smoothstep(112, 128, d))
		back = 0.048 * smoothstep(118, 150, d)
		return max(eye, nasal, cheek, back)
	def F(u, v):
		a = math.radians(-180 + 360 * u)                                      # a = 0 at the front (u = 0.5), the seam at the back
		ph = math.radians(14 + 76 * min(1.0, v / 0.62))                         # the skull, crown to the brow line
		if v <= 0.62:
			x = TOP * math.cos(ph) * 1.0; r = R * math.sin(ph)
		else:                                                                   # below the brow: down to the edge, wherever that is here
			t = (v - 0.62) / 0.38; dl = low(a) * t
			x = -dl; r = R * (1 - 0.07 * (dl / 0.1)) + 0.010 * smoothstep(0.75, 1.0, t) * (dl > 0.06) * min(1.0, abs(math.sin(a)) * 1.5)
		brow = 0.0045 * math.exp(-((x - 0.010) / 0.010) ** 2) * (1 - 0.6 * smoothstep(110, 140, abs(math.degrees(a))))
		rr = r + brow
		p = np.array([x, -rr * math.cos(a), rr * math.sin(a)])
		n = np.array([x / 0.2 if x > 0 else 0.0, -math.cos(a), math.sin(a)]); n /= np.linalg.norm(n)
		return p + np.array([0.11, 0, 0]), n, 0.0030 + 0.0010 * (v > 0.9)
	# round the head: 15-degree steps at the back and sides, 2.5-degree steps across the face, where the nose guard and the
	# cuts over the eyes are (u = 0.5 is the front)
	degs = sorted(set(list(np.arange(-180, -30, 15.0)) + list(np.arange(-30, 30, 2.5)) + list(np.arange(30, 181, 15.0))))
	assert (len(degs) - 1) % 4 == 0, len(degs)
	us = [(d + 180) / 360 for d in degs]
	NU = len(us)
	g = sheet(b, F, us, np.linspace(0, 1, NV))
	close_crown(b, g, NU, NV, dome_out=0.006, dome_in=0.003)
	def field(P):
		col = leather(P, 11, tone=0.88)
		r = np.linalg.norm(P[:, 1:], axis=1)
		ridge = np.clip((r - (R * 0.995)) / 0.004, 0, 1) * (np.abs(P[:, 0] - 0.12) < 0.02)
		return col * (1 - 0.12 * ridge[:, None])                               # the brow ridge a shade darker, burnished
	m, t = finish(b, field)
	lo = m.tris.reshape(-1, 3)[:, 0].min(); m.tris = m.tris - np.array([lo, 0, 0])
	return m, t


# ---------------------------------------------------------------- leather pants: one folded bundle
def leather_pants():
	b = B(1024, 512)
	W, D, Hh = 0.27, 0.23, 0.052
	NU, NV = 23, 27
	def top(y, z):
		legs = 0.004 * sum(math.cos(min(1.0, abs(y - s * 0.066) / 0.062) * math.pi / 2) ** 0.6 for s in (-1, 1))
		groove = -0.006 * math.exp(-(y / 0.0065) ** 2) * (z < D / 2 - 0.045)
		cuff = -0.0045 * (1 - smoothstep(-D / 2 + 0.030, -D / 2 + 0.040, z))
		band = 0.0035 * smoothstep(D / 2 - 0.050, D / 2 - 0.040, z)
		return Hh + legs + groove + cuff + band
	def F(u, v):
		y, z = (v - 0.5) * W, (0.5 - u) * D
		e = min(u, 1 - u, v, 1 - v) * min(W, D)                               # distance in from the edge
		side = math.sqrt(min(1.0, e / 0.014))
		h = top(y, z) * 0.5
		x = h + 0.0006 * math.sin(u * 11 + v * 7)
		return np.array([x, y, z]), np.array([1.0, 0, 0]), max(0.0018, h * side)
	sheet(b, F, np.linspace(0, 1, NU), np.linspace(0, 1, NV))
	def field(P):
		col = leather(P, 41)
		x, y, z = P[:, 0], P[:, 1], P[:, 2]
		fold = np.clip(1 - np.abs(np.mod(x + 0.004, 0.0172) - 0.0086) / 0.0022, 0, 1) * (x < Hh - 0.008)   # the folded layers down the sides
		groove = np.exp(-(y / 0.005) ** 2) * (x > Hh * 0.8)
		return col * (1 - 0.35 * np.clip(fold + groove, 0, 1)[:, None])
	return finish(b, field)


def bandana():
	"""Round 1's bandana shape, in the leather item's leather, its edges a shade darker - nothing drawn on it."""
	saved = a1.finish
	def field(P):
		col = leather(P, 51, tone=1.05)
		x = P[:, 0]; band = np.linalg.norm(P[:, 1:], axis=1) > 0.07
		edge = band & ((x < 0.0050) | (x > 0.046))
		return col * (1 - 0.15 * edge[:, None])
	a1.finish = lambda b, f, smooth=True: saved(b, field)
	try:
		return a1.bandana()
	finally:
		a1.finish = saved


ITEMS = (("Cowl: one piece", cowl), ("Headdress", a2.headdress), ("Leather cap: one piece", leather_cap),
		 ("Leather chest: folded", a2.leather_chest), ("Leather pants: one piece", leather_pants), ("Bandana", bandana),
		 ("Scrap knuckles (pair)", a2.scrap_knuckles_painted))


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
