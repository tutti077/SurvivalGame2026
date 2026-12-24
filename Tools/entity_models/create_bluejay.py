"""Blue jay entity, plain Python (numpy + PIL, no Blender): eight rigid parts that the game moves in code.

	python Tools/entity_models/create_bluejay.py [preview <out.png>]

Mark 2026-12-16: "Can you fix the jay model? Looks really rudimentary. I also want it to fly away when i get within range."
Replaces Blender/scripts/create_bluejay.py (one skinned mesh + sit / fly / takeoff clips). The new bird is a blue jay
you can read at a glance - blue crest, blue back, blue wings and tail barred black with white wing bar, white
secondary tips and white tail corners, white face and belly, black necklace and eye line, dark beak, eyes and feet -
built from four-sided panels (Tools/item_models/MODEL_RULES.md) and split where it moves, so nothing needs a rig:
`AnimalBirdAnimator` (Code/Entity/Animals/AnimalBirdAnimator.cs) folds and flaps the two-piece wings, turns, cocks and
pecks the head, flicks the tail, tucks the legs in flight and hops the whole body.

Writes (one shared 512 px texture, pixel_lit, lit by one normal per panel):
  Assets/models/entities/bluejay/bluejay_<part>.obj + .vmdl   body, legs, head, tail, wing_inner_l/r, wing_outer_l/r
  Assets/materials/entities/bluejay.png + .vmat

Frame: x forward, y left, z up, metres. Every part's origin is its pivot; PIVOTS below (body frame, metres) are the
local positions the prefab gives each part's GameObject (x 40 u/m, under the Body child that draws the bird 2.6x).
The bird is 0.72 m beak to tail here (Body x2.6 in game = the 2026-11-02 size Mark picked, ~74 u long).
Wings are modelled spread (span along +y for the left wing, leading edge +x, upper side +z); the right parts are
mirror copies. The folded pose is the code's job.
"""
import math
import os
import sys

import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, os.path.join(ROOT, "Tools", "item_models"))
sys.path.insert(0, os.path.join(ROOT, "Tools"))

import quadkit as qk                        # noqa: E402
from itemgen.mesh import Mesh               # noqa: E402
from itemgen.export import write_obj        # noqa: E402

NAME = "bluejay"
MODEL_REL = "models/entities/bluejay"
MAT_REL = "materials/entities"
TEX = 512
PPM = 520.0            # texture px per modelled metre (= 200 px per in-game metre at the prefab's 2.6x)
IMPORT_SCALE = 40.0    # metres -> 40 u/m

# Part pivots in the body frame (metres). AnimalBirdAnimator reads the GameObjects' authored local positions, so these
# only have to match the prefab (x 40).
DROP = 0.028          # the whole bird sits this much lower than the first draft (shorter legs showing)
PIVOTS = {
	"body": (0.0, 0.0, 0.0),
	"legs": (0.005, 0.0, 0.112 - DROP),
	"head": (0.128, 0.0, 0.238 - DROP),
	"tail": (-0.140, 0.0, 0.192 - DROP),
	"wing_inner_l": (0.058, 0.056, 0.198 - DROP),
	"wing_outer_l": (0.0, 0.165, 0.0),          # local to wing_inner_l: the wrist
}


def hexc(h):
	h = h.lstrip("#")
	return np.array([int(h[i:i + 2], 16) for i in (0, 2, 4)], float)


C = {
	"back": hexc("6f8fd1"), "back_dark": hexc("5e7fc4"), "rump": hexc("8196c4"),
	"crown": hexc("4f79cf"), "crest_dark": hexc("3e63b3"),
	"white": hexc("f1f2f2"), "face": hexc("e6e8ea"), "breast": hexc("dfe2e6"), "flank": hexc("c9ced6"),
	"black": hexc("18191f"), "beak": hexc("23242a"), "eye": hexc("0c0c10"), "eye_hi": hexc("dfe4ea"),
	"cov": hexc("6f92d1"), "blue": hexc("3f71d8"), "blue_hi": hexc("5a8ae6"), "prim": hexc("3762c4"),
	"prim_tip": hexc("1e2948"), "under": hexc("a9b0bc"), "under_pale": hexc("cdd2d9"),
	"tail": hexc("3d6bd0"), "tail_under": hexc("343a48"), "feet": hexc("2b2c33"),
}


