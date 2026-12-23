"""The six Clover Hills augments' worn parts and their item icons, built from four-sided panels in plain Python (no Blender).

Mark 2026-12-23 (game sheet, AugmentProg tab): "All the augments in the first 3 biomes will be mechanical external upgrades,
so like the reduced fall damage one would have a kinda brace on the heel, that kinda thing ... Can you also add unique
stylized augment item UIs for each of the 6? They shouldn't be like computer chips anymore." The sheet's External type
"Renders over clothing or armor", so every part is a scrap-tech brace sized a little wider than a clothed limb.

Each part is built in its mount's frame (PlayerAnimation.AugmentGear.cs places it on both sides of the drawn body):
origin at a joint, +z up the limb (distal joint to proximal), +x to the front of the limb, +y to the body's left; metres.

  name               mount      origin           what it is
  impact_heels       heel       ankle joint      a shock pad behind the heel on a piston and two struts, an ankle cuff
  quickstep          ankle      ankle joint      an ankle cuff, a piston strut down each side to a strap over the foot
  spring_legs        calf       ankle joint      two calf cuffs and a brass coil spring with its guide rod behind the calf
  endurance_assist   quad       knee joint       hinge discs at the knee, side struts up the thigh, two thigh cuffs, a front plate
  charge             shoulder   shoulder joint   a domed ram plate over the shoulder with a ram bar along its top, an arm strap
                                                 (sided: charge_l / charge_r, the plate on the outside of each arm)
  quickdraw          upperArm   elbow joint      two upper-arm cuffs, a draw-assist piston along the back, a cable spool each side

Written to Assets/models/player/augment_gear/<name>/<name>(_l|_r).obj / .png / .vmat / .vmdl (256 px per metre, like
players and weapons; import_scale 40; no collision), and the item icons to Assets/ui/items/augment_<id>.png (256 px, 255
colours plus clear, rendered like Tools/item_icons/render_item_icon.py). Previews go to --preview (default /tmp).

The Strata Battery (Mark 2026-12-23: "Before a player can be augmented they need to install their power source, maybe it's
some like augment battery of sorts that runs on strata") is an icon only (ICONS below): a steel-capped cell with a caged
blue strata crystal core, brass bands and two terminals. It has no body mount, so no model is written for it.

Run from the repo root:  python Tools/item_models/augment_gear_models.py [--preview DIR] [--only NAME]
(--only builds that one entry, e.g. --only strata_battery, and leaves every other file alone.)
"""
import math
import os
import sys

import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, HERE)

import quadkit  # noqa: E402
from itemgen import export, preview  # noqa: E402
from itemgen import quad_mushroom as Q  # noqa: E402
from itemgen.mesh import basis_from_dir  # noqa: E402

REL_DIR = "models/player/augment_gear"
PPM = 256.0                                    # players / weapons / entities texel density (MODEL_RULES.md)
KEY = (255, 0, 255)                            # icon background, keyed out

VMDL = export.VMDL[:export.VMDL.index("\t\t\t{{\n\t\t\t\t_class = \"PhysicsShapeList\"")] + \
	export.VMDL[export.VMDL.index("\t\t\t{{\n\t\t\t\t_class = \"RenderMeshList\""):]

# ---------------------------------------------------------------- paints (scrap tech: Clover Hills)
STEEL = [(118, 116, 110), (132, 129, 121), (104, 102, 98), (124, 120, 112)]
RUST = [(132, 82, 52), (150, 96, 60), (116, 72, 46), (142, 90, 58)]
LEATHER = [(98, 66, 42), (110, 76, 48), (88, 58, 38), (104, 70, 44)]
BRASS = [(176, 140, 70), (194, 158, 84), (160, 124, 60), (186, 150, 78)]
RUBBER = [(54, 52, 50), (62, 60, 57), (48, 46, 45)]
RED = [(150, 46, 36), (168, 56, 42), (136, 40, 32)]            # Charge!'s painted ram bar
STRATA = [(58, 120, 230), (84, 152, 246), (44, 98, 204), (104, 172, 252)]   # charged strata crystal (the HUD bar's blue)


def steel(seed):
	return Q.flat_paint(STEEL, seed, scale=30.0, amt=0.05, speckle=(150, 96, 60), density=0.04)


