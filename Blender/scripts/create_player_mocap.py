"""
Locomotion for the project's own player model from motion capture (Mark 2026-12-02: walk / run / crouch cycles
come from retargeted mocap, combat stays hand-keyed).

	"C:/Program Files/Blender Foundation/Blender 5.1/blender.exe" -b --python Blender/scripts/create_player_mocap.py [-- clip ...] [--force]

Source: the CMU Graphics Lab Motion Capture Database (mocap.cs.cmu.edu, free for any use), BVH conversions in
Blender/mocap/cmu/. Each row of SOURCES picks the best looping stretch of one capture and writes it into
Assets/models/player/body/player_rig_v1.blend as an action keyed on the rig's controls (every frame, 30 fps), so
it is edited and exported exactly like a hand-keyed clip (create_player_anims.py -- export). An action that already
exists in the rig file is left alone unless --force.

What the retarget does, in order:
	1. reads the BVH (world positions + rotations per joint), converts it to our space (metres, Z up, facing -Y)
	2. finds the cleanest full stride: a start frame and a period where the feet, their speeds and the heading
	   match up again, on a straight stretch
	3. turns the stretch so the body faces -Y, removes the steady travel (the clip plays in place; body sway and
	   bob stay), starts it on the left foot's lead, and bends the last frames onto the first so the loop is exact
	4. scales leg and arm reach to our proportions and poses the rig: hips + spine + head from the captured
	   rotations, feet and hands through the IK controls, knees and elbows through the poles
A sideways capture gives one direction; the other is its mirror image.
"""

import json
import math
import os
import sys

import bpy
import numpy as np
from mathutils import Matrix, Quaternion, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
	sys.path.insert(0, HERE)
import create_player_anims as pa  # noqa: E402
import create_player_model as pm  # noqa: E402

MOCAP_DIR = os.path.join(os.path.dirname(HERE), "mocap", "cmu")
SPEEDS_JSON = os.path.join(pm.MODEL_DIR, "player_clip_speeds.json")
V = pm.V

# clip: (capture, wanted travel direction in the body's frame, options)
#   speed:  the speed in the GAME this clip stands for (m/s). The capture is slower than the pawn (which jogs at
#           4.5 m/s and runs at 5.85), so the stride is lengthened (up to MAX_STRIDE) and the rest is made up by
#           playing the stretch faster; the clip then covers ground at exactly this speed and the graph's movement
#           blend is laid out in real metres per second
#   mirror: also write the mirror image under this name
#   reverse: play the stretch backwards and stand the trunk up: the back-pedal. No capture back-pedals at the pawn's
#           4.5 m/s (the fastest reaches 2.5 and slides); a forward jog run backwards plants its feet at the right speed
#   turn / counter: the fast strafe, cut from the forward jog (the captured side shuffles top out near 2 m/s and sit low
#           and wide). The feet's stride is laid along the sideways travel, the pelvis and the legs' own layout are turned
#           only `turn` degrees toward it, and the chest, arms and head are turned `counter` degrees back: the body
#           crosses its steps sideways with the hips a little open (22 degrees: at 38 the waist still showed its twist) and the chest facing ahead. (Turned the whole 80
#           degrees with the chest wrung 55 back it ran side-on with its waist twisted in two.)
SOURCES = {
	"walk_f": ("69_01", "f", {"speed": 1.6}),
	"walk_b": ("69_34", "b", {"speed": 1.2, "square": True}),
	"walk_l": ("69_42", "side", {"speed": 1.0, "mirror": "walk_r"}),
	"run_f": ("09_01", "f", {"speed": 4.5}),
	"run_b": ("09_01", "f", {"speed": 4.5, "reverse": True}),
	"run_l": ("09_01", "f", {"speed": 4.5, "turn": 45, "counter": 45, "mirror": "run_r"}),
	"sprint_f": ("09_01", "f", {"speed": 5.85}),
	"crouch_walk_f": ("136_09", "f", {"speed": 1.6}),
	"crouch_walk_b": ("136_11", "b", {"speed": 1.2}),
	"crouch_walk_l": ("139_14", "side", {"speed": 1.4, "mirror": "crouch_walk_r"}),
}
MAX_STRIDE = 1.3
# Mark 2026-12-21: "Running jumping ... seem too light of an animation. I want them like exaggerated": the run kept 15 %
# of the pelvis's swing and 30 % of the ribcage's, and 60 % of the hips' bob, and read as a stiff glide. More of each
# now; still well short of the capture's full wring (the waist read as wringing itself at 1).
TRUNK_SWING = (0.5, 0.7)       # how much of the captured swing the pelvis and the ribcage keep (1 = as captured)
HIPS_SWAY = (1.0, 1.0, 1.8)    # and of the pelvis's travel about its average place: side to side, fore and aft, up and down
HIPS_LEAN = 0.85               # the pelvis leans this share of the whole trunk's lean; the ribcage takes all of it. One straight line
                               # from hip joints to neck: a capture's own pelvis tips back (a hollow back), and an upright pelvis
                               # under a leaning chest creases the belly
