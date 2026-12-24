"""Low-poly American badger: skinned model, state + rest clips, coat at 256 texels per metre, pixel_lit vmat, vmdl.

    "C:/Program Files/Blender Foundation/Blender 5.1/blender.exe" -b --python "Blender/scripts/create_badger.py"
    ... --python "Blender/scripts/create_badger.py" -- check        build + bake, print the foot / IK report, write nothing
    ... --python "Blender/scripts/create_badger.py" -- render <dir> also render preview PNGs and per-clip frame folders

badger_v2 (2026-12-24) rebuilds the 2026-11-08 badger on the four-sided-face pipeline of the bear / lynx / fox (Mark:
"all the animals in clover hills need work too ... model them against those sample images"). Clover Hills' other
animals are North American (whitetail, red fox, jackrabbit, coyote), so it is now the American badger of the photos
rather than the European one with the black and white striped face.

Writes
  Assets/models/entities/badger_v2.fbx                     skinned mesh (badger_lod0..3) + armature, bind pose
  Assets/models/entities/animations/badger_v2@<clip>.fbx   one clip each (armature only)
  Assets/models/entities/badger_v2.vmdl                    ScaleAndMirror 0.4 (Blender metres -> 40 u/m), LODs 0/400/800/1200
  Assets/materials/entities/badger_v2.png + .vmat          coat strokes, point filtered; 256 texels per metre
  Blender/blenderprojects/entities/badger.blend

Scale (Mark 2026-11-08: "about the same size as the fox model"): nose to tail tip 1.0 m, back 0.30 m high, 0.40 m
across the shaggy fur skirt - low, flat and very wide.
Frame: Blender -Y = badger forward (engine +X), Blender +X = its left (engine +Y), Z up, origin on the ground.

Look (photos of Taxidea taxus): a flat wide body in a grizzled silver-grey and buff coat with long guard hair hanging
in a skirt over the short legs, black feet with long fore claws, a flat triangular head with a white stripe from the
nose back over the crown onto the shoulders, white cheeks, black "badges" between the eye and the small low ears.

Rig: root -> pelvis -> spine -> neck -> head -> ear_L / ear_R; pelvis -> tail -> tail2, hind legs; spine -> front legs.

Clips (SkinnedModelRenderer.Sequence.Name, played by AnimalBrain.Animation.cs), 30 fps:
  idle walk (rolling 4-beat waddle 1.1 m/s) run (bound 6 m/s) sneak graze (rooting) bite alert (flattens, head up,
  hissing) hurt death, and the long rests from animal_behaviors.json: dig (digs hard with both fore paws, rump up,
  flinging dirt back) and scratch (sits back on its rump and scratches its flank with a hind foot).
"""
import bpy, bmesh, math, os, sys
import numpy as np
from mathutils import Vector, Quaternion

sys.dont_write_bytecode = True    # importing create_deer must not leave a __pycache__ entry
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import blend_beside  # every FBX gets an editable .blend of the same name beside it
import create_deer as cd  # noqa: E402
from create_deer import (Builder, Poser, euler_q, gait_foot, pulse, smoothstep, section, sym_jitter, mirror_part,  # noqa: E402
						 value_noise3, tube, X, Y, Z)
import quad_animal as qa  # noqa: E402

from quad_animal import pack_tight  # noqa: E402

ROOT = cd.ROOT
MODEL_DIR = cd.MODEL_DIR
ANIM_DIR = cd.ANIM_DIR
MAT_DIR = cd.MAT_DIR
BLEND = os.path.join(ROOT, "Blender", "blenderprojects", "entities", "badger.blend")
NAME = "badger_v2"   # v2 = the American badger rebuild (2026-12-24; the "badger" v1 files deleted); the next is badger_v3
RIG = "badger"
FPS = cd.FPS
SEED = 41
TEXELS_PER_METRE = 256.0

TRUNK, LEG_FR, LEG_FL, LEG_HR, LEG_HL, TAIL, EAR_R, EAR_L, EYE, TUFT, CLAW = range(11)
LEG_PARTS = (LEG_FR, LEG_FL, LEG_HR, LEG_HL)
LEG_OF_PART = {LEG_FR: "FR", LEG_FL: "FL", LEG_HR: "HR", LEG_HL: "HL"}

# ------------------------------------------------------------------------------------------ proportions
# Trunk + head loft, rump -> nose: (y, z, tilt deg, half-width, half-height up, half-height down). Flat and wide, no
# visible neck, the head a flat wedge, broad across the cheeks, tapering to the snout.
TRUNK_RINGS = [
	(0.330, 0.200, -28, 0.050, 0.050, 0.050),
	(0.305, 0.206, -10, 0.132, 0.085, 0.105),
	(0.240, 0.200, 0, 0.180, 0.098, 0.124),
	(0.130, 0.196, 0, 0.192, 0.100, 0.128),
	(0.010, 0.194, 0, 0.196, 0.100, 0.128),
	(-0.110, 0.196, 2, 0.186, 0.098, 0.124),
	(-0.200, 0.200, 4, 0.160, 0.092, 0.112),
	(-0.270, 0.200, 4, 0.128, 0.082, 0.095),
	(-0.315, 0.200, 2, 0.112, 0.072, 0.078),
	(-0.355, 0.196, 0, 0.104, 0.064, 0.064),
	(-0.395, 0.188, -4, 0.082, 0.054, 0.050),
	(-0.430, 0.177, -7, 0.053, 0.040, 0.036),
	(-0.458, 0.167, -9, 0.031, 0.027, 0.025),
	(-0.478, 0.161, -10, 0.017, 0.016, 0.015),
]
KEY_RINGS_LOW = (0, 1, 2, 4, 6, 7, 9, 10, 11, 13)
NOSE_TIP = Vector((0.0, -0.490, 0.158))
RUMP_TIP = Vector((0.0, 0.342, 0.200))
TRUNK_CORNERS = {0: 14, 1: 12, 2: 10, 3: 8}
LEG_CORNERS = {0: 8, 1: 6, 2: 6, 3: 4}

# Right legs (x < 0); the left ones are mirrored. (x, y, z, half-width, half-depth front, half-depth back)
FRONT_LEG = [
	(-0.128, -0.196, 0.170, 0.054, 0.062, 0.062),
	(-0.134, -0.206, 0.120, 0.050, 0.054, 0.050),
	(-0.138, -0.214, 0.080, 0.037, 0.039, 0.035),
	(-0.140, -0.218, 0.050, 0.034, 0.035, 0.031),
	(-0.141, -0.222, 0.024, 0.037, 0.041, 0.031),
	(-0.141, -0.230, 0.010, 0.041, 0.051, 0.031),
	(-0.141, -0.232, 0.000, 0.041, 0.053, 0.029),
]
HIND_LEG = [
	(-0.124, 0.235, 0.170, 0.060, 0.074, 0.076),
	(-0.132, 0.228, 0.120, 0.053, 0.059, 0.059),
	(-0.137, 0.250, 0.080, 0.035, 0.037, 0.041),
	(-0.139, 0.262, 0.050, 0.031, 0.033, 0.033),
	(-0.140, 0.250, 0.024, 0.033, 0.039, 0.031),
	(-0.140, 0.236, 0.010, 0.037, 0.047, 0.031),
	(-0.140, 0.232, 0.000, 0.037, 0.049, 0.029),
]

