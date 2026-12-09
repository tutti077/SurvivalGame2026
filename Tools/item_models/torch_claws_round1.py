"""Torch and badger claws, round 2: every claw now starts well inside the paw, so all five - the outer two too - come
out of the palm (Mark: "you didn't extend the claws backward to touch the palm, the rightmost and leftmost claws barely
hit"); and three fire looks to choose from, all standing 10 % up the head ("Not a fan of the torch flame still").
Round 1 (Mark 2026-12-08: "Torch model shouldnt have an orange anything attached to the model.
Should have literal fire, maybe you can show me the fire vfx in here? Need to fix the triangles on it, match the rope
texture to the rope model. I want the fire to start like 10% from the bottom of the torch ... badger claws look good just
fix the triangles").
  - Torch: a Clover Hills wood stick (the club's bark) with a wrapped head of cloth soaked in resin and charred black from
    burning - nothing orange on the model - bound on with the rope item's cord (its ridges and painted twisted strands).
    The fire is not modelled: the viewer draws the game's own FireFlames sprites at the held torch's settings, standing
    10 % up the burning head so the flames wrap it.
  - Badger claws: the in-game layout kept (a dark paw, five pale claws fanning forward and curving down to the ground),
    rebuilt from four-sided panels; each claw ends in a small flat, not a point.
Run: python Tools/item_models/torch_claws_round1.py   Nothing is written to Assets."""
import math, os, sys
import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, HERE)
import quadkit  # noqa: E402
import resource_items_round1 as r1  # noqa: E402
import resource_items2_round1 as b1  # noqa: E402
import resource_items3_round4 as m4  # noqa: E402
import resource_items5_round6 as rope6  # noqa: E402
import wooden_club_round2 as club2  # noqa: E402
import wooden_club_round3 as club3  # noqa: E402
from make_viewer import write_viewer  # noqa: E402

vn = quadkit.vnoise
PPM = 256.0

# ---------------------------------------------------------------- torch (built along +x, the handle's foot at 0)
HANDLE_END, HEAD0, HEAD1 = 0.53, 0.495, 0.70
LASH0, LASH1 = 0.505, 0.541
R_HANDLE = 0.0165
HEAD_R = 0.030


def ring_x(x, r, n, phase=0.0, lump=None):
	return [(x, r * (lump(j) if lump else 1.0) * math.cos(phase + 2 * math.pi * j / n), r * (lump(j) if lump else 1.0) * math.sin(phase + 2 * math.pi * j / n)) for j in range(n)]


