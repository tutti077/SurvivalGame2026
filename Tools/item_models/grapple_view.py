"""Grapple gear as it is in the game today, in the item viewer: the forearm gauntlet and the hook head, read straight
from Assets/models/tools/grapple_gear/grapple_gear.fbx (built by Blender/scripts/create_grapple_gear.py).
Run: python Tools/item_models/grapple_view.py   ->  preview/variants/grapple_viewer.html"""
import os, sys
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, HERE)
from itemgen.mesh import Mesh  # noqa: E402
from fbx_read import read_fbx  # noqa: E402
from make_viewer import write_viewer  # noqa: E402

DIR = os.path.join(ROOT, "Assets", "models", "tools", "grapple_gear")


def load(name, meshes):
	tris, uvs = meshes[name]
	t = np.stack([-tris[..., 1], tris[..., 0], tris[..., 2]], -1)   # undo the export's quarter turn: +X back along the forearm / flight line
	m = Mesh(t, np.zeros(len(t), int))
	m.uv = uvs
	return m


def main():
	meshes = read_fbx(os.path.join(DIR, "grapple_gear.fbx"))
	tex = Image.open(os.path.join(DIR, "grapple_gear.png")).convert("RGB")
	out = os.path.join(HERE, "preview", "variants", "grapple_viewer.html")
	write_viewer(out, "Grapple gear viewer", [("Gauntlet, in game now", load("grapple_gauntlet", meshes), tex), ("Hook, in game now", load("grapple_hook", meshes), tex)])
	print("wrote", out)


if __name__ == "__main__":
	main()
