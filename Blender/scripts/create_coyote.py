"""Coyote: the fox generator (create_fox.py) reshaped and repainted, drawn 1.35x the fox's size.

    "C:/Program Files/Blender Foundation/Blender 5.1/blender.exe" -b --python "Blender/scripts/create_coyote.py"
    ... -- check | -- render <dir>      as create_fox.py

Mark 2026-12-24: sample models for every animal he has listed, with all state animations, plus "a howl animation for the
coyote". animal_behaviors.json "coyote" already existed (harass behaviour, 3.0 / 7.5 / 1.2 m/s) with no model or prefab.

Writes coyote_v1.fbx / .vmdl / animations/coyote_v1@<clip>.fbx, materials/entities/coyote_v1.png + .vmat and
Blender/blenderprojects/entities/coyote.blend (see canid_variant.py for how the scale works).

Look (photos of coyotes): leaner and greyer than a fox, grizzled grey-buff coat with a darker saddle, tawny-rufous
ears, muzzle and legs (no black socks), pale throat and belly, a narrower muzzle, smaller ears for its size, and a
thinner bushy tail carried low with a black tip. Shoulder ~0.55 m.

Clips: the fox's set (idle, trot walk, run, sneak, graze, bite, alert, curl, sit, pounce, hurt, death) + howl
(sits, nose to the sky, rising notes).
"""
import bpy  # noqa: F401  (loads mathutils)
import math, os, sys
from mathutils import Vector

sys.dont_write_bytecode = True
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import create_fox as fx  # noqa: E402
import canid_variant as cv  # noqa: E402
from create_deer import value_noise3  # noqa: E402

SCALE = 1.35
cv.setup(fx, SCALE, "coyote_v1", "coyote", "coyote.blend", 83, walk_mps=3.0, run_mps=7.5, sneak_mps=1.2)

# ---- shape tweaks (fox-sized metres): narrower, longer muzzle; smaller ears; thinner tail hung lower
fx.TRUNK_RINGS = [(y, z, tilt, hw * (0.86 if y < -0.33 else 0.96), hu, hd) for (y, z, tilt, hw, hu, hd) in fx.TRUNK_RINGS]
fx.TRUNK_RINGS[-1] = (-0.430, 0.431, -10, 0.013, 0.015, 0.015)
fx.TRUNK_RINGS[-2] = (-0.398, 0.439, -10, 0.021, 0.024, 0.024)
fx.NOSE_TIP = Vector((0.0, -0.444, 0.428))
cv.scale_bone(fx, "head", tail=fx.NOSE_TIP.to_tuple())
cv.shorten_ears(fx, 0.80)
fx.TAIL_PATH = [((0, 0.262, 0.396), 0.026), ((0, 0.318, 0.370), 0.040), ((0, 0.388, 0.326), 0.048), ((0, 0.452, 0.286), 0.049),
				((0, 0.512, 0.250), 0.043), ((0, 0.560, 0.226), 0.030), ((0, 0.590, 0.214), 0.010)]
cv.scale_bone(fx, "tail", head=(0, 0.262, 0.392), tail=(0, 0.430, 0.296))
cv.scale_bone(fx, "tail2", head=(0, 0.430, 0.296), tail=(0, 0.590, 0.214))
fx.TAIL_TIP = Vector((0.0, 0.590, 0.214))

# ---- palette
C_DARK = (92, 80, 66)
C_COAT = (148, 126, 98)
C_LIGHT = (196, 178, 144)
C_SADDLE = (78, 68, 58)
C_TAWNY = (158, 120, 84)
C_TAWNY_DARK = (116, 86, 60)
C_CREAM = (220, 210, 188)
C_CREAM_SHADE = (186, 176, 154)
C_BLACK = (30, 25, 22)
fx.C_COAT = C_COAT
fx.C_EYE = (176, 136, 60)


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
		if p.y > 0.548:
			return C_BLACK                                                        # the black tip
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
			return g(p, Vector((0, 1, 0.3)), C_TAWNY_DARK, C_TAWNY, C_LIGHT)      # tawny muzzle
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

HOWL_LEN = 6.0
howl_pose = cv.howl_pose_factory(fx, HOWL_LEN)
fx.CLIPS = [c for c in fx.CLIPS if c[0] != "walk" and c[0] != "run" and c[0] != "sneak"] + [
	("walk", fx.WALK_FRAMES / fx.FPS, fx.walk_pose, 0.2, True, fx.WALK_SPEED),
	("run", fx.RUN_FRAMES / fx.FPS, fx.run_pose, 0.15, True, fx.RUN_SPEED),
	("sneak", fx.SNEAK_FRAMES / fx.FPS, fx.sneak_pose, 0.25, True, fx.SNEAK_SPEED),
	("howl", HOWL_LEN, howl_pose, 0.4, True, 0.0),
]
fx.VMAT = fx.VMAT.replace("Red fox (Blender/scripts/create_fox.py): coat strokes + spots at 128 texels per metre, point filtered, faceted.",
						  "Coyote (Blender/scripts/create_coyote.py): grizzled coat at 256 texels per world metre, point filtered, soft quad normals.")

if __name__ == "__main__":
	argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
	fx.main(check_only=bool(argv) and argv[0] == "check", render_dir=argv[1] if len(argv) > 1 and argv[0] == "render" else None)
	if not (argv and argv[0] == "check"):
		cv.fix_vmdl_scale(fx)
