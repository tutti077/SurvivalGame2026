"""Torch round 3 viewer: the shader flame (torch_flame_shader.py) on the round 1 torch, standing 10 % up the head, at the
'full fire' size and pace - with a calmer and a livelier pace to compare.
Run: python Tools/item_models/torch_round3_view.py"""
import os, sys
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import quadkit  # noqa: E402
import torch_claws_round1 as tc  # noqa: E402
import torch_flame_shader as fs  # noqa: E402
from make_viewer import write_viewer  # noqa: E402

tm, tt, fire = tc.torch(); quadkit.panelize(tm, quiet=True)
lo, hi = tm.bounds(); bed = fire["bed"] - (lo[0] + hi[0]) / 2
out = os.path.join(HERE, "preview", "variants", "torch_flame_viewer.html")
write_viewer(out, "Torch flame viewer", [("Base 1.5x, middle 4x, tip 6x", tm, tt), ("Base 1x, middle 4x, tip 6x", tm, tt), ("Base 2x, middle 4x, tip 6x", tm, tt)])
fs.add_shader_fire(out, [dict(idx=0, bed=bed, height=0.48, width=0.10, v=[1.5, 4.0, 6.0]), dict(idx=1, bed=bed, height=0.48, width=0.10, v=[1.0, 4.0, 6.0]),
						 dict(idx=2, bed=bed, height=0.48, width=0.10, v=[2.0, 4.0, 6.0])])
print("wrote", out)
