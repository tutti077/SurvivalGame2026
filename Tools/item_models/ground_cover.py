"""Clover Hills ground cover: tiny decorative meadow plants, built from four-sided panels in plain Python (no Blender).

Mark 2026-12-16: "Can we add some more types of ground covering fauna? ITs very basic and all the same at the moment, i
think we need more variations of tiny plants that arent actually harvestable. Some can spawn in patches, others just alone
and does nothing etc." - and, asked which: "add some tiny tiny clover flowers, buttercups, etc."

| model           | what it is                                                        | top     | scattered as (TerrainWorldManager.GroundCover.cs) |
|-----------------|-------------------------------------------------------------------|---------|----------------------------------------------------|
| clover_white1-3 | white clover: trefoil leaves (pale chevron), 0-2 white pom-pom heads | 5-7 cm | patches                                            |
| buttercup1-2    | meadow buttercup: basal three-lobed leaves, yellow cups on stems  | 9-11 cm | alone or in twos / threes                          |
| speedwell1-2    | germander speedwell: low sprigs, paired leaves, tiny blue flowers | 3-4 cm  | small patches                                      |
| selfheal1-2     | self-heal: square stem, leaf pairs, a violet flower spike         | 6-8 cm  | alone                                              |

Decoration only: no collision (the vmdl has no physics), no prefab, no harvest, nothing to interact with - they are drawn
by the engine's Clutter system (GPU instanced) in TerrainWorldManager.GroundCover.cs, like the grass.

Model rules (Tools/item_models/MODEL_RULES.md): every face a four-sided panel on whole pixels at 128 px/m (environment);
leaves and flowers are flat sheets of panels (one plane each, so no panel twists), stems are four-sided prisms whose ends
are one panel, round heads are ring sweeps closed with `quadkit.grid_cap`, never fans or cone tips. Rule 5 (no corner
sticking out) is checked by `check()`; the only corners it lets through are a stem's ends where they are buried (under
z = 0) or hidden inside / under the head or leaf they carry (`hidden` points, 2.5 mm).
Thin parts are single-sided: the vmat renders backfaces (F_RENDER_BACKFACES 1), lit per panel (PixelFlatShading 0).

Written (metres, Y-up OBJ like field_mushrooms.py):
  Assets/models/environment/cloverHills/groundFoliage/groundCover/<name>.{obj,png,vmat,vmdl}
and a render of each to Tools/item_models/preview/groundcover_<name>.png + sheet_ground_cover.png.

Run from the repo root:  python Tools/item_models/ground_cover.py          (all)
                         python Tools/item_models/ground_cover.py buttercup1 selfheal2   (only those)
"""
import math
import os
import sys

import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, HERE)

import quadkit  # noqa: E402
from itemgen import export, preview  # noqa: E402
from itemgen import quad_mushroom as Q  # noqa: E402
from itemgen.mesh import basis_from_dir, rot_matrix  # noqa: E402

REL_DIR = "models/environment/cloverHills/groundFoliage/groundCover"
PPM = 128.0                                     # environment texel density (MODEL_RULES.md)
SINK = 0.004                                    # stems start this far under z = 0, so uneven ground never shows a gap

vn = quadkit.vnoise

# colours (sRGB). Greens sit with the Clover grass (grass_blade Base 36,60,25 -> Tip 63,89,39) and the moss ramp.
LEAF_CLOVER = (58, 92, 38)
CHEVRON = (118, 146, 92)                        # the pale V on a white clover leaflet
LEAF_BUTTER = (52, 86, 34)
LEAF_SPEED = (66, 98, 42)
LEAF_HEAL = (48, 78, 33)
STEM = (74, 104, 46)
CLOVER_HEAD = [(238, 236, 226), (230, 226, 214), (242, 240, 232)]
CLOVER_HEAD_OLD = (196, 170, 150)               # the drooping, browned florets at the bottom of the head
BUTTER = [(246, 204, 34), (240, 192, 26), (250, 214, 52)]
BUTTER_UNDER = (214, 178, 48)
BUTTER_EYE = (156, 162, 44)
BUD = (150, 160, 52)
SPEED_BLUE = [(86, 118, 222), (74, 104, 208), (98, 130, 230)]
SPEED_EYE = (232, 236, 246)
HEAL_VIOLET = [(126, 76, 168), (112, 64, 156), (138, 90, 178)]
HEAL_BRACT = (70, 52, 78)

