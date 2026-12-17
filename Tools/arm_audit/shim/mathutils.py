"""A small numpy stand-in for Blender's mathutils, enough for player_clip_tables.py and solve_replica.py to run outside
Blender (Tools/arm_audit/solve_replica.py). Only the operations those two files use."""
import math

import numpy as np


class Vector:
	__slots__ = ("v",)

	def __init__(self, seq=(0.0, 0.0, 0.0)):
		self.v = np.array(seq.v if isinstance(seq, Vector) else list(seq), dtype=float)

	# access
	x = property(lambda s: float(s.v[0]), lambda s, a: s.v.__setitem__(0, a))
	y = property(lambda s: float(s.v[1]), lambda s, a: s.v.__setitem__(1, a))
	z = property(lambda s: float(s.v[2]), lambda s, a: s.v.__setitem__(2, a))

	def __getitem__(self, i):
		return float(self.v[i])

	def __setitem__(self, i, a):
		self.v[i] = a

	def __iter__(self):
		return iter(float(a) for a in self.v)

	def __len__(self):
		return len(self.v)

	def __repr__(self):
		return f"Vector({tuple(round(float(a), 4) for a in self.v)})"

	# arithmetic
	def __add__(self, o):
		return Vector(self.v + Vector(o).v)

	__radd__ = __add__

	def __sub__(self, o):
		return Vector(self.v - Vector(o).v)

	def __rsub__(self, o):
		return Vector(Vector(o).v - self.v)

	def __mul__(self, k):
		if isinstance(k, Vector):
			return Vector(self.v * k.v)
		return Vector(self.v * float(k))

	__rmul__ = __mul__

	def __truediv__(self, k):
		return Vector(self.v / float(k))

	def __neg__(self):
		return Vector(-self.v)

	def __matmul__(self, o):
		return float(np.dot(self.v, Vector(o).v))

	# geometry
	@property
	def length(self):
		return float(np.linalg.norm(self.v))

	def dot(self, o):
		return float(np.dot(self.v, Vector(o).v))

	def cross(self, o):
		return Vector(np.cross(self.v, Vector(o).v))

	def normalized(self):
		n = np.linalg.norm(self.v)
		return Vector(self.v / n) if n > 0 else Vector(self.v)

	def normalize(self):
		n = np.linalg.norm(self.v)
		if n > 0:
			self.v = self.v / n

	def copy(self):
		return Vector(self.v.copy())

	def lerp(self, o, t):
		return Vector(self.v + (Vector(o).v - self.v) * t)

	def angle(self, o, fallback=None):
		a, b = np.linalg.norm(self.v), np.linalg.norm(Vector(o).v)
		if a == 0 or b == 0:
			if fallback is not None:
				return fallback
			raise ValueError("zero length vector")
		return math.acos(max(-1.0, min(1.0, float(np.dot(self.v, Vector(o).v)) / (a * b))))

	def orthogonal(self):
		x, y, z = (abs(a) for a in self.v)
		other = np.array((1.0, 0.0, 0.0)) if x <= y and x <= z else (np.array((0.0, 1.0, 0.0)) if y <= z else np.array((0.0, 0.0, 1.0)))
		return Vector(np.cross(self.v, other))

	def rotation_difference(self, o):
		a, b = self.normalized().v, Vector(o).normalized().v
		c = float(np.dot(a, b))
		if c < -1 + 1e-9:
			ax = Vector(a).orthogonal().normalized().v
			return Quaternion((0.0, ax[0], ax[1], ax[2]))
		ax = np.cross(a, b)
		q = np.array((1.0 + c, ax[0], ax[1], ax[2]))
		return Quaternion(q / np.linalg.norm(q))

	def to_tuple(self, p=None):
		return tuple(round(float(a), p) if p is not None else float(a) for a in self.v)


