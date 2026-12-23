"""Iron ore rocks for the Redwood Forest, in plain Python (no Blender) - Mark 2026-12-23.

Iron ore (resource_oreIron) had no source in the world. Agreed with Mark 2026-12-23: rust-streaked boulders in the Redwood
Forest, mined with any pickaxe, 2 to 4 ore - "Sounds good, I'll want some bigger ones too, like far bigger even. Some of
those can be partially underground like iron veins".

What it writes (real size, metres -> OBJ -> vmdl import_scale 40 = the project's 40 u/m):

| what                    | files                                                                                    |
|-------------------------|------------------------------------------------------------------------------------------|
| 3 textures + vmats      | materials/environment/redwoodForest/rocks/iron_stone{,_rust,_cut}.png / .vmat            |
| 4 boulders (1.4-2.9 m)  | models/environment/redwoodForest/rocks/iron/iron_boulder{1-4}_v1 (+ _s0.._sN sections)   |
| 3 big boulders (4-6.5 m)| .../iron/iron_boulder_big{1-3}_v1                                                        |
| 3 veins (6-12 m long)   | .../iron/iron_vein{1-3}_v1 (long low ridges, mostly under the ground line)               |
| 3 ore bits              | .../iron/iron_rock_bit{1-3}_v1 (what a mined section bursts into)                        |
| 10 prefabs              | prefabs/environment/redwoodForest/rocks/iron_{boulder,boulder_big,vein}N_v1.prefab        |

Each model is <name>_lodK.obj (and .vmdl beside it naming them); Tools/write_blends.py writes a .blend beside every OBJ
where Blender is installed (Blender/scripts/backfill_blend_beside.py later otherwise).

Shape: a rock is the union of a few convex LOBES, each the intersection of half-spaces - planes tangent to a tilted
ellipsoid, each pulled in by a random share (facets of varied size) plus a few deep cleaves (the flat ledges and broken
walls of the redwood slabs, Blender/scripts/create_redwood_boulders.py). Ground line = origin (z = 0), the rock is cut
flat `skirt` metres under it so it sits on a slope without a gap; the footprint is centred on the origin. Boulders keep
their lobes' widest ring at or under the ground line, so no wall undercuts where it meets the terrain; the veins are long
tilted lobes in a row sunk so only EXPOSED_FRACTION of their height shows (a strata outcrop, the rest is "underground").

Mining: MineableRock (Code/Environment/MineableRock.cs) like every other rock, but StoneResourceId = resource_oreIron.
The rock is cut into Voronoi sections exactly (convex clipping, no boolean): section k = each lobe clipped to seed k's
cell, so the sections tile the rock with flat shared walls. Boulders and veins take their seeds in the ground plane (every
section a column that reaches the ground: all grounded, nothing collapses); the big boulders take two layers, so the top
sections rest on the bottom ones (SectionLinks from the shared walls that face down) and come down when the pickaxe
takes out what holds them. The whole uncut skin is the root's renderer with lod0-2 (MineableRock.WholeRenderer: one draw
until the first break); a one-section rock simply draws its section.

Look: pixel_lit, PixelFlatShading, 256 px point-filtered textures at 2 m per tile = 128 texels / m (planar UVs per face,
a pure function of position + normal, so a section's outer faces keep the whole rock's UVs). Grey-dark host rock with
rusty orange-brown streaks running down the walls (iron_stone), rust-stained faces (iron_stone_rust), the redwood moss on
a few flat tops (redwood_stone_moss, so they sit in the forest), and the red-brown haematite banding inside on every cut
face a broken section leaves (iron_stone_cut). Which material a face takes is a function of its PLANE, so the whole skin,
its LODs and the sections agree.

    python Tools/item_models/iron_rock_models.py              # everything
    python Tools/item_models/iron_rock_models.py --preview DIR   # also draw a contact sheet into DIR (keep it out of the repo)
"""
import json
import math
import os
import sys
import uuid

import numpy as np
from PIL import Image, ImageDraw

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
ASSETS = os.path.join(ROOT, "Assets")
sys.path.insert(0, HERE)

from quadkit import vnoise  # noqa: E402

MAT_DIR = "materials/environment/redwoodForest/rocks"
ROCK_DIR = "models/environment/redwoodForest/rocks/iron"
PREFAB_DIR = "prefabs/environment/redwoodForest/rocks"
VERSION = "v1"
UV_METERS = 2.0          # one 256 px tile per 2 m = 128 texels / m, as the redwood slabs
TEX_SIZE = 256
IMPORT_SCALE = 40.0      # OBJ in metres
SOURCE = "Tools/item_models/iron_rock_models.py"

# whole-skin LODs: share of each lobe's facet planes kept (biggest faces first), switch thresholds as the slabs' lod0-2
LOD_KEEP = (1.0, 0.62, 0.4)
LOD_THRESHOLDS = (0.0, 400.0, 800.0)

# Per family: a face is rust-stained where its plane's noise is over `rust` (boulders about a fifth to a third of the
# faces - Mark: "rust-streaked", grey rock with rusty patches, not rust all over; the veins, the ore itself showing, more),
# moss-capped where its upward facing (+ noise) is over `moss`.
PAINT = {"boulder": dict(rust=0.6, moss=0.93), "big": dict(rust=0.6, moss=0.93), "vein": dict(rust=0.48, moss=0.98),
		 "bit": dict(rust=0.6, moss=9.0)}
_paint = PAINT["boulder"]      # the family being built (build_rock / build_bits set it)

MAT_STONE = "iron_stone"
MAT_RUST = "iron_stone_rust"
MAT_CUT = "iron_stone_cut"
MAT_MOSS = "redwood_stone_moss"   # the redwood slabs' own moss cap (create_redwood_boulders.py), not rewritten here
MATERIALS = [MAT_STONE, MAT_RUST, MAT_CUT, MAT_MOSS]

CHIP_MODELS = [f"models/resources/stone/stone_drop{i}_v3.vmdl" for i in range(1, 5)]

ORE_ID = "resource_oreIron"

# Mining numbers per family (MineableRock). Mark: "2 to 4 ore". A mined section gives StoneMin..StoneMax ore, a section
# that loses its support (big boulders only) rains CollapseStoneMin..Max. Bigger rocks give more by having more
# sections, not more per section, so a section is always 2-4.
TUNING = {
	"boulder": dict(HitsPerSection=5, StoneMin=2, StoneMax=4, CollapseStoneMin=1, CollapseStoneMax=2, BitsPerSection=6,
					BitScale=1.0, DebrisLifetimeSeconds=3.5, DebrisScatterMeters=1.5),
	"big": dict(HitsPerSection=6, StoneMin=2, StoneMax=4, CollapseStoneMin=1, CollapseStoneMax=3, BitsPerSection=8,
				BitScale=1.5, DebrisLifetimeSeconds=4.5, DebrisScatterMeters=1.8),
	"vein": dict(HitsPerSection=6, StoneMin=2, StoneMax=4, CollapseStoneMin=1, CollapseStoneMax=2, BitsPerSection=7,
				 BitScale=1.2, DebrisLifetimeSeconds=4.0, DebrisScatterMeters=1.5),
}

