"""Bone sword round 10: the one-piece femur with a smaller pommel and three ways to end the far end that are
not a needle point (Mark 2026-12-04):
  break  - the bone snapped across: a ragged rim around the hollow of the marrow
  chisel - a short slanted cut, thick to the very end, like a tanto
  fang   - the shaft ends blunt and the tooth row finishes in one big forward fang
Shaft, grip and pommel are still single skins. Run: python Tools/item_models/bone_sword_round10.py [--viewer]"""
import math, os, sys
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from itemgen import preview  # noqa: E402
from itemgen.mesh import Mesh  # noqa: E402
import bone_sword_round7 as r7  # noqa: E402
import bone_sword_round9 as r9  # noqa: E402
from bone_sword_round7 import fang, ip, build, BODY, SPLIT  # noqa: E402
from bone_sword_round5 import L, PPM  # noqa: E402

SEGS = 12
TH = [math.pi / 2 + 2 * math.pi * j / SEGS for j in range(SEGS + 1)]


def skin_g(g, centres, mat, quad_uv, flip=(), close_last=True):
	tris, uvs = [], []

	def put(p, uv, out):
		p = np.array(p)
		if np.dot(np.cross(p[1] - p[0], p[2] - p[0]), out) < 0:
			p, uv = p[[0, 2, 1]], [uv[0], uv[2], uv[1]]
		if np.linalg.norm(np.cross(p[1] - p[0], p[2] - p[0])) > 1e-12:
			tris.append(p); uvs.append(uv)

	n, segs = g.shape[0], g.shape[1] - 1
	for i in range(n - 1):
		mid = (centres[i] + centres[i + 1]) / 2
		for j in range(segs):
			q = [g[i, j], g[i, j + 1], g[i + 1, j + 1], g[i + 1, j]]
			uv = quad_uv(i, j)
			out = ((q[0] + q[1] + q[2] + q[3]) / 4 - mid) * (-1 if i in flip else 1)
			put([q[0], q[1], q[2]], [uv[0], uv[1], uv[2]], out)
			put([q[0], q[2], q[3]], [uv[0], uv[2], uv[3]], out)
	for row, out, k in ((0, np.array([-1.0, 0, 0]), 0), (n - 1, np.array([1.0, 0, 0]), n - 2)):
		if row == n - 1 and not close_last:
			continue
		# A flat end. No fan of triangles to a centre point, each in its own colour (MODEL_RULES.md, Mark 2026-12-06):
		# four-sided strips across the cut, all in one colour, so the end reads as one flat face.
		one = [quad_uv(k, 0)[0]] * 3
		if segs % 2 == 0:
			for j in range(segs // 2 - 1):
				q = [g[row, j], g[row, j + 1], g[row, segs - 2 - j], g[row, segs - 1 - j]]
				put([q[0], q[1], q[2]], one, out); put([q[0], q[2], q[3]], one, out)
		else:
			c = g[row, :segs].mean(0)
			for j in range(segs):
				put([c, g[row, j], g[row, j + 1]], one, out)
	return Mesh(np.array(tris), np.full(len(tris), mat)), np.array(uvs, float)


def grip_and_pommel(k):
	"""k scales how far the knee end swells past the shaft (1 = round 9's)."""
	XB = 0.014
	RZ = lambda x: 0.0165 + (r9.RZ(x) - 0.0165) * k
	RY = lambda x: 0.01485 + (r9.RY(x) - 0.01485) * k
	flare = lambda x: float(np.clip((0.07 - x) / 0.05, 0, 1))

	def pt(x, t, s=1.0):
		return RY(x) * math.cos(t) * (1 - 0.30 * flare(x) * math.cos(t) ** 2) * s, RZ(x) * math.sin(t) * s

	rows, centres = [], []
	for s in (0.07, 0.30, 0.55, 0.78, 0.94):
		row = []
		for t in TH:
			y, z = pt(XB, t, s)
			lobe = 0.12 + 0.88 * min(1.0, abs(s * math.sin(t)) / 0.5)
			row.append((XB - (0.006 + 0.014 * k) * math.sqrt(1 - s * s) * lobe, y, z))
		rows.append(row); centres.append((XB + 0.02, 0, 0))
	for x in (XB, .020, .026, .034, .042, .051, .060, .072, .085, .10, .12, .145, .17, SPLIT):
		rows.append([(x, *pt(x, t)) for t in TH]); centres.append((x, 0, 0))
	g, centres = np.array(rows, float), np.array(centres, float)
	run = np.concatenate([[0], np.cumsum(np.linalg.norm(np.diff(g[:, 0], axis=0), axis=1))]) * PPM
	U = lambda i: 2 + min(run[i] * 60 / max(run[-1], 60), 60)
	V = lambda j: 2 + j / SEGS * 51
	return skin_g(g, centres, BODY, lambda i, j: [(U(i), V(j)), (U(i), V(j + 1)), (U(i + 1), V(j + 1)), (U(i + 1), V(j))], close_last=False)


def shaft(rz, ry, cz, x_end, end):
	xs = np.unique(np.concatenate([np.linspace(SPLIT, x_end, 22), [SPLIT + (x_end - SPLIT) / 3, SPLIT + 2 * (x_end - SPLIT) / 3]]))
	ring = lambda x, s=1.0, dx=None: [(x + (dx[j % SEGS] if dx else 0), ry(x) * math.cos(t) * s, cz(x) + rz(x) * math.sin(t) * s) for j, t in enumerate(TH)]
	rows = [ring(x) for x in xs]
	us = [(x - SPLIT) / (x_end - SPLIT) for x in xs]
	centres = [(x, 0, cz(x)) for x in xs]
	flip = ()
	if end == "break":
		jag = [.004, -.014, -.003, -.018, -.006, -.012, .006, -.016, -.002, -.010, -.005, -.015]
		rows[-1] = ring(x_end, 1.0, jag)
		n = len(rows)
		rows += [[(x_end - 0.020, y * 0.70, cz(x_end) + (z - cz(x_end)) * 0.70) for _, y, z in ring(x_end)],
				 [(x_end - 0.030, y * 0.25, cz(x_end) + (z - cz(x_end)) * 0.25) for _, y, z in ring(x_end)]]
		us += [1.0, 0.9]
		centres += [(x_end + 0.08, 0, cz(x_end))] * 2
		centres[n - 1] = centres[n - 1]
		flip = (n - 1, n)
	elif end == "dome":
		for dx, s in ((0.006, 0.86), (0.011, 0.58), (0.014, 0.2)):
			rows.append([(x_end + dx, y * s, cz(x_end) + (z - cz(x_end)) * s) for _, y, z in ring(x_end)])
			us.append(1.0); centres.append((x_end, 0, cz(x_end)))
	g, centres = np.array(rows, float), np.array(centres, float)
	if end == "break":   # the hollow's faces look out of the open end: judge them from a point beyond it
		pass
	U = lambda i: 2 + (1 - abs((us[i] * 3) % 2 - 1)) * 60
	V = lambda j: 2 + j / SEGS * 51
	return skin_g(g, centres, BODY, lambda i, j: [(U(i), V(j)), (U(i), V(j + 1)), (U(i + 1), V(j + 1)), (U(i + 1), V(j))], flip=flip)


def femur(tip, pommel=0.7):
	def make(rng):
		if tip == "break":
			x_end = L - 0.01
			rz = ip([(0, .0165), (.42, .0165), (x_end - .10, .0185), (x_end, .0205)])
			cz = lambda x: 0.0
			t_end = x_end - 0.045
		elif tip == "chisel":
			x_end = L
			rz = ip([(0, .0165), (.42, .0165), (L - .11, .0195), (L - .065, .0195), (L, .0065)])
			cz = ip([(0, 0), (L - .065, 0), (L, .0125)])   # the back sweeps up to the tooth edge
			t_end = L - 0.05
		else:
			x_end = L - 0.06
			rz = ip([(0, .0165), (.42, .0165), (x_end - .09, .0185), (x_end, .0195)])
			cz = lambda x: 0.0
			t_end = x_end - 0.065
		ry = (lambda x: rz(x) * (0.9 - 0.45 * float(np.clip((x - (L - .065)) / .065, 0, 1)))) if tip == "chisel" else (lambda x: rz(x) * 0.9)
		parts = [grip_and_pommel(pommel), shaft(rz, ry, cz, x_end, {"break": "break", "chisel": "point", "fang": "dome"}[tip])]
		n = 12 if tip != "fang" else 10
		xs = np.linspace(0.275, t_end, n)
		hs = [0.021 + 0.011 * math.sin(math.pi * (0.1 + 0.8 * i / (n - 1))) + 0.005 * (rng.random() - 0.5) for i in range(n)]
		r7.teeth(parts, rng, xs, hs, [0.25 + 0.2 * rng.random() for _ in range(n)], lambda x: cz(x) + rz(x) * 0.62, w0=0.0175, t0=0.0075, mat=BODY, twist=8)
		if tip == "fang":   # the row ends in one big tooth thrown forward past the end of the bone
			t, uv = fang(0.085, 0.030, 0.0125, 0.35, mat=BODY)
			t.rotate("y", 38)
			parts.append((t.translate(x_end - 0.030, 0, rz(x_end) * 0.25), uv))
		return parts
	return make


def main():
	out = os.path.join(HERE, "preview", "variants")
	built = [("A: broken end", *build(femur("break"))), ("B: chisel tip", *build(femur("chisel"))), ("C: fang at the tip", *build(femur("fang")))]
	W = 1152
	sheet = Image.new("RGB", (W, 6 * 400), (58, 58, 62))
	k = 0
	for label, mesh, tex in built:
		print(label, len(mesh.tris), "tris", np.round(mesh.bounds()[1] - mesh.bounds()[0], 3))
		for az, el in [(20.0, 22.0), (150.0, 25.0)]:
			im = preview.render(mesh, tex, size=768, azimuth=az, elevation=el)
			sheet.paste(im.crop((0, 250, 768, 517)).resize((W, 400), Image.NEAREST), (0, k * 400))
			k += 1
	sheet.save(os.path.join(out, "bone_sword_round10.png"))
	if "--viewer" in sys.argv:
		from make_viewer import write_viewer
		built.append(("Previous: point, big pommel", *build(r9.femur)))
		write_viewer(os.path.join(out, "bone_sword_viewer.html"), "Bone sword viewer", built)


if __name__ == "__main__":
	main()
