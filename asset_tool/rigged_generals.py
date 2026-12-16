"""Shared Humanoid Skeleton + 3 Stylized Three Kingdoms General Skins.

Architecture demonstration for RiverMarch:
- 1 shared humanoid skeleton (`RiverMarch_Rig`) with pelvis, spine, chest, neck,
  head, clavicles, upper/lower arms, hands, thighs, shins, feet, cape chain,
  plume bone, and modular weapon/back sockets.
- 3 distinct hero skins (Han Shuo, Shen Heng, Lu Qingheng) bound to the exact
  same skeleton with smooth multi-bone skinning weights, stylized sculpted
  proportions (~5.5-6 heads), soft/hard shading separation, PBR material contrast,
  procedural 512x512 painted face textures, and socket-mounted weapons.
- 5 shared animation clips (`idle`, `walk`, `slash_right`, `guard`, `ride_idle`)
  exported cleanly to GLB + editable .blend + studio preview renders.

Run from project root:
    .\\.asset-env\\Scripts\\python.exe -B .\\asset_tool\\rigged_generals.py
"""
from __future__ import annotations

import json
import math
from math import atan2, cos, pi, sin, sqrt, tau
from pathlib import Path

import bpy
import numpy as np
from mathutils import Euler, Matrix, Quaternion, Vector

OUT = Path(__file__).resolve().parent / "output" / "rigged_generals"

# ---------------------------------------------------------------------------
# 1. Shared Skeleton Definition (Blender Z-up, -Y forward, +X character Left)
# ---------------------------------------------------------------------------
# Every general shares this exact bone hierarchy & rest pose so animation clips
# transfer 1:1 without retargeting. Non-root animations drive rotations only.

BONE_DEFS: list[tuple[str, str | None, tuple[float, float, float], tuple[float, float, float]]] = [
    ("root", None, (0.0, 0.0, 0.0), (0.0, -0.22, 0.0)),
    ("pelvis", "root", (0.0, 0.0, 0.94), (0.0, 0.0, 1.07)),
    ("spine", "pelvis", (0.0, 0.0, 1.07), (0.0, 0.0, 1.24)),
    ("chest", "spine", (0.0, 0.0, 1.24), (0.0, 0.0, 1.46)),
    ("neck", "chest", (0.0, 0.0, 1.46), (0.0, -0.005, 1.56)),
    ("head", "neck", (0.0, -0.005, 1.56), (0.0, -0.005, 1.83)),
    ("plume", "head", (0.0, 0.05, 1.82), (0.0, 0.28, 1.92)),
    # Left arm (+X)
    ("clavicle_L", "chest", (0.055, 0.0, 1.41), (0.20, 0.005, 1.40)),
    ("upper_arm_L", "clavicle_L", (0.20, 0.005, 1.40), (0.255, 0.015, 1.13)),
    ("lower_arm_L", "upper_arm_L", (0.255, 0.015, 1.13), (0.28, -0.015, 0.87)),
    ("hand_L", "lower_arm_L", (0.28, -0.015, 0.87), (0.295, -0.025, 0.74)),
    ("socket_weapon_L", "hand_L", (0.285, -0.035, 0.80), (0.285, -0.22, 0.80)),
    # Right arm (-X)
    ("clavicle_R", "chest", (-0.055, 0.0, 1.41), (-0.20, 0.005, 1.40)),
    ("upper_arm_R", "clavicle_R", (-0.20, 0.005, 1.40), (-0.255, 0.015, 1.13)),
    ("lower_arm_R", "upper_arm_R", (-0.255, 0.015, 1.13), (-0.28, -0.015, 0.87)),
    ("hand_R", "lower_arm_R", (-0.28, -0.015, 0.87), (-0.295, -0.025, 0.74)),
    ("socket_weapon_R", "hand_R", (-0.285, -0.035, 0.80), (-0.285, -0.22, 0.80)),
    # Cape / Back attachments
    ("cape_top", "chest", (0.0, 0.14, 1.40), (0.0, 0.19, 1.00)),
    ("cape_mid", "cape_top", (0.0, 0.19, 1.00), (0.0, 0.24, 0.56)),
    ("cape_low", "cape_mid", (0.0, 0.24, 0.56), (0.0, 0.29, 0.14)),
    ("socket_back", "chest", (0.0, 0.14, 1.28), (0.0, 0.28, 1.38)),
    # Left leg (+X)
    ("thigh_L", "pelvis", (0.115, 0.0, 0.91), (0.125, -0.01, 0.49)),
    ("shin_L", "thigh_L", (0.125, -0.01, 0.49), (0.125, 0.02, 0.10)),
    ("foot_L", "shin_L", (0.125, 0.02, 0.10), (0.125, -0.15, 0.03)),
    # Right leg (-X)
    ("thigh_R", "pelvis", (-0.115, 0.0, 0.91), (-0.125, -0.01, 0.49)),
    ("shin_R", "thigh_R", (-0.125, -0.01, 0.49), (-0.125, 0.02, 0.10)),
    ("foot_R", "shin_R", (-0.125, 0.02, 0.10), (-0.125, -0.15, 0.03)),
]

BONE_POS = {name: (Vector(head), Vector(tail)) for name, _, head, tail in BONE_DEFS}


# ---------------------------------------------------------------------------
# 2. PBR Material Library (Distinct Metal / Lacquer / Leather / Cloth / Skin)
# ---------------------------------------------------------------------------
# (hex_srgb, metallic, roughness, coat)
MAT_SPECS: dict[str, tuple[str, float, float, float]] = {
    # Skin tones (calibrated warm for AgX view transform)
    "skin_han": ("cf875b", 0.0, 0.56, 0.05),
    "skin_shen": ("dba074", 0.0, 0.52, 0.05),
    "skin_lu": ("e8b08a", 0.0, 0.48, 0.08),
    # Metals
    "gold": ("e5b04a", 0.88, 0.25, 0.18),
    "brass": ("c48c3f", 0.82, 0.32, 0.10),
    "bronze": ("7d5b3e", 0.74, 0.36, 0.10),
    "iron": ("444a5c", 0.72, 0.34, 0.12),
    "dark_iron": ("2d3240", 0.68, 0.38, 0.08),
    "blade": ("d5dde6", 0.95, 0.16, 0.28),
    "jade_plate": ("486359", 0.56, 0.34, 0.20),
    # Cloths & fabrics
    "navy": ("293154", 0.0, 0.80, 0.0),
    "navy_dark": ("1c2138", 0.0, 0.84, 0.0),
    "crimson": ("9c2522", 0.0, 0.76, 0.0),
    "wine": ("68191e", 0.0, 0.82, 0.0),
    "plume_red": ("c22d20", 0.0, 0.68, 0.06),
    "teal": ("19757c", 0.0, 0.74, 0.05),
    "teal_light": ("35a3a6", 0.0, 0.66, 0.06),
    "cream": ("e6d5b8", 0.0, 0.78, 0.0),
    "saffron": ("de9b31", 0.04, 0.68, 0.06),
    # Leather, wood, hair, fur
    "leather": ("5d3827", 0.05, 0.52, 0.06),
    "leather_dark": ("38241f", 0.05, 0.50, 0.08),
    "wood": ("6e4326", 0.0, 0.64, 0.05),
    "hair_black": ("1b1820", 0.05, 0.56, 0.14),
    "hair_brown": ("322528", 0.04, 0.64, 0.08),
    "fur_light": ("e0cfba", 0.0, 0.86, 0.0),
    "fur_mid": ("b5a088", 0.0, 0.90, 0.0),
    "feather": ("f2ead8", 0.0, 0.72, 0.0),
}


def hex_to_linear(hex_str: str) -> tuple[float, float, float]:
    vals = [int(hex_str[i : i + 2], 16) / 255.0 for i in (0, 2, 4)]
    return tuple(v / 12.92 if v <= 0.04045 else ((v + 0.055) / 1.055) ** 2.4 for v in vals)


def get_material(name: str) -> bpy.types.Material:
    mat = bpy.data.materials.get(name)
    if mat:
        return mat
    hex_str, metallic, roughness, coat = MAT_SPECS[name]
    r, g, b = hex_to_linear(hex_str)
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    mat.diffuse_color = (r, g, b, 1.0)
    bsdf = mat.node_tree.nodes["Principled BSDF"]
    bsdf.inputs["Base Color"].default_value = (r, g, b, 1.0)
    bsdf.inputs["Metallic"].default_value = metallic
    bsdf.inputs["Roughness"].default_value = roughness
    if "Coat Weight" in bsdf.inputs:
        bsdf.inputs["Coat Weight"].default_value = coat
    return mat


# ---------------------------------------------------------------------------
# 3. Procedural Stylized 512x512 Face Texture Painting (Clean, No Bulging Eyes)
# ---------------------------------------------------------------------------
def _srgb_rgb(hex_str: str) -> np.ndarray:
    return np.array([int(hex_str[i : i + 2], 16) / 255.0 for i in (0, 2, 4)], dtype=np.float32)


def _blend(img: np.ndarray, mask: np.ndarray, color: np.ndarray, alpha: float = 1.0) -> None:
    m = np.clip(mask, 0.0, 1.0) * alpha
    img[:] = img * (1.0 - m[..., None]) + color[None, None, :] * m[..., None]


def _smooth_ellipse(u: np.ndarray, v: np.ndarray, cu: float, cv: float, ru: float, rv: float,
                    angle: float = 0.0, feather: float = 0.14) -> np.ndarray:
    du = u - cu
    dv = v - cv
    ca, sa = cos(angle), sin(angle)
    xr = (du * ca + dv * sa) / ru
    yr = (-du * sa + dv * ca) / rv
    d = np.sqrt(xr * xr + yr * yr)
    return np.clip((1.0 - d) / max(feather, 1e-4), 0.0, 1.0)


def _stroke_curve(u: np.ndarray, v: np.ndarray, pts: list[tuple[float, float]],
                  thickness: float, feather: float = 0.004) -> np.ndarray:
    dist2 = np.full_like(u, 1e9)
    for (x0, y0), (x1, y1) in zip(pts[:-1], pts[1:]):
        dx, dy = x1 - x0, y1 - y0
        l2 = dx * dx + dy * dy + 1e-12
        t = np.clip(((u - x0) * dx + (v - y0) * dy) / l2, 0.0, 1.0)
        px = x0 + t * dx
        py = y0 + t * dy
        dist2 = np.minimum(dist2, (u - px) ** 2 + (v - py) ** 2)
    dist = np.sqrt(dist2)
    return np.clip((thickness - dist) / max(feather, 1e-4), 0.0, 1.0)


