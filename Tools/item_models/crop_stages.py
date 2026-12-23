"""Growth-stage models for the Clover Hills crops and tree seeds sown with the cultivator, built from four-sided panels in
plain Python (no Blender), with the ground-cover kit (Tools/item_models/ground_cover.py: stems, leaf sheets, round heads).

Mark 2026-12-23: "Can you check that the cultivator lists the trees as a plantable object and that we have item UI images
depicting them all? I don't think we even have models for our plants yet! ... Just add the ones from clover hills for now."
Until now every sown plant drew a tinted dev box / sphere (FarmPlant.BuildStageVisual's placeholder).

A seed row in Assets/data/resources.json names one model per stage in its "seed" block ("stageModels": FreshlySown,
Seedling, Juvenile, Matured, Bolting). Where the world already has the grown plant, Matured uses that model (daisy.vmdl,
wheat_wild1_v2.vmdl); a tree seed's Matured stage is never drawn (the plant becomes the elm / ash prefab), so its slot holds
the whip, which is also the cultivator's ghost.

| model              | stage                         | top     |
|--------------------|-------------------------------|---------|
| crop_sown          | every crop, FreshlySown       | ~3 cm   | a soil mound, the seed showing
| crop_sprout        | daisy / blueberry / trees     | ~6 cm   | two seed leaves and a first true leaf
| wheat_sprout       | wheat Seedling                | ~10 cm  | four grass blades
| wheat_juvenile     | wheat Juvenile                | ~32 cm  | a tuft of green tillers
| wheat_bolting      | wheat Bolting                 | ~75 cm  | overripe straw, heads hanging
| daisy_juvenile     | daisy Juvenile                | ~12 cm  | a rosette of spoon leaves, one closed bud
| daisy_bolting      | daisy Bolting                 | ~38 cm  | browned rosette, stalks gone to seed
| blueberry_juvenile | blueberry Juvenile            | ~26 cm  | three woody stems in small leaves
| blueberry_mature   | blueberry Matured             | ~48 cm  | the bush in leaf with blue berry clusters
| elm_whip           | elm Juvenile (+ ghost)        | ~90 cm  | a young elm: dark bark, oval leaves
| ash_whip           | ash Juvenile (+ ghost)        | ~95 cm  | a young ash: pale bark, leaves of paired leaflets

Model rules (MODEL_RULES.md) as ground_cover.py: four-sided panels on whole pixels at 128 px/m, flat leaf sheets, prism
stems whose ends are buried or hidden in what they carry, round heads closed by grids; checked by ground_cover.check().
Single-sided leaves (the vmat draws backfaces). No collision in the vmdl: the farm_plant prefab's box is what E and the hoe
hit.

Written (metres, Y-up OBJ):  Assets/models/farming/crops/<name>.{obj,png,vmat,vmdl}
Renders:                     Tools/item_models/preview/crop_<name>.png + sheet_crop_stages.png

Run from the repo root:  python Tools/item_models/crop_stages.py            (all)
                         python Tools/item_models/crop_stages.py wheat_sprout   (only those)
"""
import math
import os
import sys

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, HERE)

import ground_cover as G  # noqa: E402
from itemgen import export, preview  # noqa: E402
from itemgen import quad_mushroom as Q  # noqa: E402

REL_DIR = "models/farming/crops"

SOIL = [(92, 64, 40), (84, 58, 36), (100, 70, 44)]
SEED_COAT = (156, 128, 84)
LEAF = (66, 104, 40)
LEAF_PALE = (92, 132, 56)
COTYLEDON = (112, 150, 70)
STEM = (78, 110, 48)
WHEAT_GREEN = (88, 124, 52)
STRAW = (204, 178, 112)
STRAW_DARK = (176, 146, 86)
WHEAT_HEAD = [(214, 186, 116), (198, 168, 98), (222, 196, 128)]
DAISY_LEAF = (60, 96, 40)
DAISY_BUD = (120, 150, 70)
DRY = (138, 112, 70)
DRY_HEAD = [(112, 88, 58), (124, 98, 64), (100, 78, 50)]
TWIG = (104, 74, 52)
BB_LEAF = (54, 92, 46)
BERRY = [(64, 80, 156), (54, 68, 140), (78, 94, 170)]
BERRY_BLOOM = (120, 134, 182)
ELM_BARK = (88, 70, 54)
ELM_LEAF = (58, 94, 38)
ASH_BARK = (138, 132, 118)
ASH_LEAF = (82, 122, 50)

