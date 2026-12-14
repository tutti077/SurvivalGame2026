"""Self-test of the checks on shapes with known answers.   python Tools/asset_qa/tests/test_core.py"""
import os
import sys

import numpy as np

sys.path.insert(0, os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..")))
from ttqa import checks_game, checks_geometry, checks_rig, checks_uv, pipeline      # noqa: E402
from ttqa.findings import Collector                                                  # noqa: E402
from ttqa.meshdata import MeshData                                                   # noqa: E402

PROFILE = pipeline.resolve_profile("default")
PROFILE["no_visible_triangles"] = False


def box(size=1.0, centre=(0, 0, 0), flip=False):
	h = size / 2
	v = np.array([(x, y, z) for x in (-h, h) for y in (-h, h) for z in (-h, h)], float) + np.array(centre)
	q = [(0, 1, 3, 2), (4, 6, 7, 5), (0, 4, 5, 1), (2, 3, 7, 6), (0, 2, 6, 4), (1, 5, 7, 3)]
	if flip:
		q = [f[::-1] for f in q]
	return v, [list(f) for f in q]


def mesh(v, f, uv=None):
	return MeshData("t", v, f, uv)


def geo(m):
	c = Collector(dict(PROFILE)); checks_geometry.check(m, c); return c


def ids(c):
	return {f["id"] for f in c.findings}


def test_clean_cube():
	c = geo(mesh(*box()))
	assert not ids(c) - {"rule.peaks"}, ids(c)
	assert c.metrics["triangles"] == 12 and c.metrics["open_edges"] == 0 and c.metrics["inside_out_parts"] == 0
	assert abs(c.metrics["volume_m3"] - 1.0) < 1e-9
	assert abs(c.metrics["sharpest_corner_deg"] - 90) < 1e-6


def test_inside_out():
	assert "geo.inside_out" in ids(geo(mesh(*box(flip=True))))


def test_one_flipped_face():
	v, f = box(); f[0] = f[0][::-1]
	assert "geo.winding" in ids(geo(mesh(v, f)))


def test_open_and_degenerate_and_loose():
	v, f = box()
	v = np.vstack([v, [[5, 5, 5]]])
	c = geo(mesh(v, f[:-1] + [[0, 1, 1]]))
	assert {"geo.open", "geo.loose_verts"} <= ids(c), ids(c)
	assert c.metrics["open_edges"] == 4


def test_internal_wall_is_nonmanifold():
	v, f = box()
	assert "geo.nonmanifold" in ids(geo(mesh(v, f + [[0, 1, 7, 6]])))


def test_buried_box_is_hidden():
	v1, f1 = box(1.0); v2, f2 = box(0.3)
	c = geo(mesh(np.vstack([v1, v2]), f1 + [[i + 8 for i in q] for q in f2]))
	assert c.metrics["hidden_tris"] == 12, c.metrics["hidden_tris"]
	assert c.metrics["intersections_between_parts"] == 0


def test_poking_box_intersects():
	v1, f1 = box(1.0); v2, f2 = box(0.4, centre=(0.5, 0, 0))
	c = geo(mesh(np.vstack([v1, v2]), f1 + [[i + 8 for i in q] for q in f2]))
	assert c.metrics["intersections_between_parts"] > 0 and c.metrics["self_intersections_within_a_part"] == 0
	assert c.metrics["hidden_tris"] == 2          # only the face fully inside the big box


def test_double_sided_card_is_not_a_defect():
	v = np.array([(0, 0, 0), (1, 0, 0), (1, 1, 0), (0, 1, 0)], float)
	c = geo(mesh(v, [[0, 1, 2, 3], [3, 2, 1, 0]]))
	assert c.metrics["double_sided_card_faces"] == 2 and not ids(c) & {"geo.nonmanifold", "geo.open", "geo.winding"}, ids(c)


def test_ngon_and_doubles():
	v = np.array([(0, 0, 0), (1, 0, 0), (1.5, 1, 0), (0.5, 2, 0), (-0.5, 1, 0), (0, 0, 0)], float)
	c = geo(mesh(v, [[0, 1, 2, 3, 4]]))
	assert {"geo.ngons", "geo.doubles", "geo.loose_verts"} <= ids(c), ids(c)


def test_uv_density_and_stretch():
	v = np.array([(0, 0, 0), (1, 0, 0), (1, 1, 0), (0, 1, 0)], float)
	sq = [[(0, 0), (1, 0), (1, 1), (0, 1)]]
	m = mesh(v, [[0, 1, 2, 3]], sq); m.tex_size = (256, 256)
	c = Collector(dict(PROFILE, closed=False)); checks_uv.check(m, c)
	assert abs(c.metrics["texel_density_median"] - 256) < 1e-6 and abs(c.metrics["uv_stretch_median"] - 1) < 1e-6
	assert c.metrics["uv_overlap_share"] == 0 and abs(c.metrics["texture_used_share"] - 1) < 1e-9
	m = mesh(v * [4, 1, 1], [[0, 1, 2, 3]], sq); m.tex_size = (256, 256)          # 4 m long on the same texture
	c = Collector(dict(PROFILE)); checks_uv.check(m, c)
	assert abs(c.metrics["uv_stretch_median"] - 4) < 1e-6 and "uv.stretch" in ids(c)
	m = mesh(np.vstack([v, v + [2, 0, 0]]), [[0, 1, 2, 3], [4, 5, 6, 7]], sq * 2); m.tex_size = (64, 64)
	c = Collector(dict(PROFILE)); checks_uv.check(m, c)
	assert c.metrics["uv_overlap_share"] > 0.95 and {"uv.density", "uv.overlap"} <= ids(c)


def test_origin_rules():
	v, f = box()
	c = Collector(dict(PROFILE, origin="ground_center", vmdl_required=False)); checks_game.check(mesh(v, f), c)
	assert "game.origin" in ids(c)
	c = Collector(dict(PROFILE, origin="ground_center", vmdl_required=False)); checks_game.check(mesh(v + [0, 0, 0.5], f), c)
	assert "game.origin" not in ids(c)


def test_lod_and_silhouette():
	a = mesh(*box()); b = mesh(*box(0.8))
	s = checks_game.silhouette_match(a, b)
	assert s and all(0.55 < x < 0.72 for x in s.values()), s            # 0.8^2 = 0.64
	assert np.abs(checks_game.shading_signature(a) - checks_game.shading_signature(b)).max() < 1e-9


def _tube(n=12, rings=11, r=0.1, length=1.0):
	v = np.array([(r * np.cos(2 * np.pi * j / n), r * np.sin(2 * np.pi * j / n), length * i / (rings - 1))
				  for i in range(rings) for j in range(n)], float)
	f = [[i * n + j, i * n + (j + 1) % n, (i + 1) * n + (j + 1) % n, (i + 1) * n + j] for i in range(rings - 1) for j in range(n)]
	f += [list(range(n))[::-1], [(rings - 1) * n + j for j in range(n)]]
	return v, f


def test_weights_and_deformation():
	v, f = _tube()
	m = mesh(v, f)
	hard = (v[:, 2] > 0.5).astype(float)                                # a rigid elbow: no blending at all
	m.bone_names = ["lower", "upper"]; m.weights = np.stack([1 - hard, hard], 1)
	m.weights[0] = 0
	c = Collector(dict(PROFILE, rigged=True)); checks_rig.weights(m, c)
	assert "rig.unweighted" in ids(c) and c.metrics["unweighted_vertices"] == 1

	def bend(deg, w):
		a = np.radians(deg); R = np.array([[1, 0, 0], [0, np.cos(a), -np.sin(a)], [0, np.sin(a), np.cos(a)]])
		piv = np.array([0, 0, 0.5])
		return v * (1 - w)[:, None] + ((v - piv) @ R.T + piv) * w[:, None]
	c = Collector(dict(PROFILE)); checks_rig.deformation(m, c, [dict(name="rest", verts=v), dict(name="bend120", verts=bend(120, hard))])
	rows = {r["pose"]: r for r in c.metrics["stress_poses"]}
	assert rows["rest"]["collapsed_area"] == 0 and rows["rest"]["volume_ratio"] == 1.0
	assert rows["bend120"]["new_clipping"] > 0 or rows["bend120"]["stretched_area"] > 0, rows
	assert ids(c) & {"def.clipping", "def.stretch", "def.collapse"}, ids(c)
	assert c.vertex_scores["deform_worst"].max() > 0.3


def test_clip_checks():
	F = 33; t = np.linspace(0, 2 * np.pi, F)
	pos = np.zeros((F, 3, 3))
	pos[:, 1, 0] = 0.3 * np.sin(t); pos[:, 1, 2] = 1.0                   # a hand swinging: smooth, loops
	pos[:, 2, 2] = 0.05 + 0.05 * np.maximum(0, np.sin(t)); pos[:, 2, 0] = 0.2 * np.cos(t)
	cl = dict(name="swing", fps=30, bones=["root", "hand", "foot"], pos=pos, root=0, feet=[2], loop=True, height=1.8)
	c = Collector(dict(PROFILE)); checks_rig.clip(c, cl)
	assert not ids(c) - {"anim.foot_slide"}, ids(c)
	bad = pos.copy(); bad[::2, 1, 0] += 0.02                             # every other frame nudged: jitter
	c = Collector(dict(PROFILE)); checks_rig.clip(c, dict(cl, pos=bad, loop=False))
	assert "anim.jitter" in ids(c)
	c = Collector(dict(PROFILE)); checks_rig.clip(c, dict(cl, pos=pos[:25]))   # cut short: does not loop
	assert "anim.loop_pose" in ids(c)


if __name__ == "__main__":
	fails = 0
	for name, fn in sorted(globals().items()):
		if name.startswith("test_"):
			try:
				fn(); print("ok   " + name)
			except Exception as e:
				import traceback
				fails += 1; print("FAIL " + name); traceback.print_exc()
	print("%s" % ("all passed" if not fails else "%d FAILED" % fails))
	sys.exit(1 if fails else 0)