BONES = {
	"root": ((0, 0, 0), (0, -0.20, 0), None),
	"pelvis": ((0, 0.290, 0.200), (0, 0.010, 0.194), "root"),
	"spine": ((0, 0.010, 0.194), (0, -0.205, 0.200), "pelvis"),
	"neck": ((0, -0.205, 0.200), (0, -0.285, 0.204), "spine"),
	"head": ((0, -0.285, 0.204), NOSE_TIP.to_tuple(), "neck"),
	"ear_L": ((0.080, -0.305, 0.242), (0.101, -0.300, 0.280), "head"),
	"ear_R": ((-0.080, -0.305, 0.242), (-0.101, -0.300, 0.280), "head"),
	"tail": ((0, 0.318, 0.218), (0, 0.400, 0.202), "pelvis"),
	"tail2": ((0, 0.400, 0.202), (0, 0.478, 0.182), "tail"),
	"leg_upper_FR": ((-0.132, -0.200, 0.190), (-0.140, -0.218, 0.050), "spine"),
	"leg_lower_FR": ((-0.140, -0.218, 0.050), (-0.141, -0.232, 0.0), "leg_upper_FR"),
	"leg_upper_FL": ((0.132, -0.200, 0.190), (0.140, -0.218, 0.050), "spine"),
	"leg_lower_FL": ((0.140, -0.218, 0.050), (0.141, -0.232, 0.0), "leg_upper_FL"),
	"leg_upper_HR": ((-0.130, 0.232, 0.190), (-0.139, 0.262, 0.050), "pelvis"),
	"leg_lower_HR": ((-0.139, 0.262, 0.050), (-0.140, 0.232, 0.0), "leg_upper_HR"),
	"leg_upper_HL": ((0.130, 0.232, 0.190), (0.139, 0.262, 0.050), "pelvis"),
	"leg_lower_HL": ((0.139, 0.262, 0.050), (0.140, 0.232, 0.0), "leg_upper_HL"),
}
LEGS = {
	"FR": ("leg_upper_FR", "leg_lower_FR", 1.0, "spine"),
	"FL": ("leg_upper_FL", "leg_lower_FL", 1.0, "spine"),
	"HR": ("leg_upper_HR", "leg_lower_HR", -1.0, "pelvis"),
	"HL": ("leg_upper_HL", "leg_lower_HL", -1.0, "pelvis"),
}
EYE_Y = -0.372
EYE_ANGLE = 42.0
# Short bushy tail: (point, radius) along the tail bones.
TAIL_PATH = [((0, 0.318, 0.218), 0.030), ((0, 0.352, 0.214), 0.040), ((0, 0.400, 0.202), 0.043), ((0, 0.445, 0.190), 0.035),
			 ((0, 0.482, 0.180), 0.012)]

# ------------------------------------------------------------------------------------------ palette (sRGB 0..255)
C_GRIZ_DARK = (92, 86, 76)
C_GRIZ = (146, 138, 122)
C_GRIZ_LIGHT = (198, 192, 176)
C_BUFF = (176, 152, 116)
C_BUFF_DARK = (128, 108, 82)
C_BELLY = (188, 170, 138)
C_BLACK = (32, 28, 26)
C_BLACK_SOFT = (56, 48, 42)
C_FACE_DARK = (66, 56, 48)
C_WHITE = (226, 222, 212)
C_WHITE_SHADE = (196, 192, 182)
C_NOSE = (22, 19, 18)
C_EYE = (14, 12, 11)
C_CLAW = (204, 192, 166)
C_COAT = C_GRIZ


# ------------------------------------------------------------------------------------------ geometry
def trunk_frame(y):
	"""Interpolated trunk ring at y: (centre z, half-width, half-height up, half-height down, tilt deg)."""
	rings = sorted(TRUNK_RINGS, key=lambda r: r[0])
	if y <= rings[0][0]:
		r = rings[0]
		return r[1], r[3], r[4], r[5], r[2]
	for a, b in zip(rings, rings[1:]):
		if a[0] <= y <= b[0]:
			t = (y - a[0]) / (b[0] - a[0])
			t = t * t * (3 - 2 * t)
			return tuple(a[i] + (b[i] - a[i]) * t for i in (1, 3, 4, 5, 2))
	r = rings[-1]
	return r[1], r[3], r[4], r[5], r[2]


def body_point(y, ang):
	"""Point on the trunk surface at y and section angle ang (90 = top, 0 = left, -90 = belly) + outward direction."""
	zc, hw, hu, hd, _ = trunk_frame(y)
	r = math.radians(ang)
	ca, sa = math.cos(r), math.sin(r)
	x = hw * math.copysign(abs(ca) ** 0.8, ca)
	v = (hu if sa > 0 else hd) * math.copysign(abs(sa) ** 0.9, sa)
	p = Vector((x, y, zc + v))
	n = Vector((ca / max(hw, 1e-3), 0.0, sa / max(hu if sa > 0 else hd, 1e-3))).normalized()
	return p, n


def build_trunk(b, rng, lod):
	angles = qa.ring_angles(TRUNK_CORNERS[lod])
	src = TRUNK_RINGS if lod <= 1 else [TRUNK_RINGS[i] for i in KEY_RINGS_LOW]
	rings = []
	for i, (y, z, tilt, hw, hu, hd) in enumerate(src):
		t = math.radians(tilt)
		up = Vector((0, math.sin(t), math.cos(t)))
		jit = sym_jitter(rng, angles, 0.03 if 0 < i < len(src) - 1 else 0.0)
		rings.append(section(Vector((0, y, z)), X, up, hw, hu, hd, angles, jit))
	r0 = section(Vector((0, src[0][0] + 0.012, src[0][1] + 0.002)), X, Vector((0, -0.5, 0.87)), src[0][3] * 0.5,
				 src[0][4] * 0.5, src[0][5] * 0.5, angles, [0.0] * len(angles))
	r1 = section(NOSE_TIP, X, Vector((0, -0.15, 0.99)), src[-1][3] * 0.8, src[-1][4] * 0.8, src[-1][5] * 0.8,
				 angles, [0.0] * len(angles))
	qa.loft_quads(b, [r0] + rings + [r1], TRUNK)


def build_leg(b, rng, spec, part, lod):
	angles = qa.ring_angles(LEG_CORNERS[lod])
	spec = spec if lod <= 1 else [spec[i] for i in (0, 1, 2, 3, 5, 6)]
	pts = [Vector(s[:3]) for s in spec]
	rings = []
	for i, s in enumerate(spec):
		a = pts[max(0, i - 1)]
		c = pts[min(len(pts) - 1, i + 1)]
		d = (c - a).normalized()
		fwd = Vector((0, -1, 0))
		fwd = (fwd - d * fwd.dot(d)).normalized()
		out = Vector((-1, 0, 0))
		out = (out - d * out.dot(d) - fwd * out.dot(fwd)).normalized()
		jit = [rng.uniform(-0.04, 0.04) for _ in angles] if 0 < i < len(spec) - 1 else [0.0] * len(angles)
		ring = []
		for a_deg, j in zip(angles, jit):
			r = math.radians(a_deg)
			ca, sa = math.cos(r), math.sin(r)
			x = s[3] * math.copysign(abs(ca) ** 0.95, ca)
			v = (s[4] if sa > 0 else s[5]) * math.copysign(abs(sa) ** 0.95, sa)
			ring.append(pts[i] + out * (x * (1 + j)) + fwd * (v * (1 + j)))
		rings.append(ring)
	qa.loft_quads(b, rings, part, cap0=False, cap1=True)


