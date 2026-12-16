"""
The project's own player model (Mark 2026-12-02: our own human, our own skeleton, our own animations - the
prototype that will replace the engine human).

	"C:/Program Files/Blender Foundation/Blender 5.1/blender.exe" -b --python Blender/scripts/create_player_model.py [-- render <dir>]

Writes into Assets/models/player/body/:

	player_body_v3
	  .fbx / .blend               the skinned body (LOD0-3) on the export skeleton
	  _skinNN.png / .vmat         the same texture once per skin tone of the character creator (player_body_build.SKIN_TONES,
	                              Code/Player/CharacterLook.cs): the skin recoloured, cloth and eyes kept; NN = the tone's index
	  .png / .vmat                512 px colour texture at the game's 256 px/m (lay_uvs: upright pieces on whole pixels,
	                              the right half the mirror image of the left; player_body_build.paint draws it), pixel_lit,
	                              normals half way between flat and smooth
	  .vmdl                       40 u/m, LODs, the clips listed in player_clips.json (create_player_anims.py)
	player_rig_v1.blend           THE ANIMATION FILE: the body on the rig with its controls and one action per clip.
	                              Mark and Claude both edit this one; create_player_anims.py exports from it.
	                              A rebuild keeps every action already in it.

The surface is built from scratch by player_body_build.py (Mark 2026-12-08, after v1's generated body, v2's fitted
Blender Studio base meshes and v3's fit of Rumple's sculpt were each rejected): rings of four-sided faces around the
joints below, a ring on every joint that bends, weights written per ring, the left half mirrored onto the right. An
average 1.75 m man; the skeleton is ours.
Blender space: metres, the character faces -Y, its right side is -X (engine = (-y, x, z)).

Skeleton (every name ends _l / _r where it has a side):
	root > hips > spine_01 > spine_02 > chest > neck > head
	chest > clavicle > upperarm > forearm > hand > thumb / index / middle / ring / pinky _01.._03
	forearm > forearm_twist (takes half the hand's twist, baked into the clips)
	hips > hipfold (takes half the thigh's turn, baked into the clips; the skin on the hip's fold rides it)
	clavicle > shoulderfold, upperarm > elbowfold, thigh > kneefold (the same at the shoulder, elbow and knee)
	hand > grip          the palm bone a weapon is glued to: origin in the closed fist,
	                     local +Y = along the handle out of the thumb side (blade), local +Z = the knuckles (edge)
	hips > thigh > shin > foot > toe

Controls (not exported): ik_hand, pole_elbow, ik_foot, pole_knee per side. The hand and foot follow their ik bone's
position and rotation; hips, spine, chest, neck, head, clavicles, toes and fingers are posed directly.
"""

import math
import os
import shutil
import sys
import tempfile

import bmesh
from mathutils.bvhtree import BVHTree
import bpy
import numpy as np
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
	sys.path.insert(0, HERE)
import blend_beside  # noqa: E402
import player_body_build  # noqa: E402

REPO = os.path.dirname(os.path.dirname(HERE))
NAME = "player_body_v3"        # the body in the rig file and the graph's preview model
RIG_NAME = "player_rig_v1"
MODEL_REL = "models/player/body"
MODEL_DIR = os.path.join(REPO, "Assets", *MODEL_REL.split("/"))
RIG_BLEND = os.path.join(MODEL_DIR, RIG_NAME + ".blend")
CLIPS_JSON = os.path.join(MODEL_DIR, "player_clips.json")
TEX = 512                   # the image on disk
TEXEL_DENSITY = 256.0       # px per metre of skin, the game-wide target for players (Tools/asset_qa/profiles.json)
UV_GUTTER = 4               # px between UV islands in the image
FPS = 30
LOD_RATIOS = [1.0, 0.5, 0.25, 0.1]
FACE_BOX = (1.50, 1.72, -0.045)     # the face the LODs keep whole: between these heights (m) and in front of this y
EAR_BOX = (1.58, 1.69, 0.077)       # the ears: between these heights (m) and further than this from the centre line
# per LOD: how much of the reduction each protected part takes, 0 = none, 1 = like the rest of the body (more with
# distance: a far level needs its outline more than its eyes). "cloth" is every triangle the underwear's painted edge
# runs across: moving one of those bends the edge into a zig-zag
LOD_SHARE = {"face": [0.0, 0.25, 0.6, 0.9], "ears": [0.0, 0.0, 0.0, 0.3], "cloth": [0.0, 0.0, 0.0, 0.6]}
# The eyes: white, brown iris, black pupil and nothing else (Mark 2026-12-09: "just have white brown and black for the
# eye. the eyebrow will have to be added on seperately"; then "eyes are too small, can you make them like stylized").
# One letter is one pixel AND one four-sided face of the mesh (sink_eyes cuts them), 3.9 mm on the face.
EYE = (0.0314, 1.640)               # the left eye's centre (x, z in m); the right eye is its mirror image
EYE_PIXELS = ("BBBBBBB",                   # all one blue, no white, iris or pupil (Mark 2026-12-10)
              "BBBBBBB")
# The eye's shape on the face, from Mark's sketch of 2026-12-10 (an almond was "still not shaped right", and too small
# for the head): a four-sided shape, tall at the outer side and lower by the nose, its top edge running down toward the
# nose, its bottom edge near level, both sides leaning outward at the top. The four corners, as (outward, up) from the
# eye's centre in metres: top by the nose, top outer, bottom outer, bottom by the nose. The faces are stretched to it.
EYE_QUAD = ((-0.0098, 0.0020), (0.0132, 0.0080), (0.0058, -0.0043), (-0.0129, -0.0054))
EYE_SUNK = 0.002                    # the eyeball's faces are set this far back (m) ...
EYE_BULGE = 0.0008                  # ... with the middle this far forward of the corners: a ball, not a flat plate
EYE_SLOPE = 0.004                   # the skin slopes in to the eyeball over this distance around it (one pixel)
EYE_VERTS = set()                   # filled by sink_eyes: the eye grids' vertices, which lay_uvs keeps on its lines
EYE_RECT = []                       # filled by sink_eyes: the left eye's middle (x, z) and half its width, for draw_eyes
EYE_COLOURS = {"B": (0.16, 0.42, 0.78)}
UV_AXIS = 35.0                      # an edge within this many degrees of level / upright in the image is laid exactly so
CLOTH_RED_OVER_BLUE = 0.19          # skin is redder than blue by more than this, the grey cloth by less
SIDES = (("l", 1.0), ("r", -1.0))


def V(x, y, z):
	return Vector((x, y, z))


def mx(v, s):
	return Vector((v[0] * s, v[1], v[2]))


def lerp(a, b, t):
	return a + (b - a) * t


# ------------------------------------------------------------------ joints (left side, +X; mirrored for the right)
# A 1.75 m man (Mark 2026-12-08: "the torso is too long", "1.75m is ideal", then of the average-proportioned body "you
# reused all the BAD proportions", 2026-12-09 of the 51% legs "a bit off still, can we shrink them", then "Go to 48%"): crotch at 48% of the
# height, the average of measured men (the artist's ideal figure is 50%), knee at 28%, chin at 87%, shoulder joint at 80%, shoulder joints 0.38 m apart (a heavy heroic build, Mark 2026-12-09).
# player_body_build.py places every vertex around these joints. The hip joint sits about 7 cm above the crotch,
# mid-buttock (a leg that swings from the waistband drags the whole pelvis with it).
HIPS = V(0, 0.0, 1.005)
SPINE1 = V(0, -0.005, 1.08)
SPINE2 = V(0, -0.01, 1.19)
CHEST = V(0, -0.01, 1.28)
CHEST_TOP = V(0, 0.0, 1.45)
NECK = V(0, 0.01, 1.49)
HEAD = V(0, -0.01, 1.57)
HEAD_TOP = V(0, -0.01, 1.78)
CLAV = V(0.025, 0.0, 1.43)
SHOULDER = V(0.190, 0.02, 1.40)
ELBOW = V(0.364, 0.042, 1.168)
WRIST = V(0.527, -0.027, 1.001)
HIP = V(0.088, 0.005, 0.907)
KNEE = V(0.106, -0.005, 0.498)
ANKLE = V(0.128, 0.035, 0.09)
BALL = V(0.133, -0.073, 0.025)
TOE = V(0.133, -0.145, 0.025)

FINGERS = {  # offset along the thumb-side axis at the knuckles, segment lengths, half thickness
	"index": (0.030, (0.040, 0.025, 0.020), 0.0095),
	"middle": (0.010, (0.044, 0.028, 0.022), 0.0100),
	"ring": (-0.010, (0.040, 0.026, 0.021), 0.0095),
	"pinky": (-0.029, (0.032, 0.020, 0.018), 0.0085),
}
THUMB = ((0.036, 0.030, 0.026), 0.0115)


