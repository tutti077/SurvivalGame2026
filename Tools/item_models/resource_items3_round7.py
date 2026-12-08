"""Round 7: the whitetail loses its one muscle seam, the pale diagonal line across the top ("get rid of the lighter diagonal
line that runs through the middle top of the whitetail meat"). The fox meat loses its matching seam line too. The jay feather gets its bare stem (the calamus): a short round quill
below the vanes, where the feather sat in the skin. Everything else is round 6 (the feather is round 1's otherwise).

Fox and whitetail meat, round 6 (Mark 2026-12-06: "fox looks terrible, the white seems randomly placed and there's no
other texture at all. whitetail meat has the exact same issue. Both of them have nothing on the underside. i can see
seams in the mesh too, and not a big fan of the overall shape of the fox meat"). Jay feather is round 1's.
Painting: the texture is no longer painted as flat strips and patches that have to be lined up at the joins (that is
where the seams and the empty underside came from). Every pixel of every face is coloured from where it lands on the
meat in 3D (quadkit.paint_by_position), so sides, top and underside are one continuous piece with no seams. What is
painted there, the way meat is built:
  - muscle grain: fine striations running along the meat, clearly visible, with slow darker and lighter blotching;
  - muscle seams: thin pale lines of connective tissue where one muscle lies against the next;
  - fat in a reason-shaped place: a layer along one side of the cut (the side the animal's back fat was), its edge
    wandering a little, wrapping just over the top edge - plus small flecks of marbling through the lean;
  - the underside is the same meat, a shade darker where it lay.
Shapes: fox is now a small, thick steak (15 x 11 x 6 cm) - a rounded, lopsided slab with its fat along one long edge;
whitetail stays a long lean loin (26 x 11 x 7 cm), with a thin fat seam along one side and patches of silverskin on top.
Run: python Tools/item_models/resource_items3_round6.py   Nothing is written to Assets."""
import math, os, sys
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import quadkit  # noqa: E402
import resource_items_round1 as r1  # noqa: E402
import resource_items2_round1 as b1  # noqa: E402
import resource_items3_round1 as m1  # noqa: E402
import resource_items3_round4 as m4  # noqa: E402
import resource_items3_round5 as m5  # noqa: E402
from make_viewer import write_viewer  # noqa: E402

PPM, CELL = 256.0, 9
FAT, SEAM, SILVER = np.array([246, 232, 214.0]), np.array([228, 186, 176.0]), np.array([214, 210, 220.0])
vn = quadkit.vnoise


def shape(outline, height, lift, seed, amp):
	n = len(outline)
	lumps = m4.lumpy(n, m5.LEVELS, seed, amp); lumps[0] = 1.0
	g = np.array([[(h * height + lift(k * lumps[i, j % n] * outline[j % n][0], k * lumps[i, j % n] * outline[j % n][1], h),
					k * lumps[i, j % n] * outline[j % n][0], k * lumps[i, j % n] * outline[j % n][1]) for j in range(n + 1)] for i, (h, k) in enumerate(m5.LEVELS)])
	ux = r1.steps(np.array([[h * height * 1.4, 0, 0] for h, _ in m5.LEVELS])); vy = r1.steps(np.array(outline + [outline[0]]))
	W, H = int(ux[-1]), int(vy[-1]); k = n // 4
	m = quadkit.to_mesh([quadkit.skin(g, list(ux), list(vy)), quadkit.grid_cap(g[-1, :n], (1, 0, 0), (W + 4, 4), CELL, dome=m5.DOME * height),
						 quadkit.grid_cap(g[0, :n], (-1, 0, 0), (W + 4, 10 + k * CELL), CELL)])
	quadkit.settle_peaks(m, 35.0)
	lo = m.tris.reshape(-1, 3)[:, 0].min(); m.tris = m.tris - np.array([lo, 0, 0])
	return m


