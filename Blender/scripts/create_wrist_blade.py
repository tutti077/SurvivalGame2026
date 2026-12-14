"""Wrist Blade augment: the blade that drives out of the top of each forearm (Mark 2026-12-02: "dagger/blades come out
of the tops of their arms, like from their forearms").

    "C:/Program Files/Blender Foundation/Blender 5.1/blender.exe" -b --python "Blender/scripts/create_wrist_blade.py"

Writes, under Assets/models/player/wrist_blade/:
  wrist_blade_v1.fbx / .blend   one mesh, wrist_blade_v1
  wrist_blade_v1.vmdl           import_scale 0.4 (40 u/m, the pawn's scale)
  wrist_blade_v1.png / .vmat    256 x 256 atlas (steel flats, bright edge bevels, dark fuller, black slot collar), pixel_lit

Conventions (read by PlayerAnimation.WristBlade.cs - no per-model angles there):
  * engine +X = along the blade toward the tip (the forearm's elbow-to-hand direction, on past the fist);
  * engine +Z = out of the top of the forearm; the blade lies flat on it, edges to the sides;
  * origin at the blade's root, where it leaves the arm: the code grows the blade along +X from there (scale 0 -> 1) as it
    deploys and back as it retracts, so nothing pokes out at the elbow.
Modelled on Blender +X / +Z; the export turns the mesh -90 deg about Z like the grapple gear (Blender +X lands on engine
+Y otherwise).

Look: a long leaf-shaped dagger blade, diamond section with a shallow fuller, a sloped tip, and at its root a dark slotted
collar half sunk into the arm (the implant's mouth). Faceted, every station a different length and width so no two faces
match.
"""
import bpy, bmesh, math, os, struct, zlib
import sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import blend_beside  # every FBX gets an editable .blend of the same name beside it
import numpy as np
from mathutils import Vector, Matrix

ROOT = r"M:\s&box\Projects\SurvivalGame2026"
MODEL_REL = "models/player/wrist_blade"
MODEL_DIR = os.path.join(ROOT, "Assets", *MODEL_REL.split("/"))
NAME = "wrist_blade_v1"
SEED = 35

BLADE_LENGTH = 0.40          # root to tip (m)
TEX = 256
REGIONS = {                  # x0, y0, w, h in texels (image row 0 = top)
	"flat": (0, 0, 128, 128),
	"edge": (128, 0, 128, 64),
	"fuller": (128, 64, 128, 64),
	"collar": (0, 128, 128, 128),
	"slot": (128, 128, 128, 128),
}
STEEL = (150, 156, 166)
EDGE = (206, 212, 220)
FULLER = (92, 98, 110)
COLLAR = (48, 50, 58)
SLOT = (22, 20, 24)


# ---------------------------------------------------------------- textures
def value_noise(rng, h, w, cells):
	grid = rng.random((cells + 1, cells + 1))
	ys = np.linspace(0, cells, h, endpoint=False)
	xs = np.linspace(0, cells, w, endpoint=False)
	y0 = np.floor(ys).astype(int); x0 = np.floor(xs).astype(int)
	fy = (ys - y0)[:, None]; fx = (xs - x0)[None, :]
	a = grid[y0][:, x0]; b = grid[y0][:, x0 + 1]; c = grid[y0 + 1][:, x0]; d = grid[y0 + 1][:, x0 + 1]
	return (a * (1 - fx) + b * fx) * (1 - fy) + (c * (1 - fx) + d * fx) * fy


def fill(img, region, tone, noise, amount):
	x0, y0, w, h = REGIONS[region]
	img[y0:y0 + h, x0:x0 + w, :3] = np.array(tone, float)[None, None, :] + (noise[:h, :w, None] - 0.5) * amount


