"""Build RiverMarch Battlefield 2.0 Upgraded Environment Props & Textures (Unity 6.7 / URP 17).
Writes strictly into E:\game-app\Assets\Art\Environment\:
- Textures:
    * Tent_Han_Albedo.png, Tent_Wei_Albedo.png, Tent_Commander_Normal.png (1024x1024)
      Weathered heavy woven linen with vertical panel seams, rain streaks, bottom mud splash,
      and ornate Han/Wei decorative frieze band & gold trim.
    * Ember_Cracked_Albedo.png, Ember_Cracked_Emission.png (256x256)
      Dark matte charcoal chunks with glowing magma-orange crevices (replaces flat orange ball!).
    * AutumnLeaf_RGBA.png (128x128) — crisp maple/autumn leaf sprite for drifting battlefield wind.
- Props (FBX, sharing existing CC0 materials + new Tent/Ember materials):
    * MilitaryTent_Round.fbx  — scalloped 20-sided Han/Nomad commander pavilion with overhanging
                                crimson/teal frieze eave, timber wall posts, arched recessed doorway
                                with draped curtains, gilded finial, stepped plinth & 10 guy-ropes/stakes!
    * TimberBridge.fbx        — same 13.4m x 6.8m x 0.88m arch with upgraded stepped gray-stone
                                masonry abutments, corner plinths, capped newel posts & iron bands!
    * FireBrazier.fbx         — deeper riveted wrought-iron bowl with double iron rings, splayed
                                claw-foot legs & craggy multi-chunk charcoal coal mound!
    * SupplyCrate.fbx         — framed wooden plank crate with diagonal brace & iron corner brackets.
    * SupplyBarrel.fbx        — bulged staved oak barrel with 3 dark-iron hoops.
    * GrainSack.fbx           — plump cinched burlap grain sack.
    * WeaponRack.fbx          — A-frame timber rack holding 4 iron-tipped spears.
    * RiverReedClump.fbx      — tall 12-blade swaying creekside reeds (vertex color R=height01).

Run via:
    e:\game\.asset-env\Scripts\python.exe -B E:\game-app\Tools\build_unity_props_v2.py
"""
from __future__ import annotations

import math
import random
from math import cos, pi, sin, tau
from pathlib import Path

import bpy
import bmesh
import numpy as np
from mathutils import Euler, Matrix, Vector

UNITY_ROOT = Path(r"E:\game-app")
ENV_DIR = UNITY_ROOT / "Assets" / "Art" / "Environment"
PROP_DIR = ENV_DIR / "Props"
TEX_DIR = ENV_DIR / "Textures"
CC0_DIR = UNITY_ROOT / "Assets" / "Art" / "CC0"


# ---------------------------------------------------------------------------
# Texture Utilities (NumPy + bpy.data.images, no PIL needed)
# ---------------------------------------------------------------------------

def _hash_noise(h: int, w: int, py: int, px: int, seed: int) -> np.ndarray:
    rng = np.random.default_rng(seed)
    g = rng.random((py, px), dtype=np.float32)
    yy = np.linspace(0, py, h, endpoint=False, dtype=np.float32)
    xx = np.linspace(0, px, w, endpoint=False, dtype=np.float32)
    iy0, ix0 = np.floor(yy).astype(np.int32) % py, np.floor(xx).astype(np.int32) % px
    iy1, ix1 = (iy0 + 1) % py, (ix0 + 1) % px
    ty, tx = (yy - np.floor(yy))[:, None], (xx - np.floor(xx))[None, :]
    ty = ty * ty * (3 - 2 * ty)
    tx = tx * tx * (3 - 2 * tx)
    return (g[iy0[:, None], ix0[None, :]] * (1 - tx) + g[iy0[:, None], ix1[None, :]] * tx) * (1 - ty) + (
        g[iy1[:, None], ix0[None, :]] * (1 - tx) + g[iy1[:, None], ix1[None, :]] * tx
    ) * ty


def _fbm(size: int, base: int, octaves: int, seed: int) -> np.ndarray:
    out = np.zeros((size, size), dtype=np.float32)
    amp, norm = 0.55, 0.0
    for k in range(octaves):
        p = base * (2 ** k)
        out += _hash_noise(size, size, p, p, seed + k * 29) * amp
        norm += amp
        amp *= 0.5
    return out / max(norm, 1e-5)


def _smoothstep(e0: np.ndarray | float, e1: np.ndarray | float, x: np.ndarray | float) -> np.ndarray:
    d = np.asarray(e1, dtype=np.float32) - np.asarray(e0, dtype=np.float32)
    safe_d = np.where(np.abs(d) < 1e-6, 1.0, d)
    t = np.clip((x - e0) / safe_d, 0.0, 1.0)
    return np.where(np.abs(d) < 1e-6, (x >= e0).astype(np.float32), (t * t * (3.0 - 2.0 * t)).astype(np.float32))


