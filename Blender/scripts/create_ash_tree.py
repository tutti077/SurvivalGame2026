"""Ash trees for Clover Hills (European ash, Fraxinus excelsior) - environment_ash1..4_v<VERSION>.

Mark 2026-12-17 (Game doc, Prompts): "Can you add an ash tree model to clover hills and make it be in place of 3% of
the trees? I was hoping theyd be a bit taller than the elm trees." Mark 2026-12-18 picked "Real ash look": pale grey
bark, feathery leaves, a tall open crown about 25 % taller than the elm, and the elm's wood when chopped.

Run headless (on the PC, like the elm):
    blender -b --python "Blender/scripts/create_ash_tree.py"            # build + save + export
    blender -b --python "Blender/scripts/create_ash_tree.py" -- render  # also write preview PNGs
then re-bake the far cards (they now include the ash):
    blender -b --python "Blender/scripts/create_elm_far_views.py"
    python Blender/scripts/create_far_card_atlas.py

Everything but the look comes from create_elm_tree.py (skeleton, space colonisation, wood mesh, bark UVs, branch
cards, LODs, far vmdl, stump / log felling pieces, prefabs): this script points that module at its own folder, names
and VERSION, swaps in ash profiles, its own bark texture (straight ridges) and ash leaves on the elm's card kit, and runs the elm main(). The elm files
are never touched (own folder, own remove_old_versions).

Real ash (Forestry Commission / Woodland Trust / RHS): grows 25-35 m, a long straight clear bole and a tall, open,
domed crown narrower than an elm's; limbs ascend and their tips curve upward. Bark pale grey, smooth when young, on
older trees a net of narrow interlacing ridges in long diamonds. Leaves pinnate, 20-35 cm, 9-13 leaflets in opposite
pairs, clustered toward the shoot tips, so the crown is light and lets sky through. Elms here are ~21-25 m; the ash
profiles below aim at ~27-31 m (the build prints each tree's height).

Files (models and materials together, as the elm):
    Assets/models/environment/cloverHills/trees/ash/environment_ash<N>_v<V>{.fbx,.vmdl,_far.vmdl,_lod*.vmdl}
    Assets/models/environment/cloverHills/trees/ash/environment_ash<N>_stump_v<V>, environment_ash_log_v<V>, _loghalf_v<V>
    Assets/models/environment/cloverHills/trees/ash/ash_{bark,leaves,endgrain}_v<V>*
    Assets/prefabs/environment/cloverHills/trees/ash/*.prefab
Chopping: the elm's felling (elm_felling.py: tree HP, stump, falling log, halves) and the same wood item, since the
prefabs' ChopableTree keeps its default WoodResourceId (resource_woodBasic) as the elm does.
"""
import colorsys
import glob
import math
import os
import random
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import numpy as np
import create_elm_tree as elm   # guarded main(): importing builds nothing

VERSION = 2
SPECIES_DIR = os.path.join("cloverHills", "trees", "ash")
MODEL_DIR = os.path.join(elm.ROOT, "Assets", "models", "environment", SPECIES_DIR)
ASSET_DIR = "models/environment/cloverHills/trees/ash"
PREFAB_DIR = os.path.join(elm.ROOT, "Assets", "prefabs", "environment", SPECIES_DIR)
PREFAB_REL = "prefabs/environment/cloverHills/trees/ash"
BLEND_OUT = os.path.join(elm.ROOT, "Blender", "blenderprojects", f"environment_ash_v{VERSION}.blend")
PREVIEW_DIR = os.path.join(elm.ROOT, "Blender", "blenderprojects", "ash_preview")
ELM_ASSET_PREFIX = "models/environment/cloverHills/trees/elm/"
ASH_ASSET_PREFIX = ASSET_DIR + "/"
WIND_HEIGHT_M = "29.000"     # the elm's vmats say 25 m; the ash is taller, so its top sways a little further


# ---------------------------------------------------------------------------- crown profiles

