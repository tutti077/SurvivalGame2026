"""The Clover Hills red field mushrooms mushroom_red1 / 2 / 3, built from four-sided panels in plain Python (no Blender).

Mark 2026-12-15: "fix the mushrooms textures to not be so triangular? I ideally want them to have square pixels in the
mesh ... I also want the base of the mushroom to be tan and fade to white as it works up the mushroom, half the stem and
upward and the whole underside should be white." The red cap keeps its red.

They were Blender/scripts/create_cloverhills_forage.py `field_mushroom` (lathe fans at the crown and under the cap, all
red, on the shared forage palette). Each is rebuilt here with that function's numbers - stem curve, cap radius, tilt,
flatness, the skirt two thirds up the stem, the height fit of its TARGET_HEIGHT - by itemgen/quad_mushroom.py, and
written beside its old .vmdl (same path, so TerrainWorldManager.Forage.cs, the prefabs and item_world_models.json keep
finding it):

  Assets/models/environment/cloverHills/groundFoliage/mushroom_redN.obj    metres, Y-up (Blender's OBJ axes)
  Assets/models/environment/cloverHills/groundFoliage/mushroom_redN.png    its own texture, 128 texels per metre (environment)
  Assets/models/environment/cloverHills/groundFoliage/mushroom_redN.vmat   pixel_lit, opaque, PixelFlatShading 0 (lit per panel)
  Assets/models/environment/cloverHills/groundFoliage/mushroom_redN.vmdl   import_scale 40, no collision (as before: a picked
                                                                         mushroom gets a box of its bounds, HeldStackWorldDrop)

A software render of each lands in Tools/item_models/preview/mushroom_redN.png, and sheet_field_mushrooms.png shows all
three from above and from below. No .blend is written beside them (Tools/write_blends.py needs Blender):
    python -c "import sys; sys.path.insert(0, 'Tools'); from write_blends import write_blends; write_blends([...the three .obj...], 'Tools/item_models/field_mushrooms.py')"

Run from the repo root:  python Tools/item_models/field_mushrooms.py
"""
import os
import sys

import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, HERE)

import quadkit  # noqa: E402
from itemgen import export, preview  # noqa: E402
from itemgen import quad_mushroom as Q  # noqa: E402

REL_DIR = "models/environment/cloverHills/groundFoliage"
PPM = 128.0                                    # environment texel density (MODEL_RULES.md)

# name, seed, (height, cap radius, tilt deg, tilt yaw rad, flatness) as create_cloverhills_forage.py built them, target height (m)
MODELS = [
	("mushroom_red1", 451, (0.25, 0.115, 8, 0.5, 0.3), 0.25),
	("mushroom_red2", 452, (0.29, 0.155, 12, 2.2, 0.8), 0.28),
	("mushroom_red3", 453, (0.21, 0.10, 22, 4.1, 0.0), 0.22),
]

VMDL = export.VMDL[:export.VMDL.index("\t\t\t{{\n\t\t\t\t_class = \"PhysicsShapeList\"")] + \
	export.VMDL[export.VMDL.index("\t\t\t{{\n\t\t\t\t_class = \"RenderMeshList\""):]


def build(name, seed, params, target):
	for size in (128, 256, 512):                 # the smallest texture the panels fit (never under 128 px)
		rng = np.random.default_rng(seed)
		pm = Q.PanelModel(PPM, (size, size))
		Q.field_mushroom(pm, rng, *params, target_height=target)
		try:
			m, img = pm.finish()
			break
		except AssertionError:
			continue
	s, _, bad, _, _ = quadkit.peaks(m)
	assert not bad, f"{name}: {len(bad)} corners stick out (sharpest {s.max():.1f} deg)"
	rep = quadkit.panelize(m, img.size, name=name)
	assert rep["standalone"] == 0 and rep["whole_pixel_panels"] == rep["panels"], rep
	return m, img


def main():
	out_dir = os.path.join(ROOT, "Assets", *REL_DIR.split("/"))
	prev_dir = os.path.join(HERE, "preview")
	views = []
	for name, seed, params, target in MODELS:
		m, img = build(name, seed, params, target)
		export.write_obj(os.path.join(out_dir, f"{name}.obj"), m, name)
		img.save(os.path.join(out_dir, f"{name}.png"))
		with open(os.path.join(out_dir, f"{name}.vmat"), "w", newline="\n") as f:
			f.write(export.vmat_text(f"{REL_DIR}/{name}.png", 0.9, 1.0, flat=False))
		with open(os.path.join(out_dir, f"{name}.vmdl"), "w", newline="\n") as f:
			f.write(VMDL.format(name=name, vmat=f"{REL_DIR}/{name}.vmat", obj=f"{REL_DIR}/{name}.obj", scale=export.IMPORT_SCALE))
		for old in (f"{name}.fbx", f"{name}.fbx.meta", f"{name}.blend"):     # the Blender build this replaces
			p = os.path.join(out_dir, old)
			if os.path.exists(p):
				os.remove(p)
		lo, hi = m.bounds()
		print(f"{name}: {len(m.tris)} tris, x {lo[0]:.3f}..{hi[0]:.3f}  y {lo[1]:.3f}..{hi[1]:.3f}  z {lo[2]:.3f}..{hi[2]:.3f} m, texture {img.size}")
		im = preview.render(m, img)
		im.save(os.path.join(prev_dir, f"{name}.png"))
		views.append((f"{name}  {(hi - lo).max():.2f} m", im))
		views.append((f"{name} from below", preview.render(m, img, azimuth=200, elevation=-35)))
		views.append((f"{name} texture", img.resize((256, 256), Image.NEAREST)))
	preview.contact_sheet(views, cols=3).save(os.path.join(prev_dir, "sheet_field_mushrooms.png"))
	print(f"previews in {prev_dir}")


if __name__ == "__main__":
	main()
