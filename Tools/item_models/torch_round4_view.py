"""Torch round 4 viewer: the 3D flame (torch_flame_volume.py) wrapped round the round 1 torch, standing 10 % up the head,
speeding up as it climbs. Run: python Tools/item_models/torch_round4_view.py"""
import os, sys
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import quadkit  # noqa: E402
import torch_claws_round1 as tc  # noqa: E402
import torch_flame_volume as fv  # noqa: E402
from make_viewer import write_viewer  # noqa: E402

tm, tt, fire = tc.torch(); quadkit.panelize(tm, quiet=True)
lo, hi = tm.bounds(); cx = (lo[0] + hi[0]) / 2
geo = dict(bed=fire["bed"] - cx, headLo=tc.HEAD0 - cx, headHi=hi[0] - cx, headR=0.0335, stickR=tc.R_HANDLE)
out = os.path.join(HERE, "preview", "variants", "torch_flame_viewer.html")
write_viewer(out, "Torch flame viewer", [("Moving around (demo)", tm, tt), ("Standing", tm, tt), ("Sprinting sideways", tm, tt)])
fv.add_volume_fire(out, [dict(geo, idx=0, demo=True), dict(geo, idx=1), dict(geo, idx=2, vel=[7.0, 0.0])])   # vel: the player's horizontal velocity (m/s)
print("wrote", out)
