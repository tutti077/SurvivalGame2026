"""The far impostor cards' texture atlas: the baked elm views on the left half, the baked conifer views on the right half.

Plain Python (numpy + PIL), no Blender:  python Blender/scripts/create_far_card_atlas.py

Reads   Assets/materials/environment/cloverHills/trees/far_elm_views_{color,mask,normal}.png      (512x1024: 128 px tiles,
        three views of each elm variant's own LOD3 mesh - Blender/scripts/create_elm_far_views.py)
        Assets/materials/environment/redwoodForest/trees/far_conifer_views_{color,mask,normal}.png (512x1024: 64 x 256 px
        side tiles + 64 px caps of each redwood / fir's own LOD3 mesh - Blender/scripts/create_conifer_far_views.py)
        Run those two first.
Writes  Assets/materials/environment/cloverHills/trees/far_tree_cards_atlas_{color,mask,normal}.png   (1024x1024)
        which far_tree_card.vmat uses. TerrainWorldManager.FarImpostors.cs maps an elm's quads to its tiles in u 0-0.5
        and a conifer's to its tiles in u 0.5-1. pixel_lit tells the two species apart by u > 0.5, so the halves must stay
        where they are.
"""
import os

import numpy as np
from PIL import Image

ROOT = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..'))
OUT = os.path.join(ROOT, 'Assets', 'materials', 'environment', 'cloverHills', 'trees')
ELM = OUT
CONIFER = os.path.join(ROOT, 'Assets', 'materials', 'environment', 'redwoodForest', 'trees')


def load(folder, name, mode):
	a = np.asarray(Image.open(os.path.join(folder, name)).convert(mode), np.float32) / 255.0
	assert a.shape[:2] == (1024, 512), f'{name}: {a.shape}'
	return a


def main():
	for suffix, mode in (('color', 'RGB'), ('mask', 'L'), ('normal', 'RGB')):
		left = load(ELM, f'far_elm_views_{suffix}.png', mode)
		right = load(CONIFER, f'far_conifer_views_{suffix}.png', mode)
		both = np.concatenate([left, right], axis=1)
		Image.fromarray(np.clip(both * 255.0 + 0.5, 0, 255).astype(np.uint8), mode).save(os.path.join(OUT, f'far_tree_cards_atlas_{suffix}.png'))
	print(f'wrote far_tree_cards_atlas_{{color,mask,normal}}.png to {OUT}')


if __name__ == '__main__':
	main()
