"""Whitetail deer (buck) v3: the deer_v2 shape from create_deer.py rebuilt with four-sided faces, 256 texels per metre,
soft quad normals, and the full set of state + rest clips.

    "C:/Program Files/Blender Foundation/Blender 5.1/blender.exe" -b --python "Blender/scripts/create_whitetail.py"
    ... -- check          build + bake, print the IK report, write nothing
    ... -- render <dir>   also write preview PNGs and per-clip frame folders

create_deer.py stays the shared library (Builder, Poser, IK, painting, vmdl writer) and keeps the deer's proportions,
bones, coat paint and its idle / walk / run / graze / alert clips; this script owns the deer model itself since
2026-12-24 (Mark: "all the animals in clover hills need work too ... model them against those sample images").

Writes
  Assets/models/entities/deer_v3.fbx + animations/deer_v3@<clip>.fbx + deer_v3.vmdl (ScaleAndMirror 0.4, LODs 0/400/800/1200)
  Assets/materials/entities/deer_v3.png + .vmat         256 texels per metre, point filtered
  Blender/blenderprojects/entities/deer.blend

Look (whitetail photos): grey-brown to tan coat, white throat patch, white band behind the black nose and white eye
rings, white belly and inner legs, the tail brown on top and white beneath (flagged up when it runs), big ears,
a young buck's rack curving forward.

Clips, 30 fps: idle walk run graze alert (create_deer.py) + hurt, death, and the long rests from animal_behaviors.json:
  bed      lies down with the legs folded under, chewing its cud, ears turning
  scratch  stands on three legs and scratches behind its ear with a hind hoof
  stomp    the alarm: stamps a fore hoof twice, head bobbing, tail flared up (plays as a rest in an idle stint)
"""
import bpy, bmesh, math, os, sys
import numpy as np
from mathutils import Vector, Quaternion

sys.dont_write_bytecode = True
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import blend_beside  # noqa: E402
import create_deer as cd  # noqa: E402
from create_deer import (Builder, euler_q, pulse, smoothstep, section, sym_jitter, mirror_part, X, Y, Z,  # noqa: E402
						 TRUNK, LEG_FR, LEG_FL, LEG_HR, LEG_HL, TAIL, EAR_R, EAR_L, ANTLER, EYE)
from create_badger import pack_tight  # noqa: E402
import quad_animal as qa  # noqa: E402

NAME = "deer_v3"      # v3 = the 2026-12-24 four-sided-face pass (deer_v2 files deleted); the next is deer_v4
RIG = cd.RIG
FPS = cd.FPS
SEED = cd.SEED
TEXELS_PER_METRE = 256.0
BONES, LEGS = cd.BONES, cd.LEGS
TRUNK_CORNERS = {0: 14, 1: 12, 2: 10, 3: 8}
LEG_CORNERS = {0: 8, 1: 8, 2: 6, 3: 4}
KEY_RINGS_LOW = (0, 1, 2, 4, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 17)
LEG_KEYS_LOW = (0, 1, 2, 3, 4, 6, 7, 10)


# ------------------------------------------------------------------------------------------ geometry
def build_trunk(b, rng, lod):
	angles = qa.ring_angles(TRUNK_CORNERS[lod])
	src = cd.TRUNK_RINGS if lod <= 1 else [cd.TRUNK_RINGS[i] for i in KEY_RINGS_LOW]
	rings = []
	for i, (y, z, tilt, hw, hu, hd) in enumerate(src):
		if -0.76 < y < -0.38:
			# thicker neck: a buck's neck swells for the autumn rut (photos), deer_v2's read thin and long
			w = 1.0 + 0.16 * math.sin(math.pi * (y + 0.76) / 0.38)
			hw, hu, hd = hw * w, hu * (1.0 + (w - 1.0) * 0.5), hd * w
		t = math.radians(tilt)
		up = Vector((0, math.sin(t), math.cos(t)))
		jit = sym_jitter(rng, angles, 0.03 if 0 < i < len(src) - 1 else 0.0)
		rings.append(section(Vector((0, y, z)), X, up, hw, hu, hd, angles, jit))
	r0 = section(Vector((0, src[0][0] + 0.018, src[0][1])), X, Vector((0, -0.4, 0.92)), src[0][3] * 0.5, src[0][4] * 0.5,
				 src[0][5] * 0.5, angles, [0.0] * len(angles))
	tilt = math.radians(src[-1][2])
	r1 = section(cd.NOSE_TIP, X, Vector((0, math.sin(tilt), math.cos(tilt))), src[-1][3] * 0.8, src[-1][4] * 0.8,
				 src[-1][5] * 0.8, angles, [0.0] * len(angles))
	qa.loft_quads(b, [r0] + rings + [r1], TRUNK)


