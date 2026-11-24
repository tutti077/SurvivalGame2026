"""The Redwood Forest far cards (redwoods and firs), baked from the real trees, the way create_elm_far_views.py bakes the
elms (Mark 2026-11-24, after the baked elm cards: "It actually looks awesome. can you repeat the process that the other
session followed for the trees in redwood forest biome?").

    "C:/Program Files/Blender Foundation/Blender 5.1/blender.exe" -b --python Blender/scripts/create_conifer_far_views.py
    python Blender/scripts/create_far_card_atlas.py        (puts these views and the elm views into the cards' atlas)

Past the instanced LOD3 ring every conifer is two crossed quads and a cap baked into the far terrain chunk
(Code/World/Terrain/TerrainWorldManager.FarImpostors.cs). Each of the nine models (redwood1-5 v2, fir1-4 v1) gets three
orthographic views of ITS OWN LOD3 mesh - the mesh the ring draws at that spot a moment before the card takes over - with
the real bark and needle textures:

    view 0   seen from engine -Y   (the card's quad along X)
    view 1   seen from engine +X   (the card's quad along Y)
    view 2   seen from above       (the cap quad)

Each view stores the unlit texture colour, the cut-out mask and the normals in the quad's tangent space, a needle card's
normal turned toward the viewer the way pixel_lit turns a double-sided card (same rasteriser as the elm bake).

Writes  Assets/materials/environment/redwoodForest/trees/far_conifer_views_{color,mask,normal}.png   512 x 1024 (the
        atlas's right half): side views in 64 x 256 px tiles, 8 per row, rows 0-2 (tile = variant * 2 + view);
        caps in 64 x 64 px tiles from y 768, 8 per row (tile = variant). Variant 0-4 = redwood1-5, 5-8 = fir1-4.
Prints  each group's extents (metres, a tree at scale 1) - TerrainWorldManager.FarImpostors.cs carries the same numbers
        (FarRedwood* / FarFir*); change them together.
"""
import math
import os
import sys

import bpy
import numpy as np

ROOT = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..'))
MODELS = os.path.join(ROOT, 'Assets', 'models', 'environment', 'redwoodForest', 'trees')
TEX = os.path.join(ROOT, 'Assets', 'materials', 'environment', 'redwoodForest', 'trees')
SPECIES = [   # (group, model names, bark, needles)
	('redwood', [f'environment_redwood{i}_v2' for i in range(1, 6)], 'redwood_bark_v2', 'redwood_needles_v2'),
	('fir', [f'environment_fir{i}_v1' for i in range(1, 5)], 'fir_bark_v1', 'fir_needles_v1'),
]
SIDE_W, SIDE_H, CAP = 64, 256, 64
PER_ROW = 8
SUPER = 4
ALPHA_CUTOFF = 0.5             # the needle materials' PixelAlphaCutoff


def load_texture(path, channels):
	img = bpy.data.images.load(path)
	img.colorspace_settings.name = 'Non-Color'
	w, h = img.size
	px = np.empty(w * h * 4, np.float32)
	img.pixels.foreach_get(px)
	px = px.reshape(h, w, 4)
	bpy.data.images.remove(img)
	return px[..., :channels].copy()


def save_png(path, array):
	h, w = array.shape[:2]
	rgba = np.ones((h, w, 4), np.float32)
	rgba[..., :3] = array if array.shape[2] == 3 else np.repeat(array, 3, axis=2)
	img = bpy.data.images.new('out', w, h, alpha=False)
	img.colorspace_settings.name = 'Non-Color'
	img.pixels.foreach_set(np.ascontiguousarray(rgba[::-1]).ravel())
	img.filepath_raw = path
	img.file_format = 'PNG'
	img.save()
	bpy.data.images.remove(img)


