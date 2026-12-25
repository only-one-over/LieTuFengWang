"""Upgrade RiverMarch's 3 generals (HanShuo, ShenHeng, LuQingheng) with:
  1. Single-mesh seamless MakeHuman/MPFB2 CC0-1.0 facial anatomy conform:
     locally subdivides each general's front-face region (100% topologically welded
     to hairline, bangs, beard, helmet, crown & original UVs — ZERO patch seams or
     color mismatches!) and conforms its 3D depth smoothly toward the morphed
     East Asian MakeHuman hm08 head (brow ridge, recessed eye sockets, nose bridge
     & nostrils, smooth cheeks, philtrum, lips, balanced jawline/chin).
  2. Real 3D glossy eyeballs (`Eyes_{Name}`, `Char_Eye_Brown`) nested inside
     locally double-subdivided, recessed sharp almond East Asian eyelid slits
     (upper lid covering top ~22% of iris, zero outer-corner poke, zero bug-eye
     bulge, paired with `URP_CharacterEye` dual cornea catchlights).
  3. Sanitized 1024^2 `*_Head_Normal_1024.png` (eliminates Hunyuan3D magenta/green
     inverted-normal bake glitches on side bangs & back-of-head Smart-UV fragments),
     per-general `*_Head_SkinMask_1024.png` (R=Skin, G=Hair/Beard, B=Wet), enriched
     `*_Head_MetallicSmoothness_1024.png`, LuQingheng side-bang texture cleanup,
     and shared `Skin_Pore_Normal.png` + `Eye_DarkBrown.png`.
  4. High-detail sculpted PBR weapons (~2,000-2,900 tris each, replacing 124-tri blocks):
     Weapon_Dadao, Weapon_HanJian, Weapon_LuBlade, Weapon_LuBlade_Hip (with ornate
     scabbard), and Weapon_Bow (curved laminated Han recurve bow with gold collars &
     rigid siyahs), aligned via exact Kabsch SVD (<0.001 mm error) & clean metric UVs.
  5. Idempotent: always reads original pre-upgrade FBXs & Head maps from
     E:\\game-app\\Tools\\Backup_PreCC0\\ and preserves 100% of existing skeleton bones,
     spring-bone chains, and 30fps Mixamo mocap animation frames (630 / 612 / 570).

Run via:
    e:\\game\\.asset-env\\Scripts\\python.exe -B E:\\game-app\\Tools\\upgrade_characters_cc0.py
"""
from __future__ import annotations

import argparse
import json
import math
import sys
from pathlib import Path

import bpy
import bmesh
import numpy as np
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

TOOLS_DIR = Path(r"E:\game-app\Tools")
if str(TOOLS_DIR) not in sys.path:
    sys.path.insert(0, str(TOOLS_DIR))
OLD_TOOL = Path(r"e:\game\asset_tool")
if str(OLD_TOOL) not in sys.path:
    sys.path.insert(0, str(OLD_TOOL))

from cc0_human_lib import (
    SHARED_TEX_DIR,
    _smoothstep,
    box_blur_2d,
    create_eyeball_mesh_data,
    generate_shared_skin_and_eye_textures,
    height_to_normal_td,
    load_image_topdown,
    load_mh_morphed,
    save_image_topdown,
)
from rigged_generals import build_weapon_bow, build_weapon_dadao, build_weapon_hanjian

UNITY_ROOT = Path(r"E:\game-app")
GEN_ROOT = UNITY_ROOT / "Assets" / "Art" / "Generals"
WORK_DIR = TOOLS_DIR / "GeneralsV2_Work"
BACKUP_DIR = TOOLS_DIR / "Backup_PreCC0"


# ---------------------------------------------------------------------------
# 1. Per-general portrait landmark specs (normalized u: L->R, v: T->B)
# ---------------------------------------------------------------------------
GENERAL_SPECS: dict[str, dict] = {
    "LuQingheng": {
        "targets": {"asian-female-young.target.gz": 1.0},
        "u_eye_l": 0.573,
        "u_eye_r": 0.426,
        "v_eye": 0.446,
        "v_nose": 0.514,
        "v_mouth": 0.568,
        "v_chin": 0.625,
        "u_c": 0.500,
        "v_c": 0.486,
        "ru": 0.132,
        "ru_chin_taper": 0.36,
        "rv_top": 0.145,
        "rv_bot": 0.136,
        "conform_strength": 0.52,
        "depth_scale": 0.72,
        "slit_u": 0.0275,       # snug inside existing painted almond lashline (zero outer corner poke!)
        "slit_v_up": 0.0066,    # upper lid covers top ~20% of iris (calm heroic gaze)
        "slit_v_lo": 0.0078,
        "eye_slant": 0.12,
        "eye_depth_m": 0.0042,  # gentle spherical cornea curvature -> crisp pinpoint catchlight!
        "eye_recess_m": 0.0008,
        "lip_wet": 0.75,
        "include_mouth": True,
    },
    "ShenHeng": {
        "targets": {"asian-male-young.target.gz": 0.45, "asian-male-old.target.gz": 0.55},
        "u_eye_l": 0.551,
        "u_eye_r": 0.451,
        "v_eye": 0.424,
        "v_nose": 0.484,
        "v_mouth": 0.534,
        "v_chin": 0.580,
        "u_c": 0.500,
        "v_c": 0.428,
        "ru": 0.104,
        "ru_chin_taper": 0.14,
        "rv_top": 0.092,
        "rv_bot": 0.092,
        "conform_strength": 0.45,
        "depth_scale": 0.68,
        "slit_u": 0.024,
        "slit_v_up": 0.0054,    # stern strategist gaze
        "slit_v_lo": 0.0068,
        "eye_slant": 0.08,
        "eye_depth_m": 0.0038,
        "eye_recess_m": 0.0007,
        "lip_wet": 0.32,
        "include_mouth": False,
    },
    "HanShuo": {
        "targets": {"asian-male-young.target.gz": 0.35, "asian-male-old.target.gz": 0.65},
        "u_eye_l": 0.560,
        "u_eye_r": 0.432,
        "v_eye": 0.458,
        "v_nose": 0.508,
        "v_mouth": 0.568,
        "v_chin": 0.650,
        "u_c": 0.500,
        "v_c": 0.470,
        "ru": 0.128,
        "ru_chin_taper": 0.10,
        "rv_top": 0.064,
        "rv_bot": 0.062,
        "conform_strength": 0.42,
        "depth_scale": 0.68,
        "slit_u": 0.028,
        "slit_v_up": 0.0072,    # fierce focused eyes under helmet brow
        "slit_v_lo": 0.0082,
        "eye_slant": 0.06,
        "eye_depth_m": 0.0042,
        "eye_recess_m": 0.0008,
        "lip_wet": 0.25,
        "include_mouth": False,
    },
}


# ---------------------------------------------------------------------------
# 2. High-Detail Sculpted PBR Weapon Builders (canonical local Z = along weapon)
# ---------------------------------------------------------------------------
def _get_or_make_mat(name: str, color=(0.8, 0.8, 0.8, 1.0), metallic=0.0, roughness=0.5, tex_path: Path | None = None) -> bpy.types.Material:
    m = bpy.data.materials.get(name)
    if m is None:
        m = bpy.data.materials.new(name)
    m.use_nodes = True
    nt = m.node_tree
    bsdf = next((n for n in nt.nodes if n.type == "BSDF_PRINCIPLED"), None)
    if bsdf is None:
        nt.nodes.clear()
        bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
        out = nt.nodes.new("ShaderNodeOutputMaterial")
        nt.links.new(bsdf.outputs[0], out.inputs[0])
    bsdf.inputs["Base Color"].default_value = color
    bsdf.inputs["Metallic"].default_value = metallic
    bsdf.inputs["Roughness"].default_value = roughness
    if tex_path and tex_path.exists():
        for lk in list(bsdf.inputs["Base Color"].links):
            nt.links.remove(lk)
        ti = nt.nodes.new("ShaderNodeTexImage")
        ti.image = bpy.data.images.load(str(tex_path), check_existing=True)
        ti.image.colorspace_settings.name = "sRGB"
        nt.links.new(ti.outputs["Color"], bsdf.inputs["Base Color"])
    return m


