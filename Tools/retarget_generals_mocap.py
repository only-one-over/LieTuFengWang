"""Fast offline Blender world-space mocap retargeter for RiverMarch V2 modular generals.

Reads the clean V2 general FBXs (backing them up once to Tools/GeneralsV2_Work/<Name>/<Name>_v2_backup.fbx),
retargets curated commercial-safe clips from:
  - Mixamo Pro Sword and Shield Pack (60 fps, mixamorig:*)
  - Kevin Iglesias Human Archer FREE (25 fps, B-* with B-root 100x/-90X pose frame)
  - Quaternius Universal Animation Library [Standard] CC0 (30 fps, UAL1_Standard.fbx)
onto each general's exact Unity-Humanoid-named skeleton at uniform 30 fps,
preserving all modular sub-meshes, material slot names, vertex groups, and SecondarySpringBone chains.

Outputs per general:
  - E:\\game-app\\Assets\\Art\\Generals\\<Name>\\<Name>.fbx
  - E:\\game-app\\Assets\\Art\\Generals\\<Name>\\<Name>_clips.json
"""
import argparse
import json
import math
import shutil
from dataclasses import dataclass
from math import atan2
from pathlib import Path

import bpy
from mathutils import Euler, Matrix, Quaternion, Vector

OUT_GEN = Path(r"E:\game-app\Assets\Art\Generals")
WORK_DIR = Path(r"E:\game-app\Tools\GeneralsV2_Work")
MOCAP_RAW = Path(r"E:\game-app\Tools\MocapRaw")
MIX_DIR = MOCAP_RAW / "Pro Sword and Shield Pack"
KEV_ARC = MOCAP_RAW / "KevinIglesias" / "Archer"
UAL_FBX = MOCAP_RAW / "Universal Animation Library[Standard]" / "Universal Animation Library[Standard]" / "Unity" / "UAL1_Standard.fbx"

TARGET_FPS = 30

# Map: target V2 bone -> source bone per rig family
BONE_MAPS = {
    "mixamo": {
        "Hips": "mixamorig:Hips",
        "Spine": "mixamorig:Spine",
        "Chest": "mixamorig:Spine2",
        "Neck": "mixamorig:Neck",
        "Head": "mixamorig:Head",
        "LeftShoulder": "mixamorig:LeftShoulder",
        "LeftUpperArm": "mixamorig:LeftArm",
        "LeftLowerArm": "mixamorig:LeftForeArm",
        "LeftHand": "mixamorig:LeftHand",
        "RightShoulder": "mixamorig:RightShoulder",
        "RightUpperArm": "mixamorig:RightArm",
        "RightLowerArm": "mixamorig:RightForeArm",
        "RightHand": "mixamorig:RightHand",
        "LeftUpperLeg": "mixamorig:LeftUpLeg",
        "LeftLowerLeg": "mixamorig:LeftLeg",
        "LeftFoot": "mixamorig:LeftFoot",
        "LeftToes": "mixamorig:LeftToeBase",
        "RightUpperLeg": "mixamorig:RightUpLeg",
        "RightLowerLeg": "mixamorig:RightLeg",
        "RightFoot": "mixamorig:RightFoot",
        "RightToes": "mixamorig:RightToeBase",
    },
    "kevin": {
        "Hips": "B-hips",
        "Spine": "B-spine",
        "Chest": "B-chest",
        "Neck": "B-neck",
        "Head": "B-head",
        "LeftShoulder": "B-shoulder.L",
        "LeftUpperArm": "B-upperArm.L",
        "LeftLowerArm": "B-forearm.L",
        "LeftHand": "B-hand.L",
        "RightShoulder": "B-shoulder.R",
        "RightUpperArm": "B-upperArm.R",
        "RightLowerArm": "B-forearm.R",
        "RightHand": "B-hand.R",
        "LeftUpperLeg": "B-thigh.L",
        "LeftLowerLeg": "B-shin.L",
        "LeftFoot": "B-foot.L",
        "LeftToes": "B-toe.L",
        "RightUpperLeg": "B-thigh.R",
        "RightLowerLeg": "B-shin.R",
        "RightFoot": "B-foot.R",
        "RightToes": "B-toe.R",
    },
    "ual": {
        "Hips": "pelvis",
        "Spine": "spine_01",
        "Chest": "spine_03",
        "Neck": "neck_01",
        "Head": "Head",
        "LeftShoulder": "clavicle_l",
        "LeftUpperArm": "upperarm_l",
        "LeftLowerArm": "lowerarm_l",
        "LeftHand": "hand_l",
        "RightShoulder": "clavicle_r",
        "RightUpperArm": "upperarm_r",
        "RightLowerArm": "lowerarm_r",
        "RightHand": "hand_r",
        "LeftUpperLeg": "thigh_l",
        "LeftLowerLeg": "calf_l",
        "LeftFoot": "foot_l",
        "LeftToes": "ball_l",
        "RightUpperLeg": "thigh_r",
        "RightLowerLeg": "calf_r",
        "RightFoot": "foot_r",
        "RightToes": "ball_r",
    },
}

Q_ROTX_P90 = Quaternion((1.0, 0.0, 0.0), math.pi * 0.5)
Q_ID = Quaternion((1.0, 0.0, 0.0, 0.0))


@dataclass
class SampledClip:
    deltas: list[dict[str, Quaternion]]   # per-frame world-space Delta[dst_bone] in Blender Z-up, -Y fwd, +X left
    hips_pos: list[Vector]                # per-frame hips world position (meters, Blender Z-up)
    src_hips_rest_z: float
    src_foot_rest_z: float
    peak_norm: float = 0.40


_SAMPLE_CACHE: dict[tuple, SampledClip] = {}


def _mat3_to_quat_ortho(m3: Matrix) -> Quaternion:
    """Safely extract rotation quaternion even if columns carry 100x uniform scale."""
    return m3.normalized().to_quaternion().normalized()


