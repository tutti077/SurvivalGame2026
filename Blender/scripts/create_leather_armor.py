"""The leather armor set for the project's own player body (player_body_v3).

    blender -b --python Blender/scripts/create_leather_armor.py [-- render <folder>]

Every piece is a shell cut out of the body's own LOD0 mesh in the rig file (player_rig_v1.blend) and pushed out along
the normals, so it keeps the body's bone weights and follows every clip without a fitting step. Hems are closed back
onto the skin. Three models on the body's skeleton, bone-merged onto the body in the engine:

    leather_cap     the cap and its brow band
    leather_chest   jerkin with a short sleeve and a skirt, shoulder pads, bracers, belt
    leather_pants   loose trousers bloused into the boots, boots, boot cuffs

    blender -b --python Blender/scripts/create_leather_armor.py -- female

cuts the same three pieces from the female body (player_body_female_v1.blend, so run create_player_variants.py first) as
leather_cap_female / leather_chest_female / leather_pants_female, same textures (Mark playtest notes 2026-12-28: "Make
the female models boobs bigger" - the man's jerkin left her bust, hips and back through the leather). The game swaps
<piece>.vmdl for <piece>_female.vmdl on a female body (CharacterLook.WornModelFor).

Three tileable 256 px textures (red leather, dark leather, tan hide) written here with numpy; UVs are a box projection
at 0.5 m per tile. Character space: metres, faces -Y, up +Z (create_player_model.py).
"""
import math
import os
import sys

import bmesh
import bpy
import numpy as np
from mathutils import Vector

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
	sys.path.insert(0, HERE)
import blend_beside  # noqa: E402
import create_player_model as PM  # noqa: E402

REPO = PM.REPO
BODY = PM.NAME + "_lod0"
FEMALE_BODY = "player_body_female_v1"   # create_player_variants.py FEMALE
FEMALE_SUFFIX = "_female"               # CharacterLook.FemaleWornSuffix
MODEL_REL = "models/player/leather_armor"
MODEL_DIR = os.path.join(REPO, "Assets", *MODEL_REL.split("/"))
TEX = 256
TILE_METERS = 0.5
LOD_RATIOS = [1.0, 0.6, 0.35, 0.2]
RIM_INSET = 0.004       # the hem's inner edge sits this far under the skin, so no gap shows between hem and body

MATERIALS = {  # name -> (base colour, the three grain tones, crease colour)
	"leather_armor_red": ((112, 54, 44), ((98, 45, 37), (112, 54, 44), (126, 64, 51)), (70, 30, 26)),
	"leather_armor_dark": ((70, 42, 30), ((60, 35, 25), (70, 42, 30), (82, 51, 37)), (38, 22, 16)),
	"leather_armor_hide": ((142, 104, 68), ((128, 92, 60), (142, 104, 68), (156, 118, 80)), (96, 66, 42)),
}


def V(*a):
	return Vector(a)


def side(v, s):
	return Vector((v.x * s, v.y, v.z))


# ------------------------------------------------------------------ the cuts
# A cut is (point, normal, faces it applies to or None for all): everything on the normal's side goes.
def above(z):
	return (V(0, 0, z), V(0, 0, 1), None)


def below(z):
	return (V(0, 0, z), V(0, 0, -1), None)


def arm_plane(a, b, t, s, keep_near, where):
	a, b = side(a, s), side(b, s)
	d = (b - a).normalized()
	return (a.lerp(b, t), d if keep_near else -d, where)


def is_arm(s, x=0.215):
	return lambda c: c.x * s > x


def _at_height(z, rows):
	"""Piecewise-linear value at height z from (z, value) rows, top first."""
	if z >= rows[0][0]:
		return rows[0][1]
	for (z0, a), (z1, b) in zip(rows, rows[1:]):
		if z >= z1:
			t = (z0 - z) / (z0 - z1)
			return a + (b - a) * t if not isinstance(a, Vector) else a.lerp(b, t)
	return rows[-1][1]


