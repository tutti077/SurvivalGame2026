"""Skiff: the Clover Hills starter hovercraft (Mark 2026-12-13). A leaf-shaped open plank deck on two sled runners, nose
beams that swoop forward and down, a floral levite drive under the middle of the deck (rotor, faceted core, six wooden
petals that hang closed as a bud and open when it runs) and a steering station at the stern (post, T-bar tiller, hand
crank, a linkage rod to the drive). Wood, plant fiber rope, bone, cloth and levite only.

    "C:/Program Files/Blender Foundation/Blender 5.1/blender.exe" -b --python Blender/scripts/create_skiff.py

Writes Assets/models/vehicles/skiff/ (each .fbx with its .vmdl and .blend):
    skiff_hull          deck planks, leaf rails, cross beams, ribs, runners, nose beams, lashings, two banners
    skiff_supports      the construction trestles and props (only shown while the blueprint is being built)
    skiff_column        the steering post with its braces and the crank bearing
    skiff_tiller        the T-bar, origin = its pivot on the post top (yaws with the steering, tilts with the throttle)
    skiff_crank         the hand crank, origin on its axle (turns about Y)
    skiff_linkage       the rod from the post to the drive, origin at the post (yaws a little with the steering)
    skiff_drive_mount   the collar and struts that hang the drive under the deck
    skiff_rotor         the flat rotor disc, origin = its centre (spins about Z)
    skiff_core          the levite core, origin = its top (spins slowly the other way)
    skiff_petal         one petal, origin = its hinge, local +X = away from the drive's axis, hanging down closed
    skiff_wood / _rope / _bone / _cloth .png + .vmat   (256 / 128 px, pixel_lit, point sampled, flat shaded)
plus Assets/prefabs/build/vehicle_skiff.prefab (the Vehicle and every tuning number; the direct children named Part_*
are the parts of data/build_pieces.json's vehicleParts) and renders in Blender/renders/skiff/.

Blender metres, +X = forward, +Y = left, origin = the middle of the deck top. vmdls import at 0.4 (40 u/m).
"""
import bpy, math, os, sys, struct, zlib, uuid, json, random
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import blend_beside
import numpy as np
from mathutils import Vector, Matrix

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
ASSET_REL = "models/vehicles/skiff"
OUT_DIR = os.path.join(ROOT, "Assets", "models", "vehicles", "skiff")
PREFAB_PATH = os.path.join(ROOT, "Assets", "prefabs", "build", "vehicle_skiff.prefab")
RENDER_DIR = os.path.join(ROOT, "Blender", "renders", "skiff")
LEVITE_PNG = os.path.join(ROOT, "Assets", "materials", "environment", "shared", "levite.png")
LEVITE_VMAT = "materials/environment/shared/levite.vmat"
UNITS_PER_M = 40.0

WOOD, ROPE, BONE, CLOTH, LEVITE = "skiff_wood", "skiff_rope", "skiff_bone", "skiff_cloth", "levite"
# metres one texture tile covers (128 texels / m)
TILE = {WOOD: 2.0, ROPE: 1.0, BONE: 1.0, CLOTH: 1.0, LEVITE: 2.0}

# ------------------------------------------------------------------------------------------------ dimensions (metres)
# 8 m x 3 m over all (Mark 2026-12-13: "Can you make it 8m x 3m instead?"): 7 m of deck, the nose beams reach 1 m further
STERN_X, BOW_X = -3.6, 3.4          # the plank deck
NOSE_X = 4.4                        # the tip of the nose beams
HALF_WIDTH = 1.5
RUNNER_Y = 0.84
RUNNER_X = 2.8                      # the flat of the runners reaches this far fore and aft
RUNNER_BOTTOM = -0.85               # what the parked hull stands on (the prefab's HoverHullBottomMeters)
SUPPORT_LIFT = 0.5                  # how far the trestles hold the runners off the ground while it is built
RIB_X = (-2.7, -1.9, -1.1, 1.1, 1.9, 2.6)   # none at the middle: the open petals sweep there
STRINGER_Y = (0.45, 1.0)
COL_X = -2.2                        # the steering post
POST_TOP = 0.97
CRANK_POS = Vector((0.0, 0.12, 0.72))     # on the post, relative to it
SEAT_X = -2.65                      # the captain stands behind the tiller
DRIVE_Z = -0.16                     # the drive assembly's pivot under the deck
DRIVE_SCALE = 1.4                   # rotor, core, petals and collar are modelled for a small drive and scaled up
HINGE_R = 0.2 * DRIVE_SCALE         # petal hinges round the drive axis
PETAL_LEN = 0.40                    # before DRIVE_SCALE
PETALS = 6
HOVER_HEIGHT_M = 3.05               # 10 ft


def deck_half_width(x):
	"""The leaf: widest a little aft of the middle, tapering to both ends."""
	t = min(1.0, max(0.0, (x - STERN_X) / (BOW_X - STERN_X)))
	return HALF_WIDTH * max(0.0, math.sin(math.pi * t ** 0.8)) ** 0.55


# ---------------------------------------------------------------------------------------------------------- textures
def write_png(path, rgba):
	h, w, _ = rgba.shape
	raw = b"".join(b"\x00" + rgba[y].tobytes() for y in range(h))

	def chunk(tag, data):
		c = struct.pack(">I", len(data)) + tag + data
		return c + struct.pack(">I", zlib.crc32(tag + data) & 0xFFFFFFFF)

	with open(path, "wb") as f:
		f.write(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 6, 0, 0, 0))
				+ chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b""))


def save_tex(name, rgb):
	img = np.zeros(rgb.shape[:2] + (4,), np.uint8)
	img[..., :3] = np.clip(rgb, 0, 255).astype(np.uint8)
	img[..., 3] = 255
	write_png(os.path.join(OUT_DIR, name + ".png"), img)


