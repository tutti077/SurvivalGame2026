"""Resource drops: centred on X/Y, standing on z = 0 (the environment frame)."""
import math
import numpy as np

from . import palette as P
from .mesh import Mesh, blob, tube, path_tube, box, prism, lathe, leaf, fan, from_quads_grid, weld_displace, rot_matrix

ITEMS = []


def item(name, category="resources", surface="default", roughness=0.9, specular=1.0):
	def deco(fn):
		ITEMS.append(dict(name=name, category=category, build=fn, surface=surface, roughness=roughness, specular=specular))
		return fn
	return deco


def ground(m):
	lo, hi = m.bounds()
	return m.translate(-(lo[0] + hi[0]) / 2, -(lo[1] + hi[1]) / 2, -lo[2])


# ---------------------------------------------------------------- wood


@item("wood_log", surface="wood")
def wood_log(rng):
	cells = [P.bark(), P.wood_end(), P.bark_dark()]
	m = tube(rng, length=1.0, radius=0.085, segs=9, rings=6, jitter=0.12, wobble=0.25,
			 profile=lambda t: 1.0 + 0.12 * math.sin(t * 7.1) - 0.08 * t, mat=0, cap_mat=1, axis="x")
	# a couple of knots and a stub branch
	for _ in range(2):
		k = blob(rng, 0.045, subdiv=1, jitter=0.3, noise=0.3, mat=2)
		a = rng.random() * 2 * math.pi
		k.translate(0.15 + rng.random() * 0.7, 0.07 * math.cos(a), 0.07 * math.sin(a))
		m.add(k)
	stub = tube(rng, length=0.14, radius=0.028, segs=6, rings=2, jitter=0.2, profile=lambda t: 1 - 0.4 * t, mat=2, cap_mat=1)
	stub.rotate("x", -55).rotate("z", 20).translate(0.62, 0.05, 0.05)
	m.add(stub)
	return ground(m), cells


# resource_stone has no builder here: its drop is one of four grey oval stones from Blender/scripts/create_mineable_rocks.py
# (models/resources/stone/stone_drop1-4_v2, data/item_world_models.json lists the variants).


@item("dirt")
def dirt(rng):
	cells = [P.dirt(), P.stone()]
	m = blob(rng, 0.19, subdiv=2, jitter=0.5, noise=0.3, noise_cells=3.0, scale=(1.2, 1.05, 0.55), mat=0, flatten_bottom=0.6)
	for _ in range(5):
		pb = blob(rng, 0.02 + rng.random() * 0.015, subdiv=1, jitter=0.3, noise=0.3, mat=1 if rng.random() < 0.5 else 0)
		a = rng.random() * 2 * math.pi
		r = 0.05 + rng.random() * 0.12
		pb.translate(r * math.cos(a), r * math.sin(a), 0.04 + rng.random() * 0.05)
		m.add(pb)
	return ground(m), cells


@item("resin", roughness=0.18, specular=1.0)
def resin(rng):
	cells = [P.resin()]
	# a sagging drop: taller than wide, bulging low, with two smaller drips fused on the side
	m = blob(rng, 0.075, subdiv=1, jitter=0.22, noise=0.12, noise_cells=1.6, scale=(1.0, 0.92, 1.4), mat=0, flatten_bottom=0.7)
	pts = m.tris.reshape(-1, 3)
	# pinch the top into a teardrop tip
	z = pts[:, 2]
	zmax = z.max()
	f = np.clip((z - 0.0) / max(zmax, 1e-6), 0, 1)
	pts[:, :2] *= (1 - 0.55 * f ** 2.2)[:, None]
	m.tris = pts.reshape(-1, 3, 3)
	for ang, rad in ((0.6, 0.03), (2.9, 0.024)):
		d = blob(rng, rad, subdiv=1, jitter=0.2, noise=0.1, scale=(1, 1, 1.2), mat=0)
		d.translate(0.062 * math.cos(ang), 0.062 * math.sin(ang), rad * 0.8)
		m.add(d)
	return ground(m), cells


