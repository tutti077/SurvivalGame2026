"""Blender side of the asset QA pipeline (Blender 5.1, headless).

It does what only Blender can: read .blend / FBX / rigs / animation, pose the model for stress tests, paint the
heatmaps onto the mesh, and render the review pictures. The checks themselves are the same numpy code the
no-Blender path uses (Tools/asset_qa/ttqa), fed with meshes sampled here.

STATUS 2026-12-07: run on Blender 5.1.1 against the rigged player body (FBX with four LOD objects, no clips in the
file). Not yet run: .blend / .obj input, sample_clips on a file that has actions, safe_fixes, up_x staging.
"""
import math
import os
import re

import bpy
import bmesh
import numpy as np
from mathutils import Matrix, Vector

from ttqa.meshdata import MeshData

FOOT = re.compile(r"(foot|toe|ankle|paw|hoof|ball)", re.I)
LOOPS = re.compile(r"(loop|walk|run|idle|cycle|jog|sprint|swim|trot|gallop)", re.I)


# ------------------------------------------------------------------ loading
def load_asset(path):
	"""Open a .blend, or import an FBX / OBJ into an empty scene. Returns the mesh objects to check."""
	ext = os.path.splitext(path)[1].lower()
	if ext == ".blend":
		bpy.ops.wm.open_mainfile(filepath=path)
	else:
		bpy.ops.wm.read_factory_settings(use_empty=True)
		if ext == ".fbx":
			bpy.ops.import_scene.fbx(filepath=path, use_anim=True, automatic_bone_orientation=False)
		elif ext == ".obj":
			bpy.ops.wm.obj_import(filepath=path, forward_axis="NEGATIVE_Z", up_axis="Y")
		else:
			raise ValueError("cannot read " + ext)
	objs = [o for o in bpy.context.scene.objects if o.type == "MESH" and not o.hide_render
			and not o.name.lower().startswith(("qa_", "collision", "physics", "hull"))]
	return objs


LOD = re.compile(r"_lod(\d+)(?:\.\d+)?$", re.I)


def split_lods(objs):
	"""One file can hold every LOD of a model as separate objects ('<name>_lod0' .. '_lodN', the layout the .vmdl's
	LOD groups pick from). Returns (the objects of the most detailed level plus any unnumbered ones, [[objects of the
	next level], ...]). Measured or drawn together they sit on top of each other and read as broken geometry."""
	levels = {}
	plain = []
	for o in objs:
		m = LOD.search(o.name)
		if m:
			levels.setdefault(int(m.group(1)), []).append(o)
		else:
			plain.append(o)
	if not levels:
		return objs, []
	order = sorted(levels)
	return plain + levels[order[0]], [levels[k] for k in order[1:]]


def armature_of(objs):
	for o in objs:
		for m in o.modifiers:
			if m.type == "ARMATURE" and m.object:
				return m.object
		if o.parent and o.parent.type == "ARMATURE":
			return o.parent
	return None


# ------------------------------------------------------------------ sampling
def _coords(objs, scale):
	"""World-space vertex positions (metres) of the evaluated meshes, concatenated in object order."""
	dg = bpy.context.evaluated_depsgraph_get()
	out = []
	for ob in objs:
		ev = ob.evaluated_get(dg)
		me = ev.to_mesh()
		co = np.empty(len(me.vertices) * 3, np.float64)
		me.vertices.foreach_get("co", co)
		M = np.array(ob.matrix_world)
		out.append((co.reshape(-1, 3) @ M[:3, :3].T + M[:3, 3]) * scale)
		ev.to_mesh_clear()
	return np.vstack(out) if out else np.zeros((0, 3))