VMDL = export.VMDL[:export.VMDL.index("\t\t\t{{\n\t\t\t\t_class = \"PhysicsShapeList\"")] + \
	export.VMDL[export.VMDL.index("\t\t\t{{\n\t\t\t\t_class = \"RenderMeshList\""):]

VMAT = """// Clover Hills ground cover - Tools/item_models/ground_cover.py (single-sided leaves and petals: backfaces drawn;
// lit by the model's one normal per four-sided panel, PixelFlatShading 0)
Layer0
{{
	shader "shaders/pixel_lit.shader"
	F_RENDER_BACKFACES 1

	PixelRoughness "0.950"
	PixelSpecular "0.300"
	PixelFlatShading "0.000"
	TextureColor "{png}"
}}
"""


# ---------------------------------------------------------------- paints (local part coordinates in, colours out)
def solid(cols, seed, scale=300.0, amt=0.06):
	cols = [cols] if isinstance(cols[0], (int, float)) else cols
	def field(P):
		c = Q.tones(P, cols, scale, seed) if len(cols) > 1 else np.tile(np.asarray(cols[0], float), (len(P), 1))
		return c * Q.grain(P, scale * 2.3, seed + 1, amt)[:, None]
	return field


def leaf_paint(base, seed, length, chevron=None):
	"""A leaf sheet in its own frame (x from the base out to the tip, y across): darker toward the base, lighter to the
	edge, optionally a pale V across the middle (white clover)."""
	base = np.asarray(base, float)
	def field(P):
		t = np.clip(P[:, 0] / max(length, 1e-6), 0, 1)
		col = base * (0.86 + 0.2 * t)[:, None]
		if chevron is not None:
			v = np.abs(t - (0.42 + 1.4 * np.abs(P[:, 1]) / max(length, 1e-6)))
			w = (v < 0.12).astype(float)[:, None] * 0.75
			col = col * (1 - w) + np.asarray(chevron, float) * w
		return col * Q.grain(P, 400.0, seed, 0.05)[:, None]
	return field


def head_paint(cols, under, seed, r):
	"""A round head about +z: its own tones, `under` toward the bottom (browned clover florets, a buttercup's back)."""
	def field(P):
		col = Q.tones(P, cols, 0.35 / max(r, 1e-4), seed)
		w = Q.smoothstep(-0.1 * r, -0.75 * r, P[:, 2])[:, None]
		return (col * (1 - w) + np.asarray(under, float) * w) * Q.grain(P, 1.0 / max(r, 1e-4), seed + 3, 0.04)[:, None]
	return field


def spike_paint(seed, h):
	"""Self-heal: violet flowers with dark purple-brown bracts in rings up the spike."""
	def field(P):
		band = (np.floor(P[:, 2] / max(h, 1e-4) * 5.0) % 2 == 1)
		col = Q.tones(P, HEAL_VIOLET, 120.0, seed)
		col[band] = col[band] * 0.35 + np.asarray(HEAL_BRACT, float) * 0.65
		return col
	return field


def flower_paint(cols, eye, seed, r):
	"""A flat open flower in its own plane (z up): its colour with a pale (or green) eye in the middle."""
	def field(P):
		col = Q.tones(P, cols, 0.3 / max(r, 1e-4), seed)
		w = (np.hypot(P[:, 0], P[:, 1]) < 0.3 * r).astype(float)[:, None]
		return col * (1 - w) + np.asarray(eye, float) * w
	return field


# ---------------------------------------------------------------- parts
class Plant:
	"""A PanelModel plus the points where a stem's end is hidden (buried, or inside / under what it carries)."""

	def __init__(self, tex=(128, 128)):
		self.pm = Q.PanelModel(PPM, tex)
		self.hidden = []


def stem(pl, pts, r, field=None, hide_top=True):
	"""A four-sided prism through `pts` (level square rings, so every side panel is flat), each end one panel."""
	pts = [np.asarray(p, float) for p in pts]
	field = field or solid(STEM, 5, amt=0.04)
	ang = np.array([math.pi / 4 + k * math.pi / 2 for k in range(4)])
	g = Q.revolve([(r, p[2]) for p in pts], ang, np.ones(4), [(p[0], p[1]) for p in pts])
	pm = pl.pm
	pm.skin(g, field)
	pm.cap(g[0, :-1][::-1], (0, 0, -1), field)
	pm.cap(g[-1, :-1], (0, 0, 1), field)
	if pts[0][2] > 0:
		pl.hidden.append(pts[0])
	if hide_top:
		pl.hidden.append(pts[-1])
	return pts[-1]


