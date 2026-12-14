"""
Build menu icons: one render per build piece, made from the piece's own prefab and models.

For every piece in Assets/data/build_pieces.json that the menu offers (not hidden, has a prefab) this script walks
the prefab's GameObject tree, rebuilds every enabled ModelRenderer in engine space - the vmdl's mesh file (FBX / OBJ,
the vmdl's import filter and first LOD only), the vmdl material remaps or the renderer's MaterialOverride, the vmat's
TextureColor (point filtered), the renderer Tint (a build_wood_* root renderer takes the catalog fallbackColor, as BuildPieceVisual does in game),
the prefab transforms - and renders it with a sun + sky on a
transparent background. Output: Assets/ui/build/<piece id>.png (256 px), which the piece's "icon" field points at.

Framing: orthographic, a 3/4 view from the piece's front-right and above (another quarter view only when it shows
at least ALT_VIEW_GAIN more of the model - the 45 deg roofs, which the default sees edge-on from below). Size siblings (wall 2x2 / 2x1 / 1x1, trap small / large, the 1 m
and 2 m beams ...) share the largest sibling's frame so the smaller piece reads smaller.

Axes: a reimported FBX / OBJ lands in Blender as the artist authored it; engine = (-y, x, z) of that (AGENTS.md,
KNOWLEDGE [model]). FBX import_scale applies to centimetres (FBX unit), OBJ import_scale to the file's metres.
models/dev/box.vmdl is the engine's 50 u cube, centred.

Run from the repo root:
  "C:/Program Files/Blender Foundation/Blender 5.1/blender.exe" -b --python Blender/scripts/create_build_icons.py
  ... -- workbench chest           only those piece ids
"""

import bpy, bmesh, json, math, os, re, sys
from mathutils import Matrix, Quaternion, Vector

REPO = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
ASSETS = os.path.join(REPO, "Assets")
OUT_DIR = os.path.join(ASSETS, "ui", "build")
SIZE = 256
U = 1.0 / 40.0            # engine units -> Blender metres for the render scene (scale is irrelevant to an ortho icon)
VIEW_YAW = -38.0          # degrees from engine +X (front) toward -Y (the piece's right)
ALT_YAWS = (38.0, 180.0 - 38.0, 180.0 + 38.0)   # other quarter views, used only when one shows clearly more
ALT_VIEW_GAIN = 1.25      # ... at least this much more lit-side area than the default view (roofs seen edge-on)
VIEW_PITCH = 28.0         # degrees above the horizon
FILL = 0.92               # fraction of the frame the largest sibling fills
DEV_BOX = "models/dev/box.vmdl"
DEV_BOX_SIZE = 50.0
SIZE_SUFFIX = re.compile(r"_(\d+m\d+m|\d+m|small|large)$")


# ---------------------------------------------------------------- data

def load_jsonc(path):
	text = open(path, encoding="utf-8").read()
	text = re.sub(r"^\s*//.*$", "", text, flags=re.M)
	text = re.sub(r",(\s*[\]}])", r"\1", text)
	return json.loads(text)


def asset(rel):
	return os.path.join(ASSETS, rel.replace("/", os.sep))


def vec(s, n=3, default=0.0):
	if not s:
		return [default] * n
	return [float(v) for v in str(s).split(",")][:n]


