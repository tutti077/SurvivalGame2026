"""Mineable stone set for Clover Hills (Mark 2026-11: "We should also start adding some stone models to the game ... a. Stone
model when we throw stone on the ground ... c. Stone model that when we hit it busts into raw stone ... d. Stone model that
when we hit it busts into individual chunks, like the stone spires" + "big boulders like 3m in diameter that are like the
spires too, multiple sections"; kind b, the pickup pebbles, already exists).

    "C:/Program Files/Blender Foundation/Blender 5.1/blender.exe" -b --python Blender/scripts/create_mineable_rocks.py
    (optional after `--`: a family name to build only that one: drop, break, spire, boulder, bit)

Families (all at real size, Blender metres -> FBX -> vmdl import_scale 0.4 = the project's 40 u/m; all wear
materials/environment/cloverHills/rocks/rock_gunmetal.vmat, the 256 px gunmetal texture at tiling 1):

| family        | files (Assets/models/...)                                   | size          | what it is                                  |
|---------------|-------------------------------------------------------------|---------------|---------------------------------------------|
| stone_drop    | resources/stone/stone_drop{1-4}_v2                          | 0.36-0.50 m   | (a) the resource_stone pickup and world drop: a plain grey oval, ~3x life size |
| rock_break    | environment/cloverHills/rocks/rock_break{1-4}_v1 (+ _p0..)  | 0.9-1.5 m     | (c) bursts into raw stone; 7 Voronoi pieces |
| rock_spire    | environment/cloverHills/rocks/rock_spire{1-7}_v3_s0..s9     | 26-41 m tall  | (d) ~10 triangular wedge chunks (Voronoi); 1-3 the first needles, 4 thin needle, 5 stout tower, 6 flat fin, 7 hooked |
| rock_spirelet | environment/cloverHills/rocks/rock_spirelet{1-4}_v1_s0..s4  | 8-15 m tall   | the small spires that stand round a big one, 5 wedge chunks |
| rock_boulder  | environment/cloverHills/rocks/rock_boulder{1-3}_v1_s0..     | ~3 m across   | (e) 4-6 interlocking Voronoi sections       |
| rock_bit      | environment/cloverHills/rocks/rock_bit{1-5}_v1              | 0.3-0.7 m     | the stone bits a section bursts into        |

Look (Mark's low-poly rules): a displaced, domain-warped sphere (or lofted rings for the spire), collapse-decimated, then
tris-to-quads + planar dissolve, so facets vary in size and nothing reads as a primitive. UVs: every face is projected flat
on its own plane at UV_METERS per tile, so the 256 px texture lands at 128 texels / m on every face at scale 1 (the
projection is a pure function of position + normal, so a piece's outer faces keep exactly the whole rock's UVs).

Sections and pieces share their rock's origin (assembled at one transform). Every sectioned family prints its support
graph (which sections touch the ground, which touch each other) and writes it into the prefab's MineableRock
(Sections - Grounded Sections / Section Links), with the family's tuning (FAMILY_TUNING). Prefab and component guids are
uuid5 of the path, so a re-run rewrites the same prefab instead of breaking scene references.

LODs: whole rocks and sections get lod0-3 switching at 100 / 200 / 300 m (switch_threshold 400 / 800 / 1200). Debris
(break pieces, bits) and the drop stones are single-mesh: they live a few seconds or are a small pickup.

A sectioned rock (spire, spirelet, boulder) also gets its WHOLE skin as one model, <name>.vmdl (Mark 2026-12-01: "add LOD
to the rock spires ... same color and shape from a distance but cost way less to render"): the uncut mesh the sections
were cut from, so its surface, UVs and facets are the sections' outer faces exactly, with its own lod0-3 (skin_lods: lod2 /
lod3 collapse-decimated to 55 % / 28 % of the triangles, which keeps the outline). The prefab root
draws it and the section renderers are authored switched off: an untouched rock is one draw instead of ten, MineableRock
swaps to the sections the moment the first one breaks. <name>_far.vmdl is that skin's lod3 alone (the terrain's far ring
draws it instanced), without the cut faces inside the rock that the old far model (every section's lod3) carried.

The drop stones (v2, Mark 2026-11-24: "rocks are microscopic ... make it so rocks are just like grey oval things") are the
one stone model of the game: the hand-harvest stones in the world (environment_cloverhills_pebble1-3 / environment_rockpickup1
prefabs) draw them, and so does a resource_stone lying on the ground, so what is picked up is what drops.

Renders of every variant go to RENDER_DIR.
"""
import bpy
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import blend_beside  # every FBX gets an editable .blend of the same name beside it
import bmesh
import json
import math
import os
import random
import sys
import uuid
from mathutils import Vector, Matrix, noise

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
ASSETS = os.path.join(ROOT, "Assets")
TEXTURE = os.path.join(ASSETS, "materials", "environment", "cloverHills", "rocks", "rock_gunmetal.png")
VMAT = "materials/environment/cloverHills/rocks/rock_gunmetal.vmat"
UV_METERS = 2.0  # one 256 px tile per 2 m = 128 texels / m
RENDER_DIR = os.environ.get("ROCK_RENDER_DIR", os.path.join(ROOT, "Blender", "renders", "mineable_rocks"))
PREFAB_DIR = "prefabs/environment/cloverHills/rocks"
VERSION = "v1"
DROP_VERSION = "v2"  # the drop stones iterate on their own (v2: grey ovals at ~3x life size)
SPIRE_VERSION = "v3"  # v3: ~10 triangular wedge chunks (Voronoi seeds zig-zagging up the needle) instead of 6 stacked slabs

DROP_DIR = ("models/resources/stone", "stone_drop")
ROCK_DIR = "models/environment/cloverHills/rocks"

LOD_DISSOLVE_DEG = (0.0, 9.0, 18.0, 32.0)
LOD_THRESHOLDS = (0.0, 400.0, 800.0, 1200.0)


# ---------------------------------------------------------------------------------------------------------------- mesh

def bm_to_object(bm, name):
	me = bpy.data.meshes.new(name)
	bm.to_mesh(me)
	bm.free()
	obj = bpy.data.objects.new(name, me)
	bpy.context.scene.collection.objects.link(obj)
	return obj


def obj_to_bm(obj):
	bm = bmesh.new()
	bm.from_mesh(obj.data)
	return bm


def apply_modifier(obj, mod):
	bpy.context.view_layer.objects.active = obj
	for o in bpy.context.selected_objects:
		o.select_set(False)
	obj.select_set(True)
	bpy.ops.object.modifier_apply(modifier=mod.name)


