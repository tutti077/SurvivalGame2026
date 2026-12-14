"""The snare sound: what a foot trap, a bear trap and a bola make when they catch someone (Mark 2026-11-30: "add bola
triggered noise, foottrap and beartrap triggered noises can share that as well").

One event, played by the status system when the `snared` status starts on a victim (status_effects.json `applySound`,
StatusEffects.HostApply), and by BearTrap when its jaws spring shut on nothing (a disarm). So it has to read as "caught"
for steel jaws and a corded bola alike: a hard spring-steel SNAP (a broadband crack through a few short, inharmonic
metal modes at 2-6 kHz, ringing under 0.15 s), a cord / chain rattle cinching tight right behind it (a burst of short
high-passed noise ticks over ~80 ms) and a low thud of the weight landing. Three variants so repeats do not sound
canned; the event adds a little random pitch on top.

Everything is synthesised, so the sound is ours and re-tunable here. Writes 44.1 kHz 16-bit mono WAVs and
Assets/sounds/traps/snare.sound, plus an audition WAV of the variants in a row when --audition PATH is given.

    python Tools/trap_sounds/generate_snare_sound.py [--audition <path.wav>]
"""
import argparse
import json
import os

import numpy as np
from scipy.io import wavfile
from scipy.signal import butter, sosfilt

SR = 44100
ROOT = os.path.normpath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUT = os.path.join(ROOT, "Assets", "sounds", "traps")


def t_axis(seconds):
    return np.arange(int(SR * seconds)) / SR


def band(x, lo, hi, order=4):
    sos = butter(order, [lo, hi], btype="band", fs=SR, output="sos")
    return sosfilt(sos, x)


def highpass(x, cutoff, order=4):
    sos = butter(order, cutoff, btype="high", fs=SR, output="sos")
    return sosfilt(sos, x)


def lowpass(x, cutoff, order=4):
    sos = butter(order, cutoff, btype="low", fs=SR, output="sos")
    return sosfilt(sos, x)


def snap(rng, n, variant):
    """Spring steel snapping shut: a crack plus a handful of inharmonic metal modes that die fast."""
    t = np.arange(n) / SR
    crack = highpass(rng.standard_normal(n), 1800) * np.exp(-t / 0.004)
    modes = np.zeros(n)
    base = [2150.0, 2900.0, 3720.0][variant]
    for k, ratio in enumerate([1.0, 1.47, 2.09, 2.78]):
        f = base * ratio * rng.uniform(0.97, 1.03)
        decay = rng.uniform(0.035, 0.09) / (1 + 0.4 * k)
        modes += np.sin(2 * np.pi * f * t + rng.uniform(0, 2 * np.pi)) * np.exp(-t / decay) * (0.9 ** k)
    return crack * 1.0 + modes * 0.35


def rattle(rng, n, start_s, variant):
    """The cord / chain cinching tight: a short run of high-passed noise ticks, closer together as it pulls in."""
    x = np.zeros(n)
    count = [7, 9, 6][variant]
    at = start_s
    for i in range(count):
        tick_len = int(SR * rng.uniform(0.003, 0.007))
        i0 = int(SR * at)
        if i0 + tick_len >= n:
            break
        env = np.exp(-np.arange(tick_len) / (tick_len * 0.25))
        x[i0:i0 + tick_len] += rng.standard_normal(tick_len) * env * rng.uniform(0.3, 0.6) * (1 - i / (count + 2))
        at += rng.uniform(0.006, 0.016)
    return band(x, 2500, 9000, order=2)


def thud(n, start_s):
    """The weight / jaws settling: a low, quick body knock."""
    t = np.arange(n) / SR
    i0 = int(SR * start_s)
    y = np.zeros(n)
    tt = t[: n - i0]
    y[i0:] = np.sin(2 * np.pi * 130 * tt * (1 - 0.25 * tt / 0.08)) * np.exp(-tt / 0.03)
    return lowpass(y, 600, order=2)


def snare(variant):
    rng = np.random.default_rng(2026113000 + variant)
    n = int(SR * 0.38)
    x = snap(rng, n, variant)
    x += rattle(rng, n, 0.018 + 0.006 * variant, variant) * 0.8
    x += thud(n, 0.012) * 0.55
    return x


def finish(x, peak, fade_ms=30):
    fade = int(SR * fade_ms / 1000)
    x = x.copy()
    x[-fade:] *= np.linspace(1, 0, fade)
    x[: int(SR * 0.0005)] *= np.linspace(0, 1, int(SR * 0.0005))
    return x / max(1e-9, np.max(np.abs(x))) * peak


def write_wav(name, x):
    wavfile.write(os.path.join(OUT, name + ".wav"), SR, (np.clip(x, -1, 1) * 32767).astype(np.int16))


def write_event(name, sounds, pitch, volume=(1.0, 1.0)):
    evt = {
        "UI": False,
        "Volume": f"{volume[0]:.2f},{volume[1]:.2f},0",
        "Pitch": f"{pitch[0]:.2f},{pitch[1]:.2f},0",
        "Decibels": 72,
        "SelectionMode": "Random",
        "Sounds": [f"sounds/traps/{s}.vsnd" for s in sounds],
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
    with open(os.path.join(OUT, name + ".sound"), "w", encoding="utf-8", newline="\n") as f:
        json.dump(evt, f, indent=2)
        f.write("\n")


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--audition", help="also write every variant in a row to this WAV")
    args = ap.parse_args()
    os.makedirs(OUT, exist_ok=True)

    items = [(f"snare_{i + 1:02d}", finish(snare(i), 0.89)) for i in range(3)]
    for name, x in items:
        write_wav(name, x)
    write_event("snare", [n for n, _ in items], (0.95, 1.05))
    print("snare", [n for n, _ in items])

    if args.audition:
        gap = np.zeros(int(SR * 0.5))
        parts = []
        for _, x in items:
            parts += [x, gap]
        wavfile.write(args.audition, SR, (np.clip(np.concatenate(parts), -1, 1) * 32767).astype(np.int16))
        print("audition", args.audition)


if __name__ == "__main__":
    main()