def parse_vmdl(rel):
	text = open(asset(rel), encoding="utf-8").read()
	remaps = dict(re.findall(r'from\s*=\s*"([^"]+)"\s*to\s*=\s*"([^"]+)"', text))
	m = re.search(r'global_default_material\s*=\s*"([^"]*)"', text)
	default_mat = m.group(1) if m else ""
	render_list = text.split('"RenderMeshList"', 1)[1] if '"RenderMeshList"' in text else ""
	render_list = render_list.split('"LODGroupList"', 1)[0]
	first_lod = None
	lm = re.search(r'"LODGroup".*?meshes\s*=\s*\[([^\]]*)\]', text, re.S)
	if lm:
		first_lod = set(re.findall(r'"([^"]+)"', lm.group(1)))
	files = []
	for block in render_list.split('"RenderMeshFile"')[1:]:
		name = re.search(r'name\s*=\s*"([^"]*)"', block)
		name = name.group(1) if name else ""
		if first_lod is not None and name not in first_lod:
			continue
		fn = re.search(r'filename\s*=\s*"([^"]+)"', block).group(1)
		sc = re.search(r'import_scale\s*=\s*([-0-9.]+)', block)
		ex = re.search(r'exclude_by_default\s*=\s*(\w+)', block)
		ls = re.search(r'exception_list\s*=\s*\[([^\]]*)\]', block)
		files.append({
			"file": fn,
			"scale": float(sc.group(1)) if sc else 1.0,
			"exclude_by_default": bool(ex and ex.group(1) == "true"),
			"exceptions": re.findall(r'"([^"]+)"', ls.group(1)) if ls else [],
		})
	return {"remaps": remaps, "default": default_mat, "files": files}


def parse_vmat(rel):
	out = {"shader": "", "color": None, "glow": None, "tint": (1, 1, 1), "rough": 0.85, "tile_m": 0.0}
	if not rel or not os.path.exists(asset(rel)):
		return out
	for key, val in re.findall(r'^\s*(\w+)\s+"([^"]*)"', open(asset(rel), encoding="utf-8").read(), re.M):
		if key == "shader":
			out["shader"] = val
		elif key == "TextureColor":
			out["color"] = val
		elif key in ("TextureGlow", "TextureSelfIllum"):
			out["glow"] = val
		elif key == "g_vColorTint":
			out["tint"] = tuple(float(v) for v in val.strip("[]").split()[:3])
		elif key in ("PixelRoughness", "HubRoughness"):
			out["rough"] = float(val)
		elif key == "HubTileMeters":
			out["tile_m"] = float(val)
	return out


def prefab_parts(prefab_rel):
	"""[(world matrix in engine units, ModelRenderer dict)] for every enabled, visible renderer."""
	root = json.load(open(asset(prefab_rel), encoding="utf-8"))["RootObject"]
	parts = []

	def walk(go, parent, is_root=True):
		if go.get("Enabled") is False:
			return
		p = vec(go.get("Position"))
		q = vec(go.get("Rotation"), 4, 0.0) if go.get("Rotation") else [0, 0, 0, 1]
		s = vec(go.get("Scale"), 3, 1.0) if go.get("Scale") else [1, 1, 1]
		local = (Matrix.Translation(p) @ Quaternion((q[3], q[0], q[1], q[2])).to_matrix().to_4x4()
				@ Matrix.Diagonal((s[0], s[1], s[2], 1.0)))
		world = parent @ local
		for c in go.get("Components", []):
			if c.get("__type") not in ("Sandbox.ModelRenderer", "Sandbox.SkinnedModelRenderer"):
				continue
			if c.get("__enabled") is False or c.get("RenderType") == "ShadowsOnly" or not c.get("Model"):
				continue
			parts.append((world, dict(c, _root=is_root)))
		for ch in go.get("Children", []):
			walk(ch, world, False)

	walk(root, Matrix.Identity(4))
	return parts


# ---------------------------------------------------------------- blender scene

_images = {}
_materials = {}


def image(rel):
	if rel not in _images:
		path = asset(rel)
		_images[rel] = bpy.data.images.load(path, check_existing=True) if os.path.exists(path) else None
	return _images[rel]


