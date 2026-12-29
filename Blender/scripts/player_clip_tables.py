"""
Key tables for the player's hand-keyed clips (create_player_anims.py reads CLIPS from here; the movement cycles come
from motion capture, create_player_mocap.py).

Character space, metres: the character faces -Y, its RIGHT is -X, up is +Z.

A clip is a dict:
	body    [(seconds, key)]      hips / spine / head / feet / empty hands (create_player_anims.Poser.apply)
	sword   [(seconds, grip, blade, options)]   the weapon hand's path; the hand is solved from it
	side    "r" (default) or "l"  which hand holds the weapon (the bow rides the left hand)
	off     metres                the other hand holds the same shaft this far along the blade from the grip
	                              (negative = toward the butt); it is then solved from the weapon, not from the body keys
	dense   (from, to)            every frame is solved in this span (a strike), every third frame outside

Weapon sets (one per class: onehand, dagger, spear, twohand, fist) follow the game's swing phases:
	<class>_idle             the carry                          loop
	<class>_combat_idle      on guard                           loop
	<class>_stunned          reeling                            loop
	<class>_wind_<l|r|up>    carry -> wind frame (half way) -> cocked; the game moves the playhead (hold time)
	<class>_light_<l|r|up>   cocked -> sweep (the class's activeSeconds) -> follow-through -> on guard
	<class>_heavy_<l|r|up>   the same from the cocked frame, with the body behind it (heavyActiveSeconds)
	<class>_block_<l|r|up>   the guard                          loop
Phase lengths come from combat_timings.csv at the repo root.

A body key may also carry `clavicle_r` / `clavicle_l` = {"pitch", "yaw", "roll"} (degrees, Poser.fk): the shoulder joint
moves and the arm is solved from where it went. The one-handed set (OneHand, 2026-12-16) keys them on every swing and guard;
the other classes leave the clavicles at rest.
"""

import csv
import math
import os

from mathutils import Vector

import create_player_model as pm

V = pm.V
REPO = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
SHOULDER_R = V(-pm.SHOULDER.x, pm.SHOULDER.y, pm.SHOULDER.z)

FEET = {"foot_l": {"at": (0.115, -0.045, 0.09), "yaw": 8}, "foot_r": {"at": (-0.125, 0.065, 0.09), "yaw": -22}}
HIPS = {"move": (0.0, 0.005, -0.022), "yaw": -6}


def timings():
	out = {}
	with open(os.path.join(REPO, "combat_timings.csv"), newline="") as f:
		for row in csv.DictReader(f):
			vals = {}
			for k, v in row.items():
				try:
					vals[k] = float(v)
				except (TypeError, ValueError):
					pass
			out[row["classId"]] = vals
	return out


TIMINGS = timings()
CLASS_ID = {"onehand": "oneHanded", "dagger": "dagger", "spear": "spear", "twohand": "twoHanded", "fist": "fist"}


# ------------------------------------------------------------------ body keys
def stance(yaw=0.0, pitch=2.0, roll=0.0, breath=0.0, head=None, hand_l=None, hand_r=None, hips=None, feet=None):
	"""Standing on the idle's feet and hips (an upper-body clip plays over whatever the legs do, so only the spine,
	head and arms of it reach the game). The head turns back to the front."""
	k = {
		"hips": dict(HIPS if hips is None else hips),
		"spine": {"pitch": pitch - 1.5 * breath, "yaw": yaw - 4, "roll": roll},
		"head": head if head is not None else {"yaw": max(-55, min(55, 10 - yaw * 0.85)), "pitch": -1 - 0.5 * (pitch - 2), "roll": -roll * 0.6},
		**(FEET if feet is None else feet),
	}
	if hand_l is not None:
		k["hand_l"] = hand_l
	if hand_r is not None:
		k["hand_r"] = hand_r
	return k


def hang(sn, breath=0.0):
	"""A relaxed arm: the hand by the thigh, the elbow straight behind it (not flared out)."""
	s = 1.0 if sn == "l" else -1.0
	return {"wrist": (s * 0.232, -0.005, 0.895 + 0.005 * breath), "palm": (-s, 0.15, 0), "curl": 0.3, "droop": 6, "elbow": (s * 0.15, 1.0, -0.1)}


def guard_hand(breath=0.0, lift=0.0):
	"""The empty left hand of a one-handed fighter: up in front of the chest."""
	return {"wrist": (0.20, -0.24, 1.10 + lift + 0.004 * breath), "palm": (-1, 0.3, 0.1), "curl": 0.55, "elbow": (0.6, 0.5, -0.6)}


# ---- a planted fighter: the whole body behind a blow (Mark 2026-12-03: "I want to see the bodies movement behind all
# the attacks, needs to be very telegraphed"). A set = where the body is at one moment: `move` the hips' travel (m),
# `hips` / `spine` = (pitch, yaw, roll) in degrees (the spine's on top of the hips'), `fl` / `fr` = (ankle, yaw, pitch).
# The legs of these keys only reach the game while the graph's `planted` is up (standing still to attack).
# The feet never leave their spots (Mark 2026-12-03: "I just dont want their feet to move at all. so not like they
# physically move closer"): the body's travel is a weight shift over planted feet - the hips slide back and sit in the
# wind-up, then drive forward, drop and turn into the blow.
# The feet stand side-on (Mark 2026-12-03: "Player should be kinda standing sideways when using most of the weapons"):
# the left foot ahead pointing at the target, the right foot behind it and turned out. Every planted key uses these spots.
FL0 = ((0.12, -0.13, 0.09), 2, 0)
FR0 = ((-0.14, 0.15, 0.09), -50, 0)
BLADED = {"foot_l": {"at": FL0[0], "yaw": FL0[1]}, "foot_r": {"at": FR0[0], "yaw": FR0[1]}}
# The wind-up clip's stations (share of its length; the game moves the playhead, PlayerAnimation.OwnModel.cs):
# 0 the carry, 0.5 on guard, LIGHT_AT the light's cocked frame (a tapped light fires from here), 1 the heavy's.
LIGHT_AT = 0.75
# A heavy winds further than a light (Mark 2026-12-03: "the players hips should twist more and their arms cock back even
# further"): the cocked turn of the hips and spine times this (two hands on one shaft: TWO_COCK), the weapon hand HEAVY_BACK.
HEAVY_COCK = 1.45
TWO_COCK = 1.25


def body_set(move=(0, 0, 0), hips=(0, 0, 0), spine=(0, 0, 0), fl=FL0, fr=FR0):
	return {"move": move, "hips": hips, "spine": spine, "fl": fl, "fr": fr}


# On guard: the hips and chest turned about 45 degrees away (right shoulder back), the head on the target.
GUARD_SET = body_set(hips=(0, -24, 0), spine=(4, -10, 0))


def deeper(st, k=HEAVY_COCK):
	"""A heavy's cocked set from the light's: wound further, the weight further back."""
	return body_set(move=tuple(x * (1 + (k - 1) * 0.9) for x in st["move"]), hips=tuple(x * k for x in st["hips"]),
					spine=tuple(x * k for x in st["spine"]), fl=st["fl"], fr=st["fr"])


def pulled(pose, back):
	"""A cocked weapon pose with the grip this much further back (m)."""
	return (tuple(Vector(pose[0]) + Vector(back)),) + tuple(pose[1:])


def _mix(a, b, t):
	return tuple(x + (y - x) * t for x, y in zip(a, b))


def body_mix(a, b, t, trunk=None, lift_l=0.0, lift_r=0.0):
	"""`t` of the way from set a to set b; `trunk` = the spine's own share (the hips lead a blow, the chest follows)."""
	ts = t if trunk is None else trunk
	out = {"move": _mix(a["move"], b["move"], t), "hips": _mix(a["hips"], b["hips"], t), "spine": _mix(a["spine"], b["spine"], ts)}
	for key, lift in (("fl", lift_l), ("fr", lift_r)):
		at = _mix(a[key][0], b[key][0], min(1.0, t))
		out[key] = ((at[0], at[1], at[2] + lift), a[key][1] + (b[key][1] - a[key][1]) * min(1.0, t),
					a[key][2] + (b[key][2] - a[key][2]) * min(1.0, t) + (140 * lift))
	return out


def planted(st, hand_l=None):
	"""A body key from a set."""
	sp, hp = st["spine"], st["hips"]
	total = sp[1] + hp[1]
	return stance(
		yaw=sp[1], pitch=2 + sp[0], roll=sp[2], hand_l=hand_l,
		head={"yaw": max(-55, min(55, 10 - total * 0.85)), "pitch": -1 - 0.6 * (sp[0] + hp[0]), "roll": -(sp[2] + hp[2]) * 0.6},
		hips={"move": (st["move"][0], 0.005 + st["move"][1], -0.022 + st["move"][2]), "pitch": hp[0], "yaw": -6 + hp[1], "roll": hp[2]},
		feet={"foot_l": {"at": st["fl"][0], "yaw": st["fl"][1], "pitch": st["fl"][2]},
			"foot_r": {"at": st["fr"][0], "yaw": st["fr"][1], "pitch": st["fr"][2]}})


def on_guard(st=None, hand_l=None, breath=0.0):
	"""The on-guard body key (a loop breathes on it)."""
	k = planted(st or GUARD_SET, hand_l)
	k["spine"]["pitch"] -= 1.5 * breath
	return k


def wind_body(rest, cock, length, hand=None, guard=None):
	"""The carry -> on guard -> the light's cocked frame (the weight back on the rear leg) -> the heavy's, wound further."""
	h = hand or (lambda st: None)
	g, deep = guard or GUARD_SET, deeper(cock)
	return [(0.0, planted(rest, h(rest))), (length * 0.5, planted(g, h(g))), (length * LIGHT_AT, planted(cock, h(cock))),
			(length, planted(deep, h(deep)))]


def blow_body(cock, hit, guard, out, hold, end, heavy, hand=None):
	"""Cocked -> the hips drive forward first -> the chest and arm arrive -> held -> back."""
	h = hand or (lambda st: None)
	far = 1.18 if heavy else 1.0
	lead = body_mix(cock, hit, 0.7 * far, trunk=0.3)
	full = body_mix(cock, hit, far)
	over = body_mix(cock, hit, far, trunk=far + 0.08)
	back = body_mix(full, guard, 0.55)
	start = deeper(cock) if heavy else cock                # a heavy starts on the wind-up's last frame
	return [(0.0, planted(start, h(start))), (out * 0.45, planted(lead, h(lead))), (out, planted(full, h(full))),
			(hold, planted(over, h(over))), (hold + (end - hold) * 0.5, planted(back, h(back))), (end, planted(guard, h(guard)))]


def breathe(make, seconds=3.2):
	"""A loop: `make(breath)` at rest, at the top of the breath, at rest."""
	return [(0.0, make(0.0)), (seconds * 0.5, make(1.0)), (seconds, make(0.0))]


# ---- standing still (Mark 2026-12-16 prompt: "Can we add an idle animation to the player? Hes like frozen solid when not
# doing something, i think thats why he feels so stiff. It should resemble a real player in a real game!"). The idle was
# one 3.2 s breath: 1.5 degrees of chest and 5 mm of hand. Now one 8 s loop that never holds still: the weight rocks
# from one foot to the other (the hips slide about 2 cm and hike on the loaded side, the chest rolls back against them so
# the head stays level), two breaths lift the chest and the shoulders, the head looks off to one side, back, and down a
# little to the other side, and the hanging hands drift with the hips. The weapon carry and on-guard loops ride the same
# drift (above the waist only), so holding a weapon is not frozen either.
IDLE_LOOP = 8.0
IDLE_LOOK = [(0.0, 0.0, 0.0), (1.6, 7.0, -1.0), (3.0, 9.0, 1.5), (4.2, 1.0, 0.0), (5.6, -9.0, 2.5), (6.8, -6.0, 1.0), (8.0, 0.0, 0.0)]


def idle_drift(t, loop=IDLE_LOOP):
	"""The idle's drift `t` seconds into its loop: weight shift -1 (right foot) .. 1 (left foot), breath 0..1, and the
	head's look (yaw, pitch) in degrees."""
	u = (t % loop) / loop
	shift = math.sin(2 * math.pi * u)
	breath = 0.5 - 0.5 * math.cos(4 * math.pi * u)               # two breaths a loop
	for (t0, y0, p0), (t1, y1, p1) in zip(IDLE_LOOK, IDLE_LOOK[1:]):
		if t0 <= u * IDLE_LOOP <= t1:
			w = (u * IDLE_LOOP - t0) / (t1 - t0)
			w = w * w * (3 - 2 * w)
			return shift, breath, y0 + (y1 - y0) * w, p0 + (p1 - p0) * w
	return shift, breath, 0.0, 0.0


def drift_hand(hand, shift, breath, lag=0.0, gain=1.0):
	"""A hand that rides the hips' sway (and sways a few millimetres more, a beat behind)."""
	hand = dict(hand)
	w = Vector(hand["wrist"])
	hand["wrist"] = (w.x + gain * (0.016 * shift + 0.004 * lag), w.y + gain * 0.006 * lag, w.z + gain * 0.004 * breath)
	return hand


# Mark 2026-12-21: "Idle animation is like non existent" - the drift above moved the hips 2 cm and the head 9 degrees,
# which nobody sees from the chase camera 6 m back. The bare idle plays it IDLE_GAIN times bigger (the weapon carry and
# on-guard loops keep gain 1: their hands hold a weapon on the host's path).
IDLE_GAIN = 4.0


def drift_key(k, t, loop=IDLE_LOOP, hips=True, look=True, gain=1.0):
	"""Lay the idle drift over a standing key `k` (made by stance()): hips, chest roll, breath in the shoulders, head look;
	`gain` scales all of it (the head's look by half as much again: a look 2.5x as wide stares off to the side)."""
	shift, breath, ly, lp = idle_drift(t, loop)
	look_gain = 1.0 + (gain - 1.0) * 0.6
	if hips:
		hp = dict(k["hips"])
		m = hp.get("move", (0, 0, 0))
		hp["move"] = (m[0] + 0.02 * gain * shift, m[1], m[2] - 0.006 * gain * abs(shift))
		hp["roll"] = hp.get("roll", 0) + 2.2 * gain * shift
		hp["yaw"] = hp.get("yaw", 0) + 1.5 * gain * shift
		k["hips"] = hp
	sp = dict(k["spine"])
	sp["roll"] = sp.get("roll", 0) - 2.8 * gain * shift
	sp["pitch"] = sp.get("pitch", 0) - 1.6 * gain * breath
	sp["yaw"] = sp.get("yaw", 0) + 1.2 * gain * shift
	k["spine"] = sp
	if look:
		hd = dict(k["head"])
		hd["yaw"] = hd.get("yaw", 0) + ly * look_gain
		hd["pitch"] = hd.get("pitch", 0) + lp * look_gain
		hd["roll"] = hd.get("roll", 0) + 0.8 * gain * shift
		k["head"] = hd
	k.setdefault("clavicle_r", {"pitch": 0.0, "yaw": 0.0, "roll": 0.0})
	k.setdefault("clavicle_l", {"pitch": 0.0, "yaw": 0.0, "roll": 0.0})
	k["clavicle_r"] = dict(k["clavicle_r"], roll=k["clavicle_r"].get("roll", 0) + 1.8 * gain * breath)
	k["clavicle_l"] = dict(k["clavicle_l"], roll=k["clavicle_l"].get("roll", 0) - 1.8 * gain * breath)
	return k


def drift_loop(make, loop=IDLE_LOOP, step=1.0, gain=1.0, **kw):
	"""A looping body track: `make(shift, breath, lag)` gives the standing key, the drift goes on top; a key every `step` s."""
	out = []
	n = int(round(loop / step))
	for i in range(n + 1):
		t = i * step
		shift, breath, _, _ = idle_drift(t, loop)
		lag, _, _, _ = idle_drift(t - 0.6, loop)
		out.append((t, drift_key(make(shift, breath, lag), t, loop, gain=gain, **kw)))
	return out


# ------------------------------------------------------------------ the one-handed tables every armed class is cut from
# (grip, blade, elbow hint)
CARRY = ((-0.265, -0.07, 0.905), (0.10, -0.86, -0.50), (-0.45, 0.75, -0.5))
GUARD = ((-0.19, -0.30, 1.02), (0.30, -0.58, 0.76), (-0.6, 0.5, -0.6))
OUT = (-0.9, 0.3, -0.4)
LOW = (-0.5, 0.2, -0.85)
HIGH = (-0.8, 0.2, 0.3)
ELBOW_UP = (-0.3, -0.45, 0.85)       # the right elbow up in front at shoulder height as the arm crosses the body (not down into the stomach)

WIND = {  # carry -> wind frame -> cocked
	"r": [((-0.37, -0.10, 1.17), (-0.30, -0.10, 0.95), (-0.7, 0.6, -0.4)),
		((-0.40, 0.08, 1.35), (-0.44, 0.86, 0.24), OUT)],
	"l": [((-0.05, -0.26, 1.20), (0.50, -0.10, 0.86), (-0.5, 0.2, -0.85)),
		((0.17, -0.17, 1.33), (0.64, 0.73, 0.23), (-0.4, -0.2, -0.9))],
	"up": [((-0.24, -0.22, 1.34), (0.0, -0.22, 0.97), (-0.8, 0.4, -0.3)),
		((-0.17, 0.0, 1.69), (0.05, 0.80, 0.60), HIGH)],
}
# the sweep, as shares of the active phase: cocked (0) -> contact (0.56) -> through (1.0), then where the follow-through stops.
# A cut to either side stops with the point still ahead of the body, forward and down on the far side - carried on round
# to the far hip the blade ended up pointing behind the player. A side cut starts with the blade laid back at shoulder
# height, never up over the head, and comes down evenly to the far hip (Mark 2026-12-09: "the weapon goes too high up ...
# nice and smooth left to right (partially downward)"): the tip drops from about 1.5 m to 0.9 m with no rise on the way.
STRIKE = {
	"r": [(0.00, (-0.40, 0.08, 1.35), (-0.44, 0.86, 0.24), OUT, None),
		(0.25, (-0.44, -0.16, 1.32), (-0.77, 0.61, 0.13), OUT, None),
		(0.44, (-0.27, -0.40, 1.27), (-0.86, -0.44, 0.04), LOW, None),
		(0.56, (-0.04, -0.45, 1.23), (0.08, -0.99, -0.05), LOW, (1, 0, -0.12)),
		(0.72, (0.14, -0.41, 1.17), (0.68, -0.71, -0.16), LOW, None),
		(1.00, (0.20, -0.36, 1.11), (0.63, -0.72, -0.27), LOW, None)],
	"l": [(0.00, (0.17, -0.17, 1.33), (0.64, 0.73, 0.23), (-0.4, -0.2, -0.9), None),
		(0.25, (0.18, -0.31, 1.31), (0.83, 0.51, 0.13), (-0.4, -0.2, -0.9), None),
		(0.44, (0.07, -0.44, 1.27), (0.86, -0.46, 0.04), LOW, None),
		(0.56, (-0.10, -0.50, 1.23), (-0.06, -0.99, -0.05), LOW, (-1, 0, -0.12)),
		(0.72, (-0.28, -0.42, 1.17), (-0.68, -0.71, -0.16), OUT, None),
		(1.00, (-0.36, -0.36, 1.11), (-0.63, -0.72, -0.27), OUT, None)],
	"up": [(0.00, (-0.17, 0.0, 1.69), (0.05, 0.80, 0.60), HIGH, None),
		(0.25, (-0.17, -0.20, 1.73), (0.0, 0.36, 0.93), HIGH, None),
		(0.44, (-0.17, -0.42, 1.57), (0.0, -0.46, 0.89), OUT, None),
		(0.56, (-0.17, -0.52, 1.32), (0.0, -0.95, 0.30), LOW, (0, 0.3, -1)),      # the chop stays in one plane (the grip and the
		(0.72, (-0.17, -0.53, 1.14), (0.0, -0.94, -0.34), LOW, None),             # blade never leave it) and stops with the arm
		(1.00, (-0.17, -0.50, 1.03), (0.0, -0.82, -0.57), LOW, None)],            # still out in front: no pull in to the hip
}
BLOCK = {
	"r": ((-0.37, -0.29, 1.12), (-0.06, -0.14, 0.99), (-0.7, 0.4, -0.6)),
	"l": ((0.05, -0.35, 1.13), (0.14, -0.10, 0.99), (-0.4, 0.1, -0.9)),
	"up": ((-0.36, -0.28, 1.60), (0.97, -0.10, 0.22), (-0.9, 0.3, 0.0)),
}
# the chest through the swing (degrees): at the cocked frame, at the end of the sweep
# (yaw, pitch, roll). The legs belong to the movement layer, so the whole weight of a swing has to show above the waist:
# the chest winds well away from the target, then turns through it and leans in.
TWIST = {"r": ((-38, -4, -5), (42, 14, 6)), "l": ((34, -3, 5), (-40, 14, -6)), "up": ((-8, -12, 0), (6, 26, 0))}
# the empty left hand of a one-handed swing, as a counterweight: at the cocked frame, at contact, at the end of the sweep
OFF_HAND = {
	"r": ((0.24, -0.42, 1.24), (0.36, -0.06, 1.12), (0.38, 0.08, 1.02)),       # out in front, then whipped back past the hip, clear of the sword arm coming across
	"l": ((0.33, -0.08, 1.04), (0.30, -0.30, 1.14), (0.24, -0.40, 1.20)),       # clear of the blade, then forward as it leaves
	"up": ((0.22, -0.38, 1.34), (0.26, -0.20, 1.10), (0.30, -0.06, 0.98)),      # up with the blade, down with it
}


