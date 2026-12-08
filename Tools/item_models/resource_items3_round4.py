"""Fox and whitetail meat, round 4 (Mark 2026-12-06: "the top of the meat is still unconnected from the sides. meats are
too perfect"). Jay feather is round 1's.
Connected: until now each chunk was a band of sides with a separate flat lid on top, painted from a different picture,
so the top read as a stuck-on piece. Now the sides carry on up and close over the top in one skin - the top is just
the upper part of the same painting, so grain, fat and silverskin run over the edge without a break. Only the
underside, where the meat lies, is a flat face (as it would be).
Less perfect: every corner of the skin is pushed in or out by its own slow lumps, so no two sides match, the outline
is lopsided, the top is uneven, one end sags lower than the other, and an edge is torn thinner where it was cut free.
The fat follows the shape (a wandering strip along one side and over part of the top), the grain runs along the meat,
the whitetail carries fewer, bigger patches of silverskin.
Flat four-sided panels on whole pixels, no corner sticking out, no stray triangles. Run: python Tools/item_models/resource_items3_round4.py"""
import math, os, sys
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import quadkit  # noqa: E402
import grapple_round1 as gr  # noqa: E402
import resource_items_round1 as r1  # noqa: E402
import resource_items2_round1 as b1  # noqa: E402
import resource_items3_round1 as m1  # noqa: E402
import resource_items3_round3 as m3  # noqa: E402
from make_viewer import write_viewer  # noqa: E402

PPM = 256.0
FAT = np.array([248, 234, 216.0])
SILVER = np.array([216, 212, 220.0])
# levels from the underside up: (height as a fraction of the chunk's, width as a fraction) - the last ones close over the top
LEVELS = [(0.00, 0.80), (0.06, 0.97), (0.22, 1.02), (0.42, 1.00), (0.60, 0.93), (0.75, 0.80), (0.87, 0.62), (0.95, 0.40), (1.00, 0.16)]


def lumpy(n, levels, seed, amp):
	"""Slow lumps, different for every corner of the skin: a few waves round the chunk that also change with height."""
	rng = np.random.default_rng(seed)
	waves = [(rng.integers(1, 4), rng.uniform(0.6, 2.2), rng.uniform(0, 2 * math.pi), rng.uniform(0.4, 1.0)) for _ in range(4)]
	out = np.zeros((len(levels), n))
	for i, (h, _) in enumerate(levels):
		for j in range(n):
			a = 2 * math.pi * j / n
			out[i, j] = sum(w * math.sin(k * a + f * h * math.pi + p) for k, f, p, w in waves) / 2.0
	return 1 + amp * out


def chunk(outline, height, lift, seed, base, deep, fat_side, fat_top, silver=0.0, amp=0.07):
	"""outline: (y, z) round the chunk; height (m); lift(y, z, h) -> extra rise of that point; fat_side: (from, to) of the
	way round (0..1) that carries fat up the side; fat_top: how far over the top it reaches (0..1)."""
	rng = np.random.default_rng(seed)
	n = len(outline)
	def folds(o):                                            # does the flat underside, cut into strips from this start, fold over itself?
		ring = np.array([(0.0, y, z) for y, z in o])
		t, _ = quadkit.cap(ring, (-1, 0, 0), (0, 0), PPM, (0, 1, 0), (0, 0, 1))
		return any(np.cross(tr[1] - tr[0], tr[2] - tr[0])[0] > 1e-12 for tr in t)
	for r0 in range(n):                                      # start the outline where its strips run cleanly
		if not folds(outline[r0:] + outline[:r0]):
			outline = outline[r0:] + outline[:r0]; break
	lumps = lumpy(n, LEVELS, seed, amp)
	lumps[0] = 1.0                                           # the underside's edge stays the plain outline, so the flat underside never folds over itself
	g = []
	for i, (h, k) in enumerate(LEVELS):
		ring = []
		for j in range(n + 1):
			y, z = outline[j % n]
			s = k * lumps[i, j % n]
			ring.append((h * height + lift(s * y, s * z, h), s * y, s * z))   # the lift reads where the point really is, so the top closes without a pucker
		g.append(ring)
	g = np.array(g)
	ux = r1.steps(np.array([[h * height * 1.4, 0, 0] for h, _ in LEVELS]))   # whole pixels up the sides and over the top
	vy = r1.steps(np.array(outline + [outline[0]]))
	W, H = int(ux[-1]), int(vy[-1])
	caps = [(W + 66.0, 64.0), (W + 66.0, 150.0)]
	parts = [quadkit.skin(g, list(ux), list(vy)), quadkit.cap(g[0, :n], (-1, 0, 0), caps[0], PPM, (0, 1, 0), (0, 0, 1)),
			 quadkit.cap(g[-1, :n], (1, 0, 0), caps[1], PPM, (0, 1, 0), (0, 0, 1))]
	m = quadkit.to_mesh(parts)

	fib = m1.stretched_noise(rng, H, W, 12, 3); fib2 = m1.stretched_noise(rng, H, W, 26, 2); blot = gr.noise(rng, H, W, 3)
	mix = np.clip(fib[..., None] * 0.45 + fib2[..., None] * 0.30 + blot[..., None] * 0.25, 0, 1)
	col = deep * (1 - mix) + base * mix
	marb = m1.stretched_noise(rng, H, W, 20, 4)
	col = col * (1 - np.clip((marb - 0.80) / 0.12, 0, 1)[..., None] * 0.35) + FAT * np.clip((marb - 0.80) / 0.12, 0, 1)[..., None] * 0.35
	vv, uu = np.arange(H)[:, None] / H, np.arange(W)[None, :] / max(W - 1, 1)
	wob = 0.06 * np.sin(vv * 2 * math.pi * 5 + 1.0) + 0.04 * np.sin(vv * 2 * math.pi * 11)
	fa, fb = fat_side
	inside = np.clip(np.minimum(vv - fa, fb - vv) * H / 3.0, 0, 1)           # soft ends of the fat strip
	start = 0.38 + wob + 0.05 * np.sin(uu * 9)                               # it starts a little way up the side ...
	stop = 0.38 + fat_top + wob                                              # ... and reaches over part of the top
	fatw = inside * np.clip((uu - start) * W / 1.5, 0, 1) * np.clip((stop - uu) * W / 1.5, 0, 1)
	col = col * (1 - fatw[..., None]) + FAT * (0.94 + 0.08 * gr.noise(rng, H, W, 4)[..., None]) * fatw[..., None]
	if silver:
		patch = gr.noise(rng, H, W, 3) * 0.7 + gr.noise(rng, H, W, 7) * 0.3
		sv = np.clip((patch - 0.60) / 0.10, 0, 1) * np.clip((uu - 0.35) / 0.2, 0, 1) * silver
		col = col * (1 - sv[..., None]) + SILVER * sv[..., None]
	tex = np.zeros((256, 256, 3)) + deep
	tex[:H, :W] = col
	tex[0:128, W + 2:W + 130] = (deep * 0.6 + base * 0.4) * 0.85                # the underside, where it lay
	tex[128:172, W + 44:W + 88] = col[:, -1].mean(0)                             # the tiny closing facet on top: the colour round it
	quadkit.settle_peaks(m, 35.0)
	lo = m.tris.reshape(-1, 3)[:, 0].min(); m.tris = m.tris - np.array([lo, 0, 0])
	return m, b1.img(tex)


