"""Low-poly American black bear: skinned model, six clips, coat texture at 128 texels per metre, pixel_lit vmat, vmdl.

    "C:/Program Files/Blender Foundation/Blender 5.1/blender.exe" -b --python "Blender/scripts/create_black_bear.py"
    ... --python "Blender/scripts/create_black_bear.py" -- check        build + bake, print the foot / IK report, write nothing
    ... --python "Blender/scripts/create_black_bear.py" -- render <dir> also render preview PNGs and per-clip frame folders
                                                                        (<dir>/<clip>/frame_NNN.png, for assemble_gif.py)

Writes
  Assets/models/entities/blackbear_v1.fbx                     skinned mesh (blackbear_lod0..3) + armature, bind pose
  Assets/models/entities/animations/blackbear_v1@<clip>.fbx   one clip each (armature only)
  Assets/models/entities/blackbear_v1.vmdl                    ScaleAndMirror 0.4 (Blender metres -> 40 u/m), LODs 0/400/800/1200
  Assets/materials/entities/blackbear_v1.png + .vmat          coat strokes, point filtered, faceted; texture size picked so the
                                                              surface gets exactly 128 texels per metre (Mark 2026-11-16)
  Blender/blenderprojects/entities/blackbear.blend
File names carry the model version (NAME); the skeleton and LOD mesh names stay "blackbear_*" (RIG) across versions.

Scale: life size in world metres - shoulder hump 0.95 m, back over the hips 0.88 m, nose to rump 1.72 m, 0.66 m across
the belly. The FBX reads 100 u per Blender metre and the vmdl 0.4 makes that 40 u/m (hump ~38 engine units; the pawn is 72).

Frame: Blender -Y = bear forward (engine +X), Blender +X = its left (engine +Y), Z up, origin on the ground.

Look: heavy barrel body with the shoulder hump, the head carried at shoulder height on a thick neck, long tan muzzle,
small round ears, plantigrade hind feet. Coat geometry: faceted guard-hair tufts (never alpha cards) along the hump,
a shaggy fringe off the lower flanks and the backs of the forelegs, a throat ruff and the rump. Texture: near-black coat
with brown-grey grizzled tips (three low-contrast tones), the tan muzzle, dark nose, horn-grey claws.

Rig: root -> pelvis -> spine -> neck -> head -> ear_L / ear_R; pelvis -> tail, hind legs; spine -> front legs.
Two-bone legs solved with the analytic IK in create_deer.Poser, so planted paws never slide.

Clips (SkinnedModelRenderer.Sequence.Name, played by AnimalBrain.Animation.cs), 30 fps:
  idle    4.00 s   loop   breathing, head swing, sniffing the air, ear flick
  walk    0.700 s  loop   heavy 4-beat pacing walk at 1.0 m/s  -> 0.700 m per cycle, the body rolls over each side
  run     0.400 s  loop   rotary gallop at 7.0 m/s             -> 2.800 m per cycle
  sneak   0.600 s  loop   low stalking walk at 1.4 m/s         -> 0.840 m per cycle, head low and forward
  graze   3.00 s   loop   nose down rooting, the left fore paw raking the ground (also the Eating state)
  bite    0.50 s   once   rear back, lunge, right fore paw swipe + bite at 0.30 s, back to the stance
Speeds match data/animal_behaviors.json "blackBear" (walk / run / sneak m/s): the brain plays them at actual / clip speed.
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
from create_badger import pack_tight  # noqa: E402
import quad_animal as qa  # noqa: E402

ROOT = cd.ROOT
MODEL_DIR = cd.MODEL_DIR
ANIM_DIR = cd.ANIM_DIR
MAT_DIR = cd.MAT_DIR
BLEND = os.path.join(ROOT, "Blender", "blenderprojects", "entities", "blackbear.blend")
NAME = "blackbear_v2"   # file version: v2 = the 2026-12-24 photo pass (v1 files deleted); the next is blackbear_v3
RIG = "blackbear"
FPS = cd.FPS
SEED = 53
TEXELS_PER_METRE = 256.0   # Mark 2026-12-24 ("our animals should have more texels"): double the old 128

TRUNK, LEG_FR, LEG_FL, LEG_HR, LEG_HL, TAIL, EAR_R, EAR_L, EYE, TUFT, CLAW_FR, CLAW_FL, CLAW_HR, CLAW_HL = range(14)
LEG_PARTS = (LEG_FR, LEG_FL, LEG_HR, LEG_HL)
CLAW_PARTS = (CLAW_FR, CLAW_FL, CLAW_HR, CLAW_HL)
LEG_OF_PART = {LEG_FR: "FR", LEG_FL: "FL", LEG_HR: "HR", LEG_HL: "HL",
			   CLAW_FR: "FR", CLAW_FL: "FL", CLAW_HR: "HR", CLAW_HL: "HL"}

# ------------------------------------------------------------------------------------------ proportions
# v2 (2026-12-24, against photos of adult black bears): no shoulder hump (that is a grizzly), the back level and the
# rump its highest point, a deep barrel chest and belly, the big round skull with tall rounded ears on its top corners,
# a straight forehead-to-nose line and a narrow tan muzzle, thick column forelegs with the elbow bulk behind them,
# heavy hams and long flat (plantigrade) hind feet. Four-sided faces only (no triangulate / collapse decimate):
# every LOD is the same loft with fewer rings and section corners.
# Trunk + head loft, rump -> nose: (y, z, tilt deg, half-width, half-height up, half-height down).
TRUNK_RINGS = [
	(0.700, 0.700, -36, 0.105, 0.100, 0.110),
	(0.650, 0.740, -18, 0.220, 0.165, 0.240),
	(0.550, 0.730, -6, 0.278, 0.185, 0.330),
	(0.390, 0.692, 0, 0.300, 0.200, 0.355),
	(0.200, 0.660, 0, 0.314, 0.210, 0.385),
	(0.010, 0.650, 0, 0.314, 0.206, 0.372),
	(-0.160, 0.658, 2, 0.290, 0.198, 0.338),
	(-0.300, 0.662, 8, 0.232, 0.180, 0.270),
	(-0.410, 0.660, 8, 0.168, 0.160, 0.190),
	(-0.495, 0.672, 3, 0.162, 0.158, 0.158),
	(-0.575, 0.692, 0, 0.212, 0.186, 0.165),
	(-0.650, 0.686, -5, 0.180, 0.160, 0.140),
	(-0.718, 0.664, -10, 0.106, 0.100, 0.098),
	(-0.782, 0.642, -10, 0.077, 0.073, 0.075),
	(-0.842, 0.627, -10, 0.058, 0.058, 0.060),
	(-0.882, 0.621, -8, 0.042, 0.044, 0.044),
]
KEY_RINGS_LOW = (0, 1, 2, 4, 6, 8, 10, 11, 12, 13, 15)     # the rings LOD2/3 keep (the head keeps its shape)
NOSE_TIP = Vector((0.0, -0.904, 0.623))
RUMP_TIP = Vector((0.0, 0.726, 0.726))


def ring_angles(n):
	"""n corners round a section, starting at the top (90) and going over the left side (0) to the belly (-90)."""
	return [90.0 - 360.0 * i / n for i in range(n)]


TRUNK_CORNERS = {0: 16, 1: 12, 2: 10, 3: 8}
LEG_CORNERS = {0: 10, 1: 8, 2: 6, 3: 6}

# Right legs (x < 0); the left ones are mirrored. (x, y, z, half-width, half-depth front, half-depth back)
FRONT_LEG = [
	(-0.178, -0.160, 0.660, 0.155, 0.175, 0.185),
	(-0.181, -0.145, 0.480, 0.155, 0.145, 0.200),
	(-0.185, -0.180, 0.340, 0.122, 0.116, 0.120),
	(-0.188, -0.200, 0.205, 0.102, 0.098, 0.094),
	(-0.191, -0.210, 0.100, 0.094, 0.094, 0.086),
	(-0.195, -0.222, 0.045, 0.110, 0.124, 0.088),
	(-0.198, -0.226, 0.000, 0.106, 0.132, 0.082),
]
HIND_LEG = [
	(-0.172, 0.430, 0.680, 0.180, 0.205, 0.220),
	(-0.176, 0.412, 0.480, 0.158, 0.172, 0.198),
	(-0.180, 0.450, 0.320, 0.120, 0.110, 0.124),
	(-0.184, 0.486, 0.190, 0.098, 0.086, 0.094),
	(-0.188, 0.470, 0.090, 0.094, 0.100, 0.082),
	(-0.192, 0.432, 0.035, 0.104, 0.170, 0.082),
	(-0.196, 0.422, 0.000, 0.104, 0.180, 0.078),
]
PAW_FRONT_Y = {"F": -0.226 - 0.132, "H": 0.422 - 0.180}

BONES = {
	"root": ((0, 0, 0), (0, -0.30, 0), None),
	"pelvis": ((0, 0.500, 0.700), (0, 0.070, 0.700), "root"),
	"spine": ((0, 0.070, 0.700), (0, -0.360, 0.680), "pelvis"),
	"neck": ((0, -0.360, 0.680), (0, -0.530, 0.672), "spine"),
	"head": ((0, -0.530, 0.672), NOSE_TIP.to_tuple(), "neck"),
	"ear_L": ((0.122, -0.590, 0.842), (0.162, -0.583, 0.962), "head"),
	"ear_R": ((-0.122, -0.590, 0.842), (-0.162, -0.583, 0.962), "head"),
	"tail": ((0, 0.670, 0.758), (0, 0.740, 0.718), "pelvis"),
	"leg_upper_FR": ((-0.186, -0.150, 0.580), (-0.194, -0.200, 0.205), "spine"),
	"leg_lower_FR": ((-0.194, -0.200, 0.205), (-0.198, -0.226, 0.0), "leg_upper_FR"),
	"leg_upper_FL": ((0.186, -0.150, 0.580), (0.194, -0.200, 0.205), "spine"),
	"leg_lower_FL": ((0.194, -0.200, 0.205), (0.198, -0.226, 0.0), "leg_upper_FL"),
	"leg_upper_HR": ((-0.180, 0.420, 0.580), (-0.190, 0.486, 0.185), "pelvis"),
	"leg_lower_HR": ((-0.190, 0.486, 0.185), (-0.196, 0.422, 0.0), "leg_upper_HR"),
	"leg_upper_HL": ((0.180, 0.420, 0.580), (0.190, 0.486, 0.185), "pelvis"),
	"leg_lower_HL": ((0.190, 0.486, 0.185), (0.196, 0.422, 0.0), "leg_upper_HL"),
}
LEGS = {
	"FR": ("leg_upper_FR", "leg_lower_FR", 1.0, "spine"),
	"FL": ("leg_upper_FL", "leg_lower_FL", 1.0, "spine"),
	"HR": ("leg_upper_HR", "leg_lower_HR", -1.0, "pelvis"),
	"HL": ("leg_upper_HL", "leg_lower_HL", -1.0, "pelvis"),
}
EYE_Y = -0.668
EYE_ANG = 38.0

# ------------------------------------------------------------------------------------------ palette (sRGB 0..255)
# Glossy black coat (photos: blue-black on top, a brown cast on the flanks and legs in sun), the tan muzzle that
# darkens to brown on top of the snout, black nose and lips, short horn-grey claws.
C_BLACK = (20, 19, 20)
C_COAT = (36, 33, 32)
C_TIP = (62, 52, 44)
C_SHEEN = (78, 76, 80)
C_BELLY = (27, 25, 24)
C_MUZZLE = (166, 128, 88)
C_MUZZLE_DARK = (122, 92, 64)
C_NOSE = (16, 14, 14)
C_EYE = (12, 9, 8)
C_CLAW = (96, 88, 78)
C_CLAW_BASE = (44, 40, 37)
C_PAD = (28, 25, 24)
C_EAR_IN = (52, 44, 40)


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


def quad_cap(b, ring, part, reverse):
	"""Close a ring (corners from ring_angles: top, left side, belly, right side) with strips of four-sided faces
	across it; only the top and bottom corners end in a three-sided face."""
	n = len(ring)
	half = n // 2
	faces = []
	for i in range(1, half - 1):
		a, b2 = ring[i], ring[i + 1]
		c, d = ring[(n - i - 1) % n], ring[(n - i) % n]
		faces.append((a, b2, c, d))
	faces.append((ring[0], ring[1], ring[n - 1]))
	faces.append((ring[half - 1], ring[half], ring[half + 1]))
	for f in faces:
		f = f[::-1] if reverse else f
		face = b.bm.faces.new(f)
		face[b.part] = part


def loft_quads(b, rings, part, cap0=True, cap1=True):
	"""Builder.loft with four-sided caps (quad_cap) in place of the fan / n-gon caps."""
	vs = [[b.bm.verts.new(p) for p in r] for r in rings]
	k = len(rings[0])
	for a, c in zip(vs, vs[1:]):
		for i in range(k):
			f = b.bm.faces.new((a[i], a[(i + 1) % k], c[(i + 1) % k], c[i]))
			f[b.part] = part
	if cap0:
		quad_cap(b, vs[0], part, reverse=True)
	if cap1:
		quad_cap(b, vs[-1], part, reverse=False)


def build_trunk(b, rng, lod):
	angles = ring_angles(TRUNK_CORNERS[lod])
	src = TRUNK_RINGS if lod <= 1 else [TRUNK_RINGS[i] for i in KEY_RINGS_LOW]
	rings = []
	for i, (y, z, tilt, hw, hu, hd) in enumerate(src):
		t = math.radians(tilt)
		up = Vector((0, math.sin(t), math.cos(t)))
		jit = sym_jitter(rng, angles, 0.03 if 0 < i < len(src) - 1 else 0.0)
		rings.append(section(Vector((0, y, z)), X, up, hw, hu, hd, angles, jit))
	# the end rings close flat: the nose pad is a flat face, the rump a small flat patch under the tail
	r0 = section(Vector((0, src[0][0] + 0.022, src[0][1] + 0.004)), X, Vector((0, -0.5, 0.87)), src[0][3] * 0.5,
				 src[0][4] * 0.5, src[0][5] * 0.5, angles, [0.0] * len(angles))
	r1 = section(NOSE_TIP, X, Vector((0, -0.15, 0.99)), src[-1][3] * 0.82, src[-1][4] * 0.8, src[-1][5] * 0.8,
				 angles, [0.0] * len(angles))
	loft_quads(b, [r0] + rings + [r1], TRUNK)


def build_leg(b, rng, spec, part, lod):
	angles = ring_angles(LEG_CORNERS[lod])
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
	loft_quads(b, rings, part, cap0=False, cap1=True)


def build_claws(b, rng, front, part):
	"""Five short dark claws per paw along the toe line (black bears climb: short, curved, 3-4 cm)."""
	spec = FRONT_LEG if front else HIND_LEG
	px = spec[-1][0]
	y0 = PAW_FRONT_Y["F" if front else "H"] + 0.020
	L = 0.044 if front else 0.032
	for k in range(5):
		u = (k - 2) / 2.0
		x = px + u * 0.064
		ln = L * (1.0 - 0.2 * abs(u)) * (1 + rng.uniform(-0.08, 0.08))
		base = Vector((x, y0 + 0.012 * abs(u), 0.030))
		mid = base + Vector((u * 0.004, -ln * 0.55, -0.006))
		tip = base + Vector((u * 0.008, -ln, -0.028))
		r0 = 0.012 if front else 0.010
		rings = []
		for c, r in ((base, r0), (mid, r0 * 0.7), (tip, r0 * 0.3)):
			rings.append([c + Vector((r, 0, 0)), c + Vector((0, 0, r)), c + Vector((-r, 0, 0)), c + Vector((0, 0, -r))])
		loft_quads(b, rings, part, cap0=False, cap1=True)


def build_tail(b, rng):
	"""The stub: a short faceted club under the rump fur."""
	spine = [Vector((0, 0.670, 0.763)), Vector((0, 0.708, 0.748)), Vector((0, 0.740, 0.724)), Vector((0, 0.756, 0.708))]
	widths = [0.050, 0.048, 0.034, 0.016]
	thick = [0.042, 0.040, 0.028, 0.014]
	angles = ring_angles(6)
	rings = []
	for i, p in enumerate(spine):
		a = spine[max(0, i - 1)]
		c = spine[min(len(spine) - 1, i + 1)]
		d = (c - a).normalized()
		up = (Z - d * Z.dot(d)).normalized()
		rings.append(section(p, X, up, widths[i], thick[i], thick[i] * 0.8, angles, [0.0] * 6, ex=0.7))
	loft_quads(b, rings, TAIL, cap0=False, cap1=True)


def build_ear(b, side, part, lod):
	"""Tall rounded ear (photos: the black bear's ears look big next to a grizzly's): a cupped shell lofted up the ear
	bone, thick at the root, rounded off at the top, the front face dished in."""
	h, t, _ = BONES["ear_L" if side > 0 else "ear_R"]
	base, tip = Vector(h), Vector(t)
	ax = (tip - base).normalized()
	fwd = Vector((0.30 * side, -1.0, 0.0))
	fwd = (fwd - ax * fwd.dot(ax)).normalized()
	wid = ax.cross(fwd).normalized()
	L = (tip - base).length
	# (height fraction, half width, front depth, back depth, front dish)
	rows = [(-0.10, 0.066, 0.032, 0.036, 0.000), (0.30, 0.080, 0.018, 0.030, 0.016), (0.62, 0.076, 0.014, 0.024, 0.014),
			(0.86, 0.056, 0.010, 0.018, 0.006), (1.00, 0.024, 0.006, 0.010, 0.0)]
	if lod >= 2:
		rows = [rows[0], rows[2], rows[4]]
	corners = 8
	rings = []
	for hf, hw, df, db, dish in rows:
		c = base + ax * (L * hf)
		ring = []
		for i in range(corners):
			a = 2 * math.pi * i / corners
			ca, sa = math.cos(a), math.sin(a)
			depth = df if sa > 0 else db
			pt = c + wid * (ca * hw) + fwd * (sa * depth)
			if sa > 0.5:
				pt -= fwd * dish        # the cup: the middle of the front face sinks back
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
	"""Small dark eyes set forward on the skull, just above the muzzle's line (a four-sided bead)."""
	for s in (1, -1):
		p, n = body_point(EYE_Y, EYE_ANG)
		c = Vector((p.x * s, p.y, p.z))
		o = Vector((n.x * s, -0.55, n.z)).normalized()
		fw = Vector((0, -1, 0))
		up = (Z - o * Z.dot(o)).normalized()
		lat = up.cross(o).normalized()
		r = 0.014
		ring0 = [c + lat * r * 1.2, c + up * r * 0.75, c - lat * r * 1.1, c - up * r * 0.75]
		front = [q + o * 0.006 for q in [c + lat * r * 0.6, c + up * r * 0.4, c - lat * r * 0.55, c - up * r * 0.4]]
		back = [q - o * 0.012 for q in ring0]
		loft_quads(b, [back, ring0, front], EYE, cap0=True, cap1=True)


