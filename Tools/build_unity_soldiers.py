"""Build RiverMarch Soldiers 2.0 (Unity 6.7 / URP 17):
- Single 1024x1024 PBR Texture Atlas (4x4 tile layout, blending CC0 wood/dirt/cloth textures):
    * Soldier_Atlas_Albedo.png  (sRGB)
    * Soldier_Atlas_Normal.png  (Linear tangent-space normal)
    * Soldier_Atlas_MSAO.png    (Linear RGBA: R=Metallic, G=Smoothness, B=AO, A=Wear)
    * Soldier_Atlas_Mask.png    (Linear RGBA: R=TeamCloth, G=ArmorTint, B=FaceFlag, A=ShieldEmblem)
  Includes a 2x2 quadrant of 4 gritty realistic weathered Han/Wei faces in the bottom-left 512x512.
- Redesigned gritty Han-dynasty Soldier FBX (Soldier.fbx) with SINGLE material `Soldier_Atlas`:
    * 27-bone RiverMarch_Rig + 21-clip animation timeline (19 base + bow_draw + spear_thrust)
    * Soldier_Body_Heavy_LOD0 (~3.1K tris), LOD1 (~1.3K tris), LOD2 (~520 tris)
    * Soldier_Body_Light_LOD0 (~2.6K tris), LOD1 (~1.1K tris), LOD2 (~450 tris)
- Modular static headgear & gear FBXs (all sharing `Soldier_Atlas`, centered on socket bone):
    * Helmet_Doumou.fbx, Helmet_Plumed.fbx, Helmet_Headband.fbx
    * Weapon_Huanshoudao.fbx, Weapon_Shield.fbx, Weapon_Spear.fbx, Weapon_Bow.fbx
    * Gear_Quiver.fbx, Gear_BackFlag.fbx
- 4 merged single-mesh skinned LOD2/BAT archetypes inside `Soldier_BAT_Archetypes.fbx`
  (bound to the exact same RiverMarch_Rig in bind pose for zero-mismatch Unity BAT baking):
    * BAT_SwordShield, BAT_Spearman, BAT_Archer, BAT_Elite

Run via:
    e:\game\.asset-env\Scripts\python.exe -B E:\game-app\Tools\build_unity_soldiers.py
"""
from __future__ import annotations

import math
import sys
from pathlib import Path

import bpy
import numpy as np
from mathutils import Matrix, Vector

sys.path.insert(0, r"e:\game\asset_tool")
sys.path.insert(0, r"E:\game-app\Tools")
from build_game_heroes import bake_full_game_animations, world_euler_to_bone_quat
from cc0_human_lib import build_mh_soldier_head_mesh, box_blur_2d as _cc0_blur, load_image_topdown as _load_td
from rigged_generals import (
    SkinBuilder,
    build_sculpted_head,
    create_shared_rig,
    solve_weights,
)

UNITY_ROOT = Path(r"E:\game-app")
CC0_DIR = UNITY_ROOT / "Assets" / "Art" / "CC0"
OUT_DIR = UNITY_ROOT / "Assets" / "Art" / "Soldiers"
TEX_DIR = OUT_DIR / "Textures"
MOD_DIR = OUT_DIR / "Modular"

ATLAS_SIZE = 1024
TILE = 256
PAD_PX = 6

# 4x4 grid coordinates (col, row) where row=0 is bottom (v=0), row=3 is top (v=0.75)
TILES: dict[str, tuple[int, int]] = {
    "face": (0, 0),          # Base quadrant of 2x2 face grid: (0,0),(1,0),(0,1),(1,1)
    "brigandine": (2, 0),    # Boiled leather lamellar vest (archers)
    "scarf": (3, 0),         # Wrapped coarse linen headband / neck scarf / puttees
    "skin": (2, 1),          # Neutral weathered skin (nose/ears/hands)
    "plume": (3, 1),         # Team-colored fibrous plume / tassel / back flag
    "gold": (0, 2),          # Hammered brass / gold trim & buckle
    "blade": (1, 2),         # Forged steel blade
    "shield": (2, 2),        # Lacquered wood shield & shaft wood (team-tinted field)
    "leather_dark": (3, 2),  # Dark leather boots / straps / bowstring / hair
    "lamellar": (0, 3),      # Han zhajia overlapping iron lamellar plates
    "iron": (1, 3),          # Hammered plate / helmet / bracer / greave iron
    "cloth": (2, 3),         # Team-colored woven linen tunic / sleeves / pants
    "leather": (3, 3),       # Tanned brown belt & war-boot leather
}


# ---------------------------------------------------------------------------
# 1. Procedural + CC0-Blended 1024x1024 PBR Atlas Generation (NumPy only)
# ---------------------------------------------------------------------------

def _hash_noise(h: int, w: int, period_y: int, period_x: int, seed: int) -> np.ndarray:
    """Seamless tileable 2D value noise in [0, 1]."""
    rng = np.random.default_rng(seed)
    grid = rng.random((period_y, period_x), dtype=np.float32)
    yy = np.linspace(0.0, period_y, h, endpoint=False, dtype=np.float32)
    xx = np.linspace(0.0, period_x, w, endpoint=False, dtype=np.float32)
    iy0 = np.floor(yy).astype(np.int32) % period_y
    ix0 = np.floor(xx).astype(np.int32) % period_x
    iy1 = (iy0 + 1) % period_y
    ix1 = (ix0 + 1) % period_x
    ty = (yy - np.floor(yy))[:, None]
    tx = (xx - np.floor(xx))[None, :]
    ty = ty * ty * (3.0 - 2.0 * ty)
    tx = tx * tx * (3.0 - 2.0 * tx)
    v00 = grid[iy0[:, None], ix0[None, :]]
    v10 = grid[iy0[:, None], ix1[None, :]]
    v01 = grid[iy1[:, None], ix0[None, :]]
    v11 = grid[iy1[:, None], ix1[None, :]]
    return (v00 * (1 - tx) + v10 * tx) * (1 - ty) + (v01 * (1 - tx) + v11 * tx) * ty


def _fbm(size: int, base: int, octaves: int, seed: int) -> np.ndarray:
    out = np.zeros((size, size), dtype=np.float32)
    amp = 0.55
    norm = 0.0
    for k in range(octaves):
        p = base * (2 ** k)
        out += _hash_noise(size, size, p, p, seed + k * 31) * amp
        norm += amp
        amp *= 0.5
    return out / max(norm, 1e-5)


def _load_cc0_gray(slot: str, suffix: str = "diff", size: int = TILE) -> np.ndarray | None:
    for ext in ("jpg", "png"):
        p = CC0_DIR / slot / f"{slot}_{suffix}.{ext}"
        if p.exists():
            img = bpy.data.images.load(str(p), check_existing=False)
            iw, ih = img.size[0], img.size[1]
            if iw == 0 or ih == 0:
                continue
            px = np.empty(iw * ih * 4, dtype=np.float32)
            img.pixels.foreach_get(px)
            rgba = px.reshape((ih, iw, 4))
            gray = 0.299 * rgba[:, :, 0] + 0.587 * rgba[:, :, 1] + 0.114 * rgba[:, :, 2]
            bpy.data.images.remove(img)
            # Crop/stride resize cleanly to (size, size)
            yi = (np.linspace(0, ih - 1, size)).astype(np.int32)
            xi = (np.linspace(0, iw - 1, size)).astype(np.int32)
            g = gray[yi[:, None], xi[None, :]]
            lo, hi = np.percentile(g, [2, 98])
            return np.clip((g - lo) / max(hi - lo, 1e-4), 0.0, 1.0).astype(np.float32)
    return None


def _save_png(arr: np.ndarray, path: Path, is_srgb: bool, alpha: bool = True) -> None:
    h, w = arr.shape[0], arr.shape[1]
    if arr.shape[2] == 3:
        out = np.concatenate([arr, np.ones((h, w, 1), dtype=np.float32)], axis=-1)
    else:
        out = arr
    out = np.clip(out, 0.0, 1.0).astype(np.float32)
    img = bpy.data.images.new(path.stem, width=w, height=h, alpha=alpha)
    img.colorspace_settings.name = "sRGB" if is_srgb else "Non-Color"
    img.pixels.foreach_set(out.ravel())
    img.filepath_raw = str(path)
    img.file_format = "PNG"
    img.save()
    bpy.data.images.remove(img)


def _smoothstep(e0: float, e1: float, x: np.ndarray | float) -> np.ndarray:
    d = e1 - e0
    if abs(d) < 1e-6:
        return np.asarray(x >= e0, dtype=np.float32)
    t = np.clip((x - e0) / d, 0.0, 1.0)
    return (t * t * (3.0 - 2.0 * t)).astype(np.float32)


def _gauss2d(u: np.ndarray, v: np.ndarray, cu: float, cv: float, su: float, sv: float) -> np.ndarray:
    return np.exp(-0.5 * (((u - cu) / su) ** 2 + ((v - cv) / sv) ** 2)).astype(np.float32)


