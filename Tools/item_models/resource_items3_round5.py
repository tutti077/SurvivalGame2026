"""Fox and whitetail meat, round 5 (Mark 2026-12-06: "both the meats have nonogons? check our rules. the center piece
shouldn't be massive compared to all the others"). Jay feather is round 1's.
Round 4 closed the top (and the underside) with one many-sided face, cut into strips underneath - against rule 1
(every face four-sided) and far bigger than the faces round it. Now the sides stop a little lower and the top is closed
with a 4 x 4 grid of four-sided faces filled smoothly in from the edge and domed up, so the top faces are much the size
of the side faces. The underside is closed the same way, flat. The top grid's paint continues the sides' paint (each
edge cell takes the colour of the side face it meets), so the top still reads as one piece with the sides.
Everything else as round 4: lumpy, lopsided, uneven, fat and silverskin following the shape.
Run: python Tools/item_models/resource_items3_round5.py   Nothing is written to Assets."""
import math, os, sys
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import quadkit  # noqa: E402
import grapple_round1 as gr  # noqa: E402
import resource_items_round1 as r1  # noqa: E402
import resource_items2_round1 as b1  # noqa: E402
import resource_items3_round1 as m1  # noqa: E402
import resource_items3_round4 as m4  # noqa: E402
from make_viewer import write_viewer  # noqa: E402

PPM, CELL = 256.0, 9
LEVELS = [(0.00, 0.84), (0.07, 0.97), (0.24, 1.02), (0.44, 1.00), (0.62, 0.92), (0.76, 0.76)]
DOME = 0.24                                              # the top grid rises this much of the height above the last ring


def chunk(outline, height, lift, seed, base, deep, fat_side, fat_top, silver=0.0, amp=0.07):
	rng = np.random.default_rng(seed)
	n = len(outline)
	lumps = m4.lumpy(n, LEVELS, seed, amp); lumps[0] = 1.0
	g = []
	for i, (h, k) in enumerate(LEVELS):
		ring = []
		for j in range(n + 1):
			y, z = outline[j % n]
			s = k * lumps[i, j % n]
			ring.append((h * height + lift(s * y, s * z, h), s * y, s * z))
		g.append(ring)
	g = np.array(g)
	ux = r1.steps(np.array([[h * height * 1.4, 0, 0] for h, _ in LEVELS]))
	vy = r1.steps(np.array(outline + [outline[0]]))
	W, H = int(ux[-1]), int(vy[-1])
	k = n // 4
	top_at, bot_at = (W + 4, 4), (W + 4, 4 + k * CELL + 6)
	top = quadkit.grid_cap(g[-1, :n], (1, 0, 0), top_at, CELL, dome=DOME * height)
	bot = quadkit.grid_cap(g[0, :n], (-1, 0, 0), bot_at, CELL)
	m = quadkit.to_mesh([quadkit.skin(g, list(ux), list(vy)), top, bot])

	fib = m1.stretched_noise(rng, H, W, 12, 3); fib2 = m1.stretched_noise(rng, H, W, 26, 2); blot = gr.noise(rng, H, W, 3)
	mix = np.clip(fib[..., None] * 0.45 + fib2[..., None] * 0.30 + blot[..., None] * 0.25, 0, 1)
	col = deep * (1 - mix) + base * mix
	marb = m1.stretched_noise(rng, H, W, 20, 4)
	f = np.clip((marb - 0.80) / 0.12, 0, 1)[..., None] * 0.35
	col = col * (1 - f) + m4.FAT * f
	vv, uu = np.arange(H)[:, None] / H, np.arange(W)[None, :] / max(W - 1, 1)
	wob = 0.06 * np.sin(vv * 2 * math.pi * 5 + 1.0) + 0.04 * np.sin(vv * 2 * math.pi * 11)
	fa, fb = fat_side
	inside = np.clip(np.minimum(vv - fa, fb - vv) * H / 3.0, 0, 1)
	start = 0.45 + wob + 0.05 * np.sin(uu * 9)
	fatw = inside * np.clip((uu - start) * W / 1.5, 0, 1)                    # fat up the side to the top edge ...
	col = col * (1 - fatw[..., None]) + m4.FAT * (0.94 + 0.08 * gr.noise(rng, H, W, 4)[..., None]) * fatw[..., None]
	if silver:
		patch = gr.noise(rng, H, W, 3) * 0.7 + gr.noise(rng, H, W, 7) * 0.3
		sv = np.clip((patch - 0.60) / 0.10, 0, 1) * np.clip((uu - 0.35) / 0.2, 0, 1) * silver
		col = col * (1 - sv[..., None]) + m4.SILVER * sv[..., None]
	tex = np.zeros((256, 256, 3)) + deep
	tex[:H, :W] = col

	# the top grid: each cell is meat painted the same way; a cell on the edge takes the colour of the side face it meets,
	# and the fat carries on in from the edge where the side had fat at its top (fat_top of the way in)
	edge_col = col[:, -2]                                    # the side's last column, row by row round the chunk
	row_at = np.round(vy[:-1] + np.diff(vy) / 2).astype(int)
	def ring_index(i, j):                                    # which ring corner an edge cell sits against
		if j == 0: return i
		if i == k - 1: return k + j
		if j == k - 1: return 2 * k + (k - 1 - i)
		return 3 * k + (k - 1 - j)
	for i in range(k):
		for j in range(k):
			x0, y0 = top_at[0] + i * CELL, top_at[1] + j * CELL
			cell = deep * (1 - 0.5) + base * 0.5
			cell = cell * (0.92 + 0.16 * rng.random())
			n1 = m1.stretched_noise(rng, CELL, CELL, 3, 2)
			blk = cell[None, None, :] * (0.94 + 0.12 * n1[..., None])
			yy, xx = np.mgrid[0:CELL, 0:CELL] / (CELL - 1)
			w = np.zeros((CELL, CELL))                           # how close each pixel is to the side face it meets: the side's colour fades in from there
			sides = [(j == 0, 1 - yy), (i == k - 1, xx), (j == k - 1, yy), (i == 0, 1 - xx)]
			for on, d in sides:
				if on: w = np.maximum(w, np.clip((d - 0.35) / 0.65, 0, 1) ** 1.5)
			if w.any():
				r = row_at[ring_index(i, j) % n]
				blk = blk * (1 - w[..., None]) + edge_col[r][None, None, :] * w[..., None]
			tex[y0:y0 + CELL, x0:x0 + CELL] = blk
	cy0, cx0 = bot_at[1], bot_at[0]
	tex[cy0:cy0 + k * CELL, cx0:cx0 + k * CELL] = (deep * 0.6 + base * 0.4) * 0.85   # the underside, where it lay
	quadkit.settle_peaks(m, 35.0)
	lo = m.tris.reshape(-1, 3)[:, 0].min(); m.tris = m.tris - np.array([lo, 0, 0])
	return m, b1.img(tex)


