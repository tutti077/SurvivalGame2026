"""Geometry and topology checks. Everything here is exact unless the finding says "heuristic"."""
import numpy as np

HEAVY_TRI_CAP = 6000       # ray tests (hidden faces, intersections) are skipped above this many triangles


def _unit(v):
	return v / np.maximum(np.linalg.norm(v, axis=-1, keepdims=True), 1e-20)


def topology(mesh):
	"""Welded edge / component tables shared by the checks (cached on the mesh)."""
	if "topo" in mesh._c:
		return mesh._c["topo"]
	wid, nw = mesh.welded()
	T, tf, _ = mesh.tris()
	P = mesh.verts[T] if len(T) else np.zeros((0, 3, 3))
	cr = np.cross(P[:, 1] - P[:, 0], P[:, 2] - P[:, 0])
	area = np.linalg.norm(cr, axis=1) / 2
	nrm = _unit(cr)
	WT = wid[T] if len(T) else np.zeros((0, 3), int)
	degen = (area < 1e-10) | (WT[:, 0] == WT[:, 1]) | (WT[:, 1] == WT[:, 2]) | (WT[:, 0] == WT[:, 2])

	# double-sided cards: two faces on the same corners facing opposite ways (feathers, cloth, leaves). They are a
	# legitimate way to make a thin sheet visible from both sides, so they are kept out of the open / shared-edge counts.
	seen = {}
	card = np.zeros(len(mesh.faces), bool)
	for fi, f in enumerate(mesh.faces):
		seen.setdefault(tuple(sorted(wid[f].tolist())), []).append(fi)
	for fl in seen.values():
		if len(fl) == 2:
			card[fl] = True
	ea, eb, ef = [], [], []
	for fi, f in enumerate(mesh.faces):
		w = wid[f]
		if len(np.unique(w)) < 3:
			continue
		ea.append(w); eb.append(np.roll(w, -1)); ef.append(np.full(len(w), fi))
	if ea:
		a = np.concatenate(ea); b = np.concatenate(eb); f_of = np.concatenate(ef)
		keep = a != b
		a, b, f_of = a[keep], b[keep], f_of[keep]
	else:
		a = b = f_of = np.zeros(0, int)
	M = max(nw, 1)
	all_key = np.unique(np.minimum(a, b).astype(np.int64) * M + np.maximum(a, b))
	link_lo, link_hi = (all_key // M).astype(int), (all_key % M).astype(int)          # every edge, for connectivity
	solid = ~card[f_of] if len(f_of) else np.zeros(0, bool)
	a, b, f_of = a[solid], b[solid], f_of[solid]
	lo, hi = np.minimum(a, b), np.maximum(a, b)
	key = lo.astype(np.int64) * M + hi
	ukey, inv, cnt = np.unique(key, return_inverse=True, return_counts=True)
	inv = np.asarray(inv).reshape(-1)
	balance = np.bincount(inv, weights=np.where(a < b, 1.0, -1.0), minlength=len(ukey))
	ulo, uhi = (ukey // M).astype(int), (ukey % M).astype(int)

	# connected parts: label propagation over the welded edges
	lab = np.arange(nw)
	for _ in range(10000):
		m = np.minimum(lab[link_lo], lab[link_hi])
		new = lab.copy()
		np.minimum.at(new, link_lo, m); np.minimum.at(new, link_hi, m)
		new = new[new]
		if np.array_equal(new, lab):
			break
		lab = new
	t = dict(wid=wid, nw=nw, T=T, tf=tf, P=P, area=area, nrm=nrm, WT=WT, degen=degen, edge_lo=ulo, edge_hi=uhi,
			 edge_count=cnt, edge_balance=balance, edge_of_loop=inv, loop_face=f_of, vert_part=lab, card_faces=card,
			 link_lo=link_lo, link_hi=link_hi)
	mesh._c["topo"] = t
	return t


def _ray_hits(orig, dirs, P, seg=False, eps=1e-7):
	"""Moller-Trumbore, every ray against every triangle. Returns bool (rays, tris).
	seg=False: rays from orig along dirs, hits at t > eps.   seg=True: segments orig -> orig + dirs, strict interior hits."""
	e1 = P[:, 1] - P[:, 0]; e2 = P[:, 2] - P[:, 0]
	out = np.zeros((len(orig), len(P)), bool)
	step = max(1, int(1.5e6 // max(len(P), 1)))
	for s in range(0, len(orig), step):
		o = orig[s:s + step]; d = dirs[s:s + step]
		h = np.cross(d[:, None, :], e2[None])
		a = np.einsum("tk,stk->st", e1, h)
		ok = np.abs(a) > 1e-14
		f = 1.0 / np.where(ok, a, 1.0)
		sv = o[:, None, :] - P[None, :, 0]
		u = f * np.einsum("stk,stk->st", sv, h)
		q = np.cross(sv, e1[None])
		v = f * np.einsum("sk,stk->st", d, q)
		t = f * np.einsum("tk,stk->st", e2, q)
		if seg:
			hit = ok & (u > 1e-6) & (v > 1e-6) & (u + v < 1 - 1e-6) & (t > 1e-6) & (t < 1 - 1e-6)
		else:
			hit = ok & (u >= 0) & (v >= 0) & (u + v <= 1) & (t > eps)
		out[s:s + step] = hit
	return out


def check(mesh, c):
	p = c.profile
	tp = topology(mesh)
	T, P, area, nrm, WT, degen = tp["T"], tp["P"], tp["area"], tp["nrm"], tp["WT"], tp["degen"]
	n_tri = len(T)
	sides = np.array([len(f) for f in mesh.faces]) if mesh.faces else np.zeros(0, int)
	lo, hi = mesh.bounds()
	size = hi - lo
	c.m("triangles", n_tri)
	c.m("faces", len(mesh.faces))
	c.m("vertices_file", len(mesh.verts))
	c.m("vertices_welded", tp["nw"])
	c.m("size_m", [round(float(s), 4) for s in size])
	c.m("surface_area_m2", float(area.sum()))
	if n_tri == 0:
		c.add("geo.empty", "fail", "The mesh has no faces", area="geometry")
		return

	# ---- n-gons (real topology only; a soup file is all triangles and the house rules judge its panels)
	ngons = int((sides > 4).sum())
	c.m("ngons", ngons); c.m("quads", int((sides == 4).sum())); c.m("tri_faces", int((sides == 3).sum()))
	if ngons:
		c.add("geo.ngons", "warn", "Faces with more than four sides", ngons, 0,
			  fix="Cut each into four-sided faces (grid cap). The engine triangulates n-gons unpredictably.",
			  look_risk="low")

	# ---- coincident vertices
	doubles = len(mesh.verts) - tp["nw"]
	used = np.zeros(len(mesh.verts), bool); used[np.unique(T)] = True
	loose = int((~used).sum())
	c.m("coincident_vertices", int(doubles)); c.m("loose_vertices", loose)
	if mesh.topology == "real" and doubles > 0:
		c.add("geo.doubles", "warn", "Vertices sitting on top of each other (not merged)", int(doubles), 0,
			  fix="Merge by distance (auto-fix: safe).")
	if loose:
		c.add("geo.loose_verts", "warn", "Vertices that belong to no face", loose, 0, fix="Delete loose (auto-fix: safe).")

	# ---- degenerate faces and slivers
	nd = int(degen.sum())
	c.m("degenerate_tris", nd)
	if nd:
		c.add("geo.degenerate", "fail", "Zero-area triangles", nd, 0,
			  fix="Dissolve degenerate (auto-fix: safe). They break normals and physics hull building.")
	e = np.stack([np.linalg.norm(P[:, 1] - P[:, 0], axis=1), np.linalg.norm(P[:, 2] - P[:, 1], axis=1),
				  np.linalg.norm(P[:, 0] - P[:, 2], axis=1)], 1)
	ang_min = np.degrees(np.arcsin(np.clip(2 * area / np.maximum(np.sort(e, 1)[:, 1] * np.sort(e, 1)[:, 2], 1e-20), 0, 1)))
	slivers = int(((ang_min < 3.0) & ~degen).sum())
	c.m("sliver_tris", slivers)
	c.limit("geo.slivers", slivers, "sliver_tris_max", "Needle-thin triangles (sharpest angle under 3 degrees)", "geometry",
			fix="Rebuild the strip with fewer, wider faces. Slivers shade as streaks and waste triangles.",
			look_risk="low", over="warn")

	c.m("double_sided_card_faces", int(tp["card_faces"].sum()))
	# ---- open edges, edges shared by 3+ faces, inconsistent winding
	cnt, bal = tp["edge_count"], tp["edge_balance"]
	boundary = int((cnt == 1).sum()); multi = int((cnt > 2).sum())
	flipped_edges = int(((cnt == 2) & (bal != 0)).sum())
	c.m("open_edges", boundary); c.m("edges_with_3plus_faces", multi); c.m("winding_conflict_edges", flipped_edges)
	if multi:
		c.add("geo.nonmanifold", "fail", "Edges shared by three or more faces", multi, 0,
			  fix="Separate the fins or remove the faces inside. Usually an internal wall.", look_risk="low")
	if boundary and p.get("closed", True):
		c.add("geo.open", "warn", "Open edges on a shape that should be closed (holes or missing caps)", boundary, 0,
			  fix="Cap the opening with a grid of four-sided faces. Back-face culling shows these as see-through gaps.",
			  look_risk="low")
	if flipped_edges:
		c.add("geo.winding", "fail", "Neighbouring faces that face opposite ways", flipped_edges, 0,
			  fix="Recalculate normals outward (auto-fix: safe). Flipped faces are invisible in-engine.")

	# ---- parts: inside-out, tiny
	part = tp["vert_part"][WT[:, 0]]
	ids, pidx = np.unique(part, return_inverse=True)
	pidx = np.asarray(pidx).reshape(-1)
	centre = (lo + hi) / 2
	Q = P - centre
	vol = np.bincount(pidx, weights=np.einsum("ij,ij->i", Q[:, 0], np.cross(Q[:, 1], Q[:, 2])) / 6, minlength=len(ids))
	ptris = np.bincount(pidx, minlength=len(ids))
	ev = tp["vert_part"][tp["edge_lo"]]
	open_per = np.zeros(len(ids), int)
	if boundary:
		oi = np.searchsorted(ids, ev[cnt == 1])
		open_per = np.bincount(oi, minlength=len(ids))
	closed_part = open_per == 0
	# a closed part with negative volume is inside out. Paper-thin parts are left out: their volume is too close to
	# zero for its sign to mean anything.
	parea = np.bincount(pidx, weights=area, minlength=len(ids))
	solid_part = np.abs(vol) > 0.004 * np.maximum(parea, 1e-20) ** 1.5
	inside_out = int((closed_part & solid_part & (vol < 0)).sum())
	c.m("parts", int(len(ids))); c.m("closed_parts", int(closed_part.sum())); c.m("inside_out_parts", inside_out)
	if closed_part.all():
		c.m("volume_m3", float(vol.sum()))
	if inside_out:
		c.add("geo.inside_out", "fail", "Closed parts that are inside out", inside_out, 0,
			  fix="Flip those parts (auto-fix: safe). In-engine they render as holes.")
	tiny = int((ptris <= 2).sum())
	c.m("stray_parts_1_2_tris", tiny)
	if tiny and len(ids) > 1:
		c.add("geo.stray", "warn", "Stray parts of one or two triangles", tiny, 0, detect="heuristic",
			  fix="Delete if leftover, or keep if they are deliberate cards.", look_risk="low")

	# ---- flat interior vertices (geometry that adds no shape)
	nw = tp["nw"]
	nsum = np.zeros((nw, 3)); ncount = np.zeros(nw)
	good = ~degen
	for k in range(3):
		np.add.at(nsum, WT[good, k], nrm[good]); np.add.at(ncount, WT[good, k], 1)
	on_border = np.zeros(nw, bool)
	bad_e = cnt != 2
	on_border[tp["edge_lo"][bad_e]] = True; on_border[tp["edge_hi"][bad_e]] = True
	flat = (ncount > 0) & ~on_border & (np.linalg.norm(nsum, axis=1) / np.maximum(ncount, 1) > 0.99995)
	c.m("flat_interior_vertices", int(flat.sum()))
	c.m("flat_interior_vertex_share", float(flat.sum() / max(nw, 1)))

	# ---- corners that stick out on their own (house rule 5)
	ang = np.zeros(nw)
	for k in range(3):
		u = P[:, (k + 1) % 3] - P[:, k]; v = P[:, (k + 2) % 3] - P[:, k]
		a = np.arccos(np.clip(np.einsum("ij,ij->i", _unit(u), _unit(v)), -1, 1))
		np.add.at(ang, WT[good, k], a[good])
	sharp = np.degrees(2 * np.pi - ang)
	nb_sum = np.zeros((nw, 3)); nb_n = np.zeros(nw)
	wpos = np.zeros((nw, 3)); wpos[tp["wid"]] = mesh.verts
	el, eh = tp["link_lo"], tp["link_hi"]
	np.add.at(nb_sum, el, wpos[eh]); np.add.at(nb_sum, eh, wpos[el]); np.add.at(nb_n, el, 1); np.add.at(nb_n, eh, 1)
	outward = np.einsum("ij,ij->i", wpos - nb_sum / np.maximum(nb_n, 1)[:, None], nsum) > 0
	convex = (ncount > 0) & ~on_border & outward
	c.m("sharpest_corner_deg", float(sharp[convex].max()) if convex.any() else 0.0)
	lim = p.get("peak_limit_deg")
	if lim is not None:
		n_peaks = int((convex & (sharp > lim + 0.5)).sum())
		c.m("corners_over_peak_limit", n_peaks)
		score = np.clip((sharp - lim) / 60.0, 0, 1) * convex
		c.vertex_scores["lone_corners"] = score[tp["wid"]]
		if n_peaks:
			c.add("rule.peaks", "warn", "Corners that stick out on their own (house rule 5)", n_peaks,
				  "0 over %g deg" % lim, fix="quadkit.settle_peaks, or end the shape in a small flat.", look_risk="low",
				  area="house rules")

	# ---- hidden faces and intersections (ray tests)
	if n_tri > HEAVY_TRI_CAP:
		c.add("geo.heavy_skipped", "info", "Hidden-face and intersection tests skipped (too many triangles for the quick test)",
			  n_tri, "<= %d" % HEAVY_TRI_CAP, area="geometry")
		return
	Pg = P[good]
	# segments: unique welded edges
	A, B = wpos[el], wpos[eh]
	hits = _ray_hits(A, B - A, Pg, seg=True)
	WTg = WT[good]
	se, st = np.nonzero(hits)
	share = (WTg[st] == el[se][:, None]).any(1) | (WTg[st] == eh[se][:, None]).any(1)      # touching at a shared corner is not piercing
	se, st = se[~share], st[~share]
	same_part = tp["vert_part"][el[se]] == tp["vert_part"][WTg[st, 0]]
	c.m("self_intersections_within_a_part", int(same_part.sum()))
	c.m("intersections_between_parts", int((~same_part).sum()))
	if same_part.any():
		sc = np.zeros(nw); sc[WTg[st[same_part]].reshape(-1)] = 1.0
		c.vertex_scores["self_intersection"] = sc[tp["wid"]]
		c.add("geo.self_intersect", "warn", "A part passes through itself", int(same_part.sum()), 0,
			  fix="Untangle by hand; show Mark if the fold is visible.", look_risk="low")
	if closed_part.all():
		cen = Pg.mean(1); n = nrm[good]
		pts = np.concatenate([cen] + [0.8 * Pg[:, k] + 0.2 * cen for k in range(3)]) + np.tile(n, (4, 1)) * 2e-4
		inside = np.ones(len(pts), bool)
		for d in ((0.5377, 0.2731, 0.7976), (-0.3189, 0.8427, -0.4335)):
			d = np.tile(np.array(d) / np.linalg.norm(d), (len(pts), 1))
			inside &= (_ray_hits(pts, d, Pg).sum(1) % 2) == 1
		hidden = inside.reshape(4, -1).all(0)
		hid_area = float(area[good][hidden].sum() / max(area[good].sum(), 1e-20))
		c.m("hidden_tris", int(hidden.sum())); c.m("hidden_area_share", hid_area)
		if hidden.any():
			sc = np.zeros(nw); sc[WTg[hidden].reshape(-1)] = 1.0
			c.vertex_scores["hidden_faces"] = sc[tp["wid"]]
		c.limit("geo.hidden", float(hidden.sum()) / max(n_tri, 1), "hidden_tri_share_max",
				"Triangles buried inside other parts (never seen, still drawn)", "geometry",
				fix="Delete buried faces where parts overlap. Invisible if done right; check the silhouette comparison after.",
				look_risk="low", over="warn", fmt="{:.1%}")
	else:
		c.m("hidden_tris", None)
