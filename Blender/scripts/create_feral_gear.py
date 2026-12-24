"""What the ferals wear on the project's own skeleton (Mark 2026-12-20, his scav sheet: "can we clean up the scav, use the
player modelv3 ... give it a loincloth to match ... scraggy hair etc."). One skinned model per feral, bone-merged on the
feral's body the way the leather armor is on the player's.

	"C:/Program Files/Blender Foundation/Blender 5.1/blender.exe" -b --python Blender/scripts/create_feral_gear.py -- [scav] [boneback] [howler] [rager] [slinger] [slasher] [mangler] [spitter] [chieftain] [render <dir>]

scav       Assets/models/entity/scav_gear/scav_gear_v1.{fbx,blend,vmdl} + scav_rope / scav_rag / scav_hair .png/.vmat
boneback   Assets/models/entity/boneback_gear/boneback_gear_v1.*: bone shoulder pads with spikes, ribs across the chest, a
           ribcage and spined backbone on the back, a beast-skull mask, red headband, torn red and brown loincloth, wraps
howler     Assets/models/entity/howler_gear/howler_gear_v1.*: on the scav body: hide hood with a point and a fur ruff round
           the face, fur-trimmed hide mantle, laced hide vest, hide strips, a calling horn on a cord
rager      Assets/models/entity/rager_gear/rager_gear_v1.*: on the boneback body: red war paint, mohawk, leather harness,
           spiked iron pauldron on the left shoulder, studded bracers, wide belt, fur loincloth, bone fetish
slinger / slasher / mangler / spitter  drafts from the names (2026-12-24), see each *_parts docstring
chieftain  Assets/models/entity/chieftain_gear/chieftain_gear_v1.*: bone crest helmet, face paint, beard and braid, fur
           mantle, rusted chest plate with claw marks, one shoulder plate, fang belt, layered scrap skirt, bracers, boots
       Run create_player_variants.py -- <feral> first: the gear is cut from, and fitted to, that feral's body.
       - shells cut from the body's own faces and lifted off the skin (create_leather_armor.cut_part: they keep the body's
         weights, so they bend with it): a rope belt, a rag wrap round the hips, wrist wraps, ankle wraps, a hair cap
       - a torn front and back flap hanging from the belt: strips of different lengths, weighted to the hips
       - scraggy hair: tapering three-sided locks hanging from points all over the scalp, weighted to the head

Character space: metres, faces -Y, up +Z (create_player_model.py).
"""
import math
import os
import random
import sys

import bmesh
import bpy
from mathutils import Vector
from mathutils.bvhtree import BVHTree

HERE = os.path.dirname(os.path.abspath(__file__))
if HERE not in sys.path:
	sys.path.insert(0, HERE)
import blend_beside  # noqa: E402
import create_leather_armor as LA  # noqa: E402
import create_player_model as PM  # noqa: E402

V = LA.V
HEAD_C = Vector((0.0, -0.006, 1.660))      # the head's centre: hair is cast from here onto the scalp


def _mat(base, crease=None):
	d = lambda c, k: tuple(max(0, min(255, int(v * k))) for v in c)
	return (base, (d(base, 0.87), base, d(base, 1.13)), crease or d(base, 0.58))


FERALS = {
	"scav": {
		"body": "scav_body_v1", "body_rel": "models/entity/scav_body", "rel": "models/entity/scav_gear", "model": "scav_gear_v1",
		"materials": {  # name -> (base colour, the three grain tones, crease colour)
			"scav_rope": ((150, 118, 74), ((132, 102, 62), (150, 118, 74), (166, 134, 88)), (92, 68, 40)),
			"scav_rag": ((112, 98, 76), ((96, 84, 64), (112, 98, 76), (128, 113, 89)), (66, 56, 42)),
			"scav_hair": ((58, 42, 30), ((46, 33, 24), (58, 42, 30), (72, 53, 38)), (30, 21, 15)),
		},
	},
	"boneback": {
		"body": "boneback_body_v1", "body_rel": "models/entity/boneback_body", "rel": "models/entity/boneback_gear", "model": "boneback_gear_v1",
		"materials": {
			"boneback_bone": _mat((214, 196, 160), (150, 126, 92)),
			"boneback_rag": _mat((98, 76, 56)),
			"boneback_red": _mat((128, 44, 36)),
			"boneback_wrap": _mat((74, 56, 42)),
			"boneback_hair": _mat((50, 36, 27)),
			"boneback_dark": _mat((34, 26, 22)),
		},
	},
	"howler": {
		"body": "scav_body_v1", "body_rel": "models/entity/scav_body", "rel": "models/entity/howler_gear", "model": "howler_gear_v1",
		"materials": {
			"howler_hide": _mat((156, 132, 100), (100, 80, 58)),
			"howler_hide_dark": _mat((112, 90, 68)),
			"howler_fur": _mat((90, 72, 56)),
			"howler_wrap": _mat((72, 60, 48)),
			"howler_rope": _mat((140, 112, 72)),
			"howler_horn": _mat((226, 206, 170), (150, 126, 96)),
			"howler_paint": _mat((62, 50, 42), (44, 34, 28)),
		},
	},
	"rager": {
		"body": "boneback_body_v1", "body_rel": "models/entity/boneback_body", "rel": "models/entity/rager_gear", "model": "rager_gear_v1",
		"materials": {
			"rager_paint": _mat((168, 36, 30), (110, 22, 18)),
			"rager_hair": _mat((40, 30, 26)),
			"rager_leather": _mat((92, 58, 38)),
			"rager_iron": _mat((96, 92, 88), (58, 54, 50)),
			"rager_fur": _mat((70, 52, 40)),
			"rager_bone": _mat((216, 198, 160), (150, 126, 92)),
		},
	},
	"slinger": {
		"body": "scav_body_v1", "body_rel": "models/entity/scav_body", "rel": "models/entity/slinger_gear", "model": "slinger_gear_v1",
		"materials": {
			"slinger_hide": _mat((132, 118, 86)),
			"slinger_cloth": _mat((88, 96, 66)),
			"slinger_cord": _mat((150, 124, 80)),
			"slinger_stone": _mat((128, 126, 120), (84, 82, 78)),
			"slinger_hair": _mat((54, 40, 30)),
			"slinger_feather": _mat((204, 196, 178), (60, 52, 46)),
		},
	},
	"slasher": {
		"body": "scav_body_v1", "body_rel": "models/entity/scav_body", "rel": "models/entity/slasher_gear", "model": "slasher_gear_v1",
		"materials": {
			"slasher_cloth": _mat((58, 50, 46)),
			"slasher_red": _mat((140, 36, 30)),
			"slasher_blade": _mat((150, 92, 58), (88, 50, 30)),
			"slasher_strap": _mat((84, 62, 44)),
			"slasher_paint": _mat((226, 218, 200), (180, 170, 150)),
			"slasher_hair": _mat((34, 28, 24)),
		},
	},
	"mangler": {
		"body": "chieftain_body_v1", "body_rel": "models/entity/chieftain_body", "rel": "models/entity/mangler_gear", "model": "mangler_gear_v1",
		"materials": {
			"mangler_iron": _mat((88, 84, 80), (52, 48, 44)),
			"mangler_rust": _mat((122, 66, 40), (70, 36, 22)),
			"mangler_leather": _mat((76, 50, 34)),
			"mangler_apron": _mat((104, 84, 64), (70, 40, 30)),
			"mangler_dark": _mat((30, 26, 24)),
		},
	},
	"spitter": {
		"body": "scav_body_v1", "body_rel": "models/entity/scav_body", "rel": "models/entity/spitter_gear", "model": "spitter_gear_v1",
		"materials": {
			"spitter_rag": _mat((94, 90, 70)),
			"spitter_wrap": _mat((70, 66, 52)),
			"spitter_sac": _mat((118, 176, 62), (70, 120, 36)),
			"spitter_stain": _mat((74, 112, 42)),
			"spitter_bone": _mat((206, 196, 160), (140, 124, 94)),
		},
	},
	"chieftain": {
		"body": "chieftain_body_v1", "body_rel": "models/entity/chieftain_body", "rel": "models/entity/chieftain_gear", "model": "chieftain_gear_v1",
		"materials": {
			"chieftain_bone": _mat((222, 200, 160), (156, 128, 92)),
			"chieftain_rust": _mat((128, 68, 40), (70, 36, 24)),
			"chieftain_leather": _mat((104, 62, 38)),
			"chieftain_fur": _mat((84, 52, 36)),
			"chieftain_hair": _mat((72, 44, 28)),
			"chieftain_paint": _mat((232, 222, 204), (190, 176, 156)),
			"chieftain_hide": _mat((196, 160, 112)),
		},
	},
}

