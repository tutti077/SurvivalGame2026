"""Bone sword round 11: built toward Mark's concept picture (2026-12-04) - a heavy curved bone sabre:
two-lobed knuckle pommel, leather-wrapped grip, a second knuckle where the blade starts with leather straps
crossed over it, a deep blade sweeping back to the tip, and a ragged row of big and small teeth carved along
the outer edge. Warm cream bone. Blade + knuckle guard are one skin; grip + pommel are one skin.
Run: python Tools/item_models/bone_sword_round11.py [--viewer]   Nothing is written to Assets."""
import math, os, sys
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from itemgen import preview, texture, palette as P  # noqa: E402
from itemgen.mesh import Mesh  # noqa: E402
import bone_sword_round5 as r5  # noqa: E402
import bone_sword_round7 as r7  # noqa: E402
import bone_sword_round9 as r9  # noqa: E402
import bone_sword_round10 as r10  # noqa: E402
from bone_sword_round7 import fang, ip, TOOTH, BODY, SPLIT  # noqa: E402
from bone_sword_round5 import L, PPM, skin, unit  # noqa: E402

LEATHER = 11
STRIP = 12   # the atlas's whole bottom row (256 x 64 px): the bone, pommel to tip, as ONE unbroken painting
K = 1.1   # pommel swell, against round 9's
S = lambda x: float(np.clip((x - SPLIT) / (L - SPLIT), 0, 1))
# One steady taper from the knuckle to the tip (Mark 2026-12-04: it pinched after the knuckle and swelled again
# mid-blade, so it read as two thicknesses).
# Depth: the blade is the same bone as the handle, so it is only about half again as deep as the grip, and the
# knuckle a little more (Mark 2026-12-04: "that's not how bones work"). One steady taper, then a rounded nose.
# HOUSE RULE (Mark 2026-12-04): there is no stabbing in the game, so no weapon ends in a point except spears and
# daggers. The blade keeps most of its depth to the end and rounds off like the end of a machete.
RZ = ip([(SPLIT, .0185), (.215, .027), (.245, .030), (.31, .0275), (.45, .0255), (.58, .0238), (L - .06, .0228), (L - .032, .0218),
		 (L - .018, .0192), (L - .009, .0152), (L - .003, .0094), (L, .0040)])
RY = ip([(SPLIT, .017), (.215, .024), (.245, .023), (.30, .0110), (.45, .0098), (.62, .0084), (L - .03, .0064), (L - .006, .0052), (L, .0028)])
# How much the blade thins toward its toothed edge. Low on purpose: the blade must be thicker than the teeth set in it
# (Mark 2026-12-04: "Sword is thinner than the spikes we've embedded in it. Flip that").
K_WEDGE = 0.15
EDGE_HALF = lambda x: 0.96 * RY(x) * YC(math.pi / 4) * (1 - 0.707 * K_WEDGE * float(np.clip((x - .27) / .05, 0, 1)))   # half-thickness where the roots sit
# The blade sweeps back toward the tip; over the last 7 cm the toothed edge rolls over to meet the back, so it ends in
# a rounded scimitar nose - neither a stabbing point nor a square cut.
CZ = lambda x: 0.012 * math.sin(math.pi * S(x)) - 0.095 * S(x) ** 2.2
# Two bodies for the far half. "blade": the deep flat blade. "shaft": a plain round bone, one thickness from the knuckle
# to a rounded end, like a rib or a stick (Mark 2026-12-05, after Last Oasis: "a stick throughout the whole weapon and
# the top was just the last set of teeth").
RZ_BLADE, RY_BLADE = RZ, RY
# As deep as a stick (33 mm) but flattened to about half that thickness, with flat sides, so the teeth fill it from
# face to face (Mark 2026-12-05: "flatten it a little more so there's no room on either side of the spikes").
RZ_SHAFT = ip([(SPLIT, .0185), (.215, .027), (.245, .030), (.30, .0185), (.34, .0170), (L - .014, .0160), (L - .006, .0128), (L, .0070)])
RY_SHAFT = ip([(SPLIT, .017), (.215, .024), (.245, .023), (.30, .0125), (.34, .0090), (L - .014, .0084), (L - .006, .0070), (L, .0042)])
TOOTH_FILL = 0.68   # tooth thickness as a share of the body where it stands: 0.68 on the blade, 1.0 (flush) on the shaft
SHAPE = "blade"


def set_shape(kind):
	global RZ, RY, K_WEDGE, SHAPE, TOOTH_FILL
	SHAPE = kind
	RZ, RY, K_WEDGE, TOOTH_FILL = (RZ_SHAFT, RY_SHAFT, 0.0, 1.0) if kind == "shaft" else (RZ_BLADE, RY_BLADE, 0.15, 0.68)


def YC(t):
	"""Across-the-thickness shape of the 8-sided section: round for the blade, squarer (flatter faces) for the shaft."""
	c = math.cos(t)
	return math.copysign(abs(c) ** 0.5, c) if SHAPE == "shaft" else c


GRZ = lambda x: 0.0165 + (r9.RZ(x) - 0.0165) * K
GRY = lambda x: 0.01485 + (r9.RY(x) - 0.01485) * K


