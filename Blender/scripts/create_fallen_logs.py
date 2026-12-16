"""Fallen, rotted, mossy logs for Clover Hills (Mark 2026-12-02: "We need to add some fallen/rotted trees to clover hills.
Should be kinda mossy looking, same color as our grass so it doesnt stick out like a sore thumb. These should not be physics
objects and if the ground underneath them is destroyed they just turn into raw wood, so no matter what theyre not physics
objects.")

    "C:/Program Files/Blender Foundation/Blender 5.1/blender.exe" -b --python Blender/scripts/create_fallen_logs.py
    (optional after `--`: variant numbers to build only those, e.g. `-- 2`; `-- tex` rebuilds only the textures)

| file (Assets/models/environment/cloverHills/trees/fallenLogs/) | size            | what it is                                    |
|-----------------------------------------------------------------|-----------------|-----------------------------------------------|
| fallen_log1_v1                                                  | 7.4 m, r 0.46   | whole trunk: rotted root flare + root stubs, branch stubs, broken top |
| fallen_log2_v1                                                  | 6.9 m, r 0.40   | snapped in two where it hit: two lengths, the short one kinked aside |
| fallen_log3_v1                                                  | 5.2 m, r 0.52   | hollow log: rotted out 2.2 m deep at its open end                     |

Real size (Blender metres -> FBX -> vmdl import_scale 0.4 = the project's 40 u/m). Each log lies along Blender X, origin
under the middle of the trunk at the bottom of the bark, so the scatter's sink puts it half into the ground; the root flare
and root stubs reach under z = 0 and are buried.

Four materials (pixel_lit, point filtered, faceted), the png beside each vmat in the model folder (the FBX material name
picks the sibling vmat, as for the elms):
  fallenlog_bark_v1  256 px / 2 m  the v76 elm bark, weathered: greyer and darker, same sparse crack net
  fallenlog_moss_v1  256 px / 2 m  moss cushions in the Clover grass colours (grass_blade.vmat Base -> Tip, the clover tile)
  fallenlog_end_v1   128 px        rotted end grain: the elm end grain darkened, with a soft punky core
  fallenlog_rot_v1   128 px / 1 m  rotted fibre: breaks, splinters, the hollow's inside
Moss: every bark face that faces up (normal z over a noise-varied threshold) becomes moss and is pushed out 3-5 cm as one
cushion, so the moss reads as a layer on the log rather than paint, and its facets follow the log's.

Four-sided faces only (Mark 2026-12-16: "can you also make it so the downed logs with moss have square angular modeling and
not triangular? It's like our model rule lol" - Tools/item_models/MODEL_RULES.md): the trunk is 12-sided rings of quads whose
bulge is per column (so the panels stay near flat), the moss is picked per quad (its edge steps along the bark's square
facets) and extruded as quads, every end - cut, snapped, hollow back, stub tip - is closed with a grid of quads
(`grid_cap`, never a fan to a centre), the snapped ends break in square blocks two columns wide, and the branch stubs are
four-sided. LOD0 is exported as quads with one normal per face and the vmats light by those normals (PixelFlatShading 0), so
no triangle diagonal shows. LOD1-3 (100 m on) are still triangulated / decimated, as before; physics is still lod2.

LODs 100 / 200 / 300 m (switch_threshold 400 / 800 / 1200): lod1 the 9 degree planar dissolve, lod2 / lod3 collapse
decimations to 55 % / 28 %. Physics: a static mesh from lod2 (the prefab's ModelCollider is Static - never a physics object).
Prefabs (prefabs/environment/cloverHills/trees/fallenLogs/): renderer + static collider + DamageReceiver + ChopableTree (axe:
no felling, breaks into wood, gone persists) + FallenLog (the ground under it dug away -> raw wood). Guids are uuid5 of the
path, so a re-run rewrites the same prefab. Renders of every variant go to RENDER_DIR.
"""
import bpy
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import blend_beside  # every FBX gets an editable .blend of the same name beside it
import bmesh
import json
import math
import random
import uuid
import numpy as np
from mathutils import Vector, Matrix, noise

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
ASSETS = os.path.join(ROOT, "Assets")
VERSION = "v1"
MODEL_REL = "models/environment/cloverHills/trees/fallenLogs"
PREFAB_REL = "prefabs/environment/cloverHills/trees/fallenLogs"
MODEL_DIR = os.path.join(ASSETS, MODEL_REL.replace("/", os.sep))
ELM_DIR = os.path.join(ASSETS, "models", "environment", "cloverHills", "trees", "elm")
RENDER_DIR = os.environ.get("LOG_RENDER_DIR", os.path.join(ROOT, "Blender", "renders", "fallen_logs"))

BARK = f"fallenlog_bark_{VERSION}"
MOSS = f"fallenlog_moss_{VERSION}"
END = f"fallenlog_end_{VERSION}"
ROT = f"fallenlog_rot_{VERSION}"
BARK_TILE_M = 2.0
MOSS_TILE_M = 2.0
ROT_TILE_M = 1.0

LOD_THRESHOLDS = (0.0, 400.0, 800.0, 1200.0)
LOD_COLLAPSE = (None, None, 0.55, 0.28)

# Clover grass, sRGB (grass_blade.vmat Base 0.018/0.045/0.010 -> 36,60,25; Tip 0.050/0.100/0.020 -> 63,89,39; the clover
# ground tile averages 60,75,38). Six tones from shadowed cushion edge to lit top, centred on the blades' mid colour.
MOSS_RAMP = [(30, 49, 21), (39, 60, 26), (48, 71, 31), (57, 81, 35), (66, 90, 40), (77, 99, 45)]
ROT_RAMP = [(46, 36, 28), (58, 46, 36), (70, 56, 43), (84, 68, 52), (98, 80, 62)]

