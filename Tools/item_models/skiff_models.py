"""The Skiff, built from four-sided panels in plain Python (no Blender) - Mark 2026-12-15.

Mark: "I'm not a big fan of the shape and design of the skiff. It should look more like this, with the wing matching the
slope of the boat. The wings should be folded toward the bow when not in use, when driving forward they should be at like.
65 degree angle from perfectly perpendicular, more on the back side. When the boat turns left or right it should be from
the left wing coming forward to be more perpendicular or the right wing doing that ... I want it to keep the levite core
but I don't think it should look like a flower. The Levite Drive is a primitive, compact mechanical propulsion module
mounted underneath the Skiff. It should have a shallow, circular profile ... a stationary wooden outer frame surrounding a
rotating inner assembly. Four to six radial wooden arms hold irregular chunks of raw, bismuth-inspired Levite, secured
with rope. Scrap metal is used for the central axle and bearings, bone for locking pins and bushings ... A hand crank
accessible from the deck initiates rotation ... A mechanical brake slows the assembly when shutting down ... Raw Levite
should retain its irregular, iridescent crystalline appearance."

The look:
  - a double-ended plank boat (Viking faering-like): flat narrow bottom, flared sides, the sheer rising to a stem post at
    the bow and a lower stern post, the deck at z 0 inside a gunwale; under it a wooden ribcage (Mark 2026-12-18) in place of the old sled runners: a keel
    spine fore and aft of the drive, curved ribs from the spine to the flat bottom and a stringer down each side;
  - a wing on each side, hinged at the gunwale's outer edge amidships. Each wing lies in the plane of the flared side under
    it ("the wing matching the slope of the boat") and swings in that plane about the side's normal: folded it points to
    the bow and lies flush under the flared side (stowed; mostly hidden from above), perpendicular it rises up and out along the slope, swept 65 degrees it points aft;
  - the Levite Drive under the middle of the hull: a shallow disc. Stationary: an eight-timber wooden ring lashed at the
    joints, four hangers to the hull bottom, a crossed lower yoke with a scrap-metal bearing and a bone bushing.
    Rotating: a scrap-metal axle, a wooden hub with a brake drum on top, five radial arms each holding an irregular stepped
    (bismuth hopper) levite chunk lashed on with rope, bone locking pins through the arms;
  - on the deck amidships, straight over the axle: the crank housing (part of the drive frame) with the crank on top
    (turns about the vertical axis, a bone clutch collar under it) and the brake lever beside it; under the hull the brake
    shoe on its arm against the drum. Crank, brake lever and brake shoe are separate models so they can move on their own;
  - the steering post and T-bar tiller at the stern as before (same places), and the construction trestles.

Every part is a prism (a ring of corners swept along a line, rounded off at both ends and closed by quadkit.grid_cap
grids), a closed sweep, or the hull's own station grid; every panel takes a whole-pixel rectangle of its model's own
texture at the environment density (128 px/m) and is painted by where each pixel lands (MODEL_RULES.md).

Writes Assets/models/vehicles/skiff/ (each .obj + .png + .vmat + .vmdl; no physics in the vmdls - the prefab's boxes are
the colliders; main() asks Tools/write_blends.py for the .blend beside each, which needs Blender and otherwise names
the skipped files):
    skiff_hull_v2          hull, gunwale, stem / stern posts, the ribcage, wing hinge blocks               (Part_Platform)
    skiff_wing_l_v2 / _r   one wing each, origin = the hinge pin, local X = span, local Y = chord toward the leading edge,
                           local Z = the hinge axis (the side's normal: outward on the left wing, inward on the right one)
    skiff_supports_v2      the construction trestles and props                                        (Part_Supports)
    skiff_column_v2        the steering post, origin at its foot on the deck                          (Part_SteerColumn)
    skiff_tiller_v2        the T-bar, origin = its pivot on the post top                              (Tiller)
    skiff_drive_frame_v2   the drive's stationary ring, hangers, yoke, bearings and the crank housing on the deck,
                           origin = the middle of the deck top                                        (Part_DriveModule)
    skiff_drive_rotor_v2   the rotating inner assembly, origin on the axle at the arms' height        (Rotor, spins about Z)
    skiff_crank_v2         the hand crank, origin on its shaft at the housing top                     (Crank, turns about Z)
    skiff_brake_lever_v2   the brake lever, origin = its pivot on the deck                            (BrakeLever)
    skiff_brake_shoe_v2    the brake shoe and its arm, origin = its pivot under the hull             (BrakeShoe)
    skiff_washstrake1_v2   the Bigger Hull upgrade: a plank lashed on each gunwale, origin as the hull (Upgrade_Washstrake_1)
    skiff_washstrake2_v2   the Even Bigger Hull upgrade: a second plank on posts above it            (Upgrade_Washstrake_2)
    skiff_grapple_eye_v2   the quick-grapple eye bolt, origin = its foot on the gunwale top  (QuickGrapple_L / _R)
and preview sheets in Tools/item_models/preview/skiff_v2_*.png. The prefab (Assets/prefabs/build/vehicle_skiff.prefab) is
edited by hand; the numbers it takes from here (child positions, the wing hinge frames, the deck collider widths) are
printed at the end of a run (`layout()`).

Model frame: metres, +X = bow, +Y = left (port), +Z = up, origin = the middle of the deck top (the prefab root).
Run from the repo root:  python Tools/item_models/skiff_models.py
"""
import math
import os
import sys

import numpy as np
from PIL import Image, ImageDraw

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, HERE)

import quadkit  # noqa: E402
from itemgen import export  # noqa: E402
from itemgen.mesh import Mesh, rot_matrix  # noqa: E402
from itemgen.quad_mushroom import PanelModel, M4, apply, smoothstep  # noqa: E402

vn = quadkit.vnoise
REL_DIR = "models/vehicles/skiff"
PPM = 128.0                                   # environment texel density (MODEL_RULES.md): a vehicle is part of the world
VERSION = "v2"

# ------------------------------------------------------------------------------------------------ dimensions (metres)
X_STERN, X_BOW = -3.75, 4.0                   # the hull's two ends (the stem post reaches a little further)
X_WIDE = -0.25                                # widest point of the hull
HALF_BEAM = 1.5                               # 3 m over the gunwales (Mark 2026-12-13: 8 m x 3 m)
GUNWALE_W = 0.09                              # the gunwale's width on top
# the ribcage under the hull (Mark 2026-12-18: "Instead of like sleigh rails on the skiff can you make the bottom of the boat
# have like wooden ribcage kinds? It'll just kinds tip over when it's not in use.. for now and that's ok."): a keel spine
# fore and aft of the Levite Drive with curved ribs from the spine up to the hull's flat bottom, a stringer down each side
KEEL_BOTTOM = -0.85                           # unchanged: the lowest point, the prefab's HoverHullBottomMeters
SPINE_W, SPINE_H = 0.14, 0.12
SPINE_IN, SPINE_FLAT = 0.9, 2.3               # each spine starts clear of the drive (frame radius 0.76), flat out to 2.3 m
SPINE_END = (3.3, -3.15)                      # where the bow and stern spines curve up into the hull's keel line
RIB_X = (0.98, 1.55, 2.1, 2.6)                # rib stations, the same fore and aft (mirrored)
RIB_W, RIB_H = 0.085, 0.07                    # rib section: depth in the rib's plane, thickness fore and aft
RIB_TOP, RIB_BULGE = 0.80, 0.95               # where a rib meets the bottom, and its widest, as fractions of the chine
SUPPORT_LIFT = 0.5                            # the trestles hold the spine this far off the ground while it is built
TRESTLE_X = (-1.9, 1.9)                       # one under each spine
TRESTLE_HALF = 1.34
COL_X, POST_TOP = -2.2, 0.97                  # the steering post (unchanged)
SEAT_X = -2.65
DECK_CUTS = (-3.6, -2.8, -1.6, 1.2, 2.4, 3.4)  # the five deck collider slabs (x), as before

# the Levite Drive (under the middle of the hull, axis = model Z through the origin)
DRIVE_Z = -0.58                               # the arms' plane: the rotor's origin
RING_R, RING_W, RING_H = 0.69, 0.11, 0.12     # the wooden ring: centre radius of its timbers, their section
ARM_R0, ARM_R1, ARMS = 0.10, 0.50, 5
CHUNK_R = 0.46                                # where each levite chunk sits on its arm
HUB_R, DRUM_R = 0.12, 0.17
DRUM_Z0, DRUM_Z1 = -0.505, -0.45              # the brake drum on top of the hub (model z)
AXLE_TOP = 0.08
HOUSING = (0.0, 0.0)                          # the crank housing on the deck, over the axle
HOUSING_TOP = 0.62
CRANK_ARM = 0.36
BRAKE_LEVER_POS = (0.40, -0.32, 0.0)          # the lever's pivot on the deck (ahead and to the right of the crank)
BRAKE_PIVOT = (0.33, 0.0, -0.40)              # the shoe arm's pivot block under the hull bottom

# the wings
WING_X = 0.15                                 # hinge station
WING_SPAN, WING_CHORD, WING_TIP_CHORD, WING_T = 2.3, 0.85, 0.45, 0.06
WING_CLOTH_T = 0.018                          # Mark 2026-12-15: the wings are cloth on the wooden frame, not planks
WING_SWEEP_DRIVE = 65.0                       # Mark: 65 degrees from perpendicular toward the stern while driving


# ------------------------------------------------------------------------------------------------------ hull shape
def half_beam(x):
	"""Gunwale half width: widest at X_WIDE, fuller toward the stern than toward the bow."""
	if x <= X_WIDE:
		u, k = (X_WIDE - x) / (X_WIDE - X_STERN), 0.45
	else:
		u, k = (x - X_WIDE) / (X_BOW - X_WIDE), 0.62
	return max(0.07, HALF_BEAM * max(0.0, 1.0 - min(1.0, u) ** 2) ** k)


def sheer(x):
	"""Gunwale top above the deck: 0.18 amidships, rising to the stem (0.68) and the stern (0.5)."""
	b = smoothstep(1.0, X_BOW, np.float64(x)) ** 1.6
	s = smoothstep(-2.4, X_STERN, np.float64(x)) ** 1.6
	return float(0.18 + 0.5 * b + 0.32 * s)


def keel(x):
	"""The bottom's lowest line: -0.40 amidships, rocker up to -0.06 at the bow and -0.16 at the stern."""
	b = smoothstep(0.8, X_BOW, np.float64(x)) ** 1.5
	s = smoothstep(-1.8, X_STERN, np.float64(x)) ** 1.5
	return float(-0.40 + 0.34 * b + 0.24 * s)


def chine_half(x):
	return 0.42 * half_beam(x)


def deck_half(x):
	"""Where the deck meets the gunwale's inner wall (the wall leans in a little; it keeps its slope as the end decks
	rise to the gunwale, so its panels stay flat)."""
	gw = min(GUNWALE_W, 0.3 * half_beam(x))
	return max(0.02, half_beam(x) - gw - 0.025 - 0.14 * (sheer(x) - deck_z(x)))


SIDE_T = (0.0, 0.12, 0.3, 0.5, 0.7, 0.88, 1.0)          # corners down the side, gunwale (0) to chine (1)
SIDE_BULGE = 0.035


def side_point(x, t):
	"""A point on the left side t of the way from the gunwale's outer top edge to the chine (bulging out a little)."""
	B, C = half_beam(x), chine_half(x)
	zg, zc = sheer(x), chine_z(x)
	y, z = B + (C - B) * t, zg + (zc - zg) * t
	dy, dz = C - B, zc - zg
	L = math.hypot(dy, dz)
	ny, nz = dz / L, -dy / L                    # outward (y > 0 side): (dz, -dy) points out and down
	if ny < 0:
		ny, nz = -ny, -nz
	k = SIDE_BULGE * math.sin(math.pi * t) * min(1.0, B / 0.6)
	return y + ny * k, z + nz * k


def deck_z(x):
	"""The deck is at z 0; in the last half metre at each end it rises to the gunwale (a short end deck), so the hull's
	end is a plain convex loop that a grid closes."""
	r = smoothstep(X_BOW - 0.95, X_BOW - 0.12, np.float64(x)) + smoothstep(X_STERN + 0.8, X_STERN + 0.12, np.float64(x))
	return float(r) * (sheer(x) - 0.012)