def hand_frame(s):
	"""wrist, d (along the hand), t (toward the thumb), n (out of the palm, toward the body in the rest pose)."""
	w = mx(WRIST, s)
	d = (w - mx(ELBOW, s)).normalized()
	t = V(0, -1, 0)
	t = (t - d * t.dot(d)).normalized()
	n = d.cross(t)
	if n.x * s > 0:
		n = -n
	return w, d, t, n


def finger_chain(s, name):
	w, d, t, n = hand_frame(s)
	if name == "thumb":
		segs, r = THUMB
		base = w + d * 0.025 + t * 0.032 + n * 0.012
		direction = (d * 0.55 + t * 0.75 + n * 0.35).normalized()
	else:
		off, segs, r = FINGERS[name]
		base = w + d * 0.09 + t * off
		direction = (d + t * off * 1.5).normalized()
	pts = [base]
	for length in segs:
		pts.append(pts[-1] + direction * length)
	return pts, r, direction


def grip_point(s):
	w, d, t, n = hand_frame(s)
	return w + d * 0.065 + n * 0.030


# The right hand holds a hilt the way a sword is held, at a slant across the palm (2026-12-16): the blade leans
# this many degrees off square toward the fingers' side, so the weapon lines up with the forearm as far as a real grip
# lets it. Held square like a hammer, 48 of the 49 attack clips bent or turned the wrist past what an arm does (the frame
# by frame wrist check), the follow-throughs worst. The left grip stays square: it carries the bow (create_player_anims
# slants the left hand on a two-handed shaft by itself, nothing is glued to it there).
GRIP_SLANT = {"r": 35.0, "l": 0.0}     # the handle lies diagonally across the right palm (Mark 2026-12-16: "Diagonal")


def grip_dir(sn, s):
	"""The grip bone's +Y (the blade) at rest: the thumb's way, leaned toward the fingers by GRIP_SLANT."""
	w, d, t, n = hand_frame(s)
	a = math.radians(GRIP_SLANT[sn])
	return (t * math.cos(a) + d * math.sin(a)).normalized()


def bone_table():
	"""name -> (head, tail, parent, vector the bone's local Z is rolled toward, deform, collection)."""
	front = V(0, -1, 0)
	b = {}
	b["root"] = (V(0, 0, 0), V(0, 0.15, 0), None, V(0, 0, 1), True, "Controls")
	b["hips"] = (HIPS, SPINE1, "root", front, True, "Controls")
	b["spine_01"] = (SPINE1, SPINE2, "hips", front, True, "Body")
	b["spine_02"] = (SPINE2, CHEST, "spine_01", front, True, "Body")
	b["chest"] = (CHEST, CHEST_TOP, "spine_02", front, True, "Body")
	b["neck"] = (NECK, HEAD, "chest", front, True, "Body")
	b["head"] = (HEAD, HEAD_TOP, "neck", front, True, "Body")
	for sn, s in SIDES:
		w, d, t, n = hand_frame(s)
		sh, el = mx(SHOULDER, s), mx(ELBOW, s)
		b[f"clavicle_{sn}"] = (mx(CLAV, s), sh, "chest", front, True, "Body")
		b[f"upperarm_{sn}"] = (sh, el, f"clavicle_{sn}", front, True, "Mechanics")
		b[f"forearm_{sn}"] = (el, w, f"upperarm_{sn}", front, True, "Mechanics")
		b[f"forearm_twist_{sn}"] = (lerp(el, w, 0.5), w, f"forearm_{sn}", front, True, "Mechanics")
		b[f"hand_{sn}"] = (w, w + d * 0.085, f"forearm_{sn}", -n, True, "Mechanics")
		g = grip_point(s)
		b[f"grip_{sn}"] = (g, g + grip_dir(sn, s) * 0.05, f"hand_{sn}", d, True, "Mechanics")
		for fname in ("thumb", "index", "middle", "ring", "pinky"):
			pts, _, _ = finger_chain(s, fname)
			parent = f"hand_{sn}"
			for i in range(3):
				bn = f"{fname}_{i + 1:02d}_{sn}"
				b[bn] = (pts[i], pts[i + 1], parent, -n, True, "Fingers")
				parent = bn
		hp, kn, an = mx(HIP, s), mx(KNEE, s), mx(ANKLE, s)
		b[f"thigh_{sn}"] = (hp, kn, "hips", front, True, "Mechanics")
		b[f"shin_{sn}"] = (kn, an, f"thigh_{sn}", front, True, "Mechanics")
		b[f"hipfold_{sn}"] = (hp, lerp(hp, kn, 0.3), "hips", front, True, "Mechanics")      # turns half as far as the thigh
		b[f"kneefold_{sn}"] = (kn, lerp(kn, an, 0.3), f"thigh_{sn}", front, True, "Mechanics")       # half the shin's turn
		b[f"elbowfold_{sn}"] = (el, lerp(el, w, 0.3), f"upperarm_{sn}", front, True, "Mechanics")    # half the forearm's
		b[f"shoulderfold_{sn}"] = (sh, lerp(sh, el, 0.3), f"clavicle_{sn}", front, True, "Mechanics")   # half the upper arm's
		b[f"foot_{sn}"] = (an, mx(BALL, s), f"shin_{sn}", V(0, 0, 1), True, "Mechanics")
		b[f"toe_{sn}"] = (mx(BALL, s), mx(TOE, s), f"foot_{sn}", V(0, 0, 1), True, "Body")
		# controls
		b[f"ik_hand_{sn}"] = (w, w + d * 0.085, "root", -n, False, "Controls")
		b[f"pole_elbow_{sn}"] = (el + V(0.06 * s, 0.38, 0.0), el + V(0.06 * s, 0.46, 0.0), "root", V(0, 0, 1), False, "Controls")
		b[f"ik_foot_{sn}"] = (an, mx(BALL, s), "root", V(0, 0, 1), False, "Controls")
		b[f"pole_knee_{sn}"] = (kn + V(0, -0.45, 0), kn + V(0, -0.53, 0), "root", V(0, 0, 1), False, "Controls")
	return b


# ------------------------------------------------------------------ rig
def activate(obj):
	bpy.ops.object.select_all(action="DESELECT")
	obj.select_set(True)
	bpy.context.view_layer.objects.active = obj


def widget(name, kind):
	me = bpy.data.meshes.new(name)
	bm = bmesh.new()
	if kind == "cube":
		bmesh.ops.create_cube(bm, size=1.0)
		bmesh.ops.delete(bm, geom=bm.faces[:], context="FACES_ONLY")
	elif kind == "ring":
		bmesh.ops.create_circle(bm, segments=24, radius=0.5)
	else:
		bmesh.ops.create_icosphere(bm, subdivisions=1, radius=0.5)
		bmesh.ops.delete(bm, geom=bm.faces[:], context="FACES_ONLY")
	bm.to_mesh(me)
	bm.free()
	ob = bpy.data.objects.new(name, me)
	return ob


