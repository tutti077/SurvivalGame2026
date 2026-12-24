"""North American river otter: the badger generator (create_badger.py) reshaped, repainted and given its own clips.

    "C:/Program Files/Blender Foundation/Blender 5.1/blender.exe" -b --python "Blender/scripts/create_otter.py"
    ... -- check | -- render <dir>      as create_badger.py

Mark 2026-12-24: sample models for every animal he has listed, with all state animations, and "Otter should float on
its back in the water animation". animal_behaviors.json "otter" already existed (flee, 1.0 / 5.0 m/s) with no model.

Writes otter_v1.fbx / .vmdl / animations/otter_v1@<clip>.fbx, materials/entities/otter_v1.png + .vmat and
Blender/blenderprojects/entities/otter.blend. Life size in world metres (no scale trick): 1.15 m nose to tail tip,
0.26 m to the top of the back.

Look (photos of river otters): long sleek tube of a body on short legs, a thick tail tapering to a point, a small flat
head with tiny ears and a broad blunt muzzle, glossy dark brown with a pale silvery-buff chin, throat and cheeks,
bigger webbed hind feet.

Clips: idle, walk (humped 4-beat), run (bounding lope), graze (eating, nose down), bite, alert (stands up on its hind
legs to look round, the otter's periscope), hurt, death, and for the water and rests:
  swim    level, the hind feet kicking in turn and the tail sculling (for when animals can swim; see the report)
  float   on its back in the water, fore paws folded on the chest, hind feet up, head raised, tail sculling slowly
  roll    rolls over onto its back on the bank and wriggles (drying off), then back onto its feet
"""
import bpy  # noqa: F401
import math, os, sys
from mathutils import Vector

sys.dont_write_bytecode = True
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import create_badger as bx  # noqa: E402
import quad_animal as qa  # noqa: E402
from create_deer import euler_q, gait_foot, pulse, smoothstep, section, X, Z  # noqa: E402

bx.NAME = "otter_v1"
bx.RIG = "otter"
bx.SEED = 59
bx.BLEND = os.path.join(bx.ROOT, "Blender", "blenderprojects", "entities", "otter.blend")

