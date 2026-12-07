"""Dirt, fox pelt and deer hide, round 2: the fur is long soft streaks lying one way instead of spots; the dirt's top is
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
Run: python Tools/item_models/resource_items4_round2.py   Nothing is written to Assets."""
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
D_LEVELS = [(0.0, 0.52), (0.0, 0.96), (0.05, 1.0), (0.15, 0.99), (0.28, 0.94), (0.42, 0.85), (0.56, 0.73), (0.69, 0.58), (0.80, 0.42), (0.88, 0.27)]


def dirt():
	n, height, seed = 24, 0.10, 31
	out = m4.outline_from([(0.150, 0.000), (0.108, 0.104), (0.004, 0.142), (-0.104, 0.100), (-0.152, -0.006), (-0.098, -0.110), (0.010, -0.140), (0.112, -0.096)], n)
	lumps = m4.lumpy(n, D_LEVELS, seed, 0.06); lumps[0] = 1.0; lumps[1] = 1.0
	shift = np.array([0.022, -0.016])                                # the top is off to one side
	g = []
	for i, (h, k) in enumerate(D_LEVELS):
		row = []
		for j in range(n + 1):
			y, z = out[j % n]; s = k * lumps[i, j % n]
			row.append((h * height, s * y + shift[0] * h * h, s * z + shift[1] * h * h))
		g.append(row)
	g = np.array(g)
	prof = np.array([[h * height, k * 0.146, 0] for h, k in D_LEVELS])
	ux = r1.steps(prof); vy = r1.steps(np.array([(0, y, z) for y, z in out + [out[0]]]))
	W, H = int(ux[-1]), int(vy[-1]); cell = 8; k = n // 4
	m = quadkit.to_mesh([quadkit.skin(g, list(ux), list(vy)),
						 quadkit.grid_cap(g[-1, :n], (1, 0, 0), (W + 4, 4), cell, dome=0.10 * height),
						 quadkit.grid_cap(g[0, :n], (-1, 0, 0), (W + 4, 8 + k * cell), cell)])
	# clods: push the surface in and out a few mm, from a point under the middle, keeping the base flat on the ground
	T = m.tris.reshape(-1, 3)
	c = np.array([-0.06, 0.0, 0.0]); d = T - c; d /= np.linalg.norm(d, axis=1, keepdims=True)
	amt = 0.010 * (vn(T[:, 0] * 22, T[:, 1] * 22, T[:, 2] * 22, seed) - 0.5) + 0.004 * (vn(T[:, 0] * 50, T[:, 1] * 50, T[:, 2] * 50, seed + 1) - 0.5)
	base = T[:, 0] < 1e-6
	d[base, 0] = 0
	T = T + d * amt[:, None]
	m.tris = T.reshape(-1, 3, 3)
	quadkit.settle_peaks(m, 35.0)
	lo = m.tris.reshape(-1, 3)[:, 0].min(); m.tris = m.tris - np.array([lo, 0, 0])

	dark, mid, dry = np.array([58, 41, 28.0]), np.array([100, 72, 47.0]), np.array([138, 106, 74.0])

	def bump(P):
		return (0.55 * vn(P[:, 0] * 30, P[:, 1] * 30, P[:, 2] * 30, seed + 2) + 0.30 * vn(P[:, 0] * 75, P[:, 1] * 75, P[:, 2] * 75, seed + 3)
				+ 0.15 * vn(P[:, 0] * 170, P[:, 1] * 170, P[:, 2] * 170, seed + 4))

	def field(P):
		b = bump(P)
		col = dark + (mid - dark) * np.clip((b - 0.25) / 0.5, 0, 1)[:, None]
		top = np.clip(P[:, 0] / height, 0, 1)
		drypatch = np.clip((vn(P[:, 0] * 9, P[:, 1] * 9, P[:, 2] * 9, seed + 5) - 0.45) / 0.25, 0, 1) * (0.3 + 0.7 * top) * np.clip((b - 0.35) / 0.3, 0, 1)
		col = col * (1 - drypatch[:, None] * 0.8) + dry * drypatch[:, None] * 0.8
		col *= (1 + 3.2 * emboss(bump, P, eps=0.006))[:, None]                 # clods and crumbs catch the light on top, shadow under
		col *= (0.72 + 0.28 * np.clip((b - 0.2) / 0.45, 0, 1))[:, None]   # damp, darker hollows between them
		g1 = vn(P[:, 0] * 330, P[:, 1] * 330, P[:, 2] * 330, seed + 6)
		col = np.where((g1 > 0.90)[:, None], np.array([150, 132, 108.0]) * (0.9 + 0.2 * b[:, None]), col)   # pale grains
		g2 = vn(P[:, 0] * 280, P[:, 1] * 280, P[:, 2] * 280, seed + 7)
		col = np.where((g2 > 0.91)[:, None], np.array([34, 24, 17.0]), col)                                  # dark bits
		under = np.clip(1 - P[:, 0] / 0.012, 0, 1)[:, None] * 0.25
		return col * (1 - under)
	return m, b1.img(quadkit.paint_by_position(m, field, fill=tuple(mid)))