# Trousers, not tights (Mark 2026-12-03: "they look like tights lol"): below the seat each leg is a loose tube around the
# leg's own axis - wide at the thigh, a little narrower at the knee, bloused over the boot top - so the muscles under it
# do not show; a shell that only follows the skin reads as painted on.
LEG_WIDTH = ((0.80, 0.118), (0.62, 0.108), (0.48, 0.092), (0.40, 0.096), (0.345, 0.090), (0.30, 0.070))      # (height, tube radius)


def trousers(skin, normal):
	z = skin.z
	loose = skin + normal * (0.022 if z > 0.74 else 0.010)
	if z > 0.84:
		return loose
	s = 1.0 if skin.x >= 0 else -1.0
	axis = _at_height(z, ((PM.HIP.z, side(PM.HIP, s)), (PM.KNEE.z, side(PM.KNEE, s)), (PM.ANKLE.z, side(PM.ANKLE, s))))
	out = Vector((skin.x - axis.x, skin.y - axis.y, 0.0))
	r = out.length
	if r < 1e-5:
		return loose
	wide = _at_height(z, LEG_WIDTH) * (1.0 + 0.05 * math.sin(z * 61.0 + math.atan2(out.y, out.x) * 3.0))      # a few soft folds
	tube = Vector((axis.x, axis.y, z)) + out * (max(r + 0.010, wide) / r)
	if tube.x * s < 0.004:                                  # the two legs meet at the inseam, they never cross
		tube.x = 0.004 * s
	blend = min(1.0, (0.84 - z) / 0.08)                    # the seat eases into the tubes
	return loose.lerp(tube, blend)


def parts():
	"""name -> (material, offset m, pre-filter on face centres (keep) or None, cuts[, shape(skin, normal) -> position])"""
	out = {}
	arms_off = lambda c: abs(c.x) < 0.24       # the hanging hands share the legs' height
	# --- cap: above a plane from the brow down to the nape
	brow, nape = V(0, -0.10, 1.672), V(0, 0.09, 1.585)
	n = V(0, -(nape.z - brow.z), nape.y - brow.y).normalized()      # perpendicular to brow -> nape, pointing up
	out["cap"] = ("leather_armor_red", 0.012, lambda c: c.z > 1.50, [(brow, -n, None)])
	band = n * 0.03
	out["cap_band"] = ("leather_armor_dark", 0.019, lambda c: c.z > 1.50, [(brow, -n, None), (brow + band, n, None)])
	# --- chest
	cuts = [below(0.815), above(1.452)]
	for s in (1.0, -1.0):
		cuts.append(arm_plane(PM.SHOULDER, PM.ELBOW, 0.62, s, True, is_arm(s)))
	out["jerkin"] = ("leather_armor_red", 0.013, None, cuts)
	out["belt"] = ("leather_armor_dark", 0.021, arms_off, [below(0.925), above(0.985)])
	for s, tag in ((1.0, "l"), (-1.0, "r")):
		out[f"pauldron_{tag}"] = ("leather_armor_dark", 0.024, None,
			[(V(0.115 * s, 0, 0), V(-s, 0, 0), None), arm_plane(PM.SHOULDER, PM.ELBOW, 0.40, s, True, None), above(1.47)])
		out[f"bracer_{tag}"] = ("leather_armor_dark", 0.014, is_arm(s, 0.30),
			[arm_plane(PM.ELBOW, PM.WRIST, 0.14, s, False, None), arm_plane(PM.ELBOW, PM.WRIST, 0.88, s, True, None)])
	# --- pants
	out["pants"] = ("leather_armor_hide", 0.007, arms_off, [below(0.30), above(0.965)], trousers)
	out["boots"] = ("leather_armor_dark", 0.016, arms_off, [above(0.335)])
	out["boot_cuff"] = ("leather_armor_dark", 0.030, arms_off, [below(0.275), above(0.345)])
	return out


