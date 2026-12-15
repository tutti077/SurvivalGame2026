"""Draws the 64 px status effect icons that have no painted art (Assets/ui/status/<id>.png).

Same flat style as rested.png / poisoned.png: one readable silhouette in two or three tones on a clear
background, drawn 4x and downsampled so the edges stay soft. Run from the repo root:

    python Tools/item_icons/draw_status_icons.py
"""
import math
import os

from PIL import Image, ImageDraw

SIZE = 64
SS = 4  # supersample
OUT = os.path.join("Assets", "ui", "status")


def flame_points(cx, base_y, width, height, lean=0.0, steps=48):
    """A teardrop flame: round belly at the bottom, a tip that leans a little to one side."""
    pts = []
    for i in range(steps + 1):
        t = i / steps  # 0..1 around the right side then the left
        a = math.pi * 2 * t
        # Belly circle in the lower part, pulled up into a tip.
        x = math.sin(a)
        y = math.cos(a)
        up = (1 - y) / 2  # 0 at bottom, 1 at the top of the circle
        r = width / 2 * (1 - up ** 1.6 * 0.95)
        px = cx + x * r + lean * up ** 2 * width
        py = base_y - width / 2 - (-y) * width / 2 - up ** 1.3 * (height - width)
        pts.append((px, py))
    return pts


def draw_on_fire():
    s = SIZE * SS
    im = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    base = s * 0.92
    # Outer red-orange, middle orange, inner yellow core - three tongues on the outer layer.
    d.polygon(flame_points(s * 0.36, base, s * 0.40, s * 0.62, lean=-0.35), fill=(214, 60, 24, 255))
    d.polygon(flame_points(s * 0.66, base, s * 0.38, s * 0.66, lean=0.30), fill=(214, 60, 24, 255))
    d.polygon(flame_points(s * 0.50, base, s * 0.62, s * 0.86, lean=0.08), fill=(232, 88, 28, 255))
    d.polygon(flame_points(s * 0.50, base, s * 0.44, s * 0.62, lean=-0.10), fill=(250, 150, 40, 255))
    d.polygon(flame_points(s * 0.50, base, s * 0.24, s * 0.36, lean=0.12), fill=(255, 226, 120, 255))
    im = im.resize((SIZE, SIZE), Image.LANCZOS)
    path = os.path.join(OUT, "onfire.png")
    im.save(path)
    print("wrote", path)


def draw_snared():
    """An open bear trap seen from above: a steel jaw ring with teeth pointing in all the way round, the round pan in the
    middle, a spring lever out each side and a short chain - the toothed ring is what reads as a bear trap."""
    s = SIZE * SS
    im = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    dark = (44, 46, 52, 255)
    steel = (146, 150, 158, 255)
    light = (214, 218, 224, 255)
    rust = (150, 86, 46, 255)
    cx, cy = s * 0.5, s * 0.45

    # Spring levers under the ring, left and right.
    for side in (-1, 1):
        x0, x1 = cx + side * s * 0.26, cx + side * s * 0.48
        box = [min(x0, x1), cy - s * 0.075, max(x0, x1), cy + s * 0.075]
        d.rounded_rectangle(box, radius=s * 0.04, fill=dark)
        d.rounded_rectangle([box[0] + s * 0.022, box[1] + s * 0.022, box[2] - s * 0.022, box[3] - s * 0.022],
                            radius=s * 0.02, fill=steel)

    # Chain below.
    for k in range(3):
        y = cy + s * 0.375 + k * s * 0.062
        rx, ry = (s * 0.028, s * 0.04) if k % 2 == 0 else (s * 0.04, s * 0.028)
        d.ellipse([cx - rx, y - ry, cx + rx, y + ry], outline=steel, width=int(s * 0.022))

    # Jaw ring.
    r_out, r_band = s * 0.34, s * 0.27
    d.ellipse([cx - r_out, cy - r_out, cx + r_out, cy + r_out], fill=dark)
    d.ellipse([cx - r_out + s * 0.022, cy - r_out + s * 0.022, cx + r_out - s * 0.022, cy + r_out - s * 0.022], fill=steel)
    d.arc([cx - r_out + s * 0.045, cy - r_out + s * 0.045, cx + r_out - s * 0.045, cy + r_out - s * 0.045],
          start=195, end=265, fill=light, width=int(s * 0.03))
    d.ellipse([cx - r_band, cy - r_band, cx + r_band, cy + r_band], fill=dark)

    # Teeth: triangles from the band pointing at the centre, all the way round.
    teeth = 10
    tip_r = s * 0.125
    half = math.pi / teeth * 0.72
    for k in range(teeth):
        a = 2 * math.pi * k / teeth
        base_r = r_band + s * 0.01
        p0 = (cx + math.cos(a - half) * base_r, cy + math.sin(a - half) * base_r)
        p1 = (cx + math.cos(a + half) * base_r, cy + math.sin(a + half) * base_r)
        tip = (cx + math.cos(a) * tip_r, cy + math.sin(a) * tip_r)
        d.polygon([p0, tip, p1], fill=light)

    # Trigger pan in the middle.
    pr = s * 0.06
    d.ellipse([cx - pr, cy - pr, cx + pr, cy + pr], fill=dark)
    d.ellipse([cx - pr + s * 0.018, cy - pr + s * 0.018, cx + pr - s * 0.018, cy + pr - s * 0.018], fill=rust)

    im = im.resize((SIZE, SIZE), Image.LANCZOS)
    path = os.path.join(OUT, "snared.png")
    im.save(path)
    print("wrote", path)


