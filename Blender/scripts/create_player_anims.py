"""
Clips for the project's own player model (create_player_model.py). The animation file
Assets/models/player/body/player_rig_v1.blend is the source of truth: one action per clip, keyed on the rig's
controls, so a pose corrected by hand in Blender is what gets exported. This script only

	blockout [clip ...] [--force]   writes a first pass of a clip into the rig file from the key tables below.
	                                A clip that already exists in the file is LEFT ALONE unless --force.
	cock <set>_wind_<d> ...         ends a wind-up's weapon arm on the first frame of the light and heavy strike it leads into
	                                (the edge already faces the cut when cocked); only that hand and elbow, second half of the clip
	loosen [clip ...]               re-times the body of the swing clips already in the rig file (loosen_body below); once per action
	strikeblade                     rewrites data/player_strike_blade.json (the host's hit path) from the strike clips in the rig file
	export [clip ...]               bakes every action (or the named ones) to animations/player@<clip>.fbx,
	                                rewrites player_clips.json and the vmdl's animation list
	check [clip ...]                per clip: worst hand reach error, wrist angle range, sword tip steps
	render <clip> <dir> [n]         n evenly spaced frames, front / side / top

	"C:/Program Files/Blender Foundation/Blender 5.1/blender.exe" -b --python Blender/scripts/create_player_anims.py -- blockout

Re-blocking the one-handed swings and guards (player_clip_tables.OneHand: the 180-degree side cuts, the right-head to
left-hip overhead, shoulder-driven through the clavicle keys, Mark 2026-12-16) - blockout overwrites the stored actions,
`cock` lines the wind-ups up with the new cocked frames, export bakes them and rewrites the host's hit path
(data/player_strike_blade.json follows the new blade). Close any Blender that has the rig file open first:

	"C:/Program Files/Blender Foundation/Blender 5.1/blender.exe" -b --python Blender/scripts/create_player_anims.py -- blockout onehand_wind_l onehand_wind_r onehand_wind_up onehand_light_l onehand_light_r onehand_light_up onehand_heavy_l onehand_heavy_r onehand_heavy_up onehand_block_l onehand_block_r onehand_block_up --force
	"C:/Program Files/Blender Foundation/Blender 5.1/blender.exe" -b --python Blender/scripts/create_player_anims.py -- cock onehand_wind_l onehand_wind_r onehand_wind_up
	"C:/Program Files/Blender Foundation/Blender 5.1/blender.exe" -b --python Blender/scripts/create_player_anims.py -- export

Directions in the key tables are character space in metres: the character faces -Y, its RIGHT is -X, up is +Z.
A clip's loop flag and blend time live on its action as custom properties (`loop`, `fade`).

The weapon hand is posed by where the grip is, where the blade points and (optionally) where the edge faces; the
hand is solved from that through the rig's grip bone, so the weapon follows the hand exactly as it will in game.
"""

import json
import math
import os
import sys

import bpy
from mathutils.bvhtree import BVHTree
from mathutils.kdtree import KDTree
from mathutils import Matrix, Quaternion, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
	sys.path.insert(0, HERE)
import blend_beside  # noqa: E402
import create_player_model as pm  # noqa: E402
import player_clip_tables as tables  # noqa: E402

CLIPS = tables.CLIPS
RETIRED = ("onehand_light_right", "kick", "shove", "onehand_stab", "onehand_wind_stab", "twohand_stab", "twohand_wind_stab",
		"fist_stab", "fist_wind_stab",
		"dodge_f", "dodge_b", "dodge_l", "dodge_r")          # clips renamed or dropped: removed from the rig file and the animations folder

ANIM_DIR = os.path.join(pm.MODEL_DIR, "animations")
V = pm.V
UPPER = (pm.ELBOW - pm.SHOULDER).length
FORE = (pm.WRIST - pm.ELBOW).length
ARM_RADIUS = 0.055     # the forearm and hand, as balls of this radius, stay out of the body
HAND_RADIUS = 0.07      # the fist (fingers and thumb stand out further than the wrist)
ELBOW_RADIUS = 0.04     # the elbow and the upper arm above it, as balls, stay out of the body (a weapon arm only)
HAND_LENGTH = 0.09     # wrist to the middle of the fist
FOLDED = 0.24          # the closest a wrist comes to its own shoulder (an elbow bent to about 55 degrees)
# The empty hand of a weapon clip: never closer to its shoulder than this (the elbow bent 115 degrees at most). Between
# the body keys the shoulder came forward onto a parked hand and folded the arm to 145-165 degrees, the fist tucked into
# the chest (Mark 2026-12-16 "funky elbows"; the elbow check found it on every one-handed cut). fix_hands keys it back out.
FREE_FOLDED = 0.31
# A one-handed blade's arm (sword or dagger), from the blow to the end: the wrist no closer to its shoulder than this (the elbow bent
# about 95 degrees at most). On the way back to on guard the shoulder rose and came back past a fist still low in front
# and folded the arm to 109-117 degrees (the elbow check, 0.8.3792: onehand_heavy_r / heavy_up, dagger_light_r / heavy_r).
HELD_FOLDED = 0.36
# The weapon arm's elbow rolls round the shoulder-wrist line no faster than this per frame (degrees, the line's own turn
# taken out) without a steep cost: the dagger's and the forehand's elbows flipped 80-140 degrees in a thirtieth of a second.
ELBOW_ROLL = 35.0
# How far a wrist and forearm go (degrees), as a person's do (Mark 2026-12-16: "go over the attack animations frame by
# frame ... make sure it doesn't twist incorrectly ... needs to be PERFECT"). EASY is where a wrist sits without strain;
# MAX is as far as it goes at all. flex = toward the palm, ext = bent back, radial = toward the thumb, ulnar = toward the
# little finger, pron = forearm turned palm down, sup = palm up, both from thumb-up on the elbow's own hinge. The arm
# solver keeps every frame inside MAX (the blade gives way first), and Tools/arm_audit.py checks an export the same way.
WRIST_EASY = {"flex": 35.0, "ext": 30.0, "radial": 10.0, "ulnar": 20.0, "pron": 60.0, "sup": 60.0}
WRIST_MAX = {"flex": 70.0, "ext": 60.0, "radial": 20.0, "ulnar": 35.0, "pron": 85.0, "sup": 85.0}
COCKED_FRAMES = 2.0         # a strike's frames up to this one are held as the wind-up's cocked pose (weapon_hand caps their ulnar bend)
COCKED_WRIST_SLACK = 2.0     # degrees past WRIST_EASY ulnar a wind-up's cocked frames may hold the weapon wrist (wrist_check)
# How far the upper arm swings across the front of the chest (degrees about the shoulder from straight out to the side,
# 90 = straight ahead, 180 = straight across), as a person's does: about 130 with the arm level, more the more it points
# up or down (the past-the-limit degrees are weighted by how level the arm is). Mark 2026-12-18 on 0.8.3838 ("Elbow bends
# backwards, etc. can you make it so the joints MUST move in human ways? Cannot break those joints"): the forehand's fist
# was drawn where only an upper arm laid 54-60 deg past this through the chest reaches, so the solver folded the elbow back
# into the face and flipped it. A weapon's strike hand is now solved with its upper arm inside the limit on every frame:
# SHOULDER_WALL is the cost per degree past it, and a fist no elbow can reach from inside it is carried out in front of
# the chest until one can (across_reach). The elbow check fails a frame past it by more than SHOULDER_ACROSS_SLACK.
SHOULDER_ACROSS = 130.0
SHOULDER_WALL = 200.0
SHOULDER_ACROSS_SLACK = 3.0
BLADE_GIVE = 40.0      # the most the solver tilts a weapon off its table's blade to keep the wrist inside WRIST_MAX
# A one-handed blade's strike arm (sword or dagger, the hand that holds it): how the solver weighs it, worked out frame by frame
# on Tools/arm_audit/solve_replica.py (an offline copy of this solver run on the 0.8.3794 export) until every quarter frame of
# all 20 sword and dagger clips sat inside WRIST_MAX with no forearm turn over 15 deg a quarter frame. The 0.8.3794 round
# still failed 41 of 49 wrist checks: the strike's forearm rolled 100+ deg between neighbouring quarter frames.
#   aim, wall    the wrist's wall starts `aim` degrees inside WRIST_MAX and costs `wall` per degree (8 at MAX before)
#   roll_w       the elbow's roll past ELBOW_ROLL per frame costs this per degree (3 before)
#   turn_step    the forearm turns no more than this per frame (degrees) without costing turn_w per degree past it
#   give         the most the blade tilts off the table's to keep the wrist inside (BLADE_GIVE before)
#   give_after   from after_lag frames after the blow on, the blade may lag this far (the follow-through is the arm's, not the
#                table's), and a cut's edge wish eases to firm_after
#   tilt_w       a degree of tilt costs this squared-weight (1 before): the blade gives way before the wrist strains
#   plane_w      a degree of the blade rising out of its own swing plane costs this: it may lag in the swing, never lift out
#   held_l       the backhand's arm is kept at least this far from its shoulder from the blow on (HELD_FOLDED elsewhere):
#                Mark 2026-12-16, the backhand ends "like a ... salute": the arm straight and raised, carrying on behind
#   (Mark 2026-12-17: "The recovery frames look REALLY BAD on all the attacks. The backhand attack snaps in the last last few
#   ms, like the sword just randomly rotates. The sword isn't all the way horizontal for the right to left attack, it's like
#   angled upward. The sword also seriously jiggles at the end of the animation." Tuned on solve_replica.py until all 20
#   clips passed its blade checks too, the same ones blade_check prints here.)
#   level_w      a one-handed side cut's blade rising off the drawn blade's height costs this per degree (squared), from
#                level_from frames before the blow to the blow: the right-to-left cut lands level
#   turn_w_level the forearm-turn weight inside that window: the level is not bought with a sudden forearm turn
#   (Mark 2026-12-18, on the 0.8.3841 GIFs, the backhand: "the players wrist tips just a little bit so the sword is closer to
#   parallel with the arm near the end of the swing ... the arm should go like 10 degrees behind perfectly T posed"): held_l
#   0.50 -> 0.525 (the elbow bent about 25 deg through the finish, was 40-44), and settle_hold_l below.
#   settle_hold_l the backhand's settle pass keeps the first pass's own timing up to the held follow-through frame and
#                eases out onto the guard only from there: walked on one ease-out clock from the frame after the blow, the
#                blade was already turning back toward the guard through the finish, 42-57 deg off the forearm
#   held_r       the forehand's floor, eased off from held_fade_r of the way to the last frame (2026-12-18: the arm long at contact)
#   held_fade_l  the backhand's held arm length eases off from this fraction of the way between the blow and the last frame,
#                so the arm can bend back onto the guard instead of snapping at the end
#   settle       after the first pass, the blade's turn from the frame after the blow to the end is smoothed (settle_smooth
#                passes) and retimed to ease out onto the guard, then each of those frames is solved again holding that blade
#                (give settle_give, tilt_w settle_tilt_w, the edge at weight settle_edge): no jump, no jiggle, no snap
#   (Mark 2026-12-17, on 0.8.3833 in game: "They look SO bad. Backhand is wonky, should be perfectly smooth. The leftward
#   attack is even worse! Check how bumpy it is and perfect it so it's nice and smooth." Each quarter frame was solved on
#   its own, and the blade's tilt off the drawn one (up to 70 deg, the wrist can't hold the drawn blade) came out different
#   on each: the blade's turn went 9, 21, 26, 7 deg a quarter frame and the tip's path kinked 34-135 deg.)
#   smooth       after settle, the whole strike's hand (place and turn) and elbow side are smoothed over time
#                (smooth_passes passes, each pulling a key smooth_k of the way onto the line through its neighbours; keys
#                smooth_h frames apart or closer take the full pull, sparser ones less), the arm is solved again holding that
#                hand (give smooth_give, tilt_w smooth_tilt_w, edge weight smooth_edge), smooth_rounds times with smooth_mid
#                passes between, then smooth_after last passes that step back (smooth_wrist of the way) wherever they would take
#                the wrist past WRIST_MAX. From smooth_post_from frames after the blow, smooth_post more passes ease the
#                follow-through. All the way through, the arm stays as long as held_at, and a side cut's blade stays within
#                level_tol of the drawn blade's height at the blow (the hold easing in and out over level_feather frames).
#                Tools/arm_audit/solve_replica.py --smooth runs the same pass outside Blender.
STRIKE_TUNE = {"aim": 8.0, "wall": 12.0, "roll_w": 8.0, "turn_step": 48.0, "turn_w": 10.0, "give": 60.0, "give_after": 90.0,
				"after_lag": -2.0, "firm_after": 0.5, "tilt_w": 0.5, "plane_w": 4.0, "held_l": 0.525, "held_r": 0.50,
				"level_w": 15.0, "level_from": 2.0, "turn_w_level": 30.0, "held_fade_l": 0.3, "held_fade_r": 0.15,
				"settle": True, "settle_hold_l": True, "settle_smooth": 10, "settle_give": 12.0, "settle_tilt_w": 8.0, "settle_edge": 1.5,
				"smooth": True, "smooth_passes": 10, "smooth_rounds": 3, "smooth_mid": 6, "smooth_after": 4, "smooth_post": 30,
				"smooth_post_from": 0.5, "smooth_k": 0.5, "smooth_h": 0.25, "smooth_give": 15.0, "smooth_tilt_w": 8.0,
				"smooth_edge": 3.0, "smooth_wrist": 0.3, "level_tol": 6.0, "level_feather": 1.5}
SHAFT_SLANT = 35.0     # degrees the left hand slants a two-handed shaft across the palm (the model slants grip_r the same; Mark picked diagonal 2026-12-16)


def wrist_over(flex, dev, turn):
	"""Degrees past WRIST_MAX, summed over the three ways a wrist turns (0 = a wrist a person could hold)."""
	return (max(0.0, flex - WRIST_MAX["flex"]) + max(0.0, -flex - WRIST_MAX["ext"]) + max(0.0, dev - WRIST_MAX["radial"])
			+ max(0.0, -dev - WRIST_MAX["ulnar"]) + max(0.0, turn - WRIST_MAX["pron"]) + max(0.0, -turn - WRIST_MAX["sup"]))


def shoulder_across(chest, sh, elbow, sn="r"):
	"""How far the upper arm (shoulder to elbow, armature space) points past SHOULDER_ACROSS across the chest, in degrees
	weighted by how level the arm is (0 = a shoulder a person could hold). `chest` = the chest bone's turn (+x the body's
	left, +y up, +z forward)."""
	u = chest.transposed() @ (elbow - sh)
	if u.length < 1e-6:
		return 0.0
	u = u.normalized()
	lat = -u.x if sn == "r" else u.x
	h = math.hypot(lat, u.z)
	if h < 1e-6:
		return 0.0
	az = math.degrees(math.atan2(u.z, lat))
	if az < -150.0:
		az += 360.0
	return max(0.0, az - SHOULDER_ACROSS) * h


def wrist_cost(flex, dev, turn, aim=0.0, wall=8.0):
	"""What a wrist pose costs the solver: a gentle pull toward a relaxed hammer grip, a firm push back past WRIST_EASY,
	and a wall `aim` degrees inside WRIST_MAX (a degree past it costs what `wall` degrees off the edge's wish does at weight 1)."""
	val = (0.15 * flex) ** 2 + (0.15 * (dev + 10.0)) ** 2 + (0.05 * turn) ** 2
	for v, pos_k, neg_k in ((flex, "flex", "ext"), (dev, "radial", "ulnar"), (turn, "pron", "sup")):
		k = pos_k if v >= 0 else neg_k
		a = abs(v)
		val += (0.5 * max(0.0, a - WRIST_EASY[k])) ** 2 + (wall * max(0.0, a - (WRIST_MAX[k] - aim))) ** 2
	return val
FIST = {"index": (70, 90, 55), "middle": (72, 92, 55), "ring": (75, 92, 55), "pinky": (78, 90, 55), "thumb": (18, 30, 45)}
# The weapon hand holds the handle like a can (Mark 2026-12-29: "Hold it like a cylinder in your hand, like a can of soda"):
# palm, every finger and the thumb lie on the handle's surface, none inside it. Per weapon set: the handle's radius
# (measured off the held models round the grip, Tools: the cross-section GripUpUnits above the butt), where the handle's
# line sits in the hand (`offset`: metres in grip_r's own x / z, keyed on grip_r in the set's clips; the hand moves the
# other way so the weapon stays where the clip put it) and the right hand's pose round it: per finger the curl of each
# joint and, on the first joint, its spread and twist (degrees). Fitted on the body mesh so each finger's skin touches
# a cylinder of that radius, side by side with the next finger (1-3 mm apart) (Blender/scripts/grip_fit notes in KNOWLEDGE.md); handle_check holds every weapon clip to it.
GRIP_SETS = {
	"onehand_": dict(radius=0.0195, offset=(0.003, 0.009),   # swords, clubs, axes: 1.7-2.1 cm
		pose={"thumb": (24.0, 0.0, 4.0, -26.5, -25.0), "index": (23.7, 54.9, 73.3, -14.0, 0.0), "middle": (38.4, 79.5, 46.4, -3.0, 0.0), "ring": (53.2, 74.2, 42.8, 6.0, 0.0), "pinky": (57.1, 71.9, 39.8, 30.0, 0.0)}),
	"twohand_": dict(radius=0.0205, offset=(0.004, 0.009),   # greatsword 2.0-2.1 cm, great club 2.5
		pose={"thumb": (21.0, 0.0, 0.0, -25.0, -22.0), "index": (22.7, 51.4, 73.3, -12.0, 0.0), "middle": (35.9, 74.0, 55.4, -3.5, 0.0), "ring": (46.2, 76.7, 38.8, 11.0, 0.0), "pinky": (51.1, 68.4, 47.3, 30.0, 0.0)}),
	"spear_": dict(radius=0.018, offset=(0.001, 0.009),   # iron spear shaft 1.7-1.9 cm
		pose={"thumb": (25.0, 0.0, 0.0, -27.0, -30.5), "index": (21.7, 61.4, 69.3, -9.0, 0.0), "middle": (33.9, 84.5, 51.4, -1.5, 0.0), "ring": (53.2, 83.2, 34.2, 13.0, 0.0), "pinky": (63.1, 78.9, 23.8, 30.0, 0.0)}),
	"dagger_": dict(radius=0.012, offset=(-0.005, 0.009),   # reforged dagger 1.2 cm
		pose={"thumb": (17.0, 0.0, 0.0, -35.0, -35.0), "index": (20.7, 83.4, 64.8, 1.5, 0.0), "middle": (38.4, 99.5, 52.4, 9.0, 0.0), "ring": (88.2, 76.2, 55.2, -5.0, 0.0), "pinky": (77.1, 72.4, 23.3, -9.5, 0.0)}),
}
HANDLE_TOUCH = 0.0015        # skin may sink this far into the handle (a gripping hand presses in a little)
HANDLE_GAP = 0.004           # and the palm, the fingertips, the index and middle bases and the thumb lie no further off it
GRIP_CLIPS = ("onehand_", "dagger_", "spear_", "twohand_")


# ------------------------------------------------------------------ pose application
def rot_char(pitch=0.0, yaw=0.0, roll=0.0):
	"""pitch + leans forward, yaw + turns to the character's left, roll + leans to its left (degrees)."""
	return (Matrix.Rotation(math.radians(yaw), 3, "Z") @ Matrix.Rotation(math.radians(pitch), 3, "X")
			@ Matrix.Rotation(math.radians(roll), 3, "Y"))


