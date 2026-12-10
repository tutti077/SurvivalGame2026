"""Task list pictures: one small render of every model that has its .blend beside it.

    python Tools/task_list/render_previews.py              render the pictures that are missing or older than their .blend
    python Tools/task_list/render_previews.py --all        render every one again
    python Tools/task_list/render_previews.py player/body  only models whose path contains this text

Pictures go to Tools/task_list/previews/auto/<path below Assets/models>.png (256 px, see-through background) and the
task list page shows them on the model rows. Models an item drops as (item_world_models.json) are left out: an item row
shows the item's icon, which Blender/scripts/create_item_icons.py renders from that model. Plain Python finds the work and starts Blender once (headless) for all of
it; inside Blender the same file does the rendering.
"""

import json
import math
import os
import re
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.abspath(os.path.join(HERE, "..", ".."))
MODELS = os.path.join(REPO, "Assets", "models")
OUT = os.path.join(HERE, "previews", "auto")
BLENDER = "C:/Program Files/Blender Foundation/Blender 5.1/blender.exe"
SIZE = 256
SKIP_NAMES = ("lod1", "lod2", "lod3", "lod4", "collision", "collider", "physics", "hull", "_phys")


def picture_path(vmdl):
    return os.path.join(OUT, os.path.splitext(os.path.relpath(vmdl, MODELS))[0] + ".png")


def item_models():
    """Models an item drops as: their picture is the item's icon, rendered by Blender/scripts/create_item_icons.py."""
    try:
        with open(os.path.join(REPO, "Assets", "data", "item_world_models.json"), encoding="utf-8") as f:
            return {m.lower() for m in re.findall(r'"(models/[^"]+\.vmdl)"', f.read())}
    except OSError:
        return set()


def jobs(only, everything):
    out, items = [], item_models()
    for folder, _dirs, files in os.walk(MODELS):
        for f in files:
            if not f.endswith(".vmdl"):
                continue
            vmdl = os.path.join(folder, f)
            blend = os.path.splitext(vmdl)[0] + ".blend"
            if os.path.relpath(vmdl, os.path.dirname(MODELS)).replace("\\", "/").lower() in items:
                continue
            if not os.path.isfile(blend) or (only and only.lower() not in vmdl.replace("\\", "/").lower()):
                continue
            pic = picture_path(vmdl)
            if everything or not os.path.isfile(pic) or os.path.getmtime(pic) < os.path.getmtime(blend):
                out.append({"blend": blend, "picture": pic})
    return out


def main():
    args = [a for a in sys.argv[1:] if a != "--all"]
    work = jobs(args[0] if args else "", "--all" in sys.argv)
    if not work:
        print("Every picture is up to date.")
        return 0
    blender = os.environ.get("BLENDER_EXE", BLENDER)
    if not os.path.isfile(blender):
        print(f"Blender not found at {blender} (set BLENDER_EXE to its path).")
        return 1
    os.makedirs(OUT, exist_ok=True)
    job_file = os.path.join(OUT, "_jobs.json")
    with open(job_file, "w", encoding="utf-8") as f:
        json.dump(work, f)
    print(f"Rendering {len(work)} pictures...")
    try:
        code = subprocess.call([blender, "-b", "--factory-startup", "--python", os.path.abspath(__file__), "--", job_file])
    finally:
        os.remove(job_file)
    shrink([j["picture"] for j in work])
    return code


def shrink(pictures):
    """128 colours instead of full colour: about a quarter of the file size, so the pictures stay light in git."""
    try:
        from PIL import Image
    except ImportError:
        return
    for p in pictures:
        if os.path.isfile(p):
            Image.open(p).convert("RGBA").quantize(colors=128, method=Image.Quantize.FASTOCTREE).save(p, optimize=True)