MAX_LEAN = 20.0                # degrees the trunk leans at most (the captured runner leans 20; 11 until 2026-12-21)
MAX_RATE = 2.0          # past this a capture turns into a blur: the clip keeps its place in the blend and the feet slide instead

JOINTS = {
	"hips": "Hips", "spine": "Spine", "chest": "Spine1", "neck_base": "Neck", "head": "Head", "head_top": "Head_end",
	"hip_l": "LeftUpLeg", "knee_l": "LeftLeg", "ankle_l": "LeftFoot", "toe_l": "LeftToeBase",
	"hip_r": "RightUpLeg", "knee_r": "RightLeg", "ankle_r": "RightFoot", "toe_r": "RightToeBase",
	"shoulder_l": "LeftArm", "elbow_l": "LeftForeArm", "wrist_l": "LeftHand",
	"shoulder_r": "RightArm", "elbow_r": "RightForeArm", "wrist_r": "RightHand",
}
C = np.array([[1.0, 0, 0], [0, 0, -1.0], [0, 1.0, 0]])        # BVH (Y up, facing +Z) -> ours (Z up, facing -Y)


# ------------------------------------------------------------------ BVH
def read_bvh(path):
	"""-> names, world positions [joint][frame, 3] (BVH units), world rotations [joint][frame, 3, 3], rest
	positions [joint][3], seconds per frame."""
	with open(path) as f:
		tokens = f.read().split()
	i, stack, joints = 0, [], []          # joints: name, parent index, offset, channels
	while tokens[i] != "MOTION":
		t = tokens[i]
		if t in ("ROOT", "JOINT"):
			joints.append({"name": tokens[i + 1], "parent": stack[-1] if stack else -1, "channels": []})
			pending = len(joints) - 1
			i += 2
		elif t == "End":
			joints.append({"name": joints[stack[-1]]["name"] + "_end", "parent": stack[-1], "channels": []})
			pending = len(joints) - 1
			i += 2
		elif t == "{":
			stack.append(pending)
			i += 1
		elif t == "}":
			stack.pop()
			i += 1
		elif t == "OFFSET":
			joints[stack[-1]]["offset"] = np.array([float(x) for x in tokens[i + 1:i + 4]])
			i += 4
		elif t == "CHANNELS":
			n = int(tokens[i + 1])
			joints[stack[-1]]["channels"] = tokens[i + 2:i + 2 + n]
			i += 2 + n
		else:
			i += 1
	frames = int(tokens[i + 2])
	dt = float(tokens[i + 5])
	data = np.array(tokens[i + 6:], dtype=np.float64).reshape(frames, -1)

	def rot(axis, deg):
		a = np.radians(deg)
		c, s = np.cos(a), np.sin(a)
		m = np.zeros((len(a), 3, 3))
		j, k = {"X": (1, 2), "Y": (2, 0), "Z": (0, 1)}[axis]
		ax = "XYZ".index(axis)
		m[:, ax, ax] = 1
		m[:, j, j], m[:, k, k], m[:, j, k], m[:, k, j] = c, c, -s, s
		return m

	col, pos, rots, rest = 0, [], [], []
	eye = np.tile(np.eye(3), (frames, 1, 1))
	for jn in joints:
		local, trans = eye, np.tile(jn["offset"], (frames, 1))
		for ch in jn["channels"]:
			if ch.endswith("position"):
				trans = trans.copy()
				trans[:, "XYZ".index(ch[0])] = data[:, col] if jn["parent"] < 0 else trans[:, "XYZ".index(ch[0])] + data[:, col]
			else:
				local = local @ rot(ch[0], data[:, col])
			col += 1
		p = jn["parent"]
		if p < 0:
			pos.append(trans)
			rots.append(local)
			rest.append(np.zeros(3))
		else:
			pos.append(pos[p] + np.einsum("fij,fj->fi", rots[p], trans))
			rots.append(rots[p] @ local)
			rest.append(rest[p] + jn["offset"])
	return [j["name"] for j in joints], pos, rots, rest, dt