def blade(saw=None):
	"""saw: [(x, height)] corner points of a tooth profile cut into the edge itself; None for a plain edge."""
	segs = 8
	th = [math.pi / 2 + 2 * math.pi * j / segs for j in range(segs + 1)]
	xs = np.unique(np.concatenate([[SPLIT, .202, .215, .23, .245, .26, .275, .292, .31], np.linspace(.345, L - .06, 11), [L - .032, L - .018, L - .009, L - .003, L],
								   [SPLIT + (L - SPLIT) / 3, SPLIT + 2 * (L - SPLIT) / 3]]))
	if saw:
		lo, hi = saw[0][0], saw[-1][0]
		xs = np.unique(np.concatenate([[x for x in xs if x < lo - 0.004 or x > hi + 0.004 or abs((S(x) * 3) % 1) < 1e-6], [p[0] for p in saw]]))
		saw_h = lambda x: float(np.interp(x, [p[0] for p in saw], [p[1] for p in saw], left=0, right=0))
	global BLADE_XS
	BLADE_XS = [float(x) for x in xs]
	rows = []
	for i, x in enumerate(xs):
		wedge = float(np.clip((x - .27) / .05, 0, 1))       # past the knuckle: thick spine, thin toothed edge
		k = 1.0   # no ring-to-ring size wobble: it showed as steps in the blade
		rows.append([(x, RY(x) * YC(t) * (1 - K_WEDGE * wedge * max(0.0, math.sin(t))) * k, CZ(x) + RZ(x) * math.sin(t) ) for t in th])
	g = np.array(rows, float)
	if saw:   # lift the edge's own ridge into teeth: one surface, nothing set into it
		for i, x in enumerate(xs):
			g[i, 0, 2] += saw_h(x); g[i, segs, 2] += saw_h(x)
			g[i, 1, 2] += 0.22 * saw_h(x); g[i, segs - 1, 2] += 0.22 * saw_h(x)
	centres = np.array([(x, 0, CZ(x)) for x in xs])
	U = lambda i: 62 + S(xs[i]) * 141   # follows on from the grip's 2..62, so colour runs unbroken from pommel to tip
	V = lambda j: 2 + j / segs * 51
	return r10.skin_g(g, centres, STRIP, lambda i, j: [(U(i), V(j)), (U(i), V(j + 1)), (U(i + 1), V(j + 1)), (U(i + 1), V(j))])


def wrap():
	"""Leather wound round the grip: ONE smooth sleeve lying on the bone. The turns of the strip are painted on as a
	spiral seam, not modelled - stepped turns looked "staggered and layered" (Mark 2026-12-05)."""
	x0, p, n = 0.060, 0.0208, 6
	th = [math.pi / 2 + 2 * math.pi * j / 12 for j in range(13)]
	xs = list(np.linspace(x0, x0 + n * p, 6))
	lift = 0.0026
	g = np.array([[(x, (GRY(x) + lift) * math.cos(a), (GRZ(x) + lift) * math.sin(a)) for a in th] for x in xs], float)
	centres = np.array([(x, 0, 0) for x in xs])
	U = lambda i: 2 + (xs[i] - x0) * PPM
	V = lambda j: 2 + j / 12 * 36
	return r10.skin_g(g, centres, LEATHER, lambda i, j: [(U(i), V(j)), (U(i), V(j + 1)), (U(i + 1), V(j + 1)), (U(i + 1), V(j))])


BLADE_XS = []


def surf(x, a):
	"""The point on the blade's ACTUAL skin at length x, angle a, and the outward direction there. Exact to the mesh
	blade() builds: between two of its rings the skin is straight, and round each ring it is 8 flat facets - so leather
	laid with this sits on the bone everywhere, with no gap to see into where the knuckle swells (Mark 2026-12-05)."""
	def ring(xr):
		wedge = float(np.clip((xr - .27) / .05, 0, 1))
		v = lambda t: np.array([xr, RY(xr) * YC(t) * (1 - K_WEDGE * wedge * max(0.0, math.sin(t))), CZ(xr) + RZ(xr) * math.sin(t)])
		seg = 2 * math.pi / 8
		q = ((a - math.pi / 2) % (2 * math.pi)) / seg
		k = math.floor(q)
		return v(math.pi / 2 + k * seg) * (1 - (q - k)) + v(math.pi / 2 + (k + 1) * seg) * (q - k)
	xs = BLADE_XS
	x = min(max(x, xs[0]), xs[-1])
	i = max(0, min(len(xs) - 2, int(np.searchsorted(xs, x, side="right")) - 1))
	f = (x - xs[i]) / max(xs[i + 1] - xs[i], 1e-9)
	pt = ring(xs[i]) * (1 - f) + ring(xs[i + 1]) * f
	wedge = float(np.clip((x - .27) / .05, 0, 1))
	ry_e = max(RY(x) * (1 - K_WEDGE * wedge * max(0.0, math.sin(a))), 1e-4)
	return pt, unit(np.array([0, math.cos(a) / ry_e, math.sin(a) / RZ(x)]))