def build_leg(b, rng, spec, part, lod):
	angles = qa.ring_angles(LEG_CORNERS[lod])
	spec = spec if lod <= 1 else [spec[i] for i in LEG_KEYS_LOW]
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
			x = s[3] * math.copysign(abs(ca) ** 0.85, ca)
			v = (s[4] if sa > 0 else s[5]) * math.copysign(abs(sa) ** 0.85, sa)
			ring.append(pts[i] + out * (x * (1 + j)) + fwd * (v * (1 + j)))
		rings.append(ring)
	qa.loft_quads(b, rings, part, cap0=False, cap1=True)


def tube_q(b, pts, radii, part, k=4):
	"""A tapering four-sided tube with a small flat end (antler beams and tines)."""
	rings = []
	for i, p in enumerate(pts):
		a = pts[max(0, i - 1)]
		c = pts[min(len(pts) - 1, i + 1)]
		d = (c - a).normalized()
		u = Z if abs(d.dot(Z)) < 0.9 else Y
		e1 = d.cross(u).normalized()
		e2 = d.cross(e1).normalized()
		rings.append([p + e1 * (math.cos(2 * math.pi * j / k + 0.3 * i) * radii[i]) +
					  e2 * (math.sin(2 * math.pi * j / k + 0.3 * i) * radii[i]) for j in range(k)])
	qa.loft_quads(b, rings, part, cap0=False, cap1=True)


def build_tail(b, rng):
	"""Hangs down-back from the croup, flat and wide (it flags up white when the deer runs)."""
	spine = [Vector((0, 0.540, 0.845)), Vector((0, 0.582, 0.790)), Vector((0, 0.610, 0.725)), Vector((0, 0.626, 0.665)),
			 Vector((0, 0.630, 0.625))]
	widths = [0.040, 0.058, 0.055, 0.036, 0.014]
	thick = [0.030, 0.026, 0.022, 0.016, 0.008]
	angles = qa.ring_angles(6)
	rings = []
	for i, p in enumerate(spine):
		a = spine[max(0, i - 1)]
		c = spine[min(len(spine) - 1, i + 1)]
		d = (c - a).normalized()
		dors = (Y - d * Y.dot(d)).normalized()
		rings.append(section(p, X, dors, widths[i], thick[i], thick[i] * 0.8, angles, [0.0] * 6, ex=0.7))
	qa.loft_quads(b, rings, TAIL, cap0=False, cap1=True)


def build_antlers(b, rng, lod):
	o = Vector((0, 0.035, -0.047)) + cd.HOFF
	k = 4
	for s in (1, -1):
		def V(x, y, z):
			return Vector((x * s, y, z)) + o
		beam = [V(0.040, -0.715, 1.282), V(0.076, -0.702, 1.342), V(0.122, -0.714, 1.398), V(0.158, -0.760, 1.436),
				V(0.156, -0.828, 1.458), V(0.120, -0.884, 1.466)]
		tube_q(b, beam, [0.020, 0.018, 0.015, 0.013, 0.010, 0.006], ANTLER, k)
		if lod >= 2:
			continue
		for a, m, t, r in (((0.078, -0.706, 1.348), (0.076, -0.734, 1.392), (0.070, -0.752, 1.424), [0.009, 0.007, 0.004]),
						   ((0.138, -0.730, 1.416), (0.146, -0.742, 1.474), (0.140, -0.754, 1.520), [0.011, 0.009, 0.005]),
						   ((0.158, -0.792, 1.448), (0.155, -0.808, 1.502), (0.146, -0.820, 1.538), [0.010, 0.008, 0.004])):
			a, m, t = V(*a), V(*m), V(*t)
			tube_q(b, [a, a + (m - a) * 0.8, a + (t - a) * 0.75], r, ANTLER, k)


