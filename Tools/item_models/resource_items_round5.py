"""Resin and stone, round 5 (Mark 2026-12-06, with three photos of boulders, the dark one "the best in my opinion").
Resin - "I want the resin reflective, no white texture on the exterior ... reflection lines ... should naturally occur
with our lighting": nothing light is painted on it any more (no bubbles, no pale glow). The texture is plain resin,
deep red-orange low down easing to orange on top; the shine is a real highlight from the light (the viewer draws it as
a glossy, see-through bead). In the game that is a low-roughness translucent material, which this study does not write.
Stone - "Don't make the rock smooth ... it should have bumps and stuff, it wasn't in a river": a broken boulder like the
dark photo. Eight uneven sides, hard faces, each face its own fractured plane: dark blue-grey, paler where a face turns
up to the sky, nearly black underneath; rough within each face (bumps lit from one side, grit, a hairline crack or
two); the ridges worn pale, with ochre mineral staining broken along the upper edges and blotched on the top.
Each painted face is a model face (slope-dependent, as round 3), flat panels on whole pixels (MODEL_RULES.md).
Run: python Tools/item_models/resource_items_round5.py   Nothing is written to Assets."""
import math, os, sys
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import quadkit  # noqa: E402
import grapple_round1 as gr  # noqa: E402
import resource_items_round1 as r1  # noqa: E402
import resource_items_round4 as r4  # noqa: E402
import resource_items_view as now  # noqa: E402
from make_viewer import write_viewer  # noqa: E402

PPM = 256.0


def resin():
	phi = [a / (r4.RES_R * PPM) for a in r4.ARC_PX]
	th = [2 * math.pi * j / r4.SIDES for j in range(r4.SIDES + 1)]
	R = r4.RES_R
	g = np.array([[(R - R * math.cos(p), R * math.sin(p) * math.cos(t), R * math.sin(p) * math.sin(t)) for t in th] for p in phi])
	caps = [(150.0, 20.0), (170.0, 20.0)]
	parts = [quadkit.skin(g, r4.ARC_PX, [j * r4.SIDE_PX for j in range(r4.SIDES + 1)]),
			 quadkit.cap(g[0, :r4.SIDES], (-1, 0, 0), caps[0], PPM, (0, 1, 0), (0, 0, 1)),
			 quadkit.cap(g[-1, :r4.SIDES], (1, 0, 0), caps[1], PPM, (0, 1, 0), (0, 0, 1))]
	W, H = 66, r4.SIDES * r4.SIDE_PX
	up = (np.arange(W) / (W - 1))[None, :, None]
	col = np.array([168, 44, 16.0]) * (1 - up) + np.array([226, 92, 26.0]) * up + np.zeros((H, 1, 1))   # plain resin; nothing pale painted on
	tex = np.zeros((256, 256, 3)) + np.array([210, 78, 24.0])
	tex[:H, :W] = col
	tex[10:30, 140:160] = col[0, 0]; tex[10:30, 160:180] = col[0, -1]
	return quadkit.smooth(quadkit.to_mesh(parts)), Image.fromarray(np.clip(np.round(tex), 0, 255).astype(np.uint8), "RGB")


# ---------------------------------------------------------------- the rock
OUTLINE = [(0.156, -0.016), (0.112, 0.100), (0.010, 0.146), (-0.096, 0.110), (-0.152, 0.006), (-0.118, -0.098), (-0.010, -0.138), (0.098, -0.112)]
RINGS = [(0.000, 0.56, (0.022, -0.012)), (0.052, 1.00, (0.0, 0.0)), (0.128, 0.90, (-0.022, 0.018)), (0.184, 0.60, (-0.058, 0.036))]   # three tall bands of big planes; the top plane is wide and sits well off-centre
DARK, MID, LIGHT, OCHRE = np.array([40, 44, 50.0]), np.array([78, 84, 92.0]), np.array([132, 138, 144.0]), np.array([170, 136, 70.0])
SUN = np.array([0.0, -0.6, 0.8])


