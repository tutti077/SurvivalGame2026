"""Bone sword design study: 20 variations on one contact sheet, nothing written into Assets.
V0 is the shipped bone_sword builder untouched. Run:  python Tools/item_models/bone_sword_variants.py
Output: Tools/item_models/preview/variants/bone_sword_variants.png (+ one png per variation)."""
import math, os, sys
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from itemgen import preview, texture, palette as P  # noqa: E402
from itemgen.mesh import blob, prism, lathe  # noqa: E402
from itemgen.kit import loft  # noqa: E402
from itemgen import items_held  # noqa: E402

L, GRIP = 0.748, 0.20
WOOD, BONE, BONE_D, ROPE, LEATHER, WOOD_END, WOOD_DARK = range(7)
CELLS = lambda: [P.wood_handle(), P.bone(), P.bone_dirty(), P.rope(), P.leather_dark(), P.wood_end(), P.bark_dark()]

# half-height (rz) of the body along x in metres, per form: (xs, rz values, flat thickness ry in the head or None = round)
FORMS = {
	"club":    ([0, .03, .17, .27, .44, .61, .71, L], [.020, .017, .017, .026, .035, .039, .034, .020], None),
	"paddle":  ([0, .03, .19, .27, .36, .66, .72, L], [.020, .017, .017, .030, .042, .042, .034, .016], .013),
	"leaf":    ([0, .03, .19, .27, .45, .60, .70, L], [.020, .017, .017, .028, .048, .046, .030, .008], .012),
	"cleaver": ([0, .03, .19, .30, .45, .62, .71, L], [.020, .017, .017, .024, .040, .062, .060, .034], .012),
	"jaw":     ([0, .03, .19, .26, .40, .60, .70, L], [.021, .018, .018, .030, .036, .042, .040, .026], .014),
	"rib":     ([0, .03, .19, .27, .42, .60, .70, L], [.020, .017, .017, .027, .033, .030, .020, .005], .010),
	"plank":   ([0, .03, .19, .27, .36, .62, .70, L], [.020, .017, .017, .027, .033, .034, .030, .019], .017),
	"femur":   ([0, .02, .06, .19, .40, .62, .69, L], [.030, .034, .019, .018, .020, .024, .040, .030], None),
}


