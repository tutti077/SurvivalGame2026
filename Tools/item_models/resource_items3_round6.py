"""Fox and whitetail meat, round 6 (Mark 2026-12-06: "fox looks terrible, the white seems randomly placed and there's no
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
	field = meat_field(np.array([222, 108, 76.0]), np.array([150, 44, 34.0]), 8, -90, 0.040, [((0.15, 0.25, 1.0), 0.004)], 5, 0.058, marbling=0.85)
	return m, b1.img(quadkit.paint_by_position(m, field, fill=(150, 44, 34)))


def whitetail():
	out = m4.outline_from([(-0.132, -0.010), (-0.090, -0.046), (0.000, -0.052), (0.100, -0.040), (0.138, 0.006), (0.090, 0.046), (-0.010, 0.050), (-0.100, 0.036)])
	lift = lambda y, z, h: h * h * (-0.006 * math.exp(-((z - 0.006) / 0.012) ** 2) - 0.010 * (y + 0.135) / 0.27)
	m = shape(out, 0.072, lift, 9, 0.06)
	field = meat_field(np.array([176, 54, 58.0]), np.array([100, 20, 28.0]), 0, 90, 0.042, [((0.15, 0.0, 1.0), 0.006)], 9, 0.072, silver=0.55, marbling=0.86)
	return m, b1.img(quadkit.paint_by_position(m, field, fill=(100, 20, 28)))


def main():
	fx, ft = fox(); wt, wtt = whitetail(); jf, jft, _ = m1.feather()
	for nm, m in (("fox meat", fx), ("whitetail meat", wt)):
		_, _, bad, _, _ = quadkit.peaks(m, 40.0)
		quadkit.panelize(m, name=nm); lo, hi = m.bounds()
		print(f"   size {np.round(hi - lo, 3)}, corners sticking out {len(bad)}, biggest face {m5.face_sizes(m):.1f}x typical")
		quadkit.smooth(m, crease_deg=75)
	quadkit.panelize(jf, quiet=True)
	ft.save(os.path.join(HERE, "preview", "variants", "fox_meat_round6.png"))
	write_viewer(os.path.join(HERE, "preview", "variants", "resource_items3_viewer.html"), "Fox meat, whitetail meat, jay feather viewer",
				 [("Fox meat: small thick steak", fx, ft, 1.0, 0.03), ("Whitetail meat: loin", wt, wtt, 1.0, 0.03), ("Jay feather", jf, jft)])
	print("wrote viewer")


if __name__ == "__main__":
	main()