def make_atlas():
	rng = np.random.default_rng(SEED)
	img = np.zeros((TEX, TEX, 4), np.float64)
	img[..., 3] = 255

	# Steel flats: a long brushed grain (stretched noise) and a few faint scratches across it.
	grain = value_noise(rng, 128, 128, 5) * 0.5 + np.repeat(rng.random((128, 1)), 128, axis=1) * 0.5
	fill(img, "flat", STEEL, grain, 26.0)
	x0, y0, w, h = REGIONS["flat"]
	for _ in range(9):
		r = int(rng.integers(4, h - 4)); c = int(rng.integers(0, w - 30)); n = int(rng.integers(10, 30))
		img[y0 + r, x0 + c:x0 + c + n, :3] += 18.0

	# Edge bevels: bright honed steel, fine streaks along the edge.
	fill(img, "edge", EDGE, np.repeat(rng.random((64, 1)), 128, axis=1), 22.0)

	# Fuller: the darker groove down the middle, a mottle of temper colour.
	n = value_noise(rng, 64, 128, 8)
	fill(img, "fuller", FULLER, n, 20.0)
	x0, y0, w, h = REGIONS["fuller"]
	img[y0:y0 + h, x0:x0 + w, :3] += (n > 0.72)[:, :, None] * np.array((10.0, 4.0, 14.0))

	# Collar: dark gunmetal with lighter worn rims and a row of rivet dots.
	n = value_noise(rng, 128, 128, 9)
	fill(img, "collar", COLLAR, n, 20.0)
	x0, y0, w, h = REGIONS["collar"]
	img[y0:y0 + h, x0:x0 + w, :3] += (n > 0.68)[:, :, None] * 16.0
	for col in range(8, w, 20):
		img[y0 + 60:y0 + 66, x0 + col:x0 + col + 6, :3] = (96, 98, 106)

	# Slot: near black with a faint wet sheen (the implant's mouth).
	n = value_noise(rng, 128, 128, 11)
	fill(img, "slot", SLOT, n, 12.0)
	return np.clip(img, 0, 255).astype(np.uint8)


def write_png(path, rgba):
	h, w, _ = rgba.shape
	raw = b"".join(b"\x00" + rgba[y].tobytes() for y in range(h))

	def chunk(tag, data):
		c = struct.pack(">I", len(data)) + tag + data
		return c + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF)

	png = (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 6, 0, 0, 0))
		   + chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b""))
	with open(path, "wb") as f:
		f.write(png)


# ---------------------------------------------------------------- mesh builder
class Builder:
	def __init__(self, seed):
		self.bm = bmesh.new()
		self.uv = self.bm.loops.layers.uv.new("UVMap")
		self.rng = np.random.default_rng(seed)

	def face(self, pts, uvs):
		verts = [self.bm.verts.new(Vector(p)) for p in pts]
		try:
			f = self.bm.faces.new(verts)
		except ValueError:
			return None
		for loop, uv in zip(f.loops, uvs):
			loop[self.uv].uv = uv
		return f

	def flat(self, pts, region):
		"""One face in one region, its UVs spread over a patch of it so point sampling shows the grain."""
		x0, y0, w, h = REGIONS[region]
		cx = x0 + 10 + self.rng.random() * (w - 20)
		cy = y0 + 10 + self.rng.random() * (h - 20)
		uvs = []
		for p in pts:
			u = cx + (p[0] * 90.0) % 14.0 - 7.0
			v = cy + (p[1] * 160.0 + p[2] * 160.0) % 14.0 - 7.0
			uvs.append((u / TEX, 1.0 - v / TEX))
		return self.face(pts, uvs)

	def to_object(self, name):
		bmesh.ops.remove_doubles(self.bm, verts=self.bm.verts, dist=1e-6)
		bmesh.ops.recalc_face_normals(self.bm, faces=self.bm.faces)
		me = bpy.data.meshes.new(name)
		self.bm.to_mesh(me)
		self.bm.free()
		me.update()
		obj = bpy.data.objects.new(name, me)
		bpy.context.scene.collection.objects.link(obj)
		return obj