def build(rng, form="club", body=WOOD, curve=0.05, teeth=(), binds=3, grip="leather", pommel="knob",
		  segs=6, rings=11, jitter=0.05, tip_tooth=0.0, edge_strip=False, lean=0.0, irregular=0.0,
		  rope_between=False, splay=0.0):
	xs, rzs, flat = FORMS[form]
	rz = lambda x: float(np.interp(x, xs, rzs))

	def ry(x):
		if flat is None:
			return rz(x) * 0.8
		k = float(np.clip((x - GRIP) / 0.09, 0, 1))  # round grip easing into the flat head
		return rz(x) * 0.8 * (1 - k) + flat * k

	def cz(x):
		if x <= GRIP:
			return 0.0
		s = (x - GRIP) / (L - GRIP)
		return curve * math.sin(math.pi * s) ** 1.2 - curve * 0.5 * s

	slope = lambda x: math.degrees(math.atan((cz(x + .01) - cz(x - .01)) / .02))
	ts = np.unique(np.concatenate([np.linspace(0, 1, rings + 1), [GRIP / L, .03 / L]]))
	m = loft(rng, L, lambda t: ry(t * L), lambda t: rz(t * L), cz=lambda t: cz(t * L), segs=segs, mat=body,
			 jitter=jitter, rings_t=ts)
	if body == WOOD:
		m.mat[m.centroids()[:, 0] > L - 0.012] = WOOD_END

	def tooth(x, h, w, shape, side, th=0.026, ln=0.0, roll=0.0):
		if shape == "fang":
			o = [(-w, 0), (w * .75, 0), (w, h * .45), (w * 1.25, h), (w * .2, h * .72), (-w * .7, h * .36)]
		elif shape == "spike":  # a long bone splinter leaning toward the tip
			o = [(-w, 0), (w, 0), (w * .9 + ln * h * .5, h * .5), (ln * h + w * .1, h), (ln * h * .42 - w * .7, h * .5)]
		elif shape == "shark":
			o = [(-w, 0), (w, 0), (w * .55, h)]
		else:  # shard: a snapped flake
			o = [(-w, 0), (w, 0), (w * 1.05, h * .62), (w * .2, h), (-w * .85, h * .5)]
		t = prism(o, th, mat=BONE, side_mat=BONE, rng=rng, jitter=0.003)
		t.rotate("x", 90).translate(0, th / 2, 0)
		pts = t.tris.reshape(-1, 3)
		pts[:, 1] *= 1 - 0.8 * np.clip(pts[:, 2] / h, 0, 1)
		t.tris = pts.reshape(-1, 3, 3)
		t.mat[t.centroids()[:, 2] < h * 0.28] = BONE_D
		t.rotate("x", (rng.random() - 0.5) * 10 + roll)
		if side < 0:
			t.rotate("x", 180)
		t.rotate("y", -slope(x))
		return t.translate(x, 0, cz(x) + side * rz(x) * 0.6)

	def band(x, w=0.016, mat=ROPE, fat=1.16, tilt=0.0):
		if tilt:  # a light crossed turn: one ridge, open ends
			r = lathe([(0.98, -w / 2), (fat, 0), (0.98, w / 2)], segs=5, mat=mat, rng=rng, jitter=0.06, closed_top=False, closed_bottom=False)
		else:
			r = lathe([(1.0, -w / 2), (fat, -w / 4), (fat, w / 4), (1.0, w / 2)], segs=6, mat=mat, rng=rng, jitter=0.06)
		return r.rotate("y", 90).scale(1, ry(x) * 1.03, rz(x) * 1.03).rotate("y", tilt - slope(x)).translate(x, 0, cz(x))

	for spec in teeth:  # (count, shape, height, side, x0, x1)
		n, shape, h0, side, x0, x1 = spec
		for i, x in enumerate(np.linspace(x0, x1, n)):
			s = i / max(n - 1, 1)
			h = h0 * (0.72 + 0.4 * math.sin(math.pi * (0.12 + 0.8 * s))) + 0.004 * (rng.random() - 0.5)
			w = min(0.5 * (x1 - x0) / max(n - 1, 1) * 0.92, 0.02 + 0.3 * h)
			if shape == "spike":
				h *= 1 + irregular * (rng.random() - 0.5) * 2
				w = 0.011 + 0.09 * h
				x += (rng.random() - 0.5) * irregular * 0.02
				m.add(tooth(x, h, w, shape, side, th=0.022, ln=lean * (0.75 + 0.5 * rng.random()), roll=splay * (1 if i % 2 else -1)))
			else:
				m.add(tooth(x, h, w, shape, side))
		if rope_between and side > 0:
			gx = np.linspace(x0, x1, n)
			for x in list((gx[:-1] + gx[1:]) / 2) + [x0 - (gx[1] - gx[0]) / 2, x1 + (gx[1] - gx[0]) / 2]:
				if x < L - 0.02:
					m.add(band(x, 0.014, tilt=28, fat=1.2)); m.add(band(x, 0.014, tilt=-28, fat=1.2))
	if tip_tooth:
		t = tooth(L - 0.03, tip_tooth, 0.03, "fang", 1, th=0.03)
		m.add(t)
	if edge_strip:  # one long bone cutting edge let into the +Z side
		n = 9
		for i, x in enumerate(np.linspace(0.31, L - 0.05, n)):
			m.add(tooth(x, 0.03, 0.03, "shard" if i % 2 else "shark", 1, th=0.02))

	for x in np.linspace(0.285, L - 0.09, binds) if binds else []:
		m.add(band(x - 0.008)); m.add(band(x + 0.008))

	if grip == "leather":
		g = lathe([(.0185, 0), (.021, .02), (.019, .07), (.021, .12), (.019, .15)], segs=6, mat=LEATHER, rng=rng, jitter=0.06)
		m.add(g.rotate("y", 90).translate(0.035, 0, 0))
		m.add(band(0.04, 0.02)); m.add(band(0.185, 0.024))
	elif grip == "cord":
		for x in np.linspace(0.04, 0.185, 8):
			m.add(band(x, 0.018, fat=1.22))
	if pommel == "knob":
		m.add(blob(rng, 0.029, subdiv=1, jitter=0.15, noise=0.1, scale=(.85, 1.0, 1.25), mat=body).translate(0.02, 0, 0))
	elif pommel == "knuckle":  # the two condyles of a long bone
		for s in (-1, 1):
			m.add(blob(rng, 0.021, subdiv=1, jitter=0.12, noise=0.1, scale=(1.1, 1, 1), mat=BONE).translate(0.016, 0, s * 0.016))
	elif pommel == "fang":
		t = tooth(0.012, 0.05, 0.016, "fang", -1, th=0.022)
		m.add(t)
	lo, hi = m.bounds()
	m.translate(-lo[0], 0, 0)
	return m.scale(L / (hi[0] - lo[0]), 1, 1)


