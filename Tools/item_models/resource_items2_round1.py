"""Flint, bone and animal fat, round 1 (Mark 2026-12-06, with two photos).
Flint - "This is the color I want for the flint. It's also way too jagged": a flat, rounded-off nodule with a few broad
struck faces instead of spikes, in the photo's pale grey with a hint of lavender (lighter where a face turns up, a warm
grey in the hollows), a few dark specks, faint ripples across a face, and a slight glassy shine.
Animal fat - "should look like this, like a white slab": a soft-edged slab of fat lying flat. Pale pink-white on top with
one faint red streak, two layers showing down the sides (whiter below, a touch pinker above, a seam between), tan skin
underneath. Edges rolled, waxy sheen.
Bone - "make it look like our bone sword's bone": one femur in a single skin, eight flat sides like the sword, knuckles
swelling out of the shaft at both ends (not lumps stuck on). Its texture is cut straight from the bone sword's own
painting: the pale grained blade bone along the shaft and the sword's stained knuckle at each end.
All under MODEL_RULES.md: four-sided panels on whole pixels, no stray triangles (the script prints each one's score).
Run: python Tools/item_models/resource_items2_round1.py   Nothing is written to Assets."""
import math, os, sys
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import quadkit  # noqa: E402
import grapple_round1 as gr  # noqa: E402
import resource_items_round1 as r1  # noqa: E402
import resource_items_round7 as r7  # noqa: E402
import resource_items_view as v1  # noqa: E402
from make_viewer import write_viewer  # noqa: E402

PPM = 256.0
img = lambda t: Image.fromarray(np.clip(np.round(t), 0, 255).astype(np.uint8), "RGB")


# ---------------------------------------------------------------- flint
F_HALF = np.array([0.050, 0.130, 0.092])                # a flat nodule, 26 x 18 x 10 cm (x is up)
F_BREAKS = [(-90, 0, 0.78), (90, 0, 0.90), (18, 40, 0.86), (-6, 165, 0.88), (30, 250, 0.84), (8, 320, 0.90)]   # broad struck faces
F_SHADOW, F_BASE, F_LIGHT = np.array([150, 144, 146.0]), np.array([182, 181, 187.0]), np.array([222, 223, 227.0])   # from Mark's photo
F_N, F_CELL = 3, 13


