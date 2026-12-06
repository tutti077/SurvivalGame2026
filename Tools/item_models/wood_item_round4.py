"""Wood item round 4 (Mark 2026-12-06 on round 3's quarter log: "Can you make the wood not perfectly shaped? Should be
less like a robot made it"). The same quarter-split log, split by hand instead of by a machine:
- the two splits do not meet at a clean right angle (about 82 degrees), and neither split face is one flat plane: each
  breaks along a ridge where the wood tore, one face more than the other;
- the bark side is uneven: its five corners sit at unequal angles and distances, so no two bark panels are the same width;
- the heart line wanders from end to end, the log is a little thicker at the butt, and its lengths are unequal.
Still MODEL_RULES.md: every ring is the same outline only scaled and shifted, so every panel is flat and four-sided, each
panel takes a whole-pixel rectangle, and the ends are flat cuts whose rings are centred on the heart corner.
Colours are the cut elm's (round 3). Run: python Tools/item_models/wood_item_round4.py   Nothing is written to Assets."""
import math, os, sys
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import quadkit  # noqa: E402
import wood_item_round2 as r2  # noqa: E402
import wood_item_round3 as r3  # noqa: E402
import wood_item_view as old  # noqa: E402
from make_viewer import write_viewer  # noqa: E402

PPM, RAD0 = 256.0, 0.12
polar = lambda deg, r: np.array([r * math.cos(math.radians(deg)), r * math.sin(math.radians(deg))])
WEDGE = 82.0
BARK = [polar(a, RAD0 * k) for a, k in ((0, 1.0), (20, 1.04), (44, 0.97), (63, 1.03), (WEDGE, 0.96))]   # the bark's corners
RIDGE_A = polar(0, RAD0 * 0.56) + polar(-90, 0.005)            # where the first split face breaks, pushed out a little
RIDGE_B = polar(WEDGE, RAD0 * 0.44) + polar(WEDGE + 90, 0.009)  # ... and the second, further
OUTLINE = [np.zeros(2), RIDGE_A] + BARK + [RIDGE_B]             # heart, ridge, bark x5, ridge - eight corners
RING_PX = [0, 52, 118, 190, 256]                                # unequal lengths
SCALE = [1.05, 1.0, 0.97, 1.0, 0.95]
SHIFT = [(0.0, 0.0), (0.006, -0.004), (0.010, 0.003), (0.003, 0.008), (-0.004, 0.004)]   # the heart line wanders
CAP_AT = [(4, 130), (52, 130)]


def px_steps(pts):
	"""Whole-pixel widths for a run of panels, from their real widths at 256 px/m."""
	return np.concatenate([[0], np.cumsum(np.maximum(1, np.round(np.linalg.norm(np.diff(pts, axis=0), axis=1) * PPM)))]).astype(int)


def build():
	g = np.array([[(p / PPM, sy + k * y, sz + k * z) for (y, z) in OUTLINE] for p, k, (sy, sz) in zip(RING_PX, SCALE, SHIFT)])
	face_a = px_steps(np.array(OUTLINE[0:3]))                    # heart -> ridge -> first bark corner
	bark = px_steps(np.array(OUTLINE[2:7]))
	face_b = px_steps(np.array([OUTLINE[6], OUTLINE[7], OUTLINE[0]]))   # last bark corner -> ridge -> heart
	va, vb, vk = bark[-1] + 6, bark[-1] + 6 + face_a[-1] + 6, 0
	parts = [quadkit.skin(g[:, 0:3], RING_PX, list(va + face_a)),
			 quadkit.skin(g[:, 2:7], RING_PX, list(vk + bark)),
			 quadkit.skin(g[:, [6, 7, 0]], RING_PX, list(vb + face_b[-1] - face_b))]   # rows run heart -> bark on both faces
	for ring, out, (cx, cy) in ((g[0], (-1, 0, 0), CAP_AT[0]), (g[-1], (1, 0, 0), CAP_AT[1])):
		c = ring.mean(0)
		parts.append(quadkit.cap(ring, out, (cx + (c[1] - ring[0][1]) * PPM, cy + (c[2] - ring[0][2]) * PPM), PPM, (0, 1, 0), (0, 0, 1)))
	m = quadkit.to_mesh(parts)

	tex = r2.blank()
	tex[:bark[-1]] = r2.band(40, int(bark[-1]), fade=0)
	tex[va:va + face_a[-1]] = r3.split_face(11, rows=int(face_a[-1]))
	tex[vb:vb + face_b[-1]] = r3.split_face(23, rows=int(face_b[-1]))
	q, (px, py) = 38, r3.PITH
	tex[CAP_AT[0][1] - 4:CAP_AT[0][1] + q, CAP_AT[0][0] - 4:CAP_AT[0][0] + q] = r2.END[py - 4:py + q, px - 4:px + q]   # a few px beyond the heart: the ridges lean past it
	flip = r2.END[:, ::-1]
	tex[CAP_AT[1][1] - 4:CAP_AT[1][1] + q, CAP_AT[1][0] - 4:CAP_AT[1][0] + q] = flip[py - 4:py + q, 127 - px - 4:127 - px + q]
	return m, Image.fromarray(np.round(np.clip(tex, 0, 255)).astype(np.uint8), "RGB")


def main():
	out = os.path.join(HERE, "preview", "variants")
	m, tex = build()
	quadkit.panelize(m, name="quarter log, hand-split")
	tex.save(os.path.join(out, "wood_item_round4.png"))
	m0 = old.read_obj(os.path.join(old.DIR, "wood_log.obj"))
	write_viewer(os.path.join(out, "wood_item_viewer.html"), "Wood item viewer",
				 [("Quarter log, split by hand", m, tex), ("Before: perfect quarter", *r3.build()), ("In game now", m0, Image.open(os.path.join(old.DIR, "wood_log.png")).convert("RGB"))])
	print("wrote viewer")


if __name__ == "__main__":
	main()