def material(vmat_rel, tint, box_projected):
	key = (vmat_rel, tuple(round(t, 3) for t in tint), box_projected)
	if key in _materials:
		return _materials[key]
	vm = parse_vmat(vmat_rel)
	mat = bpy.data.materials.new(f"m{len(_materials)}")
	mat.use_nodes = True
	nt = mat.node_tree
	bsdf = nt.nodes["Principled BSDF"]
	bsdf.inputs["Roughness"].default_value = vm["rough"]
	bsdf.inputs["Specular IOR Level"].default_value = 0.25
	col = [tint[i] * vm["tint"][i] for i in range(3)]

	def tex_node(rel):
		img = image(rel) if rel else None
		if img is None:
			return None
		n = nt.nodes.new("ShaderNodeTexImage")
		n.image = img
		n.interpolation = "Closest"
		if vm["tile_m"] > 0 or box_projected:
			# Hub surfaces tile in world metres; dev boxes carry no authored UVs worth trusting -> box projection.
			n.projection = "BOX"
			n.projection_blend = 0.0
			co = nt.nodes.new("ShaderNodeTexCoord")
			mp = nt.nodes.new("ShaderNodeMapping")
			if vm["tile_m"] > 0:
				# world position is in metres here (engine units * U), the hub shader tiles every HubTileMeters
				geo = nt.nodes.new("ShaderNodeNewGeometry")
				nt.links.new(geo.outputs["Position"], mp.inputs["Vector"])
				mp.inputs["Scale"].default_value = (1.0 / vm["tile_m"],) * 3
			else:
				nt.links.new(co.outputs["Generated"], mp.inputs["Vector"])
			nt.links.new(mp.outputs["Vector"], n.inputs["Vector"])
		return n

	ct = tex_node(vm["color"])
	if ct is not None:
		mul = nt.nodes.new("ShaderNodeMix")
		mul.data_type = "RGBA"
		mul.blend_type = "MULTIPLY"
		mul.inputs["Factor"].default_value = 1.0
		nt.links.new(ct.outputs["Color"], mul.inputs["A"])
		mul.inputs["B"].default_value = (*col, 1.0)
		nt.links.new(mul.outputs["Result"], bsdf.inputs["Base Color"])
	else:
		bsdf.inputs["Base Color"].default_value = (*[c * 0.8 for c in col], 1.0)
	gt = tex_node(vm["glow"])
	if gt is not None:
		nt.links.new(gt.outputs["Color"], bsdf.inputs["Emission Color"])
		bsdf.inputs["Emission Strength"].default_value = 1.5
	_materials[key] = mat
	return mat


_mesh_cache = {}


def import_mesh_file(rel, scale, exclude_by_default, exceptions):
	"""Mesh objects of one RenderMeshFile, as (mesh datablock, engine-space matrix, [source material names])."""
	key = (rel, scale, exclude_by_default, tuple(exceptions))
	if key in _mesh_cache:
		return _mesh_cache[key]
	before = set(bpy.data.objects)
	path = asset(rel)
	if rel.lower().endswith(".fbx"):
		bpy.ops.import_scene.fbx(filepath=path)
		unit = 100.0 * scale           # Blender metres -> FBX centimetres -> engine units
	else:
		bpy.ops.wm.obj_import(filepath=path)
		unit = scale
	new = [o for o in bpy.data.objects if o not in before]
	to_engine = Matrix(((0, -1, 0, 0), (1, 0, 0, 0), (0, 0, 1, 0), (0, 0, 0, 1))) @ Matrix.Scale(unit, 4)
	out = []
	for o in new:
		if o.type != "MESH":
			continue
		base = o.name.split(".")[0]
		if re.search(r"_lod[1-9]$", base, re.I):
			continue
		if exclude_by_default and base not in exceptions:
			continue
		if not exclude_by_default and base in exceptions:
			continue
		me = o.data.copy()
		me.transform(o.matrix_world)
		out.append((me, to_engine, [m.name.split(".")[0] if m else "" for m in o.data.materials]))
	for o in new:
		bpy.data.objects.remove(o, do_unlink=True)
	_mesh_cache[key] = out
	return out