def _save_png(arr: np.ndarray, path: Path, is_srgb: bool, alpha: bool = False) -> None:
    h, w = arr.shape[:2]
    out = arr if arr.shape[2] == 4 else np.concatenate([arr, np.ones((h, w, 1), dtype=np.float32)], axis=-1)
    out = np.clip(out, 0.0, 1.0).astype(np.float32)
    img = bpy.data.images.new(path.stem, width=w, height=h, alpha=alpha)
    img.colorspace_settings.name = "sRGB" if is_srgb else "Non-Color"
    img.pixels.foreach_set(out.ravel())
    img.filepath_raw = str(path)
    img.file_format = "PNG"
    img.save()
    bpy.data.images.remove(img)


def generate_textures() -> None:
    TEX_DIR.mkdir(parents=True, exist_ok=True)

    # 1. Weathered Commander Tent Textures (1024x1024): v=0 bottom mud skirt, v=0.45 eave band, v=1 dome apex
    s = 1024
    u = np.linspace(0, 1, s, dtype=np.float32)[None, :]
    v = np.linspace(0, 1, s, dtype=np.float32)[:, None]

    weave = 0.5 + 0.25 * np.sin(u * tau * 180.0) + 0.25 * np.sin(v * tau * 180.0)
    grime = _fbm(s, 8, 5, 111)
    streaks = _hash_noise(s, s, 4, 160, 222) * 0.65 + _hash_noise(s, s, 10, 64, 333) * 0.35
    panels = (u * 20.0) % 1.0
    seam = _smoothstep(0.06, 0.015, panels) + _smoothstep(0.94, 0.985, panels)
    seam = np.clip(seam, 0.0, 1.0)
    sag = np.sin(panels * pi)  # gentle panel sag between radial tent ribs

    # Decorative frieze band along the lower eave (v in [0.40, 0.50]) & upper collar ([0.82, 0.88])
    eave_band = _smoothstep(0.395, 0.405, v) * _smoothstep(0.505, 0.495, v)
    gold_eave = _smoothstep(0.010, 0.003, np.abs(v - 0.402)) + _smoothstep(0.010, 0.003, np.abs(v - 0.498))
    # Geometric Han cloud-fret diamond motif inside eave band
    du = np.abs(((u * 40.0) % 1.0) - 0.5) * 2.0
    dv = np.abs((v - 0.45) / 0.036)
    motif = _smoothstep(0.18, 0.04, np.abs((du + dv) - 0.72)) * eave_band
    collar_band = _smoothstep(0.815, 0.825, v) * _smoothstep(0.875, 0.865, v)
    gold_collar = _smoothstep(0.009, 0.003, np.abs(v - 0.820)) + _smoothstep(0.009, 0.003, np.abs(v - 0.870))

    # Bottom heavy mud splash & rain weathering
    mud = _smoothstep(0.24, 0.02, v + (grime - 0.5) * 0.14)
    rain = _smoothstep(0.55, 0.90, streaks) * _smoothstep(0.95, 0.35, v) * 0.28

    for fname, fac_col in [
        ("Tent_Han_Albedo.png", np.array([0.11, 0.34, 0.32], dtype=np.float32)),
        ("Tent_Wei_Albedo.png", np.array([0.46, 0.10, 0.09], dtype=np.float32)),
    ]:
        base = np.array([0.62, 0.56, 0.45], dtype=np.float32)[None, None, :] * (0.86 + 0.24 * grime + 0.05 * (weave - 0.5))[:, :, None]
        # Subtle panel shade variation & rain streaks
        base *= (0.92 + 0.10 * sag)[:, :, None]
        base *= (1.0 - rain)[:, :, None]
        base *= (1.0 - seam * 0.34)[:, :, None]
        # Faction bands & gold embroidery
        band_m = np.clip(eave_band + collar_band, 0.0, 1.0)[:, :, None]
        band_c = fac_col[None, None, :] * (0.85 + 0.25 * grime[:, :, None])
        base = base * (1.0 - band_m) + band_c * band_m
        gold_m = np.clip(gold_eave + gold_collar + motif * 0.85, 0.0, 1.0)[:, :, None]
        gold_c = np.array([0.78, 0.59, 0.24], dtype=np.float32)[None, None, :] * (0.85 + 0.25 * grime[:, :, None])
        base = base * (1.0 - gold_m) + gold_c * gold_m
        # Mud grime at bottom & smoky darkening near apex
        mud_c = np.array([0.22, 0.18, 0.13], dtype=np.float32)[None, None, :]
        base = base * (1.0 - mud[:, :, None] * 0.78) + mud_c * (mud[:, :, None] * 0.78)
        soot = _smoothstep(0.84, 1.0, v) * 0.38
        base *= (1.0 - soot)[:, :, None]
        _save_png(base, TEX_DIR / fname, is_srgb=True, alpha=False)

    # Tent Normal map (vertical seams + radial sag + weave + eave trim)
    h_tent = 0.50 + 0.12 * sag - 0.24 * seam + 0.08 * (grime - 0.5) + 0.04 * (weave - 0.5) + 0.10 * np.clip(gold_eave + motif, 0, 1)
    hp = np.pad(h_tent, 1, mode="wrap")
    dx = (hp[1:-1, 2:] - hp[1:-1, :-2]) * 5.0
    dy = (hp[2:, 1:-1] - hp[:-2, 1:-1]) * 5.0
    inv = 1.0 / np.sqrt(dx * dx + dy * dy + 1.0)
    n_tent = np.stack([-dx * inv * 0.5 + 0.5, -dy * inv * 0.5 + 0.5, inv * 0.5 + 0.5], axis=-1)
    _save_png(n_tent, TEX_DIR / "Tent_Commander_Normal.png", is_srgb=False, alpha=False)

    # 2. Cracked Charcoal Ember Textures (256x256)
    es = 256
    n1 = _fbm(es, 6, 4, 701)
    n2 = _fbm(es, 14, 3, 809)
    cracks = 1.0 - _smoothstep(0.02, 0.18, np.abs(n1 - 0.50))
    cracks = np.clip(cracks + (1.0 - _smoothstep(0.01, 0.10, np.abs(n2 - 0.48))) * 0.55, 0.0, 1.0)
    coal = np.stack([0.07 + 0.07 * n2, 0.06 + 0.06 * n2, 0.06 + 0.06 * n2], axis=-1)
    glow_alb = np.stack([0.95 * np.ones_like(cracks), 0.34 * cracks, 0.04 * cracks], axis=-1)
    e_alb = coal * (1.0 - cracks[:, :, None]) + glow_alb * cracks[:, :, None]
    e_emi = np.stack([cracks * 1.0, (cracks ** 1.7) * 0.42, (cracks ** 3.0) * 0.06], axis=-1)
    _save_png(e_alb, TEX_DIR / "Ember_Cracked_Albedo.png", is_srgb=True, alpha=False)
    _save_png(e_emi, TEX_DIR / "Ember_Cracked_Emission.png", is_srgb=True, alpha=False)

    # 3. Autumn Leaf Particle Sprite (128x128 RGBA)
    ls = 128
    lu = np.linspace(-1, 1, ls, dtype=np.float32)[None, :]
    lv = np.linspace(-1, 1, ls, dtype=np.float32)[:, None]
    ang = np.arctan2(lv, lu)
    rad = np.sqrt(lu * lu * 1.35 + lv * lv)
    edge = 0.62 + 0.14 * np.cos(ang * 3.0 - pi * 0.5) + 0.08 * np.cos(ang * 5.0)
    leaf_a = _smoothstep(edge + 0.06, edge - 0.04, rad) * _smoothstep(-0.88, -0.52, lv + 0.35 * (1.0 - np.abs(lu)))
    vein = _smoothstep(0.06, 0.01, np.abs(lu)) * _smoothstep(-0.75, 0.55, lv)
    leaf_c = np.stack([
        0.78 - 0.22 * vein + 0.12 * lv,
        0.46 - 0.16 * vein + 0.16 * lv,
        0.16 - 0.08 * vein,
    ], axis=-1)
    leaf_rgba = np.concatenate([np.clip(leaf_c, 0, 1), leaf_a[:, :, None]], axis=-1)
    _save_png(leaf_rgba, TEX_DIR / "AutumnLeaf_RGBA.png", is_srgb=True, alpha=True)
    print(f"[PropsV2] Generated upgraded tent, ember & leaf textures in {TEX_DIR}")


