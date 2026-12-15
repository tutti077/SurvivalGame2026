"""Bee sounds (Mark 2026-12-15): a wild hive "should ... go buzz buzz so players can hear it from 5 yards away", and the swarm
that comes out when the hive is destroyed buzzes round the player it attacks.

Two seamless loops, synthesised here so they are ours and re-tunable:

  hive_buzz   the calm hum of a hive at rest: a few dozen bees, each a wingbeat tone (a buzzy pulse train, ~190-250 Hz,
              harmonics falling off like a sawtooth) drifting slowly in pitch; a soft breath of filtered noise under them.
  swarm_buzz  the same made angry: more bees, higher and wider in pitch (230-330 Hz), faster drift, a rougher pulse and
              more air - it rises and falls as the cloud churns.

Every component repeats a whole number of times over the loop (frequencies and wobbles are k / LOOP Hz, the noise is
built in the frequency domain), so the end runs straight into the start with no click and no crossfade. The WAVs carry a
`smpl` loop over the whole clip, which is what makes the engine loop them; the code also restarts a loop that ends.
How far each carries is set in code (WildBeehive / BeeSwarm: the hive fades out by 4.6 m, ~5 yards).

Plain numpy (no scipy needed). Writes 44.1 kHz 16-bit mono WAVs and their .sound events into Assets/sounds/bees/, plus an
audition WAV of both (three loops each) when --audition PATH is given.

    python Tools/bee_sounds/generate_bee_sounds.py [--audition <path.wav>]
"""
import argparse
import json
import os
import struct
import wave

import numpy as np

SR = 44100
LOOP = 4.0                                     # seconds per loop
N = int(SR * LOOP)
ROOT = os.path.normpath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT = os.path.join(ROOT, "Assets", "sounds", "bees")


def snap(f):
	"""The nearest frequency that repeats a whole number of times over the loop."""
	return max(1, round(f * LOOP)) / LOOP


def band(x, lo, hi, tilt=0.0):
	"""Zero-phase band pass by FFT (circular, so a loop stays a loop), with a gentle slope (dB / octave) above lo."""
	X = np.fft.rfft(x)
	f = np.fft.rfftfreq(len(x), 1 / SR)
	g = np.clip((f - lo * 0.7) / (lo * 0.3), 0, 1) * np.clip((hi * 1.4 - f) / (hi * 0.4), 0, 1)
	if tilt:
		g = g * np.power(np.maximum(f, lo) / lo, tilt / 6.02)
	return np.fft.irfft(X * g, len(x))


def periodic_noise(rng, lo, hi):
	"""Noise that loops: random phases on the bins between lo and hi."""
	f = np.fft.rfftfreq(N, 1 / SR)
	mag = ((f >= lo) & (f <= hi)).astype(float)
	ph = rng.uniform(0, 2 * np.pi, len(f))
	return np.fft.irfft(mag * np.exp(1j * ph), N)


def wobble(rng, rate_lo, rate_hi, depth):
	"""A slow, loop-whole wander (sum of three sines), scaled to +-depth."""
	t = np.arange(N) / SR
	w = np.zeros(N)
	for k in range(3):
		w += np.sin(2 * np.pi * snap(rng.uniform(rate_lo, rate_hi)) * t + rng.uniform(0, 2 * np.pi)) / (k + 1)
	return w / np.max(np.abs(w)) * depth


def bee(rng, f0, drift, harmonics, rough):
	"""One bee: a pulse train at the wingbeat (harmonics ~1/k, a little odd-heavy so it buzzes), its pitch drifting."""
	t = np.arange(N) / SR
	f0 = snap(f0)
	# phase = 2 pi (f0 t + integral of the drift); the drift is loop-whole so the phase lands back on a whole cycle
	dev = wobble(rng, 0.15, 1.2, drift)                    # Hz
	phase = 2 * np.pi * (f0 * t + np.cumsum(dev - dev.mean()) / SR)
	y = np.zeros(N)
	for k in range(1, harmonics + 1):
		amp = (1.0 / k) * (1.25 if k % 2 else 0.8)
		y += amp * np.sin(k * phase + rng.uniform(0, 2 * np.pi))
	# the wing stroke: a quick amplitude flutter at the wingbeat, plus a rough edge
	y *= 1.0 + rough * np.sin(phase + 0.7)
	return y


