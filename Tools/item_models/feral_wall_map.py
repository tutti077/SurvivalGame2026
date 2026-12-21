"""The feral camp wall map - a PLACEHOLDER model (Mark 2026-12-21: "maybe we have it so like 10% of feral camps have a map
somewhere on the wall that you read that tells you where the nearest one [Feral Chieftain] is").

A flat sheet of tanned hide, 0.9 m wide, 0.6 m tall and 3 cm thick, its corners cut, with a crude map painted on the front:
brown lines for a river and a trail, hill marks, the camp as a small ring and a red X where the trail ends. Written the way
Tools/item_models/feral_camp_models.py writes the camp pieces (Assets/models/environment/feral_camp/feral_wall_map.{obj,png,
vmat,vmdl}): metres, +X = the painted front, +Y = left, +Z = up, centred on its bounding box (build pieces are bbox-centred),
yawed -90 deg before the OBJ so the engine sees +X as the front, one normal per face (panel shading), 128 px per metre (the
environment texel density, MODEL_RULES.md), point-filtered pixel_lit material. No physics in the vmdl: the prefab carries a
BoxCollider of the same size (like feral_basket). The .blend beside the others is written by Tools/write_blends.py where
Blender is installed; this script does not call it.

Size table rows that match it: BuildModuleDimensions.SizesMeters ["feral_wall_map"] = new( 0.900f, 0.030f, 0.600f ) (engine
Y, X, Z) and build_pieces.json halfWidth 18 / halfHeight 0.6 / halfDepth 12.

Run from the repo root:  python Tools/item_models/feral_wall_map.py
"""
import math
import os
import sys

import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, HERE)

from itemgen import export  # noqa: E402
from itemgen.mesh import Mesh, rot_matrix  # noqa: E402

NAME = "feral_wall_map"
REL_DIR = "models/environment/feral_camp"
PPM = 128.0                                   # environment texel density (MODEL_RULES.md), as the camp pieces
W, H, T = 0.9, 0.6, 0.03                      # width (Y), height (Z), thickness (X), metres
ENGINE_YAW = rot_matrix("z", -90)             # the OBJ round trip yaws a mesh +90 deg (skiff_models.ENGINE_YAW)
TEX = 256

HIDE = np.array([196.0, 160.0, 112.0])        # tanned hide
HIDE_BACK = np.array([170.0, 132.0, 88.0])    # the flesh side, darker
EDGE = np.array([120.0, 88.0, 56.0])          # the cut edge
INK = np.array([84.0, 52.0, 30.0])            # brown lines
RED = np.array([168.0, 36.0, 28.0])           # the X

# The outline in (y, z), convex, corners cut: one ring for the front and back faces
OUTLINE = [(-0.45, -0.22), (-0.38, -0.30), (0.36, -0.30), (0.45, -0.20), (0.45, 0.21), (0.39, 0.30), (-0.35, 0.30), (-0.45, 0.23)]

FRONT_PX = (0, 0)                             # where each face's picture sits on the texture (top-left, pixels)
BACK_PX = (0, 96)
EDGE_PX = (200, 200)                          # a 16 px patch of edge colour


def _noise(h, w, seed, scale):
	"""Smooth value noise 0-1 over an h x w grid (bilinear between random lattice values)."""
	rng = np.random.default_rng(seed)
	gh, gw = int(h / scale) + 2, int(w / scale) + 2
	g = rng.random((gh, gw))
	ys, xs = np.mgrid[0:h, 0:w] / scale
	y0, x0 = ys.astype(int), xs.astype(int)
	fy, fx = ys - y0, xs - x0
	a, b = g[y0, x0], g[y0, x0 + 1]
	c, d = g[y0 + 1, x0], g[y0 + 1, x0 + 1]
	return (a * (1 - fx) + b * fx) * (1 - fy) + (c * (1 - fx) + d * fx) * fy


def _line(img, pts, col, width=1):
	"""A polyline of whole pixels (pixel art: no anti-aliasing)."""
	h, w = img.shape[:2]
	for (x0, y0), (x1, y1) in zip(pts, pts[1:]):
		n = int(max(abs(x1 - x0), abs(y1 - y0))) + 1
		for t in np.linspace(0.0, 1.0, n * 2):
			x, y = x0 + (x1 - x0) * t, y0 + (y1 - y0) * t
			for dx in range(width):
				for dy in range(width):
					xi, yi = int(round(x)) + dx, int(round(y)) + dy
					if 0 <= xi < w and 0 <= yi < h:
						img[yi, xi] = col


