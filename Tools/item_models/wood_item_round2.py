"""Wood item round 2 (Mark 2026-12-06 on round 1's swelling log: "I don't like how the wood looks can you try a few
different variations of the shaping"). Five shapes side by side in the viewer, all obeying MODEL_RULES.md (flat
four-sided panels, whole-pixel rectangles of the Clover Hills log's bark at 256 px/m, flat end cuts in the log's end grain):
  A  straight cut log        - the plain one: barely thinner at one end, a slight bow
  B  tapered limb            - thick at the butt, steadily thinner to the top, one gentle curve
  C  split log               - a log split down the middle: bark round the back, a flat split face of pale wood
  D  bundle of three         - three thinner lengths stacked, each a little different in length
  E  swelling log            - round 1's (swells at the butt and a branch collar, pinches between)
Run: python Tools/item_models/wood_item_round2.py   ->  preview/variants/wood_item_viewer.html   Nothing is written to Assets."""
import math, os, sys
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, HERE)
import quadkit  # noqa: E402
import wood_item_round1 as r1  # noqa: E402
import wood_item_view as old  # noqa: E402
from make_viewer import write_viewer  # noqa: E402

PPM = 256.0
BARK = np.rot90(np.asarray(Image.open(os.path.join(r1.ELM, "elm_bark_v76.png")).convert("RGB"), float))   # grain along the log
END = np.asarray(Image.open(os.path.join(r1.ELM, "elm_endgrain_v76.png")).convert("RGB"), float)
radius = lambda sides, side_px: side_px / PPM / (2 * math.sin(math.pi / sides))   # the radius at which a side is exactly side_px wide


def band(row0, rows, fade=8):
	"""rows of bark starting at row0, its last rows faded into what comes before the first so it wraps round a log."""
	b = BARK[row0:row0 + rows].copy()
	for i in range(fade):
		w = (i + 1) / (fade + 1)
		b[rows - fade + i] = b[rows - fade + i] * (1 - w) + BARK[row0 - fade + i] * w
	return b


def log(ring_px, rad, off, sides, side_px, v0, caps, x0=0.0, at=(0.0, 0.0), turn=0.0, arc=None, flip=False):
	"""A length of log as flat panels. ring_px: where the rings sit along it, in pixels; rad/off: each ring's scale and
	sideways shift (the ring shape itself never changes, so the panels stay flat); arc: (first, last) corner index for a
	part-round log; flip: read the bark the other way along."""
	r0 = radius(sides, side_px)
	js = range(sides + 1) if arc is None else range(arc[0], arc[1] + 1)
	th = [turn + 2 * math.pi * (j + 0.5) / sides for j in js]
	g = np.array([[(x0 + p / PPM, at[0] + oy + r0 * k * math.cos(t), at[1] + oz + r0 * k * math.sin(t)) for t in th] for p, k, (oy, oz) in zip(ring_px, rad, off)])
	ux = [ring_px[-1] - p + ring_px[0] for p in ring_px] if flip else list(ring_px)
	parts = [quadkit.skin(g, ux, [v0 + i * side_px for i in range(len(th))])]
	return g, parts


def end_cuts(g, caps, closed=True):
	n = g.shape[1] - 1 if closed else g.shape[1]
	return [quadkit.cap(g[0, :n], (-1, 0, 0), caps[0], PPM, (0, 1, 0), (0, 0, 1)), quadkit.cap(g[-1, :n], (1, 0, 0), caps[1], PPM, (0, 1, 0), (0, 0, 1))]


def paste_cap(tex, centre, half, k=0):
	c = END[64 - half:64 + half, 64 - half:64 + half]
	if k % 2: c = c[::-1, ::-1]
	if k // 2 % 2: c = c.transpose(1, 0, 2)
	tex[int(centre[1]) - half:int(centre[1]) + half, int(centre[0]) - half:int(centre[0]) + half] = c


def blank():
	return np.zeros((256, 256, 3)) + END.reshape(-1, 3).mean(0)


def finish(parts, tex):
	return quadkit.to_mesh(parts), Image.fromarray(np.round(np.clip(tex, 0, 255)).astype(np.uint8), "RGB")


def round_log(ring_px, rad, off):
	caps = [(30.0, 192.0), (90.0, 192.0)]
	g, parts = log(ring_px, rad, off, 10, 16, 0, caps)
	parts += end_cuts(g, caps)
	tex = blank(); tex[:160] = band(40, 160); tex[160:162] = tex[:2]
	for k, c in enumerate(caps): paste_cap(tex, c, 29, k)
	return finish(parts, tex)


