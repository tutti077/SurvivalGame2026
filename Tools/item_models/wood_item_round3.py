"""Wood item round 3 (Mark 2026-12-06: "do a split log, make it actually split into like 1/4 shapes. Also make the rings
on the quarter moon shaped sides get kinda perfectly cut in quarters. I'm not a big fan of the interior elm wood
texture on this, what have we used elsewhere? It should be aligned across the cut tree ... the wood walls etc.").
A quarter of a log, split twice through the heart, built under MODEL_RULES.md (flat four-sided panels on whole pixels):
- cross-section: the heart at the corner, two flat split faces at right angles (30 px each), bark round the quarter
  arc in four panels of 12 px (a 16-sided log of 0.12 m radius, quartered);
- the two ends are quarter discs whose rings are a true quarter of the cut elm's end grain (elm_endgrain_v76.png, the
  same picture the felled tree and its stump show), with the ring centre exactly on the heart corner;
- the inside of the wood uses the cut elm's own colours (Mark: "I really like the colors of the 1 cut elm ... use those
  for all of the wood pieces"): the ends are its rings untouched, and the split faces are painted from the same six
  colours with the grain along the log - golden wood, a little darker toward the heart, a few brown streaks.
  ELM_RAMP below is the palette for every place the inside of this wood shows;
- bark is the Clover Hills log's (elm_bark_v76.png).
Run: python Tools/item_models/wood_item_round3.py   ->  preview/variants/wood_item_viewer.html   Nothing is written to Assets."""
import math, os, sys
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, HERE)
import quadkit  # noqa: E402
import wood_item_round2 as r2  # noqa: E402
import wood_item_view as old  # noqa: E402
from make_viewer import write_viewer  # noqa: E402

PPM = 256.0
# The inside of the wood, from the pith's dark brown to the palest ring: the six colours of the cut elm's end grain
# (elm_endgrain_v76.png). Mark 2026-12-06, after seeing every wood texture side by side: "I really like the colors of
# the 1 cut elm, can you use those for all of the wood pieces coloration?" (this replaced the paler slab-photo shades).
ELM_RAMP = np.array([(118, 86, 56), (146, 110, 72), (170, 132, 88), (190, 152, 104), (208, 172, 122), (224, 192, 142)], float)


def elm(t):
	"""Shade of elm for t in 0 (dark streak) .. 1 (palest sapwood); t may be an array."""
	t = np.clip(np.asarray(t, float), 0, 1) * (len(ELM_RAMP) - 1)
	i = np.minimum(t.astype(int), len(ELM_RAMP) - 2); f = (t - i)[..., None]
	return ELM_RAMP[i] * (1 - f) + ELM_RAMP[i + 1] * f


