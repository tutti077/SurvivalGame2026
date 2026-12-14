"""Map pins (Assets/ui/map/pin_*.png, 64 px): every pin the Map page, the minimap and the vehicle / corpse bag
markers draw. Same shapes and colour identity as the first set (white circle, black square, red triangle ...), drawn
the way a finished game's map marker reads: muted paint-like fills with a soft top-lit bevel, a thin warm-charcoal
rim and a soft drop shadow, antialiased (drawn at 4x, downsampled). Pins show at 28 px (TerrainWorldMapFace.PinSizePixels).

Run:  python Tools/map_pins/draw_map_pins.py            (writes every pin)
      python Tools/map_pins/draw_map_pins.py sheet.png  (also writes a contact sheet to that path)
"""
import math
import os
import sys

from PIL import Image, ImageChops, ImageDraw, ImageFilter

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT_DIR = os.path.join(ROOT, "Assets", "ui", "map")

SIZE = 64
SS = 4                      # supersample factor
N = SIZE * SS               # working canvas
C = N / 2

RIM = (24, 21, 18)          # warm charcoal outline
RIM_PX = 2.6 * SS           # outline thickness (working px)
SHADOW_OFFSET = (0, 1.6 * SS)
SHADOW_BLUR = 2.2 * SS
SHADOW_ALPHA = 0.55


# ---------------------------------------------------------------- shapes (working-canvas coordinates)

def poly(n, r, rot=-90.0, cx=C, cy=C):
	return [(cx + r * math.cos(math.radians(rot + i * 360.0 / n)), cy + r * math.sin(math.radians(rot + i * 360.0 / n))) for i in range(n)]


def star(points, r_out, r_in, rot=-90.0, cx=C, cy=C):
	pts = []
	for i in range(points * 2):
		r = r_out if i % 2 == 0 else r_in
		a = math.radians(rot + i * 180.0 / points)
		pts.append((cx + r * math.cos(a), cy + r * math.sin(a)))
	return pts


def heart_pts(cx=C, cy=C + 2 * SS, s=1.38 * SS):
	pts = []
	for i in range(240):
		t = i / 240 * 2 * math.pi
		x = 16 * math.sin(t) ** 3
		y = 13 * math.cos(t) - 5 * math.cos(2 * t) - 2 * math.cos(3 * t) - math.cos(4 * t)
		pts.append((cx + x * s, cy - y * s))
	return pts


def mask_of(draw_fn):
	m = Image.new("L", (N, N), 0)
	draw_fn(ImageDraw.Draw(m))
	return m


def dilate(m, px):
	px = int(round(px))
	if px <= 0:
		return m
	# round-ish dilation: blur then threshold
	b = m.filter(ImageFilter.GaussianBlur(px * 0.6))
	b = b.point(lambda v: 255 if v > 8 else 0)
	return b.filter(ImageFilter.MaxFilter(3))


def erode(m, px):
	inv = ImageChops.invert(m)
	return ImageChops.invert(dilate(inv, px))


# ---------------------------------------------------------------- shading

def shade_part(colour, mask):
	"""Fill a part with a top-lit vertical gradient plus a soft bevel: lighter upper inner edge, darker lower inner edge."""
	r, g, b = colour
	grad = Image.new("RGBA", (N, N))
	px = grad.load()
	box = mask.getbbox() or (0, 0, N, N)
	top, bot = box[1], max(box[3], box[1] + 1)
	for y in range(N):
		t = min(1.0, max(0.0, (y - top) / (bot - top)))
		k = 1.10 - 0.22 * t
		row = (min(255, int(r * k)), min(255, int(g * k)), min(255, int(b * k)), 255)
		for x in range(N):
			px[x, y] = row
	# bevel: mask shifted down/up gives the upper/lower inner edge bands
	band = int(3 * SS)
	inner = erode(mask, 1.0 * SS)
	shifted_down = ImageChops.offset(inner, 0, band)
	shifted_up = ImageChops.offset(inner, 0, -band)
	upper_edge = ImageChops.subtract(inner, shifted_down).filter(ImageFilter.GaussianBlur(1.2 * SS))
	lower_edge = ImageChops.subtract(inner, shifted_up).filter(ImageFilter.GaussianBlur(1.2 * SS))
	light = Image.new("RGBA", (N, N), (255, 246, 228, 255))
	dark = Image.new("RGBA", (N, N), (10, 8, 6, 255))
	grad = Image.composite(light, grad, upper_edge.point(lambda v: int(v * 0.26)))
	grad = Image.composite(dark, grad, lower_edge.point(lambda v: int(v * 0.22)))
	out = Image.new("RGBA", (N, N), (0, 0, 0, 0))
	out.paste(grad, (0, 0), mask)
	return out


