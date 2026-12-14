"""Author the Acrobatic Shot clips for the s&box human rig and export them as engine animation FBX.

(This script also authored the four dodge leap / roll clips until the mechanic was removed on 2026-12-03; the file keeps
its name.)

Two one-shot clips, in place (the pawn travels by its controller velocity, PlayerMovement.AcrobaticShot.cs), played by
PlayerAnimation.AcrobaticShot.cs as UseAnimGraph=false sequences:

  Acrobatic_Shot_Air   0.8 s: the backflip with the bow loose at 0.2 s
  Acrobatic_Shot_Land  1.0 s: the hero landing, then up to the rest stance

Each clip is a list of keys; a key only lists what changes from the previous key. Every frame is solved on its own from
the keys' values, interpolated with a cubic (Catmull-Rom) curve, so arcs stay round:

  off   [x, y, z]  pelvis offset (m)             pitch  whole-body pitch about the hips (deg, + = forward / somersault)
  roll  whole-body roll (deg, + = to the LEFT)   lean / side / twist  spine bend forward / to the left / turn left (deg)
  head  neck + head pitch (deg, + = chin down)    hR hL [x, y, z]  wrists, eR eL elbow poles   (body frame)
  fR fL foot (ankle) targets: [x, y, z] body frame, or ("w", [x, y, z]) on the ground in clip space (planted)
  kR kL knee poles (body frame)                   aR aL ankle pitch (deg, + = toes down; the foot is level at 0)
  base  0..1 blend to the rest stance (the last key is 1, the hand-off to the animgraph)

Blender world: the character faces -Y, its right side is -X, Z up (engine x, y, z = -bY, bX, bZ).

Usage (from the repo root; the human rig and helpers come from create_sword_anims.py):
  blender -b --python Blender/scripts/create_dodge_leap_anims.py -- export [clip ...]
  blender -b --python Blender/scripts/create_dodge_leap_anims.py -- sheet  <outDir> <clip> [--views a,b] [--step n]
                                     [--frames 1,12,23]   (larger single frames)
Register the FBX in Tools/make_human_sword_assets.py (ONE_SHOT_CLIPS) and re-run it.
"""
import math
import os
import sys

import bpy
from mathutils import Matrix, Quaternion, Vector

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import create_sword_anims as S  # noqa: E402  (rig import, base stance, fist, export, renders)

FPS = 30
CLIP_SECONDS = 1.0     # default clip length (CLIP_LENGTHS overrides it per clip)
PIVOT = Vector((0.0, -0.15, 0.92))  # whole-body pitch / roll turn about the tucked ball's centre (body frame)
SPINE = S.SPINE
FIELDS_VEC = ("off", "hR", "hL", "eR", "eL", "fR", "fL", "kR", "kL")
FIELDS_NUM = ("pitch", "roll", "lean", "side", "twist", "head", "aR", "aL", "base")


# ------------------------------------------------------------------------------------------ rig
def setup():
    rig = S.import_rig()
    base = S.import_base_pose(rig, S.BASE_CLIP)
    S.make_fist(rig, base)
    S.apply_base(rig, base)
    pb = rig.pose.bones
    rest = {
        "ankle_rot": {s: S.rot3(pb["ankle_" + s]).copy() for s in "RL"},
        "head_rot": {n: S.rot3(pb[n]).copy() for n in ("neck_0", "head")},
    }
    for s in "RL":
        rest["h" + s] = S.bone_world(rig, "hand_" + s).copy()
        rest["e" + s] = S.bone_world(rig, "arm_lower_" + s).copy()
        rest["f" + s] = S.bone_world(rig, "ankle_" + s).copy()
        rest["k" + s] = S.bone_world(rig, "leg_lower_" + s).copy()
    return rig, base, rest


def body_rot(pitch, roll):
    return Matrix.Rotation(math.radians(pitch), 3, "X") @ Matrix.Rotation(math.radians(roll), 3, "Y")


def to_world(p, off, R):
    return Vector(off) + PIVOT + R @ (Vector(p) - PIVOT)