def chine_z(x):
	"""The chine sits a little above the keel (a shallow V bottom), less so where the bottom narrows."""
	return keel(x) + 0.06 * min(1.0, chine_half(x) / 0.6)


def section(x):
	"""The hull's closed loop at station x: 24 corners in four runs of six (top, right side, bottom, left side), so the
	two ends can be closed by a 6 x 6 grid (quadkit.grid_cap). Starts on the left gunwale's outer top edge."""
	B, D, zg = half_beam(x), deck_half(x), sheer(x)
	gw = min(GUNWALE_W, 0.3 * B)
	C, zk = chine_half(x), keel(x)
	zc = chine_z(x)
	dz = deck_z(x)
	top = [(B, zg), (B - gw, zg), (D, dz), (0.0, dz), (-D, dz), (-(B - gw), zg), (-B, zg)]
	right = [(-side_point(x, t)[0], side_point(x, t)[1]) for t in SIDE_T[1:]]
	bottom = [(-C + 2 * C * s, zk + (zc - zk) * abs(2 * s - 1)) for s in np.linspace(0, 1, 7)[1:]]
	left = [side_point(x, t) for t in SIDE_T[::-1][1:-1]]
	loop = top + right + bottom + left
	assert len(loop) == 24
	return loop


def side_plane(x):
	"""The left side's plane at station x: (a point on the gunwale's outer edge, the up-slope unit vector in the plane,
	the outward normal). The left wing lies in it; the right wing in its mirror."""
	y0, z0 = side_point(x, 0.0)
	y1, z1 = side_point(x, 1.0)
	up = np.array([0.0, y0 - y1, z0 - z1])
	up /= np.linalg.norm(up)
	n = np.array([0.0, up[2], -up[1]])          # outward and down
	return np.array([x, y0, z0]), up, n


def hull_bottom_z(x, y):
	"""The hull's underside at (x, y) (bottom or side), for posts and hangers."""
	C, zk = chine_half(x), keel(x)
	ay = abs(y)
	if ay <= C:
		return zk + (chine_z(x) - zk) * ay / C
	pts = [side_point(x, t) for t in np.linspace(1, 0, 40)]
	for (ya, za), (yb, zb) in zip(pts, pts[1:]):
		if ya <= ay <= yb:
			return za + (zb - za) * (ay - ya) / max(yb - ya, 1e-9)
	return sheer(x)


def stations():
	"""Station x positions: about 0.25 m apart, closer toward both ends where the shape turns fastest."""
	u = np.linspace(0, 1, 56)
	w = 0.5 - 0.5 * np.cos(np.pi * u)           # cosine spacing: dense at the ends
	xs = X_STERN + 0.06 + (X_BOW - 0.06 - X_STERN - 0.06) * (0.55 * u + 0.45 * w)
	return list(xs)


# ------------------------------------------------------------------------------------------------------------- paints
def _hash01(i, seed):
	v = (np.asarray(i, np.int64) * 73856093) ^ (seed * 19349663)
	v = ((v ^ (v >> 13)) & 0xFFFFFFFF) * 1274126177
	return ((v ^ (v >> 16)) & 0xFFFF) / 65535.0


WOOD = np.array([128.0, 98.0, 68.0])
WOOD_DARK = np.array([92.0, 70.0, 49.0])
TAR = np.array([66.0, 56.0, 46.0])
ROPE = np.array([176.0, 150.0, 98.0])
CLOTH = np.array([190.0, 176.0, 146.0])        # undyed plant-fibre cloth (hemp / nettle), a shade paler than the rope
BONE = np.array([216.0, 206.0, 178.0])
IRON = np.array([84.0, 80.0, 76.0])
RUST = np.array([142.0, 80.0, 42.0])


def _grain(along, a, b, seed):
	"""Wood grain running along `along`: long low-contrast streaks and a few darker grain lines (multiplier round 1)."""
	s = vn(a * 55, b * 55, along * 3.5, seed)
	f = vn(a * 130, b * 130, along * 9, seed + 1)
	line = vn(a * 30, b * 30, along * 1.2, seed + 2)
	m = 1.0 + 0.10 * (s - 0.5) * 2 + 0.04 * (f - 0.5) * 2
	return m * np.where(np.abs(line - 0.5) < 0.035, 0.86, 1.0)


def wood(seed, tone=1.0):
	"""A timber: grain along its local z (prisms run along z), a tone of its own."""
	k = tone * (0.93 + 0.14 * _hash01(seed, 7))
	def field(P):
		return WOOD * k * _grain(P[:, 2], P[:, 0], P[:, 1], seed)[:, None]
	return field


def rope(seed, turn=0.022):
	"""Plant fibre cord wound round its local z: a turn every `turn` m with a twist line through each."""
	def field(P):
		a = np.arctan2(P[:, 1], P[:, 0])
		t = (P[:, 2] / turn + a / (2 * math.pi) * 0.5) % 1.0
		shade = 0.74 + 0.30 * np.sin(t * math.pi)
		fray = vn(P[:, 0] * 300, P[:, 1] * 300, P[:, 2] * 300, seed)
		return ROPE * (shade * (0.96 + 0.08 * fray))[:, None]
	return field


def bone(seed):
	def field(P):
		b = vn(P[:, 0] * 90, P[:, 1] * 90, P[:, 2] * 25, seed)
		return BONE * (0.95 + 0.08 * b)[:, None]
	return field


def iron(seed):
	"""Scrap iron: dark grey with rust blooms and pitting."""
	def field(P):
		r = vn(P[:, 0] * 18, P[:, 1] * 18, P[:, 2] * 18, seed)
		pit = vn(P[:, 0] * 160, P[:, 1] * 160, P[:, 2] * 160, seed + 3)
		w = smoothstep(0.45, 0.75, r)[:, None]
		col = IRON * (1 - w) + RUST * w
		return col * (0.9 + 0.16 * pit)[:, None]
	return field


# Bismuth oxide colours (raw Levite): gold, rose, magenta, violet-blue, teal, green, with a silver-pink body
OXIDE = np.array([[214, 178, 70], [222, 120, 96], [190, 70, 150], [96, 92, 206], [58, 160, 178], [96, 182, 110],
				  [214, 178, 70]], float)
SILVER = np.array([186, 170, 182], float)


def levite(seed, hx, hy):
	"""One stepped levite slab: square hopper terraces (by the square distance from its middle) each with its own oxide
	colour, the hue running on round the colour wheel from the slab's own start; thin silver edges between terraces."""
	h0 = _hash01(seed, 3) * (len(OXIDE) - 1)
	def field(P):
		d = np.maximum(np.abs(P[:, 0]) / hx, np.abs(P[:, 1]) / hy)
		h = (h0 + np.floor(d * 4.0) * 1.1 + P[:, 2] * 18.0) % (len(OXIDE) - 1)
		i = np.floor(h).astype(int)
		f = (h - i)[:, None]
		col = OXIDE[i] * (1 - f) + OXIDE[i + 1] * f
		edge = ((d * 4.0) % 1.0) > 0.86
		col[edge] = SILVER * 1.05
		return col * (0.94 + 0.1 * vn(P[:, 0] * 200, P[:, 1] * 200, P[:, 2] * 200, seed))[:, None]
	return field


def hull_paint(seed):
	"""The hull by position (model frame): fore-and-aft deck planks with staggered butt joints, a darker gunwale, side
	strakes running with the sheer (lap lines between them), a tarred bottom."""
	def field(P):
		x, y, z = P[:, 0], P[:, 1], P[:, 2]
		ay = np.abs(y)
		B = np.array([half_beam(v) for v in x])
		zg = np.array([sheer(v) for v in x])
		zk = np.array([keel(v) for v in x])
		D = np.array([deck_half(v) for v in x])
		col = np.zeros((len(P), 3))
		deck = (np.abs(z) < 0.006) & (ay <= D + 0.01)
		gun = (~deck) & (z > 0.004) & (ay < B - 0.004)
		bottom = (~deck) & (~gun) & (z < zk + 0.065)
		side = ~(deck | gun | bottom)
		# deck: planks 0.16 m wide along x, butt joints staggered per plank
		pw = 0.16
		k = np.floor((y + 4) / pw)
		seam = ((y + 4) / pw) % 1.0 < 1.0 / (pw * PPM)
		off = _hash01(k, seed) * 2.4
		butt = ((x + off) / 2.4) % 1.0 < 1.0 / (2.4 * PPM)
		tone = 0.92 + 0.14 * _hash01(k, seed + 1)
		dcol = WOOD[None, :] * (tone * _grain(x, y, z, seed + int(5)))[:, None]
		dcol[seam | butt] *= 0.62
		col[deck] = dcol[deck]
		# gunwale: darker oiled wood, grain along x
		col[gun] = (WOOD_DARK[None, :] * _grain(x, y, z, seed + 9)[:, None])[gun]
		# sides: strakes by how far down the side (s 0 at the gunwale, 1 at the chine)
		zc = zk + 0.06
		s = np.clip((zg - z) / np.maximum(zg - zc, 1e-3), 0, 1)
		strake = np.floor(s * 5.0)
		lap = (s * 5.0) % 1.0 > 1.0 - 1.4 / (np.maximum(zg - zc, 0.2) / 5.0 * PPM)
		stone = 0.9 + 0.16 * _hash01(strake, seed + 4)
		scol = WOOD[None, :] * (stone * _grain(x, s * 3, ay, seed + 13))[:, None]
		scol[lap] *= 0.6
		top_band = s < 0.12
		scol[top_band] = (WOOD_DARK[None, :] * _grain(x, z, ay, seed + 17)[:, None])[top_band]
		col[side] = scol[side]
		# bottom: tarred planks along x
		bk = np.floor((y + 4) / 0.2)
		bseam = ((y + 4) / 0.2) % 1.0 < 1.0 / (0.2 * PPM)
		bcol = TAR[None, :] * ((0.92 + 0.16 * _hash01(bk, seed + 6)) * _grain(x, y, z, seed + 21))[:, None]
		bcol[bseam] *= 0.7
		col[bottom] = bcol[bottom]
		return col
	return field


