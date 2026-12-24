"""Grey wolf: the fox generator (create_fox.py) reshaped and repainted, drawn 1.8x the fox's size.

    "C:/Program Files/Blender Foundation/Blender 5.1/blender.exe" -b --python "Blender/scripts/create_wolf.py"
    ... -- check | -- render <dir>      as create_fox.py

Mark 2026-12-24: sample models for every animal he has listed, with all state animations, and "We need a howl for the
wolf" (animation and sound: the howl rest plays sounds/animals/wolf_howl.sound, Tools/world_sounds/generate_howls.py).
animal_behaviors.json "wolf" already existed (predator, 1.2 / 8.8 / 1.9 m/s) with no model or prefab.

Writes wolf_v1.fbx / .vmdl / animations/wolf_v1@<clip>.fbx, materials/entities/wolf_v1.png + .vmat and
Blender/blenderprojects/entities/wolf.blend (see canid_variant.py for how the scale works).

Look (photos of grey wolves): big and deep-chested, a thick neck ruff, a broad head with a blunt muzzle and short
rounded ears, grizzled grey with a darker saddle, buff legs and ear backs, pale cheeks, throat and belly, a thick tail
hanging straight down with a dark tip. Shoulder ~0.72 m.

Clips: idle, walk (a slow 4-beat walk: the json walk is 1.2 m/s, too slow for the fox's trot), run, sneak, graze, bite,
alert, curl, sit, hurt, death, and howl (sits, nose to the sky). No mousing pounce.
"""
import bpy  # noqa: F401  (loads mathutils)
import math, os, sys
from mathutils import Vector

sys.dont_write_bytecode = True
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import create_fox as fx  # noqa: E402
import canid_variant as cv  # noqa: E402
from create_deer import value_noise3, gait_foot, euler_q  # noqa: E402

SCALE = 1.8
cv.setup(fx, SCALE, "wolf_v1", "wolf", "wolf.blend", 97, walk_mps=1.2, run_mps=8.8, sneak_mps=1.9)

# ---- shape tweaks (fox-sized metres): thick ruffed neck, broad head, blunt muzzle, short ears, thicker legs, hanging tail


def widen(y):
	if -0.25 < y < -0.14:
		return 1.28, 1.15
	if -0.35 < y <= -0.25:
		return 1.14, 1.06
	if y <= -0.35:
		return 1.18, 1.08
	return 1.06, 1.04


rings = []
for (y, z, tilt, hw, hu, hd) in fx.TRUNK_RINGS:
	kw, kh = widen(y)
	rings.append((y, z, tilt, hw * kw, hu * kh, hd * kh))
fx.TRUNK_RINGS = rings
fx.TRUNK_RINGS[-1] = (-0.412, 0.432, -10, 0.019, 0.019, 0.019)
fx.NOSE_TIP = Vector((0.0, -0.424, 0.430))
cv.scale_bone(fx, "head", tail=fx.NOSE_TIP.to_tuple())
cv.shorten_ears(fx, 0.70)
fx.FRONT_LEG = [(x, y, z, w * 1.15, f * 1.15, b * 1.15) for (x, y, z, w, f, b) in fx.FRONT_LEG]
fx.HIND_LEG = [(x, y, z, w * 1.15, f * 1.15, b * 1.15) for (x, y, z, w, f, b) in fx.HIND_LEG]
fx.TAIL_PATH = [((0, 0.262, 0.394), 0.030), ((0, 0.300, 0.362), 0.044), ((0, 0.335, 0.310), 0.052), ((0, 0.360, 0.252), 0.052),
				((0, 0.376, 0.200), 0.044), ((0, 0.385, 0.160), 0.030), ((0, 0.388, 0.138), 0.010)]
cv.scale_bone(fx, "tail", head=(0, 0.262, 0.392), tail=(0, 0.345, 0.290))
cv.scale_bone(fx, "tail2", head=(0, 0.345, 0.290), tail=(0, 0.388, 0.140))
fx.TAIL_TIP = Vector((0.0, 0.388, 0.140))