def make_face_material(char_id: str) -> bpy.types.Material:
    mat_name = f"face_{char_id}"
    existing = bpy.data.materials.get(mat_name)
    if existing:
        return existing

    res = 512
    ys = np.linspace(0.0, 1.0, res, dtype=np.float32)
    xs = np.linspace(0.0, 1.0, res, dtype=np.float32)
    u, v = np.meshgrid(xs, ys)

    cfg = {
        "han": dict(skin="cf875b", shade="9f5b3a", blush="bf684a", lip="964538",
                    brow="1a151c", iris="261916", eye_h=0.030, eye_w=0.045, eye_v=0.515,
                    brow_v=0.605, brow_tilt=-0.26, brow_th=0.022, grin=True, scar=False),
        "shen": dict(skin="dba074", shade="ab734e", blush="c47f5e", lip="995043",
                     brow="18161e", iris="201818", eye_h=0.028, eye_w=0.044, eye_v=0.515,
                     brow_v=0.600, brow_tilt=-0.22, brow_th=0.018, grin=False, scar=False),
        "lu": dict(skin="e8b08a", shade="bf8766", blush="de8d7b", lip="c25050",
                   brow="1c1720", iris="362119", eye_h=0.035, eye_w=0.048, eye_v=0.505,
                   brow_v=0.600, brow_tilt=-0.10, brow_th=0.013, grin=False, scar=True),
    }[char_id]

    img = np.ones((res, res, 3), dtype=np.float32) * _srgb_rgb(cfg["skin"])
    shade = _srgb_rgb(cfg["shade"])
    blush = _srgb_rgb(cfg["blush"])
    lip = _srgb_rgb(cfg["lip"])
    brow_c = _srgb_rgb(cfg["brow"])
    iris_c = _srgb_rgb(cfg["iris"])
    sclera = _srgb_rgb("f6f0e4")
    highlight = _srgb_rgb("ffffff")

    # Soft stylized neck / jaw / eye-socket shading
    _blend(img, np.clip((0.26 - v) / 0.22, 0.0, 1.0), shade, 0.45)
    _blend(img, _smooth_ellipse(u, v, 0.5, 0.56, 0.18, 0.065, feather=0.7), shade, 0.22)
    # Nose bridge highlight + underside shadow
    _blend(img, _smooth_ellipse(u, v, 0.5, 0.46, 0.016, 0.072, feather=0.8), _srgb_rgb("fbe2c8"), 0.28)
    _blend(img, _smooth_ellipse(u, v, 0.5, 0.370, 0.028, 0.018, feather=0.65), shade, 0.38)
    # Subtle warm cheek tone
    for s in (-1.0, 1.0):
        _blend(img, _smooth_ellipse(u, v, 0.5 + s * 0.095, 0.415, 0.055, 0.040, feather=0.85), blush, 0.28 if char_id == "lu" else 0.16)

    # Eyes & eyebrows (bold, expressive stylized game proportions)
    ev = cfg["eye_v"]
    ew = cfg["eye_w"]
    eh = cfg["eye_h"]
    for s in (-1.0, 1.0):
        ec = 0.5 + s * 0.074
        # Soft lid crease
        _blend(img, _smooth_ellipse(u, v, ec, ev + eh * 0.65, ew * 1.15, eh * 0.9, feather=0.6), shade, 0.34)
        # Sclera
        eye_mask = _smooth_ellipse(u, v, ec, ev, ew, eh, angle=s * (0.08 if char_id == "lu" else -0.05), feather=0.22)
        _blend(img, eye_mask, sclera, 0.96)
        # Iris + pupil clipped inside eye
        iris_r = eh * (1.02 if char_id == "lu" else 0.90)
        iris_m = _smooth_ellipse(u, v, ec - s * 0.002, ev - 0.001, iris_r * 0.92, iris_r, feather=0.20) * eye_mask
        _blend(img, iris_m, iris_c, 0.98)
        pupil_m = _smooth_ellipse(u, v, ec - s * 0.002, ev - 0.001, iris_r * 0.45, iris_r * 0.50, feather=0.25) * eye_mask
        _blend(img, pupil_m, _srgb_rgb("0e0c12"), 0.98)
        # Crisp catchlight
        hl_m = _smooth_ellipse(u, v, ec - 0.008, ev + 0.008, 0.0075, 0.0075, feather=0.28) * eye_mask
        _blend(img, hl_m, highlight, 0.95)
        # Upper lash line
        lash_pts = [
            (ec - s * ew * 1.05, ev - eh * 0.10),
            (ec - s * ew * 0.30, ev + eh * 0.88),
            (ec + s * ew * 0.65, ev + eh * 0.72),
            (ec + s * ew * 1.18, ev + (eh * 0.32 if char_id == "lu" else -eh * 0.05)),
        ]
        _blend(img, _stroke_curve(u, v, lash_pts, 0.0082 if char_id == "lu" else 0.0064, 0.0025), brow_c, 0.98)
        # Eyebrow
        bv = cfg["brow_v"]
        tilt = cfg["brow_tilt"]
        brow_pts = [
            (ec - s * ew * 1.15, bv + tilt * 0.06),
            (ec, bv + 0.018),
            (ec + s * ew * 1.25, bv - tilt * 0.09),
        ]
        _blend(img, _stroke_curve(u, v, brow_pts, cfg["brow_th"], 0.0038), brow_c, 0.98)

    # Mouth
    if cfg["grin"]:
        teeth = _smooth_ellipse(u, v, 0.5, 0.305, 0.052, 0.018, feather=0.25)
        _blend(img, teeth, _srgb_rgb("f4ece0"), 0.95)
        mouth_line = _stroke_curve(u, v, [(0.445, 0.314), (0.5, 0.304), (0.555, 0.314)], 0.0045, 0.002)
        _blend(img, mouth_line, _srgb_rgb("4a2420"), 0.88)
    elif char_id == "lu":
        _blend(img, _smooth_ellipse(u, v, 0.5, 0.308, 0.038, 0.015, feather=0.32), lip, 0.88)
        _blend(img, _stroke_curve(u, v, [(0.460, 0.310), (0.5, 0.305), (0.540, 0.310)], 0.0032, 0.0018), _srgb_rgb("783034"), 0.88)
    else:
        _blend(img, _stroke_curve(u, v, [(0.456, 0.306), (0.5, 0.308), (0.544, 0.306)], 0.0052, 0.002), lip, 0.90)

    # Subtle battle scar on Lu Qingheng's cheek
    if cfg["scar"]:
        scar = _stroke_curve(u, v, [(0.575, 0.422), (0.610, 0.392)], 0.0038, 0.0018)
        _blend(img, scar, _srgb_rgb("b84c45"), 0.82)

    # Natural hairline at forehead top & temples (prevents overly tall bare forehead)
    if char_id == "shen":
        # Crisp Han scholar-general widow's peak hairline
        hair_v = 0.72 + 0.03 * np.abs(u - 0.5) / 0.15 - 0.045 * np.exp(-((u - 0.5) / 0.045) ** 2)
        _blend(img, np.clip((v - hair_v) / 0.04, 0.0, 1.0), brow_c, 0.96)
    elif char_id == "lu":
        # Soft parted hairline framing forehead
        hair_v = 0.725 - 0.03 * np.exp(-((u - 0.44) / 0.07) ** 2)
        _blend(img, np.clip((v - hair_v) / 0.045, 0.0, 1.0), brow_c, 0.96)
    else:
        _blend(img, np.clip((v - 0.73) / 0.06, 0.0, 1.0), brow_c, 0.92)
    back_mask = np.clip((np.abs(u - 0.5) - 0.25) / 0.08, 0.0, 1.0) * np.clip((v - 0.28) / 0.14, 0.0, 1.0)
    _blend(img, back_mask, brow_c, 0.94)

    # Convert to Blender Image (RGBA, bottom-to-top) and pack it so GLB embeds it
    bl_img = bpy.data.images.new(f"tex_face_{char_id}", width=res, height=res, alpha=False)
    rgba = np.ones((res, res, 4), dtype=np.float32)
    rgba[:, :, :3] = np.clip(img, 0.0, 1.0)
    bl_img.pixels.foreach_set(rgba.ravel())
    bl_img.pack()

    mat = bpy.data.materials.new(mat_name)
    mat.use_nodes = True
    nodes = mat.node_tree.nodes
    links = mat.node_tree.links
    bsdf = nodes["Principled BSDF"]
    tex_node = nodes.new("ShaderNodeTexImage")
    tex_node.image = bl_img
    links.new(tex_node.outputs["Color"], bsdf.inputs["Base Color"])
    bsdf.inputs["Roughness"].default_value = 0.54 if char_id != "lu" else 0.48
    bsdf.inputs["Metallic"].default_value = 0.0
    if "Coat Weight" in bsdf.inputs:
        bsdf.inputs["Coat Weight"].default_value = 0.06
    return mat


# ---------------------------------------------------------------------------
# 4. Smooth Skinning Weight Solver (Shared Skeleton -> Any Hero Skin)
# ---------------------------------------------------------------------------
def _smoothstep(a: float, b: float, x: float) -> float:
    if a == b:
        return 1.0 if x >= b else 0.0
    t = max(0.0, min(1.0, (x - a) / (b - a)))
    return t * t * (3.0 - 2.0 * t)


def _normalize_weights(w: dict[str, float]) -> dict[str, float]:
    # Keep top 4 influences (glTF / Three.js WebGL standard)
    items = sorted(((k, v) for k, v in w.items() if v > 1e-4), key=lambda kv: -kv[1])[:4]
    total = sum(v for _, v in items)
    if total <= 1e-6:
        return {"pelvis": 1.0}
    return {k: v / total for k, v in items}


def solve_weights(region: str, pos: tuple[float, float, float]) -> dict[str, float]:
    x, y, z = pos
    if region == "torso":
        # Smooth chain: pelvis(0.94) -> spine(1.07) -> chest(1.24) -> neck(1.46) -> head(1.56)
        w: dict[str, float] = {}
        if z <= 1.01:
            t = _smoothstep(0.90, 1.05, z)
            w["pelvis"] = 1.0 - t * 0.5
            w["spine"] = t * 0.5
        elif z <= 1.20:
            t = _smoothstep(1.01, 1.20, z)
            w["pelvis"] = (1.0 - t) * 0.35
            w["spine"] = 0.65 * (1.0 - t) + 0.35 * t
            w["chest"] = t * 0.65
        elif z <= 1.44:
            t = _smoothstep(1.20, 1.36, z)
            w["spine"] = (1.0 - t) * 0.25
            w["chest"] = 0.75 + t * 0.25
        elif z <= 1.54:
            t = _smoothstep(1.44, 1.54, z)
            w["chest"] = 1.0 - t
            w["neck"] = t
        else:
            t = _smoothstep(1.53, 1.59, z)
            w["neck"] = 1.0 - t
            w["head"] = t
        return _normalize_weights(w)

    if region == "head":
        t = _smoothstep(1.50, 1.58, z)
        return _normalize_weights({"neck": 1.0 - t, "head": t})

    if region == "plume":
        # Smooth falloff away from head crown into secondary plume bone
        d = sqrt(x * x + (y - 0.03) ** 2 + max(0.0, z - 1.80) ** 2)
        t = _smoothstep(0.06, 0.26, d)
        return _normalize_weights({"head": 1.0 - t, "plume": t})

    if region in ("arm_L", "arm_R"):
        side = "L" if region.endswith("_L") else "R"
        s = 1.0 if side == "L" else -1.0
        # Blend along shoulder -> elbow -> wrist
        if z > 1.35:
            t_out = _smoothstep(0.11, 0.23, s * x)
            return _normalize_weights({
                "chest": (1.0 - t_out) * 0.65,
                f"clavicle_{side}": 0.35,
                f"upper_arm_{side}": t_out * 0.65,
            })
        elif z > 1.19:
            t = _smoothstep(1.36, 1.24, z)
            return _normalize_weights({
                f"clavicle_{side}": (1.0 - t) * 0.30,
                f"upper_arm_{side}": 0.70 + t * 0.30,
            })
        elif z > 1.05:
            # Elbow smooth zone around z = 1.13
            t = _smoothstep(1.19, 1.07, z)
            return _normalize_weights({
                f"upper_arm_{side}": 1.0 - t,
                f"lower_arm_{side}": t,
            })
        elif z > 0.90:
            return {f"lower_arm_{side}": 1.0}
        elif z > 0.83:
            t = _smoothstep(0.90, 0.84, z)
            return _normalize_weights({
                f"lower_arm_{side}": 1.0 - t,
                f"hand_{side}": t,
            })
        else:
            return {f"hand_{side}": 1.0}

    if region in ("pauldron_L", "pauldron_R"):
        side = "L" if region.endswith("_L") else "R"
        s = 1.0 if side == "L" else -1.0
        t_arm = _smoothstep(0.14, 0.34, s * x) * _smoothstep(1.48, 1.25, z)
        return _normalize_weights({
            "chest": max(0.25, 0.65 - t_arm * 0.40),
            f"clavicle_{side}": 0.25,
            f"upper_arm_{side}": 0.10 + t_arm * 0.45,
        })

    if region == "mantle":
        # Fur shoulder mantle: follows chest center + gently yields to arms on sides
        ax = abs(x)
        side = "L" if x >= 0 else "R"
        t_side = _smoothstep(0.18, 0.42, ax) * _smoothstep(1.46, 1.18, z)
        w = {"chest": 1.0 - t_side * 0.55, f"clavicle_{side}": t_side * 0.30, f"upper_arm_{side}": t_side * 0.25}
        if y > 0.14 and z < 1.26:
            t_cape = _smoothstep(1.26, 0.85, z)
            w["cape_top"] = t_cape * 0.55
            w["chest"] *= (1.0 - t_cape * 0.45)
        return _normalize_weights(w)

    if region in ("leg_L", "leg_R"):
        side = "L" if region.endswith("_L") else "R"
        if z > 0.86:
            t = _smoothstep(0.95, 0.85, z)
            return _normalize_weights({"pelvis": 1.0 - t, f"thigh_{side}": t})
        elif z > 0.56:
            return {f"thigh_{side}": 1.0}
        elif z > 0.42:
            # Smooth knee blend around z = 0.49
            t = _smoothstep(0.56, 0.42, z)
            return _normalize_weights({f"thigh_{side}": 1.0 - t, f"shin_{side}": t})
        elif z > 0.15:
            return {f"shin_{side}": 1.0}
        elif z > 0.08:
            t = _smoothstep(0.15, 0.08, z)
            return _normalize_weights({f"shin_{side}": 1.0 - t, f"foot_{side}": t})
        else:
            return {f"foot_{side}": 1.0}

    if region == "skirt":
        # Skirt / tassets follow pelvis at waist and smoothly split to thighs below hip
        drop = _smoothstep(0.92, 0.55, z)
        side_bias = _smoothstep(-0.08, 0.08, x)  # 0=R, 1=L
        w_pelvis = 1.0 - drop * 0.78
        w_l = drop * 0.78 * side_bias
        w_r = drop * 0.78 * (1.0 - side_bias)
        return _normalize_weights({"pelvis": w_pelvis, "thigh_L": w_l, "thigh_R": w_r})

    if region == "cape":
        if z > 1.32:
            t = _smoothstep(1.42, 1.30, z)
            return _normalize_weights({"chest": 1.0 - t, "cape_top": t})
        elif z > 0.94:
            t = _smoothstep(1.30, 0.94, z)
            return _normalize_weights({"cape_top": 1.0 - t, "cape_mid": t})
        elif z > 0.50:
            t = _smoothstep(0.94, 0.50, z)
            return _normalize_weights({"cape_mid": 1.0 - t, "cape_low": t})
        else:
            return {"cape_low": 1.0}

    if region in BONE_POS:
        return {region: 1.0}
    return {"pelvis": 1.0}


# ---------------------------------------------------------------------------
# 5. Organic + Armored Mesh Builder (Clean Topology, Soft/Hard Edge Control)
# ---------------------------------------------------------------------------
def _profile_point(angle: float, rx: float, ry: float, shape: str) -> tuple[float, float]:
    c, s = cos(angle), sin(angle)
    if shape == "oval":
        return rx * c, ry * s
    if shape == "box":
        # Rounded superellipse (power 2.8) for crisp Han lamellar armor & belts
        p = 2.0 / 2.8
        return rx * math.copysign(abs(c) ** p, c), ry * math.copysign(abs(s) ** p, s)
    if shape == "torso":
        # Anatomical chest/waist: subtly flatter back, fuller front chest, curved sides
        p = 2.0 / 2.35
        px = rx * math.copysign(abs(c) ** p, c)
        py = ry * math.copysign(abs(s) ** p, s)
        if s < 0:  # front (-Y)
            py *= 1.05
        else:  # back (+Y)
            py *= 0.93
        return px, py
    if shape == "head":
        # Sculpted stylized head: tapered jaw in front (-Y), fuller cranium in back (+Y)
        px = rx * c
        py = ry * s
        if s < 0:  # front face
            px *= 0.94 + 0.06 * abs(c)
            py *= 1.04
        else:  # back cranium
            py *= 1.06
        return px, py
    if shape == "diamond":
        p = 1.45
        return rx * math.copysign(abs(c) ** p, c), ry * math.copysign(abs(s) ** p, s)
    return rx * c, ry * s