ARMS_OFF = lambda c: abs(c.x) < 0.24        # the hanging hands share the legs' height


def cap_cut():
	brow, nape = V(0, -0.10, 1.690), V(0, 0.09, 1.575)
	n = V(0, -(nape.z - brow.z), nape.y - brow.y).normalized()
	return brow, n


def scav_parts(m="scav"):
	out = {}
	out["hip_wrap"] = (m + "_rag", 0.008, ARMS_OFF, [LA.below(0.845), LA.above(1.000)])
	out["belt"] = ("scav_rope", 0.017, ARMS_OFF, [LA.below(0.972), LA.above(1.012)])
	brow, n = cap_cut()
	out["hair_cap"] = ("scav_hair", 0.010, lambda c: c.z > 1.50, [(brow, -n, None)])
	for s, tag in ((1.0, "l"), (-1.0, "r")):
		out[f"wrist_{tag}"] = ("scav_rag", 0.007, LA.is_arm(s, 0.30),
			[LA.arm_plane(PM.ELBOW, PM.WRIST, 0.62, s, False, None), LA.arm_plane(PM.ELBOW, PM.WRIST, 0.97, s, True, None)])
	out["ankles"] = ("scav_rag", 0.008, ARMS_OFF, [LA.below(0.085), LA.above(0.250)])
	return out


def boneback_parts():
	out = {}
	out["hip_wrap"] = ("boneback_rag", 0.008, ARMS_OFF, [LA.below(0.845), LA.above(1.000)])
	out["belt"] = ("boneback_wrap", 0.018, ARMS_OFF, [LA.below(0.962), LA.above(1.012)])
	brow, n = cap_cut()
	out["hair_cap"] = ("boneback_hair", 0.010, lambda c: c.z > 1.50, [(brow, -n, None)])
	out["headband"] = ("boneback_red", 0.017, lambda c: c.z > 1.50, [(brow + n * 0.004, -n, None), (brow + n * 0.036, n, None)])
	for s, tag in ((1.0, "l"), (-1.0, "r")):
		out[f"pad_{tag}"] = ("boneback_bone", 0.018, None,
			[(V(0.135 * s, 0, 0), V(-s, 0, 0), None), LA.arm_plane(PM.SHOULDER, PM.ELBOW, 0.34, s, True, None), LA.above(1.475)])
		out[f"wrap_{tag}"] = ("boneback_wrap", 0.008, LA.is_arm(s, 0.30),
			[LA.arm_plane(PM.ELBOW, PM.WRIST, 0.22, s, False, None), LA.arm_plane(PM.ELBOW, PM.WRIST, 0.97, s, True, None)])
	out["shins"] = ("boneback_wrap", 0.008, ARMS_OFF, [LA.below(0.085), LA.above(0.440)])
	return out


def howler_parts():
	"""Howler (design doc: about 85 % of the player, slimmer, hide clothing and a hood; it calls the other ferals): the scav
	body (its prefab is scaled like scavT1) in a hide hood that leaves the face open, a fur-trimmed hide mantle, a short hide
	vest, rope belt, wraps."""
	out = {}
	face_hole = lambda c: c.y < -0.030 and abs(c.x) < 0.066 and 1.530 < c.z < 1.700
	out["hood"] = ("howler_hide", 0.024, lambda c: c.z > 1.470 and not face_hole(c), [])
	out["mantle"] = ("howler_hide", 0.032, None, [LA.below(1.300), LA.above(1.470), (V(0.262, 0, 0), V(1, 0, 0), None), (V(-0.262, 0, 0), V(-1, 0, 0), None)])
	out["vest"] = ("howler_hide_dark", 0.013, lambda c: abs(c.x) < 0.22, [LA.below(0.990), LA.above(1.330)])
	out["hip_wrap"] = ("howler_hide_dark", 0.008, ARMS_OFF, [LA.below(0.845), LA.above(1.000)])
	out["belt"] = ("howler_rope", 0.020, ARMS_OFF, [LA.below(0.962), LA.above(1.004)])
	for s, tag in ((1.0, "l"), (-1.0, "r")):
		out[f"wrap_{tag}"] = ("howler_wrap", 0.008, LA.is_arm(s, 0.30),
			[LA.arm_plane(PM.ELBOW, PM.WRIST, 0.30, s, False, None), LA.arm_plane(PM.ELBOW, PM.WRIST, 0.97, s, True, None)])
	out["shins"] = ("howler_wrap", 0.009, ARMS_OFF, [LA.below(0.085), LA.above(0.400)])
	return out


def rager_parts():
	"""Rager (design doc: about 115 % of the player, fast standard attacks, a charge that ends in a stunning bash): the
	boneback body (its prefab is scaled 1.15) with red war paint across the eyes and down the arms, a shaved head with a
	mohawk, a leather harness, one heavy iron pauldron on the left shoulder (the bash shoulder), iron-studded bracers,
	a wide belt and a fur loincloth."""
	out = {}
	face = lambda c: c.z > 1.50 and c.y < -0.035
	out["paint_eyes"] = ("rager_paint", 0.0016, face, [LA.below(1.624), LA.above(1.664)])
	out["paint_jaw"] = ("rager_paint", 0.0016, lambda c: face(c) and abs(c.x) < 0.030, [LA.below(1.540), LA.above(1.624)])
	out["hip_wrap"] = ("rager_leather", 0.008, ARMS_OFF, [LA.below(0.845), LA.above(1.000)])
	out["belt"] = ("rager_leather", 0.026, ARMS_OFF, [LA.below(0.930), LA.above(1.020)])
	s = 1.0
	out["pauldron"] = ("rager_iron", 0.040, None,
		[(V(0.120 * s, 0, 0), V(-s, 0, 0), None), LA.arm_plane(PM.SHOULDER, PM.ELBOW, 0.45, s, True, None), LA.above(1.50)])
	for s, tag in ((1.0, "l"), (-1.0, "r")):
		out[f"bracer_{tag}"] = ("rager_leather", 0.018, LA.is_arm(s, 0.30),
			[LA.arm_plane(PM.ELBOW, PM.WRIST, 0.35, s, False, None), LA.arm_plane(PM.ELBOW, PM.WRIST, 0.96, s, True, None)])
		for k, (a, b) in enumerate(((0.40, 0.47), (0.55, 0.62), (0.70, 0.77))):
			out[f"paint_{tag}{k}"] = ("rager_paint", 0.0016, LA.is_arm(s),
				[LA.arm_plane(PM.SHOULDER, PM.ELBOW, a, s, False, None), LA.arm_plane(PM.SHOULDER, PM.ELBOW, b, s, True, None)])
	out["shins"] = ("rager_leather", 0.012, ARMS_OFF, [LA.below(0.085), LA.above(0.420)])
	return out


def slinger_parts():
	"""Slinger (draft from the name, 2026-12-24): a light ranged feral that keeps its distance and slings stones. Scav body,
	olive cloth hood-cap with feathers, hide wraps, a bandolier, a pouch of stones and the sling coiled on the right hand."""
	out = {}
	brow, n = cap_cut()
	out["cap"] = ("slinger_cloth", 0.014, lambda c: c.z > 1.50, [(brow + n * 0.010, -n, None)])
	out["vest"] = ("slinger_hide", 0.011, lambda c: abs(c.x) < 0.22, [LA.below(1.02), LA.above(1.36)])
	out["hip_wrap"] = ("slinger_cloth", 0.008, ARMS_OFF, [LA.below(0.845), LA.above(1.000)])
	out["belt"] = ("slinger_cord", 0.018, ARMS_OFF, [LA.below(0.968), LA.above(1.006)])
	for s, tag in ((1.0, "l"), (-1.0, "r")):
		out[f"wrap_{tag}"] = ("slinger_hide", 0.008, LA.is_arm(s, 0.30),
			[LA.arm_plane(PM.ELBOW, PM.WRIST, 0.45, s, False, None), LA.arm_plane(PM.ELBOW, PM.WRIST, 0.97, s, True, None)])
	out["shins"] = ("slinger_hide", 0.009, ARMS_OFF, [LA.below(0.085), LA.above(0.330)])
	return out


