"""Cuts Mark's grass walk (Tools/sound_import/source/footsteps_grass.mp3, ripped from the video he picked on 2026-12-29,
Playtest notes: "use this sound effect instead for grass") into single steps and writes the footstep_grass event that
PlayerMovement.FootstepAudio.cs plays on Clover grass.

  footsteps_grass.mp3  a ~20 s walk  ->  Assets/sounds/footsteps/grass_01..06.wav + footstep_grass.sound

A step is a peak of the 10 ms level at least a quarter of the loudest, the highest within 0.2 s either side; the six
loudest with no other step within 0.3 s (a double scuff reads badly) are kept. Each clip starts 10 ms before the step's
onset (where the level first rose past 10 % of its peak) and runs 0.32 s, so the crunch sits on the frame the foot lands.
Peaks are evened to 0.6 like the wood steps; the event's volume matches the other surfaces (about 6 dB down since
2026-12-27).

The MP3 needs a decoder: ffmpeg when it is on the PATH, else Blender's `aud` module:
    python Tools/sound_import/slice_grass_steps.py
    "C:/Program Files/Blender Foundation/Blender 5.1/blender.exe" -b --python Tools/sound_import/slice_grass_steps.py
"""

import json
import os
import shutil
import subprocess
import wave

import numpy as np

SR = 44100
HERE = os.path.dirname(os.path.abspath(__file__))
SRC = os.path.join(HERE, "source", "footsteps_grass.mp3")
OUT = os.path.normpath(os.path.join(HERE, "..", "..", "Assets", "sounds", "footsteps"))
STEPS = 6
CLIP_SECONDS = 0.32
EVENT_VOLUME = 0.13


def load():
	"""Mono float samples at 44.1 kHz."""
	if shutil.which("ffmpeg"):
		raw = subprocess.run(["ffmpeg", "-loglevel", "error", "-i", SRC, "-ac", "1", "-ar", str(SR), "-f", "s16le", "-"],
			check=True, capture_output=True).stdout
		return np.frombuffer(raw, "<i2").astype(np.float64) / 32768.0
	import aud
	data = aud.Sound(SRC).resample(SR, 3).data()
	return data.mean(axis=1).astype(np.float64) if data.ndim > 1 else data.astype(np.float64)


def write_wav(path, samples):
	with wave.open(path, "wb") as w:
		w.setnchannels(1)
		w.setsampwidth(2)
		w.setframerate(SR)
		w.writeframes((np.clip(samples, -1, 1) * 32767).astype("<i2").tobytes())


def main():
	a = load()
	win = SR // 100
	blocks = len(a) // win
	env = np.sqrt((a[:blocks * win].reshape(blocks, win) ** 2).mean(axis=1))
	floor = 0.25 * env.max()
	peaks = [i for i in range(len(env)) if env[i] > floor and env[i] == env[max(0, i - 20):i + 21].max()]
	alone = [p for k, p in enumerate(peaks)
		if (k == 0 or p - peaks[k - 1] > 30) and (k == len(peaks) - 1 or peaks[k + 1] - p > 30)]
	chosen = sorted(sorted(alone, key=lambda i: -env[i])[:STEPS])
	assert len(chosen) == STEPS, f"only {len(chosen)} clean steps in the recording"

	os.makedirs(OUT, exist_ok=True)
	names = []
	for n, p in enumerate(chosen, 1):
		onset = p
		while onset > 0 and env[onset - 1] > 0.1 * env[p]:
			onset -= 1
		start = max(0, onset * win - SR // 100)
		c = a[start:start + int(SR * CLIP_SECONDS)].copy()
		fade_in, fade_out = int(SR * 0.004), int(SR * 0.06)
		c[:fade_in] *= np.linspace(0, 1, fade_in)
		c[-fade_out:] *= np.linspace(1, 0, fade_out)
		c *= 0.6 / np.abs(c).max()
		write_wav(os.path.join(OUT, f"grass_{n:02d}.wav"), c)
		names.append(f"sounds/footsteps/grass_{n:02d}.vsnd")

	event = {
		"UI": False,
		"Volume": f"{EVENT_VOLUME},{EVENT_VOLUME},0",
		"Pitch": "0.92,1.08,0",
		"Decibels": 58,
		"SelectionMode": "Random",
		"Sounds": names,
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
	with open(os.path.join(OUT, "footstep_grass.sound"), "w", encoding="utf-8", newline="\n") as f:
		json.dump(event, f, indent=2)
	print("SLICED", STEPS, "grass steps at", ", ".join(f"{p / 100:.2f}s" for p in chosen))


main()