class Poser:
	def __init__(self, rig):
		self.rig = rig
		self.pb = rig.pose.bones
		self.rest = {b.name: b.bone.matrix_local.copy() for b in self.pb}
		self.prev_q = {}
		self.prev_arm = {}
		self.tune = None                                       # STRIKE_TUNE while a one-handed blade strike arm is solved
		self.cocked = None                                     # (first, last) frames held as a cocked pose (blockout; weapon_hand)
		self.grip_pose = None                                  # the right hand round the handle (GRIP_SETS pose; blockout per clip)
		self.curl_sign = {}
		# the body the arms must stay out of: every face of the mesh that is not an arm's (torso, head, legs)
		self.body = max((o for o in bpy.data.objects if o.type == "MESH" and any(m.type == "ARMATURE" for m in o.modifiers)),
						key=lambda o: len(o.data.vertices), default=None)
		self.tree = None
		# the hand's own axes, from its knuckles at rest (hand-local): along the fingers, toward the thumb, toward the palm
		self.hand_axes = {}
		for sn, s in pm.SIDES:
			inv = self.rest[f"hand_{sn}"].inverted()
			ix, pk = inv @ self.rest[f"index_01_{sn}"].translation, inv @ self.rest[f"pinky_01_{sn}"].translation
			h = ((ix + pk) * 0.5).normalized()
			t = ix - pk
			t = (t - h * t.dot(h)).normalized()
			p = t.cross(h).normalized() * (1.0 if sn == "r" else -1.0)
			self.hand_axes[sn] = (h, t, p)
		self.wrist_log = {}
		if self.body is not None:
			names = {g.index: g.name for g in self.body.vertex_groups}
			arm = ("upperarm", "forearm", "hand", "grip", "shoulderfold", "elbowfold") + tuple(FIST)      # the fold bones are the arm's own skin
			solid = [bool(v.groups) and not names[max(v.groups, key=lambda g: g.weight).group].startswith(arm)
					for v in self.body.data.vertices]
			self.solid_faces = [tuple(f.vertices) for f in self.body.data.polygons if all(solid[i] for i in f.vertices)]
		for sn, s in pm.SIDES:
			_, _, _, n = pm.hand_frame(s)
			for f in FIST:
				for i in (1, 2, 3):
					name = f"{f}_{i:02d}_{sn}"
					m = self.rest[name].to_3x3()
					self.curl_sign[name] = 1.0 if m.col[0].cross(m.col[1]).dot(n) > 0 else -1.0

	def reset(self):
		for b in self.pb:
			b.location = (0, 0, 0)
			b.rotation_quaternion = (1, 0, 0, 0)
			b.scale = (1, 1, 1)

	def fk(self, name, pitch=0.0, yaw=0.0, roll=0.0):
		br = self.rest[name].to_3x3()
		self.pb[name].rotation_quaternion = (br.inverted() @ rot_char(pitch, yaw, roll) @ br).to_quaternion()

	def control(self, name, m):
		basis = self.rest[name].inverted() @ m
		self.pb[name].location = basis.translation
		self.pb[name].rotation_quaternion = basis.to_quaternion()

	def refresh_body(self):
		"""The body where the spine and legs of this frame put it (call after they are posed)."""
		if self.body is None:
			return
		dg = bpy.context.evaluated_depsgraph_get()
		dg.update()
		ob = self.body.evaluated_get(dg)
		me = ob.to_mesh()
		to_rig = self.rig.matrix_world.inverted() @ self.body.matrix_world
		co = [to_rig @ v.co for v in me.vertices]
		ob.to_mesh_clear()
		self.tree = BVHTree.FromPolygons(co, self.solid_faces)

	def inside(self, p, radius):
		"""How far a ball at p reaches into the body (metres, 0 = clear), and the way out."""
		if self.tree is None:
			return 0.0, None
		loc, nor, _, dist = self.tree.find_nearest(p)
		if loc is None:
			return 0.0, None
		d = dist if (p - loc).dot(nor) >= 0 else -dist
		if d < -0.01 and not self.contained(p):
			# the nearest face's normal can face away at an edge or near the holes the arms leave in the solid body
			# (a hand held out in front of a stooped chest read 32 cm "inside"): a point the body does not enclose is clear
			d = dist
		return max(0.0, radius - d), nor

	def contained(self, p):
		"""Whether the solid body encloses p: rays three ways, each counting the faces it crosses (odd = inside)."""
		votes = 0
		for way in ((0.0, 1.0, 0.0), (0.0, 0.0, 1.0), (0.577, -0.577, -0.577)):
			ray, at, hits = Vector(way), p.copy(), 0
			while hits < 24:
				loc, _, _, _ = self.tree.ray_cast(at, ray)
				if loc is None:
					break
				hits += 1
				at = loc + ray * 1e-4
			votes += hits % 2
		return votes >= 2

	def arm_inside(self, elbow, wrist, tip):
		"""The forearm and hand as a row of balls: the summed depth inside the body."""
		total = 0.0
		for t in (0.3, 0.55, 0.8, 1.0):
			total += self.inside(elbow.lerp(wrist, t), ARM_RADIUS)[0]
		return total + self.inside(tip, HAND_RADIUS)[0]

	def way_out(self, wrist, tip):
		"""The move that takes a hand that sits in the body back out of it."""
		push = Vector((0, 0, 0))
		for p, radius in ((wrist, ARM_RADIUS), (tip, HAND_RADIUS)):
			depth, nor = self.inside(p, radius)
			if depth > 0:
				push += nor * depth
		return push

	def unfold(self, sn, wrist):
		"""A wrist no closer to its shoulder than a comfortably bent elbow allows."""
		sh = self.rig.matrix_world.inverted() @ self.world(f"upperarm_{sn}")
		line = wrist - sh
		if 1e-6 < line.length < FOLDED:
			return sh + line.normalized() * FOLDED
		return wrist

	def across_reach(self, sn, chest, sh, wrist, tol=2.0):
		"""A wrist this shoulder reaches with the upper arm inside SHOULDER_ACROSS: carried straight out in front of the
		chest (2 cm steps, 40 cm at most) until some elbow on its ring is within `tol` degrees of it."""
		fwd = chest.col[2].normalized()
		w = wrist.copy()
		for _ in range(21):
			c, u, v, rad, _w = self.elbow_ring(sn, w)
			if min(shoulder_across(chest, sh, c + (u * math.cos(a) + v * math.sin(a)) * rad, sn)
					for a in (math.radians(i * 10) for i in range(36))) <= tol:
				return w
			w = w + fwd * 0.02
		return w

	def elbow_ring(self, sn, wrist):
		"""Where the elbow can be for this wrist: centre, two axes across the shoulder-wrist line, radius, shoulder."""
		sh = self.rig.matrix_world.inverted() @ self.world(f"upperarm_{sn}")
		line = wrist - sh
		dist = min(line.length, UPPER + FORE - 0.002)
		axis = line.normalized()
		x = (UPPER * UPPER - FORE * FORE + dist * dist) / (2 * dist)
		rad = math.sqrt(max(1e-8, UPPER * UPPER - x * x))
		u = axis.orthogonal().normalized()
		return sh + axis * x, u, axis.cross(u), rad, sh + axis * dist

	def wrist_angles(self, sn, R, w, elbow, out):
		"""The wrist and forearm as a person feels them, in degrees: flex (+ toward the palm, - bent back), dev (+ toward
		the thumb, - toward the little finger) and turn (+ palm down, - palm up, 0 = thumb along the way the elbow bends).
		The turn is read against the elbow's own hinge (the side `out` the elbow stands to), so a nearly straight arm
		reads the same as a bent one, and the wrist's bend is taken off first (a wrist bends, only the forearm turns).
		Tools/arm_audit.py measures an exported clip the same way, from the knuckles."""
		h_l, t_l, p_l = self.hand_axes[sn]
		h, t, pn = (R @ h_l).normalized(), (R @ t_l).normalized(), (R @ p_l).normalized()
		f = (w - elbow).normalized()
		x = f.dot(h)
		flex = -math.degrees(math.atan2(f.dot(pn), x))
		dev = -math.degrees(math.atan2(f.dot(t), x))
		fd = -(out - f * out.dot(f))
		if fd.length < 1e-6:
			return flex, dev, 0.0
		fd.normalize()
		rf = h.rotation_difference(f) @ t
		turn = math.degrees(math.atan2(fd.cross(rf).dot(f), fd.dot(rf)))
		return flex, dev, (-turn if sn == "r" else turn)

	def weapon_hand(self, sn, grip, blade, edge=None, hint=None, lean=15.0, edge_weight=0.5, hint_point=None, hint_weight=0.6,
					give=True, give_deg=None, plane=None, level=False):
		"""Solves the hand from the weapon: the edge turns about the blade and the elbow swings round the
		shoulder-wrist line until the wrist and forearm sit as a person's would (wrist_cost: relaxed near a hammer grip,
		never past WRIST_MAX in any of bend, side bend or forearm turn).
		`edge` is a wish, `hint` the direction the elbow should favour; both give way to the wrist
		(`edge_weight` 0.5; a cut asks with 2.0 so the cutting edge leads the whole swing instead of rolling over).
		When no edge and elbow keep the wrist inside WRIST_MAX, the blade itself tilts off the table's (up to BLADE_GIVE
		degrees, a degree of tilt costing like a degree off the edge's wish at weight 1) - `give=False` holds it exactly
		(the second hand on a shaft has to hold the shaft where it is).
		Each frame starts from the last one's answer, so the arm never jumps between two placements.
		`lean` is kept for the clip tables (the old hammer-grip lean); the wrist limits now do its work.
		`hint_point` = a point the elbow should lean toward (a hand-keyed elbow handle), turned into the hint off the
		shoulder-grip line on this frame; `hint_weight` = how hard the elbow is held to it (0.6 per degree by default).
		While self.tune is set (STRIKE_TUNE, a one-handed blade's strike arm) its weights replace the defaults; `give_deg`
		overrides how far the blade may tilt, and `plane` is the swing plane's normal the blade should not rise out of;
		`level` holds a side cut's blade at the drawn blade's height (STRIKE_TUNE level_w) and its forearm turn firmer."""
		T = self.tune if give else None
		s = 1.0 if sn == "l" else -1.0
		blade0 = Vector(blade).normalized()
		grip = Vector(grip)
		hint = Vector(hint if hint is not None else (0.5 * s, 0.6, -0.6)).normalized()
		if hint_point is not None:
			sh0 = self.rig.matrix_world.inverted() @ self.world(f"upperarm_{sn}")
			line = (grip - sh0).normalized()
			off = Vector(hint_point) - sh0
			off = off - line * off.dot(line)
			if off.length > 1e-4:
				hint = off.normalized()
		wish0 = None
		if edge is not None:
			wish0 = Vector(edge)
			wish0 = (wish0 - blade0 * wish0.dot(blade0)).normalized()
		e1 = blade0.orthogonal().normalized()
		e2 = blade0.cross(e1)
		a1, a2 = e1.copy(), e2.copy()                              # the two ways the blade can tilt off the table's
		in_hand = self.rest[f"hand_{sn}"].inverted() @ self.rest[f"grip_{sn}"]
		if sn == "l" and not give and SHAFT_SLANT:              # the left grip bone stays square for the bow; a hand on a
			gb = in_hand.to_3x3().col[1].normalized()           # shaft holds it at the right hand's slant across the palm
			ax = gb.cross(Vector((0.0, 1.0, 0.0)))
			if ax.length > 1e-6:
				rot = Matrix.Rotation(math.radians(SHAFT_SLANT), 4, ax.normalized())
				at = in_hand.translation.copy()
				in_hand = rot @ in_hand
				in_hand.translation = at
		local_inv = in_hand.inverted()
		prev = self.prev_arm.get(sn)
		sh = self.rig.matrix_world.inverted() @ self.world(f"upperarm_{sn}")
		now = bpy.context.scene.frame_current_final       # a quarter frame in a strike's fast stretch
		roll_from = None                                       # the last frame's elbow, carried by the shoulder-wrist line's own turn
		if prev is not None and len(prev) > 4 and 0 < now - prev[3] <= 3:
			roll_from = (prev[1], prev[2], ELBOW_ROLL * (now - prev[3]), prev[4], now - prev[3])
		reach = UPPER + FORE - 0.004
		# a strike hand's upper arm stays inside SHOULDER_ACROSS; a hand held on a shaft goes where the shaft is, but its
		# elbow still pays the wall, so of the elbows that reach the shaft it takes the one least far across the chest
		chest = self.pb["chest"].matrix.to_3x3().normalized() if "chest" in self.pb else None
		if chest is not None and give:
			grip = self.across_reach(sn, chest, sh, grip)
		asked = grip.copy()
		limit = math.radians(give_deg if give_deg is not None else (T["give"] if T else BLADE_GIVE))

		def tilted(bx, by):
			if bx == 0.0 and by == 0.0:
				return blade0, Quaternion()
			bl = (Matrix.Rotation(by, 3, a2) @ (Matrix.Rotation(bx, 3, a1) @ blade0)).normalized()
			return bl, blade0.rotation_difference(bl)

		def hand_for(theta, bx=0.0, by=0.0):
			bl, q = tilted(bx, by)
			e = (q @ e1) * math.cos(theta) + (q @ e2) * math.sin(theta)
			gd = Matrix((bl.cross(e), bl, e)).transposed().to_4x4()
			gd.translation = grip
			m = gd @ local_inv
			line = m.translation - sh
			if line.length > reach:                             # a straight arm ends here: the weapon comes in with the hand
				m.translation = sh + line.normalized() * reach
			elif 1e-6 < line.length < FOLDED:                   # and an elbow folds no further than this
				m.translation = sh + line.normalized() * FOLDED
			return e, m, bl, q

		def cost(theta, phi, bx=0.0, by=0.0, ring=None):
			e, m, bl, q = hand_for(theta, bx, by)
			c, u, v, rad, w = ring or self.elbow_ring(sn, m.translation)
			out = u * math.cos(phi) + v * math.sin(phi)
			elbow = c + out * rad
			flex, dev, turn = self.wrist_angles(sn, m.to_3x3(), w, elbow, out)
			val = (wrist_cost(flex, dev, turn, T["aim"], T["wall"]) if T else wrist_cost(flex, dev, turn)) \
				+ (hint_weight * math.degrees(out.angle(hint))) ** 2
			if give and self.cocked and self.cocked[0] - 1e-6 <= now <= self.cocked[1] + 1e-6:
				# a strike's first frames are the wind-up's cocked pose (cock), and a wind-up's own cocked frames, held still
				# on screen: the weapon wrist stays inside WRIST_EASY toward the little finger (and short of WRIST_MAX toward
				# the thumb) and the blade gives way instead (wrist_check's cocked-wrist rule)
				wall = T["wall"] if T else STRIKE_TUNE["wall"]
				val += (wall * max(0.0, -dev - WRIST_EASY["ulnar"], dev - (WRIST_MAX["radial"] - 2.0))) ** 2
			if chest is not None:
				val += (SHOULDER_WALL * shoulder_across(chest, sh, elbow, sn)) ** 2
			if wish0 is not None:
				val += (edge_weight * math.degrees(e.angle(q @ wish0))) ** 2
			tilt = math.degrees(bl.angle(blade0)) if (bx or by) else 0.0
			val += (T["tilt_w"] if T else 1.0) * tilt * tilt
			if T and plane is not None and (bx or by):         # the blade may lag in its swing, not rise out of it
				lift = math.degrees(math.asin(max(-1.0, min(1.0, bl.dot(plane)))))
				val += T["plane_w"] * lift * lift
			if T and level and T.get("level_w"):              # a side cut's blade stays as level as drawn through the blow
				rise = math.degrees(math.asin(max(-1.0, min(1.0, bl.z)))) - math.degrees(math.asin(max(-1.0, min(1.0, blade0.z))))
				val += (T["level_w"] * rise) ** 2
			if prev is not None:
				val += (0.45 * math.degrees(e.angle(prev[0]))) ** 2 + (0.45 * math.degrees(out.angle(prev[1]))) ** 2
			if roll_from is not None:
				was = roll_from[1].rotation_difference((w - sh).normalized()) @ roll_from[0]
				jump = math.degrees(out.angle(was)) - roll_from[2]
				if jump > 0.0:
					val += ((T["roll_w"] if T else 3.0) * jump) ** 2
				if T:                                          # and the forearm turns smoothly from the last frame's turn
					step = abs((turn - roll_from[3] + 180.0) % 360.0 - 180.0) - T["turn_step"] * roll_from[4]
					if step > 0.0:
						val += ((T.get("turn_w_level", T["turn_w"]) if level else T["turn_w"]) * step) ** 2
			tip = w + m.to_3x3().col[1].normalized() * HAND_LENGTH
			val += (2500.0 * self.arm_inside(elbow, w, tip)) ** 2         # a centimetre inside the body costs like 25 degrees
			# the elbow and the lower upper arm too: a forehand's elbow dropped into the stomach as the arm crossed the body
			# (Mark 2026-12-16: "the elbow clips the abs area during the attack")
			# aimed 1 cm clear of the body (the check allows 1 cm in): on the spear and two-hander shafts the left elbow sat
			# 1.2-1.8 cm in on most frames after the diagonal handle turned that forearm (0.8.3793)
			clear = ELBOW_RADIUS + 0.01
			val += (4000.0 * (self.inside(elbow, clear)[0] + self.inside(sh.lerp(elbow, 0.7), clear)[0])) ** 2
			return val, e, m, elbow, out, (flex, dev, turn), w, tip, tilt

		def descend(r, x):
			dims = 4 if give else 2
			for step in (8.0, 4.0, 2.0, 1.0):                       # walk downhill, the blade's tilt with it
				moved = True
				while moved:
					moved = False
					for i in range(dims):
						for sg in (-1.0, 1.0):
							y = list(x)
							y[i] += sg * math.radians(step)
							if i >= 2 and math.hypot(y[2], y[3]) > limit:
								continue
							c = cost(*y)
							if c[0] < r[0]:
								r, x, moved = c, y, True
			return r, x

		def from_last():
			"""The last frame's hand and elbow in this frame's terms: a second start for the walk downhill, so a strike
			keeps the forearm turn it had instead of jumping to the grid's other answer."""
			if prev is None or len(prev) < 6:
				return None
			d = prev[5]
			ca = max(1e-6, d.dot(blade0))
			bx, by = math.atan2(-d.dot(e2), ca), math.atan2(d.dot(e1), ca)
			mag = math.hypot(bx, by)
			if mag > limit:
				bx, by = bx * limit / mag, by * limit / mag
			bl, q = tilted(bx, by)
			theta = math.atan2(prev[0].dot(q @ e2), prev[0].dot(q @ e1))
			_, u, v, _, _ = self.elbow_ring(sn, hand_for(theta, bx, by)[1].translation)
			phi = math.atan2(prev[1].dot(v), prev[1].dot(u))
			return [theta, phi, bx, by]

		def search():
			best = None
			for ti in range(36):
				theta = math.radians(ti * 10)
				ring = self.elbow_ring(sn, hand_for(theta)[1].translation)
				for pi in range(36):
					r = cost(theta, math.radians(pi * 10), ring=ring)
					if best is None or r[0] < best[0][0]:
						best = (r, [theta, math.radians(pi * 10), 0.0, 0.0])
			r, x = descend(*best)
			if T:
				x0 = from_last()
				if x0 is not None:
					r2, _ = descend(cost(*x0), x0)
					if r2[0] < r[0]:
						r = r2
			return r

		for _ in range(4):                                         # a hand that still sits in the body takes the weapon out with it
			_, e, m, elbow, out, angles, w, tip, tilt = search()
			push = self.way_out(w, tip)
			if push.length < 0.003:
				break
			grip = grip + push * 1.1
		self.prev_arm[sn] = (e, out, (w - sh).normalized(), now, angles[2],
							(m.to_3x3() @ in_hand.to_3x3().col[1]).normalized())
		self.control(f"ik_hand_{sn}", m)
		self.settle_pole(sn, elbow, out)
		self.wrist_now = (angles, tilt)
		log = self.wrist_log.setdefault(sn, {"flex": 0.0, "ext": 0.0, "radial": 0.0, "ulnar": 0.0, "pron": 0.0, "sup": 0.0,
											"tilt": 0.0, "over": 0.0})
		flex, dev, turn = angles
		for k, v in (("flex", flex), ("ext", -flex), ("radial", dev), ("ulnar", -dev), ("pron", turn), ("sup", -turn),
					("tilt", tilt), ("over", wrist_over(flex, dev, turn))):
			log[k] = max(log[k], v)
		bl = m.to_3x3() @ in_hand.to_3x3().col[1]                    # the blade as this hand holds it (slant included)
		gd = Matrix((bl.cross(e), bl, e)).transposed().to_4x4()
		gd.translation = asked
		self.short = (gd @ local_inv).translation - m.translation      # how far the hand ended from the grip asked for
		return wrist_over(flex, dev, turn)

	def settle_pole(self, sn, elbow, out):
		"""Puts the pole where the rig's own IK lands the elbow on `elbow` (the pole angle alone drifts a few
		degrees away from the rest pose, so the answer is checked against the solved arm and corrected)."""
		pole_bone = self.pb[f"pole_elbow_{sn}"]
		rest_inv = self.rest[f"pole_elbow_{sn}"].inverted()
		pole = elbow + out * 0.35
		for _ in range(6):
			pole_bone.location = rest_inv @ pole
			bpy.context.view_layer.update()
			sh = self.pb[f"upperarm_{sn}"].head
			axis = (self.pb[f"hand_{sn}"].head - sh).normalized()
			a = self.pb[f"forearm_{sn}"].head - sh
			b = elbow - sh
			a -= axis * a.dot(axis)
			b -= axis * b.dot(axis)
			if a.length < 1e-5 or b.length < 1e-5:
				break
			ang = math.atan2(axis.dot(a.cross(b)), a.dot(b))
			if abs(ang) < math.radians(0.2):
				break
			pole = sh + Matrix.Rotation(ang, 3, axis) @ (pole - sh)

	def free_hand(self, sn, wrist, palm, hint=None, droop=0.0):
		"""An empty hand: the elbow goes where `hint` favours and the hand continues the forearm (straight wrist),
		its palm turned toward `palm`. droop bends the wrist toward the palm (degrees)."""
		s = 1.0 if sn == "l" else -1.0
		wrist = Vector(wrist)
		hint = Vector(hint if hint is not None else (0.5 * s, 0.6, -0.6)).normalized()
		for _ in range(4):                                         # the hand and forearm stay out of the body
			wrist = self.unfold(sn, wrist)
			c, u, v, rad, w = self.elbow_ring(sn, wrist)
			def fit(o):
				elbow = c + o * rad
				return o.dot(hint) - 60.0 * self.arm_inside(elbow, w, w + (w - elbow).normalized() * HAND_LENGTH)
			best = max((u * math.cos(math.radians(a)) + v * math.sin(math.radians(a)) for a in range(0, 360, 5)), key=fit)
			elbow = c + best * rad
			y = (w - elbow).normalized()
			n = Vector(palm)
			n = (n - y * n.dot(y)).normalized()
			if droop:
				y = (Matrix.Rotation(math.radians(droop), 3, y.cross(n)) @ y).normalized()
				n = (n - y * n.dot(y)).normalized()
			push = self.way_out(w, w + y * HAND_LENGTH)
			if push.length < 0.003:
				break
			wrist = w + push * 1.1
		z = -n
		m = Matrix((y.cross(z), y, z)).transposed().to_4x4()
		m.translation = w
		self.control(f"ik_hand_{sn}", m)
		self.settle_pole(sn, elbow, best)

	def foot(self, sn, ankle, yaw=0.0, pitch=0.0):
		m = (rot_char(pitch, yaw) @ self.rest[f"ik_foot_{sn}"].to_3x3()).to_4x4()
		m.translation = Vector(ankle)
		self.control(f"ik_foot_{sn}", m)
		fwd = rot_char(0, yaw) @ V(0, -1, 0)
		self.pb[f"pole_knee_{sn}"].location = self.rest[f"pole_knee_{sn}"].inverted() @ (
			Vector(ankle) + fwd * 0.5 + V(0, 0, 0.4)) - V(0, 0, 0)

	def curl(self, sn, amount, thumb=None, point=0.0):
		"""Close the fingers by `amount` (1 = a fist); `thumb` the thumb on its own; `point` 1 straightens the index
		finger (a pointing hand, 2026-12-21 emotes)."""
		for f, angles in FIST.items():
			a = amount if (f != "thumb" or thumb is None) else thumb
			if f == "index" and point:
				a = a * (1.0 - point)
			for i, deg in enumerate(angles, start=1):
				name = f"{f}_{i:02d}_{sn}"
				self.pb[name].rotation_quaternion = Quaternion((1, 0, 0), math.radians(deg * a) * self.curl_sign[name])

	def grip(self, sn):
		"""The weapon hand round its handle: the right hand takes its weapon set's pose (GRIP_SETS, self.grip_pose, set per
		clip by blockout). The left hand (the bow's) keeps the full fist."""
		if sn != "r":
			self.curl(sn, 1.0)
			return
		for name, q in grip_quats(self, sn, self.grip_pose or GRIP_SETS["onehand_"]["pose"]).items():
			self.pb[name].rotation_quaternion = q

	def world(self, name):
		return self.rig.matrix_world @ self.pb[name].head

	def apply(self, k):
		"""k: a key dict (see the tables)."""
		self.reset()
		hips = k.get("hips", {})
		br = self.rest["hips"].to_3x3()
		self.pb["hips"].location = br.inverted() @ Vector(hips.get("move", (0, 0, 0)))
		self.fk("hips", hips.get("pitch", 0), hips.get("yaw", 0), hips.get("roll", 0))
		sp = k.get("spine", {})
		for b, share in (("spine_01", 0.25), ("spine_02", 0.35), ("chest", 0.40)):
			self.fk(b, sp.get("pitch", 0) * share, sp.get("yaw", 0) * share, sp.get("roll", 0) * share)
		hd = k.get("head", {})
		for b, share in (("neck", 0.4), ("head", 0.6)):
			self.fk(b, hd.get("pitch", 0) * share, hd.get("yaw", 0) * share, hd.get("roll", 0) * share)
		for sn, _ in pm.SIDES:
			c = k.get(f"clavicle_{sn}")
			if c:
				self.fk(f"clavicle_{sn}", **c)
			f = k[f"foot_{sn}"]
			self.foot(sn, f["at"], f.get("yaw", 0), f.get("pitch", 0))
			self.fk(f"toe_{sn}", -f.get("pitch", 0))            # the toes stay on the ground when the heel lifts
		bpy.context.view_layer.update()                          # the shoulders are where the spine put them
		self.refresh_body()
		for sn, _ in pm.SIDES:
			h = k.get(f"hand_{sn}")
			if h is None:
				continue                                         # the weapon hand: solved per frame from the sword path
			self.free_hand(sn, h["wrist"], h["palm"], h.get("elbow"), h.get("droop", 0.0))
			self.curl(sn, h.get("curl", 0.25), h.get("thumb"), h.get("point", 0.0))
		bpy.context.view_layer.update()

	def key(self, frame, only=None, skip=()):
		for b in self.pb:
			if b.bone.use_deform and b.name.split("_")[0] in ("upperarm", "forearm", "hand", "thigh", "shin", "foot", "grip", "root", "hipfold", "kneefold", "elbowfold", "shoulderfold"):
				continue                                         # driven by the controls
			if (only is not None and b.name not in only) or b.name in skip:
				continue
			q = b.rotation_quaternion.copy()
			p = self.prev_q.get(b.name)
			if p is not None and p.dot(q) < 0:
				q.negate()
				b.rotation_quaternion = q
			self.prev_q[b.name] = q
			if b.name.startswith("pole_"):
				b.keyframe_insert("location", frame=frame)
				continue
			b.keyframe_insert("rotation_quaternion", frame=frame)
			if b.name == "hips" or b.name.startswith("ik_"):
				b.keyframe_insert("location", frame=frame)