def render(parts, rim_px=RIM_PX, out_name=None):
	"""parts: list of (mask, rgb). Drawn in order over one shared outline + drop shadow."""
	union = Image.new("L", (N, N), 0)
	for m, _ in parts:
		union = ImageChops.lighter(union, m)
	outline = dilate(union, rim_px)

	canvas = Image.new("RGBA", (N, N), (0, 0, 0, 0))
	shadow_a = ImageChops.offset(outline, int(SHADOW_OFFSET[0]), int(SHADOW_OFFSET[1])).filter(ImageFilter.GaussianBlur(SHADOW_BLUR))
	shadow = Image.new("RGBA", (N, N), (0, 0, 0, 255))
	shadow.putalpha(shadow_a.point(lambda v: int(v * SHADOW_ALPHA)))
	canvas.alpha_composite(shadow)

	rim = Image.new("RGBA", (N, N), RIM + (255,))
	rim.putalpha(outline)
	canvas.alpha_composite(rim)

	for m, col in parts:
		canvas.alpha_composite(shade_part(col, m))

	img = canvas.resize((SIZE, SIZE), Image.LANCZOS)
	if out_name:
		path = os.path.join(OUT_DIR, out_name)
		img.save(path)
		print("wrote", path)
	return img


# ---------------------------------------------------------------- palette (muted versions of the first set's colours)

BONE = (228, 222, 206)
CHARCOAL = (66, 68, 72)
RED = (176, 62, 50)
ORANGE = (206, 128, 56)
BLUE = (66, 126, 176)
PURPLE = (122, 86, 152)
GREEN = (128, 164, 68)
GOLD = (220, 180, 76)
ROSE = (210, 140, 152)
WOOD = (138, 94, 60)
WOOD_DARK = (96, 64, 44)
ROOF = (112, 70, 50)
DOOR = (58, 40, 30)
FLAME = (222, 128, 48)
FLAME_CORE = (240, 200, 104)
STEEL = (150, 156, 162)
STEEL_DARK = (96, 102, 110)
GLOW = (110, 184, 200)
BURLAP = (176, 142, 94)
STRING = (40, 36, 34)

S = SS  # shorthand for "64-px pixel"


def p(x, y):
	return (x * S, y * S)