# ---------------------------------------------------------------- pelt strips
def strip(L, W0, fur_t, leather_t, centre, meander, seed, n_st=16):
	"""A strip of skin along y: fur on top (x up), leather underneath. Each cross-section is a flat loop of 12 corners:
	five across the fur, the rounded edge, five across the leather, the other edge. Its width wanders and narrows to
	rounded, slightly ragged ends, closed with small grid caps."""
	st = np.linspace(-L / 2, L / 2, n_st)
	g = []
	for s in st:
		f = 2 * s / L
		end = math.sqrt(max(0.0, 1 - abs(f) ** 6)) * 0.62 + 0.38
		w = W0 * end * (1 + 0.16 * (vn(np.array([s * 14]), np.array([0.3]), np.array([0.7]), seed)[0] - 0.5))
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
		g.append([(xc + v + cup(u), s, zc + u) for u, v in ring + [ring[0]]])
	g = np.array(g)
	ux = r1.steps(g[:, 3]); vy = r1.steps(g[n_st // 2])
	Wt, Ht = int(ux[-1]), int(vy[-1]); cell = 5
	m = quadkit.to_mesh([quadkit.skin(g, list(ux), list(vy)),
						 quadkit.cap(g[0, :12], (0, -1, 0), (Wt + 24, 10), 256.0, (0, 0, 1), (1, 0, 0)),     # thin ends: one row of
						 quadkit.cap(g[-1, :12], (0, 1, 0), (Wt + 24, 30), 256.0, (0, 0, 1), (1, 0, 0))])    # quads across the thickness
	quadkit.settle_peaks(m, 40.0)
	lo = m.tris.reshape(-1, 3)[:, 0].min(); m.tris = m.tris - np.array([lo, 0, 0])
	return m, lo


def pelt_field(centre, lo, base, root, tip, leather, blot, seed, hair_len, flank=None):
	def strands(P):
		return 0.7 * vn(P[:, 1] * (1 / hair_len), P[:, 2] * 150, P[:, 0] * 150, seed + 10) + 0.3 * vn(P[:, 1] * (2.5 / hair_len), P[:, 2] * 320, P[:, 0] * 320, seed + 15)

	def hair_height(P):
		return 0.5 * strands(P) + 0.5 * vn(P[:, 0] * 35, P[:, 1] * 20, P[:, 2] * 35, seed + 11)

	def field(P):
		xc = np.array([centre(s) for s in P[:, 1]]) - lo
		fur = (P[:, 0] - xc) > 0.0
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
		w = np.clip((lb - 0.55) / 0.2, 0, 1)[:, None] * 0.6
		lcol = lcol * (1 - w) + blot * w
		return np.where(fur[:, None], col, lcol)
	return field


def fox_pelt():
	centre = lambda s: 0.024 * max(0.0, (s - 0.05) / 0.11) ** 2 + 0.004 * math.sin(s / 0.05)
	meander = lambda s: 0.010 * math.sin(s / 0.07 + 0.6)
	m, lo = strip(0.32, 0.040, 0.010, 0.0022, centre, meander, 41, n_st=22)

	def flank(P, col):                                              # paler, creamier hair along one edge, where it was cut near the belly
		w = np.clip((P[:, 2] - 0.012 - 0.010 * np.sin(P[:, 1] / 0.07 + 0.6)) / 0.02, 0, 1)[:, None] * 0.45
		return col * (1 - w) + np.array([232, 196, 150.0]) * w
	field = pelt_field(centre, lo, np.array([214, 110, 42.0]), np.array([150, 64, 24.0]), np.array([240, 168, 92.0]),
					   np.array([226, 204, 178.0]), np.array([200, 160, 136.0]), 41, 0.08, flank)
	return m, b1.img(quadkit.paint_by_position(m, field, fill=(200, 110, 50)))


def deer_hide():
	centre = lambda s: 0.016 * math.exp(-((s + 0.03) / 0.05) ** 2) + 0.003 * math.sin(s / 0.04)
	meander = lambda s: 0.008 * math.sin(s / 0.09 - 0.4)
	m, lo = strip(0.36, 0.056, 0.007, 0.0025, centre, meander, 53)
	field = pelt_field(centre, lo, np.array([146, 106, 72.0]), np.array([96, 68, 46.0]), np.array([184, 156, 120.0]),
					   np.array([228, 208, 184.0]), np.array([196, 164, 140.0]), 53, 0.06)
	return m, b1.img(quadkit.paint_by_position(m, field, fill=(146, 106, 72)))


def main():
	items = [("Dirt: rounded mound of loose earth", *dirt()), ("Fox pelt: strip", *fox_pelt()), ("Deer hide: strip", *deer_hide())]
	for label, m, _ in items:
		_, _, bad, _, _ = quadkit.peaks(m, 40.0)
		quadkit.panelize(m, name=label); lo, hi = m.bounds()
		print(f"   size {np.round(hi - lo, 3)}, corners sticking out {len(bad)}, biggest face {m5.face_sizes(m):.1f}x typical")
		quadkit.smooth(m, crease_deg=80)
	for label, _, t in items:
		t.save(os.path.join(HERE, "preview", "variants", label.split(":")[0].lower().replace(" ", "_") + "_round2.png"))
	write_viewer(os.path.join(HERE, "preview", "variants", "resource_items4_viewer.html"), "Dirt, fox pelt, deer hide viewer", items)
	print("wrote viewer")


if __name__ == "__main__":
	main()
