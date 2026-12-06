"""Stone axe round 5 (Mark 2026-12-06 on round 4: "The x and the wraps around it should all be one piece the best you
can. Also no straggling ends it should all be tucked in together nicely. Tight ass wrap").
One lashing, laid as one strap:
- The turns below the head run straight on into a crossing strap, and so do the turns above it: on that side of the
  haft the X is literally the two windings carrying on across the gap. The X on the other side comes out from under
  the turns at both ends.
- No loose ends anywhere. Each winding starts tucked beneath its own next turn at the back of the haft, and every
  crossing strap finishes under the turns on the far side.
- Turns lie edge to edge, three below and two above; the haft is 12 mm longer so the upper turns sit on full wood.
Everything else (flared stone through the haft, flint painting, bark handle, the bone sword's leather) is round 4's.
Run: python Tools/item_models/stone_axe_round5.py   ->  preview/variants/stone_axe_viewer.html   Nothing is written to Assets."""
import math, os, sys
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, HERE)
from itemgen import texture, items_held  # noqa: E402
from itemgen.mesh import Mesh  # noqa: E402
import bone_sword_round10 as r10  # noqa: E402
import grapple_round1 as gr  # noqa: E402
from clover_wood import log_shade  # noqa: E402
from make_viewer import write_viewer  # noqa: E402

BARK = os.path.join(ROOT, "Assets", "materials", "environment", "cloverHills", "trees", "cloverTree", "bark.png")
BX, BY, BW, BH, FADE = 82, 194, 174, 62, 8            # the club's band of the bark
L, PPM, SEGS = 0.732, 256.0, 10
ip = lambda pts: (lambda x: float(np.interp(x, [p[0] for p in pts], [p[1] for p in pts])))
R = ip([(0, .0140), (.006, .0190), (.02, .0212), (.15, .0205), (.40, .0222), (.58, .0245), (.612, .0280), (.720, .0280), (.729, .0230), (L, .0140)])   # swells where the stone passes through
CZ = lambda x: 0.004 * math.sin(x * 6.0)
CY = lambda x: 0.002 * math.sin(x * 5.0 + 1.0)
TH = [math.pi / 2 + 2 * math.pi * j / SEGS for j in range(SEGS + 1)]
ring = lambda x, r: [(x, CY(x) + r * 0.95 * math.cos(t), CZ(x) + r * math.sin(t)) for t in TH]


def handle():
	xs = np.array([0, .006, .02, .08, .15, .24, .32, .40, .49, .58, .612, .665, .720, .729, L])
	g = np.array([ring(x, R(x)) for x in xs], float)
	centres = np.array([(x, CY(x), CZ(x)) for x in xs])
	U = lambda i: xs[i] / L * BW
	V = lambda j: j / SEGS * BH
	return r10.skin_g(g, centres, 0, lambda i, j: [(U(i), V(j)), (U(i), V(j + 1)), (U(i + 1), V(j + 1)), (U(i + 1), V(j))])


# ---------------------------------------------------------------- leather binding (the bone sword's strap)
HX = 0.665                                             # where the stone passes through the haft
STRAP_AT = (180, 4)                                    # the strap tile in the texture: 22 rows (edge 0-6, top 7-17, edge 18-21), repeating every 24 px
POLY = lambda t: math.cos(math.pi / SEGS) / math.cos(((t - math.pi / 2) % (2 * math.pi / SEGS)) - math.pi / SEGS)   # the haft is a 10-gon, not a circle


def surf(x, t, lift=0.0):
	"""A point on the haft's actual faceted skin (plus lift), at angle t round it."""
	r = R(x) * POLY(t) + lift
	return np.array([x, CY(x) + r * 0.95 * math.cos(t), CZ(x) + r * math.sin(t)])


SW = 0.0036                                            # half the strap's width, the same strap everywhere
PITCH = 2 * SW + 0.0004                                # turns lie edge to edge
WX = 0.0055                                            # half the strap's cut along the haft where it runs on the slant (same strap, seen across)
LOW_X, TOP_X, TIE = 0.6330, 0.6972, 306.0              # the turn nearest the head on each side, and the angle where it leaves to cross
low_c = lambda a: LOW_X - PITCH * ((TIE - a) % 360) / 360     # centre of the nearest turn below the head, at angle a (degrees)
top_c = lambda a: TOP_X + PITCH * ((TIE - a) % 360) / 360     # ... and above it


