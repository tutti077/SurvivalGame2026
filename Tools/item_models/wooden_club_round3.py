"""Wooden club round 3: round 2's approved club rebuilt under the no-visible-triangles rule (MODEL_RULES.md, Mark 2026-12-06).
The shape and the bark are round 2's. What changes is how it is laid out:
- every panel of the club is a whole-pixel rectangle of the bark: the rings sit on whole pixels along the club
  (256 px/m) and each of the 12 sides takes 5 px round it (60 px in all);
- the two ends are no longer fans of triangles, each in its own flat colour: each is one flat cut in four-sided strips
  with the tree's end grain laid across it.
Run: python Tools/item_models/wooden_club_round3.py   ->  preview/variants/wooden_club_viewer.html   Nothing is written to Assets."""
import math, os, sys
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, HERE)
import quadkit  # noqa: E402
import wooden_club_round2 as r2  # noqa: E402
from make_viewer import write_viewer  # noqa: E402

PPM, SEGS = 256.0, r2.SEGS
BARK_CAP = os.path.join(ROOT, "Assets", "materials", "environment", "cloverHills", "trees", "cloverTree", "bark_cap_color.png")
BX, BY, BW, BH, FADE = 82, 194, 174, 60, 8             # round 2's band of the tree bark, 60 rows = 12 sides x 5 px
RING_PX = [0, 2, 5, 15, 26, 38, 51, 67, 82, 92, 101, 110, 119, 128, 137, 146, 155, 164, 168, 172, 174]
CAP_AT = [(190.0, 10.0), (208.0, 10.0)]


def build():
	th = [math.pi / 2 + 2 * math.pi * j / SEGS for j in range(SEGS + 1)]
	xs = [p / PPM for p in RING_PX]
	oval = lambda x, t: 1 + 0.03 * math.sin(2 * t + x * 5.0)
	g = np.array([[(x, r2.CY(x) + r2.R(x) * 0.95 * math.cos(t) * oval(x, t), r2.CZ(x) + r2.R(x) * math.sin(t) * oval(x, t)) for t in th] for x in xs], float)
	parts = [quadkit.skin(g, RING_PX, [j * 5 for j in range(SEGS + 1)]),
			 quadkit.cap(g[0, :SEGS], (-1, 0, 0), CAP_AT[0], PPM, (0, 1, 0), (0, 0, 1)),
			 quadkit.cap(g[-1, :SEGS], (1, 0, 0), CAP_AT[1], PPM, (0, 1, 0), (0, 0, 1))]
	m = quadkit.to_mesh(parts)
	src = np.asarray(Image.open(r2.BARK).convert("RGB")).astype(float)
	band = src[BY:BY + BH, BX:BX + BW].copy()
	for i in range(FADE):
		w = (i + 1) / (FADE + 1)
		band[BH - FADE + i] = band[BH - FADE + i] * (1 - w) + src[BY - FADE + i, BX:BX + BW] * w
	endg = np.asarray(Image.open(BARK_CAP).convert("RGB")).astype(float)
	tex = np.zeros((256, 256, 3)) + endg.reshape(-1, 3).mean(0)
	tex[:BH, :BW] = band
	tex[BH:BH + 2, :BW] = band[:2]
	for k, (cx, cy) in enumerate(CAP_AT):
		tex[int(cy) - 8:int(cy) + 8, int(cx) - 8:int(cx) + 8] = endg[56 + 8 * k:72 + 8 * k, 56:72]
	return m, Image.fromarray(np.round(tex).astype(np.uint8), "RGB")


def main():
	out = os.path.join(HERE, "preview", "variants")
	mesh, tex = build()
	quadkit.panelize(mesh, name="wooden club, round 3")
	old, told = r2.build()
	write_viewer(os.path.join(out, "wooden_club_viewer.html"), "Wooden club viewer", [("New: flat panels, no triangles", mesh, tex), ("Before (round 2)", old, told)])
	print("wrote viewer")


if __name__ == "__main__":
	main()