# A lobe: centre (m, ground line z = 0), radii (m), yaw / tilt (deg; tilt about the lobe's long x axis, then about y),
# facet planes, share each is pulled in by (0..jitter), deep cleaves (count, depth lo..hi of the support), up-cleaves
# (flat ledges on top).
def lobe(c, r, yaw=0.0, roll=0.0, pitch=0.0, facets=30, jitter=0.12, cleaves=2, ups=2):
	return dict(c=c, r=r, yaw=yaw, roll=roll, pitch=pitch, facets=facets, jitter=jitter, cleaves=cleaves, ups=ups)


# name, family, seed, skirt (m under the ground line), sections, seed layout, lobes
BOULDERS = [
	("iron_boulder1", "boulder", 901, 0.35, 1, "ground", [
		lobe((0, 0, -0.05), (0.75, 0.6, 0.95), yaw=10, roll=6, facets=26)]),
	("iron_boulder2", "boulder", 902, 0.4, 2, "ground", [
		lobe((0, 0, -0.1), (1.0, 0.75, 1.25), yaw=-20, roll=-8, pitch=5, facets=28),
		lobe((0.45, 0.15, -0.2), (0.6, 0.55, 0.9), yaw=40, facets=22)]),
	("iron_boulder3", "boulder", 903, 0.45, 3, "ground", [
		lobe((0, 0, -0.15), (1.3, 0.95, 1.6), yaw=15, roll=10, pitch=-6, facets=32, ups=3),
		lobe((-0.7, 0.3, -0.25), (0.75, 0.7, 1.1), yaw=-30, facets=24)]),
	("iron_boulder4", "boulder", 904, 0.45, 3, "ground", [                  # low and long, a rusty hump
		lobe((0, 0, -0.35), (1.5, 1.0, 1.25), yaw=-5, roll=14, facets=32, ups=3),
		lobe((0.9, -0.2, -0.4), (0.8, 0.7, 1.0), yaw=30, facets=22)]),
	# the big ones (Mark: "far bigger even"): several times the boulders, sections in two layers
	("iron_boulder_big1", "big", 911, 0.8, 10, "layers", [
		lobe((0, 0, -0.2), (2.4, 2.0, 3.2), yaw=10, roll=8, pitch=-5, facets=40, cleaves=3, ups=3),
		lobe((1.3, 0.8, -0.4), (1.5, 1.3, 2.3), yaw=-35, roll=-6, facets=30),
		lobe((-1.4, -0.6, -0.5), (1.4, 1.2, 1.9), yaw=50, facets=28)]),
	("iron_boulder_big2", "big", 912, 0.9, 14, "layers", [                  # the tallest: a broken tor, 6 m and more
		lobe((0, 0, -0.3), (2.8, 2.2, 4.4), yaw=-15, roll=-7, pitch=6, facets=44, cleaves=3, ups=3),
		lobe((1.7, -0.6, -0.6), (1.8, 1.5, 3.0), yaw=25, roll=10, facets=32),
		lobe((-1.5, 1.1, -0.5), (1.7, 1.4, 2.6), yaw=-60, facets=30),
		lobe((0.2, 1.8, -0.8), (1.3, 1.1, 1.8), yaw=5, facets=24)]),
	("iron_boulder_big3", "big", 913, 0.8, 12, "layers", [                  # wide and low, a rust-capped dome
		lobe((0, 0, -0.8), (3.2, 2.6, 3.0), yaw=20, roll=5, facets=44, cleaves=3, ups=4),
		lobe((1.9, 0.9, -0.9), (1.8, 1.6, 2.2), yaw=-20, facets=30),
		lobe((-2.0, -0.8, -1.0), (1.7, 1.5, 2.0), yaw=40, facets=28)]),
	# veins: long low ridges, mostly underground (EXPOSED_FRACTION of the height shows), tipped like a dipping bed
	("iron_vein1", "vein", 921, 1.0, 5, "row", [
		lobe((-2.6, 0.0, -0.55), (1.9, 0.75, 1.15), yaw=4, roll=28, facets=28),
		lobe((-0.9, 0.15, -0.5), (1.8, 0.8, 1.2), yaw=-3, roll=31, facets=28),
		lobe((0.9, 0.25, -0.5), (1.8, 0.8, 1.25), yaw=6, roll=26, facets=28),
		lobe((2.6, 0.15, -0.6), (1.7, 0.7, 1.1), yaw=-8, roll=30, facets=26)]),
	("iron_vein2", "vein", 922, 1.1, 7, "row", [                            # the long one, 12 m with a bend
		lobe((-4.6, -0.5, -0.65), (1.9, 0.85, 1.3), yaw=18, roll=-24, facets=28),
		lobe((-2.8, -0.1, -0.55), (2.0, 0.95, 1.45), yaw=10, roll=-27, facets=28),
		lobe((-0.9, 0.15, -0.5), (2.0, 1.0, 1.55), yaw=2, roll=-25, facets=30),
		lobe((1.0, 0.2, -0.5), (2.0, 1.0, 1.5), yaw=-6, roll=-28, facets=30),
		lobe((2.9, 0.0, -0.6), (1.9, 0.9, 1.35), yaw=-14, roll=-24, facets=28),
		lobe((4.6, -0.4, -0.7), (1.7, 0.8, 1.2), yaw=-22, roll=-26, facets=26)]),
	("iron_vein3", "vein", 923, 0.9, 4, "row", [                            # a thin fin standing proud, steeply tipped
		lobe((-2.0, 0.0, -0.45), (1.6, 0.5, 1.15), yaw=-5, roll=52, facets=26, ups=1),
		lobe((-0.4, 0.08, -0.4), (1.6, 0.55, 1.25), yaw=3, roll=55, facets=26, ups=1),
		lobe((1.3, 0.1, -0.45), (1.6, 0.5, 1.2), yaw=-2, roll=50, facets=26, ups=1),
		lobe((2.6, 0.0, -0.55), (1.0, 0.45, 0.95), yaw=8, roll=53, facets=22, ups=1)]),
]

BITS = [  # convex chunks of ore a mined section bursts into (x BitScale in-engine)
	(931, (0.55, 0.45, 0.35)),
	(932, (0.45, 0.4, 0.3)),
	(933, (0.65, 0.5, 0.38)),
]

EPS = 1e-7


# --------------------------------------------------------------------------------------------------------- polytopes
class Face:
	__slots__ = ("v", "n", "d", "tag", "key")

	def __init__(self, v, n, d, tag, key):
		self.v, self.n, self.d, self.tag, self.key = v, n, d, tag, key