# the heavy's cocked frame: the light's grip moved this much further back (m), the blade laid back to this direction
HEAVY_BACK = {"r": ((-0.04, 0.12, -0.04), (-0.45, 0.85, 0.26)), "l": ((0.08, 0.07, -0.02), (0.72, 0.64, 0.26)),
			"up": ((0.0, 0.10, -0.05), (0.05, 0.96, 0.24))}


# Two hands on one hilt cannot follow the one-handed sweep (it ends with the hilt at the far hip and the blade trailing
# behind: the wrists break and the arms wrap round the body). The hilt stays in a box in front of the chest and the blade
# does the travelling; the follow-through stops with the point forward and down, never behind. Literal positions.
TWO_WIND = {  # carry -> wind frame -> cocked (= the strike's first row)
	"r": ((-0.18, -0.20, 1.40), (-0.30, 0.20, 0.93), LOW),
	"l": ((0.06, -0.22, 1.40), (0.30, 0.20, 0.93), LOW),
	"up": ((-0.05, -0.20, 1.56), (0.0, 0.30, 0.95), LOW),
}
TWO_STRIKE = {
	# the cocked frame is a telegraph (Mark 2026-12-03: "way behind the players head left/right/overhead for a big ass arc"):
	# the hilt back past the shoulder, the weapon lying back behind the head
	"r": [(0.00, (-0.24, 0.04, 1.60), (-0.50, 0.84, 0.20), HIGH, None),
		(0.25, (-0.20, -0.16, 1.58), (-0.62, 0.28, 0.73), LOW, None),
		(0.44, (-0.10, -0.34, 1.42), (-0.62, -0.50, 0.60), LOW, None),
		(0.56, (-0.02, -0.42, 1.22), (-0.15, -0.97, 0.18), LOW, (1, 0, -0.3)),
		(0.72, (0.06, -0.40, 1.08), (0.35, -0.86, -0.36), LOW, None),
		(1.00, (0.11, -0.34, 0.98), (0.55, -0.62, -0.56), LOW, None)],
	"l": [(0.00, (0.20, 0.02, 1.60), (0.50, 0.84, 0.20), HIGH, None),
		(0.25, (0.15, -0.18, 1.58), (0.62, 0.28, 0.73), LOW, None),
		(0.44, (0.05, -0.34, 1.42), (0.62, -0.50, 0.60), LOW, None),
		(0.56, (-0.03, -0.42, 1.22), (0.15, -0.97, 0.18), LOW, (-1, 0, -0.3)),
		(0.72, (-0.10, -0.40, 1.08), (-0.35, -0.86, -0.36), LOW, None),
		(1.00, (-0.15, -0.34, 0.98), (-0.55, -0.62, -0.56), LOW, None)],
	"up": [(0.00, (-0.03, 0.02, 1.78), (0.0, 0.88, -0.47), HIGH, None),           # over the crown, the weapon hanging down the back
		(0.25, (-0.04, -0.14, 1.82), (0.0, 0.55, 0.83), HIGH, None),
		(0.44, (-0.03, -0.36, 1.62), (0.0, -0.42, 0.91), LOW, None),
		(0.56, (-0.02, -0.46, 1.34), (0.0, -0.95, 0.30), LOW, (0, 0.3, -1)),
		(0.72, (-0.02, -0.44, 1.12), (0.0, -0.90, -0.43), LOW, None),
		(1.00, (-0.02, -0.38, 1.00), (0.0, -0.72, -0.70), LOW, None)],
}


# the hips of a cut (sword, club, two-hander) and of a punch: cocked, at contact (m). Feet planted.
CUT_MOVE = {"r": ((-0.04, 0.05, -0.05), (0.03, -0.10, -0.09)), "l": ((0.04, 0.04, -0.04), (-0.03, -0.09, -0.08)),
			"up": ((0.0, 0.05, 0.01), (0.0, -0.10, -0.12))}


def cut_move(d, progress):
	return _mix(CUT_MOVE[d][0], CUT_MOVE[d][1], max(0.0, min(1.0, progress)))


def cut_set(d, share, gain=1.0, lead=None):
	"""The body `share` of the way through a cut: TWIST's turn split between the hips and the spine, the hips' travel
	`lead` of the way (they go first)."""
	(y0, p0, r0), (y1, p1, r1) = TWIST[d]
	yaw, pitch, roll = (y0 + (y1 - y0) * share) * gain, (p0 + (p1 - p0) * share) * gain, (r0 + (r1 - r0) * share) * gain
	return body_set(move=cut_move(d, (share if lead is None else lead) / 0.6), hips=(pitch * 0.3, yaw * 0.4, 0), spine=(pitch * 0.7, yaw * 0.6, roll))


def with_body(hand, st):
	"""An empty hand travels with the hips."""
	hand = dict(hand)
	hand["wrist"] = tuple(Vector(hand["wrist"]) + Vector(st["move"]))
	return hand


def off_hand(d, share):
	"""The counterweight hand `share` of the way through the sweep (0 cocked, 0.6 contact, 1 through)."""
	a, b, c = (Vector(p) for p in OFF_HAND[d])
	w = a.lerp(b, share / 0.6) if share <= 0.6 else b.lerp(c, min(1.0, (share - 0.6) / 0.4))
	return {"wrist": tuple(w), "palm": (-1, 0.3, 0.1), "curl": 0.55, "elbow": (0.6, 0.5, -0.6)}


class Weapon:
	"""How a class holds the tables above: `reach` scales every grip point about the right shoulder, `narrow` pulls
	it toward the body's centre line (two hands on one shaft), `off` is where the other hand sits on the shaft."""

	def __init__(self, name, reach=1.0, narrow=1.0, off=None, shift=(0, 0, 0), front=None, stabs=True):
		self.name, self.reach, self.narrow, self.off, self.shift = name, reach, narrow, off, Vector(shift)
		self.front, self.stabs = front, stabs               # front: the grip never goes further back than this y (two hands on a hilt)
		self.t = TIMINGS[CLASS_ID[name]]

	def at(self, p, extra=1.0):
		p = SHOULDER_R + (Vector(p) - SHOULDER_R) * (self.reach * extra) + self.shift
		p.x *= self.narrow
		if self.front is not None and p.y > self.front:
			p.y = self.front + (p.y - self.front) * 0.2      # the hilt stops beside the head: both arms stay in front of the body
		return tuple(p)

	def row(self, t, pose, edge=None, extra=1.0, breath=0.0, literal=False, shift=None):
		grip, blade, elbow = pose
		g = tuple(grip) if literal else self.at(grip, extra)
		if shift is not None:                                 # the weapon hand travels with the hips
			g = tuple(Vector(g) + Vector(shift) * 0.8)
		opts = {"elbow": elbow}
		if edge is not None:
			opts["edge"] = edge
		return (t, (g[0], g[1], g[2] + 0.006 * breath), blade, opts)

	def left(self, k, hand=None):
		"""The left hand of a body key: on the shaft (solved later), or up in a guard / where `hand` puts it."""
		if self.off is None:
			k["hand_l"] = hand or guard_hand()
		return k

	def clip(self, body, sword, dense=None):
		c = {"body": body, "sword": sword}
		if self.off is not None:
			c["off"] = self.off
		if dense:
			c["dense"] = dense
		return c

	# ---- loops
	ON_GUARD = GUARD_SET

	def cock_gain(self):
		return HEAVY_COCK if self.off is None else TWO_COCK

	def cocked_set(self, d, heavy):
		"""The body on the cocked frame of a cut: the light's, or the heavy's wound further with the weight further back."""
		st = cut_set(d, 0.0, self.cock_gain() if heavy else 1.0)
		return dict(st, move=tuple(x * 1.4 for x in st["move"])) if heavy else st

	def heavy_cock(self, d, cocked, own):
		"""The weapon hand on the heavy's cocked frame (two hands on one hilt: half the way, the blade as it lies)."""
		back, tilt = HEAVY_BACK[d]
		k = 0.5 if (own or self.off is not None) else 1.0
		return (tuple(Vector(cocked[0]) + Vector(back) * k), cocked[1] if (own or self.off is not None) else tilt, cocked[2])

	def idle(self):
		"""The carry, on the idle's drift (only the upper body reaches the game): the weapon hand sways with the chest."""
		make = lambda sh, b, lag: (stance(hand_l=drift_hand(hang("l"), sh, b, lag)) if self.off is None else stance(yaw=-8))
		carry = CARRY if self.off is None else ((-0.13, -0.24, 1.06), (-0.50, -0.42, 0.76), (-0.6, 0.6, -0.5))
		return self.clip(drift_loop(make), self.drift_rows(carry))

	def drift_rows(self, pose, loop=IDLE_LOOP, step=1.0, scale=1.0):
		"""The weapon hand held at `pose`, swaying with the idle drift (about 1 cm, plus the breath)."""
		rows = []
		for i in range(int(round(loop / step)) + 1):
			t = i * step
			shift, breath, _, _ = idle_drift(t, loop)
			row = self.row(t, pose, breath=breath * 1.4 * scale)
			g = row[1]
			rows.append((row[0], (g[0] + 0.010 * shift * scale, g[1], g[2]), row[2], row[3]))
		return rows

	def guard_pose(self):
		return GUARD if self.off is None else ((-0.14, -0.30, 1.08), (0.10, -0.62, 0.78), (-0.6, 0.5, -0.6))

	def combat_idle(self):
		"""On guard: the breath and a smaller sway (half the drift, no looking away from the target)."""
		g = self.guard_pose()
		def track():
			out = []
			for i in range(9):
				t = i * 0.6
				shift, breath, _, _ = idle_drift(t, 4.8)
				k = self.left(on_guard(self.ON_GUARD, breath=breath))
				sp = dict(k["spine"])
				sp["roll"] = sp.get("roll", 0) - 1.4 * shift
				sp["yaw"] = sp.get("yaw", 0) + 1.0 * shift
				k["spine"] = sp
				out.append((t, k))
			return out
		return self.clip(track(), self.drift_rows(g, loop=4.8, step=0.6, scale=0.6))

	def stunned(self):
		def make(sway):
			k = stance(yaw=6 * sway, pitch=-10 + 3 * sway, roll=5 * sway,
					head={"yaw": 12 * sway, "pitch": 16, "roll": -12 * sway})
			if self.off is None:
				k["hand_l"] = {"wrist": (0.30, -0.06 + 0.03 * sway, 0.95), "palm": (-1, 0.1, 0), "curl": 0.15, "droop": 20,
							"elbow": (0.7, 0.6, -0.3)}
			return k
		low = ((-0.30, -0.08, 0.93), (-0.22, -0.52, -0.82), (-0.6, 0.7, -0.3)) if self.off is None else \
			((-0.16, -0.22, 0.98), (-0.62, -0.50, 0.30), (-0.6, 0.7, -0.3))
		body = [(0.0, make(-1)), (0.7, make(1)), (1.4, make(-1))]
		return self.clip(body, [self.row(0.0, low), self.row(0.7, low, breath=2.0), self.row(1.4, low)])

	def block(self, d):
		yaw = {"r": -14, "l": 12, "up": -4}[d]
		make = lambda b: self.left(on_guard(body_set(hips=GUARD_SET["hips"], spine=(3 if d != "up" else -4, yaw, 0)), breath=b))
		p = BLOCK[d]
		if self.off is not None and d == "up":
			p = ((0.0, -0.30, 1.72), (-0.97, -0.10, 0.10), (-0.9, 0.3, 0.0))     # the butt (left hand) on the left
		return self.clip(breathe(make, 2.0), [self.row(0.0, p), self.row(1.0, p, breath=1.0), self.row(2.0, p)])

	# ---- the swing
	def wind(self, d):
		"""Length = the class's heavy windup; the wind frame sits at half the clip, the cocked frame at its end."""
		length = self.t["heavyWindupSeconds"]
		(y, p, r), _ = TWIST[d]
		mid, cocked = WIND[d]
		own = self.off is not None and not isinstance(self, Spear)       # two hands on a hilt: their own arcs
		if own:
			mid, first = TWO_WIND[d], TWO_STRIKE[d][0]
			cocked = (first[1], first[2], first[3])
		back, deep = self.cocked_set(d, False), self.cocked_set(d, True)
		body = [(0.0, self.left(planted(body_set()))), (length * 0.5, self.left(on_guard(self.ON_GUARD))),
				(length * LIGHT_AT, self.left(planted(back), with_body(off_hand(d, 0.0), back))),
				(length, self.left(planted(deep), with_body(off_hand(d, 0.0), deep)))]
		carry = CARRY if self.off is None else ((-0.13, -0.24, 1.06), (-0.50, -0.42, 0.76), (-0.6, 0.6, -0.5))
		sword = [self.row(0.0, carry), self.row(length * 0.5, self.guard_pose()),
				self.row(length * LIGHT_AT, cocked, literal=own, shift=back["move"]),
				self.row(length, self.heavy_cock(d, cocked, own), literal=own, shift=deep["move"])]
		return self.clip(body, sword)

	def strike(self, d, heavy):
		active = self.t["heavyActiveSeconds" if heavy else "activeSeconds"]
		recover = self.t["heavyRecoverySeconds" if heavy else "recoverySeconds"]
		gain = 1.35 if heavy else 1.0
		(y0, p0, r0), (y1, p1, r1) = TWIST[d]
		hold = active + min(0.14, recover * 0.3)
		end = active + recover
		def chest(share, lead=None):
			g = 1.0 + (gain - 1.0) * min(1.0, share / 0.6)       # a heavy starts on the wind-up's cocked frame, then goes further
			if self.off is not None:
				g = (min(g, 1.1) * 0.85) if share > 0.0 else 1.0   # two hands on one shaft: the chest cannot turn past the grip
			st = self.cocked_set(d, True) if (heavy and share <= 0.0) else cut_set(d, share, g, lead)
			return self.left(planted(st), with_body(off_hand(d, share), st))
		# the hips go first: a quarter of the way in they are most of the way forward and the chest has barely started
		body = [(0.0, chest(0.0)), (active * 0.25, chest(0.18, lead=0.42)), (active * 0.56, chest(0.6)), (active, chest(1.0)),
				(hold, chest(1.05)), (end, self.left(on_guard(self.ON_GUARD)))]      # the recovery is the walk back to on guard
		extra = 1.05 if heavy else 1.0
		own = self.off is not None and not isinstance(self, Spear)
		table = TWO_STRIKE[d] if own else STRIKE[d]
		sword = [self.row(active * u, (g, b, e), edge, extra, literal=own, shift=cut_move(d, u / 0.56)) for u, g, b, e, edge in table]
		if heavy:                                                # a heavy starts further back: the wind-up's last frame
			first = table[0]
			sword[0] = self.row(0.0, self.heavy_cock(d, (first[1], first[2], first[3]), own), None, 1.0, literal=own,
								shift=self.cocked_set(d, True)["move"])
		last = table[-1]
		sword.append(self.row(hold, (last[1], last[2], last[3]), None, extra, literal=own, shift=cut_move(d, 1.0)))
		sword.append(self.row(end, self.guard_pose()))
		c = self.clip(body, sword, dense=(0.0, active + 0.035))
		c["cut"] = True                                         # the edge leads the swing (the solver follows the blade's travel)
		return c

	# the stab: the fist drawn back to the hip with the point on the target, then straight out
	STAB_COCK = ((-0.30, 0.12, 1.06), (0.10, -0.99, 0.06), (-0.5, 0.9, -0.1))
	STAB_HIT = ((-0.10, -0.50, 1.24), (0.08, -0.99, 0.06), (-0.6, 0.5, -0.6))
	SWAP_MID = ((-0.10, -0.34, 1.30), (0.05, -0.20, 0.98), (-0.7, 0.4, -0.6))      # up in front of the face

	def wind_stab(self):
		length = self.t["heavyWindupSeconds"]
		carry = self.idle()["sword"][0]
		mid = tuple(tuple((a + b) * 0.5 for a, b in zip(x, y)) for x, y in zip(self.guard_pose(), self.STAB_COCK))
		body = [(0.0, self.left(stance())), (length * 0.5, self.left(stance(yaw=-16))), (length, self.left(stance(yaw=-32, pitch=0)))]
		return self.clip(body, [carry, self.row(length * 0.5, mid), self.row(length, self.STAB_COCK)])

	def stab(self, heavy=False):
		active, recover = self.t["heavyActiveSeconds" if heavy else "activeSeconds"], self.t["heavyRecoverySeconds" if heavy else "recoverySeconds"]
		hold, end = active + min(0.14, recover * 0.3), active + recover
		body = [(0.0, self.left(stance(yaw=-32, pitch=0))), (active * 0.7, self.left(stance(yaw=22, pitch=10))),
				(hold, self.left(stance(yaw=24, pitch=10))), (end, self.left(stance(yaw=-10, pitch=6)))]
		sword = [self.row(0.0, self.STAB_COCK), self.row(active * 0.7, self.STAB_HIT), self.row(hold, self.STAB_HIT),
				self.row(end, self.guard_pose())]
		return self.clip(body, sword, dense=(0.0, active + 0.035))

	def swap_mid(self):
		make = lambda b: self.left(stance(yaw=-6, pitch=3, breath=b))
		p = self.SWAP_MID
		return self.clip(breathe(make, 2.0), [self.row(0.0, p), self.row(1.0, p, breath=1.0), self.row(2.0, p)])

	def clips(self):
		n = self.name
		out = {f"{n}_idle": (self.idle, True, 0.2), f"{n}_combat_idle": (self.combat_idle, True, 0.2),
			f"{n}_stunned": (self.stunned, True, 0.12), f"{n}_swap_mid": (self.swap_mid, True, 0.125)}
		if getattr(self, "stabs", True):                       # swords, clubs, two-handers and fists have no thrust
			out[f"{n}_wind_stab"] = (self.wind_stab, False, 0.12)
			out[f"{n}_stab"] = (self.stab, False, 0.05)
		for d in ("l", "r", "up"):
			out[f"{n}_wind_{d}"] = ((lambda d=d: self.wind(d)), False, 0.12)
			out[f"{n}_light_{d}"] = ((lambda d=d: self.strike(d, False)), False, 0.05)
			out[f"{n}_heavy_{d}"] = ((lambda d=d: self.strike(d, True)), False, 0.05)
			out[f"{n}_block_{d}"] = ((lambda d=d: self.block(d)), True, 0.15)
		return out


# ------------------------------------------------------------------ the one-handed weapon (sword, club): its own swings
# Mark 2026-12-16: "The attack patterns for the 1 handed weapons are very stiff now. The swords should basically sweep 180
# degrees for left/right attacks. For the left attack the player should go just past T posing with their right arm extended
# just slightly behind them at the end of the attack. The right attack should also kinda tuck behind the players head
# because it goes so far around. Make sure to use the players shoulder bones for the animation, super important. Player
# should also kind lean into attacks so the range goes out a little further. For overhead attacks ... the sword goes from
# the right side of the players head to the left side of the players hip ... The blocks should also look the same as well,
# right now very stiff and the sword doesnt go to the left/right enough." (Matched by feel to Last Oasis footage he
# recorded; nothing is taken from that game's files.)
# The shared tables above (STRIKE / WIND / TWIST / BLOCK) stay as they were: the dagger's slash and the two-hander still
# use them. The one-handed set is cut here instead:
#   - every key also turns the CLAVICLES (`clavicle_r` / `clavicle_l`, Poser.apply): the shoulder joint itself travels -
#     forward across the chest when the arm reaches across (protraction, + yaw on the right), back and up when the arm
#     goes out wide or high (- yaw / + roll on the right). The arm is solved from wherever the clavicle put the shoulder.
#   - the trunk winds further and turns through further (the hips lead, the chest follows, loosen_body springs both),
#     and leans into the blow: the hips slide forward and drop over the planted feet and the spine pitches over, so the
#     contact frame reaches ~10 cm further out than the shared tables.
#   - grips are LITERAL character-space points, set for the body of the same key (the shoulder of each station is
#     printed beside it below, worked out offline from the joint table; Weapon.row(literal=True), no hips shift).
# Same clip names, lengths and key times as before (light: active 0.2 s, held to 0.34 s, on guard at 0.7 s).
def clav(yaw=0.0, roll=0.0, pitch=0.0):
	"""A clavicle key (degrees, Poser.fk): on the RIGHT + yaw = shoulder forward, + roll = shoulder up; the left mirrors
	(+ yaw = back, - roll = up)."""
	return {"pitch": pitch, "yaw": yaw, "roll": roll}


