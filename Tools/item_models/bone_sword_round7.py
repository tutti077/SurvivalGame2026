"""Bone sword round 7: the whole weapon out of bone (Mark 2026-12-04: "it shouldn't just be a wooden club with
bone jammed in it"). Three builds on round 5's skins and authored textures, no wood and no cord:
  jaw   - a jawbone: straight tooth line, belly swelling below it, enamel fangs standing in the bone
  blade - one long bone ground to a blade, the serration carved out of the same bone, knuckle left on the butt
  spine - a run of vertebra-like knuckles on a shaft, one fang per knuckle
Run: python Tools/item_models/bone_sword_round7.py [--viewer]   Nothing is written to Assets."""
import math, os, sys
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from itemgen import preview, texture, palette as P  # noqa: E402
from itemgen.mesh import Mesh  # noqa: E402
import bone_sword_round5 as r5  # noqa: E402
from bone_sword_round5 import skin, L, PPM  # noqa: E402

TOOTH, BODY, GRIP = 8, 9, 10
ip = lambda pts: (lambda x: float(np.interp(x, [p[0] for p in pts], [p[1] for p in pts])))
SPLIT = 0.19


def body(rzf, ryf, czf, x0, x1, mat, n):
	"""One length of the bone as a 12-sided skin; grain runs its length (mirrored in thirds when it is long)."""
	long = (x1 - x0) > 0.24
	xs = np.linspace(x0, x1, n)
	if long:
		xs = np.unique(np.concatenate([xs, [x0 + (x1 - x0) / 3, x0 + 2 * (x1 - x0) / 3]]))
	rings = [((x, 0, czf(x)), (0, ryf(x), 0), (0, 0, rzf(x))) for x in xs]
	s = lambda i: (xs[i] - x0) / (x1 - x0)
	U = (lambda i: 2 + (1 - abs((s(i) * 3) % 2 - 1)) * 60) if long else (lambda i: 2 + s(i) * (x1 - x0) * PPM)
	V = lambda j: 2 + j / 12 * 51
	return skin(rings, 12, mat, lambda i, j: [(U(i), V(j)), (U(i), V(j + 1)), (U(i + 1), V(j + 1)), (U(i + 1), V(j))],
				(30, 58), phase=math.pi / 2)


def fang(h, w0, t0, rake, snapped=False, mat=TOOTH):
	ss = [0, .22, .46, .68] if snapped else [0, .2, .45, .7, .88, 1.0]
	rings = []
	for s in ss:
		f = w0 * (0.75 + 0.5 * s) + rake * h * s
		b = w0 * (-1 + 2.25 * s ** 1.9) + rake * h * s
		rings.append((((f + b) / 2, 0, h * s), (max((f - b) / 2, 0.0007), 0, 0), (0, max(t0 * (1 - s) ** 0.6, 0.0006), 0)))
	U = lambda i: 2 + ss[i] * h * PPM
	V = lambda j: 2 + j * 6.0
	return skin(rings, 6, mat, lambda i, j: [(U(i), V(j)), (U(i), V(j + 1)), (U(i + 1), V(j + 1)), (U(i + 1), V(j))], (22, 50))


def knob(c, r, squash=(1, 1, 1)):
	rings = [((c[0] + r * squash[0] * math.cos(a), c[1], c[2]), (0, max(r * squash[1] * math.sin(a), 0.0006), 0), (0, 0, max(r * squash[2] * math.sin(a), 0.0006)))
			 for a in np.linspace(math.pi, 0, 6)]
	return skin(rings, 8, GRIP, lambda i, j: [(10 + 4 * i, 4 + 5 * j), (10 + 4 * i, 9 + 5 * j), (14 + 4 * i, 9 + 5 * j), (14 + 4 * i, 4 + 5 * j)], (30, 58))


def teeth(parts, rng, xs, heights, rakes, root_z, w0=0.036, t0=0.012, snapped=None, mat=TOOTH, twist=16):
	for i, x in enumerate(xs):
		x = x + (rng.random() - 0.5) * 0.010
		t, uv = fang(heights[i], w0 * (0.9 + 0.2 * rng.random()), t0, rakes[i], snapped=(i == snapped), mat=mat)
		t.rotate("z", (rng.random() - 0.5) * twist).rotate("x", (rng.random() - 0.5) * 10)
		parts.append((t.translate(x, 0, root_z(x)), uv))