# ---------------------------------------------------------------------------
# Blender Mesh Helpers
# ---------------------------------------------------------------------------

def clear_scene() -> None:
    bpy.ops.wm.read_factory_settings(use_empty=True)


def get_mat(name: str, color=(0.5, 0.5, 0.5)) -> bpy.types.Material:
    m = bpy.data.materials.get(name)
    if m is None:
        m = bpy.data.materials.new(name)
        m.diffuse_color = (*color, 1.0)
    return m


def make_box(name, loc, size, mat, rot=(0, 0, 0), uv_scale=0.6):
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=loc, rotation=rot)
    o = bpy.context.active_object
    o.name = name
    o.scale = size
    bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)
    o.data.materials.append(mat)
    # World-scale box UV so timber/rock textures tile crisply without stretching
    uv = o.data.uv_layers.active or o.data.uv_layers.new(name="UVMap")
    for p in o.data.polygons:
        n = p.normal
        ax, ay, az = abs(n.x), abs(n.y), abs(n.z)
        for li in p.loop_indices:
            co = o.data.vertices[o.data.loops[li].vertex_index].co
            if az >= ax and az >= ay:
                uv.data[li].uv = (co.x * uv_scale, co.y * uv_scale)
            elif ax >= ay:
                uv.data[li].uv = (co.y * uv_scale, co.z * uv_scale)
            else:
                uv.data[li].uv = (co.x * uv_scale, co.z * uv_scale)
    return o


