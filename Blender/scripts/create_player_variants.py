"""The character creator's models on the project's own player skeleton (Mark 2026-12-16: "name the player, select skin
tone, hair style, hair tone ... female player model ... same general size and shape of the male but more feminine
features like bigger hips and big boobs"; hair: men short crop, buzz cut, shaggy, long tied back; women long loose,
ponytail, braid, bob; bald on both; no beards yet).

	"C:/Program Files/Blender Foundation/Blender 5.1/blender.exe" -b --python Blender/scripts/create_player_variants.py [-- female] [hair] [vmdl] [render <dir>]

No mode = female + hair. Run create_player_model.py first (it writes the male body, its skin tone textures and the vmdl
the female one copies). After create_player_anims.py export (which rewrites player_body_v3.vmdl's clip list) run this
again with "vmdl": it only re-copies the female vmdl.

female   Assets/models/player/body/player_body_female_v1.{fbx,blend,png,vmat,vmdl} + _skinNN.png/.vmat
         player_body_build.build() with use_shape("female"): the same rings, piece seams, weights per ring, skeleton,
         LODs and texture layout as the man (reworked 2026-12-20: torso rings moved onto her waist, rib and under-bust lines,
         a slim neck, arms and calves, a narrower jaw, a smaller nose), with a narrower waist and chest, a wider pelvis and thighs, a bust, a fuller
         seat, softer muscles, a lighter brow and chin, and a band top painted in the trunks' cloth. The vmdl is
         player_body_v3.vmdl with the names swapped: the same clips and graph.
hair     Assets/models/player/hair/hair_<id>.{fbx,blend,vmdl} + hair.png/.vmat (shared)
         One closed shell per style: a grid of four-sided faces (a cube sphere round the head, so no triangles at a pole),
         each point cast from the head's centre onto the scalp and lifted by the style's thickness; under it the same grid
         just under the scalp, and walls of four-sided faces along the hairline. Long styles hang the part below the ears
         straight down as a curtain kept clear of the body; tails (ponytail, braid, long tied back) are rings of 8 lofted
         down the back and closed with three quads. Weighted to "head", easing to "chest" below the neck. A near-white
         8 px texture (one pixel per face, streaks running down like strands): the game multiplies it by the hair colour
         through PixelTint (Code/Player/CharacterLook.cs).
vmdl     only player_body_female_v1.vmdl, copied again from player_body_v3.vmdl.

Character space: metres, faces -Y, up +Z (create_player_model.py).
"""
import math
import os
import re
import sys

import bmesh
import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
	sys.path.insert(0, HERE)
import blend_beside  # noqa: E402
import create_player_model as PM  # noqa: E402
import player_body_build as PB  # noqa: E402

FEMALE = "player_body_female_v1"
# the ferals' own bodies: shape (player_body_build.SHAPES) -> (model, folder)
FERAL_BODIES = {
	"scav": ("scav_body_v1", "models/entity/scav_body"),
	"boneback": ("boneback_body_v1", "models/entity/boneback_body"),
	"chieftain": ("chieftain_body_v1", "models/entity/chieftain_body"),
}
BODY_VMDL = os.path.join(PM.MODEL_DIR, PM.NAME + ".vmdl")
HAIR_REL = "models/player/hair"
HAIR_DIR = os.path.join(PM.REPO, "Assets", *HAIR_REL.split("/"))
HAIR_MAT = "hair"
HAIR_TEX = 8
HAIR_LEVELS = (1.00, 0.93, 0.97, 0.88, 0.95, 0.90, 0.98, 0.85)   # the strands' greys, multiplied by the hair colour in game
HAIR_UNDER = 0.70                     # the underside and the hairline's walls
CENTRE = Vector((0.0, -0.006, 1.660))  # the head's centre: every point of a shell is cast from here
GRID = 12                             # the cube sphere's faces per edge of each of its six sides
SINK = 0.003                          # m: the shell's underside sits this far under the scalp
CLEAR = 0.008                         # m: hair kept this far off the body (shoulders, back)

# the hairline: (degrees round from the front, the lowest elevation in degrees above the head's centre the hair reaches)
HAIRLINE = ((0, 32), (25, 30), (45, 22), (65, 15), (80, 14), (100, 14), (115, 2), (140, -20), (180, -30))