def build_rig():
	table = bone_table()
	data = bpy.data.armatures.new(RIG_NAME)
	rig = bpy.data.objects.new(RIG_NAME, data)
	bpy.context.scene.collection.objects.link(rig)
	activate(rig)
	bpy.ops.object.mode_set(mode="EDIT")
	for name, (head, tail, parent, rollv, deform, _) in table.items():
		eb = data.edit_bones.new(name)
		eb.head, eb.tail = head, tail
		eb.use_connect = False
		if parent:
			eb.parent = data.edit_bones[parent]
		eb.align_roll(rollv)
		eb.use_deform = deform
	bpy.ops.object.mode_set(mode="OBJECT")

	# collections
	colls = {}
	for cname in ("Controls", "Body", "Fingers", "Mechanics"):
		colls[cname] = data.collections.new(cname)
	for name, row in table.items():
		colls[row[5]].assign(data.bones[name])
	colls["Mechanics"].is_visible = False

	# widgets
	wcol = bpy.data.collections.new("rig_widgets")
	bpy.context.scene.collection.children.link(wcol)
	wd = {}
	for k in ("cube", "ring", "ball"):
		wd[k] = widget("wgt_" + k, k)
		wcol.objects.link(wd[k])
	wcol.hide_viewport = True
	wcol.hide_render = True

	pb = rig.pose.bones
	for b in pb:
		b.rotation_mode = "QUATERNION"

	def shape(name, kind, size, palette):
		b = pb[name]
		b.custom_shape = wd[kind]
		k = size / max(b.bone.length, 1e-4)
		b.custom_shape_scale_xyz = (k, k, k)
		b.use_custom_shape_bone_size = True
		b.color.palette = palette

	shape("root", "ring", 0.9, "THEME09")
	shape("hips", "ring", 0.55, "THEME09")
	pb["root"].custom_shape_rotation_euler = (math.radians(90), 0, 0)
	for n in ("spine_01", "spine_02", "chest", "neck", "head"):
		pb[n].color.palette = "THEME03"
	for sn, _ in SIDES:
		pal = "THEME01" if sn == "r" else "THEME04"
		shape(f"ik_hand_{sn}", "cube", 0.09, pal)
		shape(f"ik_foot_{sn}", "cube", 0.14, pal)
		shape(f"pole_elbow_{sn}", "ball", 0.05, pal)
		shape(f"pole_knee_{sn}", "ball", 0.05, pal)
		pb[f"clavicle_{sn}"].color.palette = pal
		pb[f"toe_{sn}"].color.palette = pal

	# constraints
	for sn, s in SIDES:
		for limb, tip, ik, pole in ((f"forearm_{sn}", f"hand_{sn}", f"ik_hand_{sn}", f"pole_elbow_{sn}"),
									(f"shin_{sn}", f"foot_{sn}", f"ik_foot_{sn}", f"pole_knee_{sn}")):
			c = pb[limb].constraints.new("IK")
			c.name = "IK"
			c.target = rig
			c.subtarget = ik
			c.chain_count = 2
			c.use_stretch = False
			c.pole_target = rig
			c.pole_subtarget = pole
			cr = pb[tip].constraints.new("COPY_ROTATION")
			cr.name = "Follow IK"
			cr.target = rig
			cr.subtarget = ik
		tw = pb[f"forearm_twist_{sn}"].constraints.new("COPY_ROTATION")
		tw.name = "Half twist"
		tw.target = rig
		tw.subtarget = f"hand_{sn}"
		tw.use_x, tw.use_y, tw.use_z = False, True, False
		tw.euler_order = "YXZ"
		tw.target_space = "LOCAL"
		tw.owner_space = "LOCAL"
		tw.influence = 0.5
		for fold, src in (("hipfold", "thigh"), ("kneefold", "shin"), ("elbowfold", "forearm"), ("shoulderfold", "upperarm")):
			hf = pb[f"{fold}_{sn}"].constraints.new("COPY_ROTATION")
			hf.name = "Half turn"
			hf.target = rig
			hf.subtarget = f"{src}_{sn}"
			hf.target_space = "LOCAL"
			hf.owner_space = "LOCAL"
			hf.influence = 0.5

	# pole angles: the angle at which the rest pose stays where it was authored
	for sn, s in SIDES:
		for limb, mid in ((f"forearm_{sn}", mx(ELBOW, s)), (f"shin_{sn}", mx(KNEE, s))):
			con = pb[limb].constraints["IK"]
			best = (9.0, 0.0)
			for coarse, span in ((10.0, 180.0), (1.0, 10.0), (0.1, 1.0)):
				centre = best[1]
				a = centre - span
				while a <= centre + span:
					con.pole_angle = math.radians(a)
					bpy.context.view_layer.update()
					err = (pb[limb].head - mid).length
					if err < best[0]:
						best = (err, a)
					a += coarse
			con.pole_angle = math.radians(best[1])
			bpy.context.view_layer.update()
			print(f"[player] pole {limb}: angle {best[1]:0.1f} deg, rest error {best[0] * 1000:0.2f} mm")
	return rig


# ------------------------------------------------------------------ mesh helpers
def ring(c, u, v, ru, rvp, rvn, n, p=1.0, phase=0.0):
	pts = []
	for i in range(n):
		th = 2 * math.pi * (i + phase) / n
		cu, sv = math.cos(th), math.sin(th)
		a = math.copysign(abs(cu) ** p, cu) * ru
		b = math.copysign(abs(sv) ** p, sv) * (rvp if sv > 0 else rvn)
		pts.append(c + u * a + v * b)
	return pts


def loft(bm, rings):
	vs = [[bm.verts.new(p) for p in r] for r in rings]
	n = len(vs[0])
	for a, b in zip(vs, vs[1:]):
		for i in range(n):
			j = (i + 1) % n
			bm.faces.new((a[i], a[j], b[j], b[i]))
	bm.faces.new(list(reversed(vs[0])))
	bm.faces.new(vs[-1])
	return vs


def to_object(bm, name):
	bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
	me = bpy.data.meshes.new(name)
	bm.to_mesh(me)
	bm.free()
	ob = bpy.data.objects.new(name, me)
	bpy.context.scene.collection.objects.link(ob)
	return ob


# which UV piece a bone's skin belongs to
UV_PARTS = {"head": ("head", "neck"), "torso": ("hips", "spine_01", "spine_02", "chest", "clavicle"),
	"upperarm": ("upperarm",), "forearm": ("forearm", "forearm_twist"), "hand": ("hand", "grip"),
	"thumb": ("thumb",), "index": ("index",), "middle": ("middle",), "ring": ("ring",), "pinky": ("pinky",),
	"thigh": ("thigh",), "shin": ("shin",), "foot": ("foot", "toe")}
# the pieces that are unrolled around a bone, and the bone
UV_TUBES = {"upperarm": "upperarm", "forearm": "forearm", "thigh": "thigh", "shin": "shin",
	"thumb": "thumb_01", "index": "index_01", "middle": "middle_01", "ring": "ring_01", "pinky": "pinky_01"}
UV_BOX = {"F": ((0, -1, 0), (1, 0, 0), (0, 0, 1)), "B": ((0, 1, 0), (-1, 0, 0), (0, 0, 1)),       # normal, image right, image up
	"S": ((1, 0, 0), (0, -1, 0), (0, 0, 1)), "U": ((0, 0, 1), (1, 0, 0), (0, 1, 0)), "D": ((0, 0, -1), (1, 0, 0), (0, -1, 0))}
UV_FRONT_BIAS = 1.35        # the head's front piece reaches this much further round, so the whole face is on one piece
UV_SMALL = 0.0012           # m2: a piece smaller than this joins its neighbour


