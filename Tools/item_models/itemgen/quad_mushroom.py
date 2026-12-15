"""Mushrooms built only from four-sided panels (Tools/item_models/MODEL_RULES.md, "no visible triangles"), shared by the
food items (`items_nature.py`: mushroom, roasted_mushroom) and the Clover Hills red field mushrooms
(`Tools/item_models/field_mushrooms.py`: mushroom_red1 / 2 / 3).

Mark 2026-12-15: "fix the mushrooms textures to not be so triangular? I ideally want them to have square pixels in the
mesh ... I also want the base of the mushroom to be tan and fade to white as it works up the mushroom, half the stem and
upward and the whole underside should be white." The cap top keeps each mushroom's own colour.

How a mushroom is built:
  - every round part is a ring sweep: rings of corners round an axis, the SAME angles and the same per-column bulge on
    every ring, so each panel between two rings is a flat trapezoid (no twist, no diagonal to see);
  - every opening is closed with `quadkit.grid_cap` (a k x k grid of four-sided faces), never a fan or a cone tip;
  - each panel gets its own rectangle of the texture on whole pixels at the model's texel density (256 px/m items,
    128 px/m environment), laid out by `PanelModel`;
  - the texture is painted by where each pixel lands on the model (stem: tan at the foot fading to white by half its
    height; gills: white with fine radial lines; cap: its own colour with low-contrast grain);
  - `quadkit.panelize` then gives both triangles of every panel one normal, which the OBJ carries (PixelFlatShading 0,
    so the engine lights the panel and not each triangle - the shader's flat mode takes the normal per triangle).
"""
import math
import numpy as np
from PIL import Image

import quadkit
from .mesh import basis_from_dir

vn = quadkit.vnoise

TAN = np.array([198.0, 166.0, 120.0])          # the foot of every stem (Mark: "the base of the mushroom to be tan")
WHITE = np.array([236.0, 232.0, 220.0])        # the upper stem and the whole underside (gills)


def smoothstep(a, b, x):
	t = np.clip((x - a) / (b - a), 0.0, 1.0)
	return t * t * (3 - 2 * t)


def grain(P, scale, seed, amt):
	"""Low-contrast value-noise multiplier round 1 (two octaves), by 3D position."""
	n = 0.65 * vn(P[:, 0] * scale, P[:, 1] * scale, P[:, 2] * scale, seed) + 0.35 * vn(P[:, 0] * scale * 2.7, P[:, 1] * scale * 2.7, P[:, 2] * scale * 2.7, seed + 7)
	return 1.0 + amt * (n - 0.5) * 2.0


def tones(P, cols, scale, seed):
	"""Blend between a few tones by smooth noise (the itemgen Cell 'tones' look, but continuous across panels)."""
	cols = np.asarray(cols, float)
	n = vn(P[:, 0] * scale, P[:, 1] * scale, P[:, 2] * scale, seed) * (len(cols) - 1)
	i = np.clip(np.floor(n).astype(int), 0, len(cols) - 2)
	f = (n - i)[:, None]
	return cols[i] * (1 - f) + cols[i + 1] * f


# ---------------------------------------------------------------- the panel model
def M4(R=None, t=None, s=1.0):
	M = np.eye(4)
	if R is not None: M[:3, :3] = np.asarray(R, float)
	M[:3, :3] *= s
	if t is not None: M[:3, 3] = t
	return M


def apply(M, P):
	P = np.asarray(P, float)
	return P @ M[:3, :3].T + M[:3, 3]


