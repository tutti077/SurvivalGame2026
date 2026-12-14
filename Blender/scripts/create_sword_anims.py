"""Author the one-handed sword clips for the s&box human rig and export them as engine animation FBX.

The rig is the engine's citizen_human_male_REF.fbx; the base body stance (finger curl, legs, hips) comes
from the retargeted right-hand item pose. Each pose is a list of operations in WORLD metres (Blender world:
the character faces -Y, its right side is -X, Z up; engine x,y,z = -bY, bX, bZ):

  ["twist", deg]                     turn the shoulders about the spine (+ = toward the character's LEFT),
                                     spread over spine_0..2; the head is re-aimed forward afterwards
  ["lean", deg]                      bend the spine forward (+) or back (-)
  ["rot", bone, axis, deg]           rotate one bone about a world axis ("x", "y", "z") around its head
  ["grip", [fist], [blade], [elbow], (wrist)]  right arm: put the FIST (hold_R) at a point with the blade pointing
                                     along a direction; the elbow placement is searched so the wrist stays inside
                                     human limits (natural hammer grip, pronation and flex budgets), the
                                     elbow leaning toward the hint direction; optional wanted forearm -> blade
                                     angle in degrees (item grip ~75: smaller = wrist snapped through, larger = cocked)
  ["arm", [elev, azim], humeral, flex, pronation, cock]   right arm by joint angles (forward kinematics, chest frame;
                                     see solve_arm) - every strike frame and cocked pose is authored this way (CHAINS)
  ["shoulder", protract, elevate]    the right shoulder girdle (clavicle) follows the next grip's fist like a scapula
                                     follows the arm, plus these extra degrees (+ forward / + up)
  ["left", [hand], [pole]]           left arm: two-bone reach for the left hand, elbow toward the pole point
  ["right", [hand], [pole]]          the same reach for the right hand (poses without a sword: the wingsuit)
  ["open_hands"]                     both hands to the rig's rest (straight wrist, open fingers); before the reaches

The wrist is never set free-hand: the hand's orientation always comes from the measured grip of the
engine's own right-hand item pose, so the sword sits in a closed fist with the blade at the grip angle.
IK target bones are synced to the hands so graph IK never pulls a hand away from its clip.

A clip is a list of (seconds, pose) keys with Bezier easing. Clips export to
Assets/models/player/animations/human@sword_*.fbx (registered by Tools/make_human_sword_assets.py).

Usage (from the repo root):
  blender -b --python Blender/scripts/create_sword_anims.py -- render  <outDir> [POSE ...] [--views a,b]
  blender -b --python Blender/scripts/create_sword_anims.py -- sheet   <outDir> <clip> [--views a,b] [--step n]
  blender -b --python Blender/scripts/create_sword_anims.py -- export  [clip ...]
  blender -b --python Blender/scripts/create_sword_anims.py -- check   [report.txt]   anatomy checks: every pose,
                                     every strike-clip frame and every graph blend; exit 1 on any failure
  blender -b --python Blender/scripts/create_sword_anims.py -- tune    [POSE ...]     search small fist / blade
                                     corrections that clear the limits; writes sword_pose_tuning.json
  blender -b --python Blender/scripts/create_sword_anims.py -- windarc tip distance share per wind-up clip frame ->
                                     Assets/data/sword_wind_arc.json (also written by an export of a Sword_Cocked_* clip)
  blender -b --python Blender/scripts/create_sword_anims.py -- strikeblade  the strike clips' fist + blade per swoop frame ->
                                     Assets/data/sword_strike_blade.json, the host's hit path (also written by a strike export)

The three strikes are authored joint by joint (the "arm" op, CHAINS): key rows of joint angles, splined and baked one
pose per frame. Nothing here mirrors the host's hit path: an export of a strike clip bakes the clip's own blade per frame
to Assets/data/sword_strike_blade.json, which the host reads.
"""
import json
import math
import os
import random
import sys

import bpy
import os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import blend_beside  # every FBX gets an editable .blend of the same name beside it
from mathutils import Matrix, Quaternion, Vector

ROOT = r"M:/s&box/Projects/SurvivalGame2026"
SBOX = r"M:/SteamLibrary/steamapps/common/sbox/addons/citizen/Assets/models/citizen_human"
REF = SBOX + "/citizen_human_male_REF.fbx"
BASE_CLIP = SBOX + "/animations/retargeted/weapons/human@holditem_rh_pose_standing_01.fbx"
FIST_CLIP = SBOX + "/animations/retargeted/weapons/human@melee_punch_pose_standing_01.fbx"
# Sword grip inside the closed right fist (hand_R-local centimetres / directions, measured from the punch pose):
# the tunnel between palm and curled fingers, the handle running along the knuckle line (pinky -> index), the
# cutting edge toward the knuckles. hold_R is posed onto this frame in every clip, so the engine (which hangs the
# sword on hold_R: blade = local +Z, edge = local +X) puts the handle through the fist.
FIST_CURL = 0.85                       # punch-pose finger curl blended over the item pose (1 = tight punch fist)
GRIP_ORIGIN = (10.0, 0.0, -1.9)
GRIP_AXIS = (0.17, 0.92, 0.35)
OUT_DIR = ROOT + "/Assets/models/player/animations"
FPS = 30
WORLD_AXES = {"x": Vector((1, 0, 0)), "y": Vector((0, 1, 0)), "z": Vector((0, 0, 1))}
VERBOSE = os.environ.get("SWORD_VERBOSE") == "1"
LAST_GRIP = {}

# Wrist budgets for the grip search (degrees beyond the item pose's own wrist).
PRONATION_FREE = 45.0      # forearm twist that costs nothing
WRIST_BAND = 6             # a grip with a wanted wrist angle searches only this many degrees either side of it
SWING_FREE = 20.0          # flex / deviation that costs nothing
SHOULDER_ROLL_FREE = 45.0  # upper-arm roll about its own axis (internal / external rotation) that costs nothing


# ------------------------------------------------------------------------------------------ rig
def import_rig():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=REF, use_anim=False, automatic_bone_orientation=False)
    rig = next(o for o in bpy.data.objects if o.type == "ARMATURE")
    bpy.context.scene.render.fps = FPS
    for pb in rig.pose.bones:
        pb.rotation_mode = "QUATERNION"
    return rig


def apply_base(rig, base):
    for pb in rig.pose.bones:
        m = base.get(pb.name)
        pb.matrix_basis = m if m is not None else Matrix.Identity(4)
    bpy.context.view_layer.update()


def import_base_pose(rig, clip, frame=2):
    """The retargeted clip FBX carries its pose as the armature REST pose (bases are identity), so the pose
    is transferred by armature-space matrices: rotations from the clip, rest lengths kept, parents first."""
    before = set(bpy.data.objects)
    bpy.ops.import_scene.fbx(filepath=clip, use_anim=True, automatic_bone_orientation=False)
    new = [o for o in bpy.data.objects if o not in before]
    arm = next(o for o in new if o.type == "ARMATURE")
    bpy.context.scene.frame_set(frame)
    bpy.context.view_layer.update()
    to_ref = rig.matrix_world.inverted() @ arm.matrix_world
    desired = {pb.name: (to_ref @ pb.matrix) for pb in arm.pose.bones}
    for o in new:
        bpy.data.objects.remove(o, do_unlink=True)
    for a in list(bpy.data.actions):
        bpy.data.actions.remove(a)
    base, pose_mats, ordered = {}, {}, []
    stack = [b for b in rig.pose.bones if b.parent is None]
    while stack:
        b = stack.pop(0)
        ordered.append(b)
        stack.extend(b.children)
    for pb in ordered:
        d = desired.get(pb.name)
        rest = pb.bone.matrix_local
        if pb.parent is None:
            parent_pose, rest_local = Matrix.Identity(4), rest
        else:
            parent_pose = pose_mats[pb.parent.name]
            rest_local = pb.parent.bone.matrix_local.inverted() @ rest
        if d is None:
            basis = Matrix.Identity(4)
        else:
            target = d.copy()
            if pb.parent is not None:
                target.translation = (parent_pose @ rest_local).translation
            basis = (parent_pose @ rest_local).inverted() @ target
            if pb.parent is not None:
                basis = basis.to_quaternion().to_matrix().to_4x4()
        base[pb.name] = basis
        pose_mats[pb.name] = parent_pose @ rest_local @ basis
    apply_base(rig, base)
    return base


# ------------------------------------------------------------------------------------------ helpers
def mw3(rig):
    """Rotation part of the armature object's world matrix (it also carries a 0.01 scale)."""
    return rig.matrix_world.to_3x3().normalized()


def to_arm_point(rig, p):
    return rig.matrix_world.inverted() @ Vector(p)


def to_arm_dir(rig, v):
    return (mw3(rig).inverted() @ Vector(v)).normalized()


def bone_world(rig, name):
    return (rig.matrix_world @ rig.pose.bones[name].matrix).translation


def rot3(pb):
    return pb.matrix.to_3x3().normalized()


def set_rot(rig, pb, r3):
    """Set a pose bone's armature-space rotation, keeping its head where its parent puts it."""
    head = pb.matrix.translation.copy()
    m = r3.to_4x4()
    m.translation = head
    pb.matrix = m
    bpy.context.view_layer.update()


def frame_of(a, n):
    """Orthonormal frame (columns) from a primary axis and a secondary hint."""
    x = a.normalized()
    y = (n - x * n.dot(x))
    if y.length < 1e-6:
        y = x.orthogonal()
    y.normalize()
    z = x.cross(y)
    return Matrix((x, y, z)).transposed()


def rotate_about(rig, pb, axis_world, radians, pivot_world):
    inv = rig.matrix_world.inverted()
    axis = (inv.to_3x3() @ Vector(axis_world)).normalized()
    pivot = inv @ Vector(pivot_world)
    q = Quaternion(axis, radians)
    pb.matrix = Matrix.Translation(pivot) @ q.to_matrix().to_4x4() @ Matrix.Translation(-pivot) @ pb.matrix
    bpy.context.view_layer.update()


def swing_twist_deg(q, axis):
    """Decompose quaternion q into a twist about `axis` and the remaining swing; return both in degrees."""
    a = axis.normalized()
    p = Vector((q.x, q.y, q.z)).dot(a)
    twist = Quaternion((q.w, a.x * p, a.y * p, a.z * p))
    if twist.magnitude < 1e-8:
        twist = Quaternion()
    twist.normalize()
    swing = q @ twist.inverted()
    tw = math.degrees(2.0 * math.atan2(p, q.w))
    tw = (tw + 180.0) % 360.0 - 180.0
    sw = math.degrees(swing.angle)
    if sw > 180.0:
        sw = 360.0 - sw
    return tw, sw


# ------------------------------------------------------------------------------------------ grip model
class Grip:
    """Measured once from the base (right-hand item) pose: arm lengths, the hand's grip frame and the
    elbow hinge axes. Everything in armature space (centimetres)."""

    def __init__(self, rig):
        pb = rig.pose.bones
        self.up, self.lo, self.hand, self.hold = pb["arm_upper_R"], pb["arm_lower_R"], pb["hand_R"], pb["hold_R"]
        S, E, H = self.up.matrix.translation, self.lo.matrix.translation, self.hand.matrix.translation
        G = self.hold.matrix.translation
        self.l1, self.l2 = (E - S).length, (H - E).length
        Ru, Rl, Rh = rot3(self.up), rot3(self.lo), rot3(self.hand)
        F = (H - E).normalized()
        B = (rot3(self.hold) @ Vector((0, 0, 1))).normalized()
        n = (E - S).cross(H - E).normalized()
        self.F0, self.B0 = Rh.inverted() @ F, Rh.inverted() @ B
        self.off = Rh.inverted() @ (G - H)                      # fist (hold_R) offset from the wrist, hand-local
        self.grip_deg = math.degrees(self.F0.angle(self.B0))
        self.Lh = frame_of(self.B0, self.F0)                     # hand-local grip frame
        self.au, self.nu = Ru.inverted() @ (E - S).normalized(), Ru.inverted() @ n
        self.al, self.nl = Rl.inverted() @ F, Rl.inverted() @ n
        self.Q0 = (Rl.inverted() @ Rh).to_quaternion()           # forearm->hand rotation of the item pose
        self.F0_in_lo = Rl.inverted() @ F                        # forearm axis in lower-arm local
        self.clav = pb["clavicle_R"]
        self.C0 = (rot3(self.clav).inverted() @ Ru).to_quaternion()  # clavicle->upper-arm rotation of the item pose
        self.chest0 = rot3(pb["spine_2"]).copy()                 # chest frame of the item pose (the shoulder girdle's axes)


