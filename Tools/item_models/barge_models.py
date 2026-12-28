"""The Barge, the vehicle after the Skiff, built from four-sided panels in plain Python like the Skiff (Mark 2026-12-28).

Mark: "I want to add the next vehicle after the skiff, its called the barge. It should fly above the ground at a level higher
than the trees in clover hills, should be like a catamaran how it has those 2 kinda pontoon things. On this ship the cargo will
go in the net at the front that connects the 2 pontoony things. Can you make this one a little cooler looking? Should be made
out of iron ingots, and hardwood which should be more of a redwood hued wood. It should also have a crank start, but this one
should allow us to go up/down in our hover altitude by holding space or ctl. This boat should be much bigger than the last, i
want it to have a little cabin that should be big enough to fit 4 beds, a couple chests, a workbench and some other crafting
things. Which brings us to our next point, players should be able to build on this boat. ... Above the bedroom and crafting
chambers we should have 2 sets of stairs on left/right side that lead up to the captains area where the ships steering will be.
The Crank hover thing will be where a ships anchor is typically located, in the center where the mast would kinda be. This ship
should have the same auto grapple things that we put on the other ship, and they should be in front of the wings. ... the cabin
should somewhat resemble that of a boat chambers for the captains quarters, 2 windows on either side,"

The look (model frame: metres, +X = bow, +Y = left, +Z = up, origin = the middle of the main deck top = the prefab root):
  - two iron-banded redwood pontoons (double-ended hulls, 24.8 m, 2.2 m beam, keel 2.05 m under the deck) 7.8 m apart, a
    raked bow rising to a stem post that curls back into a scroll, iron sheathing along the keel, iron bands every 3 m;
  - the main deck bridging them (18 x 10 m), cross beams, stringers and iron cross-bracing under it, a fascia board with an
    iron cap round its edge, rails down both sides with a gap at each quick-grapple eye;
  - the cargo net at the front, slung between the pontoon bows from the deck's front beam to a spreader pole between the stems
    (the hull net: the storage box, fills with crates like the Skiff's);
  - the cabin aft (8.4 x 6.4 m outside, 8.1 x 6.1 m inside, 2.6 m under the ceiling beams): planked walls on corner posts,
    two leaded windows each side and three in the carved stern, a doorway in the front wall with a lantern either side;
  - the captain's deck on its roof (9 x 7 m, rails round it, a carved cresting along the stern, two big stern lanterns), the
    ship's wheel on its pedestal; two stairs left and right of the cabin door lead up to it;
  - the capstan at the deck's middle (where a mast would stand): its turning head with six bars is the crank, a spindle with a
    levite crystal on top; the brake lever beside it; under the deck the Levite Drive (an iron-banded ring hung from the
    beams round a six-armed rotor carrying raw levite) and the brake shoe on its drum;
  - a cloth wing on each pontoon's outer side, hinged just under the deck edge, folding back along the hull; the quick-grapple
    eye bolts (the Skiff's model) on the deck edge in front of them.

Writes Assets/models/vehicles/barge/ (each .obj + .png + .vmat + .vmdl, no physics in the vmdls: the prefab's boxes are the
colliders) and writes Assets/prefabs/build/vehicle_barge.prefab from the same numbers (write_prefab). Previews go to
BARGE_PREVIEW_DIR (default: outside the repo, ../BG_previews) - never into Tools/item_models/preview.

Run from the repo root:  python Tools/item_models/barge_models.py [model ...]
"""
import json
import math
import os
import sys
import uuid

import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, HERE)

import quadkit  # noqa: E402
import skiff_models as sk  # noqa: E402   (the Skiff's panel helpers, fields and renderer)
from itemgen import export  # noqa: E402
from itemgen.mesh import Mesh, rot_matrix  # noqa: E402
from itemgen.quad_mushroom import PanelModel, M4, smoothstep  # noqa: E402
from skiff_models import timber, rod, lash, drum, chain, chamfer_rect, inset, _ccw, _hash01, _grain, rope  # noqa: E402

vn = quadkit.vnoise
REL_DIR = "models/vehicles/barge"
PREFAB = os.path.join(ROOT, "Assets", "prefabs", "build", "vehicle_barge.prefab")
PPM = 128.0                      # environment texel density (MODEL_RULES.md), the same as the Skiff
VERSION = "v1"
U = 40.0                         # engine units per metre

# ----------------------------------------------------------------------------------------------- dimensions (metres)
PY, PB = 3.9, 1.1                # pontoon centre line |y|, its half beam amidships
P_X0, P_X1 = -12.3, 12.5         # pontoon stern and bow tips
KEEL = -2.05                     # the keels' bottom amidships = HoverHullBottomMeters (the hull rests on both keels)
DX0, DX1, DHW, DT = -10.6, 7.4, 5.0, 0.12     # main deck: aft and fore edge, half width, plank thickness (top at z 0)
DECK_XCUTS = (-10.6, -7.6, -4.6, -1.6, 1.4, 4.4, 7.4)   # deck slabs 3 m long (aft model: the first three), split at y 0
BEAM_X = (-9.9, -7.6, -5.3, -3.0, -0.7, 1.6, 6.5)   # cross beams under the deck (clear of the drive ring round CAP_X)
BEAM_W, BEAM_H = 0.22, 0.30
FASCIA_T, FASCIA_TOP, FASCIA_BOTTOM = 0.07, 0.08, -0.5
# the cabin (outside of its walls) and the captain's deck on its roof
CX0, CX1, CHW, WALL_T = -10.45, -2.05, 3.2, 0.16
WALL_TOP = 2.75                  # the ceiling planks' underside
CEIL_BEAM_H = 0.15               # ceiling beams under them: 2.6 m clear under the beams (Mark: room for beds and benches)
CD_T = 0.12
CD_Z = WALL_TOP + CD_T           # the captain's deck top (2.87)
CD_X0, CD_X1, CD_HW = -10.75, -1.75, 3.5
DOOR_HW, DOOR_H = 0.6, 2.1
SIDE_WINDOWS = (-8.4, -4.2)      # window centres along each side wall (Mark: "2 windows on either side")
SIDE_WIN_HW, SIDE_SILL, SIDE_HEAD = 0.45, 1.0, 1.9
STERN_WINDOWS = (-1.6, 0.0, 1.6)
STERN_WIN_HW, STERN_SILL, STERN_HEAD = 0.4, 1.1, 1.95
# stairs left and right of the cabin door, rising aft to the captain's deck's front edge
STAIR_Y0, STAIR_Y1 = 1.95, 3.05
STAIR_FOOT_X, STAIR_TOP_X, STAIR_STEPS = 2.0, CD_X1, 14
# the capstan (crank) at the deck's middle, the drive under it
CAP_X = 4.0
CAP_BASE_TOP = 0.55              # the fixed barrel's top = the Crank's origin
CAP_BAR_Z, CAP_BAR_R = 0.40, 1.0  # bars above the Crank origin (0.95 m off the deck), their reach
ROT_Z = -1.25                    # the rotor's arms (Rotor origin)
RING_R = 1.55
ARM_R0, ARM_R1, ARMS, CHUNK_R = 0.16, 1.38, 6, 1.18
DRUM_R, DRUM_Z0, DRUM_Z1 = 0.30, -1.02, -0.92   # the brake drum on the rotor hub (model z)
BRAKE_LEVER_POS = (CAP_X + 0.95, -0.9, 0.0)
BRAKE_PIVOT = (CAP_X + 0.62, 0.0, -0.66)        # the shoe arm's pivot block under the deck
# the helm on the captain's deck
HELM_X = -4.6
WHEEL_AXLE = (HELM_X - 0.16, 0.0, CD_Z + 1.12)
WHEEL_R = 0.55
# the wheel's rest pose: its axle (the Tiller's local z, about which the steering turns it) points aft at the driver
WHEEL_REST = np.array([[0, 0, -1], [-1, 0, 0], [0, 1, 0]], float)
SEAT_X = -5.35
# wings (cloth on a redwood frame), hinged on each pontoon's outer side just under the deck edge, folding back along the hull
WING_X, WING_HY, WING_Z = -1.5, DHW + 0.12, -0.5
WING_SPAN, WING_CHORD, WING_TIP_CHORD = 6.6, 2.5, 1.3
WING_DIHEDRAL = -20.0            # the wing plane droops this much outward (folded, the wing hangs a little down the hull)
WING_FOLDED, WING_DRIVE, WING_TURN = 88.0, 55.0, 20.0
# quick-grapple eyes on the deck edge in front of the wings (Mark: "they should be in front of the wings")
EYE_X = -0.3
RAIL_GAP = (EYE_X - 0.6, EYE_X + 0.6)
RAIL_H = 1.0
# the cargo net between the pontoon bows
NET_X0, NET_X1, NET_SAG = DX1 + 0.3, 11.0, 0.9
CRATE = 0.75
# the construction cradle
SUPPORT_LIFT = 0.5
SUPPORT_X = (-8.0, -3.0, 2.0, 7.0)

# --------------------------------------------------------------------------------------------------- the pontoons


def p_sheer(x):
	"""The pontoon's top: under the deck amidships, sweeping up to the bow and (less) to the stern."""
	top = -DT
	if x > DX1:
		return top + 1.4 * min(1.0, (x - DX1) / (P_X1 - DX1)) ** 1.7
	if x < DX0:
		return top + 0.5 * min(1.0, (DX0 - x) / (DX0 - P_X0)) ** 1.6
	return top


def p_keel(x):
	"""The keel line: flat amidships, a long raked forefoot up to the bow, a shorter rise at the stern."""
	if x > 5.5:
		return KEEL + (0.3 - KEEL) * min(1.0, (x - 5.5) / (P_X1 - 5.5)) ** 2.2
	if x < -8.0:
		return KEEL + (-0.5 - KEEL) * min(1.0, (-8.0 - x) / (-8.0 - P_X0)) ** 2.0
	return KEEL


def p_beam(x):
	if x > 4.5:
		u = min(1.0, (x - 4.5) / (P_X1 - 4.5))
		return 0.13 + (PB - 0.13) * max(0.0, 1.0 - u ** 1.7) ** 0.9
	if x < -7.0:
		u = min(1.0, (-7.0 - x) / (-7.0 - P_X0))
		return 0.17 + (PB - 0.17) * max(0.0, 1.0 - u ** 1.8) ** 0.8
	return PB


def p_section(x):
	"""16 corners round the pontoon (y relative to its centre line, z), counter-clockwise in the (y, z) plane, starting at
	the top's outboard corner: a flat top under the deck, full sides, a rounded V into a narrow flat keel. Corners 0 / 4 / 8 /
	12 sit at the outline's four corners, so the end caps' grids lie well."""
	b, zt, zk = p_beam(x), p_sheer(x), p_keel(x)
	d = zt - zk
	pts = [(b, zt - 0.09 * d), (0.6 * b, zt), (0.0, zt), (-0.6 * b, zt), (-b, zt - 0.09 * d),
		   (-b, zt - 0.32 * d), (-0.92 * b, zt - 0.56 * d), (-0.72 * b, zt - 0.78 * d), (-0.36 * b, zt - 0.95 * d),
		   (-0.15 * b, zk), (0.0, zk), (0.15 * b, zk), (0.36 * b, zt - 0.95 * d),
		   (0.72 * b, zt - 0.78 * d), (0.92 * b, zt - 0.56 * d), (b, zt - 0.32 * d)]
	return pts


def p_ring(x, side=1):
	"""The section at x as 3D corners in the model frame (side +1 = the left pontoon)."""
	return [(x, side * PY + y, z) for y, z in p_section(x)]


def p_stations():
	xs = [P_X0 + 0.03, P_X0 + 0.15, P_X0 + 0.4, P_X0 + 0.8, -11.2, -10.6, -9.8, -9.0, -8.0, -6.5, -5.0, -3.0, -1.0, 0.0]
	xs += [1.5, 3.0, 4.5, 5.5, 6.5, 7.4, 8.2, 9.0, 9.8, 10.5, 11.1, 11.6, 12.0, P_X1 - 0.25, P_X1 - 0.1, P_X1 - 0.02]
	return xs


# ------------------------------------------------------------------------------------------------------- colours
REDWOOD = np.array([146.0, 72.0, 50.0])        # redwood-hued hardwood (Mark: "more of a redwood hued wood")
REDWOOD_DARK = np.array([100.0, 48.0, 34.0])
REDWOOD_PALE = np.array([168.0, 94.0, 66.0])
DECKWOOD = np.array([160.0, 106.0, 80.0])      # the decks: the same redwood, sun-bleached and worn paler underfoot
CANVAS = np.array([136.0, 50.0, 40.0])         # the wings: madder-dyed canvas, a deep red that reads apart from the redwood
IRON_D = np.array([58.0, 56.0, 57.0])          # blackened iron
IRON_HI = np.array([96.0, 92.0, 90.0])
RUST_D = np.array([112.0, 64.0, 40.0])
GLASS = np.array([74.0, 118.0, 120.0])
LEAD = np.array([38.0, 38.0, 40.0])
AMBER = np.array([250.0, 192.0, 92.0])


class Local:
	"""A field painted in a part's own frame (x, y across, z along its length): slab() hands it local coordinates instead of
	model ones, like the prism-built parts (timber, rod, drum) always do."""

	def __init__(self, f):
		self.f = f

	def __call__(self, P):
		return self.f(P)


def rw(seed, tone=1.0, base=REDWOOD):
	"""Redwood timber, grain along its local z (prisms run along z)."""
	k = tone * (0.92 + 0.15 * _hash01(seed, 7))

	def field(P):
		return base * k * _grain(P[:, 2], P[:, 0], P[:, 1], seed)[:, None]
	return Local(field)


def iron_d(seed, rivets=None):
	"""Blackened iron, a little rust in the hollows, hammer pitting; rivets = (pitch m, half width of the face strip) puts a
	row of round heads down the middle of each face along local z."""
	def field(P):
		r = vn(P[:, 0] * 14, P[:, 1] * 14, P[:, 2] * 14, seed)
		pit = vn(P[:, 0] * 150, P[:, 1] * 150, P[:, 2] * 150, seed + 3)
		w = (smoothstep(0.62, 0.86, r) * 0.55)[:, None]
		col = IRON_D * (1 - w) + RUST_D * w
		col = col * (0.88 + 0.2 * pit)[:, None]
		if rivets:
			pitch, half = rivets
			f = (P[:, 2] / pitch) % 1.0
			c = np.minimum(np.abs(P[:, 0]), np.abs(P[:, 1]))
			head = (np.abs(f - 0.5) * pitch < 0.011) & (c < half)
			col[head] = IRON_HI * 1.05
			rim = (np.abs(f - 0.5) * pitch >= 0.011) & (np.abs(f - 0.5) * pitch < 0.016) & (c < half * 1.4)
			col[rim] *= 0.7
		return col
	return Local(field)