@item("plant_fiber")
def plant_fiber(rng):
	cells = [P.leaf_green(), P.leaf_dark(), P.stem_green()]
	# three cut palm fronds lying on the ground, stems crossing at one end: a rib with leaflets down both sides.
	# Over a metre across so the pickup reads from a distance.
	m = Mesh()
	for k, (yaw, L) in enumerate(((-38, 0.72), (4, 0.86), (41, 0.66))):
		fr = Mesh()
		arch = 0.05 + 0.02 * rng.random()
		rib = np.array([(t * L, 0, arch * math.sin(math.pi * t)) for t in np.linspace(0, 1, 7)])
		fr.add(path_tube(rng, rib, radius=0.011, segs=5, radius_fn=lambda t: 1.2 - 0.85 * t, mat=2))
		pairs = 10
		for i in range(pairs):
			t = 0.16 + 0.84 * i / (pairs - 1)
			ll = 0.23 * math.sin(math.pi * (0.14 + 0.8 * t)) + 0.05
			for side in (-1, 1):
				lf = leaf(rng, length=ll * (0.9 + 0.2 * rng.random()), width=0.04 + 0.012 * rng.random(), mat=(i + (side > 0)) % 2,
						  bend=0.12 + 0.12 * rng.random(), segments=3)
				ang = 52 + 12 * rng.random() - 22 * t  # leaflets sweep forward toward the tip
				lf.rotate("y", side * (10 + 14 * rng.random()))
				lf.rotate("z", -90 + side * ang)
				lf.translate(t * L, 0, arch * math.sin(math.pi * t) + 0.004)
				fr.add(lf)
		fr.rotate("x", (rng.random() - 0.5) * 10).rotate("z", yaw).translate(0, 0, 0.012 * k)
		m.add(fr)
	return ground(m), cells


@item("flint", surface="rock")
def flint(rng):
	cells = [P.flint(), P.stone()]
	m = blob(rng, 0.11, subdiv=1, jitter=0.9, noise=0.35, noise_cells=2.0, scale=(1.25, 0.8, 0.5), mat=0)
	# chip facets: pull a few vertices outward hard to get sharp, knapped-looking spikes
	pts = m.tris.reshape(-1, 3)
	key = np.round(pts / 1e-5).astype(np.int64)
	uniq, inv = np.unique(key, axis=0, return_inverse=True)
	push = np.where(rng.random(len(uniq)) < 0.22, 1.0 + rng.random(len(uniq)) * 0.5, 1.0)
	pts *= push[inv][:, None]
	m.tris = pts.reshape(-1, 3, 3)
	m.rotate("y", 12).rotate("z", 25)
	return ground(m), cells


@item("bone")
def bone(rng):
	cells = [P.bone(), P.bone_dirty()]
	shaft = tube(rng, length=0.38, radius=0.03, segs=7, rings=4, jitter=0.1, wobble=0.15,
				 profile=lambda t: 1.0 + 0.5 * (abs(t - 0.5) * 2) ** 3, mat=0, cap_start=False, cap_end=False, axis="x")
	shaft.translate(0.06, 0, 0)
	m = shaft
	for x in (0.04, 0.46):
		for dy in (-0.045, 0.045):
			k = blob(rng, 0.052, subdiv=1, jitter=0.25, noise=0.2, scale=(0.85, 1.0, 1.0), mat=1 if rng.random() < 0.4 else 0)
			k.translate(x, dy, 0)
			m.add(k)
		c = blob(rng, 0.038, subdiv=1, jitter=0.2, noise=0.15, mat=0).translate(x + (0.02 if x < 0.2 else -0.02), 0, 0)
		m.add(c)
	return ground(m), cells


@item("animal_fat", roughness=0.6)
def animal_fat(rng):
	cells = [P.fat()]
	m = blob(rng, 0.11, subdiv=2, jitter=0.4, noise=0.28, noise_cells=2.4, scale=(1.3, 1.0, 0.7), mat=0, flatten_bottom=0.7)
	for _ in range(3):
		b = blob(rng, 0.045 + rng.random() * 0.02, subdiv=1, jitter=0.3, noise=0.25, mat=0)
		a = rng.random() * 2 * math.pi
		b.translate(0.07 * math.cos(a), 0.06 * math.sin(a), 0.07 + rng.random() * 0.04)
		m.add(b)
	return ground(m), cells