def ribbon(samples, closed=False, wx=0.0088):
	"""A leather strap lying on the blade: a top face and two edges that run down to the bone, no underside (pressed
	against the weapon, never seen). samples: [(x, angle, height of the top face)].
	Each cross-cut of the strap runs ALONG the blade (x - wx .. x + wx at one angle), and the cuts sit on the blade's
	facet corners and facet middles. So every panel of the strap lies flat on one flat facet and the strap folds only
	where the bone itself has an edge: flat rectangles, not twisted quads that shade as triangles (Mark 2026-12-04)."""
	n = len(samples)
	rows = []
	for x, a, h in samples:
		(pa, ua), (pb, ub) = surf(x - wx, a), surf(x + wx, a)
		rows.append([pa + ua * 0.0002, pa + ua * h, pb + ub * h, pb + ub * 0.0002, (pa + pb) / 2 - (ua + ub) * 0.005])
	vrow = [46, 49, 59, 62]
	tris, uvs, run = [], [], 0.0
	for i in range(n if closed else n - 1):
		i2 = (i + 1) % n
		step = float(np.linalg.norm((rows[i2][1] + rows[i2][2]) / 2 - (rows[i][1] + rows[i][2]) / 2)) * PPM
		u0 = 3 + run % 24
		u1 = u0 + step
		run += step
		inside = (rows[i][4] + rows[i2][4]) / 2
		for k in range(3):
			q = [rows[i][k], rows[i][k + 1], rows[i2][k + 1], rows[i2][k]]
			uv = [(u0, vrow[k]), (u0, vrow[k + 1]), (u1, vrow[k + 1]), (u1, vrow[k])]
			out = (q[0] + q[1] + q[2] + q[3]) / 4 - inside
			for idx in ((0, 1, 2), (0, 2, 3)):
				tri, tuv = [q[m] for m in idx], [uv[m] for m in idx]
				if np.dot(np.cross(tri[1] - tri[0], tri[2] - tri[0]), out) < 0:
					tri, tuv = [tri[0], tri[2], tri[1]], [tuv[0], tuv[2], tuv[1]]
				tris.append(tri); uvs.append(tuv)
	if not closed:   # every strap ends in a cut face, so no one can look down the inside of it (Mark 2026-12-05)
		for end, nxt in ((0, 1), (n - 1, n - 2)):
			q = rows[end][:4]
			out = (q[1] + q[2]) / 2 - (rows[nxt][1] + rows[nxt][2]) / 2
			uv = [(10, 54)] * 4   # one flat leather tone: a cut face, not a striped opening
			for idx in ((0, 1, 2), (0, 2, 3)):
				tri, tuv = [q[m] for m in idx], [uv[m] for m in idx]
				if np.dot(np.cross(tri[1] - tri[0], tri[2] - tri[0]), out) < 0:
					tri, tuv = [tri[0], tri[2], tri[1]], [tuv[0], tuv[2], tuv[1]]
				tris.append(tri); uvs.append(tuv)
	return Mesh(np.array(tris), np.full(len(tris), LEATHER)), np.array(uvs, float)


STEP = math.pi / 8    # a cut at every facet corner and facet middle of the 8-sided blade
# The binding covers only the knuckle now and stops short of the blade, leaving more bone bare (Mark 2026-12-05).
XA, XB_, A0, TURNS, TOP, OVER = 0.199, 0.256, math.pi / 2 + 3 * STEP, 1.0, 0.0030, 0.0034


def straps():
	"""A rough binding, tied by hand on a basic weapon (Mark 2026-12-05: "not so perfect ... somewhat fucky"):
	two straps of different widths wound opposite ways, neither evenly pitched; two bands that sit crooked; and one
	strap's end left sticking out past the far band. Still no clipping: the straps start half a turn apart, cross
	twice, the second rides over the first each time, and their ends start under a band."""
	bump = lambda d, wdt: OVER * math.exp(-(d / wdt) ** 2)
	n = int(round(TURNS * 2 * math.pi / STEP))
	parts = []
	for which, (start, sign, wx, wob, ph, tail) in enumerate(((A0, 1, 0.0088, 0.10, 0.6, 3), (A0 + math.pi, -1, 0.0062, 0.13, 2.4, 0))):
		smp = []
		for k in range(n + 1 + tail):
			u = k / n
			h = TOP + (sum(bump(u - c, 0.06) for c in (1 / 4, 3 / 4)) if which else 0.0)
			x = XA + (XB_ - XA) * (u + wob * math.sin(2 * math.pi * u * 0.9 + ph) * min(1.0, 4 * u * max(1.2 - u, 0)))   # drifts off an even pitch, back on line at the bands
			smp.append((x, start + sign * k * STEP, h))
		parts.append(ribbon(smp, wx=wx))
	for x, wx, skew, ph in ((XA, 0.0092, 0.0045, 0.3), (XB_, 0.0068, 0.0060, 2.0)):   # the bands: one wide, one narrow, both crooked
		smp = []
		for k in range(16):
			a = math.pi / 2 + k * STEP
			d = min(abs((a - e + math.pi) % (2 * math.pi) - math.pi) for e in (A0, A0 + math.pi))
			smp.append((x + skew * math.sin(a + ph), a, TOP + bump(d, 0.42)))
		parts.append(ribbon(smp, closed=True, wx=wx))
	return parts