class PanelModel:
	"""Parts (ring skins and grid caps) in their own local frames, each with a transform to the model. finish() lays
	every part's texture out on whole pixels at `ppm` (px per metre, measured on the transformed model), builds the
	panels, paints each part by its local position and returns (Mesh, PIL image)."""

	def __init__(self, ppm, tex=(256, 256)):
		self.ppm, self.tex, self.parts = ppm, tex, []

	def skin(self, g, field):
		"""g: (rings, cols + 1, 3), the last column repeating the first. Panels face the way the corners run: with the
		angles increasing about +z, the outside is on the right of the profile's travel in the (r, z) plane (stem:
		bottom to top; cap: gills out to the rim, then over the top in to the crown; a closed band: counter-clockwise)."""
		p = dict(kind="skin", g=np.asarray(g, float), field=field, M=np.eye(4)); self.parts.append(p); return p

	def cap(self, ring, out, field, dome=0.0, up=(0.0, 0.0, 1.0)):
		p = dict(kind="cap", ring=np.asarray(ring, float), out=np.asarray(out, float), dome=dome, up=np.asarray(up, float),
				 field=field, M=np.eye(4)); self.parts.append(p); return p

	@staticmethod
	def move(parts, M):
		for p in parts:
			p["M"] = M @ p["M"]

	# -- geometry
	def _local(self, p, origin=(0, 0), ux=None, vy=None, cell=1):
		if p["kind"] == "skin":
			return skin(p["g"], ux, vy)
		return quadkit.grid_cap(p["ring"], p["out"], origin, cell, dome=p["dome"], up=p["up"])

	def _measure(self, p):
		"""Whole-pixel sizes of a part's panels on the transformed model."""
		if p["kind"] == "skin":
			G = apply(p["M"], p["g"].reshape(-1, 3)).reshape(p["g"].shape)
			steps = np.linalg.norm(np.diff(G, axis=0), axis=2).max(1)                 # ring to ring, the longest column
			widths = np.linalg.norm(np.diff(G, axis=1), axis=2).max(0)                # column to column, the widest ring
			ux = np.concatenate([[0], np.cumsum(np.maximum(1, np.round(steps * self.ppm)))]).astype(int)
			vy = np.concatenate([[0], np.cumsum(np.maximum(1, np.round(widths * self.ppm)))]).astype(int)
			return dict(ux=ux, vy=vy, w=int(ux[-1]), h=int(vy[-1]))
		R = apply(p["M"], p["ring"])
		k = len(R) // 4
		side = np.linalg.norm(np.roll(R, -1, 0) - R, axis=1).mean()
		cell = int(max(1, round(side * self.ppm)))
		return dict(cell=cell, w=k * cell, h=k * cell)

	def bounds(self):
		pts = []
		for p in self.parts:
			m = self._measure(p)
			t, _ = self._local(p, ux=m.get("ux"), vy=m.get("vy"), cell=m.get("cell", 1))
			pts.append(apply(p["M"], t.reshape(-1, 3)))
		P = np.concatenate(pts)
		return P.min(0), P.max(0)

	def finish(self, gap=1, packer="shelf"):
		"""packer "shelf" (rows, tallest first) or "skyline" (each rectangle dropped where it lands lowest: fills the
		space beside one big part, e.g. the Skiff's hull skin)."""
		W, H = self.tex
		lay = [self._measure(p) for p in self.parts]
		order = sorted(range(len(lay)), key=lambda i: -lay[i]["h"])
		if packer == "skyline":
			sky = np.zeros(W, int)
			for i in order:
				w, h = lay[i]["w"] + gap, lay[i]["h"] + gap
				assert w - gap <= W, f"texture {W}x{H} too small for the panels (at {self.ppm} px/m)"
				tops = np.lib.stride_tricks.sliding_window_view(sky, min(w, W)).max(1)
				x = int(np.argmin(tops)); y = int(tops[x])
				assert y + h - gap <= H, f"texture {W}x{H} too small for the panels (at {self.ppm} px/m)"
				lay[i]["x0"], lay[i]["y0"] = x, y
				sky[x:x + w] = y + h
		else:
			# shelf packing, tallest first, `gap` px between rectangles
			x = y = shelf = 0
			for i in order:
				w, h = lay[i]["w"], lay[i]["h"]
				if x + w > W:
					x, y, shelf = 0, y + shelf + gap, 0
				assert w <= W and y + h <= H, f"texture {W}x{H} too small for the panels (at {self.ppm} px/m)"
				lay[i]["x0"], lay[i]["y0"] = x, y
				x += w + gap; shelf = max(shelf, h)
		img = np.zeros((H, W, 3))
		painted = np.zeros((H, W), bool)
		world = []
		for p, L in zip(self.parts, lay):
			if p["kind"] == "skin":
				t, uv = skin(p["g"], L["ux"] + L["x0"], L["vy"] + L["y0"])
			else:
				t, uv = quadkit.grid_cap(p["ring"], p["out"], (L["x0"], L["y0"]), L["cell"], dome=p["dome"], up=p["up"])
			_paint(img, painted, t, uv, p["field"])
			world.append((apply(p["M"], t.reshape(-1, 3)).reshape(t.shape), uv))
		_bleed(img, painted)
		mesh = quadkit.to_mesh(world, (W, H))
		used = sum(L["w"] * L["h"] for L in lay)
		self.report = dict(used_px=used, tex=(W, H), parts=len(lay))
		return mesh, Image.fromarray(np.clip(img, 0, 255).astype(np.uint8), "RGB")