def station(st, cr=None, cl=None):
	"""Where the body is at one moment of a swing: a body set and the two clavicles."""
	return {"set": st, "clav_r": cr or clav(), "clav_l": cl or clav()}


def station_mix(a, b, t, trunk=None):
	"""`t` of the way from station a to b; `trunk` = the spine's own share (the hips lead)."""
	mix = lambda x, y: {k: x[k] + (y[k] - x[k]) * t for k in ("pitch", "yaw", "roll")}
	return {"set": body_mix(a["set"], b["set"], t, trunk=trunk), "clav_r": mix(a["clav_r"], b["clav_r"]),
			"clav_l": mix(a["clav_l"], b["clav_l"])}


# the backhand's elbow from its 0.72 row to the follow-through: hinted back and down (2026-12-18, see SWEEP "l")
BACKHAND_ELBOW = (0.0, 0.7, -0.7)
ONE_HEAVY_COCK = 1.25        # a heavy's cocked trunk turn (the shared HEAVY_COCK 1.45 wound the chest ~60 deg with the clavicles on top)


class OneHand(Weapon):
	"""Swords and clubs (class oneHanded). Left = a backhand, left to right; right = a forehand, right to left; overhead =
	a diagonal chop from beside the right side of the head down across the front to the left hip. Each side cut sweeps
	about 180 degrees in front of the body (and more counting the wind-up behind the shoulder)."""

	# ---- the body at the four stations of a cut: cocked, contact (0.56 of the active phase), through (the end of the
	# active phase), follow (held, hold = active + 0.14 s). Comments: the right shoulder joint there and the chest's facing.
	SWEEP_BODY = {
		# left: wound to the left (right shoulder forward under the chin), unwinding all the way round to face a little
		# right, the right shoulder drawn back and up as the arm goes out to the side
		# (Mark 2026-12-16, the held left: "the elbow sticking out further, in a more relaxed position, right now it's tight
		# to the body"): the right shoulder comes forward less (it hunched over the fist) and the chest winds a little less
		"l": (station(body_set(move=(0.04, 0.05, -0.04), hips=(-2, 14, 0), spine=(-4, 28, 4)), clav(30, 2), clav(8, 0)),          # sh (-0.10 -0.05 1.39), chest 33 left
			station(body_set(move=(-0.02, -0.12, -0.08), hips=(6, 4, 0), spine=(12, 10, -2)), clav(4, 0), clav(0, 0)),           # sh (-0.22 -0.21 1.28), leaning 17 deg
			# the right shoulder blade drawn further back on the finish (Mark 2026-12-18: "so the players shoulder bone is kinda
			# used there"; it was clav(-18, 8) and clav(-24, 10))
			station(body_set(move=(-0.04, -0.10, -0.07), hips=(5, -4, 0), spine=(10, -2, -5)), clav(-22, 8), clav(10, -4)),      # sh (-0.23 -0.06 1.33), chest 16 right
			station(body_set(move=(-0.04, -0.09, -0.06), hips=(5, -8, 0), spine=(9, -4, -6)), clav(-30, 10), clav(14, -6))),     # sh (-0.21 -0.01 1.35)
		# right: wound far to the right (the sword behind the head), the shoulder back and up; through, the right shoulder
		# is carried forward across the chest so the arm can wrap round to the left shoulder
		"r": (station(body_set(move=(-0.04, 0.05, -0.04), hips=(-2, -16, 0), spine=(-4, -30, -6)), clav(-18, 18), clav(-10, 0)),  # sh (-0.08 0.27 1.35), chest 56 right
			station(body_set(move=(0.02, -0.12, -0.08), hips=(6, -4, 0), spine=(12, -6, 2)), clav(8, 10), clav(0, 0)),            # sh (-0.17 -0.14 1.31), leaning 17 deg
			station(body_set(move=(0.03, -0.10, -0.07), hips=(5, 8, 0), spine=(10, 22, 5)), clav(20, 14), clav(8, 0)),            # sh (-0.11 -0.28 1.32), chest 20 left
			station(body_set(move=(0.03, -0.09, -0.06), hips=(5, 10, 0), spine=(9, 26, 6)), clav(22, 16), clav(12, 0))),         # sh (-0.08 -0.28 1.35)
		# overhead: leaning back with the right shoulder raised (the fist up beside the head), then down over the front
		# with a deep lean, the chest turning left as the arm crosses to the left hip
		"up": (station(body_set(move=(0.0, 0.05, 0.01), hips=(-3, -10, 0), spine=(-10, -16, 4)), clav(-10, 22), clav(-6, 0)),     # sh (-0.08 0.25 1.44), leaning back 11 deg
			# (Mark 2026-12-16: "the shoulder should kinda lean inward and the sword should go to the left side of the player,
			# it's not something to do with the wrist ... or the elbow"): from contact on the right shoulder is carried in
			# across the chest and down, and the chest turns and rolls over to the left, so the shoulder takes the blade to
			# the left hip and the elbow and wrist barely change
			station(body_set(move=(0.0, -0.12, -0.10), hips=(7, -2, 0), spine=(16, 4, -3)), clav(18, 2), clav(0, 0)),            # leaning 21 deg, the shoulder coming in
			station(body_set(move=(0.02, -0.12, -0.13), hips=(8, 10, 0), spine=(20, 22, -8)), clav(28, -10), clav(8, 0)),        # leaning 28 deg, the shoulder in and down
			station(body_set(move=(0.02, -0.11, -0.12), hips=(8, 12, 0), spine=(20, 26, -10)), clav(30, -12), clav(10, 0))),
	}
	# ---- the weapon hand: (share of the active phase, grip, blade, elbow hint, edge). Tip azimuths for a 0.9 m blade
	# (0 = ahead, + right) in the comments.
	SWEEP = {
		# (Mark 2026-12-28, after a friend could not tell the attacks apart: "the left to right attack doesn't have enough of a
		# telegraphed animation ... the heavy was read like a light ... imagine if the player T-posed and then tried to reach
		# as far to the left side of their body as they can ... their waist would twist a little, their elbow would bend, and
		# their upper arm would rotate"; then "lift the arm up a little more, pull it further to the left, tip the elbow down";
		# then "It's the wrist!! ... it's bent the wrong way"): cocked, the upper arm swings across the chest at the shoulder,
		# the fist up beside and past the left shoulder (it was (0.14, -0.36, 1.31) in front of it, the blade (0.50, 0.83,
		# 0.24)), the elbow below the fist in front of the chest, the waist turned no more than before, the blade standing up
		# and leaning back over the shoulder so the wrist sits nearly straight (laid back level it was 27 deg toward the
		# little finger: wrist_check's cocked-wrist rule). The heavy reaches further across (HEAVY_BACK "l", HEAVY_ELBOW,
		# HEAVY_COCK_SIDE).
		"l": [(0.00, (0.34, -0.02, 1.40), (-0.25, 0.60, 0.76), (0.15, -0.55, -0.82), None),    # fist in front of the left shoulder, the elbow out in front of the right side, blade back over the left shoulder: -131
			(0.25, (0.20, -0.42, 1.31), (0.76, 0.63, 0.14), (-0.5, -0.7, -0.4), None),          # the shoulder carries the arm round, the blade still back: -129
			# (Mark 2026-12-16: the backhand finishes with the arm fully straight and raised, like a straight-armed salute,
			# carried on behind by the swing instead of stopping dead at 180 deg; "before it was a good path, elbows and wrists
			# looked janky"): from here on the blade runs along the arm's line from the shoulder through the fist, so the arm's
			# own swing turns it. With the diagonal handle the old blade (out to the left, then forward, then trailing back
			# over the shoulder) needed the forearm to roll from palm-down to palm-up inside a frame at contact. The fist
			# also reaches out to a long arm at contact (the shoulder lunges about 19 cm forward there).
			(0.44, (0.12, -0.58, 1.28), (0.421, -0.905, -0.062), (-0.5, -0.4, -0.6), None),     # the elbow straightens, the blade along the arm
			(0.56, (-0.18, -0.80, 1.22), (-0.037, -0.992, -0.124), LOW, (-1, 0, -0.12)),        # contact, the arm long, the blade ahead
			# (Mark 2026-12-17, on 0.8.3834: "The backhand attack doesn't extend far enough at the end, like it cuts short. See
			# if you can extend that attack path another like 20%"): the wrist cannot swing the blade any further round than
			# the arm, so these two rows carry the arm itself 35 deg further round about the right shoulder (they were
			# (-0.52, -0.66, 1.28) / (-0.489, -0.872, 0) and (-0.74, -0.12, 1.36) / (-0.971, -0.198, 0.132)). By the end of the
			# active phase the tip now stands about 80 deg right of ahead (45 before): the sweep from behind the left shoulder
			# grows from about 158 to 192 deg (light) and 159 to 195 (heavy), offline (Tools/arm_audit/solve_replica.py --smooth).
			# (Mark 2026-12-18, on the 0.8.3841 GIFs: "In the left attack can you make it so the players wrist tips just a
			# little bit so the sword is closer to parallel with the arm near the end of the swing? I also want it to keep
			# going a little further back so the players shoulder bone is kinda used there, the arm should go like 10 degrees
			# behind perfectly T posed"): measured on the 0.8.3841 arm dump the shoulder-to-wrist line stopped about level
			# with the chest's T line and the blade stood 42-57 deg off the forearm through the finish. These two rows and
			# FOLLOW "l" are turned a further 3.5 / 7 / 7 deg back round the right shoulder (they were (-0.812, -0.385, 1.28) /
			# (-0.901, -0.434, 0.0), (-0.682, 0.183, 1.36) / (-0.909, 0.395, 0.132)), the elbow is hinted back and down
			# (BACKHAND_ELBOW: with it hanging out to the side the forearm sat at its palm-down limit and the wrist could
			# only bend, not tip toward the little finger), the arm is held straighter (STRIKE_TUNE held_l) and the right
			# shoulder blade is drawn further back at the through and follow stations (SWEEP_BODY "l"). Offline
			# (solve_replica.py on that dump): the arm now ends 11 deg (light) and 18 deg (heavy) behind the T line, the
			# blade 30-40 deg off the forearm through the finish.
			(0.72, (-0.831, -0.349, 1.28), (-0.926, -0.378, 0.0), BACKHAND_ELBOW, None),
			(1.00, (-0.649, 0.236, 1.36), (-0.854, 0.503, 0.132), BACKHAND_ELBOW, None)],      # the arm straight out to the side and a little behind, rising
		# (Mark 2026-12-17, on the smoothed 0.8.3834 swings: "the right to left attack is swooping horribly, should be nearly
		# mirrored with the backhand attack. Why is it so curvy?!"): the blade tip runs the backhand's path mirrored left for
		# right - laid back over the right shoulder at shoulder height, round flat through contact ahead at the same shares of
		# the active phase, out to the left side - in place of his 2026-12-16 hand keys (the fist up behind the right ear,
		# swung out wide and high to the right), whose tip rose to 2.2 m and looped out a metre to the right before the cut.
		# The right arm cannot reach as far across the body as the backhand reaches out to the right, so each fist sits where
		# the shoulder can carry it (within 0.47-0.51 m) and the blade points at the mirrored tip. As drawn, the solved blade
		# lagged ~45 deg behind the last two rows (the same lag as the backhand) and stopped 24 deg left of ahead against the
		# backhand's 79 right, so the 0.72 and 1.00 rows and FOLLOW "r" are turned 40 deg further left about the right
		# shoulder (-0.23, -0.06): the solved tip now ends 81 deg left at the end of the light active phase (backhand 79
		# right) and 77 left on the heavy (backhand 81). Tips (right, ahead, up) in the comments are as first drawn.
		# (Mark 2026-12-18: "It should be kinda like when a right handed pitcher throws a pitch, their elbow sticks out their
		# arm goes back, their arm rotates forward and around to the left, and wraps around the waist of the player kinda
		# ... Gotta ensure the bones don't break!"): cocked, the fist is up beside the right ear with the elbow out to the
		# right and up (it was in front of the shoulder, the elbow hanging); the elbow then leads out to the side as the arm
		# comes round, and after contact the arm wraps down across the front to the left hip (0.72, 1.00, FOLLOW) instead
		# of staying at shoulder height. Offline on the 0.8.3838 dump: the light and the wind-up pass every check, the
		# upper arm inside SHOULDER_ACROSS on every quarter frame without the reach net, most bent 112 (cocked); the heavy's
		# blade is 11 deg off level the frame before contact (limit 10), a degree less leaves the wrist 1-3 deg past radial.
		# (Mark 2026-12-18, on the 0.8.3841 GIFs: "The right attack is looking better but can we make it more of a curveball
		# pitch? I want the swords path to be more from the side instead of swooping directly downward"): cocked, the fist is
		# out beside the right shoulder at shoulder height with the elbow out to the side and the blade laid back level
		# behind the right side (it was up beside the ear, (-0.27, 0.04, 1.55), the blade back and up (-0.55, 0.75, 0.35):
		# the tip started 2.0 m up behind the head and fell 0.85 m to contact); the 0.25 row stays at shoulder height with
		# the blade level (was (-0.22, -0.18, 1.42) / (-0.86, 0.50, 0.06)), HEAVY_BACK "r" laid level the same way. Offline
		# on the 0.8.3841 dump the light's tip now starts 1.66 m up out to the right and falls 0.5 m to contact; the heavy's
		# 1.63 m and 0.42 m, and its frame-3 tilt off level (11, limit 10) is gone. The wrap to the left hip is unchanged.
		# (Mark 2026-12-18, on 0.8.3846: "Arm should start with hand on the back of players head kinda position", the elbow
		# looks bad; then on the first GIFs: the blade must stay laid back level and come round the side, the arm long at
		# contact, the sweep spread evenly): cocked, the fist is behind the head with the elbow out to the right at ear
		# height and the blade laid out to the left behind the head (the fist was out beside the right shoulder, (-0.36,
		# 0.06, 1.40), the elbow 22 cm above and in front of the shoulder, the wrist hanging under it). The 0.13 and 0.25
		# rows hold the fist back beside and behind the head while the chest unwinds, so the elbow leads at shoulder height
		# with the forearm laid back palm-up and the blade level along it (a thrower's layback; with the fist further forward
		# the forearm stood up and the blade rose 20-60 deg over the head). These fists are drawn further back and out than
		# the hand ends up: the strike smoothing pulls a 4 frame swing in by 10-20 cm. The blade turns about evenly from
		# 238 deg (left-back, round by the back) to ahead: 185 at 0.13, 130 at 0.25, 42 at 0.44. From 0.44 on the fists are
		# drawn at or past full reach in front of the right side and the middle, and STRIKE_TUNE held_r (create_player_anims)
		# keeps the wrist 0.50 m from the shoulder from two frames before the blow: the elbow is bent 41 deg at contact (96
		# before). Contact was (-0.02, -0.60, 1.24), 0.72 (0.25, -0.42, 1.18) / (0.95, -0.20, -0.15), 1.00 (0.27, -0.38, 1.08)
		# / (0.90, 0.30, -0.30): with the fist carried across to the left hip the forearm had to turn palm-up past its limit
		# to keep the edge leading, and the edge faced backwards for frames 5-8 (blade_test light R edge-lead 0.27-0.37,
		# limit 0.7). The blade now stops about 45 deg left of ahead instead of wrapping behind the left hip; blades more
		# than about 100 deg left in the last two rows or FOLLOW "r" bring the flip back (tried), and a contact fist left
		# of x -0.2 lays the upper arm 6 deg too far across the chest. The wind-up goes through WIND_VIA "r".
		"r": [(0.00, (-0.12, 0.27, 1.60), (0.80, 0.50, -0.30), (-0.7, 0.5, 0.6), None),   # fist behind the head, the elbow out to the right and up, the blade out to the left behind the head
			(0.13, (-0.32, 0.42, 1.56), (0.087, 0.985, -0.20), (-0.7, -0.5, 0.5), None),   # the fist still back beside the head, the blade coming round behind
			(0.25, (-0.56, 0.22, 1.50), (-0.766, 0.643, -0.18), (-0.7, -0.7, 0.4), None),      # the elbow leads round, the blade trailing back
			(0.44, (-0.64, -0.50, 1.32), (-0.669, -0.743, -0.03), (-0.7, 0.0, -0.7), None),           # the arm out to the right, the blade out to the side
			(0.56, (-0.22, -0.86, 1.26), (0.245, -0.96, -0.117), LOW, (1, 0, -0.12)),  # contact, the arm long, the blade ahead
			# (Mark 2026-12-18, on 0.8.3838: "Elbow bends backwards, etc. can you make it so the joints MUST move in human
			# ways?"): turned 40 deg left these two fists and FOLLOW "r" sat 50 cm left of the right shoulder and level with or
			# behind it, where no right arm reaches: the solver laid the upper arm 54-60 deg further across the chest than a
			# shoulder goes (create_player_anims.SHOULDER_ACROSS) and folded the elbow back. The fists now stay out in front
			# of the left side of the chest (as his own 2026-12-16 finish keys did), the blades as drawn: offline on the
			# 0.8.3838 arm dump (Tools/arm_audit/solve_replica.py) the upper arm stays inside the limit on every quarter
			# frame of the light and heavy, with no elbow flips and no blade jumps after the blow (fists 10-15 cm further
			# back left a 26-41 deg blade jump a frame after the blow). They were (0.449, -0.169, 1.26) and (0.503, 0.046, 1.32).
			(0.72, (0.12, -0.86, 1.22), (0.90, -0.42, -0.10), LOW, None),                # across the front to the left, coming down
			(1.00, (0.26, -0.66, 1.18), (0.98, 0.10, -0.18), LOW, None)],                # in front of the left hip, the blade out to the left
		# (Mark 2026-12-16, watching the 0.8.3790 GIFs: "the overhead still has funky elbows"): from contact on the fist
		# sat 24-34 cm from the leaning shoulder, so the arm folded 100-128 deg with the elbow jutting out in front and the
		# fist pulled back to the belly. The fist now stays about an arm's length out (wrist 46-50 cm from the shoulder at
		# each station, the elbow bent 30-50 deg and hanging down): the shoulder, then the elbow extending, then the wrist.
		"up": [(0.00, (-0.26, 0.06, 1.72), (-0.20, 0.80, 0.56), HIGH, None),                    # fist above the right ear, blade back and up
			(0.25, (-0.26, -0.10, 1.78), (-0.20, 0.62, 0.76), (-0.6, -0.5, 0.6), None),         # the elbow comes forward and up, the blade still back behind the head
			(0.44, (-0.18, -0.50, 1.74), (-0.18, 0.05, 0.98), OUT, None),                       # the arm long up over the head, the blade straight up: the wrist snaps it down to contact
			(0.56, (-0.08, -0.84, 1.18), (0.12, -0.95, 0.28), LOW, (0.3, 0.3, -1)),              # contact at arm's length in front
			(0.72, (0.04, -0.80, 0.84), (0.50, -0.78, -0.38), LOW, None),                       # still long, coming down across the front
			(1.00, (0.18, -0.64, 0.73), (0.78, -0.30, -0.55), LOW, None)],                      # down in front of the left thigh, the tip clear of the ground
	}
	# where the follow-through stops (held until `hold`, then back to on guard): (grip, blade, elbow hint)
	FOLLOW = {
		"l": ((-0.6, 0.288, 1.58), (-0.745, 0.485, 0.457), BACKHAND_ELBOW),   # past a T and raised: the arm straight up and behind the shoulder line, the blade along it (turned 7 deg further back 2026-12-18)
		# the fist carries on round to the left and up (Mark's frame 12 key drew it back to the middle), the blade up and back
		# over the left shoulder: the backhand's raised finish, mirrored as far as the right arm reaches across (turned 40 deg left with the sweep end, 2026-12-17)
		"r": ((0.28, -0.58, 1.12), (0.94, 0.25, -0.25), (-0.4, -0.7, -0.6)),            # in front of the left hip, the blade out to the left and a little back (see SWEEP "r")
		# the blade stops beside the left hip still in line with the forearm, pointing down and a little ahead (it pointed
		# back, which twisted the wrist round: Mark 2026-12-16 "the sword is in a weird position at the end")
		"up": ((0.14, -0.53, 0.76), (0.72, -0.28, -0.63), LOW),       # the arm still nearly long (it was folded back to the belly)
	}
	# on the way back to on guard (0.4 of the way from `hold` to the end): the blade swung out in front first, so it does not
	# turn back over the top through the head (the guard's blade points forward and up)
	RECOVER = {
		"l": ((-0.46, -0.34, 1.16), (-0.62, -0.50, 0.60), OUT),
		"r": ((0.10, -0.44, 1.22), (0.72, -0.58, 0.38), (-0.5, -0.4, 0.2)),
		"up": ((0.02, -0.40, 1.04), (0.80, -0.55, 0.20), LOW),
	}
	# a hand-keyed swing (side -> {"elbow_at": one point per SWEEP row, "follow_elbow_at", "follow_edge", "elbow_weight",
	# "edge_keys"}): points the elbow leans toward (create_player_anims.weapon_hand hint_point, held at `elbow_weight` per
	# degree in place of 0.6), and edges filled in between (held at `edge_keys` per degree) in place of the cut's travelling
	# edge; the wind-up's cocked frames take the first row's. None since 2026-12-17: Mark's hand-keyed forehand of
	# 2026-12-16 gave way to the backhand mirrored.
	KEYED = {}
	# the wind-up between on guard and the cocked frame (WIND_VIA_AT of the clip), side -> (grip, blade, elbow hint): the
	# old forehand lifted the blade up beside the head before laying it back behind it
	WIND_VIA = {"l": ((0.10, -0.30, 1.45), (0.30, 0.40, 0.86), (-0.2, -0.8, 0.5)), "r": ((-0.44, -0.04, 1.46), (0.34, 0.70, 0.63), (-0.6, 0.0, 0.7))}                   # the forehand: the sword raised out beside the head, the blade leaning back, on the way to behind it; nearer the head the blade passed through it on frames 18-19 (now 6.2 cm clear at least, 2026-12-18)
	WIND_VIA_AT = 0.62
	# the heavy's cocked frame: the light's grip moved this much (m), the blade laid back to this direction
	HEAVY_BACK = {"l": ((0.07, 0.07, 0.0), (-0.42, 0.56, 0.72)), "r": ((0.0, 0.03, 0.0), (0.80, 0.50, -0.30)),
				"up": ((-0.01, 0.08, 0.02), (-0.18, 0.90, 0.40))}
	# the empty left hand (wrist, before the hips' travel) at the four stations
	OFF = {
		"l": ((0.40, 0.02, 1.08), (0.32, -0.24, 1.12), (0.40, -0.06, 1.16), (0.46, 0.08, 1.18)),     # clear of the blade, then out to the left as the sword arm opens the other way
		"r": ((0.24, -0.44, 1.26), (0.34, -0.10, 1.14), (0.36, 0.06, 1.04), (0.36, 0.10, 1.02)),      # out in front, then whipped back past the hip under the sword arm
		"up": ((0.22, -0.38, 1.36), (0.28, -0.18, 1.12), (0.36, 0.02, 1.06), (0.38, 0.10, 1.08)),     # up with the blade, then out of its way behind the left hip
	}
	# ---- the guards: the sword further out to the side it covers, the chest turned to meet it, the shoulder behind it
	# (grip, blade, elbow hint), the spine (pitch, yaw, roll) over the on-guard hips, the right clavicle, the empty hand
	BLOCKS = {
		"r": (((-0.48, -0.16, 1.20), (-0.32, -0.22, 0.92), (-0.7, 0.4, -0.6)), (3, -20, -4), clav(-6, 6), None),
		"l": (((0.20, -0.36, 1.18), (0.34, -0.16, 0.93), (-0.4, 0.1, -0.9)), (4, 32, 4), clav(22, 4),
			{"wrist": (0.30, -0.06, 1.04), "palm": (-1, 0.3, 0.1), "curl": 0.55, "elbow": (0.6, 0.5, -0.6)}),     # the empty hand low, out of the crossing sword's way
		"up": (((-0.30, -0.28, 1.68), (0.95, -0.20, 0.24), (-0.9, 0.3, 0.0)), (-4, -2, 2), clav(4, 20), None),
	}

	# a heavy's cocked trunk turn by side, where it differs from ONE_HEAVY_COCK (Mark 2026-12-28: the heavy backhand "should
	# be even further pulled back ... the heavy was read like a light", the shoulder pivoting, the waist only a little):
	# the backhand's heavy turns the waist a little further than ONE_HEAVY_COCK and reaches the arm further across
	HEAVY_COCK_SIDE = {"l": 1.35}
	# ... and its elbow hint there (with the light's the heavy's elbow flipped from over the shoulder to under the fist)
	HEAVY_ELBOW = {"l": (0.3, -0.8, -0.5)}

	# ---- stations -> body keys
	def deep(self, s, d=None):
		"""A heavy's cocked station: wound further, the weight further back, the shoulder further round."""
		k = self.HEAVY_COCK_SIDE.get(d, ONE_HEAVY_COCK)
		st = s["set"]
		cap = lambda v: max(-32.0, min(32.0, v))
		return {"set": body_set(move=tuple(x * 1.3 for x in st["move"]), hips=tuple(x * k for x in st["hips"]),
								spine=tuple(x * k for x in st["spine"]), fl=st["fl"], fr=st["fr"]),
				"clav_r": {a: cap(v * k) for a, v in s["clav_r"].items()}, "clav_l": dict(s["clav_l"])}

	def harder(self, s):
		"""A heavy's stations after the cocked one: further over the front foot, turned a little further through."""
		st = s["set"]
		return dict(s, set=body_set(move=tuple(x * 1.25 for x in st["move"]), hips=(st["hips"][0] * 1.15, st["hips"][1] * 1.1, st["hips"][2]),
									spine=(st["spine"][0] * 1.15, st["spine"][1] * 1.1, st["spine"][2]), fl=st["fl"], fr=st["fr"]))

	def key_at(self, s, hand=None):
		k = self.left(planted(s["set"]), hand)
		k["clavicle_r"], k["clavicle_l"] = dict(s["clav_r"]), dict(s["clav_l"])
		return k

	def off_at(self, d, i, s):
		return with_body({"wrist": self.OFF[d][i], "palm": (-1, 0.3, 0.1), "curl": 0.55, "elbow": (0.6, 0.5, -0.6)}, s["set"])

	def stations(self, d, heavy):
		cock, contact, through, follow = self.SWEEP_BODY[d]
		if heavy:
			return self.deep(cock, d), self.harder(contact), self.harder(through), self.harder(follow)
		return cock, contact, through, follow

	def cocked_row(self, d, heavy):
		_, g, b, e, _ = self.SWEEP[d][0]
		if heavy:
			back, tilt = self.HEAVY_BACK[d]
			return (tuple(Vector(g) + Vector(back)), tilt, self.HEAVY_ELBOW.get(d, e))
		return (g, b, e)

	# ---- the clips
	def wind(self, d):
		"""Carry -> on guard (half way) -> the light's cocked frame (LIGHT_AT) -> the heavy's (the end); the clavicles wind with the trunk."""
		length = self.t["heavyWindupSeconds"]
		light, heavy = self.stations(d, False)[0], self.stations(d, True)[0]
		body = [(0.0, self.left(planted(body_set()))), (length * 0.5, self.left(on_guard(self.ON_GUARD))),
				(length * LIGHT_AT, self.key_at(light, self.off_at(d, 0, light))), (length, self.key_at(heavy, self.off_at(d, 0, heavy)))]
		sword = [self.row(0.0, CARRY), self.row(length * 0.5, self.guard_pose()),
				self.row(length * LIGHT_AT, self.cocked_row(d, False), literal=True), self.row(length, self.cocked_row(d, True), literal=True)]
		k = self.KEYED.get(d)
		if k:                                                   # the cocked frames already hold the strike's first elbow and edge
			for row in sword[2:]:
				row[3]["elbow_at"] = k["elbow_at"][0]
				row[3]["edge"] = self.SWEEP[d][0][4]
		if d in self.WIND_VIA:
			sword.insert(2, self.row(length * self.WIND_VIA_AT, self.WIND_VIA[d], literal=True))
		c = self.clip(body, sword)
		if k:
			c["elbow_weight"], c["edge_keys"] = k["elbow_weight"], k["edge_keys"]
		return c

	def strike(self, d, heavy):
		active = self.t["heavyActiveSeconds" if heavy else "activeSeconds"]
		recover = self.t["heavyRecoverySeconds" if heavy else "recoverySeconds"]
		hold = active + min(0.14, recover * 0.3)
		end = active + recover
		cock, contact, through, follow = self.stations(d, heavy)
		# a quarter of the way in: the hips most of the way, the chest and the clavicles a good part of the way, the arm still
		# as it was cocked - the shoulder drives the swing, the elbow straightens next, the wrist last (Mark 2026-12-16)
		lead = station_mix(cock, contact, 0.6, trunk=0.6)
		off_lead = {"wrist": tuple(Vector(self.OFF[d][0]).lerp(Vector(self.OFF[d][1]), 0.4)), "palm": (-1, 0.3, 0.1), "curl": 0.55, "elbow": (0.6, 0.5, -0.6)}
		body = [(0.0, self.key_at(cock, self.off_at(d, 0, cock))), (active * 0.25, self.key_at(lead, with_body(off_lead, lead["set"]))),
				(active * 0.56, self.key_at(contact, self.off_at(d, 1, contact))), (active, self.key_at(through, self.off_at(d, 2, through))),
				(hold, self.key_at(follow, self.off_at(d, 3, follow))), (end, self.left(on_guard(self.ON_GUARD)))]
		sword = [self.row(active * u, (g, b, e), edge, literal=True) for u, g, b, e, edge in self.SWEEP[d]]
		sword[0] = self.row(0.0, self.cocked_row(d, heavy), literal=True)
		sword.append(self.row(hold, self.FOLLOW[d], literal=True))
		sword.append(self.row(hold + (end - hold) * 0.4, self.RECOVER[d], literal=True))
		sword.append(self.row(end, self.guard_pose()))
		c = self.clip(body, sword, dense=(0.0, active + 0.035))
		c["cut"] = True                                         # the edge leads the swing (the solver follows the blade's travel)
		c["edge_until"] = hold                                  # ... and keeps that edge to the end of the follow-through, not into the RECOVER row
		k = self.KEYED.get(d)
		if k:                                                   # a hand-keyed swing: his elbows and edges, filled in between
			n = len(self.SWEEP[d])
			for i in range(n):
				sword[i][3]["elbow_at"] = k["elbow_at"][i]
				sword[i][3]["edge"] = self.SWEEP[d][i][4]
			sword[n][3]["elbow_at"] = k["follow_elbow_at"]
			sword[n][3]["edge"] = k["follow_edge"]
			c["elbow_weight"], c["edge_keys"] = k["elbow_weight"], k["edge_keys"]
		return c

	def block(self, d):
		pose, spine, cr, hand = self.BLOCKS[d]
		def make(b):
			k = self.left(on_guard(body_set(hips=GUARD_SET["hips"], spine=spine), breath=b), dict(hand) if hand else None)
			k["clavicle_r"] = dict(cr)
			return k
		return self.clip(breathe(make, 2.0), [self.row(0.0, pose, literal=True), self.row(1.0, pose, breath=1.0, literal=True),
											self.row(2.0, pose, literal=True)])


