"""Audit of the item studies against the no-visible-triangles rule (MODEL_RULES.md), and the bone sword / grapple viewers
re-shaded with one normal per panel. Run: python Tools/item_models/no_triangles_audit.py"""
import os, sys
import numpy as np
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import quadkit  # noqa: E402
from make_viewer import write_viewer  # noqa: E402


def main():
	out = os.path.join(HERE, "preview", "variants")
	import wood_item_round1, wooden_club_round3, stone_axe_round6, bone_sword_round11 as sw, grapple_round1 as g
	from fbx_read import read_fbx
	for nm, mod in (("wood item", wood_item_round1), ("wooden club", wooden_club_round3), ("stone axe", stone_axe_round6)):
		m, _ = mod.build(); quadkit.panelize(m, name=nm)
	m, tex = sw.build("right", "shaft", False)
	before, _ = sw.build("right", "shaft", False)
	quadkit.panelize(m, name="bone sword")
	write_viewer(os.path.join(out, "bone_sword_viewer.html"), "Bone sword viewer", [("New: one shade per panel", m, tex), ("Before", before, tex)])
	meshes = read_fbx(os.path.join(g.DIR, "grapple_gear.fbx"))
	new = g.atlas(np.random.default_rng(2026 + sum(map(ord, "grapple_gear"))))
	models = []
	for nm, label in (("grapple_gauntlet", "Gauntlet"), ("grapple_hook", "Hook")):
		a, b = g.load(nm, meshes, True), g.load(nm, meshes, True)
		quadkit.panelize(a, (256, g.ATLAS_H), name=nm)
		models += [(label + ": one shade per panel", a, new), (label + ": before", b, new)]
	write_viewer(os.path.join(out, "grapple_viewer.html"), "Grapple gear viewer", models)


if __name__ == "__main__":
	main()