class SkinBuilder:
    """Builds a single clean, smoothly skinned mesh with per-part smooth/sharp flags."""

    def __init__(self, name: str):
        self.name = name
        self.verts: list[tuple[float, float, float]] = []
        self.faces: list[tuple[int, ...]] = []
        self.face_mats: list[str] = []
        self.face_smooth: list[bool] = []
        self.uvs: list[tuple[float, float]] = []  # per-loop UV
        self.vert_weights: list[dict[str, float]] = []

    def _add_face(self, indices: tuple[int, ...], mat: str, smooth: bool,
                  loop_uvs: list[tuple[float, float]] | None = None) -> None:
        self.faces.append(indices)
        self.face_mats.append(mat)
        self.face_smooth.append(smooth)
        if loop_uvs is not None:
            self.uvs.extend(loop_uvs)
        else:
            self.uvs.extend([(0.5, 0.5)] * len(indices))

    def loft(
        self,
        mat: str,
        rings: list[tuple[float, float, float, float, float]],
        region: str,
        n: int = 16,
        shape: str = "oval",
        smooth: bool = True,
        cap_bottom: bool = False,
        cap_top: bool = False,
        uv_head: bool = False,
        z_tilt: float = 0.0,
        yaw: float = 0.0,
    ) -> None:
        """Loft a continuous tube across rings: (cx, cy, cz, rx, ry)."""
        # Ensure bottom-to-top ordering for consistent outward normals
        if len(rings) >= 2 and rings[-1][2] < rings[0][2]:
            rings = list(reversed(rings))

        cols = n + 1 if uv_head else n
        start = len(self.verts)
        z_min = rings[0][2]
        z_span = max(rings[-1][2] - z_min, 1e-4)
        cyaw, syaw = cos(yaw), sin(yaw)

        for r_idx, (cx, cy, cz, rx, ry) in enumerate(rings):
            for j in range(cols):
                if uv_head:
                    # Start seam at +Y back (angle = +pi/2) and wrap full 2*pi
                    a = pi / 2.0 + tau * (j / n)
                else:
                    a = tau * (j + 0.5) / n
                lx, ly = _profile_point(a, rx, ry, shape)
                if yaw != 0.0:
                    lx, ly = lx * cyaw - ly * syaw, lx * syaw + ly * cyaw
                vx = cx + lx
                vy = cy + ly
                vz = cz + z_tilt * sin(a) * ry
                self.verts.append((vx, vy, vz))
                self.vert_weights.append(solve_weights(region, (vx, vy, vz)))

        num_r = len(rings)
        for i in range(num_r - 1):
            v0 = (rings[i][2] - z_min) / z_span
            v1 = (rings[i + 1][2] - z_min) / z_span
            for j in range(n):
                j_next = j + 1 if uv_head else (j + 1) % n
                a0 = start + i * cols + j
                b0 = start + i * cols + j_next
                b1 = start + (i + 1) * cols + j_next
                a1 = start + (i + 1) * cols + j
                if uv_head:
                    # Map seam(+Y)->0..1 with front(-Y, angle=3pi/2) right at u=0.5!
                    u0 = j / n
                    u1 = (j + 1) / n
                    luvs = [(u0, v0), (u1, v0), (u1, v1), (u0, v1)]
                else:
                    luvs = None
                self._add_face((a0, b0, b1, a1), mat, smooth, luvs)

        if cap_bottom:
            ring_ids = [start + j for j in range(n)]
            self._add_face(tuple(reversed(ring_ids)), mat, False)
        if cap_top:
            top_start = start + (num_r - 1) * cols
            ring_ids = [top_start + j for j in range(n)]
            self._add_face(tuple(ring_ids), mat, False)

    def ribbon_shell(
        self,
        mat_outer: str,
        mat_inner: str,
        rows: list[tuple[float, float, float, float, float]],
        region: str,
        segs: int = 10,
        thickness: float = 0.016,
        smooth: bool = True,
    ) -> None:
        """Build a real curved double-sided cloth/cape shell with clean edge thickness.
        rows: (cx, cy_center, cz, half_width, arch_depth_forward) from top to bottom or bottom to top.
        """
        if len(rows) >= 2 and rows[-1][2] < rows[0][2]:
            rows = list(reversed(rows))

        n_pts = segs + 1
        outer_start = len(self.verts)
        for cx, cy, cz, hw, arch in rows:
            for j in range(n_pts):
                t = (j / segs) * 2.0 - 1.0  # -1 (Right) -> +1 (Left)
                vx = cx + hw * t
                vy = cy - arch * (t * t)  # curves forward at edges
                vz = cz
                self.verts.append((vx, vy, vz))
                self.vert_weights.append(solve_weights(region, (vx, vy, vz)))

        inner_start = len(self.verts)
        for cx, cy, cz, hw, arch in rows:
            for j in range(n_pts):
                t = (j / segs) * 2.0 - 1.0
                vx = cx + (hw - thickness * 0.3) * t
                vy = cy - arch * (t * t) - thickness
                vz = cz
                self.verts.append((vx, vy, vz))
                self.vert_weights.append(solve_weights(region, (vx, vy, vz)))

        nr = len(rows)
        for i in range(nr - 1):
            for j in range(segs):
                # Outer (+Y back facing): right->left (+X) x up(+Z) = -Y, so reverse for +Y outward!
                a0 = outer_start + i * n_pts + j
                b0 = outer_start + i * n_pts + j + 1
                b1 = outer_start + (i + 1) * n_pts + j + 1
                a1 = outer_start + (i + 1) * n_pts + j
                self._add_face((a0, a1, b1, b0), mat_outer, smooth)

                # Inner (-Y front facing)
                ia0 = inner_start + i * n_pts + j
                ib0 = inner_start + i * n_pts + j + 1
                ib1 = inner_start + (i + 1) * n_pts + j + 1
                ia1 = inner_start + (i + 1) * n_pts + j
                self._add_face((ia0, ib0, ib1, ia1), mat_inner, smooth)

        # Stitch side hems and bottom/top edges
        for i in range(nr - 1):
            # Left edge (j = segs)
            o0 = outer_start + i * n_pts + segs
            o1 = outer_start + (i + 1) * n_pts + segs
            i0 = inner_start + i * n_pts + segs
            i1 = inner_start + (i + 1) * n_pts + segs
            self._add_face((o0, o1, i1, i0), mat_outer, False)
            # Right edge (j = 0)
            o0 = outer_start + i * n_pts
            o1 = outer_start + (i + 1) * n_pts
            i0 = inner_start + i * n_pts
            i1 = inner_start + (i + 1) * n_pts
            self._add_face((i0, i1, o1, o0), mat_outer, False)
        for j in range(segs):
            # Bottom hem
            o0, o1 = outer_start + j, outer_start + j + 1
            i0, i1 = inner_start + j, inner_start + j + 1
            self._add_face((o0, o1, i1, i0), mat_outer, False)
            # Top hem
            o0 = outer_start + (nr - 1) * n_pts + j
            o1 = o0 + 1
            i0 = inner_start + (nr - 1) * n_pts + j
            i1 = i0 + 1
            self._add_face((i0, i1, o1, o0), mat_outer, False)

    def sphere(
        self,
        mat: str,
        cx: float,
        cy: float,
        cz: float,
        rx: float,
        ry: float,
        rz: float,
        region: str,
        n: int = 12,
        rings: int = 6,
        smooth: bool = True,
    ) -> None:
        rows = []
        for i in range(rings + 1):
            phi = -pi / 2.0 + pi * (i / rings)
            rad = max(0.06, cos(phi))
            rows.append((cx, cy, cz + rz * sin(phi), rx * rad, ry * rad))
        self.loft(mat, rows, region, n=n, smooth=smooth, cap_bottom=True, cap_top=True)

    def sweep(
        self,
        mat: str,
        spine: list[tuple[float, float, float, float, float]],
        region: str,
        n: int = 8,
        smooth: bool = True,
        cap_start: bool = True,
        cap_end: bool = True,
    ) -> None:
        """Sweep a smooth tube along an arbitrary 3D curve (great for plumes, hair, fur tufts, sashes).
        spine entries: (x, y, z, rx, ry)
        """
        pts = [Vector((p[0], p[1], p[2])) for p in spine]
        start = len(self.verts)
        prev_up = Vector((0.0, 0.0, 1.0))

        for idx, p in enumerate(pts):
            if idx == 0:
                tang = (pts[1] - pts[0]).normalized()
            elif idx == len(pts) - 1:
                tang = (pts[-1] - pts[-2]).normalized()
            else:
                tang = (pts[idx + 1] - pts[idx - 1]).normalized()
            if tang.length < 1e-6:
                tang = Vector((0.0, 0.0, 1.0))
            if abs(tang.dot(prev_up)) > 0.95:
                prev_up = Vector((1.0, 0.0, 0.0))
            side = tang.cross(prev_up).normalized()
            up = side.cross(tang).normalized()
            prev_up = up

            rx, ry = spine[idx][3], spine[idx][4]
            for j in range(n):
                a = tau * j / n
                offset = side * (rx * cos(a)) + up * (ry * sin(a))
                v = p + offset
                vt = (v.x, v.y, v.z)
                self.verts.append(vt)
                self.vert_weights.append(solve_weights(region, vt))

        for i in range(len(pts) - 1):
            for j in range(n):
                jn = (j + 1) % n
                a0 = start + i * n + j
                b0 = start + i * n + jn
                b1 = start + (i + 1) * n + jn
                a1 = start + (i + 1) * n + j
                self._add_face((a0, b0, b1, a1), mat, smooth)

        if cap_start:
            self._add_face(tuple(reversed(range(start, start + n))), mat, False)
        if cap_end:
            end_s = start + (len(pts) - 1) * n
            self._add_face(tuple(range(end_s, end_s + n)), mat, False)

    def build_object(self, armature: bpy.types.Object | None, face_mat_override: dict[str, bpy.types.Material] | None = None) -> bpy.types.Object:
        mesh = bpy.data.meshes.new(self.name)
        mesh.from_pydata(self.verts, [], self.faces)

        mat_names = list(dict.fromkeys(self.face_mats))
        for mname in mat_names:
            if face_mat_override and mname in face_mat_override:
                mesh.materials.append(face_mat_override[mname])
            else:
                mesh.materials.append(get_material(mname))

        for poly, mname, sm in zip(mesh.polygons, self.face_mats, self.face_smooth):
            poly.material_index = mat_names.index(mname)
            poly.use_smooth = sm

        uv_layer = mesh.uv_layers.new(name="UVMap")
        for loop_idx, uv in enumerate(self.uvs):
            uv_layer.data[loop_idx].uv = uv

        mesh.update()

        obj = bpy.data.objects.new(self.name, mesh)
        bpy.context.scene.collection.objects.link(obj)

        if armature:
            obj.parent = armature
            # Collect per-bone vertex weights cleanly
            by_bone: dict[str, list[tuple[int, float]]] = {}
            for v_idx, wdict in enumerate(self.vert_weights):
                for bname, wval in wdict.items():
                    by_bone.setdefault(bname, []).append((v_idx, wval))
            for bname, entries in by_bone.items():
                vg = obj.vertex_groups.new(name=bname)
                for v_idx, wval in entries:
                    vg.add([v_idx], wval, "REPLACE")
            mod = obj.modifiers.new(name="SharedRig", type="ARMATURE")
            mod.object = armature
        return obj


# ---------------------------------------------------------------------------
# 6. Shared Anatomical Sub-Builders (Clean Proportions, Soft Joints)
# ---------------------------------------------------------------------------
def build_sculpted_head(
    sb: SkinBuilder,
    face_mat: str,
    skin_mat: str,
    width: float = 0.118,
    depth: float = 0.125,
    height_scale: float = 0.92,
    jaw_taper: float = 0.76,
) -> None:
    """Continuous sculpted head + neck + subtle nose & ears with clean UV face mapping."""
    hs = height_scale
    z0 = 1.445
    # Heroic stylized skull proportion (well-balanced width-to-height, crisp jawline)
    rings = [
        (0.0, 0.005, z0, width * 0.56, depth * 0.55),
        (0.0, 0.002, z0 + 0.075 * hs, width * 0.54, depth * 0.54),
        (0.0, -0.012, z0 + 0.115 * hs, width * jaw_taper, depth * 0.80),  # chin/jaw
        (0.0, -0.015, z0 + 0.165 * hs, width * 0.94, depth * 0.96),       # mouth/cheek
        (0.0, -0.010, z0 + 0.225 * hs, width * 1.04, depth * 1.02),       # cheekbones/eyes
        (0.0, -0.004, z0 + 0.285 * hs, width * 1.00, depth * 1.02),       # forehead
        (0.0, 0.002, z0 + 0.340 * hs, width * 0.82, depth * 0.88),        # crown
        (0.0, 0.006, z0 + 0.372 * hs, width * 0.44, depth * 0.48),        # top
    ]
    sb.loft(face_mat, rings, "head", n=24, shape="head", smooth=True, cap_bottom=False, cap_top=True, uv_head=True)

    # Subtle sculpted nose (clean 3D silhouette without harsh blocks)
    nz = z0 + 0.20 * hs
    sb.loft(
        skin_mat,
        [
            (0.0, -depth * 0.96, nz - 0.016 * hs, 0.015, 0.016),
            (0.0, -depth * 1.11, nz + 0.002 * hs, 0.017, 0.019),
            (0.0, -depth * 0.97, nz + 0.032 * hs, 0.011, 0.014),
        ],
        "head",
        n=8,
        smooth=True,
        cap_bottom=True,
        cap_top=True,
    )
    # Ears
    for s in (-1.0, 1.0):
        sb.sphere(skin_mat, s * width * 1.02, 0.005, z0 + 0.215 * hs, 0.016, 0.022, 0.034 * hs, "head", n=8, rings=4)