def read_lod3(name):
	"""The model's LOD3 triangles in ENGINE axes and metres: positions, corner normals, UVs, is-needle flag per triangle."""
	bpy.ops.wm.read_factory_settings(use_empty=True)
	bpy.ops.import_scene.fbx(filepath=os.path.join(MODELS, name + '.fbx'))
	obj = bpy.data.objects.get(name + '_lod3')
	if obj is None:
		raise RuntimeError(f'{name}.fbx has no object {name}_lod3: ' + ', '.join(o.name for o in bpy.data.objects))
	mesh = obj.data
	mesh.calc_loop_triangles()
	world = np.array(obj.matrix_world, np.float64)
	rot = np.linalg.inv(world[:3, :3]).T
	nv = len(mesh.vertices)
	co = np.empty(nv * 3, np.float64)
	mesh.vertices.foreach_get('co', co)
	co = co.reshape(nv, 3) @ world[:3, :3].T + world[:3, 3]
	nl = len(mesh.loops)
	loop_vert = np.empty(nl, np.int64)
	mesh.loops.foreach_get('vertex_index', loop_vert)
	normals = np.empty(nl * 3, np.float64)
	mesh.corner_normals.foreach_get('vector', normals)
	normals = normals.reshape(nl, 3) @ rot.T
	normals /= np.maximum(np.linalg.norm(normals, axis=1, keepdims=True), 1e-9)
	uv = np.empty(nl * 2, np.float64)
	mesh.uv_layers.active.data.foreach_get('uv', uv)
	uv = uv.reshape(nl, 2)
	nt = len(mesh.loop_triangles)
	tri_loops = np.empty(nt * 3, np.int64)
	mesh.loop_triangles.foreach_get('loops', tri_loops)
	tri_loops = tri_loops.reshape(nt, 3)
	tri_mat = np.empty(nt, np.int64)
	mesh.loop_triangles.foreach_get('material_index', tri_mat)
	leaf_slot = np.array([any(k in (s.name or '').lower() for k in ('needle', 'leaves')) for s in obj.material_slots] or [False])
	is_leaf = leaf_slot[np.clip(tri_mat, 0, len(leaf_slot) - 1)]

	def to_engine(v):   # Blender X is engine Y (the fbx round trip): engine = (-y, x, z)
		return np.stack([-v[..., 1], v[..., 0], v[..., 2]], axis=-1)

	return to_engine(co[loop_vert[tri_loops]]), to_engine(normals[tri_loops]), uv[tri_loops], is_leaf


def rasterise(pos, nrm, uvs, is_leaf, right, up, out, x_range, y_range, tw, th, bark, needles, mask_tex):
	"""One orthographic view into a tw x th tile. right / up / out: world axes of the picture (out points at the viewer)."""
	nw_, nh_ = tw * SUPER, th * SUPER
	colour = np.zeros((nh_, nw_, 3), np.float32)
	normal = np.zeros((nh_, nw_, 3), np.float32)
	alpha = np.zeros((nh_, nw_), np.float32)
	depth = np.full((nh_, nw_), -1e9, np.float32)
	sx = (pos @ right - x_range[0]) / (x_range[1] - x_range[0]) * nw_
	sy = (pos @ up - y_range[0]) / (y_range[1] - y_range[0]) * nh_
	sz = pos @ out
	facing = np.cross(pos[:, 1] - pos[:, 0], pos[:, 2] - pos[:, 0]) @ out
	for t in range(pos.shape[0]):
		leaf = bool(is_leaf[t])
		if not leaf and facing[t] <= 0.0:
			continue
		x, y = sx[t], sy[t]
		x0, x1 = int(max(0, math.floor(x.min()))), int(min(nw_ - 1, math.ceil(x.max())))
		y0, y1 = int(max(0, math.floor(y.min()))), int(min(nh_ - 1, math.ceil(y.max())))
		if x1 < x0 or y1 < y0:
			continue
		area = (x[1] - x[0]) * (y[2] - y[0]) - (x[2] - x[0]) * (y[1] - y[0])
		if abs(area) < 1e-9:
			continue
		gx, gy = np.meshgrid(np.arange(x0, x1 + 1) + 0.5, np.arange(y0, y1 + 1) + 0.5)
		w0 = ((x[1] - gx) * (y[2] - gy) - (x[2] - gx) * (y[1] - gy)) / area
		w1 = ((x[2] - gx) * (y[0] - gy) - (x[0] - gx) * (y[2] - gy)) / area
		w2 = 1.0 - w0 - w1
		inside = (w0 >= 0.0) & (w1 >= 0.0) & (w2 >= 0.0)
		if not inside.any():
			continue
		z = w0 * sz[t, 0] + w1 * sz[t, 1] + w2 * sz[t, 2]
		sub_depth = depth[y0:y1 + 1, x0:x1 + 1]
		inside &= z > sub_depth
		u = w0 * uvs[t, 0, 0] + w1 * uvs[t, 1, 0] + w2 * uvs[t, 2, 0]
		v = w0 * uvs[t, 0, 1] + w1 * uvs[t, 1, 1] + w2 * uvs[t, 2, 1]
		tex = needles if leaf else bark
		ty_, tx_ = tex.shape[:2]
		tx = np.floor(u * tx_).astype(np.int64) % tx_
		ty = np.floor(v * ty_).astype(np.int64) % ty_
		if leaf:
			inside &= mask_tex[ty, tx, 0] >= ALPHA_CUTOFF
			if not inside.any():
				continue
		texel = tex[ty, tx, :3] ** 2.2
		n = w0[..., None] * nrm[t, 0] + w1[..., None] * nrm[t, 1] + w2[..., None] * nrm[t, 2]
		if leaf:
			n = np.where((n @ out)[..., None] < 0.0, -n, n)
		nts = np.stack([n @ right, n @ up, np.maximum(n @ out, 0.05)], axis=-1)
		sub_depth[inside] = z[inside]
		colour[y0:y1 + 1, x0:x1 + 1][inside] = texel[inside]
		normal[y0:y1 + 1, x0:x1 + 1][inside] = nts[inside]
		alpha[y0:y1 + 1, x0:x1 + 1][inside] = 1.0

	def pool(a):
		return a.reshape((th, SUPER, tw, SUPER) + a.shape[2:]).sum(axis=(1, 3))

	cover = pool(alpha)
	weight = np.maximum(cover, 1e-6)[..., None]
	colour_t = (pool(colour * alpha[..., None]) / weight) ** (1.0 / 2.2)
	normal_t = pool(normal * alpha[..., None])
	normal_t /= np.maximum(np.linalg.norm(normal_t, axis=-1, keepdims=True), 1e-6)
	cover = cover / (SUPER * SUPER)
	mask_t = np.clip(cover / 0.8, 0.0, 1.0)        # kept by the card's 0.5 cut-out from 40 % cover, like the elm bake
	empty = cover < 1e-4
	normal_t[empty] = (0.0, 0.0, 1.0)
	return colour_t[::-1], mask_t[::-1], normal_t[::-1], empty[::-1]


