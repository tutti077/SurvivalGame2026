"""The stasis suit: the grey skin-tight fabric suit every player wears (players only since 2026-12-02: scavs wear
a hide loin cloth, create_scav_loincloth.py) (Mark 2026-12-01: "all grey skin tight
fabric suit with black collar and wrist things, like thin black line on those areas ... no hat").

    "C:/Program Files/Blender Foundation/Blender 5.1/blender.exe" -b --python "Blender/scripts/create_stasis_suit.py"

Writes, under Assets/models/player/stasis_suit/:
  stasis_suit.png / .vmat          dark grey weave on a 256 x 256 texel grid in the BODY's own UV layout, a thin black line
                                   where the suit ends at the neck and at each wrist; pixel_lit (point filtered). The file
                                   is 1024 px: each fabric texel is a 4 x 4 block and only the line edges use the fine grid
                                   (Mark 2026-12-01 "clean up the dark band": at 256 px the band was a staircase)
  stasis_suit_fabric.png / .vmat   the same weave for the briefs mesh (its UVs are its own, not the body's)
  stasis_suit_band.png / .vmat     stasis_suit.png plus the wingsuit band; the model's material group wingsuit_band
                                   swaps it in (the player wears it, scavs do not)
  stasis_suit.vmdl                 the engine human body's chest (torso + arms) and legs + briefs meshes - read straight
                                   from the engine's own FBX files, LODs included - under those two materials, plus the boots
  stasis_boots.fbx / .blend        the suit's shoes (Mark 2026-12-01: "give the stasis suit shoes? it just seems like pajamas"):
                                   one faceted ankle boot per foot, a shell built round the engine foot mesh, each fixed
                                   to its ankle bone (a stiff boot: the toes inside do not bend it). The FBX and
                                   stasis_boots.blend hold each boot in its ankle bone's frame (how the vmdl reads a
                                   bone-parented mesh); stasis_suit.blend shows them on the feet
  stasis_boots.png / .vmat         128 x 128: dark upper, lighter rubber rand, treaded sole
  stasis_suit.blend                the same meshes with the suit texture on them, for looking at / repainting

Skin-tight means the suit IS the body's surface: no new geometry. The model is worn as a bone-merged child of the body
renderer (prefabs/player/basicplayer) while the body's own Chest / Legs / Feet body groups are
switched off, so skin shows only at the head and the hands and the suit cannot clip or z-fight in any pose. The model
carries the same three body groups, so a worn piece that hides a body part hides the suit there too
(PlayerAnimation.WornClothing.cs).

The lines are found in 3D, not drawn in UV space: every texel's place on the body is rasterised from the mesh, and it is
black when that place is within LINE_WIDTH of the open edge at the neck / wrist.
"""
import os
import struct
import sys
import zlib

import bmesh
import bpy
import numpy as np
from mathutils import Quaternion, Vector
from mathutils.bvhtree import BVHTree

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import blend_beside  # every FBX gets an editable .blend of the same name beside it

ROOT = r"M:\s&box\Projects\SurvivalGame2026"
ENGINE_BODY_DIR = r"M:/SteamLibrary/steamapps/common/sbox/addons/citizen/Assets/models/citizen_human/bodies/male"
ENGINE_BODY_REL = "models/citizen_human/bodies/male"
MODEL_REL = "models/player/stasis_suit"
MODEL_DIR = os.path.join(ROOT, "Assets", *MODEL_REL.split("/"))
NAME = "stasis_suit"