def hermite(keys, t):
	"""A smooth curve through (time, vector) keys: finite-difference tangents, at rest at both ends."""
	if t <= keys[0][0]:
		return keys[0][1].copy()
	if t >= keys[-1][0]:
		return keys[-1][1].copy()
	i = max(j for j in range(len(keys) - 1) if keys[j][0] <= t)
	def tangent(j):
		if j == 0 or j == len(keys) - 1:
			return keys[j][1] * 0.0
		return (keys[j + 1][1] - keys[j - 1][1]) / (keys[j + 1][0] - keys[j - 1][0])
	t0, p0 = keys[i]
	t1, p1 = keys[i + 1]
	h = t1 - t0
	x = (t - t0) / h
	return ((2 * x ** 3 - 3 * x ** 2 + 1) * p0 + (x ** 3 - 2 * x ** 2 + x) * h * tangent(i)
			+ (-2 * x ** 3 + 3 * x ** 2) * p1 + (x ** 3 - x ** 2) * h * tangent(i + 1))


def fix_hands(poser, action, weapon, floor=()):
	"""Between keys a control can glide past a straight arm, or an empty hand through the body: key it back in.
	`floor`: the sides whose empty hand stays at least FREE_FOLDED from its shoulder (a weapon clip's free hand)."""
	short = 0
	lo, hi = (int(round(v)) for v in action.frame_range)
	for frame in range(lo, hi + 1):
		bpy.context.scene.frame_set(frame)
		bpy.context.view_layer.update()
		tree = False
		for sn, _ in pm.SIDES:
			ik, hand, sh = poser.pb[f"ik_hand_{sn}"], poser.pb[f"hand_{sn}"].head, poser.pb[f"upperarm_{sn}"].head
			m = ik.matrix.copy()
			if (hand - ik.head).length >= 0.003:
				m.translation = sh + (ik.head - sh).normalized() * ((hand - sh).length - 0.002)
			elif sn in floor and f"ik_hand_{sn}" not in weapon and 1e-6 < (ik.head - sh).length < FREE_FOLDED - 0.004:
				m.translation = sh + (ik.head - sh).normalized() * FREE_FOLDED
			elif f"ik_hand_{sn}" not in weapon:           # an empty hand gliding between two keys: not through the body
				if not tree:
					poser.refresh_body()
					tree = True
				push = poser.way_out(hand.copy(), hand + poser.pb[f"hand_{sn}"].matrix.to_3x3().col[1].normalized() * HAND_LENGTH)
				if push.length < 0.004:
					continue
				m.translation = ik.head + push * 1.1
			else:
				continue
			poser.control(ik.name, m)
			ik.keyframe_insert("location", frame=frame)
			ik.keyframe_insert("rotation_quaternion", frame=frame)
			short += 1
	return short


# ------------------------------------------------------------------ a loose body (Mark 2026-12-03: "more fluid and less robot
# during the attack animations"). The tables key the whole body on the same frames, so every part started, stopped and
# held together: after contact the hips stood still for 8 frames, the chest and the empty hand parked, and the walk back
# to guard ended on one frame. This pass re-times the BODY channels only (hips, spine, neck, head, the empty hand); the
# weapon hand's path is solved afterwards on the loosened body and is not changed.
#   a strike: each part follows its authored curve through a spring (rad/s, damping ratio, lead). The trunk is tight and
#             under-damped with its lag led out, so it keeps its timing under the blow and then swings a little past the
#             stop and settles instead of freezing; the head and the empty hand have no lead, so they drag behind and
#             arrive late. The last frames ease back onto the authored end pose (the clip still ends on guard).
#   a wind-up: the game moves this clip's playhead, so its ends stay exact; each part runs on its own share of the
#             clip's time (playhead ** gamma): the hips go first, the chest, the head and the empty hand arrive in turn.
LOOSE_STRIKE = {"hips": (22, 0.42, 1.2), "spine_01": (20, 0.40, 1.0), "spine_02": (19, 0.40, 1.0), "chest": (18, 0.40, 1.0),
				"neck": (24, 0.55, 0.3), "head": (20, 0.50, 0.2), "hand": (14, 0.45, 0.0),
				"clavicle_r": (20, 0.42, 1.0), "clavicle_l": (16, 0.45, 0.6)}      # the shoulders ride the chest (the one-handed set keys them)
LOOSE_WIND = {"hips": 0.70, "spine_01": 0.85, "spine_02": 1.0, "chest": 1.20, "neck": 1.30, "head": 1.50, "hand": 1.80,
			"clavicle_r": 1.10, "clavicle_l": 1.40}
LOOSE_TAIL = 5               # frames over which a strike eases back onto its authored end pose
LOOSE_SUBSTEPS = 8


def loose_kind(name):
	"""'wind' / 'strike' for a weapon set's swing clips, None for everything else."""
	parts = name.split("_")
	if len(parts) >= 3 and parts[1] == "wind":
		return "wind"
	if (len(parts) >= 3 and parts[1] in ("light", "heavy")) or (len(parts) == 2 and parts[1] == "stab"):
		return "strike"
	return None


def _sample(arr, x):
	"""arr[x] with x a fractional index (clamped)."""
	x = min(max(x, 0.0), len(arr) - 1.0)
	i = min(int(x), len(arr) - 2) if len(arr) > 1 else 0
	if len(arr) == 1:
		return arr[0].copy()
	return arr[i].lerp(arr[i + 1], x - i)


def _spring(arr, omega, zeta, lead):
	"""arr followed by a damped spring; `lead` of its steady lag (2 zeta / omega) is taken out of the target's time."""
	dt = 1.0 / (pm.FPS * LOOSE_SUBSTEPS)
	ahead = lead * 2.0 * zeta / omega * pm.FPS            # frames
	y, v, out = arr[0].copy(), arr[0] * 0.0, [arr[0].copy()]
	for f in range(1, len(arr)):
		for s in range(1, LOOSE_SUBSTEPS + 1):
			x = _sample(arr, f - 1 + s / LOOSE_SUBSTEPS + ahead)
			v += (omega * omega * (x - y) - 2.0 * zeta * omega * v) * dt
			y += v * dt
		out.append(y.copy())
	n = min(LOOSE_TAIL, len(arr) - 1)
	for k in range(n + 1):                                 # ease back onto the authored end
		u = k / n
		i = len(arr) - 1 - n + k
		out[i] = out[i].lerp(arr[i], u * u * (3 - 2 * u))
	return out


def _warp(arr, gamma):
	"""Each part on its own share of the time between two stations of the wind-up (the carry, on guard, the light's cocked
	frame, the heavy's): the station poses themselves stay exact, the game starts and stops the playhead on them."""
	n = len(arr) - 1
	if n <= 0:
		return [a.copy() for a in arr]
	stops = (0.0, 0.5, tables.LIGHT_AT, 1.0)
	out = []
	for f in range(n + 1):
		u = f / n
		i = max(k for k in range(len(stops) - 1) if stops[k] <= u + 1e-9)
		a, b = stops[i], stops[i + 1]
		out.append(_sample(arr, n * (a + (b - a) * min(1.0, max(0.0, (u - a) / (b - a))) ** gamma)))
	return out


def loosen_body(action, kind, free_hand=()):
	"""Re-time the body channels of an action (see above). `free_hand`: the empty hand's control names, if any."""
	lo, hi = (int(round(v)) for v in action.frame_range)
	if hi - lo < 3:
		return
	groups = {}
	for fc in channelbag(action).fcurves:
		m = fc.data_path.split('"')
		if len(m) < 3:
			continue
		bone, prop = m[1], fc.data_path.rsplit(".", 1)[-1]
		part = bone if bone in LOOSE_STRIKE else ("hand" if bone in free_hand and (bone.startswith("ik_hand_") or bone.startswith("pole_elbow_")) else None)
		if part is not None and prop in ("location", "rotation_quaternion"):
			groups.setdefault((bone, prop, part), {})[fc.array_index] = fc
	frames = list(range(lo, hi + 1))
	for (bone, prop, part), fcs in groups.items():
		if len(fcs) != (4 if prop == "rotation_quaternion" else 3):
			continue
		rows = [[fcs[i].evaluate(f) for i in sorted(fcs)] for f in frames]
		if prop == "rotation_quaternion":
			ref = Quaternion(rows[0]).normalized()
			arr, prev = [], None
			for r in rows:
				q = ref.conjugated() @ Quaternion(r).normalized()
				if prev is not None and prev.dot(q) < 0:
					q.negate()
				prev = q
				arr.append(Vector(q.to_exponential_map()))
		else:
			arr = [Vector(r) for r in rows]
		if max((a - arr[0]).length for a in arr) < 1e-5:
			continue                                         # this part never moves in the clip
		out = _spring(arr, *LOOSE_STRIKE[part]) if kind == "strike" else _warp(arr, LOOSE_WIND[part])
		if prop == "rotation_quaternion":
			vals, prev = [], None
			for o in out:
				q = ref @ Quaternion(o)
				if prev is not None and prev.dot(q) < 0:
					q.negate()
				prev = q
				vals.append(tuple(q))
		else:
			vals = [tuple(o) for o in out]
		for n, i in enumerate(sorted(fcs)):
			fc = fcs[i]
			while len(fc.keyframe_points):
				fc.keyframe_points.remove(fc.keyframe_points[0], fast=True)
			fc.keyframe_points.add(len(frames))
			for k, f in enumerate(frames):
				kp = fc.keyframe_points[k]
				kp.co = (f, vals[k][n])
				kp.interpolation = "LINEAR"
			fc.update()
	action["loose"] = kind


def loosen(rig, names):
	"""`loosen [clips]`: the pass on actions already in the rig file (hand-corrected poses are kept); once per action."""
	poser = Poser(rig)
	done = 0
	for a in sorted(bpy.data.actions, key=lambda a: a.name):
		kind = loose_kind(a.name)
		if kind is None or a.name not in CLIPS or (names and a.name not in names) or a.get("loose"):
			continue
		clip = CLIPS[a.name][0]()
		side = clip.get("side", "r")
		other = "l" if side == "r" else "r"
		def arm(sn):
			return {f"ik_hand_{sn}", f"pole_elbow_{sn}"} | {f"{f}_{i:02d}_{sn}" for f in FIST for i in (1, 2, 3)}
		armed = bool(clip.get("sword"))                      # fists: both hands are keyed by the body keys and keep their paths
		two = clip.get("off") is not None
		use_action(rig, a)
		loosen_body(a, kind, arm(other) if (armed and not two) else set())
		short = fix_hands(poser, a, (arm(side) | (arm(other) if two else set())) if armed else set(),
						floor=(other,) if (armed and not two) else ())
		print(f"[anims] {a.name}: loosened ({kind}), {short} hand keys put back in reach")
		done += 1
	poser.reset()
	print(f"[anims] loosened {done} clips")



# ------------------------------------------------------------------ actions
def channelbag(action):
	return action.layers[0].strips[0].channelbag(action.slots[0])


def use_action(rig, action):
	rig.animation_data_create()
	rig.animation_data.action = action
	rig.animation_data.action_slot = action.slots[0]
	lo, hi = action.frame_range
	bpy.context.scene.frame_start, bpy.context.scene.frame_end = int(round(lo)), int(round(hi))


def strike_blow(grips, blades, last):
	"""The frame a strike's blow lands on: where the blade tip's fast stretch ends (each thirtieth at least 60% of the
	fastest one), the frame after that stretch's last step. elbow_check reads the blow the same way from the export."""
	tips = [hermite(grips, (f - 1) / pm.FPS) + hermite(blades, (f - 1) / pm.FPS).normalized() * 0.8 for f in range(1, last + 1)]
	sp = [(tips[i + 1] - tips[i]).length for i in range(len(tips) - 1)]
	if not sp:
		return None
	i = max(range(len(sp)), key=lambda i: sp[i])
	peak = sp[i]
	while i + 1 < len(sp) and sp[i + 1] >= 0.6 * peak:
		i += 1
	return i + 2


