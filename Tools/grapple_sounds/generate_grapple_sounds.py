"""Grapple sound: the "thwip" of the hook leaving the gauntlet and of the rope letting go (Mark 2026-12-01: "a 'thwip'
noise for when we use the grapple ... both start and remove ... a few variations, like 3, pick the noise randomly").

The word itself, whispered: "th - w - i - p". Whispered speech is breath (noise) shaped by the mouth's formants, the
same formant method as the hit player's "ungh" (generate_combat_sounds.py grunt):
  "th"  a soft fricative, 4-8 kHz, ~25 ms,
  "wi"  breath through three formants gliding from "w" (F1 300 / F2 700 / F3 2300 Hz) to "i" (300 / 2350 / 3100) in
        ~70 ms, under one smooth bell envelope,
  "p"   the lips close (a ~12 ms gap), then a small pop.

History (Mark 2026-12-01), do not repeat:
  - filtered noise gliding up with a sine on it: "sounds too electronic";
  - noise only (plain air; then a latch clack + rope zip + hook bite after he pointed at the Last Oasis grapple for
    the character): "sounds like static";
  - the engine's recorded swing swish: "i dont want to use the engine sounds";
  - a plucked-cord string model (Karplus-Strong, rising pitch): "sounds like a rubber band".

APPROVED (Mark 2026-12-01, on hearing the four takes below side by side: "Ok thats perfect, use those at random for
the grapple start/stop"). Keep these four as they are: same seed, same numbers.

Writes 44.1 kHz 16-bit mono WAVs (one per take) and the grapple_thwip.sound event (random take, a little random
pitch) to Assets/sounds/grapple/ (PlayerMovement.GrappleAudio.cs plays the event), plus an audition WAV with every
take twice in a row when --audition PATH is given.

    python Tools/grapple_sounds/generate_grapple_sounds.py [--audition <path.wav>]
"""
import argparse
import json
import os

import numpy as np
from scipy.io import wavfile
from scipy.signal import butter, sosfilt

SR = 44100
ROOT = os.path.normpath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT = os.path.join(ROOT, "Assets", "sounds", "grapple")

# The four approved takes. glide = seconds of the "wi", pitch = mouth size (x on every formant), pop = the "p" level,
# th = the fricative level.
TAKES = [
    dict(glide=0.070, pitch=1.00, pop=0.60, th=0.30),   # the first whisper
    dict(glide=0.049, pitch=1.00, pop=0.80, th=0.30),   # snappy
    dict(glide=0.0595, pitch=1.25, pop=0.70, th=0.40),  # bright
    dict(glide=0.056, pitch=0.90, pop=1.10, th=0.20),   # punchy
]


def norm(x):
    return x / max(1e-9, np.max(np.abs(x)))


def noise_band(rng, n, lo, hi, order=2):
    return sosfilt(butter(order, [lo, hi], btype="bandpass", fs=SR, output="sos"), rng.standard_normal(n))


def formant(src, f, bw):
    """`src` through one two-pole formant resonator whose centre `f` and bandwidth `bw` (Hz) change every sample."""
    r = np.exp(-np.pi * bw / SR)
    c1 = 2 * r * np.cos(2 * np.pi * f / SR)
    c2 = -r * r
    y = np.zeros(len(src))
    y1 = y2 = 0.0
    for k in range(len(src)):
        v = (1 - r[k]) * src[k] + c1[k] * y1 + c2[k] * y2
        y2, y1 = y1, v
        y[k] = v
    return norm(y)


def thwip(i):
    tune = TAKES[i]
    scale, glide = tune["pitch"], tune["glide"]
    rng = np.random.default_rng(31200)   # one seed for all four: the takes Mark approved were rendered this way
    th_s, gap_s, pop_s = 0.028, 0.012, 0.022
    x = np.zeros(int(SR * (th_s + glide + gap_s + pop_s)))

    # "th": a soft fricative that fades into the vowel
    m = int(SR * (th_s + 0.012))
    th = norm(noise_band(rng, m, 3800, 8500)) * np.hanning(m)
    x[:m] += tune["th"] * th

    # "wi": breath through the gliding formants
    n = int(SR * glide)
    u = np.arange(n) / n
    g = u * u * (3 - 2 * u)
    lerp = lambda a, b: (a + (b - a) * g) * scale
    breath = sosfilt(butter(1, 500, btype="highpass", fs=SR, output="sos"), rng.standard_normal(n))
    wi = (0.35 * formant(breath, lerp(300, 300), lerp(120, 120) / scale)
          + 1.00 * formant(breath, lerp(700, 2350), lerp(160, 240) / scale)
          + 0.50 * formant(breath, lerp(2300, 3100), lerp(280, 320) / scale))
    wi *= np.sin(np.pi * np.minimum(1.0, u * 1.08)) ** 0.8 * (0.5 + 0.5 * u)   # swells toward the "i", closes fast
    at = int(SR * th_s)
    x[at:at + n] += norm(wi)

    # "p": lips closed for the gap, then a small pop of released air
    m = int(SR * pop_s)
    tm = np.arange(m) / SR
    pop = norm(noise_band(rng, m, 400 * scale, 1800 * scale, order=1) * np.exp(-tm / 0.003))
    pop = pop + 0.35 * norm(noise_band(rng, m, 2500, 6000, order=1) * np.exp(-tm / 0.0012))
    at = int(SR * (th_s + glide + gap_s))
    x[at:at + m] += tune["pop"] * pop[: len(x) - at]

    x = sosfilt(butter(2, 180, btype="highpass", fs=SR, output="sos"), x)
    fade = int(SR * 0.006)
    x[-fade:] *= np.linspace(1, 0, fade)
    return norm(x) * 0.85


def write_event(names):
    evt = {
        "UI": False,
        "Volume": "0.90,1.00,0",
        "Pitch": "0.95,1.05,0",
        "Decibels": 70,
        "SelectionMode": "Random",
        "Sounds": [f"sounds/grapple/{s}.vsnd" for s in names],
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
    with open(os.path.join(OUT, "grapple_thwip.sound"), "w", encoding="utf-8", newline="\n") as f:
        json.dump(evt, f, indent=2)
        f.write("\n")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--audition", help="also write every take twice in a row to this WAV")
    args = ap.parse_args()
    os.makedirs(OUT, exist_ok=True)

    sounds = [(f"thwip_{i + 1:02d}", thwip(i)) for i in range(len(TAKES))]
    for name, x in sounds:
        wavfile.write(os.path.join(OUT, name + ".wav"), SR, (np.clip(x, -1, 1) * 32767).astype(np.int16))
        print(name, f"{len(x) / SR * 1000:.0f} ms")
    write_event([name for name, _ in sounds])

    if args.audition:
        parts = []
        for _, x in sounds:
            parts += [x, np.zeros(int(SR * 0.4)), x, np.zeros(int(SR * 1.2))]
        wavfile.write(args.audition, SR, (np.clip(np.concatenate(parts), -1, 1) * 32767).astype(np.int16))
        print("audition", args.audition)


if __name__ == "__main__":
    main()