def _draw_face_tile(variant: int) -> tuple[np.ndarray, np.ndarray, np.ndarray]:
    """Generate a gritty realistic weathered Han/Wei soldier face (256x256).
    Returns (albedo RGB sRGB, height [0..1], ao [0..1]).
    uv_head places face center at u=0.50, v=0.0=neck bottom, v=1.0=crown.
    """
    u = np.linspace(0.0, 1.0, TILE, dtype=np.float32)[None, :]
    v = np.linspace(0.0, 1.0, TILE, dtype=np.float32)[:, None]
    grain = _fbm(TILE, 12, 4, 500 + variant * 73)
    pores = _hash_noise(TILE, TILE, 64, 64, 900 + variant * 41)

    # Skin base tones (weathered bronze-tan northern/central plains soldiers, readable under helmet visor)
    tones = [
        np.array([0.78, 0.59, 0.45], dtype=np.float32),
        np.array([0.72, 0.54, 0.40], dtype=np.float32),
        np.array([0.75, 0.56, 0.43], dtype=np.float32),
        np.array([0.69, 0.51, 0.38], dtype=np.float32),
    ]
    base = tones[variant].copy()
    alb = np.broadcast_to(base, (TILE, TILE, 3)).copy()
    alb *= (0.93 + 0.14 * grain)[:, :, None]
    alb *= (0.97 + 0.06 * pores)[:, :, None]

    # Subtle weathered redness on cheeks & nose bridge
    cheek_r = _gauss2d(u, v, 0.425, 0.43, 0.042, 0.040) + _gauss2d(u, v, 0.575, 0.43, 0.042, 0.040)
    nose_r = _gauss2d(u, v, 0.50, 0.44, 0.022, 0.055)
    alb[:, :, 0] += (cheek_r * 0.055 + nose_r * 0.04)
    alb[:, :, 1] -= cheek_r * 0.012
    alb[:, :, 2] -= cheek_r * 0.018

    height = np.full((TILE, TILE), 0.50, dtype=np.float32) + (grain - 0.5) * 0.05
    ao = np.ones((TILE, TILE), dtype=np.float32)

    # Subtle helmet brow shadow across upper forehead (v > 0.58)
    helm_sh = _smoothstep(0.57, 0.72, v)
    ao *= (1.0 - 0.28 * helm_sh)
    alb *= (1.0 - 0.22 * helm_sh)[:, :, None]

    # Hair on back/sides & crown so helmet gap never shows bald skin
    back_hair = np.clip(_smoothstep(0.68, 0.78, v) + _smoothstep(0.63, 0.71, u) * _smoothstep(0.32, 0.44, v) + _smoothstep(0.37, 0.29, u) * _smoothstep(0.32, 0.44, v), 0.0, 1.0)
    hair_col = np.array([0.10, 0.08, 0.07], dtype=np.float32) * (0.85 + 0.35 * grain[0, 0])
    if variant == 3:
        hair_col = np.array([0.19, 0.17, 0.16], dtype=np.float32)  # salt-and-pepper veteran
    alb = alb * (1.0 - back_hair[:, :, None]) + hair_col[None, None, :] * back_hair[:, :, None]

    # Cheekbone highlights & hollow/jaw contour
    height += cheek_r * 0.14
    jaw_sh = _smoothstep(0.30, 0.16, v)
    ao *= (1.0 - 0.38 * jaw_sh)
    alb *= (1.0 - 0.28 * jaw_sh)[:, :, None]

    # Deep-set eye sockets (brow ridge at v=0.548, eyes at v=0.505)
    for sx in (-1.0, 1.0):
        eu = 0.50 + sx * 0.062
        socket = _gauss2d(u, v, eu, 0.505, 0.036, 0.028)
        ao *= (1.0 - 0.44 * socket)
        alb *= (1.0 - 0.34 * socket)[:, :, None]
        height -= socket * 0.16

        # Brow ridge highlight & fierce angled dark eyebrow
        brow_v = 0.548 + sx * (u - eu) * 0.28 + (0.008 if variant == 2 else 0.0)
        brow_mask = np.exp(-0.5 * (((u - eu) / 0.036) ** 2 + ((v - brow_v) / (0.011 + 0.002 * (variant % 2))) ** 2))
        brow_mask = _smoothstep(0.28, 0.72, brow_mask * (0.75 + 0.5 * pores))
        alb = alb * (1.0 - brow_mask[:, :, None] * 0.88) + hair_col[None, None, :] * (brow_mask[:, :, None] * 0.88)
        height += brow_mask * 0.10

        # Sclera (muted realistic ivory-gray, never glowing cartoon white!)
        eye_h = 0.0115 if variant != 2 else 0.009  # scarred veteran squints slightly
        sclera = _smoothstep(0.50, 0.78, _gauss2d(u, v, eu, 0.504, 0.024, eye_h))
        sclera_col = np.array([0.76, 0.71, 0.66], dtype=np.float32)
        alb = alb * (1.0 - sclera[:, :, None]) + sclera_col[None, None, :] * sclera[:, :, None]

        # Dark brown/black iris + crisp tiny pupil + subtle specular glint
        iris = _smoothstep(0.45, 0.75, _gauss2d(u, v, eu, 0.504, 0.0105, 0.0105)) * sclera
        iris_col = np.array([0.10, 0.06, 0.04], dtype=np.float32)
        alb = alb * (1.0 - iris[:, :, None]) + iris_col[None, None, :] * iris[:, :, None]
        glint = _smoothstep(0.65, 0.90, _gauss2d(u, v, eu - 0.004, 0.508, 0.0032, 0.0032)) * sclera
        alb += glint[:, :, None] * 0.35

        # Upper eyelid crease shadow
        lid = _smoothstep(0.42, 0.75, _gauss2d(u, v, eu, 0.515, 0.026, 0.0055))
        alb *= (1.0 - 0.58 * lid)[:, :, None]

        # Nasolabial fold / battle-hardened crease
        fold_u = 0.50 + sx * (0.026 + (0.44 - np.clip(v, 0.31, 0.44)) * 0.22)
        fold = np.exp(-0.5 * (((u - fold_u) / 0.008) ** 2 + ((v - 0.375) / 0.048) ** 2))
        fold_str = 0.22 if variant in (1, 3) else 0.13
        ao *= (1.0 - fold_str * fold)
        height -= fold * 0.08

    # Nose bridge highlight + nostrils + under-nose shadow
    bridge = _gauss2d(u, v, 0.50, 0.46, 0.011, 0.045)
    height += bridge * 0.20
    alb *= (1.0 + 0.09 * bridge)[:, :, None]
    under_nose = _gauss2d(u, v, 0.50, 0.398, 0.022, 0.012)
    ao *= (1.0 - 0.42 * under_nose)
    alb *= (1.0 - 0.32 * under_nose)[:, :, None]
    for sx in (-1.0, 1.0):
        nostril = _smoothstep(0.5, 0.8, _gauss2d(u, v, 0.50 + sx * 0.011, 0.404, 0.006, 0.005))
        alb *= (1.0 - 0.55 * nostril)[:, :, None]

    # Stern mouth & lips
    upper_lip = _gauss2d(u, v, 0.50, 0.352, 0.028, 0.007)
    lower_lip = _gauss2d(u, v, 0.50, 0.338, 0.024, 0.008)
    mouth_line = _gauss2d(u, v, 0.50, 0.345, 0.030, 0.0032)
    lip_col = np.array([0.46, 0.26, 0.21], dtype=np.float32)
    alb = alb * (1.0 - upper_lip[:, :, None] * 0.55) + lip_col[None, None, :] * (upper_lip[:, :, None] * 0.55)
    alb = alb * (1.0 - lower_lip[:, :, None] * 0.42) + (lip_col * 1.12)[None, None, :] * (lower_lip[:, :, None] * 0.42)
    alb *= (1.0 - 0.65 * mouth_line)[:, :, None]
    height += lower_lip * 0.08 - mouth_line * 0.14

    # Distinct organic tapered facial hair / stubble / scar per variant (wispy strand noise, no boxy edges!)
    bristle = _hash_noise(TILE, TILE, 128, 96, 1200 + variant * 17)
    strands = _hash_noise(TILE, TILE, 28, 128, 1400 + variant * 23)
    hair_tex = 0.42 + 0.36 * bristle + 0.28 * strands
    du_abs = np.abs(u - 0.50)
    # Tapered oval jaw/chin contour following anatomical face curve
    # Keep mouth & immediate lower-lip skin clear so facial hair never reads as a solid black block over the mouth!
    mouth_clear = 1.0 - _gauss2d(u, v, 0.50, 0.346, 0.036, 0.017) * 0.96
    beard_col = np.clip(hair_col * 1.18 + np.array([0.04, 0.025, 0.015], dtype=np.float32), 0.0, 1.0)
    chin_tuft = _gauss2d(u, v, 0.50, 0.286, 0.020, 0.028)
    jaw_soft = _smoothstep(1.40, 0.58, ((du_abs / 0.076) ** 2 + ((v - 0.305) / 0.068) ** 2)) * _smoothstep(0.40, 0.315, v) * _smoothstep(0.21, 0.28, v)
    stache_arch = 0.370 - du_abs * 0.42
    stache = np.exp(-0.5 * ((du_abs / 0.036) ** 2 + ((v - stache_arch) / 0.0068) ** 2)) * mouth_clear

    if variant == 0:
        # Clean-shaven youthful / very light 5-o'clock jaw shadow
        m = np.clip(jaw_soft * 0.34 * hair_tex * mouth_clear, 0.0, 0.22)
        alb = alb * (1.0 - m[:, :, None]) + beard_col[None, None, :] * m[:, :, None]
    elif variant == 1:
        # Refined Han veteran: slender drooping mustache + narrow tapered chin tuft + subtle jaw stubble
        droop = _gauss2d(u, v, 0.464, 0.344, 0.0095, 0.022) + _gauss2d(u, v, 0.536, 0.344, 0.0095, 0.022)
        m = np.clip((stache * 0.92 + droop * 0.65 + chin_tuft * 0.72 + jaw_soft * 0.38) * hair_tex * mouth_clear, 0.0, 0.62)
        alb = alb * (1.0 - m[:, :, None]) + beard_col[None, None, :] * m[:, :, None]
        height += m * 0.06
    elif variant == 2:
        # Scarred veteran: thin swept mustache + tiny wispy chin tuft
        m = np.clip((stache * 0.88 + chin_tuft * 0.58) * hair_tex * mouth_clear, 0.0, 0.58)
        alb = alb * (1.0 - m[:, :, None]) + beard_col[None, None, :] * m[:, :, None]
        scar_d = np.abs((u - 0.435) * 0.82 - (v - 0.455) * 0.57)
        scar_len = _gauss2d(u, v, 0.435, 0.455, 0.048, 0.078)
        scar = _smoothstep(0.0080, 0.002, scar_d) * scar_len
        scar_col = np.array([0.82, 0.56, 0.52], dtype=np.float32)
        alb = alb * (1.0 - scar[:, :, None] * 0.62) + scar_col[None, None, :] * (scar[:, :, None] * 0.62)
        height -= scar * 0.16
    else:
        # Seasoned elder soldier: soft salt-and-pepper jaw stubble + tidy mustache (mouth stays clearly readable!)
        m = np.clip((jaw_soft * 0.62 + chin_tuft * 0.45 + stache * 0.72) * hair_tex * mouth_clear, 0.0, 0.46)
        speck = (bristle > 0.68).astype(np.float32)[:, :, None]
        g_col = beard_col[None, None, :] * (1.0 - speck) + np.array([0.58, 0.56, 0.54], dtype=np.float32)[None, None, :] * speck
        alb = alb * (1.0 - m[:, :, None]) + g_col * m[:, :, None]
        height += m * 0.10

    # Dirt smudges on cheek/brow
    dirt = _smoothstep(0.62, 0.85, grain) * 0.20 * _gauss2d(u, v, 0.54, 0.43, 0.10, 0.12)
    alb = alb * (1.0 - dirt[:, :, None]) + np.array([0.28, 0.22, 0.16])[None, None, :] * dirt[:, :, None]

    return np.clip(alb, 0.0, 1.0), np.clip(height, 0.0, 1.0), np.clip(ao, 0.35, 1.0)