class Dagger(Weapon):
	"""A short blade (Mark 2026-12-03): left = a slash, right = a hook into the flank, overhead = the forward stab."""

	# overhead = the stab: dead straight. The fist starts beside the chest directly behind where it ends, the blade level
	# on the target the whole way, and the chest barely turns (turning it swung the fist in an arc: "kinda curved") -
	# the body goes forward behind it instead
	STAB_COCK = ((-0.27, 0.05, 1.25), (0.0, -1.0, 0.0), (-0.4, 0.9, -0.4))
	STAB_HIT = ((-0.25, -0.60, 1.19), (0.0, -1.0, 0.0), (-0.3, 0.3, -1.0))      # the elbow stays bent under the fist: at full stretch the wrist had to fold 80 degrees to keep the blade level
	STAB_BODY = (body_set(move=(0, 0.05, -0.05), hips=(0, -10, 0), spine=(0, -10, 0)),
				body_set(move=(0, -0.11, -0.10), hips=(8, 4, 0), spine=(14, 4, 0)))
	# right = a hook "like youre tryna stab the kidneys not the bellybutton": the wind-up already carries the arm far out
	# to the right (the strike itself is too short to show it), then the point swings round and comes in SIDEWAYS, the
	# blade pointing across the body at the end. (share of the active phase, grip, blade, elbow hint)
	HOOK = [(0.00, (-0.58, 0.04, 1.20), (0.10, -0.99, 0.0), OUT),
			(0.30, (-0.66, -0.24, 1.22), (0.45, -0.89, 0.0), OUT),
			(0.60, (-0.56, -0.56, 1.22), (0.85, -0.52, 0.0), OUT),
			(0.85, (-0.34, -0.68, 1.20), (0.98, -0.17, 0.0), (-0.7, 0.4, -0.5)),
			(1.00, (-0.18, -0.67, 1.19), (0.99, 0.10, -0.02), (-0.7, 0.4, -0.5))]
	HOOK_BODY = (body_set(move=(-0.04, 0.05, -0.06), hips=(0, -22, 0), spine=(-3, -26, -6)),
				body_set(move=(0.03, -0.10, -0.09), hips=(6, 22, 0), spine=(10, 26, 8)))
	REST = body_set()
	ON_GUARD = GUARD_SET
	HOOK_BACK = (-0.04, 0.09, 0.0)                         # a heavy's hook and thrust start this much further back
	STAB_BACK = (0.0, 0.08, 0.0)

	def empty_hand(self, st):       # (not `off`: that attribute is the other hand's place on a shaft, None for a dagger)
		"""The empty hand travels with the body."""
		g = guard_hand()
		g["wrist"] = tuple(Vector(g["wrist"]) + Vector(st["move"]))
		return g

	def wind(self, d):
		if d != "r":
			return Weapon.wind(self, d)
		length = self.t["heavyWindupSeconds"]
		first = self.HOOK[0][1:]
		sword = [self.row(0.0, CARRY), self.row(length * 0.5, self.guard_pose()), self.row(length * LIGHT_AT, first, literal=True),
				self.row(length, pulled(first, self.HOOK_BACK), literal=True)]
		return self.clip(wind_body(self.REST, self.HOOK_BODY[0], length, self.empty_hand), sword)

	def strike(self, d, heavy):
		if d != "r":
			return Weapon.strike(self, d, heavy)
		active = self.t["heavyActiveSeconds" if heavy else "activeSeconds"]
		recover = self.t["heavyRecoverySeconds" if heavy else "recoverySeconds"]
		hold, end = active + min(0.14, recover * 0.3), active + recover
		further = V(0.03, -0.04, 0.0) if heavy else V(0, 0, 0)
		rows = [(u, tuple(Vector(g) + further * u), b, e) for u, g, b, e in self.HOOK]
		sword = [self.row(active * u, (g, b, e), literal=True) for u, g, b, e in rows]
		if heavy:
			sword[0] = self.row(0.0, pulled(rows[0][1:], self.HOOK_BACK), literal=True)
		sword.append(self.row(hold, rows[-1][1:], literal=True))
		sword.append(self.row(end, self.guard_pose()))
		body = blow_body(self.HOOK_BODY[0], self.HOOK_BODY[1], self.ON_GUARD, active, hold, end, heavy, self.empty_hand)
		return self.clip(body, sword, dense=(0.0, active + 0.035))

	def wind_stab(self):
		length = self.t["heavyWindupSeconds"]
		carry = self.idle()["sword"][0]
		sword = [carry, self.row(length * 0.5, self.guard_pose()), self.row(length * LIGHT_AT, self.STAB_COCK, literal=True),
				self.row(length, pulled(self.STAB_COCK, self.STAB_BACK), literal=True)]
		return self.clip(wind_body(self.REST, self.STAB_BODY[0], length, self.empty_hand), sword)

	def stab(self, heavy=False):
		active, recover = self.t["heavyActiveSeconds" if heavy else "activeSeconds"], self.t["heavyRecoverySeconds" if heavy else "recoverySeconds"]
		out, hold, end = active * 0.7, active + min(0.14, recover * 0.3), active + recover
		hit = self.STAB_HIT if not heavy else ((self.STAB_HIT[0][0], self.STAB_HIT[0][1] - 0.05, self.STAB_HIT[0][2]),) + self.STAB_HIT[1:]
		lead = (tuple(Vector(self.STAB_COCK[0]).lerp(Vector(hit[0]), 0.6)), hit[1], self.STAB_COCK[2])      # the fist leaves with the hips, not after them
		sword = [self.row(0.0, pulled(self.STAB_COCK, self.STAB_BACK) if heavy else self.STAB_COCK, literal=True), self.row(out * 0.45, lead, literal=True), self.row(out, hit, literal=True), self.row(hold, hit, literal=True),
				self.row(end, self.guard_pose())]
		body = blow_body(self.STAB_BODY[0], self.STAB_BODY[1], self.ON_GUARD, out, hold, end, heavy, self.empty_hand)
		return self.clip(body, sword, dense=(0.0, active + 0.035))

	def clips(self):
		out = Weapon.clips(self)
		n = self.name
		out[f"{n}_wind_up"] = (self.wind_stab, False, 0.12)
		out[f"{n}_light_up"] = (self.stab, False, 0.05)
		out[f"{n}_heavy_up"] = ((lambda: self.stab(True)), False, 0.05)
		return out