def dev_box_mesh():
	if "devbox" in bpy.data.meshes:
		return bpy.data.meshes["devbox"]
	me = bpy.data.meshes.new("devbox")
	bm = bmesh.new()
	bmesh.ops.create_cube(bm, size=DEV_BOX_SIZE)
	bm.to_mesh(me)
	bm.free()
	return me


def resolve_material(name, vmdl):
	for cand in (name, name + ".vmat"):
		if cand in vmdl["remaps"]:
			return vmdl["remaps"][cand]
	return vmdl["default"]


def build_piece(piece_id, prefab_rel, fallback_color):
	"""Link the piece's renderers into the scene; returns the created objects (Blender metres, engine axes)."""
	objs = []
	is_kit = piece_id.lower().startswith("build_wood_")
	catalog_tint = vec(fallback_color, 3, 1.0) if fallback_color else [1, 1, 1]
	for world, comp in prefab_parts(prefab_rel):
		model = comp["Model"]
		tint = vec(comp.get("Tint"), 3, 1.0) if comp.get("Tint") else [1, 1, 1]
		override = comp.get("MaterialOverride")
		if is_kit and comp["_root"]:
			# BuildPieceVisual.Ensure swaps a kit piece's root renderer for a Visual child tinted with the catalog colour
			tint = catalog_tint
		meshes = []
		if model == DEV_BOX:
			meshes = [(dev_box_mesh(), Matrix.Identity(4), [""])]
			vmdl = {"remaps": {}, "default": ""}
		else:
			if not os.path.exists(asset(model)):
				print(f"[icons] missing model {model}")
				continue
			vmdl = parse_vmdl(model)
			for f in vmdl["files"]:
				meshes += import_mesh_file(f["file"], f["scale"], f["exclude_by_default"], f["exceptions"])
		for me, to_engine, mat_names in meshes:
			o = bpy.data.objects.new("part", me)
			o.matrix_world = Matrix.Scale(U, 4) @ world @ to_engine
			bpy.context.scene.collection.objects.link(o)
			o.data = me.copy()
			# replace the slots in place: materials.clear() would reset every face to slot 0
			for i, mn in enumerate(mat_names):
				vm = override or resolve_material(mn, vmdl)
				m = material(vm, tint, model == DEV_BOX)
				if i < len(o.data.materials):
					o.data.materials[i] = m
				else:
					o.data.materials.append(m)
			for poly in o.data.polygons:
				poly.use_smooth = False
			objs.append(o)
	return objs


# ---------------------------------------------------------------- render

def view_axes(yaw_deg=VIEW_YAW):
	yaw, pitch = math.radians(yaw_deg), math.radians(VIEW_PITCH)
	back = Vector((math.cos(pitch) * math.cos(yaw), math.cos(pitch) * math.sin(yaw), math.sin(pitch)))
	right = Vector((0, 0, 1)).cross(back).normalized()
	up = back.cross(right).normalized()
	return back, right, up


def visible_area(objs, yaw_deg):
	"""Projected area of the faces turned toward the camera - how much of the model this view shows."""
	back = view_axes(yaw_deg)[0]
	total = 0.0
	for o in objs:
		nm = o.matrix_world.to_3x3()
		for poly in o.data.polygons:
			n = nm @ poly.normal
			total += max(0.0, n.normalized().dot(back)) * poly.area * n.length
	return total


def best_yaw(objs):
	base = visible_area(objs, VIEW_YAW)
	best, best_area = VIEW_YAW, base * ALT_VIEW_GAIN
	for y in ALT_YAWS:
		a = visible_area(objs, y)
		if a > best_area:
			best, best_area = y, a
	return best


def projected_extent(objs, yaw_deg=VIEW_YAW):
	back, right, up = view_axes(yaw_deg)
	xs, ys = [], []
	for o in objs:
		mw = o.matrix_world
		for v in o.data.vertices:
			w = mw @ v.co
			xs.append(w.dot(right))
			ys.append(w.dot(up))
	if not xs:
		return None
	return min(xs), max(xs), min(ys), max(ys)


