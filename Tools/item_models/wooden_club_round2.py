"""Wooden club round 2 (Mark 2026-12-05: round 1 "looks exactly ai generated ... less thick at the top and remove all
blemishes ... match the texture of the clover hills tree").
A plain limb: one skin, slimmer head, no stubs, burls, dents, splits or painted marks. Its texture IS the Clover Hills
tree's bark - materials/environment/cloverHills/trees/cloverTree/bark.png - read from one clean band of that image
(x 20-194, y 224-255, where the bark runs lengthwise) at 256 px/m along the club and mirrored round it so there is
no seam. In the game it can use the tree's own bark.vmat, so the two can never drift apart.
Run: python Tools/item_models/wooden_club_round2.py [--viewer]   Nothing is written to Assets."""
import math, os, sys
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, HERE)
from itemgen import texture, items_held  # noqa: E402
import bone_sword_round10 as r10  # noqa: E402

BARK = os.path.join(ROOT, "Assets", "materials", "environment", "cloverHills", "trees", "cloverTree", "bark.png")
L, PPM, SEGS = 0.68, 256.0, 12
# The club reads one band of the tree's bark.png (x 82-255, y 186-255) wrapped ONCE round it - not mirrored (Mark
# 2026-12-05). So that the wrap has no seam, the band's last 8 rows are cross-faded into the rows that come just
# before its first, which makes the copy tile round the club; every pixel is still the tree's.
BX, BY, BW, BH, FADE = 82, 194, 174, 62, 8
ip = lambda pts: (lambda x: float(np.interp(x, [p[0] for p in pts], [p[1] for p in pts])))
R = ip([(0, .0150), (.006, .0200), (.02, .0215), (.10, .0200), (.20, .0205), (.32, .0255), (.45, .0335), (.56, .0385), (.62, .0380),
		(.655, .0335), (.672, .0250), (L, .0130)])
CZ = lambda x: 0.006 * math.sin(x * 7.0) - 0.004 * (x / L) ** 2      # a limb's gentle bend, nothing more
CY = lambda x: 0.003 * math.sin(x * 5.0 + 1.0)


def club():
	th = [math.pi / 2 + 2 * math.pi * j / SEGS for j in range(SEGS + 1)]
	xs = np.unique(np.concatenate([[0, .006, .02, .06, .10, .15, .20, .26, .32], np.linspace(.36, .64, 9), [.655, .672, L]]))
	oval = lambda x, t: 1 + 0.03 * math.sin(2 * t + x * 5.0)
	g = np.array([[(x, CY(x) + R(x) * 0.95 * math.cos(t) * oval(x, t), CZ(x) + R(x) * math.sin(t) * oval(x, t)) for t in th] for x in xs], float)
	centres = np.array([(x, CY(x), CZ(x)) for x in xs])
	U = lambda i: xs[i] * PPM
	V = lambda j: j / SEGS * BH                           # once round the club, top row meeting bottom row
	return r10.skin_g(g, centres, 0, lambda i, j: [(U(i), V(j)), (U(i), V(j + 1)), (U(i + 1), V(j + 1)), (U(i + 1), V(j))])


def build():
	m, uv = club()
	lo, hi = m.bounds()
	m.translate(-lo[0], 0, 0).scale(L / (hi[0] - lo[0]), 1, 1)
	m.uv = np.zeros((len(m.tris), 3, 2))
	m.uv[:, :, 0] = uv[..., 0] / 256.0
	m.uv[:, :, 1] = 1 - uv[..., 1] / 256.0
	src = np.asarray(Image.open(BARK).convert("RGB")).astype(float)
	band = src[BY:BY + BH, BX:BX + BW].copy()
	for i in range(FADE):
		w = (i + 1) / (FADE + 1)
		band[BH - FADE + i] = band[BH - FADE + i] * (1 - w) + src[BY - FADE + i, BX:BX + BW] * w
	tex = np.zeros((256, 256, 3))
	tex[:BH, :BW] = band
	tex[BH:BH + 2, :BW] = band[:2]
	tex[:BH + 2, BW:BW + 2] = tex[:BH + 2, BW - 1:BW]
	return m, Image.fromarray(tex.astype(np.uint8), "RGB")


def main():
	out = os.path.join(HERE, "preview", "variants")
	os.makedirs(out, exist_ok=True)
	mesh, tex = build()
	print(len(mesh.tris), "tris", np.round(mesh.bounds()[1] - mesh.bounds()[0], 3))
	if "--viewer" in sys.argv:
		from make_viewer import write_viewer
		import wooden_club_round1 as r1
		q = np.random.default_rng(2026 + sum(map(ord, "wooden_club")))
		m0, c0 = items_held.wooden_club(q)
		m0.drop_degenerate()
		texture.assign_uvs(m0, c0, q)
		write_viewer(os.path.join(out, "wooden_club_viewer.html"), "Wooden club viewer",
					 [("New: tree bark, wrapped once", mesh, tex), ("Previous", *r1.build()), ("In game now", m0, texture.render_texture(q, c0))])


if __name__ == "__main__":
	main()