def blockout(rig, names, force):
	poser = Poser(rig)
	for name in RETIRED:
		if bpy.data.actions.get(name) is not None:
			bpy.data.actions.remove(bpy.data.actions[name])
		for ext in (".fbx", ".blend", ".fbx.meta"):
			path = os.path.join(ANIM_DIR, f"player@{name}{ext}")
			if os.path.exists(path):
				os.remove(path)
	for name in names:
		keys, loop, fade = CLIPS[name]
		old = bpy.data.actions.get(name)
		if old is not None:
			if not force:
				print(f"[anims] {name}: already in the rig file, left alone (--force to overwrite)")
				continue
			bpy.data.actions.remove(old)
		rig.animation_data_create()
		action = bpy.data.actions.new(name)
		action.use_fake_user = True
		action["loop"], action["fade"] = bool(loop), float(fade)
		rig.animation_data.action = action
		rig.animation_data.action_slot = action.slots.new(id_type="OBJECT", name=rig.name)
		poser.prev_q, poser.prev_arm, poser.wrist_log = {}, {}, {}
		poser.grip_pose = (grip_set(name) or GRIP_SETS["onehand_"])["pose"]
		clip = keys()
		side = clip.get("side", "r")
		other = "l" if side == "r" else "r"
		off = clip.get("off")                               # the other hand's place along the shaft: metres, or (time, metres) keys
		lean = clip.get("lean", 15.0)

		def off_at(t):
			if not isinstance(off, (list, tuple)):
				return off
			if t <= off[0][0]:
				return off[0][1]
			for (t0, v0), (t1, v1) in zip(off, off[1:]):
				if t <= t1:
					return v0 + (v1 - v0) * (t - t0) / max(1e-6, t1 - t0)
			return off[-1][1]
		path = clip.get("sword") or []
		def arm(sn):
			return {f"ik_hand_{sn}", f"pole_elbow_{sn}"} | {f"{f}_{i:02d}_{sn}" for f in FIST for i in (1, 2, 3)}
		weapon = (arm(side) | (arm(other) if off is not None else set())) if path else set()
		for t, k in clip["body"]:
			frame = 1 + int(round(t * pm.FPS))
			bpy.context.scene.frame_set(frame)
			poser.apply(k)
			poser.key(frame, skip=weapon)
		if loose_kind(name):                          # the body overlaps and follows through before the weapon hand is solved on it
			loosen_body(action, loose_kind(name), arm(other) if (path and off is None) else set())
		grips = [(t, Vector(g)) for t, g, _, _ in path]
		blades = [(t, Vector(b).normalized()) for t, _, b, _ in path]
		# a hand-keyed swing (Mark's Animation Stepper keys): the elbow leans toward his elbow handles and the edge turns
		# the way his keys turn it, both filled in smoothly between the keys, in place of the cut's travelling edge
		elbow_pts = [(t, Vector(o["elbow_at"])) for t, _, _, o in path if "elbow_at" in o]
		keyed_edges = [(t, Vector(o["edge"]).normalized()) for t, _, _, o in path if "edge" in o] if clip.get("edge_keys") else []
		first, last = 1, (1 + int(round(path[-1][0] * pm.FPS))) if path else 0
		d0, d1 = clip.get("dense", (9e9, -9e9))
		worst = 0.0
		led = None                                             # the way a cut's edge last led
		# a one-handed blade's strike (sword or dagger, not a fist or a two-handed shaft): every frame after the blow keyed, the arm kept long
		after_blow = off is None and d1 > 0 and name.split("_")[0] in ("onehand", "dagger")
		T = STRIKE_TUNE if after_blow else None
		poser.tune = T
		if "_wind_" in name:                                   # a wind-up's cocked frames: the light's (LIGHT_AT) to the end
			poser.cocked = (first + int(round((last - first) * tables.LIGHT_AT)), last)
		else:                                                  # a strike opens on the wind-up's cocked pose
			poser.cocked = (first, COCKED_FRAMES) if d1 > 0 else None
		blow = strike_blow(grips, blades, last) if T else None
		# from two frames before the blow the arm is kept long (HELD_FOLDED; the backhand longer, STRIKE_TUNE held_l)
		floor_from = (blow - 2) / pm.FPS if blow else d1
		# (Mark 2026-12-18, the forehand: "At contact the arm should be long (elbow nearly straight), fist well out in front"):
		# the forehand has its own floor too (held_r, eased off early by held_fade_r: its finish folds across the front)
		held_side = name[-1] if (T and name.startswith("onehand_") and name[-2:] in ("_l", "_r")) else None
		held = T[f"held_{held_side}"] if held_side else HELD_FOLDED
		fade = T.get(f"held_fade_{held_side}") if held_side else None
		def held_at(t):                                      # the held length, eased off over the end of a backhand's recovery
			if fade is None or not blow:
				return held
			a, b = (blow - 1) / pm.FPS, (last - 1) / pm.FPS
			start = a + (b - a) * fade
			if t <= start or b <= start:
				return held
			x = min(1.0, (t - start) / (b - start))
			return held * (1.0 - x * x * (3.0 - 2.0 * x))
		side_cut = bool(T and blow and name.startswith("onehand_") and name[-2:] in ("_l", "_r"))
		solved = []                                            # (frame, t, elbow hint, hint point, hint weight, arm before)
		# a strike's fast stretch is solved and keyed every quarter frame: the game bakes strikes at STRIKE_BAKE_FPS (120), and
		# between whole-frame keys the hand control turned 100+ deg while the arm's IK swung the elbow round with it (the
		# 0.8.3793 wrist check: forearm 110 deg palm-down to 175 palm-up between frames 4.25 and 4.75 of the left cut)
		steps = []
		for frame in range(first, last + 1):
			steps.append(float(frame))
			if frame < last and d0 - 1e-6 <= (frame - 1) / pm.FPS <= d1 + 1e-6:
				steps += [frame + 0.25, frame + 0.5, frame + 0.75]
		for frame in steps:
			t = (frame - 1) / pm.FPS
			whole = int(frame)
			bpy.context.scene.frame_set(whole, subframe=frame - whole)
			bpy.context.view_layer.update()
			if not (d0 - 1e-6 <= t <= d1 + 1e-6) and (whole - first) % 3 and frame != last and not (after_blow and t > d1):
				# between the keyed frames the controls glide; a nearly straight arm needs its own key or it falls short
				far = (hermite(grips, t) - poser.pb[f"upperarm_{side}"].head).length > 0.86 * (UPPER + FORE)
				if not far and off is None:
					continue
			poser.refresh_body()
			row = max((r for r in path if r[0] <= t + 1e-6), key=lambda r: r[0])
			nxt = min((r for r in path if r[0] >= t - 1e-6), key=lambda r: r[0], default=path[-1])
			opts = nxt[3] if abs(nxt[0] - t) < abs(row[0] - t) else row[3]
			exact = opts.get("edge") if min(abs(nxt[0] - t), abs(row[0] - t)) < 0.5 / pm.FPS else None
			firm = 0.5
			if clip.get("cut") and d0 - 1e-6 <= t <= d1 + 1e-6:  # a cut: the edge faces the way the blade is travelling, all the way through
				h = 0.5 / pm.FPS
				going = (hermite(grips, t + h) + hermite(blades, t + h).normalized() * 0.6) - (hermite(grips, t - h) + hermite(blades, t - h).normalized() * 0.6)
				if going.length > 0.004:
					exact, firm = going, 2.0
					led = going.copy()
			elif clip.get("cut") and led is not None and t <= clip.get("edge_until", path[-2][0]) + 1e-6:
				exact, firm = led, 2.0                             # the follow-through keeps the edge where the cut left it: no roll onto the flat
			if len(keyed_edges) > 1 and keyed_edges[0][0] - 1e-6 <= t <= keyed_edges[-1][0] + 1e-6:
				bl = hermite(blades, t).normalized()
				ke = hermite(keyed_edges, t)
				ke = ke - bl * ke.dot(bl)
				if ke.length > 1e-4:
					exact, firm = ke.normalized(), clip["edge_keys"]
			pt = hermite(elbow_pts, t) if len(elbow_pts) > 1 and elbow_pts[0][0] - 1e-6 <= t <= elbow_pts[-1][0] + 1e-6 else None
			hw = clip.get("elbow_weight", 0.6) if pt is not None else 0.6
			give_deg, plane = None, None
			if T and blow and t > (blow - 1 + T["after_lag"]) / pm.FPS:
				give_deg = T["give_after"]                       # past the blow the blade may lag further: the follow-through is the arm's
				if exact is not None:
					firm = min(firm, T["firm_after"])
			if T:                                              # the swing's plane: the blade's own sweep, or the cut's lead
				h = 0.5 / pm.FPS
				b0 = hermite(blades, t).normalized()
				dv = hermite(blades, t + h).normalized() - hermite(blades, t - h).normalized()
				n = b0.cross(dv) if dv.length > 0.02 else (b0.cross(led) if (clip.get("cut") and led is not None) else None)
				plane = n.normalized() if (n is not None and n.length > 1e-4) else None
			before = poser.prev_arm.get(side)
			lv = side_cut and (blow - T["level_from"]) / pm.FPS - 1e-6 <= t <= blow / pm.FPS + 1e-6
			bend = poser.weapon_hand(side, hermite(grips, t), hermite(blades, t), exact, opts.get("elbow"), lean, firm,
									hint_point=pt, hint_weight=hw, give_deg=give_deg, plane=plane, level=lv)
			if after_blow and t > floor_from + 1e-6:
				# the sword arm stays long enough on the way back: the grip moves out along the shoulder-wrist line
				bpy.context.view_layer.update()
				sh = poser.pb[f"upperarm_{side}"].head
				wr = poser.pb[f"hand_{side}"].head
				if 1e-6 < (wr - sh).length < held_at(t) - 0.004:
					push = (wr - sh).normalized() * (held_at(t) - (wr - sh).length)
					if before is not None:                     # the second solve turns on from the last frame, not the first try
						poser.prev_arm[side] = before
					bend = poser.weapon_hand(side, hermite(grips, t) + push, hermite(blades, t), exact, opts.get("elbow"), lean,
											firm, hint_point=pt, hint_weight=hw, give_deg=give_deg, plane=plane, level=lv)
			if T:
				solved.append((frame, t, opts.get("elbow"), pt, hw, before))
			worst = max(worst, bend)
			poser.grip(side)
			if off is not None:                                # the other hand holds the shaft where the weapon really is
				bpy.context.view_layer.update()
				g = poser.pb[f"grip_{side}"].matrix
				shaft = g.to_3x3().col[1].normalized()
				s = 1.0 if other == "l" else -1.0
				poser.weapon_hand(other, g.translation + shaft * off_at(t), shaft, g.to_3x3().col[2], (s * 0.6, 0.4, -0.7), lean,
										give=False)
				if poser.short.length > 0.002:                # the other arm is too short: the weapon comes over to it
					pull = poser.short.copy()
					poser.weapon_hand(side, hermite(grips, t) - pull, hermite(blades, t), exact, opts.get("elbow"), lean, firm,
									hint_point=pt, hint_weight=hw)
					bpy.context.view_layer.update()
					g = poser.pb[f"grip_{side}"].matrix
					shaft = g.to_3x3().col[1].normalized()
					poser.weapon_hand(other, g.translation + shaft * off_at(t), shaft, g.to_3x3().col[2], (s * 0.6, 0.4, -0.7), lean,
										give=False)
				poser.curl(other, 1.0)
			poser.key(frame, only=weapon)
		if T and blow and T.get("settle"):
			hold_f = (1.0 + clip.get("edge_until", 0.0) * pm.FPS) if (T.get("settle_hold_l") and name.startswith("onehand_")
																		and name.endswith("_l")) else None
			worst = max(worst, settle_after_blow(poser, side, solved, blow, last, lean, weapon, held_at, hold_f))
		if T and blow and T.get("smooth"):
			worst = max(worst, smooth_strike(poser, side, solved, blow, lean, weapon, held_at, blades,
											side_cut=bool(name.startswith("onehand_") and name[-2:] in ("_l", "_r"))))
		poser.tune = None
		poser.cocked = None
		short = fix_hands(poser, action, weapon, floor=(other,) if (path and off is None) else ())
		if short:
			print(f"[anims] {name}: {short} hand keys added between the keys (arm too short, or a hand passing through the body)")
		if loop:                                               # a loop closes on its first key, and stays smooth across it
			for fc in channelbag(action).fcurves:
				fc.modifiers.new("CYCLES")
		print(f"[anims] {name}: blocked out, {len(clip['body'])} body keys, sword path {len(path)} rows, "
			f"wrist past its limit at a key by {worst:0.0f} deg at most")
		for sn, log in sorted(poser.wrist_log.items()):
			print(f"[wrist] {name} {sn}: flex {log['flex']:.0f}/{WRIST_MAX['flex']:.0f} back {log['ext']:.0f}/{WRIST_MAX['ext']:.0f} "
				f"thumb-side {log['radial']:.0f}/{WRIST_MAX['radial']:.0f} pinky-side {log['ulnar']:.0f}/{WRIST_MAX['ulnar']:.0f} "
				f"palm-down {log['pron']:.0f}/{WRIST_MAX['pron']:.0f} palm-up {log['sup']:.0f}/{WRIST_MAX['sup']:.0f} "
				f"blade tilted {log['tilt']:.0f} deg, past a limit {log['over']:.0f} deg")
	poser.reset()


def settle_after_blow(poser, side, solved, blow, last, lean, weapon, held_at, hold_f=None):
	"""Second pass over a one-handed blade strike's follow-through and recovery (Mark 2026-12-17: the backhand "snaps in the
	last last few ms, like the sword just randomly rotates ... The sword also seriously jiggles at the end of the
	animation"). The first pass's blade, from the frame after the blow to the end, is smoothed (a frame that flips or rocks
	is pulled onto its neighbours' line) and retimed to ease out onto the guard (fast as it leaves the follow-through,
	slowing to a stop on the last frame); then each of those frames is solved again with that blade and edge as the drawn
	ones, held close, the hand where the first pass put the grip. With `hold_f` (the backhand, STRIKE_TUNE settle_hold_l)
	the frames up to the held follow-through keep their own (smoothed) blade and only the way back to on guard is eased.
	Tools/arm_audit/solve_replica.py settle_after_blow is the same pass run outside Blender."""
	T = STRIKE_TUNE
	pb = poser.pb
	idx = [i for i, k in enumerate(solved) if k[0] >= blow + 1 - 1e-6]
	if len(idx) < 4:
		return 0.0
	grips, qs = [], []
	for i in idx:
		frame = solved[i][0]
		bpy.context.scene.frame_set(int(frame), subframe=frame - int(frame))
		bpy.context.view_layer.update()
		g = pb[f"grip_{side}"].matrix
		g3 = g.to_3x3()
		b, e = g3.col[1].normalized(), g3.col[2].normalized()
		grips.append(g.translation.copy())
		qs.append(Matrix((b.cross(e), b, e)).transposed().to_quaternion())
	for j in range(1, len(qs)):                                  # one hemisphere, so the slerps take the short way round
		if qs[j].dot(qs[j - 1]) < 0.0:
			qs[j].negate()
	for _ in range(int(T["settle_smooth"])):
		qs = [qs[0]] + [qs[j].slerp(qs[j - 1].slerp(qs[j + 1], 0.5), 0.5) for j in range(1, len(qs) - 1)] + [qs[-1]]
	frames = [solved[i][0] for i in idx]
	cum = [0.0]                                                  # degrees of turn along the smoothed keys
	for j in range(1, len(qs)):
		cum.append(cum[-1] + 2.0 * math.degrees(math.acos(min(1.0, abs(qs[j - 1].dot(qs[j]))))))
	total, span = cum[-1], frames[-1] - frames[0]
	j0, f0, c0 = 0, frames[0], 0.0
	if hold_f is not None:                                       # the backhand's follow-through keeps its own timing
		j0 = max([jj for jj, f in enumerate(frames) if f <= hold_f + 1e-6] or [0])
		f0, c0 = frames[j0], cum[j0]
	targets = []
	for j, f in enumerate(frames):                               # the same path walked on an ease-out clock
		if 0 < j0 and j <= j0:
			targets.append(qs[j])
			continue
		x = (f - f0) / (frames[-1] - f0) if frames[-1] > f0 else 1.0
		want = c0 + math.sin(x * math.pi * 0.5) * (total - c0)
		k = max([jj for jj in range(len(cum) - 1) if cum[jj] <= want + 1e-9] or [0])
		seg = cum[k + 1] - cum[k]
		u = (want - cum[k]) / seg if seg > 1e-9 else 0.0
		targets.append(qs[k].slerp(qs[k + 1], max(0.0, min(1.0, u))))
	was = dict(T)
	T.update(give=T["settle_give"], tilt_w=T["settle_tilt_w"], plane_w=0.0)
	poser.prev_arm[side] = solved[idx[0]][5]                     # the arm as it stood before the frame after the blow
	worst = 0.0
	try:
		for j, i in enumerate(idx):
			frame, t, hint, pt, hw, _ = solved[i]
			bpy.context.scene.frame_set(int(frame), subframe=frame - int(frame))
			bpy.context.view_layer.update()
			poser.refresh_body()
			mq = targets[j].to_matrix()
			bl, ed = mq.col[1].normalized(), mq.col[2].normalized()
			before = poser.prev_arm.get(side)
			bend = poser.weapon_hand(side, grips[j], bl, ed, hint, lean, T["settle_edge"], hint_point=pt, hint_weight=hw)
			bpy.context.view_layer.update()
			sh, wr = pb[f"upperarm_{side}"].head, pb[f"hand_{side}"].head
			if 1e-6 < (wr - sh).length < held_at(t) - 0.004:     # the arm stays as long as the first pass held it
				push = (wr - sh).normalized() * (held_at(t) - (wr - sh).length)
				if before is not None:
					poser.prev_arm[side] = before
				bend = poser.weapon_hand(side, grips[j] + push, bl, ed, hint, lean, T["settle_edge"], hint_point=pt,
										hint_weight=hw)
			worst = max(worst, bend)
			poser.grip(side)
			poser.key(frame, only=weapon)
	finally:
		T.clear()
		T.update(was)
	return worst


def smooth_strike(poser, side, solved, blow, lean, weapon, held_at, blades, side_cut=False):
	"""Whole-strike smoothing (STRIKE_TUNE smooth, Mark 2026-12-17 "perfect it so it's nice and smooth"): the keyed hand's
	place and turn and the elbow's side, on every key the strike solved, are smoothed over time, the arm is solved again
	holding that hand, and a last smoothing steps back wherever it would take the wrist past WRIST_MAX. The first and last
	keys stay (the wind-up hands over on the first, the guard on the last). Tools/arm_audit/solve_replica.py
	smooth_strike is the same pass run outside Blender."""
	T = STRIKE_TUNE
	pb = poser.pb
	in_hand = (poser.rest[f"hand_{side}"].inverted() @ poser.rest[f"grip_{side}"]).to_3x3()
	frames = sorted({k[0] for k in solved})
	info = {k[0]: k for k in solved}
	if len(frames) < 4:
		return 0.0

	def goto(frame):
		bpy.context.scene.frame_set(int(frame), subframe=frame - int(frame))
		bpy.context.view_layer.update()

	def read():
		P, Q, O, SH = [], [], [], []
		for f in frames:
			goto(f)
			m = pb[f"ik_hand_{side}"].matrix
			sh = pb[f"upperarm_{side}"].head.copy()
			w = pb[f"hand_{side}"].head
			axis = (w - sh).normalized()
			o = pb[f"forearm_{side}"].head - sh
			o = o - axis * o.dot(axis)
			P.append(m.translation.copy())
			Q.append(m.to_quaternion())
			O.append(o.normalized() if o.length > 1e-6 else axis.orthogonal().normalized())
			SH.append(sh)
		return P, Q, O, SH

	def ring(sh, wrist):
		line = wrist - sh
		dist = min(line.length, UPPER + FORE - 0.002)
		axis = line.normalized()
		x = (UPPER * UPPER - FORE * FORE + dist * dist) / (2 * dist)
		rad = math.sqrt(max(1e-8, UPPER * UPPER - x * x))
		return sh + axis * x, axis, rad, sh + axis * dist

	def elbow_of(sh, wrist, o):
		c, axis, rad, w = ring(sh, wrist)
		o = o - axis * o.dot(axis)
		o = o.normalized() if o.length > 1e-6 else axis.orthogonal().normalized()
		return c + o * rad, o, w

	def over(sh, p, q, o):
		elbow, o, w = elbow_of(sh, p, o)
		return wrist_over(*poser.wrist_angles(side, q.to_matrix(), w, elbow, o))

	SH = read()[3]

	def level(Q, lo=0):
		"""A side cut's blade within level_tol of the drawn blade's height at the blow, eased in and out."""
		if not side_cut or not T.get("level_w"):
			return
		fe, tol = T["level_feather"], T["level_tol"]
		for i in range(len(Q)):
			f = frames[lo + i]
			if f < blow - fe or f > blow + fe:
				continue
			wgt = 1.0 - abs(f - blow) / fe
			bl = (Q[i].to_matrix() @ in_hand).col[1].normalized()
			el = math.degrees(math.asin(max(-1.0, min(1.0, bl.z))))
			want = math.degrees(math.asin(max(-1.0, min(1.0, hermite(blades, (f - 1) / pm.FPS).normalized().z))))
			if abs(el - want) <= tol:
				continue
			tgt = el - (el - want - math.copysign(tol, el - want)) * wgt
			flat = Vector((bl.x, bl.y, 0.0))
			if flat.length < 1e-6:
				continue
			z = math.sin(math.radians(tgt))
			Q[i] = bl.rotation_difference(flat.normalized() * math.sqrt(max(0.0, 1.0 - z * z)) + Vector((0.0, 0.0, z))) @ Q[i]

	def hold(P, lo=0):
		"""From the frame before the blow the arm stays as long as the first pass held it."""
		for i in range(len(P)):
			f = frames[lo + i]
			if f <= blow - 1 + 1e-6:
				continue
			d = P[i] - SH[lo + i]
			h = held_at((f - 1) / pm.FPS)
			if 1e-6 < d.length < h - 0.004:
				P[i] = SH[lo + i] + d.normalized() * h

	def passes(P, Q, O, n, lo=0, fix=None):
		fr = frames[lo:lo + len(P)]
		k, h0 = T["smooth_k"], T["smooth_h"]
		for _ in range(int(n)):
			P2, Q2, O2 = P[:], Q[:], O[:]
			for i in range(1, len(P) - 1):
				a, b = fr[i] - fr[i - 1], fr[i + 1] - fr[i]
				x = a / (a + b)
				kk = k * min(1.0, (h0 / max(a, b)) ** 2)
				P2[i] = P[i].lerp(P[i - 1].lerp(P[i + 1], x), kk)
				Q2[i] = Q[i].slerp(Q[i - 1].slerp(Q[i + 1], x), kk)
				O2[i] = O[i].lerp(O[i - 1].lerp(O[i + 1], x), kk).normalized()
			P[:], Q[:], O[:] = P2, Q2, O2
			if fix:
				fix(P, Q, O)
			level(Q, lo)
			hold(P, lo)

	def post(P, Q, O):
		lo = min((i for i, f in enumerate(frames) if f >= blow + T["smooth_post_from"] - 1e-6), default=None)
		if lo is None or len(frames) - lo < 3 or not T["smooth_post"]:
			return
		p, q, o = P[lo:], Q[lo:], O[lo:]
		passes(p, q, o, T["smooth_post"], lo)
		P[lo:], Q[lo:], O[lo:] = p, q, o

	def write(P, Q, O):
		for i, f in enumerate(frames):
			goto(f)
			m = Q[i].to_matrix().to_4x4()
			m.translation = P[i]
			poser.control(f"ik_hand_{side}", m)
			elbow, o, _ = elbow_of(SH[i], P[i], O[i])
			poser.settle_pole(side, elbow, o)
			poser.key(f, only=weapon)

	P, Q, O, _ = read()
	passes(P, Q, O, T["smooth_passes"])
	post(P, Q, O)
	worst = 0.0
	was = dict(T)
	try:
		for rnd in range(int(T["smooth_rounds"])):
			if rnd:
				P, Q, O, _ = read()
				passes(P, Q, O, T["smooth_mid"])
				post(P, Q, O)
			T.update(give=T["smooth_give"], tilt_w=T["smooth_tilt_w"], plane_w=0.0)
			poser.prev_arm[side] = None
			for i, f in enumerate(frames):
				goto(f)
				poser.refresh_body()
				g = Q[i].to_matrix().to_4x4()
				g.translation = P[i]
				g3 = (g.to_3x3() @ in_hand)
				grip = (g @ (poser.rest[f"hand_{side}"].inverted() @ poser.rest[f"grip_{side}"])).translation
				_, t, hint, pt, hw, _ = info[f]
				lv = side_cut and (blow - T["level_from"]) / pm.FPS - 1e-6 <= t <= blow / pm.FPS + 1e-6
				bend = poser.weapon_hand(side, grip, g3.col[1].normalized(), g3.col[2].normalized(), hint, lean,
										T["smooth_edge"], hint_point=pt, hint_weight=hw, level=lv)
				if rnd == int(T["smooth_rounds"]) - 1:
					worst = max(worst, bend)
				poser.grip(side)
				poser.key(f, only=weapon)
			T.clear()
			T.update(was)
	finally:
		T.clear()
		T.update(was)
	P, Q, O, _ = read()
	ref = (P[:], Q[:], O[:])
	w = T["smooth_wrist"]

	def step_back(P, Q, O):
		for i in range(len(P)):
			if over(SH[i], P[i], Q[i], O[i]) > 0.0:
				P[i] = P[i].lerp(ref[0][i], w)
				Q[i] = Q[i].slerp(ref[1][i], w)
				O[i] = O[i].lerp(ref[2][i], w).normalized()

	passes(P, Q, O, T["smooth_after"], fix=step_back)
	write(P, Q, O)
	return worst