def paint_front(w, h):
	"""The map: hide with grain and burnt edges, a river, hill marks, a dotted trail from the camp ring to a red X."""
	n = 0.6 * _noise(h, w, 11, 9.0) + 0.4 * _noise(h, w, 12, 3.0)
	img = HIDE[None, None, :] * (0.88 + 0.2 * n)[:, :, None]
	ys, xs = np.mgrid[0:h, 0:w]
	edge = np.minimum.reduce([xs, ys, w - 1 - xs, h - 1 - ys]).astype(float)
	burn = np.clip(1.0 - edge / 7.0, 0.0, 1.0) ** 1.5 * (0.7 + 0.3 * _noise(h, w, 13, 4.0))
	img = img * (1.0 - 0.45 * burn)[:, :, None]
	# the river: a wavy band from the top left to the bottom
	river = [(int(8 + 0.9 * k), int(4 + k * 0.62 + 4 * math.sin(k / 9.0))) for k in range(0, 110, 3)]
	_line(img, river, INK * 0.95, width=2)
	# hill marks: little carets
	for cx, cy in ((26, 18), (34, 14), (42, 19), (78, 52), (86, 47), (94, 53), (20, 58)):
		_line(img, [(cx - 3, cy + 2), (cx, cy - 2), (cx + 3, cy + 2)], INK)
	# the camp: a small ring, bottom left
	camp = (18, 44)
	for a in np.linspace(0, 2 * math.pi, 16):
		x, y = int(round(camp[0] + 3 * math.cos(a))), int(round(camp[1] + 3 * math.sin(a)))
		img[y, x] = INK
	# the trail: dashes across the river to the X
	trail = [(22, 42), (34, 37), (46, 36), (58, 30), (70, 31), (82, 25), (92, 22)]
	for k, (p, q) in enumerate(zip(trail, trail[1:])):
		mid = ((p[0] + q[0]) / 2.0, (p[1] + q[1]) / 2.0)
		_line(img, [p, mid], INK)
	# the red X where the trail ends
	xc, yc = 97, 20
	_line(img, [(xc - 4, yc - 4), (xc + 4, yc + 4)], RED, width=2)
	_line(img, [(xc - 4, yc + 4), (xc + 4, yc - 4)], RED, width=2)
	return img


def paint_back(w, h):
	n = 0.5 * _noise(h, w, 21, 7.0) + 0.5 * _noise(h, w, 22, 2.5)
	return HIDE_BACK[None, None, :] * (0.85 + 0.25 * n)[:, :, None]