def decimate(obj, target_faces):
	faces = len(obj.data.polygons)
	if faces > target_faces:
		mod = obj.modifiers.new("dec", 'DECIMATE')
		mod.decimate_type = 'COLLAPSE'
		mod.ratio = max(0.02, target_faces / faces)
		apply_modifier(obj, mod)


def facet(obj, angle_deg=5.0):
	"""Tris to quads + planar dissolve: big flat facets of varied size."""
	bm = obj_to_bm(obj)
	bmesh.ops.join_triangles(bm, faces=bm.faces[:], angle_face_threshold=math.radians(25), angle_shape_threshold=math.radians(60))
	bmesh.ops.dissolve_limit(bm, angle_limit=math.radians(angle_deg), verts=bm.verts[:], edges=bm.edges[:])
	bmesh.ops.remove_doubles(bm, verts=bm.verts[:], dist=1e-4)
	bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
	bm.to_mesh(obj.data)
	bm.free()


def pretriangulate(obj):
	"""Triangulate a whole rock before it is cut: the sections inherit these very triangles, so the whole-skin model and the
	sections' outer faces are one surface (a bent quad split the other way would show as a facet flipping at the swap)."""
	bm = obj_to_bm(obj)
	bmesh.ops.triangulate(bm, faces=bm.faces[:], quad_method='BEAUTY', ngon_method='BEAUTY')
	bm.to_mesh(obj.data)
	bm.free()


def blob(name, seed, size, subdiv=3, warp=0.9, rough=0.22, taper=0.15, shear=0.12, bottom=None, faces=80, cleave=2, dissolve=5.0):
	"""Displaced, domain-warped sphere scaled to `size` (full extents, m). bottom = (flatten_z, sink) for ground rocks."""
	rnd = random.Random(seed)
	off = Vector((rnd.uniform(-50, 50), rnd.uniform(-50, 50), rnd.uniform(-50, 50)))
	off2 = Vector((rnd.uniform(-50, 50), rnd.uniform(-50, 50), rnd.uniform(-50, 50)))
	sx, sy = rnd.uniform(-shear, shear), rnd.uniform(-shear, shear)
	bm = bmesh.new()
	bmesh.ops.create_icosphere(bm, subdivisions=subdiv, radius=1.0)
	for v in bm.verts:
		p = v.co.copy()
		w = noise.noise_vector(p * 0.45 + off) * warp
		q = (p + w * 0.45).normalized()
		r = 1.0 + rough * noise.noise(q * 1.4 + off2) + rough * 0.4 * noise.noise(q * 3.1 + off)
		p = q * r
		# egg taper along z, shear / lean
		p.x *= 1.0 - taper * p.z
		p.y *= 1.0 - taper * p.z
		p.x += sx * p.z
		p.y += sy * p.z
		v.co = Vector((p.x * size[0] * 0.5, p.y * size[1] * 0.5, p.z * size[2] * 0.5))
	if bottom is not None:
		# a flat-ish bed: sit the rock on z = 0, flatten what is under the bed line, then sink it a little
		zmin = min(v.co.z for v in bm.verts)
		for v in bm.verts:
			v.co.z -= zmin
		flat, sink = bottom
		for v in bm.verts:
			if v.co.z < flat:
				v.co.z = flat * 0.35 + v.co.z * 0.65 * 0.3
			v.co.z -= sink
	# a few cleavage planes: big flat breaks beside the small facets, so no two faces read alike
	for k in range(cleave):
		n = Vector((rnd.uniform(-1, 1), rnd.uniform(-1, 1), rnd.uniform(-0.2, 1.0))).normalized()
		reach = max(abs(v.co.dot(n)) for v in bm.verts)
		co = n * reach * rnd.uniform(0.62, 0.8)
		if bottom is not None and n.z < -0.3:
			continue
		res = bmesh.ops.bisect_plane(bm, geom=bm.verts[:] + bm.edges[:] + bm.faces[:], plane_co=co, plane_no=n, clear_outer=True, dist=1e-5)
		cut = [e for e in res["geom_cut"] if isinstance(e, bmesh.types.BMEdge)]
		if cut:
			bmesh.ops.holes_fill(bm, edges=cut, sides=0)
	obj = bm_to_object(bm, name)
	decimate(obj, faces)
	facet(obj, dissolve)
	return obj


def hull(name, seed, size, points=12, faces=40):
	"""Convex hull of random points in an ellipsoid: an angular broken stone bit."""
	rnd = random.Random(seed)
	bm = bmesh.new()
	pts = []
	while len(pts) < points:
		p = Vector((rnd.uniform(-1, 1), rnd.uniform(-1, 1), rnd.uniform(-1, 1)))
		if p.length <= 1.0:
			pts.append(Vector((p.x * size[0] * 0.5, p.y * size[1] * 0.5, p.z * size[2] * 0.5)))
	for p in pts:
		bm.verts.new(p)
	bmesh.ops.convex_hull(bm, input=bm.verts[:])
	loose = [v for v in bm.verts if not v.link_faces]
	bmesh.ops.delete(bm, geom=loose, context='VERTS')
	obj = bm_to_object(bm, name)
	decimate(obj, faces)
	facet(obj, 3.0)
	return obj


