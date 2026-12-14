"""The scav loin cloth (Mark 2026-12-02: the thatch tunic "looks like a damn dress ... make it look like a primitive loin
cloth instead"; before that: "no entities except players should have the stasis suit").

    "C:/Program Files/Blender Foundation/Blender 5.1/blender.exe" -b --python "Blender/scripts/create_scav_loincloth.py"

Writes, under Assets/models/entity/scav_loincloth/:
  scav_loincloth_v1.fbx / .blend   a rawhide wrap round the hips (waist to the crotch), a front flap and a longer back
                                   flap of the same hide hanging from it with ragged ends, a short straw fringe under
                                   each flap and a twisted cord belt knotted at the left hip. Skinned to the engine human
                                   rig (the armature is the engine body FBX's own, re-exported), LOD1 / LOD2 decimated
  scav_loincloth_v1.png / .vmat    256 x 256 atlas: mottled rawhide (left half), loose straw strands (fringe), twisted
                                   cord; every texel grained; pixel_lit, flat shaded
  scav_loincloth_v1.vmdl           the three LODs (switch 400 / 800 units: 10 / 20 m, like the body it rides on)

Worn as a bone-merged child of the scav's body renderer (prefabs/entity/scavT1); the body keeps all its own parts on,
so the chest, arms, legs and feet are bare skin.

Shape: every point is placed on a per-angle profile of the body from the waist down, the 2D convex hull of the body's
own hip / thigh vertices in a thin height slab, so the hide wraps without a gap between the legs; the flaps continue the
same profile down past the crotch and stand further off the thighs as they go.

Weights are written by rule, not copied from the skin: above the pelvis the spine chain by height, below it the pelvis
blends into the two thighs (side by x, 75 % at the flap ends) so the flaps swing with a stride without tearing.
"""
import math
import os
import random
import struct
import sys
import zlib

import bmesh
import bpy
import numpy as np
from mathutils import Matrix, Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import blend_beside  # every FBX gets an editable .blend of the same name beside it

ROOT = r"M:\s&box\Projects\SurvivalGame2026"
ENGINE_BODY = r"M:/SteamLibrary/steamapps/common/sbox/addons/citizen/Assets/models/citizen_human/bodies/male/citizen_human_body_male.fbx"
MODEL_REL = "models/entity/scav_loincloth"
MODEL_DIR = os.path.join(ROOT, "Assets", *MODEL_REL.split("/"))
NAME = "scav_loincloth_v1"
SEED = 41
TEX = 256

# World metres of the engine body in its bind pose: up Z, front -Y, the character's left +X.
CENTRE_Y = -0.005
TOP_Z = 1.0                # the wrap's top edge, just above the hip bones
BAND_Z = 0.86              # the wrap's bottom edge (crotch level)
HEM_Z = 0.62               # the lowest the profile goes (the back flap's end)
BASE_OFF = 0.012           # how far the hide stands off the skin
SKIRT_FLARE = 0.045        # extra stand-off at HEM_Z (the flaps hang clear of the thighs)
N_THETA = 22               # columns round the body (spacing jittered)
LOD_RATIOS = [1.0, 0.5, 0.25]
LOD_SWITCH = [0.0, 400.0, 800.0]

# Atlas columns (u, 0..1): hide, straw fringe, cord.
U_WOVEN = (0.0, 0.49)
U_FLAP = (0.5, 0.875)
U_ROPE = (0.875, 1.0)

SPINE = [("pelvis", 0.93), ("spine_0", 1.01), ("spine_1", 1.122), ("spine_2", 1.235), ("neck_0", 1.452)]
TORSO_BONES = {"pelvis", "spine_0", "spine_1", "spine_2", "neck_0", "clavicle_L", "clavicle_R"}

rng = random.Random(SEED)


