"""Bake the terrain shader's splat noise (sky_clouds.png, r and g channels) into Assets/data/splat_noise_rg.txt.

The CPU grass filter (TerrainWorldManager.SlopeGrass.cs) samples the same noise as pixel_lit's Clover slope rule, so
the bare rocky patches the shader draws are the patches the grass leaves out. Run again whenever sky_clouds.png changes.
Format: one line, base64 of 256*256*2 bytes, row-major from the image's top row, r then g per texel.
"""
import base64
import pathlib
import sys

from PIL import Image

root = pathlib.Path(sys.argv[1] if len(sys.argv) > 1 else ".")
im = Image.open(root / "Assets/materials/environment/sky/sky_clouds.png").convert("RGBA")
w, h = im.size
assert (w, h) == (256, 256), im.size
px = im.load()
out = bytearray()
for y in range(h):
    for x in range(w):
        r, g, _, _ = px[x, y]
        out += bytes((r, g))
(root / "Assets/data/splat_noise_rg.txt").write_text(base64.b64encode(bytes(out)).decode("ascii"))
print("wrote", len(out), "bytes")