def to_body(w, off, R):
    return PIVOT + R.inverted() @ (Vector(w) - Vector(off) - PIVOT)


def reach(rig, upper, lower, end, target_world, pole_world):
    """Two-bone reach (S.solve_left generalised to legs): the end bone keeps its orientation relative to the lower bone."""
    pb = rig.pose.bones
    up, lo, en = pb[upper], pb[lower], pb[end]
    T, Pl = Vector(target_world), Vector(pole_world)
    A, E, H = S.bone_world(rig, upper), S.bone_world(rig, lower), S.bone_world(rig, end)
    l1, l2 = (E - A).length, (H - E).length
    d = max(abs(l1 - l2) + 0.01, min((T - A).length, l1 + l2 - 0.005))
    cur = math.acos(max(-1.0, min(1.0, (A - E).normalized().dot((H - E).normalized()))))
    want = math.acos(max(-1.0, min(1.0, (l1 * l1 + l2 * l2 - d * d) / (2 * l1 * l2))))
    n = (H - E).cross(A - E)
    if n.length < 1e-6:
        n = (T - A).cross(Pl - A)
    S.rotate_about(rig, lo, n.normalized(), cur - want, E)
    A, H = S.bone_world(rig, upper), S.bone_world(rig, end)
    q = (H - A).normalized().rotation_difference((T - A).normalized())
    if q.angle > 1e-6:
        S.rotate_about(rig, up, q.axis, q.angle, A)
    A, E, H = S.bone_world(rig, upper), S.bone_world(rig, lower), S.bone_world(rig, end)
    u = (H - A).normalized()
    e = (E - A) - u * (E - A).dot(u)
    p = (Pl - A) - u * (Pl - A).dot(u)
    if e.length > 1e-6 and p.length > 1e-6:
        S.rotate_about(rig, up, u, math.atan2(e.cross(p).dot(u), e.dot(p)), A)


def world_rot_to_arm(rig, R):
    m = S.mw3(rig)
    return m.inverted() @ R @ m


def sync_ik(rig):
    pb = rig.pose.bones
    for side in "RL":
        for tgt, src in ((f"hand_{side}_IK_target", f"hand_{side}"), (f"foot_{side}_IK_target", f"ankle_{side}")):
            if tgt in pb:
                pb[tgt].matrix = pb[src].matrix.copy()
                bpy.context.view_layer.update()


def solve_frame(rig, base, rest, P):
    """One frame from interpolated values P (body-frame limb targets)."""
    S.apply_base(rig, base)
    pb = rig.pose.bones
    R = body_rot(P["pitch"], P["roll"])
    off = Vector(P["off"])

    # whole body: turn the pelvis (the root of the body hierarchy) about the hips, then lift it
    q = R.to_quaternion()
    if q.angle > 1e-6:
        S.rotate_about(rig, pb["pelvis"], q.axis, q.angle, PIVOT)
    if off.length > 1e-6:
        delta = rig.matrix_world.inverted().to_3x3() @ off
        pb["pelvis"].matrix = Matrix.Translation(delta) @ pb["pelvis"].matrix
        bpy.context.view_layer.update()

    # spine in the body frame
    for axis, value in (((1, 0, 0), P["lean"]), ((0, 1, 0), P["side"]), ((0, 0, 1), P["twist"])):
        if abs(value) > 1e-4:
            ax = R @ Vector(axis)
            for bone, w in SPINE:
                S.rotate_about(rig, pb[bone], ax, math.radians(value * w), S.bone_world(rig, bone))

    # head: the rest orientation carried by the body, then pitched (keeps the eyes level through a lean)
    for name, w in (("neck_0", 0.4), ("head", 0.6)):
        S.set_rot(rig, pb[name], world_rot_to_arm(rig, R) @ rest["head_rot"][name])
        S.rotate_about(rig, pb[name], R @ Vector((1, 0, 0)), math.radians(P["head"] * w), S.bone_world(rig, name))

    # arms, legs
    for s in "RL":
        reach(rig, "arm_upper_" + s, "arm_lower_" + s, "hand_" + s, to_world(P["h" + s], off, R), to_world(P["e" + s], off, R))
        reach(rig, "leg_upper_" + s, "leg_lower_" + s, "ankle_" + s, to_world(P["f" + s], off, R), to_world(P["k" + s], off, R))
        # the foot: level in the body frame, then pitched (planted feet are level on the ground)
        ankle = pb["ankle_" + s]
        S.set_rot(rig, ankle, world_rot_to_arm(rig, R) @ rest["ankle_rot"][s])
        if abs(P["a" + s]) > 1e-4:
            S.rotate_about(rig, ankle, R @ Vector((1, 0, 0)), math.radians(P["a" + s]), S.bone_world(rig, "ankle_" + s))
    sync_ik(rig)

    if P["base"] > 1e-4:
        posed = S.capture_basis(rig)
        S.blend_poses(rig, posed, base, min(1.0, P["base"]))