def rust(seed):
	return Q.flat_paint(RUST, seed, scale=34.0, amt=0.06, speckle=(118, 116, 110), density=0.05)


def leather(seed):
	return Q.flat_paint(LEATHER, seed, scale=50.0, amt=0.05, streak=(1.0, 1.0, 0.3))


def brass(seed):
	return Q.flat_paint(BRASS, seed, scale=40.0, amt=0.04)


def rubber(seed):
	return Q.flat_paint(RUBBER, seed, scale=60.0, amt=0.04)


def red(seed):
	return Q.flat_paint(RED, seed, scale=36.0, amt=0.05, speckle=(118, 116, 110), density=0.06)


def strata(seed):
	return Q.flat_paint(STRATA, seed, scale=26.0, amt=0.06, speckle=(196, 226, 255), density=0.05)


# ---------------------------------------------------------------- parts
def _M(R=None, t=(0, 0, 0), scale=(1.0, 1.0, 1.0)):
	"""4x4: scale (per axis, in the part's own frame), then rotate, then move."""
	M = np.eye(4)
	R = np.eye(3) if R is None else np.asarray(R, float)
	M[:3, :3] = R @ np.diag(scale)
	M[:3, 3] = t
	return M


def cuff(pm, rng, z0, z1, rx, ry, thick, field, cx=0.0, cy=0.0, cols=16):
	"""A band round the limb (+z): inner radius 1 scaled to (rx, ry), `thick` deep, from z0 to z1, softened edges."""
	h = z1 - z0
	t = thick / max(rx, ry)
	e = min(0.3 * h, 0.4 * thick)
	loop = [(1.0, z0 + e), (1.0 + 0.35 * t, z0), (1.0 + 0.65 * t, z0), (1.0 + t, z0 + e),
			(1.0 + t, z1 - e), (1.0 + 0.65 * t, z1), (1.0 + 0.35 * t, z1), (1.0, z1 - e)]
	parts = Q.add_band(pm, rng, loop, field, cols=cols, bulge=0.02)
	PM_move(parts, _M(t=(cx, cy, 0.0), scale=(rx, ry, 1.0)))
	return parts


def PM_move(parts, M):
	for p in parts:
		p["M"] = M @ p["M"]


def rod(pm, rng, p0, p1, radius, field, sides=8, squash=(1.0, 1.0)):
	"""A round rod from p0 to p1 (ends rounded and closed by grids). squash scales its cross-section (a flat bar)."""
	p0, p1 = np.asarray(p0, float), np.asarray(p1, float)
	d = p1 - p0
	L = float(np.linalg.norm(d))
	parts = Q.add_rod(pm, rng, L, radius, field, sides=sides)          # along +x from 0 to L
	R = basis_from_dir(d / L)                                         # +z -> d
	to_z = np.array([[0, 0, -1.0], [0, 1.0, 0], [1.0, 0, 0]])         # +x -> +z (and the bar's cross axes -> x / y)
	PM_move(parts, _M(R @ to_z, p0, scale=(1.0, squash[1], squash[0])))
	return parts


def lump(pm, rng, centre, r, squash, field, cols=12, R=None):
	parts = Q.add_lump(pm, rng, r, squash, field, cols=cols)
	PM_move(parts, _M(R, centre))
	return parts


def _ring(c, n1, n2, r, ang):
	return [c + r * (math.cos(a) * n1 + math.sin(a) * n2) for a in ang]


