"""
Give models that already exist their editable .blend beside them, without re-running the generator.

	"C:/Program Files/Blender Foundation/Blender 5.1/blender.exe" -b --factory-startup \
		--python Blender/scripts/backfill_blend_beside.py -- <manifest.json>

The manifest is a JSON list of { "model": "Assets/models/.../name.fbx|.obj", "source": "<generator script>" }
(paths repo-relative). Each model is imported into an empty scene - the shipped geometry exactly, with the
same axis settings the generator exported with, so it lands back in Blender space - and saved through
`blend_beside.save_beside` as <name>.blend next to it, with a collection exporter that writes the file back.

- FBX: the export settings are read from the generator's own `export_fbx(...)` call (literal keyword arguments,
  parsed with ast), picking the animation call for `<model>@<clip>.fbx` and the model call otherwise, so the
  stored exporter matches what the script really used. Clips import with their action and set the frame range.
- OBJ (the plain-Python item models in Tools/item_models, the hub barrel): Y-up metres, imported and exported with
  Blender's OBJ defaults (forward -Z, up Y). The model's <name>.png is wired into its material (closest
  filtering) so it opens textured; the engine still takes the texture from the .vmat.

Tools/item_models/generate_item_models.py runs this at the end of a build for the items it wrote, so those keep
their .blend going forward too. Re-running is safe: it only overwrites the .blend files.
"""

import ast
import json
import os
import sys

import bpy

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import blend_beside

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))

# Used when a generator's call cannot be parsed (non-literal arguments): the settings every static model
# generator here shares.
DEFAULT_FBX = dict(object_types={ 'MESH' }, apply_unit_scale=True, global_scale=1.0, axis_forward='-Z', axis_up='Y',
	mesh_smooth_type='FACE', add_leaf_bones=False, bake_anim=False, path_mode='STRIP', embed_textures=False)
DEFAULT_CLIP = dict(object_types={ 'ARMATURE' }, add_leaf_bones=False, bake_anim=True, bake_anim_use_all_actions=False,
	bake_anim_use_nla_strips=False, bake_anim_force_startend_keying=True, bake_anim_simplify_factor=0.0,
	bake_anim_step=1.0, apply_unit_scale=True, apply_scale_options='FBX_SCALE_NONE', bake_space_transform=False,
	axis_forward='-Z', axis_up='Y', use_armature_deform_only=False)

OBJ_EXPORT = dict(forward_axis='NEGATIVE_Z', up_axis='Y', global_scale=1.0, apply_modifiers=True, export_uv=True,
	export_normals=True, export_materials=True, export_triangulated_mesh=True, path_mode='STRIP')

_call_cache = {}


def generator_fbx_calls(source, _seen=None):
	"""Literal keyword arguments of every export_fbx / export_scene.fbx call in a generator script, then in the
	sibling scripts it imports (the animals bake their clips through create_deer, the sapling exports through
	create_elm_tree), in that order."""
	if source in _call_cache:
		return _call_cache[source]
	_seen = _seen if _seen is not None else set()
	_seen.add(source)
	calls, siblings = [], []
	path = os.path.join(ROOT, source)
	if os.path.exists(path):
		tree = ast.parse(open(path, encoding="utf8").read())
		for node in ast.walk(tree):
			if isinstance(node, (ast.Import, ast.ImportFrom)):
				names = [a.name for a in node.names] if isinstance(node, ast.Import) else [node.module or ""]
				for n in names:
					sib = os.path.join(os.path.dirname(source), n + ".py").replace("\\", "/")
					if os.path.exists(os.path.join(ROOT, sib)) and sib not in _seen:
						siblings.append(sib)
			if not isinstance(node, ast.Call):
				continue
			fn = node.func
			name = fn.attr if isinstance(fn, ast.Attribute) else getattr(fn, "id", "")
			if name not in ("export_fbx", "fbx"):
				continue
			kwargs = {}
			for kw in node.keywords:
				if kw.arg is None:
					continue
				try:
					kwargs[kw.arg] = ast.literal_eval(kw.value)
				except ValueError:
					pass
			if "use_selection" in kwargs or "object_types" in kwargs:
				calls.append(kwargs)
	for sib in siblings:
		if sib != "Blender/scripts/blend_beside.py":
			calls.extend(generator_fbx_calls(sib, _seen))
	_call_cache[source] = calls
	return calls


