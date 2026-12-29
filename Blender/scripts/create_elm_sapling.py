"""Small elms - environment_elmsapling1..5_v<VERSION>: young elms about 4 m tall (Mark 2026-12-25 picked 4 m).

Run headless:
    blender -b --python "Blender/scripts/create_elm_sapling.py" -- render
(no GPU, e.g. the cloud's bpy: set TREE_CYCLES=1 for the render pass)

v16 (Mark 2026-12-21: the small trees should look like the big ones): built by the big elms' own pipeline in
create_elm_tree.py - its space-colonised skeleton, its trunk + leaders wood, its leaf cards and the v79 card kit and
sculpting - with a young tree's proportions (young_params): the crown starts just over a player's head and is about as
wide as half the height, 3-5 leaders climb steeply, the trunk is slim. Card lengths are the big elm's scaled to the tree
(x1.4 so the leaves stay readable), so most cards draw the kit's round clump or tuft; the kit's leaves are therefore a
little smaller than the big elm's. No hanging twig sprays. Own young smooth bark (make_sapling_bark), the big elms'
leaf atlas. Real scale in meters (vmdl import_scale 0.4 = 40 u/m).
chopping   plain ChopableTree (no stump / log): 12 HP, 1-2 wood, 2-4 fiber, 50 % for 1 resin
"""
import math
import os
import random
import sys

import bpy
import numpy as np
from mathutils import Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import blend_beside  # every FBX gets an editable .blend of the same name beside it
import create_elm_tree as elm   # guarded main(): importing builds nothing
import elm_felling as fell

VERSION = 16
TAG = f"_v{VERSION}"
BARK = f"elm_sapling_bark{TAG}"
LEAVES = f"elm_sapling_leaves{TAG}"
MODEL_DIR = elm.MODEL_DIR
ASSET_DIR = elm.ASSET_DIR
PREFAB_DIR = elm.PREFAB_DIR
PREVIEW_DIR = os.path.join(elm.ROOT, "Blender", "blenderprojects", "elm_sapling_preview")
BLEND_OUT = os.path.join(elm.ROOT, "Blender", "blenderprojects", f"environment_elmsapling{TAG}.blend")
ARGS = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []

BARK_TILE = 1.0      # m per tile = ~0.8 cm per texel on a thin stem (young_bark_uvs)
SAPLING_TEX = 128    # bark + leaf card; no environment texture under 128 px (Mark 2026-11-23; they were 64)
WOOD_TRIS = 2200     # the small trees' wood budget (the big elms carry 4000)
CARD_SCALE = 1.4     # cards x1.4 the big elm's scaled by height, so leaves stay readable on a small crown
HP, WOOD, FIBER = 12, (1, 2), (2, 4)   # wood + plant fiber (Mark 2026-11-19; fiber doubled 2026-12-02)
RESIN, RESIN_CHANCE = (1, 1), 50       # a small tree: 50 % for 1 resin (Mark 2026-12-15)
# LOD chain, same format as create_elm_tree.TREE_LODS: (switch_threshold, wood tris, cards kept, card scale)
SAPLING_LODS = [
	(0.0, None, 1.0, 1.0),
	(100.0, 500, 1.0, 1.0),    # Mark's LOD distances: 100 / 200 m (a third level would be 300)
	(200.0, 150, 0.6, 1.2),    # gentle step: keep 60 % of the cards (nested), grow them a little
]
SAPLING_PHYSICS_LOD = 1
# pixel_lit wind for a ~4 m tree (the big elms' 25 m numbers would leave it standing still: the bend is measured as a
# fraction of WindTreeHeightMeters): the top sways ~25 cm, the crown edge bobs ~10 cm, the leaves flutter a little less
SAPLING_WIND = {"WindTreeHeightMeters": 4.5, "WindCrownRadiusMeters": 1.6, "WindTrunkSwayMeters": 0.25,
				"WindLimbBobMeters": 0.1, "WindLeafFlutterMeters": 0.05, "WindLeafGustMeters": 0.18}