def lay_uvs(ob):
	"""A new unwrap for the game's pixels (Mark 2026-12-08, with Valheim as the reference: every pixel a square that stands
	upright on the body, the two sides mirror images of each other).

	The body is cut into pieces by bone - head, torso, upper arm, forearm, hand, thigh, shin, foot. The head, torso and
	foot are seen flat from the front, back, side, top and bottom; a hand from its back and its palm; an arm or leg
	segment and each finger is unrolled around its bone, with the seam on the inside. In every piece the image's up is the body's up (or
	the limb's own length), at TEXEL_DENSITY px/m. Only the left half is laid out; the right half gets the mirror image,
	and every piece is placed on whole pixels, so a pixel on one side has its twin in the same place on the other.
	"""
	me = ob.data
	table = bone_table()
	gname = {g.index: g.name for g in ob.vertex_groups}
	part_of = {}
	for part, bones in UV_PARTS.items():
		for b in bones:
			part_of[b] = part

	def bone_part(n):
		base = n[:-2] if n.endswith(("_l", "_r")) else n
		return part_of.get(base) or part_of.get(base.rstrip("0123456789").rstrip("_"))

	co = [v.co.copy() for v in me.vertices]
	vpart = []
	for v in me.vertices:
		w = {}
		for g in v.groups:
			p = bone_part(gname[g.group])
			if p:
				w[p] = w.get(p, 0.0) + g.weight
		vpart.append(w)
	polys = me.polygons
	left = [p.index for p in polys if sum(co[v].x for v in p.vertices) > 0.0]
	normal = {i: polys[i].normal.copy() for i in left}
	area = {i: polys[i].area for i in left}

	# ---- which piece each left triangle is on
	hand = hand_frame(1.0)
	label = {}
	for i in left:
		w = {}
		for v in polys[i].vertices:
			for p, x in vpart[v].items():
				w[p] = w.get(p, 0.0) + x
		part = max(sorted(w), key=lambda p: w[p])
		n = normal[i]
		if part in UV_TUBES:
			# a face that looks along the bone (the cap that closes a piece's end) cannot be unrolled around it: it is laid
			# flat, seen along the bone
			bone = table[UV_TUBES[part] + "_l"]
			along = n.dot((bone[1] - bone[0]).normalized())
			way = "T" if abs(along) < 0.7 else ("E0" if along < 0.0 else "E1")
		elif part == "hand":
			way = "P" if n.dot(hand[3]) > 0.0 else "K"          # palm, knuckles
		else:
			score = {k: n.dot(Vector(d[0])) * (UV_FRONT_BIAS if part == "head" and k == "F" else 1.0) for k, d in UV_BOX.items()}
			way = max(sorted(score), key=lambda k: score[k])
		label[i] = (part, way)
	edge_faces = {}
	for i in left:
		for k in polys[i].edge_keys:
			edge_faces.setdefault(k, []).append(i)
	near = {i: [] for i in left}                              # neighbours across an edge, with the edge's length
	for (a, b), fs in edge_faces.items():
		if len(fs) == 2:
			d = (co[a] - co[b]).length
			near[fs[0]].append((fs[1], d))
			near[fs[1]].append((fs[0], d))
	for _ in range(2):                                        # a triangle between two of another piece joins them
		new = {}
		for i in left:
			same = [label[j] for j, _ in near[i] if label[j][0] == label[i][0]]
			for cand in set(same):
				if cand != label[i] and same.count(cand) >= 2:
					new[i] = cand
		label.update(new)
	for _ in range(8):                                        # scraps join the neighbour they share the most edge with
		seen, changed = set(), False
		for i in left:
			if i in seen:
				continue
			comp, stack = [], [i]
			seen.add(i)
			while stack:
				f = stack.pop()
				comp.append(f)
				for j, _ in near[f]:
					if j not in seen and label[j] == label[i]:
						seen.add(j)
						stack.append(j)
			if sum(area[f] for f in comp) >= UV_SMALL:
				continue
			inside = set(comp)
			border = {}
			for f in comp:
				for j, d in near[f]:
					if j not in inside:
						border[label[j]] = border.get(label[j], 0.0) + d
			if border:
				to = max(sorted(border), key=lambda k: border[k])
				for f in comp:
					label[f] = to
				changed = True
		if not changed:
			break
	# the eye's grid of faces is a piece of its own: its shape leans (EYE_QUAD) while its pixels stand straight, and laid
	# inside the face piece it folded the faces around it over its pixels (jagged eyes, 2026-12-10)
	# (found by where they are: the vertex numbers sink_eyes noted do not survive to here)
	quad = [Vector(c) for c in EYE_QUAD]
	turn = 1.0 if sum(quad[k].x * quad[(k + 1) % 4].y - quad[(k + 1) % 4].x * quad[k].y for k in range(4)) > 0.0 else -1.0

	def in_eye(c):
		if c.y > FACE_BOX[2]:
			return False
		q = Vector((c.x - EYE_RECT[0], c.z - EYE_RECT[1]))
		for k in range(4):
			e = quad[(k + 1) % 4] - quad[k]
			if turn * (e.x * (q.y - quad[k].y) - e.y * (q.x - quad[k].x)) / e.length < -(EYE_SLOPE * 1.5 + 0.0003):       # with the slope around it
				return False
		return True
	eye_faces = 0
	for i in left:
		if all(in_eye(co[v]) for v in polys[i].vertices):
			label[i] = ("eye", "F")
			eye_faces += 1
	# the nose too: unrolled it is wider than the room it has in the face seen from the front, and laid in the face piece
	# its faces lay over the cheek's pixels (blotchy nose, 2026-12-10). With the slimmer nose of the same day only the faces
	# right at its ridge fall in here
	def in_nose(c):
		# the nose's faces reach one column of vertices past its ridge, and down to the ring under its tip
		if not player_body_build.NOSE_TIP_Z - 0.015 < c.z < 1.675 or c.y > FACE_BOX[2]:
			return False
		return c.x <= (0.0215 if c.z < player_body_build.NOSE_TIP_Z + 0.035 else 0.0125)
	nose_faces = 0
	for i in left:
		if label[i][0] == "head" and all(in_nose(co[v]) for v in polys[i].vertices):
			label[i] = ("nose", "F")
			nose_faces += 1
	print(f"[player] nose piece: {nose_faces} triangles")
	print(f"[player] eye piece: {eye_faces} triangles for {2 * (len(EYE_PIXELS) + 2) * (len(EYE_PIXELS[0]) + 2)}")

	# ---- where each left triangle's corners are in its piece, in metres
	def tube(part):
		head, tail = table[UV_TUBES[part] + "_l"][0], table[UV_TUBES[part] + "_l"][1]
		a = (tail - head).normalized()
		inner = Vector((-1.0, 0.0, 0.0))
		out = -(inner - a * inner.dot(a)).normalized()
		return head, a, out, a.cross(out)

	raw = {}                                                  # loop index -> (u, v)
	by_label = {}
	for i in left:
		by_label.setdefault(label[i], []).append(i)
	for (part, way), faces in by_label.items():
		if way == "T":
			head, a, e1, e2 = tube(part)

			def polar(p):
				q = p - head
				along = q.dot(a)
				q = q - a * along
				return along, math.atan2(q.dot(e2), q.dot(e1)), q.length
			verts = sorted({v for f in faces for v in polys[f].vertices})
			pol = {v: polar(co[v]) for v in verts}
			al = np.array([pol[v][0] for v in verts])
			edges = np.linspace(al.min(), al.max() + 1e-9, 9)
			mid, rad = [], []
			for lo, hi in zip(edges[:-1], edges[1:]):
				r = [pol[v][2] for v in verts if lo <= pol[v][0] < hi]
				if r:
					mid.append(0.5 * (lo + hi))
					rad.append(sum(r) / len(r))
			for f in faces:
				c = sum((co[v] for v in polys[f].vertices), Vector()) / 3.0
				turn0 = polar(c)[1]
				for li, v in zip(polys[f].loop_indices, polys[f].vertices):
					along, turn, _ = pol[v]
					turn = turn0 + (turn - turn0 + math.pi) % (2.0 * math.pi) - math.pi          # the seam is opposite turn 0
					raw[li] = (turn * float(np.interp(along, mid, rad)), along)
		else:
			if way in ("P", "K"):
				w, d, t, n = hand
				right, up = (t if way == "K" else -t), d
			elif way in ("E0", "E1"):
				_, _, right, up = tube(part)
			else:
				right, up = Vector(UV_BOX[way][1]), Vector(UV_BOX[way][2])
			for f in faces:
				for li, v in zip(polys[f].loop_indices, polys[f].vertices):
					raw[li] = (co[v].dot(right), co[v].dot(up))
		# the piece as a whole carries TEXEL_DENSITY: a surface seen at a slant is drawn a little larger
		a3 = sum(area[f] for f in faces)
		a2 = 0.0
		for f in faces:
			p = [raw[li] for li in polys[f].loop_indices]
			a2 += abs((p[1][0] - p[0][0]) * (p[2][1] - p[0][1]) - (p[1][1] - p[0][1]) * (p[2][0] - p[0][0])) / 2.0
		k = math.sqrt(a3 / max(a2, 1e-12)) * TEXEL_DENSITY
		for f in faces:
			for li in polys[f].loop_indices:
				raw[li] = (raw[li][0] * k, raw[li][1] * k)        # now in pixels

	# ---- every face edge on a pixel edge (Mark 2026-12-09: "the edge of a face is the edge of a pixel", "the WHOLE
	# requirement"). The corners that an upright edge joins share one column of the image, the corners a level edge joins
	# share one row, each on a whole pixel; the cuts that make two triangles of a four-sided face are not edges. A pixel is
	# then a square stretched to its face: wider where the body is wider.
	# two triangles that share the longest edge of both are one four-sided face, and that edge is its cut
	longest = {}
	for i in left:
		vs = list(polys[i].vertices)
		longest[i] = max((frozenset((vs[a_], vs[(a_ + 1) % 3])) for a_ in range(3)), key=lambda e: (co[min(e)] - co[max(e)]).length)
	cuts, square = set(), set()                                # only the edges of a four-sided face draw a line
	for i in left:
		for j, _ in near[i]:
			if longest[j] == longest[i]:
				cuts.add(longest[i])
				vs = list(polys[i].vertices)
				square.update(frozenset((vs[a_], vs[(a_ + 1) % 3])) for a_ in range(3))
	square -= cuts
	def snap(faces, lab, angle, free=()):
		"""One piece laid on whole pixels: {loop: (u, v)}, the length of its edges, the length that lies on a pixel edge,
		and how many triangles are left without a pixel. angle = how far from level / upright an edge may run and still
		be laid exactly level / upright; None = every corner just goes to the nearest pixel corner."""
		key = {li: (v, round(raw[li][0], 2), round(raw[li][1], 2)) for i in faces for li, v in zip(polys[i].loop_indices, polys[i].vertices)}
		parent = {"u": {}, "v": {}}

		def find(ax, k):
			p = parent[ax]
			p.setdefault(k, k)
			while p[k] != k:
				p[k] = p[p[k]]
				k = p[k]
			return k
		slope = math.tan(math.radians(angle or 0.0))
		level, upright, uv_edges = [], [], []
		for i in faces:
			lis, vs = list(polys[i].loop_indices), list(polys[i].vertices)
			for a_ in range(3):
				b_ = (a_ + 1) % 3
				ka, kb = key[lis[a_]], key[lis[b_]]
				find("u", ka), find("u", kb), find("v", ka), find("v", kb)
				e = frozenset((vs[a_], vs[b_]))
				if e in cuts:
					continue
				d = (co[vs[a_]] - co[vs[b_]]).length
				uv_edges.append((ka, kb, d))
				if angle is None or e not in square or vs[a_] in free or vs[b_] in free:
					continue
				du, dv = kb[1] - ka[1], kb[2] - ka[2]
				eye = lab[0] == "eye"                                       # the eye's own faces lie on the lines however they lean
				if abs(du) <= slope * abs(dv) or (eye and abs(du) < abs(dv)):
					parent["u"][find("u", ka)] = find("u", kb)
					upright.append(((ka, kb) if dv > 0 else (kb, ka)) + (d,))
				elif abs(dv) <= slope * abs(du) or eye:
					parent["v"][find("v", ka)] = find("v", kb)
					level.append(((ka, kb) if du > 0 else (kb, ka)) + (d,))
		at_px = {}
		for ax, col, apart in (("u", 1, level), ("v", 2, upright)):
			groups = {}
			for k in parent[ax]:
				groups.setdefault(find(ax, k), []).append(k[col])
			mean = {r: sum(g) / len(g) for r, g in groups.items()}
			# two lines a face lies between are as many whole pixels apart as that face is wide on the body (never less
			# than one): a piece seen from the front is unrolled this way, so a face on the turn keeps its pixels
			gap = {}
			for ka, kb, d in apart:
				ra, rb = find(ax, ka), find(ax, kb)
				if ra != rb:
					gap.setdefault((ra, rb), []).append(d)
			links = {}
			for (ra, rb), ds in gap.items():
				g = max(1.0, float(round(sum(ds) / len(ds) * TEXEL_DENSITY)))
				links.setdefault(ra, []).append((rb, g))
				links.setdefault(rb, []).append((ra, -g))
			loose = {}                                         # corners no such edge reaches hang on by any edge
			for ka, kb, _ in uv_edges:
				ra, rb = find(ax, ka), find(ax, kb)
				if ra != rb:
					d = kb[col] - ka[col]
					loose.setdefault(ra, []).append((rb, d))
					loose.setdefault(rb, []).append((ra, -d))
			val = {}
			order_ = sorted(groups, key=lambda r: mean[r])
			# the lines, walked from face to face. A piece can hold several sets of lines that no four-sided face joins
			# (the eye's grid in the face): the largest is laid first and each further set is hung on the lines already
			# laid, by the edges that do join them, so the sets never lie over each other
			sets, seen = [], set()
			for root in order_:
				if root in seen or root not in links:
					continue
				rel, queue = {root: 0.0}, [root]
				seen.add(root)
				while queue:
					r = queue.pop(0)
					for o, g in links[r]:
						if o not in rel:
							rel[o] = rel[r] + g
							seen.add(o)
							queue.append(o)
				sets.append(rel)
			sets.sort(key=lambda rel: -len(rel))
			todo_sets = list(sets)
			while todo_sets:
				best = None
				for rel in todo_sets:
					w = [val[o] - g - rel[r] for r in rel for o, g in loose.get(r, ()) if o in val]
					if w and (best is None or len(w) > len(best[1])):
						best = (rel, w)
				if best is None:
					rel = todo_sets[0]
					shift = float(round(sum(mean[r] - rel[r] for r in rel) / len(rel)))
				else:
					rel = best[0]
					shift = float(round(sum(best[1]) / len(best[1])))
				for r, x in rel.items():
					val[r] = x + shift
				todo_sets.remove(rel)
			# then the loose corners: each where its neighbours put it, all of them weighed alike, so the faces between
			# the lines keep the shape they had
			todo = [r for r in order_ if r not in val]
			while todo:
				ready = [(r, [val[o] - g for o, g in loose.get(r, ()) if o in val]) for r in todo]
				ready = [(r, w) for r, w in ready if w]
				if not ready:
					break
				for r, w in ready:
					val[r] = sum(w) / len(w)
				todo = [r for r in todo if r not in val]
			for r in order_:
				val.setdefault(r, mean[r])
			free_lines = [r for r in order_ if r not in links]
			for _ in range(6):
				for r in free_lines:
					w = [val[o] - g for o, g in loose.get(r, ())]
					if w:
						val[r] = sum(w) / len(w)
			for r in free_lines:
				val[r] = float(round(val[r]))
			at_px[ax] = val
		new = {li: (at_px["u"][find("u", k)], at_px["v"][find("v", k)]) for li, k in key.items()}
		total = sum(d for _, _, d in uv_edges)
		on = sum(d for ka, kb, d in uv_edges if find("u", ka) == find("u", kb) or find("v", ka) == find("v", kb))
		flat = folded = 0
		bad = set()
		area2 = lambda q: (q[1][0] - q[0][0]) * (q[2][1] - q[0][1]) - (q[1][1] - q[0][1]) * (q[2][0] - q[0][0])
		for i in faces:
			a_new, a_old = area2([new[li] for li in polys[i].loop_indices]), area2([raw[li] for li in polys[i].loop_indices])
			if abs(a_new) < 0.25:
				flat += 1
				if abs(a_old) >= 1.0:
					bad.update(polys[i].vertices)              # it was big enough for a pixel and lost it
			elif a_new * a_old < 0.0:
				folded += 1                                    # turned over: it would lie on top of its neighbour's pixels
				bad.update(polys[i].vertices)
		return new, total, on, flat, folded, bad

	total = on = flat = 0.0
	loose_pieces = []
	for lab, faces in sorted(by_label.items()):
		tried = []
		for angle in (UV_AXIS, 22.0, 12.0, None):              # a piece whose faces run askew is laid less strictly
			# where the lines fold a face over or squeeze it out, its corners are let off the lines and laid by their
			# neighbours; the rest of the piece keeps its lines
			free = set()
			for _ in range(8):
				new, t_, o_, f_, x_, bad = snap(faces, lab, angle, free)
				if lab[0] == "eye":
					bad.clear()
				if not bad - free or angle is None:
					break
				free |= bad
			tried.append((angle, f_, x_, len(free)))
			if (x_ == 0 and f_ <= max(1, len(faces) // 20)) or angle is None:
				break
		print("[player]   piece", lab, len(faces), "triangles; (degrees, without a pixel, turned over, corners let off the lines):", tried)
		if angle != UV_AXIS:
			loose_pieces.append((lab, angle, f"{100.0 * o_ / max(t_, 1e-9):0.0f}%", f_, len(faces)))
		raw.update(new)
		total, on, flat = total + t_, on + o_, flat + f_
	print(f"[player] face edges on pixel edges: {100.0 * on / total:0.1f} % of their length; {int(flat)} of {len(left)} triangles have no "
		f"pixel of their own; pieces laid less strictly (piece, degrees, share on pixel edges, triangles without a pixel, triangles): {loose_pieces}")

	# ---- the right half: the mirror image, piece for piece
	at = {(round(c.x, 6), round(c.y, 6), round(c.z, 6)): i for i, c in enumerate(co)}
	twin_v = {i: at[(round(-c.x, 6), round(c.y, 6), round(c.z, 6))] for i, c in enumerate(co)}
	by_verts = {frozenset(p.vertices): p.index for p in polys}
	flip = lambda lab: (lab[0], lab[1]) if lab[1] != "S" and lab[0] in ("head", "torso") else (lab[0] + "_r", lab[1])
	labels = dict(label)
	for i in left:
		j = by_verts[frozenset(twin_v[v] for v in polys[i].vertices)]
		labels[j] = flip(label[i])
		where = {v: li for li, v in zip(polys[j].loop_indices, polys[j].vertices)}
		for li, v in zip(polys[i].loop_indices, polys[i].vertices):
			raw[where[twin_v[v]]] = (-raw[li][0], raw[li][1])
	if len(labels) != len(polys):
		raise RuntimeError("a triangle has no mirror twin")

	# ---- packed: each piece keeps its shape and its direction, and moves by whole pixels only
	order = {lab: n for n, lab in enumerate(sorted(set(labels.values())))}
	data = me.uv_layers.active.data
	for p in polys:
		for li in p.loop_indices:
			data[li].uv = (raw[li][0] / TEX + 4.0 * order[labels[p.index]], raw[li][1] / TEX)
	activate(ob)
	bpy.ops.object.mode_set(mode="EDIT")
	bpy.ops.mesh.select_all(action="SELECT")
	try:
		bpy.ops.uv.select_all(action="SELECT")
	except RuntimeError:
		pass
	bpy.ops.uv.pack_islands(rotate=False, scale=False, margin_method="ADD", margin=UV_GUTTER / TEX, shape_method="CONCAVE")
	bpy.ops.object.mode_set(mode="OBJECT")
	data = me.uv_layers.active.data
	for p in polys:
		lis = list(p.loop_indices)
		move = [np.array(data[li].uv[:]) * TEX - np.array(raw[li]) for li in lis]
		if max(np.abs(m - move[0]).max() for m in move) > 0.01:
			raise RuntimeError("the packer turned or scaled a piece")
		step = np.round(move[0])
		for li in lis:
			data[li].uv = ((np.array(raw[li]) + step) / TEX).tolist()
	uv = np.array([d.uv[:] for d in data])
	lo, hi = uv.min(0), uv.max(0)
	if lo.min() < 0.0 or hi.max() > 1.0:
		raise RuntimeError(f"the pieces do not fit a {TEX} px image at {TEXEL_DENSITY:g} px/m with a {UV_GUTTER} px gap: {lo} .. {hi}")
	print(f"[player] {len(order)} UV pieces, packed with a {UV_GUTTER} px gap: the layout spans {hi[0] * TEX:0.0f} x {hi[1] * TEX:0.0f} of {TEX} px")


def in_face(co):
	x, y, z = player_body_build.head_ungrown(*co)         # the boxes are written for the head as first built
	return FACE_BOX[0] < z < FACE_BOX[1] and y < FACE_BOX[2]


def eye_point(u, v):
	"""A point of the eye's shape: u from the nose (0) to the outer side (1), v from the bottom (0) to the top (1)."""
	ti, to, bo, bi = (Vector(c) for c in EYE_QUAD)
	return (bi.lerp(bo, u)).lerp(ti.lerp(to, u), v)


def draw_eyes(canvas, ys, xs, P):
	"""EYE_PIXELS painted where the eyeball's faces are: P is where each pixel (ys, xs) sits on the left half of the body.
	sink_eyes made one face per letter and lay_uvs put each face on one pixel, so a letter fills its pixel exactly."""
	xc, zc = EYE_RECT
	rows, cols = len(EYE_PIXELS), len(EYE_PIXELS[0])
	cells = []
	for r in range(rows):
		for c in range(cols):
			q = [eye_point(c / cols, 1.0 - r / rows), eye_point((c + 1) / cols, 1.0 - r / rows),
				eye_point((c + 1) / cols, 1.0 - (r + 1) / rows), eye_point(c / cols, 1.0 - (r + 1) / rows)]
			cells.append((q, EYE_COLOURS[EYE_PIXELS[r][c]]))
	reach = max(max(abs(c[0]), abs(c[1])) for c in EYE_QUAD)
	n = 0
	for y, x, p in zip(ys, xs, P):
		a, b = p[0] - xc, p[2] - zc
		if abs(a) > reach or abs(b) > reach or p[1] > FACE_BOX[2]:
			continue
		for q, colour in cells:
			side = [(q[(k + 1) % 4][0] - q[k][0]) * (b - q[k][1]) - (q[(k + 1) % 4][1] - q[k][1]) * (a - q[k][0]) for k in range(4)]
			if all(w <= 0.0 for w in side) or all(w >= 0.0 for w in side):
				canvas[y, x] = colour
				n += 1
				break
	print(f"[player] eyes drawn: {n} pixels for {2 * rows * cols} letters")


def sink_eyes(ob):
	"""Each letter of EYE_PIXELS becomes a four-sided face of its own, a little behind the skin (Mark 2026-12-09: "the 10
	pixels we'll use for the eyeball texture should be modeled ... a square thats stretched"; a 5 mm box with walls was
	"sunken in far too much. It should like quickly slope in from the cheekbones and change to being the eyeball").
	The faces of the head the eye lies on are taken out and a grid is put in: one face per letter, a ring of faces
	EYE_SLOPE wide around them (the slope down to the eyeball, which sits EYE_SUNK back with its middle EYE_BULGE
	forward), and triangles from that ring out to the edge of the hole. (Cutting the eye's lines through the head's own
	faces left slivers thinner than a pixel, which no pixel can lie on.)
	Runs before lay_uvs; the right eye is made as the exact mirror image, lay_uvs needs every triangle's twin."""
	from mathutils.geometry import delaunay_2d_cdt
	me = ob.data
	bm = bmesh.new()
	bm.from_mesh(me)
	bm.verts.ensure_lookup_table()
	gx, _, gz = player_body_build.head_grown(EYE[0], -0.09, EYE[1])
	rows, cols = len(EYE_PIXELS), len(EYE_PIXELS[0])
	px = 1.0 / TEXEL_DENSITY
	m = EYE_SLOPE
	hw = 0.5 * (max(c[0] for c in EYE_QUAD) - min(c[0] for c in EYE_QUAD))
	EYE_RECT[:] = [gx, gz]
	nx, nz = cols + 3, rows + 3
	flat = {}                                                  # the grid seen from the front: (x, z), the outer ring last
	for i in range(1, nx - 1):
		for j in range(1, nz - 1):
			q = eye_point((i - 1) / cols, (j - 1) / rows)
			flat[i, j] = (gx + q.x, gz + q.y)
	for i in range(nx):
		for j in range(nz):
			if (i, j) not in flat:
				ci, cj = min(max(i, 1), nx - 2), min(max(j, 1), nz - 2)
				flat[i, j] = (flat[ci, cj][0] + m * (i - ci), flat[ci, cj][1] + m * (j - cj))
	x0, x1 = min(p[0] for p in flat.values()), max(p[0] for p in flat.values())
	z0, z1 = min(p[1] for p in flat.values()), max(p[1] for p in flat.values())
	pad = 0.5 * px
	tree = BVHTree.FromBMesh(bm)
	skin = {}
	for (i, j), (x, z) in flat.items():
		loc, _, _, _ = tree.ray_cast(Vector((x, -1.0, z)), Vector((0.0, 1.0, 0.0)))
		if loc is None:
			raise RuntimeError("no face under the eye")
		y = loc.y
		if 0 < i < nx - 1 and 0 < j < nz - 1:
			t = min(1.0, abs(x - gx) / hw)
			y += EYE_SUNK - EYE_BULGE * (1.0 - t * t)
		skin[i, j] = Vector((x, y, z))
	# the eyeball stands upright (Mark 2026-12-10: "they shouldnt be tilted backward they should be like perpendicular
	# with the ground"): the top and bottom of each of its columns are the same distance into the head
	for i in range(1, nx - 1):
		deep = max(skin[i, j].y for j in range(1, nz - 1))
		for j in range(1, nz - 1):
			skin[i, j].y = deep

	# the left faces under the eye, each with the other half of its four-sided face
	def under(f):
		return (all(v.co.x > -1e-6 and v.co.y < FACE_BOX[2] for v in f.verts)
				and min(v.co.x for v in f.verts) < x1 + pad and max(v.co.x for v in f.verts) > x0 - pad
				and min(v.co.z for v in f.verts) < z1 + pad and max(v.co.z for v in f.verts) > z0 - pad)
	longest = lambda f: max(f.edges, key=lambda e: e.calc_length())
	out = {f for f in bm.faces if under(f)}
	for f in list(out):
		e = longest(f)
		for g in e.link_faces:
			if g is not f and longest(g) is e and all(v.co.x > -1e-6 for v in g.verts):
				out.add(g)
	border = [e for f in out for e in f.edges if sum(1 for g in e.link_faces if g in out) == 1]
	example = next(g for e in border for g in e.link_faces if g not in out)
	ring = sorted({v for e in border for v in e.verts}, key=lambda v: v.index)
	at = {(round(v.co.x, 6), round(v.co.y, 6), round(v.co.z, 6)): v for v in bm.verts}
	twin = lambda v: at[(round(-v.co.x, 6), round(v.co.y, 6), round(v.co.z, 6))]
	ring_r = [twin(v) for v in ring]
	border_ix = [(ring.index(e.verts[0]), ring.index(e.verts[1])) for e in border]
	out_r = []
	for f in out:
		vs = {twin(v) for v in f.verts}
		out_r += [g for g in next(iter(vs)).link_faces if set(g.verts) == vs]
	if len(out_r) != len(out):
		raise RuntimeError("the faces under the right eye are not the mirror image of the left's")
	bmesh.ops.delete(bm, geom=list(out) + out_r, context="FACES")

	# the hole's edge and the grid's edge, filled with triangles between them (seen from the front)
	rim = [(i, j) for i in range(nx) for j in range(nz) if i in (0, nx - 1) or j in (0, nz - 1)]
	pts = [Vector((v.co.x, v.co.z)) for v in ring] + [Vector((skin[k].x, skin[k].z)) for k in rim]
	n0 = len(ring)
	rim_ix = {k: n0 + n for n, k in enumerate(rim)}
	edges = list(border_ix)
	for i in range(nx - 1):
		edges += [(rim_ix[i, 0], rim_ix[i + 1, 0]), (rim_ix[i, nz - 1], rim_ix[i + 1, nz - 1])]
	for j in range(nz - 1):
		edges += [(rim_ix[0, j], rim_ix[0, j + 1]), (rim_ix[nx - 1, j], rim_ix[nx - 1, j + 1])]
	res = delaunay_2d_cdt(pts, edges, [], 1, 1e-7)
	if len(res[0]) != len(pts):
		raise RuntimeError("the eye's grid crosses the edge of the hole made for it")
	stitch = []
	for f in res[2]:
		if min(f) < n0:                                        # a triangle between three corners of the grid's rim lies in the grid
			stitch.append(tuple(f))
	first = len(bm.verts)
	for side in (1.0, -1.0):
		grid = {k: bm.verts.new((p.x * side, p.y, p.z), ring[0]) for k, p in skin.items()}
		outer = ring if side > 0 else ring_r
		tris = [[outer[i] if i < n0 else grid[rim[i - n0]] for i in f] for f in stitch]
		for i in range(nx - 1):                                # the grid: every cell cut the same way
			for j in range(nz - 1):
				a, b, c, d = grid[i, j], grid[i + 1, j], grid[i + 1, j + 1], grid[i, j + 1]
				tris += [[a, b, c], [a, c, d]]
		for t in tris:
			n = (t[1].co - t[0].co).cross(t[2].co - t[0].co)
			if n.length < 1e-14:
				continue
			if n.y > 0.0:
				t = [t[0], t[2], t[1]]
			bm.faces.new(t, example)
	EYE_VERTS.clear()
	EYE_VERTS.update(range(first, len(bm.verts)))
	bm.to_mesh(me)
	bm.free()
	me.update()
	print(f"[player] eyeballs: {cols} x {rows} faces each, {2000 * hw:.1f} mm wide; {len(out)} head triangles replaced a side, "
		f"{len(stitch)} between the grid and the hole; {len(me.polygons)} triangles")


def in_face(co):
	x, y, z = player_body_build.head_ungrown(*co)         # the boxes are written for the head as first built
	return FACE_BOX[0] < z < FACE_BOX[1] and y < FACE_BOX[2]


# ------------------------------------------------------------------ skinning
def attach(ob, rig):
	ob.parent = rig
	ob.matrix_parent_inverse = rig.matrix_world.inverted()
	if not any(m.type == "ARMATURE" for m in ob.modifiers):
		m = ob.modifiers.new("Armature", "ARMATURE")
		m.object = rig


# ------------------------------------------------------------------ engine files
def write_vmat(name):
	with open(os.path.join(MODEL_DIR, name + ".vmat"), "w", newline="\n") as f:
		f.write(f"""// The project's own player body (Blender/scripts/create_player_model.py): {TEX} px at {TEXEL_DENSITY:g} px/m, flat normals baked per four-sided face,
// lit once per texture pixel (Mark 2026-12-09: "pixels to be all one color").
Layer0
{{
	shader "shaders/pixel_lit.shader"

	PixelRoughness "0.900"
	PixelFlatShading "0.000"
	PixelTexelLighting "1.000"
	TextureColor "{MODEL_REL}/{name}.png"
}}
""")


def read_clips():
	import json
	if not os.path.exists(CLIPS_JSON):
		return []
	with open(CLIPS_JSON) as f:
		return json.load(f)["clips"]


def upper_weights():
	"""The spine eases in (so a swing does not snap at the waist); the chest and everything on it is fully upper body.
	The graph blends these in model space (create_player_anims.py, the upper body mask), so the waist carries the turn
	between walking hips and the weapon set's chest."""
	table = bone_table()
	ease = {"spine_01": 0.5, "spine_02": 0.85}
	out = ""
	for name, row in table.items():
		if not row[4]:
			continue
		chain, n = [], name
		while n:
			chain.append(n)
			n = table[n][2]
		w = ease.get(name, 1.0 if "chest" in chain else 0.0)
		if w > 0.0:
			out += f"""							{{
								bone = "{name}"
								weight = {w}
							}},
"""
	return out


def write_vmdl(graph=""):
	_write_vmdl(NAME, graph)


def _write_vmdl(NAME, graph):
	lods = len(LOD_RATIOS)
	names = [f"{NAME}_lod{i}" for i in range(lods)]
	meshes = ""
	for i, n in enumerate(names):
		others = ", ".join(f'"{o}"' for o in names if o != n)
		meshes += f"""					{{
						_class = "RenderMeshFile"
						name = "{n}"
						filename = "{MODEL_REL}/{NAME}.fbx"
						import_translation = [ 0.0, 0.0, 0.0 ]
						import_rotation = [ 0.0, 0.0, 0.0 ]
						import_scale = 1.0
						align_origin_x_type = "None"
						align_origin_y_type = "None"
						align_origin_z_type = "None"
						parent_bone = ""
						import_filter =
						{{
							exclude_by_default = false
							exception_list = [ {others} ]
						}}
					}},
"""
	groups = ""
	for i, n in enumerate(names):
		groups += f"""					{{
						_class = "LODGroup"
						switch_threshold = {i * 400.0:0.1f}
						meshes = [ "{n}" ]
					}},
"""
	anims = ""
	for c in read_clips():
		anims += f"""					{{
						_class = "AnimFile"
						name = "{c['name']}"
						activity_name = ""
						activity_weight = 1
						weight_list_name = ""
						fade_in_time = {c.get('fade', 0.2)}
						fade_out_time = {c.get('fade', 0.2)}
						looping = {'true' if c.get('loop') else 'false'}
						delta = false
						worldSpace = false
						hidden = false
						anim_markup_ordered = false
						disable_compression = false
						disable_interpolation = false
						enable_scale = false
						source_filename = "{MODEL_REL}/animations/player@{c['name']}.fbx"
						start_frame = -1
						end_frame = -1
						framerate = -1.0
						take = 0
						reverse = false
					}},
"""
	anim_block = f"""			{{
				_class = "AnimationList"
				children =
				[
{anims}				]
				default_root_bone_name = ""
			}},
""" if anims else ""
	text = f"""<!-- kv3 encoding:text:version{{e21c7f3c-8a33-41c5-9977-a76d3a32aa0d}} format:modeldoc30:version{{8c2d7a91-9c42-4bf0-883a-5a3b1762d4f1}} -->
{{
	rootNode =
	{{
		_class = "RootNode"
		children =
		[
			{{
				_class = "ModelModifierList"
				children =
				[
					{{
						_class = "ModelModifier_ScaleAndMirror"
						note = "Blender metres export as 100 u/m; 0.4 gives the project's 40 u/m for mesh and clips (1.75 m = 70 u)."
						scale = 0.4
						mirror_x = false
						mirror_y = false
						mirror_z = false
						flip_bone_forward = false
						swap_left_and_right_bones = false
					}},
				]
			}},
			{{
				_class = "MaterialGroupList"
				children =
				[
					{{
						_class = "DefaultMaterialGroup"
						remaps =
						[
							{{
								from = "{NAME}.vmat"
								to = "{MODEL_REL}/{NAME}.vmat"
							}},
						]
						use_global_default = false
						global_default_material = "{MODEL_REL}/{NAME}.vmat"
					}},
				]
			}},
			{{
				_class = "BoneMarkupList"
				bone_cull_type = "None"
			}},
			{{
				_class = "WeightListList"
				children =
				[
					{{
						_class = "WeightList"
						name = "upper_body"
						default_weight = 0.0
						weights =
						[
{upper_weights()}						]
						master_morph_weight = -1.0
						morph_weights = [  ]
					}},
				]
			}},
			{{
				_class = "RenderMeshList"
				children =
				[
{meshes}				]
			}},
			{{
				_class = "LODGroupList"
				children =
				[
{groups}				]
			}},
{anim_block}		]
		model_archetype = ""
		primary_associated_entity = ""
		anim_graph_name = "{graph}"
		base_model_name = ""
	}}
}}
"""
	with open(os.path.join(MODEL_DIR, NAME + ".vmdl"), "w", newline="\n") as f:
		f.write(text)


# ------------------------------------------------------------------ the sword stand-in (rig file only)
def build_sword_proxy(rig):
	"""A plain blade in the right grip so a pose shows where a weapon points. Built in the grip bone's frame:
	+Y out of the thumb side, +Z the edge."""
	bm = bmesh.new()
	Y, Z, X = V(0, 1, 0), V(0, 0, 1), V(1, 0, 0)
	loft(bm, [ring(Y * y, X, Z, 0.012, 0.014, 0.014, 6) for y in (-0.07, 0.085)])
	loft(bm, [ring(Y * y, X, Z, 0.012, 0.075, 0.075, 4, phase=0.5) for y in (0.085, 0.105)])
	loft(bm, [ring(Y * y, X, Z, rx, rz, rz, 4) for y, rx, rz in ((0.105, 0.006, 0.026), (0.80, 0.005, 0.022), (0.90, 0.002, 0.004))])
	ob = to_object(bm, "sword_proxy")
	mat = bpy.data.materials.new("sword_proxy")
	mat.diffuse_color = (0.75, 0.78, 0.82, 1.0)
	ob.data.materials.append(mat)
	ob.parent = rig
	ob.parent_type = "BONE"
	ob.parent_bone = "grip_r"
	bpy.context.view_layer.update()
	ob.matrix_world = rig.matrix_world @ rig.pose.bones["grip_r"].matrix
	return ob


# ------------------------------------------------------------------ previews
def render_views(out, rig, tag="model", views=None, scale=2.0, target=None):
	os.makedirs(out, exist_ok=True)
	sc = bpy.context.scene
	sc.render.engine = "BLENDER_WORKBENCH"
	sc.display.shading.light = "STUDIO"
	sc.display.shading.color_type = "TEXTURE"
	sc.display.shading.show_cavity = True
	sc.render.resolution_x, sc.render.resolution_y = 640, 960
	sc.render.film_transparent = False
	if sc.world is None:
		sc.world = bpy.data.worlds.new("w")
	sc.world.color = (0.32, 0.34, 0.36)
	cam_data = bpy.data.cameras.new("cam")
	cam_data.type = "ORTHO"
	cam_data.ortho_scale = scale
	cam = bpy.data.objects.new("cam", cam_data)
	sc.collection.objects.link(cam)
	sc.camera = cam
	target = target or V(0, 0, 0.9)
	paths = []
	for name, direction in (views or (("front", V(0, -1, 0.05)), ("side", V(-1, 0, 0.05)), ("back", V(0, 1, 0.05)),
									("quarter", V(-0.7, -1, 0.35)))):
		cam.location = target + direction.normalized() * 6.0
		cam.rotation_euler = (target - cam.location).to_track_quat("-Z", "Y").to_euler()
		sc.render.filepath = os.path.join(out, f"{tag}_{name}.png")
		bpy.ops.render.render(write_still=True)
		paths.append(sc.render.filepath)
	bpy.data.objects.remove(cam, do_unlink=True)
	return paths


# ------------------------------------------------------------------ the body: fit, skin, LODs, export
def cloth_edge_verts(me, mat):
	"""The vertices of every triangle that the underwear's painted edge runs across: the triangle shows both cloth and
	skin. The texture is read at a grid of points inside each triangle."""
	img = next(n.image for n in mat.node_tree.nodes if n.type == "TEX_IMAGE")
	w, h = img.size
	px = np.array(img.pixels[:], dtype=np.float32).reshape(h, w, 4)
	uv = np.array([d.uv[:] for d in me.uv_layers.active.data])
	n = 6
	bary = np.array([(a / n, b / n, 1 - a / n - b / n) for a in range(n + 1) for b in range(n + 1 - a)])
	me.calc_loop_triangles()
	out = set()
	for t in me.loop_triangles:
		p = bary @ uv[list(t.loops)]
		c = px[np.clip((p[:, 1] * h).astype(int), 0, h - 1), np.clip((p[:, 0] * w).astype(int), 0, w - 1)]
		cloth = (c[:, 0] - c[:, 2]) < CLOTH_RED_OVER_BLUE
		if cloth.any() and not cloth.all():
			out.update(t.vertices)
	return sorted(out)


def build_body(rig, name):
	sc = bpy.context.scene
	body = player_body_build.build(sys.modules[__name__])
	sink_eyes(body)
	lay_uvs(body)
	mat = player_body_build.paint(sys.modules[__name__], name, body)
	write_vmat(name)
	attach(body, rig)
	base = body
	base.name = base.data.name = f"{name}_lod0"
	base.data.materials.clear()
	base.data.materials.append(mat)
	activate(base)
	bpy.ops.object.vertex_group_limit_total(group_select_mode="ALL", limit=4)
	bpy.ops.object.vertex_group_normalize_all(group_select_mode="ALL", lock_active=False)
	loose = sum(1 for v in base.data.vertices if not v.groups)
	if loose:
		raise RuntimeError(f"{loose} vertices have no bone")

	# every LOD is cut straight from LOD0. The face is kept out of the reduction (the eyes, brows, nose and mouth are a
	# few pixels each: one collapsed edge there drags an eye shut), so the body gives up the triangles instead
	in_ear = lambda co: (lambda u: EAR_BOX[0] < u[2] < EAR_BOX[1] and abs(u[0]) > EAR_BOX[2])(player_body_build.head_ungrown(*co))
	keep = base.vertex_groups.new(name="lod_reduce")
	keep.add([v.index for v in base.data.vertices], 1.0, "REPLACE")
	parts = {
		"face": [v.index for v in base.data.vertices if in_face(v.co)],
		"ears": [v.index for v in base.data.vertices if in_ear(v.co)],
		"cloth": cloth_edge_verts(base.data, mat),
	}
	print("[player] protected from the LOD reduction: " + ", ".join(f"{k} {len(v)}" for k, v in parts.items()))

	lods = [base]
	for i, ratio in enumerate(LOD_RATIOS[1:], start=1):
		o = base.copy()
		o.data = base.data.copy()
		o.name = o.data.name = f"{name}_lod{i}"
		sc.collection.objects.link(o)
		o.modifiers.clear()
		dec = o.modifiers.new("dec", "DECIMATE")
		dec.ratio = ratio
		dec.use_symmetry = True              # the body is mirror-symmetric and every LOD stays so
		dec.symmetry_axis = "X"
		share = {}
		for part, verts in parts.items():
			for v in verts:
				share[v] = min(share.get(v, 1.0), LOD_SHARE[part][i])
		for v, w in share.items():
			o.vertex_groups[keep.name].add([v], w, "REPLACE")
		dec.vertex_group = keep.name
		activate(o)
		bpy.ops.object.modifier_apply(modifier="dec")
		o.vertex_groups.remove(o.vertex_groups[keep.name])          # not a bone: gone before the 4-bone limit counts it
		bpy.ops.object.vertex_group_limit_total(group_select_mode="ALL", limit=4)       # a merged vertex inherits every bone of its neighbours
		bpy.ops.object.vertex_group_normalize_all(group_select_mode="ALL", lock_active=False)
		arm = o.modifiers.new("Armature", "ARMATURE")
		arm.object = rig
		lods.append(o)
	base.vertex_groups.remove(keep)
	for o in lods:
		player_body_build.set_normals(o.data)
	for o in lods:
		o.data.calc_loop_triangles()
		print(f"[player] {o.name}: {len(o.data.loop_triangles)} tris, {len(o.data.vertices)} verts, "
			f"{sum(1 for v in o.data.vertices if in_face(v.co))} in the face, {sum(1 for v in o.data.vertices if in_ear(v.co))} in the ears")

	bpy.ops.object.select_all(action="DESELECT")
	rig.select_set(True)
	for o in lods:
		o.select_set(True)
	bpy.context.view_layer.objects.active = rig
	blend_beside.export_fbx(
		filepath=os.path.join(MODEL_DIR, name + ".fbx"), use_selection=True, object_types={"ARMATURE", "MESH"},
		add_leaf_bones=False, bake_anim=False, apply_unit_scale=True, apply_scale_options="FBX_SCALE_NONE",
		bake_space_transform=False, axis_forward="-Z", axis_up="Y", use_armature_deform_only=True,
		mesh_smooth_type="OFF", path_mode="STRIP", embed_textures=False)
	return lods


# ------------------------------------------------------------------ main
def main():
	argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
	os.makedirs(MODEL_DIR, exist_ok=True)
	old_rig = None
	if os.path.exists(RIG_BLEND):
		old_rig = os.path.join(tempfile.gettempdir(), "player_rig_prev.blend")
		shutil.copyfile(RIG_BLEND, old_rig)

	bpy.ops.wm.read_factory_settings(use_empty=True)
	sc = bpy.context.scene
	sc.render.fps = FPS
	sc.unit_settings.system = "METRIC"

	rig = build_rig()
	graph = f"{MODEL_REL}/player.vanmgrph" if os.path.exists(os.path.join(MODEL_DIR, "player.vanmgrph")) else ""
	lods = build_body(rig, NAME)
	if "render" in argv:
		out = argv[argv.index("render") + 1]
		for o in lods[1:]:
			o.hide_render = True
		render_views(out, rig, tag=NAME)
		render_views(out, rig, tag=NAME + "_head", scale=0.5, target=V(0, -0.03, 1.63),
			views=(("front", V(0, -1, 0.0)), ("quarter", V(-0.7, -1, 0.15)), ("side", V(-1, 0, 0.0))))
	write_vmdl(graph=graph)

	# the animation file: LOD0 only, the sword stand-in, every action the previous file held
	for o in lods[1:]:
		bpy.data.objects.remove(o, do_unlink=True)
	build_sword_proxy(rig)
	if old_rig:
		with bpy.data.libraries.load(old_rig) as (src, dst):
			dst.actions = list(src.actions)
		for a in bpy.data.actions:
			a.use_fake_user = True
		print(f"[player] kept {len(bpy.data.actions)} actions from the previous rig file")
	activate(rig)
	bpy.ops.wm.save_as_mainfile(filepath=RIG_BLEND, check_existing=False)
	print("[player] DONE", MODEL_DIR)


if __name__ == "__main__":
	main()