# ------------------------------------------------------------------------------------------ keys -> curves
def fill_keys(keys, rest):
    """Each key lists changes only: carry the rest forward. Planted ('w') feet become body-frame targets of that key."""
    cur = {"off": (0.0, 0.0, 0.0), "pitch": 0.0, "roll": 0.0, "lean": 0.0, "side": 0.0, "twist": 0.0, "head": 0.0,
           "aR": 0.0, "aL": 0.0, "base": 0.0}
    for s in "RL":
        for f in "hefk":
            cur[f + s] = tuple(rest[f + s])
    out = []
    for key in keys:
        cur = dict(cur)
        for k, v in key.items():
            if k != "t":
                cur[k] = v
        k2 = dict(cur)
        R = body_rot(k2["pitch"], k2["roll"])
        for s in "RL":
            f = k2["f" + s]
            if isinstance(f, tuple) and len(f) == 2 and f[0] == "w":
                k2["f" + s] = tuple(to_body(f[1], k2["off"], R))
            elif f == "rest":
                k2["f" + s] = tuple(to_body(rest["f" + s], k2["off"], R))
        for s in "RL":
            for f in "hek":
                if k2[f + s] == "rest":
                    k2[f + s] = tuple(rest[f + s])
        k2["t"] = key["t"]
        out.append(k2)
    return out


def hermite(keys, field, t):
    ts = [k["t"] for k in keys]
    vec = field in FIELDS_VEC
    vals = [Vector(k[field]) if vec else k[field] for k in keys]
    if t <= ts[0]:
        return vals[0]
    if t >= ts[-1]:
        return vals[-1]
    i = max(j for j in range(len(ts) - 1) if ts[j] <= t)
    n = len(ts)

    def slope(a, b, h):
        """Catmull-Rom slope, flattened at a turning point or a hold and clamped so no curve overshoots its keys
        (a tuck held over two keys stays held; the top of the jump arc has zero vertical speed)."""
        d0, d1 = a / h[0], b / h[1]
        if d0 * d1 <= 0.0:
            return 0.0
        m = (a + b) / (h[0] + h[1])
        lim = 3.0 * min(abs(d0), abs(d1))
        return max(-lim, min(lim, m))

    def tangent(j):
        if j == 0:
            return (vals[1] - vals[0]) / (ts[1] - ts[0])
        if j == n - 1:
            return vals[j] * 0.0
        h = (ts[j] - ts[j - 1], ts[j + 1] - ts[j])
        a, b = vals[j] - vals[j - 1], vals[j + 1] - vals[j]
        if vec:
            return Vector([slope(a[c], b[c], h) for c in range(3)])
        return slope(a, b, h)

    h = ts[i + 1] - ts[i]
    u = (t - ts[i]) / h
    h00, h10 = 2 * u ** 3 - 3 * u ** 2 + 1, u ** 3 - 2 * u ** 2 + u
    h01, h11 = -2 * u ** 3 + 3 * u ** 2, u ** 3 - u ** 2
    return vals[i] * h00 + tangent(i) * (h10 * h) + vals[i + 1] * h01 + tangent(i + 1) * (h11 * h)


