"""Wooden club round 1: the first-tier club rebuilt with what the bone sword study settled.
A cut tree limb: one continuous skin from butt to head (12 sides, no dropped-on parts), a slight natural bend, two
branch stubs raised out of the same surface, a blunt rounded head (house rule: nothing pointed but spears and
daggers). The texture is one painting along the whole club: hand-polished pale grip, bark left on the head with a
ragged peeled edge, knots on the stubs, a few gouges. No vines, no flint chips.
Run: python Tools/item_models/wooden_club_round1.py [--viewer]   Nothing is written to Assets."""
import math, os, sys
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from itemgen import preview, texture, palette as P, items_held  # noqa: E402
from itemgen.mesh import Mesh  # noqa: E402
import bone_sword_round10 as r10  # noqa: E402

L, PPM, STRIP, SEGS = 0.68, 256.0, 12, 12
ip = lambda pts: (lambda x: float(np.interp(x, [p[0] for p in pts], [p[1] for p in pts])))
R = ip([(0, .0150), (.006, .0205), (.02, .0225), (.10, .0205), (.20, .0215), (.32, .0295), (.45, .0430), (.56, .0520), (.62, .0510),
		(.655, .0440), (.672, .0320), (L, .0170)])
# A found limb, not a turned bat (Mark 2026-12-05: "less perfect"): it bends two ways, kinks below the head, is never
# quite round, the head is lopsided with a burl on one side and a dent on the other, and both ends are cut crooked.
CZ = lambda x: 0.011 * math.sin(x * 7.0) - 0.010 * (x / L) ** 2 + 0.009 * max(0.0, x - 0.40)
CY = lambda x: 0.007 * math.sin(x * 5.0 + 1.0) - 0.006 * max(0.0, x - 0.33)
KNOTS = [(0.47, 0.6, 0.30, 0.030), (0.585, 3.6, 0.36, 0.034), (0.30, 4.6, 0.22, 0.022)]   # branch stubs: (x, angle, how far it stands out, size along the club)
LUMPS = [(0.54, 2.0, 0.24, 0.075, 0.9), (0.615, 5.0, -0.17, 0.045, 0.7), (0.15, 1.2, -0.10, 0.05, 0.9)]   # burl, dent, a worn hollow in the grip: (x, angle, amount, length, width)
BARK_FROM = 0.37                                                         # bark is left on from about here to the head


def bump(x, a):
	k = 1.0
	for kx, ka, amp, sz in KNOTS:
		d = ((x - kx) / sz) ** 2 + (((a - ka + math.pi) % (2 * math.pi) - math.pi) / 0.55) ** 2
		k += amp * math.exp(-d * 1.6)
	for kx, ka, amp, sz, wd in LUMPS:
		d = ((x - kx) / sz) ** 2 + (((a - ka + math.pi) % (2 * math.pi) - math.pi) / wd) ** 2
		k += amp * math.exp(-d)
	k *= 1 + 0.07 * math.sin(2 * a + x * 6.0) + 0.045 * math.sin(3 * a + 1.7 + x * 11.0)   # out of round, and differently along its length
	return k


def club():
	th = [math.pi / 2 + 2 * math.pi * j / SEGS for j in range(SEGS + 1)]
	xs = np.unique(np.concatenate([[0, .006, .02, .06, .10, .15, .20, .26, .32], np.linspace(.36, .64, 15), [.655, .672, L],
								   [kx + d for kx, _, _, _ in KNOTS for d in (-.02, 0, .02)]]))
	skew = lambda x, t: (0.007 * math.cos(t + 0.4) if x < 0.03 else 0.0) + (0.012 * math.sin(t + 1.0) * (x - 0.64) / 0.04 if x > 0.64 else 0.0)   # both ends cut on a slant
	g = np.array([[(x + skew(x, t), CY(x) + R(x) * 0.93 * math.cos(t) * bump(x, t), CZ(x) + R(x) * math.sin(t) * bump(x, t)) for t in th] for x in xs], float)
	centres = np.array([(x, CY(x), CZ(x)) for x in xs])
	U = lambda i: 2 + xs[i] * PPM
	V = lambda j: 2 + j / SEGS * 51
	return r10.skin_g(g, centres, STRIP, lambda i, j: [(U(i), V(j)), (U(i), V(j + 1)), (U(i + 1), V(j + 1)), (U(i + 1), V(j))])


