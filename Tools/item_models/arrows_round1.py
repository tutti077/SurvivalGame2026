"""Arrows, round 1 (Mark 2026-12-09: wood, fire and flint arrows - "recreate these using our rules"; wood like the club,
cord like the rope item, flint like the flint item).
All three: 0.85 m, a shaft of the club's Clover Hills wood, three grey-brown fletching vanes bound on with fine cord, the
head at +x (the game lays the arrow model along its length with the head forward - ArrowProjectile.AttachArrowVisual).
  - Wood arrow: the shaft whittled to a fire-hardened point, charred at the tip.
  - Flint arrow: a small knapped flint head (the flint item's facets) set in the shaft, bound with cord.
  - Fire arrow: the wood arrow with a rag of cloth wound behind the point, its middle 0.12 m behind the tip, where the
    game's flames sit (ArrowProjectile.AttachArrowFlames), tied at both ends.
Run: python Tools/item_models/arrows_round1.py   Nothing is written to Assets."""
import math, os, sys
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import quadkit  # noqa: E402
import tools_round1 as tr  # noqa: E402
import resource_items5_round6 as r6  # noqa: E402
from make_viewer import write_viewer  # noqa: E402

vn = quadkit.vnoise
L, R = 0.85, 0.0045


class Spots:
	"""Free texture space for the parts the Kit does not place itself: rows 150-255, left to right."""
	def __init__(self): self.x, self.y, self.h = 0, 150, 0
	def take(self, w, h):
		if self.x + w > 296: self.x, self.y, self.h = 0, self.y + self.h + 2, 0
		x, y = self.x, self.y; self.x += w + 2; self.h = max(self.h, h)
		assert y + h <= 256, "out of texture room"
		return x, y


def binding(k, sp, x0, x1, r, turns, seed):
	"""Fine cord wound tight round the shaft: a low ridge for every turn, the rope item's strands painted on."""
	n = 2 * turns + 1
	xs = np.linspace(x0, x1, n)
	rs = [r + (0.0007 if j % 2 else 0.0003) for j in range(n)]
	rs[0] = rs[-1] = r + 0.0001
	g = np.array([k.ring((x, 0, 0), 0, rr, 8, 0.2) for x, rr in zip(xs, rs)]); g = np.concatenate([g, g[:, :1]], 1)
	ux = [int(round((x - x0) * 512)) for x in xs]
	for i in range(1, n): ux[i] = max(ux[i], ux[i - 1] + 1)
	w, h = ux[-1] + 1, 16
	X, Y = sp.take(w, h)
	k.parts.append(quadkit.skin(g, [X + u for u in ux], [Y + 2 * j for j in range(9)]))
	k.tex[Y:Y + h, X:X + w] = r6.paint_cords(h, w, w, 1, 4.0, seed, tr.ROPE_BASE, tr.ROPE_DARK)


def vanes(k, sp, seed):
	"""Three fletching vanes 120 degrees apart, each a thin tapered blade standing off the shaft - high and square at the
	back, sweeping low toward the front; grey-brown with darker bars, as a hawk's wing feather."""
	X0, X1 = 0.035, 0.135
	xs = np.linspace(X0, X1, 9)
	for v in range(3):
		a = 2 * math.pi * v / 3 + 0.5
		e = np.array([0, math.cos(a), math.sin(a)]); s = np.array([0, -math.sin(a), math.cos(a)]); th = 0.0006
		rings = []
		for x in xs:
			t = (x - X0) / (X1 - X0)                                   # 0 at the back, 1 at the front
			h = 0.0015 + 0.0115 * (1 - t ** 1.6) * min(1.0, 0.35 + t * 6)
			b0, b1 = R * 0.9, R * 0.9 + h
			c = np.array([x, 0, 0]) + 0.0008 * math.sin(x * 90 + v) * s
			ring = [c + e * b0 - s * th, c + e * b1 - s * th, c + e * b1 + s * th, c + e * b0 + s * th]
			rings.append(ring + [ring[0]])
		g = np.array(rings)
		ux = [int(round((x - X0) * 256)) for x in xs]
		X, Y = sp.take(ux[-1] + 1, 12)
		hpx = [0, 4, 5, 9, 10]                                          # under, the side, its top edge, the other side, back
		k.parts.append(quadkit.skin(g, [X + u for u in ux], [Y + q for q in hpx]))
		k.parts += [quadkit.cap(g[0, :4], (-1, 0, 0), (X + 1.0, Y + 11.0), 256.0, tuple(e), tuple(s)),
					quadkit.cap(g[-1, :4], (1, 0, 0), (X + ux[-1] - 1.0, Y + 11.0), 256.0, tuple(e), tuple(s))]
		yy, xx = np.mgrid[0:12, 0:ux[-1] + 1]
		bars = (np.sin(xx * 0.55 + yy * 0.25 + v) > 0.45)
		n = vn(xx * 0.3, yy * 0.3, np.full(xx.shape, 0.4 + v), seed + v)
		col = np.array([118, 108, 96.0]) + (n[..., None] - 0.5) * 30
		col = np.where(bars[..., None], col * 0.62, col)
		col[yy >= 9] = col[yy >= 9] * 0.85
		k.tex[Y:Y + 12, X:X + ux[-1] + 1] = col


def shaft(k, x1, tip=None):
	"""The shaft from the nock (x = 0) to x1; tip=(xt, rt): whittled on to a point at xt."""
	st = [(0.0, R * 0.85, (0.0, 0, 0)), (0.004, R, (0.004, 0, 0))] + [(x, R, (x, 0, 0)) for x in np.arange(0.06, x1 - 0.01, 0.08)] + [(x1, R, (x1, 0, 0))]
	if tip:
		xt, rt = tip
		for t in (0.35, 0.65, 0.88, 1.0):
			x = x1 + (xt - x1) * t
			st.append((x, max(rt, R * (1 - t) ** 0.85), (x, 0, 0)))
	k.wood(st, n=8, caps=(True, True))


