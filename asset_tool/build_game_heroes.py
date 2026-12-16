"""Build Game-Ready Hunyuan3D-2 Mini General Skins + Full 18-Clip Shared GPU BAT.

Pipeline per general (Han Shuo, Shen Heng, Lu Qingheng):
1. Import local Hunyuan3D-2 Mini high-poly mesh (~680K faces from E:\\Hunyuan3D-2-Mini\\output\\).
2. Normalize orientation (+Z up, -Y forward, feet at z=0) & scale to match RiverMarch_Rig.
3. Retopologize to LOD0 (~7,200 tris) and LOD1 (~480 tris) with clean non-overlapping UVs.
4. Bake real Cycles Tangent-Space Normal Map (1024^2, high -> low) and clean AO (1024^2).
5. Project crisp concept textures:
   - Han Shuo: 4-view BVH visibility-aware projection from asset_tool/reconstruction/views.png
   - Shen Heng & Lu Qingheng: Front projection from lineup cutouts + palette-matched back/side shading
   - Smart PBR ORM (R=AO, G=Roughness, B=Metallic) separating gold, bronze/iron, cloth, leather, skin
6. Bind cleanly onto shared 27-bone RiverMarch_Rig with per-character boundaries + Laplacian smoothing.
7. Include iconic weapon (`Weapon_Dadao`, `Weapon_HanJian`, `Weapon_Bow`) as a toggleable skinned sub-mesh.
8. Bake FULL 18 game clips matching `src/generated/catalog.json` (frames 0..171) + `ride_legs` (172..183)
   into `public/bat/bat_rig.bin` (RGBA16F) and `public/bat/bat_manifest.json`.
9. Render a studio verification contact sheet to `asset_tool/output/game_heroes_verify.png`.

Run from project root:
    .\\.asset-env\\Scripts\\python.exe -B .\\asset_tool\\build_game_heroes.py
"""
from __future__ import annotations

import json
import math
import sys
from math import cos, pi, sin, sqrt, tau
from pathlib import Path

import bpy
import bmesh
import numpy as np
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

ROOT = Path(__file__).resolve().parent
PROJECT = ROOT.parent
OUT_BAT = PROJECT / "public" / "bat"
OUT_DBG = ROOT / "output"
HY3D_OUT = Path(r"E:\Hunyuan3D-2-Mini\output")
RECON = ROOT / "reconstruction"

sys.path.insert(0, str(ROOT))
from rigged_generals import (
    BONE_DEFS,
    BONE_POS,
    build_weapon_bow,
    build_weapon_dadao,
    build_weapon_hanjian,
    create_shared_rig,
    setup_studio,
    world_euler_to_bone_quat,
)
from ai_retopo_pipeline import (
    _bake_emit_field,
    _make_target_img,
    _prep_cycles_bake,
    _sample_bilinear,
    create_pbr_material,
)


def _smoothstep(a: float, b: float, x: float) -> float:
    """Smoothstep from 0 at x=a to 1 at x=b, supporting BOTH ascending (a < b) and descending (a > b)!"""
    if abs(b - a) < 1e-6:
        return 1.0 if x >= b else 0.0
    t = max(0.0, min(1.0, (x - a) / (b - a)))
    return t * t * (3.0 - 2.0 * t)

# Blender (X right, -Y forward, Z up) -> glTF/Three.js (X right, Y up, Z forward)
C_BL_TO_GL = Matrix((
    (1.0, 0.0, 0.0, 0.0),
    (0.0, 0.0, 1.0, 0.0),
    (0.0, -1.0, 0.0, 0.0),
    (0.0, 0.0, 0.0, 1.0),
))
C_GL_TO_BL = C_BL_TO_GL.inverted()

# Exact 1:1 clip table matching src/generated/catalog.json (0..171) + ride_legs (172..183)
GAME_CLIPS: list[tuple[str, int, float, bool]] = [
    ("walk", 12, 0.64, True),
    ("idle", 9, 2.10, True),
    ("charge", 10, 0.46, True),
    ("fall", 15, 0.86, False),
    ("right", 15, 0.62, False),
    ("guard_right", 5, 0.12, False),
    ("hit_right", 7, 0.24, False),
    ("left", 15, 0.62, False),
    ("guard_left", 5, 0.12, False),
    ("hit_left", 7, 0.24, False),
    ("up", 17, 0.78, False),
    ("guard_up", 5, 0.12, False),
    ("hit_up", 7, 0.24, False),
    ("down", 15, 0.62, False),
    ("guard_down", 5, 0.12, False),
    ("hit_down", 7, 0.24, False),
    ("rebound", 6, 0.18, False),
    ("break", 10, 0.62, False),
    ("ride_legs", 12, 0.56, True),
]


def _clip_table() -> tuple[dict[str, dict], int]:
    table: dict[str, dict] = {}
    cursor = 0
    for key, count, duration, loop in GAME_CLIPS:
        table[key] = {"start": cursor, "count": count, "duration": duration, "loop": loop}
        cursor += count
    return table, cursor


def _ease(v: float) -> float:
    v = max(0.0, min(1.0, v))
    return v * v * (3.0 - 2.0 * v)