def cloth_paint(seed, span, chord, tip_chord):
	"""A wing's cloth, painted in the sheet's own frame as built (x = chord from the leading edge, y = thickness, + toward
	the spar and ribs, z = span from the root; until 2026-12-23 this read x as the span and y as the chord, so the weave,
	hem and seams never showed). Mark 2026-12-15 / 12-16: "the sails/wings are made out of some fibrous material like a
	primitive cloth instead of wood": a coarse plain weave of hand-spun plant fibre (warp along the span, weft across it, a
	thread pair every 2 cm so it reads at the world's texel size), sewn from three widths with a seam across the chord
	between them, a folded hem round the edge, a frayed and nicked trailing edge with two sewn-on patches, and weathering.
	Translucency is painted, not rendered (a renderer below full alpha drops into the translucent pass, KNOWLEDGE
	[building]): on the face away from the frame the spar and ribs show through as soft shadows, and the cloth is a little
	paler where the light comes through it between them."""
	taper = lambda s: 1.0 - (1.0 - tip_chord / chord) * np.clip(s / span, 0.0, 1.0)
	patches = [(0.48 * span, 0.62, 0.07, 0.05), (0.8 * span, 0.3, 0.05, 0.045)]   # (span, chord share, half span, half chord)

	def field(P):
		ch, th, sp = P[:, 0], P[:, 1], P[:, 2]
		c = chord * taper(sp)
		u = ch / np.maximum(c, 1e-3)                       # 0 at the leading edge, 1 at the trailing edge
		pitch = 0.02
		wx = np.floor(sp / pitch).astype(int)
		wy = np.floor(ch / pitch).astype(int)
		over = ((wx + wy) & 1) == 0                       # which thread lies on top in this cell
		weave = np.where(over, 1.05, 0.92)
		slub = vn(sp * 40, ch * 6, th * 6, seed) * 0.5 + vn(sp * 6, ch * 40, th * 6, seed + 1) * 0.5   # uneven hand-spun thread
		col = CLOTH[None, :] * (weave * (0.93 + 0.14 * slub))[:, None]
		stain = smoothstep(0.58, 0.8, vn(sp * 3.0, ch * 3.0, th, seed + 2))
		col *= (1.0 - 0.18 * stain)[:, None]
		# light through the sheet: paler away from the frame, and the frame's shadow seen through it on the far face
		far = th < 0.0
		spar_d = np.abs(ch - 0.36 * c)
		rib_d = np.min(np.stack([np.abs(sp - s * span) for s in (0.3, 0.62, 0.93)] + [sp]), axis=0)
		frame_sh = np.maximum(1.0 - smoothstep(0.02, 0.07, spar_d), (1.0 - smoothstep(0.015, 0.06, rib_d)) * (u < 0.92))
		glow = 1.0 + 0.06 * (1.0 - frame_sh)
		col *= np.where(far, glow * (1.0 - 0.3 * frame_sh), 1.0 - 0.1 * frame_sh)[:, None]
		# hem, seams
		edge = np.minimum.reduce([ch, c - ch, sp, span - sp])
		hem = edge < 0.035
		col[hem] *= 0.85
		col[np.abs(edge - 0.035) < 0.005] *= 0.76          # the hem's stitch line
		for xs in (span / 3.0, 2.0 * span / 3.0):         # seams between the three widths of cloth
			col[np.abs(sp - xs) < 0.008] *= 0.74
			col[np.abs(np.abs(sp - xs) - 0.016) < 0.004] *= 0.88
		# the trailing edge: frayed threads (a ragged darker fringe) and worn nicks
		rag = 0.012 + 0.03 * smoothstep(0.35, 0.85, vn(sp * 22.0, np.zeros_like(sp), th, seed + 5))
		fray = (c - ch) < rag
		col[fray] = (CLOTH * 0.72)[None, :] * (0.85 + 0.3 * vn(sp[fray] * 300.0, ch[fray] * 300.0, np.zeros(int(fray.sum())), seed + 6))[:, None]
		# two sewn-on patches of a darker cloth, a running stitch round each
		for k, (ps, pu, hs, hc) in enumerate(patches):
			dpx, dpy = np.abs(sp - ps), np.abs(ch - pu * c)
			inside = (dpx < hs) & (dpy < hc)
			col[inside] *= np.array([0.86, 0.82, 0.76])
			rim = inside & ((hs - dpx < 0.006) | (hc - dpy < 0.006)) & (((np.floor(sp / 0.012) + np.floor(ch / 0.012)).astype(int) & 1) == 0)
			col[rim] *= 0.65
		return col
	return field


def wing_paint(seed):
	"""A wing in its own frame (x = span, y = chord): planks running along the span, lap lines between them, the
	leading edge darker."""
	def field(P):
		x, y, z = P[:, 0], P[:, 1], P[:, 2]
		pw = 0.14
		k = np.floor((y + 2) / pw)
		seam = ((y + 2) / pw) % 1.0 < 1.0 / (pw * PPM)
		tone = 0.9 + 0.16 * _hash01(k, seed)
		col = WOOD[None, :] * (tone * _grain(x, y, z, seed + 3))[:, None]
		col[seam] *= 0.6
		return col
	return field


# ---------------------------------------------------------------------------------------------------- part builders
def frame(zdir, up=(0.0, 0.0, 1.0)):
	"""Rotation (columns x, y, z) with z along zdir and x across it, square to `up`."""
	z = np.asarray(zdir, float); z = z / np.linalg.norm(z)
	u = np.asarray(up, float)
	x = np.cross(u, z)
	if np.linalg.norm(x) < 1e-6:
		x = np.cross([1.0, 0.0, 0.0] if abs(z[0]) < 0.9 else [0.0, 1.0, 0.0], z)
	x /= np.linalg.norm(x)
	y = np.cross(z, x)
	return np.stack([x, y, z], axis=1)


def _ccw(poly):
	poly = [tuple(p) for p in poly]
	a = sum(x0 * y1 - x1 * y0 for (x0, y0), (x1, y1) in zip(poly, poly[1:] + poly[:1]))
	return poly if a > 0 else poly[::-1]


def chamfer_rect(w, h, c=0.25):
	"""Eight corners of a w x h rectangle with its corners cut (c of the smaller side)."""
	c = c * min(w, h); a, b = w / 2, h / 2
	return [(a, -b + c), (a, b - c), (a - c, b), (-a + c, b), (-a, b - c), (-a, -b + c), (-a + c, -b), (a - c, -b)]


def ngon(r, n=8, phase=None):
	phase = math.pi / n if phase is None else phase
	return [(r * math.cos(phase + 2 * math.pi * i / n), r * math.sin(phase + 2 * math.pi * i / n)) for i in range(n)]


def rounded_profile(L, e, ends=(True, True), mid=()):
	"""Scale / height rings along a member of length L: rounded off over e at each end (MODEL_RULES rule 5)."""
	e = min(e, L / 3)
	p = [(0.72, 0.0), (0.93, e * 0.35), (1.0, e)] if ends[0] else [(1.0, 0.0)]
	p += [(1.0, m) for m in mid if e < m < L - e]
	p += [(1.0, L - e), (0.93, L - e * 0.35), (0.72, L)] if ends[1] else [(1.0, L)]
	return p


def inset(poly, d):
	"""A convex ccw polygon with every edge moved in by d (the edges keep their directions)."""
	P = np.asarray(poly, float)
	n = len(P)
	out = []
	for i in range(n):
		a, b, c = P[i - 1], P[i], P[(i + 1) % n]
		e1, e2 = (b - a) / np.linalg.norm(b - a), (c - b) / np.linalg.norm(c - b)
		n1, n2 = np.array([-e1[1], e1[0]]), np.array([-e2[1], e2[0]])       # inward normals of a ccw polygon
		m = n1 + n2
		out.append(tuple(b + m * d / (1.0 + float(n1 @ n2))))
	return out


def prism(pm, poly, prof, field, R=None, t=(0, 0, 0)):
	"""A ring of corners (poly, x / y in the part's frame, a multiple of four) swept along local z through the profile
	[(scale, z)], both ends closed by grids. Returns the parts, already placed by R, t."""
	poly = _ccw(poly)
	assert len(poly) % 4 == 0
	g = np.array([[(s * px, s * py, z) for px, py in poly] + [(s * poly[0][0], s * poly[0][1], z)] for s, z in prof])
	parts = [pm.skin(g, field), pm.cap(g[0, :-1][::-1], (0, 0, -1), field), pm.cap(g[-1, :-1], (0, 0, 1), field)]
	PanelModel.move(parts, M4(np.eye(3) if R is None else R, t))
	return parts


def timber(pm, a, b, w, h, field, up=(0, 0, 1), ends=(True, True), over=0.0):
	"""A squared timber from a to b (w across, h toward `up`), corners chamfered, ends rounded off. `over` runs it on past
	both points (a lap joint)."""
	a, b = np.asarray(a, float), np.asarray(b, float)
	d = (b - a) / np.linalg.norm(b - a)
	a, b = a - d * over, b + d * over
	L = float(np.linalg.norm(b - a))
	return prism(pm, chamfer_rect(w, h), rounded_profile(L, 0.32 * min(w, h), ends), field, frame(d, up), a)


def rod(pm, a, b, r, field, n=8, ends=(True, True)):
	a, b = np.asarray(a, float), np.asarray(b, float)
	L = float(np.linalg.norm(b - a))
	return prism(pm, ngon(r, n), rounded_profile(L, 0.6 * r, ends), field, frame(b - a), a)


def lash(pm, c, axis, w, h, field, turns=0.08, up=(0, 0, 1)):
	"""A rope wrap round a joint: a short sleeve along `axis` over a w x h member."""
	axis = np.asarray(axis, float) / np.linalg.norm(axis)
	c = np.asarray(c, float)
	return timber(pm, c - axis * turns / 2, c + axis * turns / 2, w + 0.026, h + 0.026, field, up=up)


def drum(pm, profile, field, n=16, R=None, t=(0, 0, 0)):
	"""A round solid about local z: profile [(r, z)] bottom to top, both ends closed by grids."""
	poly = ngon(1.0, n)
	prof = [(r, z) for r, z in profile]
	return prism(pm, poly, prof, field, R, t)


def chain(pm, pts, w, h, field, up=(0, 0, 1), over=0.03):
	parts = []
	for a, b in zip(pts[:-1], pts[1:]):
		parts += timber(pm, a, b, w, h, field, up=up, over=over)
	return parts


# ------------------------------------------------------------------------------------------------------- the models
def build_hull():
	pm = PanelModel(PPM)
	rng = np.random.default_rng(101)
	xs = stations()
	g = []
	for x in xs:
		loop = section(x)
		g.append([(x, y, z) for y, z in loop] + [(x, loop[0][0], loop[0][1])])
	g = np.array(g)
	# round both ends off: a quarter circle of four rings, each loop pulled in toward its middle, then the 6 x 6 grid
	def rounding(ring, sign, r=0.06):
		# each ring a scaled copy of the end loop (its edges stay parallel, so every panel is flat)
		c = ring[:-1].mean(0)
		out = []
		for th in np.radians([18, 38, 58, 76]):
			q = c + (ring - c) * (1.0 - 0.42 * (1 - math.cos(th)))
			q[:, 0] = ring[0, 0] + sign * r * math.sin(th)
			out.append(q)
		return out
	g = np.concatenate([rounding(g[0], -1)[::-1], g, rounding(g[-1], 1)])
	field = hull_paint(11)
	skin = pm.skin(g, field)
	pm.cap(np.roll(g[0, :-1][::-1], 1, axis=0), (-1, 0, 0), field)     # reversed, still starting on the gunwale corner
	pm.cap(g[-1, :-1], (1, 0, 0), field)
	# stem and stern posts: the keel line carried up past each end
	stem = [(X_BOW - 0.35, 0.0, keel(X_BOW - 0.35) + 0.02), (X_BOW + 0.02, 0.0, keel(X_BOW) + 0.1),
			(X_BOW + 0.1, 0.0, sheer(X_BOW) - 0.1), (X_BOW + 0.05, 0.0, sheer(X_BOW) + 0.32)]
	chain(pm, stem, 0.1, 0.12, wood(31, 0.9), up=(0, 1, 0))
	stern = [(X_STERN + 0.3, 0.0, keel(X_STERN + 0.3) + 0.02), (X_STERN - 0.02, 0.0, keel(X_STERN) + 0.1),
			 (X_STERN - 0.08, 0.0, sheer(X_STERN) - 0.05), (X_STERN - 0.03, 0.0, sheer(X_STERN) + 0.18)]
	chain(pm, stern, 0.1, 0.12, wood(32, 0.9), up=(0, 1, 0))
	lash(pm, (X_BOW + 0.07, 0.0, sheer(X_BOW) - 0.02), (0.05, 0, 1), 0.1, 0.12, rope(33), turns=0.1, up=(0, 1, 0))
	build_ribcage(pm)
	# the wing hinge blocks on the gunwale (the wings' pins run through them)
	for side in (-1, 1):
		p, up, n = side_plane(WING_X)
		p = p * np.array([1, side, 1]); n = n * np.array([1, side, 1]); up = up * np.array([1, side, 1])
		timber(pm, p - np.array([0.16, 0, 0]) - n * 0.02, p + np.array([0.16, 0, 0]) - n * 0.02, 0.11, 0.1, wood(70 + side, 0.85),
			   up=up)
		lash(pm, p - n * 0.02, (1, 0, 0), 0.11, 0.1, rope(72 + side), turns=0.06, up=up)
	return pm


def spine_z(x):
	"""The spine's centre line at x (its bottom flat at KEEL_BOTTOM, then curving up into the hull's keel line)."""
	end = SPINE_END[0] if x > 0 else SPINE_END[1]
	flat = KEEL_BOTTOM + SPINE_H / 2
	tip = keel(end) - SPINE_H / 2 + 0.04
	u = float(smoothstep(SPINE_FLAT, abs(end), np.float64(abs(x))))
	return flat + (tip - flat) * u ** 1.3