def wfield(fw, R, t):
	"""A field painted by model position, for a part built in its own frame (R, t take local to model)."""
	R = np.asarray(R, float)
	t = np.asarray(t, float)
	return lambda P: fw(P @ R.T + t)


def planks(seed, along="x", width=0.2, butt=3.0, base=REDWOOD, trenails=True, tone_amt=0.16, seam_dark=0.58):
	"""Planking painted by model position: planks `width` wide running along `along` (x, y or z, the planks' length), seams
	between them, butt joints staggered per plank every `butt` m with a pair of wooden pegs either side."""
	ax = {"x": 0, "y": 1, "z": 2}[along]

	def field(P):
		a = P[:, ax]
		o = {"x": P[:, 1], "y": P[:, 0], "z": P[:, 0] + P[:, 1]}[along]       # across the planks
		h = P[:, 2] if along != "z" else P[:, 0]
		k = np.floor((o + 40.0) / width)
		fo = ((o + 40.0) / width) % 1.0
		seam = fo < 1.0 / (width * PPM)
		off = _hash01(k.astype(np.int64), seed) * butt
		fa = ((a + 40.0 + off) / butt) % 1.0
		buttj = fa < 1.0 / (butt * PPM)
		tone = 1.0 - tone_amt / 2 + tone_amt * _hash01(k.astype(np.int64), seed + 1)
		col = base[None, :] * (tone * _grain(a, o * 3.0, h, seed + 5))[:, None]
		col[seam | buttj] *= seam_dark
		if trenails:
			# a wooden peg each side of a butt joint, two across the plank: small dark dots, nothing more
			da = np.minimum(fa, 1.0 - fa) * butt
			across = np.minimum(np.abs(fo - 0.3), np.abs(fo - 0.7)) * width
			peg = (np.abs(da - 0.05) < 0.009) & (across < 0.009)
			col[peg] = col[peg] * 0.72
		return col
	return field


def clapboard(seed, height=0.22):
	"""Cabin wall cladding by model position: horizontal boards `height` tall, each overlapping the one below (a dark shadow
	line under each board's edge), butt joints staggered; the board runs along whichever of x / y the wall faces across."""
	def field(P):
		x, y, z = P[:, 0], P[:, 1], P[:, 2]
		a = x + y
		k = np.floor((z + 4.0) / height)
		fz = ((z + 4.0) / height) % 1.0
		lap = fz < 2.0 / (height * PPM)
		shade = 0.9 + 0.12 * fz
		off = _hash01(k.astype(np.int64), seed) * 2.6
		butt = ((a + 40 + off) / 2.6) % 1.0 < 1.0 / (2.6 * PPM)
		tone = 0.9 + 0.16 * _hash01(k.astype(np.int64), seed + 1)
		col = (REDWOOD * 0.92)[None, :] * (tone * shade * _grain(a, z * 3, x - y, seed + 3))[:, None]
		col[lap | butt] *= 0.55
		return col
	return field


def hull_paint(seed, side=1):
	"""A pontoon by model position: strakes following the sheer and keel lines (lap shadow under each), a planked top, iron
	sheathing plates riveted along the keel."""
	def field(P):
		x, y, z = P[:, 0], P[:, 1] * side - PY, P[:, 2]
		zt = np.array([p_sheer(v) for v in x])
		zk = np.array([p_keel(v) for v in x])
		d = np.maximum(zt - zk, 0.2)
		s = np.clip((zt - z) / d, 0, 1)
		col = np.zeros((len(P), 3))
		top = s < 0.012
		sheath = s > 0.86
		side_ = ~(top | sheath)
		n = 8.0
		k = np.floor(s * n)
		fs = (s * n) % 1.0
		lap = fs > 1.0 - 1.6 / (d / n * PPM)
		off = _hash01(k.astype(np.int64) + 31 * int(side > 0), seed) * 3.4
		butt = ((x + 40 + off) / 3.4) % 1.0 < 1.0 / (3.4 * PPM)
		tone = 0.88 + 0.18 * _hash01(k.astype(np.int64), seed + 2)
		scol = REDWOOD[None, :] * (tone * _grain(x, s * 4, y, seed + 7))[:, None]
		scol[lap] *= 0.55
		scol[butt] *= 0.6
		gun = s < 0.09
		scol[gun] = (REDWOOD_DARK[None, :] * _grain(x, z, y, seed + 9)[:, None])[gun]
		col[side_] = scol[side_]
		col[top] = planks(seed + 11, "x", 0.18)(P)[top]
		# iron sheathing: plates 0.6 m long, a rivet line round each plate's edge
		ir = iron_d(seed + 13)(P)
		fx = ((x + 40) / 0.6) % 1.0
		edge = (fx < 2.0 / (0.6 * PPM)) | (np.abs(s - 0.875) < 0.004)
		riv = (np.abs(((x + 40) / 0.1) % 1.0 - 0.5) < 0.12) & (np.abs(s - 0.885) < 0.006)
		ir[edge] *= 0.6
		ir[riv] = IRON_HI
		col[sheath] = ir[sheath]
		return col
	return field


def glass_paint(seed):
	"""Leaded glass by model position: small diamonds of teal glass in dark lead cames, a pale streak where the sky catches."""
	def field(P):
		a = P[:, 0] + P[:, 1]
		z = P[:, 2]
		u = (a + z) / 0.11
		v = (a - z) / 0.11
		came = (np.abs(u - np.round(u)) < 0.07) | (np.abs(v - np.round(v)) < 0.07)
		streak = np.abs(((a * 0.8 - z) + 40) % 0.7 - 0.35) < 0.05
		col = GLASS[None, :] * (0.9 + 0.15 * vn(a * 9, z * 9, a, seed))[:, None]
		col[streak] = GLASS * 1.45
		col[came] = LEAD
		return col
	return field


def lantern_glass(seed):
	def field(P):
		r = np.sqrt(P[:, 0] ** 2 + P[:, 1] ** 2)
		col = AMBER[None, :] * (1.0 - 0.3 * np.clip(r / 0.09, 0, 1))[:, None]
		return col * (0.95 + 0.08 * vn(P[:, 0] * 80, P[:, 1] * 80, P[:, 2] * 80, seed))[:, None]
	return field


def carving(seed, z0, z1, cell=0.55, start=0.0):
	"""Carved panelling by model position (the stern board, the cresting, the window hoods): a row of raised panels between
	z0 and z1, each in a moulded frame with a bevel that catches the light along its top and left and falls into shadow along
	its bottom and right, a sunk diamond with a raised boss in its middle; the running length is x + y (either wall)."""
	h = max(z1 - z0, 0.05)

	def field(P):
		a = P[:, 0] + P[:, 1] - start + 40.0 * cell     # start = x + y where the run begins, so the panels line up with its ends
		z = P[:, 2]
		ca = (a / cell) % 1.0 * cell                   # position across the panel (m)
		cz = np.clip(z - z0, 0, h)
		frame = 0.05 if h > 0.3 else 0.025
		bev = 0.035 if h > 0.3 else 0.018
		da = np.minimum(ca, cell - ca)
		dz = np.minimum(cz, h - cz)
		d = np.minimum(da, dz)
		col = REDWOOD_DARK[None, :] * (0.98 + 0.08 * _grain(a, z, P[:, 0], seed))[:, None]
		inner = d > frame
		col[inner] = (REDWOOD[None, :] * (0.95 + 0.1 * _grain(a, z * 4, P[:, 0], seed + 1))[:, None])[inner]
		band = inner & (d < frame + bev)
		lit = band & (((da < dz) & (ca < cell / 2)) | ((dz <= da) & (cz > h / 2)))
		col[lit] = REDWOOD_PALE * 1.04
		col[band & ~lit] = REDWOOD_DARK * 0.62
		# the frame's moulding: a fine dark line round it
		col[(np.abs(d - frame) < 0.006)] *= 0.6
		# the diamond and its boss
		u = np.abs(ca - cell / 2) / (cell / 2 - frame)
		v = np.abs(cz - h / 2) / max(h / 2 - frame, 1e-3)
		dia = u + v
		col[(dia > 0.42) & (dia < 0.5) & inner] = REDWOOD_DARK * 0.55
		col[(dia > 0.34) & (dia <= 0.42) & inner] = REDWOOD_PALE * 0.95
		col[(dia < 0.16) & inner] = REDWOOD_PALE * 1.08
		col[(dia >= 0.16) & (dia < 0.2) & inner] = REDWOOD_DARK * 0.7
		return col
	return field


# ----------------------------------------------------------------------------------------------------- part helpers
def _right_handed(R):
	R = np.asarray(R, float)
	if np.linalg.det(R) < 0:
		R = R.copy()
		R[:, 0] *= -1
	return R


MAX_SLAB_M = 6.0                 # longest single length of a slab (768 px at 128 px/m)


def slab(pm, c, size, fw, R=None, b=0.012, axis=None):
	"""A box (size x, y, z in its frame R, centred on c) with chamfered long edges and inset (bevelled) ends: swept along its
	longest side, so every side face takes its own whole-pixel rectangle at the real size, and closed at both ends by a strip
	of three flat panels (no big square cap). Painted by model position with fw."""
	size = np.asarray(size, float)
	R = np.eye(3) if R is None else np.asarray(R, float)
	k = int(np.argmax(size)) if axis is None else axis
	if size[k] > MAX_SLAB_M:
		# a long member is laid as several lengths butted end to end (each must fit a texture row)
		n = int(math.ceil(size[k] / MAX_SLAB_M))
		step = size[k] / n
		piece = size.copy()
		piece[k] = step
		parts = []
		for i in range(n):
			ci = np.asarray(c, float) + R[:, k] * ((i + 0.5) * step - size[k] / 2)
			parts += slab(pm, ci, piece, fw, R=R, b=b, axis=k)
		return parts
	o = [i for i in range(3) if i != k]
	Rs = _right_handed(np.stack([R[:, o[0]], R[:, o[1]], R[:, k]], axis=1))
	w, h, L = size[o[0]], size[o[1]], size[k]
	b = min(b, 0.22 * min(w, h), 0.2 * L)
	poly = _ccw(chamfer_rect(w, h, b / min(w, h)))
	ends = _ccw(inset(poly, b * 0.8))
	rings = [(ends, -L / 2), (poly, -L / 2 + b), (poly, L / 2 - b), (ends, L / 2)]
	g = np.array([[(px, py, z) for px, py in r] + [(r[0][0], r[0][1], z)] for r, z in rings])
	field = fw if isinstance(fw, Local) else wfield(fw, Rs, c)
	parts = [pm.skin(g, field)]
	for ring, z, out in ((ends, -L / 2, -1.0), (ends, L / 2, 1.0)):
		strip = _end_strip(ring, z, out)
		parts.append(pm.skin(strip, field))
	PanelModel.move(parts, M4(Rs, c))
	return parts


def _end_strip(ring, z, out):
	"""Close an eight-cornered end (chamfer_rect order) with three flat panels: the four corners along its top edge against the
	four along its bottom edge. Rows are swapped when needed so the panels face `out` (local z)."""
	r = [np.array([px, py, z]) for px, py in ring]
	# chamfer_rect corners, ccw: 0 (a,-b+c) 1 (a,b-c) 2 (a-c,b) 3 (-a+c,b) 4 (-a,b-c) 5 (-a,-b+c) 6 (-a+c,-b) 7 (a-c,-b)
	# find the corner with the largest x+... : match by position rather than index (inset may rotate the start)
	pts = np.array([p[:2] for p in r])
	top = sorted(range(8), key=lambda i: (-pts[i, 1], pts[i, 0]))[:4]
	bot = sorted(range(8), key=lambda i: (pts[i, 1], pts[i, 0]))[:4]
	top = sorted(top, key=lambda i: pts[i, 0])
	bot = sorted(bot, key=lambda i: pts[i, 0])
	g = np.array([[r[i] for i in top], [r[i] for i in bot]])
	q = [g[0, 0], g[0, 1], g[1, 1], g[1, 0]]
	n = np.cross(q[1] - q[0], q[3] - q[0]) + np.cross(q[3] - q[2], q[1] - q[2])
	if n[2] * out < 0:
		g = g[::-1]
	return g


def beam(pm, a, b, w, h, fw, up=(0, 0, 1), over=0.0, bev=0.012):
	"""A slab from a to b (w across, h toward up), painted by model position: long straight members (rails, beams)."""
	a, b = np.asarray(a, float), np.asarray(b, float)
	d = b - a
	L = float(np.linalg.norm(d))
	d /= L
	a, b = a - d * over, b + d * over
	L += 2 * over
	F = sk.frame(d, up)                     # columns: x across, y toward up, z along
	return slab(pm, (a + b) / 2, (w, h, L), fw, R=F, b=bev, axis=2)


def lantern(pm, c, seed, scale=1.0, hang=True):
	"""A ship's lantern at c (its bottom): an iron base and cap, four corner posts, amber glass, a ring on top."""
	s = scale
	c = np.asarray(c, float)
	drum(pm, [(0.07 * s, 0.0), (0.095 * s, 0.01 * s), (0.095 * s, 0.045 * s), (0.08 * s, 0.055 * s)], iron_d(seed), n=8, t=c)
	drum(pm, [(0.065 * s, 0.05 * s), (0.075 * s, 0.06 * s), (0.075 * s, 0.25 * s), (0.065 * s, 0.26 * s)], lantern_glass(seed + 1), n=8, t=c)
	for i in range(4):
		ang = math.pi / 4 + i * math.pi / 2
		p = c + np.array([0.078 * s * math.cos(ang), 0.078 * s * math.sin(ang), 0.0])
		rod(pm, p + (0, 0, 0.05 * s), p + (0, 0, 0.27 * s), 0.009 * s, iron_d(seed + 2 + i), n=8)
	drum(pm, [(0.085 * s, 0.255 * s), (0.1 * s, 0.27 * s), (0.07 * s, 0.33 * s), (0.03 * s, 0.36 * s)], iron_d(seed + 7), n=8, t=c)
	if hang:
		ring = [c + np.array([0.0, 0.04 * s * math.sin(a), 0.4 * s - 0.04 * s * math.cos(a)]) for a in np.linspace(0, 2 * math.pi, 7)]
		chain(pm, ring, 0.012 * s, 0.012 * s, iron_d(seed + 8), up=(1, 0, 0), over=0.004)


