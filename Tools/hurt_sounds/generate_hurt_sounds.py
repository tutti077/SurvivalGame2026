"""Placeholder player hurt grunts ("enngh"), synthesised (Mark 2026-12-17 playtest notes: "When player gets hurt they should
make an enngh sound"; he asked for a placeholder until a real voice exists).

A short source-filter voice: a glottal pulse train whose pitch falls (a pained grunt) through formant resonators that
glide from an open "eh/uh" into the nasal "ng" (low nasal resonance, the higher formants damped), with a little breath
noise. Four variants differ in pitch, length and vowel so repeated hits do not sound identical. numpy only.

Writes 44.1 kHz 16-bit mono WAVs and sounds/player/hurt_grunt.sound to Assets/sounds/player/ (PlayerVitals plays it on
every damaging hit, PlayerVitals.HurtGrunt.cs).

    python Tools/hurt_sounds/generate_hurt_sounds.py
"""
import json
import os
import wave

import numpy as np

SR = 44100
ROOT = os.path.normpath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT = os.path.join(ROOT, "Assets", "sounds", "player")


def resonator(x, freq, bw):
    """Two-pole resonator with per-sample centre frequency and bandwidth (arrays), unity-ish gain at the peak."""
    y = np.zeros_like(x)
    y1 = y2 = 0.0
    for i in range(len(x)):
        r = np.exp(-np.pi * bw[i] / SR)
        c = 2 * r * np.cos(2 * np.pi * freq[i] / SR)
        g = 1 - r
        v = g * x[i] + c * y1 - r * r * y2
        y[i] = v
        y2, y1 = y1, v
    return y


def glottal_train(f0):
    """Rosenberg-like pulses from an instantaneous pitch track (Hz per sample)."""
    phase = np.cumsum(f0 / SR)
    p = phase % 1.0
    open_q = 0.6
    pulse = np.where(p < open_q * 0.66, 0.5 * (1 - np.cos(np.pi * p / (open_q * 0.66))),
                     np.where(p < open_q, np.cos(np.pi / 2 * (p - open_q * 0.66) / (open_q * 0.34)), 0.0))
    return np.diff(pulse, prepend=0.0)  # radiation: the derivative


def grunt(rng, seconds, f0_start, f0_end, vowel, nasal_at):
    n = int(SR * seconds)
    t = np.arange(n) / SR
    k = t / seconds
    jitter = 1 + 0.015 * np.convolve(rng.standard_normal(n), np.ones(400) / 400, mode="same") * 20
    f0 = (f0_start + (f0_end - f0_start) * k ** 0.7) * jitter
    src = glottal_train(f0)
    src += 0.04 * rng.standard_normal(n) * np.exp(-6 * k)  # breath at the onset

    # vowel → nasal glide
    m = np.clip((k - nasal_at) / 0.25, 0, 1)
    m = m * m * (3 - 2 * m)
    f1 = vowel[0] * (1 - m) + 280 * m
    f2 = vowel[1] * (1 - m) + 1100 * m
    f3 = vowel[2] * (1 - m) + 2300 * m
    out = (1.0 * resonator(src, f1, np.full(n, 90.0))
           + 0.55 * (1 - 0.6 * m) * resonator(src, f2, np.full(n, 120.0))
           + 0.25 * (1 - 0.7 * m) * resonator(src, f3, np.full(n, 170.0))
           + 0.9 * m * resonator(src, np.full(n, 250.0), np.full(n, 60.0)))  # nasal murmur

    env = np.minimum(1.0, t / 0.012) * np.exp(-2.2 * k) * (1 - k ** 6)
    env *= 1 + 0.35 * np.exp(-((t - 0.03) / 0.03) ** 2)  # the push at the start of the grunt
    out *= env
    out /= np.max(np.abs(out)) + 1e-9
    return out * 0.85


def write_wav(path, data):
    pcm = np.clip(data * 32767, -32768, 32767).astype(np.int16)
    with wave.open(path, "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(SR)
        w.writeframes(pcm.tobytes())


def main():
    os.makedirs(OUT, exist_ok=True)
    rng = np.random.default_rng(1217)
    variants = [
        (0.36, 165, 112, (620, 1200, 2450), 0.35),   # "uhnng"
        (0.30, 180, 125, (540, 1750, 2500), 0.30),   # "ehng", shorter
        (0.44, 150, 100, (680, 1150, 2400), 0.40),   # lower, longer
        (0.33, 172, 118, (600, 1400, 2450), 0.28),
    ]
    names = []
    for i, (sec, a, b, vowel, nasal_at) in enumerate(variants, 1):
        name = f"hurt_grunt_{i:02d}"
        write_wav(os.path.join(OUT, name + ".wav"), grunt(rng, sec, a, b, vowel, nasal_at))
        names.append(f"sounds/player/{name}.vsnd")

    event = {
        "UI": False,
        "Volume": "0.85,0.85,0",
        "Pitch": "0.94,1.06,0",
        "Decibels": 68,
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
    with open(os.path.join(OUT, "hurt_grunt.sound"), "w") as f:
        json.dump(event, f, indent=2)
    print("wrote", len(names), "grunts to", OUT)


if __name__ == "__main__":
    main()
