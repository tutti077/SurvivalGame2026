"""Bola, simple bow and bone sword as they are in the game today, in one viewer, with each one's score against the
model rules (MODEL_RULES.md). Run: python Tools/item_models/resource_items_view8.py   Nothing is written to Assets."""
import os, sys, copy
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from make_viewer import write_viewer  # noqa: E402
import quadkit  # noqa: E402
import resource_items_view as v1  # noqa: E402
import wood_item_view as wv  # noqa: E402

MODELS = os.path.dirname(v1.RES)


def game_item(cat, name, label):
	m = wv.read_obj(os.path.join(MODELS, cat, name, name + ".obj"))
	return (label, m, Image.open(os.path.join(MODELS, cat, name, name + ".png")).convert("RGB"))


def main():
	models = [game_item("weapons", "bola", "Bola, in game now"), game_item("weapons", "simple_bow", "Simple bow, in game now"),
			  game_item("weapons", "bone_sword", "Bone sword, in game now")]
	for label, m, tex in models:
		lo, hi = m.bounds()
		_, _, bad, _, _ = quadkit.peaks(copy.deepcopy(m), 40.0)
		quadkit.panelize(copy.deepcopy(m), tex.size, name=f"{label} {np.round(hi - lo, 3)} corners sticking out {len(bad)}")
	write_viewer(os.path.join(HERE, "preview", "variants", "resource_items8_viewer.html"), "Bola, simple bow, bone sword viewer", models)
	print("wrote viewer")


if __name__ == "__main__":
	main()