def rib_points(x, n=9):
	"""One rib at station x, port to starboard: from the hull's flat bottom down round a rounded U to the spine's top."""
	C = chine_half(x)
	ya, yb = RIB_TOP * C, RIB_BULGE * C
	za = hull_bottom_z(x, ya) + 0.03
	zs = spine_z(x) + SPINE_H / 2 + RIB_W / 2 - 0.02          # sits on the spine
	pts = []
	for t in np.linspace(0.0, 1.0, n):                        # t 0 = top on the left, 0.5 = the bottom, 1 = top on the right
		v = abs(2 * t - 1)                                     # 1 at the tops, 0 at the bottom
		th = v * math.pi / 2
		y = math.sin(th) * yb
		z = zs + (za - zs) * (1 - math.cos(th)) ** 1.2
		if v > 0.999:
			y = ya
		pts.append((x, y if t < 0.5 else -y, z))
	return pts


def build_ribcage(pm):
	"""The ribcage under the hull: a keel spine fore and aft of the drive, ribs round it, a stringer down each side."""
	for sx, end in ((1, SPINE_END[0]), (-1, SPINE_END[1])):
		xs = [SPINE_IN, 1.6, SPINE_FLAT, 2.6, 2.85, 3.05, abs(end)]
		chain(pm, [(sx * x, 0.0, spine_z(sx * x)) for x in xs], SPINE_W, SPINE_H, wood(41 + sx, 0.9), over=0.04)
		ribs = []
		for i, rx in enumerate(RIB_X):
			x = sx * rx
			pts = rib_points(x)
			ribs.append(pts)
			chain(pm, pts, RIB_W, RIB_H, wood(50 + i + 4 * (sx > 0)), up=(1, 0, 0), over=0.02)
			lash(pm, (x, 0.0, spine_z(x) + SPINE_H / 2 - 0.02), (0, 1, 0), SPINE_W * 0.6, RIB_H, rope(60 + i + 4 * (sx > 0)),
				 turns=0.1, up=(1, 0, 0))
			for k in (0, -1):
				lash(pm, pts[k], (0, 0, 1), RIB_W, RIB_H, rope(70 + i + 4 * (sx > 0) + k), turns=0.06, up=(1, 0, 0))
		# a stringer down each side through the ribs' bulges, lashed at every rib
		for side in (-1, 1):
			k = 2 if side > 0 else -3
			line = [(p[k][0], p[k][1], p[k][2]) for p in ribs]
			chain(pm, line, 0.06, 0.06, wood(80 + side + 3 * sx), over=0.05)
			for q in line:
				lash(pm, q, (1, 0, 0), 0.06, 0.06, rope(90 + side + 3 * sx), turns=0.06)


def build_wing(side):
	"""One wing in its hinge frame (x = span, y = chord forward, z = outward for the left wing). Built for the left wing;
	the right one is its mirror in z (export flips it)."""
	pm = PanelModel(PPM)
	seed = 200
	# the cloth: a thin sheet with rounded edges swept along the span; the chord tapers toward the tip (the leading edge
	# stays straight, the trailing edge comes in). It was a planked board (WING_T); Mark 2026-12-15 asked for cloth.
	c, t = WING_CHORD, WING_CLOTH_T
	# a thin board, its edges rounded (an octagon's angles at both ends so the ends round off without corners)
	q = lambda cx, rr, deg: (cx + rr * math.cos(math.radians(deg)), rr * math.sin(math.radians(deg)))
	sec_at = lambda c: [q(0.5 * t, 0.5 * t, a) for a in (112.5, 157.5, 202.5, 247.5)] + [(0.35 * c, -0.5 * t), (0.7 * c, -0.44 * t)] + \
		[q(c - 0.4 * t, 0.4 * t, a) for a in (-67.5, -22.5, 22.5, 67.5)] + [(0.7 * c, 0.44 * t), (0.35 * c, 0.5 * t)]
	taper = lambda s: 1.0 - (1.0 - WING_TIP_CHORD / WING_CHORD) * s
	S = WING_SPAN
	# rings: (taper, end rounding, span); the taper scales from the leading edge, the end rounding about the ring's own
	# middle, so every ring stays a scaled copy of the section and every panel stays flat
	# the span ends round off by insetting the section (every edge moved in by the same distance keeps its direction,
	# so every panel stays flat); the taper scales from the leading edge
	r, d_max = 0.02, 0.004
	ths = np.radians([82, 60, 38, 16])
	ring_at = lambda tp, d, z: [(px, py, z) for px, py in inset(_ccw(sec_at(c * tp)), d)]
	rings = [ring_at(taper(0.0), d_max * (1 - math.cos(th)) / (1 - math.cos(ths[0])), r - r * math.sin(th)) for th in ths] + \
			[ring_at(taper(s), 0.0, s * S) for s in (r / S, 0.25, 0.5, 0.75, (S - r) / S)] + \
			[ring_at(taper(1.0), d_max * (1 - math.cos(th)) / (1 - math.cos(ths[0])), S - r + r * math.sin(th)) for th in ths[::-1]]
	# swept along local z, then turned z -> x (and x -> y, y -> z: section x = chord, y = thickness)
	R = np.array([[0, 0, 1], [1, 0, 0], [0, 1, 0]], float)
	g = np.array([ring + [ring[0]] for ring in rings])
	field = cloth_paint(seed, S, WING_CHORD, WING_TIP_CHORD)
	board = [pm.skin(g, field), pm.cap(g[0, :-1][::-1], (0, 0, -1), field), pm.cap(g[-1, :-1], (0, 0, 1), field)]
	PanelModel.move(board, M4(R, (0, 0, 0.012 + t / 2)))
	# spar along the span on the outward face, ribs across it, rope where they cross, a bone pin at the hinge
	zt = 0.012 + t + 0.03
	spar_y = lambda s: 0.36 * c * taper(s)
	timber(pm, (0.06, spar_y(0.02), zt), (0.95 * S, spar_y(0.95), zt), 0.07, 0.06, wood(seed + 1, 0.9), up=(0, 0, 1))
	for s in (0.3, 0.62, 0.93):
		y1 = 0.92 * c * taper(s)
		timber(pm, (s * S, 0.06, zt - 0.005), (s * S, y1, zt - 0.005), 0.05, 0.045, wood(seed + 2 + int(s * 10), 0.85), up=(0, 0, 1))
		lash(pm, (s * S, spar_y(s), zt), (1, 0, 0), 0.07, 0.06, rope(seed + 5 + int(s * 10)), turns=0.07)
	timber(pm, (0.0, 0.02, zt - 0.01), (0.0, 0.62 * c, zt - 0.01), 0.09, 0.07, wood(seed + 9, 0.8), up=(0, 0, 1))   # root batten
	rod(pm, (0, 0.05, -0.09), (0, 0.05, zt + 0.06), 0.032, bone(seed + 7))                                          # hinge pin
	return pm


def build_supports():
	pm = PanelModel(PPM)
	ground = KEEL_BOTTOM - SUPPORT_LIFT
	top = KEEL_BOTTOM - 0.06
	for i, tx in enumerate(TRESTLE_X):
		timber(pm, (tx, -TRESTLE_HALF, top), (tx, TRESTLE_HALF, top), 0.12, 0.12, wood(300 + i))
		for side in (-1, 1):
			for lean in (-1, 1):
				timber(pm, (tx, side * (TRESTLE_HALF - 0.28), top), (tx + lean * 0.26, side * (TRESTLE_HALF + 0.08), ground), 0.08, 0.08,
					   wood(310 + i * 4 + side + lean), up=(1, 0, 0), over=0.02)
			lash(pm, (tx, side * (TRESTLE_HALF - 0.28), top), (0, 1, 0), 0.12, 0.12, rope(320 + i))
			# a chock on the beam either side of the spine, so it stands upright while it is built
			timber(pm, (tx, side * (SPINE_W / 2 + 0.06), top + 0.06), (tx, side * (SPINE_W / 2 + 0.2), top + 0.06), 0.1, 0.09,
				   wood(325 + i * 2 + side), up=(0, 0, 1))
		timber(pm, (tx - 0.22, -TRESTLE_HALF, ground + 0.16), (tx + 0.22, TRESTLE_HALF, ground + 0.16), 0.06, 0.06, wood(330 + i))
	for px in (-1.15, 1.15):
		for side in (-1, 1):
			yy, zz = side_point(px, 0.55)
			timber(pm, (px, side * (yy + 0.95), ground), (px, side * (yy + 0.03), zz + 0.02), 0.07, 0.07, wood(340 + int(px > 0) * 2 + side),
				   up=(1, 0, 0))
	return pm


def build_column():
	"""Origin = the post's foot on the deck."""
	pm = PanelModel(PPM)
	timber(pm, (0, 0, -0.06), (0, 0, POST_TOP - 0.03), 0.1, 0.1, wood(400), up=(1, 0, 0))
	timber(pm, (0.36, 0, 0.0), (0.03, 0, 0.44), 0.055, 0.055, wood(401), up=(0, 1, 0), over=0.02)
	for side in (-1, 1):
		timber(pm, (-0.02, side * 0.22, 0.0), (0, side * 0.03, 0.36), 0.05, 0.05, wood(402 + side), up=(1, 0, 0), over=0.02)
	lash(pm, (0, 0, 0.40), (0, 0, 1), 0.1, 0.1, rope(405), turns=0.1, up=(1, 0, 0))
	lash(pm, (0, 0, 0.04), (0, 0, 1), 0.1, 0.1, rope(406), turns=0.06, up=(1, 0, 0))
	drum(pm, [(0.05, POST_TOP - 0.09), (0.064, POST_TOP - 0.08), (0.064, POST_TOP - 0.01), (0.05, POST_TOP)], bone(407), n=8)
	return pm


def build_tiller():
	"""Origin = the pivot on the post top: a short bone-sleeved stub, the stem back and up to a cross bar with two grips."""
	pm = PanelModel(PPM)
	end = np.array([-0.22, 0.0, 0.15])
	drum(pm, [(0.03, -0.02), (0.04, -0.01), (0.04, 0.05), (0.03, 0.06)], wood(410), n=8)
	timber(pm, (0, 0, 0.03), end, 0.055, 0.05, wood(411), over=0.02)
	timber(pm, end + (0, -0.32, 0), end + (0, 0.32, 0), 0.05, 0.05, wood(412), up=(0, 0, 1))
	lash(pm, end, (0, 1, 0), 0.05, 0.05, rope(413), turns=0.08)
	for side in (-1, 1):
		lash(pm, end + (0, side * 0.24, 0), (0, 1, 0), 0.05, 0.05, rope(414 + side), turns=0.1)
		rod(pm, end + (0, side * 0.3, 0), end + (0, side * 0.36, 0), 0.032, bone(416 + side))
	return pm


