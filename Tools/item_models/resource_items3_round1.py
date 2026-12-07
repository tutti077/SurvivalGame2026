"""Fox meat, whitetail meat and jay feather, round 1 (Mark 2026-12-06: "all 3 of these need to be generated with our new
rules"). Same designs as in the game - a joint of meat on the bone, and a jay feather - rebuilt to MODEL_RULES.md:
flat four-sided panels on whole pixels, no stray triangles, no corner sticking out on its own, one continuous surface
(no part dropped on), texture that follows the shape instead of a mosaic of random patches.
Meat: one skin from the bone's knuckle end, down the bone, swelling into the meat and rounding off - the bone grows out
of the meat. The bone part wears the bone sword's bone; the meat is raw muscle with its grain running along the joint,
a pale membrane where it meets the bone and a few streaks of fat. Fox is a small orange-red joint; whitetail a bigger,
deeper, pinker venison joint, so the two are told apart at a glance.
Jay feather: one skin from the bare quill at the base to a rounded tip; its cross-section is thick along the quill and
thins to the vane's edges, so the quill runs down the middle. The vane is wider on one side, the feather curves gently.
Painted along the barbs: grey down at the base, jay blue with black bars slanting with the barbs, a white tip.
Run: python Tools/item_models/resource_items3_round1.py   Nothing is written to Assets."""
import math, os, sys
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import quadkit  # noqa: E402
import grapple_round1 as gr  # noqa: E402
import resource_items_round1 as r1  # noqa: E402
import resource_items2_round1 as b1  # noqa: E402
import resource_items_view as v1  # noqa: E402
from make_viewer import write_viewer  # noqa: E402

PPM = 256.0


