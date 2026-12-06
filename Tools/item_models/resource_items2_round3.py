"""Bone and animal fat, round 3 (Mark 2026-12-06: "Can you make the bumps at the bottom of the bone? Animal fat also
looks really artificial"). Flint is round 2's.
Bone: the bottom end now has a femur's two knuckles - the end widens into two rounded bumps side by side with a groove
running between them across the end - all one skin with the shaft (twelve sides now, so the bumps can be round).
Texture still cut from the bone sword's painting.
Animal fat: round 1 was a machined block. This one is a hand-cut slab: its outline wanders, its sides bulge and lean,
the top is not level (it sags toward one corner and humps in the middle), and the seam between the two layers of fat
waves along the sides instead of running ruler-straight. Top is blotchier, the sheen is much lower.
Both pass the no-corner-sticks-out rule (quadkit.settle_peaks) and have no stray triangles (MODEL_RULES.md).
Run: python Tools/item_models/resource_items2_round3.py   Nothing is written to Assets."""
import math, os, sys
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import quadkit  # noqa: E402
import grapple_round1 as gr  # noqa: E402
import resource_items_round1 as r1  # noqa: E402
import resource_items2_round1 as b1  # noqa: E402
import resource_items2_round2 as b2  # noqa: E402
import resource_items_view as v1  # noqa: E402
from make_viewer import write_viewer  # noqa: E402

PPM = 256.0


# ---------------------------------------------------------------- bone
SIDES = 12
B_PX = [0, 4, 10, 19, 29, 41, 56, 75, 91, 103, 113, 122, 128, 131]
B_R = [.030, .042, .046, .040, .030, .024, .022, .021, .023, .029, .037, .040, .032, .017]
B_LOBE = [1.0, 1.0, 0.95, 0.65, 0.28, 0.06, 0, 0, 0, 0, 0, 0, 0, 0]       # how much of the two-knuckle shape each ring has
B_DROP = [0.024, 0.012, 0.003, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]         # the knuckles reach further down than the groove between them
B_OVAL = [0, 0, 0, 0, 0, .04, 0, 0, .05, .15, .26, .30, .28, .25]


def bone():
	import bone_sword_round11 as sw
	_, atlas = sw.build("right", "shaft", False)
	strip = np.asarray(atlas, float)[192:256]
	rows = slice(8, 56)
	knuckle, shaft = strip[rows, 10:66], strip[rows, 115:246]
	band = np.zeros((48, 131, 3))
	for x in range(131):
		wl, wr = np.clip((48 - x) / 16, 0, 1), np.clip((x - 83) / 16, 0, 1)
		band[:, x] = shaft[:, x] * (1 - wl - wr) + knuckle[:, min(x, 55)] * wl + knuckle[:, min(130 - x, 55)] * wr
	for i in range(6):
		w = (i + 1) / 7
		band[42 + i] = band[42 + i] * (1 - w) + band[0] * w
	L = B_PX[-1] / PPM
	th = [math.pi / 2 + 2 * math.pi * (j + 0.5) / SIDES for j in range(SIDES + 1)]   # starts beside the z axis, so the end's strips run along the groove
	g = []
	for p, R, lobe, drop, oval in zip(B_PX, B_R, B_LOBE, B_DROP, B_OVAL):
		ring = []
		for t in th:
			s = abs(math.sin(t))                              # 1 toward either knuckle (z), 0 on the groove line (y)
			rad = R * ((1 - lobe) + lobe * (0.42 + 0.98 * s ** 0.7))
			ring.append((p / PPM - drop * s ** 1.5, rad * 0.92 * (1 - 0.6 * oval) * math.cos(t), 0.006 * math.sin(math.pi * p / PPM / L) + rad * (1 + oval) * math.sin(t)))
		g.append(ring)
	g = np.array(g)
	caps = [(160.0, 24.0), (210.0, 24.0)]
	parts = [quadkit.skin(g, B_PX, [j * 4 for j in range(SIDES + 1)]), quadkit.cap(g[0, :SIDES], (-1, 0, 0), caps[0], PPM, (0, 1, 0), (0, 0, 1)), quadkit.cap(g[-1, :SIDES], (1, 0, 0), caps[1], PPM, (0, 1, 0), (0, 0, 1))]
	tex = np.zeros((256, 256, 3)) + band.reshape(-1, 3).mean(0)
	tex[:48, :131] = band
	tex[2:46, 138:182] = knuckle[2:46, 4:48]; tex[2:46, 188:232] = knuckle[2:46, 10:54]
	m = quadkit.to_mesh(parts)
	lo = m.tris.reshape(-1, 3)[:, 0].min(); m.tris = m.tris - np.array([lo, 0, 0])
	return m, b1.img(tex)