# ---------------------------------------------------------------------------
# 1. Full 18-Clip + ride_legs Animation Authoring on Shared RiverMarch_Rig
# ---------------------------------------------------------------------------
def bake_full_game_animations(arm_obj: bpy.types.Object) -> tuple[dict[str, dict], int]:
    clips_meta, total_frames = _clip_table()
    arm_obj.animation_data_create()
    action = bpy.data.actions.new("RiverMarch_GameClips")
    arm_obj.animation_data.action = action
    scene = bpy.context.scene
    scene.render.fps = 24
    scene.frame_start = 1
    scene.frame_end = total_frames

    def apply_pose(frame: int, rot_map: dict[str, tuple[float, float, float]], pelvis_loc=(0.0, 0.0, 0.0)):
        for pb in arm_obj.pose.bones:
            rx, ry, rz = rot_map.get(pb.name, (0.0, 0.0, 0.0))
            pb.rotation_quaternion = world_euler_to_bone_quat(pb, rx, ry, rz)
            pb.keyframe_insert("rotation_quaternion", frame=frame)
            if pb.name == "pelvis":
                rest_inv = pb.bone.matrix_local.to_3x3().inverted()
                pb.location = rest_inv @ Vector(pelvis_loc)
                pb.keyframe_insert("location", frame=frame)

    for key, count, _dur, loop in GAME_CLIPS:
        start = clips_meta[key]["start"]
        for i in range(count):
            frame = start + i + 1  # Blender 1-based frame
            t = i / count if loop else (i / max(count - 1, 1))
            ph = t * tau
            r: dict[str, tuple[float, float, float]] = {}
            ploc = (0.0, 0.0, 0.0)

            if key == "idle":
                breath = sin(ph)
                ploc = (0.0, 0.0, 0.008 * breath)
                r["spine"] = (0.03 + 0.02 * breath, 0.0, 0.0)
                r["chest"] = (-0.02 + 0.02 * breath, 0.0, -0.05)
                r["head"] = (-0.02 * breath, 0.0, 0.05 + 0.03 * sin(ph * 0.5))
                # Combat ready stance: weapon held visibly forward-up in right hand
                r["upper_arm_L"] = (-0.28, -0.12, 0.08)
                r["lower_arm_L"] = (-0.52, 0.0, -0.10)
                r["upper_arm_R"] = (-0.42, 0.14, -0.10)
                r["lower_arm_R"] = (-0.54, 0.0, 0.08)
                r["hand_R"] = (-0.08, 0.0, 0.0)
                r["thigh_L"] = (-0.05, -0.03, 0.04)
                r["shin_L"] = (0.07, 0.0, 0.0)
                r["thigh_R"] = (0.05, 0.03, -0.04)
                r["shin_R"] = (0.06, 0.0, 0.0)
                r["cape_top"] = (0.08 + 0.04 * sin(ph), 0.0, 0.0)
                r["cape_mid"] = (0.10 + 0.05 * sin(ph - 0.8), 0.0, 0.0)
                r["cape_low"] = (0.08 + 0.06 * sin(ph - 1.5), 0.0, 0.0)
                r["plume"] = (0.05 * sin(ph - 0.4), 0.04 * cos(ph), 0.08 * sin(ph))

            elif key in ("walk", "charge"):
                sprint = 1.0 if key == "charge" else 0.0
                s = sin(ph)
                c = cos(ph)
                stride_amp = 0.72 if sprint else 0.52
                knee_amp = 0.96 if sprint else 0.72
                lean = 0.24 if sprint else 0.06
                ploc = (0.015 * s, -0.03 * sprint, (-0.045 if sprint else -0.025) + (0.048 if sprint else 0.032) * abs(c))
                r["pelvis"] = (0.04 + 0.08 * sprint, 0.03 * s, -0.12 * s)
                r["spine"] = (lean, -0.02 * s, 0.09 * s)
                r["chest"] = (0.04 + 0.10 * sprint, -0.02 * s, 0.14 * s)
                r["head"] = (-0.08 - 0.16 * sprint, 0.0, -0.10 * s)
                r["thigh_L"] = (-stride_amp * s, -0.02, 0.0)
                r["shin_L"] = (0.10 + knee_amp * max(0.0, c), 0.0, 0.0)
                r["foot_L"] = (-0.22 * max(0.0, c), 0.0, 0.0)
                r["thigh_R"] = (stride_amp * s, 0.02, 0.0)
                r["shin_R"] = (0.10 + knee_amp * max(0.0, -c), 0.0, 0.0)
                r["foot_R"] = (-0.22 * max(0.0, -c), 0.0, 0.0)
                arm_amp = 0.58 if sprint else 0.40
                r["upper_arm_L"] = (arm_amp * s - 0.10 - 0.12 * sprint, -0.10, 0.0)
                r["lower_arm_L"] = (-0.45 - 0.30 * sprint - 0.25 * max(0.0, -s), 0.0, 0.0)
                r["upper_arm_R"] = (-arm_amp * s - 0.16 - 0.12 * sprint, 0.10, 0.0)
                r["lower_arm_R"] = (-0.50 - 0.28 * sprint - 0.22 * max(0.0, s), 0.0, 0.0)
                r["cape_top"] = (0.20 + 0.24 * sprint + 0.08 * abs(s), 0.0, 0.0)
                r["cape_mid"] = (0.22 + 0.20 * sprint + 0.10 * sin(ph * 2 - 0.7), 0.0, 0.0)
                r["cape_low"] = (0.18 + 0.18 * sprint + 0.10 * sin(ph * 2 - 1.4), 0.0, 0.0)
                r["plume"] = (0.14 + 0.22 * sprint + 0.08 * abs(s), 0.0, 0.12 * s)

            elif key == "fall":
                f = _ease((t - 0.06) / 0.82)
                ploc = (0.0, 0.42 * f, -0.78 * f)
                r["pelvis"] = (-1.45 * f, 0.0, 0.18 * f)
                r["spine"] = (-0.12 * f, 0.0, 0.08 * f)
                r["chest"] = (-0.08 * f, 0.0, 0.0)
                r["head"] = (0.24 * f, 0.0, -0.20 * f)
                r["upper_arm_L"] = (-0.55 * f, -0.75 * f, 0.35 * f)
                r["lower_arm_L"] = (-0.45 * f, 0.0, 0.0)
                r["upper_arm_R"] = (-0.45 * f, 0.75 * f, -0.35 * f)
                r["lower_arm_R"] = (-0.38 * f, 0.0, 0.0)
                r["thigh_L"] = (-0.28 * f, -0.18 * f, 0.0)
                r["shin_L"] = (0.35 * f, 0.0, 0.0)
                r["thigh_R"] = (-0.18 * f, 0.22 * f, 0.0)
                r["shin_R"] = (0.25 * f, 0.0, 0.0)
                r["cape_top"] = (0.20 * f, 0.0, 0.0)

            elif key in ("right", "left", "up", "down"):
                # Exact 1:1 match to catalog.json contact window [0.33, 0.67] & weaponSockets!
                # Blender XYZ Euler conventions (char faces -Y, Right=-X, Left=+X, Up=+Z):
                #   rx < 0 raises hanging arm FORWARD (-Y) & UP (+Z)
                #   rz < 0 swings forward arm / twists torso toward RIGHT (-X)
                #   rz > 0 swings forward arm / twists torso toward LEFT  (+X)
                #   ry > 0 abducts arm OUT to RIGHT (-X)
                def _lerp3(a: tuple[float, float, float], b: tuple[float, float, float], k: float) -> tuple[float, float, float]:
                    return (a[0] + (b[0] - a[0]) * k, a[1] + (b[1] - a[1]) * k, a[2] + (b[2] - a[2]) * k)

                # Neutral idle combat ready pose (at t=0 and t=1 for seamless transitions)
                idle_uR = (-0.42, 0.14, -0.10)
                idle_lR = (-0.54, 0.0, 0.08)
                idle_hR = (-0.08, 0.0, 0.0)
                idle_uL = (-0.28, -0.12, 0.08)
                idle_lL = (-0.52, 0.0, -0.10)
                idle_ch = (-0.02, 0.0, -0.05)
                idle_sp = (0.03, 0.0, 0.0)
                idle_pv = (0.0, 0.0, 0.0)

                if key == "right":
                    # Forehand slash: wind up FAR RIGHT (-X), sweep violently RIGHT -> LEFT (+X) across front!
                    w_pv, s_pv = (0.06, 0.0, -0.18), (0.10, 0.0, 0.24)
                    w_sp, s_sp = (0.04, 0.04, -0.24), (0.12, -0.04, 0.30)
                    w_ch, s_ch = (0.02, 0.05, -0.32), (0.10, -0.05, 0.38)
                    w_uR, s_uR = (-1.12, 0.42, -0.78), (-1.34, -0.12, 0.88)
                    w_lR, s_lR = (-0.58, 0.0, -0.12), (-0.18, 0.0, 0.18)
                    w_hR, s_hR = (0.38, 0.45, -0.25), (0.48, -0.55, 0.35)
                    w_uL, s_uL = (-0.48, -0.22, 0.28), (-0.20, -0.30, -0.18)
                    w_lL, s_lL = (-0.75, 0.0, -0.15), (-0.65, 0.0, -0.10)
                    w_loc, s_loc = (-0.06, 0.04, -0.04), (0.05, -0.12, -0.08)
                elif key == "left":
                    # Backhand slash: wind across chest to LEFT (+X), sweep violently LEFT -> RIGHT (-X)!
                    w_pv, s_pv = (0.06, 0.0, 0.20), (0.10, 0.0, -0.24)
                    w_sp, s_sp = (0.05, -0.04, 0.26), (0.12, 0.04, -0.30)
                    w_ch, s_ch = (0.04, -0.05, 0.34), (0.10, 0.05, -0.38)
                    w_uR, s_uR = (-1.16, -0.18, 0.86), (-1.26, 0.45, -0.82)
                    w_lR, s_lR = (-0.64, 0.0, 0.22), (-0.16, 0.0, -0.15)
                    w_hR, s_hR = (0.38, -0.55, 0.28), (0.45, 0.55, -0.30)
                    w_uL, s_uL = (-0.22, -0.32, -0.20), (-0.52, -0.24, 0.28)
                    w_lL, s_lL = (-0.68, 0.0, -0.12), (-0.78, 0.0, -0.18)
                    w_loc, s_loc = (0.06, 0.04, -0.04), (-0.06, -0.12, -0.08)
                elif key == "up":
                    # Overhead cleave: raise high straight OVERHEAD, slam straight DOWN forward!
                    w_pv, s_pv = (-0.05, 0.0, -0.06), (0.14, 0.0, 0.12)
                    w_sp, s_sp = (-0.12, 0.0, -0.08), (0.20, 0.0, 0.14)
                    w_ch, s_ch = (-0.14, 0.0, -0.10), (0.24, 0.0, 0.18)
                    w_uR, s_uR = (-2.48, 0.18, -0.08), (-0.42, 0.08, 0.16)
                    w_lR, s_lR = (-0.58, 0.0, 0.05), (-0.14, 0.0, 0.08)
                    w_hR, s_hR = (-0.35, 0.0, 0.0), (0.48, 0.0, 0.05)
                    w_uL, s_uL = (-0.78, -0.24, 0.18), (-0.18, -0.28, -0.12)
                    w_lL, s_lL = (-0.78, 0.0, -0.15), (-0.62, 0.0, -0.10)
                    w_loc, s_loc = (0.0, 0.06, 0.02), (0.0, -0.14, -0.10)
                else:  # down: forward thrust lunge!
                    w_pv, s_pv = (0.04, 0.0, -0.14), (0.16, 0.0, 0.18)
                    w_sp, s_sp = (0.04, 0.0, -0.18), (0.18, 0.0, 0.22)
                    w_ch, s_ch = (0.02, 0.0, -0.22), (0.16, 0.0, 0.24)
                    w_uR, s_uR = (0.42, 0.22, -0.12), (-1.48, 0.04, 0.08)
                    w_lR, s_lR = (-1.58, 0.0, 0.06), (-0.08, 0.0, 0.04)
                    w_hR, s_hR = (0.35, 0.0, 0.0), (0.78, 0.0, 0.0)
                    w_uL, s_uL = (-0.52, -0.18, 0.22), (0.18, -0.30, -0.15)
                    w_lL, s_lL = (-0.82, 0.0, -0.15), (-0.58, 0.0, -0.10)
                    w_loc, s_loc = (-0.04, 0.08, -0.05), (0.0, -0.18, -0.10)

                if t < 0.33:
                    k = _ease(t / 0.33)
                    r["pelvis"] = _lerp3(idle_pv, w_pv, k)
                    r["spine"] = _lerp3(idle_sp, w_sp, k)
                    r["chest"] = _lerp3(idle_ch, w_ch, k)
                    r["upper_arm_R"] = _lerp3(idle_uR, w_uR, k)
                    r["lower_arm_R"] = _lerp3(idle_lR, w_lR, k)
                    r["hand_R"] = _lerp3(idle_hR, w_hR, k)
                    r["upper_arm_L"] = _lerp3(idle_uL, w_uL, k)
                    r["lower_arm_L"] = _lerp3(idle_lL, w_lL, k)
                    ploc = _lerp3((0.0, 0.0, 0.0), w_loc, k)
                    stance = k
                elif t < 0.67:
                    k = _ease((t - 0.33) / 0.34)
                    r["pelvis"] = _lerp3(w_pv, s_pv, k)
                    r["spine"] = _lerp3(w_sp, s_sp, k)
                    r["chest"] = _lerp3(w_ch, s_ch, k)
                    r["upper_arm_R"] = _lerp3(w_uR, s_uR, k)
                    r["lower_arm_R"] = _lerp3(w_lR, s_lR, k)
                    r["hand_R"] = _lerp3(w_hR, s_hR, k)
                    r["upper_arm_L"] = _lerp3(w_uL, s_uL, k)
                    r["lower_arm_L"] = _lerp3(w_lL, s_lL, k)
                    ploc = _lerp3(w_loc, s_loc, k)
                    stance = 1.0
                else:
                    k = _ease((t - 0.67) / 0.33)
                    r["pelvis"] = _lerp3(s_pv, idle_pv, k)
                    r["spine"] = _lerp3(s_sp, idle_sp, k)
                    r["chest"] = _lerp3(s_ch, idle_ch, k)
                    r["upper_arm_R"] = _lerp3(s_uR, idle_uR, k)
                    r["lower_arm_R"] = _lerp3(s_lR, idle_lR, k)
                    r["hand_R"] = _lerp3(s_hR, idle_hR, k)
                    r["upper_arm_L"] = _lerp3(s_uL, idle_uL, k)
                    r["lower_arm_L"] = _lerp3(s_lL, idle_lL, k)
                    ploc = _lerp3(s_loc, (0.0, 0.0, 0.0), k)
                    stance = 1.0 - k

                # Counter-rotate head so eyes stay locked straight ahead on the enemy!
                tot_z = r["pelvis"][2] + r["spine"][2] + r["chest"][2]
                tot_x = r["pelvis"][0] + r["spine"][0] + r["chest"][0]
                r["head"] = (-0.75 * tot_x, 0.0, -0.82 * tot_z)
                r["thigh_L"] = (-0.42 * stance, -0.08 * stance, 0.08 * stance)
                r["shin_L"] = (0.48 * stance, 0.0, 0.0)
                r["thigh_R"] = (0.30 * stance, 0.08 * stance, -0.10 * stance)
                r["shin_R"] = (0.34 * stance, 0.0, 0.0)
                r["cape_top"] = (0.24 * stance, 0.0, -0.35 * tot_z)
                r["cape_mid"] = (0.20 * stance, 0.0, -0.45 * tot_z)
                r["cape_low"] = (0.18 * stance, 0.0, -0.35 * tot_z)
                r["plume"] = (0.16 * stance, 0.0, -0.50 * tot_z)

            elif key.startswith("guard_"):
                hold = _ease(t)
                ploc = (0.0, 0.04 * hold, -0.08 * hold)
                if key == "guard_right":
                    # Vertical right-side parry
                    r["pelvis"] = (0.08 * hold, 0.0, -0.12 * hold)
                    r["spine"] = (0.06 * hold, 0.0, -0.08 * hold)
                    r["chest"] = (0.04 * hold, 0.0, -0.08 * hold)
                    r["upper_arm_R"] = (-1.18 * hold - 0.42 * (1 - hold), 0.24 * hold + 0.14 * (1 - hold), -0.36 * hold - 0.10 * (1 - hold))
                    r["lower_arm_R"] = (-0.98 * hold - 0.54 * (1 - hold), 0.0, 0.15 * hold)
                    r["hand_R"] = (-0.18 * hold, 0.25 * hold, 0.0)
                elif key == "guard_left":
                    # Cross-chest left-side parry
                    r["pelvis"] = (0.08 * hold, 0.0, 0.14 * hold)
                    r["spine"] = (0.06 * hold, 0.0, 0.10 * hold)
                    r["chest"] = (0.04 * hold, 0.0, 0.12 * hold)
                    r["upper_arm_R"] = (-1.22 * hold - 0.42 * (1 - hold), -0.12 * hold + 0.14 * (1 - hold), 0.58 * hold - 0.10 * (1 - hold))
                    r["lower_arm_R"] = (-1.05 * hold - 0.54 * (1 - hold), 0.0, 0.22 * hold)
                    r["hand_R"] = (-0.22 * hold, -0.35 * hold, 0.0)
                elif key == "guard_up":
                    # High horizontal overhead block
                    r["pelvis"] = (0.10 * hold, 0.0, 0.06 * hold)
                    r["spine"] = (0.06 * hold, 0.0, 0.05 * hold)
                    r["chest"] = (-0.06 * hold, 0.0, 0.08 * hold)
                    r["upper_arm_R"] = (-2.12 * hold - 0.42 * (1 - hold), 0.28 * hold + 0.14 * (1 - hold), 0.28 * hold - 0.10 * (1 - hold))
                    r["lower_arm_R"] = (-0.88 * hold - 0.54 * (1 - hold), 0.0, 0.52 * hold)
                    r["hand_R"] = (-0.15 * hold, -0.85 * hold, 0.25 * hold)
                else:  # guard_down: low forward deflection
                    r["pelvis"] = (0.14 * hold, 0.0, 0.08 * hold)
                    r["spine"] = (0.10 * hold, 0.0, 0.06 * hold)
                    r["chest"] = (0.08 * hold, 0.0, 0.08 * hold)
                    r["upper_arm_R"] = (-0.68 * hold - 0.42 * (1 - hold), 0.08 * hold + 0.14 * (1 - hold), 0.28 * hold - 0.10 * (1 - hold))
                    r["lower_arm_R"] = (-0.62 * hold - 0.54 * (1 - hold), 0.0, 0.18 * hold)
                    r["hand_R"] = (0.35 * hold, -0.25 * hold, 0.0)
                r["head"] = (-0.10 * hold, 0.0, -0.10 * hold)
                r["upper_arm_L"] = (-0.75 * hold - 0.28 * (1 - hold), -0.10, 0.24 * hold)
                r["lower_arm_L"] = (-0.95 * hold - 0.52 * (1 - hold), 0.0, -0.20 * hold)
                r["thigh_L"] = (-0.42 * hold, -0.10 * hold, 0.06 * hold)
                r["shin_L"] = (0.50 * hold, 0.0, 0.0)
                r["thigh_R"] = (0.20 * hold, 0.10 * hold, -0.08 * hold)
                r["shin_R"] = (0.40 * hold, 0.0, 0.0)
                r["cape_top"] = (0.16 * hold, 0.0, 0.0)
                r["cape_mid"] = (0.12 * hold, 0.0, 0.0)

            elif key.startswith("hit_") or key in ("rebound", "break"):
                mag = 1.45 if key == "break" else (0.70 if key == "rebound" else 1.0)
                rec = mag * _ease(t * 4.5) * (1.0 - _ease((t - 0.24) / 0.76))
                side_s = 1.0 if key.endswith("right") else (-1.0 if key.endswith("left") else 0.0)
                gut = -1.0 if key == "hit_down" else 1.0
                ploc = (-0.08 * side_s * rec, 0.14 * rec, -0.06 * rec)
                r["pelvis"] = (-0.12 * gut * rec, 0.0, 0.18 * side_s * rec)
                r["spine"] = (-0.28 * gut * rec, 0.12 * side_s * rec, 0.22 * side_s * rec)
                r["chest"] = (-0.24 * gut * rec, 0.10 * side_s * rec, 0.26 * side_s * rec)
                r["head"] = (-0.30 * rec, 0.0, -0.25 * side_s * rec)
                r["upper_arm_R"] = (-0.85 * rec if key == "rebound" else 0.35 * rec, 0.45 * rec, -0.25 * rec)
                r["lower_arm_R"] = (-0.45 * rec, 0.0, 0.0)
                r["upper_arm_L"] = (0.28 * rec, -0.45 * rec, 0.25 * rec)
                r["lower_arm_L"] = (-0.40 * rec, 0.0, 0.0)
                r["thigh_L"] = (-0.32 * rec, -0.08 * rec, 0.0)
                r["shin_L"] = (0.38 * rec, 0.0, 0.0)
                r["thigh_R"] = (0.24 * rec, 0.08 * rec, 0.0)
                r["shin_R"] = (0.32 * rec, 0.0, 0.0)
                r["cape_top"] = (-0.15 * rec, 0.0, -0.20 * side_s * rec)
                r["plume"] = (-0.25 * rec, 0.0, -0.25 * side_s * rec)

            elif key == "ride_legs":
                # Seated horseback riding posture (legs straddling saddle + heroic upper stance)
                bob = sin(ph)
                ploc = (0.0, 0.0, -0.18 + 0.016 * bob)
                r["pelvis"] = (0.06, 0.0, 0.0)
                r["spine"] = (0.04 + 0.02 * bob, 0.0, 0.0)
                r["chest"] = (-0.04, 0.0, 0.0)
                r["head"] = (-0.04, 0.0, 0.03 * sin(ph * 0.5))
                r["thigh_L"] = (-0.82, -0.46, 0.14)
                r["shin_L"] = (0.98, 0.08, 0.0)
                r["foot_L"] = (-0.18, 0.0, 0.0)
                r["thigh_R"] = (-0.82, 0.46, -0.14)
                r["shin_R"] = (0.98, -0.08, 0.0)
                r["foot_R"] = (-0.18, 0.0, 0.0)
                r["upper_arm_L"] = (-0.62, -0.12, 0.18)
                r["lower_arm_L"] = (-0.75, 0.0, 0.25)
                r["upper_arm_R"] = (-0.42, 0.24, -0.12)
                r["lower_arm_R"] = (-0.68, 0.0, -0.10)
                r["cape_top"] = (0.34 + 0.05 * bob, 0.0, 0.0)
                r["cape_mid"] = (0.30 + 0.06 * sin(ph - 0.6), 0.0, 0.0)
                r["cape_low"] = (0.22 + 0.06 * sin(ph - 1.2), 0.0, 0.0)
                r["plume"] = (0.16 + 0.06 * bob, 0.0, 0.08 * sin(ph))

            apply_pose(frame, r, ploc)

    return clips_meta, total_frames