class Spear(Weapon):
	"""Two hands apart on a long shaft: the right hand at the rear, a hand's width from the butt (held further up, the
	shaft behind the hand ran through the chest and the head on every thrust), the left ahead of it. The point stays in front,
	so every attack is a thrust: the rear hand drives the shaft through the front hand (see COCK / HIT below)."""

	def clip(self, body, sword, dense=None):
		c = Weapon.clip(self, body, sword, dense)
		c["lean"] = 50.0                    # a shaft is held with the forearm well in line behind it, not across it like a hilt
		return c

	LOWG = ((-0.22, 0.04, 1.06), (0.42, -0.90, 0.12), (-0.6, 0.8, -0.2))
	CARRY = ((-0.25, 0.10, 0.98), (0.40, -0.75, 0.52), (-0.6, 0.8, -0.2))

	def idle(self):
		c = self.CARRY
		return self.clip(breathe(lambda b: stance(yaw=-12, breath=b)), [self.row(0.0, c), self.row(1.6, c, breath=1.0), self.row(3.2, c)])

	def guard_pose(self):
		return self.LOWG

	def stunned(self):
		def make(sway):
			return stance(yaw=-8 + 6 * sway, pitch=-10 + 3 * sway, roll=5 * sway, head={"yaw": 12 * sway, "pitch": 16, "roll": -12 * sway})
		low = ((-0.25, 0.05, 0.95), (0.45, -0.80, 0.35), (-0.6, 0.7, -0.3))
		return self.clip([(0.0, make(-1)), (0.7, make(1)), (1.4, make(-1))], [self.row(0.0, low), self.row(0.7, low, breath=2.0), self.row(1.4, low)])

	SWAP_MID = ((-0.20, -0.02, 1.10), (0.30, -0.40, 0.87), (-0.7, 0.5, -0.4))

	def left(self, k, hand=None):
		return k

	# A thrust: the rear (right) hand is drawn far back with the hands wide apart, then driven forward THROUGH the front
	# hand - the shaft slides in the left hand, which stays out in front as the guide - while the chest turns and leans
	# in behind it. So the point travels the rear hand's whole stroke (about half a metre), not just the chest's turn.
	# Four thrusts, each from its own place:
	#   r     from the right hip, level, at the chest
	#   l     chest high with the point swung out to the left, driven in across to the centre (the rear hand stays on its own
	#         side: crossed over to the left hip the shaft ran through the belly)
	#   up    high: the rear hand up beside the cheek, the point angled down
	#   stab  low and straight from the hip, the longest reach
	# (grip of the rear hand, shaft direction, right elbow hint)
	# cocked, the rear hand sits beside the ribs with its elbow low behind it - further back the elbow stands out behind the
	# body like a wing; the high thrust starts beside the cheek with the elbow under it and angles down (held the same way
	# round as the others: a true overhand needs the shaft reversed in the hand, and without that the arm wrapped over the head)
	# (2026-12-03: the rear hand stays low - hip to lower ribs - in every thrust but the high one; up at the shoulder and
	# the cheek the elbow winged out and the shaft lay against the chest)
	# (Mark 2026-12-03: "spear right attack doesnt even have an animation", "left attack doesnt swoop to the left so much",
	# up: "lean inward and poke downward".) Each side now shows where it comes from: r and l start with the point swung
	# well out to that side and sweep it in to the centre as the rear hand drives forward; the high thrust (up, and the
	# game's stab, which IS the spear's up attack) starts beside the head and goes down into the target behind a deep lean.
	COCK = {"r": ((-0.24, 0.08, 1.06), (-0.60, -0.80, 0.08), (-0.4, 0.6, -0.7)),
			"l": ((-0.28, 0.04, 1.10), (0.68, -0.72, 0.10), (-0.4, 0.6, -0.7)),
			"up": ((-0.27, -0.02, 1.50), (0.16, -0.90, -0.40), (-0.8, 0.5, 0.0)),
			"stab": ((-0.27, -0.02, 1.50), (0.16, -0.90, -0.40), (-0.8, 0.5, 0.0))}
	HIT = {"r": ((-0.10, -0.38, 1.18), (0.22, -0.97, 0.06), (-0.6, 0.6, -0.5)),
		"l": ((-0.12, -0.38, 1.20), (-0.08, -0.99, 0.06), (-0.6, 0.6, -0.5)),
		"up": ((-0.12, -0.46, 1.38), (0.10, -0.80, -0.59), (-0.7, 0.4, -0.3)),
		"stab": ((-0.12, -0.46, 1.38), (0.10, -0.80, -0.59), (-0.7, 0.4, -0.3))}
	# the whole body, cocked and at the hit (Mark 2026-12-03: "the spears just dont move naturally ... super robotic"):
	# cocked, the weight sits back on the rear leg with the hips and chest wound away; the thrust drops the hips and
	# drives them forward first, the chest and arms follow. The feet stay where they are.
	BODY = {
		"r": (body_set(move=(-0.03, 0.06, -0.06), hips=(-3, -26, 0), spine=(-6, -30, -5)),
			body_set(move=(0.02, -0.10, -0.11), hips=(8, 12, 0), spine=(14, 12, 5))),
		"l": (body_set(move=(0.04, 0.05, -0.05), hips=(-3, -12, 0), spine=(-4, -12, 4)),
			body_set(move=(-0.03, -0.10, -0.10), hips=(8, 16, 0), spine=(14, 16, -5))),
		"up": (body_set(move=(0, 0.05, 0.0), hips=(-6, -18, 0), spine=(-12, -14, 0)),
			body_set(move=(0, -0.11, -0.13), hips=(12, 8, 0), spine=(26, 6, 0))),
	}
	BODY["stab"] = BODY["up"]
	REST = body_set(spine=(0, -12, 0))
	ON_GUARD = body_set(hips=(0, -24, 0), spine=(3, -12, 0))
	DRIVE = {"r": (0.0, -0.08, -0.05), "l": (0.0, -0.07, -0.05), "up": (0.0, -0.08, -0.10), "stab": (0.0, -0.08, -0.10)}      # the hit goes this much further with the body
	DRAW = {"r": (-0.02, 0.04, -0.03), "l": (0.02, 0.03, -0.03), "up": (0.0, 0.03, 0.02), "stab": (0.0, 0.03, 0.02)}          # and the cocked hand goes back with it
	CLOSE = 0.19                    # the hands' distance along the shaft at the hit (the carry is self.off)
	WIDE = {"r": 0.24, "l": 0.40, "up": 0.34, "stab": 0.34}      # and cocked
	BLOCKS = {"r": ((-0.28, -0.10, 0.98), (0.20, -0.35, 0.91), (-0.7, 0.5, -0.5)),
			"l": ((-0.14, -0.04, 1.00), (0.46, -0.36, 0.81), (-0.6, 0.6, -0.5)),
			"up": ((-0.32, -0.22, 1.52), (0.99, -0.12, 0.06), (-0.9, 0.3, 0.0))}

	def block(self, d):
		p = self.BLOCKS[d]
		make = lambda b: on_guard(body_set(hips=GUARD_SET["hips"], spine=(2, {"r": -16, "l": 4, "up": -6}[d], 0)), breath=b)
		return self.clip(breathe(make, 2.0), [self.row(0.0, p), self.row(1.0, p, breath=1.0), self.row(2.0, p)])

	def cocked(self, d, heavy=False):
		"""The rear hand drawn back; a heavy draws it back twice as far."""
		c = self.COCK[d]
		return (tuple(Vector(c[0]) + Vector(self.DRAW[d]) * (2.6 if heavy else 1.0)), c[1], c[2])

	def wind(self, d):
		length = self.t["heavyWindupSeconds"]
		c = self.cocked(d)
		clip = self.clip(wind_body(self.REST, self.BODY[d][0], length, guard=self.ON_GUARD),
						[self.row(0.0, self.CARRY), self.row(length * 0.5, self.LOWG), self.row(length * LIGHT_AT, c),
						self.row(length, self.cocked(d, True))])
		clip["off"] = [(0.0, self.off), (length * 0.5, self.off), (length * LIGHT_AT, self.WIDE[d]), (length, self.WIDE[d] + 0.05)]
		return clip

	def strike(self, d, heavy):
		active = self.t["heavyActiveSeconds" if heavy else "activeSeconds"]
		recover = self.t["heavyRecoverySeconds" if heavy else "recoverySeconds"]
		out = active * 0.6                      # the point is all the way out here; the rest of the active phase it stays in
		hold = active + min(0.14, recover * 0.3)
		back = hold + (active + recover - hold) * 0.45
		end = active + recover
		c, h = self.cocked(d, heavy), self.HIT[d]
		push = Vector(h[1]).normalized() * (0.06 if heavy else 0.0) + Vector(self.DRIVE[d])
		far = (tuple(Vector(h[0]) + push), h[1], h[2])
		half = tuple(tuple((a + b) * 0.5 for a, b in zip(x, y)) for x, y in zip(far, self.LOWG))      # pulled half way back
		body = blow_body(self.BODY[d][0], self.BODY[d][1], self.ON_GUARD, out, hold, end, heavy)
		sword = [self.row(0.0, c), self.row(out, far), self.row(hold, far), self.row(back, half), self.row(end, self.LOWG)]
		clip = self.clip(body, sword, dense=(0.0, active + 0.035))
		clip["off"] = [(0.0, self.WIDE[d] + (0.05 if heavy else 0.0)), (out, self.CLOSE), (hold, self.CLOSE), (end, self.off)]
		return clip

	def wind_stab(self):
		return self.wind("stab")

	def stab(self):
		return self.strike("stab", False)


# ------------------------------------------------------------------ fists
def fist_hand(sn, wrist, palm=None, elbow=None):
	s = 1.0 if sn == "l" else -1.0
	return {"wrist": wrist, "palm": palm or (-s, 0.2, 0.3), "curl": 1.0, "thumb": 0.6, "elbow": elbow or (s * 0.6, 0.4, -0.7)}


FIST_GUARD = {"l": (0.14, -0.30, 1.36), "r": (-0.16, -0.20, 1.32)}


FIST_TURN = -16          # on guard the fighter's hips turn this far away (a boxer stands less side-on than a swordsman)


def fist_key(yaw=0.0, pitch=6.0, roll=0.0, l=None, r=None, breath=0.0, le=None, re=None, lp=None, rp=None, head=None, move=None, turn=None):
	l = l or FIST_GUARD["l"]
	r = r or FIST_GUARD["r"]
	hips = None
	if turn is not None and move is None:                   # standing on guard: the hips turned, the head on the target
		hips = {"move": HIPS["move"], "yaw": -6 + turn}
		head = head or {"yaw": max(-55, min(55, 10 - (yaw + turn) * 0.85)), "pitch": -1 - 0.5 * (pitch - 2), "roll": -roll * 0.6}
	if move is not None:                                    # a blow: the hips shift and turn under it, both fists travel with them
		l, r = tuple(Vector(l) + Vector(move)), tuple(Vector(r) + Vector(move))
		hips = {"move": (move[0], 0.005 + move[1], -0.022 + move[2]), "yaw": -6 + yaw * 0.35}
		head = head or {"yaw": max(-55, min(55, 10 - yaw * 1.1 * 0.85)), "pitch": -1 - 0.5 * (pitch - 2), "roll": -roll * 0.6}
		yaw *= 0.75
	return stance(yaw=yaw, pitch=pitch, roll=roll, breath=breath, head=head, hips=hips, feet=BLADED,
				hand_l=fist_hand("l", (l[0], l[1], l[2] + 0.004 * breath), lp, le),
				hand_r=fist_hand("r", (r[0], r[1], r[2] + 0.004 * breath), rp, re))


class Fist:
	"""Left = the left hook, right = the right hook, up = the uppercut; heavies put the shoulder through."""

	def __init__(self):
		self.name = "fist"
		self.t = TIMINGS.get("fist") or TIMINGS["dagger"]      # fists have no class row of their own: the fastest class stands in

	# Every blow comes round from its side and lands on the side of the target: the fist goes out wide first (SWING), then
	# in across the front (HIT), the elbow up level with it. up = an overhand right that comes down.
	COCK = {
		# palm down from the start, as the swing carries it (the default thumb-up palm on an elbow raised out to the side was
		# the forearm turned palm-up 100 degrees, past a real arm, and it snapped round 100 degrees in the first 30th of a
		# second: the wrist check, 2026-12-16)
		"l": dict(yaw=28, l=(0.46, 0.04, 1.30), le=(0.9, 0.4, 0.0), lp=(-0.3, 0.3, -1)),
		"r": dict(yaw=-32, r=(-0.48, 0.06, 1.30), re=(-0.9, 0.4, 0.0), rp=(0.3, 0.3, -1)),
		# the uppercut (Mark 2026-12-03): the right arm goes straight back behind the body, elbow fully out ...
		"up": dict(yaw=-30, pitch=9, r=(-0.30, 0.42, 0.99), re=(-0.4, 0.9, -0.2), rp=(1, 0.2, 0)),
	}
	SWING = {
		"l": dict(yaw=10, l=(0.62, -0.30, 1.36), le=(1.0, 0.3, 0.0), lp=(-0.3, 0.3, -1)),
		"r": dict(yaw=-12, r=(-0.63, -0.30, 1.36), re=(-1.0, 0.3, 0.0), rp=(0.3, 0.3, -1)),
		# ... folds as it comes forward past the hip, the body dipping under it ...
		"up": dict(yaw=-8, pitch=12, r=(-0.23, -0.16, 0.98), re=(-0.5, 0.9, -0.2), rp=(0.3, 1, 0.3)),
	}
	HIT = {
		"l": dict(yaw=-34, pitch=8, l=(-0.10, -0.56, 1.40), le=(1.0, -0.1, 0.1), lp=(0, 0.3, -1)),
		"r": dict(yaw=38, pitch=8, r=(0.08, -0.56, 1.40), re=(-1.0, -0.1, 0.1), rp=(0, 0.3, -1)),
		# ... and swoops up under the chin, the elbow below the fist, the body rising with it
		"up": dict(yaw=26, pitch=-5, r=(-0.07, -0.42, 1.57), re=(-0.3, 0.2, -1.0), rp=(0, 1, 0)),
	}
	# the hips: cocked, at the hit. The uppercut sits down first and comes UP with the fist.
	MOVE = dict(CUT_MOVE, up=((0.0, 0.04, -0.09), (0.0, -0.08, 0.03)))

	def loop(self, seconds, **kw):
		return {"body": breathe(lambda b: fist_key(breath=b, **kw), seconds)}

	def idle(self):
		return {"body": breathe(lambda b: stance(breath=b, hand_l=dict(hang("l", b), curl=0.7), hand_r=dict(hang("r", b), curl=0.7)))}

	def combat_idle(self):
		return self.loop(2.0, yaw=-12, turn=FIST_TURN)

	def heavy_cocked(self, d):
		"""The heavy's cocked key: the chest wound further, the fist further back."""
		c = dict(self.COCK[d])
		c["yaw"] = c.get("yaw", 0) * 1.4
		k = "l" if "l" in c else "r"
		c[k] = (c[k][0], c[k][1] + 0.07, c[k][2])
		return dict(c, move=tuple(x * 1.4 for x in self.MOVE[d][0]))

	def stunned(self):
		def make(sway):
			return fist_key(yaw=6 * sway, pitch=-10 + 3 * sway, roll=5 * sway, l=(0.30, -0.10, 1.02), r=(-0.30, -0.06, 0.98),
						head={"yaw": 12 * sway, "pitch": 16, "roll": -12 * sway})
		return {"body": [(0.0, make(-1)), (0.7, make(1)), (1.4, make(-1))]}

	def block(self, d):
		pose = {"l": dict(yaw=10, l=(0.20, -0.26, 1.50), r=(-0.06, -0.24, 1.40), lp=(-1, 0.3, 0), rp=(1, 0.3, 0)),
				"r": dict(yaw=-14, l=(0.06, -0.26, 1.40), r=(-0.22, -0.24, 1.50), lp=(-1, 0.3, 0), rp=(1, 0.3, 0)),
				"up": dict(pitch=10, l=(0.10, -0.26, 1.64), r=(-0.12, -0.24, 1.66), lp=(0, -1, 0.2), rp=(0, -1, 0.2),
						le=(0.9, 0.2, 0.2), re=(-0.9, 0.2, 0.2))}[d]
		return self.loop(2.0, turn=FIST_TURN, **pose)

	def wind(self, d):
		length = self.t["heavyWindupSeconds"]
		c = self.COCK[d]
		back = self.MOVE[d][0]
		return {"body": [(0.0, fist_key(yaw=-12)), (length * 0.5, fist_key(yaw=-12, turn=FIST_TURN)),
						(length * LIGHT_AT, fist_key(move=back, **c)), (length, fist_key(**self.heavy_cocked(d)))]}

	def strike(self, d, heavy):
		active = self.t["heavyActiveSeconds" if heavy else "activeSeconds"]
		recover = self.t["heavyRecoverySeconds" if heavy else "recoverySeconds"]
		c, w, h = self.COCK[d], self.SWING[d], dict(self.HIT[d])
		if heavy:
			h["yaw"] = h.get("yaw", 0) * 1.4
			h["pitch"] = h.get("pitch", 6) + 8
			k = "l" if "l" in h else "r"
			side = 1.0 if k == "l" else -1.0
			h[k] = (h[k][0] - 0.08 * side, h[k][1] - 0.03, h[k][2])      # a heavy carries further across
		hold = active + min(0.10, recover * 0.3)
		back, fwd = self.MOVE[d]
		if d == "up":
			h["pitch"] = self.HIT[d]["pitch"]                 # a heavy uppercut goes higher, it does not lean in
			h["r"] = (h["r"][0], h["r"][1], h["r"][2] + (0.08 if heavy else 0.0))
		c, w, h = dict(c, move=back), dict(w, move=(_mix(back, fwd, 0.6) if d != "up" else (0.0, -0.04, -0.12))), dict(h, move=fwd)      # the hips lead the fist
		keys = [(0.0, fist_key(**(self.heavy_cocked(d) if heavy else c))), (active * 0.3, fist_key(**w))]
		if d in ("l", "r"):                                  # a swoop: out wide, round the front, in to the target (like the dagger's hook)
			k = d
			side = 1.0 if k == "l" else -1.0
			m = dict(h, yaw=(w.get("yaw", 0) + h.get("yaw", 0)) * 0.5)
			m[k] = (side * 0.40, -0.58, (w[k][2] + h[k][2]) * 0.5)
			keys.append((active * 0.47, fist_key(**m)))
		return {"body": keys + [(active * 0.62, fist_key(**h)), (hold, fist_key(**h)),
						(active + recover, fist_key(yaw=-12, turn=FIST_TURN))]}

	def swap_mid(self):
		return self.loop(2.0, yaw=0)

	stabs = False           # three attacks only: left, right, up
	clips = Weapon.clips


# ------------------------------------------------------------------ bow (the left hand holds it; "blade" = the upper limb)
def bow_body(yaw, breath=0.0, right=None, pitch=2.0):
	return stance(yaw=yaw, pitch=pitch, breath=breath, head={"yaw": max(-60, min(60, 10 - yaw)), "pitch": -1}, hand_r=right)


BOW_TURN = 35          # degrees the chest turns away from the target at full draw
BOW_CARRY = ((0.27, -0.10, 0.95), (0.10, -0.55, 0.83), {"elbow": (0.5, 0.8, -0.3)})
BOW_OUT = ((0.10, -0.60, 1.44), (0.14, 0.0, 0.99), {"elbow": (0.9, 0.1, -0.4), "edge": (0, -1, 0)})
# The string hand. At full draw the chest is turned BOW_TURN to the archer's right, so the draw elbow points away from
# the target, out to its own side just below the shoulder - never over or behind the head (with the chest turned further
# than this the only places left for the elbow were up there): the hand anchors beside the jaw on its own side. The wrist stops a hand's length
# short of the jaw: the fingers reach the anchor, the wrist does not.
STRING_REST = {"wrist": (0.04, -0.38, 1.40), "palm": (1, 0.2, 0), "curl": 0.8, "thumb": 0.4, "elbow": (-0.4, 0.5, -0.6)}
STRING_FULL = {"wrist": (-0.05, -0.17, 1.43), "palm": (1, 0.2, 0), "curl": 0.8, "thumb": 0.4, "elbow": (-1.0, 0.2, -0.25)}
STRING_LOOSE = {"wrist": (-0.08, -0.10, 1.43), "palm": (1, 0.2, 0), "curl": 0.35, "thumb": 0.25, "elbow": (-1.0, 0.2, -0.25)}


# Drawing, the game stands the body side-on, 90 degrees to the right of the aim (PlayerAnimation.Bow.cs): the target is
# off the LEFT shoulder (+X). The bow arm goes straight out to that side, the string arm lies across the chest with its
# elbow out the other way, and the head looks left down the arrow (Mark 2026-12-03: "left arm straight out like half
# T-posing ... head should look to the left").
BOW_SIDE = ((0.70, -0.05, 1.45), (0.0, 0.0, 1.0), {"elbow": (0.2, 0.3, -0.9), "edge": (1, 0, 0)})
SIDE_REST = {"wrist": (0.30, -0.19, 1.43), "palm": (0, 1, 0), "curl": 0.8, "thumb": 0.4, "elbow": (-0.8, 0.0, -0.6)}
SIDE_FULL = {"wrist": (-0.12, -0.15, 1.45), "palm": (0, 1, 0), "curl": 0.8, "thumb": 0.4, "elbow": (-1.0, 0.1, 0.0)}
SIDE_LOOSE = {"wrist": (-0.20, -0.14, 1.45), "palm": (0, 1, 0), "curl": 0.35, "thumb": 0.25, "elbow": (-1.0, 0.1, 0.0)}


def bow_side(right, breath=0.0, look=1.0):
	return stance(yaw=6, pitch=2, breath=breath, head={"yaw": 10 + 64 * look, "pitch": -1}, hand_r=right)


def bow_row(t, pose, breath=0.0):
	g, b, o = pose
	return (t, (g[0], g[1], g[2] + 0.005 * breath), b, o)


def bow_idle():
	return {"side": "l", "body": breathe(lambda b: bow_body(0, b, hang("r", b))),
			"sword": [bow_row(0.0, BOW_CARRY), bow_row(1.6, BOW_CARRY, 1.0), bow_row(3.2, BOW_CARRY)]}


def bow_draw():
	"""The graph scrubs this with the draw (0..1): from the carry to the full, side-on draw."""
	return {"side": "l", "body": [(0.0, bow_body(0, 0, hang("r"))), (0.3, bow_side(SIDE_REST, look=0.7)), (0.8, bow_side(SIDE_FULL))],
			"sword": [bow_row(0.0, BOW_CARRY), bow_row(0.3, BOW_SIDE), bow_row(0.8, BOW_SIDE)]}


def bow_aim():
	return {"side": "l", "body": breathe(lambda b: bow_body(-BOW_TURN, b, STRING_FULL), 2.4),
			"sword": [bow_row(0.0, BOW_OUT), bow_row(1.2, BOW_OUT, 1.0), bow_row(2.4, BOW_OUT)]}


def bow_shoot():
	"""Loosed from the side-on draw: the string hand snaps back past the jaw, the bow tips forward, then both come down."""
	tipped = ((0.70, -0.05, 1.44), (0.22, 0.0, 0.97), BOW_SIDE[2])
	return {"side": "l", "body": [(0.0, bow_side(SIDE_FULL)), (0.07, bow_side(SIDE_LOOSE)),
								(0.30, bow_side(SIDE_LOOSE)), (0.70, bow_body(0, 0, hang("r")))],
			"sword": [bow_row(0.0, BOW_SIDE), bow_row(0.10, tipped), bow_row(0.30, tipped), bow_row(0.70, BOW_CARRY)]}


# ------------------------------------------------------------------ whole-body moves
def open_hand(sn, wrist, palm=None, elbow=None, curl=0.2):
	s = 1.0 if sn == "l" else -1.0
	return {"wrist": wrist, "palm": palm or (-s, 0.1, 0), "curl": curl, "elbow": elbow or (s * 0.6, 0.6, -0.4)}


def body_key(move=(0, 0, 0), hips=(0, 0, 0), spine=(0, 0, 0), head=(0, 0, 0), fl=None, fr=None, hl=None, hr=None):
	"""hips / spine / head = (pitch, yaw, roll). fl / fr = (ankle, yaw, pitch)."""
	fl = fl or ((0.115, -0.045, 0.09), 8, 0)
	fr = fr or ((-0.125, 0.065, 0.09), -22, 0)
	return {
		"hips": {"move": (move[0], 0.005 + move[1], -0.022 + move[2]), "pitch": hips[0], "yaw": -6 + hips[1], "roll": hips[2]},
		"spine": {"pitch": 2 + spine[0], "yaw": -4 + spine[1], "roll": spine[2]},
		"head": {"pitch": -1 + head[0], "yaw": 10 + head[1], "roll": head[2]},
		"foot_l": {"at": fl[0], "yaw": fl[1], "pitch": fl[2]},
		"foot_r": {"at": fr[0], "yaw": fr[1], "pitch": fr[2]},
		"hand_l": hl or hang("l"), "hand_r": hr or hang("r"),
	}