# Shoulder girdle (Mark 2026-11-25: "their shoulder will definitely be coming into play for the attacks, its like a baseball
# bat"). The rig's clavicle_R (sternum -> shoulder joint, 17 cm) carries the whole arm: rotating it about the chest's up axis
# drives the shoulder forward (protraction) or back (retraction), about the chest's forward axis it shrugs the shoulder up.
# A ["shoulder", protract, elevate] op before a grip makes the girdle follow the fist the way a real scapula follows the arm
# (forward and across -> protracted, out to the side / behind -> retracted, raised -> elevated), plus the op's extra degrees.
# Poses without the op (the waist carry, guards, wingsuit) keep the item pose's clavicle.
SHOULDER_PROTRACT_GAIN, SHOULDER_PROTRACT_FROM = 0.24, 20.0   # deg of protraction per deg of arm yaw past 20 deg out
SHOULDER_ELEVATE_GAIN, SHOULDER_ELEVATE_FROM = 0.28, -15.0    # deg of shrug per deg of arm pitch above 15 deg down
SHOULDER_PROTRACT_RANGE = (-20.0, 30.0)                        # clavicle yaw: retracted .. fully protracted
SHOULDER_ELEVATE_RANGE = (-6.0, 30.0)                          # clavicle pitch: depressed .. full shrug


def shoulder_girdle(rig, grip, fist_world, extra_protract=0.0, extra_elevate=0.0):
    pb = rig.pose.bones
    clav = grip.clav
    m = mw3(rig)
    chest = m @ rot3(pb["spine_2"]) @ grip.chest0.inverted() @ m.inverted()
    up, fwd, out = chest @ Vector((0, 0, 1)), chest @ Vector((0, -1, 0)), chest @ Vector((-1, 0, 0))
    v = Vector(fist_world) - bone_world(rig, "arm_upper_R")
    vf, vo, vu = v.dot(fwd), v.dot(out), v.dot(up)
    h = math.hypot(vf, vo)
    yaw = math.degrees(math.atan2(vf, vo))                 # 0 = straight out to the right, 90 = forward, 180 = across
    pitch = math.degrees(math.atan2(vu, h))
    flat = min(1.0, 1.6 * h / max(v.length, 1e-6))         # an arm pointing straight up / down has no yaw to follow
    protract = SHOULDER_PROTRACT_GAIN * (yaw - SHOULDER_PROTRACT_FROM) * flat + extra_protract
    elevate = SHOULDER_ELEVATE_GAIN * (pitch - SHOULDER_ELEVATE_FROM) + extra_elevate
    protract = max(SHOULDER_PROTRACT_RANGE[0], min(SHOULDER_PROTRACT_RANGE[1], protract))
    elevate = max(SHOULDER_ELEVATE_RANGE[0], min(SHOULDER_ELEVATE_RANGE[1], elevate))
    pivot = bone_world(rig, "clavicle_R")
    carried = rot3(clav).copy()
    rotate_about(rig, clav, up, math.radians(protract), pivot)      # +up: the right shoulder swings forward
    rotate_about(rig, clav, -fwd, math.radians(elevate), pivot)     # -forward (= back): the right shoulder rises
    LAST_GRIP.update(protract=protract, elevate=elevate)
    return carried




def hand_rot_for(grip, F, B):
    """Hand rotation (armature space) whose grip frame matches blade B with the forearm toward F."""
    return frame_of(B, F) @ grip.Lh.transposed()


def solve_grip(rig, grip, fist_world, blade_world, elbow_hint_world, wrist_deg=None, roll_frame=None):
    """wrist_deg: the wanted angle between forearm and blade (the item grip is ~75; smaller = the wrist snapped through
    so the blade runs on along the arm, larger = cocked back), held within WRIST_BAND degrees. Without it the grip stays
    near the item pose's angle. roll_frame: the clavicle rotation the upper-arm roll is measured against - the clavicle as
    the spine carries it, before shoulder_girdle turned it, so the roll limit means what it meant with a fixed shoulder
    (armature space)."""
    dd_want = 0.0 if wrist_deg is None else wrist_deg - grip.grip_deg
    dd_cost = 0.01 if wrist_deg is None else 0.15
    dd_range = range(-50, 36, 5) if wrist_deg is None else         [d for d in range(-50, 36) if abs(d - dd_want) <= WRIST_BAND and (d - int(round(dd_want))) % 2 == 0]
    P = to_arm_point(rig, fist_world)
    B = to_arm_dir(rig, blade_world)
    hint = to_arm_dir(rig, elbow_hint_world)
    S = grip.up.matrix.translation.copy()
    Rc_inv = (roll_frame if roll_frame is not None else rot3(grip.clav)).inverted()
    U = B.orthogonal().normalized()
    V = B.cross(U).normalized()
    best = None
    for dd in dd_range:
        th = math.radians(grip.grip_deg + dd)
        for az in range(0, 360, 4):
            a = math.radians(az)
            F = (B * math.cos(th) + (U * math.cos(a) + V * math.sin(a)) * math.sin(th)).normalized()
            Rh = hand_rot_for(grip, F, B)
            H = P - Rh @ grip.off
            E = H - F * grip.l2
            reach = abs((E - S).length - grip.l1)
            line = (H - S)
            if line.length < 1e-6:
                continue
            u = line.normalized()
            e_perp = (E - S) - u * (E - S).dot(u)
            hint_score = e_perp.normalized().dot(hint) if e_perp.length > 1e-6 else 0.0
            n = (E - S).cross(H - E)
            if n.length < 1e-6:
                continue
            Rl = frame_of(F, n) @ frame_of(grip.al, grip.nl).transposed()
            Q = (Rl.inverted() @ Rh).to_quaternion()
            D = grip.Q0.inverted() @ Q
            tw, sw = swing_twist_deg(D, grip.F0_in_lo)
            Ru = frame_of(E - S, n) @ frame_of(grip.au, grip.nu).transposed()
            Du = grip.C0.inverted() @ (Rc_inv @ Ru).to_quaternion()
            roll, _ = swing_twist_deg(Du, grip.au)
            # elbow must bend the right way: forearm folds toward the inside of the arm, never hyper-extends
            bend = (E - S).normalized().dot(F)
            score = (reach * 1.5
                     + max(0.0, abs(tw) - PRONATION_FREE) * 0.08
                     + max(0.0, abs(tw) - 80.0) * 0.3
                     + max(0.0, abs(roll) - SHOULDER_ROLL_FREE) * 0.12
                     + max(0.0, sw - SWING_FREE) * 0.08
                     + abs(dd - dd_want) * dd_cost
                     - hint_score * 2.5
                     + (3.0 if bend < -0.2 else 0.0))
            if best is None or score < best[0]:
                best = (score, F, Rh, E, H, n, tw, sw, reach, dd, roll)
    score, F, Rh, E, H, n, tw, sw, reach, dd, roll = best
    LAST_GRIP.update(reach_cm=reach, pronation=tw, wrist=sw, roll=roll, grip_angle=grip.grip_deg + dd)
    # Rigid lengths: put the elbow on the upper-arm sphere, the wrist one forearm further along F.
    E2 = S + (E - S).normalized() * grip.l1
    H2 = E2 + F * grip.l2
    n2 = (E2 - S).cross(H2 - E2).normalized()
    set_rot(rig, grip.up, frame_of(E2 - S, n2) @ frame_of(grip.au, grip.nu).transposed())
    set_rot(rig, grip.lo, frame_of(H2 - E2, n2) @ frame_of(grip.al, grip.nl).transposed())
    set_rot(rig, grip.hand, Rh)
    if VERBOSE:
        fist = bone_world(rig, "hold_R")
        print(f"    grip: reach err {reach:.1f}cm twist {tw:.0f} swing {sw:.0f} dd {dd} roll {roll:.0f} "
              f"fist {tuple(round(v, 2) for v in fist)} want {tuple(round(v, 2) for v in fist_world)}")


def solve_left(rig, target_world, pole_world, side="L"):
    """Two-bone reach for a hand (the left by default): the hand keeps its orientation relative to the forearm."""
    pb = rig.pose.bones
    hand, lower, upper = pb["hand_" + side], pb["arm_lower_" + side], pb["arm_upper_" + side]
    T, Pl = Vector(target_world), Vector(pole_world)
    S, E, H = bone_world(rig, upper.name), bone_world(rig, lower.name), bone_world(rig, hand.name)
    l1, l2 = (E - S).length, (H - E).length
    d = max(abs(l1 - l2) + 0.01, min((T - S).length, l1 + l2 - 0.005))
    cur = math.acos(max(-1.0, min(1.0, (S - E).normalized().dot((H - E).normalized()))))
    want = math.acos(max(-1.0, min(1.0, (l1 * l1 + l2 * l2 - d * d) / (2 * l1 * l2))))
    n = (H - E).cross(S - E)
    if n.length < 1e-6:
        n = (T - S).cross(Pl - S)
    rotate_about(rig, lower, n.normalized(), cur - want, E)
    S, H = bone_world(rig, upper.name), bone_world(rig, hand.name)
    q = (H - S).normalized().rotation_difference((T - S).normalized())
    if q.angle > 1e-6:
        rotate_about(rig, upper, q.axis, q.angle, S)
    S, E, H = bone_world(rig, upper.name), bone_world(rig, lower.name), bone_world(rig, hand.name)
    u = (H - S).normalized()
    e = (E - S) - u * (E - S).dot(u)
    p = (Pl - S) - u * (Pl - S).dot(u)
    if e.length > 1e-6 and p.length > 1e-6:
        rotate_about(rig, upper, u, math.atan2(e.cross(p).dot(u), e.dot(p)), S)


# ------------------------------------------------------------------------------------------ joint-angle right arm
# Mark 2026-11-27 ("do you know anatomy?"): the strikes are authored joint by joint, not solved onto a hit arc.
# Directions are in the CHEST frame, so the arm rides the torso's twist and lean: elev 0 = hanging straight down,
# 90 = level, 180 = straight up; azim 0 = out to the right side, 90 = forward, 180 = across to the left, -90 = behind.
def chest_axes(rig, grip):
    """World up / forward / out-to-the-right of the chest as the spine carries it (the item pose's chest = world)."""
    m = mw3(rig)
    chest = m @ rot3(rig.pose.bones["spine_2"]) @ grip.chest0.inverted() @ m.inverted()
    return chest @ Vector((0, 0, 1)), chest @ Vector((0, -1, 0)), chest @ Vector((-1, 0, 0))


def chest_dir(axes, elev, azim):
    up, fwd, out = axes
    e, a = math.radians(elev), math.radians(azim)
    return (-up * math.cos(e) + (out * math.cos(a) + fwd * math.sin(a)) * math.sin(e)).normalized()


def solve_arm(rig, grip, upper, humeral, flex, pronation, cock, shoulder=None):
    """Right arm from joint angles (forward kinematics, every angle continuous through a strike):
    upper     (elev, azim) of the upper arm in the chest frame
    humeral   rotation of the upper arm about its own axis: 0 = the forearm folds forward when the arm hangs and UP when it
              is raised in front (the neutral carried along the shortest swing from straight forward), + = external
              (the forearm folds out / back), - = internal (across the body)
    flex      elbow flexion (0 = straight; the interior angle is 180 - flex)
    pronation forearm roll: 0 = thumb along the fold of the elbow (thumb up with the forearm forward), + = palm down (pronated)
    cock      degrees from the forearm to the blade (the item grip ~75; more = radial deviation / cocked back, less = ulnar
              / snapped through, ~40 is full ulnar). The sword leaves the fist on the thumb side.
    The shoulder girdle follows the fist (`shoulder` = its extra protract / elevate degrees)."""
    axes = chest_axes(rig, grip)
    up_c, fwd_c, out_c = axes
    du = chest_dir(axes, *upper)
    n = Quaternion(du, math.radians(humeral)) @ (fwd_c.rotation_difference(du) @ out_c)
    n = (n - du * n.dot(du)).normalized()
    f = math.radians(flex)
    df = (du * math.cos(f) + n.cross(du) * math.sin(f)).normalized()
    T = Quaternion(df, -math.radians(pronation)) @ n.cross(df).normalized()
    c = math.radians(cock)
    bw = (df * math.cos(c) + T * math.sin(c)).normalized()
    scale = rig.matrix_world.to_scale()[0]
    carried = None
    if shoulder is not None:
        fist_est = bone_world(rig, "arm_upper_R") + du * grip.l1 * scale + df * grip.l2 * scale
        carried = shoulder_girdle(rig, grip, fist_est, *shoulder)
    Du, Df, B, N = to_arm_dir(rig, du), to_arm_dir(rig, df), to_arm_dir(rig, bw), to_arm_dir(rig, n)
    S = grip.up.matrix.translation.copy()
    E = S + Du * grip.l1
    H = E + Df * grip.l2
    Rh = hand_rot_for(grip, Df, B)
    Ru = frame_of(E - S, N) @ frame_of(grip.au, grip.nu).transposed()
    Rl = frame_of(H - E, N) @ frame_of(grip.al, grip.nl).transposed()
    set_rot(rig, grip.up, Ru)
    set_rot(rig, grip.lo, Rl)
    set_rot(rig, grip.hand, Rh)
    # the same wrist / forearm / humerus measures solve_grip reports (beyond the item pose), for the limit checks
    D = grip.Q0.inverted() @ (Rl.inverted() @ Rh).to_quaternion()
    tw, sw = swing_twist_deg(D, grip.F0_in_lo)
    LAST_GRIP.update(reach_cm=0.0, pronation=0.0, wrist=sw, roll=0.0, grip_angle=cock,
                     blade_world=bw.copy(), forearm_world=df.copy(), humeral=humeral, flex=flex, anat_pronation=pronation)