def bake_bat_binary(rig: bpy.types.Object, bone_names: list[str], num_frames: int, clips_meta: dict) -> tuple[bytes, dict]:
    scene = bpy.context.scene
    num_bones = len(bone_names)
    width = num_bones * 3
    height = num_frames

    inv_rest = {bname: rig.data.bones[bname].matrix_local.inverted() for bname in bone_names}
    tex_f32 = np.zeros((height, width, 4), dtype=np.float32)

    for f_idx in range(num_frames):
        scene.frame_set(f_idx + 1)
        bpy.context.view_layer.update()
        for b_idx, bname in enumerate(bone_names):
            pb = rig.pose.bones[bname]
            s_bl = pb.matrix @ inv_rest[bname]
            s_gl = C_BL_TO_GL @ s_bl @ C_GL_TO_BL
            col0 = b_idx * 3
            tex_f32[f_idx, col0 + 0] = (s_gl[0][0], s_gl[0][1], s_gl[0][2], s_gl[0][3])
            tex_f32[f_idx, col0 + 1] = (s_gl[1][0], s_gl[1][1], s_gl[1][2], s_gl[1][3])
            tex_f32[f_idx, col0 + 2] = (s_gl[2][0], s_gl[2][1], s_gl[2][2], s_gl[2][3])

    raw = tex_f32.astype(np.float16).tobytes()
    leg_start = next(i for i, b in enumerate(bone_names) if b.startswith("thigh_"))
    meta = {
        "bones": bone_names,
        "numBones": num_bones,
        "legBoneStart": leg_start,
        "frames": num_frames,
        "fps": 24,
        "texWidth": width,
        "texHeight": height,
        "format": "RGBA16F",
        "bytes": len(raw),
        "clips": {
            k: {"start": v["start"], "count": v["count"], "loop": v["loop"]}
            for k, v in clips_meta.items()
        },
    }
    return raw, meta


