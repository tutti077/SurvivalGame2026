"""Clover Hills TEST trees (Mark 2026-12-01) - environment_elm1..9_v77 in trees/elmTest/.

Run headless:
    blender -b --python "Blender/scripts/create_elm_tree_test.py" -- render

A wrapper over create_elm_tree.py: the v76 generator is imported, never edited, and every output of this
script goes to its OWN folders (models + materials: Assets/models/environment/cloverHills/trees/elmTest/,
prefabs: Assets/prefabs/environment/cloverHills/trees/elmTest/), so nothing of the live elm set is rewritten
or deleted ("this is just a test so don't overwrite anything model wise"). Deleting those two folders, this
script and Code/World/Terrain/TerrainWorldManager.CloverTestTrees.cs removes the test.

What is different from v76:
    limbs    v76 wood stopped at the leader ends (~50 cm across, a flat stump inside the leaves). Here every
             kept limb end carries on along the fine limb the skeleton grew there and tapers to a point over
             ~5 m, with up to three thinner side twigs, so a limb runs out into its foliage.
    leaves   the card has no brown stem: leaf sleeves start at the card's base. 512 px with leaves half the
             size, because these trees are drawn at 3x (a 256 px card would show 1.3 m leaves).
    scale    the models are still built at the v76 design size; the GAME scales them (WORLD_SCALE below,
             mirrored in TerrainWorldManager.CloverTestTrees.cs): elm1-6 at 3x, the young elms 7-9 at
             0.8 / 1.2 / 1.6x. Bark UVs and the stump cut are divided by that scale here, so the bark stays
             1.25 cm per texel and the stump ~1.5 m tall in the world.
    young    elm7-9: three in-between trees (about 18 / 30 / 43 m in the world) between the saplings (5-8 m)
             and the 3x elms (73-83 m): thinner trunk, 4-5 upright leaders, a narrower crown.
"""
import math
import os
import random
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import create_elm_tree as elm   # guarded main(): importing builds nothing
import elm_felling as fell
from mathutils import Vector

VERSION = 77
FOLDER = "elmTest"
OLD_REL, NEW_REL = "cloverHills/trees/elm/", f"cloverHills/trees/{FOLDER}/"

# ---- redirect every output of the v76 generator to the test folder / names
elm.VERSION = VERSION
elm.MODEL_DIR = elm.MAT_DIR = os.path.join(elm.ROOT, "Assets", "models", "environment", "cloverHills", "trees", FOLDER)
elm.PREFAB_DIR = os.path.join(elm.ROOT, "Assets", "prefabs", "environment", "cloverHills", "trees", FOLDER)
elm.ASSET_DIR = f"models/environment/cloverHills/trees/{FOLDER}"
elm.PREFAB_REL = f"prefabs/environment/cloverHills/trees/{FOLDER}"
elm.BARK = f"elm_bark_v{VERSION}"
elm.GRAIN = f"elm_endgrain_v{VERSION}"
elm.LEAVES = f"elm_leaves_v{VERSION}"
elm.LOG = f"environment_elm_log_v{VERSION}"
elm.HALF = f"environment_elm_loghalf_v{VERSION}"
elm.BLEND_OUT = os.path.join(elm.ROOT, "Blender", "blenderprojects", f"environment_elm_v{VERSION}_test.blend")
elm.PREVIEW_DIR = os.path.join(elm.ROOT, "Blender", "blenderprojects", "elm_test_preview")
elm.remove_old_versions = lambda: None          # never delete anything
for _name in ("VMAT_BARK", "VMAT_BARK_NORMAL", "VMAT_BARK_WIND", "VMAT_LEAVES", "FAR_VMDL_TEMPLATE"):
	setattr(elm, _name, getattr(elm, _name).replace(OLD_REL, NEW_REL))
_vmdl_text, _far_vmdl_text = elm.vmdl_text, elm.far_vmdl_text
elm.vmdl_text = lambda *a, **k: _vmdl_text(*a, **k).replace(OLD_REL, NEW_REL)
elm.far_vmdl_text = lambda *a, **k: _far_vmdl_text(*a, **k).replace(OLD_REL, NEW_REL)

# ---- scale the game draws each model at (TerrainWorldManager.CloverTestTrees.cs holds the same numbers)
BIG_SCALE = 3.0
STUMP_WORLD_M = 1.5          # stump height in the world, whatever the tree's scale
BARK_TILE_WORLD = 3.2        # m of bark per 256 px tile in the world (v76: 1.25 cm per texel)
elm.BARK_TILE = BARK_TILE_WORLD / BIG_SCALE     # the shared log is drawn at the felled tree's scale; 3x is the common one