def tuft(b, base, normal, hair, size, length, part=None, rng=None):
	"""One fur clump laid along the coat: a four-sided blade that tapers from its root (sunk a little into the body)
	to a flat tip; all faces four-sided (the old pyramid tufts showed as triangles)."""
	part = TUFT if part is None else part
	n = normal.normalized()
	h = hair.normalized()
	t1 = h - n * h.dot(n)
	if t1.length < 1e-4:
		t1 = n.orthogonal()
	t1.normalize()
	t2 = n.cross(t1).normalized()
	c = base - n * 0.012
	root = [c - t2 * size, c + n * size * 0.35, c + t2 * size, c - n * size * 0.25]
	tipc = base + h * length
	tip = [tipc - t2 * size * 0.35, tipc + n * size * 0.10, tipc + t2 * size * 0.35, tipc - n * size * 0.08]
	if rng is not None:
		root = [q + Vector((rng.uniform(-1, 1), rng.uniform(-1, 1), rng.uniform(-1, 1))) * size * 0.08 for q in root]
	midc = base + h * length * 0.5 + n * size * 0.1
	mid = [midc - t2 * size * 0.75, midc + n * size * 0.28, midc + t2 * size * 0.75, midc - n * size * 0.18]
	loft_quads(b, [root, mid, tip], part, cap0=False, cap1=True)