def meat_field(base, deep, along_deg, fat_side, fat_depth, seams, seed, height, silver=0.0, marbling=0.78):
	a = math.radians(along_deg)
	d = np.array([0.0, math.cos(a), math.sin(a)]); e2 = np.array([0.0, -math.sin(a), math.cos(a)]); up = np.array([1.0, 0, 0])
	fs = np.array([0.0, math.cos(math.radians(fat_side)), math.sin(math.radians(fat_side))])   # which way the fat side faces
	def field(P):
		al, ac, au = P @ d, P @ e2, P @ up
		fib = vn(al * 28, ac * 190, au * 190, seed)                 # striations along the grain
		fib2 = vn(al * 70, ac * 420, au * 420, seed + 1)
		blot = vn(P[:, 0] * 30, P[:, 1] * 30, P[:, 2] * 30, seed + 2)
		mix = np.clip(0.50 * fib + 0.22 * fib2 + 0.40 * blot - 0.06, 0, 1)[:, None]
		col = deep * (1 - mix) + base * mix
		col *= (0.94 + 0.10 * (fib > 0.64))[:, None]                # the lighter fibres catch the eye, so the grain reads
		for n_, c_ in seams:                                         # pale seams between muscles
			n_ = np.asarray(n_, float); n_ /= np.linalg.norm(n_)
			s = P @ n_ - c_ + 0.006 * (vn(P[:, 0] * 45, P[:, 1] * 45, P[:, 2] * 45, seed + 3) - 0.5)
			w = np.clip(1 - np.abs(s) / 0.0016, 0, 1)[:, None] * 0.75
			col = col * (1 - w) + SEAM * w
		mk = vn(al * 45, ac * 110, au * 110, seed + 4)               # marbling flecks
		w = np.clip((mk - marbling) / 0.06, 0, 1)[:, None] * 0.7
		col = col * (1 - w) + FAT * w
		reach = (P @ fs) - fat_depth + 0.005 * (vn(P[:, 0] * 38, P[:, 1] * 38, P[:, 2] * 38, seed + 5) - 0.5) + 0.004 * (au / height)   # the fat layer, a little deeper toward the top
		w = np.clip(reach / 0.0018 + 0.5, 0, 1)[:, None]
		fatc = FAT * (0.93 + 0.08 * vn(P[:, 0] * 80, P[:, 1] * 80, P[:, 2] * 80, seed + 6))[:, None]
		col = col * (1 - w) + fatc * w
		if silver:
			sv = vn(al * 20, ac * 55, au * 55, seed + 7)
			w = (np.clip((sv - 0.58) / 0.08, 0, 1) * np.clip((au / height - 0.55) / 0.2, 0, 1) * silver)[:, None]
			col = col * (1 - w) + SILVER * w
		under = np.clip(1 - au / 0.006, 0, 1)[:, None] * 0.14         # a shade darker underneath, where it lay
		return col * (1 - under)
	return field


def fox():
	# a small thick steak: a rounded, lopsided slab, fat along one long edge
	out = m4.outline_from([(-0.074, -0.034), (-0.020, -0.054), (0.050, -0.050), (0.078, -0.012), (0.060, 0.040), (0.004, 0.052), (-0.060, 0.040)])
	lift = lambda y, z, h: h * h * (0.004 * math.sin(y / 0.03 + 1.0) - 0.006 * (y + 0.075) / 0.15)
	m = shape(out, 0.058, lift, 5, 0.06)
	field = meat_field(np.array([222, 108, 76.0]), np.array([150, 44, 34.0]), 8, -90, 0.040, [], 5, 0.058, marbling=0.85)
	return m, b1.img(quadkit.paint_by_position(m, field, fill=(150, 44, 34)))


def whitetail():
	out = m4.outline_from([(-0.132, -0.010), (-0.090, -0.046), (0.000, -0.052), (0.100, -0.040), (0.138, 0.006), (0.090, 0.046), (-0.010, 0.050), (-0.100, 0.036)])
	lift = lambda y, z, h: h * h * (-0.006 * math.exp(-((z - 0.006) / 0.012) ** 2) - 0.010 * (y + 0.135) / 0.27)
	m = shape(out, 0.072, lift, 9, 0.06)
	field = meat_field(np.array([176, 54, 58.0]), np.array([100, 20, 28.0]), 0, 90, 0.042, [], 9, 0.072, silver=0.55, marbling=0.86)
	return m, b1.img(quadkit.paint_by_position(m, field, fill=(100, 20, 28)))

STEM = [(-0.10, 0.0021), (-0.065, 0.0025), (-0.03, 0.0028)]      # (station, radius) of the bare stem below the vanes