def skin(g, ux, vy):
	"""quadkit.skin with the panels facing the way the corners run (see PanelModel.skin), so a flat underside faces down."""
	g = np.asarray(g, float); tris, uvs = [], []
	for i in range(g.shape[0] - 1):
		for j in range(g.shape[1] - 1):
			q = [g[i, j], g[i, j + 1], g[i + 1, j + 1], g[i + 1, j]]
			uv = [(ux[i], vy[j]), (ux[i], vy[j + 1]), (ux[i + 1], vy[j + 1]), (ux[i + 1], vy[j])]
			out = np.cross(q[1] - q[0], q[3] - q[0]) + np.cross(q[3] - q[2], q[1] - q[2])
			quadkit._quad(q, uv, out, tris, uvs)
	return np.array(tris), np.array(uvs, float)


def _paint(img, painted, T, UV, field):
	"""Every pixel of every panel coloured by field(points) at its own spot on the part (local frame)."""
	H, W = img.shape[:2]
	for t in range(len(T)):
		p = UV[t]
		x0, x1 = int(math.floor(p[:, 0].min())), int(math.ceil(p[:, 0].max()))
		y0, y1 = int(math.floor(p[:, 1].min())), int(math.ceil(p[:, 1].max()))
		xs, ys = np.meshgrid(np.arange(x0, x1) + 0.5, np.arange(y0, y1) + 0.5)
		a, b, c = p
		den = (b[1] - c[1]) * (a[0] - c[0]) + (c[0] - b[0]) * (a[1] - c[1])
		if abs(den) < 1e-12: continue
		l1 = ((b[1] - c[1]) * (xs - c[0]) + (c[0] - b[0]) * (ys - c[1])) / den
		l2 = ((c[1] - a[1]) * (xs - c[0]) + (a[0] - c[0]) * (ys - c[1])) / den
		l3 = 1 - l1 - l2
		inside = (l1 >= -1e-6) & (l2 >= -1e-6) & (l3 >= -1e-6)
		if not inside.any(): continue
		P = l1[inside, None] * T[t, 0] + l2[inside, None] * T[t, 1] + l3[inside, None] * T[t, 2]
		col = field(P)
		yy, xx = ys[inside].astype(int), xs[inside].astype(int)
		ok = (yy >= 0) & (yy < H) & (xx >= 0) & (xx < W)
		img[yy[ok], xx[ok]] = col[ok]
		painted[yy[ok], xx[ok]] = True


def _bleed(img, painted, rounds=3):
	"""Carry the edge colours a few pixels into the gaps, so a lower mip never mixes in the empty background."""
	for _ in range(rounds):
		acc = np.zeros_like(img); n = np.zeros(painted.shape)
		for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1)):
			acc += np.roll(np.roll(img * painted[..., None], dy, 0), dx, 1)
			n += np.roll(np.roll(painted, dy, 0), dx, 1)
		grow = (~painted) & (n > 0)
		img[grow] = acc[grow] / n[grow, None]
		painted = painted | grow
	img[~painted] = img[painted].mean(0) if painted.any() else 0


# ---------------------------------------------------------------- ring sweeps
def columns(rng, n, jitter=0.3, bulge=0.05):
	"""Angles (uneven spacing) and a radius factor per column, shared by every ring of a part: the panels stay flat
	and the outline stays irregular (no primitive-readable silhouette)."""
	phase = rng.random() * 2 * math.pi
	a = phase + 2 * math.pi * (np.arange(n) + (rng.random(n) - 0.5) * jitter) / n
	f = 1.0 + (rng.random(n) - 0.5) * 2 * bulge
	return a, f


def revolve(profile, ang, f, centres=None):
	"""profile [(r, z)] -> grid (rings, cols + 1, 3) about +z; centres [(x, y)] shift each ring sideways (a bent stem)."""
	g = []
	for i, (r, z) in enumerate(profile):
		cx, cy = (0.0, 0.0) if centres is None else centres[i]
		ring = [(cx + r * f[j] * math.cos(ang[j]), cy + r * f[j] * math.sin(ang[j]), z) for j in range(len(ang))]
		g.append(ring + [ring[0]])
	return np.array(g)


def fill_profile(pts, step):
	"""Add rings along each profile segment longer than `step` (m), so panels stay near the size of their neighbours."""
	out = [pts[0]]
	for a, b in zip(pts[:-1], pts[1:]):
		n = max(1, int(math.ceil(math.hypot(b[0] - a[0], b[1] - a[1]) / step)))
		for k in range(1, n + 1):
			out.append((a[0] + (b[0] - a[0]) * k / n, a[1] + (b[1] - a[1]) * k / n))
	return out