def sample(keys, t):
    P = {f: hermite(keys, f, t) for f in FIELDS_VEC + FIELDS_NUM}
    P["base"] = max(0.0, min(1.0, P["base"]))
    return P


# ------------------------------------------------------------------------------------------ the clips
W = "w"
G = 0.10   # ankle height of a level foot on the ground

REST_END = {"t": CLIP_SECONDS, "off": (0.0, 0.0, 0.0), "lean": 0, "side": 0, "head": 0,
            "fR": "rest", "fL": "rest", "kR": "rest", "kL": "rest", "hR": "rest", "hL": "rest", "eR": "rest", "eL": "rest",
            "aR": 0, "aL": 0, "base": 1.0}
# The backflip's tuck (body frame; the pelvis is 0.45 m down, so the ground is at body z ~0.55): knees to the
# chest, feet under the hips, chin in, hands on the shins.
TUCK = {"off": (0.0, 0.0, -0.45), "lean": 72, "side": 0, "head": 65,
        "fL": (0.13, -0.10, 0.60), "kL": (0.15, -1.0, 1.0), "fR": (-0.13, -0.10, 0.60), "kR": (-0.15, -1.0, 1.0),
        "aL": 30, "aR": 30,
        "hL": (0.14, -0.40, 0.92), "eL": (0.50, -0.10, 1.0), "hR": (-0.12, -0.40, 0.95), "eR": (-0.50, -0.10, 1.0)}

# Acrobatic Shot augment (Mark 2026-12-02: "the player does a big backflipping leap while shooting the bow ... the shot
# should occur like .2s after the trigger button was hit. In those .2s the player has leaped up and backward and is kinda
# floating in the air. After the shot the player finishes the backflip and lands in like a spiderman pose and stands back
# up to idle position"). Two clips, in place (PlayerMovement.AcrobaticShot.cs moves the pawn), played by
# PlayerAnimation.AcrobaticShot.cs: the air clip fitted to the predicted flight (the shot at ACRO_SHOT_AT of ACRO_AIR_SECONDS,
# PlayerAnimation.AcrobaticShotClipShotFraction), its last frame held until the touchdown; the landing fitted to the lockout.
# The bow rides the LEFT fist (hold_L); the string hand is the right.
ACRO_AIR_SECONDS = 0.8
ACRO_SHOT_AT = 0.2
ACRO_LAND_SECONDS = 1.0

# Floating archer at the top of the leap: hips tipped back, knees drawn up and forward, the bow arm straight out along the
# facing at shoulder height, the string hand anchored at the right cheek.
ACRO_ARCHER = {"off": (0.0, 0.0, 0.05), "pitch": -22, "lean": 20, "side": 0, "head": -12,
               "fR": (-0.14, -0.34, 0.42), "kR": (-0.18, -1.0, 1.0), "fL": (0.14, -0.22, 0.30), "kL": (0.18, -1.0, 1.0),
               "aR": 35, "aL": 35,
               "hL": (0.14, -0.66, 1.30), "eL": (0.55, -0.30, 1.10),
               "hR": (-0.07, -0.12, 1.56), "eR": (-0.55, 0.30, 1.50)}