def make_cyl(name, loc, r1, h, mat, segs=10, rot=(0, 0, 0), r2=None):
    if r2 is None:
        r2 = r1
    bpy.ops.mesh.primitive_cone_add(vertices=segs, radius1=r1, radius2=r2, depth=h, location=loc, rotation=rot)
    o = bpy.context.active_object
    o.name = name
    bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)
    o.data.materials.append(mat)
    return o


def make_rod(name, p0, p1, r, mat, segs=6):
    v0, v1 = Vector(p0), Vector(p1)
    d = v1 - v0
    if d.length < 1e-4:
        return None
    q = Vector((0, 0, 1)).rotation_difference(d.normalized())
    return make_cyl(name, (v0 + v1) * 0.5, r, d.length, mat, segs=segs, rot=q.to_euler(), r2=r)


def join_objs(objs, name: str):
    valid = [o for o in objs if o is not None]
    bpy.ops.object.select_all(action="DESELECT")
    for o in valid:
        o.select_set(True)
    bpy.context.view_layer.objects.active = valid[0]
    if len(valid) > 1:
        bpy.ops.object.join()
    res = bpy.context.active_object
    res.name = name
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    return res


def export_fbx(obj, filename: str) -> None:
    PROP_DIR.mkdir(parents=True, exist_ok=True)
    path = PROP_DIR / filename
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.export_scene.fbx(
        filepath=str(path),
        use_selection=True,
        apply_scale_options="FBX_SCALE_ALL",
        axis_forward="-Z",
        axis_up="Y",
        bake_space_transform=True,
        mesh_smooth_type="FACE",
        add_leaf_bones=False,
        bake_anim=False,
        colors_type="LINEAR",
        path_mode="RELATIVE",
    )
    tris = sum(max(1, len(p.vertices) - 2) for p in obj.data.polygons)
    print(f"[PropFBX] {filename}: {path.stat().st_size / 1024:.1f} KB, tris={tris}")


# ---------------------------------------------------------------------------
# 1. Ornate Han/Nomad Commander Pavilion Tent (MilitaryTent_Round.fbx)
# ---------------------------------------------------------------------------