def build_fur(b, rng, lod):
	"""Shaggy, not spiky: clumps laid back along the coat off the lower flanks and belly, the elbows, a throat ruff,
	a little cheek fluff behind the jaw, and the rump over the tail. No dorsal ridge (that read as a porcupine)."""
	if lod >= 3:
		return
	step = 1 if lod == 0 else 2
	belly = [(0.50, -44), (0.40, -52), (0.29, -58), (0.18, -62), (0.07, -64), (-0.04, -62), (-0.14, -56), (-0.23, -48)]
	for y, ang in belly[::step]:
		for s in (1, -1):
			ln = rng.uniform(0.050, 0.075)
			sz = rng.uniform(0.050, 0.064)
			lean = Vector((rng.uniform(0.05, 0.15) * s, rng.uniform(0.9, 1.3), -1.0))
			p, n = body_point(y + rng.uniform(-0.02, 0.02), ang + rng.uniform(-4.0, 4.0))
			p.x *= s
			n.x *= s
			tuft(b, p, n, lean, sz, ln, rng=rng)
	if lod == 0:
		for i, y in enumerate((0.46, 0.33, 0.20, 0.07, -0.05, -0.17)):
			for s in (1, -1):
				p, n = body_point(y + 0.03 * (i % 2), -18 + 8 * (i % 2))
				p.x *= s
				n.x *= s
				tuft(b, p, n, Vector((0.10 * s, 1.0, -0.40)), 0.040, 0.055 + rng.uniform(-0.008, 0.012), rng=rng)
	# throat ruff and the cheek fluff behind the jaw
	for y, ang, ln in ((-0.42, -70, 0.060), (-0.50, -78, 0.055), (-0.42, -100, 0.060), (-0.60, -40, 0.045)):
		for s in (1, -1):
			p, n = body_point(y, ang)
			p.x *= s
			n.x *= s
			tuft(b, p, n, Vector((0.35 * s, 0.7, -1.0)), 0.045, ln, rng=rng)
	# rump over the tail stub and the backs of the thighs
	for ang in (8, -22):
		for s in (1, -1):
			p, n = body_point(0.62, ang)
			p.x *= s
			n.x *= s
			tuft(b, p, n, Vector((0.25 * s, 1.0, -0.6)), 0.048, 0.060, rng=rng)
	# elbow feathering on the backs of the forelegs
	if lod <= 1:
		for z in (0.47, 0.36):
			for s in (1, -1):
				x = FRONT_LEG[1][0] * s
				p = Vector((x, -0.145 + 0.17, z))
				tuft(b, p, Vector((0, 1, 0)), Vector((0.1 * s, 0.6, -1.0)), 0.048, 0.065, rng=rng)