SPINE = (("spine_0", 0.30), ("spine_1", 0.35), ("spine_2", 0.35))


def keep_head(rig, base_head):
    """Re-aim neck and head to their base world orientation so the eyes stay on the target while the torso
    twists (the graph's aim layer does the rest in game)."""
    pb = rig.pose.bones
    for name in ("neck_0", "head"):
        set_rot(rig, pb[name], base_head[name])


def sync_ik_targets(rig):
    pb = rig.pose.bones
    for side in ("R", "L"):
        tgt = pb.get(f"hand_{side}_IK_target")
        if tgt is not None:
            tgt.matrix = pb[f"hand_{side}"].matrix.copy()
            bpy.context.view_layer.update()


def apply_pose(rig, base, grip, base_head, ops):
    apply_base(rig, base)
    pb = rig.pose.bones
    torso_done = False
    shoulder = None
    for op in ops:
        kind = op[0]
        if kind in ("grip", "arm", "left", "right") and not torso_done:
            keep_head(rig, base_head)
            torso_done = True
        if kind == "twist":
            for bone, w in SPINE:
                rotate_about(rig, pb[bone], WORLD_AXES["z"], math.radians(op[1] * w), bone_world(rig, bone))
        elif kind == "lean":
            for bone, w in SPINE:
                rotate_about(rig, pb[bone], WORLD_AXES["x"], math.radians(op[1] * w), bone_world(rig, bone))
        elif kind == "rot":
            rotate_about(rig, pb[op[1]], WORLD_AXES[op[2]], math.radians(op[3]), bone_world(rig, op[1]))
        elif kind == "shoulder":
            shoulder = (op[1], op[2])
        elif kind == "grip":
            carried = shoulder_girdle(rig, grip, op[1], *shoulder) if shoulder is not None else None
            solve_grip(rig, grip, op[1], op[2], op[3], op[4] if len(op) > 4 else None, carried)
        elif kind == "arm":
            solve_arm(rig, grip, op[1], op[2], op[3], op[4], op[5], shoulder)
        elif kind == "left":
            solve_left(rig, op[1], op[2])
        elif kind == "right":
            solve_left(rig, op[1], op[2], "R")
        elif kind == "open_hands":
            # both hands back to the rig's rest: straight wrist, open fingers (no sword in a wingsuit), so the
            # two arms are the same pose mirrored
            for b in pb:
                if b.name in ("hand_L", "hand_R") or (b.name.startswith("finger_") and b.name[-2:] in ("_L", "_R")):
                    b.matrix_basis = Matrix.Identity(4)
            bpy.context.view_layer.update()
        else:
            raise ValueError("unknown op " + str(op))
    if not torso_done:
        keep_head(rig, base_head)
    sync_ik_targets(rig)


def make_fist(rig, base):
    """Close the right hand around the sword: finger bones from the punch pose (blended FIST_CURL over the item
    pose) and hold_R moved into the fist tunnel. Edits `base` in place and re-applies it."""
    fist = import_base_pose(rig, FIST_CLIP)
    for name, m in fist.items():
        if name.startswith("finger_") and name.endswith("_R"):
            qa, qb = base[name].to_quaternion(), m.to_quaternion()
            base[name] = qa.slerp(qb, FIST_CURL).to_matrix().to_4x4()
    apply_base(rig, base)
    pb = rig.pose.bones
    Rh = pb["hand_R"].matrix
    R3 = Rh.to_3x3().normalized()
    blade = (R3 @ Vector(GRIP_AXIS)).normalized()
    knuckles = R3 @ Vector((1.0, 0.0, 0.0))
    edge = (knuckles - blade * knuckles.dot(blade)).normalized()
    frame = Matrix((edge, blade.cross(edge), blade)).transposed().to_4x4()   # columns X = edge, Y, Z = blade
    frame.translation = Rh @ Vector(GRIP_ORIGIN)
    pb["hold_R"].matrix = frame
    bpy.context.view_layer.update()
    base["hold_R"] = pb["hold_R"].matrix_basis.copy()
    apply_base(rig, base)


def setup():
    rig = import_rig()
    base = import_base_pose(rig, BASE_CLIP)
    make_fist(rig, base)
    grip = Grip(rig)
    base_head = {n: rot3(rig.pose.bones[n]).copy() for n in ("neck_0", "head")}
    if VERBOSE:
        print(f"grip: l1 {grip.l1:.1f} l2 {grip.l2:.1f} grip angle {grip.grip_deg:.0f} "
              f"shoulder {tuple(round(v, 3) for v in bone_world(rig, 'arm_upper_R'))}")
    ctx = rig, base, grip, base_head
    retime_strikes(ctx)
    return ctx


# ------------------------------------------------------------------------------------------ clips
def key_pose(rig, frame):
    for pb in rig.pose.bones:
        pb.keyframe_insert("rotation_quaternion", frame=frame)
        pb.keyframe_insert("location", frame=frame)


def segment_ease(index, count, t):
    """Timing inside one key-to-key segment. Strikes: accelerate into contact (segment 0), decelerate through the
    follow-through (segment 1), smooth after. Two-key clips: smooth. The path is always the per-bone slerp the
    checker validates; only the timing along it changes."""
    if count >= 3 and index == 0:
        return t ** 1.5
    if count >= 3 and index == 1:
        return 1.0 - (1.0 - t) ** 2
    return t * t * (3.0 - 2.0 * t)


EASES = {"linear": lambda t: t, "in": lambda t: t * t, "out": lambda t: 1.0 - (1.0 - t) ** 2,
         "smooth": lambda t: t * t * (3.0 - 2.0 * t)}


def clip_keys(entry):
    """CLIPS entry -> (fbx, keys, fps). Keys are (seconds, pose) or (seconds, pose, ease into this key)."""
    fbx, keys = entry[0], entry[1]
    return fbx, keys, (entry[2] if len(entry) > 2 else FPS)


def build_clip(ctx, name, keys, fps=FPS):
    """Bake the clip frame by frame: each key pose is solved once, frames in between are per-bone slerps between
    the neighbouring keys (exactly what -- check and the tuner validate), keyed with linear interpolation."""
    rig, base, grip, base_head = ctx
    for a in list(bpy.data.actions):
        bpy.data.actions.remove(a)
    rig.animation_data_create()
    rig.animation_data.action = None
    bpy.context.scene.render.fps = fps
    poses, eases = [], []
    for key in keys:
        seconds, pose_name = key[0], key[1]
        LAST_GRIP.clear()
        apply_pose(rig, base, grip, base_head, tuned_ops(pose_name))
        poses.append((1 + int(round(seconds * fps)), capture_basis(rig)))
        eases.append(EASES[key[2]] if len(key) > 2 else None)
    action = bpy.data.actions.new(name)
    rig.animation_data.action = action
    slot = action.slots.new(id_type="OBJECT", name=rig.name)
    rig.animation_data.action_slot = slot
    last = poses[-1][0] if len(poses) > 1 else 2
    nseg = len(poses) - 1
    for f in range(1, last + 1):
        bpy.context.scene.frame_set(f)
        if nseg <= 0:
            apply_base(rig, poses[0][1])
        else:
            i = max(j for j in range(nseg) if poses[j][0] <= f) if f >= poses[0][0] else 0
            i = min(i, nseg - 1)
            f0, a = poses[i]
            f1, b = poses[i + 1]
            t = 0.0 if f1 == f0 else min(1.0, max(0.0, (f - f0) / (f1 - f0)))
            ease = eases[i + 1]
            blend_poses(rig, a, b, ease(t) if ease else segment_ease(i, nseg, t))
        key_pose(rig, f)
    bpy.context.scene.frame_start = 1
    bpy.context.scene.frame_end = last
    cb = action.layers[0].strips[0].channelbag(slot)
    for fc in cb.fcurves:
        for kp in fc.keyframe_points:
            kp.interpolation = "LINEAR"
        fc.update()
    return action


def export_clip(rig, fbx_name):
    os.makedirs(OUT_DIR, exist_ok=True)
    path = OUT_DIR + "/" + fbx_name
    bpy.ops.object.select_all(action="DESELECT")
    rig.select_set(True)
    bpy.context.view_layer.objects.active = rig
    blend_beside.export_fbx(
        filepath=path, use_selection=True, object_types={"ARMATURE"}, add_leaf_bones=False,
        bake_anim=True, bake_anim_use_all_actions=False, bake_anim_use_nla_strips=False,
        bake_anim_force_startend_keying=True, bake_anim_simplify_factor=0.0, bake_anim_step=1.0,
        apply_unit_scale=True, apply_scale_options="FBX_SCALE_NONE", bake_space_transform=False,
        axis_forward="-Z", axis_up="Y", use_armature_deform_only=False)
    print("exported", path, os.path.getsize(path))


# ------------------------------------------------------------------------------------------ the sword set
# World metres: facing -Y, right -X, up Z. Right shoulder joint ~(-0.19, -0.03, 1.37); arm reach to the
# fist ~0.6 m. Fist = the hold_R point inside the closed hand.
LEFT_GUARD = ["left", [0.22, -0.10, 0.90], [0.40, 0.40, 1.20]]      # relaxed, hanging a little forward
LEFT_BALANCE = ["left", [0.20, -0.30, 1.08], [0.55, 0.05, 0.80]]    # forward for balance during a cut

WINGSUIT_A = [  # wings out: arms spread wide at shoulder height a little behind the body (a dihedral once flat), chest
    # arched, head tipped back so the face looks along the flight, legs a little apart, feet pointed
    ["lean", -8],
    ["open_hands"],
    ["right", [-0.70, 0.10, 1.42], [-0.30, 0.60, 1.80]],
    ["left", [0.70, 0.10, 1.42], [0.30, 0.60, 1.80]],
    ["rot", "neck_0", "x", -20], ["rot", "head", "x", -35],
    ["rot", "leg_upper_L", "y", -10], ["rot", "leg_upper_R", "y", 10],
    ["rot", "ankle_L", "x", 35], ["rot", "ankle_R", "x", 35],
]
WINGSUIT_B = [  # the slow wing flex of the glide loop: arms a little higher and further back
    ["lean", -10],
    ["open_hands"],
    ["right", [-0.69, 0.14, 1.47], [-0.30, 0.60, 1.80]],
    ["left", [0.69, 0.14, 1.47], [0.30, 0.60, 1.80]],
    ["rot", "neck_0", "x", -20], ["rot", "head", "x", -35],
    ["rot", "leg_upper_L", "y", -12], ["rot", "leg_upper_R", "y", 12],
    ["rot", "ankle_L", "x", 35], ["rot", "ankle_R", "x", 35],
]

# Idle carry (Mark 2026-11-17: "the players 'weapon equipped but idle' position has the weapon by their waist ... When we
# change from left right overhead dont change the pose or position of the weapon, that only happens when we actually
# initiate an attack"): one rest pose whatever side the cursor aims; the wind-ups draw up out of it.
REST_WAIST = [  # fist by the right hip, a little forward; blade pointing forward, a little down (low ready)
    ["lean", 2],
    ["grip", [-0.24, -0.18, 0.98], [-0.12, -0.94, -0.33], [-0.2, 0.6, -0.8]],
    LEFT_GUARD,
]
# On guard (Mark 2026-12-01: "For 5 seconds after swinging our sword or getting hit by an attack our player should remain in
# 'combat' animation mode where theyre just kinda on-guard but not blocking or attacking ... holding the sword outward in
# front of them but then kinda like downward as well, kinda like last oasis in combat"): the stance the strikes settle
# into and the carry for PlayerAnimation.CombatStanceSeconds after a swing, a hit or a guard; then the waist again.
# A low guard: with a closed fist the blade stands 40-95 deg off the forearm, so a blade pointing forward AND down only comes
# from a low, nearly straight arm. Holding the fist up at the belly and rolling the forearm 118 deg palm-down against an
# outward-turned upper arm gave the same blade but "elbow is cranked inside out" (Mark 2026-12-01): the forearm roll is the
# pronation column, and it stays near 0 here (12) with the elbow turned out instead (humeral -29).
COMBAT_READY = [  # arm long and low out to the front-right, elbow just off straight, blade reaching forward and ~25 deg down
    ["twist", 8], ["lean", 9],
    ["shoulder", 0, 0],
    ["arm", [38, 52], -29, 14, 12, 42],
    ["left", [0.25, -0.26, 1.04], [0.60, 0.10, 0.85]],
]
SWAP_MID = [  # a held heavy morphed across the face (right / overhead <-> left): sword up in front, point up, clear of the face
    ["twist", 4], ["lean", 4],
    ["grip", [-0.04, -0.46, 1.24], [0.10, -0.25, 0.96], [-0.6, 0.1, -0.8]],
    LEFT_GUARD,
]
# The strikes and their cocked poses are the joint-angle chains below the wind-ups (CHAINS).
SWING_R_SETTLE = [  # out of the wrap on the left: the sword comes back down in front of the belly, point forward-left
    # (the old settle stood the blade up in front of the chest: from the wrapped follow-through it passed the head)
    ["twist", 10], ["lean", 6],
    ["shoulder", 0, 0],
    ["grip", [-0.08, -0.36, 1.05], [0.3, -0.9, -0.3], [-0.5, 0.4, -0.8]],
    LEFT_GUARD,
]