def build_limbs(
    sb: SkinBuilder,
    *,
    arm_sleeve_mat: str,
    bracer_mat: str,
    trim_mat: str,
    skin_mat: str,
    pant_mat: str,
    boot_mat: str,
    greave_mat: str | None,
    arm_scale: float,
    leg_scale: float,
    stance_x: float = 0.118,
    arm_x_off: float = 0.0,
    boot_top_z: float = 0.44,
    heavy_boots: bool = False,
) -> None:
    """Continuous anatomical arms (shoulder->elbow->wrist->hand) & legs (hip->knee->calf->boot)."""
    for s, side in ((1.0, "L"), (-1.0, "R")):
        # --- ARM ---
        sx = s * (0.205 + arm_x_off)
        ex = s * (0.258 + arm_x_off * 1.05)
        wx = s * (0.282 + arm_x_off * 1.05)
        hx = s * (0.292 + arm_x_off * 1.05)
        r_arm = 0.064 * arm_scale

        # Upper sleeve + elbow transition
        sb.loft(
            arm_sleeve_mat,
            [
                (wx, -0.010, 0.96, r_arm * 0.78, r_arm * 0.78),
                (ex, 0.012, 1.13, r_arm * 0.92, r_arm * 0.94),
                (sx * 0.96 + ex * 0.04, 0.008, 1.32, r_arm * 1.14, r_arm * 1.16),
                (sx * 0.86, 0.004, 1.43, r_arm * 1.05, r_arm * 1.08),
            ],
            f"arm_{side}",
            n=14,
            smooth=True,
        )
        # Forearm bracer (tapered, crisp trim cuff)
        sb.loft(
            bracer_mat,
            [
                (wx, -0.016, 0.875, r_arm * 0.66, r_arm * 0.68),
                (ex * 0.55 + wx * 0.45, -0.002, 1.00, r_arm * 0.84, r_arm * 0.86),
                (ex * 0.85 + wx * 0.15, 0.010, 1.08, r_arm * 0.92, r_arm * 0.94),
            ],
            f"arm_{side}",
            n=14,
            shape="box",
            smooth=True,
            cap_top=True,
        )
        # Wrist trim band
        sb.loft(
            trim_mat,
            [
                (wx, -0.016, 0.865, r_arm * 0.72, r_arm * 0.74),
                (wx, -0.015, 0.898, r_arm * 0.76, r_arm * 0.78),
            ],
            f"arm_{side}",
            n=14,
            shape="box",
            smooth=False,
            cap_bottom=True,
            cap_top=True,
        )
        # Sculpted stylized hand (palm + thumb silhouette, clean not noisy)
        sb.loft(
            skin_mat,
            [
                (hx, -0.028, 0.745, r_arm * 0.48, r_arm * 0.60),
                (hx, -0.024, 0.805, r_arm * 0.62, r_arm * 0.72),
                (wx, -0.016, 0.872, r_arm * 0.56, r_arm * 0.58),
            ],
            f"arm_{side}",
            n=12,
            shape="box",
            smooth=True,
            cap_bottom=True,
        )
        # Thumb
        sb.sphere(skin_mat, hx - s * r_arm * 0.44, -0.052, 0.805, r_arm * 0.25, r_arm * 0.30, r_arm * 0.42, f"arm_{side}", n=8, rings=4)

        # --- LEG ---
        lx = s * stance_x
        r_leg = 0.076 * leg_scale
        # Continuous thigh -> knee -> upper calf
        sb.loft(
            pant_mat,
            [
                (lx, 0.016, boot_top_z - 0.06, r_leg * 0.76, r_leg * 0.82),
                (lx, -0.008, 0.50, r_leg * 0.86, r_leg * 0.90),
                (lx * 0.96, 0.0, 0.72, r_leg * 1.12, r_leg * 1.16),
                (lx * 0.86, 0.0, 0.92, r_leg * 1.20, r_leg * 1.20),
            ],
            f"leg_{side}",
            n=14,
            smooth=True,
        )
        # Sculpted boot shaft + foot + sole
        boot_w = r_leg * (1.06 if heavy_boots else 0.88)
        sb.loft(
            boot_mat,
            [
                (lx, -0.048, 0.015, boot_w * 1.02, boot_w * 1.58),
                (lx, -0.042, 0.078, boot_w * 0.98, boot_w * 1.48),
                (lx, 0.015, 0.135, boot_w * 0.84, boot_w * 0.92),
                (lx, 0.012, 0.29, boot_w * 0.96, boot_w * 1.02),
                (lx, -0.002, boot_top_z, boot_w * 1.04, boot_w * 1.08),
            ],
            f"leg_{side}",
            n=14,
            shape="box",
            smooth=True,
            cap_bottom=True,
            cap_top=True,
        )
        # Boot sole rim
        sb.loft(
            "leather_dark",
            [
                (lx, -0.050, 0.0, boot_w * 1.08, boot_w * 1.66),
                (lx, -0.048, 0.028, boot_w * 1.06, boot_w * 1.62),
            ],
            f"leg_{side}",
            n=14,
            shape="box",
            smooth=False,
            cap_bottom=True,
            cap_top=True,
        )
        # Boot top gold cuff
        sb.loft(
            trim_mat,
            [
                (lx, -0.002, boot_top_z - 0.032, boot_w * 1.10, boot_w * 1.14),
                (lx, -0.002, boot_top_z + 0.008, boot_w * 1.12, boot_w * 1.16),
            ],
            f"leg_{side}",
            n=14,
            shape="box",
            smooth=False,
            cap_bottom=True,
            cap_top=True,
        )
        # Optional front shin greave + knee cop
        if greave_mat:
            sb.loft(
                greave_mat,
                [
                    (lx, -boot_w * 0.92, 0.14, boot_w * 0.72, boot_w * 0.34),
                    (lx, -boot_w * 1.02, 0.34, boot_w * 0.86, boot_w * 0.42),
                    (lx, -boot_w * 0.96, boot_top_z + 0.04, boot_w * 0.65, boot_w * 0.36),
                ],
                f"leg_{side}",
                n=10,
                shape="box",
                smooth=False,
                cap_bottom=True,
                cap_top=True,
            )


# ---------------------------------------------------------------------------
# 7. The 3 Distinct General Skins (Han Shuo, Shen Heng, Lu Qingheng)
# ---------------------------------------------------------------------------
def build_han_shuo(armature: bpy.types.Object) -> tuple[bpy.types.Object, list[bpy.types.Object]]:
    """韩朔 · 北地游骑 — 魁梧重甲 + 狼皮大披肩 + 赤缨铁盔 + 环首重刀."""
    sb = SkinBuilder("HanShuo")
    face_mat = make_face_material("han")

    # 1. Bulky muscular armored torso (broad chest, thick waist)
    sb.loft(
        "navy",
        [
            (0.0, 0.0, 0.82, 0.235, 0.175),
            (0.0, 0.0, 0.97, 0.228, 0.168),
            (0.0, 0.0, 1.24, 0.268, 0.192),
            (0.0, 0.0, 1.44, 0.235, 0.168),
            (0.0, 0.0, 1.48, 0.125, 0.120),
        ],
        "torso",
        n=18,
        shape="torso",
        smooth=True,
    )
    # Layered dark-iron chest cuirass (3 stepped horizontal lamellar bands + gold borders)
    for idx in range(3):
        z0 = 1.01 + idx * 0.115
        w_b = 0.256 + idx * 0.020
        d_b = 0.196 + idx * 0.011
        sb.loft(
            "iron",
            [(0.0, 0.0, z0, w_b, d_b), (0.0, 0.0, z0 + 0.098, w_b * 1.04, d_b * 1.04)],
            "torso",
            n=18,
            shape="box",
            smooth=False,
            cap_bottom=True,
            cap_top=True,
        )
        sb.loft(
            "gold",
            [(0.0, 0.0, z0 - 0.010, w_b * 1.03, d_b * 1.03), (0.0, 0.0, z0 + 0.010, w_b * 1.04, d_b * 1.04)],
            "torso",
            n=18,
            shape="box",
            smooth=False,
        )
    # Upper gorget trim
    sb.loft(
        "gold",
        [(0.0, -0.01, 1.35, 0.21, 0.18), (0.0, -0.01, 1.39, 0.18, 0.16)],
        "torso",
        n=16,
        shape="box",
        smooth=False,
        cap_top=True,
    )

    # 2. Belt & sculpted Tiger-Head Gold Buckle
    sb.loft(
        "leather_dark",
        [(0.0, 0.0, 0.90, 0.265, 0.202), (0.0, 0.0, 1.00, 0.262, 0.200)],
        "torso",
        n=18,
        shape="box",
        smooth=False,
        cap_bottom=True,
        cap_top=True,
    )
    # Tiger buckle centerpiece
    sb.loft(
        "gold",
        [
            (0.0, -0.205, 0.895, 0.072, 0.028),
            (0.0, -0.220, 0.950, 0.088, 0.042),
            (0.0, -0.205, 1.005, 0.072, 0.028),
        ],
        "torso",
        n=12,
        shape="box",
        smooth=False,
        cap_bottom=True,
        cap_top=True,
    )
    for s in (-1.0, 1.0):
        sb.sphere("gold", s * 0.055, -0.215, 0.992, 0.022, 0.018, 0.022, "torso", n=8, rings=4, smooth=False)

    # 3. Layered Lamellar Battle Skirt (tassets + central navy apron)
    for tier in range(3):
        zt = 0.56 + tier * 0.115
        wt = 0.345 - tier * 0.028
        dt = 0.235 - tier * 0.014
        sb.loft(
            "iron" if tier % 2 == 0 else "dark_iron",
            [(0.0, 0.0, zt, wt, dt), (0.0, 0.0, zt + 0.105, wt * 0.94, dt * 0.95)],
            "skirt",
            n=18,
            shape="box",
            smooth=False,
            cap_bottom=True,
            cap_top=True,
        )
        sb.loft(
            "gold",
            [(0.0, 0.0, zt - 0.008, wt * 1.02, dt * 1.02), (0.0, 0.0, zt + 0.012, wt * 1.01, dt * 1.01)],
            "skirt",
            n=18,
            shape="box",
            smooth=False,
        )
    # Central pointed navy & gold front tabard
    sb.loft(
        "navy",
        [
            (0.0, -0.228, 0.48, 0.035, 0.024),
            (0.0, -0.232, 0.58, 0.115, 0.030),
            (0.0, -0.218, 0.89, 0.095, 0.028),
        ],
        "skirt",
        n=8,
        shape="box",
        smooth=False,
        cap_bottom=True,
        cap_top=True,
    )
    sb.loft(
        "gold",
        [
            (0.0, -0.234, 0.468, 0.042, 0.026),
            (0.0, -0.238, 0.575, 0.125, 0.024),
            (0.0, -0.238, 0.595, 0.125, 0.024),
        ],
        "skirt",
        n=8,
        shape="box",
        smooth=False,
    )

    # 4. Iconic Wolf-Fur Mantle (front collar + cascading layered fur tufts + back pelt cloak + left wolf head!)
    sb.loft(
        "fur_light",
        [
            (0.0, 0.02, 1.24, 0.40, 0.27),
            (0.0, 0.02, 1.38, 0.36, 0.25),
            (0.0, 0.02, 1.49, 0.22, 0.19),
        ],
        "mantle",
        n=18,
        shape="torso",
        smooth=True,
        cap_top=True,
    )
    # Swept layered fur locks radiating around shoulders & chest
    for k in range(18):
        a = tau * k / 18.0
        ca, sa = cos(a), sin(a)
        # Skip small center throat gap in front so armor collar reads cleanly
        if sa < -0.78 and abs(ca) < 0.38:
            continue
        r_in = 0.21
        r_out = 0.44 + (0.06 if abs(ca) > 0.6 else 0.02)
        z_drop = 1.10 + 0.06 * ((k * 3) % 3) - (0.14 if sa > 0.4 else 0.0)
        mat_f = "fur_light" if k % 3 != 0 else "fur_mid"
        sb.sweep(
            mat_f,
            [
                (ca * r_in, sa * r_in * 0.72 + 0.02, 1.46, 0.045, 0.036),
                (ca * (r_in + r_out) * 0.52, sa * (r_in + r_out) * 0.38 + 0.02, 1.34, 0.072, 0.048),
                (ca * r_out, sa * r_out * 0.68 + 0.04, z_drop, 0.016, 0.014),
            ],
            "mantle",
            n=6,
            smooth=True,
        )
    # Wolf-head trophy on Left shoulder (+X) matching concept art!
    sb.loft(
        "fur_light",
        [
            (0.41, -0.21, 1.25, 0.036, 0.038),   # wolf snout tip
            (0.36, -0.11, 1.33, 0.082, 0.092),   # muzzle/cheeks
            (0.30, 0.01, 1.43, 0.114, 0.120),    # cranium
            (0.24, 0.09, 1.48, 0.090, 0.088),    # neck merge
        ],
        "pauldron_L",
        n=12,
        smooth=True,
        cap_bottom=True,
        cap_top=True,
    )
    # Wolf ears, dark snout tip, and amber predator eyes
    sb.sphere("hair_black", 0.422, -0.232, 1.245, 0.018, 0.018, 0.016, "pauldron_L", n=6, rings=4)
    for eo in (-0.048, 0.052):
        sb.sphere("saffron", 0.365 + eo * 0.65, -0.155, 1.345, 0.012, 0.010, 0.009, "pauldron_L", n=6, rings=4)
        sb.sweep(
            "fur_mid",
            [(0.31 + eo, 0.01, 1.47, 0.028, 0.022), (0.33 + eo * 1.25, 0.02, 1.58, 0.008, 0.008)],
            "pauldron_L",
            n=5,
            smooth=False,
        )

    # Heavy back fur pelt cape (follows cape_top/mid/low bones) + layered back fur tiers
    sb.ribbon_shell(
        "fur_mid",
        "navy_dark",
        [
            (0.0, 0.22, 1.38, 0.34, 0.08),
            (0.0, 0.26, 0.98, 0.40, 0.07),
            (0.0, 0.30, 0.56, 0.44, 0.06),
            (0.0, 0.32, 0.24, 0.36, 0.05),
        ],
        "cape",
        segs=8,
        thickness=0.026,
        smooth=True,
    )
    for k in range(-3, 4):
        bx = k * 0.105
        sb.sweep(
            "fur_light" if k % 2 == 0 else "fur_mid",
            [
                (bx * 0.85, 0.25, 1.06, 0.052, 0.026),
                (bx * 1.02, 0.30, 0.68, 0.058, 0.024),
                (bx * 1.06, 0.33, 0.38 + 0.05 * abs(k % 2), 0.014, 0.012),
            ],
            "cape",
            n=6,
            smooth=True,
        )

    # 5. Limbs (thick powerful arms + wide stance heavy boots)
    build_limbs(
        sb,
        arm_sleeve_mat="navy",
        bracer_mat="iron",
        trim_mat="gold",
        skin_mat="skin_han",
        pant_mat="navy_dark",
        boot_mat="leather_dark",
        greave_mat="iron",
        arm_scale=1.24,
        leg_scale=1.22,
        stance_x=0.138,
        arm_x_off=0.048,
        boot_top_z=0.45,
        heavy_boots=True,
    )

    # 6. Head + Full Beard + Domed Iron Helmet + Dramatic Red Plume
    build_sculpted_head(sb, face_mat.name, "skin_han", width=0.124, depth=0.130, height_scale=0.92, jaw_taper=0.86)

    # Full warrior beard + handlebar mustache
    sb.loft(
        "hair_black",
        [
            (0.0, -0.100, 1.410, 0.046, 0.036),
            (0.0, -0.082, 1.478, 0.128, 0.092),
            (0.0, -0.048, 1.552, 0.132, 0.104),
        ],
        "head",
        n=12,
        smooth=True,
        cap_bottom=True,
    )
    for s in (-1.0, 1.0):
        sb.sweep(
            "hair_black",
            [
                (s * 0.015, -0.136, 1.568, 0.017, 0.014),
                (s * 0.066, -0.130, 1.556, 0.021, 0.016),
                (s * 0.116, -0.100, 1.530, 0.015, 0.012),
            ],
            "head",
            n=6,
            smooth=True,
        )

    # Domed Iron Helmet + Cheek Guards + Gold Brow Crest
    sb.loft(
        "iron",
        [
            (0.0, 0.005, 1.665, 0.146, 0.154),
            (0.0, 0.004, 1.750, 0.134, 0.142),
            (0.0, 0.004, 1.815, 0.092, 0.098),
            (0.0, 0.004, 1.848, 0.038, 0.040),
        ],
        "head",
        n=18,
        smooth=True,
        cap_top=True,
    )
    sb.loft(
        "gold",
        [(0.0, 0.005, 1.652, 0.152, 0.160), (0.0, 0.005, 1.682, 0.150, 0.158)],
        "head",
        n=18,
        smooth=False,
        cap_bottom=True,
        cap_top=True,
    )
    # Brow crest ornament + finial
    sb.loft(
        "gold",
        [
            (0.0, -0.156, 1.660, 0.040, 0.018),
            (0.0, -0.154, 1.722, 0.026, 0.016),
            (0.0, -0.144, 1.752, 0.012, 0.012),
        ],
        "head",
        n=8,
        shape="box",
        smooth=False,
        cap_bottom=True,
        cap_top=True,
    )
    sb.loft(
        "gold",
        [(0.0, 0.004, 1.838, 0.038, 0.038), (0.0, 0.004, 1.896, 0.044, 0.044)],
        "head",
        n=12,
        smooth=False,
        cap_top=True,
    )
    # Side & back helmet neck-guard plates
    for s in (-1.0, 1.0):
        sb.loft(
            "iron",
            [
                (s * 0.132, 0.015, 1.535, 0.032, 0.086),
                (s * 0.134, 0.012, 1.665, 0.026, 0.092),
            ],
            "head",
            n=8,
            shape="box",
            smooth=False,
            cap_bottom=True,
            cap_top=True,
        )
    # Back neck guard
    sb.loft(
        "iron",
        [(0.0, 0.114, 1.545, 0.128, 0.038), (0.0, 0.110, 1.670, 0.128, 0.036)],
        "head",
        n=10,
        shape="box",
        smooth=False,
        cap_bottom=True,
        cap_top=True,
    )
    # Flowing red plume (bound to `plume` bone for dynamic sway!)
    for idx, (ox, oz, scale) in enumerate([(0.0, 0.0, 1.0), (-0.04, -0.04, 0.78), (0.04, -0.05, 0.72)]):
        sb.sweep(
            "plume_red" if idx == 0 else "crimson",
            [
                (ox * 0.2, 0.005, 1.885, 0.028 * scale, 0.028 * scale),
                (ox - 0.04, 0.10, 1.99 + oz, 0.068 * scale, 0.052 * scale),
                (ox - 0.16, 0.26, 2.01 + oz, 0.092 * scale, 0.048 * scale),
                (ox - 0.34, 0.38, 1.90 + oz, 0.058 * scale, 0.028 * scale),
                (ox - 0.50, 0.45, 1.79 + oz, 0.010, 0.010),
            ],
            "plume",
            n=8,
            smooth=True,
        )

    hero_obj = sb.build_object(armature, {face_mat.name: face_mat})
    weapons = [build_weapon_dadao(armature, "HanShuo_Dadao")]
    return hero_obj, weapons