def straight():
	return round_log([0, 64, 128, 192, 256], [1.03, 1.015, 1.0, 0.99, 0.975], [(0, 0), (0.003, 0.002), (0.004, 0.003), (0.002, 0.002), (0, 0)])


def tapered():
	px = [0, 32, 64, 96, 128, 160, 192, 224, 256]
	return round_log(px, [1.16, 1.10, 1.05, 1.01, 0.97, 0.935, 0.90, 0.87, 0.845], [(0.022 * math.sin(math.pi * p / 256), 0.006 * math.sin(math.pi * p / 256)) for p in px])


def split():
	"""Half a log. Five bark panels round the back (corners 0..5 of the ten), then the split face across the flat."""
	px = [0, 64, 128, 192, 256]
	rad, off = [1.04, 1.02, 1.0, 0.985, 0.97], [(0, 0), (0.002, 0), (0.003, 0), (0.001, 0), (0, 0)]
	caps = [(30.0, 236.0), (90.0, 236.0)]
	turn = -math.pi / 10                                    # corners 0 and 5 land level with each other: the split face is flat
	g, parts = log(px, rad, off, 10, 16, 0, caps, turn=turn, arc=(0, 5))
	face = np.stack([g[:, -1], g[:, 0]], 1)                  # the flat face, from the last bark corner back to the first
	parts.append(quadkit.skin(face, px, [84, 136]))          # 52 px = the log's width
	parts += end_cuts(g, caps, closed=False)
	tex = blank(); tex[:80] = band(40, 80, fade=0)
	rng = np.random.default_rng(7)
	wood = np.zeros((52, 256, 3))                            # the split face: pale wood, grain running the length, darker heart down the middle
	rows = np.cumsum(rng.normal(0, 1.0, 52)); rows = (rows - rows.mean()) / max(np.abs(rows - rows.mean()).max(), 1)
	heart = np.exp(-((np.arange(52) - 26) / 7.0) ** 2)
	wood[:] = np.array([196, 160, 112.0]) + rows[:, None, None] * 12 - heart[:, None, None] * np.array([30, 32, 30.0])
	for _ in range(46):                                      # long fibres torn by the split
		y, x, ln = int(rng.integers(0, 52)), int(rng.integers(0, 256)), int(rng.integers(14, 60))
		wood[y, x:x + ln] += rng.choice([-14, -9, 8, 12])
	wood[[0, -1]] -= 26                                      # the bark's edge shows as a darker line down each side
	tex[84:136] = wood
	for k, c in enumerate(caps): paste_cap(tex, c, 18, k)    # the cut ends are half discs; 36 px covers them
	return finish(parts, tex)


def bundle():
	"""Three thinner lengths (8 sides x 10 px), two side by side and one on top, none touching."""
	r = radius(8, 10)
	d = 1.03 * r
	specs = [  # ring px, x start px, centre (y, z), turn, bark rows from, flip, scale/offsets
		([0, 80, 160, 240], 8, (-d, 0.0), 0.2, 0, False, [1.0, 0.98, 0.97, 0.95]),
		([0, 64, 128, 192, 256], 0, (d, 0.0), 0.9, 80, False, [0.97, 0.99, 0.98, 0.96, 0.95]),
		([0, 76, 152, 228], 20, (0.0, d * math.sqrt(3)), 0.5, 80, True, [0.99, 0.97, 0.96, 0.94]),
	]
	parts, tex = [], blank()
	tex[:80] = band(30, 80); tex[80:160] = band(130, 80)
	for k, (px, start, at, turn, v0, flip, rad) in enumerate(specs):
		caps = [(16.0 + 30 * (2 * k), 176.0), (16.0 + 30 * (2 * k + 1), 176.0)]
		g, p = log(px, rad, [(0, 0)] * len(px), 8, 10, v0, caps, x0=start / PPM, at=at, turn=turn, flip=flip)
		parts += p + end_cuts(g, caps)
		for i, c in enumerate(caps): paste_cap(tex, c, 14, 2 * k + i)
	return finish(parts, tex)


def main():
	out = os.path.join(HERE, "preview", "variants")
	models = []
	for label, fn in (("A: straight cut log", straight), ("B: tapered limb", tapered), ("C: split log", split), ("D: bundle of three", bundle), ("E: swelling log (last one)", r1.build)):
		m, tex = fn()
		quadkit.panelize(m, name=label)
		models.append((label, m, tex))
	m0 = old.read_obj(os.path.join(old.DIR, "wood_log.obj"))
	models.append(("In game now", m0, Image.open(os.path.join(old.DIR, "wood_log.png")).convert("RGB")))
	write_viewer(os.path.join(out, "wood_item_viewer.html"), "Wood item viewer", models)
	print("wrote viewer")


if __name__ == "__main__":
	main()