SWING_L_SETTLE = [  # recovery comes up in front before dropping to the waist
    ["twist", -2], ["lean", 5],
    ["shoulder", 0, 0],
    ["grip", [-0.06, -0.45, 1.22], [0.08, -0.25, 0.96], [-0.6, 0.1, -0.8]],
    LEFT_GUARD,
]

# Wind-ups (Mark 2026-11-05, the Last Oasis reference video): the cocked poses are WOUND UP
# behind the head / shoulder with a bent elbow and a cocked wrist, reached by a drawn motion (Sword_Cocked_* clips: WIND_* -> COCKED_*, playhead driven by the windup progress), never a
# straight arm held out on the hit path.
WIND_R = [  # forehand draw, halfway: fist up at the right shoulder, blade standing up
    ["twist", -10], ["lean", 0],
    ["shoulder", 0, 0],
    ["grip", [-0.36, -0.14, 1.40], [-0.10, 0.15, 1.0], [-1.0, 0.1, -0.5]],
    LEFT_GUARD,
]
WIND_L = [  # backhand draw, halfway: fist crossing in front of the left chest, blade up and out to the left
    ["twist", 10], ["lean", 2],
    ["shoulder", 0, 0],
    ["grip", [0.14, -0.33, 1.28], [0.82, 0.30, 0.48], [-0.2, -0.8, -0.6]],
    LEFT_GUARD,
]
WIND_OVER = [  # overhead draw, halfway: fist rising in front of the right shoulder, blade up
    ["twist", -6], ["lean", -2],
    ["shoulder", 0, 0],
    ["grip", [-0.18, -0.24, 1.55], [0.0, 0.15, 1.0], [-1.0, -0.2, -0.3]],
    LEFT_BALANCE,
]
# ------------------------------------------------------------------------------------------ the strikes
# Every strike is authored joint by joint (Mark 2026-11-27: the tip-solved ones were "TERRIBLE ... completely unnatural ...
# do you know anatomy?"; 2026-11-28: the forehand too, "horrendously animated", and the piecewise ones "aren't smooth"). A
# strike is a kinetic chain: the chest turns first, the shoulder drives, the elbow leads and then straightens, the forearm
# rolls and the wrist releases last - the blade lags the hand and whips through contact. Each row is one key of the swoop:
#   seconds, chest twist, lean, shoulder protract, shoulder elevate, upper arm elev, azim, humeral rotation, elbow flex,
#   pronation, wrist cock                                                    (the arm columns: see solve_arm)
# The joint angles run through a monotone cubic over the keys (chain_values) and one pose is baked per 60 fps frame
# (STRIKE_<kind>_00..12), so the motion - and the hit path the host reads from it - has no corner at a key. Row 0 is the
# cocked pose the wind-up draws into (COCKED_*); the last row is the follow-through the clip holds. The key times only
# shape the path (CHAIN_S): retime_strikes places the baked frames along it in clip time.
CHAIN_S = 0.30               # the chains' key time column (the path's shape, not the clip's timing)
STRIKE_SWOOP_S = 0.20        # the swoop in the clip = the one-handed light release (melee_weapon_classes.json activeSeconds):
                             # the host sweeps this blade by clip time, so the damage volumes ride on the visible blade
STRIKE_FPS = 60              # strikes are baked at 60 fps
STRIKE_STEPS = 12            # STRIKE_SWOOP_S x STRIKE_FPS
CHAINS = {
    # Forehand (Mark's "left attack": cocked back on the right, cuts right -> left). Cocked: chest wound right, shoulder
    # pulled back, elbow out to the right at shoulder height, forearm up, palm forward, the blade wound behind the head.
    # The arm opens out WIDE to the right and stays long: the elbow never tucks in front of the ribs and the hand travels
    # at arm's length round the front (Mark 2026-11-28: "the players elbow dips too far inward and the attack crosses
    # their body" - the old follow-through folded the forearm across the stomach). Palm-up through the front with the
    # blade behind the hand (Mark 2026-11-30, the axe: "the axe head is facing the wrong way" - rolling the forearm over
    # from 0.17 s turned an axe's edge 60-70 deg off its travel at contact), and
    # the cut finishes with the arm out to the front-left, sinking, the blade away to the left. The cut is the backhand's
    # MIRROR: high at the cocked side, sinking steadily through the front, never climbing (Mark 2026-11-30: "its not flat,
    # theres like a bump in the middle ... i want the same thing for the right attack as we have for the left, just no
    # bump"). Measured on the real pawn (`swing_path_watch`): the host tilts the sweep by the cursor-aligned swing pitch,
    # ~-10 deg standing still in third person, about the shoulder pivot - which lifts whatever is in front and lowers the
    # sides, so a level cut (60-62 u) was swept as an arch 55 -> 68 -> 32, while the backhand's own downward slope comes out
    # straight. And the HAND carries the cut, as it does in the backhand (Mark 2026-11-30: "how is the left side so perfect
    # but right is horrible? is it the bones"): opening the right arm away from the body the hand travels the whole
    # backhand (45 % of the tip's path, at one height); closing it across the chest it ran out of reach halfway, parked in
    # front of the left chest and sank 24 u while the wrist alone rolled the blade through the second half (170 deg of
    # blade-to-arm turn against the backhand's 70) - the sweep folded like a fan about a point. Now the chest turns 46 deg
    # into the cut (it was 18), so the hand keeps travelling to the left side at ~50 u and the blade stays with the arm.
    # Rows 2-6 were fitted to the mirrored backhand's fist path and blade direction, matched by tip azimuth (coordinate
    # descent; torso columns set by hand to rise steadily; cost = fist + 48 u tip distance to the mirror, no climb at
    # 0 / -10 / -15 deg of pitch, no joint reversing between keys, edge lead >= 0.6, pose limits): fist within 7.7 u rms
    # of the mirror (the right arm cannot reach the last 8 u to the left), tip within 4.8 u, tip height 72 -> 45 u.
    # No roll in the finish (Mark 2026-11-30: "the player rotates their wrist in the final portion, instead of just doing
    # a sideways chop kinda with their wrist pointing the air at the end"): the forearm roll (-67, palm up) and the
    # humeral rotation (with a straight arm it reads as the same roll) hold from 0.17 s to the end, the wrist only
    # uncocks, and the arm lifts a little (76 -> 80) so the blade ends level-ish: edge lead 0.83-0.96 from the right side to
    # the last frame, fist 58 -> 50 u, 48 u tip 72 -> 43 u.
    "R": [
        (0.00, -24, -2, -14, 8, 93, -17, 21, 96, -55, 86),
        (0.06, -18, 0, -8, 6, 90, 0, 38, 92, -62, 84),
        (0.12, 24, 6, 12, 4, 60, 26, 38, 71, -58, 83),
        (0.17, 40, 8, 20, 2, 65, 94, 15, 39, -67, 90),
        (0.21, 44, 10, 20, 1, 75, 117, 12, 29, -67, 90),
        (0.25, 46, 12, 16, 0, 76, 117, 10, 29, -67, 88),
        (0.30, 46, 14, 12, 0, 80, 135, 10, 4, -67, 36),
    ],
    # Backhand (Mark's "right attack": cocked across the body on the left, cuts left -> right). A natural hold and a
    # simple chain (Mark 2026-11-28: "the wrist is involved a bit too much and theyre not holding the weapon in a natural
    # pose ... should basically just use its shoulder and close their elbow a bit before extending both"). Cocked: chest
    # turned left, upper arm across the chest, elbow bent ~75 deg, the fist at the left shoulder with the item grip
    # (blade ~70 deg off the forearm, no roll), the blade resting up and back over the shoulder. Then the shoulder swings
    # the arm out to the right while the elbow straightens; the wrist only eases from 72 to 50 deg late in the stroke.
    "L": [
        (0.00, 18, 2, 12, 2, 77, 123, -69, 76, -4, 72),
        (0.05, 14, 3, 10, 2, 81, 110, -72, 72, -2, 72),
        (0.11, 6, 4, 6, 1, 85, 96, -76, 56, 1, 69),
        (0.17, -4, 5, 2, 0, 88, 70, -55, 18, 29, 64),
        (0.225, -12, 5, -4, 0, 84, 40, -45, 10, 43, 56),
        (0.30, -18, 6, -10, 0, 77, 5, -40, 8, 35, 50),
    ],
    # Overhead: one near-full turn of the blade about the chest (Mark 2026-11-28: "a full 360 degrees from start to
    # finish, the sword should spend the majority of the time on the right side ... middle/right/middle then left/middle",
    # and his "overhead path" disc in testscene1: 0.8 m across, centred on the chest, in the forward-up plane with its
    # top tilted 16 deg to the right). Cocked like an axe chop, not a back scratch ("cocking the weapon back too far for
    # anatomy sake"): elbow forward-right at face height, the fist beside the right ear, the blade down behind the
    # shoulder. The elbow lifts, the arm extends over the top on the right, straightens forward through contact, swings
    # down past the right hip while the arm rolls in (shoulder + forearm), the blade passing low outside the left leg, and
    # ends at the left hip pointing back, as if sheathing.
    "O": [
        (0.00, -10, -4, -2, 10, 111, 71, 5, 112, -17, 98),
        (0.04, -8, -2, 0, 12, 125, 69, -1, 92, -18, 88),
        (0.08, -5, 2, 4, 14, 140, 67, -8, 51, -24, 56),
        (0.12, -1, 7, 8, 12, 139, 69, -20, 22, -30, 42),
        (0.155, 3, 12, 10, 8, 125, 76, -28, 13, -30, 42),
        (0.19, 8, 18, 12, 3, 84, 82, -35, 10, -38, 40),
        (0.235, 12, 20, 13, -2, 43, 78, -50, 10, 60, 40),
        (0.30, 14, 20, 13, -4, 38, 111, -70, 14, 81, 78),
    ],
}


def pchip_slopes(xs, ys):
    """Fritsch-Carlson slopes for a monotone cubic through (xs, ys): no overshoot between keys, zero slope at both ends
    (the strike starts from the held cocked pose and ends in the held follow-through)."""
    n = len(xs)
    d = [(ys[i + 1] - ys[i]) / (xs[i + 1] - xs[i]) for i in range(n - 1)]
    m = [0.0] * n
    for i in range(1, n - 1):
        if d[i - 1] * d[i] > 0.0:
            w1 = 2.0 * (xs[i + 1] - xs[i]) + (xs[i] - xs[i - 1])
            w2 = (xs[i + 1] - xs[i]) + 2.0 * (xs[i] - xs[i - 1])
            m[i] = (w1 + w2) / (w1 / d[i - 1] + w2 / d[i])
    return m


def chain_values(kind, t):
    """The chain's ten joint values at swoop time t (seconds), each a monotone cubic through its key column."""
    rows = CHAINS[kind]
    xs = [r[0] for r in rows]
    t = min(max(t, xs[0]), xs[-1])
    i = max(j for j in range(len(xs) - 1) if xs[j] <= t)
    h = xs[i + 1] - xs[i]
    u = (t - xs[i]) / h
    h00, h10 = 2 * u ** 3 - 3 * u ** 2 + 1, u ** 3 - 2 * u ** 2 + u
    h01, h11 = -2 * u ** 3 + 3 * u ** 2, u ** 3 - u ** 2
    out = []
    for c in range(1, 11):
        ys = [r[c] for r in rows]
        m = pchip_slopes(xs, ys)
        out.append(h00 * ys[i] + h10 * h * m[i] + h01 * ys[i + 1] + h11 * h * m[i + 1])
    return out


