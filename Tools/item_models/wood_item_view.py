"""The wood item (what drops on the ground): Assets/models/resources/wood_log, as it is in the game and with its texture
moved onto the shade of the Clover Hills logs (clover_wood.log_shade).
Run: python Tools/item_models/wood_item_view.py   ->  preview/variants/wood_item_viewer.html   Nothing is written to Assets."""
import os, sys
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, HERE)
from itemgen.mesh import Mesh  # noqa: E402
from make_viewer import write_viewer  # noqa: E402
from clover_wood import log_shade  # noqa: E402

DIR = os.path.join(ROOT, "Assets", "models", "resources", "wood_log")


def read_obj(path):
	v, vt, tris, uvs = [], [], [], []
	for line in open(path):
		p = line.split()
		if not p: continue
		if p[0] == "v": v.append([float(x) for x in p[1:4]])
		elif p[0] == "vt": vt.append([float(x) for x in p[1:3]])
		elif p[0] == "f":
			idx = [[int(x) if x else 0 for x in (q.split("/") + ["", ""])[:2]] for q in p[1:]]
			for k in range(1, len(idx) - 1):
				tri = [idx[0], idx[k], idx[k + 1]]
				tris.append([v[a - 1] for a, _ in tri]); uvs.append([vt[b - 1] if b else [0, 0] for _, b in tri])
	m = Mesh(np.array(tris, float), np.zeros(len(tris), int))
	m.uv = np.array(uvs, float)
	return m


def main():
	m = read_obj(os.path.join(DIR, "wood_log.obj"))
	old = Image.open(os.path.join(DIR, "wood_log.png")).convert("RGB")
	tex = np.asarray(old, float)
	bark = np.zeros(tex.shape[:2], bool)
	bark[:64, :64] = bark[:64, 128:192] = True              # the two bark cells (64 px each); the end grain between them keeps its own colour
	new = Image.fromarray(np.round(log_shade(tex, bark)).astype(np.uint8), "RGB")
	lo, hi = m.bounds()
	print(len(m.tris), "tris", np.round(hi - lo, 3), "uv", m.uv.min().round(2), m.uv.max().round(2), old.size)
	out = os.path.join(HERE, "preview", "variants")
	new.save(os.path.join(out, "wood_item_logshade.png"))
	write_viewer(os.path.join(out, "wood_item_viewer.html"), "Wood item viewer", [("Clover Hills log shade", m, new), ("In game now", m, old)])


if __name__ == "__main__":
	main()