def slasher_parts():
	"""Slasher (draft from the name): a fast feral with blades strapped along both forearms, quick light combos. Scav body,
	bare chest with pale slash paint, a dark cloth mask over the lower face, red rags tied round the arms, wraps."""
	out = {}
	face_low = lambda c: c.z > 1.50 and c.y < -0.020
	out["mask"] = ("slasher_cloth", 0.008, face_low, [LA.below(1.520), LA.above(1.628)])
	brow, n = cap_cut()
	out["hair_cap"] = ("slasher_hair", 0.010, lambda c: c.z > 1.50, [(brow, -n, None)])
	out["hip_wrap"] = ("slasher_cloth", 0.008, ARMS_OFF, [LA.below(0.845), LA.above(1.000)])
	out["belt"] = ("slasher_strap", 0.016, ARMS_OFF, [LA.below(0.970), LA.above(1.006)])
	for s, tag in ((1.0, "l"), (-1.0, "r")):
		out[f"bracer_{tag}"] = ("slasher_strap", 0.014, LA.is_arm(s, 0.30),
			[LA.arm_plane(PM.ELBOW, PM.WRIST, 0.20, s, False, None), LA.arm_plane(PM.ELBOW, PM.WRIST, 0.96, s, True, None)])
		out[f"rag_{tag}"] = ("slasher_red", 0.010, LA.is_arm(s),
			[LA.arm_plane(PM.SHOULDER, PM.ELBOW, 0.55, s, False, None), LA.arm_plane(PM.SHOULDER, PM.ELBOW, 0.66, s, True, None)])
	out["shins"] = ("slasher_cloth", 0.009, ARMS_OFF, [LA.below(0.085), LA.above(0.420)])
	return out


def mangler_parts():
	"""Mangler (draft from the name): the heavy brute that grabs and crushes - the chieftain's big body scaled 1.25, an iron
	cage over the head, a blood-stained leather apron, chains wrapped round the forearms, rusted iron knuckles."""
	out = {}
	out["hood"] = ("mangler_leather", 0.012, lambda c: c.z > 1.50 and not (c.y < -0.03 and abs(c.x) < 0.07 and 1.53 < c.z < 1.70), [])
	out["apron"] = ("mangler_apron", 0.016, lambda c: abs(c.x) < 0.20 and c.y < 0.02, [LA.below(0.620), LA.above(1.420)])
	out["straps"] = ("mangler_leather", 0.012, lambda c: abs(c.x) < 0.25, [LA.below(1.380), LA.above(1.430)])
	out["belt"] = ("mangler_leather", 0.024, ARMS_OFF, [LA.below(0.940), LA.above(1.010)])
	out["hip_wrap"] = ("mangler_leather", 0.008, ARMS_OFF, [LA.below(0.845), LA.above(1.000)])
	for s, tag in ((1.0, "l"), (-1.0, "r")):
		out[f"knuckles_{tag}"] = ("mangler_rust", 0.016, LA.is_arm(s, 0.45),
			[LA.arm_plane(PM.ELBOW, PM.WRIST, 0.90, s, False, None)])
	out["boots"] = ("mangler_leather", 0.014, ARMS_OFF, [LA.above(0.380)])
	return out


def spitter_parts():
	"""Spitter (draft from the name): a sickly hunched feral that spits acid from range. Scav body in grimy rags with a
	bone jaw guard, green acid stains round the mouth and down the chest, glowing green sacs swollen on the throat and back."""
	out = {}
	face = lambda c: c.z > 1.50 and c.y < -0.035
	out["stain_mouth"] = ("spitter_stain", 0.0016, lambda c: face(c) and abs(c.x) < 0.045, [LA.below(1.530), LA.above(1.590)])
	out["stain_chest"] = ("spitter_stain", 0.0016, lambda c: abs(c.x) < 0.05 and c.y < 0.0, [LA.below(1.230), LA.above(1.440)])
	out["shawl"] = ("spitter_rag", 0.016, lambda c: abs(c.x) < 0.25 and (c.y > -0.02 or c.z > 1.44), [LA.below(1.240), LA.above(1.490)])
	out["hip_wrap"] = ("spitter_rag", 0.008, ARMS_OFF, [LA.below(0.845), LA.above(1.000)])
	out["belt"] = ("spitter_wrap", 0.016, ARMS_OFF, [LA.below(0.968), LA.above(1.004)])
	for s, tag in ((1.0, "l"), (-1.0, "r")):
		out[f"wrap_{tag}"] = ("spitter_wrap", 0.008, LA.is_arm(s, 0.30),
			[LA.arm_plane(PM.ELBOW, PM.WRIST, 0.10, s, False, None), LA.arm_plane(PM.ELBOW, PM.WRIST, 0.97, s, True, None)])
	out["shins"] = ("spitter_wrap", 0.009, ARMS_OFF, [LA.below(0.085), LA.above(0.460)])
	return out


def chieftain_parts():
	out = {}
	out["hip_wrap"] = ("chieftain_leather", 0.008, ARMS_OFF, [LA.below(0.845), LA.above(1.000)])
	out["belt"] = ("chieftain_leather", 0.022, ARMS_OFF, [LA.below(0.945), LA.above(1.010)])
	brow, n = cap_cut()
	out["helmet"] = ("chieftain_bone", 0.018, lambda c: c.z > 1.50, [(brow, -n, None)])
	out["helmet_band"] = ("chieftain_leather", 0.024, lambda c: c.z > 1.50, [(brow, -n, None), (brow + n * 0.026, n, None)])
	face = lambda c: c.z > 1.50 and c.y < -0.035
	out["face_paint"] = ("chieftain_paint", 0.0022, face, [LA.below(1.626), LA.above(1.651)])
	out["beard"] = ("chieftain_hair", 0.009, lambda c: c.z > 1.50 and c.y < -0.005, [LA.below(1.548), LA.above(1.610)])
	out["hair_back"] = ("chieftain_hair", 0.014, lambda c: c.z > 1.50 and c.y > 0.012, [LA.below(1.560), LA.above(1.700)])
	out["mantle"] = ("chieftain_fur", 0.034, None, [LA.below(1.355), LA.above(1.500), (V(0.275, 0, 0), V(1, 0, 0), None), (V(-0.275, 0, 0), V(-1, 0, 0), None)])
	out["chest_plate"] = ("chieftain_rust", 0.020, lambda c: abs(c.x) < 0.22 and c.y < 0.035, [LA.below(1.060), LA.above(1.392)])
	out["plate_strap"] = ("chieftain_leather", 0.012, lambda c: abs(c.x) < 0.22, [LA.below(1.105), LA.above(1.150)])
	s = 1.0
	out["shoulder_plate"] = ("chieftain_rust", 0.034, None,
		[(V(0.135 * s, 0, 0), V(-s, 0, 0), None), LA.arm_plane(PM.SHOULDER, PM.ELBOW, 0.42, s, True, None), LA.above(1.49)])
	for s, tag in ((1.0, "l"), (-1.0, "r")):
		out[f"bracer_{tag}"] = ("chieftain_leather", 0.016, LA.is_arm(s, 0.30),
			[LA.arm_plane(PM.ELBOW, PM.WRIST, 0.40, s, False, None), LA.arm_plane(PM.ELBOW, PM.WRIST, 0.95, s, True, None)])
		for k, (a, b) in enumerate(((0.44, 0.53), (0.60, 0.69))):
			out[f"paint_{tag}{k}"] = ("chieftain_paint", 0.0022, LA.is_arm(s),
				[LA.arm_plane(PM.SHOULDER, PM.ELBOW, a, s, False, None), LA.arm_plane(PM.SHOULDER, PM.ELBOW, b, s, True, None)])
	out["boots"] = ("chieftain_leather", 0.014, ARMS_OFF, [LA.above(0.430)])
	out["boot_cuff"] = ("chieftain_fur", 0.026, ARMS_OFF, [LA.below(0.385), LA.above(0.450)])
	return out


def mesh_object(name, verts, faces, mat, bone):
	"""A mesh of plain faces, every vertex on one bone, box-projected at the armor's texel size."""
	me = bpy.data.meshes.new(name)
	me.from_pydata([tuple(v) for v in verts], [], faces)
	me.update()
	bm = bmesh.new()
	bm.from_mesh(me)
	bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
	uv = bm.loops.layers.uv.verify()
	for f in bm.faces:
		n = f.normal
		ax = max(range(3), key=lambda i: abs(n[i]))
		for loop in f.loops:
			c = loop.vert.co
			u, v = ((c.y, c.z), (c.x, c.z), (c.x, c.y))[ax]
			loop[uv].uv = (u / LA.TILE_METERS, v / LA.TILE_METERS)
	bm.to_mesh(me)
	bm.free()
	ob = bpy.data.objects.new(name, me)
	bpy.context.scene.collection.objects.link(ob)
	me.materials.append(mat)
	ob.vertex_groups.new(name=bone).add(list(range(len(verts))), 1.0, "REPLACE")
	return ob