# Chop tuning on the prefab (ChopableTree): an elm log half is 12 HP / 8-10 wood; a rotted log is softer and smaller.
CHOP_HP = 20
WOOD_MIN, WOOD_MAX = 4, 6


# ------------------------------------------------------------------------------------------------------------ textures

def load_rgb(path):
	img = bpy.data.images.load(path)
	w, h = img.size
	px = np.array(img.pixels[:], dtype=np.float32).reshape(h, w, 4)[::-1, :, :3] * 255.0
	bpy.data.images.remove(img)
	return px


def save_rgb(path, rgb):
	h, w, _ = rgb.shape
	img = bpy.data.images.new(os.path.basename(path), w, h, alpha=False)
	rgba = np.ones((h, w, 4), dtype=np.float32)
	rgba[:, :, :3] = np.clip(rgb, 0, 255) / 255.0
	img.pixels = rgba[::-1].reshape(-1).tolist()
	img.filepath_raw = path
	img.file_format = 'PNG'
	img.save()
	bpy.data.images.remove(img)


def tile_value_noise(size, cells, rng):
	"""Tileable smooth value noise in 0..1 (bicubic-ish interpolation of a wrapped random grid)."""
	g = rng.random((cells, cells))
	t = np.arange(size) * cells / size
	i0 = np.floor(t).astype(int)
	f = t - i0
	f = f * f * (3 - 2 * f)
	i1 = (i0 + 1) % cells
	a = g[np.ix_(i0, i0)]
	b = g[np.ix_(i0, i1)]
	c = g[np.ix_(i1, i0)]
	d = g[np.ix_(i1, i1)]
	fy = f[:, None]
	fx = f[None, :]
	return (a * (1 - fx) + b * fx) * (1 - fy) + (c * (1 - fx) + d * fx) * fy


def ramp_pick(ramp, v):
	ramp = np.array(ramp, dtype=np.float32)
	idx = np.clip((v * len(ramp)).astype(int), 0, len(ramp) - 1)
	return ramp[idx]


def make_textures():
	os.makedirs(MODEL_DIR, exist_ok=True)
	rng = np.random.default_rng(3011)

	# bark: the accepted elm bark (sparse connected crack net, 3-4 grey-brown tones) weathered greyer and darker
	bark = load_rgb(os.path.join(ELM_DIR, "elm_bark_v76.png"))
	lum = bark.mean(axis=2, keepdims=True)
	bark = (bark * 0.8 + lum * 0.2) * 0.66
	save_rgb(os.path.join(MODEL_DIR, BARK + ".png"), bark)

	# moss: cushions (sum of wrapped bumps round scattered seeds) over slow value noise, fine grain on top, six tones
	n = 256
	yy, xx = np.mgrid[0:n, 0:n].astype(np.float32)
	cush = np.zeros((n, n), dtype=np.float32)
	for _ in range(70):
		cx, cy = rng.random(2) * n
		r = rng.uniform(9, 22)
		dx = np.abs(xx - cx); dx = np.minimum(dx, n - dx)
		dy = np.abs(yy - cy); dy = np.minimum(dy, n - dy)
		d = np.sqrt(dx * dx + dy * dy) / r
		cush = np.maximum(cush, np.clip(1 - d * d, 0, 1) * rng.uniform(0.7, 1.0))
	slow = tile_value_noise(n, 8, rng)
	grain = tile_value_noise(n, 64, rng)
	v = 0.15 + cush * 0.55 + (slow - 0.5) * 0.35 + (grain - 0.5) * 0.3
	moss = ramp_pick(MOSS_RAMP, np.clip(v, 0, 0.999))
	moss += (rng.random((n, n, 1)) - 0.5) * 6.0   # one-texel grain so no tone is flat
	save_rgb(os.path.join(MODEL_DIR, MOSS + ".png"), moss)

	# end grain: the elm end grain darkened, a soft punky core where the heart rotted
	end = load_rgb(os.path.join(ELM_DIR, "elm_endgrain_v76.png"))
	lum = end.mean(axis=2, keepdims=True)
	end = (end * 0.7 + lum * 0.3) * 0.62
	m = end.shape[0]
	yy, xx = np.mgrid[0:m, 0:m].astype(np.float32)
	d = np.sqrt((xx - m / 2 + 0.5) ** 2 + (yy - m / 2 + 0.5) ** 2) / (m / 2)
	core = np.clip(1.0 - d / 0.38, 0, 1)[:, :, None]
	core_noise = tile_value_noise(m, 16, rng)[:, :, None]
	end = end * (1 - core * 0.45) + np.array(ROT_RAMP[1], dtype=np.float32) * core * 0.45 * (0.7 + core_noise * 0.6)
	save_rgb(os.path.join(MODEL_DIR, END + ".png"), end)

	# rot: long fibres along V (the log's length), each column its own tone, broken into runs
	m = 128
	rot = np.zeros((m, m), dtype=np.float32)
	col = rng.random(m)
	col = (col + np.roll(col, 1) * 0.5) / 1.5
	for x in range(m):
		run = 0
		tone = col[x]
		for y in range(m):
			if run <= 0:
				run = rng.integers(6, 30)
				tone = np.clip(col[x] + rng.normal(0, 0.12), 0, 0.999)
			rot[y, x] = tone
			run -= 1
	slow = tile_value_noise(m, 4, rng)
	rot = np.clip(rot * 0.75 + slow * 0.25, 0, 0.999)
	rgb = ramp_pick(ROT_RAMP, rot) + (rng.random((m, m, 1)) - 0.5) * 5.0
	save_rgb(os.path.join(MODEL_DIR, ROT + ".png"), rgb)

	for name, rough in ((BARK, 0.95), (MOSS, 1.0), (END, 0.9), (ROT, 0.95)):
		with open(os.path.join(MODEL_DIR, name + ".vmat"), "w", encoding="utf-8", newline="\n") as f:
			f.write(f"""// Fallen log material - Blender/scripts/create_fallen_logs.py (point filtered, faceted: lit by the model's one normal per
// four-sided face, PixelFlatShading 0 - the flat mode would light each triangle and show the quads' diagonals)
Layer0
{{
	shader "shaders/pixel_lit.shader"

	PixelRoughness "{rough:.3f}"
	PixelFlatShading "0.000"
	PixelTexCoordScale "[1.000 1.000]"
	TextureColor "{MODEL_REL}/{name}.png"
}}
""")


