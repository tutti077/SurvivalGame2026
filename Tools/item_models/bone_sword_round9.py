"""Bone sword round 9: the femur, pommel grown out of the shaft (Mark 2026-12-04: the knuckles were "very clearly
just dropped on, the weapon hilt should have them part of it"; no joint at the far end; teeth as on the carved blade).
The grip and the knee end are ONE skin: the shaft flares, pinches into two lobes, and the end face domes over each
lobe with a groove between. No separate spheres anywhere.
Run: python Tools/item_models/bone_sword_round9.py [--viewer]   Nothing is written to Assets."""
import math, os, sys
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from itemgen import preview  # noqa: E402
from itemgen.mesh import Mesh  # noqa: E402
import bone_sword_round7 as r7  # noqa: E402
import bone_sword_round8 as r8  # noqa: E402
from bone_sword_round7 import body, fang, ip, build, BODY, SPLIT  # noqa: E402
from bone_sword_round5 import L, PPM  # noqa: E402

SEGS = 12


def skin_g(g, centres, mat, quad_uv):
	"""A skin through an explicit grid g[ring, side 0..SEGS] (last column repeats the first)."""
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
			out = (q[0] + q[1] + q[2] + q[3]) / 4 - mid
			put([q[0], q[1], q[2]], [uv[0], uv[1], uv[2]], out)
			put([q[0], q[2], q[3]], [uv[0], uv[2], uv[3]], out)
	c0 = g[0, :segs].mean(0)
	for j in range(segs):   # close the small hole in the middle of the end face
		put([c0, g[0, j], g[0, j + 1]], [quad_uv(0, j)[0]] * 3, c0 - centres[0])
	return Mesh(np.array(tris), np.full(len(tris), mat)), np.array(uvs, float)


XB = 0.014   # where the side wall of the knee end meets its end face
RZ = ip([(XB, .039), (.026, .045), (.042, .040), (.060, .027), (.085, .0195), (.12, .017), (SPLIT, .0165)])
RY = ip([(XB, .021), (.026, .0245), (.042, .022), (.060, .018), (.085, .016), (.12, .0152), (SPLIT, .0165 * 0.9)])


def grip_and_pommel():
	th = [math.pi / 2 + 2 * math.pi * j / SEGS for j in range(SEGS + 1)]
	flare = lambda x: float(np.clip((0.07 - x) / 0.05, 0, 1))

	def pt(x, t, s=1.0):
		y = RY(x) * math.cos(t) * (1 - 0.30 * flare(x) * math.cos(t) ** 2) * s   # pinched between the two lobes
		return y, RZ(x) * math.sin(t) * s

	rows, centres = [], []
	for s in (0.07, 0.30, 0.55, 0.78, 0.94):   # the end face: a dome over each lobe, a groove between them
		row = []
		for t in th:
			y, z = pt(XB, t, s)
			lobe = 0.18 + 0.82 * min(1.0, abs(s * math.sin(t)) / 0.5)
			row.append((XB - 0.018 * math.sqrt(1 - s * s) * lobe, y, z))
		rows.append(row); centres.append((XB + 0.02, 0, 0))
	for x in (XB, .020, .026, .034, .042, .051, .060, .072, .085, .10, .12, .145, .17, SPLIT):
		rows.append([(x, *pt(x, t)) for t in th]); centres.append((x, 0, 0))
	g, centres = np.array(rows, float), np.array(centres, float)
	run = np.concatenate([[0], np.cumsum(np.linalg.norm(np.diff(g[:, 0], axis=0), axis=1))]) * PPM
	U = lambda i: 2 + min(run[i] * 60 / max(run[-1], 60), 60)
	V = lambda j: 2 + j / SEGS * 51
	return skin_g(g, centres, BODY, lambda i, j: [(U(i), V(j)), (U(i), V(j + 1)), (U(i + 1), V(j + 1)), (U(i + 1), V(j))])


def femur(rng):
	rz = ip([(0, .0165), (SPLIT, .0165), (.42, .0165), (L - .17, .018), (L - .09, .015), (L - .03, .008), (L, .0025)])
	ry = lambda x: rz(x) * 0.9
	cz = ip([(0, 0), (L - .17, 0), (L, .013)])
	parts = [grip_and_pommel(), body(rz, ry, cz, SPLIT, L, BODY, 24)]
	# teeth: the carved blade's - small hooked fangs of the same bone, a serrated edge
	n = 12
	xs = np.linspace(0.275, L - 0.07, n)
	hs = [0.021 + 0.011 * math.sin(math.pi * (0.1 + 0.8 * i / (n - 1))) + 0.005 * (rng.random() - 0.5) for i in range(n)]
	r7.teeth(parts, rng, xs, hs, [0.25 + 0.2 * rng.random() for _ in range(n)], lambda x: cz(x) + rz(x) * 0.62, w0=0.0175, t0=0.0075, mat=BODY, twist=8)
	return parts


def main():
	out = os.path.join(HERE, "preview", "variants")
	built = [("New: one-piece femur", *build(femur))]
	mesh, tex = built[0][1], built[0][2]
	print(len(mesh.tris), "tris", np.round(mesh.bounds()[1] - mesh.bounds()[0], 3))
	W = 1152
	sheet = Image.new("RGB", (W, 4 * 400), (58, 58, 62))
	for k, (az, el) in enumerate([(20.0, 22.0), (0.0, 4.0), (160.0, 30.0), (60.0, 20.0)]):
		im = preview.render(mesh, tex, size=768, azimuth=az, elevation=el)
		sheet.paste(im.crop((0, 250, 768, 517)).resize((W, 400), Image.NEAREST), (0, k * 400))
	sheet.save(os.path.join(out, "bone_sword_round9.png"))
	if "--viewer" in sys.argv:
		from make_viewer import write_viewer
		built.append(("Previous: knobs dropped on", *build(r8.femur("head"))))
		built.append(("Earlier: carved blade", *build(r7.blade)))
		write_viewer(os.path.join(out, "bone_sword_viewer.html"), "Bone sword viewer", built)


if __name__ == "__main__":
	main()
