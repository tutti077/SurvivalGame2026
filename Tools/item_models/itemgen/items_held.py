"""Held tools and weapons in the weapons frame (Blender/scripts/import_artist_pack.py, weapons):
handle along +X, head / tip at +X, butt of the handle at the origin. Code/Player/HeldModelFit.cs
reads the longest axis as the handle and the wider cross axis as the blade edge, so heads are
modelled wide along Z and thin along Y."""
import math
import numpy as np

from . import palette as P
from .mesh import Mesh, blob, tube, path_tube, box, prism, lathe, leaf, fan, from_quads_grid, weld_displace, card

ITEMS = []


def item(name, category, surface="default", roughness=0.9, specular=1.0):
	def deco(fn):
		ITEMS.append(dict(name=name, category=category, build=fn, surface=surface, roughness=roughness, specular=specular))
		return fn
	return deco


def butt_at_origin(m):
	lo, hi = m.bounds()
	return m.translate(-lo[0], -(lo[1] + hi[1]) / 2, -(lo[2] + hi[2]) / 2)


def handle(rng, length, radius, mat=0, cap_mat=None, segs=7, rings=5, wobble=0.1, profile=None):
	return tube(rng, length=length, radius=radius, segs=segs, rings=rings, jitter=0.08, wobble=wobble,
				profile=profile or (lambda t: 1.0 + 0.1 * math.sin(t * 9)), mat=mat, cap_mat=cap_mat, axis="x")


def lashing(rng, x, radius, width=0.04, mat=0, turns=5):
	"""Rope wound around a handle at x: a few stacked rings, slightly offset, as one lathe."""
	prof = []
	for i in range(turns + 1):
		prof.append((radius * (1.18 + 0.06 * (i % 2)), i * width / turns))
	m = lathe(prof, segs=8, mat=mat, rng=rng, jitter=0.12, closed_top=True, closed_bottom=True)
	return m.rotate("y", 90).translate(x, 0, 0)


# ---------------------------------------------------------------- tools


@item("torch", "tools", surface="wood", roughness=0.85)
def torch(rng):
	cells = [P.wood_handle(), P.cloth_cream(), P.fire(), P.ember(), P.rope()]
	m = handle(rng, 0.62, 0.018, mat=0)
	# cloth head wrapped around the top 14 cm, charred at the very end
	wrap = lathe([(0.02, 0), (0.034, 0.015), (0.036, 0.06), (0.034, 0.11), (0.028, 0.135)], segs=8, mat=1, rng=rng, jitter=0.12)
	wrap.rotate("y", 90).translate(0.5, 0, 0)
	c = wrap.centroids()
	wrap.mat[c[:, 0] > 0.6] = 3
	m.add(wrap)
	m.add(lashing(rng, 0.46, 0.02, width=0.03, mat=4, turns=4))
	# flame: a tall jittery blob with two licks, off the charred end
	flame = blob(rng, 0.05, subdiv=1, jitter=0.35, noise=0.3, scale=(1.5, 0.8, 0.8), mat=2)
	flame.translate(0.68, 0, 0)
	for a, r in ((0.9, 0.025), (-1.2, 0.02)):
		lick = blob(rng, r, subdiv=1, jitter=0.3, noise=0.3, scale=(1.6, 0.7, 0.7), mat=2)
		lick.translate(0.72 + r, 0.02 * math.sin(a), 0.035 * math.cos(a))
		m.add(lick)
	m.add(flame)
	return butt_at_origin(m), cells


