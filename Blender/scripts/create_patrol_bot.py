"""Ascendant Patrol unit (EnemyType.PatrolBot): a robot body on the player skeleton, so every player / feral clip and
the feral state machine drive it unchanged (EntityCombat.OwnBody.cs row "PatrolBot").

    "C:/Program Files/Blender Foundation/Blender 5.1/blender.exe" -b --python "Blender/scripts/create_patrol_bot.py"
    ... -- render <dir>      also render stills and a few clips borrowed from models/player/body/animations

Mark 2026-12-24: "add some sample models for all the robot types, entity types I've listed up including all animations
for the entity states". The design doc (Types): "Ascended are advanced robotic enforcers deployed by the people above,
carrying out specialized tasks to expand, maintain, and protect their civilization"; Patrol is the first Ascendant.
Until now the patrol bot borrowed the scav's body.

Writes Assets/models/entity/patrol_body/patrol_body_v1.{fbx,blend,png,vmat,vmdl}. The vmdl is player_body_v3.vmdl
with the names and folder swapped, like create_player_variants.build_feral.

Look (my take, no concept art in text): a lean armoured sentry the player's height, off-white shell plates with panel
lines over gunmetal joints, a helmet with one wide cyan visor slit, a glowing cyan core in the chest, a short antenna,
segmented abdomen, shin guards and block feet. Every plate is rigid on one bone (machines do not bend); joints are dark
balls and pistons, so the plates part and meet as it moves instead of stretching. Four-sided faces throughout.
"""
import bpy, bmesh, math, os, re, sys
import numpy as np
from mathutils import Vector

sys.dont_write_bytecode = True
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import blend_beside  # noqa: E402
import create_deer as cd  # noqa: E402
import quad_animal as qa  # noqa: E402
from create_deer import section, X, Y, Z  # noqa: E402

REPO = cd.ROOT
NAME = "patrol_body_v1"     # the next iteration is patrol_body_v2 and deletes these files
REL = "models/entity/patrol_body"
OUT = os.path.join(REPO, "Assets", *REL.split("/"))
SRC_BLEND = os.path.join(REPO, "Assets", "models", "entity", "boneback_body", "boneback_body_v1.blend")
SRC_VMDL = os.path.join(REPO, "Assets", "models", "player", "body", "player_body_v3.vmdl")
ANIM_DIR = os.path.join(REPO, "Assets", "models", "player", "body", "animations")
TEXELS_PER_METRE = 256.0
SHELL, DARK, GLOW, ACCENT = range(4)
CORNERS = {0: 8, 1: 6, 2: 4, 3: 4}   # corners per ring; LOD3 also drops fingers, antenna and the abdomen bands

EXTRAS = []                     # callables (mesh, lod, corners) a variant appends
ANTENNA = True                  # a variant can drop the patrol unit's antenna
C_SHELL = (214, 218, 222)
C_SHELL_SHADE = (176, 182, 190)
C_LINE = (96, 102, 112)
C_DARK = (48, 52, 58)
C_DARK_HI = (78, 84, 92)
C_GLOW = (90, 226, 246)
C_GLOW_CORE = (200, 250, 255)
C_ACCENT = (232, 136, 40)


class Mesh:
	def __init__(self):
		self.bm = bmesh.new()
		self.part = self.bm.faces.layers.int.new("part")
		self.bone = self.bm.faces.layers.int.new("bone")
		self.bones = []

	def bone_id(self, name):
		if name not in self.bones:
			self.bones.append(name)
		return self.bones.index(name)

	def loft(self, rings, part, bone, cap0=True, cap1=True):
		"""qa.loft_quads' side walls, then caps fanned as four-sided faces from the ring's first corner (rings here always
		have an even number of corners), so the robot has no triangles at all."""
		before = set(self.bm.faces)
		vs = [[self.bm.verts.new(p) for p in r] for r in rings]
		k = len(rings[0])
		for a, c in zip(vs, vs[1:]):
			for i in range(k):
				self.bm.faces.new((a[i], a[(i + 1) % k], c[(i + 1) % k], c[i]))
		for ring, flip, on in ((vs[0], True, cap0), (vs[-1], False, cap1)):
			if not on:
				continue
			for i in range(1, k - 2, 2):
				q = (ring[0], ring[i], ring[i + 1], ring[i + 2])
				self.bm.faces.new(q[::-1] if flip else q)
		bid = self.bone_id(bone)
		for f in self.bm.faces:
			if f not in before:
				f[self.bone] = bid
				f[self.part] = part