def build_tail(b, rng, lod=0):
	"""Short bushy tail: a stubby loft with clumps along it."""
	pts = [Vector(p) for p, _ in TAIL_PATH]
	angles = qa.ring_angles(8 if lod <= 1 else 6)
	rings = []
	for i, (p, r) in enumerate(TAIL_PATH):
		a = pts[max(0, i - 1)]
		c = pts[min(len(pts) - 1, i + 1)]
		d = (c - a).normalized()
		up = (Z - d * Z.dot(d)).normalized()
		jit = [rng.uniform(-0.06, 0.06) for _ in angles] if 0 < i < len(pts) - 1 else [0.0] * len(angles)
		rings.append(section(pts[i], X, up, r, r * 0.95, r * 0.85, angles, jit, ex=0.9))
	qa.loft_quads(b, rings, TAIL, cap0=False, cap1=True)
	if lod <= 1:
		for i in range(1, len(pts) - 1):
			p, r = pts[i], TAIL_PATH[i][1]
			d = (pts[i + 1] - pts[i - 1]).normalized()
			for ang in (60, 0, -60, 120, 180, -120):
				aa = math.radians(ang)
				n = (X * math.cos(aa) + Z * math.sin(aa)).normalized()
				qa.tuft(b, p + n * r * 0.85, n, d + n * 0.35, r * 0.35, r * 0.8, TAIL, rng=rng)


def build_ear(b, side, part, lod):
	"""Small rounded ear set low on the side of the flat head: a shallow cupped shell, wide, with a round top."""
	h, t, _ = BONES["ear_L" if side > 0 else "ear_R"]
	base, tip = Vector(h), Vector(t)
	ax = (tip - base).normalized()
	fwd = Vector((0.45 * side, -1.0, 0.0))
	fwd = (fwd - ax * fwd.dot(ax)).normalized()
	wid = ax.cross(fwd).normalized()
	L = (tip - base).length
	rows = [(-0.15, 0.024, 0.012, 0.012, 0.0), (0.35, 0.027, 0.006, 0.010, 0.006), (0.80, 0.020, 0.004, 0.007, 0.004),
			(1.00, 0.010, 0.003, 0.004, 0.0)]
	if lod >= 2:
		rows = [rows[0], rows[2], rows[3]]
	corners = 8
	rings = []
	for hf, hw, df, db, dish in rows:
		c = base + ax * (L * hf)
		ring = []
		for i in range(corners):
			a = 2 * math.pi * i / corners
			ca, sa = math.cos(a), math.sin(a)
			pt = c + wid * (ca * hw) + fwd * (sa * (df if sa > 0 else db))
			if sa > 0.5:
				pt -= fwd * dish
			ring.append(pt)
		rings.append(ring)
	vs = [[b.bm.verts.new(p) for p in r] for r in rings]
	for a, c in zip(vs, vs[1:]):
		for i in range(corners):
			quad = (a[i], a[(i + 1) % corners], c[(i + 1) % corners], c[i])
			f = b.bm.faces.new(quad if side > 0 else quad[::-1])
			f[b.part] = part
	top = vs[-1]
	for quad in ((top[0], top[1], top[2], top[3]), (top[4], top[5], top[6], top[7]), (top[0], top[3], top[4], top[7])):
		f = b.bm.faces.new(quad if side > 0 else quad[::-1])
		f[b.part] = part


def build_eyes(b):
	"""Small dark eyes set high on the side of the head, inside the dark band."""
	for s in (1, -1):
		c, n = body_point(EYE_Y, EYE_ANGLE)
		c.x *= s
		n.x *= s
		o = (n * 0.65 + Vector((0, -1, 0)) * 0.35).normalized()
		lat = Z.cross(o).normalized()
		up = o.cross(lat).normalized()
		r = 0.009
		c = c + n * 0.001
		ring0 = [c + lat * r * 1.2, c + up * r * 0.85, c - lat * r * 1.2, c - up * r * 0.85]
		front = [q + o * 0.005 for q in [c + lat * r * 0.75, c + up * r * 0.55, c - lat * r * 0.75, c - up * r * 0.55]]
		back = [q - o * 0.010 for q in ring0]
		qa.loft_quads(b, [back, ring0, front], EYE, cap0=True, cap1=True)


def claw_tube(b, pts, radii, part):
	"""A thin tapering four-sided tube with a flat end (a claw)."""
	rings = []
	for i, p in enumerate(pts):
		a = pts[max(0, i - 1)]
		c = pts[min(len(pts) - 1, i + 1)]
		d = (c - a).normalized()
		u = Z if abs(d.dot(Z)) < 0.9 else Y
		e1 = d.cross(u).normalized()
		e2 = d.cross(e1).normalized()
		rings.append([p + (e1 * math.cos(math.pi * j / 2) + e2 * math.sin(math.pi * j / 2)) * radii[i] for j in range(4)])
	qa.loft_quads(b, rings, part, cap0=False, cap1=True)


def build_claws(b, lod):
	"""Four long pale claws on each fore paw (the digging tools), stubby ones on the hind feet."""
	if lod > 1:
		return
	for spec, length, rad in ((FRONT_LEG, 0.040, 0.0045), (HIND_LEG, 0.016, 0.0035)):
		x, y, z = spec[-1][:3]
		toe_y = y - spec[-1][4]
		for s in (1, -1):
			for k, off in enumerate((-0.027, -0.009, 0.009, 0.027)):
				base = Vector((x * s + off, toe_y + 0.010, 0.012))
				mid = base + Vector((off * 0.15, -length * 0.6, -0.002))
				tip = base + Vector((off * 0.25, -length, -0.011))
				claw_tube(b, [base, mid, tip], [rad, rad * 0.75, rad * 0.35], CLAW)


def build_skirt(b, rng, lod):
	"""The long guard-hair skirt along each lower flank, as one solid fringe instead of separate clumps (they read as
	teeth): a thin wedge lofted along the body - root on the flank, bulging out, a ragged sawtooth hem a few cm off the
	ground over the legs, tucked back in to the belly."""
	stations = [y / 1000.0 for y in range(-200, 291, 22 if lod == 0 else 44)]
	for s in (1, -1):
		rings = []
		for k, y in enumerate(stations):
			end = min(1.0, (y + 0.20) / 0.06, (0.29 - y) / 0.06)          # taper in at both ends
			a, na = body_point(y, -22)
			d, nd = body_point(y, -78)
			out = Vector((na.x, 0, 0)).normalized() if abs(na.x) > 1e-3 else X
			jag = (0.020 if k % 2 == 0 else -0.004) + rng.uniform(-0.006, 0.006)
			hem_z = max(0.035, 0.050 - jag) if end > 0.5 else a.z - 0.02
			bulge = a + out * (0.030 * end) + Vector((0, 0.012, -0.040 * end))
			hem = Vector((a.x + out.x * 0.022 * end, y + 0.018, a.z + (hem_z - a.z) * end))
			ring = [a, bulge, hem, d + Vector((0, 0.01, 0))]
			if s < 0:
				ring = [Vector((-q.x, q.y, q.z)) for q in ring][::-1]
			rings.append(ring)
		qa.loft_quads(b, rings, TUFT, cap0=True, cap1=True)


