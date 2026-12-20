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
and VERSION, swaps in ash profiles, an ash bark texture and an ash leaf card, and runs the elm main(). The elm files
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
import glob
import math
import os
import random
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import numpy as np
import create_elm_tree as elm   # guarded main(): importing builds nothing

VERSION = 1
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


# ---------------------------------------------------------------------------- bark: pale grey, long diamonds

# 7-step ramp, cool pale greys (crack bottoms .. ridge crests); the elm's is grey-brown and darker.
ASH_BARK_RAMP = [(70, 72, 70), (96, 98, 95), (122, 124, 120), (146, 148, 143), (168, 170, 165), (186, 188, 183),
				 (204, 205, 200)]
ASH_BARK = dict(
	BARK_RAMP=ASH_BARK_RAMP,
	BARK_LINES=44,            # fissures per family per 3.2 m tile (~7 cm ridges, narrower than the elm's 9 cm plates)
	BARK_LEAN_K=10,           # steeper crossing (~13 deg off vertical each way): long, narrow diamonds
	BARK_DRIFT=0.8,           # more even spacing than the elm: ash ridges read as a regular net
	BARK_TIES=12,             # few cross-cracks; the diamonds carry the pattern
	BARK_BREAK=0.15,          # fissures run longer before a gap
	BARK_CRACK_W=((0.3, 0.6), (0.7, 1.2), (1.3, 1.9)),
	BARK_GROOVE_DEPTH=0.5,
	BARK_RIDGE_AMP=0.15,      # flatter ridges than the elm's rolling plates
	BARK_WARM=0.0,            # no warm / cool drift: ash bark is a neutral grey
	STEM_RGB=ASH_BARK_RAMP[2],
)


# ---------------------------------------------------------------------------- leaves: feathery, tufted at the tips

# The elm's ramp turned 20 deg toward yellow, a touch lighter (+0.02) and fuller (+0.06 saturation): a fresh yellow-green
# that still sits in the grove (Mark 2026-12-20: "I kinda want it to blend in, just barely be a bit different"; the
# first ash ramp was only ~11 deg off the elm and did not read as different).
ASH_LEAF_RAMP = [(37, 53, 25), (51, 72, 32), (66, 93, 41), (84, 114, 51), (106, 135, 62), (128, 155, 77), (155, 173, 99)]
ASH_LEAF_LEN = (0.016, 0.024)       # leaflet length in card units (~6-9 cm on a 9 m card at 256 px: 2-3 texels)
ASH_LEAF_BACK = (42000, 1.3, (1, 2, 2))
ASH_LEAF_FRONT = (30000, 0.85, (3, 4, 4, 5))