@item("stone_axe", "tools", surface="wood")
def stone_axe(rng):
	cells = [P.wood_handle(), P.stone(), P.rope(), P.wood_end()]
	m = handle(rng, 0.72, 0.022, mat=0, cap_mat=3, profile=lambda t: 1.0 + 0.25 * t + 0.08 * math.sin(t * 11))
	# head: a knapped wedge in the XZ plane - fat at the haft, flaring to an edge at +Z, thin in Y
	outline = [(-0.05, -0.05), (0.05, -0.05), (0.07, 0.0), (0.085, 0.08), (0.06, 0.15), (0.0, 0.17), (-0.06, 0.15),
			   (-0.085, 0.08), (-0.07, 0.0)]
	head = prism(outline, 0.06, z0=-0.03, mat=1, side_mat=1, rng=rng, jitter=0.012)
	head.rotate("x", 90)  # extrusion (was Z) now runs along -Y: the plane of the wedge is XZ
	pts = head.tris.reshape(-1, 3)
	f = np.clip((pts[:, 2] + 0.05) / 0.22, 0, 1)
	pts[:, 1] *= (1 - 0.8 * f ** 1.6)  # thin toward the edge
	head.tris = pts.reshape(-1, 3, 3)
	head.translate(0.64, 0, 0.02)
	m.add(head)
	m.add(lashing(rng, 0.58, 0.028, width=0.05, mat=2, turns=6))
	m.add(lashing(rng, 0.655, 0.028, width=0.035, mat=2, turns=4))
	return butt_at_origin(m), cells


@item("build_hammer", "tools", surface="wood")
def build_hammer(rng):
	cells = [P.wood_handle(), P.bark_dark(), P.wood_end(), P.rope()]
	m = handle(rng, 0.78, 0.024, mat=0, cap_mat=2)
	head = box(size=(0.11, 0.1, 0.34), center=(0.73, 0, 0), mat=1, jitter=0.06, rng=rng)
	# end grain on the two striking faces (+/-Z)
	n = head.normals()
	head.mat[np.abs(n[:, 2]) > 0.7] = 2
	m.add(head)
	m.add(lashing(rng, 0.6, 0.026, width=0.05, mat=3, turns=6))
	return butt_at_origin(m), cells


@item("hoe", "tools", surface="wood")
def hoe(rng):
	cells = [P.wood_handle(), P.metal(), P.rope()]
	m = handle(rng, 1.15, 0.018, mat=0, rings=7)
	# blade: a flat plate hanging off the end, swept forward (toward +Z) and angled back toward the user
	plate = box(size=(0.012, 0.2, 0.17), center=(0, 0, 0.11), mat=1, jitter=0.05, rng=rng)
	plate.rotate("y", -62).translate(1.14, 0, 0.0)
	m.add(plate)
	neck = tube(rng, length=0.07, radius=0.012, segs=6, rings=2, jitter=0.1, mat=1, axis="x").rotate("y", -62).translate(1.1, 0, -0.01)
	m.add(neck)
	m.add(lashing(rng, 1.03, 0.02, width=0.045, mat=2, turns=5))
	return butt_at_origin(m), cells


@item("grapple", "tools", surface="metal", roughness=0.7)
def grapple(rng):
	cells = [P.metal(), P.rope(), P.metal()]
	# shaft with an eye ring at the butt, three hooked prongs curving back from the head
	m = tube(rng, length=0.22, radius=0.014, segs=6, rings=3, jitter=0.08, mat=0, axis="x").translate(0.1, 0, 0)
	for k in range(3):
		a = 2 * math.pi * k / 3 + 0.5
		d = np.array([0.0, math.sin(a), math.cos(a)])
		path = []
		for t in np.linspace(0, 1, 8):
			th = t * math.radians(165)
			r = 0.07
			p = np.array([0.3, 0, 0]) + np.array([r * math.sin(th), 0, 0]) + d * (r * (1 - math.cos(th)))
			path.append(p)
		m.add(path_tube(rng, np.array(path), radius=0.011, segs=5, jitter=0.1, radius_fn=lambda t: 1.1 - 0.75 * t, mat=0))
	# eye: a ring in the YZ plane at the butt
	ring = []
	for t in np.linspace(0, 2 * math.pi, 13):
		ring.append((0.095, 0.03 * math.cos(t), 0.03 * math.sin(t)))
	m.add(path_tube(rng, np.array(ring), radius=0.008, segs=5, jitter=0.05, cap=False, mat=2))
	# a short length of rope through the eye, trailing toward the butt
	rp = [(0.085 - t * 0.085, 0.01 * math.sin(t * 9), -0.03 + 0.012 * math.sin(t * 6)) for t in np.linspace(0, 1, 8)]
	m.add(path_tube(rng, np.array(rp), radius=0.009, segs=5, jitter=0.1, mat=1))
	return butt_at_origin(m), cells