def _sample_single_segment(
    kind: str,
    fbx_path: Path,
    t_frac_0: float,
    t_frac_1: float,
    out_frames: int,
    loop: bool = False,
    act_sub: str | None = None,
    yaw_offset_deg: float = 0.0,
) -> SampledClip:
    key = (kind, str(fbx_path), round(t_frac_0, 4), round(t_frac_1, 4), out_frames, loop, act_sub, round(yaw_offset_deg, 2))
    if key in _SAMPLE_CACHE:
        return _SAMPLE_CACHE[key]

    assert fbx_path.exists(), f"Missing mocap file: {fbx_path}"
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=str(fbx_path), use_anim=True)
    sc = bpy.context.scene
    arm = next(o for o in sc.objects if o.type == "ARMATURE")

    if act_sub:
        act = next(a for a in bpy.data.actions if act_sub in a.name)
        arm.animation_data.action = act
        if hasattr(arm.animation_data, "action_slot") and act.slots:
            arm.animation_data.action_slot = act.slots[0]
    else:
        act = arm.animation_data.action
        if hasattr(arm.animation_data, "action_slot") and act and act.slots and arm.animation_data.action_slot is None:
            arm.animation_data.action_slot = act.slots[0]

    f0, f1 = act.frame_range
    span = max(1e-4, f1 - f0)
    bmap = BONE_MAPS[kind]

    if kind == "mixamo":
        q_rest_conv = Q_ROTX_P90
        q_pose_conv = Q_ROTX_P90
        s_rest = 0.01
        s_pose = 0.01
    elif kind == "kevin":
        # Rest armature-local is already +Z up, -Y fwd, +X left (cm).
        # Pose has B-root carrying -90X + 100x scale -> rotate pose by +90X and scale by 0.0001 (verify dynamically!).
        q_rest_conv = Q_ID
        s_rest = 0.01
        sc.frame_set(int(round(f0)))
        bpy.context.view_layer.update()
        hp = arm.pose.bones[bmap["Hips"]].head
        if abs(hp.y) > abs(hp.z) * 1.2:
            q_pose_conv = Q_ROTX_P90
        else:
            q_pose_conv = Q_ID
        broot = arm.pose.bones.get("B-root")
        root_sc = broot.matrix.to_scale().x if broot else 1.0
        s_pose = 0.01 / max(1e-4, root_sc)
    elif kind == "ual":
        q_rest_conv = Q_ID
        q_pose_conv = Q_ID
        s_rest = 1.0
        s_pose = 1.0
    else:
        raise ValueError(f"Unknown rig kind: {kind}")

    q_yaw = Quaternion((0.0, 0.0, 1.0), math.radians(yaw_offset_deg))
    q_rest_all = (q_yaw @ q_rest_conv).normalized()
    q_pose_all = (q_yaw @ q_pose_conv).normalized()

    rest_q: dict[str, Quaternion] = {}
    for dst_bn, src_bn in bmap.items():
        b = arm.data.bones.get(src_bn)
        if b is not None:
            rest_q[dst_bn] = (q_rest_all @ _mat3_to_quat_ortho(b.matrix_local.to_3x3())).normalized()

    src_hips_rest = (q_rest_conv @ arm.data.bones[bmap["Hips"]].head_local) * s_rest
    src_foot_rest = (q_rest_conv @ arm.data.bones[bmap["LeftFoot"]].head_local) * s_rest

    deltas: list[dict[str, Quaternion]] = []
    hips_pos: list[Vector] = []
    rh_pts: list[Vector] = []

    denom = out_frames if loop else max(1, out_frames - 1)
    for k in range(out_frames):
        u = t_frac_0 + (t_frac_1 - t_frac_0) * (k / denom)
        f_exact = f0 + span * max(0.0, min(1.0, u))
        fi = int(math.floor(f_exact))
        sub = f_exact - fi
        sc.frame_set(fi, subframe=sub)
        bpy.context.view_layer.update()

        d_frame: dict[str, Quaternion] = {}
        for dst_bn, src_bn in bmap.items():
            pb = arm.pose.bones.get(src_bn)
            if pb is None or dst_bn not in rest_q:
                continue
            w_pose = (q_pose_all @ _mat3_to_quat_ortho(pb.matrix.to_3x3())).normalized()
            d_frame[dst_bn] = (w_pose @ rest_q[dst_bn].inverted()).normalized()
        deltas.append(d_frame)

        hp = (q_pose_all @ arm.pose.bones[bmap["Hips"]].head) * s_pose
        hips_pos.append(hp)
        if bmap["RightHand"] in arm.pose.bones:
            rh = (q_pose_all @ arm.pose.bones[bmap["RightHand"]].head) * s_pose
            rh_pts.append(rh)

    # Compute normalized time of peak right-hand speed (useful for attack tuning)
    peak_norm = 0.42
    if len(rh_pts) >= 4:
        speeds = [(rh_pts[i] - rh_pts[i - 1]).length for i in range(1, len(rh_pts))]
        pk = max(range(len(speeds)), key=lambda i: speeds[i])
        peak_norm = (pk + 0.5) / max(1, len(rh_pts) - 1)

    res = SampledClip(deltas, hips_pos, src_hips_rest.z, src_foot_rest.z, peak_norm)
    _SAMPLE_CACHE[key] = res
    return res


def _stitch_segments(segs: list[SampledClip], crossfade: int = 2) -> SampledClip:
    """Concatenate multiple SampledClips with optional short quaternion/position cross-fade."""
    out_d: list[dict[str, Quaternion]] = []
    out_h: list[Vector] = []
    for si, seg in enumerate(segs):
        if si == 0 or crossfade <= 0:
            out_d.extend([{k: v.copy() for k, v in d.items()} for d in seg.deltas])
            out_h.extend([h.copy() for h in seg.hips_pos])
            continue
        cf = min(crossfade, len(out_d), len(seg.deltas))
        prev_d = out_d[-1]
        prev_h = out_h[-1]
        for k in range(len(seg.deltas)):
            if k < cf:
                w = (k + 1) / (cf + 1)
                blended = {}
                for bn, q in seg.deltas[k].items():
                    blended[bn] = prev_d[bn].slerp(q, w).normalized() if bn in prev_d else q.copy()
                out_d.append(blended)
                out_h.append(prev_h.lerp(seg.hips_pos[k], w))
            else:
                out_d.append({bn: q.copy() for bn, q in seg.deltas[k].items()})
                out_h.append(seg.hips_pos[k].copy())
    return SampledClip(out_d, out_h, segs[0].src_hips_rest_z, segs[0].src_foot_rest_z, 0.50)


