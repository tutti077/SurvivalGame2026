"""Game-readiness: budgets, scale, origin, s&box model file (.vmdl), LOD chain, and the house modelling rules."""
import os
import re
import sys
import numpy as np
from .checks_geometry import topology, _unit

try:
	from PIL import Image, ImageDraw
except Exception:
	Image = ImageDraw = None


def check(mesh, c):
	p = c.profile
	lo, hi = mesh.bounds()
	size = hi - lo
	n_tri = len(mesh.tris()[0])

	# ---- triangle budget
	c.limit("game.tris", n_tri, "tris_max", "Over the triangle budget for this kind of asset", "budget",
			fix="Reduce faces where the silhouette does not need them; anything that changes the outline goes to Mark first.",
			look_risk="high")
	tmin = p.get("tris_min")
	if tmin and n_tri < tmin:
		c.add("game.tris_low", "warn", "Fewer triangles than this kind of asset normally needs (rounded shapes may read as boxy)",
			  n_tri, ">= %d" % tmin, area="budget", detect="heuristic", fix="Judge by eye in the renders.", look_risk="high")

	# ---- real-world size
	rng = p.get("size_m")
	longest = float(size.max())
	c.m("longest_side_m", longest)
	if rng and not (rng[0] <= longest <= rng[1]):
		c.add("game.size", "warn", "Longest side is outside the expected real-world size", "%.3f m" % longest,
			  "%g - %g m" % tuple(rng), area="scale", fix="Check the scale against the 1.8 m player.", look_risk="high")

	# ---- origin / frame
	rule = p.get("origin", "any")
	tol = max(0.01, 0.03 * longest)
	c.m("origin_rule", rule)
	c.m("bounds_min_m", [round(float(x), 4) for x in lo]); c.m("bounds_max_m", [round(float(x), 4) for x in hi])
	bad = None
	if rule == "ground_center":
		if abs(lo[2]) > tol:
			bad = "bottom is at z = %.3f m, expected 0 (it would float or sink)" % lo[2]
		elif abs((lo[0] + hi[0]) / 2) > tol * 3 or abs((lo[1] + hi[1]) / 2) > tol * 3:
			bad = "not centred over the origin (x %.3f, y %.3f)" % ((lo[0] + hi[0]) / 2, (lo[1] + hi[1]) / 2)
	elif rule == "grip_butt_x":
		if abs(lo[0]) > tol * 2:
			bad = "handle butt is at x = %.3f m, expected 0" % lo[0]
		elif size[0] < max(size[1], size[2]) * 0.999:
			bad = "longest side is not along +X (held items point their handle along +X)"
	elif rule == "bbox_center":
		ctr = (lo + hi) / 2
		if np.abs(ctr).max() > tol:
			bad = "bounding box is not centred on the origin (%.3f, %.3f, %.3f)" % tuple(ctr)
	if bad:
		c.add("game.origin", "fail", "Origin / frame does not follow the '%s' rule: %s" % (rule, bad), area="scale",
			  fix="Move the mesh, not the look: translate so the frame rule holds (auto-fix: safe).")

	_vmdl(mesh, c)
	_house_rules(mesh, c)


