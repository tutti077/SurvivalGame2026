"""Badger claws, torch and stone axe as they are in the game today, plus the approved stone axe study (round 6, not yet
in the game), in one viewer, with each one's score against the model rules (MODEL_RULES.md).
Run: python Tools/item_models/resource_items_view6.py   Nothing is written to Assets."""
import os, sys, copy
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from make_viewer import write_viewer  # noqa: E402
import quadkit  # noqa: E402
import resource_items_view as v1  # noqa: E402
import wood_item_view as wv  # noqa: E402
import stone_axe_round6 as sa6  # noqa: E402

TOOLS = os.path.join(os.path.dirname(v1.RES), "tools")


def tool_item(folder, name, label):
	m = wv.read_obj(os.path.join(TOOLS, folder, name + ".obj"))
	return (label, m, Image.open(os.path.join(TOOLS, folder, name + ".png")).convert("RGB"))


def main():
	models = [v1.obj_item("badger_claws", "badger_claws", "Badger claws, in game now"), tool_item("torch", "torch", "Torch, in game now"),
			  tool_item("stone_axe", "stone_axe", "Stone axe, in game now")]
	for label, m, tex in models:
		lo, hi = m.bounds()
		_, _, bad, _, _ = quadkit.peaks(copy.deepcopy(m), 40.0)
		quadkit.panelize(copy.deepcopy(m), tex.size, name=f"{label} {np.round(hi - lo, 3)} corners sticking out {len(bad)}")
	am, at = sa6.build(); quadkit.panelize(am, name="Stone axe study round 6 (approved, not in game)")
	models.append(("Stone axe: approved study (round 6), not in game yet", am, at))
	write_viewer(os.path.join(HERE, "preview", "variants", "resource_items6_viewer.html"), "Badger claws, torch, stone axe viewer", models)
	print("wrote viewer")


if __name__ == "__main__":
	main()
