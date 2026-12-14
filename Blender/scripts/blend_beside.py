"""
Every model file the pipeline writes gets an editable Blender project of the same name beside it
(Mark 2026-11-27: "put the blend file next to where the fbx lives so Rumple can go in and edit it").

	Assets/models/<...>/<name>.fbx      what the engine reads (the vmdl points at it)
	Assets/models/<...>/<name>.blend    the same objects, editable, with a one-click re-export

Use it in a generator instead of calling the exporter directly:

	import blend_beside
	blend_beside.export_fbx(filepath=path, use_selection=True, object_types={'MESH'}, ...)

It runs the normal FBX export with exactly those arguments, then writes `<name>.blend` holding a snapshot
of the objects that went into the FBX at that moment (data as exported, so a mesh a script pre-rotates for
export and turns back afterwards is saved pre-rotated), plus:

- one collection named exactly after the FBX, carrying a Blender **collection exporter** set to the same FBX
  settings; its path field shows empty (a partial .blend write does not keep it) and an empty path exports to
  `//<collection name>.fbx`, the file beside it - Properties > Collection > Exporters > Export (or File > Export All
  Collections) writes the FBX back over the engine's copy;
- the scene's unit scale and frame range (unit scale changes `apply_unit_scale`, the frame range is the
  baked clip length of an animation FBX);
- a `README` text block naming the generator and how to re-export.

Images on disk are referenced by relative path (the textures sit beside the FBX); images that only exist in
memory are packed into the .blend so nothing comes up pink.

`save_beside(model_path, objects, exporter, export_kwargs)` is the general entry point, used by
`backfill_blend_beside.py` for models that already exist and for the plain-Python OBJ item models.

Re-running a generator rewrites both the FBX and the .blend: hand edits in the .blend are lost unless they
are committed first (or moved into the generator).
"""

import datetime
import inspect
import os
import sys

import bpy

# Arguments that pick objects from the live scene. A collection exporter exports its own collection, so these
# are dropped from the stored settings.
_SELECTION_KEYS = { "filepath", "use_selection", "use_active_collection", "use_visible", "check_existing",
	"batch_mode", "use_batch_own_dir", "collection", "filter_glob" }

EXPORTER_FBX = "IO_FH_fbx"
EXPORTER_OBJ = "IO_FH_obj"


def _caller_script():
	"""The generator script that was run (outermost Python frame: create_dodge_leap_anims.py, not the
	create_sword_anims.py helper it calls), repo-relative."""
	here = os.path.abspath(__file__)
	for frame in reversed(inspect.stack()[1:]):
		path = os.path.abspath(frame.filename)
		if path != here and path.endswith(".py"):
			return _repo_relative(path)
	return os.path.basename(sys.argv[0]) if sys.argv else "unknown"


def _repo_relative(path):
	root = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
	path = os.path.abspath(path)
	try:
		return os.path.relpath(path, root).replace("\\", "/")
	except ValueError:
		return path.replace("\\", "/")


def _exported_objects(kwargs):
	"""The objects bpy.ops.export_scene.fbx would have taken with these arguments."""
	ctx = bpy.context
	if kwargs.get("use_selection"):
		objs = list(ctx.selected_objects)
	elif kwargs.get("use_active_collection"):
		objs = list(ctx.view_layer.active_layer_collection.collection.all_objects)
	else:
		objs = list(ctx.scene.objects)
	if kwargs.get("use_visible"):
		objs = [o for o in objs if o.visible_get()]
	return objs


def _with_dependencies(objs):
	"""Add parents and modifier / constraint targets (a skinned mesh's armature) so the .blend opens whole."""
	seen = []
	stack = list(objs)
	while stack:
		o = stack.pop()
		if o is None or o in seen:
			continue
		seen.append(o)
		stack.append(o.parent)
		for m in getattr(o, "modifiers", []):
			target = getattr(m, "object", None)
			if isinstance(target, bpy.types.Object):
				stack.append(target)
		for c in getattr(o, "constraints", []):
			target = getattr(c, "target", None)
			if isinstance(target, bpy.types.Object):
				stack.append(target)
	return seen


def _pack_memory_images(objs):
	"""Pack images that have no file on disk (generated in the script, never saved) so the .blend keeps them."""
	for o in objs:
		for slot in getattr(o, "material_slots", []):
			mat = slot.material
			if not mat or not mat.use_nodes or not mat.node_tree:
				continue
			for node in mat.node_tree.nodes:
				img = getattr(node, "image", None)
				if img is None or img.packed_file is not None or img.source not in { 'FILE', 'GENERATED' }:
					continue
				on_disk = img.filepath and os.path.exists(bpy.path.abspath(img.filepath))
				if not on_disk and img.has_data:
					try:
						img.pack()
					except RuntimeError as e:
						print(f"[blend_beside] could not pack image {img.name}: {e}")