TEETH = []
TOOTH_X = []   # where each tooth stands along the blade, for painting its socket


def bone_grip():
	m, uv = r10.grip_and_pommel(K)
	m.mat[:] = STRIP   # same pixel coordinates, read from the strip instead of the small bone cell
	return m, uv


def _hits(A, B):
	"""True when any edge of mesh A passes through a triangle of mesh B."""
	e0 = np.concatenate([A[:, [0, 1]], A[:, [1, 2]], A[:, [2, 0]]])
	o, d = e0[:, 0][:, None, :], (e0[:, 1] - e0[:, 0])[:, None, :]
	v0, e1, e2 = B[None, :, 0], (B[:, 1] - B[:, 0])[None], (B[:, 2] - B[:, 0])[None]
	pv = np.cross(d, e2)
	det = (e1 * pv).sum(-1)
	ok = np.abs(det) > 1e-14
	inv = np.where(ok, 1.0 / np.where(ok, det, 1), 0)
	tv = o - v0
	u = (tv * pv).sum(-1) * inv
	qv = np.cross(tv, e1)
	v = (d * qv).sum(-1) * inv
	t = (e2 * qv).sum(-1) * inv
	e = 1e-6
	return bool((ok & (u > e) & (v > e) & (u + v < 1 - e) & (t > e) & (t < 1 - e)).any())


def touching(a, b):
	return _hits(a, b) or _hits(b, a)


def teeth_clear():
	"""Count pairs of neighbouring teeth whose surfaces cross."""
	return sum(1 for a, b in zip(TEETH[:-1], TEETH[1:]) if touching(a, b))


