"""Read the meshes out of a binary FBX (the 7.x files Blender writes) with no Blender: positions, triangles, UVs.
read_fbx(path) -> {geometry name: (tris (n,3,3) float, uvs (n,3,2) float)} in the file's own units and axes.
Only what the item viewer needs; skeletons, animation and materials are ignored."""
import struct, zlib
import numpy as np


def _nodes(d, pos, end, wide):
	out = []
	hdr = 25 if wide else 13
	while pos < end - hdr + 1:
		if wide:
			end_off, nprops, plen = struct.unpack_from("<QQQ", d, pos); p = pos + 24
		else:
			end_off, nprops, plen = struct.unpack_from("<III", d, pos); p = pos + 12
		if end_off == 0:
			break
		nl = d[p]; name = d[p + 1:p + 1 + nl].decode("latin1"); p += 1 + nl
		props, q = [], p
		for _ in range(nprops):
			t = chr(d[q]); q += 1
			if t in "CYIFDL":
				fmt = {"C": "<?", "Y": "<h", "I": "<i", "F": "<f", "D": "<d", "L": "<q"}[t]
				props.append(struct.unpack_from(fmt, d, q)[0]); q += struct.calcsize(fmt)
			elif t in "fdlib":
				n, enc, clen = struct.unpack_from("<III", d, q); q += 12
				raw = d[q:q + clen]; q += clen
				if enc == 1:
					raw = zlib.decompress(raw)
				props.append(np.frombuffer(raw, {"f": "<f4", "d": "<f8", "l": "<i8", "i": "<i4", "b": "u1"}[t], count=n))
			else:  # S, R
				n = struct.unpack_from("<I", d, q)[0]; q += 4
				props.append(d[q:q + n]); q += n
		out.append((name, props, _nodes(d, p + plen, end_off, wide)))
		pos = end_off
	return out


def read_fbx(path):
	d = open(path, "rb").read()
	version = struct.unpack_from("<I", d, 23)[0]
	top = _nodes(d, 27, len(d), version >= 7500)
	child = lambda node, name: next((c for c in node[2] if c[0] == name), None)
	meshes = {}
	for objs in (n for n in top if n[0] == "Objects"):
		for g in (n for n in objs[2] if n[0] == "Geometry"):
			name = g[1][1].split(b"\x00")[0].decode("latin1")
			v = np.asarray(child(g, "Vertices")[1][0], float).reshape(-1, 3)
			idx = np.asarray(child(g, "PolygonVertexIndex")[1][0])
			uvn = child(g, "LayerElementUV")
			uv = np.asarray(child(uvn, "UV")[1][0], float).reshape(-1, 2) if uvn else None
			uvi = child(uvn, "UVIndex") if uvn else None
			uvi = np.asarray(uvi[1][0]) if uvi else None
			tris, uvs, poly = [], [], []
			for k, i in enumerate(idx):
				poly.append((i if i >= 0 else ~i, k))
				if i < 0:
					for a in range(1, len(poly) - 1):
						corners = (poly[0], poly[a], poly[a + 1])
						tris.append([v[c[0]] for c in corners])
						uvs.append([uv[uvi[c[1]] if uvi is not None else c[1]] for c in corners] if uv is not None else [(0, 0)] * 3)
					poly = []
			meshes[name] = (np.array(tris), np.array(uvs))
	return meshes
