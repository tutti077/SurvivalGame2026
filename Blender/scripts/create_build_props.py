"""
Build hammer props that were dev boxes until 2026-11-30 (Mark: "make proper models for the traps, lever, the light bulb,
the bed"):

    bed                        a low plank bed: four posts, rails, a slatted headboard, a lumpy linen mattress, a fur
                               blanket over the foot end and a pillow. 1 x 2 x 0.5 m (head at engine +Y).
    bear_trap_small / _large   a foot trap: base bar, pan, two leaf springs, hinge blocks, a short chain - plus ONE jaw
                               mesh whose origin is the hinge axis (engine X). The prefab has the jaw twice (JawA, and
                               JawB yawed 180 deg); BearTrap swings both up about X to close. Teeth are offset a quarter
                               pitch so the two jaws interleave. Large = small x 2 on the same plan.
    circuit_lever              wooden block with an iron slotted plate + the handle as its own mesh (origin at the pivot,
                               engine Y axis); CircuitLever tilts it.
    circuit_light              an iron foot and socket + the glass bulb (origin at the bulb centre, where the point light
                               sits) + a glow shell over it that CircuitLight shows while powered (unlit tint material).

Authored in ENGINE metres (X forward, Y left, Z up), each piece centred on its BuildModuleDimensions.SizesMeters box, and
rotated -90 deg about Z on export (this FBX convention lands Blender X on engine Y). vmdls import at 0.4 (40 u/m).
Wood uses the build kit's plank / beam textures (8 boards a tile, U along the grain); new 256 px textures for iron, fur,
linen and glass under materials/building/props/, 128 texels / m, four low-contrast tones each.

Also patches the five prefabs: the dev-box renderer children are replaced by the model children (colliders, triggers and
gameplay components are left alone). Renders a preview per model to BUILD_PROPS_RENDER_DIR (default
Blender/renders/build_props). Re-run create_build_icons.py afterwards for the build menu icons.

Run:  "C:/Program Files/Blender Foundation/Blender 5.1/blender.exe" -b --python Blender/scripts/create_build_props.py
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
from mathutils import Vector, Matrix

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
ASSETS = os.path.join(ROOT, "Assets")
PROPS_MAT_DIR = "materials/building/props"
KIT_MAT_DIR = "materials/building"
MODEL_DIR = "models/building"
PREFAB_DIR = "prefabs/build"
RENDER_DIR = os.environ.get("BUILD_PROPS_RENDER_DIR", os.path.join(ROOT, "Blender", "renders", "build_props"))
TEX_PX = 256
TILE_M = 2.0              # one 256 px tile = 2 m (128 texels / m)
KIT_BANDS = 8             # the kit wood textures hold 8 boards a tile
EXPORT_ROT = Matrix.Rotation(math.radians(-90.0), 4, 'Z')   # engine frame -> this FBX convention

KIT = ("build_wood_plank", "build_wood_beam")
PROPS = ("props_iron", "props_fur", "props_linen", "props_glass")


# ----------------------------------------------------------------------------------------------------------- textures

def _value_noise(rng, cells, px=TEX_PX):
	"""Tileable smooth noise in 0..1: a random cells x cells grid, bilinear with wrap-around."""
	g = rng.random((cells, cells))
	t = np.arange(px) * cells / px
	i0 = np.floor(t).astype(int)
	f = t - i0
	f = f * f * (3 - 2 * f)
	i1 = (i0 + 1) % cells
	a = g[np.ix_(i0, i0)] * (1 - f)[None, :] + g[np.ix_(i0, i1)] * f[None, :]
	b = g[np.ix_(i1, i0)] * (1 - f)[None, :] + g[np.ix_(i1, i1)] * f[None, :]
	return a * (1 - f)[:, None] + b * f[:, None]


def _posterize(field, tones):
	"""Map 0..1 onto the tone list by quantiles, so every tone gets a fair share of texels."""
	qs = np.quantile(field, np.linspace(0, 1, len(tones) + 1)[1:-1])
	idx = np.digitize(field, qs)
	return np.array(tones)[idx]


def tex_iron(rng):
	"""Dark hammered iron: mottled in four steel tones, a few low-contrast rust patches, fine scratches."""
	steel = [(0.17, 0.18, 0.2), (0.22, 0.23, 0.25), (0.27, 0.28, 0.3), (0.32, 0.33, 0.35)]
	field = _value_noise(rng, 8) * 0.55 + _value_noise(rng, 32) * 0.45
	img = _posterize(field, steel)
	rust = _value_noise(rng, 6)
	mask = rust > np.quantile(rust, 0.84)
	rust_tones = np.array(_posterize(_value_noise(rng, 24), [(0.33, 0.23, 0.17), (0.38, 0.27, 0.19), (0.29, 0.21, 0.16)]))
	img[mask] = rust_tones[mask]
	for _ in range(26):   # scratches: short straight light lines
		x, y = rng.integers(0, TEX_PX, 2)
		ang = rng.uniform(0, math.pi)
		for s in range(int(rng.integers(6, 20))):
			px_, py_ = int(x + math.cos(ang) * s) % TEX_PX, int(y + math.sin(ang) * s) % TEX_PX
			img[py_, px_] = np.minimum(img[py_, px_] * 1.28, 1.0)
	return img


def tex_fur(rng):
	"""Brown pelt: a posterized base and a few thousand short strokes along a slow flow, four tones."""
	tones = [(0.27, 0.2, 0.15), (0.33, 0.25, 0.18), (0.4, 0.31, 0.22), (0.46, 0.37, 0.27)]
	img = _posterize(_value_noise(rng, 24), tones[1:3])   # a calm two-tone underfur; the strokes carry the texture
	flow = _value_noise(rng, 4)
	for _ in range(9000):
		x, y = rng.integers(0, TEX_PX, 2)
		ang = 1.1 + (flow[y, x] - 0.5) * 1.4
		tone = np.array(tones[int(rng.integers(0, 4))])
		for s in range(int(rng.integers(4, 10))):
			img[int(y + math.sin(ang) * s) % TEX_PX, int(x + math.cos(ang) * s) % TEX_PX] = tone
	return img


def tex_linen(rng):
	"""Undyed linen: two-texel weave, slubs along the weft, a couple of faint stains."""
	tones = [(0.66, 0.6, 0.5), (0.72, 0.67, 0.56), (0.78, 0.73, 0.62), (0.83, 0.79, 0.68)]
	yy, xx = np.mgrid[0:TEX_PX, 0:TEX_PX]
	weave = (((xx // 2) + (yy // 2)) % 2) * 0.22
	slub = _value_noise(rng, 64)[:, :1].repeat(TEX_PX, axis=1) * 0.25   # weft rows a touch thicker / thinner
	stain = (_value_noise(rng, 5) < 0.2) * -0.3
	return _posterize(weave + slub + _value_noise(rng, 16) * 0.35 + stain, tones)


def tex_glass(rng):
	"""Old blown glass, faintly green: vertical draw streaks in four pale tones."""
	tones = [(0.62, 0.7, 0.62), (0.7, 0.77, 0.69), (0.78, 0.84, 0.76), (0.86, 0.9, 0.83)]
	streak = _value_noise(rng, 48)[:1, :].repeat(TEX_PX, axis=0)
	return _posterize(streak * 0.6 + _value_noise(rng, 12) * 0.4, tones)


def save_png(name, rgb):
	img = bpy.data.images.new(name, TEX_PX, TEX_PX, alpha=False)
	rgba = np.ones((TEX_PX, TEX_PX, 4), dtype=np.float32)
	rgba[:, :, :3] = rgb
	img.pixels = rgba[::-1].ravel()   # Blender rows run bottom-up
	path = os.path.join(ASSETS, PROPS_MAT_DIR.replace("/", os.sep), name + ".png")
	os.makedirs(os.path.dirname(path), exist_ok=True)
	img.filepath_raw = path
	img.file_format = 'PNG'
	img.save()
	return img


VMAT_PARAMS = {
	"props_iron": ("0.550", "0.600"),
	"props_fur": ("1.000", "0.150"),
	"props_linen": ("0.950", "0.200"),
	"props_glass": ("0.150", "1.000"),
}


def write_vmat(name):
	rough, spec = VMAT_PARAMS[name]
	text = f"""// {name} - Blender/scripts/create_build_props.py