def _mix(a, b, x):
	"""Between two transforms: the place in a straight line, the turn the short way round."""
	m = a.to_quaternion().slerp(b.to_quaternion(), x).to_matrix().to_4x4()
	m.translation = a.translation.lerp(b.translation, x)
	return m


def cock(rig, names):
	"""Ends a wind-up's weapon arm on the first frame of the strikes it leads into (Mark 2026-12-09: the bone sword's teeth
	sat sideways through the whole wind-up and rolled over at the release). `<set>_wind_<d>` takes the weapon hand and its
	elbow from the first frame of `<set>_light_<d>` at the light's cocked frame (tables.LIGHT_AT of the clip) and of
	`<set>_heavy_<d>` on its last frame; from on guard (half the clip) the hand turns there about the hilt. Only those
	two controls change, and only in the second half: the body, the off hand and the first half stay as keyed.
	Works on the actions in the rig file (the source of truth); run again it changes nothing."""
	for name in names:
		kind, d = name.split("_wind_")
		wind = bpy.data.actions[name]
		side = CLIPS[name][0]().get("side", "r")
		ik, pole = rig.pose.bones[f"ik_hand_{side}"], rig.pose.bones[f"pole_elbow_{side}"]
		ends = []
		for strike in (bpy.data.actions[f"{kind}_light_{d}"], bpy.data.actions[f"{kind}_heavy_{d}"]):
			use_action(rig, strike)
			bpy.context.scene.frame_set(int(round(strike.frame_range[0])))
			bpy.context.view_layer.update()
			ends.append((ik.matrix.copy(), pole.matrix.translation.copy()))
		use_action(rig, wind)
		lo, hi = (int(round(v)) for v in wind.frame_range)
		guard, light = lo + int(round((hi - lo) * 0.5)), lo + int(round((hi - lo) * tables.LIGHT_AT))
		was = {}
		for f in range(guard, hi + 1):
			bpy.context.scene.frame_set(f)
			bpy.context.view_layer.update()
			was[f] = (ik.matrix.copy(), pole.matrix.translation.copy())
		same = Matrix.Identity(4)
		turn_l, turn_h = was[light][0].inverted() @ ends[0][0], was[hi][0].inverted() @ ends[1][0]
		move_l, move_h = ends[0][1] - was[light][1], ends[1][1] - was[hi][1]
		ease = lambda x: x * x * (3.0 - 2.0 * x)
		poser = Poser(rig)
		last_q, rolled = None, 0.0
		for f in range(guard, hi + 1):
			if f <= light:
				x = ease((f - guard) / max(1, light - guard))
				turn, move = _mix(same, turn_l, x), move_l * x
			else:
				x = ease((f - light) / max(1, hi - light))
				turn, move = _mix(turn_l, turn_h, x), move_l.lerp(move_h, x)
			basis = ik.bone.matrix_local.inverted() @ (was[f][0] @ turn)
			pole.location = (pole.bone.matrix_local.inverted() @ Matrix.Translation(was[f][1] + move)).translation
			if f not in (guard, light, hi):
				basis, rolled = cock_roll(rig, poser, side, ik, basis, f, rolled)
			else:
				rolled = 0.0
			q = basis.to_quaternion()
			if last_q is not None and q.dot(last_q) < 0.0:
				q.negate()
			last_q = q.copy()
			ik.location, ik.rotation_quaternion = basis.translation, q
			pole.location = (pole.bone.matrix_local.inverted() @ Matrix.Translation(was[f][1] + move)).translation
			ik.keyframe_insert("location", frame=f)
			ik.keyframe_insert("rotation_quaternion", frame=f)
			pole.keyframe_insert("location", frame=f)
		print(f"[anims] {name}: weapon arm turned onto the cocked frames from frame {guard} "
			f"(light at {light}: {math.degrees(turn_l.to_quaternion().angle):0.0f} deg, heavy at {hi}: {math.degrees(turn_h.to_quaternion().angle):0.0f} deg)")


def cock_roll(rig, poser, sn, ik, basis, f, last=0.0):
	"""cock's in-between frames: the hand control mixed from on guard to the cocked frames can pass through a wrist
	bent hard sideways or a forearm turned past its stop (dagger_wind_up: ulnar 54 halfway between the light's and the
	heavy's cocked frames). The weapon keeps its line; only its roll about the blade changes, by the least that brings the
	wrist back toward relaxed (wrist_cost, a degree of roll costing like 0.4 of a degree of wrist, and a degree off the last
	frame's roll like 1.5, so the blade never pops between frames). Returns the basis and its roll."""
	pb = rig.pose.bones
	grip = pb[f"grip_{sn}"]
	r = poser.rest
	u = r[f"forearm_{sn}"].translation - r[f"upperarm_{sn}"].translation
	fo = r[f"hand_{sn}"].translation - r[f"forearm_{sn}"].translation
	hinge = (r[f"upperarm_{sn}"].to_3x3().inverted() @ u.cross(fo)).normalized()

	pole = pb[f"pole_elbow_{sn}"]
	pole_at = pole.location.copy()

	def measure(b):
		bpy.context.scene.frame_set(f)                     # (re-reads the keys: the controls are set again after it)
		ik.location, ik.rotation_quaternion, pole.location = b.translation, b.to_quaternion(), pole_at
		bpy.context.view_layer.update()
		w, el = pb[f"hand_{sn}"].head, pb[f"forearm_{sn}"].head
		out = (w - el).normalized().cross(pb[f"upperarm_{sn}"].matrix.to_3x3() @ hinge).normalized()
		fl, dv, tn = poser.wrist_angles(sn, pb[f"hand_{sn}"].matrix.to_3x3(), w, el, out)
		return wrist_cost(fl, dv, tn), grip.matrix.copy()

	base, gm = measure(basis)
	best = (base + (1.5 * last) ** 2, 0.0, basis)
	if base > 1e-3 or last:
		axis, at = gm.to_3x3().col[1].normalized(), gm.translation
		world = ik.bone.matrix_local @ basis
		for deg in range(-70, 71, 5):
			if deg == 0:
				continue
			spin = Matrix.Translation(at) @ Matrix.Rotation(math.radians(deg), 4, axis) @ Matrix.Translation(-at)
			b = ik.bone.matrix_local.inverted() @ (spin @ world)
			c = measure(b)[0] + (0.4 * deg) ** 2 + (1.5 * (deg - last)) ** 2
			if c < best[0]:
				best = (c, deg, b)
	pole.location = pole_at
	return best[2], best[1]


def grip_set(name):
	"""The GRIP_SETS entry of a weapon clip, or None."""
	return next((v for k, v in GRIP_SETS.items() if name.startswith(k)), None)


def grip_quats(poser, sn, pose):
	"""bone -> rotation for a GRIP_SETS pose: each joint's curl, the first joint also spread (local Z) and twist (local Y)."""
	out = {}
	for f, (c1, c2, c3, spread, twist) in pose.items():
		for i, deg in enumerate((c1, c2, c3), start=1):
			name = f"{f}_{i:02d}_{sn}"
			q = Quaternion((1, 0, 0), math.radians(deg) * poser.curl_sign[name])
			if i == 1:
				q = Quaternion((0, 0, 1), math.radians(spread)) @ Quaternion((0, 1, 0), math.radians(twist)) @ q
			out[name] = q
	return out


def regrip(rig, names):
	"""Every weapon clip (GRIP_CLIPS; or the clips / prefixes named) holds its handle as GRIP_SETS says: the right hand's
	finger keys rewritten to the set's pose and grip_r keyed at the set's offset in the hand: the weapon moves that much
	(a centimetre at most) with the right hand as keyed. Each action remembers the offset it carries (action["grip_offset"]): run again it changes nothing."""
	poser = Poser(rig)
	pb = rig.pose.bones
	ik, hand = pb["ik_hand_r"], pb["hand_r"]
	in_hand = (poser.rest["hand_r"].inverted() @ poser.rest["grip_r"]).to_3x3()
	done = 0
	for action in bpy.data.actions:
		if names:
			if not any(action.name == r or (r.endswith("*") and action.name.startswith(r[:-1])) for r in names):
				continue
		elif not action.name.startswith(GRIP_CLIPS):
			continue
		gs = grip_set(action.name)
		if gs is None:
			continue
		bag = channelbag(action)
		for name, q in grip_quats(poser, "r", gs["pose"]).items():
			path = f'pose.bones["{name}"].rotation_quaternion'
			for k in range(4):
				fc = bag.fcurves.find(path, index=k) or bag.fcurves.new(path, index=k, group_name=name)
				if not fc.keyframe_points:
					fc.keyframe_points.insert(action.frame_range[0], q[k])
				for kp in fc.keyframe_points:
					kp.co[1] = kp.handle_left[1] = kp.handle_right[1] = q[k]
				fc.update()
		was = Vector(tuple(action.get("grip_offset", (0.0, 0.0))))
		new = Vector(gs["offset"])
		step = new - was
		if step.length > 1e-7:
			use_action(rig, action)
			# the weapon moves with grip_r (a centimetre at most); the right hand stays as keyed (moved instead, the idle
			# carry's wrist went past WRIST_MAX), and on a two-handed shaft the left hand moves with the weapon
			moves = ["ik_hand_l"] if action.name.startswith(("spear_", "twohand_")) else []
			for ctl in moves:
				c = pb[ctl]
				locs = [bag.fcurves.find(f'pose.bones["{ctl}"].location', index=k) for k in range(3)]
				if not all(locs):
					print(f"[regrip] {action.name}: no {ctl} location keys, left as keyed")
					continue
				frames = sorted({round(kp.co[0], 4) for fc in locs for kp in fc.keyframe_points})
				shift = {}
				for fr in frames:
					whole = int(math.floor(fr))
					bpy.context.scene.frame_set(whole, subframe=fr - whole)
					bpy.context.view_layer.update()
					d = hand.matrix.to_3x3() @ in_hand @ Vector((step.x, 0.0, step.y))
					par = c.parent.matrix @ c.parent.bone.matrix_local.inverted() @ c.bone.matrix_local if c.parent else c.bone.matrix_local
					shift[fr] = par.to_3x3().inverted() @ d
				for k, fc in enumerate(locs):
					for kp in fc.keyframe_points:
						v = shift[round(kp.co[0], 4)][k]
						kp.co[1] += v
						kp.handle_left[1] += v
						kp.handle_right[1] += v
					fc.update()
			for k in range(3):
				path = 'pose.bones["grip_r"].location'
				fc = bag.fcurves.find(path, index=k) or bag.fcurves.new(path, index=k, group_name="grip_r")
				fc.keyframe_points.clear()
				v = (new.x, 0.0, new.y)[k]
				fc.keyframe_points.insert(action.frame_range[0], v).interpolation = "CONSTANT"
				fc.update()
			action["grip_offset"] = (new.x, new.y)
		done += 1
	print(f"[regrip] {done} clips")


_HANDLE = {"fails": [], "own": None}


def _hand_skin(rig):
	"""The body mesh and, per right-hand bone (hand_r and the fingers), the vertices it carries most."""
	if _HANDLE["own"] is None:
		body = next(o for o in bpy.data.objects if o.type == "MESH" and o.visible_get()
					and any(m.type == "ARMATURE" and m.object == rig for m in o.modifiers))
		names = {g.index: g.name for g in body.vertex_groups}
		want = {"hand_r"} | {f"{f}_{i:02d}_r" for f in FIST for i in (1, 2, 3)}
		own = {}
		for v in body.data.vertices:
			best = max(v.groups, key=lambda g: g.weight, default=None)
			if best is not None and names[best.group] in want:
				own.setdefault(names[best.group], []).append(v.index)
		_HANDLE["own"] = (body, own)
	return _HANDLE["own"]


def handle_check(rig, action):
	"""A weapon clip (GRIP_CLIPS), on its first frame (the hand's pose round the grip is the same on every frame): on the
	body mesh, no right-hand skin deeper inside the set's handle (GRIP_SETS radius round grip_r's +Y) than HANDLE_TOUCH, and
	the palm, each fingertip, the index and middle bases and the thumb's last two joints no further off its surface than
	HANDLE_GAP, and neighbouring fingers no further apart than HANDLE_GAP (Mark 2026-12-29: "Hold it like a cylinder in your hand, like a can of soda")."""
	gs = grip_set(action.name) if action.name.startswith(GRIP_CLIPS) else None
	if gs is None:
		return
	body, own = _hand_skin(rig)
	bpy.context.scene.frame_set(bpy.context.scene.frame_start)
	bpy.context.view_layer.update()
	ev = body.evaluated_get(bpy.context.evaluated_depsgraph_get())
	g = (rig.matrix_world @ rig.pose.bones["grip_r"].matrix).inverted() @ ev.matrix_world
	near, pts = {}, {}
	for name, ids in own.items():
		d = 9.0
		pts[name] = [g @ ev.data.vertices[i].co for i in ids]
		for q in pts[name]:
			if -0.06 < q.y < 0.07:
				d = min(d, math.hypot(q.x, q.z))
		near[name] = d
	apart = []                                             # the fingers lie side by side round it, not fanned out
	for a, b in (("index", "middle"), ("middle", "ring"), ("ring", "pinky")):
		other = pts[f"{b}_02_r"] + pts[f"{b}_03_r"]
		kd = KDTree(len(other))
		for i, p in enumerate(other):
			kd.insert(p, i)
		kd.balance()
		apart.append((min(kd.find(p)[2] for p in pts[f"{a}_02_r"] + pts[f"{a}_03_r"]), f"{a}-{b}"))
	wide = max(apart)
	R = gs["radius"]
	inside = min(near.items(), key=lambda kv: kv[1])
	touch = ["hand_r", "index_01_r", "middle_01_r", "thumb_02_r", "thumb_03_r"] + [f"{f}_03_r" for f in ("index", "middle", "ring", "pinky")]
	off = max(((n, near.get(n, 9.0)) for n in touch), key=lambda kv: kv[1])
	ok = inside[1] >= R - HANDLE_TOUCH and off[1] <= R + HANDLE_GAP and wide[0] <= HANDLE_GAP
	print(f"[handle-check] {action.name}: {'PASS' if ok else 'FAIL'} - handle {R * 100:0.2f} cm round: deepest {inside[0]} "
		f"{(R - inside[1]) * 1000:0.1f} mm in (at most {HANDLE_TOUCH * 1000:0.1f}), furthest {off[0]} {(off[1] - R) * 1000:0.1f} mm off "
		f"(at most {HANDLE_GAP * 1000:0.1f}), widest finger gap {wide[1]} {wide[0] * 1000:0.1f} mm")
	if not ok:
		_HANDLE["fails"].append(action.name)


def measure(rig, action):
	use_action(rig, action)
	pb = rig.pose.bones
	lo, hi = bpy.context.scene.frame_start, bpy.context.scene.frame_end
	worst, angles, off, steps, prev = 0.0, [], [], [], None
	for f in range(lo, hi + 1):
		bpy.context.scene.frame_set(f)
		bpy.context.view_layer.update()
		for sn, _ in pm.SIDES:
			worst = max(worst, (pb[f"hand_{sn}"].head - pb[f"ik_hand_{sn}"].head).length)
		g = pb["grip_r"].matrix
		blade = g.to_3x3().col[1].normalized()
		fore = (pb["hand_r"].head - pb["forearm_r"].head).normalized()
		angles.append(math.degrees(fore.angle(blade)))
		off.append(abs(math.degrees(math.asin(max(-1.0, min(1.0, fore.dot(g.to_3x3().col[0].normalized())))))))
		tip = g.translation + blade * 0.9
		if prev is not None:
			steps.append((tip - prev).length * 100)
		prev = tip
	print(f"[anims] {action.name}: frames {lo}-{hi}, worst hand reach error {worst * 100:0.1f} cm, "
		f"forearm-to-blade {min(angles):0.0f}-{max(angles):0.0f} deg, wrist flexed up to {max(off):0.0f} deg")
	print("         tip step per frame (cm): " + " ".join(f"{s:0.0f}" for s in steps))
	wrist_check(rig, action)
	elbow_check(rig, action)
	blade_check(rig, action)
	handle_check(rig, action)
	return worst


_WRIST = {}


