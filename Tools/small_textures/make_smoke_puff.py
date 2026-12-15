"""Smoke puff sprite for Survival.SmokeColumn: Assets/materials/environment/shared/smoke_puff.png (128 px RGBA).

Mark 2026-11-24: the column of opaque faceted blobs "looks like ass" - smoke has to be soft, see-through and wispy. The
column now draws engine particle sprites (lit, point filtered like every other texture, depth feathered) and this is
their one texture: a billowy cluster of soft lobes whose edge is eaten by warped noise, so no two edges of a rolled
sprite read alike. Colour is near white with a fine grain and a gentle top-lit shade (the column tints it dark at the
foot, pale at the top); alpha carries the softness - dense core, ragged thinning rim, nothing at the border.

Mark 2026-12-15: through the column "we can see objects ... TOO clearly through it like i have some ir vision". The core
topped out at alpha ~0.8, so even three puffs stacked let a tenth of the world through: the core is now solid (~0.98)
and only the rim, where the density thins, stays wispy (the rim's outer half is unchanged).

    python Tools/small_textures/make_smoke_puff.py
"""
import os
import numpy as np
from PIL import Image

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT = os.path.join(ROOT, "Assets", "materials", "environment", "shared", "smoke_puff.png")
N = 128


def value_noise(rng, cells):
	g = rng.random((cells, cells))
	t = np.arange(N) * cells / N
	i0 = np.floor(t).astype(int) % cells
	i1 = (i0 + 1) % cells
	f = t - np.floor(t)
	f = f * f * (3 - 2 * f)
	a = g[i0][:, i0] * (1 - f)[None, :] + g[i0][:, i1] * f[None, :]
	b = g[i1][:, i0] * (1 - f)[None, :] + g[i1][:, i1] * f[None, :]
	return a * (1 - f)[:, None] + b * f[:, None]


def fbm(rng, octaves=(4, 8, 16, 32), gain=0.5):
	total, amp, norm = np.zeros((N, N)), 1.0, 0.0
	for cells in octaves:
		total += amp * value_noise(rng, cells)
		norm += amp
		amp *= gain
	return total / norm


def main():
	rng = np.random.default_rng(1124)
	y, x = np.mgrid[0:N, 0:N].astype(float)
	u = (x + 0.5) / N * 2 - 1   # -1..1, +u right
	v = (y + 0.5) / N * 2 - 1   # -1..1, +v down

	# domain warp so the lobes billow instead of sitting as circles
	wu = (fbm(rng) - 0.5) * 0.28
	wv = (fbm(rng) - 0.5) * 0.28
	uu, vv = u + wu, v + wv

	# a cauliflower of soft lobes: one big core, a ring of smaller ones around it
	lobes = [(0.0, 0.0, 0.5, 1.0)]
	for k in range(6):
		a = k / 6 * 2 * np.pi + rng.uniform(-0.4, 0.4)
		r = rng.uniform(0.25, 0.4)
		lobes.append((np.cos(a) * r, np.sin(a) * r, rng.uniform(0.26, 0.36), rng.uniform(0.45, 0.7)))
	density = np.zeros((N, N))
	for cu, cv, rad, w in lobes:
		d2 = ((uu - cu) ** 2 + (vv - cv) ** 2) / (rad * rad)
		density += w * np.exp(-d2 * 1.1)   # summed, so the lobes melt into one another

	# wisps: noise thins the outer density first and leaves the core whole
	eat = fbm(rng, (5, 10, 20, 40), 0.6)
	density *= 0.55 + 0.9 * (eat - 0.5) * (1.6 - np.clip(density, 0, 1.6)) + 0.45 * np.clip(density, 0, 1)
	# nothing reaches the border, so a rolled sprite never shows a square
	r = np.sqrt(u * u + v * v)
	density *= np.clip((1.0 - r) / 0.3, 0, 1)
	# optical depth, not a clamp: the core never goes flat, inner billows still show through it
	billow = fbm(rng, (6, 12, 24), 0.55)
	alpha = (1 - np.exp(-1.5 * np.clip(density, 0, None))) * (0.6 + 0.4 * billow)
	alpha = np.clip(alpha / 0.85, 0, 1) ** 1.25 * 0.88
	# thick smoke: where the lobes are dense the puff covers what is behind it; the thin rim keeps its wisps
	alpha = 1 - (1 - alpha) ** (1 + 1.6 * np.clip(density, 0, 1) ** 2)

	# colour: near white, a soft top light (lit from above, its underside a touch darker), fine grain - never flat
	shade = 0.8 + 0.12 * np.clip(0.5 - vv * 0.6, 0, 1) + 0.1 * billow
	grain = (fbm(rng, (16, 32, 64), 0.7) - 0.5) * 0.12 + (rng.random((N, N)) - 0.5) * 0.05
	lum = np.clip(shade + grain, 0, 1)
	rgb = np.stack([lum * 236, lum * 236, lum * 240], axis=-1)

	img = np.dstack([rgb, alpha[..., None] * 255]).round().clip(0, 255).astype(np.uint8)
	os.makedirs(os.path.dirname(OUT), exist_ok=True)
	Image.fromarray(img, "RGBA").save(OUT)
	print(f"wrote {OUT}: alpha mean {alpha.mean():.3f}, covered {(alpha > 0.05).mean():.2f}")


if __name__ == "__main__":
	main()
