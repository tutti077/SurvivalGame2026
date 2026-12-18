"""The sword arm's solver (create_player_anims.Poser.weapon_hand and the blockout loop around it) run outside Blender,
so a change to its costs can be tried on every quarter frame of every one-handed strike before the PC rebuilds the rig
(Mark 2026-12-16: "can you be more precise in your testing?").

What it leaves out: the body mesh (the real solver also keeps the forearm, fist and elbow out of it), the IK rig's own
settle (the rig follows the solved elbow to 0.0 deg, the hinge check says) and Blender's bezier glide between keys
(here: a straight line and the short way round). So it shows the wrist, the forearm's turn, the elbow's roll and fold as
the solver chooses them; the PC's check stays the judge.

The shoulder, the hand's own axes and the grip's place in the hand come from an arm dump of the same rig
(create_player_anims.py -- armdump), the sword path from Blender/scripts/player_clip_tables.py.

	python3 -I Tools/arm_audit/solve_replica.py <dump.json.gz> [clip or prefix* ...] [--old] [--frames] [--set=k=v]

create_player_anims.STRIKE_TUNE (0.8.3795) is this file's NEW settings plus
	--set=firm_after=0.5 --set=after_lag=-2 --set=give_after=90 --set=give=60 --set=tilt_w=0.5 --set=plane_w=4
	--set=held_l=0.50 --set=aim=8
which on the 0.8.3794 dump keeps all 20 onehand_* and dagger_* clips inside WRIST_MAX on every quarter frame.
Its 0.8.3801 additions (level_w, turn_w_level, held_fade_l, the settle pass) are these flags on top:
	--set=two_pass=1 --set=level_w=15 --set=turn_w_level=30 --set=two_pass_smooth=10 --set=two_pass_tilt_w=8
	--set=held_fade_l=0.3
with which all 20 also pass the blade checks (no jump or snap after the blow, no jiggle, side cuts level at the blow).
Its 0.8.3834 whole-strike smoothing (STRIKE_TUNE smooth) is --smooth on top of those.
Its 0.8.3844 backhand finish (held_l 0.525, settle_hold_l) is --set=held_l=0.525 --set=settle_hold_l=1 on top. Each report line ends with the tip
path's worst kink between quarter frames and the blade's turn per quarter frame up to the frame after the blow. The shim
folder stands in for Blender's mathutils (numpy) and the model script's constants; it is put on the path here only.
"""
import gzip
import json
import math
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(HERE))
sys.path.insert(0, os.path.join(HERE, "shim"))
sys.path.insert(1, os.path.join(REPO, "Blender", "scripts"))

import numpy as np  # noqa: E402
from mathutils import Matrix, Quaternion, Vector  # noqa: E402

import create_player_model as pm  # noqa: E402  (the shim's)
import player_clip_tables as tables  # noqa: E402

UPPER = (pm.ELBOW - pm.SHOULDER).length
SHOULDER_ACROSS = 130.0     # create_player_anims.SHOULDER_ACROSS: the upper arm reaches no further across the chest
SHOULDER_WALL = 200.0       # ... its cost per degree past that (squared), create_player_anims.SHOULDER_WALL
FORE = (pm.WRIST - pm.ELBOW).length
HAND_LENGTH = 0.09
FOLDED = 0.24

# the solver's settings as 0.8.3794 shipped them ("--old"), and the ones under trial
OLD = dict(EASY={"flex": 35.0, "ext": 30.0, "radial": 10.0, "ulnar": 20.0, "pron": 60.0, "sup": 60.0},
		MAX={"flex": 70.0, "ext": 60.0, "radial": 20.0, "ulnar": 35.0, "pron": 85.0, "sup": 85.0},
		aim=0.0, wall=8.0, give=40.0, roll=35.0, roll_w=3.0, turn_step=None, turn_w=0.0, held=0.36, held_from_blow=False)
NEW = dict(OLD, aim=3.0, wall=12.0, roll_w=8.0, turn_step=48.0, turn_w=10.0, held_from_blow=True, seed=True, keep_prev=True, give=60.0, give_after=80.0)
for _a in sys.argv:                                      # --set key=value tries a setting
	if _a.startswith("--set="):
		_k, _v = _a[6:].split("=")
		NEW[_k] = None if _v == "None" else (_v == "True" if _v in ("True", "False") else float(_v))
SMOOTH = dict(smooth_passes=10, smooth_rounds=3, smooth_mid=6, smooth_after=4, smooth_post=30, smooth_post_from=0.5,
			smooth_k=0.5, smooth_h=0.25, smooth_give=15.0, smooth_tilt_w=8.0, smooth_edge=3.0, smooth_wrist=0.3, level_tol=6.0,
			level_feather=1.5)
if "--smooth" in sys.argv:                               # create_player_anims.STRIKE_TUNE smooth (0.8.3834)
	for _k, _v in SMOOTH.items():
		NEW.setdefault(_k, _v)
	NEW["smooth"] = True
CHECK_MAX = dict(OLD["MAX"])


def nz(v):
	return v.normalized()


class Rig:
	"""What the solver reads off the rig, taken from a dump of it."""

	def __init__(self, dump):
		self.clips = dump["clips"]
		f0 = next(iter(self.clips.values()))["frames"][0]["bones"]
		m = lambda b: Matrix(f0[b])
		hand, grip = m("hand_r"), m("grip_r")
		self.in_hand = hand.inverted() @ grip
		inv = hand.inverted()
		ix, pk = inv @ m("index_01_r").translation, inv @ m("pinky_01_r").translation
		h = ((ix + pk) * 0.5).normalized()
		t = ix - pk
		t = (t - h * t.dot(h)).normalized()
		p = t.cross(h).normalized()
		self.hand_axes = (h, t, p)
		spread = 0.0
		for cl in self.clips.values():
			for fr in cl["frames"][::7]:
				b = fr["bones"]
				ih = Matrix(b["hand_r"]).inverted() @ Matrix(b["grip_r"])
				spread = max(spread, float(np.abs(ih.m - self.in_hand.m).max()))
		self.spread = spread

	def chest(self, clip, frame):
		"""The chest's turn at a (fractional) frame: +x the body's left, +y up, +z forward (armature space)."""
		fr = self.clips[clip]["frames"]
		i = max(0, min(len(fr) - 1, int(math.floor(frame)) - 1))
		j = min(len(fr) - 1, i + 1)
		x = frame - math.floor(frame)
		a, b = Matrix(fr[i]["bones"]["chest"]).to_quaternion(), Matrix(fr[j]["bones"]["chest"]).to_quaternion()
		return a.slerp(b, x).to_matrix()

	def shoulder(self, clip, frame):
		fr = self.clips[clip]["frames"]
		i = max(0, min(len(fr) - 1, int(math.floor(frame)) - 1))
		j = min(len(fr) - 1, i + 1)
		x = frame - math.floor(frame)
		a, b = Matrix(fr[i]["bones"]["upperarm_r"]).translation, Matrix(fr[j]["bones"]["upperarm_r"]).translation
		return a.lerp(b, x)


