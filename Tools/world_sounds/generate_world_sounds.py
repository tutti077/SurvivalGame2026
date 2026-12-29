"""Placeholder world sounds (Mark 2026-12-17, Playtest notes "sounds"): footsteps, the leaves loop (the wind loop was removed 2026-12-27), and a
voice set for every animal species. Synthesised with numpy only, like Tools/grapple_sounds, so
they can be swapped for recorded sounds later without touching code (the .sound events keep their names).

Writes 22050 Hz mono 16-bit WAVs and .sound events:
  Assets/sounds/footsteps/footstep_{dirt,stone,water}.sound   (4 takes each; wood is Mark's recording, Tools/sound_import)
  Assets/sounds/ambient/leaves_loop.wav                             (seamless loop, played by WorldAmbienceSystem)
  Assets/sounds/animals/<species>_{call,alarm,hurt}.sound           (2 takes each; stingray and largemouth are silent)

Run from the repo root:  python3 Tools/world_sounds/generate_world_sounds.py   (--leaves: only the leaves loop)
"""
import json
import os
import sys
import wave

import numpy as np

SR = 22050
ROOT = os.path.join(os.path.dirname(__file__), "..", "..", "Assets", "sounds")


# ---------------------------------------------------------------- helpers

def secs(n_or_s):
    return int(SR * n_or_s)