MODELS = {
	"leather_cap": ("cap", "cap_band"),
	"leather_chest": ("jerkin", "belt", "pauldron_l", "pauldron_r", "bracer_l", "bracer_r"),
	"leather_pants": ("pants", "boots", "boot_cuff"),
}


def cut_part(body, name, spec, mats):
	mat_name, offset, keep, cuts = spec[:4]
	shape = spec[4] if len(spec) > 4 else None
	ob = body.copy()
	ob.data = body.data.copy()
	ob.name = ob.data.name = name
	bpy.context.scene.collection.objects.link(ob)
	bm = bmesh.new()
	bm.from_mesh(ob.data)
	if keep:
		bmesh.ops.delete(bm, geom=[f for f in bm.faces if not keep(f.calc_center_median())], context="FACES")
	for co, no, where in cuts:
		faces = [f for f in bm.faces if where is None or where(f.calc_center_median())]
		geom = list({v for f in faces for v in f.verts}) + list({e for f in faces for e in f.edges}) + faces
		bmesh.ops.bisect_plane(bm, geom=geom, dist=1e-5, plane_co=co, plane_no=no, clear_outer=True, clear_inner=False)
	if not bm.faces:
		raise RuntimeError(f"{name}: nothing left after the cuts")
	bm.normal_update()
	skin = {v: v.co.copy() for v in bm.verts}
	normal = {v: v.normal.copy() for v in bm.verts}
	for v in bm.verts:
		v.co = shape(skin[v], normal[v]) if shape else skin[v] + normal[v] * offset
	# close every hem back onto the skin
	rim = {}
	for e in [e for e in bm.edges if e.is_boundary]:
		face = e.link_faces[0]
		a, b = None, None
		for loop in face.loops:
			if loop.edge == e:
				a, b = loop.vert, loop.link_loop_next.vert
		for v in (a, b):
			if v not in rim:
				rim[v] = bm.verts.new(skin[v] - normal[v] * RIM_INSET, v)
		bm.faces.new((b, a, rim[a], rim[b]), face)
	bm.normal_update()
	# box projection at TILE_METERS per tile
	uv = bm.loops.layers.uv.verify()
	for f in bm.faces:
		n = f.normal
		ax = max(range(3), key=lambda i: abs(n[i]))
		for loop in f.loops:
			c = loop.vert.co
			u, v = ((c.y, c.z), (c.x, c.z), (c.x, c.y))[ax]
			loop[uv].uv = (u / TILE_METERS, v / TILE_METERS)
		f.smooth = True
	bm.to_mesh(ob.data)
	bm.free()
	ob.data.materials.clear()
	ob.data.materials.append(mats[mat_name])
	return ob


# ------------------------------------------------------------------ textures
def tile_noise(rng, cells):
	"""Value noise that tiles: a cells x cells grid, bilinear with wrap, at TEX px."""
	g = rng.random((cells, cells))
	t = np.arange(TEX) * cells / TEX
	i = np.floor(t).astype(int)
	f = t - i
	f = f * f * (3 - 2 * f)
	a, b = i % cells, (i + 1) % cells
	rows = g[a][:, a] * (1 - f)[None, :] + g[a][:, b] * f[None, :]
	rows2 = g[b][:, a] * (1 - f)[None, :] + g[b][:, b] * f[None, :]
	return rows * (1 - f)[:, None] + rows2 * f[:, None]


