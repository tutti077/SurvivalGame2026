"""Flint, bone and animal fat as they are in the game today, in one viewer, with each one's score against the
no-visible-triangles rule (MODEL_RULES.md). Run: python Tools/item_models/resource_items_view2.py   Nothing is written to Assets."""
import os, sys, copy
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from make_viewer import write_viewer  # noqa: E402
import quadkit  # noqa: E402
import resource_items_view as v1  # noqa: E402


def main():
	models = [v1.obj_item("flint", "flint", "Flint, in game now"), v1.obj_item("bone", "bone", "Bone, in game now"), v1.obj_item("animal_fat", "animal_fat", "Animal fat, in game now")]
	for label, m, tex in models:
		lo, hi = m.bounds()
		quadkit.panelize(copy.deepcopy(m), tex.size, name=f"{label} {np.round(hi - lo, 3)}")
	write_viewer(os.path.join(HERE, "preview", "variants", "resource_items2_viewer.html"), "Flint, bone, animal fat viewer", models)
	print("wrote viewer")


if __name__ == "__main__":
	main()