def build_shen_heng(armature: bpy.types.Object) -> tuple[bpy.types.Object, list[bpy.types.Object]]:
    """沈衡 · 中原义勇 — 挺拔统帅 + 青玉铜甲 + 三层方肩甲 + 赤红长披风 + 束发金冠."""
    sb = SkinBuilder("ShenHeng")
    face_mat = make_face_material("shen")

    # 1. Athletic noble torso (broad shoulders, tapered waist; slightly recessed inside breastplate)
    sb.loft(
        "crimson",
        [
            (0.0, 0.0, 0.84, 0.188, 0.138),
            (0.0, 0.0, 1.02, 0.180, 0.132),
            (0.0, 0.0, 1.28, 0.218, 0.152),
            (0.0, 0.0, 1.43, 0.200, 0.142),
            (0.0, 0.0, 1.48, 0.102, 0.098),
        ],
        "torso",
        n=18,
        shape="torso",
        smooth=True,
    )
    # Sculpted Jade-Bronze Breastplate (cleanly proud of inner tunic, no clipping!)
    sb.loft(
        "jade_plate",
        [
            (0.0, 0.0, 0.99, 0.204, 0.154),
            (0.0, 0.0, 1.18, 0.236, 0.174),
            (0.0, 0.0, 1.37, 0.252, 0.180),
            (0.0, 0.0, 1.42, 0.214, 0.158),
        ],
        "torso",
        n=18,
        shape="box",
        smooth=False,
        cap_bottom=True,
        cap_top=True,
    )
    # Chest gold inlay bands & collar clasps
    for z_band in (1.03, 1.24, 1.38):
        w_b = 0.212 + (z_band - 1.0) * 0.115
        d_b = 0.160 + (z_band - 1.0) * 0.062
        sb.loft(
            "gold",
            [(0.0, 0.0, z_band, w_b, d_b), (0.0, 0.0, z_band + 0.018, w_b, d_b)],
            "torso",
            n=18,
            shape="box",
            smooth=False,
        )
    # Square gold cloak clasps on upper chest
    for s in (-1.0, 1.0):
        sb.loft(
            "gold",
            [(s * 0.148, -0.172, 1.345, 0.036, 0.020), (s * 0.148, -0.172, 1.410, 0.036, 0.020)],
            "torso",
            n=8,
            shape="box",
            smooth=False,
            cap_bottom=True,
            cap_top=True,
        )

    # 2. Officer Belt + Square Gold Buckle
    sb.loft(
        "leather_dark",
        [(0.0, 0.0, 0.91, 0.214, 0.162), (0.0, 0.0, 1.00, 0.212, 0.160)],
        "torso",
        n=18,
        shape="box",
        smooth=False,
        cap_bottom=True,
        cap_top=True,
    )
    sb.loft(
        "gold",
        [(0.0, -0.168, 0.905, 0.068, 0.024), (0.0, -0.168, 1.005, 0.068, 0.024)],
        "torso",
        n=8,
        shape="box",
        smooth=False,
        cap_bottom=True,
        cap_top=True,
    )
    sb.loft(
        "jade_plate",
        [(0.0, -0.184, 0.925, 0.038, 0.014), (0.0, -0.184, 0.985, 0.038, 0.014)],
        "torso",
        n=8,
        shape="box",
        smooth=False,
        cap_bottom=True,
        cap_top=True,
    )

    # 3. Layered Square Shoulder Pauldrons (3 crisp bronze-gold tiers per shoulder)
    for s, side in ((1.0, "L"), (-1.0, "R")):
        for tier in range(3):
            z0 = 1.24 + tier * 0.062
            px = s * (0.262 - tier * 0.018)
            rx = 0.125 - tier * 0.016
            ry = 0.145 - tier * 0.012
            sb.loft(
                "bronze" if tier < 2 else "jade_plate",
                [(px, 0.0, z0, rx, ry), (px * 0.94, 0.0, z0 + 0.056, rx * 0.88, ry * 0.90)],
                f"pauldron_{side}",
                n=12,
                shape="box",
                smooth=False,
                cap_bottom=True,
                cap_top=True,
            )
            sb.loft(
                "gold",
                [(px, 0.0, z0 - 0.008, rx * 1.03, ry * 1.03), (px, 0.0, z0 + 0.010, rx * 1.02, ry * 1.02)],
                f"pauldron_{side}",
                n=12,
                shape="box",
                smooth=False,
            )

    # 4. Crimson Inner Tunic Skirt + Front/Side Bronze Lamellar Tassets
    sb.loft(
        "crimson",
        [
            (0.0, 0.0, 0.44, 0.275, 0.195),
            (0.0, 0.0, 0.68, 0.240, 0.175),
            (0.0, 0.0, 0.92, 0.205, 0.155),
        ],
        "skirt",
        n=18,
        shape="torso",
        smooth=True,
    )
    # Central jade-plate hanging banner panel
    sb.loft(
        "jade_plate",
        [(0.0, -0.188, 0.43, 0.095, 0.024), (0.0, -0.168, 0.91, 0.078, 0.024)],
        "skirt",
        n=8,
        shape="box",
        smooth=False,
        cap_bottom=True,
        cap_top=True,
    )
    sb.loft(
        "gold",
        [(0.0, -0.194, 0.422, 0.102, 0.026), (0.0, -0.192, 0.452, 0.102, 0.026)],
        "skirt",
        n=8,
        shape="box",
        smooth=False,
    )
    # Left & Right hip tassets (3 stepped bronze plates)
    for s in (-1.0, 1.0):
        for tier in range(3):
            zt = 0.56 + tier * 0.105
            sb.loft(
                "bronze",
                [(s * (0.165 - tier * 0.008), -0.05, zt, 0.095, 0.145),
                 (s * (0.155 - tier * 0.008), -0.04, zt + 0.095, 0.088, 0.138)],
                "skirt",
                n=10,
                shape="box",
                smooth=False,
                cap_bottom=True,
                cap_top=True,
            )
            sb.loft(
                "gold",
                [(s * (0.166 - tier * 0.008), -0.05, zt - 0.006, 0.098, 0.148),
                 (s * (0.166 - tier * 0.008), -0.05, zt + 0.010, 0.098, 0.148)],
                "skirt",
                n=10,
                shape="box",
                smooth=False,
            )

    # 5. Sweeping Dramatic Crimson Commander's Cape (clean clearance behind torso!)
    sb.ribbon_shell(
        "crimson",
        "wine",
        [
            (0.0, 0.20, 1.41, 0.26, 0.07),
            (0.0, 0.25, 1.00, 0.37, 0.08),
            (0.0, 0.31, 0.56, 0.48, 0.09),
            (0.0, 0.36, 0.12, 0.56, 0.10),
        ],
        "cape",
        segs=12,
        thickness=0.018,
        smooth=True,
    )
    # Crimson scarf wrap across upper collar
    sb.loft(
        "crimson",
        [(0.0, 0.01, 1.39, 0.232, 0.174), (0.0, 0.01, 1.465, 0.160, 0.140)],
        "torso",
        n=16,
        smooth=True,
        cap_top=True,
    )

    # 6. Limbs (balanced athletic warrior proportions)
    build_limbs(
        sb,
        arm_sleeve_mat="crimson",
        bracer_mat="dark_iron",
        trim_mat="gold",
        skin_mat="skin_shen",
        pant_mat="wine",
        boot_mat="leather_dark",
        greave_mat="jade_plate",
        arm_scale=1.02,
        leg_scale=1.04,
        stance_x=0.118,
        arm_x_off=0.012,
        boot_top_z=0.46,
        heavy_boots=False,
    )

    # 7. Head + Han Topknot Gold Crown & Hairpin + Noble Flowing Long Beard
    build_sculpted_head(sb, face_mat.name, "skin_shen", width=0.114, depth=0.122, height_scale=0.92, jaw_taper=0.74)

    # Sculpted swept-back black hair cap (sits snugly over crown, frames temples)
    sb.loft(
        "hair_black",
        [
            (0.0, 0.032, 1.545, 0.116, 0.118),
            (0.0, 0.022, 1.690, 0.124, 0.128),
            (0.0, 0.014, 1.770, 0.110, 0.118),
            (0.0, 0.010, 1.815, 0.062, 0.066),
        ],
        "head",
        n=18,
        smooth=True,
        cap_top=True,
    )
    # Han Officer Crown (Shu-fa Guan) + Horizontal Gold Hairpin (Ji)
    sb.loft(
        "gold",
        [
            (0.0, 0.008, 1.800, 0.044, 0.046),
            (0.0, 0.008, 1.900, 0.052, 0.050),
            (0.0, 0.008, 1.922, 0.044, 0.044),
        ],
        "head",
        n=10,
        shape="box",
        smooth=False,
        cap_bottom=True,
        cap_top=True,
    )
    sb.sweep(
        "gold",
        [(-0.128, 0.008, 1.862, 0.008, 0.008), (0.0, 0.008, 1.862, 0.011, 0.011), (0.128, 0.008, 1.862, 0.008, 0.008)],
        "head",
        n=8,
        smooth=False,
    )
    # Sleek mustache + long tapering scholar-general beard
    for s in (-1.0, 1.0):
        sb.sweep(
            "hair_black",
            [
                (s * 0.012, -0.124, 1.568, 0.012, 0.010),
                (s * 0.048, -0.118, 1.552, 0.014, 0.010),
                (s * 0.072, -0.100, 1.518, 0.009, 0.008),
            ],
            "head",
            n=6,
            smooth=True,
        )
    sb.sweep(
        "hair_black",
        [
            (0.0, -0.114, 1.548, 0.046, 0.022),
            (0.0, -0.145, 1.448, 0.050, 0.024),
            (0.0, -0.184, 1.310, 0.036, 0.018),
            (0.0, -0.196, 1.180, 0.010, 0.008),
        ],
        "torso",
        n=8,
        smooth=True,
    )

    hero_obj = sb.build_object(armature, {face_mat.name: face_mat})
    weapons = [build_weapon_hanjian(armature, "ShenHeng_Hanjian")]
    return hero_obj, weapons


