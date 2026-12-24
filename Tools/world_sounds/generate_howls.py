"""Long howls for the howl rest clip (Mark 2026-12-24: "We need a howl for the wolf / A howl animation for the coyote").

Played by AnimalBrain when a restBehaviors row starts the "howl" clip (VoiceHowl -> sounds/animals/<species>_howl.sound).
Synthesised with the voice helpers of generate_world_sounds.py (placeholders like the rest of the animal voices; swap
the WAVs for recordings later and keep the event names). Writes only the howl files, so the other takes stay as they are.

  python3 Tools/world_sounds/generate_howls.py
"""
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import generate_world_sounds as g  # noqa: E402


def wolf_howl(rng):
    """One long howl: slides up into a held note that wavers, a small break up, then sinks away (~5 s)."""
    base = rng.uniform(330, 370)
    dur = rng.uniform(4.6, 5.4)
    curve = [(0, base * 0.8), (0.12, base * 1.30), (0.45, base * 1.28), (0.55, base * 1.42), (0.75, base * 1.30), (1, base * 0.70)]
    main = g.v(rng, dur, curve, [(600, 220, 1.0), (1150, 260, 0.35), (2300, 400, 0.08)], tilt=1.7, breath=0.05,
                vib=(5.0, 0.014), attack=0.35, release=1.1)
    return g.seq(main, g.silence(0.4))


def coyote_howl(rng):
    """Yips that run into a wavering, higher howl and a falling yodel at the end (~3.5 s)."""
    yips = [x for _ in range(3) for x in (g.canine_yip(rng, rng.uniform(0.95, 1.2)), g.silence(rng.uniform(0.05, 0.1)))]
    base = rng.uniform(560, 620)
    howl = g.v(rng, 2.2, [(0, base * 0.9), (0.2, base * 1.3), (0.5, base * 1.15), (0.65, base * 1.35), (1, base * 0.6)],
                [(900, 260, 1.0), (1800, 350, 0.35)], tilt=1.4, breath=0.06, vib=(7.0, 0.03), attack=0.15, release=0.5)
    return g.seq(*yips, howl, g.silence(0.3))


def main():
    rng = np.random.default_rng(20261224)
    out = os.path.join(g.ROOT, "animals")
    for species, gen, db in (("wolf", wolf_howl, 88), ("coyote", coyote_howl, 80)):
        names = []
        for i in (1, 2):
            name = f"{species}_howl_{i:02d}"
            g.write_wav(os.path.join(out, name + ".wav"), gen(rng))
            names.append(f"sounds/animals/{name}.vsnd")
        g.write_event(os.path.join(out, f"{species}_howl.sound"), names, db, volume=0.9, pitch=(0.96, 1.04))
    print("wrote wolf and coyote howls")


if __name__ == "__main__":
    main()