def wrist_check(rig, action):
	"""Every quarter frame of the clip (a strike is baked at 120 keys a second), both arms: the wrist and forearm against
	WRIST_MAX, as a person's would go (Poser.wrist_angles), and the forearm's turn between two quarter frames.
	Prints one [wrist-check] line per clip and the worst moments; WRIST_FAILS collects the clips that fail."""
	if "poser" not in _WRIST:
		_WRIST["poser"] = Poser(rig)
		_WRIST["hinge"] = {}
		for sn, _ in pm.SIDES:                              # the elbow's hinge, fixed in the upper arm (the rig's IK keeps it)
			r = _WRIST["poser"].rest
			u = r[f"forearm_{sn}"].translation - r[f"upperarm_{sn}"].translation
			f = r[f"hand_{sn}"].translation - r[f"forearm_{sn}"].translation
			_WRIST["hinge"][sn] = (r[f"upperarm_{sn}"].to_3x3().inverted() @ u.cross(f)).normalized()
		_WRIST["fails"] = []
	poser, hinge = _WRIST["poser"], _WRIST["hinge"]
	pb = rig.pose.bones
	lo, hi = bpy.context.scene.frame_start, bpy.context.scene.frame_end
	bad, total, worst, prev, jump, plane = 0, 0, {}, {}, (0.0, None, None), 0.0
	for f in range(lo, hi + 1):
		for q in ((0.0, 0.25, 0.5, 0.75) if f < hi else (0.0,)):
			bpy.context.scene.frame_set(f, subframe=q)
			bpy.context.view_layer.update()
			for sn, _ in pm.SIDES:
				sh, el, w = pb[f"upperarm_{sn}"].head, pb[f"forearm_{sn}"].head, pb[f"hand_{sn}"].head
				fv = (w - el).normalized()
				a = pb[f"upperarm_{sn}"].matrix.to_3x3() @ hinge[sn]
				out = fv.cross(a).normalized()
				axis = (w - sh).normalized()
				o = (el - sh) - axis * (el - sh).dot(axis)
				if o.length > 0.03:                            # a bent arm: the elbow's own side agrees with the hinge
					plane = max(plane, math.degrees(o.normalized().angle(out - axis * out.dot(axis))))
				flex, dev, turn = poser.wrist_angles(sn, pb[f"hand_{sn}"].matrix.to_3x3(), w, el, out)
				over = wrist_over(flex, dev, turn)
				total += 1
				at = f + q
				if over > 0.5:
					bad += 1
				for k, v in (("flex", flex), ("ext", -flex), ("radial", dev), ("ulnar", -dev), ("pron", turn), ("sup", -turn)):
					if v > worst.get((sn, k), (-999.0,))[0]:
						worst[(sn, k)] = (v, at)
				if sn in prev:
					step = abs((turn - prev[sn] + 180.0) % 360.0 - 180.0)
					if step > jump[0]:
						jump = (step, sn, at)
				prev[sn] = turn
	over_by = []
	for (sn, k), (v, at) in sorted(worst.items()):
		if v > WRIST_MAX[k] + 0.5:
			over_by.append(f"{sn} {k} {v:0.0f} at frame {at:0.2f}")
	# A wind-up's cocked frames hold still, so a wrist bent the wrong way there reads as broken even inside WRIST_MAX (Mark
	# 2026-12-28 on the deeper backhand: "It's the wrist!! Look at it at the fully cocked position, it's bent the wrong
	# way" - 27 deg toward the little finger, the blade tipped away from the forearm, every check passing): at the light's
	# and the heavy's cocked frames the weapon wrist bends no further toward the little finger than WRIST_EASY ulnar
	# (COCKED_WRIST_SLACK more); cocked toward the thumb (the blade laid back) it may go to WRIST_MAX radial.
	cocked_bad = []
	if "_wind_" in action.name and hi > lo:
		for f in sorted({int(round(lo + (hi - lo) * tables.LIGHT_AT)), hi}):
			bpy.context.scene.frame_set(f)
			bpy.context.view_layer.update()
			sn = "r"
			sh, el, w = pb[f"upperarm_{sn}"].head, pb[f"forearm_{sn}"].head, pb[f"hand_{sn}"].head
			fv = (w - el).normalized()
			a = pb[f"upperarm_{sn}"].matrix.to_3x3() @ hinge[sn]
			flex, dev, turn = poser.wrist_angles(sn, pb[f"hand_{sn}"].matrix.to_3x3(), w, el, fv.cross(a).normalized())
			if -dev > WRIST_EASY["ulnar"] + COCKED_WRIST_SLACK or dev > WRIST_MAX["radial"]:
				cocked_bad.append(f"{sn} {'ulnar' if dev < 0 else 'radial'} {abs(dev):0.0f} at cocked frame {f}")
	ok = bad == 0 and jump[0] <= 15.0 and not cocked_bad    # 15 degrees in a 120th of a second: 1800 a second, a fast human forearm
	print(f"[wrist-check] {action.name}: {'PASS' if ok else 'FAIL'} - {bad} of {total} arm samples past the limits; "
		f"biggest forearm turn between quarter frames {jump[0]:0.0f} deg ({jump[1]} at {jump[2]}); hinge check {plane:0.1f} deg")
	print("              worst: " + "  ".join(f"{sn} {k} {v:0.0f}" for (sn, k), (v, _) in sorted(worst.items())))
	if over_by:
		print("              past the limit: " + "; ".join(over_by))
	if cocked_bad:
		print("              cocked wrist bent sideways: " + "; ".join(cocked_bad))
	if not ok:
		_WRIST["fails"].append(action.name)


# ---- the elbow check (Mark 2026-12-16, after the swing GIFs: "One hand right attack pattern still has funky elbows, as
# does the overhead ... can you be more precise in your testing?"). wrist_check looks at the hand against the forearm;
# this looks at the arm itself, both sides, every frame of a weapon clip's wind-up or strike. Tools/arm_audit/elbow_audit.py
# runs the same rules on an exported dump (without the body mesh: it approximates the torso from the shoulders).
ELBOW_BEND_MAX = 135.0      # degrees of bend (0 = straight) no arm goes past
ELBOW_FOLD_AFTER = 100.0    # from the blow to the end, the weapon arm bends no further than this or the clip's last pose
							# + 15 (a wrapped finish, the blade over the far shoulder, bends ~90-100; past that the fist
							# is pulled back into the chest)
ELBOW_JUT = 0.03            # after the blow, a weapon arm bent past 60 keeps its elbow no further ahead of the wrist (m)
ELBOW_FLIP = 50.0           # the elbow's roll round the shoulder-wrist line in one frame, the line's own turn taken out
ELBOW_FLIP_OFF = 0.08       # ... counted while the elbow sits at least this far off that line on both frames
ELBOW_INSIDE = 0.01         # the elbow ball (ELBOW_RADIUS) may reach this far into the body mesh at most
_ELBOW = {"fails": []}
BLADE_STEP_AFTER = 20.0     # from a frame after the blow on, the blade turns (or rolls about itself) no more than this a frame
BLADE_SETTLE = 6.0          # ... and over the clip's last 3 frames no more than this: it eases onto the guard, no snap
BLADE_SWAY = 3.0            # a frame's turn counts toward a back-and-forth (a jiggle) from this many degrees
BLADE_LEVEL = 10.0          # a one-handed side cut's blade within this of level at the blow and the frame before it
BLADE_KINK = 35.0           # the tip's path (the red slash in game) turns no more than this between two quarter frames, from
							# the first frame to the frame after the blow (Mark 2026-12-17: "perfect it so it's nice and smooth")
BLADE_REACH = 0.71          # metres from the grip to the tip the check follows (28 game units)
_BLADE = {"fails": []}


def blade_rot(b0, e0, b1, e1):
	"""(turn of the blade's line, roll about the blade, rotation vector of the whole turn) from one frame to the next."""
	turn = math.degrees(b0.angle(b1))
	roll = math.degrees((b0.rotation_difference(b1) @ e0).angle(e1))
	r0 = Matrix((b0.cross(e0), b0, e0)).transposed()
	r1 = Matrix((b1.cross(e1), b1, e1)).transposed()
	d = (r1 @ r0.transposed()).to_quaternion()
	if d.w < 0:
		d.negate()
	ax = Vector((d.x, d.y, d.z))
	ang = 2.0 * math.degrees(math.atan2(ax.length, d.w))
	return turn, roll, (ax.normalized() * ang if ax.length > 1e-9 else Vector((0.0, 0.0, 0.0)))


def blade_check(rig, action):
	"""One [blade-check] PASS/FAIL line per one-handed blade strike (Mark 2026-12-17: "The backhand attack snaps in the last
	last few ms, like the sword just randomly rotates. The sword isn't all the way horizontal for the right to left attack
	... The sword also seriously jiggles at the end of the animation"): a jump after the blow (a turn the clip table does not
	draw), a snap over the last 3 frames, a back-and-forth after the blow, a side cut's blade tipped off level at contact."""
	name = action.name
	if loose_kind(name) in (None, "wind") or name.split("_")[0] not in ("onehand", "dagger") or name not in CLIPS:
		return
	path = CLIPS[name][0]().get("sword") or []
	if not path:
		return
	grips = [(t, Vector(g)) for t, g, _, _ in path]
	blades = [(t, Vector(b).normalized()) for t, _, b, _ in path]
	last = 1 + int(round(path[-1][0] * pm.FPS))
	blow = strike_blow(grips, blades, last)
	pb = rig.pose.bones
	use_action(rig, action)
	lo, hi = bpy.context.scene.frame_start, bpy.context.scene.frame_end
	rows = []
	for f in range(lo, hi + 1):
		bpy.context.scene.frame_set(f)
		bpy.context.view_layer.update()
		g3 = pb["grip_r"].matrix.to_3x3()
		rows.append((f, g3.col[1].normalized(), g3.col[2].normalized(), hermite(blades, (f - lo) / pm.FPS).normalized()))
	fails, sways, last_w, n = [], 0, None, len(rows)
	for i in range(1, n):
		f, b1, e1, a1 = rows[i]
		_, b0, e0, a0 = rows[i - 1]
		turn, roll, w = blade_rot(b0, e0, b1, e1)
		if blow and f > blow + 1:
			lim = BLADE_SETTLE if i >= n - 3 else max(BLADE_STEP_AFTER, math.degrees(a0.angle(a1)) + 8.0)
			if turn > lim + 0.5 or roll > lim + 0.5:
				fails.append(f"frame {f}: blade {'snaps' if i >= n - 3 else 'jumps'} turn {turn:.0f} roll {roll:.0f} (limit {lim:.0f})")
			if w.length > BLADE_SWAY:
				if last_w is not None and w.dot(last_w) < 0:
					sways += 1
				last_w = w
	if sways > 1:
		fails.append(f"blade sways back and forth {sways} times after the blow")
	if blow:                                               # the tip's path through the swing, every quarter frame
		tips = []
		for q in range(0, (blow + 1 - lo) * 4 + 1):
			f = lo + q / 4.0
			bpy.context.scene.frame_set(int(f), subframe=f - int(f))
			bpy.context.view_layer.update()
			g = pb["grip_r"].matrix
			tips.append((f, g.translation + g.to_3x3().col[1].normalized() * BLADE_REACH))
		steps = [(tips[i + 1][1] - tips[i][1], tips[i + 1][0]) for i in range(len(tips) - 1)]
		kinks = [(math.degrees(a.angle(b)), f) for (a, _), (b, f) in zip(steps, steps[1:]) if a.length > 1e-5 and b.length > 1e-5]
		if kinks:
			k, at = max(kinks)
			print(f"[blade-check] {name}: tip path turns {k:.0f} deg at most between quarter frames (frame {at:g}, limit {BLADE_KINK:.0f})")
			if k > BLADE_KINK + 0.5:
				fails.append(f"frame {at:g}: tip path kinks {k:.0f} deg (limit {BLADE_KINK:.0f})")
	if blow and name.startswith("onehand_") and name[-2:] in ("_l", "_r"):
		for f, b, _, _ in rows:
			if blow - 1 <= f <= blow:
				el = math.degrees(math.asin(max(-1.0, min(1.0, b.z))))
				if abs(el) > BLADE_LEVEL:
					fails.append(f"frame {f}: blade tipped {el:.0f} deg off level (limit {BLADE_LEVEL:.0f})")
	print(f"[blade-check] {name}: {'PASS' if not fails else 'FAIL'}  blow frame {blow}" + (f", {len(fails)} faults" if fails else ""))
	for line in fails[:12]:
		print("              " + line)
	if fails:
		_BLADE["fails"].append(name)


def elbow_check(rig, action):
	"""One [elbow-check] PASS/FAIL line per weapon wind-up or strike, and its frame faults (see the constants above)."""
	name = action.name
	if clip_group(name) != "weapon" or loose_kind(name) is None:
		return
	if "poser" not in _ELBOW:
		_ELBOW["poser"] = Poser(rig)
	poser = _ELBOW["poser"]
	pb = rig.pose.bones
	use_action(rig, action)
	lo, hi = bpy.context.scene.frame_start, bpy.context.scene.frame_end
	held = ("r", "l") if name.startswith(("spear", "twohand")) else (("l",) if name.startswith("bow") else ("r",))
	rows = []
	for f in range(lo, hi + 1):
		bpy.context.scene.frame_set(f)
		bpy.context.view_layer.update()
		poser.refresh_body()
		g = pb["grip_r"].matrix
		row = {"f": f, "tip": g.translation + g.to_3x3().col[1].normalized() * 0.8}
		shl, shr = pb["upperarm_l"].head, pb["upperarm_r"].head
		chest = pb["chest"].matrix.to_3x3().normalized()
		fwd = (shl - shr).normalized().cross(Vector((0, 0, 1))).normalized()
		for sn in ("l", "r"):
			sh, el, w = pb[f"upperarm_{sn}"].head.copy(), pb[f"forearm_{sn}"].head.copy(), pb[f"hand_{sn}"].head.copy()
			line = (w - sh).normalized()
			off = (el - sh) - line * (el - sh).dot(line)
			row[sn] = {"bend": math.degrees((el - sh).angle(w - el)), "line": line, "off": off.length,
					"dir": off.normalized() if off.length > 1e-6 else off, "jut": (el - w).dot(fwd),
					"inside": max(poser.inside(el, ELBOW_RADIUS)[0], poser.inside(sh.lerp(el, 0.7), ELBOW_RADIUS)[0]),
					"across": shoulder_across(chest, sh, el, sn)}
		rows.append(row)
	speed = [(rows[i + 1]["tip"] - rows[i]["tip"]).length for i in range(len(rows) - 1)] + [0.0]
	peak = len(rows)
	if loose_kind(name) != "wind":                       # the blow lands where the tip's fast stretch ends (strike_blow)
		i = max(range(len(rows)), key=lambda i: speed[i])
		top = speed[i]
		while i + 1 < len(speed) - 1 and speed[i + 1] >= 0.6 * top:
			i += 1
		peak = min(i + 1, len(rows) - 1)
	fails, most = [], {}
	for sn in ("l", "r"):
		limit = max(ELBOW_FOLD_AFTER, rows[-1][sn]["bend"] + 15.0)
		for i, row in enumerate(rows):
			a, f = row[sn], row["f"]
			most[sn] = max(most.get(sn, 0.0), a["bend"])
			if a["bend"] > ELBOW_BEND_MAX:
				fails.append(f"frame {f} {sn}: bend {a['bend']:.0f} past {ELBOW_BEND_MAX:.0f}")
			if sn in held and i >= peak and a["bend"] > limit:
				fails.append(f"frame {f} {sn}: folded {a['bend']:.0f} after the blow (limit {limit:.0f})")
			if sn in held and i >= peak and a["bend"] > 60.0 and a["jut"] > ELBOW_JUT:
				fails.append(f"frame {f} {sn}: elbow {a['jut'] * 100:.0f} cm ahead of the wrist")
			if a["inside"] > ELBOW_INSIDE:
				fails.append(f"frame {f} {sn}: elbow {a['inside'] * 100:.1f} cm into the body")
			if a["across"] > SHOULDER_ACROSS_SLACK:
				fails.append(f"frame {f} {sn}: upper arm {a['across']:.0f} deg past the shoulder's reach across the chest")
			if i and a["off"] > ELBOW_FLIP_OFF and rows[i - 1][sn]["off"] > ELBOW_FLIP_OFF:
				p = rows[i - 1][sn]
				t = math.degrees(a["dir"].angle(p["line"].rotation_difference(a["line"]) @ p["dir"]))
				if t > ELBOW_FLIP:
					fails.append(f"frame {f} {sn}: elbow flips {t:.0f} deg in a frame")
	land = f"blow lands frame {rows[peak]['f']}" if peak < len(rows) else "wind-up"
	print(f"[elbow-check] {name}: {'PASS' if not fails else 'FAIL'}  {land}, most bent l {most['l']:.0f} r {most['r']:.0f}"
		+ (f", {len(fails)} frame faults" if fails else ""))
	for line in fails[:12]:
		print("              " + line)
	if len(fails) > 12:
		print(f"              ... {len(fails) - 12} more")
	if fails:
		_ELBOW["fails"].append(name)


def arm_dump(rig, out, rest):
	"""`armdump <file.json.gz> [clip or prefix* ...]` (none = every weapon wind-up and strike): each frame's armature-space
	4x4 of the arm bones on both sides, as Tools/arm_audit reads it."""
	import gzip
	import json
	bones = [f"{b}_{sn}" for sn in ("l", "r") for b in ("clavicle", "upperarm", "forearm", "forearm_twist", "hand", "grip",
																"index_01", "pinky_01")]
	bones += ["hips", "spine_01", "spine_02", "chest", "neck", "head"]
	bones = [b for b in bones if b in rig.pose.bones]
	pb = rig.pose.bones
	clips = {}
	for a in sorted(bpy.data.actions, key=lambda a: a.name):
		if rest and not any(a.name == r or (r.endswith("*") and a.name.startswith(r[:-1])) for r in rest):
			continue
		if not rest and (clip_group(a.name) != "weapon" or loose_kind(a.name) is None):
			continue
		use_action(rig, a)
		lo, hi = bpy.context.scene.frame_start, bpy.context.scene.frame_end
		frames = []
		for f in range(lo, hi + 1):
			bpy.context.scene.frame_set(f)
			bpy.context.view_layer.update()
			frames.append({"frame": f, "time": (f - lo) / pm.FPS,
						"bones": {b: [list(r) for r in pb[b].matrix] for b in bones}})
		clips[a.name] = {"frames": frames}
	with gzip.open(out, "wt") as fh:
		json.dump({"fps": pm.FPS, "space": "armature, metres, faces -Y", "clips": clips}, fh)
	print(f"[armdump] {len(clips)} clips to {out}")


WEAPONS = ("onehand", "dagger", "spear", "twohand", "fist", "bow")          # the graph's `weapon` value = position + 1
POSES = ("idle", "combat_idle", "stunned", "wind_l", "wind_r", "wind_up", "block_l", "block_r", "block_up", "wind_stab", "swap_mid")   # `pose`
ATTACKS = ("light_l", "light_r", "light_up", "heavy_l", "heavy_r", "heavy_up", "stab")                        # `attack` - 1
STAND_IN = {"wind_up": "wind_stab", "light_up": "stab", "heavy_up": "stab"}      # a class without an overhead attack (the dagger) thrusts instead
BOW_POSES = ("idle", "aim", "draw")
BOW_ATTACKS = ("shoot",)
CYCLED = ("wind_l", "wind_r", "wind_up", "wind_stab", "draw")      # the game moves these clips' playhead (the `wind` parameter)
# one-offs on the spine and arms over whatever the legs do (harvest_low bends the knees: it is a whole-body clip)
UPPER_CLIPS = ("drop_item", "grapple_shoot", "hold_item", "harvest_mid", "harvest_high", "use_reach", "craft_loop",
			   "eat_in", "eat_loop", "eat_out", "weapon_stow", "weapon_draw", "bola_spin", "drink",
			   "emote_wave", "emote_point", "emote_thumbs_up")
LOCO = ("idle", "crouch_idle")
WINGSUIT = {"wingsuit": (0, 0), "wingsuit_l": (-1, 0), "wingsuit_r": (1, 0), "wingsuit_f": (0, 1), "wingsuit_b": (0, -1)}
# hanging from the grapple: the body trails the way it is travelling (lean_x right, lean_y ahead)
DANGLE = {"grapple_dangle": (0, 0), "grapple_dangle_l": (-1, 0), "grapple_dangle_r": (1, 0), "grapple_dangle_f": (0, 1), "grapple_dangle_b": (0, -1)}


def clip_group(name):
	"""loco: the movement blend. weapon: a class's pose / attack on the spine and arms over whatever the legs do.
	upper: a one-off on the spine and arms. lean: a corner of the wingsuit blend. body: takes the whole body."""
	if name in LOCO or name.startswith(("walk_", "run_", "sprint_", "crouch_walk_")):
		return "loco"
	if name.split("_")[0] in WEAPONS:
		return "weapon"
	if name in UPPER_CLIPS:
		return "upper"
	return "lean" if (name in WINGSUIT and name != "wingsuit") or (name in DANGLE and name != "grapple_dangle") else "body"


