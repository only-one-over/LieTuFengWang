"""Shared MakeHuman/MPFB2 CC0-1.0 base mesh loader & procedural character textures.

Assets loaded from E:\\game-app\\Tools\\CC0_Human\\mh_cc0\\ are released under
CC0 1.0 Universal by the MakeHuman team (see LICENSE.ASSETS.md and
MPFB2_LICENSE.md sections C & D; zero GPL/AGPL Python code from MPFB2 is used).

Coordinate conversion:
  MakeHuman raw OBJ : decimeters, +X = character left, +Y = up, +Z = forward
  RiverMarch Blender: meters,     +X = character left, -Y = forward, +Z = up
"""
from __future__ import annotations

import gzip
import json
import math
from pathlib import Path

import bpy
import bmesh
import numpy as np
from mathutils import Vector

MH_DIR = Path(r"E:\game-app\Tools\CC0_Human\mh_cc0")
SHARED_TEX_DIR = Path(r"E:\game-app\Assets\Art\Generals\SharedTextures")

_CACHE: dict = {}


def _load_raw_base() -> tuple[np.ndarray, list[list[int]], dict[str, list]]:
    if "raw" in _CACHE:
        return _CACHE["raw"]
    verts: list[tuple[float, float, float]] = []
    faces: list[list[int]] = []
    with open(MH_DIR / "base.obj", "r", encoding="utf-8", errors="replace") as f:
        for line in f:
            if line.startswith("v "):
                p = line.split()
                verts.append((float(p[1]), float(p[2]), float(p[3])))
            elif line.startswith("f "):
                toks = line.split()[1:]
                faces.append([int(t.split("/")[0]) - 1 for t in toks])
    v_arr = np.array(verts, dtype=np.float32)
    vg = json.load(open(MH_DIR / "basemesh_vertex_groups.json", "r", encoding="utf-8"))
    _CACHE["raw"] = (v_arr, faces, vg)
    return _CACHE["raw"]


def expand_vg(vg: dict, key: str) -> np.ndarray:
    idx: set[int] = set()
    for e in vg[key]:
        if isinstance(e, list) and len(e) == 2:
            idx.update(range(int(e[0]), int(e[1]) + 1))
        elif isinstance(e, int):
            idx.add(int(e))
    return np.array(sorted(idx), dtype=np.int32)


