"""Plain-Python side of the .blend-beside-every-model rule (Blender/scripts/blend_beside.py).

Generators that write OBJ / FBX without Blender (Tools/item_models, Tools/hub) call `write_blends` with the model
files they just wrote; it runs Blender headless once on Blender/scripts/backfill_blend_beside.py, which imports
each model and saves <name>.blend beside it with a one-click collection exporter.

	from write_blends import write_blends
	write_blends(["Assets/models/tools/torch/torch.obj"], "Tools/item_models/generate_item_models.py")

Blender 5.1 is looked up at its install path (BLENDER_EXE overrides it). Without Blender the models are still
written and the skipped .blend files are named, so they can be made later with the backfill script.
"""
import json
import os
import subprocess
import tempfile

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
BLENDER = os.environ.get("BLENDER_EXE", r"C:/Program Files/Blender Foundation/Blender 5.1/blender.exe")
BACKFILL = os.path.join(ROOT, "Blender", "scripts", "backfill_blend_beside.py")


def _repo_relative(path):
	return os.path.relpath(os.path.abspath(path), ROOT).replace(os.sep, "/")


def write_blends(models, source):
	"""Write <name>.blend beside every model file in `models` (paths absolute or repo-relative)."""
	if not models:
		return True
	entries = [{ "model": _repo_relative(os.path.join(ROOT, m)), "source": source } for m in models]
	if not os.path.exists(BLENDER):
		print(f"[blend_beside] Blender not found at {BLENDER}: {len(entries)} .blend files not written "
			  f"(run Blender/scripts/backfill_blend_beside.py later)")
		return False
	fd, manifest = tempfile.mkstemp(prefix="blend_beside_", suffix=".json")
	with os.fdopen(fd, "w", encoding="utf8") as f:
		json.dump(entries, f)
	try:
		run = subprocess.run([BLENDER, "-b", "--factory-startup", "--python", BACKFILL, "--", manifest],
							 cwd=ROOT, capture_output=True, text=True, encoding="utf8", errors="replace")
	finally:
		os.remove(manifest)
	lines = [l for l in run.stdout.splitlines() if l.startswith("[backfill]")]
	for line in lines:
		print(line)
	ok = run.returncode == 0 and any("RESULT" in l and " 0 failed" in l for l in lines)
	if not ok:
		print(f"[blend_beside] Blender run did not finish cleanly (exit {run.returncode})")
		print("\n".join(run.stderr.splitlines()[-10:]))
	return ok
