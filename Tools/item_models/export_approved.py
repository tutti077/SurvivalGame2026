"""Write every approved item study into the game, over the old model of the same name (Mark 2026-12-08: "commit all of
these as the primary [models] we're going to use ingame. Delete all the old models for all the stuff weve updated").

Each study is built exactly as it was approved (same builder, same panelling and smoothing), then turned to sit the way
the old game model did:
  - items that lie on the ground (drops): built with +x up -> OBJ +Y up, centred, resting on y = 0;
  - the quarter log keeps its length along x and lies on its flat split face; the feather lies flat on its thin side;
  - held items (stone axe, club): handle along +x from the grip end at 0 (as before); the axe's blade toward OBJ +Y, as
    the other one-sided axes in the game.
Every drop is written at DROP_SCALE (2x) its real size, the stone at STONE_SCALE (1x); held items stay real size.
Rounded items keep their smooth shading (per-corner normals, PixelFlatShading 0); faceted ones stay flat.
Not touched: bone sword (its game file has newer uncommitted changes), grapple (an FBX holding two meshes), torch's fire (the 3D flame is a viewer prototype: torch_flame_volume.py), plant fiber (unchanged by request).
Run: python Tools/item_models/export_approved.py   Writes into Assets/models."""
import os, sys
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
import quadkit  # noqa: E402
from itemgen.export import VMDL, VMAT, IMPORT_SCALE  # noqa: E402

DROP_SCALE = 2.0                                         # drops are drawn at twice real size (Mark 2026-12-08: in game they came out half-sized - "double them all")
STONE_SCALE = 1.0                                        # the stone alone is drawn at real size, 0.31 m long (Mark 2026-12-14: the harvestable stones "are too large, they should be like 1/2 the size"; the stones standing in the world draw this model)
DROP = np.array([[0, 1, 0], [1, 0, 0], [0, 0, -1.0]])     # obj = (y, x, -z) of the study (+x up -> +Y up)
HELD = np.array([[1, 0, 0], [0, 0, 1], [0, -1, 0.0]])     # obj = (x, z, -y): handle along +x, the study's +z to +Y
LOG = np.eye(3)                                          # the quarter log: length along x, lying on its flat split face (-y)
FLAT = HELD                                              # the feather: length along x, lying flat on its thin side
SWORD = np.array([[1, 0, 0], [0, 0, -1], [0, 1, 0.0]])    # obj = (x, -z, y): the simple bow, tip to tip along +x
BONE_SWORD = HELD                                        # grip along +x, the teeth on +Y (engine +Z, the side the cut clips lead with), the tip sweeping back to -Y


def flat(m, tex_size=None):
	quadkit.panelize(m, tex_size, quiet=True) if tex_size else quadkit.panelize(m, quiet=True)
	return m


def smooth(m, crease, tex_size=None):
	flat(m, tex_size); quadkit.smooth(m, crease_deg=crease); return m