def ribbon(samples, caps=(False, False)):
	"""samples: (x, angle, lift, half width along the haft). Top face and two edges down to the wood; no underside."""
	tris, uvs, u, prev = [], [], 0.0, None

	def put(q, uv, out):
		for tri, tuv in (([q[0], q[1], q[2]], [uv[0], uv[1], uv[2]]), ([q[0], q[2], q[3]], [uv[0], uv[2], uv[3]])):
			pp = np.array(tri)
			if np.dot(np.cross(pp[1] - pp[0], pp[2] - pp[0]), out) < 0:
				pp, tuv = pp[[0, 2, 1]], [tuv[0], tuv[2], tuv[1]]
			tris.append(pp); uvs.append(tuv)

	rows = [[surf(x - w, t), surf(x - w, t, lf), surf(x + w, t, lf), surf(x + w, t)] for x, t, lf, w in samples]
	for i in range(1, len(rows)):
		prev, row = rows[i - 1], rows[i]
		x = samples[i][0]
		du = np.linalg.norm((row[1] + row[2]) / 2 - (prev[1] + prev[2]) / 2) * PPM
		u = u % 24.0                                        # the strap's painting repeats every 24 px
		for a, b, va, vb in ((0, 1, 3, 7), (1, 2, 7, 18), (2, 3, 18, 21)):
			q = [prev[a], prev[b], row[b], row[a]]
			uv = [(STRAP_AT[0] + u, STRAP_AT[1] + va), (STRAP_AT[0] + u, STRAP_AT[1] + vb), (STRAP_AT[0] + u + du, STRAP_AT[1] + vb), (STRAP_AT[0] + u + du, STRAP_AT[1] + va)]
			out = (q[0] + q[1] + q[2] + q[3]) / 4 - np.array([x, CY(x), CZ(x)]); out[0] = 0
			if a == 0: out = np.array([-1.0, 0, 0])
			if a == 2: out = np.array([1.0, 0, 0])
			put(q, uv, out)
		u += du
	for end, on in zip((0, -1), caps):                      # a loose end is a cut face, so no one looks down the inside of the strap
		if on:
			r = rows[end]; other = rows[1] if end == 0 else rows[-2]
			put([r[0], r[1], r[2], r[3]], [(STRAP_AT[0] + 10, STRAP_AT[1] + 2)] * 4, (r[1] + r[2]) / 2 - (other[1] + other[2]) / 2)
	return np.array(tris), np.array(uvs, float)


def winding(n_seg, x_end, away, x_far, lifts):
	"""A run of turns that carries straight on as a crossing strap. The turns end at angle TIE on the turn nearest the
	head (x_end); `away` is which way along the haft the turns pile up (-1 below the head, +1 above). The strap starts
	at the back of the haft tucked under its own next turn, and after crossing ends under the turns on the far side."""
	sm = []
	for i in range(n_seg + 1):
		k = n_seg - i
		x, lf = x_end + away * PITCH * k / SEGS, 0.0027
		if i == 0: x, lf = x - away * PITCH, 0.0003                       # the start lies beneath the next turn
		if i == 1: x, lf = x - away * PITCH * 0.5, 0.0012                 # ... and slides out from under it
		sm.append((x, math.radians(TIE - 36.0 * k), lf, SW))
	for j in range(1, 7):                                                  # the same strap, now crossing the side of the haft
		sm.append((x_end + (x_far - x_end) * j / 6, math.radians(TIE + 18.0 * j), lifts[j], SW + (WX - SW) * min(1, j / 2)))
	return ribbon(sm, caps=(True, True))


def cross(a0, x0, a1, x1, lifts):
	"""A crossing strap whose two ends are both under the turns."""
	return ribbon([(x0 + (x1 - x0) * j / 6, math.radians(a0 + (a1 - a0) * j / 6), lifts[j], WX) for j in range(7)])


