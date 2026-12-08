"""The "no visible triangles" rule (see MODEL_RULES.md), as a tool.
panelize(mesh, tex_size) pairs a mesh's triangles into four-sided panels, gives both halves of a panel the same normal
(mesh.face_normals - the viewer shades with it) and reports what breaks the rule."""
import numpy as np


def panelize(mesh, tex_size=(256, 256), quiet=False, name=""):
	T, UV = mesh.tris, mesh.uv
	n = len(T)
	cr = np.cross(T[:, 1] - T[:, 0], T[:, 2] - T[:, 0])
	area = np.linalg.norm(cr, axis=1) / 2
	nrm = cr / np.maximum(np.linalg.norm(cr, axis=1), 1e-20)[:, None]
	keys = {}
	vid = np.zeros((n, 3), int)
	for i in range(n):
		for k in range(3):
			vid[i, k] = keys.setdefault(tuple(np.round(T[i, k] * 2e5).astype(np.int64)), len(keys))
	edges = {}
	for i in range(n):
		for k in range(3):
			a, b = vid[i, k], vid[i, (k + 1) % 3]
			edges.setdefault((min(a, b), max(a, b)), []).append((i, k))
	cand = []
	for (a, b), lst in edges.items():
		for x in range(len(lst)):
			for y in range(x + 1, len(lst)):
				(i, ki), (j, kj) = lst[x], lst[y]
				ui = {vid[i, ki]: UV[i, ki], vid[i, (ki + 1) % 3]: UV[i, (ki + 1) % 3]}
				uj = {vid[j, kj]: UV[j, kj], vid[j, (kj + 1) % 3]: UV[j, (kj + 1) % 3]}
				if any(np.abs(ui[v] - uj[v]).max() > 1e-5 for v in ui):
					continue                                            # the texture breaks across this edge: not one panel
				ang = np.degrees(np.arccos(np.clip(nrm[i] @ nrm[j], -1, 1)))
				if ang > (75 if (j == i + 1 and i % 2 == 0) else 40):   # a panel written as two triangles in a row may fold more (a rolled rim)
					continue
				ln = np.linalg.norm(T[i, ki] - T[i, (ki + 1) % 3])
				longest = all(ln >= np.linalg.norm(T[t, q] - T[t, (q + 1) % 3]) - 1e-9 for t in (i, j) for q in range(3))
				cand.append((ang + (0 if longest else 8), ang, i, j))
	cand.sort(key=lambda c: c[0])
	mate = -np.ones(n, int); twist = np.zeros(n)
	built = {(i, j): ang for _, ang, i, j in cand if j == i + 1 and i % 2 == 0}
	for (i, j), ang in built.items():                       # panels are written out as two triangles in a row: take those first
		mate[i], mate[j] = j, i; twist[i] = twist[j] = ang
	for _, ang, i, j in cand:
		if mate[i] < 0 and mate[j] < 0:
			mate[i], mate[j] = j, i; twist[i] = twist[j] = ang
	fn = nrm.copy()
	for i in range(n):
		j = mate[i]
		if j > i:
			v = nrm[i] * area[i] + nrm[j] * area[j]
			fn[i] = fn[j] = v / max(np.linalg.norm(v), 1e-20)
	# a triangle left over is harmless only if it lies flat against a neighbour with the texture running on (or the same
	# flat colour): then it is part of one flat polygon and cannot be seen as a triangle
	alone = []
	for i in np.where(mate < 0)[0]:
		if area[i] < 1e-10:
			continue
		ok = False
		for k in range(3):
			a, b = vid[i, k], vid[i, (k + 1) % 3]
			for j, kj in edges[(min(a, b), max(a, b))]:
				if j == i: continue
				flat_col = np.ptp(UV[i], axis=0).max() < 1e-6 and np.ptp(UV[j], axis=0).max() < 1e-6 and np.abs(UV[i, 0] - UV[j, 0]).max() < 1e-6
				uj = {vid[j, kj]: UV[j, kj], vid[j, (kj + 1) % 3]: UV[j, (kj + 1) % 3]}
				cont = all(np.abs(uj[v] - UV[i, q]).max() < 1e-5 for q in (k, (k + 1) % 3) for v in [vid[i, q]])
				if (flat_col or cont) and nrm[i] @ nrm[j] > 0.9998:
					ok = True
		if not ok:
			alone.append(i)
	# whole pixels: a panel's four texture corners form an axis-aligned rectangle on pixel boundaries
	W, H = tex_size
	panels = whole = 0
	for i in range(n):
		j = mate[i]
		if j > i:
			panels += 1
			px = np.concatenate([UV[i], UV[j]]) * np.array([W, H])
			xs, ys = np.unique(np.round(px[:, 0], 3)), np.unique(np.round(px[:, 1], 3))
			if len(xs) <= 2 and len(ys) <= 2 and np.abs(px - np.round(px)).max() < 0.02:
				whole += 1
	mesh.face_normals = fn
	rep = dict(tris=n, panels=panels, twisted=int(((twist > 2.0) & (mate > np.arange(n))).sum()), max_twist=round(float(twist.max()) if n else 0, 1),
			   standalone=len(alone), whole_pixel_panels=whole, alone_idx=alone)
	if not quiet:
		print(f"{name or 'model'}: {n} triangles = {panels} panels + {n - 2 * panels} others; standalone triangles {len(alone)}; "
			  f"panels twisted over 2 deg {rep['twisted']} (worst {rep['max_twist']}); panels on whole pixels {whole}/{panels}")
	return rep


