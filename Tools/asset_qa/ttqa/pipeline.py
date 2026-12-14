"""Profiles, running the checks on one asset, and writing its report (report.json + report.html)."""
import datetime
import html
import json
import os
import re

from . import checks_game, checks_geometry, checks_rig, checks_uv
from .findings import Collector, ORDER
from .meshdata import load_obj

HERE = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
REPO = os.path.normpath(os.path.join(HERE, "..", ".."))
REPORTS = os.path.join(HERE, "reports")


# ------------------------------------------------------------------ profiles
def load_profiles():
	with open(os.path.join(HERE, "profiles.json"), "r", encoding="utf8") as f:
		return json.load(f)


def resolve_profile(name, data=None):
	data = data or load_profiles()
	P = data["profiles"]
	if name not in P:
		raise KeyError("no profile '%s' (have: %s)" % (name, ", ".join(sorted(P))))
	chain = []
	n = name
	while n:
		chain.append(P[n]); n = P[n].get("extends")
	out = {}
	checklist = []
	for prof in reversed(chain):
		out.update({k: v for k, v in prof.items() if k not in ("extends", "visual_checklist_add")})
		checklist = list(out.get("visual_checklist", checklist)) if "visual_checklist" in prof else checklist
		checklist += prof.get("visual_checklist_add", [])
	out["visual_checklist"] = checklist
	out["name"] = name
	return out


def profile_for_path(path, data=None):
	data = data or load_profiles()
	rel = path.replace("\\", "/")
	i = rel.lower().find("/models/")
	rel = rel[i + 8:] if i >= 0 else rel
	for pat, prof in data["path_map"]:
		if re.search(pat, rel, re.I):
			return prof
	return "default"


def profile_for_asset(path, profile_name=None, data=None):
	"""The resolved profile for one asset, with any per-asset exception from profiles.json applied on top."""
	import fnmatch
	data = data or load_profiles()
	prof = resolve_profile(profile_name or profile_for_path(path, data), data)
	key = asset_key(path)
	for pat, ov in data.get("asset_overrides", {}).items():
		if isinstance(ov, dict) and fnmatch.fnmatch(key, pat):
			prof.update({k: v for k, v in ov.items() if k != "why"})
			prof.setdefault("exceptions", []).append("%s: %s" % (pat, ov.get("why", "no reason recorded")))
	return prof


def asset_key(path):
	"""A stable short name for an asset: 'weapons__bone_sword' for Assets/models/weapons/bone_sword/bone_sword.obj"""
	rel = os.path.splitext(os.path.abspath(path))[0].replace("\\", "/")
	i = rel.lower().find("/models/")
	parts = (rel[i + 8:] if i >= 0 else os.path.basename(rel)).split("/")
	stem = re.sub(r"_lod\d+$", "", parts[-1])
	cat = parts[0] if len(parts) > 1 else "misc"
	return "%s__%s" % (cat, stem)


# ------------------------------------------------------------------ one asset
def find_texture(model_path):
	stem = os.path.splitext(model_path)[0]
	vmat = stem + ".vmat"
	if os.path.exists(vmat):
		m = re.search(r'TextureColor\s+"([^"]+)"', open(vmat, "r", encoding="utf8", errors="replace").read())
		root = checks_game._assets_root(vmat)
		if m and root:
			p = os.path.join(root, m.group(1).replace("/", os.sep))
			if os.path.exists(p):
				return p
	return stem + ".png" if os.path.exists(stem + ".png") else None


def attach_texture(mesh, model_path):
	mesh.texture = find_texture(model_path)
	if mesh.texture:
		try:
			from PIL import Image
			mesh.tex_size = Image.open(mesh.texture).size
		except Exception:
			pass


def run_checks(mesh, profile, poses=None, clips=None, lods=None):
	"""All engine-independent checks on a MeshData. Returns the Collector."""
	c = Collector(profile)
	checks_geometry.check(mesh, c)
	checks_uv.check(mesh, c)
	checks_game.check(mesh, c)
	checks_rig.weights(mesh, c)
	if poses:
		checks_rig.deformation(mesh, c, poses)
	for cl in clips or []:
		checks_rig.clip(c, cl)
	if lods:
		checks_game.compare_lods([mesh] + list(lods), c)
	for ex in profile.get("exceptions", []):
		c.add("exception", "info", "Agreed exception applied - " + ex, area="spec")
	for item in profile.get("visual_checklist", []):
		c.add("eyes", "eyes", item, detect="visual", area="art direction")
	return c


