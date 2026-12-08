"""Grapple gear round 1 (Mark 2026-12-05: "add more texturing ... like rusty metal ... made out of scrap, wood and rope").
Same meshes as the game (read from grapple_gear.fbx); what changes is how they are textured:
 1. UVs. The shipped model maps every face to one random 8-pixel spot, so each face is a flat colour and no painted
    detail can ever show. Here every face is laid out at 256 px/m by where it is on the model (box projection: +X, the
    forearm / flight line, always runs along the texture's rows), so marks carry across neighbouring faces.
 2. The atlas, same six regions, repainted as the three materials:
      cuff            leather  -> weathered wood slats, grain along the forearm
      cuff lips       stitching -> a rope binding
      bands, barrel, fin, hook  -> rusted iron
      housing         -> rusted sheet steel, darker and bluer under the rust
      drum cheeks, muzzle ring, lever, hook collar (was brass) -> scrap with chipped old yellow paint
      rope drum       -> wound rope
    Each region is painted as a tile that repeats seamlessly, with a margin, so a face never samples its neighbour.
Run: python Tools/item_models/grapple_round1.py   ->  preview/variants/grapple_viewer.html. Nothing in Assets changes."""
import math, os, sys
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, HERE)
from itemgen.mesh import Mesh  # noqa: E402
from fbx_read import read_fbx  # noqa: E402
from make_viewer import write_viewer  # noqa: E402

DIR = os.path.join(ROOT, "Assets", "models", "tools", "grapple_gear")
PPM = 256.0
REGIONS = {"leather": (0, 0, 128, 128), "housing": (128, 0, 128, 128), "iron": (0, 128, 128, 128),
		   "brass": (128, 128, 64, 64), "coil": (192, 128, 64, 64), "stitch": (128, 192, 128, 64),
		   "iron_clean": (0, 256, 128, 64)}   # extra row under the game's 256 x 256 layout: the same band rust with no orange splotches
ATLAS_H = 320
PERIOD = {"leather": (88, 62), "housing": (88, 88), "iron": (88, 88), "brass": (40, 40), "coil": (40, 40), "stitch": (88, 40), "iron_clean": (88, 40)}   # tile size; the rest of each region is margin


def load(name, meshes, reuv):
	tris, uvs = meshes[name]
	t = np.stack([-tris[..., 1], tris[..., 0], tris[..., 2]], -1)   # undo the export's quarter turn
	m = Mesh(t, np.zeros(len(t), int))
	m.uv = uvs.copy()
	if reuv:
		nrm = m.normals()
		for i in range(len(t)):
			px, py = uvs[i, :, 0].mean() * 256, (1 - uvs[i, :, 1].mean()) * 256
			reg = next(k for k, (x0, y0, w, h) in REGIONS.items() if x0 <= px < x0 + w and y0 <= py < y0 + h)
			if reg == "iron" and name == "grapple_gauntlet" and t[i, :, 0].mean() > 0.03:
				reg = "iron_clean"                                    # the top band: plain rust, no splotches (Mark 2026-12-05)
			x0, y0, w, h = REGIONS[reg]
			pw, ph = PERIOD[reg]
			ax = int(np.argmax(np.abs(nrm[i])))
			ua, va = {0: (2, 1), 1: (0, 2), 2: (0, 1)}[ax]            # X along the rows whenever the face has any, Y down the columns
			cu, cv = t[i, :, ua] * PPM, t[i, :, va] * PPM
			cu, cv = cu - math.floor(cu.min() / pw) * pw, cv - math.floor(cv.min() / ph) * ph
			m.uv[i, :, 0] = (x0 + cu) / 256.0
			assert cu.max() <= w and cv.max() <= h, (reg, cu.max(), cv.max())
			m.uv[i, :, 1] = 1 - (y0 + cv) / ATLAS_H
	return m


# ---------------------------------------------------------------- painting (every tile wraps on both axes)
def noise(rng, h, w, cells):
	g = rng.random((cells, cells))
	yy, xx = np.meshgrid(np.arange(h) / h * cells, np.arange(w) / w * cells, indexing="ij")
	y0, x0 = yy.astype(int) % cells, xx.astype(int) % cells
	fy, fx = yy - np.floor(yy), xx - np.floor(xx)
	fy, fx = fy * fy * (3 - 2 * fy), fx * fx * (3 - 2 * fx)
	y1, x1 = (y0 + 1) % cells, (x0 + 1) % cells
	return g[y0, x0] * (1 - fy) * (1 - fx) + g[y1, x0] * fy * (1 - fx) + g[y0, x1] * (1 - fy) * fx + g[y1, x1] * fy * fx