def make_materials():
	mats = {}
	for name in (BARK, MOSS, END, ROT):
		mat = bpy.data.materials.new(name)
		mat.use_nodes = True
		bsdf = mat.node_tree.nodes.get("Principled BSDF")
		tex = mat.node_tree.nodes.new("ShaderNodeTexImage")
		tex.image = bpy.data.images.load(os.path.join(MODEL_DIR, name + ".png"))
		tex.interpolation = 'Closest'
		mat.node_tree.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
		bsdf.inputs["Roughness"].default_value = 0.95
		mats[name] = mat
	return mats


# ------------------------------------------------------------------------------------------------------------ geometry

MAT_INDEX = {BARK: 0, MOSS: 1, END: 2, ROT: 3}


class Builder:
	"""One bmesh collecting every part of a log; faces carry a material index and their UVs as they are made."""

	def __init__(self, seed):
		self.bm = bmesh.new()
		self.uv = self.bm.loops.layers.uv.new("UVMap")
		self.rng = random.Random(seed)
		self.seed = seed

	def face(self, verts, mat, uvs=None):
		try:
			f = self.bm.faces.new(verts)
		except ValueError:
			return None
		f.material_index = MAT_INDEX[mat]
		if uvs is not None:
			for loop, uv in zip(f.loops, uvs):
				loop[self.uv].uv = uv
		return f

	def tube(self, rings, sides, bark_tile=BARK_TILE_M):
		"""rings = [(centre Vector, axis Vector, radius, squash z, jitter seed)] -> ring vertex lists, bark UVs (cylindrical,
		seam along the bottom). Returns the ring vertex lists."""
		out = []
		length = 0.0
		prev = None
		vcoord = []
		for (c, axis, r, squash, js) in rings:
			if prev is not None:
				length += (c - prev).length
			prev = c
			vcoord.append(length)
			axis = axis.normalized()
			side = Vector((0, 0, 1)).cross(axis).normalized()
			up = axis.cross(side).normalized()
			ring = []
			# one bulge per column for every ring, times one wobble per ring: each four-sided panel stays near flat
			# (Mark 2026-12-16: square angular panels, not triangles); the old per-corner noise twisted every quad
			ring_k = 1.0 + noise.noise(Vector((js * 3.1, 0.5, 0.5))) * 0.06
			for j in range(sides):
				a = -math.pi / 2 + 2 * math.pi * j / sides
				k = ring_k * (1.0 + noise.noise(Vector((self.seed * 0.173, j * 0.9, 2.5))) * 0.14)
				p = c + side * math.cos(a) * r * k + up * math.sin(a) * r * k * squash
				ring.append(self.bm.verts.new(p))
			out.append((ring, r))
		for i in range(len(out) - 1):
			ra, rad_a = out[i]
			rb, rad_b = out[i + 1]
			for j in range(sides):
				j1 = (j + 1) % sides
				ua0 = j / sides * 2 * math.pi * rad_a / bark_tile
				ua1 = (j + 1) / sides * 2 * math.pi * rad_a / bark_tile
				ub0 = j / sides * 2 * math.pi * rad_b / bark_tile
				ub1 = (j + 1) / sides * 2 * math.pi * rad_b / bark_tile
				va = vcoord[i] / bark_tile
				vb = vcoord[i + 1] / bark_tile
				self.face([ra[j], ra[j1], rb[j1], rb[j]], BARK, [(ua0, va), (ua1, va), (ub1, vb), (ub0, vb)])
		return [r for r, _ in out]

	def grid_cap(self, ring, centre, axis, dome, mat, uv=None):
		"""Close a ring of 4k corners with a k x k grid of four-sided faces (Tools/item_models/quadkit.grid_cap in bmesh):
		the corners k apart are the grid's corners, the inside is a Coons patch of the ring, raised by `dome` (m) along
		`axis` at the middle. Never a fan to a centre point (MODEL_RULES.md rule 4). uv(point) -> (u, v), optional."""
		n = len(ring)
		assert n % 4 == 0, f"grid_cap needs 4k corners, got {n}"
		k = n // 4
		B = {}
		for i in range(k + 1): B[(i, 0)] = ring[i % n]
		for j in range(k + 1): B[(k, j)] = ring[(k + j) % n]
		for i in range(k + 1): B[(k - i, k)] = ring[(2 * k + i) % n]
		for j in range(k + 1): B[(0, k - j)] = ring[(3 * k + j) % n]
		c00, c10, c11, c01 = (B[q].co for q in ((0, 0), (k, 0), (k, k), (0, k)))
		axis = axis.normalized()
		P = {}
		for i in range(k + 1):
			for j in range(k + 1):
				if i in (0, k) or j in (0, k):
					P[(i, j)] = B[(i, j)]
					continue
				u, v = i / k, j / k
				p = ((1 - v) * B[(i, 0)].co + v * B[(i, k)].co + (1 - u) * B[(0, j)].co + u * B[(k, j)].co
					 - ((1 - u) * (1 - v) * c00 + u * (1 - v) * c10 + u * v * c11 + (1 - u) * v * c01))
				p = p + axis * dome * (1 - (2 * u - 1) ** 2) * (1 - (2 * v - 1) ** 2)
				P[(i, j)] = self.bm.verts.new(p)
		faces = []
		for i in range(k):
			for j in range(k):
				q = [P[(i, j)], P[(i + 1, j)], P[(i + 1, j + 1)], P[(i, j + 1)]]
				# face the way `axis` points
				nrm = (q[1].co - q[0].co).cross(q[3].co - q[0].co)
				if nrm.dot(axis) < 0:
					q.reverse()
				f = self.face(q, mat, [uv(x.co) for x in q] if uv is not None else None)
				if f is not None:
					faces.append(f)
		return faces

	def end_cap(self, ring, centre, axis, radius, mat=END):
		"""A flat-ish end (a rotted sawless break): a grid of quads over the ring, its middle pushed a little along the
		axis, end-grain UVs centred."""
		axis = axis.normalized()
		side = Vector((0, 0, 1)).cross(axis).normalized()
		up = axis.cross(side).normalized()

		def uv(p):
			d = p - centre
			return (0.5 + d.dot(side) / (radius * 2.3), 0.5 + d.dot(up) / (radius * 2.3))
		self.grid_cap(ring, centre, axis, radius * 0.08, mat, uv)

	def jagged_end(self, ring, centre, axis, radius, depth):
		"""A snapped end, broken square: teeth two columns wide, long and short in turn (each block's top level), then a
		ring inset to half the radius just past the break, closed by a grid of quads (the sunken rotten middle)."""
		axis = axis.normalized()
		n = len(ring)
		blocks = (n + 1) // 2
		reach = [depth * (self.rng.uniform(0.55, 1.0) if b % 2 == 0 else self.rng.uniform(0.1, 0.35)) for b in range(blocks)]
		pull = [self.rng.uniform(0.18, 0.3) for b in range(blocks)]
		teeth = []
		for j in range(n):
			p = ring[j].co
			b = j // 2
			teeth.append(self.bm.verts.new(p + (centre - p) * pull[b] + axis * reach[b]))
		inner = [self.bm.verts.new(centre + (ring[j].co - centre) * 0.45 + axis * depth * 0.05) for j in range(n)]
		for j in range(n):
			j1 = (j + 1) % n
			self.face([ring[j], ring[j1], teeth[j1], teeth[j]], ROT)
			self.face([teeth[j], teeth[j1], inner[j1], inner[j]], ROT)
		self.grid_cap(inner, centre, axis, -depth * 0.04, ROT)

	def cone(self, base, direction, length, radius, sides=4, tip_mat=ROT):
		"""A branch / root stub: a lumpy tapering prism (four- or eight-sided) stuck into the trunk, its broken tip a flat
		grid of quads in rot (no cone point: MODEL_RULES.md rule 4)."""
		d = direction.normalized()
		side = (Vector((0, 0, 1)) if abs(d.z) < 0.9 else Vector((1, 0, 0))).cross(d).normalized()
		up = d.cross(side).normalized()
		inner = []
		outer = []
		phase = self.rng.uniform(0.0, 2 * math.pi)
		narrow = self.rng.uniform(0.6, 0.85)
		for j in range(sides):
			a = phase + 2 * math.pi * j / sides + self.rng.uniform(-0.12, 0.12)
			off = side * math.cos(a) + up * math.sin(a)
			inner.append(self.bm.verts.new(base - d * radius * 1.2 + off * radius))
			outer.append(self.bm.verts.new(base + d * length + off * radius * narrow))
		for j in range(sides):
			j1 = (j + 1) % sides
			self.face([inner[j], inner[j1], outer[j1], outer[j]], BARK)
		self.grid_cap(outer, base + d * length, d, radius * 0.1, tip_mat)
		self.grid_cap(inner, base - d * radius * 1.2, -d, 0.0, BARK)


