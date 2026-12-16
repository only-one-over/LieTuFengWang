"""End-to-End AI 3D Reconstruction -> Blender Retopo -> 4-View 2048^2 Projection
-> Normal / AO / ORM Baking -> Shared 27-Bone Skeleton Binding Showcase.

Uses existing project assets:
- Concept 4-view turnaround: asset_tool/reconstruction/views.png
- AI 3D reconstruction high-poly: asset_tool/reconstruction/single_clean.ply (49,908 tris)
- Shared 27-bone skeleton & 5 clips: asset_tool/rigged_generals.py (RiverMarch_Rig)

Run from project root:
    .\\.asset-env\\Scripts\\python.exe -B .\\asset_tool\\ai_retopo_pipeline.py
"""
from __future__ import annotations

import json
import math
import sys
from math import pi, sqrt
from pathlib import Path

import bpy
import numpy as np
from mathutils import Matrix, Vector
from mathutils.bvhtree import BVHTree

ROOT = Path(__file__).resolve().parent
sys.path.insert(0, str(ROOT))
from rigged_generals import (
    BONE_POS,
    CLIPS,
    bake_shared_animations,
    build_han_shuo,
    build_weapon_dadao,
    create_shared_rig,
    make_display_copy,
    setup_studio,
)

RECON = ROOT / "reconstruction"
OUT = ROOT / "output" / "ai_retopo_pipeline"


# ---------------------------------------------------------------------------
# 1. Load & Normalize High-Poly AI Mesh (single_clean.ply)
# ---------------------------------------------------------------------------
def load_highpoly(target_height: float = 2.04) -> bpy.types.Object:
    bpy.ops.wm.ply_import(filepath=str(RECON / "single_clean.ply"))
    obj = bpy.context.active_object
    obj.name = "HanShuo_HighPoly"
    mesh = obj.data
    # Align facing -Y (front), +Z up, +X character left
    mesh.transform(Matrix.Rotation(-pi / 2.0, 4, "Z"))
    mesh.update()

    pts = np.array([v.co for v in mesh.vertices], dtype=np.float64)
    z_min, z_max = pts[:, 2].min(), pts[:, 2].max()
    scale = target_height / (z_max - z_min)
    # Center X/Y on torso/body (z below plume) so symmetry is exact
    body_mask = pts[:, 2] < (z_min + (z_max - z_min) * 0.78)
    cx = float(0.5 * (pts[body_mask, 0].min() + pts[body_mask, 0].max()))
    cy = float(np.median(pts[body_mask, 1]))
    mesh.transform(Matrix.Scale(scale, 4) @ Matrix.Translation((-cx, -cy, -z_min)))
    mesh.update()

    # Smooth Marching Cubes stair-stepping slightly while preserving ridges
    mod = obj.modifiers.new("SmoothMC", "SMOOTH")
    mod.factor = 0.42
    mod.iterations = 2
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.modifier_apply(modifier=mod.name)

    for poly in mesh.polygons:
        poly.use_smooth = True
    mesh.update()
    return obj


# ---------------------------------------------------------------------------
# 2. Retopology + Clean UV Unwrap
# ---------------------------------------------------------------------------
def build_retopo_lowpoly(high_obj: bpy.types.Object, target_tris: int, name: str) -> bpy.types.Object:
    low = high_obj.copy()
    low.data = high_obj.data.copy()
    low.name = name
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

    # Clean non-overlapping UV layout for 2048^2 baking
    bpy.ops.object.mode_set(mode="EDIT")
    bpy.ops.mesh.select_all(action="SELECT")
    bpy.ops.uv.smart_project(angle_limit=math.radians(52.0), island_margin=0.008)
    bpy.ops.object.mode_set(mode="OBJECT")

    for poly in low.data.polygons:
        poly.use_smooth = True
    low.data.update()
    return low


# ---------------------------------------------------------------------------
# 3. Cycles Baking Helpers (Position, Normal, VCol, Tangent Normal, AO)
# ---------------------------------------------------------------------------
def _prep_cycles_bake(scene: bpy.types.Scene, samples: int = 4) -> None:
    scene.render.engine = "CYCLES"
    scene.cycles.device = "CPU"
    scene.cycles.samples = samples
    scene.cycles.use_denoising = False
    scene.render.bake.margin = 10
    scene.render.bake.use_clear = True


def _make_target_img(name: str, res: int, is_float: bool = False, non_color: bool = False) -> bpy.types.Image:
    old = bpy.data.images.get(name)
    if old:
        bpy.data.images.remove(old)
    img = bpy.data.images.new(name, width=res, height=res, alpha=False, float_buffer=is_float)
    if non_color:
        img.colorspace_settings.name = "Non-Color"
    return img


