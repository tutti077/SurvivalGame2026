"""Bone sword round 5: round 4's shape with authored textures instead of a random patch per facet.
Every surface is a skin with its own UVs: wood grain runs down the haft, each tooth fades from a stained root
to a pale point, the cord carries a twisted-strand pattern that follows its length. No leather on the grip.
Run: python Tools/item_models/bone_sword_round5.py [--viewer]   Nothing is written to Assets."""
import math, os, sys
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from itemgen import preview, texture, palette as P, items_held  # noqa: E402
from itemgen.mesh import Mesh  # noqa: E402
import bone_sword_round4 as r4  # noqa: E402

L = 0.748
PPM = 256.0
WOOD_END, HAFT, CORD, TOOTH = 5, 6, 7, 8
rz, ry = r4.rz, r4.ry
unit = lambda v: np.asarray(v, float) / max(np.linalg.norm(v), 1e-12)


def skin(rings, segs, mat, quad_uv, cap_uv, phase=0.0, cap_mat=None):
	"""rings: [(centre, half-axis a, half-axis b)]. Returns (Mesh, uv in cell pixels per triangle corner).
	quad_uv(i, j) -> the four (px, py) of the quad between ring i / i+1 and side j / j+1, in that order."""
	g = np.zeros((len(rings), segs + 1, 3))
	for i, (c, a, b) in enumerate(rings):
		for j in range(segs + 1):
			t = phase + 2 * math.pi * j / segs
			g[i, j] = np.asarray(c, float) + np.asarray(a, float) * math.cos(t) + np.asarray(b, float) * math.sin(t)
	tris, uvs, mats = [], [], []

	def put(p, uv, out, m):
		p = np.array(p)
		if np.dot(np.cross(p[1] - p[0], p[2] - p[0]), out) < 0:
			p, uv = p[[0, 2, 1]], [uv[0], uv[2], uv[1]]
		tris.append(p); uvs.append(uv); mats.append(m)

	for i in range(len(rings) - 1):
		mid = (np.asarray(rings[i][0], float) + np.asarray(rings[i + 1][0], float)) / 2
		for j in range(segs):
			q = [g[i, j], g[i, j + 1], g[i + 1, j + 1], g[i + 1, j]]
			uv = quad_uv(i, j)
			out = (q[0] + q[1] + q[2] + q[3]) / 4 - mid
			put([q[0], q[1], q[2]], [uv[0], uv[1], uv[2]], out, mat)
			put([q[0], q[2], q[3]], [uv[0], uv[2], uv[3]], out, mat)
	for end, other in ((0, 1), (-1, -2)):
		c = np.asarray(rings[end][0], float)
		out = c - np.asarray(rings[other][0], float)
		for j in range(segs):
			put([c, g[end, j], g[end, j + 1]], [cap_uv] * 3, out, mat if cap_mat is None else cap_mat)
	return Mesh(np.array(tris), np.array(mats)), np.array(uvs, float)


def haft():
	xs = np.sort(np.concatenate([np.linspace(0, L, 28), [0.006, L - 0.014]]))   # grain mirrors at L/3 and 2L/3, both ring lines
	rings = [((x, 0, 0), (0, ry(x) * (1 + 0.02 * math.sin(x * 37)), 0), (0, 0, rz(x) * (1 + 0.02 * math.cos(x * 29)))) for x in xs]
	U = lambda i: 2 + (1 - abs((xs[i] / L * 3) % 2 - 1)) * 60
	V = lambda j: 2 + j / 12 * 51
	return skin(rings, 12, HAFT, lambda i, j: [(U(i), V(j)), (U(i), V(j + 1)), (U(i + 1), V(j + 1)), (U(i + 1), V(j))],
				(30, 58), phase=math.pi / 2, cap_mat=HAFT)


def fang(h, w0, t0, rake, snapped=False):
	ss = [0, .22, .46, .68] if snapped else [0, .2, .45, .7, .88, 1.0]
	rings = []
	for s in ss:
		f = w0 * (0.75 + 0.5 * s) + rake * h * s
		b = w0 * (-1 + 2.25 * s ** 1.9) + rake * h * s
		rings.append((((f + b) / 2, 0, h * s), (max((f - b) / 2, 0.0007), 0, 0), (0, max(t0 * (1 - s) ** 0.6, 0.0006), 0)))
	U = lambda i: 2 + ss[i] * h * PPM            # distance from the root, at 256 px/m
	V = lambda j: 2 + j * 6.0
	return skin(rings, 6, TOOTH, lambda i, j: [(U(i), V(j)), (U(i), V(j + 1)), (U(i + 1), V(j + 1)), (U(i + 1), V(j))], (22, 50))