Layer0
{{
	shader "shaders/pixel_lit.shader"

	PixelRoughness "{rough}"
	PixelSpecular "{spec}"
	PixelFlatShading "1.000"
	TextureColor "{PROPS_MAT_DIR}/{name}.png"
}}
"""
	path = os.path.join(ASSETS, PROPS_MAT_DIR.replace("/", os.sep), name + ".vmat")
	with open(path, "w", encoding="utf-8", newline="\n") as f:
		f.write(text)


def vmat_path(name):
	return f"{KIT_MAT_DIR}/{name}.vmat" if name in KIT else f"{PROPS_MAT_DIR}/{name}.vmat"


# ------------------------------------------------------------------------------------------------------------ builder

class Builder:
	"""One mesh in engine metres. Every face is UV'd on its own plane at 128 texels / m with U along `grain`; kit wood
	faces are slid onto one board band of the plank / beam texture."""

	def __init__(self, name, materials, rng):
		self.name = name
		self.bm = bmesh.new()
		self.uv = self.bm.loops.layers.uv.new("UVMap")
		self.materials = list(materials)
		self.rng = rng

	def mat(self, name):
		return self.materials.index(name)

	def _uv(self, face, grain):
		n = face.normal if face.normal.length > 1e-6 else Vector((0, 0, 1))
		u = grain - n * grain.dot(n)
		if u.length < 0.35:
			alt = Vector((0, 0, 1)) if abs(n.z) < 0.9 else Vector((1, 0, 0))
			u = alt - n * alt.dot(n)
		u.normalize()
		v = n.cross(u)
		su = [l.vert.co.dot(u) for l in face.loops]
		sv = [l.vert.co.dot(v) for l in face.loops]
		u0 = self.rng.uniform(0, 1)
		if self.materials[face.material_index] in KIT:
			band = self.rng.randrange(KIT_BANDS)
			extent = max(sv) - min(sv)
			v_base = band / KIT_BANDS + max(0.0, TILE_M / KIT_BANDS - extent) * 0.5 / TILE_M
			vs = [(t - min(sv)) / TILE_M + v_base for t in sv]
		else:
			v0 = self.rng.uniform(0, 1)
			vs = [t / TILE_M + v0 for t in sv]
		for loop, s, t in zip(face.loops, su, vs):
			loop[self.uv].uv = (s / TILE_M + u0, t)

	def face(self, verts, mat, grain):
		try:
			f = self.bm.faces.new(verts)
		except ValueError:
			return None
		f.material_index = mat
		f.smooth = False
		f.normal_update()
		self._uv(f, grain)
		return f

	def box(self, centre, size, mat, rot=None, jitter=0.0, grain=None):
		"""Axis box (rotated by `rot`), corners jittered so no two boards are the same; grain = its longest axis."""
		rot = rot or Matrix.Identity(3)
		h = Vector(size) * 0.5
		c = {}
		for sx in (-1, 1):
			for sy in (-1, 1):
				for sz in (-1, 1):
					p = Vector((sx * h.x, sy * h.y, sz * h.z))
					if jitter:
						p += Vector([self.rng.uniform(-jitter, jitter) for _ in range(3)])
					c[sx, sy, sz] = self.bm.verts.new(Vector(centre) + rot @ p)
		if grain is None:
			axis = max(range(3), key=lambda i: size[i])
			grain = rot @ Vector([1.0 if i == axis else 0.0 for i in range(3)])
		quads = [((-1, -1, -1), (-1, 1, -1), (-1, 1, 1), (-1, -1, 1)), ((1, 1, -1), (1, -1, -1), (1, -1, 1), (1, 1, 1)),
				 ((1, -1, -1), (-1, -1, -1), (-1, -1, 1), (1, -1, 1)), ((-1, 1, -1), (1, 1, -1), (1, 1, 1), (-1, 1, 1)),
				 ((-1, -1, 1), (-1, 1, 1), (1, 1, 1), (1, -1, 1)), ((-1, -1, -1), (1, -1, -1), (1, 1, -1), (-1, 1, -1))]
		for q in quads:
			self.face([c[k] for k in q], mat, grain)

	def sweep(self, path, section, mat, closed_path=False, caps=True):
		"""Sweep a 2D section [(a, b), ...] along `path`: a along the side vector, b along the path's up. section may be a
		callable(i) -> section for a section that changes along the path."""
		rings = []
		n = len(path)
		for i, p in enumerate(path):
			prev = path[(i - 1) % n] if closed_path else path[max(i - 1, 0)]
			nxt = path[(i + 1) % n] if closed_path else path[min(i + 1, n - 1)]
			t = (nxt - prev).normalized()
			ref = Vector((0, 0, 1)) if abs(t.z) < 0.9 else Vector((1, 0, 0))
			side = t.cross(ref).normalized()
			up = side.cross(t).normalized()
			sec = section(i) if callable(section) else section
			rings.append([self.bm.verts.new(p + side * a + up * b) for a, b in sec])
		count = len(rings[0])
		segs = n if closed_path else n - 1
		for i in range(segs):
			a, b = rings[i], rings[(i + 1) % n]
			grain = (path[(i + 1) % n] - path[i])
			for j in range(count):
				k = (j + 1) % count
				self.face([a[j], a[k], b[k], b[j]], mat, grain)
		if caps and not closed_path:
			self.face(list(reversed(rings[0])), mat, path[1] - path[0])
			self.face(rings[-1], mat, path[-1] - path[-2])
		return rings

	def lathe(self, profile, sides, mat, centre=Vector(), jitter=0.0, phase=0.0):
		"""Surface of revolution about engine Z: profile = [(radius, z), ...] bottom to top; a radius of 0 closes it."""
		rings = []
		for r, z in profile:
			if r <= 1e-6:
				rings.append([self.bm.verts.new(centre + Vector((0, 0, z)))])
				continue
			ring = []
			for j in range(sides):
				a = phase + 2 * math.pi * j / sides
				rr = r * (1 + self.rng.uniform(-jitter, jitter))
				ring.append(self.bm.verts.new(centre + Vector((math.cos(a) * rr, math.sin(a) * rr, z))))
			rings.append(ring)
		up = Vector((0, 0, 1))
		for i in range(len(rings) - 1):
			a, b = rings[i], rings[i + 1]
			if len(a) == 1:
				for j in range(sides):
					self.face([a[0], b[(j + 1) % sides], b[j]], mat, up)
			elif len(b) == 1:
				for j in range(sides):
					self.face([a[j], a[(j + 1) % sides], b[0]], mat, up)
			else:
				for j in range(sides):
					k = (j + 1) % sides
					self.face([a[j], a[k], b[k], b[j]], mat, up)
		if len(rings[0]) > 1:
			self.face(list(reversed(rings[0])), mat, Vector((1, 0, 0)))
		if len(rings[-1]) > 1:
			self.face(rings[-1], mat, Vector((1, 0, 0)))

	def cushion(self, centre, size, nx, ny, mat, bump, round_k, sag=0.0):
		"""A soft slab: top and bottom grids, the top lumpy and rolled down at its edges; closed by the side faces."""
		h = Vector(size) * 0.5
		top, bot = [], []
		for j in range(ny + 1):
			rt, rb = [], []
			for i in range(nx + 1):
				u, v = i / nx * 2 - 1, j / ny * 2 - 1
				edge = max(abs(u), abs(v))
				x, y = u * h.x, v * h.y
				z_top = h.z - round_k * h.z * edge ** 4 - sag * (1 - u * u)
				if 0 < i < nx and 0 < j < ny:
					z_top += self.rng.uniform(-bump, bump)
				rt.append(self.bm.verts.new(Vector(centre) + Vector((x, y, z_top))))
				rb.append(self.bm.verts.new(Vector(centre) + Vector((x * 0.97, y * 0.97, -h.z))))
			top.append(rt)
			bot.append(rb)
		g = Vector((0, 1, 0))
		for j in range(ny):
			for i in range(nx):
				self.face([top[j][i], top[j][i + 1], top[j + 1][i + 1], top[j + 1][i]], mat, g)
				self.face([bot[j][i], bot[j + 1][i], bot[j + 1][i + 1], bot[j][i + 1]], mat, g)
		ring_t = [top[0][i] for i in range(nx)] + [top[j][nx] for j in range(ny)] + [top[ny][i] for i in range(nx, 0, -1)] + [top[j][0] for j in range(ny, 0, -1)]
		ring_b = [bot[0][i] for i in range(nx)] + [bot[j][nx] for j in range(ny)] + [bot[ny][i] for i in range(nx, 0, -1)] + [bot[j][0] for j in range(ny, 0, -1)]
		for k in range(len(ring_t)):
			k2 = (k + 1) % len(ring_t)
			self.face([ring_b[k], ring_b[k2], ring_t[k2], ring_t[k]], mat, Vector((0, 0, 1)))

	def finish(self):
		bmesh.ops.remove_doubles(self.bm, verts=self.bm.verts, dist=1e-6)
		bmesh.ops.recalc_face_normals(self.bm, faces=self.bm.faces)
		mesh = bpy.data.meshes.new(self.name)
		self.bm.to_mesh(mesh)
		self.bm.free()
		for m in self.materials:
			mesh.materials.append(get_material(m))
		for p in mesh.polygons:
			p.use_smooth = False
		obj = bpy.data.objects.new(self.name, mesh)
		bpy.context.scene.collection.objects.link(obj)
		return obj


_materials = {}


def get_material(name):
	if name in _materials:
		return _materials[name]
	mat = bpy.data.materials.new(name)
	mat.use_nodes = True
	img = bpy.data.images.get(name)
	if img is not None:
		bsdf = mat.node_tree.nodes.get("Principled BSDF")
		tex = mat.node_tree.nodes.new("ShaderNodeTexImage")
		tex.image = img
		tex.interpolation = 'Closest'
		mat.node_tree.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
		bsdf.inputs["Roughness"].default_value = 0.9
	_materials[name] = mat
	return mat


# ---------------------------------------------------------------------------------------------------------------- bed

BED_SIZE_M = (1.0, 2.0, 0.4)   # engine X (width), Y (length, head at +Y), Z; SizesMeters["bed"] = (2, 1, 0.4) in its X/Y swap.
                               # BuildBed lays the sleeper on the collider top, so the mattress top sits exactly there (+0.2 m);
                               # the headboard rises above the box.
BED_HEADBOARD_TOP = 0.45


def build_bed(seed):
	rng = random.Random(seed)
	b = Builder("bed", ["build_wood_beam", "build_wood_plank", "props_linen", "props_fur"], rng)
	beam, plank, linen, fur = (b.mat(m) for m in b.materials)
	hx, hy, hz = (s / 2 for s in BED_SIZE_M)
	post = 0.09
	px_, py_ = hx - post / 2, hy - post / 2
	floor = -hz
	# posts: the head pair carries the headboard, the foot pair stops just under the mattress
	for sx in (-1, 1):
		b.box((sx * px_, py_, (floor + BED_HEADBOARD_TOP) / 2), (post, post, BED_HEADBOARD_TOP - floor), beam, jitter=0.004)
		b.box((sx * px_, -py_, floor + 0.15), (post, post, 0.3), beam, jitter=0.004)
	rail_z, rail_h = floor + 0.17, 0.1
	for sx in (-1, 1):
		b.box((sx * px_, 0.0, rail_z), (0.06, 2 * py_ - post, rail_h), beam, jitter=0.004)
	for sy in (-1, 1):
		b.box((0.0, sy * py_, rail_z), (2 * px_ - post, 0.06, rail_h), beam, jitter=0.004)
	# slats the mattress lies on (seen from below / the sides)
	for k in range(6):
		y = -py_ + 0.2 + k * (2 * py_ - 0.4) / 5
		b.box((0.0, y + rng.uniform(-0.02, 0.02), rail_z + 0.03), (2 * px_ - 0.04, 0.11, 0.025), plank, jitter=0.003)
	# headboard: three boards with uneven gaps, a footboard of one
	for k, (z, hgt) in enumerate(((0.13, 0.08), (0.22, 0.08), (0.31, 0.09))):
		b.box((rng.uniform(-0.006, 0.006), py_, z + hgt / 2), (2 * px_ - post + 0.01, 0.026, hgt - 0.008), plank, jitter=0.004)
	b.box((0.0, -py_, floor + 0.26), (2 * px_ - post + 0.01, 0.024, 0.07), plank, jitter=0.004)
	# mattress (its top on the collider top), pillow, blanket
	mat_top = hz
	mat_bot = rail_z + rail_h / 2 + 0.005
	b.cushion((0.0, -0.01, (mat_top + mat_bot) / 2), (2 * px_ - 0.11, 2 * py_ - 0.12, mat_top - mat_bot), 6, 12, linen, bump=0.008, round_k=0.3)
	b.cushion((0.0, py_ - 0.22, mat_top + 0.035), (0.6, 0.26, 0.09), 5, 3, linen, bump=0.01, round_k=0.6)
	# fur: a draped sheet over the foot two thirds, hanging down both sides with a ragged hem, then made solid
	sheet = bmesh.new()
	nx, ny = 10, 9
	y0, y1 = -py_ + 0.08, 0.3
	half_w = (2 * px_ - 0.11) / 2
	grid = []
	for j in range(ny + 1):
		row = []
		for i in range(nx + 1):
			u = i / nx * 2 - 1
			y = y0 + (y1 - y0) * j / ny
			s = abs(u) * (half_w + 0.12)
			if s <= half_w:
				x, z = math.copysign(s, u), mat_top + 0.012 - 0.01 * (s / half_w) ** 4
			else:
				drop = s - half_w
				x, z = math.copysign(half_w + 0.012 + drop * 0.12, u), mat_top + 0.004 - drop * 0.95
			if j == ny:
				z += 0.0  # the top edge is folded back below
			z += rng.uniform(-0.006, 0.006) if 0 < i < nx else -rng.uniform(0.0, 0.03)   # ragged hem
			row.append(sheet.verts.new(Vector((x, y + rng.uniform(-0.012, 0.012), z))))
		grid.append(row)
	for j in range(ny):
		for i in range(nx):
			sheet.faces.new([grid[j][i], grid[j][i + 1], grid[j + 1][i + 1], grid[j + 1][i]])
	bmesh.ops.solidify(sheet, geom=sheet.faces[:], thickness=0.022)
	vmap = {v: b.bm.verts.new(v.co) for v in sheet.verts}
	for f in sheet.faces:
		b.face([vmap[v] for v in f.verts], fur, Vector((0, 1, 0)))
	sheet.free()
	return b.finish()


# ---------------------------------------------------------------------------------------------------------- bear trap

def trap_dims(scale, half_h):
	return {"s": scale, "z0": -half_h, "R": 0.2 * scale, "hinge": -half_h + 0.018 * scale}


def build_trap_base(name, scale, half_h, seed):
	rng = random.Random(seed)
	d = trap_dims(scale, half_h)
	s, z0, R = d["s"], d["z0"], d["R"]
	b = Builder(name, ["props_iron"], rng)
	iron = b.mat("props_iron")
	# base bar along X with the pan on it
	b.box((0.0, 0.0, z0 + 0.007 * s), (0.56 * s, 0.034 * s, 0.014 * s), iron, jitter=0.0015 * s)
	b.box((0.0, 0.0, z0 + 0.007 * s), (0.034 * s, 0.2 * s, 0.012 * s), iron, jitter=0.0015 * s)
	b.lathe([(0.066 * s, z0 + 0.012 * s), (0.068 * s, z0 + 0.02 * s), (0.05 * s, z0 + 0.026 * s), (0.0, z0 + 0.028 * s)], 9, iron, jitter=0.04, phase=0.3)
	# the dog: a bar from the pan to the hinge that holds the jaw down while armed
	b.box((0.1 * s, 0.03 * s, z0 + 0.022 * s), (0.12 * s, 0.014 * s, 0.006 * s), iron, rot=Matrix.Rotation(math.radians(10), 3, 'Z'))
	# hinge blocks where the jaws pivot, at x = +-R
	for sx in (-1, 1):
		b.box((sx * R, 0.0, (z0 + d["hinge"]) / 2 + 0.004 * s), (0.03 * s, 0.05 * s, d["hinge"] - z0 + 0.012 * s), iron, jitter=0.0015 * s)
	# leaf springs: a flat strip from the bar end, bent up and back over itself toward the hinge
	for sx in (-1, 1):
		path = [Vector((sx * 0.215 * s, 0, z0 + 0.016 * s)), Vector((sx * 0.27 * s, 0, z0 + 0.016 * s)),
				Vector((sx * 0.292 * s, 0, z0 + 0.03 * s)), Vector((sx * 0.27 * s, 0, z0 + 0.044 * s)),
				Vector((sx * 0.235 * s, 0, z0 + 0.04 * s))]
		w, t = 0.026 * s, 0.006 * s
		b.sweep(path, [(-w / 2, -t / 2), (w / 2, -t / 2), (w / 2, t / 2), (-w / 2, t / 2)], iron)
	# a short chain from the bar end curling round to a stake ring
	link_r, wire = 0.016 * s, 0.0045 * s
	p = Vector((0.27 * s, -0.02 * s, z0 + wire))
	heading = math.radians(-95)
	for k in range(5):
		c = p + Vector((math.cos(heading), math.sin(heading), 0)) * link_r * 1.3
		flat = k % 2 == 0
		ring = []
		for j in range(8):
			a = 2 * math.pi * j / 8
			along = Vector((math.cos(heading), math.sin(heading), 0)) * math.cos(a) * link_r * 1.35
			across = (Vector((-math.sin(heading), math.cos(heading), 0)) if flat else Vector((0, 0, 1))) * math.sin(a) * link_r * 0.75
			ring.append(c + along + across + Vector((0, 0, 0 if flat else link_r * 0.75)))
		b.sweep(ring, [(wire * math.cos(2 * math.pi * q / 4), wire * math.sin(2 * math.pi * q / 4)) for q in range(4)], iron, closed_path=True)
		p = c + Vector((math.cos(heading), math.sin(heading), 0)) * link_r * 1.3
		heading -= math.radians(rng.uniform(25, 35))   # curl back in under the trap, inside its footprint
	b.lathe([(0.026 * s, z0), (0.026 * s, z0 + 0.008 * s), (0.016 * s, z0 + 0.012 * s), (0.0, z0 + 0.014 * s)], 7, iron, centre=Vector((p.x, p.y, 0)))
	return b.finish()


def build_trap_jaw(name, scale, seed):
	"""One jaw in its hinge frame: a half ring on +Y lying flat, teeth pointing up (+Z). Closing = rotate about +X."""
	rng = random.Random(seed)
	s = scale
	R = 0.2 * s
	b = Builder(name, ["props_iron"], rng)
	iron = b.mat("props_iron")
	steps = 14
	path = [Vector((R * math.cos(math.pi * i / steps), R * math.sin(math.pi * i / steps), 0)) for i in range(steps + 1)]
	w, t = 0.016 * s, 0.01 * s
	b.sweep(path, [(-w / 2, -t / 2), (w / 2, -t / 2), (w / 2, t / 2), (-w / 2, t / 2)], iron)
	teeth = 7
	for k in range(teeth):
		th = 0.2 + (math.pi - 0.4) * (k + 0.25) / teeth   # quarter-pitch offset: the yawed twin's teeth fall between these
		c = Vector((R * math.cos(th), R * math.sin(th), t / 2))
		tang = Vector((-math.sin(th), math.cos(th), 0))
		rad = Vector((math.cos(th), math.sin(th), 0))
		half, hgt, dep = 0.011 * s, (0.022 + rng.uniform(-0.003, 0.003)) * s, 0.005 * s
		tip = c + Vector((0, 0, hgt)) + tang * rng.uniform(-0.002, 0.002) * s
		v = [b.bm.verts.new(c + tang * -half + rad * -dep), b.bm.verts.new(c + tang * half + rad * -dep),
			 b.bm.verts.new(c + tang * half + rad * dep), b.bm.verts.new(c + tang * -half + rad * dep),
			 b.bm.verts.new(tip + rad * -dep * 0.4), b.bm.verts.new(tip + rad * dep * 0.4)]
		up = Vector((0, 0, 1))
		b.face([v[0], v[1], v[4]], iron, up)
		b.face([v[2], v[3], v[5]], iron, up)
		b.face([v[1], v[2], v[5], v[4]], iron, up)
		b.face([v[3], v[0], v[4], v[5]], iron, up)
		b.face([v[3], v[2], v[1], v[0]], iron, up)
	return b.finish()


# -------------------------------------------------------------------------------------------------------------- lever

LEVER_PIVOT_Z = -0.025   # engine metres in the piece frame; the handle mesh origin sits here


def build_lever_base(seed):
	rng = random.Random(seed)
	b = Builder("circuit_lever_base", ["build_wood_beam", "props_iron"], rng)
	wood, iron = b.mat("build_wood_beam"), b.mat("props_iron")
	b.box((0.0, 0.0, -0.1), (0.2, 0.19, 0.1), wood, jitter=0.005)
	for sy in (-1, 1):   # the slotted plate: two strips with the slot (along X) between them
		b.box((0.0, sy * 0.032, -0.044), (0.15, 0.042, 0.012), iron, jitter=0.0015)
	for sx in (-1, 1):
		b.box((sx * 0.07, 0.0, -0.044), (0.012, 0.022, 0.012), iron)
	for sy in (-1, 1):   # pivot cheeks either side of the slot
		b.box((0.0, sy * 0.017, -0.032), (0.034, 0.008, 0.03), iron, jitter=0.001)
	for sx in (-1, 1):   # four nails
		for sy in (-1, 1):
			b.lathe([(0.006, -0.038), (0.006, -0.035), (0.0, -0.033)], 5, iron, centre=Vector((sx * 0.06, sy * 0.032, 0)))
	return b.finish()


def build_lever_handle(seed):
	"""Origin at the pivot; the rod points up +Z, the axle along Y. CircuitLever tilts it about Y."""
	rng = random.Random(seed)
	b = Builder("circuit_lever_handle", ["props_iron", "build_wood_beam"], rng)
	iron, wood = b.mat("props_iron"), b.mat("build_wood_beam")
	b.lathe([(0.0, -0.006), (0.009, -0.004), (0.008, 0.11), (0.0, 0.112)], 6, iron, jitter=0.05)
	b.box((0.0, 0.0, 0.0), (0.012, 0.03, 0.012), iron)   # axle through the cheeks
	b.lathe([(0.0, 0.1), (0.014, 0.102), (0.017, 0.13), (0.016, 0.16), (0.011, 0.174), (0.0, 0.176)], 7, wood, jitter=0.06, phase=0.2)
	return b.finish()


# -------------------------------------------------------------------------------------------------------------- light

BULB_CENTRE_Z = 0.045
BULB_PROFILE = [(0.0, -0.07), (0.03, -0.068), (0.034, -0.05), (0.06, -0.025), (0.085, 0.005), (0.092, 0.035),
				(0.084, 0.068), (0.06, 0.092), (0.03, 0.103), (0.0, 0.105)]   # bulb frame: z relative to its centre


def build_light_base(seed):
	rng = random.Random(seed)
	b = Builder("circuit_light_base", ["props_iron"], rng)
	iron = b.mat("props_iron")
	b.lathe([(0.12, -0.15), (0.12, -0.14), (0.1, -0.132), (0.062, -0.128), (0.05, -0.105), (0.042, -0.075),
			 (0.046, -0.066), (0.046, -0.05), (0.04, -0.046), (0.044, -0.038), (0.044, -0.026), (0.034, -0.024), (0.0, -0.024)],
			8, iron, jitter=0.03, phase=0.2)
	for k in range(3):   # three screws on the foot
		a = 2 * math.pi * k / 3 + 0.4
		b.lathe([(0.008, -0.13), (0.008, -0.126), (0.0, -0.123)], 5, iron, centre=Vector((math.cos(a) * 0.085, math.sin(a) * 0.085, 0)))
	return b.finish()


def build_bulb(name, grow, material, seed):
	rng = random.Random(seed)
	b = Builder(name, [material], rng)
	b.lathe([(r * grow, z * grow) for r, z in BULB_PROFILE], 10, b.mat(material), jitter=0.02, phase=0.1)
	return b.finish()


# ------------------------------------------------------------------------------------------------------------- export

def export_fbx(obj, rel_path):
	path = os.path.join(ASSETS, rel_path.replace("/", os.sep))
	os.makedirs(os.path.dirname(path), exist_ok=True)
	for o in bpy.data.objects:
		o.select_set(False)
	obj.data.transform(EXPORT_ROT)
	obj.select_set(True)
	bpy.context.view_layer.objects.active = obj
	blend_beside.export_fbx(filepath=path, use_selection=True, object_types={'MESH'}, apply_unit_scale=True,
							 global_scale=1.0, axis_forward='-Z', axis_up='Y', mesh_smooth_type='FACE',
							 add_leaf_bones=False, bake_anim=False, path_mode='STRIP', embed_textures=False)
	obj.data.transform(EXPORT_ROT.inverted())


def write_vmdl(rel_vmdl, fbx, mesh, materials, note):
	remaps = "".join(f"""							{{
								from = "{m}.vmat"
								to = "{vmat_path(m)}"
							}},