def fox():
	out = m4.outline_from([(-0.074, -0.050), (0.010, -0.058), (0.080, -0.040), (0.040, 0.020), (0.006, 0.068), (-0.040, 0.030)])
	lift = lambda y, z, h: -h ** 1.4 * 0.038 * float(np.clip((z + 0.04) / 0.11, 0, 1)) + 0.006 * h * math.sin(y / 0.03)
	return chunk(out, 0.085, lift, 5, np.array([214, 98, 66.0]), np.array([156, 48, 36.0]), (0.70, 0.98), 0.20, amp=0.09)


def whitetail():
	out = m4.outline_from([(-0.132, -0.010), (-0.090, -0.046), (0.000, -0.052), (0.100, -0.040), (0.138, 0.006), (0.090, 0.046), (-0.010, 0.050), (-0.100, 0.036)])
	lift = lambda y, z, h: h * h * (-0.007 * math.exp(-((z - 0.006) / 0.012) ** 2) - 0.010 * (y + 0.135) / 0.27)
	return chunk(out, 0.074, lift, 9, np.array([170, 52, 56.0]), np.array([104, 22, 30.0]), (0.08, 0.40), 0.16, silver=0.5, amp=0.07)


def face_sizes(m):
	t = m.tris; a = np.linalg.norm(np.cross(t[:, 1] - t[:, 0], t[:, 2] - t[:, 0]), axis=1) / 2
	q = a[0::2] + a[1::2]
	return q.max() / np.median(q)


def main():
	fx, ft = fox(); wt, wtt = whitetail(); jf, jft, _ = m1.feather()
	for nm, m in (("fox meat", fx), ("whitetail meat", wt)):
		_, _, bad, _, _ = quadkit.peaks(m, 40.0)
		quadkit.panelize(m, name=nm); lo, hi = m.bounds()
		print(f"   size {np.round(hi - lo, 3)}, corners sticking out {len(bad)}, biggest face is {face_sizes(m):.1f}x the typical one")
		quadkit.smooth(m, crease_deg=75)
	quadkit.panelize(jf, quiet=True)
	write_viewer(os.path.join(HERE, "preview", "variants", "resource_items3_viewer.html"), "Fox meat, whitetail meat, jay feather viewer",
				 [("Fox meat", fx, ft, 1.0, 0.03), ("Whitetail meat", wt, wtt, 1.0, 0.03), ("Jay feather", jf, jft)])
	print("wrote viewer")


if __name__ == "__main__":
	main()