def check_file(path, profile_name=None, write=True):
	"""Check an OBJ on disk (the no-Blender path). Returns the report dict."""
	profile = profile_for_asset(path, profile_name)
	mesh = load_obj(path)
	attach_texture(mesh, path)
	stem = os.path.splitext(path)[0]
	lods = []
	if re.search(r"_lod0$", stem):
		i = 1
		while os.path.exists(re.sub(r"_lod0$", "_lod%d" % i, stem) + ".obj"):
			lods.append(load_obj(re.sub(r"_lod0$", "_lod%d" % i, stem) + ".obj")); i += 1
	c = run_checks(mesh, profile, lods=lods)
	rep = build_report(mesh, c, path, engine="python")
	if write:
		write_report(rep)
	return rep


def build_report(mesh, c, path, engine, extra=None):
	sev = [f["severity"] for f in c.findings]
	rep = dict(
		asset=asset_key(path), name=mesh.name, source=os.path.relpath(path, REPO).replace("\\", "/") if os.path.isabs(path) else path,
		profile=c.profile["name"], profile_label=c.profile.get("label", ""), engine=engine,
		checked=datetime.datetime.now().strftime("%Y-%m-%d %H:%M"),
		verdict=c.verdict(), fails=sev.count("fail"), warnings=sev.count("warn"),
		needs_marks_call=[f["id"] for f in c.findings if f["severity"] in ("fail", "warn") and f["look_risk"] == "high"],
		metrics=c.metrics, findings=sorted(c.findings, key=lambda f: ORDER[f["severity"]]),
		heatmaps=sorted(k for k, v in c.vertex_scores.items() if float(abs(v).max()) > 0),
	)
	rep.update(extra or {})
	return rep


def write_report(rep, images=None):
	d = os.path.join(REPORTS, rep["asset"])
	os.makedirs(d, exist_ok=True)
	with open(os.path.join(d, "report.json"), "w", encoding="utf8") as f:
		json.dump(rep, f, indent="\t", default=str)
	with open(os.path.join(d, "report.html"), "w", encoding="utf8") as f:
		f.write(render_html(rep, d))
	return d


# ------------------------------------------------------------------ html
_CSS = """body{font:15px/1.45 system-ui,Segoe UI,sans-serif;background:#16181c;color:#dfe3e8;max-width:1100px;margin:24px auto;padding:0 20px}
h1{font-size:24px;margin:0 0 4px}h2{font-size:17px;margin:28px 0 8px;border-bottom:1px solid #333;padding-bottom:4px}
.sub{color:#8b93a0}.pill{display:inline-block;padding:2px 10px;border-radius:10px;font-weight:600;font-size:13px}
.FAIL,.fail{background:#5a1f24;color:#ffb3b8}.WARN,.warn{background:#5a4718;color:#ffdf8a}.PASS{background:#1d4a2a;color:#a5e8b8}
.eyes{background:#1f3a5a;color:#b3d6ff}.info{background:#2a2d33;color:#aab}
table{border-collapse:collapse;width:100%}td,th{text-align:left;padding:6px 8px;border-bottom:1px solid #2a2d33;vertical-align:top}
th{color:#8b93a0;font-weight:500;font-size:13px}.fix{color:#9aa3af;font-size:13px}.risk{color:#ffb38a;font-size:13px;font-weight:600}
.k{color:#8b93a0}.imgs img{max-width:100%;margin:6px 0;border:1px solid #333;image-rendering:auto}code{color:#c9d1d9}
.call{border:1px solid #7a4a2a;background:#2a1d14;padding:10px 14px;border-radius:6px}"""


def _e(x):
	return html.escape(str(x))