def airborne(tuck=0.0, arms=1.0, flutter=0.0, reach=0.0):
	"""In the air: toes down, one knee ahead of the other (tuck 1 = knees to the chest), the arms out from the sides and
	a little forward for balance, never level with each other (`flutter` -1..1 swaps which side is up, so a loop of
	it keeps the limbs moving); `reach` 1 throws both arms up overhead (the take-off)."""
	zl, zr = 0.14 + 0.30 * tuck + 0.07 * flutter, 0.10 + 0.34 * tuck - 0.07 * flutter
	lift = 0.26 * arms
	up = 0.42 * reach
	return body_key(
		move=(0.012 * flutter, 0, 0), hips=(4 * tuck - 6 * reach, 0, 2.5 * flutter),
		spine=(4 + 22 * tuck - 12 * reach, 5 * flutter, -3 * flutter), head=(-6 - 8 * tuck + 8 * reach, 0, 0),
		fl=((0.14, -0.12 - 0.12 * tuck - 0.07 * flutter, zl), 6, 34 - 10 * tuck), fr=((-0.15, 0.10 - 0.10 * tuck + 0.07 * flutter, zr), -14, 40 - 10 * tuck),
		hl=open_hand("l", (0.47 - 0.08 * tuck - 0.17 * reach, -0.10 - 0.20 * reach, 0.94 + 0.45 * lift + up + 0.09 * flutter), (-0.5, 0.2, -1), (0.9, 0.5, -0.2)),
		hr=open_hand("r", (-0.47 + 0.08 * tuck + 0.17 * reach, -0.06 - 0.20 * reach, 0.94 + 0.45 * lift + up - 0.09 * flutter), (0.5, 0.2, -1), (-0.9, 0.5, -0.2)))


def crouch_load(depth):
	return body_key(move=(0, 0.03 * depth, -0.20 * depth), hips=(10 * depth, 0, 0), spine=(18 * depth, 0, 0), head=(-14 * depth, 0, 0),
					hl=open_hand("l", (0.27, 0.10 + 0.16 * depth, 0.90 - 0.12 * depth), elbow=(0.5, 0.9, -0.1)),
					hr=open_hand("r", (-0.27, 0.12 + 0.16 * depth, 0.90 - 0.12 * depth), elbow=(-0.5, 0.9, -0.1)))


# Mark 2026-12-21: "Running jumping, grapple sway all seem too light ... I want them like exaggerated so the player FEELS
# like theyre playing a game". The game selects `jump` only once the feet are off the ground (vertical speed up), so the
# clip used to open on its take-off crouch IN THE AIR and its "arms thrown up" only reached the chest. Now it opens on
# the launch itself - the body stretched long, arched back, both arms flung overhead, toes pointed - then the knees snap
# up to the chest at the top, the arms sweep out wide for balance, and the legs open out for the fall.
def launch():
	return body_key(move=(0, -0.02, 0.08), hips=(-14, 0, 0), spine=(-22, 0, 0), head=(-8, 0, 0),
					fl=((0.11, 0.02, 0.15), 8, 58), fr=((-0.12, 0.10, 0.13), -16, 62),
					hl=open_hand("l", (0.36, -0.08, 2.04), (0, 0.3, -1), (0.9, 0.3, 0.2)),
					hr=open_hand("r", (-0.36, -0.04, 2.00), (0, 0.3, -1), (-0.9, 0.3, 0.2)))


def tucked(depth, flutter=0.0):
	"""High in the air: knees pulled up toward the chest (depth 1 = a full tuck), arms swept out wide for balance."""
	zl, zr = 0.20 + 0.42 * depth + 0.05 * flutter, 0.16 + 0.46 * depth - 0.05 * flutter
	return body_key(move=(0.01 * flutter, 0, 0.05 * depth), hips=(8 * depth, 0, 2 * flutter), spine=(6 + 22 * depth, 4 * flutter, -3 * flutter),
					head=(-10 - 12 * depth, 0, 0),
					fl=((0.14, -0.14 - 0.16 * depth, zl), 6, 30 - 12 * depth), fr=((-0.15, 0.08 - 0.14 * depth, zr), -14, 36 - 12 * depth),
					hl=open_hand("l", (0.62, -0.10, 1.42 + 0.06 * flutter), (-0.4, 0.1, -1), (0.9, 0.4, -0.1)),
					hr=open_hand("r", (-0.62, -0.08, 1.40 - 0.06 * flutter), (0.4, 0.1, -1), (-0.9, 0.4, -0.1)))


def jump():
	"""Launch (stretched, arms overhead) -> knees snapping up -> a full tuck at the top -> opening out for the fall."""
	return {"body": [(0.0, launch()), (0.12, tucked(0.55, 0.4)), (0.28, tucked(1.0, -0.3)), (0.50, airborne(0.35, 1.1, -1))]}


def double_jump():
	"""A second kick in the air: a full tuck and a flip of the arms overhead, then open."""
	return {"body": [(0.0, airborne(0.2, 0.9)), (0.10, tucked(1.0, 0.5)), (0.24, launch()), (0.42, tucked(0.6, -0.4)), (0.62, airborne(0.3, 1.1, -1))]}


def fall():
	"""Arms and legs keep trading places, wider than a jog, so a long fall reads as falling, not floating."""
	return {"body": [(0.0, airborne(0.35, 1.45, -1)), (0.32, airborne(0.10, 1.75, 1)), (0.64, airborne(0.35, 1.45, -1))]}


def land():
	"""A short drop: the feet arrive, the knees and hips give deep, the arms swing down and forward, then the body
	springs back up and settles."""
	deep = crouch_load(1.5)
	return {"body": [(0.0, airborne(0.05, 0.8)), (0.06, crouch_load(0.8)), (0.13, deep), (0.26, crouch_load(0.55)),
					(0.36, body_key(move=(0, 0, 0.015))), (0.48, body_key())]}


def land_hard():
	"""A big drop (Mark 2026-12-21): the body slams down into a deep crouch - hips low, chest over the knees, the right
	hand down by the right foot, the left arm out to the side for balance - holds a beat, then pushes up and stands.
	(A left arm thrown back behind the body turned the forearm 100-160 degrees past a real wrist's range.)"""
	slam = body_key(move=(0, 0.08, -0.42), hips=(20, 0, 0), spine=(46, 0, 0), head=(-46, 0, 0),
					fr=((-0.15, 0.12, 0.09), -24, 0),
					hl=open_hand("l", (0.50, -0.12, 0.72), (0, 0.2, -1), (0.6, 0.6, 0.0)),
					hr=open_hand("r", (-0.22, -0.30, 0.20), (0, 0.2, -1), (-0.6, 0.6, 0.0), curl=0.4))
	hold = body_key(move=(0, 0.07, -0.39), hips=(18, 0, 0), spine=(42, 0, 0), head=(-42, 0, 0),
					fr=((-0.15, 0.12, 0.09), -24, 0),
					hl=open_hand("l", (0.48, -0.10, 0.76), (0, 0.2, -1), (0.6, 0.6, 0.0)),
					hr=open_hand("r", (-0.22, -0.29, 0.24), (0, 0.2, -1), (-0.6, 0.6, 0.0), curl=0.4))
	rise = body_key(move=(0, 0.02, -0.10), hips=(5, 0, 0), spine=(10, 0, 0), head=(-8, 0, 0),
					hl=open_hand("l", (0.28, 0.04, 0.92)), hr=open_hand("r", (-0.28, -0.06, 0.94)))
	return {"body": [(0.0, airborne(0.05, 0.8)), (0.07, slam), (0.36, hold), (0.62, rise), (0.86, body_key())]}


def stagger():
	"""Knocked back half a step."""
	hit = body_key(move=(0, 0.07, -0.05), hips=(-6, 0, 0), spine=(-16, 6, 3), head=(-12, 0, -6),
				fr=((-0.13, 0.30, 0.09), -24, 0),
				hl=open_hand("l", (0.42, -0.10, 1.12), (0, 0.2, -1), (0.8, 0.5, 0.0)),
				hr=open_hand("r", (-0.42, -0.04, 1.06), (0, 0.2, -1), (-0.8, 0.5, 0.0)))
	bent = body_key(move=(0, 0.10, -0.09), hips=(4, 0, 0), spine=(14, -4, 0), head=(10, 0, 0),
					fr=((-0.13, 0.30, 0.09), -24, 0),
					hl=open_hand("l", (0.32, -0.10, 0.96)), hr=open_hand("r", (-0.32, -0.02, 0.94)))
	return {"body": [(0.0, body_key()), (0.10, hit), (0.34, bent), (0.70, body_key())]}


def grapple_shoot():
	"""The left arm thrown up at the anchor (Mark 2026-12-03: "the arm also isnt straight up in the air as it should be");
	upper body only."""
	out = open_hand("l", (0.19, -0.30, 1.84), (0, -0.3, -1), (0.9, 0.2, -0.3), curl=0.9)
	recoil = open_hand("l", (0.20, -0.24, 1.86), (0, -0.3, -1), (0.9, 0.2, -0.3), curl=0.9)
	return {"body": [(0.0, stance(hand_l=hang("l"), hand_r=hang("r"))), (0.10, stance(yaw=-10, pitch=-4, hand_l=out, hand_r=hang("r"))),
					(0.16, stance(yaw=-8, pitch=-6, hand_l=recoil, hand_r=hang("r"))), (0.40, stance(yaw=-10, pitch=-4, hand_l=out, hand_r=hang("r")))]}


def grapple_dangle(lean=(0.0, 0.0)):
	"""Hanging from the rope by the left arm, straight up over the shoulder; the legs hang loose, toes down, and swing a
	little against each other. lean = (right, ahead): the body trails the way it is travelling - the feet lag behind the
	hand, the trunk tilts with them (a corner of the graph's lean_x / lean_y blend)."""
	x, y = lean
	tx, ty = 0.60 * x, 0.62 * y              # where the feet lag to (right = -X, ahead = -Y); 0.40 / 0.42 until 2026-12-21 ("big and cartoony")
	def make(sway):
		return body_key(
			move=(tx * 0.45, ty * 0.45, 0.03), hips=(30 * y + 6 * sway, 14 * sway, -27 * x), spine=(-5 + 12 * y, -6, 12 * x - 5), head=(-12 - 6 * y, 0, 5 - 6 * x),
			fl=((0.10 + tx + 0.05 * sway, 0.01 + ty + 0.20 * sway, 0.13 + 0.04 * max(sway, 0)), 6, 56), fr=((-0.10 + tx + 0.05 * sway, 0.07 + ty - 0.20 * sway, 0.20 + 0.04 * max(-sway, 0)), -10, 62),
			hl=open_hand("l", (0.17, 0.0, 1.89), (-1, 0, 0), (0.9, -0.2, 0.0), curl=1.0),
			hr=open_hand("r", (-0.31 + tx * 0.6, 0.0 + ty * 0.6 + 0.03 * sway, 0.96), elbow=(-0.8, 0.5, -0.2)))
	return {"body": [(0.0, make(-1)), (1.1, make(1)), (2.2, make(-1))]}


def wingsuit(lean=(0.0, 0.0)):
	"""Authored upright; the game lays the body flat. lean = (right, ahead): bank or dive / flare."""
	x, y = lean
	# (Mark 2026-12-16: "the arms seem locked in place at a weird shape"): the arms were bent to about three quarters of
	# their length with the elbows back, a fixed crook. Now they are nearly straight out to the sides like wings, a little
	# below the shoulders and a little behind them, the elbows soft and dropped toward the feet, and they flex with the
	# air: both arms rise and fall about 3 cm through the loop and the hands lag the elbows.
	def make(flex):
		spread = 0.66 - 0.16 * max(0.0, y)                     # a dive sweeps the arms back, a flare opens them
		back = 0.14 + 0.012 * flex + 0.14 * max(0.0, y) - 0.10 * max(0.0, -y)
		drop = 0.24 * max(0.0, y)
		lz, rz = 1.30 - drop + 0.10 * x + 0.03 * flex, 1.30 - drop - 0.10 * x + 0.03 * flex
		legs = 0.24 - 0.08 * max(0.0, y)
		return body_key(
			spine=(-10 - 6 * max(0.0, -y) + 1.5 * flex, 0, -8 * x), head=(-30 + 10 * max(0.0, y), 0, 6 * x),
			fl=((legs, 0.05 + 0.10 * max(0.0, -y), 0.11 + 0.12 * max(0.0, -y)), 14, 58),
			fr=((-legs, 0.07 + 0.10 * max(0.0, -y), 0.11 + 0.12 * max(0.0, -y)), -14, 58),
			hl=open_hand("l", (spread, back, lz), (0.1 * flex, -1, -0.15), (0.2, 0.5, -0.85), curl=0.1),
			hr=open_hand("r", (-spread, back, rz), (-0.1 * flex, -1, -0.15), (-0.2, 0.5, -0.85), curl=0.1))
	return {"body": [(0.0, make(-1)), (1.1, make(1)), (2.2, make(-1))]}


def mantle():
	"""Pulling up over a ledge (the game lifts the pawn at 6 m/s, so the pull lasts about 0.3-0.45 s: Mark 2026-12-21,
	"big and cartoony"). The old 1.1 s clip only ever showed its first third. Now all of it fits in 0.5 s: both hands slap
	onto the edge overhead, an explosive pull with the right knee driven up to the chest, the chest thrown over the edge
	as the hands press down, then the body pops up onto its feet."""
	def hands(z, y=-0.34, spread=0.20):
		return dict(hl=open_hand("l", (spread, y, z), (0, 0.3, -1), (0.8, 0.2, -0.4), curl=0.7),
					hr=open_hand("r", (-spread, y, z), (0, 0.3, -1), (-0.8, 0.2, -0.4), curl=0.7))
	grab = body_key(move=(0, 0.04, 0), spine=(-10, 0, 0), head=(-24, 0, 0), fl=((0.11, 0.04, 0.10), 6, 40), fr=((-0.12, 0.10, 0.12), -14, 44), **hands(1.92, -0.30, 0.26))
	pull = body_key(move=(0, -0.02, 0.04), spine=(14, 0, 0), head=(-18, 0, 0), fl=((0.12, 0.06, 0.16), 6, 34), fr=((-0.13, -0.24, 0.58), -10, -4), **hands(1.36, -0.36))
	press = body_key(move=(0, -0.10, 0.02), spine=(36, 0, 0), head=(-34, 0, 0), fl=((0.12, 0.12, 0.30), 6, 24), fr=((-0.14, -0.34, 0.40), -10, -10), **hands(1.00, -0.34, 0.18))
	pop = body_key(move=(0, -0.04, 0.03), hips=(-4, 0, 0), spine=(-6, 0, 0), head=(4, 0, 0),
				   hl=open_hand("l", (0.42, -0.08, 1.30), (0, 0.3, -1)), hr=open_hand("r", (-0.42, -0.06, 1.28), (0, 0.3, -1)))
	return {"body": [(0.0, grab), (0.12, pull), (0.26, press), (0.38, crouch_load(0.7)), (0.50, pop), (0.66, body_key())]}


def sit():
	"""On a seat: thighs level, shins down, hands on the knees."""
	def make(b):
		return body_key(move=(0, 0.10, -0.44 + 0.003 * b), hips=(-4, 0, 0), spine=(2 - b, 0, 0),
						fl=((0.14, -0.42, 0.10), 4, 0), fr=((-0.14, -0.42, 0.10), -4, 0),
						hl=open_hand("l", (0.17, -0.36, 0.62), (0, 0.2, -1), (0.7, 0.5, 0.0), curl=0.4),
						hr=open_hand("r", (-0.17, -0.36, 0.62), (0, 0.2, -1), (-0.7, 0.5, 0.0), curl=0.4))
	return {"body": breathe(make, 3.2)}


def swim(stroke):
	"""Treading water upright (stroke 0) or flat on the front (stroke 1): a breaststroke, both arms and both legs together,
	so nothing crosses the body and there is no roll to get wrong."""
	if not stroke:
		def make(ph):
			return body_key(spine=(4, 0, 0), head=(-8, 0, 0),
							fl=((0.16, -0.06 + 0.10 * ph, 0.16 + 0.05 * ph), 10, 40), fr=((-0.16, 0.06 - 0.10 * ph, 0.16 - 0.05 * ph), -14, 40),
							hl=open_hand("l", (0.40 + 0.06 * ph, -0.30, 1.20), (0, 0, -1), (0.7, 0.4, -0.5)),
							hr=open_hand("r", (-0.40 + 0.06 * ph, -0.30, 1.20), (0, 0, -1), (-0.7, 0.4, -0.5)))
		return {"body": [(0.0, make(-1)), (0.6, make(1)), (1.2, make(-1))]}

	# (wrist of the left arm, palm, elbow hint; the right is its mirror), legs = (ankle x, y, z)
	glide = ((0.07, -1.00, 1.08), (0.2, 0, -1), (0.6, 0.0, 0.5)), (0.10, 0.84, 0.90)       # stretched out, hands together
	out = ((0.44, -0.74, 1.00), (0.6, 0.6, -0.5), (0.8, 0.0, 0.5)), (0.10, 0.84, 0.90)        # the hands sweep out and back
	under = ((0.15, -0.52, 0.86), (-0.4, 0.2, -1), (1.0, 0.2, -0.1)), (0.20, 0.58, 0.98)      # in under the chest; the heels come up
	shoot = ((0.08, -0.80, 1.00), (0.2, 0, -1), (0.7, 0.0, 0.3)), (0.34, 0.76, 0.90)          # the hands shoot forward; the legs kick out

	def key(pose, lift):
		(w, palm, hint), (fx, fy, fz) = pose
		return body_key(hips=(78, 0, 0), spine=(-6 - lift, 0, 0), head=(-46 - lift, 0, 0),
						fl=((fx, fy, fz), 10, 70), fr=((-fx, fy, fz), -10, 70),
						hl=open_hand("l", w, palm, hint, curl=0.1),
						hr=open_hand("r", (-w[0], w[1], w[2]), (-palm[0], palm[1], palm[2]), (-hint[0], hint[1], hint[2]), curl=0.1))
	return {"body": [(0.0, key(glide, 0)), (0.45, key(glide, 0)), (0.80, key(out, 6)), (1.05, key(under, 10)), (1.30, key(shoot, 2)),
					(1.60, key(glide, 0))]}


def climb():
	"""A ladder: opposite hand and foot go up together."""
	def make(ph):
		up, dn = 0.14 * ph, -0.14 * ph
		return body_key(move=(0, 0.04, 0.0), spine=(4, 0, 3 * ph), head=(-16, 0, 0),
						fl=((0.12, -0.16, 0.26 + up), 4, 6), fr=((-0.12, -0.16, 0.26 + dn), -4, 6),
						hl=open_hand("l", (0.18, -0.40, 1.50 + dn), (0, -1, 0), (0.7, 0.2, -0.6), curl=0.9),
						hr=open_hand("r", (-0.18, -0.40, 1.50 + up), (0, -1, 0), (-0.7, 0.2, -0.6), curl=0.9))
	return {"body": [(0.0, make(-1)), (0.45, make(1)), (0.9, make(-1))]}


def flail():
	"""Thrown through the air by a hit: on the back of the fall, limbs loose."""
	def make(ph):
		return body_key(hips=(-18, 0, 6 * ph), spine=(-14, 8 * ph, 0), head=(14, 0, 0),
						fl=((0.18, -0.22 - 0.08 * ph, 0.34 + 0.08 * ph), 14, 20), fr=((-0.18, -0.12 + 0.08 * ph, 0.28 - 0.08 * ph), -18, 24),
						hl=open_hand("l", (0.52, -0.16 + 0.10 * ph, 1.44 + 0.10 * ph), (0, -1, 0), (0.6, 0.6, 0.2)),
						hr=open_hand("r", (-0.52, -0.16 - 0.10 * ph, 1.44 - 0.10 * ph), (0, -1, 0), (-0.6, 0.6, 0.2)))
	return {"body": [(0.0, make(-1)), (0.35, make(1)), (0.7, make(-1))]}


def drop_item():
	"""Dropping something into the world (Mark 2026-12-21: "When a player drops something into the world maybe we have
	their arm like reach out and it just kinda appears on the ground"): upper body only, over whatever the legs do. The
	right arm swings out ahead and down with the chest dipping after it, the hand opens at full reach (the item shows
	on the ground about then), and the arm swings back."""
	reach = stance(pitch=22, yaw=-8, hand_l=hang("l"),
				   hand_r={"wrist": (-0.26, -0.56, 0.98), "palm": (0.2, -0.2, -1), "curl": 0.8, "elbow": (-0.7, 0.3, -0.4)})
	let_go = stance(pitch=26, yaw=-10, hand_l=hang("l"),
					hand_r={"wrist": (-0.27, -0.60, 0.92), "palm": (0.2, -0.2, -1), "curl": 0.05, "elbow": (-0.7, 0.3, -0.4)})
	back = stance(pitch=6, yaw=-2, hand_l=hang("l"),
				  hand_r={"wrist": (-0.27, -0.22, 0.98), "palm": (1, 0.1, -0.3), "curl": 0.3, "elbow": (-0.5, 0.8, -0.3)})
	return {"body": [(0.0, stance(hand_l=hang("l"), hand_r=hang("r"))), (0.12, reach), (0.20, let_go), (0.34, back), (0.55, stance(hand_l=hang("l"), hand_r=hang("r")))]}


