"""Shared set-up for the canids built on the fox generator (create_coyote.py, create_wolf.py).

create_fox.py reads its proportions, palette, clips and names from module globals at call time, so a variant imports it,
reshapes those globals (in fox-sized metres), swaps the paint, adds its own clips and runs create_fox.main(). The model
and clips are built fox-sized and the vmdl's ScaleAndMirror carries the size: 0.4 x SCALE. So that the clips still match
the json walk / run / sneak speeds after that scale, the gaits are authored at speed / SCALE, and the texture is fitted to
256 x SCALE texels per fox metre (= 256 per world metre once scaled).
"""
import math, os, re
from mathutils import Vector

import create_deer as cd


def setup(fx, scale, name, rig, blend_name, seed, walk_mps, run_mps, sneak_mps):
	fx.NAME = name
	fx.RIG = rig
	fx.SEED = seed
	fx.BLEND = os.path.join(cd.ROOT, "Blender", "blenderprojects", "entities", blend_name)
	fx.TEXELS_PER_METRE = 256.0 * scale
	fx.WALK_SPEED = walk_mps / scale
	fx.RUN_SPEED = run_mps / scale
	fx.SNEAK_SPEED = sneak_mps / scale
	fx._VARIANT_SCALE = scale


def scale_bone(fx, name, head=None, tail=None):
	h, t, p = fx.BONES[name]
	fx.BONES[name] = (head or h, tail or t, p)


def shorten_ears(fx, k):
	for e in ("ear_L", "ear_R"):
		h, t, p = fx.BONES[e]
		hv, tv = Vector(h), Vector(t)
		fx.BONES[e] = (h, (hv + (tv - hv) * k).to_tuple(), p)


def howl_pose_factory(fx, length, sit_pelvis=-0.170, head_up=58.0, sit_pitch=-38.0):
	"""Sits on its haunches, points the nose at the sky and howls in long rising notes, the chest heaving with each,
	ears back; between notes the head dips a little."""
	def howl_pose(t):
		rf = fx.rest_feet()
		u = t / length
		note = max(0.0, math.sin(math.pi * min(1.0, (u % 0.5) / 0.42))) if (u % 0.5) < 0.42 else 0.0
		rise = cd.smoothstep(0.0, 0.12, u) * (1.0 - cd.smoothstep(0.92, 1.0, u))
		return {
			"pelvis_loc": Vector((0, 0.0, sit_pelvis * rise)),
			"rot": {
				"pelvis": cd.euler_q(pitch=sit_pitch * rise),
				"spine": cd.euler_q(pitch=(6.0 - 3.0 * note) * rise),
				"neck": cd.euler_q(pitch=(-head_up * 0.6 - 10.0 * note + 8.0) * rise),
				"head": cd.euler_q(pitch=(-head_up * 0.4 - 8.0 * note) * rise, roll=3.0 * math.sin(2 * math.pi * t * 3.0) * note),
				"tail": cd.euler_q(pitch=-40.0 * rise, yaw=40.0 * rise),
				"tail2": cd.euler_q(pitch=-6.0 * rise, yaw=30.0 * rise),
				"ear_L": cd.euler_q(pitch=-22.0 * rise),
				"ear_R": cd.euler_q(pitch=-22.0 * rise),
			},
			"feet": {"HL": rf["HL"].lerp(Vector((rf["HL"].x + 0.01, 0.06, 0.0)), rise),
					 "HR": rf["HR"].lerp(Vector((rf["HR"].x - 0.01, 0.06, 0.0)), rise),
					 "FL": rf["FL"].lerp(Vector((rf["FL"].x, rf["FL"].y + 0.050, 0.0)), rise),
					 "FR": rf["FR"].lerp(Vector((rf["FR"].x, rf["FR"].y + 0.050, 0.0)), rise)},
		}
	return howl_pose


def smooth_grizzle(fx):
	"""Five-step grizzle (the fox's three tones read as camouflage blotches on a grey coat)."""
	def grizzle(p, flow, dark, base, light, bias=0.0):
		s = fx.hair_noise(p, flow, 3) + bias
		s = 0.5 + (s - 0.5) * 1.6
		s = round(max(0.0, min(1.0, s)) * 4) / 4.0
		if s < 0.5:
			return tuple(dark[i] + (base[i] - dark[i]) * (s * 2) for i in range(3))
		return tuple(base[i] + (light[i] - base[i]) * ((s - 0.5) * 2) for i in range(3))
	fx.grizzle = grizzle


def fix_vmdl_scale(fx):
	"""create_fox.main writes ScaleAndMirror 0.4; the variant's size is 0.4 x SCALE."""
	path = os.path.join(cd.MODEL_DIR, fx.NAME + ".vmdl")
	if not os.path.exists(path):
		return
	s = open(path, encoding="utf-8").read()
	new = f"{0.4 * fx._VARIANT_SCALE:0.4f}"
	s2 = re.sub(r"(ScaleAndMirror\s*=\s*)0\.4\b", lambda m: m.group(1) + new, s)
	s2 = re.sub(r"(\bscale\s*=\s*)0\.4\b", lambda m: m.group(1) + new, s2)
	with open(path, "w", encoding="utf-8", newline="\n") as f:
		f.write(s2)
	print(f"[{fx.NAME}] vmdl scale 0.4 -> {new} ({s.count('0.4')} candidates, changed: {s != s2})")
