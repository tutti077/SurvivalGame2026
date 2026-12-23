"""Feral camp pieces, built from four-sided panels in plain Python (no Blender) - Mark 2026-12-18.

Mark: "For the modular pieces I want just some like dalapitated fences with some like fabrics hanging off it, connected
with rope. I want a couple huts that have feral style chests in them, maybe they're just baskets of sort made out of like
a tan wicker? ... Attached an image to give you some guidance on design style". The picture
(/mnt/project-files/reference/scav_camps/style_reference_2026-12-18.png): huts of bent poles and pale rib bones, torn red
cloth over them with a white sun painted on it, banners on poles, bone charms hanging on cords, spiked stick fences.

The pieces (Assets/models/environment/feral_camp/, each .obj + .png + .vmat + .vmdl; Tools/write_blends.py writes the .blend
beside each where Blender is installed):
    feral_hut_a        a long arched hut: five arches (three of bent poles, two of rib bones) along a ridge pole, side
                       stringers, torn red cloth over the back two thirds with a white sun on each side, a cloth at the
                       back, the front open; crossed tusks over the door and bone charms on cords
    feral_hut_b        a round domed hut: three bent arches crossing at the top (six legs), a binding ring, torn red
                       cloth round it but for the doorway (+X), a sun on the back, a bone topper
    feral_fence_a      four leaning spiked stakes, two sagging ropes, one rail, torn red and undyed cloth hanging off the
                       top rope, a bone charm
    feral_fence_b      the broken one: three stakes (one fallen over), the top rope hanging loose, a rail on the ground,
                       two cloths
    feral_banner       a pole with a crossbar and a torn red banner with the white sun, bone charms at the bar's ends,
                       tusks on top, three brace stakes at the foot
    feral_basket       a tan wicker basket (the camp's chest: ContainerInventory), its lid a separate model
    feral_basket_lid   (prefab Lid child, opened by ChestLid about its back edge)

Far models (Mark 2026-12-23: "We need LOD for the scav camps, need to see them frm even further away than the scavs
themselves!"): `--far` writes <name>_far.obj / .png / .vmat / .vmdl beside each piece, a low-detail twin for the camp far
view (Code/Camps/CampPieceDistanceCull.cs, drawn past enemy_camps.json detailViewMeters, 200 m, out to farViewMeters,
525 m): the same builders with four-sided rods and timbers, square ends, every other row and column of each cloth and
bend of each rope, no lashings and no bone charms, and a 32 px/m texture (about a fifth of the triangles); no collider;
centred on the FULL model's box, so it stands exactly where the full piece stands. The full models are built too (for
that box) but not written:
    python Tools/item_models/feral_camp_models.py --far

Model frame: metres, +X = the piece's front, +Y = left, +Z = up; every model is centred on its bounding box (build pieces are
bbox-centred: the ground sit drops the origin half a height above the ground); the basket lid shares the basket's frame.
Prefabs (Assets/prefabs/build/feral_*.prefab) and the size table rows (BuildModuleDimensions.SizesMeters) take the numbers
this prints. Run from the repo root:  python Tools/item_models/feral_camp_models.py
"""
import contextlib
import math
import os
import sys

import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, HERE)

import quadkit  # noqa: E402
import skiff_models as sk  # noqa: E402
from itemgen import export  # noqa: E402
from itemgen.mesh import Mesh  # noqa: E402
from itemgen.quad_mushroom import PanelModel, M4, smoothstep  # noqa: E402

vn = quadkit.vnoise
REL_DIR = "models/environment/feral_camp"
PPM = sk.PPM                                  # environment texel density (MODEL_RULES.md)
timber, rod, lash, prism, chamfer_rect, ngon, frame = sk.timber, sk.rod, sk.lash, sk.prism, sk.chamfer_rect, sk.ngon, sk.frame
wood, rope, bone, _hash01 = sk.wood, sk.rope, sk.bone, sk._hash01

# The camps' main cloth: a pale tan-yellow hide (Mark 2026-12-22: "less red brown leather? Should be like lighter tan/yellow
# kinds"; it was the picture's torn red, 150 42 34). The name RED is kept for the cloth's role, not its colour.
RED = np.array([214.0, 182.0, 116.0])
UNDYED = np.array([206.0, 194.0, 156.0])      # the second cloth, a paler grey-cream beside the tan
SUN = np.array([84.0, 60.0, 40.0])            # the painted sun: dark umber, so it still reads on the pale cloth
WICKER = np.array([196.0, 160.0, 104.0])      # Mark: "a tan wicker"
CLOTH_T = 0.012


# ------------------------------------------------------------------------------------------------------------ paint
def cloth(seed, base=RED, suns=()):
	"""Hand-woven cloth in model coordinates: a coarse weave (a thread pair every 2 cm), uneven thread, faded patches and
	dirt toward the bottom; suns = [(centre, normal, radius)] painted white on it (a disc, a ring and ten tapering rays),
	worn so the cloth shows through in places."""
	def field(P):
		x, y, z = P[:, 0], P[:, 1], P[:, 2]
		pitch = 0.02
		over = ((np.floor((x + y) / pitch) + np.floor(z / pitch)).astype(int) & 1) == 0
		weave = np.where(over, 1.04, 0.93)
		slub = vn(x * 30, y * 30, z * 6, seed) * 0.5 + vn(x * 6, y * 6, z * 30, seed + 1) * 0.5
		col = base[None, :] * (weave * (0.92 + 0.14 * slub))[:, None]
		fade = smoothstep(0.55, 0.85, vn(x * 2.2, y * 2.2, z * 2.2, seed + 2))
		col = col * (1 - 0.25 * fade)[:, None] + np.array([226.0, 208.0, 160.0]) * (0.25 * fade)[:, None]
		dirt = smoothstep(0.7, 0.1, z) * (0.6 + 0.4 * vn(x * 9, y * 9, z * 9, seed + 3))
		col *= (1 - 0.3 * dirt)[:, None]
		for c, n, r in suns:
			c, n = np.asarray(c, float), np.asarray(n, float) / np.linalg.norm(n)
			e1 = np.cross(n, [0.0, 0.0, 1.0]); e1 /= np.linalg.norm(e1); e2 = np.cross(e1, n)
			d = P - c
			u, v, h = d @ e1, d @ e2, d @ n
			rr = np.hypot(u, v) / r
			a = (np.arctan2(v, u) / (2 * math.pi) * 10.0) % 1.0
			ray = (rr > 1.25) & (rr < 2.2) & (np.abs(a - 0.5) < 0.2 * (2.2 - rr) / 0.95)
			mark = (rr < 0.62) | ((rr > 0.82) & (rr < 1.02)) | ray
			mark &= np.abs(h) < 0.25
			wear = vn(P[:, 0] * 40, P[:, 1] * 40, P[:, 2] * 40, seed + 7) > 0.3
			col[mark & wear] = SUN * (0.9 + 0.1 * slub[mark & wear, None])
		return col
	return field