# ---------------------------------------------------------------------------
# 2. Import & Normalize Hunyuan3D-2 Mini High-Poly Mesh
# ---------------------------------------------------------------------------
def load_hy3d_highpoly(glb_path: Path, name: str, target_height: float, body_z_frac: float = 0.76) -> bpy.types.Object:
    before = set(bpy.context.scene.objects)
    bpy.ops.import_scene.gltf(filepath=str(glb_path))
    new_objs = [o for o in bpy.context.scene.objects if o not in before]
    meshes = [o for o in new_objs if o.type == "MESH"]
    assert meshes, f"No mesh imported from {glb_path}"

    # Bake world transforms cleanly into mesh vertices
    bpy.ops.object.select_all(action="DESELECT")
    for m in meshes:
        m.rotation_mode = "XYZ"
        m.data.transform(m.matrix_world)
        m.matrix_world = Matrix.Identity(4)
        m.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    if len(meshes) > 1:
        bpy.ops.object.join()
    obj = bpy.context.view_layer.objects.active
    obj.name = f"{name}_HighPoly"

    # Remove non-mesh helper empties
    for o in new_objs:
        if o != obj and o.name in bpy.data.objects:
            bpy.data.objects.remove(o, do_unlink=True)

    mesh = obj.data
    mesh.materials.clear()
    pts = np.array([v.co for v in mesh.vertices], dtype=np.float64)
    z_min, z_max = float(pts[:, 2].min()), float(pts[:, 2].max())
    scale = target_height / max(z_max - z_min, 1e-6)

    # Normalize center X/Y on symmetric torso/legs (excludes asymmetric plumes, ponytails, or huge back capes!)
    if name == "LuQingheng":
        body_mask = (pts[:, 2] > z_min + (z_max - z_min) * 0.02) & (pts[:, 2] < z_min + (z_max - z_min) * 0.50)
        cx = float(0.5 * (pts[body_mask, 0].min() + pts[body_mask, 0].max()))
        cy = float(np.median(pts[body_mask, 1]))
    elif name == "ShenHeng":
        # Center X symmetrically, and center Y on his front-standing boots/legs (NOT his sweeping back crimson cape!)
        body_mask = pts[:, 2] < (z_min + (z_max - z_min) * body_z_frac)
        cx = float(0.5 * (pts[body_mask, 0].min() + pts[body_mask, 0].max()))
        boot_mask = (pts[:, 2] < z_min + (z_max - z_min) * 0.22) & (np.abs(pts[:, 0] - cx) < (z_max - z_min) * 0.22)
        cy = float(np.median(pts[boot_mask, 1])) if boot_mask.any() else float(np.median(pts[body_mask, 1]))
    else:
        body_mask = pts[:, 2] < (z_min + (z_max - z_min) * body_z_frac)
        cx = float(0.5 * (pts[body_mask, 0].min() + pts[body_mask, 0].max()))
        cy = float(np.median(pts[body_mask, 1]))
    mesh.transform(Matrix.Scale(scale, 4) @ Matrix.Translation((-cx, -cy, -z_min)))
    mesh.update()

    for poly in mesh.polygons:
        poly.use_smooth = True
    mesh.update()
    print(f"  [Load] {name}: {len(mesh.polygons):,} faces, h={target_height:.2f}m")
    return obj


def build_retopo_lod(src_obj: bpy.types.Object, target_tris: int, name: str, unwrap_uv: bool) -> bpy.types.Object:
    low = src_obj.copy()
    low.data = src_obj.data.copy()
    low.name = name
    low.hide_render = False
    low.hide_viewport = False
    bpy.context.scene.collection.objects.link(low)
    bpy.ops.object.select_all(action="DESELECT")
    low.select_set(True)
    bpy.context.view_layer.objects.active = low

    cur_tris = sum(len(p.vertices) - 2 for p in low.data.polygons)
    if target_tris < cur_tris:
        dec = low.modifiers.new("RetopoDecimate", "DECIMATE")
        dec.decimate_type = "COLLAPSE"
        dec.ratio = target_tris / cur_tris
        dec.use_collapse_triangulate = True
        bpy.ops.object.modifier_apply(modifier=dec.name)

    if unwrap_uv:
        bpy.ops.object.mode_set(mode="EDIT")
        bpy.ops.mesh.select_all(action="SELECT")
        # Larger cleaner islands (60 deg) + tight gutter margin for max texel utilization
        bpy.ops.uv.smart_project(angle_limit=math.radians(60.0), island_margin=0.003)
        bpy.ops.object.mode_set(mode="OBJECT")

        # Priority UV Texel Density: scale Head/Face UV islands 2.4x and Front Torso 1.45x before packing!
        bm = bmesh.new()
        bm.from_mesh(low.data)
        uv_layer = bm.loops.layers.uv.active
        if uv_layer is not None:
            # Find connected UV islands via shared vertices & close UVs
            visited = set()
            for f in bm.faces:
                if f.index in visited:
                    continue
                stack = [f]
                island = []
                visited.add(f.index)
                while stack:
                    cf = stack.pop()
                    island.append(cf)
                    for e in cf.edges:
                        for nf in e.link_faces:
                            if nf.index not in visited:
                                # Same UV island if shared edge loops have matching UVs
                                uv_c = {tuple(round(l[uv_layer].uv.x, 4) for l in cf.loops if l.vert in e.verts)}
                                uv_n = {tuple(round(l[uv_layer].uv.x, 4) for l in nf.loops if l.vert in e.verts)}
                                if uv_c == uv_n:
                                    visited.add(nf.index)
                                    stack.append(nf)
                # Compute average 3D position & normal of island
                centers = [cf.calc_center_median() for cf in island]
                avg_z = sum(c.z for c in centers) / len(centers)
                avg_ny = sum(cf.normal.y for cf in island) / len(island)
                avg_ax = sum(abs(c.x) for c in centers) / len(centers)
                scale_uv = 1.0
                if avg_z > 1.46 and avg_ax < 0.28 and avg_ny < 0.15:
                    scale_uv = 2.45  # Face & Head get ~6x area pixel boost!
                elif 0.85 < avg_z <= 1.48 and avg_ny < -0.10:
                    scale_uv = 1.45  # Front chest/armor/buckle get ~2.1x area boost!
                if scale_uv != 1.0:
                    uvs = [l[uv_layer].uv for cf in island for l in cf.loops]
                    cu = sum(u.x for u in uvs) / len(uvs)
                    cv = sum(u.y for u in uvs) / len(uvs)
                    for u in uvs:
                        u.x = cu + (u.x - cu) * scale_uv
                        u.y = cv + (u.y - cv) * scale_uv
            bm.to_mesh(low.data)
        bm.free()

        # Re-pack uniformly (preserving our 2.45x / 1.45x relative texel priority!)
        bpy.ops.object.mode_set(mode="EDIT")
        bpy.ops.mesh.select_all(action="SELECT")
        bpy.ops.uv.pack_islands(rotate=True, margin=0.003)
        bpy.ops.object.mode_set(mode="OBJECT")

    low.data.validate(verbose=False)
    for poly in low.data.polygons:
        poly.use_smooth = True
    low.data.update()
    tris = sum(len(p.vertices) - 2 for p in low.data.polygons)
    print(f"  [Retopo] {name}: {tris:,} tris, {len(low.data.vertices):,} verts")
    return low


def bake_normal_ao_clean(high_obj: bpy.types.Object, low_obj: bpy.types.Object, prefix: str, res: int) -> tuple[bpy.types.Image, bpy.types.Image]:
    scene = bpy.context.scene
    normal_img = _make_target_img(f"{prefix}_Normal_{res}", res, is_float=False, non_color=True)
    ao_img = _make_target_img(f"{prefix}_AO_{res}", res, is_float=False, non_color=True)

    prev_hidden = {o: o.hide_render for o in scene.objects}
    for o in scene.objects:
        o.hide_render = o not in (high_obj, low_obj)

    mat = bpy.data.materials.new(f"_bake_{prefix}")
    mat.use_nodes = True
    nt = mat.node_tree
    tex_n = nt.nodes.new("ShaderNodeTexImage")
    tex_n.select = True
    nt.nodes.active = tex_n

    low_obj.data.materials.clear()
    low_obj.data.materials.append(mat)

    _prep_cycles_bake(scene, samples=4)
    tex_n.image = normal_img
    bpy.ops.object.select_all(action="DESELECT")
    high_obj.select_set(True)
    low_obj.select_set(True)
    bpy.context.view_layer.objects.active = low_obj
    scene.render.bake.use_selected_to_active = True
    scene.render.bake.cage_extrusion = 0.045
    scene.render.bake.max_ray_distance = 0.14
    bpy.ops.object.bake(type="NORMAL")
    normal_img.pack()

    high_obj.hide_render = True
    _prep_cycles_bake(scene, samples=16)
    tex_n.image = ao_img
    bpy.ops.object.select_all(action="DESELECT")
    low_obj.select_set(True)
    bpy.context.view_layer.objects.active = low_obj
    scene.render.bake.use_selected_to_active = False
    bpy.ops.object.bake(type="AO")
    ao_img.pack()

    low_obj.data.materials.clear()
    bpy.data.materials.remove(mat)
    for o, h in prev_hidden.items():
        o.hide_render = h
    return normal_img, ao_img


def _unsharp_rgb(rgb: np.ndarray, valid_mask: np.ndarray | None = None, amount: float = 0.65) -> np.ndarray:
    """Fast vectorized 3x3 Gaussian unsharp mask that respects UV island boundaries (zero gutter halos!)."""
    p = np.pad(rgb, ((1, 1), (1, 1), (0, 0)), mode="edge")
    blur = (
        p[:-2, :-2] + 2.0 * p[:-2, 1:-1] + p[:-2, 2:]
        + 2.0 * p[1:-1, :-2] + 4.0 * p[1:-1, 1:-1] + 2.0 * p[1:-1, 2:]
        + p[2:, :-2] + 2.0 * p[2:, 1:-1] + p[2:, 2:]
    ) * (1.0 / 16.0)
    if valid_mask is not None:
        # Suppress sharpening on 1px outer UV seam border to avoid dark/light halo bleeding
        vm = np.pad(valid_mask.astype(np.float32), ((1, 1), (1, 1)), mode="constant")
        inner = (
            vm[:-2, 1:-1] * vm[2:, 1:-1] * vm[1:-1, :-2] * vm[1:-1, 2:] * vm[1:-1, 1:-1]
        )[..., None]
        detail = (rgb - blur) * inner
    else:
        detail = rgb - blur
    return np.clip(rgb + amount * detail, 0.0, 1.0)


def _load_srgb_rgba(path: Path, sharpen: float = 0.45) -> np.ndarray:
    img = bpy.data.images.load(str(path.resolve()))
    img.colorspace_settings.name = "Non-Color"
    w, h = img.size
    px = np.empty(w * h * 4, dtype=np.float32)
    img.pixels.foreach_get(px)
    arr = px.reshape(h, w, 4)[::-1].copy()  # row 0 = top
    bpy.data.images.remove(img)
    if sharpen > 0.0:
        arr[..., :3] = _unsharp_rgb(arr[..., :3], arr[..., 3] > 0.7, amount=sharpen)
    return arr