def paint(img, rng):
	a = np.asarray(img).copy()
	u, v = np.meshgrid(np.arange(256.0), np.arange(64.0))
	sap, heart = np.array([186, 142, 92.0]), np.array([150, 106, 66.0])
	# wood: grain lines run the length and wander a little; each line its own tone
	line = np.cumsum(rng.choice([-1, 0, 0, 1], 80))
	line = np.clip(line - line.mean(), -3, 3) / 3
	wav = (v + 2.2 * np.sin(u / 19.0) + 1.3 * np.sin(u / 7.0 + 1.0)).astype(int) % 80
	col = sap + (heart - sap) * (0.35 + 0.30 * line[wav])[..., None]
	grip = np.clip((70 - u) / 50, 0, 1)                                    # hands have polished the grip paler...
	col += (16 * grip)[..., None]
	col -= (30 * np.exp(-(u / 6.0) ** 2))[..., None]                       # ...and left grime at the very butt
	col -= (16 * np.exp(-((u - 30) / 14) ** 2) * (0.5 + 0.5 * np.sin(v / 3.1)) ** 2)[..., None] * 0.6
	for _ in range(260):                                                   # short fibres
		x0, y, ln = int(rng.integers(0, 250)), int(rng.integers(0, 64)), int(rng.integers(4, 18))
		col[y, x0:x0 + ln] += rng.choice([-7, -5, 5, 7])
	# bark on the head: long plates with dark furrows between, broken by cross cracks; its near edge is ragged
	edge = BARK_FROM * PPM + 2 + np.cumsum(rng.choice([-4, -2, -1, 0, 1, 2, 4], 64))
	edge = edge - edge.mean() + BARK_FROM * PPM + 2
	edge = (edge + np.roll(edge, 1) + np.roll(edge, -1)) / 3
	plate, y = np.zeros(64, int), 0
	while y < 64:
		w = int(rng.integers(3, 7)); plate[y:y + w] = y; y += w
	bark = np.zeros((64, 256, 3))
	for y in range(64):
		base = np.array([98, 72, 48.0]) + (hash((int(plate[y]), 3)) % 17 - 8)
		bark[y] = base
		if y == plate[y]:
			# the furrow between two plates: broken into runs of different lengths, so it never reads as a ruled stripe
			x = 0
			while x < 256:
				run, gap = int(rng.integers(8, 34)), int(rng.integers(3, 14))
				bark[y, x:x + run] = (72, 53, 37)
				x += run + gap
		elif y == plate[y] + 1:
			bark[y] = base + 16                                            # the lit shoulder of the plate
	for _ in range(46):                                                    # cross cracks: a plate broken across
		x0, y0 = int(rng.integers(90, 250)), int(rng.integers(0, 64))
		p0 = plate[y0]
		rows = np.where(plate == p0)[0]
		bark[rows, x0] = (62, 45, 32); bark[rows, min(x0 + 1, 255)] += 10
	for _ in range(180):
		x0, y, ln = int(rng.integers(88, 250)), int(rng.integers(0, 64)), int(rng.integers(3, 10))
		bark[y, x0:x0 + ln] += rng.choice([-8, 8])
	on = u >= edge[:, None]
	col[on] = bark[on]
	for y in range(64):                                                    # the peeled edge: a shadow under the bark, pale fresh wood beside it
		e = int(edge[y])
		col[y, max(e - 1, 0)] -= 34
		col[y, max(e - 4, 0):max(e - 1, 0)] += 12
	# knots where the branch stubs are: dark rings round a darker eye
	for kx, ka, _, _ in KNOTS:
		cu, cv = 2 + kx * PPM, 2 + (((ka - math.pi / 2) % (2 * math.pi)) / (2 * math.pi)) * 51
		for dv in range(-6, 7):
			for du in range(-7, 8):
				d = math.hypot(du / 1.25, dv)
				yy, xx = int(cv + dv) % 64, int(cu + du)
				if d < 5.6 and 0 <= xx < 256:
					col[yy, xx] = (70, 48, 32) if d < 1.6 else ((150, 108, 68) if int(d) % 2 else (104, 72, 46))
	# a split running down from the top of the head, and a patch where the bark has come away
	cy = 20.0
	for k in range(46):
		cy += (rng.random() - 0.5) * 1.4
		xx = 174 - k
		col[int(cy) % 64, xx] = (40, 28, 20); col[(int(cy) + 1) % 64, xx] += 18
		if k < 14:
			col[(int(cy) - 1) % 64, xx] = (52, 36, 26)
	for dv in range(-5, 6):
		for du in range(-11, 12):
			if (du / 11.0) ** 2 + (dv / 5.0) ** 2 < 1 + 0.25 * math.sin(du * 1.7 + dv):
				col[(44 + dv) % 64, 140 + du] = sap - 14 + 6 * math.sin(dv * 2.0)
	# gouges on the head: bark knocked off, pale wood showing, a dark lip on one side
	for _ in range(9):
		x0, y0, ln = int(rng.integers(120, 235)), int(rng.integers(4, 60)), int(rng.integers(5, 12))
		for k in range(ln):
			for w in range(2):
				col[(y0 + w) % 64, min(x0 + k, 255)] = sap - 6 + 10 * w
			col[(y0 + 2) % 64, min(x0 + k, 255)] -= 26
	a[192:256, 0:256] = np.clip(np.round(col / 3) * 3, 0, 255).astype(np.uint8)
	return Image.fromarray(a, "RGB")


def build():
	r = np.random.default_rng(2026 + sum(map(ord, "wooden_club")))
	m, uv = club()
	lo, hi = m.bounds()
	m.translate(-lo[0], 0, 0).scale(L / (hi[0] - lo[0]), 1, 1)
	cells = [P.wood_handle(), P.wood_end()]
	texture.assign_uvs(m, cells, r)
	m.uv[:, :, 0] = uv[..., 0] / texture.TEX
	m.uv[:, :, 1] = 1 - (3 * 64 + uv[..., 1]) / texture.TEX
	return m, paint(texture.render_texture(r, cells), r)


def main():
	out = os.path.join(HERE, "preview", "variants")
	os.makedirs(out, exist_ok=True)
	mesh, tex = build()
	print(len(mesh.tris), "tris", np.round(mesh.bounds()[1] - mesh.bounds()[0], 3))
	if "--viewer" in sys.argv:
		from make_viewer import write_viewer
		q = np.random.default_rng(2026 + sum(map(ord, "wooden_club")))
		m0, c0 = items_held.wooden_club(q)
		m0.drop_degenerate()
		texture.assign_uvs(m0, c0, q)
		write_viewer(os.path.join(out, "wooden_club_viewer.html"), "Wooden club viewer",
					 [("New: first pass", mesh, tex), ("In game now", m0, texture.render_texture(q, c0))])


if __name__ == "__main__":
	main()