# ---- leaves: 512 px card, leaves half the v76 size, four times as many
elm.LEAF_TEX_W = elm.LEAF_TEX_H = 512
LEAF_LEN = (0.007, 0.010)
LEAF_BACK = (240000, 1.4, (1, 2, 2))
LEAF_FRONT = (180000, 0.9, (3, 4, 4, 5))

# ---- limb ends
elm.WOOD_MIN_R = 0.03        # the tapered ends are meshed down to 6 cm across
TIP_END_R = 0.04             # radius the taper finishes at (the voxel pass rounds it to a point)
TIP_LEN = (3.5, 6.0)         # m a limb end carries on for, clamp on 0.5 x crown radius
TIP_MIN_LEN = 2.5            # an end whose fine limb was shorter is carried straight on to this
TWIG_LEN = 2.8               # m, side twigs off the tapered end
TWIGS_PER_END = 3
WOOD_TRIS = 5200             # v76: 4000; the tapered ends and twigs need their share


def make_leaf_texture():
	"""v76's bushy branch card without the stem: the leafy main axis starts at the card's base and the
	lowest arms leave it there, so the bottom of a card is leaves (v76: 20 % bare brown stem and forks,
	"brown at the bottom", Mark 2026-12-01). Same sleeve / two-pass leaf scatter, drawn at 512 px."""
	rng = random.Random(9)
	W, H = elm.LEAF_TEX_W, elm.LEAF_TEX_H
	A = elm.CARD_ASPECT
	tone = np.full((H, W), -1)
	leaves, segs = [], []

	def sleeve(a, b, half_w):
		segs.append((a, b, half_w))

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
				ang = math.atan2(ny, nx) * (1 if off > 0 else -1) + rng.uniform(-1.2, 1.2)
				leaves.append((x, y, ang, rng.uniform(*LEAF_LEN), rng.choice(tones)))

	def arm(p, ang, length, level):
		for _ in range(6):                        # stay inside the card
			e = (p[0] + math.sin(ang) * length, p[1] + math.cos(ang) * length)
			if abs(e[0]) < 0.30 and 0.01 < e[1] < 0.9:
				break
			length *= 0.75
		if length < 0.04:
			return
		sleeve(p, e, 0.025 - 0.003 * level)
		sleeve(e, (e[0] + math.sin(ang) * 0.025, e[1] + math.cos(ang) * 0.025), 0.042)
		if level >= 2:
			return
		for t, da in ((0.55, -1), (1.0, 1))[:2 - level]:
			q = (p[0] + (e[0] - p[0]) * t, p[1] + (e[1] - p[1]) * t)
			arm(q, ang + da * math.radians(rng.uniform(30, 45)), length * rng.uniform(0.45, 0.6), level + 1)

	# main leafy axis from the very base to the top
	axis = [(0.0, 0.0)]
	while axis[-1][1] < 0.9:
		x, y = axis[-1]
		axis.append((x + rng.uniform(-0.03, 0.03), y + 0.13))
	for p, q in zip(axis, axis[1:]):
		sleeve(p, q, 0.029)
	sleeve(axis[-1], (axis[-1][0], axis[-1][1] + 0.03), 0.044)
	sleeve((0.0, 0.0), (0.0, 0.05), 0.05)          # a full tuft right on the limb
	side = -1
	for i, (x, y) in enumerate(axis[:-1]):
		t = i / max(1, len(axis) - 2)
		ang = side * math.radians(70 - 30 * t + rng.uniform(-8, 8))
		arm((x, y + rng.uniform(0.02, 0.06)), ang, (0.30 - 0.14 * t) * rng.uniform(0.85, 1.15), 0)
		side = -side
	# the fan is widest low down: two more low arms on the side the first one did not take
	arm((0.0, 0.03), math.radians(62), 0.24, 1)
	arm((0.0, 0.09), math.radians(-52), 0.2, 1)
	scatter(*LEAF_BACK)        # dark back layer first, then the lighter front layer paints over it
	scatter(*LEAF_FRONT)
	for lx, ly, ang, length, base in leaves:
		# rasterise inside the leaf's own window (the v76 loop tested every texel per leaf)
		c0, c1 = int((lx / A + 0.5 - length / A) * W) - 1, int((lx / A + 0.5 + length / A) * W) + 2
		r0, r1 = int((1 - ly - length) * H) - 1, int((1 - ly + length) * H) + 2
		c0, c1, r0, r1 = max(0, c0), min(W, c1), max(0, r0), min(H, r1)
		if c0 >= c1 or r0 >= r1:
			continue
		pu, pv = np.meshgrid((np.arange(c0, c1) + 0.5) / W, 1.0 - (np.arange(r0, r1) + 0.5) / H)
		rx_, ry_ = (pu - 0.5) * A - lx, pv - ly
		dx, dy = math.cos(ang), math.sin(ang)
		a = (rx_ * dx + ry_ * dy) / length
		b = (-rx_ * dy + ry_ * dx) / (length * 0.4)
		prof = np.clip(a, 0, 1) ** 0.5 * np.clip(1 - a, 0, 1) ** 0.7 / (0.4 ** 0.5 * 0.6 ** 0.7)
		inside = (a > 0) & (a < 1) & (np.abs(b) < prof)
		tone[r0:r1, c0:c1][inside] = base
	pu, pv = np.meshgrid((np.arange(W) + 0.5) / W, 1.0 - (np.arange(H) + 0.5) / H)
	px = (pu - 0.5) * A
	tone[(pv > 0.97) | (np.abs(px) > A * 0.5 - 0.02)] = -1
	root = (tone >= 0) & (pv < 0.05) & (np.abs(px) < 0.05)      # the tuft on the limb: nothing floats free of it
	alpha = elm.connected_to(tone >= 0, root)
	tone[~alpha] = -1
	ramp = np.array(elm.LEAF_RAMP, float)
	rgb = ramp[np.clip(tone, 0, 6)]
	rgb[~alpha] = ramp[3]              # bleed colour under the cutout, never black
	print(f"test leaf texture: {len(leaves)} leaves, {alpha.mean() * 100:.0f} % opaque, bottom 20 % {alpha[pv < 0.2].mean() * 100:.0f} % opaque")
	return np.dstack([rgb, np.where(alpha, 255, 0)]).astype(np.uint8)