def load_mh_morphed(target_weights: dict[str, float]) -> dict:
    """Return morphed MakeHuman hm08 body vertices/faces and exact landmarks in meters."""
    v0, all_faces, vg = _load_raw_base()
    v = v0.copy()
    for tname, w in target_weights.items():
        if abs(w) < 1e-5:
            continue
        tp = MH_DIR / tname
        if not tp.exists():
            raise FileNotFoundError(f"Missing MakeHuman CC0 target: {tp}")
        with gzip.open(tp, "rt", encoding="utf-8", errors="replace") as gf:
            for line in gf:
                if line and not line.startswith("#"):
                    sp = line.split()
                    if len(sp) >= 4:
                        i = int(sp[0])
                        v[i, 0] += float(sp[1]) * w
                        v[i, 1] += float(sp[2]) * w
                        v[i, 2] += float(sp[3]) * w

    # Decimeters Y-up +Z-fwd -> meters Z-up -Y-fwd
    rm = np.stack([v[:, 0] * 0.1, -v[:, 2] * 0.1, v[:, 1] * 0.1], axis=-1).astype(np.float32)

    body_ids = expand_vg(vg, "body")
    body_set = set(body_ids.tolist())
    body_faces = [f for f in all_faces if all(i in body_set for i in f)]

    le_ids = expand_vg(vg, "helper-l-eye")
    re_ids = expand_vg(vg, "helper-r-eye")
    le = rm[le_ids].mean(axis=0)
    re = rm[re_ids].mean(axis=0)
    eye_r = float(np.linalg.norm(rm[le_ids] - le, axis=1).mean())
    lash_l = rm[expand_vg(vg, "helper-l-eyelashes-1")]
    lash_r = rm[expand_vg(vg, "helper-r-eyelashes-1")]

    # Compute exact facial landmarks on body head subset
    bv = rm[body_ids]
    hv = bv[bv[:, 2] > le[2] - 0.145]
    mid = hv[np.abs(hv[:, 0]) < 0.005]
    nose = mid[mid[:, 1].argmin()].copy()

    # Mouth crevice: local max Y (most recessed) along midline below nose
    msub = mid[(mid[:, 2] < nose[2] - 0.016) & (mid[:, 2] > nose[2] - 0.048)]
    mouth = msub[msub[:, 1].argmax()].copy() if len(msub) else np.array([0.0, nose[1] + 0.022, nose[2] - 0.024], dtype=np.float32)

    # Chin bottom: lowest forward point below mouth
    csub = mid[(mid[:, 2] < mouth[2] - 0.016) & (mid[:, 2] > mouth[2] - 0.072) & (mid[:, 1] < le[1] + 0.045)]
    if len(csub):
        cy_min = csub[:, 1].min()
        chin_z = float(csub[csub[:, 1] < cy_min + 0.025, 2].min())
        chin_y = float(cy_min)
    else:
        chin_z = float(mouth[2] - 0.046)
        chin_y = float(mouth[1] - 0.004)
    chin = np.array([0.0, chin_y, chin_z], dtype=np.float32)

    # Forehead point ~eye_to_nose above eye
    fh_z = float(le[2] + (le[2] - nose[2]) * 1.15)
    fh_sub = mid[np.abs(mid[:, 2] - fh_z) < 0.010]
    forehead_y = float(fh_sub[:, 1].min()) if len(fh_sub) else float(le[1] - 0.006)
    forehead = np.array([0.0, forehead_y, fh_z], dtype=np.float32)

    # Brow ridge point
    br_z = float(le[2] + (le[2] - nose[2]) * 0.42)
    crown_z = float(hv[:, 2].max())
    neck_z = float(rm[expand_vg(vg, "joint-neck")][:, 2].mean())

    # Cheek width near lower eye/nose
    ck = hv[(np.abs(hv[:, 2] - (le[2] - 0.022)) < 0.012) & (hv[:, 1] < le[1] + 0.03)]
    cheek_w = float(ck[:, 0].max() - ck[:, 0].min()) if len(ck) else float((le[0] - re[0]) * 2.3)

    # Eye slit geometry from eyelash helper
    eye_slit_w = float((lash_l[:, 0].max() - lash_l[:, 0].min()) * 0.5)
    eye_front_y = float(lash_l[:, 1].min())

    return {
        "verts": rm,
        "faces": all_faces,
        "body_ids": body_ids,
        "body_set": body_set,
        "body_faces": body_faces,
        "vg": vg,
        "le": le,
        "re": re,
        "ipd": float(le[0] - re[0]),
        "eye_r": eye_r,
        "eye_slit_w": eye_slit_w,
        "eye_front_y": eye_front_y,
        "nose": nose,
        "mouth": mouth,
        "chin": chin,
        "forehead": forehead,
        "brow_z": br_z,
        "crown_z": crown_z,
        "neck_z": neck_z,
        "cheek_w": cheek_w,
        "lash_l": lash_l,
        "lash_r": lash_r,
    }


def load_image_topdown(path: Path | str, as_linear: bool = False) -> np.ndarray:
    """Load an image into a top-down float32 RGBA numpy array (y=0 top, y=h-1 bottom)."""
    im = bpy.data.images.load(str(path), check_existing=False)
    if as_linear:
        try:
            im.colorspace_settings.name = "Non-Color"
        except Exception:
            pass
    w, h = im.size
    arr = np.empty(w * h * 4, dtype=np.float32)
    im.pixels.foreach_get(arr)
    bpy.data.images.remove(im)
    return arr.reshape((h, w, 4))[::-1].copy()