def sweep(pm, rng, path, radius, field, sides=8):
	"""A round tube along `path` (points, metres) - rings carried along by parallel transport - with rounded ends closed
	by grids. Rings run in the direction of travel with their corners counter-clockwise about it, the PanelModel.skin
	convention, so the panels face out."""
	P = [np.asarray(p, float) for p in path]
	T = []
	for i in range(len(P)):
		a, b = P[max(0, i - 1)], P[min(len(P) - 1, i + 1)]
		t = b - a
		T.append(t / np.linalg.norm(t))
	R0 = basis_from_dir(T[0])
	n1, n2 = R0[:, 0], R0[:, 1]
	frames = []
	for i, t in enumerate(T):
		if i > 0:
			n1 = n1 - t * (n1 @ t)
			n1 /= np.linalg.norm(n1)
			n2 = np.cross(t, n1)
		frames.append((n1.copy(), n2.copy()))
	ang = 2 * math.pi * (np.arange(sides) + 0.5) / sides
	rings = []
	t0, (a1, a2) = T[0], frames[0]
	rings.append(_ring(P[0] - t0 * radius * 0.42, a1, a2, radius * 0.5, ang))
	rings.append(_ring(P[0] - t0 * radius * 0.17, a1, a2, radius * 0.86, ang))
	for p, (f1, f2) in zip(P, frames):
		rings.append(_ring(p, f1, f2, radius, ang))
	t1, (b1, b2) = T[-1], frames[-1]
	rings.append(_ring(P[-1] + t1 * radius * 0.17, b1, b2, radius * 0.86, ang))
	rings.append(_ring(P[-1] + t1 * radius * 0.42, b1, b2, radius * 0.5, ang))
	g = np.array([r + [r[0]] for r in rings])
	return [pm.skin(g, field), pm.cap(g[0, :-1][::-1], -t0, field, up=tuple(-t0)), pm.cap(g[-1, :-1], t1, field, up=tuple(t1))]


def helix(c0, axis, radius, z0, z1, turns, per_turn=12):
	"""Points of a coil round the line c0 + axis * z, from z0 to z1."""
	axis = np.asarray(axis, float) / np.linalg.norm(axis)
	R = basis_from_dir(axis)
	n1, n2 = R[:, 0], R[:, 1]
	n = int(turns * per_turn) + 1
	pts = []
	for i in range(n):
		s = i / (n - 1)
		a = 2 * math.pi * turns * s
		pts.append(np.asarray(c0, float) + axis * (z0 + (z1 - z0) * s) + radius * (math.cos(a) * n1 + math.sin(a) * n2))
	return pts


def mirror_y(parts):
	"""The other side's build of a sided part: y -> -y. A reflection turns every triangle inside out, so build() reverses
	the winding afterwards (unflip)."""
	F = np.diag([1.0, -1.0, 1.0, 1.0])
	for p in parts:
		p["M"] = F @ p["M"]


# ---------------------------------------------------------------- the six
def impact_heels(pm, rng):
	"""Feet / Heel: a sprung shock pad behind and under the heel, on a centre piston and two side struts up to an ankle cuff."""
	parts = []
	parts += cuff(pm, rng, 0.045, 0.078, 0.060, 0.056, 0.012, leather(11), cx=-0.006)
	parts += lump(pm, rng, (-0.062, 0.0, -0.058), 0.036, (1.05, 1.25, 0.55), rubber(12))          # the pad
	parts += rod(pm, rng, (-0.06, 0.0, -0.052), (-0.074, 0.0, 0.0), 0.014, steel(13))               # piston body
	parts += rod(pm, rng, (-0.074, 0.0, 0.0), (-0.068, 0.0, 0.058), 0.008, brass(14))               # piston rod
	for s in (-1, 1):
		parts += rod(pm, rng, (-0.05, 0.034 * s, -0.05), (-0.03, 0.05 * s, 0.056), 0.007, rust(15 + s))
	parts += rod(pm, rng, (-0.074, -0.048, -0.046), (-0.074, 0.048, -0.046), 0.008, rust(18))       # cross bar under the pad
	return parts


def quickstep(pm, rng):
	"""Feet / Ankle: an ankle cuff with a piston strut down each side to a strap over the foot."""
	parts = []
	parts += cuff(pm, rng, 0.07, 0.102, 0.062, 0.058, 0.012, leather(21))
	# the strap over the instep: a band round the foot's own length (x), in front of the ankle
	strap = Q.add_band(pm, rng, [(1.0, -0.013), (1.12, -0.016), (1.12, 0.016), (1.0, 0.013)], leather(22), cols=16, bulge=0.02)
	to_x = np.array([[0, 0, 1.0], [0, 1.0, 0], [-1.0, 0, 0]])                                      # +z -> +x
	PM_move(strap, _M(to_x, (0.07, 0.0, -0.04), scale=(0.046, 0.054, 1.0)))
	parts += strap
	for s in (-1, 1):
		parts += lump(pm, rng, (0.0, 0.07 * s, 0.0), 0.02, (1.0, 0.55, 1.0), steel(23))            # ankle knuckle
		parts += rod(pm, rng, (-0.004, 0.068 * s, 0.09), (0.03, 0.064 * s, 0.0), 0.011, steel(24))   # piston body
		parts += rod(pm, rng, (0.03, 0.064 * s, 0.0), (0.066, 0.06 * s, -0.04), 0.0065, brass(25))   # piston rod
	return parts


