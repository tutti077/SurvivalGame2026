"""The eight arrows (Mark 2026-11-30: "individual arrow models for the different kinds of arrows ... I want those models to
show when theyre shot"). Every arrow is the same 0.78 m shaft in the weapons frame (shaft along +X, nock at the origin,
head at +X); what tells them apart in flight is the head, the shaft wood and the fletching colour, each one distinct at a
glance: plain grey goose on the wooden arrow, red-tipped white on flint, black and orange on fire, faded blue rag on scrap,
slate with a brass band on reforged, barred brown on iron, black with white tips on obsidian, green on poison.

ArrowProjectile.AttachArrowVisual draws the item model (item_world_models.json) in flight, stuck in a target and nocked
on the bow, scaled to the 0.95 m shaft; the fire arrow's flames are FireFlames sprites at the head, not modelled here.
Versioned names (wood / fire / flint are the second pass, the rest are new)."""
import math
import numpy as np

from . import palette as P
from .texture import Cell
from .mesh import Mesh, blob, tube, box, prism, lathe, polygon_fill
from .kit import registry, TIERS, _c

ITEMS, item = registry()

SHAFT = 0.78
SHAFT_R = 0.0065


def _butt_at_origin(m):
	lo, hi = m.bounds()
	return m.translate(-lo[0], -(lo[1] + hi[1]) / 2, -(lo[2] + hi[2]) / 2)


def _lash(rng, x, radius, width, mat, turns=5):
	prof = [(radius * (1.25 + 0.08 * (i % 2)), i * width / turns) for i in range(turns + 1)]
	return lathe(prof, segs=6, mat=mat, rng=rng, jitter=0.1).rotate("y", 90).translate(x, 0, 0)


def _vane(length, height, shape, mat, tip_mat=None, tip_frac=0.0):
	"""One feather vane in the XZ plane, both faces, standing on the shaft (z = 0) and running back from x = 0 to -length.
	shape: 'shield' (rounded parabola), 'swept' (a long low curve), 'straight' (a parallelogram), 'rag' (ragged cloth)."""
	n = 7
	xs = np.linspace(0.0, 1.0, n)
	if shape == "shield":
		top = [(-t * length, height * (0.25 + 0.75 * math.sin(math.pi * min(1.0, t * 0.85 + 0.1)) ** 0.7)) for t in xs]
	elif shape == "swept":
		top = [(-t * length, height * (0.15 + 0.85 * t ** 0.8)) for t in xs]
	elif shape == "rag":
		top = [(-t * length, height * (0.55 + 0.45 * ((k * 37 % 5) / 4.0))) for k, t in enumerate(xs)]
	else:
		top = [(-t * length, height * (0.35 + 0.65 * t)) for t in xs]
	top[-1] = (-length, top[-1][1])
	outline = [(0.0, 0.0)] + top + [(-length, 0.0)]
	face = polygon_fill(outline, z=0.0, mat=mat)
	face.add(polygon_fill(outline, z=0.0, mat=mat, flip=True))
	face.rotate("x", 90)  # XY -> XZ: the vane stands up from the shaft line
	if tip_mat is not None and tip_frac > 0:
		c = face.centroids()
		face.mat[c[:, 0] < -length * (1 - tip_frac)] = tip_mat
	return face


def _fletch(m, rng, shape, mat, tip_mat=None, tip_frac=0.0, length=0.12, height=0.026, band_mat=None):
	"""Three vanes 120 deg apart near the nock, starting a little in front of it; optional band (thread) at the front."""
	front = 0.03 + length
	for k in range(3):
		v = _vane(length, height, shape, mat, tip_mat, tip_frac)
		v.translate(front, 0, SHAFT_R * 0.8)
		v.rotate("x", 90 + 120 * k + rng.uniform(-4, 4))
		m.add(v)
	if band_mat is not None:
		m.add(_lash(rng, front - 0.004, SHAFT_R, 0.012, band_mat, turns=3))
		m.add(_lash(rng, 0.024, SHAFT_R, 0.01, band_mat, turns=2))


def _shaft(rng, wood_mat, nock_mat):
	m = tube(rng, length=SHAFT, radius=SHAFT_R, segs=5, rings=4, jitter=0.05, wobble=0.04, profile=lambda t: 1.0, mat=wood_mat,
			 axis="x")
	# nock: a short swelled collar with the string slot cut as two prongs
	m.add(lathe([(SHAFT_R * 1.15, 0.0), (SHAFT_R * 1.25, 0.012), (SHAFT_R * 1.05, 0.02)], segs=6, mat=nock_mat, rng=rng,
				jitter=0.05).rotate("y", 90))
	for s in (-1, 1):
		m.add(box(size=(0.012, 0.003, 0.009), center=(-0.005, s * 0.0035, 0), mat=nock_mat))
	return m