def torch():
	parts = []
	# handle: the club's bark, 12 sides x 5 px, whole-pixel rings along it
	xs = [0.0, 0.004, 0.012, 0.06, 0.12, 0.18, 0.24, 0.30, 0.36, 0.42, 0.48, HANDLE_END]
	ux = [int(round(x * PPM)) for x in xs]; ux[1] = max(ux[1], 1)
	r_at = lambda x: R_HANDLE * (0.9 if x < 0.005 else 1.0) * (1 + 0.04 * math.sin(x * 23.0))
	g = np.array([ring_x(x, r_at(x), 12, 0.3) + [ring_x(x, r_at(x), 12, 0.3)[0]] for x in xs])
	parts += [quadkit.skin(g, ux, [j * 5 for j in range(13)]),
			  quadkit.cap(g[0, :12], (-1, 0, 0), (150.0, 10.0), PPM, (0, 1, 0), (0, 0, 1)),
			  quadkit.cap(g[-1, :12], (1, 0, 0), (170.0, 10.0), PPM, (0, 1, 0), (0, 0, 1))]
	n_handle = sum(len(p[0]) for p in parts)
	# head: cloth wound round the top, soaked in resin and charred; a lumpy, wrapped bundle with a rounded top
	hx = [HEAD0, 0.500, 0.508, 0.541, 0.552, 0.575, 0.600, 0.625, 0.650, 0.672, 0.688, HEAD1]
	hr = [0.019, 0.026, HEAD_R, HEAD_R, 0.0315, 0.034, 0.0325, 0.0345, 0.033, 0.030, 0.026, 0.020]
	lumps = m4.lumpy(16, [(0, 1)], 77, 0.05)[0]
	g = np.array([ring_x(x, r, 16, 0.0, (lambda j: 1.0) if LASH0 <= x <= LASH1 + 0.001 else (lambda j: lumps[j])) for x, r in zip(hx, hr)])
	g = np.concatenate([g, g[:, :1]], 1)
	hux = list(r1.steps(np.array([[x, r, 0] for x, r in zip(hx, hr)])))
	HY0 = 70
	head_parts = [quadkit.skin(g, hux, [HY0 + 4 * j for j in range(17)]),
				  quadkit.grid_cap(g[-1, :16], (1, 0, 0), (100, HY0), 4, dome=0.016),
				  quadkit.grid_cap(g[0, :16], (-1, 0, 0), (100, HY0 + 20), 4)]
	n_head = sum(len(p[0]) for p in head_parts)
	parts += head_parts
	# lashing: the rope item's cord, four tight turns round the foot of the head
	turns, pitch = 4, (LASH1 - LASH0) / 4
	rr = 0.0042
	xs_l, rs_l = [], []
	for k in range(2 * turns + 1):
		xs_l.append(LASH0 + k * pitch / 2); rs_l.append(HEAD_R + rr * (1.0 if k % 2 else 0.25))
	xs_l[0] += 0.001; xs_l[-1] -= 0.001
	g = np.array([ring_x(x, r, 16, 0.2) for x, r in zip(xs_l, rs_l)]); g = np.concatenate([g, g[:, :1]], 1)
	RX0, RY0 = 150, 40
	lux = [RX0 + int(round((x - xs_l[0]) * 512)) for x in xs_l]
	for i in range(1, len(lux)):
		lux[i] = max(lux[i], lux[i - 1] + 1)
	lvy = [RY0 + 6 * j for j in range(17)]
	parts += [quadkit.skin(g, lux, lvy),
			  quadkit.grid_cap(g[0, :16], (-1, 0, 0), (RX0 + 30, RY0), 2),
			  quadkit.grid_cap(g[-1, :16], (1, 0, 0), (RX0 + 40, RY0), 2)]
	m = quadkit.to_mesh(parts)
	quadkit.settle_peaks(m, 40.0)

	# texture
	src = np.asarray(Image.open(club2.BARK).convert("RGB")).astype(float)
	tex = np.zeros((256, 256, 3)) + np.array([60, 44, 32.0])
	band = src[club3.BY:club3.BY + club3.BH, club3.BX:club3.BX + 140].copy()
	tex[:60, :140] = band; tex[60:62, :140] = band[:2]
	endg = np.asarray(Image.open(club3.BARK_CAP).convert("RGB")).astype(float)
	tex[2:18, 142:158] = endg[56:72, 56:72]; tex[2:18, 162:178] = endg[64:80, 56:72]
	# the head: charred cloth wound round, painted from where each pixel sits
	hm = quadkit.to_mesh(head_parts)
	hm.tris = m.tris[n_handle:n_handle + n_head]

	def cloth(P):
		x = P[:, 0]; a = np.arctan2(P[:, 2], P[:, 1])
		wind = np.mod((x - HEAD0) / 0.019 + a / (2 * math.pi) * 1.0, 1.0)            # strips of cloth wound round, overlapping
		edge = np.clip((wind - 0.88) / 0.08, 0, 1)
		burn = np.clip((x - 0.55) / 0.12, 0, 1)                                        # charred black toward the top
		n1 = vn(P[:, 0] * 60, P[:, 1] * 60, P[:, 2] * 60, 5); n2 = vn(P[:, 0] * 160, P[:, 1] * 160, P[:, 2] * 160, 6)
		cloth_c = np.array([92, 72, 52.0]) * (0.85 + 0.25 * n1)[:, None]
		char = np.array([30, 25, 22.0]) * (0.8 + 0.5 * n2)[:, None]
		t = np.clip(burn + 0.35 * (n1 - 0.5), 0, 1)[:, None]
		col = cloth_c * (1 - t) + char * t
		resin = np.clip((vn(P[:, 0] * 30, P[:, 1] * 30, P[:, 2] * 30, 8) - 0.62) / 0.1, 0, 1)[:, None] * 0.6   # dark tarry resin soaked in
		col = col * (1 - resin) + np.array([48, 30, 18.0]) * resin
		col *= (1 - 0.35 * edge)[:, None]
		return col
	img = np.asarray(quadkit.paint_by_position(hm, cloth, fill=(40, 32, 26))).astype(float)
	mask = np.zeros((256, 256), bool); mask[HY0:HY0 + 64 + 1, :] = True
	head_u1 = int(hux[-1]) + 1
	tex[HY0:HY0 + 64, :head_u1] = img[HY0:HY0 + 64, :head_u1]
	tex[HY0:HY0 + 40, 100:120] = img[HY0:HY0 + 40, 100:120]
	# the lashing: the rope item's cords running round (8 px per cord, 16 corners = 8 cords across... the cord runs round)
	Wl, Hl = lux[-1] - RX0, lvy[-1] - RY0
	cords = np.transpose(rope6.paint_cords(Wl, Hl, Hl, turns, 0.05 * 512, 9, np.array([200, 154, 108.0]), np.array([104, 74, 48.0])), (1, 0, 2))
	tex[RY0:RY0 + Hl, RX0:RX0 + Wl] = cords
	tex[RY0:RY0 + 12, RX0 + 28:RX0 + 50] = np.array([150, 112, 78.0])
	fire = dict(bed=HEAD0 + 0.1 * (HEAD1 - HEAD0), height=0.34, width=0.08)
	return m, b1.img(tex), fire