def axis_curve(length, bend_y, bend_z, seed):
	"""Centre of the trunk at distance x along it: a gentle bow sideways and a sag that follows the ground."""
	def at(x):
		t = x / length
		y = bend_y * math.sin(math.pi * t) + noise.noise(Vector((t * 2.0, seed * 0.37, 1.7))) * 0.06
		z = -bend_z * math.sin(math.pi * t)
		return Vector((x, y, z))
	return at


def trunk_rings(length, radius, seg_len, flare_len, flare_mul, seed, bend_y=0.25, bend_z=0.08, taper=0.72, squash=0.9):
	at = axis_curve(length, bend_y, bend_z, seed)
	count = max(3, int(round(length / seg_len)))
	rings = []
	for i in range(count + 1):
		x = length * i / count
		# uneven ring spacing (no regular bands), never past the ends
		if 0 < i < count:
			x += noise.noise(Vector((i * 1.3, seed * 0.11, 4.2))) * seg_len * 0.3
		t = x / length
		r = radius * (1.0 - (1.0 - taper) * t)
		r *= 1.0 + noise.noise(Vector((t * 5.0, seed * 0.21, 2.2))) * 0.10
		if flare_len > 0 and x < flare_len:
			r *= 1.0 + (flare_mul - 1.0) * (1.0 - x / flare_len) ** 2
		c = at(x)
		tangent = at(min(length, x + 0.05)) - at(max(0.0, x - 0.05))
		rings.append((c, tangent, r, squash, seed * 7.0 + i))
	return rings, at