def build_commander_tent() -> None:
    clear_scene()
    m_canvas = get_mat("Mat_CommanderTent", (0.64, 0.58, 0.46))
    m_wood = get_mat("Mat_TimberWood", (0.34, 0.22, 0.13))
    m_bark = get_mat("Mat_PineBark", (0.24, 0.16, 0.11))
    m_gold = get_mat("Mat_Gold", (0.84, 0.64, 0.24))
    m_iron = get_mat("Mat_DarkIron", (0.18, 0.19, 0.22))
    m_curtain = get_mat("Mat_TentCurtain", (0.14, 0.10, 0.08))

    parts = []
    segs = 20
    # Profile: (radius, z, v) — v=0.45 sits right at the overhanging eave band!
    profile = [
        (3.28, -1.05, 0.00),
        (3.16, 0.35, 0.18),
        (3.06, 1.88, 0.39),
        (3.28, 2.02, 0.46),  # crisp flared eave overhang!
        (2.85, 2.48, 0.56),
        (2.02, 3.22, 0.72),
        (1.08, 3.92, 0.86),
        (0.28, 4.46, 0.96),
        (0.10, 4.58, 1.00),
    ]
    bm = bmesh.new()
    uv_l = bm.loops.layers.uv.new("UVMap")
    rings = []
    for r, z, vv in profile:
        row = []
        for s in range(segs + 1):
            a = tau * (s / segs)
            # Slight inward sag on roof mid-panels between the 20 wooden ribs
            scallop = 1.0 - (0.018 if 0.50 < vv < 0.90 else 0.0) * (0.5 - 0.5 * cos(s * pi))
            row.append(bm.verts.new((cos(a) * r * scallop, sin(a) * r * scallop, z)))
        rings.append((row, vv))
    for i in range(len(rings) - 1):
        r0, v0 = rings[i]
        r1, v1 = rings[i + 1]
        for s in range(segs):
            f = bm.faces.new((r0[s], r0[s + 1], r1[s + 1], r1[s]))
            f.smooth = True
            u0, u1 = s / segs, (s + 1) / segs
            for lp, uv_pt in zip(f.loops, ((u0, v0), (u1, v0), (u1, v1), (u0, v1))):
                lp[uv_l].uv = uv_pt
    me = bpy.data.meshes.new("CommanderDome")
    me.materials.append(m_canvas)
    bm.to_mesh(me)
    bm.free()
    dome = bpy.data.objects.new("CommanderDome", me)
    bpy.context.scene.collection.objects.link(dome)
    parts.append(dome)

    # Stepped dark-timber base curb skirting (grounds tent firmly on uneven soil)
    parts.append(make_cyl("BasePlinth", (0, 0, -0.35), 3.36, 1.35, m_bark, segs=20, r2=3.32))
    # 10 exterior perimeter timber posts + diagonal guy-ropes + ground stakes
    for i in range(10):
        a = tau * (i / 10.0) + pi / 10.0
        # Skip the post directly blocking the front doorway (+Y in Blender -> -Z in Unity when yaw=180? Wait:
        # axis_forward="-Z" maps Blender +Y -> Unity +Z; EnemyCommanderTent has yaw=180 so Unity -Z = Blender +Y!)
        if abs(a - pi * 0.5) < 0.34:
            continue
        px, py = cos(a) * 3.16, sin(a) * 3.16
        parts.append(make_cyl(f"WallPost_{i}", (px, py, 0.72), 0.075, 2.75, m_wood, segs=6))
        sx, sy = cos(a) * 4.55, sin(a) * 4.55
        parts.append(make_rod(f"GuyRope_{i}", (cos(a) * 3.24, sin(a) * 3.24, 1.98), (sx, sy, 0.06), 0.022, m_bark, segs=5))
        parts.append(make_cyl(f"Stake_{i}", (sx, sy, -0.05), 0.055, 0.55, m_wood, segs=5, rot=(sin(a) * 0.35, -cos(a) * 0.35, 0), r2=0.02))

    # Gilded eave cornice ring & apex lotus crown finial
    parts.append(make_cyl("CrownRing", (0, 0, 4.46), 0.34, 0.14, m_gold, segs=12, r2=0.22))
    bpy.ops.mesh.primitive_uv_sphere_add(segments=12, ring_count=8, radius=0.22, location=(0, 0, 4.72))
    orb = bpy.context.active_object
    orb.data.materials.append(m_gold)
    parts.append(orb)
    parts.append(make_cyl("FinialSpire", (0, 0, 5.22), 0.09, 0.78, m_gold, segs=8, r2=0.015))
    parts.append(make_cyl("FinialCollar", (0, 0, 4.92), 0.14, 0.06, m_iron, segs=8))

    # Front grand awning doorway (+Y = south when rotated 180 deg in Unity)
    parts.append(make_box("DoorRecess", (0.0, 2.98, 1.02), (1.72, 0.32, 2.15), m_curtain))
    for sx in (-0.92, 0.92):
        parts.append(make_cyl(f"DoorPost_{sx}", (sx, 3.22, 0.78), 0.10, 2.85, m_wood, segs=8))
        # Tied-back draped curtain flaps
        parts.append(make_cyl(f"Curtain_{sx}", (sx * 0.78, 3.16, 1.06), 0.24, 2.02, m_curtain, segs=6, rot=(0, sx * 0.10, 0), r2=0.14))
    parts.append(make_box("DoorLintel", (0.0, 3.24, 2.12), (2.25, 0.28, 0.22), m_wood))
    parts.append(make_box("DoorPlaque", (0.0, 3.39, 2.12), (1.18, 0.08, 0.28), m_gold))
    # Sloped entry porch canopy + 2 forward poles
    parts.append(make_box("PorchCanopy", (0.0, 3.72, 2.30), (2.45, 1.25, 0.10), m_canvas, rot=(-0.22, 0, 0)))
    for sx in (-1.05, 1.05):
        parts.append(make_cyl(f"PorchPole_{sx}", (sx, 4.22, 0.75), 0.085, 2.85, m_wood, segs=6))

    export_fbx(join_objs(parts, "MilitaryTent_Round"), "MilitaryTent_Round.fbx")