def rounded(pts, rounds=2):
	"""Chaikin corner cutting, the two ends kept: a profile's corners become short curves of several rings."""
	pts = [tuple(p) for p in pts]
	for _ in range(rounds):
		out, last = [pts[0]], len(pts) - 2
		for i, (a, b) in enumerate(zip(pts[:-1], pts[1:])):
			if i > 0: out.append((0.75 * a[0] + 0.25 * b[0], 0.75 * a[1] + 0.25 * b[1]))
			if i < last: out.append((0.25 * a[0] + 0.75 * b[0], 0.25 * a[1] + 0.75 * b[1]))
		pts = out + [pts[-1]]
	return pts


# ---------------------------------------------------------------- paints
def stem_paint(z0, z1, seed, base=TAN, top=WHITE):
	"""Tan at the foot fading to white by half the stem's height (z0 = foot, z1 = where the cap's underside meets it);
	fine fibres running up the stem."""
	base, top = np.asarray(base, float), np.asarray(top, float)
	def field(P):
		t = (P[:, 2] - z0) / max(z1 - z0, 1e-6)
		w = smoothstep(0.0, 0.5, t)[:, None]
		col = base * (1 - w) + top * w
		fib = vn(P[:, 0] * 260, P[:, 1] * 260, P[:, 2] * 22, seed)                 # streaks up the stem
		return col * (grain(P, 60, seed + 3, 0.035) * (1.0 + 0.05 * (fib - 0.5) * 2))[:, None]
	return field


def gill_paint(seed, base=WHITE, line=0.9, r_scale=1.0, ppm=256.0):
	"""The underside: white, with radial gill lines a shade darker, about 3 px apart half way out (closer and they break
	into blotches at the texel density)."""
	base = np.asarray(base, float)
	k = max(12, int(round(2 * math.pi * 0.55 * r_scale * ppm / 3.0)))
	def field(P):
		a = np.arctan2(P[:, 1], P[:, 0])
		s = np.abs(((a / (2 * math.pi)) * k) % 1.0 - 0.5) * 2                          # 0 on a gill's edge, 1 between
		shade = np.where(s < 0.35, line, 1.0)
		deep = 1.0 - 0.06 * smoothstep(0.6, 0.0, np.hypot(P[:, 0], P[:, 1]) / r_scale)   # a little darker in by the stem
		return base * (shade * deep * grain(P, 70, seed, 0.03))[:, None]
	return field


def cap_paint(cols, seed, crown=None, crown_r=0.0, cap_r=1.0, char=None):
	"""The cap's own colour: a few close tones in soft patches, optionally darker toward the crown (r < crown_r) and
	optionally charred (char(P) -> 0..1 weight of the ember colours)."""
	def field(P):
		col = tones(P, cols, 30.0 / max(cap_r, 1e-3) * 0.1, seed)
		if crown is not None:
			w = smoothstep(crown_r, 0.0, np.hypot(P[:, 0], P[:, 1]) / cap_r)[:, None]
			col = col * (1 - w) + np.asarray(crown, float) * w
		col = col * grain(P, 80, seed + 5, 0.035)[:, None]
		if char is not None:
			w, ember = char(P)
			col = col * (1 - w[:, None]) + ember * w[:, None]
		return col
	return field


def flat_paint(cols, seed, scale=40.0, amt=0.05, speckle=None, density=0.0, streak=None):
	def field(P):
		Q = P if streak is None else P * np.asarray(streak, float)
		col = tones(Q, cols, scale, seed) * grain(Q, scale * 2, seed + 1, amt)[:, None]
		if speckle is not None:
			s = vn(P[:, 0] * 900, P[:, 1] * 900, P[:, 2] * 900, seed + 9) > 1 - density
			col[s] = speckle
		return col
	return field


# ---------------------------------------------------------------- whole mushrooms
def add_stem(pm, rng, profile, stem_field, cols=12, centres=None):
	"""A closed stem: the side panels plus a grid at each end. profile [(r, z)] bottom to top."""
	ang, f = columns(rng, cols, 0.2, 0.03)
	g = revolve(profile, ang, f, centres)
	parts = [pm.skin(g, stem_field)]
	parts.append(pm.cap(g[0, :-1][::-1], (0, 0, -1), stem_field))             # the foot (seen once it is picked)
	parts.append(pm.cap(g[-1, :-1], (0, 0, 1), stem_field))                   # the top, inside the cap
	return parts