class Bag:
	"""Loose pieces by (material, bone): each becomes one mesh, every vertex on that bone."""
	def __init__(self):
		self.d = {}

	def __call__(self, mat, bone):
		return self.d.setdefault((mat, bone), ([], []))

	def objects(self, mats):
		return [mesh_object(f"{m}_{b}", v, f, mats[m], b) for (m, b), (v, f) in self.d.items() if f]


def tube(vf, pts, radii, sides=4):
	"""A closed tube along pts; a radius is a number or (across, deep). Its section's first axis leans to +X."""
	verts, faces = vf
	b = len(verts)
	n = len(pts)
	for i, p in enumerate(pts):
		t = (pts[min(i + 1, n - 1)] - pts[max(i - 1, 0)]).normalized()
		u = Vector((1, 0, 0)) - t * t.x
		if u.length < 0.2:
			u = Vector((0, 1, 0)) - t * t.y
		u.normalize()
		w = t.cross(u)
		ru, rw = radii[i] if isinstance(radii[i], tuple) else (radii[i], radii[i])
		for k in range(sides):
			a = (k + 0.5) * 2.0 * math.pi / sides
			verts.append(p + u * (math.cos(a) * ru) + w * (math.sin(a) * rw))
	for i in range(n - 1):
		for k in range(sides):
			a0, a1 = b + i * sides + k, b + i * sides + (k + 1) % sides
			faces.append((a0, a1, a1 + sides, a0 + sides))
	faces.append(tuple(b + k for k in reversed(range(sides))))
	faces.append(tuple(b + (n - 1) * sides + k for k in range(sides)))


def spike(vf, base, d, length, r, sides=4, bend=None):
	d = d.normalized()
	tip = base + d * length + (bend or Vector())
	mid = base + d * (length * 0.5) + (bend or Vector()) * 0.3
	tube(vf, [base - d * (r * 0.5), mid, tip], [r, r * 0.6, r * 0.06], sides)


def ray_out(tree, z, th, y0=0.0):
	"""The skin seen from the body's own axis at height z, looking out at th degrees (0 = straight back, 180 = front)."""
	a = math.radians(th)
	d = Vector((math.sin(a), math.cos(a), 0.0))
	hit = tree.ray_cast(Vector((0.0, y0, z)), d, 1.0)[0]
	if hit is None:
		raise RuntimeError(f"no skin at z {z} angle {th}")
	return hit, d


def surface_bar(vf, tree, z0, z1, th0, th1, lift, r0, r1, n=6, sides=4):
	pts, radii = [], []
	for i in range(n):
		t = i / (n - 1)
		hit, d = ray_out(tree, z0 + (z1 - z0) * t, th0 + (th1 - th0) * t)
		pts.append(hit + d * lift)
		a, b = (r0, r1)
		radii.append(tuple(x + (y - x) * t for x, y in zip(a, b)) if isinstance(a, tuple) else a + (b - a) * t)
	tube(vf, pts, radii, sides)
	return pts


def torso_bone(z):
	return "chest" if z > 1.22 else "spine_02" if z > 1.12 else "spine_01"


def skirt(bag, rng, tree, mat, top, count, lengths, gap, arc=(-180.0, 180.0), low=0.90):
	"""Torn strips hanging from the belt round the hips (or over an arc of them), each a thin slab ending in a point. A strip
	in front of or behind a leg rides that thigh, the middle ones the hips."""
	span = (arc[1] - arc[0]) / count
	for i in range(count):
		th0 = arc[0] + i * span - span * 0.06
		th1 = arc[0] + (i + 1) * span + span * 0.06
		length = rng.uniform(*lengths)
		cols = []
		for th in (th0, th1):
			h0, d = ray_out(tree, top, th)
			h1, _ = ray_out(tree, low, th)
			r_top = Vector((h0.x, h0.y)).length + gap
			cols.append((d, r_top, max(r_top, Vector((h1.x, h1.y)).length + gap)))
		mid = (cols[0][0] + cols[1][0]).normalized()
		x = mid.x * cols[0][2]
		bone = "hips" if abs(x) < 0.055 else ("thigh_l" if x > 0 else "thigh_r")
		verts, faces = bag(mat, bone)
		b = len(verts)
		for j, z in enumerate((top, top - length * 0.5, top - length * 0.85)):
			for d, r_top, r_hang in cols:
				r = r_top if j == 0 else r_hang + 0.006 * j
				verts.append(Vector((d.x * r, d.y * r, z)))
				verts.append(Vector((d.x * (r - 0.006), d.y * (r - 0.006), z)))
		r = (cols[0][2] + cols[1][2]) / 2 + 0.014
		sway = rng.uniform(-0.3, 0.3) * math.radians(span)
		tip_d = Vector((mid.x * math.cos(sway) - mid.y * math.sin(sway), mid.x * math.sin(sway) + mid.y * math.cos(sway), 0.0))
		verts.append(Vector((tip_d.x * r, tip_d.y * r, top - length)))
		tip = len(verts) - 1
		for j in range(2):
			o = b + j * 4
			faces += [(o, o + 2, o + 6, o + 4), (o + 1, o + 5, o + 7, o + 3), (o, o + 4, o + 5, o + 1), (o + 2, o + 3, o + 7, o + 6)]
		o = b + 8
		faces += [(o, o + 2, tip), (o + 3, o + 1, tip), (o + 1, o, tip), (o + 2, o + 3, tip), (b, b + 1, b + 3, b + 2)]


def flap(name, rng, tree, front, mat, width, top, strips):
	"""A torn cloth flap hanging from the belt: strips side by side, each a thin closed slab ending in a point, each its own
	length. It hangs just clear of the body at the top and falls straight down."""
	sy = -1.0 if front else 1.0
	verts, faces = [], []
	w = width / strips
	for i in range(strips):
		x0, x1 = -width / 2 + i * w, -width / 2 + (i + 1) * w
		mid = 1.0 - abs((i + 0.5) / strips - 0.5) * 2.0            # longer in the middle
		length = (0.16 + 0.20 * mid) * rng.uniform(0.75, 1.15)
		rows = []
		for z in (top, top - length * 0.55, top - length * 0.88):
			ys = []
			for x in (x0, x1):
				hit = tree.ray_cast(Vector((x, sy * 0.6, max(z, 0.87))), Vector((0, -sy, 0)), 1.0)[0]
				ys.append((hit.y if hit else sy * 0.10) + sy * 0.014)
			rows.append((z, ys))
		y_hang = [min(r[1][k] * sy for r in rows[:1]) * sy for k in (0, 1)]      # below the belt it hangs from where it left the body
		b = len(verts)
		for j, (z, ys) in enumerate(rows):
			for k, x in enumerate((x0, x1)):
				y = ys[k] if j == 0 else (y_hang[k] * sy + 0.004 * j) * sy if (y_hang[k] * sy + 0.004 * j) > ys[k] * sy else ys[k]
				verts.append(Vector((x, y, z)))
				verts.append(Vector((x, y - sy * 0.006, z)))                 # the slab's inner side
		tip_x = (x0 + x1) / 2 + rng.uniform(-0.3, 0.3) * w
		tip_y = verts[b + 8].y
		verts.append(Vector((tip_x, tip_y, top - length)))
		tip = len(verts) - 1
		for j in range(2):
			o = b + j * 4
			faces += [(o, o + 2, o + 6, o + 4), (o + 1, o + 5, o + 7, o + 3), (o, o + 4, o + 5, o + 1), (o + 2, o + 3, o + 7, o + 6)]
		o = b + 8
		faces += [(o, o + 2, tip), (o + 3, o + 1, tip), (o + 1, o, tip), (o + 2, o + 3, tip), (b, b + 1, b + 3, b + 2)]
	return mesh_object(name, verts, faces, mat, "hips")



