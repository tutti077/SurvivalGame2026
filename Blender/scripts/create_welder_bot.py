"""Ascendant Welder (draft from the name and the design doc's list, 2026-12-24): a repair unit on the patrol robot's frame.
Hazard-yellow plates, a dark welding mask over the visor, a cutting torch along the right forearm with a blue flame, two gas
tanks on the back with a hose to the torch, no antenna. Role I assumed: it repairs damaged robots and burns players at close
range with the torch. Reuses create_patrol_bot.py (same skeleton, clips, export); only the parts, colours and names differ.

	blender -b --python Blender/scripts/create_welder_bot.py [-- render <dir>]
"""
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import create_patrol_bot as pb  # noqa: E402
from create_patrol_bot import V, Y, Z, limb, ball, box, ring_box, SHELL, DARK, GLOW, ACCENT  # noqa: E402

pb.NAME = "welder_body_v1"
pb.REL = "models/entity/welder_body"
pb.OUT = os.path.join(pb.REPO, "Assets", *pb.REL.split("/"))
pb.ANTENNA = False
pb.C_SHELL = (226, 178, 48)
pb.C_SHELL_SHADE = (184, 140, 34)
pb.C_LINE = (40, 38, 36)
pb.C_GLOW = (96, 170, 255)
pb.C_GLOW_CORE = (220, 240, 255)
pb.C_ACCENT = (36, 34, 32)


def welder_parts(m, lod, n):
	# the welding mask: a dark plate hinged over the visor slit
	m.loft([ring_box(V(0, -0.118, 1.672), Y, Z, 0.092, 0.050, 0.050, n, 0.8), ring_box(V(0, -0.132, 1.668), Y, Z, 0.088, 0.046, 0.046, n, 0.8)],
		   DARK, "head")
	m.loft([ring_box(V(0, -0.134, 1.676), Y, Z, 0.060, 0.010, 0.010, n, 0.6), ring_box(V(0, -0.140, 1.676), Y, Z, 0.056, 0.008, 0.008, n, 0.6)],
		   GLOW, "head")
	for s in (1, -1):
		ball(m, V(0.100 * s, -0.080, 1.700), 0.014, ACCENT, "head", 4)
	# the torch along the right forearm: a body, a nozzle out past the fist, a flame
	el, wr = V(-0.364, 0.042, 1.168), V(-0.527, -0.027, 1.001)
	d = (wr - el).normalized()
	up = V(0, 0, 1)
	limb(m, el.lerp(wr, 0.30) + up * 0.050, wr + d * 0.06 + up * 0.050, [0.026, 0.030, 0.024], SHELL, "forearm_r", n)
	limb(m, wr + d * 0.06 + up * 0.050, wr + d * 0.20 + up * 0.040, [0.012, 0.010, 0.008], DARK, "forearm_r", max(4, n // 2))
	if lod <= 2:
		limb(m, wr + d * 0.20 + up * 0.040, wr + d * 0.30 + up * 0.036, [0.014, 0.010, 0.002], GLOW, "forearm_r", 4)
	# gas tanks on the back and a hose over the right shoulder
	for x in (0.060, -0.060):
		limb(m, V(x, 0.165, 1.150), V(x, 0.165, 1.430), [0.040, 0.046, 0.046, 0.040], ACCENT, "chest", n)
		ball(m, V(x, 0.165, 1.440), 0.022, DARK, "chest", 4)
	if lod <= 2:
		limb(m, V(-0.060, 0.170, 1.450), V(-0.200, 0.090, 1.500), [0.009, 0.009], DARK, "chest", 4)
		limb(m, V(-0.200, 0.090, 1.500), V(-0.300, 0.060, 1.300), [0.009, 0.009], DARK, "upperarm_r", 4)


pb.EXTRAS.append(welder_parts)

if __name__ == "__main__":
	argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
	pb.main(render_dir=argv[1] if len(argv) > 1 and argv[0] == "render" else None)
