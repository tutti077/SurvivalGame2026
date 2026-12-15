"""
Item icons: one render of every item's own model (Mark 2026-12-10: "take updated pictures of the item models so we can
use it in our ui and our tasklist docs").

For every id in Assets/data/item_world_models.json this renders the model the item drops as - the vmdl's mesh file, its
material's TextureColor (point filtered), flat or smooth as the vmat's PixelFlatShading says - on a transparent
background, 256 px, and writes it to the item's "icon" path (resources.json, augment_definitions.json,
crafting_recipes.json, food_items.json; Assets/ui/items/...). The inventory, the crafting menu, the tuning editor and
the task list all read that one file. A model id with no item row (the arrows that are only ammunition models) goes to
Tools/task_list/previews/auto/<model path>.png instead, where the task list finds it.

Framing, in engine space (helpers shared with create_build_icons.py):
  held    long tools and weapons (butt at the origin): seen from the side, turned so the handle runs from the bottom
          left to the head at the top right;
  flat    things that lie flat (pelts, folded clothes, feathers, fish): seen from well above, the long side on the diagonal;
  stand   everything else: a 3/4 view from the front-right and above; a plaque (trophies) from the side its head is on.
The light comes from the upper left of the picture whatever the view.

Run from the repo root (plain Python starts Blender, then shrinks the pictures to 255 colours):
  python Blender/scripts/create_item_icons.py
  python Blender/scripts/create_item_icons.py axe_stone resource_flint     only those item ids
  python Blender/scripts/create_item_icons.py --sheets <folder>            also contact sheets of everything rendered
"""

import json, math, os, re, subprocess, sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.abspath(os.path.join(HERE, "..", ".."))
ASSETS = os.path.join(REPO, "Assets")
AUTO = os.path.join(REPO, "Tools", "task_list", "previews", "auto")
BLENDER = "C:/Program Files/Blender Foundation/Blender 5.1/blender.exe"
ICON_SOURCES = ("resources.json", "augment_definitions.json", "crafting_recipes.json", "food_items.json")
SIZE = 256
FILL = 0.9
HELD_FOLDERS = ("tools", "weapons")
VIEW_OVERRIDES = {       # item id -> (case, yaw, pitch) where the automatic view reads badly
	# Fish lie on one flank; the automatic flat view from above (yaw -135, pitch 58) drew them belly-up with the
	# head up to the right (Mark 2026-12-15: "All the fish ui images are upside down"). Seen from below on the
	# other diagonal, the head still runs up to the right and the dorsal fin is on top. Worked out from the old
	# icons, not yet rendered: check the first Blender re-run. The committed PNGs were mirrored across each
	# fish's own long axis as a stand-in until then.
	# Mark 2026-12-15: "Wire stripper item ui image is from a bad angle" - the held view saw it edge-on; from well
	# above the handles splay in a V (the committed PNG is the stand-in Tools/item_icons/render_item_icon.py view).
	"tool_wireStripper": ("flat", -135.0, 72.0),
	**{f"fish_{n}": ("flat", -45.0, -58.0) for n in (
		"bass", "bluegill", "catfish", "eel", "perch", "pickerel", "pike", "sunfish", "trout", "walleye")},
}


def load_jsonc(path):
	sys.path.insert(0, os.path.join(REPO, "Tools", "tuning_editor"))
	import jsonc_edit as J      # the data files carry comments
	with open(path, encoding="utf-8") as f:
		return J.to_plain(J.parse(f.read()))


def icon_paths():
	"""item id (lower case) -> its icon path below Assets, first data file wins (the order ResourceCatalog asks in)."""
	icons = {}

	def walk(node):
		if isinstance(node, dict):
			if isinstance(node.get("id"), str) and node.get("icon"):
				icons.setdefault(node["id"].lower(), node["icon"])
			for v in node.values():
				walk(v)
		elif isinstance(node, list):
			for v in node:
				walk(v)

	for name in ICON_SOURCES:
		walk(load_jsonc(os.path.join(ASSETS, "data", name)))
	return icons


def jobs(only):
	"""[{id, model, out}] - one per item id; ids that share a model each get their own picture."""
	icons = icon_paths()
	models = load_jsonc(os.path.join(ASSETS, "data", "item_world_models.json"))["models"]
	out = []
	for iid, model in models.items():
		model = model[0] if isinstance(model, list) else model
		if only and iid not in only:
			continue
		icon = icons.get(iid.lower())
		if icon:
			path = os.path.join(ASSETS, os.path.splitext(icon)[0].replace("/", os.sep) + ".png")
		else:
			path = os.path.join(AUTO, os.path.splitext(model)[0].split("/", 1)[1].replace("/", os.sep) + ".png")
		out.append({"id": iid, "model": model, "out": path, "icon": bool(icon)})
	return out


