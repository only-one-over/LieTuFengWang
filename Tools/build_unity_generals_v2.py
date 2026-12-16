"""RiverMarch Production Modular General Pipeline V2 (Unity 6.7 / URP 17).

Builds HanShuo, ShenHeng, and LuQingheng as true production mobile-game modular
characters with ZERO hand-to-skirt / cape-to-leg / weapon gluing:
  1. Loads clean watertight Hunyuan3D-2mini T/A-Pose core bodies (no capes, no
     long skirts, no ponytails, no quivers, no weapons) from GeneralsV2_Work/.
  2. Retopologizes LOD0 (~10,500 tris) with priority UV texel density (face 2.6x,
     front & back torso 1.45x).
  3. Bakes Cycles 1024^2 Tangent-Space Normal + 1024^2 AO, and projects BOTH
     orthographic front.png AND back.png into a crisp 2048^2 BaseColor +
     Unity-native 1024^2 MetallicSmoothness (RGB=Metal, A=1-Rough) + AO.
  4. Auto-fits a symmetric Unity-Humanoid-named T/A-Pose skeleton directly onto
     each character's real 3D mesh silhouette (crotch, knees, ankles, waist,
     shoulders, elbows, wrists, palms, neck, head, crown) plus dedicated secondary
     spring-bone chains (Plume/Hair/Ribbon/Cape/Skirt_F/B/L/R) and weapon sockets.
  5. Skins the core body using Blender Bone Heat Diffusion (ARMATURE_AUTO) on the
     welded manifold mesh, followed by strict semantic cross-bleed cleanup and an
     automated ZERO-leak assertion (0 arm weights on legs/waist/head!).
  6. Builds independent modular rigged sub-meshes with crisp procedural woven/
     lamellar/hair PBR textures (never glued to the body):
       - HanShuo   : Hair_Plume, Cloth_Tassets (4 flaps), Weapon_Dadao
       - ShenHeng  : Cloth_Cape (3x3 cloth grid), Cloth_Skirt (4 flaps), Weapon_HanJian
       - LuQingheng: Hair_Ponytail, Hair_Ribbons (L/R), Cloth_Skirt (4 split flaps),
                     Gear_Quiver, Weapon_Bow, Weapon_LuBlade (hand), Weapon_LuBlade_Hip
  7. Retargets all 19 combat/locomotion clips + dedicated `bow_draw` (20 clips,
     196 frames) accurately onto each character's exact T/A-Pose rest angles using
     an exact top-down world-space orientation solver.
  8. Exports clean FBX + Unity textures to E:\\game-app\\Assets\\Art\\Generals\\{Name}\\
     and renders a Blender Cycles/EEVEE verification contact sheet.

Run via:
    e:\\game\\.asset-env\\Scripts\\python.exe -B E:\\game-app\\Tools\\build_unity_generals_v2.py
"""
from __future__ import annotations

import argparse
import math
import sys
from math import atan2, cos, pi, sin, sqrt, tau
from pathlib import Path

import bpy
import bmesh
import numpy as np
from mathutils import Euler, Matrix, Quaternion, Vector
from mathutils.bvhtree import BVHTree

OLD_TOOL = Path(r"e:\game\asset_tool")
if str(OLD_TOOL) not in sys.path:
    sys.path.insert(0, str(OLD_TOOL))

from ai_retopo_pipeline import _bake_emit_field, _make_target_img, _prep_cycles_bake, _sample_bilinear
from build_game_heroes import GAME_CLIPS, _clip_table, _unsharp_rgb, bake_full_game_animations, bake_normal_ao_clean
from rigged_generals import (
    SkinBuilder,
    build_weapon_bow,
    build_weapon_dadao,
    build_weapon_hanjian,
    create_shared_rig,
)

WORK_DIR = Path(r"E:\game-app\Tools\GeneralsV2_Work")
OUT_GEN = Path(r"E:\game-app\Assets\Art\Generals")
SHARED_TEX = OUT_GEN / "SharedTextures"


def _hex(h: str) -> np.ndarray:
    h = h.lstrip("#")
    return np.array([int(h[i : i + 2], 16) / 255.0 for i in (0, 2, 4)], dtype=np.float32)


def _smoothstep(a: float, b: float, x):
    if abs(b - a) < 1e-6:
        return np.where(x >= b, 1.0, 0.0) if isinstance(x, np.ndarray) else (1.0 if x >= b else 0.0)
    t = (x - a) / (b - a)
    t = np.clip(t, 0.0, 1.0) if isinstance(x, np.ndarray) else max(0.0, min(1.0, t))
    return t * t * (3.0 - 2.0 * t)


def _save_png(path: Path, rgba: np.ndarray, non_color: bool = False) -> None:
    """Save a (H, W, 4) float32 [0..1] array (bottom-to-top) cleanly to PNG via bpy.data.images."""
    h, w, c = rgba.shape
    assert c == 4
    img = bpy.data.images.new(f"_tmp_{path.stem}", width=w, height=h, alpha=True)
    img.colorspace_settings.name = "Non-Color" if non_color else "sRGB"
    img.pixels.foreach_set(np.clip(rgba, 0.0, 1.0).astype(np.float32).ravel())
    path.parent.mkdir(parents=True, exist_ok=True)
    img.filepath_raw = str(path)
    img.file_format = "PNG"
    img.save()
    bpy.data.images.remove(img)


def _save_bpy_img(img: bpy.types.Image, path: Path, non_color: bool = False) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    img.colorspace_settings.name = "Non-Color" if non_color else "sRGB"
    img.filepath_raw = str(path)
    img.file_format = "PNG"
    img.save()


def _erode_mask(mask: np.ndarray, iters: int) -> np.ndarray:
    m = mask.copy()
    for _ in range(iters):
        m = (
            m
            & np.roll(m, 1, axis=0) & np.roll(m, -1, axis=0)
            & np.roll(m, 1, axis=1) & np.roll(m, -1, axis=1)
        )
    return m


def _bleed_rgb_from_mask(rgb: np.ndarray, valid: np.ndarray, iters: int) -> np.ndarray:
    """Propagate clean interior RGB outward across fringe/empty pixels so white background halos never bleed onto side UVs."""
    out = rgb.copy()
    filled = valid.copy()
    for _ in range(iters):
        if filled.all():
            break
        acc = np.zeros_like(out)
        cnt = np.zeros(valid.shape, dtype=np.float32)
        for dy, dx in ((-1, 0), (1, 0), (0, -1), (0, 1), (-1, -1), (1, -1), (-1, 1), (1, 1)):
            sm = np.roll(np.roll(filled, dy, axis=0), dx, axis=1)
            sc = np.roll(np.roll(out, dy, axis=0), dx, axis=1)
            acc += sc * sm[..., None]
            cnt += sm.astype(np.float32)
        grow = (~filled) & (cnt > 0.0)
        if not grow.any():
            break
        out = np.where(grow[..., None], acc / np.maximum(cnt[..., None], 1.0), out)
        filled |= grow
    return out


def load_rgba_topdown(path: Path, sharpen: float = 0.25, erode_px: int = 5) -> np.ndarray:
    """Load an RGBA PNG as (H, W, 4) float32 [0..1] sRGB, top-to-bottom row order,
    with 5px inward-eroded alpha and outward color bleed to eliminate white JPEG silhouette fringes!"""
    img = bpy.data.images.load(str(path.resolve()), check_existing=False)
    img.colorspace_settings.name = "Non-Color"  # keep raw sRGB bytes untouched
    w, h = img.size[0], img.size[1]
    buf = np.empty(w * h * 4, dtype=np.float32)
    img.pixels.foreach_get(buf)
    bpy.data.images.remove(img)
    arr = np.flipud(buf.reshape((h, w, 4))).copy()

    # Keep only deep interior pixels away from the white background edge
    raw_fg = arr[..., 3] > 0.92
    # Also reject ultra-bright desaturated silhouette ring pixels adjacent to transparency
    near_edge = raw_fg & (~_erode_mask(raw_fg, 3))
    rgb = arr[..., :3]
    luma = 0.299 * rgb[..., 0] + 0.587 * rgb[..., 1] + 0.114 * rgb[..., 2]
    sat = rgb.max(axis=-1) - rgb.min(axis=-1)
    white_fringe = near_edge & (luma > 0.80) & (sat < 0.14)
    core = _erode_mask(raw_fg & (~white_fringe), max(1, erode_px - 2))

    # Replace outer fringe & background RGB strictly with nearest clean interior color BEFORE sharpening!
    clean_rgb = _bleed_rgb_from_mask(rgb, core, iters=erode_px + 8)
    if sharpen > 0.0:
        clean_rgb = _unsharp_rgb(clean_rgb, _erode_mask(core, 2), amount=sharpen)
    arr[..., :3] = clean_rgb
    # Store raw alpha smoothed cleanly so _fit_box stays exact, while projection uses eroded core!
    arr[..., 3] = np.where(core, 1.0, np.where(raw_fg, 0.65, 0.0)).astype(np.float32)
    return arr


def _hash_noise(h: int, w: int, gy: int, gx: int, seed: int) -> np.ndarray:
    rng = np.random.default_rng(seed)
    grid = rng.random((gy + 1, gx + 1), dtype=np.float32)
    grid[-1, :] = grid[0, :]
    grid[:, -1] = grid[:, 0]
    ys = np.linspace(0, gy, h, endpoint=False)
    xs = np.linspace(0, gx, w, endpoint=False)
    yi, xi = np.floor(ys).astype(int), np.floor(xs).astype(int)
    yf, xf = (ys - yi)[:, None], (xs - xi)[None, :]
    yf = yf * yf * (3 - 2 * yf)
    xf = xf * xf * (3 - 2 * xf)
    n00 = grid[yi[:, None], xi[None, :]]
    n10 = grid[yi[:, None], xi[None, :] + 1]
    n01 = grid[yi[:, None] + 1, xi[None, :]]
    n11 = grid[yi[:, None] + 1, xi[None, :] + 1]
    return (n00 * (1 - xf) + n10 * xf) * (1 - yf) + (n01 * (1 - xf) + n11 * xf) * yf


def _height_to_normal(height: np.ndarray, strength: float = 2.0) -> np.ndarray:
    dx = (np.roll(height, -1, axis=1) - np.roll(height, 1, axis=1)) * strength
    dy = (np.roll(height, -1, axis=0) - np.roll(height, 1, axis=0)) * strength
    nx, ny, nz = -dx, -dy, np.ones_like(height)
    ln = np.sqrt(nx * nx + ny * ny + nz * nz) + 1e-6
    out = np.ones((height.shape[0], height.shape[1], 4), dtype=np.float32)
    out[..., 0] = (nx / ln) * 0.5 + 0.5
    out[..., 1] = (ny / ln) * 0.5 + 0.5
    out[..., 2] = (nz / ln) * 0.5 + 0.5
    return out


