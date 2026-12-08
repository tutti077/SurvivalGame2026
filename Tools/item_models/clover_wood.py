"""The wood shade shared by hand-held items (Mark 2026-12-06: "make it the same shade as the clover hills logs").
The reference is the log a felled Clover Hills elm leaves: models/environment/cloverHills/trees/elm/elm_bark_v76.png.
log_shade() keeps a wood texture's own light-and-dark pattern and moves its colours onto that log's: same average
colour, same spread from its dark cracks to its pale ridges."""
import os
import numpy as np
from PIL import Image

ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", ".."))
LOG = os.path.join(ROOT, "Assets", "models", "environment", "cloverHills", "trees", "elm", "elm_bark_v76.png")
LUM = np.array([0.299, 0.587, 0.114])


def log_shade(tex, mask=None):
	"""tex: float array (h, w, 3). Returns it with the pixels in mask (default: all) in the Clover Hills log's shade."""
	ref = np.asarray(Image.open(LOG).convert("RGB"), float).reshape(-1, 3)
	mean, dev = ref.mean(0), ref.std(0)
	if mask is None:
		mask = np.ones(tex.shape[:2], bool)
	lum = tex @ LUM
	z = (lum - lum[mask].mean()) / max(lum[mask].std(), 1e-6)
	out = tex.copy()
	out[mask] = np.clip(mean + z[..., None] * dev, 0, 255)[mask]
	return out