def shoulder_across(chest, sh, elbow, sn="r"):
	"""How far the upper arm points past a person's reach across the chest, in degrees (0 = inside), weighted by how
	level the arm is (create_player_anims.shoulder_across)."""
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


def across_reach(chest, sh, wrist, sn="r", tol=2.0):
	"""A wrist the shoulder can reach without the upper arm passing SHOULDER_ACROSS: carried straight out in front of the
	chest (2 cm steps, 40 cm at most) until some elbow on its ring is inside (create_player_anims.across_reach)."""
	fwd = chest.col[2].normalized()
	w = wrist.copy()
	for _ in range(21):
		c, u, v, rad, _w = elbow_ring(sh, w)
		if min(shoulder_across(chest, sh, c + (u * math.cos(a) + v * math.sin(a)) * rad, sn)
				for a in (math.radians(i * 10) for i in range(36))) <= tol:
			return w
		w = w + fwd * 0.02
	return w


def wrist_angles(axes, R, w, elbow, out):
	h_l, t_l, p_l = axes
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
	return flex, dev, -turn


def wrist_over(a, lim):
	flex, dev, turn = a
	return (max(0.0, flex - lim["flex"]) + max(0.0, -flex - lim["ext"]) + max(0.0, dev - lim["radial"])
			+ max(0.0, -dev - lim["ulnar"]) + max(0.0, turn - lim["pron"]) + max(0.0, -turn - lim["sup"]))


def wrist_cost(S, flex, dev, turn):
	val = (0.15 * flex) ** 2 + (0.15 * (dev + 10.0)) ** 2 + (0.05 * turn) ** 2
	for v, pos_k, neg_k in ((flex, "flex", "ext"), (dev, "radial", "ulnar"), (turn, "pron", "sup")):
		k = pos_k if v >= 0 else neg_k
		a = abs(v)
		val += (0.5 * max(0.0, a - S["EASY"][k])) ** 2 + (S["wall"] * max(0.0, a - (S["MAX"][k] - S["aim"]))) ** 2
	return val


def elbow_ring(sh, wrist):
	line = wrist - sh
	dist = min(line.length, UPPER + FORE - 0.002)
	axis = line.normalized()
	x = (UPPER * UPPER - FORE * FORE + dist * dist) / (2 * dist)
	rad = math.sqrt(max(1e-8, UPPER * UPPER - x * x))
	u = axis.orthogonal().normalized()
	return sh + axis * x, u, axis.cross(u), rad, sh + axis * dist