# ------------------------------------------------------------------------------------------------ atlas + building
class Atlas:
	"""Shelf packer: every skin and cap gets its own rectangle of whole pixels, 2 px apart."""

	def __init__(self, size):
		self.size = size
		self.x = self.y = self.row = 2

	def alloc(self, w, h):
		w, h = int(w), int(h)
		if self.x + w + 2 > self.size:
			self.x, self.y, self.row = 2, self.y + self.row + 2, 0
		if self.y + h + 2 > self.size:
			raise RuntimeError(f"atlas full ({w}x{h} at y {self.y}) - lower PPM")
		o = (self.x, self.y)
		self.x += w + 2
		self.row = max(self.row, h)
		return o


def _cum_px(lengths):
	out = [0]
	for d in lengths:
		out.append(out[-1] + max(1, int(round(d * PPM))))
	return np.array(out, float)


def loft(rings, atlas, cap_start=None, cap_end=None):
	"""Panels between consecutive rings (each (n, 3), same corner order), every panel on its own whole-pixel rectangle.
	cap_start / cap_end: an outward direction to close that end with a grid of four-sided faces (corners a multiple of 4)."""
	g = np.array(rings, float)
	g = np.concatenate([g, g[:, :1]], 1)
	along = [np.linalg.norm(g[i + 1] - g[i], axis=1).mean() for i in range(len(g) - 1)]
	around = [np.linalg.norm(g[:, j + 1] - g[:, j], axis=1).mean() for j in range(g.shape[1] - 1)]
	ux, vy = _cum_px(along), _cum_px(around)
	ox, oy = atlas.alloc(ux[-1], vy[-1])
	parts = [qk.skin(g, ux + ox, vy + oy)]
	for ring, out in ((rings[0], cap_start), (rings[-1], cap_end)):
		if out is None:
			continue
		ring = np.asarray(ring, float)
		k = len(ring) // 4
		edge = np.linalg.norm(np.roll(ring, -1, 0) - ring, axis=1).mean()
		cell = max(1, int(round(edge * PPM)))
		o = atlas.alloc(cell * k, cell * k)
		parts.append(qk.grid_cap(ring, out, o, cell, dome=edge * 0.35, up=np.asarray(out, float)))
	return parts


def ring(c, lat, up, a, b_top, b_bot=None, n=12, phase=0.0):
	"""Corners round centre c: lat * a cos t + up * b sin t (b_top above, b_bot below)."""
	c, lat, up = (np.asarray(v, float) for v in (c, lat, up))
	b_bot = b_top if b_bot is None else b_bot
	pts = []
	for j in range(n):
		t = 2 * math.pi * j / n + phase
		s = math.sin(t)
		pts.append(c + lat * a * math.cos(t) + up * (b_top if s > 0 else b_bot) * s)
	return np.array(pts)


def path_rings(stations, n, up_hint=(0, 0, 1)):
	"""stations: (centre, half-width, half-height). The ring plane faces along the path; width runs sideways."""
	cs = [np.asarray(s[0], float) for s in stations]
	out = []
	for i, (c, a, b) in enumerate(stations):
		t = cs[min(i + 1, len(cs) - 1)] - cs[max(i - 1, 0)]
		t /= np.linalg.norm(t)
		lat = np.cross(np.asarray(up_hint, float), t)
		if np.linalg.norm(lat) < 1e-6:
			lat = np.array([0.0, 1.0, 0.0])
		lat /= np.linalg.norm(lat)
		up = np.cross(t, lat)
		out.append(ring(c, lat, up, a, b, n=n, phase=math.pi / n))
	return out


