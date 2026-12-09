"""Build hammer, hoe and flint spear, round 2: the build hammer is a small one-handed mallet (32 cm; a 17 x 8 cm head on a short 2.8 cm handle, in Mark's proportions),
the hoe's blade is longer (26 cm out from the handle). Round 1 (Mark 2026-12-09: "recreate these using our rules. wood handles should match
the club texture, rope match the rope texture. flint match the flint texture").
Shared parts, so every tool is made of the same things:
  - wood: the club's Clover Hills bark (12 sides x 5 px, whole-pixel rings along the handle; a long handle runs on into
    more of the same bark, cross-faded, so nothing repeats or mirrors); cut wood shows the club's end grain;
  - rope: the rope item's cord - tight turns with a ridge per turn and its painted twisted strands;
  - flint: knapped exactly like the flint item (a rounded stone with struck planes slicing facets off), each facet one
    square of the flint item's colours, shaded by which way it faces.
  - Build hammer (79 cm): a wooden mallet - a chunk of log with its ends showing the grain, worn round the edges, on a
    handle, the joint bound with rope.
  - Hoe (1.15 m): a broad knapped flint blade, its cutting edge wide, lashed at the top of the handle.
  - Flint spear (1.64 m): a long knapped flint head lashed into the end of the shaft; its tip ends in a tiny flat.
All four-sided panels; nothing sticks out. Run: python Tools/item_models/tools_round1.py   Nothing is written to Assets."""
import math, os, sys
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import quadkit  # noqa: E402
import grapple_round1 as gr  # noqa: E402
import resource_items_round7 as r7  # noqa: E402
import resource_items2_round1 as b1  # noqa: E402
import resource_items5_round6 as rope6  # noqa: E402
import wooden_club_round2 as club2  # noqa: E402
import wooden_club_round3 as club3  # noqa: E402
from make_viewer import write_viewer  # noqa: E402

PPM, TW, TH = 256.0, 512, 256
ROPE_BASE, ROPE_DARK = np.array([200, 154, 108.0]), np.array([104, 74, 48.0])