class Solver:
	def __init__(self, rig, S):
		self.rig, self.S = rig, S
		self.prev = None

	def weapon_hand(self, sh, now, grip, blade, edge=None, hint=None, edge_weight=0.5, hint_point=None, hint_weight=0.6,
					give=None, plane=None, cands=0, level=False):
		S, axes = self.S, self.rig.hand_axes
		s = -1.0
		blade0 = Vector(blade).normalized()
		grip = Vector(grip)
		hint = Vector(hint if hint is not None else (0.5 * s, 0.6, -0.6)).normalized()
		if hint_point is not None:
			line = (grip - sh).normalized()
			off = Vector(hint_point) - sh
			off = off - line * off.dot(line)
			if off.length > 1e-4:
				hint = off.normalized()
		wish0 = None
		if edge is not None:
			wish0 = Vector(edge)
			wish0 = (wish0 - blade0 * wish0.dot(blade0)).normalized()
		e1 = blade0.orthogonal().normalized()
		e2 = blade0.cross(e1)
		a1, a2 = e1.copy(), e2.copy()
		local_inv = self.rig.in_hand.inverted()
		prev = None if cands else self.prev
		roll_from = None
		if prev is not None and 0 < now - prev[3] <= 3:
			roll_from = (prev[1], prev[2], S["roll"] * (now - prev[3]), prev[4], now - prev[3])
		reach = UPPER + FORE - 0.004
		limit = math.radians(S["give"] if give is None else give)
		chest = self.rig.chest(self.rig.cur, now) if getattr(self.rig, "cur", None) and not S.get("no_shoulder") else None
		if chest is not None and not S.get("no_reach"):
			grip = across_reach(chest, sh, grip)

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
			if line.length > reach:
				m.translation = sh + line.normalized() * reach
			elif 1e-6 < line.length < FOLDED:
				m.translation = sh + line.normalized() * FOLDED
			return e, m, bl, q

		def cost(theta, phi, bx=0.0, by=0.0, ring=None):
			e, m, bl, q = hand_for(theta, bx, by)
			c, u, v, rad, w = ring or elbow_ring(sh, m.translation)
			out = u * math.cos(phi) + v * math.sin(phi)
			elbow = c + out * rad
			ang = wrist_angles(axes, m.to_3x3(), w, elbow, out)
			val = wrist_cost(S, *ang) + (hint_weight * math.degrees(out.angle(hint))) ** 2
			if chest is not None:
				val += (SHOULDER_WALL * shoulder_across(chest, sh, elbow)) ** 2
			if wish0 is not None:
				ea = math.degrees(e.angle(q @ wish0))
				if S.get("both_edges"):
					ea = min(ea, 180.0 - ea)                 # a two-edged blade cuts with either edge
				val += (S.get("edge_scale", 1.0) * edge_weight * ea) ** 2
			tilt = math.degrees(bl.angle(blade0)) if (bx or by) else 0.0
			val += S.get("tilt_w", 1.0) * tilt * tilt
			if plane is not None and (bx or by):
				lift = math.degrees(math.asin(max(-1.0, min(1.0, bl.dot(plane)))))
				val += S.get("plane_w", 0.0) * lift * lift   # the blade may lag in its swing, not rise out of it
			if level and S.get("level_w"):
				rise = math.degrees(math.asin(max(-1.0, min(1.0, bl.z)))) - math.degrees(math.asin(max(-1.0, min(1.0, blade0.z))))
				val += (S["level_w"] * rise) ** 2               # a side cut's blade stays as level as drawn through the blow
			if prev is not None and S.get("blade_w") and len(prev) > 6 and 0 < now - prev[3] <= 3:
				# the blade turns from one frame to the next no further than the drawn blade does (plus a little):
				# no sudden turn after the blow, no back-and-forth in the recovery, an ease onto the guard
				jump = math.degrees(bl.angle(prev[5])) - math.degrees(blade0.angle(prev[6])) - S.get("blade_slack", 6.0) * (now - prev[3])
				if jump > 0.0:
					val += (S["blade_w"] * jump) ** 2
			if prev is not None:
				val += (0.45 * math.degrees(e.angle(prev[0]))) ** 2 + (0.45 * math.degrees(out.angle(prev[1]))) ** 2
			if roll_from is not None:
				was = roll_from[1].rotation_difference((w - sh).normalized()) @ roll_from[0]
				jump = math.degrees(out.angle(was)) - roll_from[2]
				if jump > 0.0:
					val += (S["roll_w"] * jump) ** 2
				if S["turn_step"] is not None:
					step = abs((ang[2] - roll_from[3] + 180.0) % 360.0 - 180.0) - S["turn_step"] * roll_from[4]
					if step > 0.0:
						tw = S.get("turn_w_level", S["turn_w"]) if level else S["turn_w"]
						val += (tw * step) ** 2                # the level pull may not buy its level with a sudden forearm turn
			return val, e, m, elbow, out, ang, w, tilt

		def descend(r, x):
			for step in (8.0, 4.0, 2.0, 1.0):
				moved = True
				while moved:
					moved = False
					for i in range(4):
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
			"""The last frame's hand and elbow, put in this frame's terms: a start for the walk downhill next to the grid's."""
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
			_, u, v, _, _ = elbow_ring(sh, hand_for(theta, bx, by)[1].translation)
			phi = math.atan2(prev[1].dot(v), prev[1].dot(u))
			return [theta, phi, bx, by]

		def search():
			best = None
			for ti in range(36):
				theta = math.radians(ti * 10)
				ring = elbow_ring(sh, hand_for(theta)[1].translation)
				for pi in range(36):
					r = cost(theta, math.radians(pi * 10), ring=ring)
					if best is None or r[0] < best[0][0]:
						best = (r, [theta, math.radians(pi * 10), 0.0, 0.0])
			r, x = descend(*best)
			if S.get("seed"):
				x0 = from_last()
				if x0 is not None:
					r2, x2 = descend(cost(*x0), x0)
					if r2[0] < r[0]:
						r, x = r2, x2
			return r

		def pack(r):
			val, e, m, elbow, out, ang, w, tilt = r
			bl = (m.to_3x3() @ self.rig.in_hand.to_3x3().col[1]).normalized()
			return dict(m=m, elbow=elbow, out=out, ang=ang, w=w, tilt=tilt, sh=sh, blade=bl, asked=blade0, edge=e, unary=val,
						line=(w - sh).normalized(), now=now)

		if cands:
			# every way round the forearm can turn (one best per band of turn), each walked downhill on its own: the path
			# through the clip is chosen afterwards, all frames at once, so a roll the cut needs can start frames early
			band = S.get("band", 20.0)
			bests = {}
			for ti in range(36):
				theta = math.radians(ti * 10)
				ring = elbow_ring(sh, hand_for(theta)[1].translation)
				for pi in range(36):
					r = cost(theta, math.radians(pi * 10), ring=ring)
					k = int(math.floor(r[5][2] / band))
					if S.get("side_band"):
						ln = (r[6] - sh).normalized()
						ref = Vector((0.0, 0.0, 1.0))
						ref = (ref - ln * ref.dot(ln)).normalized()
						side = math.degrees(math.atan2(r[4].dot(ln.cross(ref)), r[4].dot(ref)))
						k = (k, int(math.floor(side / S["side_band"])))
					if k not in bests or r[0] < bests[k][0][0]:
						bests[k] = (r, [theta, math.radians(pi * 10), 0.0, 0.0])
			top = sorted(bests.values(), key=lambda b: b[0][0])[:int(cands)]
			out_list = []
			for r, x in top:
				r, x = descend(r, x)
				if all(abs(r[5][2] - o["ang"][2]) > 3.0 or o["out"].angle(r[4]) > math.radians(10) for o in out_list):
					out_list.append(pack(r))
			return out_list

		_, e, m, elbow, out, ang, w, tilt = search()
		bl = m.to_3x3() @ self.rig.in_hand.to_3x3().col[1]
		self.prev = (e, out, (w - sh).normalized(), now, ang[2], bl.normalized(), blade0)
		return dict(m=m, elbow=elbow, out=out, ang=ang, w=w, tilt=tilt, sh=sh, blade=bl.normalized(), asked=blade0, edge=e)


def hermite(keys, t):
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


def blow_time(grips, blades, last):
	"""The frame whose next thirtieth carries the blade tip furthest (the elbow check's 'blow lands frame')."""
	tips = [hermite(grips, (f - 1) / pm.FPS) + hermite(blades, (f - 1) / pm.FPS).normalized() * 0.8 for f in range(1, last + 1)]
	sp = [(tips[i + 1] - tips[i]).length for i in range(len(tips) - 1)]
	i = max(range(len(sp)), key=lambda i: sp[i])
	if not NEW.get("blow_end", True):
		return 1 + i + (1 if NEW.get("blow_end", True) else 0)
	peak = sp[i]
	while i + 1 < len(sp) and sp[i + 1] >= 0.6 * peak:      # the blow lands where the fast stretch ends
		i += 1
	return 1 + i + (1 if NEW.get("blow_end", True) else 0)