def gather(objs, name, source, scale=1.0, arm=None):
	"""The evaluated meshes joined into one MeshData (world space, metres). Also returns [(object, first vertex, count)]."""
	dg = bpy.context.evaluated_depsgraph_get()
	verts, faces, fuv, fmat, mats, slices = [], [], [], [], [], []
	has_uv = True
	bones = [b.name for b in arm.data.bones if b.use_deform] if arm else []
	bidx = {b: i for i, b in enumerate(bones)}
	W = []
	off = 0
	for ob in objs:
		ev = ob.evaluated_get(dg)
		me = ev.to_mesh()
		n = len(me.vertices)
		co = np.empty(n * 3, np.float64); me.vertices.foreach_get("co", co)
		M = np.array(ob.matrix_world)
		verts.append((co.reshape(-1, 3) @ M[:3, :3].T + M[:3, 3]) * scale)
		mirrored = np.linalg.det(M[:3, :3]) < 0
		uvl = me.uv_layers.active
		uv = None
		if uvl is not None and len(me.loops):
			uv = np.empty(len(me.loops) * 2, np.float64); uvl.data.foreach_get("uv", uv); uv = uv.reshape(-1, 2)
		else:
			has_uv = False
		slot_names = [s.material.name if s.material else "(none)" for s in ob.material_slots] or ["(none)"]
		for poly in me.polygons:
			idx = [off + v for v in poly.vertices]
			lu = uv[poly.loop_start:poly.loop_start + poly.loop_total] if uv is not None else np.zeros((poly.loop_total, 2))
			if mirrored:
				idx = idx[::-1]; lu = lu[::-1]
			faces.append(idx); fuv.append(lu)
			mn = slot_names[min(poly.material_index, len(slot_names) - 1)]
			if mn not in mats:
				mats.append(mn)
			fmat.append(mats.index(mn))
		if arm:
			w = np.zeros((n, len(bones)))
			gnames = {g.index: g.name for g in ob.vertex_groups}
			for v in me.vertices:
				for g in v.groups:
					b = bidx.get(gnames.get(g.group))
					if b is not None:
						w[v.index, b] = g.weight
			W.append(w)
		slices.append((ob, off, n))
		off += n
		ev.to_mesh_clear()
	md = MeshData(name, np.vstack(verts) if verts else np.zeros((0, 3)), faces, fuv if has_uv else None, fmat, mats, source=source,
				  topology="real")
	if arm:
		md.bone_names = bones; md.weights = np.vstack(W)
	return md, slices


def first_texture(objs):
	"""(file path, (w, h)) of the first image texture found on the objects' materials."""
	for ob in objs:
		for s in ob.material_slots:
			if s.material and s.material.use_nodes:
				for nd in s.material.node_tree.nodes:
					if nd.type == "TEX_IMAGE" and nd.image:
						p = bpy.path.abspath(nd.image.filepath) if nd.image.filepath else None
						return p, tuple(nd.image.size)
	return None, None


def stress_poses(objs, arm, scale, angles=(-60, 60)):
	"""Range-of-motion sweep: every deform bone that has a parent, rotated on each of its own axes. Needs no naming
	convention, so it works on any humanoid or creature rig."""
	poses = []
	if not arm:
		return poses
	bpy.context.scene.frame_set(bpy.context.scene.frame_start)
	if arm.animation_data:
		arm.animation_data.action = None
	for pb in arm.pose.bones:
		pb.rotation_mode = "XYZ"; pb.rotation_euler = (0, 0, 0); pb.location = (0, 0, 0); pb.scale = (1, 1, 1)
	for pb in arm.pose.bones:
		if not pb.bone.use_deform or pb.parent is None:
			continue
		for ax in range(3):
			for a in angles:
				e = [0.0, 0.0, 0.0]; e[ax] = math.radians(a)
				pb.rotation_euler = e
				bpy.context.view_layer.update()
				poses.append(dict(name="%s %s%+d" % (pb.name, "XYZ"[ax], a), verts=_coords(objs, scale), bone=pb.name, euler=tuple(e)))
		pb.rotation_euler = (0, 0, 0)
	bpy.context.view_layer.update()
	return poses