# The styles. body: which body's head it is fitted on. thick: m at the hairline and on top. fringe: the hairline's
# elevation over the forehead (lower = hair over the brow). lower: degrees the hairline drops everywhere else. jag: a
# ragged lower edge (degrees, alternate 15 degree strips). drape: (from degrees round, lowest elevation, drop at the
# sides and at the back in m) - below the ears the hair hangs straight down. tail: (kind, elevation of the tie, length
# m, thickest radius m).
STYLES = {
	"short_crop": dict(body="male", thick=(0.007, 0.016)),
	"buzz_cut": dict(body="male", thick=(0.0025, 0.0035)),
	"shaggy": dict(body="male", thick=(0.016, 0.026), fringe=20, lower=8, jag=7),
	"long_tied_back": dict(body="male", thick=(0.007, 0.012), lower=4, tail=("tail", -14, 0.17, 0.020)),
	"long_loose": dict(body="female", thick=(0.012, 0.020), fringe=26, drape=(70, -85, 0.24, 0.36)),
	"ponytail": dict(body="female", thick=(0.006, 0.010), lower=4, tail=("tail", 16, 0.29, 0.027)),
	"braid": dict(body="female", thick=(0.006, 0.010), lower=4, tail=("braid", -8, 0.36, 0.018)),
	"bob": dict(body="female", thick=(0.012, 0.020), fringe=24, drape=(70, -60, 0.09, 0.11)),
}


def V(x, y, z):
	return Vector((x, y, z))


def lerp_table(table, x):
	if x <= table[0][0]:
		return table[0][1]
	for (x0, y0), (x1, y1) in zip(table, table[1:]):
		if x <= x1:
			return y0 + (y1 - y0) * (x - x0) / (x1 - x0)
	return table[-1][1]


def smooth(t):
	t = min(max(t, 0.0), 1.0)
	return t * t * (3.0 - 2.0 * t)


def angles(d):
	"""direction -> (degrees round from the front, + to the left / - to the right; elevation in degrees)"""
	a = math.degrees(math.atan2(d.x, -d.y))
	e = math.degrees(math.asin(max(-1.0, min(1.0, d.z / d.length))))
	return a, e


def flat_dir(a):
	r = math.radians(a)
	return V(math.sin(r), -math.cos(r), 0.0)


# ------------------------------------------------------------------ the female body
def build_feral(key, argv):
	"""Assets/models/entity/<feral>_body/<feral>_body_v1.*: a feral's own body (player_body_build use_shape(key)), no skin tone
	copies. Same skeleton, clips and graph as the player: the vmdl is player_body_v3.vmdl with the names and folder swapped."""
	SCAV, SCAV_REL = FERAL_BODIES[key]
	bpy.ops.wm.read_factory_settings(use_empty=True)
	sc = bpy.context.scene
	sc.render.fps = PM.FPS
	sc.unit_settings.system = "METRIC"
	old_dir, old_rel, old_paint = PM.MODEL_DIR, PM.MODEL_REL, PB.paint
	PM.MODEL_REL = SCAV_REL
	PM.MODEL_DIR = os.path.join(PM.REPO, "Assets", *SCAV_REL.split("/"))
	os.makedirs(PM.MODEL_DIR, exist_ok=True)
	PB.paint = lambda cpm, name, ob, tones=True: old_paint(cpm, name, ob, tones=False)
	PB.use_shape(key)
	try:
		rig = PM.build_rig()
		PM.build_body(rig, SCAV)
	finally:
		PB.use_shape("male")
		PB.paint = old_paint
		PM.MODEL_DIR, PM.MODEL_REL = old_dir, old_rel
	with open(BODY_VMDL) as f:
		s = f.read()
	s = s.replace(f"{old_rel}/{PM.NAME}", f"{SCAV_REL}/{SCAV}")
	s, n = re.subn(r"\b%s(?=\b|_lod)" % re.escape(PM.NAME), SCAV, s)   # also the LOD mesh names, which must match the fbx
	with open(os.path.join(PM.REPO, "Assets", *SCAV_REL.split("/"), SCAV + ".vmdl"), "w", newline="\n") as f:
		f.write(s)
	print(f"[variants] wrote {SCAV}.vmdl")