def build_fur(b, rng, lod):
	"""The shaggy guard hair: a skirt of long broad clumps hanging off each lower flank nearly to the ground over the
	legs, a few over the haunches, and cheek fur flaring out behind the jaw. No clumps along the back (it read spiky)."""
	if lod > 2:
		return
	build_skirt(b, rng, lod)
	if lod > 1:
		return
	for y, ang in ((0.26, 15), (0.20, 35), (0.28, -5)):
		for s in (1, -1):
			p, n = body_point(y, ang)
			p.x *= s
			n.x *= s
			qa.tuft(b, p, n, Vector((0.4 * s, 1.0, -0.5)), 0.034, 0.040, TUFT, rng=rng)
	for y, ang in ((-0.312, -10), (-0.300, -35), (-0.290, 10)):
		for s in (1, -1):
			p, n = body_point(y, ang)
			p.x *= s
			n.x *= s
			qa.tuft(b, p, n, Vector((0.9 * s, 0.6, -0.4)), 0.020, 0.034, TUFT, rng=rng)


def build_mesh(lod, mat):
	rng = np.random.default_rng(SEED)
	b = Builder()
	build_trunk(b, rng, lod)
	build_leg(b, rng, FRONT_LEG, LEG_FR, lod)
	build_leg(b, rng, HIND_LEG, LEG_HR, lod)
	mirror_part(b.bm, b.part, LEG_FR, LEG_FL)
	mirror_part(b.bm, b.part, LEG_HR, LEG_HL)
	if lod <= 2:
		build_tail(b, rng, lod)
	build_ear(b, 1, EAR_L, lod)
	build_ear(b, -1, EAR_R, lod)
	if lod <= 1:
		build_eyes(b)
	build_claws(b, lod)
	build_fur(b, np.random.default_rng(SEED + 1), lod)
	bmesh.ops.recalc_face_normals(b.bm, faces=b.bm.faces)
	name = f"{RIG}_lod{lod}"
	me = bpy.data.meshes.new(name)
	b.bm.to_mesh(me)
	b.bm.free()
	obj = bpy.data.objects.new(name, me)
	bpy.context.scene.collection.objects.link(obj)
	obj.data.materials.append(mat)
	qa.soft_normals(obj)
	quads = sum(1 for p in me.polygons if len(p.vertices) == 4)
	print(f"[{NAME}] lod{lod}: {len(me.polygons)} faces, {quads} four-sided ({100.0 * quads / max(1, len(me.polygons)):0.0f} %)")
	return obj


# ------------------------------------------------------------------------------------------ uv density
def fit_texel_density(obj):
	"""Pick the smallest power-of-two texture that reaches TEXELS_PER_METRE and shrink the islands to exactly that."""
	me = obj.data
	uv = me.uv_layers.active.data
	a3 = 0.0
	a2 = 0.0
	for poly in me.polygons:
		li = list(poly.loop_indices)
		vs = [me.vertices[me.loops[l].vertex_index].co for l in li]
		us = [uv[l].uv for l in li]
		for k in range(1, len(li) - 1):
			a3 += ((vs[k] - vs[0]).cross(vs[k + 1] - vs[0])).length * 0.5
			e1 = us[k] - us[0]
			e2 = us[k + 1] - us[0]
			a2 += abs(e1.x * e2.y - e1.y * e2.x) * 0.5
	per_unit = math.sqrt(a2 / a3)
	size = 128
	while size * per_unit < TEXELS_PER_METRE and size < 2048:
		size *= 2
	s = TEXELS_PER_METRE / (size * per_unit)
	for l in uv:
		l.uv = (l.uv.x * s, l.uv.y * s)
	print(f"[{NAME}] surface {a3:0.3f} m2, uv fill {a2 * s * s * 100:0.1f} %, texture {size} px -> "
		  f"{size * per_unit * s:0.1f} texels / m")
	return size


# ------------------------------------------------------------------------------------------ paint
def hair_noise(p, flow, seed):
	"""Anisotropic value noise: long along the hair flow, fine across it -> hair strokes (scaled for 256 texels / m)."""
	f = flow.normalized()
	a = f.cross(Z if abs(f.z) < 0.9 else X).normalized()
	c = f.cross(a).normalized()
	q = Vector((p.dot(f) * 22.0, p.dot(a) * 140.0, p.dot(c) * 140.0))
	return 0.8 * value_noise3(q, 1.0, seed) + 0.2 * value_noise3(p, 5.0, seed + 7)


def grizzle(p, flow, dark, base, light, bias=0.0):
	"""Hair strokes blended dark -> base -> light in five steps (pixel-art banding, but no big blotches: the 3-tone
	version read as camouflage on the badger's grey coat)."""
	s = hair_noise(p, flow, 3) + bias
	s = 0.5 + (s - 0.5) * 1.6
	s = round(max(0.0, min(1.0, s)) * 4) / 4.0
	if s < 0.5:
		return tuple(dark[i] + (base[i] - dark[i]) * (s * 2) for i in range(3))
	return tuple(base[i] + (light[i] - base[i]) * ((s - 0.5) * 2) for i in range(3))


