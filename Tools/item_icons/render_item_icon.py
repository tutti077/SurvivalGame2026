"""Item icons for machines without Blender: a 256 px picture of an item's own generated model on a clear background,
written to the item's icon path, from the software rasteriser the item generator previews with
(Tools/item_models/itemgen/preview.py: flat panel lighting, nearest texels - the pixel_lit look).

The real icon pipeline is Blender/scripts/create_item_icons.py (renders every id in item_world_models.json from its
vmdl); this is the stand-in until that is re-run on a machine with Blender, which then overwrites the same file:
    python Blender/scripts/create_item_icons.py resource_queenBee

    python Tools/item_icons/render_item_icon.py                  every item below
    python Tools/item_icons/render_item_icon.py queen_bee        just that builder

ICONS: itemgen builder name -> (icon path under Assets, azimuth, elevation). The view is the 3/4 "stand" view the Blender
script uses for things that stand (front-right and above).
"""
import os
import sys

import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, os.path.join(ROOT, "Tools", "item_models"))
sys.path.insert(0, os.path.join(ROOT, "Tools"))

from itemgen import preview, texture  # noqa: E402
from itemgen import items_resources, items_held, items_wearables, items_nature, items_fish, items_metal  # noqa: E402
from itemgen import items_materials, items_heads, items_stations, items_husbandry, items_arrows  # noqa: E402

SEED = 2026                       # generate_item_models.py: the same seed, so the icon shows the exported model
SIZE = 256
KEY = (255, 0, 255)               # the background the rasteriser paints, keyed out afterwards

ICONS = {
	"queen_bee": ("ui/items/resource_queenBee.png", 35.0, 28.0),
	# Mark 2026-12-15: "Wire stripper item ui image is from a bad angle, retake it?" - the Blender "held" view saw it
	# edge-on, the handles one behind the other. From well above, jaws up to the right, the handles splay in a V.
	"wire_stripper": ("ui/items/tool_wireStripper.png", -45.0, 75.0),
	# Mark 2026-12-15: the wingsuit item is the suit laid out flat (spread-eagle), at half size; seen from well above
	"basic_wingsuit": ("ui/items/basic_wingsuit.png", 35.0, 60.0),
	# Mark 2026-12-17: the standing torch build piece (no Blender here, so the stand-in renderer draws its build-menu icon)
	"standing_torch": ("ui/build/furniture_standing_torch.png", 35.0, 22.0),
	# Mark 2026-12-18: the Feral Figurine (game sheet Items row, "Gold", from feral camps) goes in one camp basket
	"scav_figurine": ("ui/items/resource_scavFigurine.png", 35.0, 22.0),
	# Mark 2026-12-23 Items sheet, Clover Hills food / consumables that had no item yet ("we have item UI images depicting them all?")
	"twist_bread": ("ui/items/food_twist_bread.png", 35.0, 30.0),
	"roasted_badger": ("ui/items/food_roasted_badger.png", 35.0, 30.0),
	"badger_meat": ("ui/items/rawmeat_badger.png", 35.0, 28.0),
	"bandage_improvised": ("ui/items/bandage_improvised.png", 35.0, 28.0),
	"bandage_sticky": ("ui/items/bandage_sticky.png", 35.0, 28.0),
	# its icon was still a 64 px placeholder drawing; the item's own model (items_nature.py) now
	"hobbits_leaf": ("ui/items/resource_hobbitsLeaf.png", 35.0, 60.0),
}

MODULES = [items_resources, items_held, items_wearables, items_nature, items_fish, items_metal, items_materials, items_heads,
		   items_stations, items_husbandry, items_arrows]


def builder(name):
	for mod in MODULES:
		for it in mod.ITEMS:
			if it["name"] == name:
				return it
	raise KeyError(name)


def render_icon(name, rel, azimuth, elevation):
	it = builder(name)
	rng = np.random.default_rng(SEED + sum(map(ord, name)))
	mesh, tex = it["build"](rng)
	if not isinstance(tex, Image.Image):
		# a cell-textured builder: lay out the UVs and bake the cells in generate_item_models.py's order (same rng
		# draws), so the icon carries the exported model's own texture
		mesh.drop_degenerate()
		texture.assign_uvs(mesh, tex, rng)
		tex = texture.render_texture(rng, tex)
	big = preview.render(mesh, tex, size=SIZE * 2, azimuth=azimuth, elevation=elevation, bg=KEY, margin=0.05)
	rgba = np.dstack([np.asarray(big), np.full(big.size[::-1], 255, np.uint8)])
	rgba[(rgba[..., :3] == KEY).all(-1)] = 0
	icon = Image.fromarray(rgba, "RGBA").resize((SIZE, SIZE), Image.LANCZOS)
	# 255 colours plus clear, like the Blender script writes
	alpha = np.asarray(icon)[..., 3]
	pal = icon.convert("RGB").quantize(255, method=Image.Quantize.MEDIANCUT)
	idx = np.asarray(pal).copy()
	idx[alpha < 128] = 255
	out = Image.fromarray(idx, "P")
	out.putpalette(pal.getpalette()[:255 * 3] + [0, 0, 0])
	path = os.path.join(ROOT, "Assets", *rel.split("/"))
	out.save(path, transparency=255)
	print("wrote", path)


if __name__ == "__main__":
	names = sys.argv[1:] or list(ICONS)
	for n in names:
		render_icon(n, *ICONS[n])