def write_texture(name, seed, save=True):
	"""The material, and with save its png / vmat (the female pieces reuse the files the man's run wrote)."""
	base, tones, crease = MATERIALS[name]
	rng = np.random.default_rng(seed)
	# three tones in soft patches, as worn leather
	field = tile_noise(rng, 6) * 0.6 + tile_noise(rng, 14) * 0.3 + tile_noise(rng, 40) * 0.1
	lo, hi = np.quantile(field, 0.33), np.quantile(field, 0.72)
	img = np.zeros((TEX, TEX, 3), np.float32)
	img[:] = tones[1]
	img[field < lo] = tones[0]
	img[field > hi] = tones[2]
	# pore grain: single dark and light texels
	g = rng.random((TEX, TEX))
	img[g < 0.07] *= 0.90
	img[g > 0.95] *= 1.07
	# a sparse net of creases: short wandering walks, wrapped at the edges
	for _ in range(16):
		x, y = rng.integers(0, TEX, 2)
		ang = rng.uniform(0, math.tau)
		for _ in range(int(rng.integers(18, 60))):
			img[int(y) % TEX, int(x) % TEX] = np.array(crease, np.float32) * 0.5 + img[int(y) % TEX, int(x) % TEX] * 0.5
			ang += rng.uniform(-0.45, 0.45)
			x += math.cos(ang)
			y += math.sin(ang)
	img = np.clip(img, 0, 255) / 255.0
	rgba = np.concatenate([img, np.ones((TEX, TEX, 1), np.float32)], axis=2)
	im = bpy.data.images.new(name, TEX, TEX, alpha=False)
	im.pixels.foreach_set(rgba[::-1].ravel())
	im.filepath_raw = os.path.join(MODEL_DIR, name + ".png")
	im.file_format = "PNG"
	if save:
		im.save()
	mat = bpy.data.materials.new(name)
	mat.use_nodes = True
	bsdf = mat.node_tree.nodes["Principled BSDF"]
	tex = mat.node_tree.nodes.new("ShaderNodeTexImage")
	tex.image = im
	tex.interpolation = "Closest"
	mat.node_tree.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
	bsdf.inputs["Roughness"].default_value = 0.85
	if not save:
		return mat
	with open(os.path.join(MODEL_DIR, name + ".vmat"), "w", newline="\n") as f:
		f.write(f"""// Leather armor on the project's own player body (Blender/scripts/create_leather_armor.py): 256 px, tiles every 0.5 m.
Layer0
{{
	shader "shaders/pixel_lit.shader"

	PixelRoughness "0.850"
	PixelFlatShading "0.000"
	PixelTexelLighting "0.000"
	TextureColor "{MODEL_REL}/{name}.png"
}}
""")
	return mat