def _newell(v):
	n = np.zeros(3)
	for i in range(len(v)):
		a, b = v[i], v[(i + 1) % len(v)]
		n += np.array([(a[1] - b[1]) * (a[2] + b[2]), (a[2] - b[2]) * (a[0] + b[0]), (a[0] - b[0]) * (a[1] + b[1])])
	return n


def _area(v):
	return np.linalg.norm(_newell(v)) * 0.5


def _basis(n):
	ref = np.array([0.0, 0.0, 1.0]) if abs(n[2]) < 0.9 else np.array([1.0, 0.0, 0.0])
	u = np.cross(ref, n)
	u /= np.linalg.norm(u)
	return u, np.cross(n, u)


def _hull2d(pts):
	"""Convex hull of 2D points, counter-clockwise (monotone chain): returns indices."""
	order = sorted(range(len(pts)), key=lambda i: (pts[i][0], pts[i][1]))
	if len(order) < 3:
		return order

	def cross(o, a, b):
		return (pts[a][0] - pts[o][0]) * (pts[b][1] - pts[o][1]) - (pts[a][1] - pts[o][1]) * (pts[b][0] - pts[o][0])
	lower, upper = [], []
	for i in order:
		while len(lower) >= 2 and cross(lower[-2], lower[-1], i) <= 1e-12:
			lower.pop()
		lower.append(i)
	for i in reversed(order):
		while len(upper) >= 2 and cross(upper[-2], upper[-1], i) <= 1e-12:
			upper.pop()
		upper.append(i)
	return lower[:-1] + upper[:-1]


def box(lo, hi):
	lo, hi = np.asarray(lo, float), np.asarray(hi, float)
	faces = []
	for axis in range(3):
		for sign in (-1, 1):
			n = np.zeros(3)
			n[axis] = sign
			d = hi[axis] if sign > 0 else -lo[axis]
			a, b = (axis + 1) % 3, (axis + 2) % 3
			pts = []
			for ua, ub in ((0, 0), (1, 0), (1, 1), (0, 1)):
				p = np.zeros(3)
				p[axis] = hi[axis] if sign > 0 else lo[axis]
				p[a] = hi[a] if ua else lo[a]
				p[b] = hi[b] if ub else lo[b]
				pts.append(p)
			v = np.array(pts)
			if _newell(v) @ n < 0:
				v = v[::-1]
			faces.append(Face(v, n, d, "box", None))
	return faces


def clip(faces, n, d, tag, key):
	"""Keep the side n . p <= d of a convex polytope (list of faces); the cut is closed with a cap face on the plane."""
	n = np.asarray(n, float)
	out, cut = [], []
	for f in faces:
		s = f.v @ n - d
		on = np.abs(s) <= 1e-6
		cut.extend(f.v[on])
		if (s <= 1e-6).all():
			out.append(f)
			continue
		if (s >= -1e-6).all():
			continue
		new = []
		k = len(f.v)
		for i in range(k):
			a, b, sa, sb = f.v[i], f.v[(i + 1) % k], s[i], s[(i + 1) % k]
			if sa <= 1e-6:
				new.append(a)
			if (sa < -1e-6 and sb > 1e-6) or (sa > 1e-6 and sb < -1e-6):
				p = a + (b - a) * (sa / (sa - sb))
				new.append(p)
				cut.append(p)
		new = _dedupe(new)
		if len(new) >= 3 and _area(new) > 1e-7:
			out.append(Face(np.array(new), f.n, f.d, f.tag, f.key))
	if len(cut) >= 3:
		u, w = _basis(n)
		P = np.array(cut)
		uv = [(p @ u, p @ w) for p in P]
		idx = _hull2d(uv)
		if len(idx) >= 3:
			cap = P[idx]
			if _newell(cap) @ n < 0:
				cap = cap[::-1]
			if _area(cap) > 1e-7:
				out.append(Face(cap, n, d, tag, key))
	return out


def _dedupe(pts):
	out = []
	for p in pts:
		if not out or np.linalg.norm(p - out[-1]) > 1e-6:
			out.append(p)
	if len(out) > 1 and np.linalg.norm(out[0] - out[-1]) <= 1e-6:
		out.pop()
	return out


def polytope(planes, lo, hi):
	faces = box(lo, hi)
	for n, d, tag, key in planes:
		faces = clip(faces, n, d, tag, key)
		if not faces:
			break
	return faces


def inside(planes, p, slack=-1e-4):
	"""p strictly inside every plane (slack < 0 = by that margin)."""
	return all(n @ p - d <= slack for n, d, _, _ in planes)


def volume(faces):
	return sum(_area(f.v) * (f.v[0] @ f.n) for f in faces) / 3.0


def bounds(faces):
	P = np.vstack([f.v for f in faces])
	return P.min(0), P.max(0)


# ---------------------------------------------------------------------------------------------------------- lobes
def rotation(yaw, roll, pitch):
	cy, sy = math.cos(math.radians(yaw)), math.sin(math.radians(yaw))
	cr, sr = math.cos(math.radians(roll)), math.sin(math.radians(roll))
	cp, sp = math.cos(math.radians(pitch)), math.sin(math.radians(pitch))
	Rz = np.array([[cy, -sy, 0], [sy, cy, 0], [0, 0, 1]])
	Rx = np.array([[1, 0, 0], [0, cr, -sr], [0, sr, cr]])
	Ry = np.array([[cp, 0, sp], [0, 1, 0], [-sp, 0, cp]])
	return Rz @ Ry @ Rx


def fibonacci(count, rng):
	k = np.arange(count) + 0.5
	z = 1 - 2 * k / count
	a = math.pi * (1 + 5 ** 0.5) * k
	d = np.stack([np.sqrt(1 - z * z) * np.cos(a), np.sqrt(1 - z * z) * np.sin(a), z], 1)
	d += rng.normal(0, 0.12, d.shape)
	q, _ = np.linalg.qr(rng.normal(size=(3, 3)))        # a random turn: no two rocks share a facet layout
	d = d @ q
	return d / np.linalg.norm(d, axis=1, keepdims=True)


def lobe_planes(spec, rng, li):
	"""Facet planes of one lobe: tangent to its ellipsoid, each pulled in by up to `jitter` of the support; the cleaves cut
	deeper (side walls never face down, so no undercut); the up-cleaves make the flat ledges on top."""
	c = np.asarray(spec["c"], float)
	R = rotation(spec["yaw"], spec["roll"], spec["pitch"])
	S = R @ np.diag(spec["r"])

	def support(n):
		return n @ c + np.linalg.norm(S.T @ n)
	planes = []
	for j, n in enumerate(fibonacci(spec["facets"], rng)):
		planes.append((n, n @ c + (support(n) - n @ c) * (1 - rng.uniform(0.0, spec["jitter"])), "outer", (li, "f", j)))
	for j in range(spec["cleaves"]):
		a = rng.uniform(0, math.tau)
		n = np.array([math.cos(a), math.sin(a), rng.uniform(0.05, 0.45)])
		n /= np.linalg.norm(n)
		h = support(n)
		planes.append((n, n @ c + (h - n @ c) * rng.uniform(0.78, 0.9), "outer", (li, "c", j)))
	for j in range(spec["ups"]):
		a = rng.uniform(0, math.tau)
		lean = rng.uniform(0.15, 0.7)
		n = np.array([math.cos(a) * lean, math.sin(a) * lean, 1.0])
		n /= np.linalg.norm(n)
		h = support(n)
		planes.append((n, n @ c + (h - n @ c) * rng.uniform(0.8, 0.92), "outer", (li, "u", j)))
	return planes