A, B = 0.315, L - 0.055
VARIANTS = [
	("V1 clean club, 5 fangs", dict(teeth=[(5, "fang", .075, 1, A, B)])),
	("V2 club, 6 shark teeth", dict(teeth=[(6, "shark", .07, 1, A, B)], binds=2)),
	("V3 heavy club, 4 big fangs", dict(teeth=[(4, "fang", .095, 1, A + .02, B)], binds=3, curve=.04)),
	("V4 sickle curve, 6 fangs", dict(teeth=[(6, "fang", .07, 1, A, B)], curve=.10, binds=2)),
	("V5 straight saw, 9 teeth", dict(teeth=[(9, "shark", .045, 1, A - .02, B)], curve=0.0, binds=0, grip="cord")),
	("V6 paddle, shards both edges", dict(form="paddle", curve=0, teeth=[(5, "shard", .05, 1, A, B - .03), (5, "shard", .05, -1, A, B - .03)], binds=0)),
	("V7 paddle, shark one edge", dict(form="paddle", curve=.02, teeth=[(6, "shark", .06, 1, A, B)], binds=2)),
	("V8 leaf blade, teeth both edges", dict(form="leaf", curve=0, teeth=[(5, "shark", .045, 1, A + .02, B - .04), (5, "shark", .045, -1, A + .02, B - .04)], binds=0, grip="cord")),
	("V9 cleaver head, 4 fangs", dict(form="cleaver", curve=.03, teeth=[(4, "fang", .07, 1, .42, B)], binds=1, body=WOOD_DARK)),
	("V10 curved paddle, fangs both", dict(form="paddle", curve=.07, teeth=[(5, "fang", .06, 1, A, B), (4, "fang", .04, -1, A + .05, B - .05)], binds=0)),
	("V11 jawbone, leather grip", dict(form="jaw", body=BONE, curve=.08, teeth=[(7, "fang", .045, 1, A, B)], binds=0, pommel="none")),
	("V12 jawbone, big canine tip", dict(form="jaw", body=BONE, curve=.08, teeth=[(5, "shark", .04, 1, A, B - .09)], tip_tooth=.10, binds=0, pommel="knuckle")),
	("V13 jaw on dark wood, bound", dict(form="jaw", body=WOOD_DARK, curve=.07, teeth=[(6, "fang", .06, 1, A, B)], binds=3, pommel="fang")),
	("V14 rib blade, no teeth", dict(form="rib", body=BONE, curve=.09, binds=0, pommel="knuckle", grip="cord")),
	("V15 rib blade, fine serration", dict(form="rib", body=BONE, curve=.07, teeth=[(10, "shark", .022, 1, A, B - .04)], binds=0, pommel="knob")),
	("V16 bone cleaver", dict(form="cleaver", body=BONE, curve=.02, binds=0, teeth=[(3, "shard", .04, 1, .50, B)], pommel="knuckle")),
	("V17 femur club, 4 shards", dict(form="femur", body=BONE, curve=0, teeth=[(4, "shard", .06, 1, .40, B - .03)], binds=2, pommel="none", grip="cord")),
	("V18 femur, shards both sides", dict(form="femur", body=BONE, curve=0, teeth=[(3, "shard", .055, 1, .42, B - .05), (3, "shard", .055, -1, .42, B - .05)], binds=2, pommel="none")),
	("V19 wood blade, bone edge inlay", dict(form="leaf", body=WOOD_DARK, curve=.03, edge_strip=True, binds=2, pommel="fang")),
]