def tube(stations, atlas, n=8, round_start=True, round_end=True):
	"""A closed limb along a path: path_rings with an extra, narrower ring past each rounded end, then a small grid cap -
	so the end is a gentle dome and no corner stands out (MODEL_RULES rule 5)."""
	st = list(stations)
	def extra(i, j):
		c, a, b = st[i]
		d = np.asarray(c, float) - np.asarray(st[j][0], float)
		d /= np.linalg.norm(d)
		return (np.asarray(c, float) + d * min(a, b) * 0.55, a * 0.55, b * 0.55)
	if round_start:
		st = [extra(0, 1)] + st
	if round_end:
		st = st + [extra(len(st) - 1, len(st) - 2)]
	rings = path_rings(st, n)
	d0 = np.asarray(st[0][0], float) - np.asarray(st[1][0], float)
	d1 = np.asarray(st[-1][0], float) - np.asarray(st[-2][0], float)
	return loft(rings, atlas, cap_start=d0, cap_end=d1)


def airfoil(s, x_le, x_te, thick, droop=0.0):
	"""Wing section at span s (left wing, span along +y): 8 corners, leading edge round, trailing edge thin."""
	ch = x_le - x_te
	top = [(0.0, 0.0), (0.12, 0.85), (0.40, 1.0), (0.75, 0.55), (1.0, 0.08)]
	bot = [(0.75, -0.25), (0.40, -0.45), (0.12, -0.45)]
	pts = [(x_le - ch * f, s, droop + thick * h) for f, h in top] + [(x_le - ch * f, s, droop + thick * h) for f, h in bot]
	return np.array(pts)


# ------------------------------------------------------------------------------------------------ parts
def build_body(atlas):
	# x, centre z, half-width, half-height above, below (body leans ~10 deg nose-up on the ground, like a perched jay)
	st = [(-0.168, 0.194, 0.012, 0.010, 0.010), (-0.140, 0.186, 0.036, 0.032, 0.036), (-0.092, 0.176, 0.058, 0.054, 0.066),
		  (-0.030, 0.174, 0.069, 0.063, 0.080), (0.030, 0.184, 0.068, 0.062, 0.078), (0.080, 0.202, 0.056, 0.052, 0.062),
		  (0.116, 0.224, 0.040, 0.040, 0.044), (0.140, 0.244, 0.030, 0.030, 0.030)]
	rings = [ring((x, 0, z - DROP), (0, 1, 0), (0, 0, 1), a, bt, bb, n=12) for x, z, a, bt, bb in st]
	return loft(rings, atlas, cap_start=(-1, 0, 0), cap_end=(1, 0, 0))


def build_legs(atlas):
	"""Legs + feet, origin at the hip (PIVOTS['legs']): the code swings them back in flight."""
	parts = []
	hip = np.array(PIVOTS["legs"])
	for side in (1, -1):
		top = np.array([0.0, 0.030 * side, 0.0])
		ankle = np.array([0.012, 0.034 * side, 0.014 - hip[2]])
		parts += tube([(top, 0.009, 0.009), (top * 0.66 + ankle * 0.34, 0.008, 0.008), (top * 0.33 + ankle * 0.67, 0.007, 0.007),
					   (ankle, 0.0065, 0.0065)], atlas)
		for yaw, ln in ((-24, 0.048), (0, 0.054), (24, 0.048), (180, 0.034)):
			d = np.array([math.cos(math.radians(yaw)), math.sin(math.radians(yaw)) * side, 0.0])
			a = ankle + np.array([0, 0, -0.006])
			b = a + d * ln + np.array([0, 0, -0.004])
			parts += tube([(a, 0.0055, 0.005), (a * 0.66 + b * 0.34, 0.005, 0.0045), (a * 0.33 + b * 0.67, 0.0045, 0.004),
						   (b, 0.004, 0.0035)], atlas)
	return parts