def build_eyes(b):
	for s in (1, -1):
		c = Vector((cd.EYE_POS.x * s, cd.EYE_POS.y, cd.EYE_POS.z))
		o = Vector((s, -0.35, 0.12)).normalized()
		up = (Z - o * Z.dot(o)).normalized()
		lat = up.cross(o).normalized()
		r = 0.016
		ring0 = [c + lat * r * 1.25, c + up * r * 0.8, c - lat * r * 1.1, c - up * r * 0.8]
		front = [q + o * 0.007 for q in [c + lat * r * 0.7, c + up * r * 0.45, c - lat * r * 0.6, c - up * r * 0.45]]
		back = [q - o * 0.012 for q in ring0]
		qa.loft_quads(b, [back, ring0, front], EYE, cap0=True, cap1=True)


def build_mesh(lod, mat):
	rng = np.random.default_rng(SEED)
	b = Builder()
	build_trunk(b, rng, lod)
	build_leg(b, rng, cd.FRONT_LEG, LEG_FR, lod)
	build_leg(b, rng, cd.HIND_LEG, LEG_HR, lod)
	mirror_part(b.bm, b.part, LEG_FR, LEG_FL)
	mirror_part(b.bm, b.part, LEG_HR, LEG_HL)
	build_tail(b, rng)
	if lod <= 2:
		cd.build_ear(b, 1, EAR_L)
		cd.build_ear(b, -1, EAR_R)
	if lod <= 1:
		build_eyes(b)
	build_antlers(b, rng, lod)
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


def fit_texel_density(obj):
	me = obj.data
	uv = me.uv_layers.active.data
	a3 = a2 = 0.0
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
	print(f"[{NAME}] surface {a3:0.3f} m2, uv fill {a2 * s * s * 100:0.1f} %, texture {size} px -> {TEXELS_PER_METRE:0.0f} texels / m")
	return size


# ------------------------------------------------------------------------------------------ coat
# Clover Hills deer wear the grey-brown winter coat of the reference photos (deer_v2's palette was the red summer coat).
WINTER = {
	"C_DORSAL": (98, 80, 62), "C_COAT": (140, 114, 86), "C_FLANK": (164, 138, 106), "C_CREAM": (204, 188, 160),
	"C_FACE": (126, 104, 84), "C_BRIDGE": (88, 70, 56), "C_LEG": (150, 124, 94), "C_LEG_LOW": (134, 112, 88),
}
DARK_FLAT = {cd.EYE, cd.ANTLER}


def hair_noise(p, flow, seed):
	"""Anisotropic value noise: long along the hair flow, fine across it -> hair strokes at 256 texels / m."""
	f = flow.normalized()
	a = f.cross(Z if abs(f.z) < 0.9 else X).normalized()
	c = f.cross(a).normalized()
	q = Vector((p.dot(f) * 36.0, p.dot(a) * 240.0, p.dot(c) * 240.0))
	return 0.8 * cd.value_noise3(q, 1.0, seed) + 0.2 * cd.value_noise3(p, 9.0, seed + 7)


THROAT_DIR = Vector((0, -0.84, -0.54))


def paint(part, p, n):
	col = cd.paint(part, p, n)
	if part == TRUNK and -0.72 < p.y < -0.56 and 0.92 < p.z < 1.10 and n.dot(THROAT_DIR) > 0.35 and abs(p.x) < 0.09:
		col = cd.C_WHITE                                    # the white throat patch, bigger than deer_v2's
	if part in DARK_FLAT or max(col) < 60:
		return col
	if part in cd.LEG_PARTS:
		flow = Vector((0, 0.15, -1))
	elif part == TAIL:
		flow = Vector((0, 0.3, -1))
	elif p.y < -0.45:
		flow = Vector((0, 0.5, -0.6)) if p.y > -0.65 or p.z < 0.94 else Vector((0, 1, 0.2))
	else:
		flow = Vector((0, 1, -0.25))
	k = 0.86 + 0.26 * hair_noise(p, flow, 3)
	return tuple(min(255.0, c * k) for c in col)


# ------------------------------------------------------------------------------------------ new clips
HURT_LEN = 0.40
DEATH_LEN = 1.40
BED_LEN = 6.0
SCRATCH_LEN = 3.0
STOMP_LEN = 2.0


def rest_feet():
	return {k: Vector(BONES[v[1]][1]) for k, v in LEGS.items()}


