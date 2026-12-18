"""Checks the elbows of every frame of the exported attack clips (Mark 2026-12-16, after the swing GIFs: "One hand
right attack pattern still has funky elbows, as does the overhead ... can you be more precise in your testing?").
arm_audit.py checks the hand against the forearm; this checks the arm itself, on both sides, frame by frame:

  bend    the elbow's bend (0 = straight). Never past BEND_MAX. From the frame the blade moves fastest (the blow lands)
          to the end, an arm holding the weapon is never more folded than FOLD_AFTER or the clip's own last pose
          + 15 deg, whichever is larger: the shoulder, then the elbow extending, then the wrist; a fist pulled back into
          the chest after a cut fails (a wrapped finish, the blade over the far shoulder, bends ~90-100 deg and passes).
  jut     after the blow, an arm holding the weapon, bent past 60 deg, must not have its elbow more than JUT m ahead of
          the wrist (the chicken wing). The empty hand is free to trail behind its elbow.
  belly   the elbow may not be inside the torso: below the shoulder by more than 10 cm, more than BELLY_IN m inward of the
          shoulder joint (toward the middle; the waist's side sits a few cm inside it) and within BELLY_DEPTH m of the
          shoulders' plane, front or back.
          (An approximation from the arm bones: the dump has no spine bones.)
  flip    the elbow may not roll round the shoulder-wrist line more than FLIP deg between two frames (1/30 s), the
          line's own turn taken out first, while it sits at least FLIP_OFF m off that line on both (a nearly straight
          arm's elbow can roll freely: it barely moves).
  across  the upper arm may not swing further across the front of the chest than ACROSS deg about the shoulder (from
          straight out to the side; 90 = ahead), weighted by how level it is, by more than ACROSS_SLACK (Mark 2026-12-18:
          "can you make it so the joints MUST move in human ways? Cannot break those joints"). Read in the chest bone's
          own axes (+x left, +y up, +z forward), so a turned chest carries the limit round with it.
Facing = the shoulders' line crossed with up. The same rules run inside the Blender build (create_player_anims.py
elbow_check, with the real body mesh for "in the body"); keep the two in step. A clip passes only with no frame over any limit.

	python -I Tools/arm_audit/elbow_audit.py <dump.json.gz> [clip ...]
"""
import gzip, json, math, sys
import numpy as np

BEND_MAX = 135.0
FOLD_AFTER = 100.0
JUT = 0.03
BELLY_IN = 0.04
BELLY_DEPTH = 0.14
FLIP = 50.0
FLIP_OFF = 0.08
ACROSS = 130.0              # create_player_anims.SHOULDER_ACROSS
ACROSS_SLACK = 3.0          # create_player_anims.SHOULDER_ACROSS_SLACK


def nz(v):
	n = np.linalg.norm(v)
	return v / n if n > 1e-9 else np.zeros(3)


def pos(b, n):
	return np.array(b[n])[:3, 3]


def angle(a, b):
	return math.degrees(math.acos(float(np.clip(np.dot(nz(a), nz(b)), -1.0, 1.0))))


def carry(a, b, v):
	"""v turned by the smallest turn that takes direction a onto b."""
	a, b = nz(a), nz(b)
	k = np.cross(a, b)
	sn, c = np.linalg.norm(k), float(np.dot(a, b))
	if sn < 1e-9:
		return v
	k = k / sn
	return v * c + np.cross(k, v) * sn + k * np.dot(k, v) * (1 - c)


def across(b, sh, el, sn):
	"""Degrees the upper arm points past ACROSS across the chest, weighted by how level it is (0 = inside)."""
	if "chest" not in b:
		return 0.0
	u = nz(np.array(b["chest"])[:3, :3].T @ (el - sh))
	lat = -u[0] if sn == "r" else u[0]
	h = math.hypot(lat, u[2])
	if h < 1e-6:
		return 0.0
	az = math.degrees(math.atan2(u[2], lat))
	if az < -150.0:
		az += 360.0
	return max(0.0, az - ACROSS) * h