# ---------------------------------------------------------------- png
def write_png(path, rgb):
	h, w, _ = rgb.shape
	raw = b"".join(b"\x00" + rgb[y].astype(np.uint8).tobytes() for y in range(h))

	def chunk(tag, data):
		return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF)

	with open(path, "wb") as f:
		f.write(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 2, 0, 0, 0))
				+ chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b""))


# ---------------------------------------------------------------- texture
STRAW = np.array([
	(196, 166, 100), (176, 146, 84), (160, 133, 77), (142, 116, 64), (122, 98, 54), (104, 84, 46),
], float)
HIDE = np.array([(150, 112, 74), (128, 92, 58), (108, 76, 48), (170, 132, 90)], float)


def blur_noise(r, size, cell):
	"""Value noise: random cells upsampled with a bilinear blend."""
	n = size // cell + 2
	g = r.random((n, n))
	c = np.arange(size) / cell
	i0 = c.astype(int)
	f = c - i0
	a = g[np.ix_(i0, i0)]
	b = g[np.ix_(i0, i0 + 1)]
	d = g[np.ix_(i0 + 1, i0)]
	e = g[np.ix_(i0 + 1, i0 + 1)]
	fy, fx = f[:, None], f[None, :]
	return (a * (1 - fx) + b * fx) * (1 - fy) + (d * (1 - fx) + e * fx) * fy