def ash(s, limbs_from=7.5):
	"""Open-grown ash with a central trunk running ~75 % of the way up: a clear bole to limbs_from m, then
	ascending side limbs in a spiral (38 deg off vertical low down, 16 near the top), their tips turned up
	(negative droop). Crown ~17 m across, top ~29 m at s = 1 (elm central(1.0): ~23 m)."""
	R = 8.6 * s
	return dict(
		form="central",
		base_r=0.66 * s, trunk_r=0.66 * s, top_r=0.26 * s, split_h=limbs_from * s,
		trunk_h=22.0 * s,
		flare_h=1.8 * s, flare=0.45,          # ash has a modest root flare, not the elm's buttresses
		limb_tilt=(38, 16), limb_len=(0.8 * R, 0.4 * R), lead_segs=6,
		zc=19.5 * s, R=R, H=9.5 * s, E=2.0,
		floret=(0.24, 0.36),
		attractors=int(15 * R * R), step=0.7, influence=0.42 * R, kill=1.5,
		droop=-0.06, wood_tris=4000,
	)


def ash_fork(s, split=8.0):
	"""Older ash whose trunk forks high (split m) into a few steep leaders that keep climbing into a tall dome,
	tips turned up. Crown ~18 m across, top ~29 m at s = 1 (elm(1.0): ~22 m)."""
	R = 9.0 * s
	return dict(
		base_r=0.70 * s, trunk_r=0.70 * s, top_r=0.72 * s, split_h=split * s,
		flare_h=1.8 * s, flare=0.45,
		lead_tilt=(14, 30), central_tilt=(3, 9), lead_len=8.5 * s, lead_segs=6,
		zc=20.0 * s, R=R, H=9.0 * s, E=2.2,
		floret=(0.26, 0.38),
		attractors=int(15 * R * R), step=0.7, influence=0.42 * R, kill=1.5,
		droop=-0.05, wood_tris=4000,
	)


VARIANTS = [
	(f"environment_ash1_v{VERSION}", 101, ash(1.0), 9),                  # ~29 m, central trunk, 9 limbs
	(f"environment_ash2_v{VERSION}", 131, ash(0.93, limbs_from=6.0), 8),  # ~27 m, younger and narrower
	(f"environment_ash3_v{VERSION}", 151, ash_fork(1.0), 4),             # ~29 m, forks at 8 m into 4 leaders
	(f"environment_ash4_v{VERSION}", 173, ash_fork(1.06, split=6.5), 5),  # ~31 m, forks at 7 m into 5 leaders
]


# ---------------------------------------------------------------------------- bark: warm grey, straight ridges

# v2 (Mark 2026-12-30/31): the v1 bark was the elm's crossing crack net in a pale grey that read near white; he kept a
# warm medium grey ("color seemed good") but wanted the zig-zags gone so the ash reads apart from the elm, and picked
# "straight ridges" of three patterns ("Do number 2, it looks awesome"). 7-step ramp, furrow bottoms .. ridge crests.
ASH_BARK_RAMP = [(44, 43, 38), (60, 60, 53), (78, 76, 69), (94, 91, 83), (107, 105, 96), (120, 117, 107),
				 (132, 129, 120)]
ASH_BARK = dict(
	BARK_RAMP=ASH_BARK_RAMP,
	STEM_RGB=ASH_BARK_RAMP[2],
)
ASH_FURROW_GAP = (7, 16)      # px between furrows on the 256 px / 3.2 m tile: ridges 9-20 cm wide
ASH_FURROW_W = (1.0, 2.4)     # furrow half width, px
ASH_CROSS_CRACKS = 30         # short slanted cracks across a ridge, per tile


