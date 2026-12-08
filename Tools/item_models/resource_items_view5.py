"""Rope, bone glue and leather as they are in the game today, in one viewer, with each one's score against
the model rules (MODEL_RULES.md). Run: python Tools/item_models/resource_items_view5.py   Nothing is written to Assets."""
import os, sys, copy
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from make_viewer import write_viewer  # noqa: E402
import quadkit  # noqa: E402
import resource_items_view as v1  # noqa: E402


def main():
	models = [v1.obj_item("rope", "rope", "Rope, in game now"), v1.obj_item("bone_glue", "bone_glue", "Bone glue, in game now"),
			  v1.obj_item("leather", "leather", "Leather, in game now")]
	for label, m, tex in models:
		lo, hi = m.bounds()
		_, _, bad, _, _ = quadkit.peaks(copy.deepcopy(m), 40.0)
		quadkit.panelize(copy.deepcopy(m), tex.size, name=f"{label} {np.round(hi - lo, 3)} corners sticking out {len(bad)}")
	write_viewer(os.path.join(HERE, "preview", "variants", "resource_items5_viewer.html"), "Rope, bone glue, leather viewer", models)
	print("wrote viewer")


if __name__ == "__main__":
	main()
