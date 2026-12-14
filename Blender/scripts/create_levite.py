"""Levite: the rotationally reactive mineral the hover drives run on (Mark 2026-12-13: "a new material called levite.
Itll be naturally occurring throughout the world and players should be able to locate veins of it by the patch on the
ground and the handful of small levite rocks and pebbles on the surface. This new mineral should resemble bismuth with
its square formation and interlocking geometry").

    "C:/Program Files/Blender Foundation/Blender 5.1/blender.exe" -b --python Blender/scripts/create_levite.py

What it writes (Blender metres -> FBX -> vmdl import_scale 0.4 = the project's 40 u/m; a .blend beside every FBX):

| what          | files                                                        | size        | in game                                         |
|---------------|--------------------------------------------------------------|-------------|-------------------------------------------------|
| texture       | materials/environment/shared/levite.png + .vmat              | 256 px      | nested square terraces in bismuth's oxide colours |
| ground        | materials/environment/shared/levite_ground.png + .vmat       | 512 px      | the vein patch: stained soil with crystal flecks  |
| ore           | models/resources/levite/levite_ore{1-3}_v1                   | 0.28-0.40 m | the item on the ground, the hand pick-up pebbles, mining debris |
| rock          | models/environment/shared/rocks/levite_rock{1-3}_v1 (lod0-3) | 0.7-1.1 m   | small levite rocks, pickaxe (MineableRock)       |
| vein          | .../levite_vein_v1_s{0-2} (lod0-3) + levite_vein_v1_mound    | 3.6 m patch | the vein: mound + three crystal clumps, pickaxe  |
| prefabs       | prefabs/environment/shared/rocks/levite_{pebble1-3,rock1-3,vein}_v1 |      | scattered by TerrainWorldManager.Levite.cs       |
| renders       | Blender/renders/levite/*.png                                 |             | one per model                                    |

Look: bismuth grows as hopper crystals - square frames stepping inward like a staircase round a pit, each crystal
at its own angle and grown into its neighbours. A crystal here is a block with stepped hollow square frames on it
(and smaller crystals budding off its sides at right angles); a rock is several of them interlocked and sunk into the
ground. Every face is projected flat at 2 m per texture tile (128 texels / m), so the texture's own nested squares
land on the faces as more terraces. LODs drop the frames first, then the buds: the outline stays.
"""
import bpy
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import blend_beside  # every FBX gets an editable .blend of the same name beside it
import bmesh
import json
import math
import random
import struct
import uuid
import zlib
from mathutils import Vector, Matrix

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
ASSETS = os.path.join(ROOT, "Assets")
MAT_DIR = "materials/environment/shared"
ORE_DIR = "models/resources/levite"
ROCK_DIR = "models/environment/shared/rocks"
PREFAB_DIR = "prefabs/environment/shared/rocks"
RENDER_DIR = os.path.join(ROOT, "Blender", "renders", "levite")
VERSION = "v1"
UV_METERS = 2.0  # one 256 px tile per 2 m = 128 texels / m
LOD_THRESHOLDS = (0.0, 400.0, 800.0, 1200.0)  # 100 / 200 / 300 m
RESOURCE_ID = "resource_levite"


# ------------------------------------------------------------------------------------------------------------ textures

def write_png(path, width, height, pixels):
	"""pixels: rows top to bottom of (r, g, b, a) bytes."""
	raw = bytearray()
	for y in range(height):
		raw.append(0)
		for x in range(width):
			raw.extend(pixels[y * width + x])

	def chunk(tag, data):
		return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", zlib.crc32(tag + data) & 0xffffffff)

	os.makedirs(os.path.dirname(path), exist_ok=True)
	with open(path, "wb") as f:
		f.write(b"\x89PNG\r\n\x1a\n")
		f.write(chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, 8, 6, 0, 0, 0)))
		f.write(chunk(b"IDAT", zlib.compress(bytes(raw), 9)))
		f.write(chunk(b"IEND", b""))


# Bismuth's oxide film, thin to thick: gold, rose, violet, blue, teal, green-gold. Kept metallic (pulled toward a
# steel grey) so the rock reads as a mineral, not as candy.
OXIDE = [(0.86, 0.68, 0.26), (0.82, 0.40, 0.56), (0.55, 0.38, 0.78), (0.28, 0.50, 0.84), (0.25, 0.70, 0.68), (0.62, 0.74, 0.36)]
STEEL = (0.50, 0.50, 0.56)


def hash01(*n):
	h = 2166136261
	for v in n:
		h = ((h ^ (int(v) & 0xffffffff)) * 16777619) & 0xffffffff
	h ^= h >> 13
	h = (h * 0x5bd1e995) & 0xffffffff
	h ^= h >> 15
	return h / 4294967295.0


