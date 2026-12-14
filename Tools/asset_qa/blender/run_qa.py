"""Full QA of one asset inside Blender (headless). Normally started by Tools/asset_qa/asset_qa.bat.

  blender -b --factory-startup --python Tools/asset_qa/blender/run_qa.py -- --asset <file.blend|.fbx|.obj> [options]

  --profile NAME     acceptance profile (default: picked from the asset's folder, see profiles.json)
  --scale X          metres per Blender unit of this file (default: the scene's unit scale; 0.025 for a file in engine units)
  --no-render        numbers only, no pictures
  --no-stress        skip the range-of-motion sweep on rigged models
  --fix              also write <name>_fixed.blend in the report folder with the look-safe fixes applied (the asset is untouched)

Writes Tools/asset_qa/reports/<asset>/: report.html, report.json, the review pictures, and <name>_qa.blend, which is the
model with every heatmap stored as a colour attribute (QA_*) for looking at it live in Blender.
"""
import argparse
import os
import sys
import traceback

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.normpath(os.path.join(HERE, "..")))
sys.path.insert(0, HERE)

import bpy                                   # noqa: E402
import ttqa_blender as tb                    # noqa: E402
from ttqa import pipeline, revisions         # noqa: E402


def main():
	argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
	ap = argparse.ArgumentParser()
	ap.add_argument("--asset", required=True); ap.add_argument("--profile"); ap.add_argument("--scale", type=float)
	ap.add_argument("--no-render", action="store_true"); ap.add_argument("--no-stress", action="store_true")
	ap.add_argument("--fix", action="store_true")
	a = ap.parse_args(argv)
	path = os.path.abspath(a.asset)
	profile = pipeline.profile_for_asset(path, a.profile)

	objs = tb.load_asset(path)
	if not objs:
		raise RuntimeError("no mesh objects found in " + path)
	scale = a.scale or bpy.context.scene.unit_settings.scale_length or 1.0
	arm = tb.armature_of(objs)
	name = os.path.splitext(os.path.basename(path))[0]
	# a file that carries its LODs as '<name>_lodN' objects: check the top level, compare the others against it
	objs, lod_levels = tb.split_lods(objs)
	lods = [tb.gather(lv, "%s_lod%d" % (name, i), path, scale, arm)[0] for i, lv in enumerate(lod_levels, 1)]
	for lv in lod_levels:
		for o in lv:
			o.hide_render = True
	mesh, slices = tb.gather(objs, name, path, scale, arm)
	tex, size = tb.first_texture(objs)
	if tex and os.path.exists(tex):
		mesh.texture, mesh.tex_size = tex, size
	else:
		pipeline.attach_texture(mesh, path)

	poses, clips = [], []
	if arm:
		clips, poses = tb.sample_clips(objs, arm, scale)
		if not a.no_stress:
			poses += tb.stress_poses(objs, arm, scale)
	c = pipeline.run_checks(mesh, profile, poses=poses, clips=clips, lods=lods)
	tb.scene_checks(objs, arm, c)

	extra = {}
	try:
		rc = revisions.compare(path)
		if rc:
			extra["revision_compare"] = rc
	except Exception:
		traceback.print_exc()
	rep = pipeline.build_report(mesh, c, path, engine="Blender %s" % bpy.app.version_string, extra=extra)
	outdir = os.path.join(pipeline.REPORTS, rep["asset"])
	os.makedirs(outdir, exist_ok=True)

	heat = tb.paint_heatmaps(slices, c.vertex_scores)
	pictures = []
	if not a.no_render:
		try:
			st = tb.Stage(objs, scale, up_x=profile.get("origin") == "grip_butt_x")
			pictures += tb.render_review(st, slices, outdir, heat, profile)
			pictures += tb.render_poses(st, slices, arm, poses, c.metrics.get("stress_poses", []), outdir)
		except Exception:
			traceback.print_exc()
			c.add("qa.render", "info", "Some review pictures could not be rendered (see reports/last_run.log)", area="qa")
			rep = pipeline.build_report(mesh, c, path, engine="Blender %s" % bpy.app.version_string, extra=extra)
	rep["pictures"] = pictures
	try:
		bpy.ops.wm.save_as_mainfile(filepath=os.path.join(outdir, name + "_qa.blend"), copy=True)
	except Exception:
		traceback.print_exc()

	if a.fix:
		log = tb.safe_fixes(objs, arm, profile.get("max_influences", 4))
		rep["safe_fixes"] = log
		bpy.ops.wm.save_as_mainfile(filepath=os.path.join(outdir, name + "_fixed.blend"), copy=True)

	pipeline.write_report(rep)
	with open(os.path.join(pipeline.REPORTS, "last_report.txt"), "w", encoding="utf8") as f:
		f.write(os.path.join(outdir, "report.html"))
	print("[qa] %s  %s  %d fail, %d warn  -> %s" % (rep["verdict"], rep["asset"], rep["fails"], rep["warnings"], outdir))


if __name__ == "__main__":
	try:
		main()
	except Exception:
		traceback.print_exc()
		sys.exit(1)