# ------------------------------------------------------------------ engine files
def write_vmdl(model, used):
	names = [f"{model}_lod{i}" for i in range(len(LOD_RATIOS))]
	remaps = "".join(f"""							{{
								from = "{m}.vmat"
								to = "{MODEL_REL}/{m}.vmat"
							}},
""" for m in used)
	meshes = ""
	for n in names:
		others = ", ".join(f'"{o}"' for o in names if o != n)
		meshes += f"""					{{
						_class = "RenderMeshFile"
						name = "{n}"
						filename = "{MODEL_REL}/{model}.fbx"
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
							exception_list = [ {others} ]
						}}
					}},
"""
	groups = "".join(f"""					{{
						_class = "LODGroup"
						switch_threshold = {i * 400.0:0.1f}
						meshes = [ "{n}" ]
					}},
""" for i, n in enumerate(names))
	with open(os.path.join(MODEL_DIR, model + ".vmdl"), "w", newline="\n") as f:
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
						note = "Same 0.4 as the body it is bone-merged onto (models/player/body/player_body_v3.vmdl)."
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
{remaps}						]
						use_global_default = false
						global_default_material = "{MODEL_REL}/{used[0]}.vmat"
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
{meshes}				]
			}},
			{{
				_class = "LODGroupList"
				children =
				[
{groups}				]
			}},
		]
		model_archetype = ""
		primary_associated_entity = ""
		anim_graph_name = ""
		base_model_name = ""
	}}
}}
""")


def build_model(model, part_names, body, rig, mats):
	"""One piece cut from `body` (the man's or the woman's LOD0), exported as `model`.fbx / .vmdl."""
	spec = parts()
	obs = [cut_part(body, p, spec[p], mats) for p in part_names]
	PM.activate(obs[0])
	for o in obs:
		o.select_set(True)
	bpy.ops.object.join()
	base = bpy.context.view_layer.objects.active
	base.name = base.data.name = f"{model}_lod0"
	bpy.ops.object.vertex_group_limit_total(group_select_mode="ALL", limit=4)
	bpy.ops.object.vertex_group_normalize_all(group_select_mode="ALL", lock_active=False)
	loose = sum(1 for v in base.data.vertices if not v.groups)
	if loose:
		raise RuntimeError(f"{model}: {loose} vertices have no bone")
	lods = [base]
	for i, ratio in enumerate(LOD_RATIOS[1:], start=1):
		o = base.copy()
		o.data = base.data.copy()
		o.name = o.data.name = f"{model}_lod{i}"
		bpy.context.scene.collection.objects.link(o)
		o.modifiers.clear()
		dec = o.modifiers.new("dec", "DECIMATE")
		dec.ratio = ratio
		PM.activate(o)
		bpy.ops.object.modifier_apply(modifier="dec")
		bpy.ops.object.vertex_group_limit_total(group_select_mode="ALL", limit=4)
		bpy.ops.object.vertex_group_normalize_all(group_select_mode="ALL", lock_active=False)
		arm = o.modifiers.new("Armature", "ARMATURE")
		arm.object = rig
		lods.append(o)
	for o in lods:
		o.data.calc_loop_triangles()
		print(f"[leather] {o.name}: {len(o.data.loop_triangles)} tris")
	bpy.ops.object.select_all(action="DESELECT")
	rig.select_set(True)
	for o in lods:
		o.select_set(True)
	bpy.context.view_layer.objects.active = rig
	blend_beside.export_fbx(
		filepath=os.path.join(MODEL_DIR, model + ".fbx"), use_selection=True, object_types={"ARMATURE", "MESH"},
		add_leaf_bones=False, bake_anim=False, apply_unit_scale=True, apply_scale_options="FBX_SCALE_NONE",
		bake_space_transform=False, axis_forward="-Z", axis_up="Y", use_armature_deform_only=True,
		mesh_smooth_type="OFF", path_mode="STRIP", embed_textures=False)
	used = []
	for p in part_names:
		if spec[p][0] not in used:
			used.append(spec[p][0])
	write_vmdl(model, used)
	return lods


def main():
	argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
	os.makedirs(MODEL_DIR, exist_ok=True)
	female = "female" in argv
	if female:
		# her body file holds the same rig and her LOD0 (create_player_variants.py writes it)
		bpy.ops.wm.open_mainfile(filepath=os.path.join(PM.MODEL_DIR, FEMALE_BODY + ".blend"))
	else:
		bpy.ops.wm.open_mainfile(filepath=PM.RIG_BLEND)
	rig = next(o for o in bpy.data.objects if o.type == "ARMATURE")
	rig.data.pose_position = "REST"
	rig.animation_data_clear()
	body = bpy.data.objects[(FEMALE_BODY + "_lod0") if female else BODY]
	mats = {name: write_texture(name, 11 + i, save=not female) for i, name in enumerate(MATERIALS)}
	shown = []
	for model, part_names in MODELS.items():
		lods = build_model(model + FEMALE_SUFFIX if female else model, part_names, body, rig, mats)
		shown.append(lods[0])
		for o in lods[1:]:
			o.hide_render = True
	if "render" in argv:
		out = argv[argv.index("render") + 1]
		for o in bpy.data.objects:
			if o.type == "MESH" and o not in shown and o is not body:
				o.hide_render = True
		PM.render_views(out, rig, tag="leather_armor" + (FEMALE_SUFFIX if female else ""))
	print("[leather] DONE", MODEL_DIR)


if __name__ == "__main__":
	main()