def sample_clips(objs, arm, scale, mesh_frames=6):
	"""Every action on the rig: bone positions per frame (for jitter / loop / foot checks) and the mesh at a few frames."""
	clips, poses = [], []
	if not arm:
		return clips, poses
	sc = bpy.context.scene
	if not arm.animation_data:
		arm.animation_data_create()
	bones = [pb.name for pb in arm.pose.bones]
	roots = [i for i, pb in enumerate(arm.pose.bones) if pb.parent is None]
	feet = [i for i, pb in enumerate(arm.pose.bones) if FOOT.search(pb.name)]
	rest = _coords(objs, scale)
	height = float(rest[:, 2].max() - rest[:, 2].min()) if len(rest) else 1.8
	for act in bpy.data.actions:
		try:
			arm.animation_data.action = act
			if hasattr(arm.animation_data, "action_slot") and len(getattr(act, "slots", [])):
				arm.animation_data.action_slot = act.slots[0]
		except Exception:
			continue
		f0, f1 = int(round(act.frame_range[0])), int(round(act.frame_range[1]))
		if f1 - f0 < 2:
			continue
		pos = []
		pick = set(np.linspace(f0, f1, mesh_frames).round().astype(int).tolist())
		for f in range(f0, f1 + 1):
			sc.frame_set(f)
			Mw = arm.matrix_world
			pos.append([tuple((Mw @ pb.head) * scale) for pb in arm.pose.bones])
			if f in pick:
				poses.append(dict(name="%s @%d" % (act.name, f), verts=_coords(objs, scale), action=act.name, frame=f))
		clips.append(dict(name=act.name, fps=sc.render.fps, bones=bones, pos=np.array(pos), root=roots[0] if roots else None,
						  feet=feet, loop=bool(LOOPS.search(act.name)), height=height))
	arm.animation_data.action = None
	sc.frame_set(sc.frame_start)
	return clips, poses


# ------------------------------------------------------------------ checks only Blender can make
def scene_checks(objs, arm, c):
	c.m("blender_mesh_objects", len(objs))
	for ob in objs:
		s = ob.matrix_world.to_scale()
		if min(s) < 0 or ob.scale.x * ob.scale.y * ob.scale.z < 0:
			c.add("bl.negative_scale", "fail", "Object '%s' has a negative scale (faces flip on export)" % ob.name, area="s&box",
				  fix="Apply the scale, then recalculate normals (auto-fix: safe).")
		elif max(abs(ob.scale.x - 1), abs(ob.scale.y - 1), abs(ob.scale.z - 1)) > 1e-4:
			c.add("bl.unapplied_scale", "warn", "Object '%s' has an unapplied scale %s" % (ob.name, tuple(round(x, 3) for x in ob.scale)),
				  area="s&box", fix="Apply scale (auto-fix: safe). Unapplied scale breaks rig export and modifier sizes.")
		gen = [m.type for m in ob.modifiers if m.type not in ("ARMATURE",)]
		if gen:
			c.add("bl.modifiers", "info", "Object '%s' has live modifiers: %s (the check and the export use the result)" % (ob.name, ", ".join(gen)),
				  area="s&box")
		if len(ob.data.uv_layers) > 1:
			c.add("bl.uv_layers", "warn", "Object '%s' has %d UV maps; the engine uses one" % (ob.name, len(ob.data.uv_layers)), area="uv",
				  fix="Delete the unused UV maps (make sure the active one is the real one).")
		if len(ob.data.vertices) > 65535:
			c.add("bl.verts", "info", "Object '%s' has over 65,535 vertices (32-bit index buffer)" % ob.name, len(ob.data.vertices), area="budget")
		for sl in ob.material_slots:
			if sl.material and sl.material.use_nodes:
				for nd in sl.material.node_tree.nodes:
					if nd.type == "TEX_IMAGE" and nd.image and nd.image.filepath and not os.path.exists(bpy.path.abspath(nd.image.filepath)) \
							and not nd.image.packed_file:
						c.add("bl.missing_image", "warn", "Texture file missing: %s" % nd.image.filepath, area="texture")
		if arm:
			bones = {b.name for b in arm.data.bones}
			orphan = [g.name for g in ob.vertex_groups if g.name not in bones]
			if orphan:
				c.add("bl.orphan_groups", "info", "Vertex groups with no matching bone on '%s'" % ob.name, orphan[:8], area="rig",
					  fix="Remove them (auto-fix: safe).")
	if arm:
		bad = [b.name for b in arm.data.bones if not re.match(r"^[A-Za-z0-9_.\-]+$", b.name)]
		if bad:
			c.add("bl.bone_names", "warn", "Bone names with spaces or special characters", bad[:8], area="s&box",
				  fix="Rename to letters, digits and underscores; animgraphs and attachments look bones up by name.")
		if max(abs(x - 1) for x in arm.scale) > 1e-4:
			c.add("bl.rig_scale", "fail", "The armature has an unapplied scale %s" % (tuple(round(x, 3) for x in arm.scale),), area="s&box",
				  fix="Apply scale on the armature and its meshes together (animations must be re-checked after).", look_risk="low")
		c.m("actions", [a.name for a in bpy.data.actions])