def post_bracket(pm, foot, seed, r=0.075):
	"""An iron collar round a rail post's foot with four rivet heads."""
	drum(pm, [(r, foot[2] + 0.0), (r + 0.006, foot[2] + 0.008), (r + 0.006, foot[2] + 0.07), (r, foot[2] + 0.078)], iron_d(seed, rivets=None),
		 n=8, t=(foot[0], foot[1], 0.0))


# ------------------------------------------------------------------------------------------------------ the models
def build_pontoon(side=1):
	"""The left pontoon (side +1) in the model frame; the right one is its mirror (mirror_y)."""
	pm = PanelModel(PPM)
	xs = p_stations()
	field = hull_paint(101, side)

	def rings(xlist):
		return np.array([p_ring(x, side) + [p_ring(x, side)[0]] for x in xlist])

	def rounding(ring, sign, r=0.05):
		c = ring[:-1].mean(0)
		out = []
		for th in np.radians([20, 42, 64, 82]):
			q = c + (ring - c) * (1.0 - 0.5 * (1 - math.cos(th)))
			q[:, 0] = ring[0, 0] + sign * r * math.sin(th)
			out.append(q)
		return out
	aft = [x for x in xs if x <= 0.0]
	fore = [x for x in xs if x >= 0.0]
	ga = rings(aft)
	ga = np.concatenate([rounding(ga[0], -1)[::-1], ga])
	gf = rings(fore)
	gf = np.concatenate([gf, rounding(gf[-1], 1)])
	pm.skin(ga, field)
	pm.skin(gf, field)
	pm.cap(np.roll(ga[0, :-1][::-1], 1, axis=0), (-1, 0, 0), field)
	pm.cap(gf[-1, :-1], (1, 0, 0), field)
	# iron bands: a riveted strap round the hull every 3 m, a chain of short straps following the section just proud of it
	for i, xb in enumerate((-8.6, -5.6, -2.6, 0.6, 3.6, 6.4, 9.2)):
		sec = _ccw(p_section(xb))
		ring = [np.array([xb, side * PY + y, z]) for y, z in inset(sec, -0.011)]
		ring = ring[1:4] + ring[4:] + ring[:1]                     # start on the flat top (under the deck), close the loop
		for j in range(len(ring)):
			a, bb = ring[j], ring[(j + 1) % len(ring)]
			if (a[2] > p_sheer(xb) - 0.005) and (bb[2] > p_sheer(xb) - 0.005):
				continue                                           # the flat top lies under the deck planks: no strap there
			d = bb - a
			n = np.cross(np.array([1.0, 0.0, 0.0]), d)                 # the strap's outward face: square to it, away from the middle
			c = np.array([xb, side * PY, (p_sheer(xb) + p_keel(xb)) / 2])
			if np.dot(n, (a + bb) / 2 - c) < 0:
				n = -n
			timber(pm, a, bb, 0.09, 0.022, iron_d(140 + i * 20 + j, rivets=(0.13, 0.012)), up=n, over=0.012)
	# the stem post: up the forefoot, over the bow and curling back into a scroll, an iron strap down its face
	yc = side * PY
	xt = P_X1
	zt = p_sheer(xt)
	stem = [(xt - 1.1, yc, p_keel(xt - 1.1) + 0.06), (xt - 0.45, yc, p_keel(xt - 0.45) + 0.06), (xt + 0.02, yc, p_keel(xt) + 0.1),
			(xt + 0.12, yc, (p_keel(xt) + zt) / 2), (xt + 0.1, yc, zt - 0.05), (xt + 0.04, yc, zt + 0.32),
			(xt - 0.1, yc, zt + 0.55), (xt - 0.32, yc, zt + 0.6), (xt - 0.48, yc, zt + 0.48), (xt - 0.44, yc, zt + 0.32),
			(xt - 0.3, yc, zt + 0.27)]
	chain(pm, stem, 0.15, 0.17, rw(160, 0.85), up=(0, 1, 0), over=0.04)
	strap = [np.array(p) + np.array([0.08, 0.0, 0.0]) for p in stem[2:6]]
	chain(pm, strap, 0.06, 0.035, iron_d(161, rivets=(0.12, 0.012)), up=(0, 1, 0), over=0.02)
	drum(pm, [(0.0001 + 0.1, -0.03), (0.115, -0.02), (0.115, 0.05), (0.1, 0.06)], iron_d(162), n=8,
		 R=sk.frame((0, 1, 0)), t=(xt - 0.33, yc - 0.0, zt + 0.43))
	# the stern post
	xs0 = P_X0
	zs = p_sheer(xs0)
	stern = [(xs0 + 0.7, yc, p_keel(xs0 + 0.7) + 0.06), (xs0 - 0.02, yc, p_keel(xs0) + 0.08), (xs0 - 0.08, yc, zs - 0.05),
			 (xs0 - 0.04, yc, zs + 0.22), (xs0 + 0.08, yc, zs + 0.3)]
	chain(pm, stern, 0.13, 0.15, rw(163, 0.85), up=(0, 1, 0), over=0.04)
	# the keel shoe: an iron strip under the keel
	kx = [P_X0 + 0.6, -10.0, -8.0, 5.5, 8.0, 10.0, P_X1 - 1.0]
	chain(pm, [(x, yc, p_keel(x) - 0.012) for x in kx], 0.16, 0.03, iron_d(164, rivets=(0.25, 0.02)), over=0.02)
	# the wing's hinge bracket on the outer side, just under the deck edge
	hy = yc + side * (PB + 0.01)
	slab(pm, (WING_X, hy + side * 0.05, WING_Z + 0.02), (0.42, 0.12, 0.22), iron_d(165, rivets=(0.1, 0.03)))
	return pm


def build_deck(xcuts):
	"""Main deck planking over [xcuts]: slabs 3 m along x, split at y 0 (six fill one 2048 px texture), planks fore and aft."""
	pm = PanelModel(PPM)
	f = planks(201, "x", 0.2, 3.2, base=DECKWOOD, tone_amt=0.2)
	for x0, x1 in zip(xcuts, xcuts[1:]):
		for y0, y1 in ((-DHW, 0.0), (0.0, DHW)):
			slab(pm, ((x0 + x1) / 2, (y0 + y1) / 2, -DT / 2), (x1 - x0, y1 - y0, DT), f, b=0.01, axis=1)
	return pm


def build_deck_frame():
	"""Under the deck and round its edge: cross beams with iron knees, two stringers, iron cross-bracing between the pontoons,
	the fascia board with its iron cap, the front beam (the net's aft rail) and the bow lantern posts."""
	pm = PanelModel(PPM)
	yin = PY - PB + 0.02
	zb = -DT - BEAM_H / 2
	for i, x in enumerate(BEAM_X):
		beam(pm, (x, -yin, zb), (x, yin, zb), BEAM_W, BEAM_H, rw(300 + i, 0.9), over=0.0)
		for s in (-1, 1):
			# an iron knee where the beam meets the pontoon
			knee = [(x, s * (yin - 0.42), -DT - 0.02), (x, s * (yin - 0.02), -DT - 0.02), (x, s * (yin - 0.02), -DT - 0.55)]
			chain(pm, knee, 0.08, 0.025, iron_d(320 + i * 2 + int(s > 0), rivets=(0.09, 0.01)), up=(1, 0, 0), over=0.0)
	for s in (-1, 1):
		ys = s * 2.3
		zs = -DT - 0.11
		beam(pm, (DX0 + 0.2, ys, zs), (DX1 - 0.15, ys, zs), 0.16, 0.2, rw(340 + int(s > 0), 0.85), up=(0, 0, 1))
	# iron X-bracing between the pontoons (clear of the drive ring round CAP_X)
	for j, x in enumerate((-8.75, -4.15, 0.45)):
		for s in (-1, 1):
			a = np.array([x - 0.9, s * yin, -1.5])
			b = np.array([x + 0.9, -s * yin, -DT - BEAM_H])
			beam(pm, a, b, 0.05, 0.05, iron_d(350 + j * 2 + int(s > 0), rivets=(0.3, 0.01)), up=(1, 0, 0), bev=0.008)
		drum(pm, [(0.05, -0.04), (0.08, -0.03), (0.08, 0.03), (0.05, 0.04)], iron_d(360 + j), n=8, R=sk.frame((1, 0, 0)),
			 t=(x, 0.0, (-1.5 - DT - BEAM_H) / 2))
	# fascia round the deck's two sides and the stern, an iron cap on top
	for s in (-1, 1):
		yf = s * (DHW + FASCIA_T / 2)
		zc = (FASCIA_TOP + FASCIA_BOTTOM) / 2
		slab(pm, ((DX0 + DX1) / 2, yf, zc), (DX1 - DX0 + 2 * FASCIA_T, FASCIA_T, FASCIA_TOP - FASCIA_BOTTOM), planks(370 + int(s > 0), "x", 0.19, 2.8,
			 base=REDWOOD_DARK, trenails=False))
		slab(pm, ((DX0 + DX1) / 2, yf, FASCIA_TOP + 0.012), (DX1 - DX0 + 2 * FASCIA_T + 0.02, FASCIA_T + 0.03, 0.024), iron_d(372, rivets=(0.18, 0.01)))
	slab(pm, (DX0 - FASCIA_T / 2, 0.0, (FASCIA_TOP + FASCIA_BOTTOM) / 2), (FASCIA_T, 2 * DHW, FASCIA_TOP - FASCIA_BOTTOM),
		 planks(374, "y", 0.19, 2.8, base=REDWOOD_DARK, trenails=False))
	# the front beam across the deck's fore edge: the net's aft rail, a low bulwark with an iron strap
	fb = (DX1 + 0.15, 0.0, 0.06)
	slab(pm, fb, (0.3, 2 * DHW + 0.1, 0.36), planks(376, "y", 0.12, 4.0, base=REDWOOD_DARK, trenails=False))
	slab(pm, (fb[0] + 0.155, 0.0, fb[2] + 0.06), (0.025, 2 * DHW, 0.08), iron_d(377, rivets=(0.15, 0.01)))
	# the bow lantern posts at the deck's fore corners
	for s in (-1, 1):
		p = np.array([DX1 - 0.25, s * (DHW - 0.25), 0.0])
		beam(pm, p, p + (0, 0, 1.55), 0.12, 0.12, rw(380 + int(s > 0), 0.8), up=(1, 0, 0))
		post_bracket(pm, p, 382 + int(s > 0), 0.085)
		arm = [p + (0, 0, 1.48), p + (0.42, 0, 1.48)]
		chain(pm, arm, 0.04, 0.05, iron_d(384 + int(s > 0)), over=0.02)
		lantern(pm, p + (0.38, 0, 1.0), 386 + int(s > 0), 1.0)
	return pm


def rail_run(pm, a, b, seed, h=RAIL_H, posts=True, start_post=True, end_post=True):
	"""A rail from a to b on the floor: posts about every 1.5 m with iron collars, a top rail and a middle rail."""
	a, b = np.asarray(a, float), np.asarray(b, float)
	L = float(np.linalg.norm(b - a))
	n = max(1, int(round(L / 1.5)))
	d = (b - a) / L
	for i in range(n + 1):
		if (i == 0 and not start_post) or (i == n and not end_post):
			continue
		p = a + d * L * i / n
		beam(pm, p, p + (0, 0, h), 0.09, 0.09, rw(seed + i, 0.9, REDWOOD_DARK), up=(d[0], d[1], 0.0) if abs(d[2]) < 0.9 else (1, 0, 0))
		post_bracket(pm, p, seed + 50 + i, 0.065)
	beam(pm, a + (0, 0, h + 0.035), b + (0, 0, h + 0.035), 0.11, 0.07, rw(seed + 90, 1.0, REDWOOD_DARK), over=0.05)
	beam(pm, a + (0, 0, h * 0.5), b + (0, 0, h * 0.5), 0.06, 0.05, rw(seed + 91, 0.95, REDWOOD_DARK))


def build_rails():
	"""The main deck's rails (both sides, a gap at each grapple eye; the stern corners beside the cabin) and the captain's deck
	rails (a gap at each stair top; the stern side is the carved cresting in the roof model)."""
	pm = PanelModel(PPM)
	ye = DHW - 0.08
	for s in (-1, 1):
		k = 400 + (0 if s > 0 else 200)
		rail_run(pm, (DX0 + 0.08, s * ye, 0.0), (RAIL_GAP[0], s * ye, 0.0), k)
		rail_run(pm, (RAIL_GAP[1], s * ye, 0.0), (DX1 - 0.25, s * ye, 0.0), k + 20, end_post=False)
		rail_run(pm, (DX0 + 0.08, s * (CHW + 0.12), 0.0), (DX0 + 0.08, s * ye, 0.0), k + 40, end_post=False)
		# captain's deck: the side, and the front either side of the stair top
		yc = s * (CD_HW - 0.07)
		rail_run(pm, (CD_X0 + 0.1, yc, CD_Z), (CD_X1 - 0.07, yc, CD_Z), k + 60)
		rail_run(pm, (CD_X1 - 0.07, s * (STAIR_Y1 + 0.05), CD_Z), (CD_X1 - 0.07, yc, CD_Z), k + 80, end_post=False)
		rail_run(pm, (CD_X1 - 0.07, s * (STAIR_Y0 - 0.05), CD_Z), (CD_X1 - 0.07, 0.0, CD_Z), k + 100, end_post=(s > 0))
	return pm


def wall_piece(pm, a, b, z0, z1, seed, t=WALL_T):
	"""A stretch of cabin wall on the floor line a -> b between heights z0 and z1 (clapboard both faces)."""
	a, b = np.asarray(a, float), np.asarray(b, float)
	d = b - a
	L = float(np.linalg.norm(d))
	c = (a + b) / 2
	R = np.stack([d / L, np.array([-d[1] / L, d[0] / L, 0.0]), np.array([0.0, 0.0, 1.0])], axis=1)
	slab(pm, (c[0], c[1], (z0 + z1) / 2), (L, t, z1 - z0), clapboard(seed), R=R, b=0.012)