def block(rig, name, S):
	"""The sword hand of one clip, as the blockout solves it (the frames it keys), then every quarter frame between."""
	keys, _, _ = tables.CLIPS[name]
	rig.cur = name
	clip = keys()
	path = clip.get("sword") or []
	if not path or clip.get("off") is not None or clip.get("side", "r") != "r":
		return None
	solver = Solver(rig, S)
	grips = [(t, Vector(g)) for t, g, _, _ in path]
	blades = [(t, Vector(b).normalized()) for t, _, b, _ in path]
	elbow_pts = [(t, Vector(o["elbow_at"])) for t, _, _, o in path if "elbow_at" in o]
	keyed_edges = [(t, Vector(o["edge"]).normalized()) for t, _, _, o in path if "edge" in o] if clip.get("edge_keys") else []
	first, last = 1, 1 + int(round(path[-1][0] * pm.FPS))
	last = min(last, len(rig.clips[name]["frames"]))
	d0, d1 = clip.get("dense", (9e9, -9e9))
	led = None
	after_blow = d1 > 0 and name.split("_")[0] in ("onehand", "dagger")
	blow = blow_time(grips, blades, last) if after_blow else None
	floor_from = ((blow - 2) / pm.FPS) if (S["held_from_blow"] and blow) else d1
	if S.get("held_l") and name.startswith("onehand_") and name.endswith("_l"):
		S = dict(S, held=S["held_l"], held_fade=S.get("held_fade_l"))                      # the backhand's arm stays long to the end (Mark: a straight-arm finish)
	steps = []
	for frame in range(first, last + 1):
		steps.append(float(frame))
		if frame < last and d0 - 1e-6 <= (frame - 1) / pm.FPS <= d1 + 1e-6:
			steps += [frame + 0.25, frame + 0.5, frame + 0.75]
	solved = []
	layers = []
	for frame in steps:
		t = (frame - 1) / pm.FPS
		whole = int(frame)
		sh = rig.shoulder(name, frame)
		if not (d0 - 1e-6 <= t <= d1 + 1e-6) and (whole - first) % 3 and frame != last and not (after_blow and t > d1):
			far = (hermite(grips, t) - sh).length > 0.86 * (UPPER + FORE)
			if not far:
				continue
		row = max((r for r in path if r[0] <= t + 1e-6), key=lambda r: r[0])
		nxt = min((r for r in path if r[0] >= t - 1e-6), key=lambda r: r[0], default=path[-1])
		opts = nxt[3] if abs(nxt[0] - t) < abs(row[0] - t) else row[3]
		exact = opts.get("edge") if min(abs(nxt[0] - t), abs(row[0] - t)) < 0.5 / pm.FPS else None
		firm = 0.5
		if clip.get("cut") and d0 - 1e-6 <= t <= d1 + 1e-6:
			h = 0.5 / pm.FPS
			going = (hermite(grips, t + h) + hermite(blades, t + h).normalized() * 0.6) - (hermite(grips, t - h) + hermite(blades, t - h).normalized() * 0.6)
			if going.length > 0.004:
				exact, firm = going, 2.0
				led = going.copy()
		elif clip.get("cut") and led is not None and t <= clip.get("edge_until", path[-2][0]) + 1e-6:
			exact, firm = led, 2.0
		if len(keyed_edges) > 1 and keyed_edges[0][0] - 1e-6 <= t <= keyed_edges[-1][0] + 1e-6:
			bl = hermite(blades, t).normalized()
			ke = hermite(keyed_edges, t)
			ke = ke - bl * ke.dot(bl)
			if ke.length > 1e-4:
				exact, firm = ke.normalized(), clip["edge_keys"]
		pt = hermite(elbow_pts, t) if len(elbow_pts) > 1 and elbow_pts[0][0] - 1e-6 <= t <= elbow_pts[-1][0] + 1e-6 else None
		hw = clip.get("elbow_weight", 0.6) if pt is not None else 0.6
		give = None
		if blow and S.get("give_after") is not None and t > (blow - 1) / pm.FPS + S.get("after_lag", 0.5) / pm.FPS:
			give = S["give_after"]                          # past the blow the blade may lie further off the drawn path
			if exact is not None and firm > S.get("firm_after", firm):
				firm = S["firm_after"]
		plane = None
		if S.get("plane_w"):
			h = 0.5 / pm.FPS
			b0 = hermite(blades, t).normalized()
			dv = hermite(blades, t + h).normalized() - hermite(blades, t - h).normalized()
			if dv.length > 0.02:
				n = b0.cross(dv)
				plane = n.normalized() if n.length > 1e-4 else None
			elif clip.get("cut") and led is not None:
				n = b0.cross(led)
				plane = n.normalized() if n.length > 1e-4 else None
		args = (hermite(blades, t), exact, opts.get("elbow"), firm, pt, hw)
		lv = bool(blow and name.startswith("onehand_") and name[-2:] in ("_l", "_r")
				  and (blow - S.get("level_from", 2.0)) / pm.FPS - 1e-6 <= t <= blow / pm.FPS + 1e-6)
		if S.get("dp"):
			cs = solver.weapon_hand(sh, frame, hermite(grips, t), *args, give=give, plane=plane, cands=S["dp"])
			if after_blow and t > floor_from + 1e-6:
				wr = min(cs, key=lambda c: c["unary"])["m"].translation
				if 1e-6 < (wr - sh).length < S["held"] - 0.004:
					push = (wr - sh).normalized() * (S["held"] - (wr - sh).length)
					cs = solver.weapon_hand(sh, frame, hermite(grips, t) + push, *args, give=give, plane=plane, cands=S["dp"])
			for c in cs:
				c["frame"] = frame
			layers.append(cs)
			continue
		before = solver.prev
		r = solver.weapon_hand(sh, frame, hermite(grips, t), *args, give=give, plane=plane, level=lv)
		if after_blow and t > floor_from + 1e-6:
			wr = r["m"].translation
			if 1e-6 < (wr - sh).length < held_at(S, blow, last, t) - 0.004:
				push = (wr - sh).normalized() * (held_at(S, blow, last, t) - (wr - sh).length)
				if S.get("keep_prev"):
					solver.prev = before                   # the second solve of a frame turns on from the last frame, not the first try
				r = solver.weapon_hand(sh, frame, hermite(grips, t) + push, *args, give=give, plane=plane, level=lv)
		r["frame"] = frame
		r["args"] = args
		solved.append(r)
	if S.get("dp"):
		solved = viterbi(layers, S)
	if blow and S.get("smooth_after"):
		smooth_after_blow(solved, blow, S)
	if blow and S.get("two_pass") and not S.get("dp"):
		settle_after_blow(rig, name, solved, blow, S, Solver(rig, S))
	if blow and S.get("smooth") and not S.get("dp"):
		S_h = dict(S, held=S["held_l"], held_fade=S.get("held_fade_l")) if (S.get("held_l") and name.startswith("onehand_") and name.endswith("_l")) else S
		smooth_strike(rig, solved, blow, last, S, S_h, blades,
					side_cut=bool(name.startswith("onehand_") and name[-2:] in ("_l", "_r")))
	return dict(solved=solved, blow=blow, last=last)