def sapling_wind(vmat):
	"""The vmat with its wind numbers set to SAPLING_WIND."""
	import re
	for k, v in SAPLING_WIND.items():
		vmat = re.sub(r'(\t%s ")[0-9.]+(")' % k, r'\g<1>%.3f\g<2>' % v, vmat)
	return vmat

# name, seed, total height incl. leaves (m), leaders, crown squareness (the big elm's E)
VARIANTS = [
	(f"environment_elmsapling1{TAG}", 201, 3.6, 3, 2.6),
	(f"environment_elmsapling2{TAG}", 208, 3.9, 4, 2.4),
	(f"environment_elmsapling3{TAG}", 215, 4.0, 4, 3.0),
	(f"environment_elmsapling4{TAG}", 222, 4.2, 5, 2.7),
	(f"environment_elmsapling5{TAG}", 229, 4.4, 3, 2.8),
]

SAPLING_BARK = [(96, 96, 92), (118, 118, 112), (134, 134, 127), (148, 147, 140), (160, 159, 151)]
DASH = [(36, 34, 32), (58, 55, 51)]


def make_sapling_bark():
	"""Smooth young-elm bark: pale grey in faint vertical tonal streaks, with scattered tiny dark
	vertical dashes (lenticels, 1 px wide, 2-4 px tall), each with a lighter pixel above it."""
	rng = np.random.default_rng(17)
	T = SAPLING_TEX
	x = np.arange(T)
	streak = np.zeros((T, T))
	for k in range(3):                                       # tile-safe vertical streaks
		streak += np.sin(2 * math.pi * ((k + 2) * x / T + rng.random()))[None, :] / (k + 1)
	idx = np.clip(np.round(2 + streak * 0.9 + rng.normal(0, 0.35, (T, T))), 0, 4).astype(int)
	rgb = np.array(SAPLING_BARK, float)[idx]
	for _ in range(46 * (T // 64) ** 2):
		cx, cy, h = rng.integers(0, T), rng.integers(0, T), rng.integers(2, 5)
		for dy in range(h):
			rgb[(cy + dy) % T, cx] = DASH[0] if 0 < dy < h - 1 or h == 2 else DASH[1]
		rgb[(cy - 1) % T, cx] = SAPLING_BARK[4]
	return np.dstack([rgb, np.full((T, T), 255)]).astype(np.uint8)


# ---------------------------------------------------------------------------- young elm

def young_params(T, E):
	"""The big elm's recipe (create_elm_tree.elm) at the scale of a T m tree, with a young tree's proportions: the crown
	from ~0.22 T to the top, about 0.64 T wide, leaders climbing steeply, a trunk 60 % as thick for its height."""
	s = T / 22.0                               # elm(1) is ~22 m tall
	P = elm.elm(s, E=E)
	P.update(R=0.32 * T, H=0.40 * T, zc=0.62 * T, split_h=0.22 * T, lead_tilt=(14, 28), lead_len=0.42 * T,
			 flare_h=0.08 * T, flare=0.35, wood_tris=WOOD_TRIS)
	for k in ("base_r", "trunk_r", "top_r"):
		P[k] *= 0.6
	P["attractors"] = int(15 * P["R"] ** 2)
	P["influence"] = 0.42 * P["R"]
	P["step"] = 0.7 * max(s * 2.0, 0.25)       # space colonisation steps scaled to the small crown
	P["kill"] = 1.5 * max(s * 2.0, 0.25)
	return P, s


class young_sizes:
	"""Sets create_elm_tree's card, spray and kit sizes for a tree at scale s while one small tree is built, and puts
	the big elm's back afterwards (the big elm generator reads them as module globals)."""
	NAMES = ("CARD_LEN", "CARD_EXTRA", "SPRAY_LEN", "SPRAY_REACH", "SPRAY_PER_LEADER", "TIP_BURY", "WOOD_VOXEL",
			 "TUFT_LEN", "ROUND_LEN", "SPRAY_MIN", "ROUND_AT", "TUFT_AT")

	def __init__(self, s):
		self.s = s

	def __enter__(self):
		self.saved = {k: getattr(elm, k) for k in self.NAMES}
		s, k, f = self.s, CARD_SCALE, min(1.0, self.s * 2.2)   # f: the kit's sizes for a tree this small
		sv = self.saved
		elm.CARD_LEN = (max(0.8, sv["CARD_LEN"][0] * s * k), max(1.1, sv["CARD_LEN"][1] * s * k))
		elm.CARD_EXTRA = sv["CARD_EXTRA"] * s
		elm.SPRAY_LEN = (max(0.5, sv["SPRAY_LEN"][0] * s * k), max(0.7, sv["SPRAY_LEN"][1] * s * k))
		elm.SPRAY_REACH = sv["SPRAY_REACH"] * s
		elm.SPRAY_PER_LEADER = 0                  # no hanging twig sprays on a small tree
		elm.TIP_BURY = sv["TIP_BURY"] * s
		elm.WOOD_VOXEL = min(sv["WOOD_VOXEL"], 0.03 * max(s, 0.35))
		elm.TUFT_LEN = (sv["TUFT_LEN"][0] * f, sv["TUFT_LEN"][1] * f)
		elm.ROUND_LEN = (sv["ROUND_LEN"][0] * f, sv["ROUND_LEN"][1] * f)
		elm.SPRAY_MIN = sv["SPRAY_MIN"] * f
		elm.ROUND_AT = sv["ROUND_AT"] * f
		elm.TUFT_AT = sv["TUFT_AT"] * f
		return self

	def __exit__(self, *exc):
		for k, v in self.saved.items():
			setattr(elm, k, v)
		return False


def young_bark_uvs(me, nodes, P):
	"""The big elm's bark UVs (laid along the skeleton), at the small trees' own BARK_TILE."""
	saved = elm.BARK_TILE
	elm.BARK_TILE = BARK_TILE
	try:
		elm.bark_uvs(me, nodes, P)
	finally:
		elm.BARK_TILE = saved


def build_young_elm(name, seed, T, leaders, E):
	"""One small elm, scaled to exactly T m (leaves included). Returns (wood, leaves, nodes, P, cards)."""
	P, s = young_params(T, E)
	rng = random.Random(seed)
	with young_sizes(s):
		nodes, florets = elm.build_skeleton(rng, P, leaders)
		nodes, branches = elm.split_limbs(nodes, P, florets, rng)
		leaves, cards, _ = elm.build_leaves(name + "_leaves", branches, florets, rng, P)
		wood = elm.build_wood(name + "_wood", nodes, rng, P)
	top = max(v.co.z for o in (wood, leaves) for v in o.data.vertices)
	k = T / top
	for o in (wood, leaves):
		for v in o.data.vertices:
			v.co *= k
	for nd in nodes:                           # the bark UVs are laid along the (now scaled) skeleton
		nd.pos = nd.pos * k
		nd.r *= k
	young_bark_uvs(wood.data, nodes, P)
	return wood, leaves, nodes, P, cards


# ---------------------------------------------------------------------------- main

def remove_old_versions():
	import glob
	old = []
	for d in (MODEL_DIR, PREFAB_DIR):
		old += [f for f in glob.glob(os.path.join(d, "environment_elmsapling*")) + glob.glob(os.path.join(d, "elm_sapling_*"))
				if TAG not in os.path.basename(f)]
	old += [f for f in glob.glob(os.path.join(os.path.dirname(BLEND_OUT), "environment_elmsapling*.blend*"))
			if TAG not in os.path.basename(f)]
	old += [f for f in glob.glob(os.path.join(PREVIEW_DIR, "*.png")) if TAG not in os.path.basename(f)]
	for f in old:
		os.remove(f)
	print(f"removed {len(old)} files from older sapling versions")


def render(made):
	os.makedirs(PREVIEW_DIR, exist_ok=True)
	scene = bpy.context.scene
	elm.use_render_engine(scene)
	scene.render.resolution_x, scene.render.resolution_y = 700, 900
	world = bpy.data.worlds.new("sky")
	world.use_nodes = True
	world.node_tree.nodes["Background"].inputs[0].default_value = (0.45, 0.62, 0.9, 1)
	world.node_tree.nodes["Background"].inputs[1].default_value = 0.8
	scene.world = world
	sun = bpy.data.objects.new("sun", bpy.data.lights.new("sun", 'SUN'))
	sun.data.energy = 4.0
	sun.rotation_euler = (math.radians(50), 0, math.radians(35))
	scene.collection.objects.link(sun)
	gm = bpy.data.meshes.new("ground")
	gm.from_pydata([(-40, -40, 0), (40, -40, 0), (40, 40, 0), (-40, 40, 0)], [], [(0, 1, 2, 3)])
	ground = bpy.data.objects.new("ground", gm)
	gmat = bpy.data.materials.new("grass")
	gmat.use_nodes = True
	gmat.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.25, 0.4, 0.12, 1)
	gm.materials.append(gmat)
	scene.collection.objects.link(ground)
	bpy.ops.mesh.primitive_cylinder_add(radius=0.2, depth=1.8, location=(0.9, 0.3, 0.9))   # 1.8 m person
	cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
	cam.data.lens = 35
	scene.collection.objects.link(cam)
	scene.camera = cam

	def look(frm, to):
		cam.location = Vector(frm)
		cam.rotation_euler = (Vector(to) - Vector(frm)).to_track_quat("-Z", "Y").to_euler()

	for name, objs in made.items():
		for other, oo in made.items():
			for o in oo:
				o.hide_render = other != name
				o.location.x = 0
		look((0.6, -9.5, 2.0), (0.2, 0, 2.0))
		scene.render.filepath = os.path.join(PREVIEW_DIR, name + ".png")
		bpy.ops.render.render(write_still=True)
		look((0.3, -1.6, 1.2), (0, 0, 1.0))
		scene.render.filepath = os.path.join(PREVIEW_DIR, name + "_bark.png")
		bpy.ops.render.render(write_still=True)


def main():
	for o in list(bpy.data.objects):
		bpy.data.objects.remove(o, do_unlink=True)
	fell.snapshot_prefab_ids(PREFAB_DIR)   # placed instances keep working across versions (elm_felling)
	remove_old_versions()
	bark_png = os.path.join(MODEL_DIR, BARK + ".png")
	leaf_png = os.path.join(MODEL_DIR, LEAVES + ".png")
	elm.write_png(bark_png, make_sapling_bark())
	leaf = elm.make_leaf_atlas(elm.make_leaf_texture())     # the big elms' card kit
	elm.write_png(leaf_png, leaf, elm.LEAF_BLOCK)
	mask = np.repeat(leaf[..., 3:4], 4, axis=2)
	mask[..., 3] = 255
	elm.write_png(os.path.join(MODEL_DIR, LEAVES + "_mask.png"), mask, elm.LEAF_BLOCK)
	with open(os.path.join(MODEL_DIR, BARK + ".vmat"), "w", newline="\n") as f:
		f.write(elm.VMAT_BARK.replace("elm_bark", BARK))
	with open(os.path.join(MODEL_DIR, BARK + "_wind.vmat"), "w", newline="\n") as f:   # elm.vmdl_text maps the bark to its _wind material
		f.write(sapling_wind(elm.VMAT_BARK.replace("elm_bark", BARK)      # the plain bark (no normal / roughness maps), wind on
							 .replace('	shader "shaders/pixel_lit.shader"\n', '	shader "shaders/pixel_lit.shader"\n	F_WIND 1\n')
							 .replace("}\n", "\n" + elm.VMAT_WIND_PARAMS + "}\n")))
	with open(os.path.join(MODEL_DIR, LEAVES + ".vmat"), "w", newline="\n") as f:
		f.write(sapling_wind(elm.VMAT_LEAVES.replace("elm_leaves", LEAVES)))
	bark = elm.blender_material(BARK, bark_png, False)
	leaves_mat = elm.blender_material(LEAVES, leaf_png, True)

	made = {}
	for name, seed, height, leaders, E in VARIANTS:
		wood, leaves, nodes, P, cards = build_young_elm(name, seed, height, leaders, E)
		wood.data.materials.append(bark)
		leaves.data.materials.append(leaves_mat)
		made[name] = (wood, leaves)
		zs = [v.co.z for v in leaves.data.vertices] + [v.co.z for v in wood.data.vertices]
		base = [v.co for v in wood.data.vertices if 0.25 < v.co.z < 0.35]
		dia = (max(c.x for c in base) - min(c.x for c in base) + max(c.y for c in base) - min(c.y for c in base)) / 2
		crown = [v.co for v in leaves.data.vertices]
		width = max(max(c.x for c in crown) - min(c.x for c in crown), max(c.y for c in crown) - min(c.y for c in crown))
		print(f"SAPLING {name}: height {max(zs):.2f} m, crown {width:.1f} m wide from {min(c.z for c in crown):.1f} m up, "
			  f"trunk {dia * 100:.0f} cm across at 30 cm, wood islands {elm.island_count(wood.data)}, "
			  f"wood tris {sum(len(p.vertices) - 2 for p in wood.data.polygons)}, cards {cards} ({cards * elm.CARD_QUADS * 2} tris)")
		lod_objs = elm.build_lods(name, wood, leaves, SAPLING_LODS, lambda me, nodes=nodes, P=P: young_bark_uvs(me, nodes, P),
								  quads_per_card=elm.CARD_QUADS)
		merged = elm.merge_lod_meshes(name, wood, leaves, lod_objs)
		phys = wood if SAPLING_PHYSICS_LOD == 0 else lod_objs[(SAPLING_PHYSICS_LOD - 1) * 2]
		for o in bpy.data.objects:
			o.select_set(False)
		for o in merged + [phys]:
			o.select_set(True)
		bpy.context.view_layer.objects.active = merged[0]
		blend_beside.export_fbx(filepath=os.path.join(MODEL_DIR, name + ".fbx"), use_selection=True,
								 global_scale=1.0, apply_unit_scale=True, object_types={'MESH'},
								 mesh_smooth_type='OFF', path_mode='STRIP', embed_textures=False)
		with open(os.path.join(MODEL_DIR, name + ".vmdl"), "w", newline="\n") as f:
			f.write(elm.vmdl_text(name, SAPLING_LODS, SAPLING_PHYSICS_LOD).replace("elm_bark", BARK).replace("elm_leaves", LEAVES))
		for o in lod_objs + merged:
			o.hide_render = True
			o.hide_set(True)
		fell.write_prefab(os.path.join(PREFAB_DIR, name + ".prefab"), name, f"{ASSET_DIR}/{name}.vmdl",
						  {"MaxHealth": HP, "CurrentHealth": HP, "WoodDropMin": WOOD[0], "WoodDropMax": WOOD[1],
						   "FiberDropMin": FIBER[0], "FiberDropMax": FIBER[1],
						   "ResinDropMin": RESIN[0], "ResinDropMax": RESIN[1], "ResinChancePercent": RESIN_CHANCE},
						  False)
	for i, (w, l) in enumerate(made.values()):
		w.location.x = l.location.x = (i - 2) * 2.5
	bpy.ops.wm.save_as_mainfile(filepath=BLEND_OUT)
	if "render" in ARGS:
		render(made)


if __name__ == "__main__":
	main()
