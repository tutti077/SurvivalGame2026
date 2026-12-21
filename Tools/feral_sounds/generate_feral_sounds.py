"""Placeholder feral voices, synthesised (Mark 2026-12-20, Prompts tab: "Need to add a noise for Scavs bonebacks and feral
chieftain to make."). Same source-filter idea as Tools/hurt_sounds/generate_hurt_sounds.py: a glottal pulse train through
formant resonators, here made rough (pitch jitter, a sub-harmonic for the growl, breath noise) so it reads as a wild man,
not the player's grunt.

Three events per feral, as the animals have (AnimalBrain.Voice.cs):
  call   a low mutter / growl now and then while calm (idle, wander) with a player near
  alarm  a war cry when it spots a player and starts the chase
  hurt   a short pained bark on a hit, and once more, lower, on death
Three voices:
  scav       thin and raspy, the highest (a skinny man at 85% height)
  boneback   lower, with a gravel growl under it
  chieftain  the deepest and loudest, long roars

Writes 44.1 kHz 16-bit mono WAVs and sounds/ferals/<feral>_{call,alarm,hurt}.sound to Assets/sounds/ferals/
(EntityBrain.Voice.cs plays them). numpy only.

    python Tools/feral_sounds/generate_feral_sounds.py
"""
import json
import os
import wave

import numpy as np

SR = 44100
ROOT = os.path.normpath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT = os.path.join(ROOT, "Assets", "sounds", "ferals")


def resonator(x, freq, bw):
	"""Two-pole resonator with per-sample centre frequency and bandwidth (arrays)."""
	y = np.zeros_like(x)
	y1 = y2 = 0.0
	for i in range(len(x)):
		r = np.exp(-np.pi * bw[i] / SR)
		c = 2 * r * np.cos(2 * np.pi * freq[i] / SR)
		v = (1 - r) * x[i] + c * y1 - r * r * y2
		y[i] = v
		y2, y1 = y1, v
	return y


def glottal(f0, rng, jitter, sub):
	"""Pulses from a pitch track (Hz per sample), with cycle jitter and every other pulse weakened by `sub` (growl)."""
	n = len(f0)
	wob = np.cumsum(rng.normal(0, 1, n))
	wob = wob - np.convolve(wob, np.ones(400) / 400, mode="same")
	f = f0 * (1 + jitter * wob / (np.std(wob) + 1e-9))
	phase = np.cumsum(f / SR)
	frac = phase % 1.0
	pulse = np.where(frac < 0.6, 0.5 - 0.5 * np.cos(np.pi * frac / 0.6), np.cos(np.pi * (frac - 0.6) / 0.8))
	pulse = np.clip(pulse, 0, None)
	src = np.diff(pulse, prepend=0.0)
	cycle = np.floor(phase).astype(int)
	src *= np.where(cycle % 2 == 0, 1.0, 1.0 - sub)
	return src


def voice(rng, sec, f0_track, vowel_a, vowel_b, size, jitter, sub, breath, attack, decay):
	n = int(sec * SR)
	t = np.arange(n) / SR
	k = t / sec
	f0 = np.interp(k, np.linspace(0, 1, len(f0_track)), f0_track)
	src = glottal(f0, rng, jitter, sub)
	src += breath * rng.normal(0, 1, n) * 0.02
	vow = [np.full(n, a) * (1 - k) + b * k for a, b in zip(vowel_a, vowel_b)]
	vow = [v * size for v in vow]
	out = (1.0 * resonator(src, vow[0], np.full(n, 110.0))
		+ 0.6 * resonator(src, vow[1], np.full(n, 140.0))
		+ 0.3 * resonator(src, vow[2], np.full(n, 200.0)))
	env = np.minimum(1.0, t / attack) * np.exp(-decay * k) * (1 - k ** 8)
	out *= env * (1 + 0.15 * rng.normal(0, 1, n).cumsum() / np.sqrt(n))
	out /= np.max(np.abs(out)) + 1e-9
	return out * 0.88


