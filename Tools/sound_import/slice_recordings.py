"""Cuts Mark's recordings (Tools/sound_import/source/, dropped in Assets/sounds/for claude on 2026-12-21) into the game's
sound clips and writes their .sound events. Each voice recording is a row of takes with silence between them; a take is
"noise N" counted from the start of the file, the way Mark names them in the Playtest notes.

  feral_noises.wav        13 takes   noise 1 -> ferals/feral_alert   (a feral first hears something, the "?")
                                     noise 2 -> ferals/feral_spot    (it sees the player, the "!")
                                     noise 5 -> ferals/feral_hurt    (it gets hurt; lower on death)
  player_hurt_noises.mp3  14 takes   noises 3-14 -> player/hurt_grunt (Mark: any except 1 and 2)
  sword_swing.wav         1 take     -> combat/melee_swing           (an attack is unleashed)
  footsteps_wood.mp3      a walk     -> footsteps/footstep_wood      (the 6 loudest steps)

The MP3s need a decoder, so this runs in Blender's Python (its `aud` module); writes 44.1 kHz 16-bit mono WAVs.

    "C:/Program Files/Blender Foundation/Blender 5.1/blender.exe" -b --python Tools/sound_import/slice_recordings.py
"""
import json
import os
import wave

import aud
import numpy as np

SR = 44100
HERE = os.path.dirname(os.path.abspath(__file__))
SRC = os.path.join(HERE, "source")
OUT = os.path.normpath(os.path.join(HERE, "..", "..", "Assets", "sounds"))


def load(name):
	"""Mono float samples at 44.1 kHz."""
	sound = aud.Sound(os.path.join(SRC, name)).resample(SR, 3)
	data = sound.data()
	return data.mean(axis=1).astype(np.float64) if data.ndim > 1 else data.astype(np.float64)


def envelope(a, seconds):
	win = int(SR * seconds)
	blocks = len(a) // win
	return np.sqrt((a[:blocks * win].reshape(blocks, win) ** 2).mean(axis=1)), win


def takes(a, loud=0.02, quiet=0.004, gap_seconds=0.25):
	"""(start, end) samples of each take: found where the level passes `loud`, widened out to where it falls under `quiet`."""
	env, win = envelope(a, 0.01)
	found = []
	start = None
	gap = 0
	for i, level in enumerate(env):
		if level > loud:
			if start is None:
				start = i
			gap = 0
		elif start is not None:
			gap += 1
			if gap * 0.01 > gap_seconds:
				found.append([start, i - gap])
				start = None
	if start is not None:
		found.append([start, len(env) - 1])
	for take in found:
		while take[0] > 0 and env[take[0] - 1] > quiet:
			take[0] -= 1
		while take[1] < len(env) - 1 and env[take[1] + 1] > quiet:
			take[1] += 1
	return [(s * win, (e + 1) * win) for s, e in found]


def clip(a, start, end, peak, pad_in=0.01, pad_out=0.04):
	s = max(0, start - int(SR * pad_in))
	e = min(len(a), end + int(SR * pad_out))
	c = a[s:e].copy()
	fade_in = min(len(c), int(SR * 0.005))
	fade_out = min(len(c), int(SR * 0.03))
	c[:fade_in] *= np.linspace(0, 1, fade_in)
	c[-fade_out:] *= np.linspace(1, 0, fade_out)
	top = np.abs(c).max()
	return c * (peak / top) if top > 0 else c


def write_wav(path, samples):
	os.makedirs(os.path.dirname(path), exist_ok=True)
	with wave.open(path, "wb") as w:
		w.setnchannels(1)
		w.setsampwidth(2)
		w.setframerate(SR)
		w.writeframes((np.clip(samples, -1, 1) * 32767).astype("<i2").tobytes())


def write_event(path, sounds, decibels, volume, pitch):
	event = {
		"UI": False,
		"Volume": f"{volume},{volume},0",
		"Pitch": f"{pitch[0]},{pitch[1]},0",
		"Decibels": decibels,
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
	with open(path, "w", encoding="utf-8", newline="\n") as f:
		json.dump(event, f, indent=2)


def main():
	# ferals: one take per event
	feral = load("feral_noises.wav")
	feral_takes = takes(feral)
	assert len(feral_takes) == 13, f"feral_noises.wav: {len(feral_takes)} takes, expected 13"
	for event, noise, db in (("feral_alert", 1, 66), ("feral_spot", 2, 72), ("feral_hurt", 5, 68)):
		s, e = feral_takes[noise - 1]
		write_wav(os.path.join(OUT, "ferals", f"{event}_01.wav"), clip(feral, s, e, 0.8))
		write_event(os.path.join(OUT, "ferals", f"{event}.sound"), [f"sounds/ferals/{event}_01.vsnd"], db, 0.85, (0.95, 1.05))

	# player hurt: every take but the first two
	hurt = load("player_hurt_noises.mp3")
	hurt_takes = takes(hurt)
	assert len(hurt_takes) == 14, f"player_hurt_noises.mp3: {len(hurt_takes)} takes, expected 14"
	names = []
	for n, noise in enumerate(range(3, 15), 1):
		s, e = hurt_takes[noise - 1]
		write_wav(os.path.join(OUT, "player", f"hurt_grunt_{n:02d}.wav"), clip(hurt, s, e, 0.8))
		names.append(f"sounds/player/hurt_grunt_{n:02d}.vsnd")
	write_event(os.path.join(OUT, "player", "hurt_grunt.sound"), names, 68, 0.85, (0.96, 1.04))

	# sword swing: the whole (very quiet) file, brought up to level
	swing = load("sword_swing.wav")
	write_wav(os.path.join(OUT, "combat", "swing_01.wav"), clip(swing, 0, len(swing), 0.6, pad_in=0, pad_out=0))
	write_event(os.path.join(OUT, "combat", "melee_swing.sound"), ["sounds/combat/swing_01.vsnd"], 62, 0.6, (0.92, 1.1))

	# wood footsteps: the 6 loudest steps of the walk, each from just before its hit to 0.22 s after
	wood = load("footsteps_wood.mp3")
	env, win = envelope(wood, 0.01)
	peaks = [i for i in range(len(env)) if env[i] > 0.03 and env[i] == env[max(0, i - 15):i + 16].max()]
	peaks = sorted(sorted(peaks, key=lambda i: -env[i])[:6])
	names = []
	for n, i in enumerate(peaks, 1):
		write_wav(os.path.join(OUT, "footsteps", f"wood_{n:02d}.wav"), clip(wood, (i - 3) * win, (i + 22) * win, 0.6, pad_in=0, pad_out=0))
		names.append(f"sounds/footsteps/wood_{n:02d}.vsnd")
	write_event(os.path.join(OUT, "footsteps", "footstep_wood.sound"), names, 58, 0.3, (0.92, 1.08))
	print("SLICED", len(feral_takes), "feral takes,", len(hurt_takes), "hurt takes,", len(peaks), "wood steps")


main()