def _meat(rng, meat_cell, size):
	cells = [meat_cell, P.bone(), P.fat()]
	# drumstick: a fat meat lump, tapering into a bone with a knob at the end
	m = blob(rng, size, subdiv=2, jitter=0.3, noise=0.2, noise_cells=2.3, scale=(1.45, 1.0, 0.9), mat=0, flatten_bottom=0.75)
	pts = m.tris.reshape(-1, 3)
	x = pts[:, 0]
	f = np.clip((x - 0.1 * size) / (1.4 * size), 0, 1)
	pts[:, 1:] *= (1 - 0.55 * f ** 1.5)[:, None]
	m.tris = pts.reshape(-1, 3, 3)
	# a fat band
	band = blob(rng, size * 0.45, subdiv=1, jitter=0.3, noise=0.2, scale=(0.7, 1.0, 0.8), mat=2).translate(-size * 0.9, 0, size * 0.1)
	m.add(band)
	bone_l = size * 1.3
	b = tube(rng, length=bone_l, radius=size * 0.16, segs=6, rings=2, jitter=0.1, mat=1, axis="x").translate(size * 1.1, 0, size * 0.05)
	m.add(b)
	knob = blob(rng, size * 0.24, subdiv=1, jitter=0.2, noise=0.2, mat=1).translate(size * 1.1 + bone_l, 0, size * 0.05)
	m.add(knob)
	return ground(m), cells


@item("fox_meat")
def fox_meat(rng):
	return _meat(rng, P.meat_red(), 0.075)


@item("whitetail_meat")
def whitetail_meat(rng):
	return _meat(rng, P.meat_pink(), 0.1)


def _pelt_outline(rng, w, l, leg, wiggle=0.01):
	"""Flat pelt: head at +y, four legs, tail at -y. Returns 2D outline points (CCW)."""
	hw = w / 2
	pts = [
		(-0.06 * w, l * 0.5 + 0.08 * l), (0.06 * w, l * 0.5 + 0.08 * l),            # head top (ears)
		(0.18 * w, l * 0.42),                                                              # neck
		(hw * 0.75, l * 0.36), (hw + leg * 0.9, l * 0.42), (hw + leg, l * 0.3), (hw * 0.95, l * 0.2),  # front leg R
		(hw * 0.9, -l * 0.1), (hw + leg, -l * 0.3), (hw + leg * 0.8, -l * 0.42), (hw * 0.7, -l * 0.36),  # hind leg R
		(0.1 * w, -l * 0.46), (0.04 * w, -l * 0.62), (-0.04 * w, -l * 0.62), (-0.1 * w, -l * 0.46),     # tail
		(-hw * 0.7, -l * 0.36), (-hw - leg * 0.8, -l * 0.42), (-hw - leg, -l * 0.3), (-hw * 0.9, -l * 0.1),
		(-hw * 0.95, l * 0.2), (-hw - leg, l * 0.3), (-hw - leg * 0.9, l * 0.42), (-hw * 0.75, l * 0.36),
		(-0.18 * w, l * 0.42),
	]
	return [(x + (rng.random() - 0.5) * wiggle, y + (rng.random() - 0.5) * wiggle) for x, y in pts]


@item("fox_pelt")
def fox_pelt(rng):
	cells = [P.fur_orange(), P.fur_cream(), P.leather_dark()]
	outline = _pelt_outline(rng, 0.28, 0.5, 0.06)
	m = prism(outline, 0.025, mat=2, side_mat=2)
	top = m.normals()[:, 2] > 0.5
	m.mat[top] = 0
	c = m.centroids()
	belly = top & (np.abs(c[:, 0]) < 0.07) & (c[:, 1] < 0.14) & (c[:, 1] > -0.2)
	m.mat[belly] = 1
	weld_displace(m, rng, 0.006, cells=6.0)
	return ground(m), cells


@item("deer_hide")
def deer_hide(rng):
	cells = [P.hide_brown(), P.leather_dark()]
	outline = _pelt_outline(rng, 0.42, 0.62, 0.07, wiggle=0.02)
	m = prism(outline, 0.02, mat=1, side_mat=1)
	m.mat[m.normals()[:, 2] > 0.5] = 0
	weld_displace(m, rng, 0.008, cells=5.0)
	return ground(m), cells