def ring_box(c, ax, up, w, d_front, d_back, n, round_=0.75):
	"""A rounded-rectangle ring around c, normal ax: w half-width along the side axis, d_front / d_back toward -Y / +Y
	(the character faces -Y)."""
	ax = ax.normalized()
	side = up.cross(ax).normalized()
	fwd = ax.cross(side).normalized()     # roughly toward -Y for vertical segments
	pts = []
	for i in range(n):
		a = 2 * math.pi * (i + 0.5) / n
		ca, sa = math.cos(a), math.sin(a)
		x = w * math.copysign(abs(ca) ** round_, ca)
		y = (d_front if sa > 0 else d_back) * math.copysign(abs(sa) ** round_, sa)
		pts.append(c + side * x + fwd * y)
	return pts


def limb(m, a, b, radii, part, bone, n, flat=1.0, cap0=True, cap1=True):
	"""Tube from a to b through len(radii) rings (radius, optional depth factor)."""
	ax = (b - a).normalized()
	up = Y if abs(ax.dot(Y)) < 0.9 else X
	rings = []
	for i, r in enumerate(radii):
		t = i / (len(radii) - 1)
		rr = r if isinstance(r, tuple) else (r, r * flat)
		rings.append(ring_box(a.lerp(b, t), ax, -up, rr[0], rr[1], rr[1], n))
	m.loft(rings, part, bone, cap0, cap1)


def ball(m, c, r, part, bone, n):
	"""A faceted ball: rings stacked along Z, closed with four-sided caps."""
	rings = []
	for k in range(1, 5):
		t = k / 5.0
		z = -math.cos(math.pi * t) * r
		rr = math.sin(math.pi * t) * r
		rings.append(ring_box(c + Vector((0, 0, z)), Z, Y, rr, rr, rr, n, 1.0))
	m.loft(rings, part, bone)


def box(m, c, size, part, bone, ax=Z, up=Y, n=4):
	sx, sy, sz = size
	a = c - ax * sz
	b = c + ax * sz
	m.loft([ring_box(a, ax, up, sx, sy, sy, n, 1.0), ring_box(b, ax, up, sx, sy, sy, n, 1.0)], part, bone)


def V(x, y, z):
	return Vector((x, y, z))