bx.TRUNK_RINGS = [
	(0.300, 0.166, -12, 0.066, 0.056, 0.058),
	(0.280, 0.172, -4, 0.094, 0.078, 0.084),
	(0.200, 0.178, 0, 0.106, 0.086, 0.090),
	(0.080, 0.182, 0, 0.110, 0.088, 0.092),
	(-0.040, 0.180, 0, 0.106, 0.086, 0.088),
	(-0.150, 0.178, 2, 0.098, 0.080, 0.082),
	(-0.240, 0.184, 6, 0.080, 0.067, 0.068),
	(-0.300, 0.192, 6, 0.073, 0.060, 0.057),
	(-0.350, 0.194, 2, 0.071, 0.053, 0.049),
	(-0.395, 0.188, -4, 0.060, 0.044, 0.040),
	(-0.430, 0.180, -6, 0.046, 0.034, 0.030),
	(-0.455, 0.174, -8, 0.033, 0.026, 0.022),
	(-0.470, 0.171, -8, 0.018, 0.016, 0.014),
]
bx.KEY_RINGS_LOW = (0, 1, 2, 4, 5, 6, 8, 9, 10, 12)
bx.NOSE_TIP = Vector((0.0, -0.480, 0.170))
bx.RUMP_TIP = Vector((0.0, 0.310, 0.165))
bx.TRUNK_CORNERS = {0: 12, 1: 12, 2: 10, 3: 8}
bx.FRONT_LEG = [
	(-0.072, -0.150, 0.150, 0.034, 0.040, 0.040),
	(-0.076, -0.158, 0.105, 0.030, 0.032, 0.030),
	(-0.078, -0.164, 0.065, 0.022, 0.024, 0.022),
	(-0.079, -0.168, 0.045, 0.020, 0.021, 0.019),
	(-0.080, -0.172, 0.022, 0.023, 0.027, 0.020),
	(-0.080, -0.178, 0.010, 0.029, 0.035, 0.020),
	(-0.080, -0.180, 0.000, 0.029, 0.037, 0.018),
]
bx.HIND_LEG = [
	(-0.076, 0.200, 0.150, 0.040, 0.048, 0.050),
	(-0.080, 0.195, 0.105, 0.034, 0.038, 0.038),
	(-0.082, 0.212, 0.065, 0.024, 0.026, 0.028),
	(-0.083, 0.222, 0.045, 0.020, 0.022, 0.022),
	(-0.084, 0.212, 0.022, 0.027, 0.033, 0.022),
	(-0.084, 0.198, 0.010, 0.036, 0.048, 0.022),
	(-0.084, 0.192, 0.000, 0.036, 0.052, 0.020),
]
bx.BONES = {
	"root": ((0, 0, 0), (0, -0.20, 0), None),
	"pelvis": ((0, 0.260, 0.172), (0, 0.020, 0.180), "root"),
	"spine": ((0, 0.020, 0.180), (0, -0.200, 0.180), "pelvis"),
	"neck": ((0, -0.200, 0.180), (0, -0.285, 0.190), "spine"),
	"head": ((0, -0.285, 0.190), bx.NOSE_TIP.to_tuple(), "neck"),
	"ear_L": ((0.056, -0.300, 0.226), (0.066, -0.297, 0.246), "head"),
	"ear_R": ((-0.056, -0.300, 0.226), (-0.066, -0.297, 0.246), "head"),
	"tail": ((0, 0.290, 0.168), (0, 0.470, 0.122), "pelvis"),
	"tail2": ((0, 0.470, 0.122), (0, 0.665, 0.068), "tail"),
	"leg_upper_FR": ((-0.074, -0.152, 0.170), (-0.079, -0.168, 0.045), "spine"),
	"leg_lower_FR": ((-0.079, -0.168, 0.045), (-0.080, -0.180, 0.0), "leg_upper_FR"),
	"leg_upper_FL": ((0.074, -0.152, 0.170), (0.079, -0.168, 0.045), "spine"),
	"leg_lower_FL": ((0.079, -0.168, 0.045), (0.080, -0.180, 0.0), "leg_upper_FL"),
	"leg_upper_HR": ((-0.078, 0.198, 0.170), (-0.083, 0.222, 0.045), "pelvis"),
	"leg_lower_HR": ((-0.083, 0.222, 0.045), (-0.084, 0.192, 0.0), "leg_upper_HR"),
	"leg_upper_HL": ((0.078, 0.198, 0.170), (0.083, 0.222, 0.045), "pelvis"),
	"leg_lower_HL": ((0.083, 0.222, 0.045), (0.084, 0.192, 0.0), "leg_upper_HL"),
}
bx.EYE_Y = -0.352
bx.EYE_ANGLE = 34.0
bx.TAIL_PATH = [((0, 0.272, 0.170), 0.088), ((0, 0.350, 0.152), 0.064), ((0, 0.440, 0.128), 0.048), ((0, 0.520, 0.106), 0.034),
				((0, 0.590, 0.086), 0.022), ((0, 0.640, 0.074), 0.013), ((0, 0.668, 0.068), 0.004)]


def build_tail(b, rng, lod=0):
	"""The otter's rudder: thick at the root, tapering to a point, a little flattened top to bottom. Smooth, no clumps."""
	pts = [Vector(p) for p, _ in bx.TAIL_PATH]
	angles = qa.ring_angles(8 if lod <= 1 else 6)
	rings = []
	for i, (p, r) in enumerate(bx.TAIL_PATH):
		a = pts[max(0, i - 1)]
		c = pts[min(len(pts) - 1, i + 1)]
		d = (c - a).normalized()
		up = (Z - d * Z.dot(d)).normalized()
		rings.append(section(pts[i], X, up, r, r * 0.72, r * 0.68, angles, [0.0] * len(angles), ex=0.9))
	qa.loft_quads(b, rings, bx.TAIL, cap0=False, cap1=True)