def build_head(atlas):
	"""Head, crest and beak, origin at the neck pivot."""
	parts = []
	st = [(-0.040, 0.000, 0.026, 0.026, 0.026), (-0.024, 0.020, 0.044, 0.046, 0.036), (0.006, 0.034, 0.053, 0.054, 0.044),
		  (0.042, 0.036, 0.049, 0.048, 0.040), (0.072, 0.030, 0.035, 0.032, 0.030), (0.092, 0.026, 0.021, 0.019, 0.019)]
	rings = [ring((x, 0, z), (0, 1, 0), (0, 0, 1), a, bt, bb, n=12) for x, z, a, bt, bb in st]
	parts += loft(rings, atlas, cap_start=(-1, 0, 0), cap_end=(1, 0, 0))
	# crest: up and back off the crown to a small flat tip
	crest = [((0.034, 0, 0.062), 0.030, 0.026), ((0.004, 0, 0.090), 0.025, 0.024), ((-0.030, 0, 0.112), 0.017, 0.017),
			 ((-0.060, 0, 0.127), 0.009, 0.009), ((-0.076, 0, 0.132), 0.004, 0.004)]
	parts += tube(crest, atlas)
	# beak: tapers to a small flat, upper edge hooked a touch
	beak = [((0.084, 0, 0.024), 0.019, 0.016), ((0.114, 0, 0.020), 0.013, 0.011), ((0.142, 0, 0.013), 0.007, 0.006),
			((0.158, 0, 0.007), 0.003, 0.003)]
	parts += tube(beak, atlas)
	return parts


def build_tail(atlas):
	"""Long rounded tail, origin at its base; modelled a few degrees nose-down from the body line."""
	st = [(0.030, 0.000, 0.020, 0.012), (-0.020, -0.004, 0.036, 0.010), (-0.120, -0.016, 0.048, 0.008),
		  (-0.220, -0.028, 0.057, 0.007), (-0.282, -0.036, 0.055, 0.006), (-0.300, -0.038, 0.040, 0.005)]
	rings = [ring((x, 0, z), (0, 1, 0), (0, 0, 1), a, b, n=8, phase=math.pi / 8) for x, z, a, b in st]
	return loft(rings, atlas, cap_start=(1, 0, 0), cap_end=(-1, 0, 0))


# (span, leading edge x, trailing edge x, thickness). The inner runs past the wrist (0.165) and the outer starts inside
# it, so the joint never opens while the two pieces turn against each other.
INNER = [(0.000, 0.036, -0.100, 0.016), (0.060, 0.040, -0.115, 0.014), (0.120, 0.036, -0.120, 0.011), (0.185, 0.028, -0.118, 0.009)]
OUTER = [(-0.025, 0.030, -0.118, 0.009), (0.050, 0.020, -0.116, 0.007), (0.120, 0.002, -0.110, 0.006), (0.180, -0.022, -0.102, 0.005),
		 (0.225, -0.044, -0.094, 0.004), (0.250, -0.062, -0.084, 0.003)]


def build_wing(atlas, table):
	rings = [airfoil(s, le, te, t) for s, le, te, t in table]
	return loft(rings, atlas, cap_start=(0, -1, 0), cap_end=(0, 1, 0))


# ------------------------------------------------------------------------------------------------ painting (by position)
def _wing_frac(x, y, table):
	s = np.array([r[0] for r in table])
	le = np.interp(y, s, [r[1] for r in table])
	te = np.interp(y, s, [r[2] for r in table])
	return np.clip((le - x) / np.maximum(le - te, 1e-6), 0, 1)


def _bars(v, spacing, width, offset=0.0):
	return ((v + offset) % spacing) < width


def field_body(P, N):
	x, y, z = P.T
	nz = N[:, 2]
	col = np.where((nz > 0.15)[:, None], C["back"], C["flank"])
	col = np.where((nz > 0.62)[:, None], C["back_dark"], col)
	col = np.where((nz < -0.05)[:, None], C["breast"], col)
	col = np.where(((nz < -0.30) & (x < 0.06))[:, None], C["white"], col)
	col = np.where(((x < -0.11) & (nz > 0.2))[:, None], C["rump"], col)
	# black necklace across the upper breast, running up the sides of the neck to the nape
	neck = x + 0.55 * (z + DROP - 0.20)
	band = (neck > 0.088) & (neck < 0.112) & (nz < 0.55)
	col = np.where(band[:, None], C["black"], col)
	col = np.where(((neck >= 0.112) & (nz < 0.30))[:, None], C["face"], col)
	return col


def field_legs(P, N):
	return np.tile(C["feet"], (len(P), 1))