def build_drive_frame():
	"""The stationary part of the Levite Drive, model frame (origin = middle of the deck top): the ring of eight timbers
	lashed at the joints, four hangers up to the hull bottom, the crossed lower yoke with its scrap-iron bearing and bone
	bushing, an iron bearing plate on the hull bottom where the axle goes up, and on the deck the crank housing."""
	pm = PanelModel(PPM)
	z = DRIVE_Z
	n = 8
	corners = [np.array([RING_R / math.cos(math.pi / n) * math.cos(2 * math.pi * (i + 0.5) / n),
						 RING_R / math.cos(math.pi / n) * math.sin(2 * math.pi * (i + 0.5) / n), z]) for i in range(n)]
	for i in range(n):
		a, b = corners[i], corners[(i + 1) % n]
		timber(pm, a, b, RING_W, RING_H, wood(500 + i), up=(0, 0, 1), over=0.06)
		lash(pm, b, (b - a) / np.linalg.norm(b - a), RING_W + 0.01, RING_H, rope(520 + i), turns=0.08)
	# four hangers at 45 / 135 / 225 / 315 degrees (between the joints): ring top to the hull's underside
	for i in range(4):
		ang = math.pi / 4 + i * math.pi / 2
		p = np.array([RING_R * math.cos(ang), RING_R * math.sin(ang), z + RING_H / 2 - 0.02])
		top = hull_bottom_z(p[0], p[1]) + 0.05
		timber(pm, p, (p[0] * 0.97, p[1] * 0.97, top), 0.08, 0.08, wood(540 + i), up=(1, 0, 0))
		rod(pm, p + (0, 0, -RING_H / 2 - 0.035), p + (0, 0, RING_H / 2 + 0.03), 0.017, bone(550 + i))    # locking pin
	# lower yoke: two timbers crossed under the hub, ends lashed under the ring, the bearing in the middle
	zy = z - RING_H / 2 - 0.04
	for i, ang in enumerate((math.pi / 4, 3 * math.pi / 4)):
		d = np.array([math.cos(ang), math.sin(ang), 0.0])
		timber(pm, -d * (RING_R + 0.05) + (0, 0, zy), d * (RING_R + 0.05) + (0, 0, zy - 0.001 * i), 0.08, 0.07, wood(560 + i), up=(0, 0, 1))
		for s in (-1, 1):
			lash(pm, s * d * RING_R + (0, 0, zy + 0.02), d, 0.08, 0.1, rope(565 + i * 2 + s), turns=0.07)
	drum(pm, [(0.05, zy - 0.06), (0.075, zy - 0.045), (0.075, zy + 0.045), (0.06, zy + 0.06)], iron(570), n=12)       # lower bearing
	drum(pm, [(0.04, zy + 0.055), (0.05, zy + 0.065), (0.05, zy + 0.09), (0.042, zy + 0.1)], bone(571), n=8)            # its bushing
	zb = keel(0.0) + 0.0
	drum(pm, [(0.08, zb - 0.03), (0.11, zb - 0.022), (0.11, zb + 0.01), (0.09, zb + 0.02)], iron(572), n=12)            # upper plate
	drum(pm, [(0.045, zb - 0.06), (0.055, zb - 0.05), (0.055, zb - 0.02), (0.047, zb - 0.012)], bone(573), n=8)        # its bushing
	# the brake shoe's pivot block on the hull bottom
	bp = np.array(BRAKE_PIVOT)
	timber(pm, bp + (0, -0.09, 0.02), bp + (0, 0.09, 0.02), 0.09, 0.08, wood(575), up=(0, 0, 1))
	# crank housing on the deck: four corner posts, two lashed collars, a lid with the bone bushing the crank turns in
	hx, hy = HOUSING
	for i, (sx, sy) in enumerate(((1, 1), (-1, 1), (-1, -1), (1, -1))):
		timber(pm, (hx + sx * 0.12, hy + sy * 0.12, -0.03), (hx + sx * 0.1, hy + sy * 0.1, HOUSING_TOP - 0.04), 0.07, 0.07,
			   wood(580 + i), up=(1, 0, 0))
	for zz in (0.12, HOUSING_TOP - 0.12):
		for i, (a, b) in enumerate((((1, 1), (-1, 1)), ((-1, 1), (-1, -1)), ((-1, -1), (1, -1)), ((1, -1), (1, 1)))):
			pa = np.array([hx + a[0] * 0.115, hy + a[1] * 0.115, zz]); pb = np.array([hx + b[0] * 0.115, hy + b[1] * 0.115, zz])
			timber(pm, pa, pb, 0.05, 0.05, wood(590 + i + int(zz * 10)), up=(0, 0, 1), over=0.04)
	timber(pm, (hx - 0.17, hy, HOUSING_TOP - 0.02), (hx + 0.17, hy, HOUSING_TOP - 0.02), 0.3, 0.06, wood(598, 0.95), up=(0, 0, 1))
	drum(pm, [(0.05, HOUSING_TOP), (0.062, HOUSING_TOP + 0.01), (0.062, HOUSING_TOP + 0.04), (0.052, HOUSING_TOP + 0.05)], bone(599), n=8)
	lash(pm, (hx, hy, HOUSING_TOP - 0.2), (0, 0, 1), 0.25, 0.25, rope(600), turns=0.06, up=(1, 0, 0))
	# the brake's pull rope: from the hull bottom under the lever to the middle of the shoe arm
	lx, ly, _ = BRAKE_LEVER_POS
	arm_mid = bp + np.array([DRUM_R + 0.035 - bp[0], 0.0, (DRUM_Z0 + DRUM_Z1) / 2 - bp[2]]) * 0.5
	chain(pm, [(lx, ly, hull_bottom_z(lx, ly) + 0.02), arm_mid + (0, -0.03, 0)], 0.018, 0.018, rope(601), over=0.0)
	return pm


def build_levite_chunk(pm, seed, centre, yaw, size):
	"""An irregular raw levite crystal: three to four stepped square slabs (bismuth hopper terraces), each turned and
	offset from the one under it."""
	rng = np.random.default_rng(seed)
	c = np.asarray(centre, float)
	h = 0.0
	z0 = -size * 0.55
	slabs = rng.integers(3, 5)
	hx = size * rng.uniform(0.85, 1.05)
	hy = size * rng.uniform(0.7, 0.95)
	off = np.zeros(2)
	for k in range(slabs):
		th = size * rng.uniform(0.38, 0.55) * (0.85 ** k)
		a = yaw + rng.uniform(-0.45, 0.45)
		Rz = np.array([[math.cos(a), -math.sin(a), 0], [math.sin(a), math.cos(a), 0], [0, 0, 1.0]])
		tilt = rot_matrix("x", rng.uniform(-9, 9)) @ rot_matrix("y", rng.uniform(-9, 9))
		poly = chamfer_rect(2 * hx, 2 * hy, 0.18)
		prof = [(0.8, 0.0), (0.96, th * 0.15), (1.0, th * 0.3), (1.0, th * 0.75), (0.93, th * 0.9), (0.84, th)]
		prism(pm, poly, prof, levite(seed * 7 + k, hx, hy), Rz @ tilt, c + (off[0], off[1], z0 + h))
		h += th * 0.82
		off += rng.uniform(-0.25, 0.25, 2) * size * 0.5
		hx *= rng.uniform(0.62, 0.78); hy *= rng.uniform(0.62, 0.8)


def build_drive_rotor():
	"""The rotating inner assembly, origin on the axle at the arms' height (model z DRIVE_Z), spinning about local z."""
	pm = PanelModel(PPM)
	top = AXLE_TOP - DRIVE_Z
	rod(pm, (0, 0, -0.2), (0, 0, top), 0.034, iron(700), n=8)                                                        # the axle
	drum(pm, [(0.09, -0.1), (HUB_R, -0.085), (HUB_R, 0.06), (0.1, 0.075)], wood(701, 0.9), n=16)                    # the hub
	d0, d1 = DRUM_Z0 - DRIVE_Z, DRUM_Z1 - DRIVE_Z
	drum(pm, [(0.1, d0 - 0.005), (DRUM_R, d0 + 0.006), (DRUM_R, d1 - 0.006), (0.12, d1 + 0.004)], wood(702, 0.8), n=20)   # brake drum
	drum(pm, [(0.05, -0.12), (0.07, -0.11), (0.07, -0.085), (0.05, -0.075)], iron(703), n=12)                         # axle collar
	rng = np.random.default_rng(710)
	for i in range(ARMS):
		ang = 2 * math.pi * i / ARMS + rng.uniform(-0.08, 0.08)
		d = np.array([math.cos(ang), math.sin(ang), 0.0])
		timber(pm, d * ARM_R0, d * (ARM_R1 + 0.04), 0.075, 0.06, wood(720 + i), up=(0, 0, 1))
		lash(pm, d * (HUB_R + 0.035), d, 0.075, 0.06, rope(730 + i), turns=0.06)
		rod(pm, d * (HUB_R + 0.09) + (0, 0, -0.065), d * (HUB_R + 0.09) + (0, 0, 0.07), 0.013, bone(740 + i))     # locking pin
		size = rng.uniform(0.11, 0.135)
		build_levite_chunk(pm, 750 + i, d * CHUNK_R, ang, size)
		lash(pm, d * (CHUNK_R - size - 0.03), d, 0.075, 0.06, rope(760 + i), turns=0.05)
		# a rope strap over the chunk: two thin cords from the wrap, over the top, down to the arm's end
		perp = np.array([-d[1], d[0], 0.0])
		for s in (-1, 1):
			a0 = d * (CHUNK_R - size - 0.03) + perp * s * 0.03 + (0, 0, 0.04)
			a1 = d * CHUNK_R + perp * s * 0.025 + (0, 0, size * 1.05)
			a2 = d * (CHUNK_R + size + 0.02) + perp * s * 0.02 + (0, 0, 0.0)
			chain(pm, [a0, a1, a2], 0.016, 0.016, rope(770 + i * 2 + s), up=(0, 0, 1), over=0.008)
	return pm


def build_crank():
	"""Origin on its shaft at the housing top: a short shaft, a bone clutch collar, the arm out along +x, a grip standing up."""
	pm = PanelModel(PPM)
	drum(pm, [(0.035, 0.0), (0.04, 0.01), (0.04, 0.16), (0.034, 0.17)], wood(800), n=8)
	drum(pm, [(0.045, 0.045), (0.058, 0.055), (0.058, 0.1), (0.046, 0.11)], bone(801), n=8)                           # clutch collar
	timber(pm, (-0.06, 0, 0.14), (CRANK_ARM + 0.04, 0, 0.14), 0.06, 0.045, wood(802), up=(0, 0, 1))
	timber(pm, (CRANK_ARM, 0, 0.12), (CRANK_ARM, 0, 0.36), 0.04, 0.04, wood(803), up=(1, 0, 0))
	drum(pm, [(0.026, 0.19), (0.034, 0.2), (0.034, 0.34), (0.027, 0.35)], bone(804), n=8, t=(CRANK_ARM, 0, 0))       # grip sleeve
	lash(pm, (CRANK_ARM, 0, 0.14), (1, 0, 0), 0.06, 0.045, rope(805), turns=0.06)
	return pm


def build_brake_lever():
	"""Origin = its pivot on the deck: a bone-pinned fork block, the lever standing up and leaning aft, a rope grip."""
	pm = PanelModel(PPM)
	timber(pm, (-0.12, 0, 0.04), (0.12, 0, 0.04), 0.1, 0.08, wood(850, 0.85), up=(0, 0, 1))
	rod(pm, (0, -0.08, 0.06), (0, 0.08, 0.06), 0.018, bone(851))
	top = np.array([-0.16, 0.0, 0.92])
	timber(pm, (0.02, 0, 0.02), top, 0.05, 0.045, wood(852), up=(0, 1, 0))
	lash(pm, top * 0.86, top / np.linalg.norm(top), 0.05, 0.045, rope(853), turns=0.16, up=(0, 1, 0))
	return pm


def build_brake_shoe():
	"""Origin = its pivot under the hull: a bone pin, the arm hanging down toward the drum, the wooden shoe against it."""
	pm = PanelModel(PPM)
	rod(pm, (0, -0.07, 0), (0, 0.07, 0), 0.017, bone(870))
	shoe_c = np.array([DRUM_R + 0.035 - BRAKE_PIVOT[0], 0.0, (DRUM_Z0 + DRUM_Z1) / 2 - BRAKE_PIVOT[2]])
	# the arm: from the pin down to the back of the shoe
	timber(pm, (0, 0, 0.02), shoe_c + (0.04, 0, 0.0), 0.06, 0.05, wood(871), up=(0, 1, 0), over=0.02)
	# the shoe: a short block curved to the drum (three timbers round it)
	for k in (-1, 0, 1):
		a0 = math.radians(k * 22 - 11); a1 = math.radians(k * 22 + 11)
		p0 = np.array([(DRUM_R + 0.03) * math.cos(a0), (DRUM_R + 0.03) * math.sin(a0), 0]) - (BRAKE_PIVOT[0], 0, 0)
		p1 = np.array([(DRUM_R + 0.03) * math.cos(a1), (DRUM_R + 0.03) * math.sin(a1), 0]) - (BRAKE_PIVOT[0], 0, 0)
		zc = shoe_c[2]
		timber(pm, p0 + (0, 0, zc), p1 + (0, 0, zc), 0.045, DRUM_Z1 - DRUM_Z0 - 0.004, wood(872 + k, 0.8), up=(0, 0, 1), over=0.004)
	lash(pm, shoe_c + (0.035, 0, 0), (0, 1, 0), 0.05, 0.05, rope(876), turns=0.05)
	return pm


