"""Bone sword round 8: a femur with bone splinters set into one edge (Mark 2026-12-04: exaggerate the bone
pommel, "make it look like a femur was taken and somebody inlayed bone splinters into it", no swelling at the hilt).
The shaft is straight and round; the knee end (two condyles) is the pommel. Two tips:
  head  - the hip end left on: ball joint and trochanter, the whole bone recognisable
  point - the far end snapped off on a slant, leaving a spike
Run: python Tools/item_models/bone_sword_round8.py [--viewer]   Nothing is written to Assets."""
import math, os, sys
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from itemgen import preview  # noqa: E402
import bone_sword_round7 as r7  # noqa: E402
from bone_sword_round7 import body, knob, ip, build, TOOTH, BODY, GRIP, SPLIT  # noqa: E402
from bone_sword_round5 import skin, L, PPM  # noqa: E402


def splinter(h, w0, t0, rake, snapped=False):
	"""A flake of bone: four flat faces, a sharp edge fore and aft, leaning toward the tip."""
	ss = [0, .3, .55, .72] if snapped else [0, .3, .6, .85, 1.0]
	rings = []
	for s in ss:
		f = w0 * (0.8 + 0.2 * s) + rake * h * s
		b = w0 * (-1 + 1.9 * s ** 1.4) + rake * h * s
		rings.append((((f + b) / 2, 0, h * s), (max((f - b) / 2, 0.0006), 0, 0), (0, max(t0 * (1 - s) ** 0.7, 0.0005), 0)))
	U = lambda i: 2 + ss[i] * h * PPM
	V = lambda j: 2 + j * 6.0
	return skin(rings, 4, TOOTH, lambda i, j: [(U(i), V(j)), (U(i), V(j + 1)), (U(i + 1), V(j + 1)), (U(i + 1), V(j))], (22, 50))


def femur(tip):
	def make(rng):
		butt = [(0, .020), (.028, .031), (.058, .023), (.095, .0178), (SPLIT, .0165)]
		if tip == "head":
			rz = ip(butt + [(.42, .0165), (.60, .0178), (L - .105, .0205), (L - .055, .026), (L - .014, .021), (L, .010)])
			cz = lambda x: 0.0
			x_end = L - 0.115
		else:
			rz = ip(butt + [(.42, .0165), (L - .17, .018), (L - .09, .015), (L - .03, .008), (L, .0025)])
			cz = ip([(0, 0), (L - .17, 0), (L, .013)])   # the break runs out to a point on the splinter edge
			x_end = L - 0.07
		ry = lambda x: rz(x) * 0.9
		parts = [body(rz, ry, cz, 0, SPLIT, GRIP, 16), body(rz, ry, cz, SPLIT, L, BODY, 24)]
		for sgn in (-1, 1):   # the knee end: two fat condyles side by side, the pommel
			parts.append(knob((0.024, 0, sgn * 0.0205), 0.029, squash=(1.0, 0.82, 0.92)))
		if tip == "head":
			parts.append(knob((L - 0.030, 0, 0.019), 0.0215, squash=(1.0, 0.85, 1.0)))    # trochanter, on the splinter edge
			parts.append(knob((L - 0.026, 0, -0.033), 0.0255, squash=(1.0, 0.95, 1.0)))   # the ball of the hip joint
		n = 11
		xs = np.linspace(0.275, x_end, n)
		hs = [.035, .050, .062, .030, .058, .070, .040, .066, .045, .055, .032]
		for i in range(n):
			x = xs[i] + (rng.random() - 0.5) * 0.020
			t, uv = splinter(hs[i] * (0.9 + 0.2 * rng.random()), 0.011 + 0.006 * rng.random(), 0.0065, 0.10 + 0.35 * rng.random(), snapped=i in (3, 8))
			t.rotate("z", (rng.random() - 0.5) * 22).rotate("x", (rng.random() - 0.5) * 16)
			parts.append((t.translate(x, 0, cz(x) + rz(x) * 0.5), uv))
		return parts
	return make


def main():
	out = os.path.join(HERE, "preview", "variants")
	built = [("A: whole femur", *build(femur("head"))), ("B: femur snapped to a point", *build(femur("point")))]
	W = 1152
	sheet = Image.new("RGB", (W, 4 * 400), (58, 58, 62))
	k = 0
	for label, mesh, tex in built:
		print(label, len(mesh.tris), "tris", np.round(mesh.bounds()[1] - mesh.bounds()[0], 3))
		for az, el in [(20.0, 22.0), (160.0, 30.0)]:
			im = preview.render(mesh, tex, size=768, azimuth=az, elevation=el)
			sheet.paste(im.crop((0, 250, 768, 517)).resize((W, 400), Image.NEAREST), (0, k * 400))
			k += 1
	sheet.save(os.path.join(out, "bone_sword_round8.png"))
	if "--viewer" in sys.argv:
		from make_viewer import write_viewer
		built.append(("Earlier: carved blade", *build(r7.blade)))
		write_viewer(os.path.join(out, "bone_sword_viewer.html"), "Bone sword viewer", built)


if __name__ == "__main__":
	main()