class Kit:
	"""Collects panels and paints the shared texture as they are added."""
	def __init__(self):
		self.parts, self.flint, self.tex = [], [], np.zeros((TH, TW, 3)) + np.array([92, 66, 44.0])
		src = np.asarray(Image.open(club2.BARK).convert("RGB")).astype(float)
		a, b = src[194:254, :], src[120:180, :]                 # two runs of the club's bark, cross-faded end to end
		fade = 16; w = np.linspace(0, 1, fade)[None, :, None]
		self.bark = np.concatenate([a[:, :-fade], a[:, -fade:] * (1 - w) + b[:, :fade] * w, b[:, fade:]], 1)   # 60 x 496 px
		self.endg = np.asarray(Image.open(club3.BARK_CAP).convert("RGB")).astype(float)
		self.next_u = 0                                         # where the next stretch of bark starts along the strip
		self.rope_x = 0                                         # rope cells, along the bottom rows
		self.flint_xy = [0, 68]
		self.cap_x = 300

	def ring(self, c, axis, r, n, phase=0.0, ellipse=(1.0, 1.0)):
		e1, e2 = {0: ((0, 1, 0), (0, 0, 1)), 1: ((0, 0, 1), (1, 0, 0)), 2: ((1, 0, 0), (0, 1, 0))}[axis]
		e1, e2 = np.array(e1, float), np.array(e2, float)
		return [np.asarray(c, float) + r * (ellipse[0] * math.cos(phase + 2 * math.pi * j / n) * e1 + ellipse[1] * math.sin(phase + 2 * math.pi * j / n) * e2) for j in range(n)]

	def wood(self, stations, axis=0, n=12, phase=0.3, caps=(True, True)):
		"""A round of wood along an axis: stations = [(position along the axis, radius, centre (3,))]. The bark runs along it
		on whole pixels; its ends are cut, showing the end grain."""
		g = np.array([self.ring(c, axis, r, n, phase) + [self.ring(c, axis, r, n, phase)[0]] for _, r, c in stations])
		pos = [p for p, _, _ in stations]
		ux = [self.next_u + int(round((p - pos[0]) * PPM)) for p in pos]
		for i in range(1, len(ux)):
			ux[i] = max(ux[i], ux[i - 1] + 1)
		assert ux[-1] < self.bark.shape[1], "bark strip too short"
		self.parts.append(quadkit.skin(g, ux, [j * 5 for j in range(n + 1)]))
		self.tex[0:60, self.next_u:ux[-1] + 1] = self.bark[:, self.next_u:ux[-1] + 1]
		self.next_u = ux[-1] + 4
		out = np.zeros(3); out[axis] = 1
		for end, k in ((0, -1), (-1, 1)):
			if caps[0 if end == 0 else 1]:
				cx = self.cap_x; self.cap_x += 20
				self.parts.append(quadkit.cap(g[end, :n], tuple(out * k), (cx + 8.0, 70.0), PPM, *(((0, 1, 0), (0, 0, 1)) if axis == 0 else ((1, 0, 0), (0, 1, 0)) if axis == 2 else ((0, 0, 1), (1, 0, 0)))))
				self.tex[62:78, cx:cx + 16] = self.endg[56:72, 56:72]
		return g

	def lashing(self, x0, x1, r_in, turns, axis=0, centre=(0, 0, 0)):
		"""The rope item's cord, wound tight round a round thing: a ridge for every turn, its strands painted on."""
		rr = 0.0042
		pitch = (x1 - x0) / turns
		xs, rs = [], []
		for k in range(2 * turns + 1):
			xs.append(x0 + k * pitch / 2); rs.append(r_in + rr * (1.0 if k % 2 else 0.25))
		xs[0] += 0.001; xs[-1] -= 0.001
		c0 = np.asarray(centre, float)
		at = lambda x: c0 + np.eye(3)[axis] * x
		g = np.array([self.ring(at(x), axis, r, 16, 0.2) + [self.ring(at(x), axis, r, 16, 0.2)[0]] for x, r in zip(xs, rs)])
		RX0, RY0 = 300 + self.rope_x, 100
		ux = [RX0 + int(round((x - xs[0]) * 512)) for x in xs]
		for i in range(1, len(ux)):
			ux[i] = max(ux[i], ux[i - 1] + 1)
		vy = [RY0 + 6 * j for j in range(17)]
		out = np.zeros(3); out[axis] = 1
		self.parts += [quadkit.skin(g, ux, vy), quadkit.grid_cap(g[0, :16], tuple(-out), (RX0, RY0 + 100), 2),
					   quadkit.grid_cap(g[-1, :16], tuple(out), (RX0 + 10, RY0 + 100), 2)]
		Wl, Hl = ux[-1] - RX0, vy[-1] - RY0
		self.tex[RY0:RY0 + Hl, RX0:RX0 + Wl] = np.transpose(rope6.paint_cords(Wl, Hl, Hl, turns, 0.05 * 512, 9 + self.rope_x, ROPE_BASE, ROPE_DARK), (1, 0, 2))
		self.tex[RY0 + 100:RY0 + 110, RX0:RX0 + 20] = ROPE_BASE * 0.8
		self.rope_x += Wl + 4

	def knapped(self, H, taper, place_at, seed, n=10, cell=5, planes=8, scars=40, scar_r=0.026, scar_d=0.0019):
		"""Knapped flint, made as the flint item is: a rounded stone (half sizes H along x, y, z) shaped by `taper`, with
		struck planes slicing facets off; each facet a square of texture, coloured later by which way it faces."""
		rng = np.random.default_rng(seed)
		pl = []
		for i in range(planes):
			el = rng.uniform(-75, 75); az = 360 * i / planes + rng.uniform(-8, 8)          # many small flakes struck off all round, as on the flint item
			e, a = math.radians(el), math.radians(az)
			pl.append((np.array([math.sin(e), math.cos(e) * math.cos(a), math.cos(e) * math.sin(a)]), 0.90 + 0.07 * rng.random()))
		Hv = np.asarray(H, float)
		def shape(d):
			v = d * Hv * taper(d)
			for nrm, depth in pl:
				reach = depth * math.sqrt(((nrm * Hv * taper(nrm)) ** 2).sum())
				if v @ nrm > reach: v = v * (reach / (v @ nrm))
			return v
		# flake scars: shallow dishes struck all over both faces, ridges left between them - the knapped look
		sc = []
		for i in range(scars):
			d = rng.normal(size=3); d /= np.linalg.norm(d)
			thin = int(np.argmin(Hv))                                              # scars on the broad faces only, off the thin rim
			d[thin] = math.copysign(max(abs(d[thin]), 0.75), d[thin]); d /= np.linalg.norm(d)
			c = shape(d); nrm = c / (Hv ** 2); nrm /= np.linalg.norm(nrm)
			sc.append((c, nrm, scar_r * rng.uniform(0.7, 1.3), scar_d * rng.uniform(0.6, 1.2)))
		def place(p):
			v = shape(p / np.linalg.norm(p))
			for c, nrm, r, dp in sc:
				dd = np.linalg.norm(v - c)
				if dd < r: v = v - nrm * dp * (1 - (dd / r) ** 2) ** 1.5
			return place_at(v)
		tris, uvs = [], []
		k = 0
		ox0, oy0 = self.flint_xy
		for axis in range(3):
			for sign in (-1, 1):
				a, b = [(1, 2), (0, 2), (0, 1)][axis]
				grid = np.zeros((n + 1, n + 1, 3))
				for i in range(n + 1):
					for j in range(n + 1):
						p = np.zeros(3); p[axis] = sign; p[a] = math.tan(math.radians(-45 + 90 * i / n)); p[b] = math.tan(math.radians(-45 + 90 * j / n))
						grid[i, j] = place(p)
				ox, oy = ox0 + (k % 3) * (n * cell + 2), oy0 + (k // 3) * (n * cell + 2)
				for i in range(n):
					for j in range(n):
						q = [grid[i, j], grid[i + 1, j], grid[i + 1, j + 1], grid[i, j + 1]]
						u0, v0 = ox + i * cell, oy + j * cell
						quadkit._quad(q, [(u0, v0), (u0 + cell, v0), (u0 + cell, v0 + cell), (u0, v0 + cell)], sum(q) / 4 - place_at(np.zeros(3)), tris, uvs)
						self.flint.append((u0, v0, cell))
				k += 1
		start = sum(len(p[0]) for p in self.parts)
		self.parts.append((np.array(tris), np.array(uvs, float)))
		self.flint_ranges = getattr(self, "flint_ranges", []) + [(start, len(self.flint) - n * n * 6)]
		self.flint_xy = [ox0 + 3 * (n * cell + 2) + 4, oy0]

	def finish(self):
		m = quadkit.to_mesh(self.parts, (TW, TH))
		quadkit.settle_peaks(m, 40.0)
		# flint facets: the flint item's colours, from shadow to light by which way each facet faces (lit from above)
		grain = gr.noise(np.random.default_rng(41), TH, TW, 40); fr = np.random.default_rng(43)
		for start, f0 in getattr(self, "flint_ranges", []):
			for f in range(f0, len(self.flint)):
				t = start + 2 * (f - f0)
				if t + 1 >= len(m.tris): break
				t0, t1 = m.tris[t], m.tris[t + 1]
				nr = np.cross(t0[1] - t0[0], t0[2] - t0[0]) + np.cross(t1[1] - t1[0], t1[2] - t1[0]); nr /= max(np.linalg.norm(nr), 1e-12)
				lit = abs(float(nr @ np.array([0.55, 0.45, 0.70]) / np.linalg.norm([0.55, 0.45, 0.70])))   # oblique light, either face of the blade
				w = float(np.clip((lit - 0.42) / 0.50, 0, 1)) * (0.88 + 0.24 * fr.random())                        # each facet its own tone
				tone = (b1.F_SHADOW * 0.74 * (1 - w) + b1.F_LIGHT * w * 0.92 + b1.F_BASE * w * 0.08) * 0.86   # the flint item's colours, with deeper shadow so thin blades read faceted
				u0, v0, c = self.flint[f]
				self.tex[v0:v0 + c, u0:u0 + c] = tone[None, None, :] * (0.985 + 0.03 * grain[v0:v0 + c, u0:u0 + c, None])
		return m, b1.img(self.tex)


def handle_stations(x0, x1, r, seed, extra=()):
	xs = sorted(set([x0, x0 + 0.004] + list(np.arange(x0 + 0.06, x1 - 0.02, 0.06)) + [x1] + list(extra)))
	return [(x, r * (0.92 if x < x0 + 0.003 else 1.0) * (1 + 0.035 * math.sin(x * 21.0 + seed)), (x, 0.0, 0.0)) for x in xs]


def build_hammer():
	k = Kit()
	# one-handed (Mark 2026-12-09: "build hammer should be small for sure, thats like a sledgehammer ... Hammer is 1 handed")
	# Mark's proportions (2026-12-09, a cropped picture): taking the head's length as 1, it is 0.5 thick, the handle 0.17
	# thick and 1.4 long below the head, the whole hammer 1.9 - a big mallet head on a short handle; about 32 cm in all
	k.wood(handle_stations(0.0, 0.282, 0.014, 1.0), caps=(True, True))           # its top end sits inside the head
	X, R, L = 0.280, 0.040, 0.084
	st = [(-L, R * 0.86), (-L + 0.005, R * 0.97), (-L + 0.016, R), (-0.035, R * 1.01), (0.0, R * 0.99), (0.035, R * 1.01), (L - 0.016, R), (L - 0.005, R * 0.97), (L, R * 0.86)]
	k.wood([(z, r, (X, 0.0, z)) for z, r in st], axis=2, n=12, phase=0.0)
	k.lashing(0.208, 0.236, 0.014, 3)                                            # the joint below the head, bound
	return k.finish()


def hoe():
	k = Kit()
	k.wood(handle_stations(0.0, 1.10, 0.0165, 2.0), caps=(True, True))
	# the blade: a broad knapped flint, flat across, its wide cutting edge out front; set into the top of the handle
	H = (0.011, 0.060, 0.130)                                                     # thick (x), wide (y), long (z: out from the handle) - longer (Mark 2026-12-09)
	def taper(d):                                                                 # narrow where it goes into the handle, widest at the edge
		w = 0.62 + 0.38 * (0.5 + 0.5 * d[2])
		return np.array([1.0 - 0.25 * abs(d[2]), w, 1.0])
	tilt = math.radians(18)                                                       # the blade leans down a little from square
	R = np.array([[math.cos(tilt), 0, -math.sin(tilt)], [0, 1, 0], [math.sin(tilt), 0, math.cos(tilt)]])
	k.knapped(H, taper, lambda v: np.array([1.045, 0.0, 0.110]) + R @ v, 7, n=7, cell=5, scars=48, scar_d=0.0015)
	k.lashing(1.005, 1.075, 0.0165, 5)
	return k.finish()


def flint_spear():
	k = Kit()
	k.wood(handle_stations(0.0, 1.46, 0.0155, 3.0), caps=(True, True))
	# the head: a long knapped leaf of flint, lenticular in section, narrowing to its tip; its base set in the shaft's end
	H = (0.0075, 0.115, 0.026)                                                    # thick, long (along the shaft), wide
	def taper(d):
		t = 0.5 + 0.5 * d[1]                                                      # 0 at the base, 1 at the tip
		w = (1.0 - 0.92 * max(0.0, t - 0.55) / 0.45) * (0.75 + 0.25 * min(1.0, t / 0.35))
		return np.array([max(0.30, w), 1.0, max(0.14, w)])
	Rm = np.array([[0, 1, 0], [1, 0, 0], [0, 0, 1.0]])                            # its length along the shaft (x)
	k.knapped(H, taper, lambda v: np.array([1.52, 0.0, 0.0]) + Rm @ v, 11, cell=6, n=8)
	k.lashing(1.395, 1.455, 0.0155, 5)
	return k.finish()


def main():
	items = [("Build hammer: one-handed mallet", *build_hammer()), ("Hoe: longer flint blade", *hoe()), ("Flint spear", *flint_spear())]
	for label, m, _ in items:
		_, _, bad, _, _ = quadkit.peaks(m, 40.0)
		quadkit.panelize(m, tex_size=(TW, TH), name=label); lo, hi = m.bounds()
		print(f"   size {np.round(hi - lo, 3)}, corners sticking out {len(bad)}")
	import torch_claws_round1 as tc
	tm, tt, _ = tc.torch(); quadkit.panelize(tm, quiet=True)
	items.append(("Torch, for size", tm, tt))
	out = os.path.join(HERE, "preview", "variants", "tools_viewer.html")
	write_viewer(out, "Build hammer, hoe, flint spear viewer", items)
	import re                                                                     # one zoom for every model, so their sizes compare
	html = open(out, encoding="utf-8").read(); fits = [float(f) for f in re.findall(r'"fit": ([0-9.]+)', html)]
	html = re.sub(r'"fit": [0-9.]+', '"fit": %.3f' % max(fits), html)
	open(out, "w", encoding="utf-8").write(html)
	print("wrote viewer")


if __name__ == "__main__":
	main()
