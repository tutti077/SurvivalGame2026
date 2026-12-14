"""Stasis pod flight sound: the whizz of the pod falling through the air (Mark 2026-12-02: "add some noises as it flies
through their air, maybe a whizz of some kind?").

One clip spans the whole flight (StasisPod.FlightSeconds, 6.5 s on the prefab): StasisPod starts it at launch, keeps
the handle on the pod, scales its pitch by 6.5 / FlightSeconds and stops it at impact, where the engine's explosion +
metal thump take over. Physical air only - no sine oscillators (the grapple history: swept sines read "too electronic",
plain noise "static"):
  roar      brown-ish noise through a low-pass whose cutoff opens with speed (the air tearing past the hull),
  whistle   noise through two narrow resonators (an edge tone: the hull's lips and the door seam) gliding up with speed -
            the "whizz", breathy, never a pure tone,
  buffet    the roar's level wobbling 7-13 Hz (turbulence slapping the shell),
  rumble    a sub-bass swell over the last 1.6 s (the ground coming up; it meets the camera shake).
Loudness rises with speed squared - the pod's arc accelerates (s = u^1.55 in StasisPod.FlightPoint).

Writes 44.1 kHz 16-bit mono WAVs (one per take) and the pod_whizz.sound event (random take) to Assets/sounds/pod/, plus
an audition WAV with every take in a row when --audition PATH is given.

    python Tools/pod_sounds/generate_pod_sounds.py [--audition <path.wav>]
"""
import argparse
import json
import os

import numpy as np
from scipy.io import wavfile
from scipy.signal import butter, sosfilt, lfilter

SR = 44100
FLIGHT = 6.5
ROOT = os.path.normpath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT = os.path.join(ROOT, "Assets", "sounds", "pod")

# seed, whistle base pitch (x), whistle level, roar brightness (x)
TAKES = [
    dict(seed=8101, pitch=1.00, whistle=0.55, bright=1.00),
    dict(seed=8102, pitch=0.85, whistle=0.45, bright=0.90),
    dict(seed=8103, pitch=1.15, whistle=0.60, bright=1.10),
]


def norm(x):
    return x / max(1e-9, np.max(np.abs(x)))


def resonator(src, f, bw):
    """`src` through a two-pole resonator whose centre `f` (Hz, per sample) glides; bandwidth `bw` Hz."""
    r = np.broadcast_to(np.exp(-np.pi * np.asarray(bw, dtype=float) / SR), src.shape)
    c1 = (2 * r * np.cos(2 * np.pi * f / SR)).tolist()
    c2 = (-r * r).tolist()
    g = (1 - r).tolist()
    s = src.tolist()
    y = [0.0] * len(s)
    y1 = y2 = 0.0
    for k in range(len(s)):
        v = g[k] * s[k] + c1[k] * y1 + c2[k] * y2
        y2, y1 = y1, v
        y[k] = v
    return norm(np.array(y))


def varying_lowpass(src, fc):
    """One-pole low-pass with a cutoff per sample (Hz)."""
    a = np.exp(-2 * np.pi * fc / SR).tolist()
    s = src.tolist()
    y = [0.0] * len(s)
    p = 0.0
    for k in range(len(s)):
        p = (1 - a[k]) * s[k] + a[k] * p
        y[k] = p
    return np.array(y)


def whizz(take):
    rng = np.random.default_rng(take["seed"])
    n = int(SR * FLIGHT)
    t = np.arange(n) / SR
    u = t / FLIGHT
    # Speed along the arc: d/du of u^1.55, normalised so the end is 1.
    speed = np.clip(u, 1e-4, 1) ** 0.55
    speed = speed / speed[-1]

    # roar
    white = rng.standard_normal(n)
    brown = lfilter([1.0], [1.0, -0.985], white)
    brown = norm(brown - np.mean(brown))
    cutoff = (250 + 2300 * speed ** 1.5) * take["bright"]
    roar = varying_lowpass(varying_lowpass(0.8 * brown + 0.2 * white, cutoff), cutoff)   # 12 dB / octave: air, not hiss
    roar = norm(sosfilt(butter(2, 40, btype="highpass", fs=SR, output="sos"), roar))
    buffet_rate = 7 + 6 * speed
    buffet_phase = 2 * np.pi * np.cumsum(buffet_rate) / SR
    wobble = 0.5 + 0.5 * np.sin(buffet_phase + rng.uniform(0, 6))
    roar *= 1 - 0.35 * wobble * speed

    # whistle: two edge tones, the upper a fifth-ish above, gliding with speed and wandering a little
    drift = lfilter([1.0], [1.0, -0.9995], rng.standard_normal(n)) * 0.002
    f1 = (420 + 900 * speed ** 1.3) * take["pitch"] * (1 + drift)
    f2 = f1 * 1.47
    w = rng.standard_normal(n)
    whistle = 0.7 * resonator(w, f1, 35 + 25 * speed) + 0.3 * resonator(rng.standard_normal(n), f2, 50)
    whistle = norm(whistle) * (0.5 + 0.5 * wobble)

    # rumble: sub swell in the last 1.6 s
    lead = np.clip((t - (FLIGHT - 1.6)) / 1.6, 0, 1) ** 2
    rumble = norm(sosfilt(butter(2, [25, 90], btype="bandpass", fs=SR, output="sos"), rng.standard_normal(n))) * lead

    level = 0.08 + 0.92 * speed ** 2
    mix = level * (roar + take["whistle"] * whistle) + 0.6 * rumble
    fade = np.clip(t / 0.5, 0, 1) ** 2   # out of the far distance
    end = np.clip((FLIGHT - t) / 0.03, 0, 1)   # click-free end (the code stops it at impact anyway)
    return norm(mix * fade * end) * 0.92


def write_event(names):
    evt = {
        "UI": False,
        "Volume": "1.00,1.00,0",
        "Pitch": "0.97,1.03,0",
        "Decibels": 100,
        "SelectionMode": "Random",
        "Sounds": [f"sounds/pod/{s}.vsnd" for s in names],
        "Occlusion": False,
        "Reflections": True,
        "AirAbsorption": True,
        "Transmission": True,
        "OcclusionRadius": 64,
        "DistanceAttenuation": True,
        "ResourceVersion": 0,
        "__version": 0,
        "__references": [],
    }
    with open(os.path.join(OUT, "pod_whizz.sound"), "w", encoding="utf-8", newline="\n") as f:
        json.dump(evt, f, indent=2)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--audition")
    args = ap.parse_args()
    os.makedirs(OUT, exist_ok=True)
    names, parts = [], []
    for i, take in enumerate(TAKES):
        name = f"whizz_{i + 1:02d}"
        x = whizz(take)
        wavfile.write(os.path.join(OUT, name + ".wav"), SR, (np.clip(x, -1, 1) * 32767).astype(np.int16))
        names.append(name)
        parts += [x, np.zeros(int(SR * 0.8))]
    write_event(names)
    if args.audition:
        wavfile.write(args.audition, SR, (np.clip(np.concatenate(parts), -1, 1) * 32767).astype(np.int16))
    print("wrote", names)


if __name__ == "__main__":
    main()