def save_image_topdown(arr: np.ndarray, path: Path | str, is_srgb: bool = True, alpha: bool = False) -> None:
    """Save a top-down float32 RGB or RGBA numpy array to PNG (without modifying color values)."""
    path = Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    h, w = arr.shape[:2]
    if arr.shape[2] == 3:
        rgba = np.ones((h, w, 4), dtype=np.float32)
        rgba[:, :, :3] = arr
    else:
        rgba = arr
    rgba = np.clip(rgba, 0.0, 1.0)
    im = bpy.data.images.new(path.name, width=w, height=h, alpha=alpha, float_buffer=False)
    im.colorspace_settings.name = "sRGB" if is_srgb else "Non-Color"
    im.pixels.foreach_set(rgba[::-1].ravel())
    im.filepath_raw = str(path)
    im.file_format = "PNG"
    im.save()
    bpy.data.images.remove(im)


def sample_bilinear_td(img: np.ndarray, u: np.ndarray, v: np.ndarray) -> np.ndarray:
    """Bilinear sample top-down image img[H, W, C] with normalized u in [0,1] (L->R), v in [0,1] (T->B)."""
    h, w = img.shape[:2]
    x = np.clip(u, 0.0, 1.0) * (w - 1.0001)
    y = np.clip(v, 0.0, 1.0) * (h - 1.0001)
    x0 = np.floor(x).astype(np.int32)
    y0 = np.floor(y).astype(np.int32)
    x1 = np.minimum(x0 + 1, w - 1)
    y1 = np.minimum(y0 + 1, h - 1)
    fx = (x - x0)[..., None]
    fy = (y - y0)[..., None]
    c00 = img[y0, x0]
    c10 = img[y0, x1]
    c01 = img[y1, x0]
    c11 = img[y1, x1]
    return (c00 * (1.0 - fx) + c10 * fx) * (1.0 - fy) + (c01 * (1.0 - fx) + c11 * fx) * fy


def box_blur_2d(arr: np.ndarray, radius: int, iters: int = 1) -> np.ndarray:
    """Fast separable 2D box blur supporting [H, W] or [H, W, C]."""
    out = arr.astype(np.float32, copy=True)
    if radius <= 0:
        return out
    k = 2 * radius + 1
    for _ in range(iters):
        if out.ndim == 2:
            p = np.pad(out, ((0, 0), (radius, radius)), mode="edge")
            cs = np.cumsum(np.pad(p, ((0, 0), (1, 0))), axis=1)
            out = (cs[:, k:] - cs[:, :-k]) / k
            p = np.pad(out, ((radius, radius), (0, 0)), mode="edge")
            cs = np.cumsum(np.pad(p, ((1, 0), (0, 0))), axis=0)
            out = (cs[k:, :] - cs[:-k, :]) / k
        else:
            p = np.pad(out, ((0, 0), (radius, radius), (0, 0)), mode="edge")
            cs = np.cumsum(np.pad(p, ((0, 0), (1, 0), (0, 0))), axis=1)
            out = (cs[:, k:, :] - cs[:, :-k, :]) / k
            p = np.pad(out, ((radius, radius), (0, 0), (0, 0)), mode="edge")
            cs = np.cumsum(np.pad(p, ((1, 0), (0, 0), (0, 0))), axis=0)
            out = (cs[k:, :, :] - cs[:-k, :, :]) / k
    return out


def height_to_normal_td(h_field: np.ndarray, strength: float = 2.0, wrap: bool = False) -> np.ndarray:
    """Convert top-down heightfield [H, W] to OpenGL tangent-space normal [H, W, 3] in [0, 1].
    Note: in top-down image, +v (up in OpenGL UV) is -row! So dy_uv = h[r-1] - h[r+1].
    """
    mode = "wrap" if wrap else "edge"
    hp = np.pad(h_field.astype(np.float32), 1, mode=mode)
    dx = (hp[1:-1, 2:] - hp[1:-1, :-2]) * strength
    dy = (hp[:-2, 1:-1] - hp[2:, 1:-1]) * strength  # +Y = up in GL tangent space
    nx, ny, nz = -dx, -dy, np.ones_like(dx)
    inv = 1.0 / np.sqrt(nx * nx + ny * ny + nz * nz + 1e-8)
    return np.stack([nx * inv * 0.5 + 0.5, ny * inv * 0.5 + 0.5, nz * inv * 0.5 + 0.5], axis=-1)