# ---------------------------------------------------------------- weapons


@item("wooden_club", "weapons", surface="wood")
def wooden_club(rng):
	cells = [P.wood_handle(), P.stem_green(), P.flint(), P.wood_end()]
	prof = [(0.022, 0.0), (0.024, 0.1), (0.022, 0.2), (0.03, 0.32), (0.045, 0.45), (0.055, 0.56), (0.05, 0.64), (0.03, 0.68)]
	m = lathe(prof, segs=8, mat=0, rng=rng, jitter=0.1, cap_mat=3)
	m.rotate("y", 90)
	# vine wraps around the thick end, flint chips poking out between them
	for x, r in ((0.4, 0.04), (0.5, 0.051), (0.58, 0.054)):
		m.add(lashing(rng, x, r, width=0.03, mat=1, turns=4))
	for k in range(7):
		a = 2 * math.pi * k / 7 + rng.random() * 0.5
		x = 0.44 + 0.03 * (k % 3) + rng.random() * 0.02
		chip = blob(rng, 0.016, subdiv=0, jitter=0.5, noise=0.3, scale=(1.0, 0.6, 1.8), mat=2)
		r = 0.052
		chip.rotate("x", math.degrees(a)).translate(x, r * math.sin(a) * -1, r * math.cos(a))
		m.add(chip)
	return butt_at_origin(m), cells


@item("flint_spear", "weapons", surface="wood")
def flint_spear(rng):
	cells = [P.wood_handle(), P.flint(), P.rope()]
	m = handle(rng, 1.45, 0.016, mat=0, rings=8, profile=lambda t: 1.0 + 0.05 * math.sin(t * 13))
	# flint point: a knapped leaf shape, wide in Z, thin in Y
	pt = blob(rng, 0.07, subdiv=1, jitter=0.5, noise=0.25, scale=(1.9, 0.3, 0.7), mat=1)
	pts = pt.tris.reshape(-1, 3)
	f = np.clip(pts[:, 0] / 0.13, 0, 1)
	pts[:, 1:] *= (1 - 0.85 * f ** 1.3)[:, None]
	pt.tris = pts.reshape(-1, 3, 3)
	pt.translate(1.5, 0, 0)
	m.add(pt)
	m.add(lashing(rng, 1.38, 0.02, width=0.07, mat=2, turns=8))
	return butt_at_origin(m), cells


@item("bola", "weapons", surface="rock")
def bola(rng):
	cells = [P.rope(), P.stone(), P.leather_dark()]
	m = Mesh()
	knot = blob(rng, 0.03, subdiv=1, jitter=0.3, noise=0.2, mat=2)
	m.add(knot)
	for k in range(3):
		a = math.radians(90 + 120 * k)
		d = np.array([math.cos(a), 0.0, math.sin(a)])
		path = [tuple(d * (0.03 + 0.3 * t) + (0, 0.015 * math.sin(t * 7), 0)) for t in np.linspace(0, 1, 7)]
		m.add(path_tube(rng, np.array(path), radius=0.009, segs=5, jitter=0.12, mat=0))
		ball = blob(rng, 0.055, subdiv=1, jitter=0.3, noise=0.18, mat=1)
		ball.translate(*(d * 0.37))
		m.add(ball)
	m.rotate("y", 90)  # the Y lies along the handle axis convention: long axis X
	return butt_at_origin(m), cells


# The bola in the hand is built from parts so its cords can hang and swing (PlayerAnimation.Bola.cs; Mark 2026-12-15:
# "They should also hang down when not being spun, not a stiff rope"): the knot and one stone, each centred on its own
# origin, and 1 m of cord along +X from the origin that the hand stretches to length. Same cells and sizes as "bola".
@item("bola_knot", "weapons", surface="rock")
def bola_knot(rng):
	cells = [P.rope(), P.stone(), P.leather_dark()]
	return blob(rng, 0.03, subdiv=1, jitter=0.3, noise=0.2, mat=2), cells


@item("bola_stone", "weapons", surface="rock")
def bola_stone(rng):
	cells = [P.rope(), P.stone(), P.leather_dark()]
	return blob(rng, 0.055, subdiv=1, jitter=0.3, noise=0.18, mat=1), cells


