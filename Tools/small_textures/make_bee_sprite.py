"""The bee sprite for Survival.BeeSwarm: Assets/materials/environment/shared/bee_dot.png (16 px RGBA).

Mark 2026-12-15: the swarm is "just like a thinly yellow cloud with tiny black dots circling about". Each dot is one
particle sprite a few centimetres across, so the texture is just that: a dark body, a little longer than wide, with a hint
of two pale wings either side - at swarm distance it reads as a black dot, close up it is not a perfect circle. The yellow
cloud round them is the smoke puff (smoke_puff.png) tinted yellow and kept thin.

    python Tools/small_textures/make_bee_sprite.py
"""
import os

import numpy as np
from PIL import Image

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT = os.path.join(ROOT, "Assets", "materials", "environment", "shared", "bee_dot.png")
N = 16


def main():
	c = (np.arange(N) + 0.5) / N * 2 - 1
	x, y = np.meshgrid(c, c)
	rgba = np.zeros((N, N, 4))
	# wings: two pale ovals up and out from the body, half see-through
	for side in (-1, 1):
		w = ((x - 0.34 * side) / 0.34) ** 2 + ((y + 0.22) / 0.26) ** 2
		a = np.clip((1 - w) * 3, 0, 1) * 0.55
		rgba[..., :3] = np.where(a[..., None] > rgba[..., 3:4], np.array([0.85, 0.87, 0.88]), rgba[..., :3])
		rgba[..., 3] = np.maximum(rgba[..., 3], a)
	# body: a dark oval, a touch longer than wide, over the wings
	b = (x / 0.36) ** 2 + (y / 0.5) ** 2
	a = np.clip((1 - b) * 4, 0, 1)
	rgba[..., :3] = rgba[..., :3] * (1 - a[..., None]) + np.array([0.09, 0.07, 0.05]) * a[..., None]
	rgba[..., 3] = np.maximum(rgba[..., 3], a)
	os.makedirs(os.path.dirname(OUT), exist_ok=True)
	Image.fromarray((np.clip(rgba, 0, 1) * 255).astype(np.uint8), "RGBA").save(OUT)
	print("wrote", OUT)


if __name__ == "__main__":
	main()