def arm(b, sn):
	sh, el, wr = pos(b, f"upperarm_{sn}"), pos(b, f"forearm_{sn}"), pos(b, f"hand_{sn}")
	other = pos(b, f"upperarm_{'r' if sn == 'l' else 'l'}")
	out = nz(sh - other)                                    # away from the body's middle, along the shoulders
	fwd = nz(np.cross(nz(pos(b, "upperarm_l") - pos(b, "upperarm_r")), np.array([0.0, 0.0, 1.0])))
	line = nz(wr - sh)
	off = (el - sh) - line * np.dot(el - sh, line)
	return {"bend": angle(el - sh, wr - el), "dir": nz(off), "off": float(np.linalg.norm(off)), "line": line, "jut": float(np.dot(el - wr, fwd)),
			"fwd": float(np.dot(el - sh, fwd)), "up": float(el[2] - sh[2]), "out": float(np.dot(el - sh, out)), "across": across(b, sh, el, sn)}


def held(name):
	"""The arms that hold the weapon: the right, and the left too on a spear or two-hander (the bow rides the left)."""
	if name.startswith(("spear", "twohand")):
		return "lr"
	return "l" if name.startswith("bow") else "r"


def check(name, clip, sides="lr"):
	frames = clip["frames"]
	tips = [pos(f["bones"], "grip_r") + np.array(f["bones"]["grip_r"])[:3, 1] * 0.8 for f in frames]
	speed = [np.linalg.norm(tips[i + 1] - tips[i]) for i in range(len(tips) - 1)] + [0.0]
	peak = int(np.argmax(speed)) if len(frames) > 1 else 0
	if len(frames) > 1:                                      # the blow lands where the tip's fast stretch ends (as the blockout reads it)
		top = speed[peak]
		while peak + 1 < len(speed) - 1 and speed[peak + 1] >= 0.6 * top:
			peak += 1
		peak = min(peak + 1, len(frames) - 1)
	if "_wind_" in name:                                    # a wind-up lands no blow: it ends cocked, the arm bent
		peak = len(frames)
	fails = []
	worst = {}
	for sn in sides:
		arms = [arm(f["bones"], sn) for f in frames]
		limit_after = max(FOLD_AFTER, arms[-1]["bend"] + 15.0)
		for i, (f, a) in enumerate(zip(frames, arms)):
			fr = f["frame"]
			if a["bend"] > BEND_MAX:
				fails.append((fr, sn, f"bend {a['bend']:.0f} past {BEND_MAX:.0f}"))
			if sn in held(name) and i >= peak and a["bend"] > limit_after:
				fails.append((fr, sn, f"folded {a['bend']:.0f} after the blow (limit {limit_after:.0f})"))
			if sn in held(name) and i >= peak and a["bend"] > 60 and a["jut"] > JUT:
				fails.append((fr, sn, f"elbow {a['jut'] * 100:.0f} cm ahead of the wrist"))
			if a["up"] < -0.10 and a["out"] < -BELLY_IN and abs(a["fwd"]) < BELLY_DEPTH:
				fails.append((fr, sn, f"elbow in the body ({a['fwd'] * 100:+.0f} cm front, {-a['out'] * 100:.0f} cm in from the shoulder)"))
			if a["across"] > ACROSS_SLACK:
				fails.append((fr, sn, f"upper arm {a['across']:.0f} deg past the shoulder's reach across the chest"))
			p = arms[i - 1] if i else None
			if p is not None and a["off"] > FLIP_OFF and p["off"] > FLIP_OFF:
				t = angle(a["dir"], carry(p["line"], a["line"], p["dir"]))
				if t > FLIP:
					fails.append((fr, sn, f"elbow flips {t:.0f} deg in a frame"))
			worst[sn] = max(worst.get(sn, 0.0), a["bend"])
	return fails, worst, (frames[peak]["frame"] if peak < len(frames) else None)


def main():
	dump = json.load(gzip.open(sys.argv[1]))
	clips = dump["clips"]
	names = sys.argv[2:] or sorted(clips)
	bad = 0
	for name in names:
		fails, worst, peak = check(name, clips[name])
		verdict = "PASS" if not fails else "FAIL"
		bad += bool(fails)
		land = f"blow lands frame {peak:g}" if peak is not None else "wind-up"
		print(f"[elbow-check] {name}: {verdict}  {land}, most bent l {worst.get('l', 0):.0f} r {worst.get('r', 0):.0f}"
			+ (f", {len(fails)} frame faults" if fails else ""))
		for fr, sn, why in fails[:12]:
			print(f"    frame {fr:g} {sn}: {why}")
		if len(fails) > 12:
			print(f"    ... {len(fails) - 12} more")
	print(f"[elbow-check] {bad} of {len(names)} clips fail")
	return 1 if bad else 0


if __name__ == "__main__":
	sys.exit(main())