""" for m in materials)
	text = f"""<!-- kv3 encoding:text:version{{e21c7f3c-8a33-41c5-9977-a76d3a32aa0d}} format:modeldoc30:version{{8c2d7a91-9c42-4bf0-883a-5a3b1762d4f1}} -->
// {note} - Blender/scripts/create_build_props.py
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
						global_default_material = "{vmat_path(materials[0])}"
					}},
				]
			}},
			{{
				_class = "RenderMeshList"
				children =
				[
					{{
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
				]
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
	os.makedirs(os.path.dirname(path), exist_ok=True)
	with open(path, "w", encoding="utf-8", newline="\n") as f:
		f.write(text)


def ship(obj, folder, note):
	fbx = f"{MODEL_DIR}/{folder}/{obj.name}.fbx"
	export_fbx(obj, fbx)
	vmdl = f"{MODEL_DIR}/{folder}/{obj.name}.vmdl"
	write_vmdl(vmdl, fbx, obj.name, [m.name for m in obj.data.materials], note)
	return vmdl


# ------------------------------------------------------------------------------------------------------------ prefabs

def guid(*parts):
	return str(uuid.uuid5(uuid.NAMESPACE_URL, "survivalgame2026/" + "/".join(parts)))


def renderer(rel, key, model, render_type="On", enabled=True):
	return {"__type": "Sandbox.ModelRenderer", "__guid": guid(rel, key, "renderer"), "__enabled": enabled, "Flags": 0,
			"BodyGroups": 18446744073709551615, "CreateAttachments": False, "LodOverride": None, "MaterialGroup": None,
			"MaterialOverride": None, "Materials": None, "Model": model,
			"RenderOptions": {"GameLayer": True, "OverlayLayer": False, "BloomLayer": False, "AfterUILayer": False},
			"RenderType": render_type, "Tint": "1,1,1,1"}


def child(rel, name, pos_m=(0, 0, 0), yaw=0.0, components=(), children=()):
	q = (0.0, 0.0, math.sin(math.radians(yaw) / 2), math.cos(math.radians(yaw) / 2))
	pos = ",".join(f"{v * 40.0:g}" for v in pos_m)
	return {"__guid": guid(rel, name), "__version": 2, "Flags": 0, "Name": name, "Position": pos,
			"Rotation": ",".join(f"{round(v, 6):g}" for v in q), "Scale": "1,1,1", "Tags": "", "Enabled": True,
			"NetworkMode": 1, "NetworkFlags": 0, "NetworkOrphaned": 0, "NetworkTransmit": True, "OwnerTransfer": 1,
			"Components": list(components), "Children": list(children)}


# children these props own on their prefabs; anything else (Trigger, Bulb light settings ...) is left alone
MANAGED_CHILDREN = {"Visual", "Frame", "Mattress", "Pillow", "JawA", "JawB", "Handle", "Bulb"}
DROP_PROPERTIES = {"ArmedColor", "HoldingColor", "DisarmedColor", "OnColor", "OffColor", "UnlitColor"}


def patch_prefab(name, new_children, collider_scale=None):
	rel = f"{PREFAB_DIR}/{name}.prefab"
	path = os.path.join(ASSETS, rel.replace("/", os.sep))
	doc = json.load(open(path, encoding="utf-8"))
	root = doc["RootObject"]
	kept = [c for c in root.get("Children", []) if c.get("Name") not in MANAGED_CHILDREN]
	root["Children"] = [f(rel) for f in new_children] + kept
	for comp in root.get("Components", []):
		for key in DROP_PROPERTIES & set(comp):
			del comp[key]
		if collider_scale and comp.get("__type") == "Sandbox.BoxCollider" and not comp.get("IsTrigger"):
			comp["Scale"] = collider_scale   # BuildPiece re-sizes it from SizesMeters at start; keep the asset honest
	with open(path, "w", encoding="utf-8", newline="\n") as f:
		json.dump(doc, f, indent=2)


# ------------------------------------------------------------------------------------------------------------- render

def render(objs, tag, dist, elev, ground_z):
	scene = bpy.context.scene
	scene.render.engine = 'BLENDER_EEVEE'
	scene.render.resolution_x = 900
	scene.render.resolution_y = 600
	if scene.world is None:
		world = bpy.data.worlds.new("w")
		world.use_nodes = True
		world.node_tree.nodes["Background"].inputs[0].default_value = (0.33, 0.37, 0.31, 1.0)
		scene.world = world
		sun = bpy.data.lights.new("sun", 'SUN')
		sun.energy = 4.0
		sun.angle = math.radians(4.0)
		so = bpy.data.objects.new("sun", sun)
		scene.collection.objects.link(so)
		so.rotation_euler = (math.radians(50.0), 0.0, math.radians(-35.0))
		cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
		scene.collection.objects.link(cam)
		scene.camera = cam
	ground = bpy.data.objects.get("ground")
	if ground is None:
		bpy.ops.mesh.primitive_plane_add(size=30.0)
		ground = bpy.context.active_object
		ground.name = "ground"
		gm = bpy.data.materials.new("ground")
		gm.use_nodes = True
		gm.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.27, 0.36, 0.2, 1.0)
		ground.data.materials.append(gm)
	ground.location.z = ground_z - 0.001
	for o in bpy.data.objects:
		if o.type == 'MESH' and o.name != "ground":
			o.hide_render = o not in objs
	pts = [o.matrix_world @ v.co for o in objs for v in o.data.vertices]
	lo = Vector((min(p.x for p in pts), min(p.y for p in pts), min(p.z for p in pts)))
	hi = Vector((max(p.x for p in pts), max(p.y for p in pts), max(p.z for p in pts)))
	centre = (lo + hi) * 0.5
	a = math.radians(-35.0)
	cam = scene.camera
	cam.location = centre + Vector((math.cos(a) * dist, math.sin(a) * dist, elev))
	cam.rotation_euler = (centre - cam.location).to_track_quat('-Z', 'Y').to_euler()
	os.makedirs(RENDER_DIR, exist_ok=True)
	scene.render.filepath = os.path.join(RENDER_DIR, f"{tag}.png")
	bpy.ops.render.render(write_still=True)


def stats(obj):
	tris = sum(len(p.vertices) - 2 for p in obj.data.polygons)
	xs = [v.co.x for v in obj.data.vertices]
	ys = [v.co.y for v in obj.data.vertices]
	zs = [v.co.z for v in obj.data.vertices]
	return f"{tris} tris, x {min(xs):.3f}..{max(xs):.3f}  y {min(ys):.3f}..{max(ys):.3f}  z {min(zs):.3f}..{max(zs):.3f} m"


def posed(obj, matrix):
	"""A render-only copy of a moving part at a pose (the shipped mesh stays in its own frame)."""
	dup = obj.copy()
	dup.data = obj.data.copy()
	dup.name = obj.name + "_posed"
	bpy.context.scene.collection.objects.link(dup)
	dup.matrix_world = matrix
	return dup


def main():
	bpy.ops.wm.read_factory_settings(use_empty=True)
	rng = np.random.default_rng(3011)
	for name, fn in (("props_iron", tex_iron), ("props_fur", tex_fur), ("props_linen", tex_linen), ("props_glass", tex_glass)):
		save_png(name, fn(rng))
		write_vmat(name)
	for name in KIT:
		img = bpy.data.images.load(os.path.join(ASSETS, KIT_MAT_DIR.replace("/", os.sep), name + ".png"))
		img.name = name

	# bed
	bed = build_bed(31)
	bed_vmdl = ship(bed, "bed", "plank bed: frame, mattress, fur, pillow")
	patch_prefab("bed", [lambda rel: child(rel, "Visual", components=[renderer(rel, "Visual", bed_vmdl)])],
				 collider_scale=f"{BED_SIZE_M[0] * 40:g},{BED_SIZE_M[1] * 40:g},{BED_SIZE_M[2] * 40:g}")
	print(f"[props] bed: {stats(bed)}")

	# bear traps: base + one jaw mesh per size
	traps = {}
	for size, scale, half_h in (("small", 1.0, 0.03), ("large", 2.0, 0.04)):
		base = build_trap_base(f"bear_trap_{size}_base", scale, half_h, 41)
		jaw = build_trap_jaw(f"bear_trap_{size}_jaw", scale, 42)
		base_vmdl = ship(base, "bear_trap", f"{size} bear trap base")
		jaw_vmdl = ship(jaw, "bear_trap", f"{size} bear trap jaw (origin = hinge axis, engine X)")
		hinge = trap_dims(scale, half_h)["hinge"]
		patch_prefab(f"trap_{size}", [
			lambda rel, v=base_vmdl: child(rel, "Visual", components=[renderer(rel, "Visual", v)]),
			lambda rel, v=jaw_vmdl, h=hinge: child(rel, "JawA", (0, 0, h), components=[renderer(rel, "JawA", v)]),
			lambda rel, v=jaw_vmdl, h=hinge: child(rel, "JawB", (0, 0, h), yaw=180.0, components=[renderer(rel, "JawB", v)]),
		])
		traps[size] = (base, jaw, hinge)
		print(f"[props] {base.name}: {stats(base)}")
		print(f"[props] {jaw.name}: {stats(jaw)}")

	# lever
	lbase = build_lever_base(51)
	handle = build_lever_handle(52)
	lbase_vmdl = ship(lbase, "circuit_lever", "lever block and plate")
	handle_vmdl = ship(handle, "circuit_lever", "lever handle (origin = pivot, axle along engine Y)")
	patch_prefab("circuit_lever", [
		lambda rel: child(rel, "Visual", components=[renderer(rel, "Visual", lbase_vmdl)]),
		lambda rel: child(rel, "Handle", (0, 0, LEVER_PIVOT_Z), components=[renderer(rel, "Handle", handle_vmdl)]),
	])
	print(f"[props] lever: {stats(lbase)} / handle {stats(handle)}")

	# light: foot + glass bulb + glow shell (the Bulb child is where CircuitLight puts its point light)
	foot = build_light_base(61)
	glass = build_bulb("circuit_light_bulb", 1.0, "props_glass", 62)
	glow = build_bulb("circuit_light_glow", 1.04, "props_glass", 62)
	foot_vmdl = ship(foot, "circuit_light", "light foot and socket")
	glass_vmdl = ship(glass, "circuit_light", "light bulb glass (origin = bulb centre)")
	glow_vmdl = ship(glow, "circuit_light", "light bulb glow shell: CircuitLight shows it lit, unlit tint material")
	patch_prefab("circuit_light", [
		lambda rel: child(rel, "Visual", components=[renderer(rel, "Visual", foot_vmdl)]),
		lambda rel: child(rel, "Bulb", (0, 0, BULB_CENTRE_Z), components=[renderer(rel, "Bulb", glass_vmdl, render_type="Off")],
						  children=[child(rel, "Glow", components=[renderer(rel, "Glow", glow_vmdl, render_type="Off", enabled=False)])]),
	])
	print(f"[props] light: {stats(foot)} / bulb {stats(glass)}")

	# previews (moving parts posed in the piece frame)
	render([bed], "bed", 2.6, 1.3, -BED_SIZE_M[2] / 2)
	for size, (base, jaw, hinge) in traps.items():
		s = 1.0 if size == "small" else 2.0
		open_a = posed(jaw, Matrix.Translation((0, 0, hinge)))
		open_b = posed(jaw, Matrix.Translation((0, 0, hinge)) @ Matrix.Rotation(math.pi, 4, 'Z'))
		render([base, open_a, open_b], f"trap_{size}_open", 1.0 * s, 0.6 * s, base.data.vertices[0].co.z * 0 - (0.03 if s == 1 else 0.04))
		close = math.radians(84)
		shut_a = posed(jaw, Matrix.Translation((0, 0, hinge)) @ Matrix.Rotation(close, 4, 'X'))
		shut_b = posed(jaw, Matrix.Translation((0, 0, hinge)) @ Matrix.Rotation(math.pi, 4, 'Z') @ Matrix.Rotation(close, 4, 'X'))
		render([base, shut_a, shut_b], f"trap_{size}_shut", 1.0 * s, 0.6 * s, -(0.03 if s == 1 else 0.04))
	h_on = posed(handle, Matrix.Translation((0, 0, LEVER_PIVOT_Z)) @ Matrix.Rotation(math.radians(35), 4, 'Y'))
	render([lbase, h_on], "circuit_lever", 0.7, 0.35, -0.15)
	bulb_posed = posed(glass, Matrix.Translation((0, 0, BULB_CENTRE_Z)))
	render([foot, bulb_posed], "circuit_light", 0.7, 0.35, -0.15)


main()