def _bake_emit_field(obj: bpy.types.Object, node_builder, res: int, img_name: str,
                     source_obj: bpy.types.Object | None = None, is_float: bool = True) -> np.ndarray:
    """Bake any Cycles shader output into a UV-space numpy array (H, W, 4)."""
    scene = bpy.context.scene
    _prep_cycles_bake(scene, samples=1)
    prev_hidden = {o: o.hide_render for o in scene.objects}
    for o in scene.objects:
        o.hide_render = o not in (obj, source_obj)

    img = _make_target_img(img_name, res, is_float=is_float, non_color=is_float)
    # Attach temporary bake material to target (and source if selected-to-active)
    mat_t = bpy.data.materials.new("_bake_target")
    mat_t.use_nodes = True
    nt = mat_t.node_tree
    nt.nodes.clear()
    out_n = nt.nodes.new("ShaderNodeOutputMaterial")
    emit_n = nt.nodes.new("ShaderNodeEmission")
    tex_n = nt.nodes.new("ShaderNodeTexImage")
    tex_n.image = img
    tex_n.select = True
    nt.nodes.active = tex_n
    if source_obj is None:
        src_socket = node_builder(nt)
        nt.links.new(src_socket, emit_n.inputs["Color"])
    nt.links.new(emit_n.outputs["Emission"], out_n.inputs["Surface"])

    old_t_mats = list(obj.data.materials)
    obj.data.materials.clear()
    obj.data.materials.append(mat_t)

    old_s_mats = None
    mat_s = None
    if source_obj is not None:
        mat_s = bpy.data.materials.new("_bake_src")
        mat_s.use_nodes = True
        ns = mat_s.node_tree
        ns.nodes.clear()
        s_out = ns.nodes.new("ShaderNodeOutputMaterial")
        s_emit = ns.nodes.new("ShaderNodeEmission")
        src_socket = node_builder(ns)
        ns.links.new(src_socket, s_emit.inputs["Color"])
        ns.links.new(s_emit.outputs["Emission"], s_out.inputs["Surface"])
        old_s_mats = list(source_obj.data.materials)
        source_obj.data.materials.clear()
        source_obj.data.materials.append(mat_s)

    bpy.ops.object.select_all(action="DESELECT")
    if source_obj is not None:
        source_obj.select_set(True)
        obj.select_set(True)
        bpy.context.view_layer.objects.active = obj
        scene.render.bake.use_selected_to_active = True
        scene.render.bake.cage_extrusion = 0.04
        scene.render.bake.max_ray_distance = 0.12
    else:
        obj.select_set(True)
        bpy.context.view_layer.objects.active = obj
        scene.render.bake.use_selected_to_active = False

    bpy.ops.object.bake(type="EMIT")

    arr = np.empty(res * res * 4, dtype=np.float32)
    img.pixels.foreach_get(arr)
    arr = arr.reshape(res, res, 4)

    # Restore materials & cleanup
    obj.data.materials.clear()
    for m in old_t_mats:
        obj.data.materials.append(m)
    if source_obj is not None and old_s_mats is not None:
        source_obj.data.materials.clear()
        for m in old_s_mats:
            source_obj.data.materials.append(m)
    bpy.data.materials.remove(mat_t)
    if mat_s:
        bpy.data.materials.remove(mat_s)
    bpy.data.images.remove(img)
    for o, h in prev_hidden.items():
        o.hide_render = h
    return arr


def bake_normal_and_ao(high_obj: bpy.types.Object, low_obj: bpy.types.Object, res: int) -> tuple[bpy.types.Image, bpy.types.Image]:
    """Bake real Cycles Tangent-Space Normal Map (high->low) + clean Ambient Occlusion map."""
    scene = bpy.context.scene
    normal_img = _make_target_img(f"HanShuo_Normal_{res}", res, is_float=False, non_color=True)
    ao_img = _make_target_img(f"HanShuo_AO_{res}", res, is_float=False, non_color=True)

    # Isolate high_obj & low_obj so no other mesh at origin casts bogus AO self-shadowing!
    prev_hidden = {o: o.hide_render for o in scene.objects}
    for o in scene.objects:
        o.hide_render = o not in (high_obj, low_obj)

    mat = bpy.data.materials.new("_bake_holder")
    mat.use_nodes = True
    nt = mat.node_tree
    tex_n = nt.nodes.new("ShaderNodeTexImage")
    tex_n.select = True
    nt.nodes.active = tex_n

    low_obj.data.materials.clear()
    low_obj.data.materials.append(mat)

    # 1. High -> Low Tangent-Space Normal Map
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

    # 2. Clean Ambient Occlusion baked directly on low_obj (zero high/low z-fighting mottling!)
    high_obj.hide_render = True
    _prep_cycles_bake(scene, samples=24)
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


# ---------------------------------------------------------------------------
# 4. 4-View Orthographic HD Texture Projection (views.png -> 2048^2 UV)
# ---------------------------------------------------------------------------
def _sample_bilinear(img_arr: np.ndarray, u_px: np.ndarray, v_px: np.ndarray) -> np.ndarray:
    """Vectorized bilinear sampling on (H, W, 4) array; returns (N, 4) with alpha=0 out of bounds."""
    h, w, _ = img_arr.shape
    valid = (u_px >= 0.0) & (u_px <= w - 1.001) & (v_px >= 0.0) & (v_px <= h - 1.001)
    uc = np.clip(u_px, 0.0, w - 1.001)
    vc = np.clip(v_px, 0.0, h - 1.001)
    x0 = np.floor(uc).astype(np.int32)
    y0 = np.floor(vc).astype(np.int32)
    x1 = np.minimum(x0 + 1, w - 1)
    y1 = np.minimum(y0 + 1, h - 1)
    fx = (uc - x0)[..., None]
    fy = (vc - y0)[..., None]
    c00 = img_arr[y0, x0]
    c10 = img_arr[y0, x1]
    c01 = img_arr[y1, x0]
    c11 = img_arr[y1, x1]
    out = (c00 * (1 - fx) + c10 * fx) * (1 - fy) + (c01 * (1 - fx) + c11 * fx) * fy
    out[~valid, 3] = 0.0
    return out