# --- inside Blender -------------------------------------------------------------------------------------------------
def render_all(job_file):
    import bpy
    from mathutils import Vector

    with open(job_file, encoding="utf-8") as f:
        work = json.load(f)
    done = 0
    for n, job in enumerate(work, 1):
        try:
            bpy.ops.wm.open_mainfile(filepath=job["blend"])
            scene = bpy.context.scene
            meshes = [o for o in scene.objects if o.type == "MESH" and not o.hide_render]
            main_ones = [o for o in meshes if not any(s in o.name.lower() for s in SKIP_NAMES)]
            meshes = main_ones or meshes
            if not meshes:
                print(f"[{n}/{len(work)}] no mesh: {job['blend']}")
                continue
            keep = set(meshes)
            for o in scene.objects:                          # only the model: no lights, cameras, LODs, hulls
                o.hide_render = o not in keep
            corners = [o.matrix_world @ Vector(c) for o in meshes for c in o.bound_box]
            yaw, pitch = math.radians(35), math.radians(20)   # three-quarter view from the front (Blender -Y is front)
            direction = Vector((math.sin(yaw) * math.cos(pitch), -math.cos(yaw) * math.cos(pitch), math.sin(pitch)))
            turn = (-direction).to_track_quat("-Z", "Y")
            right, up = turn @ Vector((1, 0, 0)), turn @ Vector((0, 1, 0))
            xs, ys, zs = [c.dot(right) for c in corners], [c.dot(up) for c in corners], [c.dot(direction) for c in corners]
            width, height = max(xs) - min(xs), max(ys) - min(ys)
            depth = max(max(zs) - min(zs), width, height, 1e-4)
            centre = right * (max(xs) + min(xs)) / 2 + up * (max(ys) + min(ys)) / 2 + direction * (max(zs) + min(zs)) / 2

            cam_data = bpy.data.cameras.new("task_list_cam")
            cam_data.type = "ORTHO"
            cam_data.ortho_scale = max(width, height, 1e-4) * 1.08   # the model fills the picture
            cam_data.clip_start, cam_data.clip_end = depth * 0.01, depth * 10
            cam = bpy.data.objects.new("task_list_cam", cam_data)
            scene.collection.objects.link(cam)
            cam.location = centre + direction * depth * 3
            cam.rotation_euler = turn.to_euler()
            scene.camera = cam

            # a texture the .blend points at but cannot find: look beside the .blend, else show plain material colours
            folder, textured = os.path.dirname(job["blend"]), True
            for img in bpy.data.images:
                if img.source != "FILE" or img.packed_file or os.path.isfile(bpy.path.abspath(img.filepath)):
                    continue
                name = os.path.basename(img.filepath.replace("\\", "/"))
                found = next((p for p in (os.path.join(folder, name), os.path.join(folder, "textures", name)) if os.path.isfile(p)), None)
                if found:
                    img.filepath = found
                    img.reload()
                elif img.users:
                    textured = False

            scene.render.engine = "BLENDER_WORKBENCH"
            shading = scene.display.shading
            shading.light, shading.color_type = "STUDIO", "TEXTURE" if textured else "MATERIAL"
            shading.show_shadows = shading.show_cavity = False
            scene.render.resolution_x = scene.render.resolution_y = SIZE
            scene.render.resolution_percentage = 100
            scene.render.film_transparent = True
            scene.render.image_settings.file_format = "PNG"
            scene.render.image_settings.color_mode = "RGBA"
            scene.render.use_compositing = scene.render.use_sequencer = False
            scene.frame_set(scene.frame_start)
            os.makedirs(os.path.dirname(job["picture"]), exist_ok=True)
            scene.render.filepath = job["picture"]
            bpy.ops.render.render(write_still=True)
            done += 1
            print(f"[{n}/{len(work)}] {os.path.relpath(job['picture'], OUT)}")
        except Exception as e:  # noqa: BLE001  (one broken file must not stop the rest)
            print(f"[{n}/{len(work)}] FAILED {job['blend']}: {e}")
    print(f"RESULT {done} of {len(work)} pictures rendered")


if __name__ == "__main__":
    try:
        import bpy  # noqa: F401  (only there when Blender runs this file)
    except ImportError:
        sys.exit(main())
    render_all(sys.argv[sys.argv.index("--") + 1])
