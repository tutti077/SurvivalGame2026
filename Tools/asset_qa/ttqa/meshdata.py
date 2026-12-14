"""MeshData - the one mesh shape every check reads, whether it came from an OBJ on disk or from Blender.

Units are metres, Z up. `topology` says how far the vertex list can be trusted:
  "real"  vertices are shared between faces (a Blender mesh): coincident vertices are a defect
  "soup"  every face owns its corners (Tools/item_models OBJs): coincident vertices are how the file is written
Checks always work on the welded mesh (corners at the same place are one corner), so both read the same.
"""
import os
import numpy as np

WELD = 1e-5        # metres: corners closer than this are the same corner


class MeshData:
	def __init__(self, name, verts, faces, face_uvs=None, face_mat=None, materials=None, source="", topology="real"):
		self.name = name
		self.verts = np.asarray(verts, float).reshape(-1, 3)
		self.faces = [np.asarray(f, int) for f in faces]
		self.face_uvs = None if face_uvs is None else [np.asarray(u, float).reshape(-1, 2) for u in face_uvs]
		self.face_mat = np.zeros(len(self.faces), int) if face_mat is None else np.asarray(face_mat, int)
		self.materials = list(materials or [])
		self.source = source
		self.topology = topology
		self.bone_names = []       # deform bones
		self.weights = None        # (verts, bones) float, or None for an unrigged mesh
		self.texture = None        # path of the colour texture, if known
		self.tex_size = None       # (w, h) px
		self._c = {}

	# ---- derived, cached
	def welded(self):
		"""(id per vertex, number of distinct places)"""
		if "weld" not in self._c:
			if len(self.verts) == 0:
				self._c["weld"] = (np.zeros(0, int), 0)
			else:
				q = np.round(self.verts / WELD).astype(np.int64)
				_, inv = np.unique(q, axis=0, return_inverse=True)
				inv = np.asarray(inv).reshape(-1)
				self._c["weld"] = (inv, int(inv.max()) + 1)
		return self._c["weld"]

	def tris(self):
		"""Fan triangulation: (tri vertex ids (T,3), face of each tri (T,), tri uvs (T,3,2) or None)"""
		if "tris" not in self._c:
			t, tf, tu = [], [], []
			for fi, f in enumerate(self.faces):
				for k in range(1, len(f) - 1):
					t.append((f[0], f[k], f[k + 1])); tf.append(fi)
					if self.face_uvs is not None:
						u = self.face_uvs[fi]; tu.append((u[0], u[k], u[k + 1]))
			t = np.array(t, int).reshape(-1, 3)
			self._c["tris"] = (t, np.array(tf, int), np.array(tu, float).reshape(-1, 3, 2) if self.face_uvs is not None else None)
		return self._c["tris"]

	def tri_pos(self):
		return self.verts[self.tris()[0]] if len(self.faces) else np.zeros((0, 3, 3))

	def bounds(self):
		if len(self.verts) == 0:
			return np.zeros(3), np.zeros(3)
		used = np.unique(np.concatenate(self.faces)) if self.faces else np.arange(len(self.verts))
		p = self.verts[used]
		return p.min(0), p.max(0)


def load_obj(path, y_up=True):
	"""Read a Wavefront OBJ. y_up: the file is written Y-up / -Z-forward (Blender's OBJ convention, and what
	Tools/item_models writes); it is turned back to Z-up."""
	v, vt, faces, fuv, fmat, mats = [], [], [], [], [], []
	cur = 0
	has_uv = True
	with open(path, "r", encoding="utf8", errors="replace") as f:
		for line in f:
			if line.startswith("v "):
				p = line.split(); v.append((float(p[1]), float(p[2]), float(p[3])))
			elif line.startswith("vt "):
				p = line.split(); vt.append((float(p[1]), float(p[2])))
			elif line.startswith("usemtl "):
				m = line[7:].strip()
				if m not in mats:
					mats.append(m)
				cur = mats.index(m)
			elif line.startswith("f "):
				vi, ti = [], []
				for c in line.split()[1:]:
					s = c.split("/")
					i = int(s[0]); vi.append(i - 1 if i > 0 else len(v) + i)
					if len(s) > 1 and s[1]:
						j = int(s[1]); ti.append(j - 1 if j > 0 else len(vt) + j)
				if len(vi) < 3:
					continue
				faces.append(vi); fmat.append(cur)
				if len(ti) == len(vi):
					fuv.append([vt[j] for j in ti])
				else:
					has_uv = False; fuv.append([(0.0, 0.0)] * len(vi))
	V = np.array(v, float).reshape(-1, 3)
	if y_up and len(V):
		V = np.stack([V[:, 0], -V[:, 2], V[:, 1]], axis=1)
	name = os.path.splitext(os.path.basename(path))[0]
	soup = len(V) > 0 and len(V) >= sum(len(f) for f in faces)      # every face owns its corners
	return MeshData(name, V, faces, fuv if (has_uv and vt) else None, fmat, mats or [name], source=path,
					topology="soup" if soup else "real")
