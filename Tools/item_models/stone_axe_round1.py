"""Stone axe round 1 (Mark 2026-12-05: "make the stone more rounded on the edges, and make the wood more like classic
clover hills ... I don't like the stone texture whatsoever. I want the textures to make it look like it has a shape
to it, like if you touched it you'd feel the bumps").
- Handle: one skin in the Clover Hills tree's bark, the same band of bark.png the wooden club uses.
- Head: one rounded stone - a smooth outline swept in to the middle through rings, so every edge rolls over instead of
  ending in a corner. Unwrapped by distance along the surface (front and back are separate paintings, not mirrored).
- Stone texture: painted from a height map (lumps, knapped scoops near the bit, a few pits) and lit from one side,
  so the bumps read as raised and the scoops as hollow.
- One rope binding under the head, a closed sleeve (the old lashings sat inside the stone).
Run: python Tools/item_models/stone_axe_round1.py   ->  preview/variants/stone_axe_viewer.html   Nothing is written to Assets."""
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
from make_viewer import write_viewer  # noqa: E402

BARK = os.path.join(ROOT, "Assets", "materials", "environment", "cloverHills", "trees", "cloverTree", "bark.png")
BX, BY, BW, BH, FADE = 82, 194, 174, 62, 8            # the club's band of the bark
L, PPM, SEGS = 0.72, 256.0, 10
ip = lambda pts: (lambda x: float(np.interp(x, [p[0] for p in pts], [p[1] for p in pts])))
R = ip([(0, .0140), (.006, .0190), (.02, .0212), (.15, .0205), (.40, .0222), (.60, .0245), (.70, .0245), (.713, .0205), (L, .0130)])
CZ = lambda x: 0.004 * math.sin(x * 6.0)
CY = lambda x: 0.002 * math.sin(x * 5.0 + 1.0)
TH = [math.pi / 2 + 2 * math.pi * j / SEGS for j in range(SEGS + 1)]
ring = lambda x, r: [(x, CY(x) + r * 0.95 * math.cos(t), CZ(x) + r * math.sin(t)) for t in TH]


def handle():
	xs = np.array([0, .006, .02, .08, .15, .24, .32, .40, .48, .54, .60, .65, .70, .713, L])
	g = np.array([ring(x, R(x)) for x in xs], float)
	centres = np.array([(x, CY(x), CZ(x)) for x in xs])
	U = lambda i: xs[i] / L * BW
	V = lambda j: j / SEGS * BH
	return r10.skin_g(g, centres, 0, lambda i, j: [(U(i), V(j)), (U(i), V(j + 1)), (U(i + 1), V(j + 1)), (U(i + 1), V(j))])


# ---------------------------------------------------------------- rope binding: a closed sleeve just under the head
RX0, RX1, ROPE_AT = 0.522, 0.574, (184, 4)            # where on the handle; where its tile sits in the texture


def binding():
	xs = [RX0 - 0.004, RX0, RX1, RX1 + 0.004]
	lift = [0.0003, 0.0048, 0.0048, 0.0003]
	g = np.array([ring(x, R(x) + d) for x, d in zip(xs, lift)], float)
	centres = np.array([(x, CY(x), CZ(x)) for x in xs])
	vv = [0, 2, 14, 16]                                   # 12 px of rope = three turns, a pixel or two for each rolled end
	circ = 44.0
	U = lambda j: ROPE_AT[0] + j / SEGS * circ
	V = lambda i: ROPE_AT[1] + vv[i]
	return r10.skin_g(g, centres, 0, lambda i, j: [(U(j), V(i)), (U(j + 1), V(i)), (U(j + 1), V(i + 1)), (U(j), V(i + 1))])


# ---------------------------------------------------------------- the stone
HEAD_AT = np.array([0.64, 0.0, 0.02])
OUTLINE = [(-0.076, 0.128), (-0.052, 0.157), (-0.016, 0.170), (0.022, 0.167), (0.056, 0.150), (0.079, 0.120),      # the bit
		   (0.082, 0.078), (0.071, 0.030), (0.060, -0.014),                                                         # top side
		   (0.045, -0.041), (0.010, -0.052), (-0.030, -0.048), (-0.052, -0.030),                                    # the poll
		   (-0.060, 0.010), (-0.071, 0.058), (-0.079, 0.098)]                                                       # bottom side
CEN = np.array([0.0, 0.055])
T = ip([(-0.052, 0.029), (0.0, 0.034), (0.06, 0.029), (0.12, 0.018), (0.17, 0.008)])   # half thickness, by distance toward the bit
RINGS = [(1.0, 0.0), (0.955, 0.50), (0.86, 0.84), (0.62, 1.0), (0.30, 1.04)]            # (how far out, how much of the thickness)
ISLAND = {+1: np.array([50.0, 122.0]), -1: np.array([150.0, 122.0])}                    # where each face is painted


def smooth_outline(n_per=2):
	P = np.array(OUTLINE, float); n = len(P); out = []
	for i in range(n):
		p0, p1, p2, p3 = P[i - 1], P[i], P[(i + 1) % n], P[(i + 2) % n]
		for k in range(n_per):
			t = k / n_per
			out.append(0.5 * ((2 * p1) + (-p0 + p2) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t * t + (-p0 + 3 * p1 - 3 * p2 + p3) * t ** 3))
	return np.array(out)


def lump(x, z, side):
	"""Slow authored swell of the faces: one side a little fuller toward the poll, the other toward the bit."""
	return 1 + 0.07 * math.sin(x * 38 + side) * math.cos(z * 31 - side * 0.7) + 0.04 * side * math.sin(z * 20)