def wicker(seed, axis_z0=0.0):
	"""Tan wicker about the local z axis: upright stakes every ~3.5 cm, weavers round them every 1.6 cm passing over and
	under in turn, darker in the gaps."""
	def field(P):
		x, y, z = P[:, 0], P[:, 1], P[:, 2] - axis_z0
		ang = np.arctan2(y, x)
		r = np.maximum(np.hypot(x, y), 0.05)
		sk_ = np.floor(ang * r / 0.035 + 1000).astype(int)
		row = np.floor(z / 0.016 + 1000).astype(int)
		over = ((sk_ + row) & 1) == 0
		ft = (z / 0.016) % 1.0
		bead = 0.82 + 0.26 * np.sin(ft * math.pi)
		col = WICKER[None, :] * (np.where(over, 1.05, 0.86) * bead * (0.94 + 0.12 * _hash01(row, seed)))[:, None]
		gap = ((ang * r / 0.035) % 1.0) < 0.1
		col[gap & ~over] *= 0.7
		top = np.abs(z) < 1e-6
		return col
	return field


# --------------------------------------------------------------------------------------------------------- builders
def soften(vals, spacing, limit_deg=32.0, rounds=400):
	"""A torn edge without spikes: vals are how far each column reaches (bigger = further out), spacing the gap between
	columns (same units). Any inner column that reaches past its neighbours so sharply that the edge would turn by more
	than limit_deg there is drawn back toward them (MODEL_RULES rule 5: no corner sticks out on its own)."""
	v = [float(x) for x in vals]
	for _ in range(rounds):
		moved = False
		for j in range(1, len(v) - 1):
			mean = (v[j - 1] + v[j + 1]) / 2
			if v[j] <= mean:
				continue
			a = math.degrees(math.atan2(v[j] - v[j - 1], spacing)) + math.degrees(math.atan2(v[j] - v[j + 1], spacing))
			if a > limit_deg:
				v[j] = 0.8 * v[j] + 0.2 * mean
				moved = True
		if not moved:
			break
	return v


def soft_rim(S, limit_deg=24.0, rounds=600):
	"""The cloth's outline with no sharp turn: the corners and any tear point that turns the edge by more than limit_deg
	are drawn toward their neighbours along the edge, so no corner of the thin slab sticks out on its own (MODEL_RULES
	rule 5). Only the outline moves."""
	S = np.array(S, float)
	rows, m = S.shape[:2]
	loop = [(0, j) for j in range(m)] + [(i, m - 1) for i in range(1, rows)] + \
		[(rows - 1, j) for j in range(m - 2, -1, -1)] + [(i, 0) for i in range(rows - 2, 0, -1)]
	n = len(loop)
	for _ in range(rounds):
		moved = False
		for q in range(n):
			a, b, c = S[loop[q - 1]], S[loop[q]], S[loop[(q + 1) % n]]
			u, v = b - a, c - b
			turn = math.degrees(math.acos(np.clip(u @ v / max(np.linalg.norm(u) * np.linalg.norm(v), 1e-12), -1, 1)))
			if turn > limit_deg:
				S[loop[q]] = b + 0.25 * ((a + c) / 2 - b)
				moved = True
		if not moved:
			break
	return S


