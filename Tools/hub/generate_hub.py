"""Generates the hub (Mark 2026-11-10): textures, materials, the barrel model, prefabs/hub/hub.prefab and the buildable
prefabs/build/hub_portal.prefab.

    python Tools/hub/generate_hub.py

Everything is authored here in METRES (hub-local, origin = plaza centre on the floor, +Y = north toward the coliseum)
and converted once, on write, at 40 units per metre (CLAUDE.md commandment 5). The hub is dev boxes
(models/dev/box.vmdl, 50 units, centred) scaled to size, each with a static BoxCollider, drawn with
shaders/hub_surface.shader (world-projected, point-sampled tile + emissive glow). The coliseum floor itself is bare: the
match cover (pillars / forts / walls, data/arena_layouts.json) is stood up from real build pieces by ArenaSession for each
match and taken down after it (Mark 2026-12-14).

Layout (top-down, hub-local metres, the portal fountain at the origin, +Y north; see HALL / COL_C / CUBE below):
  hall             x -620..380, y -420..580, roof at 140 m: one enclosed tron room (Mark: 1000 x 1000, everything
                   inside it is a building you can walk all the way round)
  coliseum         150 x 100 m floor centred 270 m north; six tiers of stands (benches, aisle stairs, a tunnel in from
                   the hall at each south corner, an invisible barrier along the front, ArenaStands seating), a 28 m
                   arcade facade, barrel piles; eight fixed feed angles for the bar's big screen
  lobby            against the coliseum's south side: hall (fish-tank window), bar wing west (big screen, bookie,
                   commend button), games wing east (Stratagem Hero)
  trial cube       x -600..-100, y -375..75 (500 x 450 m, 125 m walls): the jungle gym ("tiny monkey bars", 450 x 200 m,
                   25 m lattice, 100 m tall) between two platforms, rings 10-15 through it; the queue building sits on
                   its east face, facing the fountain
Re-running overwrites the outputs; component and object guids are derived from names, so they are stable.
"""
import json
import math
import os
import sys
import uuid

import numpy as np
from PIL import Image

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
ASSETS = os.path.join(ROOT, "Assets")
U = 40.0  # units per metre (TerrainWorldUnits.MetersToEngine / BuildModuleDimensions.UnitsPerMeter)
BOX = "models/dev/box.vmdl"  # 50 units, centred
NS = uuid.UUID("6a3f0f7e-8d0b-4b8e-9c55-2f0d6f1b7a11")


def gid(name):
	return str(uuid.uuid5(NS, name))


def f3(v):
	return ",".join(f"{x:.4g}" for x in v)


def quat(pitch=0.0, yaw=0.0, roll=0.0):
	"""s&box Rotation.From(pitch, yaw, roll): yaw about Z, pitch about Y (positive = nose down), roll about X."""
	p, y, r = (math.radians(a) / 2 for a in (pitch, yaw, roll))
	qy = (0.0, 0.0, math.sin(y), math.cos(y))
	qp = (0.0, math.sin(p), 0.0, math.cos(p))
	qr = (math.sin(r), 0.0, 0.0, math.cos(r))

	def mul(a, b):
		ax, ay, az, aw = a
		bx, by, bz, bw = b
		return (aw * bx + ax * bw + ay * bz - az * by,
				aw * by - ax * bz + ay * bw + az * bx,
				aw * bz + ax * by - ay * bx + az * bw,
				aw * bw - ax * bx - ay * by - az * bz)

	q = mul(mul(qy, qp), qr)
	return ",".join(f"{c:.6f}" for c in q)


# ---------------------------------------------------------------------------------------------------------------------
# Textures (256 px, point filtered by the shader). Low contrast panels; the lines live in the glow map.
# ---------------------------------------------------------------------------------------------------------------------

MAT_DIR = os.path.join(ASSETS, "materials", "hub")
RNG = np.random.default_rng(20261110)


def save(img, name):
	os.makedirs(MAT_DIR, exist_ok=True)
	Image.fromarray(np.clip(img, 0, 255).astype(np.uint8), "RGB").save(os.path.join(MAT_DIR, name))


def solid(rgb):
	return np.tile(np.array(rgb, np.float32), (256, 256, 1))