def make_texture():
	r = np.random.default_rng(SEED)
	img = np.zeros((TEX, TEX, 3), float)
	grain = r.normal(0.0, 1.0, (TEX, TEX))

	# Rawhide: two scales of mottle between tan and dark brown, a few lighter scuffs, short dark creases, the edge
	# rows (bottom of the atlas = flap ends) darkened and worn.
	x0, x1 = int(U_WOVEN[0] * TEX), int(U_WOVEN[1] * TEX) + 2
	m = 0.6 * blur_noise(r, TEX, 32) + 0.4 * blur_noise(r, TEX, 8)
	m = (m - m.min()) / (m.max() - m.min())
	hide = HIDE[0][None, None] * (1 - m[..., None]) + HIDE[2][None, None] * m[..., None]
	scuff = blur_noise(r, TEX, 16) > 0.82
	hide[scuff] = hide[scuff] * 0.6 + HIDE[3] * 0.4
	for _ in range(70):
		cx, cy = int(r.integers(0, TEX)), int(r.integers(0, TEX))
		ln = int(r.integers(3, 9))
		dx = int(r.integers(-1, 2))
		for k in range(ln):
			xx, yy = (cx + k * dx) % TEX, (cy + k) % TEX
			hide[yy, xx] *= 0.72
	hide *= np.linspace(1.04, 0.86, TEX)[:, None, None] ** 1.0
	hide[-10:] *= 0.85
	img[:, x0:x1] = hide[:, x0:x1]

	# Fringe: loose strands 1-3 px wide running down, each strand its own tone, a dark line between some; tips
	# (bottom, high v) lighter and sun-bleached, top darker where the hide above shades it.
	f0, f1 = int(U_FLAP[0] * TEX), int(U_FLAP[1] * TEX)
	x = f0
	while x < f1:
		w = int(r.integers(1, 4))
		tone = STRAW[int(r.integers(0, 4))] * r.uniform(0.9, 1.08)
		img[:, x:min(x + w, f1)] = tone
		if r.random() < 0.35:
			img[:, min(x + w, f1) - 1:min(x + w, f1)] *= 0.75
		x += w
	img[:, f0:f1] *= np.linspace(0.78, 1.1, TEX)[:, None, None]
	for _ in range(60):
		cx, cy = int(r.integers(f0, f1)), int(r.integers(0, TEX))
		img[cy:cy + int(r.integers(2, 6)), cx] *= 0.7

	# Cord: twisted two-ply, diagonal stripes.
	r0 = int(U_ROPE[0] * TEX)
	yy, xx = np.mgrid[0:TEX, r0:TEX]
	ply = ((xx + yy) // 4) % 2
	rope = np.where(ply[..., None] == 0, np.array((128, 100, 62.0)), np.array((96, 74, 44.0)))
	edge = ((xx + yy) % 4 == 0)[..., None]
	rope = np.where(edge, rope * 0.7, rope)
	img[:, r0:] = rope

	img *= (1.0 + 0.06 * grain)[..., None]
	return np.clip(img, 0, 255)


# ---------------------------------------------------------------- body sampling
def dominant_bone(obj):
	names = {g.index: g.name for g in obj.vertex_groups}
	out = []
	for v in obj.data.vertices:
		best, bw = "", -1.0
		for g in v.groups:
			if g.weight > bw:
				best, bw = names[g.group], g.weight
		out.append(best)
	return out


def body_points():
	"""World positions of the torso / hip / leg vertices (arms, hands, head left out)."""
	pts = []
	for o in bpy.data.objects:
		if o.type != "MESH" or o.name not in ("human_male_chest", "human_male_legs"):
			continue
		dom = dominant_bone(o)
		m = o.matrix_world
		for v, bone in zip(o.data.vertices, dom):
			if o.name == "human_male_chest" and bone not in TORSO_BONES:
				continue
			pts.append(tuple(m @ v.co))
	return np.array(pts)


def hull2d(p):
	p = sorted(set(map(tuple, np.round(p, 5))))
	if len(p) < 3:
		return np.array(p)

	def cross(o, a, b):
		return (a[0] - o[0]) * (b[1] - o[1]) - (a[1] - o[1]) * (b[0] - o[0])

	lower, upper = [], []
	for q in p:
		while len(lower) >= 2 and cross(lower[-2], lower[-1], q) <= 0:
			lower.pop()
		lower.append(q)
	for q in reversed(p):
		while len(upper) >= 2 and cross(upper[-2], upper[-1], q) <= 0:
			upper.pop()
		upper.append(q)
	return np.array(lower[:-1] + upper[:-1])


def ray_hull(hull, theta):
	"""Distance from (0, CENTRE_Y) along direction theta to the hull's boundary."""
	c = np.array((0.0, CENTRE_Y))
	d = np.array((math.cos(theta), math.sin(theta)))
	best = 0.0
	n = len(hull)
	for i in range(n):
		a, b = hull[i] - c, hull[(i + 1) % n] - c
		e = b - a
		den = d[0] * (-e[1]) - d[1] * (-e[0])
		if abs(den) < 1e-12:
			continue
		t = (a[0] * (-e[1]) - a[1] * (-e[0])) / den
		s = (d[0] * a[1] - d[1] * a[0]) / den
		if t > 0 and -1e-6 <= s <= 1 + 1e-6:
			best = max(best, t)
	return best


# Profile heights from the waist down; the wrap uses the rows down to BAND_Z, the flaps all of them.
PROFILE_Z = [TOP_Z, 0.965, 0.93, 0.895, BAND_Z, 0.80, 0.74, 0.68, HEM_Z]


def build_profiles(pts, thetas):
	"""profiles[i] = list of (r, z) from the waist down for thetas[i]."""
	hulls = []
	for z in PROFILE_Z:
		half = 0.018 if z > HEM_Z + 0.01 else 0.03
		sl = pts[np.abs(pts[:, 2] - z) < half]
		hulls.append(hull2d(sl[:, :2]))
	profiles = []
	for th in thetas:
		prof = []
		for z, h in zip(PROFILE_Z, hulls):
			r = ray_hull(h, th)
			off = BASE_OFF
			if z < 0.93:
				off += SKIRT_FLARE * ((0.93 - z) / (0.93 - HEM_Z)) ** 1.3
			prof.append((r + off, z))
		profiles.append(prof)
	return profiles


class Surface:
	"""The hide surface: per-angle profiles, sampled by (theta, arc length s from the waist)."""

	def __init__(self, thetas, profiles):
		self.thetas = thetas
		self.profiles = profiles
		self.arcs = []
		for prof in profiles:
			a = [0.0]
			for (r0, z0), (r1, z1) in zip(prof, prof[1:]):
				a.append(a[-1] + math.hypot(r1 - r0, z1 - z0))
			self.arcs.append(a)

	def _at_column(self, i, s):
		prof, arc = self.profiles[i], self.arcs[i]
		s = min(max(s, 0.0), arc[-1])
		for k in range(len(arc) - 1):
			if s <= arc[k + 1] or k == len(arc) - 2:
				t = (s - arc[k]) / max(arc[k + 1] - arc[k], 1e-9)
				(r0, z0), (r1, z1) = prof[k], prof[k + 1]
				r, z = r0 + (r1 - r0) * t, z0 + (z1 - z0) * t
				dr, dz = r1 - r0, z1 - z0
				ln = math.hypot(dr, dz) or 1.0
				return r, z, -dz / ln, dr / ln      # outward normal in (r, z): the downward tangent turned outwards
		raise RuntimeError

	def point(self, theta, s, out=0.0):
		"""World point at angle theta, arc s, pushed `out` metres along the outward normal."""
		n = len(self.thetas)
		t0 = self.thetas[0]
		tt = t0 + (theta - t0) % (2 * math.pi)
		ths = self.thetas + [t0 + 2 * math.pi]
		i = max(k for k in range(n) if ths[k] <= tt)
		a = (tt - ths[i]) / (ths[i + 1] - ths[i])
		ra, za, nra, nza = self._at_column(i, s)
		rb, zb, nrb, nzb = self._at_column((i + 1) % n, s)
		r = ra + (rb - ra) * a + out * (nra + (nrb - nra) * a)
		z = za + (zb - za) * a + out * (nza + (nzb - nza) * a)
		return Vector((r * math.cos(theta), CENTRE_Y + r * math.sin(theta), z))

	def length(self):
		return min(a[-1] for a in self.arcs)

	def s_at_z(self, z):
		"""Mean arc length where the profile passes height z."""
		vals = []
		for prof, arc in zip(self.profiles, self.arcs):
			for k in range(len(prof) - 1):
				z0, z1 = prof[k][1], prof[k + 1][1]
				if z1 <= z <= z0:
					t = (z0 - z) / max(z0 - z1, 1e-9)
					vals.append(arc[k] + (arc[k + 1] - arc[k]) * t)
					break
		return sum(vals) / len(vals)


# ---------------------------------------------------------------- mesh building
class Builder:
	def __init__(self):
		self.bm = bmesh.new()
		self.uv = self.bm.loops.layers.uv.new("UVMap")

	def quad(self, ps, uvs):
		vs = [self.bm.verts.new(p) for p in ps]
		f = self.bm.faces.new(vs)
		for loop, uv in zip(f.loops, uvs):
			loop[self.uv].uv = uv
		return f

	def grid(self, rows, uvrows, flip=False):
		"""rows[j][i] points, uvrows same shape; faces between consecutive rows/columns (shared verts)."""
		vrows = [[self.bm.verts.new(p) for p in row] for row in rows]
		for j in range(len(rows) - 1):
			for i in range(len(rows[j]) - 1):
				q = [vrows[j][i], vrows[j][i + 1], vrows[j + 1][i + 1], vrows[j + 1][i]]
				u = [uvrows[j][i], uvrows[j][i + 1], uvrows[j + 1][i + 1], uvrows[j + 1][i]]
				if flip:
					q.reverse()
					u.reverse()
				try:
					f = self.bm.faces.new(q)
				except ValueError:
					continue
				for loop, uv in zip(f.loops, u):
					loop[self.uv].uv = uv
		return vrows


def lerp_u(rng_u, t):
	return rng_u[0] + (rng_u[1] - rng_u[0]) * t


def hide_panel(b, surf, centre, width_m, s0, length, out0, out1, ragged, double=True):
	"""A flap of hide hanging from arc s0 over angle `centre`, width_m wide at the top, flaring out; a ragged end."""
	r_top = surf._at_column(min(range(len(surf.thetas)), key=lambda i: abs(math.remainder(surf.thetas[i] - centre, 2 * math.pi))), s0)[0]
	half = width_m / 2 / r_top
	nc, nl = 4, 5
	ends = [length * rng.uniform(1.0 - ragged, 1.0 + ragged * 0.4) for _ in range(nc + 1)]
	jit = [[rng.uniform(-0.01, 0.01) * (0 < c < nc) for c in range(nc + 1)] for _ in range(nl + 1)]

	def sheet(inset):
		grid, uvg = [], []
		for j in range(nl + 1):
			t = j / nl
			row, uvr = [], []
			for c in range(nc + 1):
				a = c / nc
				taper = 1.0 - 0.18 * t                         # a little narrower at the end
				th = centre + (a - 0.5) * 2 * half * taper + jit[j][c]
				L = length + (ends[c] - length) * t
				out = out0 + (out1 - out0) * t ** 1.2 - inset
				row.append(surf.point(th, s0 + L * t, out))
				uvr.append((lerp_u(U_WOVEN, 0.1 + 0.8 * a), 1.0 - (0.05 + 0.9 * t)))
			grid.append(row)
			uvg.append(uvr)
		return grid, uvg

	grid, uvg = sheet(0.0)
	b.grid(grid, uvg, flip=True)
	if double:
		back, buv = sheet(0.003)       # the underside, 3 mm in, faces reversed
		b.grid(back, buv, flip=False)
	return grid[-1]


def fringe(b, surf, bottom_row, centre, s_end, out):
	"""Short straw strands under a flap's ragged end."""
	for p0, p1 in zip(bottom_row, bottom_row[1:]):
		for k in range(2):
			a = (k + rng.uniform(0.1, 0.4)) / 2
			top = p0.lerp(p1, a)
			w = (p1 - p0).length / 2.4
			side = (p1 - p0).normalized() * w / 2
			L = rng.uniform(0.05, 0.09)
			bot = top + Vector((rng.uniform(-0.01, 0.01), rng.uniform(-0.01, 0.01), -L))
			ua = rng.uniform(0.0, 0.7)
			nrm = side.cross(bot - top).normalized() * 0.002
			for flip in (False, True):
				o = -nrm if flip else Vector()
				q = [top - side + o, top + side + o, bot + side * 0.7 + o, bot - side * 0.7 + o]
				u = [(lerp_u(U_FLAP, ua), 0.6), (lerp_u(U_FLAP, ua + 0.25), 0.6),
					 (lerp_u(U_FLAP, ua + 0.25), 0.02), (lerp_u(U_FLAP, ua), 0.02)]
				if flip:
					q.reverse()
					u.reverse()
				b.quad(q, u)


def build_loincloth(surf):
	b = Builder()
	cols = surf.thetas + [surf.thetas[0] + 2 * math.pi]
	band = PROFILE_Z.index(BAND_Z)
	s_rows = [min(a[k] for a in surf.arcs) for k in range(band + 1)]
	total = s_rows[-1]
	# The hip wrap: rows at every profile knot down to the crotch, columns at every theta (seam at the back).
	rows, uvs = [], []
	for s in s_rows:
		row, uvr = [], []
		for th in cols:
			row.append(surf.point(th, s))
			u = (th - cols[0]) / (2 * math.pi)
			uvr.append((lerp_u(U_WOVEN, u), 0.55 + 0.4 * (1.0 - s / total)))
		rows.append(row)
		uvs.append(uvr)
	b.grid(rows, uvs, flip=True)
	# its inside (seen from below), 4 mm in, faces reversed
	inner = [[surf.point(th, s, -0.004) for th in cols] for s in s_rows[1:]]
	b.grid(inner, uvs[1:], flip=False)

	# Front flap (narrow, to mid-thigh) and back flap (wider, longer), tucked under the belt.
	s_top = surf.s_at_z(0.975)
	s_end_front = surf.s_at_z(0.70) - s_top
	s_end_back = surf.s_at_z(HEM_Z + 0.01) - s_top
	front = hide_panel(b, surf, -math.pi / 2, 0.20, s_top, s_end_front, 0.006, 0.03, 0.12)
	back = hide_panel(b, surf, math.pi / 2, 0.26, s_top, s_end_back, 0.006, 0.035, 0.1)
	fringe(b, surf, front, -math.pi / 2, s_top + s_end_front, 0.03)
	fringe(b, surf, back, math.pi / 2, s_top + s_end_back, 0.035)

	# Cord belt at the waist, dipping 2 cm at the front, with a knot on the left hip.
	belt_s = surf.s_at_z(0.975)
	seg, sides, rad = 26, 6, 0.009
	ring = []
	for i in range(seg + 1):
		th = -math.pi / 2 + 2 * math.pi * i / seg      # starts at the front (-Y)
		dip = 0.02 * max(0.0, math.cos(th + math.pi / 2)) ** 2
		ring.append((th, belt_s + dip))
	rows, uvs = [], []
	for k in range(sides + 1):
		ang = 2 * math.pi * k / sides
		row, uvr = [], []
		for i, (th, s) in enumerate(ring):
			centre = surf.point(th, s, 0.02)
			outward = (surf.point(th, s, 0.03) - centre).normalized()
			down = Vector((0, 0, -1))
			down = (down - outward * down.dot(outward)).normalized()
			row.append(centre + outward * (math.cos(ang) * rad) + down * (math.sin(ang) * rad))
			uvr.append((lerp_u(U_ROPE, k / sides), i / seg * 3.0))
		rows.append(row)
		uvs.append(uvr)
	b.grid(rows, uvs, flip=False)
	# knot: a squashed faceted lump + two hanging ends
	kth = -math.pi / 2 + 1.0
	kc = surf.point(kth, belt_s + 0.006, 0.03)
	knot = bmesh.ops.create_icosphere(b.bm, subdivisions=1, radius=0.019)
	for v in knot["verts"]:
		v.co = kc + Vector((v.co.x * 1.0, v.co.y * 0.6, v.co.z * 0.8)) + Vector((rng.uniform(-0.003, 0.003),) * 3)
	for end in (0, 1):
		th = kth + (0.08 if end else -0.05)
		top = surf.point(th, belt_s + 0.015, 0.032)
		bot = surf.point(th + 0.03, belt_s + 0.12 + 0.03 * end, 0.045)
		side = Vector((math.cos(th + math.pi / 2), math.sin(th + math.pi / 2), 0)) * 0.006
		b.quad([top - side, top + side, bot + side, bot - side],
			   [(U_ROPE[0], 0.0), (U_ROPE[1], 0.0), (U_ROPE[1], 1.0), (U_ROPE[0], 1.0)])
		b.quad([bot - side, bot + side, top + side, top - side],
			   [(U_ROPE[0], 1.0), (U_ROPE[1], 1.0), (U_ROPE[1], 0.0), (U_ROPE[0], 0.0)])
	knot_uv = b.uv
	for f in b.bm.faces:
		if all(l[knot_uv].uv.length == 0 for l in f.loops):
			for l in f.loops:
				l[knot_uv].uv = (lerp_u(U_ROPE, rng.random()), rng.random())
	return b.bm


# ---------------------------------------------------------------- weights
def smoothstep(a, b, x):
	t = min(max((x - a) / (b - a), 0.0), 1.0)
	return t * t * (3 - 2 * t)


def weights_for(p):
	x, z = p.x, p.z
	w = {}
	# spine chain by height
	if z <= SPINE[0][1]:
		w[SPINE[0][0]] = 1.0
	elif z >= SPINE[-1][1]:
		w[SPINE[-1][0]] = 1.0
	else:
		for (b0, z0), (b1, z1) in zip(SPINE, SPINE[1:]):
			if z0 <= z <= z1:
				t = (z - z0) / (z1 - z0)
				w[b0] = 1 - t
				w[b1] = t
				break
	# below the pelvis the hide swings with the thighs
	if z < 0.93:
		t = min((0.93 - z) / (0.93 - (HEM_Z - 0.04)), 1.0)
		leg = 0.75 * t
		sl = smoothstep(-0.07, 0.07, x)
		w = {k: v * (1 - leg) for k, v in w.items()}
		w["leg_upper_L"] = leg * sl
		w["leg_upper_R"] = leg * (1 - sl)
	return {k: v for k, v in w.items() if v > 1e-4}


def skin(obj, arm):
	groups = {}
	for v in obj.data.vertices:
		p = obj.matrix_world @ v.co
		for bone, wt in weights_for(p).items():
			g = groups.get(bone)
			if g is None:
				g = groups[bone] = obj.vertex_groups.new(name=bone)
			g.add([v.index], wt, "REPLACE")
	mod = obj.modifiers.new("Armature", "ARMATURE")
	mod.object = arm


# ---------------------------------------------------------------- vmdl
def write_vmdl():
	meshes, lods = "", ""
	for lod in range(len(LOD_RATIOS)):
		suffix = "" if lod == 0 else f"_lod{lod}"
		meshes += f"""					{{
						_class = "RenderMeshFile"
						name = "loincloth{suffix}"
						filename = "{MODEL_REL}/{NAME}.fbx"
						import_translation = [ 0.0, 0.0, 0.0 ]
						import_rotation = [ 0.0, 0.0, 0.0 ]
						import_scale = 1.0
						align_origin_x_type = "None"
						align_origin_y_type = "None"
						align_origin_z_type = "None"
						parent_bone = ""
						import_filter =
						{{
							exclude_by_default = true
							exception_list = [ "{NAME}{suffix}" ]
						}}
					}},
"""
		lods += f"""					{{
						_class = "LODGroup"
						switch_threshold = {LOD_SWITCH[lod]}
						meshes =
						[
							"loincloth{suffix}",
						]
					}},
"""
	text = f"""<!-- kv3 encoding:text:version{{e21c7f3c-8a33-41c5-9977-a76d3a32aa0d}} format:modeldoc30:version{{8c2d7a91-9c42-4bf0-883a-5a3b1762d4f1}} -->
{{
	rootNode =
	{{
		_class = "RootNode"
		children =
		[
			{{
				_class = "ModelModifierList"
				children =
				[
					{{
						_class = "ModelModifier_ScaleAndMirror"
						note = "Exported on the engine human rig, in its centimetres (citizen_human_male.vmdl does the same)."
						scale = 0.3937
						mirror_x = false
						mirror_y = false
						mirror_z = false
						flip_bone_forward = false
						swap_left_and_right_bones = false
					}},
				]
			}},
			{{
				_class = "MaterialGroupList"
				children =
				[
					{{
						_class = "DefaultMaterialGroup"
						remaps =
						[
							{{
								from = "{NAME}.vmat"
								to = "{MODEL_REL}/{NAME}.vmat"
							}},
						]
						use_global_default = false
						global_default_material = ""
					}},
				]
			}},
			{{
				_class = "RenderMeshList"
				children =
				[
{meshes}				]
			}},
			{{
				_class = "LODGroupList"
				children =
				[
{lods}				]
			}},
		]
		model_archetype = ""
		primary_associated_entity = ""
		anim_graph_name = ""
		base_model_name = ""
	}}
}}
"""
	with open(os.path.join(MODEL_DIR, NAME + ".vmdl"), "w", newline="\n") as f:
		f.write(text)


def write_vmat():
	with open(os.path.join(MODEL_DIR, NAME + ".vmat"), "w", newline="\n") as f:
		f.write(f"""Layer0
{{
	shader "shaders/pixel_lit.shader"

	PixelRoughness "0.950"
	PixelSpecular "0.200"
	PixelFlatShading "1.000"
	TextureColor "{MODEL_REL}/{NAME}.png"
}}
""")


# ---------------------------------------------------------------- main
def main():
	os.makedirs(MODEL_DIR, exist_ok=True)
	bpy.ops.wm.read_factory_settings(use_empty=True)
	bpy.ops.import_scene.fbx(filepath=ENGINE_BODY, automatic_bone_orientation=False, ignore_leaf_bones=False)
	arm = next(o for o in bpy.data.objects if o.type == "ARMATURE")
	pts = body_points()

	# columns from the back (+Y) round, spacing jittered so the faces are not all one size
	thetas = [math.pi / 2 + 2 * math.pi * (i + (rng.uniform(-0.22, 0.22) if i else 0.0)) / N_THETA for i in range(N_THETA)]
	surf = Surface(thetas, build_profiles(pts, thetas))

	png = make_texture()
	write_png(os.path.join(MODEL_DIR, NAME + ".png"), png)
	write_vmat()

	# everything the engine body brought except its armature goes
	for o in list(bpy.data.objects):
		if o is not arm:
			bpy.data.objects.remove(o, do_unlink=True)

	img = bpy.data.images.load(os.path.join(MODEL_DIR, NAME + ".png"))
	mat = bpy.data.materials.new(NAME)
	mat.use_nodes = True
	tex = mat.node_tree.nodes.new("ShaderNodeTexImage")
	tex.image = img
	tex.interpolation = "Closest"
	bsdf = mat.node_tree.nodes.get("Principled BSDF")
	mat.node_tree.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])

	bm = build_loincloth(surf)
	bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-5)
	me = bpy.data.meshes.new(NAME)
	bm.to_mesh(me)
	bm.free()
	me.materials.append(mat)
	base = bpy.data.objects.new(NAME, me)
	bpy.context.scene.collection.objects.link(base)
	base.parent = arm
	base.matrix_parent_inverse = arm.matrix_world.inverted()
	skin(base, arm)

	objs = [base]
	for lod, ratio in enumerate(LOD_RATIOS[1:], start=1):
		o = base.copy()
		o.data = base.data.copy()
		o.name = o.data.name = f"{NAME}_lod{lod}"
		bpy.context.scene.collection.objects.link(o)
		o.modifiers.clear()
		dec = o.modifiers.new("dec", "DECIMATE")
		dec.ratio = ratio
		bpy.context.view_layer.objects.active = o
		bpy.ops.object.select_all(action="DESELECT")
		o.select_set(True)
		bpy.ops.object.modifier_apply(modifier="dec")
		mod = o.modifiers.new("Armature", "ARMATURE")
		mod.object = arm
		objs.append(o)
	for o in objs:
		print("MESH", o.name, len(o.data.polygons), "faces")

	bpy.ops.object.select_all(action="DESELECT")
	arm.select_set(True)
	for o in objs:
		o.select_set(True)
	bpy.context.view_layer.objects.active = arm
	blend_beside.export_fbx(
		filepath=os.path.join(MODEL_DIR, NAME + ".fbx"), use_selection=True, object_types={"ARMATURE", "MESH"},
		add_leaf_bones=False, bake_anim=False, apply_unit_scale=True, apply_scale_options="FBX_SCALE_NONE",
		bake_space_transform=False, axis_forward="-Z", axis_up="Y", use_armature_deform_only=False,
		mesh_smooth_type="FACE")
	write_vmdl()
	print("DONE", MODEL_DIR)


main()