# ------------------------------------------------------------------ heatmaps
def _ramp(s):
	"""0 = cool grey, 0.5 = yellow, 1 = red."""
	s = np.clip(s, 0, 1)[:, None]
	a, b, cc = np.array([0.16, 0.19, 0.25]), np.array([1.0, 0.85, 0.1]), np.array([1.0, 0.05, 0.05])
	rgb = np.where(s < 0.5, a + (b - a) * (s * 2), b + (cc - b) * (s * 2 - 1))
	return np.hstack([rgb, np.ones_like(s)])


HEAT_BG = (0.012, 0.014, 0.018)          # heatmap pictures: darker than the ramp's cool grey, so the unscored surface still reads


def attr_name(key):
	return "QA_" + re.sub(r"[^A-Za-z0-9]+", "_", key)[:56]


def paint_heatmaps(slices, vertex_scores):
	"""Store every non-empty score as a colour attribute 'QA_<name>' on the meshes. Returns the names written."""
	names = []
	for key, score in vertex_scores.items():
		if float(np.abs(score).max()) <= 0:
			continue
		nm = attr_name(key)
		done = False
		for ob, start, n in slices:
			me = ob.data
			if len(me.vertices) != n:
				continue                    # a modifier changes the vertex count: the scores do not map back
			at = me.color_attributes.get(nm) or me.color_attributes.new(name=nm, type="FLOAT_COLOR", domain="POINT")
			at.data.foreach_set("color", _ramp(np.asarray(score[start:start + n], float)).ravel())
			done = True
		if done:
			names.append(nm)
	return names


def show_attr(slices, nm):
	for ob, _, _ in slices:
		at = ob.data.color_attributes.get(nm)
		if at:
			ob.data.color_attributes.active_color = at
			try:
				ob.data.color_attributes.render_color_index = list(ob.data.color_attributes).index(at)
			except Exception:
				pass


# ------------------------------------------------------------------ rendering
class Stage:
	"""Cameras, backdrop and render settings around the asset. up_x: present with +X pointing up (held items)."""

	def __init__(self, objs, scale, up_x=False, res=384):
		self.objs, self.res, self.scale = objs, res, scale
		self.scene = sc = bpy.context.scene
		co = _coords(objs, 1.0)
		self.lo, self.hi = co.min(0), co.max(0)
		self.ctr = Vector(((self.lo + self.hi) / 2).tolist())
		self.size = float(np.linalg.norm(self.hi - self.lo))
		self.up = Vector((1, 0, 0)) if up_x else Vector((0, 0, 1))
		cam_d = bpy.data.cameras.new("QA_cam"); cam_d.type = "ORTHO"; cam_d.ortho_scale = self.size * 1.08
		cam_d.clip_start = self.size * 0.01; cam_d.clip_end = self.size * 20
		self.cam = bpy.data.objects.new("QA_cam", cam_d); sc.collection.objects.link(self.cam); sc.camera = self.cam
		sc.render.resolution_x = sc.render.resolution_y = res; sc.render.resolution_percentage = 100
		sc.render.image_settings.file_format = "PNG"; sc.render.film_transparent = False
		try:
			sc.view_settings.view_transform = "Standard"
		except Exception:
			pass
		if sc.world is None:
			sc.world = bpy.data.worlds.new("QA_world")
		self.workbench()

	def workbench(self, light="STUDIO", color="TEXTURE", bg=(0.2, 0.22, 0.26), cull=True, single=(0.8, 0.8, 0.8)):
		sc = self.scene
		sc.render.engine = "BLENDER_WORKBENCH"
		sh = sc.display.shading
		sh.light = light; sh.color_type = color; sh.show_backface_culling = cull; sh.single_color = single
		sh.show_shadows = False; sh.show_cavity = light == "STUDIO"
		sc.world.use_nodes = False; sc.world.color = bg

	def aim(self, az, el=15.0):
		"""Place the camera at azimuth / elevation (degrees) around the presentation up axis."""
		up = self.up
		u = Vector((0, -1, 0))               # azimuth 0 looks from the front (-Y); perpendicular to both possible up axes
		v = up.cross(u)
		a, e = math.radians(az), math.radians(el)
		d = (u * math.cos(a) + v * math.sin(a)) * math.cos(e) + up * math.sin(e)
		z = d.normalized(); x = up.cross(z).normalized(); y = z.cross(x)
		M = Matrix((x, y, z)).transposed().to_4x4()
		M.translation = self.ctr + z * self.size * 4
		self.cam.matrix_world = M

	def shot(self, path):
		self.scene.render.filepath = path
		bpy.ops.render.render(write_still=True)
		return path