def generate_soldier_atlas() -> None:
    """Create the 4 unified 1024x1024 PBR atlas PNGs (Albedo, Normal, MSAO, Mask)."""
    TEX_DIR.mkdir(parents=True, exist_ok=True)
    albedo = np.zeros((ATLAS_SIZE, ATLAS_SIZE, 3), dtype=np.float32)
    height = np.full((ATLAS_SIZE, ATLAS_SIZE), 0.5, dtype=np.float32)
    msao = np.zeros((ATLAS_SIZE, ATLAS_SIZE, 4), dtype=np.float32)  # R=M, G=S, B=AO, A=Wear
    mask = np.zeros((ATLAS_SIZE, ATLAS_SIZE, 4), dtype=np.float32)  # R=Team, G=Armor, B=Face, A=Emblem

    wood_cc0 = _load_cc0_gray("timber_wood", "diff", TILE)
    dirt_cc0 = _load_cc0_gray("dirt_road", "diff", TILE)
    rock_cc0 = _load_cc0_gray("cliff_rock", "diff", TILE)
    steel_cc0 = _load_cc0_gray("forged_steel", "diff", TILE)
    leather_cc0 = _load_cc0_gray("worn_leather", "diff", TILE)
    linen_cc0 = _load_cc0_gray("woven_linen", "diff", TILE)
    if wood_cc0 is None:
        wood_cc0 = _fbm(TILE, 8, 4, 101)
    if dirt_cc0 is None:
        dirt_cc0 = _fbm(TILE, 10, 4, 202)
    if rock_cc0 is None:
        rock_cc0 = _fbm(TILE, 8, 4, 303)
    if steel_cc0 is None:
        steel_cc0 = rock_cc0
    if leather_cc0 is None:
        leather_cc0 = _fbm(TILE, 14, 4, 555)
    if linen_cc0 is None:
        linen_cc0 = _fbm(TILE, 12, 4, 444)

    u = np.linspace(0.0, 1.0, TILE, dtype=np.float32)[None, :]
    v = np.linspace(0.0, 1.0, TILE, dtype=np.float32)[:, None]

    def put(col: int, row: int, alb, h, metal, smooth, ao, m_team=0.0, m_armor=0.0, m_face=0.0, m_emb=0.0):
        y0, y1 = row * TILE, (row + 1) * TILE
        x0, x1 = col * TILE, (col + 1) * TILE
        albedo[y0:y1, x0:x1] = np.clip(alb, 0.0, 1.0)
        height[y0:y1, x0:x1] = np.clip(h, 0.0, 1.0)
        msao[y0:y1, x0:x1, 0] = np.clip(metal, 0.0, 1.0)
        msao[y0:y1, x0:x1, 1] = np.clip(smooth, 0.0, 1.0)
        msao[y0:y1, x0:x1, 2] = np.clip(ao, 0.0, 1.0)
        msao[y0:y1, x0:x1, 3] = 1.0
        mask[y0:y1, x0:x1, 0] = m_team
        mask[y0:y1, x0:x1, 1] = m_armor
        mask[y0:y1, x0:x1, 2] = m_face
        mask[y0:y1, x0:x1, 3] = m_emb

    # (0,3) Lamellar Armor (汉代札甲): 8 horizontal rows x 14 overlapping iron plates with lacing cords & edge wear
    rows_n, cols_n = 8.0, 14.0
    rv = (v * rows_n) % 1.0
    r_idx = np.floor(v * rows_n)
    cu = ((u * cols_n) + (r_idx % 2) * 0.5) % 1.0
    plate_h = 0.44 + 0.40 * (1.0 - rv) - 0.14 * np.abs(cu - 0.5) * 2.0
    seam_v = _smoothstep(0.0, 0.09, rv) * _smoothstep(1.0, 0.88, rv)
    seam_u = _smoothstep(0.0, 0.08, cu) * _smoothstep(1.0, 0.90, cu)
    plate_mask = seam_v * seam_u
    cord = _smoothstep(0.09, 0.025, np.abs(rv - 0.80)) * _smoothstep(0.24, 0.10, np.abs(cu - 0.5))
    rivet = _smoothstep(0.11, 0.04, np.sqrt((cu - 0.5) ** 2 + (rv - 0.28) ** 2))
    edge_wear = _smoothstep(0.22, 0.06, rv) * seam_u * (0.65 + 0.5 * rock_cc0)
    lam_h = plate_h * plate_mask + cord * 0.25 + rivet * 0.22 + (rock_cc0 - 0.5) * 0.08
    lam_ao = 0.42 + 0.58 * plate_mask
    rust = _smoothstep(0.68, 0.88, dirt_cc0) * (1.0 - edge_wear) * 0.35
    lam_alb = np.stack([
        0.66 + 0.14 * rock_cc0 + 0.28 * edge_wear + 0.08 * rust,
        0.68 + 0.14 * rock_cc0 + 0.28 * edge_wear - 0.06 * rust,
        0.72 + 0.14 * rock_cc0 + 0.28 * edge_wear - 0.14 * rust,
    ], axis=-1)
    # Dark crimson-brown leather lacing cords
    cord_col = np.array([0.36, 0.12, 0.08], dtype=np.float32)
    lam_alb = lam_alb * (1.0 - cord[:, :, None]) + cord_col[None, None, :] * cord[:, :, None]
    lam_alb = lam_alb * (0.46 + 0.54 * lam_ao[:, :, None])
    lam_m = np.clip((0.58 - rust * 0.5) * (1.0 - cord), 0.0, 0.72)
    lam_s = np.clip((0.50 + 0.28 * edge_wear - rust * 0.25) * (1.0 - cord) + cord * 0.22, 0.16, 0.84)
    put(0, 3, lam_alb, lam_h, lam_m, lam_s, lam_ao, m_armor=1.0 - cord)

    # (1,3) Hammered Iron Plate (头盔/护腕/护胫): rivets along borders + vertical flutes + forged scratches
    flute = 0.5 + 0.5 * np.cos(u * math.tau * 8.0)
    scratch = _hash_noise(TILE, TILE, 6, 96, 333)
    border_r = _smoothstep(0.11, 0.05, np.abs(v - 0.10)) + _smoothstep(0.11, 0.05, np.abs(v - 0.90))
    riv_row = _smoothstep(0.032, 0.012, np.sqrt((((u * 8.0) % 1.0) - 0.5) ** 2 * 0.06 + (v - 0.10) ** 2))
    ir_h = 0.52 + 0.10 * flute + 0.08 * border_r + 0.24 * riv_row + (steel_cc0 - 0.5) * 0.14 + (scratch - 0.5) * 0.05
    ir_wear = np.clip(border_r * 0.4 + _smoothstep(0.76, 0.92, scratch) * 0.55, 0.0, 1.0)
    ir_alb = np.broadcast_to(np.array([0.72, 0.75, 0.80]), (TILE, TILE, 3)).copy()
    ir_alb *= (0.82 + 0.28 * steel_cc0 + 0.16 * ir_wear)[:, :, None]
    ir_ao = np.clip(0.84 + 0.16 * flute - 0.22 * _smoothstep(0.15, 0.11, np.abs(v - 0.10)) * (1.0 - border_r), 0.5, 1.0)
    put(1, 3, ir_alb, ir_h, 0.62, 0.54 + 0.22 * ir_wear, ir_ao, m_armor=1.0)

    # (2,3) Team Woven Linen Cloth (neutral grayscale modulated by _TeamColor)
    weave_u = 0.5 + 0.5 * np.sin(u * math.tau * 48.0)
    weave_v = 0.5 + 0.5 * np.sin(v * math.tau * 48.0)
    weave = 0.5 * (weave_u + weave_v)
    folds = _fbm(TILE, 5, 4, 444)
    hem = _smoothstep(0.08, 0.02, v)
    cl_h = 0.48 + 0.16 * (folds - 0.5) + 0.12 * (linen_cc0 - 0.5) + 0.05 * (weave - 0.5) + 0.10 * hem
    cl_val = 0.80 + 0.20 * (folds - 0.5) + 0.14 * (linen_cc0 - 0.5) - 0.12 * hem * (1.0 - weave)
    cl_alb = np.stack([cl_val, cl_val, cl_val], axis=-1)
    cl_ao = 0.72 + 0.28 * folds
    put(2, 3, cl_alb, cl_h, 0.0, 0.14, cl_ao, m_team=1.0)

    # (3,3) Tanned Leather & Straps (belt / boots) — blended with Poly Haven CC0 worn_leather
    lg = 0.45 * _fbm(TILE, 14, 4, 555) + 0.55 * leather_cc0
    stitch = (_smoothstep(0.02, 0.006, np.abs(v - 0.12)) + _smoothstep(0.02, 0.006, np.abs(v - 0.88))) * ((np.sin(u * math.tau * 22.0) > 0.1).astype(np.float32))
    le_h = 0.48 + 0.14 * (lg - 0.5) + 0.22 * stitch
    le_alb = np.stack([0.34 + 0.14 * lg, 0.20 + 0.09 * lg, 0.12 + 0.06 * lg], axis=-1)
    le_alb += stitch[:, :, None] * np.array([0.32, 0.26, 0.16])
    put(3, 3, le_alb, le_h, 0.04, 0.28 + 0.12 * lg, 0.78 + 0.22 * lg)

    # (0,2) Hammered Brass / Gold Trim
    scroll = 0.5 + 0.5 * np.sin(u * math.tau * 10.0 + np.sin(v * math.tau * 4.0) * 1.4)
    gd_h = 0.52 + 0.12 * scroll + (rock_cc0 - 0.5) * 0.08
    gd_alb = np.stack([0.84 + 0.10 * scroll, 0.64 + 0.10 * scroll, 0.26 + 0.06 * scroll], axis=-1) * (0.86 + 0.22 * rock_cc0)[:, :, None]
    put(0, 2, gd_alb, gd_h, 0.88, 0.66 + 0.12 * scroll, 0.78 + 0.22 * scroll, m_armor=0.2)

    # (1,2) Forged Steel Blade
    grind = _hash_noise(TILE, TILE, 8, 96, 666)
    fuller = _smoothstep(0.14, 0.05, np.abs(u - 0.5))
    bl_h = 0.56 - 0.22 * fuller + (grind - 0.5) * 0.06
    bl_val = 0.84 - 0.18 * fuller + (grind - 0.5) * 0.10
    put(1, 2, np.stack([bl_val * 0.96, bl_val * 0.98, bl_val * 1.02], axis=-1), bl_h, 0.94, 0.82 - 0.12 * fuller, 0.86 - 0.18 * fuller)

    # (2,2) Lacquered Shield & Shaft Wood (team-tinted field + iron-studded gold border + scratched medallion)
    edge_d = np.minimum(np.minimum(u, 1.0 - u), np.minimum(v, 1.0 - v))
    rim_m = _smoothstep(0.10, 0.06, edge_d)
    gold_line = _smoothstep(0.025, 0.008, np.abs(edge_d - 0.115))
    rad = np.sqrt((u - 0.5) ** 2 + (v - 0.5) ** 2)
    med_ring = _smoothstep(0.026, 0.008, np.abs(rad - 0.22))
    gouge = _smoothstep(0.012, 0.003, np.abs((u - 0.38) * 0.7 + (v - 0.62) * 0.7)) * _gauss2d(u, v, 0.38, 0.62, 0.18, 0.18)
    sh_h = 0.46 + 0.16 * wood_cc0 + 0.24 * rim_m + 0.14 * med_ring - 0.22 * gouge
    field_alb = np.stack([0.62 + 0.22 * wood_cc0, 0.60 + 0.20 * wood_cc0, 0.56 + 0.18 * wood_cc0], axis=-1)
    rim_alb = np.array([0.36, 0.38, 0.42], dtype=np.float32)[None, None, :] * (0.85 + 0.25 * rock_cc0)[:, :, None]
    trim_alb = np.array([0.82, 0.64, 0.28], dtype=np.float32)[None, None, :]
    sh_alb = field_alb * (1.0 - rim_m[:, :, None]) + rim_alb * rim_m[:, :, None]
    orn = np.clip(gold_line + med_ring, 0.0, 1.0)
    sh_alb = sh_alb * (1.0 - orn[:, :, None]) + trim_alb * orn[:, :, None]
    sh_alb = sh_alb * (1.0 - gouge[:, :, None] * 0.5) + np.array([0.52, 0.40, 0.26])[None, None, :] * (gouge[:, :, None] * 0.5)
    sh_team = np.clip((1.0 - rim_m) * (1.0 - orn) * (1.0 - gouge) * 0.85, 0.0, 1.0)
    sh_m = np.clip(0.06 + 0.78 * rim_m + 0.78 * orn, 0.0, 0.9)
    sh_s = np.clip(0.30 + 0.25 * rim_m + 0.35 * orn, 0.15, 0.72)
    put(2, 2, sh_alb, sh_h, sh_m, sh_s, 0.76 + 0.24 * wood_cc0 - 0.25 * gouge, m_team=sh_team, m_emb=orn)

    # (3,2) Dark Leather / Hair / Straps
    dl = _fbm(TILE, 16, 4, 777)
    put(3, 2, np.stack([0.16 + 0.08 * dl, 0.12 + 0.06 * dl, 0.10 + 0.05 * dl], axis=-1), 0.46 + 0.14 * (dl - 0.5), 0.04, 0.24, 0.72 + 0.28 * dl)

    # (3,1) Team Plume / Tassel / Back Flag (fibrous vertical streaks + gold border)
    fiber = _hash_noise(TILE, TILE, 8, 96, 888)
    pl_border = _smoothstep(0.08, 0.03, np.minimum(u, 1.0 - u))
    pl_val = 0.82 + 0.22 * (fiber - 0.5)
    pl_alb = np.stack([pl_val, pl_val, pl_val], axis=-1) * (1.0 - pl_border[:, :, None] * 0.7) + np.array([0.86, 0.68, 0.28])[None, None, :] * (pl_border[:, :, None] * 0.7)
    put(3, 1, pl_alb, 0.48 + 0.18 * (fiber - 0.5), pl_border * 0.65, 0.20 + pl_border * 0.35, 0.78 + 0.22 * fiber, m_team=1.0 - pl_border)

    # (2,1) Neutral weathered skin (hands) — tone-matched to realistic soldier face sheet
    sk = _fbm(TILE, 10, 4, 999)
    sk_alb = np.broadcast_to(np.array([0.76, 0.56, 0.43]), (TILE, TILE, 3)).copy() * (0.94 + 0.12 * sk)[:, :, None]
    put(2, 1, sk_alb, 0.50 + 0.04 * (sk - 0.5), 0.0, 0.26, 0.90 + 0.10 * sk)

    # (2,0) Boiled-Leather Brigandine (archers' light armor)
    br_h = 0.45 + 0.28 * (1.0 - rv) * plate_mask + (lg - 0.5) * 0.08 + rivet * 0.22
    br_alb = np.stack([0.38 + 0.12 * lg, 0.25 + 0.09 * lg, 0.16 + 0.06 * lg], axis=-1) * (0.55 + 0.45 * plate_mask[:, :, None])
    br_alb += rivet[:, :, None] * np.array([0.42, 0.34, 0.16])
    put(2, 0, br_alb, br_h, 0.08 + rivet * 0.7, 0.26 + rivet * 0.35, 0.50 + 0.50 * plate_mask, m_armor=0.35)

    # (3,0) Wrapped coarse linen scarf / headband / puttees
    wrap_v = (v * 8.0) % 1.0
    wrap_s = _smoothstep(0.0, 0.14, wrap_v) * _smoothstep(1.0, 0.84, wrap_v)
    wf = _fbm(TILE, 12, 3, 1010)
    sc_val = 0.58 + 0.22 * wrap_s + 0.12 * (wf - 0.5)
    put(3, 0, np.stack([sc_val * 1.02, sc_val * 0.98, sc_val * 0.92], axis=-1), 0.40 + 0.32 * wrap_s, 0.0, 0.12, 0.56 + 0.44 * wrap_s, m_team=0.65)

    # Bottom-left 512x512: 4 realistic weathered East Asian soldier faces in 2x2 grid
    # (sourced from E:\game-app\Tools\CC0_Human\soldier_faces_2x2.jpg, cleanly 2x2 downsampled per 512->256 tile!)
    face_sheet_path = UNITY_ROOT / "Tools" / "CC0_Human" / "soldier_faces_2x2.jpg"
    face_quads: list[np.ndarray] = []
    if face_sheet_path.exists():
        fs_td = _load_td(face_sheet_path, as_linear=False)[:, :, :3]
        # Top-left, Top-right, Bottom-left, Bottom-right (in top-down coordinates)
        h2, w2 = fs_td.shape[0] // 2, fs_td.shape[1] // 2
        for (ry0, ry1, rx0, rx1) in [(0, h2, 0, w2), (0, h2, w2, w2 * 2), (h2, h2 * 2, 0, w2), (h2, h2 * 2, w2, w2 * 2)]:
            q = fs_td[ry0:ry1, rx0:rx1]
            # Clean 2x box downsample if 512->256, else bilinear stride
            if q.shape[0] == TILE * 2 and q.shape[1] == TILE * 2:
                q256 = q.reshape(TILE, 2, TILE, 2, 3).mean(axis=(1, 3))
            else:
                yi = np.linspace(0, q.shape[0] - 1, TILE).astype(np.int32)
                xi = np.linspace(0, q.shape[1] - 1, TILE).astype(np.int32)
                q256 = q[yi[:, None], xi[None, :]]
            # Flip to bottom-up to match SkinBuilder / _save_png convention (y=0 bottom/chin, y=255 top/crown)
            face_quads.append(np.clip(q256[::-1] * 1.04, 0.0, 1.0).astype(np.float32))
        print(f"[Atlas] Loaded 4 realistic soldier face quadrants from {face_sheet_path.name}")

    for idx, (fc, fr) in enumerate([(0, 1), (1, 1), (0, 0), (1, 0)]):
        if len(face_quads) == 4:
            f_alb = face_quads[idx]
            fl = 0.299 * f_alb[:, :, 0] + 0.587 * f_alb[:, :, 1] + 0.114 * f_alb[:, :, 2]
            f_hp = (fl - _cc0_blur(fl, 2)) * 0.65 + (_cc0_blur(fl, 1) - _cc0_blur(fl, 6)) * 0.35
            f_h = np.clip(0.50 + f_hp * 0.42, 0.0, 1.0)
            f_ao = np.clip(0.84 + 0.16 * _cc0_blur(fl, 3), 0.55, 1.0)
        else:
            f_alb, f_h, f_ao = _draw_face_tile(idx)
        put(fc, fr, f_alb, f_h, 0.0, 0.30, f_ao, m_face=1.0)

    # Compute crisp tangent-space normal map from heightfield (gentler strength on the 2x2 face quadrant!)
    normal = np.zeros((ATLAS_SIZE, ATLAS_SIZE, 3), dtype=np.float32)
    for tr in range(4):
        for tc in range(4):
            y0, y1 = tr * TILE, (tr + 1) * TILE
            x0, x1 = tc * TILE, (tc + 1) * TILE
            is_face_tile = (tr < 2 and tc < 2)
            strength = 1.45 if is_face_tile else 4.2
            hp = np.pad(height[y0:y1, x0:x1], 1, mode="edge")
            dx = (hp[1:-1, 2:] - hp[1:-1, :-2]) * strength
            dy = (hp[2:, 1:-1] - hp[:-2, 1:-1]) * strength
            nx, ny, nz = -dx, -dy, np.ones_like(dx)
            inv = 1.0 / np.sqrt(nx * nx + ny * ny + nz * nz)
            normal[y0:y1, x0:x1, 0] = nx * inv * 0.5 + 0.5
            normal[y0:y1, x0:x1, 1] = ny * inv * 0.5 + 0.5
            normal[y0:y1, x0:x1, 2] = nz * inv * 0.5 + 0.5

    _save_png(albedo, TEX_DIR / "Soldier_Atlas_Albedo.png", is_srgb=True, alpha=False)
    _save_png(normal, TEX_DIR / "Soldier_Atlas_Normal.png", is_srgb=False, alpha=False)
    _save_png(msao, TEX_DIR / "Soldier_Atlas_MSAO.png", is_srgb=False, alpha=True)
    _save_png(mask, TEX_DIR / "Soldier_Atlas_Mask.png", is_srgb=False, alpha=True)
    print(f"[Atlas] Saved 4 x {ATLAS_SIZE}x{ATLAS_SIZE} PBR textures to {TEX_DIR}")


