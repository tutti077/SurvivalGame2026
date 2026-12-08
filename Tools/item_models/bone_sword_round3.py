"""Bone sword round 3: the shipped builder (V0) with knobs - curve, tooth count, rake, size spread.
Run: python Tools/item_models/bone_sword_round3.py  ->  preview/variants/bone_sword_round3.png. Nothing written to Assets."""
import math, os, sys
import numpy as np
from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from itemgen import preview, texture, palette as P, items_held  # noqa: E402
from itemgen.mesh import blob, path_tube, prism, lathe  # noqa: E402
from itemgen.items_held import lashing  # noqa: E402


def sword(rng, curve=1.0, n=7, rake=0.0, hook=0.0, spread=0.0, tooth_scale=1.0, pommel=True):
	cells = [P.wood_handle(), P.bone(), P.bone_dirty(), P.rope(), P.leather_dark(), P.wood_end()]
	L, GRIP = 0.68 * 1.1, 0.2

	def centre(x):
		if x <= GRIP or curve == 0:
			return 0.0, 0.0
		s = (x - GRIP) / (L - GRIP)
		z = 0.05 * math.sin(math.pi * s) ** 1.2 - 0.025 * s
		dz = (0.05 * 1.2 * math.sin(math.pi * s) ** 0.2 * math.cos(math.pi * s) * math.pi - 0.025) / (L - GRIP)
		return z * curve, math.atan(dz * curve)

	def radius(x):
		return float(np.interp(x, [0.0, 0.03, 0.17, 0.27, 0.44, 0.61, 0.71, L], [0.02, 0.017, 0.017, 0.026, 0.035, 0.039, 0.034, 0.022]))

	xs = np.linspace(0, L, 22)
	path = np.array([(x, 0, centre(x)[0]) for x in xs])
	m = path_tube(rng, path, radius=1.0, segs=7, jitter=0.07, radius_fn=lambda t: radius(t * L), mat=0, cap_mat=5)
	m.scale(1, 0.8, 1)

	def place(part, x, lift=0.0):
		z, phi = centre(x)
		part.rotate("y", -math.degrees(phi))
		return part.translate(x - math.sin(phi) * lift, 0, z + math.cos(phi) * lift)

	tooth_x = np.linspace(0.315, L - 0.055, n)
	pitch = tooth_x[1] - tooth_x[0]
	for i, x in enumerate(tooth_x):
		s = i / (n - 1)
		h = (0.052 + 0.03 * math.sin(math.pi * (0.12 + 0.8 * s)) + 0.006 * (rng.random() - 0.5)) * tooth_scale
		h *= 1 + spread * (rng.random() - 0.5) * 2
		w = min(0.038 + 0.25 * (h - 0.052), pitch * 0.72)   # every tooth laps over the root of the next
		r = rake * (0.8 + 0.4 * rng.random())                # how far the point runs ahead of the root
		k = hook                                             # hollow in the back edge: a claw, not a triangle
		outline = [(-w, 0), (w * 0.75, 0), (w * 1.0 + r * h * 0.3, h * 0.45), (w * 1.25 + r * h, h),
				   (w * 0.2 + r * h * (0.62 - 0.25 * k), h * (0.72 - 0.1 * k)), (-w * 0.7 + r * h * 0.1, h * (0.36 - 0.08 * k))]
		th = 0.028
		tooth = prism(outline, th, mat=1, side_mat=1, rng=rng, jitter=0.004)
		tooth.rotate("x", 90).translate(0, th / 2, 0)
		pts = tooth.tris.reshape(-1, 3)
		pts[:, 1] *= 1 - 0.75 * np.clip(pts[:, 2] / h, 0, 1)
		tooth.tris = pts.reshape(-1, 3, 3)
		tooth.mat[tooth.centroids()[:, 2] < h * 0.3] = 2
		tooth.rotate("x", (rng.random() - 0.5) * 14)
		m.add(place(tooth, x, lift=radius(x) * 0.55))

	def turn(x, tilt):
		r = radius(x)
		ring = lathe([(r * 1.02, -0.007), (r * 1.2, -0.004), (r * 1.2, 0.004), (r * 1.02, 0.007)], segs=6, mat=3, rng=rng, jitter=0.1)
		ring.scale(1, 0.84, 1).rotate("y", 90).rotate("y", tilt)
		return place(ring, x)

	gaps = [(a + b) / 2 for a, b in zip(tooth_x[:-1], tooth_x[1:])] + [tooth_x[0] - 0.04]
	for x in gaps:
		m.add(turn(x, 30)); m.add(turn(x, -30))
	grip = lathe([(0.017, 0), (0.02, 0.02), (0.018, 0.07), (0.02, 0.12), (0.018, 0.145)], segs=7, mat=4, rng=rng, jitter=0.1)
	m.add(grip.rotate("y", 90).translate(0.04, 0, 0))
	m.add(lashing(rng, 0.045, 0.017, width=0.025, mat=3, turns=3))
	m.add(lashing(rng, 0.165, 0.017, width=0.03, mat=3, turns=4))
	knob = blob(rng, 0.029, subdiv=1, jitter=0.25, noise=0.15, scale=(0.85, 1.0, 1.25), mat=0).translate(0.022, 0, 0)  # built either way: keeps the random stream
	if pommel:
		m.add(knob)
	m.add(place(blob(rng, 0.027, subdiv=1, jitter=0.2, noise=0.15, scale=(1.0, 0.8, 1.1), mat=0), L - 0.022))
	lo, hi = m.bounds()
	m.translate(-lo[0], 0, 0)
	return m.scale(L / (hi[0] - lo[0]), 1, 1), cells