# ---------------------------------------------------------------- building blocks that obey the rule
def skin(g, ux, vy):
	"""Panels between consecutive rings. g: (rings, cols + 1, 3) with the last column repeating the first; ux: the
	texture column (px) of each ring; vy: the texture row (px) of each column. Every panel gets the rectangle
	ux[i]..ux[i+1] by vy[j]..vy[j+1] - whole pixels if those are whole numbers. Returns (tris, uv in px)."""
	g = np.asarray(g, float); tris, uvs = [], []
	for i in range(g.shape[0] - 1):
		mid = (g[i, :-1].mean(0) + g[i + 1, :-1].mean(0)) / 2
		for j in range(g.shape[1] - 1):
			q = [g[i, j], g[i, j + 1], g[i + 1, j + 1], g[i + 1, j]]
			uv = [(ux[i], vy[j]), (ux[i], vy[j + 1]), (ux[i + 1], vy[j + 1]), (ux[i + 1], vy[j])]
			_quad(q, uv, sum(q) / 4 - mid, tris, uvs)
	return np.array(tris), np.array(uvs, float)


def cap(ring, outward, centre_px, ppm, e1, e2):
	"""A flat end: the polygon cut into four-sided strips (even number of corners), the texture laid flat across the
	whole cut at ppm px/m around centre_px - one continuous picture, so the strips cannot be told apart."""
	ring = np.asarray(ring, float); m = len(ring); c = ring.mean(0); tris, uvs = [], []
	assert m % 2 == 0, "a cap needs an even number of corners to be all four-sided"
	px = lambda p: (centre_px[0] + (p - c) @ np.asarray(e1, float) * ppm, centre_px[1] + (p - c) @ np.asarray(e2, float) * ppm)
	for j in range(m // 2 - 1):
		q = [ring[j], ring[j + 1], ring[m - 2 - j], ring[m - 1 - j]]
		_quad(q, [px(p) for p in q], np.asarray(outward, float), tris, uvs)
	return np.array(tris), np.array(uvs, float)


def _quad(q, uv, out, tris, uvs):
	"""Write one panel as two triangles, facing `out`, split along whichever diagonal leaves its two halves most nearly flat."""
	q = [np.asarray(p, float) for p in q]; uv = list(uv)
	if np.dot(np.cross(q[1] - q[0], q[2] - q[0]) + np.cross(q[2] - q[0], q[3] - q[0]), out) < 0:
		q, uv = [q[0], q[3], q[2], q[1]], [uv[0], uv[3], uv[2], uv[1]]
	unit = lambda v: v / max(np.linalg.norm(v), 1e-20)
	flat = lambda a, b, c, d: unit(np.cross(b - a, c - a)) @ unit(np.cross(c - a, d - a))
	if flat(q[1], q[2], q[3], q[0]) > flat(q[0], q[1], q[2], q[3]) + 1e-9:
		q, uv = q[1:] + q[:1], uv[1:] + uv[:1]
	tris += [[q[0], q[1], q[2]], [q[0], q[2], q[3]]]; uvs += [[uv[0], uv[1], uv[2]], [uv[0], uv[2], uv[3]]]


def to_mesh(parts, tex_size=(256, 256)):
	"""parts: list of (tris, uv px). One Mesh with .uv set (v flipped for the image)."""
	from itemgen.mesh import Mesh
	t = np.concatenate([p[0] for p in parts]); u = np.concatenate([p[1] for p in parts])
	m = Mesh(t, np.zeros(len(t), int))
	m.uv = np.stack([u[..., 0] / tex_size[0], 1 - u[..., 1] / tex_size[1]], -1)
	return m


def smooth(mesh, crease_deg=180.0):
	"""Rounded shading: every corner takes the average direction of the faces that meet there (area-weighted), so a
	rounded shape shades as one continuous surface. Faces that meet at more than crease_deg stay sharp. Sets mesh.vertex_normals."""
	T = mesh.tris
	cr = np.cross(T[:, 1] - T[:, 0], T[:, 2] - T[:, 0])
	fn = cr / np.maximum(np.linalg.norm(cr, axis=1), 1e-20)[:, None]
	acc = {}
	keys = [[tuple(np.round(T[i, k] * 2e5).astype(np.int64)) for k in range(3)] for i in range(len(T))]
	for i in range(len(T)):
		for k in range(3):
			acc.setdefault(keys[i][k], []).append(i)
	cos_c = np.cos(np.radians(crease_deg))
	vn = np.zeros_like(T)
	for i in range(len(T)):
		for k in range(3):
			v = np.zeros(3)
			for j in acc[keys[i][k]]:
				if fn[i] @ fn[j] >= cos_c - 1e-9:
					v += cr[j]
			vn[i, k] = v / max(np.linalg.norm(v), 1e-20)
	mesh.vertex_normals = vn
	return mesh


# ---------------------------------------------------------------- no corner sticks out on its own (MODEL_RULES.md, rule 5)
def _welded(mesh):
	T = mesh.tris
	ids = {}; vid = np.zeros((len(T), 3), int)
	for i in range(len(T)):
		for k in range(3):
			vid[i, k] = ids.setdefault(tuple(np.round(T[i, k] * 2e5).astype(np.int64)), len(ids))
	pos = np.zeros((len(ids), 3))
	pos[vid.reshape(-1)] = T.reshape(-1, 3)
	return pos, vid


def peaks(mesh, limit_deg=40.0):
	"""Corners that stick out on their own. A corner's sharpness is how far the faces round it fall short of lying flat
	(360 degrees minus the angles that meet there): 0 on a flat face, 90 for the corner of a box. Returns (sharpness in
	degrees per welded corner, positions, indices of the convex ones over the limit)."""
	pos, vid = _welded(mesh)
	T = pos[vid]
	ang = np.zeros(len(pos)); nsum = np.zeros((len(pos), 3)); nb = [set() for _ in pos]
	cr = np.cross(T[:, 1] - T[:, 0], T[:, 2] - T[:, 0])
	for i in range(len(T)):
		if np.linalg.norm(cr[i]) < 1e-14: continue
		for k in range(3):
			a, b, c = T[i, k], T[i, (k + 1) % 3], T[i, (k + 2) % 3]
			u, v = b - a, c - a
			ang[vid[i, k]] += math.acos(np.clip(u @ v / max(np.linalg.norm(u) * np.linalg.norm(v), 1e-20), -1, 1))
			nsum[vid[i, k]] += cr[i]
			nb[vid[i, k]].update((vid[i, (k + 1) % 3], vid[i, (k + 2) % 3]))
	sharp = np.degrees(2 * math.pi - ang)
	out = []
	for v in range(len(pos)):
		if sharp[v] > limit_deg and nb[v]:
			mean = pos[list(nb[v])].mean(0)
			if (pos[v] - mean) @ nsum[v] > 0:                # it points outward (a dent is not a corner sticking out)
				out.append(v)
	return sharp, pos, out, vid, nb


def settle_peaks(mesh, limit_deg=40.0, rounds=60):
	"""Pull every corner that sticks out back toward its neighbours, a little at a time, until none is sharper than the
	limit - so the furthest any part of the shape reaches is a face, never a lone corner. Texture rectangles are untouched."""
	import math as _m
	start = None
	for _ in range(rounds):
		sharp, pos, bad, vid, nb = peaks(mesh, limit_deg)
		if start is None: start = len(bad)
		if not bad: break
		for v in bad:
			pos[v] = pos[v] * 0.75 + pos[list(nb[v])].mean(0) * 0.25
		mesh.tris = pos[vid]
	sharp, pos, bad, vid, nb = peaks(mesh, limit_deg)
	return start, len(bad), float(sharp.max())


import math  # noqa: E402  (used by peaks)


def grid_cap(ring, out, origin_px, cell_px, dome=0.0, up=(1.0, 0.0, 0.0)):
	"""Close an opening of 4k corners with a k x k grid of four-sided faces (no big many-sided face). The ring's corners
	k apart become the grid's four corners; the inside is filled smoothly from the edges (a Coons patch) and raised by
	`dome` (m) at the middle along `up`. Each face takes a cell_px square of texture from origin_px."""
	ring = np.asarray(ring, float); m = len(ring)
	assert m % 4 == 0, "a grid cap needs the corner count to be a multiple of 4"
	k = m // 4
	B = {}
	for i in range(k + 1): B[(i, 0)] = ring[i % m]
	for j in range(k + 1): B[(k, j)] = ring[(k + j) % m]
	for i in range(k + 1): B[(k - i, k)] = ring[(2 * k + i) % m]
	for j in range(k + 1): B[(0, k - j)] = ring[(3 * k + j) % m]
	P = np.zeros((k + 1, k + 1, 3))
	c00, c10, c11, c01 = B[(0, 0)], B[(k, 0)], B[(k, k)], B[(0, k)]
	for i in range(k + 1):
		for j in range(k + 1):
			if (i, j) in B and (i in (0, k) or j in (0, k)):
				P[i, j] = B[(i, j)]; continue
			u, v = i / k, j / k
			P[i, j] = ((1 - v) * B[(i, 0)] + v * B[(i, k)] + (1 - u) * B[(0, j)] + u * B[(k, j)]
					   - ((1 - u) * (1 - v) * c00 + u * (1 - v) * c10 + u * v * c11 + (1 - u) * v * c01))
			P[i, j] += np.asarray(up) * dome * (1 - (2 * u - 1) ** 2) * (1 - (2 * v - 1) ** 2)
	tris, uvs = [], []
	for i in range(k):
		for j in range(k):
			q = [P[i, j], P[i + 1, j], P[i + 1, j + 1], P[i, j + 1]]
			x0, y0 = origin_px[0] + i * cell_px, origin_px[1] + j * cell_px
			_quad(q, [(x0, y0), (x0 + cell_px, y0), (x0 + cell_px, y0 + cell_px), (x0, y0 + cell_px)], np.asarray(out, float), tris, uvs)
	return np.array(tris), np.array(uvs, float)


# ---------------------------------------------------------------- painting by position: no seams anywhere
def vnoise(x, y, z, seed=0):
	"""Smooth value noise in 3D (arrays in, 0..1 out)."""
	xi, yi, zi = np.floor(x).astype(np.int64), np.floor(y).astype(np.int64), np.floor(z).astype(np.int64)
	fx, fy, fz = x - xi, y - yi, z - zi
	fx, fy, fz = fx * fx * (3 - 2 * fx), fy * fy * (3 - 2 * fy), fz * fz * (3 - 2 * fz)
	def h(a, b, c):
		v = (a * 73856093) ^ (b * 19349663) ^ (c * 83492791) ^ (seed * 2654435761)
		v = (v ^ (v >> 13)) * 1274126177
		return ((v ^ (v >> 16)) & 0xFFFF) / 65535.0
	out = 0
	for dx in (0, 1):
		for dy in (0, 1):
			for dz in (0, 1):
				w = (fx if dx else 1 - fx) * (fy if dy else 1 - fy) * (fz if dz else 1 - fz)
				out = out + w * h(xi + dx, yi + dy, zi + dz)
	return out


def paint_by_position(mesh, field, size=(256, 256), fill=(0, 0, 0)):
	"""Paint the texture from where each pixel lands on the model: every pixel of every face is coloured by field(points)
	at its own spot in 3D, so neighbouring faces - side, top, underside - meet without a seam."""
	W, H = size
	img = np.zeros((H, W, 3)) + np.asarray(fill, float)
	T = mesh.tris; UV = np.stack([mesh.uv[..., 0] * W, (1 - mesh.uv[..., 1]) * H], -1)
	for t in range(len(T)):
		p = UV[t]
		x0, x1 = int(math.floor(p[:, 0].min())), int(math.ceil(p[:, 0].max()))
		y0, y1 = int(math.floor(p[:, 1].min())), int(math.ceil(p[:, 1].max()))
		xs, ys = np.meshgrid(np.arange(x0, x1) + 0.5, np.arange(y0, y1) + 0.5)
		a, b, c = p
		den = (b[1] - c[1]) * (a[0] - c[0]) + (c[0] - b[0]) * (a[1] - c[1])
		if abs(den) < 1e-12: continue
		l1 = ((b[1] - c[1]) * (xs - c[0]) + (c[0] - b[0]) * (ys - c[1])) / den
		l2 = ((c[1] - a[1]) * (xs - c[0]) + (a[0] - c[0]) * (ys - c[1])) / den
		l3 = 1 - l1 - l2
		inside = (l1 >= -0.02) & (l2 >= -0.02) & (l3 >= -0.02)
		if not inside.any(): continue
		P = l1[inside, None] * T[t, 0] + l2[inside, None] * T[t, 1] + l3[inside, None] * T[t, 2]
		col = field(P)
		yy, xx = ys[inside].astype(int), xs[inside].astype(int)
		ok = (yy >= 0) & (yy < H) & (xx >= 0) & (xx < W)
		img[yy[ok], xx[ok]] = col[ok]
	return img