def build_lu_qingheng(armature: bpy.types.Object) -> tuple[bpy.types.Object, list[bpy.types.Object]]:
    """陆青蘅 · 荆楚弓营 — 纤细女将体型 + 靛青交领战裙 + 轻皮胸甲 + 高马尾青丝飘带 + 长弓箭囊."""
    sb = SkinBuilder("LuQingheng")
    face_mat = make_face_material("lu")

    # 1. Slender, agile female torso (narrow waist, soft sloped shoulders, graceful hips)
    sb.loft(
        "cream",
        [
            (0.0, 0.0, 0.86, 0.168, 0.125),  # hips
            (0.0, 0.0, 1.04, 0.122, 0.098),  # slender waist!
            (0.0, 0.0, 1.24, 0.162, 0.126),  # bust/ribcage
            (0.0, 0.0, 1.40, 0.168, 0.114),  # delicate shoulders
            (0.0, 0.0, 1.47, 0.072, 0.074),  # slender neck base
        ],
        "torso",
        n=18,
        shape="torso",
        smooth=True,
    )
    # Teal cross-collar upper tunic layer
    sb.loft(
        "teal",
        [
            (0.0, 0.0, 1.05, 0.128, 0.104),
            (0.0, 0.0, 1.27, 0.170, 0.130),
            (0.0, 0.0, 1.42, 0.178, 0.120),
            (0.0, 0.0, 1.46, 0.092, 0.090),
        ],
        "torso",
        n=18,
        shape="torso",
        smooth=True,
    )
    # Light brown leather lamellar chest corselet (snug athletic fit)
    sb.loft(
        "leather",
        [
            (0.0, 0.0, 1.06, 0.136, 0.112),
            (0.0, 0.0, 1.22, 0.176, 0.138),
            (0.0, 0.0, 1.33, 0.172, 0.134),
        ],
        "torso",
        n=16,
        shape="box",
        smooth=False,
        cap_bottom=True,
        cap_top=True,
    )
    for z_l in (1.13, 1.22, 1.31):
        sb.loft(
            "bronze",
            [(0.0, 0.0, z_l, 0.178 if z_l > 1.15 else 0.155, 0.141 if z_l > 1.15 else 0.124),
             (0.0, 0.0, z_l + 0.012, 0.178 if z_l > 1.15 else 0.155, 0.141 if z_l > 1.15 else 0.124)],
            "torso",
            n=16,
            shape="box",
            smooth=False,
        )

    # Asymmetric shoulder armor: Teal & gold scroll pauldron on Right (-X), sleek leather cap on Left (+X)
    sb.loft(
        "teal",
        [
            (-0.205, 0.0, 1.29, 0.088, 0.108),
            (-0.185, 0.0, 1.41, 0.084, 0.100),
            (-0.135, 0.0, 1.45, 0.062, 0.075),
        ],
        "pauldron_R",
        n=12,
        shape="box",
        smooth=True,
        cap_bottom=True,
        cap_top=True,
    )
    sb.loft(
        "gold",
        [(-0.208, 0.0, 1.284, 0.092, 0.112), (-0.206, 0.0, 1.304, 0.092, 0.112)],
        "pauldron_R",
        n=12,
        shape="box",
        smooth=False,
    )
    sb.loft(
        "leather",
        [
            (0.202, 0.0, 1.31, 0.078, 0.098),
            (0.182, 0.0, 1.41, 0.076, 0.092),
        ],
        "pauldron_L",
        n=12,
        shape="box",
        smooth=False,
        cap_bottom=True,
        cap_top=True,
    )

    # 2. Saffron Waist Sash + Trailing Dual Ribbons
    sb.loft(
        "saffron",
        [(0.0, 0.0, 0.96, 0.148, 0.118), (0.0, 0.0, 1.05, 0.136, 0.110)],
        "torso",
        n=18,
        smooth=True,
        cap_bottom=True,
        cap_top=True,
    )
    # Knot + two sweeping saffron sash tails
    sb.sphere("saffron", 0.03, -0.125, 1.00, 0.036, 0.026, 0.034, "torso", n=10, rings=5)
    for ox, ex_t, z_end in [(0.04, 0.085, 0.44), (-0.01, -0.055, 0.56)]:
        sb.sweep(
            "saffron",
            [
                (ox, -0.128, 0.99, 0.028, 0.010),
                (ex_t * 0.65, -0.158, 0.76, 0.034, 0.010),
                (ex_t, -0.180, z_end, 0.042, 0.008),
            ],
            "skirt",
            n=6,
            smooth=True,
        )

    # 3. Sleek Tailored Split Swallowtail Teal Battle Skirt (thin curved shells, not puffy!)
    sb.ribbon_shell(
        "teal",
        "navy_dark",
        [
            (0.0, 0.118, 0.97, 0.158, 0.05),
            (0.0, 0.148, 0.68, 0.215, 0.07),
            (0.0, 0.185, 0.34, 0.275, 0.09),
        ],
        "skirt",
        segs=10,
        thickness=0.012,
        smooth=True,
    )
    # Sleek front-side flaring panels with crisp gold edge trim (front faces -Y -> mat_inner='teal')
    for s in (-1.0, 1.0):
        sb.ribbon_shell(
            "navy_dark",
            "teal",
            [
                (s * 0.115, -0.065, 0.97, 0.068, -0.03),
                (s * 0.165, -0.072, 0.68, 0.092, -0.04),
                (s * 0.215, -0.068, 0.38, 0.075, -0.04),
                (s * 0.255, -0.058, 0.26, 0.024, -0.01),
            ],
            "skirt",
            segs=5,
            thickness=0.011,
            smooth=True,
        )
        sb.sweep(
            "gold",
            [
                (s * 0.055, -0.100, 0.94, 0.008, 0.008),
                (s * 0.105, -0.110, 0.66, 0.008, 0.008),
                (s * 0.175, -0.104, 0.37, 0.008, 0.008),
                (s * 0.255, -0.068, 0.26, 0.006, 0.006),
            ],
            "skirt",
            n=6,
            smooth=True,
        )
        # Small leather hip tasset plates on Right side
        if s < 0:
            for tier in range(3):
                zt = 0.72 + tier * 0.072
                sb.loft(
                    "leather",
                    [(s * 0.162, -0.035, zt, 0.052, 0.095), (s * 0.148, -0.030, zt + 0.064, 0.048, 0.090)],
                    "skirt",
                    n=8,
                    shape="box",
                    smooth=False,
                    cap_bottom=True,
                    cap_top=True,
                )

    # 4. Slender agile limbs + tall sleek leather archer boots
    build_limbs(
        sb,
        arm_sleeve_mat="cream",
        bracer_mat="leather",
        trim_mat="bronze",
        skin_mat="skin_lu",
        pant_mat="navy_dark",
        boot_mat="leather",
        greave_mat=None,
        arm_scale=0.74,
        leg_scale=0.82,
        stance_x=0.102,
        arm_x_off=-0.022,
        boot_top_z=0.47,
        heavy_boots=False,
    )
    # Short teal outer sleeves over cream inner sleeves (clean taper)
    for s, side in ((1.0, "L"), (-1.0, "R")):
        sb.loft(
            "teal",
            [
                (s * 0.228, 0.010, 1.17, 0.066, 0.070),
                (s * 0.195, 0.008, 1.32, 0.064, 0.070),
                (s * 0.168, 0.005, 1.40, 0.058, 0.064),
            ],
            f"arm_{side}",
            n=14,
            smooth=True,
            cap_bottom=True,
        )

    # 5. Graceful Sculpted Head + Sculpted Bangs + High Flowing Ponytail + Teal Silk Ribbons
    build_sculpted_head(sb, face_mat.name, "skin_lu", width=0.106, depth=0.112, height_scale=0.90, jaw_taper=0.66)

    # Hair crown + soft parted front bangs framing her face!
    sb.loft(
        "hair_black",
        [
            (0.0, 0.028, 1.545, 0.110, 0.112),
            (0.0, 0.020, 1.685, 0.116, 0.120),
            (0.0, 0.015, 1.765, 0.102, 0.108),
            (0.0, 0.015, 1.808, 0.058, 0.062),
        ],
        "head",
        n=18,
        smooth=True,
        cap_top=True,
    )
    # Swept front-parted bangs across upper forehead + cheek-framing locks
    for s in (-1.0, 1.0):
        sb.sweep(
            "hair_black",
            [
                (s * 0.010, -0.095, 1.768, 0.024, 0.016),
                (s * 0.072, -0.098, 1.732, 0.026, 0.018),
                (s * 0.112, -0.052, 1.645, 0.020, 0.018),
                (s * 0.106, -0.044, 1.535, 0.008, 0.008),
            ],
            "head",
            n=6,
            smooth=True,
        )
    # Gold phoenix hairband ring
    sb.loft(
        "gold",
        [(0.0, 0.032, 1.790, 0.038, 0.040), (0.0, 0.038, 1.838, 0.040, 0.042)],
        "head",
        n=12,
        smooth=False,
        cap_top=True,
    )
    # Dramatic high sweeping ponytail (bound to `plume` bone!)
    sb.sweep(
        "hair_black",
        [
            (0.0, 0.042, 1.825, 0.038, 0.038),
            (0.09, 0.11, 1.94, 0.072, 0.058),
            (0.24, 0.20, 1.89, 0.076, 0.054),
            (0.36, 0.28, 1.68, 0.052, 0.038),
            (0.46, 0.34, 1.43, 0.028, 0.022),
            (0.54, 0.38, 1.25, 0.008, 0.008),
        ],
        "plume",
        n=10,
        smooth=True,
    )
    # Twin flowing teal silk ribbons
    for idx, (oy, oz) in enumerate([(0.02, 0.0), (0.06, -0.07)]):
        sb.sweep(
            "teal_light" if idx == 0 else "teal",
            [
                (0.02, 0.055, 1.820, 0.016, 0.006),
                (0.14, 0.14 + oy, 1.74 + oz, 0.026, 0.006),
                (0.32, 0.23 + oy, 1.52 + oz, 0.030, 0.005),
                (0.50, 0.31 + oy, 1.29 + oz, 0.018, 0.004),
                (0.60, 0.35 + oy, 1.15 + oz, 0.006, 0.003),
            ],
            "plume",
            n=6,
            smooth=True,
        )

    hero_obj = sb.build_object(armature, {face_mat.name: face_mat})
    weapons = [
        build_weapon_bow(armature, "LuQingheng_Bow"),
        build_prop_quiver(armature, "LuQingheng_Quiver"),
    ]
    return hero_obj, weapons


# ---------------------------------------------------------------------------
# 8. Modular Socket-Mounted Weapons & Back Props (Decoupled from Skins!)
# ---------------------------------------------------------------------------
def _attach_to_socket(obj: bpy.types.Object, armature: bpy.types.Object, bone_name: str,
                      loc=(0.0, 0.0, 0.0), rot=(0.0, 0.0, 0.0)) -> bpy.types.Object:
    obj.parent = armature
    obj.parent_type = "BONE"
    obj.parent_bone = bone_name
    # Note: In Blender, BONE parenting places child origin at the bone's TAIL.
    # Shift back by -bone.length along bone's local Y to anchor precisely at bone HEAD!
    bone = armature.data.bones[bone_name]
    obj.matrix_parent_inverse = Matrix.Translation((0.0, -bone.length, 0.0))
    obj.location = loc
    obj.rotation_euler = rot
    return obj


def build_weapon_dadao(armature: bpy.types.Object, name: str) -> bpy.types.Object:
    """Han Shuo's heavy ring-pommel broad saber (local Z = along blade)."""
    sb = SkinBuilder(name)
    # Grip + ring pommel
    sb.loft("leather_dark", [(0, 0, -0.22, 0.018, 0.022), (0, 0, 0.08, 0.020, 0.024)], "root", n=10, smooth=True, cap_bottom=True)
    sb.loft("gold", [(0, 0, -0.28, 0.036, 0.014), (0, 0, -0.22, 0.028, 0.018)], "root", n=10, smooth=False, cap_bottom=True)
    # Crossguard
    sb.loft("gold", [(0, 0, 0.08, 0.028, 0.072), (0, 0, 0.125, 0.024, 0.068)], "root", n=8, shape="box", smooth=False, cap_bottom=True, cap_top=True)
    # Heavy broadening saber blade
    sb.loft(
        "blade",
        [
            (0.0, 0.0, 0.125, 0.012, 0.036),
            (0.0, -0.008, 0.48, 0.014, 0.048),
            (0.0, -0.022, 0.88, 0.014, 0.068),
            (0.0, -0.005, 1.06, 0.005, 0.014),
        ],
        "root",
        n=6,
        shape="diamond",
        smooth=False,
        cap_top=True,
    )
    obj = sb.build_object(None)
    # Align blade forward & slightly upward in right hand grip (bone +Y is world -Y forward!)
    return _attach_to_socket(obj, armature, "socket_weapon_R", loc=(-0.05, 0.01, 0.0), rot=(math.radians(-115), 0.0, 0.0))


def build_weapon_hanjian(armature: bpy.types.Object, name: str) -> bpy.types.Object:
    """Shen Heng's noble double-edged Han Jian."""
    sb = SkinBuilder(name)
    sb.loft("leather", [(0, 0, -0.20, 0.016, 0.018), (0, 0, 0.07, 0.018, 0.020)], "root", n=10, smooth=True, cap_bottom=True)
    sb.loft("gold", [(0, 0, -0.24, 0.026, 0.026), (0, 0, -0.195, 0.020, 0.020)], "root", n=10, smooth=False, cap_bottom=True)
    sb.loft("gold", [(0, 0, 0.065, 0.022, 0.064), (0, 0, 0.105, 0.020, 0.056)], "root", n=8, shape="box", smooth=False, cap_bottom=True, cap_top=True)
    sb.loft(
        "blade",
        [
            (0.0, 0.0, 0.105, 0.011, 0.028),
            (0.0, 0.0, 0.65, 0.010, 0.024),
            (0.0, 0.0, 0.96, 0.008, 0.019),
            (0.0, 0.0, 1.12, 0.003, 0.005),
        ],
        "root",
        n=6,
        shape="diamond",
        smooth=False,
        cap_top=True,
    )
    obj = sb.build_object(None)
    return _attach_to_socket(obj, armature, "socket_weapon_R", loc=(-0.01, 0.01, 0.0), rot=(math.radians(-112), 0.0, 0.0))