def _leaf_head(rng, length, width, thick, mat, x0, barbs=0.0, jitter=0.08):
	"""A flat pointed head in the XZ plane (wide along Z, thin along Y) from x0 forward: a leaf / broadhead outline,
	optionally with swept-back barbs, beveled to a ridge."""
	half = width / 2
	pts = [(0.0, 0.0), (0.12, half * 0.6), (0.45, half), (0.75, half * 0.7), (1.0, 0.0)]
	outline = [(x * length, z) for x, z in pts] + [(x * length, -z) for x, z in reversed(pts[1:-1])]
	if barbs > 0:
		outline = ([(0.0, 0.0), (-barbs * length, half * 1.05), (0.3 * length, half), (0.75 * length, half * 0.6), (length, 0.0),
					(0.75 * length, -half * 0.6), (0.3 * length, -half), (-barbs * length, -half * 1.05)])
	head = prism(outline, thick, z0=-thick / 2, mat=mat, side_mat=mat, rng=rng, jitter=jitter * thick)
	head.rotate("x", 90)  # extrusion (Z) -> Y: the blade is flat in XZ
	pts3 = head.tris.reshape(-1, 3)
	# bevel: thin toward the edges (|z| large) and the tip
	edge = np.clip(np.abs(pts3[:, 2]) / max(half, 1e-4), 0, 1)
	tip = np.clip(pts3[:, 0] / length, 0, 1)
	pts3[:, 1] *= (1 - 0.75 * edge) * (1 - 0.6 * tip ** 2)
	head.tris = pts3.reshape(-1, 3, 3)
	return head.translate(x0, 0, 0)


def _arrow(m):
	m.drop_degenerate()
	return _butt_at_origin(m)


# ------------------------------------------------------------------ the eight arrows


@item("wood_arrow_v2", "weapons", surface="wood")
def wood_arrow_v2(rng):
	# a self arrow: the shaft whittled to a point and fire-hardened (charred tip), plain grey goose fletching
	cells = [P.wood_pale(), _c((150, 150, 146), 10, streak="y", streak_amt=0.16), P.wood_end(), _c((58, 44, 34), 8),
			 _c((196, 194, 188), 8, streak="y", streak_amt=0.14)]
	m = _shaft(rng, 0, 2)
	point = tube(rng, length=0.075, radius=SHAFT_R * 1.05, segs=5, rings=3, jitter=0.06, profile=lambda t: 1.0 - 0.93 * t ** 0.9,
				 mat=0, axis="x").translate(SHAFT, 0, 0)
	c = point.centroids()
	point.mat[c[:, 0] > SHAFT + 0.04] = 3   # charred
	m.add(point)
	_fletch(m, rng, "shield", 1, tip_mat=4, tip_frac=0.35)
	return _arrow(m), cells


@item("flint_arrow_v2", "weapons", surface="wood")
def flint_arrow_v2(rng):
	# a knapped grey flint point hafted in a split and bound with sinew, white fletching with red tips
	cells = [P.wood_pale(), P.feather_white(), P.cloth_red(), P.flint(), P.rope(), _c((122, 124, 122), 8)]
	m = _shaft(rng, 0, 0)
	head = _leaf_head(rng, 0.065, 0.03, 0.007, 3, SHAFT - 0.012, jitter=0.4)
	c = head.centroids()
	head.mat[np.abs(c[:, 1]) > 0.0022] = 5   # knapped scars on the faces, a shade darker
	m.add(head)
	m.add(_lash(rng, SHAFT - 0.035, SHAFT_R, 0.03, 4, turns=5))
	_fletch(m, rng, "shield", 1, tip_mat=2, tip_frac=0.33)
	return _arrow(m), cells