def add_cap(pm, rng, under, top, dome, cap_field, gill_field, cols=16, bulge=0.06):
	"""A closed cap round +z. under: [(r, z)] from the inner gill ring OUT to the rim's underside; top: [(r, z)] from
	that same rim corner IN to the crown ring. The inner gill ring and the crown ring are closed with grids."""
	ang, f = columns(rng, cols, 0.25, bulge)
	gu = revolve(under, ang, f)
	gt = revolve(top, ang, f)
	parts = [pm.skin(gu, gill_field), pm.skin(gt, cap_field)]
	parts.append(pm.cap(gu[0, :-1][::-1], (0, 0, -1), gill_field))           # middle of the underside, inside the stem
	parts.append(pm.cap(gt[-1, :-1], (0, 0, 1), cap_field, dome=dome))       # the crown
	return parts


def add_band(pm, rng, loop, field, cols=16, bulge=0.05):
	"""A closed ring band round +z (the skirt on a field mushroom's stem): loop [(r, z)] counter-clockwise in (r, z)."""
	ang, f = columns(rng, cols, 0.25, bulge)
	return [pm.skin(revolve(list(loop) + [loop[0]], ang, f), field)]


def add_lump(pm, rng, r, squash, field, cols=12):
	"""An irregular clod: a squashed ball whose rounded edge is spread over several rings (a squashed ball's few rim
	corners stick out - MODEL_RULES.md rule 5), each end closed by a grid. r: radius, squash: (x, y, z) stretch."""
	prof = [(0.3, -1.0), (0.58, -0.94), (0.78, -0.8), (0.91, -0.6), (0.98, -0.34), (1.0, -0.06), (0.98, 0.22), (0.92, 0.48),
			(0.8, 0.72), (0.6, 0.9), (0.32, 1.0)]
	ang, f = columns(rng, cols, 0.35, 0.06)
	prof = [(a * r, b * r) for a, b in prof]
	cen = [((rng.random() - 0.5) * 0.04 * r, (rng.random() - 0.5) * 0.04 * r) for _ in prof]
	g = revolve(prof, ang, f, cen) * np.asarray(squash, float)
	return [pm.skin(g, field), pm.cap(g[0, :-1][::-1], (0, 0, -1), field, dome=0.03 * r * squash[2], up=(0, 0, -1)),
			pm.cap(g[-1, :-1], (0, 0, 1), field, dome=0.04 * r * squash[2])]


def add_rod(pm, rng, length, radius, field, sides=8, taper=None):
	"""A round rod along +x from 0 to `length` (a skewer), ends closed by grids, rounded off by a small last ring."""
	xs = list(np.linspace(0, length, 7))
	prof = []
	for x in xs:
		k = 1.0 if taper is None else taper(x / length)
		prof.append((radius * k, x))
	r0, r1 = prof[0][0], prof[-1][0]
	prof = [(r0 * 0.5, -r0 * 0.42), (r0 * 0.86, -r0 * 0.17)] + prof + [(r1 * 0.86, length + r1 * 0.17), (r1 * 0.5, length + r1 * 0.42)]
	ang, f = columns(rng, sides, 0.2, 0.08)
	g = revolve(prof, ang, f)
	g = g[..., [2, 1, 0]] * np.array([1, 1, -1.0])                           # (x, y, z) -> (z, y, -x): a quarter turn about y, +z to +x
	parts = [pm.skin(g, field), pm.cap(g[0, :-1][::-1], (-1, 0, 0), field), pm.cap(g[-1, :-1], (1, 0, 0), field)]
	return parts


# ---------------------------------------------------------------- the Clover Hills red field mushroom
ROOT_SINK = 0.01             # the stem's foot sits this far under z = 0 so uneven ground never shows a gap (create_ground_plants)
RED_CAP = [(178, 30, 24), (198, 40, 30), (216, 52, 38), (198, 40, 30)]     # the forage palette's cap_red / cap_mid / cap_light
RED_CROWN = (150, 24, 20)                                                # cap_dark


def _bezier(p0, p1, p2, t):
	return (1 - t) ** 2 * p0 + 2 * (1 - t) * t * p1 + t * t * p2