def spring_legs(pm, rng):
	"""Legs / Calves: two calf cuffs and a brass coil spring on a guide rod behind the calf."""
	parts = []
	parts += cuff(pm, rng, 0.105, 0.138, 0.072, 0.066, 0.012, leather(31), cx=-0.006)
	parts += cuff(pm, rng, 0.30, 0.336, 0.094, 0.084, 0.012, leather(32), cx=-0.018)
	ax_x = -0.128
	parts += sweep(pm, rng, helix((ax_x, 0.0, 0.0), (0, 0, 1), 0.022, 0.15, 0.30, 6, 12), 0.0055, brass(33))
	parts += rod(pm, rng, (ax_x, 0.0, 0.135), (ax_x, 0.0, 0.318), 0.0065, steel(34))                 # guide rod
	parts += rod(pm, rng, (-0.082, 0.0, 0.122), (ax_x, 0.0, 0.142), 0.010, rust(35))                  # lower mount
	parts += rod(pm, rng, (-0.116, 0.0, 0.318), (ax_x, 0.0, 0.31), 0.010, rust(36))                   # upper mount
	parts += lump(pm, rng, (ax_x, 0.0, 0.145), 0.03, (1.0, 1.0, 0.3), steel(37))                      # spring seats
	parts += lump(pm, rng, (ax_x, 0.0, 0.305), 0.03, (1.0, 1.0, 0.3), steel(38))
	return parts


def endurance_assist(pm, rng):
	"""Legs / Quads: hinge discs at the knee, a strut up each side of the thigh, two thigh cuffs and a front plate."""
	parts = []
	parts += cuff(pm, rng, 0.085, 0.12, 0.088, 0.082, 0.012, leather(41))
	parts += cuff(pm, rng, 0.32, 0.36, 0.104, 0.098, 0.012, leather(42), cx=-0.004)
	for s in (-1, 1):
		parts += lump(pm, rng, (0.0, 0.088 * s, 0.0), 0.03, (1.0, 0.45, 1.0), steel(43))            # knee hinge
		parts += rod(pm, rng, (0.0, 0.09 * s, 0.0), (0.0, 0.108 * s, 0.34), 0.0095, rust(44))         # side strut
	parts += rod(pm, rng, (0.104, 0.0, 0.11), (0.116, 0.0, 0.33), 0.034, steel(45), squash=(0.28, 1.0))  # front plate
	parts += rod(pm, rng, (0.03, 0.09, 0.02), (0.102, 0.03, 0.14), 0.006, brass(46))                 # assist cable
	parts += rod(pm, rng, (0.03, -0.09, 0.02), (0.102, -0.03, 0.14), 0.006, brass(47))
	return parts


def charge(pm, rng):
	"""Arm / Shoulders, the left build: a domed ram plate over the outside of the shoulder, a red ram bar along its top
	(its front end a blunt ram head), and a strap round the upper arm that holds it."""
	parts = []
	parts += lump(pm, rng, (0.0, 0.03, 0.022), 0.084, (1.15, 0.9, 0.62), steel(51))                  # the dome
	parts += rod(pm, rng, (-0.08, 0.055, 0.07), (0.084, 0.055, 0.07), 0.017, red(52))                # ram bar
	parts += lump(pm, rng, (0.094, 0.055, 0.064), 0.032, (0.8, 1.0, 1.0), rust(53))                  # ram head
	parts += cuff(pm, rng, -0.105, -0.075, 0.06, 0.058, 0.011, leather(54))
	parts += rod(pm, rng, (0.0, 0.07, -0.08), (0.0, 0.075, -0.02), 0.009, rust(55), squash=(0.5, 1.0))  # strap to the plate
	return parts