GRIP_RZ = [(0, .0150), (.007, .0205), (.03, .0168), (.06, .0172), (.075, .0158), (.09, .0172), (.105, .0158), (.12, .0172), (.135, .0158), (.15, .0172), (SPLIT, .0165)]


def jaw(rng):
	rz = ip(GRIP_RZ + [(.27, .028), (.40, .038), (.58, .040), (.68, .032), (.725, .019), (L, .006)])
	ry = ip([(0, .013), (.007, .0175), (.03, .0143), (SPLIT, .014), (.27, .0115), (.60, .0115), (.70, .009), (L, .004)])
	top = ip([(0, .0165), (SPLIT, .0165), (.30, .021), (.60, .023), (L, .020)])
	cz = lambda x: top(x) - rz(x) if x > SPLIT else (top(x) - rz(x)) * 0   # tooth line stays straight, the belly hangs below
	czs = lambda x: (top(x) - rz(x)) * float(np.clip((x - SPLIT) / 0.06, 0, 1))
	parts = [body(rz, ry, czs, 0, SPLIT, GRIP, 14), body(rz, ry, czs, SPLIT, L, BODY, 22)]
	n = 7
	xs = np.linspace(0.305, L - 0.075, n)
	size = [0.80, 1.0, 1.12, 0.72, 1.06, 0.94, 0.78]
	hs = [(0.052 + 0.026 * math.sin(math.pi * (0.12 + 0.8 * i / (n - 1)))) * size[i] for i in range(n)]
	teeth(parts, rng, xs, hs, [0.10, 0.02, 0.16, 0.05, 0.20, 0.08, 0.14], lambda x: czs(x) + rz(x) - 0.009, w0=0.033, snapped=3)
	return parts


def blade(rng):
	rz = ip(GRIP_RZ + [(.26, .024), (.45, .0275), (.62, .0255), (.705, .017), (L, .004)])
	ry = ip([(0, .013), (.007, .0175), (.03, .0143), (SPLIT, .014), (.27, .0095), (.62, .0085), (L, .003)])
	cz = lambda x: 0.0
	parts = [body(rz, ry, cz, 0, SPLIT, GRIP, 14), body(rz, ry, cz, SPLIT, L, BODY, 22)]
	n = 12
	xs = np.linspace(0.275, L - 0.06, n)
	hs = [0.021 + 0.011 * math.sin(math.pi * (0.1 + 0.8 * i / (n - 1))) + 0.005 * (rng.random() - 0.5) for i in range(n)]
	teeth(parts, rng, xs, hs, [0.25 + 0.2 * rng.random() for _ in range(n)], lambda x: rz(x) * 0.72, w0=0.0175, t0=0.0075, mat=BODY, twist=8)
	for sgn in (-1, 1):   # the two condyles of the bone it was cut from
		parts.append(knob((0.012, 0, sgn * 0.0125), 0.0165, squash=(1.0, 0.95, 0.95)))
	return parts


def spine(rng):
	n = 6
	tx = np.linspace(0.30, L - 0.07, n)
	gaps = [tx[0] - 0.045] + [(a + b) / 2 for a, b in zip(tx[:-1], tx[1:])]
	base = ip(GRIP_RZ + [(.25, .0235), (.45, .029), (.62, .029), (.70, .024), (L - .012, .016), (L, .007)])
	rz = lambda x: base(x) * (1 - 0.30 * sum(math.exp(-((x - g) / 0.0075) ** 2) for g in gaps))
	ry = lambda x: rz(x) * 0.86
	cz = lambda x: 0.0
	parts = [body(rz, ry, cz, 0, SPLIT, GRIP, 14)]
	xs = sorted(set([SPLIT, L, L - 0.012] + [round(v, 5) for g in gaps for v in (g - 0.011, g, g + 0.011)] + [round(float(t), 5) for t in tx] + [round(float(t) + 0.02, 5) for t in tx[:-1]] + [L - 0.035]))
	third = [SPLIT + (L - SPLIT) / 3, SPLIT + 2 * (L - SPLIT) / 3]
	xs = np.array(sorted(set(xs + third)))
	rings = [((x, 0, 0), (0, ry(x), 0), (0, 0, rz(x))) for x in xs]
	s = lambda i: (xs[i] - SPLIT) / (L - SPLIT)
	U = lambda i: 2 + (1 - abs((s(i) * 3) % 2 - 1)) * 60
	V = lambda j: 2 + j / 12 * 51
	parts.append(skin(rings, 12, BODY, lambda i, j: [(U(i), V(j)), (U(i), V(j + 1)), (U(i + 1), V(j + 1)), (U(i + 1), V(j))], (30, 58), phase=math.pi / 2))
	size = [0.85, 1.05, 1.15, 1.0, 0.72, 0.85]
	hs = [0.075 * size[i] for i in range(n)]
	teeth(parts, rng, tx, hs, [0.12, 0.04, 0.18, 0.08, 0.05, 0.16], lambda x: rz(x) * 0.5, w0=0.030, t0=0.012, snapped=4)
	return parts