# ---------------------------------------------------------------------------
# 2. Upgraded TimberBridge with Stepped Gray-Stone Masonry Abutments
# ---------------------------------------------------------------------------

def build_timber_bridge() -> None:
    clear_scene()
    m_wood = get_mat("Mat_TimberWood", (0.36, 0.24, 0.14))
    m_bark = get_mat("Mat_PineBark", (0.26, 0.18, 0.12))
    m_rock = get_mat("Mat_CliffRock", (0.44, 0.41, 0.36))
    m_iron = get_mat("Mat_DarkIron", (0.20, 0.21, 0.24))
    parts = []
    rng = random.Random(99)

    length, width, arch_h, n_planks = 13.4, 6.8, 0.88, 28

    def deck_z(y: float) -> float:
        t = y / (length * 0.5)
        return max(0.0, (1.0 - t * t)) * arch_h + 0.08

    for sx in (-2.95, -1.45, 0.0, 1.45, 2.95):
        for i in range(6):
            y0, y1 = -length * 0.5 + (i / 6.0) * length, -length * 0.5 + ((i + 1) / 6.0) * length
            z0, z1 = deck_z(y0), deck_z(y1)
            pitch = math.atan2(z1 - z0, y1 - y0)
            parts.append(make_box("Stringer", (sx, (y0 + y1) * 0.5, (z0 + z1) * 0.5 - 0.18), (0.28, (y1 - y0) + 0.15, 0.32), m_bark, (pitch, 0, 0)))

    for i in range(n_planks):
        y = -length * 0.5 + ((i + 0.5) / n_planks) * length
        z = deck_z(y) + rng.uniform(-0.015, 0.015)
        pitch = math.atan2(deck_z(y + 0.2) - deck_z(y - 0.2), 0.4)
        parts.append(make_box("DeckPlank", (0, y, z), (width, (length / n_planks) - 0.05, 0.14), m_wood, (pitch, rng.uniform(-0.008, 0.008), 0)))

    for sx in (-width * 0.47, width * 0.47):
        for i in range(7):
            y = -length * 0.46 + (i / 6.0) * (length * 0.92)
            z = deck_z(y)
            is_end = i in (0, 6)
            parts.append(make_cyl("RailPost", (sx, y, z + (0.64 if is_end else 0.58)), 0.16 if is_end else 0.125, 1.52 if is_end else 1.38, m_bark, 8))
            if is_end:
                parts.append(make_box("PostCap", (sx, y, z + 1.42), (0.38, 0.38, 0.12), m_rock))
                parts.append(make_cyl("PostBand", (sx, y, z + 1.18), 0.175, 0.10, m_iron, 8))
            if i < 6:
                yn = -length * 0.46 + ((i + 1) / 6.0) * (length * 0.92)
                zn = deck_z(yn)
                pitch = math.atan2(zn - z, yn - y)
                parts.append(make_box("TopRail", (sx, (y + yn) * 0.5, (z + zn) * 0.5 + 1.05), (0.16, (yn - y) + 0.12, 0.14), m_wood, (pitch, 0, 0)))
                parts.append(make_box("MidRail", (sx, (y + yn) * 0.5, (z + zn) * 0.5 + 0.55), (0.12, (yn - y) + 0.12, 0.11), m_wood, (pitch, 0, 0)))

    # Stepped gray-stone masonry abutments (sunk deeply, zero stray flat orange corners!) + stone wing plinths
    for sy in (-1, 1):
        ay = sy * (length * 0.5 + 0.08)
        parts.append(make_box("AbutLower", (0, ay, -0.95), (width + 0.25, 1.45, 1.55), m_rock, uv_scale=0.5))
        parts.append(make_box("AbutCurb", (0, ay - sy * 0.15, -0.06), (width - 0.10, 0.85, 0.28), m_rock, uv_scale=0.6))
        for sx in (-width * 0.47, width * 0.47):
            parts.append(make_box("WingPlinth", (sx, sy * (length * 0.48), 0.02), (0.68, 0.82, 0.95), m_rock, uv_scale=0.7))
        for sx in (-2.7, 0.0, 2.7):
            parts.append(make_cyl("Piling", (sx, sy * 2.9, -0.85), 0.25, 3.0, m_bark, 8))
            parts.append(make_cyl("PilingBand", (sx, sy * 2.9, 0.22), 0.265, 0.10, m_iron, 8))

    export_fbx(join_objs(parts, "TimberBridge"), "TimberBridge.fbx")


# ---------------------------------------------------------------------------
# 3. Upgraded FireBrazier with Craggy Charcoal Mound
# ---------------------------------------------------------------------------