def main():
	args = sys.argv[1:]
	sheets = None
	if "--sheets" in args:
		i = args.index("--sheets")
		sheets = args[i + 1]
		del args[i:i + 2]
	work = jobs(set(args))
	if not work:
		print("No item id matched.")
		return 1
	job_file = os.path.join(os.environ.get("TEMP", HERE), "item_icon_jobs.json")
	with open(job_file, "w", encoding="utf-8") as f:
		json.dump(work, f)
	print(f"Rendering {len(work)} item pictures...")
	try:
		code = subprocess.call([os.environ.get("BLENDER_EXE", BLENDER), "-b", "--factory-startup", "--python",
								os.path.abspath(__file__), "--", job_file])
	finally:
		os.remove(job_file)
	from PIL import Image
	done = [j for j in work if os.path.isfile(j["out"])]
	for j in done:      # 255 colours: a third of the file size, and these flat-shaded low-res models have few colours anyway
		Image.open(j["out"]).convert("RGBA").quantize(colors=255, method=Image.Quantize.FASTOCTREE).save(j["out"], optimize=True)
	if sheets:
		os.makedirs(sheets, exist_ok=True)
		per, cell = 60, 136
		for n in range(0, len(done), per):
			part = done[n:n + per]
			sheet = Image.new("RGBA", (10 * cell, ((len(part) + 9) // 10) * cell), (70, 72, 78, 255))
			for k, j in enumerate(part):
				im = Image.open(j["out"]).convert("RGBA").resize((128, 128), Image.LANCZOS)
				sheet.paste(im, ((k % 10) * cell + 4, (k // 10) * cell + 4), im)
			sheet.save(os.path.join(sheets, f"sheet_{n // per:02d}.png"))
			with open(os.path.join(sheets, f"sheet_{n // per:02d}.txt"), "w", encoding="utf-8") as f:
				for k in range(0, len(part), 10):
					f.write("  ".join(j["id"] for j in part[k:k + 10]) + "\n")
	print(f"RESULT {len(done)} of {len(work)} pictures written")
	return code


# --- inside Blender -------------------------------------------------------------------------------------------------

def render_all(job_file):
	import bpy
	import numpy as np
	from mathutils import Matrix, Vector
	sys.path.insert(0, HERE)
	import create_build_icons as B

	with open(job_file, encoding="utf-8") as f:
		work = json.load(f)
	bpy.ops.wm.read_factory_settings(use_empty=True)
	cam = B.setup_scene()
	sun = bpy.data.objects["sun"]
	scene = bpy.context.scene
	scene.render.resolution_x = scene.render.resolution_y = SIZE
	materials = {}

	def material(vmat_rel):
		"""The build icons' material, plus the texture's alpha as a hard cut-out (feather vanes, leaf cards)."""
		if vmat_rel in materials:
			return materials[vmat_rel]
		mat = B.material(vmat_rel, (1.0, 1.0, 1.0), False).copy()
		tex = next((n for n in mat.node_tree.nodes if n.type == "TEX_IMAGE" and n.image), None)
		if tex and tex.image.channels == 4:
			px = np.empty(tex.image.size[0] * tex.image.size[1] * 4, dtype=np.float32)
			tex.image.pixels.foreach_get(px)
			if px[3::4].min() < 0.5:
				cut = mat.node_tree.nodes.new("ShaderNodeMath")
				cut.operation = "GREATER_THAN"
				cut.inputs[1].default_value = 0.5
				mat.node_tree.links.new(tex.outputs["Alpha"], cut.inputs[0])
				mat.node_tree.links.new(cut.outputs[0], mat.node_tree.nodes["Principled BSDF"].inputs["Alpha"])
		materials[vmat_rel] = mat
		return mat

	def build(model):
		vmdl = B.parse_vmdl(model)
		objs = []
		for f in vmdl["files"]:
			for me, to_engine, mat_names in B.import_mesh_file(f["file"], f["scale"], f["exclude_by_default"], f["exceptions"]):
				o = bpy.data.objects.new("item", me.copy())
				o.matrix_world = Matrix.Scale(B.U, 4) @ to_engine
				scene.collection.objects.link(o)
				flat = True
				for i, mn in enumerate(mat_names or [""]):
					vm = B.resolve_material(mn, vmdl)
					text = open(B.asset(vm), encoding="utf-8").read() if vm and os.path.exists(B.asset(vm)) else ""
					m = re.search(r'PixelFlatShading\s+"([-0-9.]+)"', text)
					if m and float(m.group(1)) < 0.5:
						flat = False
					if i < len(o.data.materials):
						o.data.materials[i] = material(vm)      # in place: materials.clear() would reset every face to slot 0
					else:
						o.data.materials.append(material(vm))
				if flat:
					for poly in o.data.polygons:
						poly.use_smooth = False
				objs.append(o)
		return objs

	def points(objs):
		return np.array([tuple(o.matrix_world @ v.co) for o in objs for v in o.data.vertices])

	def axes(yaw_deg, pitch_deg):
		yaw, pitch = math.radians(yaw_deg), math.radians(pitch_deg)
		back = Vector((math.cos(pitch) * math.cos(yaw), math.cos(pitch) * math.sin(yaw), math.sin(pitch)))
		right = Vector((0, 0, 1)).cross(back).normalized()
		return back, right, back.cross(right).normalized()

	def choose_view(job, pts):
		"""(case, yaw, pitch, the engine axis to put on the diagonal or None)."""
		if job["id"] in VIEW_OVERRIDES:
			case, yaw, pitch = VIEW_OVERRIDES[job["id"]]
			return case, yaw, pitch, None
		lo, hi = pts.min(axis=0), pts.max(axis=0)
		ex, ey, ez = (hi - lo)
		folder = job["model"].split("/")[1]
		long = 0 if ex >= ey else 1                       # the handle: whichever level axis the model is long on
		if folder in HELD_FOLDERS and (ex, ey)[long] >= 1.6 * max((ex, ey)[1 - long], ez):
			head = Vector((0, 0, 0))
			head[long] = 1.0 if lo[long] + hi[long] >= 0 else -1.0     # the butt sits at the origin, the head is the far end
			side = head.cross(Vector((0, 0, 1)))          # the side from which the head is on the right
			return "held", math.degrees(math.atan2(side.y, side.x)) + 14.0, 12.0, head
		if ez < 0.4 * min(ex, ey):
			if ex >= 1.5 * ey:
				return "flat", -135.0, 58.0, None        # +X runs up to the right
			if ey >= 1.5 * ex:
				return "flat", -45.0, 58.0, None         # +Y runs up to the right
			return "flat", -38.0, 58.0, None
		if ey < 0.45 * min(ex, ez) or ex < 0.45 * min(ey, ez):
			# a plaque or other upright slab: stand on the side most of the model is on (a trophy's head)
			thin = 1 if ey < ex else 0
			mid = (lo[thin] + hi[thin]) * 0.5
			side = 1.0 if np.median(pts[:, thin]) >= mid else -1.0
			base = 90.0 * side if thin == 1 else (0.0 if side > 0 else 180.0)
			return "stand", base - 32.0, 20.0, None
		if ex >= 1.6 * ey:
			return "stand", -142.0, 28.0, None           # a long thing: it rises to the right
		return "stand", -38.0, 28.0, None

	done = 0
	for n, job in enumerate(work, 1):
		try:
			if not os.path.exists(B.asset(job["model"])):
				print(f"[item icons] {job['id']}: missing model {job['model']}")
				continue
			objs = build(job["model"])
			pts = points(objs) if objs else np.empty((0, 3))
			if not len(pts):
				print(f"[item icons] {job['id']}: no mesh in {job['model']}")
				continue
			case, yaw, pitch, diagonal = choose_view(job, pts)
			back, right, up = axes(yaw, pitch)
			if diagonal is not None:                          # roll the camera until that axis runs at 45 degrees
				roll = math.atan2(diagonal.dot(up), diagonal.dot(right)) - math.radians(45.0)
				right, up = right * math.cos(roll) + up * math.sin(roll), up * math.cos(roll) - right * math.sin(roll)
			r, u, b = np.array(right), np.array(up), np.array(back)
			xs, ys = pts @ r, pts @ u
			centre = right * float(xs.max() + xs.min()) / 2 + up * float(ys.max() + ys.min()) / 2
			cam.matrix_world = Matrix((
				(right.x, up.x, back.x, 0), (right.y, up.y, back.y, 0), (right.z, up.z, back.z, 0), (0, 0, 0, 1)))
			cam.location = centre + back * (float((pts @ b).max()) + 20.0)
			cam.data.ortho_scale = max(float(xs.max() - xs.min()), float(ys.max() - ys.min()), 1e-5) / FILL
			cam.data.clip_start, cam.data.clip_end = 0.5, 200.0
			sun.rotation_euler = (back * 0.75 + up * 0.7 - right * 0.5).to_track_quat("Z", "Y").to_euler()
			os.makedirs(os.path.dirname(job["out"]), exist_ok=True)
			scene.render.filepath = job["out"]
			bpy.ops.render.render(write_still=True)
			done += 1
			print(f"[item icons] {n}/{len(work)} {job['id']} ({case}, yaw {yaw:.0f}) -> {os.path.relpath(job['out'], REPO)}")
			for o in objs:
				bpy.data.objects.remove(o, do_unlink=True)
		except Exception as e:  # noqa: BLE001  (one broken model must not stop the rest)
			print(f"[item icons] {n}/{len(work)} FAILED {job['id']}: {e!r}")
	print(f"[item icons] rendered {done} of {len(work)}")


if __name__ == "__main__":
	try:
		import bpy  # noqa: F401  (only there when Blender runs this file)
	except ImportError:
		sys.exit(main())
	render_all(sys.argv[sys.argv.index("--") + 1])