def render_html(rep, folder=None):
	F = rep["findings"]
	o = ["<!doctype html><meta charset='utf8'><title>QA - %s</title><style>%s</style>" % (_e(rep["name"]), _CSS)]
	o.append("<h1>%s <span class='pill %s'>%s</span></h1>" % (_e(rep["name"]), rep["verdict"], rep["verdict"]))
	o.append("<div class='sub'>%s &middot; profile <b>%s</b> (%s) &middot; checked %s with %s &middot; %d fail, %d warn</div>" % (
		_e(rep["source"]), _e(rep["profile"]), _e(rep["profile_label"]), _e(rep["checked"]), _e(rep["engine"]), rep["fails"], rep["warnings"]))
	calls = [f for f in F if f["severity"] in ("fail", "warn") and f["look_risk"] == "high"]
	if calls:
		o.append("<h2>Mark's call - fixing these would change the look</h2><div class='call'>")
		for f in calls:
			o.append("<div><b>%s</b> - measured %s, wanted %s</div>" % (_e(f["title"]), _e(f["measured"]), _e(f["limit"])))
		o.append("</div>")
	if rep.get("revision_compare"):
		rc = rep["revision_compare"]
		o.append("<h2>Against the approved revision (%s)</h2><table>" % _e(rc.get("against", "")))
		for k, v in rc.items():
			if k != "against":
				o.append("<tr><td class='k'>%s</td><td>%s</td></tr>" % (_e(k), _e(v)))
		o.append("</table>")
	o.append("<h2>Measured by code</h2><table><tr><th></th><th>Finding</th><th>Measured</th><th>Wanted</th><th>How sure</th></tr>")
	shown = [f for f in F if f["severity"] in ("fail", "warn", "info")]
	if not shown:
		o.append("<tr><td colspan=5>Nothing to report.</td></tr>")
	for f in shown:
		risk = "<div class='risk'>Changes the look - ask Mark first</div>" if f["look_risk"] == "high" else ""
		o.append("<tr><td><span class='pill %s'>%s</span></td><td><b>%s</b><div class='k'>%s &middot; <code>%s</code></div><div class='fix'>%s</div>%s</td>"
				 "<td>%s</td><td>%s</td><td>%s</td></tr>" % (
			f["severity"], f["severity"].upper(), _e(f["title"]), _e(f["area"]), _e(f["id"]), _e(f["fix"]), risk,
			_e("" if f["measured"] is None else f["measured"]), _e("" if f["limit"] is None else f["limit"]),
			"exact" if f["detect"] == "objective" else "estimate"))
	o.append("</table>")
	o.append("<h2>Needs eyes - code cannot judge these</h2><table>")
	for f in F:
		if f["severity"] == "eyes":
			o.append("<tr><td><span class='pill eyes'>LOOK</span></td><td>%s</td></tr>" % _e(f["title"]))
	o.append("</table>")
	if folder:
		imgs = sorted(x for x in os.listdir(folder) if x.lower().endswith(".png"))
		if imgs:
			o.append("<h2>Pictures</h2><div class='imgs'>")
			for x in imgs:
				o.append("<div class='k'>%s</div><img src='%s'>" % (_e(x), _e(x)))
			o.append("</div>")
	o.append("<h2>All numbers</h2><table>")
	for k, v in rep["metrics"].items():
		if isinstance(v, list) and v and isinstance(v[0], dict):
			v = "<br>".join(_e(json.dumps(r, default=str)) for r in v)
		else:
			v = _e(v)
		o.append("<tr><td class='k'>%s</td><td>%s</td></tr>" % (_e(k), v))
	o.append("</table>")
	if rep.get("heatmaps"):
		o.append("<div class='sub'>Heatmaps available in Blender for this asset: %s</div>" % _e(", ".join(rep["heatmaps"])))
	return "\n".join(o)


def write_index(reports):
	"""One page linking every report, worst first."""
	os.makedirs(REPORTS, exist_ok=True)
	rank = {"FAIL": 0, "WARN": 1, "PASS": 2}
	reports = sorted(reports, key=lambda r: (rank[r["verdict"]], -r["fails"], -r["warnings"], r["asset"]))
	o = ["<!doctype html><meta charset='utf8'><title>Asset QA</title><style>%s</style><h1>Asset QA - %d assets</h1>" % (_CSS, len(reports))]
	n = {k: sum(1 for r in reports if r["verdict"] == k) for k in rank}
	o.append("<div class='sub'>%d fail &middot; %d warn &middot; %d pass &middot; %s</div>" % (
		n["FAIL"], n["WARN"], n["PASS"], datetime.datetime.now().strftime("%Y-%m-%d %H:%M")))
	o.append("<table><tr><th>Asset</th><th></th><th>Profile</th><th>Tris</th><th>px/m</th><th>Fails</th><th>Warnings</th></tr>")
	for r in reports:
		m = r["metrics"]
		ids = lambda s: ", ".join(sorted(set(f["id"] for f in r["findings"] if f["severity"] == s)))
		o.append("<tr><td><a style='color:#9cc4ff' href='%s/report.html'>%s</a></td><td><span class='pill %s'>%s</span></td><td>%s</td><td>%s</td><td>%s</td>"
				 "<td class='fix'>%s</td><td class='fix'>%s</td></tr>" % (
			_e(r["asset"]), _e(r["asset"]), r["verdict"], r["verdict"], _e(r["profile"]), m.get("triangles", ""),
			"" if m.get("texel_density_median") is None else round(m["texel_density_median"]), _e(ids("fail")), _e(ids("warn"))))
	o.append("</table>")
	with open(os.path.join(REPORTS, "index.html"), "w", encoding="utf8") as f:
		f.write("\n".join(o))
	rows = [dict(asset=r["asset"], verdict=r["verdict"], profile=r["profile"], fails=r["fails"], warnings=r["warnings"],
				 triangles=r["metrics"].get("triangles"), texel_density=r["metrics"].get("texel_density_median"),
				 fail_ids=sorted(set(f["id"] for f in r["findings"] if f["severity"] == "fail")),
				 warn_ids=sorted(set(f["id"] for f in r["findings"] if f["severity"] == "warn"))) for r in reports]
	with open(os.path.join(REPORTS, "index.json"), "w", encoding="utf8") as f:
		json.dump(rows, f, indent="\t")
