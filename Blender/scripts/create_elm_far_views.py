"""The elm far cards, baked from the real trees (Mark 2026-11-24: "is there a better way we can generate the LOD'd
versions of the trees? ... the lighting and the shape is the dead give away that its changing").

    "C:/Program Files/Blender Foundation/Blender 5.1/blender.exe" -b --python Blender/scripts/create_elm_far_views.py
    python Blender/scripts/create_far_card_atlas.py        (puts these views and the redwood into the cards' atlas)

Past the instanced LOD3 ring every elm is a few crossed quads baked into the far terrain chunk
(Code/World/Terrain/TerrainWorldManager.FarImpostors.cs). The quads used to show one hand-drawn round crown for every
elm. Now each of the six elm variants gets three orthographic views of ITS OWN LOD3 mesh - the mesh the ring draws at
that spot a moment before the card takes over - with the real bark and leaf textures:

    view 0   seen from engine -Y   (the card's quad along X)
    view 1   seen from engine +X   (the card's quad along Y)
    view 2   seen from above       (the cap quad)

Each view stores the unlit texture colour, the cut-out mask and the surface normals in the quad's tangent space
(+x texture right, +y texture up, +z out of the card), with a leaf card's normal turned toward the viewer the way
pixel_lit turns a double-sided card. The card is then lit by the same shader from the same normals as the tree.

Writes  Assets/materials/environment/cloverHills/trees/far_elm_views_{color,mask,normal}.png   512 x 1024: tiles of
        128 px, 4 columns x 8 rows, tile index = variant * 3 + view, row 0 at the top. Variants 0-5 are the six elms,
        6-9 the four ash (Blender/scripts/create_ash_tree.py, 2026-12-18), each with its own bark and leaf textures.
        Run it after either species is rebuilt.
Prints  the extents the tiles cover (metres) - TerrainWorldManager.FarImpostors.cs carries the same numbers
        (FarElmHalfWidthMeters, FarElmHeightMeters, FarElmCapHeightMeters); change them together.

No renderer: a small numpy rasteriser, so the result is the textures' own texels, not a lit picture.
"""
import math
import os
import sys

import bpy
import numpy as np

ROOT = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..'))
ELM = os.path.join(ROOT, 'Assets', 'models', 'environment', 'cloverHills', 'trees', 'elm')
ASH = os.path.join(ROOT, 'Assets', 'models', 'environment', 'cloverHills', 'trees', 'ash')
OUT = os.path.join(ROOT, 'Assets', 'materials', 'environment', 'cloverHills', 'trees')
VERSION = 'v79'
ASH_VERSION = 'v1'
# (folder, model name, texture prefix, version) per card variant, in the order TerrainWorldManager.FarImpostors.cs maps
# them: elm1-6 = 0-5, ash1-4 = 6-9
TREES = ([(ELM, f'environment_elm{i}_{VERSION}', 'elm', VERSION) for i in range(1, 7)]
         + [(ASH, f'environment_ash{i}_{ASH_VERSION}', 'ash', ASH_VERSION) for i in range(1, 5)])
VARIANTS = len(TREES)
TILE = 128
SUPER = 4                      # the views are rasterised at TILE * SUPER and averaged down
COLS, ROWS = 4, 8
ALPHA_CUTOFF = 0.5             # elm_leaves_v<N>.vmat PixelAlphaCutoff
# The extents every tile covers, metres (a tree at scale 1): the widest and tallest LOD3 of the six, rounded up.
HALF_WIDTH = None              # filled from the meshes, printed
HEIGHT = None


def load_texture(path, channels):
    img = bpy.data.images.load(path)
    img.colorspace_settings.name = 'Non-Color'
    w, h = img.size
    px = np.empty(w * h * 4, np.float32)
    img.pixels.foreach_get(px)
    px = px.reshape(h, w, 4)          # row 0 = the bottom of the image, like UV v
    bpy.data.images.remove(img)
    return px[..., :channels].copy()


def save_png(path, array):
    """array: (h, w, 3 or 1) floats 0-1, row 0 = top."""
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