# ---- palette
C_DARK = (72, 70, 66)
C_COAT = (130, 126, 118)
C_LIGHT = (190, 186, 176)
C_SADDLE = (50, 48, 46)
C_TAWNY = (162, 150, 130)
C_TAWNY_DARK = (112, 104, 92)
C_CREAM = (218, 212, 198)
C_CREAM_SHADE = (184, 178, 164)
C_BLACK = (30, 28, 26)
fx.C_COAT = C_COAT
fx.C_EYE = (190, 150, 66)


def paint(part, p, n):
	g = fx.grizzle
	if part == fx.EYE:
		c, nn = fx.body_point(fx.EYE_Y, fx.EYE_ANGLE)
		return fx.C_PUPIL if abs(abs(p.x) - abs(c.x)) < 0.003 and n.y < -0.5 else fx.C_EYE
	if part in (fx.EAR_L, fx.EAR_R):
		if n.y < -0.25:
			h, t, _ = fx.BONES["ear_L" if part == fx.EAR_L else "ear_R"]
			if abs(abs(p.x) - abs((h[0] + t[0]) * 0.5)) > 0.013 or p.z > t[2] - 0.014:
				return g(p, Vector((0, 0, 1)), C_TAWNY_DARK, C_TAWNY, C_LIGHT)    # tawny rim
			return g(p, Vector((0, 0, 1)), C_CREAM_SHADE, C_CREAM, C_CREAM)       # pale fur inside
		return g(p, Vector((0, 0, 1)), C_TAWNY_DARK, C_TAWNY, C_LIGHT)            # tawny ear backs
	if part == fx.TAIL:
		if p.z < 0.175:
			return C_SADDLE                                                       # the dark tip
		if n.z > 0.40 and (p.y < 0.36 or value_noise3(p, 30.0, 8) > 0.6):
			return g(p, Vector((0, 1, -0.4)), C_SADDLE, C_DARK, C_COAT)           # dark spot / line along the top
		if n.z < -0.3:
			return g(p, Vector((0, 1, -0.4)), C_CREAM_SHADE, C_LIGHT, C_CREAM)
		return g(p, Vector((0, 1, -0.4)), C_DARK, C_COAT, C_LIGHT)
	if part == fx.RUFF:
		return g(p, Vector((0, 0.5, -1)), C_CREAM_SHADE, C_LIGHT, C_CREAM)
	if part in fx.LEG_PARTS:
		flow = Vector((0, 0.1, -1))
		front = part in (fx.LEG_FR, fx.LEG_FL)
		inward = -n.x if part in (fx.LEG_FL, fx.LEG_HL) else n.x          # normal pointing at the midline
		if inward > 0.55:
			return g(p, flow, C_CREAM_SHADE, C_CREAM, C_CREAM)
		if front and n.y < -0.2 and 0.08 < p.z < 0.22:
			return g(p, flow, C_SADDLE, C_TAWNY_DARK, C_TAWNY)                    # the dark line down the fore leg
		return g(p, flow, C_TAWNY_DARK, C_TAWNY, C_LIGHT)
	if (p - fx.NOSE_TIP).length < 0.012:
		return fx.C_NOSE
	zc, hw, hu, hd, _ = fx.trunk_frame(p.y)
	v = (p.z - zc) / (hu if p.z > zc else hd)
	v += (value_noise3(p, 8.0, 1) - 0.5) * 0.12
	if p.y < -0.270:
		if v < -0.05 - 0.6 * max(0.0, (p.y + 0.30) / -0.13):
			return g(p, Vector((0, 1, 0)), C_CREAM_SHADE, C_CREAM, C_CREAM)       # pale lips, chin and cheeks
		if p.y < -0.33:
			return g(p, Vector((0, 1, 0.3)), C_DARK, C_COAT, C_LIGHT)                # grey muzzle top
		return g(p, Vector((0, 1, 0.3)), C_DARK, C_COAT, C_LIGHT, bias=0.04)
	flow = Vector((0, 1, -0.2 - 0.5 * max(0.0, -v)))
	if v < -0.45 and p.y < -0.06:
		return g(p, flow, C_CREAM_SHADE, C_CREAM, C_CREAM)                        # pale throat and chest
	if v < -0.60:
		return g(p, flow, C_CREAM_SHADE, C_CREAM_SHADE, C_LIGHT)                  # pale belly
	if v < -0.25:
		return g(p, flow, C_TAWNY_DARK, C_TAWNY, C_LIGHT)                         # tawny lower flanks
	if v > 0.55:
		return g(p, flow, C_SADDLE, C_DARK, C_COAT)                               # the dark grizzled saddle
	return g(p, flow, C_DARK, C_COAT, C_LIGHT)


