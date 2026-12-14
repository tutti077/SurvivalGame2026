"""Two Track Games asset QA - command line (plain Python: numpy + Pillow, no Blender needed for OBJ assets).

  python Tools/asset_qa/qa.py check    <model.obj | folder> [--profile weapon]     report for one asset / every OBJ in a folder
  python Tools/asset_qa/qa.py batch    [Assets/models]                             every OBJ, plus reports/index.html
  python Tools/asset_qa/qa.py snapshot <model> [-m "what changed"]                 save a revision (never overwrites)
  python Tools/asset_qa/qa.py approve  <model> [--rev r003] [-m "note"]            mark the look Mark signed off
  python Tools/asset_qa/qa.py compare  <model> [--rev r003]                        current files vs approved: did the look change?
  python Tools/asset_qa/qa.py restore  <model> --rev r002                          put a revision back (current state is saved first)
  python Tools/asset_qa/qa.py history  <model>
  python Tools/asset_qa/qa.py profiles                                             the acceptance criteria per category
  python Tools/asset_qa/qa.py index                                                rebuild reports/index.html from the reports on disk

Rigged models, FBX and .blend files, heatmaps, renders and stress tests go through Blender: asset_qa.bat.
"""
import argparse
import json
import os
import sys
import traceback

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from ttqa import pipeline, revisions          # noqa: E402


def _objs(path):
	if os.path.isfile(path):
		return [path]
	out = []
	for d, _, files in os.walk(path):
		for f in sorted(files):
			low = f.lower()
			if low.endswith(".obj") and not any(low.endswith("_lod%d.obj" % i) for i in range(1, 9)):
				out.append(os.path.join(d, f))
	return out


def _line(rep):
	ids = sorted(set(f["id"] for f in rep["findings"] if f["severity"] == "fail"))
	return "%-5s %-44s %-16s %6s tris  %d fail %d warn  %s" % (
		rep["verdict"], rep["asset"][:44], rep["profile"], rep["metrics"].get("triangles", "?"), rep["fails"], rep["warnings"], " ".join(ids))


def main(argv=None):
	ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
	sub = ap.add_subparsers(dest="cmd", required=True)
	for name in ("check", "batch"):
		s = sub.add_parser(name); s.add_argument("path", nargs="?", default=os.path.join(pipeline.REPO, "Assets", "models"))
		s.add_argument("--profile")
	for name in ("snapshot", "approve", "compare", "restore", "history"):
		s = sub.add_parser(name); s.add_argument("path"); s.add_argument("--rev"); s.add_argument("-m", "--message", default="")
	sub.add_parser("profiles"); sub.add_parser("index")
	a = ap.parse_args(argv)
	if a.cmd == "index":
		reps = []
		for d in sorted(os.listdir(pipeline.REPORTS)):
			p = os.path.join(pipeline.REPORTS, d, "report.json")
			if os.path.exists(p):
				with open(p, "r", encoding="utf8") as f:
					reps.append(json.load(f))
		pipeline.write_index(reps)
		print("%d reports -> %s" % (len(reps), os.path.join(pipeline.REPORTS, "index.html")))
		return

	if a.cmd in ("check", "batch"):
		reps = []
		for p in _objs(a.path):
			try:
				rep = pipeline.check_file(p, a.profile, write=False)
				rc = revisions.compare(p)
				if rc:
					rep["revision_compare"] = rc
				pipeline.write_report(rep)
				reps.append(rep); print(_line(rep))
			except Exception:
				print("ERROR %s\n%s" % (p, traceback.format_exc()))
		if a.cmd == "batch" or len(reps) > 1:
			pipeline.write_index(reps)
			print("\n%d assets: %d FAIL, %d WARN, %d PASS -> %s" % (
				len(reps), sum(r["verdict"] == "FAIL" for r in reps), sum(r["verdict"] == "WARN" for r in reps),
				sum(r["verdict"] == "PASS" for r in reps), os.path.join(pipeline.REPORTS, "index.html")))
		elif reps:
			print("report: " + os.path.join(pipeline.REPORTS, reps[0]["asset"], "report.html"))
	elif a.cmd == "snapshot":
		rep = pipeline.check_file(a.path, write=False) if a.path.lower().endswith(".obj") else None
		print("saved " + revisions.snapshot(a.path, a.message, rep))
	elif a.cmd == "approve":
		revisions.snapshot(a.path, a.message or "approved")
		print("approved " + revisions.approve(a.path, a.rev, a.message))
	elif a.cmd == "compare":
		print(json.dumps(revisions.compare(a.path, a.rev), indent=2))
	elif a.cmd == "restore":
		if not a.rev:
			ap.error("restore needs --rev")
		print("restored %s (state before it saved as %s)" % (a.rev, revisions.restore(a.path, a.rev)))
	elif a.cmd == "history":
		h = revisions.history(a.path)
		for r in h["revisions"]:
			print("%s%s  %s  %s  %s" % ("*" if r["id"] == h.get("approved") else " ", r["id"], r["time"], r.get("verdict", ""), r["label"]))
		print("(* = approved)" if h["revisions"] else "no revisions yet")
	elif a.cmd == "profiles":
		data = pipeline.load_profiles()
		for name in data["profiles"]:
			p = pipeline.resolve_profile(name, data)
			print("%-18s %-38s tris<=%-6s %s px/m  origin=%s" % (name, p.get("label", ""), p.get("tris_max"), p.get("texel_density"), p.get("origin")))


if __name__ == "__main__":
	main()