def _read(path):
	img = bpy.data.images.load(path)
	w, h = img.size
	px = np.empty(w * h * 4, np.float32); img.pixels.foreach_get(px)
	bpy.data.images.remove(img)
	return px.reshape(h, w, 4)[::-1, :, :3]


def _write(arr, path):
	h, w = arr.shape[:2]
	img = bpy.data.images.new("QA_out", w, h, alpha=False)
	rgba = np.concatenate([arr, np.ones((h, w, 1), np.float32)], axis=2).astype(np.float32)
	img.pixels.foreach_set(np.ascontiguousarray(rgba[::-1]).ravel())
	img.filepath_raw = path; img.file_format = "PNG"; img.save()
	bpy.data.images.remove(img)


def sheet(tiles, path, cols=4, pad=4):
	"""Tile equally sized images into one PNG and delete the tiles."""
	arrs = [_read(t) if isinstance(t, str) else t for t in tiles]
	h = max(a.shape[0] for a in arrs); w = max(a.shape[1] for a in arrs)
	rows = int(math.ceil(len(arrs) / cols))
	out = np.full((rows * (h + pad) + pad, cols * (w + pad) + pad, 3), 0.08, np.float32)
	for i, a in enumerate(arrs):
		r, cc = divmod(i, cols)
		y, x = pad + r * (h + pad), pad + cc * (w + pad)
		out[y:y + a.shape[0], x:x + a.shape[1]] = a
	_write(out, path)
	for t in tiles:
		if isinstance(t, str) and os.path.exists(t):
			try:
				os.remove(t)
			except OSError:
				pass                       # deleting can be blocked; a stray tile is harmless


def _shrink(a, size):
	"""Box-filter a square image down to size x size (what a small icon or a distant object keeps)."""
	n = a.shape[0] // size
	a = a[:n * size, :n * size]
	return a.reshape(size, n, size, n, 3).mean((1, 3))


def _views(st, tmp, tag, angles):
	out = []
	for i, az in enumerate(angles):
		st.aim(az); out.append(st.shot(os.path.join(tmp, "_%s_%d.png" % (tag, i))))
	return out