def build_fur(b, rng, lod):
	"""Short sleek coat: only a few cheek whisker pads (the paint carries the rest)."""
	if lod > 1:
		return
	for y, ang in ((-0.432, -20), (-0.425, -45)):
		for s in (1, -1):
			p, n = bx.body_point(y, ang)
			p.x *= s
			n.x *= s
			qa.tuft(b, p, n, Vector((0.8 * s, 0.4, -0.2)), 0.010, 0.022, bx.TUFT, rng=rng)


def build_claws(b, lod):
	return


bx.build_tail = build_tail
bx.build_fur = build_fur
bx.build_claws = build_claws

# ---- palette
C_DARK = (58, 40, 30)
C_BROWN = (88, 62, 44)
C_LIGHT = (122, 92, 66)
C_PALE = (176, 160, 136)
C_PALE_SHADE = (146, 130, 108)
C_NOSE = (24, 20, 18)


def paint(part, p, n):
	g = bx.grizzle
	if part == bx.EYE:
		return bx.C_EYE
	if part in (bx.EAR_L, bx.EAR_R):
		return g(p, Vector((0, 0, 1)), C_DARK, C_BROWN, C_LIGHT)
	if part == bx.TAIL:
		return g(p, Vector((0, 1, -0.2)), C_DARK, C_BROWN, C_LIGHT, bias=-0.05)
	if part in bx.LEG_PARTS:
		return g(p, Vector((0, 0.1, -1)), C_DARK, C_DARK, C_BROWN)
	if part == bx.TUFT:
		return g(p, Vector((0, 1, 0)), C_PALE_SHADE, C_PALE, C_PALE)
	if (p - bx.NOSE_TIP).length < 0.018 and n.y < 0.2:
		return C_NOSE
	zc, hw, hu, hd, _ = bx.trunk_frame(p.y)
	v = (p.z - zc) / (hu if p.z > zc else hd)
	v += (bx.value_noise3(p, 12.0, 4) - 0.5) * 0.15
	flow = Vector((0, 1, -0.2))
	if p.y < -0.16 and v < (-0.05 if p.y < -0.30 else -0.35):
		return g(p, flow, C_PALE_SHADE, C_PALE, C_PALE)            # pale chin, cheeks and throat
	if v < -0.55:
		return g(p, flow, C_BROWN, C_LIGHT, C_LIGHT)              # lighter belly
	if v > 0.5:
		return g(p, flow, C_DARK, C_DARK, C_BROWN)                # darker back
	return g(p, flow, C_DARK, C_BROWN, C_LIGHT)


bx.paint = paint
bx.C_GRIZ = C_BROWN

# ---- clips
WALK_SPEED, WALK_FRAMES = 1.0, 9
RUN_SPEED, RUN_FRAMES = 5.0, 9
IDLE_LEN, GRAZE_LEN, BITE_LEN = 4.0, 3.0, 0.5
ALERT_LEN, SWIM_LEN, FLOAT_LEN, ROLL_LEN = 3.0, 1.0, 6.0, 4.0
HURT_LEN, DEATH_LEN = 0.40, 1.20
rest_feet = bx.rest_feet


def walk_pose(t):
	"""The otter's humped walk: a 4-beat on short legs with the back arching up over the hips, head low, tail dragging."""
	T = WALK_FRAMES / bx.FPS
	ph = (t / T) % 1.0
	duty = 0.50
	half = WALK_SPEED * T * duty * 0.5
	starts = {"HL": 0.0, "FL": 0.25, "HR": 0.5, "FR": 0.75}
	rf = rest_feet()
	feet = {k: gait_foot(rf[k], ph, st, duty, half, 0.026, center_dy=0.006 if k[0] == "F" else -0.006) for k, st in starts.items()}
	w = 2 * math.pi * ph
	return {
		"pelvis_loc": Vector((0.004 * math.sin(w), 0, -0.022 + 0.004 * math.cos(2 * w))),
		"rot": {
			"pelvis": euler_q(pitch=-6.0, roll=3.0 * math.sin(w)),
			"spine": euler_q(pitch=10.0 + 2.0 * math.cos(2 * w), roll=-2.5 * math.sin(w)),
			"neck": euler_q(pitch=-2.0),
			"head": euler_q(pitch=2.0 + 1.5 * math.cos(2 * w)),
			"tail": euler_q(pitch=6.0, yaw=6.0 * math.sin(w)),
			"tail2": euler_q(pitch=4.0, yaw=8.0 * math.sin(w - 1.0)),
		},
		"feet": feet,
	}


