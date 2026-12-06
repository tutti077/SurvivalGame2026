"""Bone sword round 4: a deliberate build instead of jittered primitives.
 - haft: 12 sides, smooth, wood grain running unbroken down its length (own UVs, not a random patch per facet)
 - teeth: solid lens-section fangs, each one different (size, rake, twist, one snapped off)
 - cord: two continuous strands wound down the haft, crossing in every gap
 - grip: an overlapping leather wrap, chamfered butt, rounded tip
Run: python Tools/item_models/bone_sword_round4.py [--viewer]   Nothing is written to Assets."""
import math, os, sys
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from itemgen import preview, texture, palette as P, items_held  # noqa: E402
from itemgen.mesh import path_tube, lathe, from_quads_grid, fan  # noqa: E402
from itemgen.items_held import lashing  # noqa: E402
import bone_sword_round3 as r3  # noqa: E402

L = 0.748
WOOD, BONE, BONE_D, ROPE, LEATHER, WOOD_END, HAFT = range(7)
RX = [0.0, 0.006, 0.03, 0.17, 0.27, 0.44, 0.61, 0.70, L - 0.014, L]
RR = [0.0165, 0.0200, 0.0175, 0.0175, 0.026, 0.035, 0.039, 0.035, 0.024, 0.011]
rz = lambda x: float(np.interp(x, RX, RR))
ry = lambda x: rz(x) * 0.8


def sweep(rings, segs, mat, phase=0.0):
	"""Closed skin through rings of (centre, half-axis a, half-axis b); a x b points along the sweep."""
	grid = np.zeros((len(rings), segs, 3))
	for i, (c, a, b) in enumerate(rings):
		for j in range(segs):
			t = phase + 2 * math.pi * j / segs
			grid[i, j] = np.asarray(c, float) + np.asarray(a, float) * math.cos(t) + np.asarray(b, float) * math.sin(t)
	m = from_quads_grid(grid, closed_v=True, mat=mat).flip()
	m.add(fan(grid[0][::-1], mat=mat))
	m.add(fan(grid[-1], mat=mat))
	return m


def fang(h, w0, t0, rake, snapped=False):
	"""One tooth standing on z = 0, root centred on x = 0, point raked toward +x. Lens cross-section: a sharp
	leading and trailing edge, a soft ridge down each face."""
	rings = []
	for s in ([0, .22, .46, .68] if snapped else [0, .2, .45, .7, .88, 1.0]):
		f = w0 * (0.75 + 0.5 * s) + rake * h * s            # leading edge
		b = w0 * (-1 + 2.25 * s ** 1.9) + rake * h * s      # trailing edge: hollowed, a claw's back
		half = max((f - b) / 2, 0.0007)
		thick = max(t0 * (1 - s) ** 0.6, 0.0006)
		rings.append((((f + b) / 2, 0, h * s), (half, 0, 0), (0, thick, 0)))
	m = sweep(rings, 6, BONE)
	m.mat[m.centroids()[:, 2] < h * 0.3] = BONE_D
	return m


def sword(rng):
	cells = [P.wood_handle(), P.bone(), P.bone_dirty(), P.rope(), P.leather_dark(), P.wood_end(), P.wood_handle()]
	xs = np.linspace(0, L, 28)   # 27 spans: the grain mirrors at spans 9 and 18, on ring lines
	xs = np.sort(np.concatenate([xs, [0.006, L - 0.014]]))
	m = sweep([((x, 0, 0), (0, ry(x) * (1 + 0.02 * math.sin(x * 37)), 0), (0, 0, rz(x) * (1 + 0.02 * math.cos(x * 29)))) for x in xs], 12, HAFT)
	m.mat[np.abs(m.normals()[:, 0]) > 0.9] = WOOD_END

	# teeth: the row a person would set - biggest in the middle, no two alike, one broken
	n = 7
	base_x = np.linspace(0.315, L - 0.055, n)
	size = [0.86, 1.02, 1.12, 0.74, 1.08, 0.96, 0.80]
	rake = [0.10, 0.02, 0.16, 0.05, 0.22, 0.08, 0.14]
	tooth_x = []
	for i in range(n):
		s = i / (n - 1)
		h = (0.056 + 0.03 * math.sin(math.pi * (0.12 + 0.8 * s))) * size[i]
		x = base_x[i] + (rng.random() - 0.5) * 0.012
		t = fang(h, 0.036 * (0.9 + 0.2 * rng.random()), 0.013, rake[i], snapped=(i == 3))
		t.rotate("z", (rng.random() - 0.5) * 16).rotate("x", (rng.random() - 0.5) * 12)
		m.add(t.translate(x, 0, rz(x) * 0.45))
		tooth_x.append(x)

	# cord: two strands wound opposite ways, both on top in every gap between teeth
	gaps = [tooth_x[0] - 0.04] + [(a + b) / 2 for a, b in zip(tooth_x[:-1], tooth_x[1:])] + [tooth_x[-1] + 0.034]
	for sign in (1, -1):
		pts = []
		for u in np.linspace(-0.3, len(gaps) - 1 + 0.3, int((len(gaps) + 0.6) * 7)):
			x = float(np.interp(u, range(len(gaps)), gaps)) + (u - np.clip(u, 0, len(gaps) - 1)) * 0.05
			a = math.pi / 2 + sign * 2 * math.pi * u
			pts.append((x, ry(x) * 1.12 * math.cos(a), rz(x) * 1.12 * math.sin(a)))
		m.add(path_tube(rng, np.array(pts), radius=0.0048, segs=4, jitter=0.04, mat=ROPE))

	# grip: a leather strip wound on, each turn lapping the last; twine at both ends
	prof, z, r = [], 0.0, 0.0185
	for k in range(6):
		prof += [(r + 0.0032, z), (r + 0.0012, z + 0.0225), ]
		z += 0.024
	prof.append((r + 0.0032, z))
	m.add(lathe(prof, segs=10, mat=LEATHER, rng=rng, jitter=0.02).rotate("y", 90).translate(0.032, 0, 0))
	m.add(lashing(rng, 0.024, 0.0185, width=0.014, mat=ROPE, turns=2))
	m.add(lashing(rng, 0.172, 0.0185, width=0.026, mat=ROPE, turns=4))
	lo, hi = m.bounds()
	m.translate(-lo[0], 0, 0)
	return m.scale(L / (hi[0] - lo[0]), 1, 1), cells