class Capture:
	def __init__(self, name):
		names, pos, rots, rest, self.dt = read_bvh(os.path.join(MOCAP_DIR, name + ".bvh"))
		idx = {n: i for i, n in enumerate(names)}
		self.name = name
		rest_c = {k: C @ rest[idx[j]] for k, j in JOINTS.items()}
		# metres: our leg (hip joint to ankle) over theirs
		leg = np.linalg.norm(rest_c["hip_l"] - rest_c["knee_l"]) + np.linalg.norm(rest_c["knee_l"] - rest_c["ankle_l"])
		ours = (pm.HIP - pm.KNEE).length + (pm.KNEE - pm.ANKLE).length
		self.scale = ours / leg
		self.arm_scale = (pa.UPPER + pa.FORE) / (self.scale * (np.linalg.norm(rest_c["shoulder_l"] - rest_c["elbow_l"])
												+ np.linalg.norm(rest_c["elbow_l"] - rest_c["wrist_l"])))
		self.pos = {k: (pos[idx[j]] @ C.T) * self.scale for k, j in JOINTS.items()}
		self.rot = {k: np.einsum("ij,fjk,lk->fil", C, rots[idx[j]], C) for k, j in JOINTS.items()}
		self.frames = len(self.pos["hips"])
		fwd = self.rot["hips"] @ np.array([0.0, -1.0, 0.0])
		self.heading = np.unwrap(np.arctan2(fwd[:, 0], -fwd[:, 1]))        # 0 = facing -Y, + toward +X

	def stride(self, want, retime=1.0):
		"""The cleanest full stride travelling `want` (f / b / side): (start frame, frames)."""
		dt, n = self.dt, self.frames
		hips = self.pos["hips"]
		c, s = np.cos(self.heading), np.sin(self.heading)

		def local(v):           # world xy -> the body's frame (x = its left... our +X, y = our Y: -Y is ahead)
			return np.stack([v[:, 0] * c + v[:, 1] * s, -v[:, 0] * s + v[:, 1] * c, v[:, 2]], axis=1)

		feat = np.concatenate([local(self.pos["ankle_l"] - hips), local(self.pos["ankle_r"] - hips)], axis=1)
		vel = np.gradient(feat, dt, axis=0)
		hv = local(np.gradient(hips, dt, axis=0))
		best = None
		for period in range(int(0.55 / dt), int(2.2 / dt), 2):
			a = np.arange(8, n - period - 8, 3)
			if len(a) == 0:
				continue
			b = a + period
			err = np.linalg.norm(feat[b] - feat[a], axis=1) + 0.12 * np.linalg.norm(vel[b] - vel[a], axis=1)
			err += 0.25 * np.abs(hips[b, 2] - hips[a, 2]) * 4
			turn = np.abs(self.heading[b] - self.heading[a])
			csum = np.cumsum(np.vstack([np.zeros(3), hv]), axis=0)
			mean_v = (csum[b] - csum[a]) / period
			speed = np.linalg.norm(mean_v[:, :2], axis=1)
			if want == "f":
				ok = (-mean_v[:, 1] > 0.75 * speed)
			elif want == "b":
				ok = (mean_v[:, 1] > 0.75 * speed)
			else:
				ok = (np.abs(mean_v[:, 0]) > 0.75 * speed)
			ok &= (speed > 0.35) & (turn < math.radians(6))
			# a half stride also brings the hips back: demand that the feet are far apart half way
			half = a + period // 2
			ok &= np.linalg.norm(feat[half] - feat[a], axis=1) > 0.25
			score = np.where(ok, err, 1e9)
			k = int(np.argmin(score))
			if score[k] < 1e8 and (best is None or score[k] < best[0]):
				best = (float(score[k]), int(a[k]), period, float(speed[k]), mean_v[k].copy())
		if best is None:
			raise RuntimeError(f"{self.name}: no clean '{want}' stride found")
		return best


# ------------------------------------------------------------------ one clip's data, in place and looping
def quat(m):
	return Matrix(m.tolist()).to_quaternion()