def char(k, x0, x1):
	"""Blacken the bark strip from x0 to the tip, darker toward the tip (a fire-hardened point)."""
	for u in range(int(x0 * 256), min(int(x1 * 256) + 2, k.tex.shape[1])):
		f = min(1.0, (u / 256 - x0) / max(x1 - x0, 1e-6))
		k.tex[0:60, u] = k.tex[0:60, u] * (1 - 0.75 * f) + np.array([22, 16, 12.0]) * 0.75 * f


def wood_arrow():
	k = tr.Kit(); sp = Spots()
	shaft(k, 0.80, (L, 0.0007)); char(k, 0.79, L)
	vanes(k, sp, 3); binding(k, sp, 0.026, 0.040, R, 3, 5); binding(k, sp, 0.130, 0.142, R, 3, 6)
	return k.finish()


def flint_arrow():
	k = tr.Kit(); sp = Spots()
	shaft(k, 0.795)
	H = (0.0028, 0.030, 0.0105)                                           # thin, long, wide
	def taper(d):
		t = 0.5 + 0.5 * d[1]
		w = (1.0 - 0.9 * max(0.0, t - 0.35) / 0.65) * (0.8 + 0.2 * min(1.0, t / 0.3))
		return np.array([max(0.35, w), 1.0, max(0.12, w)])
	Rm = np.array([[0, 1, 0], [1, 0, 0], [0, 0, 1.0]])
	k.knapped(H, taper, lambda v: np.array([0.818, 0.0, 0.0]) + Rm @ v, 17, cell=4, n=6, scars=14, scar_r=0.008, scar_d=0.0006)
	vanes(k, sp, 3); binding(k, sp, 0.026, 0.040, R, 3, 5); binding(k, sp, 0.130, 0.142, R, 3, 6)
	binding(k, sp, 0.772, 0.798, R, 5, 7)
	return k.finish()


def rag(k, sp, xc, half, seed):
	"""Cloth wound round the shaft: lumpy turns, swollen in the middle, cream gone grey-brown with soot and old oil."""
	xs = np.linspace(xc - half, xc + half, 11)
	rng = np.random.default_rng(seed)
	g = []
	for i, x in enumerate(xs):
		t = (x - xs[0]) / (xs[-1] - xs[0])
		r0 = R + 0.0004 + 0.0097 * math.sin(math.pi * t) ** 0.7               # hugging the shaft at both ends, under the ties
		ring = [np.array([x + 0.0015 * math.sin(j * 1.7 + i), 0, 0]) + (r0 * (1 + 0.12 * vn(np.array([x * 80]), np.array([j * 0.9]), np.array([0.3]), seed)[0] - 0.06)) *
				np.array([0, math.cos(2 * math.pi * j / 12 + 0.2), math.sin(2 * math.pi * j / 12 + 0.2)]) for j in range(12)]
		g.append(ring + [ring[0]])
	g = np.array(g)
	ux = [int(round((x - xs[0]) * 256)) + i for i, x in enumerate(xs)]
	w, h = ux[-1] + 1, 60
	X, Y = sp.take(w, h)
	k.parts.append(quadkit.skin(g, [X + u for u in ux], [Y + 5 * j for j in range(13)]))
	yy, xx = np.mgrid[0:h, 0:w]
	n = vn(xx * 0.25, yy * 0.25, np.full(xx.shape, 0.7), seed) * 0.7 + vn(xx * 0.8, yy * 0.8, np.full(xx.shape, 1.3), seed + 1) * 0.3
	folds = 0.5 + 0.5 * np.sin(yy * 0.42 + xx * 0.9 + n * 3)
	base = np.array([150, 132, 104.0]); soot = np.array([58, 48, 40.0])
	col = base * (0.78 + 0.22 * folds[..., None]) 
	col = col + (soot - col) * np.clip(n * 1.3 - 0.35, 0, 0.85)[..., None]
	k.tex[Y:Y + h, X:X + w] = col


def fire_arrow():
	k = tr.Kit(); sp = Spots()
	shaft(k, 0.80, (L, 0.0007)); char(k, 0.79, L)
	vanes(k, sp, 3); binding(k, sp, 0.026, 0.040, R, 3, 5); binding(k, sp, 0.130, 0.142, R, 3, 6)
	rag(k, sp, L - 0.12, 0.034, 9)
	binding(k, sp, L - 0.12 - 0.040, L - 0.12 - 0.030, R + 0.0012, 2, 8); binding(k, sp, L - 0.12 + 0.030, L - 0.12 + 0.040, R + 0.0012, 2, 9)
	return k.finish()


ITEMS = (("Wood arrow", wood_arrow), ("Fire arrow", fire_arrow), ("Flint arrow", flint_arrow))


def built():
	out = []
	for label, fn in ITEMS:
		m, t = fn()
		_, _, bad, _, _ = quadkit.peaks(m, 40.0)
		quadkit.panelize(m, tex_size=(tr.TW, tr.TH), name=label); lo, hi = m.bounds()
		print(f"   size {np.round(hi - lo, 3)}, corners sticking out {len(bad)}")
		out.append((label, m, t))
	return out


if __name__ == "__main__":
	items = built()
	write_viewer(os.path.join(HERE, "preview", "variants", "arrows_viewer.html"), "Arrows viewer", items)
	print("wrote viewer")