# ---------------------------------------------------------------- badger claws (built with +x up)
def to_study(p):
	return (p[1], p[0], -p[2])                                     # from the game's lying frame (Y up) to ours (+x up)


def claw_path(z, L):
	B = np.array([-0.040, 0.022, z * 0.85]); C = np.array([0.040, 0.036, z * 1.08]); T = np.array([0.086 * L, 0.004, z * 1.22])     # rooted well inside the paw
	s = np.linspace(0, 1, 11)[:, None]
	return (1 - s) ** 2 * B + 2 * (1 - s) * s * C + s ** 2 * T


def claws():
	parts, rows = [], []
	# the paw: a dark, lumpy pad lying flat
	n, height, seed = 16, 0.046, 91
	levels = [(0.0, 0.70), (0.06, 0.94), (0.22, 1.0), (0.45, 0.95), (0.68, 0.80), (0.86, 0.55)]
	out = m4.outline_from([(0.050, 0.0), (0.036, 0.042), (-0.004, 0.057), (-0.040, 0.040), (-0.050, 0.0), (-0.038, -0.042), (0.0, -0.057), (0.036, -0.040)], n)
	lumps = m4.lumpy(n, levels, seed, 0.08); lumps[:] = lumps[2]
	g = np.array([[(h * height, -0.036 + k * lumps[i, j % n] * out[j % n][0], k * lumps[i, j % n] * out[j % n][1]) for j in range(n + 1)] for i, (h, k) in enumerate(levels)])
	prof = np.array([[h * height, k * 0.05, 0] for h, k in levels])
	ux = r1.steps(prof); vy = r1.steps(np.array([(0, y, z) for y, z in out + [out[0]]]))
	W, H = int(ux[-1]), int(vy[-1])
	paw = [quadkit.skin(g, list(ux), list(vy)), quadkit.grid_cap(g[-1, :n], (1, 0, 0), (W + 4, 4), 5, dome=0.012),
		   quadkit.grid_cap(g[0, :n], (-1, 0, 0), (W + 4, 30), 5)]
	n_paw = sum(len(p[0]) for p in paw)
	parts += paw
	# five claws, fanning forward and curving down; laterally flattened, each ending in a small flat
	cy0 = 100
	for k, (z, L) in enumerate(zip([-0.036, -0.018, 0.0, 0.018, 0.036], [0.82, 0.95, 1.0, 0.95, 0.80])):
		P = claw_path(z, L)
		Tn = np.gradient(P, axis=0); Tn /= np.linalg.norm(Tn, axis=1, keepdims=True)
		ring_all = []
		for i, p in enumerate(P):
			s = i / (len(P) - 1); r = 0.0085 * (1 - s) + 0.0024 * s
			up = np.array([0, 1.0, 0]); Nn = up - (up @ Tn[i]) * Tn[i]; Nn /= np.linalg.norm(Nn); Bn = np.cross(Tn[i], Nn)
			ring = [to_study(p + Nn * r * math.cos(2 * math.pi * j / 8) + Bn * 0.72 * r * math.sin(2 * math.pi * j / 8)) for j in range(8)]
			ring_all.append(ring + [ring[0]])
		g = np.array(ring_all)
		cux = list(r1.steps(np.array([to_study(p) for p in P]))); cvy = [cy0 + k * 18 + 2 * j for j in range(9)]  # 8 sides x 2 px
		parts += [quadkit.skin(g, cux, cvy), quadkit.grid_cap(g[-1, :8], tuple(to_study(Tn[-1])), (80, cy0 + k * 18), 2),
				  quadkit.grid_cap(g[0, :8], tuple(to_study(-Tn[0])), (90, cy0 + k * 18), 2)]
		rows.append((cy0 + k * 18, int(cux[-1])))
	m = quadkit.to_mesh(parts)
	quadkit.settle_peaks(m, 40.0)
	tex = np.zeros((256, 256, 3)) + np.array([200, 188, 160.0])

	def fur(P):
		s = vn(P[:, 1] * 45, P[:, 2] * 170, P[:, 0] * 170, 3); b = vn(P[:, 0] * 25, P[:, 1] * 25, P[:, 2] * 25, 4)
		col = np.array([40, 37, 35.0]) + (np.array([84, 77, 70.0]) - np.array([40, 37, 35.0])) * np.clip(0.2 + 0.55 * s + 0.35 * (b - 0.5), 0, 1)[:, None]
		under = np.clip(1 - P[:, 0] / 0.008, 0, 1)[:, None] * 0.3
		return col * (1 - under)
	pm = quadkit.to_mesh(paw); pm.tris = m.tris[:n_paw]
	img = np.asarray(quadkit.paint_by_position(pm, fur, fill=(48, 44, 41))).astype(float)
	tex[:96, :] = img[:96, :]
	rng = np.random.default_rng(5)
	for y0, Lp in rows:                                              # horn: darker where it leaves the paw, pale toward the tip
		u = np.arange(Lp)[None, :] / max(Lp - 1, 1)
		col = np.array([128, 112, 88.0]) * (1 - u[..., None] ** 0.6) + np.array([222, 210, 182.0]) * (u[..., None] ** 0.6)
		col = col * (0.94 + 0.08 * rng.random((16, 1, 1))) + np.zeros((16, Lp, 3))
		tex[y0:y0 + 16, :Lp] = col
		tex[y0:y0 + 8, 80:96] = np.array([224, 212, 186.0])
	return m, b1.img(tex)