def hair_locks(vf, rng, tree, count=64, lengths=(0.13, 0.30), back_only=False):
	"""Scraggy hair: tapering three-sided locks rooted all over the scalp, leaving it along the skin and then hanging."""
	verts, faces = vf
	made = 0
	tries = 0
	while made < count and tries < count * 20:
		tries += 1
		az = rng.uniform(-math.pi, math.pi)                    # 0 = the back of the head, +-pi = the front
		el = math.radians(rng.uniform(-12.0, 80.0))
		frontness = abs(az) / math.pi
		if back_only and (frontness > 0.5 or el > math.radians(25.0)):
			continue
		if frontness > 0.62 and el < math.radians(34.0 + 20.0 * (frontness - 0.62) / 0.38):
			continue                                               # the face stays clear below the hairline
		d = Vector((math.sin(az) * math.cos(el), math.cos(az) * math.cos(el), math.sin(el)))
		hit, normal, _, _ = tree.ray_cast(HEAD_C + d * 0.5, -d, 0.6)
		if hit is None or hit.z < 1.575:
			continue
		length = rng.uniform(*lengths) * (0.6 if frontness > 0.62 else 1.0)
		wide = rng.uniform(0.016, 0.028)
		out = Vector((normal.x, normal.y, 0.0))
		out = out.normalized() if out.length > 1e-4 else Vector((0, 1, 0))
		side = Vector((-out.y, out.x, 0.0))
		sway = side * rng.uniform(-0.35, 0.35)
		p = hit + normal * 0.006
		b = len(verts)
		steps = 3
		for j in range(steps):
			t = j / steps
			r = wide * (1.0 - 0.55 * t)
			for k in range(3):
				a = k * 2.0 * math.pi / 3.0
				verts.append(p + side * (math.cos(a) * r) + (out * 0.6 + Vector((0, 0, 0.4))) * (math.sin(a) * r * 0.6))
			step = (out * (0.30 - 0.28 * t) + Vector((0, 0, -0.60 - 0.40 * t)) + sway * (0.3 + 0.6 * t)).normalized()
			p = p + step * (length / steps)
			near, n2, _, dist = tree.find_nearest(p)               # never into the neck or the shoulders
			if near is not None and dist < 0.012:
				p = near + n2 * 0.012
		verts.append(p)
		tip = len(verts) - 1
		for j in range(steps - 1):
			for k in range(3):
				a0, a1 = b + j * 3 + k, b + j * 3 + (k + 1) % 3
				faces.append((a0, a1, a1 + 3, a0 + 3))
		o = b + (steps - 1) * 3
		faces += [(o + k, o + (k + 1) % 3, tip) for k in range(3)]
		faces.append((b, b + 2, b + 1))
		made += 1


def scav_extras(bag, rng, tree, mats):
	obs = [flap("flap_front", rng, tree, True, mats["scav_rag"], 0.200, 0.990, 6),
		flap("flap_back", rng, tree, False, mats["scav_rag"], 0.210, 0.990, 6)]
	hair_locks(bag("scav_hair", "head"), rng, tree)
	return obs


def boneback_extras(bag, rng, tree, mats):
	bone = "boneback_bone"
	hair_locks(bag("boneback_hair", "head"), rng, tree, count=70, lengths=(0.14, 0.32))
	# the torn loincloth: brown rags all round, red ones over them in front and on the hips
	skirt(bag, rng, tree, "boneback_rag", 0.990, 16, (0.22, 0.40), 0.014)
	skirt(bag, rng, tree, "boneback_red", 0.992, 3, (0.30, 0.46), 0.024, arc=(160.0, 200.0))
	skirt(bag, rng, tree, "boneback_red", 0.992, 2, (0.20, 0.30), 0.024, arc=(70.0, 110.0))
	skirt(bag, rng, tree, "boneback_red", 0.992, 2, (0.20, 0.30), 0.024, arc=(-110.0, -70.0))
	# the backbone: a block and a spine on every vertebra
	z = 1.075
	while z < 1.47:
		hit, d = ray_out(tree, z, 0.0)
		vf = bag(bone, torso_bone(z))
		c = hit + d * 0.016
		tube(vf, [c - Vector((0, 0, 0.019)), c + Vector((0, 0, 0.019))], [(0.024, 0.017), (0.020, 0.015)], 6)
		spike(vf, c + d * 0.006, Vector((0, 1, 0.45)), 0.050 + 0.045 * math.sin((z - 1.07) * 7.5), 0.014)
		z += 0.046
	# the ribcage on the back: curved ribs from the backbone round to the sides, each ending in a spur
	for i, z in enumerate((1.150, 1.205, 1.260, 1.315, 1.370)):
		for s in (1.0, -1.0):
			vf = bag(bone, torso_bone(z))
			reach = 64.0 - 5.0 * abs(i - 2)
			pts = surface_bar(vf, tree, z + 0.012, z - 0.030, 7.0 * s, reach * s, 0.020, 0.015, 0.010, n=6)
			spike(vf, pts[-1], (pts[-1] - pts[-2]) + Vector((0, 0.01, -0.01)), 0.060, 0.010)
	# rib bones lashed across the chest
	for i, z in enumerate((1.345, 1.285, 1.225)):
		for s in (1.0, -1.0):
			vf = bag(bone, torso_bone(z))
			surface_bar(vf, tree, z, z - 0.045, (180.0 - 9.0) * s, (180.0 - 56.0 + 5.0 * i) * s, 0.012, 0.011, 0.007, n=5)
	# spikes on the shoulder pads
	for s, tag in ((1.0, "l"), (-1.0, "r")):
		vf = bag(bone, f"clavicle_{tag}")
		for k, (x, y, up, ln) in enumerate(((0.150, -0.030, 0.5, 0.085), (0.185, 0.035, 0.8, 0.110), (0.215, -0.020, 1.4, 0.095),
				(0.235, 0.040, 1.8, 0.080), (0.165, 0.080, 0.4, 0.075))):
			hit = tree.ray_cast(Vector((x * s, y, 1.80)), Vector((0, 0, -1)), 1.0)[0]
			if hit is None:
				continue
			spike(vf, hit + Vector((0, 0, 0.020)), Vector((up * s * 0.6, y * 4.0, 1.0)), ln, 0.016)
	# bone splints on the forearm wraps
	for s, tag in ((1.0, "l"), (-1.0, "r")):
		vf = bag(bone, f"forearm_{tag}")
		e, w = LA.side(PM.ELBOW, s), LA.side(PM.WRIST, s)
		for off in (Vector((0, 0.045, 0.02)), Vector((0, -0.01, 0.055))):
			tube(vf, [e.lerp(w, 0.30) + off, e.lerp(w, 0.62) + off * 0.9, e.lerp(w, 0.90) + off * 0.75], [0.010, 0.012, 0.006], 4)
	# the beast-skull mask over the face
	vf = bag(bone, "head")
	path = [V(0, -0.098, 1.752), V(0, -0.124, 1.705), V(0, -0.142, 1.655), V(0, -0.160, 1.600), V(0, -0.178, 1.545), V(0, -0.188, 1.505)]
	tube(vf, path, [(0.062, 0.024), (0.092, 0.036), (0.084, 0.036), (0.056, 0.030), (0.032, 0.020), (0.010, 0.006)], 6)
	for s in (1.0, -1.0):
		spike(vf, V(0.064 * s, -0.105, 1.735), V(0.55 * s, 0.35, 1.0), 0.130, 0.020)          # horns
		spike(vf, V(0.084 * s, -0.115, 1.690), V(1.0 * s, 0.5, 0.25), 0.070, 0.016)           # cheek spurs
		for k in range(3):
			spike(vf, V((0.014 + 0.014 * k) * s, -0.160 - 0.006 * k, 1.585 - 0.028 * k), V(0.25 * s, 0.35, -1.0), 0.030, 0.006, 3)   # teeth
		dk = bag("boneback_dark", "head")
		tube(dk, [V(0.040 * s, -0.168, 1.668), V(0.040 * s, -0.182, 1.664)], [(0.020, 0.015), (0.016, 0.011)], 5)      # eye sockets
	spike(vf, V(0, -0.098, 1.752), V(0, 0.3, 1.0), 0.080, 0.018)
	return []