def render_review(st, slices, outdir, heat_names, profile):
	"""The standard picture set. Every picture is a sheet in outdir; names sort in reading order."""
	made = []
	objs = st.objs
	# materials: sample textures the way the game does (point filtering)
	for ob in objs:
		for s in ob.material_slots:
			if s.material and s.material.use_nodes:
				for nd in s.material.node_tree.nodes:
					if nd.type == "TEX_IMAGE":
						nd.interpolation = "Closest"

	def save(name, tiles, cols=4):
		p = os.path.join(outdir, name); sheet(tiles, p, cols); made.append(name)

	st.workbench("STUDIO", "TEXTURE")
	save("01_turntable_as_in_engine.png", _views(st, outdir, "tt", range(0, 360, 45)))

	st.workbench("FLAT", "SINGLE", bg=(1, 1, 1), single=(0, 0, 0), cull=False)
	save("02_silhouette.png", _views(st, outdir, "sil", (0, 90, 180, 270)))

	try:
		st.workbench("MATCAP", "SINGLE", single=(0.8, 0.8, 0.8))
		save("03_form_matcap.png", _views(st, outdir, "mc", (20, 110, 200, 290)))
	except Exception as e:
		print("[qa] matcap skipped: %s" % e)

	# wireframe: a black wire copy over a pale solid
	wires = []
	for ob in objs:
		w = ob.copy(); w.data = ob.data.copy(); w.name = "QA_wire_" + ob.name
		st.scene.collection.objects.link(w)
		m = w.modifiers.new("QA_wire", "WIREFRAME"); m.thickness = st.size * 0.0025; m.use_replace = True
		m.use_even_offset = False              # even offset shoots a long spike out of very sharp corners
		w.color = (0, 0, 0, 1); ob.color = (0.82, 0.84, 0.88, 1)
		wires.append(w)
	st.workbench("FLAT", "OBJECT")
	save("04_wireframe.png", _views(st, outdir, "wf", (20, 110, 200, 290)))
	for w in wires:
		bpy.data.objects.remove(w, do_unlink=True)

	# UV checker
	chk = bpy.data.images.new("QA_checker", 1024, 1024); chk.generated_type = "COLOR_GRID"
	mat = bpy.data.materials.new("QA_checker"); mat.use_nodes = True
	tex = mat.node_tree.nodes.new("ShaderNodeTexImage"); tex.image = chk
	bsdf = next((n for n in mat.node_tree.nodes if n.type == "BSDF_PRINCIPLED"), None)
	if bsdf:
		mat.node_tree.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
	mat.node_tree.nodes.active = tex
	keep = []
	for ob in objs:
		keep.append([s.material for s in ob.material_slots])
		if not ob.material_slots:
			ob.data.materials.append(mat)
		for s in ob.material_slots:
			s.material = mat
	st.workbench("FLAT", "TEXTURE")
	save("05_uv_checker.png", _views(st, outdir, "uv", (20, 110, 200, 290)))
	for ob, mats in zip(objs, keep):
		for s, m in zip(ob.material_slots, mats):
			s.material = m

	# heatmaps
	for nm in heat_names:
		if nm.startswith("QA_deform_") and nm != "QA_deform_worst":
			continue
		show_attr(slices, nm)
		st.workbench("FLAT", "VERTEX", bg=HEAT_BG)
		save("10_heat_%s.png" % nm[3:], _views(st, outdir, "h", (20, 110, 200, 290)))

	# icon sizes and distances, from one clean 3/4 view
	st.workbench("STUDIO", "TEXTURE")
	st.scene.render.resolution_x = st.scene.render.resolution_y = 512
	st.aim(35, 20); big = _read(st.shot(os.path.join(outdir, "_big.png")))
	_try_remove(os.path.join(outdir, "_big.png"))
	tiles = []
	for s in (256, 128, 64, 32):
		t = np.full((256, 256, 3), 0.08, np.float32); sm = _shrink(big, s)
		o = (256 - s) // 2; t[o:o + s, o:o + s] = sm; tiles.append(t)
	save("06_icon_sizes_256_128_64_32.png", tiles)
	# how tall it is on a 1080p screen at 2 / 5 / 15 / 40 m (70 degree vertical field of view)
	metres = st.size * st.scale
	tiles = []
	for dist in (2, 5, 15, 40):
		px = int(max(2, min(256, metres / (2 * dist * math.tan(math.radians(35))) * 1080)))
		px = 512 // max(2, int(round(512 / px)))          # a size the 512 px render divides into evenly
		t = np.full((256, 256, 3), 0.08, np.float32); sm = _shrink(big, min(px, 256))
		o = (256 - sm.shape[0]) // 2; t[o:o + sm.shape[0], o:o + sm.shape[0]] = sm; tiles.append(t)
	save("07_at_2m_5m_15m_40m.png", tiles)
	st.scene.render.resolution_x = st.scene.render.resolution_y = st.res

	# lighting conditions (EEVEE): noon, dusk, night
	try:
		made += _lighting(st, outdir)
	except Exception as e:
		print("[qa] lighting renders skipped: %s" % e)
	return made


def _try_remove(p):
	try:
		os.remove(p)
	except OSError:
		pass