def read_lod3(folder, name):
    """The variant's LOD3 triangles in ENGINE axes and metres: positions, corner normals, UVs, is-leaf flag per triangle."""
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=os.path.join(folder, name + '.fbx'))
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
    leaf_slot = np.array(['leaves' in (s.name or '').lower() for s in obj.material_slots] or [False])
    is_leaf = leaf_slot[np.clip(tri_mat, 0, len(leaf_slot) - 1)]

    # Blender X is engine Y (the fbx round trip): engine = (-y, x, z)
    def to_engine(v):
        return np.stack([-v[..., 1], v[..., 0], v[..., 2]], axis=-1)

    pos = to_engine(co[loop_vert[tri_loops]])
    nrm = to_engine(normals[tri_loops])
    return pos, nrm, uv[tri_loops], is_leaf


def rasterise(pos, nrm, uvs, is_leaf, right, up, out, x_range, y_range, bark, leaves, leaf_mask):
    """One orthographic view. right / up / out: world axes of the picture (out points at the viewer)."""
    n = TILE * SUPER
    colour = np.zeros((n, n, 3), np.float32)       # linear
    normal = np.zeros((n, n, 3), np.float32)       # tangent space
    alpha = np.zeros((n, n), np.float32)
    depth = np.full((n, n), -1e9, np.float32)

    sx = (pos @ right - x_range[0]) / (x_range[1] - x_range[0]) * n
    sy = (pos @ up - y_range[0]) / (y_range[1] - y_range[0]) * n
    sz = pos @ out
    face = np.cross(pos[:, 1] - pos[:, 0], pos[:, 2] - pos[:, 0])
    facing = face @ out

    for t in range(pos.shape[0]):
        leaf = bool(is_leaf[t])
        if not leaf and facing[t] <= 0.0:
            continue                               # bark is single-sided
        x, y = sx[t], sy[t]
        x0, x1 = int(max(0, math.floor(x.min()))), int(min(n - 1, math.ceil(x.max())))
        y0, y1 = int(max(0, math.floor(y.min()))), int(min(n - 1, math.ceil(y.max())))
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
        tex = leaves if leaf else bark
        th, tw = tex.shape[:2]
        tx = np.floor(u * tw).astype(np.int64) % tw
        ty = np.floor(v * th).astype(np.int64) % th
        if leaf:
            inside &= leaf_mask[ty, tx, 0] >= ALPHA_CUTOFF
            if not inside.any():
                continue
        texel = tex[ty, tx, :3] ** 2.2

        nw = (w0[..., None] * nrm[t, 0] + w1[..., None] * nrm[t, 1] + w2[..., None] * nrm[t, 2])
        if leaf:
            nw = np.where((nw @ out)[..., None] < 0.0, -nw, nw)     # a double-sided card shows its lit side
        nts = np.stack([nw @ right, nw @ up, np.maximum(nw @ out, 0.05)], axis=-1)

        sub_depth[inside] = z[inside]
        colour[y0:y1 + 1, x0:x1 + 1][inside] = texel[inside]
        normal[y0:y1 + 1, x0:x1 + 1][inside] = nts[inside]
        alpha[y0:y1 + 1, x0:x1 + 1][inside] = 1.0

    # average down to the tile; row 0 becomes the top
    def pool(a):
        shape = (TILE, SUPER, TILE, SUPER) + a.shape[2:]
        return a.reshape(shape).sum(axis=(1, 3))

    cover = pool(alpha)
    weight = np.maximum(cover, 1e-6)[..., None]
    colour_t = (pool(colour * alpha[..., None]) / weight) ** (1.0 / 2.2)
    normal_t = pool(normal * alpha[..., None])
    normal_t /= np.maximum(np.linalg.norm(normal_t, axis=-1, keepdims=True), 1e-6)
    cover = cover / (SUPER * SUPER)
    # a texel is kept by the card's 0.5 cut-out when 40 % of it is covered: sparse leaf edges keep their area
    mask_t = np.clip(cover / 0.8, 0.0, 1.0)
    empty = cover < 1e-4
    normal_t[empty] = (0.0, 0.0, 1.0)
    return colour_t[::-1], mask_t[::-1], normal_t[::-1], empty[::-1]