OVAL = ([0.0, 0.25, 0.6, 1.0], [0.1, 0.34, 0.36, 0.14])        # rows along the leaf, half widths (x length)
SPOON = ([0.0, 0.4, 0.75, 1.0], [0.06, 0.14, 0.3, 0.16])
BLADE = ([0.0, 0.5, 1.0], [0.035, 0.03, 0.012])
LEAFLET = ([0.0, 0.3, 0.7, 1.0], [0.08, 0.26, 0.24, 0.08])


def solid(col, seed, amt=0.05):
	return G.solid(col, seed, amt=amt)


def leaf(pl, at, yaw, rise, length, shape, col, seed, roll=0.0):
	"""A flat leaf sheet from `at`. Its base edge sits against the stem it grows from, so its corners count as hidden."""
	G.sheet(pl, shape[0], shape[1], length, G.leaf_paint(col, seed, length), G.leaf_M(at, yaw, rise, roll))
	R = G.rot_matrix("z", yaw) @ G.rot_matrix("y", -rise) @ G.rot_matrix("x", roll)
	w = shape[1][0] * length
	at = np.asarray(at, float)
	pl.hidden += [at, at + R @ np.array([0.0, -w, 0.0]), at + R @ np.array([0.0, w, 0.0])]


def tstem(pl, pts, r0, r1=0.0011, field=None):
	"""ground_cover.stem tapered from r0 at the foot to r1 at the tip, so a woody stem's end is a cap small enough to hide in
	the leaf or berries it carries (a thick end would be four corners standing out)."""
	pts = [np.asarray(p, float) for p in pts]
	field = field or solid(STEM, 5, amt=0.04)
	n = len(pts)
	ang = np.array([math.pi / 4 + k * math.pi / 2 for k in range(4)])
	g = Q.revolve([(r0 + (r1 - r0) * i / (n - 1), p[2]) for i, p in enumerate(pts)], ang, np.ones(4), [(p[0], p[1]) for p in pts])
	pl.pm.skin(g, field)
	pl.pm.cap(g[0, :-1][::-1], (0, 0, -1), field)
	pl.pm.cap(g[-1, :-1], (0, 0, 1), field)
	if pts[0][2] > 0:                          # a side shoot: its foot is inside the stem it grows from
		pl.hidden += [pts[0]] + [np.asarray(c, float) for c in g[0, :-1]]
	pl.hidden.append(pts[-1])
	return pts[-1]


def mound(pl, rng, r=0.07, h=0.05, seed=1):
	"""A low round heap of soil: a squashed ball sunk below its widest ring, so the rim is under the ground and the part that
	shows is a dome about 0.6 h tall."""
	G.ball(pl, rng, np.array([0.0, 0.0, -h * 0.42]), r, solid(SOIL, seed, amt=0.08), squash=(1.0, 1.0, h / r), cols=12)


def crop_sown(pl, rng):
	mound(pl, rng)
	G.ball(pl, rng, np.array([0.012, -0.008, 0.026]), 0.0065, solid(SEED_COAT, 3), squash=(1.3, 1.0, 0.8), cols=8)


def crop_sprout(pl, rng):
	mound(pl, rng, r=0.05, h=0.03, seed=2)
	pts = G.lean_pts((0, 0), 0.062, 0.006, rng.uniform(0, 360), n=4)
	top = G.stem(pl, pts, 0.0014)
	node = pts[0] + (pts[-1] - pts[0]) * 0.78
	yaw = rng.uniform(0, 180)
	for side in (0, 180):                                    # the two seed leaves, wide and blunt
		leaf(pl, node, yaw + side, 18, 0.026, OVAL, COTYLEDON, 10 + side)
	leaf(pl, top - np.array([0, 0, 0.0015]), yaw + 90, 52, 0.02, OVAL, LEAF, 20)   # the first true leaf, still standing up