def chain_ops(kind, t):
    twist, lean, sh_fwd, sh_up, elev, azim, humeral, flex, pron, cock = chain_values(kind, t)
    return [["twist", twist], ["lean", lean], ["shoulder", sh_fwd, sh_up],
            ["arm", [elev, azim], humeral, flex, pron, cock], LEFT_BALANCE]


def strike_frame(kind, i):
    return f"STRIKE_{kind}_{i:02d}"


COCKED_R, COCKED_L, COCKED_OVER = chain_ops("R", 0.0), chain_ops("L", 0.0), chain_ops("O", 0.0)
CHOP_SETTLE = [
    ["twist", 0], ["lean", 8],
    ["shoulder", 0, 0],
    ["grip", [-0.25, -0.42, 1.18], [-0.12, 0.30, 0.95], [-0.5, 0.1, -1.0]],
    LEFT_GUARD,
]

# Guards (Mark 2026-11-14: "new animations for blocking left blocking right and kinda blend between them as we hold our
# block position"): one pose per guard direction, the graph cross-fades between them (sword_guard_dir selector).
BLOCK_UP = [  # overhead guard: blade held level ABOVE the head, at the height of the side guards' tips (Mark 2026-11-18:
    # "needs to be above the player more ... right now its too low and makes a kinda H when you swap from left right to
    # overhead" - it was level at 1.56 m, in front of the face; the side blades stand from 1.24 m to ~2.05 m)
    ["twist", 4], ["lean", 2],
    ["grip", [-0.36, -0.22, 1.86], [1.0, -0.10, 0.12], [-1.0, 0.2, -0.5]],
    LEFT_GUARD,
]
BLOCK_L = [  # left guard: fist in front of the left chest, blade standing up on the left side, edge out
    ["twist", 14], ["lean", 2],
    ["grip", [0.20, -0.40, 1.24], [0.28, -0.12, 0.95], [-0.5, 0.1, -0.9]],
    ["left", [0.30, 0.02, 0.98], [0.60, 0.30, 0.90]],
]
BLOCK_R = [  # right guard: fist out in front of the right chest, blade standing up on the right side, edge out
    ["twist", -10], ["lean", 2],
    ["grip", [-0.40, -0.36, 1.24], [-0.28, -0.12, 0.95], [-0.9, 0.2, -0.5]],
    LEFT_GUARD,
]

U_PER_M = 39.37              # human model units per Blender metre
SWORD_TIP_M = 40.0 / U_PER_M  # sword_reforged.vmdl is 40 u butt -> tip and its butt sits on hold_R (wind arc, reports)


def blade_tip(rig):
    hold_m = rig.matrix_world @ rig.pose.bones["hold_R"].matrix
    return hold_m.translation + (hold_m.to_3x3().normalized() @ Vector((0, 0, 1))).normalized() * SWORD_TIP_M


# Strike timing (Mark 2026-11-05, Last Oasis reference): fast cut, then a deep follow-through that HOLDS before the
# sword settles back to rest. A follow-up click cuts the hold short (b_sword_interrupt) and draws the next wind-up
# straight from the follow-through, so a chain of swings flows R -> L -> R like the reference.
# The swoop takes exactly the release (Mark 2026-11-30: "its really easy to tell how broken it is when you turn damage
# volumes on" - the 0.30 s swoop of 2026-11-16 "slower strike phase" left the blade up to 0.14 s / 2.3 m behind the
# host's damage sweep).
FOLLOW_HOLD, SETTLE_AT, STRIKE_END = 0.47, 0.56, 0.64   # PlayerAnimation.MeleeStrikeClipSeconds (unchanged)
# Sword_Cocked_* draws: waist -> wind -> cocked. Their playhead follows the windup's progress (graph sword_wind, set
# by PlayerAnimation every frame), so the length only shapes the motion: the sword rises out of the waist carry through
# the whole windup and reaches the cocked frame as the strike fires (Mark 2026-11-16: "the windup should be moving
# through the whole thing"; 2026-11-17: the weapon only leaves the waist when an attack starts). A click out of a strike's
# follow-through or out of the guard starts the playhead on the WIND frame (PlayerAnimation "Wind-up start out of a
# strike / guard" = WIND_AT_S / WIND_END_S), so a chain never dips back to the waist.
WIND_AT_S = 0.30
WIND_END_S = 0.60


def wind_up(wind, cocked):
    return [(0.0, "REST_WAIST"), (WIND_AT_S, wind, "smooth"), (WIND_END_S, cocked, "out")]


# Each strike's last swoop frame: the follow-through held until the settle, and where b_sword_interrupt cuts from.
STRIKE_ENDS = {kind: strike_frame(kind, STRIKE_STEPS) for kind in CHAINS}


def strike(kind, settle, settle_eases=("smooth", "smooth")):
    """The swoop - one baked chain pose per frame over STRIKE_SWOOP_S (the host reads this blade by clip time from
    STRIKE_BLADE_JSON) - then its last frame held as the follow-through, the settle and the on-guard stance
    (COMBAT_READY: a strike always leaves the pawn in the combat stance). `settle_eases` shape the
    two settle segments: smooth / smooth stops dead on the settle pose; in / out passes through it (Mark 2026-11-30
    "weird bumps": the overhead's return went 46 -> 12 -> 46 m/s, now one bell)."""
    keys = [(i / STRIKE_STEPS * STRIKE_SWOOP_S, strike_frame(kind, i), "linear") for i in range(STRIKE_STEPS + 1)]
    return keys + [(FOLLOW_HOLD, STRIKE_ENDS[kind], "linear"), (SETTLE_AT, settle, settle_eases[0]),
                   (STRIKE_END, "COMBAT_READY", settle_eases[1])]


# ------------------------------------------------------------------------------------------ the stab
# The stab (Mark 2026-12-02: "add a downward attack pattern to the arrow system with left/right/up. The sword and clubs
# should just be a stab attack, the player should like lean forward while they do it"). The cursor's down side was removed
# the same day ("It will only be left right up forever"); the clip stays as the Wrist Blade's jab. Drawn back to a hip chamber (fist beside the right hip, elbow behind the body, point at the target), then a
# straight thrust at chest height with the trunk thrown forward into it - the lean is the Body pose only, the pawn never
# steps (T-043). A blade level along a straight arm breaks the forearm-twist limit, so the thrust keeps the blade a little
# up and the elbow a little bent (KNOWLEDGE [player], the 2026-11-25 lunge search). Key poses, not a joint chain: the host
# reads the clip's own blade (strike_blade_rows_from_clip).
WIND_STAB = [  # the draw, halfway: fist coming back past the belly, the point swinging round to the front
    ["twist", -12], ["lean", 2],
    ["shoulder", 0, 0],
    ["grip", [-0.24, -0.20, 1.12], [0.0, -0.80, 0.60], [-0.3, 1.0, -0.6]],
    LEFT_GUARD,
]
COCKED_STAB = [  # the chamber - the telegraph: fist pulled back beside the right hip, elbow behind, point level at the
    # target, the body turned away a little and settled back, the free hand out in front for balance
    ["twist", -20], ["lean", -2],
    ["shoulder", -6, 0],
    ["grip", [-0.26, -0.04, 1.02], [0.04, -0.98, 0.15], [-0.5, 0.6, -1.0], 30],
    ["left", [0.10, -0.46, 1.30], [0.55, -0.10, 0.90]],
]
STAB_END = [  # full extension: the trunk leaning well forward into it, arm long at chest height, the point driven home
    ["twist", 14], ["lean", 30],
    ["shoulder", 10, 0],
    ["grip", [-0.12, -0.78, 1.16], [0.03, -0.94, 0.33], [-0.6, 0.3, -1.0]],
    ["left", [0.26, -0.10, 1.00], [0.70, 0.30, 0.90]],
]
STAB_SETTLE = [  # drawing back out of the lunge before the on-guard stance
    ["twist", 4], ["lean", 12],
    ["shoulder", 0, 0],
    ["grip", [-0.18, -0.40, 1.12], [-0.06, -0.80, 0.60], [-0.4, 0.1, -1.0]],
    LEFT_GUARD,
]
STAB_HIT_S = 0.13            # the thrust reaches full extension this long into the release (contact well inside the swoop)


# Strike timing (0.64 s, PlayerAnimation.MeleeStrikeClipSeconds). Every strike: cocked -> the swoop over STRIKE_SWOOP_S
# 0.20 (the clip starts when the host's damage window opens and the swoop ends with the one-handed release), its last frame
# held to 0.47, settle 0.56, on guard (COMBAT_READY) 0.64. A follow-up click or the guard cuts the hold short in the graph (b_sword_interrupt), so the next
# wind-up draws from the follow-through.
CLIPS = {
    "Sword_Rest": ("human@sword_rest.fbx", [(0.0, "REST_WAIST")]),
    "Sword_Combat_Ready": ("human@sword_combat_ready.fbx", [(0.0, "COMBAT_READY")]),
    "Sword_Swap_Mid": ("human@sword_swap_mid.fbx", [(0.0, "SWAP_MID")]),
    "Sword_Block_L": ("human@sword_block_l.fbx", [(0.0, "BLOCK_L")]),
    "Sword_Block_R": ("human@sword_block_r.fbx", [(0.0, "BLOCK_R")]),
    "Sword_Block_Up": ("human@sword_block_up.fbx", [(0.0, "BLOCK_UP")]),
    "Sword_Cocked_R": ("human@sword_cocked_r.fbx", wind_up("WIND_R", "COCKED_R"), STRIKE_FPS),
    "Sword_Cocked_L": ("human@sword_cocked_l.fbx", wind_up("WIND_L", "COCKED_L"), STRIKE_FPS),
    "Sword_Cocked_Over": ("human@sword_cocked_over.fbx", wind_up("WIND_OVER", "COCKED_OVER"), STRIKE_FPS),
    "Sword_Attack_R": ("human@sword_attack_r.fbx", strike("R", "SWING_R_SETTLE", ("in", "out")), STRIKE_FPS),
    "Sword_Attack_L": ("human@sword_attack_l.fbx", strike("L", "SWING_L_SETTLE"), STRIKE_FPS),
    "Sword_Attack_Over": ("human@sword_attack_over.fbx", strike("O", "CHOP_SETTLE", ("in", "out")), STRIKE_FPS),
    "Sword_Cocked_Stab": ("human@sword_cocked_stab.fbx", wind_up("WIND_STAB", "COCKED_STAB"), STRIKE_FPS),
    "Sword_Attack_Stab": ("human@sword_attack_stab.fbx",
                          [(0.0, "COCKED_STAB"), (STAB_HIT_S, "STAB_END", "out"), (FOLLOW_HOLD, "STAB_END", "linear"),
                           (SETTLE_AT, "STAB_SETTLE", "smooth"), (STRIKE_END, "COMBAT_READY", "smooth")], STRIKE_FPS),
    "Wingsuit_Glide": ("human@wingsuit_glide.fbx",
                       [(0.0, "WINGSUIT_A"), (0.8, "WINGSUIT_B", "smooth"), (1.6, "WINGSUIT_A", "smooth")]),
}
POSES = {k: v for k, v in dict(globals()).items()
         if k.isupper() and isinstance(v, list) and v and isinstance(v[0], list) and isinstance(v[0][0], str)}
POSES.update({strike_frame(kind, i): chain_ops(kind, i / STRIKE_STEPS * CHAIN_S)
              for kind in CHAINS for i in range(STRIKE_STEPS + 1)})

# Strike retiming (Mark 2026-11-30: "smooth out the right ... and the overhead attack, theres like weird bumps in it").
# The monotone cubic gives each joint a zero slope wherever its column turns, so the tip slowed at nearly every key
# (forehand 36 -> 32 -> 36 -> 31 -> 40 m/s; the overhead stalled 35 -> 16 m/s over the top and 60 -> 15 at the bottom).
# The chain's key column stays the path's SHAPE; each baked frame is then placed along that path so the tip's travel
# follows ONE bell over the swoop (a beta curve: no hitch at a key, starting and ending at rest so the cocked pose and
# the follow-through hold meet the swoop without a jump). The bell is fitted so every strike's tip crosses in front of
# the chest (the forward axis at chest height) FRONT_AT_S into the swoop - where the host's old constant-speed sweep put
# the contact, so the chamber / parry timing (PlayerCombat.ChamberContactLeadSeconds) and the combat tests keep theirs.
STRIKE_RETIME = ("R", "L", "O")
RETIME_SAMPLES = 360                 # path samples per strike for the arc length
RETIME_START_SHAPE = 2.0             # beta a: the tip leaves the cocked pose with a finite acceleration
RETIME_MIN_END_SHAPE = 1.6           # beta b floor: the tip still comes to rest in the follow-through
FRONT_AT_S = 0.115                   # the tip crosses in front of the chest this long into the swoop
FRONT_CHEST_Y = 60.0                 # pawn units up from the feet: the chest line the front crossing is measured on
STRIKE_PARAM = {}                    # kind -> chain time of each baked frame (filled by retime_strikes)


