"""Ascendant Hauler (draft from the name and the design doc's list, 2026-12-24): a heavy carrier unit on the patrol robot's
frame (its prefab is scaled 1.3). Dull green-grey plates with orange hazard trim, an amber visor, a broad shoulder yoke, a
cargo rack on the back with two crates, clamp blocks on the forearms, heavier feet, no antenna. Role I assumed: slow and
tough, carries supplies between Ascendant sites, rams and slams when attacked. Reuses create_patrol_bot.py.

	blender -b --python Blender/scripts/create_hauler_bot.py [-- render <dir>]
"""
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import create_patrol_bot as pb  # noqa: E402
from create_patrol_bot import V, X, Y, Z, limb, ball, box, ring_box, SHELL, DARK, GLOW, ACCENT  # noqa: E402

pb.NAME = "hauler_body_v1"
pb.REL = "models/entity/hauler_body"
pb.OUT = os.path.join(pb.REPO, "Assets", *pb.REL.split("/"))
pb.ANTENNA = False
pb.C_SHELL = (126, 136, 116)
pb.C_SHELL_SHADE = (98, 108, 90)
pb.C_LINE = (52, 56, 50)
pb.C_GLOW = (255, 176, 60)
pb.C_GLOW_CORE = (255, 232, 180)
pb.C_ACCENT = (226, 112, 32)


def hauler_parts(m, lod, n):
	# the yoke: a broad plate over both shoulders
	m.loft([ring_box(V(0, 0.010, 1.440), Z, Y, 0.250, 0.110, 0.120, n), ring_box(V(0, 0.010, 1.500), Z, Y, 0.245, 0.105, 0.115, n),
			ring_box(V(0, 0.010, 1.530), Z, Y, 0.170, 0.080, 0.090, n)], SHELL, "chest")
	for s in (1, -1):
		box(m, V(0.230 * s, -0.020, 1.505), (0.030, 0.090, 0.022), ACCENT, "chest")
	# the cargo rack on the back: a frame and two crates
	for x in (0.150, -0.150):
		limb(m, V(x, 0.140, 1.000), V(x, 0.140, 1.560), [0.014, 0.014], DARK, "chest", 4)
	for z in (1.020, 1.300, 1.540):
		limb(m, V(0.150, 0.140, z), V(-0.150, 0.140, z), [0.012, 0.012], DARK, "chest", 4)
	box(m, V(0, 0.235, 1.150), (0.150, 0.090, 0.110), ACCENT, "chest", ax=Z, up=Y)
	box(m, V(0.020, 0.225, 1.395), (0.120, 0.080, 0.085), ACCENT, "chest", ax=Z, up=Y)
	# clamp blocks over the forearms and heavier feet
	for s, t in ((1, "l"), (-1, "r")):
		el, wr = V(0.364 * s, 0.042, 1.168), V(0.527 * s, -0.027, 1.001)
		box(m, el.lerp(wr, 0.62), (0.060, 0.062, 0.070), SHELL, f"forearm_{t}", ax=(wr - el).normalized(), up=Y)
		box(m, V(0.130 * s, -0.030, 0.035), (0.064, 0.100, 0.035), DARK, f"foot_{t}")


pb.EXTRAS.append(hauler_parts)

if __name__ == "__main__":
	argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
	pb.main(render_dir=argv[1] if len(argv) > 1 and argv[0] == "render" else None)