def rusty(rng, ph, pw, steel, amount):
	"""Bare metal going to rust: broad soft tone, rust in ragged patches with a dark core and a bright rim, runs of
	rust dragged down from each patch, pits inside the rust, a few bright scratches on what is still metal."""
	col = np.zeros((ph, pw, 3)) + np.array(steel, float)
	col += (noise(rng, ph, pw, 3)[..., None] - 0.5) * 22
	m = noise(rng, ph, pw, 4) + 0.45 * noise(rng, ph, pw, 9) + 0.2 * noise(rng, ph, pw, 17)
	thr = np.quantile(m, 1 - amount)
	rust = m > thr
	depth = np.clip((m - thr) / 0.25, 0, 1)
	col[rust] = (np.array([150, 82, 40.0]) * (1 - depth[rust, None]) + np.array([92, 48, 28.0]) * depth[rust, None])
	rim = (m > thr - 0.035) & ~rust
	col[rim] = (184, 112, 58)
	for x in range(pw):                                     # runs: rust carried down the metal below a patch
		for y in range(ph):
			if rust[y, x] and not rust[(y + 1) % ph, x] and rng.random() < 0.45:
				for k in range(1, int(rng.integers(3, 11))):
					yy = (y + k) % ph
					if rust[yy, x]:
						break
					col[yy, x] = col[yy, x] * (k / 11) + np.array([160, 96, 52.0]) * (1 - k / 11)
	pits = rust & (rng.random((ph, pw)) < 0.07)
	col[pits] = (58, 30, 20)
	for _ in range(max(2, pw // 14)):                       # scratches down to bright metal
		y, x, ln = int(rng.integers(0, ph)), int(rng.integers(0, pw)), int(rng.integers(5, 16))
		for k in range(ln):
			if not rust[y, (x + k) % pw]:
				col[y, (x + k) % pw] += 34
	return col


def flat_rust(rng, ph, pw, tone, splotch=1.0):
	"""Plain rusted scrap (Mark 2026-12-05: "standard flat rust not like flakey"): one even rust-brown all over, with slow
	soft changes of tone and a faint grain. No bare-metal islands, no rims, no runs, no pits."""
	col = np.zeros((ph, pw, 3)) + np.array(tone, float)
	col += (noise(rng, ph, pw, 3)[..., None] - 0.5) * np.array([26, 20, 14.0])
	col += (noise(rng, ph, pw, 7)[..., None] - 0.5) * np.array([12, 9, 6.0])
	# tiny splotches of deeper orange on top of the flat rust (Mark 2026-12-05: "tiny splotches or edges of deeper orange
	# hue") - small, uneven in size, scattered, each with a slightly softer rim; not a broad wash
	k = max(4, max(ph, pw) // 7)
	m = noise(rng, ph, pw, k) + 0.35 * noise(rng, ph, pw, k * 2)
	thr = np.quantile(m, 0.945)
	spl = np.clip((m - thr) / 0.05, 0, 1)[..., None] * 0.38 + np.clip((m - thr + 0.05) / 0.05, 0, 1)[..., None] * 0.14
	spl = spl * splotch
	col = col * (1 - spl) + np.array([186, 88, 26.0]) * spl
	for _ in range(ph * pw // 40):
		y, x, ln = int(rng.integers(0, ph)), int(rng.integers(0, pw)), int(rng.integers(3, 9))
		col[y, np.arange(x, x + ln) % pw] += rng.choice([-5, 5])
	return col


def painted(rng, ph, pw):
	"""Scrap that was once painted: faded yellow, chipped back to rust in ragged islands, grime in the hollows."""
	under = rusty(rng, ph, pw, (84, 80, 82), 0.75)
	col = np.zeros((ph, pw, 3)) + np.array([190, 152, 58.0])
	col += (noise(rng, ph, pw, 3)[..., None] - 0.5) * 30
	col -= (noise(rng, ph, pw, 6)[..., None] > 0.62) * 16
	m = noise(rng, ph, pw, 4) + 0.5 * noise(rng, ph, pw, 10)
	thr = np.quantile(m, 0.58)
	chip = m > thr
	col[chip] = under[chip]
	edge = (m > thr - 0.03) & ~chip
	col[edge] = (120, 92, 40)                               # the lifted edge of the paint, in shadow
	return col


BARK = os.path.join(os.path.dirname(os.path.dirname(HERE)), "Assets", "materials", "environment", "cloverHills", "trees", "cloverTree", "bark.png")


def wood(rng, ph, pw):
	"""The same wood as the club (Mark 2026-12-05: "make the wood here look like the club wood"): the Clover Hills
	tree's own bark.png, read from the same part of the image the club uses, grain along the rows. The last few
	rows and columns are cross-faded into what lies just before the tile, so it wraps with no seam."""
	src = np.asarray(Image.open(BARK).convert("RGB"), float)
	x0, y0, F = 90, 194, 8                                  # the club's own band (rows 194-255), where the bark runs lengthwise
	assert ph == 62
	t = src[y0:y0 + ph, x0:x0 + pw].copy()
	for i in range(F):
		w = (i + 1) / (F + 1)
		t[ph - F + i] = t[ph - F + i] * (1 - w) + src[y0 - F + i, x0:x0 + pw] * w
	left = src[y0:y0 + ph, x0 - F:x0].copy()
	for i in range(F):                                      # the strip left of the tile, with the same row fade
		w = (i + 1) / (F + 1)
		left[ph - F + i] = left[ph - F + i] * (1 - w) + src[y0 - F + i, x0 - F:x0] * w
	for i in range(F):
		w = (i + 1) / (F + 1)
		t[:, pw - F + i] = t[:, pw - F + i] * (1 - w) + left[:, i] * w
	return t


def rope(rng, ph, pw):
	"""Rope laid turn beside turn (4 px a turn, down the columns): each turn its own tone, a soft shadow between turns,
	faint slanted fibre marks. Low contrast throughout - a hard dark line that repeats is all the eye would see."""
	col = np.zeros((ph, pw, 3))
	for t in range(ph // 4):
		tone = np.array([176, 146, 100.0]) + rng.integers(-9, 10)
		for k, d in enumerate((10, 3, -5, -20)):
			col[t * 4 + k] = tone + d
	yy, xx = np.mgrid[0:ph, 0:pw]
	col += (((xx + (yy % 4)) % 4) == 0)[..., None] * -7.0
	return col


def atlas(rng):
	img = np.zeros((ATLAS_H, 256, 3))
	# All metal is the same plain rusted scrap, in three shades so the parts still read apart: bands / barrel / hook,
	# the darker housing, and the lighter pieces that used to be brass (no brass or paint anywhere now).
	for reg, tile in (("leather", wood), ("stitch", rope), ("coil", rope), ("brass", lambda r, h, w: flat_rust(r, h, w, (146, 88, 52))),
					  ("iron", lambda r, h, w: flat_rust(r, h, w, (124, 72, 44))), ("housing", lambda r, h, w: flat_rust(r, h, w, (98, 58, 40))),
					  ("iron_clean", lambda r, h, w: flat_rust(r, h, w, (124, 72, 44), 0.0))):
		x0, y0, w, h = REGIONS[reg]
		pw, ph = PERIOD[reg]
		t = tile(rng, ph, pw)
		img[y0:y0 + h, x0:x0 + w] = np.tile(t, (h // ph + 1, w // pw + 1, 1))[:h, :w]
	return Image.fromarray(np.clip(np.round(img / 3) * 3, 0, 255).astype(np.uint8), "RGB")


def main():
	meshes = read_fbx(os.path.join(DIR, "grapple_gear.fbx"))
	old = Image.open(os.path.join(DIR, "grapple_gear.png")).convert("RGB")
	new = atlas(np.random.default_rng(2026 + sum(map(ord, "grapple_gear"))))
	out = os.path.join(HERE, "preview", "variants")
	new.save(os.path.join(out, "grapple_atlas_round1.png"))
	write_viewer(os.path.join(out, "grapple_viewer.html"), "Grapple gear viewer",
				 [("Gauntlet: flat rust", load("grapple_gauntlet", meshes, True), new), ("Hook: flat rust", load("grapple_hook", meshes, True), new),
				  ("Gauntlet, in game now", load("grapple_gauntlet", meshes, False), old), ("Hook, in game now", load("grapple_hook", meshes, False), old)])
	print("wrote viewer")


if __name__ == "__main__":
	main()
