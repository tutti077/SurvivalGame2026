"""Batch of 10, round 4 viewer: the wood and flint arrows as approved, the fire arrow with the torch's 3D flame on its rag,
and round 4 of the leather wear and the scrap knuckles. Run: python Tools/item_models/batch10_round4_view.py"""
import os, sys
HERE = os.path.dirname(os.path.abspath(__file__)); sys.path.insert(0, HERE)
import quadkit  # noqa: E402
import arrows_round1 as ar, armor_round4 as am  # noqa: E402
import torch_flame_volume as fv  # noqa: E402
import fire_sheet as fs  # noqa: E402
from make_viewer import write_viewer  # noqa: E402
if __name__ == "__main__":
	arrows = ar.built()
	items = [arrows[1], arrows[0], arrows[2]] + am.built()
	import numpy as np
	hm = items[4][1]; hm.tris = hm.tris[..., [2, 0, 1]]                                 # the headdress stood up as worn (its z up)
	if getattr(hm, "vertex_normals", None) is not None: hm.vertex_normals = hm.vertex_normals[..., [2, 0, 1]]
	fm = items[0][1]; lo, hi = fm.bounds(); cx = (lo[0] + hi[0]) / 2
	r0, r1 = ar.L - 0.12 - 0.034, ar.L - 0.12 + 0.034
	geo = dict(bed=r0 + 0.007 - cx, headLo=r0 - cx, headHi=r1 - cx, headR=0.0150, stickR=ar.R, height=0.24, rmax=0.034)
	out = os.path.join(HERE, "preview", "variants", "batch10_round4_viewer.html")
	write_viewer(out, "Arrows, leather wear and scrap knuckles viewer", items)
	fs.add_sheet_fire(out, [dict(idx=0, centre=(r0 + r1) / 2 - cx, half=(r1 - r0) / 2, radius=0.0150, height=0.26, fly=True)])   # the arrow speeding up from rest to 45 m/s
	print("wrote viewer")