def howler_extras(bag, rng, tree, mats):
	hide, fur, horn = "howler_hide", "howler_fur", "howler_horn"
	# the hood's point, falling back from the crown, and a ruff of fur round the face opening
	hv = bag(hide, "head")
	tube(hv, [V(0, 0.080, 1.742), V(0, 0.122, 1.700), V(0, 0.140, 1.645), V(0, 0.140, 1.585)],
		[(0.040, 0.034), (0.030, 0.026), (0.018, 0.016), (0.004, 0.004)], 6)
	fv = bag(fur, "head")
	for k in range(22):
		a = 2.0 * math.pi * k / 22.0
		x, z = 0.078 * math.sin(a), 1.615 + 0.100 * math.cos(a)
		hit = tree.ray_cast(Vector((x, -0.40, z)), Vector((0, 1, 0)), 1.0)[0]
		if hit is None:
			continue
		out = Vector((math.sin(a), 0.0, math.cos(a)))
		spike(fv, hit + Vector((0, 0.010, 0)) + out * 0.012, out * 1.4 + Vector((0, -0.35, 0)), rng.uniform(0.016, 0.024), 0.016, 4)
	# fur tufts hanging from the mantle's lower edge
	mv = bag(fur, "chest")
	for k in range(28):
		th = -180.0 + 360.0 * k / 28.0 + rng.uniform(-3, 3)
		hit, d = ray_out(tree, 1.312, th)
		if abs(hit.x) > 0.26:
			continue
		spike(mv, hit + d * 0.030, d * 0.45 + Vector((0, 0, -1.0)), rng.uniform(0.050, 0.085), 0.020, 3)
	# lacing down the vest's front
	lv = bag("howler_rope", "chest")
	for z in (1.30, 1.24, 1.18):
		for s in (1.0, -1.0):
			a, d = ray_out(tree, z, 180.0 - 9.0 * s)
			b, _ = ray_out(tree, z - 0.045, 180.0 + 9.0 * s)
			tube(lv, [a + d * 0.016, b + d * 0.016], [0.004, 0.004], 4)
	# torn hide strips round the hips, longer at the back
	skirt(bag, rng, tree, "howler_hide_dark", 0.985, 12, (0.18, 0.30), 0.014)
	skirt(bag, rng, tree, hide, 0.990, 5, (0.26, 0.38), 0.022, arc=(-40.0, 40.0))
	# the calling horn on a cord at the left hip: a curved, tapering horn with a dark mouthpiece and a rim at the bell
	hit, d = ray_out(tree, 0.955, 120.0)
	cv = bag("howler_rope", "hips")
	p0 = hit + d * 0.022
	tube(cv, [p0, p0 + Vector((0.010, -0.006, -0.040))], [0.005, 0.005], 4)
	hb = bag(horn, "hips")
	top = p0 + Vector((0.012, -0.008, -0.045))
	pts = [top + Vector((0.000, -0.090, 0.010)), top + Vector((0.010, -0.040, -0.010)), top + Vector((0.026, 0.010, -0.030)),
		top + Vector((0.034, 0.060, -0.060)), top + Vector((0.030, 0.100, -0.105)), top + Vector((0.018, 0.120, -0.150))]
	tube(hb, pts, [0.008, 0.014, 0.020, 0.026, 0.032, 0.040], 6)
	tube(bag("howler_paint", "hips"), [pts[0] + Vector((0, -0.012, 0.002)), pts[0] + Vector((0, 0.004, 0))], [0.0075, 0.0085], 6)
	tube(bag("howler_wrap", "hips"), [pts[-1] + Vector((0, 0.003, 0.010)), pts[-1] + Vector((0, -0.004, -0.010))], [0.046, 0.046], 6)
	return []


def rager_extras(bag, rng, tree, mats):
	iron, leather = "rager_iron", "rager_leather"
	# the mohawk: a ridge of stiff locks from the brow to the nape, tallest over the crown, swept back
	hv = bag("rager_hair", "head")
	for k in range(15):
		t = k / 14.0
		y = -0.085 + 0.190 * t
		for x in (-0.012, 0.012):
			hit = tree.ray_cast(Vector((x, y, 2.0)), Vector((0, 0, -1)), 1.0)[0]
			if hit is None or hit.z < 1.62:
				continue
			ln = (0.040 + 0.085 * math.sin(math.pi * min(1.0, t * 1.15))) * rng.uniform(0.85, 1.1)
			spike(hv, hit - Vector((0, 0, 0.006)), Vector((x * 3.0, 0.45 + 0.6 * t, 1.0)), ln, 0.016, 4)
	# the harness: a strap from the right shoulder to the left hip, a ring where it crosses the belt, on chest and back
	for th0, th1 in ((180.0 + 26.0, 180.0 - 40.0), (-26.0, 40.0)):
		for z0, z1, n in ((1.46, 1.25, 5), (1.25, 1.03, 5)):
			t0 = th0 + (th1 - th0) * (1.46 - z0) / 0.43
			t1 = th0 + (th1 - th0) * (1.46 - z1) / 0.43
			surface_bar(bag(leather, torso_bone((z0 + z1) / 2)), tree, z0, z1, t0, t1, 0.016, (0.026, 0.006), (0.026, 0.006), n=n)
	# studs on the strap and the pauldron's spikes and rim
	sv = bag(iron, "chest")
	for k in range(5):
		z = 1.42 - 0.075 * k
		th = 180.0 + 26.0 - 66.0 * (1.46 - z) / 0.43
		hit, d = ray_out(tree, z, th)
		tube(sv, [hit + d * 0.020, hit + d * 0.034], [0.010, 0.006], 4)
	pv = bag(iron, "clavicle_l")
	for k, (x, y, up, ln) in enumerate(((0.165, -0.040, 0.7, 0.070), (0.195, 0.010, 1.0, 0.095), (0.215, 0.060, 1.2, 0.075), (0.235, -0.010, 1.6, 0.065))):
		hit = tree.ray_cast(Vector((x, y, 1.90)), Vector((0, 0, -1)), 1.0)[0]
		if hit is None:
			continue
		spike(pv, hit + Vector((0, 0, 0.040)), Vector((up * 0.6, y * 3.0, 1.0)), ln, 0.020, 4)
	# iron studs on both bracers
	for s, tag in ((1.0, "l"), (-1.0, "r")):
		bv = bag(iron, f"forearm_{tag}")
		e, w = LA.side(PM.ELBOW, s), LA.side(PM.WRIST, s)
		for t in (0.50, 0.68, 0.86):
			c = e.lerp(w, t)
			for off in (Vector((0.0, 0.040, 0.020)), Vector((0.0, -0.010, 0.050))):
				tube(bv, [c + off * 0.95, c + off * 1.25], [0.009, 0.005], 4)
	# a bone fetish hanging from the belt and the fur loincloth, front and back, plus iron rings on the belt
	skirt(bag, rng, tree, "rager_fur", 0.975, 10, (0.20, 0.32), 0.026, arc=(130.0, 230.0))
	skirt(bag, rng, tree, "rager_fur", 0.975, 8, (0.18, 0.28), 0.026, arc=(-50.0, 50.0))
	hit, d = ray_out(tree, 0.960, 180.0)
	tube(bag(iron, "hips"), [hit + d * 0.030, hit + d * 0.046], [(0.040, 0.034), (0.034, 0.028)], 6)
	bv = bag("rager_bone", "hips")
	for k in range(4):
		hit, d = ray_out(tree, 0.950, 140.0 - 8.0 * k)
		p = hit + d * 0.034
		tube(bv, [p, p + Vector((0, 0, -0.05)) + d * 0.008, p + Vector((0, 0, -0.095))], [0.012, 0.010, 0.004], 4)
	return []


def blob(vf, c, r, stretch=Vector((0, 0, 1)), sides=6):
	"""A rounded lump: a short tube pinched at both ends."""
	d = stretch.normalized()
	tube(vf, [c - d * r * 0.95, c - d * r * 0.55, c, c + d * r * 0.55, c + d * r * 0.95], [r * 0.25, r * 0.85, r, r * 0.85, r * 0.25], sides)