def _feather(rng, L, width, paint):
	"""One flight feather lying on the ground, quill along +x. Cells: 0 = vane, 1 / 2 = markings, 3 = quill.
	`paint(m, isvane, u)` recolours vane triangles by u, their share of the length from the quill end."""
	k = L / 0.22
	m = Mesh()
	bow = 0.09 * L
	path = np.array([(t * L, 0, bow * math.sin(math.pi * t)) for t in np.linspace(0, 1, 6)])
	m.add(path_tube(rng, path, radius=0.004 * k, segs=5, radius_fn=lambda t: 1.2 - 0.8 * t, mat=3))
	ns = 9
	for side in (-1, 1):
		rows = []
		for t in np.linspace(0.18, 1.0, ns):
			w = width * math.sin(math.pi * (0.15 + 0.85 * (t - 0.18) / 0.82)) + 0.004 * k
			x = t * L
			z = bow * math.sin(math.pi * t)
			rows.append([(x, 0, z), (x + 0.055 * L, side * w * 0.6, z + 0.009 * L), (x + 0.09 * L, side * w, z - 0.018 * L)])
		g = from_quads_grid(np.array(rows), mat=0)
		g.add(g.copy().flip())
		m.add(g)
	c = m.centroids()
	paint(m, m.mat == 0, c[:, 0] / L)
	m.rotate("z", 20)
	return ground(m)


def _vane(rgb, noise=0.08):
	return P.Cell(rgb, noise=noise, tones=[tuple(max(0, v - 14) for v in rgb), rgb, tuple(min(255, v + 16) for v in rgb)],
				  streak="y", streak_amt=0.2)


def _paint_jay(m, isvane, u):
	# white near the quill base, black bars at intervals
	m.mat[isvane & ((u * 7).astype(int) % 3 == 2)] = 2
	m.mat[isvane & (u < 0.38)] = 1


def _paint_raven(m, isvane, u):
	# black with a blue-black sheen toward the tip
	m.mat[isvane & (u > 0.55) & ((u * 9).astype(int) % 2 == 0)] = 1
	m.mat[isvane & (u < 0.3)] = 2


def _paint_vulture(m, isvane, u):
	# dark brown, a paler downy base, a darker tip
	m.mat[isvane & (u < 0.36)] = 1
	m.mat[isvane & (u > 0.8)] = 2


def _paint_eagle(m, isvane, u):
	# white with a dark brown end, a near-black bar where they meet
	m.mat[isvane & (u > 0.6)] = 1
	m.mat[isvane & (u > 0.54) & (u <= 0.62)] = 2


def _paint_albatross(m, isvane, u):
	# long and narrow: white running to grey, then a black tip
	m.mat[isvane & (u > 0.58)] = 1
	m.mat[isvane & (u > 0.8)] = 2


def _paint_parrot(m, isvane, u):
	# macaw: red, a yellow band, a blue end
	m.mat[isvane & (u > 0.46)] = 1
	m.mat[isvane & (u > 0.68)] = 2


# One row per bird: ground-item length and vane half-width (m), the four texture cells (vane, two markings, quill), the
# marking painter, vmat roughness. The headdress's worn feathers (items_wearables.py) wear the same cells and markings.
FEATHERS = {
	"jay": (0.33, 0.045, lambda: [P.feather_blue(), P.feather_white(), P.black(), P.bone()], _paint_jay, 0.9),
	"raven": (0.42, 0.052, lambda: [_vane((34, 34, 42)), _vane((52, 56, 78)), P.black(), _vane((70, 68, 70))], _paint_raven, 0.55),
	"vulture": (0.56, 0.072, lambda: [_vane((78, 60, 46)), _vane((134, 112, 90)), _vane((50, 40, 34)), P.bone_dirty()], _paint_vulture, 0.9),
	"eagle": (0.5, 0.075, lambda: [P.feather_white(), _vane((66, 48, 34)), _vane((40, 32, 28)), P.bone()], _paint_eagle, 0.9),
	"albatross": (0.6, 0.046, lambda: [P.feather_white(), _vane((92, 96, 104)), _vane((44, 46, 52)), P.bone()], _paint_albatross, 0.9),
	"parrot": (0.45, 0.05, lambda: [_vane((204, 44, 38)), _vane((236, 192, 44)), _vane((44, 92, 200)), P.bone()], _paint_parrot, 0.9),
}


def _register_feather(bird):
	length, width, cells, paint, rough = FEATHERS[bird]

	@item(bird + "_feather", roughness=rough)
	def build(rng):
		return _feather(rng, length, width, paint), cells()
	return build