# ---------------------------------------------------------------------------------------- hull net and cargo crates
# Mark 2026-12-16 (Game doc): "an inventory area to the back of the new ship ... like a net with nothing in it when the
# inventory is empty and as we add more and more items into the chest slot it fills that net with just like boilerplate
# crate models", and: "1 box for each 20% of slots taken up by an item". A shallow rope-mesh basket slung off the stern on
# two outrigger poles lashed to the gunwale; the crates sit in it at crate_slots() (fill order). The net's model origin is
# NET_ORIGIN (the prefab's HullNet child sits there, so the chest's keep-open range measures from the net, not the deck).
NET_GUNWALE_X = -3.3                          # where the outrigger poles are lashed on the gunwale
NET_X0, NET_X1 = -3.95, -4.6                  # the basket's front rail (just aft of the stern post) and aft rail
NET_HALF_AFT = 0.56                           # half width of the aft rail
NET_RIM_Z = 0.40                              # the aft rail's height (model z)
NET_DEPTH = 0.30                              # how far the basket's floor hangs under the rim
NET_POLE = 0.06                               # pole / rail section
NET_CORD_R = 0.011                            # one cord of the mesh (a four-sided rod)
CRATE = 0.30                                  # crate edge (m)


def net_pole(side):
	"""One outrigger pole: (start on the gunwale, end at the aft rail corner). side +1 = left."""
	a = np.array([NET_GUNWALE_X, side * (half_beam(NET_GUNWALE_X) - 0.045), sheer(NET_GUNWALE_X) + NET_POLE / 2])
	b = np.array([NET_X1 - 0.03, side * NET_HALF_AFT, NET_RIM_Z])
	return a, b


def net_rim(u):
	"""The basket's rim at u (0 = front rail, 1 = aft rail): (x, half width, z) along the poles."""
	a, b = net_pole(1)
	x = NET_X0 + (NET_X1 - NET_X0) * u
	p = a + (b - a) * (x - a[0]) / (b[0] - a[0])
	return x, p[1], p[2]


def net_point(u, v):
	"""A point on the sagging mesh: u 0..1 front to aft, v -1..1 right to left. Steep walls, a flat-ish floor."""
	x, hw, zr = net_rim(u)
	sag = (1.0 - abs(2.0 * u - 1.0) ** 6) * (1.0 - abs(v) ** 6)
	return np.array([x, v * hw, zr - NET_DEPTH * sag])


NET_ORIGIN = tuple(float(c) for c in np.round(net_point(0.5, 0.0) + np.array([0.0, 0.0, NET_DEPTH * 0.5]), 3))


def crate_slots():
	"""The five crate places (model frame centres, yaw degrees) in fill order: the floor's middle, left, right, then two
	on top. One crate shows per 20 % of the hull's slots taken (Mark 2026-12-16)."""
	floor = net_point(0.5, 0.0)[2] + NET_CORD_R + CRATE / 2 + 0.005
	xc = net_rim(0.5)[0]
	s = CRATE + 0.025
	return [((xc, 0.0, floor), 3.0), ((xc + 0.01, s, floor), -5.0), ((xc - 0.01, -s, floor), 6.0),
			((xc, s / 2, floor + CRATE + 0.004), -9.0), ((xc + 0.01, -s / 2, floor + CRATE + 0.004), 4.0)]


def build_net():
	"""The outrigger poles, the front and aft rails, their lashings and the cord mesh; built in the model frame, then
	moved so the origin is NET_ORIGIN."""
	pm = PanelModel(PPM)
	for side in (-1, 1):
		a, b = net_pole(side)
		d = (b - a) / np.linalg.norm(b - a)
		timber(pm, a, b + d * 0.04, NET_POLE, NET_POLE, wood(900 + side, 0.9), up=(0, 0, 1))
		lash(pm, a + d * 0.06, d, NET_POLE, NET_POLE, rope(902 + side), turns=0.09)
	x0, hw0, z0 = net_rim(0.0)
	timber(pm, (x0, -hw0 - 0.05, z0), (x0, hw0 + 0.05, z0), NET_POLE * 0.85, NET_POLE * 0.85, wood(905, 0.85))
	timber(pm, (NET_X1, -NET_HALF_AFT - 0.06, NET_RIM_Z), (NET_X1, NET_HALF_AFT + 0.06, NET_RIM_Z), NET_POLE, NET_POLE, wood(906, 0.9))
	for side in (-1, 1):
		lash(pm, (x0, side * hw0, z0), (0, 1, 0), NET_POLE * 0.85, NET_POLE * 0.85, rope(907 + side), turns=0.07)
		lash(pm, (NET_X1, side * NET_HALF_AFT, NET_RIM_Z), (0, 1, 0), NET_POLE, NET_POLE, rope(909 + side), turns=0.07)
	# the mesh: cords fore and aft, then across, each a chain of short four-sided rods following the sag
	seed = 920
	for v in np.linspace(-1, 1, 7)[1:-1]:
		pts = [net_point(u, v) for u in np.linspace(0, 1, 7)]
		for p, q in zip(pts, pts[1:]):
			rod(pm, p, q, NET_CORD_R, rope(seed, turn=0.012))
			seed += 1
	for u in np.linspace(0, 1, 6)[1:-1]:
		pts = [net_point(u, v) for v in np.linspace(-1, 1, 7)]
		for p, q in zip(pts, pts[1:]):
			rod(pm, p, q, NET_CORD_R, rope(seed, turn=0.012))
			seed += 1
	PanelModel.move(pm.parts, M4(np.eye(3), -np.asarray(NET_ORIGIN)))
	return pm


def crate_paint(seed):
	"""Crate boards: planks across (the box's local z) with dark seams every 7.5 cm, each plank its own tone."""
	def field(P):
		z = P[:, 2] + 1.0
		k = np.floor(z / 0.075)
		seam = (z / 0.075) % 1.0 < 1.0 / (0.075 * PPM)
		tone = 0.9 + 0.16 * _hash01(k.astype(np.int64), seed)
		col = WOOD * 1.05 * (tone * _grain(P[:, 0] + P[:, 1], P[:, 2], P[:, 0], seed))[:, None]
		col[seam] = WOOD_DARK * 0.7
		return col
	return field


def build_crate():
	"""A plain slatted cargo crate (CRATE m on a side), origin at its middle: a board box with chamfered edges, a batten
	round the top and the bottom of each side and a diagonal brace across it."""
	pm = PanelModel(PPM)
	h = CRATE / 2
	prism(pm, chamfer_rect(CRATE - 0.02, CRATE - 0.02, 0.1), rounded_profile(CRATE, 0.025), crate_paint(950), t=(0, 0, -h))
	t, w = 0.018, 0.045
	for i, (n, along) in enumerate((((1, 0, 0), (0, 1, 0)), ((-1, 0, 0), (0, 1, 0)), ((0, 1, 0), (1, 0, 0)), ((0, -1, 0), (1, 0, 0)))):
		n, along = np.array(n, float), np.array(along, float)
		face = n * (h - 0.01 + t / 2)
		for z in (-h + w / 2 + 0.006, h - w / 2 - 0.006):
			timber(pm, face - along * (h - 0.004) + (0, 0, z), face + along * (h - 0.004) + (0, 0, z), w, t,
				   wood(960 + i * 3 + int(z > 0), 0.8), up=n)
		timber(pm, face - along * (h - 0.04) + (0, 0, -h + w + 0.01), face + along * (h - 0.04) + (0, 0, h - w - 0.01), w * 0.85, t,
			   wood(975 + i, 0.8), up=n)
	return pm


# ---------------------------------------------------------------------------------------- ship upgrade: raised sides
# Mark 2026-12-16 (Game doc): "This will be our basis for ship upgrades ... Some will be cosmetic, others functional. The
# list of functional upgrades is: Bigger hull, Even bigger hull ...". The bigger hull's look: a washstrake (a plank lashed
# on top of the gunwale, leaning out with the flare) down each side; the even bigger hull adds a second one on top of it,
# held by short posts. Each is its own model on Part_Platform (Upgrade_Washstrake_1 / _2, origin = the deck's middle like
# the hull), switched on by the upgrade (Assets/data/ship_upgrades.json, Code/Vehicles/Vehicle.Upgrades.cs).
WASH_RUNS = ((-2.9, -0.16), (0.46, 3.05))     # fore and aft of the wing hinge block (x 0.15 +-0.16 m), clear of the net poles
WASH_H = (0.22, 0.18)                         # plank height: lower strake, upper strake
WASH_T = 0.035                                # plank thickness
WASH_GAP = 0.012                              # between the two strakes
WASH_LEAN = 22.0                              # degrees out from vertical (the sides flare; the strake follows a little)
WASH_SEG = 0.5                                # plank length between lashings


def wash_up(side):
	"""The strake's 'up': vertical tipped WASH_LEAN degrees outward (side +1 = left)."""
	a = math.radians(WASH_LEAN)
	return np.array([0.0, side * math.sin(a), math.cos(a)])


def wash_base(x, side, level):
	"""The bottom edge's middle of strake `level` (1 or 2) at station x: on the gunwale top's middle, or on strake 1's top."""
	B = half_beam(x)
	gw = min(GUNWALE_W, 0.3 * B)
	p = np.array([x, side * (B - gw / 2), sheer(x)])
	if level == 2:
		p = p + wash_up(side) * (WASH_H[0] + WASH_GAP)
	return p


def build_washstrake(level):
	pm = PanelModel(PPM)
	h = WASH_H[level - 1]
	seed = 1000 + 100 * level
	for side in (-1, 1):
		up = wash_up(side)
		for r, (x0, x1) in enumerate(WASH_RUNS):
			n = max(2, int(round((x1 - x0) / WASH_SEG)))
			xs = np.linspace(x0, x1, n + 1)
			pts = [wash_base(x, side, level) + up * (h / 2) for x in xs]
			for i, (a, b) in enumerate(zip(pts, pts[1:])):
				timber(pm, a, b, WASH_T, h, wood(seed + 10 * r + i + (50 if side < 0 else 0), 1.12), up=up, over=0.015)   # fresh, paler planks
			# a rope lashing over each joint between two planks, and one at each end
			for i, p in enumerate(pts):
				if i not in (0, len(pts) - 1) and i % 2:
					continue
				d = pts[min(i + 1, len(pts) - 1)] - pts[max(i - 1, 0)]
				d = d / np.linalg.norm(d)
				lash(pm, p - d * (0.04 if i == len(pts) - 1 else -0.04 if i == 0 else 0.0), d, WASH_T, h, rope(seed + 70 + i + 30 * r),
					 turns=0.045, up=up)
			if level == 2:
				# short posts on the inside of the lower strake hold the upper one up: from the gunwale to the upper strake's top
				inward = np.cross(np.array([1.0, 0.0, 0.0]), up) * side
				for x in xs[1:-1:2]:
					foot = wash_base(x, side, 1) + inward * (WASH_T / 2 + 0.022)
					top = wash_base(x, side, 2) + up * (h - 0.01) + inward * (WASH_T / 2 + 0.022)
					timber(pm, foot, top, 0.04, 0.04, wood(seed + 90 + int(x * 10), 0.8), up=(1, 0, 0))
	return pm


# ----------------------------------------------------------------------------------------- the quick-grapple eyes
# Mark 2026-12-23 (playtest note): "Can we add a quick-grapple point to the 2 sides of the ship right in front of the wings?
# If a player grapple that point it teleports them to the edge of the ship at that point and does an auto-vault into the
# ship." One iron eye bolt on each gunwale, just ahead of the wing hinge block (x 0.15 +- 0.16) and behind the washstrake's
# fore run (from x 0.46), so neither upgrade covers it; on top of the gunwale, so the folded wing (flush under the flare)
# never hides it. The prefab's QuickGrapple_L / _R children sit at grapple_eye_pos() (printed by layout()).
GRAPPLE_EYE_X = 0.40
GRAPPLE_EYE_R, GRAPPLE_EYE_T = 0.065, 0.024     # the ring's centre radius and its square section


def grapple_eye_pos(side):
	"""The eye's foot in the model frame: on the middle of the gunwale's top at GRAPPLE_EYE_X. side +1 = left."""
	B = half_beam(GRAPPLE_EYE_X)
	gw = min(GUNWALE_W, 0.3 * B)
	return (GRAPPLE_EYE_X, side * (B - gw / 2), sheer(GRAPPLE_EYE_X))