def smooth_strike(rig, keys, blow, last, S, S_h, blades, side_cut=False):
	"""create_player_anims.smooth_strike outside Blender (Mark 2026-12-17: "Check how bumpy it is and perfect it so it's nice
	and smooth"): every key's hand (place and turn) and elbow side smoothed over time, the arm solved again holding that hand
	(smooth_rounds times), and a last smoothing that steps back wherever it would take the wrist past the limits. The arm
	stays held long from the frame before the blow, a side cut's blade near the drawn height at the blow."""
	g = rig.in_hand.to_3x3()
	fr = [k["frame"] for k in keys]
	SH = [k["sh"] for k in keys]

	def read():
		return ([k["m"].translation.copy() for k in keys], [k["m"].to_quaternion() for k in keys], [k["out"].copy() for k in keys])

	def level(Q, lo=0):
		if not side_cut or not S.get("level_w"):
			return
		fe, tol = S["level_feather"], S["level_tol"]
		for i in range(len(Q)):
			f = fr[lo + i]
			if f < blow - fe or f > blow + fe:
				continue
			wgt = 1.0 - abs(f - blow) / fe
			bl = (Q[i].to_matrix() @ g).col[1].normalized()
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
		for i in range(len(P)):
			f = fr[lo + i]
			if f <= blow - 1 + 1e-6:
				continue
			d = P[i] - SH[lo + i]
			h = held_at(S_h, blow, last, (f - 1) / pm.FPS)
			if 1e-6 < d.length < h - 0.004:
				P[i] = SH[lo + i] + d.normalized() * h

	def passes(P, Q, O, n, lo=0, fix=None):
		f_ = fr[lo:lo + len(P)]
		k, h0 = S["smooth_k"], S["smooth_h"]
		for _ in range(int(n)):
			P2, Q2, O2 = P[:], Q[:], O[:]
			for i in range(1, len(P) - 1):
				a, b = f_[i] - f_[i - 1], f_[i + 1] - f_[i]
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
		lo = min((i for i, f in enumerate(fr) if f >= blow + S["smooth_post_from"] - 1e-6), default=None)
		if lo is None or len(fr) - lo < 3 or not S["smooth_post"]:
			return
		p, q, o = P[lo:], Q[lo:], O[lo:]
		passes(p, q, o, S["smooth_post"], lo)
		P[lo:], Q[lo:], O[lo:] = p, q, o

	def write(P, Q, O):
		for i in range(len(keys)):
			m = Q[i].to_matrix().to_4x4()
			m.translation = P[i]
			keys[i] = dict(keys[i], m=m, out=O[i])

	P, Q, O = read()
	passes(P, Q, O, S["smooth_passes"])
	post(P, Q, O)
	write(P, Q, O)
	for rnd in range(int(S["smooth_rounds"])):
		if rnd:
			P, Q, O = read()
			passes(P, Q, O, S["smooth_mid"])
			post(P, Q, O)
			write(P, Q, O)
		solver = Solver(rig, dict(S, give=S["smooth_give"], tilt_w=S["smooth_tilt_w"], plane_w=0.0, blade_w=0.0))
		for i, k in enumerate(keys):
			mq = k["m"].to_3x3() @ g
			grip = (k["m"] @ rig.in_hand).translation
			_, _, hint, _, pt, hw = k["args"]
			t = (k["frame"] - 1) / pm.FPS
			lv = side_cut and (blow - S.get("level_from", 2.0)) / pm.FPS - 1e-6 <= t <= blow / pm.FPS + 1e-6
			r = solver.weapon_hand(k["sh"], k["frame"], grip, mq.col[1].normalized(), mq.col[2].normalized(), hint,
								   S["smooth_edge"], pt, hw, level=lv)
			r["frame"], r["args"], r["asked"] = k["frame"], k["args"], k.get("asked")
			keys[i] = r
	P, Q, O = read()
	ref = (P[:], Q[:], O[:])

	def step_back(P, Q, O):
		for i in range(len(P)):
			m = Q[i].to_matrix().to_4x4()
			m.translation = P[i]
			c, u, v, rad, w = elbow_ring(SH[i], P[i])
			ax = (w - SH[i]).normalized()
			o = O[i] - ax * O[i].dot(ax)
			o = o.normalized() if o.length > 1e-6 else u
			if wrist_over(wrist_angles(rig.hand_axes, m.to_3x3(), w, c + o * rad, o), CHECK_MAX) > 0.0:
				w_ = S["smooth_wrist"]
				P[i] = P[i].lerp(ref[0][i], w_)
				Q[i] = Q[i].slerp(ref[1][i], w_)
				O[i] = O[i].lerp(ref[2][i], w_).normalized()

	passes(P, Q, O, S["smooth_after"], fix=step_back)
	write(P, Q, O)


def held_at(S, blow, last, t):
	"""The arm's held length floor at time t: S["held"], eased off over the end of the recovery when S["held_fade"] (the
	fraction of the way from the blow to the last frame where the arm starts to give back to the guard's bend)."""
	h = S["held"]
	f0 = S.get("held_fade")
	if f0 is None or not blow:
		return h
	a, b = (blow - 1) / pm.FPS, (last - 1) / pm.FPS
	start = a + (b - a) * f0
	if t <= start or b <= start:
		return h
	x = min(1.0, (t - start) / (b - start))
	return h * (1.0 - x * x * (3.0 - 2.0 * x))


def _frame_q(b, e):
	return Matrix((b.cross(e), b, e)).transposed().to_quaternion()


def ease_out(x):
	return math.sin(x * math.pi * 0.5)


