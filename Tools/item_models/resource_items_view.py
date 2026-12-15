"""Stone, resin and plant fiber as they are in the game today, in one viewer, with each one's score against the
no-visible-triangles rule (MODEL_RULES.md). Run: python Tools/item_models/resource_items_view.py   Nothing is written to Assets."""
import os, sys, copy
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, HERE)
from itemgen.mesh import Mesh  # noqa: E402
from fbx_read import read_fbx  # noqa: E402
from make_viewer import write_viewer  # noqa: E402
import quadkit  # noqa: E402
import wood_item_view as wv  # noqa: E402

RES = os.path.join(ROOT, "Assets", "models", "resources")


def stones():
	tex = Image.open(os.path.join(ROOT, "Assets", "materials", "environment", "cloverHills", "rocks", "rock_gunmetal.png")).convert("RGB")
	out = []
	for k in (1, 2, 3, 4):
		meshes = read_fbx(os.path.join(RES, "stone", f"stone_drop{k}_v3.fbx"))
		tris = np.concatenate([t for t, _ in meshes.values()])             # read_fbx already returns metres
		uvs = np.concatenate([u for _, u in meshes.values()])
		m = Mesh(tris, np.zeros(len(tris), int)); m.uv = uvs
		out.append((f"Stone {k}, in game now", m, tex))
	return out


def obj_item(folder, name, label):
	m = wv.read_obj(os.path.join(RES, folder, name + ".obj"))
	return (label, m, Image.open(os.path.join(RES, folder, name + ".png")).convert("RGB"))


def main():
	models = stones() + [obj_item("resin", "resin", "Resin, in game now"), obj_item("plant_fiber", "plant_fiber", "Plant fiber, in game now")]
	for label, m, tex in models:
		lo, hi = m.bounds()
		quadkit.panelize(copy.deepcopy(m), tex.size, name=f"{label} {np.round(hi - lo, 3)}")
	write_viewer(os.path.join(HERE, "preview", "variants", "resource_items_viewer.html"), "Stone, resin, plant fiber viewer", models)
	print("wrote viewer")


if __name__ == "__main__":
	main()