def sword(rng, mode="flakes", shape="blade", big_last=False):
	"""mode: 'tri' separate equilateral teeth (earlier round), 'serrated' teeth cut out of the blade's own edge,
	'flakes' flat bone blades set edge-on in a row like a macuahuitl - a cutting edge, for a slashing weapon."""
	set_shape(shape)
	TEETH.clear(); TOOTH_X.clear()
	if mode == "serrated":
		saw, x = [], 0.335
		while x < L - 0.075:
			ln = 0.024 + 0.012 * rng.random()
			saw += [(x, 0.0), (x + ln * (0.55 + 0.2 * rng.random()), 0.015 + 0.008 * rng.random())]   # each tooth peaks past its middle: raked to the tip
			x += ln
		saw.append((x, 0.0))
		return [bone_grip(), blade(saw), wrap()] + straps()
	parts = [bone_grip(), blade(), wrap()]
	parts += straps()
	if mode == "flakes":
		topf = lambda x: CZ(x) + RZ(x)
		x, w_prev = 0.338, 0.0
		while True:
			w0 = 0.0135 + 0.0065 * rng.random()
			x += (w_prev + w0 + 0.0008 + 0.0022 * rng.random()) if TEETH else 0
			if x > L - 0.05:
				break
			h = 0.016 + 0.009 * rng.random()
			skew, taper, tk = (rng.random() - 0.5) * 0.3, 0.06 + 0.2 * rng.random(), max(TOOTH_FILL * EDGE_HALF(x), 0.0018)
			r2 = math.sqrt(2)   # 4 sides at 45 degrees = a rectangular section: flat faces, square ends
			rings = [((skew * h * q, 0, h * q), (w0 * (1 - taper * q) * r2, 0, 0), (0, tk * b * r2, 0)) for q, b in ((0, 1.0), (0.65, 0.75), (1.0, 0.10))]
			qs = [0, 0.65, 1.0]
			U = lambda i: 2 + qs[i] * h * PPM
			V = lambda j: 2 + j * 9.0
			t, uv = skin(rings, 4, TOOTH, lambda i, j: [(U(i), V(j)), (U(i), V(j + 1)), (U(i + 1), V(j + 1)), (U(i + 1), V(j))], (22, 50), phase=math.pi / 4)
			t.rotate("y", (rng.random() - 0.5) * 6 - math.degrees(math.atan((topf(x + .01) - topf(x - .01)) / .02)))
			t.translate(x, 0, topf(x) - 0.28 * RZ(x) - 0.004)
			for attempt in range(40):
				if not TEETH or not touching(TEETH[-1], t.tris):
					break
				t.translate(0.0006, 0, 0); x += 0.0006
			TEETH.append(t.tris.copy()); TOOTH_X.append(x)
			parts.append((t, uv))
			w_prev = w0
		return parts
	# teeth: broad saw-tooth triangles, not slim fangs (Mark 2026-12-04: "closer to triangles than teeth"). Each is a
	# triangle about as wide as it is tall whose point is thrown forward toward the tip, so the leading edge stands
	# nearly square to the blade and the back is a long slope - laid back, nothing to snap off. Sizes within ~15 % of
	# each other; roots either butt up against the next tooth or leave a small gap, never an even spacing; a tooth
	# that would touch the one before it is eased along, and teeth_clear() proves the finished row.
	top = lambda x: CZ(x) + RZ(x)

	def tri(h, w0, t0, lean):
		variant = len(TEETH) % 3   # three different paintings in the tooth cell, so neighbouring teeth do not match
		# Chunky to the very end (Mark 2026-12-04: "too skinny at the points", after the Last Oasis bonespike's teeth):
		# the wedge keeps a fifth of its width and over half its thickness at the top and ends in a small blunt face,
		# with one last short bevel so the end is not a square cut.
		# Equilateral in outline (Mark 2026-12-04: "Equilateral triangles. Try that"): straight sides running to a point
		# over the middle of the root. Still a thick wedge of bone, so the point is sharp side-on but not thin edge-on.
		ss = [0, .4, .8, 1.0]
		wd = [1.0, 0.6, 0.2, 0.03]
		tk = [1.0, 0.85, 0.65, 0.45]
		rings = [((lean * h * q, 0, h * q), (w0 * a, 0, 0), (0, t0 * b, 0)) for q, a, b in zip(ss, wd, tk)]
		U = lambda i: 2 + variant * 20 + ss[i] * h * PPM
		V = lambda j: 2 + j * 6.0
		return skin(rings, 6, TOOTH, lambda i, j: [(U(i), V(j)), (U(i), V(j + 1)), (U(i + 1), V(j + 1)), (U(i + 1), V(j))], (22, 50))

	def tooth(x, w0):
		if mode == "right":
			# Right-angle teeth (Mark 2026-12-05, after the Last Oasis bonespike): one face stands square to the blade on
			# the tip side, the other is a long slope back toward the hilt, and the root is sunk deep so only a small sharp
			# corner stands out of the bone - that corner is what hits. All lean the same way, like a ripsaw.
			h = w0 * (1.8 + 0.3 * rng.random())   # tall, because about a third of it is buried
			t, uv = tri(h, w0, max(TOOTH_FILL * EDGE_HALF(x), 0.0018), w0 / h)
		else:
			h = math.sqrt(3) * w0   # equilateral: height = root width x 0.866
			t, uv = tri(h, w0, max(TOOTH_FILL * EDGE_HALF(x), 0.0018), 0.0)   # always thinner than the blade around it
		t.rotate("z", (rng.random() - 0.5) * 8).rotate("x", (rng.random() - 0.5) * 6)
		# right-angle teeth are swung a further 20-26 degrees toward the tip, so the square face overhangs forward (Mark 2026-12-05)
		t.rotate("y", (20 + 6 * rng.random() if mode == "right" else (rng.random() - 0.5) * 8) - math.degrees(math.atan((top(x + .01) - top(x - .01)) / .02)))
		return t.translate(x, 0, top(x) - 0.28 * RZ(x) - (0.007 if mode == "right" else 0.004)), uv

	x, end, w_prev = 0.345, L - (0.030 if shape == "shaft" else 0.045), 0.0
	while True:
		w0 = (0.0200 if mode == "right" else 0.0180) * (0.86 + 0.28 * rng.random())
		if big_last and x + w_prev + 2.6 * w0 > end:   # nothing more would fit after this one: make it the big end tooth
			w0 *= 1.5
		x += w_prev + w0 + ((0.0003 + 0.0012 * rng.random()) if rng.random() < 0.75 else (0.003 + 0.004 * rng.random())) if TEETH else 0
		if x > end:
			break
		for attempt in range(40):
			t, uv = tooth(x, w0)
			if not TEETH or not touching(TEETH[-1], t.tris):
				break
			x += 0.0006
		TEETH.append(t.tris.copy()); TOOTH_X.append(x)
		parts.append((t, uv))
		w_prev = w0
	return parts