def quickdraw(pm, rng):
	"""Arm / Upper: two upper-arm cuffs, a draw-assist piston along the back of the arm and a cable spool on each side."""
	parts = []
	parts += cuff(pm, rng, 0.05, 0.08, 0.056, 0.054, 0.011, leather(61))
	parts += cuff(pm, rng, 0.20, 0.235, 0.064, 0.06, 0.011, leather(62))
	parts += rod(pm, rng, (-0.068, 0.0, 0.066), (-0.078, 0.0, 0.15), 0.012, steel(63))               # piston body
	parts += rod(pm, rng, (-0.078, 0.0, 0.15), (-0.076, 0.0, 0.218), 0.0068, brass(64))              # piston rod
	for s in (-1, 1):
		parts += lump(pm, rng, (-0.01, 0.07 * s, 0.14), 0.022, (1.0, 0.5, 1.0), steel(65))         # spool
		parts += rod(pm, rng, (-0.01, 0.072 * s, 0.14), (-0.07, 0.03 * s, 0.07), 0.0045, brass(66))  # cable
	return parts


def strata_battery(pm, rng):
	"""Power core (icon only): a steel-capped cell round an eight-sided blue strata crystal, four rust cage bars, a brass band
	round the middle, a leather strap at the foot and two terminals on top (one capped red)."""
	parts = []
	parts += rod(pm, rng, (0.0, 0.0, -0.005), (0.0, 0.0, 0.04), 0.056, steel(71), sides=12)          # foot cap
	parts += rod(pm, rng, (0.0, 0.0, 0.135), (0.0, 0.0, 0.178), 0.056, steel(72), sides=12)          # head cap
	parts += rod(pm, rng, (0.0, 0.0, 0.025), (0.0, 0.0, 0.15), 0.042, strata(73), sides=8)            # the crystal
	for i in range(4):
		a = math.pi / 4 + i * math.pi / 2
		c, d = 0.05 * math.cos(a), 0.05 * math.sin(a)
		parts += rod(pm, rng, (c, d, 0.03), (c, d, 0.145), 0.0065, rust(74 + i))                     # cage bars
	parts += cuff(pm, rng, 0.079, 0.095, 0.05, 0.05, 0.007, brass(78))                               # middle band
	parts += cuff(pm, rng, 0.004, 0.026, 0.057, 0.057, 0.006, leather(79))                           # strap at the foot
	parts += rod(pm, rng, (0.026, 0.0, 0.17), (0.026, 0.0, 0.222), 0.011, brass(80))                 # terminals
	parts += rod(pm, rng, (-0.026, 0.0, 0.17), (-0.026, 0.0, 0.222), 0.011, brass(81))
	parts += lump(pm, rng, (-0.026, 0.0, 0.226), 0.016, (1.0, 1.0, 0.6), red(82))
	return parts


# Item icons with no worn part: (builder, icon (azimuth, elevation), augment id, seed)
ICONS = {
	"strata_battery": (strata_battery, (30.0, 24.0), "augment_strata_battery", 2390),
}


# (builder, mount, sided, icon (azimuth, elevation), augment id)
MODELS = {
	"impact_heels": (impact_heels, False, (215.0, 18.0), "augment_impact_heels"),
	"quickstep": (quickstep, False, (40.0, 22.0), "augment_quickstep"),
	"spring_legs": (spring_legs, False, (240.0, 14.0), "augment_spring_legs"),
	"endurance_assist": (endurance_assist, False, (35.0, 16.0), "augment_endurance_assist"),
	"charge": (charge, True, (130.0, 30.0), "augment_charge"),
	"quickdraw": (quickdraw, False, (235.0, 16.0), "augment_quickdraw"),
}


def build(name, fn, seed, mirror=False):
	for size in (128, 256, 512):                 # the smallest texture the panels fit
		rng = np.random.default_rng(seed)
		pm = Q.PanelModel(PPM, (size, size))
		parts = fn(pm, rng)
		if mirror:
			mirror_y(parts)
		try:
			m, img = pm.finish()
			break
		except AssertionError:
			continue
	if mirror:
		m.tris = m.tris[:, ::-1].copy()                                   # unflip: the reflection turned the panels inward
		m.uv = m.uv[:, ::-1].copy()
	start, left, sharpest = quadkit.settle_peaks(m)
	rep = quadkit.panelize(m, img.size, name=name, quiet=True)
	return m, img, dict(peaks_before=start, peaks_left=left, sharpest=round(sharpest, 1), **{k: rep[k] for k in ("panels", "standalone", "whole_pixel_panels") if k in rep})