def _vmdl(mesh, c):
	p = c.profile
	src = mesh.source
	if not src:
		return
	stem = os.path.splitext(src)[0]
	stem = re.sub(r"_lod\d+$", "", stem)
	vmdl = stem + ".vmdl"
	if not os.path.exists(vmdl):
		c.m("vmdl", None)
		if p.get("vmdl_required", True):
			c.add("sbox.vmdl", "warn", "No .vmdl beside the mesh (the engine cannot load it yet)", area="s&box",
				  fix="Write the .vmdl (generator does this).")
		return
	txt = open(vmdl, "r", encoding="utf8", errors="replace").read()
	c.m("vmdl", os.path.basename(vmdl))
	scales = sorted(set(float(x) for x in re.findall(r"import_scale\s*=\s*([-\d.]+)", txt)))
	c.m("vmdl_import_scale", scales)
	want = p.get("import_scale")
	# an FBX written from Blender in metres arrives at 100 units per metre and is brought to the project's scale by a
	# ScaleAndMirror modifier (the player body: import 1.0 x 0.4): judge the units per metre that result
	sm = re.search(r'_class\s*=\s*"ModelModifier_ScaleAndMirror".*?scale\s*=\s*([-\d.]+)', txt, re.S)
	if sm and src.lower().endswith(".fbx"):
		scales = sorted(set(round(x * float(sm.group(1)) * 100.0, 6) for x in scales))
		c.m("vmdl_units_per_metre", scales)
	if want is not None and scales and any(abs(s - want) > 1e-6 for s in scales):
		c.add("sbox.scale", "fail", "The .vmdl imports at a different scale than the project uses", scales, want, area="s&box",
			  fix="Set import_scale to %g (units per metre)." % want)
	classes = re.findall(r'_class\s*=\s*"(\w+)"', txt)
	phys = [k for k in classes if k.startswith("Physics") and k not in ("PhysicsShapeList", "PhysicsJointList", "PhysicsBodyMarkupList")]
	c.m("vmdl_collision", phys)
	need = p.get("collision", "required")
	if need == "required" and not phys:
		c.add("sbox.collision", "fail", "No collision shape in the .vmdl", area="s&box",
			  fix="Add a hull (PhysicsHullFromRender, single hull) or a hand-made collision mesh.")
	if "PhysicsMeshFromRender" in phys and need != "mesh_ok":
		c.add("sbox.collision_mesh", "warn", "Collision is the full render mesh (expensive, and cannot be a moving physics object)",
			  area="s&box", fix="Use hulls unless the piece is static and needs exact collision.")
	meshes = re.findall(r'_class\s*=\s*"RenderMeshFile".*?filename\s*=\s*"([^"]+)"', txt, re.S)
	c.m("vmdl_render_meshes", len(meshes))
	root = _assets_root(vmdl)
	missing = []
	if root:
		for ref in set(meshes + re.findall(r'\bto\s*=\s*"([^"]+\.vmat)"', txt)):
			if not os.path.exists(os.path.join(root, ref.replace("/", os.sep))):
				missing.append(ref)
	if missing:
		c.add("sbox.missing_refs", "fail", "The .vmdl points at files that do not exist", missing[:6], area="s&box",
			  fix="Fix the path or regenerate the model.")
	lods = len(re.findall(r'_class\s*=\s*"LODGroup"', txt)) or (1 if meshes else 0)
	c.m("vmdl_lod_levels", lods)
	n_tri = c.metrics.get("triangles", 0)
	over = p.get("lods_required_over_tris")
	if over is not None and n_tri > over and lods < p.get("lod_levels_min", 2):
		c.add("game.lods", "warn", "No LODs on a model heavy enough to need them", "%d tris, %d level" % (n_tri, lods),
			  "%d+ levels above %d tris" % (p.get("lod_levels_min", 2), over), area="budget",
			  fix="Build LODs with the LOD tool, then run the LOD lighting comparison.", look_risk="low")
	atts = re.findall(r'_class\s*=\s*"Attachment".*?name\s*=\s*"([^"]+)"', txt, re.S)
	c.m("vmdl_attachments", atts)
	for a in p.get("attachments_required", []):
		if a not in atts:
			c.add("sbox.attachment", "warn", "Missing attachment point '%s'" % a, area="s&box", fix="Add it in the .vmdl.")


def _assets_root(path):
	d = os.path.dirname(os.path.abspath(path))
	while d and os.path.dirname(d) != d:
		if os.path.basename(d).lower() == "assets":
			return d
		d = os.path.dirname(d)
	return None


def _house_rules(mesh, c):
	"""No visible triangles (MODEL_RULES.md rules 1-4), judged by Tools/item_models/quadkit.panelize."""
	p = c.profile
	if not p.get("no_visible_triangles", False):
		return
	T, tf, UV = mesh.tris()
	if UV is None or len(T) == 0:
		return
	here = os.path.dirname(os.path.abspath(__file__))
	qdir = os.path.normpath(os.path.join(here, "..", "..", "item_models"))
	if qdir not in sys.path:
		sys.path.insert(0, qdir)
	try:
		import quadkit
	except Exception as e:
		c.add("rule.quadkit", "info", "quadkit not found: the no-visible-triangles rule was not checked (%s)" % e, area="house rules")
		return

	class _M:
		pass
	m = _M(); m.tris = mesh.verts[T]; m.uv = UV
	W, H = mesh.tex_size or (256, 256)
	rep = quadkit.panelize(m, (W, H), quiet=True)
	c.m("panels", rep["panels"]); c.m("standalone_triangles", rep["standalone"])
	c.m("twisted_panels", rep["twisted"]); c.m("panels_on_whole_pixels", rep["whole_pixel_panels"])
	if rep["standalone"]:
		c.add("rule.triangles", "fail", "Standalone triangles (house rule: no visible triangles)", rep["standalone"], 0,
			  area="house rules", fix="Rebuild those faces as four-sided panels (quadkit.skin / grid_cap).", look_risk="low")
	if rep["twisted"]:
		c.add("rule.twisted", "warn", "Panels whose two halves are bent more than 2 degrees (the diagonal shows in the shading)",
			  rep["twisted"], 0, area="house rules", fix="Flatten the panel or split it into two flat panels.", look_risk="low")
	if rep["panels"]:
		share = rep["whole_pixel_panels"] / rep["panels"]
		c.m("whole_pixel_panel_share", share)
		if share < p.get("whole_pixel_min", 0.9):
			c.add("rule.pixels", "warn", "Panels whose texture does not start and end on whole pixels",
				  "%d of %d on whole pixels" % (rep["whole_pixel_panels"], rep["panels"]),
				  ">= %.0f%%" % (p.get("whole_pixel_min", 0.9) * 100), area="house rules",
				  fix="Re-lay the UVs so each panel takes a whole-pixel rectangle.", look_risk="high")