def build_grapple_eye():
	"""Origin = the middle of its foot on the gunwale top: an iron plate along the gunwale, a short neck and a ring standing
	up in the boat's x-z plane (so it reads from the side), a rope wrap round the neck. The same model serves both sides."""
	pm = PanelModel(PPM)
	R, T = GRAPPLE_EYE_R, GRAPPLE_EYE_T
	timber(pm, (-0.075, 0, 0.011), (0.075, 0, 0.011), 0.07, 0.022, iron(900), up=(0, 0, 1))
	timber(pm, (0, 0, 0.01), (0, 0, 0.05), 0.032, 0.032, iron(901), up=(1, 0, 0))
	c = np.array([0.0, 0.0, 0.05 + R])
	pts = [c + R * np.array([math.sin(a), 0.0, -math.cos(a)]) for a in np.linspace(0, 2 * math.pi, 9)]
	chain(pm, pts, T, T, iron(902), up=(0, 1, 0), over=0.008)
	lash(pm, (0, 0, 0.032), (0, 0, 1), 0.032, 0.032, rope(903), turns=0.03, up=(1, 0, 0))
	return pm


# ------------------------------------------------------------------------------------------------- finish and export
TEX_SIZES =[(256, 256), (512, 512), (1024, 512), (1024, 1024), (2048, 1024), (2048, 2048)]


def finish(name, build):
	"""Lay the panels out on the smallest texture they fit (never under 256 px), then check the rules: no standalone
	triangles, every panel on whole pixels, no corner sticking out (MODEL_RULES.md)."""
	for size in TEX_SIZES:
		pm = build()
		pm.tex = size
		try:
			m, img = pm.finish(packer="skyline")
			break
		except AssertionError:
			continue
	else:
		raise RuntimeError(f"{name}: no texture size fits")
	s, _, bad, _, _ = quadkit.peaks(m)
	if bad:
		start, left, sharpest = quadkit.settle_peaks(m)
		print(f"  {name}: {start} corners stuck out, settled to {left} (sharpest {sharpest:.1f} deg)")
		assert left == 0, f"{name}: {left} corners still stick out"
	rep = quadkit.panelize(m, img.size, name=name)
	assert rep["standalone"] == 0 and rep["whole_pixel_panels"] == rep["panels"], rep
	return m, img, rep


def mirror_z(m):
	"""The right wing: the left one mirrored through its hinge plane (local z), faces turned back the right way."""
	out = Mesh(m.tris * np.array([1, 1, -1.0]), m.mat.copy())
	out.tris = out.tris[:, ::-1]
	out.uv = m.uv[:, ::-1].copy()
	out.face_normals = np.asarray(m.face_normals) * np.array([1, 1, -1.0])
	return out


ENGINE_YAW = rot_matrix("z", -90)      # the OBJ round trip yaws a mesh +90 deg (items_stations.centered, generate_hub._to_engine)


def write_model(name, m, img):
	out_dir = os.path.join(ROOT, "Assets", *REL_DIR.split("/"))
	os.makedirs(out_dir, exist_ok=True)
	e = Mesh(m.tris @ ENGINE_YAW.T, m.mat)
	e.uv = m.uv
	e.face_normals = np.asarray(m.face_normals) @ ENGINE_YAW.T
	export.write_obj(os.path.join(out_dir, f"{name}.obj"), e, name)
	img.save(os.path.join(out_dir, f"{name}.png"))
	with open(os.path.join(out_dir, f"{name}.vmat"), "w", newline="\n") as f:
		f.write(f"// {name} - Tools/item_models/skiff_models.py\n" + export.vmat_text(f"{REL_DIR}/{name}.png", 0.85, 1.0, flat=False))
	vmdl = export.VMDL[:export.VMDL.index("\t\t\t{{\n\t\t\t\t_class = \"PhysicsShapeList\"")] + \
		export.VMDL[export.VMDL.index("\t\t\t{{\n\t\t\t\t_class = \"RenderMeshList\""):]
	with open(os.path.join(out_dir, f"{name}.vmdl"), "w", newline="\n") as f:
		f.write(vmdl.format(name=name, vmat=f"{REL_DIR}/{name}.vmat", obj=f"{REL_DIR}/{name}.obj", scale=export.IMPORT_SCALE))


# the old Blender build (Blender/scripts/create_skiff.py, deleted with this change): every file it wrote
OLD_FILES = [f"skiff_{p}.{e}" for p in ("hull", "supports", "column", "tiller", "crank", "linkage", "drive_mount", "rotor", "core", "petal")
			 for e in ("fbx", "fbx.meta", "vmdl", "vmdl.meta", "blend")] + \
			[f"skiff_{t}.{e}" for t in ("wood", "rope", "bone", "cloth") for e in ("png", "png.meta", "vmat", "vmat.meta")]


# ------------------------------------------------------------------------------------------------------------- layout
def wing_frame(side, phi):
	"""The wing's rotation (columns = its local x, y, z in the model frame) and hinge point, swept phi degrees from
	perpendicular toward the stern (negative = toward the bow). side +1 = left, -1 = right."""
	p, up, n = side_plane(WING_X)
	flip = np.array([1.0, side, 1.0])
	p, up, n = p * flip, up * flip, n * flip
	ex = np.array([1.0, 0.0, 0.0])
	R = np.stack([up, ex, np.cross(up, ex)], axis=1)          # left: z = outward; right: z = inward (its model is mirrored)
	return R @ rot_matrix("z", -phi), p + n * 0.045


def quat(R):
	"""Rotation matrix -> s&box "x,y,z,w"."""
	m = R
	t = np.trace(m)
	if t > 0:
		s = math.sqrt(t + 1.0) * 2
		w, x, y, z = 0.25 * s, (m[2, 1] - m[1, 2]) / s, (m[0, 2] - m[2, 0]) / s, (m[1, 0] - m[0, 1]) / s
	elif m[0, 0] > m[1, 1] and m[0, 0] > m[2, 2]:
		s = math.sqrt(1.0 + m[0, 0] - m[1, 1] - m[2, 2]) * 2
		w, x, y, z = (m[2, 1] - m[1, 2]) / s, 0.25 * s, (m[0, 1] + m[1, 0]) / s, (m[0, 2] + m[2, 0]) / s
	elif m[1, 1] > m[2, 2]:
		s = math.sqrt(1.0 + m[1, 1] - m[0, 0] - m[2, 2]) * 2
		w, x, y, z = (m[0, 2] - m[2, 0]) / s, (m[0, 1] + m[1, 0]) / s, 0.25 * s, (m[1, 2] + m[2, 1]) / s
	else:
		s = math.sqrt(1.0 + m[2, 2] - m[0, 0] - m[1, 1]) * 2
		w, x, y, z = (m[1, 0] - m[0, 1]) / s, (m[0, 2] + m[2, 0]) / s, (m[1, 2] + m[2, 1]) / s, 0.25 * s
	return f"{x:.6f},{y:.6f},{z:.6f},{w:.6f}"


WING_FOLDED = -102.0     # folded toward the bow, tipped a little down the slope so the tip follows the narrowing hull


def layout():
	"""What the prefab takes from the models: child positions (engine units, 40 u/m), wing hinge rotations (folded pose),
	the deck collider slabs' half widths and the drive / crank boxes."""
	u = 40.0
	eng = lambda v: ",".join(f"{c * u:.3f}" for c in v)
	out = {}
	for side, nm in ((1, "Wing_L"), (-1, "Wing_R")):
		R, p = wing_frame(side, WING_FOLDED)
		out[nm] = dict(Position=eng(p), Rotation=quat(R))
	out["Rotor"] = dict(Position=eng((0, 0, DRIVE_Z)))
	out["CrankHandle"] = dict(Position=eng((HOUSING[0], HOUSING[1], HOUSING_TOP)))
	out["BrakeLever"] = dict(Position=eng(BRAKE_LEVER_POS))
	out["BrakeHandle"] = dict(Position=eng(BRAKE_LEVER_POS))   # the lever's E box (tag vehiclebrake), not animated
	out["BrakeShoe"] = dict(Position=eng(BRAKE_PIVOT))
	# the hull net (Mark 2026-12-16): the HullNet child (tag vehiclestorage, its box = the chest's E target) and its
	# Crate_1..5 children, local to HullNet, in fill order
	out["HullNet"] = dict(Position=eng(NET_ORIGIN))
	x0, hw0, _ = net_rim(0.0)
	lo = np.array([NET_X1 - NET_POLE, -max(hw0, NET_HALF_AFT) - NET_POLE, net_point(0.5, 0.0)[2] - NET_CORD_R])
	hi = np.array([x0 + NET_POLE, max(hw0, NET_HALF_AFT) + NET_POLE, NET_RIM_Z + CRATE * 0.6])
	out["HullNet_box"] = dict(Center=eng((lo + hi) / 2 - np.asarray(NET_ORIGIN)), Scale=eng(hi - lo))
	for i, (c, yaw) in enumerate(crate_slots()):
		out[f"Crate_{i + 1}"] = dict(Position=eng(np.asarray(c) - np.asarray(NET_ORIGIN)), Rotation=quat(rot_matrix("z", yaw)))
	for side, nm in ((1, "QuickGrapple_L"), (-1, "QuickGrapple_R")):
		out[nm] = dict(Position=eng(grapple_eye_pos(side)))
	out["deck_slabs"] = [(x0, x1, max(0.3, min(deck_half(x0 + 0.05), deck_half(x1 - 0.05)))) for x0, x1 in zip(DECK_CUTS, DECK_CUTS[1:])]
	return out


# ------------------------------------------------------------------------------------------------------------ previews
def posed(m, R, t):
	out = Mesh(m.tris @ np.asarray(R).T + np.asarray(t, float), m.mat)
	out.uv = m.uv
	out.face_normals = np.asarray(m.face_normals) @ np.asarray(R).T
	return out


def render_scene(items, size=520, azimuth=35.0, elevation=28.0, bounds=None, bg=(58, 58, 62), sun=(-0.4, -0.6, 0.7),
				 ambient=0.42, ground=None):
	"""itemgen/preview.render for several textured meshes in one shared view and z-buffer (orthographic)."""
	R = rot_matrix("x", elevation) @ rot_matrix("z", -azimuth)
	allp = np.concatenate([m.tris.reshape(-1, 3) for m, _ in items]) if bounds is None else np.asarray(bounds, float)
	corners = np.array([[x, y, z] for x in (allp[:, 0].min(), allp[:, 0].max()) for y in (allp[:, 1].min(), allp[:, 1].max())
						for z in (allp[:, 2].min(), allp[:, 2].max())]) @ R.T
	lo, hi = corners.min(0), corners.max(0)
	ext = max(hi[0] - lo[0], hi[2] - lo[2], 1e-6)
	s = size * 0.9 / ext
	cx, cz = (lo[0] + hi[0]) / 2, (lo[2] + hi[2]) / 2
	img = np.zeros((size, size, 3)); img[...] = bg
	zbuf = np.full((size, size), np.inf)
	sunv = np.array(sun, float); sunv /= np.linalg.norm(sunv)
	for m, tex_img in items:
		tex = np.asarray(tex_img.convert("RGB"), float)
		th, tw = tex.shape[:2]
		pts = m.tris @ R.T
		sx = (pts[..., 0] - cx) * s + size / 2
		sy = (cz - pts[..., 2]) * s + size / 2
		depth = pts[..., 1]
		n = np.asarray(m.face_normals)
		light = (ambient + (1 - ambient) * np.clip(n @ sunv, 0, 1)) * (0.85 + 0.15 * np.clip(n[:, 2] * 0.5 + 0.5, 0, 1))
		for i in range(len(pts)):
			x, y = sx[i], sy[i]
			x0, x1 = int(max(np.floor(x.min()), 0)), int(min(np.ceil(x.max()), size - 1))
			y0, y1 = int(max(np.floor(y.min()), 0)), int(min(np.ceil(y.max()), size - 1))
			if x1 < x0 or y1 < y0:
				continue
			area = (x[1] - x[0]) * (y[2] - y[0]) - (x[2] - x[0]) * (y[1] - y[0])
			if abs(area) < 1e-9 or area > 0:
				continue
			yy, xx = np.mgrid[y0:y1 + 1, x0:x1 + 1]
			px, py = xx + 0.5, yy + 0.5
			w0 = ((x[1] - px) * (y[2] - py) - (x[2] - px) * (y[1] - py)) / area
			w1 = ((x[2] - px) * (y[0] - py) - (x[0] - px) * (y[2] - py)) / area
			w2 = 1 - w0 - w1
			inside = (w0 >= 0) & (w1 >= 0) & (w2 >= 0)
			if not inside.any():
				continue
			d = w0 * depth[i, 0] + w1 * depth[i, 1] + w2 * depth[i, 2]
			zb = zbuf[y0:y1 + 1, x0:x1 + 1]
			mask = inside & (d < zb)
			if not mask.any():
				continue
			uv = m.uv[i]
			u = w0 * uv[0, 0] + w1 * uv[1, 0] + w2 * uv[2, 0]
			v = w0 * uv[0, 1] + w1 * uv[1, 1] + w2 * uv[2, 1]
			tx = np.clip((u * tw).astype(int), 0, tw - 1)
			ty = np.clip(((1 - v) * th).astype(int), 0, th - 1)
			img[y0:y1 + 1, x0:x1 + 1][mask] = (tex[ty, tx] * light[i])[mask]
			zb[mask] = d[mask]
	return Image.fromarray(np.clip(img, 0, 255).astype(np.uint8), "RGB")