def settle_after_blow(rig, name, solved, blow, S, solver):
	"""Second pass over the follow-through and recovery (Mark 2026-12-17: the backhand "snaps in the last few ms, like the
	sword just randomly rotates ... The sword also seriously jiggles at the end"). The first pass's blade, from the frame
	after the blow to the end, is smoothed (a frame that flips or rocks is pulled onto its neighbours' line) and retimed to
	ease out onto the guard (fast as it leaves the follow-through, slowing to a stop on the last frame); then each of those
	frames is solved again with that blade and edge as the drawn ones, held close."""
	idx = [i for i, k in enumerate(solved) if k["frame"] >= blow + 1 - 1e-6]
	last = solved[-1]["frame"]
	if len(idx) < 4:
		return
	g = rig.in_hand.to_3x3()
	qs = []
	for i in idx:
		g3 = solved[i]["m"].to_3x3() @ g
		qs.append(_frame_q(g3.col[1].normalized(), g3.col[2].normalized()))
	for _ in range(int(S.get("two_pass_smooth", 4))):
		qs = [qs[0]] + [qs[j].slerp(qs[j - 1].slerp(qs[j + 1], 0.5), 0.5) for j in range(1, len(qs) - 1)] + [qs[-1]]
	frames = [solved[i]["frame"] for i in idx]
	# arc length (degrees of turn) along the smoothed keys, then the same path walked on an ease-out clock
	cum = [0.0]
	for j in range(1, len(qs)):
		d = abs(float(np.dot(qs[j - 1].q, qs[j].q)))
		cum.append(cum[-1] + 2.0 * math.degrees(math.acos(min(1.0, d))))
	total = cum[-1]
	span = frames[-1] - frames[0]
	# the backhand's follow-through keeps the first pass's own timing up to the held frame (the blade along the arm there),
	# and only the way back to on guard is walked on the eased clock (create_player_anims STRIKE_TUNE settle_hold_l)
	j0, f0, c0 = 0, frames[0], 0.0
	if S.get("settle_hold_l") and name.startswith("onehand_") and name.endswith("_l"):
		hold_f = 1.0 + tables.CLIPS[name][0]().get("edge_until", 0.0) * pm.FPS
		j0 = max([jj for jj, f in enumerate(frames) if f <= hold_f + 1e-6] or [0])
		f0, c0 = frames[j0], cum[j0]
	targets = []
	for j, f in enumerate(frames):
		if j <= j0 and j0 > 0:
			targets.append(qs[j])
			continue
		x = (f - f0) / (frames[-1] - f0) if frames[-1] > f0 else 1.0
		if j0 > 0:                                       # from the held frame on: the same ease-out onto the guard
			want = c0 + ease_out(x) * (total - c0)
		else:
			lin = cum[j] / total if total > 1e-6 else 1.0
			ez = (1.0 - (1.0 - x) ** S["ease_p"]) if S.get("ease_p") else ease_out(x)
			want = (ez * S.get("ease_mix", 1.0) + lin * (1.0 - S.get("ease_mix", 1.0))) * total
		k = max(0, min(len(cum) - 2, max(jj for jj in range(len(cum)) if cum[jj] <= want + 1e-9) if want > 0 else 0))
		seg = cum[k + 1] - cum[k]
		u = (want - cum[k]) / seg if seg > 1e-9 else 0.0
		targets.append(qs[k].slerp(qs[k + 1], max(0.0, min(1.0, u))))
	prev_i = idx[0] - 1
	solver.prev = None
	if prev_i >= 0:
		p = solved[prev_i]
		g3 = p["m"].to_3x3() @ g
		solver.prev = (p["edge"], p["out"], p["line"] if "line" in p else (p["w"] - p["sh"]).normalized(), p["frame"],
					   p["ang"][2], g3.col[1].normalized(), p["asked"])
	S2 = dict(S, give=S.get("two_pass_give", 12.0), tilt_w=S.get("two_pass_tilt_w", 2.0), plane_w=0.0, blade_w=0.0)
	solver.S = S2
	for j, i in enumerate(idx):
		k = solved[i]
		q = targets[j]
		mq = q.to_matrix()
		bl, ed = mq.col[1].normalized(), mq.col[2].normalized()
		grip = (k["m"] @ rig.in_hand).translation
		_, _, hint, _, pt, hw = k["args"]
		before = solver.prev
		r = solver.weapon_hand(k["sh"], k["frame"], grip, bl, ed, hint, S.get("two_pass_edge", 1.5), pt, hw)
		wr = r["m"].translation
		if 1e-6 < (wr - k["sh"]).length < held_at(S, blow, last, (k["frame"] - 1) / pm.FPS) - 0.004:
			solver.prev = before                           # the arm stays as long as the first pass held it
			push = (wr - k["sh"]).normalized() * (held_at(S, blow, last, (k["frame"] - 1) / pm.FPS) - (wr - k["sh"]).length)
			r = solver.weapon_hand(k["sh"], k["frame"], grip + push, bl, ed, hint, S.get("two_pass_edge", 1.5), pt, hw)
		r["frame"] = k["frame"]
		r["args"] = k["args"]
		r["asked"] = k["asked"]
		solved[i] = r


def smooth_after_blow(solved, blow, S):
	"""From the frame after the blow to the end, the hand's turn is eased: each pass moves every key's rotation halfway
	toward the middle of its neighbours (the last key stays: the guard it settles on). A solve that flips the blade for a
	frame or rocks it back and forth is pulled onto the line its neighbours draw; the hand's place and the elbow's side stay."""
	keys = [k for k in solved if k["frame"] >= blow + 1 - 1e-6]
	if len(keys) < 3:
		return
	for _ in range(int(S["smooth_after"])):
		qs = [k["m"].to_quaternion() for k in keys]
		for i in range(1, len(keys) - 1):
			mid = qs[i - 1].slerp(qs[i + 1], 0.5)
			q = qs[i].slerp(mid, S.get("smooth_k", 0.5))
			m = q.to_matrix().to_4x4()
			m.translation = keys[i]["m"].translation
			keys[i]["m"] = m


def link(a, b, S):
	"""What it costs to go from one frame's arm to the next's: the edge and the elbow's side keep on (0.45/deg), the
	elbow swings round its line no faster than `roll` a frame, the forearm turns no faster than `turn_step` a frame."""
	dt = b["frame"] - a["frame"]
	val = (0.45 * math.degrees(b["edge"].angle(a["edge"]))) ** 2 + (0.45 * math.degrees(b["out"].angle(a["out"]))) ** 2
	if 0 < dt <= 3:
		was = a["line"].rotation_difference(b["line"]) @ a["out"]
		jump = math.degrees(b["out"].angle(was)) - S["roll"] * dt
		if jump > 0.0:
			val += (S["roll_w"] * jump) ** 2
		if S["turn_step"] is not None:
			step = abs((b["ang"][2] - a["ang"][2] + 180.0) % 360.0 - 180.0) - S["turn_step"] * dt
			if step > 0.0:
				val += (S["turn_w"] * step) ** 2
	return val