# A melee strike is baked at 120 keys a second, every other clip at the scene's 30. The engine fills the time between two
# keys by turning each bone on its own, and in a fast cut the upper arm and the hand trade up to 170 degrees of twist
# inside one 30 fps frame: between those two keys the blade swung up to 30 u off the path the clip was drawn with, for two
# or three frames of the game (blade_test, 2026-12-03). At 120 keys the worst in-between error is under 3 u.
STRIKE_BAKE_FPS = 120
# spear_heavy_l carries the rear hand 160 degrees round the shoulder inside one 30 fps frame: at 120 keys the blade was
# still 6 u off the path between two keys (blade_test in slow motion, 2026-12-04), at 240 it is under 2.
STRIKE_BAKE_FPS_BY_CLIP = {"spear_heavy_l": 240}


def strike_rate(name):
	return STRIKE_BAKE_FPS_BY_CLIP.get(name, STRIKE_BAKE_FPS)


def is_strike(name):
	parts = name.split("_")
	return parts[0] in WEAPONS and parts[0] != "bow" and (
		(len(parts) == 3 and parts[1] in ("light", "heavy")) or (len(parts) == 2 and parts[1] == "stab"))


def export(rig, names):
	os.makedirs(ANIM_DIR, exist_ok=True)
	if names == ["strikes"]:
		names = [a.name for a in bpy.data.actions if is_strike(a.name)]
	rows = []
	for action in sorted(bpy.data.actions, key=lambda a: a.name):
		rows.append({"name": action.name, "loop": bool(action.get("loop", False)), "fade": float(action.get("fade", 0.2)),
					"group": clip_group(action.name), "speed": round(float(action.get("speed", 0.0)), 3)})
		if names and action.name not in names:
			continue
		use_action(rig, action)
		scene = bpy.context.scene
		dense = strike_rate(action.name) // pm.FPS if is_strike(action.name) else 1
		if dense > 1:
			# time remap: scene frame f plays the action at f / dense, and the file says 120 (or the clip's own rate) frames a second
			lo, hi = (int(round(v)) for v in action.frame_range)
			scene.render.frame_map_old, scene.render.frame_map_new = 1, dense
			scene.render.fps = pm.FPS * dense
			scene.frame_start, scene.frame_end = lo * dense, hi * dense
		scene.frame_set(scene.frame_start)
		bpy.ops.object.select_all(action="DESELECT")
		rig.select_set(True)
		bpy.context.view_layer.objects.active = rig
		blend_beside.export_fbx(
			filepath=os.path.join(ANIM_DIR, f"player@{action.name}.fbx"), use_selection=True, object_types={"ARMATURE"},
			add_leaf_bones=False, bake_anim=True, bake_anim_use_all_actions=False, bake_anim_use_nla_strips=False,
			bake_anim_force_startend_keying=True, bake_anim_simplify_factor=0.0, bake_anim_step=1.0,
			apply_unit_scale=True, apply_scale_options="FBX_SCALE_NONE", bake_space_transform=False,
			axis_forward="-Z", axis_up="Y", use_armature_deform_only=True)
		if dense > 1:
			scene.render.frame_map_old, scene.render.frame_map_new = 1, 1
			scene.render.fps = pm.FPS
		print(f"[anims] exported {action.name}" + (f" at {pm.FPS * dense} keys a second" if dense > 1 else ""))
	for group in ("body", "upper"):                     # the value of the graph's `body` / `upper` parameter; 0 = none
		for n, row in enumerate([r for r in rows if r["group"] == group], start=1):
			row["index"] = n
	for row in rows:
		if row["group"] != "weapon":
			continue
		cls, slot = row["name"].split("_", 1)
		poses, attacks = (BOW_POSES, BOW_ATTACKS) if cls == "bow" else (POSES, ATTACKS)
		row["weapon"] = WEAPONS.index(cls) + 1
		if slot in poses:
			row["pose"] = poses.index(slot)
		else:
			row["attack"] = attacks.index(slot) + 1
	with open(pm.CLIPS_JSON, "w", newline="\n") as f:
		json.dump({"clips": rows}, f, indent="\t")
		f.write("\n")
	write_graph(rows)
	pm.write_vmdl(graph=GRAPH_REL)
	strike_blade(rig)


# ------------------------------------------------------------------ the strike blade (the host's hit path)
# Mark 2026-12-03: "All animations should be for the new model, all attack patterns, new model only." The host sweeps its
# damage volume along the blade THIS body draws: per strike clip, the weapon fist and the blade's direction over the
# sweep (the class's active seconds), rows evenly spaced in clip time. Code/Player/PlayerStrikeBlade.cs reads it; ferals
# keep the engine human's table (data/sword_strike_blade.json).
STRIKE_BLADE_JSON = os.path.join(pm.REPO, "Assets", "data", "player_strike_blade.json")
STRIKE_BLADE_BEHIND_DEG = 135.0     # a side cut deals nothing while its tip is still behind this azimuth (the blind spot)
STRIKE_BLADE_TIP_M = 0.8            # the tip the blind-spot test looks at, this far along the blade


def strike_blade(rig):
	"""Sample every strike action in the rig file and write data/player_strike_blade.json."""
	out = {}
	for action in sorted(bpy.data.actions, key=lambda a: a.name):
		parts = action.name.split("_")
		if not is_strike(action.name):
			continue
		cls, heavy = parts[0], len(parts) == 3 and parts[1] == "heavy"
		side = parts[2] if len(parts) == 3 else "stab"
		row = tables.TIMINGS.get(tables.CLASS_ID.get(cls, cls)) or tables.TIMINGS["dagger"]
		seconds = row["heavyActiveSeconds" if heavy else "activeSeconds"]
		# fists: the fist that throws the punch is the blade (the left hook is the left fist); armed: the weapon in the right grip
		bone = ("hand_l" if side == "l" else "hand_r") if cls == "fist" else "grip_r"
		use_action(rig, action)

		def sample(t):
			f = 1.0 + t * pm.FPS
			bpy.context.scene.frame_set(int(f), subframe=f - int(f))
			bpy.context.view_layer.update()
			m = rig.matrix_world @ rig.pose.bones[bone].matrix
			return m.translation.copy(), m.to_3x3().col[1].normalized()

		start = 0.0
		if side in ("l", "r"):
			steps = 60
			for i in range(steps + 1):
				t = seconds * i / steps
				fist, d = sample(t)
				tip = fist + d * STRIKE_BLADE_TIP_M
				if math.degrees(math.atan2(abs(tip.x), -tip.y)) <= STRIKE_BLADE_BEHIND_DEG:
					start = t
					break
			start = min(start, seconds * 0.6)
		# One row per baked key (STRIKE_BAKE_FPS), ON the key's time: the game fills the time between two rows in a straight
		# line, the engine fills the time between the same two keys the same way, so where the clip has a sharp corner the
		# hit path and the drawn blade round it identically.
		rate = strike_rate(action.name)
		t0 = math.floor(start * rate + 1e-6) / rate
		count = int(math.ceil((seconds - t0) * rate - 1e-6)) + 1
		rows = []
		for i in range(count):
			fist, d = sample(t0 + i / rate)
			# character space (faces -Y, right -X, up +Z, metres) -> pawn units: x forward, y up from the feet, z right
			u = 40.0
			rows.append([round(-fist.y * u, 2), round(fist.z * u, 2), round(-fist.x * u, 2), round(-d.y, 4), round(d.z, 4), round(-d.x, 4)])
		lo, hi = action.frame_range
		out[action.name] = {"seconds": round(seconds, 4), "from": round(start, 4), "length": round((hi - lo) / pm.FPS, 4),
							"t0": round(t0, 5), "rate": rate, "rows": rows}
	note = ("Generated by Blender/scripts/create_player_anims.py (export, or -- strikeblade). Per strike clip of the player "
			"model: the weapon fist [x forward, y up, z right] in pawn units and the blade's unit direction, one row per baked key: "
			"row i is clip time `t0` + i / `rate`. The sweep runs from `from` (a side cut: where the tip clears the shoulder line) "
			"to `seconds`; `length` is the "
			"whole clip, which the game needs to set the clip's playhead (the graph's `swing`). Do not edit by hand.")
	names = sorted(out)
	lines = ["{", "\t" + json.dumps("_note") + ": " + json.dumps(note) + ",", "\t" + json.dumps("clips") + ": {"]
	for n, name in enumerate(names):
		c = out[name]
		body = json.dumps({"seconds": c["seconds"], "from": c["from"], "length": c["length"], "t0": c["t0"], "rate": c["rate"], "rows": c["rows"]})
		lines.append("\t\t" + json.dumps(name) + ": " + body + ("," if n < len(names) - 1 else ""))
	lines += ["\t}", "}", ""]
	with open(STRIKE_BLADE_JSON, "w", newline=chr(10)) as f:
		f.write(chr(10).join(lines))
	print(f"[anims] strike blade: {len(out)} clips -> {os.path.relpath(STRIKE_BLADE_JSON, pm.REPO)}")


GRAPH_REL = f"{pm.MODEL_REL}/player.vanmgrph"
NONE_ID = 4294967295
NL = chr(10)
TAB6 = chr(9) * 6


MOVE = {  # where each movement clip sits in the blend: (strafe, forward) in metres per second, + right / + ahead
	"walk_f": (0, 1), "walk_b": (0, -1), "walk_l": (-1, 0), "walk_r": (1, 0),
	"run_f": (0, 1), "run_b": (0, -1), "run_l": (-1, 0), "run_r": (1, 0), "sprint_f": (0, 1),
	"crouch_walk_f": (0, 1), "crouch_walk_b": (0, -1), "crouch_walk_l": (-1, 0), "crouch_walk_r": (1, 0),
}


def write_graph(rows):
	"""player.vanmgrph, generated from the clip list:

		move_x, move_y (float, m/s, + right / + ahead)  -> 2D blend of idle / walk / run, and of the crouch set
		duck (float 0..1)                               -> blends the standing set into the crouch set
		body (int, 0 = movement)                        -> a clip that takes the whole body (its `index` in player_clips.json)
		lean_x, lean_y (float -1..1)                    -> the wingsuit clip's bank / dive-flare blend
		weapon (int, 0 = none)                          -> the class whose set plays on the spine and arms (weight list
		                                                   upper_body) over whatever the legs do: WEAPONS order + 1
		pose (int)                                      -> POSES: carry, on guard, stunned, the three wind-ups, the three guards
		wind (float 0..1)                               -> the playhead of a wind-up clip (and of the bow's draw)
		attack (int, 0 = none)                          -> ATTACKS + 1: plays the strike from its cocked frame
		swing (float 0..1)                              -> the melee strike clip's playhead, set by the game from the hit path's clock
		strike (float 0..1)                             -> how much of that strike shows over the pose: the game runs it up
		                                                   fast when a strike starts and eases it out when it is over
		upper (int, 0 = none)                           -> a one-off on the spine and arms (grapple_shoot)
	"""
	ids = iter(range(771000010, 771900000))
	p_mx, p_my, p_duck, p_body, p_upper, p_weapon, p_pose, p_wind, p_attack, p_lx, p_ly, p_loose, p_planted, p_strike, p_swing = (next(ids) for _ in range(15))
	nodes = []

	def conn(i, tabs):
		t = chr(9) * tabs
		return (f"{t}{{{NL}{t}\tm_nodeID ={NL}{t}\t{{{NL}{t}\t\tm_id = {i}{NL}{t}\t}}{NL}"
				f"{t}\tm_outputID ={NL}{t}\t{{{NL}{t}\t\tm_id = {NONE_ID}{NL}{t}\t}}{NL}{t}}}")

	def node(cls, name, pos, body):
		i = next(ids)
		nodes.append(f"""			{{
				key =
				{{
					m_id = {i}
				}}
				value =
				{{
					_class = "{cls}"
					m_sName = "{name}"
					m_vecPosition = [ {pos[0]:0.1f}, {pos[1]:0.1f} ]
					m_nNodeID =
					{{
						m_id = {i}
					}}
					m_sNote = "Generated by Blender/scripts/create_player_anims.py"
{body(i) if callable(body) else body}				}}
			}},
""")
		return i

	damping = """					m_damping =
					{
						_class = "CAnimInputDamping"
						m_speedFunction = "Spring"
						m_fSpeedScale = 12.0
						m_fMinSpeed = 0.0
						m_fMaxTension = 1000.0
						m_fTension = 60.0
						m_fDamping = 8.0
					}
"""

	# A value the game already eases itself goes through no spring here. The spring above takes most of a second to settle
	# (tension 60, damping 8, under-damped): on top of the game's own ease it made the crouch "take far too long" and the
	# grapple's lean "not responsive AT ALL" (Mark 2026-12-10). PlayerAnimation.OwnModel.cs sets the pace of both.
	undamped = damping.replace('"Spring"', '"NoDamping"')

	def sequence(row, pos):
		return node("CSequenceAnimNode", row["name"], pos, f"""					m_tagSpans = [  ]
					m_sequenceName = "{row['name']}"
					m_playbackSpeed = 1.0
					m_bLoop = {'true' if row['loop'] else 'false'}
""")

	def cycled(row, pos, param=None, tag="wind"):
		seq = sequence(row, (pos[0] - 250, pos[1]))
		return node("CCycleControlAnimNode", row["name"] + f" ({tag})", pos, f"""					m_inputConnection =
{conn(seq, 5)}
					m_valueSource = "Parameter"
					m_param =
					{{
						m_id = {p_wind if param is None else param}
					}}
""")

	def blend2d(name, pos, items, px=None, py=None, damp=None):
		text = "".join(f"""						{{
							_class = "CBlend2DItem"
							m_tagSpans = [  ]
							m_sequenceName = "{n}"
							m_blendValue = [ {x:0.3f}, {y:0.3f} ]
						}},
""" for n, x, y in items)
		return node("CBlend2DAnimNode", name, pos, f"""					m_items =
					[
{text}					]
					m_blendSourceX = "Parameter"
					m_paramX =
					{{
						m_id = {px or p_mx}
					}}
					m_blendSourceY = "Parameter"
					m_paramY =
					{{
						m_id = {py or p_my}
					}}
					m_bLoop = true
					m_bLockBlendOnReset = false
					m_bLockWhenWaning = true
					m_playbackSpeed = 1.0
{damping if damp is None else damp}""")

	def selector(name, pos, children, param, fade):
		kids = "".join(conn(c, 6) + "," + NL for c in children)
		tags = "".join(f"{TAB6}{{{NL}{TAB6}\tm_id = {NONE_ID}{NL}{TAB6}}},{NL}" for _ in children)
		return node("CSelectorAnimNode", name, pos, f"""					m_children =
					[
{kids}					]
					m_tags =
					[
{tags}					]
					m_selectionSource = "SelectionSource_Int"
					m_boolParamID =
					{{
						m_id = {NONE_ID}
					}}
					m_enumParamID =
					{{
						m_id = {NONE_ID}
					}}
					m_intParamID =
					{{
						m_id = {param}
					}}
					m_intParamMinValue = 0
					m_intParamMaxValue = {max(0, len(children) - 1)}
					m_blendDuration = {fade}
					m_tagBehavior = "SelectorTagBehavior_OnWhileCurrent"
					m_bResetOnChange = true
					m_bSyncCyclesOnChange = false
					m_blendCurve =
					{{
						m_vControlPoint1 = [ 0.5, 0.0 ]
						m_vControlPoint2 = [ 0.5, 1.0 ]
					}}
					m_intParamNames = [  ]
""")

	by_name = {r["name"]: r for r in rows}

	def move_items(prefixes, still):
		items = [(still, 0.0, 0.0)] if still in by_name else []
		for r in rows:
			if r["name"] in MOVE and r["name"].startswith(prefixes):
				dx, dy = MOVE[r["name"]]
				speed = max(0.1, r["speed"])
				items.append((r["name"], dx * speed, dy * speed))
		return items

	stand = blend2d("Standing movement (move_x, move_y)", (-800, -100), move_items(("walk_", "run_", "sprint_"), "idle"))
	crouch = blend2d("Crouched movement (move_x, move_y)", (-800, 100), move_items(("crouch_walk_",), "crouch_idle"))
	loco = node("CBlendAnimNode", "Crouch (duck)", (-500, 0), f"""					m_children =
					[
						{{
							m_inputConnection =
{conn(stand, 7)}
							m_name = "standing"
							m_blendValue = 0.0
						}},
						{{
							m_inputConnection =
{conn(crouch, 7)}
							m_name = "crouched"
							m_blendValue = 1.0
						}},
					]
					m_blendValueSource = "Parameter"
					m_param =
					{{
						m_id = {p_duck}
					}}
					m_blendKeyType = "BlendKey_UserValue"
					m_bLockBlendOnReset = false
					m_bSyncCycles = true
					m_bLoop = true
					m_bLockWhenWaning = false
{undamped}""")
	body_rows = [r for r in rows if r["group"] == "body"]
	upper_rows = [r for r in rows if r["group"] == "upper"]

	def body_child(k, r):
		if r["name"] == "wingsuit":                        # the glide leans with lean_x / lean_y
			return blend2d("Wingsuit (lean_x, lean_y)", (-500, 200 + 60 * k),
						[(n, float(x), float(y)) for n, (x, y) in WINGSUIT.items() if n in by_name], p_lx, p_ly)
		if r["name"] == "grapple_dangle":                  # hanging from the rope: the body trails with lean_x / lean_y
			return blend2d("Grapple dangle (lean_x, lean_y)", (-500, 200 + 60 * k),
						[(n, float(x), float(y)) for n, (x, y) in DANGLE.items() if n in by_name], p_lx, p_ly, undamped)
		return sequence(r, (-500, 200 + 60 * k))

	body = selector("Whole body (body)", (-200, 0), [loco] + [body_child(k, r) for k, r in enumerate(body_rows)], p_body, 0.2)
	classes = [body]
	for w, cls in enumerate(WEAPONS):
		mine = {r["name"].split("_", 1)[1]: r for r in rows if r["group"] == "weapon" and r["weapon"] == w + 1}
		if not mine:
			classes.append(body)
			continue
		poses, attacks = (BOW_POSES, BOW_ATTACKS) if cls == "bow" else (POSES, ATTACKS)
		y = 400 + 700 * w
		# a class without a thrust (swords, two-handers) stands on guard in that slot, so the values stay the same for every class
		kids = [(cycled if s in CYCLED and s in mine else sequence)(mine.get(s, mine.get(STAND_IN.get(s), mine.get("combat_idle"))), (0, y + 60 * k)) for k, s in enumerate(poses)]
		pose = selector(f"{cls}: pose", (300, y), kids, p_pose, 0.18)
		# A melee strike does not play by itself: the game sets its playhead (`swing`, 0..1 over the clip) from the clock the
		# host's hit path runs on, so the blade that is drawn is where the hit is (blade_test; a free-running clip started a
		# frame or two after the release and trailed the sweep by up to 40 u). The bow's release plays by itself.
		def strike_node(s, k):
			row = mine.get(s, mine.get(STAND_IN.get(s), mine.get("light_r")))
			return sequence(row, (300, y + 100 + 60 * k)) if cls == "bow" else cycled(row, (300, y + 100 + 60 * k), p_swing, "swing")
		strikes = [strike_node(s, k) for k, s in enumerate(attacks)]
		# Nothing snaps (Mark 2026-12-03: "no animations snap and we blend between every action? EVERY action"). A selector
		# has ONE fade for every change, and a strike needs a fast way in (it starts on the wind-up's cocked frame) and a
		# slow way out (into the next wind-up, the guard, a stun), so the strike is a layer over the pose with its own
		# weight: `strike`, run by the game (PlayerAnimation.OwnModel.cs). `attack` only picks WHICH strike plays.
		# no fade inside this selector: a strike starts on the pose's own cocked frame, and fading into a cut that is
		# already moving tumbles the blade off the host's hit path (blade_test). The way OUT is `strike`'s ease.
		struck = selector(f"{cls}: attack", (600, y), [pose] + strikes, p_attack, 0.0)
		classes.append(node("CBlendAnimNode", f"{cls}: strike over the pose (strike)", (750, y), f"""					m_children =
					[
						{{
							m_inputConnection =
{conn(pose, 7)}
							m_name = "pose"
							m_blendValue = 0.0
						}},
						{{
							m_inputConnection =
{conn(struck, 7)}
							m_name = "strike"
							m_blendValue = 1.0
						}},
					]
					m_blendValueSource = "Parameter"
					m_param =
					{{
						m_id = {p_strike}
					}}
					m_blendKeyType = "BlendKey_UserValue"
					m_bLockBlendOnReset = false
					m_bSyncCycles = false
					m_bLoop = true
					m_bLockWhenWaning = false
					m_damping =
					{{
						_class = "CAnimInputDamping"
						m_speedFunction = "NoDamping"
						m_fSpeedScale = 1.0
						m_fMinSpeed = 0.0
						m_fMaxTension = 1000.0
						m_fTension = 100.0
						m_fDamping = 5.0
					}}
"""))
	weapon = selector("Weapon class (weapon)", (900, 300), classes, p_weapon, 0.25)
	upper = selector("Upper body one-offs (upper)", (1200, 200), [weapon] + [sequence(r, (900, 100 - 60 * k)) for k, r in enumerate(upper_rows)],
					p_upper, 0.15)
	# loose (0..1): how much of the legs' own upper body (the jog's arm swing and trunk) shows through the weapon set -
	# a carried weapon rides the run instead of freezing the torso (Mark 2026-12-03: "make the upper body animate while
	# the player jogs"). 0 = the weapon set alone (every attack, guard and draw).
	loosened = node("CBlendAnimNode", "Weapon set, loosened by the run (loose)", (300, 200), f"""					m_children =
					[
						{{
							m_inputConnection =
{conn(upper, 7)}
							m_name = "weapon set"
							m_blendValue = 0.0
						}},
						{{
							m_inputConnection =
{conn(body, 7)}
							m_name = "the legs' own upper body"
							m_blendValue = 1.0
						}},
					]
					m_blendValueSource = "Parameter"
					m_param =
					{{
						m_id = {p_loose}
					}}
					m_blendKeyType = "BlendKey_UserValue"
					m_bLockBlendOnReset = false
					m_bSyncCycles = false
					m_bLoop = true
					m_bLockWhenWaning = false
{damping}""")
	# The mask blends ROTATIONS IN MODEL SPACE: the trunk, arms and head keep the direction the weapon set gives them
	# whatever the hips under them do. Blended bone-to-parent (the old setting) the wind-up's hip turn was dropped and the
	# walk's hip sway and trunk counter-twist turned the whole upper body, so a wind-up only read standing still (Mark
	# 2026-12-03: "prioritize the weapon windup over the walk torso movement ... only blends when standing perfectly still").
	mask = node("CBoneMaskAnimNode", "Upper body over the legs", (400, 0), f"""					m_weightListName = "upper_body"
					m_inputConnection1 =
{conn(body, 5)}
					m_inputConnection2 =
{conn(loosened, 5)}
					m_blendSpace = "BlendSpace_Model_RotationOnly"
					m_bUseBlendScale = false
					m_blendValueSource = "Parameter"
					m_blendParameter =
					{{
						m_id = {NONE_ID}
					}}
					m_timingBehavior = "UseChild1"
					m_flTimingBlend = 0.5
					m_flRootMotionBlend = 0.0
					m_footMotionTiming = "Child1"
					m_bResetChild1 = false
					m_bResetChild2 = false
""")
	# planted (0..1): how much of the weapon set's OWN hips and legs shows instead of the movement layer's - a fighter who
	# stands still to attack steps, drops and turns the hips with the blow (Mark 2026-12-03: "I want to see the bodies
	# movement behind all the attacks"). 0 = the legs belong to the movement layer (walking, crouched, in the air).
	planted = node("CBlendAnimNode", "Standing attack: the weapon set's own legs (planted)", (550, 0), f"""					m_children =
					[
						{{
							m_inputConnection =
{conn(mask, 7)}
							m_name = "upper body over the legs"
							m_blendValue = 0.0
						}},
						{{
							m_inputConnection =
{conn(loosened, 7)}
							m_name = "the weapon set, whole body"
							m_blendValue = 1.0
						}},
					]
					m_blendValueSource = "Parameter"
					m_param =
					{{
						m_id = {p_planted}
					}}
					m_blendKeyType = "BlendKey_UserValue"
					m_bLockBlendOnReset = false
					m_bSyncCycles = false
					m_bLoop = true
					m_bLockWhenWaning = false
{damping}""")
	node("CRootAnimNode", "Final animation output", (700, 0), f"""					m_inputConnection =
{conn(planted, 5)}
""")

	def fparam(name, i, lo, hi):
		return f"""			{{
				_class = "CFloatAnimParameter"
				m_name = "{name}"
				m_id =
				{{
					m_id = {i}
				}}
				m_previewButton = "ANIMPARAM_BUTTON_NONE"
				m_bUseMostRecentValue = false
				m_bAutoReset = false
				m_fDefaultValue = 0.0
				m_fMinValue = {lo}
				m_fMaxValue = {hi}
			}},
"""

	def iparam(name, i, hi):
		return f"""			{{
				_class = "CIntAnimParameter"
				m_name = "{name}"
				m_id =
				{{
					m_id = {i}
				}}
				m_previewButton = "ANIMPARAM_BUTTON_NONE"
				m_bUseMostRecentValue = true
				m_bAutoReset = false
				m_defaultValue = 0
				m_minValue = 0
				m_maxValue = {hi}
			}},
"""

	params = (fparam("move_x", p_mx, -8.0, 8.0) + fparam("move_y", p_my, -8.0, 8.0) + fparam("duck", p_duck, 0.0, 1.0)
			+ iparam("body", p_body, max(1, len(body_rows))) + iparam("upper", p_upper, max(1, len(upper_rows)))
			+ iparam("weapon", p_weapon, len(WEAPONS)) + iparam("pose", p_pose, len(POSES) - 1) + fparam("wind", p_wind, 0.0, 1.0)
			+ iparam("attack", p_attack, len(ATTACKS)) + fparam("lean_x", p_lx, -1.0, 1.0) + fparam("lean_y", p_ly, -1.0, 1.0)
			+ fparam("loose", p_loose, 0.0, 1.0) + fparam("planted", p_planted, 0.0, 1.0) + fparam("strike", p_strike, 0.0, 1.0) + fparam("swing", p_swing, 0.0, 1.0))
	text = f"""<!-- kv3 encoding:text:version{{e21c7f3c-8a33-41c5-9977-a76d3a32aa0d}} format:animgraph2:version{{0f7898b8-5471-45c4-9867-cd9c46bcfdb5}} -->
{{
	_class = "CAnimationGraph"
	m_nodeManager =
	{{
		_class = "CAnimNodeManager"
		m_nodes =
		[
{"".join(nodes)}		]
	}}
	m_pParameterList =
	{{
		_class = "CAnimParameterList"
		m_Parameters =
		[
{params}		]
	}}
	m_pTagManager =
	{{
		_class = "CAnimTagManager"
		m_tags = [  ]
	}}
	m_pMovementManager =
	{{
		_class = "CAnimMovementManager"
		m_MotorList =
		{{
			_class = "CAnimMotorList"
			m_motors = [  ]
		}}
		m_MovementSettings =
		{{
			_class = "CAnimMovementSettings"
			m_bShouldCalculateSlope = false
		}}
	}}
	m_pSettingsManager =
	{{
		_class = "CAnimGraphSettingsManager"
		m_settingsGroups =
		[
			{{
				_class = "CAnimGraphGeneralSettings"
				m_iGridSnap = 16
			}},
			{{
				_class = "CAnimGraphNetworkSettings"
			}},
		]
	}}
	m_pActivityValuesList =
	{{
		_class = "CActivityValueList"
		m_activities = [  ]
	}}
	m_previewModels =
	[
		"{pm.MODEL_REL}/{pm.NAME}.vmdl",
	]
	m_boneMergeModels = [  ]
	m_cameraSettings =
	{{
		m_flFov = 60.0
		m_sLockBoneName = "hips"
		m_bLockCamera = false
		m_bViewModelCamera = false
	}}
}}
"""
	with open(os.path.join(pm.MODEL_DIR, "player.vanmgrph"), "w", newline=NL) as f:
		f.write(text)