def build_fire_brazier() -> None:
    clear_scene()
    m_iron = get_mat("Mat_DarkIron", (0.18, 0.19, 0.22))
    m_ember = get_mat("Mat_Ember", (0.25, 0.08, 0.02))
    rng = random.Random(77)
    parts = [
        make_cyl("Bowl", (0, 0, 1.04), 0.24, 0.42, m_iron, segs=12, r2=0.54),
        make_cyl("BowlRim", (0, 0, 1.24), 0.56, 0.07, m_iron, segs=12, r2=0.57),
        make_cyl("BowlMidRing", (0, 0, 0.98), 0.36, 0.05, m_iron, segs=12, r2=0.38),
    ]
    for i in range(3):
        a = tau * i / 3.0
        parts.append(make_cyl(f"Leg_{i}", (cos(a) * 0.37, sin(a) * 0.37, 0.36), 0.062, 1.78, m_iron, 6, (sin(a) * 0.22, -cos(a) * 0.22, 0)))
        # Cross-brace ring connecting legs
        an = tau * ((i + 1) % 3) / 3.0
        parts.append(make_rod(f"Brace_{i}", (cos(a) * 0.32, sin(a) * 0.32, 0.52), (cos(an) * 0.32, sin(an) * 0.32, 0.52), 0.032, m_iron, 5))

    # Multi-chunk jagged charcoal pile instead of one flat orange dome
    for i in range(11):
        ang = rng.uniform(0, tau)
        dist = 0.0 if i == 0 else rng.uniform(0.10, 0.30)
        z = 1.25 if i < 3 else rng.uniform(1.20, 1.24)
        bpy.ops.mesh.primitive_ico_sphere_add(subdivisions=1, radius=rng.uniform(0.11, 0.18), location=(cos(ang) * dist, sin(ang) * dist, z))
        c = bpy.context.active_object
        c.scale = (rng.uniform(0.9, 1.35), rng.uniform(0.9, 1.35), rng.uniform(0.45, 0.72))
        c.rotation_euler = (rng.uniform(-0.4, 0.4), rng.uniform(-0.4, 0.4), rng.uniform(0, tau))
        bpy.ops.object.transform_apply(location=False, rotation=True, scale=True)
        c.data.materials.append(m_ember)
        parts.append(c)

    export_fbx(join_objs(parts, "FireBrazier"), "FireBrazier.fbx")


# ---------------------------------------------------------------------------
# 4. Detailed Camp Props: Crate, Barrel, Grain Sack, Weapon Rack, River Reeds
# ---------------------------------------------------------------------------