def translate(planes, t):
	return [(n, d + n @ t, tag, key) for n, d, tag, key in planes]


def lod_planes(planes, build, keep):
	"""A lobe with only the share `keep` of its facet planes: the plane with the smallest face goes, the lobe is rebuilt
	(its neighbours grow over the gap) and again, so each step drops the facet that matters least to the outline. Planes
	that make no face are dropped first. The ground cut always stays."""
	faces = build(planes)
	used = {f.key for f in faces}
	planes = [p for p in planes if p[2] != "outer" or p[3] in used]
	if keep >= 1.0:
		return planes
	target = max(12, int(round(sum(1 for p in planes if p[2] == "outer") * keep)))
	while sum(1 for p in planes if p[2] == "outer") > target:
		area = {}
		for f in faces:
			if f.tag == "outer":
				area[f.key] = area.get(f.key, 0.0) + _area(f.v)
		drop = min(area, key=area.get)
		trial = [p for p in planes if p[3] != drop]
		trial_faces = build(trial)
		if any(f.tag == "box" for f in trial_faces):
			break
		planes, faces = trial, trial_faces
		used = {f.key for f in faces}
		planes = [p for p in planes if p[2] != "outer" or p[3] in used]
	return planes


class Rock:
	"""The lobes' planes, seated: footprint centred on the origin, the ground cut `skirt` under z = 0."""

	def __init__(self, specs, seed, skirt):
		rng = np.random.default_rng(seed)
		self.lobes = [lobe_planes(s, rng, i) for i, s in enumerate(specs)]
		self.extent = max(max(s["r"]) + np.abs(s["c"]).max() for s in specs) * 2.5 + 2.0
		self.skirt = skirt
		ground = (np.array([0.0, 0.0, -1.0]), skirt, "ground", ("g",))
		self.lobes = [p + [ground] for p in self.lobes]
		lo, hi = self.whole_bounds()
		t = np.array([-(lo[0] + hi[0]) / 2, -(lo[1] + hi[1]) / 2, 0.0])
		self.lobes = [translate(p, t) for p in self.lobes]

	def lobe_faces(self, planes):
		e = self.extent
		return polytope(planes, (-e, -e, -e), (e, e, e))

	def whole_bounds(self):
		lo, hi = np.full(3, 1e9), np.full(3, -1e9)
		for p in self.lobes:
			faces = self.lobe_faces(p)
			if faces:
				a, b = bounds(faces)
				lo, hi = np.minimum(lo, a), np.maximum(hi, b)
		return lo, hi

	def lod_lobes(self, keep):
		return [lod_planes(p, self.lobe_faces, keep) for p in self.lobes]

	def inside(self, p, lobes=None):
		return any(inside(pl, p) for pl in (lobes or self.lobes))


def union_faces(lobes, faces_per_lobe):
	"""Every lobe's faces, less the ones wholly inside another lobe (never seen)."""
	out = []
	for i, faces in enumerate(faces_per_lobe):
		for f in faces:
			hidden = False
			for j, pl in enumerate(lobes):
				if j != i and all(inside(pl, v, slack=1e-5) for v in f.v):
					hidden = True
					break
			if not hidden:
				out.append(f)
	return out


def whole(rock, keep=1.0):
	lobes = rock.lod_lobes(keep)
	return union_faces(lobes, [rock.lobe_faces(p) for p in lobes])