def hurt_pose(t):
	"""Hit: a hard flinch sideways and back, head thrown up, tail clamped."""
	k = pulse(t, 0.0, HURT_LEN) if t < HURT_LEN else 0.0
	snap = math.sin(math.pi * min(1.0, t / 0.10)) if t < 0.10 else max(0.0, 1.0 - (t - 0.10) / 0.30)
	return {
		"pelvis_loc": Vector((0.02 * snap, 0.04 * snap, -0.04 * k)),
		"rot": {
			"pelvis": euler_q(pitch=4.0 * snap, roll=6.0 * snap),
			"spine": euler_q(pitch=-6.0 * snap, roll=-5.0 * snap),
			"neck": euler_q(pitch=-16.0 * snap, yaw=-14.0 * snap),
			"head": euler_q(pitch=-8.0 * snap),
			"tail": euler_q(pitch=-20.0 * k),
			"ear_L": euler_q(pitch=-30.0 * k),
			"ear_R": euler_q(pitch=-30.0 * k),
		},
	}


def death_pose(t):
	"""The legs buckle (fronts first), it sinks and rolls onto its side, the long neck and head going down last."""
	u = min(1.0, t / 1.1)
	front = smoothstep(0.0, 0.30, u)
	buckle = smoothstep(0.05, 0.40, u)
	roll = smoothstep(0.25, 0.85, u)
	head = smoothstep(0.55, 1.0, u)
	q = euler_q(roll=-80.0 * roll, pitch=6.0 * front * (1.0 - roll))
	return {
		"pelvis_loc": Vector((-0.22 * roll, 0.0, -0.20 * buckle - 0.36 * roll)),
		"rot": {
			"pelvis": q,
			"spine": euler_q(pitch=4.0 * buckle),
			"neck": euler_q(pitch=30.0 * head + 10.0 * front, roll=-12.0 * head),
			"head": euler_q(pitch=18.0 * head, roll=-16.0 * head),
			"tail": euler_q(pitch=-10.0),
			"ear_L": euler_q(pitch=-24.0 * head),
			"ear_R": euler_q(pitch=-24.0 * head),
		},
		"feet_local": {k: Vector((0.0, 0.05 if k[0] == "F" else -0.05, -0.66 + 0.12 * buckle)) for k in ("FL", "FR", "HL", "HR")},
	}


def bed_pose(t):
	"""Bedded down: lying on its brisket with the legs folded under, head up, chewing its cud, ears turning."""
	chew = math.sin(2 * math.pi * t * 9 / BED_LEN)
	look = math.sin(2 * math.pi * t / BED_LEN)
	return {
		"pelvis_loc": Vector((0.03, 0.0, -0.505)),
		"rot": {
			"pelvis": euler_q(roll=8.0, pitch=2.0),
			"spine": euler_q(roll=-4.0, pitch=1.0 + 0.8 * math.sin(2 * math.pi * t * 2 / BED_LEN)),
			"neck": euler_q(pitch=-6.0, yaw=12.0 * look),
			"head": euler_q(pitch=4.0 + 1.5 * chew, yaw=8.0 * look),
			"tail": euler_q(pitch=-6.0),
			"ear_L": euler_q(yaw=-30.0 * pulse(t, 1.8, 0.5)),
			"ear_R": euler_q(yaw=30.0 * pulse(t, 4.1, 0.5)),
		},
		# legs folded flat under the body, in the body bones' own frame (quad_animal.BodyPoser)
		"feet_local": {
			"FL": Vector((0.02, -0.30, -0.27)), "FR": Vector((-0.02, -0.20, -0.30)),
			"HL": Vector((0.08, -0.36, -0.24)), "HR": Vector((-0.02, -0.40, -0.26)),
		},
	}


SCRATCH_YAW = float(os.environ.get("SCRATCH_YAW", "135"))


def scratch_pose(t):
	"""Stands on three legs, swings its head back along its left flank and low, and scratches behind the ear with the
	left hind hoof brought forward under the belly."""
	u = smoothstep(0.0, 0.25, t / SCRATCH_LEN) * (1.0 - smoothstep(0.80, 1.0, t / SCRATCH_LEN))
	rub = math.sin(2 * math.pi * t * 9 / SCRATCH_LEN)
	rf = rest_feet()
	hoof = Vector((0.26, -0.10, 0.60)) + Vector((0.0, 0.03 * rub, 0.025 * rub))
	return {
		"pelvis_loc": Vector((-0.04 * u, 0.0, -0.07 * u)),
		"rot": {
			"pelvis": euler_q(roll=-5.0 * u, yaw=8.0 * u),
			"spine": euler_q(yaw=18.0 * u, roll=-3.0 * u),
			"neck": euler_q(pitch=34.0 * u, yaw=SCRATCH_YAW * u, roll=-18.0 * u),
			"head": euler_q(pitch=10.0 * u, yaw=30.0 * u, roll=-40.0 * u),
			"tail": euler_q(pitch=-4.0, yaw=8.0 * rub * u),
			"ear_L": euler_q(pitch=-30.0 * u),
		},
		"feet": {"HL": rf["HL"].lerp(hoof, u)},
	}