def straps():
	under = [0.0027, 0.0020, 0.0016, 0.0016, 0.0016, 0.0016, 0.0016]
	over = [0.0027, 0.0027, 0.0030, 0.0038, 0.0030, 0.0020, 0.0016]       # the second strap climbs over the first where they cross
	end_low = lambda a: low_c(a) + SW - WX - 0.0006                         # as far toward the head as a slanted end can sit and stay covered
	end_top = lambda a: top_c(a) - SW + WX + 0.0006
	parts = [winding(31, LOW_X, -1, end_top(54), under),                    # three turns below, then up across the near side
			 winding(21, TOP_X, +1, end_low(54), over)]                      # two turns above, then down across it: the X
	flat, over_b = [0.0016] * 7, [0.0016, 0.0016, 0.0027, 0.0038, 0.0027, 0.0016, 0.0016]
	parts.append(cross(126, end_low(126), 234, end_top(234), flat))        # the far side's X: both straps come out from under the turns
	parts.append(cross(126, end_top(126), 234, end_low(234), over_b))
	return parts


def leather(rng):
	"""The bone sword's strap, same recipe: smooth hide, burnished dark edges, a worn paler middle, slow drift of tone,
	a few scuffs. 22 rows by 72 px, repeating every 24."""
	hide = np.array([160, 100, 64.0])
	st = np.zeros((22, 24, 3)) + hide + 4
	st[:7] = st[18:] = hide - 26
	for r_, d in ((7, -34), (8, -16), (16, -16), (17, -34), (11, 9), (12, 12), (13, 9)):
		st[r_] += d
	st[8:17] += (7 * np.sin(np.arange(24) / 24 * 2 * math.pi + 1.3) + 4 * np.sin(np.arange(24) / 24 * 4 * math.pi))[None, :, None]
	for _ in range(3):
		y, x, ln = int(rng.integers(9, 16)), int(rng.integers(0, 24)), int(rng.integers(3, 7))
		for q in range(ln):
			st[y, (x + q) % 24] += 12
	return np.tile(st, (1, 3, 1))


# ---------------------------------------------------------------- the stone
HEAD_AT = np.array([HX, 0.0, 0.0])
OUTLINE = [(-0.086, 0.142), (-0.074, 0.156), (-0.040, 0.166), (0.000, 0.170), (0.036, 0.166), (0.060, 0.157), (0.068, 0.146),      # the bit: a wide curve, longer at the lower corner
		   (0.052, 0.110), (0.036, 0.070), (0.027, 0.036), (0.024, 0.000), (0.023, -0.036), (0.019, -0.058),                         # the top edge sweeping in to the haft, then the poll
		   (0.010, -0.070), (-0.010, -0.070), (-0.019, -0.058),                                                                      # the poll's blunt end
		   (-0.023, -0.036), (-0.024, 0.000), (-0.028, 0.036), (-0.040, 0.070), (-0.060, 0.108)]                                     # the lower edge flaring out again
CEN = np.array([0.0, 0.05])
T = ip([(-0.070, 0.0095), (-0.04, 0.0125), (0.0, 0.0130), (0.04, 0.0130), (0.09, 0.0105), (0.135, 0.0065), (0.170, 0.0035)])   # half thickness: thinner than the haft, thinnest at the bit
RINGS = [(1.0, 0.0), (0.975, 0.55), (0.93, 0.90), (0.84, 1.0), (0.45, 1.0)]
ISLAND = {+1: np.array([50.0, 122.0]), -1: np.array([150.0, 122.0])}                    # where each face is painted


def smooth_outline():
	return np.array(OUTLINE, float)                         # drawn point by point; its corners are already turned


def lump(x, z, side):
	"""Slow authored swell of the faces: one side a little fuller toward the poll, the other toward the bit."""
	return 1.0


