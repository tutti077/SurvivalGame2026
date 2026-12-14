"""Rumple's sculpted body (Assets/models/player/blender/male.blend, a Tripo mesh on a Mixamo auto-rig) put on the
project's own skeleton as it is, to look at it with our clips (Mark 2026-12-09: "show him how bad it looks as is").

His mesh and his own skin weights are kept. His rig is posed so each joint sits on our joint, the pose is applied, his
vertex groups are renamed to our bones, and the mesh goes on the armature of player_rig_v1.blend (read, never saved).
Writes Assets/models/player/rumple_body/rumple_body_v1.{fbx,blend,png,vmat,vmdl}; the vmdl is player_body_v3.vmdl with
the mesh swapped, so it plays the same clips and graph.

  blender -b --python Blender/scripts/create_rumple_body.py            (after create_player_model.py, which writes the vmdl it copies)
"""
import os
import re
import sys

import bpy
from mathutils import Matrix, Vector

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import blend_beside  # noqa: E402

ROOT = os.path.dirname(os.path.dirname(HERE))
SOURCE = os.path.join(ROOT, "Assets", "models", "player", "blender", "male.blend")
RIG_FILE = os.path.join(ROOT, "Assets", "models", "player", "body", "player_rig_v1.blend")
BODY_VMDL = os.path.join(ROOT, "Assets", "models", "player", "body", "player_body_v3.vmdl")
OUT_DIR = os.path.join(ROOT, "Assets", "models", "player", "rumple_body")
NAME = "rumple_body_v1"
HEIGHT = 1.75

CENTRE = {"Hips": "hips", "Spine": "spine_01", "Spine1": "spine_02", "Spine2": "chest", "Neck": "neck", "Head": "head"}
SIDE = {"Shoulder": "clavicle", "Arm": "upperarm", "ForeArm": "forearm", "Hand": "hand", "UpLeg": "thigh", "Leg": "shin",
		"Foot": "foot", "ToeBase": "toe"}
KEEP_TURN = ("hips", "spine", "chest", "neck", "head", "foot", "toe")
FINGERS = {"Thumb": "thumb", "Index": "index", "Middle": "middle", "Ring": "ring", "Pinky": "pinky"}


def bone_map(his):
	"""His bone name -> ours. Which of his sides is our left is read from where his bones are."""
	out = {}
	for b in his.data.bones:
		n = b.name.split(":")[-1]
		if n in CENTRE:
			out[b.name] = CENTRE[n]
			continue
		for word in ("Left", "Right"):
			if not n.startswith(word):
				continue
			rest = n[len(word):]
			sn = "l" if b.head_local.x > 0 else "r"
			if rest in SIDE:
				out[b.name] = f"{SIDE[rest]}_{sn}"
			m = re.match(r"Hand(Thumb|Index|Middle|Ring|Pinky)([123])$", rest)
			if m:
				out[b.name] = f"{FINGERS[m.group(1)]}_0{m.group(2)}_{sn}"
	return out


def deselect():
	for o in bpy.data.objects:
		if o.name in bpy.context.view_layer.objects:
			o.select_set(False)