@item("bola_cord", "weapons", surface="default")
def bola_cord(rng):
	cells = [P.rope(), P.stone(), P.leather_dark()]
	path = [(t, 0.0, 0.0) for t in np.linspace(0, 1, 5)]
	return path_tube(rng, np.array(path), radius=0.009, segs=5, jitter=0.0, mat=0), cells


@item("simple_bow", "weapons", surface="wood")
def simple_bow(rng, with_string=True):
	cells = [P.wood_handle(), P.leather(), P.rope()]
	L = 1.25
	path = []
	for t in np.linspace(0, 1, 17):
		# recurve-ish D: belly toward +Z, flattening near the tips
		z = 0.16 * math.sin(math.pi * t) ** 0.9
		path.append((t * L, 0, z))
	m = path_tube(rng, np.array(path), radius=0.016, segs=6, jitter=0.1,
				  radius_fn=lambda t: 0.5 + 0.8 * math.sin(math.pi * t) ** 0.6, mat=0)
	# string: straight tip to tip
	string = tube(rng, length=L - 0.04, radius=0.003, segs=4, rings=2, jitter=0.0, wobble=0.0, profile=lambda t: 1.0, mat=2, axis="x")
	if with_string:
		m.add(string.translate(0.02, 0, 0.004))
	# grip wrap at the centre
	grip = lathe([(0.02, 0), (0.026, 0.01), (0.026, 0.14), (0.02, 0.15)], segs=7, mat=1, rng=rng, jitter=0.1)
	m.add(grip.rotate("y", 90).translate(L / 2 - 0.075, 0, 0.16))
	return butt_at_origin(m), cells


@item("simple_bow_held", "weapons", surface="wood")
def simple_bow_held(rng):
	"""The bow in the hand: simple_bow's limbs and grip (same seed, so the same shape) without the string - the
	archer stance draws the string live from each tip to the nock (Code/Player/PlayerAnimation.Bow.cs).
	The string is still built so the random stream, and with it the grip wrap, match the drop model."""
	return simple_bow(np.random.default_rng(2026 + sum(map(ord, "simple_bow"))), with_string=False)