def sheet(pl, rows_t, half_w, length, field, M):
	"""A flat leaf / petal: rows at t (0 base .. 1 tip) along +x, three corners across (edge, midrib, edge), placed by M.
	One plane, so no panel twists; the tip is a short flat edge, never a point."""
	g = []
	for t, w in zip(rows_t, half_w):
		x = t * length
		g.append([(x, -w * length, 0.0), (x, 0.0, 0.0), (x, w * length, 0.0)])
	p = pl.pm.skin(np.array(g), field)
	Q.PanelModel.move([p], M)
	return p


def leaf_M(at, yaw_deg, rise_deg, roll_deg=0.0):
	"""Frame for a leaf sheet: base at `at`, pointing out at yaw, its tip raised by rise (negative droops), rolled."""
	R = rot_matrix("z", yaw_deg) @ rot_matrix("y", -rise_deg) @ rot_matrix("x", roll_deg)
	return Q.M4(R, at)


def trefoil(pl, rng, at, leaflet, rise, lobe=None, paint=None, seed=0):
	"""Three leaflets round a point (clover; with lobe widths, the buttercup's three-lobed leaf)."""
	yaw0 = rng.uniform(0, 360)
	shape = lobe or ([0.0, 0.5, 1.0], [0.12, 0.46, 0.36])
	for k in range(3):
		ln = leaflet * rng.uniform(0.9, 1.08)
		f = paint(ln, seed + k) if paint else leaf_paint(LEAF_CLOVER, seed + k, ln, CHEVRON)
		sheet(pl, shape[0], shape[1], ln, f, leaf_M(at, yaw0 + 120 * k + rng.uniform(-12, 12), rise + rng.uniform(-8, 8), rng.uniform(-10, 10)))


def ball(pl, rng, centre, r, field, squash=(1.0, 1.0, 1.0), axis=(0, 0, 1), cols=8):
	"""A small round head: five rings round `axis`, the ends closed by 2 x 2 grids."""
	prof = [(0.5, -0.86), (0.9, -0.42), (1.0, 0.05), (0.86, 0.52), (0.48, 0.88)]
	ang, f = Q.columns(rng, cols, 0.15, 0.05)
	g = Q.revolve([(a * r, b * r) for a, b in prof], ang, f) * np.asarray(squash, float)
	pm = pl.pm
	parts = [pm.skin(g, field), pm.cap(g[0, :-1][::-1], (0, 0, -1), field, dome=0.1 * r * squash[2], up=(0, 0, -1)),
			 pm.cap(g[-1, :-1], (0, 0, 1), field, dome=0.12 * r * squash[2])]
	Q.PanelModel.move(parts, Q.M4(basis_from_dir(axis), centre))
	return parts


def cup(pl, rng, base, axis, R, H, seed):
	"""A buttercup: a shallow round cup of eight panels round, its lip rounded over three rings (a thin open rim is a ring
	of corners standing out - rule 5), the top dished in: glossy yellow, a paler back, a green-yellow boss in the middle.
	Base at the bottom of the cup, height H along axis."""
	prof = [(0.35, -0.6), (0.8, -0.4), (1.0, 0.0), (0.98, 0.35), (0.82, 0.55)]
	sz = H / (1.15 * R)
	ang, f = Q.columns(rng, 8, 0.1, 0.0)
	g = Q.revolve([(a * R, (b + 0.6) * R * sz) for a, b in prof], ang, f)
	top_z = 1.15 * R * sz

	def back(P):
		col = Q.tones(P, BUTTER, 0.3 / R, seed)
		w = Q.smoothstep(0.75 * top_z, 0.2 * top_z, P[:, 2])[:, None]
		return col * (1 - w) + np.asarray(BUTTER_UNDER, float) * w

	def face(P):
		col = Q.tones(P, BUTTER, 0.3 / R, seed + 1)
		w = (np.hypot(P[:, 0], P[:, 1]) < 0.3 * R).astype(float)[:, None]
		return col * (1 - w) + np.asarray(BUTTER_EYE, float) * w

	pm = pl.pm
	parts = [pm.skin(g, back), pm.cap(g[0, :-1][::-1], (0, 0, -1), back, dome=0.1 * R * sz, up=(0, 0, -1)),
			 pm.cap(g[-1, :-1], (0, 0, 1), face, dome=-0.1 * R * sz)]
	Q.PanelModel.move(parts, Q.M4(basis_from_dir(axis), base))
	return parts


