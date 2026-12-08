"""Fox meat and whitetail meat, round 2 (Mark 2026-12-06: "Can you make them look like chunks of meat with no bone?
distinct shapes please"). Jay feather is round 1's.
Two raw chunks of meat, built the way the approved animal fat slab is (a hand-cut outline swept up through a few
levels that bulge and lean, a top that is not level, soft shading), and shaped so they can't be mistaken for each other:
  Fox meat      - a small, thick wedge (17 x 13 cm): a three-cornered lump, tall at the back and sloping down to a thin
                  front edge. Orange-red, a thin pale rind of fat along its back.
  Whitetail     - a long venison loin (27 x 11 cm): a rounded log of lean meat, domed on top, deep dark red, a white
                  cap of fat and silver skin running the length of one side.
Grain: the fibres run across the top in one direction and down the sides; a little marbling; the underside a shade
darker where it lay. Flat four-sided panels on whole pixels, no corner sticking out, no stray triangles (MODEL_RULES.md).
Run: python Tools/item_models/resource_items3_round2.py   Nothing is written to Assets."""
import math, os, sys
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import quadkit  # noqa: E402
import grapple_round1 as gr  # noqa: E402
import resource_items_round1 as r1  # noqa: E402
import resource_items2_round1 as b1  # noqa: E402
import resource_items3_round1 as m1  # noqa: E402
import resource_items_view as v1  # noqa: E402
from make_viewer import write_viewer  # noqa: E402

PPM = 256.0
FAT = np.array([250, 238, 222.0])