class Quaternion:
	__slots__ = ("q",)

	def __init__(self, q=(1.0, 0.0, 0.0, 0.0)):
		self.q = np.array(list(q), dtype=float)

	w = property(lambda self: float(self.q[0]))
	x = property(lambda self: float(self.q[1]))
	y = property(lambda self: float(self.q[2]))
	z = property(lambda self: float(self.q[3]))

	def __neg__(self):
		return Quaternion(-self.q)

	def to_matrix(self):
		w, x, y, z = self.q
		return Matrix(((1 - 2 * (y * y + z * z), 2 * (x * y - w * z), 2 * (x * z + w * y)),
						(2 * (x * y + w * z), 1 - 2 * (x * x + z * z), 2 * (y * z - w * x)),
						(2 * (x * z - w * y), 2 * (y * z + w * x), 1 - 2 * (x * x + y * y))))

	def __matmul__(self, o):
		if isinstance(o, Quaternion):
			w1, x1, y1, z1 = self.q
			w2, x2, y2, z2 = o.q
			return Quaternion((w1 * w2 - x1 * x2 - y1 * y2 - z1 * z2, w1 * x2 + x1 * w2 + y1 * z2 - z1 * y2,
								w1 * y2 - x1 * z2 + y1 * w2 + z1 * x2, w1 * z2 + x1 * y2 - y1 * x2 + z1 * w2))
		return self.to_matrix() @ Vector(o)

	def slerp(self, o, t):
		a, b = self.q, o.q.copy()
		d = float(np.dot(a, b))
		if d < 0:
			b, d = -b, -d
		if d > 0.9995:
			r = a + (b - a) * t
			return Quaternion(r / np.linalg.norm(r))
		th = math.acos(d)
		r = (math.sin((1 - t) * th) * a + math.sin(t * th) * b) / math.sin(th)
		return Quaternion(r)


class Matrix:
	__slots__ = ("m",)

	def __init__(self, rows=None):
		self.m = np.eye(4) if rows is None else np.array([list(Vector(r)) if isinstance(r, Vector) else list(r) for r in rows], dtype=float)

	@staticmethod
	def Rotation(angle, size, axis):
		if isinstance(axis, str):
			axis = {"X": (1, 0, 0), "Y": (0, 1, 0), "Z": (0, 0, 1)}[axis]
		k = Vector(axis).normalized().v
		K = np.array([[0, -k[2], k[1]], [k[2], 0, -k[0]], [-k[1], k[0], 0]])
		r = np.eye(3) + math.sin(angle) * K + (1 - math.cos(angle)) * K @ K
		out = Matrix(r)
		return out.to_4x4() if size == 4 else out

	@staticmethod
	def Translation(v):
		out = Matrix()
		out.m[:3, 3] = Vector(v).v
		return out

	def transposed(self):
		return Matrix(self.m.T)

	def inverted(self):
		return Matrix(np.linalg.inv(self.m))

	def to_3x3(self):
		return Matrix(self.m[:3, :3])

	def to_4x4(self):
		if self.m.shape == (4, 4):
			return Matrix(self.m.copy())
		out = np.eye(4)
		out[:3, :3] = self.m
		return Matrix(out)

	def copy(self):
		return Matrix(self.m.copy())

	@property
	def translation(self):
		return Vector(self.m[:3, 3])

	@translation.setter
	def translation(self, v):
		self.m[:3, 3] = Vector(v).v

	@property
	def col(self):
		return [Vector(self.m[:3, i]) for i in range(self.m.shape[1])]

	def __matmul__(self, o):
		if isinstance(o, Matrix):
			return Matrix(self.m @ o.m)
		v = Vector(o).v
		if self.m.shape == (4, 4):
			return Vector((self.m @ np.append(v, 1.0))[:3])
		return Vector(self.m @ v)

	def to_quaternion(self):
		r = self.m[:3, :3]
		u, _, vt = np.linalg.svd(r)
		r = u @ vt
		t = np.trace(r)
		if t > 0:
			s = math.sqrt(t + 1.0) * 2
			q = (0.25 * s, (r[2, 1] - r[1, 2]) / s, (r[0, 2] - r[2, 0]) / s, (r[1, 0] - r[0, 1]) / s)
		elif r[0, 0] > r[1, 1] and r[0, 0] > r[2, 2]:
			s = math.sqrt(1.0 + r[0, 0] - r[1, 1] - r[2, 2]) * 2
			q = ((r[2, 1] - r[1, 2]) / s, 0.25 * s, (r[0, 1] + r[1, 0]) / s, (r[0, 2] + r[2, 0]) / s)
		elif r[1, 1] > r[2, 2]:
			s = math.sqrt(1.0 + r[1, 1] - r[0, 0] - r[2, 2]) * 2
			q = ((r[0, 2] - r[2, 0]) / s, (r[0, 1] + r[1, 0]) / s, 0.25 * s, (r[1, 2] + r[2, 1]) / s)
		else:
			s = math.sqrt(1.0 + r[2, 2] - r[0, 0] - r[1, 1]) * 2
			q = ((r[1, 0] - r[0, 1]) / s, (r[0, 2] + r[2, 0]) / s, (r[1, 2] + r[2, 1]) / s, 0.25 * s)
		return Quaternion(q)