def main():
	W, H = PER_ROW * SIDE_W, 1024
	colour = np.zeros((H, W, 3), np.float32)
	mask = np.zeros((H, W, 1), np.float32)
	normal = np.tile(np.array([0.5, 0.5, 1.0], np.float32), (H, W, 1))
	X, Y, Z = np.eye(3)
	variant = 0
	for group, names, bark_name, needle_name in SPECIES:
		bark = load_texture(os.path.join(TEX, bark_name + '.png'), 3)
		needles = load_texture(os.path.join(TEX, needle_name + '.png'), 3)
		needle_mask = load_texture(os.path.join(TEX, needle_name + '_mask.png'), 1)
		needle_mean = (needles[needle_mask[..., 0] >= ALPHA_CUTOFF] ** 2.2).mean(axis=0) ** (1.0 / 2.2)
		trees = [read_lod3(n) for n in names]
		reach = max(float(np.abs(t[0][..., :2]).max()) for t in trees)
		top = max(float(t[0][..., 2].max()) for t in trees)
		half = math.ceil(reach * 2.0) / 2.0
		height = math.ceil(top * 2.0) / 2.0
		crown = [float(t[0][t[3]][..., 2].mean()) for t in trees if t[3].any()]
		cap = round(sum(crown) / max(1, len(crown)), 1)
		views = [
			(X, Z, -Y, (-half, half), (0.0, height), SIDE_W, SIDE_H),
			(Y, Z, X, (-half, half), (0.0, height), SIDE_W, SIDE_H),
			(X, Y, Z, (-half, half), (-half, half), CAP, CAP),
		]
		for i, (pos, nrm, uvs, is_leaf) in enumerate(trees):
			for k, (right, up, out, xr, yr, tw, th) in enumerate(views):
				c, m, n, empty = rasterise(pos, nrm, uvs, is_leaf, right, up, out, xr, yr, tw, th, bark, needles, needle_mask)
				if k < 2:
					tile = variant * 2 + k
					r0, c0 = (tile // PER_ROW) * SIDE_H, (tile % PER_ROW) * SIDE_W
				else:
					r0, c0 = 3 * SIDE_H + (variant // PER_ROW) * CAP, (variant % PER_ROW) * CAP
				c[empty] = needle_mean
				colour[r0:r0 + th, c0:c0 + tw] = c
				mask[r0:r0 + th, c0:c0 + tw, 0] = m
				normal[r0:r0 + th, c0:c0 + tw] = n * 0.5 + 0.5
				print(f'{names[i]} view {k}: {int((m >= 0.5).sum())} of {tw * th} texels, {pos.shape[0]} triangles')
			variant += 1
		print(f'EXTENTS {group}: HalfWidthMeters = {half}f  HeightMeters = {height}f  CapHeightMeters = {cap}f   (reach {reach:.2f} m, top {top:.2f} m)')
		colour[mask[..., 0] < 1e-4] = np.where(colour[mask[..., 0] < 1e-4].sum(axis=-1, keepdims=True) > 0, colour[mask[..., 0] < 1e-4], needle_mean)
	save_png(os.path.join(TEX, 'far_conifer_views_color.png'), np.clip(colour, 0.0, 1.0))
	save_png(os.path.join(TEX, 'far_conifer_views_mask.png'), np.clip(mask, 0.0, 1.0))
	save_png(os.path.join(TEX, 'far_conifer_views_normal.png'), np.clip(normal, 0.0, 1.0))
	print(f'wrote far_conifer_views_{{color,mask,normal}}.png to {TEX}')


if __name__ == '__main__':
	try:
		main()
	except Exception:
		import traceback
		traceback.print_exc()
		sys.exit(1)