def flat_flower(pl, at, normal, r, cols, eye, seed):
	"""A tiny open flower (speedwell): a 3 x 3 grid of corners in one plane, its corner points pulled in (rounded)."""
	g = []
	for y in (-1, 0, 1):
		row = []
		for x in (-1, 0, 1):
			k = 0.72 if (x and y) else 1.0
			row.append((x * r * k, y * r * k, 0.0))
		g.append(row)
	p = pl.pm.skin(np.array(g), flower_paint(cols, eye, seed, r))
	Q.PanelModel.move([p], Q.M4(basis_from_dir(normal) @ rot_matrix("z", seed * 37 % 90), at))
	return p


# ---------------------------------------------------------------- whole plants
def lean_pts(base, top_h, lean, yaw, n=3):
	"""Points of a stem from under the ground at `base` up to top_h, leaning `lean` (m) toward yaw, bowing a little."""
	d = np.array([math.cos(math.radians(yaw)), math.sin(math.radians(yaw)), 0.0])
	pts = []
	for i in range(n):
		t = i / (n - 1)
		z = -SINK + (top_h + SINK) * t
		pts.append(np.array([base[0], base[1], 0.0]) + d * lean * t * t + np.array([0, 0, z]))
	return pts


def white_clover(pl, rng, leaves, flowers, spread, seed):
	"""White clover: `leaves` trefoils on petioles 2.2-4.5 cm, `flowers` round white heads on 5-7 cm stalks."""
	for i in range(leaves):
		a, d = rng.uniform(0, 2 * math.pi), spread * math.sqrt(rng.uniform(0.05, 1.0))
		base = (math.cos(a) * d, math.sin(a) * d)
		top = stem(pl, lean_pts(base, rng.uniform(0.022, 0.045), rng.uniform(0.0, 0.008), math.degrees(a)), 0.0009)
		trefoil(pl, rng, top, rng.uniform(0.010, 0.013), rng.uniform(5, 20), seed=seed + 10 * i)
	for i, h in enumerate(flowers):
		a, d = rng.uniform(0, 2 * math.pi), spread * math.sqrt(rng.uniform(0.0, 0.6))
		base = (math.cos(a) * d, math.sin(a) * d)
		r = rng.uniform(0.0095, 0.0115)
		top = stem(pl, lean_pts(base, h - r * 0.7, rng.uniform(0.002, 0.01), math.degrees(a)), 0.001)
		ball(pl, rng, top + np.array([0, 0, r * 0.55]), r, head_paint(CLOVER_HEAD, CLOVER_HEAD_OLD, seed + 50 + i, r), squash=(1, 1, 0.92))


BUTTER_LOBE = ([0.0, 0.45, 1.0], [0.1, 0.5, 0.3])


def buttercup(pl, rng, flowers, buds, seed):
	"""Meadow buttercup: three basal three-lobed leaves, `flowers` [(height)] glossy cups, `buds` [(height)]."""
	for i in range(3):
		a = rng.uniform(0, 2 * math.pi)
		base = (math.cos(a) * 0.006, math.sin(a) * 0.006)
		top = stem(pl, lean_pts(base, rng.uniform(0.016, 0.03), rng.uniform(0.008, 0.016), math.degrees(a)), 0.0009)
		trefoil(pl, rng, top, rng.uniform(0.013, 0.017), rng.uniform(0, 14), lobe=BUTTER_LOBE,
				paint=lambda ln, s: leaf_paint(LEAF_BUTTER, s, ln), seed=seed + 10 * i)
	for i, h in enumerate(flowers):
		a = rng.uniform(0, 2 * math.pi)
		pts = lean_pts((math.cos(a) * 0.003, math.sin(a) * 0.003), h, rng.uniform(0.008, 0.02), math.degrees(a))
		top = stem(pl, pts, 0.0011)
		tip = pts[-1] - pts[-2]
		axis = tip / np.linalg.norm(tip) + np.array([0, 0, 1.2])
		cup(pl, rng, top - axis / np.linalg.norm(axis) * 0.0015, axis, rng.uniform(0.012, 0.014), rng.uniform(0.008, 0.01), seed + 70 + i)
	for i, h in enumerate(buds):
		a = rng.uniform(0, 2 * math.pi)
		top = stem(pl, lean_pts((math.cos(a) * 0.004, math.sin(a) * 0.004), h, rng.uniform(0.01, 0.02), math.degrees(a)), 0.001)
		ball(pl, rng, top + np.array([0, 0, 0.003]), 0.0045, solid(BUD, seed + 90 + i), squash=(1, 1, 1.15))