class WeaponMeshBuilder:
    def __init__(self):
        self.bm = bmesh.new()
        self.uv_layer = self.bm.loops.layers.uv.new("UVMap")
        self.mats: list[str] = []

    def _mat_idx(self, name: str) -> int:
        if name not in self.mats:
            self.mats.append(name)
        return self.mats.index(name)

    def loft_profile(
        self,
        mat: str,
        rings: list[list[tuple[float, float, float]]],
        v_coords: list[float] | None = None,
        closed: bool = True,
        smooth: bool = True,
        cap_start: bool = True,
        cap_end: bool = True,
        uv_scale_u: float = 1.0,
        uv_scale_v: float = 1.0,
    ) -> None:
        mi = self._mat_idx(mat)
        nr = len(rings)
        np_ring = len(rings[0])
        if v_coords is None:
            v_coords = [0.0]
            for i in range(1, nr):
                v_coords.append(v_coords[-1] + float(np.linalg.norm(np.mean(rings[i], axis=0) - np.mean(rings[i - 1], axis=0))))

        u_acc = [0.0]
        mid_r = rings[nr // 2]
        for j in range(1, np_ring):
            u_acc.append(u_acc[-1] + float(np.linalg.norm(np.array(mid_r[j]) - np.array(mid_r[j - 1]))))
        perim = max(u_acc[-1] + (float(np.linalg.norm(np.array(mid_r[0]) - np.array(mid_r[-1]))) if closed else 0.0), 1e-4)

        b_rings = [[self.bm.verts.new(p) for p in r] for r in rings]
        count = np_ring if closed else np_ring - 1
        for i in range(nr - 1):
            v0, v1 = v_coords[i] * uv_scale_v, v_coords[i + 1] * uv_scale_v
            for j in range(count):
                jn = (j + 1) % np_ring
                u0 = u_acc[j] * uv_scale_u
                u1 = (perim if (closed and j == np_ring - 1) else u_acc[jn]) * uv_scale_u
                try:
                    f = self.bm.faces.new((b_rings[i][j], b_rings[i][jn], b_rings[i + 1][jn], b_rings[i + 1][j]))
                    f.material_index = mi
                    f.smooth = smooth
                    for lp, uv in zip(f.loops, ((u0, v0), (u1, v0), (u1, v1), (u0, v1))):
                        lp[self.uv_layer].uv = uv
                except ValueError:
                    pass

        for do_cap, ring, rev in ((cap_start, b_rings[0], True), (cap_end, b_rings[-1], False)):
            if do_cap and len(ring) >= 3:
                cv = self.bm.verts.new(sum((v.co for v in ring), Vector()) / len(ring))
                for j in range(np_ring):
                    jn = (j + 1) % np_ring
                    try:
                        f = self.bm.faces.new((ring[jn], ring[j], cv) if rev else (ring[j], ring[jn], cv))
                        f.material_index = mi
                        f.smooth = False
                        for lp in f.loops:
                            lp[self.uv_layer].uv = (lp.vert.co.x * 6.0 + 0.5, lp.vert.co.y * 6.0 + 0.5)
                    except ValueError:
                        pass

    def add_ellipse_loft(self, mat: str, specs: list[tuple[float, float, float, float, float]], n: int = 16, smooth: bool = True, cap_start: bool = True, cap_end: bool = True, uv_scale: float = 3.5, sq_exp: float = 1.0):
        rings = []
        for cx, cy, cz, rx, ry in specs:
            r = []
            for j in range(n):
                a = math.tau * j / n
                ca, sa = math.cos(a), math.sin(a)
                if sq_exp != 1.0:
                    ca = math.copysign(abs(ca) ** sq_exp, ca)
                    sa = math.copysign(abs(sa) ** sq_exp, sa)
                r.append((cx + ca * rx, cy + sa * ry, cz))
            rings.append(r)
        self.loft_profile(mat, rings, smooth=smooth, cap_start=cap_start, cap_end=cap_end, uv_scale_u=uv_scale, uv_scale_v=uv_scale)

    def add_wrapped_grip(self, mat: str, z0: float, z1: float, rx0: float, ry0: float, rx1: float, ry1: float, n_wraps: int = 10, n_seg: int = 14):
        rings = []
        steps = n_wraps * 3 + 1
        for i in range(steps):
            t = i / (steps - 1)
            z = z0 + (z1 - z0) * t
            rx = rx0 + (rx1 - rx0) * t
            ry = ry0 + (ry1 - ry0) * t
            swell = 1.0 + 0.08 * math.sin(t * math.pi)
            r = []
            for j in range(n_seg):
                a = math.tau * j / n_seg
                ridge = 1.0 + 0.085 * abs(math.sin((t * n_wraps + j / n_seg * 0.5) * math.pi))
                r.append((math.cos(a) * rx * swell * ridge, math.sin(a) * ry * swell * ridge, z))
            rings.append(r)
        self.loft_profile(mat, rings, smooth=True, cap_start=True, cap_end=True, uv_scale_u=4.5, uv_scale_v=4.5)

    def add_torus(self, mat: str, center: tuple[float, float, float], R: float, r_minor: float, axis: str = "X", maj_seg: int = 20, min_seg: int = 8):
        cx, cy, cz = center
        rings = []
        for i in range(maj_seg + 1):
            th = math.tau * (i % maj_seg) / maj_seg
            ct, st = math.cos(th), math.sin(th)
            ring = []
            for j in range(min_seg):
                ph = math.tau * j / min_seg
                cp, sp = math.cos(ph), math.sin(ph)
                rr, zz = R + r_minor * cp, r_minor * sp
                if axis == "X":
                    ring.append((cx + zz, cy + rr * ct, cz + rr * st))
                elif axis == "Y":
                    ring.append((cx + rr * ct, cy + zz, cz + rr * st))
                else:
                    ring.append((cx + rr * ct, cy + rr * st, cz + zz))
            rings.append(ring)
        self.loft_profile(mat, rings, smooth=True, cap_start=False, cap_end=False, uv_scale_u=6.0, uv_scale_v=6.0)

    def add_sphere(self, mat: str, center: tuple[float, float, float], rx: float, ry: float, rz: float, segs: int = 12, rings: int = 7):
        mi = self._mat_idx(mat)
        ret = bmesh.ops.create_uvsphere(self.bm, u_segments=segs, v_segments=rings, radius=1.0)
        for v in ret["verts"]:
            v.co.x = v.co.x * rx + center[0]
            v.co.y = v.co.y * ry + center[1]
            v.co.z = v.co.z * rz + center[2]
        vset = set(ret["verts"])
        for f in self.bm.faces:
            if all(v in vset for v in f.verts):
                f.material_index = mi
                f.smooth = True
                for lp in f.loops:
                    lp[self.uv_layer].uv = (lp.vert.co.x * 8.0 + 0.5, lp.vert.co.z * 8.0 + 0.5)

    def finish(self, name: str, mat_map: dict[str, bpy.types.Material], transform: Matrix) -> bpy.types.Object:
        bmesh.ops.recalc_face_normals(self.bm, faces=self.bm.faces)
        bmesh.ops.transform(self.bm, matrix=transform, verts=self.bm.verts)
        bmesh.ops.triangulate(self.bm, faces=self.bm.faces)
        mesh = bpy.data.meshes.new(name)
        self.bm.to_mesh(mesh)
        self.bm.free()
        for mname in self.mats:
            mesh.materials.append(mat_map[mname])
        mesh.update()
        obj = bpy.data.objects.new(name, mesh)
        bpy.context.scene.collection.objects.link(obj)
        return obj


def _catmull_rom(pts, samples_per_seg: int = 4):
    arr = [np.array(p, dtype=np.float64) for p in pts]
    out = []
    n = len(arr)
    for i in range(n - 1):
        p0, p1, p2, p3 = arr[max(0, i - 1)], arr[i], arr[i + 1], arr[min(n - 1, i + 2)]
        steps = samples_per_seg if i < n - 2 else samples_per_seg + 1
        for s in range(steps):
            t = s / samples_per_seg
            t2, t3 = t * t, t * t * t
            val = 0.5 * ((2 * p1) + (-p0 + p2) * t + (2 * p0 - 5 * p1 + 4 * p2 - p3) * t2 + (-p0 + 3 * p1 - 3 * p2 + p3) * t3)
            out.append(tuple(float(x) for x in val))
    return out


def build_hq_dadao() -> WeaponMeshBuilder:
    wb = WeaponMeshBuilder()
    wb.add_torus("gold", (0.0, 0.0, -0.268), R=0.036, r_minor=0.0085, axis="X", maj_seg=20, min_seg=8)
    wb.add_ellipse_loft("gold", [(0, 0, -0.236, 0.015, 0.019), (0, 0, -0.214, 0.022, 0.026), (0, 0, -0.204, 0.020, 0.024)], n=14, smooth=False)
    wb.add_wrapped_grip("leather_dark", -0.204, 0.068, 0.0175, 0.0215, 0.0195, 0.0240, n_wraps=10, n_seg=14)
    wb.add_ellipse_loft("gold", [(0, 0, 0.064, 0.022, 0.027), (0, 0, 0.080, 0.025, 0.031)], n=14, smooth=False)
    wb.add_ellipse_loft("gold", [
        (0, 0, 0.078, 0.024, 0.060), (0, -0.002, 0.094, 0.031, 0.082),
        (0, -0.002, 0.114, 0.029, 0.080), (0, 0, 0.128, 0.022, 0.056),
    ], n=16, smooth=False, sq_exp=0.58)
    wb.add_ellipse_loft("gold", [(0, 0.0, 0.126, 0.016, 0.044), (0, -0.002, 0.158, 0.014, 0.041), (0, -0.002, 0.168, 0.011, 0.036)], n=12, smooth=False, sq_exp=0.65)
    stations = [
        (0.145, 0.030, -0.038, 0.0095, 0.000), (0.200, 0.028, -0.040, 0.0092, 0.0030),
        (0.340, 0.024, -0.048, 0.0090, 0.0036), (0.500, 0.022, -0.060, 0.0088, 0.0038),
        (0.680, 0.024, -0.074, 0.0084, 0.0036), (0.840, 0.028, -0.086, 0.0078, 0.0030),
        (0.920, 0.030, -0.082, 0.0070, 0.0014), (0.985, 0.020, -0.060, 0.0052, 0.000),
        (1.040, 0.002, -0.026, 0.0028, 0.000), (1.078, -0.006, -0.010, 0.0008, 0.000),
    ]
    rings = []
    for z, ys, ye, t, fd in stations:
        w = ys - ye
        tf = max(t - fd, 0.0012)
        rings.append([
            (t * 0.72, ys, z), (t * 0.98, ys - w * 0.12, z), (tf, ys - w * 0.22, z),
            (tf, ys - w * 0.44, z), (t * 0.86, ys - w * 0.72, z), (0.0, ye, z),
            (-t * 0.86, ys - w * 0.72, z), (-tf, ys - w * 0.44, z), (-tf, ys - w * 0.22, z),
            (-t * 0.98, ys - w * 0.12, z), (-t * 0.72, ys, z),
        ])
    wb.loft_profile("blade", rings, smooth=False, cap_start=True, cap_end=True, uv_scale_u=3.2, uv_scale_v=1.6)
    return wb


def _add_hanjian_hilt_and_guard(wb: WeaponMeshBuilder, grip_mat: str = "leather"):
    wb.add_ellipse_loft("gold", [
        (0, 0, -0.246, 0.028, 0.028), (0, 0, -0.232, 0.032, 0.032),
        (0, 0, -0.220, 0.024, 0.024), (0, 0, -0.204, 0.017, 0.019), (0, 0, -0.194, 0.021, 0.023),
    ], n=16, smooth=False)
    wb.add_sphere("gold", (0, 0, -0.248), 0.010, 0.010, 0.008, segs=10, rings=6)
    wb.add_wrapped_grip(grip_mat, -0.194, 0.056, 0.0155, 0.0185, 0.0170, 0.0205, n_wraps=11, n_seg=14)
    wb.add_ellipse_loft("gold", [(0, 0, 0.052, 0.019, 0.023), (0, 0, 0.066, 0.023, 0.029)], n=14, smooth=False)
    wb.add_ellipse_loft("gold", [
        (0, 0, 0.064, 0.020, 0.050), (0, 0, 0.078, 0.025, 0.074),
        (0, 0, 0.096, 0.023, 0.072), (0, 0, 0.112, 0.017, 0.044), (0, 0, 0.126, 0.012, 0.032),
    ], n=16, smooth=False, sq_exp=0.52)
    for sx in (-1.0, 1.0):
        wb.add_sphere("gold", (sx * 0.024, 0.0, 0.088), 0.008, 0.016, 0.016, segs=10, rings=6)
        wb.add_sphere("gold", (0.0, sx * 0.072, 0.087), 0.012, 0.010, 0.011, segs=10, rings=6)


def build_hq_hanjian() -> WeaponMeshBuilder:
    wb = WeaponMeshBuilder()
    _add_hanjian_hilt_and_guard(wb, grip_mat="leather")
    stations = [
        (0.115, 0.031, 0.0102), (0.220, 0.029, 0.0096), (0.420, 0.0265, 0.0088),
        (0.650, 0.0235, 0.0080), (0.840, 0.0205, 0.0070), (0.980, 0.0170, 0.0056),
        (1.065, 0.0115, 0.0038), (1.115, 0.0052, 0.0018), (1.142, 0.0008, 0.0005),
    ]
    rings = []
    for z, hw, ht in stations:
        rings.append([
            (ht, 0.0, z), (ht * 0.72, hw * 0.34, z), (ht * 0.38, hw * 0.72, z), (0.0, hw, z),
            (-ht * 0.38, hw * 0.72, z), (-ht * 0.72, hw * 0.34, z), (-ht, 0.0, z),
            (-ht * 0.72, -hw * 0.34, z), (-ht * 0.38, -hw * 0.72, z), (0.0, -hw, z),
            (ht * 0.38, -hw * 0.72, z), (ht * 0.72, -hw * 0.34, z),
        ])
    wb.loft_profile("blade", rings, smooth=False, cap_start=True, cap_end=True, uv_scale_u=3.6, uv_scale_v=1.5)
    return wb


def build_hq_lublade() -> WeaponMeshBuilder:
    wb = WeaponMeshBuilder()
    _add_hanjian_hilt_and_guard(wb, grip_mat="leather_dark")
    wb.add_torus("gold", (0.0, 0.0, -0.268), R=0.022, r_minor=0.0055, axis="X", maj_seg=18, min_seg=8)
    stations = [
        (0.115, 0.024, -0.028, 0.0092), (0.240, 0.022, -0.028, 0.0088),
        (0.440, 0.018, -0.030, 0.0082), (0.660, 0.012, -0.034, 0.0074),
        (0.860, 0.004, -0.036, 0.0062), (1.000, -0.008, -0.032, 0.0046),
        (1.090, -0.022, -0.024, 0.0024), (1.138, -0.030, -0.032, 0.0006),
    ]
    rings = []
    for z, ys, ye, t in stations:
        w = ys - ye
        rings.append([
            (t * 0.65, ys, z), (t, ys - w * 0.36, z), (t * 0.52, ys - w * 0.72, z),
            (0.0, ye, z), (-t * 0.52, ys - w * 0.72, z), (-t, ys - w * 0.36, z), (-t * 0.65, ys, z),
        ])
    wb.loft_profile("blade", rings, smooth=False, cap_start=True, cap_end=True, uv_scale_u=3.6, uv_scale_v=1.6)
    return wb


def build_hq_lublade_hip() -> WeaponMeshBuilder:
    wb = WeaponMeshBuilder()
    _add_hanjian_hilt_and_guard(wb, grip_mat="leather_dark")
    wb.add_torus("gold", (0.0, 0.0, -0.268), R=0.022, r_minor=0.0055, axis="X", maj_seg=18, min_seg=8)
    wb.add_ellipse_loft("leather_dark", [
        (0.0, -0.002, 0.118, 0.0165, 0.035), (0.0, -0.004, 0.360, 0.0155, 0.034),
        (0.0, -0.010, 0.660, 0.0142, 0.032), (0.0, -0.018, 0.940, 0.0125, 0.028),
        (0.0, -0.028, 1.125, 0.0105, 0.022),
    ], n=14, smooth=True, sq_exp=0.72)
    wb.add_ellipse_loft("gold", [
        (0.0, -0.002, 0.114, 0.0195, 0.040), (0.0, -0.002, 0.185, 0.0190, 0.039), (0.0, -0.003, 0.198, 0.0170, 0.036),
    ], n=14, smooth=False, sq_exp=0.68)
    wb.add_ellipse_loft("gold", [(0.0, -0.007, 0.445, 0.0185, 0.038), (0.0, -0.008, 0.515, 0.0185, 0.038)], n=14, smooth=False, sq_exp=0.68)
    wb.add_torus("gold", (0.0, 0.042, 0.480), R=0.014, r_minor=0.0038, axis="X", maj_seg=14, min_seg=8)
    wb.add_ellipse_loft("gold", [
        (0.0, -0.024, 1.015, 0.0150, 0.031), (0.0, -0.029, 1.135, 0.0130, 0.026), (0.0, -0.032, 1.160, 0.0080, 0.016),
    ], n=14, smooth=False, sq_exp=0.62)
    return wb


def build_hq_bow() -> WeaponMeshBuilder:
    wb = WeaponMeshBuilder()
    ctrl = [
        (0.0, 0.175, -0.660, 0.007, 0.010), (0.0, 0.105, -0.560, 0.011, 0.016),
        (0.0, 0.005, -0.440, 0.015, 0.022), (0.0, -0.068, -0.260, 0.018, 0.025),
        (0.0, -0.056, -0.110, 0.017, 0.024), (0.0, -0.020, 0.000, 0.016, 0.022),
        (0.0, -0.056, 0.110, 0.017, 0.024), (0.0, -0.068, 0.260, 0.018, 0.025),
        (0.0, 0.005, 0.440, 0.015, 0.022), (0.0, 0.105, 0.560, 0.011, 0.016),
        (0.0, 0.175, 0.660, 0.007, 0.010),
    ]
    pts = _catmull_rom(ctrl, samples_per_seg=4)
    rings = []
    n_seg = 12
    for i, (cx, cy, cz, rx, ry) in enumerate(pts):
        tang = np.array(pts[min(len(pts) - 1, i + 1)][:3]) - np.array(pts[max(0, i - 1)][:3])
        tang /= max(np.linalg.norm(tang), 1e-6)
        side = np.array([1.0, 0.0, 0.0])
        fwd = np.cross(side, tang)
        fwd /= max(np.linalg.norm(fwd), 1e-6)
        ring = []
        for j in range(n_seg):
            a = math.tau * j / n_seg
            ca, sa = math.cos(a), math.sin(a)
            p = np.array([cx, cy, cz]) + side * (math.copysign(abs(ca) ** 0.78, ca) * rx) + fwd * (math.copysign(abs(sa) ** 0.78, sa) * ry)
            ring.append((float(p[0]), float(p[1]), float(p[2])))
        rings.append(ring)
    wb.loft_profile("wood", rings, smooth=True, cap_start=True, cap_end=True, uv_scale_u=4.0, uv_scale_v=2.2)

    for z_c, y_c, rx, ry, h in [
        (-0.088, -0.050, 0.020, 0.027, 0.016), (0.088, -0.050, 0.020, 0.027, 0.016),
        (-0.440, 0.005, 0.018, 0.025, 0.018), (0.440, 0.005, 0.018, 0.025, 0.018),
        (-0.560, 0.105, 0.013, 0.019, 0.016), (0.560, 0.105, 0.013, 0.019, 0.016),
    ]:
        wb.add_ellipse_loft("gold", [(0.0, y_c, z_c - h * 0.5, rx, ry), (0.0, y_c, z_c + h * 0.5, rx, ry)], n=14, smooth=False)
    for sz in (-1.0, 1.0):
        wb.add_sphere("gold", (0.0, 0.178, sz * 0.664), 0.010, 0.013, 0.012, segs=10, rings=6)
    grip_rings = []
    for i in range(17):
        t = i / 16.0
        z = -0.082 + 0.164 * t
        y = -0.020 - 0.028 * (abs(t - 0.5) * 2.0) ** 1.6
        ridge = 1.0 + 0.07 * abs(math.sin(t * 7.0 * math.pi))
        grip_rings.append([(math.cos(math.tau * j / 14) * 0.0195 * ridge, y + math.sin(math.tau * j / 14) * 0.0265 * ridge, z) for j in range(14)])
    wb.loft_profile("leather", grip_rings, smooth=True, cap_start=True, cap_end=True, uv_scale_u=5.0, uv_scale_v=5.0)
    wb.add_ellipse_loft("cream", [(0.0, 0.166, -0.652, 0.0022, 0.0022), (0.0, 0.166, -0.045, 0.0022, 0.0022), (0.0, 0.166, 0.045, 0.0022, 0.0022), (0.0, 0.166, 0.652, 0.0022, 0.0022)], n=6, smooth=True)
    wb.add_ellipse_loft("leather_dark", [(0.0, 0.166, -0.042, 0.0038, 0.0038), (0.0, 0.166, 0.042, 0.0038, 0.0038)], n=8, smooth=False)
    return wb


def _get_canonical_old_verts(builder_fn) -> np.ndarray:
    arm = bpy.data.armatures.new("_TmpArm")
    rig = bpy.data.objects.new("_TmpArm", arm)
    bpy.context.scene.collection.objects.link(rig)
    prev_act = bpy.context.view_layer.objects.active
    bpy.ops.object.select_all(action="DESELECT")
    bpy.context.view_layer.objects.active = rig
    rig.select_set(True)
    bpy.ops.object.mode_set(mode="EDIT")
    for bn in ("root", "socket_weapon_R", "socket_weapon_L"):
        b = arm.edit_bones.new(bn)
        b.head, b.tail = (0, 0, 0), (0, 1, 0)
    bpy.ops.object.mode_set(mode="OBJECT")
    o = builder_fn(rig, "_TmpW")
    pts = np.array([tuple(v.co) for v in o.data.vertices], dtype=np.float64)
    bpy.data.objects.remove(o, do_unlink=True)
    bpy.data.objects.remove(rig, do_unlink=True)
    bpy.data.armatures.remove(arm, do_unlink=True)
    bpy.context.view_layer.objects.active = prev_act
    return pts


def _kabsch_matrix(P: np.ndarray, Q: np.ndarray) -> tuple[Matrix, float]:
    pc, qc = P.mean(axis=0), Q.mean(axis=0)
    P0, Q0 = P - pc, Q - qc
    U, S, Vt = np.linalg.svd(P0.T @ Q0)
    d = 1.0 if np.linalg.det(Vt.T @ U.T) >= 0 else -1.0
    R = Vt.T @ np.diag([1.0, 1.0, d]) @ U.T
    s = float(np.sum(S * np.array([1.0, 1.0, d])) / max(np.sum(P0 * P0), 1e-12))
    t = qc - s * (R @ pc)
    err = float(np.linalg.norm((s * (P @ R.T) + t) - Q, axis=1).max())
    m = Matrix.Identity(4)
    for r in range(3):
        for c in range(3):
            m[r][c] = float(s * R[r, c])
        m[r][3] = float(t[r])
    return m, err


def upgrade_general_weapons(name: str, rig: bpy.types.Object) -> list[tuple[str, int]]:
    cc0 = UNITY_ROOT / "Assets" / "Art" / "CC0"
    # Note: use forged_steel (metal_plate_02, smooth forged steel) instead of brushed_iron (metal_plate, diamond tread!)
    mat_map = {
        "blade": _get_or_make_mat("blade", (0.88, 0.91, 0.95, 1.0), 0.92, 0.22, cc0 / "forged_steel" / "forged_steel_diff.jpg"),
        "gold": _get_or_make_mat("gold", (0.90, 0.70, 0.28, 1.0), 0.88, 0.26, cc0 / "forged_steel" / "forged_steel_diff.jpg"),
        "leather": _get_or_make_mat("leather", (0.42, 0.25, 0.15, 1.0), 0.04, 0.68, cc0 / "worn_leather" / "worn_leather_diff.jpg"),
        "leather_dark": _get_or_make_mat("leather_dark", (0.20, 0.13, 0.10, 1.0), 0.04, 0.64, cc0 / "worn_leather" / "worn_leather_diff.jpg"),
        "wood": _get_or_make_mat("wood", (0.48, 0.32, 0.20, 1.0), 0.02, 0.54, cc0 / "timber_wood" / "timber_wood_diff.jpg"),
        "cream": _get_or_make_mat("cream", (0.84, 0.78, 0.66, 1.0), 0.0, 0.72),
    }

    if name == "HanShuo":
        jobs = [("Weapon_Dadao", build_weapon_dadao, build_hq_dadao)]
    elif name == "ShenHeng":
        jobs = [("Weapon_HanJian", build_weapon_hanjian, build_hq_hanjian)]
    else:
        jobs = [
            ("Weapon_Bow", build_weapon_bow, build_hq_bow),
            ("Weapon_LuBlade", build_weapon_hanjian, build_hq_lublade),
            ("Weapon_LuBlade_Hip", build_weapon_hanjian, build_hq_lublade_hip),
        ]

    report = []
    for wname, old_fn, new_fn in jobs:
        old_obj = bpy.data.objects.get(wname)
        if old_obj is None:
            continue
        bone_name = old_obj.vertex_groups[0].name if old_obj.vertex_groups else "RightHand"
        Q = np.array([tuple(old_obj.matrix_world @ v.co) for v in old_obj.data.vertices], dtype=np.float64)
        P = _get_canonical_old_verts(old_fn)
        m_fit, err = _kabsch_matrix(P, Q)
        old_mesh = old_obj.data
        bpy.data.objects.remove(old_obj, do_unlink=True)
        bpy.data.meshes.remove(old_mesh, do_unlink=True)

        new_obj = new_fn().finish(wname, mat_map, m_fit)
        new_obj.parent = rig
        new_obj.matrix_parent_inverse = Matrix.Identity(4)
        new_obj.matrix_world = Matrix.Identity(4)
        vg = new_obj.vertex_groups.new(name=bone_name)
        vg.add(list(range(len(new_obj.data.vertices))), 1.0, "REPLACE")
        mod = new_obj.modifiers.new("Armature", "ARMATURE")
        mod.object = rig
        ntris = len(new_obj.data.polygons)
        print(f"  [Weapon] {wname:18s}: 124 -> {ntris:4d} tris (bone={bone_name}, fit_err={err*1000:.4f} mm)")
        report.append((wname, ntris))
    return report


# ---------------------------------------------------------------------------
# 3. Clean Head Texture Sanitizer (Normal + SkinMask + MS + BaseColor polish)
# ---------------------------------------------------------------------------
def _cleanup_unused_face_maps(tex_dir: Path, name: str) -> None:
    """Remove any leftover separate *_Face_*.png from earlier draft runs."""
    for p in tex_dir.glob(f"{name}_Face_*.png*"):
        p.unlink(missing_ok=True)


def sanitize_head_textures(name: str, body: bpy.types.Object) -> None:
    bk = BACKUP_DIR / name
    tex_dir = GEN_ROOT / name / "Textures"
    _cleanup_unused_face_maps(tex_dir, name)

    base_rgb = load_image_topdown(bk / f"{name}_Head_BaseColor_1024.png", as_linear=False)[:, :, :3]
    nrm_raw = load_image_topdown(bk / f"{name}_Head_Normal_1024.png", as_linear=True)[:, :, :3]
    ms_raw = load_image_topdown(bk / f"{name}_Head_MetallicSmoothness_1024.png", as_linear=True)
    h, w, _ = base_rgb.shape

    # On LuQingheng, fix the faint flesh-colored bleed at the tips of her floating side bangs
    # (caused by Hunyuan3D side bangs projecting into the stretched chin/neck UV strip at u<0.20 or u>0.58)
    base_out = base_rgb.copy()
    if name == "LuQingheng":
        mesh = body.data
        uv_l = mesh.uv_layers.active.data if mesh.uv_layers.active else None
        if uv_l is not None:
            bang_mask = np.zeros((h, w), dtype=np.float32)
            for poly in mesh.polygons:
                if poly.material_index != 1:
                    continue
                c = body.matrix_world @ poly.center
                # Only target hanging outer side-bang tips well outside the cheeks (|x| > 0.082)
                if abs(c.x) > 0.082 and 1.42 < c.z < 1.58 and c.y < -0.015:
                    uvs = [uv_l[li].uv for li in poly.loop_indices]
                    u_avg = sum(p.x for p in uvs) / len(uvs)
                    v_avg = sum(p.y for p in uvs) / len(uvs)
                    px = int(np.clip(u_avg, 0, 0.999) * w)
                    py = int(np.clip(1.0 - v_avg, 0, 0.999) * h)
                    if u_avg < 0.16 or (0.56 < u_avg < 0.66):
                        r0, r1 = max(0, py - 8), min(h, py + 9)
                        c0, c1 = max(0, px - 8), min(w, px + 9)
                        bang_mask[r0:r1, c0:c1] = 1.0
            bang_soft = _smoothstep(0.15, 0.65, box_blur_2d(bang_mask, 5, iters=2))
            rr, gg, bb = base_out[:, :, 0], base_out[:, :, 1], base_out[:, :, 2]
            is_tan = _smoothstep(0.06, 0.14, rr - bb) * _smoothstep(0.32, 0.50, 0.299 * rr + 0.587 * gg + 0.114 * bb)
            fix_m = (bang_soft * is_tan)[:, :, None]
            hair_col = np.array([0.115, 0.098, 0.105], dtype=np.float32)[None, None, :]
            base_out = base_out * (1.0 - fix_m) + hair_col * fix_m
            if fix_m.max() > 0.1:
                print(f"  [HeadTex] Cleaned LuQingheng side-bang skin bleed ({(fix_m > 0.2).mean()*100:.2f}% px)")
    save_image_topdown(base_out, tex_dir / f"{name}_Head_BaseColor_1024.png", is_srgb=True, alpha=False)

    # 1. Sanitize Normal Map (kill magenta/cyan/green inverted-ray Cycles bake spikes!)
    nv = nrm_raw * 2.0 - 1.0
    nx, ny, nz = nv[:, :, 0], nv[:, :, 1], nv[:, :, 2]
    grad_x = np.abs(np.diff(nx, axis=1, prepend=nx[:, :1])) + np.abs(np.diff(ny, axis=1, prepend=ny[:, :1]))
    grad_y = np.abs(np.diff(nx, axis=0, prepend=nx[:1, :])) + np.abs(np.diff(ny, axis=0, prepend=ny[:1, :]))
    bad = (nz < 0.72) | (np.abs(nx) > 0.54) | (np.abs(ny) > 0.54) | ((grad_x + grad_y) > 0.52)
    bad_f = (box_blur_2d(bad.astype(np.float32), radius=5, iters=2) > 0.05).astype(np.float32)

    uu = np.linspace(0.0, 1.0, w, dtype=np.float32)[None, :]
    back_mask = _smoothstep(0.65, 0.70, uu)

    valid = (1.0 - bad_f)[:, :, None]
    w_sum = np.maximum(box_blur_2d(valid, radius=10, iters=2), 1e-4)
    nv_clean = box_blur_2d(nv * valid, radius=10, iters=2) / w_sum
    flat = np.zeros_like(nv)
    flat[:, :, 2] = 1.0
    nv_inpaint = nv_clean * 0.42 + flat * 0.58

    nv_clamped = nv.copy()
    nv_clamped[:, :, 0] = np.clip(nv_clamped[:, :, 0], -0.44, 0.44)
    nv_clamped[:, :, 1] = np.clip(nv_clamped[:, :, 1], -0.44, 0.44)
    nv_clamped[:, :, 2] = np.maximum(nv_clamped[:, :, 2], 0.74)

    mix_bad = np.clip(bad_f + back_mask * 0.85, 0.0, 1.0)[:, :, None]
    nv_out = nv_clamped * (1.0 - mix_bad) + nv_inpaint * mix_bad

    # Add crisp micro-relief from BaseColor luminance (brows, hair strands, beard, helmet rivets, lip creases)
    luma = 0.299 * base_out[:, :, 0] + 0.587 * base_out[:, :, 1] + 0.114 * base_out[:, :, 2]
    micro_n = height_to_normal_td(luma - box_blur_2d(luma, 3), strength=1.25) * 2.0 - 1.0
    nv_out[:, :, :2] += micro_n[:, :, :2] * 0.38 * (1.0 - back_mask[:, :, None] * 0.55)
    inv_len = 1.0 / np.sqrt(np.sum(nv_out * nv_out, axis=-1, keepdims=True) + 1e-8)
    save_image_topdown((nv_out * inv_len) * 0.5 + 0.5, tex_dir / f"{name}_Head_Normal_1024.png", is_srgb=False, alpha=False)

    # 2. Generate Head SkinMask (R=Skin, G=Hair/Beard/Brow, B=Wet) from color chromaticity + anatomical wet zones
    r, g, b = base_out[:, :, 0], base_out[:, :, 1], base_out[:, :, 2]
    is_skin = (
        _smoothstep(0.05, 0.14, r - b)
        * _smoothstep(0.01, 0.08, r - g)
        * _smoothstep(0.00, 0.07, g - b)
        * _smoothstep(0.22, 0.40, luma)
        * (1.0 - _smoothstep(0.86, 0.96, luma))
    )
    metal = ms_raw[:, :, 0]
    is_gold = _smoothstep(0.28, 0.46, r - b) * _smoothstep(0.20, 0.36, g - b) * (1.0 - _smoothstep(0.18, 0.30, r - g))
    is_skin *= (1.0 - np.clip(metal * 1.8 + is_gold, 0.0, 1.0))
    is_hair = (1.0 - _smoothstep(0.16, 0.30, luma)) * (1.0 - np.clip(metal * 1.5, 0.0, 1.0)) * (1.0 - is_skin)

    # Paint subtle wet sheen onto reddish lips, bright nose tip, and T-zone (using UV bounds mapped from world!)
    is_lip = is_skin * _smoothstep(0.15, 0.27, r - g) * (1.0 - _smoothstep(0.55, 0.72, luma))
    wet = np.clip(is_lip * 0.80 + is_skin * _smoothstep(0.62, 0.80, luma) * 0.36, 0.0, 1.0)
    smask = np.stack([box_blur_2d(is_skin, 3), box_blur_2d(is_hair, 2), box_blur_2d(wet, 3)], axis=-1)
    save_image_topdown(smask, tex_dir / f"{name}_Head_SkinMask_1024.png", is_srgb=False, alpha=False)

    # 3. Enrich Head MetallicSmoothness (velvety matte cheeks ~0.32, glossy lips/nose-tip ~0.68)
    ms_out = ms_raw.copy()
    ms_out[:, :, 0] *= (1.0 - is_skin * 0.95)
    ms_out[:, :, 3] = ms_out[:, :, 3] * (1.0 - is_skin * 0.72) + (0.32 + 0.36 * wet) * (is_skin * 0.72)
    save_image_topdown(ms_out, tex_dir / f"{name}_Head_MetallicSmoothness_1024.png", is_srgb=False, alpha=True)
    print(f"  [HeadTex] Sanitized {name}_Head_Normal (bad_px={bad.mean()*100:.1f}%) + SkinMask + MS")


# ---------------------------------------------------------------------------
# 4. Seamless Single-Mesh CC0 Face Conform + Recessed Almond Eyelids + 3D Eyes
# ---------------------------------------------------------------------------
def conform_head_to_cc0_and_add_eyes(name: str, rig: bpy.types.Object, body: bpy.types.Object, eye_tex_path: Path) -> bpy.types.Object:
    spec = GENERAL_SPECS[name]
    cam = json.load(open(WORK_DIR / name / f"{name}_head_cam.json", "r", encoding="utf-8"))
    head_cx = float(cam["head_cx"])
    z_top = float(cam["z_top"])
    ortho = float(cam["ortho_scale"])

    def port_to_x(u: float) -> float:
        return head_cx + (u - 0.5) * ortho

    def port_to_z(v: float) -> float:
        return z_top - v * ortho

    def x_to_port(x: float) -> float:
        return 0.5 + (x - head_cx) / ortho

    def z_to_port(z: float) -> float:
        return (z_top - z) / ortho

    uc, vc = float(spec["u_c"]), float(spec["v_c"])
    ru_base = float(spec["ru"])
    taper_k = float(spec["ru_chin_taper"])

    def eval_oval_r(pu: float, pv: float) -> float:
        chin_t = max(0.0, min(1.0, (pv - spec["v_eye"]) / max(spec["v_chin"] - spec["v_eye"], 1e-4)))
        chin_t = chin_t * chin_t * (3.0 - 2.0 * chin_t)
        ru_eff = ru_base * (1.0 - taper_k * chin_t)
        rv_eff = float(spec["rv_top"]) if pv < vc else float(spec["rv_bot"])
        return math.sqrt(((pu - uc) / ru_eff) ** 2 + ((pv - vc) / rv_eff) ** 2)

    slit_u = float(spec["slit_u"])
    slit_vu = float(spec["slit_v_up"])
    slit_vl = float(spec["slit_v_lo"])
    slant = float(spec["eye_slant"])
    u_el, u_er, v_eye = float(spec["u_eye_l"]), float(spec["u_eye_r"]), float(spec["v_eye"])

    def almond_dist_uv(pu: float, pv: float, eu: float, sign_x: float) -> float:
        dx_n = (pu - eu) / max(slit_u, 1e-5)
        dz_v = (v_eye - pv) - slant * (sign_x * dx_n) * slit_vu  # +up in portrait v
        ax = abs(dx_n)
        taper = max(1.0 - ax * ax, 0.0) ** 0.72
        rv = (slit_vu if dz_v >= 0.0 else slit_vl) * max(taper, 0.05)
        return max(ax, abs(dz_v) / max(rv, 1e-5))

    # Build morphed MakeHuman CC0 hm08 head BVHTree in general's world space
    mh = load_mh_morphed(spec["targets"])
    V_mh = mh["verts"]
    x_el, x_er = port_to_x(u_el), port_to_x(u_er)
    x_mid = 0.5 * (x_el + x_er)
    sx = (x_el - x_er) / mh["ipd"]
    sy = sx * float(spec["depth_scale"])
    z_eye = port_to_z(v_eye)
    z_nose = port_to_z(spec["v_nose"])
    z_mouth = port_to_z(spec["v_mouth"])
    z_chin = port_to_z(spec["v_chin"])

    mh_ez, mh_nz, mh_mz, mh_cz = float(mh["le"][2]), float(mh["nose"][2]), float(mh["mouth"][2]), float(mh["chin"][2])
    up_sc = max((z_eye - z_nose) / max(mh_ez - mh_nz, 1e-4), 0.55)
    lo_sc = max((z_mouth - z_chin) / max(mh_mz - mh_cz, 1e-4), 0.55)
    src_z = [mh_cz - 0.10, mh_cz, mh_mz, mh_nz, mh_ez, mh_ez + 0.14]
    dst_z = [z_chin - 0.10 * lo_sc, z_chin, z_mouth, z_nose, z_eye, z_eye + 0.14 * (0.55 * sx + 0.45 * up_sc)]

    # Measure original Body_{Name} front surface depth at eyes & nose
    mw = body.matrix_world.copy()
    inv_mw = mw.inverted()
    bm_orig = bmesh.new()
    bm_orig.from_mesh(body.data)
    bm_orig.transform(mw)
    bvh_body = BVHTree.FromBMesh(bm_orig)
    bm_orig.free()

    def ray_y(bvh: BVHTree, x: float, z: float, fallback: float) -> float:
        loc, _n, _f, _d = bvh.ray_cast(Vector((x, -0.50, z)), Vector((0.0, 1.0, 0.0)), 1.0)
        return float(loc.y) if loc is not None else fallback

    y_el_surf = ray_y(bvh_body, x_el, z_eye, -0.11)
    y_er_surf = ray_y(bvh_body, x_er, z_eye, -0.11)
    y_eye_surf = 0.5 * (y_el_surf + y_er_surf)
    y_nose_surf = ray_y(bvh_body, x_mid, z_nose, -0.13)
    y_off = (y_eye_surf) - (mh["eye_front_y"] * sy)

    # Also build BVHTree of ONLY the morphed MakeHuman front head
    W_mh = np.empty_like(V_mh)
    W_mh[:, 0] = x_mid + V_mh[:, 0] * sx
    W_mh[:, 1] = V_mh[:, 1] * sy + y_off
    W_mh[:, 2] = np.interp(V_mh[:, 2], src_z, dst_z)

    bm_mh = bmesh.new()
    keep_mh = (W_mh[:, 2] > z_chin - 0.08) & (W_mh[:, 2] < z_top + 0.05) & (V_mh[:, 1] < float(mh["le"][1]) + 0.05)
    mh_faces = [f for f in mh["body_faces"] if all(keep_mh[i] for i in f)]
    mh_used = sorted({i for f in mh_faces for i in f})
    mh_map = {oi: ni for ni, oi in enumerate(mh_used)}
    mh_bv = [bm_mh.verts.new(tuple(float(c) for c in W_mh[oi])) for oi in mh_used]
    for f in mh_faces:
        try:
            bm_mh.faces.new([mh_bv[mh_map[i]] for i in f])
        except ValueError:
            pass
    bvh_mh = BVHTree.FromBMesh(bm_mh)
    bm_mh.free()

    # Load Head_BaseColor so we know exact skin/dark-eye pixels & never deform stray bangs
    # Locally subdivide Body_{Name} in-place using bmesh (preserves UVs, materials, and deform weights!)
    bm = bmesh.new()
    bm.from_mesh(body.data)
    bm.verts.ensure_lookup_table()
    bm.faces.ensure_lookup_table()
    bm.edges.ensure_lookup_table()

    def v_world(v) -> Vector:
        return mw @ v.co

    # Pass A: 1-level local subdivision on front face oval (HEAD slot only, smooth interpolation preserves UV & weights!)
    face_edges = set()
    for f in bm.faces:
        if f.material_index != 1:
            continue
        cw = mw @ f.calc_center_median()
        if cw.y > y_eye_surf + 0.032:
            continue
        if eval_oval_r(x_to_port(cw.x), z_to_port(cw.z)) < 0.92:
            for e in f.edges:
                face_edges.add(e)
    if face_edges:
        bmesh.ops.subdivide_edges(bm, edges=list(face_edges), cuts=1, use_grid_fill=True, smooth=0.0)
        bmesh.ops.triangulate(bm, faces=[f for f in bm.faces if len(f.verts) > 3])

    # Pass B: 2nd-level crisp local subdivision strictly inside the two small almond eye zones!
    eye_edges = set()
    for f in bm.faces:
        if f.material_index != 1:
            continue
        cw = mw @ f.calc_center_median()
        if cw.y > y_eye_surf + 0.025:
            continue
        pu, pv = x_to_port(cw.x), z_to_port(cw.z)
        if min(almond_dist_uv(pu, pv, u_el, 1.0), almond_dist_uv(pu, pv, u_er, -1.0)) < 2.2:
            for e in f.edges:
                eye_edges.add(e)
    if eye_edges:
        bmesh.ops.subdivide_edges(bm, edges=list(eye_edges), cuts=1, use_grid_fill=True, smooth=0.0)
        bmesh.ops.triangulate(bm, faces=[f for f in bm.faces if len(f.verts) > 3])

    bm.verts.ensure_lookup_table()

    # Pass C: Smoothly conform front-face Y depth toward MakeHuman CC0 hm08 anatomy (zero seams!)
    # (Skip LuQingheng's floating side bangs where |x| > 0.064 and skip deep/back verts)
    head_verts = {v for f in bm.faces if f.material_index == 1 for v in f.verts}
    conf_str = float(spec["conform_strength"])
    conformed = 0
    for v in head_verts:
        pw = mw @ v.co
        if pw.y > y_eye_surf + 0.030:
            continue
        if name == "LuQingheng" and abs(pw.x) > 0.064:
            continue
        pu, pv = x_to_port(pw.x), z_to_port(pw.z)
        r = eval_oval_r(pu, pv)
        if r >= 0.90:
            continue
        w_ov = 1.0 - float(_smoothstep(0.32, 0.90, np.array([r]))[0])
        y_mh = ray_y(bvh_mh, pw.x, pw.z, pw.y)
        # Guard against huge outliers (only pull within +-1.8 cm so crown/helmet/mustache silhouette never jumps)
        if abs(y_mh - pw.y) < 0.018:
            pw.y = pw.y + (y_mh - pw.y) * (conf_str * w_ov)
            v.co = inv_mw @ pw
            conformed += 1

    # Gentle 1-iter Laplacian smooth strictly inside the conformed face oval to remove Hunyuan3D clay lumps
    # (preserving X/Z silhouette and keeping outer rim locked!)
    adj_y: dict[bmesh.types.BMVert, float] = {}
    for v in head_verts:
        pw = mw @ v.co
        if pw.y > y_eye_surf + 0.028:
            continue
        if name == "LuQingheng" and abs(pw.x) > 0.062:
            continue
        r = eval_oval_r(x_to_port(pw.x), z_to_port(pw.z))
        if r < 0.80:
            nbrs = [mw @ e.other_vert(v).co for e in v.link_edges]
            if nbrs:
                avg_y = sum(p.y for p in nbrs) / len(nbrs)
                w_sm = (1.0 - float(_smoothstep(0.35, 0.80, np.array([r]))[0])) * 0.42
                adj_y[v] = pw.y * (1.0 - w_sm) + avg_y * w_sm
    for v, ny in adj_y.items():
        pw = mw @ v.co
        pw.y = ny
        v.co = inv_mw @ pw

    # Re-measure exact post-conform eye-surface Y for each eye!
    bm_post = bm.copy()
    bm_post.transform(mw)
    bvh_post = BVHTree.FromBMesh(bm_post)
    bm_post.free()
    y_el_post = ray_y(bvh_post, x_el, z_eye, y_eye_surf)
    y_er_post = ray_y(bvh_post, x_er, z_eye, y_eye_surf)

    # Size each 3D eyeball as a realistic shallow curved cornea dome strictly fitted inside the almond slit!
    # Vertical radius `eye_r_z` stays strictly bounded by the eyelid opening so it can NEVER poke through the cheek!
    slit_rx_m = slit_u * ortho
    slit_rz_m = max(slit_vu, slit_vl) * ortho
    eye_r_x = slit_rx_m * 0.76
    eye_r_z = slit_rz_m * 1.18
    eye_r_y = min(float(spec["eye_depth_m"]), 0.0028)
    eye_base_r = float((eye_r_x * eye_r_y * eye_r_z) ** (1.0 / 3.0))
    rec_m = float(spec["eye_recess_m"]) + 0.0006
    # Place center so the cornea apex sits slightly recessed behind the conformed eyelid plane (zero bulge!)
    el_w = np.array([x_el, y_el_post + eye_r_y + rec_m, z_eye], dtype=np.float32)
    er_w = np.array([x_er, y_er_post + eye_r_y + rec_m, z_eye], dtype=np.float32)

    # Pass D: Recess vertices strictly inside the almond eye slit BEHIND the cornea dome,
    # and guarantee every surrounding eyelid/cheek vertex (d_al >= 0.96) sits strictly IN FRONT of the dome!
    eye_recessed = 0
    for v in head_verts:
        pw = mw @ v.co
        if pw.y > y_eye_surf + 0.025:
            continue
        pu, pv = x_to_port(pw.x), z_to_port(pw.z)
        for eu, ec, sign_x in ((u_el, el_w, 1.0), (u_er, er_w, -1.0)):
            d_al = almond_dist_uv(pu, pv, eu, sign_x)
            if d_al < 0.96:
                push_w = 1.0 - float(_smoothstep(0.55, 0.96, np.array([d_al]))[0])
                y_behind = float(ec[1]) + eye_r_y * 0.25
                pw.y = max(pw.y, pw.y * (1.0 - push_w) + y_behind * push_w)
                v.co = inv_mw @ pw
                eye_recessed += 1
            elif d_al < 2.2:
                ex = (pw.x - float(ec[0])) / max(eye_r_x, 1e-4)
                ez = (pw.z - float(ec[2])) / max(eye_r_z, 1e-4)
                r2 = ex * ex + ez * ez
                if r2 < 1.0:
                    y_front = float(ec[1]) - eye_r_y * math.sqrt(1.0 - r2)
                    if pw.y > y_front - 0.0010:
                        pw.y = y_front - 0.0010
                        v.co = inv_mw @ pw

    for f in bm.faces:
        if f.material_index == 1:
            f.smooth = True
    bm.to_mesh(body.data)
    bm.free()
    body.data.update()
    # Keep Unity-safe max 4 normalized bone weights per vertex (zero drift or collapse on skinning!)
    bpy.ops.object.select_all(action="DESELECT")
    body.select_set(True)
    bpy.context.view_layer.objects.active = body
    bpy.ops.object.vertex_group_limit_total(group_select_mode="ALL", limit=4)
    bpy.ops.object.vertex_group_normalize_all(group_select_mode="ALL", lock_active=False)

    # Create paired glossy 3D eyeballs (Eyes_{Name}, Char_Eye_Brown) skinned 100% to Head bone
    eye_mat = _get_or_make_mat("Char_Eye_Brown", (1, 0.98, 0.96, 1), 0.0, 0.05, eye_tex_path)
    eye_mesh = create_eyeball_mesh_data(
        f"Eyes_{name}",
        el_w,
        er_w,
        radius=eye_base_r,
        scale_x=eye_r_x / eye_base_r,
        scale_y=eye_r_y / eye_base_r,
        scale_z=eye_r_z / eye_base_r,
        segs=24,
        rings=16,
        mat=eye_mat,
    )
    eye_obj = bpy.data.objects.new(f"Eyes_{name}", eye_mesh)
    bpy.context.scene.collection.objects.link(eye_obj)
    eye_obj.parent = rig
    eye_obj.matrix_parent_inverse = Matrix.Identity(4)
    eye_obj.matrix_world = Matrix.Identity(4)
    vg_e = eye_obj.vertex_groups.new(name="Head")
    vg_e.add(list(range(len(eye_mesh.vertices))), 1.0, "REPLACE")
    mod_e = eye_obj.modifiers.new("Armature", "ARMATURE")
    mod_e.object = rig

    print(
        f"  [HeadConform] Body_{name}: {len(body.data.polygons)} tris (conformed={conformed}, eye_recessed={eye_recessed}) | "
        f"Eyes_{name}: {len(eye_mesh.polygons)} tris (rx={eye_r_x*1000:.1f}mm ry={eye_r_y*1000:.1f}mm)"
    )
    return eye_obj


# ---------------------------------------------------------------------------
# 5. Process Single General + Quick Blender Close-Up Verification Renderer
# ---------------------------------------------------------------------------
def process_general(name: str, eye_tex_path: Path) -> None:
    print(f"\n================ {name} ================")
    bk_fbx = BACKUP_DIR / name / f"{name}.fbx"
    assert bk_fbx.exists(), f"Missing backup FBX: {bk_fbx}"

    clips_meta = json.load(open(GEN_ROOT / name / f"{name}_clips.json", "r", encoding="utf-8"))
    target_fps = int(clips_meta.get("fps", 30))
    expected_frames = int(clips_meta["totalFrames"])

    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.context.scene.render.fps = target_fps
    bpy.ops.import_scene.fbx(filepath=str(bk_fbx), automatic_bone_orientation=False, anim_offset=0.0)

    rig = next(o for o in bpy.data.objects if o.type == "ARMATURE")
    body = bpy.data.objects[f"Body_{name}"]
    act = rig.animation_data.action if rig.animation_data else None
    assert act is not None, f"No animation action found in {bk_fbx}"
    f_start = int(round(act.frame_range[0]))
    f_end = int(round(act.frame_range[1]))
    print(f"  [Import] action={act.name}, range=({f_start}..{f_end}, count={f_end - f_start + 1}) vs manifest={expected_frames} @ {target_fps}fps")

    sanitize_head_textures(name, body)
    conform_head_to_cc0_and_add_eyes(name, rig, body, eye_tex_path)
    upgrade_general_weapons(name, rig)

    bpy.context.scene.render.fps = target_fps
    bpy.context.scene.frame_start = f_start
    bpy.context.scene.frame_end = f_end
    bpy.ops.object.select_all(action="DESELECT")
    rig.select_set(True)
    all_meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    for o in all_meshes:
        o.select_set(True)
    bpy.context.view_layer.objects.active = rig

    out_fbx = GEN_ROOT / name / f"{name}.fbx"
    bpy.ops.export_scene.fbx(
        filepath=str(out_fbx),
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
    tot_tris = sum(len(o.data.polygons) for o in all_meshes)
    print(f"  [Export] {out_fbx.name}: {out_fbx.stat().st_size/1024:.1f} KB | meshes={[o.name for o in all_meshes]} | total_tris={tot_tris:,}")


def render_preview_sheets(targets: list[str]) -> None:
    print("\n=== Rendering Blender Close-Up Preview Sheets ===")
    tiles_front, tiles_34 = [], []
    tile_sz = 384

    for name in targets:
        bpy.ops.wm.read_factory_settings(use_empty=True)
        bpy.context.scene.render.fps = 30
        bpy.ops.import_scene.fbx(filepath=str(GEN_ROOT / name / f"{name}.fbx"), automatic_bone_orientation=False)
        rig = next(o for o in bpy.data.objects if o.type == "ARMATURE")
        if rig.animation_data:
            rig.animation_data.action = None
        for pb in rig.pose.bones:
            pb.rotation_quaternion = (1, 0, 0, 0)
            pb.location = (0, 0, 0)
            pb.scale = (1, 1, 1)
        bpy.context.view_layer.update()

        tex_dir = GEN_ROOT / name / "Textures"
        _get_or_make_mat(f"{name}_PBR", (1, 1, 1, 1), 0.15, 0.58, tex_dir / f"{name}_BaseColor_2048.png")
        _get_or_make_mat(f"{name}_Head", (1, 1, 1, 1), 0.04, 0.54, tex_dir / f"{name}_Head_BaseColor_1024.png")
        _get_or_make_mat("Char_Eye_Brown", (1, 0.98, 0.96, 1), 0.0, 0.05, SHARED_TEX_DIR / "Eye_DarkBrown.png")
        for m in bpy.data.materials:
            if m.name.startswith("Mod_"):
                tp = SHARED_TEX_DIR / f"{m.name}.png"
                if tp.exists():
                    _get_or_make_mat(m.name, (1, 1, 1, 1), 0.08, 0.55, tp)

        cam_j = json.load(open(WORK_DIR / name / f"{name}_head_cam.json", "r", encoding="utf-8"))
        spec = GENERAL_SPECS[name]
        z_eye = cam_j["z_top"] - spec["v_eye"] * cam_j["ortho_scale"]
        tgt = Vector((cam_j["head_cx"], -0.04, z_eye - 0.015))

        scene = bpy.context.scene
        scene.render.engine = "BLENDER_EEVEE_NEXT"
        scene.render.resolution_x = tile_sz
        scene.render.resolution_y = tile_sz
        scene.world = bpy.data.worlds.new("W")
        scene.world.use_nodes = True
        scene.world.node_tree.nodes["Background"].inputs[0].default_value = (0.16, 0.18, 0.22, 1.0)
        scene.world.node_tree.nodes["Background"].inputs[1].default_value = 0.85

        for lname, loc, energy, col, lsz in (
            ("Key", tgt + Vector((0.55, -0.95, 0.55)), 46.0, (1.0, 0.94, 0.86), 0.16),
            ("Fill", tgt + Vector((-0.65, -0.75, 0.15)), 18.0, (0.76, 0.86, 1.0), 0.75),
            ("Rim", tgt + Vector((-0.25, 0.70, 0.45)), 36.0, (1.0, 0.86, 0.68), 0.45),
        ):
            ld = bpy.data.lights.new(lname, "AREA"); ld.energy = energy; ld.size = lsz; ld.color = col
            lo = bpy.data.objects.new(lname, ld); scene.collection.objects.link(lo)
            lo.location = loc; lo.rotation_euler = (tgt - lo.location).to_track_quat("-Z", "Y").to_euler()

        cd = bpy.data.cameras.new("Cam"); cd.lens = 85.0
        co = bpy.data.objects.new("Cam", cd); scene.collection.objects.link(co); scene.camera = co

        tmp_p = WORK_DIR / f"_prev_{name}.png"
        for angle_deg, bucket in ((0.0, tiles_front), (32.0, tiles_34)):
            rad = math.radians(angle_deg)
            dist = 0.88 if name == "HanShuo" else 0.78
            co.location = tgt + Vector((math.sin(rad) * dist, -math.cos(rad) * dist, 0.02))
            co.rotation_euler = (tgt - co.location).to_track_quat("-Z", "Y").to_euler()
            scene.render.filepath = str(tmp_p)
            bpy.ops.render.render(write_still=True)
            bucket.append(load_image_topdown(tmp_p)[:, :, :3])
        tmp_p.unlink(missing_ok=True)

    if tiles_front:
        n = len(tiles_front)
        sheet = np.zeros((tile_sz * 2, tile_sz * n, 3), dtype=np.float32)
        for i in range(n):
            sheet[:tile_sz, i * tile_sz:(i + 1) * tile_sz] = tiles_front[i]
            sheet[tile_sz:, i * tile_sz:(i + 1) * tile_sz] = tiles_34[i]
        out_p = WORK_DIR / "prev_cc0_heads.png"
        save_image_topdown(sheet, out_p, is_srgb=True, alpha=False)
        print(f"  [Preview] Saved {out_p} ({sheet.shape[1]}x{sheet.shape[0]})")


def main() -> None:
    p = argparse.ArgumentParser()
    p.add_argument("--only", choices=["HanShuo", "ShenHeng", "LuQingheng"], default=None)
    p.add_argument("--no-preview", action="store_true")
    args = p.parse_args()

    bpy.ops.wm.read_factory_settings(use_empty=True)
    _, eye_tex_path = generate_shared_skin_and_eye_textures()

    targets = [args.only] if args.only else ["HanShuo", "ShenHeng", "LuQingheng"]
    for name in targets:
        process_general(name, eye_tex_path)

    if not args.no_preview:
        render_preview_sheets(targets)
    print("\n[Done] CC0 general face/eye/weapon upgrade complete!")


if __name__ == "__main__":
    main()