def outline_from(points, n=16):
	"""A closed outline through the given corners, rounded, n points, spaced evenly round it."""
	P = np.array(points, float); m = len(P); dense = []
	for i in range(m):
		p0, p1, p2, p3 = P[i - 1], P[i], P[(i + 1) % m], P[(i + 2) % m]
		for t in np.linspace(0, 1, 12, endpoint=False):
			dense.append(0.5 * ((2 * p1) + (-p0 + p2) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t * t + (-p0 + 3 * p1 - 3 * p2 + p3) * t ** 3))
	dense = np.array(dense)
	seg = np.linalg.norm(np.diff(np.vstack([dense, dense[:1]]), axis=0), axis=1); cum = np.concatenate([[0], np.cumsum(seg)])
	return [tuple(dense[np.searchsorted(cum, d, side="right") - 1]) for d in np.linspace(0, cum[-1], n, endpoint=False)]


def fox():
	out = outline_from([(-0.074, -0.050), (0.010, -0.058), (0.080, -0.040), (0.040, 0.020), (0.006, 0.068), (-0.040, 0.030)])
	lift = lambda y, z, h: -h ** 1.4 * 0.038 * float(np.clip((z + 0.04) / 0.11, 0, 1)) + 0.006 * h * math.sin(y / 0.03)   # slopes to a thinner front
	return chunk(out, 0.085, lift, 5, np.array([214, 98, 66.0]), np.array([156, 48, 36.0]), (0.70, 0.98), 0.20, amp=0.09)


def whitetail():
	out = outline_from([(-0.132, -0.010), (-0.090, -0.046), (0.000, -0.052), (0.100, -0.040), (0.138, 0.006), (0.090, 0.046), (-0.010, 0.050), (-0.100, 0.036)])
	lift = lambda y, z, h: h * h * (-0.007 * math.exp(-((z - 0.006) / 0.012) ** 2) - 0.010 * (y + 0.135) / 0.27)   # a muscle groove; sags toward one end
	return chunk(out, 0.074, lift, 9, np.array([170, 52, 56.0]), np.array([104, 22, 30.0]), (0.08, 0.40), 0.16, silver=0.5, amp=0.07)


def main():
	fx, ft = fox(); wt, wtt = whitetail(); jf, jft, _ = m1.feather(); pw, pwt = m3.whitetail()
	for nm, m in (("fox meat", fx), ("whitetail meat", wt)):
		_, _, bad, _, _ = quadkit.peaks(m, 40.0)
		quadkit.panelize(m, name=nm); lo, hi = m.bounds(); print(f"   size {np.round(hi - lo, 3)}, corners sticking out {len(bad)}")
		quadkit.smooth(m, crease_deg=75)
	quadkit.panelize(jf, quiet=True); quadkit.panelize(pw, quiet=True); quadkit.smooth(pw, crease_deg=40)
	write_viewer(os.path.join(HERE, "preview", "variants", "resource_items3_viewer.html"), "Fox meat, whitetail meat, jay feather viewer",
				 [("Fox meat", fx, ft, 1.0, 0.03), ("Whitetail meat", wt, wtt, 1.0, 0.03), ("Jay feather", jf, jft), ("Previous whitetail", pw, pwt, 1.0, 0.02)])
	print("wrote viewer")


if __name__ == "__main__":
	main()