def window(pm, centre, along, hw, sill, head, seed, t=WALL_T):
	"""A window in a wall: a moulded frame proud of both faces, leaded glass in the middle, a cross mullion, a sill board with
	iron brackets outside and a small carved hood over it."""
	c = np.asarray(centre, float)
	a = np.asarray(along, float)
	n = np.array([-a[1], a[0], 0.0])
	fw = lambda P: REDWOOD_DARK * (0.95 + 0.1 * _grain(P[:, 0] + P[:, 1], P[:, 2], P[:, 0], seed))[:, None]
	zm = (sill + head) / 2
	fd = t + 0.05
	for s in (-1, 1):
		beam(pm, c + a * s * (hw + 0.05) + (0, 0, sill - 0.05), c + a * s * (hw + 0.05) + (0, 0, head + 0.05), 0.1, fd, fw, up=n)
	beam(pm, c - a * (hw + 0.1) + (0, 0, head + 0.05), c + a * (hw + 0.1) + (0, 0, head + 0.05), 0.1, fd, fw, up=n)
	beam(pm, c - a * (hw + 0.1) + (0, 0, sill - 0.05), c + a * (hw + 0.1) + (0, 0, sill - 0.05), 0.1, fd, fw, up=n)
	# the glass, the mullions
	R = np.stack([a, n, np.array([0.0, 0.0, 1.0])], axis=1)
	slab(pm, (c[0], c[1], zm), (2 * hw, 0.024, head - sill), glass_paint(seed + 1), R=R, b=0.006)
	beam(pm, c + (0, 0, sill), c + (0, 0, head), 0.045, 0.06, fw, up=n)
	beam(pm, c - a * hw + (0, 0, zm), c + a * hw + (0, 0, zm), 0.045, 0.06, fw, up=n)
	# outside: the sill board on two iron brackets, the hood
	so = c + n * (t / 2 + 0.06)
	slab(pm, (so[0], so[1], sill - 0.12), (2 * hw + 0.3, 0.16, 0.05), planks(seed + 2, "x" if abs(a[0]) > 0.5 else "y", 0.16, 9.0, REDWOOD_DARK, False), R=R)
	for s in (-1, 1):
		p = so + a * s * (hw - 0.05)
		chain(pm, [p + (0, 0, sill - 0.14), p - n * 0.05 + (0, 0, sill - 0.32)], 0.03, 0.03, iron_d(seed + 3 + int(s > 0)), up=(0, 0, 1))
	slab(pm, (so[0], so[1], head + 0.16), (2 * hw + 0.34, 0.14, 0.07), carving(seed + 5, head + 0.125, head + 0.195, 2 * hw + 0.34, float(so[0] + so[1] - (a[0] + a[1]) * (hw + 0.17))), R=R)


def build_cabin(which):
	"""The cabin's walls (clapboard, a doorway in the front, two windows each side and three in the stern), the corner posts
	with iron bands, the door frame with its lanterns, the stern's carved panels. Two models (one texture each): "sides" (the
	side walls, their windows, the corner posts) and "ends" (the stern and front walls)."""
	pm = PanelModel(PPM)
	yo = CHW - WALL_T / 2              # wall centre lines
	xo0, xo1 = CX0 + WALL_T / 2, CX1 - WALL_T / 2
	if which == "sides":
		_cabin_sides(pm, yo, xo0, xo1)
	else:
		_cabin_ends(pm, yo, xo0, xo1)
	return pm


def _cabin_sides(pm, yo, xo0, xo1):
	# side walls: under the sills, over the heads, and the piers between the windows
	for s in (-1, 1):
		k = 500 + (0 if s > 0 else 100)
		a, b = (xo0, s * yo, 0), (xo1, s * yo, 0)
		wall_piece(pm, a, b, 0.0, SIDE_SILL - 0.05, k)
		wall_piece(pm, a, b, SIDE_HEAD + 0.05, WALL_TOP, k + 1)
		edges = [xo0] + [v for c in SIDE_WINDOWS for v in (c - SIDE_WIN_HW - 0.05, c + SIDE_WIN_HW + 0.05)] + [xo1]
		for i in range(0, len(edges), 2):
			wall_piece(pm, (edges[i], s * yo, 0), (edges[i + 1], s * yo, 0), SIDE_SILL - 0.05, SIDE_HEAD + 0.05, k + 2 + i)
		for j, cx in enumerate(SIDE_WINDOWS):
			window(pm, (cx, s * yo, 0), (1, 0, 0) if s > 0 else (-1, 0, 0), SIDE_WIN_HW, SIDE_SILL, SIDE_HEAD, k + 20 + j * 10)
	# corner posts with iron bands top and bottom
	for i, (cx, cy) in enumerate(((CX0, CHW), (CX0, -CHW), (CX1, CHW), (CX1, -CHW))):
		px, py = cx + (0.04 if cx == CX0 else -0.04), cy - np.sign(cy) * 0.04
		beam(pm, (px, py, 0.0), (px, py, WALL_TOP), 0.26, 0.26, rw(820 + i, 0.78, REDWOOD_DARK), up=(1, 0, 0))
		for zz in (0.12, WALL_TOP - 0.15):
			slab(pm, (px, py, zz), (0.29, 0.29, 0.07), iron_d(830 + i * 2 + int(zz > 1), rivets=(0.07, 0.02)), b=0.01)


def _cabin_ends(pm, yo, xo0, xo1):
	# the stern wall (x = CX0) with three windows
	a, b = (xo0, -yo, 0), (xo0, yo, 0)
	wall_piece(pm, a, b, 0.0, STERN_SILL - 0.05, 700)
	wall_piece(pm, a, b, STERN_HEAD + 0.05, WALL_TOP, 701)
	edges = [-yo] + [v for c in STERN_WINDOWS for v in (c - STERN_WIN_HW - 0.05, c + STERN_WIN_HW + 0.05)] + [yo]
	for i in range(0, len(edges), 2):
		wall_piece(pm, (xo0, edges[i], 0), (xo0, edges[i + 1], 0), STERN_SILL - 0.05, STERN_HEAD + 0.05, 702 + i)
	for j, cy in enumerate(STERN_WINDOWS):
		window(pm, (xo0, cy, 0), (0, -1, 0), STERN_WIN_HW, STERN_SILL, STERN_HEAD, 720 + j * 10)
	# the stern's carved panel under the windows, outside
	R = np.stack([np.array([0.0, 1.0, 0.0]), np.array([-1.0, 0.0, 0.0]), np.array([0.0, 0.0, 1.0])], axis=1)
	slab(pm, (CX0 - 0.03, 0.0, 0.58), (2 * CHW - 0.4, 0.05, 0.7), carving(760, 0.23, 0.93, (2 * CHW - 0.4) / 9, CX0 - 0.03 - (CHW - 0.2)), R=R, b=0.01)
	for s in (-1, 1):
		beam(pm, (CX0 - 0.06, s * (CHW - 0.2), 0.2), (CX0 - 0.06, s * (CHW - 0.2), 0.96), 0.08, 0.06, rw(762 + int(s > 0), 0.8, REDWOOD_DARK), up=(-1, 0, 0))
	beam(pm, (CX0 - 0.06, -(CHW - 0.16), 0.97), (CX0 - 0.06, CHW - 0.16, 0.97), 0.08, 0.07, rw(764, 0.8, REDWOOD_DARK), up=(-1, 0, 0))
	beam(pm, (CX0 - 0.06, -(CHW - 0.16), 0.2), (CX0 - 0.06, CHW - 0.16, 0.2), 0.08, 0.07, rw(765, 0.8, REDWOOD_DARK), up=(-1, 0, 0))
	# the front wall (x = CX1): piers either side of the doorway, the lintel over it
	for s in (-1, 1):
		wall_piece(pm, (xo1, s * (DOOR_HW + 0.08), 0), (xo1, s * yo, 0), 0.0, WALL_TOP, 780 + int(s > 0))
	wall_piece(pm, (xo1, -(DOOR_HW + 0.08), 0), (xo1, DOOR_HW + 0.08, 0), DOOR_H + 0.08, WALL_TOP, 782)
	# door frame: posts and lintel, iron straps
	fw = rw(790, 0.8, REDWOOD_DARK)
	for s in (-1, 1):
		beam(pm, (xo1, s * (DOOR_HW + 0.05), 0.0), (xo1, s * (DOOR_HW + 0.05), DOOR_H + 0.1), 0.12, WALL_T + 0.08, fw, up=(1, 0, 0))
		for zz in (0.35, 1.05, 1.75):
			slab(pm, (xo1 + WALL_T / 2 + 0.045, s * (DOOR_HW + 0.05), zz), (0.012, 0.14, 0.05), iron_d(792 + int(zz * 10) + int(s > 0), rivets=(0.07, 0.02)))
	beam(pm, (xo1, -(DOOR_HW + 0.14), DOOR_H + 0.1), (xo1, DOOR_HW + 0.14, DOOR_H + 0.1), 0.16, WALL_T + 0.1, fw, up=(1, 0, 0))
	slab(pm, (xo1 + WALL_T / 2 + 0.06, 0.0, DOOR_H + 0.3), (0.05, 2 * DOOR_HW + 0.4, 0.24), carving(796, DOOR_H + 0.18, DOOR_H + 0.42, (2 * DOOR_HW + 0.4) / 3, xo1 + WALL_T / 2 + 0.06 - (DOOR_HW + 0.2)), b=0.01)
	# door lanterns on iron arms either side of the doorway
	for s in (-1, 1):
		p = np.array([CX1 + 0.02, s * (DOOR_HW + 0.55), 1.95])
		chain(pm, [p, p + (0.32, 0, 0), p + (0.32, 0, -0.05)], 0.03, 0.035, iron_d(800 + int(s > 0)), up=(0, 0, 1), over=0.01)
		slab(pm, p + (0.01, 0, 0), (0.02, 0.1, 0.16), iron_d(802 + int(s > 0), rivets=(0.06, 0.02)))
		lantern(pm, p + (0.32, 0, -0.45), 804 + int(s > 0), 0.9)


def build_roof():
	"""The captain's deck: the roof slabs (planked on top), the ceiling beams under them, the fascia with an iron edge, the
	carved stern cresting, the two stern lanterns on their posts and the helm's pedestal."""
	pm = PanelModel(PPM)
	f = planks(900, "x", 0.18, 3.0, base=DECKWOOD, tone_amt=0.2)
	xc = (CD_X0 + CD_X1) / 2
	for x0, x1 in ((CD_X0, xc), (xc, CD_X1)):
		for y0, y1 in ((-CD_HW, 0.0), (0.0, CD_HW)):
			slab(pm, ((x0 + x1) / 2, (y0 + y1) / 2, WALL_TOP + CD_T / 2), (x1 - x0, y1 - y0, CD_T), f, b=0.01, axis=1)
	# ceiling beams: from wall to wall, 2.6 m off the floor
	nb = 6
	for i in range(nb + 1):
		x = CX0 + WALL_T + 0.2 + i * (CX1 - CX0 - 2 * WALL_T - 0.4) / nb
		beam(pm, (x, -(CHW - WALL_T), WALL_TOP - CEIL_BEAM_H / 2), (x, CHW - WALL_T, WALL_TOP - CEIL_BEAM_H / 2), 0.14, CEIL_BEAM_H,
			 rw(910 + i, 0.85, REDWOOD_DARK))
	# fascia round the roof's edge, iron capped
	zf = WALL_TOP - 0.06
	for s in (-1, 1):
		slab(pm, (xc, s * (CD_HW + 0.03), zf + 0.05), (CD_X1 - CD_X0 + 0.12, 0.06, 0.3), planks(930 + int(s > 0), "x", 0.15, 4.4, REDWOOD_DARK, False))
	for x in (CD_X0 - 0.03, CD_X1 + 0.03):
		slab(pm, (x, 0.0, zf + 0.05), (0.06, 2 * CD_HW + 0.12, 0.3), planks(932 + int(x > xc), "y", 0.15, 7.2, REDWOOD_DARK, False))
	for s in (-1, 1):
		slab(pm, (xc, s * (CD_HW + 0.03), CD_Z + 0.012), (CD_X1 - CD_X0 + 0.14, 0.08, 0.024), iron_d(934, rivets=(0.18, 0.01)))
	# the stern cresting: a carved board along the aft edge with a rail on top, rising to the corners
	yc = CD_HW - 0.07
	slab(pm, (CD_X0 + 0.07, 0.0, CD_Z + 0.42), (0.07, 2 * yc, 0.7), carving(940, CD_Z + 0.07, CD_Z + 0.77, 2 * yc / 10, CD_X0 + 0.07 - yc), b=0.01)
	beam(pm, (CD_X0 + 0.07, -yc - 0.04, CD_Z + 0.81), (CD_X0 + 0.07, yc + 0.04, CD_Z + 0.81), 0.13, 0.08, rw(941, 0.95))
	for s in (-1, 1):
		p = np.array([CD_X0 + 0.12, s * (CD_HW - 0.12), CD_Z])
		beam(pm, p, p + (0, 0, 1.55), 0.16, 0.16, rw(944 + int(s > 0), 0.8, REDWOOD_DARK), up=(1, 0, 0))
		post_bracket(pm, p, 946 + int(s > 0), 0.11)
		drum(pm, [(0.09, 1.55), (0.11, 1.57), (0.11, 1.62), (0.06, 1.68)], iron_d(948 + int(s > 0)), n=8, t=p)
		arm = [p + (0, 0, 1.45), p + (-0.48, 0, 1.45)]
		chain(pm, arm, 0.05, 0.06, iron_d(950 + int(s > 0)), over=0.02)
		lantern(pm, p + (-0.45, 0, 0.82), 952 + int(s > 0), 1.4)
	# the helm's pedestal: a timber column on an iron foot, a bearing block at the top carrying the wheel's axle
	hp = np.array([HELM_X, 0.0, CD_Z])
	slab(pm, hp + (0, 0, 0.04), (0.5, 0.5, 0.08), iron_d(960, rivets=(0.1, 0.03)), b=0.012)
	beam(pm, hp, hp + (0, 0, 1.0), 0.24, 0.24, rw(961, 0.8, REDWOOD_DARK), up=(1, 0, 0))
	slab(pm, hp + (0, 0, 1.1), (0.3, 0.3, 0.22), rw(962, 0.85, REDWOOD_DARK), b=0.02)
	for zz in (0.3, 0.95):
		slab(pm, hp + (0, 0, zz), (0.27, 0.27, 0.06), iron_d(963 + int(zz * 10), rivets=(0.06, 0.02)), b=0.01)
	rod(pm, (WHEEL_AXLE[0] + 0.32, 0, WHEEL_AXLE[2]), (WHEEL_AXLE[0] - 0.02, 0, WHEEL_AXLE[2]), 0.035, iron_d(966), n=8)
	return pm


