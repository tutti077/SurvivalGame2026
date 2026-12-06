"""Stone axe as the item generator makes it today (what is in the game), in the item viewer.
Run: python Tools/item_models/stone_axe_view.py   ->  preview/variants/stone_axe_viewer.html   Nothing is written to Assets."""
import os, sys
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from itemgen import texture, items_held  # noqa: E402
from make_viewer import write_viewer  # noqa: E402


def current():
	q = np.random.default_rng(2026 + sum(map(ord, "stone_axe")))
	return items_held.stone_axe(q), q


def main():
	(m0, c0), q = current()
	m0.drop_degenerate()
	texture.assign_uvs(m0, c0, q)
	out = os.path.join(HERE, "preview", "variants", "stone_axe_viewer.html")
	write_viewer(out, "Stone axe viewer", [("In game now", m0, texture.render_texture(q, c0))])
	lo, hi = m0.bounds()
	print(len(m0.tris), "tris", np.round(hi - lo, 3), "wrote", out)


if __name__ == "__main__":
	main()