# ---------------------------------------------------------------------------
# 1. Shared Procedural PBR Textures for Modular Cloth, Lamellar, Hair & Silk
# ---------------------------------------------------------------------------
def generate_shared_modular_textures() -> None:
    SHARED_TEX.mkdir(parents=True, exist_ok=True)
    S = 512
    v = np.linspace(0.0, 1.0, S, dtype=np.float32)[:, None]  # 0=bottom hem, 1=top waist
    u = np.linspace(0.0, 1.0, S, dtype=np.float32)[None, :]
    weave = 0.5 + 0.25 * np.sin(u * S * 1.45) + 0.25 * np.sin(v * S * 1.45)
    grime = _hash_noise(S, S, 16, 16, 401) * 0.6 + _hash_noise(S, S, 48, 48, 409) * 0.4
    folds = 0.5 + 0.5 * np.sin(u * tau * 3.0 + np.sin(v * pi) * 0.6)

    def make_cloth_panel(fname: str, base_hex: str, border_hex: str, pipe_hex: str,
                         border_h: float = 0.14, side_w: float = 0.055, chevron: bool = False,
                         fret: bool = True, mud_amt: float = 0.22) -> None:
        base = _hex(base_hex)
        gold = _hex(border_hex)
        pipe = _hex(pipe_hex)
        col = np.broadcast_to(base, (S, S, 3)).copy()
        col *= (0.86 + 0.12 * weave + 0.08 * (folds - 0.5) - 0.10 * grime)[..., None]

        # Vertical edge & bottom border with optional Han-dynasty cloud/key fretwork
        if chevron:
            hem_v = border_h * (1.0 - np.abs(u - 0.5) * 0.85)
        else:
            hem_v = border_h
        in_bot = v < hem_v
        in_side = (u < side_w) | (u > 1.0 - side_w)
        edge_band = in_bot | in_side
        if fret:
            # Crisp geometric Han meander fret inside bottom band
            ku = (u * 14.0) % 1.0
            kv = np.clip(v / max(border_h, 0.01), 0.0, 1.0)
            bar_t = (kv > 0.78) & (kv < 0.96)
            bar_b = (kv > 0.06) & (kv < 0.24)
            step1 = (kv > 0.36) & (kv < 0.64) & (ku > 0.22) & (ku < 0.78)
            step2 = (ku > 0.22) & (ku < 0.38) & (kv >= 0.24) & (kv <= 0.64)
            step3 = (ku > 0.62) & (ku < 0.78) & (kv >= 0.36) & (kv <= 0.78)
            pattern = bar_t | bar_b | step1 | step2 | step3
            # Dark backing band + crisp gold fretwork
            col = np.where(in_bot[..., None], col * 0.58, col)
            col = np.where((in_bot & pattern)[..., None], gold * (0.90 + 0.14 * weave[..., None]), col)
            col = np.where((in_side & (~in_bot))[..., None], gold * 0.86, col)
            inner_line = ((v >= border_h) & (v < border_h + 0.018)) | ((u >= side_w) & (u < side_w + 0.014)) | ((u <= 1.0 - side_w) & (u > 1.0 - side_w - 0.014))
            col = np.where(inner_line[..., None], pipe, col)
        else:
            col = np.where(edge_band[..., None], gold * (0.88 + 0.14 * weave[..., None]), col)

        # Subtle weathered dust along bottom hem
        mud = _smoothstep(0.22, 0.0, v) * (0.45 + 0.55 * grime) * mud_amt
        col = col * (1.0 - mud[..., None]) + _hex("3b3126")[None, None, :] * mud[..., None]
        # Soft waist shadow near top (v -> 1)
        col *= (1.0 - _smoothstep(0.86, 1.0, v) * 0.24)[..., None]

        out = np.ones((S, S, 4), dtype=np.float32)
        out[..., :3] = col
        _save_png(SHARED_TEX / fname, out, non_color=False)

    def make_lamellar_panel(fname: str, plate_hex: str, border_hex: str, rows: int = 7, cols: int = 5) -> None:
        plate = _hex(plate_hex)
        gold = _hex(border_hex)
        rv = (v * rows) % 1.0
        cu = (u * cols) % 1.0
        row_shade = 0.78 + 0.28 * rv
        seam_h = (rv < 0.07) | (rv > 0.94)
        seam_v = (cu < 0.04) | (cu > 0.96)
        rivet = ((cu - 0.5) ** 2 * 4.0 + (rv - 0.72) ** 2 * 9.0) < 0.032
        col = np.broadcast_to(plate, (S, S, 3)).copy()
        col *= (row_shade * (0.88 + 0.16 * grime))[..., None]
        col = np.where((seam_h | seam_v)[..., None], col * 0.34, col)
        col = np.where(rivet[..., None], gold * 0.92, col)
        border = (v < 0.09) | (v > 0.93) | (u < 0.065) | (u > 0.935)
        col = np.where(border[..., None], gold * (0.86 + 0.16 * weave[..., None]), col)
        out = np.ones((S, S, 4), dtype=np.float32)
        out[..., :3] = col
        _save_png(SHARED_TEX / fname, out, non_color=False)

    make_cloth_panel("Mod_Cape_ShenHeng.png", "7c2222", "c8a052", "4a1414", border_h=0.11, side_w=0.04, fret=True, mud_amt=0.28)
    make_cloth_panel("Mod_Apron_ShenHeng.png", "596057", "c8a052", "353b35", border_h=0.10, side_w=0.11, fret=False, mud_amt=0.18)
    make_cloth_panel("Mod_Apron_HanShuo.png", "32385c", "c9a150", "1e223a", border_h=0.16, side_w=0.09, chevron=True, fret=False, mud_amt=0.24)
    make_cloth_panel("Mod_Skirt_LuQingheng.png", "1e6f78", "d0a856", "e0d2b6", border_h=0.15, side_w=0.055, fret=True, mud_amt=0.14)
    make_cloth_panel("Mod_Sash_Ochre.png", "c98c2c", "e5be6a", "8f5c18", border_h=0.07, side_w=0.06, fret=False, mud_amt=0.08)
    make_cloth_panel("Mod_Ribbon_Teal.png", "227b84", "d8b25e", "e6d8bc", border_h=0.14, side_w=0.12, fret=False, mud_amt=0.04)

    make_lamellar_panel("Mod_Tasset_HanShuo.png", "3b3f4a", "c8a050", rows=7, cols=4)
    make_lamellar_panel("Mod_Tasset_ShenHeng.png", "6c5340", "c9a252", rows=7, cols=4)
    make_lamellar_panel("Mod_Tasset_LuLeather.png", "5e3d2d", "b9924c", rows=5, cols=4)

    # Woven cloth normal + stepped lamellar normal
    cloth_h = weave * 0.45 + grime * 0.25 + folds * 0.30
    _save_png(SHARED_TEX / "Mod_Cloth_Normal.png", _height_to_normal(cloth_h, 2.2), non_color=True)
    rv = (v * 7) % 1.0
    lam_h = rv * 0.72 + _hash_noise(S, S, 32, 32, 512) * 0.08
    lam_h = np.where((rv < 0.07) | (rv > 0.94), 0.1, lam_h)
    _save_png(SHARED_TEX / "Mod_Lamellar_Normal.png", _height_to_normal(lam_h, 4.5), non_color=True)

    # Silky hair strands (dark ink + crimson plume + normal)
    strands = _hash_noise(S, 256, 6, 96, 601) * 0.55 + _hash_noise(S, 256, 16, 180, 613) * 0.45
    sv = np.linspace(0.0, 1.0, S, dtype=np.float32)[:, None]
    root_dark = 0.74 + 0.26 * _smoothstep(0.0, 0.22, 1.0 - sv)
    sheen = 1.0 + 0.20 * np.exp(-((sv - 0.66) / 0.12) ** 2)
    for fname, hx in (("Mod_Hair_Raven.png", "1e1a21"), ("Mod_Hair_Crimson.png", "9b2720")):
        out = np.ones((S, 256, 4), dtype=np.float32)
        out[..., :3] = _hex(hx)[None, None, :] * ((0.76 + 0.42 * strands) * root_dark * sheen)[..., None]
        _save_png(SHARED_TEX / fname, out, non_color=False)
    _save_png(SHARED_TEX / "Mod_Hair_Normal.png", _height_to_normal(strands, 3.0), non_color=True)
    print(f"[SharedTex] Generated 14 modular PBR textures in {SHARED_TEX}")


def _get_mat(name: str, color=(0.7, 0.7, 0.7), tex_path: Path | None = None,
             nrm_path: Path | None = None, double_sided: bool = False,
             metallic: float = 0.0, roughness: float = 0.72) -> bpy.types.Material:
    mat = bpy.data.materials.get(name)
    if mat is None:
        mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    mat.use_backface_culling = not double_sided
    nt = mat.node_tree
    nt.nodes.clear()
    out = nt.nodes.new("ShaderNodeOutputMaterial")
    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
    bsdf.inputs["Base Color"].default_value = (*color, 1.0)
    bsdf.inputs["Metallic"].default_value = metallic
    bsdf.inputs["Roughness"].default_value = roughness
    nt.links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])
    if tex_path is not None and tex_path.exists():
        ti = nt.nodes.new("ShaderNodeTexImage")
        ti.image = bpy.data.images.load(str(tex_path), check_existing=True)
        nt.links.new(ti.outputs["Color"], bsdf.inputs["Base Color"])
    if nrm_path is not None and nrm_path.exists():
        tn = nt.nodes.new("ShaderNodeTexImage")
        tn.image = bpy.data.images.load(str(nrm_path), check_existing=True)
        tn.image.colorspace_settings.name = "Non-Color"
        nm = nt.nodes.new("ShaderNodeNormalMap")
        nt.links.new(tn.outputs["Color"], nm.inputs["Color"])
        nt.links.new(nm.outputs["Normal"], bsdf.inputs["Normal"])
    return mat


# ---------------------------------------------------------------------------
# 2. Load, Orient, Retopologize & Project Front+Back 2K PBR Textures
# ---------------------------------------------------------------------------
def load_and_normalize_hy3d(glb_path: Path, name: str, target_h: float) -> bpy.types.Object:
    before = set(bpy.context.scene.objects)
    bpy.ops.import_scene.gltf(filepath=str(glb_path))
    new_objs = [o for o in bpy.context.scene.objects if o not in before]
    meshes = [o for o in new_objs if o.type == "MESH"]
    assert meshes, f"No mesh in {glb_path}"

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
    for o in new_objs:
        if o != obj and o.name in bpy.data.objects:
            bpy.data.objects.remove(o, do_unlink=True)

    obj.data.materials.clear()
    pts = np.array([v.co for v in obj.data.vertices], dtype=np.float64)
    # T/A-Pose arm span (X) is always much wider than front-to-back depth (Y); fix 90-deg yaw if rotated
    if (pts[:, 1].max() - pts[:, 1].min()) > (pts[:, 0].max() - pts[:, 0].min()) * 1.15:
        print(f"  [Orient] {name} arm span along Y; rotating 90 deg around Z -> X span")
        obj.data.transform(Matrix.Rotation(pi * 0.5, 4, "Z"))
        pts = np.array([v.co for v in obj.data.vertices], dtype=np.float64)
    z_min, z_max = float(pts[:, 2].min()), float(pts[:, 2].max())
    h_raw = max(z_max - z_min, 1e-6)
    scale = target_h / h_raw

    # Check if toes point toward +Y instead of -Y; rotate 180 deg around Z if reversed
    foot_pts = pts[pts[:, 2] < z_min + 0.08 * h_raw]
    shin_pts = pts[(pts[:, 2] > z_min + 0.14 * h_raw) & (pts[:, 2] < z_min + 0.24 * h_raw)]
    if len(foot_pts) > 20 and len(shin_pts) > 20:
        if float(foot_pts[:, 1].mean()) > float(shin_pts[:, 1].mean()) + 0.01 * h_raw:
            print(f"  [Orient] {name} feet pointed +Y; flipping 180 deg around Z -> -Y forward")
            obj.data.transform(Matrix.Rotation(pi, 4, "Z"))
            pts = np.array([v.co for v in obj.data.vertices], dtype=np.float64)

    # Center X/Y symmetrically on legs & lower torso (avoids slight arm/wolf asymmetry)
    mid = pts[(pts[:, 2] > z_min + 0.02 * h_raw) & (pts[:, 2] < z_min + 0.52 * h_raw)]
    cx = float(0.5 * (np.percentile(mid[:, 0], 1) + np.percentile(mid[:, 0], 99)))
    cy = float(np.median(mid[:, 1]))
    obj.data.transform(Matrix.Scale(scale, 4) @ Matrix.Translation((-cx, -cy, -z_min)))
    obj.data.update()
    for p in obj.data.polygons:
        p.use_smooth = True
    print(f"  [Load] {name}: {len(obj.data.polygons):,} faces, h={target_h:.2f}m")
    return obj


def retopo_and_unwrap(high_obj: bpy.types.Object, name: str, target_tris: int = 10800,
                      head_z_frac: float = 0.74, target_h: float = 1.90) -> bpy.types.Object:
    low = high_obj.copy()
    low.data = high_obj.data.copy()
    low.name = f"Body_{name}"
    bpy.context.scene.collection.objects.link(low)
    bpy.ops.object.select_all(action="DESELECT")
    low.select_set(True)
    bpy.context.view_layer.objects.active = low

    cur_tris = sum(len(p.vertices) - 2 for p in low.data.polygons)
    if target_tris < cur_tris:
        dec = low.modifiers.new("Decimate", "DECIMATE")
        dec.ratio = target_tris / cur_tris
        dec.use_collapse_triangulate = True
        bpy.ops.object.modifier_apply(modifier=dec.name)

    # Weld close vertices & keep largest connected manifold component so Bone Heat is rock-solid!
    bm = bmesh.new()
    bm.from_mesh(low.data)
    bmesh.ops.remove_doubles(bm, verts=bm.verts[:], dist=0.0008)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    bm.verts.ensure_lookup_table()
    seen = set()
    comps = []
    for v in bm.verts:
        if v.index in seen:
            continue
        st = [v]
        comp = []
        seen.add(v.index)
        while st:
            cur = st.pop()
            comp.append(cur)
            for e in cur.link_edges:
                nb = e.other_vert(cur)
                if nb.index not in seen:
                    seen.add(nb.index)
                    st.append(nb)
        comps.append(comp)
    if len(comps) > 1:
        comps.sort(key=len, reverse=True)
        drop = [v for c in comps[1:] for v in c]
        bmesh.ops.delete(bm, geom=drop, context="VERTS")
        print(f"  [Clean] Removed {len(drop)} stray tiny floating verts from {name}")
    bm.to_mesh(low.data)
    bm.free()

    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.smart_project(angle_limit=math.radians(58.0), island_margin=0.003)
    bpy.ops.object.mode_set(mode="OBJECT")

    # Priority UV density: Face/Head 2.6x, Front & Back Torso 1.5x
    bm = bmesh.new()
    bm.from_mesh(low.data)
    uv_l = bm.loops.layers.uv.active
    if uv_l is not None:
        visited = set()
        for f in bm.faces:
            if f.index in visited:
                continue
            st = [f]
            island = []
            visited.add(f.index)
            while st:
                cf = st.pop()
                island.append(cf)
                for e in cf.edges:
                    for nf in e.link_faces:
                        if nf.index not in visited:
                            uc = {round(l[uv_l].uv.x, 4) for l in cf.loops if l.vert in e.verts}
                            un = {round(l[uv_l].uv.x, 4) for l in nf.loops if l.vert in e.verts}
                            if uc == un:
                                visited.add(nf.index)
                                st.append(nf)
            centers = [cf.calc_center_median() for cf in island]
            az = sum(c.z for c in centers) / len(centers)
            ax = sum(abs(c.x) for c in centers) / len(centers)
            sc = 1.0
            if az > head_z_frac * target_h and ax < 0.24:
                sc = 2.6
            elif 0.48 * target_h < az <= head_z_frac * target_h and ax < 0.28:
                sc = 1.5
            if sc != 1.0:
                uvs = [l[uv_l].uv for cf in island for l in cf.loops]
                cu = sum(u.x for u in uvs) / len(uvs)
                cv = sum(u.y for u in uvs) / len(uvs)
                for u in uvs:
                    u.x = cu + (u.x - cu) * sc
                    u.y = cv + (u.y - cv) * sc
        bm.to_mesh(low.data)
    bm.free()

    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.pack_islands(rotate=True, margin=0.003)
    bpy.ops.object.mode_set(mode="OBJECT")
    for p in low.data.polygons:
        p.use_smooth = True
    low.data.validate(verbose=False)
    low.data.update()
    print(f"  [Retopo] {low.name}: {len(low.data.polygons):,} tris, {len(low.data.vertices):,} verts")
    return low