# ------------------------------------------------------------------------------------------------------ sections
def section_seeds(rng, rock, count, layout, top):
	lo, hi = rock.whole_bounds()
	sx, sy = hi[0] - lo[0], hi[1] - lo[1]
	min_gap = math.sqrt(sx * sy / count) * (0.55 if layout != "layers" else 0.5)
	seeds = []
	if layout == "row":                  # along the vein: evenly, a little jitter
		for k in range(count):
			x = lo[0] + sx * (k + 0.5) / count + rng.uniform(-0.12, 0.12) * sx / count
			for _ in range(400):
				p = np.array([x, rng.uniform(-0.3, 0.3) * sy, rng.uniform(-0.1, 0.35) * top])
				if rock.inside(p):
					seeds.append(p)
					break
		return seeds
	layers = [(0.15, 0.6)] if layout == "ground" else [(0.12, 0.38), (0.6, 0.85)]
	per = [count] if layout == "ground" else [count - count // 2, count // 2]
	for (z0, z1), n in zip(layers, per):
		got, tries = 0, 0
		while got < n and tries < 20000:
			tries += 1
			p = np.array([rng.uniform(lo[0], hi[0]) * 0.8, rng.uniform(lo[1], hi[1]) * 0.8, top * rng.uniform(z0, z1)])
			gap = min_gap * (0.8 if z0 > 0.5 else 1.0)
			if rock.inside(p) and all(np.linalg.norm((p - s) * [1, 1, 0.6]) > gap for s in seeds):
				seeds.append(p)
				got += 1
	return seeds


def sections(rock, seeds):
	cells = []
	for i, s in enumerate(seeds):
		planes = []
		for j, o in enumerate(seeds):
			if i == j:
				continue
			n = (o - s) / np.linalg.norm(o - s)
			planes.append((n, n @ ((s + o) / 2), "cut", ("cut", min(i, j), max(i, j))))
		cells.append(planes)
	out = []
	for planes in cells:
		pieces = []
		for lp in rock.lobes:
			faces = rock.lobe_faces(lp)
			for n, d, tag, key in planes:
				faces = clip(faces, n, d, tag, key)
				if not faces:
					break
			pieces.append(faces)
		out.append(union_faces(rock.lobes, pieces))
	return out


def links_and_grounded(secs):
	grounded, links = [], []
	for i, faces in enumerate(secs):
		lo, _ = bounds(faces)
		if lo[2] < 0.15:
			grounded.append(i)
		walls = {}
		for f in faces:
			if f.tag == "cut":
				j = f.key[2] if f.key[1] == i else f.key[1]
				a = _area(f.v)
				w = walls.setdefault(j, [0.0, np.zeros(3)])
				w[0] += a
				w[1] += f.n * a
		for j, (a, nsum) in sorted(walls.items()):
			if a > 0.08 and nsum[2] / a < -0.35:    # the shared wall faces down from i: i rests on j
				links.append(f"{i}-{j}")
	return grounded, links


# ---------------------------------------------------------------------------------------------------------- paint
def material_of(f):
	"""A pure function of the face's PLANE (normal + distance), so every face on one plane - in the whole skin, its LODs
	and the sections - takes the same material."""
	if f.tag == "cut":
		return MAT_CUT
	if f.tag in ("ground", "box"):
		return MAT_STONE
	p0 = f.n * f.d
	x, y, z = np.array([p0[0] * 0.55 + 31.7]), np.array([p0[1] * 0.55 - 12.3]), np.array([p0[2] * 0.55 + 7.1])
	moss = f.n[2] + 0.5 * (vnoise(x, y, z, 77)[0] - 0.5)
	if moss > _paint["moss"] and f.v[:, 2].mean() > 0.35:
		return MAT_MOSS
	rust = vnoise(x * 2.3, y * 2.3, z * 2.3, 78)[0] + 0.08 * (1 - abs(f.n[2]))
	return MAT_RUST if rust > _paint["rust"] else MAT_STONE


def triangles(faces):
	"""(tris (N,3,3), uv (N,3,2), normal (N,3), material per tri)"""
	T, UV, N, M = [], [], [], []
	for f in faces:
		u, w = _basis(f.n)
		mat = material_of(f)
		for k in range(1, len(f.v) - 1):
			t = np.array([f.v[0], f.v[k], f.v[k + 1]])
			if np.linalg.norm(np.cross(t[1] - t[0], t[2] - t[0])) < 1e-9:
				continue
			T.append(t)
			UV.append(np.stack([t @ u, t @ w], 1) / UV_METERS)
			N.append(f.n)
			M.append(mat)
	return np.array(T), np.array(UV), np.array(N), M


# ---------------------------------------------------------------------------------------------------------- textures
STONE_TONES = np.array([(80, 81, 83), (74, 75, 78), (68, 69, 72), (62, 63, 66)], np.float32)   # grey-dark host rock
STONE_CRACK = np.array((50, 50, 53), np.float32)
RUST_TONES = np.array([(158, 86, 46), (140, 74, 42), (120, 63, 39), (100, 55, 38)], np.float32)
CUT_TONES = np.array([(86, 72, 70), (80, 66, 64), (74, 60, 58), (68, 55, 53)], np.float32)      # fresh break: red-grey
HAEMATITE = np.array([(130, 62, 44), (112, 52, 38)], np.float32)


def value_noise(rng, cells):
	lattice = rng.random((cells, cells)).astype(np.float32)
	coords = np.arange(TEX_SIZE, dtype=np.float32) * cells / TEX_SIZE
	i0 = np.floor(coords).astype(int) % cells
	i1 = (i0 + 1) % cells
	t = coords - np.floor(coords)
	t = t * t * (3 - 2 * t)
	a, b, c, d = lattice[np.ix_(i0, i0)], lattice[np.ix_(i0, i1)], lattice[np.ix_(i1, i0)], lattice[np.ix_(i1, i1)]
	ty, tx = t[:, None], t[None, :]
	return (a * (1 - tx) + b * tx) * (1 - ty) + (c * (1 - tx) + d * tx) * ty


def normalise(x):
	lo, hi = np.percentile(x, [3, 97])
	return np.clip((x - lo) / max(1e-6, hi - lo), 0, 0.999)


def tones(rng, palette, coarse=6, fine=14):
	blotch = normalise(value_noise(rng, coarse) * 0.65 + value_noise(rng, fine) * 0.35)
	return palette[(blotch * len(palette)).astype(int)]


def crack_net(rng, walkers_n=4):
	"""The redwood stone's crack net: a few branching random walks, thin and connected."""
	mask = np.zeros((TEX_SIZE, TEX_SIZE), np.float32)
	walkers = [[rng.random() * TEX_SIZE, rng.random() * TEX_SIZE, rng.random() * 2 * np.pi, 1 + int(rng.random() * 2),
				70 + int(rng.random() * 60)] for _ in range(walkers_n)]
	while walkers:
		x, y, ang, weight, steps = walkers.pop()
		for _ in range(steps):
			ang += (rng.random() - 0.5) * 0.32
			x, y = (x + np.cos(ang)) % TEX_SIZE, (y + np.sin(ang)) % TEX_SIZE
			for ox in range(weight):
				for oy in range(weight):
					mask[int(y + oy) % TEX_SIZE, int(x + ox) % TEX_SIZE] = 1.0
			if rng.random() < 0.012 and len(walkers) < 8:
				walkers.append([x, y, ang + (0.9 if rng.random() < 0.5 else -0.9), 1, 18 + int(rng.random() * 26)])
	return mask


def streaks(rng, count, length=(24, 90), width=(1, 3)):
	"""Iron staining that runs DOWN the rock: vertical runs in the image (the planar UVs put image up = up on a wall),
	strongest at the top and fading down, wavering a pixel now and then. 0..1, tiles."""
	mask = np.zeros((TEX_SIZE, TEX_SIZE), np.float32)
	for _ in range(count):
		x = rng.random() * TEX_SIZE
		y0 = int(rng.random() * TEX_SIZE)
		n = int(rng.uniform(*length))
		w = int(rng.integers(width[0], width[1] + 1))
		for k in range(n):
			if rng.random() < 0.08:
				x += rng.choice((-1, 1))
			s = (1 - k / n) ** 0.7
			row = (y0 + k) % TEX_SIZE
			for o in range(w):
				col = int(x + o) % TEX_SIZE
				mask[row, col] = max(mask[row, col], s)
	return mask


def quantise(mask, levels=(0.25, 0.55, 0.8)):
	"""Hard pixel steps, no dither (the redwood look): 0, 1/3, 2/3, 1."""
	return np.digitize(mask, levels).astype(np.float32) / len(levels)


def make_textures():
	rng = np.random.default_rng(9311)
	stone = tones(rng, STONE_TONES)
	cracks = crack_net(rng)
	stone = stone * (1 - cracks[..., None]) + STONE_CRACK * cracks[..., None]
	rust = tones(rng, RUST_TONES, coarse=5, fine=12)

	# iron_stone: the grey with thin rust runs and a few small stains
	s = quantise(streaks(rng, 22, length=(40, 140), width=(2, 4))) * 0.85
	stain = (normalise(value_noise(rng, 7) * 0.6 + value_noise(rng, 16) * 0.4) > 0.86).astype(np.float32) * 0.7
	m = np.maximum(s, stain)[..., None]
	iron_stone = stone * (1 - m) + rust * m

	# iron_stone_rust: most of it stained, grey showing through in patches, darker runs over the top
	cover = normalise(value_noise(rng, 4) * 0.7 + value_noise(rng, 10) * 0.3)
	m = np.where(cover > 0.3, 1.0, np.where(cover > 0.2, 0.5, 0.0))[..., None]
	iron_rust = stone * (1 - m) + rust * m
	dark = quantise(streaks(rng, 22, length=(30, 120), width=(1, 4)))[..., None] * 0.6
	iron_rust = iron_rust * (1 - dark) + np.array((84, 46, 34), np.float32) * dark
	iron_rust = iron_rust * (1 - cracks[..., None] * 0.6) + STONE_CRACK * cracks[..., None] * 0.6

	# iron_stone_cut: the fresh break inside, red-grey with haematite bands that wander
	cut = tones(rng, CUT_TONES, coarse=7, fine=16)
	yy, xx = np.mgrid[0:TEX_SIZE, 0:TEX_SIZE].astype(np.float32)
	warp = value_noise(rng, 4) * 2.0 + value_noise(rng, 9) * 0.6
	phase = (xx + yy) / TEX_SIZE * 2 * np.pi * 3 + warp * np.pi       # three diagonal bands across the tile: tiles
	band = np.sin(phase)
	cut = np.where((band > 0.55)[..., None], HAEMATITE[0], cut)
	cut = np.where(((band > 0.3) & (band <= 0.55))[..., None], HAEMATITE[1], cut)

	out = {MAT_STONE: iron_stone, MAT_RUST: iron_rust, MAT_CUT: cut}
	d = os.path.join(ASSETS, *MAT_DIR.split("/"))
	os.makedirs(d, exist_ok=True)
	for name, rgb in out.items():
		Image.fromarray(np.clip(rgb, 0, 255).astype(np.uint8)).save(os.path.join(d, name + ".png"))
		with open(os.path.join(d, name + ".vmat"), "w", encoding="utf-8", newline="\n") as f:
			f.write(f"""// Redwood iron ore stone ({SOURCE}): 256 px point-filtered, faceted, tiled x1 -
// the rock UVs are authored at 2 m per tile = 128 texels / m, like the redwood slabs.
Layer0
{{
	shader "shaders/pixel_lit.shader"

	PixelRoughness "0.900"
	PixelFlatShading "1.000"
	PixelTexCoordScale "[1.000 1.000]"
	TextureColor "{MAT_DIR}/{name}.png"
}}
""")
	moss = np.asarray(Image.open(os.path.join(d, MAT_MOSS + ".png")).convert("RGB"), np.float32)
	return {**out, MAT_MOSS: moss}


# ---------------------------------------------------------------------------------------------------------- writers
def write_obj(path, tris, uv, normals, mats, name):
	lines = [f"# {name} - {SOURCE} (metres authored Z-up, written Y-up)", f"o {name}", "s off"]
	verts, uvs, nrm, faces = [], [], [], []
	vi = 1
	for mat in MATERIALS:
		idx = [i for i, m in enumerate(mats) if m == mat]
		if not idx:
			continue
		faces.append(f"usemtl {mat}")
		for i in idx:
			for k in range(3):
				p = tris[i, k]
				verts.append(f"v {p[0]:.5f} {p[2]:.5f} {-p[1]:.5f}")
				uvs.append(f"vt {uv[i, k, 0]:.5f} {uv[i, k, 1]:.5f}")
			n = normals[i]
			nrm.append(f"vn {n[0]:.4f} {n[2]:.4f} {-n[1]:.4f}")
			ni = len(nrm)
			faces.append(f"f {vi}/{vi}/{ni} {vi + 1}/{vi + 1}/{ni} {vi + 2}/{vi + 2}/{ni}")
			vi += 3
	with open(path, "w", newline="\n") as f:
		f.write("\n".join(lines + verts + uvs + nrm + faces) + "\n")


def write_vmdl(rel_vmdl, meshes, physics, note):
	"""meshes = [(mesh name, obj rel path), ...] lod0 first. physics: "mesh" (static section collider), "hull" (bits) or None."""
	remaps = "".join(f"""							{{
								from = "{m}"
								to = "{MAT_DIR}/{m}.vmat"
							}},
							{{
								from = "{m}.vmat"
								to = "{MAT_DIR}/{m}.vmat"
							}},
""" for m in MATERIALS)
	if physics == "mesh":
		phys = """			{
				_class = "PhysicsShapeList"
				children =
				[
					{
						_class = "PhysicsMeshFromRender"
						parent_bone = ""
						surface_prop = "rock"
						collision_tags = "solid"
					},
				]
			},
"""
	elif physics == "hull":
		phys = """			{
				_class = "PhysicsShapeList"
				children =
				[
					{
						_class = "PhysicsHullFromRender"
						parent_bone = ""
						surface_prop = "rock"
						collision_tags = "solid"
						faceMergeAngle = 10.0
						maxHullVertices = 32
						hull_mode = "SingleHull"
					},
				]
			},
"""
	else:
		phys = ""
	renders = "".join(f"""					{{
						_class = "RenderMeshFile"
						name = "{mesh}"
						filename = "{obj}"
						import_translation = [ 0.0, 0.0, 0.0 ]
						import_rotation = [ 0.0, 0.0, 0.0 ]
						import_scale = {IMPORT_SCALE}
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
""" for mesh, obj in meshes)
	lod = ""
	if len(meshes) > 1:
		groups = "".join(f"""					{{
						_class = "LODGroup"
						switch_threshold = {LOD_THRESHOLDS[k]:.1f}
						meshes = [ "{m}" ]
					}},
""" for k, (m, _) in enumerate(meshes))
		lod = f"""			{{
				_class = "LODGroupList"
				children =
				[
{groups}				]
			}},
"""
	text = f"""<!-- kv3 encoding:text:version{{e21c7f3c-8a33-41c5-9977-a76d3a32aa0d}} format:modeldoc30:version{{8c2d7a91-9c42-4bf0-883a-5a3b1762d4f1}} -->
// {note} - {SOURCE}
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
{remaps}						]
						use_global_default = false
						global_default_material = "{MAT_DIR}/{MAT_STONE}.vmat"
					}},
				]
			}},
{phys}			{{
				_class = "RenderMeshList"
				children =
				[
{renders}				]
			}},
{lod}		]
		model_archetype = ""
		primary_associated_entity = ""
		anim_graph_name = ""
		base_model_name = ""
	}}
}}
"""
	with open(os.path.join(ASSETS, *rel_vmdl.split("/")), "w", encoding="utf-8", newline="\n") as f:
		f.write(text)


def write_mesh(name, faces):
	"""<name>.obj in ROCK_DIR; returns (mesh name, obj rel path, triangle count)."""
	tris, uv, nrm, mats = triangles(faces)
	rel = f"{ROCK_DIR}/{name}.obj"
	write_obj(os.path.join(ASSETS, *rel.split("/")), tris, uv, nrm, mats, name)
	return name, rel, len(tris)


def guid(*parts):
	return str(uuid.uuid5(uuid.NAMESPACE_URL, "survivalgame2026/" + "/".join(parts)))


def renderer_json(key, model, enabled=True):
	return {
		"__type": "Sandbox.ModelRenderer", "__guid": guid(key, "renderer"), "__enabled": enabled, "Flags": 0,
		"BodyGroups": 18446744073709551615, "CreateAttachments": False, "LodOverride": None, "MaterialGroup": None,
		"MaterialOverride": None, "Materials": None, "Model": model,
		"RenderOptions": {"GameLayer": True, "OverlayLayer": False, "BloomLayer": False, "AfterUILayer": False},
		"RenderType": "On", "Tint": "1,1,1,1",
	}


def collider_json(key, model):
	return {
		"__type": "Sandbox.ModelCollider", "__guid": guid(key, "collider"), "__enabled": True, "Flags": 0,
		"ColliderFlags": 0, "Elasticity": None, "Friction": None, "IsTrigger": False, "Model": model,
		"RollingResistance": None, "Static": True, "Surface": None, "SurfaceVelocity": "0,0,0",
	}


def write_prefab(name, family, section_models, grounded, links, bit_models, whole_model):
	"""Root [MineableRock (+ the whole skin's renderer)], children section0..N [renderer + static collider], tagged
	rock_section; with a whole skin the section renderers start switched off (MineableRock swaps at the first break)."""
	t = TUNING[family]
	rel = f"{PREFAB_DIR}/{name}.prefab"
	mine = {
		"__type": "Survival.MineableRock", "__guid": guid(rel, "mineable"), "__enabled": True, "Flags": 0,
		"HitsPerSection": t["HitsPerSection"], "RequireMineTool": True,
		"GroundedSections": grounded, "SectionLinks": links,
		"StoneResourceId": ORE_ID, "StoneMin": t["StoneMin"], "StoneMax": t["StoneMax"],
		"CollapseStoneMin": t["CollapseStoneMin"], "CollapseStoneMax": t["CollapseStoneMax"],
		"PieceModels": [], "BitModels": bit_models, "ChipModels": CHIP_MODELS,
		"BitsPerSection": t["BitsPerSection"], "BitScale": t["BitScale"], "DebrisLifetimeSeconds": t["DebrisLifetimeSeconds"],
		"DebrisScatterMeters": t["DebrisScatterMeters"], "LogMining": False,
	}
	components = [mine]
	if whole_model:
		components.append(renderer_json(rel + "/whole", whole_model))
	children = []
	for k, model in enumerate(section_models):
		key = f"{rel}/section{k}"
		children.append({
			"__guid": guid(key), "__version": 2, "Flags": 0, "Name": f"section{k}", "Position": "0,0,0",
			"Rotation": "0,0,0,1", "Scale": "1,1,1", "Tags": "rock_section", "Enabled": True, "NetworkMode": 2,
			"NetworkFlags": 0, "NetworkOrphaned": 0, "NetworkTransmit": True, "OwnerTransfer": 1,
			"Components": [renderer_json(key, model, enabled=not whole_model), collider_json(key, model)], "Children": [],
		})
	root = {
		"__guid": guid(rel), "__version": 2, "Flags": 0, "Name": name, "Position": "0,0,0", "Rotation": "0,0,0,1",
		"Scale": "1,1,1", "Tags": "", "Enabled": True, "NetworkMode": 2, "NetworkFlags": 0, "NetworkOrphaned": 0,
		"NetworkTransmit": True, "OwnerTransfer": 1, "Components": components, "Children": children,
		"__properties": {"NetworkInterpolation": True, "TimeScale": 1, "WantsSystemScene": True, "Metadata": {}},
		"__variables": [],
	}
	doc = {"RootObject": root, "ResourceVersion": 2, "ShowInMenu": False, "MenuPath": None, "MenuIcon": None,
		   "DontBreakAsTemplate": False, "__references": [], "__version": 2}
	path = os.path.join(ASSETS, *rel.split("/"))
	os.makedirs(os.path.dirname(path), exist_ok=True)
	with open(path, "w", encoding="utf-8", newline="\n") as f:
		json.dump(doc, f, indent=2)


# ---------------------------------------------------------------------------------------------------------- preview
def render(groups, textures, size=(520, 400), azimuth=35.0, elevation=24.0):
	"""A flat-shaded orthographic view (painter's order) of [(faces, offset)], each triangle the mean colour of its
	material's texture under a sun; a 1.8 m red post for scale. For checking only."""
	tint = {m: textures[m].reshape(-1, 3).mean(0) for m in textures}
	az, el = math.radians(azimuth), math.radians(elevation)
	view = np.array([math.cos(az) * math.cos(el), math.sin(az) * math.cos(el), math.sin(el)])
	right = np.cross([0, 0, 1.0], view)
	right /= np.linalg.norm(right)
	up = np.cross(view, right)
	sun = np.array([0.4, -0.5, 0.75])
	sun /= np.linalg.norm(sun)
	items = []
	for faces, off in groups:
		tris, _, nrm, mats = triangles(faces)
		for t, n, m in zip(tris, nrm, mats):
			if n @ view <= 0:
				continue
			items.append((t + off, n, tint[m]))
	lo, hi = bounds([f for g, _ in groups for f in g])
	post = (np.array([hi[0] + 0.6, lo[1], 0.0]))
	for k in range(4):                        # the scale post as four quads
		a = k * math.pi / 2
		d0 = np.array([math.cos(a), math.sin(a), 0]) * 0.15
		d1 = np.array([math.cos(a + math.pi / 2), math.sin(a + math.pi / 2), 0]) * 0.15
		n = (d0 + d1) / np.linalg.norm(d0 + d1)
		if n @ view > 0:
			q = [post + d0, post + d1, post + d1 + [0, 0, 1.8], post + d0 + [0, 0, 1.8]]
			items.append((np.array(q), n, np.array([170.0, 50, 40])))
	P = np.vstack([np.asarray(i[0]) for i in items])
	sx, sy = P @ right, P @ up
	scale = min((size[0] - 40) / (sx.max() - sx.min() + 1e-6), (size[1] - 40) / (sy.max() - sy.min() + 1e-6))
	img = Image.new("RGB", size, (148, 170, 196))
	dr = ImageDraw.Draw(img)
	gz = -0.0
	ground = [np.array(p) for p in ([lo[0] - 3, lo[1] - 3, gz], [hi[0] + 3, lo[1] - 3, gz], [hi[0] + 3, hi[1] + 3, gz], [lo[0] - 3, hi[1] + 3, gz])]
	items.insert(0, (np.array(ground), np.array([0, 0, 1.0]), np.array([60.0, 44, 30])))
	items[1:] = sorted(items[1:], key=lambda it: np.asarray(it[0]).mean(0) @ view)
	cx, cy = (sx.max() + sx.min()) / 2, (sy.max() + sy.min()) / 2
	for pts, n, col in items:
		pts = np.asarray(pts)
		light = 0.45 + 0.75 * max(0.0, float(n @ sun))
		c = tuple(int(v) for v in np.clip(col * light, 0, 255))
		xy = [((p @ right - cx) * scale + size[0] / 2, size[1] / 2 - (p @ up - cy) * scale) for p in pts]
		dr.polygon(xy, fill=c, outline=tuple(int(v * 0.8) for v in c))
	return img


def sheet(images, cols, labels):
	w, h = images[0].size
	rows = (len(images) + cols - 1) // cols
	out = Image.new("RGB", (w * cols, (h + 18) * rows), (30, 30, 30))
	d = ImageDraw.Draw(out)
	for i, (im, lab) in enumerate(zip(images, labels)):
		x, y = (i % cols) * w, (i // cols) * (h + 18)
		out.paste(im, (x, y + 18))
		d.text((x + 6, y + 3), lab, fill=(230, 230, 230))
	return out


# ---------------------------------------------------------------------------------------------------------- build
def build_bits(report, previews):
	models = []
	for i, (seed, size) in enumerate(BITS, 1):
		name = f"iron_rock_bit{i}_{VERSION}"
		rng = np.random.default_rng(seed)
		spec = lobe((0, 0, 0), tuple(s / 2 for s in size), facets=14, jitter=0.2, cleaves=1, ups=0)
		planes = lobe_planes(spec, rng, 0)
		faces = polytope(planes, (-2, -2, -2), (2, 2, 2))
		faces = [Face(f.v, f.n, f.d, "cut", f.key) for f in faces]     # a bit is the broken inside: haematite all over
		mesh, obj, tris = write_mesh(name, faces)
		write_vmdl(f"{ROCK_DIR}/{name}.vmdl", [(mesh, obj)], "hull", "ore bit a mined iron rock section bursts into")
		lo, hi = bounds(faces)
		report.append(f"{name}: {tris} tris, {hi[0] - lo[0]:.2f} x {hi[1] - lo[1]:.2f} x {hi[2] - lo[2]:.2f} m")
		models.append(f"{ROCK_DIR}/{name}.vmdl")
		previews.append((f"{name}", [(faces, np.zeros(3))]))
	return models


def build_rock(spec, bit_models, report, previews):
	global _paint
	name, family, seed, skirt, count, layout, lobes = spec
	name = f"{name}_{VERSION}"
	_paint = PAINT[family]
	rock = Rock(lobes, seed, skirt)
	skin = [whole(rock, k) for k in LOD_KEEP]
	lo, hi = bounds(skin[0])
	top = hi[2]
	written = []
	for attempt in range(40):
		rng = np.random.default_rng(seed * 31 + attempt)
		seeds = section_seeds(rng, rock, count, layout, top)
		if len(seeds) != count:
			continue
		secs = sections(rock, seeds) if count > 1 else [skin[0]]
		vols = [volume(s) for s in secs]
		if all(s for s in secs) and min(vols) > 0.25 * (sum(vols) / len(vols)):
			break
	else:
		raise RuntimeError(f"{name}: could not section cleanly")
	grounded, links = links_and_grounded(secs)
	# a section that neither reaches the ground nor rests on one would collapse at the first hit anywhere
	resting = {int(l.split("-")[0]) for l in links}
	floating = [i for i in range(len(secs)) if i not in grounded and i not in resting]
	if floating:
		print(f"[iron_rocks] WARNING {name}: sections {floating} neither grounded nor resting on another")
	section_models, sec_tris = [], []
	for k, faces in enumerate(secs):
		mesh, obj, tris = write_mesh(f"{name}_s{k}", faces)
		written.append(obj)
		sec_tris.append(tris)
		write_vmdl(f"{ROCK_DIR}/{name}_s{k}.vmdl", [(mesh, obj)], "mesh", f"{name} section {k}")
		section_models.append(f"{ROCK_DIR}/{name}_s{k}.vmdl")
	whole_model = None
	skin_tris = []
	if count > 1:
		meshes = []
		for j, faces in enumerate(skin):
			mesh, obj, tris = write_mesh(f"{name}_lod{j}", faces)
			written.append(obj)
			meshes.append((mesh, obj))
			skin_tris.append(tris)
		whole_model = f"{ROCK_DIR}/{name}.vmdl"
		write_vmdl(whole_model, meshes, None, f"{name} whole skin (drawn while no section is broken)")
	write_prefab(name, family, section_models, grounded, links, bit_models, whole_model)
	box_faces = sum(1 for f in skin[-1] if f.tag == "box")
	if box_faces:
		print(f"[iron_rocks] WARNING {name}: lod{len(skin) - 1} kept too few planes ({box_faces} box faces)")
	height = hi[2] - lo[2]
	report.append(f"{name}: {hi[0] - lo[0]:.1f} x {hi[1] - lo[1]:.1f} m, {top:.2f} m above the ground line ({top / height:.0%} of "
				  f"{height:.2f} m), {count} sections tris {sec_tris} = {sum(sec_tris)}, whole skin lods {skin_tris or '-'}, "
				  f"grounded {grounded}, links {links}")
	centre = np.array([(lo[0] + hi[0]) / 2, (lo[1] + hi[1]) / 2, 0.0])
	exploded = []
	for faces in secs:
		a, b = bounds(faces)
		d = (a + b) / 2 - centre
		d[2] *= 0.6
		exploded.append((faces, d / max(np.linalg.norm(d), 1e-6) * min(1.2, 0.25 * (hi[0] - lo[0])) if np.linalg.norm(d) > 1e-4 else np.zeros(3)))
	previews.append((f"{name}", [(skin[0], np.zeros(3))]))
	previews.append((f"{name} sections", exploded))
	previews.append((f"{name} lod{len(skin) - 1}", [(skin[-1], np.zeros(3))]))
	return written


def main(preview_dir=None):
	os.makedirs(os.path.join(ASSETS, *ROCK_DIR.split("/")), exist_ok=True)
	textures = make_textures()
	report, previews, written = [], [], []
	bit_models = build_bits(report, previews)
	written += [m[:-5] + ".obj" for m in bit_models]
	for spec in BOULDERS:
		written += build_rock(spec, bit_models, report, previews)
	print("[iron_rocks] ---")
	for line in report:
		print("[iron_rocks]", line)
	if preview_dir:
		os.makedirs(preview_dir, exist_ok=True)
		imgs, labels = [], []
		for label, groups in previews:
			imgs.append(render(groups, textures))
			labels.append(label)
		sheet(imgs, 3, labels).save(os.path.join(preview_dir, "iron_rocks.png"))
		print(f"[iron_rocks] preview {os.path.join(preview_dir, 'iron_rocks.png')}")
	sys.path.insert(0, os.path.join(ROOT, "Tools"))
	from write_blends import write_blends
	write_blends([f"Assets/{w}" for w in written], SOURCE)


if __name__ == "__main__":
	args = sys.argv[1:]
	main(args[args.index("--preview") + 1] if "--preview" in args else None)