def paint(part, p, n):
	if part == EYE:
		return C_EYE
	if part == CLAW:
		return C_CLAW
	if part in (EAR_L, EAR_R):
		h, t, _ = BONES["ear_L" if part == EAR_L else "ear_R"]
		if p.z > t[2] - 0.010 or n.y < -0.4:
			return grizzle(p, Vector((0, 0, 1)), C_WHITE_SHADE, C_WHITE, C_WHITE)     # pale fringe and inner ear
		return C_BLACK_SOFT
	if part == TAIL:
		return grizzle(p, Vector((0, 1, -0.3)), C_GRIZ_DARK, C_GRIZ, C_BUFF)
	if part in LEG_PARTS:
		flow = Vector((0, 0.1, -1))
		if p.z < 0.150 + (value_noise3(p, 40.0, 3) - 0.5) * 0.03:
			return grizzle(p, flow, C_BLACK, C_BLACK, C_BLACK_SOFT)                   # black feet and lower legs
		return grizzle(p, flow, C_BLACK_SOFT, C_BUFF_DARK, C_GRIZ)
	if (p - NOSE_TIP).length < 0.016:
		return C_NOSE
	zc, hw, hu, hd, _ = trunk_frame(p.y)
	v = (p.z - zc) / (hu if p.z > zc else hd)
	lat = abs(p.x) / max(hw, 1e-3)
	noise = (value_noise3(p, 30.0, 4) - 0.5)
	# the white stripe: nose -> over the crown -> down the neck, fading onto the shoulders
	stripe_w = 0.012 if p.y < -0.285 else 0.012 * max(0.0, 1.0 - (-0.285 - p.y) / -0.20)
	if p.y < -0.10 and abs(p.x) < stripe_w + noise * 0.006 and v > (0.15 if p.y < -0.285 else 0.55):
		return grizzle(p, Vector((0, 1, 0)), C_WHITE_SHADE, C_WHITE, C_WHITE)
	if p.y < -0.285:
		# head
		if -0.388 + noise * 0.01 < p.y < -0.318 and -0.25 < v < 0.55 and lat > 0.58:
			return grizzle(p, Vector((0, 1, 0)), C_BLACK, C_BLACK, C_FACE_DARK)       # the black cheek "badge"
		if v > 0.25 + noise * 0.15:
			return grizzle(p, Vector((0, 1, 0.2)), C_BLACK_SOFT, C_FACE_DARK, C_GRIZ_DARK)   # dark crown and muzzle top
		if p.y < -0.395 and v > -0.05:
			return grizzle(p, Vector((0, 1, 0)), C_FACE_DARK, C_GRIZ_DARK, C_GRIZ)    # muzzle sides
		return grizzle(p, Vector((0, 1, -0.3)), C_WHITE_SHADE, C_WHITE, C_WHITE)     # white cheeks, lips and chin
	flow = Vector((0, 1, -0.25 - 0.6 * max(0.0, -v)))
	if part == TUFT:
		flow = Vector((0, 0.3, -1))
		if p.z < 0.080 + noise * 0.02:
			return grizzle(p, flow, C_BUFF_DARK, C_BUFF, C_GRIZ_LIGHT)               # buff hem of the skirt
		if v < -0.2:
			return grizzle(p, flow, C_GRIZ_DARK, C_GRIZ, C_BUFF)                     # grizzled skirt
	if v < -0.55:
		return grizzle(p, flow, C_BUFF_DARK, C_BELLY, C_BELLY)                         # buff belly
	if v < -0.05:
		return grizzle(p, flow, C_BUFF_DARK, C_BUFF, C_GRIZ_LIGHT)                    # buffy lower flanks
	return grizzle(p, flow, C_GRIZ_DARK, C_GRIZ, C_GRIZ_LIGHT, bias=0.04)            # grizzled silver back


# ------------------------------------------------------------------------------------------ weights
def vertex_weights(pid, p):
	if pid == EYE:
		return {"head": 1.0}
	if pid in (EAR_L, EAR_R):
		key = "ear_L" if pid == EAR_L else "ear_R"
		return {key: 0.9, "head": 0.1}
	if pid == TAIL:
		h, t, _ = BONES["tail"]
		root = smoothstep(Vector(h).y - 0.005, Vector(h).y + 0.035, p.y)
		w2 = smoothstep(Vector(t).y - 0.05, Vector(t).y + 0.05, p.y)
		return {"pelvis": 1.0 - root, "tail": root * (1.0 - w2), "tail2": root * w2}
	if pid == CLAW:
		leg = ("F" if p.y < 0 else "H") + ("L" if p.x > 0 else "R")
		return {LEGS[leg][1]: 1.0}
	if pid in LEG_PARTS:
		up, lo, _, body = LEGS[LEG_OF_PART[pid]]
		P = Vector(BONES[up][0])
		K = Vector(BONES[up][1])
		wl = smoothstep(K.z + 0.025, K.z - 0.025, p.z)
		wb = smoothstep(P.z - 0.06, P.z + 0.04, p.z) * (1.0 - wl)
		return {lo: wl, body: wb, up: 1.0 - wl - wb}
	# trunk + tufts: blends along the body, rump -> spine -> neck -> head
	y = p.y
	head = smoothstep(-0.270, -0.300, y)
	neck_all = smoothstep(-0.17, -0.24, y)
	rest = 1.0 - neck_all
	wp = rest * smoothstep(-0.02, 0.15, y)
	return {"pelvis": wp, "spine": rest - wp, "neck": neck_all - head, "head": head}


def skin(obj, rig):
	for name in BONES:
		obj.vertex_groups.new(name=name)
	me = obj.data
	part = me.attributes["part"].data
	vpart = {}
	for poly in me.polygons:
		for vi in poly.vertices:
			vpart[vi] = part[poly.index].value
	for v in me.vertices:
		for bn, w in vertex_weights(vpart.get(v.index, TRUNK), v.co).items():
			if w > 1e-4:
				obj.vertex_groups[bn].add([v.index], w, "REPLACE")
	obj.parent = rig
	mod = obj.modifiers.new("Armature", "ARMATURE")
	mod.object = rig


def build_armature():
	saved = cd.BONES, cd.RIG
	cd.BONES, cd.RIG = BONES, RIG
	try:
		return cd.build_armature()
	finally:
		cd.BONES, cd.RIG = saved


# ------------------------------------------------------------------------------------------ clips
WALK_SPEED = 1.1       # animal_behaviors.json badger walkSpeedMps
WALK_FRAMES = 10
RUN_SPEED = 6.0        # runSpeedMps
RUN_FRAMES = 8
SNEAK_SPEED = 1.1      # sneakSpeedMps (same as the walk, carried lower)
SNEAK_FRAMES = 14
IDLE_LEN = 4.0
GRAZE_LEN = 3.0
BITE_LEN = 0.5
ALERT_LEN = 2.0
DIG_LEN = 3.0
SCRATCH_LEN = 3.0
HURT_LEN = 0.40
DEATH_LEN = 1.20


def rest_feet():
	return {k: Vector(BONES[v[1]][1]) for k, v in LEGS.items()}


def walk_pose(t):
	"""The badger's rolling waddle: a 4-beat walk on short legs, the body swinging side to side and pitching a little,
	head low and swinging."""
	T = WALK_FRAMES / FPS
	ph = (t / T) % 1.0
	duty = 0.55
	half = WALK_SPEED * T * duty * 0.5
	starts = {"HL": 0.0, "FL": 0.25, "HR": 0.5, "FR": 0.75}
	rf = rest_feet()
	feet = {k: gait_foot(rf[k], ph, st, duty, half, 0.030 if k[0] == "F" else 0.026,
						 center_dy=0.006 if k[0] == "F" else -0.006) for k, st in starts.items()}
	w = 2 * math.pi * ph
	return {
		"pelvis_loc": Vector((0.006 * math.sin(w), 0, -0.032 + 0.004 * math.cos(2 * w))),
		"rot": {
			"pelvis": euler_q(roll=4.5 * math.sin(w), yaw=3.0 * math.sin(w)),
			"spine": euler_q(roll=-3.5 * math.sin(w), yaw=-4.0 * math.sin(w)),
			"neck": euler_q(pitch=6.0, yaw=5.0 * math.sin(w + 0.6)),
			"head": euler_q(pitch=2.0 + 1.5 * math.cos(2 * w), yaw=3.0 * math.sin(w + 0.9)),
			"tail": euler_q(pitch=-4.0, yaw=8.0 * math.sin(w - 0.5)),
			"tail2": euler_q(yaw=6.0 * math.sin(w - 1.2)),
		},
		"feet": feet,
	}