def build(lod):
	n = CORNERS[lod]
	m = Mesh()
	# pelvis: a flared armoured block with a dark hip joint housing
	m.loft([ring_box(V(0, 0.005, 0.860), Z, Y, 0.120, 0.090, 0.085, n), ring_box(V(0, 0.000, 0.930), Z, Y, 0.165, 0.112, 0.105, n),
			ring_box(V(0, 0.000, 1.010), Z, Y, 0.160, 0.110, 0.104, n), ring_box(V(0, -0.002, 1.060), Z, Y, 0.128, 0.092, 0.090, n)],
		   SHELL, "hips")
	# abdomen: a dark core with three plate bands
	limb(m, V(0, -0.004, 1.050), V(0, -0.008, 1.205), [0.092, 0.088, 0.094], DARK, "spine_01", n, flat=0.80)
	for z, bone in ((1.085, "spine_01"), (1.150, "spine_01"), (1.215, "spine_02")) if lod < 3 else ():
		m.loft([ring_box(V(0, -0.006, z - 0.022), Z, Y, 0.118, 0.098, 0.088, n), ring_box(V(0, -0.006, z + 0.022), Z, Y, 0.122, 0.100, 0.090, n)],
			   SHELL, bone)
	limb(m, V(0, -0.010, 1.200), V(0, -0.010, 1.290), [0.110, 0.112], DARK, "spine_02", n, flat=0.80)
	# chest: a broad shell, wider at the shoulders, with a cyan core in front
	m.loft([ring_box(V(0, -0.010, 1.270), Z, Y, 0.150, 0.110, 0.100, n), ring_box(V(0, -0.012, 1.340), Z, Y, 0.188, 0.135, 0.115, n),
			ring_box(V(0, -0.010, 1.420), Z, Y, 0.200, 0.132, 0.118, n), ring_box(V(0, 0.000, 1.490), Z, Y, 0.150, 0.100, 0.100, n)],
		   SHELL, "chest")
	core = V(0, -0.142, 1.370)
	m.loft([ring_box(core + V(0, 0.010, 0), Y, Z, 0.036, 0.036, 0.036, n, 1.0), ring_box(core + V(0, -0.010, 0), Y, Z, 0.030, 0.030, 0.030, n, 1.0)],
		   GLOW, "chest")
	# neck and helmet: a dark neck, then a rounded helmet with a deep brow over the visor slit
	limb(m, V(0, 0.005, 1.480), V(0, -0.005, 1.590), [0.050, 0.046, 0.050], DARK, "neck", n)
	m.loft([ring_box(V(0, 0.000, 1.575), Z, Y, 0.080, 0.090, 0.085, n), ring_box(V(0, -0.006, 1.630), Z, Y, 0.098, 0.115, 0.098, n),
			ring_box(V(0, -0.006, 1.700), Z, Y, 0.104, 0.122, 0.102, n), ring_box(V(0, -0.002, 1.770), Z, Y, 0.090, 0.104, 0.094, n),
			ring_box(V(0, 0.004, 1.815), Z, Y, 0.052, 0.060, 0.060, n)], SHELL, "head")
	m.loft([ring_box(V(0, -0.102, 1.676), Y, Z, 0.086, 0.019, 0.019, n, 0.6), ring_box(V(0, -0.120, 1.676), Y, Z, 0.080, 0.015, 0.015, n, 0.6)],
		   GLOW, "head")
	if lod <= 2 and ANTENNA:
		limb(m, V(-0.090, 0.020, 1.760), V(-0.104, 0.050, 1.900), [0.010, 0.008, 0.004], DARK, "head", 4)
		ball(m, V(-0.104, 0.050, 1.905), 0.011, ACCENT, "head", 4)
	for s, t in ((1, "l"), (-1, "r")):
		# shoulder pads, rigid on the clavicle
		m.loft([ring_box(V(0.200 * s, 0.010, 1.355), Z, Y, 0.070, 0.085, 0.080, n), ring_box(V(0.210 * s, 0.010, 1.430), Z, Y, 0.082, 0.090, 0.085, n),
				ring_box(V(0.195 * s, 0.010, 1.490), Z, Y, 0.055, 0.060, 0.058, n)], SHELL, f"clavicle_{t}")
		ball(m, V(0.195 * s, 0.020, 1.395), 0.056, DARK, f"upperarm_{t}", n)
		# arm: shell on the upper arm and forearm, dark elbow
		sh, el, wr = V(0.205 * s, 0.022, 1.375), V(0.364 * s, 0.042, 1.168), V(0.527 * s, -0.027, 1.001)
		limb(m, sh.lerp(el, 0.12), sh.lerp(el, 0.86), [0.052, 0.056, 0.046], SHELL, f"upperarm_{t}", n)
		ball(m, el, 0.040, DARK, f"forearm_{t}", n)
		limb(m, el.lerp(wr, 0.12), el.lerp(wr, 0.90), [0.044, 0.052, 0.040], SHELL, f"forearm_{t}", n)
		# hand: palm block, four fingers of two segments, a thumb
		hb = V(0.556 * s, -0.040, 0.968)
		box(m, hb, (0.020, 0.036, 0.040), DARK, f"hand_{t}", ax=(V(0.584 * s, -0.051, 0.943) - V(0.527 * s, -0.027, 1.001)).normalized(), up=X)
		if lod <= 2:
			for f in ("index", "middle", "ring", "pinky"):
				p1 = V(*{"index": (0.581, -0.081, 0.945), "middle": (0.585, -0.062, 0.941), "ring": (0.589, -0.043, 0.937), "pinky": (0.593, -0.025, 0.933)}[f])
				p2 = V(*{"index": (0.608, -0.094, 0.918), "middle": (0.615, -0.075, 0.911), "ring": (0.616, -0.054, 0.910), "pinky": (0.615, -0.032, 0.911)}[f])
				p3 = V(*{"index": (0.637, -0.109, 0.888), "middle": (0.648, -0.090, 0.877), "ring": (0.648, -0.066, 0.877), "pinky": (0.640, -0.042, 0.885)}[f])
				p1.x *= s
				p2.x *= s
				p3.x *= s
				limb(m, p1, p2, [0.008, 0.008], DARK, f"{f}_01_{t}", 4)
				limb(m, p2, p3, [0.008, 0.007], SHELL, f"{f}_02_{t}", 4)
			limb(m, V(0.529 * s, -0.065, 0.982), V(0.528 * s, -0.096, 0.965), [0.010, 0.009], DARK, f"thumb_01_{t}", 4)
			limb(m, V(0.528 * s, -0.096, 0.965), V(0.526 * s, -0.140, 0.940), [0.009, 0.007], SHELL, f"thumb_02_{t}", 4)
		# leg: thigh plate, dark knee, shin guard, block foot with a toe cap
		hp, kn, an = V(0.090 * s, 0.005, 0.900), V(0.106 * s, -0.005, 0.498), V(0.128 * s, 0.035, 0.090)
		ball(m, hp + V(0.008 * s, 0, 0.005), 0.060, DARK, f"thigh_{t}", n)
		limb(m, hp.lerp(kn, 0.10), hp.lerp(kn, 0.90), [0.074, 0.078, 0.060], SHELL, f"thigh_{t}", n)
		ball(m, kn, 0.048, DARK, f"shin_{t}", n)
		limb(m, kn.lerp(an, 0.10), kn.lerp(an, 0.90), [(0.056, 0.062), (0.060, 0.068), (0.046, 0.050)], SHELL, f"shin_{t}", n)
		ball(m, an + V(0, 0, 0.010), 0.046, DARK, f"foot_{t}", n)
		box(m, V(0.130 * s, -0.024, 0.046), (0.054, 0.090, 0.046), SHELL, f"foot_{t}")
		box(m, V(0.133 * s, -0.128, 0.026), (0.048, 0.026, 0.026), DARK, f"toe_{t}")
		if lod <= 1:
			box(m, V(0.110 * s, -0.064, 0.500), (0.040, 0.020, 0.040), ACCENT, f"shin_{t}", ax=Y, up=Z)     # knee caps
	for extra in EXTRAS:          # robot variants (create_welder_bot.py, create_hauler_bot.py) add their own parts here
		extra(m, lod, n)
	bmesh.ops.recalc_face_normals(m.bm, faces=m.bm.faces)
	return m