def pins():
	r = 23 * S
	yield "pin_circle.png", [(mask_of(lambda d: d.ellipse((C - 20 * S, C - 20 * S, C + 20 * S, C + 20 * S), fill=255)), BONE)]
	yield "pin_square.png", [(mask_of(lambda d: d.rounded_rectangle((C - 18 * S, C - 18 * S, C + 18 * S, C + 18 * S), radius=3 * S, fill=255)), CHARCOAL)]
	yield "pin_triangle.png", [(mask_of(lambda d: d.polygon(poly(3, 25 * S, cy=C + 4 * S), fill=255)), RED)]
	yield "pin_diamond.png", [(mask_of(lambda d: d.polygon(poly(4, r), fill=255)), ORANGE)]
	yield "pin_pentagon.png", [(mask_of(lambda d: d.polygon(poly(5, r, cy=C + 1.5 * S), fill=255)), BLUE)]
	yield "pin_hexagon.png", [(mask_of(lambda d: d.polygon(poly(6, r, rot=0), fill=255)), PURPLE)]
	yield "pin_star.png", [(mask_of(lambda d: d.polygon(star(5, 25 * S, 11 * S, cy=C + 2 * S), fill=255)), GREEN)]
	yield "pin_sparkle.png", [(mask_of(lambda d: d.polygon(star(4, 25 * S, 7 * S), fill=255)), GOLD)]
	yield "pin_heart.png", [(mask_of(lambda d: d.polygon(heart_pts(), fill=255)), ROSE)]

	# house: wall, roof, door
	wall = mask_of(lambda d: d.rectangle((*p(16, 30), *p(48, 53)), fill=255))
	roof = mask_of(lambda d: d.polygon([p(9, 32), p(32, 11), p(55, 32), p(50, 35), p(32, 19), p(14, 35)], fill=255))
	roof_fill = mask_of(lambda d: d.polygon([p(9, 32), p(32, 11), p(55, 32), p(51, 33), p(32, 17), p(13, 33)], fill=255))
	door = mask_of(lambda d: d.rounded_rectangle((*p(27, 38), *p(37, 53)), radius=1 * S, fill=255))
	yield "pin_house.png", [(ImageChops.lighter(wall, roof_fill), WOOD), (roof, ROOF), (door, DOOR)]

	# red X: two rounded bars
	def cross(d):
		w = 4.6 * S
		for (a, b) in ((p(14, 14), p(50, 50)), (p(50, 14), p(14, 50))):
			d.line((a, b), fill=255, width=int(w * 2))
			for q in (a, b):
				d.ellipse((q[0] - w, q[1] - w, q[0] + w, q[1] + w), fill=255)
	yield "pin_cross.png", [(mask_of(cross), RED)]

	# bonfire: crossed logs + flame + core
	def logs(d):
		w = 3.2 * S
		for (a, b) in ((p(14, 52), p(50, 44)), (p(14, 44), p(50, 52))):
			d.line((a, b), fill=255, width=int(w * 2))
			for q in (a, b):
				d.ellipse((q[0] - w, q[1] - w, q[0] + w, q[1] + w), fill=255)
	flame = mask_of(lambda d: d.polygon([p(32, 8), p(37, 18), p(44, 24), p(45, 34), p(41, 44), p(32, 47), p(23, 44), p(19, 35), p(21, 26), p(26, 30), p(27, 20)], fill=255))
	core = mask_of(lambda d: d.polygon([p(32, 24), p(37, 32), p(37, 39), p(32, 43), p(27, 39), p(28, 31)], fill=255))
	yield "pin_bonfire.png", [(mask_of(logs), WOOD_DARK), (flame, FLAME), (core, FLAME_CORE)]

	# hover platform: deck slab with panel seams + two glowing thrusters
	deck = mask_of(lambda d: d.rounded_rectangle((*p(9, 16), *p(55, 44)), radius=3 * S, fill=255))
	seams = mask_of(lambda d: [d.line((p(32, 18), p(32, 42)), fill=255, width=int(1.2 * S)), d.line((p(11, 30), p(53, 30)), fill=255, width=int(1.2 * S))])
	thr = mask_of(lambda d: [d.rounded_rectangle((*p(15, 46), *p(25, 51)), radius=2 * S, fill=255), d.rounded_rectangle((*p(39, 46), *p(49, 51)), radius=2 * S, fill=255)])
	yield "pin_platform.png", [(deck, STEEL), (seams, STEEL_DARK), (thr, GLOW)]

	# corpse bag: burlap sack, tied neck, two ear tufts, string tail
	sack = mask_of(lambda d: [d.ellipse((*p(11, 24), *p(53, 58)), fill=255), d.polygon([p(24, 29), p(28, 20), p(36, 20), p(40, 29)], fill=255)])
	ears = mask_of(lambda d: [d.polygon([p(28, 19), p(20, 8), p(25, 6), p(32, 16)], fill=255), d.polygon([p(36, 19), p(44, 8), p(39, 6), p(32, 16)], fill=255)])
	tie = mask_of(lambda d: [d.rounded_rectangle((*p(24, 17), *p(40, 22)), radius=2 * S, fill=255), d.line((p(39, 21), p(46, 30), p(48, 38)), fill=255, width=int(2.2 * S))])
	yield "pin_corpse_bag.png", [(ImageChops.lighter(sack, ears), BURLAP), (tie, STRING)]


def main():
	os.makedirs(OUT_DIR, exist_ok=True)
	images = [(name, render(parts, out_name=name)) for name, parts in pins()]
	if len(sys.argv) > 1:
		cell, pad, cols = 128, 16, 7
		rows = (len(images) + cols - 1) // cols
		sheet = Image.new("RGBA", (cols * (cell + pad) + pad, rows * (cell + pad) + pad), (92, 100, 82, 255))
		for i, (_, im) in enumerate(images):
			sheet.alpha_composite(im.resize((cell, cell), Image.LANCZOS), (pad + (i % cols) * (cell + pad), pad + (i // cols) * (cell + pad)))
		sheet.save(sys.argv[1])
		print("sheet", sys.argv[1])


if __name__ == "__main__":
	main()