# ------------------------------------------------------------------ silhouettes and LOD comparison
VIEWS = {"front": (0, 2), "side": (1, 2), "top": (0, 1)}      # axes drawn across and up


def silhouettes(mesh, lo=None, hi=None, res=192):
	"""Filled outline of the mesh from three sides, as bool images in a shared square frame."""
	if Image is None:
		return {}
	if lo is None:
		lo, hi = mesh.bounds()
	ctr = (np.asarray(lo) + np.asarray(hi)) / 2
	half = float((np.asarray(hi) - np.asarray(lo)).max()) / 2 * 1.04 + 1e-9
	P = mesh.tri_pos()
	out = {}
	for name, (ax, ay) in VIEWS.items():
		im = Image.new("1", (res, res), 0); d = ImageDraw.Draw(im)
		x = (P[:, :, ax] - ctr[ax]) / half * 0.5 + 0.5
		y = 0.5 - (P[:, :, ay] - ctr[ay]) / half * 0.5
		for t in range(len(P)):
			d.polygon([(float(x[t, k] * res), float(y[t, k] * res)) for k in range(3)], fill=1)
		out[name] = np.asarray(im, bool)
	return out


def silhouette_match(a, b):
	"""Shared-frame overlap of two meshes' outlines: 1.0 = identical, per view."""
	lo = np.minimum(a.bounds()[0], b.bounds()[0]); hi = np.maximum(a.bounds()[1], b.bounds()[1])
	sa, sb = silhouettes(a, lo, hi), silhouettes(b, lo, hi)
	return {k: float((sa[k] & sb[k]).sum() / max((sa[k] | sb[k]).sum(), 1)) for k in sa}


_LIGHTS = _unit(np.array([(0.3, -0.5, 0.8), (-0.6, 0.3, 0.7), (0.0, 0.0, 1.0), (0.8, 0.5, 0.2)], float))
_EYES = _unit(np.array([(1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0.5, 0.5, 0.7), (-0.5, -0.5, 0.7)], float))


def shading_signature(mesh):
	"""Average flat-shaded brightness seen from 6 directions under 4 lights (no shadows). Two LODs whose signatures
	differ will visibly change brightness when the engine swaps them."""
	tp = topology(mesh)
	n, a = tp["nrm"], tp["area"]
	facing = np.clip(n @ _EYES.T, 0, None) * a[:, None]            # (tris, eyes)
	lit = np.clip(n @ _LIGHTS.T, 0, None)                          # (tris, lights)
	return (facing.T @ lit) / np.maximum(facing.sum(0), 1e-20)[:, None]


def compare_lods(meshes, c):
	"""meshes: LOD0, LOD1, ... of one model. Adds findings to c (the LOD0 collector)."""
	p = c.profile
	base = meshes[0]
	sig0 = shading_signature(base)
	rows = []
	for i, m in enumerate(meshes[1:], 1):
		n0, n1 = len(meshes[i - 1].tris()[0]), len(m.tris()[0])
		diff = float(np.abs(shading_signature(m) - sig0).max())
		sil = silhouette_match(base, m)
		rows.append(dict(lod=i, tris=n1, ratio_to_previous=round(n1 / max(n0, 1), 3), brightness_shift=round(diff, 4),
						 silhouette_match={k: round(v, 4) for k, v in sil.items()}))
		if n1 > n0 * p.get("lod_ratio_max", 0.65):
			c.add("lod.ratio", "warn", "LOD%d barely reduces triangles" % i, "%d -> %d" % (n0, n1),
				  "<= %.0f%% of the level before" % (p.get("lod_ratio_max", 0.65) * 100), area="lod",
				  fix="Reduce further or drop the level.")
		if diff > p.get("lod_brightness_max", 0.04):
			c.add("lod.lighting", "warn", "LOD%d is lit differently from LOD0 (it will pop when it swaps)" % i,
				  "%.1f%% brightness shift" % (diff * 100), "<= %.0f%%" % (p.get("lod_brightness_max", 0.04) * 100),
				  detect="heuristic", area="lod",
				  fix="Carry LOD0's normals onto the LOD (normal transfer) instead of letting the simplified faces light themselves.",
				  look_risk="low")
		if sil and min(sil.values()) < p.get("lod_silhouette_min", 0.9):
			c.add("lod.silhouette", "warn", "LOD%d changes the outline" % i, "%.0f%% match" % (min(sil.values()) * 100),
				  ">= %.0f%%" % (p.get("lod_silhouette_min", 0.9) * 100), area="lod",
				  fix="Protect the silhouette edges when reducing.", look_risk="high")
	c.m("lods", rows)