def _readme_text(name, model_file, source, exporter):
	kind = "FBX" if exporter == EXPORTER_FBX else "OBJ"
	return (
		f"{name}\n"
		f"{'=' * len(name)}\n\n"
		f"Written {datetime.date.today().isoformat()} by {source}.\n"
		f"The engine reads {model_file} beside this file (the .vmdl points at it).\n\n"
		f"Re-export after editing:\n"
		f"  Properties > Collection ('{name}') > Exporters > {kind} > Export\n"
		f"  (or File > Export All Collections). It writes //{model_file} with the exact\n"
		f"  settings the pipeline used - axes, scale, smoothing - so the engine picks it up as is.\n\n"
		f"Keep new geometry inside the '{name}' collection; objects outside it are not exported.\n"
		f"Keep the collection's name too: the exporter's path field is empty on purpose, and an\n"
		f"empty path writes //<collection name>.{model_file.rsplit('.', 1)[-1]} - the file beside this one.\n"
		f"Re-running {source} regenerates both files and overwrites edits made here:\n"
		f"commit this .blend first, or tell Claude the change so the generator learns it.\n"
	)


def save_beside(model_path, objects, exporter=EXPORTER_FBX, export_kwargs=None, source=None, scene_from=None):
	"""Write <model_path stem>.blend beside model_path holding `objects` and a collection exporter for it."""
	export_kwargs = dict(export_kwargs or {})
	model_path = os.path.abspath(bpy.path.abspath(model_path))
	folder, model_file = os.path.split(model_path)
	name = os.path.splitext(model_file)[0]
	blend_path = os.path.join(folder, name + ".blend")
	source = source or _caller_script()
	scene_from = scene_from or bpy.context.scene

	objs = _with_dependencies(objects)
	if not objs:
		print(f"[blend_beside] {model_file}: nothing exported, no .blend written")
		return None
	_pack_memory_images(objs)

	# The collection must carry the model's exact name: a partial .blend write drops the exporter's file path, and an
	# exporter with no path writes //<collection name>.<ext> - exactly the file beside it. A generator collection
	# already holding that name steps aside for the write.
	clash = bpy.data.collections.get(name)
	if clash is not None:
		clash.name = name + ".__blend_beside"
	scene = bpy.data.scenes.new(name)
	scene.unit_settings.system = scene_from.unit_settings.system
	scene.unit_settings.scale_length = scene_from.unit_settings.scale_length
	scene.frame_start = scene_from.frame_start
	scene.frame_end = scene_from.frame_end
	scene.render.fps = scene_from.render.fps
	scene.render.fps_base = scene_from.render.fps_base
	scene.render.frame_map_old, scene.render.frame_map_new = scene_from.render.frame_map_old, scene_from.render.frame_map_new
	coll = bpy.data.collections.new(name)
	scene.collection.children.link(coll)
	for o in objs:
		coll.objects.link(o)

	with bpy.context.temp_override(collection=coll, scene=scene):
		bpy.ops.collection.exporter_add(name=exporter)
	if coll.exporters:
		ex = coll.exporters[0]
		ex.filepath = "//" + model_file  # not kept by libraries.write; the collection name gives the same path
		props = ex.export_properties
		for key, value in export_kwargs.items():
			if key in _SELECTION_KEYS:
				continue
			try:
				setattr(props, key, value)
			except (AttributeError, TypeError, ValueError) as e:
				print(f"[blend_beside] {model_file}: exporter setting {key}={value!r} not stored ({e})")
	else:
		print(f"[blend_beside] {model_file}: Blender has no '{exporter}' collection exporter; saved without one")

	text = bpy.data.texts.new("README")
	text.write(_readme_text(name, model_file, source, exporter))

	try:
		bpy.data.libraries.write(blend_path, { scene, text }, path_remap='RELATIVE_ALL', fake_user=False, compress=True)
		print(f"[blend_beside] wrote {_repo_relative(blend_path)}")
	finally:
		for o in objs:
			coll.objects.unlink(o)
		bpy.data.collections.remove(coll)
		bpy.data.scenes.remove(scene)
		bpy.data.texts.remove(text)
		if clash is not None:
			clash.name = name
	return blend_path


def export_fbx(**kwargs):
	"""bpy.ops.export_scene.fbx(**kwargs), then the matching .blend beside the FBX. Returns the operator result."""
	objs = _exported_objects(kwargs)
	result = bpy.ops.export_scene.fbx(**kwargs)
	if 'FINISHED' in result:
		save_beside(kwargs["filepath"], objs, EXPORTER_FBX, kwargs, source=_caller_script())
	return result