# ---- one-off actions (Mark 2026-12-21: "make these" - harvest / pick up, eat, reach for doors, levers and buttons,
# craft at a bench like tying a knot, and the bola spin with the arm "generating force")
def reach_key(z, bend, grab=0.2, ahead=0.50):
	"""Reaching out with the right hand to something `z` m off the ground and `ahead` m in front: the body only bends
	over as far as the height asks (bend 0 = upright, 1 = down to the ground)."""
	hr = {"wrist": (-0.18, -ahead, z), "palm": (0.3, -0.3, -1) if z < 1.2 else (0.4, -0.6, 0.7), "curl": grab,
		  "elbow": (-0.7, 0.3, -0.4) if z < 1.2 else (-0.5, 0, -0.9)}
	return body_key(move=(0, 0.08 * bend, -0.20 * bend), hips=(16 * bend, 0, 0), spine=(4 + 36 * bend - (6 if z > 1.45 else 0), -6, 0),
					head=(-26 * bend + (-14 if z > 1.45 else 6), 0, 0),
					fr=((-0.125, 0.065 + 0.10 * bend, 0.09), -22, 0),
					hl=open_hand("l", (0.24, 0.02 + 0.08 * bend, 0.90 - 0.20 * bend), elbow=(0.5, 0.8, -0.2)), hr=hr)


def harvest(z, bend):
	"""Reach out, close the hand on it, pull it back in to the hip."""
	stand = body_key()
	pull = body_key(spine=(6 * bend, -3, 0), hl=open_hand("l", (0.24, 0.0, 0.90)),
					hr={"wrist": (-0.26, -0.18, 1.00), "palm": (1, 0, -0.3), "curl": 0.9, "elbow": (-0.6, 0.8, -0.2)})
	return {"body": [(0.0, stand), (0.16, reach_key(z, bend, 0.15)), (0.24, reach_key(z, bend, 0.95)), (0.44, pull), (0.62, stand)]}


def harvest_low():
	return harvest(0.32, 1.0)


def harvest_mid():
	return harvest(0.95, 0.3)


def harvest_high():
	return harvest(1.62, 0.0)


def eat_key(chew=0.0, at_mouth=1.0, chomp=0.0):
	"""The right hand up at the mouth holding the food. `chomp` 1 = biting: the head ducks forward into the food; 0 =
	chewing with the food pulled a little away. `chew` -1..1 bobs the head and shoulders."""
	# 2026-12-21 (Mark: "eat still looks like you're eating your arm"): the old target sat at eye height with the elbow tucked
	# in front of the chest, so the forearm stood up across the face. Now the elbow hangs low and out to the side and the
	# forearm comes up to the chin at a slant, the food at the lips. The hand stays a forearm's width out from the chin
	# (pulled any closer the elbow flips up and out) and a bite is the whole chest leaning into the food
	lips = (-0.04, -0.15, 1.52)     # chewing, measured off the posed mesh
	o = _env("EAT_OFF", (-0.05, -0.08, -0.03))
	away = 1 - at_mouth
	w = (lips[0] + o[0] - 0.10 * away, lips[1] + o[1] - 0.06 * away - _envf("EAT_FWD", 0.01) * chomp, lips[2] + o[2] - 0.45 * away + 0.012 * chew - _envf("EAT_DROP", 0.03) * chomp)
	cr = {"pitch": 0.0, "yaw": 0.0, "roll": 4 * chew}
	k = stance(pitch=6 + _envf("EAT_LEAN", 0) * chomp + 2 * chew, yaw=-8, head={"yaw": 4, "pitch": 6 + _envf("EAT_NOD", 20) * chomp + 6 * chew, "roll": 3 * chew}, hand_l=hang("l"),
			   hand_r={"wrist": w, "palm": _env("EAT_PALM", (1, 0, 0)), "curl": 0.85, "elbow": _env("EAT_ELBOW", (-0.3, 0.3, -0.9))})
	k["clavicle_r"], k["clavicle_l"] = dict(cr), dict(cr, roll=-4 * chew)
	return k


def eat_in():
	"""Lifting the food to the mouth fast and taking the first big bite; eat_loop then chomps and chews for as long as
	the eating lasts, eat_out lowers the hand (Mark 2026-12-21: the first eat sample was "not great": a hand parked at the
	mouth with a little nod)."""
	return {"body": [(0.0, stance(hand_l=hang("l"), hand_r=hang("r"))), (0.10, eat_key(0, 0.7)), (0.18, eat_key(0, 1, 1)), (0.30, eat_key(1, 1, 0))]}


def eat_loop():
	"""A big bite (the head ducks into the food), the food pulled away, three quick chews with the shoulders bouncing."""
	return {"body": [(0.0, eat_key(1, 1, 0)), (0.10, eat_key(0, 1, 1)), (0.22, eat_key(1, 1, 0)), (0.34, eat_key(-1)), (0.46, eat_key(1)),
					(0.58, eat_key(-1)), (0.70, eat_key(1, 1, 0))]}


def eat_out():
	return {"body": [(0.0, eat_key(1, 1, 0)), (0.14, eat_key(0, 0.5)), (0.30, stance(hand_l=hang("l"), hand_r=hang("r")))]}


def use_reach():
	"""Doors, levers and buttons: the right arm shoots out at chest height, the palm pushes, the arm comes back."""
	def at(y, z, curl, pitch):
		return stance(pitch=pitch, yaw=-10, hand_l=hang("l"),
					  hand_r={"wrist": (-0.20, y, z), "palm": (0.6, -0.8, 0), "curl": curl, "elbow": (-0.7, 0.4, -0.5)})
	return {"body": [(0.0, stance(hand_l=hang("l"), hand_r=hang("r"))), (0.12, at(-0.52, 1.22, 0.1, 10)), (0.18, at(-0.62, 1.24, 0.25, 14)),
					(0.32, at(-0.58, 1.22, 0.2, 12)), (0.52, stance(hand_l=hang("l"), hand_r=hang("r")))]}


def craft_loop():
	"""At a bench, tying a knot: head down over the hands at waist height, the hands loop round each other twice, then
	yank apart to pull it tight."""
	def k(lx, ly, lz, rx, ry, rz, pitch=12, head=26):
		return stance(pitch=pitch, yaw=-4, head={"yaw": 4, "pitch": head, "roll": 0},
					  hand_l={"wrist": (lx, ly, lz), "palm": (-0.3, -0.2, -1), "curl": 0.7, "elbow": (0.7, 0.5, -0.4)},
					  hand_r={"wrist": (rx, ry, rz), "palm": (0.3, -0.2, -1), "curl": 0.7, "elbow": (-0.7, 0.5, -0.4)})
	base = k(0.08, -0.40, 1.02, -0.08, -0.40, 1.02)
	return {"body": [(0.0, base), (0.15, k(0.02, -0.46, 1.08, -0.10, -0.36, 0.98)), (0.30, k(-0.04, -0.40, 1.04, 0.04, -0.44, 1.02)),
					(0.45, k(0.06, -0.36, 0.98, -0.02, -0.46, 1.08)), (0.60, k(0.02, -0.46, 1.06, -0.08, -0.38, 1.00)),
					(0.74, k(0.08, -0.40, 1.02, -0.08, -0.40, 1.02)), (0.84, k(0.30, -0.36, 1.06, -0.30, -0.36, 1.06, 8, 22)),
					(1.00, k(0.28, -0.38, 1.04, -0.28, -0.38, 1.04, 10, 24)), (1.20, base)]}


def bola_spin():
	"""The bola whirled over the head (Mark 2026-12-21: "arm should kinda rotate to pretend were generating force"; on
	the first sample: "the bola seems stiff, maybe have the elbow bent a little and bola should be like a tiny bit behind
	the head, not in front of it"): the hand drives a wide circle a little behind and above the head with the elbow
	bent, and the chest and shoulders swing with each turn. One turn a loop; the game sets the rate with the spin."""
	def k(a):
		cx, cy, cz, r = -0.33, 0.05, 1.93, 0.15     # beside and above the head, a little behind (2026-12-21: the arm clipped the head at -0.10)
		w = (cx + r * math.cos(a), cy + r * math.sin(a), cz + 0.03 * math.sin(a))
		st = stance(pitch=-4 + 3 * math.sin(a), yaw=-10 + 8 * math.cos(a), roll=-5 + 4 * math.sin(a),
					hand_l=open_hand("l", (0.38, -0.16, 1.06), elbow=(0.6, 0.5, -0.4)),
					hand_r={"wrist": w, "palm": _env("BOLA_PALM", (0.7, -0.7, 0)), "curl": 0.95, "elbow": _env("BOLA_ELBOW", (-0.9, -0.2, -0.3))})
		st["clavicle_r"] = {"pitch": 0.0, "yaw": 4 * math.cos(a), "roll": 10 + 4 * math.sin(a)}
		return st
	return {"body": [(i * 0.6 / 8, k(2 * math.pi * i / 8)) for i in range(9)]}


# ---- tools, water, animals, emotes (Mark 2026-12-21: "Pickaxe should be a big 2 handed overhead slam into the ground,
# player should put their whole body into it", hoe / cultivator, "a drowning animation, the player grabs their throat and
# just kinda sinks", "a feed animation, player should kneel on one knee and stick their hand out", a drink, "emotes!!")
def two_hands(grip_r, grip_l, palm_r=None, palm_l=None, elbow_r=None, elbow_l=None):
	"""Both fists on one handle (right hand low by the butt, left above it)."""
	pr, er = _env("TOOL_PALM", (0.2, -0.3, -1)), _env("TOOL_ELBOW", (-0.9, 0, 0.2))
	return (open_hand("l", grip_l, palm_l or (-pr[0], pr[1], pr[2]), elbow_l or (-er[0], er[1], er[2]), curl=1.0),
			open_hand("r", grip_r, palm_r or pr, elbow_r or er, curl=1.0))


def tool_key(grip_r, grip_l, move=(0, 0, 0), hips=(0, 0, 0), spine=(0, 0, 0), head=(0, 0, 0), stride=0.0, palm=None, elbow=None, palm_l=None):
	"""A two-handed tool pose; `stride` puts the left foot ahead and the right back for a planted swing. `palm` / `elbow`
	(the right hand's; the left mirrors them) turn the fists for this key, which turns the handle with them."""
	hl, hr = two_hands(grip_r, grip_l, palm, palm_l or ((-palm[0], palm[1], palm[2]) if palm else None),
					   elbow, (-elbow[0], elbow[1], elbow[2]) if elbow else None)
	fl = ((0.13, -0.045 - 0.18 * stride, 0.09), 10, 0)
	fr = ((-0.14, 0.065 + 0.14 * stride, 0.09), -26, 0)
	return body_key(move=move, hips=hips, spine=spine, head=head, fl=fl, fr=fr, hl=hl, hr=hr)


def overhead_swing(weight=1.0, stride=0.6):
	"""A straight up-and-down overhead swing (Mark 2026-12-21 on the first pickaxe: "needs to have it kinda behind the head,
	were not slamming gandalfs staff into the ground ... like an overhead attack almost but it should be straight
	up/down"): both fists come up the middle over the forehead with the head of the tool dropped back behind the head and
	the back arched, then the whole body drives it straight down the middle into the ground ahead, no twist. `weight` 1 =
	the pickaxe, all in; less = a lighter tool (the cultivator): a lower lift, less arch, less fold and knee drop."""
	w = weight
	sq = (6, 4, -10)       # body_key's idle hips / spine / head yaw, taken out so the swing runs square down the middle
	tp = _env("TOP_PALM", (1, 0, 0))
	lp, sp, spl = _env("LIFT_PALM", (1, 1, -1)), _env("SLAM_PALM", (1, -0.5, -0.5)), _env("SLAML_PALM", (-0.5, 1, 0))
	te = _env("TOP_ELBOW", (-0.4, -0.8, 0.4))
	rest = tool_key((-0.20, -0.30, 1.02), (-0.04, -0.36, 1.12), stride=stride)
	lift = tool_key((-0.05, -0.26, 1.55 + 0.10 * w), (0.01, -0.24, 1.66 + 0.10 * w), move=(0, 0.02, 0.02 * w),
					hips=(-4 * w, sq[0], 0), spine=(-10 * w, sq[1], 0), head=(6 * w, sq[2], 0), stride=stride, palm=lp, elbow=_env("LIFT_ELBOW", (-0.3, -0.4, -0.85)))
	ty = _envf("TOP_Y", 0.10)
	top = tool_key((-0.04, ty * w, 1.78 + 0.08 * w), (0.02, ty * w + 0.07, 1.75 + 0.08 * w), move=(0, 0.03 * w, 0.04 * w),
				   hips=(-4 * w, sq[0], 0), spine=(-10 - 10 * w, sq[1], 0), head=(8 + 6 * w, sq[2], 0), stride=stride, palm=tp, elbow=te)
	mp = _env("MID_PALM", (1, 1, -1))
	mid = tool_key((-0.04, -0.46, 1.40 + 0.06 * (1 - w)), (0.02, -0.44, 1.49 + 0.06 * (1 - w)), move=(0, -0.02 * w, -0.08 * w),
				   hips=(8 * w, sq[0], 0), spine=(14 * w, sq[1], 0), head=(-8 * w, sq[2], 0), stride=stride, palm=mp, elbow=_env("MID_ELBOW", (-0.3, -0.4, -0.85)))
	sz = _envf("SLAM_Z", 0.48)
	sy = _envf("SLAM_YAW", 0)
	sx = _envf("SLAM_X", 0)
	slam = tool_key((-0.04 + sx, -0.56 + 0.10 * (1 - w), sz + 0.12 * (1 - w)), (0.02 + sx, -0.66 + 0.10 * (1 - w), sz - 0.08 + 0.12 * (1 - w)),
					move=(0, -0.06 * w, -0.30 * w - 0.12 * (1 - w)), hips=(24 * w + 8 * (1 - w), sq[0] + sy, 0), spine=(52 * w + 20 * (1 - w), sq[1] + sy, 0),
					head=(-40 * w - 18 * (1 - w), sq[2], 0), stride=stride, palm=sp, palm_l=spl, elbow=_env("SLAM_ELBOW", (0, 0.5, -0.9)))
	bounce = tool_key((-0.04, -0.54 + 0.10 * (1 - w), 0.72 + 0.20 * (1 - w)), (0.02, -0.64 + 0.10 * (1 - w), 0.64 + 0.20 * (1 - w)),
					  move=(0, -0.04 * w, -0.20 * w - 0.06 * (1 - w)), hips=(18 * w + 6 * (1 - w), sq[0], 0), spine=(38 * w + 16 * (1 - w), sq[1], 0),
					  head=(-34 * w - 14 * (1 - w), sq[2], 0), stride=stride, palm=sp, palm_l=spl)
	return rest, lift, top, mid, slam, bounce


def pickaxe_slam():
	"""Hoisted straight up over the forehead with the pick dropped behind the head, the back arched and up on the toes,
	then driven straight down into the rock ahead: the knees drop, the hips fire forward, the chest folds over, and it
	bounces a little off the rock."""
	# timed to the game's strike (ToolPickaxe: the hit lands 0.8 s after the click, one swing a second;
	# PlayerAnimation.Pickaxe.cs whips from the top to the hit in the last 0.12 s)
	rest, lift, top, mid, slam, bounce = overhead_swing(1.0)
	return {"body": [(0.0, rest), (0.30, lift), (0.62, top), (0.70, mid), (0.80, slam), (0.88, slam), (1.0, rest)]}


def hoe_chop():
	"""Two hands on the handle, raised in front of the face, then chopped down into the soil a step ahead and pulled back."""
	rest = tool_key((-0.20, -0.30, 1.02), (-0.04, -0.36, 1.12), stride=0.4)
	up = tool_key((-0.12, -0.20, 1.62), (-0.02, -0.26, 1.74), move=(0, 0.03, 0.01), hips=(-4, -6, 0), spine=(-10, -6, 0), head=(8, 4, 0), stride=0.4)
	chop = tool_key((-0.08, -0.56, 0.72), (0.00, -0.66, 0.62), move=(0, -0.04, -0.14), hips=(14, 0, 0), spine=(32, 0, 0), head=(-28, 0, 0), stride=0.4,
					palm_l=_env("HOE_LPALM", (1, 0, -1)))
	drag = tool_key((-0.12, -0.44, 0.80), (-0.04, -0.52, 0.72), move=(0, 0.0, -0.10), hips=(10, 0, 0), spine=(24, 0, 0), head=(-22, 0, 0), stride=0.4)
	return {"body": [(0.0, rest), (0.18, up), (0.30, chop), (0.46, drag), (0.68, rest)]}


def cultivator_plant():
	"""The cultivator is a tool like the hoe (Mark 2026-12-21: "maybe it can use a similar animation as the pickaxe just
	not as heavy"): the same straight up-and-down overhead swing, lighter - the tool comes up over the head without the
	big arch, chops down into the soil without the deep knee drop, and it is quicker."""
	rest, lift, top, mid, slam, bounce = overhead_swing(_envf("CULT_W", 0.45), stride=0.4)
	return {"body": [(0.0, rest), (0.16, lift), (0.30, top), (0.36, mid), (0.42, slam), (0.52, slam), (0.76, rest)]}


def drown():
	"""Drowning: both hands clutch the throat, the head thrown back, the legs kick weaker and weaker; a loop the game
	plays while the pawn sinks."""
	# 2026-12-21 (Mark: "drown doesnt have hands on the throat"): the hands were crossed a hand's width in front of the
	# chin. Now each hand closes on its own side of the neck under the jaw (the neck measured off the posed mesh), the
	# elbows hanging down and out
	nx, ny, nz = -0.05, _envf("DROWN_Y", -0.06), _envf("DROWN_Z", 1.42)
	gx = _envf("DROWN_GX", 0.07)
	gp, ge = _env("DROWN_PALM", (0.7, 0.5, 0.5)), _env("DROWN_ELBOW", (-0.5, -0.4, -0.75))

	def k(kick, tilt):
		return body_key(move=(0, 0.02, 0.02), hips=(6, 0, 1 * kick), spine=(-8 - 2 * tilt, 1 * kick, 1 * kick), head=(-30 - 6 * tilt, 5 * kick, 6 * kick),
						fl=((0.12, -0.10 + 0.14 * kick, 0.20 + 0.08 * max(kick, 0)), 6, 50), fr=((-0.12, 0.08 - 0.14 * kick, 0.20 + 0.08 * max(-kick, 0)), -10, 54),
						hl=open_hand("l", (nx + gx + _envf("DROWN_LX", 0.09), ny, nz + 0.01), _env("DROWN_LPALM", (-0.7, 0.6, 0.3)), _mirror(ge), curl=0.75),
						hr=open_hand("r", (nx - gx, ny, nz), gp, ge, curl=0.75))
	return {"body": [(0.0, k(-1, 0)), (0.22, k(1, 1)), (0.44, k(-1, 0.5)), (0.66, k(1, 1)), (0.88, k(-1, 0))]}


def kneel(hand_r=None, hand_l=None, spine=(8, 0, 0), head=(-6, 0, 0)):
	"""Down on the left knee: the right foot planted ahead, the left shin on the ground behind."""
	return body_key(move=(0.0, 0.04, -0.44), hips=(4, 0, 0), spine=spine, head=head,
					fl=((0.13, 0.34, 0.07), 8, -58), fr=((-0.13, -0.32, 0.09), -14, 0),
					hl=hand_l or open_hand("l", (0.20, -0.30, 0.72), (0, 0.2, -1), (0.7, 0.4, -0.2), curl=0.4),
					hr=hand_r)


def feed():
	"""Kneeling on one knee with the right hand held out low, palm up, offering food to an animal; held while feeding."""
	out = open_hand("r", (-0.16, -0.66, 0.80), _env("FEED_PALM", (0.7, -0.3, 0.6)), _env("FEED_ELBOW", (-0.5, 0, -0.9)), curl=0.15)
	offer = kneel(out, spine=(14, 0, 0), head=(-14, 0, 0))
	nudge = kneel(open_hand("r", (-0.16, -0.70, 0.82), _env("FEED_PALM", (0.7, -0.3, 0.6)), _env("FEED_ELBOW", (-0.5, 0, -0.9)), curl=0.15), spine=(16, 0, 0), head=(-16, 0, 0))
	return {"body": [(0.0, offer), (0.8, nudge), (1.6, offer)]}