def split_face(seed, rows=30, cols=256):
	"""A split face, heart at row 0 and bark at the last row: honey heartwood paling to tan sapwood, long grain, a few
	darker streaks near the heart."""
	rng = np.random.default_rng(seed)
	t = 0.60 + 0.26 * (np.arange(rows) / (rows - 1)) ** 0.8                  # heart -> sap
	walk = np.cumsum(rng.normal(0, 0.03, rows)); t = t + walk - walk.mean()   # each grain line its own tone
	T = np.repeat(t[:, None], cols, 1)
	T += 0.05 * np.sin(np.arange(cols)[None, :] / cols * 2 * math.pi * 1.5 + np.arange(rows)[:, None] * 0.15)   # slow drift along the log
	for _ in range(34):                                                       # long fibres
		y, x, ln = int(rng.integers(0, rows)), int(rng.integers(0, cols)), int(rng.integers(20, 110))
		T[y, x:x + ln] += rng.choice([-0.07, -0.04, 0.04, 0.06])
	for _ in range(4):                                                        # darker brown streaks in the heartwood
		y, x, ln = int(rng.integers(1, rows // 2)), int(rng.integers(0, cols - 60)), int(rng.integers(40, 100))
		ramp = np.sin(np.linspace(0, math.pi, ln))
		T[y, x:x + ln] -= 0.30 * ramp; T[y + 1, x:x + ln] -= 0.12 * ramp
	T[-1] -= 0.22                                                             # under the bark
	return elm(T)


def end_rings(patch):
	"""The cut elm's ring picture in the elm shades: its light rings pale tan, its dark rings honey, the pith a dark streak."""
	lum = patch @ np.array([0.299, 0.587, 0.114])
	lo, hi = np.percentile(lum, 4), np.percentile(lum, 96)
	return elm(0.30 + 0.55 * (lum - lo) / max(hi - lo, 1e-6))


SIDE_PX, FACE_PX, ARC = 12, 30, 4                       # bark panel width, split face width, bark panels in the quarter
RAD0 = SIDE_PX / PPM / (2 * math.sin(math.pi / 16))     # 0.120 m
RING_PX = [0, 64, 128, 192, 256]
SCALE = [1.03, 1.01, 1.0, 0.985, 0.97]                  # a little thicker at the butt
SHIFT = [(0.0, 0.0), (0.002, 0.001), (0.003, 0.002), (0.001, 0.002), (0.0, 0.0)]
PITH = (67, 61)                                 # the ring centre in the end-grain picture
BARK_V, FACE_V, CAP_AT = 0, (54, 90), [(4, 126), (52, 126)]   # rows of the bark, of the two split faces; top-left of each end's quarter


def build():
	th = [math.pi / 2 * j / ARC for j in range(ARC + 1)]
	g = []                                                  # each ring: the heart corner, then the five corners of the arc
	for p, k, (sy, sz) in zip(RING_PX, SCALE, SHIFT):
		x = p / PPM
		g.append([(x, sy, sz)] + [(x, sy + RAD0 * k * math.cos(t), sz + RAD0 * k * math.sin(t)) for t in th])
	g = np.array(g)
	parts = [quadkit.skin(g[:, [0, 1]], RING_PX, [FACE_V[0], FACE_V[0] + FACE_PX]),                       # split face, heart -> bark
			 quadkit.skin(g[:, 1:], RING_PX, [BARK_V + j * SIDE_PX for j in range(ARC + 1)]),             # bark round the quarter
			 quadkit.skin(g[:, [ARC + 1, 0]], RING_PX, [FACE_V[1] + FACE_PX, FACE_V[1]])]                 # the other split face, bark -> heart
	for ring, out, (cx, cy) in ((g[0], (-1, 0, 0), CAP_AT[0]), (g[-1], (1, 0, 0), CAP_AT[1])):
		c = ring.mean(0)
		centre_px = (cx + (c[1] - ring[0][1]) * PPM, cy + (c[2] - ring[0][2]) * PPM)                     # the heart corner sits exactly on the quarter's corner pixel
		parts.append(quadkit.cap(ring, out, centre_px, PPM, (0, 1, 0), (0, 0, 1)))
	m = quadkit.to_mesh(parts)

	tex = r2.blank()
	tex[:ARC * SIDE_PX] = r2.band(40, ARC * SIDE_PX, fade=0)
	tex[FACE_V[0]:FACE_V[0] + FACE_PX] = split_face(11)
	tex[FACE_V[1]:FACE_V[1] + FACE_PX] = split_face(23)
	q = 34                                                  # the quarter is 31 px of rings; a little spare
	px, py = PITH
	tex[CAP_AT[0][1]:CAP_AT[0][1] + q, CAP_AT[0][0]:CAP_AT[0][0] + q] = r2.END[py:py + q, px:px + q]                           # the cut elm's own rings, in its own colours
	flip = r2.END[:, ::-1]                                  # the far end shows another quarter of the same rings
	tex[CAP_AT[1][1]:CAP_AT[1][1] + q, CAP_AT[1][0]:CAP_AT[1][0] + q] = flip[py:py + q, 127 - px:127 - px + q]
	return m, Image.fromarray(np.round(np.clip(tex, 0, 255)).astype(np.uint8), "RGB")


def main():
	out = os.path.join(HERE, "preview", "variants")
	m, tex = build()
	quadkit.panelize(m, name="quarter-split log")
	lo, hi = m.bounds(); print(np.round(hi - lo, 3))
	tex.save(os.path.join(out, "wood_item_round3.png"))
	half = r2.split()
	m0 = old.read_obj(os.path.join(old.DIR, "wood_log.obj"))
	write_viewer(os.path.join(out, "wood_item_viewer.html"), "Wood item viewer",
				 [("Quarter-split log", m, tex), ("Before: half split", *half), ("In game now", m0, Image.open(os.path.join(old.DIR, "wood_log.png")).convert("RGB"))])
	print("wrote viewer")


if __name__ == "__main__":
	main()