def viterbi(layers, S):
	"""The cheapest path through every frame's candidates: each frame's own cost plus the links between frames."""
	tot = [c["unary"] for c in layers[0]]
	back = [[None] * len(layers[0])]
	for i in range(1, len(layers)):
		row, br = [], []
		for c in layers[i]:
			j = min(range(len(layers[i - 1])), key=lambda j: tot[j] + link(layers[i - 1][j], c, S))
			row.append(tot[j] + link(layers[i - 1][j], c, S) + c["unary"])
			br.append(j)
		tot = row
		back.append(br)
	j = min(range(len(tot)), key=lambda j: tot[j])
	path = []
	for i in range(len(layers) - 1, -1, -1):
		path.append(layers[i][j])
		j = back[i][j]
	return path[::-1]


def sample(rig, name, res):
	"""Every quarter frame: between solved keys, the hand glides in a straight line and turns the short way round, and the
	elbow's side glides with it (as the IK control and the pole do between Blender's keys)."""
	keys = res["solved"]
	out = []
	for f in range(1, res["last"] + 1):
		for q in ((0.0, 0.25, 0.5, 0.75) if f < res["last"] else (0.0,)):
			at = f + q
			k1 = max((k for k in keys if k["frame"] <= at + 1e-9), key=lambda k: k["frame"])
			k2 = min((k for k in keys if k["frame"] >= at - 1e-9), key=lambda k: k["frame"], default=k1)
			sh = rig.shoulder(name, at)
			if k2["frame"] - k1["frame"] < 1e-9:
				m, o = k1["m"], k1["out"]
			else:
				x = (at - k1["frame"]) / (k2["frame"] - k1["frame"])
				qq = k1["m"].to_quaternion().slerp(k2["m"].to_quaternion(), x)
				m = qq.to_matrix().to_4x4()
				m.translation = k1["m"].translation.lerp(k2["m"].translation, x)
				o = k1["out"].lerp(k2["out"], x)
			c, u, v, rad, w = elbow_ring(sh, m.translation)
			axis = (w - sh).normalized()
			o = (o - axis * o.dot(axis))
			o = o.normalized() if o.length > 1e-6 else u
			elbow = c + o * rad
			ang = wrist_angles(rig.hand_axes, m.to_3x3(), w, elbow, o)
			bend = math.degrees((elbow - sh).angle(w - elbow))
			off = (elbow - sh) - axis * (elbow - sh).dot(axis)
			key = next((k for k in keys if abs(k["frame"] - at) < 1e-9), None)
			g3 = m.to_3x3() @ rig.in_hand.to_3x3()
			out.append(dict(across=shoulder_across(rig.chest(name, at), sh, elbow), at=at, ang=ang, bend=bend, off=off.length, dir=off.normalized() if off.length > 1e-6 else off,
							line=axis, tilt=key["tilt"] if key else None, key=key, blade=g3.col[1].normalized(),
							edge=g3.col[2].normalized()))
	return out


BLADE_STEP_AFTER = 20.0     # from a frame after the blow on, the blade turns (or rolls about itself) no more than this a frame
BLADE_SETTLE = 6.0          # ... and over the clip's last 3 frames no more than this: it eases onto the guard, no snap
BLADE_SWAY = 3.0            # a frame's turn counts toward a back-and-forth (a jiggle) from this many degrees
BLADE_LEVEL = 10.0          # a side cut's blade within this of level at the blow and the frame before it


def blade_rot(b0, e0, b1, e1):
	"""(turn of the blade's line, roll about the blade, rotation vector of the whole turn) from one frame to the next."""
	turn = math.degrees(b0.angle(b1))
	q = b0.rotation_difference(b1)
	roll = math.degrees((q @ e0).angle(e1))
	r0 = Matrix((b0.cross(e0), b0, e0)).transposed()
	r1 = Matrix((b1.cross(e1), b1, e1)).transposed()
	d = (r1 @ r0.transposed()).to_quaternion()
	if d.w < 0:
		d = -d
	ax = Vector((d.x, d.y, d.z))
	ang = 2.0 * math.degrees(math.atan2(ax.length, d.w))
	return turn, roll, (ax.normalized() * ang if ax.length > 1e-9 else Vector((0.0, 0.0, 0.0)))


def blade_faults(name, blow, whole):
	"""What Mark sees on the blade (2026-12-17: "The backhand attack snaps in the last few ms, like the sword just randomly
	rotates. The sword isn't all the way horizontal for the right to left attack ... The sword also seriously jiggles at the
	end"): a jump after the blow, a snap at the end, a back-and-forth after the blow, a side cut's blade tipped at contact."""
	out, sways, last_w = [], 0, None
	n = len(whole)
	for i in range(1, n):
		f = int(round(whole[i]["at"]))
		turn, roll, w = blade_rot(whole[i - 1]["blade"], whole[i - 1]["edge"], whole[i]["blade"], whole[i]["edge"])
		if blow and f > blow + 1:
			lim = BLADE_SETTLE if i >= n - 3 else BLADE_STEP_AFTER
			k0, k1 = whole[i - 1].get("key"), whole[i]["key"] if whole[i].get("key") else None
			if i < n - 3 and k0 and k1 and k0.get("asked") is not None and k1.get("asked") is not None:
				# a follow-through drawn as a fast turn may turn that fast (and a little more); only a turn the drawing
				# doesn't ask for is a jump
				lim = max(lim, math.degrees(k0["asked"].angle(k1["asked"])) + 8.0)
			if turn > lim + 0.5 or roll > lim + 0.5:
				out.append(f"f{f} blade {'snaps' if i >= n - 3 else 'jumps'} turn {turn:.0f} roll {roll:.0f}")
			if w.length > BLADE_SWAY:
				if last_w is not None and w.dot(last_w) < 0:
					sways += 1
				last_w = w
	if sways > 1:
		out.append(f"blade sways back and forth {sways} times after the blow")
	side = name.endswith(("_l", "_r")) and name.startswith(("onehand_",))
	if blow and side:
		for s in whole:
			f = int(round(s["at"]))
			if blow - 1 <= f <= blow:
				el = math.degrees(math.asin(max(-1.0, min(1.0, s["blade"].z))))
				if abs(el) > BLADE_LEVEL:
					out.append(f"f{f} blade tipped {el:.0f} off level")
	return out