def moss_pass(b, seed, threshold=0.38, push=(0.03, 0.05)):
	"""Every up-facing bark quad over a noise-varied threshold becomes moss; the moss region is pushed out as one cushion.
	Picked per four-sided face (Mark 2026-12-16: square angular, not triangular), with a finer noise on the threshold so
	the edge steps square along the bark facets instead of running in long straight bands."""
	bm = b.bm
	bm.normal_update()
	moss = []
	for f in bm.faces:
		if f.material_index != MAT_INDEX[BARK]:
			continue
		c = f.calc_center_median()
		n = noise.noise(Vector((c.x * 1.7, c.y * 1.7, c.z * 1.7 + seed * 0.13))) * 0.5
		n += noise.noise(Vector((c.x * 6.1 + 3.0, c.y * 6.1, c.z * 6.1 + seed * 0.07))) * 0.22
		creep = noise.noise(Vector((c.x * 2.9 + 11.0, c.y * 2.9, c.z * 2.9 + seed * 0.29)))
		if f.normal.z > threshold + n or (f.normal.z > -0.2 and creep > 0.32):
			moss.append(f)
	if not moss:
		return
	res = bmesh.ops.extrude_face_region(bm, geom=moss)
	new_verts = set(e for e in res["geom"] if isinstance(e, bmesh.types.BMVert))
	new_faces = [e for e in res["geom"] if isinstance(e, bmesh.types.BMFace)]
	left = [f for f in moss if f.is_valid]   # the originals, now inside the cushion
	if left:
		bmesh.ops.delete(bm, geom=left, context='FACES_ONLY')
	bm.normal_update()
	caps = [f for f in new_faces if all(v in new_verts for v in f.verts)]
	offset = {}
	for f in caps:
		for v in f.verts:
			offset[v] = offset.get(v, Vector((0, 0, 0))) + f.normal
	# one thickness per patch of cushion (slow noise), not per corner: the cushion's quads stay near flat
	lo, hi = push
	for v, nrm in offset.items():
		if nrm.length > 1e-6:
			t = 0.5 + 0.5 * noise.noise(Vector((v.co.x * 1.3, v.co.y * 1.3, v.co.z * 1.3 + seed * 0.41)))
			v.co += nrm.normalized() * (lo + (hi - lo) * max(0.0, min(1.0, t)))
	for f in new_faces:   # the cushion top and its rim walls
		f.material_index = MAT_INDEX[MOSS]


def planar_uvs(b, mats, tile):
	"""Faces of the given materials: projected flat on their own plane at `tile` metres per texture."""
	bm = b.bm
	bm.normal_update()
	for f in bm.faces:
		if f.material_index not in mats:
			continue
		n = f.normal
		ref = Vector((0, 0, 1)) if abs(n.z) < 0.9 else Vector((1, 0, 0))
		u = ref.cross(n).normalized()
		v = n.cross(u).normalized()
		if f.material_index == MAT_INDEX[ROT]:
			# fibres run along the log (X): V follows X wherever the face allows
			v = Vector((1, 0, 0)) - n * n.x
			if v.length < 0.2:
				v = n.cross(u).normalized()
			v.normalize()
			u = n.cross(v).normalized()
		for loop in f.loops:
			p = loop.vert.co
			loop[b.uv].uv = (p.dot(u) / tile, p.dot(v) / tile)


def finish(b, name, mats):
	bm = b.bm
	bmesh.ops.remove_doubles(bm, verts=bm.verts[:], dist=1e-4)
	bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
	planar_uvs(b, {MAT_INDEX[MOSS]}, MOSS_TILE_M)
	planar_uvs(b, {MAT_INDEX[ROT]}, ROT_TILE_M)
	# LOD0 stays four-sided (no triangulate): the FBX carries the quads with one flat normal each and the engine's split of
	# each quad keeps that normal, so with PixelFlatShading 0 no diagonal shows (Mark 2026-12-16)
	bad = [f for f in bm.faces if len(f.verts) != 4]
	if bad:
		print(f"[fallenlogs] {name}: {len(bad)} faces are not four-sided (sides: {sorted(set(len(f.verts) for f in bad))})")
	# origin under the middle of the trunk at its bark bottom: x / y centred on the trunk, z = 0 at the trunk's underside
	xs = [v.co.x for v in bm.verts]
	mid_x = (min(xs) + max(xs)) * 0.5
	near = [v.co for v in bm.verts if abs(v.co.x - mid_x) < 0.6]
	floor = min(p.z for p in near)
	cy = sum(p.y for p in near) / len(near)
	for v in bm.verts:
		v.co -= Vector((mid_x, cy, floor))
	me = bpy.data.meshes.new(name)
	bm.to_mesh(me)
	bm.free()
	for m in (BARK, MOSS, END, ROT):
		me.materials.append(mats[m])
	for p in me.polygons:
		p.use_smooth = False
	obj = bpy.data.objects.new(name, me)
	bpy.context.scene.collection.objects.link(obj)
	return obj


# ------------------------------------------------------------------------------------------------------------ variants