def run_pose(t):
	"""A low bounding run: the fore pair then the hind pair, the back flexing, the skirt bouncing."""
	T = RUN_FRAMES / FPS
	ph = (t / T) % 1.0
	duty = 0.12
	half = RUN_SPEED * T * duty * 0.5
	starts = {"HL": 0.0, "HR": 0.06, "FL": 0.48, "FR": 0.54}
	rf = rest_feet()
	feet = {k: gait_foot(rf[k], ph, st, duty, half, 0.060 if k[0] == "F" else 0.055,
						 center_dy=0.010 if k[0] == "F" else -0.010) for k, st in starts.items()}
	w = 2 * math.pi * ph
	flex = 9.0 * math.cos(w - 2 * math.pi * 0.80)
	pitch = -4.0 * math.cos(w - 2 * math.pi * 0.10)
	lift = -0.040 + 0.018 * (0.5 + 0.5 * math.cos(w - 2 * math.pi * 0.8))
	return {
		"pelvis_loc": Vector((0, 0, lift)),
		"rot": {
			"pelvis": euler_q(pitch=pitch - flex * 0.5),
			"spine": euler_q(pitch=flex),
			"neck": euler_q(pitch=-0.5 * (pitch + flex * 0.5) + 2.0),
			"head": euler_q(pitch=-2.0),
			"tail": euler_q(pitch=-6.0 + 10.0 * math.sin(w)),
			"ear_L": euler_q(pitch=-12.0),
			"ear_R": euler_q(pitch=-12.0),
		},
		"feet": feet,
	}


def sneak_pose(t):
	"""Stalking toward a burrow: belly to the ground, slow 4-beat steps, head out level, nose working."""
	T = SNEAK_FRAMES / FPS
	ph = (t / T) % 1.0
	duty = 0.62
	half = SNEAK_SPEED * T * duty * 0.5 * 0.55
	starts = {"HL": 0.0, "FL": 0.25, "HR": 0.5, "FR": 0.75}
	rf = rest_feet()
	feet = {k: gait_foot(rf[k], ph, st, duty, half, 0.020, center_dy=0.008 if k[0] == "F" else -0.006)
			for k, st in starts.items()}
	w = 2 * math.pi * ph
	return {
		"pelvis_loc": Vector((0.003 * math.sin(w), 0, -0.058)),
		"rot": {
			"pelvis": euler_q(roll=2.0 * math.sin(w)),
			"spine": euler_q(roll=-1.5 * math.sin(w)),
			"neck": euler_q(pitch=-2.0),
			"head": euler_q(pitch=-3.0 + 2.0 * math.sin(2 * math.pi * t * 4 / (SNEAK_FRAMES / FPS))),
			"tail": euler_q(pitch=-8.0),
			"ear_L": euler_q(pitch=-8.0),
			"ear_R": euler_q(pitch=-8.0),
		},
		"feet": feet,
	}


def idle_pose(t):
	w = 2 * math.pi * t / IDLE_LEN
	breath = math.sin(2 * math.pi * t * 3 / IDLE_LEN)
	sniff = math.sin(2 * math.pi * t * 10 / IDLE_LEN) * (pulse(t, 0.4, 0.8) + pulse(t, 2.6, 0.7))
	ear = pulse(t, 1.6, 0.25)
	return {
		"pelvis_loc": Vector((0.002 * math.sin(w), 0, -0.008 + 0.002 * breath)),
		"rot": {
			"spine": euler_q(pitch=0.6 * breath),
			"neck": euler_q(pitch=-6.0 + 4.0 * math.sin(2 * w + 0.4), yaw=18.0 * math.sin(w + 1.0)),
			"head": euler_q(pitch=-4.0 + 2.0 * sniff, yaw=10.0 * math.sin(w + 1.7)),
			"tail": euler_q(pitch=-6.0, yaw=6.0 * math.sin(w * 2)),
			"ear_L": euler_q(yaw=-25.0 * ear),
			"ear_R": euler_q(yaw=20.0 * pulse(t, 3.1, 0.25)),
		},
	}


def graze_pose(t):
	"""Rooting for grubs: nose down in the soil, pushing and snuffling, the left fore paw scraping now and then."""
	w = 2 * math.pi * t / GRAZE_LEN
	push = math.sin(2 * math.pi * t * 6 / GRAZE_LEN)
	scrape = max(0.0, math.sin(2 * math.pi * t * 3 / GRAZE_LEN))
	rf = rest_feet()
	feet = dict(rf)
	feet["FL"] = rf["FL"] + Vector((0.0, -0.030 + 0.050 * scrape, 0.030 * scrape))
	return {
		"pelvis_loc": Vector((0, 0.0, -0.030)),
		"rot": {
			"pelvis": euler_q(pitch=-4.0),
			"spine": euler_q(pitch=8.0),
			"neck": euler_q(pitch=26.0 + 3.0 * push, yaw=8.0 * math.sin(w)),
			"head": euler_q(pitch=18.0 + 4.0 * push, yaw=6.0 * math.sin(w + 0.6)),
			"tail": euler_q(pitch=-4.0, yaw=8.0 * math.sin(w * 2)),
			"ear_L": euler_q(pitch=-8.0),
			"ear_R": euler_q(pitch=-8.0),
		},
		"feet": feet,
	}


# (t, forward m, drop m, spine pitch, neck pitch, head pitch, paws up) - pitch + = nose down
BITE_KEYS = [
	(0.00, 0.000, 0.000, 0.0, 0.0, 0.0, 0.0),
	(0.13, -0.030, -0.030, 4.0, 4.0, 0.0, 0.0),
	(0.25, 0.080, 0.010, -8.0, -16.0, -12.0, 1.0),
	(0.31, 0.090, -0.010, 2.0, 10.0, 14.0, 0.6),
	(0.50, 0.000, 0.000, 0.0, 0.0, 0.0, 0.0),
]


def bite_pose(t):
	"""Lunges forward off the hind legs with the jaws open and snaps at 0.30 s, fore paws coming off the ground."""
	keys = BITE_KEYS
	for i in range(len(keys) - 1):
		if t <= keys[i + 1][0] or i == len(keys) - 2:
			a, b = keys[i], keys[i + 1]
			u = min(1.0, max(0.0, (t - a[0]) / (b[0] - a[0])))
			u = u * u * (3 - 2 * u)
			v = [a[j] + (b[j] - a[j]) * u for j in range(len(a))]
			break
	_, fwd, drop, spine, neck, head, paws = v
	rf = rest_feet()
	feet = dict(rf)
	for k in ("FL", "FR"):
		feet[k] = rf[k] + Vector((0, -0.06 * paws - fwd, 0.07 * paws))
	return {
		"pelvis_loc": Vector((0, -fwd, drop)),
		"rot": {
			"pelvis": euler_q(pitch=-spine * 0.3),
			"spine": euler_q(pitch=spine),
			"neck": euler_q(pitch=neck),
			"head": euler_q(pitch=head),
			"tail": euler_q(pitch=-6.0 + 12.0 * paws),
			"ear_L": euler_q(pitch=-1.5 * abs(neck)),
			"ear_R": euler_q(pitch=-1.5 * abs(neck)),
		},
		"feet": feet,
	}


