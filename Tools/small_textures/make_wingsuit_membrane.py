"""The wingsuit's wing membrane texture: Assets/models/player/wingsuit/wingsuit_membrane.png (256 px) + its vmat.

Mark 2026-12-01: "the vinyl wingsuit thing should deploy from that [band]". The membrane itself is a small mesh
PlayerAnimation.Wingsuit.cs rebuilds every frame from the pawn's bones (u runs elbow to elbow along the band, v from the
band to the trailing edge at the ankles); this is its one texture. Dark slate vinyl: a fine grain, welded panel seams
running from the band to the trailing edge (they show the sheet's twist in a turn), a reinforced hem at both ends and
faint stress creases across the panels. Never one flat colour.

    python Tools/small_textures/make_wingsuit_membrane.py
"""
import os
import numpy as np
from PIL import Image

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT_DIR = os.path.join(ROOT, "Assets", "models", "player", "wingsuit")
N = 256
PANELS = 8                       # welded panels across the sheet (matches WingsuitMembraneColumns / 2 in the code)
VINYL = np.array([50.0, 56.0, 66.0])
SEAM = np.array([24.0, 26.0, 31.0])
HEM = np.array([18.0, 19.0, 22.0])


def main():
	rng = np.random.default_rng(600)
	y, x = np.mgrid[0:N, 0:N]
	tex = np.empty((N, N, 3))
	tex[:] = VINYL
	# each panel a touch lighter or darker than its neighbour, and lighter down its middle (the sheen of a taut panel)
	width = N // PANELS
	panel = x // width
	tone = rng.uniform(-4.0, 4.0, PANELS)[panel]
	across = (x % width) / (width - 1.0)
	tex += (tone + 7.0 * np.sin(np.pi * across) ** 2)[..., None]
	# stress creases: a few slow diagonal waves, stronger toward the trailing edge
	for _ in range(4):
		fx, fy = rng.integers(1, 3), rng.integers(2, 6)
		tex += (np.sin((x * fx + y * fy) * (2 * np.pi / N) + rng.uniform(0, 6.28)) * 2.2 * (0.4 + 0.6 * y / N))[..., None]
	tex += rng.normal(0.0, 2.4, (N, N, 1))
	seam = (x % width < 2)
	tex[seam] = SEAM + rng.normal(0.0, 1.5, (int(seam.sum()), 1))
	hem = (y < 5) | (y >= N - 4)
	tex[hem] = HEM + rng.normal(0.0, 1.5, (int(hem.sum()), 1))
	os.makedirs(OUT_DIR, exist_ok=True)
	Image.fromarray(np.clip(tex, 0, 255).astype(np.uint8), "RGB").save(os.path.join(OUT_DIR, "wingsuit_membrane.png"))
	with open(os.path.join(OUT_DIR, "wingsuit_membrane.vmat"), "w", encoding="utf-8", newline="\n") as f:
		f.write('Layer0\n{\n\tshader "shaders/pixel_lit.shader"\n\n\tF_RENDER_BACKFACES 1\n\tPixelFlatShading "1.000"\n'
				'\tPixelRoughness "0.380"\n\tTextureColor "models/player/wingsuit/wingsuit_membrane.png"\n}\n')
	print("[wingsuit_membrane] wrote", OUT_DIR)


main()