def build_weapon_bow(armature: bpy.types.Object, name: str) -> bpy.types.Object:
    """Lu Qingheng's recurve Han bow (mounted on Left hand socket)."""
    sb = SkinBuilder(name)
    sb.sweep(
        "wood",
        [
            (0.0, 0.16, -0.64, 0.010, 0.012),
            (0.0, 0.02, -0.44, 0.016, 0.022),
            (0.0, -0.06, -0.16, 0.018, 0.026),
            (0.0, -0.02, 0.0, 0.016, 0.024),
            (0.0, -0.06, 0.16, 0.018, 0.026),
            (0.0, 0.02, 0.44, 0.016, 0.022),
            (0.0, 0.16, 0.64, 0.010, 0.012),
        ],
        "root",
        n=8,
        smooth=True,
    )
    # Grip wrap & bowstring
    sb.loft("leather", [(0, -0.02, -0.07, 0.019, 0.027), (0, -0.02, 0.07, 0.019, 0.027)], "root", n=8, smooth=False)
    sb.sweep("cream", [(0.0, 0.155, -0.63, 0.003, 0.003), (0.0, 0.155, 0.63, 0.003, 0.003)], "root", n=4, smooth=False)
    obj = sb.build_object(None)
    return _attach_to_socket(obj, armature, "socket_weapon_L", loc=(-0.02, 0.0, 0.0), rot=(math.radians(170), 0.0, 0.0))


def build_prop_quiver(armature: bpy.types.Object, name: str) -> bpy.types.Object:
    """Lu Qingheng's back quiver with feathered arrows (mounted on socket_back)."""
    sb = SkinBuilder(name)
    sb.loft(
        "leather",
        [(0, 0, -0.26, 0.044, 0.036), (0, 0, 0.22, 0.058, 0.046)],
        "root",
        n=10,
        shape="box",
        smooth=False,
        cap_bottom=True,
        cap_top=True,
    )
    sb.loft("gold", [(0, 0, 0.185, 0.062, 0.050), (0, 0, 0.222, 0.063, 0.051)], "root", n=10, shape="box", smooth=False)
    for ox, oy, h in [(-0.028, 0.0, 0.44), (0.0, 0.012, 0.48), (0.028, -0.006, 0.43), (-0.012, -0.014, 0.46)]:
        sb.loft("wood", [(ox, oy, 0.20, 0.005, 0.005), (ox, oy, h, 0.005, 0.005)], "root", n=5, smooth=False)
        sb.loft("feather", [(ox, oy, h - 0.11, 0.018, 0.005), (ox, oy, h, 0.022, 0.005)], "root", n=4, smooth=False)
    obj = sb.build_object(None)
    return _attach_to_socket(obj, armature, "socket_back", loc=(-0.11, 0.02, -0.02), rot=(math.radians(-42), math.radians(-26), 0.0))


# ---------------------------------------------------------------------------
# 9. Shared Armature Creation & 5 Reusable Animation Clips
# ---------------------------------------------------------------------------
def create_shared_rig(name: str = "RiverMarch_Rig") -> bpy.types.Object:
    arm_data = bpy.data.armatures.new(name)
    arm_data.display_type = "OCTAHEDRAL"
    arm_obj = bpy.data.objects.new(name, arm_data)
    bpy.context.scene.collection.objects.link(arm_obj)
    bpy.context.view_layer.objects.active = arm_obj
    bpy.ops.object.mode_set(mode="EDIT")

    edit_bones = {}
    for bname, parent, head, tail in BONE_DEFS:
        eb = arm_data.edit_bones.new(bname)
        eb.head = head
        eb.tail = tail
        eb.roll = 0.0
        if parent:
            eb.parent = edit_bones[parent]
        edit_bones[bname] = eb

    bpy.ops.object.mode_set(mode="OBJECT")
    for pb in arm_obj.pose.bones:
        pb.rotation_mode = "QUATERNION"
    return arm_obj


def world_euler_to_bone_quat(pose_bone: bpy.types.PoseBone, rx: float, ry: float, rz: float) -> Quaternion:
    """Convert intuitive armature-space Euler (radians) into bone-local quaternion."""
    rest_q = pose_bone.bone.matrix_local.to_quaternion()
    world_q = Euler((rx, ry, rz), "XYZ").to_quaternion()
    return rest_q.inverted() @ world_q @ rest_q


CLIPS: dict[str, tuple[int, int]] = {
    "idle": (1, 24),
    "walk": (25, 48),
    "slash_right": (49, 72),
    "guard": (73, 96),
    "ride_idle": (97, 120),
}


def bake_shared_animations(arm_obj: bpy.types.Object) -> None:
    """Author 5 clean showcase animation clips on the single shared skeleton."""
    arm_obj.animation_data_create()
    action = bpy.data.actions.new("RiverMarch_SharedClips")
    arm_obj.animation_data.action = action
    scene = bpy.context.scene
    scene.render.fps = 24
    scene.frame_start = 1
    scene.frame_end = 120

    def apply_pose(frame: int, rot_map: dict[str, tuple[float, float, float]], pelvis_loc=(0.0, 0.0, 0.0)):
        for pb in arm_obj.pose.bones:
            rx, ry, rz = rot_map.get(pb.name, (0.0, 0.0, 0.0))
            pb.rotation_quaternion = world_euler_to_bone_quat(pb, rx, ry, rz)
            pb.keyframe_insert("rotation_quaternion", frame=frame)
            if pb.name == "pelvis":
                # Convert world offset to pelvis local translation
                rest_inv = pb.bone.matrix_local.to_3x3().inverted()
                pb.location = rest_inv @ Vector(pelvis_loc)
                pb.keyframe_insert("location", frame=frame)

    for clip_name, (f_start, f_end) in CLIPS.items():
        count = f_end - f_start + 1
        for i in range(count):
            frame = f_start + i
            t = i / count  # [0, 1)
            ph = t * tau
            r: dict[str, tuple[float, float, float]] = {}
            ploc = (0.0, 0.0, 0.0)

            if clip_name == "idle":
                breath = sin(ph)
                ploc = (0.0, 0.0, 0.008 * breath)
                r["spine"] = (0.02 + 0.02 * breath, 0.0, 0.0)
                r["chest"] = (-0.02 + 0.025 * breath, 0.0, 0.0)
                r["head"] = (-0.02 * breath, 0.0, 0.03 * sin(ph * 0.5))
                r["upper_arm_L"] = (-0.08, -0.10, 0.05)
                r["lower_arm_L"] = (-0.32, 0.0, 0.08)
                r["upper_arm_R"] = (-0.12, 0.10, -0.05)
                r["lower_arm_R"] = (-0.38, 0.0, -0.06)
                r["thigh_L"] = (-0.04, -0.03, 0.04)
                r["shin_L"] = (0.06, 0.0, 0.0)
                r["thigh_R"] = (0.04, 0.03, -0.04)
                r["shin_R"] = (0.05, 0.0, 0.0)
                r["cape_top"] = (0.06 + 0.05 * sin(ph), 0.0, 0.0)
                r["cape_mid"] = (0.08 + 0.07 * sin(ph - 0.8), 0.0, 0.0)
                r["cape_low"] = (0.06 + 0.08 * sin(ph - 1.5), 0.0, 0.0)
                r["plume"] = (0.05 * sin(ph - 0.4), 0.04 * cos(ph), 0.08 * sin(ph))

            elif clip_name == "walk":
                s = sin(ph)
                c = cos(ph)
                ploc = (0.015 * s, 0.0, -0.025 + 0.032 * abs(c))
                r["pelvis"] = (0.04, 0.03 * s, -0.10 * s)
                r["spine"] = (0.06, -0.02 * s, 0.08 * s)
                r["chest"] = (0.04, -0.02 * s, 0.12 * s)
                r["head"] = (-0.08, 0.0, -0.10 * s)
                # Legs striding cleanly with knee bend
                r["thigh_L"] = (-0.52 * s, -0.02, 0.0)
                r["shin_L"] = (0.08 + 0.72 * max(0.0, c), 0.0, 0.0)
                r["foot_L"] = (-0.20 * max(0.0, c), 0.0, 0.0)
                r["thigh_R"] = (0.52 * s, 0.02, 0.0)
                r["shin_R"] = (0.08 + 0.72 * max(0.0, -c), 0.0, 0.0)
                r["foot_R"] = (-0.20 * max(0.0, -c), 0.0, 0.0)
                # Counter-swinging arms with natural elbow flex
                r["upper_arm_L"] = (0.40 * s - 0.08, -0.10, 0.0)
                r["lower_arm_L"] = (-0.42 - 0.25 * max(0.0, -s), 0.0, 0.0)
                r["upper_arm_R"] = (-0.40 * s - 0.14, 0.10, 0.0)
                r["lower_arm_R"] = (-0.48 - 0.22 * max(0.0, s), 0.0, 0.0)
                # Cape trails behind during walk
                r["cape_top"] = (0.18 + 0.08 * abs(s), 0.0, 0.0)
                r["cape_mid"] = (0.20 + 0.10 * sin(ph * 2 - 0.7), 0.0, 0.0)
                r["cape_low"] = (0.16 + 0.10 * sin(ph * 2 - 1.4), 0.0, 0.0)
                r["plume"] = (0.12 + 0.08 * abs(s), 0.0, 0.10 * s)

            elif clip_name == "slash_right":
                # 0..0.35 windup -> 0.35..0.62 strike -> 0.62..1.0 follow-through & recover
                if t < 0.35:
                    k = _smoothstep(0.0, 0.35, t)
                    swing = -k
                elif t < 0.65:
                    k = _smoothstep(0.35, 0.65, t)
                    swing = -1.0 + 2.15 * k
                else:
                    k = _smoothstep(0.65, 1.0, t)
                    swing = 1.15 * (1.0 - k)
                ploc = (-0.05 * swing, -0.09 * max(0.0, swing), -0.07)
                r["pelvis"] = (0.10, 0.0, 0.22 * swing)
                r["spine"] = (0.12, -0.05 * swing, 0.28 * swing)
                r["chest"] = (0.10, -0.06 * swing, 0.36 * swing)
                r["head"] = (-0.14, 0.0, -0.58 * swing)
                # Right weapon arm wide dramatic slash!
                r["clavicle_R"] = (0.0, 0.15 * max(0.0, -swing), -0.18 * swing)
                r["upper_arm_R"] = (-1.15 - 0.35 * abs(swing), 0.52 - 0.78 * swing, -0.45 * swing)
                r["lower_arm_R"] = (-0.55 + 0.35 * max(0.0, swing), 0.0, 0.20 * swing)
                r["hand_R"] = (-0.35 * swing, 0.0, -0.25 * swing)
                # Left balance arm
                r["upper_arm_L"] = (-0.42 + 0.25 * swing, -0.32, 0.18)
                r["lower_arm_L"] = (-0.78, 0.0, 0.25)
                # Wide combat lunge stance
                r["thigh_L"] = (-0.48, -0.10, 0.10)
                r["shin_L"] = (0.55, 0.0, 0.0)
                r["thigh_R"] = (0.34, 0.10, -0.12)
                r["shin_R"] = (0.38, 0.0, 0.0)
                r["cape_top"] = (0.28, 0.0, -0.35 * swing)
                r["cape_mid"] = (0.24, 0.0, -0.42 * swing)
                r["cape_low"] = (0.22, 0.0, -0.35 * swing)
                r["plume"] = (0.16, 0.0, -0.45 * swing)

            elif clip_name == "guard":
                # Braced defensive guard posture
                hold = _smoothstep(0.0, 0.22, t) * (1.0 - _smoothstep(0.82, 1.0, t))
                ploc = (0.0, 0.04 * hold, -0.10 * hold)
                r["pelvis"] = (0.12 * hold, 0.0, -0.18 * hold)
                r["spine"] = (0.12 * hold, 0.0, 0.12 * hold)
                r["chest"] = (0.08 * hold, 0.0, 0.18 * hold)
                r["head"] = (-0.12 * hold, 0.0, -0.10 * hold)
                # Cross-body raised guard
                r["upper_arm_R"] = (-1.15 * hold, -0.22 * hold, 0.55 * hold)
                r["lower_arm_R"] = (-1.05 * hold, 0.0, 0.35 * hold)
                r["upper_arm_L"] = (-0.95 * hold, 0.18 * hold, -0.40 * hold)
                r["lower_arm_L"] = (-1.10 * hold, 0.0, -0.25 * hold)
                # Braced knees
                r["thigh_L"] = (-0.52 * hold, -0.12 * hold, 0.08 * hold)
                r["shin_L"] = (0.62 * hold, 0.0, 0.0)
                r["thigh_R"] = (0.22 * hold, 0.12 * hold, -0.10 * hold)
                r["shin_R"] = (0.48 * hold, 0.0, 0.0)
                r["cape_top"] = (0.18 * hold, 0.0, 0.0)
                r["cape_mid"] = (0.14 * hold, 0.0, 0.0)

            elif clip_name == "ride_idle":
                # Mounted cavalry seat posture (thighs splayed around saddle, knees bent)
                bob = sin(ph)
                ploc = (0.0, 0.0, -0.20 + 0.018 * bob)
                r["pelvis"] = (0.06, 0.0, 0.0)
                r["spine"] = (0.04 + 0.02 * bob, 0.0, 0.0)
                r["chest"] = (-0.04, 0.0, 0.0)
                r["head"] = (-0.04, 0.0, 0.03 * sin(ph * 0.5))
                # Splayed riding thighs + bent knees + level stirrup feet!
                r["thigh_L"] = (-0.82, -0.44, 0.14)
                r["shin_L"] = (0.98, 0.08, 0.0)
                r["foot_L"] = (-0.18, 0.0, 0.0)
                r["thigh_R"] = (-0.82, 0.44, -0.14)
                r["shin_R"] = (0.98, -0.08, 0.0)
                r["foot_R"] = (-0.18, 0.0, 0.0)
                # Left hand holding reins, Right hand poised with weapon
                r["upper_arm_L"] = (-0.62, -0.12, 0.18)
                r["lower_arm_L"] = (-0.75, 0.0, 0.25)
                r["upper_arm_R"] = (-0.42, 0.24, -0.12)
                r["lower_arm_R"] = (-0.68, 0.0, -0.10)
                # Cape draping behind saddle
                r["cape_top"] = (0.32 + 0.05 * bob, 0.0, 0.0)
                r["cape_mid"] = (0.28 + 0.06 * sin(ph - 0.6), 0.0, 0.0)
                r["cape_low"] = (0.20 + 0.06 * sin(ph - 1.2), 0.0, 0.0)
                r["plume"] = (0.15 + 0.06 * bob, 0.0, 0.08 * sin(ph))

            apply_pose(frame, r, ploc)

    # Mark clip boundaries on Blender timeline
    for cname, (f_start, _) in CLIPS.items():
        scene.timeline_markers.new(cname, frame=f_start)