def stomp_pose(t):
	"""Alarm stomp: the head bobs down and up, the right fore hoof stamps twice, the tail flares up white."""
	rf = rest_feet()
	lift = max(pulse(t, 0.25, 0.30), pulse(t, 0.85, 0.30))
	bob = pulse(t, 1.30, 0.40)
	return {
		"pelvis_loc": Vector((0, 0.0, -0.01)),
		"rot": {
			"neck": euler_q(pitch=-14.0 + 30.0 * bob),
			"head": euler_q(pitch=-6.0 + 10.0 * bob),
			"tail": euler_q(pitch=-110.0 * smoothstep(0.1, 0.4, t / STOMP_LEN)),
			"ear_L": euler_q(pitch=10.0),
			"ear_R": euler_q(pitch=10.0),
		},
		"feet": {"FR": rf["FR"] + Vector((0, -0.02 * lift, 0.16 * lift))},
	}


CLIPS = [
	# name, seconds, pose fn, fade, loop, speed
	("idle", cd.IDLE_LEN, cd.idle_pose, 0.3, True, 0.0),
	("walk", cd.WALK_FRAMES / FPS, cd.walk_pose, 0.2, True, cd.WALK_SPEED),
	("run", cd.RUN_FRAMES / FPS, cd.run_pose, 0.15, True, cd.RUN_SPEED),
	("graze", cd.GRAZE_LEN, cd.graze_pose, 0.4, True, 0.0),
	("alert", cd.ALERT_LEN, cd.alert_pose, 0.25, True, 0.0),
	("hurt", HURT_LEN, hurt_pose, 0.05, False, 0.0),
	("death", DEATH_LEN, death_pose, 0.1, False, 0.0),
	("bed", BED_LEN, bed_pose, 0.6, True, 0.0),
	("scratch", SCRATCH_LEN, scratch_pose, 0.3, True, 0.0),
	("stomp", STOMP_LEN, stomp_pose, 0.15, True, 0.0),
]

VMAT = """// Whitetail deer (Blender/scripts/create_whitetail.py): coat at 256 texels per metre, point filtered, soft quad normals.
Layer0
{
	shader "shaders/pixel_lit.shader"

	PixelRoughness "0.950"
	PixelFlatShading "0.000"
	TextureColor "materials/entities/{name}.png"
}
"""