def to_object(m, lod, rig, mat):
	name = f"{NAME}_lod{lod}"
	me = bpy.data.meshes.new(name)
	m.bm.to_mesh(me)
	bone_of_face = [f[m.bone] for f in m.bm.faces]
	m.bm.free()
	obj = bpy.data.objects.new(name, me)
	bpy.context.scene.collection.objects.link(obj)
	me.materials.append(mat)
	for bn in m.bones:
		obj.vertex_groups.new(name=bn)
	vb = {}
	for poly, b in zip(me.polygons, bone_of_face):
		for vi in poly.vertices:
			vb[vi] = b
	for vi, b in vb.items():
		obj.vertex_groups[m.bones[b]].add([vi], 1.0, "REPLACE")
	obj.parent = rig
	mod = obj.modifiers.new("Armature", "ARMATURE")
	mod.object = rig
	qa.soft_normals(obj, 0.25)
	quads = sum(1 for p in me.polygons if len(p.vertices) == 4)
	print(f"[{NAME}] lod{lod}: {len(me.polygons)} faces, {quads} four-sided ({100.0 * quads / max(1, len(me.polygons)):0.0f} %)")
	return obj


def paint(part, p, n):
	if part == GLOW:
		return C_GLOW_CORE if abs(p.x) < 0.012 and (p.z > 1.6 or abs(p.z - 1.37) < 0.012) else C_GLOW
	if part == ACCENT:
		return C_ACCENT
	if part == DARK:
		return C_DARK_HI if n.z > 0.6 else C_DARK
	# shell: panel lines every few cm in height, a seam down the middle, shade on the underside, an orange stripe on the chest
	band = (p.z * 1000.0) % 140.0
	if band < 4.5 and abs(p.z - 1.676) > 0.03:
		return C_LINE
	if abs(p.x) < 0.004 and p.z > 0.85 and n.y < -0.3:
		return C_LINE
	if 1.40 < p.z < 1.415 and p.y < -0.05:
		return C_ACCENT
	if n.z < -0.4:
		return C_SHELL_SHADE
	return C_SHELL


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
			e1, e2 = us[k] - us[0], us[k + 1] - us[0]
			a2 += abs(e1.x * e2.y - e1.y * e2.x) * 0.5
	per_unit = math.sqrt(a2 / a3)
	size = 128
	while size * per_unit < TEXELS_PER_METRE and size < 2048:
		size *= 2
	s = TEXELS_PER_METRE / (size * per_unit)
	for l in uv:
		l.uv = (l.uv.x * s, l.uv.y * s)
	print(f"[{NAME}] surface {a3:0.3f} m2, texture {size} px -> {TEXELS_PER_METRE:0.0f} texels / m")
	return size