def _sample_spec(spec: dict) -> SampledClip:
    if "stitch" in spec:
        parts = [_sample_spec(s) for s in spec["stitch"]]
        return _stitch_segments(parts, crossfade=spec.get("crossfade", 2))
    return _sample_single_segment(
        kind=spec["kind"],
        fbx_path=Path(spec["path"]),
        t_frac_0=spec.get("t0", 0.0),
        t_frac_1=spec.get("t1", 1.0),
        out_frames=spec["frames"],
        loop=spec.get("loop", False),
        act_sub=spec.get("act"),
        yaw_offset_deg=spec.get("yaw", 0.0),
    )


def _mix(fname: str, frames: int, t0: float = 0.0, t1: float = 1.0, loop: bool = False,
         xz: str = "linear", ground: str = "clamp", max_xy: float = 0.20,
         is_attack: bool = False, speed: float = 1.0, shield_relax: float = 0.0,
         yaw: float = 0.0) -> dict:
    return {
        "kind": "mixamo", "path": MIX_DIR / fname, "frames": frames,
        "t0": t0, "t1": t1, "loop": loop, "xz": xz, "ground": ground,
        "max_xy": max_xy, "is_attack": is_attack, "speed": speed,
        "shield_relax": shield_relax, "yaw": yaw,
    }


def _kev(fname: str, frames: int, t0: float = 0.0, t1: float = 1.0, loop: bool = False,
         xz: str = "linear", ground: str = "plant", max_xy: float = 0.16,
         is_attack: bool = False, speed: float = 1.0, yaw: float = 0.0) -> dict:
    return {
        "kind": "kevin", "path": KEV_ARC / fname, "frames": frames,
        "t0": t0, "t1": t1, "loop": loop, "xz": xz, "ground": ground,
        "max_xy": max_xy, "is_attack": is_attack, "speed": speed, "yaw": yaw,
    }


def _ual(act_sub: str, frames: int, t0: float = 0.0, t1: float = 1.0, loop: bool = False,
         xz: str = "linear", ground: str = "clamp", max_xy: float = 0.22,
         speed: float = 1.0) -> dict:
    return {
        "kind": "ual", "path": UAL_FBX, "act": act_sub, "frames": frames,
        "t0": t0, "t1": t1, "loop": loop, "xz": xz, "ground": ground,
        "max_xy": max_xy, "speed": speed,
    }


def _make_bow_draw_spec() -> dict:
    """Stitch Kevin Iglesias HumanF BowShot01 Load + Hold + Release into one crisp 28-frame clip."""
    return {
        "stitch": [
            _kev("HumanF@BowShot01 - Load.fbx", frames=12, t0=0.05, t1=1.0),
            _kev("HumanF@BowShot01 - Hold.fbx", frames=6, t0=0.0, t1=0.35),
            _kev("HumanF@BowShot01 - Release.fbx", frames=10, t0=0.0, t1=0.92),
        ],
        "crossfade": 2,
        "loop": False,
        "xz": "anchor",
        "ground": "plant",
        "max_xy": 0.14,
        "is_attack": True,
        "speed": 1.0,
    }