# ------------------------------------------------------------------------------------------ previews
def render_previews(rig, meshes, tex_path, out_dir):
	os.makedirs(out_dir, exist_ok=True)
	img = bpy.data.images.load(tex_path)
	mat = meshes[0].data.materials[0]
	mat.use_nodes = True
	nt = mat.node_tree
	tn = nt.nodes.new("ShaderNodeTexImage")
	tn.image = img
	tn.interpolation = "Closest"
	nt.links.new(tn.outputs["Color"], nt.nodes.get("Principled BSDF").inputs["Base Color"])
	for m in meshes[1:]:
		m.hide_render = True
	sc = bpy.context.scene
	sc.render.engine = "BLENDER_WORKBENCH"
	sc.display.shading.light = "STUDIO"
	sc.display.shading.color_type = "TEXTURE"
	sc.display.shading.show_shadows = True
	sc.view_settings.exposure = 0.85
	sc.render.resolution_x, sc.render.resolution_y = 900, 640
	world = bpy.data.worlds.new("w")
	sc.world = world
	world.color = (0.66, 0.70, 0.62)
	cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
	cam.data.lens = 60
	sc.collection.objects.link(cam)
	sc.camera = cam
	rig.animation_data.action = None
	for pb in rig.pose.bones:
		pb.rotation_quaternion = Quaternion()
		pb.location = Vector()
	bpy.context.view_layer.update()

	def aim(pos, target):
		cam.location = pos
		cam.rotation_euler = (target - pos).to_track_quat("-Z", "Y").to_euler()
	target = Vector((0, -0.15, 0.70))
	for name, pos in {"side": Vector((-5.0, -0.15, 1.0)), "front34": Vector((-3.4, -3.6, 1.6)),
					  "rear34": Vector((3.0, 3.6, 1.8)), "head": Vector((-1.2, -1.9, 1.3))}.items():
		aim(pos, Vector((0, -0.75, 1.05)) if name == "head" else target)
		sc.render.filepath = os.path.join(out_dir, f"{NAME}_{name}.png")
		bpy.ops.render.render(write_still=True)
	sc.render.resolution_x = sc.render.resolution_y = 480
	for clip, length, *_ in CLIPS:
		act = bpy.data.actions.get(clip)
		rig.animation_data.action = act
		rig.animation_data.action_slot = act.slots[0]
		n = int(round(length * FPS))
		step = max(1, n // 30)
		folder = os.path.join(out_dir, clip)
		os.makedirs(folder, exist_ok=True)
		aim(Vector((-4.6, -1.8, 1.4)), target)
		for k in range(0, n, step):
			sc.frame_set(k + 1)
			sc.render.filepath = os.path.join(folder, f"frame_{k:03d}.png")
			bpy.ops.render.render(write_still=True)


# ------------------------------------------------------------------------------------------ main
def main(check_only=False, render_dir=None):
	bpy.ops.wm.read_factory_settings(use_empty=True)
	sc = bpy.context.scene
	sc.render.fps = FPS
	mat = bpy.data.materials.new(NAME)
	rig = cd.build_armature()
	meshes = [build_mesh(l, mat) for l in range(4)]
	cd.unwrap(meshes[0])
	pack_tight(meshes[0])
	tex = fit_texel_density(meshes[0])
	for m in meshes[1:]:
		cd.lod_uvs_from(meshes[0], m)
	for m in meshes:
		cd.skin(m, rig)
	poser = qa.BodyPoser(rig, BONES, LEGS)
	tex_path = os.path.join(cd.MAT_DIR, NAME + ".png")
	if not check_only:
		cd.TEX = tex
		for k, v in WINTER.items():
			setattr(cd, k, v)
		cd.write_png(tex_path, cd.paint_texture(meshes, paint_fn=paint, grain_sigma=1.6))
		with open(os.path.join(cd.MAT_DIR, NAME + ".vmat"), "w", newline="\n") as f:
			f.write(VMAT.replace("{name}", NAME))
		bpy.ops.object.select_all(action="DESELECT")
		for o in [rig] + meshes:
			o.select_set(True)
		bpy.context.view_layer.objects.active = rig
		blend_beside.export_fbx(
			filepath=os.path.join(cd.MODEL_DIR, NAME + ".fbx"), use_selection=True, object_types={"ARMATURE", "MESH"},
			add_leaf_bones=False, bake_anim=False, mesh_smooth_type="OFF", path_mode="STRIP", embed_textures=False,
			apply_unit_scale=True, apply_scale_options="FBX_SCALE_NONE", bake_space_transform=False,
			axis_forward="-Z", axis_up="Y", use_armature_deform_only=False)
	for name, length, fn, _, loop, speed in CLIPS:
		action, n = cd.bake_clip(rig, poser, name, length, fn, loop=loop, tag=NAME)
		if speed > 0.0:
			cd.foot_slide_report(rig, poser, name, n, speed, tag=NAME)
		if not check_only:
			cd.export_clip(rig, os.path.join(cd.ANIM_DIR, f"{NAME}@{name}.fbx"))
	if check_only:
		return
	cd.write_vmdl(NAME, [m.name for m in meshes], [0.0, 400.0, 800.0, 1200.0], [(c[0], c[3], c[4]) for c in CLIPS], 0.4,
				  "Blender metres export as 100 u/m; 0.4 gives the project's 40 u/m for mesh and clips (shoulder ~39 u).",
				  f"materials/entities/{NAME}.vmat", f"{NAME}.vmat")
	if render_dir:
		render_previews(rig, meshes, tex_path, render_dir)
	rig.animation_data.action = None
	for pb in rig.pose.bones:
		pb.rotation_quaternion = Quaternion()
		pb.location = Vector()
	if os.path.exists(cd.BLEND):
		os.remove(cd.BLEND)
	bpy.ops.wm.save_as_mainfile(filepath=cd.BLEND)


if __name__ == "__main__":
	argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
	main(check_only=bool(argv) and argv[0] == "check", render_dir=argv[1] if len(argv) > 1 and argv[0] == "render" else None)