def stone():
	O = smooth_outline(); n = len(O)
	tris, uvs, rim_uv = [], [], {}
	for side in (+1, -1):
		pts = np.zeros((len(RINGS), n, 3)); arc = np.zeros((len(RINGS), n))
		for k, (s, h) in enumerate(RINGS):
			for j in range(n):
				x, z = CEN + (O[j] - CEN) * s
				pts[k, j] = (x, side * T(z) * h * lump(x, z, side), z)
		centre = np.array([CEN[0], side * T(CEN[1]) * lump(CEN[0], CEN[1], side), CEN[1]])
		arc[-1] = np.linalg.norm(pts[-1] - centre, axis=1)
		for k in range(len(RINGS) - 2, -1, -1):
			arc[k] = arc[k + 1] + np.linalg.norm(pts[k] - pts[k + 1], axis=1)
		d = O - CEN; d = d / np.linalg.norm(d, axis=1)[:, None]
		uv = ISLAND[side][None, None, :] + np.stack([d[:, 0] * side, -d[:, 1]], -1)[None] * (arc * PPM)[..., None]   # faces are seen from opposite sides
		rim_uv[side] = uv[0]

		def put(a, b, c, ua, ub, uc):
			p = np.array([a, b, c])
			if np.cross(p[1] - p[0], p[2] - p[0])[1] * side < 0:
				p, (ua, ub, uc) = p[[0, 2, 1]], (ua, uc, ub)
			tris.append(p + HEAD_AT); uvs.append([ua, ub, uc])

		for k in range(len(RINGS) - 1):
			for j in range(n):
				j2 = (j + 1) % n
				put(pts[k, j], pts[k, j2], pts[k + 1, j2], uv[k, j], uv[k, j2], uv[k + 1, j2])
				put(pts[k, j], pts[k + 1, j2], pts[k + 1, j], uv[k, j], uv[k + 1, j2], uv[k + 1, j])
		for j in range(n):
			j2 = (j + 1) % n
			put(pts[-1, j], pts[-1, j2], centre, uv[-1, j], uv[-1, j2], ISLAND[side])
	return np.array(tris), np.array(uvs), rim_uv


# ---------------------------------------------------------------- painting
def blur(a, r):
	"""Gaussian blur of a float image (separable, edges held)."""
	n = max(1, int(math.ceil(r * 3)))
	k = np.exp(-np.arange(-n, n + 1) ** 2 / (2.0 * r * r)); k /= k.sum()
	p = np.pad(a, n, mode="edge")
	p = sum(w * p[i:i + a.shape[0]] for i, w in enumerate(k))
	return sum(w * p[:, i:i + a.shape[1]] for i, w in enumerate(k))


RIM_TONE = np.array([96, 94, 92.0])


def paint_stone(rng, cen, rim, side):
	"""One face of the stone, 100 x 112 px around its centre. Height first, colour second: the colour is the height lit
	from the upper left, plus shadow gathered in the hollows."""
	W, Hh = 100, 112
	ox, oy = int(cen[0]) - W // 2, int(cen[1]) - Hh // 2
	yy, xx = np.mgrid[0:Hh, 0:W]
	px, py = xx + ox + 0.5 - cen[0], yy + oy + 0.5 - cen[1]
	rad, ang = np.hypot(px, py), np.arctan2(py, px)
	ra = np.arctan2(rim[:, 1] - cen[1], rim[:, 0] - cen[0]); rr = np.hypot(rim[:, 0] - cen[0], rim[:, 1] - cen[1])
	o = np.argsort(ra)
	rim_r = np.interp(ang, np.concatenate([ra[o] - 2 * math.pi, ra[o], ra[o] + 2 * math.pi]), np.tile(rr[o], 3))
	t = rad / rim_r                                         # 0 at the middle, 1 at the rim

	n = lambda c: gr.noise(rng, Hh, W, c)
	# knapped flint: every struck facet is a flat plane touching a shallow dome; the surface is the lowest of them, so
	# neighbouring facets meet in crisp ridges. Big facets on the body, small chips crowded along the bit (island top).
	rim_at = lambda a: float(np.interp(a, np.concatenate([ra[o] - 2 * math.pi, ra[o], ra[o] + 2 * math.pi]), np.tile(rr[o], 3)))
	bit = -math.pi / 2
	seeds = [(bit + 2.6, 0.10, 0.0), (bit - 0.5, 0.42, 0.3), (bit + 0.6, 0.45, -0.2), (bit + 1.7, 0.50, 0.4), (bit - 1.7, 0.52, -0.3),
			 (bit + 3.0, 0.62, 0.2), (bit + 2.3, 0.80, -0.4), (bit - 2.4, 0.78, 0.3), (bit + 1.25, 0.82, 0.1), (bit - 1.2, 0.84, -0.1)]
	seeds += [(bit + d, 0.86 + 0.05 * math.sin(i * 2.1 + side), 0.5 * math.cos(i * 1.7 - side)) for i, d in enumerate((-0.78, -0.50, -0.27, -0.06, 0.17, 0.37, 0.60, 0.82))]
	H = np.full((Hh, W), 1e9)
	for a, r0, lift in seeds:
		a += side * 0.21 + rng.uniform(-0.08, 0.08)
		sx, sy = math.cos(a) * rim_at(a) * r0, math.sin(a) * rim_at(a) * r0
		Rd = 46.0 * (1 + 0.25 * lift)
		H = np.minimum(H, -(sx * sx + sy * sy) / (2 * Rd) - (sx * (px - sx) + sy * (py - sy)) / Rd + lift * 0.9)
	gy, gx = np.gradient(blur(H, 0.45))
	k = 1.3
	nrm = np.stack([-gx * k, -gy * k, np.ones_like(H)], -1); nrm /= np.linalg.norm(nrm, axis=-1)[..., None]
	lit = nrm @ (np.array([-0.52, -0.62, 0.59]) / np.linalg.norm([-0.52, -0.62, 0.59]))
	shade = 0.70 + 0.46 * np.clip(lit, 0, 1)
	hollow = np.clip((blur(H, 3.0) - H) * 0.10, -0.08, 0.14)                                 # the ridges catch a little light, the valleys lose a little
	tone = n(2)[..., None]
	col = (np.array([134, 128, 118.0]) * tone + np.array([116, 117, 118.0]) * (1 - tone)) * (shade - hollow)[..., None]
	col += (rng.random((Hh, W, 1)) - 0.5) * 5                                                # the grit of the stone, very faint
	f = np.clip((t - 0.95) / 0.05, 0, 1)[..., None]                                          # both faces meet in one tone at the rim
	col = col * (1 - f) + RIM_TONE * f
	return (ox, oy), col


