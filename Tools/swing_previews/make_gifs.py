"""Turns the frames that `create_player_anims.py -- previews <dir>` renders into one GIF per attack, for a phone.

    python Tools/swing_previews/make_gifs.py <dir> [out_dir]

Each GIF shows the front quarter and the side view next to each other, the clip's name and frame number on top, at
half speed (the frames are rendered at twice the clip's rate and played at its rate), with a short hold at the end.
Needs Pillow (system python).
"""
import glob
import os
import sys

from PIL import Image, ImageDraw

FPS = 30          # the clips' own rate (create_player_model FPS)
HOLD = 12         # frames the last pose is held before the GIF loops

src = sys.argv[1]
out = sys.argv[2] if len(sys.argv) > 2 else os.path.join(src, "gifs")
os.makedirs(out, exist_ok=True)
total = 0
for folder in sorted(d for d in glob.glob(os.path.join(src, "*")) if os.path.isdir(d) and os.path.basename(d) != "gifs"):
	name = os.path.basename(folder)
	fronts = sorted(glob.glob(os.path.join(folder, "*_front.png")))
	if not fronts:
		continue
	frames = []
	for i, fp in enumerate(fronts):
		sp = fp.replace("_front.png", "_side.png")
		a = Image.open(fp).convert("RGB")
		b = Image.open(sp).convert("RGB") if os.path.exists(sp) else Image.new("RGB", a.size)
		pad = 26
		img = Image.new("RGB", (a.width + b.width, a.height + pad), (40, 42, 45))
		img.paste(a, (0, pad))
		img.paste(b, (a.width, pad))
		ImageDraw.Draw(img).text((8, 6), f"{name}   frame {i / 2:.1f}   half speed   front | side", fill=(235, 235, 235))
		frames.append(img.quantize(colors=96, method=Image.Quantize.MEDIANCUT))
	frames += [frames[-1]] * HOLD
	path = os.path.join(out, f"{name}.gif")
	frames[0].save(path, save_all=True, append_images=frames[1:], duration=int(round(1000 / FPS)), loop=0, optimize=True)
	kb = os.path.getsize(path) // 1024
	total += kb
	print(f"[gif] {name}: {len(fronts)} frames, {kb} KB")
print(f"[gif] done, {total} KB in {out}")