# ---------------------------------------------------------------- animal fat
def fat():
	n = 16
	L2, W2 = 0.132, 0.074
	outline = []
	for j in range(n):                                       # a rounded rectangle that was cut by hand: every corner a little different
		a = 2 * math.pi * (j + 0.5) / n
		c, s = math.cos(a), math.sin(a)
		k = 1.0 / max(abs(c) / L2, abs(s) / W2)              # the rectangle
		k = min(k, 0.94 * math.hypot(L2, W2))                # corners cut back
		k *= 1 + 0.045 * math.sin(3 * a + 0.6) + 0.03 * math.sin(5 * a - 1.2)
		outline.append((k * c, k * s))
	heights = [0.000, 0.008, 0.026, 0.044, 0.062, 0.070]
	scale = [0.93, 1.0, 1.02, 1.01, 0.985, 0.92]
	loop = outline + [outline[0]]
	g = []
	for i, (x, k) in enumerate(zip(heights, scale)):
		ring = []
		for j, (y, z) in enumerate(loop):
			a = 2 * math.pi * ((j % n) + 0.5) / n
			bulge = 1 + 0.02 * math.sin(2 * a + 1.7 * i)                                   # the sides bulge and lean, differently at each level
			top = (i / (len(heights) - 1)) ** 2
			lift = top * (0.006 * math.sin(a + 0.9) - 0.007 * math.cos(2 * a) - 0.004)     # the top is not level: it sags to one corner
			ring.append((x + lift, k * bulge * y + 0.004 * top, k * bulge * z - 0.003 * top))
		g.append(ring)
	g = np.array(g)
	ux = [0, 2, 7, 11, 16, 18]
	vy = r1.steps(np.array(loop)); H = int(vy[-1])
	caps = [(72.0, 40.0), (72.0, 104.0)]
	parts = [quadkit.skin(g, ux, list(vy)), quadkit.cap(g[0, :n], (-1, 0, 0), caps[0], PPM, (0, 1, 0), (0, 0, 1)), quadkit.cap(g[-1, :n], (1, 0, 0), caps[1], PPM, (0, 1, 0), (0, 0, 1))]
	rng = np.random.default_rng(57)
	skin, low, seam, high, top_c = np.array([212, 168, 134.0]), np.array([238, 222, 210.0]), np.array([222, 194, 184.0]), np.array([242, 216, 208.0]), np.array([243, 220, 208.0])
	tex = np.zeros((256, 256, 3)) + top_c
	side = np.zeros((H, 18, 3))
	for y in range(H):                                       # the layers wave as they go round the slab
		sk = 2 + (1 if math.sin(y / 9.0 + 0.4) > 0.5 else 0)
		sm = int(round(9 + 1.6 * math.sin(y / 11.0) + 1.0 * math.sin(y / 4.3 + 1.0)))
		side[y, :sk] = skin; side[y, sk:sm] = low; side[y, sm] = seam; side[y, sm + 1:] = high
	side += (gr.noise(rng, H, 18, 6)[..., None] - 0.5) * 12
	tex[:H, :18] = side

	def face(base, h, w, strength):
		c = base + (gr.noise(rng, h, w, 3)[..., None] - 0.5) * strength + (gr.noise(rng, h, w, 8)[..., None] - 0.5) * strength * 0.5
		return c
	tex[0:80, 24:120] = face(skin, 80, 96, 14)
	t = face(top_c, 80, 96, 12)
	pink = np.clip(gr.noise(rng, 80, 96, 4) * 1.8 - 0.85, 0, 1)[..., None] * 0.35                 # soft pinker patches where it lay against the meat
	t = t * (1 - pink) + np.array([232, 188, 182.0]) * pink
	streak = np.exp(-((np.arange(80)[:, None] - 30 - 2 * np.sin(np.arange(96)[None, :] / 7.0)) / 1.2) ** 2) * np.clip((np.arange(96)[None, :] - 44) / 10, 0, 1) * np.clip((80 - np.arange(96)[None, :]) / 8, 0, 1)
	t = t * (1 - 0.5 * streak[..., None]) + np.array([206, 128, 122.0]) * 0.5 * streak[..., None]
	tex[64:144, 24:120] = t
	tex[0:64, 24:120] = face(skin, 64, 96, 14)
	m = quadkit.to_mesh(parts)
	lo = m.tris.reshape(-1, 3)[:, 0].min(); m.tris = m.tris - np.array([lo, 0, 0])
	return m, b1.img(tex)


def main():
	fm, ft = b2.flint(); bm, bt = bone(); am, at = fat(); pb, pbt = b1.bone(); pa, pat = b1.fat()
	for nm, m in (("bone", bm), ("animal fat", am)):
		before, after, sharpest = quadkit.settle_peaks(m, 35.0)
		print(f"{nm}: corners sticking out before {before}, after {after}; sharpest now {sharpest:.0f} deg")
		quadkit.panelize(m, name=nm); lo, hi = m.bounds(); print("   size", np.round(hi - lo, 3))
	for m in (fm, pb, pa): quadkit.panelize(m, quiet=True)
	quadkit.smooth(am, crease_deg=62); quadkit.smooth(pa, crease_deg=62)
	write_viewer(os.path.join(HERE, "preview", "variants", "resource_items2_viewer.html"), "Flint, bone, animal fat viewer",
				 [("Bone: two knuckles at the bottom", bm, bt), ("Animal fat: hand-cut slab", am, at, 1.0, 0.07), ("Flint", fm, ft, 1.0, 0.35),
				  ("Previous bone", pb, pbt), ("Previous animal fat", pa, pat, 1.0, 0.2), v1.obj_item("bone", "bone", "Bone, in game now")])
	print("wrote viewer")


if __name__ == "__main__":
	main()