def spire(name, seed, height=33.0, rings=22, base=1.0, top=1.0, squash=None, lean=1.0, wander=0.9, sink=2.5, size=1.0):
	"""A leaning, tapering stone needle lofted from irregular rings, sunk `sink` m below its origin. The shape knobs
	multiply what the seed rolls (so the defaults are the first three needles unchanged): base / top radius, lean (how far
	the tip drifts off the foot), wander (how much the axis snakes), squash (absolute: 1 round .. 0.5 a flat fin), size
	(every radius and the peak: the small spires)."""
	rnd = random.Random(seed)
	off = Vector((rnd.uniform(-50, 50), rnd.uniform(-50, 50), rnd.uniform(-50, 50)))
	sides = 9
	base = rnd.uniform(3.9, 4.6) * base * size
	top = rnd.uniform(1.4, 2.0) * top * size
	rolled_squash = rnd.uniform(0.7, 0.85)
	squash = rolled_squash if squash is None else squash
	lean = Vector((rnd.uniform(-1, 1), rnd.uniform(-1, 1), 0.0)).normalized() * rnd.uniform(2.5, 4.5) * lean * size
	z0 = -sink
	zjit = min(0.35, 0.2 * (height - z0) / (rings - 1))
	bm = bmesh.new()
	ring_verts = []
	for i in range(rings):
		t = i / (rings - 1)
		z = z0 + (height - z0) * t + (rnd.uniform(-zjit, zjit) if 0 < i < rings - 1 else 0.0)
		taper = base + (top - base) * (t ** 0.85)
		flare = 1.0 + 0.32 * max(0.0, 1.0 - t * 6.0) ** 2
		bulge = 1.0 + 0.3 * noise.noise(Vector((0.0, 0.0, t * 2.4)) + off) + 0.14 * noise.noise(Vector((0.0, t * 6.5, 0.0)) + off)
		centre = lean * (t ** 1.6) + Vector((noise.noise(Vector((t * 2.0, 0.0, 0.0)) + off), noise.noise(Vector((0.0, t * 2.0, 0.0)) + off), 0.0)) * wander * size
		twist = t * 0.9 + rnd.uniform(-0.06, 0.06)
		ring = []
		for k in range(sides):
			a = twist + (k / sides) * math.tau + rnd.uniform(-0.18, 0.18)
			dir = Vector((math.cos(a), math.sin(a), 0.0))
			r = taper * flare * bulge * (1.0 + 0.24 * noise.noise(dir * 1.3 + Vector((0.0, 0.0, t * 5.0)) + off))
			r *= rnd.uniform(0.88, 1.12)
			dir = Vector((dir.x, dir.y * squash, 0.0))  # flattened section: a blade, not a cone
			ring.append(bm.verts.new(Vector((centre.x + dir.x * r, centre.y + dir.y * r, z))))
		ring_verts.append(ring)
	for i in range(rings - 1):
		a, b = ring_verts[i], ring_verts[i + 1]
		for k in range(sides):
			k2 = (k + 1) % sides
			bm.faces.new((a[k], a[k2], b[k2], b[k]))
	bm.faces.new(list(reversed(ring_verts[0])))
	# a jagged peak instead of a flat cap
	last = ring_verts[-1]
	c = sum((v.co for v in last), Vector()) / sides
	peak = bm.verts.new(c + Vector((rnd.uniform(-0.4, 0.4), rnd.uniform(-0.4, 0.4), rnd.uniform(0.4, 1.3))) * size)
	for k in range(sides):
		bm.faces.new((last[k], last[(k + 1) % sides], peak))
	bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
	bmesh.ops.triangulate(bm, faces=bm.faces[:])
	obj = bm_to_object(bm, name)
	facet(obj, 6.0)
	return obj


# ------------------------------------------------------------------------------------------------------------ fracture

def convex_cell(planes, extent=200.0):
	"""Big cube clipped by half-spaces (co, no): keeps the side (p - co) . no <= 0."""
	bm = bmesh.new()
	bmesh.ops.create_cube(bm, size=extent * 2.0)
	for co, no in planes:
		geom = bm.verts[:] + bm.edges[:] + bm.faces[:]
		res = bmesh.ops.bisect_plane(bm, geom=geom, plane_co=co, plane_no=no, clear_outer=True, dist=1e-5)
		cut = [e for e in res["geom_cut"] if isinstance(e, bmesh.types.BMEdge)]
		if cut:
			bmesh.ops.holes_fill(bm, edges=cut, sides=0)
	bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
	return bm


def intersect(source, cell_bm, name):
	piece = source.copy()
	piece.data = source.data.copy()
	piece.name = name
	piece.data.name = name
	bpy.context.scene.collection.objects.link(piece)
	cell = bm_to_object(cell_bm, name + "_cell")
	mod = piece.modifiers.new("cut", 'BOOLEAN')
	mod.operation = 'INTERSECT'
	mod.solver = 'EXACT'
	mod.object = cell
	apply_modifier(piece, mod)
	bpy.data.objects.remove(cell, do_unlink=True)
	bm = obj_to_bm(piece)
	bmesh.ops.remove_doubles(bm, verts=bm.verts[:], dist=1e-4)
	bmesh.ops.dissolve_limit(bm, angle_limit=math.radians(0.5), verts=bm.verts[:], edges=bm.edges[:])
	bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
	if bm.calc_volume(signed=True) < 0.0:  # recalc can turn a whole closed piece inside out (a v3 spire chunk): face it outward
		bmesh.ops.reverse_faces(bm, faces=bm.faces[:])
	bm.to_mesh(piece.data)
	bm.free()
	return piece if len(piece.data.polygons) >= 4 else None


def voronoi_pieces(source, seeds, name):
	pieces = []
	for i, s in enumerate(seeds):
		planes = []
		for j, o in enumerate(seeds):
			if i != j:
				n = (o - s).normalized()
				planes.append(((s + o) * 0.5, n))
		p = intersect(source, convex_cell(planes), f"{name}{i}")
		pieces.append((p, i))
	return pieces


def face_area_on_plane(obj, co, no, min_dot=0.999, max_dist=2e-3):
	area = 0.0
	for f in obj.data.polygons:
		if f.normal.dot(no) > min_dot and abs((f.center - co).dot(no)) < max_dist:
			area += f.area
	return area


# ------------------------------------------------------------------------------------------------------------------ uv

def planar_uvs(obj):
	"""Every face flat on its own plane at UV_METERS per tile (position + normal only, so pieces match their rock)."""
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


def lods(obj):
	"""lod0 = the mesh; lod1-3 = planar dissolve at growing angles (vertices never move, so section seams stay put)."""
	base = obj.name
	obj.name = base + "_lod0"
	obj.data.name = base + "_lod0"
	out = [obj]
	for k in range(1, 4):
		c = obj.copy()
		c.data = obj.data.copy()
		c.name = f"{base}_lod{k}"
		c.data.name = c.name
		bpy.context.scene.collection.objects.link(c)
		bm = obj_to_bm(c)
		bmesh.ops.dissolve_limit(bm, angle_limit=math.radians(LOD_DISSOLVE_DEG[k]), verts=bm.verts[:], edges=bm.edges[:])
		bm.to_mesh(c.data)
		bm.free()
		out.append(c)
	return out


SKIN_LOD_COLLAPSE = (None, None, 0.55, 0.28)  # share of the triangles kept at lod2 (200 m) and lod3 (300 m + the far ring)