def feather(L=0.34):
	"""Round 1's jay feather with a short bare stem added below the vanes."""
	rng = np.random.default_rng(23)
	tq, q = 0.0032, 0.0026
	g = []
	for a, r in STEM:                                          # round tube: the same 10 corners as the vane rings
		ring = [(-r, 0.0), (-0.78 * r, 0.62 * r), (-0.3 * r, 0.95 * r), (0.3 * r, 0.95 * r), (0.78 * r, 0.62 * r), (r, 0.0),
				(0.78 * r, -0.62 * r), (0.3 * r, -0.95 * r), (-0.3 * r, -0.95 * r), (-0.78 * r, -0.62 * r)]
		g.append([(a * L, y, z) for y, z in ring + [ring[0]]])
	for a in m1.F_STATIONS:
		vane = math.sin(math.pi * min(1.0, max(0.0, (a - 0.06) / 0.94)) ** 0.8) if a > 0.06 else 0.0
		vane *= 1.0 if a < 0.80 else 0.6 + 0.4 * math.cos(math.pi * (a - 0.80) / 0.40)
		wl, wr = q + 0.003 + 0.028 * vane, q + 0.003 + 0.044 * vane
		t = tq * (1 - 0.55 * a) + 0.0008
		bend = 0.034 * (a ** 2)
		ml, mr = q + (wl - q) * 0.5, q + (wr - q) * 0.5
		ring = [(-wl, 0.0), (-ml, t * 0.45), (-q, t), (q, t), (mr, t * 0.45), (wr, 0.0), (mr, -t * 0.45), (q, -t), (-q, -t), (-ml, -t * 0.45)]
		g.append([(a * L, y - bend, z) for y, z in ring + [ring[0]]])
	g = np.array(g)
	ux = r1.steps(g[:, 2])
	u0 = int(ux[len(STEM)])                                     # first texture column of the vane part
	vy = [0, 12, 24, 27, 39, 51, 63, 75, 78, 90, 102]
	W, H = int(ux[-1]), vy[-1]
	caps = [(W + 20.0, 16.0), (W + 20.0, 40.0)]
	parts = [quadkit.skin(g, list(ux), vy), quadkit.cap(g[0, :10], (-1, 0, 0), caps[0], m1.PPM, (0, 1, 0), (0, 0, 1)), quadkit.cap(g[-1, :10], (1, 0, 0), caps[1], m1.PPM, (0, 1, 0), (0, 0, 1))]
	m = quadkit.to_mesh(parts)
	blue, dark, white, down, quill = np.array([56, 104, 196.0]), np.array([26, 30, 40.0]), np.array([232, 234, 238.0]), np.array([150, 156, 168.0]), np.array([214, 208, 192.0])
	tex = np.zeros((256, 256, 3)) + blue
	Wv = W - u0
	uu, vv = np.meshgrid(np.arange(Wv), np.arange(H))
	along = uu / max(Wv - 1, 1)
	centre = np.where(vv < 51, 25.5, 76.5)
	across = np.abs(vv - centre) / 25.5
	slant = along * Wv - across * 14
	col = blue * (0.9 + 0.12 * m1.stretched_noise(rng, H, Wv, 4, 3)[..., None])
	bars = (np.sin(slant / 6.5) > 0.55) & (along > 0.20) & (along < 0.86)
	col[bars] = dark
	col = np.where((along < 0.16)[..., None], down * (0.92 + 0.1 * m1.gr.noise(rng, H, Wv, 5)[..., None]), col)
	col = np.where((along > 0.88)[..., None], white * (0.96 + 0.04 * m1.gr.noise(rng, H, Wv, 5)[..., None]), col)
	col *= (1 + 0.05 * np.sin(slant * 1.6))[..., None]
	col[24:27] = quill; col[75:78] = quill
	tex[:H, u0:W] = col
	su = np.arange(u0)[None, :] / max(u0 - 1, 1)                # the stem: pale horn, a touch darker and greyer at its open end
	stem = quill * (0.90 + 0.08 * su)[..., None] * (0.97 + 0.05 * m1.gr.noise(rng, H, max(u0, 1), 3)[:, :u0, None])
	tex[:H, :u0] = stem
	tex[4:28, W + 8:W + 32] = quill * 0.88; tex[28:52, W + 8:W + 32] = white
	quadkit.settle_peaks(m, 35.0)
	return m, b1.img(tex)


def main():
	fx, ft = fox(); wt, wtt = whitetail(); jf, jft = feather()
	for nm, m in (("fox meat", fx), ("whitetail meat", wt)):
		_, _, bad, _, _ = quadkit.peaks(m, 40.0)
		quadkit.panelize(m, name=nm); lo, hi = m.bounds()
		print(f"   size {np.round(hi - lo, 3)}, corners sticking out {len(bad)}, biggest face {m5.face_sizes(m):.1f}x typical")
		quadkit.smooth(m, crease_deg=75)
	quadkit.panelize(jf, name='jay feather'); _, _, bad, _, _ = quadkit.peaks(jf, 40.0); print('   feather size', np.round(jf.bounds()[1] - jf.bounds()[0], 3), 'corners sticking out', len(bad))
	ft.save(os.path.join(HERE, "preview", "variants", "fox_meat_round6.png"))
	write_viewer(os.path.join(HERE, "preview", "variants", "resource_items3_viewer.html"), "Fox meat, whitetail meat, jay feather viewer",
				 [("Fox meat: small thick steak", fx, ft, 1.0, 0.03), ("Whitetail meat: loin", wt, wtt, 1.0, 0.03), ("Jay feather", jf, jft)])
	print("wrote viewer")


if __name__ == "__main__":
	main()