def build_mesh(lod, mat):
	rng = np.random.default_rng(SEED)
	b = Builder()
	build_trunk(b, rng, lod)
	build_leg(b, rng, FRONT_LEG, LEG_FR, lod)
	build_leg(b, rng, HIND_LEG, LEG_HR, lod)
	if lod <= 1:
		build_claws(b, rng, True, CLAW_FR)
		build_claws(b, rng, False, CLAW_HR)
	mirror_part(b.bm, b.part, LEG_FR, LEG_FL)
	mirror_part(b.bm, b.part, LEG_HR, LEG_HL)
	if lod <= 1:
		mirror_part(b.bm, b.part, CLAW_FR, CLAW_FL)
		mirror_part(b.bm, b.part, CLAW_HR, CLAW_HL)
	if lod <= 2:
		build_tail(b, rng)
	build_ear(b, 1, EAR_L, lod)
	build_ear(b, -1, EAR_R, lod)
	if lod <= 1:
		build_eyes(b)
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
	"""Anisotropic value noise: long along the hair flow, fine across it -> hair strokes (scaled for 128 texels / m)."""
	f = flow.normalized()
	a = f.cross(Z if abs(f.z) < 0.9 else X).normalized()
	c = f.cross(a).normalized()
	q = Vector((p.dot(f) * 18.0, p.dot(a) * 120.0, p.dot(c) * 120.0))
	return 0.8 * value_noise3(q, 1.0, seed) + 0.2 * value_noise3(p, 4.0, seed + 7)