fx.paint = paint
cv.smooth_grizzle(fx)

WALK_FRAMES = 16


def walk_pose(t):
	"""A wolf's slow walk: 4-beat, level back, head carried low and steady, the tail hanging."""
	T = WALK_FRAMES / fx.FPS
	ph = (t / T) % 1.0
	duty = 0.62
	half = fx.WALK_SPEED * T * duty * 0.5
	starts = {"HL": 0.0, "FL": 0.25, "HR": 0.5, "FR": 0.75}
	rf = fx.rest_feet()
	feet = {k: gait_foot(rf[k], ph, st, duty, half, 0.045 if k[0] == "F" else 0.040,
						 center_dy=0.010 if k[0] == "F" else -0.008) for k, st in starts.items()}
	w = 2 * math.pi * ph
	return {
		"pelvis_loc": Vector((0.004 * math.sin(w), 0, -0.022 + 0.005 * math.cos(2 * w))),
		"rot": {
			"pelvis": euler_q(roll=2.0 * math.sin(w), yaw=1.5 * math.sin(w)),
			"spine": euler_q(roll=-1.5 * math.sin(w)),
			"neck": euler_q(pitch=12.0 + 2.0 * math.cos(2 * w + 0.5)),
			"head": euler_q(pitch=-6.0 - 2.0 * math.cos(2 * w + 0.5)),
			"tail": euler_q(pitch=4.0, yaw=4.0 * math.sin(w)),
			"tail2": euler_q(yaw=5.0 * math.sin(w - 0.8)),
		},
		"feet": feet,
	}


HOWL_LEN = 6.0
howl_pose = cv.howl_pose_factory(fx, HOWL_LEN)
fx.CLIPS = [c for c in fx.CLIPS if c[0] not in ("walk", "run", "sneak", "pounce")] + [
	("walk", WALK_FRAMES / fx.FPS, walk_pose, 0.25, True, fx.WALK_SPEED),
	("run", fx.RUN_FRAMES / fx.FPS, fx.run_pose, 0.15, True, fx.RUN_SPEED),
	("sneak", fx.SNEAK_FRAMES / fx.FPS, fx.sneak_pose, 0.25, True, fx.SNEAK_SPEED),
	("howl", HOWL_LEN, howl_pose, 0.4, True, 0.0),
]
fx.VMAT = fx.VMAT.replace("Red fox (Blender/scripts/create_fox.py): coat strokes + spots at 128 texels per metre, point filtered, faceted.",
						  "Grey wolf (Blender/scripts/create_wolf.py): grizzled coat at 256 texels per world metre, point filtered, soft quad normals.")

if __name__ == "__main__":
	argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
	fx.main(check_only=bool(argv) and argv[0] == "check", render_dir=argv[1] if len(argv) > 1 and argv[0] == "render" else None)
	if not (argv and argv[0] == "check"):
		cv.fix_vmdl_scale(fx)