def paint(img, rng):
	a = np.asarray(r7.paint(img, rng)).copy()

	def cell(mat):
		r, c = divmod(mat, texture.GRID)
		return a[r * 64:(r + 1) * 64, c * 64:(c + 1) * 64]

	def rows(w, tones, crack, n_cracks, p=0.3):
		t = 1
		for y in range(64):
			if rng.random() < p:
				t = int(np.clip(t + rng.choice([-1, 1]), 0, len(tones) - 1))
			w[y, :] = tones[t]
		for y in rng.choice(np.arange(3, 60), n_cracks, replace=False):
			x0 = int(rng.integers(0, 34)); w[y, x0:x0 + int(rng.integers(10, 26))] = crack
	# warm cream bone, as in the concept
	rows(cell(BODY), [(240, 222, 190), (233, 213, 180), (226, 204, 170), (217, 194, 160)], (180, 142, 104), 7)
	# teeth: warm shadow where they leave the blade, paling to the point
	b = cell(TOOTH)
	ramp = [(0, (204, 156, 110)), (3, (220, 182, 138)), (7, (236, 214, 180)), (14, (243, 228, 200)), (63, (246, 234, 210))]
	xs = np.arange(64)
	col = np.round(np.stack([np.interp(xs, [p for p, _ in ramp], [v[k] for _, v in ramp]) for k in range(3)], 1) / 6) * 6
	b[:] = col[None, :, :]
	# leather: rows 0-41 the grip wrap (a dark lap line each turn), rows 42-63 plain for the straps
	l = cell(LEATHER)
	rows(l, [(166, 104, 66), (157, 97, 61), (148, 90, 56)], (126, 76, 48), 0, p=0.4)   # no stray dashes on the leather
	for t in range(7):
		x = int(round(2 + t * 0.0208 * 256))
		if x < 63:
			l[:42, x] = (104, 60, 38)
			l[:42, x + 1] = (182, 118, 76)
	# The bone itself (Mark 2026-12-05: "seems very flat ... show some coloration"). One painting, pommel (left) to tip
	# (right), wrapped once round the bone (top and bottom rows = the toothed edge, middle rows = the back):
	#  - handled, leather-stained ochre at the pommel and the knuckle, fading out along the blade
	#  - sun-bleached toward the tip
	#  - a darker seam along the toothed edge where the teeth are set, and a faint shadow down the back
	#  - broad soft mottling, a few long grain lines, a handful of cracks, pores at the two joint ends
	# Big soft shapes and a few deliberate marks - no per-pixel noise, nothing that repeats.
	st = a[192:256, 0:256].astype(float)
	u, v = np.meshgrid(np.arange(256.0), np.arange(64.0))
	cream, ochre, pale = np.array([238, 222, 192.0]), np.array([200, 160, 108.0]), np.array([247, 238, 218.0])
	joint = 0.85 * np.exp(-((u - 72) / 30) ** 2) + 0.75 * np.exp(-((u - 8) / 20) ** 2)
	d_edge = np.clip(np.minimum(v - 2, 53 - v), 0, None)
	edge = 0.85 * np.exp(-(d_edge / 6.0) ** 2) * np.clip((u - 88) / 16, 0, 1)
	back = 0.22 * np.exp(-((v - 27.5) / 10) ** 2) + 0.12 * np.exp(-((v - 14) / 8) ** 2) * np.clip(np.sin(u / 23.0), 0, 1)   # wide and faint: no band with an edge
	coarse = rng.random((6, 20)) * 2 - 1
	yi, xi = v / 64 * 5, u / 256 * 19
	y0, x0 = np.clip(yi.astype(int), 0, 4), np.clip(xi.astype(int), 0, 18)
	fy, fx = yi - y0, xi - x0
	mott = (coarse[y0, x0] * (1 - fy) * (1 - fx) + coarse[y0 + 1, x0] * fy * (1 - fx) + coarse[y0, x0 + 1] * (1 - fy) * fx + coarse[y0 + 1, x0 + 1] * fy * fx)
	t = np.clip(joint + edge + back + 0.34 * mott, 0, 1)[..., None]
	bleach = (np.clip((u - 150) / 60, 0, 1) * 0.5)[..., None]
	col = cream * (1 - t) + ochre * t
	col = col * (1 - bleach * (1 - t)) + pale * bleach * (1 - t)
	for _ in range(4):                                                # cracks: thin, dark, each its own length and drift
		x, y, ln, drift = int(rng.integers(86, 185)), float(rng.integers(6, 49)), int(rng.integers(12, 38)), (rng.random() - 0.5) * 0.25
		for k in range(ln):
			col[int(round(y + drift * k)) % 64, min(x + k, 255)] = (176, 136, 96)
	pores = (rng.random((64, 256)) < 0.07) & (joint > 0.35)
	col[pores] -= 34
	# Smudge it (Mark 2026-12-05: a dark line "in the middle of nowhere ... add some blur ... smudge out that line"):
	# no hard-edged mark anywhere on the bone. The whole strip is blurred twice with a 5-pixel kernel, wrapping round
	# the bone, so cracks become soft smears and every stain fades out; tones step by 2, not 5, so a gradient does not
	# draw contour lines of its own.
	ker = np.array([1, 4, 6, 4, 1.0]) / 16
	for _ in range(2):
		col = sum(w * np.roll(col, k - 2, axis=0) for k, w in enumerate(ker))
		pad = np.pad(col, ((0, 0), (2, 2), (0, 0)), mode="edge")
		col = sum(w * pad[:, k:k + 256] for k, w in enumerate(ker))
	# --- Detail, drawn crisp on top of the soft colour (Mark 2026-12-05: "You have so many pixels there, use em all!").
	# Every mark has a reason to be where it is: grain follows the bone, grime gathers at the teeth and the leather,
	# cracks start at a socket or a joint, pores sit on the joint ends, scratches cross the flat of the blade.
	U_of = lambda x: 62 + S(x) * 141

	def dab(y, x, d):
		if 0 <= x < 256:
			col[int(y) % 64, int(x)] += d
	# 1. fibrous grain: hundreds of short lengthwise strokes a tone or two off, longer and calmer on the blade
	for _ in range(520):
		x0, y, ln = int(rng.integers(0, 252)), int(rng.integers(0, 64)), int(rng.integers(3, 16))
		col[y, x0:x0 + ln] += rng.choice([-7, -5, -4, 4, 5, 7])
	# 2. spongy pores on the two joint ends: a dark pit with a lit lip below-right
	for y, x in zip(*np.where((rng.random((64, 256)) < 0.11) & (joint > 0.30) & (mott > -0.1))):   # in patches, not an even sprinkle
		dab(y, x, -36); dab(y + 1, x + 1, 12)
	# 3. a grimy socket round every tooth, on both sides of the toothed edge
	for tx_ in TOOTH_X:
		uc = U_of(tx_)
		for du in range(-6, 7):
			for dv in range(0, 6):
				f = max(0.0, 1 - (du / 6.5) ** 2 - (dv / 5.5) ** 2)
				dab(2 + dv, uc + du, -46 * f); dab(53 - dv, uc + du, -46 * f)
	# 4. dirt packed against the edges of the two leather bands
	for xb in (XA - 0.0095, XA + 0.0095, XB_ - 0.0095, XB_ + 0.0095):
		ub = int(round(U_of(xb)))
		for k, d in ((0, -34), (1, -20), (2, -9)):
			col[:, min(max(ub + (k if xb > (XA + XB_) / 2 or xb > XA else -k), 0), 255)] += d
	# 5. cracks: hairlines with a lit lower lip, each starting at a tooth socket or a joint, wandering along the bone
	starts = [(U_of(x), 6.0) for x in TOOTH_X[1::3]] + [(U_of(x), 49.0) for x in TOOTH_X[2::4]] + [(96.0, 30.0), (20.0, 22.0)]
	for cx, cy in starts:
		ln, step = int(rng.integers(10, 30)), (1 if cy < 27 else -1) * (0.25 + 0.35 * rng.random())
		for k in range(ln):
			cy += step + (rng.random() - 0.5) * 0.9
			fade = 1 - k / ln
			dab(cy, cx + k, -62 * fade); dab(cy + 1, cx + k, 16 * fade)
			if k == ln // 2 and rng.random() < 0.6:   # a short branch
				by = cy
				for j in range(int(rng.integers(4, 9))):
					by -= step * 1.6
					dab(by, cx + k + j, -44); dab(by + 1, cx + k + j, 10)
	# 6. use scratches: thin pale diagonals across the flat of the blade
	for _ in range(16):
		x0, y, ln, sl = int(rng.integers(100, 198)), float(rng.integers(10, 46)), int(rng.integers(4, 12)), rng.choice([-1, 1]) * (0.4 + 0.5 * rng.random())
		for k in range(ln):
			dab(y + sl * k, x0 + k, 15)
	a[192:256, 0:256] = np.clip(np.round(col / 3) * 3, 0, 255).astype(np.uint8)
	# --- Teeth (Mark 2026-12-05: "put that same effort into the rope and teeth"). Three paintings, 20 px apart, each
	# read root (left) to point (right), wrapped once round the tooth (rows 2, 20, 38 are its two sharp edges):
	# grime where it leaves the blade, yellowed lower half, pale point, worn-bright edges, striations, a crack, chips.
	tc = a[128:192, 0:64].astype(float)
	ramp = [(0, (168, 118, 78)), (3, (190, 144, 98)), (5, (216, 182, 138)), (7, (232, 212, 178)), (10, (243, 232, 210)), (13, (249, 243, 228)), (19, (250, 245, 232))]   # the first 3 px are buried: the colour change happens where it shows
	xs = np.arange(20.0)
	base = np.stack([np.interp(xs, [q for q, _ in ramp], [c[k] for _, c in ramp]) for k in range(3)], 1)
	for k in range(3):
		blk = np.repeat(base[None], 64, axis=0)
		blk += (10 * np.sin(np.arange(64) / (5.0 + k) + k * 2.1))[:, None, None] * np.array([0.6, 0.8, 1.0]) * 0.5   # slow warm/cool drift round the tooth
		for _ in range(34):                                   # striations along the tooth
			x0, y, ln = int(rng.integers(2, 14)), int(rng.integers(0, 64)), int(rng.integers(3, 9))
			blk[y, x0:x0 + ln] += rng.choice([-9, -6, 6, 9])
		for row in (2, 20, 38):                                # the sharp edges are rubbed bright, brighter toward the point
			blk[row - 1:row + 2, 3:] += 7
			blk[row, 5:] += 9
		cy = float(rng.integers(6, 34))                        # one crack running up from the root
		for q in range(int(rng.integers(5, 11))):
			cy += (rng.random() - 0.5) * 1.2
			blk[int(cy) % 64, 1 + q] -= 55 * (1 - q / 12); blk[(int(cy) + 1) % 64, 1 + q] += 10
		for _ in range(3):                                     # chips: a dark nick with a lit lip
			y, x = int(rng.integers(0, 63)), int(rng.integers(6, 14))
			blk[y, x] -= 40; blk[y + 1, x] += 12
		tc[:, k * 20:k * 20 + 20] = blk
	a[128:192, 0:64] = np.clip(np.round(tc / 3) * 3, 0, 255).astype(np.uint8)
	# --- Leather. Rows 0-41: the grip wrap, six turns side by side, the strip running up the rows. Rows 42-63: the straps
	# and bands, read along their length and repeating every 24 px so the pattern is unbroken along a strap.
	lc = np.zeros((64, 64, 3))
	hide = np.array([160, 100, 64.0])
	lc[:42] = hide
	py_, px_ = np.meshgrid(np.arange(42.0), np.arange(64.0), indexing="ij")
	turn = 0.0208 * 256                                        # one turn of the strip, in pixels along the grip
	# Straight seams, one per turn. A true spiral climbs so gently that on a pixel grid it breaks into stair steps,
	# which read as staggered bricks.
	ph = (px_ - 2) % turn
	lc[:42][ph < 1] = hide - 44                                # the seam's shadow
	lc[:42][(ph >= 1) & (ph < 2)] = hide + 15                  # the lit edge of the next turn
	yy = np.arange(42.0)
	lc[:42] += (16 * np.exp(-((yy - 19) / 7) ** 2) - 14 * np.exp(-(yy / 3.5) ** 2) - 14 * np.exp(-((yy - 41) / 3.5) ** 2))[:, None, None]   # palm-worn band, grime by the seam
	# It is leather, not rope (Mark 2026-12-05): a smooth hide with slow blotchy tone and a few scuffs - no cross
	# creases, ticks or fibres, which read as twisted strands.
	blot = rng.random((5, 6)) * 2 - 1
	by, bx = np.meshgrid(np.arange(42) / 42 * 3.999, np.arange(64) / 64 * 4.999, indexing="ij")
	y0, x0 = by.astype(int), bx.astype(int)
	fy, fx = by - y0, bx - x0
	lc[:42] += (10 * (blot[y0, x0] * (1 - fy) * (1 - fx) + blot[y0 + 1, x0] * fy * (1 - fx) + blot[y0, x0 + 1] * (1 - fy) * fx + blot[y0 + 1, x0 + 1] * fy * fx))[..., None]
	for _ in range(7):                                         # a few scuffs: short pale smears along the strip
		y, x, ln = int(rng.integers(2, 36)), int(rng.integers(2, 62)), int(rng.integers(3, 6))
		lc[y:y + ln, x] += 13
	st = np.zeros((22, 24, 3))                                 # the strap, 24 px of it
	st[:] = hide + 4
	st[:7] = st[18:] = hide - 26                               # rows 42-48 and 60-63: the strap's edge - darker, never paler: a pale edge read as looking into a hollow tube
	for r_, d in ((7, -34), (8, -16), (16, -16), (17, -34), (11, 9), (12, 12), (13, 9)):   # burnished dark edges, a worn-pale middle
		st[r_] += d
	st[8:17] += (7 * np.sin(np.arange(24) / 24 * 2 * math.pi + 1.3) + 4 * np.sin(np.arange(24) / 24 * 4 * math.pi))[None, :, None]   # slow tone drift along the strap (repeats cleanly every 24 px)
	for _ in range(3):                                         # a few scuffs along the strap
		y, x, ln = int(rng.integers(9, 16)), int(rng.integers(0, 24)), int(rng.integers(3, 7))
		for q in range(ln):
			st[y, (x + q) % 24] += 12
	lc[42:64] = np.tile(st, (1, 3, 1))[:, :64]
	a[128:192, 192:256] = np.clip(np.round(lc / 3) * 3, 0, 255).astype(np.uint8)
	return Image.fromarray(a, "RGB")


