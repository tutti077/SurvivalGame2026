"""Fire sprites for Survival.FireFlames: Assets/materials/environment/shared/fire/ (128 px RGBA each).

The fire is drawn in layers like Valheim's (Mark 2026-11-30: "layer the flames"), each layer its own flipbook so the
flames lick upward instead of sliding about as stiff stamps:

    flame_core_0..5   a broad tall flame, white-yellow through, the hot heart that stays on the bed
    flame_body_0..5   a flame with two or three forked tips, the orange bulk around the core
    flame_lick_0..5   a thin curled tongue with both ends tapered, the bits that tear off the top and rise
    fire_glow         a soft grained disc, the hot bed under the flames
    fire_spark        a small hard square with a faint halo, the embers that climb far above

Each flipbook frame scrolls the warp noise upward by 1/6 of its period, so 6 frames loop seamlessly. Colours stay pale
(the effect tints each layer); alpha is dense in the middle with a ragged rim, never touching the border. Point filtered
like every texture; grain everywhere, never one flat colour.

    python Tools/small_textures/make_fire_sprites.py
"""
import os
import numpy as np
from PIL import Image

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT = os.path.join(ROOT, "Assets", "materials", "environment", "shared", "fire")
N = 128
FRAMES = 6


def value_noise(g, shift_y=0.0):
	"""Tiling value noise from the cell grid g (cells x cells), sampled with a vertical scroll in cells."""
	cells = g.shape[0]
	t = np.arange(N) * cells / N
	ty = t + shift_y
	def axis(tt):
		i0 = np.floor(tt).astype(int) % cells
		f = tt - np.floor(tt)
		return i0, (i0 + 1) % cells, f * f * (3 - 2 * f)
	x0, x1, fx = axis(t)
	y0, y1, fy = axis(ty)
	a = g[y0][:, x0] * (1 - fx)[None, :] + g[y0][:, x1] * fx[None, :]
	b = g[y1][:, x0] * (1 - fx)[None, :] + g[y1][:, x1] * fx[None, :]
	return a * (1 - fy)[:, None] + b * fy[:, None]


class Fbm:
	"""Fixed noise grids, sampled at any frame: frame k scrolls every octave by k/FRAMES of the whole texture (so it loops)."""

	def __init__(self, rng, octaves=(4, 8, 16, 32), gain=0.5):
		self.grids = [rng.random((c, c)) for c in octaves]
		self.gain = gain

	def __call__(self, frame=0, speed=1):
		total, amp, norm = np.zeros((N, N)), 1.0, 0.0
		for g in self.grids:
			# scrolling down the grid = the pattern moves up the image; whole cells per loop keep the loop seamless
			total += amp * value_noise(g, shift_y=frame / FRAMES * g.shape[0] * speed)
			norm += amp
			amp *= self.gain
		return total / norm


def coords():
	y, x = np.mgrid[0:N, 0:N].astype(float)
	u = (x + 0.5) / N * 2 - 1   # -1..1, +u right
	v = (y + 0.5) / N * 2 - 1   # -1..1, +v down (v = -1 is the top)
	return u, v


def teardrop(uu, vv, cu, base_v, base_r, tip_v, power=1.6):
	"""0..1 density of one flame lobe: round base centred at base_v, tapering to a tip at tip_v."""
	half = np.where(
		vv >= base_v,
		np.sqrt(np.clip(base_r ** 2 - (vv - base_v) ** 2, 0, None)),
		base_r * np.clip((vv - tip_v) / (base_v - tip_v), 0, 1) ** power,
	)
	return np.clip(1.0 - np.abs(uu - cu) / np.maximum(half, 1e-3), 0, 1)


def border(u, v):
	r = np.maximum(np.abs(u), np.abs(v))
	return np.clip((1.0 - r) / 0.08, 0, 1)


def finish(density, rng, grain_fbm, frame, hot, rim, erode, alpha_gain=0.55):
	"""Ragged rim, colour from heat (core hot, rim cooler), grain, RGBA bytes."""
	density = density * np.clip(0.55 + 0.9 * (erode - 0.5) + 0.6 * density, 0, 1)
	alpha = np.clip(density / alpha_gain, 0, 1) ** 0.9
	heat = np.clip(density / 0.6 + (grain_fbm(frame) - 0.5) * 0.18 + (rng.random((N, N)) - 0.5) * 0.06, 0, 1)
	rgb = np.array(rim)[None, None, :] * (1 - heat[..., None]) + np.array(hot)[None, None, :] * heat[..., None]
	return np.dstack([rgb, alpha[..., None] * 255]).round().clip(0, 255).astype(np.uint8)