def write_model(name, m, img):
	out_dir = os.path.join(ROOT, "Assets", *REL_DIR.split("/"), name.rsplit("_", 1)[0] if name.endswith(("_l", "_r")) else name)
	os.makedirs(out_dir, exist_ok=True)
	rel = f"{REL_DIR}/{os.path.basename(out_dir)}"
	export.write_obj(os.path.join(out_dir, f"{name}.obj"), m, name)
	img.save(os.path.join(out_dir, f"{name}.png"))
	with open(os.path.join(out_dir, f"{name}.vmat"), "w", newline="\n") as f:
		f.write(export.vmat_text(f"{rel}/{name}.png", 0.75, 1.0, flat=False))
	with open(os.path.join(out_dir, f"{name}.vmdl"), "w", newline="\n") as f:
		f.write(VMDL.format(name=name, vmat=f"{rel}/{name}.vmat", obj=f"{rel}/{name}.obj", scale=export.IMPORT_SCALE))


def write_icon(m, img, augment_id, azimuth, elevation):
	big = preview.render(m, img, size=512, azimuth=azimuth, elevation=elevation, bg=KEY, margin=0.06)
	rgba = np.dstack([np.asarray(big), np.full(big.size[::-1], 255, np.uint8)])
	rgba[(rgba[..., :3] == KEY).all(-1)] = 0
	icon = Image.fromarray(rgba, "RGBA").resize((256, 256), Image.LANCZOS)
	alpha = np.asarray(icon)[..., 3]
	pal = icon.convert("RGB").quantize(255, method=Image.Quantize.MEDIANCUT)
	idx = np.asarray(pal).copy()
	idx[alpha < 128] = 255
	out = Image.fromarray(idx, "P")
	out.putpalette(pal.getpalette()[:255 * 3] + [0, 0, 0])
	path = os.path.join(ROOT, "Assets", "ui", "items", f"{augment_id}.png")
	out.save(path, transparency=255)
	return path


def main():
	prev_dir = "/tmp/augment_gear_preview"
	if "--preview" in sys.argv:
		prev_dir = sys.argv[sys.argv.index("--preview") + 1]
	only = sys.argv[sys.argv.index("--only") + 1] if "--only" in sys.argv else None
	os.makedirs(prev_dir, exist_ok=True)
	views = []
	for name, (fn, (az, el), augment_id, seed) in ICONS.items():
		if only and name != only:
			continue
		m, img, rep = build(name, fn, seed)
		lo, hi = m.bounds()
		print(f"{name} (icon only): {len(m.tris)} tris, z {lo[2]:.3f}..{hi[2]:.3f} m, texture {img.size}, {rep}")
		print("  icon", write_icon(m, img, augment_id, az, el))
		views.append((name, preview.render(m, img, azimuth=az, elevation=el)))
		views.append((f"{name} side", preview.render(m, img, azimuth=90.0, elevation=10.0)))
	for i, (name, (fn, sided, (az, el), augment_id)) in enumerate(MODELS.items()):
		seed = 2300 + i
		if only and name != only:
			continue
		builds = [(f"{name}_l", False), (f"{name}_r", True)] if sided else [(name, False)]
		for out_name, mirror in builds:
			m, img, rep = build(out_name, fn, seed, mirror)
			write_model(out_name, m, img)
			lo, hi = m.bounds()
			print(f"{out_name}: {len(m.tris)} tris, x {lo[0]:.3f}..{hi[0]:.3f}  y {lo[1]:.3f}..{hi[1]:.3f}  z {lo[2]:.3f}..{hi[2]:.3f} m, "
				  f"texture {img.size}, {rep}")
			if not mirror:
				print("  icon", write_icon(m, img, augment_id, az, el))
				views.append((f"{out_name}", preview.render(m, img, azimuth=az, elevation=el)))
				views.append((f"{out_name} front", preview.render(m, img, azimuth=0.0, elevation=10.0)))
				views.append((f"{out_name} side", preview.render(m, img, azimuth=90.0, elevation=10.0)))
	preview.contact_sheet(views, cols=3).save(os.path.join(prev_dir, "sheet_augment_gear.png"))
	print(f"previews in {prev_dir}")


if __name__ == "__main__":
	main()