def build_female(argv):
	bpy.ops.wm.read_factory_settings(use_empty=True)
	sc = bpy.context.scene
	sc.render.fps = PM.FPS
	sc.unit_settings.system = "METRIC"
	PB.use_shape("female")
	try:
		rig = PM.build_rig()
		lods = PM.build_body(rig, FEMALE)
		if "render" in argv:
			out = argv[argv.index("render") + 1]
			for o in lods[1:]:
				o.hide_render = True
			PM.render_views(out, rig, tag=FEMALE)
			PM.render_views(out, rig, tag=FEMALE + "_head", scale=0.5, target=V(0, -0.03, 1.63),
				views=(("front", V(0, -1, 0.0)), ("quarter", V(-0.7, -1, 0.15)), ("side", V(-1, 0, 0.0))))
	finally:
		PB.use_shape("male")
	write_female_vmdl()


def write_female_vmdl():
	"""player_body_v3.vmdl with the names swapped: the same skeleton scale, clips, graph and upper body weights."""
	if not os.path.exists(BODY_VMDL):
		raise RuntimeError(f"{BODY_VMDL} is missing: run create_player_model.py first")
	with open(BODY_VMDL) as f:
		s = f.read()
	s, n = re.subn(r"\b%s(?=\b|_lod)" % re.escape(PM.NAME), FEMALE, s)   # also the LOD mesh names, which must match the fbx
	if n == 0:
		raise RuntimeError("player_body_v3.vmdl names nothing to swap")
	with open(os.path.join(PM.MODEL_DIR, FEMALE + ".vmdl"), "w", newline="\n") as f:
		f.write(s)
	print(f"[variants] wrote {FEMALE}.vmdl ({n} names swapped)")


# ------------------------------------------------------------------ hair
def body_tree(shape):
	"""The body (no rig, no texture) of that shape, as a ray-cast tree with outward normals, and the object."""
	PB.use_shape(shape)
	try:
		ob = PB.build(PM)
	finally:
		PB.use_shape("male")
	bm = bmesh.new()
	bm.from_mesh(ob.data)
	bm.transform(ob.matrix_world)
	bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
	tree = BVHTree.FromBMesh(bm)
	bm.free()
	return tree, ob


def cube_sphere(n):
	"""points (unit directions) and four-sided faces (index lists, wound outward) of a subdivided cube pushed onto the
	sphere, angles evened out (tan), every point shared between the sides it lies on."""
	pts, key, faces = [], {}, []

	def idx(p):
		k = tuple(round(c, 6) for c in p)
		if k not in key:
			key[k] = len(pts)
			pts.append(Vector(p).normalized())
		return key[k]

	ts = [math.tan((-1.0 + 2.0 * i / n) * math.pi / 4.0) for i in range(n + 1)]
	for axis in range(3):
		for s in (-1.0, 1.0):
			grid = []
			for u in ts:
				row = []
				for v in ts:
					p = [0.0, 0.0, 0.0]
					p[axis] = s
					p[(axis + 1) % 3] = u
					p[(axis + 2) % 3] = v
					row.append(idx(p))
				grid.append(row)
			for i in range(n):
				for j in range(n):
					q = [grid[i][j], grid[i + 1][j], grid[i + 1][j + 1], grid[i][j + 1]]
					c = sum((pts[k] for k in q), Vector())
					nrm = (pts[q[2]] - pts[q[0]]).cross(pts[q[3]] - pts[q[1]])
					if nrm.dot(c) < 0.0:
						q.reverse()
					faces.append(q)
	return pts, faces


def _hash(i):
	h = (i * 2654435761) & 0xFFFFFFFF
	h ^= h >> 15
	return h