def strike_tip(rig, blade_u):
    hm = rig.matrix_world @ rig.pose.bones["hold_R"].matrix
    return hm.translation + (hm.to_3x3().normalized() @ Vector((0, 0, 1))).normalized() * (blade_u / U_PER_M)


def pawn_blade(rig):
    """hold_R in pawn units (x forward, y up from the feet, z right) and the blade's unit direction (hold_R +Z)."""
    hm = rig.matrix_world @ rig.pose.bones["hold_R"].matrix
    g = hm.translation
    d = (hm.to_3x3().normalized() @ Vector((0, 0, 1))).normalized()
    return Vector((-g.y * U_PER_M, g.z * U_PER_M, -g.x * U_PER_M)), Vector((-d.y, d.z, -d.x))


def beta_cdf(a, b, n=4000):
    xs = [(k + 0.5) / n for k in range(n)]
    dens = [x ** (a - 1.0) * (1.0 - x) ** (b - 1.0) for x in xs]
    cum = [0.0]
    for d in dens:
        cum.append(cum[-1] + d)
    total = cum[-1]
    return lambda u: cum[min(n, max(0, int(round(u * n))))] / total


def strike_chain_time(kind, clip_t):
    """Chain time (CHAIN_S domain) the strike clip shows at clip_t seconds into its swoop (the baked frames interpolated)."""
    params = STRIKE_PARAM.get(kind)
    f = min(max(clip_t / STRIKE_SWOOP_S, 0.0), 1.0) * STRIKE_STEPS
    if params is None:
        return f / STRIKE_STEPS * CHAIN_S
    i = min(int(f), STRIKE_STEPS - 1)
    return params[i] + (f - i) * (params[i + 1] - params[i])


def retime_strikes(ctx):
    """Arc-length retime of the STRIKE_RETIME chains; rewrites their STRIKE_<kind>_NN poses in POSES."""
    rig, base, grip, base_head = ctx
    for kind in STRIKE_RETIME:
        ss = [k / RETIME_SAMPLES * CHAIN_S for k in range(RETIME_SAMPLES + 1)]
        tips = []
        for s in ss:
            LAST_GRIP.clear()
            apply_pose(rig, base, grip, base_head, chain_ops(kind, s))
            fist, d = pawn_blade(rig)
            tips.append(fist + d * HIT_REF_BLADE_U)
        cum = [0.0]
        for p, q in zip(tips, tips[1:]):
            cum.append(cum[-1] + (q - p).length)
        total = cum[-1]
        front_k = min((k for k, t in enumerate(tips) if t.x > 0.0),
                      key=lambda k: math.hypot(tips[k].z, tips[k].y - FRONT_CHEST_Y))
        front = cum[front_k] / total
        u_front = FRONT_AT_S / STRIKE_SWOOP_S
        a = RETIME_START_SHAPE
        lo, hi = RETIME_MIN_END_SHAPE, 30.0        # larger b = the travel front-loaded
        for _ in range(50):
            b = 0.5 * (lo + hi)
            if beta_cdf(a, b)(u_front) < front:
                lo = b
            else:
                hi = b
        b = max(RETIME_MIN_END_SHAPE, 0.5 * (lo + hi))
        cdf = beta_cdf(a, b)
        params = []
        j = 0
        for i in range(STRIKE_STEPS + 1):
            want = total * cdf(i / STRIKE_STEPS)
            while j < RETIME_SAMPLES - 1 and cum[j + 1] < want:
                j += 1
            u = 0.0 if cum[j + 1] <= cum[j] else min(1.0, max(0.0, (want - cum[j]) / (cum[j + 1] - cum[j])))
            params.append(ss[j] + u * (ss[j + 1] - ss[j]))
        params[0], params[-1] = 0.0, CHAIN_S
        STRIKE_PARAM[kind] = params
        for i, s in enumerate(params):
            POSES[strike_frame(kind, i)] = chain_ops(kind, s)
        if VERBOSE:
            print(f"retime {kind}: beta({a:.2f}, {b:.2f}), front at {front:.2f} of {total:.0f} u "
                  f"(reached at {cdf(u_front):.2f} by {FRONT_AT_S:.3f} s)")

# Blends the engine graph performs between static poses (selector cross-fades): every one is checked
# frame by frame like a clip. The rest carry is one pose (no stance swaps); a held heavy morphed across the face goes
# through SWAP_MID, never COCKED_R / COCKED_OVER <-> COCKED_L direct.
GUARDS = ("BLOCK_L", "BLOCK_R", "BLOCK_UP")
COCKS = ("COCKED_R", "COCKED_L", "COCKED_OVER", "COCKED_STAB")
WINDS = ("WIND_R", "WIND_L", "WIND_OVER", "WIND_STAB")
GRAPH_BLENDS = [
    # heavy morph between the cocked poses: right <-> overhead direct, anything <-> left through SWAP_MID; the stab's
    # hip chamber morphs straight to and from the right / overhead and through SWAP_MID to the left
    ("COCKED_R", "COCKED_OVER"), ("COCKED_R", "SWAP_MID"), ("COCKED_OVER", "SWAP_MID"), ("SWAP_MID", "COCKED_L"),
    ("COCKED_STAB", "COCKED_R"), ("COCKED_STAB", "COCKED_OVER"), ("COCKED_STAB", "SWAP_MID"),
    # a click out of a strike: the pose under the strike (its cocked pose until the settle, then the waist) into the
    # wind frame; the underlay dropping to the waist at the settle
] + [(c, w) for c in (*COCKS, "REST_WAIST") for w in WINDS] \
  + [(c, "REST_WAIST") for c in COCKS] + [
    # guard up / down from the rest or a held cocked pose (right click on a held light), and a click straight out of the
    # guard (its draw starts on the WIND frame)
] + [(a, g) for g in GUARDS for a in ("REST_WAIST", "SWAP_MID", *COCKS)] \
  + [(g, w) for g in GUARDS for w in WINDS] \
  + [("BLOCK_L", "BLOCK_UP"), ("BLOCK_UP", "BLOCK_R"), ("BLOCK_L", "BLOCK_R")] \
  + [("COMBAT_READY", b) for b in ("REST_WAIST", *WINDS, *GUARDS, *COCKS)]
# ^ the guard moved while it is held; then the on-guard stance: relaxing to the waist after CombatStanceSeconds, a click
# out of it (the draw starts on the WIND frame), the guard raised from it, and the pose under a strike dropping to it.
# b_sword_interrupt cuts a strike at the end of its damage window into the next cocked pose or the guard
# (STRIKE_ENDS, the follow-throughs; graph_blends adds them).
INTERRUPT_FROM = ["STAB_END"]
INTERRUPT_TO = [*WINDS, *GUARDS]


def graph_blends():
    """GRAPH_BLENDS plus the b_sword_interrupt cuts out of every strike's last damage frame."""
    ends = INTERRUPT_FROM + list(STRIKE_ENDS.values())
    return GRAPH_BLENDS + [(a, b) for a in ends for b in INTERRUPT_TO]

TUNE_PATH = os.path.join(os.path.dirname(os.path.abspath(__file__)), "sword_pose_tuning.json")


def load_tuning():
    if os.path.exists(TUNE_PATH):
        with open(TUNE_PATH, encoding="utf-8") as f:
            return json.load(f)
    return {}


TUNING = load_tuning()


def rotate_dir(v, ax_deg, az_deg):
    """Tilt a direction by two small angles: about world X (forward/back) and world Z (around the body)."""
    q = Quaternion(Vector((1, 0, 0)), math.radians(ax_deg)) @ Quaternion(Vector((0, 0, 1)), math.radians(az_deg))
    return list(q @ Vector(v).normalized())


def tuned_ops(name, override=None):
    """The pose's ops with its tuning (fist offset metres, blade tilt degrees) applied to the grip op."""
    t = override if override is not None else TUNING.get(name)
    ops = []
    for op in POSES[name]:
        if op[0] == "grip" and t:
            d = t.get("fist", [0, 0, 0])
            fist = [op[1][i] + d[i] for i in range(3)]
            blade = rotate_dir(op[2], *t.get("blade", [0, 0]))
            ops.append(["grip", fist, blade, op[3], *op[4:]])
        else:
            ops.append(op)
    return ops



# ------------------------------------------------------------------------------------------ anatomy checks
# Thresholds (metres / degrees). The same numbers are mirrored in the engine anim_test.
LIMITS = {
    "blade_head": 0.04,      # blade (guard..tip) clear of the head sphere
    "blade_neck": 0.03,
    "blade_torso": 0.02,     # blade clear of the torso capsule (resting ON the shoulder is outside it)
    "blade_pelvis": 0.02,
    "arm_torso": 0.0,        # right forearm / upper arm / left hand not inside the body
    "elbow_min": 35.0,       # interior elbow angle: never folded tighter than this ...
    "elbow_max": 178.0,      # ... nor bent backwards
    "reach_cm": 1.5,         # grip solver: fist actually reaches the asked point
    "pronation": 95.0,       # forearm twist beyond the item pose
    "wrist": 50.0,           # wrist flex / deviation
    "roll": 95.0,            # upper-arm roll
}
TORSO_R, HEAD_R, NECK_R, PELVIS_R, ARM_R, HAND_R = 0.12, 0.11, 0.06, 0.15, 0.035, 0.04


def seg_seg(p1, q1, p2, q2):
    d1, d2, r = q1 - p1, q2 - p2, p1 - p2
    a, e, f = d1.dot(d1), d2.dot(d2), d2.dot(r)
    if a <= 1e-9 and e <= 1e-9:
        return (p1 - p2).length
    if a <= 1e-9:
        s_, t_ = 0.0, max(0.0, min(1.0, f / e))
    else:
        c = d1.dot(r)
        if e <= 1e-9:
            t_, s_ = 0.0, max(0.0, min(1.0, -c / a))
        else:
            b = d1.dot(d2)
            den = a * e - b * b
            s_ = max(0.0, min(1.0, (b * f - c * e) / den)) if den > 1e-9 else 0.0
            t_ = (b * s_ + f) / e
            if t_ < 0.0:
                t_, s_ = 0.0, max(0.0, min(1.0, -c / a))
            elif t_ > 1.0:
                t_, s_ = 1.0, max(0.0, min(1.0, (b - c) / a))
    return ((p1 + d1 * s_) - (p2 + d2 * t_)).length


def body_proxies(rig):
    W = lambda n: bone_world(rig, n)
    neck, head = W("neck_0"), W("head")
    up = (head - neck).normalized()
    hold_m = rig.matrix_world @ rig.pose.bones["hold_R"].matrix
    blade_dir = (hold_m.to_3x3().normalized() @ Vector((0, 0, 1))).normalized()
    g = hold_m.translation
    return {
        "head": head + up * 0.09, "neck": (neck, head),
        "torso": (W("spine_0"), neck - up * 0.06), "pelvis": W("pelvis"),
        "blade": (g + blade_dir * 0.07, g + blade_dir * 0.92),
        "armR": (W("arm_upper_R"), W("arm_lower_R"), W("hand_R")),
        "armL": (W("arm_upper_L"), W("arm_lower_L"), W("hand_L")),
    }


def elbow_angle(S, E, H):
    return math.degrees((S - E).angle(H - E))


def pose_metrics(rig, with_grip=True):
    b = body_proxies(rig)
    bl0, bl1 = b["blade"]
    t0, t1 = b["torso"]
    n0, n1 = b["neck"]
    S, E, H = b["armR"]
    SL, EL, HL = b["armL"]
    m = {
        "blade_head": seg_seg(bl0, bl1, b["head"], b["head"]) - HEAD_R,
        "blade_neck": seg_seg(bl0, bl1, n0, n1) - NECK_R,
        "blade_torso": seg_seg(bl0, bl1, t0, t1) - TORSO_R,
        "blade_pelvis": seg_seg(bl0, bl1, b["pelvis"], b["pelvis"]) - PELVIS_R,
        "arm_torso": min(seg_seg(E, H, t0, t1) - TORSO_R - ARM_R,
                         seg_seg(HL, HL, t0, t1) - TORSO_R - HAND_R,
                         seg_seg(HL, HL, b["pelvis"], b["pelvis"]) - PELVIS_R - HAND_R),
        "elbowR": elbow_angle(S, E, H),
        "elbowL": elbow_angle(SL, EL, HL),
    }
    if with_grip and LAST_GRIP:
        m.update(reach_cm=LAST_GRIP["reach_cm"], pronation=abs(LAST_GRIP["pronation"]),
                 wrist=LAST_GRIP["wrist"], roll=abs(LAST_GRIP["roll"]))
    return m