def run_pose(t):
	"""Bounding lope: fore pair, then the hind pair landing where the fore feet were, the back bunching and stretching."""
	T = RUN_FRAMES / bx.FPS
	ph = (t / T) % 1.0
	duty = 0.14
	half = RUN_SPEED * T * duty * 0.5
	starts = {"HL": 0.0, "HR": 0.04, "FL": 0.50, "FR": 0.54}
	rf = rest_feet()
	feet = {k: gait_foot(rf[k], ph, st, duty, half, 0.05, center_dy=0.01 if k[0] == "F" else -0.01) for k, st in starts.items()}
	w = 2 * math.pi * ph
	flex = 18.0 * math.cos(w - 2 * math.pi * 0.80)
	return {
		"pelvis_loc": Vector((0, 0, -0.030 + 0.020 * (0.5 + 0.5 * math.cos(w - 2 * math.pi * 0.8)))),
		"rot": {
			"pelvis": euler_q(pitch=-flex * 0.5),
			"spine": euler_q(pitch=flex),
			"neck": euler_q(pitch=-flex * 0.3),
			"tail": euler_q(pitch=-4.0 + 10.0 * math.sin(w)),
			"tail2": euler_q(pitch=6.0 * math.sin(w - 1.0)),
		},
		"feet": feet,
	}


def idle_pose(t):
	w = 2 * math.pi * t / IDLE_LEN
	sniff = math.sin(2 * math.pi * t * 12 / IDLE_LEN) * (pulse(t, 0.6, 0.6) + pulse(t, 2.8, 0.6))
	return {
		"pelvis_loc": Vector((0, 0, -0.006)),
		"rot": {
			"neck": euler_q(pitch=-10.0 + 5.0 * math.sin(2 * w), yaw=22.0 * math.sin(w + 1.0)),
			"head": euler_q(pitch=-4.0 + 2.0 * sniff, yaw=12.0 * math.sin(w + 1.7)),
			"tail": euler_q(yaw=8.0 * math.sin(w)),
			"tail2": euler_q(yaw=10.0 * math.sin(w - 1.0)),
		},
	}


def graze_pose(t):
	"""Eating: head down working at food held under the fore paws, chewing with quick head tilts."""
	chew = math.sin(2 * math.pi * t * 8 / GRAZE_LEN)
	rf = rest_feet()
	feet = dict(rf)
	feet["FL"] = rf["FL"] + Vector((0.01, -0.03, 0.0))
	feet["FR"] = rf["FR"] + Vector((-0.01, -0.03, 0.0))
	return {
		"pelvis_loc": Vector((0, 0, -0.025)),
		"rot": {
			"spine": euler_q(pitch=10.0),
			"neck": euler_q(pitch=24.0 + 3.0 * chew),
			"head": euler_q(pitch=14.0 + 3.0 * chew, roll=8.0 * math.sin(2 * math.pi * t * 2 / GRAZE_LEN)),
			"tail": euler_q(yaw=6.0 * math.sin(2 * math.pi * t / GRAZE_LEN)),
		},
		"feet": feet,
	}


