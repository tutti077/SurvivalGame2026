"""Shared helpers for the four-sided-face animal generators (Mark's rule: square, angular modelling, never triangles).

Used by create_black_bear.py (v2) and create_lynx.py (v2), on top of create_deer's Builder / Poser / IK.

- ring_angles(n)          section corners starting at the top (90), over the left side (0) to the belly (-90)
- quad_cap(b, ring, ...)  closes a ring with strips of four-sided faces (only its top and bottom end in a triangle)
- loft_quads(b, rings, .) Builder.loft with quad caps
- tuft(...)               one fur clump: a tapered four-sided blade, root sunk into the body
- BodyPoser               create_deer.Poser that also takes "feet_local": a foot target given relative to the leg's root
                          in its body bone's frame, so a lying, rolled or curled body can fold its legs under itself
"""
import math
import bpy
from mathutils import Vector

import create_deer as cd


def ring_angles(n):
	return [90.0 - 360.0 * i / n for i in range(n)]


def quad_cap(b, ring, part, reverse):
	n = len(ring)
	half = n // 2
	faces = []
	for i in range(1, half - 1):
		faces.append((ring[i], ring[i + 1], ring[(n - i - 1) % n], ring[(n - i) % n]))
	faces.append((ring[0], ring[1], ring[n - 1]))
	faces.append((ring[half - 1], ring[half], ring[half + 1]))
	for f in faces:
		face = b.bm.faces.new(f[::-1] if reverse else f)
		face[b.part] = part


def loft_quads(b, rings, part, cap0=True, cap1=True):
	vs = [[b.bm.verts.new(p) for p in r] for r in rings]
	k = len(rings[0])
	for a, c in zip(vs, vs[1:]):
		for i in range(k):
			f = b.bm.faces.new((a[i], a[(i + 1) % k], c[(i + 1) % k], c[i]))
			f[b.part] = part
	if cap0:
		quad_cap(b, vs[0], part, reverse=True)
	if cap1:
		quad_cap(b, vs[-1], part, reverse=False)


def tuft(b, base, normal, hair, size, length, part, rng=None, flat=1.0):
	"""Fur clump laid along the coat: four-sided root (sunk a little into the body), mid and flat tip; all faces
	four-sided. flat < 1 makes it rounder (a pencil tuft), > 1 a broader blade."""
	n = normal.normalized()
	h = hair.normalized()
	t1 = h - n * h.dot(n)
	if t1.length < 1e-4:
		t1 = n.orthogonal()
	t1.normalize()
	t2 = n.cross(t1).normalized()
	c = base - n * min(0.012, size * 0.4)
	root = [c - t2 * size * flat, c + n * size * 0.35, c + t2 * size * flat, c - n * size * 0.25]
	if rng is not None:
		root = [q + Vector((rng.uniform(-1, 1), rng.uniform(-1, 1), rng.uniform(-1, 1))) * size * 0.08 for q in root]
	midc = base + h * length * 0.5 + n * size * 0.1
	mid = [midc - t2 * size * 0.75 * flat, midc + n * size * 0.28, midc + t2 * size * 0.75 * flat, midc - n * size * 0.18]
	tipc = base + h * length
	tip = [tipc - t2 * size * 0.35 * flat, tipc + n * size * 0.10, tipc + t2 * size * 0.35 * flat, tipc - n * size * 0.08]
	loft_quads(b, [root, mid, tip], part, cap0=False, cap1=True)


class BodyPoser(cd.Poser):
	"""Poser + "feet_local": {leg: Vector} = foot target relative to the leg root, in the rest frame of the leg's body
	bone (spine for the forelegs, pelvis for the hind), carried along with however that bone is posed. "feet" (absolute,
	armature space) still wins for a leg that has both."""

	def apply(self, pose):
		local = pose.get("feet_local")
		if not local:
			return super().apply(pose)
		for pb in self.rig.pose.bones:
			pb.rotation_quaternion = cd.Quaternion()
			pb.location = Vector()
		for bn, q in pose.get("rot", {}).items():
			pb = self.rig.pose.bones[bn]
			pb.rotation_quaternion = cd.local_quat(pb, q)
		pl = pose.get("pelvis_loc", Vector())
		pbp = self.rig.pose.bones["pelvis"]
		pbp.location = pbp.bone.matrix_local.to_3x3().inverted() @ pl
		bpy.context.view_layer.update()
		feet = dict(pose.get("feet", {}))
		for key, off in local.items():
			if key in feet:
				continue
			up, _, _, body = self.legs[key]
			P = self.rig.pose.bones[up].head.copy()
			pbb = self.rig.pose.bones[body]
			R = pbb.matrix.to_3x3() @ pbb.bone.matrix_local.to_3x3().inverted()
			feet[key] = P + R @ off
		pose = dict(pose)
		pose["feet"] = feet
		pose.pop("feet_local", None)
		return super().apply(pose)


SOFT_SHADE = 0.4     # 0 = flat four-sided facets, 1 = fully smooth; Mark 2026-12-24: the bear read "like it's from Minecraft"


def soft_normals(obj, k=SOFT_SHADE):
	"""Each corner's normal is part its four-sided face's (diagonal cross, so a slightly twisted quad stays one facet),
	part its vertex's: the facets still read, but the body no longer looks built from boxes."""
	me = obj.data
	for p in me.polygons:
		p.use_smooth = True
	vn = [v.normal.copy() for v in me.vertices]
	out = []
	for p in me.polygons:
		vs = [me.vertices[i].co for i in p.vertices]
		if len(vs) == 4:
			fn = (vs[2] - vs[0]).cross(vs[3] - vs[1]).normalized()
			if fn.dot(p.normal) < 0.0:
				fn = -fn
		else:
			fn = p.normal.copy()
		for vi in p.vertices:
			out.append((fn * (1.0 - k) + vn[vi] * k).normalized()[:])
	me.normals_split_custom_set(out)


def pack_tight(obj):
	"""Re-pack the smart-project islands (rotated, concave) so a small texture can hold 256 texels per metre
	(moved here from create_badger.py on 2026-12-24, when the badger was rewritten)."""
	bpy.ops.object.select_all(action="DESELECT")
	obj.select_set(True)
	bpy.context.view_layer.objects.active = obj
	bpy.ops.object.mode_set(mode="EDIT")
	bpy.ops.mesh.select_all(action="SELECT")
	bpy.ops.uv.select_all(action="SELECT")
	bpy.ops.uv.pack_islands(rotate=True, margin=0.003, shape_method="CONCAVE")
	bpy.ops.object.mode_set(mode="OBJECT")