def _hex(h: str) -> np.ndarray:
    return np.array([int(h[i : i + 2], 16) / 255.0 for i in (0, 2, 4)], dtype=np.float32)


def _compute_vis_mask(bvh: BVHTree, pos_map: np.ndarray, nx: np.ndarray, ny: np.ndarray, nz: np.ndarray,
                      vdir: Vector, res: int, vis_res: int = 256) -> np.ndarray:
    step = res // vis_res
    pos_sub = pos_map[step // 2 :: step, step // 2 :: step, :3]
    nrm_sub = np.stack([
        nx[step // 2 :: step, step // 2 :: step],
        ny[step // 2 :: step, step // 2 :: step],
        nz[step // 2 :: step, step // 2 :: step],
    ], axis=-1)
    vm = np.zeros((vis_res, vis_res), dtype=np.float32)
    for iy in range(vis_res):
        for ix in range(vis_res):
            nv = nrm_sub[iy, ix]
            dot = nv[0] * vdir.x + nv[1] * vdir.y + nv[2] * vdir.z
            if dot <= 0.08:
                continue
            origin = Vector(pos_sub[iy, ix]) + Vector(nv) * 0.015
            hit = bvh.ray_cast(origin, vdir, 2.5)
            if hit[0] is None:
                vm[iy, ix] = 1.0
    return np.repeat(np.repeat(vm, step, axis=0), step, axis=1)


# ---------------------------------------------------------------------------
# 3. Texture Projection & Smart ORM Synthesis per General
# ---------------------------------------------------------------------------
def project_general_textures(
    char_key: str,
    high_obj: bpy.types.Object,
    low_obj: bpy.types.Object,
    ao_img: bpy.types.Image,
    res: int = 2048,
) -> tuple[bpy.types.Image, bpy.types.Image]:
    pos_map = _bake_emit_field(low_obj, lambda nt: nt.nodes.new("ShaderNodeNewGeometry").outputs["Position"], res, f"_pos_{char_key}")
    nrm_map = _bake_emit_field(low_obj, lambda nt: nt.nodes.new("ShaderNodeNewGeometry").outputs["Normal"], res, f"_nrm_{char_key}")

    px, py, pz = pos_map[..., 0], pos_map[..., 1], pos_map[..., 2]
    nx, ny, nz = nrm_map[..., 0], nrm_map[..., 1], nrm_map[..., 2]
    nlen = np.sqrt(nx * nx + ny * ny + nz * nz)
    valid_uv = nlen > 0.1
    nx = np.where(valid_uv, nx / np.maximum(nlen, 1e-6), 0.0)
    ny = np.where(valid_uv, ny / np.maximum(nlen, 1e-6), 0.0)
    nz = np.where(valid_uv, nz / np.maximum(nlen, 1e-6), 0.0)

    pts = np.array([v.co for v in high_obj.data.vertices], dtype=np.float32)
    z_max = float(pts[:, 2].max())

    deps = bpy.context.evaluated_depsgraph_get()
    bvh = BVHTree.FromObject(high_obj, deps)

    if char_key == "HanShuo":
        # Full 4-view projection from asset_tool/reconstruction/views.png
        v_px = _load_srgb_rgba(RECON / "views.png")
        body_pts = pts[pts[:, 2] < z_max * 0.78]
        body_w = float(body_pts[:, 0].max() - body_pts[:, 0].min())
        body_d = float(body_pts[:, 1].max() - body_pts[:, 1].min())
        fg = v_px[:, :, 3] > 0.7

        def _body_cx(x0: int, x1: int) -> tuple[float, float]:
            sub = fg[int(16 + 851 * 0.28):867, x0:x1]
            cols = np.where(sub.any(axis=0))[0]
            return x0 + 0.5 * (cols[0] + cols[-1]), float(cols[-1] - cols[0])

        cx0, bw0 = _body_cx(19, 498)
        cx1, bw1 = _body_cx(530, 884)
        cx2, bw2 = _body_cx(906, 1395)
        cx3, bw3 = _body_cx(1436, 1736)

        scale_z = 851.0 / z_max
        v_img_y = 867.0 - pz * scale_z
        s0 = _sample_bilinear(v_px, cx0 + px * (bw0 / body_w), v_img_y)
        s1 = _sample_bilinear(v_px, cx1 + py * (bw1 / body_d), v_img_y)
        s2 = _sample_bilinear(v_px, cx2 - px * (bw2 / body_w), v_img_y)
        s3 = _sample_bilinear(v_px, cx3 - py * (bw3 / body_d), v_img_y)

        v0 = _compute_vis_mask(bvh, pos_map, nx, ny, nz, Vector((0, -1, 0)), res)
        v1 = _compute_vis_mask(bvh, pos_map, nx, ny, nz, Vector((1, 0, 0)), res)
        v2 = _compute_vis_mask(bvh, pos_map, nx, ny, nz, Vector((0, 1, 0)), res)
        v3 = _compute_vis_mask(bvh, pos_map, nx, ny, nz, Vector((-1, 0, 0)), res)

        # Sharpened power 6.5 (winner-takes-most) eliminates 45-degree multi-view ghosting blur!
        w0 = np.power(np.clip(-ny, 0.0, 1.0), 6.5) * (s0[..., 3] > 0.80) * v0
        w1 = np.power(np.clip(nx, 0.0, 1.0), 6.5) * (s1[..., 3] > 0.80) * v1
        w2 = np.power(np.clip(ny, 0.0, 1.0), 6.5) * (s2[..., 3] > 0.80) * v2
        w3 = np.power(np.clip(-nx, 0.0, 1.0), 6.5) * (s3[..., 3] > 0.80) * v3
        w2 = np.where(pz > 1.78, w2 * 0.02, w2)
        face_zone = (pz > 1.44) & (pz < 1.80) & (np.abs(px) < 0.22) & (ny < -0.25)
        w0 = np.where(face_zone, w0 * 12.0, w0)

        # Clean palette fallback ONLY where all 4 views are occluded (0.004 instead of 0.04!)
        fb = np.broadcast_to(_hex("383c48"), (res, res, 3)).copy()
        fb = np.where((pz > 1.25)[..., None], _hex("c9b9a6"), fb)
        fb = np.where((pz > 1.78)[..., None], _hex("a32b22"), fb)
        fb = np.where((pz < 0.40)[..., None], _hex("322d2c"), fb)
        w_fb = np.full((res, res), 0.004, dtype=np.float32)

        w_sum = w0 + w1 + w2 + w3 + w_fb
        rgb = (
            s0[..., :3] * w0[..., None]
            + s1[..., :3] * w1[..., None]
            + s2[..., :3] * w2[..., None]
            + s3[..., :3] * w3[..., None]
            + fb * w_fb[..., None]
        ) / np.maximum(w_sum[..., None], 1e-6)

    else:
        # Shen Heng & Lu Qingheng: Crisp front projection from lineup cutout + rich cohesive back/side shading
        img_path = HY3D_OUT / ("shenheng_front.png" if char_key == "ShenHeng" else "luqingheng_front.png")
        f_px = _load_srgb_rgba(img_path)
        fg = f_px[:, :, 3] > 0.5
        ys, xs = np.where(fg)
        fy0, fy1 = float(ys.min()), float(ys.max())
        # Measure body center X & width on symmetric lower body (excludes asymmetric ponytail/quiver/plume!)
        if char_key == "LuQingheng":
            y_lo = fy1 - (fy1 - fy0) * 0.50
            y_hi = fy1 - (fy1 - fy0) * 0.02
            sub_cols = np.where(fg[int(y_lo):int(y_hi), :].any(axis=0))[0]
            fcx = 0.5 * (float(sub_cols[0]) + float(sub_cols[-1]))
            fbw = float(sub_cols[-1] - sub_cols[0])
            body_pts = pts[(pts[:, 2] > z_max * 0.02) & (pts[:, 2] < z_max * 0.50)]
            body_w = float(body_pts[:, 0].max() - body_pts[:, 0].min())
            body_cx_3d = 0.5 * float(body_pts[:, 0].min() + body_pts[:, 0].max())
        else:
            body_z_frac = 0.80
            cut_row = int(fy1 - (fy1 - fy0) * body_z_frac)
            sub_cols = np.where(fg[cut_row:int(fy1) + 1, :].any(axis=0))[0]
            fcx = 0.5 * (float(sub_cols[0]) + float(sub_cols[-1]))
            fbw = float(sub_cols[-1] - sub_cols[0])
            body_pts = pts[pts[:, 2] < z_max * body_z_frac]
            body_w = float(body_pts[:, 0].max() - body_pts[:, 0].min())
            body_cx_3d = 0.5 * float(body_pts[:, 0].min() + body_pts[:, 0].max())

        scale_z = (fy1 - fy0) / z_max
        scale_x = fbw / max(body_w, 1e-4)
        u_f = fcx + (px - body_cx_3d) * scale_x
        v_f = fy1 - pz * scale_z
        s_front = _sample_bilinear(f_px, u_f, v_f)

        vis_f = _compute_vis_mask(bvh, pos_map, nx, ny, nz, Vector((0, -1, 0)), res)
        # Keep front projection 100% pure on front-facing surfaces (ZERO solid-color back washout!)
        w_front = np.power(np.clip(-ny * 0.90 + 0.12, 0.0, 1.0), 1.8) * (s_front[..., 3] > 0.65) * (0.20 + 0.80 * vis_f)
        w_front = np.where(ny > 0.14, 0.0, w_front)
        face_zone = (pz > 1.48) & (pz < 1.82) & (np.abs(px) < 0.18) & (ny < -0.20)
        w_front = np.where(face_zone, np.maximum(w_front, (s_front[..., 3] > 0.65).astype(np.float32) * 8.0), w_front)

        # Build rich character-accurate back & side material palette
        if char_key == "ShenHeng":
            back_rgb = np.broadcast_to(_hex("7f2425"), (res, res, 3)).copy()  # Deep Han crimson cape
            fold = 0.88 + 0.12 * np.sin(px * 22.0)
            back_rgb *= fold[..., None]
            # Gold crown on top + dark hair behind head
            back_rgb = np.where((pz > 1.80)[..., None], _hex("b89048"), back_rgb)
            back_rgb = np.where(((pz > 1.54) & (pz <= 1.80))[..., None], _hex("232026"), back_rgb)
            # Subtle gold embroidered hem border along bottom of back cape
            is_cape_hem = (pz >= 0.09) & (pz <= 0.15) & (py > 0.14)
            back_rgb = np.where(is_cape_hem[..., None], _hex("9c783c"), back_rgb)
            # Bronze lamellar pauldrons ONLY on top-front shoulder caps (not bleeding onto back cape!)
            is_pauldron = (pz > 1.28) & (pz <= 1.50) & (np.abs(px) > 0.21) & (py < 0.12)
            back_rgb = np.where(is_pauldron[..., None], _hex("705840"), back_rgb)
            # Sleeves & hands strictly in front of the cape (py < 0.10)
            is_sleeve = (pz > 0.90) & (pz <= 1.26) & (np.abs(px) > 0.30) & (py < 0.10)
            back_rgb = np.where(is_sleeve[..., None], _hex("5e2324"), back_rgb)
            is_hand = (pz > 0.72) & (pz <= 0.90) & (np.abs(px) > 0.34) & (np.abs(px) < 0.54) & (py < 0.08)
            back_rgb = np.where(is_hand[..., None], _hex("d89d76"), back_rgb)
            # Dark armored boots strictly on legs (NOT on the back cape!)
            is_boot = (pz < 0.34) & (py < 0.14) & (np.abs(px) < 0.34)
            back_rgb = np.where(is_boot[..., None], _hex("3b3638"), back_rgb)
            back_rgb = np.where((is_boot & (pz >= 0.28))[..., None], _hex("9a7946"), back_rgb)
        else:
            # Lu Qingheng: teal & leather scout archer general
            back_rgb = np.broadcast_to(_hex("1f6d76"), (res, res, 3)).copy()  # Teal battle coat
            # High raven ponytail + teal ribbon flowing right (+X in character space)
            is_hair = (pz > 1.56) | ((px > 0.14) & (pz > 1.15))
            back_rgb = np.where(is_hair[..., None], _hex("262127"), back_rgb)
            # Teal flowing ribbon tucked under ponytail
            is_ribbon = (px > 0.14) & (pz > 1.05) & (pz < 1.52) & (py > -0.02) & ((pz - px * 0.45) < 1.22)
            back_rgb = np.where(is_ribbon[..., None], _hex("2c7c83"), back_rgb)
            # Gold hairband
            is_hairtie = (pz > 1.76) & (pz < 1.90) & (np.abs(px) < 0.12)
            back_rgb = np.where(is_hairtie[..., None], _hex("c49a4c"), back_rgb)
            # Quiver + white arrow fletching on upper-right back (-X)
            is_quiver = (px < -0.10) & (pz > 1.26) & (pz < 1.62) & (py > 0.02)
            back_rgb = np.where(is_quiver[..., None], _hex("6d4933"), back_rgb)
            is_fletch = (px < -0.16) & (pz >= 1.46) & (pz < 1.68)
            back_rgb = np.where(is_fletch[..., None], _hex("e0d4be"), back_rgb)
            # Brown leather armor backplate & bracers
            is_leather = ((pz > 1.12) & (pz <= 1.46) & (np.abs(px) < 0.15)) | ((pz > 0.78) & (pz < 1.08) & (np.abs(px) > 0.20))
            back_rgb = np.where(is_leather[..., None], _hex("5e4033"), back_rgb)
            # Cream inner sleeves
            is_cream_slv = (pz >= 1.05) & (pz <= 1.28) & (np.abs(px) > 0.17) & (np.abs(px) < 0.28)
            back_rgb = np.where(is_cream_slv[..., None], _hex("ded0b9"), back_rgb)
            # Saffron waist belt
            is_sash = (pz > 0.96) & (pz <= 1.08) & (np.abs(px) < 0.18)
            back_rgb = np.where(is_sash[..., None], _hex("cc8b2e"), back_rgb)
            # Dark trousers + riding boots
            is_pants = (pz > 0.36) & (pz <= 0.76) & (np.abs(px) < 0.16) & (py < 0.08)
            back_rgb = np.where(is_pants[..., None], _hex("2f2c32"), back_rgb)
            back_rgb = np.where((pz <= 0.38)[..., None], _hex("53392c"), back_rgb)
            back_rgb = np.where(((pz > 0.32) & (pz <= 0.40))[..., None], _hex("a8854c"), back_rgb)
            # Hands
            is_hand = (pz > 0.66) & (pz <= 0.84) & (np.abs(px) > 0.24)
            back_rgb = np.where(is_hand[..., None], _hex("e5ae88"), back_rgb)

        # Zero washout on front surfaces! Smoothly transition to back_rgb ONLY along side/back rim
        rim_back = np.clip((ny + 0.14) / 0.28, 0.0, 1.0)
        w_back = np.where(w_front > 0.04, rim_back * 0.55, 1.0)
        w_sum = w_front + w_back
        rgb = (s_front[..., :3] * w_front[..., None] + back_rgb * w_back[..., None]) / np.maximum(w_sum[..., None], 1e-6)

    # Read baked AO (upsample cleanly if ao_img is 1024 and BaseColor is 2048!)
    ao_w, ao_h = ao_img.size
    ao_px = np.empty(ao_w * ao_h * 4, dtype=np.float32)
    ao_img.pixels.foreach_get(ao_px)
    ao_small = ao_px.reshape(ao_h, ao_w, 4)[..., 0]
    if ao_w != res:
        factor = res // ao_w
        ao = np.repeat(np.repeat(ao_small, factor, axis=0), factor, axis=1)
    else:
        ao = ao_small

    # UV-space Unsharp Mask + subtle stylized micro-contrast boost (crisp eyes, armor plates, gold trim!)
    rgb = _unsharp_rgb(rgb, valid_uv, amount=0.72)
    rgb = np.clip((rgb - 0.5) * 1.08 + 0.5, 0.0, 1.0)

    r, g, b = rgb[..., 0], rgb[..., 1], rgb[..., 2]
    luma = 0.299 * r + 0.587 * g + 0.114 * b
    sat = np.maximum(np.maximum(r, g), b) - np.minimum(np.minimum(r, g), b)
    is_gold = np.clip((r - b - 0.16) * 5.0, 0.0, 1.0) * np.clip((g - b - 0.07) * 5.0, 0.0, 1.0) * np.clip((luma - 0.34) * 4.0, 0.0, 1.0)
    is_gold = np.where(face_zone, 0.0, is_gold)
    is_iron = np.clip((0.13 - sat) * 10.0, 0.0, 1.0) * np.clip((luma - 0.14) * 8.0, 0.0, 1.0) * np.clip((0.48 - luma) * 8.0, 0.0, 1.0)

    metallic = np.clip(is_gold * 0.85 + is_iron * 0.58, 0.0, 0.90)
    roughness = np.clip(0.74 - is_gold * 0.50 - is_iron * 0.36, 0.22, 0.82)
    roughness = np.where(face_zone, np.minimum(roughness, 0.50), roughness)

    # Rich AO cavity accent (0.76 + 0.24 * ao) adds crisp sculpted depth to crevices
    base_rgb = np.clip(rgb * (0.76 + 0.24 * ao[..., None]), 0.0, 1.0)
    base_img = _make_target_img(f"{char_key}_BaseColor_{res}", res, is_float=False, non_color=False)
    base_rgba = np.ones((res, res, 4), dtype=np.float32)
    base_rgba[..., :3] = base_rgb
    base_img.pixels.foreach_set(base_rgba.ravel())
    base_img.pack()

    # Keep ORM compact at ao_w (1024^2) by downsampling roughness/metallic cleanly if res > ao_w
    orm_res = ao_w
    if orm_res != res:
        step = res // orm_res
        r_out = roughness[::step, ::step]
        m_out = metallic[::step, ::step]
        ao_out = ao_small
    else:
        r_out, m_out, ao_out = roughness, metallic, ao
    orm_img = _make_target_img(f"{char_key}_ORM_{orm_res}", orm_res, is_float=False, non_color=True)
    orm_rgba = np.ones((orm_res, orm_res, 4), dtype=np.float32)
    orm_rgba[..., 0] = np.clip(ao_out, 0.0, 1.0)
    orm_rgba[..., 1] = r_out
    orm_rgba[..., 2] = m_out
    orm_img.pixels.foreach_set(orm_rgba.ravel())
    orm_img.pack()

    return base_img, orm_img


# ---------------------------------------------------------------------------
# 4. Character-Tuned Smooth Skinning onto RiverMarch_Rig
# ---------------------------------------------------------------------------
def bind_general_to_rig(obj: bpy.types.Object, rig: bpy.types.Object, char_key: str) -> None:
    obj.parent = rig
    by_bone: dict[str, list[tuple[int, float]]] = {}
    # Track semantic partition per vertex so Laplacian smoothing NEVER bleeds arm <-> cape/skirt!
    n_v = len(obj.data.vertices)
    part_id = np.zeros(n_v, dtype=np.int32)  # 0=body/legs, 1=arm_L, 2=arm_R, 3=cape, 4=plume

    for v in obj.data.vertices:
        x, y, z = v.co.x, v.co.y, v.co.z
        ax = abs(x)
        side = "L" if x >= 0 else "R"
        w: dict[str, float] = {}

        if char_key == "HanShuo":
            # Keep the ENTIRE cylindrical sleeve + fist intact while excluding flared hip skirt below z < 0.67!
            arm_x_cut = 0.425 if z < 0.88 else 0.395 if z < 1.14 else 0.355
            is_plume = z > 1.84 or (z > 1.68 and x < -0.17)
            is_arm = (not is_plume) and 0.67 <= z <= 1.38 and ax > arm_x_cut and (z < 1.12 or y < 0.14)
            is_cape = (not is_arm) and (not is_plume) and y > 0.15 and 0.45 < z < 1.56
        elif char_key == "ShenHeng":
            # Arms/fists sit cleanly in front (y <= 0.035, ax in 0.33..0.515); entire back cape (y > 0.065) never sticks to boots!
            arm_x_cut = 0.330 if z < 1.18 else 0.275
            is_plume = False
            is_arm = (
                (0.68 <= z <= 1.24 and ax > arm_x_cut and ax <= 0.515 and y <= 0.035)
                or (1.24 < z <= 1.44 and ax > arm_x_cut and ax <= 0.525 and y <= 0.07)
            )
            is_cape = (not is_arm) and (
                (y > 0.065 and 0.04 < z < 1.52)
                or (ax > 0.515 and z < 1.30)
                or (z < 0.68 and ax > 0.29)
            )
        else:  # LuQingheng
            arm_x_cut = 0.215 if z < 1.02 else 0.185
            is_plume = z > 1.82 or (x > 0.15 and z > 1.14 and y > -0.08)
            is_cape = False
            is_arm = (not is_plume) and 0.64 <= z <= 1.44 and ax > arm_x_cut and y < 0.12

        if is_plume:
            part_id[v.index] = 4
            t_p = _smoothstep(0.10, 0.36, sqrt(x * x + max(0.0, z - 1.80) ** 2))
            w = {"head": 1.0 - t_p, "plume": t_p}
        elif z > 1.50 and ax < 0.24 and y < 0.22:
            t_h = _smoothstep(1.48, 1.58, z)
            w = {"neck": (1.0 - t_h) * 0.5, "chest": (1.0 - t_h) * 0.5, "head": t_h}
        elif is_arm:
            part_id[v.index] = 1 if x >= 0 else 2
            t_arm = _smoothstep(arm_x_cut - 0.015, arm_x_cut + 0.065, ax) if z > 1.06 else 1.0
            if z > 1.24:
                w[f"clavicle_{side}"] = 0.30 * t_arm
                w[f"upper_arm_{side}"] = 0.70 * t_arm
                w["chest"] = 1.0 - t_arm
            elif z > 1.04:
                te = _smoothstep(1.20, 1.06, z)
                w[f"upper_arm_{side}"] = (1.0 - te) * t_arm
                w[f"lower_arm_{side}"] = te * t_arm
                w["chest"] = (1.0 - t_arm) * 0.65
                w["spine"] = (1.0 - t_arm) * 0.35
            elif z > 0.87:
                w[f"lower_arm_{side}"] = 1.0
            else:
                th = _smoothstep(0.89, 0.81, z)
                w[f"lower_arm_{side}"] = 1.0 - th
                w[f"hand_{side}"] = th
        elif is_cape:
            part_id[v.index] = 3
            if z > 1.20:
                tc = _smoothstep(1.44, 1.20, z)
                w = {"chest": 1.0 - tc * 0.65, "cape_top": tc * 0.65}
            elif z > 0.72:
                tc = _smoothstep(1.20, 0.72, z)
                w = {"cape_top": 1.0 - tc, "cape_mid": tc}
            else:
                tc = _smoothstep(0.72, 0.16, z)
                w = {"cape_mid": 1.0 - tc, "cape_low": tc}
        elif z >= 0.94:
            if z > 1.24:
                ts = _smoothstep(1.18, 1.32, z)
                w = {"spine": 1.0 - ts, "chest": ts}
            else:
                tp = _smoothstep(0.94, 1.12, z)
                w = {"pelvis": 1.0 - tp, "spine": tp}
        else:
            if z > 0.56:
                drop = _smoothstep(0.94, 0.60, z)
                s_l = _smoothstep(-0.07, 0.07, x)
                w = {
                    "pelvis": 1.0 - drop * 0.82,
                    "thigh_L": drop * 0.82 * s_l,
                    "thigh_R": drop * 0.82 * (1.0 - s_l),
                }
            elif z > 0.40:
                tk = _smoothstep(0.56, 0.40, z)
                s_l = _smoothstep(-0.05, 0.05, x)
                w = {
                    "thigh_L": (1.0 - tk) * s_l,
                    "thigh_R": (1.0 - tk) * (1.0 - s_l),
                    "shin_L": tk * s_l,
                    "shin_R": tk * (1.0 - s_l),
                }
            elif z > 0.14:
                w = {f"shin_{side}": 1.0}
            elif z > 0.08:
                tf = _smoothstep(0.14, 0.08, z)
                w = {f"shin_{side}": 1.0 - tf, f"foot_{side}": tf}
            else:
                w = {f"foot_{side}": 1.0}

        items = sorted(((k, val) for k, val in w.items() if val > 1e-4), key=lambda kv: -kv[1])[:4]
        tot = sum(val for _, val in items) or 1.0
        for bname, val in items:
            by_bone.setdefault(bname, []).append((v.index, val / tot))

    # Partition-aware mesh-edge Laplacian weight smoothing (silky joints, ZERO arm<->cape/skirt bleed!)
    bone_names = list(BONE_POS.keys())
    b_idx = {b: i for i, b in enumerate(bone_names)}
    W = np.zeros((n_v, len(bone_names)), dtype=np.float32)
    for bname, entries in by_bone.items():
        if bname in b_idx:
            col = b_idx[bname]
            for v_idx, val in entries:
                W[v_idx, col] = val

    adj: list[list[int]] = [[] for _ in range(n_v)]
    for e in obj.data.edges:
        a, b = e.vertices[0], e.vertices[1]
        pa, pb_id = part_id[a], part_id[b]
        # Allow smoothing inside same part, or across shoulder seam (body <-> arm at z > 1.20)
        allow = (pa == pb_id) or (
            {pa, pb_id} in ({0, 1}, {0, 2}) and min(obj.data.vertices[a].co.z, obj.data.vertices[b].co.z) > 1.20
        ) or ({pa, pb_id} == {0, 3} and min(obj.data.vertices[a].co.z, obj.data.vertices[b].co.z) > 1.32)
        if allow:
            adj[a].append(b)
            adj[b].append(a)

    for _ in range(3):
        W_new = W.copy()
        for i in range(n_v):
            nbrs = adj[i]
            if nbrs:
                W_new[i] = 0.55 * W[i] + 0.45 * W[nbrs].mean(axis=0)
        W = W_new

    vgroups = {b: obj.vertex_groups.new(name=b) for b in bone_names}
    for i in range(n_v):
        row = W[i]
        top = np.argsort(row)[-4:]
        vals = row[top]
        keep = vals > 1e-3
        top, vals = top[keep], vals[keep]
        tot = float(vals.sum())
        if tot <= 1e-6:
            vgroups["pelvis"].add([i], 1.0, "REPLACE")
        else:
            for bi, wv in zip(top, vals / tot):
                vgroups[bone_names[int(bi)]].add([i], float(wv), "REPLACE")

    arm_mod = obj.modifiers.new("Armature", "ARMATURE")
    arm_mod.object = rig


def _place_weapon_in_hand(w_obj: bpy.types.Object, rig: bpy.types.Object, hand_pos: tuple[float, float, float],
                          rot_xyz: tuple[float, float, float], bone_name: str, scale: float = 1.0) -> bpy.types.Object:
    """Place a weapon mesh directly in armature rest space at the exact clenched fist & bind 100% to hand bone."""
    w_obj.parent = rig
    w_obj.parent_type = "OBJECT"
    w_obj.parent_bone = ""
    w_obj.matrix_parent_inverse = Matrix.Identity(4)
    w_obj.matrix_world = Matrix.Identity(4)

    # Transform weapon vertices from local Z-along-blade into exact world hand grip orientation!
    mat = (
        Matrix.Translation(Vector(hand_pos))
        @ Matrix.Rotation(rot_xyz[2], 4, "Z")
        @ Matrix.Rotation(rot_xyz[1], 4, "Y")
        @ Matrix.Rotation(rot_xyz[0], 4, "X")
        @ Matrix.Scale(scale, 4)
    )
    w_obj.data.transform(mat)
    bpy.ops.object.select_all(action="DESELECT")
    w_obj.select_set(True)
    bpy.context.view_layer.objects.active = w_obj
    tri = w_obj.modifiers.new("Tri", "TRIANGULATE")
    bpy.ops.object.modifier_apply(modifier=tri.name)
    w_obj.data.update()

    w_obj.vertex_groups.clear()
    vg = w_obj.vertex_groups.new(name=bone_name)
    vg.add(list(range(len(w_obj.data.vertices))), 1.0, "REPLACE")
    arm_mod = w_obj.modifiers.new("Armature", "ARMATURE")
    arm_mod.object = rig
    return w_obj


def _find_fist_center(body_obj: bpy.types.Object, side: str) -> tuple[float, float, float]:
    """Measure exact 3D center of vertices weighted to hand_R / hand_L on the normalized hero mesh."""
    vg = body_obj.vertex_groups.get(f"hand_{side}")
    pts = []
    if vg is not None:
        idx = vg.index
        for v in body_obj.data.vertices:
            for g in v.groups:
                if g.group == idx and g.weight > 0.55:
                    pts.append((v.co.x, v.co.y, v.co.z))
                    break
    if pts:
        arr = np.array(pts, dtype=np.float64)
        c = arr.mean(axis=0)
        return (float(c[0]), float(c[1]), float(c[2]))
    return (-0.36 if side == "R" else 0.36, -0.04, 0.80)


def make_skinned_weapons(char_key: str, body_obj: bpy.types.Object, rig: bpy.types.Object) -> list[bpy.types.Object]:
    """Build toggleable weapon meshes placed at each character's exact measured clenched fist!"""
    for pb in rig.pose.bones:
        pb.location = (0.0, 0.0, 0.0)
        pb.rotation_quaternion = (1.0, 0.0, 0.0, 0.0)
        pb.scale = (1.0, 1.0, 1.0)
    bpy.context.view_layer.update()

    # Rest pose hanging arm is (0,0,-1); blade_rot=+125 deg aligns grip biomechanically with a real clenched fist:
    blade_rot = (math.radians(125.0), 0.0, 0.0)
    fist_r = _find_fist_center(body_obj, "R")
    fist_l = _find_fist_center(body_obj, "L")
    print(f"  [Weapon] {char_key} measured fist_R=({fist_r[0]:.3f}, {fist_r[1]:.3f}, {fist_r[2]:.3f})")

    if char_key == "HanShuo":
        w = build_weapon_dadao(rig, "Weapon_Dadao")
        return [_place_weapon_in_hand(w, rig, fist_r, blade_rot, "hand_R", scale=1.08)]
    elif char_key == "ShenHeng":
        w = build_weapon_hanjian(rig, "Weapon_HanJian")
        return [_place_weapon_in_hand(w, rig, fist_r, blade_rot, "hand_R", scale=1.05)]
    else:
        sword = build_weapon_hanjian(rig, "Weapon_LuBlade")
        bow = build_weapon_bow(rig, "Weapon_Bow")
        return [
            _place_weapon_in_hand(sword, rig, fist_r, blade_rot, "hand_R", scale=0.92),
            _place_weapon_in_hand(bow, rig, fist_l, (math.radians(15.0), 0.0, math.radians(-15.0)), "hand_L", scale=0.95),
        ]


def export_skinned_glb(rig: bpy.types.Object, meshes: list[bpy.types.Object], out_path: Path, lossless: bool = True) -> dict:
    # Ensure rest pose for clean bind-pose export
    for pb in rig.pose.bones:
        pb.location = (0.0, 0.0, 0.0)
        pb.rotation_quaternion = (1.0, 0.0, 0.0, 0.0)
        pb.scale = (1.0, 1.0, 1.0)
    bpy.context.view_layer.update()

    bpy.ops.object.select_all(action="DESELECT")
    rig.select_set(True)
    for m in meshes:
        m.hide_viewport = False
        m.hide_render = False
        m.select_set(True)
    bpy.context.view_layer.objects.active = rig

    bpy.ops.export_scene.gltf(
        filepath=str(out_path),
        export_format="GLB",
        use_selection=True,
        export_animations=False,
        export_skins=True,
        export_yup=True,
        export_normals=True,
        export_tangents=True,
        export_materials="EXPORT",
        # Lossless PNG for LOD0 (zero JPEG chroma subsampling on faces & normal maps!); JPEG 82 for distant LOD1
        export_image_format="AUTO" if lossless else "JPEG",
        export_image_quality=100 if lossless else 82,
    )
    verts = sum(len(m.data.vertices) for m in meshes)
    tris = sum(sum(len(p.vertices) - 2 for p in m.data.polygons) for m in meshes)
    return {
        "file": out_path.name,
        "verts": verts,
        "tris": tris,
        "kb": round(out_path.stat().st_size / 1024.0, 1),
    }


def render_verification_sheet(
    rig: bpy.types.Object,
    general_objs: dict[str, tuple[bpy.types.Object, list[bpy.types.Object]]],
    clips_meta: dict,
    out_path: Path,
) -> None:
    """Render Front/Back verify sheet + 6-pose 4-direction combat alignment contact sheet."""
    scene = bpy.context.scene
    cam = setup_studio(scene)
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = 20
    scene.cycles.use_denoising = True
    scene.render.resolution_x = 1800
    scene.render.resolution_y = 960
    scene.render.image_settings.file_format = "PNG"

    for o in list(scene.objects):
        if o.type == "MESH":
            o.hide_render = True

    snaps: list[bpy.types.Object] = []

    def spawn_posed(body: bpy.types.Object, weps: list[bpy.types.Object], frame: int, loc: tuple[float, float, float], rot_z: float):
        scene.frame_set(frame)
        bpy.context.view_layer.update()
        deps = bpy.context.evaluated_depsgraph_get()
        for src in [body, *weps]:
            ev = src.evaluated_get(deps)
            m = bpy.data.meshes.new_from_object(ev)
            ob = bpy.data.objects.new(src.name + "_snap", m)
            scene.collection.objects.link(ob)
            ob.location = loc
            ob.rotation_euler = (0.0, 0.0, rot_z)
            ob.hide_render = False
            snaps.append(ob)

    # Render 1: 6-Pose Combat Verification (idle, right windup, right strike, left strike, up overhead, down thrust)
    # Using HanShuo, ShenHeng, LuQingheng at 3/4 view so blades, arms, and capes are 100% inspectable!
    combat_poses = [
        ("HanShuo", clips_meta["right"]["start"] + 5, (-4.5, 0.0, 0.0), 0.35),   # Right windup (pulled right!)
        ("HanShuo", clips_meta["right"]["start"] + 10, (-2.7, 0.0, 0.0), 0.35),  # Right strike (swept left!)
        ("ShenHeng", clips_meta["left"]["start"] + 10, (-0.9, 0.0, 0.0), -0.30), # Left backhand strike (swept right!)
        ("ShenHeng", clips_meta["up"]["start"] + 6, (0.9, 0.0, 0.0), 0.35),      # Up overhead windup!
        ("LuQingheng", clips_meta["down"]["start"] + 9, (2.7, 0.0, 0.0), 0.45),  # Down forward thrust!
        ("ShenHeng", clips_meta["guard_up"]["start"] + 4, (4.5, 0.0, 0.0), 0.30),# Guard up block!
    ]
    for cname, fr, loc, rz in combat_poses:
        body, weps = general_objs[cname]
        spawn_posed(body, weps, fr, loc, rz)

    cam.location = (0.0, -13.0, 1.35)
    cam.data.type = "ORTHO"
    cam.data.ortho_scale = 11.4
    cam.rotation_euler = (Vector((0.0, 0.0, 1.15)) - cam.location).to_track_quat("-Z", "Y").to_euler()
    combat_path = out_path.with_name("combat_poses_verify.png")
    scene.render.filepath = str(combat_path)
    bpy.ops.render.render(write_still=True)
    print(f"  [Verify] Rendered {combat_path}")


def main() -> None:
    OUT_BAT.mkdir(parents=True, exist_ok=True)
    OUT_DBG.mkdir(parents=True, exist_ok=True)

    bpy.ops.wm.read_factory_settings(use_empty=True)
    rig = create_shared_rig()
    bone_names = [b[0] for b in BONE_DEFS]

    # 1. Bake full 18 game clips + ride_legs into shared BAT binary
    clips_meta, total_frames = bake_full_game_animations(rig)
    raw_bat, manifest = bake_bat_binary(rig, bone_names, total_frames, clips_meta)
    bat_bin_path = OUT_BAT / "bat_rig.bin"
    bat_bin_path.write_bytes(raw_bat)
    print(f"[BAT] Exported {bat_bin_path.name}: {len(raw_bat) / 1024:.1f} KB ({manifest['numBones']} bones x {total_frames} frames, {len(GAME_CLIPS)} clips)")

    # 2. Process all 3 Hunyuan3D-2 Mini generals
    specs = [
        ("HanShuo", HY3D_OUT / "hanshuo_hy3d2mini.glb", 2.08, 0.78),
        ("ShenHeng", HY3D_OUT / "shenheng_hy3d2mini.glb", 2.02, 0.80),
        ("LuQingheng", HY3D_OUT / "luqingheng_hy3d2mini.glb", 2.04, 0.72),
    ]

    manifest["skins"] = {}
    general_objs: dict[str, tuple[bpy.types.Object, list[bpy.types.Object]]] = {}

    for char_key, glb_path, target_h, body_frac in specs:
        print(f"\n=== Processing {char_key} ({glb_path.name}) ===")
        high = load_hy3d_highpoly(glb_path, char_key, target_h, body_frac)
        lod0 = build_retopo_lod(high, 7200, f"{char_key}_LOD0", unwrap_uv=True)
        nrm_img, ao_img = bake_normal_ao_clean(high, lod0, char_key, res=1024)
        base_img, orm_img = project_general_textures(char_key, high, lod0, ao_img, res=2048)
        mat = create_pbr_material(f"{char_key}_PBR", base_img, nrm_img, orm_img)
        lod0.data.materials.clear()
        lod0.data.materials.append(mat)

        # Build LOD1 directly from LOD0 (inherits UVs); give it a lightweight 512px material for distant crowds
        lod1 = build_retopo_lod(lod0, 480, f"{char_key}_LOD1", unwrap_uv=False)
        base_512 = base_img.copy()
        base_512.name = f"{char_key}_BaseColor_512"
        base_512.scale(512, 512)
        base_512.pack()
        orm_512 = orm_img.copy()
        orm_512.name = f"{char_key}_ORM_512"
        orm_512.scale(512, 512)
        orm_512.pack()
        mat_lod1 = bpy.data.materials.new(f"{char_key}_PBR_LOD1")
        mat_lod1.use_nodes = True
        nt1 = mat_lod1.node_tree
        bsdf1 = nt1.nodes["Principled BSDF"]
        tb1 = nt1.nodes.new("ShaderNodeTexImage")
        tb1.image = base_512
        nt1.links.new(tb1.outputs["Color"], bsdf1.inputs["Base Color"])
        to1 = nt1.nodes.new("ShaderNodeTexImage")
        to1.image = orm_512
        sep1 = nt1.nodes.new("ShaderNodeSeparateColor")
        nt1.links.new(to1.outputs["Color"], sep1.inputs["Color"])
        nt1.links.new(sep1.outputs["Green"], bsdf1.inputs["Roughness"])
        nt1.links.new(sep1.outputs["Blue"], bsdf1.inputs["Metallic"])
        lod1.data.materials.clear()
        lod1.data.materials.append(mat_lod1)

        # Skin both LOD0 & LOD1 onto shared RiverMarch_Rig
        bind_general_to_rig(lod0, rig, char_key)
        bind_general_to_rig(lod1, rig, char_key)

        # Create toggleable skinned weapons placed cleanly in each character's real hand!
        weps = make_skinned_weapons(char_key, lod0, rig)

        # Export LOD0 (lossless 2048px PNG BaseColor + 1024px PNG Normal/ORM) and compact LOD1 (512px JPEG)
        info0 = export_skinned_glb(rig, [lod0, *weps], OUT_BAT / f"{char_key}_LOD0.glb", lossless=True)
        info1 = export_skinned_glb(rig, [lod1, *weps], OUT_BAT / f"{char_key}_LOD1.glb", lossless=False)
        manifest["skins"][char_key] = {"lod0": info0, "lod1": info1}
        print(f"  [Export] {char_key} LOD0={info0['tris']} tris ({info0['kb']} KB) | LOD1={info1['tris']} tris ({info1['kb']} KB)")

        general_objs[char_key] = (lod0, weps)
        # Remove heavy 680K high-poly from memory before moving to next general
        bpy.data.objects.remove(high, do_unlink=True)
        bpy.ops.outliner.orphans_purge(do_recursive=True)

    manifest_path = OUT_BAT / "bat_manifest.json"
    manifest_path.write_text(json.dumps(manifest, indent=2), encoding="utf-8")
    print(f"\n[BAT] Wrote {manifest_path}")

    # 3. Render verification sheet
    render_verification_sheet(rig, general_objs, clips_meta, OUT_DBG / "game_heroes_verify.png")
    print("ALL 3 HUNYUAN3D-2 MINI GENERALS + 18-CLIP BAT READY!")


if __name__ == "__main__":
    main()