def render(rig, name, out, count, views=None):
	action = bpy.data.actions[name]
	use_action(rig, action)
	proxy = bpy.data.objects.get("sword_proxy")
	if proxy is not None:
		proxy.hide_render = not name.startswith(("onehand", "dagger", "spear", "twohand"))
	lo, hi = bpy.context.scene.frame_start, bpy.context.scene.frame_end
	for i in range(count):
		f = int(round(lo + (hi - lo) * i / max(1, count - 1)))
		bpy.context.scene.frame_set(f)
		pm.render_views(out, rig, tag=f"{name}_{i:02d}_f{f:03d}",
			views=views or (("front", V(0, -1, 0.05)), ("side", V(-1, 0, 0.05)), ("top", V(0, -0.02, 1))), scale=2.4)


# a prop the previews draw in the right fist for clips that are not a weapon class's own: class, shown from / to (s)
# props shown in the previews of action clips, in grip_r space (Y runs along the handle out of the thumb side of the fist,
# Z is a blade's edge): kind, shown from (s), shown until (s). Previews only; the game draws its own item models.
PREVIEW_PROPS = {"weapon_stow": ("sword", 0.0, 0.32), "weapon_draw": ("sword", 0.21, 9.0),
				 "pickaxe_slam": ("pickaxe", 0.0, 9.0), "hoe_chop": ("hoe", 0.0, 9.0), "cultivator_plant": ("cultivator", 0.0, 9.0),
				 "drink": ("cup", 0.0, 9.0), "eat_in": ("food", 0.0, 9.0), "eat_loop": ("food", 0.0, 9.0), "eat_out": ("food", 0.0, 9.0)}

# each prop as boxes: (centre, half sizes) in grip space
PROP_BOXES = {
	"sword": [((0, 0.42, 0), (0.006, 0.34, 0.022)), ((0, 0.075, 0), (0.012, 0.012, 0.07)), ((0, -0.04, 0), (0.014, 0.07, 0.014))],
	"pickaxe": [((0, 0.36, 0), (0.016, 0.46, 0.016)), ((0, 0.80, 0.02), (0.022, 0.03, 0.27)), ((0, 0.80, 0.30), (0.012, 0.015, 0.04))],
	"hoe": [((0, 0.42, 0), (0.014, 0.52, 0.014)), ((0, 0.92, 0.09), (0.008, 0.06, 0.11))],
	"cultivator": [((0, 0.42, 0), (0.014, 0.52, 0.014)), ((0, 0.92, -0.02), (0.05, 0.012, 0.012))]
				  + [((dx, 0.92, -0.08), (0.006, 0.006, 0.06)) for dx in (-0.045, 0, 0.045)],
	"cup": [((0, 0.03, 0), (0.042, 0.065, 0.042))],
	"food": [((0.004, 0.07, -0.05), (0.03, 0.04, 0.035))],
}


# Two-handed tools the game itself moves in the body's forward / up plane (PlayerAnimation.Pickaxe.cs: the haft and the
# head stay in that plane, so the head can't lean sideways). The preview does the same: the haft is grip_r's own line with
# its sideways part taken out, the head square to it in the plane.
IN_PLANE_PROPS = ("pickaxe", "hoe", "cultivator")


def place_in_plane(rig, ob):
	g = rig.matrix_world @ rig.pose.bones["grip_r"].matrix
	tail = rig.matrix_world @ rig.pose.bones["grip_r"].tail
	y = g.to_3x3().col[1].copy()
	y.x = 0.0
	y = y.normalized() if y.length > 1e-4 else Vector((0, -1, 0))
	z = g.to_3x3().col[2].copy()
	z.x = 0.0
	z = (z - y * z.dot(y))
	z = z.normalized() if z.length > 1e-4 else Vector((0, 0, 1))
	m = Matrix((y.cross(z), y, z)).transposed().to_4x4()
	m.translation = tail
	ob.parent = None
	ob.matrix_world = m


def preview_prop(rig, kind):
	"""One preview prop object riding on grip_r (hidden until a clip shows it)."""
	verts, faces = [], []
	for (cx, cy, cz), (hx, hy, hz) in PROP_BOXES[kind]:
		b = len(verts)
		verts += [(cx + sx * hx, cy + sy * hy - 0.05, cz + sz * hz) for sy in (-1, 1) for sx in (-1, 1) for sz in (-1, 1)]
		faces += [tuple(b + i for i in f) for f in ((0, 1, 3, 2), (4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3))]
	me = bpy.data.meshes.new(f"preview_prop_{kind}")
	me.from_pydata(verts, [], faces)
	ob = bpy.data.objects.new(f"preview_prop_{kind}", me)
	bpy.context.scene.collection.objects.link(ob)
	ob.parent, ob.parent_type, ob.parent_bone = rig, "BONE", "grip_r"   # bone children sit at the tail: -0.05
	ob.matrix_parent_inverse = Matrix.Identity(4)
	ob.hide_render = True
	return ob


def previews(rig, out, rest):
	"""Frames for phone previews of the attacks (Tools/swing_previews/make_gifs.py turns them into GIFs): every clip
	named (a name, or a prefix ending in *; none = every strike) rendered at twice the clip's rate, front quarter and side,
	to <out>/<clip>/<NNN>_<view>.png. Changes nothing in the rig file."""
	names = [a.name for a in sorted(bpy.data.actions, key=lambda a: a.name)
			if (not rest and is_strike(a.name)) or any(a.name == r or (r.endswith("*") and a.name.startswith(r[:-1])) for r in rest)]
	sc = bpy.context.scene
	sc.render.engine = "BLENDER_WORKBENCH"
	sc.display.shading.light = "STUDIO"
	sc.display.shading.color_type = "TEXTURE"
	sc.display.shading.show_cavity = True
	sc.render.resolution_x, sc.render.resolution_y = 360, 520
	sc.render.film_transparent = False
	if sc.world is None:
		sc.world = bpy.data.worlds.new("w")
	sc.world.color = (0.32, 0.34, 0.36)
	cam_data = bpy.data.cameras.new("preview_cam")
	cam_data.type = "ORTHO"
	cam_data.ortho_scale = 2.6
	cam = bpy.data.objects.new("preview_cam", cam_data)
	sc.collection.objects.link(cam)
	sc.camera = cam
	target = V(0, 0, 1.0)
	views = (("front", V(0.25, -1, 0.12)), ("side", V(-1, -0.1, 0.08)))
	proxy = bpy.data.objects.get("sword_proxy")
	reach = {"dagger": (0.08, 0.28), "onehand": (0.12, 0.75), "spear": (0.7, 1.3), "twohand": (0.25, 1.05)}
	blades, props = {}, {}
	if proxy is None:                                   # no proxy in the file: a flat blade on grip_r for each weapon class,
		for cls, (back, fwd) in reach.items():          # wide along the grip's Z (the edge), thin along X
			ys, x, z = (-back, fwd), 0.006, 0.022
			verts = [(sx * x, y - 0.05, sz * z) for y in ys for sx in (-1, 1) for sz in (-1, 1)]
			faces = [(0, 1, 3, 2), (4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3)]
			me = bpy.data.meshes.new(f"preview_blade_{cls}")
			me.from_pydata(verts, [], faces)
			ob = bpy.data.objects.new(f"preview_blade_{cls}", me)
			sc.collection.objects.link(ob)
			ob.parent, ob.parent_type, ob.parent_bone = rig, "BONE", "grip_r"   # bone children sit at the tail: -0.05
			ob.matrix_parent_inverse = Matrix.Identity(4)
			ob.hide_render = True
			blades[cls] = ob
	for name in names:
		use_action(rig, bpy.data.actions[name])
		if proxy is not None:
			proxy.hide_render = not name.startswith(("onehand", "dagger", "spear", "twohand"))
		for cls, ob in blades.items():
			ob.hide_render = not name.startswith(cls)
		shown = PREVIEW_PROPS.get(name)
		if shown and shown[0] not in props:
			props[shown[0]] = preview_prop(rig, shown[0])
		if proxy is not None and shown:
			proxy.hide_render = True
		lo, hi = bpy.context.scene.frame_start, bpy.context.scene.frame_end
		folder = os.path.join(out, name)
		os.makedirs(folder, exist_ok=True)
		steps = int(round((hi - lo) * 2))
		for i in range(steps + 1):
			f = lo + i * 0.5
			sc.frame_set(int(math.floor(f)), subframe=f - math.floor(f))
			for kind, ob in props.items():                   # a prop that appears or goes away part way (weapon_stow / _draw)
				t = (f - lo) / pm.FPS
				ob.hide_render = not (shown and kind == shown[0] and shown[1] <= t <= shown[2])
				if kind in IN_PLANE_PROPS and not ob.hide_render:
					place_in_plane(rig, ob)
			for view, direction in views:
				cam.location = target + direction.normalized() * 6.0
				cam.rotation_euler = (target - cam.location).to_track_quat("-Z", "Y").to_euler()
				sc.render.filepath = os.path.join(folder, f"{i:03d}_{view}.png")
				bpy.ops.render.render(write_still=True)
		print(f"[previews] {name}: {steps + 1} frames, frames {lo}-{hi}")
	bpy.data.objects.remove(cam, do_unlink=True)
	for ob in list(blades.values()) + list(props.values()):
		bpy.data.objects.remove(ob, do_unlink=True)
	print(f"[previews] {len(names)} clips: {' '.join(names)}")


def main():
	argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else ["blockout"]
	mode, rest = argv[0], argv[1:]
	bpy.ops.wm.open_mainfile(filepath=pm.RIG_BLEND)
	rig = bpy.data.objects[pm.RIG_NAME]
	bpy.context.scene.render.fps = pm.FPS
	if mode == "blockout":
		force = "--force" in rest
		asked = [a for a in rest if not a.startswith("--")]   # clip names, or prefix* for every clip starting so
		names = [n for n in CLIPS if any(n == a or (a.endswith("*") and n.startswith(a[:-1])) for a in asked)] if asked else list(CLIPS)
		for a in asked:
			if not any(n == a or (a.endswith("*") and n.startswith(a[:-1])) for n in CLIPS):
				raise SystemExit(f"blockout: no clip {a}")
		blockout(rig, names, force)
		for n in names:
			measure(rig, bpy.data.actions[n])
		use_action(rig, bpy.data.actions[names[0]])
		bpy.ops.wm.save_mainfile()
	elif mode == "loosen":
		loosen(rig, rest)
		use_action(rig, bpy.data.actions["idle"] if bpy.data.actions.get("idle") else bpy.data.actions[0])
		bpy.ops.wm.save_mainfile()
	elif mode == "cock":
		cock(rig, rest)
		for n in rest:
			measure(rig, bpy.data.actions[n])
		use_action(rig, bpy.data.actions["idle"] if bpy.data.actions.get("idle") else bpy.data.actions[0])
		bpy.ops.wm.save_mainfile()
	elif mode == "check":
		for a in bpy.data.actions:
			if not rest or a.name in rest:
				measure(rig, a)
		fails = _WRIST.get("fails", [])
		print(f"[wrist-check] {len(fails)} clips fail: {' '.join(fails) if fails else 'none'}")
		fails = _ELBOW["fails"]
		print(f"[elbow-check] {len(fails)} clips fail: {' '.join(fails) if fails else 'none'}")
		fails = _BLADE["fails"]
		print(f"[blade-check] {len(fails)} clips fail: {' '.join(fails) if fails else 'none'}")
		fails = _HANDLE["fails"]
		print(f"[handle-check] {len(fails)} clips fail: {' '.join(fails) if fails else 'none'}")
	elif mode == "armdump":                                # armdump <file.json.gz> [clip or prefix* ...]
		arm_dump(rig, rest[0], rest[1:])
	elif mode == "regrip":                                 # regrip [clip or prefix* ...]: the weapon fingers round the handle
		regrip(rig, rest)
		use_action(rig, bpy.data.actions["idle"] if bpy.data.actions.get("idle") else bpy.data.actions[0])
		bpy.ops.wm.save_mainfile()
	elif mode == "export":
		export(rig, rest)
	elif mode == "strikeblade":
		strike_blade(rig)
	elif mode == "render":
		render(rig, rest[0], rest[1], int(rest[2]) if len(rest) > 2 else 8)
	elif mode == "previews":                               # previews <dir> [clip or prefix* ...]: frames for phone GIFs
		previews(rig, rest[0], rest[1:])
	elif mode == "sheet":                                  # sheet <dir> <n> <clip or prefix*> ...: n frames of each, front + side
		for a in sorted(bpy.data.actions, key=lambda a: a.name):
			if any(a.name == r or (r.endswith("*") and a.name.startswith(r[:-1])) for r in rest[2:]):
				render(rig, a.name, rest[0], int(rest[1]), views=(("front", V(0.25, -1, 0.12)), ("side", V(-1, -0.1, 0.08))))
	else:
		raise SystemExit(f"unknown mode {mode}")


if __name__ == "__main__":
	main()