def build_log1(seed):
	"""Whole trunk: rotted root flare with root stubs at x = 0, branch stubs, a snapped top."""
	b = Builder(seed)
	L, R = 7.4, 0.46
	rings, at = trunk_rings(L, R, 0.42, 1.1, 1.75, seed, bend_y=0.28, bend_z=0.05)
	tube = b.tube(rings, 12)
	b.jagged_end(tube[0], rings[0][0], -rings[0][1], rings[0][2], 0.22)
	b.jagged_end(tube[-1], rings[-1][0], rings[-1][1], rings[-1][2], 0.45)
	# thick root stubs splaying out and down from the flare (the lower ones buried), none straight up
	for deg in (-165, -120, -60, -15, 25, 160):
		a = math.radians(deg + b.rng.uniform(-12, 12))
		d = Vector((-0.5, math.cos(a), math.sin(a) * 0.7 - 0.25))
		base = at(0.3) + Vector((0, math.cos(a), math.sin(a))) * R * 1.3
		b.cone(base, d, b.rng.uniform(0.55, 0.95), b.rng.uniform(0.15, 0.21), sides=8)
	# blunt branch stubs along the trunk, broken off short (none pointing into the ground)
	for x, a, ln in ((2.6, 1.2, 0.34), (3.9, 2.3, 0.26), (5.2, 0.6, 0.4), (6.1, 2.0, 0.22)):
		c = at(x)
		d = Vector((0.45, math.cos(a), math.sin(a)))
		base = c + Vector((0, math.cos(a), math.sin(a))) * R * 0.75
		b.cone(base, d, ln, b.rng.uniform(0.09, 0.13))
	moss_pass(b, seed)
	return b


def build_log2(seed):
	"""Snapped where it hit the ground: a long length and a short one kinked aside, both with splintered breaks."""
	b = Builder(seed)
	R = 0.40
	# long length, 0 .. 4.3 m, its foot rotted off, the snap at its far end
	rings, at = trunk_rings(4.3, R, 0.42, 0.0, 1.0, seed, bend_y=0.12, bend_z=0.04, taper=0.86)
	tube = b.tube(rings, 12)
	b.end_cap(tube[0], rings[0][0], -rings[0][1], rings[0][2])
	b.jagged_end(tube[-1], rings[-1][0], rings[-1][1], rings[-1][2], 0.5)
	b.cone(at(1.6) + Vector((0, 0.2, 0.3)), Vector((0.3, 0.6, 0.8)), 0.45, 0.08)
	# short length: starts past the gap, kinked 24 degrees aside and a little down, top rotted off
	rot = Matrix.Rotation(math.radians(24), 4, 'Z') @ Matrix.Rotation(math.radians(-3), 4, 'Y')
	start = Vector((4.62, 0.32, -0.04))
	rings2, at2 = trunk_rings(2.6, R * 0.86, 0.42, 0.0, 1.0, seed + 5, bend_y=0.06, bend_z=0.02, taper=0.8)
	rings2 = [(start + rot @ c, rot @ t, r, s, js) for (c, t, r, s, js) in rings2]
	tube2 = b.tube(rings2, 12)
	b.jagged_end(tube2[0], rings2[0][0], -rings2[0][1], rings2[0][2], 0.42)
	b.end_cap(tube2[-1], rings2[-1][0], rings2[-1][1], rings2[-1][2])
	b.cone(start + rot @ Vector((1.4, -0.25, 0.25)), rot @ Vector((0.4, -0.7, 0.6)), 0.38, 0.07)
	moss_pass(b, seed, threshold=0.34)
	return b


def build_log3(seed):
	"""Hollow: the heart rotted out 2.2 m deep at the open end (x = L); the other end a rotted cap."""
	b = Builder(seed)
	L, R = 5.2, 0.52
	rings, at = trunk_rings(L, R, 0.42, 0.0, 1.0, seed, bend_y=0.16, bend_z=0.05, taper=0.9, squash=0.88)
	tube = b.tube(rings, 12)
	b.end_cap(tube[0], rings[0][0], -rings[0][1], rings[0][2])
	# the hollow: an inner tube from the open end back 2.2 m, joined to the outer ring by a ragged rotten lip
	depth = 2.2
	inner_rings = []
	for (c, t, r, s, js) in rings:
		x = c.x
		if x >= L - depth - 1e-3:
			inner_rings.append((c, t, r * 0.62, s, js + 50.0))
	inner_rings.reverse()   # from the mouth inward
	inner_tube = b.tube(inner_rings, 12, bark_tile=ROT_TILE_M)
	# the inner tube's faces were made as bark facing out of the inner cylinder: they become rot (normals fixed in finish)
	inner_set = set(v for ring in inner_tube for v in ring)
	for f in b.bm.faces:
		if all(v in inner_set for v in f.verts):
			f.material_index = MAT_INDEX[ROT]
	outer, mouth = tube[-1], inner_tube[0]
	n = len(outer)
	for j in range(n):
		j1 = (j + 1) % n
		# ragged lip: pull some mouth vertices back into the log
		b.face([outer[j], outer[j1], mouth[j1], mouth[j]], ROT)
	for v in mouth:
		v.co.x -= b.rng.uniform(0.0, 0.12)
	for j, v in enumerate(outer):
		if j % 3 == 0:
			v.co.x -= b.rng.uniform(0.05, 0.22)   # broken bark at the mouth
	back = inner_tube[-1]
	bc = inner_rings[-1][0]
	b.end_cap(back, bc, Vector((1, 0, 0)), inner_rings[-1][2], mat=ROT)
	b.cone(at(1.4) + Vector((0, -0.3, 0.35)), Vector((0.3, -0.6, 0.8)), 0.5, 0.09)
	moss_pass(b, seed, threshold=0.36)
	return b


