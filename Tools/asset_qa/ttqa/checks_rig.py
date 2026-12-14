"""Rig, deformation and animation checks. They take plain arrays, so the Blender side only has to sample poses.

  weights(mesh, c)                      skin weights on the rest mesh
  deformation(mesh, c, poses)           poses: [{"name": str, "verts": (N,3)}] - the mesh in stress poses / clip frames
  clip(c, clip)                         clip: {"name", "fps", "bones": [names], "pos": (frames, bones, 3) world positions,
                                               "root": index or None, "feet": [indices], "loop": bool, "height": metres}
"""
import numpy as np
from .checks_geometry import topology, _ray_hits


def weights(mesh, c):
	p = c.profile
	W = mesh.weights
	if W is None:
		if p.get("rigged", False):
			c.add("rig.none", "fail", "This kind of asset must be skinned but the mesh has no weights", area="rig")
		return
	tot = W.sum(1)
	infl = (W > 1e-4).sum(1)
	unw = tot < 1e-6
	c.m("bones", len(mesh.bone_names)); c.m("unweighted_vertices", int(unw.sum()))
	c.m("max_influences", int(infl.max()) if len(infl) else 0)
	c.m("vertices_not_normalised", int((np.abs(tot - 1) > 0.01).sum() - unw.sum()))
	c.m("weak_weights_under_1pct", int(((W > 0) & (W < 0.01)).sum()))
	idle = [mesh.bone_names[i] for i in np.nonzero(W.max(0) < 1e-4)[0]]
	c.m("deform_bones_with_no_weights", idle)
	c.vertex_scores["unweighted"] = unw.astype(float)
	if unw.any():
		c.add("rig.unweighted", "fail", "Vertices with no bone weight (they stay behind when the model moves)", int(unw.sum()), 0,
			  area="rig", fix="Weight them to the nearest bone (auto-fix: safe).")
	mi = p.get("max_influences", 4)
	if len(infl) and infl.max() > mi:
		c.vertex_scores["too_many_influences"] = np.clip((infl - mi) / 4.0, 0, 1)
		c.add("rig.influences", "fail", "Vertices pulled by more bones than the engine keeps", int((infl > mi).sum()),
			  "<= %d bones per vertex" % mi, area="rig", fix="Limit total + normalise (auto-fix: low risk, re-run the stress test after).",
			  look_risk="low")
	if c.metrics["vertices_not_normalised"] > 0:
		c.add("rig.normalise", "warn", "Weights that do not add up to 1", c.metrics["vertices_not_normalised"], 0, area="rig",
			  fix="Normalise all (auto-fix: safe).")
	c.limit("rig.bones", len(mesh.bone_names), "bones_max", "More deform bones than the budget", "rig", over="warn",
			fix="Remove helper bones from the deform set.")
	if idle:
		c.add("rig.idle_bones", "info", "Deform bones that move no vertex", len(idle), area="rig",
			  fix="Mark them non-deforming if that is intended.")