TEX = 256                          # the fabric's texel grid
LINE_SCALE = 4                     # the file is TEX * LINE_SCALE wide: every fabric texel is a 4 x 4 block, and the black
OUT = TEX * LINE_SCALE             # lines are cut on the fine grid so their edges are clean curves, not 256 px stairs
SEED = 885922                      # the first stasis pod serial
GREY = (74, 77, 82)                # sRGB, dark and a touch cool (Mark 2026-12-01: "darker grey")
LINE = (17, 17, 20)
# Two-tone panels (Mark 2026-12-01: "darker under the arms and down the legs ... not so in the middle of the torso and
# just a band down the legs"): the underside of each arm, a strip down each flank from the armpit, narrowing into a band
# down the outside of each leg. The middle of the torso, the shoulders and the rest of the legs stay GREY.
PANEL = (43, 45, 50)
ARM_PANEL_HALF_ANGLE = 58.0        # degrees either side of straight under the arm
FLANK_HALF_WIDTH_M = (0.062, 0.036)  # half the strip's front-to-back width: at the armpit, at the hip
LEG_BAND_HALF_WIDTH_M = 0.032
# The wingsuit band (the player's suit only, material group wingsuit_band): a strap from elbow to elbow up the back of
# each arm and across the top of the shoulder blades just below the neck. The wing membrane opens from it
# (PlayerAnimation.Wingsuit.cs builds that from the same bones).
BAND = (12, 12, 14)
BAND_STITCH = (70, 73, 80)
BAND_WIDTH_M = 0.024
BAND_STITCH_WIDTH_M = 0.004
BAND_BELOW_NECK_M = 0.065          # how far under the neck bone the strap crosses the back
COLLAR_WIDTH_M = 0.017             # the black line at the neck
WRIST_WIDTH_M = 0.015              # and at each wrist
# Boots (metres, on the engine foot mesh in its bind pose).
BOOTS = "stasis_boots"
BOOT_TEX = 128
BOOT_SHELL_M = 0.009               # how far the boot stands off the foot
BOOT_SOLE_M = 0.012                # sole thickness under the foot (the foot stands on z = 0, so the sole dips this far)
BOOT_RAND_M = 0.03                 # height of the rubber rand above the sole's bottom
BOOT_VAMP_M = 0.085                # height where the low foot part ends and the ankle shaft takes over
BOOT_CUFF_M = 0.035                # the cuff above the foot mesh's top edge
BOOT_FACES = 150                   # triangles per boot after simplifying the hull
BOOT_UPPER = (34, 35, 39)
BOOT_RAND = (66, 68, 72)
BOOT_SOLE = (22, 22, 24)
# A mesh with a parent_bone in the vmdl is read in THAT BONE'S frame, so each boot is written in its ankle bone's
# bind frame. Blender's FBX importer re-orients bones, so the frames come from the engine itself
# (Model.GetBoneTransform on models/player/human_male_sword.vmdl: position in inches, rotation x, y, z, w);
# the position is checked against the armature below, so an engine rig change stops the script instead of
# shipping crooked boots. Engine model space = (-y, x, z) of Blender's, 39.37 inches to the metre.
ANKLE_BIND = {
	"L": ((-1.9269559, 7.432425, 3.6097145), (0.64447045, 0.29114074, -0.16274069, 0.68804824)),
	"R": ((-1.9260156, -7.432341, 3.6095963), (0.6881028, 0.16283321, -0.29120144, 0.6443613)),
}
INCHES = 39.37
# Atlas rows (image row 0 = top): upper, rand, sole.
BOOT_ROWS = {"upper": (0, 72), "rand": (72, 92), "sole": (92, 128)}

# LOD switch distances of the engine human body (citizen_human_male.vmdl), so suit and hands change together.
LOD_SWITCH = [0.0, 10.0, 20.0, 40.0]
LOD_FILES = ["citizen_human_body_male.fbx", "citizen_human_male_LOD1.fbx", "citizen_human_male_LOD2.fbx", "citizen_human_male_LOD3.fbx"]


# ---------------------------------------------------------------- png
def write_png(path, rgb):
	h, w, _ = rgb.shape
	raw = b"".join(b"\x00" + rgb[y].astype(np.uint8).tobytes() for y in range(h))

	def chunk(tag, data):
		return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF)

	with open(path, "wb") as f:
		f.write(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 2, 0, 0, 0))
				+ chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b""))


