"""Revision history: non-destructive snapshots of an asset's source files, an 'approved' marker, compare and restore.

Tools/asset_qa/revisions/<asset>/r003_2026-12-07_1412_label/   the files + manifest.json
Tools/asset_qa/revisions/<asset>/history.json                  every revision, which one Mark approved

Rule: nothing changes an asset's files without a snapshot of the state before it.
"""
import datetime
import glob
import hashlib
import json
import os
import re
import shutil

import numpy as np

from . import checks_game, pipeline
from .meshdata import load_obj

REVS = os.path.join(pipeline.HERE, "revisions")
SKIP = re.compile(r"(\.meta$|_c$|\.generated\.|\.blend1$|\.los$)", re.I)


def source_files(model_path):
	"""The files that make up an asset: everything sharing the model's stem (and its _lodN siblings), minus engine output."""
	stem = re.sub(r"_lod\d+$", "", os.path.splitext(os.path.abspath(model_path))[0])
	out = []
	for p in sorted(set(glob.glob(glob.escape(stem) + ".*") + glob.glob(glob.escape(stem) + "_lod*.*"))):
		if os.path.isfile(p) and not SKIP.search(p):
			out.append(p)
	return out


def _sha(path):
	h = hashlib.sha1()
	with open(path, "rb") as f:
		for b in iter(lambda: f.read(1 << 20), b""):
			h.update(b)
	return h.hexdigest()


def _history(asset):
	p = os.path.join(REVS, asset, "history.json")
	if os.path.exists(p):
		with open(p, "r", encoding="utf8") as f:
			return json.load(f)
	return dict(asset=asset, approved=None, revisions=[])


def _save_history(asset, h):
	os.makedirs(os.path.join(REVS, asset), exist_ok=True)
	with open(os.path.join(REVS, asset, "history.json"), "w", encoding="utf8") as f:
		json.dump(h, f, indent="\t")


def snapshot(model_path, label="", report=None):
	"""Copy the asset's files into a new revision. Returns the revision id, or the last id if nothing changed."""
	asset = pipeline.asset_key(model_path)
	files = source_files(model_path)
	if not files:
		raise FileNotFoundError("no source files beside " + model_path)
	hashes = {os.path.basename(p): _sha(p) for p in files}
	h = _history(asset)
	if h["revisions"] and h["revisions"][-1]["files"] == hashes:
		return h["revisions"][-1]["id"]
	n = len(h["revisions"]) + 1
	rid = "r%03d" % n
	stamp = datetime.datetime.now().strftime("%Y-%m-%d_%H%M")
	slug = re.sub(r"[^a-z0-9]+", "-", label.lower()).strip("-")[:40]
	folder = "%s_%s%s" % (rid, stamp, "_" + slug if slug else "")
	d = os.path.join(REVS, asset, folder)
	os.makedirs(d)
	for p in files:
		shutil.copy2(p, os.path.join(d, os.path.basename(p)))
	entry = dict(id=rid, folder=folder, time=stamp, label=label, files=hashes, model=os.path.basename(model_path),
				 origin=os.path.relpath(os.path.dirname(os.path.abspath(model_path)), pipeline.REPO).replace("\\", "/"))
	if report:
		entry["verdict"] = report["verdict"]; entry["fails"] = report["fails"]; entry["warnings"] = report["warnings"]
		entry["triangles"] = report["metrics"].get("triangles")
	with open(os.path.join(d, "manifest.json"), "w", encoding="utf8") as f:
		json.dump(entry, f, indent="\t")
	h["revisions"].append(entry)
	_save_history(asset, h)
	return rid