def make_wood(size=256):
	"""Weathered grey-brown wood, grain along U: long streaks, a few darker grain lines, some knots. Tiles both ways."""
	rng = np.random.default_rng(31)
	base = np.array([124, 96, 66], float)
	rows = rng.normal(0, 1, size)
	rows = (rows + np.roll(rows, 1) + np.roll(rows, -1)) / 3.0
	streak = rng.normal(0, 1, (size, size // 16)).repeat(16, 1)
	streak = (streak + np.roll(streak, 5, 1)) * 0.5
	tone = 1.0 + rows[:, None] * 0.10 + streak * 0.035
	img = base[None, None, :] * tone[..., None]
	for _ in range(22):   # grain lines
		y = rng.integers(0, size)
		x0 = rng.integers(0, size)
		length = rng.integers(40, 180)
		dark = rng.uniform(0.72, 0.88)
		for i in range(length):
			x = (x0 + i) % size
			yy = (y + int(math.sin(i * 0.05 + y) * 1.5)) % size
			img[yy, x] *= dark
	for _ in range(5):    # knots
		cy, cx = rng.integers(0, size, 2)
		for dy in range(-4, 5):
			for dx in range(-7, 8):
				d = math.hypot(dx / 7.0, dy / 4.0)
				if d <= 1.0:
					img[(cy + dy) % size, (cx + dx) % size] *= 0.62 + 0.3 * d
	img[..., 2] *= 0.96
	save_tex(WOOD, img + rng.normal(0, 2.5, (size, size, 1)))


def make_rope(size=128):
	"""Plant fiber cord wound round a joint: turns across U (8 px a turn), a twist line through each, frayed speckle."""
	rng = np.random.default_rng(32)
	yy, xx = np.mgrid[0:size, 0:size]
	turn = (xx % 8) / 8.0
	shade = 0.72 + 0.32 * np.sin(turn * math.pi)
	twist = ((xx + yy // 2) % 4 == 0) * -0.08
	base = np.array([176, 150, 96], float)
	img = base[None, None, :] * (shade + twist + rng.normal(0, 0.03, (size, size)))[..., None]
	save_tex(ROPE, img)


def make_bone(size=128):
	rng = np.random.default_rng(33)
	blot = rng.normal(0, 1, (size // 8, size // 8)).repeat(8, 0).repeat(8, 1)
	blot = (blot + np.roll(blot, 3, 0) + np.roll(blot, 3, 1)) / 3.0
	base = np.array([214, 204, 176], float)
	img = base[None, None, :] * (1.0 + blot * 0.05 + rng.normal(0, 0.02, (size, size)))[..., None]
	for _ in range(14):   # hairline cracks along U
		y = rng.integers(0, size)
		x0 = rng.integers(0, size)
		for i in range(rng.integers(12, 50)):
			img[(y + (i // 9) % 2) % size, (x0 + i) % size] *= 0.80
	save_tex(BONE, img)


def make_cloth(size=128):
	"""Faded madder-red weave with two pale ochre bands."""
	rng = np.random.default_rng(34)
	yy, xx = np.mgrid[0:size, 0:size]
	weave = 1.0 + (((xx + yy) % 2) * 0.07 - 0.035) + ((yy % 4 == 0) * -0.05)
	img = np.array([150, 62, 44], float)[None, None, :] * weave[..., None]
	band = ((yy % 64) >= 44) & ((yy % 64) < 54)
	img[band] = np.array([204, 170, 96], float) * weave[band][..., None]
	blot = rng.normal(0, 1, (size // 16, size // 16)).repeat(16, 0).repeat(16, 1)
	save_tex(CLOTH, img * (1.0 + blot * 0.04)[..., None] + rng.normal(0, 2.0, (size, size, 1)))


def write_vmat(name, roughness, note):
	text = f"""// {note} - Blender/scripts/create_skiff.py
Layer0
{{
	shader "shaders/pixel_lit.shader"

	PixelRoughness "{roughness:.3f}"
	PixelFlatShading "1.000"
	PixelTexCoordScale "[1.000 1.000]"
	TextureColor "{ASSET_REL}/{name}.png"
}}
"""
	with open(os.path.join(OUT_DIR, name + ".vmat"), "w", encoding="utf-8", newline="\n") as f:
		f.write(text)


MATS = {}


def blender_material(name, png, roughness):
	mat = bpy.data.materials.new(name)
	mat.use_nodes = True
	bsdf = mat.node_tree.nodes.get("Principled BSDF")
	tex = mat.node_tree.nodes.new("ShaderNodeTexImage")
	tex.image = bpy.data.images.load(png)
	tex.interpolation = 'Closest'
	mat.node_tree.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
	bsdf.inputs["Roughness"].default_value = roughness
	MATS[name] = mat


# ------------------------------------------------------------------------------------------------------ mesh builder
class Mesh:
	"""Faceted polygon soup with a material per face. UVs run along each primitive's long axis (the wood grain) at
	TILE metres a tile, from a random offset per primitive so no two planks show the same piece of texture."""

	def __init__(self, seed):
		self.verts, self.faces, self.uvs, self.mats = [], [], [], []
		self.rng = random.Random(seed)

	def face(self, pts, uvs, mat, away_from):
		pts = [Vector(p) for p in pts]
		n = (pts[1] - pts[0]).cross(pts[2] - pts[0])
		c = sum(pts, Vector()) / len(pts)
		if n.dot(c - Vector(away_from)) < 0:
			pts.reverse()
			uvs = list(reversed(uvs))
		base = len(self.verts)
		self.verts.extend(pts)
		self.faces.append(tuple(range(base, base + len(pts))))
		self.uvs.append([tuple(u) for u in uvs])
		self.mats.append(mat)

	def obox(self, c, ax, ay, az, half, mat, taper=1.0):
		"""A box on the frame (ax, ay, az), grain along ax. taper < 1 narrows the +ax end (ay and az)."""
		c = Vector(c)
		ax, ay, az = Vector(ax).normalized(), Vector(ay).normalized(), Vector(az).normalized()
		tile = TILE[mat]
		ou, ov = self.rng.random(), self.rng.random()
		axes = (ax, ay, az)

		def corner(s):
			k = taper if s[0] > 0 else 1.0
			return c + ax * (s[0] * half[0]) + ay * (s[1] * half[1] * k) + az * (s[2] * half[2] * k)

		for n in range(3):
			a, b = [i for i in range(3) if i != n]
			u_axis, v_axis = (a, b) if n != 0 else (1, 2)
			for sign in (-1, 1):
				pts = []
				for sa, sb in ((-1, -1), (1, -1), (1, 1), (-1, 1)):
					s = [0, 0, 0]
					s[n], s[a], s[b] = sign, sa, sb
					pts.append(corner(s))
				uvs = [((p - c).dot(axes[u_axis]) / tile + ou, (p - c).dot(axes[v_axis]) / tile + ov) for p in pts]
				self.face(pts, uvs, mat, c)

	def box(self, c, size, mat):
		self.obox(c, (1, 0, 0), (0, 1, 0), (0, 0, 1), (size[0] / 2, size[1] / 2, size[2] / 2), mat)

	def beam(self, a, b, width, thick, mat, up=(0, 0, 1), taper=1.0, extend=0.0):
		a, b = Vector(a), Vector(b)
		ax = (b - a).normalized()
		ay = Vector(up).cross(ax)
		if ay.length < 1e-4:
			ay = Vector((0, 1, 0)).cross(ax)
		ay.normalize()
		az = ax.cross(ay)
		a2, b2 = a - ax * extend, b + ax * extend
		self.obox((a2 + b2) / 2, ax, ay, az, ((b2 - a2).length / 2, width / 2, thick / 2), mat, taper)

	def chain(self, pts, width, thick, mat, up=(0, 0, 1), taper_to=1.0):
		"""Beams through `pts`, each running a little into the next, narrowing to `taper_to` × the size at the end."""
		n = len(pts) - 1
		for i in range(n):
			k0 = 1.0 + (taper_to - 1.0) * (i / n)
			k1 = 1.0 + (taper_to - 1.0) * ((i + 1) / n)
			self.beam(pts[i], pts[i + 1], width * k0, thick * k0, mat, up, taper=k1 / k0, extend=min(width, thick) * 0.3)

	def tube(self, a, b, r, mat, segs=6, r2=None, caps=True):
		a, b = Vector(a), Vector(b)
		r2 = r if r2 is None else r2
		ax = (b - a).normalized()
		ref = Vector((0, 0, 1)) if abs(ax.z) < 0.9 else Vector((1, 0, 0))
		ay = ref.cross(ax).normalized()
		az = ax.cross(ay)
		tile = TILE[mat]
		ou = self.rng.random()
		length = (b - a).length
		ring_a = [a + (ay * math.cos(2 * math.pi * s / segs) + az * math.sin(2 * math.pi * s / segs)) * r for s in range(segs)]
		ring_b = [b + (ay * math.cos(2 * math.pi * s / segs) + az * math.sin(2 * math.pi * s / segs)) * r2 for s in range(segs)]
		arc = 2 * math.pi * max(r, r2) / segs
		mid = (a + b) / 2
		for s in range(segs):
			t = (s + 1) % segs
			v0, v1 = s * arc / tile, (s + 1) * arc / tile
			self.face([ring_a[s], ring_b[s], ring_b[t], ring_a[t]],
					  [(ou, v0), (ou + length / tile, v0), (ou + length / tile, v1), (ou, v1)], mat, mid)
		if caps:
			for ring, centre in ((ring_a, a), (ring_b, b)):
				self.face(ring, [((p - centre).dot(ay) / tile + ou, (p - centre).dot(az) / tile + ou) for p in ring], mat, mid)

	def lash(self, c, axis, size, turns=0.09):
		"""A rope wrap round a joint: a short fat sleeve along `axis` (`size` = the beam's width and thickness there)."""
		axis = Vector(axis).normalized()
		up = Vector((0, 0, 1)) if abs(axis.z) < 0.9 else Vector((1, 0, 0))
		ay = up.cross(axis).normalized()
		az = axis.cross(ay)
		self.obox(c, axis, ay, az, (turns / 2, size[0] / 2 + 0.012, size[1] / 2 + 0.012), ROPE)

	def to_object(self, name):
		me = bpy.data.meshes.new(name)
		me.from_pydata([v[:] for v in self.verts], [], self.faces)
		me.update()
		used = []
		for m in self.mats:
			if m not in used:
				used.append(m)
		for m in used:
			me.materials.append(MATS[m])
		uv = me.uv_layers.new(name="UVMap")
		for poly, face_uvs, m in zip(me.polygons, self.uvs, self.mats):
			poly.use_smooth = False
			poly.material_index = used.index(m)
			for li, u in zip(poly.loop_indices, face_uvs):
				uv.data[li].uv = u
		obj = bpy.data.objects.new(name, me)
		bpy.context.scene.collection.objects.link(obj)
		obj["skiff_materials"] = ",".join(used)
		return obj


# --------------------------------------------------------------------------------------------------------- the parts
def leaf_span(y, margin=0.12):
	"""The x range over which the leaf is wider than y + margin (where a lengthwise beam at y stays under the deck)."""
	xs = [STERN_X + i * 0.05 for i in range(int((BOW_X - STERN_X) / 0.05) + 1)]
	inside = [x for x in xs if deck_half_width(x) > y + margin]
	return inside[0], inside[-1]


def build_hull():
	m = Mesh(1)
	rng = m.rng
	# deck: cross planks, each as long as the leaf is wide there, tops at z 0 (a few sit a hair low)
	plank, gap = 0.24, 0.018
	x = STERN_X + plank / 2
	while x + plank / 2 <= BOW_X + 1e-3:
		half = max(0.14, deck_half_width(x) + rng.uniform(-0.02, 0.04))
		drop = rng.choice((0.0, 0.0, 0.004, 0.008))
		skew = rng.uniform(-0.02, 0.02)
		m.obox((x, skew, -0.0225 - drop), (0, 1, 0), (1, 0, 0), (0, 0, 1), (half, plank / 2, 0.0225), WOOD)
		x += plank + gap

	# the leaf's rim under the plank ends, both sides, meeting at stem and stern
	stations = [STERN_X - 0.04 + i * (BOW_X - STERN_X + 0.08) / 18 for i in range(19)]
	for side in (-1, 1):
		pts = [Vector((sx, side * max(0.05, deck_half_width(sx) - 0.04), -0.09)) for sx in stations]
		m.chain(pts, 0.1, 0.09, WOOD)

	# stringers the planks lie on, and the cross beams the ribs hang from
	for sy in STRINGER_Y:
		x0, x1 = leaf_span(sy)
		for side in (-1, 1):
			m.beam((x0, side * sy, -0.095), (x1, side * sy, -0.095), 0.09, 0.1, WOOD)
	for rx in RIB_X:
		w = deck_half_width(rx)
		m.beam((rx, -w + 0.03, -0.1), (rx, w - 0.03, -0.1), 0.1, 0.1, WOOD)

	# runners: sled rails with turned-up ends, hung on ribs that curve down from the rim
	for side in (-1, 1):
		y = side * RUNNER_Y
		z = RUNNER_BOTTOM + 0.045
		m.chain([(-RUNNER_X - 0.75, y, z + 0.34), (-RUNNER_X - 0.4, y, z + 0.1), (-RUNNER_X, y, z), (RUNNER_X - 0.1, y, z),
				 (RUNNER_X + 0.35, y, z + 0.1), (RUNNER_X + 0.7, y, z + 0.38)], 0.11, 0.09, WOOD)
		for rx in RIB_X:
			w = deck_half_width(rx)
			top = Vector((rx, side * (w - 0.05), -0.12))
			knee = Vector((rx, side * (w * 0.5 + RUNNER_Y * 0.5 + 0.08), -0.5))
			foot = Vector((rx, y, z + 0.03))
			m.chain([top, knee, foot], 0.08, 0.08, WOOD, up=(1, 0, 0))
			m.lash(foot + Vector((0, 0, 0.02)), (1, 0, 0), (0.11, 0.09), turns=0.12)
			m.lash(top, (0, 1, 0), (0.1, 0.1), turns=0.09)

	# nose beams: out of the bow, forward and down, drawn together at the tip
	n0 = BOW_X - 0.7
	for side in (-1, 1):
		m.chain([(n0, side * 0.42, -0.09), (BOW_X, side * 0.25, -0.1), (BOW_X + 0.5, side * 0.15, -0.24), (BOW_X + 0.82, side * 0.08, -0.46),
				 (NOSE_X, side * 0.045, -0.72)], 0.11, 0.11, WOOD, taper_to=0.55)
		m.lash((BOW_X, side * 0.25, -0.1), (1, -side * 0.3, 0), (0.11, 0.11), turns=0.12)
	m.obox((NOSE_X - 0.04, 0, -0.63), (0, 0, 1), (1, 0, 0), (0, 1, 0), (0.05, 0.05, 0.09), ROPE)        # the tip binding
	m.tube((NOSE_X - 0.04, -0.15, -0.57), (NOSE_X - 0.04, 0.15, -0.57), 0.02, BONE, segs=5)           # a bone toggle through it
	# stern: the two rim beams bound together, a banner pole
	m.obox((STERN_X - 0.03, 0, -0.09), (0, 0, 1), (1, 0, 0), (0, 1, 0), (0.06, 0.05, 0.09), ROPE)
	m.tube((STERN_X + 0.06, 0, -0.12), (STERN_X - 0.1, 0, 1.5), 0.024, WOOD, segs=5, r2=0.014)
	m.tube((STERN_X - 0.095, 0, 1.43), (STERN_X - 0.105, 0, 1.53), 0.026, BONE, segs=5)

	# banners: thin cloth, both faces, a few folds
	def banner(top_a, top_b, drop, sway):
		top_a, top_b = Vector(top_a), Vector(top_b)
		rows = 3
		for i in range(rows):
			t0, t1 = i / rows, (i + 1) / rows
			o0 = Vector(sway) * (t0 * t0) + Vector((0, 0, -drop * t0))
			o1 = Vector(sway) * (t1 * t1) + Vector((0, 0, -drop * t1))
			k0, k1 = 1.0 - 0.25 * t0, 1.0 - 0.25 * t1
			mid = (top_a + top_b) / 2
			q = [mid + (top_a - mid) * k0 + o0, mid + (top_b - mid) * k0 + o0, mid + (top_b - mid) * k1 + o1, mid + (top_a - mid) * k1 + o1]
			wdt = (top_b - top_a).length
			span = max(drop, Vector(sway).length)
			uvs = [(0, t0 * span), (wdt, t0 * span), (wdt, t1 * span), (0, t1 * span)]
			n = (q[1] - q[0]).cross(q[3] - q[0]).normalized()
			centre = sum(q, Vector()) / 4
			m.face(q, uvs, CLOTH, centre - n)
			m.face([p - n * 0.004 for p in q], uvs, CLOTH, centre + n)

	banner((STERN_X - 0.09, 0, 1.4), (STERN_X - 0.095, 0, 1.05), 0.0, (-0.5, 0.03, -0.06))    # pennant off the stern pole
	banner((BOW_X + 0.55, -0.12, -0.3), (BOW_X + 0.55, 0.12, -0.3), 0.45, (-0.07, 0, 0))      # under the nose beams
	return m.to_object("skiff_hull")


TRESTLE_X = (-2.3, 0.0, 2.3)
TRESTLE_HALF = RUNNER_Y + 0.5


def build_supports():
	"""Three trestles under the runners and four props against the rim: gone when the last part is built."""
	m = Mesh(2)
	ground = RUNNER_BOTTOM - SUPPORT_LIFT
	for tx in TRESTLE_X:
		top = RUNNER_BOTTOM - 0.06
		m.beam((tx, -TRESTLE_HALF, top), (tx, TRESTLE_HALF, top), 0.12, 0.12, WOOD)
		for side in (-1, 1):
			for lean in (-1, 1):
				m.beam((tx, side * (RUNNER_Y + 0.22), top), (tx + lean * 0.26, side * (TRESTLE_HALF + 0.08), ground), 0.08, 0.08, WOOD,
					   up=(1, 0, 0), extend=0.02)
			m.lash((tx, side * (RUNNER_Y + 0.22), top), (0, 1, 0), (0.12, 0.12))
		m.beam((tx - 0.22, -TRESTLE_HALF, ground + 0.16), (tx + 0.22, TRESTLE_HALF, ground + 0.16), 0.06, 0.06, WOOD)
	for px in (-1.15, 1.15):
		for side in (-1, 1):
			w = deck_half_width(px)
			m.beam((px, side * (w + 0.75), ground), (px, side * (w + 0.02), -0.13), 0.07, 0.07, WOOD, up=(1, 0, 0))
			m.lash((px, side * (w + 0.06), -0.19), (0, side * 0.5, 0.86), (0.07, 0.07), turns=0.08)
	return m.to_object("skiff_supports")


def build_column():
	"""Origin = the foot of the post on the deck top."""
	m = Mesh(3)
	m.obox((0, 0, (POST_TOP - 0.12) / 2), (0, 0, 1), (1, 0, 0), (0, 1, 0), ((POST_TOP + 0.12) / 2, 0.05, 0.05), WOOD, taper=0.8)
	m.beam((0.34, 0, 0.0), (0.03, 0, 0.42), 0.05, 0.05, WOOD, up=(0, 1, 0))            # knee brace forward
	m.beam((-0.02, 0.2, 0.0), (0, 0.03, 0.34), 0.045, 0.045, WOOD, up=(1, 0, 0))
	m.beam((-0.02, -0.2, 0.0), (0, -0.03, 0.34), 0.045, 0.045, WOOD, up=(1, 0, 0))
	m.lash((0, 0, 0.38), (0, 0, 1), (0.1, 0.1), turns=0.1)
	m.lash((0, 0, 0.03), (0, 0, 1), (0.11, 0.11), turns=0.06)
	m.tube((0, 0, POST_TOP - 0.07), (0, 0, POST_TOP), 0.06, BONE, segs=6, r2=0.05)     # the bone collar the tiller turns in
	# crank bearing: a block on the left side with a bone bush
	m.box((0, CRANK_POS.y - 0.05, CRANK_POS.z), (0.09, 0.07, 0.11), WOOD)
	m.tube((0, CRANK_POS.y - 0.02, CRANK_POS.z), (0, CRANK_POS.y + 0.005, CRANK_POS.z), 0.035, BONE, segs=6)
	m.lash((0, 0, CRANK_POS.z - 0.09), (0, 0, 1), (0.09, 0.09), turns=0.05)
	return m.to_object("skiff_column")


def build_tiller():
	"""Origin = the pivot on the post top. The stem runs back and up to a cross bar with two grips."""
	m = Mesh(4)
	end = Vector((-0.2, 0, 0.14))
	m.tube((0, 0, -0.02), (0, 0, 0.05), 0.035, WOOD, segs=6)
	m.beam((0, 0, 0.03), end, 0.05, 0.045, WOOD)
	m.beam(end + Vector((0, -0.3, 0)), end + Vector((0, 0.3, 0)), 0.045, 0.045, WOOD)
	m.lash(end, (0, 1, 0), (0.05, 0.05), turns=0.08)
	for side in (-1, 1):
		m.obox(end + Vector((0, side * 0.23, 0)), (0, 1, 0), (1, 0, 0), (0, 0, 1), (0.055, 0.03, 0.03), ROPE)   # grip wrap
		m.tube(end + Vector((0, side * 0.3, 0)), end + Vector((0, side * 0.33, 0)), 0.03, BONE, segs=6, r2=0.022)
	return m.to_object("skiff_tiller")


def build_crank():
	"""Origin on the axle where it leaves the bearing; the axle runs +Y, the arm hangs down, the grip runs +Y again."""
	m = Mesh(5)
	m.tube((0, 0, 0), (0, 0.07, 0), 0.016, WOOD, segs=5)
	m.beam((0, 0.06, 0.02), (0, 0.06, -0.17), 0.04, 0.025, WOOD, up=(0, 1, 0))
	m.tube((0, 0.06, -0.15), (0, 0.2, -0.15), 0.02, BONE, segs=6)
	m.tube((0, 0.2, -0.15), (0, 0.215, -0.15), 0.027, BONE, segs=6)
	return m.to_object("skiff_crank")


def build_linkage():
	"""Origin under the post; the rod runs forward (+X) to the drive collar, in two lashed lengths with a bone joint."""
	m = Mesh(6)
	length = -COL_X - 0.3 * DRIVE_SCALE
	m.tube((0, 0, 0.02), (0, 0, -0.03), 0.03, BONE, segs=6)
	m.tube((0, 0, 0), (length * 0.5, 0, -0.005), 0.016, WOOD, segs=5)
	m.tube((length * 0.5, 0, -0.005), (length, 0, 0.0), 0.014, WOOD, segs=5)
	m.lash((length * 0.5, 0, -0.005), (1, 0, 0), (0.03, 0.03), turns=0.07)
	m.tube((length - 0.01, 0, -0.03), (length - 0.01, 0, 0.03), 0.018, BONE, segs=5)
	return m.to_object("skiff_linkage")


def build_drive_mount():
	"""A six-sided collar under the deck on four struts to the inner stringers, the drive hanging from its middle."""
	m = Mesh(7)
	r, z = 0.27 * DRIVE_SCALE, -0.13
	pts = [Vector((r * math.cos(math.radians(a)), r * math.sin(math.radians(a)), z)) for a in range(30, 391, 60)]
	for a, b in zip(pts, pts[1:]):
		m.beam(a, b, 0.07, 0.07, WOOD, extend=0.02)
	for sx in (-1, 1):
		for sy in (-1, 1):
			a = Vector((sx * r * 0.7, sy * r * 0.7, z))
			b = Vector((sx * 0.72, sy * STRINGER_Y[0], -0.125))      # onto the stringer's underside
			m.beam(a, b, 0.06, 0.06, WOOD)
			m.lash(b, (1, 0, 0), (0.09, 0.05), turns=0.09)
	m.beam((-r, 0, z), (r, 0, z), 0.07, 0.05, WOOD)                # the yoke the drive hangs from
	m.tube((0, 0, z - 0.02), (0, 0, DRIVE_Z), 0.04, BONE, segs=6)
	return m.to_object("skiff_drive_mount")


def build_rotor():
	"""Flat disc, origin at its centre: eight sides, four levite studs and a raised hub so the spin reads."""
	m = Mesh(8)
	m.tube((0, 0, -0.015), (0, 0, 0.015), 0.17, WOOD, segs=8)
	m.tube((0, 0, 0.015), (0, 0, 0.035), 0.05, BONE, segs=6)
	for i in range(4):
		a = math.radians(45 + i * 90)
		c = Vector((0.115 * math.cos(a), 0.115 * math.sin(a), -0.022))
		rad = Vector((math.cos(a), math.sin(a), 0))
		m.obox(c, rad, Vector((-rad.y, rad.x, 0)), (0, 0, 1), (0.03, 0.03, 0.014), LEVITE)
	return m.to_object("skiff_rotor")


def build_core():
	"""The levite core, origin at its top: square steps turning a little each, like a hopper crystal hung point down."""
	m = Mesh(9)
	z = 0.0
	for i, (half, h) in enumerate(((0.085, 0.06), (0.065, 0.055), (0.045, 0.05), (0.026, 0.045))):
		a = math.radians(i * 22)
		ax = Vector((math.cos(a), math.sin(a), 0))
		m.obox((0, 0, z - h / 2), ax, Vector((-ax.y, ax.x, 0)), (0, 0, 1), (half, half, h / 2), LEVITE)
		z -= h * 0.82
	for i in range(3):   # side buds
		a = math.radians(40 + i * 120)
		ax = Vector((math.cos(a), math.sin(a), 0))
		m.obox(ax * 0.075 + Vector((0, 0, -0.05 - i * 0.025)), ax, Vector((-ax.y, ax.x, 0)), (0, 0, 1), (0.03, 0.03, 0.03), LEVITE)
	return m.to_object("skiff_core")


def build_petal():
	"""One petal, origin at its hinge, hanging down (closed): local +X points away from the drive's axis. A curved wooden
	blade, widest in the middle, bulging out then coming back in to the tip, with a rope hinge and a bone tip."""
	m = Mesh(10)
	prof = [(0.0, 0.0, 0.045), (0.035, -0.09, 0.085), (0.05, -0.2, 0.105), (0.03, -0.31, 0.08), (-0.03, -PETAL_LEN, 0.03)]
	thick = 0.018
	tile = TILE[WOOD]
	ou = m.rng.random()
	dist = 0.0
	for i in range(len(prof) - 1):
		(x0, z0, h0), (x1, z1, h1) = prof[i], prof[i + 1]
		seg = math.hypot(x1 - x0, z1 - z0)
		u0, u1 = ou + dist / tile, ou + (dist + seg) / tile
		dist += seg
		inner = [Vector((x0, -h0, z0)), Vector((x0, h0, z0)), Vector((x1, h1, z1)), Vector((x1, -h1, z1))]
		outer = [p + Vector((thick, 0, 0)) for p in inner]
		uv = [(u0, -h0 / tile), (u0, h0 / tile), (u1, h1 / tile), (u1, -h1 / tile)]
		mid = (sum(inner, Vector()) + sum(outer, Vector())) / 8
		m.face(inner, uv, WOOD, mid)
		m.face(outer, uv, WOOD, mid)
		for a, b in ((0, 3), (1, 2)):
			m.face([inner[a], inner[b], outer[b], outer[a]], [(u0, 0), (u1, 0), (u1, thick / tile), (u0, thick / tile)], WOOD, mid)
	x1, z1, h1 = prof[-1]
	m.tube((x1 + thick / 2, 0, z1 + 0.01), (x1 + thick / 2 - 0.012, 0, z1 - 0.05), 0.016, BONE, segs=5, r2=0.004)   # tip
	m.obox((thick / 2, 0, 0.0), (0, 1, 0), (1, 0, 0), (0, 0, 1), (0.05, 0.022, 0.022), ROPE)                       # hinge
	return m.to_object("skiff_petal")


# ------------------------------------------------------------------------------------------------------------ export
EXPORT_YAW = Matrix.Rotation(math.radians(-90.0), 4, 'Z')   # Blender +X lands on engine +Y without it


def vmat_of(mat):
	return LEVITE_VMAT if mat == LEVITE else f"{ASSET_REL}/{mat}.vmat"


def vmdl_text(name, materials):
	remaps = "".join(f"""							{{
								from = "{m}.vmat"
								to = "{vmat_of(m)}"
							}},
""" for m in materials)
	return f"""<!-- kv3 encoding:text:version{{e21c7f3c-8a33-41c5-9977-a76d3a32aa0d}} format:modeldoc30:version{{8c2d7a91-9c42-4bf0-883a-5a3b1762d4f1}} -->
// {name} - Blender/scripts/create_skiff.py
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
						global_default_material = "{vmat_of(materials[0])}"
					}},
				]
			}},
			{{
				_class = "RenderMeshList"
				children =
				[
					{{
						_class = "RenderMeshFile"
						name = "{name}"
						filename = "{ASSET_REL}/{name}.fbx"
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


def export(obj):
	name = obj.name
	obj.data.transform(EXPORT_YAW)
	obj.data.update()
	for o in bpy.data.objects:
		o.select_set(False)
	obj.select_set(True)
	bpy.context.view_layer.objects.active = obj
	blend_beside.export_fbx(filepath=os.path.join(OUT_DIR, name + ".fbx"), use_selection=True, global_scale=1.0,
							 apply_unit_scale=True, object_types={'MESH'}, mesh_smooth_type='OFF', path_mode='STRIP',
							 embed_textures=False)
	obj.data.transform(EXPORT_YAW.inverted())
	obj.data.update()
	with open(os.path.join(OUT_DIR, name + ".vmdl"), "w", encoding="utf-8", newline="\n") as f:
		f.write(vmdl_text(name, obj["skiff_materials"].split(",")))


# ------------------------------------------------------------------------------------------------------------ prefab
def guid(tag):
	return str(uuid.uuid5(uuid.UUID("7a1c2e3f-4b5d-4c6e-9f70-812a3b4c5d6e"), "skiff/" + tag))


def eng(v):
	v = Vector(v)
	return f"{v.x * UNITS_PER_M:.3f},{v.y * UNITS_PER_M:.3f},{v.z * UNITS_PER_M:.3f}"


def yaw_quat(deg):
	h = math.radians(deg) / 2
	return f"0,0,{math.sin(h):.6f},{math.cos(h):.6f}"


HOOKS = {"OnComponentDestroy": None, "OnComponentDisabled": None, "OnComponentEnabled": None,
		 "OnComponentFixedUpdate": None, "OnComponentStart": None, "OnComponentUpdate": None}
TRIGGER_HOOKS = {"OnObjectTriggerEnter": None, "OnObjectTriggerExit": None, "OnTriggerEnter": None, "OnTriggerExit": None}


def renderer(tag, model):
	return {"__type": "Sandbox.ModelRenderer", "__guid": guid(tag + "/renderer"), "__enabled": True, "Flags": 0,
			"BodyGroups": 18446744073709551615, "CreateAttachments": False, "LodOverride": None, "MaterialGroup": None,
			"MaterialOverride": None, "Materials": None, "Model": f"{ASSET_REL}/{model}.vmdl", **HOOKS,
			"RenderOptions": {"GameLayer": True, "OverlayLayer": False, "BloomLayer": False, "AfterUILayer": False},
			"RenderType": "On", "Tint": "1,1,1,1"}


def box_collider(tag, lo, hi):
	lo, hi = Vector(lo), Vector(hi)
	return {"__type": "Sandbox.BoxCollider", "__guid": guid(tag + "/box"), "__enabled": True, "Flags": 0,
			"Center": eng((lo + hi) / 2), "ColliderFlags": 0, "Elasticity": None, "Friction": 0.9, "IsTrigger": False, **HOOKS,
			**TRIGGER_HOOKS, "RollingResistance": None, "Scale": eng(hi - lo), "Static": False, "Surface": None,
			"SurfaceVelocity": "0,0,0"}


def child(name, pos, components, children=(), tags="", rotation="0,0,0,1", enabled=True):
	# NetworkMode 2 = Snapshot: part of the vehicle's network object (a client cannot parent its pawn to anything else)
	return {"__guid": guid("child/" + name), "__version": 2, "Flags": 0, "Name": name, "Position": eng(pos),
			"Rotation": rotation, "Scale": "1,1,1", "Tags": tags, "Enabled": enabled, "NetworkMode": 2, "NetworkFlags": 0,
			"NetworkOrphaned": 0, "NetworkTransmit": True, "OwnerTransfer": 1, "Components": list(components),
			"Children": list(children)}


def petal_angle(i):
	return i * 360.0 / PETALS


DECK_CUTS = (STERN_X, -2.8, -1.6, 1.2, 2.4, BOW_X)


def write_prefab():
	"""Every tuning number lives here (the prefab bakes them). Metres, m/s, seconds."""
	vehicle = {
		"__type": "Survival.Vehicle", "__guid": guid("vehicle"), "__enabled": True, "Flags": 0,
		"DisplayName": "Skiff", "DriveModel": "Hover", "BuildableDeck": False, "MapPinIcon": "",
		# no fuel: the crank starts it, and it runs until 60 s after the captain lets go
		"FuelResourceId": "", "FuelLabel": "",
		"HoverCrankStart": True, "HoverEngineIdleSeconds": 60, "HoverSpinUpSeconds": 3, "HoverSpinDownSeconds": 8,
		"HoverRiseRateMetersPerSecond": 1, "HoverPowerDownSinkRateMetersPerSecond": 0.4,
		"HoverRotorDegreesPerSecond": 900, "HoverPetalOpenDegrees": 70, "HoverTillerSwingDegrees": 22,
		"HoverTillerTiltDegrees": 10, "HoverDriveLeanDegrees": 9,
		# one height: 10 ft over the ground
		"HoverHullBottomMeters": -RUNNER_BOTTOM, "HoverMinHeightMeters": HOVER_HEIGHT_M, "HoverMaxHeightMeters": HOVER_HEIGHT_M,
		"HoverClimbRateMetersPerSecond": 1, "HoverPadLengthMeters": 2 * RUNNER_X, "HoverPadWidthMeters": 2 * RUNNER_Y,
		"HoverLiftFrequencyHz": 1, "HoverLiftDampingRatio": 1, "HoverLiftLimitMultiple": 2.5, "HoverLevelStrength": 8,
		"HoverLevelDamping": 4, "HoverYawRateDegreesPerSecond": 45, "HoverYawResponse": 2.5, "HoverSideGripPerSecond": 0.9,
		"HoverUnpoweredSinkRateMetersPerSecond": 0.4, "HoverSpinRateDegreesPerSecond": 60,
		"MaxSpeedMetersPerSecond": 10, "ReverseSpeedMetersPerSecond": 3, "AccelerationMetersPerSecond2": 3,
		"BrakeDecelerationMetersPerSecond2": 4, "RollingDragMetersPerSecond2": 0.8, "OutOfFuelCoastDragMetersPerSecond2": 0.4,
		"UseReachMeters": 3, "ExitSideMeters": HALF_WIDTH + 0.5,
		"FlipCooldownSeconds": 1, "FlipPushLiftFraction": 0.5, "FlipPushSeconds": 0.3, "FlipPushWeightMultiple": 0.6,
		"MaxHealth": 150,
		"ConstructionOriginHeightMeters": -RUNNER_BOTTOM + SUPPORT_LIFT, **HOOKS,
	}
	ground = RUNNER_BOTTOM - SUPPORT_LIFT
	petals = [child(f"Petal_{i}", (HINGE_R * math.cos(math.radians(petal_angle(i))), HINGE_R * math.sin(math.radians(petal_angle(i))), -0.02 * DRIVE_SCALE),
					[renderer(f"petal{i}", "skiff_petal")], rotation=yaw_quat(petal_angle(i))) for i in range(PETALS)]
	children = [
		child("Part_Supports", (0, 0, 0), [
			renderer("supports", "skiff_supports"),
			*[box_collider(f"supports/{i}", (tx - 0.1, -TRESTLE_HALF, ground), (tx + 0.1, TRESTLE_HALF, RUNNER_BOTTOM))
			  for i, tx in enumerate(TRESTLE_X)],
		], tags="vehiclescaffold", enabled=False),   # Vehicle.ApplyConstructionLook shows it while it is a blueprint
		child("Part_Platform", (0, 0, 0), [
			renderer("hull", "skiff_hull"),
			# the leaf as five slabs, each as wide as the deck is at its narrower end
			*[box_collider(f"hull/deck{i}", (x0, -hw, -0.15), (x1, hw, 0.0))
			  for i, (x0, x1) in enumerate(zip(DECK_CUTS, DECK_CUTS[1:]))
			  for hw in [max(0.3, min(deck_half_width(x0 + 0.05), deck_half_width(x1 - 0.05)))]],
			box_collider("hull/runner_l", (-RUNNER_X, RUNNER_Y - 0.06, RUNNER_BOTTOM), (RUNNER_X, RUNNER_Y + 0.06, -0.15)),
			box_collider("hull/runner_r", (-RUNNER_X, -RUNNER_Y - 0.06, RUNNER_BOTTOM), (RUNNER_X, -RUNNER_Y + 0.06, -0.15)),
		]),
		child("Part_SteerColumn", (COL_X, 0, 0), [
			renderer("column", "skiff_column"),
			box_collider("column/post", (-0.08, -0.08, 0.0), (0.08, 0.08, POST_TOP)),
		], children=[
			child("Tiller", (0, 0, POST_TOP), [renderer("tiller", "skiff_tiller")]),
			child("Linkage", (0, 0, -0.16), [renderer("linkage", "skiff_linkage")]),
			# E on this box turns the crank (Vehicle.CrankTag); the visual inside it is what spins
			child("CrankHandle", CRANK_POS, [box_collider("crank/grip", (-0.16, -0.06, -0.24), (0.16, 0.26, 0.1))],
				  children=[child("Crank", (0, 0, 0), [renderer("crank", "skiff_crank")])], tags="vehiclecrank"),
		]),
		child("Part_DriveModule", (0, 0, 0), [
			renderer("mount", "skiff_drive_mount"),
			box_collider("drive/bud", (-0.26 * DRIVE_SCALE, -0.26 * DRIVE_SCALE, -0.78), (0.26 * DRIVE_SCALE, 0.26 * DRIVE_SCALE, -0.15)),
		], children=[
			child("DriveAssembly", (0, 0, DRIVE_Z), [], children=[
				child("Rotor", (0, 0, -0.045 * DRIVE_SCALE), [renderer("rotor", "skiff_rotor")]),
				child("Core", (0, 0, -0.075 * DRIVE_SCALE), [renderer("core", "skiff_core")]),
				*petals,
			]),
		]),
		# the pawn root stands on the deck top behind the tiller
		child("Seat_Driver", (SEAT_X, 0, 0.0), [
			{"__type": "Survival.VehicleSeat", "__guid": guid("seat"), "__enabled": True, "Flags": 0, "SeatIndex": 0,
			 "Standing": True, **HOOKS}]),
	]
	root = {
		"RootObject": {
			"__guid": guid("root"), "__version": 2, "Flags": 0, "Name": "vehicle_skiff",
			"Position": "0,0,0", "Rotation": "0,0,0,1", "Scale": "1,1,1", "Tags": "vehicle,grapple", "Enabled": True,
			"NetworkMode": 1, "NetworkFlags": 0, "NetworkOrphaned": 0, "NetworkTransmit": True, "OwnerTransfer": 1,
			"Components": [
				{"__type": "Sandbox.Rigidbody", "__guid": guid("body"), "__enabled": True, "Flags": 0,
				 "AngularDamping": 1.0, "EnableImpactDamage": False, "EnhancedCcd": False, "Gravity": True, "GravityScale": 1,
				 "ImpactDamage": 0, "LinearDamping": 0.0,
				 "Locking": {"Pitch": False, "Yaw": False, "Roll": False, "X": False, "Y": False, "Z": False},
				 # heavy on purpose: a pawn weighs 500, and a 400 hull sagged 0.7 m under one passenger (the lift spring is set by
				 # frequency, so its stiffness scales with the mass)
				 "MassCenterOverride": eng((0, 0, -0.25)), "MassOverride": 2500, "MinImpactDamageSpeed": 0, "MotionEnabled": True,
				 **HOOKS, "OverrideMassCenter": True, "RigidbodyFlags": 0, "SleepThreshold": 0, "StartAsleep": False},
				vehicle,
				{"__type": "Survival.DamageReceiver", "__guid": guid("damage"), "__enabled": True, "Flags": 0,
				 "DamageMultiplier": 1, **HOOKS},
			],
			"Children": children,
			"__properties": {
				"NetworkInterpolation": True, "TimeScale": 1, "WantsSystemScene": True, "Metadata": {},
				"NavMesh": {"Enabled": False, "IncludeStaticBodies": True, "IncludeKeyframedBodies": True, "EditorAutoUpdate": False,
							"AgentHeight": 64, "AgentRadius": 16, "AgentStepSize": 18, "AgentMaxSlope": 40, "ExcludedBodies": "",
							"IncludedBodies": "", "DeferGeneration": False, "CustomBounds": False},
			},
			"__variables": [],
		},
		"ResourceVersion": 2, "ShowInMenu": False, "MenuPath": None, "MenuIcon": None, "DontBreakAsTemplate": False,
		"__references": [], "__version": 2,
	}
	with open(PREFAB_PATH, "w", encoding="utf-8", newline="\n") as f:
		json.dump(root, f, indent=2)
		f.write("\n")


# ----------------------------------------------------------------------------------------------------------- renders
def setup_render():
	scene = bpy.context.scene
	scene.render.engine = 'BLENDER_EEVEE'
	scene.render.resolution_x = 1200
	scene.render.resolution_y = 900
	world = bpy.data.worlds.new("sky")
	world.use_nodes = True
	world.node_tree.nodes["Background"].inputs[0].default_value = (0.55, 0.66, 0.8, 1)
	world.node_tree.nodes["Background"].inputs[1].default_value = 0.8
	scene.world = world
	sun = bpy.data.objects.new("sun", bpy.data.lights.new("sun", 'SUN'))
	sun.data.energy = 3.2
	sun.rotation_euler = (math.radians(50), math.radians(10), math.radians(35))
	scene.collection.objects.link(sun)
	cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
	cam.data.lens = 50
	scene.collection.objects.link(cam)
	scene.camera = cam
	me = bpy.data.meshes.new("ground")
	me.from_pydata([(-80, -80, 0), (80, -80, 0), (80, 80, 0), (-80, 80, 0)], [], [(0, 1, 2, 3)])
	g = bpy.data.objects.new("ground", me)
	gm = bpy.data.materials.new("groundmat")
	gm.use_nodes = True
	gm.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.20, 0.27, 0.14, 1)
	me.materials.append(gm)
	scene.collection.objects.link(g)
	return cam, g


def render(objs, name, cam, ground, ground_z, elev=22.0, yaw=215.0, margin=1.08):
	scene = bpy.context.scene
	bpy.context.view_layer.update()
	shown = set(o.name for o in objs)
	for o in scene.objects:
		if o.type == 'MESH' and o.name != "ground":
			o.hide_render = o.name not in shown
	ground.location = (0, 0, ground_z)
	lo = Vector((1e9, 1e9, 1e9))
	hi = Vector((-1e9, -1e9, -1e9))
	for o in objs:
		for v in o.data.vertices:
			p = o.matrix_world @ v.co
			lo = Vector((min(lo.x, p.x), min(lo.y, p.y), min(lo.z, p.z)))
			hi = Vector((max(hi.x, p.x), max(hi.y, p.y), max(hi.z, p.z)))
	centre = (lo + hi) * 0.5
	radius = max((hi - lo).length * 0.5, 0.05)
	d = radius / math.tan(math.radians(17)) * margin
	e, y = math.radians(elev), math.radians(yaw)
	direction = Vector((math.cos(y) * math.cos(e), math.sin(y) * math.cos(e), math.sin(e)))
	cam.location = centre + direction * d
	cam.rotation_euler = (-direction).to_track_quat('-Z', 'Y').to_euler()
	cam.data.clip_start = d * 0.01
	cam.data.clip_end = d * 10
	scene.render.filepath = os.path.join(RENDER_DIR, name + ".png")
	bpy.ops.render.render(write_still=True)


def main():
	os.makedirs(OUT_DIR, exist_ok=True)
	os.makedirs(RENDER_DIR, exist_ok=True)
	bpy.ops.wm.read_factory_settings(use_empty=True)

	make_wood()
	make_rope()
	make_bone()
	make_cloth()
	write_vmat(WOOD, 0.85, "Skiff: weathered wood, grain along U (256 px over 2 m)")
	write_vmat(ROPE, 0.95, "Skiff: plant fiber cord wraps (128 px over 1 m)")
	write_vmat(BONE, 0.6, "Skiff: bone pins, bushes and grips (128 px over 1 m)")
	write_vmat(CLOTH, 0.95, "Skiff: banner cloth (128 px over 1 m)")
	for name, rough in ((WOOD, 0.85), (ROPE, 0.95), (BONE, 0.6), (CLOTH, 0.95)):
		blender_material(name, os.path.join(OUT_DIR, name + ".png"), rough)
	blender_material(LEVITE, LEVITE_PNG, 0.35)

	hull, supports, column, tiller, crank, linkage, mount, rotor, core, petal = (
		build_hull(), build_supports(), build_column(), build_tiller(), build_crank(), build_linkage(),
		build_drive_mount(), build_rotor(), build_core(), build_petal())
	parts = [hull, supports, column, tiller, crank, linkage, mount, rotor, core, petal]
	for o in (rotor, core, petal):
		o.data.transform(Matrix.Scale(DRIVE_SCALE, 4))
		o.data.update()
	for o in parts:
		export(o)
		print(f"[skiff] {o.name}: {sum(len(p.vertices) - 2 for p in o.data.polygons)} tris")
	write_prefab()

	# ---- previews: the parts stood where the prefab puts them
	col = Vector((COL_X, 0, 0))
	drive = Vector((0, 0, DRIVE_Z))
	column.location = col
	tiller.location = col + Vector((0, 0, POST_TOP))
	linkage.location = col + Vector((0, 0, -0.16))
	crank.location = col + CRANK_POS
	rotor.location = drive + Vector((0, 0, -0.045 * DRIVE_SCALE))
	core.location = drive + Vector((0, 0, -0.075 * DRIVE_SCALE))
	petals = [petal]
	for i in range(1, PETALS):
		p = bpy.data.objects.new(f"skiff_petal_{i}", petal.data)
		bpy.context.scene.collection.objects.link(p)
		petals.append(p)

	def pose_petals(open_deg):
		for i, p in enumerate(petals):
			a = math.radians(petal_angle(i))
			hinge = drive + Vector((HINGE_R * math.cos(a), HINGE_R * math.sin(a), -0.02 * DRIVE_SCALE))
			p.matrix_world = (Matrix.Translation(hinge) @ Matrix.Rotation(a, 4, 'Z')
							  @ Matrix.Rotation(math.radians(-open_deg), 4, 'Y'))

	cam, ground = setup_render()
	flying = [hull, column, tiller, crank, linkage, mount, rotor, core] + petals
	pose_petals(0)
	render(flying, "skiff_parked", cam, ground, RUNNER_BOTTOM)
	render(flying, "skiff_parked_front", cam, ground, RUNNER_BOTTOM, elev=14, yaw=35)
	render(flying, "skiff_top", cam, ground, RUNNER_BOTTOM, elev=80, yaw=180)
	render(flying + [supports], "skiff_construction", cam, ground, RUNNER_BOTTOM - SUPPORT_LIFT)
	pose_petals(70)
	render(flying, "skiff_flying_below", cam, ground, -50, elev=-18, yaw=215)
	render(flying, "skiff_flying_side", cam, ground, RUNNER_BOTTOM - 3.0, elev=6, yaw=270)
	render([mount, rotor, core] + petals, "skiff_drive_open", cam, ground, -50, elev=-12, yaw=215)
	pose_petals(0)
	render([mount, rotor, core] + petals, "skiff_drive_closed", cam, ground, -50, elev=-12, yaw=215)
	render([column, tiller, crank, linkage], "skiff_steering", cam, ground, -50, elev=14, yaw=215)
	render([supports], "skiff_supports", cam, ground, RUNNER_BOTTOM - SUPPORT_LIFT)
	print("[skiff] done")


main()