def build_stairs():
	"""The two stairs, left and right of the cabin door, rising aft from the main deck to the captain's deck's front edge:
	stringers both sides, fourteen treads, a handrail on posts each side."""
	pm = PanelModel(PPM)
	run = STAIR_FOOT_X - STAIR_TOP_X
	rise = CD_Z / STAIR_STEPS
	tread = run / STAIR_STEPS
	for s in (-1, 1):
		y0, y1 = s * STAIR_Y0, s * STAIR_Y1
		k = 1000 + (0 if s > 0 else 100)
		for i in range(STAIR_STEPS):
			x = STAIR_FOOT_X - (i + 0.5) * tread
			z = (i + 1) * rise - 0.025
			slab(pm, (x - 0.02, (y0 + y1) / 2, z), (tread + 0.06, abs(y1 - y0) - 0.04, 0.05), planks(k + i, "y", 0.3, 9.0, REDWOOD, False), b=0.008)
		for j, y in enumerate((y0, y1)):
			a = np.array([STAIR_FOOT_X + 0.12, y, 0.02])
			b = np.array([STAIR_TOP_X - 0.02, y, CD_Z - 0.06])
			beam(pm, a, b, 0.07, 0.3, rw(k + 40 + j, 0.82, REDWOOD_DARK), up=(0, 0, 1), bev=0.012)
			# handrail: three posts on the stringer and a rail along the slope, iron straps at the posts
			ph = 0.92
			posts = [0.04, 0.5, 0.96]
			for q, t in enumerate(posts):
				p = a + (b - a) * t + (0, 0, 0.12)
				beam(pm, p, p + (0, 0, ph), 0.07, 0.07, rw(k + 50 + j * 4 + q, 0.85), up=(1, 0, 0))
			pa = a + (b - a) * posts[0] + (0, 0, 0.12 + ph)
			pb = a + (b - a) * posts[-1] + (0, 0, 0.12 + ph)
			beam(pm, pa, pb, 0.08, 0.06, rw(k + 60 + j, 0.95), up=(0, 0, 1), over=0.06)
	return pm


def build_wing():
	"""The left wing in its hinge frame (x = span out from the hinge, y = chord, z = the hinge axis, which points DOWN for the
	left wing: the frame sits on the -z face, i.e. on top). A cloth sheet tapering to the tip, a redwood spar and ribs, iron
	fittings at the root, rope where they cross. The right wing is its mirror in z (export flips it)."""
	pm = PanelModel(PPM)
	c, t, S = WING_CHORD, 0.02, WING_SPAN
	q = lambda cx, rr, deg: (cx + rr * math.cos(math.radians(deg)), rr * math.sin(math.radians(deg)))
	sec_at = lambda c: [q(0.5 * t, 0.5 * t, a) for a in (112.5, 157.5, 202.5, 247.5)] + [(0.35 * c, -0.5 * t), (0.7 * c, -0.44 * t)] + \
		[q(c - 0.4 * t, 0.4 * t, a) for a in (-67.5, -22.5, 22.5, 67.5)] + [(0.7 * c, 0.44 * t), (0.35 * c, 0.5 * t)]
	taper = lambda s: 1.0 - (1.0 - WING_TIP_CHORD / WING_CHORD) * s
	r, d_max = 0.025, 0.004
	ths = np.radians([82, 60, 38, 16])
	ring_at = lambda tp, d, z: [(px, py, z) for px, py in inset(_ccw(sec_at(c * tp)), d)]
	rings = [ring_at(taper(0.0), d_max * (1 - math.cos(th)) / (1 - math.cos(ths[0])), r - r * math.sin(th)) for th in ths] + \
			[ring_at(taper(s), 0.0, s * S) for s in (r / S, 0.25, 0.5, 0.75, (S - r) / S)] + \
			[ring_at(taper(1.0), d_max * (1 - math.cos(th)) / (1 - math.cos(ths[0])), S - r + r * math.sin(th)) for th in ths[::-1]]
	R = np.array([[0, 0, 1], [1, 0, 0], [0, 1, 0]], float)
	g = np.array([ring + [ring[0]] for ring in rings])
	cloth = sk.cloth_paint(1200, S, WING_CHORD, WING_TIP_CHORD)       # the Skiff's woven cloth, toned to the Barge's canvas
	field = lambda P: cloth(P) * (CANVAS / sk.CLOTH)[None, :]
	board = [pm.skin(g, field), pm.cap(g[0, :-1][::-1], (0, 0, -1), field), pm.cap(g[-1, :-1], (0, 0, 1), field)]
	PanelModel.move(board, M4(R, (0, 0, -0.015 - t / 2)))
	zt = -0.015 - t - 0.045
	spar_y = lambda s: 0.38 * c * taper(s)
	timber(pm, (0.08, spar_y(0.02), zt), (0.96 * S, spar_y(0.96), zt), 0.11, 0.09, rw(1201, 0.9), up=(0, 0, 1))
	for s in (0.22, 0.47, 0.72, 0.95):
		y1 = 0.93 * c * taper(s)
		timber(pm, (s * S, 0.07, zt + 0.01), (s * S, y1, zt + 0.01), 0.07, 0.06, rw(1202 + int(s * 100), 0.85), up=(0, 0, 1))
		lash(pm, (s * S, spar_y(s), zt), (1, 0, 0), 0.11, 0.09, rope(1210 + int(s * 100)), turns=0.09)
	timber(pm, (0.0, 0.03, zt + 0.005), (0.0, 0.7 * c, zt + 0.005), 0.13, 0.1, rw(1220, 0.8), up=(0, 0, 1))   # root batten
	slab(pm, (0.06, 0.25, zt), (0.2, 0.42, 0.13), iron_d(1221, rivets=(0.08, 0.03)), b=0.012)                  # root fitting
	rod(pm, (0, 0.06, 0.12), (0, 0.06, zt - 0.1), 0.045, iron_d(1222), n=8)                                    # hinge pin
	return pm


def build_capstan_head():
	"""The capstan's turning head (the Crank, turns about local z), origin on the spindle at the fixed barrel's top: a waisted
	drum with iron bands, six square bar sockets and the six capstan bars at hand height."""
	pm = PanelModel(PPM)
	drum(pm, [(0.34, 0.0), (0.36, 0.02), (0.36, 0.1), (0.29, 0.2), (0.27, 0.3), (0.33, 0.36), (0.35, 0.47), (0.33, 0.5)], rw(1300, 0.9), n=16)
	for zz in (0.06, 0.43):
		drum(pm, [(0.362, zz - 0.03), (0.372, zz - 0.02), (0.372, zz + 0.02), (0.362, zz + 0.03)], iron_d(1301 + int(zz * 10)), n=16)
	for i in range(6):
		ang = 2 * math.pi * i / 6
		d = np.array([math.cos(ang), math.sin(ang), 0.0])
		timber(pm, d * 0.22 + (0, 0, CAP_BAR_Z), d * CAP_BAR_R + (0, 0, CAP_BAR_Z), 0.075, 0.075, rw(1310 + i, 0.95, REDWOOD_PALE), up=(0, 0, 1))
		slab(pm, d * 0.36 + (0, 0, CAP_BAR_Z), (0.1, 0.1, 0.12), iron_d(1320 + i, rivets=(0.05, 0.02)), R=sk.frame(d), b=0.01)
		lash(pm, d * (CAP_BAR_R - 0.18) + (0, 0, CAP_BAR_Z), d, 0.075, 0.075, rope(1330 + i), turns=0.12)
	return pm


def build_drive_frame():
	"""The fixed parts of the Levite Drive: on the deck the capstan's barrel (iron-banded, a pawl ring at its foot), the iron
	spindle through the head with a levite crystal on top; under the deck the ring of eight timbers hung from the beams on four
	hangers, the crossed lower yoke with its bearing, the upper bearing plate and the brake shoe's pivot block."""
	pm = PanelModel(PPM)
	c = np.array([CAP_X, 0.0, 0.0])
	drum(pm, [(0.46, 0.0), (0.5, 0.02), (0.5, 0.1), (0.42, 0.16), (0.4, 0.5), (0.36, CAP_BASE_TOP)], rw(1400, 0.85, REDWOOD_DARK), n=16, t=c)
	for zz in (0.12, 0.47):
		r = 0.505 if zz < 0.3 else 0.405
		drum(pm, [(r - 0.01, zz - 0.035), (r + 0.008, zz - 0.025), (r + 0.008, zz + 0.025), (r - 0.01, zz + 0.035)], iron_d(1401 + int(zz * 10)), n=16, t=c)
	for i in range(8):
		ang = 2 * math.pi * (i + 0.5) / 8
		d = np.array([math.cos(ang), math.sin(ang), 0.0])
		slab(pm, c + d * 0.52 + (0, 0, 0.06), (0.08, 0.16, 0.12), iron_d(1410 + i, rivets=(0.06, 0.02)), R=sk.frame(d), b=0.01)
	rod(pm, c + (0, 0, CAP_BASE_TOP - 0.02), c + (0, 0, CAP_BASE_TOP + 0.95), 0.06, iron_d(1420), n=8)
	drum(pm, [(0.07, CAP_BASE_TOP + 0.93), (0.1, CAP_BASE_TOP + 0.95), (0.1, CAP_BASE_TOP + 1.0), (0.06, CAP_BASE_TOP + 1.03)], iron_d(1421), n=8, t=c)
	sk.build_levite_chunk(pm, 1422, c + (0, 0, CAP_BASE_TOP + 1.13), 0.3, 0.12)
	# under the deck: the ring, its hangers and the yoke
	z = ROT_Z
	n = 8
	corners = [np.array([CAP_X + RING_R / math.cos(math.pi / n) * math.cos(2 * math.pi * (i + 0.5) / n),
						 RING_R / math.cos(math.pi / n) * math.sin(2 * math.pi * (i + 0.5) / n), z]) for i in range(n)]
	for i in range(n):
		a, b = corners[i], corners[(i + 1) % n]
		timber(pm, a, b, 0.16, 0.18, rw(1430 + i, 0.85), up=(0, 0, 1), over=0.08)
		dd = (b - a) / np.linalg.norm(b - a)
		drum(pm, [(0.12, -0.05), (0.135, -0.04), (0.135, 0.04), (0.12, 0.05)], iron_d(1440 + i), n=8, R=sk.frame(dd), t=b)
	for i in range(4):
		ang = math.pi / 4 + i * math.pi / 2
		p = np.array([CAP_X + RING_R * math.cos(ang), RING_R * math.sin(ang), z + 0.07])
		timber(pm, p, (p[0], p[1], -DT - 0.02), 0.11, 0.11, rw(1450 + i, 0.8), up=(1, 0, 0))
		slab(pm, (p[0], p[1], -DT - 0.06), (0.22, 0.22, 0.08), iron_d(1455 + i, rivets=(0.06, 0.02)), b=0.01)
	zy = z - 0.13
	for i, ang in enumerate((math.pi / 4, 3 * math.pi / 4)):
		d = np.array([math.cos(ang), math.sin(ang), 0.0])
		timber(pm, c - d * (RING_R + 0.06) + (0, 0, zy), c + d * (RING_R + 0.06) + (0, 0, zy - 0.002 * i), 0.12, 0.1, rw(1460 + i, 0.85), up=(0, 0, 1))
	drum(pm, [(0.07, zy - 0.08), (0.11, zy - 0.065), (0.11, zy + 0.06), (0.08, zy + 0.08)], iron_d(1465), n=12, t=(CAP_X, 0, 0))
	drum(pm, [(0.12, -DT - 0.04), (0.17, -DT - 0.03), (0.17, -DT), (0.13, -DT + 0.005)], iron_d(1466), n=12, t=(CAP_X, 0, 0))
	bp = np.array(BRAKE_PIVOT)
	slab(pm, bp + (0, 0, 0.06), (0.14, 0.26, 0.14), iron_d(1467, rivets=(0.07, 0.02)), b=0.012)
	timber(pm, bp + (0, 0, 0.1), (bp[0], 0.0, -DT - 0.02), 0.1, 0.1, rw(1468, 0.8), up=(1, 0, 0))
	return pm


def build_levite_rotor():
	"""The rotor (spins about local z), origin on the axle at the arms' height: an iron axle up to the deck, the hub with the
	brake drum on top, six arms each carrying a raw levite crystal strapped on with rope and iron."""
	pm = PanelModel(PPM)
	rod(pm, (0, 0, -0.26), (0, 0, -DT - 0.06 - ROT_Z), 0.05, iron_d(1500), n=8)
	drum(pm, [(0.15, -0.14), (0.2, -0.12), (0.2, 0.09), (0.16, 0.11)], rw(1501, 0.85), n=16)
	d0, d1 = DRUM_Z0 - ROT_Z, DRUM_Z1 - ROT_Z
	drum(pm, [(0.18, d0 - 0.008), (DRUM_R, d0 + 0.008), (DRUM_R, d1 - 0.008), (0.2, d1 + 0.006)], iron_d(1502), n=20)
	drum(pm, [(0.07, -0.17), (0.1, -0.155), (0.1, -0.12), (0.07, -0.105)], iron_d(1503), n=12)
	rng = np.random.default_rng(1510)
	for i in range(ARMS):
		ang = 2 * math.pi * i / ARMS + rng.uniform(-0.05, 0.05)
		d = np.array([math.cos(ang), math.sin(ang), 0.0])
		timber(pm, d * ARM_R0, d * (ARM_R1 + 0.05), 0.12, 0.1, rw(1520 + i), up=(0, 0, 1))
		drum(pm, [(0.075, -0.04), (0.09, -0.03), (0.09, 0.03), (0.075, 0.04)], iron_d(1530 + i), n=8, R=sk.frame(d), t=d * 0.3)
		size = rng.uniform(0.2, 0.24)
		sk.build_levite_chunk(pm, 1540 + i, d * CHUNK_R, ang, size)
		lash(pm, d * (CHUNK_R - size - 0.05), d, 0.12, 0.1, rope(1550 + i), turns=0.08)
		perp = np.array([-d[1], d[0], 0.0])
		for s in (-1, 1):
			a0 = d * (CHUNK_R - size - 0.05) + perp * s * 0.05 + (0, 0, 0.07)
			a1 = d * CHUNK_R + perp * s * 0.045 + (0, 0, size * 1.05)
			a2 = d * (CHUNK_R + size + 0.04) + perp * s * 0.04
			chain(pm, [a0, a1, a2], 0.028, 0.028, rope(1560 + i * 2 + int(s > 0)), up=(0, 0, 1), over=0.01)
	return pm