def speedwell(pl, rng, sprigs, flowers, seed):
	"""Germander speedwell: sprigs rising low from the ground, two pairs of small leaves each, tiny blue flowers."""
	for i in range(sprigs):
		a = rng.uniform(0, 2 * math.pi)
		h = rng.uniform(0.022, 0.034)
		pts = lean_pts((math.cos(a) * 0.004, math.sin(a) * 0.004), h, rng.uniform(0.012, 0.022), math.degrees(a))
		top = stem(pl, pts, 0.0008)
		for k, t in enumerate((0.45, 0.8) if i < flowers else (0.45, 0.8, 1.0)):   # a sprig with no flower ends in a leaf pair
			node = pts[0] + (pts[-1] - pts[0]) * t
			yaw = math.degrees(a) + 90 + k * 90 + rng.uniform(-10, 10)
			for side in (0, 180):
				ln = rng.uniform(0.007, 0.009) * (0.6 if t >= 1.0 else 1.0)
				sheet(pl, [0.0, 0.5, 1.0], [0.12, 0.38, 0.2], ln, leaf_paint(LEAF_SPEED, seed + 7 * i + k, ln),
					  leaf_M(node, yaw + side, rng.uniform(10, 30)))
		if i < flowers:
			lean = pts[-1] - pts[-2]
			normal = lean / np.linalg.norm(lean) + np.array([0, 0, 1.5])
			flat_flower(pl, top + normal / np.linalg.norm(normal) * 0.0006, normal, rng.uniform(0.0045, 0.0055), SPEED_BLUE, SPEED_EYE, seed + 30 + i)


def selfheal(pl, rng, h, spike_h, pairs, seed):
	"""Self-heal: a square stem, opposite leaf pairs crossing at each node, a squarish violet spike on top."""
	pts = lean_pts((0.0, 0.0), h, rng.uniform(0.002, 0.01), rng.uniform(0, 360), n=4)
	top = stem(pl, pts, 0.0013)
	yaw = rng.uniform(0, 180)
	for k, t in enumerate(pairs):
		node = pts[0] + (pts[-1] - pts[0]) * t
		for side in (0, 180):
			ln = rng.uniform(0.016, 0.022) * (1.0 - 0.25 * t)
			sheet(pl, [0.0, 0.3, 0.75, 1.0], [0.1, 0.3, 0.26, 0.12], ln, leaf_paint(LEAF_HEAL, seed + 3 * k, ln),
				  leaf_M(node, yaw + 90 * k + side + rng.uniform(-8, 8), rng.uniform(5, 25)))
	# the spike: eight columns round, square-ish (an even bulge on alternate columns), each end a 2 x 2 grid
	r = 0.0062
	ang, f = Q.columns(rng, 8, 0.05, 0.0)
	f = f * np.array([1.0, 0.88] * 4)
	prof = [(0.55 * r, -0.08 * spike_h), (0.95 * r, 0.12 * spike_h), (r, 0.5 * spike_h), (0.9 * r, 0.85 * spike_h), (0.55 * r, spike_h)]
	g = Q.revolve(prof, ang, f)
	fld = spike_paint(seed, spike_h)
	pm = pl.pm
	parts = [pm.skin(g, fld), pm.cap(g[0, :-1][::-1], (0, 0, -1), fld), pm.cap(g[-1, :-1], (0, 0, 1), fld, dome=0.1 * r)]
	Q.PanelModel.move(parts, Q.M4(None, top))


MODELS = {
	"clover_white1": (101, lambda pl, rng: white_clover(pl, rng, 4, [0.062], 0.026, 101)),
	"clover_white2": (102, lambda pl, rng: white_clover(pl, rng, 6, [0.056, 0.07], 0.032, 102)),
	"clover_white3": (103, lambda pl, rng: white_clover(pl, rng, 5, [], 0.03, 103)),
	"buttercup1": (201, lambda pl, rng: buttercup(pl, rng, [0.108], [], 201)),
	"buttercup2": (202, lambda pl, rng: buttercup(pl, rng, [0.092, 0.076], [0.06], 202)),
	"speedwell1": (301, lambda pl, rng: speedwell(pl, rng, 3, 2, 301)),
	"speedwell2": (302, lambda pl, rng: speedwell(pl, rng, 4, 3, 302)),
	"selfheal1": (401, lambda pl, rng: selfheal(pl, rng, 0.062, 0.02, [0.35, 0.72], 401)),
	"selfheal2": (402, lambda pl, rng: selfheal(pl, rng, 0.048, 0.016, [0.5], 402)),
}


