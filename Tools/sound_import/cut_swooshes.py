"""Cuts the sword swooshes out of Mark's swoosh recording (Mark 2026-12-22: "Can you use this for sword swoosh sound? Delete
the other" ... "Don't play the whole clip, it's like 30 individual swooshes so maybe splice it a few times and play those
randomly?"). Source: Tools/sound_import/source/sword_swooshes_freesound_874943.wav (freesound.org 874943, "swinging a reed
in my booth" by quetzalyverde; check its licence before release), 24-bit mono 48 kHz, 106 s.

Swooshes are found by level (10 ms RMS over the 20th..99.5th percentile range), and ten clean ones are kept by hand from
the measurements (0.25-0.8 s long, no clipping, at least 0.25 s from the next sound, a soft rise, a 0.8-5 kHz centroid):
the takes starting at the times in PICKS. Each is cut 30 ms early and 80 ms late, faded in 5 ms and out 40 ms, set to the
same loudness (RMS 0.12) and peaked at -3 dBFS at most, then written as Assets/sounds/combat/swoosh_NN.wav; melee_swing.sound
picks one at random (PlayerCombat.CombatAudio.cs plays it as an attack is unleashed).

    python Tools/sound_import/cut_swooshes.py
"""
import json
import os
import wave

import numpy as np

ROOT = os.path.normpath(os.path.join(os.path.dirname(__file__), "..", ".."))
SRC = os.path.join(ROOT, "Tools", "sound_import", "source", "sword_swooshes_freesound_874943.wav")
OUT = os.path.join(ROOT, "Assets", "sounds", "combat")
# (start s, length s) of each kept swoosh in the source
PICKS = [(6.93, 0.43), (11.27, 0.48), (31.82, 0.58), (36.35, 0.49), (40.80, 0.70),
	(61.35, 0.26), (70.64, 0.28), (75.04, 0.26), (76.75, 0.54), (79.49, 0.26)]


def load(path):
	w = wave.open(path)
	sr, n, width = w.getframerate(), w.getnframes(), w.getsampwidth()
	raw = w.readframes(n)
	if width == 3:
		b = np.frombuffer(raw, np.uint8).reshape(-1, 3)
		x = b[:, 0].astype(np.int32) | (b[:, 1].astype(np.int32) << 8) | (b[:, 2].astype(np.int32) << 16)
		x = np.where(x >= 1 << 23, x - (1 << 24), x) / float(1 << 23)
	else:
		x = np.frombuffer(raw, np.int16) / 32768.0
	return x, sr


def main():
	x, sr = load(SRC)
	names = []
	for i, (start, length) in enumerate(PICKS, 1):
		a = max(0, int((start - 0.03) * sr))
		b = int((start + length + 0.08) * sr)
		s = x[a:b].copy()
		fi, fo = int(0.005 * sr), int(0.04 * sr)
		s[:fi] *= np.linspace(0, 1, fi)
		s[-fo:] *= np.linspace(1, 0, fo)
		s *= 0.12 / np.sqrt((s ** 2).mean())
		peak = np.abs(s).max()
		if peak > 0.707:
			s *= 0.707 / peak
		pcm = np.clip(s * 32767, -32768, 32767).astype(np.int16)
		name = f"swoosh_{i:02d}"
		with wave.open(os.path.join(OUT, name + ".wav"), "wb") as w:
			w.setnchannels(1)
			w.setsampwidth(2)
			w.setframerate(sr)
			w.writeframes(pcm.tobytes())
		names.append(f"sounds/combat/{name}.vsnd")

	path = os.path.join(OUT, "melee_swing.sound")
	event = json.load(open(path))
	event["Sounds"] = names
	with open(path, "w") as f:
		json.dump(event, f, indent=2)
	print("wrote", len(names), "swooshes to", OUT)


if __name__ == "__main__":
	main()