def build_brake_lever():
	"""Origin = its pivot on the deck: an iron fork block, the lever (iron-shod redwood) leaning aft, a rope grip."""
	pm = PanelModel(PPM)
	slab(pm, (0, 0, 0.05), (0.3, 0.16, 0.1), iron_d(1600, rivets=(0.07, 0.02)), b=0.012)
	rod(pm, (0, -0.11, 0.08), (0, 0.11, 0.08), 0.022, iron_d(1601), n=8)
	top = np.array([-0.2, 0.0, 1.05])
	timber(pm, (0.02, 0, 0.03), top, 0.07, 0.06, rw(1602, 0.85, REDWOOD_DARK), up=(0, 1, 0))
	lash(pm, top * 0.85, top / np.linalg.norm(top), 0.07, 0.06, rope(1603), turns=0.18, up=(0, 1, 0))
	drum(pm, [(0.035, 0.0), (0.045, 0.01), (0.045, 0.06), (0.03, 0.08)], iron_d(1604), n=8, R=sk.frame(top / np.linalg.norm(top)), t=top)
	return pm


def build_brake_shoe():
	"""Origin = its pivot under the deck: an iron pin, the arm hanging down to the drum, a redwood shoe curved to it."""
	pm = PanelModel(PPM)
	rod(pm, (0, -0.1, 0), (0, 0.1, 0), 0.02, iron_d(1650), n=8)
	shoe_z = (DRUM_Z0 + DRUM_Z1) / 2 - BRAKE_PIVOT[2]
	shoe_x = DRUM_R + 0.05 - (BRAKE_PIVOT[0] - CAP_X)
	timber(pm, (0, 0, 0.02), (shoe_x + 0.05, 0, shoe_z), 0.08, 0.07, iron_d(1651), up=(0, 1, 0), over=0.02)
	for k in (-1, 0, 1):
		a0, a1 = math.radians(k * 20 - 10), math.radians(k * 20 + 10)
		rr = DRUM_R + 0.04
		p0 = np.array([rr * math.cos(a0), rr * math.sin(a0), 0]) - (BRAKE_PIVOT[0] - CAP_X, 0, 0)
		p1 = np.array([rr * math.cos(a1), rr * math.sin(a1), 0]) - (BRAKE_PIVOT[0] - CAP_X, 0, 0)
		timber(pm, p0 + (0, 0, shoe_z), p1 + (0, 0, shoe_z), 0.06, DRUM_Z1 - DRUM_Z0 - 0.006, rw(1652 + k, 0.8), up=(0, 0, 1), over=0.004)
	return pm


def build_wheel():
	"""The ship's wheel (the Tiller child, turns about local z = its axle), origin at the hub: an iron-banded hub, eight
	spokes through a redwood rim to turned handles."""
	pm = PanelModel(PPM)
	drum(pm, [(0.07, -0.08), (0.1, -0.07), (0.1, 0.07), (0.07, 0.08)], rw(1700, 0.85, REDWOOD_DARK), n=12)
	for zz in (-0.05, 0.05):
		drum(pm, [(0.102, zz - 0.015), (0.108, zz - 0.01), (0.108, zz + 0.01), (0.102, zz + 0.015)], iron_d(1701 + int(zz > 0)), n=12)
	n = 16
	rim = [np.array([WHEEL_R * 0.86 * math.cos(2 * math.pi * (i + 0.5) / n), WHEEL_R * 0.86 * math.sin(2 * math.pi * (i + 0.5) / n), 0.0]) for i in range(n)]
	for i in range(n):
		a, b = rim[i], rim[(i + 1) % n]
		timber(pm, a, b, 0.07, 0.05, rw(1710 + i, 0.95), up=(0, 0, 1), over=0.025)
	for i in range(8):
		ang = 2 * math.pi * i / 8
		d = np.array([math.cos(ang), math.sin(ang), 0.0])
		timber(pm, d * 0.08, d * WHEEL_R, 0.04, 0.04, rw(1730 + i, 0.9), up=(0, 0, 1))
		drum(pm, [(0.025, 0.0), (0.033, 0.02), (0.03, 0.1), (0.035, 0.15), (0.02, 0.18)], rw(1740 + i, 1.0, REDWOOD_PALE), n=8,
			 R=sk.frame(d), t=d * (WHEEL_R - 0.01))
	drum(pm, [(0.06, 0.07), (0.06, 0.1), (0.035, 0.13), (0.03, 0.14)], iron_d(1750), n=8)
	return pm


def build_net():
	"""The cargo net between the pontoon bows: a side pole along each pontoon's inner top edge, the spreader pole across the
	stems, iron rings at the corners, and the rope mesh sagging between; origin at NET_ORIGIN (the HullNet child)."""
	pm = PanelModel(PPM)
	for s in (-1, 1):
		pts = [net_rim_point(u, s) + (0, 0, 0.05) for u in np.linspace(0, 1, 6)]
		chain(pm, pts, 0.1, 0.1, rw(1800 + int(s > 0), 0.85), up=(0, 0, 1), over=0.06)
		for u in (0.0, 1.0):
			p = net_rim_point(u, s) + (0, 0, 0.05)
			ring = [p + np.array([0.06 * math.sin(a), 0.0, 0.08 + 0.06 * math.cos(a)]) for a in np.linspace(0, 2 * math.pi, 9)]
			chain(pm, ring, 0.022, 0.022, iron_d(1802 + int(s > 0) + int(u * 2)), up=(0, 1, 0), over=0.006)
	x1, hw1, z1 = net_rim(1.0)
	beam(pm, (x1, -hw1 - 0.25, z1 + 0.1), (x1, hw1 + 0.25, z1 + 0.1), 0.14, 0.14, rw(1806, 0.9))
	for s in (-1, 1):
		lash(pm, (x1, s * hw1, z1 + 0.1), (0, 1, 0), 0.14, 0.14, rope(1807 + int(s > 0)), turns=0.12)
	# the bow lantern: hung on a short chain from the spreader pole's middle, over the net
	chain(pm, [(x1, 0.0, z1 + 0.03), (x1, 0.0, z1 - 0.2)], 0.02, 0.02, iron_d(1809), up=(1, 0, 0))
	lantern(pm, (x1, 0.0, z1 - 0.72), 1810, 1.3)
	seed = 1820
	for v in np.linspace(-1, 1, 11)[1:-1]:
		pts = [net_point(u, v) for u in np.linspace(0, 1, 9)]
		for p, q in zip(pts, pts[1:]):
			rod(pm, p, q, 0.016, rope(seed, turn=0.016), n=8)
			seed += 1
	for u in np.linspace(0, 1, 9)[1:-1]:
		pts = [net_point(u, v) for v in np.linspace(-1, 1, 11)]
		for p, q in zip(pts, pts[1:]):
			rod(pm, p, q, 0.016, rope(seed, turn=0.016), n=8)
			seed += 1
	PanelModel.move(pm.parts, M4(np.eye(3), -np.asarray(NET_ORIGIN)))
	return pm


def net_rim(u):
	"""The net's rim at u (0 = the front beam, 1 = the spreader pole): (x, half width, z) along the pontoons' inner tops."""
	x = NET_X0 + (NET_X1 - NET_X0) * u
	hw = PY - 0.7 * p_beam(x)
	z = max(p_sheer(x), 0.12)
	return x, hw, z


def net_rim_point(u, s):
	x, hw, z = net_rim(u)
	return np.array([x, s * hw, z])


def net_point(u, v):
	x, hw, z = net_rim(u)
	sag = (1.0 - abs(2.0 * u - 1.0) ** 5) * (1.0 - abs(v) ** 5)
	return np.array([x, v * hw, z - NET_SAG * sag])


NET_ORIGIN = tuple(float(c) for c in np.round(net_point(0.5, 0.0) + np.array([0.0, 0.0, NET_SAG * 0.5]), 3))


def crate_slots():
	"""Five crates in fill order (one per 20 % of the hold's slots taken): the net's middle, left, right, two on top."""
	floor = net_point(0.5, 0.0)[2] + 0.02 + CRATE / 2
	xc = net_rim(0.5)[0]
	s = CRATE + 0.06
	return [((xc, 0.0, floor), 4.0), ((xc - 0.05, s, floor + 0.02), -6.0), ((xc + 0.04, -s, floor + 0.02), 7.0),
			((xc, s / 2, floor + CRATE + 0.01), -10.0), ((xc + 0.03, -s / 2, floor + CRATE + 0.01), 5.0)]


def build_crate():
	"""A slatted cargo crate, CRATE m a side (the Skiff's crate, made at the Barge's size)."""
	old = sk.CRATE
	sk.CRATE = CRATE
	try:
		return sk.build_crate()
	finally:
		sk.CRATE = old


def build_supports():
	"""The construction cradle: under each pontoon at four stations a beam under the keel on two A-legs, chocks either side
	of the keel, side props to the pontoon sides."""
	pm = PanelModel(PPM)
	ground = KEEL - SUPPORT_LIFT
	top = KEEL - 0.07
	for s in (-1, 1):
		yc = s * PY
		for i, x in enumerate(SUPPORT_X):
			k = 1900 + i * 10 + (5 if s > 0 else 0)
			beam(pm, (x, yc - 1.0, top), (x, yc + 1.0, top), 0.14, 0.14, rw(k, 0.75), up=(0, 0, 1))
			for side in (-1, 1):
				for lean in (-1, 1):
					timber(pm, (x, yc + side * 0.75, top), (x + lean * 0.28, yc + side * 1.0, ground), 0.1, 0.1, rw(k + 1 + side + lean, 0.75),
						   up=(1, 0, 0), over=0.02)
				lash(pm, (x, yc + side * 0.75, top), (0, 1, 0), 0.14, 0.14, rope(k + 4))
				slab(pm, (x, yc + side * 0.25, top + 0.1), (0.16, 0.14, 0.12), rw(k + 6 + side, 0.75), b=0.012)
			beam(pm, (x - 0.24, yc - 1.05, ground + 0.18), (x + 0.24, yc + 1.05, ground + 0.18), 0.07, 0.07, rw(k + 8, 0.7))
		for x in (-5.5, 4.5):
			zz = p_keel(x) + 0.55 * (p_sheer(x) - p_keel(x))
			timber(pm, (x, s * (PY + PB + 1.0), ground), (x, s * (PY + PB + 0.03), zz), 0.09, 0.09, rw(1990 + int(x > 0) + int(s > 0) * 2, 0.75),
				   up=(1, 0, 0))
	return pm


# ------------------------------------------------------------------------------------------------- finish and export
TEX_SIZES = [(256, 256), (512, 512), (1024, 512), (1024, 1024), (2048, 1024), (2048, 2048)]


def finish(name, build):
	"""Lay the panels out on the smallest texture they fit (starting from an estimate of their area), check the rules: no
	standalone triangles, every panel on whole pixels, no corner sticking out (MODEL_RULES.md)."""
	pm = build()
	area = sum(pm._measure(p)["w"] * pm._measure(p)["h"] for p in pm.parts)
	first = next((i for i, (w, h) in enumerate(TEX_SIZES) if w * h * 0.6 >= area), len(TEX_SIZES) - 1)
	for size in TEX_SIZES[first:]:
		pm.tex = size
		try:
			m, img = pm.finish(packer="skyline")
			break
		except AssertionError:
			pm = build()
			continue
	else:
		raise RuntimeError(f"{name}: no texture size fits ({area} px of panels)")
	s, _, bad, _, _ = quadkit.peaks(m)
	if bad:
		start, left, sharpest = quadkit.settle_peaks(m)
		print(f"  {name}: {start} corners stuck out, settled to {left} (sharpest {sharpest:.1f} deg)")
		assert left == 0, f"{name}: {left} corners still stick out"
	rep = quadkit.panelize(m, img.size, name=name)
	assert rep["standalone"] == 0 and rep["whole_pixel_panels"] == rep["panels"], rep
	return m, img, rep


def mirror_y(m):
	"""The right pontoon: the left one mirrored through the boat's centre plane, faces turned back the right way."""
	out = Mesh(m.tris * np.array([1, -1.0, 1]), m.mat.copy())
	out.tris = out.tris[:, ::-1]
	out.uv = m.uv[:, ::-1].copy()
	out.face_normals = np.asarray(m.face_normals) * np.array([1, -1.0, 1])
	return out


def write_model(name, m, img, texture=None):
	"""OBJ + PNG + vmat + vmdl. A mirrored model (texture = its source's name) shares the source's PNG and writes no copy."""
	out_dir = os.path.join(ROOT, "Assets", *REL_DIR.split("/"))
	os.makedirs(out_dir, exist_ok=True)
	e = Mesh(m.tris @ sk.ENGINE_YAW.T, m.mat)
	e.uv = m.uv
	e.face_normals = np.asarray(m.face_normals) @ sk.ENGINE_YAW.T
	export.write_obj(os.path.join(out_dir, f"{name}.obj"), e, name)
	png = texture or name
	if texture is None:
		img.save(os.path.join(out_dir, f"{name}.png"))
	with open(os.path.join(out_dir, f"{name}.vmat"), "w", newline="\n") as f:
		f.write(f"// {name} - Tools/item_models/barge_models.py\n" + export.vmat_text(f"{REL_DIR}/{png}.png", 0.85, 1.0, flat=False))
	vmdl = export.VMDL[:export.VMDL.index("\t\t\t{{\n\t\t\t\t_class = \"PhysicsShapeList\"")] + \
		export.VMDL[export.VMDL.index("\t\t\t{{\n\t\t\t\t_class = \"RenderMeshList\""):]
	with open(os.path.join(out_dir, f"{name}.vmdl"), "w", newline="\n") as f:
		f.write(vmdl.format(name=name, vmat=f"{REL_DIR}/{name}.vmat", obj=f"{REL_DIR}/{name}.obj", scale=export.IMPORT_SCALE))