def items():
	import stone_axe_round6 as axe, wooden_club_round3 as club, wood_item_round4 as wood
	import resource_items_round7 as s7, resource_items2_round3 as a3, resource_items2_round7 as b7
	import resource_items3_round7 as m7, resource_items4_round3 as d3, resource_items5_round6 as r6
	out = []
	m, t = axe.build(); out.append(("tools", "stone_axe", flat(m), t, HELD, {}))
	m, t = club.build(); out.append(("weapons", "wooden_club", flat(m), t, HELD, {}))
	m, t = wood.build(); out.append(("resources", "wood_log", flat(m), t, LOG, {}))
	m, t = s7.stone(); out.append(("resources", "stone", flat(m), t, DROP, {}))
	m, t = s7.r5.resin(); keep = m.vertex_normals; flat(m); m.vertex_normals = keep
	out.append(("resources", "resin", m, t, DROP, {"rough": 0.18}))
	m, t = a3.fat(); quadkit.settle_peaks(m, 35.0); out.append(("resources", "animal_fat", smooth(m, 62), t, DROP, {}))
	m, t = b7.b6.flint(); out.append(("resources", "flint", flat(m), t, DROP, {}))
	m, t = b7.pile(); out.append(("resources", "bone", flat(m), t, DROP, {}))
	m, t = m7.fox(); out.append(("resources", "fox_meat", smooth(m, 75), t, DROP, {"rough": 0.6}))
	m, t = m7.whitetail(); out.append(("resources", "whitetail_meat", smooth(m, 75), t, DROP, {"rough": 0.6}))
	m, t = m7.feather(); out.append(("resources", "jay_feather", flat(m), t, FLAT, {"lying": True}))
	for name, fn in (("dirt", d3.dirt), ("fox_pelt", d3.fox_pelt), ("deer_hide", d3.deer_hide)):
		m, t = fn(); out.append(("resources", name, smooth(m, 80), t, DROP, {}))
	import torch_claws_round1 as tc
	m, t, _ = tc.torch(); out.append(("tools", "torch", flat(m), t, HELD, {}))
	import tools_round1 as tr
	for cat, name, fn in (("tools", "build_hammer", tr.build_hammer), ("tools", "hoe", tr.hoe), ("weapons", "flint_spear", tr.flint_spear)):
		m, t = fn(); out.append((cat, name, flat(m, t.size), t, HELD, {}))
	m, t = tc.claws(); flat(m); quadkit.smooth(m, crease_deg=70); out.append(("resources", "badger_claws", m, t, DROP, {}))
	m, t, _ = r6.rope(); out.append(("resources", "rope", smooth(m, 80, t.size), t, DROP, {}))
	m, t = r6.glue(); out.append(("resources", "bone_glue", smooth(m, 80, t.size), t, DROP, {"rough": 0.25}))
	m, t = r6.leather(); out.append(("resources", "leather", smooth(m, 80, t.size), t, DROP, {"rough": 0.7}))
	# the bone sword: round 11, exactly as approved (Mark 2026-12-09: "commit that bone sword and use that going forward in game")
	import bone_sword_round11 as bs
	m, t = bs.build("right", "shaft", False)                          # variant A, the flattened shaft (Mark 2026-12-09: "A is the right option")
	fn = np.cross(m.tris[:, 1] - m.tris[:, 0], m.tris[:, 2] - m.tris[:, 0]); m.face_normals = fn / np.maximum(np.linalg.norm(fn, axis=1, keepdims=True), 1e-12)
	out.append(("weapons", "bone_sword", m, t, BONE_SWORD, {}))
	# the simple bow: on the ground with its string; held without (the game draws that string). Tip to tip along +x, the
	# grip on +y (the belly, toward the target), the tips back on -y - the axes PlayerAnimation.Bow reads from the bounds
	import weapons_round1 as wr
	for name, strung in (("simple_bow", True), ("simple_bow_held", False)):
		m, t = wr.simple_bow(strung); out.append(("weapons", name, flat(m, t.size), t, SWORD, {"centre_y": True}))
	# the bola on the ground: near-round stones in crossed loops, their cords side by side to a bound grip (round 2)
	m, t = wr.bola(); out.append(("weapons", "bola", flat(m, t.size), t, DROP, {}))
	# the batch of 10 (Mark 2026-12-10: "Commit it all"). Arrows: real length, the head at +x (ArrowProjectile scales them to
	# the arrow's length and lays them along their +x). The fire arrow's rag sits where the game puts its flames.
	import arrows_round1 as ar
	for name, fn in (("wood_arrow_v2", ar.wood_arrow), ("fire_arrow_v2", ar.fire_arrow), ("flint_arrow_v2", ar.flint_arrow)):
		m, t = fn(); out.append(("weapons", name, flat(m, t.size), t, HELD, {}))
	# leather wear, lying on the ground as drops; the headdress also worn, so it keeps the old band's frame (its feathers'
	# places) and real size: built z up round the band, moved by the old headdress's own offset, written as the old one was
	import armor_round2 as a2, armor_round3 as a3, armor_round4 as a4
	for name, fn in (("cowl", a4.cowl), ("leather_cap", a3.leather_cap), ("leather_chest", a2.leather_chest),
					 ("leather_pants", a3.leather_pants), ("bandana", a4.bandana)):
		m, t = fn(); out.append(("armor", name, smooth(m, 70, t.size), t, DROP, {}))
	m, t = a2.headdress(); m.tris = m.tris + a1off()
	out.append(("armor", "headdress", smooth(m, 70, t.size), t, HELD, {}))
	# the scrap knuckles replace the hand wraps (Mark 2026-12-10): written under the hand wraps' names until the item is renamed
	m, t = a4.scrap_knuckles(); out.append(("armor", "hand_wraps", smooth(m, 55, t.size), t, DROP, {"rough": 0.75}))
	return out


def a1off():
	import armor_round1 as a1
	return a1.headdress_offset()