def field_head(P, N):
	x, y, z = P.T
	nz = N[:, 2]
	ay = np.abs(y)
	col = np.tile(C["face"], (len(P), 1))
	col = np.where(((z > 0.050) | ((nz > 0.55) & (x < 0.07)))[:, None], C["crown"], col)
	col = np.where((z > 0.100)[:, None], C["crest_dark"], col)
	col = np.where(((x < -0.012) & (nz > -0.2))[:, None], C["back"], col)          # nape
	# black bridle: from the beak base back through the eye, then down behind the cheek to the necklace
	line = np.abs(z - (0.040 + 0.10 * (x - 0.07))) < 0.0075
	col = np.where((line & (x > -0.010) & (x < 0.094) & (ay > 0.018))[:, None], C["black"], col)
	behind = (np.abs(x + 0.012 + 0.35 * (z - 0.035)) < 0.008) & (z < 0.042) & (ay > 0.02)
	col = np.where(behind[:, None], C["black"], col)
	neck = np.abs(z + 0.020 + 0.25 * x) < 0.009                                    # the necklace where it shows under the chin
	col = np.where((neck & (x > -0.03) & (nz < 0.2))[:, None], C["black"], col)
	# eye: black disc with a pale glint
	ed = np.hypot(x - 0.050, z - 0.046)
	eye = (ed < 0.0115) & (ay > 0.02)
	col = np.where(eye[:, None], C["eye"], col)
	glint = (np.hypot(x - 0.054, z - 0.050) < 0.0035) & (ay > 0.02)
	col = np.where(glint[:, None], C["eye_hi"], col)
	col = np.where((x > 0.090)[:, None], C["beak"], col)
	return col


def field_tail(P, N):
	x, y, z = P.T
	nz = N[:, 2]
	ay = np.abs(y)
	top = nz > 0
	col = np.where(top[:, None], C["tail"], C["tail_under"])
	feather_edge = _bars(ay, 0.018, 0.0028, 0.009)
	col = np.where((top & feather_edge & (x < -0.02))[:, None], C["prim"] * 0.82, col)
	bars = _bars(-x, 0.024, 0.0065) & (x < -0.03) & (x > -0.27)
	col = np.where((top & bars)[:, None], C["black"], col)
	white = (x < -0.262) & (ay > 0.022)
	col = np.where(white[:, None], C["white"], col)
	col = np.where(((x < -0.262) & (ay <= 0.022) & top)[:, None], C["black"], col)
	return col


def field_wing_inner(P, N):
	x, y, z = P.T
	f = _wing_frac(x, np.abs(y), INNER)
	top = N[:, 2] > 0.0
	col = np.where(top[:, None], C["blue"], C["under"])
	col = np.where((~top & (f < 0.45))[:, None], C["under_pale"], col)
	col = np.where((top & (f < 0.20))[:, None], C["cov"], col)
	cov_bars = (f >= 0.20) & (f < 0.40) & _bars(f, 0.06, 0.016, 0.02)
	col = np.where((top & cov_bars)[:, None], C["black"], col)
	col = np.where((top & (f >= 0.38) & (f < 0.46))[:, None], C["white"], col)        # wing bar (tips of the greater coverts)
	sec_bars = (f >= 0.48) & (f < 0.80) & _bars(f, 0.075, 0.022, 0.01)
	col = np.where((top & sec_bars)[:, None], C["black"], col)
	edges = (f >= 0.46) & _bars(np.abs(y), 0.0235, 0.003)
	col = np.where((top & edges)[:, None], C["prim"] * 0.8, col)
	col = np.where((top & (f >= 0.80) & (f < 0.87))[:, None], C["black"], col)
	col = np.where((f >= 0.87)[:, None], C["white"], col)                             # white trailing edge (secondary tips)
	return col


def field_wing_outer(P, N):
	x, y, z = P.T
	ay = np.abs(y)
	f = _wing_frac(x, ay, OUTER)
	top = N[:, 2] > 0.0
	col = np.where(top[:, None], C["prim"], C["under"])
	col = np.where((top & (f < 0.25) & (ay < 0.12))[:, None], C["blue_hi"], col)
	bars = _bars(ay, 0.028, 0.006, 0.004) & (ay > 0.02) & (ay < 0.21) & (f > 0.22)
	col = np.where((top & bars)[:, None], C["black"], col)
	col = np.where((top & (ay > 0.215))[:, None], C["prim_tip"], col)
	col = np.where((~top & (ay > 0.215))[:, None], C["under"] * 0.7, col)
	return col