ACRO_AIR = [
    # already rising (no wind-up): legs driving straight, the bow coming up, the string hand reaching for it
    {"t": 0.00, "off": (0.0, 0.0, -0.10), "pitch": -6, "lean": 12, "head": 0,
     "fR": (-0.13, 0.02, 0.10), "kR": (-0.15, -1.0, 0.55), "fL": (0.13, 0.02, 0.10), "kL": (0.15, -1.0, 0.55),
     "aR": 20, "aL": 20,
     "hL": (0.26, -0.40, 1.05), "eL": (0.55, 0.0, 0.95), "hR": (-0.10, -0.40, 1.10), "eR": (-0.50, 0.0, 0.95)},
    {"t": 0.10, "off": (0.0, 0.0, 0.0), "pitch": -18, "lean": 18, "head": -8,
     "fR": (-0.14, -0.18, 0.30), "fL": (0.14, -0.10, 0.22), "aR": 35, "aL": 35,
     "hL": (0.16, -0.62, 1.26), "eL": (0.55, -0.25, 1.05), "hR": (-0.02, -0.40, 1.32), "eR": (-0.55, 0.10, 1.40)},
    # the loose
    dict(ACRO_ARCHER, t=ACRO_SHOT_AT),
    # follow-through: the string hand flicks back past the ear, floating
    {"t": 0.30, "pitch": -36, "hR": (-0.18, 0.08, 1.58), "eR": (-0.55, 0.40, 1.45)},
    # into the tuck and over backwards (hands, bow and all, to the shins)
    dict(TUCK, t=0.38, off=(0.0, 0.0, 0.0), pitch=-110, head=40,
         hL=(0.16, -0.42, 0.95), eL=(0.50, -0.10, 1.05)),
    {"t": 0.47, "pitch": -210},
    {"t": 0.56, "pitch": -295},
    # opening: legs down for the ground, arms out for balance
    {"t": 0.65, "off": (0.0, 0.0, 0.02), "pitch": -350, "lean": 20, "head": -5,
     "fR": (-0.16, 0.06, 0.22), "kR": (-0.20, -1.0, 0.70), "fL": (0.16, -0.10, 0.22), "kL": (0.20, -1.0, 0.70),
     "aR": 25, "aL": 25,
     "hL": (0.55, -0.25, 1.10), "eL": (0.75, 0.10, 1.20), "hR": (-0.45, -0.25, 1.05), "eR": (-0.75, 0.10, 1.15)},
    {"t": 0.72, "pitch": -360, "lean": 14, "fR": (-0.16, 0.08, 0.14), "fL": (0.16, -0.12, 0.14), "aR": 15, "aL": 15},
    {"t": ACRO_AIR_SECONDS},
]

# Hero landing, then up to the rest stance: the touchdown drives down onto the right knee with the right fist on the
# ground, the left foot planted ahead and the bow held out low to the left side, head up; it holds, then stands.
ACRO_HERO = {"off": (0.0, 0.0, -0.56), "pitch": 0, "lean": 38, "side": -4, "head": -28,
             "fL": (W, (0.20, -0.34, G)), "kL": (0.35, -1.0, 0.70), "aL": 0,
             "fR": (W, (-0.14, 0.40, 0.06)), "kR": (-0.20, -0.60, -0.40), "aR": -40,
             "hR": (-0.16, -0.34, 0.60), "eR": (-0.55, 0.20, 0.90),
             "hL": (0.62, 0.02, 1.00), "eL": (0.70, 0.40, 1.20)}
ACRO_LAND = [
    {"t": 0.00, "off": (0.0, 0.0, -0.22), "pitch": 0, "lean": 22, "head": -8,
     "fL": (W, (0.18, -0.30, G)), "kL": (0.30, -1.0, 0.70), "aL": 0,
     "fR": (W, (-0.15, 0.28, G)), "kR": (-0.20, -1.0, 0.60), "aR": 0,
     "hR": (-0.40, -0.25, 0.95), "eR": (-0.70, 0.10, 1.05), "hL": (0.55, -0.20, 1.10), "eL": (0.75, 0.10, 1.20)},
    dict(ACRO_HERO, t=0.12),
    {"t": 0.50, "off": (0.0, 0.0, -0.53), "lean": 34, "head": -24},
    {"t": 0.72, "off": (0.0, 0.0, -0.24), "lean": 14, "side": 0, "head": -6, "base": 0.2,
     "fR": (W, (-0.14, 0.10, G)), "kR": (-0.18, -1.0, 0.60), "aR": 0,
     "hR": (-0.30, -0.20, 0.95), "eR": (-0.55, 0.10, 1.05), "hL": (0.32, -0.15, 0.95), "eL": (0.55, 0.20, 1.10)},
    dict(REST_END, t=ACRO_LAND_SECONDS),
]

