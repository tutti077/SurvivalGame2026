"""The player's body built from scratch (Mark 2026-12-08: "redo all the geometry per industry standards and our QA stuff
so the model can animate better"). No sculpt is read: every vertex is placed here, around the joints of
create_player_model.py's skeleton, for an average 1.75 m man.

How it is put together
- One closed skin of four-sided faces in rings around the bones, drawn as a coarse cage and then subdivided once (every
  face into four, on a smoothed surface). The cage: the torso and neck are rings of 16 (the head from the jaw up 32,
  built after the subdividing), an arm or leg a ring of 10, a finger a ring of 4. Rings run straight into each other: the
  pelvis ring splits into the two legs through one crotch vertex, the arm leaves through a 10-vertex opening in the side
  of the chest rings, the fingers leave the palm's last ring, the thumb leaves a face on the palm's side.
- Pieces, one per augment part (PIECES: torso with the neck and the trunks, head, arm, hand, leg, foot; Mark 2026-12-09):
  the skin is continuous, and two pieces meet in one shared ring of edges - round the shoulder, the top of the thigh (a slanted ring, low at the crotch and high on the hip), the wrist,
  the ankle, the top of the neck ("the modular pieces should have their meshes blend into the model", "the geometry just
  lines up"). Every face carries its piece in the mesh's "piece" attribute; a replacement piece (a robotic arm) has to
  end in the same ring, with the same weights on it.
- The build is a heavy heroic one: the torso only ever widens going up, from the trunks to the chest, and the arms hang
  off its top corners. Limb rings have four radii (outer, inner, front, back), so an arm is not a cylinder.
- Every joint that bends has a ring on the joint and one close on each side (elbow, knee), or sits between two rings
  (fingers, toes, neck, spine), so a bend folds between rings and keeps its volume.
- Weights are written per ring, never painted or copied: a ring on a joint is half and half, its neighbours mostly
  their own bone.
- Only the left half (+x) is built, cut into triangles, and mirrored: the two sides are exact mirror images.

build(cpm) -> the mesh object with vertex groups named after the bones (cpm is the create_player_model module).
"""
import math

import bmesh
import bpy
from mathutils import Vector

TORSO_COLS = 9                     # half a ring of 16: column 0 is the front centre line, 8 the back centre line
TA = [22.5 * i for i in range(TORSO_COLS)]                 # the torso's column angles, from the front round to the back
HA = [0.0, 15.0, 31.0, 49.0, 70.0, 95.0, 122.0, 150.0, 180.0]          # the neck's upper rings: closer together across the front
# the head from the jaw up has twice the columns (half a ring of 32; Mark 2026-12-08: "not enough faces on his head")
HA2 = [0.0, 7.5, 15.0, 23.0, 31.0, 40.0, 49.0, 59.5, 70.0, 82.5, 95.0, 108.5, 122.0, 136.0, 150.0, 165.0, 180.0]

# ---- torso half rings, bottom to top: name, height, half width, depth to the front, depth to the back, squareness
#      (below 1 = boxier than an ellipse)
# A lean, muscular torso (Mark 2026-12-09, after a pinched waist, then a torso with no waist at all that read as "fat ...
# like mr incredible", "shoulders seem too wide"): hips and waist nearly the same width with a slight dip between them,
# then a steady widening to the chest; a flat belly; the arms hang off the top corners.
TORSO = [
	("P", 0.893, 0.163, 0.104, 0.120, 0.80),      # the pelvis ring: its heights per column are PELVIS_Z (it follows the hip crease)
	("T1", 1.030, 0.163, 0.106, 0.112, 0.82),
	("T2", 1.060, 0.158, 0.104, 0.098, 0.86),
	("T3", 1.090, 0.157, 0.104, 0.094, 0.88),     # the waist: a slight dip
	("T4", 1.150, 0.164, 0.110, 0.098, 0.88),
	("T5", 1.210, 0.171, 0.118, 0.108, 0.88),
	("T6", 1.270, 0.180, 0.126, 0.120, 0.88),
	("A", 1.330, 0.188, 0.132, 0.130, 0.88),      # A..D carry the arm's opening in columns 3..5
	("B", 1.385, 0.193, 0.132, 0.134, 0.90),
	("C", 1.432, 0.191, 0.120, 0.130, 0.94),
	("D", 1.476, 0.178, 0.106, 0.118, 1.0),
	("E", 1.506, 0.122, 0.070, 0.096, 1.0),       # the slope from the neck to the shoulder
	("N0", 1.526, 0.074, 0.054, 0.078, 1.0),      # the neck's base
]
# The top of the chest dips in front (Mark 2026-12-09: "seems to not be enough space near the players chin, like the neck
# is too short"): level rings put the neck's base at chin height all the way round, when the real one sits at the top of
# the breastbone in front, about 9 cm under the chin, and only reaches that height at the back. m per column, front to back.
HEAD_GROW = (0.05, 1.50, 1.55, 1.75)   # how much larger than first built the head is, m: the heights it comes in between, and the height it grows about
NECK_DIP = {
	"D": (-0.012, -0.010, -0.004, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0),
	"E": (-0.044, -0.040, -0.024, -0.008, 0.0, 0.0, 0.0, 0.0, 0.0),
	"N0": (-0.058, -0.054, -0.040, -0.018, -0.004, 0.0, 0.0, 0.0, 0.0),
}
PIECES = ("torso", "head", "arm", "hand", "leg", "foot")       # the "piece" attribute's values, in the augment parts' order
# Proportions (Mark 2026-12-08: "you reused all the BAD proportions ... Torso too long"): the legs were 51% of the height;
# 2026-12-09 "a bit off still, can we shrink them", "Go to 48%": 48% (crotch at 0.840 m), the shoulders 2.3 heads wide, the waist three quarters of the shoulders.
# Checked 2026-12-09 against measured men (NC State ergonomics centre's anthropometric tables, mean stature 1.756 m: shoulder
# height 1.44 m, waist height 1.13 m, elbow to wrist 0.29 m, hip breadth 0.34 m) and the usual girths (upper arm 0.33 m,
# forearm 0.28-0.30 m, wrist 0.17 m, neck 0.38 m, calf 0.38 m). The measured crotch height is 48% of the height.
PELVIS_Z = [0.890, 0.930, 0.975, 0.995, 0.975, 0.950, 0.922, 0.895, 0.875]
CROTCH = (0.0, 0.012, 0.840)
PEC = 0.008                        # how far the chest muscle stands out, in rings T6..B, columns 1..2
GLUTE = 0.026                      # the same for the buttock, in rings P..T1, columns 6..7
BLADE = 0.015                      # the shoulder blade, in rings T6..C, columns 6..7
SPINE_GROOVE = 0.014               # the back's centre line lies this much deeper than the muscle beside it, rings T2..C
FINGER_FAT = 1.06
SEAT = (0.14, 0.805, 0.945, 4)        # the seat's faces are relaxed: nearer the centre line than this, between these heights, this many times                  # a finger's ring of 4 is drawn this much wider: subdividing rounds it and takes that off