def build_cycle(cap, want, retime=1.0, stride=1.0):
	score, a, period, speed, mean_v = cap.stride(want)
	seconds = period * cap.dt / retime
	count = max(8, int(round(seconds * pm.FPS)))
	src = a + np.arange(count + 1) * (period / count)                 # count + 1 samples: the last closes the loop
	lo, frac = np.floor(src).astype(int), (src - np.floor(src))[:, None]

	def sample(arr):
		return arr[lo] * (1 - frac) + arr[lo + 1] * frac

	heading = float(np.mean(cap.heading[a:a + period]))
	yaw = np.array([[math.cos(heading), math.sin(heading), 0], [-math.sin(heading), math.cos(heading), 0], [0, 0, 1.0]])
	pos = {k: sample(v) @ yaw.T for k, v in cap.pos.items()}
	rot = {}
	for k, v in cap.rot.items():
		m = np.einsum("ij,fjk->fik", yaw, v)
		qs = [quat(m[i]) for i in lo]
		qn = [quat(m[i + 1]) for i in lo]
		rot[k] = [q0.slerp(q1, float(f)) for q0, q1, f in zip(qs, qn, frac[:, 0])]

	# in place: take the steady travel out, keep the sway
	travel = (pos["hips"][-1] - pos["hips"][0]) * np.array([1, 1, 0])
	ramp = np.linspace(0, 1, count + 1)[:, None]
	for k in pos:
		pos[k] = pos[k] - travel * ramp
	centre = pos["hips"].mean(axis=0) * np.array([1, 1, 0])
	ground = min(pos["ankle_l"][:, 2].min(), pos["ankle_r"][:, 2].min())
	for k in pos:
		pos[k] = pos[k] - centre - np.array([0, 0, ground - pm.ANKLE.z])

	# start on the left foot's lead (along the travel), so every cycle blends in step with the others
	direction = travel[:2] / max(1e-6, np.linalg.norm(travel[:2]))
	lead = (pos["ankle_l"][:-1, :2] - pos["ankle_r"][:-1, :2]) @ direction
	shift = int(np.argmax(lead))

	def close(arr):         # bend the end onto the start, then roll the start to the lead frame
		arr = arr - (arr[-1] - arr[0]) * ramp
		body = np.roll(arr[:-1], -shift, axis=0)
		return np.vstack([body, body[:1]])

	pos = {k: close(v) for k, v in pos.items()}
	for k, qs in rot.items():
		fix = qs[0] @ qs[-1].inverted()
		out = [Matrix.Identity(3).to_quaternion().slerp(fix, i / count) @ q for i, q in enumerate(qs)]
		body = out[:-1][shift:] + out[:-1][:shift]
		rot[k] = body + body[:1]
	speed_out = float(np.linalg.norm(travel[:2])) / seconds
	if stride != 1.0:       # longer steps: the legs reach further along the travel, the body stays where it was
		along = np.array([direction[0], direction[1], 0.0])
		for k, share in (("ankle", 1.0), ("toe", 1.0), ("knee", 0.5)):
			for sn in ("l", "r"):
				rel = pos[f"{k}_{sn}"] - pos["hips"]
				pos[f"{k}_{sn}"] = pos[f"{k}_{sn}"] + np.outer(rel @ along, along) * ((stride - 1.0) * share)
		speed_out *= stride
	return {"pos": pos, "rot": rot, "count": count, "speed": speed_out, "seconds": seconds,
			"side_sign": float(np.sign(travel[0])),
			"note": f"{cap.name} frames {a}-{a + period} (loop error {score:0.3f}), played x{retime:0.2f}, stride x{stride:0.2f}"}


UPPER_JOINTS = ("spine", "chest", "neck_base", "head", "head_top", "shoulder_l", "elbow_l", "wrist_l", "shoulder_r", "elbow_r", "wrist_r")


def turn_upper(cyc, m, q, pivot):
	"""Turns the trunk, head and arms by the 3x3 `m` (quaternion `q`) about a per-frame pivot; the legs stay."""
	pos = dict(cyc["pos"])
	for k in UPPER_JOINTS:
		pos[k] = pivot + (cyc["pos"][k] - pivot) @ m.T
	rot = dict(cyc["rot"])
	rot["head"] = [q @ r for r in cyc["rot"]["head"]]
	return dict(cyc, pos=pos, rot=rot)


def reversed_cycle(cyc, lean_back=3.0):
	"""The stretch played backwards (it now travels the other way), the trunk stood up from its forward lean."""
	pos = {k: v[::-1].copy() for k, v in cyc["pos"].items()}
	rot = {k: list(reversed(v)) for k, v in cyc["rot"].items()}
	out = dict(cyc, pos=pos, rot=rot, note=cyc["note"] + ", reversed")
	mid = (pos["hip_l"] + pos["hip_r"]) * 0.5
	up = pos["neck_base"] - mid
	lean = float(np.mean(np.arctan2(-up[:, 1], up[:, 2])))
	a = -(lean + math.radians(lean_back))
	m = np.array([[1, 0, 0], [0, math.cos(a), -math.sin(a)], [0, math.sin(a), math.cos(a)]])
	return turn_upper(out, m, Matrix(m.tolist()).to_quaternion(), mid)


RUN_FIST = 0.8          # how far the fingers close on a run or a sprint (1 = a fist)
# The arms are placed in the CHEST's frame: the captured arm as its own ribcage saw it, set on our steadied chest. Left in
# world space they kept the whole captured twist the chest no longer makes, so each elbow flared 0-22 degrees out and the
# upper arm rolled 45 degrees every stride ("the biceps are like swaying", Mark 2026-12-13). What sideways travel the
# elbow and the wrist still have about their average over the cycle keeps this share.
ARM_SWAY = 0.2
RUN_LEAN = 8.0          # a run or sprint leans this many degrees further forward than the capture (cartoony, 2026-12-21)
FOOT_LIFT = 1.35        # and lifts each foot this much higher off the ground through its swing (knees up, heels kicked up)
ARM_PUMP_STRAFE = 1.4   # the same on the diagonal strafe runs (run_l / run_r)
ARM_PUMP = 2.0          # on a run or sprint the elbow and wrist swing fore and aft and up this much further than captured (2026-12-21)
POLE_SMOOTH = 3         # passes of a 1-2-1 average round the loop over each elbow pole
TOE_OUT = 5.0           # degrees a planted foot points out from straight ahead
FLAT = 0.02             # a foot whose ankle is within this of its lowest point (m) is standing flat
FLAT_AGREE = 5.0        # degrees: the flat frames kept for the measurement agree this closely


