"""Wood item round 1 (Mark 2026-12-06: "redesign the wood piece" under the no-visible-triangles rule, MODEL_RULES.md; and
"the same shade as the clover hills logs").
A plain cut length of Clover Hills elm, 1 m long, built entirely from flat four-sided panels on the pixel grid:
- ten sides, each 16 px of bark wide (10 x 16 = 160 px round), eight lengths of 32 px (8 x 32 = 256 px = 1 m at 256 px/m).
  Every side panel is a 32 x 16 px rectangle of the texture; no pixel is cut by a panel edge.
- the rings stay parallel and unturned, so the panels are flat even though the log thins a little and bows a little.
- the two sawn ends are flat ten-sided cuts in four strips, the end grain laid across each cut as one picture.
- the bark IS the Clover Hills log's (elm_bark_v76.png, turned so the grain runs along the log); the ends are its end grain.
Run: python Tools/item_models/wood_item_round1.py   ->  preview/variants/wood_item_viewer.html   Nothing is written to Assets."""
import math, os, sys
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, HERE)
import quadkit  # noqa: E402
import wood_item_view as old  # noqa: E402
from make_viewer import write_viewer  # noqa: E402

ELM = os.path.join(ROOT, "Assets", "models", "environment", "cloverHills", "trees", "elm")
PPM, SIDES, SIDE_PX, SEG_PX, SEGS = 256.0, 10, 16, 32, 8
R0 = SIDE_PX / PPM / (2 * math.sin(math.pi / SIDES))    # the radius at which a side is exactly 16 px wide (0.101 m)
# Not a perfect cylinder (Mark 2026-12-06: "thicker and thinner in some areas. Shouldn't be sooo perfect"): the log swells
# at the butt and at an old branch collar past the middle, pinches between them and thins toward the top, and it wanders
# off its axis as it goes. Each ring is still the same ten-sided shape, only scaled and shifted, so every panel stays flat.
RAD = [1.10, 1.03, 0.95, 0.91, 0.99, 1.08, 0.97, 0.90, 0.94]
OFF = [(0.0, 0.0), (0.005, 0.004), (0.009, 0.002), (0.006, -0.005), (-0.002, -0.008), (-0.008, -0.003), (-0.006, 0.005), (0.001, 0.008), (0.004, 0.003)]
CAP_AT = [(30.0, 192.0), (90.0, 192.0)]                 # where the two end cuts sit in the texture
FADE = 8


def build():
	th = [2 * math.pi * (j + 0.5) / SIDES for j in range(SIDES + 1)]
	xs = [i * SEG_PX / PPM for i in range(SEGS + 1)]
	g = np.array([[(x, oy + R0 * k * math.cos(t), oz + R0 * k * math.sin(t)) for t in th] for x, k, (oy, oz) in zip(xs, RAD, OFF)])
	parts = [quadkit.skin(g, [i * SEG_PX for i in range(SEGS + 1)], [j * SIDE_PX for j in range(SIDES + 1)])]
	parts.append(quadkit.cap(g[0, :SIDES], (-1, 0, 0), CAP_AT[0], PPM, (0, 1, 0), (0, 0, 1)))
	parts.append(quadkit.cap(g[-1, :SIDES], (1, 0, 0), CAP_AT[1], PPM, (0, 1, 0), (0, 0, 1)))
	m = quadkit.to_mesh(parts)

	bark = np.asarray(Image.open(os.path.join(ELM, "elm_bark_v76.png")).convert("RGB"), float)
	bark = np.rot90(bark)                                   # its grain runs up the trunk; here it runs along the log
	H = SIDES * SIDE_PX
	band = bark[40:40 + H].copy()
	for i in range(FADE):                                   # the last rows fade into what comes before the first: no seam round the log
		w = (i + 1) / (FADE + 1)
		band[H - FADE + i] = band[H - FADE + i] * (1 - w) + bark[40 - FADE + i] * w
	end = np.asarray(Image.open(os.path.join(ELM, "elm_endgrain_v76.png")).convert("RGB"), float)
	tex = np.zeros((256, 256, 3)) + end.reshape(-1, 3).mean(0)
	tex[:H] = band
	tex[H:H + 2] = band[:2]
	for k, (cx, cy) in enumerate(CAP_AT):
		crop = end[64 - 29:64 + 29, 64 - 29:64 + 29]
		if k: crop = crop[::-1, ::-1]                        # the far end is the same cut seen from the other side, turned
		tex[int(cy) - 29:int(cy) + 29, int(cx) - 29:int(cx) + 29] = crop
	return m, Image.fromarray(np.round(tex).astype(np.uint8), "RGB")


def main():
	m, tex = build()
	quadkit.panelize(m, name="wood item, new")
	lo, hi = m.bounds()
	print(np.round(hi - lo, 3))
	out = os.path.join(HERE, "preview", "variants")
	tex.save(os.path.join(out, "wood_item_round1.png"))
	m0 = old.read_obj(os.path.join(old.DIR, "wood_log.obj"))
	t0 = Image.open(os.path.join(old.DIR, "wood_log.png")).convert("RGB")
	write_viewer(os.path.join(out, "wood_item_viewer.html"), "Wood item viewer", [("New: flat panels on the pixel grid", m, tex), ("In game now", m0, t0)])
	print("wrote viewer")


if __name__ == "__main__":
	main()
