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
	c = (lo + hi) / 2                                                     # the viewer centres each model on its bounds
	gl = lambda x, y, z: [x - c[0], -(z - c[2]), (y - c[1])]              # model point -> the viewer's frame (x, z, -y)
	import torch_claws_round1 as tc
	tm, tt, _ = tc.torch(); quadkit.panelize(tm, quiet=True); quadkit.smooth(tm, crease_deg=60)
	items.append(("Torch (sheet fire)", tm, tt)); write_viewer(out, "Arrows, leather wear and scrap knuckles viewer", items)
	tlo, thi = tm.bounds(); tcc = (tlo + thi) / 2
	tgl = lambda x, y, z: [x - tcc[0], -(z - tcc[2]), (y - tcc[1])]
	fs.add_sheet_fire(out, [dict(idx=0, centre=gl((r0 + r1) / 2, 0, 0), half=(r1 - r0) / 2 + 0.002, radius=0.0165, stick=0.0068, height=0.26, fly=True),
							dict(idx=len(items) - 1, centre=tgl((tc.HEAD0 + thi[0]) / 2 + 0.01, 0, 0), half=(thi[0] - tc.HEAD0) / 2 + 0.004, radius=0.0365, pw=5.0,
								 stick=tc.R_HANDLE + 0.002, height=0.46, walk=True, maxBend=0.18)])
	print("wrote viewer")