def get_general_clip_specs(name: str) -> list[tuple[str, dict]]:
    """Curated, personality-distinct 22-clip schedule per general (30 fps)."""
    shared_guard = _mix("sword and shield block idle.fbx", 28, loop=True, xz="anchor", ground="plant", max_xy=0.08, shield_relax=1.0)
    shared_rebound = _mix("sword and shield block.fbx", 18, t0=0.0, t1=0.95, xz="anchor", ground="plant", max_xy=0.14, shield_relax=0.85)
    shared_hit_r = _mix("sword and shield impact.fbx", 18, t0=0.0, t1=0.85, xz="anchor", ground="plant", max_xy=0.16)
    shared_hit_l = _mix("sword and shield impact (2).fbx", 20, t0=0.0, t1=0.82, xz="anchor", ground="plant", max_xy=0.16)
    shared_hit_u = _mix("sword and shield impact (3).fbx", 16, t0=0.0, t1=0.88, xz="anchor", ground="plant", max_xy=0.16)
    shared_break = _mix("sword and shield impact (3).fbx", 22, t0=0.0, t1=0.95, xz="anchor", ground="plant", max_xy=0.22)
    shared_dash = _ual("Roll", 22, t0=0.12, t1=0.86, xz="linear", ground="body_clamp", max_xy=0.18, speed=1.35)
    bow_draw = _make_bow_draw_spec()

    if name == "HanShuo":
        # 韩朔 · 北地游骑: heavy, broad, menacing dadao cleaves & leaping slam
        return [
            ("walk", _mix("sword and shield walk.fbx", 32, loop=True, xz="linear", ground="plant", max_xy=0.12)),
            ("idle", _mix("sword and shield idle.fbx", 60, loop=True, xz="anchor", ground="plant", max_xy=0.08)),
            ("charge", _mix("sword and shield run.fbx", 22, loop=True, xz="linear", ground="clamp", max_xy=0.12)),
            ("fall", _mix("sword and shield death.fbx", 44, t0=0.0, t1=0.82, xz="anchor", ground="clamp", max_xy=0.55)),
            ("right", _mix("sword and shield slash (5).fbx", 26, t0=0.12, t1=0.86, xz="linear", ground="clamp", max_xy=0.22, is_attack=True)),
            ("guard_right", shared_guard),
            ("hit_right", shared_hit_r),
            ("left", _mix("sword and shield slash (3).fbx", 26, t0=0.16, t1=0.86, xz="linear", ground="clamp", max_xy=0.22, is_attack=True)),
            ("guard_left", shared_guard),
            ("hit_left", shared_hit_l),
            ("up", _mix("sword and shield slash.fbx", 24, t0=0.14, t1=0.82, xz="linear", ground="clamp", max_xy=0.22, is_attack=True)),
            ("guard_up", shared_guard),
            ("hit_up", shared_hit_u),
            ("down", _mix("sword and shield slash (4).fbx", 30, t0=0.22, t1=0.86, xz="linear", ground="clamp", max_xy=0.26, is_attack=True)),
            ("guard_down", shared_guard),
            ("hit_down", shared_hit_l),
            ("rebound", shared_rebound),
            ("break", shared_break),
            ("ride_legs", _mix("sword and shield idle (4).fbx", 36, loop=True, xz="anchor", ground="plant", max_xy=0.06)),
            ("bow_draw", bow_draw),
            ("heavy", _mix("sword and shield attack.fbx", 32, t0=0.16, t1=0.84, xz="linear", ground="clamp", max_xy=0.28, is_attack=True)),
            ("dash", shared_dash),
        ]
    elif name == "ShenHeng":
        # 沈衡 · 中原义勇: balanced, disciplined Han Jian swordplay (slash, backhand, lunging thrust, rising cross)
        # (Also reused as Wei Boss commander!)
        return [
            ("walk", _mix("sword and shield walk (2).fbx", 32, loop=True, xz="linear", ground="plant", max_xy=0.12)),
            ("idle", _mix("sword and shield idle (4).fbx", 54, loop=True, xz="anchor", ground="plant", max_xy=0.08)),
            ("charge", _mix("sword and shield run (2).fbx", 18, loop=True, xz="linear", ground="clamp", max_xy=0.12)),
            ("fall", _mix("sword and shield death.fbx", 44, t0=0.0, t1=0.82, xz="anchor", ground="clamp", max_xy=0.55)),
            ("right", _mix("sword and shield slash.fbx", 24, t0=0.14, t1=0.82, xz="linear", ground="clamp", max_xy=0.22, is_attack=True)),
            ("guard_right", shared_guard),
            ("hit_right", shared_hit_r),
            ("left", _mix("sword and shield attack (3).fbx", 26, t0=0.16, t1=0.84, xz="linear", ground="clamp", max_xy=0.24, is_attack=True)),
            ("guard_left", shared_guard),
            ("hit_left", shared_hit_l),
            ("up", _mix("sword and shield attack (2).fbx", 24, t0=0.14, t1=0.84, xz="linear", ground="clamp", max_xy=0.26, is_attack=True)),
            ("guard_up", shared_guard),
            ("hit_up", shared_hit_u),
            ("down", _mix("sword and shield slash (3).fbx", 26, t0=0.16, t1=0.86, xz="linear", ground="clamp", max_xy=0.24, is_attack=True)),
            ("guard_down", shared_guard),
            ("hit_down", shared_hit_l),
            ("rebound", shared_rebound),
            ("break", shared_break),
            ("ride_legs", _mix("sword and shield idle (4).fbx", 36, loop=True, xz="anchor", ground="plant", max_xy=0.06)),
            ("bow_draw", bow_draw),
            ("heavy", _mix("sword and shield slash (4).fbx", 30, t0=0.22, t1=0.86, xz="linear", ground="clamp", max_xy=0.26, is_attack=True)),
            ("dash", shared_dash),
        ]
    else:
        # 陆青蘅 · 荆楚弓营: graceful female archer locomotion & bow draw (Kevin Iglesias) + lightning short-blade combos!
        return [
            ("walk", _kev("HumanF@Walk01_Forward.fbx", 24, loop=True, xz="linear", ground="plant", max_xy=0.10)),
            ("idle", _kev("HumanF@BowIdle01.fbx", 40, loop=True, xz="anchor", ground="plant", max_xy=0.06)),
            ("charge", _kev("HumanF@Run01_Forward.fbx", 18, loop=True, xz="linear", ground="clamp", max_xy=0.10)),
            ("fall", _mix("sword and shield death.fbx", 42, t0=0.0, t1=0.82, xz="anchor", ground="clamp", max_xy=0.50)),
            ("right", _mix("sword and shield attack (4).fbx", 20, t0=0.14, t1=0.86, xz="linear", ground="clamp", max_xy=0.20, is_attack=True)),
            ("guard_right", shared_guard),
            ("hit_right", shared_hit_r),
            ("left", _mix("sword and shield slash (3).fbx", 24, t0=0.16, t1=0.84, xz="linear", ground="clamp", max_xy=0.20, is_attack=True)),
            ("guard_left", shared_guard),
            ("hit_left", shared_hit_l),
            ("up", _mix("sword and shield slash.fbx", 22, t0=0.14, t1=0.80, xz="linear", ground="clamp", max_xy=0.20, is_attack=True)),
            ("guard_up", shared_guard),
            ("hit_up", shared_hit_u),
            ("down", _mix("sword and shield attack (2).fbx", 22, t0=0.14, t1=0.82, xz="linear", ground="clamp", max_xy=0.24, is_attack=True)),
            ("guard_down", shared_guard),
            ("hit_down", shared_hit_l),
            ("rebound", shared_rebound),
            ("break", shared_break),
            ("ride_legs", _kev("HumanF@BowIdle01.fbx", 32, loop=True, xz="anchor", ground="plant", max_xy=0.06)),
            ("bow_draw", bow_draw),
            ("heavy", bow_draw),
            ("dash", shared_dash),
        ]


