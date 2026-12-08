"""Stone axe round 6: round 5's approved design rebuilt under the no-visible-triangles rule (MODEL_RULES.md, Mark 2026-12-06:
"all textures to look like squares stretched instead of any triangles at all ... get rid of all those triangular
standalone faces"). Nothing about the design changes; how it is built does:
- Handle: every panel is a whole-pixel rectangle of bark (ring spacing in whole pixels at 256 px/m along the haft,
  6 px a side round it); its two ends are flat cuts in four-sided strips with the tree's end grain across them.
- Stone head: no more fan of triangles to a centre point. Each face is a grid of four-sided panels running from the
  poll to the bit, closed all round its rim, and each face's texture is one rectangle with every panel on whole pixels.
- Lashing: unchanged, with its texture steps rounded to whole pixels.
Run: python Tools/item_models/stone_axe_round6.py   ->  preview/variants/stone_axe_viewer.html   Nothing is written to Assets."""
import math, os, sys
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, HERE)
from itemgen import texture, items_held  # noqa: E402
import quadkit  # noqa: E402
import grapple_round1 as gr  # noqa: E402
import stone_axe_round5 as r5  # noqa: E402
from make_viewer import write_viewer  # noqa: E402

PPM, SEGS = 256.0, r5.SEGS
BARK_CAP = os.path.join(ROOT, "Assets", "materials", "environment", "cloverHills", "trees", "cloverTree", "bark_cap_color.png")
BX, BY, BW, BH, FADE = 68, 194, 188, 60, 8             # the club's band of the tree bark, 188 px = the haft's length, 60 px = 10 sides x 6
HANDLE_PX = [0, 2, 5, 20, 38, 61, 82, 102, 125, 148, 157, 170, 184, 187, 188]   # where the haft's rings sit, in pixels along it
r5.STRAP_AT = STRAP_AT = (4, 70)                       # the strap tile moves to make room for the longer bark band
CAP_AT = [(206.0, 10.0), (224.0, 10.0)]
ISLAND = {+1: (4, 100), -1: (84, 100)}                 # top-left corner of each stone face's rectangle


def handle():
	xs = [p / PPM for p in HANDLE_PX]
	g = np.array([r5.ring(x, r5.R(x)) for x in xs], float)
	parts = [quadkit.skin(g, HANDLE_PX, [j * 6 for j in range(SEGS + 1)])]
	parts.append(quadkit.cap(g[0, :SEGS], (-1, 0, 0), CAP_AT[0], PPM, (0, 1, 0), (0, 0, 1)))
	parts.append(quadkit.cap(g[-1, :SEGS], (1, 0, 0), CAP_AT[1], PPM, (0, 1, 0), (0, 0, 1)))
	return parts


def lashing():
	out = []
	for t, uv in r5.straps():
		uv = uv.copy()
		uv[..., 0] = STRAP_AT[0] + np.round(uv[..., 0] - STRAP_AT[0])      # texture steps along the strap on whole pixels
		out.append((t, uv))
	return out


# ---------------------------------------------------------------- the stone: two grids of panels, poll to bit
BOT = [(-0.019, -0.058), (-0.023, -0.036), (-0.024, 0.0), (-0.028, 0.036), (-0.040, 0.070), (-0.060, 0.108), (-0.086, 0.142)]   # lower edge, poll corner to bit corner (x along the haft, z toward the bit)
TOP = [(0.019, -0.058), (0.023, -0.036), (0.024, 0.0), (0.027, 0.036), (0.036, 0.070), (0.052, 0.110), (0.068, 0.146)]          # upper edge
US, URO = [0, 0.12, 0.4, 1, 2, 3, 4, 5, 5.6, 5.88, 6], [0, .6, .93, 1, 1, 1, 1, 1, .93, .6, 0]     # stations poll -> bit, and how much of the thickness each has (the rim rolls over)
VS, VRO = [0, .04, .13, .32, .5, .68, .87, .96, 1], [0, .6, .93, 1, 1, 1, .93, .6, 0]              # stations lower edge -> upper edge
BULGE = lambda t: -0.012 + 0.038 * t / 6                # the poll's end curves back, the bit curves forward


def head_point(t, v):
	b = np.array([np.interp(t, range(7), [p[k] for p in BOT]) for k in (0, 1)])
	a = np.array([np.interp(t, range(7), [p[k] for p in TOP]) for k in (0, 1)])
	x, z = b + (a - b) * v
	return x, z + BULGE(t) * 4 * v * (1 - v)