def build_blade():
	b = Builder(SEED + 1)
	L = BLADE_LENGTH
	# Stations along the blade (x, half width, half thickness at the spine, fuller half width): uneven spacing, the leaf
	# swelling a little past the middle before the sloped point.
	stations = [
		(0.000, 0.017, 0.0075, 0.004),
		(0.055, 0.019, 0.0072, 0.005),
		(0.140, 0.021, 0.0068, 0.0055),
		(0.225, 0.0225, 0.0062, 0.005),
		(0.300, 0.020, 0.0055, 0.004),
		(0.352, 0.013, 0.0042, 0.0),
	]
	tip = (L, 0.0, 0.0)
	lift = 0.004  # the blade rides just above the collar's centre line
	rings = []
	for x, hw, ht, fw in stations:
		jit = 1.0 + (b.rng.random() - 0.5) * 0.06
		# Section from +Y edge round: edge, upper bevel, upper fuller lip, fuller centre, ... (diamond with a groove)
		pts = [
			(x, hw * jit, lift),
			(x, hw * 0.55, lift + ht * 0.8),
			(x, fw, lift + ht),
			(x, 0.0, lift + ht * (0.65 if fw > 0 else 1.0)),
			(x, -fw, lift + ht),
			(x, -hw * 0.55, lift + ht * 0.8),
			(x, -hw * jit, lift),
			(x, -hw * 0.55, lift - ht * 0.8),
			(x, -fw, lift - ht),
			(x, 0.0, lift - ht * (0.65 if fw > 0 else 1.0)),
			(x, fw, lift - ht),
			(x, hw * 0.55, lift - ht * 0.8),
		]
		rings.append(pts)
	regions = ["edge", "flat", "fuller", "fuller", "flat", "edge", "edge", "flat", "fuller", "fuller", "flat", "edge"]
	n = 12
	for k in range(len(rings) - 1):
		for i in range(n):
			j = (i + 1) % n
			b.flat([rings[k][i], rings[k][j], rings[k + 1][j], rings[k + 1][i]], regions[i])
	last = rings[-1]
	for i in range(n):
		j = (i + 1) % n
		b.flat([last[i], last[j], (tip[0], tip[1], tip[2] + lift)], "edge" if regions[i] == "edge" else "flat")
	b.flat(rings[0][::-1], "slot")

	# Collar at the root: a squat eight-sided ring the blade leaves through, half sunk below the origin (into the arm).
	angles = [math.radians(a) for a in (0, 38, 92, 141, 180, 222, 268, 317)]
	def ring(x, ry, rz, dz):
		return [(x, math.cos(a) * ry, math.sin(a) * rz + dz) for a in angles]
	back = ring(-0.026, 0.030, 0.016, -0.006)
	front = ring(0.012, 0.034, 0.019, -0.002)
	lip = ring(0.018, 0.026, 0.013, 0.0)
	m = len(angles)
	for i in range(m):
		j = (i + 1) % m
		b.flat([back[i], back[j], front[j], front[i]], "collar")
		b.flat([front[i], front[j], lip[j], lip[i]], "collar")
	b.flat(back[::-1], "collar")
	b.flat(lip, "slot")
	return b.to_object(NAME)


VMDL = """<!-- kv3 encoding:text:version{{e21c7f3c-8a33-41c5-9977-a76d3a32aa0d}} format:modeldoc30:version{{8c2d7a91-9c42-4bf0-883a-5a3b1762d4f1}} -->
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
							{{
								from = "{name}.vmat"
								to = "{rel}/{name}.vmat"
							}},
						]
						use_global_default = false
						global_default_material = "{rel}/{name}.vmat"
					}},
				]
			}},
			{{
				_class = "RenderMeshList"
				children =
				[
					{{
						_class = "RenderMeshFile"
						name = "{name}_lod0"
						filename = "{rel}/{name}.fbx"
						import_translation = [ 0.0, 0.0, 0.0 ]
						import_rotation = [ 0.0, 0.0, 0.0 ]
						import_scale = 0.4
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
"""

VMAT = """Layer0
{{
	shader "shaders/pixel_lit.shader"

	PixelRoughness "0.350"
	TextureColor "{rel}/{name}.png"
}}
"""

EXPORT_YAW = Matrix.Rotation(math.radians(-90.0), 4, 'Z')


def main():
	for o in list(bpy.data.objects):
		bpy.data.objects.remove(o, do_unlink=True)
	bpy.context.scene.unit_settings.system = 'METRIC'
	bpy.context.scene.unit_settings.scale_length = 1.0
	os.makedirs(MODEL_DIR, exist_ok=True)

	write_png(os.path.join(MODEL_DIR, NAME + ".png"), make_atlas())
	with open(os.path.join(MODEL_DIR, NAME + ".vmat"), "w", newline="\n") as f:
		f.write(VMAT.format(rel=MODEL_REL, name=NAME))

	mat = bpy.data.materials.new(NAME)
	obj = build_blade()
	obj.data.materials.append(mat)
	obj.data.transform(EXPORT_YAW)
	obj.data.update()

	for o in bpy.data.objects:
		o.select_set(False)
	obj.select_set(True)
	bpy.context.view_layer.objects.active = obj
	blend_beside.export_fbx(filepath=os.path.join(MODEL_DIR, NAME + ".fbx"), use_selection=True,
							 global_scale=1.0, apply_unit_scale=True, object_types={'MESH'},
							 mesh_smooth_type='OFF', path_mode='STRIP', embed_textures=False)
	with open(os.path.join(MODEL_DIR, NAME + ".vmdl"), "w", newline="\n") as f:
		f.write(VMDL.format(name=NAME, rel=MODEL_REL))
	d = obj.dimensions
	print(f"[wrist_blade] {obj.name}: verts={len(obj.data.vertices)} faces={len(obj.data.polygons)} dims={d.x:.3f} x {d.y:.3f} x {d.z:.3f} m")


main()