def stretched_noise(rng, h, w, cells_round, along):
	"""Noise that wraps round the joint and is stretched `along` times along it (fibres run lengthwise)."""
	n = gr.noise(rng, h, max(2, w // along + 1), cells_round)
	x = np.linspace(0, n.shape[1] - 1, w)
	i = np.minimum(x.astype(int), n.shape[1] - 2); f = x - i
	return n[:, i] * (1 - f) + n[:, i + 1] * f


# ---------------------------------------------------------------- meat on the bone
SIDES = 12
# along the joint: (fraction of length, radius as a fraction of the meat's, knuckle lobe 0..1, part)
PROFILE = [(0.000, 0.40, 1.0, "bone"), (0.030, 0.56, 1.0, "bone"), (0.070, 0.46, 0.6, "bone"), (0.120, 0.27, 0.1, "bone"),
		   (0.200, 0.22, 0.0, "bone"), (0.290, 0.23, 0.0, "bone"), (0.330, 0.36, 0.0, "edge"), (0.390, 0.70, 0.0, "meat"),
		   (0.480, 0.92, 0.0, "meat"), (0.600, 1.00, 0.0, "meat"), (0.720, 0.98, 0.0, "meat"), (0.830, 0.86, 0.0, "meat"),
		   (0.920, 0.64, 0.0, "meat"), (0.975, 0.36, 0.0, "meat"), (1.000, 0.16, 0.0, "meat")]


def joint(L, R, base, deep, seed):
	rng = np.random.default_rng(seed)
	th = [math.pi / 2 + 2 * math.pi * (j + 0.5) / SIDES for j in range(SIDES + 1)]
	ph = rng.uniform(0, 2 * math.pi, 3)
	g = []
	for a, k, lobe, part in PROFILE:
		w = 0 if part == "bone" else min(1.0, (a - 0.30) / 0.15)      # lumps only on the meat, fading in from the bone
		ring = []
		for t in th:
			s = abs(math.sin(t))
			rad = R * k * ((1 - lobe) + lobe * (0.42 + 0.98 * s ** 0.7))
			rad *= 1 + w * (0.07 * math.sin(2 * t + ph[0] + 2.0 * a) + 0.05 * math.sin(3 * t + ph[1] - 3.0 * a))
			ring.append((a * L - 0.5 * lobe * R * k * s ** 1.5, rad * math.cos(t), rad * math.sin(t) * 0.92 + w * 0.012 * R / 0.06 * math.sin(math.pi * (a - 0.3) / 0.7)))
		g.append(ring)
	g = np.array(g)
	ux = r1.steps(g[:, 0])                                  # whole pixels along the joint
	W, H = int(ux[-1]), SIDES * 4
	caps = [(W + 26.0, 20.0), (W + 26.0, 60.0)]
	parts = [quadkit.skin(g, list(ux), [j * 4 for j in range(SIDES + 1)]),
			 quadkit.cap(g[0, :SIDES], (-1, 0, 0), caps[0], PPM, (0, 1, 0), (0, 0, 1)), quadkit.cap(g[-1, :SIDES], (1, 0, 0), caps[1], PPM, (0, 1, 0), (0, 0, 1))]
	m = quadkit.to_mesh(parts)

	import bone_sword_round11 as sw
	_, atlas = sw.build("right", "shaft", False)
	strip = np.asarray(atlas, float)[200:248]                # the sword's bone painting, 48 rows round
	tex = np.zeros((256, 256, 3)) + base
	edge_u = int(ux[[p for p, (_, _, _, part) in enumerate(PROFILE) if part == "edge"][0]])
	bone = np.concatenate([strip[:, 10:10 + min(edge_u, 40)], strip[:, 120:120 + max(0, edge_u - 40)]], 1)[:, :edge_u]
	tex[:H, :edge_u] = bone
	mw = W - edge_u
	fib = stretched_noise(rng, H, mw, 6, 6)                  # muscle fibre, along the joint
	blot = gr.noise(rng, H, mw, 3)
	fib2 = stretched_noise(rng, H, mw, 24, 8)
	mix = np.clip(fib[..., None] * 0.45 + fib2[..., None] * 0.30 + blot[..., None] * 0.25, 0, 1)
	meat = deep * (1 - mix) + base * mix
	fat = stretched_noise(rng, H, mw, 16, 14)                # thin streaks of fat running with the grain, soft-edged
	f = np.clip((fat - 0.74) / 0.16, 0, 1)[..., None] * 0.45
	meat = meat * (1 - f) + np.array([236, 214, 200.0]) * f
	u = np.arange(mw)[None, :, None]
	membrane = np.clip(1 - u / 5.0, 0, 1) * 0.85              # pale membrane where the meat meets the bone
	meat = meat * (1 - membrane) + np.array([226, 196, 182.0]) * membrane
	tex[:H, edge_u:W] = meat
	tex[0:40, W + 6:W + 46] = strip[4:44, 14:54]             # the bone's knuckle end
	tex[40:80, W + 6:W + 46] = deep * 0.92                    # the meat's rounded end
	before, after, sharp = quadkit.settle_peaks(m, 35.0)
	return m, b1.img(tex), (before, after, sharp)


# ---------------------------------------------------------------- jay feather
F_STATIONS = [0.0, 0.03, 0.08, 0.14, 0.22, 0.32, 0.43, 0.55, 0.67, 0.78, 0.87, 0.94, 0.985, 1.0]


def feather(L=0.34):
	rng = np.random.default_rng(23)
	tq, q = 0.0032, 0.0026                                   # half thickness at the quill, half width of the quill
	g = []
	for a in F_STATIONS:
		vane = math.sin(math.pi * min(1.0, max(0.0, (a - 0.06) / 0.94)) ** 0.8) if a > 0.06 else 0.0
		vane *= 1.0 if a < 0.80 else 0.6 + 0.4 * math.cos(math.pi * (a - 0.80) / 0.40)
		wl, wr = q + 0.003 + 0.028 * vane, q + 0.003 + 0.044 * vane   # the vane is wider on one side
		t = tq * (1 - 0.55 * a) + 0.0008
		bend = 0.034 * (a ** 2)                                 # a gentle curve toward the narrow side
		ml, mr = q + (wl - q) * 0.5, q + (wr - q) * 0.5
		ring = [(-wl, 0.0), (-ml, t * 0.45), (-q, t), (q, t), (mr, t * 0.45), (wr, 0.0), (mr, -t * 0.45), (q, -t), (-q, -t), (-ml, -t * 0.45)]
		g.append([(a * L, y - bend, z) for y, z in ring + [ring[0]]])
	g = np.array(g)
	ux = r1.steps(g[:, 2])
	vy = [0, 12, 24, 27, 39, 51, 63, 75, 78, 90, 102]          # round the section: vane, vane, QUILL, vane, vane | the same underneath
	W, H = int(ux[-1]), vy[-1]
	caps = [(W + 20.0, 16.0), (W + 20.0, 40.0)]
	parts = [quadkit.skin(g, list(ux), vy), quadkit.cap(g[0, :10], (-1, 0, 0), caps[0], PPM, (0, 1, 0), (0, 0, 1)), quadkit.cap(g[-1, :10], (1, 0, 0), caps[1], PPM, (0, 1, 0), (0, 0, 1))]
	m = quadkit.to_mesh(parts)
	blue, dark, white, down, quill = np.array([56, 104, 196.0]), np.array([26, 30, 40.0]), np.array([232, 234, 238.0]), np.array([150, 156, 168.0]), np.array([214, 208, 192.0])
	tex = np.zeros((256, 256, 3)) + blue
	uu, vv = np.meshgrid(np.arange(W), np.arange(H))
	along = uu / max(W - 1, 1)
	centre = np.where(vv < 51, 25.5, 76.5)
	across = np.abs(vv - centre) / 25.5                        # 0 on the quill .. 1 at the vane's edge, both faces
	slant = along * W - across * 14                            # barbs run out from the quill toward the tip, so the bars slant
	col = blue * (0.9 + 0.12 * stretched_noise(rng, H, W, 4, 3)[..., None])
	bars = (np.sin(slant / 6.5) > 0.55) & (along > 0.20) & (along < 0.86)
	col[bars] = dark
	col = np.where((along < 0.16)[..., None], down * (0.92 + 0.1 * gr.noise(rng, H, W, 5)[..., None]), col)
	col = np.where((along > 0.88)[..., None], white * (0.96 + 0.04 * gr.noise(rng, H, W, 5)[..., None]), col)
	col *= (1 + 0.05 * np.sin(slant * 1.6))[..., None]        # the fine lines of the barbs
	col[24:27] = quill; col[75:78] = quill                      # the quill, down the middle of both faces
	tex[:H, :W] = col
	tex[4:28, W + 8:W + 32] = quill; tex[28:52, W + 8:W + 32] = white
	before, after, sharp = quadkit.settle_peaks(m, 35.0)
	return m, b1.img(tex), (before, after, sharp)


def main():
	fx, ft, fs = joint(0.30, 0.055, np.array([214, 102, 70.0]), np.array([150, 46, 36.0]), 5)
	wt, wtt, ws = joint(0.41, 0.072, np.array([216, 120, 124.0]), np.array([130, 36, 46.0]), 9)
	jf, jft, js = feather()
	for nm, m, st in (("fox meat", fx, fs), ("whitetail meat", wt, ws), ("jay feather", jf, js)):
		_, _, bad, _, _ = quadkit.peaks(m, 40.0)
		quadkit.panelize(m, name=nm); lo, hi = m.bounds()
		print(f"   size {np.round(hi - lo, 3)}; corners sticking out before {st[0]}, after {len(bad)}")
	old = [v1.obj_item("fox_meat", "fox_meat", "Fox meat, in game now"), v1.obj_item("whitetail_meat", "whitetail_meat", "Whitetail meat, in game now"),
		   v1.obj_item("jay_feather", "jay_feather", "Jay feather, in game now")]
	write_viewer(os.path.join(HERE, "preview", "variants", "resource_items3_viewer.html"), "Fox meat, whitetail meat, jay feather viewer",
				 [("Fox meat", fx, ft, 1.0, 0.15), ("Whitetail meat", wt, wtt, 1.0, 0.15), ("Jay feather", jf, jft)] + old)
	print("wrote viewer")


if __name__ == "__main__":
	main()