def main():
    textures = {}
    for folder, _, prefix, version in TREES:
        if prefix not in textures:
            textures[prefix] = (load_texture(os.path.join(folder, f'{prefix}_bark_{version}.png'), 3),
                                load_texture(os.path.join(folder, f'{prefix}_leaves_{version}.png'), 3),
                                load_texture(os.path.join(folder, f'{prefix}_leaves_{version}_mask.png'), 1))
    bark, leaves, leaf_mask = textures['elm']

    trees = [read_lod3(folder, name) for folder, name, _, _ in TREES]
    reach = max(float(np.abs(t[0][..., :2]).max()) for t in trees)
    top = max(float(t[0][..., 2].max()) for t in trees)
    half = math.ceil(reach * 2.0) / 2.0
    height = math.ceil(top * 2.0) / 2.0
    crown = [float(t[0][t[3]][..., 2].mean()) for t in trees if t[3].any()]
    cap = round(sum(crown) / max(1, len(crown)), 1)

    colour = np.zeros((ROWS * TILE, COLS * TILE, 3), np.float32)
    mask = np.zeros((ROWS * TILE, COLS * TILE, 1), np.float32)
    normal = np.tile(np.array([0.5, 0.5, 1.0], np.float32), (ROWS * TILE, COLS * TILE, 1))
    leaf_mean = (leaves[leaf_mask[..., 0] >= ALPHA_CUTOFF] ** 2.2).mean(axis=0) ** (1.0 / 2.2)
    colour[:] = leaf_mean                                           # the colour that bleeds under the cut-out edge

    X, Y, Z = np.eye(3)
    views = [
        (X, Z, -Y, (-half, half), (0.0, height)),    # seen from -Y: the quad along X
        (Y, Z, X, (-half, half), (0.0, height)),     # seen from +X: the quad along Y
        (X, Y, Z, (-half, half), (-half, half)),     # seen from above: the cap
    ]
    for i, (pos, nrm, uvs, is_leaf) in enumerate(trees):
        t_bark, t_leaves, t_mask = textures[TREES[i][2]]
        t_mean = (t_leaves[t_mask[..., 0] >= ALPHA_CUTOFF] ** 2.2).mean(axis=0) ** (1.0 / 2.2)
        for k, (right, up, out, xr, yr) in enumerate(views):
            c, m, n, empty = rasterise(pos, nrm, uvs, is_leaf, right, up, out, xr, yr, t_bark, t_leaves, t_mask)
            index = i * 3 + k
            r0, c0 = (index // COLS) * TILE, (index % COLS) * TILE
            c[empty] = t_mean
            colour[r0:r0 + TILE, c0:c0 + TILE] = c
            mask[r0:r0 + TILE, c0:c0 + TILE, 0] = m
            normal[r0:r0 + TILE, c0:c0 + TILE] = n * 0.5 + 0.5
            print(f'{TREES[i][1]} view {k}: {int((m >= 0.5).sum())} of {TILE * TILE} texels, {pos.shape[0]} triangles')

    os.makedirs(OUT, exist_ok=True)
    save_png(os.path.join(OUT, 'far_elm_views_color.png'), np.clip(colour, 0.0, 1.0))
    save_png(os.path.join(OUT, 'far_elm_views_mask.png'), np.clip(mask, 0.0, 1.0))
    save_png(os.path.join(OUT, 'far_elm_views_normal.png'), np.clip(normal, 0.0, 1.0))
    print(f'wrote far_elm_views_{{color,mask,normal}}.png to {OUT}')
    print(f'EXTENTS  FarElmHalfWidthMeters = {half}f  FarElmHeightMeters = {height}f  FarElmCapHeightMeters = {cap}f'
          f'   (reach {reach:.2f} m, top {top:.2f} m)')


if __name__ == '__main__':
    try:
        main()
    except Exception:
        import traceback
        traceback.print_exc()
        sys.exit(1)
