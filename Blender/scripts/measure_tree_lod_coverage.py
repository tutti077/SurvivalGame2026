"""Measure how much of a tree's silhouette each LOD keeps, against LOD0 (Mark 2026-11-24: "the LOD version of the trees is
also not a great silohouette of it ... The thing that really changes is just the overall shape of the tree").

Imports <model>.fbx (the merged <name>_lod0..3 render meshes the generators export), renders every LOD alpha-tested with
the leaf mask, flat white on black, through an orthographic camera from 4 sides (45 degree steps from the side, slightly
from above) and from straight above, and prints per LOD:
    cover   silhouette pixels / LOD0's   (1.00 = the crown is as full as the real tree)
    iou     overlap of the silhouette with LOD0's (1.00 = the same outline)
Run:
    "C:/Program Files/Blender Foundation/Blender 5.1/blender.exe" -b --python Blender/scripts/measure_tree_lod_coverage.py -- <fbx> <leaf mask png> [px]
"""
import os
import sys

import bpy
import numpy as np
from mathutils import Vector

argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
FBX, MASK = argv[0], argv[1]
PX = int(argv[2]) if len(argv) > 2 else 384
OUT = os.path.join(os.environ.get("TEMP", "."), "lod_cover")
os.makedirs(OUT, exist_ok=True)

for o in list(bpy.data.objects):
	bpy.data.objects.remove(o, do_unlink=True)
bpy.ops.import_scene.fbx(filepath=FBX)
lods = sorted([o for o in bpy.data.objects if o.type == "MESH" and "_lod" in o.name and "stump" not in o.name and "log" not in o.name],
			  key=lambda o: o.name)
if not lods:
	print("MEASURE no _lodN meshes in", FBX, [o.name for o in bpy.data.objects])
	sys.exit(0)

# One material for everything: white where the leaf mask (or any non-leaf face) is opaque, nothing elsewhere
mask_img = bpy.data.images.load(MASK)
mat = bpy.data.materials.new("cover")
mat.use_nodes = True
nt = mat.node_tree
for n in list(nt.nodes):
	nt.nodes.remove(n)
out = nt.nodes.new("ShaderNodeOutputMaterial")
tex = nt.nodes.new("ShaderNodeTexImage")
tex.image = mask_img
tex.interpolation = "Closest"
gt = nt.nodes.new("ShaderNodeMath")
gt.operation = "GREATER_THAN"
gt.inputs[1].default_value = 0.5
emit = nt.nodes.new("ShaderNodeEmission")
emit.inputs["Color"].default_value = (1, 1, 1, 1)
trans = nt.nodes.new("ShaderNodeBsdfTransparent")
mix = nt.nodes.new("ShaderNodeMixShader")
nt.links.new(tex.outputs["Color"], gt.inputs[0])
nt.links.new(gt.outputs[0], mix.inputs[0])
nt.links.new(trans.outputs[0], mix.inputs[1])
nt.links.new(emit.outputs[0], mix.inputs[2])
nt.links.new(mix.outputs[0], out.inputs[0])
solid = bpy.data.materials.new("solid")
solid.use_nodes = True
sn = solid.node_tree
for n in list(sn.nodes):
	sn.nodes.remove(n)
so = sn.nodes.new("ShaderNodeOutputMaterial")
se = sn.nodes.new("ShaderNodeEmission")
se.inputs["Color"].default_value = (1, 1, 1, 1)
sn.links.new(se.outputs[0], so.inputs[0])
for o in lods:
	for i, slot in enumerate(o.material_slots):
		name = (slot.material.name if slot.material else "").lower()
		o.material_slots[i].material = mat if ("leav" in name or "needle" in name) else solid

scene = bpy.context.scene
scene.render.engine = "CYCLES"
scene.cycles.samples = 1
scene.cycles.use_denoising = False
scene.render.resolution_x = scene.render.resolution_y = PX
scene.render.film_transparent = False
scene.world = bpy.data.worlds.new("w")
scene.world.color = (0, 0, 0)
scene.render.image_settings.file_format = "PNG"
scene.render.image_settings.color_mode = "BW"

lo = Vector((min(c[i] for o in lods for c in [o.matrix_world @ Vector(v) for v in o.bound_box]) for i in range(3)))
hi = Vector((max(c[i] for o in lods for c in [o.matrix_world @ Vector(v) for v in o.bound_box]) for i in range(3)))
centre = (lo + hi) / 2
size = max(hi - lo) * 1.05
cam_data = bpy.data.cameras.new("c")
cam_data.type = "ORTHO"
cam_data.ortho_scale = size
cam = bpy.data.objects.new("c", cam_data)
scene.collection.objects.link(cam)
scene.camera = cam

views = [(a, 10.0) for a in (0, 45, 90, 135)] + [(0, 89.0)]
masks = {}
for o in lods:
	for other in lods:
		other.hide_render = other is not o
	for vi, (yaw, pitch) in enumerate(views):
		y, p = np.radians(yaw), np.radians(pitch)
		d = Vector((np.cos(p) * np.cos(y), np.cos(p) * np.sin(y), np.sin(p)))
		cam.location = centre + d * size * 2
		cam.rotation_euler = (-d).to_track_quat("-Z", "Y").to_euler()
		path = os.path.join(OUT, f"{o.name}_{vi}.png")
		scene.render.filepath = path
		bpy.ops.render.render(write_still=True)
		img = bpy.data.images.load(path)
		a = np.array(img.pixels[:]).reshape(PX, PX, 4)[..., 0] > 0.5
		bpy.data.images.remove(img)
		masks[(o.name, vi)] = a

base = lods[0].name
for o in lods:
	covers, ious = [], []
	for vi in range(len(views)):
		m0, m = masks[(base, vi)], masks[(o.name, vi)]
		covers.append(m.sum() / max(1, m0.sum()))
		ious.append((m & m0).sum() / max(1, (m | m0).sum()))
	print(f"MEASURE {o.name}: cover side {np.mean(covers[:4]):.2f} top {covers[4]:.2f} | iou side {np.mean(ious[:4]):.2f} top {ious[4]:.2f}")