def make_ash_leaf_texture():
	"""Ash branch card: a short grey stem, a main shoot up the middle and side shoots leaving it in OPPOSITE pairs
	(ash branches opposite, the elm alternate), each with a pair of opposite sub-shoots. The inner part of every
	shoot is bare grey twig (a one-texel line) and the leaves sit on the outer part and in a tuft at its tip, as ash
	leaves cluster toward the shoot ends; leaflets are narrower than the elm's leaves. Leaves read as a mass, no
	outlines and no baked light (Mark's elm rule, v69). About the elm card's cover (both ~32 % opaque) but in narrower
	sleeves with ragged gaps, so the crown reads feathery. Everything not connected to the stem is erased. Drawn in
	card space like the elm."""
	rng = random.Random(23)
	W, H = elm.LEAF_TEX_W, elm.LEAF_TEX_H
	aspect = elm.CARD_ASPECT
	pu, pv = np.meshgrid((np.arange(W) + 0.5) / W, 1.0 - (np.arange(H) + 0.5) / H)
	px = (pu - 0.5) * aspect
	tone = np.full((H, W), -1)
	stem = np.zeros((H, W), bool)

	def line(a, b, w=0.003):
		(ax, ay), (bx, by) = a, b
		dx, dy = bx - ax, by - ay
		t = np.clip(((px - ax) * dx + (pv - ay) * dy) / (dx * dx + dy * dy + 1e-9), 0, 1)
		stem[np.hypot(px - (ax + t * dx), pv - (ay + t * dy)) < w] = True

	segs = []      # leafy segments: (a, b, half width)
	leaves = []

	def shoot(p, ang, length, level):
		"""One shoot: a short bare twig at its base, then a narrow sleeve of leaves out to a tuft past its tip, with an
		opposite pair of sub-shoots swept forward from ~55 % of its length."""
		for _ in range(6):                        # stay inside the card
			e = (p[0] + math.sin(ang) * length, p[1] + math.cos(ang) * length)
			if abs(e[0]) < 0.30 and e[1] < 0.9:
				break
			length *= 0.75
		if length < 0.04:
			return
		m = (p[0] + (e[0] - p[0]) * 0.25, p[1] + (e[1] - p[1]) * 0.25)
		line(p, m)
		line(m, e, 0.0025)                        # the rachis under the leaves keeps every leaf joined to the stem
		segs.append((m, e, 0.019 - 0.003 * level))
		segs.append((e, (e[0] + math.sin(ang) * 0.03, e[1] + math.cos(ang) * 0.03), 0.036 - 0.005 * level))
		if level >= 1:
			return
		q = (p[0] + (e[0] - p[0]) * 0.55, p[1] + (e[1] - p[1]) * 0.55)
		for side in (-1, 1):                      # opposite pair, swept forward
			shoot(q, ang + side * math.radians(rng.uniform(34, 46)), length * rng.uniform(0.4, 0.55), level + 1)

	# short grey stem, then the main shoot up the middle: bare low down, leafy from ~40 % of the card
	line((0.0, 0.02), (0.0, 0.16), 0.0035)
	axis = [(0.0, 0.16)]
	while axis[-1][1] < 0.86:
		x, y = axis[-1]
		axis.append((x + rng.uniform(-0.02, 0.02), y + 0.14))
	for a, b in zip(axis, axis[1:]):
		line(a, b, 0.0035 if a[1] < 0.4 else 0.003)
		if b[1] > 0.4:
			segs.append((a, b, 0.02))
	segs.append((axis[-1], (axis[-1][0], axis[-1][1] + 0.04), 0.038))
	# opposite pairs of side shoots at every node, long and flatter low down, shorter and steeper higher up
	for i, (x, y) in enumerate(axis[:-1]):
		t = i / max(1, len(axis) - 2)
		length = (0.30 - 0.15 * t) * rng.uniform(0.85, 1.1)
		for side in (-1, 1):
			ang = side * math.radians(66 - 28 * t + rng.uniform(-7, 7))
			shoot((x, y + rng.uniform(0.0, 0.03)), ang, length * rng.uniform(0.9, 1.05), 0)

	def scatter(density, spread, tones):
		for (ax, ay), (bx, by), half_w in segs:
			L = math.hypot(bx - ax, by - ay)
			nx, ny = -(by - ay) / (L + 1e-9), (bx - ax) / (L + 1e-9)
			for _ in range(int(L * half_w * density)):
				t = rng.random()
				off = rng.gauss(0, 0.5) * half_w
				if abs(off) > half_w * spread:
					continue
				x, y = ax + (bx - ax) * t + nx * off, ay + (by - ay) * t + ny * off
				ang = math.atan2(ny, nx) * (1 if off > 0 else -1) + rng.uniform(-1.0, 1.0)
				leaves.append((x, y, ang, rng.uniform(*ASH_LEAF_LEN), rng.choice(tones)))

	scatter(*ASH_LEAF_BACK)       # darker back layer, then the lighter front layer over it
	scatter(*ASH_LEAF_FRONT)
	for lx, ly, ang, length, base in leaves:
		d = np.array([math.cos(ang), math.sin(ang)])
		rx_, ry_ = px - lx, pv - ly
		a = (rx_ * d[0] + ry_ * d[1]) / length
		b = (-rx_ * d[1] + ry_ * d[0]) / (length * 0.3)     # narrow, lance-shaped leaflets (elm: 0.4)
		prof = np.clip(a, 0, 1) ** 0.5 * np.clip(1 - a, 0, 1) ** 0.7 / (0.4 ** 0.5 * 0.6 ** 0.7)
		inside = (a > 0) & (a < 1) & (np.abs(b) < prof)
		tone[inside] = base
	tone[(pv > 0.97) | (np.abs(px) > aspect * 0.5 - 0.02)] = -1
	stem[(pv > 0.97) | (np.abs(px) > aspect * 0.5 - 0.02)] = False
	alpha = elm.connected_to((tone >= 0) | stem, stem)
	tone[~alpha] = -1
	ramp = np.array(ASH_LEAF_RAMP, float)
	rgb = ramp[np.clip(tone, 0, 6)]
	rgb[stem & (tone < 0)] = ASH_BARK_RAMP[2]
	rgb[~alpha] = ramp[3]              # bleed colour under the cutout, never black
	print(f"ash leaf texture: {len(leaves)} leaves, {alpha.mean() * 100:.0f} % opaque")
	return np.dstack([rgb, np.where(alpha, 255, 0)]).astype(np.uint8)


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
	for k, v in ASH_BARK.items():
		setattr(elm, k, v)
	elm.make_leaf_texture = make_ash_leaf_texture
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
