"""UV and texture checks: texel density, stretch, overlap, seams, bleeding, texture hygiene."""
import os
import numpy as np
from .checks_geometry import topology

try:
	from PIL import Image
except Exception:                      # Blender's Python has no Pillow: texture-pixel checks are skipped there
	Image = None


def _wpercentile(x, w, q):
	o = np.argsort(x); x, w = x[o], w[o]
	cw = np.cumsum(w) / max(w.sum(), 1e-20)
	return float(x[min(np.searchsorted(cw, q), len(x) - 1)])


def coverage(uv_px, W, H):
	"""(how many triangles strictly contain each texel centre, which texel centres are used at all).
	A centre exactly on an edge two triangles share is counted by neither, so neighbours never read as overlap."""
	cov = np.zeros((H, W), np.int32); used = np.zeros((H, W), bool)
	for t in uv_px:
		x0, y0 = np.floor(t.min(0)).astype(int); x1, y1 = np.ceil(t.max(0)).astype(int)
		x0, y0, x1, y1 = max(x0, 0), max(y0, 0), min(x1, W), min(y1, H)
		if x1 <= x0 or y1 <= y0:
			continue
		xs = np.arange(x0, x1) + 0.5; ys = np.arange(y0, y1) + 0.5
		X, Y = np.meshgrid(xs, ys)
		a, b, cc = t
		d = (b[0] - a[0]) * (cc[1] - a[1]) - (b[1] - a[1]) * (cc[0] - a[0])
		if abs(d) < 1e-9:
			continue
		s = 1.0 if d > 0 else -1.0
		e0 = s * ((b[0] - a[0]) * (Y - a[1]) - (b[1] - a[1]) * (X - a[0]))
		e1 = s * ((cc[0] - b[0]) * (Y - b[1]) - (cc[1] - b[1]) * (X - b[0]))
		e2 = s * ((a[0] - cc[0]) * (Y - cc[1]) - (a[1] - cc[1]) * (X - cc[0]))
		cov[y0:y1, x0:x1] += (e0 > 1e-6) & (e1 > 1e-6) & (e2 > 1e-6)
		used[y0:y1, x0:x1] |= (e0 > -1e-6) & (e1 > -1e-6) & (e2 > -1e-6)
	return cov, used