def grizzle(p, flow, dark, base, light, bias=0.0):
	s = hair_noise(p, flow, 3) + bias
	if s > 0.68:
		return light
	if s < 0.32:
		return dark
	return base


def paint(part, p, n):
	if part == EYE:
		return C_EYE
	if part in CLAW_PARTS:
		front = part in (CLAW_FR, CLAW_FL)
		d = PAW_FRONT_Y["F" if front else "H"] + 0.020 - p.y
		return C_CLAW_BASE if d < 0.014 else C_CLAW
	if part in (EAR_L, EAR_R):
		h, _, _ = BONES["ear_L" if part == EAR_L else "ear_R"]
		if n.y < -0.35 and (p.z - h[2]) > 0.02:
			return grizzle(p, Vector((0, 0.2, 1)), C_BLACK, C_EAR_IN, C_TIP)       # the dished inner face, browner
		return grizzle(p, Vector((0, 0.3, 1)), C_BLACK, C_COAT, C_SHEEN, bias=-0.04)
	if part == TAIL:
		return grizzle(p, Vector((0, 1, -0.3)), C_BLACK, C_COAT, C_TIP)
	if part in LEG_PARTS:
		if p.z < 0.012 and n.z < -0.5:
			return C_PAD
		return grizzle(p, Vector((0, 0.15, -1)), C_BLACK, C_BLACK, C_TIP if p.z < 0.35 else C_COAT, bias=-0.05)
	# trunk / tufts / head
	if (p - NOSE_TIP).length < 0.050 and n.y < -0.4:
		return C_NOSE
	if p.y < -0.690:
		# the tan muzzle from the stop forward, brown on top of the snout, black lips along the jaw line
		zc, hw, hu, hd, _ = trunk_frame(p.y)
		v = (p.z - zc) / max(hu if p.z > zc else hd, 1e-3)
		edge = smoothstep(-0.695, -0.730, p.y + (value_noise3(p, 18.0, 5) - 0.5) * 0.03)
		if edge < 0.5:
			return grizzle(p, Vector((0, 1, 0)), C_BLACK, C_COAT, C_MUZZLE_DARK)
		if v < -0.55 and p.y > -0.86:
			return C_NOSE
		if v > 0.55:
			return grizzle(p, Vector((0, 1, 0)), C_MUZZLE_DARK, C_MUZZLE_DARK, C_MUZZLE, bias=-0.05)
		return grizzle(p, Vector((0, 1, 0)), C_MUZZLE_DARK, C_MUZZLE, C_MUZZLE, bias=0.08)
	zc, hw, hu, hd, _ = trunk_frame(p.y)
	v = (p.z - zc) / (hu if p.z > zc else hd)
	v += (value_noise3(p, 6.0, 1) - 0.5) * 0.16
	flow = Vector((0, 1, -0.2 - 0.5 * max(0.0, -v)))
	if part == TUFT:
		return grizzle(p, flow, C_BLACK, C_COAT, C_TIP, bias=0.02)
	if v < -0.6:
		return grizzle(p, flow, C_BLACK, C_BELLY, C_BELLY)
	if v > 0.70:
		return grizzle(p, flow, C_COAT, C_COAT, C_SHEEN, bias=0.02)     # the glossy back catches the sky
	if v < -0.1:
		return grizzle(p, flow, C_BLACK, C_COAT, C_TIP, bias=0.03)       # brown cast low on the flanks
	return grizzle(p, flow, C_BLACK, C_COAT, C_TIP, bias=-0.03)


# ------------------------------------------------------------------------------------------ weights
def vertex_weights(pid, p):
	if pid == EYE:
		return {"head": 1.0}
	if pid in (EAR_L, EAR_R):
		return {"ear_L" if pid == EAR_L else "ear_R": 0.85, "head": 0.15}
	if pid == TAIL:
		h, t, _ = BONES["tail"]
		s = cd.seg_param(p, Vector(h), Vector(t)) * (Vector(t) - Vector(h)).length
		w = smoothstep(-0.01, 0.05, s)
		return {"tail": w, "pelvis": 1.0 - w}
	if pid in CLAW_PARTS:
		return {LEGS[LEG_OF_PART[pid]][1]: 1.0}
	if pid in LEG_PARTS:
		up, lo, _, body = LEGS[LEG_OF_PART[pid]]
		P = Vector(BONES[up][0])
		K = Vector(BONES[up][1])
		wl = smoothstep(K.z + 0.04, K.z - 0.04, p.z)
		wb = smoothstep(P.z - 0.08, P.z + 0.06, p.z) * (1.0 - wl)
		return {lo: wl, body: wb, up: 1.0 - wl - wb}
	# trunk + tufts: blends along the body, rump -> spine -> neck -> head
	y = p.y
	head = smoothstep(-0.50, -0.60, y)
	neck_all = smoothstep(-0.30, -0.42, y)
	rest = 1.0 - neck_all
	wp = rest * smoothstep(0.02, 0.28, y)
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
WALK_SPEED = 1.0       # animal_behaviors.json blackBear walkSpeedMps
WALK_FRAMES = 21
RUN_SPEED = 7.0        # runSpeedMps
RUN_FRAMES = 12
SNEAK_SPEED = 1.4      # sneakSpeedMps
SNEAK_FRAMES = 18
IDLE_LEN = 4.0
GRAZE_LEN = 3.0
BITE_LEN = 0.5