VMAT = """// Ascendant Patrol unit (Blender/scripts/create_patrol_bot.py): shell, joints and visor glow, 256 texels per metre, point filtered.
Layer0
{
	shader "shaders/pixel_lit.shader"

	PixelRoughness "0.700"
	PixelFlatShading "0.000"
	TextureColor "%s/%s.png"
}
"""


def write_vmdl():
	"""player_body_v3.vmdl with the names swapped (the LOD mesh names too, so each LOD imports only its own mesh): the
	player's clips, graph and skeleton scale."""
	s = open(SRC_VMDL, encoding="utf-8").read()
	s = s.replace("models/player/body/player_body_v3", f"{REL}/{NAME}")
	s = re.sub(r"\bplayer_body_v3(?=\b|_lod)", NAME, s)
	with open(os.path.join(OUT, NAME + ".vmdl"), "w", encoding="utf-8", newline="\n") as f:
		f.write(s)


def borrow_action(clip):
	path = os.path.join(ANIM_DIR, f"player@{clip}.blend")
	with bpy.data.libraries.load(path, link=False) as (src, dst):
		dst.actions = list(src.actions)
	acts = [a for a in dst.actions if a is not None]
	return acts[0] if acts else None


def render(rig, meshes, tex_path, out_dir):
	os.makedirs(out_dir, exist_ok=True)
	img = bpy.data.images.load(tex_path)
	mat = meshes[0].data.materials[0]
	mat.use_nodes = True
	nt = mat.node_tree
	tn = nt.nodes.new("ShaderNodeTexImage")
	tn.image = img
	tn.interpolation = "Closest"
	nt.links.new(tn.outputs["Color"], nt.nodes.get("Principled BSDF").inputs["Base Color"])
	for o in bpy.data.objects:
		if o.type == "MESH":
			o.hide_render = o is not meshes[0]
	sc = bpy.context.scene
	sc.render.engine = "BLENDER_WORKBENCH"
	sc.display.shading.light = "STUDIO"
	sc.display.shading.color_type = "TEXTURE"
	sc.display.shading.show_shadows = True
	sc.view_settings.exposure = 0.3
	sc.render.resolution_x, sc.render.resolution_y = 640, 900
	w = bpy.data.worlds.new("w")
	sc.world = w
	w.color = (0.66, 0.70, 0.62)
	cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
	cam.data.lens = 60
	sc.collection.objects.link(cam)
	sc.camera = cam

	def aim(pos, tgt):
		cam.location = pos
		cam.rotation_euler = (tgt - pos).to_track_quat("-Z", "Y").to_euler()
	if rig.animation_data:
		rig.animation_data.action = None
	for pb in rig.pose.bones:
		pb.matrix_basis.identity()
	tgt = V(0, 0, 0.95)
	for name, pos in {"front34": V(-2.6, -3.6, 1.6), "side": V(-4.2, 0, 1.2), "rear34": V(2.6, 3.6, 1.7), "head": V(-0.7, -1.3, 1.75)}.items():
		aim(pos, V(0, -0.02, 1.62) if name == "head" else tgt)
		sc.render.filepath = os.path.join(out_dir, f"{NAME}_{name}.png")
		bpy.ops.render.render(write_still=True)
	sc.render.resolution_x = sc.render.resolution_y = 480
	rig.animation_data_create()
	for clip in ("idle", "walk_f", "run_f", "onehand_heavy_r", "onehand_block_up", "stagger"):
		act = borrow_action(clip)
		if act is None:
			continue
		rig.animation_data.action = act
		if act.slots:
			rig.animation_data.action_slot = act.slots[0]
		f0, f1 = (int(v) for v in act.frame_range)
		folder = os.path.join(out_dir, clip)
		os.makedirs(folder, exist_ok=True)
		aim(V(-2.6, -3.0, 1.5), tgt)
		step = max(1, (f1 - f0) // 24)
		for k in range(f0, f1, step):
			sc.frame_set(k)
			sc.render.filepath = os.path.join(folder, f"frame_{k - f0:03d}.png")
			bpy.ops.render.render(write_still=True)


def main(render_dir=None):
	bpy.ops.wm.open_mainfile(filepath=SRC_BLEND)
	rig = next(o for o in bpy.data.objects if o.type == "ARMATURE")
	rig.data.pose_position = "POSE"
	rig.animation_data_clear()
	for o in [o for o in bpy.data.objects if o.type == "MESH" and o.name.startswith("boneback_body")]:
		bpy.data.objects.remove(o, do_unlink=True)
	os.makedirs(OUT, exist_ok=True)
	mat = bpy.data.materials.new(NAME)
	meshes = [to_object(build(l), l, rig, mat) for l in range(4)]
	cd.unwrap(meshes[0])
	qa.pack_tight(meshes[0])
	cd.TEX = fit_texel_density(meshes[0])
	for o in meshes[1:]:
		cd.lod_uvs_from(meshes[0], o)
	tex_path = os.path.join(OUT, NAME + ".png")
	pix = cd.paint_texture(meshes, paint_fn=paint, grain_sigma=1.2, fill=C_SHELL)
	cd.write_png(tex_path, pix)
	with open(os.path.join(OUT, NAME + ".vmat"), "w", newline="\n") as f:
		f.write(VMAT % (REL, NAME))
	bpy.ops.object.select_all(action="DESELECT")
	rig.select_set(True)
	for o in meshes:
		o.select_set(True)
	bpy.context.view_layer.objects.active = rig
	blend_beside.export_fbx(
		filepath=os.path.join(OUT, NAME + ".fbx"), use_selection=True, object_types={"ARMATURE", "MESH"},
		add_leaf_bones=False, bake_anim=False, apply_unit_scale=True, apply_scale_options="FBX_SCALE_NONE",
		bake_space_transform=False, axis_forward="-Z", axis_up="Y", use_armature_deform_only=True,
		mesh_smooth_type="OFF", path_mode="STRIP", embed_textures=False)
	write_vmdl()
	if render_dir:
		render(rig, meshes, tex_path, render_dir)


if __name__ == "__main__":
	argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
	main(render_dir=argv[1] if len(argv) > 1 and argv[0] == "render" else None)