# ---------------------------------------------------------------- fabric
def weave(rng):
	"""Grey knit: a 2-texel basket weave, per-texel grain and slow blotches. Never one flat colour."""
	y, x = np.mgrid[0:TEX, 0:TEX]
	basket = (((x // 2) + (y // 2)) % 2) * 2.0 - 1.0                # +-1 in 2 x 2 blocks
	thread = ((x + y) % 2) * 2.0 - 1.0                              # the single threads inside a block
	grain = rng.normal(0.0, 1.0, (TEX, TEX))
	# slow value drift: a few low sine waves (tiles, so wrapped UVs never show an edge)
	drift = np.zeros((TEX, TEX))
	for _ in range(5):
		fx, fy = rng.integers(1, 4, 2)
		drift += np.sin((x * fx + y * fy) * (2 * np.pi / TEX) + rng.uniform(0, 6.28))
	value = basket * 2.0 + thread * 1.0 + grain * 2.2 + drift * 1.4
	rgb = np.stack([GREY[i] + value for i in range(3)], axis=-1)
	return rgb


# ---------------------------------------------------------------- mesh -> texels
def tri_data(obj):
	"""Per triangle: 3 uv (u, v) and 3 world positions."""
	mesh = obj.data
	mesh.calc_loop_triangles()
	uv = mesh.uv_layers[0].data
	mw = np.array(obj.matrix_world)
	co = np.array([v.co[:] for v in mesh.vertices])
	co = co @ mw[:3, :3].T + mw[:3, 3]
	uvs, pos = [], []
	for t in mesh.loop_triangles:
		uvs.append([uv[l].uv[:] for l in t.loops])
		pos.append([co[v] for v in t.vertices])
	return np.array(uvs), np.array(pos), co


def world_bvh(obj, co):
	return BVHTree.FromPolygons([tuple(c) for c in co], [tuple(p.vertices) for p in obj.data.polygons])


def grow_into_gutter(mask, covered):
	"""A painted region bleeds into the empty gutter beside its island, so the island's edge samples keep its colour."""
	for _ in range(LINE_SCALE):
		grown = mask.copy()
		for dy, dx in ((0, 1), (0, -1), (1, 0), (-1, 0)):
			grown |= np.roll(mask, (dy, dx), (0, 1)) & ~covered
		mask = grown
	return mask


def panel_points(points, rig, arms):
	"""Which body points are on a dark panel. Mirrored to the left side (x >= 0); rig = bone heads of the left side."""
	p = points.copy()
	p[:, 0] = np.abs(p[:, 0])
	dark = np.zeros(len(p), bool)
	on_arm = np.zeros(len(p), bool)
	if arms:
		# under the arm: within ARM_PANEL_HALF_ANGLE of the arm's underside (down and toward the body), per arm bone
		for a, b in ((rig["arm_upper_L"], rig["arm_lower_L"]), (rig["arm_lower_L"], rig["hand_L"])):
			axis = (b - a) / np.linalg.norm(b - a)
			under = np.array([-0.45, 0.0, -1.0])
			under = under - axis * under.dot(axis)
			under /= np.linalg.norm(under)
			t = (p - a) @ axis
			radial = (p - a) - t[:, None] * axis
			r = np.linalg.norm(radial, axis=1)
			seg = (t > 0.0) & (t < np.linalg.norm(b - a) + 0.05) & (r < 0.078) & ~on_arm
			facing = (radial @ under) / np.maximum(r, 1e-6)
			dark |= seg & (facing > np.cos(np.radians(ARM_PANEL_HALF_ANGLE)))
			on_arm |= seg
	# flank strip and leg band: a strip of constant width centred on the side line of the torso / the leg
	armpit, hip = rig["arm_upper_L"][2] - 0.045, rig["pelvis"][2]
	z = p[:, 2]
	torso = ~on_arm & (z <= armpit) & (z > hip)
	f = np.clip((armpit - z) / (armpit - hip), 0.0, 1.0)
	half = FLANK_HALF_WIDTH_M[0] + (FLANK_HALF_WIDTH_M[1] - FLANK_HALF_WIDTH_M[0]) * f
	dark |= torso & (np.abs(p[:, 1] - rig["pelvis"][1]) < half) & (p[:, 0] > 0.09)
	# legs: centre line through hip joint, knee, ankle; the band is on the outer side
	joints = [rig["leg_upper_L"], rig["leg_lower_L"], rig["ankle_L"]]
	zs = np.array([j[2] for j in joints])[::-1]
	cx = np.interp(z, zs, np.array([j[0] for j in joints])[::-1])
	cy = np.interp(z, zs, np.array([j[1] for j in joints])[::-1])
	leg = ~on_arm & (z <= hip)
	# the strip's centre eases from the torso's side line to the leg's own over the top of the thigh
	ease = np.clip((hip - z) / 0.25, 0.0, 1.0)
	centre_y = rig["pelvis"][1] + (cy - rig["pelvis"][1]) * ease
	half_leg = FLANK_HALF_WIDTH_M[1] + (LEG_BAND_HALF_WIDTH_M - FLANK_HALF_WIDTH_M[1]) * ease
	dark |= leg & (np.abs(p[:, 1] - centre_y) < half_leg) & (p[:, 0] > cx + 0.015)
	return dark


def band_path(chest, co, rig):
	"""The wingsuit band's centre line on the back of the body: left elbow -> shoulder -> under the neck -> right elbow."""
	bvh = world_bvh(chest, co)
	elbow, shoulder = rig["arm_lower_L"], rig["arm_upper_L"]
	centre = np.array([0.0, shoulder[1], rig["neck_0"][2] - BAND_BELOW_NECK_M])
	guide = [elbow + (shoulder - elbow) * t for t in np.linspace(0.0, 1.0, 28)]
	guide += [shoulder + (centre - shoulder) * t for t in np.linspace(0.0, 1.0, 28)[1:]]
	half = []
	for g in guide:
		hit = bvh.ray_cast(Vector((g[0], g[1] + 0.6, g[2])), Vector((0.0, -1.0, 0.0)))[0]   # from behind, onto the back
		if hit is not None:
			half.append(np.array(hit[:]))
	path = half + [h * np.array([-1.0, 1.0, 1.0]) for h in reversed(half[:-1])]
	return np.array([(path[i], path[i + 1]) for i in range(len(path) - 1)])


def open_edge_segments(obj, co, keep):
	"""World-space segments of the mesh's open (one-face) edges whose two ends pass keep(point)."""
	mesh = obj.data
	count = {}
	for poly in mesh.polygons:
		for key in poly.edge_keys:
			count[key] = count.get(key, 0) + 1
	segs = [(co[a], co[b]) for (a, b), n in count.items() if n == 1 and keep(co[a]) and keep(co[b])]
	return np.array(segs)


def rasterise(uvs, pos):
	"""covered[y, x], place[y, x] (world position at the texel centre). Image row 0 = v 1."""
	covered = np.zeros((OUT, OUT), bool)
	place = np.zeros((OUT, OUT, 3))
	for (a, b, c), (pa, pb, pc) in zip(uvs, pos):
		xs = np.array([a[0], b[0], c[0]]) * OUT
		ys = (1.0 - np.array([a[1], b[1], c[1]])) * OUT
		x0, x1 = int(np.floor(xs.min() - 1)), int(np.ceil(xs.max() + 1))
		y0, y1 = int(np.floor(ys.min() - 1)), int(np.ceil(ys.max() + 1))
		den = (ys[1] - ys[2]) * (xs[0] - xs[2]) + (xs[2] - xs[1]) * (ys[0] - ys[2])
		if abs(den) < 1e-12:
			continue
		gy, gx = np.mgrid[y0:y1, x0:x1]
		px, py = gx + 0.5, gy + 0.5
		w0 = ((ys[1] - ys[2]) * (px - xs[2]) + (xs[2] - xs[1]) * (py - ys[2])) / den
		w1 = ((ys[2] - ys[0]) * (px - xs[2]) + (xs[0] - xs[2]) * (py - ys[2])) / den
		w2 = 1.0 - w0 - w1
		# a little slack so texels the triangle only grazes still carry the line (point filtering samples them)
		slack = 0.6 / max(1.0, np.sqrt(abs(den)))
		inside = (w0 >= -slack) & (w1 >= -slack) & (w2 >= -slack)
		if not inside.any():
			continue
		p = w0[..., None] * pa + w1[..., None] * pb + w2[..., None] * pc
		iy, ix = gy[inside] % OUT, gx[inside] % OUT
		covered[iy, ix] = True
		place[iy, ix] = p[inside]
	return covered, place


def distance_to_segments(points, segs):
	"""Shortest distance from each point (n, 3) to any segment (m, 2, 3)."""
	a, b = segs[:, 0], segs[:, 1]
	ab = b - a
	ap = points[:, None, :] - a[None]
	t = np.clip((ap * ab[None]).sum(-1) / np.maximum((ab * ab).sum(-1), 1e-12)[None], 0.0, 1.0)
	d = ap - t[..., None] * ab[None]
	return np.sqrt((d * d).sum(-1)).min(axis=1)


def import_fbx(filename):
	before = set(bpy.data.objects)
	bpy.ops.import_scene.fbx(filepath=os.path.join(ENGINE_BODY_DIR, filename))
	return [o for o in bpy.data.objects if o not in before]


# ---------------------------------------------------------------- vmdl
def mesh_node(name, fbx, include, parent_bone=""):
	names = ", ".join(f'"{n}"' for n in include)
	filename = fbx if "/" in fbx else f"{ENGINE_BODY_REL}/{fbx}"
	return f"""					{{
						_class = "RenderMeshFile"
						name = "{name}"
						filename = "{filename}"
						import_translation = [ 0.0, 0.0, 0.0 ]
						import_rotation = [ 0.0, 0.0, 0.0 ]
						import_scale = 1.0
						align_origin_x_type = "None"
						align_origin_y_type = "None"
						align_origin_z_type = "None"
						parent_bone = "{parent_bone}"
						import_filter =
						{{
							exclude_by_default = true
							exception_list = [ {names} ]
						}}
					}},
"""


def write_vmdl(lod_objects):
	"""lod_objects[lod] = {'chest': [object names], 'legs': [...], 'feet': [...]} as found in each engine FBX.
	The Feet body group is the boots (one mesh per foot on its ankle bone, the same mesh at every LOD)."""
	meshes, lod_groups = "", ""
	parts = ("chest", "legs")
	boots = ("boot_L", "boot_R")
	for side in ("L", "R"):
		meshes += mesh_node(f"boot_{side}", f"{MODEL_REL}/{BOOTS}.fbx", [f"stasis_boot_{side}"], parent_bone=f"ankle_{side}")
	for lod, found in enumerate(lod_objects):
		suffix = "" if lod == 0 else f"_lod{lod}"
		for part in parts:
			meshes += mesh_node(part + suffix, LOD_FILES[lod], found[part])
		listed = "\n".join([f'\t\t\t\t\t\t\t"{part}{suffix}",' for part in parts] + [f'\t\t\t\t\t\t\t"{b}",' for b in boots])
		lod_groups += f"""					{{
						_class = "LODGroup"
						switch_threshold = {LOD_SWITCH[lod]}
						meshes =
						[
{listed}
						]
					}},
"""
	body_groups = ""
	for part in parts + ("feet",):
		if part == "feet":
			listed = "\n".join(f'\t\t\t\t\t\t\t\t\t"{b}",' for b in boots)
		else:
			listed = "\n".join(f'\t\t\t\t\t\t\t\t\t"{part}{"" if lod == 0 else f"_lod{lod}"}",' for lod in range(len(lod_objects)))
		body_groups += f"""					{{
						_class = "BodyGroup"
						name = "{part.capitalize()}"
						children =
						[
							{{
								_class = "BodyGroupChoice"
								meshes =
								[
{listed}
								]
							}},
							{{
								_class = "BodyGroupChoice"
								meshes = [  ]
							}},
						]
						hidden_in_tools = false
					}},
"""
	text = f"""<!-- kv3 encoding:text:version{{e21c7f3c-8a33-41c5-9977-a76d3a32aa0d}} format:modeldoc30:version{{8c2d7a91-9c42-4bf0-883a-5a3b1762d4f1}} -->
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
						note = "The engine human sources are in centimetres (citizen_human_male.vmdl does the same)."
						scale = 0.3937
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
								from = "male_body.vmat"
								to = "{MODEL_REL}/{NAME}.vmat"
							}},
							{{
								from = "underwear.vmat"
								to = "{MODEL_REL}/{NAME}_fabric.vmat"
							}},
							{{
								from = "{BOOTS}.vmat"
								to = "{MODEL_REL}/{BOOTS}.vmat"
							}},
						]
						use_global_default = false
						global_default_material = ""
					}},
					{{
						_class = "MaterialGroup"
						name = "wingsuit_band"
						remaps =
						[
							{{
								from = "{MODEL_REL}/{NAME}.vmat"
								to = "{MODEL_REL}/{NAME}_band.vmat"
							}},
						]
					}},
				]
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
{lod_groups}				]
			}},
			{{
				_class = "BodyGroupList"
				children =
				[
{body_groups}				]
			}},
		]
		model_archetype = ""
		primary_associated_entity = ""
		anim_graph_name = ""
		base_model_name = ""
	}}
}}
"""
	with open(os.path.join(MODEL_DIR, NAME + ".vmdl"), "w", encoding="utf-8", newline="\n") as f:
		f.write(text)


# ---------------------------------------------------------------- boots
def boots_texture(rng):
	tex = np.zeros((BOOT_TEX, BOOT_TEX, 3))
	y, x = np.mgrid[0:BOOT_TEX, 0:BOOT_TEX]
	grain = rng.normal(0.0, 1.0, (BOOT_TEX, BOOT_TEX))
	for key, colour in (("upper", BOOT_UPPER), ("rand", BOOT_RAND), ("sole", BOOT_SOLE)):
		r0, r1 = BOOT_ROWS[key]
		value = grain * 2.6
		if key == "upper":                                          # worn leather: soft blotches, a few pale scuffs
			for _ in range(4):
				fx, fy = rng.integers(1, 4, 2)
				value = value + np.sin((x * fx + y * fy) * (2 * np.pi / BOOT_TEX) + rng.uniform(0, 6.28)) * 1.5
			scuff = rng.random((BOOT_TEX, BOOT_TEX)) > 0.985
			value = value + scuff * 9.0
		elif key == "rand":                                         # moulded rubber: fine vertical ribbing
			value = value + ((x // 2) % 2) * 5.0
		else:                                                       # tread: chevron bars
			value = value + (((x + np.abs((y % 16) - 8)) // 4) % 2) * 9.0
		band = np.stack([colour[i] + value for i in range(3)], axis=-1)
		tex[r0:r1] = band[r0:r1]
	return tex


def build_boots(feet, rng):
	"""One boot per foot: shells of the foot mesh stood off by BOOT_SHELL_M (a low foot part on a flat sole, an ankle
	shaft with a cuff above the mesh's top edge), about BOOT_FACES flat-shaded triangles. Returns the two objects
	(left = +x)."""
	mesh = feet.data
	mw = feet.matrix_world
	co = np.array([(mw @ v.co)[:] for v in mesh.vertices])
	normal = np.array([(mw.to_3x3() @ v.normal).normalized()[:] for v in mesh.vertices])
	material = bpy.data.materials.new(BOOTS)
	top = co[:, 2].max()
	boots = []
	for side, sign in (("L", 1.0), ("R", -1.0)):
		pick = co[:, 0] * sign > 0
		pts = co[pick] + normal[pick] * BOOT_SHELL_M
		centre = pts[:, :2].mean(axis=0)
		# sole: everything near the ground drops to one flat plane, a touch wider than the foot
		low = pts[pts[:, 2] < 0.035].copy()
		low[:, :2] = centre + (low[:, :2] - centre) * 1.04
		low[:, 2] = -BOOT_SOLE_M
		# cuff: the top ring again, higher and a little wider
		ring = pts[co[pick][:, 2] > top - 0.012].copy()
		ring_centre = ring[:, :2].mean(axis=0)
		ring[:, :2] = ring_centre + (ring[:, :2] - ring_centre) * 1.06
		ring[:, 2] = top + BOOT_CUFF_M
		# Two convex shells, so the boot is a shoe with an ankle shaft and not one wedge from toe to cuff: the foot
		# (everything under the ankle bone, on its sole) and the shaft (ankle up to the cuff).
		foot = np.vstack([pts[pts[:, 2] < BOOT_VAMP_M], low])
		foot[:, 2] = np.maximum(foot[:, 2], -BOOT_SOLE_M)
		shaft = np.vstack([pts[pts[:, 2] > BOOT_VAMP_M - 0.03], ring])

		bm = bmesh.new()
		for cloud, share in ((foot, 0.6), (shaft, 0.4)):
			part = bmesh.new()
			for point in cloud:
				part.verts.new(point)
			bmesh.ops.convex_hull(part, input=part.verts)
			loose = [v for v in part.verts if not v.link_faces]
			bmesh.ops.delete(part, geom=loose, context="VERTS")
			bmesh.ops.triangulate(part, faces=part.faces)
			temp = bpy.data.meshes.new("hull")
			part.to_mesh(temp)
			part.free()
			temp_obj = bpy.data.objects.new("hull", temp)
			bpy.context.scene.collection.objects.link(temp_obj)
			decimate = temp_obj.modifiers.new("simplify", "DECIMATE")
			decimate.ratio = min(1.0, BOOT_FACES * share / max(1, len(temp.polygons)))
			bpy.context.view_layer.objects.active = temp_obj
			bpy.ops.object.modifier_apply(modifier=decimate.name)
			bm.from_mesh(temp_obj.data)
			bpy.data.objects.remove(temp_obj, do_unlink=True)
		data = bpy.data.meshes.new(f"stasis_boot_{side}")
		bm.to_mesh(data)
		bm.free()
		obj = bpy.data.objects.new(f"stasis_boot_{side}", data)
		bpy.context.scene.collection.objects.link(obj)
		data.materials.append(material)

		# UVs: sole faces by plan position, the rest wrapped round the foot by angle, rand / upper by height.
		uv = data.uv_layers.new(name="map1")
		verts = np.array([v.co[:] for v in data.vertices])
		lo, hi = verts.min(axis=0), verts.max(axis=0)
		mid = (lo[:2] + hi[:2]) / 2
		for poly in data.polygons:
			poly.use_smooth = False
			zs = verts[list(poly.vertices), 2]
			sole = poly.normal.z < -0.6 and zs.max() < -BOOT_SOLE_M + 0.004
			rand = (not sole) and zs.mean() < -BOOT_SOLE_M + BOOT_RAND_M
			r0, r1 = BOOT_ROWS["sole" if sole else "rand" if rand else "upper"]
			for loop in poly.loop_indices:
				p = verts[data.loops[loop].vertex_index]
				if sole:
					u = (p[0] - lo[0]) / (hi[0] - lo[0])
					t = (p[1] - lo[1]) / (hi[1] - lo[1])
				else:
					u = (np.arctan2(p[1] - mid[1], p[0] - mid[0]) / (2 * np.pi)) % 1.0
					z0, z1 = (-BOOT_SOLE_M, -BOOT_SOLE_M + BOOT_RAND_M) if rand else (-BOOT_SOLE_M + BOOT_RAND_M, hi[2])
					t = float(np.clip((p[2] - z0) / (z1 - z0), 0.0, 1.0))
				row = r0 + 1.5 + (1.0 - t) * (r1 - r0 - 3.0)
				uv.data[loop].uv = (u, 1.0 - row / BOOT_TEX)
		# a face that wraps past the back of the foot would smear the whole atlas across itself: keep its u together
		for poly in data.polygons:
			us = [uv.data[l].uv[0] for l in poly.loop_indices]
			if max(us) - min(us) > 0.5:
				for l in poly.loop_indices:
					if uv.data[l].uv[0] < 0.5:
						uv.data[l].uv = (uv.data[l].uv[0] + 1.0, uv.data[l].uv[1])
		d = obj.dimensions
		print(f"[stasis_suit] {obj.name}: {len(data.polygons)} faces, {d.x:.3f} x {d.y:.3f} x {d.z:.3f} m")
		boots.append(obj)

	write_png(os.path.join(MODEL_DIR, BOOTS + ".png"), np.clip(boots_texture(rng), 0, 255))
	write_vmat(BOOTS, roughness=0.6)

	# Into each ankle bone's frame for the export (see ANKLE_BIND), and back afterwards for the suit's own .blend.
	armature = next(o for o in bpy.data.objects if o.type == "ARMATURE")
	worn = {}
	for obj, side in zip(boots, ("L", "R")):
		pos, quat = ANKLE_BIND[side]
		head = armature.matrix_world @ armature.data.bones[f"ankle_{side}"].head_local
		expect = Vector((-head.y, head.x, head.z)) * INCHES
		if (expect - Vector(pos)).length > 0.05:
			raise SystemExit(f"ankle_{side}: the engine rig moved ({tuple(expect)} vs {pos}) - refresh ANKLE_BIND")
		inverse = Quaternion((quat[3], quat[0], quat[1], quat[2])).inverted()
		worn[obj.name] = [v.co.copy() for v in obj.data.vertices]
		for v in obj.data.vertices:
			local = inverse @ (Vector((-v.co.y, v.co.x, v.co.z)) * INCHES - Vector(pos))
			v.co = Vector((local.y, -local.x, local.z)) / INCHES
		obj.data.update()
	bpy.ops.object.select_all(action="DESELECT")
	for obj in boots:
		obj.select_set(True)
	bpy.context.view_layer.objects.active = boots[0]
	blend_beside.export_fbx(filepath=os.path.join(MODEL_DIR, BOOTS + ".fbx"), use_selection=True,
							 global_scale=1.0, apply_unit_scale=True, object_types={'MESH'},
							 mesh_smooth_type='OFF', path_mode='STRIP', embed_textures=False)
	for obj in boots:
		for v, co in zip(obj.data.vertices, worn[obj.name]):
			v.co = co
		obj.data.update()
	return boots


def write_vmat(name, roughness=0.9):
	with open(os.path.join(MODEL_DIR, name + ".vmat"), "w", encoding="utf-8", newline="\n") as f:
		f.write(f"""Layer0
{{
	shader "shaders/pixel_lit.shader"

	PixelRoughness "{roughness:.3f}"
	TextureColor "{MODEL_REL}/{name}.png"
}}
""")


# ---------------------------------------------------------------- main
def main():
	os.makedirs(MODEL_DIR, exist_ok=True)
	bpy.ops.wm.read_factory_settings(use_empty=True)
	rng = np.random.default_rng(SEED)

	# Every LOD file: which objects are the chest / legs (+ briefs) / feet.
	lod_objects, lod0 = [], None
	for lod, filename in enumerate(LOD_FILES):
		objs = [o for o in import_fbx(filename) if o.type == "MESH"]
		found = {"chest": [], "legs": [], "feet": []}
		for o in objs:
			lower = o.name.lower()
			if "hands" in lower:
				continue
			part = "chest" if ("chest" in lower or "torso" in lower or "arms" in lower) else \
				"feet" if "feet" in lower else "legs" if ("legs" in lower or "underwear" in lower) else None
			if part is None:
				raise SystemExit(f"{filename}: unknown body mesh {o.name}")
			found[part].append(o.name)
		print(f"[stasis_suit] {filename}: {found}")
		if not all(found.values()):
			raise SystemExit(f"{filename}: a body part is missing")
		lod_objects.append(found)
		if lod == 0:
			lod0 = {o.name: o for o in objs}
		else:
			for o in list(bpy.data.objects):
				if o.name not in lod0 and o not in lod0.values() and (o.type == "MESH" and o in objs):
					bpy.data.objects.remove(o, do_unlink=True)

	if bpy.context.scene is None or not bpy.data.scenes:
		bpy.data.scenes.new("Scene")
	boots = build_boots(next(o for name, o in lod0.items() if "feet" in name.lower()), rng)
	body_meshes = [o for name, o in lod0.items() if not any(k in name.lower() for k in ("hands", "underwear", "feet"))]
	chest = next(o for o in body_meshes if "chest" in o.name.lower())

	armature = next(o for o in bpy.data.objects if o.type == "ARMATURE")
	rig = {name: np.array((armature.matrix_world @ armature.data.bones[name].head_local)[:])
		   for name in ("arm_upper_L", "arm_lower_L", "hand_L", "neck_0", "pelvis", "leg_upper_L", "leg_lower_L", "ankle_L")}

	# Texels -> place on the body.
	covered = np.zeros((OUT, OUT), bool)
	line = np.zeros((OUT, OUT), bool)
	panel = np.zeros((OUT, OUT), bool)
	band = np.zeros((OUT, OUT), bool)
	stitch = np.zeros((OUT, OUT), bool)
	for obj in body_meshes:
		uvs, pos, co = tri_data(obj)
		cov, place = rasterise(uvs, pos)
		covered |= cov
		pts = place[cov]
		panel[cov] |= panel_points(pts, rig, arms=obj is chest)
		if obj is chest:
			top, reach = co[:, 2].max(), np.abs(co[:, 0]).max()
			collar = open_edge_segments(obj, co, lambda p: p[2] > top - 0.08 and abs(p[0]) < 0.2)
			wrists = open_edge_segments(obj, co, lambda p: abs(p[0]) > reach - 0.09)
			print(f"[stasis_suit] collar edge {len(collar)} segments at z {collar[..., 2].mean():.3f} m, "
				  f"wrist edges {len(wrists)} segments at |x| {np.abs(wrists[..., 0]).mean():.3f} m")
			line[cov] |= (distance_to_segments(pts, collar) < COLLAR_WIDTH_M) | (distance_to_segments(pts, wrists) < WRIST_WIDTH_M)
			strap = band_path(obj, co, rig)
			d = distance_to_segments(pts, strap)
			band[cov] |= d < BAND_WIDTH_M / 2
			stitch[cov] |= d < BAND_STITCH_WIDTH_M / 2
			print(f"[stasis_suit] wingsuit band: {len(strap)} segments, "
				  f"{np.linalg.norm(strap[:, 1] - strap[:, 0], axis=1).sum():.2f} m elbow to elbow")
			area_3d = np.linalg.norm(np.cross(pos[:, 1] - pos[:, 0], pos[:, 2] - pos[:, 0]), axis=1).sum() / 2
			du, dv = uvs[:, 1] - uvs[:, 0], uvs[:, 2] - uvs[:, 0]
			area_uv = np.abs(du[:, 0] * dv[:, 1] - du[:, 1] * dv[:, 0]).sum() / 2 * TEX * TEX
			print(f"[stasis_suit] chest texel density {np.sqrt(area_uv / area_3d) / 100:.2f} texels / cm")

	line, panel, band = (grow_into_gutter(m, covered) for m in (line, panel, band))

	# Fabric on the fabric's own texel grid; panels, lines and the strap are cut on the fine grid and keep the grain.
	block = np.ones((LINE_SCALE, LINE_SCALE, 1))
	grain = np.kron(weave(rng), block) - np.array(GREY)

	def painted(panel_mask, line_mask=None, band_mask=None, stitch_mask=None):
		colour = np.empty((OUT, OUT, 3))
		colour[:] = GREY
		colour[panel_mask] = PANEL
		tex = colour + grain
		for mask, tint in ((line_mask, LINE), (band_mask, BAND), (stitch_mask, BAND_STITCH)):
			if mask is not None:
				tex[mask] = (np.array(tint) + grain * 0.6)[mask]
		return np.clip(tex, 0, 255)

	write_png(os.path.join(MODEL_DIR, NAME + ".png"), painted(panel, line))
	write_png(os.path.join(MODEL_DIR, NAME + "_band.png"), painted(panel, line, band, stitch & band))

	# The briefs: their own UV layout, the flank strip runs on across them.
	briefs = next(o for name, o in lod0.items() if "underwear" in name.lower())
	uvs, pos, co = tri_data(briefs)
	cov, place = rasterise(uvs, pos)
	briefs_panel = np.zeros((OUT, OUT), bool)
	briefs_panel[cov] = panel_points(place[cov], rig, arms=False)
	write_png(os.path.join(MODEL_DIR, NAME + "_fabric.png"), painted(grow_into_gutter(briefs_panel, cov)))
	print(f"[stasis_suit] {int(covered.sum())} texels on the body: {int(panel.sum())} panel, {int(line.sum())} line, {int(band.sum())} band")

	write_vmat(NAME)
	write_vmat(NAME + "_band")
	write_vmat(NAME + "_fabric")
	write_vmdl(lod_objects)

	# The .blend beside the model: LOD0 suit meshes with the texture on them (the meshes are the engine's; this is for
	# looking and repainting - the vmdl reads the engine's FBX files, not this file).
	for o in list(bpy.data.objects):
		if o.type == "MESH" and o not in boots and (o.name not in lod0 or "hands" in o.name.lower() or "feet" in o.name.lower()):
			bpy.data.objects.remove(o, do_unlink=True)
	for key, png in (("male_body", NAME + ".png"), ("underwear", NAME + "_fabric.png")):
		mat = bpy.data.materials.get(key)
		if mat is None:
			continue
		mat.use_nodes = True
		nodes = mat.node_tree.nodes
		nodes.clear()
		out = nodes.new("ShaderNodeOutputMaterial")
		bsdf = nodes.new("ShaderNodeBsdfPrincipled")
		tex = nodes.new("ShaderNodeTexImage")
		tex.image = bpy.data.images.load(os.path.join(MODEL_DIR, png))
		tex.interpolation = "Closest"
		bsdf.inputs["Roughness"].default_value = 0.9
		mat.node_tree.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
		mat.node_tree.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
	readme = bpy.data.texts.new("README")
	readme.write("Stasis suit - written by Blender/scripts/create_stasis_suit.py.\n"
				 "The meshes are the engine human body's (chest, legs, briefs, feet); stasis_suit.vmdl reads them from the\n"
				 "engine's FBX files, so mesh edits here do not reach the game. Repaint stasis_suit.png (1024 px, the\n"
				 "body's UV layout) or change the generator.\n")
	blend = os.path.join(MODEL_DIR, NAME + ".blend")
	bpy.ops.wm.save_as_mainfile(filepath=blend, relative_remap=True)
	backup = blend + "1"
	if os.path.exists(backup):
		os.remove(backup)
	print("[stasis_suit] done")


main()
