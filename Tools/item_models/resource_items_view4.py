"""Dirt, fox pelt and deer hide as they are in the game today, in one viewer, with each one's score against
the model rules (MODEL_RULES.md). Run: python Tools/item_models/resource_items_view4.py   Nothing is written to Assets."""
import os, sys, copy
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from make_viewer import write_viewer  # noqa: E402
import quadkit  # noqa: E402
import resource_items_view as v1  # noqa: E402


def main():
	models = [v1.obj_item("dirt", "dirt", "Dirt, in game now"), v1.obj_item("fox_pelt", "fox_pelt", "Fox pelt, in game now"),
			  v1.obj_item("deer_hide", "deer_hide", "Deer hide, in game now")]
	for label, m, tex in models:
		lo, hi = m.bounds()
		_, _, bad, _, _ = quadkit.peaks(copy.deepcopy(m), 40.0)
		quadkit.panelize(copy.deepcopy(m), tex.size, name=f"{label} {np.round(hi - lo, 3)} corners sticking out {len(bad)}")
	write_viewer(os.path.join(HERE, "preview", "variants", "resource_items4_viewer.html"), "Dirt, fox pelt, deer hide viewer", models)
	print("wrote viewer")


if __name__ == "__main__":
	main()