def deformation(mesh, c, poses):
	"""Compare each pose to the rest mesh: collapsing, stretching, volume loss and new clipping."""
	p = c.profile
	if not poses:
		return
	tp = topology(mesh)
	T, good = tp["T"], ~tp["degen"]
	rest = mesh.verts
	a0 = tp["area"]
	wid, nw = tp["wid"], tp["nw"]
	el, eh = tp["link_lo"], tp["link_hi"]
	first = np.zeros(nw, int); first[wid] = np.arange(len(wid))          # one file vertex per welded place

	def pierces(V):
		if len(T) > 4000:
			return None
		wp = V[first]
		Pg = V[T][good]; WTg = tp["WT"][good]
		h = _ray_hits(wp[el], wp[eh] - wp[el], Pg, seg=True)
		se, st = np.nonzero(h)
		share = (WTg[st] == el[se][:, None]).any(1) | (WTg[st] == eh[se][:, None]).any(1)
		return int((~share).sum())

	def volume(V):
		P = V[T] - V.mean(0)
		return float(np.einsum("ij,ij->i", P[:, 0], np.cross(P[:, 1], P[:, 2])).sum() / 6)

	base_pierce = pierces(rest)
	v0 = volume(rest)
	rows = []
	worst = np.zeros(len(rest))
	for pose in poses:
		V = np.asarray(pose["verts"], float)
		P = V[T]
		a1 = np.linalg.norm(np.cross(P[:, 1] - P[:, 0], P[:, 2] - P[:, 0]), axis=1) / 2
		r = a1[good] / np.maximum(a0[good], 1e-20)
		w = a0[good]
		collapse = float(w[r < p.get("collapse_ratio", 0.5)].sum() / w.sum())
		stretch = float(w[r > p.get("stretch_ratio", 2.0)].sum() / w.sum())
		score = np.clip(np.abs(np.log2(np.maximum(r, 1e-6))) / 1.5, 0, 1)
		vs = np.zeros(len(rest))
		for k in range(3):
			np.maximum.at(vs, T[good][:, k], score)
		worst = np.maximum(worst, vs)
		c.vertex_scores["deform:" + pose["name"]] = vs
		pc = pierces(V)
		rows.append(dict(pose=pose["name"], collapsed_area=round(collapse, 4), stretched_area=round(stretch, 4),
						 volume_ratio=round(volume(V) / v0, 4) if abs(v0) > 1e-12 else None,
						 new_clipping=None if pc is None else max(0, pc - (base_pierce or 0))))
	c.vertex_scores["deform_worst"] = worst
	c.m("stress_poses", rows)
	bad_c = [r for r in rows if r["collapsed_area"] > p.get("collapse_area_max", 0.01)]
	bad_s = [r for r in rows if r["stretched_area"] > p.get("stretch_area_max", 0.02)]
	bad_v = [r for r in rows if r["volume_ratio"] is not None and r["volume_ratio"] < p.get("volume_ratio_min", 0.85)]
	bad_k = [r for r in rows if r["new_clipping"]]
	if bad_c:
		w_ = max(bad_c, key=lambda r: r["collapsed_area"])
		c.add("def.collapse", "warn", "Surface collapses when bent (joint pinching)",
			  "%d poses, worst '%s' %.1f%% of the surface" % (len(bad_c), w_["pose"], w_["collapsed_area"] * 100),
			  "<= %.0f%%" % (p.get("collapse_area_max", 0.01) * 100), area="deformation",
			  fix="Add a supporting edge loop at the joint and re-balance the weights across it.", look_risk="low")
	if bad_s:
		w_ = max(bad_s, key=lambda r: r["stretched_area"])
		c.add("def.stretch", "warn", "Surface stretches thin when bent",
			  "%d poses, worst '%s' %.1f%%" % (len(bad_s), w_["pose"], w_["stretched_area"] * 100),
			  "<= %.0f%%" % (p.get("stretch_area_max", 0.02) * 100), area="deformation",
			  fix="Widen the weight falloff on the outside of the joint.", look_risk="low")
	if bad_v:
		w_ = min(bad_v, key=lambda r: r["volume_ratio"])
		c.add("def.volume", "warn", "The model loses volume in a pose (candy-wrapper twist or collapsed joint)",
			  "'%s' keeps %.0f%%" % (w_["pose"], w_["volume_ratio"] * 100), ">= %.0f%%" % (p.get("volume_ratio_min", 0.85) * 100),
			  area="deformation", fix="Twist bones / corrective weights at that joint.", look_risk="low")
	if bad_k:
		w_ = max(bad_k, key=lambda r: r["new_clipping"])
		c.add("def.clipping", "warn", "The mesh passes through itself in a pose", "%d poses, worst '%s'" % (len(bad_k), w_["pose"]),
			  0, area="deformation", detect="heuristic",
			  fix="Look at the render of that pose: some clipping (armpit, groin) is normal and hidden.", look_risk="low")