def _compute_rest_to_tpose(rig: bpy.types.Object, leg_align_factor: float = 0.48) -> dict[str, Quaternion]:
    """Compute world-space rotation bringing each V2 rest bone into strict horizontal T-Pose
    (handles LuQingheng's 45-deg A-Pose and HanShuo/ShenHeng's slightly splayed stance with 0 error)."""
    bones = rig.data.bones
    sh_l = bones["LeftUpperArm"].head_local
    wr_l = bones["LeftHand"].head_local
    d_l = (wr_l - sh_l).normalized()
    # Rotate around +Y so (d.x, 0, d.z) -> (+1, 0, 0)
    q_arm_l = Quaternion((0.0, 1.0, 0.0), atan2(d_l.z, d_l.x))

    sh_r = bones["RightUpperArm"].head_local
    wr_r = bones["RightHand"].head_local
    d_r = (wr_r - sh_r).normalized()
    # Rotate around +Y so (d.x, 0, d.z) -> (-1, 0, 0)
    q_arm_r = Quaternion((0.0, 1.0, 0.0), atan2(-d_r.z, -d_r.x))

    # Bring slightly splayed A-stance legs gently toward vertical (matches Mixamo/Kevin/UAL neutral T-Pose)
    hip_l = bones["LeftUpperLeg"].head_local
    ank_l = bones["LeftFoot"].head_local
    dl_l = (ank_l - hip_l).normalized()
    q_leg_l = Quaternion((0.0, 1.0, 0.0), atan2(dl_l.x, -dl_l.z) * leg_align_factor)

    hip_r = bones["RightUpperLeg"].head_local
    ank_r = bones["RightFoot"].head_local
    dl_r = (ank_r - hip_r).normalized()
    q_leg_r = Quaternion((0.0, 1.0, 0.0), atan2(dl_r.x, -dl_r.z) * leg_align_factor)

    out: dict[str, Quaternion] = {}
    for b in bones:
        bn = b.name
        if bn in ("LeftUpperArm", "LeftLowerArm", "LeftHand"):
            out[bn] = q_arm_l
        elif bn in ("RightUpperArm", "RightLowerArm", "RightHand"):
            out[bn] = q_arm_r
        elif bn in ("LeftUpperLeg", "LeftLowerLeg"):
            out[bn] = q_leg_l
        elif bn in ("RightUpperLeg", "RightLowerLeg"):
            out[bn] = q_leg_r
        else:
            out[bn] = Q_ID.copy()
    print(f"  [TPoseAlign] {rig.name}: armL={math.degrees(atan2(d_l.z, d_l.x)):+.1f}deg armR={math.degrees(atan2(-d_r.z, -d_r.x)):+.1f}deg legL={math.degrees(atan2(dl_l.x, -dl_l.z)*leg_align_factor):+.1f}deg")
    return out


def _align_lu_bow_to_draw(rig: bpy.types.Object, bow_obj: bpy.types.Object, draw_frame: int) -> None:
    """Rotate Weapon_Bow vertices around its leather grip pivot so at full bow_draw
    the recurve bow stands vertically upright (tilted ~10 deg like a martial archer)
    with the bowstring facing back (+Y) toward her drawing right hand!"""
    sc = bpy.context.scene
    sc.frame_set(draw_frame)
    bpy.context.view_layer.update()

    # Read LeftHand rest->pose skinning transform (Weapon_Bow is 100% bound to LeftHand)
    b_lh = rig.data.bones["LeftHand"]
    pb_lh = rig.pose.bones["LeftHand"]
    m_skin = pb_lh.matrix @ b_lh.matrix_local.inverted()
    m_skin_inv = m_skin.inverted()

    # Classify vertices by material slot: cream=string, wood=limbs, leather=grip
    mat_names = [m.name.lower() if m else "" for m in bow_obj.data.materials]
    v_mat = [None] * len(bow_obj.data.vertices)
    for poly in bow_obj.data.polygons:
        mn = mat_names[poly.material_index] if poly.material_index < len(mat_names) else ""
        for vi in poly.vertices:
            if v_mat[vi] is None or "leather" in mn or "cream" in mn:
                v_mat[vi] = mn

    pts_wood = [m_skin @ v.co for i, v in enumerate(bow_obj.data.vertices) if v_mat[i] and "wood" in v_mat[i]]
    pts_str = [m_skin @ v.co for i, v in enumerate(bow_obj.data.vertices) if v_mat[i] and "cream" in v_mat[i]]
    pts_grip = [m_skin @ v.co for i, v in enumerate(bow_obj.data.vertices) if v_mat[i] and "leather" in v_mat[i]]
    if not pts_wood or not pts_str:
        print("  [BowAlign] Skipped: missing wood/cream slots")
        return

    pivot_pose = (sum(pts_grip, Vector()) / len(pts_grip)) if pts_grip else (pb_lh.head.lerp(pb_lh.tail, 0.5))
    # Furthest limb tip gives the exact bow long axis
    far_a = max(pts_wood, key=lambda p: (p - pivot_pose).length)
    far_b = max(pts_wood, key=lambda p: (p - far_a).length)
    cur_up = (far_a - far_b).normalized()
    if cur_up.z < 0.0:
        cur_up = -cur_up
    str_ctr = sum(pts_str, Vector()) / len(pts_str)
    cur_back = (str_ctr - pivot_pose)
    cur_back -= cur_up * cur_back.dot(cur_up)
    if cur_back.length < 1e-4:
        return
    cur_back.normalize()
    cur_right = cur_back.cross(cur_up).normalized()
    cur_back = cur_up.cross(cur_right).normalized()

    # Desired upright archer orientation at full draw: slightly canted 8 deg, string facing back (+Y) toward cheek
    tgt_up = Vector((-0.14, 0.0, 0.99)).normalized()
    tgt_back = Vector((0.0, 1.0, 0.0))
    tgt_back = (tgt_back - tgt_up * tgt_back.dot(tgt_up)).normalized()
    tgt_right = tgt_back.cross(tgt_up).normalized()
    tgt_back = tgt_up.cross(tgt_right).normalized()

    r_cur = Matrix((cur_right, cur_back, cur_up)).transposed()
    r_tgt = Matrix((tgt_right, tgt_back, tgt_up)).transposed()
    r_fix = (r_tgt @ r_cur.transposed()).to_4x4()

    m_pose_fix = Matrix.Translation(pivot_pose) @ r_fix @ Matrix.Translation(-pivot_pose)
    m_rest_fix = m_skin_inv @ m_pose_fix @ m_skin
    bow_obj.data.transform(m_rest_fix)
    bow_obj.data.update()
    print(f"  [BowAlign] Rotated Weapon_Bow around grip: cur_up={tuple(round(v,2) for v in cur_up)} cur_back={tuple(round(v,2) for v in cur_back)} -> upright +Z, string +Y!")