def chunk(outline, heights, scale, lift, seed, base, deep, fat_from, fat_to, fat_reach, grain_deg, extra=None):
	"""outline: (y, z) points round the chunk; heights: levels (m); scale: how wide each level is; lift(y, z, level 0..1)
	-> how much that point rises (the top is not level). fat_from..fat_to: the stretch of the outline (0..1 round it)
	that carries fat, reaching fat_reach (0..1) up the side."""
	rng = np.random.default_rng(seed)
	n = len(outline)
	loop = outline + [outline[0]]
	g = []
	for i, (x, k) in enumerate(zip(heights, scale)):
		lv = i / (len(heights) - 1)
		ring = []
		for j, (y, z) in enumerate(loop):
			a = 2 * math.pi * (j % n) / n
			bulge = 1 + 0.025 * math.sin(2 * a + 1.9 * i + seed)
			ring.append((x + lift(y, z, lv), k * bulge * y, k * bulge * z))
		g.append(ring)
	g = np.array(g)
	ux = r1.steps(g[:, int(np.argmax([math.hypot(*p) for p in outline]))][:, [0]] * np.array([[1.0]]) * 1.0) if False else r1.steps(np.array(heights)[:, None] * np.array([[1.0, 0, 0]]) * 1.25)
	vy = r1.steps(np.array(loop)); W, H = int(ux[-1]), int(vy[-1])
	caps = [(W + 70.0, 64.0), (W + 70.0, 192.0)]
	parts = [quadkit.skin(g, list(ux), list(vy)), quadkit.cap(g[0, :n], (-1, 0, 0), caps[0], PPM, (0, 1, 0), (0, 0, 1)), quadkit.cap(g[-1, :n], (1, 0, 0), caps[1], PPM, (0, 1, 0), (0, 0, 1))]
	m = quadkit.to_mesh(parts)

	def meat(h, w, along):
		fib = m1.stretched_noise(rng, h, w, 10, along); fib2 = m1.stretched_noise(rng, h, w, 22, max(2, along // 2))
		blot = gr.noise(rng, h, w, 3)
		mix = np.clip(fib[..., None] * 0.45 + fib2[..., None] * 0.30 + blot[..., None] * 0.25, 0, 1)
		c = deep * (1 - mix) + base * mix
		marb = m1.stretched_noise(rng, h, w, 18, along + 4)
		f = np.clip((marb - 0.80) / 0.12, 0, 1)[..., None] * 0.35
		return c * (1 - f) + FAT * f

	tex = np.zeros((256, 256, 3)) + deep
	side = meat(W, H, 5).transpose(1, 0, 2)                     # fibres run down the sides (along the height)
	vv = np.arange(H)[:, None] / H
	uu = np.arange(W)[None, :] / max(W - 1, 1)
	inside = ((vv >= fat_from) & (vv <= fat_to)).astype(float)
	edge = np.minimum(np.clip((vv - fat_from) * H / 3, 0, 1), np.clip((fat_to - vv) * H / 3, 0, 1))   # soft ends of the fat cap
	line = 1 - fat_reach + 0.10 * np.sin(vv * H / 4.0) + 0.06 * np.sin(vv * H / 1.7 + 1.0)   # the fat's lower edge wanders
	fatw = (inside * edge * np.clip((uu - line) * W / 1.5, 0, 1))[..., None]                      # fat along the top of that side, under the rim
	fatc = FAT * (0.94 + 0.08 * gr.noise(rng, H, W, 4)[..., None])
	tex[:H, :W] = side * (1 - fatw) + fatc * fatw
	top = meat(128, 128, 7)
	if grain_deg:                                               # turn the grain on the top
		yy, xx = np.mgrid[0:128, 0:128]
		c, s = math.cos(math.radians(grain_deg)), math.sin(math.radians(grain_deg))
		sy = np.clip(((yy - 64) * c - (xx - 64) * s + 64).astype(int), 0, 127); sx = np.clip(((yy - 64) * s + (xx - 64) * c + 64).astype(int), 0, 127)
		top = top[sy, sx]
	tex[128:256, W + 6:W + 134] = top
	tex[0:128, W + 6:W + 134] = meat(128, 128, 7) * 0.84         # the underside, where it lay
	if extra: extra(tex, W, H, rng)
	quadkit.settle_peaks(m, 35.0)
	lo = m.tris.reshape(-1, 3)[:, 0].min(); m.tris = m.tris - np.array([lo, 0, 0])
	return m, b1.img(tex)


def round_outline(n, half_y, half_z, wob, seed):
	out = []
	for j in range(n):
		a = 2 * math.pi * (j + 0.5) / n
		k = 1 + wob * (math.sin(3 * a + seed) * 0.6 + math.sin(5 * a - seed) * 0.4)
		out.append((half_y * k * math.cos(a), half_z * k * math.sin(a)))
	return out


def fox():
	# a three-cornered wedge: tall at the back (z < 0), sloping to a thin front edge (z > 0)
	out = []
	corners = [(-0.078, -0.052), (0.082, -0.046), (0.010, 0.074)]
	for i in range(3):
		(y0, z0), (y1, z1) = corners[i], corners[(i + 1) % 3]
		for t in (0.0, 0.25, 0.5, 0.75):
			y, z = y0 + (y1 - y0) * t, z0 + (z1 - z0) * t
			cy, cz = sum(c[0] for c in corners) / 3, sum(c[1] for c in corners) / 3
			pull = 0.86 if t == 0.0 else 1.0 + 0.04 * math.sin(math.pi * t)   # corners rounded in, sides bowed out
			out.append((cy + (y - cy) * pull, cz + (z - cz) * pull))
	lift = lambda y, z, lv: -lv ** 1.5 * 0.042 * np.clip((z + 0.05) / 0.12, 0, 1)   # the top slopes down toward the front
	return chunk(out, [0.0, 0.008, 0.030, 0.056, 0.080, 0.090], [0.95, 1.0, 1.02, 1.0, 0.94, 0.84], lift, 5,
				 np.array([214, 98, 66.0]), np.array([156, 48, 36.0]), 0.0, 0.30, 0.38, 30)


def whitetail():
	out = round_outline(16, 0.135, 0.050, 0.04, 2.0)
	lift = lambda y, z, lv: lv ** 2 * (0.012 * math.cos(math.pi * y / 0.27) - 0.010 * abs(z) / 0.05)   # domed, rounded over the top
	return chunk(out, [0.0, 0.008, 0.026, 0.046, 0.064, 0.074], [0.94, 1.0, 1.02, 0.99, 0.90, 0.72], lift, 9,
				 np.array([170, 52, 56.0]), np.array([104, 22, 30.0]), 0.08, 0.42, 0.42, 90)


def main():
	fx, ft = fox(); wt, wtt = whitetail(); jf, jft, _ = m1.feather()
	for nm, m in (("fox meat", fx), ("whitetail meat", wt)):
		_, _, bad, _, _ = quadkit.peaks(m, 40.0)
		quadkit.panelize(m, name=nm); lo, hi = m.bounds(); print(f"   size {np.round(hi - lo, 3)}, corners sticking out {len(bad)}")
		quadkit.smooth(m, crease_deg=62)
	quadkit.panelize(jf, quiet=True)
	write_viewer(os.path.join(HERE, "preview", "variants", "resource_items3_viewer.html"), "Fox meat, whitetail meat, jay feather viewer",
				 [("Fox meat: a thick wedge", fx, ft, 1.0, 0.07), ("Whitetail meat: a loin", wt, wtt, 1.0, 0.07), ("Jay feather", jf, jft),
				  v1.obj_item("fox_meat", "fox_meat", "Fox meat, in game now"), v1.obj_item("whitetail_meat", "whitetail_meat", "Whitetail meat, in game now")])
	print("wrote viewer")


if __name__ == "__main__":
	main()