def draw_stung():
    """Stung (bee swarm, 2026-12-15): a bee's striped abdomen in the upper right driving its black stinger down to the
    lower left into a red welt - yellow / black reads as bee at 64 px, the welt says it hurt."""
    s = SIZE * SS
    im = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    black = (34, 28, 24, 255)
    yellow = (240, 190, 50, 255)
    welt = (206, 62, 52, 255)
    welt_light = (236, 120, 104, 255)
    # the welt, lower left
    wx, wy, wr = s * 0.27, s * 0.75, s * 0.17
    d.ellipse([wx - wr, wy - wr * 0.62, wx + wr, wy + wr * 0.62], fill=welt)
    d.ellipse([wx - wr * 0.55, wy - wr * 0.42, wx + wr * 0.35, wy + wr * 0.12], fill=welt_light)
    # the abdomen: an ellipse along the diagonal, drawn upright on its own layer and turned
    layer = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    ld = ImageDraw.Draw(layer)
    cx, cy, rx, ry = s * 0.5, s * 0.42, s * 0.2, s * 0.3
    ld.ellipse([cx - rx, cy - ry, cx + rx, cy + ry], fill=black)
    ld.ellipse([cx - rx + s * 0.025, cy - ry + s * 0.025, cx + rx - s * 0.025, cy + ry - s * 0.025], fill=yellow)
    for k in range(3):
        y = cy - ry * 0.55 + k * ry * 0.5
        ld.rectangle([cx - rx, y, cx + rx, y + ry * 0.2], fill=black)
    # the stinger out of the abdomen's lower end: a narrow black spike
    tip_y = cy + ry + s * 0.2
    ld.polygon([(cx - s * 0.045, cy + ry - s * 0.04), (cx + s * 0.045, cy + ry - s * 0.04), (cx, tip_y)], fill=black)
    # keep only the abdomen's outline round the stripes
    mask = Image.new("L", (s, s), 0)
    md = ImageDraw.Draw(mask)
    md.ellipse([cx - rx, cy - ry, cx + rx, cy + ry], fill=255)
    md.polygon([(cx - s * 0.045, cy + ry - s * 0.04), (cx + s * 0.045, cy + ry - s * 0.04), (cx, tip_y)], fill=255)
    clipped = Image.new("RGBA", (s, s), (0, 0, 0, 0))
    clipped.paste(layer, (0, 0), mask)
    clipped = clipped.rotate(-40, resample=Image.BICUBIC, center=(s * 0.5, s * 0.5), translate=(s * 0.1, -s * 0.08))
    im.alpha_composite(clipped)
    im = im.resize((SIZE, SIZE), Image.LANCZOS)
    path = os.path.join(OUT, "stung.png")
    im.save(path)
    print("wrote", path)


if __name__ == "__main__":
    draw_on_fire()
    draw_snared()
    draw_stung()