def cord(path, rc=0.006):
	"""A cord along a path of (point, outward direction): 4 sides, strand pattern continuous along its length."""
	pts = np.array([p for p, _ in path], float)
	cum = np.concatenate([[0], np.cumsum(np.linalg.norm(np.diff(pts, axis=0), axis=1))]) * PPM
	rings = []
	for i, (p, outward) in enumerate(path):
		t = unit(pts[min(i + 1, len(pts) - 1)] - pts[max(i - 1, 0)])
		a = unit(np.asarray(outward, float) - np.dot(outward, t) * t)
		rings.append((p, a * rc, np.cross(t, a) * rc))

	def quad(i, j):
		u0 = 2 + cum[i] % 4
		u1 = u0 + (cum[i + 1] - cum[i])
		return [(u0, 2 + j * 2), (u0, 4 + j * 2), (u1, 4 + j * 2), (u1, 2 + j * 2)]
	return skin(rings, 4, CORD, quad, (40, 40), phase=math.pi / 4)


def helix(x_of, turns_of, u0, u1, n, sign=1, lift=0.6, rc=0.006):
	out = []
	for u in np.linspace(u0, u1, n):
		x = x_of(u)
		a = math.pi / 2 + sign * 2 * math.pi * turns_of(u)
		d = np.array([0, math.cos(a), math.sin(a)])
		out.append((np.array([x, (ry(x) + rc * lift) * d[1], (rz(x) + rc * lift) * d[2]]), d))
	return out


def sword(rng, rope="single"):
	"""rope: 'double' two crossed cords + twine on the grip (round 5 as first shown), 'single' one thinner cord,
	'bands' three short bindings and bare wood between (Mark 2026-12-04: "TOO much rope ... a rope club")."""
	parts = [haft()]
	n = 7
	base_x = np.linspace(0.315, L - 0.055, n)
	size = [0.86, 1.02, 1.12, 0.74, 1.08, 0.96, 0.80]
	rake = [0.10, 0.02, 0.16, 0.05, 0.22, 0.08, 0.14]
	tooth_x = []
	for i in range(n):
		s = i / (n - 1)
		h = (0.056 + 0.03 * math.sin(math.pi * (0.12 + 0.8 * s))) * size[i]
		x = base_x[i] + (rng.random() - 0.5) * 0.012
		t, uv = fang(h, 0.036 * (0.9 + 0.2 * rng.random()), 0.013, rake[i], snapped=(i == 3))
		t.rotate("z", (rng.random() - 0.5) * 16).rotate("x", (rng.random() - 0.5) * 12)
		parts.append((t.translate(x, 0, rz(x) * 0.45), uv))
		tooth_x.append(x)
	gaps = [tooth_x[0] - 0.04] + [(a + b) / 2 for a, b in zip(tooth_x[:-1], tooth_x[1:])] + [tooth_x[-1] + 0.034]
	k = len(gaps) - 1
	x_of = lambda u: float(np.interp(u, range(len(gaps)), gaps)) + (u - min(max(u, 0), k)) * 0.05
	if rope == "double":
		for sign in (1, -1):
			parts.append(cord(helix(x_of, lambda u: u, -0.3, k + 0.3, int((k + 0.6) * 7), sign)))
		for x0 in (0.016, 0.168):   # twine at both ends of the grip
			parts.append(cord(helix(lambda u: x0 + u * 0.0115, lambda u: u, 0, 3.15, 26, rc=0.0055), rc=0.0055))
	elif rope == "single":
		parts.append(cord(helix(x_of, lambda u: u, -0.2, k + 0.2, int((k + 0.4) * 7), 1, rc=0.0045), rc=0.0045))
	elif rope == "bands":
		for gi in (0, 3, k):        # behind the first tooth, mid row, past the last
			x0 = gaps[gi] - 0.008
			parts.append(cord(helix(lambda u: x0 + u * 0.0085, lambda u: u, 0, 2.15, 20, rc=0.0045), rc=0.0045))
	m, spans = Mesh(), []
	for part, uv in parts:
		spans.append((len(m.tris), uv, int(part.mat[0])))
		m.add(part)
	lo, hi = m.bounds()
	m.translate(-lo[0], 0, 0).scale(L / (hi[0] - lo[0]), 1, 1)
	return m, spans