def main():
	tm, tt, fire = torch(); cm, ct = claws()
	for nm, m in (("torch", tm), ("badger claws", cm)):
		_, _, bad, _, _ = quadkit.peaks(m, 40.0)
		quadkit.panelize(m, name=nm); lo, hi = m.bounds()
		print(f"   size {np.round(hi - lo, 3)}, corners sticking out {len(bad)}")
	quadkit.smooth(cm, crease_deg=70)
	write_viewer(os.path.join(HERE, "preview", "variants", "torch_claws_viewer.html"), "Torch and badger claws viewer",
				 [("Torch: fire wraps the head", tm, tt), ("Torch: slow, full fire", tm, tt), ("Torch: fire on top", tm, tt), ("Badger claws", cm, ct)])
	import torch_fire_view
	lo, hi = tm.bounds(); cx = (lo[0] + hi[0]) / 2                                       # the viewer centres the model
	bed = fire["bed"] - cx
	torch_fire_view.add_fire(os.path.join(HERE, "preview", "variants", "torch_claws_viewer.html"), [
		dict(idx=0, bed=bed, height=0.30, width=0.085, front=True, embers=0, life=0.9, fps=6),                          # over the head, wrapping it
		dict(idx=1, bed=bed, height=0.42, width=0.10, flames=7, licks=2, embers=0, life=1.15, fps=5, glow=0.5),          # taller, fuller, slower, no sparks
		dict(idx=2, bed=HEAD1 - 0.012 - cx, height=0.34, width=0.08, embers=1, life=0.85, fps=6)])                       # the classic: on top of the head
	print("wrote viewer")


if __name__ == "__main__":
	main()