def grass_tuft(pl, rng, n, lo, hi, col, seed, spread=0.012, rise=(62, 80)):
	for i in range(n):
		a = 2 * math.pi * i / n + rng.uniform(-0.3, 0.3)
		at = np.array([math.cos(a) * spread * rng.uniform(0.2, 1.0), math.sin(a) * spread * rng.uniform(0.2, 1.0), -G.SINK])
		leaf(pl, at, math.degrees(a) + rng.uniform(-20, 20), rng.uniform(*rise), rng.uniform(lo, hi), BLADE, col, seed + i,
			 roll=rng.uniform(-15, 15))


def wheat_sprout(pl, rng):
	mound(pl, rng, r=0.05, h=0.03, seed=4)
	grass_tuft(pl, rng, 4, 0.08, 0.11, WHEAT_GREEN, 40, spread=0.006, rise=(66, 82))


def wheat_juvenile(pl, rng):
	grass_tuft(pl, rng, 9, 0.22, 0.34, WHEAT_GREEN, 50, spread=0.03, rise=(58, 82))
	grass_tuft(pl, rng, 5, 0.12, 0.18, LEAF_PALE, 70, spread=0.02, rise=(40, 60))


def wheat_bolting(pl, rng):
	"""Left too long: pale straw stalks, the heads heavy and hanging over, a few leaves dried at the foot."""
	for i in range(8):
		a = 2 * math.pi * i / 8 + rng.uniform(-0.3, 0.3)
		base = (math.cos(a) * 0.03 * rng.uniform(0.3, 1.0), math.sin(a) * 0.03 * rng.uniform(0.3, 1.0))
		h = rng.uniform(0.6, 0.72)
		pts = G.lean_pts(base, h, rng.uniform(0.08, 0.16), math.degrees(a), n=4)
		top = tstem(pl, pts, 0.0024, 0.0015, field=solid(STRAW, 80 + i))
		d = np.array([math.cos(a), math.sin(a), -1.1])                 # the head hangs out and down from the stalk's top
		d /= np.linalg.norm(d)
		G.ball(pl, rng, top + d * 0.02, 0.012, G.head_paint(WHEAT_HEAD, STRAW_DARK, 90 + i, 0.012), squash=(1, 1, 1.8),
			   axis=d, cols=8)
	grass_tuft(pl, rng, 6, 0.14, 0.22, STRAW_DARK, 100, spread=0.03, rise=(25, 50))


def daisy_juvenile(pl, rng):
	yaw0 = rng.uniform(0, 360)
	for k in range(7):                                       # a flat rosette of spoon-shaped leaves
		leaf(pl, np.array([0, 0, 0.004]), yaw0 + 360 * k / 7 + rng.uniform(-10, 10), rng.uniform(8, 22), rng.uniform(0.05, 0.065),
			 SPOON, DAISY_LEAF, 110 + k)
	top = G.stem(pl, G.lean_pts((0, 0), 0.1, 0.01, yaw0), 0.0016)
	G.ball(pl, rng, top + np.array([0, 0, 0.004]), 0.0055, solid(DAISY_BUD, 120), squash=(1, 1, 1.2))


def daisy_bolting(pl, rng):
	yaw0 = rng.uniform(0, 360)
	for k in range(6):
		leaf(pl, np.array([0, 0, 0.004]), yaw0 + 60 * k + rng.uniform(-10, 10), rng.uniform(-6, 8), rng.uniform(0.05, 0.06),
			 SPOON, DRY, 130 + k)
	for i, h in enumerate((0.36, 0.3, 0.26)):
		a = yaw0 + 120 * i
		top = G.stem(pl, G.lean_pts((0.004 * math.cos(a), 0.004 * math.sin(a)), h, rng.uniform(0.03, 0.06), a), 0.0016,
					 field=solid(DRY, 140 + i))
		G.ball(pl, rng, top + np.array([0, 0, 0.007]), 0.011, G.head_paint(DRY_HEAD, DRY, 150 + i, 0.011), squash=(1, 1, 0.8))