def to_byte(c):
	return max(0, min(255, int(round(c * 255))))


def oxide_at(t):
	"""The oxide film's colour at thickness t (cycles through OXIDE, blended)."""
	t = t % len(OXIDE)
	i = int(t)
	f = t - i
	a, b = OXIDE[i], OXIDE[(i + 1) % len(OXIDE)]
	return [a[k] * (1 - f) + b[k] * f for k in range(3)]


def make_levite_texture(path, size=256, cell=64, band=8):
	"""Nested squares: each 64 px cell is a hopper face seen from above, its 8 px bands the terraces. The oxide colour
	drifts a little from one terrace to the next (the film thickens toward the rim), a soft dark line marks each
	step, and every pixel carries grain. Kept metallic: over a third of every colour is steel."""
	px = []
	for y in range(size):
		for x in range(size):
			cx, cy = x // cell, y // cell
			# the pit of each face sits off-centre, like a crystal that grew faster on one side
			ox = cell * (0.5 + (hash01(cx, cy, 11) - 0.5) * 0.3)
			oy = cell * (0.5 + (hash01(cx, cy, 12) - 0.5) * 0.3)
			dx, dy = (x % cell) - ox, (y % cell) - oy
			d = max(abs(dx), abs(dy))
			step = int(d // band)
			base = oxide_at(hash01(cx, cy, 13) * len(OXIDE) + step * 0.55)
			metal = 0.36
			col = [base[i] * (1 - metal) + STEEL[i] * metal for i in range(3)]
			shade = 0.80 + 0.20 * min(1.0, d / (cell * 0.5))
			if d % band < 1.0:
				shade *= 0.80
			# which side of the pit the pixel is on: light from the upper left
			if abs(dx) > abs(dy):
				shade *= 1.04 if dx < 0 else 0.95
			else:
				shade *= 1.05 if dy < 0 else 0.94
			# grain in 2 px blocks + single pixels
			grain = 0.93 + 0.08 * hash01(x // 2, y // 2, 15) + 0.06 * hash01(x, y, 16)
			px.append(tuple(to_byte(c * shade * grain) for c in col) + (255,))
	write_png(path, size, size, px)


def make_ground_texture(path, size=512):
	"""The vein patch from above (one texture = the whole 3.6 m patch): mineral-stained soil in the middle with crusted
	plates and square crystal flecks, running out to plain dirt at the rim so the patch has no painted edge."""
	dirt = (0.36, 0.27, 0.19)
	stain = (0.30, 0.27, 0.36)
	px = []
	half = size * 0.5
	for y in range(size):
		for x in range(size):
			r = math.hypot(x - half, y - half) / half
			# wobble the stain's reach so it is not a circle
			ang = math.atan2(y - half, x - half)
			reach = 0.62 + 0.10 * math.sin(ang * 3 + 1.3) + 0.06 * math.sin(ang * 7 + 0.4)
			t = max(0.0, min(1.0, (reach - r) / 0.30))
			# 8 px crust plates, each its own tone
			plate = hash01(x // 8, y // 8, 21)
			crack = 0.78 if (x % 8 == 0 or y % 8 == 0) and hash01(x // 8, y // 8, 22) < 0.7 else 1.0
			col = [dirt[i] * (1 - t) + stain[i] * t for i in range(3)]
			tone = (0.86 + 0.24 * plate) * (crack if t > 0.2 else 1.0)
			# square crystal flecks: 4 px squares, denser toward the middle
			fx, fy = x // 4, y // 4
			if hash01(fx, fy, 23) < 0.02 + 0.16 * t * t:
				ox = OXIDE[int(hash01(fx, fy, 24) * len(OXIDE)) % len(OXIDE)]
				edge = 0.7 if (x % 4 == 0 or y % 4 == 0) else 1.0
				col = [ox[i] * 0.62 + STEEL[i] * 0.38 for i in range(3)]
				tone = edge
			grain = 0.90 + 0.20 * hash01(x, y, 25)
			px.append(tuple(to_byte(c * tone * grain) for c in col) + (255,))
	write_png(path, size, size, px)


def write_vmat(name, roughness, note):
	text = f"""// {note} - Blender/scripts/create_levite.py
Layer0
{{
	shader "shaders/pixel_lit.shader"

	PixelRoughness "{roughness:.3f}"
	PixelFlatShading "1.000"
	PixelTexCoordScale "[1.000 1.000]"
	TextureColor "{MAT_DIR}/{name}.png"
}}
"""
	with open(os.path.join(ASSETS, MAT_DIR.replace("/", os.sep), name + ".vmat"), "w", encoding="utf-8", newline="\n") as f:
		f.write(text)


def blender_material(name, roughness):
	mat = bpy.data.materials.new(name)
	mat.use_nodes = True
	bsdf = mat.node_tree.nodes.get("Principled BSDF")
	tex = mat.node_tree.nodes.new("ShaderNodeTexImage")
	tex.image = bpy.data.images.load(os.path.join(ASSETS, MAT_DIR.replace("/", os.sep), name + ".png"))
	tex.interpolation = 'Closest'
	mat.node_tree.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
	bsdf.inputs["Roughness"].default_value = roughness
	return mat


# ------------------------------------------------------------------------------------------------------------ geometry

def add_box(bm, m, half, centre=(0, 0, 0)):
	"""A box of half extents `half` at `centre` in the frame `m` (Matrix 4x4)."""
	c = Vector(centre)
	vs = []
	for sx in (-1, 1):
		for sy in (-1, 1):
			for sz in (-1, 1):
				vs.append(bm.verts.new(m @ (c + Vector((sx * half[0], sy * half[1], sz * half[2])))))
	for q in ((0, 1, 3, 2), (4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3)):
		bm.faces.new([vs[i] for i in q])


def add_frame(bm, m, outer, wall, height, z):
	"""A hollow square frame (four bars) of outer half-size `outer`, standing on z in the frame `m`."""
	h = height * 0.5
	inner = outer - wall
	add_box(bm, m, (outer, wall * 0.5, h), (0, outer - wall * 0.5, z + h))
	add_box(bm, m, (outer, wall * 0.5, h), (0, -outer + wall * 0.5, z + h))
	add_box(bm, m, (wall * 0.5, inner, h), (outer - wall * 0.5, 0, z + h))
	add_box(bm, m, (wall * 0.5, inner, h), (-outer + wall * 0.5, 0, z + h))


def add_crystal(bm, m, size, rng, steps=3, buds=2, detail=3, kind=None):
	"""One crystal in the frame `m`, `size` across. Two growth habits, both bismuth's:
	hopper - a block whose top is a stepped pit: square frames, the rim the tallest, each one inside it a step lower;
	tower  - square slabs stacked off-centre, each smaller, a staircase winding up one corner.
	Smaller towers bud off the sides at right angles. detail 3 = everything, 2 = one step fewer, 1 = one step and
	plain buds, 0 = blocks only. The same random numbers are drawn at every detail level, so a lower LOD is the
	same crystal with less on it."""
	half = size * 0.5
	kind = kind or ('hopper' if rng.random() < 0.55 else 'tower')
	body = size * rng.uniform(0.45, 0.7)
	wall = size * rng.uniform(0.10, 0.13)
	rise = size * rng.uniform(0.09, 0.13)
	corner = Vector((rng.choice((-1, 1)), rng.choice((-1, 1)), 0))
	shown = max(1, steps - (3 - detail)) if detail > 0 else 0
	if kind == 'hopper':
		if shown == 0:
			add_box(bm, m, (half, half, (body + rise * steps * 0.6) * 0.5), (0, 0, (body + rise * steps * 0.6) * 0.5))
		else:
			add_box(bm, m, (half, half, body * 0.5), (0, 0, body * 0.5))
			for k in range(shown):
				add_frame(bm, m, half - k * wall, wall, rise * (shown - k), body)
	else:
		slab = rise * 1.5
		add_box(bm, m, (half, half, body * 0.5), (0, 0, body * 0.5))
		z = body
		h = half
		c = Vector((0, 0, 0))
		for k in range(steps):
			nh = h * 0.74
			c = c + corner * (h - nh) * 0.85
			h = nh
			if k < shown:
				add_box(bm, m, (h, h, slab * 0.5), (c.x, c.y, z + slab * 0.5))
			z += slab
	for b in range(buds):
		side = rng.randrange(4)
		s = size * rng.uniform(0.36, 0.5)
		up = body * rng.uniform(0.35, 0.8)
		along = rng.uniform(-0.25, 0.25) * size
		turn = rng.choice((0, 90))
		sub = random.Random(rng.randrange(1 << 30))
		if detail >= 1:
			quarter = Matrix.Rotation(math.radians(90) * side, 4, 'Z')
			# lies on its side: the bud's own up axis points out of the parent's face
			out = quarter @ Matrix.Translation((half * 0.75, along, up)) @ Matrix.Rotation(math.radians(90), 4, 'Y') \
				@ Matrix.Rotation(math.radians(turn), 4, 'Z')
			add_crystal(bm, m @ out, s, sub, steps=2, buds=0, detail=detail - 1, kind='tower')


def build_cluster(name, seed, crystals, detail=3):
	"""crystals: [(x, y, size, sink)] - each gets a hashed yaw and tilt; `sink` (share of its size) buries its foot."""
	bm = bmesh.new()
	for i, (x, y, size, sink) in enumerate(crystals):
		rng = random.Random(seed * 1000 + i)
		yaw = rng.uniform(0, 360)
		tilt = rng.uniform(4, 22)
		heading = rng.uniform(0, 360)
		m = Matrix.Translation((x, y, -size * sink)) @ Matrix.Rotation(math.radians(heading), 4, 'Z') \
			@ Matrix.Rotation(math.radians(tilt), 4, 'X') @ Matrix.Rotation(math.radians(yaw), 4, 'Z')
		add_crystal(bm, m, size, rng, steps=3, buds=(2 if size > 0.4 else 1 if size > 0.2 else 0), detail=detail)
	# nothing below the ground: cut at z = -0.06 so the buried feet cost nothing and nothing pokes under the mound
	geom = bm.verts[:] + bm.edges[:] + bm.faces[:]
	bmesh.ops.bisect_plane(bm, geom=geom, plane_co=(0, 0, -0.06), plane_no=(0, 0, 1), clear_inner=True)
	bmesh.ops.triangulate(bm, faces=bm.faces[:])
	me = bpy.data.meshes.new(name)
	bm.to_mesh(me)
	bm.free()
	obj = bpy.data.objects.new(name, me)
	bpy.context.scene.collection.objects.link(obj)
	return obj


def build_mound(name, radius=1.8, rise=0.12, skirt=0.22, seed=7):
	"""The vein's ground patch: a low dome with a wobbling rim whose skirt runs under the ground, UVs straight down
	(the whole texture across the patch)."""
	rng = random.Random(seed)
	bm = bmesh.new()
	rings = [(0.0, rise), (0.35, rise * 0.9), (0.7, rise * 0.45), (1.0, -0.02), (1.12, -skirt)]
	segs = 14
	wobble = [1.0 + rng.uniform(-0.14, 0.14) for _ in range(segs)]
	rows = []
	centre = bm.verts.new((0, 0, rise))
	for f, z in rings[1:]:
		row = []
		for s in range(segs):
			a = 2 * math.pi * s / segs
			r = radius * f * (1.0 + (wobble[s] - 1.0) * f)
			row.append(bm.verts.new((math.cos(a) * r, math.sin(a) * r, z + rng.uniform(-0.012, 0.012) * (1 if f < 1 else 0))))
		rows.append(row)
	for s in range(segs):
		bm.faces.new([centre, rows[0][s], rows[0][(s + 1) % segs]])
	for a, b in zip(rows, rows[1:]):
		for s in range(segs):
			bm.faces.new([a[s], b[s], b[(s + 1) % segs], a[(s + 1) % segs]])
	bmesh.ops.triangulate(bm, faces=bm.faces[:])
	me = bpy.data.meshes.new(name)
	bm.to_mesh(me)
	bm.free()
	me.uv_layers.new(name="UVMap")
	span = radius * 2 * 1.3
	for f in me.polygons:
		for li in f.loop_indices:
			p = me.vertices[me.loops[li].vertex_index].co
			me.uv_layers.active.data[li].uv = (0.5 + p.x / span, 0.5 + p.y / span)
	obj = bpy.data.objects.new(name, me)
	bpy.context.scene.collection.objects.link(obj)
	return obj


def planar_uvs(obj):
	"""Every face flat on its own plane at UV_METERS per tile."""
	me = obj.data
	if not me.uv_layers:
		me.uv_layers.new(name="UVMap")
	uv = me.uv_layers.active.data
	for f in me.polygons:
		n = f.normal
		ref = Vector((0, 0, 1)) if abs(n.z) < 0.9 else Vector((1, 0, 0))
		u = ref.cross(n).normalized()
		v = n.cross(u).normalized()
		for li in f.loop_indices:
			p = me.vertices[me.loops[li].vertex_index].co
			uv[li].uv = (p.dot(u) / UV_METERS, p.dot(v) / UV_METERS)


def finish(obj, material, planar=True):
	obj.data.update()
	if planar:
		planar_uvs(obj)
	obj.data.materials.clear()
	obj.data.materials.append(material)
	for p in obj.data.polygons:
		p.use_smooth = False


def bounds(objs):
	lo = Vector((1e9, 1e9, 1e9))
	hi = Vector((-1e9, -1e9, -1e9))
	for o in objs:
		for v in o.data.vertices:
			p = o.matrix_world @ v.co
			lo = Vector((min(lo.x, p.x), min(lo.y, p.y), min(lo.z, p.z)))
			hi = Vector((max(hi.x, p.x), max(hi.y, p.y), max(hi.z, p.z)))
	return lo, hi


# -------------------------------------------------------------------------------------------------------------- export

def export_fbx(objs, rel_path):
	path = os.path.join(ASSETS, rel_path.replace("/", os.sep))
	os.makedirs(os.path.dirname(path), exist_ok=True)
	for o in bpy.data.objects:
		o.select_set(False)
	for o in objs:
		o.select_set(True)
	bpy.context.view_layer.objects.active = objs[0]
	blend_beside.export_fbx(filepath=path, use_selection=True, object_types={'MESH'}, apply_unit_scale=True,
							 global_scale=1.0, axis_forward='-Z', axis_up='Y', mesh_smooth_type='FACE',
							 add_leaf_bones=False, bake_anim=False, path_mode='STRIP', embed_textures=False)


def write_vmdl(rel_vmdl, fbx, meshes, material, note, physics=True):
	"""meshes = [lod0, lod1, ...] mesh names in `fbx` (one = no LOD groups). Physics = one hull of lod0."""
	renders = "".join(f"""					{{
						_class = "RenderMeshFile"
						name = "{m}"
						filename = "{fbx}"
						import_translation = [ 0.0, 0.0, 0.0 ]
						import_rotation = [ 0.0, 0.0, 0.0 ]
						import_scale = 0.4
						align_origin_x_type = "None"
						align_origin_y_type = "None"
						align_origin_z_type = "None"
						parent_bone = ""
						import_filter =
						{{
							exclude_by_default = true
							exception_list = [ "{m}" ]
						}}
					}},
""" for m in meshes)
	lod = ""
	if len(meshes) > 1:
		groups = "".join(f"""					{{
						_class = "LODGroup"
						switch_threshold = {LOD_THRESHOLDS[k]:.1f}
						meshes = [ "{m}" ]
					}},
""" for k, m in enumerate(meshes))
		lod = f"""			{{
				_class = "LODGroupList"
				children =
				[
{groups}				]
			}},
"""
	phys = """			{
				_class = "PhysicsShapeList"
				children =
				[
					{
						_class = "PhysicsHullFromRender"
						parent_bone = ""
						surface_prop = "rock"
						collision_tags = "solid"
						faceMergeAngle = 10.0
						maxHullVertices = 32
						hull_mode = "SingleHull"
					},
				]
			},
""" if physics else ""
	text = f"""<!-- kv3 encoding:text:version{{e21c7f3c-8a33-41c5-9977-a76d3a32aa0d}} format:modeldoc30:version{{8c2d7a91-9c42-4bf0-883a-5a3b1762d4f1}} -->
// {note} - Blender/scripts/create_levite.py
{{
	rootNode =
	{{
		_class = "RootNode"
		children =
		[
			{{
				_class = "MaterialGroupList"
				children =
				[
					{{
						_class = "DefaultMaterialGroup"
						remaps = [  ]
						use_global_default = true
						global_default_material = "{material}"
					}},
				]
			}},
{phys}			{{
				_class = "RenderMeshList"
				children =
				[
{renders}				]
			}},
{lod}		]
		model_archetype = ""
		primary_associated_entity = ""
		anim_graph_name = ""
		base_model_name = ""
	}}
}}
"""
	with open(os.path.join(ASSETS, rel_vmdl.replace("/", os.sep)), "w", encoding="utf-8", newline="\n") as f:
		f.write(text)


# -------------------------------------------------------------------------------------------------------------- render

def setup_render():
	scene = bpy.context.scene
	scene.render.engine = 'BLENDER_EEVEE'
	scene.render.resolution_x = 900
	scene.render.resolution_y = 900
	world = bpy.data.worlds.new("sky")
	world.use_nodes = True
	world.node_tree.nodes["Background"].inputs[0].default_value = (0.55, 0.66, 0.8, 1)
	world.node_tree.nodes["Background"].inputs[1].default_value = 0.7
	scene.world = world
	sun = bpy.data.objects.new("sun", bpy.data.lights.new("sun", 'SUN'))
	sun.data.energy = 3.2
	sun.rotation_euler = (math.radians(50), math.radians(10), math.radians(35))
	scene.collection.objects.link(sun)
	cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
	cam.data.lens = 50
	scene.collection.objects.link(cam)
	scene.camera = cam
	ground = bpy.data.meshes.new("ground")
	bm = bmesh.new()
	bmesh.ops.create_grid(bm, x_segments=1, y_segments=1, size=500)
	bm.to_mesh(ground)
	bm.free()
	g = bpy.data.objects.new("ground", ground)
	gm = bpy.data.materials.new("groundmat")
	gm.use_nodes = True
	gm.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.20, 0.27, 0.14, 1)
	g.data.materials.append(gm)
	g.location = (0, 0, -0.03)
	scene.collection.objects.link(g)
	return cam


def render(objs, name, cam, elev=26.0, yaw=35.0):
	scene = bpy.context.scene
	bpy.context.view_layer.update()
	shown = set(o.name for o in objs)
	for o in scene.objects:
		if o.type == 'MESH' and o.name != "ground":
			o.hide_render = o.name not in shown
	lo, hi = bounds(objs)
	centre = (lo + hi) * 0.5
	radius = max((hi - lo).length * 0.5, 0.05)
	d = radius / math.tan(math.radians(18)) * 1.05
	direction = Vector((math.cos(math.radians(yaw)) * math.cos(math.radians(elev)), math.sin(math.radians(yaw)) * math.cos(math.radians(elev)), math.sin(math.radians(elev))))
	cam.location = centre + direction * d
	cam.rotation_euler = (-direction).to_track_quat('-Z', 'Y').to_euler()
	cam.data.clip_start = d * 0.01
	cam.data.clip_end = d * 10
	scene.render.filepath = os.path.join(RENDER_DIR, name + ".png")
	bpy.ops.render.render(write_still=True)


# -------------------------------------------------------------------------------------------------------------- prefab

def guid(*parts):
	return str(uuid.uuid5(uuid.NAMESPACE_URL, "survivalgame2026/" + "/".join(parts)))


HOOKS = {"OnComponentDestroy": None, "OnComponentDisabled": None, "OnComponentEnabled": None,
		 "OnComponentFixedUpdate": None, "OnComponentStart": None, "OnComponentUpdate": None}


def renderer_json(key, model, enabled=True):
	return {
		"__type": "Sandbox.ModelRenderer", "__guid": guid(key, "renderer"), "__enabled": enabled, "Flags": 0,
		"BodyGroups": 18446744073709551615, "CreateAttachments": False, "LodOverride": None, "MaterialGroup": None,
		"MaterialOverride": None, "Materials": None, "Model": model,
		"RenderOptions": {"GameLayer": True, "OverlayLayer": False, "BloomLayer": False, "AfterUILayer": False},
		"RenderType": "On", "Tint": "1,1,1,1",
	}


def collider_json(key, model):
	return {
		"__type": "Sandbox.ModelCollider", "__guid": guid(key, "collider"), "__enabled": True, "Flags": 0,
		"ColliderFlags": 0, "Elasticity": None, "Friction": None, "IsTrigger": False, "Model": model,
		"RollingResistance": None, "Static": True, "Surface": None, "SurfaceVelocity": "0,0,0",
	}


def game_object(key, name, components, children=(), tags="", network_mode=2):
	return {
		"__guid": guid(key), "__version": 2, "Flags": 0, "Name": name, "Position": "0,0,0", "Rotation": "0,0,0,1",
		"Scale": "1,1,1", "Tags": tags, "Enabled": True, "NetworkMode": network_mode, "NetworkFlags": 0,
		"NetworkOrphaned": 0, "NetworkTransmit": True, "OwnerTransfer": 1, "Components": list(components),
		"Children": list(children),
	}


def write_prefab_doc(name, root):
	root["__properties"] = {"NetworkInterpolation": True, "TimeScale": 1, "WantsSystemScene": True, "Metadata": {}}
	root["__variables"] = []
	doc = {"RootObject": root, "ResourceVersion": 2, "ShowInMenu": False, "MenuPath": None, "MenuIcon": None,
		   "DontBreakAsTemplate": False, "__references": [], "__version": 2}
	path = os.path.join(ASSETS, PREFAB_DIR.replace("/", os.sep), name + ".prefab")
	os.makedirs(os.path.dirname(path), exist_ok=True)
	with open(path, "w", encoding="utf-8", newline="\n") as f:
		json.dump(doc, f, indent=2)


ORE_MODELS = [f"{ORE_DIR}/levite_ore{i}_{VERSION}.vmdl" for i in (1, 2, 3)]


def mineable_json(key, hits, stone_min, stone_max, grounded, bits):
	m = {"__type": "Survival.MineableRock", "__guid": guid(key, "mineable"), "__enabled": True, "Flags": 0}
	m.update(HOOKS)
	m.update({
		"HitsPerSection": hits, "RequireMineTool": True, "PersistBreaks": False,
		"GroundedSections": grounded, "SectionLinks": [],
		"StoneResourceId": RESOURCE_ID, "StoneMin": stone_min, "StoneMax": stone_max,
		"CollapseStoneMin": 0, "CollapseStoneMax": 0,
		"PieceModels": [], "BitModels": ORE_MODELS, "ChipModels": ORE_MODELS,
		"BitsPerSection": bits, "BitScale": 0.8, "DebrisLifetimeSeconds": 2.5, "DebrisScatterMeters": 2.0, "LogMining": False,
	})
	return m


def write_rock_prefab(name, model):
	"""A small levite rock: one section, three pickaxe hits, 2-4 levite."""
	key = f"{PREFAB_DIR}/{name}"
	section = game_object(key + "/section0", "section0", [renderer_json(key + "/section0", model), collider_json(key + "/section0", model)], tags="rock_section")
	write_prefab_doc(name, game_object(key, name, [mineable_json(key, 3, 2, 4, [0], 4)], [section]))


def write_vein_prefab(name, section_models, mound_model):
	"""The vein: the mound (drawn only) and its crystal clumps, each a section standing on the ground: five hits, 4-6 levite."""
	key = f"{PREFAB_DIR}/{name}"
	children = [game_object(key + "/mound", "mound", [renderer_json(key + "/mound", mound_model)])]
	for k, model in enumerate(section_models):
		children.append(game_object(f"{key}/section{k}", f"section{k}", [renderer_json(f"{key}/section{k}", model), collider_json(f"{key}/section{k}", model)], tags="rock_section"))
	write_prefab_doc(name, game_object(key, name, [mineable_json(key, 5, 4, 6, list(range(len(section_models))), 5)], children))


def write_pebble_prefab(name, model):
	"""A loose levite crystal a hand picks up (same component the pebbles use): one levite, back after three days."""
	key = f"{PREFAB_DIR}/{name}"
	item = {"__type": "Survival.ResourceItemDefinition", "__guid": guid(key, "item"), "__enabled": True, "Flags": 0}
	item.update(HOOKS)
	item.update({
		"AutoEnsureTraceCollider": False, "BaseYieldPerTickHigh": 1, "BaseYieldPerTickLow": 1,
		"HarvestYields": [{"AmountHigh": 1, "AmountLow": 1, "ChancePercent": 100, "ResourceId": RESOURCE_ID}],
		"DisplayName": "Levite", "FallbackColor": "0.55,0.45,0.75,1", "HandHarvestRange": 80, "Harvestable": True,
		"HarvestTicksUntilGone": 1, "HideModelWhenDepleted": True, "Icon": "ui/items/resource_levite.png",
		"LogHarvest": False, "MaxStack": 20, "MinimumToolTier": 0, "ResourceId": "world_levite", "RegrowAfterDays": 3,
		"ToolTypeRequired": "Hand",
	})
	write_prefab_doc(name, game_object(key, name, [renderer_json(key, model), item], network_mode=1))


# ---------------------------------------------------------------------------------------------------------------- data

# (x, y, size, sink) per crystal
ORES = [
	(11, [(0, 0, 0.26, 0.10), (0.10, 0.06, 0.15, 0.05)]),
	(12, [(0, 0, 0.22, 0.08), (-0.09, 0.05, 0.17, 0.10), (0.07, -0.08, 0.12, 0.0)]),
	(13, [(0, 0, 0.30, 0.12)]),
]
ROCKS = [
	(21, [(0, 0, 0.52, 0.22), (0.30, 0.12, 0.34, 0.18), (-0.24, 0.22, 0.28, 0.15), (0.05, -0.30, 0.24, 0.10)]),
	(22, [(0, 0, 0.62, 0.25), (-0.34, -0.10, 0.36, 0.20), (0.26, -0.26, 0.30, 0.12), (0.22, 0.30, 0.22, 0.10), (-0.12, 0.34, 0.20, 0.08)]),
	(23, [(0, 0, 0.44, 0.18), (0.26, -0.06, 0.40, 0.22), (-0.22, 0.16, 0.26, 0.10)]),
]
VEIN_SECTIONS = [
	(31, (0.10, 0.05), [(0, 0, 0.70, 0.22), (0.38, 0.16, 0.42, 0.18), (-0.30, 0.26, 0.36, 0.15), (0.10, -0.40, 0.30, 0.12)]),
	(32, (-0.85, -0.45), [(0, 0, 0.50, 0.22), (0.28, -0.12, 0.34, 0.16), (-0.16, 0.26, 0.24, 0.10)]),
	(33, (0.55, 0.90), [(0, 0, 0.44, 0.20), (-0.26, 0.10, 0.30, 0.14), (0.20, 0.22, 0.20, 0.08)]),
]


def lod_set(name, seed, crystals, material, offset=(0.0, 0.0)):
	shifted = [(x + offset[0], y + offset[1], s, k) for (x, y, s, k) in crystals]
	objs = []
	for lod in range(4):
		o = build_cluster(f"{name}_lod{lod}", seed, shifted, detail=3 - lod)
		finish(o, material)
		objs.append(o)
	return objs


def main():
	bpy.ops.wm.read_factory_settings(use_empty=True)
	bpy.context.scene.unit_settings.system = 'METRIC'
	bpy.context.scene.unit_settings.scale_length = 1.0
	os.makedirs(RENDER_DIR, exist_ok=True)
	mat_dir = os.path.join(ASSETS, MAT_DIR.replace("/", os.sep))
	make_levite_texture(os.path.join(mat_dir, "levite.png"))
	make_ground_texture(os.path.join(mat_dir, "levite_ground.png"))
	write_vmat("levite", 0.45, "Levite (bismuth-like hopper crystal): 256 px point-filtered nested-square terraces in oxide colours, faceted")
	write_vmat("levite_ground", 0.95, "Levite vein patch: 512 px mineral-stained soil with crystal flecks, one texture across the 3.6 m mound")
	levite = blender_material("levite", 0.45)
	ground_mat = blender_material("levite_ground", 0.95)
	cam = setup_render()
	report = []

	# the item / pebble / debris crystals: single mesh
	for i, (seed, crystals) in enumerate(ORES, start=1):
		name = f"levite_ore{i}_{VERSION}"
		o = build_cluster(name, seed, crystals, detail=3)
		finish(o, levite)
		fbx = f"{ORE_DIR}/{name}.fbx"
		export_fbx([o], fbx)
		write_vmdl(f"{ORE_DIR}/{name}.vmdl", fbx, [name], f"{MAT_DIR}/levite.vmat", "Levite crystal: the item on the ground, the hand pick-up and mining debris")
		write_pebble_prefab(f"levite_pebble{i}_{VERSION}", f"{ORE_DIR}/{name}.vmdl")
		lo, hi = bounds([o])
		report.append(f"{name}: {len(o.data.polygons)} tris, {hi.x - lo.x:.2f} x {hi.y - lo.y:.2f} x {hi.z - lo.z:.2f} m")
		render([o], name, cam)

	for i, (seed, crystals) in enumerate(ROCKS, start=1):
		name = f"levite_rock{i}_{VERSION}"
		objs = lod_set(name, seed, crystals, levite)
		fbx = f"{ROCK_DIR}/{name}.fbx"
		export_fbx(objs, fbx)
		write_vmdl(f"{ROCK_DIR}/{name}.vmdl", fbx, [o.name for o in objs], f"{MAT_DIR}/levite.vmat", "Small levite rock (pickaxe)")
		write_rock_prefab(name, f"{ROCK_DIR}/{name}.vmdl")
		lo, hi = bounds(objs[:1])
		report.append(f"{name}: {' / '.join(str(len(o.data.polygons)) for o in objs)} tris, {hi.x - lo.x:.2f} x {hi.y - lo.y:.2f} x {hi.z - lo.z:.2f} m")
		render(objs[:1], name, cam)
		render(objs[3:], name + "_lod3", cam)

	vein = f"levite_vein_{VERSION}"
	mound = build_mound(vein + "_mound")
	finish(mound, ground_mat, planar=False)
	fbx = f"{ROCK_DIR}/{vein}_mound.fbx"
	export_fbx([mound], fbx)
	write_vmdl(f"{ROCK_DIR}/{vein}_mound.vmdl", fbx, [mound.name], f"{MAT_DIR}/levite_ground.vmat", "Levite vein: the stained ground patch (drawn only)", physics=False)
	section_models = []
	shown = [mound]
	for k, (seed, offset, crystals) in enumerate(VEIN_SECTIONS):
		name = f"{vein}_s{k}"
		objs = lod_set(name, seed, crystals, levite, offset)
		fbx = f"{ROCK_DIR}/{name}.fbx"
		export_fbx(objs, fbx)
		write_vmdl(f"{ROCK_DIR}/{name}.vmdl", fbx, [o.name for o in objs], f"{MAT_DIR}/levite.vmat", "Levite vein: one crystal clump (a MineableRock section)")
		section_models.append(f"{ROCK_DIR}/{name}.vmdl")
		shown.append(objs[0])
		report.append(f"{name}: {' / '.join(str(len(o.data.polygons)) for o in objs)} tris")
	write_vein_prefab(vein, section_models, f"{ROCK_DIR}/{vein}_mound.vmdl")
	render(shown, vein, cam, elev=32.0)
	render(shown, vein + "_top", cam, elev=80.0)

	print("[levite] ---")
	for line in report:
		print("[levite]", line)


main()