def sheet(entries, cols, size=520, label_h=20):
	rows = (len(entries) + cols - 1) // cols
	out = Image.new("RGB", (cols * size, rows * (size + label_h)), (30, 30, 30))
	d = ImageDraw.Draw(out)
	for i, (name, im) in enumerate(entries):
		x, y = (i % cols) * size, (i // cols) * (size + label_h)
		out.paste(im.resize((size, size)), (x, y))
		d.text((x + 6, y + size + 4), name, fill=(230, 230, 230))
	return out


def assemble(models, wings=(WING_FOLDED, WING_FOLDED), spin=0.0, crank=0.0, parts=None, supports=False, crates=0):
	"""The skiff's parts placed where the prefab puts them. wings = (left, right) sweep in degrees."""
	(hm, hi), (wl, wli), (wr, wri) = models["hull"], models["wing_l"], models["wing_r"]
	Rl, pl = wing_frame(1, wings[0])
	Rr, pr = wing_frame(-1, wings[1])
	I = np.eye(3)
	z = lambda deg: rot_matrix("z", deg)
	items = {
		"hull": (posed(hm, I, (0, 0, 0)), hi),
		"wing_l": (posed(wl, Rl, pl), wli),
		"wing_r": (posed(wr, Rr, pr), wri),
		"column": (posed(models["column"][0], I, (COL_X, 0, 0)), models["column"][1]),
		"tiller": (posed(models["tiller"][0], I, (COL_X, 0, POST_TOP)), models["tiller"][1]),
		"drive_frame": (posed(models["drive_frame"][0], I, (0, 0, 0)), models["drive_frame"][1]),
		"drive_rotor": (posed(models["drive_rotor"][0], z(spin), (0, 0, DRIVE_Z)), models["drive_rotor"][1]),
		"crank": (posed(models["crank"][0], z(crank), (HOUSING[0], HOUSING[1], HOUSING_TOP)), models["crank"][1]),
		"brake_lever": (posed(models["brake_lever"][0], I, BRAKE_LEVER_POS), models["brake_lever"][1]),
		"brake_shoe": (posed(models["brake_shoe"][0], I, BRAKE_PIVOT), models["brake_shoe"][1]),
	}
	if "net" in models:
		items["net"] = (posed(models["net"][0], I, NET_ORIGIN), models["net"][1])
	for k in ("washstrake1", "washstrake2"):
		if k in models:
			items[k] = (posed(models[k][0], I, (0, 0, 0)), models[k][1])
	if "grapple_eye" in models:
		for side, k in ((1, "grapple_eye_l"), (-1, "grapple_eye_r")):
			items[k] = (posed(models["grapple_eye"][0], I, grapple_eye_pos(side)), models["grapple_eye"][1])
	if "crate" in models:
		for i, (c, yaw) in enumerate(crate_slots()[:crates]):
			items[f"crate_{i + 1}"] = (posed(models["crate"][0], z(yaw), c), models["crate"][1])
	if supports:
		items["supports"] = (posed(models["supports"][0], I, (0, 0, 0)), models["supports"][1])
	keys = parts or list(items)
	return [items[k] for k in keys if k in items]


BUILDERS = {
	"hull": build_hull, "wing_l": lambda: build_wing(1), "supports": build_supports, "column": build_column,
	"tiller": build_tiller, "drive_frame": build_drive_frame, "drive_rotor": build_drive_rotor, "crank": build_crank,
	"brake_lever": build_brake_lever, "brake_shoe": build_brake_shoe, "net": build_net, "crate": build_crate,
	"washstrake1": lambda: build_washstrake(1), "washstrake2": lambda: build_washstrake(2),
	"grapple_eye": build_grapple_eye,
}


def main(only=None, write=True, previews=True):
	models = {}
	for key, b in BUILDERS.items():
		if only and key not in only and not (key == "wing_l" and "wing_r" in only):
			continue
		name = f"skiff_{key}_{VERSION}"
		m, img, rep = finish(name, b)
		models[key] = (m, img)
		lo, hi = m.bounds()
		print(f"{name}: {rep['tris']} tris, texture {img.size}, x {lo[0]:.2f}..{hi[0]:.2f} y {lo[1]:.2f}..{hi[1]:.2f} z {lo[2]:.2f}..{hi[2]:.2f}")
	if "wing_l" in models:
		models["wing_r"] = (mirror_z(models["wing_l"][0]), models["wing_l"][1])
	if write:
		for key, (m, img) in models.items():
			write_model(f"skiff_{key}_{VERSION}", m, img)
		out_dir = os.path.join(ROOT, "Assets", *REL_DIR.split("/"))
		for old in OLD_FILES:
			p = os.path.join(out_dir, old)
			if os.path.exists(p):
				os.remove(p)
		sys.path.insert(0, os.path.join(ROOT, "Tools"))
		from write_blends import write_blends
		write_blends([f"Assets/{REL_DIR}/skiff_{key}_{VERSION}.obj" for key in models], "Tools/item_models/skiff_models.py")
	if previews and len(models) == len(BUILDERS) + 1:
		write_previews(models)
	for k, v in layout().items():
		print(f"  {k}: {v}")
	return models


def write_previews(models):
	prev = os.path.join(HERE, "preview")
	os.makedirs(prev, exist_ok=True)
	B = np.array([[-4.4, -3.2, -1.45], [4.6, 3.2, 1.9]])
	drive = WING_SWEEP_DRIVE
	poses = [("wings folded (parked / no driver)", (WING_FOLDED, WING_FOLDED)), (f"driving forward: both {drive:.0f} deg aft", (drive, drive)),
			 ("turning left: left wing forward", (0.0, drive)), ("turning right: right wing forward", (drive, 0.0))]
	views = []
	for label, w in poses:
		views.append((f"{label} - three-quarter", render_scene(assemble(models, w, spin=20), azimuth=35, elevation=26, bounds=B)))
		views.append((f"{label} - top", render_scene(assemble(models, w, spin=20), azimuth=0, elevation=89.9, bounds=B)))
	sheet(views, 4).save(os.path.join(prev, "skiff_v2_wings.png"))
	drv = (drive, drive)
	views = [("side (from the left)", render_scene(assemble(models, drv), azimuth=0, elevation=0.01, bounds=B)),
			 ("front (from the bow)", render_scene(assemble(models, drv), azimuth=90, elevation=0.01, bounds=B)),
			 ("top", render_scene(assemble(models, drv), azimuth=0, elevation=89.9, bounds=B)),
			 ("three-quarter, from behind", render_scene(assemble(models, drv), azimuth=215, elevation=24, bounds=B)),
			 ("parked, three-quarter", render_scene(assemble(models), azimuth=35, elevation=26, bounds=B)),
			 ("blueprint on its supports", render_scene(assemble(models, supports=True), azimuth=35, elevation=22,
														 bounds=B + np.array([[0, 0, -0.5], [0, 0, 0]]))),
			 ("from below", render_scene(assemble(models, drv), azimuth=30, elevation=-40, bounds=B)),
			 ("from the bow, low", render_scene(assemble(models), azimuth=150, elevation=8, bounds=B))]
	sheet(views, 4).save(os.path.join(prev, "skiff_v2_views.png"))
	DB = np.array([[-0.85, -0.85, -0.8], [0.85, 0.85, 0.75]])
	dparts = ["drive_frame", "drive_rotor", "crank", "brake_lever", "brake_shoe"]
	views = [("Levite Drive from below", render_scene(assemble(models, parts=dparts), azimuth=30, elevation=-35, bounds=DB)),
			 ("Levite Drive, side", render_scene(assemble(models, parts=dparts), azimuth=20, elevation=6, bounds=DB)),
			 ("rotating assembly alone, from above", render_scene(assemble(models, parts=["drive_rotor"]), azimuth=30, elevation=55,
																   bounds=np.array([[-0.65, -0.65, -0.8], [0.65, 0.65, 0.1]]))),
			 ("crank housing, crank, brake lever", render_scene(assemble(models, parts=["drive_frame", "crank", "brake_lever"], crank=40),
																 azimuth=230, elevation=20, bounds=np.array([[-0.5, -0.6, -0.05], [0.6, 0.5, 1.05]]))),
			 ("installed, from below", render_scene(assemble(models, parts=["hull"] + dparts), azimuth=40, elevation=-30,
													 bounds=np.array([[-1.4, -1.4, -0.9], [1.4, 1.4, 0.5]]))),
			 ("brake shoe on the drum", render_scene(assemble(models, parts=["drive_rotor", "brake_shoe"]), azimuth=300, elevation=10,
													bounds=np.array([[-0.05, -0.3, -0.6], [0.45, 0.3, -0.35]]))),
			 ("one levite chunk", render_scene(assemble(models, parts=["drive_rotor"]), azimuth=15, elevation=30,
											   bounds=np.array([[0.38, -0.13, -0.7], [0.66, 0.13, -0.45]]))),
			 ("steering post and tiller", render_scene(assemble(models, parts=["column", "tiller"]), azimuth=215, elevation=18,
													   bounds=np.array([[-2.7, -0.5, -0.05], [-1.8, 0.5, 1.3]])))]
	sheet(views, 4).save(os.path.join(prev, "skiff_v2_drive.png"))
	wl, wli = models["wing_l"]
	views = [("left wing (own frame)", render_scene([(wl, wli)], azimuth=200, elevation=40)),
			 ("left wing underside", render_scene([(wl, wli)], azimuth=20, elevation=-40)),
			 ("hull texture", wli.resize((520, 520), Image.NEAREST) if False else models["hull"][1].resize((520, 260), Image.NEAREST)),
			 ("drive rotor texture", models["drive_rotor"][1].resize((520, 520), Image.NEAREST))]
	sheet(views, 4).save(os.path.join(prev, "skiff_v2_parts.png"))
	write_net_preview(models, prev)
	print(f"previews in {prev}")


def write_net_preview(models, prev):
	"""The hull net at the stern with 0 to 5 crates (one per 20 % of the hull's slots taken, Mark 2026-12-16)."""
	NB = np.array([[-4.9, -1.2, -0.4], [-2.6, 1.2, 1.3]])
	parts = ["hull", "column", "tiller", "net"] + [f"crate_{i}" for i in range(1, 6)]
	views = [(f"{n} crate{'s' if n != 1 else ''} ({n * 20}% of the slots)",
			  render_scene(assemble(models, parts=parts, crates=n), azimuth=215, elevation=28, bounds=NB)) for n in range(6)]
	views.append(("crate", render_scene([models["crate"]], azimuth=30, elevation=25)))
	views.append(("net from above, 5 crates", render_scene(assemble(models, parts=parts, crates=5), azimuth=0, elevation=89.9, bounds=NB)))
	sheet(views, 4).save(os.path.join(prev, "skiff_v2_net.png"))


if __name__ == "__main__":
	main(only=sys.argv[1:] or None)