def model_path(key):
	return f"{REL_DIR}/barge_{key}_{VERSION}.vmdl"


# ------------------------------------------------------------------------------------------------------------- layout
def wing_frame(side, phi):
	"""The wing's rotation (columns = its local x, y, z in the model frame) and hinge point, swept phi degrees from square to
	the hull toward the stern. side +1 = left (its local z points down), -1 = right (mirrored model, local z up)."""
	dl = math.radians(WING_DIHEDRAL)
	up = np.array([0.0, side * math.cos(dl), math.sin(dl)])
	ex = np.array([1.0, 0.0, 0.0])
	R = np.stack([up, ex, np.cross(up, ex)], axis=1)
	return R @ rot_matrix("z", -phi), np.array([WING_X, side * WING_HY, WING_Z])


def stair_ramp(side):
	"""The stair's walking ramp collider: centre, size (along the slope, width, thickness) and pitch (deg, nose up toward the
	stern), its top face on the treads' front edges. Its rotation is rot_matrix("y", pitch): local x runs down the slope toward the
	foot (+x), local z is the slope's up normal."""
	run = STAIR_FOOT_X - STAIR_TOP_X
	L = math.hypot(run, CD_Z)
	pitch = math.degrees(math.atan2(CD_Z, run))
	t = 0.1
	n = np.array([math.sin(math.radians(pitch)), 0.0, math.cos(math.radians(pitch))])   # up from the slope (toward +x, up)
	# the treads' back corners lie on the line foot -> top; half a riser above it the feet meet the treads' middles
	mid = np.array([(STAIR_FOOT_X + STAIR_TOP_X) / 2, side * (STAIR_Y0 + STAIR_Y1) / 2, CD_Z / 2 + 0.45 * CD_Z / STAIR_STEPS]) - n * t / 2
	return mid, (L, STAIR_Y1 - STAIR_Y0, t), pitch


def colliders():
	"""Every box collider, per prefab object: (centre m, size m, rotation quaternion or None). The hull rests on the two
	keel boxes; the deck, the cabin floor (the deck), the stairs, the captain's deck and the rails can all be walked and built
	on (the Barge is a buildable deck)."""
	box = {"Part_Hulls": [], "Part_Deck": [], "Part_Cabin": [], "Part_DriveModule": [], "Part_Supports": []}
	for s in (-1, 1):
		yc = s * PY
		box["Part_Hulls"] += [((-1.25, yc, -0.66), (13.5, 2.15, 1.08), None),
							  ((-1.25, yc, (KEEL + -1.2) / 2), (13.5, 1.3, -1.2 - KEEL), None),
							  ((7.25, yc, -0.65), (3.5, 1.7, 1.3), None),
							  ((10.6, yc, 0.15), (3.4, 0.7, 1.4), None),
							  ((-9.9, yc, -0.85), (3.8, 1.3, 1.3), None)]
	box["Part_Deck"] += [(((DX0 + DX1) / 2, 0.0, -DT / 2), (DX1 - DX0, 2 * DHW, DT), None),
						 ((DX1 + 0.15, 0.0, 0.06), (0.3, 2 * DHW, 0.36), None)]
	ye = DHW - 0.08
	for s in (-1, 1):
		for a, b in ((DX0 + 0.08, RAIL_GAP[0]), (RAIL_GAP[1], DX1 - 0.25)):
			box["Part_Deck"].append((((a + b) / 2, s * ye, RAIL_H / 2 + 0.02), (b - a, 0.12, RAIL_H + 0.08), None))
		y0, y1 = CHW + 0.12, ye
		box["Part_Deck"].append(((DX0 + 0.08, s * (y0 + y1) / 2, RAIL_H / 2 + 0.02), (0.12, y1 - y0, RAIL_H + 0.08), None))
		# cabin walls (the windows are glass: the walls are solid)
		box["Part_Cabin"].append((((CX0 + CX1) / 2, s * (CHW - WALL_T / 2), WALL_TOP / 2), (CX1 - CX0, WALL_T, WALL_TOP), None))
		y0, y1 = DOOR_HW + 0.02, CHW
		box["Part_Cabin"].append(((CX1 - WALL_T / 2, s * (y0 + y1) / 2, WALL_TOP / 2), (WALL_T, y1 - y0, WALL_TOP), None))
		# captain's deck rails: the side, the front outboard and inboard of the stair top
		yc = s * (CD_HW - 0.07)
		box["Part_Cabin"].append((((CD_X0 + CD_X1) / 2, yc, CD_Z + RAIL_H / 2 + 0.02), (CD_X1 - CD_X0, 0.12, RAIL_H + 0.08), None))
		for a, b in ((STAIR_Y1 + 0.05, CD_HW - 0.07), (0.0, STAIR_Y0 - 0.05)):
			box["Part_Cabin"].append(((CD_X1 - 0.07, s * (a + b) / 2, CD_Z + RAIL_H / 2 + 0.02), (0.12, b - a, RAIL_H + 0.08), None))
		# the stairs: a ramp each, a handrail box on each side
		mid, size, pitch = stair_ramp(s)
		box["Part_Cabin"].append((tuple(mid), size, sk.quat(rot_matrix("y", pitch))))
		for y in (STAIR_Y0, STAIR_Y1):
			hm = np.array([mid[0], s * y, mid[2] + 0.62])
			box["Part_Cabin"].append((tuple(hm), (size[0] - 0.2, 0.08, 1.0), sk.quat(rot_matrix("y", pitch))))
	box["Part_Cabin"] += [((CX0 + WALL_T / 2, 0.0, WALL_TOP / 2), (WALL_T, 2 * CHW, WALL_TOP), None),
						  ((CX1 - WALL_T / 2, 0.0, (DOOR_H + 0.02 + WALL_TOP) / 2), (WALL_T, 2 * DOOR_HW + 0.04, WALL_TOP - DOOR_H - 0.02), None),
						  (((CD_X0 + CD_X1) / 2, 0.0, WALL_TOP + CD_T / 2), (CD_X1 - CD_X0, 2 * CD_HW, CD_T), None),
						  ((CD_X0 + 0.07, 0.0, CD_Z + 0.42), (0.12, 2 * CD_HW, 0.84), None),
						  ((HELM_X, 0.0, CD_Z + 0.6), (0.34, 0.34, 1.2), None)]
	box["Part_DriveModule"] += [((CAP_X, 0.0, CAP_BASE_TOP / 2), (1.0, 1.0, CAP_BASE_TOP), None)]
	for s in (-1, 1):
		for x in SUPPORT_X:
			box["Part_Supports"].append(((x, s * PY, KEEL - SUPPORT_LIFT / 2), (0.6, 2.1, SUPPORT_LIFT), None))
	return box


def layout():
	"""The child objects' poses the prefab takes (engine units); printed by main and used by write_prefab."""
	eng = lambda v: ",".join(f"{c * U:.3f}" for c in v)
	out = {}
	for side, nm in ((1, "Wing_L"), (-1, "Wing_R")):
		R, p = wing_frame(side, WING_FOLDED)
		out[nm] = dict(Position=eng(p), Rotation=sk.quat(R))
	out["Rotor"] = dict(Position=eng((CAP_X, 0, ROT_Z)))
	out["CrankHandle"] = dict(Position=eng((CAP_X, 0, CAP_BASE_TOP)))
	out["BrakeLever"] = dict(Position=eng(BRAKE_LEVER_POS))
	out["BrakeHandle"] = dict(Position=eng(BRAKE_LEVER_POS))
	out["BrakeShoe"] = dict(Position=eng(BRAKE_PIVOT))
	out["Tiller"] = dict(Position=eng(WHEEL_AXLE), Rotation=sk.quat(WHEEL_REST))
	out["Seat_Driver"] = dict(Position=eng((SEAT_X, 0, CD_Z)))
	out["HullNet"] = dict(Position=eng(NET_ORIGIN))
	x0, hw0, _ = net_rim(0.0)
	x1, hw1, z1 = net_rim(1.0)
	lo = np.array([x0 - 0.05, -max(hw0, hw1) - 0.05, net_point(0.5, 0.0)[2] - 0.05])
	hi = np.array([x1 + 0.1, max(hw0, hw1) + 0.05, 0.3])
	out["HullNet_box"] = dict(Center=eng((lo + hi) / 2 - np.asarray(NET_ORIGIN)), Scale=eng(hi - lo))
	for i, (c, yaw) in enumerate(crate_slots()):
		out[f"Crate_{i + 1}"] = dict(Position=eng(np.asarray(c) - np.asarray(NET_ORIGIN)), Rotation=sk.quat(rot_matrix("z", yaw)))
	for side, nm in ((1, "QuickGrapple_L"), (-1, "QuickGrapple_R")):
		out[nm] = dict(Position=eng((EYE_X, side * (DHW + FASCIA_T / 2), FASCIA_TOP + 0.024)))
	return out


# ------------------------------------------------------------------------------------------------------------- prefab
def _guid(*parts):
	return str(uuid.uuid5(uuid.NAMESPACE_URL, "survivalgame/vehicle_barge/" + "/".join(str(p) for p in parts)))


def _go(name, position="0,0,0", rotation="0,0,0,1", components=(), children=(), tags="", enabled=True, network_mode=2):
	return {"__guid": _guid("go", name), "__version": 2, "Flags": 0, "Name": name, "Position": position, "Rotation": rotation,
			"Scale": "1,1,1", "Tags": tags, "Enabled": enabled, "NetworkMode": network_mode, "NetworkFlags": 0, "NetworkOrphaned": 0,
			"NetworkTransmit": True, "OwnerTransfer": 1, "Components": list(components), "Children": list(children)}


def _renderer(owner, model):
	return {"__type": "Sandbox.ModelRenderer", "__guid": _guid("mr", owner), "__enabled": True, "Flags": 0,
			"BodyGroups": 18446744073709551615, "CreateAttachments": False, "LodOverride": None, "MaterialGroup": None,
			"MaterialOverride": None, "Materials": None, "Model": model,
			"RenderOptions": {"GameLayer": True, "OverlayLayer": False, "BloomLayer": False, "AfterUILayer": False},
			"RenderType": "On", "Tint": "1,1,1,1"}


def _box(owner, i, centre, size):
	return {"__type": "Sandbox.BoxCollider", "__guid": _guid("box", owner, i), "__enabled": True, "Flags": 0,
			"Center": ",".join(f"{c * U:.3f}" for c in centre), "ColliderFlags": 0, "Elasticity": None, "Friction": 0.9,
			"IsTrigger": False, "OnObjectTriggerEnter": None, "OnObjectTriggerExit": None, "OnTriggerEnter": None, "OnTriggerExit": None,
			"RollingResistance": None, "Scale": ",".join(f"{c * U:.3f}" for c in size), "Static": False, "Surface": None,
			"SurfaceVelocity": "0,0,0"}


def _boxes_and_rotated(owner, boxes):
	"""Unrotated boxes go on the object itself; a rotated one (the stair ramps) on its own child, posed by its rotation."""
	comps, kids = [], []
	for i, (c, s, q) in enumerate(boxes):
		if q is None:
			comps.append(_box(owner, i, c, s))
		else:
			kids.append(_go(f"{owner}_Ramp_{i}", position=",".join(f"{v * U:.3f}" for v in c), rotation=q,
							components=[_box(owner + "_r", i, (0, 0, 0), s)]))
	return comps, kids


# Mark 2026-12-28, the Barge's feel and flight, written into the prefab's Vehicle component (Code/Vehicles/Vehicle*.cs):
# cruise above the Clover Hills trees (the tallest, an elm or ash at the largest scatter scale: 34.5 m (the far cards' tallest
# variant, TerrainWorldManager.FarImpostors) x 1.15 (Vegetation Scale Max) = 40 m, + 6 m), Space / Ctrl climb 3 m/s between
# 2 m and 40 + 25 = 65 m, heavier and slower to turn than the Skiff (22 mph, turns 18 deg/s).
CLOVER_TALLEST_TREE_M = 40.0          # 34.5 x 1.15 = 39.7, rounded up
VEHICLE = {
	"DisplayName": "Barge", "DriveModel": "Hover", "BuildableDeck": True, "HasHullNet": True, "MapPinIcon": "",
	"ShipUpgradeSet": "barge", "BoardingReachMeters": 2.5,
	"FuelResourceId": "", "FuelLabel": "",
	"HoverCrankStart": True, "HoverEngineIdleSeconds": 0, "HoverCrankCruiseHeightMeters": round(CLOVER_TALLEST_TREE_M + 6.0, 1),
	"HoverSpinUpSeconds": 6, "HoverCrankLetGoSeconds": 4, "HoverSpinDownSeconds": 15, "HoverBrakeHoldSeconds": 1.5,
	"HoverRiseRateMetersPerSecond": 3, "HoverRotorDegreesPerSecond": 360, "HoverCrankDegreesPerSecond": 120,
	"HoverBrakeLeverPullDegrees": 25, "HoverBrakeShoeReleaseDegrees": 8, "HoverTillerSwingDegrees": 120, "HoverTillerTiltDegrees": 0,
	"HoverWingFoldedDegrees": WING_FOLDED, "HoverWingDriveDegrees": WING_DRIVE, "HoverWingTurnDegrees": WING_TURN,
	"HoverWingSwingDegreesPerSecond": 40,
	"HoverIgnoresTrees": True, "HoverHullBottomMeters": -KEEL, "HoverMinHeightMeters": 2,
	"HoverMaxHeightMeters": round(CLOVER_TALLEST_TREE_M + 25.0, 1), "HoverClimbRateMetersPerSecond": 3,
	"HoverPadLengthMeters": 18, "HoverPadWidthMeters": 2 * PY, "HoverLiftFrequencyHz": 0.6, "HoverLiftDampingRatio": 1,
	"HoverLiftLimitMultiple": 2.5, "HoverLevelStrength": 6, "HoverLevelDamping": 4, "HoverYawRateDegreesPerSecond": 18,
	"HoverYawResponse": 0.8, "HoverSideGripPerSecond": 0.5, "HoverUnpoweredSinkRateMetersPerSecond": 0.4,
	"HoverSpinRateDegreesPerSecond": 12, "MaxSpeedMetersPerSecond": 9.8, "HoverBuildUpTopSpeedMetersPerSecond": 0,
	"HoverBuildUpSeconds": 30, "HoverCoastAirDragPerMeter": 0.002, "HoverTurnTopSpeedMetersPerSecond": 7.5,
	"HoverTurnBleedMetersPerSecond2": 0.3, "ReverseSpeedMetersPerSecond": 2.5, "AccelerationMetersPerSecond2": 1.2,
	"BrakeDecelerationMetersPerSecond2": 1.6, "RollingDragMetersPerSecond2": 0.25, "OutOfFuelCoastDragMetersPerSecond2": 0.4,
	"UseReachMeters": 3.5, "ExitSideMeters": 2.0, "FlipCooldownSeconds": 1, "FlipPushLiftFraction": 0.5, "FlipPushSeconds": 0.3,
	"FlipPushWeightMultiple": 0.6, "MaxHealth": 800, "ConstructionOriginHeightMeters": round(-KEEL + SUPPORT_LIFT, 2),
}