def rest_feet():
	return {k: Vector(BONES[v[1]][1]) for k, v in LEGS.items()}


def walk_pose(t):
	"""Bears pace: both legs of a side move nearly together (lateral sequence), so the heavy body rolls side to side."""
	T = WALK_FRAMES / FPS
	ph = (t / T) % 1.0
	duty = 0.62
	half = WALK_SPEED * T * duty * 0.5
	starts = {"HL": 0.0, "FL": 0.12, "HR": 0.5, "FR": 0.62}
	rf = rest_feet()
	feet = {k: gait_foot(rf[k], ph, st, duty, half, 0.075 if k[0] == "F" else 0.060,
						 center_dy=0.015 if k[0] == "F" else -0.010) for k, st in starts.items()}
	w = 2 * math.pi * ph
	return {
		"pelvis_loc": Vector((0.012 * math.sin(w), 0, -0.050 + 0.010 * math.cos(2 * w))),
		"rot": {
			"pelvis": euler_q(yaw=3.0 * math.sin(w), roll=4.0 * math.sin(w)),
			"spine": euler_q(yaw=-2.5 * math.sin(w), roll=-3.0 * math.sin(w)),
			"neck": euler_q(pitch=5.0 + 2.5 * math.cos(2 * w + 0.5), yaw=-3.0 * math.sin(w)),
			"head": euler_q(pitch=2.0 - 2.5 * math.cos(2 * w + 0.5), yaw=5.0 * math.sin(w + 0.8)),
			"tail": euler_q(pitch=-3.0, yaw=5.0 * math.sin(w)),
		},
		"feet": feet,
	}


def run_pose(t):
	T = RUN_FRAMES / FPS
	ph = (t / T) % 1.0
	duty = 0.22
	half = RUN_SPEED * T * duty * 0.5
	starts = {"HL": 0.0, "HR": 0.10, "FL": 0.45, "FR": 0.56}
	rf = rest_feet()
	feet = {k: gait_foot(rf[k], ph, st, duty, half, 0.16 if k[0] == "F" else 0.13,
						 center_dy=0.03 if k[0] == "F" else -0.03) for k, st in starts.items()}
	w = 2 * math.pi * ph
	flex = 10.0 * math.cos(w - 2 * math.pi * 0.80)          # + = gathered (back arched)
	pitch = -5.0 * math.cos(w - 2 * math.pi * 0.10)
	lift = -0.090 + 0.035 * (0.5 + 0.5 * math.cos(w - 2 * math.pi * 0.8))
	return {
		"pelvis_loc": Vector((0, 0, lift)),
		"rot": {
			"pelvis": euler_q(pitch=pitch - flex * 0.5),
			"spine": euler_q(pitch=flex),
			"neck": euler_q(pitch=-0.5 * (pitch + flex * 0.5) + 6.0),
			"head": euler_q(pitch=-6.0 + 3.0 * math.sin(w)),
			"tail": euler_q(pitch=-6.0),
			"ear_L": euler_q(pitch=-14.0),
			"ear_R": euler_q(pitch=-14.0),
		},
		"feet": feet,
	}


def sneak_pose(t):
	"""Stalking: body low, head low and forward, slow deliberate lateral steps with little roll."""
	T = SNEAK_FRAMES / FPS
	ph = (t / T) % 1.0
	duty = 0.66
	half = SNEAK_SPEED * T * duty * 0.5
	starts = {"HL": 0.0, "FL": 0.20, "HR": 0.5, "FR": 0.70}
	rf = rest_feet()
	feet = {k: gait_foot(rf[k], ph, st, duty, half, 0.055 if k[0] == "F" else 0.045,
						 center_dy=0.025 if k[0] == "F" else -0.015) for k, st in starts.items()}
	w = 2 * math.pi * ph
	return {
		"pelvis_loc": Vector((0.006 * math.sin(w), 0, -0.110 + 0.006 * math.cos(2 * w))),
		"rot": {
			"pelvis": euler_q(pitch=2.0, yaw=2.0 * math.sin(w), roll=2.0 * math.sin(w)),
			"spine": euler_q(pitch=3.0, roll=-1.5 * math.sin(w)),
			"neck": euler_q(pitch=10.0),
			"head": euler_q(pitch=-6.0, yaw=2.0 * math.sin(w + 0.8)),
			"tail": euler_q(pitch=-6.0),
			"ear_L": euler_q(pitch=-8.0),
			"ear_R": euler_q(pitch=-8.0),
		},
		"feet": feet,
	}


def idle_pose(t):
	w = 2 * math.pi * t / IDLE_LEN
	breath = math.sin(2 * math.pi * t * 3 / IDLE_LEN)
	sniff = pulse(t, 1.3, 0.18) + pulse(t, 1.55, 0.18) + pulse(t, 3.0, 0.2)
	ear = pulse(t, 2.5, 0.22)
	return {
		"pelvis_loc": Vector((0.008 * math.sin(w), 0, -0.020 + 0.005 * breath)),
		"rot": {
			"pelvis": euler_q(roll=1.5 * math.sin(w)),
			"spine": euler_q(pitch=0.8 * breath, roll=-1.0 * math.sin(w)),
			"neck": euler_q(pitch=1.0 - 6.0 * sniff * 0.5 + 3.0 * math.sin(2 * w + 0.4), yaw=14.0 * math.sin(w + 1.0)),
			"head": euler_q(pitch=-6.0 * sniff + 2.0 * math.sin(2 * w), yaw=6.0 * math.sin(w + 1.7)),
			"tail": euler_q(pitch=-2.0),
			"ear_L": euler_q(pitch=-18.0 * ear),
			"ear_R": euler_q(pitch=-6.0 * ear),
		},
	}