CLIP_LENGTHS = {"Acrobatic_Shot_Air": ACRO_AIR_SECONDS, "Acrobatic_Shot_Land": ACRO_LAND_SECONDS}

CLIPS = {
    "Acrobatic_Shot_Air": ("human@acrobatic_shot_air.fbx", ACRO_AIR),
    "Acrobatic_Shot_Land": ("human@acrobatic_shot_land.fbx", ACRO_LAND),
}


# ------------------------------------------------------------------------------------------ bake / export / sheets
def build_clip(ctx, name, raw_keys):
    rig, base, rest = ctx
    keys = fill_keys(raw_keys, rest)
    for a in list(bpy.data.actions):
        bpy.data.actions.remove(a)
    rig.animation_data_create()
    rig.animation_data.action = None
    bpy.context.scene.render.fps = FPS
    action = bpy.data.actions.new(name)
    rig.animation_data.action = action
    slot = action.slots.new(id_type="OBJECT", name=rig.name)
    rig.animation_data.action_slot = slot
    last = 1 + int(round(CLIP_LENGTHS.get(name, CLIP_SECONDS) * FPS))
    for f in range(1, last + 1):
        bpy.context.scene.frame_set(f)
        solve_frame(rig, base, rest, sample(keys, (f - 1) / FPS))
        S.key_pose(rig, f)
    bpy.context.scene.frame_start = 1
    bpy.context.scene.frame_end = last
    cb = action.layers[0].strips[0].channelbag(slot)
    for fc in cb.fcurves:
        for kp in fc.keyframe_points:
            kp.interpolation = "LINEAR"
        fc.update()
    return action


def report(ctx, name):
    """Lowest point of the body per frame (the ground is z 0) and the hand / foot reach errors at the keys."""
    rig = ctx[0]
    names = ("pelvis", "head", "hand_R", "hand_L", "ball_R", "ball_L")
    body = ("pelvis", "spine_2", "neck_0", "head", "clavicle_L", "clavicle_R", "arm_lower_L", "arm_lower_R", "hand_L",
            "hand_R", "leg_lower_L", "leg_lower_R", "ankle_L", "ankle_R", "ball_L", "ball_R")
    print(f"{name}: frame  pelvis  head  handR  handL  ballR  ballL  lowest (z, m)")
    for f in range(1, bpy.context.scene.frame_end + 1):
        bpy.context.scene.frame_set(f)
        z = [S.bone_world(rig, b).z for b in names]
        low = min((S.bone_world(rig, b).z, b) for b in body)
        print(f"  {f:2d} " + " ".join(f"{v:6.2f}" for v in z) + f"  {low[0]:5.2f} {low[1]}")


def export_clips(names):
    ctx = setup()
    for name in names:
        fbx, keys = CLIPS[name]
        build_clip(ctx, name, keys)
        report(ctx, name)
        S.export_clip(ctx[0], fbx)


def sheet(out_dir, name, views, step, frames=None, res=(320, 400)):
    ctx = setup()
    build_clip(ctx, name, CLIPS[name][1])
    report(ctx, name)
    bpy.ops.mesh.primitive_plane_add(size=6.0, location=(0.0, 0.0, 0.0))
    os.makedirs(out_dir, exist_ok=True)
    for f in frames or range(1, bpy.context.scene.frame_end + 1, step):
        bpy.context.scene.frame_set(f)
        for view in views:
            S.setup_render(os.path.join(out_dir, f"{name}__f{f:02d}__{view}.png"), view, res=res)
            bpy.ops.render.render(write_still=True)


if __name__ == "__main__":
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    if argv and argv[0] == "export":
        export_clips(argv[1:] or list(CLIPS))
    elif argv and argv[0] == "sheet":
        views = S.parse_flag(argv, "--views", "front,right").split(",")
        step = int(S.parse_flag(argv, "--step", "3"))
        frames = S.parse_flag(argv, "--frames", "")
        frames = [int(f) for f in frames.split(",")] if frames else None
        sheet(argv[1], argv[2], views, step, frames, (640, 800) if frames else (320, 400))
    else:
        print(__doc__)