def haft_uvs(mesh):
	"""After texture.assign_uvs: lay the haft's facets into its wood cell as one sheet - length along the grain
	(mirrored every third so it stays at 256 px/m), girth across it, seam on the tooth edge."""
	sel = np.where(mesh.mat == HAFT)[0]
	p = mesh.tris[sel]
	x0, x1 = p[..., 0].min(), p[..., 0].max()
	s = (p[..., 0] - x0) / (x1 - x0)
	rzs, rys = np.vectorize(rz)(s * L), np.vectorize(ry)(s * L)
	ang = (np.arctan2(p[..., 2] / rzs, p[..., 1] / rys) - math.pi / 2) % (2 * math.pi)
	wrap = (ang.max(1) - ang.min(1)) > math.pi
	ang[wrap] = np.where(ang[wrap] < math.pi, ang[wrap] + 2 * math.pi, ang[wrap])
	q = np.clip(s, 0, 1) * 3
	mid = q.mean(1, keepdims=True)
	f = np.where(mid > 2, q - 2, np.where(mid > 1, 2 - q, q))
	r, c = divmod(HAFT, texture.GRID)
	pad = 1.5 / texture.TEX
	u0, u1 = c / texture.GRID + pad, (c + 1) / texture.GRID - pad
	v0, v1 = 1 - (r + 1) / texture.GRID + pad, 1 - r / texture.GRID - pad
	mesh.uv[sel, :, 0] = u0 + np.clip(f, 0, 1) * (u1 - u0)
	mesh.uv[sel, :, 1] = v0 + ang / (2 * math.pi) * 0.85 * (v1 - v0)


def build():
	r = np.random.default_rng(2026 + sum(map(ord, "bone_sword")))
	mesh, cells = sword(r)
	mesh.drop_degenerate()
	texture.assign_uvs(mesh, cells, r)
	haft_uvs(mesh)
	return mesh, texture.render_texture(r, cells)


def main():
	out = os.path.join(HERE, "preview", "variants")
	mesh, tex = build()
	print(len(mesh.tris), "tris", mesh.bounds()[1] - mesh.bounds()[0])
	W = 1152
	sheet = Image.new("RGB", (W, 3 * 460), (58, 58, 62))
	for k, (az, el) in enumerate([(20.0, 22.0), (0.0, 4.0), (160.0, 30.0)]):
		im = preview.render(mesh, tex, size=768, azimuth=az, elevation=el)
		sheet.paste(im.crop((0, 230, 768, 537)).resize((W, 460), Image.NEAREST), (0, k * 460))
	sheet.save(os.path.join(out, "bone_sword_round4.png"))
	if "--viewer" in sys.argv:
		from make_viewer import write_viewer
		seed = 2026 + sum(map(ord, "bone_sword"))
		models = [("New: hand-built pass", mesh, tex)]
		for label, fn in [("Previous", lambda q: r3.sword(q, curve=0, pommel=False)), ("In game now", items_held.bone_sword)]:
			q = np.random.default_rng(seed)
			m2, c2 = fn(q)
			m2.drop_degenerate()
			texture.assign_uvs(m2, c2, q)
			models.append((label, m2, texture.render_texture(q, c2)))
		write_viewer(os.path.join(out, "bone_sword_viewer.html"), "Bone sword viewer", models)


if __name__ == "__main__":
	main()