A2, B2 = 0.30, L - 0.045
ROUND2 = [
	("R1 plank, 7 spikes", dict(form="plank", curve=0, teeth=[(7, "spike", .075, 1, A2, B2)], lean=.45, irregular=.15, rope_between=True, binds=0)),
	("R2 plank, 9 thin spikes", dict(form="plank", curve=0, teeth=[(9, "spike", .065, 1, A2, B2)], lean=.5, irregular=.2, rope_between=True, binds=0)),
	("R3 plank, 6 long spikes, hard lean", dict(form="plank", curve=0, teeth=[(6, "spike", .095, 1, A2, B2)], lean=.7, irregular=.15, rope_between=True, binds=0)),
	("R4 plank, ragged lengths", dict(form="plank", curve=0, teeth=[(8, "spike", .075, 1, A2, B2)], lean=.5, irregular=.45, rope_between=True, binds=0)),
	("R5 round club, 7 spikes", dict(form="club", curve=0, teeth=[(7, "spike", .075, 1, A2, B2)], lean=.5, irregular=.2, rope_between=True, binds=0)),
	("R6 plank, splayed spikes, cord grip", dict(form="plank", curve=0, teeth=[(8, "spike", .08, 1, A2, B2)], lean=.5, irregular=.25, splay=14, rope_between=True, binds=0, grip="cord")),
]


def main():
	global VARIANTS
	if "--round2" in sys.argv:
		VARIANTS = ROUND2
	out = os.path.join(HERE, "preview", "variants")
	os.makedirs(out, exist_ok=True)
	entries = []
	rng = np.random.default_rng(2026 + sum(map(ord, "bone_sword")))
	m0, c0 = items_held.bone_sword(rng)
	jobs = [("V0 current", m0, c0, rng)]
	for i, (name, kw) in enumerate(VARIANTS, 1):
		r = np.random.default_rng(9000 + i)
		jobs.append((name, build(r, **kw), CELLS(), r))
	for name, mesh, cells, r in jobs:
		mesh.drop_degenerate()
		texture.assign_uvs(mesh, cells, r)
		img = texture.render_texture(r, cells)
		im = preview.render(mesh, img, size=768 if "--round2" in sys.argv else 384, azimuth=20.0, elevation=22.0)
		im.save(os.path.join(out, name.split()[0].rstrip(",") + ".png"))
		entries.append((f"{name} - {len(mesh.tris)} tris", im))
		print(f"{name:36s} {len(mesh.tris):5d} tris")
	if "--round2" in sys.argv:
		from PIL import Image, ImageDraw, ImageFont
		font = ImageFont.load_default(size=26)
		W, H, LH = 1152, 420, 36
		sheet = Image.new("RGB", (W, len(entries) * (H + LH)), (30, 30, 30))
		d = ImageDraw.Draw(sheet)
		for k, (label, im) in enumerate(entries):
			s = im.size[0]
			sheet.paste(im.crop((0, int(s * .32), s, int(s * .685))).resize((W, H), Image.NEAREST), (0, k * (H + LH)))
			d.text((10, k * (H + LH) + H + 3), label, fill=(235, 235, 235), font=font)
		sheet.save(os.path.join(out, "bone_sword_round2.png"))
		return
	preview.contact_sheet(entries, cols=4, size=384, label_h=20).save(os.path.join(out, "bone_sword_variants.png"))


if __name__ == "__main__":
	main()
