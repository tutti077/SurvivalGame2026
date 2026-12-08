"""Dirt, fox pelt and deer hide, round 3 (Mark 2026-12-07: "remove the big white patch underneath the fox pelt and make
the underside be the side that was internal so should be like tan whiteish color. Same with deer. Square them both off
too, not rounded but also not perfectly rectangular. Make the deer more like the texture of an actual whitetail deer,
spots and such"). The flesh side is an even tan-white, no blotches; the fox loses its cream edge; both strips keep
their width almost to the end and finish in a squarish cut, each end cut at its own slight angle, corners just eased;
the deer is a whitetail coat: tawny red-brown with grizzled tips, a darker band along one edge, and loose rows of
soft cream spots. The dirt is now a round clod ("dirt also shouldnt be like a pile, make it round. the texturing on it is ass"): a
slightly squashed ball, painted as crumbs - each its own shade, lit on top and shadowed under, with dark damp cracks
between them, over larger clods, drier toward the top.
Round 2: the fur is long soft streaks lying one way instead of spots; the dirt's top is
a smaller, lower cap (no cross-shaped crease), bigger clods and fewer specks; the fox strip has more cross-sections
through its curl. Round 1 notes follow. (Mark 2026-12-07: "for the dirt model can you make it rounder, no spikes (follow
our model rules), remove the rock from it, and change up the texture to look better and more realistic? Should look like
you could touch it and FEEL the dirt. For the fox pelt just make it be strips of orange pelt, not like a fully skinned
fox. same for the deer, if each deer drops 2-3 of these then why is it a full pelt?!").
  - Dirt: a rounded mound of loose earth (about 30 x 28 x 10 cm), its top off-centre, with soft clods pushed in and out
    of the surface. No stone. Painted by position: clods, crumbs and grit with their own light and shadow baked in (lit
    from above), darker damp earth in the hollows, drier lighter patches on the top, the odd pale grain and dark speck.
  - Fox pelt: one strip cut from the pelt (about 32 x 8 cm), orange fur on top, pale leather underneath, ragged a little
    along its edges, one end curling up.
  - Deer hide: one wider, shorter strip (about 36 x 11 cm), grey-brown hair, the same pale leather underneath, lying
    with a soft fold across it.
All four-sided faces, grid caps on every opening, no corner sticking out (MODEL_RULES.md).
Run: python Tools/item_models/resource_items4_round3.py   Nothing is written to Assets."""
import math, os, sys
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import quadkit  # noqa: E402
import resource_items_round1 as r1  # noqa: E402
import resource_items2_round1 as b1  # noqa: E402
import resource_items3_round4 as m4  # noqa: E402
import resource_items3_round5 as m5  # noqa: E402
from make_viewer import write_viewer  # noqa: E402

vn = quadkit.vnoise
UP = np.array([1.0, 0, 0])


def emboss(height, P, L=(0.80, 0.45, 0.40), eps=0.004):
	"""Light and shadow of the little bumps of `height` as if lit from L: the side facing the light brighter."""
	L = np.asarray(L) / np.linalg.norm(L)
	return height(P) - height(P + L * eps)