def violations(m, margin=0.0):
    """List of (name, amount) where the metric is outside its limit; amount in the limit's units. `margin` (0..1)
    tightens every limit (1 cm clearance, 3 degrees, 0.3 cm reach per unit) — the tuner aims inside the limits
    so the checked result passes with room to spare."""
    out = []
    for k in ("blade_head", "blade_neck", "blade_torso", "blade_pelvis", "arm_torso"):
        lim = LIMITS[k] + 0.01 * margin
        if m[k] < lim:
            out.append((k, lim - m[k]))
    for k in ("elbowR", "elbowL"):
        if m[k] < LIMITS["elbow_min"] + 3 * margin:
            out.append((k + "_fold", LIMITS["elbow_min"] + 3 * margin - m[k]))
        if m[k] > LIMITS["elbow_max"] - 3 * margin:
            out.append((k + "_hyper", m[k] - LIMITS["elbow_max"] + 3 * margin))
    for k, step in (("reach_cm", 0.3), ("pronation", 3.0), ("wrist", 3.0), ("roll", 3.0)):
        lim = LIMITS[k] - step * margin
        if k in m and m[k] > lim:
            out.append((k, m[k] - lim))
    return out


def penalty(m, margin=1.0):
    w = {"blade_head": 400, "blade_neck": 400, "blade_torso": 300, "blade_pelvis": 200, "arm_torso": 300,
         "elbowR_fold": 2, "elbowR_hyper": 2, "elbowL_fold": 2, "elbowL_hyper": 2,
         "reach_cm": 3, "pronation": 0.4, "wrist": 0.4, "roll": 0.3}
    return sum(w[k] * a for k, a in violations(m, margin))


def blend_poses(rig, basis_a, basis_b, t):
    """Engine-style cross-fade: per-bone local rotation slerp, location lerp."""
    for pb in rig.pose.bones:
        a, b = basis_a[pb.name], basis_b[pb.name]
        qa, qb = a.to_quaternion(), b.to_quaternion()
        m = qa.slerp(qb, t).to_matrix().to_4x4()
        m.translation = a.translation.lerp(b.translation, t)
        pb.matrix_basis = m
    bpy.context.view_layer.update()


def capture_basis(rig):
    return {pb.name: pb.matrix_basis.copy() for pb in rig.pose.bones}


def fmt(m):
    keys = ("blade_head", "blade_neck", "blade_torso", "arm_torso", "elbowR", "elbowL", "reach_cm", "pronation", "wrist", "roll")
    return " ".join(f"{k}={m[k]:.2f}" if isinstance(m.get(k), float) and k.startswith(("blade", "arm", "reach"))
                    else f"{k}={m[k]:.0f}" for k in keys if k in m)


def check_all(ctx, report_path=None):
    """Every static pose, every strike-clip frame and every graph blend must pass. Returns failure count."""
    rig, base, grip, base_head = ctx
    lines, failures = [], 0
    bases = {}
    for name in POSES:
        LAST_GRIP.clear()
        apply_pose(rig, base, grip, base_head, tuned_ops(name))
        m = pose_metrics(rig)
        bases[name] = capture_basis(rig)
        v = violations(m)
        failures += bool(v)
        lines.append(f"{'FAIL' if v else 'PASS'} pose {name}: {fmt(m)}" + (f"  !! {v}" if v else ""))
    blends = graph_blends()
    for a, b in transition_pairs():
        if (a, b) in blends:
            continue
        bad = []
        for i in range(1, 10):
            blend_poses(rig, bases[a], bases[b], i / 10)
            v = violations(pose_metrics(rig, with_grip=False))
            if v:
                bad.append((i / 10, v))
        if bad:
            lines.append(f"info key-pair {a}->{b}: {bad[:2]}")
    for a, b in blends:
        worst = None
        for i in range(11):
            blend_poses(rig, bases[a], bases[b], i / 10)
            v = violations(pose_metrics(rig, with_grip=False))
            if v and worst is None:
                worst = (i / 10, v)
        failures += worst is not None
        lines.append(f"{'FAIL' if worst else 'PASS'} blend {a}->{b}" + (f"  !! t={worst[0]} {worst[1]}" if worst else ""))
    for clip, entry in CLIPS.items():
        fbx, keys, fps = clip_keys(entry)
        if len(keys) < 2:
            continue
        build_clip(ctx, clip, keys, fps)
        bad = []
        for f in range(1, bpy.context.scene.frame_end + 1):
            bpy.context.scene.frame_set(f)
            v = violations(pose_metrics(rig, with_grip=False))
            if v:
                bad.append((f, v))
        rig.animation_data.action = None
        failures += bool(bad)
        lines.append(f"{'FAIL' if bad else 'PASS'} clip {clip}" + (f"  !! {bad[:3]}" if bad else ""))
    lines.append(f"RESULT {failures} failing items")
    text = "\n".join(lines)
    print(text)
    if report_path:
        with open(report_path, "w", encoding="utf-8") as f:
            f.write(text + "\n")
    return failures


def transition_pairs():
    """Every pose pair the character ever moves between: graph blends plus consecutive clip keys."""
    pairs = set(graph_blends())
    for entry in CLIPS.values():
        keys = clip_keys(entry)[1]
        for ka, kb in zip(keys, keys[1:]):
            pairs.add((ka[1], kb[1]))
    return sorted(pairs)


def tune_pose(ctx, name, bases, rounds=70, seed=1):
    """Search a small fist offset (<= 10 cm) and blade tilt (<= 20 deg) that clears every anatomy limit, in the
    pose itself AND along every transition into or out of it (sampled cross-fades against the neighbours' current
    poses), while staying as close as possible to the authored intent."""
    rig, base, grip, base_head = ctx
    rnd = random.Random(seed)
    partners = [b if a == name else a for a, b in transition_pairs() if name in (a, b) and a != b]

    def evaluate(t):
        LAST_GRIP.clear()
        apply_pose(rig, base, grip, base_head, tuned_ops(name, t))
        m = pose_metrics(rig)
        mine = capture_basis(rig)
        trans = 0.0
        for other in partners:
            for k in (0.1, 0.2, 0.3, 0.4, 0.5, 0.6, 0.7, 0.8, 0.9):
                blend_poses(rig, mine, bases[other], k)
                trans += penalty(pose_metrics(rig, with_grip=False))
        reg = sum(x * x for x in t["fist"]) / 0.05 ** 2 + sum(x * x for x in t["blade"]) / 12.0 ** 2
        return penalty(m) + trans + reg * 0.5, m

    best_t = TUNING.get(name, {"fist": [0.0, 0.0, 0.0], "blade": [0.0, 0.0]})
    best_s, best_m = evaluate(best_t)
    zero = {"fist": [0.0, 0.0, 0.0], "blade": [0.0, 0.0]}
    s0, m0 = evaluate(zero)
    if s0 < best_s:
        best_t, best_s, best_m = zero, s0, m0
    step_f, step_b = 0.04, 8.0
    for i in range(rounds):
        cand = {"fist": [max(-0.10, min(0.10, x + rnd.gauss(0, step_f))) for x in best_t["fist"]],
                "blade": [max(-20.0, min(20.0, x + rnd.gauss(0, step_b))) for x in best_t["blade"]]}
        sc, m = evaluate(cand)
        if sc < best_s:
            best_t, best_s, best_m = cand, sc, m
        if i % 20 == 19:
            step_f, step_b = step_f * 0.6, step_b * 0.6
    print(f"tuned {name}: score {best_s:.2f} fist {[round(x, 3) for x in best_t['fist']]} "
          f"blade {[round(x, 1) for x in best_t['blade']]}  {fmt(best_m)}  viol {violations(best_m)}")
    return best_t


def all_bases(ctx):
    rig, base, grip, base_head = ctx
    out = {}
    for name in POSES:
        apply_pose(rig, base, grip, base_head, tuned_ops(name))
        out[name] = capture_basis(rig)
    return out


def tune_all(ctx, names, passes=int(os.environ.get("SWORD_TUNE_PASSES", "2"))):
    """Coordinate passes: each pose is re-tuned against its neighbours' latest poses."""
    for p in range(passes):
        bases = all_bases(ctx)
        for name in names:
            if any(op[0] == "grip" for op in POSES[name]):
                TUNING[name] = tune_pose(ctx, name, bases, rounds=int(os.environ.get("SWORD_TUNE_ROUNDS", "70")), seed=1 + p)
                LAST_GRIP.clear()
                apply_pose(ctx[0], ctx[1], ctx[2], ctx[3], tuned_ops(name))
                bases[name] = capture_basis(ctx[0])
                with open(TUNE_PATH, "w", encoding="utf-8") as f:
                    json.dump(TUNING, f, indent=1, sort_keys=True)

# ------------------------------------------------------------------------------------------ preview
VIEWS = {
    "front": (Vector((0.0, -3.0, 1.45)), Vector((0.0, -0.1, 1.15))),
    "front_right": (Vector((-2.1, -2.2, 1.6)), Vector((0.0, -0.1, 1.15))),
    "front_left": (Vector((2.1, -2.2, 1.6)), Vector((0.0, -0.1, 1.15))),
    "right": (Vector((-3.0, 0.0, 1.45)), Vector((0.0, -0.1, 1.15))),
    "back": (Vector((0.0, 3.0, 1.6)), Vector((0.0, 0.0, 1.15))),
    "chase": (Vector((-0.45, 2.7, 2.0)), Vector((0.0, -0.4, 1.25))),
    "top": (Vector((0.0, -0.4, 4.3)), Vector((0.0, -0.4, 1.0))),
}


def add_sword(rig):
    """Stand-in blade on hold_R: 0.85 m blade along local +Z (engine tip axis), guard, grip through the fist.
    Bone space is centimetres (the armature object carries a 0.01 scale)."""
    for name, scale, local in (("sword_blade", (4.0, 0.8, 85.0), (0, 0, 50.0)),
                               ("sword_guard", (16.0, 2.5, 2.5), (0, 0, 7.0)),
                               ("sword_grip", (2.8, 2.8, 16.0), (0, 0, 0.0))):
        bpy.ops.mesh.primitive_cube_add(size=1.0)
        ob = bpy.context.active_object
        ob.name = name
        con = ob.constraints.new("CHILD_OF")
        con.target = rig
        con.subtarget = "hold_R"
        con.inverse_matrix = Matrix.Identity(4)
        ob.matrix_world = Matrix.Translation(Vector(local)) @ Matrix.Diagonal((*scale, 1.0))


def setup_render(out_path, view, res=(400, 500)):
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_WORKBENCH"
    scene.display.shading.light = "STUDIO"
    scene.display.shading.color_type = "SINGLE"
    scene.display.shading.single_color = (0.75, 0.7, 0.65)
    scene.display.shading.show_shadows = True
    scene.render.resolution_x, scene.render.resolution_y = res
    if scene.camera is None:
        cam = bpy.data.objects.new("cam", bpy.data.cameras.new("cam"))
        cam.data.lens = 45
        scene.collection.objects.link(cam)
        scene.camera = cam
    pos, look = VIEWS[view]
    scene.camera.location = pos
    scene.camera.rotation_euler = (look - pos).to_track_quat("-Z", "Y").to_euler()
    scene.render.filepath = out_path


def parse_flag(argv, flag, default):
    if flag in argv:
        i = argv.index(flag)
        value = argv[i + 1]
        del argv[i:i + 2]
        return value
    return default


def look_at_hold(rig, dist=0.38, yaw_deg=-60.0, up=0.10):
    scene = bpy.context.scene
    g = bone_world(rig, "hold_R")
    d = Vector((math.sin(math.radians(yaw_deg)), -math.cos(math.radians(yaw_deg)), 0.0))
    scene.camera.location = g + d * dist + Vector((0, 0, up))
    scene.camera.rotation_euler = (g - scene.camera.location).to_track_quat("-Z", "Y").to_euler()


def render_poses(out_dir, names, views):
    ctx = setup()
    rig, base, grip, base_head = ctx
    add_sword(rig)
    os.makedirs(out_dir, exist_ok=True)
    for name in names or list(POSES):
        if VERBOSE:
            print("pose", name)
        apply_pose(rig, base, grip, base_head, tuned_ops(name))
        for view in views:
            if view.startswith("hand"):
                setup_render(os.path.join(out_dir, f"{name}__{view}.png"), "front")
                look_at_hold(rig, yaw_deg=float(view[4:] or -60))
            else:
                setup_render(os.path.join(out_dir, f"{name}__{view}.png"), view)
            bpy.ops.render.render(write_still=True)