VARIANTS = [  # (number, builder, seed, trunk radius m - FallenLog's undermining reach)
	(1, build_log1, 1301, 0.46),
	(2, build_log2, 1302, 0.40),
	(3, build_log3, 1303, 0.52),
]


# ------------------------------------------------------------------------------------------------------------ LODs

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


def make_lods(obj):
	base = obj.name
	obj.name = base + "_lod0"
	obj.data.name = base + "_lod0"
	out = [obj]
	for k in (1, 2, 3):
		c = obj.copy()
		c.data = obj.data.copy()
		c.name = f"{base}_lod{k}"
		c.data.name = c.name
		bpy.context.scene.collection.objects.link(c)
		if k == 1:
			bm = obj_to_bm(c)
			bmesh.ops.dissolve_limit(bm, angle_limit=math.radians(9.0), verts=bm.verts[:], edges=bm.edges[:], delimit={'MATERIAL'})
			bmesh.ops.triangulate(bm, faces=bm.faces[:], quad_method='BEAUTY', ngon_method='BEAUTY')
			bm.to_mesh(c.data)
			bm.free()
		else:
			mod = c.modifiers.new("dec", 'DECIMATE')
			mod.decimate_type = 'COLLAPSE'
			mod.ratio = LOD_COLLAPSE[k]
			apply_modifier(c, mod)
		for p in c.data.polygons:
			p.use_smooth = False
		out.append(c)
	return out


# ------------------------------------------------------------------------------------------------------------ export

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


def write_vmdl(name, meshes):
	fbx = f"{MODEL_REL}/{name}.fbx"
	remaps = "".join(f"""							{{
								from = "{MODEL_REL}/{m}.vmat"
								to = "{MODEL_REL}/{m}.vmat"
							}},
""" for m in (BARK, MOSS, END, ROT))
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
	groups = "".join(f"""					{{
						_class = "LODGroup"
						switch_threshold = {LOD_THRESHOLDS[k]:.1f}
						meshes = [ "{m}" ]
					}},
""" for k, m in enumerate(meshes))
	text = f"""<!-- kv3 encoding:text:version{{e21c7f3c-8a33-41c5-9977-a76d3a32aa0d}} format:modeldoc30:version{{8c2d7a91-9c42-4bf0-883a-5a3b1762d4f1}} -->
// {name}: fallen mossy log - Blender/scripts/create_fallen_logs.py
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
						remaps =
						[
{remaps}						]
						use_global_default = false
						global_default_material = "{MODEL_REL}/{BARK}.vmat"
					}},
				]
			}},
			{{
				_class = "PhysicsShapeList"
				children =
				[
					{{
						_class = "PhysicsMeshFile"
						name = "{meshes[2]}_physics"
						parent_bone = ""
						surface_prop = "wood"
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
							exception_list = [ "{meshes[2]}" ]
						}}
					}},
				]
			}},
			{{
				_class = "RenderMeshList"
				children =
				[
{renders}				]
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
"""
	with open(os.path.join(MODEL_DIR, name + ".vmdl"), "w", encoding="utf-8", newline="\n") as f:
		f.write(text)


def guid(*parts):
	return str(uuid.uuid5(uuid.NAMESPACE_URL, "survivalgame2026/" + "/".join(parts)))


def write_prefab(name, radius):
	rel = f"{PREFAB_REL}/{name}.prefab"
	model = f"{MODEL_REL}/{name}.vmdl"
	components = [
		{"__type": "Sandbox.ModelRenderer", "__guid": guid(rel, "renderer"), "__enabled": True, "Flags": 0,
		 "BodyGroups": 18446744073709551615, "CreateAttachments": False, "LodOverride": None, "MaterialGroup": None,
		 "MaterialOverride": None, "Materials": None, "Model": model,
		 "RenderOptions": {"GameLayer": True, "OverlayLayer": False, "BloomLayer": False, "AfterUILayer": False},
		 "RenderType": "On", "Tint": "1,1,1,1"},
		# static: the log never moves, whatever happens to the ground under it (Mark: "no matter what theyre not physics objects")
		{"__type": "Sandbox.ModelCollider", "__guid": guid(rel, "collider"), "__enabled": True, "Flags": 0,
		 "ColliderFlags": 0, "Elasticity": None, "Friction": None, "IsTrigger": False, "Model": model,
		 "RollingResistance": None, "Static": True, "Surface": None, "SurfaceVelocity": "0,0,0"},
		{"__type": "Survival.DamageReceiver", "__guid": guid(rel, "damage"), "__enabled": True, "Flags": 0,
		 "DamageMultiplier": 1},
		{"__type": "Survival.ChopableTree", "__guid": guid(rel, "chop"), "__enabled": True, "Flags": 0,
		 "RequireAxe": True, "WoodResourceId": "resource_woodBasic", "LogChop": False, "MaxHealth": CHOP_HP,
		 "CurrentHealth": CHOP_HP, "WoodDropMin": WOOD_MIN, "WoodDropMax": WOOD_MAX, "FiberDropMin": 0, "FiberDropMax": 0},
		{"__type": "Survival.FallenLog", "__guid": guid(rel, "fallen"), "__enabled": True, "Flags": 0,
		 "TrunkRadiusMeters": radius, "GroundSlackMeters": 0.5},
	]
	root = {
		"__guid": guid(rel), "__version": 2, "Flags": 0, "Name": name, "Position": "0,0,0", "Rotation": "0,0,0,1",
		"Scale": "1,1,1", "Tags": "", "Enabled": True, "NetworkMode": 2, "NetworkFlags": 0, "NetworkOrphaned": 0,
		"NetworkTransmit": True, "OwnerTransfer": 1, "Components": components, "Children": [],
		"__properties": {"NetworkInterpolation": True, "TimeScale": 1, "WantsSystemScene": True, "Metadata": {}},
		"__variables": [],
	}
	doc = {"RootObject": root, "ResourceVersion": 2, "ShowInMenu": False, "MenuPath": None, "MenuIcon": None,
		   "DontBreakAsTemplate": False, "__references": [], "__version": 2}
	path = os.path.join(ASSETS, rel.replace("/", os.sep))
	os.makedirs(os.path.dirname(path), exist_ok=True)
	with open(path, "w", encoding="utf-8", newline="\n") as f:
		json.dump(doc, f, indent=2)