# ---------------------------------------------------------------------------
# 2. Helper: Single-Material Atlas UV Remapper for SkinBuilder
# ---------------------------------------------------------------------------

def _get_atlas_mat() -> bpy.types.Material:
    m = bpy.data.materials.get("Soldier_Atlas")
    if m is None:
        m = bpy.data.materials.new("Soldier_Atlas")
    return m


def build_atlased_object(sb: SkinBuilder, rig: bpy.types.Object | None) -> bpy.types.Object:
    """Remap every polygon's UVs from [0,1] into its assigned 4x4 atlas tile (with padding)
    and collapse all material slots into ONE single `Soldier_Atlas` material.
    For non-head geometry where SkinBuilder emits constant dummy (0.5, 0.5) UVs,
    automatically generates clean triplanar box-projected UVs with material-appropriate
    metric density so lamellar plates, hammered iron, linen weave, and stitched leather render crisply!
    """
    tile_span = 0.25
    pad = PAD_PX / ATLAS_SIZE
    inner = tile_span - 2.0 * pad

    uv_scales: dict[str, float] = {
        "lamellar": 2.35,
        "brigandine": 2.45,
        "iron": 2.60,
        "cloth": 3.10,
        "scarf": 3.40,
        "leather": 3.20,
        "leather_dark": 3.00,
        "gold": 4.20,
        "blade": 2.20,
        "plume": 1.65,
        "skin": 2.50,
        "shield": 1.80,
    }

    remapped_uvs: list[tuple[float, float]] = list(sb.uvs)
    loop_cursor = 0
    for face, mname in zip(sb.faces, sb.face_mats):
        col, row = TILES.get(mname, (2, 3))
        u0 = col * tile_span + pad
        v0 = row * tile_span + pad
        nf = len(face)

        # Detect whether SkinBuilder left dummy constant (0.5, 0.5) UVs on this polygon
        poly_uvs = [remapped_uvs[loop_cursor + k] for k in range(nf)] if loop_cursor + nf <= len(remapped_uvs) else [(0.5, 0.5)] * nf
        us = [p[0] for p in poly_uvs]
        vs = [p[1] for p in poly_uvs]
        is_dummy = (mname != "face") and (max(us) - min(us) < 1e-4) and (max(vs) - min(vs) < 1e-4)

        if is_dummy and nf >= 3:
            pts = [Vector(sb.verts[vi]) for vi in face]
            nrm = (pts[1] - pts[0]).cross(pts[2] - pts[0])
            ax, ay, az = abs(nrm.x), abs(nrm.y), abs(nrm.z)
            sc = uv_scales.get(mname, 2.5)
            raw_u: list[float] = []
            raw_v: list[float] = []
            for p in pts:
                if ay >= ax and ay >= az:
                    raw_u.append(p.x * sc)
                    raw_v.append(p.z * sc)
                elif ax >= az:
                    raw_u.append(p.y * sc)
                    raw_v.append(p.z * sc)
                else:
                    raw_u.append(p.x * sc)
                    raw_v.append(p.y * sc)
            # Shift per-face into [0, 1] using min corner so triangles never fold across tile seams
            bu = math.floor(min(raw_u))
            bv = math.floor(min(raw_v))
            for k in range(nf):
                cu = max(0.0, min(1.0, raw_u[k] - bu))
                cv = max(0.0, min(1.0, raw_v[k] - bv))
                remapped_uvs[loop_cursor + k] = (u0 + cu * inner, v0 + cv * inner)
        else:
            for k in range(nf):
                cu = max(0.0, min(1.0, poly_uvs[k][0]))
                cv = max(0.0, min(1.0, poly_uvs[k][1]))
                if loop_cursor + k < len(remapped_uvs):
                    remapped_uvs[loop_cursor + k] = (u0 + cu * inner, v0 + cv * inner)
        loop_cursor += nf

    mesh = bpy.data.meshes.new(sb.name)
    mesh.from_pydata(sb.verts, [], sb.faces)
    mesh.materials.append(_get_atlas_mat())
    for poly, sm in zip(mesh.polygons, sb.face_smooth):
        poly.material_index = 0
        poly.use_smooth = sm

    uv_layer = mesh.uv_layers.new(name="UVMap")
    for i, uv in enumerate(remapped_uvs[: len(uv_layer.data)]):
        uv_layer.data[i].uv = uv
    mesh.update()

    obj = bpy.data.objects.new(sb.name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    if rig is not None:
        obj.parent = rig
        by_bone: dict[str, list[tuple[int, float]]] = {}
        for v_idx, wdict in enumerate(sb.vert_weights):
            for bname, wval in wdict.items():
                if wval > 1e-4:
                    by_bone.setdefault(bname, []).append((v_idx, wval))
        for bname, entries in by_bone.items():
            vg = obj.vertex_groups.new(name=bname)
            for v_idx, wval in entries:
                vg.add([v_idx], wval, "REPLACE")
        mod = obj.modifiers.new("SharedRig", "ARMATURE")
        mod.object = rig
    return obj


def _set_single_bone(sb: SkinBuilder, start_v: int, bone_name: str) -> None:
    for i in range(start_v, len(sb.verts)):
        sb.vert_weights[i] = {bone_name: 1.0}


def _add_limbs_detailed(sb: SkinBuilder, heavy: bool) -> None:
    """Anatomical sculpted Han-dynasty limbs with puffed sleeves, ridged vambraces,
    baggy trousers, wrapped puttees, iron shin greaves, and heavy cuffed war boots.
    Matches RiverMarch_Rig coordinates (+X left, -X right, -Y forward, +Z up).
    """
    bracer_mat = "iron" if heavy else "leather"
    greave_mat = "iron" if heavy else "scarf"

    for sx in (-1.0, 1.0):
        # Arms
        arm_rings = [
            (sx * 0.195, 0.005, 1.385, 0.072, 0.072),
            (sx * 0.228, 0.010, 1.245, 0.068, 0.068),
            (sx * 0.252, 0.014, 1.135, 0.062, 0.062),  # elbow puff
            (sx * 0.260, 0.006, 1.080, 0.049, 0.049),  # gathered cuff
        ]
        sb.loft("cloth", arm_rings, "arm_L" if sx > 0 else "arm_R", n=12, smooth=True, cap_bottom=True, cap_top=True)
        # Ridged bracer / vambrace
        br_rings = [
            (sx * 0.259, 0.007, 1.095, 0.056, 0.055),
            (sx * 0.268, -0.004, 0.985, 0.052, 0.050),
            (sx * 0.277, -0.014, 0.880, 0.044, 0.042),
        ]
        sb.loft(bracer_mat, br_rings, "arm_L" if sx > 0 else "arm_R", n=12, shape="hex", smooth=False, cap_bottom=True, cap_top=True)
        # Brass/leather wrist cuff rim
        sb.loft("gold" if heavy else "leather_dark", [
            (sx * 0.276, -0.013, 0.875, 0.048, 0.046),
            (sx * 0.279, -0.015, 0.896, 0.049, 0.047),
        ], "arm_L" if sx > 0 else "arm_R", n=10, smooth=False)
        # Sculpted anatomical gripped hand (beveled palm + curled 4-finger knuckle ridge + opposing thumb)
        arm_reg = "arm_L" if sx > 0 else "arm_R"
        hand_bone = "hand_L" if sx > 0 else "hand_R"
        hx, hy, hz = sx * 0.283, -0.019, 0.858
        hv0 = len(sb.verts)
        # Palm block (wrist -> knuckles)
        sb.loft("skin", [
            (hx, hy, hz + 0.012, 0.024, 0.032),
            (hx + sx * 0.004, hy - 0.004, hz - 0.022, 0.027, 0.038),
            (hx + sx * 0.005, hy - 0.007, hz - 0.048, 0.025, 0.036),
        ], arm_reg, n=8, shape="box", smooth=True, cap_bottom=True, cap_top=True)
        # Curled 4-finger segments (slight individual knuckle step-down for crisp silhouette!)
        for fi, (fy_off, f_len, f_r) in enumerate([(-0.024, 0.040, 0.0095), (-0.008, 0.044, 0.010), (0.008, 0.041, 0.0095), (0.022, 0.034, 0.0082)]):
            sb.loft("skin", [
                (hx + sx * 0.006, hy - 0.006 + fy_off, hz - 0.044, f_r, f_r * 1.05),
                (hx - sx * 0.008, hy - 0.008 + fy_off, hz - 0.044 - f_len * 0.58, f_r * 0.92, f_r * 0.96),
                (hx - sx * 0.022, hy - 0.006 + fy_off, hz - 0.044 - f_len * 0.42, f_r * 0.78, f_r * 0.82),
            ], arm_reg, n=6, smooth=True, cap_bottom=True, cap_top=True)
        # Opposing curved thumb wrapping across front-inner side of grip
        sb.loft("skin", [
            (hx - sx * 0.004, hy - 0.028, hz - 0.008, 0.013, 0.013),
            (hx - sx * 0.018, hy - 0.038, hz - 0.030, 0.0115, 0.0115),
            (hx - sx * 0.024, hy - 0.026, hz - 0.048, 0.0095, 0.0095),
        ], arm_reg, n=6, smooth=True, cap_bottom=True, cap_top=True)
        _set_single_bone(sb, hv0, hand_bone)

        # Legs: baggy trouser thigh
        leg_reg = "leg_L" if sx > 0 else "leg_R"
        sb.loft("leather_dark", [
            (sx * 0.112, 0.0, 0.90, 0.098, 0.102),
            (sx * 0.118, 0.0, 0.70, 0.092, 0.096),
            (sx * 0.123, -0.006, 0.51, 0.078, 0.082),  # knee
            (sx * 0.125, -0.002, 0.44, 0.064, 0.068),
        ], leg_reg, n=12, smooth=True, cap_bottom=True, cap_top=True)
        # Iron knee cop (heavy) or leather pad (light)
        sb.sphere("iron" if heavy else "leather", sx * 0.124, -0.068, 0.505, 0.044, 0.026, 0.048, leg_reg, n=8, rings=4)
        # Wrapped puttees / shin greave
        sb.loft(greave_mat, [
            (sx * 0.125, 0.0, 0.455, 0.069, 0.073),
            (sx * 0.125, 0.010, 0.305, 0.066, 0.070),
            (sx * 0.125, 0.016, 0.165, 0.053, 0.056),
        ], leg_reg, n=12, shape="hex" if heavy else "circle", smooth=False, cap_bottom=True, cap_top=True)
        # Boot cuff & ankle
        sb.loft("leather", [
            (sx * 0.125, 0.015, 0.195, 0.060, 0.064),
            (sx * 0.125, 0.018, 0.105, 0.056, 0.060),
            (sx * 0.125, 0.012, 0.045, 0.058, 0.072),
        ], leg_reg, n=10, smooth=False, cap_bottom=True, cap_top=True)
        # Sculpted forward war-boot foot with thick sole
        sb.loft("leather_dark", [
            (sx * 0.125, -0.048, 0.000, 0.060, 0.128),
            (sx * 0.125, -0.048, 0.032, 0.062, 0.130),
            (sx * 0.125, -0.040, 0.078, 0.054, 0.108),
            (sx * 0.125, -0.015, 0.105, 0.046, 0.068),
        ], leg_reg, n=10, smooth=False, cap_bottom=True, cap_top=True)


def _append_cc0_soldier_head(sb: SkinBuilder, target_tris: int = 580) -> None:
    """Append decimated MakeHuman/MPFB2 CC0-1.0 East Asian male head + upper neck into SkinBuilder,
    positioned so eyes (~z=1.595) sit cleanly visible beneath the Han helmet brass brow band (z=1.628)!"""
    hm = build_mh_soldier_head_mesh(target_tris=target_tris, width=0.174, z_chin=1.472, z_crown=1.714, y_center=0.010)
    uv_data = hm.uv_layers.active.data
    v_base = len(sb.verts)
    for v in hm.vertices:
        sb.verts.append((float(v.co.x), float(v.co.y), float(v.co.z)))
        sb.vert_weights.append({"head": 1.0})
    for poly in hm.polygons:
        ids = tuple(v_base + vi for vi in poly.vertices)
        luvs = [(float(uv_data[li].uv.x), float(uv_data[li].uv.y)) for li in poly.loop_indices]
        sb._add_face(ids, "face", True, luvs)
    bpy.data.meshes.remove(hm, do_unlink=True)


def build_soldier_body_sb(name: str, heavy: bool) -> SkinBuilder:
    """Build a crisp, gritty, high-silhouette Han-dynasty soldier body (without helmet/weapons)."""
    sb = SkinBuilder(name)

    # 1. MakeHuman CC0 sculpted East Asian head + wrapped neck scarf (护颌领巾, lowered so chin shows cleanly!)
    _append_cc0_soldier_head(sb, target_tris=580)
    sb.loft("scarf", [
        (0.0, 0.002, 1.415, 0.116, 0.110),
        (0.0, -0.006, 1.458, 0.098, 0.094),
        (0.0, -0.008, 1.494, 0.084, 0.082),
    ], "head", n=14, smooth=False, cap_bottom=True, cap_top=True)

    # 2. Under-tunic & flared battle skirt
    sb.loft("cloth", [
        (0.0, 0.0, 0.59, 0.238, 0.182),
        (0.0, 0.0, 0.76, 0.196, 0.152),
        (0.0, 0.0, 0.94, 0.162, 0.126),
        (0.0, 0.0, 1.15, 0.175, 0.134),
        (0.0, 0.0, 1.38, 0.204, 0.140),
        (0.0, 0.0, 1.47, 0.132, 0.106),
    ], "torso", n=16, smooth=True, cap_bottom=True, cap_top=True)

    # 3. Han lamellar cuirass (札甲 for heavy) or boiled-leather brigandine (皮甲 for light archer)
    armor_mat = "lamellar" if heavy else "brigandine"
    sb.loft(armor_mat, [
        (0.0, 0.0, 0.96, 0.178 if heavy else 0.170, 0.140 if heavy else 0.134),
        (0.0, 0.0, 1.09, 0.188 if heavy else 0.179, 0.148 if heavy else 0.140),
        (0.0, -0.004, 1.24, 0.214 if heavy else 0.200, 0.162 if heavy else 0.150),
        (0.0, -0.002, 1.38, 0.220 if heavy else 0.206, 0.158 if heavy else 0.148),
        (0.0, 0.0, 1.445, 0.168, 0.124),
    ], "torso", n=16, shape="hex", smooth=False, cap_bottom=True, cap_top=True)

    if heavy:
        # Raised brass collar rim + armored chest pectoral guard (护心镜/胸甲)
        sb.loft("gold", [
            (0.0, 0.0, 1.425, 0.172, 0.128),
            (0.0, 0.0, 1.452, 0.168, 0.126),
        ], "torso", n=14, smooth=False)
        sb.sphere("gold", 0.0, -0.158, 1.26, 0.064, 0.018, 0.064, "torso", n=12, rings=4)
        sb.sphere("iron", 0.0, -0.165, 1.26, 0.048, 0.014, 0.048, "torso", n=10, rings=4)

    # Angled leather cross-straps across chest
    for sx in (-1.0, 1.0):
        sb.ribbon_shell("leather", "leather_dark", [
            (sx * 0.115, -0.128, 1.41, 0.026, 0.010),
            (sx * 0.025, -0.164, 1.22, 0.026, 0.012),
            (-sx * 0.095, -0.146, 0.99, 0.026, 0.010),
        ], "torso", segs=3, thickness=0.012, smooth=False)

    # Thick waist belt + cloth sash + embossed brass beast-mask buckle
    sb.loft("scarf", [
        (0.0, 0.0, 0.895, 0.182, 0.146),
        (0.0, 0.0, 0.935, 0.184, 0.148),
    ], "torso", n=14, smooth=False)
    sb.loft("leather", [
        (0.0, 0.0, 0.925, 0.190, 0.154),
        (0.0, 0.0, 1.005, 0.190, 0.154),
    ], "torso", n=16, smooth=False, cap_bottom=True, cap_top=True)
    sb.sphere("gold", 0.0, -0.156, 0.965, 0.050, 0.022, 0.042, "torso", n=10, rings=5)

    # Front hanging cloth apron (蔽膝) with gold bottom hem
    sb.ribbon_shell("cloth", "cloth", [
        (0.0, -0.148, 0.91, 0.088, 0.024),
        (0.0, -0.168, 0.74, 0.102, 0.028),
        (0.0, -0.188, 0.56, 0.112, 0.030),
    ], "skirt", segs=5, thickness=0.014, smooth=True)
    sb.ribbon_shell("gold", "gold", [
        (0.0, -0.184, 0.59, 0.111, 0.030),
        (0.0, -0.189, 0.555, 0.113, 0.030),
    ], "skirt", segs=5, thickness=0.016, smooth=False)

    # Layered overlapping lamellar tasset skirt plates (5 plates around hips)
    tasset_mat = "lamellar" if heavy else "brigandine"
    tasset_bot = 0.65 if heavy else 0.72
    tasset_angles = [-68.0, -34.0, 34.0, 68.0, 145.0, -145.0] if heavy else [-62.0, 62.0, 180.0]
    for deg in tasset_angles:
        rad = math.radians(deg)
        w = 0.074 if heavy else 0.085
        # Build oriented vertical flared tasset ribbon
        sb.loft(tasset_mat, [
            (math.sin(rad) * 0.215, -math.cos(rad) * 0.172, tasset_bot, w, 0.024),
            (math.sin(rad) * 0.192, -math.cos(rad) * 0.155, 0.79, w * 0.94, 0.022),
            (math.sin(rad) * 0.172, -math.cos(rad) * 0.140, 0.92, w * 0.88, 0.020),
        ], "skirt", n=8, shape="hex", smooth=False, cap_bottom=True, cap_top=True, yaw=-rad)

    # 4. Multi-plate stepped shoulder pauldrons (披膊 / 吞肩 — sleek curved Han silhouette)
    for sx in (-1.0, 1.0):
        arm_reg = "arm_L" if sx > 0 else "arm_R"
        lames = 3 if heavy else 1
        for li in range(lames):
            z_top = 1.440 - li * 0.064
            z_bot = z_top - 0.088
            cx = sx * (0.195 + li * 0.020)
            rx = 0.082 + li * 0.008
            ry = 0.102 + li * 0.006
            sb.loft("lamellar" if (heavy and li > 0) else ("iron" if heavy else "brigandine"), [
                (cx + sx * 0.012, 0.005, z_bot, rx * 1.08, ry * 1.04),
                (cx + sx * 0.004, 0.005, (z_bot + z_top) * 0.5, rx * 1.02, ry * 1.02),
                (cx - sx * 0.010, 0.005, z_top, rx * 0.80, ry * 0.86),
            ], arm_reg, n=12, shape="hex", smooth=False, cap_bottom=True, cap_top=True)
        if heavy:
            # Brass animal-mask/boss shoulder cap
            sb.sphere("gold", sx * 0.205, 0.005, 1.412, 0.050, 0.056, 0.038, arm_reg, n=10, rings=4)

    # 5. Detailed arms & legs
    _add_limbs_detailed(sb, heavy=heavy)
    return sb


def _add_helmet_to_sb(sb: SkinBuilder, style: str, offset: tuple[float, float, float] = (0.0, 0.0, 0.0)) -> None:
    """Append one of 3 helmet/headgear silhouettes to `sb` (in armature space if offset=0,
    or head-bone-local space if offset=(0, 0.005, -1.56))."""
    ox, oy, oz = offset
    v_start = len(sb.verts)

    if style == "headband":
        # Light archer cloth headscarf / turban + conical leather scout cap (笠帽) + back knot
        sb.loft("scarf", [
            (0.0, -0.004, 1.625, 0.124, 0.130),
            (0.0, 0.002, 1.675, 0.128, 0.134),
            (0.0, 0.006, 1.720, 0.120, 0.126),
        ], "head", n=14, smooth=True, cap_bottom=True, cap_top=True)
        # Wide shallow woven-leather scout brim (distinct silhouette from round infantry helmets!)
        sb.loft("leather", [
            (0.0, 0.004, 1.695, 0.215, 0.215),
            (0.0, 0.004, 1.725, 0.185, 0.185),
            (0.0, 0.004, 1.785, 0.105, 0.105),
            (0.0, 0.004, 1.835, 0.022, 0.022),
        ], "head", n=16, smooth=False, cap_bottom=True, cap_top=True)
        sb.sphere("gold", 0.0, 0.004, 1.842, 0.022, 0.022, 0.022, "head", n=8, rings=4)
        # Trailing cloth knot tails at back
        for sx in (-1.0, 1.0):
            sb.ribbon_shell("plume", "plume", [
                (sx * 0.024, 0.126, 1.655, 0.022, 0.006),
                (sx * 0.048, 0.158, 1.560, 0.026, 0.006),
                (sx * 0.062, 0.182, 1.465, 0.018, 0.005),
            ], "head", segs=3, thickness=0.008, smooth=True)
    else:
        plumed = style == "plumed"
        # Han iron crested doumou dome (兜鍪)
        sb.loft("iron", [
            (0.0, 0.002, 1.635, 0.129, 0.138),
            (0.0, 0.004, 1.705, 0.134, 0.143),
            (0.0, 0.006, 1.780, 0.114, 0.122),
            (0.0, 0.008, 1.845 if plumed else 1.830, 0.066, 0.070),
            (0.0, 0.008, 1.885 if plumed else 1.862, 0.024, 0.024),
        ], "head", n=16, shape="hex" if plumed else "circle", smooth=True, cap_bottom=True, cap_top=True)
        # Brass brow band + angled front visor peak (casts gritty shadow over eyes!)
        sb.loft("gold", [
            (0.0, -0.004, 1.628, 0.135, 0.144),
            (0.0, -0.004, 1.656, 0.136, 0.145),
        ], "head", n=16, smooth=False)
        sb.ribbon_shell("iron", "gold", [
            (0.0, -0.128, 1.652, 0.108, -0.036),
            (0.0, -0.168, 1.636, 0.096, -0.028),
        ], "head", segs=8, thickness=0.012, smooth=False)
        # Dual flared cheek-guards (护颊) framing face & eliminating flat doll sides!
        for sx in (-1.0, 1.0):
            sb.loft("lamellar", [
                (sx * 0.094, -0.026, 1.505, 0.018, 0.056),
                (sx * 0.114, -0.014, 1.575, 0.018, 0.064),
                (sx * 0.124, -0.002, 1.642, 0.018, 0.068),
            ], "head", n=6, smooth=False, cap_bottom=True, cap_top=True)
        # Curved lamellar back neck-guard (顿项)
        sb.ribbon_shell("lamellar", "leather_dark", [
            (0.0, 0.124, 1.648, 0.122, 0.058),
            (0.0, 0.148, 1.560, 0.138, 0.066),
            (0.0, 0.168, 1.468, 0.152, 0.072),
        ], "head", segs=10, thickness=0.015, smooth=False)
        # Brass finial spike
        sb.loft("gold", [
            (0.0, 0.008, 1.860, 0.022, 0.022),
            (0.0, 0.008, 1.965 if plumed else 1.930, 0.006, 0.006),
        ], "head", n=8, smooth=False, cap_top=True)
        # Sculpted sweeping tassel plume (longer & fuller for elites)
        if plumed:
            sb.loft("plume", [
                (0.0, 0.015, 1.955, 0.028, 0.030),
                (0.0, 0.105, 1.920, 0.044, 0.038),
                (0.0, 0.215, 1.825, 0.038, 0.032),
                (0.0, 0.295, 1.690, 0.014, 0.014),
            ], "head", n=10, smooth=True, cap_top=True)
            # Decorative brass brow horns/wings for squad leader silhouette
            for sx in (-1.0, 1.0):
                sb.loft("gold", [
                    (sx * 0.045, -0.145, 1.675, 0.014, 0.010),
                    (sx * 0.125, -0.155, 1.765, 0.010, 0.008),
                    (sx * 0.165, -0.150, 1.845, 0.004, 0.004),
                ], "head", n=6, smooth=False, cap_top=True)
        else:
            sb.loft("plume", [
                (0.0, 0.015, 1.922, 0.018, 0.018),
                (0.0, 0.072, 1.885, 0.024, 0.022),
                (0.0, 0.122, 1.815, 0.012, 0.012),
            ], "head", n=8, smooth=True, cap_top=True)

    _set_single_bone(sb, v_start, "head")
    if ox or oy or oz:
        for i in range(v_start, len(sb.verts)):
            vx, vy, vz = sb.verts[i]
            sb.verts[i] = (vx + ox, vy + oy, vz + oz)


def _add_gear_to_sb(sb: SkinBuilder, kind: str, local_to_bone: bool = False) -> None:
    """Append weapon/gear mesh. In armature space when local_to_bone=False (for BAT merge),
    or centered on its parent bone head when local_to_bone=True (for modular static FBX)."""
    v_start = len(sb.verts)
    bone = "hand_R"
    # Local builder at origin first, then transform into armature pose
    pts_start = len(sb.verts)

    if kind == "sword":
        bone = "hand_R"
        # Han ring-pommel saber (环首刀): built along +Z from pommel (-0.18) to tip (+0.86)
        sb.loft("gold", [(0, 0, -0.19, 0.026, 0.012), (0, 0, -0.14, 0.028, 0.012)], bone, n=8, smooth=False, cap_bottom=True, cap_top=True)
        sb.loft("leather_dark", [(0, 0, -0.14, 0.018, 0.014), (0, 0, 0.04, 0.019, 0.015)], bone, n=8, smooth=False)
        sb.loft("gold", [(0, 0, 0.035, 0.028, 0.046), (0, 0, 0.070, 0.024, 0.042)], bone, n=8, smooth=False, cap_bottom=True, cap_top=True)
        sb.loft("blade", [
            (0.0, 0.0, 0.07, 0.010, 0.024),
            (0.0, -0.004, 0.35, 0.009, 0.023),
            (0.0, -0.010, 0.66, 0.008, 0.020),
            (0.0, -0.016, 0.86, 0.002, 0.003),
        ], bone, n=6, shape="hex", smooth=False, cap_top=True)
        pos, rot = Vector((-0.295, -0.032, 0.79)), Matrix.Rotation(math.radians(118.0), 4, "X")
        bone_head = Vector((-0.28, -0.015, 0.87))

    elif kind == "shield":
        bone = "hand_L"
        # Curved Han hexagonal swallowtail tower shield (燕尾盾)
        w, h, curve = 0.25, 0.45, 0.068
        rows = [
            (0.0, -0.04, -h, w * 0.78, curve * 0.9),
            (0.0, -0.04, -h * 0.55, w, curve),
            (0.0, -0.04, 0.0, w * 0.96, curve * 1.04),
            (0.0, -0.04, h * 0.55, w, curve),
            (0.0, -0.04, h, w * 0.76, curve * 0.9),
        ]
        f_start = len(sb.faces)
        uv_start = len(sb.uvs)
        sb.ribbon_shell("shield", "leather_dark", rows, bone, segs=8, thickness=0.026, smooth=False)
        # Write exact full-face [0..1] planar UVs on the shield body so the gold medallion & iron border frame the shield!
        lc = uv_start
        for fi in range(f_start, len(sb.faces)):
            for vi in sb.faces[fi]:
                vx, _vy, vz = sb.verts[vi]
                sb.uvs[lc] = ((vx / (2.0 * w)) + 0.5, (vz / (2.0 * h)) + 0.5)
                lc += 1
        sb.sphere("iron", 0.0, -0.060, 0.0, 0.095, 0.048, 0.115, bone, n=12, rings=5)
        sb.sphere("gold", 0.0, -0.072, 0.0, 0.052, 0.028, 0.058, bone, n=10, rings=4)
        for rz in (-h + 0.025, h - 0.025):
            sb.ribbon_shell("iron", "iron", [
                (0.0, -0.048, rz - 0.022, w * 0.80, curve * 0.95),
                (0.0, -0.048, rz + 0.022, w * 0.80, curve * 0.95),
            ], bone, segs=8, thickness=0.032, smooth=False)
        pos = Vector((0.335, -0.065, 0.84))
        rot = Matrix.Rotation(math.radians(-58.0), 4, "Z") @ Matrix.Rotation(math.radians(10.0), 4, "Y") @ Matrix.Rotation(math.radians(8.0), 4, "X")
        bone_head = Vector((0.28, -0.015, 0.87))

    elif kind == "spear":
        bone = "hand_R"
        # 2.55m Han long pike (长矟) with brass collar & team tassel
        sb.loft("leather_dark", [(0, 0, -0.78, 0.017, 0.017), (0, 0, -0.68, 0.019, 0.019)], bone, n=8, smooth=False, cap_bottom=True)
        sb.loft("leather", [(0, 0, -0.70, 0.017, 0.017), (0, 0, 1.32, 0.016, 0.016)], bone, n=8, smooth=True)
        sb.loft("gold", [(0, 0, 1.28, 0.022, 0.022), (0, 0, 1.38, 0.020, 0.020)], bone, n=8, smooth=False)
        sb.loft("plume", [(0, 0, 1.28, 0.028, 0.028), (0, 0.045, 1.16, 0.042, 0.038), (0, 0.072, 1.02, 0.014, 0.014)], bone, n=8, smooth=True, cap_top=True)
        sb.loft("blade", [
            (0, 0, 1.38, 0.012, 0.020),
            (0, 0, 1.54, 0.016, 0.034),
            (0, 0, 1.82, 0.003, 0.004),
        ], bone, n=6, shape="hex", smooth=False, cap_top=True)
        pos, rot = Vector((-0.295, -0.032, 0.79)), Matrix.Rotation(math.radians(78.0), 4, "X")
        bone_head = Vector((-0.28, -0.015, 0.87))

    elif kind == "bow":
        bone = "hand_L"
        # Authentic Han composite recurve bow (角反曲弓) along Z, curve bowing forward (-Y)
        bow_pts = [
            (0.0, 0.14, -0.68, 0.011, 0.014),
            (0.0, -0.04, -0.52, 0.014, 0.018),
            (0.0, -0.14, -0.28, 0.017, 0.022),
            (0.0, -0.09, 0.00, 0.019, 0.024),  # recessed leather grip
            (0.0, -0.14, 0.28, 0.017, 0.022),
            (0.0, -0.04, 0.52, 0.014, 0.018),
            (0.0, 0.14, 0.68, 0.011, 0.014),
        ]
        sb.loft("leather", bow_pts, bone, n=8, shape="hex", smooth=True, cap_bottom=True, cap_top=True)
        # Brass limb tip collars & siyah tips
        for sz in (-1.0, 1.0):
            sb.loft("gold", [
                (0.0, 0.12, sz * 0.66, 0.013, 0.016),
                (0.0, 0.18, sz * 0.72, 0.008, 0.010),
            ], bone, n=6, smooth=False, cap_top=True)
        # Leather grip wrap
        sb.loft("leather_dark", [(0.0, -0.09, -0.08, 0.022, 0.027), (0.0, -0.09, 0.08, 0.022, 0.027)], bone, n=8, smooth=False)
        # Taut bowstring
        sb.loft("scarf", [(0.0, 0.16, -0.69, 0.005, 0.005), (0.0, 0.16, 0.69, 0.005, 0.005)], bone, n=4, smooth=False)
        pos = Vector((0.305, -0.065, 0.86))
        rot = Matrix.Rotation(math.radians(16.0), 4, "Y") @ Matrix.Rotation(math.radians(12.0), 4, "X")
        bone_head = Vector((0.28, -0.015, 0.87))

    elif kind == "quiver":
        bone = "chest"
        # Leather back quiver (箭箙) + 5 feathered arrows slung diagonally across back
        sb.loft("leather", [
            (0.0, 0.0, -0.26, 0.052, 0.042),
            (0.0, 0.0, 0.02, 0.064, 0.050),
            (0.0, 0.0, 0.24, 0.072, 0.056),
        ], bone, n=10, smooth=False, cap_bottom=True, cap_top=True)
        sb.loft("gold", [(0, 0, 0.21, 0.076, 0.060), (0, 0, 0.25, 0.076, 0.060)], bone, n=10, smooth=False)
        for ax, ay in [(0.0, 0.0), (0.028, 0.016), (-0.028, 0.016), (0.022, -0.022), (-0.022, -0.022)]:
            sb.loft("leather_dark", [(ax, ay, 0.20, 0.006, 0.006), (ax, ay, 0.44, 0.006, 0.006)], bone, n=5, smooth=False)
            sb.loft("plume", [(ax, ay, 0.36, 0.018, 0.008), (ax, ay, 0.45, 0.016, 0.006)], bone, n=4, smooth=False)
        pos = Vector((0.02, 0.195, 1.24))
        rot = Matrix.Rotation(math.radians(-30.0), 4, "Y") @ Matrix.Rotation(math.radians(12.0), 4, "X")
        bone_head = Vector((0.0, 0.0, 1.24))

    elif kind == "backflag":
        bone = "chest"
        # Compact squad-leader war pennant (靠旗) tucked behind right shoulder
        sb.loft("leather_dark", [(0, 0, -0.15, 0.012, 0.012), (0, 0, 0.98, 0.009, 0.009)], bone, n=6, smooth=False, cap_top=True)
        sb.sphere("gold", 0, 0, 1.00, 0.024, 0.024, 0.024, bone, n=8, rings=4)
        f_start = len(sb.faces)
        uv_start = len(sb.uvs)
        sb.ribbon_shell("plume", "plume", [
            (0.0, 0.01, 0.94, 0.14, 0.015),
            (0.04, 0.12, 0.78, 0.16, 0.028),
            (-0.02, 0.22, 0.56, 0.14, 0.024),
            (0.03, 0.30, 0.34, 0.08, 0.015),
        ], bone, segs=4, thickness=0.010, smooth=True)
        lc = uv_start
        for fi in range(f_start, len(sb.faces)):
            for vi in sb.faces[fi]:
                vx, _vy, vz = sb.verts[vi]
                sb.uvs[lc] = ((vx / 0.34) + 0.5, (vz - 0.34) / 0.60)
                lc += 1
        pos = Vector((-0.095, 0.185, 1.36))
        rot = Matrix.Rotation(math.radians(-14.0), 4, "Y") @ Matrix.Rotation(math.radians(20.0), 4, "X")
        bone_head = Vector((0.0, 0.0, 1.24))
    else:
        return

    origin_shift = -bone_head if local_to_bone else Vector((0.0, 0.0, 0.0))
    xform = Matrix.Translation(pos + origin_shift) @ rot
    for i in range(pts_start, len(sb.verts)):
        v = xform @ Vector(sb.verts[i])
        sb.verts[i] = (v.x, v.y, v.z)
    _set_single_bone(sb, v_start, bone)


def _decimate_copy(src: bpy.types.Object, rig: bpy.types.Object, target_tris: int, name: str) -> bpy.types.Object:
    obj = src.copy()
    obj.data = src.data.copy()
    obj.name = name
    obj.modifiers.clear()
    bpy.context.scene.collection.objects.link(obj)
    cur_tris = sum(max(1, len(p.vertices) - 2) for p in obj.data.polygons)
    if target_tris < cur_tris:
        bpy.ops.object.select_all(action="DESELECT")
        obj.select_set(True)
        bpy.context.view_layer.objects.active = obj
        dec = obj.modifiers.new("LODDecimate", "DECIMATE")
        dec.ratio = max(0.08, target_tris / cur_tris)
        dec.use_collapse_triangulate = True
        bpy.ops.object.modifier_apply(modifier=dec.name)
    obj.parent = rig
    mod = obj.modifiers.new("SharedRig", "ARMATURE")
    mod.object = rig
    return obj


def _append_extra_soldier_clips(rig: bpy.types.Object, start_frame_0based: int) -> int:
    """Append 2 soldier-specific 12-frame clips right after the 19 base clips:
      - bow_draw     : [184..195] (12 frames, raise left bow arm forward, pull right string arm back)
      - spear_thrust : [196..207] (12 frames, pull spear back then sharp two-handed lunge thrust)
    """
    scene = bpy.context.scene

    def key_pose(frame_1: int, rot_map: dict[str, tuple[float, float, float]]):
        for pb in rig.pose.bones:
            rx, ry, rz = rot_map.get(pb.name, (0.0, 0.0, 0.0))
            pb.rotation_quaternion = world_euler_to_bone_quat(pb, rx, ry, rz)
            pb.keyframe_insert("rotation_quaternion", frame=frame_1)
            if pb.name == "pelvis":
                pb.location = (0.0, 0.0, 0.0)
                pb.keyframe_insert("location", frame=frame_1)

    # 1. bow_draw (12 frames)
    for i in range(12):
        t = i / 11.0
        draw = math.sin(min(1.0, t * 1.45) * math.pi * 0.5)
        rel = max(0.0, (t - 0.78) / 0.22)
        d = draw * (1.0 - rel * 0.55)
        rot = {
            "spine": (0.05 * d, 0.0, 0.52 * d),
            "chest": (0.04 * d, 0.0, 0.48 * d),
            "head": (-0.02, 0.0, -0.82 * d),
            "upper_arm_L": (1.42 * d, -0.22 * d, 0.15 * d),
            "lower_arm_L": (0.12 * d, 0.0, 0.0),
            "upper_arm_R": (1.28 * d, 0.72 * d, -0.65 * d),
            "lower_arm_R": (0.15 * d, 1.45 * d, -0.95 * d),
            "thigh_L": (0.18 * d, 0.0, 0.12 * d),
            "thigh_R": (-0.16 * d, 0.0, -0.10 * d),
        }
        key_pose(start_frame_0based + i + 1, rot)

    # 2. spear_thrust (12 frames)
    for i in range(12):
        t = i / 11.0
        if t < 0.35:
            p = -math.sin((t / 0.35) * math.pi * 0.5)  # windup pull back
        elif t < 0.65:
            p = math.sin(((t - 0.35) / 0.30) * math.pi) * 1.15  # crisp thrust forward
        else:
            p = (1.0 - (t - 0.65) / 0.35) * 0.25
        rot = {
            "spine": (0.18 * max(0.0, p), 0.0, -0.35 * p),
            "chest": (0.22 * max(0.0, p), 0.0, -0.40 * p),
            "head": (-0.10 * max(0.0, p), 0.0, 0.50 * p),
            "upper_arm_R": (0.65 + 0.95 * p, 0.25, -0.15),
            "lower_arm_R": (0.85 - 0.75 * max(0.0, p), 0.0, 0.0),
            "upper_arm_L": (0.95 + 0.35 * p, -0.25, 0.35),
            "lower_arm_L": (0.55 - 0.35 * max(0.0, p), 0.0, 0.20),
            "thigh_L": (0.36 * max(0.0, p), 0.0, 0.0),
            "shin_L": (-0.28 * max(0.0, p), 0.0, 0.0),
            "thigh_R": (-0.28 * max(0.0, p), 0.0, 0.0),
        }
        key_pose(start_frame_0based + 12 + i + 1, rot)

    total = start_frame_0based + 24
    scene.frame_end = total
    return total


def _export_fbx(objs: list[bpy.types.Object], path: Path, bake_anim: bool) -> None:
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    bpy.ops.export_scene.fbx(
        filepath=str(path),
        use_selection=True,
        apply_scale_options="FBX_SCALE_ALL",
        axis_forward="Z",
        axis_up="Y",
        add_leaf_bones=False,
        bake_anim=bake_anim,
        bake_anim_use_all_bones=bake_anim,
        bake_anim_use_nla_strips=False,
        bake_anim_use_all_actions=False,
        bake_anim_simplify_factor=0.0,
        path_mode="RELATIVE",
    )
    tris = sum(sum(max(1, len(p.vertices) - 2) for p in o.data.polygons) for o in objs if o.type == "MESH")
    print(f"[FBX] {path.name}: {path.stat().st_size / 1024:.1f} KB, tris={tris}, anim={bake_anim}")


def main() -> None:
    OUT_DIR.mkdir(parents=True, exist_ok=True)
    TEX_DIR.mkdir(parents=True, exist_ok=True)
    MOD_DIR.mkdir(parents=True, exist_ok=True)

    bpy.ops.wm.read_factory_settings(use_empty=True)
    generate_soldier_atlas()

    # 1. Build main animated Soldier.fbx (Heavy & Light LOD0/1/2 + 9 single-bone skinned modular gear pieces + 21 clips)
    rig = create_shared_rig("RiverMarch_Rig")
    heavy_lod0 = build_atlased_object(build_soldier_body_sb("Soldier_Body_Heavy_LOD0", heavy=True), rig)
    heavy_lod1 = _decimate_copy(heavy_lod0, rig, 1350, "Soldier_Body_Heavy_LOD1")
    heavy_lod2 = _decimate_copy(heavy_lod0, rig, 520, "Soldier_Body_Heavy_LOD2")

    light_lod0 = build_atlased_object(build_soldier_body_sb("Soldier_Body_Light_LOD0", heavy=False), rig)
    light_lod1 = _decimate_copy(light_lod0, rig, 1100, "Soldier_Body_Light_LOD1")
    light_lod2 = _decimate_copy(light_lod0, rig, 450, "Soldier_Body_Light_LOD2")

    # Attach all 9 modular helmets/weapons/gear directly to RiverMarch_Rig (100% single-bone weighted)
    # so they inherit the EXACT same FBX axis/scale/bindpose as Soldier_BAT_Archetypes.fbx!
    modular_objs: list[bpy.types.Object] = []
    for style, mname in [("doumou", "Helmet_Doumou"), ("plumed", "Helmet_Plumed"), ("headband", "Helmet_Headband")]:
        sb = SkinBuilder(mname)
        _add_helmet_to_sb(sb, style, offset=(0.0, 0.0, 0.0))
        modular_objs.append(build_atlased_object(sb, rig))

    for kind, mname in [
        ("sword", "Weapon_Huanshoudao"),
        ("shield", "Weapon_Shield"),
        ("spear", "Weapon_Spear"),
        ("bow", "Weapon_Bow"),
        ("quiver", "Gear_Quiver"),
        ("backflag", "Gear_BackFlag"),
    ]:
        sb = SkinBuilder(mname)
        _add_gear_to_sb(sb, kind, local_to_bone=False)
        modular_objs.append(build_atlased_object(sb, rig))

    _, base_frames = bake_full_game_animations(rig)
    total_frames = _append_extra_soldier_clips(rig, base_frames)
    print(f"[Anim] Baked 21 clips, total_frames={total_frames} (base={base_frames} + bow_draw + spear_thrust)")

    _export_fbx(
        [rig, heavy_lod0, heavy_lod1, heavy_lod2, light_lod0, light_lod1, light_lod2] + modular_objs,
        OUT_DIR / "Soldier.fbx",
        bake_anim=True,
    )

    # 2. Build 4 merged single-mesh skinned BAT archetypes (bind pose, ~760 tris each)
    rig.animation_data.action = None
    for pb in rig.pose.bones:
        pb.location = (0.0, 0.0, 0.0)
        pb.rotation_quaternion = (1.0, 0.0, 0.0, 0.0)
        pb.scale = (1.0, 1.0, 1.0)
    bpy.context.view_layer.update()

    bat_objs = [rig]
    archetypes = [
        ("BAT_SwordShield", True, "doumou", ["sword", "shield"], 760),
        ("BAT_Spearman", True, "doumou", ["spear"], 720),
        ("BAT_Archer", False, "headband", ["bow", "quiver"], 720),
        ("BAT_Elite", True, "plumed", ["sword", "shield", "backflag"], 840),
    ]
    for aname, is_heavy, helm, gear_list, target_tris in archetypes:
        sb = build_soldier_body_sb(aname + "_Hi", heavy=is_heavy)
        _add_helmet_to_sb(sb, helm)
        for g in gear_list:
            _add_gear_to_sb(sb, g, local_to_bone=False)
        hi = build_atlased_object(sb, rig)
        lo = _decimate_copy(hi, rig, target_tris, aname)
        bat_objs.append(lo)
    _export_fbx(bat_objs, OUT_DIR / "Soldier_BAT_Archetypes.fbx", bake_anim=False)

    print("[Done] RiverMarch Soldiers 2.0 assets generated cleanly!")


if __name__ == "__main__":
    main()