def paint(img, rng):
	"""Author the three cells by hand-rule instead of noise."""
	a = np.asarray(img).copy()

	def cell(mat):
		r, c = divmod(mat, texture.GRID)
		return a[r * 64:(r + 1) * 64, c * 64:(c + 1) * 64]
	# wood: long grain lines down the haft (rows run the length), three tones, a few dark hairlines
	w = cell(HAFT)
	tones = np.array([(150, 110, 70), (140, 101, 63), (129, 92, 57), (118, 83, 51)])
	t, row = 1, []
	for y in range(64):
		if rng.random() < 0.38:
			t = int(np.clip(t + rng.choice([-1, 1]), 0, 3))
		row.append(t)
	for y in range(64):
		w[y, :] = tones[row[y]]
	for y in rng.choice(np.arange(3, 60), 7, replace=False):
		x0 = int(rng.integers(0, 30)); x1 = x0 + int(rng.integers(18, 34))
		w[y, x0:x1] = (98, 68, 42)
	# cord: twisted strands - diagonal bands, light / light / mid / dark
	c = cell(CORD)
	# Low contrast on purpose: a hard dark band repeats so exactly that the repeat is all the eye sees
	# (Mark 2026-12-04). The darkest strand is only a shade under the rest, and every strand line gets its
	# own small tone shift so no two turns match.
	band = np.array([(198, 166, 114), (190, 158, 106), (180, 147, 97), (166, 134, 88)], float)
	yy, xx = np.mgrid[0:64, 0:64]
	d = xx + yy
	shift = rng.integers(-7, 8, size=d.max() + 1)
	c[:] = np.clip(band[d % 4] + shift[d][..., None], 0, 255).astype(np.uint8)
	# tooth: stained root -> ivory -> pale point along x (distance from the root), faint lengthwise lines
	b = cell(TOOTH)
	ramp = [(0, (168, 146, 112)), (3, (196, 178, 146)), (7, (226, 216, 192)), (16, (236, 229, 210)), (26, (244, 240, 226)), (63, (244, 240, 226))]
	xs = np.arange(64)
	col = np.stack([np.interp(xs, [p for p, _ in ramp], [v[k] for _, v in ramp]) for k in range(3)], 1)
	col = (np.round(col / 6) * 6)            # stepped, so it reads as painted bands under point filtering
	b[:] = col[None, :, :]
	for y in rng.choice(np.arange(3, 40), 6, replace=False):
		ln = int(rng.integers(5, 13))
		b[y, 1:1 + ln] = np.clip(col[1:1 + ln] - 20, 0, 255)
	return Image.fromarray(a, "RGB")


def build(rope="single"):
	r = np.random.default_rng(2026 + sum(map(ord, "bone_sword")))
	mesh, spans = sword(r, rope)
	cells = [P.wood_handle(), P.bone(), P.bone_dirty(), P.rope(), P.leather_dark(), P.wood_end()]
	texture.assign_uvs(mesh, cells, r)
	for start, uv, mat in spans:
		rr, cc = divmod(mat, texture.GRID)
		mesh.uv[start:start + len(uv), :, 0] = (cc * 64 + uv[..., 0]) / texture.TEX
		mesh.uv[start:start + len(uv), :, 1] = 1 - (rr * 64 + uv[..., 1]) / texture.TEX
	return mesh, paint(texture.render_texture(r, cells), r)


def main():
	out = os.path.join(HERE, "preview", "variants")
	opts = [("A: one thin cord", "single"), ("B: three bindings", "bands"), ("Previous: two cords", "double")]
	built = [(label, *build(rope)) for label, rope in opts]
	W = 1152
	sheet = Image.new("RGB", (W, 4 * 460), (58, 58, 62))
	k = 0
	for label, mesh, tex in built[:2]:
		print(label, len(mesh.tris), "tris")
		for az, el in [(20.0, 22.0), (160.0, 30.0)]:
			im = preview.render(mesh, tex, size=768, azimuth=az, elevation=el)
			sheet.paste(im.crop((0, 230, 768, 537)).resize((W, 460), Image.NEAREST), (0, k * 460))
			k += 1
	sheet.save(os.path.join(out, "bone_sword_round6.png"))
	if "--viewer" in sys.argv:
		from make_viewer import write_viewer
		q = np.random.default_rng(2026 + sum(map(ord, "bone_sword")))
		m0, c0 = items_held.bone_sword(q)
		m0.drop_degenerate()
		texture.assign_uvs(m0, c0, q)
		built.append(("In game now", m0, texture.render_texture(q, c0)))
		write_viewer(os.path.join(out, "bone_sword_viewer.html"), "Bone sword viewer", built)


if __name__ == "__main__":
	main()