# ---- the neck and head: name, height at the front and at the back, depth to the front and to the back, half width,
#      squareness, how far the column angles have moved from the torso's to the head's. N1 and N2 are rings of 16, the
#      rest rings of 32 (built after the body is subdivided, on the neck's ring). The nose, eye sockets, brow, cheekbones, lips and chin are added by face_relief()
HEAD = [
	("N1", 1.538, 1.558, 0.048, 0.072, 0.062, 1.0, 0.33),
	("N2", 1.545, 1.588, 0.040, 0.072, 0.060, 1.0, 0.67),
	("J", None, None, 0.091, 0.086, 0.058, 1.05, 1.0),           # the jaw line: heights in JAW_Z
	("CH", 1.538, 1.622, 0.095, 0.088, 0.0605, 1.10, 1.0),        # chin
	("LL", 1.550, 1.630, 0.097, 0.089, 0.0635, 1.06, 1.0),        # lower lip
	("M", 1.5585, 1.636, 0.098, 0.090, 0.065, 1.05, 1.0),        # the line between the lips
	("UL", 1.567, 1.642, 0.099, 0.091, 0.068, 1.03, 1.0),        # upper lip
	("NB", 1.594, 1.652, 0.100, 0.093, 0.0705, 1.0, 1.0),        # under the nose
	("NT", 1.598, 1.662, 0.0995, 0.094, 0.0725, 1.0, 1.0),       # the nose's tip
	("NM", 1.614, 1.673, 0.098, 0.0945, 0.0745, 0.99, 1.0),      # half way up the nose, the cheekbone
	("E", 1.632, 1.685, 0.097, 0.095, 0.0755, 0.97, 1.0),        # eyes
	("EB", 1.643, 1.692, 0.099, 0.095, 0.076, 0.98, 1.0),        # upper lid
	("BR", 1.655, 1.700, 0.101, 0.095, 0.076, 1.0, 1.0),         # brow
	("F0", 1.674, 1.704, 0.099, 0.094, 0.075, 1.0, 1.0),         # forehead, then the dome of the skull
	("F1", 1.693, 1.708, 0.094, 0.091, 0.0715, 1.0, 1.0),
	("F1b", 1.709, 1.719, 0.086, 0.083, 0.066, 1.0, 1.0),
	("F2", 1.724, 1.730, 0.073, 0.071, 0.057, 1.0, 1.0),
	("F2b", 1.735, 1.738, 0.058, 0.056, 0.045, 1.0, 1.0),
	("F3", 1.743, 1.745, 0.040, 0.039, 0.032, 1.0, 1.0),
]
JAW_Z9 = [1.523, 1.526, 1.533, 1.545, 1.559, 1.576, 1.591, 1.603, 1.609]
JAW_Z = [JAW_Z9[i // 2] if i % 2 == 0 else 0.5 * (JAW_Z9[i // 2] + JAW_Z9[i // 2 + 1]) for i in range(17)]
FACE_ANGLE = 80.0                  # face_relief() moves the columns in front of this angle
HEAD_Y = -0.004                    # the head's centre line, ahead of the spine
# the ear: between these columns, between these rings, moved out by, scaled, how much further its back edge stands
# out than its front edge (a flap that opens backward), how deep its middle is pressed in
EAR = ((9, 11), ("NB", "NT", "NM", "E", "EB"), Vector((0.004, 0.006, 0.0)), 0.9, 0.013, 0.005)

# ---- arm: the opening's ring, then rings along the upper arm and the forearm:
#      (how far along the bone 0..1, radius up-and-down, radius front-to-back, weight of this bone's parent / child)
SHOULDER_RING = (0.074, 0.070)
# girths (Mark 2026-12-09: "his arms are chubby"): a man's upper arm measures about 0.33 m round, his forearm 0.30 m, his wrist 0.17 m
# an arm is not a cylinder (Mark 2026-12-09): each ring has its own radius on the outside (the shoulder muscle), the
# inside, the front (the biceps) and the back (the triceps): distance along the bone, outer, inner, front, back
UPPER_ARM = [(0.14, 0.072, 0.054, 0.058, 0.062), (0.42, 0.055, 0.052, 0.060, 0.058), (0.70, 0.047, 0.046, 0.053, 0.049),
	(0.90, 0.043, 0.041, 0.046, 0.044)]
ELBOW = (0.042, 0.046)
FOREARM = [(0.10, 0.047, 0.042, 0.047, 0.044), (0.30, 0.051, 0.045, 0.050, 0.046), (0.58, 0.042, 0.038, 0.043, 0.040),
	(0.82, 0.032, 0.031, 0.039, 0.037)]
WRIST = (0.025, 0.034)

# ---- hand: palm rings at this distance from the wrist: half width on the little finger's side and on the thumb's (the
#      ball of the thumb), half thickness; the fingers leave the last
PALM = [(0.022, 0.033, 0.041, 0.0135), (0.052, 0.037, 0.048, 0.0140), (0.090, 0.040, 0.040, 0.0115)]
KNUCKLE_EDGES = (-0.040, -0.0195, 0.0, 0.0205, 0.040)        # across the palm from the little finger's side to the index's
FINGER_ORDER = ("pinky", "ring", "middle", "index")

# ---- leg: rings along the thigh and the shin: how far along, radius outward, inward, forward, backward
THIGH = [(0.17, 0.082, 0.084, 0.096, 0.104), (0.42, 0.082, 0.078, 0.094, 0.088), (0.70, 0.072, 0.069, 0.080, 0.074),
	(0.90, 0.064, 0.061, 0.067, 0.062)]
KNEE = (0.064, 0.062, 0.071, 0.060)
SHIN = [(0.09, 0.064, 0.061, 0.063, 0.067), (0.30, 0.074, 0.067, 0.060, 0.097), (0.52, 0.059, 0.055, 0.053, 0.073),
	(0.76, 0.043, 0.041, 0.043, 0.047), (0.93, 0.037, 0.035, 0.039, 0.040)]
# ---- foot: rings of a tube that bends forward from the ankle: its top point (y, z), its bottom point (y, z), half width
#      outward and inward, squareness; y is measured from the ankle joint
FOOT = [((-0.050, 0.086), (0.058, 0.034), 0.036, 0.035, 0.85), ((-0.080, 0.074), (0.044, 0.000), 0.041, 0.038, 0.7),
	((-0.110, 0.061), (-0.030, 0.000), 0.048, 0.042, 0.6), ((-0.142, 0.047), (-0.108, 0.000), 0.058, 0.051, 0.6),
	((-0.178, 0.037), (-0.170, 0.000), 0.058, 0.050, 0.6), ((-0.212, 0.031), (-0.208, 0.000), 0.051, 0.044, 0.6)]
THENAR = 1.45                      # the thumb's first ring is this much thicker: the ball of the thumb


def head_grow(z):
	"""how much bigger the body is drawn at this height (of the head as first built): 1 below the neck's base, 1 + HEAD_GROW[0]
	from the jaw up."""
	t = max(0.0, min(1.0, (z - HEAD_GROW[1]) / (HEAD_GROW[2] - HEAD_GROW[1])))
	return 1.0 + HEAD_GROW[0] * t * t * (3.0 - 2.0 * t)


def head_grown(x, y, z):
	"""a point of the head as first built -> where it is once the head is enlarged (about the top of the skull, so the man's
	height stays)."""
	k = head_grow(z)
	return x * k, HEAD_Y + (y - HEAD_Y) * k, HEAD_GROW[3] + (z - HEAD_GROW[3]) * k


def head_ungrown(x, y, z):
	"""the other way: every height and width the face is built and painted by is written for the head as first built."""
	z0 = z
	for _ in range(6):
		z0 = HEAD_GROW[3] + (z - HEAD_GROW[3]) / head_grow(z0)
	k = head_grow(z0)
	return x / k, HEAD_Y + (y - HEAD_Y) / k, z0


def spow(v, e):
	return math.copysign(abs(v) ** e, v)


class Skin:
	def __init__(self):
		self.bm = bmesh.new()
		self.w = {}
		self.piece = 0                 # the piece being drawn (an index into PIECES): every new face takes it

	def vert(self, co, w):
		v = self.bm.verts.new(Vector(co))
		tot = sum(w.values())
		self.w[v] = {k: x / tot for k, x in w.items() if x > 0.0}
		return v

	def face(self, *vs):
		if len(set(vs)) >= 3:
			self.bm.faces.new(vs).material_index = self.piece

	def loft(self, a, b, closed=True):
		n = len(a)
		for i in range(n - 1 + (1 if closed else 0)):
			j = (i + 1) % n
			self.face(a[i], a[j], b[j], b[i])


def brow_line(x):
	"""The height of the brow's edge over the eye (m): low by the nose, up to its peak two thirds of the way out, then a
	short fall to the temple. x may be an array."""
	import numpy as np
	rise = np.clip((x - 0.006) / 0.034, 0.0, 1.0)
	fall = np.clip((x - 0.044) / 0.018, 0.0, 1.0)
	return 1.654 + 0.009 * rise - 0.005 * fall


# The nose (Mark 2026-12-10: "nose model should be tighter"; it stood 24 mm out and was 36 mm wide at the wings; then 18 and 28, "tighter still", then 14 and 23, "a bit bigger", then 16 and 26: "not pointy enough ... come out further"):
NOSE_TIP_Z = 1.598                  # the height of the tip, on the ring "NT" (m)
NOSE_OUT = 0.024                    # how far the tip stands out of the face (m)
NOSE_WIDE = (0.0165, 0.0078)        # half its width at the wings and at the top of the bridge (m)


def nose_shape(z):
	"""The nose at height z: (how far its ridge stands out, half its width), or None above and below it. The tip is at
	NOSE_TIP_Z, the height of the HEAD ring "NT"; the ring "NB" lies just under it and is not moved, so the underside is
	one level plane from the tip straight back to the face (Mark 2026-12-10: "perfectly flat from the bottom of it to the
	top of the lip. right now its diagonally downward to the face")."""
	if not NOSE_TIP_Z - 0.001 < z < 1.666:
		return None
	t = min(max((z - NOSE_TIP_Z) / 0.052, 0.0), 1.0)
	out = NOSE_OUT + (0.005 - NOSE_OUT) * t
	if z > 1.650:
		out *= 1.0 - (z - 1.650) / 0.016
	return out, NOSE_WIDE[0] + (NOSE_WIDE[1] - NOSE_WIDE[0]) * t


def face_relief(x, z):
	"""How far a point of the face stands forward (m, negative = forward) of the head's plain rings."""
	g = lambda v, c, w: math.exp(-((v - c) / w) ** 2)
	d = 0.0
	nose = nose_shape(z)                                   # a ridge from between the brows to the tip, wings to the base
	if nose:
		out, wide = nose
		d -= max(out, 0.0) * max(0.0, 1.0 - (x / wide) ** 2) ** 1.5
	# The planes of the brow, socket and cheek follow the sculptors' "planes of the head" (Asaro) for a man: the brow is a
	# ridge that runs down toward the nose and overhangs the eye, the socket is the hollow under it and deepest by the
	# nose, the cheekbone is a high shelf level with the bottom of the socket (Mark 2026-12-09: a level brow over an
	# eye that slanted up "looks asian ... the eyesocket shape should change, slanted ... cheekbones higher").
	brow = brow_line(x)
	d += 0.008 * g(x, 0.028, 0.020) * g(z, brow - 0.017, 0.010)                   # the eye socket, under the brow
	d -= BROW_RIDGE * g(z, brow + 0.003, 0.007) * min(max((0.062 - x) / 0.015, 0.0), 1.0)      # the brow ridge
	d -= 0.005 * g(x, 0.054, 0.016) * g(z, 1.618, 0.011)   # the cheekbone
	lip = max(0.0, 1.0 - (x / 0.027) ** 2)
	d -= 0.0045 * lip * g(z, 1.566, 0.005)                 # the upper lip
	d -= 0.0040 * lip * g(z, 1.552, 0.005)                 # the lower lip
	d -= CHIN * max(0.0, 1.0 - (x / 0.024) ** 2) * g(z, 1.530, 0.010)            # the chin
	return d


MUSCLE = 1.0                       # every muscle's height is multiplied by this: 0 is the smooth body, 1 a soft one
BROW_RIDGE = 0.007                 # m: how far the brow ridge stands out (face_relief)
CHIN = 0.005                       # m: how far the chin stands out (face_relief)
NIPPLES = True                     # paint() draws them
DIRT = None                        # (strength, patch size m): darker dirt blotches painted over the skin (paint), or None
TOP = None                         # (bottom, top) heights in m of a cloth band painted round the chest (paint), or None

# ---- the body shapes (Mark 2026-12-16, the character creator: "a female player model ... same general size and shape of
#      the male but more feminine features like bigger hips and big boobs"). use_shape("female") swaps these module values
#      in before build() and paint(); use_shape("male") puts the man's back. Same skeleton, same rings, same piece seams,
#      same weights per ring: only where the rings sit and the soft bumps change, so every clip plays on her unchanged.
SHAPE = "male"
BUST_SMOOTH = (2, 0.5)             # passes, strength: her bust is evened out after it is pushed out (add_muscles)
# m: how far the breast stands out of the chest (her muscles() table). 0.054 -> 0.066 (Mark playtest notes 2026-12-28:
# "Make the female models boobs bigger"): about 22 % more, same footprint - the drawn tip moved from 4.8 to 5.8 cm in front
# of the flat chest (after the BUST_SMOOTH passes), the rest of her unchanged.
BUST = 0.066
# Reworked 2026-12-20 (Mark: "female texturing looks weird and it's also not a great model can you accentuate the female
# form and fix the model topology"): her torso rings now sit ON her form - T3 on the waist's narrowest line, T5 on the
# bottom of the ribs, T6 in the crease under the bust, so the faces between T6 and A carry the bust and the loops run
# round it instead of across it - with a clear hourglass (waist 0.66 of the hips), a slim neck, slim arms and calves,
# a narrower jaw and a smaller nose. Same skeleton, same ring count, same seams and weights per ring.
FEMALE = {
	"TORSO": [
		("P", 0.893, 0.184, 0.106, 0.128, 0.80),
		("T1", 1.030, 0.176, 0.102, 0.116, 0.84),     # the high hip
		("T2", 1.070, 0.158, 0.098, 0.100, 0.90),
		("T3", 1.110, 0.139, 0.094, 0.088, 0.94),     # the waist, at its narrowest
		("T4", 1.155, 0.141, 0.098, 0.090, 0.92),
		("T5", 1.200, 0.148, 0.104, 0.096, 0.90),     # the bottom of the ribs
		("T6", 1.246, 0.156, 0.110, 0.104, 0.88),     # the crease under the bust
		("A", 1.330, 0.176, 0.118, 0.116, 0.88),
		("B", 1.385, 0.183, 0.120, 0.122, 0.90),
		("C", 1.432, 0.182, 0.110, 0.120, 0.94),
		("D", 1.476, 0.170, 0.098, 0.110, 1.0),
		("E", 1.506, 0.108, 0.062, 0.086, 1.0),
		("N0", 1.526, 0.060, 0.046, 0.066, 1.0),      # a slim neck
	],
	# the neck's two rings and the jaw, chin and lips are narrower; from the nose up the head is the man's, so the hair fits
	"HEAD": [
		("N1", 1.538, 1.558, 0.043, 0.063, 0.053, 1.0, 0.33),
		("N2", 1.545, 1.588, 0.038, 0.066, 0.053, 1.0, 0.67),
		("J", None, None, 0.089, 0.085, 0.053, 1.0, 1.0),
		("CH", 1.538, 1.622, 0.093, 0.088, 0.0555, 1.02, 1.0),
		("LL", 1.550, 1.630, 0.096, 0.089, 0.0600, 1.02, 1.0),
		("M", 1.5585, 1.636, 0.0975, 0.090, 0.0630, 1.02, 1.0),
		("UL", 1.567, 1.642, 0.0985, 0.091, 0.0665, 1.02, 1.0),
	] + HEAD[7:],
	"NOSE_OUT": 0.019,
	"NOSE_WIDE": (0.0132, 0.0064),
	"UPPER_ARM": [(0.14, 0.060, 0.047, 0.050, 0.053), (0.42, 0.046, 0.044, 0.049, 0.048), (0.70, 0.040, 0.039, 0.044, 0.042),
		(0.90, 0.037, 0.036, 0.040, 0.038)],
	"ELBOW": (0.037, 0.040),
	"FOREARM": [(0.10, 0.040, 0.037, 0.041, 0.039), (0.30, 0.042, 0.038, 0.042, 0.040), (0.58, 0.036, 0.033, 0.037, 0.035),
		(0.82, 0.029, 0.028, 0.035, 0.033)],
	"THIGH": [(0.17, 0.100, 0.087, 0.099, 0.112), (0.42, 0.090, 0.081, 0.093, 0.091), (0.70, 0.071, 0.068, 0.078, 0.073),
		(0.90, 0.061, 0.059, 0.065, 0.060)],
	"KNEE": (0.060, 0.058, 0.067, 0.057),
	"SHIN": [(0.09, 0.060, 0.057, 0.059, 0.063), (0.30, 0.066, 0.060, 0.056, 0.086), (0.52, 0.053, 0.050, 0.049, 0.066),
		(0.76, 0.040, 0.038, 0.040, 0.044), (0.93, 0.035, 0.033, 0.037, 0.038)],
	"PEC": 0.0,
	"GLUTE": 0.036,
	"BLADE": 0.008,
	"DELTOID": 0.020,
	"BROW_RIDGE": 0.0030,
	"CHIN": 0.0025,
	"LIP": (0.70, 0.44, 0.40),
	"NIPPLES": False,
	"TOP": (1.222, 1.356),          # a band top in the trunks' cloth: from under the bust to under the armpit
}
# her share of each entry of muscles() in order (0 drops it): no chest muscle or bulge in the trunks, a soft belly, light
# shoulders and arms
FEMALE_MUSCLE = (0.0, 0.0, 0.0, 0.15, 0.15, 0.15, 0.5, 0.2, 0.3, 0.3, 1.5, 0.0, 1.0, 1.0, 1.0, 0.7, 0.7, 0.8, 0.3, 0.35, 1.0,
	0.4, 0.5, 1.0, 1.0, 1.0, 0.7, 1.0)
# ---- the scav (Mark 2026-12-20, his scav sheet: "skinny (85% player height)", primitive, wiry). The same skeleton, rings,
#      seams and weights again: thin limbs and a narrow, flat torso with the muscles standing out sharper under thin skin,
#      weathered skin with dirt blotches. The 85% is the entity's scale in game, not built in here.
def _thin(rows, k, first=1):
	return [tuple(r[:first]) + tuple(round(v * k, 4) for v in r[first:]) for r in rows]


SCAV = {
	"TORSO": [
		("P", 0.893, 0.146, 0.092, 0.104, 0.80),
		("T1", 1.030, 0.141, 0.090, 0.096, 0.82),
		("T2", 1.060, 0.134, 0.086, 0.084, 0.86),
		("T3", 1.090, 0.130, 0.084, 0.080, 0.88),     # a hollow waist
		("T4", 1.150, 0.134, 0.088, 0.082, 0.88),
		("T5", 1.210, 0.144, 0.096, 0.090, 0.88),
		("T6", 1.270, 0.156, 0.106, 0.102, 0.88),     # the ribs stand wider than the belly
		("A", 1.330, 0.170, 0.112, 0.112, 0.88),
		("B", 1.385, 0.180, 0.114, 0.118, 0.90),
		("C", 1.432, 0.180, 0.104, 0.116, 0.94),
		("D", 1.476, 0.168, 0.094, 0.106, 1.0),
		("E", 1.506, 0.104, 0.060, 0.084, 1.0),
		("N0", 1.526, 0.062, 0.048, 0.068, 1.0),
	],
	"UPPER_ARM": _thin(UPPER_ARM, 0.80),
	"ELBOW": (0.037, 0.040),
	"FOREARM": _thin(FOREARM, 0.82),
	"THIGH": _thin(THIGH, 0.80),
	"KNEE": (0.056, 0.054, 0.064, 0.054),
	"SHIN": _thin(SHIN, 0.82),
	"PEC": 0.005,
	"GLUTE": 0.016,
	"DELTOID": 0.022,
	"MUSCLE": 1.25,                 # thin skin: every muscle and groove reads sharper
	"BROW_RIDGE": 0.0085,
	"SKIN": (0.60, 0.44, 0.33),     # weathered
	"CLOTH": (0.33, 0.27, 0.20),    # a hide wrap where the player has trunks
	"DIRT": (0.16, 0.035),
}
def _wide(rows, kw, kd):
	return [(r[0], r[1], round(r[2] * kw, 4), round(r[3] * kd, 4), round(r[4] * kd, 4), r[5]) for r in rows]


# The boneback: player height, lean and muscled (Mark's sheet 2026-12-20). The player's own frame a little narrower, thin skin.
BONEBACK = {
	"TORSO": _wide(TORSO[:8], 0.93, 0.92) + TORSO[8:],
	"UPPER_ARM": _thin(UPPER_ARM, 0.92),
	"FOREARM": _thin(FOREARM, 0.93),
	"THIGH": _thin(THIGH, 0.90),
	"SHIN": _thin(SHIN, 0.92),
	"MUSCLE": 1.45,
	"BROW_RIDGE": 0.0085,
	"SKIN": (0.58, 0.41, 0.31),
	"CLOTH": (0.30, 0.20, 0.16),
	"DIRT": (0.20, 0.035),
}
# The feral chieftain: heavy muscle on the same skeleton (Mark's render 2026-12-20).
CHIEFTAIN = {
	"TORSO": _wide(TORSO[:11], 1.10, 1.14) + _wide(TORSO[11:], 1.12, 1.10),
	"UPPER_ARM": _thin(UPPER_ARM, 1.24),
	"ELBOW": (0.050, 0.054),
	"FOREARM": _thin(FOREARM, 1.20),
	"THIGH": _thin(THIGH, 1.08),
	"SHIN": _thin(SHIN, 1.12),
	"PEC": 0.016,
	"DELTOID": 0.046,
	"MUSCLE": 1.5,
	"BROW_RIDGE": 0.0095,
	"SKIN": (0.70, 0.46, 0.33),
	"CLOTH": (0.36, 0.22, 0.14),
}
SHAPES = {"female": FEMALE, "scav": SCAV, "boneback": BONEBACK, "chieftain": CHIEFTAIN}
_MALE = {}


def use_shape(name):
	"""Swap the module's shape values: "male" (the values above), "female" (FEMALE) or "scav" (SCAV)."""
	global SHAPE
	g = globals()
	if not _MALE:
		_MALE.update({k: g[k] for d in SHAPES.values() for k in d})
	g.update(_MALE)
	g.update(SHAPES.get(name, {}))
	SHAPE = name if name in SHAPES else "male"


def muscles(cpm):
	"""The muscles of the left half, as soft bumps (and grooves, negative) pushed out of the subdivided skin along its
	normal: centre, radii (x, y, z) in metres, height in metres."""
	mx = cpm.mx
	sh, el, wr = mx(cpm.SHOULDER, 1.0), mx(cpm.ELBOW, 1.0), mx(cpm.WRIST, 1.0)
	hp, kn, an = mx(cpm.HIP, 1.0), mx(cpm.KNEE, 1.0), mx(cpm.ANKLE, 1.0)
	a, up, back = frame(el - sh)
	a2, up2, back2 = frame(wr - el)
	V = Vector
	r = lambda k: (k, k, k)
	table = [
		(V((0.090, -0.125, 1.335)), (0.080, 0.060, 0.055), 0.016),         # the chest muscle
		(V((0.000, -0.130, 1.330)), (0.016, 0.060, 0.080), -0.009),        # the groove between the two
		(V((0.090, -0.120, 1.262)), (0.090, 0.060, 0.018), -0.007),        # the crease under it
		(V((0.036, -0.100, 1.205)), (0.030, 0.050, 0.026), 0.006),         # the belly muscles, three a side
		(V((0.036, -0.100, 1.140)), (0.030, 0.050, 0.026), 0.006),
		(V((0.036, -0.100, 1.075)), (0.030, 0.050, 0.026), 0.005),
		(V((0.000, -0.100, 1.140)), (0.010, 0.060, 0.120), -0.005),        # the line down the middle of the belly
		(V((0.105, -0.080, 1.130)), (0.022, 0.050, 0.110), -0.004),        # the line beside the belly muscles
		(V((0.075, 0.020, 1.505)), (0.060, 0.060, 0.030), 0.008),          # the muscle from the neck to the shoulder
		(V((0.150, 0.080, 1.270)), (0.055, 0.060, 0.095), 0.010),          # the wide back muscle
		(V((0.105, 0.110, 0.930)), (0.070, 0.050, 0.060), 0.008),          # the buttock
		(V((0.000, -0.100, 0.905)), (0.050, 0.060, 0.050), 0.022),         # the bulge in the front of the trunks
		(V((0.000, 0.090, 0.900)), (0.035, 0.070, 0.080), 0.016),          # the seat's cleft, filled: the trunks stretch across it
		(V((0.000, 0.000, 0.830)), (0.030, 0.090, 0.030), 0.010),          # and across the crotch underneath
		(sh + up * 0.055 + a * 0.045, (0.075, 0.085, 0.075), DELTOID),     # the shoulder muscle: a cap over the joint, front to back
		(sh + V((-0.035, -0.075, -0.045)), (0.040, 0.040, 0.055), ARMPIT[0]),   # the armpit's front wall: the chest muscle's edge running up to the arm
		(sh + V((-0.035, 0.080, -0.055)), (0.040, 0.040, 0.060), ARMPIT[1]),    # its back wall: the wide back muscle's edge
		(sh + V((-0.020, 0.002, -0.075)), (0.035, 0.035, 0.035), -ARMPIT[2]),   # and the hollow between them
		(sh.lerp(el, 0.52) - back * 0.060, (0.055, 0.050, 0.070), 0.012),  # the biceps
		(sh.lerp(el, 0.42) + back * 0.062, (0.055, 0.050, 0.075), 0.009),  # the triceps
		(sh.lerp(el, 0.80) + up * 0.0, r(0.040), -0.004),                  # the arm narrows above the elbow
		(el.lerp(wr, 0.26) + up2 * 0.045 - back2 * 0.020, r(0.055), 0.010),  # the forearm's muscle
		(hp.lerp(kn, 0.45) + V((0.010, -0.095, 0.0)), (0.060, 0.050, 0.130), 0.010),      # the front of the thigh
		(hp.lerp(kn, 0.62) + V((0.075, -0.020, 0.0)), (0.040, 0.060, 0.100), 0.007),      # the outside of the thigh
		(hp.lerp(kn, 0.80) + V((-0.050, -0.050, 0.0)), r(0.040), 0.006),                  # the drop of muscle inside the knee
		(kn + V((0.0, -0.062, 0.005)), r(0.032), 0.006),                                  # the knee cap
		(kn.lerp(an, 0.27) + V((0.0, 0.080, 0.0)), (0.050, 0.045, 0.085), 0.012),         # the calf
		(kn.lerp(an, 0.45) + V((0.0, -0.050, 0.0)), (0.025, 0.030, 0.150), 0.004),        # the shin bone's edge
	]
	if SHAPE != "female":
		return table
	assert len(table) == len(FEMALE_MUSCLE), "muscles() changed: update FEMALE_MUSCLE to match, entry by entry"
	table = [(c, rad, h * k) for (c, rad, h), k in zip(table, FEMALE_MUSCLE) if k != 0.0]
	# Her own shapes (left half; MUSCLE scales these too): the bust, a fuller hip, seat and outer thigh
	return table + [
		(V((0.080, -0.112, 1.302)), (0.066, 0.070, 0.064), BUST),                     # the breast: two, apart
		(V((0.084, -0.120, 1.272)), (0.058, 0.058, 0.032), BUST * 0.45),              # its lower curve: full underneath, so it sits and hangs a little
		(V((0.000, -0.120, 1.300)), (0.016, 0.060, 0.050), -0.003),                   # the hollow between them
		(V((0.172, 0.000, 0.955)), (0.045, 0.090, 0.100), 0.016),                     # the hip, over the hip bone
		(V((0.095, 0.120, 0.885)), (0.070, 0.050, 0.060), 0.014),                     # the lower seat
		(hp.lerp(kn, 0.18) + V((0.074, 0.0, 0.0)), (0.050, 0.070, 0.110), 0.014),     # the top of the thigh, outside
	]


def add_muscles(sk, cpm):
	bm = sk.bm
	bm.normal_update()
	table = muscles(cpm)
	for v in bm.verts:
		d = 0.0
		for c, rad, h in table:
			q = v.co - c
			d += h * MUSCLE * math.exp(-((q.x / rad[0]) ** 2 + (q.y / rad[1]) ** 2 + (q.z / rad[2]) ** 2))
		on_centre = abs(v.co.x) < 1e-6
		v.co += v.normal * d
		if on_centre:
			v.co.x = 0.0
		elif v.co.x < 0.001:
			v.co.x = 0.001                                 # the inside of a thigh never crosses to the other side
	if SHAPE == "female":
		# her bust is a tall bump on few faces: evened out over its neighbours, so it is a round form, not a stepped cone
		bust = [v for v in bm.verts if 1.215 < v.co.z < 1.385 and v.co.y < -0.045 and v.co.x < 0.175]
		for _ in range(BUST_SMOOTH[0]):
			new = {}
			for v in bust:
				nb = [e.other_vert(v).co for e in v.link_edges]
				if len(nb) >= 4:                           # not a vertex on the open centre line's edge
					new[v] = v.co.lerp(sum(nb, Vector()) / len(nb), BUST_SMOOTH[1])
			for v, co in new.items():
				v.co = co


def other_side(k):
	return k[:-1] + ("r" if k[-1] == "l" else "l") if k.endswith(("_l", "_r")) else k


def mirror(sk):
	"""the right half as the exact mirror image of the left; a vertex on the centre line gets both sides' bones evenly."""
	bm = sk.bm
	twin = {}
	for v in list(bm.verts):
		if abs(v.co.x) < 1e-5:
			v.co.x = 0.0
			twin[v] = v
			w = sk.w[v]
			sk.w[v] = {k: (w.get(k, 0.0) + w.get(other_side(k), 0.0)) / 2.0 for k in set(w) | {other_side(k) for k in w}}
		else:
			if v.co.x < 0.0:
				raise RuntimeError(f"a vertex of the left half is on the right: {v.co}")
			t2 = bm.verts.new((-v.co.x, v.co.y, v.co.z))
			twin[v] = t2
			sk.w[t2] = {other_side(k): x for k, x in sk.w[v].items()}
	for f in list(bm.faces):
		bm.faces.new([twin[v] for v in reversed(f.verts)]).material_index = f.material_index


def cut_diagonals(bm):
	"""Every four-sided face is cut into two triangles along the same diagonal as its neighbours', so the cuts run in
	straight parallel lines over the body. (Cutting each face along its shorter diagonal made the cuts change direction
	wherever the body goes from narrowing to widening: rings of diamonds around the navel, Mark 2026-12-09 "built from his
	bellybutton outward".)"""
	quads = [f for f in bm.faces if len(f.verts) == 4]
	chosen = {}
	left = set(quads)
	while left:
		seed = min(left, key=lambda f: (f.calc_center_median() - Vector((0.06, -0.10, 1.20))).length)
		v = seed.verts
		d = v[2].co - v[0].co
		if d.z < 0:
			d = -d
		chosen[seed] = (v[0], v[2]) if d.x > 0 else (v[1], v[3])          # up and outward
		left.discard(seed)
		queue = [seed]
		while queue:
			f = queue.pop(0)
			for e in f.edges:
				for g in e.link_faces:
					if g in left:
						other = e.verts[1] if e.verts[0] in chosen[f] else e.verts[0]
						gv = g.verts[:]
						i = gv.index(other)
						chosen[g] = (gv[i], gv[(i + 2) % 4])
						left.discard(g)
						queue.append(g)
	for f, (a, b) in chosen.items():
		bmesh.utils.face_split(f, a, b)


def subdivide(sk):
	"""Every face of the cage becomes four, on a smoothed surface (Catmull-Clark), with the weights carried along: the
	whole body gets the head's density (Mark 2026-12-08), and every face comes out four-sided, also round the crotch and
	the toe where the cage has faces meeting in a point. Returns the left half again, and the open ring at the top of the
	neck from the front centre round to the back."""
	mirror(sk)
	bm = sk.bm
	bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
	# the skin is open at the neck, and on a slim body the recalculation can settle on "inside out" (it did on her reworked
	# shape, 2026-12-20: every muscle was then pushed IN). The outermost face of the left hand has to face outward.
	bm.normal_update()
	far = max(bm.faces, key=lambda f: f.calc_center_median().x)
	if far.normal.x < 0.0:
		bmesh.ops.reverse_faces(bm, faces=bm.faces[:])
	bm.verts.index_update()
	me = bpy.data.meshes.new("cage")
	bm.to_mesh(me)
	for k in PIECES:                                   # a face keeps its piece through the subdividing as its material slot
		me.materials.append(bpy.data.materials.new("piece_" + k))
	ob = bpy.data.objects.new("cage", me)
	bpy.context.scene.collection.objects.link(ob)
	groups = {}
	for v in bm.verts:
		for k, x in sk.w[v].items():
			if k not in groups:
				groups[k] = ob.vertex_groups.new(name=k)
			groups[k].add([v.index], x, "REPLACE")
	bm.free()
	mod = ob.modifiers.new("sub", "SUBSURF")
	mod.levels = 1
	mod.subdivision_type = "CATMULL_CLARK"
	bpy.context.view_layer.update()
	ev = ob.evaluated_get(bpy.context.evaluated_depsgraph_get())
	m2 = ev.to_mesh()
	names = {g.index: g.name for g in ob.vertex_groups}
	out = Skin()
	out.bm.from_mesh(m2)
	for layer in list(out.bm.verts.layers.deform.values()):       # the cage's vertex groups came along: left in, their numbers
		out.bm.verts.layers.deform.remove(layer)                  # would name other bones on the finished body
	out.bm.verts.ensure_lookup_table()
	for v in m2.vertices:
		wv = {names[g.group]: g.weight for g in v.groups if g.weight > 1e-4}
		tot = sum(wv.values())
		out.w[out.bm.verts[v.index]] = {k: x / tot for k, x in wv.items()}
	ev.to_mesh_clear()
	bpy.data.objects.remove(ob)
	for m_ in list(me.materials):
		bpy.data.materials.remove(m_)
	bpy.data.meshes.remove(me)
	bm = out.bm
	neck = {v for e in bm.edges if len(e.link_faces) == 1 for v in e.verts}
	# the seat and the crotch: the legs' rings meet the pelvis's here and the faces come out skewed; relaxing them takes
	# the creases out (Mark 2026-12-08: the triangles showed on the seat)
	seat = [v for v in bm.verts if abs(v.co.x) < SEAT[0] and SEAT[1] < v.co.z < SEAT[2]]
	for _ in range(SEAT[3]):
		bmesh.ops.smooth_vert(bm, verts=seat, factor=0.5, use_axis_x=True, use_axis_y=True, use_axis_z=True)
	gone = [v for v in bm.verts if v.co.x < -1e-5]
	for v in gone:
		out.w.pop(v, None)
	neck -= set(gone)
	bmesh.ops.delete(bm, geom=gone, context="VERTS")
	for v in bm.verts:
		if abs(v.co.x) < 1e-5:
			v.co.x = 0.0
		if v.co.z < 0.004:
			v.co.z = 0.0                                   # the soles stay flat on the ground
	ring = sorted(neck, key=lambda v: math.atan2(v.co.x, -(v.co.y - 0.004)))
	return out, ring


def torso_weights(cpm, z):
	"""the spine's bones by height: all one bone at its middle, half and half at a joint."""
	mids = [("hips", 0.985), ("spine_01", 0.5 * (cpm.SPINE1.z + cpm.SPINE2.z)), ("spine_02", 0.5 * (cpm.SPINE2.z + cpm.CHEST.z)),
		("chest", 0.5 * (cpm.CHEST.z + cpm.CHEST_TOP.z))]
	if z <= mids[0][1]:
		return {"hips": 1.0}
	for (a, za), (b, zb) in zip(mids, mids[1:]):
		if z <= zb:
			t = (z - za) / (zb - za)
			return {a: 1.0 - t, b: t}
	return {"chest": 1.0}


def half_ring(angles, z, hw, front, back, e, cy=0.0, zs=None):
	pts = []
	for i, a in enumerate(angles):
		s, c = math.sin(math.radians(a)), math.cos(math.radians(a))
		x = hw * spow(s, e) if 0 < i < len(angles) - 1 else 0.0
		y = cy - front * spow(c, e) if c > 0 else cy + back * spow(-c, e)
		pts.append(Vector((x, y, zs[i] if zs else z)))
	return pts


def frame(axis):
	"""for a limb's rings: a (along the bone), up (the side that faces the sky in the rest pose), back (toward +y)."""
	a = axis.normalized()
	back = Vector((0, 1, 0))
	back = (back - a * back.dot(a)).normalized()
	up = a.cross(back)
	if up.z < 0:
		up = -up
	return a, up, back


def limb_ring(c, up, back, ru, rb, start=90.0, rd=None, rf=None):
	"""10 points: index 0 on top, then over the front (-back), underneath, and up the back. ru and rb are the radii to the
	top and to the back; rd and rf, if given, the ones underneath and to the front."""
	pts = []
	for i in range(10):
		si, co = math.sin(math.radians(start + 36.0 * i)), math.cos(math.radians(start + 36.0 * i))
		pts.append(c + up * (si * (ru if si >= 0 or rd is None else rd)) + back * (co * (rb if co >= 0 or rf is None else rf)))
	return pts


def build(cpm):
	sk = Skin()
	L = "l"
	mx = cpm.mx

	# ------------------------------------------------------------ torso
	rings = {}
	for name, z, hw, f, b, e in TORSO:
		pts = half_ring(TA, z, hw, f, b, e, zs=PELVIS_Z if name == "P" else [z + d_ for d_ in NECK_DIP[name]] if name in NECK_DIP else None)
		if name in ("T6", "T6b", "A", "B"):
			for c in (1, 2):
				pts[c].y -= PEC * {"T6": 0.6, "T6b": 0.85}.get(name, 1.0)
		if name in ("P", "T1"):
			for c in (6, 7):
				pts[c].y += GLUTE * (1.0 if name == "P" else 0.5)
		if name in ("T6", "A", "B", "C"):
			for c in (6, 7):
				pts[c].y += BLADE * {"T6": 0.5, "C": 0.6}.get(name, 1.0)
		if name in ("T2", "T3", "T4", "T5", "T6", "A", "B", "C"):
			pts[8].y -= SPINE_GROOVE * {"T2": 0.5, "C": 0.5}.get(name, 1.0)
		ws = []
		for c, p in enumerate(pts):
			w = torso_weights(cpm, p.z)
			if name == "P":
				w = {"hips": 1.0, f"thigh_{L}": (0.0, 0.1, 0.3, 0.45, 0.5, 0.45, 0.3, 0.1, 0.0)[c]}
			if name == "E":
				k_ = CLAV_E[c]                             # the top of the shoulder belongs to the collarbone: when that lifts
				w = {"chest": 1.0 - k_, f"clavicle_{L}": k_}   # for a raised arm, the muscle from the neck rises with it
			if name == "D":
				k_ = CLAV_D[c]
				w = {"chest": 1.0 - k_, f"clavicle_{L}": k_}
			if name == "N0":
				w = {"chest": 0.5, "neck": 0.5}
			ws.append(w)
		rings[name] = (pts, ws)

	# the arm's opening: ten of the chest rings' vertices stand in a ring around the shoulder
	sh, el, wr = mx(cpm.SHOULDER, 1.0), mx(cpm.ELBOW, 1.0), mx(cpm.WRIST, 1.0)
	arm_a = (el - sh).normalized()
	m, m_up, m_back = frame(Vector((1.0, 0.0, 0.0)) * 0.75 + arm_a * 0.5)
	hole_c = sh + m * 0.004
	hole = limb_ring(hole_c, m_up, m_back, *SHOULDER_RING)
	# index 0 top, 1 front-top ... 5 underneath ... 9 back-top  ->  (ring, column)
	hole_at = [("D", 4), ("D", 3), ("C", 3), ("B", 3), ("A", 3), ("A", 4), ("A", 5), ("B", 5), ("C", 5), ("D", 5)]
	hole_w = [{f"clavicle_{L}": 0.4, f"upperarm_{L}": 0.6}, {f"clavicle_{L}": 0.45, f"upperarm_{L}": 0.4, "chest": 0.15},
		{f"clavicle_{L}": 0.3, f"upperarm_{L}": 0.35, "chest": 0.35}, {f"upperarm_{L}": 0.35, "chest": 0.55, f"clavicle_{L}": 0.1},
		{f"upperarm_{L}": 0.3, "chest": 0.7}, {f"upperarm_{L}": 0.35, "chest": 0.65}, {f"upperarm_{L}": 0.3, "chest": 0.7},
		{f"upperarm_{L}": 0.35, "chest": 0.55, f"clavicle_{L}": 0.1}, {f"clavicle_{L}": 0.3, f"upperarm_{L}": 0.35, "chest": 0.35},
		{f"clavicle_{L}": 0.45, f"upperarm_{L}": 0.4, "chest": 0.15}]
	for i, (rn, c) in enumerate(hole_at):
		rings[rn][0][c] = hole[i]
		rings[rn][1][c] = hole_w[i]

	tv = {}
	for name, (pts, ws) in rings.items():
		tv[name] = [None if (name in ("B", "C") and c == 4) else sk.vert(p, w) for c, (p, w) in enumerate(zip(pts, ws))]
	order = [r[0] for r in TORSO]
	for lo, hi in zip(order, order[1:]):
		for c in range(TORSO_COLS - 1):
			quad = (tv[lo][c], tv[lo][c + 1], tv[hi][c + 1], tv[hi][c])
			if lo in ("A", "B", "C") and c in (3, 4):
				continue                                   # the arm's opening
			sk.face(*quad)
	arm0 = [tv[rn][c] for rn, c in hole_at]

	# ------------------------------------------------------------ neck and head
	prev = tv["N0"]
	for name, zf, zb, f, b, hw, e, mix in HEAD[:2]:
		ang = [ta + (ha - ta) * mix for ta, ha in zip(TA, HA)]
		zs = [zf + (zb - zf) * (1.0 - math.cos(math.radians(a))) / 2.0 for a in ang]
		pts = half_ring(ang, 0.0, hw, f, b, e, cy=0.004, zs=zs)
		w = {"neck": 1.0} if name == "N1" else {"neck": 0.6, "head": 0.4}
		row = [sk.vert(p, w) for p in pts]
		sk.loft(prev, row, closed=False)
		prev = row

	# ------------------------------------------------------------ arm
	sk.piece = 2                                       # the arm starts at the ring round the shoulder
	prev = arm0
	a, up, back = frame(el - sh)
	for t, ru, rd, rf, rb in UPPER_ARM:
		c = sh.lerp(el, t)
		wgt = {f"upperarm_{L}": 1.0}
		if t < 0.3:
			wgt = {f"upperarm_{L}": 0.95, f"clavicle_{L}": 0.05}       # the shoulder muscle sits on the arm and goes where it goes
		if t > 0.8:
			wgt = {f"upperarm_{L}": 0.8, f"forearm_{L}": 0.2}
		row = [sk.vert(p, wgt) for p in limb_ring(c, up, back, ru, rb, rd=rd, rf=rf)]
		sk.loft(prev, row)
		prev = row
	a2, up2, back2 = frame(wr - el)
	upm, backm = (up + up2).normalized(), (back + back2).normalized()
	row = [sk.vert(p, {f"upperarm_{L}": 0.5, f"forearm_{L}": 0.5}) for p in limb_ring(el, upm, backm, *ELBOW)]
	sk.loft(prev, row)
	prev = row
	for t, ru, rd, rf, rb in FOREARM:
		c = el.lerp(wr, t)
		if t < 0.2:
			wgt = {f"upperarm_{L}": 0.2, f"forearm_{L}": 0.8}
		elif t <= 0.5:
			wgt = {f"forearm_{L}": 1.0}
		else:
			k = (t - 0.5) / 0.5
			wgt = {f"forearm_{L}": 1.0 - k, f"forearm_twist_{L}": k}
		row = [sk.vert(p, wgt) for p in limb_ring(c, up2, back2, ru, rb, rd=rd, rf=rf)]
		sk.loft(prev, row)
		prev = row

	# ------------------------------------------------------------ hand
	w, d, t, n = cpm.hand_frame(1.0)
	if n.dot(up2) > 0 or t.dot(back2) > 0:
		raise RuntimeError("the hand's frame does not line up with the forearm's rings")
	# ring index -> (across the palm -1..1 toward the thumb, side: -1 the back of the hand, +1 the palm)
	place = {8: (-1.0, -1), 9: (-0.5, -1), 0: (0.0, -1), 1: (0.5, -1), 2: (1.0, -1), 7: (-1.0, 1), 6: (-0.5, 1), 5: (0.0, 1), 4: (0.5, 1), 3: (1.0, 1)}

	def palm_ring(dist, w_little, w_thumb, half_h, wgt, edges=None):
		out = []
		for i in range(10):
			across, side = place[i]
			x = edges[int(round((across + 1.0) * 2.0))] if edges else across * (w_thumb if across > 0 else w_little)
			h = half_h * (0.62 if abs(across) == 1.0 else 1.0)
			out.append(sk.vert(w + d * dist + t * x + n * (side * h), wgt))
		return out
	row = [sk.vert(p, {f"forearm_twist_{L}": 0.5, f"hand_{L}": 0.5}) for p in limb_ring(wr, -n, -t, *WRIST)]
	sk.loft(prev, row)
	prev = row
	sk.piece = 3                                       # the hand starts at the wrist's ring
	palm = []
	for i, (dist, wl_, wt_, hh) in enumerate(PALM):
		row = palm_ring(dist, wl_, wt_, hh, {f"hand_{L}": 1.0}, edges=KNUCKLE_EDGES if i == len(PALM) - 1 else None)
		palm.append(row)
		for k in range(10):
			j = (k + 1) % 10
			if i == 1 and (k, j) == (2, 3):
				continue                                   # the thumb leaves here
			sk.face(prev[k], prev[j], row[j], row[k])
		prev = row
	knuckles = palm[-1]
	back_row = [knuckles[i] for i in (8, 9, 0, 1, 2)]           # little finger's side -> index's side
	palm_row = [knuckles[i] for i in (7, 6, 5, 4, 3)]

	def finger(loop, pts, r, bones, axis_t, first_w):
		direction = (pts[-1] - pts[0]).normalized()
		tt = (axis_t - direction * axis_t.dot(direction)).normalized()
		nn = direction.cross(tt)
		if nn.dot(n) < 0:
			nn = -nn
		prev_loop = loop
		stations = [(pts[0].lerp(pts[1], 0.4), first_w, {bones[0]: 1.0}), (pts[1], 0.96, {bones[0]: 0.5, bones[1]: 0.5}),
			(pts[1].lerp(pts[2], 0.5), 0.92, {bones[1]: 1.0}), (pts[2], 0.9, {bones[1]: 0.5, bones[2]: 0.5}),
			(pts[2].lerp(pts[3], 0.6), 0.84, {bones[2]: 1.0}), (pts[3], 0.6, {bones[2]: 1.0})]
		for c, k, wgt in stations:
			rt, rn = r * k * FINGER_FAT, r * k * 0.92 * FINGER_FAT
			ring = [sk.vert(c - tt * rt - nn * rn, wgt), sk.vert(c + tt * rt - nn * rn, wgt), sk.vert(c + tt * rt + nn * rn, wgt),
				sk.vert(c - tt * rt + nn * rn, wgt)]
			sk.loft(prev_loop, ring)
			prev_loop = ring
		sk.face(*prev_loop)
	for k, fname in enumerate(FINGER_ORDER):
		pts, r, _ = cpm.finger_chain(1.0, fname)
		loop = [back_row[k], back_row[k + 1], palm_row[k + 1], palm_row[k]]
		finger(loop, pts, r, [f"{fname}_{i:02d}_{L}" for i in (1, 2, 3)], t, 1.0)
	pts, r, _ = cpm.finger_chain(1.0, "thumb")
	loop = [palm[0][2], palm[1][2], palm[1][3], palm[0][3]]         # the back of the hand: nearer the wrist, further; the palm: further, nearer
	for v in loop:
		sk.w[v] = {f"hand_{L}": 0.6, f"thumb_01_{L}": 0.4}
	finger(loop, pts, r, [f"thumb_{i:02d}_{L}" for i in (1, 2, 3)], d, THENAR)

	# ------------------------------------------------------------ leg
	hp, kn, an = mx(cpm.HIP, 1.0), mx(cpm.KNEE, 1.0), mx(cpm.ANKLE, 1.0)
	crotch = sk.vert(CROTCH, {"hips": 1.0})
	phis = [180.0, 144.0, 108.0, 72.0, 36.0, 0.0, -36.0, -72.0, -108.0, -144.0]      # the crotch, then the pelvis ring's columns 0..8

	def leg_ring(c, out, fwd, ro, ri, rf, rb, wgt, e=1.0):
		row = []
		for ph in phis:
			co, si = math.cos(math.radians(ph)), math.sin(math.radians(ph))
			row.append(sk.vert(c + out * (spow(co, e) * (ro if co > 0 else ri)) + fwd * (spow(si, e) * (rf if si > 0 else rb)), wgt))
		return row

	def leg_frame(axis):
		a_ = axis.normalized()
		out = Vector((1, 0, 0))
		out = (out - a_ * out.dot(a_)).normalized()
		return out, out.cross(a_) if out.cross(a_).y < 0 else -out.cross(a_)
	sk.piece = 0                                       # the trunks' leg: down to the thigh's first ring is still the torso, so the
	                                                   # crotch underneath belongs to it (Mark 2026-12-09)
	prev = [crotch] + tv["P"]
	out, fwd = leg_frame(kn - hp)
	for i, (tt_, ro, ri, rf, rb) in enumerate(THIGH):
		wgt = {f"thigh_{L}": 1.0}
		if i == 0:
			wgt = {f"thigh_{L}": 0.75, "hips": 0.25}
		if tt_ > 0.8:
			wgt = {f"thigh_{L}": 0.8, f"shin_{L}": 0.2}
		row = leg_ring(hp.lerp(kn, tt_), out, fwd, ro, ri, rf, rb, wgt)
		if i == 0:
			# the seam follows the body's own folds, so a raised thigh folds where a real one does (Mark 2026-12-09: "Its
			# called the inguinal crease"): in front the crease from the hip bone down to the pubis, round the outside just
			# above the hip joint, behind the fold under the buttock, inside just under the crotch
			c0 = hp.lerp(kn, tt_)
			front = fwd if fwd.y < 0 else -fwd
			for v in row:
				sn = max(-1.0, min(1.0, (v.co - c0).dot(out) / ro))
				fn = max(-1.0, min(1.0, (v.co - c0).dot(front) / max(rf, rb)))
				v.co.z += LEG_SEAM[0] + LEG_SEAM[1] * sn + LEG_SEAM[2] * fn + LEG_SEAM[3] * max(0.0, sn) * max(0.0, fn)
				sk.w[v] = {f"thigh_{L}": 0.5, "hips": 0.5}     # on the fold: half and half
				if fn < -0.3:                              # behind, the thigh pulls the skin under the buttock with it
					sk.w[v] = {f"thigh_{L}": 0.7, "hips": 0.3}
			for k_, t_ in ((4, 0.12), (5, 0.25), (6, 0.30), (7, 0.20)):   # and the buttock above it stretches after the thigh
				sk.w[tv["P"][k_]] = {"hips": 1.0 - t_, f"thigh_{L}": t_}
		sk.loft(prev, row)
		sk.piece = 4                                   # the leg starts at the thigh's first ring, level with the crotch
		prev = row
	out2, fwd2 = leg_frame(an - kn)
	row = leg_ring(kn, (out + out2).normalized(), (fwd + fwd2).normalized(), *KNEE, {f"thigh_{L}": 0.5, f"shin_{L}": 0.5})
	sk.loft(prev, row)
	prev = row
	for tt_, ro, ri, rf, rb in SHIN:
		wgt = {f"shin_{L}": 1.0}
		if tt_ < 0.2:
			wgt = {f"thigh_{L}": 0.2, f"shin_{L}": 0.8}
		if tt_ > 0.9:
			wgt = {f"shin_{L}": 0.5, f"foot_{L}": 0.5}
		row = leg_ring(kn.lerp(an, tt_), out2, fwd2, ro, ri, rf, rb, wgt)
		sk.loft(prev, row)
		prev = row
	# the foot: the same ring, turning forward
	nfoot = len(FOOT)
	for i, ((ty, tz), (by, bz), wo, wi, e) in enumerate(FOOT):
		top_p = Vector((an.x + 0.004, an.y + ty, tz))
		bot_p = Vector((an.x + 0.004, an.y + by, bz))
		mid = (top_p + bot_p) / 2.0
		half = (top_p - bot_p) / 2.0
		wgt = {f"foot_{L}": 1.0} if i < 3 else ({f"foot_{L}": 0.5, f"toe_{L}": 0.5} if i == 3 else {f"toe_{L}": 1.0})
		row = []
		for ph in phis:
			co, si = math.cos(math.radians(ph)), math.sin(math.radians(ph))
			p = mid + Vector((1, 0, 0)) * (spow(co, e) * (wo if co > 0 else wi)) + half * spow(si, e)
			p.z = max(p.z, 0.0)
			row.append(sk.vert(p, wgt))
		sk.piece = 4 if i == 0 else 5                      # the foot starts at the ankle's ring
		sk.loft(prev, row)
		prev = row
	tip = sk.vert(sum((v.co for v in prev), Vector()) / 10.0 + Vector((0, -0.010, -0.002)), {f"toe_{L}": 1.0})
	for k in range(10):
		sk.face(prev[k], prev[(k + 1) % 10], tip)

	# ------------------------------------------------------------ every face into four, then the head on the neck's ring
	sk, prev = subdivide(sk)
	# The leg's seam ring is lifted on a slant through the torso's level rings, which leaves long thin triangles round the
	# groin; folded, they show as a jumble (Mark 2026-12-09, flat shaded: "heres without smoothing so you can see how bad
	# it looks"). The verts round the hip slide along the surface toward the middle of their neighbours, which evens the
	# faces out without changing the shape.
	for _ in range(int(GROIN_RELAX[1])):
		sk.bm.normal_update()
		move = {}
		for v in sk.bm.verts:
			d_ = (v.co - hp).length
			if d_ > GROIN_RELAX[0] or not v.link_edges:
				continue
			avg = sum((e.other_vert(v).co for e in v.link_edges), Vector()) / len(v.link_edges)
			m_ = avg - v.co
			m_ -= v.normal * m_.dot(v.normal)
			if abs(v.co.x) < 1e-4:
				m_.x = 0.0
			move[v] = m_ * GROIN_RELAX[2] * min(1.0, (GROIN_RELAX[0] - d_) / 0.06)
		for v, m_ in move.items():
			v.co += m_
	# the hip pivots, it does not curve (Mark 2026-12-09: "on the hip its like curved but when we crouch it should be like
	# pivoted"): the subdividing spread the hips / thigh blend over a wide band, this pulls it back to a narrow one on the seam
	# In front the hip is a hinge on the mesh's own seam ring across the groin (Mark 2026-12-09, after looking at Valheim's
	# body: "they basically do the same thing but theres not too much overlapping geometry"): the blend goes by the ANGLE
	# round the joint and runs over only HIP_FOLD[0] degrees of arc, centred on that ring, so the belly stays still, the
	# thigh turns whole, and the fold is the clean line where the top of the thigh meets the belly. Gathering the skin onto
	# the crease over a wide arc (tried: 120 degrees, with a bone sliding the crease outward) piled thin triangles into the
	# fold, which looks smooth with smoothed normals and a jumble in the game's faceted shading.
	def arc(v):
		return math.degrees(math.atan2(hp.y - v.co.y, hp.z - v.co.z))      # 0 straight down, 90 straight ahead of the joint
	def hip_only(w):
		return all(k == "hips" or k == f"thigh_{L}" for k in w)
	# the crease is the mesh's own seam ring across the groin (low by the crotch, high by the hip bone): the fold has to run
	# along those edges, a level fold cuts across them and comes out lumpy
	seam = sorted((v.co.x, arc(v), v.co.copy()) for v in sk.bm.verts if hip_only(sk.w[v]) and len(sk.w[v]) == 2
		and abs(sk.w[v]["hips"] - 0.5) < 0.02 and v.co.y < hp.y - 0.015)
	print("[player] hip crease, x: degrees of arc  " + "  ".join(f"{x:.3f}: {a:.0f}" for x, a, _ in seam))
	def crease_arc(x):
		if x <= seam[0][0]:
			return seam[0][1]
		for (x0, a0, _), (x1, a1, _) in zip(seam, seam[1:]):
			if x <= x1:
				return a0 + (a1 - a0) * (x - x0) / max(1e-9, x1 - x0)
		return seam[-1][1]
	for v in sk.bm.verts:
		w = sk.w[v]
		if not hip_only(w) or (v.co - hp).length > HIP_FOLD[1]:
			continue
		t_ = w.get(f"thigh_{L}", 0.0) / sum(w.values())
		front = max(0.0, min(1.0, (hp.y - HIP_FOLD[2] - v.co.y) / HIP_FOLD[3]))
		front *= max(0.0, min(1.0, (hp.x + HIP_FOLD[4] - v.co.x) / 0.04))   # not round the outside of the hip: that skin stretches, it does not fold
		if front > 0.0:
			ca = crease_arc(v.co.x)
			near = min((v.co - c).length for _, _, c in seam)
			front *= max(0.0, min(1.0, 1.0 - (near - HIP_FOLD[5]) / 0.05))      # only near the crease: further off the old blend stands
			ta = max(0.0, min(1.0, 0.5 - (arc(v) - ca) / HIP_FOLD[0]))
			t_ += (ta - t_) * front
		# the fold itself rides the fold bone, which turns half as far as the thigh: the skin on the fold keeps its
		# distance from the joint in place of sinking toward it, and each side of it only has half the turn to take up
		fold = f"hipfold_{L}"
		nw = {"hips": 1.0 - 2.0 * t_, fold: 2.0 * t_} if t_ <= 0.5 else {fold: 2.0 - 2.0 * t_, f"thigh_{L}": 2.0 * t_ - 1.0}
		if abs(v.co.x) < 1e-4:
			t_ = min(t_, 0.5)                          # the middle line follows both legs' folds alike
			nw = {"hips": 1.0 - 2.0 * t_, "hipfold_l": t_, "hipfold_r": t_}
		sk.w[v] = {k: x for k, x in nw.items() if x > 1e-4}
	# the other bending joints get the same half-way bone (Mark 2026-12-09: "Yes, do the rest"): the skin shared between the
	# bone above a joint and the bone below it is handed above -> fold -> below, the fold turning half as far as the bone below
	for child, fold in ((f"upperarm_{L}", f"shoulderfold_{L}"), (f"forearm_{L}", f"elbowfold_{L}"), (f"shin_{L}", f"kneefold_{L}")):
		above = {f"upperarm_{L}": ("chest", f"clavicle_{L}", "spine_02"), f"forearm_{L}": (f"upperarm_{L}",), f"shin_{L}": (f"thigh_{L}",)}[child]
		for v in sk.bm.verts:
			w = sk.w[v]
			if child not in w or not any(a_ in w for a_ in above):
				continue
			if child.startswith("upperarm") and v.co.z < sh.z - 0.015 and abs(v.co.y - sh.y) < ARMPIT[3]:
				continue                                   # the armpit, see spread() below
			tot = sum(w.values())
			t_ = w[child] / tot
			rest = {k: x / tot for k, x in w.items() if k != child}
			if t_ <= 0.5:
				nw = {k: x * (1.0 - 2.0 * t_) / (1.0 - t_) for k, x in rest.items()}
				nw[fold] = 2.0 * t_
			else:
				nw = {fold: 2.0 - 2.0 * t_, child: 2.0 * t_ - 1.0}
			sk.w[v] = {k: x for k, x in nw.items() if x > 1e-4}
	# a ball joint needs its blend spread wide, or the skin breaks along one ring (Mark 2026-12-09: "shoulder looks rough as
	# hell still", "the hip looks bad when the knee is raised"): the weights round the shoulder, and behind and under the hip
	# where the buttock stretches after a raised thigh, are averaged with their neighbours' a few times over
	def spread(centre, reach, rounds, how_much):
		near = [v for v in sk.bm.verts if (v.co - centre).length < reach]
		for _ in range(rounds):
			new_w = {}
			for v in near:
				k_ = how_much(v) * (1.0 - (v.co - centre).length / reach)
				if k_ <= 0.0:
					continue
				nb = [e.other_vert(v) for e in v.link_edges]
				acc = {}
				for o in nb:
					for b_, x in sk.w[o].items():
						acc[b_] = acc.get(b_, 0.0) + x / len(nb)
				mix = {b_: (1.0 - k_) * sk.w[v].get(b_, 0.0) + k_ * acc.get(b_, 0.0) for b_ in set(acc) | set(sk.w[v])}
				if abs(v.co.x) < 1e-4:                         # the middle line: what one side pulls, the other pulls too
					for b_ in [b_ for b_ in mix if b_.endswith("_l")]:
						x = mix.pop(b_) / 2.0
						mix[b_] = x
						mix[b_[:-1] + "r"] = mix.get(b_[:-1] + "r", 0.0) + x
				tot = sum(mix.values())
				new_w[v] = {b_: x / tot for b_, x in mix.items() if x / tot > 1e-3}
			for v, w in new_w.items():
				tot = sum(w.values())
				sk.w[v] = {b_: x / tot for b_, x in w.items()}
	# (the strip straight under the arm has no fold bone: there the plain chest / arm blend sinking toward the joint is wanted,
	# it is what makes the armpit a hollow between its two walls when the arm goes up, in place of a web from ribs to arm; and it is
	# kept out of the spread, or the ribs follow the arm up)
	# (not the cap on top of the shoulder: that muscle rides the arm, and piles up beside the neck when the arm goes up)
	spread(sh, SHOULDER_SPREAD[0], int(SHOULDER_SPREAD[1]),
		lambda v: SHOULDER_SPREAD[2] * (1.0 - 0.7 * max(0.0, min(1.0, (v.co.z - sh.z + 0.01) / 0.03)) * max(0.0, min(1.0, (v.co.x - sh.x + 0.03) / 0.03)))
			* (1.0 - 0.9 * max(0.0, min(1.0, (sh.z - 0.01 - v.co.z) / 0.03)) * max(0.0, min(1.0, (ARMPIT[3] + 0.02 - abs(v.co.y - sh.y)) / 0.02)))
			* (1.0 - max(0.0, min(1.0, (sh.z - SHOULDER_SPREAD[3] - v.co.z) / 0.06))))
	# the armpit's hollow: the skin right under the joint is half chest, half arm with no fold bone between, so when the arm
	# goes up it is drawn in toward the joint - a pocket between the two walls, which is what an armpit is
	pit = sh + Vector((0.0, 0.0, -ARMPIT[4]))
	for v in sk.bm.verts:
		d_ = (v.co - pit).length
		if d_ < ARMPIT[5]:
			g_ = (1.0 - (d_ / ARMPIT[5]) ** 2) ** 2
			w = sk.w[v]
			mix = {b_: x * (1.0 - g_) for b_, x in w.items()}
			for b_ in ("chest", f"upperarm_{L}"):
				mix[b_] = mix.get(b_, 0.0) + 0.5 * g_
			sk.w[v] = mix
	spread(pit, ARMPIT[5] + 0.03, 3, lambda v: 0.6)        # and its rim is eased, or the pocket gets a lip
	spread(hp, HIP_SPREAD[0], int(HIP_SPREAD[1]),
		lambda v: HIP_SPREAD[2] * max(0.0, min(1.0, max((v.co.y - hp.y + 0.02) / 0.05, (hp.z - 0.05 - v.co.z) / 0.05, (v.co.x - hp.x - 0.03) / 0.04))))
	add_muscles(sk, cpm)
	prev.sort(key=lambda v: math.atan2(v.co.x, -(v.co.y - 0.004)))
	sk.piece = 1                                       # the head starts at the ring on top of the neck
	if len(prev) != len(HA2):
		raise RuntimeError(f"the top of the neck has {len(prev)} vertices, the head's rings {len(HA2)}")
	head_rows = {}
	for name, zf, zb, f, b, hw, e, mix in HEAD[2:]:
		ang = HA2
		if name == "J":
			zs = JAW_Z
		else:
			zs = [zf + (zb - zf) * (1.0 - math.cos(math.radians(a))) / 2.0 for a in ang]
		pts = half_ring(ang, 0.0, hw, f, b, e, cy=HEAD_Y, zs=zs)
		for p, a in zip(pts, ang):
			if a < FACE_ANGLE:
				p.y += face_relief(p.x, p.z)
		if name == "J":
			w = [{"head": 1.0} if a < 95.0 else {"head": 0.75, "neck": 0.25} for a in ang]
		else:
			w = [{"head": 1.0}] * len(ang)
		row = [sk.vert(p, w[c]) for c, p in enumerate(pts)]
		sk.loft(prev, row, closed=False)
		head_rows[name] = row
		prev = row
	# the crown: a square grid of four-sided faces drawn out to the last ring (8 x 8 over the whole head, half of it here),
	# so no faces meet in a point on top of the bald head
	centre = Vector((0.0, HEAD_Y, 0.0))

	def on_ring(t):
		k = min(int(t), len(prev) - 2)
		return prev[k].co.lerp(prev[k + 1].co, t - k)
	grid = {}
	for i in range(4, 9):
		for j in range(9):
			di, dj = i - 4, j - 4
			m = max(abs(di), abs(dj))
			if m == 4:
				grid[i, j] = prev[di if j == 0 else (4 + j if i == 8 else 12 + (8 - i))]
			elif m == 0:
				grid[i, j] = sk.vert((0.0, HEAD_Y, 1.750), {"head": 1.0})
			else:
				idx = di if dj == -m else (m + dj + m if di == m else 3 * m + (m - di))
				p = on_ring(idx * 32.0 / (8 * m))
				q = centre + (p - centre) * (m / 4.0)
				q.z = p.z + (1.750 - p.z) * math.sqrt(1.0 - (m / 4.0) ** 2)
				if di == 0:
					q.x = 0.0
				grid[i, j] = sk.vert(q, {"head": 1.0})
	for i in range(4, 8):
		for j in range(8):
			sk.face(grid[i, j], grid[i + 1, j], grid[i + 1, j + 1], grid[i, j + 1])

	# ------------------------------------------------------------ ear
	bm = sk.bm
	cols, rows, move, scale, flare, press = EAR
	ear_faces = []
	for lo, hi in zip(rows, rows[1:]):
		for c in range(cols[0], cols[1]):
			want = {head_rows[lo][c], head_rows[lo][c + 1], head_rows[hi][c], head_rows[hi][c + 1]}
			ear_faces += [f for f in bm.faces if set(f.verts) == want]
	res = bmesh.ops.extrude_face_region(bm, geom=ear_faces)
	new = [g for g in res["geom"] if isinstance(g, bmesh.types.BMVert)]
	centre = sum((v.co for v in new), Vector()) / len(new)
	half_y = max(abs(v.co.y - centre.y) for v in new)
	half_z = max(abs(v.co.z - centre.z) for v in new)
	for v in new:
		u, h = (v.co.y - centre.y) / half_y, (v.co.z - centre.z) / half_z
		off = v.co - centre
		if abs(u) > 0.5 and abs(h) > 0.7:                  # the corners are cut: the rim is an oval
			off.z *= 0.72
			off.y *= 0.85
		if h < -0.3:
			off.y *= 0.85                                  # the lobe is narrower than the top
		v.co = centre + off * scale + move
		v.co.x += flare * (u + 1.0) / 2.0                  # the back edge stands off the head
		if abs(u) < 0.5 and abs(h) < 0.7:
			v.co.x -= press                                # the hollow inside the rim
		sk.w[v] = {"head": 1.0}
	bmesh.ops.delete(bm, geom=[f for f in ear_faces if f.is_valid], context="FACES")

	# the head, a little larger than life (Mark 2026-12-09: "head seems too small as well, like 5% or something")
	for v in bm.verts:
		v.co = Vector(head_grown(*v.co))
	# ------------------------------------------------------------ triangles, then the right half as the mirror image
	cut_diagonals(bm)
	mirror(sk)
	bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
	bm.verts.index_update()
	weights = [(v.index, sk.w[v]) for v in bm.verts]
	pieces = [f.material_index for f in bm.faces]
	for f in bm.faces:
		f.material_index = 0
	open_edges = sum(1 for e in bm.edges if len(e.link_faces) != 2)
	if open_edges:
		raise RuntimeError(f"the skin is not closed: {open_edges} edges do not have two faces")
	me = bpy.data.meshes.new("body")
	bm.to_mesh(me)
	bm.free()
	ob = bpy.data.objects.new("body", me)
	bpy.context.scene.collection.objects.link(ob)
	for i, wv in weights:
		for k, x in wv.items():
			g = ob.vertex_groups.get(k) or ob.vertex_groups.new(name=k)
			g.add([i], x, "REPLACE")
	me.attributes.new("piece", "INT", "FACE").data.foreach_set("value", pieces)
	me.uv_layers.new(name="uv")
	for p in me.polygons:
		p.use_smooth = True
	zs = [v.co.z for v in me.vertices]
	print(f"[player] built from scratch: {len(me.vertices)} vertices, {len(me.polygons)} triangles, height {max(zs) - min(zs):0.3f} m, soles at {min(zs):0.3f}")
	return ob


# ------------------------------------------------------------------ shading
SHADE_SMOOTH = 0.0                 # 0 = every face flat, 1 = fully smooth. Mark 2026-12-09: "faceted in game". A face here is the
#                                    four-sided face, not its two triangles: shaded per triangle the cuts read as "so triangular"


def quad_normals(me):
	"""Per polygon: the normal of the four-sided face the triangle was cut from (its own where it has no partner), so a
	flat-shaded body shows four-sided facets and never the diagonal cuts."""
	import bmesh
	bm = bmesh.new()
	bm.from_mesh(me)
	bmesh.ops.join_triangles(bm, faces=bm.faces[:], angle_face_threshold=math.radians(60.0), angle_shape_threshold=math.radians(180.0))
	bm.normal_update()
	key = {}
	for f in bm.faces:
		vs = [v.index for v in f.verts]
		n = f.normal.copy()
		if len(vs) == 4:
			n = (f.verts[2].co - f.verts[0].co).cross(f.verts[3].co - f.verts[1].co).normalized()
			if n.dot(f.normal) < 0.0:
				n = -n
		for a in range(len(vs)):
			for b in range(a + 1, len(vs)):
				for c in range(b + 1, len(vs)):
					key[frozenset((vs[a], vs[b], vs[c]))] = n
	bm.free()
	return [key.get(frozenset(p.vertices), p.normal) for p in me.polygons]


def set_normals(me, k=None):
	"""Each corner's normal is part its face's, part its vertex's (SHADE_SMOOTH). The face part is the four-sided face's."""
	k = SHADE_SMOOTH if k is None else k
	for p in me.polygons:
		p.use_smooth = True
	vn = [v.normal.copy() for v in me.vertices]
	fn = quad_normals(me)
	out = []
	for p in me.polygons:
		for vi in p.vertices:
			out.append((fn[p.index] * (1.0 - k) + vn[vi] * k).normalized()[:])
	me.normals_split_custom_set(out)


# ------------------------------------------------------------------ texture
SKIN = (0.77, 0.59, 0.46)
# The character creator's skin tones, very fair Nordic to deep brown, in gamma (as painted). Must match SkinTones in
# Code/Player/CharacterLook.cs, index by index; the entry equal to SKIN (index 4) is the body's own texture.
SKIN_TONES = [
	(0.97, 0.87, 0.82), (0.94, 0.80, 0.72), (0.89, 0.73, 0.62), (0.84, 0.67, 0.54), (0.77, 0.59, 0.46),
	(0.69, 0.54, 0.38), (0.60, 0.43, 0.30), (0.48, 0.32, 0.21), (0.36, 0.23, 0.15), (0.25, 0.16, 0.11),
]
CLOTH = (0.30, 0.27, 0.24)
LIP = (0.67, 0.46, 0.39)           # close to the skin: painted red lips on this face read as a doll
AO_STRENGTH = 0.30
AO_REACH = 0.10                    # m
AO_BLUR = 0.015                    # m
WAISTBAND = 1.030                  # m: the trunks' top edge
CLAV_E = (0.0, 0.2, 0.55, 0.9, 0.9, 0.9, 0.55, 0.2, 0.0)     # the collarbone's share of ring E (the top of the shoulder), column by column
CLAV_D = (0.0, 0.15, 0.5, 0.0, 0.0, 0.0, 0.5, 0.15, 0.0)    # and of ring D under it (columns 3..5 there are the arm's opening)
DELTOID = 0.032                    # m: how far the shoulder muscle stands out of the skin
ARMPIT = (0.012, 0.010, 0.012, 0.040, 0.075, 0.110)   # m: the armpit's front wall, back wall, how deep the hollow between them is pushed in, the
                                   # hollow's half width, how far under the joint its middle is, and how far round that the skin is half chest, half arm
SHOULDER_SPREAD = (0.21, 9, 0.8, 0.09)    # m, rounds, strength, m: how far round the shoulder joint the weights are averaged out, and how far below it (lower, the ribs flare out after a raised arm)
HIP_SPREAD = (0.24, 8, 0.8)         # the same behind and under the hip joint (the front keeps its narrow fold)
GROIN_RELAX = (0.24, 8, 0.5)        # m, rounds, strength: the verts this near the hip joint are evened out along the surface
HIP_FOLD = (24.0, 0.26, 0.0, 0.05, 0.10, 0.07)  # degrees of arc round the hip joint the front blend runs over (narrow: a hinge), m: its reach, and where ahead of the joint it starts and is full, how far outside the joint it still applies, and how far from the crease
LEG_SEAM = (0.033, 0.045, 0.040, 0.080)     # m: the leg's seam ring is lifted, then tilted up outside, up in front, and up again where both (the hip bone)
GRAIN = 0.0                        # Mark 2026-12-08: the grain read as "static"; the skin is "pretty much the same throughout"


def _hash(ix, iy, iz):
	h = (ix * 73856093) ^ (iy * 19349663) ^ (iz * 83492791)
	h = (h ^ (h >> 13)) * 1274126177
	return ((h ^ (h >> 16)) & 0xFFFF) / 65535.0


def _save_png(cpm, name, canvas):
	import os
	import numpy as np
	TEX = canvas.shape[0]
	out = np.concatenate([canvas, np.ones((TEX, TEX, 1))], axis=2).astype(np.float32)
	img = bpy.data.images.new(name, TEX, TEX, alpha=False)
	img.pixels.foreach_set(np.ascontiguousarray(out).ravel())
	img.filepath_raw = os.path.join(cpm.MODEL_DIR, name + ".png")
	img.file_format = "PNG"
	img.save()
	return img


def paint(cpm, name, ob, tones=True):
	"""The colour map, drawn here pixel by pixel from where each pixel sits on the body (nothing is carried over from a
	painting): skin, shade where the body shades itself, briefs, lips, the eyes. With tones, also one copy per skin tone
	of the character creator (SKIN_TONES): <name>_skinNN.png / .vmat beside it."""
	import os
	import numpy as np
	from mathutils.bvhtree import BVHTree
	TEX = cpm.TEX
	me = ob.data
	me.calc_loop_triangles()
	co = np.array([v.co[:] for v in me.vertices])
	piece = np.array([d.value for d in me.attributes["piece"].data])
	vnorm = np.array([v.normal[:] for v in me.vertices])      # the shade is cast along the smooth surface: no facet shows in it
	uv = np.array([d.uv[:] for d in me.uv_layers.active.data])
	tree = BVHTree.FromPolygons([Vector(c) for c in co], [t.vertices[:] for t in me.loop_triangles])
	SS = 3
	R = TEX * SS
	pos = np.zeros((TEX, TEX, 3))
	nrm = np.zeros((TEX, TEX, 3))
	cnt = np.zeros((TEX, TEX))
	pcw = np.zeros((TEX, TEX, len(PIECES)))
	for t in me.loop_triangles:
		n = uv[list(t.loops)] * R
		P = co[list(t.vertices)]
		x0, y0 = np.floor(n.min(0)).astype(int)
		x1, y1 = np.ceil(n.max(0)).astype(int)
		x0, y0, x1, y1 = max(x0, 0), max(y0, 0), min(x1, R), min(y1, R)
		if x1 <= x0 or y1 <= y0:
			continue
		X, Y = np.meshgrid(np.arange(x0, x1) + 0.5, np.arange(y0, y1) + 0.5)
		d = (n[1, 0] - n[0, 0]) * (n[2, 1] - n[0, 1]) - (n[1, 1] - n[0, 1]) * (n[2, 0] - n[0, 0])
		if abs(d) < 1e-12:
			continue
		w1 = ((X - n[0, 0]) * (n[2, 1] - n[0, 1]) - (Y - n[0, 1]) * (n[2, 0] - n[0, 0])) / d
		w2 = ((n[1, 0] - n[0, 0]) * (Y - n[0, 1]) - (n[1, 1] - n[0, 1]) * (X - n[0, 0])) / d
		w0 = 1.0 - w1 - w2
		inside = (w0 >= -1e-6) & (w1 >= -1e-6) & (w2 >= -1e-6)
		if not inside.any():
			continue
		w0, w1, w2 = w0[inside], w1[inside], w2[inside]
		p = w0[:, None] * P[0] + w1[:, None] * P[1] + w2[:, None] * P[2]
		ty, tx = (Y[inside] // SS).astype(int), (X[inside] // SS).astype(int)
		np.add.at(pos, (ty, tx), p)
		np.add.at(cnt, (ty, tx), 1.0)
		np.add.at(pcw, (ty, tx, piece[t.polygon_index]), 1.0)
		VN = vnorm[list(t.vertices)]
		np.add.at(nrm, (ty, tx), w0[:, None] * VN[0] + w1[:, None] * VN[1] + w2[:, None] * VN[2])
	have = cnt > 0
	ys, xs = np.nonzero(have)
	P = pos[ys, xs] / cnt[ys, xs][:, None]
	PC = pcw[ys, xs].argmax(1)                         # a pixel on a seam belongs to the piece that covers more of it
	N = nrm[ys, xs]
	N /= np.maximum(np.linalg.norm(N, axis=1), 1e-9)[:, None]
	side = np.where(P[:, 0] < 0.0, -1.0, 1.0)
	P[:, 0] *= side                        # everything is worked out on the left half: the right is its mirror image
	N[:, 0] *= side

	# shade where the body shades itself: rays up and around from each pixel
	tilt = math.radians(50.0)
	ao = np.zeros(len(P))
	for i in range(len(P)):
		n = Vector(N[i])
		t1 = n.cross(Vector((0, 0, 1)))
		if t1.length < 1e-3:
			t1 = n.cross(Vector((0, 1, 0)))
		t1.normalize()
		t2 = n.cross(t1)
		o = Vector(P[i]) + n * 0.003
		hit = 0.0
		for k in range(8):
			a = k * math.pi / 4.0
			dirn = n * math.cos(tilt) + (t1 * math.cos(a) + t2 * math.sin(a)) * math.sin(tilt)
			r = tree.ray_cast(o, dirn, AO_REACH)
			if r[0] is not None:
				hit += 1.0 - r[3] / AO_REACH
		ao[i] = hit / 8.0
	# the rays start on flat triangles, so the shade comes out in triangle-shaped patches: average it over 1.5 cm of skin
	from mathutils.kdtree import KDTree
	kd = KDTree(len(P))
	for i in range(len(P)):
		kd.insert(Vector(P[i]), i)
	kd.balance()
	ao = np.array([np.mean([ao[j] for _, j, _ in kd.find_range(Vector(P[i]), AO_BLUR)]) for i in range(len(P))])
	U = np.array([head_ungrown(*p) for p in P])           # the face is painted by the heights of the head as first built
	x, y, z = U[:, 0], U[:, 1], U[:, 2]
	q = np.round(P * 256.0).astype(np.int64)
	grain = np.array([_hash(int(a), int(b), int(c)) for a, b, c in q]) - 0.5

	col = np.tile(np.array(SKIN), (len(P), 1))
	# warmer where the skin is thin: knees, elbows, knuckles, cheeks, nose, ears
	warm = np.zeros(len(P))
	kn, el = cpm.KNEE, cpm.ELBOW
	w, d, t, n_ = cpm.hand_frame(1.0)
	for c, rad, amt in ((Vector((kn.x, kn.y - 0.05, kn.z)), 0.06, 1.0), (Vector((el.x, el.y + 0.03, el.z)), 0.05, 1.0),
			(w + d * 0.09 - n_ * 0.01, 0.045, 0.8), (Vector((0.045, -0.085, 1.60)), 0.03, 0.7), (Vector((0.0, -0.125, 1.603)), 0.02, 0.8),
			(Vector((0.09, 0.0, 1.635)), 0.03, 0.8)):
		dd = np.linalg.norm(U - np.array(c[:]), axis=1)
		warm = np.maximum(warm, amt * np.clip(1.0 - dd / rad, 0.0, 1.0))
	col *= 1.0 + warm[:, None] * np.array([0.02, -0.07, -0.08])

	head = z > 1.50
	front = y < -0.06
	# the face: shade in the eye sockets and beside and under the nose, lips that taper to their corners. No hair and no
	# brows are painted (Mark 2026-12-09: "dont put eyebrows and hair as textures. make him bald for now")
	brow = brow_line(x)                                 # the socket's shade lies under the brow and slants with it
	socket = head & front & (z > 1.630 + 0.003 * np.clip((x - 0.030) / 0.022, 0.0, 1.0)) & (z < brow) & (x > 0.009) & (x < 0.054)
	col[socket] *= 0.90
	col[socket & (z > brow - 0.006)] *= 0.90            # the brow's own shadow, right under its edge
	wing = head & front & (z > 1.590) & (z < 1.612) & (x > 0.0078) & (x < 0.0122)
	col[wing] *= 0.86
	under = head & front & (z > 1.5935) & (z < 1.5975) & (x < 0.009) & (y < -0.103)
	col[under] *= 0.72
	bridge = head & front & (z > 1.594) & (z < 1.655) & (x < 0.005)
	col[bridge] *= 1.06
	half = 0.0058 * np.sqrt(np.clip(1.0 - (x / 0.024) ** 2, 0.0, 1.0))
	lips = head & front & (np.abs(z - 1.5585) < half) & (x < 0.024)
	col[lips & (z >= 1.5585)] = np.array(LIP) * 0.9
	col[lips & (z < 1.5585)] = LIP
	col[head & front & (np.abs(z - 1.5590) < 0.0021) & (x < 0.021)] = np.array(LIP) * 0.55
	chin = head & front & (z > 1.540) & (z < 1.546) & (x < 0.016)
	col[chin] *= 0.93
	nip = (np.linalg.norm(P[:, [0, 2]] - np.array([0.108, 1.305]), axis=1) < 0.009) & (y < -0.08) & (PC == 0)
	if NIPPLES:
		col[nip] = (0.56, 0.37, 0.31)
	navel = (np.linalg.norm(P[:, [0, 2]] - np.array([0.0, 1.050]), axis=1) < 0.006) & (y < -0.08) & (PC == 0)
	col[navel] = np.array(SKIN) * 0.6

	# trunks: the torso piece below the waistband; it runs down to the thigh's first ring, so they cover the crotch and the seat
	cloth = (PC == 0) & (z < WAISTBAND)
	col[cloth] = CLOTH
	col[cloth & (z > WAISTBAND - 0.010)] = np.array(CLOTH) * 0.8
	if TOP:                              # her band top: the torso piece between two heights, a darker hem at each edge
		# its top edge dips at the breastbone and under each arm (a soft sweetheart line), so no edge runs into the shoulder's seam
		t_hi = TOP[1] - 0.016 * np.exp(-(P[:, 0] / 0.030) ** 2) - 0.020 * np.clip((P[:, 0] - 0.120) / 0.050, 0.0, 1.0)
		top = (PC == 0) & (z > TOP[0]) & (z < t_hi)
		col[top] = CLOTH
		col[top & ((z < TOP[0] + 0.008) | (z > t_hi - 0.008))] = np.array(CLOTH) * 0.8
		cloth = cloth | top

	if DIRT:                             # blotches of dirt: a soft value noise over the body, darker and greyer where it is high
		cell = P / DIRT[1]
		base = np.floor(cell).astype(np.int64)
		fr = cell - base
		fr = fr * fr * (3.0 - 2.0 * fr)
		noise = np.zeros(len(P))
		for dx in (0, 1):
			for dy in (0, 1):
				for dz in (0, 1):
					hv = np.array([_hash(int(a) + dx, int(b) + dy, int(c) + dz) for a, b, c in base])
					wgt = (fr[:, 0] if dx else 1.0 - fr[:, 0]) * (fr[:, 1] if dy else 1.0 - fr[:, 1]) * (fr[:, 2] if dz else 1.0 - fr[:, 2])
					noise += hv * wgt
		dirt = np.clip((noise - 0.45) / 0.30, 0.0, 1.0) * DIRT[0]
		dirt[cloth] *= 0.5
		col *= (1.0 - dirt)[:, None] * (1.0 + dirt[:, None] * np.array([0.0, 0.02, 0.05]))
	col *= (1.0 - AO_STRENGTH * ao)[:, None]
	col *= (1.0 + GRAIN * 2.0 * grain)[:, None]
	canvas = np.zeros((TEX, TEX, 4))             # colour, and a fourth channel: 1 on skin (the skin tones recolour only that)
	canvas[ys, xs, :3] = np.clip(col, 0.0, 1.0)
	canvas[ys, xs, 3] = np.where(cloth, 0.0, 1.0)
	print(f"[player] painted {len(P)} of {TEX * TEX} pixels")
	covered = have.copy()
	for _ in range(TEX):                                 # grow the pieces' edge colours into the gaps
		if have.all():
			break
		tot = np.zeros_like(canvas)
		num = np.zeros((TEX, TEX))
		for dy in (-1, 0, 1):
			for dx in (-1, 0, 1):
				if dx or dy:
					tot += np.roll(np.roll(canvas * have[:, :, None], dy, 0), dx, 1)
					num += np.roll(np.roll(have, dy, 0), dx, 1)
		grow = ~have & (num > 0)
		canvas[grow] = tot[grow] / num[grow][:, None]
		have = have | grow
	skin = canvas[:, :, 3] > 0.5
	canvas = np.ascontiguousarray(canvas[:, :, :3])
	if tones:
		# one texture per skin tone of the character creator (Code/Player/CharacterLook.cs SkinTones): the skin pixels scaled
		# by tone / SKIN, so the shade, the warm spots and the lips keep their share; cloth and eyes keep their colour
		for i, tone in enumerate(SKIN_TONES):
			if tuple(tone) == tuple(SKIN):
				continue                         # the painted tone: the game uses the body's own material for it
			c = canvas.copy()
			c[skin] *= np.array(tone) / np.array(SKIN)
			np.clip(c, 0.0, 1.0, out=c)
			cpm.draw_eyes(c, ys, xs, P)
			tname = f"{name}_skin{i:02d}"
			_save_png(cpm, tname, c)
			cpm.write_vmat(tname)
		print(f"[player] painted {len(SKIN_TONES) - 1} skin tone textures {name}_skinNN.png")
	cpm.draw_eyes(canvas, ys, xs, P)
	img = _save_png(cpm, name, canvas)
	mat = bpy.data.materials.new(name)
	mat.use_nodes = True
	bsdf = mat.node_tree.nodes["Principled BSDF"]
	tex = mat.node_tree.nodes.new("ShaderNodeTexImage")
	tex.image = img
	tex.interpolation = "Closest"          # the game point-samples (pixel_lit): show the same pixels here
	mat.node_tree.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
	bsdf.inputs["Roughness"].default_value = 1.0
	return mat