def build_camp_props() -> None:
    # A. Framed Military Supply Crate (1.0m cube)
    clear_scene()
    m_wood, m_bark, m_iron = get_mat("Mat_TimberWood"), get_mat("Mat_PineBark"), get_mat("Mat_DarkIron")
    parts = [make_box("Core", (0, 0, 0.46), (0.86, 0.86, 0.84), m_wood, uv_scale=1.2)]
    for sx in (-0.43, 0.43):
        for sy in (-0.43, 0.43):
            parts.append(make_box("Post", (sx, sy, 0.46), (0.11, 0.11, 0.92), m_bark, uv_scale=1.4))
            for sz in (0.04, 0.88):
                parts.append(make_box("CornerIron", (sx, sy, sz), (0.13, 0.13, 0.08), m_iron))
    for sz in (0.06, 0.86):
        for sy in (-0.44, 0.44):
            parts.append(make_box("RailX", (0, sy, sz), (0.94, 0.08, 0.10), m_bark, uv_scale=1.4))
        for sx in (-0.44, 0.44):
            parts.append(make_box("RailY", (sx, 0, sz), (0.08, 0.94, 0.10), m_bark, uv_scale=1.4))
    export_fbx(join_objs(parts, "SupplyCrate"), "SupplyCrate.fbx")

    # B. Hooped Oak Barrel (0.96m tall)
    clear_scene()
    m_wood, m_iron = get_mat("Mat_TimberWood"), get_mat("Mat_DarkIron")
    parts = [
        make_cyl("Bot", (0, 0, 0.24), 0.30, 0.48, m_wood, segs=12, r2=0.38),
        make_cyl("Top", (0, 0, 0.72), 0.38, 0.48, m_wood, segs=12, r2=0.30),
        make_cyl("Hoop1", (0, 0, 0.12), 0.33, 0.06, m_iron, segs=12),
        make_cyl("Hoop2", (0, 0, 0.48), 0.39, 0.06, m_iron, segs=12),
        make_cyl("Hoop3", (0, 0, 0.84), 0.33, 0.06, m_iron, segs=12),
    ]
    export_fbx(join_objs(parts, "SupplyBarrel"), "SupplyBarrel.fbx")

    # C. Plump Cinched Burlap Grain Sack
    clear_scene()
    m_sack, m_bark = get_mat("Mat_TentCanvas"), get_mat("Mat_PineBark")
    bpy.ops.mesh.primitive_uv_sphere_add(segments=12, ring_count=8, radius=0.36, location=(0, 0, 0.32))
    body = bpy.context.active_object
    body.scale = (1.05, 0.88, 1.02)
    bpy.ops.object.transform_apply(scale=True)
    body.data.materials.append(m_sack)
    parts = [
        body,
        make_cyl("Tie", (0, 0, 0.66), 0.11, 0.06, m_bark, segs=8),
        make_cyl("Flop", (0, 0, 0.76), 0.09, 0.16, m_sack, segs=8, r2=0.17),
    ]
    export_fbx(join_objs(parts, "GrainSack"), "GrainSack.fbx")

    # D. A-Frame Military Spear Rack (4 spears)
    clear_scene()
    m_wood, m_bark, m_iron = get_mat("Mat_TimberWood"), get_mat("Mat_PineBark"), get_mat("Mat_DarkIron")
    parts = []
    for sx in (-0.82, 0.82):
        parts.append(make_rod(f"LegF_{sx}", (sx, -0.34, -0.05), (sx, 0.0, 1.15), 0.055, m_bark, 6))
        parts.append(make_rod(f"LegB_{sx}", (sx, 0.34, -0.05), (sx, 0.0, 1.15), 0.055, m_bark, 6))
    parts.append(make_rod("BarTop", (-0.92, 0.0, 1.05), (0.92, 0.0, 1.05), 0.048, m_wood, 6))
    parts.append(make_rod("BarLow", (-0.90, 0.0, 0.32), (0.90, 0.0, 0.32), 0.045, m_wood, 6))
    for i in range(4):
        sp_x = -0.54 + i * 0.36
        parts.append(make_rod(f"Spear_{i}", (sp_x, 0.18, 0.0), (sp_x, -0.14, 2.25), 0.022, m_wood, 5))
        parts.append(make_cyl(f"Tip_{i}", (sp_x, -0.16, 2.40), 0.036, 0.34, m_iron, 4, rot=(-0.14, 0, 0), r2=0.003))
    export_fbx(join_objs(parts, "WeaponRack"), "WeaponRack.fbx")

    # E. Tall Swaying Creekside Reed Clump (vertex color R = height01)
    clear_scene()
    bm = bmesh.new()
    col_l = bm.loops.layers.color.new("Col")
    rng = random.Random(314)
    for i in range(12):
        ang = (i / 12.0) * tau + rng.uniform(-0.25, 0.25)
        dist = rng.uniform(0.0, 0.30)
        h = rng.uniform(0.85, 1.50)
        w = rng.uniform(0.022, 0.036)
        lean = rng.uniform(0.14, 0.34)
        bx, by = cos(ang) * dist, sin(ang) * dist
        dx, dy = cos(ang), sin(ang)
        px, py = -dy, dx
        v0 = bm.verts.new((bx - px * w, by - py * w, -0.05))
        v1 = bm.verts.new((bx + px * w, by + py * w, -0.05))
        v2 = bm.verts.new((bx + dx * lean * 0.4 - px * w * 0.6, by + dy * lean * 0.4 - py * w * 0.6, h * 0.52))
        v3 = bm.verts.new((bx + dx * lean * 0.4 + px * w * 0.6, by + dy * lean * 0.4 + py * w * 0.6, h * 0.52))
        v4 = bm.verts.new((bx + dx * lean, by + dy * lean, h))
        f1 = bm.faces.new((v0, v1, v3, v2))
        for lp, val in zip(f1.loops, (0.0, 0.0, 0.55, 0.55)):
            lp[col_l] = (val, val, val, 1.0)
        f2 = bm.faces.new((v2, v3, v4))
        for lp, val in zip(f2.loops, (0.55, 0.55, 1.0)):
            lp[col_l] = (val, val, val, 1.0)
    me = bpy.data.meshes.new("RiverReedClump")
    bm.to_mesh(me)
    bm.free()
    o = bpy.data.objects.new("RiverReedClump", me)
    bpy.context.scene.collection.objects.link(o)
    export_fbx(o, "RiverReedClump.fbx")


def main() -> None:
    clear_scene()
    generate_textures()
    build_commander_tent()
    build_timber_bridge()
    build_fire_brazier()
    build_camp_props()
    print("[Done] RiverMarch Battlefield 2.0 props & textures generated!")


if __name__ == "__main__":
    main()