def graze_pose(t):
	"""Rooting: nose down in the duff, the left fore paw raking back twice per loop."""
	w = 2 * math.pi * t / GRAZE_LEN
	nose = math.sin(2 * math.pi * t * 5 / GRAZE_LEN)
	rf = rest_feet()
	feet = dict(rf)
	dig = (t / GRAZE_LEN * 2.0) % 1.0
	if dig < 0.55:
		s = dig / 0.55
		feet["FL"] = rf["FL"] + Vector((0, -0.12 + 0.18 * s, 0.020 * math.sin(math.pi * s)))
	else:
		s = (dig - 0.55) / 0.45
		feet["FL"] = rf["FL"] + Vector((0, 0.06 - 0.18 * s, 0.090 * math.sin(math.pi * s)))
	return {
		"pelvis_loc": Vector((0, 0.01, -0.060)),
		"rot": {
			"pelvis": euler_q(pitch=-3.0),
			"spine": euler_q(pitch=6.0, roll=1.5 * math.sin(w)),
			"neck": euler_q(pitch=44.0 + 2.0 * nose, yaw=6.0 * math.sin(w)),
			"head": euler_q(pitch=24.0 + 4.0 * nose, yaw=5.0 * math.sin(w + 0.6)),
			"tail": euler_q(pitch=-3.0),
			"ear_L": euler_q(pitch=-6.0),
			"ear_R": euler_q(pitch=-6.0),
		},
		"feet": feet,
	}


# (t, forward m, drop m, spine pitch, neck pitch, head pitch, FR paw raise) - pitch + = nose down
BITE_KEYS = [
	(0.00, 0.000, 0.000, 0.0, 0.0, 0.0, 0.0),
	(0.14, -0.050, -0.010, -8.0, -8.0, -6.0, 0.6),
	(0.27, 0.110, -0.030, 4.0, -16.0, -14.0, 1.0),
	(0.33, 0.120, -0.040, 6.0, 10.0, 18.0, 0.2),
	(0.50, 0.000, 0.000, 0.0, 0.0, 0.0, 0.0),
]


def bite_pose(t):
	keys = BITE_KEYS
	for i in range(len(keys) - 1):
		if t <= keys[i + 1][0] or i == len(keys) - 2:
			a, b = keys[i], keys[i + 1]
			u = min(1.0, max(0.0, (t - a[0]) / (b[0] - a[0])))
			u = u * u * (3 - 2 * u)
			v = [a[j] + (b[j] - a[j]) * u for j in range(len(a))]
			break
	_, fwd, drop, spine, neck, head, paw = v
	rf = rest_feet()
	feet = dict(rf)
	# the right fore paw comes up and swipes forward-in, the other feet stay planted
	feet["FR"] = rf["FR"] + Vector((0.06 * paw, -0.18 * paw + fwd, 0.30 * paw))
	feet["FL"] = rf["FL"] + Vector((0, -0.5 * fwd, 0.0))     # the planted fore paw shuffles with the lunge
	return {
		"pelvis_loc": Vector((0, -fwd, drop)),
		"rot": {
			"pelvis": euler_q(pitch=-spine * 0.3),
			"spine": euler_q(pitch=spine),
			"neck": euler_q(pitch=neck),
			"head": euler_q(pitch=head),
			"ear_L": euler_q(pitch=-1.2 * abs(neck)),
			"ear_R": euler_q(pitch=-1.2 * abs(neck)),
		},
		"feet": feet,
	}


ALERT_LEN = 3.0
SIT_LEN = 6.0
HURT_LEN = 0.40
DEATH_LEN = 1.40


def rigid_feet(rot_q, pivot, offset):
	"""Every foot carried rigidly with the body: rest foot turned by rot_q about pivot, then moved by offset."""
	rf = rest_feet()
	return {k: rot_q @ (v - pivot) + pivot + offset for k, v in rf.items()}


def alert_pose(t):
	"""Alerted: stops dead, head up and turned toward the noise, nose working the air, ears pricked forward."""
	w = 2 * math.pi * t / ALERT_LEN
	sniff = pulse(t, 0.4, 0.16) + pulse(t, 0.62, 0.16) + pulse(t, 1.7, 0.16) + pulse(t, 1.92, 0.16)
	return {
		"pelvis_loc": Vector((0, 0.0, -0.030)),
		"rot": {
			"pelvis": euler_q(pitch=-1.0),
			"spine": euler_q(pitch=-3.0),
			"neck": euler_q(pitch=-22.0 + 2.0 * sniff, yaw=8.0 * math.sin(w)),
			"head": euler_q(pitch=-10.0 - 5.0 * sniff, yaw=5.0 * math.sin(w + 0.5)),
			"tail": euler_q(pitch=4.0),
			"ear_L": euler_q(pitch=10.0),
			"ear_R": euler_q(pitch=10.0),
		},
	}


SIT_PITCH = -54.0      # body turned nose-up about the hips