def sheet_clip(out_dir, clip, views, step):
    ctx = setup()
    add_sword(ctx[0])
    fbx, keys, fps = clip_keys(CLIPS[clip])
    build_clip(ctx, clip, keys, fps)
    os.makedirs(out_dir, exist_ok=True)
    for f in range(1, bpy.context.scene.frame_end + 1, step):
        bpy.context.scene.frame_set(f)
        for view in views:
            setup_render(os.path.join(out_dir, f"{clip}__f{f:02d}__{view}.png"), view, res=(320, 400))
            bpy.ops.render.render(write_still=True)


def export_clips(names):
    ctx = setup()
    for name in names:
        fbx, keys, fps = clip_keys(CLIPS[name])
        build_clip(ctx, name, keys, fps)
        export_clip(ctx[0], fbx)
    if any(n in WIND_ARC_CLIPS.values() for n in names):
        write_wind_arc(ctx)
    if any(n in STRIKE_BLADE_CLIPS.values() for n in names):
        write_strike_blade(ctx)


# The wind-up clips' tip path, frame by frame, as a share of its length: PlayerAnimation (SwordWindArc.cs) drives the
# sword_wind playhead by distance, not clip time, so the tip moves at the speed the draw curve asks for whatever the
# key spacing (the waist -> wind half carries ~78 % of a lateral draw). Re-written whenever a wind-up clip is exported.
WIND_ARC_CLIPS = {"R": "Sword_Cocked_R", "L": "Sword_Cocked_L", "Over": "Sword_Cocked_Over", "Stab": "Sword_Cocked_Stab"}
WIND_ARC_JSON = ROOT + "/Assets/data/sword_wind_arc.json"


def write_wind_arc(ctx):
    rig = ctx[0]
    out = {"_note": "Generated by Blender/scripts/create_sword_anims.py (-- windarc, or export of a Sword_Cocked_* clip). "
                    "Per wind-up clip: the sword tip's distance travelled at each clip frame as a share of the whole "
                    "draw (frame 0 .. last, evenly spaced in clip share). Do not edit by hand.",
           "lengthMeters": {}, "clips": {}}
    for side, name in WIND_ARC_CLIPS.items():
        fbx, keys, fps = clip_keys(CLIPS[name])
        build_clip(ctx, name, keys, fps)
        tips = []
        for f in range(bpy.context.scene.frame_start, bpy.context.scene.frame_end + 1):
            bpy.context.scene.frame_set(f)
            bpy.context.view_layer.update()
            tips.append(blade_tip(rig).copy())
        cum = [0.0]
        for a, b in zip(tips, tips[1:]):
            cum.append(cum[-1] + (b - a).length)
        total = max(cum[-1], 1e-6)
        out["lengthMeters"][side] = round(total, 3)
        out["clips"][side] = [round(c / total, 4) for c in cum]
    with open(WIND_ARC_JSON, "w") as fh:
        json.dump(out, fh, indent=1)
    print("wrote", WIND_ARC_JSON, out["lengthMeters"])


# The strikes' hit path: the host (Code/Player/SwordStrikeBlade.cs, MeleeAttackPath) sweeps the blade the clip draws, read
# from this table (Mark 2026-11-27: the overhead "should follow the swords path of attack more closely"). Per row the fist
# (hold_R) in pawn units - x forward, y up from the feet, z right - and the blade's unit direction (hold_R +Z); the host
# puts the tip one held-weapon length along it. Rows are evenly spaced in CLIP TIME from `fromSeconds` to
# `swoopSeconds` (Mark 2026-11-30: with damage volumes on, the old rows - evenly spaced in tip travel and swept from the
# moment the release opened - ran up to 2.3 m ahead of the blade): the host reads the row for its time into the release,
# so the damage volume rides on the visible blade. A side cut's rows start where the blade comes out from behind the
# shoulder line (tip azimuth 135 deg, the edge of the guard: Mark 2026-11-25 "begin ... at the same point of the edge of
# the guard area ... 270 degrees from start to finish"): the unwinding out of the cock, the blade still wrapped behind
# the head, deals no damage and leaves the blind spot behind the attacker. Re-written whenever a strike clip is exported.
STRIKE_BLADE_CLIPS = {"Right": "Sword_Attack_R", "Left": "Sword_Attack_L", "Forward": "Sword_Attack_Over",
                      "Stab": "Sword_Attack_Stab"}
STRIKE_BLADE_KINDS = {"Right": "R", "Left": "L", "Forward": "O"}
STRIKE_BLADE_JSON = ROOT + "/Assets/data/sword_strike_blade.json"
HIT_REF_BLADE_U = 32.0       # the blade length the azimuth rule and the reported travel use (club ~24 u, sword ~40 u)
HIT_SIDE_FROM_DEG = 135.0    # a side cut deals damage once its tip is inside this azimuth
HIT_ROWS = 25                # rows per strike
HIT_SUBSTEPS = 8             # samples per 60 fps clip frame


# A strike whose HOST path is another strike's, mirrored left <-> right (Mark 2026-11-30, after four passes at the
# forehand's own path: "Can you just fudge it? i think its ok if it doesnt match exactly"): the forehand's damage sweep is
# the backhand's sweep mirrored - the shape he calls perfect - read at the forehand clip's own pace: each row takes the
# mirrored pose whose tip is at the azimuth the forehand's visible tip has at that row's time, so the volume stays beside
# the visible blade (a few units off it, where the two paths differ) instead of running ahead of it.
HIT_MIRROR_OF = {"R": "L"}


def strike_blade_samples(ctx, kind):
    """The strike clip's blade over its swoop: fist and blade direction (pawn units) per fine clip-time sample."""
    rig, base, grip, base_head = ctx
    n = STRIKE_STEPS * HIT_SUBSTEPS
    fists, dirs = [], []
    for i in range(n + 1):
        LAST_GRIP.clear()
        apply_pose(rig, base, grip, base_head, chain_ops(kind, strike_chain_time(kind, i / n * STRIKE_SWOOP_S)))
        fist, d = pawn_blade(rig)
        fists.append(fist)
        dirs.append(d)
    return fists, dirs


def strike_blade_rows(ctx, kind):
    fists, dirs = strike_blade_samples(ctx, kind)
    n = len(fists) - 1
    tips = [f + d * HIT_REF_BLADE_U for f, d in zip(fists, dirs)]
    from_s = 0.0
    if kind != "O":
        side = 1.0 if kind == "R" else -1.0      # the forehand comes round the right side, the backhand the left
        inside = lambda t: 0.0 <= side * math.degrees(math.atan2(t.z, t.x)) <= HIT_SIDE_FROM_DEG
        k = next(i for i, t in enumerate(tips) if inside(t))
        at = float(k)
        if k > 0:                                 # where between the two samples the tip crosses the line
            az = lambda t: side * math.degrees(math.atan2(t.z, t.x))
            a0, a1 = az(tips[k - 1]), az(tips[k])
            if abs(a1 - a0) < 180.0 and a0 > a1:
                at = k - 1 + min(1.0, max(0.0, (a0 - HIT_SIDE_FROM_DEG) / (a0 - a1)))
        from_s = at / n * STRIKE_SWOOP_S

    source = None
    if kind in HIT_MIRROR_OF:
        # The other strike's blade, mirrored (z = right), from where ITS tip clears the shoulder line: azimuth falls
        # steadily along it, so a row finds its pose by azimuth.
        sf, sd = strike_blade_samples(ctx, HIT_MIRROR_OF[kind])
        sf = [Vector((f.x, f.y, -f.z)) for f in sf]
        sd = [Vector((d.x, d.y, -d.z)) for d in sd]
        saz = [side * math.degrees(math.atan2((f + d * HIT_REF_BLADE_U).z, (f + d * HIT_REF_BLADE_U).x)) for f, d in zip(sf, sd)]
        first = next(i for i, a in enumerate(saz) if 0.0 <= a <= HIT_SIDE_FROM_DEG)
        source = (sf[max(0, first - 1):], sd[max(0, first - 1):], saz[max(0, first - 1):])

    rows = []
    for r in range(HIT_ROWS):
        t = from_s + (STRIKE_SWOOP_S - from_s) * r / (HIT_ROWS - 1)
        f = min(t / STRIKE_SWOOP_S, 1.0) * n
        i = min(int(f), n - 1)
        u = f - i
        fist = fists[i].lerp(fists[i + 1], u)
        d = dirs[i].slerp(dirs[i + 1], u)
        if source is not None:
            tip = fist + d * HIT_REF_BLADE_U
            want = side * math.degrees(math.atan2(tip.z, tip.x))
            if r == 0:
                want = HIT_SIDE_FROM_DEG
            sf, sd, saz = source
            j = next((k for k in range(len(saz) - 1) if saz[k] >= want >= saz[k + 1]), None)
            if j is None:
                j, v = (0, 0.0) if want > saz[0] else (len(saz) - 2, 1.0)
            else:
                v = 0.0 if saz[j] == saz[j + 1] else (saz[j] - want) / (saz[j] - saz[j + 1])
            fist = sf[j].lerp(sf[j + 1], v)
            d = sd[j].slerp(sd[j + 1], v)
        rows.append([round(fist.x, 2), round(fist.y, 2), round(fist.z, 2), round(d.x, 4), round(d.y, 4), round(d.z, 4)])
    travel = sum((q - p).length for p, q in zip(tips, tips[1:]))
    return rows, from_s, travel


def strike_blade_rows_from_clip(ctx, clip):
    """A key-posed strike (the stab): its blade sampled from the baked clip itself, rows evenly spaced in clip time over
    the swoop, damage from the first row (the point is in front the whole way)."""
    rig = ctx[0]
    fbx, keys, fps = clip_keys(CLIPS[clip])
    build_clip(ctx, clip, keys, fps)
    rows, tips = [], []
    for r in range(HIT_ROWS):
        f = 1 + (r / (HIT_ROWS - 1)) * STRIKE_SWOOP_S * fps
        bpy.context.scene.frame_set(int(f), subframe=f - int(f))
        bpy.context.view_layer.update()
        fist, d = pawn_blade(rig)
        tips.append(fist + d * HIT_REF_BLADE_U)
        rows.append([round(fist.x, 2), round(fist.y, 2), round(fist.z, 2), round(d.x, 4), round(d.y, 4), round(d.z, 4)])
    rig.animation_data.action = None
    travel = sum((q - p).length for p, q in zip(tips, tips[1:]))
    return rows, 0.0, travel


def write_strike_blade(ctx):
    out = {"_note": "Generated by Blender/scripts/create_sword_anims.py (-- strikeblade, or export of a Sword_Attack_* clip). "
                    "Per strike: the blade the clip draws over its swoop, rows evenly spaced in clip time from fromSeconds "
                    "(a side cut: where the tip clears the shoulder line) to swoopSeconds; the host reads the row for its "
                    "time into the release. Right is Left's blade mirrored, read at the Right clip's pace (HIT_MIRROR_OF). "
                    "Row: the fist [x forward, y up, z right] in pawn units, then the blade's unit direction. Do not edit by hand.",
           "swoopSeconds": STRIKE_SWOOP_S, "fromSeconds": {}, "clips": {}}
    for side, clip in STRIKE_BLADE_CLIPS.items():
        kind = STRIKE_BLADE_KINDS.get(side)
        rows, from_s, travel = strike_blade_rows(ctx, kind) if kind else strike_blade_rows_from_clip(ctx, clip)
        out["fromSeconds"][side] = round(from_s, 4)
        out["clips"][side] = rows
        print(f"strike blade {side}: damage from {from_s:.3f} s of the {STRIKE_SWOOP_S:.2f} s swoop, "
              f"{travel:.0f} u of tip travel at {HIT_REF_BLADE_U:.0f} u")
    with open(STRIKE_BLADE_JSON, "w") as fh:
        json.dump(out, fh, indent=1)
    print("wrote", STRIKE_BLADE_JSON, {k: len(v) for k, v in out["clips"].items()})


if __name__ == "__main__":
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    if argv and argv[0] == "render":
        views = parse_flag(argv, "--views", "front,front_right").split(",")
        render_poses(argv[1], argv[2:], views)
    elif argv and argv[0] == "sheet":
        views = parse_flag(argv, "--views", "front_right").split(",")
        step = int(parse_flag(argv, "--step", "1"))
        sheet_clip(argv[1], argv[2], views, step)
    elif argv and argv[0] == "export":
        export_clips(argv[1:] or list(CLIPS))
    elif argv and argv[0] == "windarc":
        write_wind_arc(setup())
    elif argv and argv[0] == "strikeblade":
        write_strike_blade(setup())
    elif argv and argv[0] == "check":
        sys.exit(1 if check_all(setup(), argv[1] if len(argv) > 1 else None) else 0)
    elif argv and argv[0] == "tune":
        tune_all(setup(), argv[1:] or list(POSES))
    else:
        print(__doc__)