def build(mode="flakes", shape="blade", big_last=False):
	r = np.random.default_rng(2026 + sum(map(ord, "bone_sword")))
	m, spans = Mesh(), []
	for part, uv in sword(r, mode, shape, big_last):
		spans.append((len(m.tris), uv))
		m.add(part)
	lo, hi = m.bounds()
	m.translate(-lo[0], 0, 0).scale(L / (hi[0] - lo[0]), 1, 1)
	cells = [P.wood_handle(), P.bone(), P.bone_dirty(), P.rope(), P.leather_dark(), P.wood_end()]
	texture.assign_uvs(m, cells, r)
	for start, uv in spans:
		rr, cc = np.divmod(m.mat[start:start + len(uv)], texture.GRID)
		m.uv[start:start + len(uv), :, 0] = (cc[:, None] * 64 + uv[..., 0]) / texture.TEX
		m.uv[start:start + len(uv), :, 1] = 1 - (rr[:, None] * 64 + uv[..., 1]) / texture.TEX
	return m, paint(texture.render_texture(r, cells), r)


def main():
	out = os.path.join(HERE, "preview", "variants")
	built = []
	for label, mode, shape, big in (("A: flattened shaft", "right", "shaft", False), ("B: flattened shaft, big end tooth", "right", "shaft", True), ("Current: flat blade", "right", "blade", False)):
		mesh, tex = build(mode, shape, big)
		print(f"{label}: {len(mesh.tris)} tris, teeth touching: {teeth_clear()}")
		built.append((label, mesh, tex))
	if "--viewer" in sys.argv:
		from make_viewer import write_viewer
		write_viewer(os.path.join(out, "bone_sword_viewer.html"), "Bone sword viewer", built)


if __name__ == "__main__":
	main()