ROUND3 = [
	("S1 V0 made straight", dict(curve=0)),
	("S2 straight, 10 teeth", dict(curve=0, n=10)),
	("S3 straight, 10 teeth raked forward", dict(curve=0, n=10, rake=0.5, hook=0.6)),
	("S4 straight, 12 hooked teeth", dict(curve=0, n=12, rake=0.8, hook=1.0)),
	("S5 straight, 10 raked, uneven sizes", dict(curve=0, n=10, rake=0.6, hook=0.8, spread=0.25)),
	("S6 straight, 9 bigger raked teeth", dict(curve=0, n=9, rake=0.6, hook=0.8, tooth_scale=1.25)),
	("S7 half curve, 10 raked teeth", dict(curve=0.5, n=10, rake=0.5, hook=0.6)),
]


def main():
	out = os.path.join(HERE, "preview", "variants")
	os.makedirs(out, exist_ok=True)
	seed = 2026 + sum(map(ord, "bone_sword"))
	rng = np.random.default_rng(seed)
	jobs = [("V0 current", *items_held.bone_sword(rng), rng)]
	for name, kw in ROUND3:
		r = np.random.default_rng(seed)
		jobs.append((name, *sword(r, **kw), r))
	font = ImageFont.load_default(size=26)
	W, H, LH = 1152, 420, 36
	sheet = Image.new("RGB", (W, len(jobs) * (H + LH)), (30, 30, 30))
	d = ImageDraw.Draw(sheet)
	for k, (name, mesh, cells, r) in enumerate(jobs):
		mesh.drop_degenerate()
		texture.assign_uvs(mesh, cells, r)
		im = preview.render(mesh, texture.render_texture(r, cells), size=768, azimuth=20.0, elevation=22.0)
		sheet.paste(im.crop((0, 246, 768, 526)).resize((W, H), Image.NEAREST), (0, k * (H + LH)))
		d.text((10, k * (H + LH) + H + 3), f"{name} - {len(mesh.tris)} tris", fill=(235, 235, 235), font=font)
		print(f"{name:40s} {len(mesh.tris)} tris")
	sheet.save(os.path.join(out, "bone_sword_round3.png"))


def pick():
	"""The chosen direction on its own, two views: S1 (V0 made straight) without the pommel."""
	out = os.path.join(HERE, "preview", "variants")
	r = np.random.default_rng(2026 + sum(map(ord, "bone_sword")))
	mesh, cells = sword(r, curve=0, pommel=False)
	mesh.drop_degenerate()
	texture.assign_uvs(mesh, cells, r)
	tex = texture.render_texture(r, cells)
	W = 1152
	sheet = Image.new("RGB", (W, 2 * 460), (58, 58, 62))
	for k, (az, el) in enumerate([(20.0, 22.0), (0.0, 4.0)]):
		im = preview.render(mesh, tex, size=768, azimuth=az, elevation=el)
		sheet.paste(im.crop((0, 230, 768, 537)).resize((W, 460), Image.NEAREST), (0, k * 460))
	sheet.save(os.path.join(out, "bone_sword_pick.png"))
	lo, hi = mesh.bounds()
	print(len(mesh.tris), "tris", hi - lo)


def viewer():
	"""Interactive 3D page: the pick beside the shipped model. preview/variants/bone_sword_viewer.html"""
	from make_viewer import write_viewer
	seed = 2026 + sum(map(ord, "bone_sword"))
	models = []
	for label, fn in [("New: straight, no pommel", lambda r: sword(r, curve=0, pommel=False)), ("Current in game", items_held.bone_sword)]:
		r = np.random.default_rng(seed)
		mesh, cells = fn(r)
		mesh.drop_degenerate()
		texture.assign_uvs(mesh, cells, r)
		models.append((label, mesh, texture.render_texture(r, cells)))
	write_viewer(os.path.join(HERE, "preview", "variants", "bone_sword_viewer.html"), "Bone sword viewer", models)


if __name__ == "__main__":
	viewer() if "--viewer" in sys.argv else pick() if "--pick" in sys.argv else main()