def paint(img, rng):
	a = np.asarray(r5.paint(img, rng)).copy()

	def rows(mat, tones, crack, n_cracks):
		r, c = divmod(mat, texture.GRID)
		w = a[r * 64:(r + 1) * 64, c * 64:(c + 1) * 64]
		t = 1
		for y in range(64):
			if rng.random() < 0.3:
				t = int(np.clip(t + rng.choice([-1, 1]), 0, len(tones) - 1))
			w[y, :] = tones[t]
		for y in rng.choice(np.arange(3, 60), n_cracks, replace=False):
			x0 = int(rng.integers(0, 34)); w[y, x0:x0 + int(rng.integers(10, 26))] = crack
	# old weathered bone for the body: warmer and a step darker than the enamel of the teeth
	rows(BODY, [(214, 199, 166), (206, 190, 156), (198, 181, 146), (190, 172, 137)], (164, 144, 110), 6)
	# the grip: the same bone darkened by hands
	rows(GRIP, [(204, 188, 154), (197, 180, 146), (190, 172, 138), (182, 164, 130)], (154, 134, 102), 8)   # only a shade under the body: a browner grip read as wood
	return Image.fromarray(a, "RGB")


def build(fn):
	r = np.random.default_rng(2026 + sum(map(ord, "bone_sword")))
	m, spans = Mesh(), []
	for part, uv in fn(r):
		spans.append((len(m.tris), uv))
		m.add(part)
	lo, hi = m.bounds()
	m.translate(-lo[0], 0, 0).scale(L / (hi[0] - lo[0]), 1, 1)
	cells = [P.wood_handle(), P.bone(), P.bone_dirty(), P.rope(), P.leather_dark(), P.wood_end()]
	texture.assign_uvs(m, cells, r)
	for start, uv in spans:
		mats = m.mat[start:start + len(uv)]
		rr, cc = np.divmod(mats, texture.GRID)
		m.uv[start:start + len(uv), :, 0] = (cc[:, None] * 64 + uv[..., 0]) / texture.TEX
		m.uv[start:start + len(uv), :, 1] = 1 - (rr[:, None] * 64 + uv[..., 1]) / texture.TEX
	return m, paint(texture.render_texture(r, cells), r)


def main():
	out = os.path.join(HERE, "preview", "variants")
	built = [("A: jawbone", *build(jaw)), ("B: carved bone blade", *build(blade)), ("C: spine club", *build(spine))]
	W = 1152
	sheet = Image.new("RGB", (W, 6 * 400), (58, 58, 62))
	k = 0
	for label, mesh, tex in built:
		print(label, len(mesh.tris), "tris", np.round(mesh.bounds()[1] - mesh.bounds()[0], 3))
		for az, el in [(20.0, 22.0), (160.0, 30.0)]:
			im = preview.render(mesh, tex, size=768, azimuth=az, elevation=el)
			sheet.paste(im.crop((0, 250, 768, 517)).resize((W, 400), Image.NEAREST), (0, k * 400))
			k += 1
	sheet.save(os.path.join(out, "bone_sword_round7.png"))
	if "--viewer" in sys.argv:
		from make_viewer import write_viewer
		built.append(("Wood version", *r5.build("bands")))
		write_viewer(os.path.join(out, "bone_sword_viewer.html"), "Bone sword viewer", built)


if __name__ == "__main__":
	main()