def flint():
	turn = r7.rot(0, 14)
	def place(p):
		d = turn @ (p / np.linalg.norm(p))
		v = d * F_HALF * (1 + 0.04 * math.sin(6.0 * d[1] + 0.7) * math.cos(4.0 * d[2]))
		for el, az, depth in F_BREAKS:
			e, a = math.radians(el), math.radians(az)
			nrm = np.array([math.sin(e), math.cos(e) * math.cos(a), math.cos(e) * math.sin(a)])
			reach = depth / math.sqrt(((nrm / F_HALF) ** 2).sum())
			if v @ nrm > reach: v = v * (reach / (v @ nrm))
		return v
	rng = np.random.default_rng(41)
	tris, uvs = [], []
	tex = np.zeros((256, 256, 3)) + F_BASE
	k = 0
	for axis in range(3):
		for sign in (-1, 1):
			a, b = [(1, 2), (0, 2), (0, 1)][axis]
			grid = np.zeros((F_N + 1, F_N + 1, 3))
			for i in range(F_N + 1):
				for j in range(F_N + 1):
					p = np.zeros(3); p[axis] = sign; p[a] = math.tan(math.radians(-45 + 90 * i / F_N)); p[b] = math.tan(math.radians(-45 + 90 * j / F_N))
					grid[i, j] = place(p)
			ox, oy = 4 + (k % 3) * (F_N * F_CELL + 6), 4 + (k // 3) * (F_N * F_CELL + 6)
			for i in range(F_N):
				for j in range(F_N):
					q = [grid[i, j], grid[i + 1, j], grid[i + 1, j + 1], grid[i, j + 1]]
					u0, v0 = ox + i * F_CELL, oy + j * F_CELL
					c = sum(q) / 4
					quadkit._quad(q, [(u0, v0), (u0 + F_CELL, v0), (u0 + F_CELL, v0 + F_CELL), (u0, v0 + F_CELL)], c, tris, uvs)
					nr = np.cross(q[2] - q[0], q[3] - q[1]); nr /= np.linalg.norm(nr)
					if nr @ c < 0: nr = -nr
					lit = 0.5 + 0.5 * nr[0] + 0.12 * float(nr @ r7.SUN) * (1 - abs(nr[0]))
					tone = F_SHADOW * (1 - min(lit / 0.6, 1)) + F_BASE * min(lit / 0.6, 1) if lit < 0.6 else F_BASE * (1 - (lit - 0.6) / 0.4 * 0.55) + F_LIGHT * (lit - 0.6) / 0.4 * 0.55
					yy, xx = np.mgrid[0:F_CELL, 0:F_CELL]
					ripple = np.sin(np.hypot(xx - rng.choice([-6, F_CELL + 6]), yy - rng.choice([-6, F_CELL + 6])) * 1.15) * 0.018    # the faint rings a struck face carries
					blk = tone[None, None, :] * (1 + ripple)[..., None] + (rng.random((F_CELL, F_CELL, 1)) - 0.5) * 3
					if rng.random() < 0.35:
						blk[int(rng.integers(1, F_CELL - 1)), int(rng.integers(1, F_CELL - 1))] *= 0.62             # a dark speck
					tex[v0:v0 + F_CELL, u0:u0 + F_CELL] = blk
			k += 1
	T = np.array(tris); T = T - np.array([T.reshape(-1, 3)[:, 0].min(), 0, 0])
	return quadkit.to_mesh([(T, np.array(uvs, float))]), img(tex)


# ---------------------------------------------------------------- animal fat
def fat():
	L2, W2, r = 0.130, 0.075, 0.022                         # half length, half width, corner radius
	corners = [(L2 - r, W2 - r, 0), (-(L2 - r) - 0.006, W2 - r, 90), (-(L2 - r), -(W2 - r) + 0.004, 180), (L2 - r + 0.008, -(W2 - r), 270)]   # not quite a rectangle: it was cut by hand
	outline = [(cy + r * math.cos(math.radians(a0 + d)), cz + r * math.sin(math.radians(a0 + d))) for cy, cz, a0 in corners for d in (0, 45, 90)]
	rings = [(0.000, 0.955, (0.0, 0.0)), (0.009, 1.0, (0.0, 0.0)), (0.035, 1.0, (0.002, -0.001)), (0.061, 0.99, (0.004, -0.002)), (0.070, 0.945, (0.004, -0.002))]
	loop = np.array(outline + [outline[0]]); n = len(outline)
	g = np.array([[(x, sy + k * y, sz + k * z) for (y, z) in loop] for x, k, (sy, sz) in rings])
	ux = [0, 2, 9, 16, 18]                                   # 18 px = the slab's 7 cm of height
	vy = r1.steps(loop); H = int(vy[-1])
	caps = [(70.0, 40.0), (70.0, 100.0)]
	parts = [quadkit.skin(g, ux, list(vy)), quadkit.cap(g[0, :n], (-1, 0, 0), caps[0], PPM, (0, 1, 0), (0, 0, 1)), quadkit.cap(g[-1, :n], (1, 0, 0), caps[1], PPM, (0, 1, 0), (0, 0, 1))]
	rng = np.random.default_rng(57)
	skin, low, seam, high, top = np.array([214, 170, 136.0]), np.array([238, 220, 208.0]), np.array([224, 196, 186.0]), np.array([242, 218, 210.0]), np.array([243, 220, 208.0])
	tex = np.zeros((256, 256, 3)) + top
	side = np.zeros((H, 18, 3))
	side[:, 0:2] = skin; side[:, 2:9] = low; side[:, 9] = seam; side[:, 10:18] = high
	side += (gr.noise(rng, H, 18, 5)[..., None] - 0.5) * 8      # soft, uneven, never speckled
	tex[:H, :18] = side
	def face(base, h, w):
		return base + (gr.noise(rng, h, w, 4)[..., None] - 0.5) * 9 + (gr.noise(rng, h, w, 9)[..., None] - 0.5) * 4
	tex[4:76, 24:116] = face(skin, 72, 92)                       # underneath: the skin
	t = face(top, 72, 92)
	streak = np.exp(-((np.arange(72)[:, None] - 27 - 2 * np.sin(np.arange(92)[None, :] / 7.0)) / 1.2) ** 2) * np.clip((np.arange(92)[None, :] - 40) / 10, 0, 1) * np.clip((76 - np.arange(92)[None, :]) / 8, 0, 1)
	t = t * (1 - 0.55 * streak[..., None]) + np.array([206, 128, 122.0]) * 0.55 * streak[..., None]    # one faint red streak near an edge
	tex[64:136, 24:116] = t
	tex[4:64, 24:116] = face(skin, 60, 92)
	m = quadkit.to_mesh(parts)
	return m, img(tex)


# ---------------------------------------------------------------- bone
BONE_PX = [0, 3, 9, 18, 28, 40, 56, 75, 91, 103, 113, 122, 128, 131]
BONE_R = [.016, .030, .040, .041, .032, .025, .022, .021, .023, .029, .037, .040, .032, .017]
BONE_OVAL = [.25, .28, .30, .28, .18, .06, 0, 0, .05, .15, .26, .30, .28, .25]


def bone():
	import bone_sword_round11 as sw
	_, atlas = sw.build("right", "shaft", False)
	strip = np.asarray(atlas, float)[192:256]                # the sword's own bone painting, pommel -> tip
	rows = slice(8, 56)                                      # between its two rows of tooth sockets
	knuckle, shaft = strip[rows, 10:66], strip[rows, 115:246]   # the sword's stained knuckle; its pale grained blade bone
	band = np.zeros((48, 131, 3))
	for x in range(131):                                     # knuckle painting at each end, easing into the shaft's over 16 px
		wl, wr = np.clip((48 - x) / 16, 0, 1), np.clip((x - 83) / 16, 0, 1)
		band[:, x] = shaft[:, x] * (1 - wl - wr) + knuckle[:, min(x, 55)] * wl + knuckle[:, min(130 - x, 55)] * wr
	for i in range(6):                                       # the last rows ease into the first, so it wraps round the bone
		w = (i + 1) / 7
		band[42 + i] = band[42 + i] * (1 - w) + band[0] * w
	L = BONE_PX[-1] / PPM
	th = [2 * math.pi * (j + 0.5) / 8 for j in range(9)]
	g = np.array([[(p / PPM, R * 0.92 * (1 - 0.6 * a) * math.cos(t), 0.006 * math.sin(math.pi * p / PPM / L) + R * (1 + a) * math.sin(t)) for t in th] for p, R, a in zip(BONE_PX, BONE_R, BONE_OVAL)])
	caps = [(150.0, 20.0), (190.0, 20.0)]
	parts = [quadkit.skin(g, BONE_PX, [j * 6 for j in range(9)]), quadkit.cap(g[0, :8], (-1, 0, 0), caps[0], PPM, (0, 1, 0), (0, 0, 1)), quadkit.cap(g[-1, :8], (1, 0, 0), caps[1], PPM, (0, 1, 0), (0, 0, 1))]
	tex = np.zeros((256, 256, 3)) + band.reshape(-1, 3).mean(0)
	tex[:48, :131] = band
	tex[4:36, 134:166] = knuckle[8:40, 0:32]; tex[4:36, 174:206] = knuckle[8:40, 8:40]
	return quadkit.to_mesh(parts), img(tex)


def main():
	fm, ft = flint(); bm, bt = bone(); am, at = fat()
	for nm, m in (("flint", fm), ("bone", bm), ("animal fat", am)):
		quadkit.panelize(m, name=nm); lo, hi = m.bounds(); print("   size", np.round(hi - lo, 3))
	quadkit.smooth(am, crease_deg=62)
	old = [v1.obj_item("flint", "flint", "Flint, in game now"), v1.obj_item("bone", "bone", "Bone, in game now"), v1.obj_item("animal_fat", "animal_fat", "Animal fat, in game now")]
	write_viewer(os.path.join(HERE, "preview", "variants", "resource_items2_viewer.html"), "Flint, bone, animal fat viewer",
				 [("New flint", fm, ft, 1.0, 0.35), ("New bone", bm, bt), ("New animal fat", am, at, 1.0, 0.2)] + old)
	print("wrote viewer")


if __name__ == "__main__":
	main()