def place(m, R, kind_drop, scale=DROP_SCALE):
	V = m.tris.reshape(-1, 3) @ R.T
	if kind_drop:
		V = V * scale
		lo, hi = V.min(0), V.max(0)
		V = V - np.array([(lo[0] + hi[0]) / 2, lo[1], (lo[2] + hi[2]) / 2])
	vn = getattr(m, "vertex_normals", None)
	smooth_ = vn is not None
	if not smooth_:
		fn = getattr(m, "face_normals", None)
		if fn is None: fn = m.normals()
		vn = np.repeat(np.asarray(fn)[:, None, :], 3, 1)
	N = np.asarray(vn).reshape(-1, 3) @ R.T
	N /= np.maximum(np.linalg.norm(N, axis=1, keepdims=True), 1e-12)
	return V, N, smooth_


def write_obj(path, name, V, N, uv):
	lines = [f"# {name} - generated by Tools/item_models/export_approved.py (metres, Y-up)", f"o {name}", f"g {name}", f"usemtl {name}",
			 "s 1"]
	lines += [f"v {a:.5f} {b:.5f} {c:.5f}" for a, b, c in V]
	lines += [f"vt {u:.5f} {v:.5f}" for u, v in uv.reshape(-1, 2)]
	lines += [f"vn {a:.4f} {b:.4f} {c:.4f}" for a, b, c in N]
	for i in range(len(V) // 3):
		a = 3 * i + 1
		lines.append(f"f {a}/{a}/{a} {a + 1}/{a + 1}/{a + 1} {a + 2}/{a + 2}/{a + 2}")
	with open(path, "w", newline="\n") as f:
		f.write("\n".join(lines) + "\n")


def old_vmat(path):
	vals = {"rough": 0.9, "spec": 1.0}
	if os.path.exists(path):
		for line in open(path):
			p = line.split()
			if len(p) == 2 and p[0] == "PixelRoughness": vals["rough"] = float(p[1].strip('"'))
			if len(p) == 2 and p[0] == "PixelSpecular": vals["spec"] = float(p[1].strip('"'))
	return vals


def write_vmat(path, png_rel, vals, smooth_):
	with open(path, "w", newline="\n") as f:
		f.write(VMAT.format(rough=vals["rough"], spec=vals["spec"], png=png_rel).replace('PixelFlatShading "1.000"', f'PixelFlatShading "{0.0 if smooth_ else 1.0:.3f}"'))


def main():
	report = []
	only = set(sys.argv[1:])                                       # e.g. "bone_sword": write just those
	for cat, name, m, tex, R, over in items():
		if only and name not in only: continue
		rel = f"models/{cat}/{name}"; d = os.path.join(ROOT, "Assets", rel)
		V, N, sm = place(m, R, R is DROP or R is LOG or over.pop("lying", False), STONE_SCALE if name == "stone" else DROP_SCALE)
		if over.pop("centre_y", False): V[:, 1] -= (V[:, 1].min() + V[:, 1].max()) / 2
		uv = m.uv
		if name == "stone":                                       # one stone, the same every time, in all four drop slots
			tex.save(os.path.join(d, "stone.png"))
			vals = {"rough": 0.9, "spec": 1.0}; vals.update(over)
			write_vmat(os.path.join(d, "stone.vmat"), f"{rel}/stone.png", vals, sm)
			for i in range(1, 5):
				nm = f"stone_drop{i}_v3"
				write_obj(os.path.join(d, nm + ".obj"), nm, V, N, uv)
				with open(os.path.join(d, nm + ".vmdl"), "w", newline="\n") as f:
					f.write(VMDL.format(name=nm, vmat=f"{rel}/stone.vmat", obj=f"{rel}/{nm}.obj", scale=IMPORT_SCALE, surface="default"))
		else:
			write_obj(os.path.join(d, name + ".obj"), name, V, N, uv)
			tex.save(os.path.join(d, name + ".png"))
			vals = old_vmat(os.path.join(d, name + ".vmat")); vals.update(over)
			write_vmat(os.path.join(d, name + ".vmat"), f"{rel}/{name}.png", vals, sm)
		lo, hi = V.min(0), V.max(0)
		report.append(f"{rel:34s} {len(V) // 3:5d} tris  size {np.round(hi - lo, 3)}  {'smooth' if sm else 'flat'}  tex {tex.size}")
	print("\n".join(report))


if __name__ == "__main__":
	main()
