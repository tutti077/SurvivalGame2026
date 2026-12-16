"""Stand-in for Blender/scripts/create_player_model.py outside Blender: only the rig constants the clip tables and
Tools/arm_audit/solve_replica.py read. Keep these equal to the real file's."""
from mathutils import Vector

FPS = 30
SIDES = (("l", 1.0), ("r", -1.0))


def V(x, y, z):
	return Vector((x, y, z))


def mx(v, s):
	return Vector((v[0] * s, v[1], v[2]))


SHOULDER = V(0.190, 0.02, 1.40)
ELBOW = V(0.364, 0.042, 1.168)
WRIST = V(0.527, -0.027, 1.001)
