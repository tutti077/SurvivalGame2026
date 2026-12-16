"""Checks every frame of the exported attack clips for a wrist or forearm a person could not hold
(Mark 2026-12-16: "go over the attack animations frame by frame and asses the hand to wrist positioning and orientation
and make sure it works for each frame ... Needs to be PERFECT to pass").

Reads an arm dump (gzip JSON: {"clips": {name: {"frames": [{"frame", "bones": {bone: 4x4 armature-space matrix}}]}}},
the arm, hand, index_01 and pinky_01 bones of both sides) and measures, from the knuckles and the elbow's own hinge:
  flex   + toward the palm, - bent back
  dev    + toward the thumb, - toward the little finger
  turn   + forearm turned palm down (pronation), - palm up (supination), 0 = thumb along the way the elbow bends
The wrist's bend is taken off before the turn is read, and the hinge rides in the upper arm, so a straight arm reads
like a bent one. The limits are create_player_anims.WRIST_MAX; the Blender side checks the rig file the same way
(`create_player_anims.py -- check`).

	python -I Tools/arm_audit/arm_audit.py <dump.json.gz> [clip ...]
"""
import gzip, json, math, sys
import numpy as np

WRIST_MAX = {"flex": 70.0, "ext": 60.0, "radial": 20.0, "ulnar": 35.0, "pron": 85.0, "sup": 85.0}
JUMP = 60.0   # the most a forearm turns between two dumped frames (30 a second): 1800 deg a second, a fast human forearm


def nz(v):
	return v / np.linalg.norm(v)


def pos(m):
	return np.array(m)[:3, 3]


def rot(m):
	return np.array(m)[:3, :3]


def swing(a, b):
	a, b = nz(a), nz(b)
	v = np.cross(a, b)
	s, c = np.linalg.norm(v), float(np.dot(a, b))
	if s < 1e-9:
		return np.eye(3)
	k = v / s
	K = np.array([[0, -k[2], k[1]], [k[2], 0, -k[0]], [-k[1], k[0], 0]])
	th = math.atan2(s, c)
	return np.eye(3) + math.sin(th) * K + (1 - math.cos(th)) * K @ K


def hinge_axes(clips):
	"""The elbow's hinge axis in upper-arm space, from every well-bent frame (it must not wander: the spread is printed)."""
	out = {}
	for sn in "lr":
		acc = []
		for cl in clips.values():
			for fr in cl["frames"]:
				b = fr["bones"]
				u = nz(pos(b[f"forearm_{sn}"]) - pos(b[f"upperarm_{sn}"]))
				f = nz(pos(b[f"hand_{sn}"]) - pos(b[f"forearm_{sn}"]))
				if math.degrees(math.acos(np.clip(np.dot(u, f), -1, 1))) < 50:
					continue
				acc.append(rot(b[f"upperarm_{sn}"]).T @ nz(np.cross(u, f)))
		acc = np.array(acc)
		m = nz(acc.mean(0))
		spread = np.degrees(np.arccos(np.clip(acc @ m, -1, 1))).max()
		print(f"hinge {sn}: {np.round(m, 3)} from {len(acc)} frames, spread {spread:0.1f} deg")
		out[sn] = m
	return out


def arm(b, sn, hinge):
	sh, el, wr = pos(b[f"upperarm_{sn}"]), pos(b[f"forearm_{sn}"]), pos(b[f"hand_{sn}"])
	ix, pk = pos(b[f"index_01_{sn}"]), pos(b[f"pinky_01_{sn}"])
	f, u, h = nz(wr - el), nz(el - sh), nz((ix + pk) / 2 - wr)
	t = ix - pk
	t = nz(t - h * np.dot(t, h))
	pn = nz(np.cross(t, h)) * (1 if sn == "r" else -1)
	x = np.dot(f, h)
	flex = -math.degrees(math.atan2(np.dot(f, pn), x))
	dev = -math.degrees(math.atan2(np.dot(f, t), x))
	fd = nz(np.cross(rot(b[f"upperarm_{sn}"]) @ hinge[sn], f))
	rf = swing(h, f) @ t
	turn = math.degrees(math.atan2(np.dot(np.cross(fd, rf), f), np.dot(fd, rf)))
	turn = -turn if sn == "r" else turn
	elbow = math.degrees(math.acos(np.clip(np.dot(u, f), -1, 1)))
	return dict(flex=flex, dev=dev, turn=turn, elbow=elbow)


def over(m):
	return (max(0, m["flex"] - WRIST_MAX["flex"]) + max(0, -m["flex"] - WRIST_MAX["ext"]) + max(0, m["dev"] - WRIST_MAX["radial"])
			+ max(0, -m["dev"] - WRIST_MAX["ulnar"]) + max(0, m["turn"] - WRIST_MAX["pron"]) + max(0, -m["turn"] - WRIST_MAX["sup"]))


def main():
	d = json.load(gzip.open(sys.argv[1], "rt"))
	only = set(sys.argv[2:])
	hinge = hinge_axes(d["clips"])
	fails = []
	for name, cl in d["clips"].items():
		if only and name not in only:
			continue
		bad, prev, worst, notes = 0, {}, {}, []
		for fr in cl["frames"]:
			for sn in "lr":
				m = arm(fr["bones"], sn, hinge)
				o = over(m)
				if o > 0.5:
					bad += 1
					notes.append(f"{fr['frame']}{sn} fl{m['flex']:.0f} dv{m['dev']:.0f} tn{m['turn']:.0f}")
				if sn in prev:
					j = abs((m["turn"] - prev[sn] + 180) % 360 - 180)
					if j > JUMP:
						bad += 1
						notes.append(f"{fr['frame']}{sn} turn snaps {j:.0f}")
				prev[sn] = m["turn"]
				for k, v in (("flex", m["flex"]), ("ext", -m["flex"]), ("radial", m["dev"]), ("ulnar", -m["dev"]),
							("pron", m["turn"]), ("sup", -m["turn"])):
					worst[(sn, k)] = max(worst.get((sn, k), -999), v)
		ok = bad == 0
		if not ok:
			fails.append(name)
		print(f"{'PASS' if ok else 'FAIL'} {name}: {len(cl['frames'])} frames, {bad} problems; worst "
			+ " ".join(f"{sn}{k} {v:.0f}" for (sn, k), v in sorted(worst.items())))
		for n in notes[:12]:
			print("    " + n)
	print(f"{len(fails)} clips fail: {' '.join(fails) if fails else 'none'}")
	return 1 if fails else 0


if __name__ == "__main__":
	sys.exit(main())