def fbx_settings(source, is_clip):
	calls = generator_fbx_calls(source)
	for kwargs in calls:
		if bool(kwargs.get("bake_anim")) == is_clip:
			return kwargs
	print(f"[backfill] {source}: no {'animation' if is_clip else 'model'} export call found, using the shared defaults")
	return dict(DEFAULT_CLIP if is_clip else DEFAULT_FBX)


def clear_scene():
	bpy.ops.wm.read_factory_settings(use_empty=True)


def import_fbx(path, settings, is_clip):
	bpy.ops.import_scene.fbx(
		filepath=path,
		axis_forward=settings.get("axis_forward", '-Z'),
		axis_up=settings.get("axis_up", 'Y'),
		global_scale=settings.get("global_scale", 1.0),
		use_anim=is_clip,
		anim_offset=0.0,  # the importer's default +1 frame would shift every clip on each round trip
		ignore_leaf_bones=False,  # the generators export add_leaf_bones=False, so every tip bone is a real bone
		colors_type=settings.get("colors_type", 'SRGB'),
	)
	if is_clip:
		for o in bpy.context.scene.objects:
			ad = o.animation_data
			if ad and ad.action:
				start, end = ad.action.frame_range
				bpy.context.scene.frame_start = int(round(start))
				bpy.context.scene.frame_end = int(round(end))
				break


def texture_material(obj, png):
	if not os.path.exists(png):
		return
	img = bpy.data.images.load(png, check_existing=True)
	for slot in obj.material_slots or []:
		mat = slot.material
		if mat is None:
			continue
		if mat.node_tree is None:
			continue
		nodes = mat.node_tree.nodes
		bsdf = next((n for n in nodes if n.type == 'BSDF_PRINCIPLED'), None)
		if bsdf is None or bsdf.inputs["Base Color"].is_linked:
			continue
		tex = nodes.new("ShaderNodeTexImage")
		tex.image = img
		tex.interpolation = 'Closest'
		tex.location = (bsdf.location.x - 300, bsdf.location.y)
		mat.node_tree.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
	if not obj.material_slots:
		mat = bpy.data.materials.new(os.path.splitext(os.path.basename(png))[0])
		obj.data.materials.append(mat)
		texture_material(obj, png)


def backfill_one(model, source):
	path = os.path.join(ROOT, model)
	if not os.path.exists(path):
		print(f"[backfill] missing {model}")
		return False
	clear_scene()
	ext = os.path.splitext(path)[1].lower()
	if ext == ".fbx":
		is_clip = "@" in os.path.basename(path)
		settings = fbx_settings(source, is_clip)
		import_fbx(path, settings, is_clip)
		exporter, kwargs = blend_beside.EXPORTER_FBX, settings
	elif ext == ".obj":
		bpy.ops.wm.obj_import(filepath=path, forward_axis='NEGATIVE_Z', up_axis='Y')
		png = os.path.splitext(path)[0] + ".png"
		for o in bpy.context.scene.objects:
			if o.type == 'MESH':
				texture_material(o, png)
		exporter, kwargs = blend_beside.EXPORTER_OBJ, OBJ_EXPORT
	else:
		print(f"[backfill] skip {model}: not .fbx / .obj")
		return False
	objs = list(bpy.context.scene.objects)
	return blend_beside.save_beside(path, objs, exporter, kwargs, source=source) is not None


def main():
	argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
	if not argv:
		print(__doc__)
		return
	entries = json.load(open(argv[0], encoding="utf8"))
	ok = 0
	failed = []
	for e in entries:
		try:
			if backfill_one(e["model"], e["source"]):
				ok += 1
			else:
				failed.append(e["model"])
		except Exception as ex:  # one bad file must not stop the batch
			print(f"[backfill] FAILED {e['model']}: {ex}")
			failed.append(e["model"])
	print(f"[backfill] RESULT {ok} written, {len(failed)} failed")
	for f in failed:
		print(f"[backfill]   failed: {f}")


if __name__ == "__main__":
	main()