def paint(img, mesh, field, seed):
	"""Colour every pixel of every face from where it lands on the part (quadkit.paint_by_position, plus the face's own
	normal so top and underside can differ), with a little per-pixel grain."""
	H, W = img.shape[:2]
	T = mesh.tris
	N = np.asarray(mesh.face_normals)
	UV = np.stack([mesh.uv[..., 0] * W, (1 - mesh.uv[..., 1]) * H], -1)
	rng = np.random.default_rng(seed)
	for t in range(len(T)):
		p = UV[t]
		x0, x1 = int(math.floor(p[:, 0].min())), int(math.ceil(p[:, 0].max()))
		y0, y1 = int(math.floor(p[:, 1].min())), int(math.ceil(p[:, 1].max()))
		xs, ys = np.meshgrid(np.arange(x0, x1) + 0.5, np.arange(y0, y1) + 0.5)
		a, b, c = p
		den = (b[1] - c[1]) * (a[0] - c[0]) + (c[0] - b[0]) * (a[1] - c[1])
		if abs(den) < 1e-12:
			continue
		l1 = ((b[1] - c[1]) * (xs - c[0]) + (c[0] - b[0]) * (ys - c[1])) / den
		l2 = ((c[1] - a[1]) * (xs - c[0]) + (a[0] - c[0]) * (ys - c[1])) / den
		l3 = 1 - l1 - l2
		inside = (l1 >= -0.02) & (l2 >= -0.02) & (l3 >= -0.02)
		if not inside.any():
			continue
		Pt = l1[inside, None] * T[t, 0] + l2[inside, None] * T[t, 1] + l3[inside, None] * T[t, 2]
		col = field(Pt, np.repeat(N[t][None], len(Pt), 0))
		col = col * (1.0 + rng.uniform(-0.035, 0.035, (len(Pt), 1)))
		yy, xx = ys[inside].astype(int), xs[inside].astype(int)
		ok = (yy >= 0) & (yy < H) & (xx >= 0) & (xx < W)
		img[yy[ok], xx[ok]] = col[ok]


def finish(parts, name):
	m = qk.to_mesh(parts, (TEX, TEX))
	start, left, worst = qk.settle_peaks(m, 40.0)
	rep = qk.panelize(m, (TEX, TEX), quiet=True)
	print(f"[bluejay] {name}: {len(m.tris)} tris = {rep['panels']} panels, standalone {rep['standalone']}, "
		  f"corners settled {start} -> {left} (sharpest {worst:.0f} deg)")
	return m


def mirror(m):
	"""Right-hand copy of a left part: y flipped, triangles rewound, same texture."""
	r = Mesh(m.tris[:, ::-1, :] * np.array([1.0, -1.0, 1.0]), m.mat.copy())
	r.uv = m.uv[:, ::-1, :].copy()
	r.face_normals = np.asarray(m.face_normals) * np.array([1.0, -1.0, 1.0])
	return r


VMDL = """<!-- kv3 encoding:text:version{{e21c7f3c-8a33-41c5-9977-a76d3a32aa0d}} format:modeldoc30:version{{8c2d7a91-9c42-4bf0-883a-5a3b1762d4f1}} -->
{{
	rootNode =
	{{
		_class = "RootNode"
		children =
		[
			{{
				_class = "MaterialGroupList"
				children =
				[
					{{
						_class = "DefaultMaterialGroup"
						remaps =
						[
							{{
								from = "{name}"
								to = "{vmat}"
							}},
							{{
								from = "{name}.vmat"
								to = "{vmat}"
							}},
						]
						use_global_default = false
						global_default_material = "{vmat}"
					}},
				]
			}},
			{{
				_class = "RenderMeshList"
				children =
				[
					{{
						_class = "RenderMeshFile"
						name = "{name}_lod0"
						filename = "{obj}"
						import_translation = [ 0.0, 0.0, 0.0 ]
						import_rotation = [ 0.0, 0.0, 0.0 ]
						import_scale = {scale}
						align_origin_x_type = "None"
						align_origin_y_type = "None"
						align_origin_z_type = "None"
						parent_bone = ""
						import_filter =
						{{
							exclude_by_default = false
							exception_list = [  ]
						}}
					}},
				]
			}},
		]
		model_archetype = ""
		primary_associated_entity = ""
		anim_graph_name = ""
		base_model_name = ""
	}}
}}
"""