@item("fire_arrow_v2", "weapons", surface="wood")
def fire_arrow_v2(rng):
	# a small flint point with a fat resin-soaked rag bound behind it (it is the rag that burns), black and orange fletching
	cells = [P.wood_pale(), _c((36, 34, 34), 8, streak="y", streak_amt=0.12), _c((222, 110, 36), 10, streak="y", streak_amt=0.12),
			 P.flint(), _c((92, 58, 30), 12, blotch=(150, 84, 30), blotch_amt=0.45), P.rope(), _c((64, 40, 26), 10)]
	m = _shaft(rng, 0, 0)
	m.add(_leaf_head(rng, 0.045, 0.022, 0.006, 3, SHAFT - 0.008, jitter=0.4))
	rag = lathe([(SHAFT_R * 1.1, 0.0), (0.016, 0.012), (0.019, 0.035), (0.017, 0.06), (0.011, 0.075), (SHAFT_R * 1.1, 0.082)],
				segs=7, mat=4, rng=rng, jitter=0.16)
	rag.rotate("y", 90).translate(SHAFT - 0.11, 0, 0)
	c = rag.centroids()
	rag.mat[(c[:, 0] > SHAFT - 0.06) & (c[:, 2] > 0.004)] = 6   # resin darkened at the front
	m.add(rag)
	m.add(_lash(rng, SHAFT - 0.118, SHAFT_R, 0.01, 5, turns=2))
	m.add(_lash(rng, SHAFT - 0.03, SHAFT_R, 0.008, 5, turns=2))
	_fletch(m, rng, "straight", 1, tip_mat=2, tip_frac=0.45)
	return _arrow(m), cells


@item("scrap_arrow_v1", "weapons", surface="metal", roughness=0.85)
def scrap_arrow_v1(rng):
	# a triangle snipped from rusty sheet, folded over the shaft end and wired on; fletching cut from a faded blue rag
	t = TIERS["scrap"]
	cells = [P.wood_handle(), _c((92, 112, 132), 10, blotch=(120, 134, 146), blotch_amt=0.4), t.cells[0], t.cells[6],
			 _c((150, 146, 140), 8), t.cells[2]]
	m = _shaft(rng, 0, 0)
	head = _leaf_head(rng, 0.075, 0.034, 0.003, 2, SHAFT - 0.02, jitter=0.6)
	pts = head.tris.reshape(-1, 3)
	pts[:, 1] += 0.012 * (pts[:, 2] / 0.017) ** 2 * np.sign(pts[:, 2] + 1e-6) * 0.25   # bent, not flat
	head.tris = pts.reshape(-1, 3, 3)
	c = head.centroids()
	head.mat[(c[:, 0] < SHAFT + 0.01) | (np.abs(c[:, 2]) > 0.011)] = 3   # a grey unrusted patch where it was folded
	m.add(head)
	m.add(_lash(rng, SHAFT - 0.032, SHAFT_R, 0.024, 4, turns=6))   # wire
	m.add(box(size=(0.008, 0.004, 0.004), center=(SHAFT - 0.03, 0, SHAFT_R * 1.5), mat=5))   # the twisted wire end
	_fletch(m, rng, "rag", 1, length=0.115, height=0.024)
	return _arrow(m), cells


@item("reforged_arrow_v1", "weapons", surface="metal", roughness=0.5)
def reforged_arrow_v1(rng):
	# a forged blue-grey bodkin (a long square spike) in a brass socket, a dark weathered shaft, slate fletching, brass band
	t = TIERS["reforged"]
	cells = [t.cells[5], _c((88, 94, 108), 8, streak="y", streak_amt=0.14), t.cells[0], t.cells[1], t.cells[3], _c((70, 60, 50), 8)]
	m = _shaft(rng, 0, 5)
	socket = lathe([(SHAFT_R * 1.15, 0.0), (SHAFT_R * 1.5, 0.008), (SHAFT_R * 1.45, 0.03), (SHAFT_R * 1.3, 0.04)], segs=6, mat=4,
				   rng=rng, jitter=0.04)
	m.add(socket.rotate("y", 90).translate(SHAFT - 0.03, 0, 0))
	spike = tube(rng, length=0.085, radius=SHAFT_R * 1.35, segs=4, rings=3, jitter=0.03, profile=lambda t: (1.0 - t) ** 0.85 + 0.02,
				 mat=2, axis="x")
	spike.rotate("x", 45).translate(SHAFT + 0.008, 0, 0)
	c = spike.centroids()
	spike.mat[c[:, 0] > SHAFT + 0.06] = 3   # honed bright toward the point
	m.add(spike)
	_fletch(m, rng, "swept", 1, length=0.13, height=0.024, band_mat=4)
	return _arrow(m), cells