def build():
	"""The sheet as triangles with per-corner UVs (texture pixels) and one normal per face."""
	ring = np.array(OUTLINE, float)
	fw, fh = int(round(W * PPM)), int(round(H * PPM))

	def px(at, y, z):
		# the front seen from +X has +Y on the viewer's right; texture rows run down from the top (z = +H/2)
		return (at[0] + (y + W / 2) / W * (fw - 1), at[1] + (H / 2 - z) / H * (fh - 1))

	tris, uvs, normals = [], [], []

	def tri(a, b, c, ua, ub, uc):
		n = np.cross(np.subtract(b, a), np.subtract(c, a))
		tris.append((a, b, c)); uvs.append((ua, ub, uc)); normals.append(n / np.linalg.norm(n))

	centre = ring.mean(0)
	# front (+X): wound counter-clockwise seen from +X
	for (y0, z0), (y1, z1) in zip(ring, np.roll(ring, -1, 0)):
		a, b, c = (T / 2, centre[0], centre[1]), (T / 2, y0, z0), (T / 2, y1, z1)
		if np.cross(np.subtract(b, a), np.subtract(c, a))[0] < 0:
			b, c = c, b
		tri(a, b, c, px(FRONT_PX, a[1], a[2]), px(FRONT_PX, b[1], b[2]), px(FRONT_PX, c[1], c[2]))
	# back (-X): the same fan, the other way round (its picture mirrored, as the flesh side would be)
	for (y0, z0), (y1, z1) in zip(ring, np.roll(ring, -1, 0)):
		a, b, c = (-T / 2, centre[0], centre[1]), (-T / 2, y0, z0), (-T / 2, y1, z1)
		if np.cross(np.subtract(b, a), np.subtract(c, a))[0] > 0:
			b, c = c, b
		tri(a, b, c, px(BACK_PX, -a[1], a[2]), px(BACK_PX, -b[1], b[2]), px(BACK_PX, -c[1], c[2]))
	# the cut edge: one quad per outline side, all on the edge patch
	e = (EDGE_PX[0] + 8.0, EDGE_PX[1] + 8.0)
	for (y0, z0), (y1, z1) in zip(ring, np.roll(ring, -1, 0)):
		p0f, p1f, p0b, p1b = (T / 2, y0, z0), (T / 2, y1, z1), (-T / 2, y0, z0), (-T / 2, y1, z1)
		out = np.array([0.0, y0 + y1 - 2 * centre[0], z0 + z1 - 2 * centre[1]])
		for a, b, c in ((p0f, p0b, p1b), (p0f, p1b, p1f)):
			if np.dot(np.cross(np.subtract(b, a), np.subtract(c, a)), out) < 0:
				b, c = c, b
			tri(a, b, c, e, e, e)

	m = Mesh(np.array(tris, float), np.zeros(len(tris), int))
	uv = np.array(uvs, float)
	m.uv = np.stack([uv[..., 0] / TEX, 1 - uv[..., 1] / TEX], -1)   # v flipped for the image (quadkit.to_mesh)
	m.face_normals = np.array(normals, float)

	img = np.zeros((TEX, TEX, 3))
	img[:, :] = EDGE
	img[FRONT_PX[1]:FRONT_PX[1] + fh, FRONT_PX[0]:FRONT_PX[0] + fw] = paint_front(fw, fh)
	img[BACK_PX[1]:BACK_PX[1] + fh, BACK_PX[0]:BACK_PX[0] + fw] = paint_back(fw, fh)
	return m, Image.fromarray(np.clip(img, 0, 255).astype(np.uint8), "RGB")


def write(m, img):
	out_dir = os.path.join(ROOT, "Assets", *REL_DIR.split("/"))
	os.makedirs(out_dir, exist_ok=True)
	e = Mesh(m.tris @ ENGINE_YAW.T, m.mat)
	e.uv = m.uv
	e.face_normals = np.asarray(m.face_normals) @ ENGINE_YAW.T
	export.write_obj(os.path.join(out_dir, f"{NAME}.obj"), e, NAME)
	img.save(os.path.join(out_dir, f"{NAME}.png"))
	with open(os.path.join(out_dir, f"{NAME}.vmat"), "w", newline="\n") as f:
		f.write(f"// {NAME} - Tools/item_models/feral_wall_map.py\n" + export.vmat_text(f"{REL_DIR}/{NAME}.png", 0.9, 1.0, flat=False))
	start = export.VMDL.index("\t\t\t{{\n\t\t\t\t_class = \"PhysicsShapeList\"")
	end = export.VMDL.index("\t\t\t{{\n\t\t\t\t_class = \"RenderMeshList\"")
	vmdl = export.VMDL[:start] + export.VMDL[end:]
	with open(os.path.join(out_dir, f"{NAME}.vmdl"), "w", newline="\n") as f:
		f.write(vmdl.format(name=NAME, vmat=f"{REL_DIR}/{NAME}.vmat", obj=f"{REL_DIR}/{NAME}.obj", scale=export.IMPORT_SCALE))


def main():
	m, img = build()
	lo, hi = m.bounds()
	s = hi - lo
	print(f"{NAME}: {len(m.tris)} tris, texture {img.size}, size {s[0]:.3f} x {s[1]:.3f} x {s[2]:.3f} m (x y z), "
		  f"centre {((lo + hi) / 2).round(4)}; SizesMeters (table Y, X, Z) new( {s[1]:.3f}f, {s[0]:.3f}f, {s[2]:.3f}f )")
	write(m, img)


if __name__ == "__main__":
	main()