def alert_pose(t):
	"""The periscope: rears up on its hind legs and tail, body upright, fore paws tucked at the chest, head turning."""
	u = smoothstep(0.0, 0.18, t / ALERT_LEN) * (1.0 - smoothstep(0.88, 1.0, t / ALERT_LEN))
	look = math.sin(2 * math.pi * t * 1.5 / ALERT_LEN)
	return {
		"pelvis_loc": Vector((0, 0.03 * u, -0.025 * u)),
		"rot": {
			"pelvis": euler_q(pitch=-62.0 * u),
			"spine": euler_q(pitch=-14.0 * u),
			"neck": euler_q(pitch=46.0 * u, yaw=30.0 * look * u),
			"head": euler_q(pitch=26.0 * u, yaw=14.0 * look * u),
			"tail": euler_q(pitch=50.0 * u),
			"tail2": euler_q(pitch=14.0 * u),
			"ear_L": euler_q(pitch=8.0 * u),
			"ear_R": euler_q(pitch=8.0 * u),
		},
		"feet_local": {"FL": Vector((0.02, -0.06, -0.05)) * u + Vector((0, 0, -0.17)) * (1 - u),
					   "FR": Vector((-0.02, -0.06, -0.05)) * u + Vector((0, 0, -0.17)) * (1 - u)},
	}


def swim_pose(t):
	"""Surface swimming: body level and low, fore paws tucked, hind feet kicking in turn, the tail sculling."""
	w = 2 * math.pi * t / SWIM_LEN
	return {
		"pelvis_loc": Vector((0, 0, 0.0)),
		"rot": {
			"pelvis": euler_q(yaw=4.0 * math.sin(w), roll=3.0 * math.sin(w)),
			"spine": euler_q(yaw=-5.0 * math.sin(w)),
			"neck": euler_q(pitch=-10.0, yaw=3.0 * math.sin(w + 0.6)),
			"head": euler_q(pitch=-4.0),
			"tail": euler_q(pitch=4.0, yaw=14.0 * math.sin(w - 0.8)),
			"tail2": euler_q(yaw=20.0 * math.sin(w - 1.6)),
			"ear_L": euler_q(pitch=-20.0),
			"ear_R": euler_q(pitch=-20.0),
		},
		"feet_local": {
			"FL": Vector((0.01, -0.07, -0.09)), "FR": Vector((-0.01, -0.07, -0.09)),
			"HL": Vector((0.0, 0.05 + 0.06 * math.sin(w), -0.11 + 0.03 * math.cos(w))),
			"HR": Vector((0.0, 0.05 + 0.06 * math.sin(w + math.pi), -0.11 + 0.03 * math.cos(w + math.pi))),
		},
	}


def back_pose(t, length, z, wriggle):
	"""On its back: rolled over, fore paws folded on the chest, hind feet up, head lifted to look along the body."""
	w = 2 * math.pi * t / length
	return {
		"pelvis_loc": Vector((0, 0, z)),
		"rot": {
			"pelvis": euler_q(roll=180.0 + wriggle * 14.0 * math.sin(w * 3), pitch=-3.0),
			# upside down a + pitch lifts: chest and head raised to look along the belly
			"spine": euler_q(pitch=8.0, roll=-wriggle * 10.0 * math.sin(w * 3)),
			"neck": euler_q(pitch=30.0, yaw=10.0 * math.sin(w)),
			"head": euler_q(pitch=12.0, yaw=8.0 * math.sin(w + 0.7)),
			"tail": euler_q(pitch=-10.0, yaw=10.0 * math.sin(w * 2)),
			"tail2": euler_q(yaw=12.0 * math.sin(w * 2 - 0.8)),
		},
		"feet_local": {
			"FL": Vector((0.02, -0.08, -0.06)), "FR": Vector((-0.02, -0.08, -0.06)),
			"HL": Vector((0.02, 0.0, -0.10)), "HR": Vector((-0.02, 0.0, -0.10)),
		},
	}


def float_pose(t):
	"""Floating on its back in the water (Mark: "Otter should float on its back in the water"): belly up, fore paws on the
	chest rubbing now and then, hind feet out of the water, the tail sculling it slowly along. Bobs on the surface."""
	pose = back_pose(t, FLOAT_LEN, 0.010 * math.sin(2 * math.pi * t * 2 / FLOAT_LEN), 0.25)
	rub = pulse(t, 2.0, 1.4) * math.sin(2 * math.pi * t * 4)
	pose["feet_local"]["FL"] = pose["feet_local"]["FL"] + Vector((0.0, 0.015 * rub, 0.01 * rub))
	pose["feet_local"]["FR"] = pose["feet_local"]["FR"] + Vector((0.0, -0.015 * rub, 0.01 * rub))
	return pose


