"""One viewer for the batch of 10 (Mark 2026-12-09): the three arrows and the seven pieces of leather wear."""
import os, sys
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE)
import arrows_round1 as ar, armor_round1 as am  # noqa: E402
from make_viewer import write_viewer  # noqa: E402
if __name__ == "__main__":
	items = ar.built() + am.built()
	write_viewer(os.path.join(HERE, "preview", "variants", "batch10_viewer.html"), "Arrows and leather wear viewer", items)
	print("wrote viewer")