def buzz(seed, bees, f_lo, f_hi, drift, harmonics, rough, air, swell, swell_rate):
	rng = np.random.default_rng(seed)
	x = np.zeros(N)
	for _ in range(bees):
		x += bee(rng, rng.uniform(f_lo, f_hi), drift * rng.uniform(0.6, 1.4), harmonics, rough) * rng.uniform(0.5, 1.0)
	x /= np.max(np.abs(x))
	x = band(x, 140, 3200, tilt=-2.0)
	noise = periodic_noise(rng, 300, 4000)
	x += air * noise / np.max(np.abs(noise))
	# the whole cloud swells and settles
	x *= 1.0 + wobble(rng, swell_rate * 0.6, swell_rate * 1.4, swell)
	return x / np.max(np.abs(x))


def write_wav(name, x, peak):
	"""16-bit mono WAV with a `smpl` chunk looping the whole clip (start 0, end N - 1, forward, infinite)."""
	data = (np.clip(x * peak, -1, 1) * 32767).astype("<i2").tobytes()
	path = os.path.join(OUT, name + ".wav")
	with wave.open(path, "wb") as w:
		w.setnchannels(1)
		w.setsampwidth(2)
		w.setframerate(SR)
		w.writeframes(data)
	# append the smpl chunk and fix the RIFF size
	smpl = struct.pack("<9I", 0, 0, int(1e9 / SR), 60, 0, 0, 0, 1, 0)
	smpl += struct.pack("<6I", 0, 0, 0, N - 1, 0, 0)
	with open(path, "r+b") as f:
		f.seek(0, 2)
		f.write(b"smpl" + struct.pack("<I", len(smpl)) + smpl)
		size = f.tell()
		f.seek(4)
		f.write(struct.pack("<I", size - 8))
	return path


def write_event(name, sound):
	evt = {
		"UI": False,
		"Volume": "1.00,1.00,0",
		"Pitch": "0.97,1.03,0",
		"Decibels": 70,
		"SelectionMode": "Random",
		"Sounds": [f"sounds/bees/{sound}.vsnd"],
		"Occlusion": False,
		"Reflections": False,
		"AirAbsorption": True,
		"Transmission": False,
		"OcclusionRadius": 64,
		"DistanceAttenuation": False,   # the falloff is BeeBuzzLoop's (WildBeehive.cs): the engine's would stack on it
		"ResourceVersion": 0,
		"__version": 0,
		"__references": [],
	}
	with open(os.path.join(OUT, name + ".sound"), "w", encoding="utf-8", newline="\n") as f:
		json.dump(evt, f, indent=2)
		f.write("\n")


def main():
	ap = argparse.ArgumentParser()
	ap.add_argument("--audition", help="also write both loops, three times each, to this WAV")
	args = ap.parse_args()
	os.makedirs(OUT, exist_ok=True)

	hive = buzz(2026121501, bees=28, f_lo=190, f_hi=250, drift=4.0, harmonics=12, rough=0.25, air=0.12, swell=0.18, swell_rate=0.3)
	swarm = buzz(2026121502, bees=48, f_lo=230, f_hi=330, drift=12.0, harmonics=14, rough=0.5, air=0.22, swell=0.35, swell_rate=0.9)
	write_wav("hive_buzz", hive, 0.6)
	write_wav("swarm_buzz", swarm, 0.85)
	write_event("bee_hive_buzz", "hive_buzz")
	write_event("bee_swarm_buzz", "swarm_buzz")
	print("wrote", OUT)

	if args.audition:
		gap = np.zeros(int(SR * 0.5))
		y = np.concatenate([np.tile(hive * 0.6, 3), gap, np.tile(swarm * 0.85, 3)])
		with wave.open(args.audition, "wb") as w:
			w.setnchannels(1)
			w.setsampwidth(2)
			w.setframerate(SR)
			w.writeframes((np.clip(y, -1, 1) * 32767).astype("<i2").tobytes())
		print("audition", args.audition)


if __name__ == "__main__":
	main()