@item("bone_sword", "weapons", surface="default")
def bone_sword(rng):
	"""A curved wooden club with a row of bone fangs lashed along its leading edge (Mark 2026-11-28: a toothed
	club, not a pointed blade). The grip stays straight on the X axis for HeldModelFit; the haft bows toward +Z,
	the fang side, and ends blunt. 0.75 m overall: 10 % longer than the 0.68 m wooden club (Mark 2026-11-28). The hit path's
	tip is this length out from the hand (SwordStrikeBlade.HeldBladeUnits), so the length is the reach."""
	cells = [P.wood_handle(), P.bone(), P.bone_dirty(), P.rope(), P.leather_dark(), P.wood_end()]
	L, GRIP = 0.68 * 1.1, 0.2

	def centre(x):
		if x <= GRIP:
			return 0.0, 0.0
		s = (x - GRIP) / (L - GRIP)
		z = 0.05 * math.sin(math.pi * s) ** 1.2 - 0.025 * s
		dz = (0.05 * 1.2 * math.sin(math.pi * s) ** 0.2 * math.cos(math.pi * s) * math.pi - 0.025) / (L - GRIP)
		return z, math.atan(dz)

	def radius(x):
		# thin grip, swelling into the haft, thickest two thirds along, rounding in at the blunt end
		k = np.interp(x, [0.0, 0.03, 0.17, 0.27, 0.44, 0.61, 0.71, L], [0.02, 0.017, 0.017, 0.026, 0.035, 0.039, 0.034, 0.022])
		return float(k)

	xs = np.linspace(0, L, 22)
	path = np.array([(x, 0, centre(x)[0]) for x in xs])
	m = path_tube(rng, path, radius=1.0, segs=7, jitter=0.07, radius_fn=lambda t: radius(t * L), mat=0, cap_mat=5)
	m.scale(1, 0.8, 1)  # an oval haft: deeper across the fang edge than it is thick

	def place(part, x, lift=0.0):
		z, phi = centre(x)
		part.rotate("y", -math.degrees(phi))
		return part.translate(x - math.sin(phi) * lift, 0, z + math.cos(phi) * lift)

	# fangs: curved bone teeth sunk into the +Z edge, leaning toward the tip, biggest in the middle of the row
	n = 7
	tooth_x = np.linspace(0.315, L - 0.055, n)
	for i, x in enumerate(tooth_x):
		s = i / (n - 1)
		h = 0.052 + 0.03 * math.sin(math.pi * (0.12 + 0.8 * s)) + 0.006 * (rng.random() - 0.5)
		w = 0.038 + 0.25 * (h - 0.052)
		outline = [(-w, 0), (w * 0.75, 0), (w * 1.0, h * 0.45), (w * 1.25, h), (w * 0.2, h * 0.72), (-w * 0.7, h * 0.36)]
		th = 0.028
		tooth = prism(outline, th, mat=1, side_mat=1, rng=rng, jitter=0.004)
		tooth.rotate("x", 90).translate(0, th / 2, 0)
		pts = tooth.tris.reshape(-1, 3)
		pts[:, 1] *= 1 - 0.75 * np.clip(pts[:, 2] / h, 0, 1)   # thick root, thin point
		tooth.tris = pts.reshape(-1, 3, 3)
		tooth.mat[tooth.centroids()[:, 2] < h * 0.3] = 2        # stained where it sits in the wood
		tooth.rotate("x", (rng.random() - 0.5) * 14)
		m.add(place(tooth, x, lift=radius(x) * 0.55))

	# cord: two crossed turns around the haft in every gap between fangs
	def turn(x, tilt):
		r = radius(x)
		ring = lathe([(r * 1.02, -0.007), (r * 1.2, -0.004), (r * 1.2, 0.004), (r * 1.02, 0.007)], segs=6, mat=3, rng=rng, jitter=0.1)
		ring.scale(1, 0.84, 1).rotate("y", 90).rotate("y", tilt)
		return place(ring, x)

	gaps = [(a + b) / 2 for a, b in zip(tooth_x[:-1], tooth_x[1:])] + [tooth_x[0] - 0.04]
	for x in gaps:
		m.add(turn(x, 30))
		m.add(turn(x, -30))

	# grip: leather wrap with twine at both ends, a flared wooden knob at the butt
	grip = lathe([(0.017, 0), (0.02, 0.02), (0.018, 0.07), (0.02, 0.12), (0.018, 0.145)], segs=7, mat=4, rng=rng, jitter=0.1)
	m.add(grip.rotate("y", 90).translate(0.04, 0, 0))
	m.add(lashing(rng, 0.045, 0.017, width=0.025, mat=3, turns=3))
	m.add(lashing(rng, 0.165, 0.017, width=0.03, mat=3, turns=4))
	m.add(blob(rng, 0.029, subdiv=1, jitter=0.25, noise=0.15, scale=(0.85, 1.0, 1.25), mat=0).translate(0.022, 0, 0))
	# blunt rounded end past the last fang
	tip = blob(rng, 0.027, subdiv=1, jitter=0.2, noise=0.15, scale=(1.0, 0.8, 1.1), mat=0)
	m.add(place(tip, L - 0.022))
	lo, hi = m.bounds()
	m.translate(-lo[0], 0, 0)
	return m.scale(L / (hi[0] - lo[0]), 1, 1), cells   # exactly L from butt to tip

# ---------------------------------------------------------------- Clover Hills weapon set (2026-12-02)
# The first-biome weapon of each melee class beside the wooden club (oneHanded) and the flint spear (spear).

@item("wooden_stake", "weapons", surface="wood")
def wooden_stake(rng):
	"""The first dagger: a short whittled stake, fibre-wrapped grip, the cut point left pale. 0.34 m."""
	cells = [P.wood_handle(), P.rope(), P.wood_pale(), P.wood_end()]
	grip = lathe([(0.015, 0.0), (0.017, 0.03), (0.016, 0.1), (0.021, 0.14), (0.022, 0.19)], segs=7, mat=0, rng=rng, jitter=0.1,
				 cap_mat=3, closed_top=False)
	m = grip.rotate("y", 90)
	# the whittled point: fewer sides, flat cuts, running off centre a little like a hand-carved one
	point = lathe([(0.022, 0.19), (0.019, 0.24), (0.012, 0.3), (0.002, 0.34)], segs=5, mat=2, rng=rng, jitter=0.16,
				  closed_bottom=False)
	m.add(point.rotate("y", 90))
	m.add(lashing(rng, 0.035, 0.016, width=0.075, mat=1, turns=7))
	return butt_at_origin(m), cells