def stone():
	P = np.array([[head_point(t, v) for v in VS] for t in US])                 # (stations, across, [x, z])
	step = lambda pts: np.concatenate([[0], np.cumsum(np.maximum(1, np.round(np.linalg.norm(np.diff(pts, axis=0), axis=1) * PPM)))]).astype(int)
	ucol = step(P[:, len(VS) // 2])                                             # whole pixels along the middle of the face
	vrow = step(P[-3])                                                          # ... and across it where it is widest, just behind the bit
	parts = []
	for side in (+1, -1):
		g = np.array([[(r5.HX + P[k, j, 0], side * r5.T(P[k, j, 1]) * URO[k] * VRO[j], P[k, j, 1]) for j in range(len(VS))] for k in range(len(US))])
		ox, oy = ISLAND[side]
		tris, uvs = [], []
		for k in range(len(US) - 1):
			for j in range(len(VS) - 1):
				q = [g[k, j], g[k, j + 1], g[k + 1, j + 1], g[k + 1, j]]
				uv = [(ox + ucol[k], oy + vrow[j]), (ox + ucol[k], oy + vrow[j + 1]), (ox + ucol[k + 1], oy + vrow[j + 1]), (ox + ucol[k + 1], oy + vrow[j])]
				quadkit._quad(q, uv, np.array([0, side, 0.0]), tris, uvs)
		parts.append((np.array(tris), np.array(uvs, float)))
	return parts, (int(ucol[-1]), int(vrow[-1]))


def paint_stone(rng, W, H, side):
	"""One face's rectangle (poll at the left, bit at the right): knapped flint, as round 5 - flat struck facets meeting in
	crisp ridges, small chips crowded along the bit, lit from one side."""
	yy, xx = np.mgrid[0:H, 0:W]
	px, py = xx + 0.5 - W / 2, yy + 0.5 - H / 2
	seeds = [(-0.80, 0.0, 0.0), (-0.45, -0.4, 0.3), (-0.40, 0.5, -0.2), (0.0, -0.5, 0.4), (0.05, 0.45, -0.3), (0.35, 0.0, 0.2), (0.5, -0.7, -0.4), (0.5, 0.7, 0.3)]
	seeds += [(0.86 + 0.05 * math.sin(i * 2.1 + side), b, 0.5 * math.cos(i * 1.7 - side)) for i, b in enumerate(np.linspace(-0.85, 0.85, 7))]
	Hm = np.full((H, W), 1e9)
	for a, b, lift in seeds:
		sx, sy = (a + side * 0.06 + rng.uniform(-0.04, 0.04)) * W / 2, (b + rng.uniform(-0.06, 0.06)) * H / 2
		Rd = 46.0 * (1 + 0.25 * lift)
		Hm = np.minimum(Hm, -(sx * sx + sy * sy) / (2 * Rd) - (sx * (px - sx) + sy * (py - sy)) / Rd + lift * 0.9)
	gy, gx = np.gradient(r5.blur(Hm, 0.45))
	nrm = np.stack([-gx * 1.3, -gy * 1.3, np.ones_like(Hm)], -1); nrm /= np.linalg.norm(nrm, axis=-1)[..., None]
	lit = nrm @ (np.array([-0.52, -0.62, 0.59]) / np.linalg.norm([-0.52, -0.62, 0.59]))
	shade = 0.70 + 0.46 * np.clip(lit, 0, 1)
	hollow = np.clip((r5.blur(Hm, 3.0) - Hm) * 0.10, -0.08, 0.14)
	tone = gr.noise(rng, H, W, 2)[..., None]
	col = (np.array([134, 128, 118.0]) * tone + np.array([116, 117, 118.0]) * (1 - tone)) * (shade - hollow)[..., None]
	col += (rng.random((H, W, 1)) - 0.5) * 5
	col[[0, -1]] = r5.RIM_TONE; col[:, [0, -1]] = r5.RIM_TONE                     # both faces meet in one tone along the rim
	return col


def build():
	st, (sw, sh) = stone()
	m = quadkit.to_mesh(handle() + lashing() + st)
	rng = np.random.default_rng(2026 + sum(map(ord, "stone_axe")))
	tex = np.zeros((256, 256, 3)) + r5.RIM_TONE
	src = np.asarray(Image.open(r5.BARK).convert("RGB")).astype(float)
	band = src[BY:BY + BH, BX:BX + BW].copy()
	for i in range(FADE):
		w = (i + 1) / (FADE + 1)
		band[BH - FADE + i] = band[BH - FADE + i] * (1 - w) + src[BY - FADE + i, BX:BX + BW] * w
	tex[:BH, :BW] = band
	tex[BH:BH + 2, :BW] = band[:2]
	endg = np.asarray(Image.open(BARK_CAP).convert("RGB")).astype(float)
	for k, (cx, cy) in enumerate(CAP_AT):
		tex[int(cy) - 8:int(cy) + 8, int(cx) - 8:int(cx) + 8] = endg[56 + 8 * k:72 + 8 * k, 56:72]
	tex[STRAP_AT[1]:STRAP_AT[1] + 22, STRAP_AT[0]:STRAP_AT[0] + 72] = r5.leather(rng)
	for side in (+1, -1):
		ox, oy = ISLAND[side]
		tex[oy:oy + sh, ox:ox + sw] = paint_stone(rng, sw, sh, side)
	return m, Image.fromarray(np.clip(np.round(tex / 3) * 3, 0, 255).astype(np.uint8), "RGB")


def main():
	out = os.path.join(HERE, "preview", "variants")
	mesh, tex = build()
	quadkit.panelize(mesh, name="stone axe, round 6")
	tex.save(os.path.join(out, "stone_axe_atlas_round6.png"))
	old, told = r5.build()
	quadkit.panelize(old, quiet=True)
	old.face_normals = None
	write_viewer(os.path.join(out, "stone_axe_viewer.html"), "Stone axe viewer",
				 [("New: flat panels, no triangles", mesh, tex), ("Before (round 5)", old, told)])
	print("wrote viewer")


if __name__ == "__main__":
	main()