def slinger_extras(bag, rng, tree, mats):
	hair_locks(bag("slinger_hair", "head"), rng, tree, count=26, lengths=(0.08, 0.16), back_only=True)
	fv = bag("slinger_feather", "head")
	for k, (x, ln) in enumerate(((0.070, 0.15), (0.082, 0.12), (0.060, 0.11))):
		hit = tree.ray_cast(Vector((x, 0.03 + 0.02 * k, 2.0)), Vector((0, 0, -1)), 1.0)[0]
		if hit is not None:
			tube(fv, [hit + Vector((0, 0, 0.010)), hit + Vector((0.020, 0.06, 0.08)) * (ln / 0.12), hit + Vector((0.030, 0.10, 0.12)) * (ln / 0.12)],
				[(0.006, 0.018), (0.004, 0.020), (0.002, 0.004)], 4)
	for th0, th1 in ((180.0 - 30.0, 180.0 + 40.0), (30.0, -40.0)):           # bandolier, right shoulder to left hip
		surface_bar(bag("slinger_cord", "chest"), tree, 1.44, 1.06, th0, th1, 0.018, (0.020, 0.006), (0.020, 0.006), n=7)
	hit, d = ray_out(tree, 0.94, -110.0)                                   # stone pouch on the right hip, stones on top
	pv = bag("slinger_hide", "hips")
	c = hit + d * 0.048 + Vector((0, 0, -0.04))
	blob(pv, c, 0.050, Vector((0, 0, 1)))
	sv = bag("slinger_stone", "hips")
	for k in range(4):
		blob(sv, c + Vector((rng.uniform(-0.02, 0.02), rng.uniform(-0.02, 0.02), 0.045 + 0.01 * (k % 2))), 0.016)
	hv = bag("slinger_cord", "hand_r")                                    # the sling: two cords from the fist and a cradle
	w = LA.side(PM.WRIST, -1.0)
	tube(hv, [w + Vector((-0.02, -0.06, -0.03)), w + Vector((-0.03, -0.05, -0.20)), w + Vector((-0.02, -0.03, -0.34))], [0.004, 0.004, 0.004], 4)
	blob(bag("slinger_hide", "hand_r"), w + Vector((-0.02, -0.03, -0.37)), 0.022, Vector((0, 1, 0)))
	skirt(bag, rng, tree, "slinger_cloth", 0.985, 10, (0.16, 0.26), 0.014)
	return []


def slasher_extras(bag, rng, tree, mats):
	hair_locks(bag("slasher_hair", "head"), rng, tree, count=30, lengths=(0.10, 0.20))
	for s, tag in ((1.0, "l"), (-1.0, "r")):                              # a long blade on top of each forearm, out past the fist
		bv = bag("slasher_blade", f"forearm_{tag}")
		e, w = LA.side(PM.ELBOW, s), LA.side(PM.WRIST, s)
		d = (w - e).normalized()
		up = Vector((0, 0, 1)) - d * d.z
		up.normalize()
		root = e.lerp(w, 0.25) + up * 0.040
		tip = w + d * 0.30 + up * 0.035
		tube(bv, [root, root.lerp(tip, 0.5) + up * 0.012, tip], [(0.006, 0.026), (0.005, 0.030), (0.002, 0.004)], 4)
		sv = bag("slasher_strap", f"forearm_{tag}")
		for t in (0.40, 0.75):
			c = e.lerp(w, t)
			tube(sv, [c - d * 0.012, c + d * 0.012], [0.050, 0.050], 6)
	pv = bag("slasher_paint", "chest")                                    # three pale slashes across the chest
	for k in range(3):
		th = 180.0 - 30.0 + 22.0 * k
		surface_bar(pv, tree, 1.40 - 0.03 * k, 1.20 - 0.03 * k, th, th + 26.0, 0.006, (0.012, 0.003), (0.004, 0.003), n=5)
	skirt(bag, rng, tree, "slasher_cloth", 0.985, 10, (0.20, 0.32), 0.014)
	skirt(bag, rng, tree, "slasher_red", 0.988, 2, (0.30, 0.40), 0.022, arc=(165.0, 195.0))
	return []


def mangler_extras(bag, rng, tree, mats):
	iv = bag("mangler_iron", "head")                                      # the cage: bars over the crown and down the face
	for x in (-0.06, -0.02, 0.02, 0.06):
		pts = []
		for k in range(7):
			a = math.radians(-20.0 + 170.0 * k / 6.0)                        # brow to the back of the head over the top
			d = Vector((0.0, -math.cos(a), math.sin(a)))
			hit = tree.ray_cast(HEAD_C + Vector((x, 0, 0.02)) + d * 0.5, -d, 0.6)[0]
			if hit is not None:
				pts.append(hit + d * 0.030)
		if len(pts) >= 3:
			tube(iv, pts, [0.007] * len(pts), 4)
	tube(iv, [V(0.10, -0.05, 1.700), V(0.0, -0.13, 1.705), V(-0.10, -0.05, 1.700)], [0.008, 0.008, 0.008], 4)
	tube(iv, [V(0.09, -0.05, 1.560), V(0.0, -0.13, 1.565), V(-0.09, -0.05, 1.560)], [0.008, 0.008, 0.008], 4)
	for s, tag in ((1.0, "l"), (-1.0, "r")):                              # chain coiled round each forearm
		cv = bag("mangler_iron", f"forearm_{tag}")
		e, w = LA.side(PM.ELBOW, s), LA.side(PM.WRIST, s)
		d = (w - e).normalized()
		u = Vector((0, 0, 1)) - d * d.z
		u.normalize()
		v = d.cross(u)
		for k in range(14):
			t = 0.25 + 0.55 * k / 13.0
			a = k * 1.9
			c = e.lerp(w, t) + (u * math.cos(a) + v * math.sin(a)) * 0.052
			tube(cv, [c - d * 0.010, c + d * 0.010], [(0.010, 0.006), (0.010, 0.006)], 4)
	hit, d = ray_out(tree, 0.96, 110.0)                                   # a meat hook on the belt
	hv = bag("mangler_rust", "hips")
	p = hit + d * 0.034
	tube(hv, [p, p + Vector((0, 0, -0.08)), p + Vector((0, -0.02, -0.14)) + d * 0.02, p + Vector((0, -0.05, -0.12)) + d * 0.04, p + Vector((0, -0.06, -0.08)) + d * 0.03],
		[0.010, 0.010, 0.009, 0.007, 0.002], 4)
	return []


def spitter_extras(bag, rng, tree, mats):
	sv = bag("spitter_sac", "neck")                                       # swollen sacs on the throat
	for x, z, r in ((0.030, 1.505, 0.028), (-0.034, 1.495, 0.024), (0.0, 1.475, 0.022)):
		hit = tree.ray_cast(Vector((x, -0.5, z)), Vector((0, 1, 0)), 1.0)[0]
		if hit is not None:
			blob(sv, hit + Vector((0, -r * 0.4, 0)), r, Vector((0, 0, 1)))
	bk = bag("spitter_sac", "chest")                                      # and a cluster on the upper back
	for k in range(6):
		th = rng.uniform(-35.0, 35.0)
		z = rng.uniform(1.30, 1.44)
		hit, d = ray_out(tree, z, th)
		blob(bk, hit + d * 0.012, rng.uniform(0.026, 0.044), d)
	jv = bag("spitter_bone", "head")                                      # a bone jaw guard
	tube(jv, [V(0.068, -0.040, 1.560), V(0.040, -0.098, 1.536), V(0.0, -0.112, 1.530), V(-0.040, -0.098, 1.536), V(-0.068, -0.040, 1.560)],
		[0.010, 0.012, 0.013, 0.012, 0.010], 4)
	skirt(bag, rng, tree, "spitter_rag", 0.985, 12, (0.18, 0.34), 0.014)
	return []