# ------------------------------------------------------------------------------------------------------------ render

def setup_render():
	scene = bpy.context.scene
	scene.render.engine = 'BLENDER_EEVEE'
	scene.render.resolution_x = 1100
	scene.render.resolution_y = 700
	world = bpy.data.worlds.new("sky")
	world.use_nodes = True
	world.node_tree.nodes["Background"].inputs[0].default_value = (0.55, 0.66, 0.8, 1)
	world.node_tree.nodes["Background"].inputs[1].default_value = 0.7
	scene.world = world
	sun = bpy.data.objects.new("sun", bpy.data.lights.new("sun", 'SUN'))
	sun.data.energy = 3.2
	sun.rotation_euler = (math.radians(45), math.radians(10), math.radians(35))
	scene.collection.objects.link(sun)
	cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
	cam.data.lens = 50
	scene.collection.objects.link(cam)
	scene.camera = cam
	ground = bpy.data.meshes.new("ground")
	bm = bmesh.new()
	bmesh.ops.create_grid(bm, x_segments=1, y_segments=1, size=200)
	uv = bm.loops.layers.uv.new("UVMap")
	for f in bm.faces:
		for l in f.loops:
			l[uv].uv = (l.vert.co.x / 4.0, l.vert.co.y / 4.0)
	bm.to_mesh(ground)
	bm.free()
	g = bpy.data.objects.new("ground", ground)
	gm = bpy.data.materials.new("groundmat")
	gm.use_nodes = True
	tex = gm.node_tree.nodes.new("ShaderNodeTexImage")
	tex.image = bpy.data.images.load(os.path.join(ASSETS, "materials", "terrain", "ground_clover.png"))
	tex.interpolation = 'Closest'
	gm.node_tree.links.new(tex.outputs["Color"], gm.node_tree.nodes["Principled BSDF"].inputs["Base Color"])
	g.data.materials.append(gm)
	scene.collection.objects.link(g)
	return cam, g


def render(obj, path, cam, sink=0.15, elev=24.0, yaw=-55.0):
	scene = bpy.context.scene
	for o in scene.objects:
		if o.type == 'MESH' and o.name != "ground":
			o.hide_render = o != obj
	obj.location = (0, 0, -sink)
	bpy.context.view_layer.update()
	pts = [obj.matrix_world @ v.co for v in obj.data.vertices]
	lo = Vector((min(p.x for p in pts), min(p.y for p in pts), max(0.0, min(p.z for p in pts))))
	hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
	centre = (lo + hi) * 0.5
	radius = (hi - lo).length * 0.5
	d = radius / math.tan(math.radians(16)) * 1.0
	dr = Vector((math.cos(math.radians(yaw)) * math.cos(math.radians(elev)), math.sin(math.radians(yaw)) * math.cos(math.radians(elev)), math.sin(math.radians(elev))))
	cam.location = centre + dr * d
	cam.rotation_euler = (-dr).to_track_quat('-Z', 'Y').to_euler()
	cam.data.clip_start = 0.05
	cam.data.clip_end = d * 10
	scene.render.filepath = path
	bpy.ops.render.render(write_still=True)
	obj.location = (0, 0, 0)


# ------------------------------------------------------------------------------------------------------------ main

def main():
	only = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
	bpy.ops.wm.read_factory_settings(use_empty=True)
	bpy.context.scene.unit_settings.system = 'METRIC'
	bpy.context.scene.unit_settings.scale_length = 1.0
	os.makedirs(RENDER_DIR, exist_ok=True)
	make_textures()
	if only == ["tex"]:
		return
	mats = make_materials()
	cam, _ = setup_render()
	report = []
	for number, builder, seed, radius in VARIANTS:
		if only and str(number) not in only:
			continue
		name = f"fallen_log{number}_{VERSION}"
		b = builder(seed)
		obj = finish(b, name, mats)
		lods = make_lods(obj)
		export_fbx(lods, f"{MODEL_REL}/{name}.fbx")
		write_vmdl(name, [o.name for o in lods])
		write_prefab(name, radius)
		dims = obj.dimensions
		report.append(f"{name}: {dims.x:.2f} x {dims.y:.2f} x {dims.z:.2f} m, tris " + " / ".join(str(len(o.data.polygons)) for o in lods))
		render(obj, os.path.join(RENDER_DIR, f"{name}.png"), cam)
		render(obj, os.path.join(RENDER_DIR, f"{name}_end.png"), cam, elev=18.0, yaw=20.0)
		for o in lods:
			o.hide_render = True
	print("[fallenlogs] ---")
	for line in report:
		print("[fallenlogs]", line)


main()