def skin_lods(obj):
	"""LODs of a whole-skin model. lod1 (100 m, where a spire still fills the view) is the 9 degree planar dissolve - no
	vertex moves, nothing to see. lod2 / lod3 are collapse decimations of lod0: the planar dissolve at 18 / 32 degrees
	chains its merges and ironed whole bumps flat (the stout tower lost its waist), a collapse keeps the outline."""
	base = obj.name
	out = lods(obj)
	for k in (2, 3):
		bpy.data.objects.remove(out[k], do_unlink=True)
		c = obj.copy()
		c.data = obj.data.copy()
		c.name = f"{base}_lod{k}"
		c.data.name = c.name
		bpy.context.scene.collection.objects.link(c)
		mod = c.modifiers.new("dec", 'DECIMATE')
		mod.decimate_type = 'COLLAPSE'
		mod.ratio = SKIN_LOD_COLLAPSE[k]
		apply_modifier(c, mod)
		out[k] = c
	return out


def finish(obj, material):
	bm = obj_to_bm(obj)
	bmesh.ops.triangulate(bm, faces=bm.faces[:], quad_method='BEAUTY', ngon_method='BEAUTY')
	bm.to_mesh(obj.data)
	bm.free()
	planar_uvs(obj)
	obj.data.materials.clear()
	obj.data.materials.append(material)
	for p in obj.data.polygons:
		p.use_smooth = False


def tris(obj):
	return len(obj.data.polygons)


def bounds(obj):
	xs = [v.co.x for v in obj.data.vertices]
	ys = [v.co.y for v in obj.data.vertices]
	zs = [v.co.z for v in obj.data.vertices]
	return (min(xs), min(ys), min(zs)), (max(xs), max(ys), max(zs))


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


def render_mesh_block(fbx, mesh):
	return f"""					{{
						_class = "RenderMeshFile"
						name = "{mesh}"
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
							exception_list = [ "{mesh}" ]
						}}
					}},
"""


def physics_block(fbx, mesh, hull_shape):
	if hull_shape:
		return f"""			{{
				_class = "PhysicsShapeList"
				children =
				[
					{{
						_class = "PhysicsHullFromRender"
						parent_bone = ""
						surface_prop = "rock"
						collision_tags = "solid"
						faceMergeAngle = 10.0
						maxHullVertices = 32
						hull_mode = "SingleHull"
					}},
				]
			}},
"""
	return f"""			{{
				_class = "PhysicsShapeList"
				children =
				[
					{{
						_class = "PhysicsMeshFile"
						name = "{mesh}_physics"
						parent_bone = ""
						surface_prop = "rock"
						collision_tags = "solid"
						recenter_on_parent_bone = false
						offset_origin = [ 0.0, 0.0, 0.0 ]
						offset_angles = [ 0.0, 0.0, 0.0 ]
						align_origin_x_type = "None"
						align_origin_y_type = "None"
						align_origin_z_type = "None"
						filename = "{fbx}"
						import_scale = 0.4
						maxMeshVertices = 0
						qemError = 0.0
						import_filter =
						{{
							exclude_by_default = true
							exception_list = [ "{mesh}" ]
						}}
					}},
				]
			}},
"""


def write_vmdl(rel_vmdl, fbx, meshes, hull_shape, note, physics=True):
	"""meshes = [lod0, lod1, ...] mesh names in `fbx` (one = no LOD groups). physics=False: render only (a whole-skin model)."""
	renders = "".join(render_mesh_block(fbx, m) for m in meshes)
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
	text = f"""<!-- kv3 encoding:text:version{{e21c7f3c-8a33-41c5-9977-a76d3a32aa0d}} format:modeldoc30:version{{8c2d7a91-9c42-4bf0-883a-5a3b1762d4f1}} -->
// {note} - Blender/scripts/create_mineable_rocks.py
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
						global_default_material = "{VMAT}"
					}},
				]
			}},
{physics_block(fbx, meshes[0], hull_shape) if physics else ""}			{{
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
	path = os.path.join(ASSETS, rel_vmdl.replace("/", os.sep))
	with open(path, "w", encoding="utf-8", newline="\n") as f:
		f.write(text)


def write_far_vmdl(rel_vmdl, fbx, meshes, note):
	"""The whole rock as one render model for the terrain's far ring (TerrainWorldManager.FarTrees draws it instanced past
	Tree Objects Range, like an elm's _far.vmdl): the whole skin's lowest LOD, no physics, no LOD groups."""
	renders = "".join(render_mesh_block(fbx, m) for m in meshes)
	text = f"""<!-- kv3 encoding:text:version{{e21c7f3c-8a33-41c5-9977-a76d3a32aa0d}} format:modeldoc30:version{{8c2d7a91-9c42-4bf0-883a-5a3b1762d4f1}} -->