@item("iron_arrow_v1", "weapons", surface="metal", roughness=0.6)
def iron_arrow_v1(rng):
	# a wide dark iron broadhead with swept barbs on a socket, barred brown hawk fletching
	t = TIERS["iron"]
	cells = [P.wood_handle(), _c((128, 96, 64), 10, streak="y", streak_amt=0.16), _c((52, 36, 26), 8), t.cells[0], t.cells[1],
			 t.cells[2]]
	m = _shaft(rng, 0, 0)
	socket = lathe([(SHAFT_R * 1.1, 0.0), (SHAFT_R * 1.45, 0.02), (SHAFT_R * 1.2, 0.035)], segs=6, mat=5, rng=rng, jitter=0.04)
	m.add(socket.rotate("y", 90).translate(SHAFT - 0.025, 0, 0))
	head = _leaf_head(rng, 0.085, 0.05, 0.006, 3, SHAFT + 0.008, barbs=0.12)
	c = head.centroids()
	head.mat[np.abs(c[:, 2]) > 0.017] = 4   # filed edges
	m.add(head)
	_fletch(m, rng, "shield", 1, length=0.13, height=0.028)
	# dark bars across the brown vanes
	c = m.centroids()
	bars = (m.mat == 1) & ((np.floor((c[:, 0] - 0.03) / 0.018) % 2) == 0)
	m.mat[bars] = 2
	return _arrow(m), cells


@item("obsidian_arrow_v1", "weapons", surface="rock", roughness=0.2)
def obsidian_arrow_v1(rng):
	# a long glassy black leaf point knapped to a needle, bound with dark sinew; black fletching with white tips
	cells = [P.wood_pale(), _c((34, 32, 36), 8, streak="y", streak_amt=0.12), _c((222, 222, 218), 8, streak="y", streak_amt=0.1),
			 _c((24, 24, 28), 6), _c((50, 50, 60), 6), _c((66, 52, 40), 8, streak="x", stripes=(48, 38, 30), stripe_period=5,
			 stripe_amt=0.6)]
	m = _shaft(rng, 0, 0)
	head = _leaf_head(rng, 0.095, 0.032, 0.007, 3, SHAFT - 0.014, jitter=0.5)
	pts = head.tris.reshape(-1, 3)
	key = np.round(pts / 1e-5).astype(np.int64)
	uniq, inv = np.unique(key, axis=0, return_inverse=True)
	push = np.where(rng.random(len(uniq)) < 0.25, 0.8 + rng.random(len(uniq)) * 0.4, 1.0)   # conchoidal scars
	pts[:, 1] *= push[inv]
	head.tris = pts.reshape(-1, 3, 3)
	head.mat[head.normals()[:, 1] > 0.6] = 4   # glassy sheen on the flats
	m.add(head)
	m.add(_lash(rng, SHAFT - 0.04, SHAFT_R, 0.034, 5, turns=6))
	_fletch(m, rng, "swept", 1, tip_mat=2, tip_frac=0.25, length=0.125, height=0.027)
	return _arrow(m), cells


@item("poison_arrow_v1", "weapons", surface="wood", roughness=0.5)
def poison_arrow_v1(rng):
	# a barbed bone point dipped in green venom that has run down the binding; green fletching
	cells = [P.wood_pale(), _c((92, 140, 58), 10, streak="y", streak_amt=0.14), _c((58, 92, 40), 8), P.bone(),
			 _c((104, 176, 52), 10, blotch=(70, 130, 36), blotch_amt=0.5), P.rope()]
	m = _shaft(rng, 0, 0)
	head = _leaf_head(rng, 0.075, 0.03, 0.008, 3, SHAFT - 0.01, barbs=0.18, jitter=0.3)
	c = head.centroids()
	head.mat[c[:, 0] < SHAFT + 0.02] = 4   # dipped: the back half is venom-coated
	m.add(head)
	m.add(_lash(rng, SHAFT - 0.04, SHAFT_R, 0.03, 5, turns=5))
	# venom drips that ran back down the binding
	for k in range(3):
		a = 2 * math.pi * k / 3 + rng.uniform(-0.3, 0.3)
		d = blob(rng, 0.004, subdiv=1, jitter=0.2, noise=0.1, scale=(2.4, 1.0, 1.0), mat=4)
		m.add(d.translate(SHAFT - 0.05 - rng.uniform(0, 0.02), SHAFT_R * 1.3 * math.cos(a), SHAFT_R * 1.3 * math.sin(a)))
	_fletch(m, rng, "shield", 1, tip_mat=2, tip_frac=0.3)
	return _arrow(m), cells