def setup_scene():
	scene = bpy.context.scene
	scene.render.engine = "BLENDER_EEVEE"
	scene.render.resolution_x = scene.render.resolution_y = SIZE
	scene.render.film_transparent = True
	scene.render.image_settings.file_format = "PNG"
	scene.render.image_settings.color_mode = "RGBA"
	scene.view_settings.view_transform = "Standard"
	scene.render.filter_size = 0.75
	world = bpy.data.worlds.new("sky")
	world.use_nodes = True
	world.node_tree.nodes["Background"].inputs["Color"].default_value = (0.55, 0.62, 0.72, 1.0)
	world.node_tree.nodes["Background"].inputs["Strength"].default_value = 0.9
	scene.world = world
	sun = bpy.data.objects.new("sun", bpy.data.lights.new("sun", "SUN"))
	sun.data.energy = 3.2
	sun.data.color = (1.0, 0.96, 0.88)
	sun.data.angle = math.radians(3)
	# from front-left, high: lights the faces the 3/4 camera sees, shadow falls back-right
	sun.rotation_euler = (math.radians(50), 0, math.radians(-120))
	scene.collection.objects.link(sun)
	cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
	cam.data.type = "ORTHO"
	scene.collection.objects.link(cam)
	scene.camera = cam
	return cam


def render(cam, objs, ortho, yaw_deg, out_path):
	back, right, up = view_axes(yaw_deg)
	x0, x1, y0, y1 = projected_extent(objs, yaw_deg)
	centre = right * ((x0 + x1) * 0.5) + up * ((y0 + y1) * 0.5)
	depth = 50.0
	cam.location = centre + back * depth
	cam.rotation_euler = back.to_track_quat("Z", "Y").to_euler()
	cam.data.ortho_scale = ortho
	cam.data.clip_end = depth * 4
	bpy.context.scene.render.filepath = out_path
	bpy.ops.render.render(write_still=True)


def family(piece_id):
	return SIZE_SUFFIX.sub("", piece_id)


def main():
	only = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
	data = load_jsonc(os.path.join(ASSETS, "data", "build_pieces.json"))
	pieces = [p for p in data["buildPieces"] if p.get("prefab") and not p.get("hidden")]

	bpy.ops.wm.read_factory_settings(use_empty=True)
	cam = setup_scene()

	# pass 1: build every piece once to measure its projected size, grouped by size family
	extents, yaws = {}, {}
	for p in pieces:
		objs = build_piece(p["id"], p["prefab"], p.get("fallbackColor"))
		if objs:
			yaws[p["id"]] = best_yaw(objs)
			ext = projected_extent(objs, yaws[p["id"]])
			extents[p["id"]] = max(ext[1] - ext[0], ext[3] - ext[2])
		for o in objs:
			bpy.data.objects.remove(o, do_unlink=True)
	fam_size = {}
	for pid, s in extents.items():
		fam_size[family(pid)] = max(fam_size.get(family(pid), 0.0), s)

	os.makedirs(OUT_DIR, exist_ok=True)
	for p in pieces:
		pid = p["id"]
		if only and pid not in only:
			continue
		if pid not in extents:
			print(f"[icons] {pid}: nothing to render")
			continue
		objs = build_piece(p["id"], p["prefab"], p.get("fallbackColor"))
		out = os.path.join(OUT_DIR, f"{pid}.png")
		render(cam, objs, fam_size[family(pid)] / FILL, yaws[pid], out)
		print(f"[icons] {pid} -> {os.path.relpath(out, REPO)} (yaw {yaws[pid]:.0f})")
		for o in objs:
			bpy.data.objects.remove(o, do_unlink=True)


if __name__ == "__main__":      # create_item_icons.py imports this file for its helpers
	main()