VMAT = """// Blue jay (Tools/entity_models/create_bluejay.py): 512 px point-filtered texture, one normal per panel.
Layer0
{
	shader "shaders/pixel_lit.shader"

	PixelRoughness "0.950"
	PixelFlatShading "0.000"
	TextureColor "materials/entities/bluejay.png"
}
"""


def build():
	atlas = Atlas(TEX)
	img = np.zeros((TEX, TEX, 3)) + C["back"]
	built = {}
	for name, fn, field in (("body", build_body, field_body), ("head", build_head, field_head), ("tail", build_tail, field_tail),
							("wing_inner_l", lambda a: build_wing(a, INNER), field_wing_inner),
							("wing_outer_l", lambda a: build_wing(a, OUTER), field_wing_outer), ("legs", build_legs, field_legs)):
		m = finish(fn(atlas), name)
		paint(img, m, field, seed=len(built) + 3)
		built[name] = m
	built["wing_inner_r"] = mirror(built["wing_inner_l"])
	built["wing_outer_r"] = mirror(built["wing_outer_l"])
	print(f"[bluejay] atlas used to y {atlas.y + atlas.row} of {TEX}")
	tex = Image.fromarray(np.clip(img, 0, 255).astype(np.uint8), "RGB")
	return built, tex


def write(built, tex):
	model_dir = os.path.join(ROOT, "Assets", *MODEL_REL.split("/"))
	mat_dir = os.path.join(ROOT, "Assets", *MAT_REL.split("/"))
	os.makedirs(model_dir, exist_ok=True)
	vmat_rel = f"{MAT_REL}/{NAME}.vmat"
	written = []
	for part, m in built.items():
		pname = f"{NAME}_{part}"
		obj = os.path.join(model_dir, pname + ".obj")
		write_obj(obj, m, pname)
		with open(os.path.join(model_dir, pname + ".vmdl"), "w", newline="\n") as f:
			f.write(VMDL.format(name=pname, vmat=vmat_rel, obj=f"{MODEL_REL}/{pname}.obj", scale=IMPORT_SCALE))
		written.append(obj)
	tex.save(os.path.join(mat_dir, NAME + ".png"))
	with open(os.path.join(mat_dir, NAME + ".vmat"), "w", newline="\n") as f:
		f.write(VMAT)
	print(f"[bluejay] wrote {len(built)} parts to Assets/{MODEL_REL}, texture Assets/{MAT_REL}/{NAME}.png")
	try:
		from write_blends import write_blends
		write_blends(written, "Tools/entity_models/create_bluejay.py")
	except Exception as e:  # the .blend beside each OBJ is a convenience; never fail the model for it
		print(f"[bluejay] .blend files not written: {e}")


# ------------------------------------------------------------------------------------------------ preview (posed like the code)
def _rot(axis, deg):
	a = math.radians(deg)
	c, s = math.cos(a), math.sin(a)
	x, y, z = np.asarray(axis, float) / np.linalg.norm(axis)
	return np.array([[c + x * x * (1 - c), x * y * (1 - c) - z * s, x * z * (1 - c) + y * s],
					 [y * x * (1 - c) + z * s, c + y * y * (1 - c), y * z * (1 - c) - x * s],
					 [z * x * (1 - c) - y * s, z * y * (1 - c) + x * s, c + z * z * (1 - c)]])


def _look(fwd, up):
	"""Rotation whose +x is fwd and +z is (orthogonalised) up - s&box Rotation.LookAt."""
	f = np.asarray(fwd, float); f /= np.linalg.norm(f)
	u = np.asarray(up, float); u = u - f * (u @ f); u /= np.linalg.norm(u)
	return np.stack([f, np.cross(u, f), u], 1)