def main():
	bpy.ops.wm.open_mainfile(filepath=SOURCE)
	his = next(o for o in bpy.data.objects if o.type == "ARMATURE")
	mesh = next(o for o in bpy.data.objects if o.type == "MESH")
	for o in list(bpy.data.objects):
		if o not in (his, mesh):
			bpy.data.objects.remove(o)

	# his size to ours, feet on the floor
	zs = [(mesh.matrix_world @ v.co).z for v in mesh.data.vertices]
	k = HEIGHT / (max(zs) - min(zs))
	his.scale = his.scale * k
	his.location = his.location * k - Vector((0, 0, min(zs) * k))
	if mesh.parent is not his:
		mesh.scale = mesh.scale * k
	bpy.context.view_layer.update()
	deselect()
	for o in (his, mesh):
		o.select_set(True)
	bpy.context.view_layer.objects.active = his
	bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

	with bpy.data.libraries.load(RIG_FILE) as (src, dst):
		dst.objects = [n for n in src.objects if n == "player_rig_v1"]
	rig = dst.objects[0]
	bpy.context.scene.collection.objects.link(rig)
	rig.animation_data_clear()
	for pb in rig.pose.bones:
		pb.location = (0, 0, 0)
		pb.rotation_quaternion = (1, 0, 0, 0)
		pb.rotation_euler = (0, 0, 0)
		pb.scale = (1, 1, 1)
	bpy.context.view_layer.update()

	names = bone_map(his)
	ours = rig.data.bones
	toe_his = his.data.bones[next(n for n, o in names.items() if o == "toe_l")]
	facing = (toe_his.tail_local - toe_his.head_local).y * (ours["toe_l"].tail_local - ours["toe_l"].head_local).y
	assert facing > 0, "his body faces the other way round"

	# pose his rig joint on joint with ours, parents first: each bone's head on our bone's head, pointing where ours points
	if his.animation_data:
		his.animation_data_clear()
	moved = 0.0
	for b in his.data.bones:                             # data.bones lists parents before children
		if b.name not in names:
			continue
		o = ours[names[b.name]]
		pb = his.pose.bones[b.name]
		turn = (b.tail_local - b.head_local).rotation_difference(o.tail_local - o.head_local).to_matrix().to_4x4()
		if names[b.name].split("_")[0] in KEEP_TURN:        # the trunk, head and feet keep the way he modelled them
			turn = Matrix.Identity(4)
		rest = b.matrix_local.copy()
		rest.translation = Vector((0, 0, 0))
		pb.matrix = Matrix.Translation(rig.matrix_world @ o.head_local) @ turn @ rest
		bpy.context.view_layer.update()
		moved = max(moved, (b.head_local - o.head_local).length)
	print(f"[rumple] {len(names)} of his {len(his.data.bones)} bones put on ours; the furthest joint moved {moved:0.3f} m")

	deselect()
	mesh.select_set(True)
	bpy.context.view_layer.objects.active = mesh
	for m in [m for m in mesh.modifiers if m.type == "ARMATURE"]:
		bpy.ops.object.modifier_apply(modifier=m.name)

	# his weights on our bone names; a bone of his we have no bone for gives its weight to the nearest parent we do have
	def target(bone):
		while bone is not None and bone.name not in names:
			bone = bone.parent
		return names[bone.name] if bone is not None else "hips"
	for g in list(mesh.vertex_groups):
		b = his.data.bones.get(g.name)
		to = target(b) if b is not None else None
		if to is None:
			mesh.vertex_groups.remove(g)
			continue
		if to not in mesh.vertex_groups and (b.name in names):
			g.name = to
			continue
		dest = mesh.vertex_groups.get(to) or mesh.vertex_groups.new(name=to)
		for v in mesh.data.vertices:
			for ge in v.groups:
				if ge.group == g.index and ge.weight > 0:
					dest.add([v.index], ge.weight, "ADD")
		mesh.vertex_groups.remove(g)
	unbound = sum(1 for v in mesh.data.vertices if not any(ge.weight > 0 for ge in v.groups))
	print(f"[rumple] {len(mesh.data.vertices)} vertices, {len(mesh.data.polygons)} faces, {unbound} without a weight")

	mesh.parent = rig
	mesh.matrix_parent_inverse = Matrix.Identity(4)
	mod = mesh.modifiers.new("Armature", "ARMATURE")
	mod.object = rig
	bpy.data.objects.remove(his)
	mesh.name = NAME + "_lod0"
	mesh.data.name = NAME + "_lod0"

	os.makedirs(OUT_DIR, exist_ok=True)
	img = next(i for i in bpy.data.images if i.size[0] > 0 and i.type == "IMAGE")
	img.filepath_raw = os.path.join(OUT_DIR, NAME + ".png")
	img.file_format = "PNG"
	img.save()
	mat = mesh.data.materials[0]
	mat.name = NAME
	zs = [v.co.z for v in mesh.data.vertices]
	print(f"[rumple] height {max(zs) - min(zs):0.3f} m, feet at {min(zs):0.3f}, texture {img.size[0]} px")

	deselect()
	rig.select_set(True)
	mesh.select_set(True)
	bpy.context.view_layer.objects.active = rig
	blend_beside.export_fbx(
		filepath=os.path.join(OUT_DIR, NAME + ".fbx"), use_selection=True, object_types={"ARMATURE", "MESH"},
		add_leaf_bones=False, bake_anim=False, apply_unit_scale=True, apply_scale_options="FBX_SCALE_NONE",
		bake_space_transform=False, axis_forward="-Z", axis_up="Y", use_armature_deform_only=True,
		mesh_smooth_type="OFF", path_mode="STRIP", embed_textures=False)

	with open(os.path.join(OUT_DIR, NAME + ".vmat"), "w", newline="\n") as f:
		f.write("// Rumple's sculpted body on the project's skeleton (Blender/scripts/create_rumple_body.py): his 512 px texture, smooth normals.\n"
				"Layer0\n{\n\tshader \"shaders/pixel_lit.shader\"\n\n\tPixelRoughness \"0.900\"\n\tPixelFlatShading \"0.000\"\n"
				f"\tPixelTexelLighting \"0.000\"\n\tTextureColor \"models/player/rumple_body/{NAME}.png\"\n}}\n")

	# the vmdl: our body's, with the one mesh swapped in (same skeleton, clips, graph and weight lists)
	s = open(BODY_VMDL).read()
	s = s.replace("models/player/body/player_body_v3", f"models/player/rumple_body/{NAME}").replace("player_body_v3", NAME)
	block = r"\t\t\t\t\t\{\n\t\t\t\t\t\t_class = \"%s\"\n(?:(?!\t\t\t\t\t\},\n).)*?%s_lod[123]\b.*?\n\t\t\t\t\t\},\n"
	for cls in ("RenderMeshFile", "LODGroup"):
		s, n = re.subn(block % (cls, NAME) if cls == "LODGroup" else
					r"\t\t\t\t\t\{\n\t\t\t\t\t\t_class = \"RenderMeshFile\"\n\t\t\t\t\t\tname = \"%s_lod[123]\"\n.*?\n\t\t\t\t\t\},\n" % NAME, "", s, flags=re.S)
		assert n == 3, (cls, n)
	s = re.sub(r"exception_list = \[[^\]]*\]", "exception_list = [  ]", s, count=1)
	with open(os.path.join(OUT_DIR, NAME + ".vmdl"), "w", newline="\n") as f:
		f.write(s)
	print("[rumple] wrote", os.path.join(OUT_DIR, NAME + ".vmdl"))


main()