# ---------------------------------------------------------------- dirt
def worley(P, scale, seed):
	"""Distances to the nearest and second-nearest of a scatter of points (one per cell of a 1/scale grid), and the id
	of the nearest: the cells read as crumbs, F2 - F1 small along the cracks between them."""
	Q = P * scale; base = np.floor(Q).astype(np.int64)
	f1 = np.full(len(P), 9.0); f2 = np.full(len(P), 9.0); idn = np.zeros(len(P))
	for dx in (-1, 0, 1):
		for dy in (-1, 0, 1):
			for dz in (-1, 0, 1):
				c = base + np.array([dx, dy, dz])
				h = ((c[:, 0] * 73856093) ^ (c[:, 1] * 19349663) ^ (c[:, 2] * 83492791) ^ (seed * 2654435)) & 0xFFFFFF
				j = np.stack([(h % 997) / 997.0, ((h // 997) % 991) / 991.0, ((h // 7919) % 983) / 983.0], 1)
				d = np.linalg.norm(c + 0.15 + 0.7 * j - Q, axis=1)
				closer = d < f1
				f2 = np.where(closer, f1, np.minimum(f2, d)); idn = np.where(closer, (h % 1000) / 1000.0, idn); f1 = np.minimum(f1, d)
	return f1, f2, idn


def dirt():
	"""A round clod of earth: a slightly squashed ball (about 19 x 19 x 15 cm), its surface pushed in and out by clods."""
	n, R, seed = 32, 0.094, 31
	ang = np.radians([-64, -52, -40, -28, -16, -4, 8, 20, 32, 44, 56, 67])
	levels = [(0.5 + 0.5 * math.sin(a), math.cos(a)) for a in ang]
	height = 2 * R * 0.80                                            # squashed a little where it sits
	out = m4.outline_from([(R, 0.0), (0.70 * R, 0.74 * R), (0.02 * R, 1.02 * R), (-0.72 * R, 0.70 * R), (-1.02 * R, 0.0), (-0.70 * R, -0.72 * R), (0.0, -0.98 * R), (0.73 * R, -0.70 * R)], n)
	lumps = m4.lumpy(n, levels, seed, 0.05)
	g = np.array([[(h * height, k * lumps[i, j % n] * out[j % n][0], k * lumps[i, j % n] * out[j % n][1]) for j in range(n + 1)] for i, (h, k) in enumerate(levels)])
	prof = np.array([[h * height, k * R, 0] for h, k in levels])
	ux = r1.steps(prof); vy = r1.steps(np.array([(0, y, z) for y, z in out + [out[0]]]))
	W, H = int(ux[-1]), int(vy[-1]); cell = 7; k = n // 4
	top_rise = height * (1 - levels[-1][0]) * 0.95; bot_rise = height * levels[0][0] * 0.55
	m = quadkit.to_mesh([quadkit.skin(g, list(ux), list(vy)),
						 quadkit.grid_cap(g[-1, :n], (1, 0, 0), (W + 4, 4), cell, dome=top_rise),
						 quadkit.grid_cap(g[0, :n], (-1, 0, 0), (W + 4, 8 + k * cell), cell, dome=-bot_rise)])
	T = m.tris.reshape(-1, 3)
	c = np.array([height * 0.5, 0.0, 0.0]); d = T - c; d /= np.linalg.norm(d, axis=1, keepdims=True)
	amt = 0.014 * (vn(T[:, 0] * 18, T[:, 1] * 18, T[:, 2] * 18, seed) - 0.5) + 0.007 * (vn(T[:, 0] * 42, T[:, 1] * 42, T[:, 2] * 42, seed + 1) - 0.5)
	m.tris = (T + d * amt[:, None]).reshape(-1, 3, 3)
	quadkit.settle_peaks(m, 35.0)
	lo = m.tris.reshape(-1, 3)[:, 0].min(); m.tris = m.tris - np.array([lo, 0, 0])
	H0 = m.tris.reshape(-1, 3)[:, 0].max()

	dark, mid, light = np.array([50, 38, 29.0]), np.array([88, 67, 49.0]), np.array([118, 95, 72.0])

	def soil(P):
		return (0.50 * vn(P[:, 0] * 16, P[:, 1] * 16, P[:, 2] * 16, seed + 2) + 0.32 * vn(P[:, 0] * 38, P[:, 1] * 38, P[:, 2] * 38, seed + 3)
				+ 0.18 * vn(P[:, 0] * 80, P[:, 1] * 80, P[:, 2] * 80, seed + 4))

	def field(P):
		b = soil(P)
		col = dark + (mid - dark) * np.clip((b - 0.22) / 0.5, 0, 1)[:, None]
		dry = np.clip((vn(P[:, 0] * 8, P[:, 1] * 8, P[:, 2] * 8, seed + 5) - 0.5) / 0.22, 0, 1) * np.clip(P[:, 0] / H0, 0.2, 1) * np.clip((b - 0.4) / 0.25, 0, 1)
		col = col * (1 - 0.6 * dry[:, None]) + light * 0.6 * dry[:, None]       # drier, paler earth on the raised bits
		col *= (1 + 1.5 * emboss(soil, P, eps=0.008))[:, None]
		pore = vn(P[:, 0] * 95, P[:, 1] * 95, P[:, 2] * 95, seed + 6)
		col *= (1 - 0.35 * np.clip((0.22 - pore) / 0.08, 0, 1))[:, None]        # small dark pores
		grain = vn(P[:, 0] * 95, P[:, 1] * 95, P[:, 2] * 95, seed + 7)
		col = col + (np.array([130, 112, 90.0]) - col) * (0.6 * np.clip((grain - 0.82) / 0.06, 0, 1))[:, None]   # a few lighter crumbs
		under = np.clip(1 - P[:, 0] / 0.02, 0, 1)[:, None] * 0.25
		return col * (1 - under)
	return m, b1.img(quadkit.paint_by_position(m, field, fill=tuple(mid)))


# ---------------------------------------------------------------- pelt strips
def strip(L, W0, fur_t, leather_t, centre, meander, seed, n_st=16):
	"""A strip of skin along y: fur on top (x up), leather underneath. Each cross-section is a flat loop of 12 corners:
	five across the fur, the rounded edge, five across the leather, the other edge. Its width wanders and narrows to
	rounded, slightly ragged ends, closed with small grid caps."""
	t_ = np.linspace(-1, 1, n_st); st = L / 2 * (0.55 * t_ + 0.45 * np.sin(np.pi * t_ / 2))   # stations closer together at the ends
	g = []
	for s in st:
		f = 2 * s / L
		end = math.sqrt(max(0.0, 1 - abs(f) ** 14)) * 0.18 + 0.82          # square ends, corners only eased
		w = W0 * end * (1 + 0.10 * (vn(np.array([s * 14]), np.array([0.3]), np.array([0.7]), seed)[0] - 0.5))
		cut = 0.0                                                              # (an angled cut folded the end faces)
		xc, zc = centre(s), meander(s)
		ring = []
		top = [(-0.90, 1.0), (-0.45, 1.0), (0.0, 1.0), (0.45, 1.0), (0.90, 1.0)]
		for u, _ in top:
			tuft = fur_t * (0.75 + 0.5 * vn(np.array([s * 40]), np.array([u * 3]), np.array([1.1]), seed + 1)[0])
			ring.append((u * w, tuft * (1 - 0.35 * u * u)))
		ring.append((w * (1.0 + 0.03), fur_t * 0.25))
		for u, _ in reversed(top):
			ring.append((u * w, -leather_t))
		ring.append((-w * (1.0 + 0.03), fur_t * 0.25))
		# feather-style ring order: (-w, 0) side first, then the top, then +w, then the bottom
		ring = [ring[-1]] + ring[:5] + [ring[5]] + ring[6:11]
		cup = lambda u: 0.006 * (u / w) ** 2                     # the edges lift a little: the strip lies cupped
		g.append([(xc + v + cup(u), s + cut * u, zc + u) for u, v in ring + [ring[0]]])
	g = np.array(g)
	ux = r1.steps(g[:, 3]); vy = r1.steps(g[n_st // 2])
	Wt, Ht = int(ux[-1]), int(vy[-1]); cell = 5
	m = quadkit.to_mesh([quadkit.skin(g, list(ux), list(vy)),
						 quadkit.cap(g[0, :12], (0, -1, 0), (Wt + 24, 10), 256.0, (0, 0, 1), (1, 0, 0)),     # thin ends: one row of
						 quadkit.cap(g[-1, :12], (0, 1, 0), (Wt + 24, 30), 256.0, (0, 0, 1), (1, 0, 0))])    # quads across the thickness
	quadkit.settle_peaks(m, 40.0)
	lo = m.tris.reshape(-1, 3)[:, 0].min(); m.tris = m.tris - np.array([lo, 0, 0])
	return m, lo


def pelt_field(centre, meander, W0, lo, base, root, tip, leather, blot, seed, hair_len, flank=None):
	def strands(P):
		return 0.7 * vn(P[:, 1] * (1 / hair_len), P[:, 2] * 150, P[:, 0] * 150, seed + 10) + 0.3 * vn(P[:, 1] * (2.5 / hair_len), P[:, 2] * 320, P[:, 0] * 320, seed + 15)

	def hair_height(P):
		return 0.5 * strands(P) + 0.5 * vn(P[:, 0] * 35, P[:, 1] * 20, P[:, 2] * 35, seed + 11)

	def field(P):
		xc = np.array([centre(s) for s in P[:, 1]]) - lo
		zr = (P[:, 2] - np.array([meander(s) for s in P[:, 1]])) / W0
		fur = (P[:, 0] - xc - 0.006 * np.clip(zr, -1, 1) ** 2) > 0.0     # measured from the strip's own cupped middle
		sd = strands(P)
		col = root + (base - root) * np.clip((sd - 0.10) / 0.45, 0, 1)[:, None]
		col = col + (tip - col) * np.clip((sd - 0.62) / 0.25, 0, 1)[:, None] * 0.6
		big = vn(P[:, 0] * 11, P[:, 1] * 11, P[:, 2] * 11, seed + 12)
		col *= (0.88 + 0.22 * big)[:, None]
		if flank is not None:
			col = flank(P, col)
		col *= (1 + 1.6 * emboss(hair_height, P, eps=0.005))[:, None]
		lb = vn(P[:, 0] * 30, P[:, 1] * 30, P[:, 2] * 30, seed + 13)
		lcol = leather * (0.94 + 0.08 * vn(P[:, 0] * 120, P[:, 1] * 120, P[:, 2] * 120, seed + 14))[:, None]
		lcol = lcol * (0.95 + 0.08 * lb)[:, None]              # fresh flesh side: yellow-tan, only a faint, fine mottle
		return np.where(fur[:, None], col, lcol)
	return field


def fox_pelt():
	centre = lambda s: 0.024 * max(0.0, (s - 0.05) / 0.11) ** 2 + 0.004 * math.sin(s / 0.05)
	meander = lambda s: 0.010 * math.sin(s / 0.07 + 0.6)
	m, lo = strip(0.32, 0.040, 0.010, 0.0022, centre, meander, 41, n_st=22)

	def flank(P, col):                                              # paler, creamier hair along one edge, where it was cut near the belly
		w = np.clip((P[:, 2] - 0.012 - 0.010 * np.sin(P[:, 1] / 0.07 + 0.6)) / 0.02, 0, 1)[:, None] * 0.45
		return col * (1 - w) + np.array([232, 196, 150.0]) * w
	field = pelt_field(centre, meander, 0.040, lo, np.array([214, 110, 42.0]), np.array([150, 64, 24.0]), np.array([240, 168, 92.0]),
					   np.array([206, 168, 108.0]), None, 41, 0.08)
	return m, b1.img(quadkit.paint_by_position(m, field, fill=(200, 110, 50)))


def deer_hide():
	centre = lambda s: 0.016 * math.exp(-((s + 0.03) / 0.05) ** 2) + 0.003 * math.sin(s / 0.04)
	meander = lambda s: 0.008 * math.sin(s / 0.09 - 0.4)
	m, lo = strip(0.36, 0.056, 0.007, 0.0025, centre, meander, 53)
	rng = np.random.default_rng(53)
	spots = []                                                     # loose rows of spots along the strip, like a whitetail's coat
	tries = 0                                                      # scattered, not in rows: random spots kept a spot's width apart
	while len(spots) < 6 and tries < 4000:                          # just a few, enough to tell it is deer
		tries += 1
		y, z, r = rng.uniform(-0.168, 0.168), rng.uniform(-0.040, 0.034), rng.uniform(0.006, 0.0115)
		if all(math.hypot(y - a, z - b) > (r + c) * 1.9 for a, b, c in spots):
			spots.append((y, z, r))
	spots = np.array(spots)

	def coat(P, col):
		zr = P[:, 2] - np.array([meander(s) for s in P[:, 1]])
		band = np.clip((zr - 0.040) / 0.014, 0, 1)[:, None] * 0.45           # darker band along one edge (toward the back)
		col = col * (1 - band) + np.array([92, 62, 40.0]) * band
		d = np.full(len(P), 9.0)
		for y, z, r in spots:
			d = np.minimum(d, np.hypot(P[:, 1] - y, zr - z) / r)
		d = d + 0.35 * (vn(P[:, 0] * 160, P[:, 1] * 160, P[:, 2] * 160, 57) - 0.5)
		w = np.clip((1.05 - d) / 0.3, 0, 1)[:, None] * 0.85
		return col * (1 - w) + np.array([236, 222, 196.0]) * w
	field = pelt_field(centre, meander, 0.056, lo, np.array([172, 112, 66.0]), np.array([104, 66, 40.0]), np.array([196, 160, 118.0]),
					   np.array([206, 168, 108.0]), None, 53, 0.06, coat)
	return m, b1.img(quadkit.paint_by_position(m, field, fill=(146, 106, 72)))


def main():
	items = [("Dirt: round clod of earth", *dirt()), ("Fox pelt: strip", *fox_pelt()), ("Deer hide: strip", *deer_hide())]
	for label, m, _ in items:
		_, _, bad, _, _ = quadkit.peaks(m, 40.0)
		quadkit.panelize(m, name=label); lo, hi = m.bounds()
		print(f"   size {np.round(hi - lo, 3)}, corners sticking out {len(bad)}, biggest face {m5.face_sizes(m):.1f}x typical")
		quadkit.smooth(m, crease_deg=80)
	for label, _, t in items:
		t.save(os.path.join(HERE, "preview", "variants", label.split(":")[0].lower().replace(" ", "_") + "_round3.png"))
	write_viewer(os.path.join(HERE, "preview", "variants", "resource_items4_viewer.html"), "Dirt, fox pelt, deer hide viewer", items)
	print("wrote viewer")


if __name__ == "__main__":
	main()