# Wing poses, body frame, left side - the same numbers as AnimalBirdAnimator (FoldInner / FoldOuter, spread = identity).
FOLD_INNER = _look((0.05, 0.60, -0.80), (0.0, 0.80, 0.60))
FOLD_OUTER = _look((0.05, 0.80, -0.60), (-0.05, 0.60, 0.80))


PREEN_YAW = 150.0        # degrees, head turned back to the left (AnimalBirdAnimator PreenYawDegrees)
PREEN_PITCH = 18.0       # nose down onto the shoulder
PREEN_WING_LIFT = 16.0   # left wing lifted off the flank about the body's forward axis


def posed(built, pose):
	out = []
	M = np.diag([1.0, -1.0, 1.0])

	def put(m, R, t):
		mm = Mesh(m.tris @ R.T + np.asarray(t), m.mat)
		mm.uv = m.uv
		mm.face_normals = np.asarray(m.face_normals) @ R.T
		out.append(mm)

	I = np.eye(3)
	put(built["body"], I, PIVOTS["body"])
	# preen (AnimalBirdAnimator.PreenHead / PreenWingLift): head swung back to the left shoulder, the near wing lifted
	put(built["head"], (_rot((0, 0, 1), PREEN_YAW) @ _rot((0, 1, 0), PREEN_PITCH)) if pose == "preen" else I, PIVOTS["head"])
	put(built["tail"], I, PIVOTS["tail"])
	put(built["legs"], _rot((0, 1, 0), 80) if pose == "fly" else I, PIVOTS["legs"])
	if pose == "fly":
		ri, ro = _rot((1, 0, 0), 18), _rot((1, 0, 0), 12)
	else:
		ri, ro = FOLD_INNER, FOLD_OUTER
	if pose == "preen":
		ri, ro = _rot((1, 0, 0), PREEN_WING_LIFT) @ FOLD_INNER, _rot((1, 0, 0), PREEN_WING_LIFT) @ FOLD_OUTER
	for side, mi, mo in ((1, "wing_inner_l", "wing_outer_l"), (-1, "wing_inner_r", "wing_outer_r")):
		Ri, Ro = (ri, ro) if side > 0 else (M @ ri @ M, M @ ro @ M)
		piv = np.array(PIVOTS["wing_inner_l"]) * np.array([1, side, 1])
		wrist = piv + Ri @ (np.array(PIVOTS["wing_outer_l"]) * np.array([1, side, 1]))
		put(built[mi], Ri, piv)
		put(built[mo], Ro, wrist)
	m = Mesh(np.concatenate([p.tris for p in out]), np.zeros(sum(len(p.tris) for p in out), int))
	m.uv = np.concatenate([p.uv for p in out])
	m.face_normals = np.concatenate([p.face_normals for p in out])
	return m


def preview(built, tex, path):
	from itemgen import preview as pv
	shots = []
	poses = (("sit", 90, 8), ("sit", 35, 22), ("sit", -50, 18), ("sit", 180, 40), ("fly", 30, 35), ("fly", 0, 70))
	if len(sys.argv) >= 4 and sys.argv[3] == "preen":
		poses = (("preen", 90, 10), ("preen", 30, 25), ("preen", 140, 30), ("preen", 180, 75), ("sit", 30, 25), ("preen", -40, 20))
	for pose, az, el in poses:
		shots.append(pv.render(posed(built, pose), tex, size=360, azimuth=az, elevation=el, bg=(120, 150, 110)))
	sheet = Image.new("RGB", (360 * 3, 360 * 2 + 0))
	for i, im in enumerate(shots):
		sheet.paste(im, (360 * (i % 3), 360 * (i // 3)))
	big = Image.new("RGB", (sheet.width + TEX, max(sheet.height, TEX)), (30, 30, 30))
	big.paste(sheet, (0, 0))
	big.paste(tex, (sheet.width, 0))
	big.save(path)
	print("[bluejay] preview ->", path)


if __name__ == "__main__":
	built, tex = build()
	if len(sys.argv) >= 3 and sys.argv[1] == "preview":
		preview(built, tex, sys.argv[2])
	else:
		write(built, tex)