def drink():
	"""Drinking from a cup in the right hand, standing (Mark 2026-12-21: "Drink should be like from a cup, were not drinking
	ground water, also do just 1 handed drink"; then "player tips their head back but needs to be at the same time as the
	arm slightly raises" - the eat for crafted drinks like smoothies): the cup comes up upright to the chin, then the arm
	lifts it and the head goes back together, one motion, for a long swallow, and both come back down together. The
	left arm hangs."""
	up_p, tip_p = _env("CUP_PALM", (1, 0, 0)), _env("TIP_PALM", (1, 0, 0))
	el = _env("CUP_ELBOW", (-0.3, 0.3, -0.9))
	o = _env("CUP_OFF", (-0.05, -0.10, -0.10))
	lips = (-0.04, -0.14, 1.53)

	tel = _env("TIP_ELBOW", (-0.3, 0.3, -0.9))
	to = _env("TIP_OFF", (0.0, 0.05, 0.09))

	def k(tip, at, palm):
		# the fist can only tip the cup about 45 degrees toward the face, so the head goes back to meet it; the rim at the lips
		w = (lips[0] + o[0] + to[0] * tip - 0.06 * (1 - at), lips[1] + o[1] + to[1] * tip - 0.08 * (1 - at), lips[2] + o[2] + to[2] * tip - 0.30 * (1 - at))
		return stance(pitch=4 + _envf("CUP_LEAN", 2) * tip, yaw=-6, head={"yaw": 2, "pitch": 4 - _envf("CUP_HEAD", 40) * tip, "roll": 0}, hand_l=hang("l"),
					  hand_r={"wrist": w, "palm": palm, "curl": 0.9, "elbow": tel if tip > 0.5 else el})
	rest = stance(hand_l=hang("l"), hand_r=hang("r"))
	return {"body": [(0.0, rest), (0.22, k(0, 0.6, up_p)), (0.34, k(0, 1, up_p)), (0.58, k(1, 1, tip_p)), (0.95, k(1, 1, tip_p)),
					(1.12, k(0, 1, up_p)), (1.24, k(0, 0.5, up_p)), (1.45, rest)]}


def emote_wave():
	"""A big friendly wave over the head, three times."""
	def k(side):
		return stance(yaw=-6, roll=-3 * side, hand_l=hang("l"),
					  hand_r={"wrist": (-0.36 - 0.12 * side, -0.10, 1.86), "palm": _env("WAVE_PALM", (1, 0, 0)), "curl": 0.05, "elbow": _env("WAVE_ELBOW", (-0.7, -0.3, -0.6))})
	down = stance(yaw=-3, hand_l=hang("l"), hand_r={"wrist": (-0.34, -0.14, 1.30), "palm": _env("WAVED_PALM", (1, 0, 0)), "curl": 0.3,
														 "elbow": _env("WAVED_ELBOW", (-0.7, 0.3, -0.6))})
	return {"body": [(0.0, stance(hand_l=hang("l"), hand_r=hang("r"))), (0.10, down), (0.24, k(-1)), (0.42, k(1)), (0.60, k(-1)), (0.80, k(1)), (1.00, k(-1)),
					(1.16, down), (1.36, stance(hand_l=hang("l"), hand_r=hang("r")))]}


def emote_point():
	"""Point straight ahead: the arm shoots out, the index finger out, the chest leans into it, held a beat."""
	pt = stance(pitch=6, yaw=-14, hand_l=hang("l"),
				hand_r={"wrist": (-0.22, -0.68, 1.42), "palm": (0.7, 0, -0.7), "curl": 1.0, "point": 1.0, "elbow": (-0.7, 0.3, -0.5)})
	rise = stance(pitch=3, yaw=-8, hand_l=hang("l"),
				  hand_r={"wrist": (-0.24, -0.40, 1.16), "palm": _env("PTUP_PALM", (0.7, 0, -0.7)), "curl": 0.9, "elbow": (-0.7, 0.4, -0.5)})
	return {"body": [(0.0, stance(hand_l=hang("l"), hand_r=hang("r"))), (0.08, rise), (0.16, pt), (0.90, pt), (1.03, rise),
					(1.18, stance(hand_l=hang("l"), hand_r=hang("r")))]}


def emote_cheer():
	"""Both fists punched up overhead with a little hop, twice."""
	up = body_key(move=(0, 0, 0.06), spine=(-10, 0, 0), head=(10, 0, 0),
				  hl=open_hand("l", (0.24, -0.06, 2.02), _mirror(_env("CHEER_PALM", (0, -1, 0))), _mirror(_env("CHEER_ELBOW", (-0.9, 0.3, 0.2))), curl=1.0),
				  hr=open_hand("r", (-0.24, -0.06, 2.02), _env("CHEER_PALM", (0, -1, 0)), _env("CHEER_ELBOW", (-0.9, 0.3, 0.2)), curl=1.0))
	down = body_key(move=(0, 0.02, -0.08), spine=(6, 0, 0), head=(-4, 0, 0),
					hl=open_hand("l", (0.30, -0.18, 1.40), (0, 0.3, -1), (0.9, 0.3, -0.3), curl=1.0),
					hr=open_hand("r", (-0.30, -0.18, 1.40), (0, 0.3, -1), (-0.9, 0.3, -0.3), curl=1.0))
	return {"body": [(0.0, body_key()), (0.14, down), (0.30, up), (0.50, down), (0.66, up), (0.90, down), (1.10, body_key())]}


def emote_thumbs_up():
	"""A thumbs up held out in front of the chest with a nod."""
	tu = stance(pitch=2, yaw=-8, head={"yaw": 6, "pitch": 6, "roll": 0}, hand_l=hang("l"),
				hand_r={"wrist": (-0.20, -0.44, 1.30), "palm": (1, 0, 0), "curl": 1.0, "thumb": 0.0, "elbow": (-0.7, 0.4, -0.6)})
	return {"body": [(0.0, stance(hand_l=hang("l"), hand_r=hang("r"))), (0.16, tu), (0.36, stance(pitch=2, yaw=-8, head={"yaw": 6, "pitch": -6, "roll": 0}, hand_l=hang("l"), hand_r=tu["hand_r"])),
					(0.90, tu), (1.10, stance(hand_l=hang("l"), hand_r=hang("r")))]}


def emote_dance():
	"""A goofy little dance: hips swing side to side, the knees pump, the arms swing across the body. A loop."""
	def k(side, dip):
		return body_key(move=(0.05 * side, 0, -0.06 * dip), hips=(0, 10 * side, 8 * side), spine=(4, -14 * side, -8 * side), head=(-4, 10 * side, 6 * side),
						hl=open_hand("l", (0.10 + 0.20 * side, -0.32, 1.20 + 0.10 * side), (0, 0.3, -1), (0.8, 0.3, -0.4), curl=0.6),
						hr=open_hand("r", (-0.10 + 0.20 * side, -0.32, 1.20 - 0.10 * side), (0, 0.3, -1), (-0.8, 0.3, -0.4), curl=0.6))
	return {"body": [(0.0, k(-1, 0)), (0.25, k(0, 1)), (0.5, k(1, 0)), (0.75, k(0, 1)), (1.0, k(-1, 0))]}


def feral_call():
	"""The Howler's call (design doc: when alerted it calls the other ferals within about 100 m; Mark 2026-12-24 asked for
	every entity state animated): a dip as it fills its chest, both hands cupped round the mouth with the elbows out, the
	head thrown back for a long howl, then down again. 2 s, played once by EntityCombat.OwnBody.cs."""
	def cup(y, z, elbow_up):
		# wrists either side of the mouth, fingers meeting in front of it; the mouth moves back and up as the head goes back
		hl = open_hand("l", (0.075, y, z), _mirror(_env("CALL_PALM", (0.9, -0.3, 0.2))), (0.9, 0.1, -0.2 + elbow_up), curl=0.35)
		hr = open_hand("r", (-0.075, y, z), _env("CALL_PALM", (0.9, -0.3, 0.2)), (-0.9, 0.1, -0.2 + elbow_up), curl=0.35)
		return hl, hr
	rise = body_key(move=(0, 0.02, -0.06), spine=(14, 0, 0), head=(4, -10, 0),
					hl=open_hand("l", (0.14, -0.24, 1.30), (-0.6, 0.2, 0.7), (0.8, 0.2, -0.4), curl=0.4),
					hr=open_hand("r", (-0.14, -0.24, 1.30), (0.6, 0.2, 0.7), (-0.8, 0.2, -0.4), curl=0.4))
	hl, hr = cup(-0.150, 1.560, 0.0)
	cupped = body_key(move=(0, 0.01, -0.02), spine=(-4, 0, 0), head=(-10, -10, 0), hl=hl, hr=hr)
	hl, hr = cup(-0.115, 1.600, 0.15)
	howl = body_key(move=(0, 0.02, 0.01), hips=(-2, 0, 0), spine=(-8, 0, 0), head=(-22, -10, 0), hl=hl, hr=hr)
	hl, hr = cup(-0.105, 1.610, 0.2)
	howl2 = body_key(move=(0, 0.025, 0.015), hips=(-3, 0, 0), spine=(-10, 0, 2), head=(-25, -10, 0), hl=hl, hr=hr)
	return {"body": [(0.0, body_key()), (0.25, rise), (0.48, cupped), (0.70, howl), (1.15, howl2), (1.55, howl), (1.75, cupped), (2.0, body_key())]}


def feral_bash():
	"""The Rager's shoulder bash at the end of its charge (design doc: "special charge-and-bash causing major stun"): it
	plants the left foot, drops and drives the left shoulder (the iron pauldron) through the target with the left fist
	tucked to the chest and the right arm thrown back, then straightens. 0.9 s, the hit at 0.25 s (EntityBrain.Specials.cs)."""
	fl_drive, fr_drive = ((0.13, -0.32, 0.09), 4, 0), ((-0.14, 0.24, 0.12), -30, 18)
	tuck = open_hand("l", (0.10, -0.20, 1.22), (-0.7, 0.3, 0.6), (0.9, -0.2, -0.3), curl=1.0)
	back = open_hand("r", (-0.30, 0.18, 1.00), (0.8, 0.3, 0), (-0.6, 0.6, -0.4), curl=1.0)
	load = body_key(move=(0, 0.06, -0.08), hips=(6, 20, 0), spine=(10, _envf("BASH_YAW", 30), 0), head=(-6, -20, 0),
					fl=((0.12, -0.16, 0.09), 4, 0), fr=((-0.14, 0.18, 0.09), -30, 0), hl=tuck, hr=back)
	drive = body_key(move=(0, -0.22, -0.12), hips=(14, -25, 0), spine=(22, -_envf("BASH_YAW", 30), -6), head=(-20, 20, 0),
					 fl=fl_drive, fr=fr_drive, hl=tuck, hr=open_hand("r", (-0.32, 0.30, 1.08), (0.8, 0.3, 0), (-0.6, 0.6, -0.4), curl=1.0))
	follow = body_key(move=(0, -0.26, -0.10), hips=(10, -20, 0), spine=(16, -22, -4), head=(-14, 14, 0),
					  fl=fl_drive, fr=fr_drive, hl=tuck, hr=back)
	settle = body_key(move=(0, -0.18, -0.04), hips=(4, -6, 0), spine=(6, -6, 0), head=(-4, 4, 0), fl=fl_drive, fr=((-0.14, 0.18, 0.09), -26, 0))
	return {"body": [(0.0, body_key()), (0.14, load), (0.25, drive), (0.42, follow), (0.68, settle), (0.9, body_key(fl=fl_drive, fr=((-0.14, 0.18, 0.09), -26, 0)))]}


BACK_GRIP = (-0.14, 0.12, 1.66)   # the right hand reaching over the right shoulder to the upper back


def weapon_stow():
	"""Putting the weapon away on the back (Mark 2026-12-21: "should put it on our back I think and then it can
	disappear"): the right hand swings the weapon up over the right shoulder, the chest turns into it, the hand lets go
	behind the shoulder (the weapon disappears there) and comes back down."""
	def up(w, curl, yaw, pitch):
		return stance(pitch=pitch, yaw=yaw, hand_l=hang("l"),
					  hand_r={"wrist": w, "palm": _env("STOW_PALM", (0.8, 0, -0.6)), "curl": curl, "elbow": _env("STOW_ELBOW", (-0.8, -0.4, 0.4))})
	return {"body": [(0.0, stance(hand_l=hang("l"), hand_r=hang("r"))), (0.12, up((-0.24, -0.20, 1.50), 0.9, -14, -2)),
					(0.24, up(BACK_GRIP, 0.9, -20, -6)), (0.32, up(BACK_GRIP, 0.1, -18, -5)),
					(0.42, stance(pitch=0, yaw=-8, hand_l=hang("l"), hand_r={"wrist": (-0.28, -0.12, 1.22), "palm": (1, 0, 0), "curl": 0.3, "elbow": (-0.6, 0.4, -0.6)})),
					(0.58, stance(hand_l=hang("l"), hand_r=hang("r")))]}


def weapon_draw():
	"""The other way: the right hand reaches over the shoulder, grabs the new weapon off the back (it appears there) and
	whips it forward into the hand."""
	def up(w, curl, yaw, pitch):
		return stance(pitch=pitch, yaw=yaw, hand_l=hang("l"),
					  hand_r={"wrist": w, "palm": _env("STOW_PALM", (0.8, 0, -0.6)), "curl": curl, "elbow": _env("STOW_ELBOW", (-0.8, -0.4, 0.4))})
	return {"body": [(0.0, stance(hand_l=hang("l"), hand_r=hang("r"))), (0.05, stance(hand_l=hang("l"), hand_r={"wrist": (-0.27, -0.16, 1.10), "palm": (1, 0, 0), "curl": 0.3, "elbow": (-0.6, 0.4, -0.6)})),
					(0.10, up((-0.24, -0.20, 1.48), 0.3, -10, -2)),
					(0.16, up(BACK_GRIP, 0.1, -18, -5)), (0.21, up(BACK_GRIP, 0.9, -20, -6)),
					(0.27, up((-0.26, -0.06, 1.56), 0.9, -14, -2)), (0.36, up((-0.26, -0.34, 1.40), 0.9, -6, 4)),
					(0.46, stance(pitch=2, yaw=-6, hand_l=hang("l"), hand_r={"wrist": (-0.28, -0.16, 1.18), "palm": (1, 0, 0), "curl": 0.6, "elbow": (-0.6, 0.4, -0.6)})),
					(0.60, stance(hand_l=hang("l"), hand_r=hang("r")))]}


def _mirror(v):
	"""A right hand's direction for the left hand (x flips)."""
	return (-v[0], v[1], v[2])


def _envf(name, default):
	"""The same hook for one number."""
	v = os.environ.get(name)
	return float(v) if v else default


def _env(name, default):
	"""Search hook for hand directions against the wrist check: a 3-tuple from the environment, else the default."""
	v = os.environ.get(name)
	return tuple(float(x) for x in v.split(",")) if v else default


def hold_item():
	"""A torch or a throwable held up in the right hand; upper body only."""
	def make(b):
		return stance(breath=b, hand_l=hang("l", b),
					hand_r={"wrist": (-0.27, -0.34, 1.24 + 0.005 * b), "palm": (1, 0.2, 0.2), "curl": 1.0, "elbow": (-0.6, 0.5, -0.7)})
	return {"body": breathe(make)}


def acrobatic_shot(landing):
	"""The bow shot out of a leap: laid back in the air with the bow out, then down on one knee."""
	if not landing:
		def make(ph):
			return body_key(move=(0, 0.06, 0.02), hips=(-22, -40, 0), spine=(-10, -30, 0), head=(6, 60, 0),
							fl=((0.16, -0.26, 0.40 + 0.03 * ph), 10, 10), fr=((-0.14, 0.16, 0.30 - 0.03 * ph), -20, 40),
							hl=open_hand("l", (0.12, -0.62, 1.40), (-1, 0, 0), (0.9, 0.1, -0.4), curl=1.0),
							hr={"wrist": (0.04, -0.06, 1.44), "palm": (1, 0.2, 0), "curl": 0.8, "thumb": 0.4, "elbow": (-0.25, 1.0, 0.0)})
		return {"body": [(0.0, make(-1)), (0.4, make(1)), (0.8, make(-1))]}
	knee = body_key(move=(0, 0.04, -0.40), hips=(6, -20, 0), spine=(10, -10, 0), head=(-6, 30, 0),
					fl=((0.14, -0.26, 0.10), 8, 0), fr=((-0.15, 0.34, 0.14), -24, 62),
					hl=open_hand("l", (0.26, -0.30, 0.74), curl=0.9), hr=open_hand("r", (-0.28, -0.06, 0.52)))
	return {"body": [(0.0, airborne(0.2, 0.6)), (0.10, knee), (0.35, knee), (0.75, body_key())]}


def idle():
	g = IDLE_GAIN
	return {"body": drift_loop(lambda sh, b, lag: stance(hand_l=drift_hand(hang("l"), sh, b, lag, g), hand_r=drift_hand(hang("r"), sh, b, lag, g)), gain=g)}


def crouched(breath=0.0):
	return {
		"hips": {"move": (0.0, 0.07, -0.33 + 0.004 * breath), "yaw": -6, "pitch": 14},
		"spine": {"pitch": 26 - 1.5 * breath, "yaw": -4},
		"head": {"yaw": 10, "pitch": -30},
		"foot_l": {"at": (0.125, -0.10, 0.09), "yaw": 10},
		"foot_r": {"at": (-0.135, 0.12, 0.115), "yaw": -24, "pitch": 16},
		"hand_l": {"wrist": (0.25, -0.22, 0.60 + 0.004 * breath), "palm": (-1, 0.2, 0), "curl": 0.35, "elbow": (0.6, 0.7, 0.0)},
		"hand_r": {"wrist": (-0.26, -0.16, 0.58 + 0.004 * breath), "palm": (1, 0.2, 0), "curl": 0.35, "elbow": (-0.6, 0.7, 0.0)},
	}


def crouch_idle():
	return {"body": breathe(crouched, 3.6)}


WEAPONS = [OneHand("onehand", stabs=False), Dagger("dagger", reach=0.88), Spear("spear", off=0.36),
		Weapon("twohand", reach=0.92, narrow=0.62, off=-0.17, shift=(0.0, -0.03, 0.0), front=-0.10, stabs=False), Fist()]

CLIPS = {
	# name: (clip, loop, blend seconds)
	"idle": (idle, True, 0.25), "crouch_idle": (crouch_idle, True, 0.25),
	"jump": (jump, False, 0.06), "double_jump": (double_jump, False, 0.06), "fall": (fall, True, 0.2), "land": (land, False, 0.05), "land_hard": (land_hard, False, 0.04),
	"stagger": (stagger, False, 0.06),
	"grapple_shoot": (grapple_shoot, False, 0.05), "grapple_dangle": (grapple_dangle, True, 0.2),
	"bow_idle": (bow_idle, True, 0.2), "bow_draw": (bow_draw, False, 0.12), "bow_aim": (bow_aim, True, 0.1), "bow_shoot": (bow_shoot, False, 0.03),
	"mantle": (mantle, False, 0.08), "sit": (sit, True, 0.25), "swim_idle": ((lambda: swim(0)), True, 0.3),
	"swim_f": ((lambda: swim(1)), True, 0.3), "climb": (climb, True, 0.15), "flail": (flail, True, 0.1),
	"hold_item": (hold_item, True, 0.2), "drop_item": (drop_item, False, 0.06), "harvest_low": (harvest_low, False, 0.08), "harvest_mid": (harvest_mid, False, 0.08), "harvest_high": (harvest_high, False, 0.08),
	"eat_in": (eat_in, False, 0.08), "eat_loop": (eat_loop, True, 0.05), "eat_out": (eat_out, False, 0.08), "use_reach": (use_reach, False, 0.06),
	"craft_loop": (craft_loop, True, 0.15), "bola_spin": (bola_spin, True, 0.15), "weapon_stow": (weapon_stow, False, 0.06), "weapon_draw": (weapon_draw, False, 0.06),
	"pickaxe_slam": (pickaxe_slam, False, 0.08), "hoe_chop": (hoe_chop, False, 0.08), "cultivator_plant": (cultivator_plant, False, 0.1),
	"drown": (drown, True, 0.2), "feed": (feed, True, 0.25), "drink": (drink, False, 0.2),
	"emote_wave": (emote_wave, False, 0.12), "emote_point": (emote_point, False, 0.1), "emote_cheer": (emote_cheer, False, 0.1),
	"emote_thumbs_up": (emote_thumbs_up, False, 0.1), "emote_dance": (emote_dance, True, 0.2),
	"feral_call": (feral_call, False, 0.15), "feral_bash": (feral_bash, False, 0.06),
	"acrobatic_shot_air": ((lambda: acrobatic_shot(False)), True, 0.08), "acrobatic_shot_land": ((lambda: acrobatic_shot(True)), False, 0.05),
	"wingsuit": (wingsuit, True, 0.25),
	"wingsuit_l": ((lambda: wingsuit((-1, 0))), True, 0.25), "wingsuit_r": ((lambda: wingsuit((1, 0))), True, 0.25),
	"wingsuit_f": ((lambda: wingsuit((0, 1))), True, 0.25), "wingsuit_b": ((lambda: wingsuit((0, -1))), True, 0.25),
	"grapple_dangle_l": ((lambda: grapple_dangle((-1, 0))), True, 0.25), "grapple_dangle_r": ((lambda: grapple_dangle((1, 0))), True, 0.25),
	"grapple_dangle_f": ((lambda: grapple_dangle((0, 1))), True, 0.25), "grapple_dangle_b": ((lambda: grapple_dangle((0, -1))), True, 0.25),
}
for _w in WEAPONS:
	CLIPS.update(_w.clips())