def sit_pose(t):
	"""Long rest while grazing (Mark 2026-12-24): rocks back onto its rump, front legs straight down between the hind
	feet, head swinging slowly as it chews and looks about, an ear flick and a scratch-free settle."""
	w = 2 * math.pi * t / SIT_LEN
	look = math.sin(w)
	chew = math.sin(2 * math.pi * t * 6 / SIT_LEN)
	P = Vector(BONES["pelvis"][0])
	rf = rest_feet()
	feet = {
		"HL": Vector((rf["HL"].x + 0.05, 0.10, 0.0)), "HR": Vector((rf["HR"].x - 0.05, 0.10, 0.0)),
		"FL": Vector((rf["FL"].x - 0.03, 0.08, 0.04)), "FR": Vector((rf["FR"].x + 0.03, 0.08, 0.04)),
	}
	return {
		"pelvis_loc": Vector((0, -0.06, -0.40 + 0.006 * math.sin(2 * w))),
		"rot": {
			"pelvis": euler_q(pitch=SIT_PITCH),
			"spine": euler_q(pitch=16.0 + 1.0 * math.sin(2 * w)),
			"neck": euler_q(pitch=24.0 + 4.0 * math.sin(w * 2 + 1.0), yaw=20.0 * look),
			"head": euler_q(pitch=10.0 + 2.0 * chew, yaw=10.0 * look),
			"tail": euler_q(pitch=-20.0),
			"ear_L": euler_q(pitch=-16.0 * pulse(t, 2.2, 0.25)),
			"ear_R": euler_q(pitch=-8.0 * pulse(t, 4.4, 0.25)),
		},
		"feet": feet,
	}


def hurt_pose(t):
	"""Hit flinch: the body jerks back and down, head snaps away and up, then recovers."""
	k = pulse(t, 0.0, HURT_LEN) if t < HURT_LEN else 0.0
	snap = math.sin(math.pi * min(1.0, t / 0.12)) if t < 0.12 else max(0.0, 1.0 - (t - 0.12) / 0.28)
	return {
		"pelvis_loc": Vector((0.0, 0.05 * snap, -0.05 * k)),
		"rot": {
			"pelvis": euler_q(pitch=3.0 * snap, roll=4.0 * snap),
			"spine": euler_q(pitch=-6.0 * snap, roll=-5.0 * snap),
			"neck": euler_q(pitch=-18.0 * snap, yaw=-14.0 * snap),
			"head": euler_q(pitch=-12.0 * snap, yaw=-10.0 * snap),
			"ear_L": euler_q(pitch=-30.0 * k),
			"ear_R": euler_q(pitch=-30.0 * k),
		},
	}


def death_pose(t):
	"""Collapse: the legs buckle, the body sags down and rolls onto its right side, the head drops last; holds."""
	u = min(1.0, t / 1.0)
	buckle = smoothstep(0.0, 0.35, u)
	roll = smoothstep(0.20, 0.85, u)
	head = smoothstep(0.55, 1.0, u)
	P = Vector(BONES["pelvis"][0])
	q = euler_q(roll=-84.0 * roll)
	off = Vector((-0.20 * roll, 0.0, -0.17 * buckle - 0.33 * roll))
	feet = rigid_feet(q, P, off)
	rf = rest_feet()
	for k in feet:          # the legs fold a little under the body as it goes down
		feet[k] = feet[k] + (q @ Vector((0, 0.05 if k[0] == "F" else -0.05, 0.10))) * buckle
	return {
		"pelvis_loc": off,
		"rot": {
			"pelvis": q,
			"spine": euler_q(pitch=4.0 * buckle),
			"neck": euler_q(pitch=10.0 * buckle + 18.0 * head, roll=-10.0 * head),
			"head": euler_q(pitch=12.0 * head, roll=-12.0 * head),
			"tail": euler_q(pitch=-10.0),
			"ear_L": euler_q(pitch=-20.0 * head),
			"ear_R": euler_q(pitch=-20.0 * head),
		},
		"feet": feet,
	}


CLIPS = [
	# name, seconds, pose fn, fade, loop, speed
	("idle", IDLE_LEN, idle_pose, 0.3, True, 0.0),
	("walk", WALK_FRAMES / FPS, walk_pose, 0.2, True, WALK_SPEED),
	("run", RUN_FRAMES / FPS, run_pose, 0.15, True, RUN_SPEED),
	("sneak", SNEAK_FRAMES / FPS, sneak_pose, 0.25, True, SNEAK_SPEED),
	("graze", GRAZE_LEN, graze_pose, 0.35, True, 0.0),
	("bite", BITE_LEN, bite_pose, 0.08, False, 0.0),
	("alert", ALERT_LEN, alert_pose, 0.2, True, 0.0),
	("sit", SIT_LEN, sit_pose, 0.6, True, 0.0),
	("hurt", HURT_LEN, hurt_pose, 0.05, False, 0.0),
	("death", DEATH_LEN, death_pose, 0.1, False, 0.0),
]

VMAT = """// Black bear (Blender/scripts/create_black_bear.py): coat strokes at 128 texels per metre, point filtered, faceted.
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
	sc.view_settings.exposure = 1.3    # the coat is near black: lift the preview so the facets read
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
	target = Vector((0, -0.10, 0.50))
	views = {"side": Vector((-4.6, -0.10, 0.80)), "front34": Vector((-3.0, -3.4, 1.3)),
			 "rear34": Vector((2.8, 3.4, 1.5)), "front": Vector((0.0, -4.6, 0.80)), "top": Vector((0.01, 0.0, 4.8))}
	for name, pos in views.items():
		aim(cam, pos, target)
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
		aim(cam, Vector((-4.2, -1.6, 1.1)), target)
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
	poser = Poser(rig, BONES, LEGS)
	tex_path = os.path.join(MAT_DIR, NAME + ".png")
	if not check_only:
		for d in (MODEL_DIR, ANIM_DIR, MAT_DIR, os.path.dirname(BLEND)):
			os.makedirs(d, exist_ok=True)
		cd.TEX = tex                               # paint_texture rasterises at the module's TEX
		cd.write_png(tex_path, cd.paint_texture(meshes, paint_fn=paint, grain_sigma=2.0, fill=C_COAT))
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
				  "Blender metres export as 100 u/m; 0.4 gives the project's 40 u/m for mesh and clips (hump ~38 u).",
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