for _bird in FEATHERS:
	_register_feather(_bird)


@item("rope")
def rope(rng):
	cells = [P.rope(), P.rope()]
	# a rope coiled flat on the ground: a spiral winding inward, then a second layer spiralling back
	# out on top of it, and a loose tail
	pts = []
	n = 80
	for i in range(n):
		t = i / (n - 1)
		a = 2 * math.pi * 2.6 * t
		r = 0.125 - 0.085 * t
		pts.append((r * math.cos(a), r * math.sin(a), 0.016 + 0.002 * math.sin(a * 5)))
	for i in range(n):
		t = i / (n - 1)
		a = 2 * math.pi * 2.6 * (1 - t) + 2 * math.pi * 2.6 + 0.6
		r = 0.055 + 0.07 * t
		pts.append((r * math.cos(a), r * math.sin(a), 0.045 + 0.003 * math.sin(a * 4)))
	last = np.array(pts[-1])
	for k in range(1, 9):
		pts.append((last[0] + 0.022 * k, last[1] - 0.008 * k, max(0.016, last[2] - 0.006 * k)))
	m = path_tube(rng, np.array(pts), radius=0.016, segs=6, jitter=0.12, mat=0)
	# a short binding wrapped across the coil
	wrap = lathe([(0.04, 0.0), (0.048, 0.012), (0.048, 0.03), (0.04, 0.042)], segs=8, mat=1, rng=rng, jitter=0.15)
	wrap.rotate("y", 90).translate(0.0, 0.1, 0.04)
	m.add(wrap)
	return ground(m), cells


@item("bone_glue", roughness=0.5)
def bone_glue(rng):
	cells = [P.white(), P.Cell((240, 120, 40), noise=0.06), P.blue_dark(), P.bone()]
	# a flat school-glue bottle: wide front and back, thin sides, sloped shoulders, an orange twist cap
	hw, hd, ch = 0.056, 0.024, 0.012
	out = [(-hw + ch, -hd), (hw - ch, -hd), (hw, -hd + ch), (hw, hd - ch), (hw - ch, hd), (-hw + ch, hd), (-hw, hd - ch), (-hw, -hd + ch)]
	m = prism(out, 0.035, mat=0, side_mat=0, rng=rng, jitter=0.002)
	label = prism(out, 0.085, z0=0.035, mat=0, side_mat=0)
	label.mat[np.abs(label.normals()[:, 1]) > 0.5] = 2  # the label on the two flat faces
	m.add(label)
	m.add(prism(out, 0.03, z0=0.12, mat=0, side_mat=0, rng=rng, jitter=0.002))
	m.add(prism(out, 0.04, z0=0.15, mat=0, side_mat=0, taper=0.42))
	m.add(lathe([(0.021, 0.188), (0.024, 0.194), (0.024, 0.206), (0.017, 0.214), (0.012, 0.244), (0.007, 0.262), (0.0, 0.264)],
				segs=8, mat=1, rng=rng, jitter=0.05))
	m.scale(1.35)
	return ground(m), cells


@item("leather")
def leather(rng):
	cells = [P.leather(), P.leather_dark(), P.leather()]
	m = Mesh()
	# a folded stack: three slabs, each offset and slightly rotated, with rounded jittered corners
	for i, (w, d, h) in enumerate(((0.3, 0.2, 0.04), (0.29, 0.19, 0.035), (0.27, 0.18, 0.03))):
		z = sum(s[2] for s in ((0.3, 0.2, 0.04), (0.29, 0.19, 0.035), (0.27, 0.18, 0.03))[:i])
		pts = [(-w / 2, -d / 2), (-w / 2 + 0.02, -d / 2 - 0.004), (w / 2 - 0.015, -d / 2), (w / 2, -d / 2 + 0.03), (w / 2, d / 2 - 0.02),
			   (w / 2 - 0.03, d / 2), (-w / 2 + 0.03, d / 2 + 0.003), (-w / 2, d / 2 - 0.03)]
		slab = prism(pts, h, z0=z, mat=0 if i % 2 == 0 else 2, side_mat=1, rng=rng, jitter=0.006)
		slab.rotate("z", (rng.random() - 0.5) * 8)
		m.add(slab)
	weld_displace(m, rng, 0.004, cells=5.0)
	return ground(m), cells