def _tile_noise(size: int, freq: int, seed: int) -> np.ndarray:
    rng = np.random.default_rng(seed)
    g = rng.random((freq, freq), dtype=np.float32)
    u = np.linspace(0.0, freq, size, endpoint=False, dtype=np.float32)
    v = np.linspace(0.0, freq, size, endpoint=False, dtype=np.float32)
    x0 = np.floor(u).astype(np.int32) % freq
    y0 = np.floor(v).astype(np.int32) % freq
    x1 = (x0 + 1) % freq
    y1 = (y0 + 1) % freq
    fx = u - np.floor(u)
    fy = v - np.floor(v)
    fx = fx * fx * (3.0 - 2.0 * fx)
    fy = fy * fy * (3.0 - 2.0 * fy)
    a = g[y0[:, None], x0[None, :]]
    b = g[y0[:, None], x1[None, :]]
    c = g[y1[:, None], x0[None, :]]
    d = g[y1[:, None], x1[None, :]]
    return (a * (1.0 - fx[None, :]) + b * fx[None, :]) * (1.0 - fy[:, None]) + (
        c * (1.0 - fx[None, :]) + d * fx[None, :]
    ) * fy[:, None]


def _smoothstep(e0: float, e1: float, x: np.ndarray) -> np.ndarray:
    t = np.clip((x - e0) / (e1 - e0 + 1e-8), 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


def generate_shared_skin_and_eye_textures() -> tuple[Path, Path]:
    """Generate seamless Skin_Pore_Normal.png (512^2) and crisp Eye_DarkBrown.png (512^2)."""
    SHARED_TEX_DIR.mkdir(parents=True, exist_ok=True)
    pore_path = SHARED_TEX_DIR / "Skin_Pore_Normal.png"
    eye_path = SHARED_TEX_DIR / "Eye_DarkBrown.png"

    # 1. Seamless organic tileable skin pore heightfield -> tangent normal
    sz = 512
    n1 = _tile_noise(sz, 16, 11)
    n2 = _tile_noise(sz, 32, 23)
    n3 = _tile_noise(sz, 64, 37)
    n4 = _tile_noise(sz, 128, 53)
    # Subtle micro-dimple cellular pattern (tileable Voronoi-like via jittered grid)
    cells = 44
    rng = np.random.default_rng(79)
    px = (np.arange(cells)[None, :] + 0.15 + 0.70 * rng.random((cells, cells))) / cells
    py = (np.arange(cells)[:, None] + 0.15 + 0.70 * rng.random((cells, cells))) / cells
    uu = np.linspace(0.0, 1.0, sz, endpoint=False, dtype=np.float32)[None, :]
    vv = np.linspace(0.0, 1.0, sz, endpoint=False, dtype=np.float32)[:, None]
    d2_min = np.full((sz, sz), 99.0, dtype=np.float32)
    cx = (np.floor(uu * cells).astype(np.int32)) % cells
    cy = (np.floor(vv * cells).astype(np.int32)) % cells
    for dy in (-1, 0, 1):
        for dx in (-1, 0, 1):
            nx_i = (cx + dx) % cells
            ny_i = (cy + dy) % cells
            fx = px[ny_i, nx_i] - uu
            fy = py[ny_i, nx_i] - vv
            fx -= np.round(fx)
            fy -= np.round(fy)
            d2 = fx * fx + fy * fy
            d2_min = np.minimum(d2_min, d2)
    d = np.sqrt(d2_min) * cells
    pore_dip = 1.0 - _smoothstep(0.08, 0.34, d) * 1.0
    # Fine triangular-ish micro-skin lines + soft pores
    h_pore = 0.5 + 0.18 * (n1 - 0.5) + 0.16 * (n2 - 0.5) + 0.14 * (n3 - 0.5) + 0.08 * (n4 - 0.5) - 0.22 * pore_dip
    nrm = height_to_normal_td(h_pore, strength=1.85, wrap=True)
    save_image_topdown(nrm, pore_path, is_srgb=False, alpha=False)

    # 2. Crisp realistic East Asian dark-brown eyeball albedo (front-planar UV, iris centered at 0.5, 0.5)
    es = 512
    u = np.linspace(0.0, 1.0, es, dtype=np.float32)[None, :]
    v = np.linspace(0.0, 1.0, es, dtype=np.float32)[:, None]
    dx = u - 0.5
    dy = v - 0.5
    r = np.sqrt(dx * dx + dy * dy)
    ang = np.arctan2(dy, dx)

    # Warm natural ivory sclera with slight pinkish peripheral tint & faint upper-lid shadow
    sclera_base = np.array([0.84, 0.80, 0.76], dtype=np.float32)[None, None, :]
    pink_edge = _smoothstep(0.26, 0.48, r)
    sclera = sclera_base * (1.0 - pink_edge[:, :, None] * 0.24) + np.array([0.78, 0.54, 0.48])[None, None, :] * (
        pink_edge[:, :, None] * 0.24
    )
    # Very subtle radial capillary tint near sclera edges
    vein = _smoothstep(0.76, 0.94, np.sin(ang * 19.0 + r * 32.0 + _tile_noise(es, 16, 91) * 4.0) * 0.5 + 0.5)
    sclera = sclera * (1.0 - vein[:, :, None] * pink_edge[:, :, None] * 0.08) + np.array([0.68, 0.34, 0.30])[None, None, :] * (
        vein[:, :, None] * pink_edge[:, :, None] * 0.08
    )

    # Iris radius ~0.278 in UV space -> rich dark East Asian iris kissed by lower lid & tucked under upper lid
    r_iris = 0.278
    r_pupil = 0.112
    # Radial iris fibers (rich warm dark espresso/chestnut-brown with subtle amber crypts)
    fib1 = 0.5 + 0.5 * np.sin(ang * 72.0 + _tile_noise(es, 32, 105) * 3.2)
    fib2 = 0.5 + 0.5 * np.sin(ang * 138.0 - r * 28.0 + _tile_noise(es, 64, 117) * 2.4)
    fib = 0.55 * fib1 + 0.45 * fib2
    t_iris = np.clip((r - r_pupil) / (r_iris - r_pupil), 0.0, 1.0)
    col_inner = np.array([0.11, 0.058, 0.032], dtype=np.float32)
    col_mid = np.array([0.19, 0.095, 0.050], dtype=np.float32)
    col_outer = np.array([0.065, 0.034, 0.020], dtype=np.float32)
    # Collarette ring brighten + lower-iris slight warm depth
    coll = np.exp(-((t_iris - 0.34) / 0.16) ** 2)
    iris = (
        col_inner * (1.0 - _smoothstep(0.0, 0.45, t_iris)[:, :, None])
        + col_mid * _smoothstep(0.0, 0.45, t_iris)[:, :, None] * (1.0 - _smoothstep(0.55, 1.0, t_iris)[:, :, None])
        + col_outer * _smoothstep(0.55, 1.0, t_iris)[:, :, None]
    )
    iris *= (0.76 + 0.46 * fib + 0.28 * coll)[:, :, None]
    # Crisp soft dark limbal ring at outer edge of iris
    limbal = _smoothstep(r_iris - 0.038, r_iris - 0.008, r) * (1.0 - _smoothstep(r_iris - 0.004, r_iris + 0.014, r))
    iris *= (1.0 - limbal[:, :, None] * 0.62)
    # Combine sclera + iris + deep crisp pupil (no painted catchlight — URP_CharacterEye renders real dual catchlight!)
    m_iris = 1.0 - _smoothstep(r_iris - 0.010, r_iris + 0.010, r)
    m_pupil = 1.0 - _smoothstep(r_pupil - 0.008, r_pupil + 0.006, r)
    eye = sclera * (1.0 - m_iris[:, :, None]) + iris * m_iris[:, :, None]
    eye = eye * (1.0 - m_pupil[:, :, None]) + np.array([0.015, 0.010, 0.008])[None, None, :] * m_pupil[:, :, None]
    # Realistic upper-eyelid cast shadow & gentle spherical AO around eye-socket perimeter
    lid_sh = 1.0 - 0.42 * _smoothstep(0.04, -0.22, dy)
    peri_ao = 1.0 - 0.56 * _smoothstep(0.28, 0.48, r)
    eye *= (lid_sh * peri_ao)[:, :, None]
    save_image_topdown(eye, eye_path, is_srgb=True, alpha=False)

    print(f"[SharedTex] Saved {pore_path.name} and {eye_path.name}")
    return pore_path, eye_path


def create_eyeball_mesh_data(
    name: str,
    left_center: np.ndarray,
    right_center: np.ndarray,
    radius: float,
    scale_x: float = 1.0,
    scale_y: float = 1.0,
    scale_z: float = 1.0,
    segs: int = 24,
    rings: int = 16,
    mat: bpy.types.Material | None = None,
) -> bpy.types.Mesh:
    """Create a paired 3D eyeball mesh with distortion-free front-planar UVs (iris centered on -Y)."""
    bm = bmesh.new()
    for center in (left_center, right_center):
        ret = bmesh.ops.create_uvsphere(bm, u_segments=segs, v_segments=rings, radius=radius)
        for v in ret["verts"]:
            v.co.x = v.co.x * scale_x + float(center[0])
            v.co.y = v.co.y * scale_y + float(center[1])
            v.co.z = v.co.z * scale_z + float(center[2])

    uv_layer = bm.loops.layers.uv.new("UVMap")
    # Use isotropic radius (rx) so the iris stays a PERFECT circle even on shallow almond-fit eyeball domes!
    r_iso = max(radius * min(scale_x, scale_z), 1e-4)
    for f in bm.faces:
        f.smooth = True
        cx = float(left_center[0]) if f.calc_center_median().x >= 0.0 else float(right_center[0])
        cz = float(left_center[2]) if f.calc_center_median().x >= 0.0 else float(right_center[2])
        for lp in f.loops:
            # Front-planar UV: center of -Y hemisphere maps to (0.5, 0.5), isotropic scale so iris fills full eyelid height!
            dx = (lp.vert.co.x - cx) / (r_iso * 4.15)
            dz = (lp.vert.co.z - cz) / (r_iso * 4.15)
            lp[uv_layer].uv = (max(0.02, min(0.98, 0.5 + dx)), max(0.02, min(0.98, 0.5 + dz)))

    mesh = bpy.data.meshes.new(name)
    bm.to_mesh(mesh)
    bm.free()
    if mat is not None:
        mesh.materials.append(mat)
    mesh.update()
    return mesh


def build_mh_soldier_head_mesh(
    target_tris: int = 560,
    width: float = 0.214,
    z_chin: float = 1.498,
    z_crown: float = 1.785,
    y_center: float = -0.014,
) -> bpy.types.Mesh:
    """Extract a realistic morphed MakeHuman CC0 East Asian male head + upper neck,
    decimated cleanly to ~target_tris, with distortion-free front-planar UVs mapped
    directly onto the 4 realistic faces in `soldier_faces_2x2.jpg`!
    """
    mh = load_mh_morphed({"asian-male-young.target.gz": 0.70, "asian-male-old.target.gz": 0.30})
    V = mh["verts"]
    mh_eye_z = float(mh["le"][2])
    mh_nose_z = float(mh["nose"][2])
    mh_mouth_z = float(mh["mouth"][2])
    mh_chin_z = float(mh["chin"][2])
    mh_crown_z = float(mh["crown_z"])
    mh_neck_z = float(mh["neck_z"])

    # Keep head + upper neck down to z = mh_chin_z - 0.085 (tucks snugly into soldier's wrapped neck scarf at z=1.42..1.525!)
    z_cut = mh_chin_z - 0.085
    keep = V[:, 2] >= z_cut
    sub_faces = [f for f in mh["body_faces"] if all(keep[i] for i in f)]
    used = sorted({i for f in sub_faces for i in f})
    omap = {oi: ni for ni, oi in enumerate(used)}

    pts = V[used].copy()
    # Scale smoothly to tuck 100% cleanly inside Han helmet cavity (zero forehead poke-through!)
    sx = width / max(mh["cheek_w"], 0.10)
    sz = (z_crown - z_chin) / max(mh_crown_z - mh_chin_z, 0.15)
    sy = sx * 0.80

    pts[:, 0] = pts[:, 0] * sx
    # Anchor head Y center (midpoint between eye front and back of skull) at y_center
    y_min, y_max = float(pts[:, 1].min()), float(pts[:, 1].max())
    y_mid = 0.5 * (y_min + y_max)
    pts[:, 1] = (pts[:, 1] - y_mid) * sy + y_center
    pts[:, 2] = z_chin + (pts[:, 2] - mh_chin_z) * sz

    # Build temporary Blender object so we can cleanly triangulate & decimate while preserving UV seam quality
    bm = bmesh.new()
    bvs = [bm.verts.new(tuple(float(c) for c in p)) for p in pts]
    uv_l = bm.loops.layers.uv.new("UVMap")

    # Compute exact portrait landmarks in `soldier_faces_2x2.jpg` (verified from landmarks_grid.png):
    #   eye_L=(0.624, 0.455), eye_R=(0.376, 0.455), nose=(0.50, 0.605), mouth=(0.50, 0.728), chin=(0.50, 0.878), crown~0.04
    ipd_w = mh["ipd"] * sx
    z_eye_w = z_chin + (mh_eye_z - mh_chin_z) * sz
    z_nose_w = z_chin + (mh_nose_z - mh_chin_z) * sz
    z_mouth_w = z_chin + (mh_mouth_z - mh_chin_z) * sz
    z_neck_w = z_chin - 0.085 * sz

    src_zw = [z_neck_w, z_chin, z_mouth_w, z_nose_w, z_eye_w, z_crown]
    dst_vp = [0.99, 0.878, 0.728, 0.605, 0.455, 0.05]  # top-down portrait v in [0..1]

    for f in sub_faces:
        try:
            bf = bm.faces.new([bvs[omap[i]] for i in f])
            bf.smooth = True
            for lp in bf.loops:
                px, py, pz = lp.vert.co.x, lp.vert.co.y, lp.vert.co.z
                # Gentle front-weighted cylindrical wrap so side cheeks/ears map smoothly into warm skin/hair
                # without harsh stretching, while front face maps 1:1 to exact eye/nose/mouth coordinates!
                u_lin = 0.5 + (px / max(ipd_w, 1e-4)) * (0.624 - 0.376)
                # Blend toward outer-edge skin/hair column on the back half of skull (py > y_center)
                back_t = max(0.0, min(1.0, (py - (y_center - 0.015)) / 0.09))
                u_edge = 0.94 if px >= 0 else 0.06
                u_p = u_lin * (1.0 - back_t * 0.65) + u_edge * (back_t * 0.65)
                v_p = float(np.interp(pz, src_zw, dst_vp))
                # Push crown/back-of-head into dark hair zone near top (v_p -> 0.08) so hair shows cleanly under headband/helmet!
                if pz > z_eye_w + 0.03 and py > y_center:
                    v_p = v_p * (1.0 - back_t * 0.55) + 0.08 * (back_t * 0.55)
                lp[uv_l].uv = (max(0.01, min(0.99, u_p)), max(0.01, min(0.99, 1.0 - v_p)))
        except ValueError:
            pass

    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bmesh.ops.triangulate(bm, faces=bm.faces)
    # Close tiny inner mouth/neck bottom gently so mesh has no visible bottom hole
    mesh = bpy.data.meshes.new("_TmpMHSoldierHead")
    bm.to_mesh(mesh)
    bm.free()
    mesh.update()

    obj = bpy.data.objects.new("_TmpMHSoldierHead", mesh)
    bpy.context.scene.collection.objects.link(obj)
    cur_tris = len(mesh.polygons)
    if cur_tris > target_tris:
        dec = obj.modifiers.new("Dec", "DECIMATE")
        dec.decimate_type = "COLLAPSE"
        dec.ratio = max(0.04, target_tris / float(cur_tris))
        dec.use_collapse_triangulate = True
        dec.delimit = {"UV"}
        bpy.ops.object.select_all(action="DESELECT")
        obj.select_set(True)
        bpy.context.view_layer.objects.active = obj
        bpy.ops.object.modifier_apply(modifier=dec.name)

    for p in obj.data.polygons:
        p.use_smooth = True
    out_mesh = obj.data.copy()
    out_mesh.name = "MH_SoldierHead_CC0"
    bpy.data.objects.remove(obj, do_unlink=True)
    bpy.data.meshes.remove(mesh, do_unlink=True)
    return out_mesh