def alert_pose(t):
	"""Threat display: flattens and widens, fur up (the skirt spreads), head raised toward the noise and swaying,
	hissing with short jerks of the head."""
	w = 2 * math.pi * t / ALERT_LEN
	hiss = pulse(t, 0.5, 0.25) + pulse(t, 1.3, 0.25)
	return {
		"pelvis_loc": Vector((0, 0.010, -0.040)),
		"rot": {
			"pelvis": euler_q(pitch=2.0),
			"spine": euler_q(pitch=-4.0),
			"neck": euler_q(pitch=-16.0 - 6.0 * hiss, yaw=10.0 * math.sin(w)),
			"head": euler_q(pitch=-8.0 - 8.0 * hiss, yaw=6.0 * math.sin(w + 0.6)),
			"tail": euler_q(pitch=-18.0),
			"ear_L": euler_q(pitch=-20.0),
			"ear_R": euler_q(pitch=-20.0),
		},
		"feet": {k: v + Vector((0.025 * (1 if v.x > 0 else -1), 0, 0)) for k, v in rest_feet().items()},
	}


def dig_pose(t):
	"""Digging in (Mark 2026-12-24: signature behaviours): rump up, head down at the hole, both fore paws raking hard
	and fast in turn, flinging the dirt back under the belly."""
	rate = 2 * math.pi * t * 10 / DIG_LEN
	rf = rest_feet()
	feet = dict(rf)
	for k, ph in (("FL", 0.0), ("FR", math.pi)):
		s = math.sin(rate + ph)
		feet[k] = rf[k] + Vector((0.0, -0.045 + 0.065 * s, 0.035 * max(0.0, -math.cos(rate + ph)) + 0.008))
	jolt = math.sin(rate * 2)
	return {
		"pelvis_loc": Vector((0, 0.010, -0.045 + 0.003 * jolt)),
		"rot": {
			"pelvis": euler_q(pitch=-8.0, roll=2.0 * math.sin(rate)),
			"spine": euler_q(pitch=16.0, roll=-2.0 * math.sin(rate)),
			"neck": euler_q(pitch=22.0 + 2.0 * jolt),
			"head": euler_q(pitch=14.0 + 3.0 * jolt),
			"tail": euler_q(pitch=-14.0, yaw=6.0 * math.sin(rate * 0.5)),
			"ear_L": euler_q(pitch=-18.0),
			"ear_R": euler_q(pitch=-18.0),
		},
		"feet": feet,
	}


def scratch_pose(t):
	"""Stands on three legs, leans on the right side and scratches its left flank behind the shoulder with the left hind
	foot, fast, head turned and tipped toward the itch."""
	u = smoothstep(0.0, 0.2, t / SCRATCH_LEN) * (1.0 - smoothstep(0.82, 1.0, t / SCRATCH_LEN))
	rub = math.sin(2 * math.pi * t * 12 / SCRATCH_LEN)
	rf = rest_feet()
	itch = Vector((rf["HL"].x + 0.040, 0.100, 0.120)) + Vector((0, 0.030 * rub, 0.015 * rub))
	return {
		"pelvis_loc": Vector((-0.015 * u, 0.0, -0.022 * u)),
		"rot": {
			"pelvis": euler_q(roll=-7.0 * u, yaw=6.0 * u),
			"spine": euler_q(yaw=12.0 * u, roll=-3.0 * u),
			"neck": euler_q(pitch=4.0 * u, yaw=32.0 * u),
			"head": euler_q(pitch=6.0 * u, yaw=20.0 * u, roll=-12.0 * u + 3.0 * rub * u),
			"tail": euler_q(pitch=-6.0, yaw=10.0 * u),
			"ear_L": euler_q(pitch=-16.0 * u),
		},
		"feet": {"HL": rf["HL"].lerp(itch, u), "HR": rf["HR"] + Vector((-0.012 * u, -0.02 * u, 0))},
	}


def hurt_pose(t):
	"""Hit flinch: jerks back and flat with a snarl, head snapping round toward the hit."""
	k = pulse(t, 0.0, HURT_LEN) if t < HURT_LEN else 0.0
	snap = math.sin(math.pi * min(1.0, t / 0.10)) if t < 0.10 else max(0.0, 1.0 - (t - 0.10) / 0.30)
	return {
		"pelvis_loc": Vector((0.0, 0.020 * snap, -0.025 * k)),
		"rot": {
			"pelvis": euler_q(pitch=3.0 * snap, roll=5.0 * snap),
			"spine": euler_q(pitch=-6.0 * snap, roll=-4.0 * snap),
			"neck": euler_q(pitch=-6.0 * snap, yaw=-22.0 * snap),
			"head": euler_q(pitch=-10.0 * snap, yaw=-14.0 * snap),
			"tail": euler_q(pitch=-16.0 * k),
			"ear_L": euler_q(pitch=-35.0 * k),
			"ear_R": euler_q(pitch=-35.0 * k),
		},
	}


def death_pose(t):
	"""Collapse: the short legs give, it sinks flat and rolls onto its side, the head dropping last; holds."""
	u = min(1.0, t / 0.9)
	buckle = smoothstep(0.0, 0.35, u)
	roll = smoothstep(0.15, 0.80, u)
	head = smoothstep(0.50, 1.0, u)
	return {
		"pelvis_loc": Vector((-0.08 * roll, 0.0, -0.05 * buckle - 0.07 * roll)),
		"rot": {
			"pelvis": euler_q(roll=-80.0 * roll),
			"spine": euler_q(pitch=3.0 * buckle),
			"neck": euler_q(pitch=6.0 * buckle + 12.0 * head, roll=-10.0 * head),
			"head": euler_q(pitch=8.0 * head, roll=-14.0 * head),
			"tail": euler_q(pitch=8.0 * head),
			"ear_L": euler_q(pitch=-16.0 * head),
			"ear_R": euler_q(pitch=-16.0 * head),
		},
		"feet_local": {k: Vector((0.0, 0.02 if k[0] == "F" else -0.02, -0.17 + 0.03 * buckle)) for k in ("FL", "FR", "HL", "HR")},
	}


CLIPS = [
	# name, seconds, pose fn, fade, loop, speed
	("idle", IDLE_LEN, idle_pose, 0.3, True, 0.0),
	("walk", WALK_FRAMES / FPS, walk_pose, 0.2, True, WALK_SPEED),
	("run", RUN_FRAMES / FPS, run_pose, 0.15, True, RUN_SPEED),
	("sneak", SNEAK_FRAMES / FPS, sneak_pose, 0.25, True, SNEAK_SPEED * 0.55),
	("graze", GRAZE_LEN, graze_pose, 0.35, True, 0.0),
	("bite", BITE_LEN, bite_pose, 0.08, False, 0.0),
	("alert", ALERT_LEN, alert_pose, 0.2, True, 0.0),
	("dig", DIG_LEN, dig_pose, 0.3, True, 0.0),
	("scratch", SCRATCH_LEN, scratch_pose, 0.3, True, 0.0),
	("hurt", HURT_LEN, hurt_pose, 0.05, False, 0.0),
	("death", DEATH_LEN, death_pose, 0.1, False, 0.0),
]

VMAT = """// American badger (Blender/scripts/create_badger.py): grizzled coat strokes at 256 texels per metre, point filtered, soft quad normals.
Layer0
{
	shader "shaders/pixel_lit.shader"

	PixelRoughness "0.950"
	PixelFlatShading "0.000"
	TextureColor "materials/entities/{name}.png"
}
"""


