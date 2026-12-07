"""Fox meat, whitetail meat and jay feather as they are in the game today, in one viewer, with each one's score against
the model rules (MODEL_RULES.md). Run: python Tools/item_models/resource_items_view3.py   Nothing is written to Assets."""
import os, sys, copy
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from make_viewer import write_viewer  # noqa: E402
import quadkit  # noqa: E402
import resource_items_view as v1  # noqa: E402


def main():
	models = [v1.obj_item("fox_meat", "fox_meat", "Fox meat, in game now"), v1.obj_item("whitetail_meat", "whitetail_meat", "Whitetail meat, in game now"),
			  v1.obj_item("jay_feather", "jay_feather", "Jay feather, in game now")]
	for label, m, tex in models:
		lo, hi = m.bounds()
		_, _, bad, _, _ = quadkit.peaks(copy.deepcopy(m), 40.0)
		quadkit.panelize(copy.deepcopy(m), tex.size, name=f"{label} {np.round(hi - lo, 3)} corners sticking out {len(bad)}")
	write_viewer(os.path.join(HERE, "preview", "variants", "resource_items3_viewer.html"), "Fox meat, whitetail meat, jay feather viewer", models)
	print("wrote viewer")


if __name__ == "__main__":
	main()