def write_prefab():
	"""Write Assets/prefabs/build/vehicle_barge.prefab from the layout and colliders above (run again after changing them)."""
	L = layout()
	B = colliders()

	def part(name, model_keys, extra_children=(), tags="", enabled=True):
		comps, kids = _boxes_and_rotated(name, B.get(name, []))
		renderers = []
		for k in model_keys:
			if len(model_keys) == 1:
				comps.insert(0, _renderer(name, model_path(k)))
			else:
				renderers.append(_go(f"{name}_{k}", components=[_renderer(f"{name}_{k}", model_path(k))]))
		return _go(name, components=comps, children=renderers + kids + list(extra_children), tags=tags, enabled=enabled)

	wing = lambda nm, key: _go(nm, L[nm]["Position"], L[nm]["Rotation"], components=[_renderer(nm, model_path(key))])
	eye = lambda nm, rot: _go(nm, L[nm]["Position"], rot, components=[
		_renderer(nm, "models/vehicles/skiff/skiff_grapple_eye_v2.vmdl"),
		{"__type": "Survival.QuickGrapplePoint", "__guid": _guid("qg", nm), "__enabled": True, "Flags": 0, "AimAssistMeters": 1.2,
		 "EdgeClearanceMeters": 0.25, "FloorBelowMeters": round(FASCIA_TOP + 0.024, 3), "HangDownMeters": 1.1, "HangOutMeters": 0.55,
		 "StandInMeters": 0.9}])
	crates = [_go(f"Crate_{i}", L[f"Crate_{i}"]["Position"], L[f"Crate_{i}"]["Rotation"], components=[_renderer(f"Crate_{i}", model_path("crate"))],
				  enabled=False) for i in range(1, 6)]
	net = _go("HullNet", L["HullNet"]["Position"], tags="vehiclestorage",
			  components=[_renderer("HullNet", model_path("net")), {**_box("HullNet", 0, (0, 0, 0), (1, 1, 1)),
																	"Center": L["HullNet_box"]["Center"], "Scale": L["HullNet_box"]["Scale"]}],
			  children=crates)
	hulls = part("Part_Hulls", ["pontoon_l", "pontoon_r"], [wing("Wing_L", "wing_l"), wing("Wing_R", "wing_r"),
															 eye("QuickGrapple_L", "0,0,0,1"), eye("QuickGrapple_R", "0,0,1,0")])
	deck = part("Part_Deck", ["deck_aft", "deck_fore", "deck_frame", "rails"], [net])
	tiller = _go("Tiller", L["Tiller"]["Position"], L["Tiller"]["Rotation"], components=[_renderer("Tiller", model_path("wheel"))])
	cabin = part("Part_Cabin", ["cabin_sides", "cabin_ends", "roof", "stairs"], [tiller])
	crank = _go("Crank", components=[_renderer("Crank", model_path("capstan"))])
	drive_kids = [
		_go("Rotor", L["Rotor"]["Position"], components=[_renderer("Rotor", model_path("rotor"))]),
		_go("CrankHandle", L["CrankHandle"]["Position"], tags="vehiclecrank",
			components=[_box("CrankHandle", 0, (0, 0, CAP_BAR_Z * 0.5 + 0.1), (0.9, 0.9, 0.7))], children=[crank]),
		_go("BrakeLever", L["BrakeLever"]["Position"], components=[_renderer("BrakeLever", model_path("brake_lever"))]),
		_go("BrakeHandle", L["BrakeHandle"]["Position"], tags="vehiclebrake", components=[_box("BrakeHandle", 0, (-0.06, 0, 0.55), (0.42, 0.3, 1.1))]),
		_go("BrakeShoe", L["BrakeShoe"]["Position"], components=[_renderer("BrakeShoe", model_path("brake_shoe"))]),
	]
	drive = part("Part_DriveModule", ["drive_frame"], drive_kids)
	supports = part("Part_Supports", ["supports"], tags="vehiclescaffold", enabled=False)
	seat = _go("Seat_Driver", L["Seat_Driver"]["Position"], components=[
		{"__type": "Survival.VehicleSeat", "__guid": _guid("seat", 0), "__enabled": True, "Flags": 0, "SeatIndex": 0, "Standing": True}])

	vehicle = {"__type": "Survival.Vehicle", "__guid": _guid("vehicle"), "__enabled": True, "Flags": 0, **VEHICLE}
	root_components = [
		{"__type": "Sandbox.Rigidbody", "__guid": _guid("rb"), "__enabled": True, "Flags": 0, "AngularDamping": 1.0, "EnableImpactDamage": False,
		 "EnhancedCcd": False, "Gravity": True, "GravityScale": 1, "ImpactDamage": 0, "LinearDamping": 0.0,
		 "Locking": {"Pitch": False, "Yaw": False, "Roll": False, "X": False, "Y": False, "Z": False},
		 "MassCenterOverride": ",".join(f"{c * U:.3f}" for c in (-1.5, 0.0, -0.7)), "MassOverride": 12000, "MinImpactDamageSpeed": 0,
		 "MotionEnabled": True, "OverrideMassCenter": True, "RigidbodyFlags": 0, "SleepThreshold": 0, "StartAsleep": False},
		vehicle,
		{"__type": "Survival.ContainerInventory", "__guid": _guid("hold"), "__enabled": True, "Flags": 0, "Columns": 8,
		 "DisplayName": "Barge Cargo Net", "RestrictedSlotIndex": -1, "RestrictedSlotLabel": "", "RestrictedSlotResourceId": "", "SlotCount": 48},
		{"__type": "Survival.DamageReceiver", "__guid": _guid("dmg"), "__enabled": True, "Flags": 0, "DamageMultiplier": 1},
	]
	root = _go("vehicle_barge", "0,0,0", components=root_components, children=[supports, hulls, deck, cabin, drive, seat],
			   tags="vehicle,grapple", network_mode=1)
	root["__properties"] = {"NetworkInterpolation": True, "TimeScale": 1, "WantsSystemScene": True, "Metadata": {},
							"NavMesh": {"Enabled": False, "IncludeStaticBodies": True, "IncludeKeyframedBodies": True, "EditorAutoUpdate": False,
										"AgentHeight": 64, "AgentRadius": 16, "AgentStepSize": 18, "AgentMaxSlope": 40, "ExcludedBodies": "",
										"IncludedBodies": "", "DeferGeneration": False, "CustomBounds": False}}
	root["__variables"] = []
	doc = {"RootObject": root, "ResourceVersion": 2, "ShowInMenu": False, "MenuPath": None, "MenuIcon": None, "DontBreakAsTemplate": False,
		   "__references": [], "__version": 2}
	with open(PREFAB, "w", newline="\n") as f:
		json.dump(doc, f, indent=2)
		f.write("\n")
	print(f"wrote {os.path.relpath(PREFAB, ROOT)}")


# ------------------------------------------------------------------------------------------------------------ previews
BUILDERS = {
	"pontoon_l": lambda: build_pontoon(1), "deck_aft": lambda: build_deck(DECK_XCUTS[:4]), "deck_fore": lambda: build_deck(DECK_XCUTS[3:]),
	"deck_frame": build_deck_frame, "rails": build_rails, "cabin_sides": lambda: build_cabin("sides"),
	"cabin_ends": lambda: build_cabin("ends"), "roof": build_roof, "stairs": build_stairs,
	"wing_l": build_wing, "capstan": build_capstan_head, "drive_frame": build_drive_frame, "rotor": build_levite_rotor,
	"brake_lever": build_brake_lever, "brake_shoe": build_brake_shoe, "wheel": build_wheel, "net": build_net, "crate": build_crate,
	"supports": build_supports,
}
MIRRORS = {"pontoon_r": ("pontoon_l", mirror_y), "wing_r": ("wing_l", sk.mirror_z)}

STATIC = ["pontoon_l", "pontoon_r", "deck_aft", "deck_fore", "deck_frame", "rails", "cabin_sides", "cabin_ends", "roof", "stairs",
		  "drive_frame"]


def assemble(models, wings=(WING_FOLDED, WING_FOLDED), spin=0.0, crank=0.0, wheel=0.0, parts=None, supports=False, crates=0,
			 eye=None):
	I = np.eye(3)
	items = {}
	for k in STATIC:
		if k in models:
			items[k] = (sk.posed(models[k][0], I, (0, 0, 0)), models[k][1])
	for k, side, ang in (("wing_l", 1, wings[0]), ("wing_r", -1, wings[1])):
		if k in models:
			R, p = wing_frame(side, ang)
			items[k] = (sk.posed(models[k][0], R, p), models[k][1])
	z = lambda deg: rot_matrix("z", deg)
	if "rotor" in models:
		items["rotor"] = (sk.posed(models["rotor"][0], z(spin), (CAP_X, 0, ROT_Z)), models["rotor"][1])
	if "capstan" in models:
		items["capstan"] = (sk.posed(models["capstan"][0], z(crank), (CAP_X, 0, CAP_BASE_TOP)), models["capstan"][1])
	if "brake_lever" in models:
		items["brake_lever"] = (sk.posed(models["brake_lever"][0], I, BRAKE_LEVER_POS), models["brake_lever"][1])
	if "brake_shoe" in models:
		items["brake_shoe"] = (sk.posed(models["brake_shoe"][0], I, BRAKE_PIVOT), models["brake_shoe"][1])
	if "wheel" in models:
		Rw = WHEEL_REST @ z(wheel)
		items["wheel"] = (sk.posed(models["wheel"][0], Rw, WHEEL_AXLE), models["wheel"][1])
	if "net" in models:
		items["net"] = (sk.posed(models["net"][0], I, NET_ORIGIN), models["net"][1])
	if "crate" in models:
		for i, (c, yaw) in enumerate(crate_slots()[:crates]):
			items[f"crate_{i + 1}"] = (sk.posed(models["crate"][0], z(yaw), c), models["crate"][1])
	if eye is not None:
		for side in (1, -1):
			R = I if side > 0 else z(180)
			items[f"eye_{side}"] = (sk.posed(eye[0], R, (EYE_X, side * (DHW + FASCIA_T / 2), FASCIA_TOP + 0.024)), eye[1])
	if supports and "supports" in models:
		items["supports"] = (sk.posed(models["supports"][0], I, (0, 0, 0)), models["supports"][1])
	keys = parts or list(items)
	return [items[k] for k in keys if k in items]


def main(only=None, write=True, previews=True, prefab=True):
	models = {}
	for key, b in BUILDERS.items():
		if only and key not in only:
			continue
		name = f"barge_{key}_{VERSION}"
		m, img, rep = finish(name, b)
		models[key] = (m, img)
		lo, hi = m.bounds()
		print(f"{name}: {rep['tris']} tris, texture {img.size}, x {lo[0]:.2f}..{hi[0]:.2f} y {lo[1]:.2f}..{hi[1]:.2f} z {lo[2]:.2f}..{hi[2]:.2f}", flush=True)
	for key, (src, fn) in MIRRORS.items():
		if src in models:
			models[key] = (fn(models[src][0]), models[src][1])
	if write:
		for key, (m, img) in models.items():
			src = MIRRORS.get(key, (None,))[0]
			write_model(f"barge_{key}_{VERSION}", m, img, texture=f"barge_{src}_{VERSION}" if src else None)
		sys.path.insert(0, os.path.join(ROOT, "Tools"))
		from write_blends import write_blends
		write_blends([f"Assets/{REL_DIR}/barge_{key}_{VERSION}.obj" for key in models], "Tools/item_models/barge_models.py")
	if prefab:
		write_prefab()
	for k, v in layout().items():
		print(f"  {k}: {v}")
	if previews and len(models) == len(BUILDERS) + len(MIRRORS):
		write_previews(models)
	return models


def preview_dir():
	d = os.environ.get("BARGE_PREVIEW_DIR", os.path.abspath(os.path.join(ROOT, "..", "BG_previews")))
	os.makedirs(d, exist_ok=True)
	return d


def load_eye():
	"""The Skiff's grapple eye bolt, built again for the previews (same model the prefab uses)."""
	m, img, _ = sk.finish("skiff_grapple_eye_v2", sk.build_grapple_eye)
	return m, img


def write_previews(models, size=900):
	prev = preview_dir()
	eye = load_eye()
	B = np.array([[-12.8, -7.2, -2.7], [13.0, 7.2, 4.8]])
	views = [("three-quarter, wings folded", dict(azimuth=35, elevation=26)),
			 ("three-quarter from behind, wings out", dict(azimuth=215, elevation=24), (WING_DRIVE, WING_DRIVE)),
			 ("side (from the left)", dict(azimuth=0, elevation=0.01)),
			 ("top, wings out", dict(azimuth=0, elevation=89.9), (WING_DRIVE, WING_DRIVE)),
			 ("front (from the bow)", dict(azimuth=90, elevation=6)),
			 ("from below", dict(azimuth=30, elevation=-35), (WING_DRIVE, WING_DRIVE)),
			 ("stern, low", dict(azimuth=-150, elevation=10)),
			 ("turning left", dict(azimuth=0, elevation=89.9), (WING_TURN, WING_DRIVE))]
	out = []
	for v in views:
		w = v[2] if len(v) > 2 else (WING_FOLDED, WING_FOLDED)
		out.append((v[0], sk.render_scene(assemble(models, w, spin=15, crates=3, eye=eye), size=size, bounds=B, **v[1])))
	sk.sheet(out, 4, size=size).save(os.path.join(prev, "barge_v1_views.png"))
	print(f"previews in {prev}")


if __name__ == "__main__":
	main(only=sys.argv[1:] or None)