def write_wav(path, data, peak=0.85):
    data = np.asarray(data, dtype=np.float64)
    m = np.max(np.abs(data)) + 1e-9
    data = data / m * peak
    pcm = np.clip(data * 32767, -32768, 32767).astype(np.int16)
    with wave.open(path, "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(SR)
        w.writeframes(pcm.tobytes())


def write_event(path, sounds, decibels, volume=0.85, pitch=(0.94, 1.06)):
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
    with open(path, "w") as f:
        json.dump(event, f, indent=2)


def spectral(x, shape):
    """Filters x by a magnitude curve shape(freqs_hz) through the FFT (circular, so a periodic input stays periodic)."""
    spec = np.fft.rfft(x)
    f = np.fft.rfftfreq(len(x), 1 / SR)
    return np.fft.irfft(spec * shape(f), n=len(x))


def band(lo, hi, soft=0.25):
    def shape(f):
        lo_g = 1 / (1 + (lo / np.maximum(f, 1)) ** (4 / soft))
        hi_g = 1 / (1 + (f / hi) ** (4 / soft))
        return lo_g * hi_g
    return shape


def formants(peaks, base=0.08):
    """peaks: [(freq, bandwidth, gain)] → a smooth spectral envelope."""
    def shape(f):
        out = np.full_like(f, base)
        for fc, bw, g in peaks:
            out += g * np.exp(-0.5 * ((f - fc) / bw) ** 2)
        return out
    return shape


def noise(rng, n):
    return rng.standard_normal(n)


def track(n, points):
    """Piecewise-linear curve through (fraction 0-1, value) points, n samples long."""
    xs = np.linspace(0, 1, n)
    px, py = zip(*points)
    return np.interp(xs, px, py)


def harmonic(f0, tilt=1.0, max_h=60):
    phase = 2 * np.pi * np.cumsum(f0) / SR
    out = np.zeros_like(f0)
    for k in range(1, max_h + 1):
        amp = 1 / k ** tilt
        alive = (k * f0) < SR * 0.45
        out += np.where(alive, amp * np.sin(k * phase), 0.0)
    return out


def adsr(n, attack=0.01, release=0.08, curve=1.0):
    t = np.arange(n) / SR
    dur = n / SR
    a = np.clip(t / max(attack, 1e-4), 0, 1)
    r = np.clip((dur - t) / max(release, 1e-4), 0, 1)
    return (a * r) ** curve


def decay(n, tau):
    return np.exp(-np.arange(n) / SR / tau)


def smooth_jitter(rng, n, amount, width=600):
    j = np.convolve(rng.standard_normal(n), np.ones(width) / width, mode="same")
    j /= np.max(np.abs(j)) + 1e-9
    return 1 + amount * j


def voice(rng, dur, f0_points, peaks, tilt=1.0, breath=0.05, rough=0.0, rough_hz=30, vib=(0, 0), attack=0.02,
          release=0.1, jitter=0.01):
    n = secs(dur)
    f0 = track(n, f0_points) * smooth_jitter(rng, n, jitter)
    if vib[0]:
        f0 *= 1 + vib[1] * np.sin(2 * np.pi * vib[0] * np.arange(n) / SR)
    src = harmonic(f0, tilt)
    src = src / (np.max(np.abs(src)) + 1e-9)
    src += breath * noise(rng, n)
    if rough:
        src *= 1 + rough * np.sin(2 * np.pi * rough_hz * np.arange(n) / SR + rng.uniform(0, 6))
    out = spectral(src, formants(peaks))
    return out * adsr(n, attack, release)


def hiss(rng, dur, lo, hi, attack=0.03, release=0.2, flutter=0.0, flutter_hz=12):
    n = secs(dur)
    x = spectral(noise(rng, n), band(lo, hi))
    if flutter:
        x *= 1 + flutter * np.sin(2 * np.pi * flutter_hz * np.arange(n) / SR)
    return x * adsr(n, attack, release)


def silence(dur):
    return np.zeros(secs(dur))


def seq(*parts):
    return np.concatenate(parts)


def mix(*parts):
    n = max(len(p) for p in parts)
    out = np.zeros(n)
    for p in parts:
        out[:len(p)] += p
    return out


def norm(x):
    return x / (np.max(np.abs(x)) + 1e-9)


def click(rng, ring_hz, tau, dur=0.05, amp=1.0):
    n = secs(dur)
    burst = noise(rng, n) * decay(n, 0.0015)
    ring = np.sin(2 * np.pi * ring_hz * np.arange(n) / SR) * decay(n, tau)
    return amp * norm(burst * 0.6 + ring)


# ---------------------------------------------------------------- footsteps

def step_dirt(rng):
    n = secs(0.22)
    thump = spectral(noise(rng, n), band(60, 500)) * decay(n, 0.025)
    crunch = spectral(noise(rng, n), band(1800, 6500))
    grains = (rng.random(n) < 0.006).astype(float)
    grains = np.convolve(grains, np.exp(-np.arange(120) / 25), mode="same")
    crunch *= grains * decay(n, 0.06)
    return norm(norm(thump) + 0.45 * norm(crunch)) * adsr(n, 0.002, 0.05)


def step_stone(rng):
    n = secs(0.2)
    c = mix(click(rng, rng.uniform(1100, 1300), 0.03, 0.2), 0.5 * click(rng, rng.uniform(2500, 2900), 0.015, 0.2))
    scrape = spectral(noise(rng, n), band(2500, 8000)) * decay(n, 0.04) * 0.25
    body = spectral(noise(rng, n), band(80, 400)) * decay(n, 0.015) * 0.6
    return norm(c[:n] + norm(scrape) * 0.3 + norm(body) * 0.5) * adsr(n, 0.001, 0.04)


def step_water(rng):
    n = secs(0.35)
    t = np.arange(n) / SR
    splash = spectral(noise(rng, n), band(400, 4500)) * np.minimum(1, t / 0.012) * decay(n, 0.09)
    out = norm(splash)
    for _ in range(rng.integers(3, 6)):
        start = rng.uniform(0.02, 0.2)
        m = secs(0.04)
        fb = rng.uniform(600, 1500)
        chirp = np.sin(2 * np.pi * np.cumsum(np.linspace(fb, fb * 1.6, m)) / SR) * decay(m, 0.012)
        i = secs(start)
        out[i:i + m] += 0.35 * chirp[:len(out[i:i + m])]
    return norm(out) * adsr(n, 0.003, 0.1)


# ---------------------------------------------------------------- ambient loops

def periodic_noise(rng, n, shape):
    """Noise whose spectrum is `shape`, built in the frequency domain so the end flows into the start."""
    f = np.fft.rfftfreq(n, 1 / SR)
    mag = shape(f)
    phase = rng.uniform(0, 2 * np.pi, len(f))
    return np.fft.irfft(mag * np.exp(1j * phase), n=n)


def periodic_lfo(rng, n, harmonics, floor):
    """A slow wobble 0-1 that repeats exactly over the loop (whole cycles only)."""
    t = np.arange(n) / n
    out = np.zeros(n)
    for k in range(1, harmonics + 1):
        out += rng.uniform(0.3, 1.0) / k * np.sin(2 * np.pi * k * t + rng.uniform(0, 2 * np.pi))
    out = (out - out.min()) / (out.max() - out.min() + 1e-9)
    return floor + (1 - floor) * out


def leaves_loop(rng, dur=20.0):
    """Wind in leaves: a soft, dark "shhh" that swells with slow gusts and flutters a little, and no crackle (Mark 2026-12-29,
    Playtest notes: the old loop "sounds like ass ... too plastic bag soundy" - its 3-10 kHz crackle bursts were the crinkle).
    Everything is periodic over the loop, so it repeats seamlessly; 20 s so the gusts do not read as a pattern."""
    n = secs(dur)
    f = np.fft.rfftfreq(n, 1 / SR)

    def tilt(lo, hi, soft):
        b = band(lo, hi, soft)
        return lambda freqs: b(freqs) / np.sqrt(np.maximum(freqs, 60) / 400)   # pink-ish: darker than white noise

    low = norm(periodic_noise(rng, n, tilt(300, 3000, 0.8)))      # the body of the rustle
    high = norm(periodic_noise(rng, n, tilt(1500, 6000, 0.8)))    # the leaf edge, only with the gusts
    gust = periodic_lfo(rng, n, 7, 0.2) ** 1.6                      # slow swells, quiet between them
    # leaf flutter: a smooth 3-12 Hz wobble on the high band (soft envelopes, no attack transients)
    flutter = np.abs(periodic_noise(rng, n, band(3, 12, 0.6)))
    flutter = 0.55 + 0.45 * norm(flutter) ** 1.5
    out = low * (0.35 + 0.65 * gust) + 0.7 * high * gust * flutter
    return norm(out)


# ---------------------------------------------------------------- animals

def v(rng, *a, **k):
    return voice(rng, *a, **k)


def canine_yip(rng, p=1.0):
    return v(rng, rng.uniform(0.1, 0.16), [(0, 800 * p), (0.3, 1300 * p), (1, 700 * p)],
             [(1000, 300, 1.0), (2300, 400, 0.6)], tilt=1.1, breath=0.08, release=0.05, attack=0.008)


def canine_snarl(rng, f0=110, dur=0.8):
    body = v(rng, dur, [(0, f0), (0.5, f0 * 1.15), (1, f0 * 0.9)], [(500, 200, 1.0), (1300, 300, 0.7), (2600, 400, 0.3)],
             tilt=0.7, breath=0.5, rough=0.8, rough_hz=rng.uniform(22, 32), attack=0.05, release=0.2)
    return body


def canine_yelp(rng, p=1.0):
    return v(rng, rng.uniform(0.28, 0.38), [(0, 1300 * p), (0.2, 1500 * p), (1, 650 * p)],
             [(1100, 300, 1.0), (2600, 500, 0.5)], tilt=1.0, breath=0.1, rough=0.2, attack=0.005, release=0.12)


def howl(rng, dur=2.4, base=380):
    return v(rng, dur, [(0, base * 0.85), (0.25, base * 1.35), (0.7, base * 1.2), (1, base * 0.75)],
             [(650, 200, 1.0), (1200, 250, 0.35)], tilt=1.6, breath=0.04, vib=(5.5, 0.012), attack=0.25, release=0.6)


def bleat(rng, f0=480, dur=0.5, harsh=0.0):
    return v(rng, dur, [(0, f0 * 1.1), (0.3, f0), (1, f0 * 0.85)], [(800, 250, 1.0), (1700, 350, 0.6), (2700, 400, 0.2)],
             tilt=1.0, breath=0.15 + harsh, rough=harsh, vib=(9, 0.03), attack=0.03, release=0.15)


def snort(rng):
    return hiss(rng, 0.35, 300, 2500, attack=0.01, release=0.25, flutter=0.5, flutter_hz=40)


def thump(rng):
    n = secs(0.15)
    t = np.arange(n) / SR
    return norm(np.sin(2 * np.pi * np.cumsum(np.linspace(120, 55, n)) / SR) * decay(n, 0.04)
                + 0.3 * spectral(noise(rng, n), band(80, 600)) * decay(n, 0.01))


def squeal(rng, f0=1800, dur=0.5):
    return v(rng, dur, [(0, f0), (0.3, f0 * 1.35), (1, f0 * 1.1)], [(2000, 500, 1.0), (3800, 600, 0.5)],
             tilt=0.8, breath=0.25, rough=0.4, rough_hz=55, attack=0.01, release=0.12)


def growl(rng, f0=80, dur=1.0, noise_amt=0.6, peaks=((350, 150, 1.0), (900, 250, 0.6), (2100, 400, 0.2))):
    return v(rng, dur, [(0, f0), (0.4, f0 * 1.2), (1, f0 * 0.85)], list(peaks), tilt=0.6, breath=noise_amt,
             rough=0.7, rough_hz=rng.uniform(18, 28), attack=0.08, release=0.25)


def roar(rng, f0=120, dur=1.2, peaks=((450, 200, 1.0), (1100, 300, 0.8), (2400, 500, 0.3))):
    return v(rng, dur, [(0, f0 * 0.8), (0.25, f0 * 1.35), (0.7, f0 * 1.1), (1, f0 * 0.7)], list(peaks), tilt=0.5,
             breath=0.7, rough=0.9, rough_hz=rng.uniform(25, 35), attack=0.06, release=0.35)


def caw(rng, f0=480, dur=0.35):
    return v(rng, dur, [(0, f0 * 1.1), (0.4, f0), (1, f0 * 0.85)], [(1100, 300, 1.0), (2000, 400, 0.8), (3200, 500, 0.3)],
             tilt=0.5, breath=0.35, rough=0.8, rough_hz=rng.uniform(60, 80), attack=0.01, release=0.08)


def jeer(rng):
    return v(rng, 0.4, [(0, 2400), (0.5, 2700), (1, 2200)], [(3000, 700, 1.0), (5000, 800, 0.4)], tilt=0.4,
             breath=0.9, rough=0.9, rough_hz=90, attack=0.01, release=0.1)


def squawk(rng, f0=900):
    return v(rng, 0.25, [(0, f0), (0.3, f0 * 1.5), (1, f0 * 0.8)], [(1400, 400, 1.0), (2800, 600, 0.6)], tilt=0.5,
             breath=0.5, rough=0.9, rough_hz=70, attack=0.005, release=0.06)


def kee(rng, f0=3000, dur=0.22):
    return v(rng, dur, [(0, f0 * 1.05), (0.3, f0 * 1.08), (1, f0 * 0.85)], [(f0, 500, 1.0)], tilt=2.0, breath=0.1,
             attack=0.01, release=0.08, jitter=0.02)


def kyow(rng, f0=1200, dur=0.45):
    return v(rng, dur, [(0, f0 * 0.9), (0.35, f0 * 1.35), (1, f0 * 0.75)], [(1500, 400, 1.0), (2900, 600, 0.5)],
             tilt=1.0, breath=0.12, rough=0.15, attack=0.02, release=0.12)


def chirp(rng, lo=3000, hi=4200, dur=0.08):
    return v(rng, dur, [(0, lo), (1, hi)], [(lo, 800, 1.0)], tilt=2.0, breath=0.05, attack=0.005, release=0.03)


def clicks(rng, count, ring=4200, gap=(0.03, 0.09)):
    parts = []
    for _ in range(count):
        parts.append(click(rng, ring * rng.uniform(0.85, 1.15), 0.006, 0.03))
        parts.append(silence(rng.uniform(*gap)))
    return seq(*parts)


def chitter(rng, count=10, f=2600):
    parts = []
    for _ in range(count):
        parts.append(v(rng, 0.035, [(0, f), (1, f * 1.2)], [(f, 600, 1.0)], tilt=0.8, breath=0.4, attack=0.003,
                       release=0.015))
        parts.append(silence(rng.uniform(0.015, 0.04)))
    return seq(*parts)


def rumble_roar(rng, dur=1.8, f0=45):
    tone = v(rng, dur, [(0, f0 * 0.8), (0.3, f0 * 1.25), (1, f0 * 0.7)], [(120, 80, 1.0), (300, 150, 0.6), (700, 250, 0.3)],
             tilt=0.4, breath=0.9, rough=0.8, rough_hz=14, attack=0.2, release=0.5)
    sand = hiss(rng, dur, 1500, 6000, attack=0.3, release=0.6) * 0.25
    return mix(norm(tone), sand)


def pick(rng, a, b):
    return a if rng.random() < 0.5 else b


# species → (decibels for call/alarm/hurt, generator of one take per kind)
def species_table():
    S = {}

    S["fox"] = (64, {
        "call": lambda r: seq(canine_yip(r, 1.1), silence(0.12), canine_yip(r, 1.0), silence(0.1), canine_yip(r, 0.95)),
        "alarm": lambda r: mix(canine_snarl(r, 180, 0.5), squeal(r, 1500, 0.35) * 0.4),
        "hurt": lambda r: canine_yelp(r, 1.1),
    })
    S["coyote"] = (75, {
        "call": lambda r: seq(*(x for _ in range(4) for x in (canine_yip(r, r.uniform(0.9, 1.2)), silence(r.uniform(0.05, 0.12))))
                              , howl(r, 1.2, 520)),
        "alarm": lambda r: seq(canine_yip(r, 0.9), silence(0.08), canine_snarl(r, 140, 0.5)),
        "hurt": lambda r: canine_yelp(r, 1.0),
    })
    S["wolf"] = (85, {
        "call": lambda r: howl(r, r.uniform(2.2, 2.8), r.uniform(360, 420)),
        "alarm": lambda r: canine_snarl(r, 95, 0.9),
        "hurt": lambda r: canine_yelp(r, 0.85),
    })
    S["whitetail"] = (66, {
        "call": lambda r: bleat(r, r.uniform(440, 520), 0.5),
        "alarm": lambda r: snort(r),
        "hurt": lambda r: bleat(r, 650, 0.6, harsh=0.4),
    })
    for name in ("jackrabbit", "snowhare"):
        S[name] = (58, {
            "call": lambda r: thump(r),
            "alarm": lambda r: seq(thump(r), silence(0.18), thump(r)),
            "hurt": lambda r: squeal(r, r.uniform(1700, 2000), 0.5),
        })
    S["lynx"] = (72, {
        "call": lambda r: v(r, 1.2, [(0, 300), (0.4, 560), (1, 340)], [(600, 200, 1.0), (1800, 400, 0.7), (2800, 500, 0.3)],
                            tilt=0.9, breath=0.15, vib=(6, 0.03), attack=0.1, release=0.3),
        "alarm": lambda r: mix(growl(r, 120, 0.8, peaks=((500, 200, 1.0), (1500, 400, 0.6))), hiss(r, 0.8, 2500, 7000) * 0.3),
        "hurt": lambda r: v(r, 0.4, [(0, 700), (0.3, 900), (1, 500)], [(800, 250, 1.0), (2200, 400, 0.6)], tilt=0.7,
                            breath=0.4, rough=0.5, attack=0.01, release=0.12),
    })
    S["blackbear"] = (80, {
        "call": lambda r: growl(r, 75, 1.0, noise_amt=0.8),
        "alarm": lambda r: roar(r, 120, 1.2),
        "hurt": lambda r: roar(r, 150, 0.6),
    })
    S["wildboar"] = (70, {
        "call": lambda r: seq(*(x for _ in range(3) for x in (growl(r, r.uniform(95, 120), 0.18, noise_amt=0.7),
                                                              silence(r.uniform(0.08, 0.15))))),
        "alarm": lambda r: squeal(r, 950, 0.6),
        "hurt": lambda r: squeal(r, 1200, 0.5),
    })
    S["badger"] = (62, {
        "call": lambda r: chitter(r, 8, 2400),
        "alarm": lambda r: growl(r, 140, 0.7, peaks=((600, 200, 1.0), (1700, 400, 0.5))),
        "hurt": lambda r: squeal(r, 1400, 0.35),
    })
    S["jay"] = (72, {
        "call": lambda r: jeer(r),
        "alarm": lambda r: seq(jeer(r), silence(0.1), jeer(r), silence(0.1), jeer(r)),
        "hurt": lambda r: squawk(r, 1600),
    })
    S["raven"] = (76, {
        "call": lambda r: seq(caw(r, 470), silence(0.25), caw(r, 450)),
        "alarm": lambda r: seq(caw(r, 520), silence(0.12), caw(r, 520), silence(0.12), caw(r, 500)),
        "hurt": lambda r: squawk(r, 700),
    })
    S["vulture"] = (64, {
        "call": lambda r: hiss(r, 1.0, 2000, 7000, attack=0.1, release=0.4, flutter=0.3, flutter_hz=8),
        "alarm": lambda r: hiss(r, 0.7, 1500, 7000, attack=0.02, release=0.3, flutter=0.6, flutter_hz=20),
        "hurt": lambda r: mix(growl(r, 90, 0.35), hiss(r, 0.35, 2000, 6000) * 0.4),
    })
    S["eagle"] = (80, {
        "call": lambda r: seq(*(x for k in range(4) for x in (kee(r, 3200 - 120 * k), silence(0.07)))),
        "alarm": lambda r: kee(r, 2800, 0.8),
        "hurt": lambda r: squawk(r, 1300),
    })
    S["seagull"] = (74, {
        "call": lambda r: kyow(r, r.uniform(1100, 1300)),
        "alarm": lambda r: seq(*(x for _ in range(5) for x in (kyow(r, 1350, 0.13), silence(0.05)))),
        "hurt": lambda r: squawk(r, 1100),
    })
    S["otter"] = (62, {
        "call": lambda r: seq(chirp(r), silence(0.09), chirp(r, 3200, 4400), silence(0.09), chirp(r)),
        "alarm": lambda r: squeal(r, 2600, 0.4),
        "hurt": lambda r: squeal(r, 2200, 0.3),
    })
    S["crab"] = (52, {
        "call": lambda r: clicks(r, 6),
        "alarm": lambda r: clicks(r, 12, gap=(0.015, 0.04)),
        "hurt": lambda r: clicks(r, 4, 3000, gap=(0.01, 0.02)),
    })
    S["iguana"] = (56, {
        "call": lambda r: hiss(r, 0.6, 1800, 7000, attack=0.05, release=0.3),
        "alarm": lambda r: hiss(r, 0.5, 1500, 8000, attack=0.01, release=0.2, flutter=0.4, flutter_hz=25),
        "hurt": lambda r: hiss(r, 0.25, 1500, 8000, attack=0.005, release=0.1),
    })
    S["giantspider"] = (70, {
        "call": lambda r: chitter(r, 12, 3200),
        "alarm": lambda r: mix(hiss(r, 0.8, 1500, 8000, attack=0.02, release=0.3), chitter(r, 10, 2800) * 0.6),
        "hurt": lambda r: squeal(r, 2400, 0.35),
    })
    S["dunewyrm"] = (90, {
        "call": lambda r: rumble_roar(r, 2.0, 40),
        "alarm": lambda r: rumble_roar(r, 1.6, 55),
        "hurt": lambda r: rumble_roar(r, 0.9, 65),
    })
    return S


def main():
    if "--leaves" in sys.argv:
        # only the leaves loop (2026-12-29 rework): the footsteps and voices keep their hand-tuned events
        out = os.path.join(ROOT, "ambient")
        os.makedirs(out, exist_ok=True)
        write_wav(os.path.join(out, "leaves_loop.wav"), leaves_loop(np.random.default_rng(20261229)), peak=0.6)
        print("wrote the leaves loop")
        return
    rng = np.random.default_rng(20261217)

    # footsteps
    out = os.path.join(ROOT, "footsteps")
    os.makedirs(out, exist_ok=True)
    for surface, fn, db in (("dirt", step_dirt, 58), ("stone", step_stone, 60), ("water", step_water, 60)):
        names = []
        for i in range(1, 5):
            name = f"{surface}_{i:02d}"
            write_wav(os.path.join(out, name + ".wav"), fn(rng), peak=0.8)
            names.append(f"sounds/footsteps/{name}.vsnd")
        write_event(os.path.join(out, f"footstep_{surface}.sound"), names, db, volume=0.3, pitch=(0.92, 1.08))

    # ambient loop (played straight from the .wav by WorldAmbienceSystem, so no .sound event)
    out = os.path.join(ROOT, "ambient")
    os.makedirs(out, exist_ok=True)
    write_wav(os.path.join(out, "leaves_loop.wav"), leaves_loop(rng), peak=0.6)

    # animals
    out = os.path.join(ROOT, "animals")
    os.makedirs(out, exist_ok=True)
    count = 0
    for species, (db, kinds) in species_table().items():
        for kind, gen in kinds.items():
            names = []
            for i in (1, 2):
                name = f"{species}_{kind}_{i:02d}"
                write_wav(os.path.join(out, name + ".wav"), gen(rng))
                names.append(f"sounds/animals/{name}.vsnd")
                count += 1
            kind_db = db if kind != "hurt" else db - 4
            write_event(os.path.join(out, f"{species}_{kind}.sound"), names, kind_db)
    print("wrote footsteps, 2 ambient loops and", count, "animal takes")


if __name__ == "__main__":
    main()