def _lighting(st, outdir):
	sc = st.scene
	engines = {e.identifier for e in bpy.types.RenderSettings.bl_rna.properties["engine"].enum_items}
	sc.render.engine = "BLENDER_EEVEE" if "BLENDER_EEVEE" in engines else "BLENDER_EEVEE_NEXT"
	sun_d = bpy.data.lights.new("QA_sun", "SUN"); sun = bpy.data.objects.new("QA_sun", sun_d); sc.collection.objects.link(sun)
	sc.world.use_nodes = True
	bgn = sc.world.node_tree.nodes.get("Background")
	tiles = []
	for i, (label, el, col, power, sky, sky_s) in enumerate((
			("noon", 65, (1.0, 0.97, 0.9), 4.0, (0.52, 0.68, 0.92, 1), 0.8),
			("dusk", 8, (1.0, 0.55, 0.3), 2.5, (0.45, 0.35, 0.45, 1), 0.35),
			("night", 40, (0.55, 0.65, 1.0), 0.25, (0.02, 0.03, 0.07, 1), 0.3))):
		sun_d.color = col; sun_d.energy = power
		sun.rotation_euler = (math.radians(90 - el), 0, math.radians(40))
		if bgn:
			bgn.inputs[0].default_value = sky; bgn.inputs[1].default_value = sky_s
		st.aim(35, 20)
		tiles.append(st.shot(os.path.join(outdir, "_light_%d.png" % i)))
	sheet(tiles, os.path.join(outdir, "08_lighting_noon_dusk_night.png"), cols=3)
	bpy.data.objects.remove(sun, do_unlink=True)
	st.workbench()
	return ["08_lighting_noon_dusk_night.png"]


def render_poses(st, slices, arm, poses, rows, outdir, top=4):
	"""Pictures of the worst stress poses with the deformation heatmap on."""
	if not arm or not rows:
		return []
	bad = sorted(rows, key=lambda r: -(r["collapsed_area"] + r["stretched_area"] + (0.02 if r.get("new_clipping") else 0)))[:top]
	by_name = {p["name"]: p for p in poses}
	tiles = []
	for r in bad:
		p = by_name.get(r["pose"])
		if not p or r["collapsed_area"] + r["stretched_area"] <= 0 and not r.get("new_clipping"):
			continue
		if "bone" in p:
			pb = arm.pose.bones[p["bone"]]; pb.rotation_mode = "XYZ"; pb.rotation_euler = p["euler"]
		else:
			act = bpy.data.actions.get(p["action"])
			arm.animation_data.action = act
			if hasattr(arm.animation_data, "action_slot") and len(getattr(act, "slots", [])):
				arm.animation_data.action_slot = act.slots[0]
			st.scene.frame_set(p["frame"])
		bpy.context.view_layer.update()
		show_attr(slices, attr_name("deform:" + p["name"]))
		st.workbench("FLAT", "VERTEX", bg=HEAT_BG)
		for az in (30, 210):
			st.aim(az); tiles.append(st.shot(os.path.join(outdir, "_pose_%d.png" % len(tiles))))
		if "bone" in p:
			arm.pose.bones[p["bone"]].rotation_euler = (0, 0, 0)
		else:
			arm.animation_data.action = None
	if not tiles:
		return []
	sheet(tiles, os.path.join(outdir, "20_worst_poses.png"), cols=4)
	return ["20_worst_poses.png"]


# ------------------------------------------------------------------ safe fixes (never change the look)
def safe_fixes(objs, arm, max_influences=4):
	"""Corrections that cannot change how the model looks. Returns what was done. The caller saves the result as a
	separate file; the asset itself is never overwritten here."""
	log = {}
	for ob in objs:
		me = ob.data
		bm = bmesh.new(); bm.from_mesh(me)
		n0 = len(bm.verts)
		bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-5)
		log["merged_vertices"] = log.get("merged_vertices", 0) + n0 - len(bm.verts)
		bmesh.ops.dissolve_degenerate(bm, edges=bm.edges, dist=1e-6)
		loose = [v for v in bm.verts if not v.link_faces]
		log["loose_vertices_removed"] = log.get("loose_vertices_removed", 0) + len(loose)
		bmesh.ops.delete(bm, geom=loose, context="VERTS")
		bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
		bm.to_mesh(me); bm.free(); me.update()
		if arm:
			fixed = 0
			for v in me.vertices:
				gs = sorted(v.groups, key=lambda g: -g.weight)
				for g in gs[max_influences:]:
					ob.vertex_groups[g.group].remove([v.index]); fixed += 1
				tot = sum(g.weight for g in v.groups)
				if tot > 1e-6 and abs(tot - 1) > 1e-4:
					for g in v.groups:
						g.weight /= tot
			log["influences_trimmed"] = log.get("influences_trimmed", 0) + fixed
	return log