def core_frames(rng):
	u, v = coords()
	warp_u, warp_v, erode, grain = Fbm(rng), Fbm(rng), Fbm(rng, (6, 12, 24, 48), 0.6), Fbm(rng, (16, 32, 64), 0.7)
	up = np.clip((0.7 - v) / 1.7, 0, 1)
	out = []
	for k in range(FRAMES):
		uu = u + (warp_u(k) - 0.5) * (0.12 + 0.35 * up)
		vv = v + (warp_v(k) - 0.5) * 0.14
		d = teardrop(uu, vv, 0.0, 0.5, 0.5, -0.9, 1.25)
		d *= border(u, v)
		out.append(finish(d, rng, grain, k, hot=(255, 252, 230), rim=(255, 205, 110), erode=erode(k, 2)))
	return out


def body_frames(rng):
	u, v = coords()
	warp_u, warp_v, erode, grain = Fbm(rng), Fbm(rng), Fbm(rng, (6, 12, 24, 48), 0.6), Fbm(rng, (16, 32, 64), 0.7)
	up = np.clip((0.6 - v) / 1.6, 0, 1)
	out = []
	for k in range(FRAMES):
		uu = u + (warp_u(k) - 0.5) * (0.16 + 0.5 * up)
		vv = v + (warp_v(k) - 0.5) * 0.16
		# one bulk with three tips of different heights: the forked crown of a log fire
		bulk = teardrop(uu, vv, 0.0, 0.45, 0.55, -0.55, 1.1)
		tip_l = teardrop(uu, vv, -0.24, 0.05, 0.3, -0.72, 1.5)
		tip_c = teardrop(uu, vv, 0.04, 0.0, 0.34, -0.93, 1.6)
		tip_r = teardrop(uu, vv, 0.28, 0.1, 0.26, -0.62, 1.5)
		d = np.maximum.reduce([bulk, tip_l, tip_c, tip_r]) * border(u, v)
		out.append(finish(d, rng, grain, k, hot=(255, 236, 170), rim=(255, 140, 50), erode=erode(k, 2)))
	return out


def lick_frames(rng):
	u, v = coords()
	warp_u, warp_v, erode, grain = Fbm(rng), Fbm(rng), Fbm(rng, (6, 12, 24, 48), 0.6), Fbm(rng, (16, 32, 64), 0.7)
	out = []
	for k in range(FRAMES):
		# a curl: the centre line bends with height, and the bend travels up through the loop
		phase = k / FRAMES * 2 * np.pi
		bend = 0.18 * np.sin(v * 2.4 + phase) * np.clip(1 - v, 0, 2) * 0.6
		uu = u - bend + (warp_u(k) - 0.5) * 0.3
		vv = v + (warp_v(k) - 0.5) * 0.12
		# narrow, tapered at both ends: fat a third of the way up, a long tip on top
		half = 0.3 * np.where(vv > 0.25, np.clip((0.92 - vv) / 0.67, 0, 1) ** 0.7, np.clip((vv + 0.92) / 1.17, 0, 1) ** 1.4)
		d = np.clip(1.0 - np.abs(uu) / np.maximum(half, 1e-3), 0, 1) * border(u, v)
		out.append(finish(d, rng, grain, k, hot=(255, 225, 150), rim=(255, 120, 40), erode=erode(k, 2), alpha_gain=0.45))
	return out


def glow(rng):
	u, v = coords()
	grain = Fbm(rng, (8, 16, 32), 0.6)
	r = np.sqrt(u * u + (v * 1.15) ** 2)
	d = np.clip(1 - r, 0, 1) ** 1.8 * (0.85 + 0.3 * (grain() - 0.5)) * border(u, v)
	rgb = np.array([255, 170, 80])[None, None, :] * (0.85 + 0.15 * d[..., None])
	return np.dstack([rgb, np.clip(d, 0, 1)[..., None] * 255]).round().clip(0, 255).astype(np.uint8)


def spark(rng):
	u, v = coords()
	# a hard square in the middle (a pixel ember) inside a faint square halo
	box = np.maximum(np.abs(u), np.abs(v))
	core = (box < 0.32).astype(float)
	halo = np.clip(1 - box, 0, 1) ** 3 * 0.35
	a = np.maximum(core, halo) * border(u, v)
	shade = 0.9 + 0.1 * rng.random((N, N))
	rgb = np.array([255, 235, 190])[None, None, :] * shade[..., None]
	return np.dstack([rgb, a[..., None] * 255]).round().clip(0, 255).astype(np.uint8)


def main():
	os.makedirs(OUT, exist_ok=True)
	rng = np.random.default_rng(1130)
	for name, frames in (("flame_core", core_frames(rng)), ("flame_body", body_frames(rng)), ("flame_lick", lick_frames(rng))):
		for k, img in enumerate(frames):
			Image.fromarray(img, "RGBA").save(os.path.join(OUT, f"{name}_{k}.png"))
		cover = np.mean([(f[..., 3] > 12).mean() for f in frames])
		print(f"{name}: {len(frames)} frames, covered {cover:.2f}")
	Image.fromarray(glow(rng), "RGBA").save(os.path.join(OUT, "fire_glow.png"))
	Image.fromarray(spark(rng), "RGBA").save(os.path.join(OUT, "fire_spark.png"))
	print(f"wrote {OUT}")


if __name__ == "__main__":
	main()