def blocks(base, tones, rows, cols, stagger, seam, seam_rgb, jitter=6):
	"""Stone / plank blocks: rows x cols cells, alternate rows offset, one of `tones` per cell, a seam line."""
	img = np.zeros((256, 256, 3), np.float32)
	h = 256 // rows
	w = 256 // cols
	for r in range(rows):
		off = (w // 2) if (stagger and r % 2) else 0
		for c in range(-1, cols + 1):
			x0 = c * w + off
			tone = np.array(tones[RNG.integers(len(tones))], np.float32) + RNG.integers(-jitter, jitter + 1)
			xs = slice(max(0, x0), max(0, min(256, x0 + w)))
			img[r * h:(r + 1) * h, xs] = tone
			if 0 <= x0 < 256:
				img[r * h:(r + 1) * h, x0:x0 + seam] = seam_rgb
		img[r * h:r * h + seam, :] = seam_rgb
	return img


def make_textures():
	# Neon panel: near-black panels, a faint 2 m seam; glow = cyan line on the 4 m tile edge, dim line at 2 m.
	col = solid((14, 16, 24))
	col[:, 127:129] = (20, 23, 33)
	col[127:129, :] = (20, 23, 33)
	glow = np.zeros((256, 256, 3), np.float32)
	cyan = np.array((40, 230, 255), np.float32)
	glow[:, 0:2] = cyan
	glow[0:2, :] = cyan
	glow[:, 127:129] = cyan * 0.22
	glow[127:129, :] = cyan * 0.22
	col = np.maximum(col, glow * 0.35)
	save(col, "hub_neon.png")
	save(glow, "hub_neon_glow.png")

	save(solid((10, 60, 70)), "hub_trim_cyan.png")
	save(solid((40, 230, 255)), "hub_trim_cyan_glow.png")
	save(solid((70, 10, 60)), "hub_trim_magenta.png")
	save(solid((50, 18, 100)), "hub_trim_purple.png")
	save(solid((140, 60, 255)), "hub_trim_purple_glow.png")
	save(solid((255, 40, 200)), "hub_trim_magenta_glow.png")

	# Portal: concentric purple bands (no hue shift beyond purple), glowing.
	yy, xx = np.mgrid[0:256, 0:256]
	rad = np.hypot(xx - 128, yy - 128) / 128.0
	ang = np.arctan2(yy - 128, xx - 128)
	band = (np.floor(rad * 8 + ang / math.pi * 1.5) % 3)
	tones = np.array([(150, 60, 255), (110, 35, 210), (190, 110, 255)], np.float32)
	portal = tones[band.astype(int)]
	save(portal * 0.5, "hub_portal.png")
	save(portal, "hub_portal_glow.png")

	# Coliseum: pale travertine blocks (2 m tile: 4 courses of 0.5 m, 1 m blocks), dark gunmetal panels, warm light.
	save(blocks(None, [(206, 198, 180), (196, 188, 170), (214, 207, 190), (188, 181, 165)], 4, 2, True, 3, (150, 143, 128)),
		 "hub_col_stone.png")
	metal = blocks(None, [(58, 63, 72), (54, 59, 68), (62, 67, 76)], 2, 2, False, 3, (36, 39, 45), jitter=2)
	for cy in (16, 112, 144, 240):
		for cx in (16, 112, 144, 240):
			metal[cy - 2:cy + 2, cx - 2:cx + 2] = (92, 98, 108)
	save(metal, "hub_col_metal.png")
	save(solid((120, 100, 70)), "hub_col_light.png")
	save(solid((255, 214, 150)), "hub_col_light_glow.png")
	sand = solid((196, 178, 138))
	for _ in range(900):
		x, y = RNG.integers(0, 254, 2)
		sand[y:y + 2, x:x + 2] = (186 + RNG.integers(-6, 6), 168 + RNG.integers(-6, 6), 128 + RNG.integers(-6, 6))
	save(sand, "hub_col_sand.png")

	# Trial cube: neutral grey panels, white grid every 4 m tile edge (dim glow so distances read), 1 m sub-grid.
	grid = solid((88, 92, 100))
	for k in range(0, 256, 64):
		grid[:, k:k + 1] = (100, 104, 112)
		grid[k:k + 1, :] = (100, 104, 112)
	grid[:, 0:2] = (210, 214, 220)
	grid[0:2, :] = (210, 214, 220)
	gglow = np.zeros((256, 256, 3), np.float32)
	gglow[:, 0:2] = (120, 125, 135)
	gglow[0:2, :] = (120, 125, 135)
	save(grid, "hub_trial_grid.png")
	save(gglow, "hub_trial_grid_glow.png")
	# Jungle gym bars (Mark 2026-12-14: "clean it up, better texture"): playground-yellow painted steel, 2 m tile. Fine
	# grain, faint streaks along both axes and chipped paint showing dark steel; no lines, because the world projection
	# lands a 0.625 m bar on an arbitrary slice of the tile and a line there would run the bar's whole length. The glow
	# is the paint only (dim), so the lattice reads across the dim cube; the chips stay dark. Own RNG: the shared one
	# feeds the textures after this, which stay as they were.
	rng = np.random.default_rng(20261214)
	bar = np.tile(np.array((206, 160, 34), np.float32), (256, 256, 1)) + rng.integers(-7, 8, (256, 256, 1))
	bar += rng.integers(-5, 6, (256, 1, 1)) + rng.integers(-5, 6, (1, 256, 1))
	chips = np.zeros((256, 256), bool)
	for _ in range(150):
		x, y = rng.integers(0, 256, 2)
		w, h = rng.integers(2, 7, 2)
		chips[(np.arange(y, y + h) % 256)[:, None], (np.arange(x, x + w) % 256)[None, :]] = True
	steel = np.array((62, 64, 70), np.float32) + rng.integers(-5, 6, (256, 256, 1))
	bar = np.where(chips[..., None], steel, bar)
	save(bar, "hub_trial_bar.png")
	save(np.where(chips[..., None], 0.0, bar * 0.35), "hub_trial_bar_glow.png")

	# Wood (bar counter, benches): planks 2 m tile.
	save(blocks(None, [(122, 84, 52), (112, 76, 46), (130, 92, 58)], 8, 1, False, 2, (78, 52, 32)), "hub_wood.png")
	save(solid((0, 0, 0)), "hub_black.png")


def vmat(name, color, glow="hub_black.png", tile=4.0, glow_scale=0.0, rough=0.8, metal=0.0):
	text = f"""// Hub surface (Tools/hub/generate_hub.py)
Layer0
{{
	shader "shaders/hub_surface.shader"

	HubTileMeters "{tile:.3f}"
	HubGlow "{glow_scale:.3f}"
	HubRoughness "{rough:.3f}"
	HubMetalness "{metal:.3f}"
	TextureColor "materials/hub/{color}"
	TextureGlow "materials/hub/{glow}"
}}
"""
	with open(os.path.join(MAT_DIR, f"{name}.vmat"), "w", newline="\n") as f:
		f.write(text)
	return f"materials/hub/{name}.vmat"


def make_materials():
	m = {}
	m["neon"] = vmat("hub_neon", "hub_neon.png", "hub_neon_glow.png", 4.0, 3.0, 0.35, 0.2)
	m["hall"] = vmat("hub_hall", "hub_neon.png", "hub_neon_glow.png", 10.0, 3.0, 0.35, 0.2)
	m["cyan"] = vmat("hub_trim_cyan", "hub_trim_cyan.png", "hub_trim_cyan_glow.png", 4.0, 3.0, 0.5)
	m["magenta"] = vmat("hub_trim_magenta", "hub_trim_magenta.png", "hub_trim_magenta_glow.png", 4.0, 3.0, 0.5)
	m["purple"] = vmat("hub_trim_purple", "hub_trim_purple.png", "hub_trim_purple_glow.png", 4.0, 3.0, 0.5)
	m["portal"] = vmat("hub_portal", "hub_portal.png", "hub_portal_glow.png", 4.0, 2.2, 0.3)
	m["stone"] = vmat("hub_col_stone", "hub_col_stone.png", tile=2.0, rough=0.9)
	m["metal"] = vmat("hub_col_metal", "hub_col_metal.png", tile=2.0, rough=0.45, metal=0.5)
	m["light"] = vmat("hub_col_light", "hub_col_light.png", "hub_col_light_glow.png", 2.0, 2.5)
	m["sand"] = vmat("hub_col_sand", "hub_col_sand.png", tile=4.0, rough=1.0)
	m["grid"] = vmat("hub_trial_grid", "hub_trial_grid.png", "hub_trial_grid_glow.png", 4.0, 0.6, 0.9)
	m["bar"] = vmat("hub_trial_bar", "hub_trial_bar.png", "hub_trial_bar_glow.png", 2.0, 1.0, 0.55)
	m["wood"] = vmat("hub_wood", "hub_wood.png", tile=2.0, rough=0.9)
	with open(os.path.join(MAT_DIR, "hub_glass.vmat"), "w", newline="\n") as f:
		f.write("""// Hub fish-tank window (Tools/hub/generate_hub.py)
Layer0
{
	shader "shaders/hub_glass.shader"

	HubGlassTint "[0.700000 0.900000 1.000000 0.000000]"
	HubGlassOpacity "0.080"
	HubGlassEdgeOpacity "0.450"
}
""")
	m["glass"] = "materials/hub/hub_glass.vmat"
	# The arena cameraman's referee shirt (PlayerAnimation.EventOutfit "referee" lays it over the polo shirt).
	stripes = np.zeros((256, 256, 3), np.float32)
	for k in range(0, 256, 32):
		stripes[:, k:k + 16] = (236, 236, 232)
		stripes[:, k + 16:k + 32] = (22, 22, 24)
	Image.fromarray(stripes.astype(np.uint8), "RGB").save(os.path.join(MAT_DIR, "hub_referee_stripes.png"))
	with open(os.path.join(MAT_DIR, "hub_referee_stripes.vmat"), "w", newline=chr(10)) as f:
		f.write("""// Referee shirt stripes for the hub arena cameraman (Tools/hub/generate_hub.py)
Layer0
{
	shader "shaders/pixel_lit.shader"

	PixelRoughness "0.900"
	PixelSpecular "0.000"
	TextureColor "materials/hub/hub_referee_stripes.png"
}
""")
	with open(os.path.join(MAT_DIR, "hub_screen.vmat"), "w", newline="\n") as f:
		f.write("""// Hub big screen: the coliseum camera feed (Code/Hub/HubArenaScreen.cs)
Layer0
{
	shader "shaders/hub_screen.shader"

	HubScreenBrightness "0.800"
}
""")
	m["screen"] = "materials/hub/hub_screen.vmat"
	return m


# ---------------------------------------------------------------------------------------------------------------------
# Barrel model: 10-sided, bellied, faceted; OBJ (Y-up like Blender's exporter) + vmdl + pixel_lit vmat + texture.
# ---------------------------------------------------------------------------------------------------------------------

def make_barrel():
	out = os.path.join(ASSETS, "models", "hub", "barrel")
	os.makedirs(out, exist_ok=True)
	sides = 10
	rings = [(0.0, 0.27), (0.12, 0.31), (0.45, 0.34), (0.78, 0.31), (0.9, 0.27)]  # (height m, radius m)
	verts, uvs, faces = [], [], []

	def v(p, uv):
		verts.append(p)
		uvs.append(uv)
		return len(verts)

	for i in range(len(rings) - 1):
		(z0, r0), (z1, r1) = rings[i], rings[i + 1]
		for s in range(sides):
			a0 = 2 * math.pi * s / sides
			a1 = 2 * math.pi * (s + 1) / sides
			u0, u1 = s / sides, (s + 1) / sides
			p = [(r0 * math.cos(a0), r0 * math.sin(a0), z0), (r0 * math.cos(a1), r0 * math.sin(a1), z0),
				 (r1 * math.cos(a1), r1 * math.sin(a1), z1), (r1 * math.cos(a0), r1 * math.sin(a0), z1)]
			t = [(u0, z0 / 0.9 * 0.75), (u1, z0 / 0.9 * 0.75), (u1, z1 / 0.9 * 0.75), (u0, z1 / 0.9 * 0.75)]
			ids = [v(p[k], t[k]) for k in range(4)]
			faces.append((ids[0], ids[1], ids[2]))
			faces.append((ids[0], ids[2], ids[3]))
	for z, r, flip in ((0.0, 0.27, True), (0.9, 0.27, False)):
		c = v((0, 0, z), (0.5, 0.875))
		for s in range(sides):
			a0 = 2 * math.pi * s / sides
			a1 = 2 * math.pi * (s + 1) / sides
			i0 = v((r * math.cos(a0), r * math.sin(a0), z), (0.5 + 0.12 * math.cos(a0), 0.875 + 0.12 * math.sin(a0)))
			i1 = v((r * math.cos(a1), r * math.sin(a1), z), (0.5 + 0.12 * math.cos(a1), 0.875 + 0.12 * math.sin(a1)))
			faces.append((c, i1, i0) if flip else (c, i0, i1))

	lines = ["# hub barrel - Tools/hub/generate_hub.py (metres, written Y-up)", "o barrel", "usemtl barrel", "s off"]
	lines += [f"v {x:.5f} {z:.5f} {-y:.5f}" for x, y, z in verts]
	lines += [f"vt {u:.5f} {t:.5f}" for u, t in uvs]
	lines += [f"f {a}/{a} {b}/{b} {c}/{c}" for a, b, c in faces]
	with open(os.path.join(out, "barrel.obj"), "w", newline="\n") as f:
		f.write("\n".join(lines) + "\n")

	# Texture: bottom 3/4 = staves (vertical planks) with two iron hoops; top quarter = lid planks.
	img = np.zeros((256, 256, 3), np.float32)
	staves = [(132, 88, 50), (122, 80, 46), (140, 96, 56)]
	for s in range(10):
		img[64:, s * 25:(s + 1) * 26] = np.array(staves[s % 3], np.float32)
		img[64:, s * 25:s * 25 + 2] = (84, 56, 32)
	for band in (64 + 20, 64 + 150, 64 + 172):
		img[band:band + 9, :] = (66, 66, 70)
		img[band:band + 2, :] = (96, 96, 100)
	img[:64, :] = (120, 82, 48)
	for k in range(0, 256, 22):
		img[:64, k:k + 2] = (84, 56, 32)
	# The OBJ v runs bottom-up, the image top-down: flip so v 0 is the image's last row.
	Image.fromarray(np.clip(img[::-1], 0, 255).astype(np.uint8), "RGB").save(os.path.join(out, "barrel.png"))
	with open(os.path.join(out, "barrel.vmat"), "w", newline="\n") as f:
		f.write("""Layer0
{
	shader "shaders/pixel_lit.shader"

	PixelRoughness "0.900"
	PixelSpecular "0.000"
	PixelFlatShading "1.000"
	TextureColor "models/hub/barrel/barrel.png"
}
""")
	vmdl = open(os.path.join(ROOT, "Tools", "item_models", "itemgen", "export.py"), encoding="utf-8").read()
	start = vmdl.index('VMDL = """') + len('VMDL = """')
	template = vmdl[start:vmdl.index('"""', start)]
	with open(os.path.join(out, "barrel.vmdl"), "w", newline="\n") as f:
		f.write(template.format(name="barrel", vmat="models/hub/barrel/barrel.vmat", obj="models/hub/barrel/barrel.obj",
								scale=U, surface="wood"))
	return "models/hub/barrel/barrel.vmdl"


# ---------------------------------------------------------------------------------------------------------------------
# Prefab building
# ---------------------------------------------------------------------------------------------------------------------

class Node:
	def __init__(self, name, pos=(0, 0, 0), rot=None, scale=(1, 1, 1), tags="", parent=None):
		self.name = name
		self.path = (parent.path + "/" if parent else "") + name
		self.guid = gid("obj:" + self.path)
		self.pos = pos  # metres, parent-local
		self.rot = rot or "0,0,0,1"
		self.scale = scale
		self.tags = tags
		self.components = []
		self.children = []
		if parent:
			parent.children.append(self)

	def comp(self, type_name, **props):
		c = {"__type": type_name, "__guid": gid(f"comp:{self.path}:{type_name}:{len(self.components)}"), "__enabled": True,
			 "Flags": 0}
		c.update(props)
		self.components.append(c)
		return c

	def ref(self):
		return {"_type": "gameobject", "go": self.guid}

	def json(self):
		return {
			"__guid": self.guid, "__version": 2, "Flags": 0, "Name": self.name,
			"Position": f3([p * U for p in self.pos]), "Rotation": self.rot, "Scale": f3(self.scale),
			"Tags": self.tags, "Enabled": True, "NetworkMode": 1, "NetworkFlags": 0, "NetworkOrphaned": 0,
			"NetworkTransmit": True, "OwnerTransfer": 1,
			"Components": self.components,
			"Children": [c.json() for c in self.children],
		}


def comp_ref(node, comp):
	return {"_type": "component", "component_id": comp["__guid"], "go": node.guid,
			"component_type": comp["__type"].split(".")[-1]}


def renderer(node, model, material=None, tint="1,1,1,1"):
	return node.comp("Sandbox.ModelRenderer", BodyGroups=18446744073709551615, CreateAttachments=False, LodOverride=None,
					 MaterialGroup=None, MaterialOverride=material, Materials=None, Model=model,
					 RenderOptions={"GameLayer": True, "OverlayLayer": False, "BloomLayer": False, "AfterUILayer": False},
					 RenderType="On", Tint=tint)


def box(parent, name, center, size, mat, collide=True, rot=None, tags=""):
	"""A box of `size` metres centred at `center` (parent-local metres)."""
	n = Node(name, center, rot, (size[0] * U / 50.0, size[1] * U / 50.0, size[2] * U / 50.0), tags, parent)
	renderer(n, BOX, mat)
	if collide:
		n.comp("Sandbox.BoxCollider", Center="0,0,0", IsTrigger=False, Scale="50,50,50", Static=True, Surface=None)
	return n


def span(parent, name, x0, x1, y0, y1, z0, z1, mat, collide=True, tags=""):
	return box(parent, name, ((x0 + x1) / 2, (y0 + y1) / 2, (z0 + z1) / 2), (x1 - x0, y1 - y0, z1 - z0), mat, collide, tags=tags)


def blocker(parent, name, x0, x1, y0, y1, z0, z1):
	"""An invisible static wall: a collider with no renderer (the stands' front barrier)."""
	n = Node(name, ((x0 + x1) / 2, (y0 + y1) / 2, (z0 + z1) / 2), None, ((x1 - x0) * U / 50.0, (y1 - y0) * U / 50.0,
			 (z1 - z0) * U / 50.0), "", parent)
	n.comp("Sandbox.BoxCollider", Center="0,0,0", IsTrigger=False, Scale="50,50,50", Static=True, Surface=None)
	return n


def point_light(parent, name, pos, color, radius_m, brightness=1.0):
	n = Node(name, pos, None, (1, 1, 1), "", parent)
	n.comp("Sandbox.PointLight", LightColor=color, Radius=radius_m * U, Attenuation=1.0, Shadows=False,
		   FogMode="Disabled", FogStrength=0.0)
	return n


def ring(parent, name, center, radius, seg_len_scale, thickness, mat, plane="xz", count=16, collide=False, yaw=0.0):
	"""A ring of `count` box segments, centre `center`, in the given plane ('xz' faces Y, 'yz' faces X)."""
	g = Node(name, center, quat(yaw=yaw), (1, 1, 1), "", parent)
	seg = 2 * math.pi * radius / count * seg_len_scale
	for i in range(count):
		th = 2 * math.pi * (i + 0.5) / count
		if plane == "xz":
			pos = (radius * math.cos(th), 0.0, radius * math.sin(th))
			rot = quat(pitch=-(math.degrees(th) + 90.0))
			size = (seg, thickness, thickness)
		else:  # yz: segment along the tangent in the YZ plane = local X rotated onto Y then rolled
			pos = (0.0, radius * math.cos(th), radius * math.sin(th))
			rot = quat(roll=math.degrees(th) + 90.0)
			size = (thickness, seg, thickness)
		box(g, f"Seg{i:02d}", pos, size, mat, collide, rot=rot)
	return g


# ---------------------------------------------------------------------------------------------------------------------

def look_at(frm, to):
	"""quat() angles for a camera at `frm` looking at `to` (metres)."""
	dx, dy, dz = to[0] - frm[0], to[1] - frm[1], to[2] - frm[2]
	yaw = math.degrees(math.atan2(dy, dx))
	pitch = math.degrees(math.atan2(-dz, math.hypot(dx, dy)))
	return quat(pitch=pitch, yaw=yaw)


# Layout (hub-local metres; the portal fountain is the origin, +Y north). Mark 2026-11-10: a 1000 x 1000 m enclosed tron
# hall with the coliseum and the trial cube standing inside it as buildings you can walk all the way round.
HALL = (-620.0, 380.0, -420.0, 580.0)   # x0, x1, y0, y1
HALL_H = 140.0
COL_C = (0.0, 270.0)                    # coliseum floor centre
COL_HX, COL_HY = 75.0, 50.0             # 150 x 100 m floor
CUBE = (-600.0, -100.0, -375.0, 75.0)   # 500 x 450 m trial cube: 2.5x the testscene1 jungle gym's 450 x 200 m
CUBE_H = 125.0                          # one gym cell above the gym's top bars (no climbing out over the wall)
# The time trial's jungle gym (Mark 2026-12-14: "time trial arena = tiny monkey bars ... for now use the jungle gym, clean
# it up, better texture; layouts later"). testscene1's JungleGymParent, measured: 1729 dev boxes, every one a 25 m bar
# 0.625 m thick (25 units), on a 25 m lattice of 18 x 8 nodes and 5 levels (z 0..100 m); its x / y bars were centred on
# the nodes (12.5 m overhang past the end posts, 450 x 200 m footprint) and two posts were misplaced and overlapped. Here
# the same bars and spacing, cleaned up: one continuous bar per lattice line (no overlaps or duplicates), node to node on
# a 19 x 9 node grid (the same 450 x 200 m footprint), horizontal levels at 25 / 50 / 75 / 100 m (the half-buried floor
# level is dropped), and a post from the floor to the top level at every node.
GYM_CELL = 25.0                          # lattice spacing (m)
GYM_BAR = 0.625                          # bar thickness (m), testscene1's 25 units
GYM_NX, GYM_NY = 19, 9                   # nodes along x (the course) and y
GYM_LEVELS = (25.0, 50.0, 75.0, 100.0)   # horizontal bar levels above the floor (m)
FLOOR_LIFT = 0.05                       # building floors sit just above the hall floor (no z-fighting)


def build_hub(m, barrel):
	root = Node("hub")
	root.comp("Survival.HubWorld")  # ArrivalPoint set below

	# ---- the hall: floor, four walls, roof, all tron ------------------------------------------------------------
	hx0, hx1, hy0, hy1 = HALL
	hall = Node("Hall", parent=root)
	span(hall, "Floor", hx0, hx1, hy0, hy1, -1, 0, m["hall"])
	span(hall, "Roof", hx0 - 1, hx1 + 1, hy0 - 1, hy1 + 1, HALL_H, HALL_H + 1, m["hall"])
	span(hall, "WallWest", hx0 - 1, hx0, hy0 - 1, hy1 + 1, 0, HALL_H, m["hall"])
	span(hall, "WallEast", hx1, hx1 + 1, hy0 - 1, hy1 + 1, 0, HALL_H, m["hall"])
	span(hall, "WallSouth", hx0, hx1, hy0 - 1, hy0, 0, HALL_H, m["hall"])
	span(hall, "WallNorth", hx0, hx1, hy1, hy1 + 1, 0, HALL_H, m["hall"])
	for i, (x0, x1, y0, y1) in enumerate([(hx0, hx1, hy0, hy0 + 0.1), (hx0, hx1, hy1 - 0.1, hy1),
										  (hx0, hx0 + 0.1, hy0, hy1), (hx1 - 0.1, hx1, hy0, hy1)]):
		span(hall, f"SkirtTrim{i}", x0, x1, y0, y1, 0, 0.4, m["magenta"], collide=False)
	# Neon strips from the fountain to the lobby door and to the trial building door.
	span(hall, "PathNorth", -0.3, 0.3, 6, COL_C[1] - COL_HY - 22.5, 0, 0.03, m["cyan"], collide=False)
	span(hall, "PathWest", CUBE[1] + 20.5, -6, -0.3, 0.3, 0, 0.03, m["cyan"], collide=False)
	# No hall lights: the hall is lit by its own neon (lamps washed the black panels grey); buildings carry their own.

	# Fountain: octagonal basin, pedestal, the purple portal standing in it (faces south / north).
	fountain = Node("PortalFountain", parent=hall)
	for i in range(8):
		th = 2 * math.pi * i / 8
		box(fountain, f"Basin{i}", (5 * math.cos(th), 5 * math.sin(th), 0.3), (4.2, 0.6, 0.6), m["neon"],
			rot=quat(yaw=math.degrees(th) + 90))
		box(fountain, f"BasinTrim{i}", (5 * math.cos(th), 5 * math.sin(th), 0.62), (4.2, 0.62, 0.04), m["magenta"],
			collide=False, rot=quat(yaw=math.degrees(th) + 90))
	# Pool: a 16-gon of eight overlapping strips, inside the basin walls.
	for i in range(8):
		box(fountain, f"Pool{i}", (0, 0, 0.04), (8.9, 8.9 * math.tan(math.radians(11.25)) * 1.02, 0.08), m["portal"],
			collide=False, rot=quat(yaw=i * 22.5))
	box(fountain, "Pedestal", (0, 0, 0.3), (3, 1.4, 0.6), m["neon"])
	ring(fountain, "PortalRing", (0, 0, 2.8), 2.2, 1.08, 0.35, m["purple"], plane="xz", count=20, collide=True)
	disc = Node("PortalDisc", (0, 0, 2.8), parent=fountain)
	for i in range(8):
		box(disc, f"Disc{i}", (0, 0, 0), (4.3, 0.06, 4.3 * math.tan(math.radians(11.25)) * 1.02), m["portal"],
			collide=False, rot=quat(pitch=i * 22.5))
	portal = Node("ReturnPortal", (0, 0, 0.6), parent=fountain)
	portal.comp("Survival.HubPortal", Kind="ToWorld", RadiusMeters=1.9, CentreHeightMeters=2.2)
	point_light(fountain, "PortalGlow", (0, 0, 3), "0.7,0.35,1,1", 14)
	arrival = Node("ArrivalPoint", (0, -10, 0), quat(yaw=90), parent=hall)
	root.components[0]["ArrivalPoint"] = arrival.ref()

	cx, cy = COL_C
	fy0, fy1 = cy - COL_HY, cy + COL_HY      # arena floor y range
	ly0, ly1 = fy0 - 22, fy0 - 2             # lobby interior y range (its north wall is the arena's south wall)
	H = 12.0

	# ---- lobby (arena building), against the coliseum's south side --------------------------------------------------
	lobby = Node("Lobby", parent=root)
	LX = 60.0
	span(lobby, "Floor", -LX, LX, ly0, fy0, -1, FLOOR_LIFT, m["neon"])
	span(lobby, "Roof", -LX - 0.5, LX + 0.5, ly0 - 0.5, fy0, H, H + 0.5, m["neon"])
	span(lobby, "WallSouthW", -LX - 0.5, -4, ly0 - 0.5, ly0, 0, H, m["neon"])
	span(lobby, "WallSouthE", 4, LX + 0.5, ly0 - 0.5, ly0, 0, H, m["neon"])
	span(lobby, "DoorLintel", -4, 4, ly0 - 0.5, ly0, 5, H, m["neon"])
	span(lobby, "DoorTrim", -4, 4, ly0 - 0.55, ly0 + 0.05, 4.9, 5.1, m["cyan"], collide=False)
	span(lobby, "SignArena", -12, 12, ly0 - 0.6, ly0 - 0.5, 7, 9, m["magenta"], collide=False)
	span(lobby, "WallWest", -LX - 0.5, -LX, ly0, ly1, 0, H, m["neon"])
	span(lobby, "WallEast", LX, LX + 0.5, ly0, ly1, 0, H, m["neon"])
	# Hall / wing dividers with wide openings (left = bar, right = games).
	for side, x in (("W", -10), ("E", 10)):
		span(lobby, f"Divider{side}S", x - 0.25, x + 0.25, ly0, ly0 + 5, 0, H, m["neon"])
		span(lobby, f"Divider{side}N", x - 0.25, x + 0.25, ly1 - 5, ly1, 0, H, m["neon"])
		span(lobby, f"Divider{side}Top", x - 0.25, x + 0.25, ly0 + 5, ly1 - 5, 6, H, m["neon"])
	# North wall = the coliseum's south wall, with the fish-tank window in the hall.
	span(lobby, "WallNorthW", -LX - 0.5, -10, ly1, fy0, 0, H, m["neon"])
	span(lobby, "WallNorthE", 10, LX + 0.5, ly1, fy0, 0, H, m["neon"])
	span(lobby, "WindowSill", -10, 10, ly1, fy0, 0, 0.5, m["neon"])
	span(lobby, "WindowHead", -10, 10, ly1, fy0, 9, H, m["neon"])
	span(lobby, "Window", -10, 10, ly1 + 0.9, ly1 + 1.1, 0.5, 9, m["glass"])
	for i, x in enumerate((-5, 0, 5)):
		span(lobby, f"WindowMullion{i}", x - 0.08, x + 0.08, ly1 + 0.8, ly1 + 1.2, 0.5, 9, m["metal"])
	span(lobby, "WindowTrim", -10, 10, ly1 - 0.05, ly1 + 0.05, 9, 9.15, m["cyan"], collide=False)
	for name, x in (("Hall", 0), ("Bar", -35), ("Games", 35)):
		point_light(lobby, f"Light{name}A", (x, ly0 + 5, H - 1), "0.55,0.85,1,1", 18)
		point_light(lobby, f"Light{name}B", (x, ly1 - 5, H - 1), "0.55,0.85,1,1", 18)
	hall_return = Node("ArenaReturnPoint", (0, ly0 + 5, 0), quat(yaw=90), parent=lobby)

	# Arena queue kiosk in the hall, beside the window.
	kiosk = Node("ArenaKiosk", (-7, ly1 - 1.5, 0), quat(yaw=-90), parent=lobby)
	box(kiosk, "Body", (0, 0, 0.55), (0.8, 1.2, 1.1), m["neon"])
	box(kiosk, "Screen", (0.42, 0, 1.25), (0.05, 1.0, 0.6), m["cyan"], collide=False)

	# Bar wing: counter + bookie along the south wall, benches facing the big screen on the west wall.
	bar = Node("Bar", parent=lobby)
	span(bar, "Counter", -52, -20, ly0 + 2.6, ly0 + 3.6, 0, 1.1, m["wood"])
	span(bar, "CounterTop", -52.1, -19.9, ly0 + 2.5, ly0 + 3.7, 1.1, 1.18, m["metal"])
	span(bar, "CounterTrim", -52, -20, ly0 + 3.6, ly0 + 3.65, 0.9, 1.0, m["cyan"], collide=False)
	span(bar, "BackShelf", -52, -20, ly0, ly0 + 0.5, 1.4, 3.2, m["wood"])
	for i, x in enumerate(range(-50, -20, 3)):
		box(bar, f"Stool{i}", (x, ly0 + 4.4, 0.35), (0.5, 0.5, 0.7), m["metal"])
	bench_y = (ly0 + ly1) / 2 + 2
	for r, x in enumerate((-48, -42, -36, -30)):
		box(bar, f"Bench{r}", (x, bench_y, 0.25), (1.0, 10.0, 0.5), m["wood"])
		box(bar, f"BenchBack{r}", (x + 0.45, bench_y, 0.75), (0.15, 10.0, 0.5), m["wood"])
	scr_y = (ly0 + ly1) / 2 + 1
	screen = box(bar, "BigScreen", (-LX + 0.15, scr_y, 6.0), (0.1, 17.6, 9.9), m["screen"], collide=False, rot=quat(yaw=180))
	span(bar, "ScreenFrame", -LX, -LX + 0.1, scr_y - 9.1, scr_y + 9.1, 0.85, 11.15, m["metal"], collide=False)
	span(bar, "ScreenTrim", -LX + 0.08, -LX + 0.12, scr_y - 9.0, scr_y + 9.0, 11.05, 11.1, m["magenta"], collide=False)
	bookie = Node("Bookie", (-36, ly0 + 1.6, 0), quat(yaw=90), parent=bar)
	bookie.comp("Sandbox.SkinnedModelRenderer", AnimationGraph=None, BodyGroups=18446744073709551615, BoneMergeTarget=None,
				CreateAttachments=False, CreateBoneObjects=False, LodOverride=None, MaterialGroup=None,
				MaterialOverride=None, Materials=None, Model="models/citizen/citizen.vmdl", Morphs={}, Parameters={},
				PlaybackRate=1, RenderOptions={"GameLayer": True, "OverlayLayer": False, "BloomLayer": False,
											   "AfterUILayer": False}, RenderType="On", Sequence={}, Tint="1,1,1,1",
				UseAnimGraph=True)
	bookie.comp("Survival.HubKiosk", Kind="Bets", Prompt="Place Bets", ReachMeters=4.0, LookConeDegrees=30.0,
				TargetHeightMeters=1.4)
	board = bookie.comp("Survival.HubBetBoard")  # Arena set once the coliseum exists
	# Commend button: a glowing pedestal in front of the screen, off to one side (any one press locks the screen on the cameraman).
	commend = Node("CommendButton", (-LX + 5, scr_y + 6, 0), quat(yaw=0), parent=bar)
	box(commend, "Post", (0, 0, 0.55), (0.6, 0.6, 1.1), m["metal"])
	box(commend, "Button", (0, 0, 1.15), (0.5, 0.5, 0.1), m["magenta"], collide=False)
	commend.comp("Survival.HubKiosk", Kind="Commend", Prompt="Commend Cameraman", ReachMeters=3.0, LookConeDegrees=35.0,
				 TargetHeightMeters=1.1)

	# Games wing: the Stratagem Hero cabinet against the north wall, facing the room.
	games = Node("Games", parent=lobby)
	cab = Node("StratagemCabinet", (35, ly1 - 0.7, 0), quat(yaw=-90), parent=games)
	box(cab, "Body", (0, 0, 1.0), (0.9, 1.2, 2.0), m["metal"])
	box(cab, "Screen", (0.47, 0, 1.45), (0.04, 0.9, 0.6), m["cyan"], collide=False)
	box(cab, "Panel", (0.6, 0, 1.0), (0.4, 1.1, 0.12), m["neon"], rot=quat(pitch=-15))
	box(cab, "Marquee", (0.3, 0, 2.15), (0.3, 1.2, 0.3), m["magenta"], collide=False)
	cab.comp("Survival.HubKiosk", Kind="Stratagem", Prompt="Play Stratagem Hero", ReachMeters=3.5, LookConeDegrees=35.0,
			 TargetHeightMeters=1.3)
	cab.comp("Survival.StratagemMachine")
	span(games, "SignStratagem", 27, 43, ly1 - 0.2, ly1, 6.5, 7.5, m["magenta"], collide=False)

	# ---- coliseum: 150 x 100 m floor, podium, six tiers of stands, arcade facade --------------------------------------
	col = Node("Coliseum", parent=root)
	X, PH = COL_HX, 5.0
	span(col, "Floor", -X, X, fy0, fy1, -1, FLOOR_LIFT, m["sand"])
	span(col, "PodiumN", -X - 1, X + 1, fy1, fy1 + 1, 0, PH, m["stone"])
	span(col, "PodiumW", -X - 1, -X, fy0, fy1, 0, PH, m["stone"])
	span(col, "PodiumE", X, X + 1, fy0, fy1, 0, PH, m["stone"])
	span(col, "PodiumLightN", -X - 1, X + 1, fy1 - 0.05, fy1, PH - 0.3, PH - 0.15, m["light"], collide=False)
	span(col, "PodiumLightW", -X, -X + 0.05, fy0, fy1, PH - 0.3, PH - 0.15, m["light"], collide=False)
	span(col, "PodiumLightE", X - 0.05, X, fy0, fy1, PH - 0.3, PH - 0.15, m["light"], collide=False)
	TIERS, TD, TR = 6, 3.0, 2.5
	for t in range(TIERS):
		top = PH + 2.5 + TR * t
		d0 = TD * t
		span(col, f"TierN{t}", -X - 1 - TD * (t + 1), X + 1 + TD * (t + 1), fy1 + 1 + d0, fy1 + 1 + d0 + TD, 0, top, m["stone"])
		span(col, f"TierW{t}", -X - 1 - d0 - TD, -X - 1 - d0, fy0, fy1 + 1 + d0, 0, top, m["stone"])
		span(col, f"TierE{t}", X + 1 + d0, X + 1 + d0 + TD, fy0, fy1 + 1 + d0, 0, top, m["stone"])
		span(col, f"TierLightN{t}", -X - 1 - TD * (t + 1), X + 1 + TD * (t + 1), fy1 + 0.95 + d0, fy1 + 1 + d0, top - 0.3,
			 top - 0.12, m["light"], collide=False)
		span(col, f"TierLightW{t}", -X - 1 - d0 - 0.05, -X - 1 - d0, fy0, fy1 + 1 + d0, top - 0.3, top - 0.12, m["light"],
			 collide=False)
		span(col, f"TierLightE{t}", X + 1 + d0, X + 1 + d0 + 0.05, fy0, fy1 + 1 + d0, top - 0.3, top - 0.12, m["light"],
			 collide=False)
	outer = X + 1 + TD * TIERS        # facade line (x), the back of the top tier
	outer_y = fy1 + 1 + TD * TIERS    # facade line (y)
	FH = 28.0                         # three storeys
	fac = Node("Facade", parent=col)
	span(fac, "BackN", -outer - 1, outer + 1, outer_y, outer_y + 1, 0, FH, m["metal"])
	span(fac, "BackW", -outer - 1, -outer, ly0 - 0.5, outer_y, 0, FH, m["metal"])
	span(fac, "BackE", outer, outer + 1, ly0 - 0.5, outer_y, 0, FH, m["metal"])
	for storey in range(3):
		zt = FH / 3 * (storey + 1)
		span(fac, f"BandN{storey}", -outer, outer, outer_y - 0.5, outer_y, zt - 0.9, zt, m["stone"])
		span(fac, f"BandW{storey}", -outer, -outer + 0.5, fy0, outer_y, zt - 0.9, zt, m["stone"])
		span(fac, f"BandE{storey}", outer - 0.5, outer, fy0, outer_y, zt - 0.9, zt, m["stone"])
		span(fac, f"GlowN{storey}", -outer, outer, outer_y - 0.55, outer_y - 0.5, zt - 1.2, zt - 1.0, m["light"], collide=False)
		span(fac, f"GlowW{storey}", -outer + 0.5, -outer + 0.55, fy0, outer_y, zt - 1.2, zt - 1.0, m["light"], collide=False)
		span(fac, f"GlowE{storey}", outer - 0.55, outer - 0.5, fy0, outer_y, zt - 1.2, zt - 1.0, m["light"], collide=False)
	for i, x in enumerate(np.arange(-outer + 3, outer - 1, 6.0)):
		span(fac, f"PierN{i}", x - 0.9, x + 0.9, outer_y - 1.0, outer_y, 0, FH, m["stone"])
	for i, y in enumerate(np.arange(fy0 + 3, outer_y - 1, 6.0)):
		span(fac, f"PierW{i}", -outer, -outer + 1.0, y - 0.9, y + 0.9, 0, FH, m["stone"])
		span(fac, f"PierE{i}", outer - 1.0, outer, y - 0.9, y + 0.9, 0, FH, m["stone"])
	span(col, "RoofEdgeN", -outer - 1, outer + 1, outer_y - 2, outer_y + 1, FH, FH + 0.8, m["stone"])
	span(col, "RoofEdgeW", -outer - 1, -outer + 2, ly0 - 0.5, outer_y - 2, FH, FH + 0.8, m["stone"])
	span(col, "RoofEdgeE", outer - 2, outer + 1, ly0 - 0.5, outer_y - 2, FH, FH + 0.8, m["stone"])
	# South side: the lobby fills the middle; stone wings either side of it out to the facade corners, a parapet above.
	# Each wing has a 3 m tunnel from the hall up to the first tier (the stands' entrances, Mark 2026-12-14): a door in
	# its south face, stairs rising north to a landing level with tier 0, which it opens onto.
	tun_w = TD                             # tunnel width = tier depth, lined up with tier 0 (x -79..-76 on the west)
	tun_door_h = 5.0
	tun_head = 12.0                        # tunnel ceiling
	tun_top = PH + 2.5                     # tier 0's walking surface
	stair_y0, stair_y1 = ly0 + 1.0, fy0 - 6.5   # stairs from just inside the door to the landing
	for name, sgn in (("W", -1), ("E", 1)):
		near, far = X + 1, X + 1 + tun_w   # |x| of the tunnel's inner / outer side
		def sx(a, b):
			return (min(sgn * a, sgn * b), max(sgn * a, sgn * b))
		wing = Node(f"South{name}", parent=col)
		span(wing, "Outer", *sx(far, outer), ly0 - 0.5, fy0, 0, FH, m["stone"])
		span(wing, "Inner", *sx(LX + 0.5, near), ly0 - 0.5, fy0, 0, FH, m["stone"])
		span(wing, "TunnelRoof", *sx(near, far), ly0 - 0.5, fy0, tun_head, FH, m["stone"])
		span(wing, "DoorLintel", *sx(near, far), ly0 - 0.5, ly0 + 0.5, tun_door_h, tun_head, m["stone"])
		span(wing, "DoorTrim", *sx(near, far), ly0 - 0.55, ly0 - 0.45, tun_door_h - 0.1, tun_door_h + 0.1, m["cyan"],
			 collide=False)
		steps = 24                         # 0.3125 m rises (under the controller's 0.45 m step height)
		run = (stair_y1 - stair_y0) / steps
		for k in range(1, steps + 1):
			span(wing, f"Stair{k:02d}", *sx(near, far), stair_y0 + run * (k - 1), fy0, 0, tun_top * k / steps, m["stone"])
		span(wing, "Landing", *sx(near, far), stair_y1, fy0, 0, tun_top, m["stone"])
		point_light(wing, "TunnelLight", (sgn * (near + far) / 2, (stair_y0 + fy0) / 2, tun_head - 1), "0.55,0.85,1,1", 14)
	span(col, "ParapetS", -LX - 0.5, LX + 0.5, ly1, fy0, H + 0.5, FH * 0.6, m["stone"])
	stands_comp = build_stands(col, m, X, PH, TIERS, TD, TR, fy0, fy1, cy)
	# Floodlights: six high, wide lamps so the whole floor is evenly lit (low narrow ones left hard circles).
	for i, (x, y) in enumerate([(x, cy + dy) for x in (-45, 0, 45) for dy in (-25, 25)]):
		point_light(col, f"Flood{i}", (x, y, 55), "0.75,0.7,0.6,1", 115)

	# The arena session: centre of the floor, team spawns at the short ends (behind the forts layout's forts), players
	# return to the hall. The match layouts (data/arena_layouts.json) stand on the floor surface (FLOOR_LIFT).
	arena = Node("ArenaSession", (cx, cy, 0), parent=col)
	spawn_a = Node("TeamSpawnA", (-65, cy, 0.2), quat(yaw=0), parent=col)
	spawn_b = Node("TeamSpawnB", (65, cy, 0.2), quat(yaw=180), parent=col)
	cam_spawn = Node("CameramanSpawn", (0, fy0 + 4, 0.2), quat(yaw=90), parent=col)
	arena_comp = arena.comp("Survival.ArenaSession", ArenaCenter=None, ArenaRadiusMeters=92.0,
							TeamSpawnPoints=[spawn_a.ref(), spawn_b.ref()], ReturnPoint=hall_return.ref(),
							CountdownBeatSeconds=1.0, FinishedHoldSeconds=6.0, BettingWindowSeconds=30.0,
							CameramanSpawn=cam_spawn.ref(), LogArena=True, UseLayouts=True,
							LayoutFloorOffsetMeters=FLOOR_LIFT, LayoutPiecesPerFrame=12)
	stands_comp["Session"] = comp_ref(arena, arena_comp)
	kiosk.comp("Survival.ArenaMenuButton", ReachMeters=6.0, LookConeDegrees=40.0)
	board["Arena"] = comp_ref(arena, arena_comp)

	# Feed camera + the fixed angles round the floor (the screen cycles them every 10 s).
	feed = Node("FeedCamera", (0, fy0 + 2, 22), look_at((0, fy0 + 2, 22), (cx, cy, 0)), parent=col)
	cam_comp = feed.comp("Sandbox.CameraComponent", BackgroundColor="0.1,0.1,0.12,1", ClearFlags="All", FieldOfView=75,
						 IsMainCamera=False, Orthographic=False, OrthographicHeight=1204, Priority=-10,
						 RenderExcludeTags="", RenderTags="", TargetEye="None", Viewport="0,0,1,1", ZFar=60000, ZNear=10)
	angles = Node("FeedAngles", parent=col)
	shots = [("SouthHigh", (0, fy0 + 2, 22), (cx, cy, 0)),
			 ("NorthStands", (0, fy1 + 12, 26), (cx, cy, 0)),
			 ("WestStands", (-X - 12, cy, 22), (cx, cy, 0)),
			 ("EastStands", (X + 12, cy, 22), (cx, cy, 0)),
			 ("CornerLow", (-X + 6, fy0 + 6, 3), (cx, cy, 2)),
			 ("FortA", (-35, cy + 30, 14), (-50, cy, 4)),
			 ("FortB", (35, cy - 30, 14), (50, cy, 4))]
	angle_refs = [Node(name, frm, look_at(frm, to), parent=angles).ref() for name, frm, to in shots]
	angle_refs.append(Node("Overhead", (cx, cy, 70), quat(pitch=89, yaw=90), parent=angles).ref())
	screen_comp = [c for c in screen.components if c["__type"] == "Sandbox.ModelRenderer"][0]
	bar.comp("Survival.HubArenaScreen", FeedCamera=comp_ref(feed, cam_comp), Screen=comp_ref(screen, screen_comp),
			 Arena=comp_ref(arena, arena_comp), Angles=angle_refs, SecondsPerAngle=10.0, FeedWidth=480,
			 WatchDistanceMeters=60.0)

	# Barrel piles: the big one in the middle, two smaller ones off-centre.
	def pile(name, centre, spots, downs):
		g = Node(name, centre, parent=col)
		for i, (x, y, z, yaw) in enumerate(spots):
			b = Node(f"Barrel{i}", (x, y, z), quat(yaw=yaw), (1.4, 1.4, 1.4), "", g)
			renderer(b, barrel)
			b.comp("Sandbox.BoxCollider", Center=f"0,0,{0.45 * U:.4g}", IsTrigger=False,
				   Scale=f"{0.62 * U:.4g},{0.62 * U:.4g},{0.9 * U:.4g}", Static=True, Surface=None)
		for i, (x, y, yaw) in enumerate(downs):
			b = Node(f"BarrelDown{i}", (x, y, 0.47), quat(pitch=90, yaw=yaw), (1.4, 1.4, 1.4), "", g)
			renderer(b, barrel)
			b.comp("Sandbox.BoxCollider", Center=f"0,0,{0.45 * U:.4g}", IsTrigger=False,
				   Scale=f"{0.62 * U:.4g},{0.62 * U:.4g},{0.9 * U:.4g}", Static=True, Surface=None)

	pile("BarrelPile", (cx, cy, 0),
		 [(0, 0, 0, 0), (0.95, 0.2, 0, 30), (-0.9, 0.35, 0, 70), (0.25, -0.95, 0, 10), (-0.4, 0.95, 0, 50),
		  (0.4, -0.1, 1.26, 15), (-0.45, 0.3, 1.26, 45)], [(2.0, -0.6, 20), (-1.9, -0.9, 110)])
	pile("BarrelPileN", (cx + 18, cy + 24, 0), [(0, 0, 0, 0), (0.95, 0.3, 0, 40), (0.4, 0.1, 1.26, 20)], [(-1.6, 0.4, 70)])
	pile("BarrelPileS", (cx - 18, cy - 24, 0), [(0, 0, 0, 10), (-0.9, -0.2, 0, 60), (-0.4, -0.1, 1.26, 5)], [(1.7, -0.5, 160)])

	# ---- time trial: queue building on the cube's east face, the 500 x 450 m cube with the jungle gym ----------------
	qx0, qx1, qy0, qy1, qy_door = CUBE[1], CUBE[1] + 20, -12.0, 12.0, 3.0
	tt = Node("TimeTrial", parent=root)
	span(tt, "Floor", qx0, qx1, qy0, qy1, -1, FLOOR_LIFT, m["neon"])
	span(tt, "Roof", qx0, qx1 + 0.5, qy0 - 0.5, qy1 + 0.5, 8, 8.5, m["neon"])
	span(tt, "WallEastS", qx1, qx1 + 0.5, qy0 - 0.5, -qy_door, 0, 8, m["neon"])
	span(tt, "WallEastN", qx1, qx1 + 0.5, qy_door, qy1 + 0.5, 0, 8, m["neon"])
	span(tt, "DoorLintel", qx1, qx1 + 0.5, -qy_door, qy_door, 5, 8, m["neon"])
	span(tt, "DoorTrim", qx1 - 0.05, qx1 + 0.55, -qy_door, qy_door, 4.9, 5.1, m["cyan"], collide=False)
	span(tt, "SignTrials", qx1 + 0.5, qx1 + 0.6, -8, 8, 6, 7.5, m["magenta"], collide=False)
	span(tt, "WallSouth", qx0, qx1 + 0.5, qy0 - 0.5, qy0, 0, 8, m["neon"])
	span(tt, "WallNorth", qx0, qx1 + 0.5, qy1, qy1 + 0.5, 0, 8, m["neon"])
	point_light(tt, "Light", ((qx0 + qx1) / 2, 0, 7), "0.55,0.85,1,1", 20)
	desk = Node("TrialDesk", (qx0 + 3, 0, 0), quat(yaw=0), parent=tt)
	box(desk, "Body", (0, 0, 0.55), (1.0, 3.0, 1.1), m["neon"])
	box(desk, "Top", (0, 0, 1.12), (1.1, 3.1, 0.06), m["cyan"], collide=False)
	desk.comp("Survival.TimeTrialMenuButton", ReachMeters=6.0, LookConeDegrees=40.0)
	trial_exit = Node("TrialExitPoint", (qx1 - 6, 0, 0), quat(yaw=0), parent=tt)

	x0, x1, y0, y1 = CUBE
	cube = Node("TrialCube", parent=tt)
	span(cube, "Floor", x0, x1, y0, y1, -1, FLOOR_LIFT, m["grid"])
	span(cube, "WallWest", x0 - 1, x0, y0 - 1, y1 + 1, 0, CUBE_H, m["grid"])
	span(cube, "WallEast", x1, x1 + 1, y0 - 1, y1 + 1, 0, CUBE_H, m["grid"])
	span(cube, "WallSouth", x0, x1, y0 - 1, y0, 0, CUBE_H, m["grid"])
	span(cube, "WallNorth", x0, x1, y1, y1 + 1, 0, CUBE_H, m["grid"])
	# The course: the jungle gym centred in the cube, the start platform between it and the east wall (by the queue
	# building), the end platform between it and the west wall. The route runs the gym's length one cell up (between the
	# 25 m and 50 m levels) through the row of cells just north of its middle line, so racers swing from the 50 m bars.
	gx0 = (x0 + x1) / 2 - GYM_CELL * (GYM_NX - 1) / 2   # west node line
	gy0 = (y0 + y1) / 2 - GYM_CELL * (GYM_NY - 1) / 2   # south node line
	gx1, gy1 = gx0 + GYM_CELL * (GYM_NX - 1), gy0 + GYM_CELL * (GYM_NY - 1)
	route_y = (y0 + y1) / 2 + GYM_CELL / 2                # a cell centre (the middle line itself is a lattice line)
	route_z = GYM_LEVELS[0] + GYM_CELL / 2                 # 37.5 m
	plat_top = route_z - 2.0                               # racers stand 2 m under the ring line
	sx_, ex_ = x1 - 10, x0 + 10                            # platform centres
	span(cube, "StartPlatform", sx_ - 4, sx_ + 4, route_y - 4, route_y + 4, plat_top - 1, plat_top, m["neon"])
	span(cube, "StartColumn", sx_ - 1, sx_ + 1, route_y - 1, route_y + 1, 0, plat_top - 1, m["neon"])
	span(cube, "EndPlatform", ex_ - 4, ex_ + 4, route_y - 4, route_y + 4, plat_top - 1, plat_top, m["neon"])
	span(cube, "EndColumn", ex_ - 1, ex_ + 1, route_y - 1, route_y + 1, 0, plat_top - 1, m["neon"])
	for i, x in enumerate((sx_ - 4, sx_ + 4, ex_ - 4, ex_ + 4)):
		span(cube, f"PlatformTrim{i}", x - 0.05, x + 0.05, route_y - 4, route_y + 4, plat_top - 0.1, plat_top, m["cyan"],
			 collide=False)
	gym = Node("JungleGym", tags="grapple", parent=cube)
	h = GYM_BAR / 2
	xs = [gx0 + GYM_CELL * i for i in range(GYM_NX)]
	ys = [gy0 + GYM_CELL * j for j in range(GYM_NY)]
	for k, z in enumerate(GYM_LEVELS):
		for j, y in enumerate(ys):   # bars along x (the course direction), end post to end post
			span(gym, f"BarX_L{k}_{j:02d}", gx0 - h, gx1 + h, y - h, y + h, z - h, z + h, m["bar"])
		for i, x in enumerate(xs):   # bars along y
			span(gym, f"BarY_L{k}_{i:02d}", x - h, x + h, gy0 - h, gy1 + h, z - h, z + h, m["bar"])
	for i, x in enumerate(xs):       # posts: floor to the top level
		for j, y in enumerate(ys):
			span(gym, f"Post_{i:02d}_{j:02d}", x - h, x + h, y - h, y + h, 0, GYM_LEVELS[-1] + h, m["bar"])
	# Lights: two rows over the gym, under the cube's top.
	for i, x in enumerate(np.linspace(gx0 + 20, gx1 - 20, 5)):
		for j, y in enumerate((gy0 + 50, gy1 - 50)):
			point_light(cube, f"CourseLight{i}{j}", (float(x), y, GYM_LEVELS[-1] + 10), "1,1,1,1", 140)
	# The race: session at the start platform (racers spawn 1 m above it facing the course), rings 10 .. 15: 10 off the
	# start platform's west edge, 11 .. 14 inside the gym every 100 m (cell centres), 15 just off the end platform's east edge.
	start = Node("TrialStart", (sx_, route_y, plat_top), quat(yaw=180), parent=cube)
	finish_face = Node("TrialFaceTarget", (ex_, route_y, plat_top), parent=cube)
	start.comp("Survival.TimeTrialSession", SoloStartLocalOffset="0,0,40", TwoPlayerLeftLocalOffset="0,60,40",
			   TwoPlayerRightLocalOffset="0,-60,40", FaceTarget=finish_face.ref(), CountdownBeatSeconds=1.0,
			   FinishedHoldSeconds=10.0, CountdownBeep=None, GoBeep=None, LendGrapple=True, LogTimeTrial=True)
	ring_xs = [sx_ - 5.5] + [gx1 - GYM_CELL * (4 * k + 3.5) for k in range(4)] + [ex_ + 5.5]
	for k, x in enumerate(ring_xs):
		order = 10 + k
		cp = Node(f"Ring{order}", (float(x), route_y, route_z), parent=cube)
		cp.comp("Sandbox.SphereCollider", Center="0,0,0", IsTrigger=True, Radius=2.5 * U, Static=True, Surface=None)
		cp.comp("Survival.TimeTrialCheckpoint", Order=order, InactiveScale="0.4,0.4,0.4", ActiveScale="1,1,1")
		ring(cp, "Hoop", (0, 0, 0), 2.5, 1.08, 0.25, m["cyan" if order not in (10, 15) else "magenta"], plane="yz")
	for name, pos in (("ExitPadEnd", (ex_ - 1.5, route_y, plat_top)), ("ExitPadFloor", (x1 - 6, route_y + 8, 0))):
		pad = Node(name, pos, parent=cube)
		box(pad, "Pad", (0, 0, 0.05), (2.0, 2.0, 0.1), m["portal"], collide=False)
		pad.comp("Survival.HubPortal", Kind="Teleport", RadiusMeters=1.0, CentreHeightMeters=0.9, Target=trial_exit.ref())

	return root


def build_stands(col, m, X, PH, TIERS, TD, TR, fy0, fy1, cy):
	"""The coliseum stands' furniture and seating (Mark 2026-12-14: spectators sit during a match, Space / E gets them up,
	no roaming the arena area, no way onto the fight floor):
	  benches   0.45 m tall, 0.45 m deep, 1 m back from the tier's front edge, broken at the aisles. Not against the
	            riser behind: 0.9 m from it the third-person camera had 0.7 m of room and sat inside the sitter's head
	            (Mark 2026-12-14); from here it has about 2 m. The way along a tier is behind the bench.
	  aisles    stairs up every tier but the top: west / east at the floor's mid line, north at x = +-35; eight 0.3125 m
	            rises over the back 2 m of the tier; the bench is broken there, so the front metre is the way past them
	  barrier   an invisible wall along the stands' front edge (x = +-76, y = 321) from the podium top to 32 m: nobody
	            drops onto the floor from the stands, and no fighter climbs into them
	  seating   one ArenaStandRow per tier per side (its box is the spectator zone, its seats points on the bench line)
	            under an ArenaStands node, which seats non-fighters during a match
	Returns the ArenaStands component (its Session is wired by the caller)."""
	stands = Node("Stands", parent=col)
	furniture = Node("Furniture", parent=stands)
	bench_front, bench_depth, bench_h = 1.0, 0.45, 0.45   # depth from the tier front, size
	aisle_w, step_from, rises = 1.6, 1.0, 8
	step_run = (TD - step_from) / rises
	n_aisles = (-35.0, 35.0)

	def tier_top(t):
		return PH + 2.5 + TR * t

	# Bench + stair runs. A tier row is described by (name, t, along-axis range, front coordinate, facing sign, axis):
	# axis "y" = the row runs along Y (west / east sides, front at x = front), "x" = along X (north side, front at y).
	rows = []
	for t in range(TIERS):
		d0 = TD * t
		rows.append(("W", t, (fy0 + 4.0, fy1 + 1 + d0), -X - 1 - d0, -1, "y", (cy,)))
		rows.append(("E", t, (fy0 + 4.0, fy1 + 1 + d0), X + 1 + d0, 1, "y", (cy,)))
		rows.append(("N", t, (-(X + 1 + TD * (t + 1)), X + 1 + TD * (t + 1)), fy1 + 1 + d0, 1, "x", n_aisles))

	def box_at(node, name, along0, along1, depth0, depth1, z0, z1, front, sign, axis, mat):
		# depth is measured from the tier front back toward its riser (away from the arena)
		a, b = front + sign * depth0, front + sign * depth1
		lo, hi = min(a, b), max(a, b)
		if axis == "y":
			span(node, name, lo, hi, along0, along1, z0, z1, mat)
		else:
			span(node, name, along0, along1, lo, hi, z0, z1, mat)

	seat_root = Node("ArenaStands", parent=stands)
	stands_comp = seat_root.comp("Survival.ArenaStands", Session=None, SeatDelaySeconds=4.0, StandUpGraceSeconds=10.0,
								 StandUpStepMeters=0.55, TickSeconds=0.5, LogStands=True)
	for name, t, (a0, a1), front, sign, axis, aisles in rows:
		top = tier_top(t)
		has_stairs = t < TIERS - 1
		# Bench pieces between the aisles (no break on the top tier: no stairs there).
		cuts = sorted(aisles) if has_stairs else []
		edges = [a0] + [c for a in cuts for c in (a - aisle_w / 2 - 0.2, a + aisle_w / 2 + 0.2)] + [a1]
		for i in range(0, len(edges), 2):
			box_at(furniture, f"Bench{name}{t}_{i // 2}", edges[i], edges[i + 1], bench_front, bench_front + bench_depth,
				   top, top + bench_h, front, sign, axis, m["wood"])
		if has_stairs:
			for j, a in enumerate(aisles):
				for k in range(1, rises + 1):
					box_at(furniture, f"Aisle{name}{t}_{j}_{k}", a - aisle_w / 2, a + aisle_w / 2,
						   step_from + step_run * (k - 1), TD, top, top + TR * k / rises, front, sign, axis, m["stone"])
		# The row: centred on the tier's depth, on its surface, local +X toward the arena floor.
		mid_depth = front + sign * TD / 2
		mid_along = (a0 + a1) / 2
		if axis == "y":
			pos, yaw = (mid_depth, mid_along, top), (0 if sign < 0 else 180)
			# local +Y = world +Y facing +X (west), world -Y facing -X (east)
			local_aisles = [(a - mid_along) * (1 if sign < 0 else -1) for a in cuts]
		else:
			pos, yaw = (mid_along, mid_depth, top), -90
			local_aisles = [a - mid_along for a in cuts]   # facing -Y: local +Y = world +X
		row = Node(f"Row{name}{t}", pos, quat(yaw=yaw), parent=seat_root)
		row.comp("Survival.ArenaStandRow", LengthMeters=round(a1 - a0, 3), DepthMeters=TD, SeatSpacingMeters=1.5,
				 SeatOffsetMeters=round(TD / 2 - bench_front, 3), AislesAlongMeters=[round(v, 3) for v in local_aisles],
				 AisleWidthMeters=aisle_w + 0.4, StandingRoomMeters=4.0)

	# Invisible barrier along the stands' front (podium top up), and over the podium's north run.
	barrier = Node("Barrier", parent=stands)
	blocker(barrier, "West", -X - 1.05, -X - 0.95, fy0, fy1 + 1, PH, 32)
	blocker(barrier, "East", X + 0.95, X + 1.05, fy0, fy1 + 1, PH, 32)
	blocker(barrier, "North", -X - 1, X + 1, fy1 + 0.95, fy1 + 1.05, PH, 32)
	return stands_comp


# ---------------------------------------------------------------------------------------------------------------------
# The buildable ring gate (build_pieces.json 'hub_portal', Mark 2026-11-30): a standing ring on a stepped plinth, a dial
# pedestal at its right hand (+Y), a power cell at its left. E on the pedestal powers it up over 5 s (HubPortal):
# the clamp lamps light one by one, the cell charges, and the liquid surface runs in from the rim, bubbles, surges
# out and settles. Models are faceted itemgen meshes (Tools/item_models/itemgen) with a 256 px grained palette.
#
# Frame (metres): the gate faces -X (the side the pedestal leans toward), the ring stands in the YZ plane. The prefab
# origin is the centre of the PLINTH - the piece's BuildModuleDimensions.SizesMeters row - so the placer sits the
# plinth on the ground (like the bed, whose headboard rises above its row); the ring rises above the box.
# ---------------------------------------------------------------------------------------------------------------------

GATE_VERSION = "v1"
GATE_NAME = f"hub_portal_gate_{GATE_VERSION}"
GATE_LAMP = f"hub_portal_lamp_{GATE_VERSION}"
GATE_SURFACE = f"hub_portal_surface_{GATE_VERSION}"
GATE_DIR = f"models/hub/{GATE_NAME}"
BASE_W, BASE_D, BASE_H = 5.4, 1.8, 0.3   # plinth: width along Y, depth along X, height = the SizesMeters row
RING_C = 1.58                            # ring centre above the ground (the inner lip 2 cm under the plinth top)
RING_I, RING_O, RING_T = 1.3, 1.72, 0.2  # inner (opening) radius, outer radius, half depth along X
SURFACE_R = 1.34                         # the liquid sheet runs 4 cm under the inner lip
CLAMPS = [330, 10, 50, 90, 130, 170, 210]  # clamp angles (deg from +Y toward +Z), in lamp lighting order: pad side first
PAD_XY = (-0.3, 2.3)                     # dial pedestal on the plinth
PAD_TILT = 32.0                          # its top leans toward -X by this much
CELL_XY = (0.0, -2.3)                    # power cell


def _gate_kit():
	sys.path.insert(0, os.path.join(ROOT, "Tools", "item_models"))
	from itemgen import export, preview
	from itemgen.texture import Cell
	from itemgen import mesh as M
	return export, preview, Cell, M


def _to_engine(m):
	"""The OBJ round trip yaws a mesh +90 deg about Z (itemgen-obj-import-yaw; items_stations.centered does the same),
	so every gate mesh is pre-rotated -90 deg and lands in the engine as authored."""
	return m.rotate("z", -90)


def _rot_x(m, deg):
	"""Rotate about X so a part authored on top of the ring (angle 90) moves to `deg` round it (Y toward Z)."""
	a = math.radians(deg - 90.0)
	c, s = math.cos(a), math.sin(a)
	return m.transform([[1, 0, 0], [0, c, -s], [0, s, c]])


def make_portal_gate():
	"""Writes the gate (+ lamp lens + liquid sheet) models under Assets/models/hub/hub_portal_gate_v1/ and returns the
	world-space (metres, prefab frame) lamp spots for the prefab. Deletes older gate versions."""
	export, preview, Cell, M = _gate_kit()
	rng = np.random.default_rng(20261130)
	out_dir = os.path.join(ASSETS, GATE_DIR)
	for old in os.listdir(os.path.join(ASSETS, "models", "hub")):
		if old.startswith("hub_portal_gate_") and old != GATE_NAME:
			import shutil
			shutil.rmtree(os.path.join(ASSETS, "models", "hub", old))
	os.makedirs(out_dir, exist_ok=True)

	def C(rgb, d=10, **kw):
		b = np.array(rgb, float)
		return Cell(tuple(b), noise=kw.pop("noise", 0.08), tones=[tuple(np.clip(b - d, 0, 255)), tuple(b),
				  tuple(np.clip(b + d, 0, 255))], **kw)

	cells = [
		C((78, 80, 92), 9, blotch=(66, 66, 78), blotch_amt=0.4),          # 0 ring body: weathered slate
		C((52, 52, 62), 6),                                               # 1 the ring's track channel
		C((126, 104, 70), 10, streak="x", streak_amt=0.12),               # 2 clamps / feet: dull brass
		C((118, 114, 106), 10, speckle=(98, 96, 90), speckle_density=0.02),  # 3 plinth sides: pale stone
		C((102, 99, 94), 8, blotch=(90, 88, 84), blotch_amt=0.35),        # 4 plinth top: worn flags
		C((48, 50, 56), 6),                                               # 5 dial keys / cell body: dark iron
		C((70, 72, 80), 8, streak="y", streak_amt=0.1),                   # 6 pedestal / cell fins
		C((60, 46, 78), 8),                                               # 7 conduits: violet-dark sheath
	]
	gz = -BASE_H / 2  # ground, prefab frame (origin = plinth centre)
	m = M.Mesh()

	# Plinth: a lower slab with cut corners and a narrower upper step, so the edge reads as two courses.
	def slab(w, d, z0, h, cut, mat_side, mat_top):
		pts = [(-d / 2 + cut, -w / 2), (d / 2 - cut, -w / 2), (d / 2, -w / 2 + cut), (d / 2, w / 2 - cut),
			   (d / 2 - cut, w / 2), (-d / 2 + cut, w / 2), (-d / 2, w / 2 - cut), (-d / 2, -w / 2 + cut)]
		p = M.prism(pts, h, z0=z0, mat=mat_top, side_mat=mat_side, rng=rng, jitter=0.02)
		return p
	m.add(slab(BASE_W, BASE_D, gz, 0.18, 0.28, 3, 4))
	m.add(slab(BASE_W - 0.4, BASE_D - 0.36, gz + 0.18, BASE_H - 0.18, 0.2, 3, 4))

	# Ring: an 8-point section (chamfered inner lip, a recessed track on both faces) swept round 26 uneven steps.
	sec = [(RING_I, -0.13), (RING_I, 0.13), (1.36, RING_T), (1.42, RING_T), (1.45, 0.16), (1.57, 0.16),
		   (1.6, RING_T), (1.66, RING_T), (RING_O, 0.14), (RING_O, -0.14), (1.66, -RING_T), (1.6, -RING_T),
		   (1.57, -0.16), (1.45, -0.16), (1.42, -RING_T), (1.36, -RING_T)]
	steps = 26
	angs = (np.arange(steps) + (rng.random(steps) - 0.5) * 0.45) * (2 * math.pi / steps)
	grid = np.zeros((steps, len(sec), 3))
	for i, a in enumerate(angs):
		for j, (r, x) in enumerate(sec):
			rr = r * (1 + (rng.random() - 0.5) * 0.012)
			grid[i, j] = (x, rr * math.cos(a), gz + RING_C + rr * math.sin(a))
	ring_mesh = M.from_quads_grid(grid, closed_u=True, closed_v=True, mat=0)
	ring_c = np.array([0.0, 0.0, gz + RING_C])
	# One sweep, one winding: if the outer band faces in, every face does.
	cen = ring_mesh.centroids()
	rad = np.hypot(cen[:, 1], cen[:, 2] - ring_c[2])
	outer = rad > RING_O - 0.02
	radial = np.column_stack([np.zeros(len(cen)), cen[:, 1], cen[:, 2] - ring_c[2]]) / rad[:, None]
	if np.einsum("ij,ij->i", ring_mesh.normals()[outer], radial[outer]).mean() < 0:
		ring_mesh.flip()
	ring_mesh.mat[(rad > 1.44) & (rad < 1.58) & (np.abs(cen[:, 0]) < 0.185)] = 1
	m.add(ring_mesh)

	# Clamps: brass blocks gripping the ring, wider outside than in, each with a lamp lens on both faces.
	lamps = []
	for k, deg in enumerate(CLAMPS):
		wide, narrow, depth = 0.4, 0.28, 0.27
		pts = [(-narrow / 2, 1.56), (narrow / 2, 1.56), (wide / 2, 1.86), (-wide / 2, 1.86)]  # (tangent, radius)
		cl = M.prism([(p[1] - 1.71, p[0]) for p in pts], 2 * depth, z0=-depth, mat=2, rng=rng, jitter=0.015)
		# prism extrudes along Z: lay it so Z -> X (depth), its 2D x -> radius (Z), 2D y -> tangent (Y)
		cl.transform([[0, 0, 1], [0, 1, 0], [1, 0, 0]]).flip()  # the swap is a mirror: flip the winding back
		cl.translate(0, 0, 1.71)
		_rot_x(cl, deg)
		cl.translate(0, 0, gz + RING_C)
		m.add(cl)
		a = math.radians(deg)
		lamps.append((k, (-depth - 0.01, 1.74 * math.cos(a), gz + RING_C + 1.74 * math.sin(a))))
		lamps.append((k, (depth + 0.01, 1.74 * math.cos(a), gz + RING_C + 1.74 * math.sin(a))))

	# Feet: two brass wedges where the ring enters the plinth.
	for side in (-1, 1):
		ft = M.prism([(-0.32, 0.0), (0.32, 0.0), (0.26, 0.44), (-0.26, 0.4)], 0.62, z0=-0.31, mat=2, rng=rng, jitter=0.02)
		ft.transform([[0, 0, 1], [1, 0, 0], [0, 1, 0]])  # 2D x -> Y, 2D y -> Z, extrusion -> X
		ft.translate(0, side * 1.28, gz + BASE_H - 0.02)
		m.add(ft)

	# Dial pedestal: an octagonal column, a tilted octagonal top, eight blank keys round a centre button (a lamp).
	px, py = PAD_XY
	top_z = gz + BASE_H + 0.86
	col = M.lathe([(0.27, 0.0), (0.25, 0.09), (0.17, 0.12), (0.15, 0.7), (0.2, 0.8)], segs=8, mat=6, rng=rng, jitter=0.05)
	col.translate(px, py, gz + BASE_H)
	m.add(col)
	tilt = math.radians(PAD_TILT)
	R = np.array([[math.cos(tilt), 0, -math.sin(tilt)], [0, 1, 0], [math.sin(tilt), 0, math.cos(tilt)]])  # +Z leans to -X

	def on_top(part):
		part.transform(R)
		part.translate(px, py, top_z)
		return part
	oct8 = [(0.33 * math.cos(math.pi / 8 + i * math.pi / 4), 0.33 * math.sin(math.pi / 8 + i * math.pi / 4)) for i in range(8)]
	m.add(on_top(M.prism(oct8, 0.09, z0=-0.09, mat=6, side_mat=5, rng=rng, jitter=0.02)))
	for i in range(8):
		a = i * math.pi / 4 + rng.random() * 0.05
		m.add(on_top(M.box((0.085, 0.085, 0.04), (0.215 * math.cos(a), 0.215 * math.sin(a), 0.02), mat=5, jitter=0.15, rng=rng)))
	pad_lamp = tuple(R @ np.array([0.0, 0.0, 0.012]) + np.array([px, py, top_z]))

	# Power cell: a dark iron cabinet with fins, a lamp window on its front face.
	cx, cy = CELL_XY
	m.add(M.box((0.5, 0.5, 0.62), (cx, cy, gz + BASE_H + 0.31), mat=5, jitter=0.03, rng=rng))
	m.add(M.prism([(-0.3, -0.3), (0.3, -0.3), (0.3, 0.3), (-0.3, 0.3)], 0.08, z0=gz + BASE_H + 0.62, mat=6, taper=0.75, rng=rng,
				  jitter=0.02).translate(cx, cy, 0))
	for k in range(3):
		for side in (-1, 1):
			m.add(M.box((0.34, 0.03, 0.46), (cx, cy + side * (0.27 + 0.02 * k), gz + BASE_H + 0.3 - 0.04 * k), mat=6, jitter=0.05, rng=rng))
	cell_lamp = (cx - 0.26, cy, gz + BASE_H + 0.36)

	# Conduits: pedestal and cell to the ring feet along the plinth top.
	m.add(M.box((0.12, 1.85 - 1.0, 0.07), (px, (py + 1.45) / 2 + 0.2, gz + BASE_H + 0.035), mat=7, jitter=0.1, rng=rng))
	m.add(M.box((0.12, 0.8, 0.07), (cx, (cy - 1.5) / 2 + 0.05, gz + BASE_H + 0.035), mat=7, jitter=0.1, rng=rng))

	m.drop_degenerate()
	lo, hi = m.bounds()
	preview_mesh = m.copy()
	_to_engine(m)
	out, img = export.export_item(ROOT, "hub", GATE_NAME, m, cells, rng, surface="metal", roughness=0.8, specular=0.4,
								  import_scale=U)
	# Exact collision from the render mesh (a hull would fill the opening).
	vmdl_path = os.path.join(out, f"{GATE_NAME}.vmdl")
	vmdl = open(vmdl_path, encoding="utf-8").read()
	start = vmdl.index('_class = "PhysicsHullFromRender"')
	end = vmdl.index("}", start)
	vmdl = vmdl[:start] + '_class = "PhysicsMeshFromRender"\n\t\t\t\t\t\tparent_bone = ""\n\t\t\t\t\t\tsurface_prop = "metal"\n' \
		   '\t\t\t\t\t\tcollision_tags = "solid"\n\t\t\t\t\t' + vmdl[end:]
	with open(vmdl_path, "w", newline="\n") as f:
		f.write(vmdl)
	preview_mesh.uv = m.uv
	prev_dir = os.path.join(ROOT, "Tools", "hub", "preview")
	os.makedirs(prev_dir, exist_ok=True)
	preview.render(preview_mesh, img, size=512, azimuth=-35).save(os.path.join(prev_dir, f"{GATE_NAME}.png"))
	print(f"gate {len(m.tris)} tris, {hi[0] - lo[0]:.2f} x {hi[1] - lo[1]:.2f} x {hi[2] - lo[2]:.2f} m (z {lo[2]:.2f}..{hi[2]:.2f})")

	# Lamp lens: an octagonal puck facing +-X (symmetric, so no roll needed on the ring), unlit glow (hub_portal_lamp.shader).
	lens = M.prism([(0.075 * math.cos(i * math.pi / 4 + math.pi / 8), 0.075 * math.sin(i * math.pi / 4 + math.pi / 8))
					for i in range(8)], 0.04, z0=-0.02, mat=0)
	lens.transform([[0, 0, 1], [0, 1, 0], [1, 0, 0]]).flip()
	_to_engine(lens)
	lens.uv = np.zeros((len(lens.tris), 3, 2))
	export.write_obj(os.path.join(out, f"{GATE_LAMP}.obj"), lens, GATE_LAMP)
	_write_model(out, GATE_LAMP, f"{GATE_DIR}/{GATE_LAMP}.vmat", physics=False)
	with open(os.path.join(out, f"{GATE_LAMP}.vmat"), "w", newline="\n") as f:
		f.write("// Hub portal lamp lens (Tools/hub/generate_hub.py): unlit, HubPortal sets its PortalLampGlow attribute\n"
				"Layer0\n{\n\tshader \"shaders/hub_portal_lamp.shader\"\n}\n")

	# Liquid sheet: a polar grid (fine enough for the surge to bulge), UV = disc coords, radius 1 at the inner lip.
	rings_r = [0.0, 0.05, 0.12, 0.2, 0.29, 0.38, 0.47, 0.56, 0.65, 0.73, 0.8, 0.86, 0.91, 0.95, 0.98, 1.0, SURFACE_R / RING_I]
	segs = 40
	sheet = []
	uvs = []
	for i in range(len(rings_r) - 1):
		for j in range(segs):
			a0, a1 = 2 * math.pi * j / segs, 2 * math.pi * (j + 1) / segs
			r0, r1 = rings_r[i], rings_r[i + 1]
			quad = [(r0, a0), (r1, a0), (r1, a1), (r0, a1)]
			pts = [(r * math.cos(a), r * math.sin(a)) for r, a in quad]
			for tri in ((0, 1, 2), (0, 2, 3)) if i > 0 else ((1, 2, 0),):
				sheet.append([(0.0, pts[t][0] * RING_I, pts[t][1] * RING_I) for t in tri])
				uvs.append([(pts[t][0], 1.0 - pts[t][1]) for t in tri])  # the OBJ import flips V: lands as (x, y)
	sh = M.Mesh(np.array(sheet, float), np.zeros(len(sheet), int))
	if sh.normals()[0][0] > 0:  # face the front (-X); the shader draws both sides
		sh.tris = sh.tris[:, ::-1, :]
		uvs = [u[::-1] for u in uvs]
	_to_engine(sh)
	sh.uv = np.array(uvs, float)
	export.write_obj(os.path.join(out, f"{GATE_SURFACE}.obj"), sh, GATE_SURFACE)
	_write_model(out, GATE_SURFACE, f"{GATE_DIR}/{GATE_SURFACE}.vmat", physics=False)
	with open(os.path.join(out, f"{GATE_SURFACE}.vmat"), "w", newline="\n") as f:
		f.write("// Hub portal liquid sheet (Tools/hub/generate_hub.py): Code/Hub/HubPortal.cs sets PortalForm / PortalClose\n"
				"Layer0\n{\n\tshader \"shaders/hub_portal_surface.shader\"\n}\n")
	return {"lamps": lamps, "pad": pad_lamp, "cell": cell_lamp, "objs": [
		f"Assets/{GATE_DIR}/{n}.obj" for n in (GATE_NAME, GATE_LAMP, GATE_SURFACE)]}


def _write_model(out, name, vmat, physics):
	export, _, _, _ = _gate_kit()
	text = export.VMDL.format(name=name, vmat=vmat, obj=f"{GATE_DIR}/{name}.obj", scale=U, surface="default")
	if not physics:
		start = text.index("\t\t\t{\n\t\t\t\t_class = \"PhysicsShapeList\"")
		end = text.index("\t\t\t{\n\t\t\t\t_class = \"RenderMeshList\"")
		text = text[:start] + text[end:]
	with open(os.path.join(out, f"{name}.vmdl"), "w", newline="\n") as f:
		f.write(text)


def build_portal_piece(gate):
	"""The buildable ring gate (build_pieces.json 'hub_portal'): the gate model with its exact mesh collider, the
	liquid sheet, the lamps HubPortal lights, and the build-piece components every piece carries. The root's box is
	the plinth (BuildPiece re-sizes it to the SizesMeters row, 5.4 x 1.8 x 0.3 m) and the origin is its centre."""
	gz = -BASE_H / 2
	root = Node("hub_portal", tags="buildpiece")
	root.comp("Sandbox.BoxCollider", Center="0,0,0", IsTrigger=False,
			  Scale=f"{BASE_D * U:.4g},{BASE_W * U:.4g},{BASE_H * U:.4g}", Static=True, Surface=None)
	root.comp("Survival.DamageReceiver", DamageMultiplier=1)
	root.comp("Survival.BuildPiece", IsBlueprint=False, PieceId="hub_portal")
	portal = root.comp("Survival.HubPortal", Kind="ToHub", RadiusMeters=1.25, CentreHeightMeters=gz + RING_C,
					   SlabDepthMeters=0.35, NeedsPower=True, PowerUpSeconds=5.0, StayOpenSeconds=60.0,
					   HubPrefab={"_type": "gameobject", "prefab": "prefabs/hub/hub.prefab"}, HubPositionMeters="0,0,-3000")

	body = Node("Gate", parent=root)
	renderer(body, f"{GATE_DIR}/{GATE_NAME}.vmdl")
	body.comp("Sandbox.ModelCollider", IsTrigger=False, Model=f"{GATE_DIR}/{GATE_NAME}.vmdl", Static=True, Surface=None)

	sheet = Node("Surface", (0, 0, gz + RING_C), parent=root)
	sheet_r = renderer(sheet, f"{GATE_DIR}/{GATE_SURFACE}.vmdl")
	sheet_r["RenderType"] = "Off"  # no shadow from a glowing liquid
	sheet_r["__enabled"] = False   # HubPortal shows it while charging / open

	lamp_root = Node("Lamps", parent=root)
	ring_lamps = []
	for i, (k, pos) in enumerate(gate["lamps"]):
		n = Node(f"Lamp{k}{'F' if pos[0] < 0 else 'B'}", pos, parent=lamp_root)
		r = renderer(n, f"{GATE_DIR}/{GATE_LAMP}.vmdl")
		r["RenderType"] = "Off"
		ring_lamps.append(comp_ref(n, r))
	pad = Node("PadButton", gate["pad"], quat(pitch=-(90.0 - PAD_TILT), yaw=180.0), (1.3, 1.3, 1.3), parent=lamp_root)
	pad_r = renderer(pad, f"{GATE_DIR}/{GATE_LAMP}.vmdl")
	pad_r["RenderType"] = "Off"
	pad.comp("Survival.HubKiosk", Kind="PortalDial", Prompt="Power Portal", ReachMeters=2.5, LookConeDegrees=35.0,
			 TargetHeightMeters=0.0)
	cell = Node("CellWindow", gate["cell"], None, (1.0, 1.7, 2.6), parent=lamp_root)
	cell_r = renderer(cell, f"{GATE_DIR}/{GATE_LAMP}.vmdl")
	cell_r["RenderType"] = "Off"

	glow = Node("Glow", (-0.3, 0, gz + RING_C), parent=root)
	light = glow.comp("Sandbox.PointLight", LightColor="0,0,0,1", Radius=7 * U, Attenuation=1.0, Shadows=False,
					  FogMode="Disabled", FogStrength=0.0)

	portal["Surface"] = comp_ref(sheet, sheet_r)
	portal["RingLamps"] = ring_lamps
	portal["PadLamp"] = comp_ref(pad, pad_r)
	portal["CellLamp"] = comp_ref(cell, cell_r)
	portal["Glow"] = comp_ref(glow, light)
	return root


def write_prefab(node, rel):
	doc = {
		"RootObject": node.json(),
		"ResourceVersion": 2, "ShowInMenu": False, "MenuPath": None, "MenuIcon": None, "DontBreakAsTemplate": False,
		"__references": [], "__version": 2,
	}
	doc["RootObject"]["__variables"] = []
	path = os.path.join(ASSETS, rel)
	os.makedirs(os.path.dirname(path), exist_ok=True)
	with open(path, "w", encoding="utf-8", newline="\n") as f:
		json.dump(doc, f, indent=2)
	return path


def count(node):
	return 1 + sum(count(c) for c in node.children)


if __name__ == "__main__":
	make_textures()
	mats = make_materials()
	barrel_model = make_barrel()
	hub = build_hub(mats, barrel_model)
	print("hub objects:", count(hub), "->", write_prefab(hub, "prefabs/hub/hub.prefab"))
	gate = make_portal_gate()
	piece = build_portal_piece(gate)
	print("portal objects:", count(piece), "->", write_prefab(piece, "prefabs/build/hub_portal.prefab"))
	sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
	from write_blends import write_blends
	# The editable .blend beside every model: the barrel and the three gate parts.
	write_blends(["Assets/models/hub/barrel/barrel.obj"] + gate["objs"], "Tools/hub/generate_hub.py")