def clip(c, cl):
	"""Jitter, loop continuity and foot sliding for one animation clip."""
	p = c.profile
	pos = np.asarray(cl["pos"], float)
	F, B = pos.shape[:2]
	H = float(cl.get("height") or 1.8)
	fps = float(cl.get("fps") or 30)
	row = dict(clip=cl["name"], frames=int(F), fps=fps)
	root = cl.get("root")
	local = pos - pos[:, [root]] if root is not None else pos
	if F >= 5:
		acc = pos[2:] - 2 * pos[1:-1] + pos[:-2]
		mag = np.linalg.norm(acc, axis=2)
		floor = 0.002 * H
		dot = np.einsum("fbk,fbk->fb", acc[1:], acc[:-1])
		zig = (dot < -0.5 * mag[1:] * mag[:-1]) & (mag[1:] > floor) & (mag[:-1] > floor)
		share = zig.mean(0)
		worst = int(share.argmax())
		row["jitter_worst_bone"] = cl["bones"][worst]; row["jitter_share"] = round(float(share[worst]), 3)
		if share[worst] > p.get("jitter_share_max", 0.15):
			c.add("anim.jitter", "warn", "Clip '%s': bone '%s' shakes back and forth frame to frame" % (cl["name"], cl["bones"][worst]),
				  "%.0f%% of frames" % (share[worst] * 100), "<= %.0f%%" % (p.get("jitter_share_max", 0.15) * 100),
				  detect="heuristic", area="animation", fix="Smooth that bone's curves (or it is mocap noise: filter it).", look_risk="low")
	if cl.get("loop") and F >= 3:
		step = np.linalg.norm(local[1:] - local[:-1], axis=2).max(1)
		gap = float(np.linalg.norm(local[-1] - local[0], axis=1).max())
		vel = float(np.linalg.norm((local[-1] - local[-2]) - (local[1] - local[0]), axis=1).max())
		row["loop_pose_gap_m"] = round(gap, 4); row["loop_velocity_jump_m"] = round(vel, 4)
		typical = float(np.median(step))
		if gap > max(2.5 * typical, 0.005 * H):
			c.add("anim.loop_pose", "fail", "Clip '%s' does not loop: the last frame is not where the first begins" % cl["name"],
				  "%.1f cm jump" % (gap * 100), "<= %.1f cm (one normal frame of movement)" % (max(2.5 * typical, 0.005 * H) * 100),
				  area="animation", fix="Match the end pose to the start pose.", look_risk="low")
		elif vel > max(1.5 * typical, 0.01 * H):
			c.add("anim.loop_speed", "warn", "Clip '%s' hitches at the loop point (speed changes abruptly)" % cl["name"],
				  "%.1f cm/frame change" % (vel * 100), area="animation", detect="heuristic",
				  fix="Match the curve slopes at the first and last key.", look_risk="low")
	feet = cl.get("feet") or []
	if feet and F >= 4:
		travel = float(np.linalg.norm(pos[-1, root] - pos[0, root])) if root is not None else 0.0
		in_place = travel < 0.05 * H
		worst_slide = 0.0; cvs = []
		for fi in feet:
			z = pos[:, fi, 2]
			v = pos[1:, fi] - pos[:-1, fi]
			down = (z[1:] < z.min() + 0.03 * H) & (np.abs(v[:, 2]) < 0.004 * H)
			if down.sum() < 2:
				continue
			hv = v[down][:, :2]
			if in_place:
				sp = np.linalg.norm(hv, axis=1)
				if sp.mean() > 1e-4:
					cvs.append(float(np.linalg.norm(hv - hv.mean(0), axis=1).mean() / sp.mean()))
			else:
				worst_slide = max(worst_slide, float(np.linalg.norm(hv, axis=1).mean()) * fps)
		if in_place and cvs:
			row["foot_speed_unevenness"] = round(max(cvs), 3)
			if max(cvs) > p.get("foot_unevenness_max", 0.35):
				c.add("anim.foot_slide", "warn", "Clip '%s': planted feet do not move at a steady speed (they will slide on the ground)" % cl["name"],
					  "%.0f%% uneven" % (max(cvs) * 100), "<= %.0f%%" % (p.get("foot_unevenness_max", 0.35) * 100),
					  detect="heuristic", area="animation", fix="Make the planted foot travel linearly between contact and lift-off.",
					  look_risk="low")
		elif not in_place:
			row["foot_slide_m_per_s"] = round(worst_slide, 3)
			if worst_slide > p.get("foot_slide_max", 0.15):
				c.add("anim.foot_slide", "warn", "Clip '%s': feet slide while planted" % cl["name"], "%.2f m/s" % worst_slide,
					  "<= %.2f m/s" % p.get("foot_slide_max", 0.15), detect="heuristic", area="animation",
					  fix="Pin the foot during contact (IK) or fix the root speed.", look_risk="low")
	c.metrics.setdefault("clips", []).append(row)