def field_mushroom(pm, rng, height, cap_r, tilt_deg, tilt_yaw, flatness, target_height):
	"""The red field mushroom of create_cloverhills_forage.py `field_mushroom` (same stem curve, cap radius, tilt and
	flatness, the same skirt two thirds up the stem), rebuilt from panels, then scaled so its top is at target_height
	(that script's TARGET_HEIGHT fit). Returns the parts."""
	tilt = math.radians(tilt_deg)
	axis = np.array([math.cos(tilt_yaw) * math.sin(tilt), math.sin(tilt_yaw) * math.sin(tilt), math.cos(tilt)])
	stem_top_h = height - cap_r * (0.55 - 0.3 * flatness)
	top = axis * stem_top_h * 0.25 + np.array([0, 0, stem_top_h]) * 0.75
	mid = np.array([0, 0, stem_top_h * 0.5]) + axis * stem_top_h * 0.05
	foot = np.array([0, 0, -ROOT_SINK])
	sr = cap_r * 0.27
	cap_axis = (top - mid) / np.linalg.norm(top - mid) + axis
	cap_axis /= np.linalg.norm(cap_axis)
	h = cap_r * (0.62 - 0.35 * flatness)                  # dome height above the rim
	stem_field = stem_paint(0.0, top[2], 11)
	parts = []
	# stem: level rings whose centres follow the curve (level rings keep every panel flat), foot bulge = the old collar
	ts = [0.0, 0.025, 0.07, 0.16, 0.3, 0.45, 0.6, 0.75, 0.9, 1.0]
	rad = lambda t: sr * float(np.interp(t, [0.0, 0.025, 0.07, 1 / 3, 2 / 3, 1.0], [1.02, 1.2, 1.2, 1.0, 0.88, 0.8]))   # foot rounded off, then the old collar's bulge
	cen = [_bezier(foot, mid, top, t) for t in ts]
	cen += [top + cap_axis * h * 0.38, top + cap_axis * h * 0.45]       # on up inside the cap, its top edge bevelled
	prof = [(rad(t), c[2]) for t, c in zip(ts, cen)] + [(sr * 0.8, cen[-2][2]), (sr * 0.55, cen[-1][2])]
	parts += add_stem(pm, rng, prof, stem_field, cols=12, centres=[(c[0], c[1]) for c in cen])
	# the skirt: a thin band flaring down and out, two thirds up the stem (white, like the stem there)
	R = basis_from_dir(cap_axis)
	rc = _bezier(foot, mid, top, 0.86)
	band_M = M4(R, rc)
	# (its outer edge rounded over three rings, so the thin flange has no corner standing out - MODEL_RULES.md rule 5)
	loop = [(0.7 * sr, 0.012 * cap_r), (0.7 * sr, -0.03 * cap_r), (1.05 * sr, -0.072 * cap_r), (1.33 * sr, -0.113 * cap_r),
			(1.45 * sr, -0.108 * cap_r), (1.46 * sr, -0.09 * cap_r), (1.36 * sr, -0.066 * cap_r), (1.05 * sr, -0.03 * cap_r)]
	band = add_band(pm, rng, _ccw(loop), lambda P, M=band_M: stem_field(apply(M, P)), cols=16, bulge=0.03)
	PanelModel.move(band, band_M)
	parts += band
	# the cap round cap_axis: gills from inside the stem out to the curled lip, then lip -> rim -> shoulder -> crown
	under = fill_profile([(0.6 * sr, h * 0.05), (0.86 * cap_r, -0.02 * cap_r)], cap_r * 0.2)
	top_prof = fill_profile(rounded([(0.86 * cap_r, -0.02 * cap_r), (cap_r, h * 0.12), (0.78 * cap_r, h * (0.72 + 0.12 * flatness)),
									 (0.38 * cap_r, h * 0.98)], 2), cap_r * 0.2)
	cap = add_cap(pm, rng, under, top_prof, h * 0.08,
				  cap_paint(RED_CAP, 21, crown=RED_CROWN, crown_r=0.45, cap_r=cap_r),
				  gill_paint(31, r_scale=cap_r, ppm=pm.ppm), cols=16, bulge=0.05)
	PanelModel.move(cap, M4(R, top))
	parts += cap
	lo, hi = pm.bounds()
	PanelModel.move(pm.parts, M4(s=target_height / hi[2]))
	return parts


def _ccw(loop):
	"""The (r, z) loop turned counter-clockwise (outside on the right of its travel: see PanelModel.skin)."""
	a = sum(x0 * y1 - x1 * y0 for (x0, y0), (x1, y1) in zip(loop, loop[1:] + loop[:1]))
	return loop if a > 0 else loop[::-1]