def rock_face(rng, h, w, normal, ridge_top=True):
	"""One fractured face, h x w px: its tone from how it tilts, then roughness, cracks, worn ridge and ochre staining."""
	up = float(normal[0])                                   # +x is up
	lit = 0.5 + 0.5 * up + 0.10 * float(normal @ SUN) * (1 - abs(up))
	base = DARK * (1 - lit) + MID * lit if lit < 0.75 else MID * (1 - (lit - 0.75) * 4) + LIGHT * (lit - 0.75) * 4
	cells = max(2, min(h, w) // 5)
	bump = gr.noise(rng, h, w, cells) * 0.7 + gr.noise(rng, h, w, cells * 2 + 1) * 0.3     # the rough of the break
	gy, gx = np.gradient(bump)
	rough = 1.0 + np.clip((-0.6 * gx - 0.8 * gy) * 5.0, -0.22, 0.26) + (bump - 0.5) * 0.18
	col = base[None, None, :] * rough[..., None]
	col += (rng.random((h, w, 1)) - 0.5) * 7                 # grit
	for _ in range(1 + (h * w > 500)):                      # a hairline crack or two, wandering across the face
		y, x = int(rng.integers(0, h)), int(rng.integers(0, max(1, w // 3)))
		for _ in range(int(rng.integers(max(3, w // 3), max(4, w)))):
			if 0 <= y < h and 0 <= x < w: col[y, x] *= 0.62
			x += 1; y += int(rng.choice([-1, 0, 0, 1]))
	if ridge_top:
		col[:, -1] = col[:, -1] * 0.55 + LIGHT * 0.45       # the ridge along the top of the face, worn pale
		col[0, :] = col[0, :] * 0.75 + LIGHT * 0.25
		stain = np.clip(gr.noise(rng, h, w, max(2, h // 4)) * 1.6 - 0.55, 0, 1)                 # ochre, broken along the upper edge
		reach = np.clip(1 - (w - 1 - np.arange(w)) / max(2.0, w * (0.18 + 0.30 * max(up, 0))), 0, 1)[None, :]
		k = (stain * reach * (0.55 + 0.45 * max(up, 0)))[..., None]
		col = col * (1 - k) + (OCHRE * rough[..., None]) * k
	return col


def rock():
	loop = np.array(OUTLINE + [OUTLINE[0]]); n = len(OUTLINE)
	g = np.array([[(x, sy + k * y, sz + k * z) for (y, z) in loop] for x, k, (sy, sz) in RINGS])
	ux = r1.steps(g[:, 0]); vy = r1.steps(loop)
	W, H = int(ux[-1]), int(vy[-1])
	caps = [(W + 44.0, 40.0), (W + 44.0, 130.0)]
	parts = [quadkit.skin(g, list(ux), list(vy)), quadkit.cap(g[0, :n], (-1, 0, 0), caps[0], PPM, (0, 1, 0), (0, 0, 1)), quadkit.cap(g[-1, :n], (1, 0, 0), caps[1], PPM, (0, 1, 0), (0, 0, 1))]
	rng = np.random.default_rng(2026 + sum(map(ord, "resource_stone")))
	tex = np.zeros((256, 256, 3)) + DARK
	for i in range(len(RINGS) - 1):
		for j in range(n):
			q = [g[i, j], g[i, j + 1], g[i + 1, j + 1], g[i + 1, j]]
			nr = np.cross(q[2] - q[0], q[3] - q[1]); nr /= np.linalg.norm(nr)
			if nr @ (sum(q) / 4 - g[i:i + 2, :n].mean((0, 1))) < 0: nr = -nr
			tex[int(vy[j]):int(vy[j + 1]), int(ux[i]):int(ux[i + 1])] = rock_face(rng, int(vy[j + 1] - vy[j]), int(ux[i + 1] - ux[i]), nr)
	tex[0:80, W + 4:W + 84] = rock_face(rng, 80, 80, np.array([-1.0, 0, 0]), ridge_top=False)        # what it rests on
	top = rock_face(rng, 80, 80, np.array([1.0, 0, 0]), ridge_top=False)                              # the top plane: palest, with ochre blotches
	k = np.clip(gr.noise(rng, 80, 80, 4) * 1.7 - 0.75, 0, 1)[..., None] * 0.7
	tex[90:170, W + 4:W + 84] = top * (1 - k) + OCHRE * k
	return quadkit.to_mesh(parts), Image.fromarray(np.clip(np.round(tex), 0, 255).astype(np.uint8), "RGB")


def main():
	rm, rt = resin(); sm, st = rock(); a, at = r4.cobble()
	keep = rm.vertex_normals; quadkit.panelize(rm, name="resin"); rm.vertex_normals = keep
	quadkit.panelize(sm, name="rock")
	lo, hi = sm.bounds(); print(np.round(hi - lo, 3))
	st.save(os.path.join(HERE, "preview", "variants", "stone_round5.png"))
	write_viewer(os.path.join(HERE, "preview", "variants", "resource_items_viewer.html"), "Stone, resin, plant fiber viewer",
				 [("Stone: dark broken rock", sm, st), ("Resin: glossy, see-through", rm, rt, 0.72, 0.9), ("Previous stone (smooth)", a, at), now.stones()[0],
				  now.obj_item("resin", "resin", "Resin, in game now")])
	print("wrote viewer")


if __name__ == "__main__":
	main()