# ---------------------------------------------------------------------------
# 10. Studio Lighting, GLB Exports & Multi-View Verification Renders
# ---------------------------------------------------------------------------
def setup_studio(scene: bpy.types.Scene) -> bpy.types.Object:
    scene.world = bpy.data.worlds.new("HeroStudio")
    scene.world.use_nodes = True
    bg = scene.world.node_tree.nodes["Background"]
    bg.inputs["Color"].default_value = (0.20, 0.22, 0.26, 1.0)
    bg.inputs["Strength"].default_value = 0.75

    # Clean 3-point studio lighting (warm key, cool fill, golden rim)
    lights = [
        ("KeyLight", (4.5, -5.5, 5.2), 1400, (1.0, 0.96, 0.90), 4.0),
        ("FillLight", (-5.0, -4.0, 3.2), 520, (0.82, 0.90, 1.0), 5.0),
        ("RimLight", (0.5, 6.0, 4.4), 950, (1.0, 0.90, 0.75), 3.2),
    ]
    target = Vector((0.0, 0.0, 1.05))
    for lname, loc, energy, color, size in lights:
        ldata = bpy.data.lights.new(lname, "AREA")
        ldata.energy = energy
        ldata.color = color
        ldata.shape = "DISK"
        ldata.size = size
        lobj = bpy.data.objects.new(lname, ldata)
        scene.collection.objects.link(lobj)
        lobj.location = loc
        lobj.rotation_euler = (target - lobj.location).to_track_quat("-Z", "Y").to_euler()

    cam_data = bpy.data.cameras.new("StudioCam")
    cam_data.type = "ORTHO"
    cam_obj = bpy.data.objects.new("StudioCam", cam_data)
    scene.collection.objects.link(cam_obj)
    scene.camera = cam_obj

    scene.render.engine = "CYCLES"
    scene.cycles.samples = 16
    scene.cycles.use_denoising = True
    scene.render.film_transparent = False
    scene.render.image_settings.color_mode = "RGBA"
    scene.view_settings.view_transform = "AgX"
    return cam_obj


def build_skeleton_visualizer(arm_obj: bpy.types.Object) -> bpy.types.Object:
    """Create a clean visible proxy mesh of the shared skeleton for the showcase render."""
    sb = SkinBuilder("SkeletonPreview")
    for bname, _, head, tail in BONE_DEFS:
        h = Vector(head)
        t = Vector(tail)
        is_sock = bname.startswith("socket_")
        mat = "saffron" if is_sock else "teal_light" if bname.startswith(("cape", "plume")) else "cream"
        r0 = 0.022 if not is_sock else 0.014
        r1 = 0.008
        mid = h.lerp(t, 0.22)
        sb.sweep(mat, [(h.x, h.y, h.z, r1, r1), (mid.x, mid.y, mid.z, r0, r0), (t.x, t.y, t.z, r1 * 0.6, r1 * 0.6)], bname, n=6, smooth=False)
        sb.sphere("gold" if is_sock else "plume_red", h.x, h.y, h.z, 0.024 if not is_sock else 0.020, 0.024 if not is_sock else 0.020, 0.024 if not is_sock else 0.020, bname, n=8, rings=4, smooth=True)
    return sb.build_object(arm_obj)


def export_glbs(rig: bpy.types.Object, heroes: list[tuple[str, bpy.types.Object, list[bpy.types.Object]]]) -> dict[str, dict]:
    """Export: 1) shared_rig.glb (skeleton+clips only) and 2) 3 individual rigged hero GLBs."""
    stats: dict[str, dict] = {}
    scene = bpy.context.scene
    scene.frame_set(1)

    # 1. Export standalone shared rig + animations
    bpy.ops.object.select_all(action="DESELECT")
    rig.select_set(True)
    bpy.context.view_layer.objects.active = rig
    rig_path = OUT / "shared_rig.glb"
    bpy.ops.export_scene.gltf(
        filepath=str(rig_path),
        export_format="GLB",
        use_selection=True,
        export_animations=True,
        export_skins=True,
    )
    stats["shared_rig"] = {
        "bones": len(rig.data.bones),
        "frames": 120,
        "clips": list(CLIPS.keys()),
        "glb_kb": round(rig_path.stat().st_size / 1024, 1),
    }

    # 2. Export each hero skin + its socket weapons bound to the shared rig
    for label, hero_obj, weapons in heroes:
        bpy.ops.object.select_all(action="DESELECT")
        rig.select_set(True)
        hero_obj.select_set(True)
        for w in weapons:
            w.select_set(True)
        bpy.context.view_layer.objects.active = rig

        # Export skin-only (no animations baked in, proving skin/rig separation!)
        skin_path = OUT / f"{label}_skin.glb"
        bpy.ops.export_scene.gltf(
            filepath=str(skin_path),
            export_format="GLB",
            use_selection=True,
            export_animations=False,
            export_skins=True,
        )
        # Export ready-to-preview GLB (with shared clips attached)
        full_path = OUT / f"{label}.glb"
        bpy.ops.export_scene.gltf(
            filepath=str(full_path),
            export_format="GLB",
            use_selection=True,
            export_animations=True,
            export_skins=True,
        )

        body_tris = sum(len(p.vertices) - 2 for p in hero_obj.data.polygons)
        weapon_tris = sum(sum(len(p.vertices) - 2 for p in w.data.polygons) for w in weapons)
        stats[label] = {
            "vertices": len(hero_obj.data.vertices),
            "triangles": body_tris,
            "weapon_triangles": weapon_tris,
            "skin_only_kb": round(skin_path.stat().st_size / 1024, 1),
            "full_with_clips_kb": round(full_path.stat().st_size / 1024, 1),
        }
    return stats


def make_display_copy(rig: bpy.types.Object, hero_obj: bpy.types.Object, weapons: list[bpy.types.Object],
                      x: float, y: float, rot_z: float, frame: int) -> list[bpy.types.Object]:
    """Duplicate rig+skin+weapons for side-by-side multi-pose studio renders, sharing the SAME action."""
    new_rig = rig.copy()
    new_rig.data = rig.data
    new_rig.animation_data_clear()
    new_rig.animation_data_create()
    new_rig.animation_data.action = rig.animation_data.action
    new_rig.location = (x, y, 0.0)
    new_rig.rotation_euler = (0.0, 0.0, rot_z)
    new_rig.hide_render = False
    new_rig.hide_viewport = False
    bpy.context.scene.collection.objects.link(new_rig)

    # Shift NLA/frame via driver-free direct pose copy at target frame
    bpy.context.scene.frame_set(frame)
    pose_cache = {
        pb.name: (pb.location.copy(), pb.rotation_quaternion.copy())
        for pb in rig.pose.bones
    }
    new_rig.animation_data_clear()
    for pb in new_rig.pose.bones:
        pb.rotation_mode = "QUATERNION"
        loc, quat = pose_cache[pb.name]
        pb.location = loc
        pb.rotation_quaternion = quat

    created = [new_rig]
    new_hero = hero_obj.copy()
    new_hero.data = hero_obj.data
    new_hero.parent = new_rig
    new_hero.hide_render = False
    new_hero.hide_viewport = False
    for mod in new_hero.modifiers:
        if mod.type == "ARMATURE":
            mod.object = new_rig
    bpy.context.scene.collection.objects.link(new_hero)
    created.append(new_hero)

    for w in weapons:
        nw = w.copy()
        nw.data = w.data
        nw.parent = new_rig
        nw.parent_type = "BONE"
        nw.parent_bone = w.parent_bone
        nw.matrix_parent_inverse = w.matrix_parent_inverse.copy()
        nw.location = w.location.copy()
        nw.rotation_euler = w.rotation_euler.copy()
        nw.hide_render = False
        nw.hide_viewport = False
        bpy.context.scene.collection.objects.link(nw)
        created.append(nw)
    return created


def render_previews(
    scene: bpy.types.Scene,
    cam: bpy.types.Object,
    rig: bpy.types.Object,
    heroes: list[tuple[str, bpy.types.Object, list[bpy.types.Object]]],
    skel_mesh: bpy.types.Object,
) -> None:
    """Render 3 studio inspection sheets: lineup_front, lineup_back, and action_poses."""
    # Hide original live rig + skins during staged renders (re-shown before saving .blend)
    originals = [rig, skel_mesh] + [h for _, h, _ in heroes] + [w for _, _, ws in heroes for w in ws]
    for o in originals:
        o.hide_render = True

    def clear_temp(objs: list[bpy.types.Object]):
        for o in objs:
            bpy.data.objects.remove(o, do_unlink=True)

    # --- 1. Front Lineup: [Shared Skeleton] + [Han Shuo] + [Shen Heng] + [Lu Qingheng] ---
    skel_temp = make_display_copy(rig, skel_mesh, [], -2.35, 0.0, 0.22, 6)
    temp: list[bpy.types.Object] = []
    xs = [-0.85, 0.72, 2.25]
    for (label, h, ws), x in zip(heroes, xs):
        temp += make_display_copy(rig, h, ws, x, 0.0, 0.20, 6)

    cam.data.ortho_scale = 6.3
    cam.location = (0.0, -9.0, 1.85)
    cam.rotation_euler = (Vector((0.0, 0.0, 1.04)) - cam.location).to_track_quat("-Z", "Y").to_euler()
    scene.render.resolution_x, scene.render.resolution_y = 1800, 820
    scene.render.filepath = str(OUT / "lineup_front.png")
    bpy.ops.render.render(write_still=True)

    # --- 2. Back Lineup (Third-Person Camera Perspective, 3 Generals Cleanly Centered) ---
    clear_temp(skel_temp)
    cam.data.ortho_scale = 5.2
    cam.location = (0.72, 8.8, 2.25)
    cam.rotation_euler = (Vector((0.72, 0.0, 1.02)) - cam.location).to_track_quat("-Z", "Y").to_euler()
    scene.render.resolution_x, scene.render.resolution_y = 1600, 820
    scene.render.filepath = str(OUT / "lineup_back.png")
    bpy.ops.render.render(write_still=True)
    clear_temp(temp)

    # --- 3. Multi-Pose Proof Sheet: 1 Skeleton Driving All 3 Skins in Action! ---
    # Row layout: Han Shuo (slash_right), Shen Heng (guard), Lu Qingheng (walk),
    # plus Han Shuo (ride_idle) on right to verify cavalry seating!
    temp = []
    showcase = [
        (heroes[0], -2.35, 0.35, 62),  # Han Shuo: mid-slash!
        (heroes[1], -0.78, -0.35, 84), # Shen Heng: braced guard!
        (heroes[2], 0.80, 0.42, 31),   # Lu Qingheng: mid-stride walk!
        (heroes[0], 2.38, -0.58, 108), # Han Shuo: ride_idle seated pose!
    ]
    for (label, h, ws), x, rz, frame in showcase:
        temp += make_display_copy(rig, h, ws, x, 0.0, rz, frame)

    cam.data.ortho_scale = 6.6
    cam.location = (0.0, -9.5, 2.15)
    cam.rotation_euler = (Vector((0.0, 0.0, 1.00)) - cam.location).to_track_quat("-Z", "Y").to_euler()
    scene.render.resolution_x, scene.render.resolution_y = 1800, 820
    scene.render.filepath = str(OUT / "action_poses.png")
    bpy.ops.render.render(write_still=True)
    clear_temp(temp)

    # Restore originals neatly spaced for .blend inspection
    for o in originals:
        o.hide_render = False
    skel_mesh.hide_viewport = True
    skel_mesh.hide_render = True
    scene.frame_set(1)


def main() -> None:
    OUT.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene

    # 1. Build 1 Shared Skeleton + 5 Shared Animation Clips
    rig = create_shared_rig("RiverMarch_Rig")
    bake_shared_animations(rig)

    # 2. Build 3 Distinct Hero Skins bound to the EXACT same skeleton
    han_obj, han_w = build_han_shuo(rig)
    shen_obj, shen_w = build_shen_heng(rig)
    lu_obj, lu_w = build_lu_qingheng(rig)
    heroes = [
        ("HanShuo", han_obj, han_w),
        ("ShenHeng", shen_obj, shen_w),
        ("LuQingheng", lu_obj, lu_w),
    ]
    skel_mesh = build_skeleton_visualizer(rig)

    # 3. Export GLBs (1 shared_rig + 3 skins) & gather stats
    stats = export_glbs(rig, heroes)
    (OUT / "stats.json").write_text(json.dumps(stats, indent=2, ensure_ascii=False), encoding="utf-8")

    # 4. Studio lighting & verification renders
    cam = setup_studio(scene)
    render_previews(scene, cam, rig, heroes, skel_mesh)

    # 5. Save editable .blend (all 3 skins live on the single rig — toggle visibility to swap!)
    # Show HanShuo by default; hide ShenHeng & LuQingheng in viewport so user can toggle cleanly
    for label, h, ws in heroes[1:]:
        h.hide_viewport = True
        for w in ws:
            w.hide_viewport = True
    bpy.context.preferences.filepaths.save_version = 0
    bpy.ops.wm.save_as_mainfile(filepath=str(OUT / "rigged_generals.blend"), compress=True, relative_remap=False)
    print(json.dumps(stats, indent=2, ensure_ascii=False))


if __name__ == "__main__":
    main()