def foot_fix(cyc):
	"""What the captured ankle rotations are off by, per foot. The capture's joint angles are measured from ITS zero
	pose, in which a foot is not our foot standing flat and pointing ahead: used as they are (rot @ our rest foot) both
	feet stood 10-20 degrees toe-in through every walk and run (Mark 2026-12-10: "the feet look to be in bad
	orientation"). The offset is one fixed turn in the foot's own frame, so it is measured where the answer is known -
	the frames a foot stands flat on the ground, where it should be level and point TOE_OUT degrees out - and returned
	as the turn that puts it there (applied as rot @ fix @ rest, in bake). Taken from the capture's own straight stretch,
	before a cycle is turned, reversed or mirrored."""
	out = {}
	for sn, side in (("l", 1.0), ("r", -1.0)):
		z = cyc["pos"][f"ankle_{sn}"][:, 2]
		flat = [i for i in range(cyc["count"]) if z[i] <= z.min() + FLAT]
		want = Matrix.Rotation(math.radians(TOE_OUT * side), 3, "Z")
		# a turn about Z by +a carries -Y toward +X, our left: a left foot's toes go out
		fixes = [(cyc["rot"][f"ankle_{sn}"][i].to_matrix().inverted() @ want).to_quaternion() for i in flat]

		def mean(quats):
			total = Vector((0.0, 0.0, 0.0, 0.0))
			for q in quats:
				total += Vector(q) if Vector(q).dot(Vector(quats[0])) >= 0 else -Vector(q)
			m = Quaternion()
			m.w, m.x, m.y, m.z = total
			m.normalize()
			return m

		# a low ankle is not always a flat foot (the heel strike and the roll onto the toes of a walk): the frames that
		# disagree with the rest are dropped, three times over, down to the ones within FLAT_AGREE of their own average
		fix = mean(fixes)
		for _ in range(3):
			off = [math.degrees(fix.rotation_difference(q).angle) for q in fixes]
			keep = [q for q, d in zip(fixes, off) if d <= max(FLAT_AGREE, sorted(off)[len(off) // 2])]
			fix = mean(keep)
		spread = max(math.degrees(fix.rotation_difference(q).angle) for q in keep)
		print(f"[mocap] foot_{sn}: the capture's ankle is {math.degrees(fix.angle):0.1f} degrees off ours over {len(keep)} of {len(flat)} low frames (they agree within {spread:0.1f})")
		out[sn] = fix
	return out


LEG_JOINTS = ("knee", "ankle", "toe")
STANCE = 1.0            # each foot's average place, out from the body's centre line, as a share of the hip joint's own offset
STANCE_MIN = 0.05       # and never closer to the centre line than this (m)


def widened(cyc):
	"""A forward or backward cycle with the feet set under the hip joints. The captured walkers and runners are slim and
	land on one line; on this body (wide pelvis, heavy thighs) that crossed the legs under it - a tightrope run."""
	pos = dict(cyc["pos"])
	mid = (cyc["pos"]["hip_l"] + cyc["pos"]["hip_r"]) * 0.5
	for sn, side in (("l", 1.0), ("r", -1.0)):
		out = (cyc["pos"][f"ankle_{sn}"] - mid)[:, 0] * side
		move = max(0.0, pm.HIP.x * STANCE - float(out.mean()))
		move = move + np.maximum(0.0, STANCE_MIN - (out + move))
		for k, share in (("knee", 0.6), ("ankle", 1.0), ("toe", 1.0)):
			shifted = cyc["pos"][f"{k}_{sn}"].copy()
			shifted[:, 0] += move * side * share
			pos[f"{k}_{sn}"] = shifted
	return dict(cyc, pos=pos, note=cyc["note"] + ", feet under the hips")


def turned_cycle(cyc, turn, counter):
	"""The forward cycle as a run to the left: the body turned `turn` degrees to the left about the vertical, each leg's
	reach along the old travel laid along the new one (straight left), the upper body turned `counter` back."""
	def about_z(deg):
		a = math.radians(deg)
		return np.array([[math.cos(a), -math.sin(a), 0], [math.sin(a), math.cos(a), 0], [0, 0, 1.0]])
	m = about_z(turn)
	q = Matrix(m.tolist()).to_quaternion()
	pos = {k: v @ m.T for k, v in cyc["pos"].items()}
	ahead, left = np.array([0.0, -1.0, 0.0]), np.array([1.0, 0.0, 0.0])
	for k in LEG_JOINTS:
		for sn in ("l", "r"):
			rel = cyc["pos"][f"{k}_{sn}"] - cyc["pos"][f"hip_{sn}"]
			along = rel @ ahead
			rest = rel - np.outer(along, ahead)
			pos[f"{k}_{sn}"] = pos[f"hip_{sn}"] + rest @ m.T + np.outer(along, left)
	foot = Matrix(about_z(turn + (90 - turn) * 0.4).tolist()).to_quaternion()
	rot = {k: [(foot if k.startswith("ankle") else q) @ r for r in v] for k, v in cyc["rot"].items()}
	out = dict(cyc, pos=pos, rot=rot, note=cyc["note"] + f", turned {turn} / upper body {counter} back")
	back = about_z(-counter)
	return turn_upper(out, back, Matrix(back.tolist()).to_quaternion(), out["pos"]["spine"] * np.array([1.0, 1.0, 0.0]) + out["pos"]["spine"] * np.array([0.0, 0.0, 1.0]))


def mirrored(cyc):
	flip = np.array([-1.0, 1.0, 1.0])
	pos, rot = {}, {}
	half = cyc["count"] // 2

	def swap(k):
		return k[:-2] + ("_r" if k.endswith("_l") else "_l") if k[-2:] in ("_l", "_r") else k

	def roll(seq):          # the mirror leads with the other foot: half a stride on puts the left foot back in front
		body = list(seq[:-1])
		body = body[half:] + body[:half]
		return body + body[:1]

	for k, v in cyc["pos"].items():
		pos[swap(k)] = np.array(roll(list(v * flip)))
	for k, qs in cyc["rot"].items():
		rot[swap(k)] = roll([type(q)((q.w, q.x, -q.y, -q.z)) for q in qs])
	if "foot_fix" in cyc:
		cyc = dict(cyc, foot_fix={swap("x_" + sn)[-1]: type(q)((q.w, q.x, -q.y, -q.z)) for sn, q in cyc["foot_fix"].items()})
	return dict(cyc, pos=pos, rot=rot, side_sign=-cyc["side_sign"], note=cyc["note"] + ", mirrored")


# ------------------------------------------------------------------ onto the rig
def bake(rig, poser, name, cyc, arm_scale):
	# the diagonal strafe runs swing the arms across a turned chest: a full pump bent the outside wrist 64-70 degrees ulnar
	pump = ARM_PUMP_STRAFE if name in ("run_l", "run_r") else ARM_PUMP
	lean_more = cyc["speed"] > 3.0 and RUN_LEAN and name in ("run_f", "run_l", "run_r", "sprint_f")
	old = bpy.data.actions.get(name)
	if old is not None:
		bpy.data.actions.remove(old)
	rig.animation_data_create()
	action = bpy.data.actions.new(name)
	action.use_fake_user = True
	action["loop"], action["fade"], action["speed"] = True, 0.2, float(cyc["speed"])
	rig.animation_data.action = action
	rig.animation_data.action_slot = action.slots.new(id_type="OBJECT", name=rig.name)
	poser.prev_q, poser.prev_arm = {}, {}
	pb, rest = poser.pb, poser.rest
	pos, rot = cyc["pos"], cyc["rot"]
	chain = ["hips", "spine_01", "spine_02", "chest", "neck", "head"]

	def frame_of(across, up):
		"""Where a body part faces, from two things that are real in any capture: the line across it (right to
		left) and the line up it. The capture's own joint angles are not used for the trunk - its zero pose is
		not a person standing straight, so they carry a built-in stoop."""
		z = Vector(up).normalized()
		x = Vector(across)
		x = (x - z * x.dot(z)).normalized()
		return Matrix((x, z.cross(x), z)).transposed()

	# The trunk: a captured runner's pelvis and ribcage swing against each other every stride, and on a bare, muscular
	# body that reads as the waist wringing itself. Each keeps only TRUNK_SWING of its swing about its own average over
	# the cycle (the average carries the lean, and a strafe's turn). The feet are IK, so they stay where they were.
	def trunk(i):
		mid = (Vector(pos["hip_l"][i]) + Vector(pos["hip_r"][i])) * 0.5
		whole = (Vector(pos["neck_base"][i]) - mid).normalized()
		lean = math.degrees(whole.angle(V(0, 0, 1)))
		if lean > MAX_LEAN:
			whole = V(0, 0, 1).slerp(whole, MAX_LEAN / lean)
		if lean_more:                                        # -Y is ahead; a backward run keeps the capture's lean
			whole = (whole + V(0, -1, 0) * math.tan(math.radians(RUN_LEAN))).normalized()
		return (frame_of(pos["hip_l"][i] - pos["hip_r"][i], V(0, 0, 1).slerp(whole, HIPS_LEAN)).to_quaternion(),
				frame_of(pos["shoulder_l"][i] - pos["shoulder_r"][i], whole).to_quaternion())

	def average(quats):
		total = Vector((0.0, 0.0, 0.0, 0.0))
		for q in quats:
			total += Vector(q) if Vector(q).dot(Vector(quats[0])) >= 0 else -Vector(q)
		q = Quaternion()
		q.w, q.x, q.y, q.z = total                         # (Vector.normalized() leaves a 4-vector's last component alone)
		q.normalize()
		return q

	trunks = [trunk(i) for i in range(cyc["count"] + 1)]
	steady = [average([t[k] for t in trunks]) for k in (0, 1)]
	if cyc.get("square"):                                    # the actor walked backwards looking over a shoulder: chest over the hips
		steady[1] = steady[0]

	# each arm as the captured ribcage saw it: elbow and wrist from the shoulder, in the chest's frame (x across, to the left)
	arms, arm_mid, arm_pump_mid = {}, {}, {}
	for sn, _ in pm.SIDES:
		arms[sn] = [tuple(trunks[i][1].inverted() @ (Vector(pos[f"{j}_{sn}"][i]) - Vector(pos[f"shoulder_{sn}"][i])) for j in ("elbow", "wrist"))
					for i in range(cyc["count"] + 1)]
		arm_mid[sn] = [sum(a[k].x for a in arms[sn][:-1]) / cyc["count"] for k in (0, 1)]
		arm_pump_mid[sn] = [(sum(a[k].y for a in arms[sn][:-1]) / cyc["count"], sum(a[k].z for a in arms[sn][:-1]) / cyc["count"]) for k in (0, 1)]

	foot_floor = {sn: min(Vector(pos[f"ankle_{sn}"][i]).z for i in range(cyc["count"] + 1)) for sn, _ in pm.SIDES}
	mids = [(Vector(pos["hip_l"][i]) + Vector(pos["hip_r"][i])) * 0.5 for i in range(cyc["count"] + 1)]
	home = sum(mids[:-1], Vector()) / cyc["count"]
	slide = []
	for i in range(cyc["count"] + 1):
		frame = 1 + i
		bpy.context.scene.frame_set(frame)
		poser.reset()
		br = rest["hips"].to_3x3()
		r_hips = steady[0].slerp(trunks[i][0], TRUNK_SWING[0]).to_matrix()
		r_chest = steady[1].slerp(trunks[i][1], TRUNK_SWING[1]).to_matrix()
		# the head keeps a third of its captured nod and tilt: the actors watch their feet, a player looks ahead
		head_up = (Vector(pos["head_top"][i]) - Vector(pos["head"][i])).normalized() * 0.35 + V(0, 0, 0.65)
		r_head = frame_of((rot["head"][i].to_matrix() @ V(1, 0, 0)) * 0.5 + r_chest @ V(1, 0, 0) * 0.5, head_up)
		qh, qc, qd = r_hips.to_quaternion(), r_chest.to_quaternion(), r_head.to_quaternion()
		worlds = {"hips": qh, "spine_01": qh.slerp(qc, 0.33), "spine_02": qh.slerp(qc, 0.66), "chest": qc,
				"neck": qc.slerp(qd, 0.5), "head": qd}
		# our hips bone sits above the hip joints; theirs is not the same point, so the hip joints are what is matched
		joints = home + Vector(a * b for a, b in zip(mids[i] - home, HIPS_SWAY))
		hips_at = joints + r_hips @ (pm.HIPS - V(0, pm.HIP.y, pm.HIP.z))
		pb["hips"].location = br.inverted() @ (hips_at - rest["hips"].translation)
		parent = Matrix.Identity(3)
		for b in chain:
			world = worlds[b].to_matrix()
			m = rest[b].to_3x3()
			pb[b].rotation_quaternion = (m.inverted() @ (parent.inverted() @ world) @ m).to_quaternion()
			parent = world
		for sn, _ in pm.SIDES:
			ankle = Vector(pos[f"ankle_{sn}"][i])
			if cyc["speed"] > 3.0 and FOOT_LIFT != 1.0:
				ankle.z = foot_floor[sn] + (ankle.z - foot_floor[sn]) * FOOT_LIFT
			m = (rot[f"ankle_{sn}"][i].to_matrix() @ cyc["foot_fix"][sn].to_matrix() @ rest[f"ik_foot_{sn}"].to_3x3()).to_4x4()
			m.translation = ankle
			poser.control(f"ik_foot_{sn}", m)
			hip = Vector(pos[f"hip_{sn}"][i])
			knee = Vector(pos[f"knee_{sn}"][i]) - (hip + ankle) * 0.5
			if knee.length < 0.02:
				knee = r_hips @ V(0, -1, 0)
			pb[f"pole_knee_{sn}"].location = rest[f"pole_knee_{sn}"].inverted() @ ((hip + ankle) * 0.5 + knee.normalized() * 0.5)
		bpy.context.view_layer.update()
		poser.refresh_body()                                 # the arms swing past the body, not through it
		for sn, s in pm.SIDES:
			sh = pb[f"upperarm_{sn}"].head.copy()
			elbow, wrist = arms[sn][i][0].copy(), arms[sn][i][1].copy()
			elbow.x = arm_mid[sn][0] + (elbow.x - arm_mid[sn][0]) * ARM_SWAY
			wrist.x = arm_mid[sn][1] + (wrist.x - arm_mid[sn][1]) * ARM_SWAY
			if cyc["speed"] > 3.0:
				for j, p in ((0, elbow), (1, wrist)):
					p.y = arm_pump_mid[sn][j][0] + (p.y - arm_pump_mid[sn][j][0]) * pump
					p.z = arm_pump_mid[sn][j][1] + (p.z - arm_pump_mid[sn][j][1]) * pump
			reach = (r_chest @ wrist) * arm_scale
			hint = r_chest @ (elbow - wrist * 0.5)
			if hint.length < 0.01:
				hint = V(0.3 * s, 1, -0.3)
			inward = r_chest @ V(-s, 0.25, 0)
			poser.free_hand(sn, sh + reach, inward, hint, droop=6)
			# a runner's hands are loose fists; a walker's hang half open (open hands on a run read as chopping the air)
			poser.curl(sn, RUN_FIST if cyc["speed"] > 3.0 else 0.4)
		bpy.context.view_layer.update()
		poser.key(frame)
		slide.append([pb[f"foot_{sn}"].head.copy() for sn, _ in pm.SIDES])
	for fc in pa.channelbag(action).fcurves:
		# the elbow is picked on a ring in 5 degree steps and stepped out of the body where it would pass through: frame
		# to frame that jumps (one elbow 8 degrees out and back within three frames of a run). Eased round the loop.
		if "pole_elbow" in fc.data_path and len(fc.keyframe_points) == cyc["count"] + 1:
			ring = [kp.co[1] for kp in fc.keyframe_points][:-1]
			for _ in range(POLE_SMOOTH):
				ring = [(ring[k - 1] + 2.0 * ring[k] + ring[(k + 1) % len(ring)]) * 0.25 for k in range(len(ring))]
			for k, kp in enumerate(fc.keyframe_points):
				kp.co[1] = ring[k % len(ring)]
		for kp in fc.keyframe_points:
			kp.interpolation = "LINEAR"
		fc.modifiers.new("CYCLES")
	# how far a planted foot drifts from the steady travel it should follow (a foot on the ground moves with the floor)
	print(f"[mocap] {name}: {cyc['count']} frames ({cyc['seconds']:0.2f} s), travel {cyc['speed']:0.2f} m/s - {cyc['note']}")
	return action


def main():
	argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
	force = "--force" in argv
	wanted = [a for a in argv if not a.startswith("--")] or list(SOURCES)
	bpy.ops.wm.open_mainfile(filepath=pm.RIG_BLEND)
	rig = bpy.data.objects[pm.RIG_NAME]
	bpy.context.scene.render.fps = pm.FPS
	poser = pa.Poser(rig)
	caps, speeds = {}, {}
	if os.path.exists(SPEEDS_JSON):
		with open(SPEEDS_JSON) as f:
			speeds = json.load(f)
	for name in wanted:
		capture, want, opts = SOURCES[name]
		targets = [name] + ([opts["mirror"]] if "mirror" in opts else [])
		if not force and all(bpy.data.actions.get(t) is not None for t in targets):
			print(f"[mocap] {name}: already in the rig file, left alone (--force to overwrite)")
			continue
		cap = caps.get(capture) or caps.setdefault(capture, Capture(capture))
		cyc = build_cycle(cap, want)
		if "speed" in opts:
			gain = opts["speed"] / cyc["speed"]
			stride = min(MAX_STRIDE, max(1.0, math.sqrt(gain)))
			print(f"[mocap] {name}: captured at {cyc['speed']:0.2f} m/s, wanted {opts['speed']:0.2f}")
			rate = min(MAX_RATE, gain / stride)
			cyc = build_cycle(cap, want, rate, stride)
			if rate * stride < gain * 0.98:
				print(f"[mocap] {name}: the capture only reaches {cyc['speed']:0.2f} m/s; it stands for {opts['speed']:0.2f} (feet slide)")
			cyc["speed"] = opts["speed"]
		cyc["foot_fix"] = foot_fix(cyc)
		if want in ("f", "b"):
			cyc = widened(cyc)
		cyc["square"] = bool(opts.get("square"))
		if opts.get("reverse"):
			cyc = reversed_cycle(cyc)
		if "turn" in opts:
			left = turned_cycle(cyc, opts["turn"], opts["counter"])
			bake(rig, poser, name, left, cap.arm_scale)
			bake(rig, poser, opts["mirror"], mirrored(left), cap.arm_scale)
			speeds[name] = speeds[opts["mirror"]] = round(cyc["speed"], 3)
		elif want == "side":
			# the capture steps one way; name the clips by where the body really goes
			moving_left = cyc["side_sign"] > 0
			left, right = (cyc, mirrored(cyc)) if moving_left else (mirrored(cyc), cyc)
			bake(rig, poser, name, left, cap.arm_scale)
			bake(rig, poser, opts["mirror"], right, cap.arm_scale)
			speeds[name] = speeds[opts["mirror"]] = round(cyc["speed"], 3)
		else:
			bake(rig, poser, name, cyc, cap.arm_scale)
			speeds[name] = round(cyc["speed"], 3)
	poser.reset()
	with open(SPEEDS_JSON, "w", newline="\n") as f:
		json.dump(speeds, f, indent="\t", sort_keys=True)
		f.write("\n")
	bpy.ops.wm.save_mainfile()


if __name__ == "__main__":
	main()