// {note} - Blender/scripts/create_mineable_rocks.py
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
						global_default_material = "{VMAT}"
					}},
				]
			}},
			{{
				_class = "RenderMeshList"
				children =
				[
{renders}				]
			}},
		]
		model_archetype = ""
		primary_associated_entity = ""
		anim_graph_name = ""
		base_model_name = ""
	}}
}}
"""
	path = os.path.join(ASSETS, rel_vmdl.replace("/", os.sep))
	with open(path, "w", encoding="utf-8", newline="\n") as f:
		f.write(text)


# -------------------------------------------------------------------------------------------------------------- render

def setup_render():
	scene = bpy.context.scene
	scene.render.engine = 'BLENDER_EEVEE'
	scene.render.resolution_x = 900
	scene.render.resolution_y = 900
	scene.render.film_transparent = False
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
	scene.collection.objects.link(g)
	return cam, g


def render(objs, path, cam, ground, ground_z=0.0, elev=22.0, yaw=35.0):
	scene = bpy.context.scene
	bpy.context.view_layer.update()  # moved objects: refresh matrix_world before framing
	shown = set(o.name for o in objs)
	for o in scene.objects:
		if o.type == 'MESH' and o.name != "ground":
			o.hide_render = o.name not in shown
	lo = Vector((1e9, 1e9, 1e9))
	hi = Vector((-1e9, -1e9, -1e9))
	for o in objs:
		for v in o.data.vertices:
			p = o.matrix_world @ v.co
			lo = Vector((min(lo.x, p.x), min(lo.y, p.y), min(lo.z, p.z)))
			hi = Vector((max(hi.x, p.x), max(hi.y, p.y), max(hi.z, p.z)))
	centre = (lo + hi) * 0.5
	radius = max((hi - lo).length * 0.5, 0.05)
	ground.location = (0, 0, ground_z)
	d = radius / math.tan(math.radians(18)) * 1.05
	dir = Vector((math.cos(math.radians(yaw)) * math.cos(math.radians(elev)), math.sin(math.radians(yaw)) * math.cos(math.radians(elev)), math.sin(math.radians(elev))))
	cam.location = centre + dir * d
	cam.rotation_euler = (-dir).to_track_quat('-Z', 'Y').to_euler()
	cam.data.clip_start = d * 0.01
	cam.data.clip_end = d * 10
	scene.render.filepath = path
	bpy.ops.render.render(write_still=True)



# -------------------------------------------------------------------------------------------------------------- prefab

BITS_MODELS = [f"{ROCK_DIR}/rock_bit{i}_{VERSION}.vmdl" for i in range(1, 6)]

# Per family: hits per section, stone from a mined section, stone a collapsing section rains, bits per section,
# debris lifetime (s), debris scatter (m/s). Designer knobs on MineableRock; these are the authored defaults.
FAMILY_TUNING = {
	"break": dict(HitsPerSection=4, StoneMin=3, StoneMax=5, CollapseStoneMin=0, CollapseStoneMax=0, BitsPerSection=0, BitScale=1.0,
				  DebrisLifetimeSeconds=2.0, DebrisScatterMeters=2.5, tags=""),
	# v3 spire: 10 chunks x 5 hits = about the 48 hits the 6 x 8 v1 took, the stone split the same way (Mark 2026-11-24)
	"spire": dict(HitsPerSection=5, StoneMin=4, StoneMax=6, CollapseStoneMin=3, CollapseStoneMax=4, BitsPerSection=12, BitScale=1.8,
				  DebrisLifetimeSeconds=5.0, DebrisScatterMeters=2.0, tags="grapple"),
	# the small spires round a big one: half the chunks, smaller chunks, less stone each
	"spirelet": dict(HitsPerSection=4, StoneMin=3, StoneMax=5, CollapseStoneMin=2, CollapseStoneMax=3, BitsPerSection=8, BitScale=1.1,
					 DebrisLifetimeSeconds=4.0, DebrisScatterMeters=1.8, tags="grapple"),
	"boulder": dict(HitsPerSection=5, StoneMin=3, StoneMax=5, CollapseStoneMin=2, CollapseStoneMax=4, BitsPerSection=7, BitScale=0.9,
					DebrisLifetimeSeconds=3.5, DebrisScatterMeters=1.5, tags=""),
}


def guid(*parts):
	return str(uuid.uuid5(uuid.NAMESPACE_URL, "survivalgame2026/" + "/".join(parts)))


def renderer_json(key, model):
	return {
		"__type": "Sandbox.ModelRenderer", "__guid": guid(key, "renderer"), "__enabled": True, "Flags": 0,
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


def write_prefab(name, family, section_models, grounded, links, piece_models, whole_model=None):
	"""Sections are children section0..N (break: one, the whole rock) with renderer + static collider, tagged rock_section.
	whole_model: the root draws the rock's whole skin and the section renderers start switched off (MineableRock takes a
	renderer on its own object for the whole skin and swaps to the sections at the first break)."""
	t = FAMILY_TUNING[family]
	rel = f"{PREFAB_DIR}/{name}.prefab"
	mine = {"__type": "Survival.MineableRock", "__guid": guid(rel, "mineable"), "__enabled": True, "Flags": 0}
	components = [mine]
	if whole_model:
		whole = renderer_json(rel + "/whole", whole_model)
		components.append(whole)
	mine.update({
		"HitsPerSection": t["HitsPerSection"], "RequireMineTool": True, "PersistBreaks": family in ("spire", "spirelet"),
		"GroundedSections": grounded, "SectionLinks": links,
		"StoneResourceId": "resource_stone", "StoneMin": t["StoneMin"], "StoneMax": t["StoneMax"],
		"CollapseStoneMin": t["CollapseStoneMin"], "CollapseStoneMax": t["CollapseStoneMax"],
		"PieceModels": piece_models, "BitModels": [] if family == "break" else BITS_MODELS,
		"ChipModels": [f"{DROP_DIR[0]}/{DROP_DIR[1]}{i}_{DROP_VERSION}.vmdl" for i in range(1, len(DROPS) + 1)],
		"BitsPerSection": t["BitsPerSection"], "BitScale": t["BitScale"], "DebrisLifetimeSeconds": t["DebrisLifetimeSeconds"],
		"DebrisScatterMeters": t["DebrisScatterMeters"], "LogMining": False,
	})
	children = []
	if family == "break":
		section_models = [f"{ROCK_DIR}/{name}.vmdl"]
	section_tags = "rock_section" + ("," + t["tags"] if t["tags"] else "")
	for k, model in enumerate(section_models):
		key = f"{rel}/section{k}"
		section_renderer = renderer_json(key, model)
		section_renderer["__enabled"] = not whole_model
		children.append({
			"__guid": guid(key), "__version": 2, "Flags": 0, "Name": f"section{k}", "Position": "0,0,0",
			"Rotation": "0,0,0,1", "Scale": "1,1,1", "Tags": section_tags, "Enabled": True, "NetworkMode": 2,
			"NetworkFlags": 0, "NetworkOrphaned": 0, "NetworkTransmit": True, "OwnerTransfer": 1,
			"Components": [section_renderer, collider_json(key, model)], "Children": [],
		})
	root = {
		"__guid": guid(rel), "__version": 2, "Flags": 0, "Name": name, "Position": "0,0,0", "Rotation": "0,0,0,1",
		"Scale": "1,1,1", "Tags": t["tags"], "Enabled": True, "NetworkMode": 2, "NetworkFlags": 0, "NetworkOrphaned": 0,
		"NetworkTransmit": True, "OwnerTransfer": 1, "Components": components, "Children": children,
		"__properties": {"NetworkInterpolation": True, "TimeScale": 1, "WantsSystemScene": True, "Metadata": {}},
		"__variables": [],
	}
	doc = {"RootObject": root, "ResourceVersion": 2, "ShowInMenu": False, "MenuPath": None, "MenuIcon": None,
		   "DontBreakAsTemplate": False, "__references": [], "__version": 2}
	path = os.path.join(ASSETS, rel.replace("/", os.sep))
	os.makedirs(os.path.dirname(path), exist_ok=True)
	with open(path, "w", encoding="utf-8", newline="\n") as f:
		json.dump(doc, f, indent=2)


# --------------------------------------------------------------------------------------------------------------- build

def make_material():
	mat = bpy.data.materials.new("rock_gunmetal")
	mat.use_nodes = True
	bsdf = mat.node_tree.nodes.get("Principled BSDF")
	img = bpy.data.images.load(TEXTURE)
	tex = mat.node_tree.nodes.new("ShaderNodeTexImage")
	tex.image = img
	tex.interpolation = 'Closest'
	mat.node_tree.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
	bsdf.inputs["Roughness"].default_value = 0.9
	return mat


DROPS = [  # (a) the stone pickup / world drop: grey ovals, full extents in metres (~3x life size so they read in the grass)
	(101, (0.44, 0.33, 0.22)),
	(102, (0.38, 0.31, 0.24)),
	(103, (0.50, 0.30, 0.21)),
	(104, (0.36, 0.33, 0.20)),
]

BREAKS = [  # (c) breakable rocks
	(201, (1.3, 1.0, 0.8)),
	(202, (1.0, 0.85, 0.9)),
	(203, (1.5, 1.1, 0.65)),
	(204, (0.95, 0.8, 0.75)),
]

SPIRE_CHUNKS = 10
SPIRES = [  # (d) seed + shape (spire() knobs); ~10 wedge chunks each. The scatter doubles their width (ThicknessMul 2).
	(301, {}),  # 1-3: the first needles, 33 m
	(302, {}),
	(303, {}),
	(304, dict(height=41.0, base=0.85, top=0.6, lean=0.7, wander=0.6)),   # 4: tall thin needle
	(305, dict(height=26.0, base=1.0, top=1.7, lean=0.5, squash=0.9)),    # 5: stout tower with a blunt head
	(306, dict(height=35.0, base=1.15, top=1.1, squash=0.52, lean=0.8)),  # 6: flat fin, a blade edge-on
	(307, dict(height=30.0, base=1.05, top=0.8, lean=2.3, wander=2.2)),   # 7: hooked, the tip well off the foot
]

SPIRELET_VERSION = "v1"
SPIRELET_CHUNKS = 5
SPIRELETS = [  # the small spires round a big one (Mark 2026-12-01: "clusters of spires, with some being much smaller")
	(351, dict(height=9.0, rings=10, size=0.42, sink=1.2, top=1.1)),
	(352, dict(height=12.0, rings=12, size=0.46, sink=1.4, lean=1.4)),
	(353, dict(height=15.0, rings=14, size=0.5, sink=1.6, top=0.8, squash=0.6)),
	(354, dict(height=8.0, rings=10, size=0.55, sink=1.2, base=1.1, top=1.5, lean=0.5)),
]

BOULDERS = [  # (e) ~3 m, sectioned
	(401, (3.2, 2.8, 2.3), 5),
	(402, (2.9, 3.0, 2.0), 4),
	(403, (3.4, 2.6, 2.6), 6),
]

BITS = [  # the bits a section bursts into
	(501, (0.8, 0.6, 0.5)),
	(502, (0.6, 0.5, 0.45)),
	(503, (1.0, 0.65, 0.55)),
	(504, (0.5, 0.45, 0.35)),
	(505, (0.75, 0.7, 0.45)),
]


def build_drops(mat, cam, ground, report):
	folder, stem = DROP_DIR
	for i, (seed, size) in enumerate(DROPS, 1):
		name = f"{stem}{i}_{DROP_VERSION}"
		# an oval river stone: barely warped, no cleavage planes, a light facet pass so it stays low-poly but reads round
		obj = blob(name, seed, size, subdiv=2, warp=0.3, rough=0.07, taper=0.06, shear=0.04, faces=64, cleave=0, dissolve=3.0)
		lo, hi = bounds(obj)
		c = Vector(((lo[0] + hi[0]) / 2, (lo[1] + hi[1]) / 2, (lo[2] + hi[2]) / 2))
		obj.data.transform(Matrix.Translation(-c))  # centred: the drop's sphere collider sits at its origin
		finish(obj, mat)
		fbx = f"{folder}/{name}.fbx"
		export_fbx([obj], fbx)
		write_vmdl(f"{folder}/{name}.vmdl", fbx, [name], True, "(a) resource_stone pickup and world drop")
		lo, hi = bounds(obj)
		report.append(f"{name}: {tris(obj)} tris, {hi[0]-lo[0]:.2f} x {hi[1]-lo[1]:.2f} x {hi[2]-lo[2]:.2f} m")
		render([obj], os.path.join(RENDER_DIR, f"{name}.png"), cam, ground, ground_z=lo[2])


def build_breaks(mat, cam, ground, report):
	for i, (seed, size) in enumerate(BREAKS, 1):
		name = f"rock_break{i}_{VERSION}"
		whole = blob(name, seed, size, subdiv=3, warp=1.0, rough=0.28, taper=0.18, bottom=(0.06, 0.1), faces=110, cleave=3, dissolve=7.0)
		rnd = random.Random(seed + 7)
		lo, hi = bounds(whole)
		seeds = []
		while len(seeds) < 7:
			p = Vector((rnd.uniform(lo[0], hi[0]) * 0.8, rnd.uniform(lo[1], hi[1]) * 0.8, rnd.uniform(lo[2] + 0.1, hi[2] * 0.9)))
			if all((p - s).length > min(size) * 0.28 for s in seeds):
				seeds.append(p)
		pieces = [p for p, _ in voronoi_pieces(whole, seeds, f"{name}_p") if p is not None]
		for k, p in enumerate(pieces):
			p.name = f"{name}_p{k}"
			p.data.name = p.name
			finish(p, mat)
		levels = lods(whole)
		for o in levels:
			finish(o, mat)
		fbx = f"{ROCK_DIR}/{name}.fbx"
		export_fbx(levels + pieces, fbx)
		write_vmdl(f"{ROCK_DIR}/{name}.vmdl", fbx, [o.name for o in levels], False, "(c) breakable rock, bursts into raw stone")
		for p in pieces:
			write_vmdl(f"{ROCK_DIR}/{p.name}.vmdl", fbx, [p.name], True, f"(c) {name} burst piece")
		lo, hi = bounds(levels[0])
		report.append(f"{name}: lod tris {[tris(o) for o in levels]}, {hi[0]-lo[0]:.2f} x {hi[1]-lo[1]:.2f} x {hi[2]-lo[2]:.2f} m, {len(pieces)} pieces {[tris(p) for p in pieces]}")
		write_prefab(name, "break", [], [0], [], [f"{ROCK_DIR}/{p.name}.vmdl" for p in pieces])
		render([levels[0]], os.path.join(RENDER_DIR, f"{name}.png"), cam, ground)
		explode(pieces, Vector((0, 0, (lo[2] + hi[2]) * 0.5)), 0.35)
		render(pieces, os.path.join(RENDER_DIR, f"{name}_pieces.png"), cam, ground)
		explode(pieces, None, 0)
		for o in levels[1:]:
			o.hide_render = True


def explode(objs, centre, amount):
	for o in objs:
		if centre is None:
			o.location = (0, 0, 0)
			continue
		lo, hi = bounds(o)
		c = Vector(((lo[0] + hi[0]) / 2, (lo[1] + hi[1]) / 2, (lo[2] + hi[2]) / 2))
		d = c - centre
		o.location = d.normalized() * amount * max(1.0, d.length) if d.length > 1e-4 else Vector()


def section_graph(sections, cuts, min_dot=0.999, max_dist=2e-3):
	"""Grounded = reaches below 0.15 m. "a-b" = a RESTS ON b: they share at least 0.05 m^2 of a cut plane whose normal
	from a toward b points down (b is under a; side-by-side contact is not support - Mark: nothing under it). A section
	left with no support at all (only side contacts) keeps its side contacts as support, so nothing falls on the first hit."""
	n = len(sections)
	grounded = [k for k, s in enumerate(sections) if s is not None and bounds(s)[0][2] < 0.15]
	rests = {k: [] for k in range(n)}
	sides = {k: [] for k in range(n)}
	for (a, b), (co, no) in cuts.items():
		if a >= n or b >= n or sections[a] is None or sections[b] is None:
			continue
		if face_area_on_plane(sections[a], co, no, min_dot, max_dist) <= 0.05:
			continue
		(rests if no.z < -0.2 else sides)[a].append(b)
	for k in range(n):
		if k not in grounded and not rests[k]:
			print(f"[mineable] note: section {k} only touches its neighbours side-on {sides[k]}; they count as support")
			rests[k] = sides[k]
	links = [f"{a}-{b}" for a in range(n) for b in sorted(rests[a])]
	return grounded, links


def build_spires(mat, cam, ground, report):
	"""v3 (Mark 2026-11-24: "theyre like bands around the inside, they need to be like triangular in shape ... if i hit a
	certain face it should take away that face ... 10 per spire give or take"): SPIRE_CHUNKS Voronoi cells whose seeds
	zig-zag up the needle, each a third of a turn round the axis from the one under it (120 +- 15 degrees) out near the skin. The
	cell walls between neighbours run diagonally through the stone, so every chunk is a wedge that owns a patch of the
	outer faces; a chunk rests on the ones its down-facing walls touch (section_graph), the bottom ones on the ground."""
	rows = [(f"rock_spire{i}_{SPIRE_VERSION}", seed, shape, SPIRE_CHUNKS, "spire") for i, (seed, shape) in enumerate(SPIRES, 1)]
	rows += [(f"rock_spirelet{i}_{SPIRELET_VERSION}", seed, shape, SPIRELET_CHUNKS, "spirelet") for i, (seed, shape) in enumerate(SPIRELETS, 1)]
	for name, seed, shape, chunks, family in rows:
		whole = spire(name + "_whole", seed, **shape)
		pretriangulate(whole)
		rnd = random.Random(seed + 11)
		verts = [whole.matrix_world @ v.co for v in whole.data.vertices]
		top = max(v.z for v in verts)

		band = (top - 1.0) / chunks
		reach = min(2.5, band)

		def ring_at(z):
			"""Middle and mean radius of the needle around height z (its own vertices within 2.5 m, less on a small spire)."""
			near = [v for v in verts if abs(v.z - z) < reach] or verts
			c = sum((Vector((v.x, v.y, 0.0)) for v in near), Vector()) / len(near)
			r = sum((Vector((v.x, v.y, 0.0)) - c).length for v in near) / len(near)
			return c, r

		seeds = []
		yaw = rnd.uniform(0.0, math.tau)
		for k in range(chunks):
			z = (k + 0.5) / chunks * (top - 1.0) + rnd.uniform(-0.6, 0.6) * min(1.0, band / 3.0)
			c, r = ring_at(z)
			yaw += math.radians(120.0 + rnd.uniform(-15.0, 15.0))  # a third of a turn on: the walls run diagonal from every side, chunks are wedges
			out = r * rnd.uniform(0.85, 0.95)
			seeds.append(Vector((c.x + math.cos(yaw) * out, c.y + math.sin(yaw) * out, z)))
		sections = []
		cuts = {}
		for a, sa in enumerate(seeds):
			clip = []
			for b, sb in enumerate(seeds):
				if a != b:
					n = (sb - sa).normalized()
					co = (sa + sb) * 0.5
					clip.append((co, n))
					cuts[(a, b)] = (co, n)
			sections.append(intersect(whole, convex_cell(clip), f"{name}_s{a}"))
		if any(s is None for s in sections):
			raise RuntimeError(f"{name}: an empty chunk - move the seeds")
		# the long diagonal walls come out of the boolean a hair off their plane: match them a little looser
		grounded, links = section_graph(sections, cuts, min_dot=0.995, max_dist=0.02)
		lonely = [k for k in range(len(sections)) if k not in grounded and not any(l.startswith(f"{k}-") for l in links)]
		if lonely:
			raise RuntimeError(f"{name}: chunks {lonely} rest on nothing")
		# One keystone (Mark 2026-11-24: "some of them should make the whole thing topple down, others can just remove that
		# chunk and it should still remain standing"): the biggest ground chunk is the only foundation, the other ground
		# chunks lean on it. Break the keystone and the whole spire comes down; any other chunk takes only itself and
		# whatever rested on it alone (a few mid chunks still drop the top).
		def footprint(k):
			lo, hi = bounds(sections[k])
			return (hi[0] - lo[0]) * (hi[1] - lo[1])
		keystone = max(grounded, key=footprint)
		for k in grounded:
			if k != keystone and f"{k}-{keystone}" not in links:
				links.append(f"{k}-{keystone}")
		grounded = [keystone]
		write_sections(name, whole, sections, grounded, links, mat, cam, ground, report, 1.6, family)


def build_boulders(mat, cam, ground, report):
	for i, (seed, size, count) in enumerate(BOULDERS, 1):
		name = f"rock_boulder{i}_{VERSION}"
		whole = blob(name + "_whole", seed, size, subdiv=4, warp=1.0, rough=0.26, taper=0.2, bottom=(0.15, 0.25), faces=170, cleave=3, dissolve=6.0)
		pretriangulate(whole)
		rnd = random.Random(seed + 13)
		lo, hi = bounds(whole)
		h = hi[2]
		low = max(2, count - 2) if count > 4 else 3
		seeds = []
		for k in range(low):  # a ring of footing chunks
			a = (k / low) * math.tau + rnd.uniform(-0.3, 0.3)
			seeds.append(Vector((math.cos(a) * size[0] * 0.26, math.sin(a) * size[1] * 0.26, h * rnd.uniform(0.18, 0.3))))
		for k in range(count - low):  # capstones resting across them
			a = rnd.uniform(0, math.tau)
			seeds.append(Vector((math.cos(a) * size[0] * 0.12, math.sin(a) * size[1] * 0.12, h * rnd.uniform(0.68, 0.82))))
		sections = []
		cuts = {}
		for a, s in enumerate(seeds):
			clip = []
			for b, o in enumerate(seeds):
				if a != b:
					n = (o - s).normalized()
					co = (s + o) * 0.5
					clip.append((co, n))
					cuts[(a, b)] = (co, n)
			sections.append(intersect(whole, convex_cell(clip), f"{name}_s{a}"))
		grounded, links = section_graph(sections, cuts)
		write_sections(name, whole, sections, grounded, links, mat, cam, ground, report, 0.5, "boulder")


def write_sections(name, whole, sections, grounded, links, mat, cam, ground, report, explode_amount, family):
	# the whole skin: the uncut rock under the rock's own name, lod0-3 like a section
	whole.name = name
	whole.data.name = name
	skin = skin_lods(whole)
	for o in skin:
		finish(o, mat)
		o.hide_render = True
	keep = [s for s in sections if s is not None]
	if len(keep) != len(sections):
		print(f"[mineable] WARNING {name}: {len(sections) - len(keep)} empty sections")
	allobjs = []
	lod0 = []
	for k, s in enumerate(keep):
		levels = lods(s)
		for o in levels:
			finish(o, mat)
		allobjs += levels
		lod0.append(levels[0])
		for o in levels[1:]:
			o.hide_render = True
	fbx = f"{ROCK_DIR}/{name}.fbx"
	export_fbx(skin + allobjs, fbx)
	for k in range(len(keep)):
		write_vmdl(f"{ROCK_DIR}/{name}_s{k}.vmdl", fbx, [f"{name}_s{k}_lod{j}" for j in range(4)], False, f"{name} section {k}")
	write_vmdl(f"{ROCK_DIR}/{name}.vmdl", fbx, [o.name for o in skin], False, f"{name} whole skin (drawn while no section is broken)", physics=False)
	write_far_vmdl(f"{ROCK_DIR}/{name}_far.vmdl", fbx, [skin[3].name], f"{name} far model (the whole skin's lod3)")
	lo = Vector((min(bounds(o)[0][0] for o in lod0), min(bounds(o)[0][1] for o in lod0), min(bounds(o)[0][2] for o in lod0)))
	hi = Vector((max(bounds(o)[1][0] for o in lod0), max(bounds(o)[1][1] for o in lod0), max(bounds(o)[1][2] for o in lod0)))
	report.append(f"{name}: {len(keep)} sections, lod0 tris {[tris(o) for o in lod0]} = {sum(tris(o) for o in lod0)}, whole skin lod tris {[tris(o) for o in skin]}, {hi.x-lo.x:.1f} x {hi.y-lo.y:.1f} x {hi.z-lo.z:.1f} m, grounded {grounded}, links {links}")
	write_prefab(name, family, [f"{ROCK_DIR}/{name}_s{k}.vmdl" for k in range(len(keep))], grounded, links, [], whole_model=f"{ROCK_DIR}/{name}.vmdl")
	render(lod0, os.path.join(RENDER_DIR, f"{name}.png"), cam, ground)
	# the whole skin at lod0 and lod3 side by side: the far model must keep the silhouette
	skin[0].hide_render = False
	skin[3].hide_render = False
	skin[3].location = ((hi.x - lo.x) * 1.3, 0, 0)
	render([skin[0], skin[3]], os.path.join(RENDER_DIR, f"{name}_lods.png"), cam, ground)
	skin[3].location = (0, 0, 0)
	skin[0].hide_render = True
	skin[3].hide_render = True
	centre = Vector(((lo.x + hi.x) / 2, (lo.y + hi.y) / 2, 0.0))
	for o in lod0:  # exploded: each section pushed off the axis (spire: up the stack)
		b0, b1 = bounds(o)
		c = Vector(((b0[0] + b1[0]) / 2, (b0[1] + b1[1]) / 2, (b0[2] + b1[2]) / 2))
		if explode_amount > 1.0:
			o.location = Vector((0, 0, c.z * 0.18 * explode_amount))
		else:
			d = (c - centre)
			o.location = d.normalized() * explode_amount * 1.6 if d.length > 1e-4 else Vector()
	render(lod0, os.path.join(RENDER_DIR, f"{name}_sections.png"), cam, ground)
	for o in lod0:
		o.location = (0, 0, 0)
		o.hide_render = True


def build_bits(mat, cam, ground, report):
	objs = []
	for i, (seed, size) in enumerate(BITS, 1):
		name = f"rock_bit{i}_{VERSION}"
		obj = hull(name, seed, size, points=11 + i, faces=30)
		finish(obj, mat)
		objs.append(obj)
		lo, hi = bounds(obj)
		report.append(f"{name}: {tris(obj)} tris, {hi[0]-lo[0]:.2f} x {hi[1]-lo[1]:.2f} x {hi[2]-lo[2]:.2f} m")
	fbx = f"{ROCK_DIR}/rock_bits_{VERSION}.fbx"
	export_fbx(objs, fbx)
	for o in objs:
		write_vmdl(f"{ROCK_DIR}/{o.name}.vmdl", fbx, [o.name], True, "stone bit a mined section bursts into")
	for k, o in enumerate(objs):
		o.location = (k * 0.8 - 1.6, 0, -bounds(o)[0][2])
	render(objs, os.path.join(RENDER_DIR, f"rock_bits_{VERSION}.png"), cam, ground, elev=28, yaw=80)
	for o in objs:
		o.hide_render = True


def main():
	only = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
	bpy.ops.wm.read_factory_settings(use_empty=True)
	bpy.context.scene.unit_settings.system = 'METRIC'
	bpy.context.scene.unit_settings.scale_length = 1.0
	os.makedirs(RENDER_DIR, exist_ok=True)
	mat = make_material()
	cam, ground = setup_render()
	report = []

	def want(k):
		return not only or k in only

	if want("drop"):
		build_drops(mat, cam, ground, report)
	if want("break"):
		build_breaks(mat, cam, ground, report)
	if want("spire"):
		build_spires(mat, cam, ground, report)
	if want("boulder"):
		build_boulders(mat, cam, ground, report)
	if want("bit"):
		build_bits(mat, cam, ground, report)
	print("[mineable] ---")
	for line in report:
		print("[mineable]", line)


main()