def report(name, res, samples, show_frames=False):
	bad, jump, worst = 0, (0.0, None), {}
	prev = None
	for s in samples:
		o = wrist_over(s["ang"], CHECK_MAX)
		if o > 0.5:
			bad += 1
		flex, dev, turn = s["ang"]
		for k, v in (("flex", flex), ("ext", -flex), ("radial", dev), ("ulnar", -dev), ("pron", turn), ("sup", -turn)):
			if v > worst.get(k, (-999, 0))[0]:
				worst[k] = (v, s["at"])
		if prev is not None:
			st = abs((turn - prev + 180.0) % 360.0 - 180.0)
			if st > jump[0]:
				jump = (st, s["at"])
		prev = turn
	whole = [s for s in samples if abs(s["at"] - round(s["at"])) < 1e-9]
	faults = []
	blow = res["blow"]
	for i, s in enumerate(whole):
		f = int(round(s["at"]))
		if s["bend"] > 135:
			faults.append(f"f{f} bend {s['bend']:.0f}")
		if s["across"] > 3.0:
			faults.append(f"f{f} shoulder {s['across']:.0f} past its reach across the chest")
		if blow and f >= blow and s["bend"] > max(100.0, whole[-1]["bend"] + 15):
			faults.append(f"f{f} folded {s['bend']:.0f}")
		if i and s["off"] > 0.08 and whole[i - 1]["off"] > 0.08:
			p = whole[i - 1]
			t = math.degrees(s["dir"].angle(p["line"].rotation_difference(s["line"]) @ p["dir"]))
			if t > 50:
				faults.append(f"f{f} flips {t:.0f}")
	keyed = [s for s in samples if s["key"] is not None]
	near = [s["tilt"] for s in keyed if blow and blow - 2.5 <= s["at"] <= blow]
	late = [s["tilt"] for s in keyed if blow and s["at"] > blow]
	faults_t = f"blade off the drawn path: by the blow {max(near):.0f}, after {max(late):.0f}" if near and late else ""
	bfaults = blade_faults(name, blow, whole)
	faults += bfaults
	sm = tip_path(res, samples)
	if sm:
		faults_t += f" | tip path turns {sm[0]:.0f} deg at most between quarter frames (f{sm[1]:g}), blade turn {sm[2]}"
	ok = bad == 0 and jump[0] <= 15.0 and not faults
	over = " ".join(f"{k} {v:.0f}@{a:g}" for k, (v, a) in worst.items() if v > CHECK_MAX[k] + 0.5)
	print(f"{'PASS' if ok else 'FAIL'} {name}: wrist {bad}/{len(samples)} past, turn step {jump[0]:.0f}@{jump[1]}, "
		f"most bent {max(s['bend'] for s in samples):.0f}, blow f{blow}; {over} {'; '.join(faults[:8])} | {faults_t}")
	if show_frames:
		for s in samples:
			fl, dv, tn = s["ang"]
			tl = (f" tilt {s['tilt']:.0f} blade {s['key']['blade'].to_tuple(2)} asked {s['key']['asked'].to_tuple(2)} grip"
				f" {(s['key']['m'] @ Vector((0, 0, 0))).to_tuple(2)}") if s["key"] is not None else ""
			el = math.degrees(math.asin(max(-1.0, min(1.0, s["blade"].z))))
			print(f"   {s['at']:6.2f} fl{fl:5.0f} dv{dv:5.0f} tn{tn:5.0f} bend{s['bend']:5.0f} off{s['off'] * 100:4.0f}cm elev{el:4.0f}{tl}")
	return ok


def tip_path(res, samples, blade=0.71):
	"""The red slash the game draws is the blade tip's path from the first quarter frame to the frame after the blow: the most
	it turns between two quarter frames (a kink Mark sees as a bump), and the blade's own turn per quarter frame."""
	if not res["blow"]:
		return None
	keys = res["solved"]
	win = [s for s in samples if s["at"] <= res["blow"] + 1 + 1e-9]
	tips = []
	for s in win:
		k1 = max((k for k in keys if k["frame"] <= s["at"] + 1e-9), key=lambda k: k["frame"])
		k2 = min((k for k in keys if k["frame"] >= s["at"] - 1e-9), key=lambda k: k["frame"], default=k1)
		x = 0.0 if k2["frame"] - k1["frame"] < 1e-9 else (s["at"] - k1["frame"]) / (k2["frame"] - k1["frame"])
		tips.append(k1["m"].translation.lerp(k2["m"].translation, x) + s["blade"] * blade)
	st = [tips[i + 1] - tips[i] for i in range(len(tips) - 1)]
	kinks = [(math.degrees(st[i].angle(st[i + 1])), win[i + 1]["at"]) for i in range(len(st) - 1)
			 if st[i].length > 1e-5 and st[i + 1].length > 1e-5]
	if not kinks:
		return None
	worst = max(kinks)
	turns = " ".join(f"{math.degrees(win[i]['blade'].angle(win[i + 1]['blade'])):.0f}" for i in range(len(win) - 1))
	return worst[0], worst[1], turns


def main():
	args = [a for a in sys.argv[1:] if not a.startswith("--")]
	flags = {a for a in sys.argv[1:] if a.startswith("--")}
	dump = json.load(gzip.open(args[0], "rt"))
	rig = Rig(dump)
	print(f"grip in hand spread over the dump {rig.spread:.2e}")
	S = OLD if "--old" in flags else NEW
	asked = args[1:] or ["onehand_*", "dagger_*"]
	names = [n for n in tables.CLIPS if n in rig.clips and any(n == a or (a.endswith("*") and n.startswith(a[:-1])) for a in asked)]
	global _RIG, _S
	_RIG, _S = rig, S
	import multiprocessing
	with multiprocessing.Pool(min(4, max(1, len(names)))) as pool:
		results = pool.map(_one, names)
	fails = 0
	for n, res in zip(names, results):
		if res is None:
			continue
		fails += not report(n, res, sample(rig, n, res), "--frames" in flags)
	print(f"{fails} fail")


_RIG = _S = None


def _one(n):
	return block(_RIG, n, _S)


if __name__ == "__main__":
	main()