@item("wooden_greatclub_v2", "weapons", surface="wood")
def wooden_greatclub_v2(rng):
	"""The first two-hander as a fighting staff (Mark 2026-12-02: the v1 club read as a stretched wooden club; "it should
	look like a bo staff almost"). One straight pole, near the same thickness end to end and a touch heavier at the far
	end, two cloth-and-rope grips for the hands and bound ends. 1.45 m, the v1 length, so every reach and arc is unchanged."""
	cells = [P.wood_handle(), P.rope(), P.bark_dark(), P.wood_end(), P.leather()]
	prof = [(0.017, 0.0), (0.021, 0.02), (0.0205, 0.3), (0.0195, 0.62), (0.0205, 0.9), (0.0225, 1.2), (0.024, 1.4),
			(0.022, 1.435), (0.016, 1.45)]
	m = lathe(prof, segs=8, mat=0, rng=rng, jitter=0.06, cap_mat=3)
	m.rotate("y", 90)
	m.scale(1, 0.9, 1)   # a little oval, so HeldModelFit finds an edge
	# the two grips: right hand near the butt, left hand a forearm up - leather under a rope winding
	for x in (0.03, 0.4):
		m.add(lashing(rng, x, 0.0205, width=0.19, mat=4, turns=6))
		m.add(lashing(rng, x + 0.015, 0.0225, width=0.03, mat=1, turns=3))
		m.add(lashing(rng, x + 0.145, 0.0225, width=0.03, mat=1, turns=3))
	# bound ends: a dark band and a rope winding keep the pole from splitting
	m.add(lashing(rng, 1.3, 0.0235, width=0.09, mat=2, turns=5))
	m.add(lashing(rng, 1.285, 0.025, width=0.022, mat=1, turns=3))
	m.add(lashing(rng, 1.385, 0.025, width=0.022, mat=1, turns=3))
	m.add(lashing(rng, 0.78, 0.0205, width=0.05, mat=2, turns=4))
	return butt_at_origin(m), cells


@item("hand_wrap_held", "weapons", surface="default")
def hand_wrap_held(rng):
	"""Hand Wraps as they sit in the fist (the item on the ground is armor/hand_wraps, the roll): a wrapped grip
	bar, a leather band over the knuckles and four wooden studs on it. 0.12 m along the grip, studs toward +Z."""
	cells = [P.leather(), P.leather_dark(), P.wood_pale(), P.rope()]
	L, H = 0.12, 0.05
	m = handle(rng, L, 0.013, mat=3, segs=6, rings=3, wobble=0.04)
	# the band: up from the butt end, across the knuckles, down to the other end
	pts = [(0.006, 0, 0.0), (0.0, 0, H * 0.6), (0.012, 0, H), (L - 0.012, 0, H), (L, 0, H * 0.6), (L - 0.006, 0, 0.0)]
	band = path_tube(rng, np.array(pts), radius=0.012, segs=5, jitter=0.1, mat=0, cap_mat=1)
	band.scale(1, 1.9, 1)   # a flat strap, wide across the back of the hand
	m.add(band)
	for i in range(4):
		x = 0.021 + i * (L - 0.042) / 3
		stud = blob(rng, 0.0105, subdiv=0, jitter=0.35, noise=0.2, scale=(1.0, 1.0, 1.25), mat=2)
		m.add(stud.translate(x, 0, H + 0.011))
	# wrap ends wound round the bar
	m.add(lashing(rng, 0.03, 0.013, width=0.06, mat=1, turns=5))
	return butt_at_origin(m), cells


# arrows: itemgen/items_arrows.py (the eight arrow types, 2026-11-30)