def roll_pose(t):
	"""On the bank: rolls over onto its back and wriggles (drying off), then rolls back onto its feet."""
	u = smoothstep(0.0, 0.18, t / ROLL_LEN) * (1.0 - smoothstep(0.82, 1.0, t / ROLL_LEN))
	pose = back_pose(t, ROLL_LEN, -0.180 + 0.180 * (1 - u) + 0.0, 1.0)
	q = euler_q(roll=180.0 * u + 14.0 * u * math.sin(2 * math.pi * t * 3 / ROLL_LEN))
	pose["rot"]["pelvis"] = q
	pose["pelvis_loc"] = Vector((0.06 * math.sin(math.pi * u), 0, -0.075 * u))
	for k in pose["feet_local"]:
		pose["feet_local"][k] = pose["feet_local"][k] * u + Vector((0, 0, -0.17)) * (1 - u)
	return pose


def hurt_pose(t):
	k = pulse(t, 0.0, HURT_LEN) if t < HURT_LEN else 0.0
	snap = math.sin(math.pi * min(1.0, t / 0.10)) if t < 0.10 else max(0.0, 1.0 - (t - 0.10) / 0.30)
	return {
		"pelvis_loc": Vector((0, 0.015 * snap, -0.015 * k)),
		"rot": {
			"pelvis": euler_q(roll=6.0 * snap),
			"spine": euler_q(pitch=-8.0 * snap, yaw=-10.0 * snap),
			"neck": euler_q(pitch=-10.0 * snap, yaw=-24.0 * snap),
			"tail": euler_q(pitch=-14.0 * k),
		},
	}


def death_pose(t):
	u = min(1.0, t / 0.9)
	roll = smoothstep(0.1, 0.8, u)
	head = smoothstep(0.5, 1.0, u)
	return {
		"pelvis_loc": Vector((-0.06 * roll, 0, -0.02 - 0.04 * roll)),
		"rot": {
			"pelvis": euler_q(roll=-84.0 * roll),
			"neck": euler_q(pitch=10.0 * head, roll=-10.0 * head),
			"head": euler_q(pitch=8.0 * head, roll=-12.0 * head),
			"tail": euler_q(pitch=6.0 * head),
		},
		"feet_local": {k: Vector((0.0, 0.0, -0.15)) for k in ("FL", "FR", "HL", "HR")},
	}


bx.CLIPS = [
	("idle", IDLE_LEN, idle_pose, 0.3, True, 0.0),
	("walk", WALK_FRAMES / bx.FPS, walk_pose, 0.2, True, WALK_SPEED),
	("run", RUN_FRAMES / bx.FPS, run_pose, 0.15, True, RUN_SPEED),
	("graze", GRAZE_LEN, graze_pose, 0.35, True, 0.0),
	("bite", BITE_LEN, bx.bite_pose, 0.08, False, 0.0),
	("alert", ALERT_LEN, alert_pose, 0.2, True, 0.0),
	("swim", SWIM_LEN, swim_pose, 0.3, True, 0.0),
	("float", FLOAT_LEN, float_pose, 0.6, True, 0.0),
	("roll", ROLL_LEN, roll_pose, 0.3, True, 0.0),
	("hurt", HURT_LEN, hurt_pose, 0.05, False, 0.0),
	("death", DEATH_LEN, death_pose, 0.1, False, 0.0),
]
bx.VMAT = bx.VMAT.replace("American badger (Blender/scripts/create_badger.py): grizzled coat strokes at 256 texels per metre, point filtered, soft quad normals.",
						  "River otter (Blender/scripts/create_otter.py): sleek coat strokes at 256 texels per metre, point filtered, soft quad normals.")

if __name__ == "__main__":
	argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
	bx.main(check_only=bool(argv) and argv[0] == "check", render_dir=argv[1] if len(argv) > 1 and argv[0] == "render" else None)