# ---------------------------------------------------------------- checks
def check(name, m, img, hidden):
	"""MODEL_RULES.md: no standalone triangles, every panel on whole pixels, and no corner sticking out (rule 5) except a
	stem end that is buried or hidden in what it carries."""
	rep = quadkit.panelize(m, img.size, name=name)
	assert rep["standalone"] == 0, f"{name}: {rep['standalone']} standalone triangles"
	assert rep["whole_pixel_panels"] == rep["panels"], f"{name}: panels off whole pixels {rep}"
	sharp, pos, bad, vid, nb = quadkit.peaks(m)
	# a flat sheet's edge corners lie in its plane: peaks counts them when rounding puts them a hair outward
	T = pos[vid]
	cr = np.cross(T[:, 1] - T[:, 0], T[:, 2] - T[:, 0])
	nsum = np.zeros_like(pos)
	for i in range(len(T)):
		for k in range(3):
			nsum[vid[i, k]] += cr[i]
	real = []
	for v in bad:
		n = nsum[v] / max(np.linalg.norm(nsum[v]), 1e-20)
		if (pos[v] - pos[list(nb[v])].mean(0)) @ n < 1e-5:
			continue
		if pos[v][2] < 0.0 or any(np.linalg.norm(pos[v] - h) < 0.0025 for h in hidden):
			continue
		real.append(v)
	assert not real, f"{name}: {len(real)} corners stick out, e.g. at {pos[real[0]]} ({sharp[real[0]]:.0f} deg)"
	return rep


def build(name):
	seed, fn = MODELS[name]
	for size in (128, 256):
		rng = np.random.default_rng(seed)
		pl = Plant((size, size))
		fn(pl, rng)
		try:
			m, img = pl.pm.finish()
			break
		except AssertionError:
			continue
	rep = check(name, m, img, pl.hidden)
	return m, img, rep


def main():
	only = sys.argv[1:]
	out_dir = os.path.join(ROOT, "Assets", *REL_DIR.split("/"))
	prev_dir = os.path.join(HERE, "preview")
	os.makedirs(out_dir, exist_ok=True)
	os.makedirs(prev_dir, exist_ok=True)
	views = []
	written = []
	for name in MODELS:
		if only and name not in only:
			continue
		m, img, rep = build(name)
		written.append(f"Assets/{REL_DIR}/{name}.obj")
		export.write_obj(os.path.join(out_dir, f"{name}.obj"), m, name)
		img.save(os.path.join(out_dir, f"{name}.png"))
		with open(os.path.join(out_dir, f"{name}.vmat"), "w", newline="\n") as f:
			f.write(VMAT.format(png=f"{REL_DIR}/{name}.png"))
		with open(os.path.join(out_dir, f"{name}.vmdl"), "w", newline="\n") as f:
			f.write(VMDL.format(name=name, vmat=f"{REL_DIR}/{name}.vmat", obj=f"{REL_DIR}/{name}.obj", scale=export.IMPORT_SCALE))
		lo, hi = m.bounds()
		print(f"{name}: {len(m.tris)} tris, {(hi[0] - lo[0]) * 100:.1f} x {(hi[1] - lo[1]) * 100:.1f} cm across, top {hi[2] * 100:.1f} cm, texture {img.size}")
		im = preview.render(m, img, size=256, cull=0)
		im.save(os.path.join(prev_dir, f"groundcover_{name}.png"))
		views.append((f"{name} {hi[2] * 100:.0f} cm", im))
		views.append((f"{name} from above", preview.render(m, img, size=256, elevation=75, cull=0)))
	if written:
		# The .blend beside every model (needs Blender; otherwise it names what is still owed)
		sys.path.insert(0, os.path.join(ROOT, "Tools"))
		from write_blends import write_blends
		write_blends(written, "Tools/item_models/ground_cover.py")
	if views:
		preview.contact_sheet(views, cols=4).save(os.path.join(prev_dir, "sheet_ground_cover.png"))
		print(f"previews in {prev_dir}")


if __name__ == "__main__":
	main()