def chieftain_extras(bag, rng, tree, mats):
	bone, rust, leather = "chieftain_bone", "chieftain_rust", "chieftain_leather"
	hair_locks(bag("chieftain_hair", "head"), rng, tree, count=40, lengths=(0.10, 0.20), back_only=True)
	# the helmet's crest: bone plates swept back, a tall middle row and a lower one each side
	vf = bag(bone, "head")
	for row, (x, n, ln) in enumerate(((0.0, 8, 0.115), (0.050, 6, 0.085), (-0.050, 6, 0.085), (0.088, 4, 0.065), (-0.088, 4, 0.065))):
		for k in range(n):
			y = -0.085 + 0.175 * k / max(1, n - 1)
			hit = tree.ray_cast(Vector((x, y, 2.0)), Vector((0, 0, -1)), 1.0)[0]
			if hit is None or hit.z < 1.66:
				continue
			spike(vf, hit + Vector((0, 0, 0.014)), Vector((x * 4.0, 0.55, 1.0)), ln * rng.uniform(0.85, 1.1), 0.021, 4)
	for s in (1.0, -1.0):                                                               # cheek guards
		tube(vf, [V(0.084 * s, -0.050, 1.690), V(0.088 * s, -0.062, 1.635), V(0.078 * s, -0.074, 1.585)], [(0.010, 0.034), (0.010, 0.030), (0.008, 0.014)], 4)
	# beard locks under the chin and the braid by the right ear
	hv = bag("chieftain_hair", "head")
	for k in range(7):
		x = -0.045 + 0.015 * k
		spike(hv, V(x, -0.085 + 0.012 * abs(k - 3) * 0.5, 1.560), V(x * 1.5, -0.25, -1.0), rng.uniform(0.045, 0.075), 0.014, 3)
	pts, radii = [], []
	for k in range(9):
		t = k / 8.0
		pts.append(V(-0.082 - 0.012 * math.sin(t * 3.0), -0.040 - 0.075 * t, 1.610 - 0.235 * t))
		radii.append(0.017 if k % 2 == 0 else 0.012)
	radii[-2], radii[-1] = 0.009, 0.015
	tube(hv, pts, radii, 5)
	# tufts round the fur mantle's lower edge and over the shoulders
	fv = bag("chieftain_fur", "chest")
	for k in range(30):
		th = -180.0 + 12.0 * k + rng.uniform(-3, 3)
		hit, d = ray_out(tree, 1.368, th)
		if abs(hit.x) > 0.30:
			continue
		spike(fv, hit + d * 0.026, d * 0.5 + Vector((0, 0, -1.0)), rng.uniform(0.055, 0.090), 0.022, 3)
		hit2, _ = ray_out(tree, 1.425, th + 6.0)
		if abs(hit2.x) < 0.30:
			spike(fv, hit2 + d * 0.036, d * 0.9 + Vector((0, 0, -0.7)), rng.uniform(0.045, 0.070), 0.020, 3)
	# the claw marks on the chest plate
	pv = bag("chieftain_paint", "chest")
	for k in range(3):
		th = 180.0 - 17.0 + 13.0 * k
		surface_bar(pv, tree, 1.345 - 0.012 * k, 1.205 - 0.012 * k, th, th + 11.0, 0.0225, (0.019, 0.005), (0.004, 0.004), n=5)
	# rivets down the plate's edges
	rv = bag(leather, "chest")
	for z in (1.37, 1.30, 1.23):
		for s in (1.0, -1.0):
			hit, d = ray_out(tree, z, (180.0 - 44.0) * s)
			tube(rv, [hit + d * 0.018, hit + d * 0.030], [0.011, 0.008], 5)
	# the belt: a buckle and three fangs
	hit, d = ray_out(tree, 0.978, 180.0)
	bk = bag(rust, "hips")
	tube(bk, [hit + d * 0.020, hit + d * 0.034], [(0.036, 0.030), (0.032, 0.026)], 4)
	fg = bag(bone, "hips")
	for k in range(3):
		hit, d = ray_out(tree, 0.955, 180.0 - 26.0 - 11.0 * k)
		p = hit + d * 0.030
		tube(fg, [p, p + Vector((0, 0, -0.040)) + d * 0.010, p + Vector((0, 0, -0.085)) + d * 0.006, p + Vector((0, 0, -0.120)) - d * 0.012],
			[0.016, 0.015, 0.010, 0.001], 5)
	# the layered scrap skirt: long rusted plates, shorter leather over them, a pale hide tongue in front
	skirt(bag, rng, tree, rust, 0.985, 13, (0.30, 0.44), 0.016)
	skirt(bag, rng, tree, leather, 0.990, 11, (0.16, 0.25), 0.028)
	skirt(bag, rng, tree, "chieftain_hide", 0.990, 2, (0.42, 0.52), 0.036, arc=(166.0, 194.0))
	return []


EXTRAS = {"scav": (scav_parts, scav_extras), "boneback": (boneback_parts, boneback_extras), "howler": (howler_parts, howler_extras),
	"rager": (rager_parts, rager_extras), "slinger": (slinger_parts, slinger_extras), "slasher": (slasher_parts, slasher_extras),
	"mangler": (mangler_parts, mangler_extras), "spitter": (spitter_parts, spitter_extras), 	"chieftain": (chieftain_parts, chieftain_extras)}


def build(key, argv):
	spec = FERALS[key]
	LA.MODEL_REL = spec["rel"]
	LA.MODEL_DIR = os.path.join(PM.REPO, "Assets", *spec["rel"].split("/"))
	LA.MATERIALS = spec["materials"]
	os.makedirs(LA.MODEL_DIR, exist_ok=True)
	bpy.ops.wm.open_mainfile(filepath=os.path.join(PM.REPO, "Assets", *spec["body_rel"].split("/"), spec["body"] + ".blend"))
	rig = next(o for o in bpy.data.objects if o.type == "ARMATURE")
	rig.data.pose_position = "REST"
	rig.animation_data_clear()
	body = bpy.data.objects[spec["body"] + "_lod0"]
	mats = {name: LA.write_texture(name, 31 + i) for i, name in enumerate(LA.MATERIALS)}
	bm = bmesh.new()
	bm.from_mesh(body.data)
	tree = BVHTree.FromBMesh(bm)
	rng = random.Random(885922)
	parts_fn, extras_fn = EXTRAS[key]
	parts = parts_fn()
	obs = [LA.cut_part(body, p, parts[p], mats) for p in parts]
	bag = Bag()
	loose_obs = extras_fn(bag, rng, tree, mats)
	loose_obs += bag.objects(mats)
	bm.free()
	for o in loose_obs:
		for g in o.vertex_groups:
			if g.name not in rig.data.bones:
				raise RuntimeError(f"{o.name}: no bone named {g.name}")
		arm = o.modifiers.new("Armature", "ARMATURE")
		arm.object = rig
	obs += loose_obs
	model = spec["model"]
	PM.activate(obs[0])
	for o in obs:
		o.select_set(True)
	bpy.ops.object.join()
	base = bpy.context.view_layer.objects.active
	base.name = base.data.name = f"{model}_lod0"
	bpy.ops.object.vertex_group_limit_total(group_select_mode="ALL", limit=4)
	bpy.ops.object.vertex_group_normalize_all(group_select_mode="ALL", lock_active=False)
	loose = sum(1 for v in base.data.vertices if not v.groups)
	if loose:
		raise RuntimeError(f"{model}: {loose} vertices have no bone")
	lods = [base]
	for i, ratio in enumerate(LA.LOD_RATIOS[1:], start=1):
		o = base.copy()
		o.data = base.data.copy()
		o.name = o.data.name = f"{model}_lod{i}"
		bpy.context.scene.collection.objects.link(o)
		o.modifiers.clear()
		dec = o.modifiers.new("dec", "DECIMATE")
		dec.ratio = ratio
		PM.activate(o)
		bpy.ops.object.modifier_apply(modifier="dec")
		bpy.ops.object.vertex_group_limit_total(group_select_mode="ALL", limit=4)
		bpy.ops.object.vertex_group_normalize_all(group_select_mode="ALL", lock_active=False)
		arm = o.modifiers.new("Armature", "ARMATURE")
		arm.object = rig
		lods.append(o)
	for o in lods:
		o.data.calc_loop_triangles()
		print(f"[feral] {o.name}: {len(o.data.loop_triangles)} tris")
	if "render" in argv:
		out = argv[argv.index("render") + 1]
		for o in bpy.data.objects:
			if o.type == "MESH":
				o.hide_render = o not in (base, body)
		PM.render_views(out, rig, tag=model)
		PM.render_views(out, rig, tag=model + "_head", scale=0.6, target=V(0, -0.02, 1.60),
			views=(("front", V(0, -1, 0.0)), ("quarter", V(-0.7, -1, 0.15)), ("side", V(-1, 0, 0.0)), ("back", V(0, 1, 0.0))))
		for o in bpy.data.objects:
			if o.type == "MESH":
				o.hide_render = False
	bpy.ops.object.select_all(action="DESELECT")
	rig.select_set(True)
	for o in lods:
		o.select_set(True)
	bpy.context.view_layer.objects.active = rig
	blend_beside.export_fbx(
		filepath=os.path.join(LA.MODEL_DIR, model + ".fbx"), use_selection=True, object_types={"ARMATURE", "MESH"},
		add_leaf_bones=False, bake_anim=False, apply_unit_scale=True, apply_scale_options="FBX_SCALE_NONE",
		bake_space_transform=False, axis_forward="-Z", axis_up="Y", use_armature_deform_only=True,
		mesh_smooth_type="OFF", path_mode="STRIP", embed_textures=False)
	LA.write_vmdl(model, list(LA.MATERIALS))
	print("[feral] DONE", LA.MODEL_DIR)


def main():
	argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
	for key in [k for k in FERALS if k in argv] or list(FERALS):
		build(key, argv)


if __name__ == "__main__":
	main()