def stone():
	O = smooth_outline(); n = len(O)
	tris, uvs, rim_uv = [], [], {}
	for side in (+1, -1):
		pts = np.zeros((len(RINGS), n, 3)); arc = np.zeros((len(RINGS), n))
		for k, (s, h) in enumerate(RINGS):
			for j in range(n):
				x, z = CEN + (O[j] - CEN) * s
				pts[k, j] = (x, side * T(z) * h * lump(x, z, side), z)
		centre = np.array([CEN[0], side * T(CEN[1]) * 1.05 * lump(CEN[0], CEN[1], side), CEN[1]])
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


RIM_TONE = np.array([104, 100, 94.0])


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
	H = 2.6 * n(4) + 2.0 * n(7) + 0.9 * n(12)                # broad lumps you could feel with a thumb
	# knapped scoops: shallow dished flakes struck off toward the bit (the top of the island), bigger ones first
	bit = -math.pi / 2
	for a, r0, size, depth in ((bit - 0.75, 0.80, 15, 1.9), (bit - 0.2, 0.84, 18, 2.2), (bit + 0.45, 0.80, 14, 1.7), (bit + 0.95, 0.78, 11, 1.5),
								(bit - 1.25, 0.72, 10, 1.3), (bit + 0.1, 0.52, 13, 1.2), (bit + 2.3, 0.70, 9, 1.0)):
		a += side * 0.17 + rng.uniform(-0.1, 0.1)
		rimr = float(np.interp(a, np.concatenate([ra[o] - 2 * math.pi, ra[o], ra[o] + 2 * math.pi]), np.tile(rr[o], 3)))
		cx, cy = math.cos(a) * rimr * r0, math.sin(a) * rimr * r0
		u = ((px - cx) * math.cos(a) + (py - cy) * math.sin(a)) / (size * 0.62)          # across the flake (toward the rim)
		v = (-(px - cx) * math.sin(a) + (py - cy) * math.cos(a)) / size                  # along the edge
		q = u * u + v * v
		H -= depth * np.clip(1 - q, 0, 1) ** 0.6                                         # a dish with a firm lip
	for _ in range(3):                                      # a few pits
		a, r0 = rng.uniform(0, 2 * math.pi), rng.uniform(0.1, 0.7)
		cx, cy, s = math.cos(a) * 30 * r0, math.sin(a) * 34 * r0, rng.uniform(1.6, 2.4)
		H -= 0.9 * np.exp(-((px - cx) ** 2 + (py - cy) ** 2) / (2 * s * s))
	H = blur(H, 0.7)
	gy, gx = np.gradient(H)
	k = 2.1
	nrm = np.stack([-gx * k, -gy * k, np.ones_like(H)], -1); nrm /= np.linalg.norm(nrm, axis=-1)[..., None]
	lit = nrm @ (np.array([-0.52, -0.62, 0.59]) / np.linalg.norm([-0.52, -0.62, 0.59]))
	shade = 0.52 + 0.80 * np.clip(lit, 0, 1)
	hollow = np.clip((blur(H, 4.0) - H) * 0.16, -0.10, 0.22)                                 # shadow settles in the low places
	tone = n(2)[..., None]
	col = (np.array([146, 138, 124.0]) * tone + np.array([122, 122, 120.0]) * (1 - tone)) * (shade - hollow)[..., None]
	col += (rng.random((Hh, W, 1)) - 0.5) * 5                                                # the grit of the stone, very faint
	f = np.clip((t - 0.90) / 0.10, 0, 1)[..., None]                                          # both faces meet in one tone at the rim
	col = col * (1 - f) + RIM_TONE * f
	return (ox, oy), col


def build():
	hm, huv = handle()
	bm, buv = binding()
	st, suv, rim = stone()
	lo = hm.tris.reshape(-1, 3).min(0)
	tris = np.concatenate([hm.tris, bm.tris, st])
	px = np.concatenate([huv, buv, suv])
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
	tex[:BH, :BW] = band
	tex[BH:BH + 2, :BW] = band[:2]
	tex[:BH + 2, BW:BW + 2] = tex[:BH + 2, BW - 1:BW]
	rope = gr.rope(rng, 24, 44)
	rope[:3] *= np.array([0.72, 0.82, 0.92])[:, None, None]; rope[-7:-4] *= np.array([0.92, 0.82, 0.72])[:, None, None]   # the rolled ends fall into shadow
	tex[ROPE_AT[1]:ROPE_AT[1] + 24, ROPE_AT[0]:ROPE_AT[0] + 44] = rope
	tex[ROPE_AT[1]:ROPE_AT[1] + 24, ROPE_AT[0] + 44:ROPE_AT[0] + 46] = rope[:, :2]
	for side in (+1, -1):
		(ox, oy), col = paint_stone(rng, ISLAND[side], rim[side], side)
		tex[oy:oy + col.shape[0], ox:ox + col.shape[1]] = col
	return m, Image.fromarray(np.clip(np.round(tex / 3) * 3, 0, 255).astype(np.uint8), "RGB")


def main():
	out = os.path.join(HERE, "preview", "variants")
	mesh, tex = build()
	lo, hi = mesh.bounds()
	print(len(mesh.tris), "tris", np.round(hi - lo, 3), "uv max", mesh.uv.max().round(3))
	tex.save(os.path.join(out, "stone_axe_atlas_round1.png"))
	q = np.random.default_rng(2026 + sum(map(ord, "stone_axe")))
	m0, c0 = items_held.stone_axe(q)
	m0.drop_degenerate()
	texture.assign_uvs(m0, c0, q)
	write_viewer(os.path.join(out, "stone_axe_viewer.html"), "Stone axe viewer",
				 [("New: rounded stone, bark handle", mesh, tex), ("In game now", m0, texture.render_texture(q, c0))])
	print("wrote viewer")


if __name__ == "__main__":
	main()
