"""Whitetail meat round 3 (Mark 2026-12-06: "whitetail meat needs work still, any other ways to make it feel realistic?
maybe don't make the top perfectly flat and blank"). Fox meat and jay feather are round 2's / round 1's.
A venison loin as it comes off the deer:
- the top is no longer a flat lid: the sides carry on up and round over it, so the flat bit left on top is small, and a
  shallow groove runs the length of it where two muscles lie side by side;
- the top is lumpy and sags a little toward one end;
- silverskin: the thin pale sheet loin meat is wrapped in, in wandering streaks along the top and down its upper sides,
  half see-through so the red shows under it;
- the muscle seam down the groove is a pale line, and the fat strip runs along one side under the rim;
- matt, not glossy.
Flat four-sided panels on whole pixels, no corner sticking out, no stray triangles. Run: python Tools/item_models/resource_items3_round3.py"""
import math, os, sys
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import quadkit  # noqa: E402
import grapple_round1 as gr  # noqa: E402
import resource_items3_round1 as m1  # noqa: E402
import resource_items3_round2 as m2  # noqa: E402
import resource_items_view as v1  # noqa: E402
from make_viewer import write_viewer  # noqa: E402

SILVER = np.array([214, 210, 218.0])
HEIGHTS = [0.0, 0.008, 0.022, 0.038, 0.052, 0.064, 0.073, 0.079]
SCALE = [0.94, 1.0, 1.02, 1.0, 0.95, 0.85, 0.68, 0.46]


def lift(y, z, lv):
	top = lv ** 2
	groove = -0.007 * math.exp(-((z - 0.006) / 0.012) ** 2)                 # two muscles side by side
	lumps = 0.004 * math.sin(y / 0.027 + 0.6) + 0.003 * math.sin(z / 0.019 - 1.1) + 0.0025 * math.sin((y + z) / 0.015)
	sag = -0.008 * (y + 0.135) / 0.27                                       # lower toward one end
	return top * (groove + lumps + sag)


def extra(tex, W, H, rng):
	"""Silverskin along the upper side band and over the top; the muscle seam down the top's middle."""
	uu = np.arange(W)[None, :] / max(W - 1, 1)
	sk = m1.stretched_noise(rng, H, W, 7, 2).T if False else None
	streak = m1.stretched_noise(rng, W, H, 9, 9).T          # streaks run along the loin (round the band = along its length on the long sides)
	a = np.clip((streak - 0.58) / 0.12, 0, 1) * np.clip((uu - 0.55) / 0.25, 0, 1) * 0.55
	tex[:H, :W] = tex[:H, :W] * (1 - a[..., None]) + SILVER * a[..., None]
	top = tex[128:256, W + 6:W + 134]
	sstreak = m1.stretched_noise(rng, 128, 128, 8, 10)       # on top the streaks run along the loin (columns = along)
	b = np.clip((sstreak - 0.55) / 0.15, 0, 1)[..., None] * 0.5
	top = top * (1 - b) + SILVER * b
	rows = np.arange(128)[:, None]
	seam_row = 64 + 6 * 256 / 1000 + 2.5 * np.sin(np.arange(128)[None, :] / 9.0)   # the groove line, wavering
	seam = np.clip(1 - np.abs(rows - seam_row) / 1.4, 0, 1)[..., None] * 0.6
	top = top * (1 - seam) + np.array([226, 196, 188.0]) * seam
	tex[128:256, W + 6:W + 134] = top


def whitetail():
	out = m2.round_outline(16, 0.135, 0.050, 0.04, 2.0)
	return m2.chunk(out, HEIGHTS, SCALE, lift, 9, np.array([170, 52, 56.0]), np.array([104, 22, 30.0]), 0.08, 0.42, 0.30, 0, extra)


def main():
	wt, wtt = whitetail(); fx, ft = m2.fox(); jf, jft, _ = m1.feather(); pw, pwt = m2.whitetail()
	_, _, bad, _, _ = quadkit.peaks(wt, 40.0)
	quadkit.panelize(wt, name="whitetail meat"); lo, hi = wt.bounds(); print(f"   size {np.round(hi - lo, 3)}, corners sticking out {len(bad)}")
	for m in (fx, pw): quadkit.panelize(m, quiet=True); quadkit.smooth(m, crease_deg=62)
	quadkit.panelize(jf, quiet=True)
	quadkit.smooth(wt, crease_deg=40)
	write_viewer(os.path.join(HERE, "preview", "variants", "resource_items3_viewer.html"), "Fox meat, whitetail meat, jay feather viewer",
				 [("Whitetail meat: loin with silverskin", wt, wtt, 1.0, 0.02), ("Fox meat: a thick wedge", fx, ft, 1.0, 0.07), ("Jay feather", jf, jft),
				  ("Previous whitetail", pw, pwt, 1.0, 0.07)])
	print("wrote viewer")


if __name__ == "__main__":
	main()