def hairline(style, a):
	aa = abs(a)
	e = lerp_table(HAIRLINE, aa) - style.get("lower", 0.0)
	if "fringe" in style and aa < 40.0:
		e = min(e, style["fringe"] + (e - style["fringe"]) * smooth((aa - 25.0) / 15.0))
	if style.get("jag") and aa > 40.0:
		e -= style["jag"] * (_hash(int((a + 180.0) // 15.0)) & 1)
	if "drape" in style:
		frm, low, _, _ = style["drape"]
		if aa >= frm:
			e = low
	return e


def scalp(tree, d):
	hit = tree.ray_cast(CENTRE, d, 0.5)
	if hit[0] is None:
		return CENTRE + d * 0.10
	return hit[0]


def clear_of_body(tree, p, gap):
	near = tree.find_nearest(p, 0.3)
	if near[0] is None:
		return p
	loc, nrm = near[0], near[1]
	if (p - loc).dot(nrm) < gap:
		return loc + nrm * gap
	return p


def shell_points(style, tree, d):
	"""one point of the grid -> (outer point, inner point, elevation, round)"""
	a, e = angles(d)
	t_lo, t_hi = style["thick"]
	hl = hairline(style, a)
	thick = t_lo + (t_hi - t_lo) * smooth((e - hl) / 35.0)
	drape = style.get("drape")
	if drape and e < 0.0 and abs(a) >= drape[0]:
		frm, low, drop_side, drop_back = drape
		# the curtain: straight down from where the hair stands at the head's widest, kept off the neck and shoulders
		h = flat_dir(a)
		top = scalp(tree, h) + h * thick
		r0 = (top - CENTRE).to_2d().length
		k = smooth((abs(a) - frm) / 25.0)
		drop = (drop_side + (drop_back - drop_side) * smooth((abs(a) - 90.0) / 70.0)) * (0.35 + 0.65 * k)
		z = CENTRE.z - drop * math.sin(math.radians(-e)) / math.sin(math.radians(-low))
		out = V(CENTRE.x + h.x * r0, CENTRE.y + h.y * r0, z)
		if z < CENTRE.z - 0.09:                          # below the jaw: off the neck, shoulders and back
			out = clear_of_body(tree, out, CLEAR + 0.014)
		return out, out - h * 0.014, e, a
	s = scalp(tree, d)
	return s + d * thick, s - d * SINK, e, a


def build_hair(style_id, style, tree):
	pts, quads = cube_sphere(GRID)
	ins = [angles(d)[1] >= hairline(style, angles(d)[0]) for d in pts]
	faces = [q for q in quads if all(ins[i] for i in q)]
	used = sorted({i for q in faces for i in q})
	bm = bmesh.new()
	uv = bm.loops.layers.uv.new("UVMap")
	outer, inner, info = {}, {}, {}
	for i in used:
		o, n, e, a = shell_points(style, tree, pts[i])
		outer[i], inner[i], info[i] = bm.verts.new(o), bm.verts.new(n), (e, a)

	def put(vs, level):
		f = bm.faces.new(vs)
		x0 = (level + 0.1) / HAIR_TEX
		x1 = (level + 0.9) / HAIR_TEX
		for loop, (u, v) in zip(f.loops, ((x0, 0.1 / HAIR_TEX), (x1, 0.1 / HAIR_TEX), (x1, 0.9 / HAIR_TEX), (x0, 0.9 / HAIR_TEX))):
			loop[uv].uv = (u, v)
		return f

	edges = {}
	for q in faces:
		a = sum(info[i][1] for i in q) / 4.0
		put([outer[i] for i in q], _hash(int((a + 180.0) // 7.0)) % (len(HAIR_LEVELS) - 1))     # strips 7 degrees wide: strands
		put([inner[i] for i in reversed(q)], len(HAIR_LEVELS) - 1)
		for k in range(4):
			e = (q[k], q[(k + 1) % 4])
			edges[frozenset(e)] = None if frozenset(e) in edges else e
	for e in edges.values():                              # the hairline: walls along the edges only one face uses
		if e is None:
			continue
		a_, b_ = e
		put([outer[a_], inner[a_], inner[b_], outer[b_]], len(HAIR_LEVELS) - 1)

	if "tail" in style:
		build_tail(bm, uv, style["tail"], tree, put)
	bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
	me = bpy.data.meshes.new(f"hair_{style_id}")
	bm.to_mesh(me)
	bm.free()
	ob = bpy.data.objects.new(f"hair_{style_id}", me)
	bpy.context.scene.collection.objects.link(ob)
	tris = sum(len(p.vertices) - 2 for p in me.polygons)
	odd = sum(1 for p in me.polygons if len(p.vertices) != 4)
	print(f"[hair] {style_id}: {len(me.polygons)} faces ({odd} not four-sided), {tris} tris")
	return ob


def build_tail(bm, uv, spec, tree, put):
	"""A tail of hair: rings of 8 along a path from inside the head, out of the back and down, kept off the body."""
	kind, elev, length, radius = spec
	d = V(0.0, math.cos(math.radians(elev)), math.sin(math.radians(elev)))
	tie = scalp(tree, d)
	centres, radii = [], []
	centres.append(tie - d * 0.020)
	radii.append(radius * 0.55)
	centres.append(tie + d * 0.012)
	radii.append(radius * 0.60)                         # the tie
	step = 0.022 if kind == "braid" else 0.030
	n = max(3, int(length / step))
	p = tie + d * 0.030 + V(0, 0, -0.010)
	for k in range(n):
		t = k / (n - 1)
		if kind == "braid":
			r = radius * (1.0 if k % 2 == 0 else 0.72) * (1.0 - 0.35 * t)
			if k >= n - 2:
				r = radius * (0.75 if k == n - 2 else 0.45)          # the tie at the end and the tuft
		else:
			r = radius * (0.80 + 0.45 * math.sin(math.pi * min(1.0, t * 1.6))) * (1.0 - 0.55 * t)
		p = clear_of_body(tree, p, r + CLEAR)
		centres.append(p.copy())
		radii.append(max(r, 0.006))
		p = p + V(0.0, 0.004 if k < 2 else 0.0, -step)
	rings = []
	for k, c in enumerate(centres):
		t = (centres[min(k + 1, len(centres) - 1)] - centres[max(k - 1, 0)]).normalized()
		u = t.cross(V(1, 0, 0))
		if u.length < 1e-4:
			u = t.cross(V(0, 1, 0))
		u.normalize()
		w = t.cross(u)
		off = V((0.005 if k % 2 else -0.005), 0, 0) if kind == "braid" and 2 <= k < len(centres) - 2 else Vector()
		rings.append([bm.verts.new(c + off + (u * math.cos(j * math.pi / 4.0) + w * math.sin(j * math.pi / 4.0)) * radii[k])
			for j in range(8)])
	for k in range(len(rings) - 1):
		a, b = rings[k], rings[k + 1]
		for j in range(8):
			put([a[j], a[(j + 1) % 8], b[(j + 1) % 8], b[j]], (_hash(j) + k // 3) % (len(HAIR_LEVELS) - 1))
	for ring in (rings[0], rings[-1]):                  # an octagon closed with three four-sided faces
		for q in ((0, 1, 2, 3), (0, 3, 4, 7), (4, 5, 6, 7)):
			put([ring[i] for i in q], len(HAIR_LEVELS) - 1)


def weight_hair(ob, rig):
	"""Head above the jaw, easing to the chest by the top of the shoulders (a long curtain or tail rides the back)."""
	head = ob.vertex_groups.new(name="head")
	chest = ob.vertex_groups.new(name="chest")
	for v in ob.data.vertices:
		w = smooth((v.co.z - 1.44) / 0.12)
		if w > 0.0:
			head.add([v.index], w, "REPLACE")
		if w < 1.0:
			chest.add([v.index], 1.0 - w, "REPLACE")
	PM.attach(ob, rig)


def hair_material():
	import numpy as np
	os.makedirs(HAIR_DIR, exist_ok=True)
	px = np.ones((HAIR_TEX, HAIR_TEX, 4), dtype=np.float32)
	for x, g in enumerate(HAIR_LEVELS[:-1] + (HAIR_UNDER,)):
		px[:, x, :3] = g
	img = bpy.data.images.new(HAIR_MAT, HAIR_TEX, HAIR_TEX, alpha=False)
	img.pixels.foreach_set(px.ravel())
	img.filepath_raw = os.path.join(HAIR_DIR, HAIR_MAT + ".png")
	img.file_format = "PNG"
	img.save()
	with open(os.path.join(HAIR_DIR, HAIR_MAT + ".vmat"), "w", newline="\n") as f:
		f.write(f"""// The player's hair (Blender/scripts/create_player_variants.py): near-white greys, one pixel per face; the game
// multiplies them by the hair colour (PixelTint, Code/Player/CharacterLook.cs). Faceted: four-sided face normals.
Layer0
{{
	shader "shaders/pixel_lit.shader"

	PixelRoughness "0.800"
	PixelFlatShading "0.000"
	PixelTexelLighting "0.000"
	TextureColor "{HAIR_REL}/{HAIR_MAT}.png"
}}
""")
	mat = bpy.data.materials.new(HAIR_MAT)
	mat.use_nodes = True
	bsdf = mat.node_tree.nodes["Principled BSDF"]
	tex = mat.node_tree.nodes.new("ShaderNodeTexImage")
	tex.image = img
	tex.interpolation = "Closest"
	mat.node_tree.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
	return mat


def write_hair_vmdl(model):
	with open(os.path.join(HAIR_DIR, model + ".vmdl"), "w", newline="\n") as f:
		f.write(f"""<!-- kv3 encoding:text:version{{e21c7f3c-8a33-41c5-9977-a76d3a32aa0d}} format:modeldoc30:version{{8c2d7a91-9c42-4bf0-883a-5a3b1762d4f1}} -->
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
						note = "Same 0.4 as the body it is bone-merged onto (models/player/body/player_body_v3.vmdl). Written by Blender/scripts/create_player_variants.py."
						scale = 0.4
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
								from = "{HAIR_MAT}.vmat"
								to = "{HAIR_REL}/{HAIR_MAT}.vmat"
							}},
							{{
								from = "{HAIR_MAT}"
								to = "{HAIR_REL}/{HAIR_MAT}.vmat"
							}},
						]
						use_global_default = false
						global_default_material = "{HAIR_REL}/{HAIR_MAT}.vmat"
					}},
				]
			}},
			{{
				_class = "BoneMarkupList"
				bone_cull_type = "None"
			}},
			{{
				_class = "RenderMeshList"
				children =
				[
					{{
						_class = "RenderMeshFile"
						name = "{model}"
						filename = "{HAIR_REL}/{model}.fbx"
						import_translation = [ 0.0, 0.0, 0.0 ]
						import_rotation = [ 0.0, 0.0, 0.0 ]
						import_scale = 1.0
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
""")


def build_all_hair(argv, only=None):
	bpy.ops.wm.read_factory_settings(use_empty=True)
	bpy.context.scene.unit_settings.system = "METRIC"
	rig = PM.build_rig()
	mat = hair_material()
	trees = {}
	for style_id, style in STYLES.items():
		if only and style_id not in only:
			continue
		if style["body"] not in trees:
			trees[style["body"]] = body_tree(style["body"])
		tree, body = trees[style["body"]]
		ob = build_hair(style_id, style, tree)
		ob.data.materials.append(mat)
		PB.set_normals(ob.data)
		weight_hair(ob, rig)
		bpy.ops.object.select_all(action="DESELECT")
		rig.select_set(True)
		ob.select_set(True)
		bpy.context.view_layer.objects.active = rig
		model = f"hair_{style_id}"
		ob.name = ob.data.name = model
		blend_beside.export_fbx(
			filepath=os.path.join(HAIR_DIR, model + ".fbx"), use_selection=True, object_types={"ARMATURE", "MESH"},
			add_leaf_bones=False, bake_anim=False, apply_unit_scale=True, apply_scale_options="FBX_SCALE_NONE",
			bake_space_transform=False, axis_forward="-Z", axis_up="Y", use_armature_deform_only=True,
			mesh_smooth_type="OFF", path_mode="STRIP", embed_textures=False)
		write_hair_vmdl(model)
		if "render" in argv:
			out = argv[argv.index("render") + 1]
			for o in bpy.data.objects:
				if o.type == "MESH":
					o.hide_render = o not in (ob, body)
			PM.render_views(out, rig, tag=model, scale=0.7, target=V(0, 0.02, 1.55),
				views=(("front", V(0, -1, 0.1)), ("quarter", V(-0.7, -1, 0.25)), ("side", V(-1, 0, 0.05)), ("back", V(0, 1, 0.1))))
		ob.hide_render = True
		ob.hide_set(True)
	print("[hair] DONE", HAIR_DIR)


def main():
	argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
	ferals = [k for k in FERAL_BODIES if k in argv]
	if ferals:
		for k in ferals:
			build_feral(k, argv)
		print("[variants] DONE")
		return
	modes = [m for m in ("female", "hair", "vmdl") if m in argv] or ["female", "hair"]
	if "female" in modes:
		build_female(argv)
	elif "vmdl" in modes:
		write_female_vmdl()
	if "hair" in modes:
		only = [a for a in argv if a in STYLES] or None
		build_all_hair(argv, only)
	print("[variants] DONE")


if __name__ == "__main__":
	main()