def approve(model_path, rid=None, note=""):
	"""Mark a revision as the look Mark approved. Later technical fixes are compared against it."""
	asset = pipeline.asset_key(model_path)
	h = _history(asset)
	if not h["revisions"]:
		raise RuntimeError("no revisions yet: snapshot first")
	rid = rid or h["revisions"][-1]["id"]
	if rid not in [r["id"] for r in h["revisions"]]:
		raise KeyError(rid)
	h["approved"] = rid
	h["approved_note"] = note
	h["approved_time"] = datetime.datetime.now().strftime("%Y-%m-%d %H:%M")
	_save_history(asset, h)
	return rid


def _rev_model(asset, rid):
	h = _history(asset)
	for r in h["revisions"]:
		if r["id"] == rid:
			return os.path.join(REVS, asset, r["folder"], r["model"]), r
	raise KeyError("%s has no revision %s" % (asset, rid))


def compare(model_path, rid=None):
	"""Current files against a revision (default: the approved one). Says whether the LOOK changed, not just the numbers."""
	asset = pipeline.asset_key(model_path)
	h = _history(asset)
	rid = rid or h.get("approved")
	if not rid:
		return None
	old_path, entry = _rev_model(asset, rid)
	if not old_path.lower().endswith(".obj") or not model_path.lower().endswith(".obj"):
		return dict(against=rid, note="mesh comparison needs OBJ files; run the Blender comparison for FBX / .blend")
	a, b = load_obj(old_path), load_obj(model_path)
	sil = checks_game.silhouette_match(a, b)
	sa, sb = a.bounds()[1] - a.bounds()[0], b.bounds()[1] - b.bounds()[0]
	size_change = float(np.abs(sb - sa).max() / max(sa.max(), 1e-9))
	shade = float(np.abs(checks_game.shading_signature(a) - checks_game.shading_signature(b)).max())
	out = dict(against="%s %s" % (rid, entry.get("label", "")),
			   triangles="%d -> %d" % (len(a.tris()[0]), len(b.tris()[0])),
			   silhouette_match={k: round(v, 4) for k, v in sil.items()},
			   size_change="%.2f%%" % (size_change * 100), shading_shift="%.2f%%" % (shade * 100))
	tex_changed = None
	ta, tb = pipeline.find_texture(old_path), pipeline.find_texture(model_path)
	old_png = os.path.splitext(old_path)[0] + ".png"
	ta = old_png if os.path.exists(old_png) else ta
	if ta and tb:
		try:
			from PIL import Image
			A, B = Image.open(ta).convert("RGB"), Image.open(tb).convert("RGB")
			if A.size != B.size:
				tex_changed = 1.0; out["texture"] = "size changed %s -> %s" % (A.size, B.size)
			else:
				d = np.abs(np.asarray(A, int) - np.asarray(B, int)).max(2)
				tex_changed = float((d > 8).mean())
				out["texture"] = "%.1f%% of pixels changed" % (tex_changed * 100)
		except Exception as e:
			out["texture"] = "not compared (%s)" % e
	reasons = []
	if sil and min(sil.values()) < 0.985:
		reasons.append("outline changed (%.1f%% match)" % (min(sil.values()) * 100))
	if size_change > 0.01:
		reasons.append("size changed %.1f%%" % (size_change * 100))
	if shade > 0.03:
		reasons.append("surfaces catch the light differently (%.1f%%)" % (shade * 100))
	if tex_changed is not None and tex_changed > 0.005:
		reasons.append("texture changed")
	out["look_changed"] = bool(reasons)
	out["look_changed_because"] = "; ".join(reasons) or "no visible change detected by code (still look at the renders)"
	return out


def restore(model_path, rid):
	"""Put a revision's files back. The current state is snapshotted first, so restore can itself be undone."""
	asset = pipeline.asset_key(model_path)
	old_path, entry = _rev_model(asset, rid)
	before = snapshot(model_path, "before restoring " + rid)
	dst = os.path.dirname(os.path.abspath(model_path))
	src = os.path.dirname(old_path)
	for name in entry["files"]:
		shutil.copy2(os.path.join(src, name), os.path.join(dst, name))
	return before


def history(model_path):
	return _history(pipeline.asset_key(model_path))