def woody_shrub(pl, rng, stems, h_lo, h_hi, leaves_per, leaf_len, berries, seed):
	"""Blueberry: woody stems from one crown, small oval leaves along the upper two thirds, berry clusters at the tips."""
	for i in range(stems):
		a = 360 * i / stems + rng.uniform(-20, 20)
		ar = math.radians(a)
		base = (0.01 * math.cos(ar), 0.01 * math.sin(ar))
		pts = G.lean_pts(base, rng.uniform(h_lo, h_hi), rng.uniform(0.04, 0.09), a, n=4)
		top = tstem(pl, pts, 0.0035, field=solid(TWIG, seed + i))
		for k in range(leaves_per):
			t = 0.35 + 0.65 * (k + 0.5) / leaves_per
			node = pts[0] + (pts[-1] - pts[0]) * t
			leaf(pl, node, a + 140 * k + rng.uniform(-20, 20), rng.uniform(10, 35), leaf_len * rng.uniform(0.85, 1.1), OVAL,
				 BB_LEAF if k % 2 else LEAF, seed + 20 + 7 * i + k)
		if berries:
			for j in range(berries):
				off = np.array([rng.uniform(-0.018, 0.018), rng.uniform(-0.018, 0.018), rng.uniform(-0.03, 0.0)])
				G.ball(pl, rng, top + off, 0.0085, G.head_paint(BERRY, BERRY_BLOOM, seed + 60 + 5 * i + j, 0.0085), cols=8)
		else:
			leaf(pl, top - np.array([0, 0, 0.002]), a, 60, leaf_len * 0.8, OVAL, LEAF_PALE, seed + 90 + i)


def blueberry_juvenile(pl, rng):
	woody_shrub(pl, rng, 4, 0.2, 0.26, 6, 0.034, 0, 200)


def blueberry_mature(pl, rng):
	woody_shrub(pl, rng, 6, 0.38, 0.48, 9, 0.042, 3, 300)


def whip(pl, rng, h, bark, leaf_col, pinnate, seed):
	"""A young tree a season or two old: one straight leader, three or four side shoots, leaves along both."""
	pts = G.lean_pts((0, 0), h, rng.uniform(0.01, 0.03), rng.uniform(0, 360), n=4)
	top = tstem(pl, pts, 0.008, field=solid(bark, seed))
	shoots = []
	for k, t in enumerate((0.45, 0.6, 0.74, 0.86)):
		node = pts[0] + (pts[-1] - pts[0]) * t
		yaw = 137.5 * k + rng.uniform(-15, 15)
		d = np.array([math.cos(math.radians(yaw)), math.sin(math.radians(yaw)), 0.7])
		d /= np.linalg.norm(d)
		ln = 0.22 * (1.1 - t)
		end = tstem(pl, [node, node + d * ln * 0.5 + np.array([0, 0, 0.01]), node + d * ln + np.array([0, 0, 0.03])], 0.0035,
					field=solid(bark, seed + k + 1))
		shoots.append((node, end, yaw))
	shoots.append((pts[2], top, rng.uniform(0, 360)))
	for j, (a, b, yaw) in enumerate(shoots):
		for k in range(6):
			t = 0.25 + 0.75 * k / 5
			node = a + (b - a) * t
			side = 90 if k % 2 else -90
			if pinnate:
				ash_leaf(pl, rng, node, yaw + side + rng.uniform(-15, 15), seed + 40 + 10 * j + k)
			else:
				leaf(pl, node, yaw + side + rng.uniform(-15, 15), rng.uniform(5, 25), rng.uniform(0.075, 0.095), OVAL, leaf_col,
					 seed + 40 + 10 * j + k, roll=rng.uniform(-20, 20))


def ash_leaf(pl, rng, at, yaw, seed):
	"""Ash: a short leaf stalk carrying two pairs of leaflets and one at the end."""
	d = np.array([math.cos(math.radians(yaw)), math.sin(math.radians(yaw)), 0.25])
	d /= np.linalg.norm(d)
	end = G.stem(pl, [at, at + d * 0.09], 0.0012, field=solid(STEM, seed))
	for k, t in enumerate((0.45, 0.8)):
		node = at + d * 0.09 * t
		for side in (-70, 70):
			leaf(pl, node, yaw + side, rng.uniform(5, 20), 0.04, LEAFLET, ASH_LEAF, seed + 3 * k + (side > 0))
	leaf(pl, end - d * 0.002, yaw, 15, 0.045, LEAFLET, ASH_LEAF, seed + 9)