def check(mesh, c):
	p = c.profile
	T, tf, UV = mesh.tris()
	c.m("materials", len(mesh.materials))
	c.limit("mat.count", len(mesh.materials), "materials_max", "More materials than this kind of asset is allowed", "materials",
			fix="Merge into one texture sheet; each material is a separate draw call.", look_risk="low", over="warn")
	if UV is None or len(T) == 0:
		c.add("uv.none", "fail", "The mesh has no UVs", area="uv", fix="Unwrap it.")
		return
	W, H = mesh.tex_size or (p.get("texture_default", 256),) * 2
	c.m("texture_px", [int(W), int(H)])
	tp = topology(mesh)
	P, area3 = tp["P"], tp["area"]
	good = ~tp["degen"]
	px = UV * np.array([W, H])
	d1 = px[:, 1] - px[:, 0]; d2 = px[:, 2] - px[:, 0]
	signed = (d1[:, 0] * d2[:, 1] - d1[:, 1] * d2[:, 0]) / 2
	area_uv = np.abs(signed)

	# ---- outside 0..1
	out = int(((UV < -1e-4) | (UV > 1 + 1e-4)).any(axis=(1, 2)).sum())
	c.m("tris_outside_0_1", out)
	if out and not p.get("uv_tiling_ok", False):
		c.add("uv.range", "warn", "Triangles with UVs outside the texture square", out, 0, area="uv",
			  fix="Fine for a tiling texture (set uv_tiling_ok for this category); otherwise pack inside 0-1.")

	# ---- flat-colour triangles (all three corners on one texel) are palette lookups, not unwraps
	flat = good & (area_uv < 1e-6)
	textured = good & ~flat
	c.m("flat_colour_tris", int(flat.sum()))
	if not textured.any():
		c.m("texel_density_median", None)
		return

	# ---- texel density (px per metre)
	dens = np.sqrt(area_uv[textured] / area3[textured])
	w = area3[textured]
	med = _wpercentile(dens, w, 0.5)
	c.m("texel_density_median", med)
	c.m("texel_density_p05", _wpercentile(dens, w, 0.05)); c.m("texel_density_p95", _wpercentile(dens, w, 0.95))
	target = p.get("texel_density")
	if target:
		tol = p.get("texel_tolerance", 0.35)
		within = float(w[(dens > target * (1 - tol)) & (dens < target * (1 + tol))].sum() / w.sum())
		c.m("texel_density_target", target); c.m("area_within_density_tolerance", within)
		if abs(med / target - 1) > tol:
			c.add("uv.density", "fail", "Texel density is off the art-direction target", "%.0f px/m" % med,
				  "%g px/m +/- %d%%" % (target, tol * 100), area="uv",
				  fix="Rescale the UVs (or the texture). Pixels will look bigger or smaller than on every other asset.",
				  look_risk="high")
		elif within < p.get("density_area_min", 0.6):
			c.add("uv.density_uneven", "warn", "Texel density varies a lot across the surface",
				  "%.0f%% of the area on target" % (within * 100), ">= %.0f%%" % (p.get("density_area_min", 0.6) * 100),
				  area="uv", fix="Even out the UV scale between parts so pixels are the same size everywhere.",
				  look_risk="high")
		ds = np.zeros(len(T)); ds[textured] = np.clip(np.abs(np.log2(np.maximum(dens, 1e-9) / target)), 0, 1)
		c.vertex_scores["texel_density_error"] = _to_verts(mesh, T, ds)

	# ---- stretch: how unevenly the texture is pulled in its two directions
	Pt = P[textured]
	e1 = Pt[:, 1] - Pt[:, 0]; e2 = Pt[:, 2] - Pt[:, 0]
	x1 = np.linalg.norm(e1, axis=1); ux = e1 / np.maximum(x1, 1e-20)[:, None]
	x2 = np.einsum("ij,ij->i", e2, ux); y2 = np.linalg.norm(e2 - x2[:, None] * ux, axis=1)
	# J maps metres in the face plane to pixels: [d1 d2] = J [[x1, x2], [0, y2]]
	inv = np.zeros((len(Pt), 2, 2)); inv[:, 0, 0] = 1 / np.maximum(x1, 1e-20); inv[:, 0, 1] = -x2 / np.maximum(x1 * y2, 1e-20)
	inv[:, 1, 1] = 1 / np.maximum(y2, 1e-20)
	D = np.stack([d1[textured], d2[textured]], axis=2)
	sv = np.linalg.svd(D @ inv, compute_uv=False)
	ratio = sv[:, 0] / np.maximum(sv[:, 1], 1e-9)
	c.m("uv_stretch_median", _wpercentile(ratio, w, 0.5)); c.m("uv_stretch_p95", _wpercentile(ratio, w, 0.95))
	rmax = p.get("uv_stretch_ratio", 2.0)
	share = float(w[ratio > rmax].sum() / w.sum())
	c.m("area_stretched_over_limit", share)
	rs = np.zeros(len(T)); rs[textured] = np.clip((ratio - 1) / (2 * rmax - 1), 0, 1)
	c.vertex_scores["uv_stretch"] = _to_verts(mesh, T, rs)
	if share > p.get("uv_stretch_area_max", 0.15):
		c.add("uv.stretch", "warn", "Texture stretched more than %gx in one direction" % rmax, "%.0f%% of the area" % (share * 100),
			  "<= %.0f%%" % (p.get("uv_stretch_area_max", 0.15) * 100), area="uv",
			  fix="Give the stretched panels more texture pixels along their long side. Square pixels turn into bars.",
			  look_risk="high")

	# ---- mirrored UVs
	mir = int((signed[textured] < 0).sum()); mir = min(mir, int(textured.sum()) - mir)
	c.m("mirrored_uv_tris", mir)

	# ---- seams: welded edges where the texture jumps
	seam_len, total_len = _seams(mesh, tp)
	c.m("uv_seam_share_of_edges", float(seam_len / max(total_len, 1e-20)))

	# ---- overlap, unused texture, bleeding (texel level)
	cov, covered = coverage(px[textured], int(W), int(H))
	c.m("texture_used_share", float(covered.mean()))
	over = float((cov > 1).sum() / max(covered.sum(), 1))
	c.m("uv_overlap_share", over)
	if over > p.get("uv_overlap_max", 0.02) and not p.get("uv_overlap_ok", False):
		c.add("uv.overlap", "warn", "UV islands on top of each other", "%.0f%% of used texels" % (over * 100),
			  "<= %.0f%%" % (p.get("uv_overlap_max", 0.02) * 100), area="uv",
			  fix="Fine for deliberately shared texture (mirrored halves, palette cells); breaks baked lighting or painted detail.")
	if covered.mean() < p.get("texture_used_min", 0.0):
		c.add("uv.unused", "warn", "Most of the texture is not used by the model", "%.0f%% used" % (covered.mean() * 100),
			  ">= %.0f%%" % (p["texture_used_min"] * 100), area="uv", fix="Use a smaller texture or pack tighter.")
	_texture_checks(mesh, c, covered)