def project_four_views_to_uv(
    high_obj: bpy.types.Object,
    low_obj: bpy.types.Object,
    ao_img: bpy.types.Image,
    res: int = 2048,
) -> tuple[bpy.types.Image, bpy.types.Image]:
    """Project crisp 4-view concept sheet (views.png) onto UV texture + synthesize ORM PBR map."""
    # Bake exact UV-space world position, world normal, and fallback high-poly vertex color
    pos_map = _bake_emit_field(low_obj, lambda nt: nt.nodes.new("ShaderNodeNewGeometry").outputs["Position"], res, "_pos")
    nrm_map = _bake_emit_field(low_obj, lambda nt: nt.nodes.new("ShaderNodeNewGeometry").outputs["Normal"], res, "_nrm")

    def _vcol_node(nt):
        vc = nt.nodes.new("ShaderNodeVertexColor")
        vc.layer_name = high_obj.data.color_attributes[0].name
        return vc.outputs["Color"]

    vcol_linear = _bake_emit_field(low_obj, _vcol_node, res, "_vcol", source_obj=high_obj, is_float=True)
    # Convert linear baked vertex color to sRGB for blending with sRGB views.png
    vcol_srgb = np.where(
        vcol_linear[..., :3] <= 0.0031308,
        vcol_linear[..., :3] * 12.92,
        1.055 * np.power(np.clip(vcol_linear[..., :3], 0.0, 1.0), 1.0 / 2.4) - 0.055,
    )

    # Load views.png in raw sRGB (Non-Color bypasses automatic linearization so bytes stay exact sRGB)
    v_img = bpy.data.images.load(str((RECON / "views.png").resolve()))
    v_img.colorspace_settings.name = "Non-Color"
    vw, vh = v_img.size
    v_px = np.empty(vw * vh * 4, dtype=np.float32)
    v_img.pixels.foreach_get(v_px)
    v_px = v_px.reshape(vh, vw, 4)[::-1].copy()  # row 0 = top of image
    bpy.data.images.remove(v_img)

    # Exact foreground bounding boxes & horizontal body centers measured from views.png:
    # View 0 (Front, -Y): x=19..498, y=16..867 (h=851), body center x ≈ 266
    # View 1 (Left +X):   x=530..884, y=16..867 (h=851), center x ≈ 700
    # View 2 (Back +Y):   x=906..1395, y=16..866 (h=850), body center x ≈ 1146
    # View 3 (Right -X):  x=1436..1736, y=16..867 (h=851), center x ≈ 1586
    pts = np.array([v.co for v in high_obj.data.vertices], dtype=np.float32)
    z_max = float(pts[:, 2].max())  # ~2.04
    body_pts = pts[pts[:, 2] < z_max * 0.78]
    body_w = float(body_pts[:, 0].max() - body_pts[:, 0].min())  # ~1.15
    body_d = float(body_pts[:, 1].max() - body_pts[:, 1].min())  # ~0.78

    # Compute exact torso pixel centers inside views.png (excluding the asymmetric top plume!)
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
    scale_x0 = bw0 / body_w
    scale_x2 = bw2 / body_w
    scale_y1 = bw1 / body_d
    scale_y3 = bw3 / body_d

    # Build BVH on high-poly to do real visibility raycasts (prevents projecting front face onto back/armpits!)
    deps = bpy.context.evaluated_depsgraph_get()
    bvh = BVHTree.FromObject(high_obj, deps)

    px = pos_map[..., 0]
    py = pos_map[..., 1]
    pz = pos_map[..., 2]
    nx = nrm_map[..., 0]
    ny = nrm_map[..., 1]
    nz = nrm_map[..., 2]
    nlen = np.sqrt(nx * nx + ny * ny + nz * nz)
    valid_uv = nlen > 0.1
    nx = np.where(valid_uv, nx / np.maximum(nlen, 1e-6), 0.0)
    ny = np.where(valid_uv, ny / np.maximum(nlen, 1e-6), 0.0)
    nz = np.where(valid_uv, nz / np.maximum(nlen, 1e-6), 0.0)

    # Downsampled visibility raycast grid (256x256 -> upsampled to res) keeps runtime < 1s!
    vis_res = 256
    step = res // vis_res
    pos_sub = pos_map[step // 2 :: step, step // 2 :: step, :3]
    nrm_sub = np.stack([nx[step // 2 :: step, step // 2 :: step],
                        ny[step // 2 :: step, step // 2 :: step],
                        nz[step // 2 :: step, step // 2 :: step]], axis=-1)

    view_dirs = [
        Vector((0.0, -1.0, 0.0)),  # 0: Front
        Vector((1.0, 0.0, 0.0)),   # 1: Left (+X)
        Vector((0.0, 1.0, 0.0)),   # 2: Back (+Y)
        Vector((-1.0, 0.0, 0.0)),  # 3: Right (-X)
    ]
    vis_masks = []
    for vdir in view_dirs:
        vm = np.zeros((vis_res, vis_res), dtype=np.float32)
        for iy in range(vis_res):
            for ix in range(vis_res):
                nv = nrm_sub[iy, ix]
                dot = nv[0] * vdir.x + nv[1] * vdir.y + nv[2] * vdir.z
                if dot <= 0.12:
                    continue
                origin = Vector(pos_sub[iy, ix]) + Vector(nv) * 0.015
                hit = bvh.ray_cast(origin, vdir, 2.5)
                if hit[0] is None:
                    vm[iy, ix] = 1.0
        # Upsample visibility cleanly to full res
        vis_full = np.repeat(np.repeat(vm, step, axis=0), step, axis=1)
        vis_masks.append(vis_full)

    # Coordinate mapping from 3D world (x, y, z) to pixel coords (u_px, v_px) in each of the 4 views:
    v_img_y = 867.0 - pz * scale_z
    # View 0 (Front, looking from -Y): +X (char Left) is to viewer's RIGHT -> u increases with +x
    u0 = cx0 + px * scale_x0
    # View 1 (Left +X, wolf head facing viewer's LEFT): -Y (forward) is viewer's LEFT -> u increases with +y
    u1 = cx1 + py * scale_y1
    # View 2 (Back +Y, looking from +Y): +X (char Left) is viewer's LEFT -> u decreases with +x
    u2 = cx2 - px * scale_x2
    # View 3 (Right -X, facing viewer's RIGHT): -Y (forward) is viewer's RIGHT -> u decreases with +y
    u3 = cx3 - py * scale_y3

    # Sample all 4 views
    s0 = _sample_bilinear(v_px, u0, v_img_y)
    s1 = _sample_bilinear(v_px, u1, v_img_y)
    s2 = _sample_bilinear(v_px, u2, v_img_y)
    s3 = _sample_bilinear(v_px, u3, v_img_y)

    # Facing weights (sharpened cosine^3 so front face stays razor sharp!)
    w0 = np.power(np.clip(-ny, 0.0, 1.0), 3.0) * (s0[..., 3] > 0.85) * vis_masks[0]
    w1 = np.power(np.clip(nx, 0.0, 1.0), 3.0) * (s1[..., 3] > 0.85) * vis_masks[1]
    w2 = np.power(np.clip(ny, 0.0, 1.0), 3.0) * (s2[..., 3] > 0.85) * vis_masks[2]
    w3 = np.power(np.clip(-nx, 0.0, 1.0), 3.0) * (s3[..., 3] > 0.85) * vis_masks[3]

    # Note: In views.png, View 2's back plume leans opposite to View 0, so suppress View 2 on the plume (z > 1.78)
    w2 = np.where(pz > 1.78, w2 * 0.05, w2)
    # Give front face extra priority on the face zone (so eyes/grin/tiger buckle stay ultra crisp!)
    face_zone = (pz > 1.44) & (pz < 1.80) & (np.abs(px) < 0.22) & (ny < -0.25)
    w0 = np.where(face_zone, w0 * 4.0, w0)

    # Small fallback weight to TripoSR vertex color for occluded undersides/crevices
    w_fb = np.full((res, res), 0.06, dtype=np.float32)

    w_sum = w0 + w1 + w2 + w3 + w_fb
    rgb = (
        s0[..., :3] * w0[..., None]
        + s1[..., :3] * w1[..., None]
        + s2[..., :3] * w2[..., None]
        + s3[..., :3] * w3[..., None]
        + vcol_srgb * w_fb[..., None]
    ) / np.maximum(w_sum[..., None], 1e-6)

    # Read baked AO to build packed ORM texture (R=AO, G=Roughness, B=Metallic)
    ao_px = np.empty(res * res * 4, dtype=np.float32)
    ao_img.pixels.foreach_get(ao_px)
    ao = ao_px.reshape(res, res, 4)[..., 0]

    # Smart material classification from sRGB color for PBR Roughness & Metallic!
    r, g, b = rgb[..., 0], rgb[..., 1], rgb[..., 2]
    luma = 0.299 * r + 0.587 * g + 0.114 * b
    sat = np.maximum(np.maximum(r, g), b) - np.minimum(np.minimum(r, g), b)
    # Gold trim / tiger buckle: warm yellow-gold (r > g > b, moderate-high luma, high r-b)
    is_gold = np.clip((r - b - 0.18) * 5.0, 0.0, 1.0) * np.clip((g - b - 0.08) * 5.0, 0.0, 1.0) * np.clip((luma - 0.35) * 4.0, 0.0, 1.0)
    # Exclude face skin from gold classification!
    is_gold = np.where((pz > 1.48) & (pz < 1.72) & (np.abs(px) < 0.14) & (ny < -0.3), 0.0, is_gold)
    # Dark forged iron armor / helmet: cool neutral dark-mid grey (low sat, mid-dark luma)
    is_iron = np.clip((0.12 - sat) * 12.0, 0.0, 1.0) * np.clip((luma - 0.14) * 8.0, 0.0, 1.0) * np.clip((0.46 - luma) * 8.0, 0.0, 1.0)

    metallic = np.clip(is_gold * 0.85 + is_iron * 0.58, 0.0, 0.90)
    roughness = np.clip(0.80 - is_gold * 0.52 - is_iron * 0.38, 0.24, 0.86)
    # Slightly smoother skin on face
    roughness = np.where(face_zone, np.minimum(roughness, 0.54), roughness)

    # Pack BaseColor (with subtle 18% AO boost for rich stylized contrast)
    base_rgb = np.clip(rgb * (0.82 + 0.18 * ao[..., None]), 0.0, 1.0)
    base_img = _make_target_img(f"HanShuo_BaseColor_{res}", res, is_float=False, non_color=False)
    base_rgba = np.ones((res, res, 4), dtype=np.float32)
    base_rgba[..., :3] = base_rgb
    base_img.pixels.foreach_set(base_rgba.ravel())
    base_img.pack()

    # Pack ORM texture (glTF standard: R=AO, G=Roughness, B=Metallic)
    orm_img = _make_target_img(f"HanShuo_ORM_{res}", res, is_float=False, non_color=True)
    orm_rgba = np.ones((res, res, 4), dtype=np.float32)
    orm_rgba[..., 0] = np.clip(ao, 0.0, 1.0)
    orm_rgba[..., 1] = roughness
    orm_rgba[..., 2] = metallic
    orm_img.pixels.foreach_set(orm_rgba.ravel())
    orm_img.pack()

    return base_img, orm_img


def create_pbr_material(name: str, base_img: bpy.types.Image, normal_img: bpy.types.Image, orm_img: bpy.types.Image) -> bpy.types.Material:
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = nt.nodes["Principled BSDF"]

    t_base = nt.nodes.new("ShaderNodeTexImage")
    t_base.image = base_img
    nt.links.new(t_base.outputs["Color"], bsdf.inputs["Base Color"])

    t_orm = nt.nodes.new("ShaderNodeTexImage")
    t_orm.image = orm_img
    sep = nt.nodes.new("ShaderNodeSeparateColor")
    nt.links.new(t_orm.outputs["Color"], sep.inputs["Color"])
    nt.links.new(sep.outputs["Green"], bsdf.inputs["Roughness"])
    nt.links.new(sep.outputs["Blue"], bsdf.inputs["Metallic"])

    t_nrm = nt.nodes.new("ShaderNodeTexImage")
    t_nrm.image = normal_img
    nrm_node = nt.nodes.new("ShaderNodeNormalMap")
    nrm_node.inputs["Strength"].default_value = 0.85
    nt.links.new(t_nrm.outputs["Color"], nrm_node.inputs["Color"])
    nt.links.new(nrm_node.outputs["Normal"], bsdf.inputs["Normal"])

    # Also add glTF AO socket via custom group if needed; multiplying AO subtly already enriches BaseColor
    return mat


# ---------------------------------------------------------------------------
# 5. Automatic Smooth Skinning onto Our Shared 27-Bone Skeleton
# ---------------------------------------------------------------------------
def _smoothstep(a: float, b: float, x: float) -> float:
    t = max(0.0, min(1.0, (x - a) / max(b - a, 1e-6)))
    return t * t * (3.0 - 2.0 * t)


def bind_ai_mesh_to_shared_rig(obj: bpy.types.Object, rig: bpy.types.Object) -> None:
    """Assign clean smooth multi-bone weights matching RiverMarch_Rig to retopo AI Han Shuo mesh."""
    obj.parent = rig
    by_bone: dict[str, list[tuple[int, float]]] = {}

    for v in obj.data.vertices:
        x, y, z = v.co.x, v.co.y, v.co.z
        w: dict[str, float] = {}
        ax = abs(x)
        side = "L" if x >= 0 else "R"

        # Dynamic torso/skirt outer X boundary by height (cleanly separates hanging arms/hands from flared skirt!)
        arm_x_cut = 0.425 if z < 0.88 else 0.375 if z < 1.05 else 0.315

        # 1. Helmet plume
        if z > 1.84 or (z > 1.68 and x < -0.17):
            t_p = _smoothstep(0.10, 0.36, sqrt(x * x + max(0.0, z - 1.82) ** 2))
            w = {"head": 1.0 - t_p, "plume": t_p}
        # 2. Head & Helmet
        elif z > 1.50 and ax < 0.24 and y < 0.22:
            t_h = _smoothstep(1.48, 1.58, z)
            w = {"neck": (1.0 - t_h) * 0.5, "chest": (1.0 - t_h) * 0.5, "head": t_h}
        # 3. Arms & Hands (full height range z=0.56..1.46 outside torso/skirt!)
        elif z >= 0.56 and z <= 1.46 and ax > arm_x_cut and (z < 1.12 or y < 0.18):
            t_arm = _smoothstep(arm_x_cut - 0.02, arm_x_cut + 0.08, ax) if z > 1.05 else 1.0
            if z > 1.24:
                w[f"clavicle_{side}"] = 0.35 * t_arm
                w[f"upper_arm_{side}"] = 0.65 * t_arm
                w["chest"] = 1.0 - t_arm
            elif z > 1.04:
                te = _smoothstep(1.20, 1.06, z)
                w[f"upper_arm_{side}"] = (1.0 - te) * t_arm
                w[f"lower_arm_{side}"] = te * t_arm
                w["chest"] = (1.0 - t_arm) * 0.65
                w["spine"] = (1.0 - t_arm) * 0.35
            elif z > 0.88:
                w[f"lower_arm_{side}"] = 1.0
            else:
                th = _smoothstep(0.90, 0.82, z)
                w[f"lower_arm_{side}"] = 1.0 - th
                w[f"hand_{side}"] = th
        # 4. Back fur mantle / cape region (+Y back)
        elif y > 0.17 and z > 0.52 and z < 1.56:
            if z > 1.24:
                tc = _smoothstep(1.44, 1.24, z)
                w = {"chest": 1.0 - tc * 0.6, "cape_top": tc * 0.6}
            elif z > 0.88:
                tc = _smoothstep(1.24, 0.88, z)
                w = {"cape_top": 1.0 - tc, "cape_mid": tc}
            else:
                tc = _smoothstep(0.88, 0.54, z)
                w = {"cape_mid": 1.0 - tc, "cape_low": tc}
        # 5. Upper Torso & Shoulder Mantle
        elif z >= 0.94:
            if z > 1.24:
                ts = _smoothstep(1.18, 1.32, z)
                w = {"spine": 1.0 - ts, "chest": ts}
                if ax > 0.24:
                    ta = _smoothstep(0.24, 0.46, ax) * 0.35
                    w[f"clavicle_{side}"] = ta * 0.5
                    w[f"upper_arm_{side}"] = ta * 0.5
                    w["chest"] *= (1.0 - ta)
            else:
                tp = _smoothstep(0.94, 1.12, z)
                w = {"pelvis": 1.0 - tp, "spine": tp}
        # 6. Lower Body: Skirt & Legs (smooth split between pelvis, thigh, shin, foot!)
        else:
            if z > 0.56:
                drop = _smoothstep(0.94, 0.60, z)
                s_l = _smoothstep(-0.08, 0.08, x)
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

    # Pure mesh-topology Laplacian smoothing of bone weights (context-independent, silky-smooth joints!)
    n_v = len(obj.data.vertices)
    bone_names = list(BONE_POS.keys())
    b_idx = {b: i for i, b in enumerate(bone_names)}
    W = np.zeros((n_v, len(bone_names)), dtype=np.float32)
    for bname, entries in by_bone.items():
        if bname in b_idx:
            col = b_idx[bname]
            for v_idx, val in entries:
                W[v_idx, col] = val

    # Build vertex adjacency lists from mesh edges
    adj: list[list[int]] = [[] for _ in range(n_v)]
    for e in obj.data.edges:
        a, b = e.vertices[0], e.vertices[1]
        adj[a].append(b)
        adj[b].append(a)

    for _ in range(3):
        W_new = W.copy()
        for i in range(n_v):
            nbrs = adj[i]
            if nbrs:
                W_new[i] = 0.55 * W[i] + 0.45 * W[nbrs].mean(axis=0)
        W = W_new

    # Keep top 4 bones per vertex and normalize to 1.0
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
            for bi, val in zip(top, vals):
                vgroups[bone_names[int(bi)]].add([i], float(val / tot), "REPLACE")

    mod = obj.modifiers.new("SharedRig", "ARMATURE")
    mod.object = rig


# ---------------------------------------------------------------------------
# 6. Downsample helper for 1024^2 WebGL comparison export
# ---------------------------------------------------------------------------
def resize_image_copy(src: bpy.types.Image, name: str, new_res: int, non_color: bool = False) -> bpy.types.Image:
    copy = src.copy()
    copy.name = name
    copy.scale(new_res, new_res)
    if non_color:
        copy.colorspace_settings.name = "Non-Color"
    copy.pack()
    return copy


def main() -> None:
    OUT.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene

    # 1. Load High-Poly AI Reconstruction (49,908 tris)
    high = load_highpoly(target_height=2.04)

    # 2. Build Retopo Low-Poly (15K requested spec + 8K WebGL sweet-spot spec)
    low_15k = build_retopo_lowpoly(high, 15000, "HanShuo_AI_15K")
    low_8k = build_retopo_lowpoly(high, 8000, "HanShuo_AI_8K")

    # 3. Bake 2048^2 Normal + AO + 4-View Projected BaseColor + ORM on 15K mesh
    nrm_2k, ao_2k = bake_normal_and_ao(high, low_15k, res=2048)
    base_2k, orm_2k = project_four_views_to_uv(high, low_15k, ao_2k, res=2048)
    mat_15k = create_pbr_material("HanShuo_AI_PBR_2K", base_2k, nrm_2k, orm_2k)
    low_15k.data.materials.clear()
    low_15k.data.materials.append(mat_15k)

    # Save standalone texture previews so user can inspect the actual baked maps!
    for img, fname in [(base_2k, "tex_basecolor_2k.png"), (nrm_2k, "tex_normal_2k.png"), (ao_2k, "tex_ao_2k.png")]:
        img.filepath_raw = str(OUT / fname)
        img.file_format = "PNG"
        img.save()

    # Also bake 1024^2 maps on 8K WebGL sweet-spot mesh for exact size & quality comparison
    nrm_1k, ao_1k = bake_normal_and_ao(high, low_8k, res=1024)
    base_1k, orm_1k = project_four_views_to_uv(high, low_8k, ao_1k, res=1024)
    mat_8k = create_pbr_material("HanShuo_AI_PBR_1K", base_1k, nrm_1k, orm_1k)
    low_8k.data.materials.clear()
    low_8k.data.materials.append(mat_8k)

    # Give HighPoly its raw TripoSR vertex-color material for side-by-side comparison
    mat_raw = bpy.data.materials.new("TripoSR_RawVertexColor")
    mat_raw.use_nodes = True
    nt = mat_raw.node_tree
    vc = nt.nodes.new("ShaderNodeVertexColor")
    vc.layer_name = high.data.color_attributes[0].name
    nt.links.new(vc.outputs["Color"], nt.nodes["Principled BSDF"].inputs["Base Color"])
    nt.nodes["Principled BSDF"].inputs["Roughness"].default_value = 0.78
    high.data.materials.clear()
    high.data.materials.append(mat_raw)

    # 4. Create Our Shared 27-Bone Rig + 5 Clips and Bind Both Retopo Meshes!
    rig = create_shared_rig("RiverMarch_Rig")
    bake_shared_animations(rig)
    bind_ai_mesh_to_shared_rig(low_15k, rig)
    bind_ai_mesh_to_shared_rig(low_8k, rig)
    dadao = build_weapon_dadao(rig, "HanShuo_Dadao")
    # Offset grip outward into Han Shuo's wider muscular right fist
    dadao.location = (-0.21, 0.02, 0.04)
    # Also build procedural Han Shuo on same rig for direct close-up comparison (and hide its spare weapon!)
    proc_han, proc_weapons = build_han_shuo(rig)
    for pw in proc_weapons:
        pw.hide_viewport = True
        pw.hide_render = True

    # 5. Export GLBs (JPEG/WebP textures for realistic game delivery size + PNG for lossless)
    scene.frame_set(1)
    exports = {}
    for label, mesh_obj, img_fmt in [
        ("HanShuo_AI_15k_2k_JPEG", low_15k, "JPEG"),
        ("HanShuo_AI_8k_1k_JPEG", low_8k, "JPEG"),
    ]:
        bpy.ops.object.select_all(action="DESELECT")
        rig.select_set(True)
        mesh_obj.select_set(True)
        dadao.select_set(True)
        bpy.context.view_layer.objects.active = rig
        glb_path = OUT / f"{label}.glb"
        bpy.ops.export_scene.gltf(
            filepath=str(glb_path),
            export_format="GLB",
            use_selection=True,
            export_animations=True,
            export_skins=True,
            export_image_format=img_fmt,
            export_image_quality=85,
        )
        verts = len(mesh_obj.data.vertices)
        tris = sum(len(p.vertices) - 2 for p in mesh_obj.data.polygons)
        vat_172_mb = round((verts * 172 * 6 * 4 / 3) / (1024 * 1024), 2)
        exports[label] = {
            "vertices": verts,
            "triangles": tris,
            "skinned_glb_mb": round(glb_path.stat().st_size / (1024 * 1024), 2),
            "if_baked_as_172f_vat_json_mb": vat_172_mb,
        }
    (OUT / "stats.json").write_text(json.dumps(exports, indent=2, ensure_ascii=False), encoding="utf-8")

    # 6. Studio Renders!
    cam = setup_studio(scene)
    scene.cycles.samples = 24
    scene.cycles.use_denoising = True

    # Clay+Normal+AO material to visualize pure baked geometry relief in stage 2
    mat_clay = bpy.data.materials.new("Baked_Normal_AO_Clay")
    mat_clay.use_nodes = True
    cnt = mat_clay.node_tree
    cbsdf = cnt.nodes["Principled BSDF"]
    t_ao = cnt.nodes.new("ShaderNodeTexImage")
    t_ao.image = ao_2k
    mix = cnt.nodes.new("ShaderNodeMix")
    mix.data_type = "RGBA"
    mix.blend_type = "MULTIPLY"
    mix.inputs["Factor"].default_value = 0.85
    mix.inputs[6].default_value = (0.70, 0.69, 0.66, 1.0)
    cnt.links.new(t_ao.outputs["Color"], mix.inputs[7])
    cnt.links.new(mix.outputs[2], cbsdf.inputs["Base Color"])
    cbsdf.inputs["Roughness"].default_value = 0.45
    t_cn = cnt.nodes.new("ShaderNodeTexImage")
    t_cn.image = nrm_2k
    cn_map = cnt.nodes.new("ShaderNodeNormalMap")
    cn_map.inputs["Strength"].default_value = 1.0
    cnt.links.new(t_cn.outputs["Color"], cn_map.inputs["Color"])
    cnt.links.new(cn_map.outputs["Normal"], cbsdf.inputs["Normal"])

    originals = [high, low_15k, low_8k, rig, dadao, proc_han] + proc_weapons
    for o in originals:
        o.hide_render = True

    def clear(objs):
        for o in objs:
            bpy.data.objects.remove(o, do_unlink=True)

    # --- Render 1: 4-Stage Pipeline Comparison ---
    # [1] Raw TripoSR 50K | [2] Retopo 15K + Normal/AO Clay | [3] Final 15K+2K Front 3/4 | [4] Final 15K+2K Back
    temp = []
    # Stage 1: Raw HighPoly
    s1 = high.copy()
    s1.location = (-2.35, 0.0, 0.0)
    s1.rotation_euler = (0.0, 0.0, 0.24)
    s1.hide_render = False
    scene.collection.objects.link(s1)
    temp.append(s1)

    # Stage 2: Clay Normal+AO
    s2 = low_15k.copy()
    s2.data = low_15k.data.copy()
    s2.parent = None
    s2.modifiers.clear()
    s2.data.materials.clear()
    s2.data.materials.append(mat_clay)
    s2.location = (-0.80, 0.0, 0.0)
    s2.rotation_euler = (0.0, 0.0, 0.24)
    s2.hide_render = False
    scene.collection.objects.link(s2)
    temp.append(s2)

    # Stage 3: Final 15K + 2048^2 Projected PBR (Front 3/4)
    s3 = low_15k.copy()
    s3.parent = None
    s3.modifiers.clear()
    s3.location = (0.78, 0.0, 0.0)
    s3.rotation_euler = (0.0, 0.0, 0.24)
    s3.hide_render = False
    scene.collection.objects.link(s3)
    temp.append(s3)

    # Stage 4: Final 15K + 2048^2 Projected PBR (Back 3/4!)
    s4 = low_15k.copy()
    s4.parent = None
    s4.modifiers.clear()
    s4.location = (2.35, 0.0, 0.0)
    s4.rotation_euler = (0.0, 0.0, pi - 0.24)
    s4.hide_render = False
    scene.collection.objects.link(s4)
    temp.append(s4)

    cam.data.ortho_scale = 6.3
    cam.location = (0.0, -9.2, 1.80)
    cam.rotation_euler = (Vector((0.0, 0.0, 1.03)) - cam.location).to_track_quat("-Z", "Y").to_euler()
    scene.render.resolution_x, scene.render.resolution_y = 1800, 800
    scene.render.filepath = str(OUT / "pipeline_stages.png")
    bpy.ops.render.render(write_still=True)
    clear(temp)

    # --- Render 2: Face & Bust Close-Up Comparison ---
    # [Left] Procedural Low-Poly | [Mid] Raw TripoSR 50K | [Right-1] Final 15K+2K Front | [Right-2] Final 8K+1K 3/4
    temp = []
    # Procedural Han Shuo
    c0 = proc_han.copy()
    c0.parent = None
    c0.modifiers.clear()
    c0.location = (-1.65, 0.0, 0.0)
    c0.rotation_euler = (0.0, 0.0, 0.16)
    c0.hide_render = False
    scene.collection.objects.link(c0)
    temp.append(c0)

    # Raw TripoSR
    c1 = high.copy()
    c1.location = (-0.55, 0.0, 0.0)
    c1.rotation_euler = (0.0, 0.0, 0.16)
    c1.hide_render = False
    scene.collection.objects.link(c1)
    temp.append(c1)

    # Final 15K + 2K Front
    c2 = low_15k.copy()
    c2.parent = None
    c2.modifiers.clear()
    c2.location = (0.55, 0.0, 0.0)
    c2.rotation_euler = (0.0, 0.0, 0.12)
    c2.hide_render = False
    scene.collection.objects.link(c2)
    temp.append(c2)

    # Final 8K + 1K Side 3/4 (shows how clean 8K+1K WebGL sweet spot looks!)
    c3 = low_8k.copy()
    c3.parent = None
    c3.modifiers.clear()
    c3.location = (1.65, 0.0, 0.0)
    c3.rotation_euler = (0.0, 0.0, -0.52)
    c3.hide_render = False
    scene.collection.objects.link(c3)
    temp.append(c3)

    cam.data.ortho_scale = 4.25
    cam.location = (0.0, -7.5, 1.72)
    cam.rotation_euler = (Vector((0.0, 0.0, 1.46)) - cam.location).to_track_quat("-Z", "Y").to_euler()
    scene.render.resolution_x, scene.render.resolution_y = 1800, 760
    scene.render.filepath = str(OUT / "face_closeup.png")
    bpy.ops.render.render(write_still=True)
    clear(temp)

    # --- Render 3: Rigged Action Verification (Shared 27-Bone Skeleton Driving AI Mesh!) ---
    temp = []
    for x, rz, frame, use_w in [
        (-2.25, 0.22, 6, [dadao]),    # idle
        (-0.75, 0.35, 31, [dadao]),   # walk
        (0.75, 0.30, 62, [dadao]),    # slash_right
        (2.25, -0.52, 108, [dadao]),  # ride_idle
    ]:
        temp += make_display_copy(rig, low_8k, use_w, x, 0.0, rz, frame)

    cam.data.ortho_scale = 6.5
    cam.location = (0.0, -9.2, 2.05)
    cam.rotation_euler = (Vector((0.0, 0.0, 1.02)) - cam.location).to_track_quat("-Z", "Y").to_euler()
    scene.render.resolution_x, scene.render.resolution_y = 1800, 800
    scene.render.filepath = str(OUT / "rigged_actions.png")
    bpy.ops.render.render(write_still=True)
    clear(temp)

    # Restore clean editable .blend
    high.hide_viewport = True
    proc_han.hide_viewport = True
    low_15k.hide_viewport = False
    low_15k.hide_render = False
    low_8k.hide_viewport = True
    rig.hide_viewport = False
    dadao.hide_viewport = False
    dadao.hide_render = False
    scene.frame_set(1)
    bpy.context.preferences.filepaths.save_version = 0
    bpy.ops.wm.save_as_mainfile(filepath=str(OUT / "ai_retopo_pipeline.blend"), compress=True, relative_remap=False)
    print(json.dumps(exports, indent=2, ensure_ascii=False))


if __name__ == "__main__":
    main()