def project_front_back_textures(
    name: str,
    high_obj: bpy.types.Object,
    low_obj: bpy.types.Object,
    ao_img: bpy.types.Image,
    front_path: Path,
    back_path: Path,
    res: int = 2048,
) -> tuple[bpy.types.Image, bpy.types.Image]:
    """Dual orthographic BVH-visible projection using BOTH front.png and back.png!"""
    pos_map = _bake_emit_field(low_obj, lambda nt: nt.nodes.new("ShaderNodeNewGeometry").outputs["Position"], res, f"_pos_{name}")
    nrm_map = _bake_emit_field(low_obj, lambda nt: nt.nodes.new("ShaderNodeNewGeometry").outputs["Normal"], res, f"_nrm_{name}")

    px, py, pz = pos_map[..., 0], pos_map[..., 1], pos_map[..., 2]
    nx, ny, nz = nrm_map[..., 0], nrm_map[..., 1], nrm_map[..., 2]
    nlen = np.sqrt(nx * nx + ny * ny + nz * nz)
    valid_uv = nlen > 0.1
    inv_n = 1.0 / np.maximum(nlen, 1e-6)
    nx, ny, nz = nx * inv_n, ny * inv_n, nz * inv_n

    pts = np.array([v.co for v in high_obj.data.vertices], dtype=np.float32)
    z_max = float(pts[:, 2].max())
    x_min, x_max = float(pts[:, 0].min()), float(pts[:, 0].max())
    m_cx = 0.5 * (x_min + x_max)
    m_w = max(x_max - x_min, 1e-4)

    def _fit_box(img_arr: np.ndarray) -> tuple[float, float, float, float]:
        fg = img_arr[..., 3] > 0.5
        ys, xs = np.where(fg)
        x0, x1 = float(xs.min()), float(xs.max())
        y0, y1 = float(ys.min()), float(ys.max())
        return 0.5 * (x0 + x1), max(x1 - x0, 1.0), y0, y1

    f_arr = load_rgba_topdown(front_path, sharpen=0.35)
    b_arr = load_rgba_topdown(back_path, sharpen=0.35)
    fcx, fw, fy0, fy1 = _fit_box(f_arr)
    bcx, bw, by0, by1 = _fit_box(b_arr)

    # Front: character -X (right) -> viewer left (u < fcx), +X (left) -> viewer right (u > fcx)
    uf = fcx + (px - m_cx) * (fw / m_w)
    vf = fy1 - (pz / z_max) * (fy1 - fy0)
    # Back: character +X (left) -> viewer left (u < bcx), -X (right) -> viewer right (u > bcx)
    ub = bcx - (px - m_cx) * (bw / m_w)
    vb = by1 - (pz / z_max) * (by1 - by0)

    sf = _sample_bilinear(f_arr, uf, vf)
    sb = _sample_bilinear(b_arr, ub, vb)

    # Strict eroded interior alpha (>0.92) + reject grazing |ny|<=0.24 so narrow side strips get clean dilated interior colors!
    af = (sf[..., 3] > 0.92).astype(np.float32)
    ab = (sb[..., 3] > 0.92).astype(np.float32)

    wf = np.power(np.clip(-ny - 0.18, 0.0, 1.0), 3.0) * af
    wb = np.power(np.clip(ny - 0.18, 0.0, 1.0), 3.0) * ab

    # Keep face strictly from front image
    face_zone = (pz > 0.70 * z_max) & (pz < 0.94 * z_max) & (np.abs(px) < 0.18) & (ny < -0.15)
    wf = np.where(face_zone, np.maximum(wf, af * 10.0), wf)

    w_sum = wf + wb
    has_hit = valid_uv & (w_sum > 1e-4)
    rgb = np.zeros((res, res, 3), dtype=np.float32)
    rgb = np.where(
        has_hit[..., None],
        (sf[..., :3] * wf[..., None] + sb[..., :3] * wb[..., None]) / np.maximum(w_sum[..., None], 1e-6),
        rgb,
    )

    # First dilate cleanly inside UV space (28 passes covers grazing side strips of limbs/boots/hair & UV gutters!)
    rgb = _bleed_rgb_from_mask(rgb, has_hit, iters=28)

    # AO cavity accent
    ao_w, ao_h = ao_img.size
    ao_buf = np.empty(ao_w * ao_h * 4, dtype=np.float32)
    ao_img.pixels.foreach_get(ao_buf)
    ao_small = ao_buf.reshape((ao_h, ao_w, 4))[..., 0]
    ao = np.repeat(np.repeat(ao_small, res // ao_w, axis=0), res // ao_w, axis=1) if ao_w != res else ao_small

    rgb = np.clip((rgb - 0.5) * 1.06 + 0.5, 0.0, 1.0)

    # Smart PBR MetallicSmoothness synthesis
    r, g, b = rgb[..., 0], rgb[..., 1], rgb[..., 2]
    luma = 0.299 * r + 0.587 * g + 0.114 * b
    sat = np.maximum(np.maximum(r, g), b) - np.minimum(np.minimum(r, g), b)
    is_gold = np.clip((r - b - 0.16) * 5.0, 0.0, 1.0) * np.clip((g - b - 0.07) * 5.0, 0.0, 1.0) * np.clip((luma - 0.34) * 4.0, 0.0, 1.0)
    is_gold = np.where(face_zone, 0.0, is_gold)
    is_iron = np.clip((0.12 - sat) * 10.0, 0.0, 1.0) * np.clip((luma - 0.14) * 8.0, 0.0, 1.0) * np.clip((0.46 - luma) * 8.0, 0.0, 1.0)
    # Exclude HanShuo's bright white wolf fur & LuQingheng's cream sleeves from iron
    is_iron = np.where(luma > 0.52, 0.0, is_iron)
    is_iron = np.where(face_zone, 0.0, is_iron)

    metallic = np.clip(is_gold * 0.84 + is_iron * 0.56, 0.0, 0.88)
    roughness = np.clip(0.76 - is_gold * 0.50 - is_iron * 0.34, 0.22, 0.84)
    roughness = np.where(face_zone, np.minimum(roughness, 0.54), roughness)
    smoothness = np.clip(1.0 - roughness, 0.08, 0.86)

    base_rgb = np.clip(rgb * (0.80 + 0.20 * ao[..., None]), 0.0, 1.0)
    b_out = np.ones((res, res, 4), dtype=np.float32)
    b_out[..., :3] = base_rgb

    step = res // ao_w
    m_ds = metallic[::step, ::step]
    s_ds = smoothness[::step, ::step]
    ms_out = np.stack([m_ds, m_ds, m_ds, s_ds], axis=-1).astype(np.float32)
    print(f"  [Tex] {name}: hit={has_hit.mean():.2%}, base_mean={np.round(base_rgb.mean(axis=(0, 1)), 3)}, smooth_mean={s_ds.mean():.3f}")
    assert float(base_rgb.max()) > 0.25, f"Projected BaseColor for {name} is black!"
    return b_out, ms_out


# ---------------------------------------------------------------------------
# 3. Auto-Fit Symmetric Unity-Humanoid-Named Skeleton Directly to 3D Mesh
# ---------------------------------------------------------------------------
CHAR_PROFILES = {
    "HanShuo": dict(
        height=1.94, is_apose=False,
        z_crotch=0.33, z_hip_joint=0.41, z_waist=0.51, z_chest=0.64,
        z_shoulder=0.74, z_neck=0.81, z_head_top=0.93,
        shoulder_x=0.29, leg_max_x=0.42, arm_z_min=0.66, arm_z_max=0.79,
    ),
    "ShenHeng": dict(
        height=1.98, is_apose=False,
        z_crotch=0.37, z_hip_joint=0.45, z_waist=0.54, z_chest=0.66,
        z_shoulder=0.74, z_neck=0.82, z_head_top=0.93,
        shoulder_x=0.24, leg_max_x=0.38, arm_z_min=0.68, arm_z_max=0.79,
    ),
    "LuQingheng": dict(
        height=1.82, is_apose=True,
        z_crotch=0.43, z_hip_joint=0.48, z_waist=0.60, z_chest=0.68,
        z_shoulder=0.74, z_neck=0.81, z_head_top=0.94,
        shoulder_x=0.145, leg_max_x=0.28, arm_z_min=0.47, arm_z_max=0.77,
    ),
}


def _central_x_cluster(sl: np.ndarray, gap: float = 0.045) -> np.ndarray:
    """Return ONLY the points belonging to the torso X-cluster spanning x=0 (excludes A-Pose forearms!)."""
    if len(sl) == 0:
        return sl
    xs = np.sort(sl[:, 0])
    breaks = np.where(np.diff(xs) > gap)[0]
    lo_x, hi_x = float(xs[0]), float(xs[-1])
    start = 0
    for b in list(breaks) + [len(xs) - 1]:
        a0, a1 = float(xs[start]), float(xs[b])
        if a0 <= 0.03 and a1 >= -0.03:
            lo_x, hi_x = a0, a1
            break
        start = b + 1
    return sl[(sl[:, 0] >= lo_x - 1e-4) & (sl[:, 0] <= hi_x + 1e-4)]


def measure_landmarks(pts: np.ndarray, cfg: dict) -> dict:
    H = cfg["height"]
    z_crotch = cfg["z_crotch"] * H
    z_hips = cfg["z_hip_joint"] * H
    z_waist = cfg["z_waist"] * H
    z_spine = z_waist + 0.025 * H
    z_chest = cfg["z_chest"] * H
    z_neck = cfg["z_neck"] * H
    z_head_top = cfg["z_head_top"] * H
    z_shoulder = cfg["z_shoulder"] * H

    # Measure real waist half-width & half-depth from central torso cluster ONLY (never A-Pose forearms!)
    leg_max_x = cfg["leg_max_x"]
    wsl_raw = pts[np.abs(pts[:, 2] - z_waist) < 0.028 * H]
    wsl = _central_x_cluster(wsl_raw)
    waist_rx = float(np.percentile(np.abs(wsl[:, 0]), 98)) if len(wsl) > 10 else 0.16
    waist_ry = float(np.percentile(np.abs(wsl[:, 1]), 96)) if len(wsl) > 10 else 0.11
    waist_cy = float(np.median(wsl[:, 1])) if len(wsl) > 10 else 0.0

    # Measure chest back Y from central torso cluster (excluding extended T-Pose arms)
    csl = pts[(np.abs(pts[:, 2] - z_chest) < 0.035 * H) & (np.abs(pts[:, 0]) < cfg["shoulder_x"] + 0.05)]
    chest_back_y = float(np.percentile(csl[:, 1], 97)) if len(csl) > 10 else 0.14
    chest_cy = float(np.median(csl[:, 1])) if len(csl) > 10 else 0.0

    hsl = pts[(pts[:, 2] > z_neck) & (pts[:, 2] < z_head_top) & (np.abs(pts[:, 0]) < 0.15)]
    head_cy = float(np.median(hsl[:, 1])) if len(hsl) > 10 else 0.0
    crown_sl = pts[(pts[:, 2] > H - 0.08) & (np.abs(pts[:, 0]) < 0.14)]
    crown_cy = float(np.median(crown_sl[:, 1])) if len(crown_sl) > 5 else head_cy

    # Symmetric leg joint centroids (strictly inside leg_max_x and below z_hip_joint)
    def leg_pt(z_val: float) -> Vector:
        sl = pts[(np.abs(pts[:, 2] - z_val) < 0.025 * H) & (np.abs(pts[:, 0]) < leg_max_x) & (np.abs(pts[:, 0]) > 0.02)]
        if len(sl) < 6:
            return Vector((0.12, 0.0, z_val))
        return Vector((float(np.median(np.abs(sl[:, 0]))), float(np.median(sl[:, 1])), z_val))

    hip_L = leg_pt(z_hips)
    hip_L.x = max(hip_L.x, waist_rx * 0.52)
    knee_L = leg_pt(z_hips * 0.56)
    ankle_L = leg_pt(0.068 * H)
    foot_sl = pts[(pts[:, 2] < 0.055 * H) & (np.abs(pts[:, 0]) < leg_max_x) & (np.abs(pts[:, 0]) > 0.02)]
    toe_y = float(np.percentile(foot_sl[:, 1], 8)) if len(foot_sl) > 10 else ankle_L.y - 0.13
    toe_L = Vector((ankle_L.x, min(toe_y + 0.04, ankle_L.y - 0.09), 0.028 * H))

    # Measure real arm centerline from shoulder_x out to fingertip (symmetrized L/R!)
    sx_start = cfg["shoulder_x"]
    arm_pts = pts[
        (np.abs(pts[:, 0]) >= sx_start)
        & (pts[:, 2] >= cfg["arm_z_min"] * H)
        & (pts[:, 2] <= cfg["arm_z_max"] * H)
    ]
    # For A-Pose (LuQingheng), strip any torso/hip points below armpit (z < z_shoulder - 0.08*H and |x| < waist_rx + 0.07)
    if cfg["is_apose"]:
        arm_pts = arm_pts[(arm_pts[:, 2] > z_shoulder - 0.10 * H) | (np.abs(arm_pts[:, 0]) > waist_rx + 0.07)]

    max_ax = float(np.percentile(np.abs(arm_pts[:, 0]), 99.6)) if len(arm_pts) > 30 else 0.45 * H
    xs_grid = np.linspace(sx_start + 0.015, max_ax - 0.008, 22)
    chain_pts: list[Vector] = []
    for xv in xs_grid:
        sl = arm_pts[np.abs(np.abs(arm_pts[:, 0]) - xv) < 0.022 * H]
        # Avoid HanShuo's wolf head (+X left shoulder) biasing upper-arm Z upward
        if cfg["height"] == 1.94 and xv < sx_start + 0.16:
            sl_r = sl[sl[:, 0] < 0]
            if len(sl_r) >= 4:
                sl = sl_r
        if len(sl) >= 4:
            chain_pts.append(Vector((float(xv), float(np.median(sl[:, 1])), float(np.median(sl[:, 2])))))
    if len(chain_pts) < 4:
        chain_pts = [Vector((sx_start, 0.0, z_shoulder)), Vector((max_ax, 0.0, z_shoulder - (0.45 if cfg["is_apose"] else 0.02)))]

    def sample_chain(frac: float) -> Vector:
        dists = [0.0]
        for a, b in zip(chain_pts[:-1], chain_pts[1:]):
            dists.append(dists[-1] + (b - a).length)
        target = frac * dists[-1]
        for i in range(len(dists) - 1):
            if dists[i + 1] >= target:
                t = (target - dists[i]) / max(dists[i + 1] - dists[i], 1e-6)
                return chain_pts[i].lerp(chain_pts[i + 1], t)
        return chain_pts[-1].copy()

    shoulder_L = Vector((sx_start, chest_cy, sample_chain(0.03).z))
    elbow_L = sample_chain(0.41)
    wrist_L = sample_chain(0.79)
    tip_L = chain_pts[-1].copy()
    palm_L = wrist_L.lerp(tip_L, 0.44)

    tsl = pts[(np.abs(pts[:, 2] - z_crotch * 0.85) < 0.03 * H) & (pts[:, 0] > 0.02) & (pts[:, 0] < leg_max_x)]
    thigh_rx = float(np.percentile(tsl[:, 0], 96)) if len(tsl) > 8 else waist_rx * 1.05

    lm = dict(
        H=H, z_crotch=z_crotch, z_hips=z_hips, z_waist=z_waist, z_spine=z_spine,
        z_chest=z_chest, z_neck=z_neck, z_head_top=z_head_top, z_shoulder=z_shoulder,
        waist_rx=waist_rx, waist_ry=waist_ry, waist_cy=waist_cy, thigh_rx=thigh_rx,
        chest_cy=chest_cy, chest_back_y=chest_back_y, head_cy=head_cy, crown_cy=crown_cy,
        hip_L=hip_L, knee_L=knee_L, ankle_L=ankle_L, toe_L=toe_L,
        shoulder_L=shoulder_L, elbow_L=elbow_L, wrist_L=wrist_L, palm_L=palm_L, tip_L=tip_L,
        is_apose=cfg["is_apose"],
    )
    print(
        f"  [Fit] {H:.2f}m | crotch={z_crotch:.2f} waist={z_waist:.2f} (rx={waist_rx:.2f},ry={waist_ry:.2f}) "
        f"| sh=({shoulder_L.x:.2f},{shoulder_L.z:.2f}) wr=({wrist_L.x:.2f},{wrist_L.z:.2f}) tip=({tip_L.x:.2f},{tip_L.z:.2f})"
    )
    return lm


def _mir(v: Vector) -> Vector:
    return Vector((-v.x, v.y, v.z))


def build_humanoid_rig(name: str, lm: dict) -> tuple[bpy.types.Object, set[str], set[str]]:
    arm_data = bpy.data.armatures.new(f"{name}_Rig")
    arm_obj = bpy.data.objects.new(f"{name}_Rig", arm_data)
    bpy.context.scene.collection.objects.link(arm_obj)
    bpy.context.view_layer.objects.active = arm_obj
    bpy.ops.object.mode_set(mode="EDIT")
    eb = arm_data.edit_bones

    core_deform: set[str] = set()
    sec_deform: set[str] = set()

    def add_bone(bname: str, parent: str | None, head: Vector, tail: Vector,
                 deform: bool = True, roll: float = 0.0, is_secondary: bool = False):
        if (tail - head).length < 0.015:
            tail = head + Vector((0.0, 0.0, 0.06))
        b = eb.new(bname)
        b.head = head.copy()
        b.tail = tail.copy()
        b.roll = roll
        b.use_connect = False
        b.use_deform = deform
        if parent is not None and parent in eb:
            b.parent = eb[parent]
        if deform:
            (sec_deform if is_secondary else core_deform).add(bname)
        return b

    H = lm["H"]
    add_bone("root", None, Vector((0, 0, 0)), Vector((0, -0.20, 0)), deform=False)
    add_bone("Hips", "root", Vector((0, lm["waist_cy"], lm["z_hips"])), Vector((0, lm["waist_cy"], lm["z_spine"])))
    add_bone("Spine", "Hips", Vector((0, lm["waist_cy"], lm["z_spine"])), Vector((0, lm["chest_cy"], lm["z_chest"])))
    add_bone("Chest", "Spine", Vector((0, lm["chest_cy"], lm["z_chest"])), Vector((0, lm["head_cy"], lm["z_neck"])))
    add_bone("Neck", "Chest", Vector((0, lm["head_cy"], lm["z_neck"])), Vector((0, lm["head_cy"], lm["z_neck"] + 0.055 * H)))
    add_bone("Head", "Neck", Vector((0, lm["head_cy"], lm["z_neck"] + 0.055 * H)), Vector((0, lm["head_cy"], lm["z_head_top"])))

    for side, fn in (("Left", lambda v: v), ("Right", _mir)):
        clav_h = fn(Vector((0.04, lm["chest_cy"], lm["z_shoulder"])))
        sh, el, wr, tip, palm = fn(lm["shoulder_L"]), fn(lm["elbow_L"]), fn(lm["wrist_L"]), fn(lm["tip_L"]), fn(lm["palm_L"])
        add_bone(f"{side}Shoulder", "Chest", clav_h, sh)
        add_bone(f"{side}UpperArm", f"{side}Shoulder", sh, el)
        add_bone(f"{side}LowerArm", f"{side}UpperArm", el, wr)
        add_bone(f"{side}Hand", f"{side}LowerArm", wr, tip)
        s_tag = "L" if side == "Left" else "R"
        add_bone(f"socket_weapon_{s_tag}", f"{side}Hand", palm, palm + Vector((0, -0.14, 0)), deform=False)

        hip, kn, an, toe = fn(lm["hip_L"]), fn(lm["knee_L"]), fn(lm["ankle_L"]), fn(lm["toe_L"])
        add_bone(f"{side}UpperLeg", "Hips", hip, kn)
        add_bone(f"{side}LowerLeg", f"{side}UpperLeg", kn, an)
        add_bone(f"{side}Foot", f"{side}LowerLeg", an, toe)
        add_bone(f"{side}Toes", f"{side}Foot", toe, toe + Vector((0, -0.06, 0)))

    add_bone("socket_back", "Chest", Vector((0, lm["chest_back_y"] + 0.02, lm["z_chest"] + 0.08)),
             Vector((0, lm["chest_back_y"] + 0.14, lm["z_chest"] + 0.16)), deform=False)

    # Secondary modular skirt/tasset chains (4 independent panels around waist!)
    wrx, wry, wcy, zw = lm["waist_rx"] + 0.022, lm["waist_ry"] + 0.022, lm["waist_cy"], lm["z_waist"]
    skirt_len = 0.42 if name == "HanShuo" else (0.50 if name == "ShenHeng" else 0.56)
    skirt_flare = 0.085
    skirt_specs = [
        ("Skirt_F", Vector((0, wcy - wry, zw)), Vector((0, wcy - wry - skirt_flare * 0.7, zw - skirt_len))),
        ("Skirt_B", Vector((0, wcy + wry, zw)), Vector((0, wcy + wry + skirt_flare * 1.15, zw - skirt_len))),
        ("Skirt_L", Vector((wrx, wcy, zw)), Vector((wrx + skirt_flare * 1.25, wcy, zw - skirt_len))),
        ("Skirt_R", Vector((-wrx, wcy, zw)), Vector((-wrx - skirt_flare * 1.25, wcy, zw - skirt_len))),
    ]
    for pref, p0, p2 in skirt_specs:
        p1 = p0.lerp(p2, 0.50)
        add_bone(f"{pref}_0", "Hips", p0, p1, deform=False, is_secondary=True)
        add_bone(f"{pref}_1", f"{pref}_0", p1, p2, deform=False, is_secondary=True)
        add_bone(f"{pref}_Tip", f"{pref}_1", p2, p2 + (p2 - p1).normalized() * 0.06, deform=False)
        sec_deform.update((f"{pref}_0", f"{pref}_1"))

    if name == "HanShuo":
        p0 = Vector((0, lm["crown_cy"], H - 0.02))
        pts_p = [
            p0,
            p0 + Vector((-0.02, 0.08, 0.14)),
            p0 + Vector((-0.04, 0.25, 0.18)),
            p0 + Vector((-0.06, 0.44, 0.08)),
        ]
        for i in range(3):
            parent = "Head" if i == 0 else f"Plume_{i - 1}"
            add_bone(f"Plume_{i}", parent, pts_p[i], pts_p[i + 1], deform=False, is_secondary=True)
            sec_deform.add(f"Plume_{i}")
        add_bone("Plume_Tip", "Plume_2", pts_p[3], pts_p[3] + Vector((0, 0.06, -0.04)), deform=False)

    elif name == "ShenHeng":
        # 3-column x 3-row spring-bone commander cape grid
        c_top_z = lm["z_shoulder"] + 0.02
        c_bot_z = 0.16
        c_by = lm["chest_back_y"] + 0.03
        for col_name, x_top, x_bot in (("Cape_L", lm["shoulder_L"].x * 0.90, 0.44),
                                        ("Cape_C", 0.0, 0.0),
                                        ("Cape_R", -lm["shoulder_L"].x * 0.90, -0.44)):
            p_top = Vector((x_top, c_by, c_top_z))
            p_bot = Vector((x_bot, c_by + 0.22, c_bot_z))
            pts_c = [p_top.lerp(p_bot, t) for t in (0.0, 0.33, 0.66, 1.0)]
            for i in range(3):
                parent = "Chest" if i == 0 else f"{col_name}_{i - 1}"
                add_bone(f"{col_name}_{i}", parent, pts_c[i], pts_c[i + 1], deform=False, is_secondary=True)
                sec_deform.add(f"{col_name}_{i}")
            add_bone(f"{col_name}_Tip", f"{col_name}_2", pts_c[3], pts_c[3] + Vector((0, 0.04, -0.06)), deform=False)

    elif name == "LuQingheng":
        # High raven ponytail (4-bone chain) + twin teal ribbons (3-bone chains each)
        p0 = Vector((0, lm["crown_cy"] + 0.01, H - 0.055))
        pts_h = [
            p0,
            p0 + Vector((0.0, 0.13, 0.11)),
            p0 + Vector((0.0, 0.26, -0.08)),
            p0 + Vector((0.0, 0.31, -0.34)),
            p0 + Vector((0.0, 0.33, -0.60)),
        ]
        for i in range(4):
            parent = "Head" if i == 0 else f"Hair_{i - 1}"
            add_bone(f"Hair_{i}", parent, pts_h[i], pts_h[i + 1], deform=False, is_secondary=True)
            sec_deform.add(f"Hair_{i}")
        add_bone("Hair_Tip", "Hair_3", pts_h[4], pts_h[4] + Vector((0, 0.02, -0.06)), deform=False)

        for side_s, sx in (("L", 1.0), ("R", -1.0)):
            r0 = p0 + Vector((sx * 0.035, 0.03, -0.01))
            pts_r = [
                r0,
                r0 + Vector((sx * 0.11, 0.16, -0.02)),
                r0 + Vector((sx * 0.17, 0.28, -0.26)),
                r0 + Vector((sx * 0.20, 0.34, -0.54)),
            ]
            for i in range(3):
                parent = "Head" if i == 0 else f"Ribbon_{side_s}_{i - 1}"
                add_bone(f"Ribbon_{side_s}_{i}", parent, pts_r[i], pts_r[i + 1], deform=False, is_secondary=True)
                sec_deform.add(f"Ribbon_{side_s}_{i}")
            add_bone(f"Ribbon_{side_s}_Tip", f"Ribbon_{side_s}_2", pts_r[3], pts_r[3] + Vector((sx * 0.02, 0.02, -0.06)), deform=False)

    bpy.ops.object.mode_set(mode="OBJECT")
    return arm_obj, core_deform, sec_deform


# ---------------------------------------------------------------------------
# 4. Bone-Heat Skinning + Strict Zero-Bleed Semantic Clamp & Assertion
# ---------------------------------------------------------------------------
def _seg_dist(p: Vector, a: Vector, b: Vector) -> float:
    ab = b - a
    l2 = ab.length_squared
    if l2 < 1e-10:
        return (p - a).length
    t = max(0.0, min(1.0, (p - a).dot(ab) / l2))
    return (p - (a + ab * t)).length


def skin_body_cleanly(body: bpy.types.Object, rig: bpy.types.Object, lm: dict,
                      core_deform: set[str], sec_deform: set[str]) -> None:
    # Ensure ONLY core 21 humanoid bones deform during Bone Heat!
    for b in rig.data.bones:
        b.use_deform = b.name in core_deform

    bpy.ops.object.select_all(action="DESELECT")
    body.select_set(True)
    rig.select_set(True)
    bpy.context.view_layer.objects.active = rig
    try:
        bpy.ops.object.parent_set(type="ARMATURE_AUTO")
        heat_ok = True
    except RuntimeError:
        bpy.ops.object.parent_set(type="ARMATURE_NAME")
        heat_ok = False

    # Build lookup of bone segments for fallback & semantic bleed cleanup
    segs = {b.name: (b.head_local.copy(), b.tail_local.copy()) for b in rig.data.bones if b.name in core_deform}
    arm_names_l = {"LeftShoulder", "LeftUpperArm", "LeftLowerArm", "LeftHand"}
    arm_names_r = {"RightShoulder", "RightUpperArm", "RightLowerArm", "RightHand"}
    arm_only = {"LeftUpperArm", "LeftLowerArm", "LeftHand", "RightUpperArm", "RightLowerArm", "RightHand"}
    leg_names = {"LeftUpperLeg", "LeftLowerLeg", "LeftFoot", "LeftToes", "RightUpperLeg", "RightLowerLeg", "RightFoot", "RightToes"}
    head_names = {"Neck", "Head"}
    vg_names = [g.name for g in body.vertex_groups]

    H = lm["H"]
    fixed_empty = 0
    cleaned_bleed = 0

    for v in body.data.vertices:
        p = v.co
        wmap = {vg_names[g.group]: g.weight for g in v.groups if g.weight > 1e-5 and vg_names[g.group] in core_deform}

        # Fallback to soft inverse-distance on nearest 2 core bones if Bone Heat missed a vertex
        if (not heat_ok) or sum(wmap.values()) < 0.25:
            fixed_empty += 1
            ds = sorted(((_seg_dist(p, a, b), bn) for bn, (a, b) in segs.items()), key=lambda t: t[0])[:2]
            wmap = {}
            for d, bn in ds:
                wmap[bn] = 1.0 / ((d + 0.015) ** 2.2)

        # Compute minimum distance to true arm vs true torso/leg
        d_arm = min(_seg_dist(p, *segs[bn]) for bn in arm_only if bn in segs)
        d_leg = min(_seg_dist(p, *segs[bn]) for bn in leg_names if bn in segs)

        # 1. Lower body / waist (clearly NOT near extended arms): zero ALL arm/shoulder weights!
        in_lower = p.z < lm["z_waist"] + 0.02 and (abs(p.x) < lm["waist_rx"] + 0.06 or d_leg < d_arm * 0.85)
        if in_lower:
            for bn in list(wmap.keys()):
                if bn in arm_names_l or bn in arm_names_r:
                    del wmap[bn]
                    cleaned_bleed += 1

        # 2. Head/crown: zero ALL arm/shoulder weights!
        if p.z > lm["z_neck"] + 0.03 * H and abs(p.x) < 0.20:
            for bn in list(wmap.keys()):
                if bn in arm_names_l or bn in arm_names_r or bn in leg_names:
                    del wmap[bn]
                    cleaned_bleed += 1

        # 3. Outer arms (past shoulder): zero ALL leg/hips/opposite-arm weights!
        if abs(p.x) > lm["shoulder_L"].x + 0.05 and d_arm < 0.14:
            for bn in list(wmap.keys()):
                if bn in leg_names or bn == "Hips" or bn in head_names:
                    del wmap[bn]
                    cleaned_bleed += 1
                if p.x > 0 and bn in arm_names_r:
                    del wmap[bn]
                elif p.x < 0 and bn in arm_names_l:
                    del wmap[bn]

        # 4. HanShuo wolf head rests on left shoulder/chest: keep it cleanly on LeftShoulder/Chest/Spine (never LowerArm/Hand)
        if body.name == "Body_HanShuo" and p.z > lm["z_shoulder"] + 0.04 and abs(p.x) < lm["elbow_L"].x:
            for bn in ("LeftLowerArm", "LeftHand", "RightLowerArm", "RightHand"):
                if bn in wmap:
                    del wmap[bn]
                    cleaned_bleed += 1

        # 5. Prevent Left leg <-> Right leg bleed below crotch
        if p.z < lm["z_crotch"] - 0.02:
            for bn in list(wmap.keys()):
                if p.x > 0.01 and bn.startswith("Right"):
                    del wmap[bn]
                    cleaned_bleed += 1
                elif p.x < -0.01 and bn.startswith("Left"):
                    del wmap[bn]
                    cleaned_bleed += 1

        if not wmap:
            # Nearest valid bone fallback
            allowed = leg_names | {"Hips"} if in_lower else (head_names if p.z > lm["z_neck"] else core_deform)
            best = min(allowed, key=lambda bn: _seg_dist(p, *segs[bn]))
            wmap = {best: 1.0}

        # Normalize top 4 influences
        top = sorted(wmap.items(), key=lambda kv: -kv[1])[:4]
        tot = sum(val for _, val in top) or 1.0
        for g in body.vertex_groups:
            g.remove([v.index])
        for bn, val in top:
            vg = body.vertex_groups.get(bn) or body.vertex_groups.new(name=bn)
            vg.add([v.index], val / tot, "REPLACE")

    # Re-enable secondary deform bones for modular attachments
    for b in rig.data.bones:
        if b.name in sec_deform:
            b.use_deform = True

    # Strict automated audit assertion
    vg_names = [g.name for g in body.vertex_groups]
    leak_low = 0
    leak_head = 0
    for v in body.data.vertices:
        p = v.co
        for g in v.groups:
            if g.weight <= 0.01:
                continue
            bn = vg_names[g.group]
            if p.z < lm["z_waist"] and abs(p.x) < lm["waist_rx"] + 0.04 and bn in arm_only:
                leak_low += 1
                break
            if p.z > lm["z_neck"] + 0.04 * H and abs(p.x) < 0.18 and bn in arm_only:
                leak_head += 1
                break
    print(f"  [Skin] {body.name}: heat_ok={heat_ok}, fallback={fixed_empty}, cleaned={cleaned_bleed}, leak_low={leak_low}, leak_head={leak_head}")
    assert leak_low == 0 and leak_head == 0, f"Weight bleed detected on {body.name}!"


# ---------------------------------------------------------------------------
# 5. Modular Independent Skinned Sub-Meshes (Capes, Skirts, Hair, Quiver, Weapons)
# ---------------------------------------------------------------------------
def _bind_object_weights(obj: bpy.types.Object, rig: bpy.types.Object,
                         vert_w: list[dict[str, float]]) -> bpy.types.Object:
    obj.parent = rig
    obj.matrix_parent_inverse = Matrix.Identity(4)
    obj.vertex_groups.clear()
    by_b: dict[str, list[tuple[int, float]]] = {}
    for i, wm in enumerate(vert_w):
        tot = sum(wm.values()) or 1.0
        for bn, val in wm.items():
            if val > 1e-4:
                by_b.setdefault(bn, []).append((i, val / tot))
    for bn, entries in by_b.items():
        vg = obj.vertex_groups.new(name=bn)
        for i, val in entries:
            vg.add([i], val, "REPLACE")
    mod = obj.modifiers.new("Armature", "ARMATURE")
    mod.object = rig
    for p in obj.data.polygons:
        p.use_smooth = True
    return obj


def _make_cloth_grid(name: str, grid_pts: list[list[Vector]], mat: bpy.types.Material,
                     rig: bpy.types.Object, weight_fn, u_range=(0.0, 1.0),
                     solidify: float = 0.0) -> bpy.types.Object:
    """Create a smooth UV-mapped curved cloth grid (rows: top=0..ny-1=bottom, cols: 0..nx-1)."""
    ny = len(grid_pts)
    nx = len(grid_pts[0])
    bm = bmesh.new()
    uv_l = bm.loops.layers.uv.new("UVMap")
    vgrid = []
    vw = []
    for iy in range(ny):
        tv = 1.0 - iy / max(ny - 1, 1)  # 1=top, 0=bottom
        row = []
        for ix in range(nx):
            tu = u_range[0] + (u_range[1] - u_range[0]) * (ix / max(nx - 1, 1))
            bv = bm.verts.new(grid_pts[iy][ix])
            row.append(bv)
            vw.append(weight_fn(ix / max(nx - 1, 1), iy / max(ny - 1, 1)))
        vgrid.append(row)
    for iy in range(ny - 1):
        for ix in range(nx - 1):
            v00, v10 = vgrid[iy][ix], vgrid[iy][ix + 1]
            v01, v11 = vgrid[iy + 1][ix], vgrid[iy + 1][ix + 1]
            f = bm.faces.new((v00, v01, v11, v10))
            u0 = u_range[0] + (u_range[1] - u_range[0]) * (ix / max(nx - 1, 1))
            u1 = u_range[0] + (u_range[1] - u_range[0]) * ((ix + 1) / max(nx - 1, 1))
            t0 = 1.0 - iy / max(ny - 1, 1)
            t1 = 1.0 - (iy + 1) / max(ny - 1, 1)
            for lp, uv in zip(f.loops, ((u0, t0), (u0, t1), (u1, t1), (u1, t0))):
                lp[uv_l].uv = uv
    bmesh.ops.triangulate(bm, faces=bm.faces[:])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    obj = bpy.data.objects.new(name, me)
    obj.data.materials.append(mat)
    bpy.context.scene.collection.objects.link(obj)
    _bind_object_weights(obj, rig, vw)
    if solidify > 0.0:
        bpy.ops.object.select_all(action="DESELECT")
        obj.select_set(True)
        bpy.context.view_layer.objects.active = obj
        sol = obj.modifiers.new("Solidify", "SOLIDIFY")
        sol.thickness = solidify
        sol.offset = 0.0
        # Move solidify above Armature
        bpy.ops.object.modifier_move_to_index(modifier=sol.name, index=0)
        bpy.ops.object.modifier_apply(modifier=sol.name)
    return obj


def _make_chain_weight(prefix: str, n_bones: int, root_bone: str, t_down: float) -> dict[str, float]:
    """Smooth overlap weighting along a sequential spring-bone chain (0=root, 1=tip)."""
    if t_down <= 0.04:
        return {root_bone: 1.0}
    u = t_down * n_bones
    idx = min(n_bones - 1, int(u))
    frac = u - idx
    if idx == 0:
        w0 = _smoothstep(0.0, 0.45, frac)
        return {root_bone: 1.0 - w0, f"{prefix}_0": w0}
    return {f"{prefix}_{idx - 1}": 1.0 - frac, f"{prefix}_{idx}": frac}


def _make_arc_flap(name: str, rig: bpy.types.Object, lm: dict, mat: bpy.types.Material,
                   ang_center: float, ang_span_top: float, ang_span_bot: float,
                   length: float, flare: float, chain_prefix: str,
                   z_offset: float = 0.015, r_pad: float = 0.024,
                   hem_shape: str = "flat", nx: int = 7, ny: int = 7,
                   solidify: float = 0.012) -> bpy.types.Object:
    """Curved elliptical arc skirt/tasset flap wrapped snugly outside waist (angle 0 = +X, -pi/2 = -Y front)."""
    rx0, ry0 = lm["waist_rx"] + r_pad, lm["waist_ry"] + r_pad
    wcy, z0 = lm["waist_cy"], lm["z_waist"] + z_offset
    grid = []
    for iy in range(ny):
        ty = iy / (ny - 1)
        span = ang_span_top + (ang_span_bot - ang_span_top) * ty
        rx = rx0 + flare * (ty ** 1.12)
        ry = ry0 + flare * (ty ** 1.12)
        row = []
        for ix in range(nx):
            tx = ix / (nx - 1)
            a = ang_center + (tx - 0.5) * span
            # Hem contour
            drop = length
            if hem_shape == "chevron":
                drop *= (1.0 - abs(tx - 0.5) * 0.42)
            elif hem_shape == "diag_r":
                drop *= (0.72 + 0.40 * tx)
            elif hem_shape == "diag_l":
                drop *= (1.12 - 0.40 * tx)
            elif hem_shape == "swallow":
                drop *= (0.78 + 0.34 * abs(tx - 0.5) * 2.0)
            z = z0 - drop * ty
            row.append(Vector((cos(a) * rx, wcy + sin(a) * ry, z)))
        grid.append(row)
    return _make_cloth_grid(
        name, grid, mat, rig,
        lambda tx, ty: _make_chain_weight(chain_prefix, 2, "Hips", ty),
        solidify=solidify,
    )


def _make_tapered_tube(name: str, spine: list[tuple[Vector, float, float]], mat: bpy.types.Material,
                       rig: bpy.types.Object, weight_fn, segs: int = 10) -> bpy.types.Object:
    """Sculpted smooth tapered tube (hair lock / ponytail / plume / quiver)."""
    bm = bmesh.new()
    uv_l = bm.loops.layers.uv.new("UVMap")
    rings = []
    vw = []
    n = len(spine)
    for i, (pt, rx, ry) in enumerate(spine):
        t = i / max(n - 1, 1)
        tang = (spine[min(i + 1, n - 1)][0] - spine[max(i - 1, 0)][0]).normalized()
        ref = Vector((1, 0, 0)) if abs(tang.x) < 0.85 else Vector((0, 1, 0))
        bx = tang.cross(ref).normalized()
        by = tang.cross(bx).normalized()
        ring = []
        for s in range(segs):
            a = (s / segs) * tau
            pos = pt + bx * (cos(a) * rx) + by * (sin(a) * ry)
            ring.append(bm.verts.new(pos))
            vw.append(weight_fn(t))
        rings.append(ring)
    for i in range(n - 1):
        t0, t1 = 1.0 - i / max(n - 1, 1), 1.0 - (i + 1) / max(n - 1, 1)
        for s in range(segs):
            sn = (s + 1) % segs
            f = bm.faces.new((rings[i][s], rings[i][sn], rings[i + 1][sn], rings[i + 1][s]))
            u0, u1 = s / segs, (s + 1) / segs
            for lp, uv in zip(f.loops, ((u0, t0), (u1, t0), (u1, t1), (u0, t1))):
                lp[uv_l].uv = uv
    bm.faces.new(rings[0][::-1])
    bm.faces.new(rings[-1])
    bmesh.ops.triangulate(bm, faces=bm.faces[:])
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces[:])
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    obj = bpy.data.objects.new(name, me)
    obj.data.materials.append(mat)
    bpy.context.scene.collection.objects.link(obj)
    return _bind_object_weights(obj, rig, vw)


def _join_skinned(objs: list[bpy.types.Object], name: str) -> bpy.types.Object:
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    if len(objs) > 1:
        bpy.ops.object.join()
    res = bpy.context.view_layer.objects.active
    res.name = name
    return res


def _build_quiver(rig: bpy.types.Object, lm: dict) -> bpy.types.Object:
    """Angled stitched leather quiver with 6 ivory-fletched arrows on socket_back (Chest)."""
    m_leather = _get_mat("leather", (0.36, 0.22, 0.14), roughness=0.68)
    m_gold = _get_mat("gold", (0.86, 0.66, 0.26), metallic=0.85, roughness=0.28)
    m_wood = _get_mat("wood", (0.50, 0.36, 0.24), roughness=0.72)
    m_cream = _get_mat("cream", (0.88, 0.82, 0.70), roughness=0.78)
    sb = SkinBuilder("Gear_Quiver")
    sb.loft("leather", [(0, 0, -0.26, 0.036, 0.030), (0, 0, 0.02, 0.052, 0.042), (0, 0, 0.26, 0.062, 0.050)],
            "Chest", n=10, smooth=True, cap_bottom=True)
    sb.loft("gold", [(0, 0, 0.22, 0.066, 0.054), (0, 0, 0.265, 0.068, 0.056)],
            "Chest", n=10, smooth=False)
    for ox, oy in ((-0.024, -0.012), (0.0, -0.018), (0.024, -0.010), (-0.018, 0.015), (0.008, 0.016), (0.026, 0.012)):
        sb.loft("wood", [(ox, oy, 0.20, 0.0045, 0.0045), (ox * 1.15, oy * 1.15, 0.44, 0.004, 0.004)], "Chest", n=5)
        sb.loft("cream", [(ox * 1.1, oy * 1.1, 0.34, 0.014, 0.004), (ox * 1.15, oy * 1.15, 0.45, 0.016, 0.004), (ox * 1.15, oy * 1.15, 0.47, 0.003, 0.003)], "Chest", n=4)
    q = sb.build_object(None)
    # Place diagonally high across upper shoulder blades (-X to +X) so fletched arrows fan cleanly above her left shoulder
    q_pos = Vector((-0.01, lm["chest_back_y"] + 0.048, lm["z_chest"] + 0.115))
    mat = Matrix.Translation(q_pos) @ Matrix.Rotation(math.radians(30.0), 4, "Y") @ Matrix.Rotation(math.radians(10.0), 4, "X")
    q.data.transform(mat)
    q.data.update()
    q.parent = rig
    q.matrix_parent_inverse = Matrix.Identity(4)
    q.vertex_groups.clear()
    vg = q.vertex_groups.new(name="Chest")
    vg.add(list(range(len(q.data.vertices))), 1.0, "REPLACE")
    mod = q.modifiers.new("Armature", "ARMATURE")
    mod.object = rig
    return q


def _compute_arm_to_canon_quat(rest_dir: Vector) -> Quaternion:
    """Pure Y-axis (around +Y back) rotation bringing an extended T/A-Pose arm straight down to -Z,
    keeping palm-down (-Z) naturally facing inward toward the thigh!"""
    d = rest_dir.normalized()
    # In XZ plane, angle from (0, 0, -1): rotate around +Y maps (x, 0, z) -> (x cos + z sin, 0, -x sin + z cos)
    # Want (d.x cos + d.z sin) = 0, (-d.x sin + d.z cos) < 0  => theta = atan2(d.x, -d.z)
    theta = atan2(d.x, -d.z)
    return Quaternion((0.0, 1.0, 0.0), theta)


def _mount_weapon_in_canonical_palm(w_obj: bpy.types.Object, rig: bpy.types.Object,
                                    bone_name: str, palm_rest: Vector, hand_head_rest: Vector,
                                    hand_dir_rest: Vector, canon_rot_xyz: tuple[float, float, float],
                                    scale: float = 1.0) -> bpy.types.Object:
    """Author weapon in intuitive canonical arms-down palm orientation, then rotate back
    into the character's exact T/A-Pose rest hand space so it sits dead-center inside the palm!"""
    # CRITICAL: clear any pre-existing parent/world offset left by build_weapon_* helpers!
    w_obj.parent = None
    w_obj.parent_type = "OBJECT"
    w_obj.parent_bone = ""
    w_obj.modifiers.clear()
    w_obj.matrix_world = Matrix.Identity(4)
    w_obj.matrix_parent_inverse = Matrix.Identity(4)

    q_down = _compute_arm_to_canon_quat(hand_dir_rest)
    q_to_rest = q_down.inverted()
    palm_canon = hand_head_rest + q_down @ (palm_rest - hand_head_rest)

    m_canon = (
        Matrix.Translation(palm_canon)
        @ Matrix.Rotation(canon_rot_xyz[2], 4, "Z")
        @ Matrix.Rotation(canon_rot_xyz[1], 4, "Y")
        @ Matrix.Rotation(canon_rot_xyz[0], 4, "X")
        @ Matrix.Scale(scale, 4)
    )
    m_back = Matrix.Translation(hand_head_rest) @ q_to_rest.to_matrix().to_4x4() @ Matrix.Translation(-hand_head_rest)
    w_obj.data.transform(m_back @ m_canon)
    w_obj.data.update()

    bpy.ops.object.select_all(action="DESELECT")
    w_obj.select_set(True)
    bpy.context.view_layer.objects.active = w_obj
    tri = w_obj.modifiers.new("Tri", "TRIANGULATE")
    bpy.ops.object.modifier_apply(modifier=tri.name)

    w_obj.parent = rig
    w_obj.parent_type = "OBJECT"
    w_obj.matrix_parent_inverse = Matrix.Identity(4)
    w_obj.matrix_world = Matrix.Identity(4)
    w_obj.vertex_groups.clear()
    vg = w_obj.vertex_groups.new(name=bone_name)
    vg.add(list(range(len(w_obj.data.vertices))), 1.0, "REPLACE")
    mod = w_obj.modifiers.new("Armature", "ARMATURE")
    mod.object = rig
    return w_obj


def build_modular_attachments(name: str, rig: bpy.types.Object, lm: dict) -> list[bpy.types.Object]:
    cloth_n = SHARED_TEX / "Mod_Cloth_Normal.png"
    lam_n = SHARED_TEX / "Mod_Lamellar_Normal.png"
    hair_n = SHARED_TEX / "Mod_Hair_Normal.png"
    objs: list[bpy.types.Object] = []

    wr_R = _mir(lm["wrist_L"])
    palm_R = _mir(lm["palm_L"])
    dir_R = (_mir(lm["tip_L"]) - wr_R).normalized()
    wr_L = lm["wrist_L"]
    palm_L = lm["palm_L"]
    dir_L = (lm["tip_L"] - wr_L).normalized()
    # Canonical arms-down right hand is (0,0,-1); +125 deg around X aims blade forward-down into clenched fist
    # (matching build_game_heroes.py so combat idle & swings align cleanly!)
    blade_rot = (math.radians(125.0), 0.0, 0.0)

    if name == "HanShuo":
        m_plume = _get_mat("Mod_Hair_Crimson", (0.65, 0.16, 0.13), SHARED_TEX / "Mod_Hair_Crimson.png", hair_n, roughness=0.58)
        m_apron = _get_mat("Mod_Apron_HanShuo", (0.22, 0.24, 0.38), SHARED_TEX / "Mod_Apron_HanShuo.png", cloth_n, double_sided=True, roughness=0.78)
        m_tass = _get_mat("Mod_Tasset_HanShuo", (0.28, 0.30, 0.36), SHARED_TEX / "Mod_Tasset_HanShuo.png", lam_n, double_sided=True, metallic=0.56, roughness=0.42)

        # Sweeping multi-tuft crimson helmet plume
        p0 = Vector((0, lm["crown_cy"], lm["H"] - 0.02))
        tufts = []
        for idx, (ox, oz, sc_r) in enumerate(((0.0, 0.0, 1.0), (-0.045, -0.02, 0.72), (0.045, -0.015, 0.70))):
            sp = [
                (p0 + Vector((ox * 0.2, 0.0, 0.0)), 0.032 * sc_r, 0.032 * sc_r),
                (p0 + Vector((ox * 0.7, 0.09, 0.14 + oz)), 0.068 * sc_r, 0.062 * sc_r),
                (p0 + Vector((ox * 1.1 - 0.03, 0.27, 0.18 + oz)), 0.082 * sc_r, 0.068 * sc_r),
                (p0 + Vector((ox * 1.2 - 0.05, 0.45, 0.08 + oz)), 0.048 * sc_r, 0.038 * sc_r),
                (p0 + Vector((ox * 1.2 - 0.06, 0.54, 0.00 + oz)), 0.006, 0.006),
            ]
            tufts.append(_make_tapered_tube(f"Plume_{idx}", sp, m_plume, rig, lambda t: _make_chain_weight("Plume", 3, "Head", t), segs=8))
        objs.append(_join_skinned(tufts, "Hair_Plume"))

        # 4 articulated lamellar/cloth waist tassets (tucked snugly beneath the belt buckle!)
        flaps = [
            _make_arc_flap("F", rig, lm, m_apron, -pi * 0.5, 0.60, 0.68, 0.44, 0.085, "Skirt_F", z_offset=-0.02, r_pad=0.010, hem_shape="chevron", solidify=0.012),
            _make_arc_flap("B", rig, lm, m_apron, pi * 0.5, 0.90, 1.00, 0.42, 0.105, "Skirt_B", z_offset=-0.02, r_pad=0.010, solidify=0.012),
            _make_arc_flap("L", rig, lm, m_tass, 0.0, 1.00, 1.10, 0.40, 0.125, "Skirt_L", z_offset=-0.02, r_pad=0.014, solidify=0.015),
            _make_arc_flap("R", rig, lm, m_tass, pi, 1.00, 1.10, 0.40, 0.125, "Skirt_R", z_offset=-0.02, r_pad=0.014, solidify=0.015),
        ]
        objs.append(_join_skinned(flaps, "Cloth_Tassets"))

        dadao = build_weapon_dadao(rig, "Weapon_Dadao")
        objs.append(_mount_weapon_in_canonical_palm(dadao, rig, "RightHand", palm_R, wr_R, dir_R, blade_rot, scale=1.06))

    elif name == "ShenHeng":
        m_cape = _get_mat("Mod_Cape_ShenHeng", (0.50, 0.14, 0.14), SHARED_TEX / "Mod_Cape_ShenHeng.png", cloth_n, double_sided=True, roughness=0.80)
        m_apron = _get_mat("Mod_Apron_ShenHeng", (0.36, 0.38, 0.35), SHARED_TEX / "Mod_Apron_ShenHeng.png", cloth_n, double_sided=True, roughness=0.78)
        m_tass = _get_mat("Mod_Tasset_ShenHeng", (0.44, 0.34, 0.26), SHARED_TEX / "Mod_Tasset_ShenHeng.png", lam_n, double_sided=True, metallic=0.52, roughness=0.44)

        # Grand 3-column spring-bone crimson commander cape
        nx, ny = 11, 10
        z_top, z_bot = lm["z_shoulder"] + 0.025, 0.16
        w_top = lm["shoulder_L"].x * 1.02
        w_bot = 0.50
        by = lm["chest_back_y"] + 0.035
        c_grid = []
        for iy in range(ny):
            ty = iy / (ny - 1)
            hw = w_top + (w_bot - w_top) * (ty ** 0.92)
            z = z_top + (z_bot - z_top) * ty
            y_base = by + 0.22 * (ty ** 1.08)
            row = []
            for ix in range(nx):
                tx = ix / (nx - 1)
                sx = (tx - 0.5) * 2.0  # -1..1
                x = sx * hw
                # Gentle wrap-forward at outer shoulders & realistic pleated wave
                wrap = -0.055 * (1.0 - ty * 0.7) * (sx * sx)
                pleat = 0.022 * ty * sin(sx * pi * 2.5)
                row.append(Vector((x, y_base + wrap + pleat, z)))
            c_grid.append(row)

        def cape_w(tx: float, ty: float) -> dict[str, float]:
            if ty <= 0.05:
                return {"Chest": 1.0}
            w_r = _smoothstep(0.50, 0.05, tx)
            w_l = _smoothstep(0.50, 0.95, tx)
            w_c = max(0.0, 1.0 - w_r - w_l)
            # Blend smoothly with Chest at upper drape
            out: dict[str, float] = {}
            for pref, cw in (("Cape_R", w_r), ("Cape_C", w_c), ("Cape_L", w_l)):
                if cw <= 1e-4:
                    continue
                for bn, val in _make_chain_weight(pref, 3, "Chest", ty).items():
                    out[bn] = out.get(bn, 0.0) + val * cw
            return out

        objs.append(_make_cloth_grid("Cloth_Cape", c_grid, m_cape, rig, cape_w, solidify=0.008))

        flaps = [
            _make_arc_flap("F", rig, lm, m_apron, -pi * 0.5, 0.50, 0.56, 0.54, 0.075, "Skirt_F", z_offset=-0.02, r_pad=0.010, solidify=0.011),
            _make_arc_flap("B", rig, lm, m_cape, pi * 0.5, 0.84, 0.96, 0.48, 0.11, "Skirt_B", z_offset=-0.02, r_pad=0.010, solidify=0.011),
            _make_arc_flap("L", rig, lm, m_tass, 0.0, 0.98, 1.12, 0.44, 0.125, "Skirt_L", z_offset=-0.02, r_pad=0.014, solidify=0.014),
            _make_arc_flap("R", rig, lm, m_tass, pi, 0.98, 1.12, 0.44, 0.125, "Skirt_R", z_offset=-0.02, r_pad=0.014, solidify=0.014),
        ]
        objs.append(_join_skinned(flaps, "Cloth_Skirt"))

        jian = build_weapon_hanjian(rig, "Weapon_HanJian")
        objs.append(_mount_weapon_in_canonical_palm(jian, rig, "RightHand", palm_R, wr_R, dir_R, blade_rot, scale=1.06))

    elif name == "LuQingheng":
        m_hair = _get_mat("Mod_Hair_Raven", (0.14, 0.12, 0.15), SHARED_TEX / "Mod_Hair_Raven.png", hair_n, roughness=0.48)
        m_rib = _get_mat("Mod_Ribbon_Teal", (0.15, 0.50, 0.54), SHARED_TEX / "Mod_Ribbon_Teal.png", cloth_n, double_sided=True, roughness=0.68)
        m_skirt = _get_mat("Mod_Skirt_LuQingheng", (0.14, 0.46, 0.50), SHARED_TEX / "Mod_Skirt_LuQingheng.png", cloth_n, double_sided=True, roughness=0.72)
        m_sash = _get_mat("Mod_Sash_Ochre", (0.80, 0.56, 0.18), SHARED_TEX / "Mod_Sash_Ochre.png", cloth_n, double_sided=True, roughness=0.74)
        m_ltass = _get_mat("Mod_Tasset_LuLeather", (0.38, 0.25, 0.19), SHARED_TEX / "Mod_Tasset_LuLeather.png", lam_n, double_sided=True, roughness=0.58)

        # Lush 4-strand high raven ponytail arching cleanly back from the gold crown ring
        p0 = Vector((0, lm["crown_cy"] + 0.01, lm["H"] - 0.055))
        strands = []
        for idx, (ox, oy, oz, sc_r, length_k) in enumerate((
            (0.0, 0.0, 0.0, 1.0, 1.0),
            (-0.048, 0.01, -0.02, 0.68, 0.88),
            (0.048, 0.01, -0.02, 0.68, 0.88),
            (0.0, -0.025, -0.04, 0.58, 0.72),
        )):
            sp = [
                (p0 + Vector((ox * 0.25, 0.0, 0.0)), 0.036 * sc_r, 0.034 * sc_r),
                (p0 + Vector((ox * 0.65, 0.13 + oy, 0.11 + oz)), 0.070 * sc_r, 0.060 * sc_r),
                (p0 + Vector((ox * 1.10, 0.26 + oy, -0.08 * length_k + oz)), 0.072 * sc_r, 0.056 * sc_r),
                (p0 + Vector((ox * 1.25, 0.31 + oy, -0.34 * length_k + oz)), 0.050 * sc_r, 0.038 * sc_r),
                (p0 + Vector((ox * 1.35, 0.33 + oy, -0.62 * length_k + oz)), 0.006, 0.006),
            ]
            strands.append(_make_tapered_tube(f"HairLock_{idx}", sp, m_hair, rig, lambda t: _make_chain_weight("Hair", 4, "Head", t), segs=9))
        objs.append(_join_skinned(strands, "Hair_Ponytail"))

        # Twin graceful flowing teal silk hair ribbons
        ribbons = []
        for side_s, sx in (("L", 1.0), ("R", -1.0)):
            r0 = p0 + Vector((sx * 0.032, 0.03, -0.01))
            r_grid = []
            for iy in range(9):
                ty = iy / 8.0
                cx = r0.x + sx * (0.19 * (ty ** 0.82)) + sx * 0.025 * sin(ty * pi * 2.0)
                cy = r0.y + 0.32 * (ty ** 0.90) + 0.02 * cos(ty * pi * 2.0)
                cz = r0.z + 0.03 * sin(ty * pi) - 0.54 * (ty ** 1.25)
                hw = 0.016 + 0.018 * sin(ty * pi * 0.78) * (1.0 - ty * 0.45)
                r_grid.append([Vector((cx - hw, cy, cz)), Vector((cx + hw, cy, cz))])
            ribbons.append(_make_cloth_grid(
                f"Rib_{side_s}", r_grid, m_rib, rig,
                lambda tx, ty, s=side_s: _make_chain_weight(f"Ribbon_{s}", 3, "Head", ty),
            ))
        objs.append(_join_skinned(ribbons, "Hair_Ribbons"))

        # Iconic asymmetrical split teal combat skirt + front ochre sash tails + right leather hip tasset (snug under sash!)
        flaps = [
            _make_arc_flap("SashF1", rig, lm, m_sash, -pi * 0.5 + 0.14, 0.24, 0.28, 0.48, 0.09, "Skirt_F", z_offset=-0.025, r_pad=0.012, hem_shape="chevron", nx=5, ny=6, solidify=0.007),
            _make_arc_flap("SashF2", rig, lm, m_sash, -pi * 0.5 - 0.08, 0.20, 0.22, 0.36, 0.08, "Skirt_F", z_offset=-0.025, r_pad=0.015, hem_shape="chevron", nx=5, ny=6, solidify=0.007),
            _make_arc_flap("Back", rig, lm, m_skirt, pi * 0.5, 1.35, 1.55, 0.56, 0.165, "Skirt_B", z_offset=-0.025, r_pad=0.006, hem_shape="swallow", solidify=0.008),
            _make_arc_flap("Left", rig, lm, m_skirt, 0.08, 1.05, 1.25, 0.54, 0.175, "Skirt_L", z_offset=-0.025, r_pad=0.008, hem_shape="diag_l", solidify=0.008),
            _make_arc_flap("Right", rig, lm, m_skirt, pi - 0.08, 1.05, 1.25, 0.54, 0.175, "Skirt_R", z_offset=-0.025, r_pad=0.008, hem_shape="diag_r", solidify=0.008),
            _make_arc_flap("RightHip", rig, lm, m_ltass, pi - 0.18, 0.72, 0.80, 0.24, 0.075, "Skirt_R", z_offset=-0.020, r_pad=0.014, solidify=0.011),
        ]
        objs.append(_join_skinned(flaps, "Cloth_Skirt"))

        # Diagonal leather quiver with 6 arrows on back
        objs.append(_build_quiver(rig, lm))

        # Recurve bow cleanly mounted in LEFT palm (upright vertical when left arm aims forward!)
        bow = build_weapon_bow(rig, "Weapon_Bow")
        bow_rot = (math.radians(6.0), 0.0, math.radians(-4.0))
        objs.append(_mount_weapon_in_canonical_palm(bow, rig, "LeftHand", palm_L, wr_L, dir_L, bow_rot, scale=0.92))

        # Agile short Han blade mounted in RIGHT palm (active during melee combos)
        blade = build_weapon_hanjian(rig, "Weapon_LuBlade")
        objs.append(_mount_weapon_in_canonical_palm(blade, rig, "RightHand", palm_R, wr_R, dir_R, blade_rot, scale=0.72))

        # Matching sheathed short blade in dark leather scabbard angled BACK-DOWN at left hip (ready for cross-draw!)
        sheath = build_weapon_hanjian(rig, "Weapon_LuBlade_Hip")
        sheath.parent = None
        sheath.parent_type = "OBJECT"
        sheath.parent_bone = ""
        sheath.modifiers.clear()
        sheath.matrix_world = Matrix.Identity(4)
        sheath.matrix_parent_inverse = Matrix.Identity(4)
        m_scab = _get_mat("leather_dark", (0.18, 0.12, 0.09), roughness=0.62)
        for si, sl in enumerate(sheath.material_slots):
            if sl.material and "blade" in sl.material.name.lower():
                sheath.material_slots[si].material = m_scab
        hip_pos = Vector((lm["waist_rx"] + 0.045, lm["waist_cy"] - 0.04, lm["z_waist"] - 0.03))
        m_hip = Matrix.Translation(hip_pos) @ Matrix.Rotation(math.radians(-128.0), 4, "X") @ Matrix.Rotation(math.radians(18.0), 4, "Y") @ Matrix.Scale(0.68, 4)
        sheath.data.transform(m_hip)
        sheath.data.update()
        sheath.parent = rig
        sheath.parent_type = "OBJECT"
        sheath.matrix_parent_inverse = Matrix.Identity(4)
        sheath.matrix_world = Matrix.Identity(4)
        sheath.vertex_groups.clear()
        vg = sheath.vertex_groups.new(name="Hips")
        vg.add(list(range(len(sheath.data.vertices))), 1.0, "REPLACE")
        smod = sheath.modifiers.new("Armature", "ARMATURE")
        smod.object = rig
        objs.append(sheath)

    return objs


# ---------------------------------------------------------------------------
# 6. Exact Top-Down World-Space Animation Retargeter (19 Base + bow_draw)
# ---------------------------------------------------------------------------
OLD_TO_NEW = {
    "root": "root",
    "pelvis": "Hips",
    "spine": "Spine",
    "chest": "Chest",
    "neck": "Neck",
    "head": "Head",
    "clavicle_L": "LeftShoulder",
    "upper_arm_L": "LeftUpperArm",
    "lower_arm_L": "LeftLowerArm",
    "hand_L": "LeftHand",
    "clavicle_R": "RightShoulder",
    "upper_arm_R": "RightUpperArm",
    "lower_arm_R": "RightLowerArm",
    "hand_R": "RightHand",
    "thigh_L": "LeftUpperLeg",
    "shin_L": "LeftLowerLeg",
    "foot_L": "LeftFoot",
    "thigh_R": "RightUpperLeg",
    "shin_R": "RightLowerLeg",
    "foot_R": "RightFoot",
}


def bake_retargeted_animations(rig: bpy.types.Object, lm: dict) -> tuple[int, int]:
    """Transfer all 19 canonical clips from the arms-down RiverMarch_Rig onto our exact
    T/A-Pose Humanoid rig using an exact top-down world-space orientation identity,
    then append a crisp 12-frame `bow_draw` clip (frames 185..196)."""
    # Build temporary canonical arms-down rig to sample exact evaluated Delta rotations
    canon_rig = create_shared_rig("_TmpCanonRig")
    clips_meta, base_frames = bake_full_game_animations(canon_rig)

    # Precompute rest rotations & canonical rest-to-arms-down quaternions on new rig
    new_rest_q = {b.name: b.matrix_local.to_quaternion() for b in rig.data.bones}
    old_rest_q = {b.name: b.matrix_local.to_quaternion() for b in canon_rig.data.bones}

    arm_l_dir = (lm["wrist_L"] - lm["shoulder_L"]).normalized()
    arm_r_dir = (_mir(lm["wrist_L"]) - _mir(lm["shoulder_L"])).normalized()
    q_down_l = _compute_arm_to_canon_quat(arm_l_dir)
    q_down_r = _compute_arm_to_canon_quat(arm_r_dir)

    # Also align slightly splayed A-stance legs gently toward vertical when animating
    leg_l_dir = (lm["ankle_L"] - lm["hip_L"]).normalized()
    leg_r_dir = (_mir(lm["ankle_L"]) - _mir(lm["hip_L"])).normalized()
    q_leg_l = Quaternion((0.0, 1.0, 0.0), atan2(leg_l_dir.x, -leg_l_dir.z) * 0.55)
    q_leg_r = Quaternion((0.0, 1.0, 0.0), atan2(leg_r_dir.x, -leg_r_dir.z) * 0.55)

    q_rest_to_canon: dict[str, Quaternion] = {}
    for b in rig.data.bones:
        bn = b.name
        if bn in ("LeftUpperArm", "LeftLowerArm", "LeftHand"):
            q_rest_to_canon[bn] = q_down_l
        elif bn in ("RightUpperArm", "RightLowerArm", "RightHand"):
            q_rest_to_canon[bn] = q_down_r
        elif bn in ("LeftUpperLeg", "LeftLowerLeg"):
            q_rest_to_canon[bn] = q_leg_l
        elif bn in ("RightUpperLeg", "RightLowerLeg"):
            q_rest_to_canon[bn] = q_leg_r
        else:
            q_rest_to_canon[bn] = Quaternion((1.0, 0.0, 0.0, 0.0))

    # Topological order (parents before children)
    ordered_bones: list[str] = []
    def _visit(b):
        ordered_bones.append(b.name)
        for ch in b.children:
            _visit(ch)
    for b in rig.data.bones:
        if b.parent is None:
            _visit(b)

    rig.animation_data_create()
    action = bpy.data.actions.new("RiverMarch_GeneralV2_Clips")
    rig.animation_data.action = action
    scene = bpy.context.scene
    scene.render.fps = 24
    total_frames = base_frames + 12
    scene.frame_start = 1
    scene.frame_end = total_frames
    h_scale = lm["H"] / 1.85

    def apply_world_deltas(frame: int, delta_map: dict[str, Quaternion], hips_world_loc: Vector):
        w_target: dict[str, Quaternion] = {}
        for bn in ordered_bones:
            pb = rig.pose.bones[bn]
            r_rest = new_rest_q[bn]
            if bn in delta_map:
                w_tgt = delta_map[bn] @ q_rest_to_canon[bn] @ r_rest
                if pb.parent is not None:
                    pn = pb.parent.name
                    q_loc = (r_rest.inverted() @ new_rest_q[pn] @ w_target[pn].inverted()) @ w_tgt
                else:
                    q_loc = r_rest.inverted() @ w_tgt
                pb.rotation_quaternion = q_loc
                w_target[bn] = w_tgt
            else:
                # Secondary spring-bone chains & sockets stay at clean rest local rotation!
                pb.rotation_quaternion = Quaternion((1.0, 0.0, 0.0, 0.0))
                if pb.parent is not None:
                    pn = pb.parent.name
                    w_target[bn] = w_target[pn] @ (new_rest_q[pn].inverted() @ r_rest)
                else:
                    w_target[bn] = r_rest
            pb.keyframe_insert("rotation_quaternion", frame=frame)
            if bn == "Hips":
                rest_inv = pb.bone.matrix_local.to_3x3().inverted()
                pb.location = rest_inv @ (hips_world_loc * h_scale)
                pb.keyframe_insert("location", frame=frame)

    new_to_old = {v: k for k, v in OLD_TO_NEW.items()}
    for f in range(1, base_frames + 1):
        scene.frame_set(f)
        bpy.context.view_layer.update()
        deltas: dict[str, Quaternion] = {}
        for new_bn, old_bn in new_to_old.items():
            opb = canon_rig.pose.bones.get(old_bn)
            if opb is None:
                continue
            w_pose = opb.matrix.to_quaternion()
            deltas[new_bn] = w_pose @ old_rest_q[old_bn].inverted()
        op_pel = canon_rig.pose.bones["pelvis"]
        pel_loc = op_pel.bone.matrix_local.to_3x3() @ op_pel.location
        apply_world_deltas(f, deltas, pel_loc)

    # Append crisp 12-frame `bow_draw` clip (frames 185..196):
    # Turn torso sideways (+Z yaw), extend LeftUpperArm/LeftLowerArm straight forward (-Y) holding bow,
    # pull RightHand back to cheek drawing string, then crisp release!
    def _compose_chain_deltas(local_eulers: dict[str, tuple[float, float, float]]) -> dict[str, Quaternion]:
        out: dict[str, Quaternion] = {"root": Quaternion()}
        parent_map = {b.name: (b.parent.name if b.parent else None) for b in rig.data.bones}
        for bn in ordered_bones:
            if bn not in new_to_old:
                continue
            pn = parent_map[bn]
            p_d = out.get(pn, Quaternion())
            rx, ry, rz = local_eulers.get(bn, (0.0, 0.0, 0.0))
            out[bn] = p_d @ Euler((rx, ry, rz), "XYZ").to_quaternion()
        return out

    for i in range(12):
        t = i / 11.0
        draw = sin(min(1.0, t * 1.55) * pi * 0.5)
        rel = max(0.0, (t - 0.72) / 0.28)
        d = draw * (1.0 - rel * 0.65)
        # Exact world-space archery anchor pose (zero Euler ambiguity!):
        # Torso turns sideways (-56 deg around +Z puts left shoulder forward toward -Y, right shoulder back toward +Y).
        def _q_down(target_dir: tuple[float, float, float]) -> Quaternion:
            return Quaternion().slerp(Vector((0.0, 0.0, -1.0)).rotation_difference(Vector(target_dir).normalized()), d)

        eul = {
            "Hips": (0.03 * d, 0.0, -0.26 * d),
            "Spine": (0.02 * d, 0.0, -0.32 * d),
            "Chest": (0.02 * d, 0.0, -0.40 * d),
            "Head": (-0.02 * d, 0.0, 0.94 * d),
            "LeftUpperLeg": (-0.24 * d, -0.04 * d, 0.10 * d),
            "LeftLowerLeg": (0.26 * d, 0.0, 0.0),
            "RightUpperLeg": (0.20 * d, 0.04 * d, -0.10 * d),
            "RightLowerLeg": (0.12 * d, 0.0, 0.0),
        }
        bow_deltas = _compose_chain_deltas(eul)
        # Left bow arm reaches straight forward toward -Y; right draw elbow flares out-back (-X,+Y) and forearm aims into cheek!
        bow_deltas["LeftUpperArm"] = _q_down((0.08, -0.99, 0.08))
        bow_deltas["LeftLowerArm"] = _q_down((0.03, -0.99, 0.05))
        bow_deltas["LeftHand"] = _q_down((0.0, -1.0, 0.04))
        bow_deltas["RightUpperArm"] = _q_down((-0.62, 0.76, 0.16))
        bow_deltas["RightLowerArm"] = _q_down((0.55, -0.82, 0.08))
        bow_deltas["RightHand"] = _q_down((0.45, -0.88, 0.05))
        apply_world_deltas(base_frames + i + 1, bow_deltas, Vector((0.0, 0.0, -0.03 * d)))

    # Remove temporary canonical rig & return to rest pose
    bpy.data.objects.remove(canon_rig, do_unlink=True)
    scene.frame_set(1)
    for pb in rig.pose.bones:
        pb.location = (0, 0, 0)
        pb.rotation_quaternion = (1, 0, 0, 0)
    bpy.context.view_layer.update()
    print(f"  [Anim] Retargeted {len(clips_meta) + 1} clips ({total_frames} frames) onto {rig.name}")
    return len(clips_meta) + 1, total_frames


# ---------------------------------------------------------------------------
# 7. Process Single General & Export Clean FBX + Unity Textures
# ---------------------------------------------------------------------------
def build_general(name: str, skip_preview: bool = False) -> Path:
    cfg = CHAR_PROFILES[name]
    gwork = WORK_DIR / name
    glb_path = gwork / f"{name}_hy3d_tpose.glb"
    front_p = gwork / f"{name}_front.png"
    back_p = gwork / f"{name}_back.png"
    assert glb_path.exists() and front_p.exists() and back_p.exists(), f"Missing inputs in {gwork}"

    bpy.ops.wm.read_factory_settings(use_empty=True)
    print(f"\n=== Building Production Modular General: {name} ===")

    high = load_and_normalize_hy3d(glb_path, name, cfg["height"])
    pts_hi = np.array([v.co for v in high.data.vertices], dtype=np.float64)
    lm = measure_landmarks(pts_hi, cfg)

    body = retopo_and_unwrap(high, name, target_tris=10800, head_z_frac=cfg["z_neck"], target_h=cfg["height"])
    nrm_img, ao_img = bake_normal_ao_clean(high, body, name, res=1024)
    base_rgba, ms_rgba = project_front_back_textures(name, high, body, ao_img, front_p, back_p, res=2048)

    out_dir = OUT_GEN / name
    tex_dir = out_dir / "Textures"
    tex_dir.mkdir(parents=True, exist_ok=True)
    _save_png(tex_dir / f"{name}_BaseColor_2048.png", base_rgba, non_color=False)
    _save_png(tex_dir / f"{name}_MetallicSmoothness_1024.png", ms_rgba, non_color=True)
    _save_bpy_img(nrm_img, tex_dir / f"{name}_Normal_1024.png", non_color=True)
    _save_bpy_img(ao_img, tex_dir / f"{name}_AO_1024.png", non_color=True)

    # Remove high-poly now that baking is complete
    bpy.data.objects.remove(high, do_unlink=True)

    body_mat = _get_mat(f"{name}_PBR", (1, 1, 1), tex_dir / f"{name}_BaseColor_2048.png", tex_dir / f"{name}_Normal_1024.png", roughness=0.58)
    body.data.materials.clear()
    body.data.materials.append(body_mat)

    rig, core_deform, sec_deform = build_humanoid_rig(name, lm)
    skin_body_cleanly(body, rig, lm, core_deform, sec_deform)
    mod_objs = build_modular_attachments(name, rig, lm)
    n_clips, n_frames = bake_retargeted_animations(rig, lm)

    # Select ONLY rig + body + modular meshes for clean FBX export (matches SKILL.md: axis_forward=Z, axis_up=Y)
    bpy.ops.object.select_all(action="DESELECT")
    rig.select_set(True)
    all_meshes = [body] + mod_objs
    for o in all_meshes:
        o.select_set(True)
    bpy.context.view_layer.objects.active = rig

    fbx_path = out_dir / f"{name}.fbx"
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
    tot_tris = sum(len(o.data.polygons) for o in all_meshes)
    print(
        f"[Export] {fbx_path.name}: {fbx_path.stat().st_size / 1024:.1f} KB | "
        f"parts={[o.name for o in all_meshes]} | total_tris={tot_tris:,} | {n_clips} clips / {n_frames} frames"
    )
    return fbx_path


def main() -> None:
    p = argparse.ArgumentParser()
    p.add_argument("--only", choices=["HanShuo", "ShenHeng", "LuQingheng"], default=None)
    args = p.parse_args()

    bpy.ops.wm.read_factory_settings(use_empty=True)
    generate_shared_modular_textures()

    targets = [args.only] if args.only else ["HanShuo", "ShenHeng", "LuQingheng"]
    for name in targets:
        build_general(name)
    print("\n[Done] All V2 production modular generals exported cleanly!")


if __name__ == "__main__":
    main()