def retarget_general(name: str, hand_r_euler_deg: tuple[float, float, float] = (0.0, 0.0, 0.0)) -> None:
    out_dir = OUT_GEN / name
    fbx_path = out_dir / f"{name}.fbx"
    gwork = WORK_DIR / name
    gwork.mkdir(parents=True, exist_ok=True)
    backup_path = gwork / f"{name}_v2_backup.fbx"

    if not backup_path.exists():
        assert fbx_path.exists(), f"Missing V2 FBX: {fbx_path}"
        shutil.copy2(fbx_path, backup_path)
        print(f"[Backup] Saved {backup_path.name}")

    # Pre-sample all clips (cached across generals; each sample resets scene)
    clip_specs = get_general_clip_specs(name)
    sampled_list: list[tuple[str, dict, SampledClip]] = []
    for cname, spec in clip_specs:
        sampled_list.append((cname, spec, _sample_spec(spec)))

    # Load clean V2 backup FBX
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=str(backup_path), use_anim=False)
    sc = bpy.context.scene
    rig = next(o for o in sc.objects if o.type == "ARMATURE")
    meshes = [o for o in sc.objects if o.type == "MESH"]

    # Ensure zero object-level transform drift
    rig.animation_data_clear()
    rig.location = (0.0, 0.0, 0.0)
    rig.rotation_euler = (0.0, 0.0, 0.0)
    rig.scale = (1.0, 1.0, 1.0)
    for m in meshes:
        m.animation_data_clear()
        m.location = (0.0, 0.0, 0.0)
        m.rotation_euler = (0.0, 0.0, 0.0)
        m.scale = (1.0, 1.0, 1.0)

    # Clear old unused actions
    for a in list(bpy.data.actions):
        bpy.data.actions.remove(a)

    # Topological bone order (parents before children)
    ordered_bones: list[str] = []
    def _visit(b):
        ordered_bones.append(b.name)
        for ch in b.children:
            _visit(ch)
    for b in rig.data.bones:
        if b.parent is None:
            _visit(b)

    for pb in rig.pose.bones:
        pb.rotation_mode = "QUATERNION"

    new_rest_q = {b.name: _mat3_to_quat_ortho(b.matrix_local.to_3x3()) for b in rig.data.bones}
    q_rest_to_t = _compute_rest_to_tpose(rig, leg_align_factor=0.45 if name != "HanShuo" else 0.38)
    q_hand_r_extra = Euler([math.radians(a) for a in hand_r_euler_deg], "XYZ").to_quaternion()

    dst_hips_rest_z = rig.data.bones["Hips"].head_local.z
    dst_foot_rest_z = min(rig.data.bones["LeftFoot"].head_local.z, rig.data.bones["RightFoot"].head_local.z)
    dst_leg_len = max(0.35, dst_hips_rest_z - dst_foot_rest_z)
    hips_rest_inv = rig.data.bones["Hips"].matrix_local.to_3x3().inverted()

    rig.animation_data_create()
    action = bpy.data.actions.new(f"RiverMarch_{name}_Mocap")
    rig.animation_data.action = action
    sc.render.fps = TARGET_FPS
    sc.render.fps_base = 1.0

    # Shoulder damping to protect HanShuo's broad wolf-pelt pauldrons & ShenHeng's cape collar
    sh_damp = 0.58 if name == "HanShuo" else (0.72 if name == "ShenHeng" else 0.80)
    # Extra slight outward elbow guard clearance on HanShuo so heavy gauntlets clear broad chest
    upper_arm_clear_deg = 8.0 if name == "HanShuo" else 0.0

    manifest: list[dict] = []
    cursor = 1  # 1-based Blender frame (0-based in Unity clip manifest)

    # Heroic diagonal sword-parry pose deltas (used on guard_* / rebound because Mixamo shield pack holds right hand low)
    def _q_from_t_r(tgt_dir: tuple[float, float, float], roll_deg: float = 0.0) -> Quaternion:
        q = Vector((-1.0, 0.0, 0.0)).rotation_difference(Vector(tgt_dir).normalized())
        if abs(roll_deg) > 0.01:
            q = (q @ Quaternion((1.0, 0.0, 0.0), math.radians(roll_deg))).normalized()
        return q

    def _q_from_t_l(tgt_dir: tuple[float, float, float]) -> Quaternion:
        return Vector((1.0, 0.0, 0.0)).rotation_difference(Vector(tgt_dir).normalized())

    # Compute exact right-hand blade rest axis so guard_r_hand aims the blade diagonally UP-LEFT-FORWARD across chest!
    r_weap = next((m for m in meshes if m.name.split(".")[0] in ("Weapon_Dadao", "Weapon_HanJian", "Weapon_LuBlade")), None)
    guard_r_upper = _q_from_t_r((-0.52, -0.78, -0.20))
    guard_r_lower = _q_from_t_r((0.28, -0.76, 0.58))
    guard_l_upper = _q_from_t_l((0.55, -0.68, -0.48))
    guard_l_lower = _q_from_t_l((-0.18, -0.85, 0.49))
    if r_weap is not None:
        rh_head = rig.data.bones["RightHand"].head_local
        far_tip = max((v.co for v in r_weap.data.vertices), key=lambda p: (p - rh_head).length)
        blade_rest_dir = (far_tip - rh_head).normalized()
        blade_tpose_dir = (q_rest_to_t["RightHand"] @ blade_rest_dir).normalized()
        # Diagonal parry guard: blade tip points up-left-forward in front of warrior's chest/face!
        guard_r_hand = blade_tpose_dir.rotation_difference(Vector((0.46, -0.34, 0.82)).normalized()).normalized()
    else:
        guard_r_hand = _q_from_t_r((0.35, -0.78, 0.52))

    lu_bow_mid_frame = None

    for cname, spec, sc_clip in sampled_list:
        n_f = len(sc_clip.deltas)
        loop = bool(spec.get("loop", False))
        xz_mode = spec.get("xz", "linear")
        ground_mode = spec.get("ground", "clamp")
        max_xy = float(spec.get("max_xy", 0.20))

        src_leg_len = max(0.35, sc_clip.src_hips_rest_z - sc_clip.src_foot_rest_z)
        leg_scale = dst_leg_len / src_leg_len

        # Strip root XZ drift while keeping crisp in-place weight sway
        h0 = sc_clip.hips_pos[0]
        h1 = sc_clip.hips_pos[-1]
        hips_rel: list[Vector] = []
        for k in range(n_f):
            hp = sc_clip.hips_pos[k]
            dx = hp.x - h0.x
            dy = hp.y - h0.y
            if xz_mode == "linear" and n_f > 1:
                u = k / (n_f - 1)
                dx -= u * (h1.x - h0.x)
                dy -= u * (h1.y - h0.y)
            elif xz_mode == "zero":
                dx = 0.0
                dy = 0.0
            # Clamp sway radius gently
            r2 = dx * dx + dy * dy
            if r2 > max_xy * max_xy and r2 > 1e-8:
                fac = max_xy / math.sqrt(r2)
                dx *= fac
                dy *= fac
            dz = (hp.z - sc_clip.src_hips_rest_z) * leg_scale
            hips_rel.append(Vector((dx * leg_scale, dy * leg_scale, dz)))

        # Seamless loop tail wrap blend (last 2 frames ease smoothly toward frame 0)
        clip_deltas = [{bn: q.copy() for bn, q in d.items()} for d in sc_clip.deltas]
        if loop and n_f >= 10:
            blend_n = min(3, n_f // 6)
            for bi in range(blend_n):
                idx = n_f - blend_n + bi
                w = (bi + 1) / (blend_n + 1)
                for bn in list(clip_deltas[idx].keys()):
                    if bn in clip_deltas[0]:
                        clip_deltas[idx][bn] = clip_deltas[idx][bn].slerp(clip_deltas[0][bn], w).normalized()
                hips_rel[idx] = hips_rel[idx].lerp(hips_rel[0], w)

        # Ensure exact first == last frame for Unity loopPose cleanly
        f_first = cursor
        for k in range(n_f):
            frame = cursor + k
            dmap = clip_deltas[k]
            w_target: dict[str, Quaternion] = {}

            for bn in ordered_bones:
                pb = rig.pose.bones[bn]
                r_rest = new_rest_q[bn]
                if bn in dmap:
                    delta = dmap[bn]
                    # Damp shoulder rotation slightly relative to Chest
                    if bn in ("LeftShoulder", "RightShoulder") and "Chest" in dmap:
                        delta = dmap["Chest"].slerp(delta, sh_damp).normalized()
                    # Subtle outward arm clearance on bulky armor
                    if upper_arm_clear_deg > 0.0 and bn in ("LeftUpperArm", "RightUpperArm"):
                        sgn = -1.0 if bn == "LeftUpperArm" else 1.0
                        delta = (Quaternion((0.0, 1.0, 0.0), math.radians(sgn * upper_arm_clear_deg)) @ delta).normalized()
                    # Optional constant wrist grip tweak (in canonical hand frame)
                    if bn == "RightHand" and hand_r_euler_deg != (0.0, 0.0, 0.0):
                        delta = (delta @ q_hand_r_extra).normalized()
                    # Convert empty-shield block idle into a crisp diagonal sword-parry guard
                    sr = float(spec.get("shield_relax", 0.0))
                    if sr > 0.01:
                        if bn == "RightUpperArm":
                            delta = delta.slerp(guard_r_upper, 0.88 * sr).normalized()
                        elif bn == "RightLowerArm":
                            delta = delta.slerp(guard_r_lower, 0.90 * sr).normalized()
                        elif bn == "RightHand":
                            delta = delta.slerp(guard_r_hand, 0.85 * sr).normalized()
                        elif bn == "LeftUpperArm":
                            delta = delta.slerp(guard_l_upper, 0.45 * sr).normalized()
                        elif bn == "LeftLowerArm":
                            delta = delta.slerp(guard_l_lower, 0.45 * sr).normalized()

                    w_tgt = (delta @ q_rest_to_t[bn] @ r_rest).normalized()
                    if pb.parent is not None:
                        pn = pb.parent.name
                        q_loc = (r_rest.inverted() @ new_rest_q[pn] @ w_target[pn].inverted() @ w_tgt).normalized()
                    else:
                        q_loc = (r_rest.inverted() @ w_tgt).normalized()
                    # Quaternion hemisphere continuity to avoid 360-deg slerp flips in Unity
                    if k > 0 and pb.rotation_quaternion.dot(q_loc) < 0.0:
                        q_loc = -q_loc
                    pb.rotation_quaternion = q_loc
                    w_target[bn] = w_tgt
                else:
                    # Secondary spring-bone chains & weapon sockets stay at clean rest local rotation!
                    pb.rotation_quaternion = Q_ID.copy()
                    if pb.parent is not None:
                        pn = pb.parent.name
                        w_target[bn] = (w_target[pn] @ new_rest_q[pn].inverted() @ r_rest).normalized()
                    else:
                        w_target[bn] = r_rest.copy()

            # Initial hips offset
            h_off = hips_rel[k].copy()
            pb_hips = rig.pose.bones["Hips"]
            pb_hips.location = hips_rest_inv @ h_off

            # Foot / body grounding pass (prevents sinking or floating soles on flat/bridge deck)
            if ground_mode in ("clamp", "plant", "body_clamp"):
                bpy.context.view_layer.update()
                lf_z = rig.pose.bones["LeftFoot"].head.z
                rf_z = rig.pose.bones["RightFoot"].head.z
                min_fz = min(lf_z, rf_z)
                err = dst_foot_rest_z - min_fz
                if ground_mode == "body_clamp":
                    # Keep entire torso/head/shoulders above ground during combat roll!
                    check_bones = ("Head", "Chest", "Spine", "Hips", "LeftUpperArm", "RightUpperArm", "LeftFoot", "RightFoot")
                    min_bz = min(rig.pose.bones[cb].head.z for cb in check_bones if cb in rig.pose.bones)
                    b_err = 0.24 - min_bz
                    if b_err > 0.0:
                        h_off.z += b_err
                        pb_hips.location = hips_rest_inv @ h_off
                elif ground_mode == "clamp" and err > 0.0:
                    h_off.z += err
                    pb_hips.location = hips_rest_inv @ h_off
                elif ground_mode == "plant":
                    if err > 0.0:
                        h_off.z += err
                    else:
                        h_off.z += err * 0.78
                    pb_hips.location = hips_rest_inv @ h_off

            # Insert keyframes
            for bn in ordered_bones:
                pb = rig.pose.bones[bn]
                pb.keyframe_insert("rotation_quaternion", frame=frame)
            pb_hips.keyframe_insert("location", frame=frame)

        f_last = cursor + n_f - 1
        # Sanity check uprightness on idle mid-frame
        if cname == "idle":
            sc.frame_set((f_first + f_last) // 2)
            bpy.context.view_layer.update()
            hz = rig.pose.bones["Hips"].head.z
            head_z = rig.pose.bones["Head"].head.z
            lf_z = rig.pose.bones["LeftFoot"].head.z
            rf_z = rig.pose.bones["RightFoot"].head.z
            print(f"  [Sanity:{name}:idle] hips_z={hz:.3f} head_z={head_z:.3f} foot_min_z={min(lf_z,rf_z):.3f} (rest={dst_foot_rest_z:.3f})")
            assert head_z > hz + 0.35, f"{name} idle head below hips! ({head_z} vs {hz})"

        if cname == "bow_draw" and name == "LuQingheng":
            lu_bow_mid_frame = f_first + n_f // 2
            sc.frame_set(lu_bow_mid_frame)
            bpy.context.view_layer.update()
            lh = rig.pose.bones["LeftHand"].head
            rh = rig.pose.bones["RightHand"].head
            print(f"  [Sanity:LuQingheng:bow_draw] mid LH=({lh.x:+.2f},{lh.y:+.2f},{lh.z:+.2f}) RH=({rh.x:+.2f},{rh.y:+.2f},{rh.z:+.2f})")

        manifest.append({
            "name": cname,
            "first": f_first - 1,   # 0-based for Unity ModelImporterClipAnimation
            "last": f_last - 1,
            "loop": loop,
            "fps": TARGET_FPS,
            "speed": float(spec.get("speed", 1.0)),
            "lengthSec": round((n_f - 1) / TARGET_FPS, 4),
            "peakNorm": round(sc_clip.peak_norm, 3),
        })
        cursor = f_last + 2  # 1-frame guard gap between clips

    total_frames = cursor - 1
    sc.frame_start = 1
    sc.frame_end = total_frames

    # Align LuQingheng's recurve bow mesh upright with bowstring toward cheek at full draw
    if name == "LuQingheng" and lu_bow_mid_frame is not None:
        bow_obj = next((m for m in meshes if m.name.split(".")[0] == "Weapon_Bow"), None)
        if bow_obj is not None:
            _align_lu_bow_to_draw(rig, bow_obj, lu_bow_mid_frame)

    # Return to idle frame 1 before export
    sc.frame_set(1)
    bpy.context.view_layer.update()

    # Export clean FBX (exact same settings as build_unity_generals_v2.py!)
    bpy.ops.object.select_all(action="DESELECT")
    rig.select_set(True)
    for m in meshes:
        m.select_set(True)
    bpy.context.view_layer.objects.active = rig

    bpy.ops.export_scene.fbx(
        filepath=str(fbx_path),
        use_selection=True,
        apply_scale_options="FBX_SCALE_ALL",
        axis_forward="Z",
        axis_up="Y",
        add_leaf_bones=False,
        bake_anim=True,
        bake_anim_use_all_bones=True,
        bake_anim_use_nla_strips=False,
        bake_anim_use_all_actions=False,
        bake_anim_simplify_factor=0.0,
        path_mode="RELATIVE",
    )

    json_path = out_dir / f"{name}_clips.json"
    json_path.write_text(json.dumps({"general": name, "fps": TARGET_FPS, "totalFrames": total_frames, "clips": manifest}, indent=2), encoding="utf-8")
    print(f"[Export] {name}.fbx ({fbx_path.stat().st_size/1024:.1f} KB) | {len(manifest)} clips / {total_frames} frames @ {TARGET_FPS}fps | manifest -> {json_path.name}")


def main() -> None:
    p = argparse.ArgumentParser()
    p.add_argument("--only", choices=["HanShuo", "ShenHeng", "LuQingheng"], default=None)
    p.add_argument("--hand-r-rot", nargs=3, type=float, default=[0.0, 0.0, 0.0], help="Optional XYZ deg tweak on RightHand")
    args = p.parse_args()

    targets = [args.only] if args.only else ["HanShuo", "ShenHeng", "LuQingheng"]
    for name in targets:
        print(f"\n=== Retargeting Real Mocap onto {name} ===")
        retarget_general(name, tuple(args.hand_r_rot))
    print("\n[Done] All generals retargeted with real mocap!")


if __name__ == "__main__":
    main()