def build(log=False):   # log=True tries the handle in the Clover Hills log shade - tried and reverted (Mark 2026-12-06)
	hm, huv = handle()
	lp = [(Mesh(t, np.zeros(len(t), int)), u) for t, u in straps()]
	st, suv, rim = stone()
	lo = hm.tris.reshape(-1, 3).min(0)
	tris = np.concatenate([hm.tris] + [m_.tris for m_, _ in lp] + [st])
	px = np.concatenate([huv] + [u_ for _, u_ in lp] + [suv])
	m = Mesh(tris, np.zeros(len(tris), int))
	m.uv = np.zeros((len(tris), 3, 2))
	m.uv[:, :, 0] = px[..., 0] / 256.0
	m.uv[:, :, 1] = 1 - px[..., 1] / 256.0

	rng = np.random.default_rng(2026 + sum(map(ord, "stone_axe")))
	tex = np.zeros((256, 256, 3)) + RIM_TONE
	src = np.asarray(Image.open(BARK).convert("RGB")).astype(float)
	band = src[BY:BY + BH, BX:BX + BW].copy()
	for i in range(FADE):
		w = (i + 1) / (FADE + 1)
		band[BH - FADE + i] = band[BH - FADE + i] * (1 - w) + src[BY - FADE + i, BX:BX + BW] * w
	if log:
		band = log_shade(band)                              # the handle in the shade of the Clover Hills logs (Mark 2026-12-06)
	tex[:BH, :BW] = band
	tex[BH:BH + 2, :BW] = band[:2]
	tex[:BH + 2, BW:BW + 2] = tex[:BH + 2, BW - 1:BW]
	tex[STRAP_AT[1]:STRAP_AT[1] + 22, STRAP_AT[0]:STRAP_AT[0] + 72] = leather(rng)
	for side in (+1, -1):
		(ox, oy), col = paint_stone(rng, ISLAND[side], rim[side], side)
		tex[oy:oy + col.shape[0], ox:ox + col.shape[1]] = col
	return m, Image.fromarray(np.clip(np.round(tex / 3) * 3, 0, 255).astype(np.uint8), "RGB")


def main():
	out = os.path.join(HERE, "preview", "variants")
	mesh, tex = build()
	lo, hi = mesh.bounds()
	print(len(mesh.tris), "tris", np.round(hi - lo, 3), "uv max", mesh.uv.max().round(3))
	tex.save(os.path.join(out, "stone_axe_atlas_round5.png"))
	q = np.random.default_rng(2026 + sum(map(ord, "stone_axe")))
	m0, c0 = items_held.stone_axe(q)
	m0.drop_degenerate()
	texture.assign_uvs(m0, c0, q)
	write_viewer(os.path.join(out, "stone_axe_viewer.html"), "Stone axe viewer",
				 [("New: one lashing, ends tucked", mesh, tex), ("In game now", m0, texture.render_texture(q, c0))])
	print("wrote viewer")


if __name__ == "__main__":
	main()