elm.make_leaf_texture = make_leaf_texture

_split_limbs = elm.split_limbs


def split_limbs(nodes, P, florets, rng):
	"""v76's split (wood = trunk + leaders, the fine limbs become cards), then every kept limb end is
	carried on along the fine limb that grew from it - the child with the most limb behind it at each
	fork - tapering to TIP_END_R, with up to TWIGS_PER_END thinner side twigs along the other children.
	Two more cards are based part-way along each tapered end so it is inside leaves all the way out."""
	snap = [(nd.pos.copy(), nd.parent) for nd in nodes]
	index = {id(nd): i for i, nd in enumerate(nodes)}
	kids = {}
	for i, (_, par) in enumerate(snap):
		if par >= 0:
			kids.setdefault(par, []).append(i)
	size = [1] * len(snap)
	for i in range(len(snap) - 1, 0, -1):          # parents precede children
		size[snap[i][1]] += size[i]

	out, branches = _split_limbs(nodes, P, florets, rng)
	rr = random.Random(len(out) * 31 + len(branches))   # own stream: the seed search still sees v76's crowns
	kept = {index[id(nd)]: k for k, nd in enumerate(out)}
	has_kid = set(nd.parent for nd in out)
	target = min(TIP_LEN[1], max(TIP_LEN[0], 0.5 * P["R"]))

	def chain_from(i, limit):
		"""Positions along the heaviest fine limb leaving original node i, up to `limit` metres."""
		pts, length, j = [], 0.0, i
		while length < limit:
			ks = [k for k in kids.get(j, ()) if k not in kept]
			if not ks:
				break
			k = max(ks, key=lambda q: size[q])
			length += (snap[k][0] - snap[j][0]).length
			pts.append((k, snap[k][0]))
			j = k
		return pts, length

	ends = 0
	for i, k_out in list(kept.items()):
		nd = out[k_out]
		if k_out in has_kid or nd.r < 0.08 or nd.pos.z < P["split_h"] + 1.0:
			continue                                 # not an end / a root / below the crown
		pts, length = chain_from(i, target)
		last = nd.pos if not pts else pts[-1][1]
		prev = out[nd.parent].pos if nd.parent >= 0 else nd.pos - elm.UP
		d = ((last - (pts[-2][1] if len(pts) > 1 else nd.pos)) if pts else (nd.pos - prev)).normalized()
		while length < TIP_MIN_LEN:                  # a short or missing fine limb: carry straight on, curling up a little
			d = (d + elm.UP * 0.12 + elm.rand_unit(rr) * 0.08).normalized()
			last = last + d * 0.7
			pts.append((-1, last))
			length += 0.7
		r0 = nd.r * 0.92
		run, parent, prev_pos = 0.0, k_out, nd.pos
		main = []
		for orig, pos in pts:
			run += (pos - prev_pos).length
			r = TIP_END_R + (r0 - TIP_END_R) * max(0.0, 1 - run / length) ** 1.15
			out.append(elm.Node(pos, r, parent, 2))
			parent, prev_pos = len(out) - 1, pos
			main.append((orig, parent, r))
		# side twigs: the other children along the tapered end
		twigs = 0
		for orig, k_new, r in main[:-1]:
			if twigs >= TWIGS_PER_END or orig < 0 or r < 0.07:
				continue
			nxt = {o for o, _, _ in main}
			for side in sorted((q for q in kids.get(orig, ()) if q not in kept and q not in nxt), key=lambda q: -size[q])[:1]:
				tp, tl, j = [(side, snap[side][0])], (snap[side][0] - snap[orig][0]).length, side
				while tl < TWIG_LEN:
					ks = kids.get(j, ())
					if not ks:
						break
					q = max(ks, key=lambda s_: size[s_])
					tl += (snap[q][0] - snap[j][0]).length
					tp.append((q, snap[q][0]))
					j = q
				if tl < 1.2:
					continue
				trun, tparent, tprev = 0.0, k_new, out[k_new].pos
				for _, pos in tp:
					trun += (pos - tprev).length
					tr = TIP_END_R + (r * 0.6 - TIP_END_R) * max(0.0, 1 - trun / tl) ** 1.1
					out.append(elm.Node(pos, tr, tparent, 2))
					tparent, tprev = len(out) - 1, pos
				twigs += 1
		# two cards based a third of the way along the end, fanned about its direction
		base = out[main[max(0, len(main) // 3 - 1)][1]].pos
		along = (out[main[-1][1]].pos - base)
		if along.length > 0.5:
			for _ in range(2):
				dk = (along.normalized() + elm.rand_unit(rr) * 0.35).normalized()
				branches.append((base, dk, along.length + 2.0))
		ends += 1
	P["_ends"] = ends
	return out, branches


elm.split_limbs = split_limbs

_build_skeleton = elm.build_skeleton


def build_skeleton(rng, P, leader_count):
	"""Per-variant world scale: bark texel size and the stump cut are set for the tree about to be built
	(create_elm_tree.main builds a variant's skeleton before its wood, UVs and stump)."""
	ws = P.get("world_scale", BIG_SCALE)
	elm.BARK_TILE = BARK_TILE_WORLD / ws
	fell.STUMP_H = round(STUMP_WORLD_M / ws, 2)
	return _build_skeleton(rng, P, leader_count)


elm.build_skeleton = build_skeleton


def young(R, zc, H, split, tilt, world_scale, E=2.4, lead_len=7.5):
	"""A young elm at the v76 design size: 1.25 m trunk, a few upright leaders, a narrower crown."""
	P = elm.elm(1.0, E=E, split=split)
	P.update(base_r=0.62, trunk_r=0.62, top_r=0.66, flare_h=2.0, flare=0.6,
			 lead_tilt=tilt, central_tilt=(4, 10), lead_len=lead_len,
			 zc=zc, R=R, H=H, attractors=int(15 * R * R), influence=0.42 * R,
			 droop=0.18, world_scale=world_scale)
	return P


def big(P):
	P["world_scale"] = BIG_SCALE
	return P


V = f"_v{VERSION}"
elm.VARIANTS = [
	# the six v76 designs, same seeds (so the same crowns), drawn at 3x
	(f"environment_elm1{V}", 11, big(elm.tiered(
		[dict(h=7.0, n=3, tilt=(66, 76), len=9.0, cr=4.2, flat=0.55),
		 dict(h=11.5, n=3, tilt=(50, 60), len=5.5, cr=3.6, flat=0.6)], trunk_h=16.0, top_cr=4.6)), 0),
	(f"environment_elm2{V}", 23, big(elm.elm(1.00)), 7),
	(f"environment_elm3{V}", 41, big(elm.elm(1.10, E=3.1)), 8),
	(f"environment_elm4{V}", 53, big(elm.elm(0.95, split=6.8)), 6),
	(f"environment_elm5{V}", 67, big(elm.elm(1.15, E=2.8, split=3.6)), 7),
	(f"environment_elm6{V}", 83, big(elm.central(1.0)), 9),
	# in-between trees (Mark 2026-12-01: "in between the big and the small"): world scale 0.8 / 1.2 / 1.6
	(f"environment_elm7{V}", 101, young(R=7.0, zc=13.5, H=6.5, split=5.0, tilt=(16, 30), world_scale=0.8), 4),    # ~18 m narrow vase
	(f"environment_elm8{V}", 113, young(R=8.5, zc=14.5, H=6.5, split=4.6, tilt=(22, 38), world_scale=1.2), 5),    # ~30 m, broader
	(f"environment_elm9{V}", 127, young(R=8.0, zc=17.0, H=7.5, split=7.5, tilt=(18, 32), world_scale=1.6, lead_len=8.5), 5),   # ~43 m, tall clear trunk
]
for _n, _s, _P, _l in elm.VARIANTS:
	_P["wood_tris"] = WOOD_TRIS

if __name__ == "__main__":
	os.makedirs(elm.MODEL_DIR, exist_ok=True)
	os.makedirs(elm.PREFAB_DIR, exist_ok=True)
	elm.main()
	print("WORLD SCALES", {n: P.get("world_scale") for n, _, P, _ in elm.VARIANTS})