# per feral: base pitch, formant size (lower = bigger chest), jitter, growl, breath, loudness (dB)
FERALS = {
	"scav": dict(f0=150.0, size=1.08, jitter=0.035, sub=0.25, breath=1.4, db=(64, 70, 66)),
	"boneback": dict(f0=112.0, size=0.97, jitter=0.03, sub=0.55, breath=1.1, db=(66, 73, 68)),
	"chieftain": dict(f0=86.0, size=0.88, jitter=0.025, sub=0.7, breath=0.9, db=(70, 80, 74)),
}

# per event: variants of (length s, pitch shape relative to base, vowel start, vowel end, attack s, decay)
EVENTS = {
	"call": [
		(0.70, [0.95, 1.0, 0.9, 0.85], (520, 1050, 2400), (400, 900, 2300), 0.06, 1.4),    # "hrrmm"
		(0.55, [1.0, 0.92, 0.88], (600, 1150, 2450), (450, 1000, 2350), 0.05, 1.6),        # "huhh"
		(0.85, [0.9, 1.0, 0.95, 0.85, 0.8], (480, 980, 2350), (560, 1100, 2400), 0.08, 1.2),
	],
	"alarm": [
		(0.80, [1.15, 1.45, 1.5, 1.3, 1.1], (700, 1250, 2500), (760, 1200, 2450), 0.03, 0.9),  # "HAAH!"
		(0.95, [1.2, 1.55, 1.6, 1.45, 1.2], (650, 1100, 2450), (720, 1300, 2500), 0.04, 0.8),  # "RAAAH!"
		(0.70, [1.3, 1.5, 1.35, 1.15], (740, 1300, 2500), (680, 1150, 2450), 0.03, 1.0),
	],
	"hurt": [
		(0.30, [1.4, 1.2, 0.95], (640, 1200, 2450), (540, 1000, 2350), 0.01, 2.4),         # "ugh"
		(0.26, [1.5, 1.25, 1.0], (700, 1350, 2500), (560, 1100, 2400), 0.01, 2.6),         # "agh"
		(0.36, [1.35, 1.15, 0.9, 0.85], (600, 1150, 2450), (500, 950, 2300), 0.012, 2.2),
	],
}

LENGTH_SCALE = {"scav": 0.95, "boneback": 1.05, "chieftain": 1.25}


def write_wav(path, data):
	pcm = np.clip(data * 32767, -32768, 32767).astype(np.int16)
	with wave.open(path, "wb") as w:
		w.setnchannels(1)
		w.setsampwidth(2)
		w.setframerate(SR)
		w.writeframes(pcm.tobytes())


def write_event(path, sounds, db):
	event = {
		"UI": False,
		"Volume": "0.85,0.85,0",
		"Pitch": "0.95,1.05,0",
		"Decibels": db,
		"SelectionMode": "Random",
		"Sounds": sounds,
		"Occlusion": True,
		"Reflections": True,
		"AirAbsorption": True,
		"Transmission": True,
		"OcclusionRadius": 64,
		"DistanceAttenuation": True,
		"ResourceVersion": 0,
		"__version": 0,
		"__references": [],
	}
	with open(path, "w") as f:
		json.dump(event, f, indent=2)


def main():
	os.makedirs(OUT, exist_ok=True)
	rng = np.random.default_rng(1220)
	count = 0
	for feral, p in FERALS.items():
		for ei, (event, variants) in enumerate(EVENTS.items()):
			names = []
			for i, (sec, shape, va, vb, attack, decay) in enumerate(variants, 1):
				track = [p["f0"] * s for s in shape]
				data = voice(rng, sec * LENGTH_SCALE[feral], track, va, vb, p["size"], p["jitter"], p["sub"], p["breath"],
					attack, decay)
				name = f"{feral}_{event}_{i:02d}"
				write_wav(os.path.join(OUT, name + ".wav"), data)
				names.append(f"sounds/ferals/{name}.vsnd")
				count += 1
			write_event(os.path.join(OUT, f"{feral}_{event}.sound"), names, p["db"][ei])
	print("wrote", count, "feral voice clips to", OUT)


if __name__ == "__main__":
	main()