def make_ash_bark_texture():
	"""Ash bark: raised vertical ridges of varied width between straight furrows, no lean and no crossing net (the
	elm's pattern). Each furrow wobbles gently (tile-periodic), runs deep for long stretches and shallow where two
	ridges run together, each ridge carries its own tone, and a few short slanted cracks cross a ridge. The edge right
	of a furrow is lit and the left shaded, like the elm's plate lips. Returns (rgba, height) as elm.make_bark_texture
	does, so the normal and roughness maps come from the same height field."""
	T = elm.BARK_TEX
	rng = random.Random(31)
	X, Y = np.meshgrid(np.arange(T) + 0.5, np.arange(T) + 0.5)
	x, y = X / T, Y / T
	h = 0.72 + 0.05 * elm.tile_noise(x * 8, y, rng, 12, 30)
	depth = np.zeros((T, T))
	cols, c = [], 0.0
	while True:
		c += rng.uniform(*ASH_FURROW_GAP)
		if c > T - 5:
			break
		cols.append(c)
	ridge_tone = np.zeros((T, T))
	for i, c in enumerate(cols):
		k = rng.randint(1, 2)
		ph = rng.uniform(0, 6.28)
		cx = c + rng.uniform(1.0, 2.5) * np.sin(2 * math.pi * k * Y[:, 0] / T + ph)
		d = np.abs((X - cx[:, None] + T / 2) % T - T / 2)
		s = np.clip(0.55 + 0.45 * elm.tile_noise(np.zeros(T), np.arange(T) / T, rng, 5, 4), 0.15, 1.0)
		w = rng.uniform(*ASH_FURROW_W)
		depth = np.maximum(depth, np.clip(1 - d / (w + 0.6), 0, 1) * s[:, None])
		nxt = cols[(i + 1) % len(cols)] + (T if i == len(cols) - 1 else 0)
		ridge_tone[:, np.arange(int(c), int(nxt)) % T] = rng.uniform(-0.06, 0.06)
	for _ in range(ASH_CROSS_CRACKS):
		a = cols[rng.randrange(len(cols))]
		yy = rng.randrange(T)
		for k in range(rng.randint(4, 9)):
			r_, c_ = (yy + k // 3) % T, int(a + k) % T
			depth[r_, c_] = max(depth[r_, c_], 0.5)
	h = h + 1.6 * ridge_tone - 1.0 * depth
	lit = np.clip(np.roll(depth, 1, 1) - depth, 0, 1)
	shade = np.clip(np.roll(depth, -1, 1) - depth, 0, 1)
	h = h + 0.2 * lit - 0.1 * shade
	h = (h - h.min()) / (h.max() - h.min() + 1e-6)
	idx = np.clip(np.round(0.5 + h * 5.5), 0, 6).astype(int)
	rgb = np.array(ASH_BARK_RAMP, float)[idx]
	print(f"ash bark: {len(cols)} furrows per tile")
	return np.dstack([rgb, np.full((T, T), 255)]).astype(np.uint8), h


# ---------------------------------------------------------------------------- leaves: the elm's painted card kit, ash leaflets

# v2 (Mark 2026-12-29 playtest notes: "The ash trees look really bad, like theyre trees stacked on top of each other"):
# v1 drew its own single card, a stem with opposite side shoots narrowing to the top, on ~50 large cards: every card
# read as a little tree of its own. The ash now paints the elm's v79 card kit (spray, inner, round clump, tuft) and
# is sculpted the same way (~100 cards and limb sprays per tree); only the leaves differ: narrow, even leaflets in
# opposite pairs, a little smaller than the elm's leaves, in the elm's paint turned toward yellow.

def _toward_yellow(rgb, hue_deg=20.0, light=0.02, sat=0.06):
	"""The elm's leaf colour turned hue_deg toward yellow, a touch lighter and fuller (Mark 2026-12-20: "I kinda want
	it to blend in, just barely be a bit different"; ~11 deg off the elm did not read as different, 20 did)."""
	h, l, s = colorsys.rgb_to_hls(*(c / 255 for c in rgb))
	h = (h - hue_deg / 360) % 1.0
	r, g, b = colorsys.hls_to_rgb(h, min(1.0, l + light), min(1.0, s + sat))
	return tuple(int(round(c * 255)) for c in (r, g, b))


ASH_LEAVES = dict(
	LEAF_PAINT=[_toward_yellow(c) for c in elm.LEAF_PAINT],
	LEAF_SIZE=(0.030, 0.040),   # leaflets a little shorter than the elm's leaves (0.038-0.050)
	LEAF_SPACING=0.014,         # one pair per node, so the nodes sit further apart than the elm's alternate leaves
	LEAF_HALF_W=0.15,           # narrow, lance-shaped leaflets (elm 0.24)
	LEAF_LOPSIDE=1.0,           # even base (the elm's is lopsided)
	LEAF_PAIRS=True,            # opposite pairs along the rachis
)


# ---------------------------------------------------------------------------- pointing the elm pipeline at the ash

def _ash_paths(text):
	"""The elm's vmdl / vmat writers hard-code the elm folder; every ash file lives in the ash folder."""
	return text.replace(ELM_ASSET_PREFIX, ASH_ASSET_PREFIX)


def remove_old_versions():
	"""Delete every ash model / material / prefab / preview file not of this VERSION (never an elm file)."""
	tag = f"_v{VERSION}"
	old = [f for f in glob.glob(os.path.join(MODEL_DIR, "environment_ash*")) + glob.glob(os.path.join(MODEL_DIR, "ash_*"))
		   if tag not in os.path.basename(f)]
	old += [f for f in glob.glob(os.path.join(os.path.dirname(BLEND_OUT), "environment_ash*.blend*"))
			if tag not in os.path.basename(f)]
	old += [f for f in glob.glob(os.path.join(PREVIEW_DIR, "*.png")) if tag not in os.path.basename(f)]
	old += [f for f in glob.glob(os.path.join(PREFAB_DIR, "environment_ash*")) if tag not in os.path.basename(f)]
	locked = []
	for f in old:
		try:
			os.remove(f)
		except PermissionError:
			locked.append(f)
	print(f"removed {len(old) - len(locked)} files from older ash versions"
		  + (f"; LOCKED (editor open), delete later: {[os.path.basename(f) for f in locked]}" if locked else ""))


def render_pieces(pieces, log, half):
	"""The elm's felling-piece render looks for elm2's stump by name; the ash pieces share the elm's felling, so the
	ash renders only its trees."""
	print("ash: felling pieces not rendered (same pieces as the elm)")


def configure():
	os.makedirs(MODEL_DIR, exist_ok=True)
	os.makedirs(PREFAB_DIR, exist_ok=True)
	os.makedirs(PREVIEW_DIR, exist_ok=True)
	elm.VERSION = VERSION
	elm.MODEL_DIR = MODEL_DIR
	elm.MAT_DIR = MODEL_DIR
	elm.OLD_DIRS = []
	elm.ASSET_DIR = ASSET_DIR
	elm.PREFAB_DIR = PREFAB_DIR
	elm.PREFAB_REL = PREFAB_REL
	elm.BLEND_OUT = BLEND_OUT
	elm.PREVIEW_DIR = PREVIEW_DIR
	elm.BARK = f"ash_bark_v{VERSION}"
	elm.GRAIN = f"ash_endgrain_v{VERSION}"
	elm.LEAVES = f"ash_leaves_v{VERSION}"
	elm.LOG = f"environment_ash_log_v{VERSION}"
	elm.HALF = f"environment_ash_loghalf_v{VERSION}"
	elm.VARIANTS = VARIANTS
	for k, v in {**ASH_BARK, **ASH_LEAVES}.items():
		setattr(elm, k, v)
	elm.make_bark_texture = make_ash_bark_texture
	elm.remove_old_versions = remove_old_versions
	elm.render_pieces = render_pieces
	# the elm's material and model text, pointed at the ash folder (and the ash's taller wind height)
	wind = '	WindTreeHeightMeters "25.000"'
	ash_wind = f'	WindTreeHeightMeters "{WIND_HEIGHT_M}"'
	elm.VMAT_BARK = _ash_paths(elm.VMAT_BARK)
	elm.VMAT_BARK_NORMAL = _ash_paths(elm.VMAT_BARK_NORMAL)
	elm.VMAT_BARK_WIND = _ash_paths(elm.VMAT_BARK_WIND).replace(wind, ash_wind)
	elm.VMAT_LEAVES = _ash_paths(elm.VMAT_LEAVES).replace(wind, ash_wind)
	vmdl, far = elm.vmdl_text, elm.far_vmdl_text
	elm.vmdl_text = lambda *a, **k: _ash_paths(vmdl(*a, **k))
	elm.far_vmdl_text = lambda *a, **k: _ash_paths(far(*a, **k))


if __name__ == "__main__":
	configure()
	elm.main()