# ------------------------------------------------------------------------------------------ preview renders
def setup_render(meshes, tex_path):
	img = bpy.data.images.load(tex_path)
	mat = meshes[0].data.materials[0]
	mat.use_nodes = True
	nt = mat.node_tree
	bsdf = nt.nodes.get("Principled BSDF")
	tn = nt.nodes.new("ShaderNodeTexImage")
	tn.image = img
	tn.interpolation = "Closest"
	nt.links.new(tn.outputs["Color"], bsdf.inputs["Base Color"])
	for m in meshes[1:]:
		m.hide_render = True
	sc = bpy.context.scene
	sc.render.engine = "BLENDER_WORKBENCH"
	sc.display.shading.light = "STUDIO"
	sc.display.shading.color_type = "TEXTURE"
	sc.display.shading.show_shadows = True
	sc.render.resolution_x = 900
	sc.render.resolution_y = 640
	sc.render.film_transparent = False
	sc.view_settings.exposure = 0.7
	world = bpy.data.worlds.new("w")
	sc.world = world
	world.color = (0.66, 0.70, 0.62)
	cam_data = bpy.data.cameras.new("cam")
	cam_data.lens = 60
	cam = bpy.data.objects.new("cam", cam_data)
	sc.collection.objects.link(cam)
	sc.camera = cam
	return sc, cam


def aim(cam, pos, target):
	cam.location = pos
	cam.rotation_euler = (target - pos).to_track_quat("-Z", "Y").to_euler()


def render_previews(rig, meshes, tex_path, out_dir):
	"""Workbench renders of LOD0 (textured, point sampled, flat) + every clip as a frame folder for assemble_gif.py."""
	os.makedirs(out_dir, exist_ok=True)
	sc, cam = setup_render(meshes, tex_path)
	rig.animation_data.action = None          # the stills show the bind pose, not the last baked clip
	for pb in rig.pose.bones:
		pb.rotation_quaternion = Quaternion()
		pb.location = Vector()
	bpy.context.view_layer.update()
	target = Vector((0, -0.08, 0.18))
	views = {"side": Vector((-2.6, -0.08, 0.40)), "front34": Vector((-1.6, -2.0, 0.85)),
			 "rear34": Vector((1.6, 2.0, 0.95)), "front": Vector((0.0, -2.6, 0.45)), "top": Vector((0.01, -0.08, 2.8)),
			 "head": Vector((-0.50, -1.15, 0.50))}
	for name, pos in views.items():
		aim(cam, pos, target if name != "head" else Vector((0, -0.42, 0.21)))
		sc.render.filepath = os.path.join(out_dir, f"{NAME}_{name}.png")
		bpy.ops.render.render(write_still=True)
	sc.render.resolution_x = 480
	sc.render.resolution_y = 480
	for clip, length, _, _, _, _ in CLIPS:
		act = bpy.data.actions.get(clip)
		if act is None:
			continue
		rig.animation_data.action = act
		rig.animation_data.action_slot = act.slots[0]
		n = int(round(length * FPS))
		step = max(1, n // 30)
		folder = os.path.join(out_dir, clip)
		os.makedirs(folder, exist_ok=True)
		aim(cam, Vector((-2.0, -0.9, 0.70)), target)
		for k in range(0, n, step):
			sc.frame_set(k + 1)
			sc.render.filepath = os.path.join(folder, f"frame_{k:03d}.png")
			bpy.ops.render.render(write_still=True)


# ------------------------------------------------------------------------------------------ main
def build_scene():
	bpy.ops.wm.read_factory_settings(use_empty=True)
	sc = bpy.context.scene
	sc.unit_settings.system = "METRIC"
	sc.unit_settings.scale_length = 1.0
	sc.render.fps = FPS
	mat = bpy.data.materials.new(NAME)
	rig = build_armature()
	meshes = [build_mesh(l, mat) for l in range(4)]
	cd.unwrap(meshes[0])
	pack_tight(meshes[0])
	tex = fit_texel_density(meshes[0])
	for m in meshes[1:]:
		cd.lod_uvs_from(meshes[0], m)
	for m in meshes:
		skin(m, rig)
	return rig, meshes, tex


def main(check_only=False, render_dir=None):
	rig, meshes, tex = build_scene()
	for m in meshes:
		print(f"[{NAME}] {m.name}: {len(m.data.vertices)} verts, {len(m.data.polygons)} tris")
	poser = qa.BodyPoser(rig, BONES, LEGS)
	tex_path = os.path.join(MAT_DIR, NAME + ".png")
	if not check_only:
		for d in (MODEL_DIR, ANIM_DIR, MAT_DIR, os.path.dirname(BLEND)):
			os.makedirs(d, exist_ok=True)
		cd.TEX = tex                               # paint_texture rasterises at the module's TEX
		cd.write_png(tex_path, cd.paint_texture(meshes, paint_fn=paint, grain_sigma=2.0, fill=C_GRIZ))
		with open(os.path.join(MAT_DIR, NAME + ".vmat"), "w", newline="\n") as f:
			f.write(VMAT.replace("{name}", NAME))
		bpy.ops.object.select_all(action="DESELECT")
		for o in [rig] + meshes:
			o.select_set(True)
		bpy.context.view_layer.objects.active = rig
		blend_beside.export_fbx(
			filepath=os.path.join(MODEL_DIR, NAME + ".fbx"), use_selection=True, object_types={"ARMATURE", "MESH"},
			add_leaf_bones=False, bake_anim=False, mesh_smooth_type="OFF", path_mode="STRIP", embed_textures=False,
			apply_unit_scale=True, apply_scale_options="FBX_SCALE_NONE", bake_space_transform=False,
			axis_forward="-Z", axis_up="Y", use_armature_deform_only=False)
	for name, length, fn, _, loop, speed in CLIPS:
		action, n = cd.bake_clip(rig, poser, name, length, fn, loop=loop, tag=NAME)
		if speed > 0.0:
			cd.foot_slide_report(rig, poser, name, n, speed, tag=NAME)
		if not check_only:
			cd.export_clip(rig, os.path.join(ANIM_DIR, f"{NAME}@{name}.fbx"))
	m = meshes[0]
	bb = [m.matrix_world @ Vector(c) for c in m.bound_box]
	lo = Vector((min(v.x for v in bb), min(v.y for v in bb), min(v.z for v in bb)))
	hi = Vector((max(v.x for v in bb), max(v.y for v in bb), max(v.z for v in bb)))
	print(f"[{NAME}] bounds {lo} .. {hi}  (size {hi - lo})")
	if check_only:
		return
	cd.write_vmdl(NAME, [mm.name for mm in meshes], [0.0, 400.0, 800.0, 1200.0], [(c[0], c[3], c[4]) for c in CLIPS], 0.4,
				  "Blender metres export as 100 u/m; 0.4 gives the project's 40 u/m for mesh and clips (back ~12 u).",
				  f"materials/entities/{NAME}.vmat", f"{NAME}.vmat")
	if render_dir:
		render_previews(rig, meshes, tex_path, render_dir)
	rig.animation_data.action = None
	for pb in rig.pose.bones:
		pb.rotation_quaternion = Quaternion()
		pb.location = Vector()
	if os.path.exists(BLEND):
		os.remove(BLEND)
	bpy.ops.wm.save_as_mainfile(filepath=BLEND)


if __name__ == "__main__":
	argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
	main(check_only=bool(argv) and argv[0] == "check",
		 render_dir=argv[1] if len(argv) > 1 and argv[0] == "render" else None)