def sheet(pm, S, N, field, t=CLOTH_T):
	"""A thin cloth: mid-surface S (rows, cols, 3) with normals N, thickness t. Each row is a ring round the cloth's cross
	section (k = cols - 1 corners on each face and k across each edge, so a grid cap closes the first and last rows face
	to face); the rings are swept down the rows."""
	S, N = np.asarray(S, float), np.asarray(N, float)
	if FAR:                                         # far model: every other row and column (the end ones kept)
		S, N = S[_thin(S.shape[0])][:, _thin(S.shape[1])], N[_thin(N.shape[0])][:, _thin(N.shape[1])]
	N = N / np.linalg.norm(N, axis=2, keepdims=True)
	for i in (0, -1):                               # one thickness direction along each end row, so every cell of the
		n = N[i].mean(0)                            # end caps is flat (thin cells fold badly when it turns)
		N[i] = n / np.linalg.norm(n)
	rows, m = S.shape[:2]
	k = m - 1
	if not FAR:                                     # on the thinned grid every rim corner turns twice as hard: soft_rim
		S = soft_rim(S)                             # would pull the whole outline in (the far model needs no rule 5)
	top, bot = S + N * t / 2, S - N * t / 2
	rings = []
	for i in range(rows):
		s = np.linspace(0, 1, k + 1)[:-1][:, None]
		r = list(bot[i, 0] * (1 - s) + top[i, 0] * s) + [top[i, j] for j in range(k)] + \
			list(top[i, k] * (1 - s) + bot[i, k] * s) + [bot[i, j] for j in range(k, 0, -1)]
		rings.append(r)
	g = np.array([r + [r[0]] for r in rings])
	if np.dot(np.cross(S[0, 1] - S[0, 0], S[1, 0] - S[0, 0]), N[0, 0]) < 0:
		g = g[:, ::-1]
	# the first cap runs the ring backwards to face out; rolled by one so its four corners are still the cloth's corners
	# (unrolled, the grid's sides are one corner off and its cells twist wherever the edge is not flat)
	d0 = S[0, k // 2] - S[1, k // 2]
	d1 = S[-1, k // 2] - S[-2, k // 2]
	return [pm.skin(g, field), pm.cap(np.roll(g[0, :-1][::-1], 1, axis=0), d0 / np.linalg.norm(d0), field), pm.cap(g[-1, :-1], d1 / np.linalg.norm(d1), field)]


def hanging(pm, a, b, lengths, field, seed, wave=0.03, out=None):
	"""A torn cloth hung from the line a -> b: one column per entry of `lengths` (the tear: each column its own length),
	rows down to it, a slight wave across. out = the cloth's face direction (default: square to the line, level)."""
	a, b = np.asarray(a, float), np.asarray(b, float)
	along = (b - a) / np.linalg.norm(b - a)
	out = np.cross([0.0, 0.0, 1.0], along) if out is None else np.asarray(out, float)
	out = out - (out @ along) * along
	out[2] = 0.0                                    # the cloth hangs straight down: its thickness is level, square to it
	out /= np.linalg.norm(out)
	m = len(lengths)
	lengths = soften(lengths, float(np.linalg.norm(b - a)) / (m - 1))
	rows = 7
	S = np.zeros((rows, m, 3)); N = np.zeros((rows, m, 3))
	for j, L in enumerate(lengths):
		u = j / (m - 1)
		for i in range(rows):
			v = i / (rows - 1)
			w = wave * math.sin(u * 5.3 + seed) * (0.3 + v)
			S[i, j] = a + (b - a) * u + np.array([0, 0, -L * v]) + out * (w + 0.01 * v * v)
			N[i, j] = out
	return sheet(pm, S, N, field)


def tattered(pm, a, b, length, field, seed, strips=5, gap=0.12, wave=0.035, out=None):
	"""A cloth hung from a -> b torn into strips (Mark 2026-12-22: "not perfectly rounded strips on the fences, should be
	tattered"): `strips` hanging strips of uneven width with narrow slits between them (gap = share of the run left open),
	each its own length (0.45..1.0 of `length`), its bottom edge ragged (each column its own length, up to a fifth shorter,
	one side of some strips torn back a quarter) and its own sway, a few strips twisted a little off the line. Every strip is a `hanging` sheet, so its
	torn edge keeps MODEL_RULES rule 5 (no lone corner)."""
	a, b = np.asarray(a, float), np.asarray(b, float)
	rng = np.random.default_rng(seed)
	strips = max(1, min(strips, int(float(np.linalg.norm(b - a)) / 0.13)))   # no strip under ~13 cm: thinner ones fold badly
	w = rng.uniform(0.75, 1.25, strips)
	w = w / w.sum() * (1.0 - gap)
	g = gap / max(1, strips - 1)
	u = 0.0
	for k in range(strips):
		u0, u1 = u, u + w[k]
		u = u1 + g
		pa, pb = a + (b - a) * u0, a + (b - a) * u1
		L = length * rng.uniform(0.45, 1.0)
		cols = 6
		lens = [L * (1.0 - rng.uniform(0.0, 0.2)) for _ in range(cols)]
		if rng.uniform() < 0.4:                     # a strip torn off short on one side
			lens[int(rng.integers(0, 2)) * (cols - 1)] *= 0.75
		o = None if out is None else np.asarray(out, float)
		if o is not None and rng.uniform() < 0.5:   # some strips turned a little off the line
			along = (b - a) / np.linalg.norm(b - a)
			t = math.radians(rng.uniform(-14, 14))
			o = o * math.cos(t) + along * math.sin(t)
		hanging(pm, pa, pb, lens, field, seed + 7 * k, wave=wave * rng.uniform(0.6, 1.4), out=o)


def stake(pm, foot, tip, r, field, point=0.16):
	"""A stake sharpened to a small flat at the top (MODEL_RULES 4: never a point)."""
	foot, tip = np.asarray(foot, float), np.asarray(tip, float)
	L = float(np.linalg.norm(tip - foot))
	prof = [(0.8, 0.0), (1.0, 0.04), (1.0, L - point), (0.62, L - point * 0.45), (0.3, L)]
	return prism(pm, ngon(r, 8), prof, field, frame(tip - foot), foot)


def sag(a, b, drop, n=6):
	a, b = np.asarray(a, float), np.asarray(b, float)
	return [a + (b - a) * u + np.array([0, 0, -drop * 4 * u * (1 - u)]) for u in np.linspace(0, 1, n + 1)]


def cord(pm, pts, field, r=0.012):
	if FAR:                                         # far model: half the bends along a rope
		pts = [pts[i] for i in _thin(len(pts))]
	for p, q in zip(pts, pts[1:]):
		rod(pm, p, q, r, field, n=8)


def charm(pm, top, length, seed, bones=2):
	"""A bone charm: a cord hanging from `top` with small bones tied along it (picture: the hanging bone strings)."""
	if FAR:                                         # a few centimetres across: nothing at camp-far distances
		return
	top = np.asarray(top, float)
	rng = np.random.default_rng(seed)
	end = top + np.array([0, 0, -length])
	rod(pm, top, end, 0.007, rope(seed), n=8)
	for i in range(bones):
		z = -length * (0.35 + 0.6 * i / max(1, bones - 1)) if bones > 1 else -length * 0.8
		c = top + np.array([0, 0, z])
		tilt = rng.uniform(-0.5, 0.5)
		d = np.array([math.sin(tilt), 0.25 * rng.uniform(-1, 1), math.cos(tilt)])
		d /= np.linalg.norm(d)
		h = rng.uniform(0.06, 0.1)
		prism(pm, ngon(0.013, 8), [(0.9, 0), (1.16, 0.004), (1.25, 0.011), (0.9, 0.026), (0.8, h / 2), (0.9, h - 0.026),
									 (1.25, h - 0.011), (1.16, h - 0.004), (0.9, h)], bone(seed + 3 + i),
			  frame(d), c - d * h / 2)


def tusk(pm, base, d, length, r, seed):
	"""A curved bone tusk from `base` along d, bending up, tapering to a small flat."""
	base, d = np.asarray(base, float), np.asarray(d, float) / np.linalg.norm(d)
	pts = [base + d * length * u + np.array([0, 0, 0.35 * length * u * u]) for u in np.linspace(0, 1, 5)]
	for i, (p, q) in enumerate(zip(pts, pts[1:])):
		s0, s1 = 1.0 - 0.13 * i, 1.0 - 0.13 * (i + 1)
		L = float(np.linalg.norm(q - p)) + 0.01
		e = min(0.6 * r, L / 3)
		prof = [(0.72 * s0, 0), (0.93 * s0, 0.35 * e), (s0, e), (s1, L - e), (0.93 * s1, L - 0.35 * e), (0.72 * s1, L)] if i < 3 else \
			[(0.72 * s0, 0), (0.93 * s0, 0.35 * e), (s0, e), (s1, L - 1.6 * e), (0.8 * s1, L - 0.6 * e), (0.5 * s1, L)]
		prism(pm, ngon(r, 8), prof, bone(seed + i), frame(q - p), p)


# -------------------------------------------------------------------------------------------------------- the huts
HUT_A_X = (-1.4, -0.7, 0.0, 0.7, 1.4)          # arch stations, back to front
HUT_A_BONE = (1, 3)                            # the second and fourth arches are rib bones


def hut_a_ab(x):
	"""Half width and height of hut A's arch at x (a semi-ellipse; the back a little lower and narrower)."""
	f = (x + 1.5) / 3.0
	return 1.25 * (0.92 + 0.08 * f), 2.05 * (0.9 + 0.1 * f)


def hut_a_point(x, th, off=0.0):
	a, b = hut_a_ab(x)
	return np.array([x, (a + off) * math.cos(th), (b + off) * math.sin(th)])


def hut_a_normal(x, th):
	a, b = hut_a_ab(x)
	n = np.array([0.0, math.cos(th) / a, math.sin(th) / b])
	return n / np.linalg.norm(n)


def build_hut_a():
	pm = PanelModel(PPM)
	seed = 1000
	ths = np.linspace(0.0, math.pi, 11)
	for k, x in enumerate(HUT_A_X):
		jit = [np.array([0.0, 0.03 * (_hash01(k * 31 + i, seed) - 0.5), 0.03 * (_hash01(k * 37 + i, seed + 1) - 0.5)]) * (0 < i < 10)
			   for i in range(11)]
		pts = [hut_a_point(x, th) + j for th, j in zip(ths, jit)]
		if k in HUT_A_BONE:
			for i, (p, q) in enumerate(zip(pts, pts[1:])):
				timber(pm, p, q, 0.075, 0.1, bone(seed + 10 + k * 20 + i), up=(1, 0, 0), over=0.02)
		else:
			sk.chain(pm, pts, 0.08, 0.08, wood(seed + 10 + k, 0.85), up=(1, 0, 0))
	# the ridge pole and a stringer down each side, lashed at every arch
	ridge = [hut_a_point(x, math.pi / 2, 0.075) for x in (-1.55, -0.7, 0.0, 0.7, 1.6)]
	sk.chain(pm, ridge, 0.085, 0.085, wood(seed + 60, 0.8), over=0.0)
	for k, x in enumerate(HUT_A_X):
		lash(pm, hut_a_point(x, math.pi / 2, 0.075), (1, 0, 0), 0.085, 0.085, rope(seed + 70 + k), turns=0.1)
	for side, th in ((1, 0.62), (-1, math.pi - 0.62)):
		pts = [hut_a_point(x, th, 0.07) for x in (-1.52, -0.7, 0.0, 0.7, 1.52)]
		sk.chain(pm, pts, 0.06, 0.06, wood(seed + 80 + side, 0.9))
		for k, x in enumerate(HUT_A_X):
			lash(pm, hut_a_point(x, th, 0.07), (1, 0, 0), 0.06, 0.06, rope(seed + 90 + k + side * 7), turns=0.08)
	# the cloth: three widths over the back of the hut, overlapping, each torn at its own heights
	suns = [(hut_a_point(-0.35, 0.78, 0.13), (0, 1, 0.6), 0.16), (hut_a_point(-0.75, math.pi - 0.8, 0.13), (0, -1, 0.6), 0.16)]
	field = cloth(seed + 100, RED, suns)
	spans = ((-1.5, -0.62), (-0.78, 0.08), (-0.06, 0.82))
	for w, (x0, x1) in enumerate(spans):
		m = 8
		xs = np.linspace(x0, x1, m)
		# each width ends on a slant of its own (a straight edge: a ragged one draped over the arches makes spikes)
		la, lb = (0.18 + 0.32 * _hash01(w * 13 + j, seed + 110) for j in (0, 1))
		ha, hb = (0.12 + 0.36 * _hash01(w * 17 + j, seed + 111) for j in (0, 1))
		lo = [la + (lb - la) * j / (m - 1) + (0.25 if w == 2 else 0.0) for j in range(m)]
		hi = [ha + (hb - ha) * j / (m - 1) for j in range(m)]
		rows = 15
		S = np.zeros((rows, m, 3)); N = np.zeros((rows, m, 3))
		for j, x in enumerate(xs):
			for i in range(rows):
				th = lo[j] + (math.pi - hi[j] - lo[j]) * i / (rows - 1)
				frac = ((x - HUT_A_X[0]) / 0.7) % 1.0
				off = 0.12 - 0.045 * math.sin(math.pi * frac) + 0.012 * w
				S[i, j] = hut_a_point(x, th, off)
				N[i, j] = hut_a_normal(x, th)
		sheet(pm, S, N, field)
	# the back cloth, hung inside the last arch
	a, b = hut_a_ab(-1.4)
	m, rows = 8, 8
	S = np.zeros((rows, m, 3)); N = np.zeros((rows, m, 3))
	for j in range(m):
		v = -1 + 2 * j / (m - 1)
		zlo = 0.15 + 0.35 * _hash01(j, seed + 120)
		for i in range(rows):
			z = zlo + (b * 0.93 - zlo) * i / (rows - 1)
			w = (a - 0.08) * math.sqrt(max(0.0, 1 - (z / b) ** 2))
			S[i, j] = (-1.47, v * w, z)
			N[i, j] = (-1, 0, 0)
	sheet(pm, S, N, cloth(seed + 121, RED))
	# crossed tusks over the doorway and bone charms on cords from the front arch
	top = hut_a_point(1.4, math.pi / 2, 0.05)
	for side in (1, -1):
		tusk(pm, top + np.array([0.0, side * 0.08, -0.05]), (0.25, -side * 0.6, 0.75), 0.55, 0.035, seed + 130 + side)
	for k, th in enumerate((1.05, 1.9)):
		p = hut_a_point(1.4, th, -0.03)
		charm(pm, p, 0.45 + 0.1 * k, seed + 140 + k * 5, bones=3)
	for k, (x, th, L) in enumerate(((1.25, 0.75, 0.55), (1.25, math.pi - 0.7, 0.45))):
		p = hut_a_point(x, th, 0.07)
		hanging(pm, p + np.array([-0.2, 0, 0]), p + np.array([0.2, 0, 0]), [L, L * 0.7, L * 1.1, L * 0.6, L * 0.9, L * 0.5],
				cloth(seed + 150 + k, UNDYED), seed + k, out=hut_a_normal(x, th))
	return pm


HUT_B_R, HUT_B_H = 1.4, 2.05
HUT_B_DOOR = 0.75                              # half the doorway's width in azimuth (radians), round +X


def hut_b_point(phi, e, off=0.0):
	r = (HUT_B_R + off) * math.cos(e)
	return np.array([r * math.cos(phi), r * math.sin(phi), (HUT_B_H + off) * math.sin(e)])


def hut_b_normal(phi, e):
	n = np.array([math.cos(e) * math.cos(phi) / HUT_B_R, math.cos(e) * math.sin(phi) / HUT_B_R, math.sin(e) / HUT_B_H])
	return n / np.linalg.norm(n)


def build_hut_b():
	pm = PanelModel(PPM)
	seed = 2000
	es = np.linspace(0.0, math.pi / 2, 7)
	for k, phi0 in enumerate((math.pi / 6, math.pi / 2, 5 * math.pi / 6)):
		for side, phi in ((0, phi0), (1, phi0 + math.pi)):
			pts = [hut_b_point(phi, e, 0.01 * k) for e in es[:-1]] + [hut_b_point(phi, math.pi / 2 - 0.02, 0.01 * k + 0.04)]
			if k == 1:
				for i, (p, q) in enumerate(zip(pts, pts[1:])):
					timber(pm, p, q, 0.075, 0.1, bone(seed + 10 + side * 9 + i), up=(0, 0, 1), over=0.02)
			else:
				sk.chain(pm, pts, 0.08, 0.08, wood(seed + 20 + k * 2 + side, 0.85))
	# a binding ring round the crossing and one round the waist
	for e, off, w in ((math.pi / 2 - 0.3, 0.06, 0.06), (0.62, 0.06, 0.05)):
		pts = [hut_b_point(p, e, off) for p in np.linspace(0, 2 * math.pi, 13)]
		sk.chain(pm, pts, w, w, wood(seed + 40 + int(e * 10), 0.8), over=0.0)
	# the cloth round all but the doorway, torn at the bottom, the top left open for the smoke
	suns = [(hut_b_point(math.pi, 0.62, 0.14), (-1, 0, 0.5), 0.18)]
	field = cloth(seed + 100, RED, suns)
	spans = ((HUT_B_DOOR, 2.3), (2.15, 3.95), (3.8, 2 * math.pi - HUT_B_DOOR))
	for w, (p0, p1) in enumerate(spans):
		m, rows = 10, 9
		phis = np.linspace(p0, p1, m)
		lo = [0.12 + 0.3 * _hash01(w * 19 + j, seed + 110) for j in range(m)]
		gap = HUT_B_R * (p1 - p0) / (m - 1)         # the tear, drawn back where it would spike (measured along the cloth)
		lo = [-u / HUT_B_R for u in soften([-l * HUT_B_R for l in lo], gap, limit_deg=20.0)]
		S = np.zeros((rows, m, 3)); N = np.zeros((rows, m, 3))
		for j, phi in enumerate(phis):
			for i in range(rows):
				e = lo[j] + (1.2 - lo[j]) * i / (rows - 1)
				frac = (phi / (math.pi / 3)) % 1.0
				off = 0.1 - 0.035 * math.sin(math.pi * frac) + 0.012 * w
				S[i, j] = hut_b_point(phi, e, off)
				N[i, j] = hut_b_normal(phi, e)
		sheet(pm, S, N, field)
	# a bone topper over the crossing and charms either side of the doorway
	top = np.array([0.0, 0.0, HUT_B_H + 0.05])
	for side in (1, -1):
		tusk(pm, top, (0.15, side * 0.5, 0.85), 0.5, 0.032, seed + 130 + side)
	for k, phi in enumerate((HUT_B_DOOR + 0.05, -HUT_B_DOOR - 0.05)):
		charm(pm, hut_b_point(phi, 0.95, 0.05), 0.5, seed + 140 + k * 5, bones=3)
	return pm


# ------------------------------------------------------------------------------------------------------ the fences
def fence_stakes(seed, specs):
	"""[(x, lean_x, lean_y, height)] -> [(foot, tip)]; the feet on the ground along X."""
	out = []
	for x, lx, ly, h in specs:
		foot = np.array([x, 0.0, 0.0])
		d = np.array([math.sin(math.radians(lx)), math.sin(math.radians(ly)), 1.0])
		out.append((foot, foot + d / np.linalg.norm(d) * h))
	return out


def on_stake(st, z):
	foot, tip = st
	d = (tip - foot) / np.linalg.norm(tip - foot)
	return foot + d * (z / d[2])


def build_fence_a():
	pm = PanelModel(PPM)
	seed = 3000
	stakes = fence_stakes(seed, [(-1.15, -6, 4, 1.45), (-0.4, 3, -5, 1.3), (0.38, -4, 7, 1.5), (1.15, 8, -3, 1.25)])
	for k, (foot, tip) in enumerate(stakes):
		stake(pm, foot, tip, 0.05, wood(seed + k, 0.8 + 0.1 * (k % 2)))
	for z, drop, s in ((0.55, 0.06, 20), (1.02, 0.12, 30)):
		for k in range(3):
			a, b = on_stake(stakes[k], z), on_stake(stakes[k + 1], z)
			cord(pm, sag(a + np.array([0, 0.055, 0]), b + np.array([0, 0.055, 0]), drop), rope(seed + s + k))
		for k, st in enumerate(stakes):
			d = st[1] - st[0]
			lash(pm, on_stake(st, z), d, 0.1, 0.1, rope(seed + s + 10 + k), turns=0.06)
	# a rail between the first two stakes, and a second one snapped short off the third
	timber(pm, on_stake(stakes[0], 0.8) + (0, 0.06, 0), on_stake(stakes[1], 0.8) + (0, 0.06, 0), 0.06, 0.06, wood(seed + 50, 0.75),
		   over=0.08)
	a = on_stake(stakes[2], 0.78) + np.array([0, 0.06, 0])
	timber(pm, a, a + np.array([0.42, 0.02, -0.12]), 0.06, 0.06, wood(seed + 51, 0.75), over=0.06)
	# torn cloth off the top rope
	for k, (u0, u1, base, L) in enumerate(((0.15, 0.6, RED, 0.62), (0.2, 0.75, UNDYED, 0.45), (0.1, 0.55, RED, 0.7))):
		a, b = on_stake(stakes[k], 1.02) + (0, 0.07, 0), on_stake(stakes[k + 1], 1.02) + (0, 0.07, 0)
		pa = sag(a, b, 0.12, 20)
		p0, p1 = pa[int(u0 * 20)], pa[int(u1 * 20)]
		sun = [((p0 + p1) / 2 + np.array([0, 0.02, -0.3]), (0, 1, 0), 0.07)] if k == 2 else []
		tattered(pm, p0, p1, L, cloth(seed + 70 + k, base, sun), seed + 60 + 13 * k, strips=4 + k % 2, out=(0, 1, 0))
	charm(pm, on_stake(stakes[3], 1.15) + np.array([0, 0.07, 0]), 0.42, seed + 90, bones=3)
	return pm


def build_fence_b():
	pm = PanelModel(PPM)
	seed = 3500
	stakes = fence_stakes(seed, [(-1.1, 5, -4, 1.4), (-0.25, -7, 6, 1.2), (0.75, 52, 8, 1.35)])     # the last one fallen over
	for k, (foot, tip) in enumerate(stakes):
		stake(pm, foot, tip, 0.05, wood(seed + k, 0.78 + 0.1 * (k % 2)))
	# the low rope still strung, the top rope tied to the first stake and hanging loose past the second
	a, b = on_stake(stakes[0], 0.5) + (0, 0.055, 0), on_stake(stakes[1], 0.5) + (0, 0.055, 0)
	cord(pm, sag(a, b, 0.07), rope(seed + 20))
	c = on_stake(stakes[2], 0.5) + np.array([0, 0.055, 0])
	cord(pm, sag(b, c, 0.1), rope(seed + 21))
	a, b = on_stake(stakes[0], 1.0) + (0, 0.055, 0), on_stake(stakes[1], 1.0) + (0, 0.055, 0)
	pts = sag(a, b, 0.14)
	cord(pm, pts, rope(seed + 22))
	loose = [b, b + np.array([0.18, 0.02, -0.35]), b + np.array([0.3, 0.05, -0.7]), b + np.array([0.45, 0.08, -0.95])]
	cord(pm, loose, rope(seed + 23))
	for k, st in enumerate(stakes):
		for z in (0.5, 1.0) if k < 2 else (0.5,):
			lash(pm, on_stake(st, z), st[1] - st[0], 0.1, 0.1, rope(seed + 30 + k * 3 + int(z * 2)), turns=0.06)
	# a rail fallen to the ground
	timber(pm, (-0.85, 0.35, 0.03), (0.55, 0.55, 0.03), 0.06, 0.06, wood(seed + 50, 0.72), up=(0, 0, 1))
	# two cloths, one off the top rope, one caught on the loose end
	p0, p1 = pts[1], pts[4]
	tattered(pm, p0 + (0, 0.015, 0), p1 + (0, 0.015, 0), 0.5, cloth(seed + 70, RED), seed + 60, strips=5, out=(0, 1, 0))
	q0 = loose[1] + np.array([-0.08, 0.02, 0])
	tattered(pm, q0, q0 + np.array([0.22, 0.0, -0.05]), 0.34, cloth(seed + 71, UNDYED), seed + 61, strips=2, out=(0, 1, 0))
	charm(pm, on_stake(stakes[0], 1.2) + np.array([0, 0.07, 0]), 0.38, seed + 90, bones=2)
	return pm


# ------------------------------------------------------------------------------------------------------- the banner
def build_banner():
	pm = PanelModel(PPM)
	seed = 4000
	H = 3.1
	foot, top = np.array([0.0, 0.0, 0.0]), np.array([0.03, -0.02, H])
	stake(pm, foot, top, 0.06, wood(seed, 0.8), point=0.12)
	bar_z = H - 0.32
	pa, pb = np.array([0.0, 0.62, bar_z]), np.array([0.0, -0.62, bar_z])
	timber(pm, pa, pb, 0.06, 0.06, wood(seed + 1, 0.85), up=(0, 0, 1))
	lash(pm, on_stake((foot, top), bar_z), (0, 0, 1), 0.13, 0.13, rope(seed + 2), turns=0.12)
	lens = [1.35 * (0.62 + 0.38 * _hash01(j, seed + 10)) for j in range(10)]
	lens[4] = lens[5] = 1.4
	sun = [(np.array([0.06, 0.0, bar_z - 0.5]), (1, 0, 0), 0.12)]
	hanging(pm, pa + (0.055, -0.04, -0.03), pb + (0.055, 0.04, -0.03), lens, cloth(seed + 20, RED, sun), seed, wave=0.04,
			out=(1, 0, 0))
	for k, p in enumerate((pa, pb)):
		charm(pm, p + np.array([0, -0.03 * np.sign(p[1]), -0.03]), 0.45, seed + 30 + k * 5, bones=3)
	for side in (1, -1):
		tusk(pm, top + np.array([0.0, side * 0.03, -0.1]), (0.1, side * 0.55, 0.8), 0.42, 0.03, seed + 40 + side)
	lash(pm, top + np.array([0, 0, -0.12]), (0, 0, 1), 0.12, 0.12, rope(seed + 45), turns=0.1)
	for k in range(3):
		a = 2 * math.pi * k / 3 + 0.4
		d = np.array([math.cos(a), math.sin(a), 0.0])
		stake(pm, d * 0.42, d * 0.06 + np.array([0, 0, 0.55]), 0.035, wood(seed + 50 + k, 0.75), point=0.08)
	return pm


# ------------------------------------------------------------------------------------------------------- the basket
BASKET_TOP = 0.44
BASKET_BODY = [(0.22, 0.0), (0.27, 0.03), (0.3, 0.12), (0.31, 0.24), (0.3, 0.36), (0.285, BASKET_TOP)]
LID = [(0.305, 0.0), (0.305, 0.03), (0.27, 0.065), (0.16, 0.095), (0.06, 0.105)]


def build_basket():
	pm = PanelModel(PPM)
	seed = 5000
	sk.drum(pm, BASKET_BODY, wicker(seed), n=16)
	sk.drum(pm, [(0.295, BASKET_TOP - 0.05), (0.31, BASKET_TOP - 0.035), (0.31, BASKET_TOP - 0.005), (0.295, BASKET_TOP)],
			rope(seed + 1, turn=0.015), n=16)
	# two rope handles, one on each side
	for side in (1, -1):
		y = side * 0.305
		pts = [(-0.09, y, 0.3), (-0.07, y + side * 0.05, 0.36), (0.0, y + side * 0.065, 0.385), (0.07, y + side * 0.05, 0.36),
			   (0.09, y, 0.3)]
		cord(pm, [np.asarray(p) for p in pts], rope(seed + 2 + side), r=0.013)
	return pm


def build_basket_lid():
	pm = PanelModel(PPM)
	seed = 5100
	sk.drum(pm, LID, wicker(seed), n=16, t=(0, 0, BASKET_TOP))
	sk.drum(pm, [(0.035, 0.0), (0.045, 0.02), (0.045, 0.05), (0.035, 0.065)], bone(seed + 1), n=8, t=(0, 0, BASKET_TOP + 0.1))
	return pm


# ------------------------------------------------------------------------------------------------------- far models
FAR = False                                    # set by far_detail(): the builders make the low-detail twin
FAR_PPM = 32.0                                 # 3 cm texels: past 200 m one screen pixel is ~25 cm


def _thin(n):
	"""Every other index of 0..n-1, the last one kept (a grid of 3 or fewer stays whole)."""
	if n <= 3:
		return list(range(n))
	idx = list(range(0, n, 2))
	if idx[-1] != n - 1:
		idx.append(n - 1)
	return idx


@contextlib.contextmanager
def far_detail():
	"""Builders run inside this make the far twin: round sections at half their corners (never under four), timbers four
	sided, every member's ends square, lashings and charms left out, cloth grids and rope bends thinned (sheet, cord), the
	texture at FAR_PPM.
	Patches the skiff kit's module globals, which its timber / rod / drum / chain look up when called."""
	global FAR, PPM, lash
	saved = (FAR, PPM, lash, sk.ngon, sk.chamfer_rect, sk.rounded_profile, globals()["ngon"])
	ngon0 = sk.ngon

	def ngon_far(r, n=8, phase=None):
		return ngon0(r, max(4, (n // 2) // 4 * 4), phase)

	def rect_far(w, h, c=0.25):
		a, b = w / 2, h / 2
		return [(a, -b), (a, b), (-a, b), (-a, -b)]

	def profile_far(L, e, ends=(True, True), mid=()):
		return [(1.0, 0.0), (1.0, L)]

	FAR, PPM = True, FAR_PPM
	lash = lambda *a, **k: []                   # noqa: E731
	sk.ngon, sk.chamfer_rect, sk.rounded_profile = ngon_far, rect_far, profile_far
	globals()["ngon"] = ngon_far
	try:
		yield
	finally:
		FAR, PPM, lash, sk.ngon, sk.chamfer_rect, sk.rounded_profile, globals()["ngon"] = saved


def finish_far(name, build):
	"""Like skiff_models.finish on the smallest texture that fits, without the near rules (square ends and four-sided
	members are the point of a far model): returns mesh, picture and triangle count."""
	for size in TEX_SIZES:
		with far_detail():
			pm = build()
		pm.tex = size
		try:
			m, img = pm.finish(packer="skyline")
		except AssertionError:
			continue
		quadkit.panelize(m, img.size, quiet=True, name=f"{name}_far")    # the panel normals the OBJ writes
		return m, img, len(m.tris)
	raise RuntimeError(f"{name}: no texture size fits the far model")


# -------------------------------------------------------------------------------------------------------------- output
TEX_SIZES = sk.TEX_SIZES
BUILDERS = {
	"feral_hut_a": build_hut_a, "feral_hut_b": build_hut_b, "feral_fence_a": build_fence_a, "feral_fence_b": build_fence_b,
	"feral_banner": build_banner, "feral_basket": build_basket, "feral_basket_lid": build_basket_lid,
}
SURFACE = {"feral_basket": "wood", "feral_basket_lid": "wood"}
MESH_PHYSICS = ("feral_hut_a", "feral_hut_b", "feral_fence_a", "feral_fence_b", "feral_banner")    # walk-in / thin: the mesh is the collider


def centred(m, offset):
	out = Mesh(m.tris - offset, m.mat)
	out.uv = m.uv
	out.face_normals = m.face_normals
	return out


def write_model(name, m, img, physics):
	out_dir = os.path.join(ROOT, "Assets", *REL_DIR.split("/"))
	os.makedirs(out_dir, exist_ok=True)
	e = Mesh(m.tris @ sk.ENGINE_YAW.T, m.mat)
	e.uv = m.uv
	e.face_normals = np.asarray(m.face_normals) @ sk.ENGINE_YAW.T
	export.write_obj(os.path.join(out_dir, f"{name}.obj"), e, name)
	img.save(os.path.join(out_dir, f"{name}.png"))
	with open(os.path.join(out_dir, f"{name}.vmat"), "w", newline="\n") as f:
		f.write(f"// {name} - Tools/item_models/feral_camp_models.py\n" + export.vmat_text(f"{REL_DIR}/{name}.png", 0.9, 1.0, flat=False))
	start = export.VMDL.index("\t\t\t{{\n\t\t\t\t_class = \"PhysicsShapeList\"")
	end = export.VMDL.index("\t\t\t{{\n\t\t\t\t_class = \"RenderMeshList\"")
	if physics:
		phys = ("\t\t\t{{\n\t\t\t\t_class = \"PhysicsShapeList\"\n\t\t\t\tchildren =\n\t\t\t\t[\n\t\t\t\t\t{{\n"
				"\t\t\t\t\t\t_class = \"PhysicsMeshFromRender\"\n\t\t\t\t\t\tparent_bone = \"\"\n\t\t\t\t\t\tsurface_prop = \"wood\"\n"
				"\t\t\t\t\t\tcollision_tags = \"solid\"\n\t\t\t\t\t}},\n\t\t\t\t]\n\t\t\t}},\n")
		vmdl = export.VMDL[:start] + phys + export.VMDL[end:]
	else:
		vmdl = export.VMDL[:start] + export.VMDL[end:]
	with open(os.path.join(out_dir, f"{name}.vmdl"), "w", newline="\n") as f:
		f.write(vmdl.format(name=name, vmat=f"{REL_DIR}/{name}.vmat", obj=f"{REL_DIR}/{name}.obj", scale=export.IMPORT_SCALE))


def main_far(only=None, write=True):
	"""The far twins (<name>_far.*), each centred on its full model's box (the lid on the basket's), no collider. The full
	models are rebuilt for their boxes only; nothing of theirs is written."""
	near, _ = main(only=None, write=False, previews=False, quiet=True)
	written = []
	for name, b in BUILDERS.items():
		if only and name not in only:
			continue
		ref = "feral_basket" if name == "feral_basket_lid" else name
		rlo, rhi = near[ref][2], near[ref][3]
		m, img, tris = finish_far(name, b)
		lo, hi = m.bounds()
		full = near[name][4]
		print(f"{name}_far: {tris} tris ({tris / full:.0%} of {full}), texture {img.size}, "
			  f"x {lo[0]:.2f}..{hi[0]:.2f} y {lo[1]:.2f}..{hi[1]:.2f} z {lo[2]:.2f}..{hi[2]:.2f}")
		if write:
			write_model(f"{name}_far", centred(m, (rlo + rhi) / 2), img, physics=False)
			written.append(f"Assets/{REL_DIR}/{name}_far.obj")
	if written:
		sys.path.insert(0, os.path.join(ROOT, "Tools"))
		from write_blends import write_blends
		write_blends(written, "Tools/item_models/feral_camp_models.py --far")


def main(only=None, write=True, previews=True, quiet=False):
	models, sizes = {}, {}
	for name, b in BUILDERS.items():
		if only and name not in only:
			continue
		if quiet:
			with contextlib.redirect_stdout(open(os.devnull, "w")):
				m, img, rep = sk.finish(name, b)
		else:
			m, img, rep = sk.finish(name, b)
		lo, hi = m.bounds()
		models[name] = (m, img, lo, hi, rep['tris'])
		if not quiet:
			print(f"{name}: {rep['tris']} tris, texture {img.size}, x {lo[0]:.2f}..{hi[0]:.2f} y {lo[1]:.2f}..{hi[1]:.2f} z {lo[2]:.2f}..{hi[2]:.2f}")
	if quiet:
		return models, sizes
	out = {}
	for name, (m, img, lo, hi, _) in models.items():
		ref = "feral_basket" if name == "feral_basket_lid" else name
		if ref not in models:
			continue
		rlo, rhi = models[ref][2], models[ref][3]
		c = (rlo + rhi) / 2
		out[name] = (centred(m, c), img)
		if name == ref:
			s = rhi - rlo
			sizes[name] = s
			print(f"  {name}: size {s[0]:.3f} x {s[1]:.3f} x {s[2]:.3f} m, centre offset {c[0]:.3f},{c[1]:.3f},{c[2]:.3f}; "
				  f"SizesMeters (table Y, X, Z) new( {s[1]:.3f}f, {s[0]:.3f}f, {s[2]:.3f}f ); box {s[0] * 40:.1f},{s[1] * 40:.1f},{s[2] * 40:.1f}")
	if "feral_basket" in models:
		c = (models["feral_basket"][2] + models["feral_basket"][3]) / 2
		hinge = np.array([-0.305, 0.0, BASKET_TOP]) - c
		print(f"  basket lid hinge (units): {hinge[0] * 40:.3f},{hinge[1] * 40:.3f},{hinge[2] * 40:.3f}")
		if "feral_basket_lid" in models:
			lh = models["feral_basket_lid"][3]
			print(f"  basket with lid: top {(lh[2] - c[2]) * 40:.2f} u above the origin")
	if write:
		for name, (m, img) in out.items():
			write_model(name, m, img, name in MESH_PHYSICS)
		sys.path.insert(0, os.path.join(ROOT, "Tools"))
		from write_blends import write_blends
		write_blends([f"Assets/{REL_DIR}/{n}.obj" for n in out], "Tools/item_models/feral_camp_models.py")
	if previews:
		write_previews(out)
	return out, sizes


def write_previews(out):
	prev = os.path.join(HERE, "preview")
	os.makedirs(prev, exist_ok=True)
	views = []
	for name, (m, img) in out.items():
		if name == "feral_basket_lid":
			continue
		items = [(m, img)]
		if name == "feral_basket" and "feral_basket_lid" in out:
			items.append(out["feral_basket_lid"])
		views.append((f"{name} - front three-quarter", sk.render_scene(items, azimuth=35, elevation=22)))
		views.append((f"{name} - back three-quarter", sk.render_scene(items, azimuth=215, elevation=22)))
	sk.sheet(views, 4).save(os.path.join(prev, "feral_camp_pieces.png"))
	print(f"previews in {prev}")


if __name__ == "__main__":
	args = sys.argv[1:]
	if "--far" in args:
		main_far(only=[a for a in args if a != "--far"] or None)
	else:
		main(only=args or None)