def elm_whip(pl, rng):
	whip(pl, rng, 0.9, ELM_BARK, ELM_LEAF, False, 400)


def ash_whip(pl, rng):
	whip(pl, rng, 0.95, ASH_BARK, ASH_LEAF, True, 500)


MODELS = {
	"crop_sown": (11, crop_sown),
	"crop_sprout": (12, crop_sprout),
	"wheat_sprout": (21, wheat_sprout),
	"wheat_juvenile": (22, wheat_juvenile),
	"wheat_bolting": (23, wheat_bolting),
	"daisy_juvenile": (31, daisy_juvenile),
	"daisy_bolting": (32, daisy_bolting),
	"blueberry_juvenile": (41, blueberry_juvenile),
	"blueberry_mature": (42, blueberry_mature),
	"elm_whip": (51, elm_whip),
	"ash_whip": (52, ash_whip),
}


def build(name):
	seed, fn = MODELS[name]
	err = None
	for size in (128, 256, 512, 1024):
		rng = np.random.default_rng(seed)
		pl = G.Plant((size, size))
		fn(pl, rng)
		try:
			m, img = pl.pm.finish()
			break
		except AssertionError as e:
			err = e
			continue
	else:
		raise err
	try:
		rep = G.check(name, m, img, pl.hidden)
	except AssertionError as e:
		if "stick out" not in str(e):
			raise
		G.quadkit.settle_peaks(m, 40.0)        # the flat soil mound's rim: pull the corners past the 40 degree bar back in
		rep = G.check(name, m, img, pl.hidden)
	return m, img, rep


def main():
	only = sys.argv[1:]
	out_dir = os.path.join(ROOT, "Assets", *REL_DIR.split("/"))
	prev_dir = os.path.join(HERE, "preview")
	os.makedirs(out_dir, exist_ok=True)
	os.makedirs(prev_dir, exist_ok=True)
	views, written = [], []
	for name in MODELS:
		if only and name not in only:
			continue
		m, img, rep = build(name)
		written.append(f"Assets/{REL_DIR}/{name}.obj")
		export.write_obj(os.path.join(out_dir, f"{name}.obj"), m, name)
		img.save(os.path.join(out_dir, f"{name}.png"))
		with open(os.path.join(out_dir, f"{name}.vmat"), "w", newline="\n") as f:
			f.write(G.VMAT.replace("Clover Hills ground cover - Tools/item_models/ground_cover.py",
								   "Farm crop stage - Tools/item_models/crop_stages.py").format(png=f"{REL_DIR}/{name}.png"))
		with open(os.path.join(out_dir, f"{name}.vmdl"), "w", newline="\n") as f:
			f.write(G.VMDL.format(name=name, vmat=f"{REL_DIR}/{name}.vmat", obj=f"{REL_DIR}/{name}.obj", scale=export.IMPORT_SCALE))
		lo, hi = m.bounds()
		print(f"{name}: {len(m.tris)} tris, {(hi[0] - lo[0]) * 100:.1f} x {(hi[1] - lo[1]) * 100:.1f} cm across, top {hi[2] * 100:.1f} cm, texture {img.size}")
		im = preview.render(m, img, size=256, cull=0)
		im.save(os.path.join(prev_dir, f"crop_{name}.png"))
		views.append((f"{name} {hi[2] * 100:.0f} cm", im))
	if written:
		sys.path.insert(0, os.path.join(ROOT, "Tools"))
		from write_blends import write_blends
		write_blends(written, "Tools/item_models/crop_stages.py")
	if views:
		preview.contact_sheet(views, cols=4).save(os.path.join(prev_dir, "sheet_crop_stages.png"))
		print(f"previews in {prev_dir}")


if __name__ == "__main__":
	main()