def _to_verts(mesh, T, tri_score):
	s = np.zeros(len(mesh.verts))
	for k in range(3):
		np.maximum.at(s, T[:, k], tri_score)
	return s


def _seams(mesh, tp):
	"""Length of welded two-face edges whose UVs differ between the faces, and total edge length."""
	wid, nw = tp["wid"], tp["nw"]
	recs = {}
	for fi, f in enumerate(mesh.faces):
		u = mesh.face_uvs[fi]; w = wid[f]
		for k in range(len(f)):
			a, b = w[k], w[(k + 1) % len(f)]
			if a == b:
				continue
			key = (a, b) if a < b else (b, a)
			ua, ub = (u[k], u[(k + 1) % len(f)]) if a < b else (u[(k + 1) % len(f)], u[k])
			recs.setdefault(key, []).append((ua, ub, mesh.verts[f[k]], mesh.verts[f[(k + 1) % len(f)]]))
	seam = total = 0.0
	for key, r in recs.items():
		ln = float(np.linalg.norm(r[0][2] - r[0][3])); total += ln
		if len(r) == 2 and (np.abs(r[0][0] - r[1][0]).max() > 1e-5 or np.abs(r[0][1] - r[1][1]).max() > 1e-5):
			seam += ln
	return seam, total


def _texture_checks(mesh, c, covered):
	p = c.profile
	path = mesh.texture
	if not path or not os.path.exists(path) or Image is None:
		c.m("texture_file", os.path.basename(path) if path else None)
		return
	img = Image.open(path)
	W, H = img.size
	c.m("texture_file", os.path.basename(path)); c.m("texture_bytes", os.path.getsize(path))
	pot = (W & (W - 1) == 0) and (H & (H - 1) == 0)
	if not pot:
		c.add("tex.npot", "warn", "Texture size is not a power of two", "%dx%d" % (W, H), area="texture",
			  fix="Resize the canvas to 64 / 128 / 256 / 512. Non-power-of-two textures mip and compress badly.")
	c.limit("tex.size", max(W, H), "texture_max", "Texture larger than this kind of asset is allowed", "texture",
			fix="At the house texel density a texture this big means wasted space or a very large model.", over="warn")
	if covered.shape != (H, W):
		return
	rgb = np.asarray(img.convert("RGB"), float)[::-1]          # row 0 = v 0
	# bleeding: an unused texel touching a used one will be blended in by mip-mapping; it should look like its neighbour
	pad = np.zeros_like(covered)
	near = np.full(covered.shape, 1e9)
	for dy in (-1, 0, 1):
		for dx in (-1, 0, 1):
			if dx == 0 and dy == 0:
				continue
			sh = np.roll(np.roll(covered, dy, 0), dx, 1)
			col = np.roll(np.roll(rgb, dy, 0), dx, 1)
			d = np.abs(col - rgb).max(2)
			near = np.where(sh, np.minimum(near, d), near)
			pad |= sh
	ring = pad & ~covered
	risky = ring & (near > 48)
	share = float(risky.sum() / max(ring.sum(), 1))
	c.m("bleed_risk_share_of_border", share)
	if share > p.get("bleed_max", 0.25):
		c.add("tex.bleed", "warn", "Texels just outside the UV islands differ sharply from the texels inside (bleeding risk)",
			  "%.0f%% of island borders" % (share * 100), "<= %.0f%%" % (p.get("bleed_max", 0.25) * 100), detect="heuristic",
			  area="texture", fix="Pad each island's colour outward by 2+ px (auto-fix: safe, changes only unused texels).")
