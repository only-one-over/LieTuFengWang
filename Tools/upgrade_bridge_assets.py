"""Upgrade reusable RiverMarch PC UnityBridge architectural FBXs into the
E:\\game-app Unity 6.7 / URP 17 CC0 PBR prop pipeline.

Strictly reads from E:\\game\\UnityBridge\\Assets\\RiverMarch\\ (read-only) and
writes upgraded FBXs strictly into E:\\game-app\\Assets\\Art\\Environment\\Props\\.

Upgrades performed per mesh:
  - Keeps _LOD0 (strips coarse _LOD1 duplicate)
  - Joins cleanly, applies world transforms, fixes face normals
  - Adds subtle chamfer bevel on crisp architectural edges (clamp_overlap=True)
  - Extends grounded stone plinth below z=0 on fort/house/beacon so nothing floats
  - Generates physical world-space box-projected UVs (per-slot meter tiling)
  - Remaps legacy palette slots to mobile RiverMarchSetup Mat_* PBR convention:
      stone -> Mat_CityStone, roof -> Mat_RoofTiles, wood -> Mat_TimberWood,
      wall -> Mat_CityPlaster, red -> Mat_LacquerRed, trim -> Mat_Gold,
      ink -> Mat_DarkIron, amber/light -> Mat_Ember

Run via:
    e:\\game\\.asset-env\\Scripts\\python.exe -B E:\\game-app\\Tools\\upgrade_bridge_assets.py
"""
from __future__ import annotations

import math
from pathlib import Path

import bpy
import bmesh
import numpy as np
from mathutils import Vector

SRC_DIR = Path(r"E:\game\UnityBridge\Assets\RiverMarch")
OUT_DIR = Path(r"E:\game-app\Assets\Art\Environment\Props")
TEX_DIR = Path(r"E:\game-app\Assets\Art\Environment\Textures")

SLOT_REMAP = {
    "stone": "Mat_CityStone",
    "roof": "Mat_RoofTiles",
    "wood": "Mat_TimberWood",
    "wall": "Mat_CityPlaster",
    "red": "Mat_LacquerRed",
    "trim": "Mat_Gold",
    "ink": "Mat_DarkIron",
    "amber": "Mat_Ember",
    "light": "Mat_Ember",
}

SLOT_UV_SCALE = {
    "Mat_CityStone": 0.28,
    "Mat_RoofTiles": 0.42,
    "Mat_TimberWood": 0.48,
    "Mat_CityPlaster": 0.30,
    "Mat_LacquerRed": 0.45,
    "Mat_Gold": 0.80,
    "Mat_DarkIron": 0.55,
    "Mat_Ember": 0.65,
}

PROPS = [
    ("gatehouse", "SiegeGatehouse", False, 0.035),
    ("portcullis", "SiegePortcullis", False, 0.015),
    ("rampart", "SiegeRampart", False, 0.030),
    ("fort", "CityFort", True, 0.030),
    ("house", "CityHouse", True, 0.025),
    ("beacon", "CityBeacon", True, 0.018),
]


def clear_scene() -> None:
    bpy.ops.wm.read_factory_settings(use_empty=True)


def get_or_create_mat(name: str) -> bpy.types.Material:
    mat = bpy.data.materials.get(name)
    if mat is None:
        mat = bpy.data.materials.new(name=name)
        mat.use_nodes = True
    return mat


def box_project_uvs(bm: bmesh.types.BMesh, slot_names: list[str]) -> None:
    uv_layer = bm.loops.layers.uv.verify()
    for face in bm.faces:
        n = face.normal
        ax, ay, az = abs(n.x), abs(n.y), abs(n.z)
        mat_name = slot_names[face.material_index] if 0 <= face.material_index < len(slot_names) else "Mat_CityStone"
        scale = SLOT_UV_SCALE.get(mat_name, 0.35)
        for loop in face.loops:
            co = loop.vert.co
            if az >= ax and az >= ay:
                u, v = co.x * scale, co.y * scale
            elif ax >= ay:
                u, v = co.y * scale, co.z * scale
            else:
                u, v = co.x * scale, co.z * scale
            loop[uv_layer].uv = (u, v)


def add_plinth_skirt(bm: bmesh.types.BMesh, stone_idx: int, depth: float = 0.75) -> None:
    if not bm.verts:
        return
    xs = [v.co.x for v in bm.verts if v.co.z <= 0.35]
    ys = [v.co.y for v in bm.verts if v.co.z <= 0.35]
    if not xs or not ys:
        return
    min_x, max_x = min(xs) - 0.12, max(xs) + 0.12
    min_y, max_y = min(ys) - 0.12, max(ys) + 0.12
    top_z = 0.06
    bot_z = -depth
    corners = [
        bm.verts.new((min_x, min_y, bot_z)),
        bm.verts.new((max_x, min_y, bot_z)),
        bm.verts.new((max_x, max_y, bot_z)),
        bm.verts.new((min_x, max_y, bot_z)),
        bm.verts.new((min_x, min_y, top_z)),
        bm.verts.new((max_x, min_y, top_z)),
        bm.verts.new((max_x, max_y, top_z)),
        bm.verts.new((min_x, max_y, top_z)),
    ]
    quads = [
        (0, 3, 2, 1),
        (4, 5, 6, 7),
        (0, 1, 5, 4),
        (1, 2, 6, 5),
        (2, 3, 7, 6),
        (3, 0, 4, 7),
    ]
    for q in quads:
        try:
            f = bm.faces.new([corners[i] for i in q])
            f.material_index = stone_idx
        except ValueError:
            pass


def upgrade_prop(src_name: str, out_name: str, add_plinth: bool, bevel_width: float) -> None:
    src_path = SRC_DIR / f"{src_name}.fbx"
    if not src_path.exists():
        print(f"[Skip] Missing {src_path}")
        return

    clear_scene()
    bpy.ops.import_scene.fbx(filepath=str(src_path), use_anim=False)

    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    keep = [o for o in meshes if "_LOD1" not in o.name]
    if not keep:
        keep = meshes
    for o in list(bpy.data.objects):
        if o not in keep:
            bpy.data.objects.remove(o, do_unlink=True)

    bpy.ops.object.select_all(action="DESELECT")
    for o in keep:
        o.select_set(True)
    bpy.context.view_layer.objects.active = keep[0]
    if len(keep) > 1:
        bpy.ops.object.join()
    obj = bpy.context.view_layer.objects.active
    obj.name = out_name
    obj.data.name = out_name
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

    # Remap legacy material slots to deduplicated mobile Mat_* PBR slots
    old_to_new: dict[int, int] = {}
    new_names: list[str] = []
    for idx, mat in enumerate(obj.data.materials):
        raw = mat.name.split(".")[0].lower() if mat else "stone"
        mapped = SLOT_REMAP.get(raw, "Mat_CityStone")
        if mapped not in new_names:
            new_names.append(mapped)
        old_to_new[idx] = new_names.index(mapped)

    if add_plinth and "Mat_CityStone" not in new_names:
        new_names.append("Mat_CityStone")

    mapped_indices = [old_to_new.get(poly.material_index, 0) for poly in obj.data.polygons]

    obj.data.materials.clear()
    for name in new_names:
        obj.data.materials.append(get_or_create_mat(name))

    for poly, mi in zip(obj.data.polygons, mapped_indices):
        poly.material_index = mi

    bm = bmesh.new()
    bm.from_mesh(obj.data)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)

    # Subtle chamfer bevel on long sharp edges for realistic PBR specular edge catch
    sharp_thresh = math.radians(48.0)
    sharp_edges = [
        e for e in bm.edges
        if len(e.link_faces) == 2
        and e.calc_length() > bevel_width * 4.0
        and e.calc_face_angle(0.0) >= sharp_thresh
    ]
    if sharp_edges and bevel_width > 0.0:
        bmesh.ops.bevel(
            bm,
            geom=sharp_edges,
            offset=bevel_width,
            offset_type="OFFSET",
            segments=1,
            profile=0.5,
            affect="EDGES",
            clamp_overlap=True,
        )

    if add_plinth:
        add_plinth_skirt(bm, new_names.index("Mat_CityStone"), depth=0.75)

    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.normal_update()
    box_project_uvs(bm, new_names)

    # Flat-shade crisp masonry/timber facets so bevels catch sharp sunlit highlights
    for f in bm.faces:
        f.smooth = False
    for e in bm.edges:
        e.smooth = len(e.link_faces) == 2 and e.calc_face_angle(0.0) < math.radians(35.0)

    bm.to_mesh(obj.data)
    bm.free()
    obj.data.update()

    OUT_DIR.mkdir(parents=True, exist_ok=True)
    out_path = OUT_DIR / f"{out_name}.fbx"
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.export_scene.fbx(
        filepath=str(out_path),
        use_selection=True,
        axis_forward="-Z",
        axis_up="Y",
        bake_space_transform=True,
        apply_scale_options="FBX_SCALE_ALL",
        use_mesh_modifiers=True,
        mesh_smooth_type="FACE",
        add_leaf_bones=False,
        bake_anim=False,
        colors_type="LINEAR",
        path_mode="RELATIVE",
    )
    tris = sum(len(p.vertices) - 2 for p in obj.data.polygons)
    bb = [obj.matrix_world @ Vector(c) for c in obj.bound_box]
    sx = max(v.x for v in bb) - min(v.x for v in bb)
    sy = max(v.y for v in bb) - min(v.y for v in bb)
    sz = max(v.z for v in bb) - min(v.z for v in bb)
    min_z = min(v.z for v in bb)
    slot_counts = {new_names[i]: sum(1 for p in obj.data.polygons if p.material_index == i) for i in range(len(new_names))}
    print(f"[OK] {out_name}.fbx: tris={tris} size=({sx:.2f},{sy:.2f},{sz:.2f}) minZ={min_z:.2f} mats={slot_counts}")


def generate_horse_coat_normal() -> None:
    """Generate a subtle directional short-hair brushed coat normal map (512x512)."""
    size = 512
    rng = np.random.default_rng(909)
    noise = rng.random((size, size), dtype=np.float32)
    # Stretch horizontally for sleek short horsehair grain
    hair = np.zeros_like(noise)
    for k in range(-4, 5):
        hair += np.roll(noise, k, axis=1)
    hair /= 9.0
    hair = 0.7 * hair + 0.3 * np.roll(hair, 1, axis=0)
    dx = (np.roll(hair, -1, axis=1) - np.roll(hair, 1, axis=1)) * 1.8
    dy = (np.roll(hair, -1, axis=0) - np.roll(hair, 1, axis=0)) * 2.4
    inv = 1.0 / np.sqrt(dx * dx + dy * dy + 1.0)
    rgba = np.ones((size, size, 4), dtype=np.float32)
    rgba[:, :, 0] = -dx * inv * 0.5 + 0.5
    rgba[:, :, 1] = -dy * inv * 0.5 + 0.5
    rgba[:, :, 2] = inv * 0.5 + 0.5
    TEX_DIR.mkdir(parents=True, exist_ok=True)
    img = bpy.data.images.new("HorseCoatNormal", width=size, height=size, alpha=False)
    img.colorspace_settings.name = "Non-Color"
    img.pixels.foreach_set(np.flipud(rgba).ravel())
    out = TEX_DIR / "Horse_Coat_Normal.png"
    img.filepath_raw = str(out)
    img.file_format = "PNG"
    img.save()
    print(f"[OK] Saved {out.name}")


def upgrade_horse() -> None:
    src_path = SRC_DIR / "horse.fbx"
    if not src_path.exists():
        print(f"[Skip] Missing {src_path}")
        return

    clear_scene()
    generate_horse_coat_normal()
    bpy.ops.import_scene.fbx(filepath=str(src_path), use_anim=True)

    arm = next((o for o in bpy.data.objects if o.type == "ARMATURE"), None)
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    keep = next((o for o in meshes if "_LOD0" in o.name), meshes[0] if meshes else None)
    if arm is None or keep is None:
        print("[Skip] horse.fbx missing armature or mesh")
        return

    for o in list(bpy.data.objects):
        if o not in (arm, keep):
            bpy.data.objects.remove(o, do_unlink=True)

    horse_remap = {
        "leather": "Mat_HorseCoat",
        "mane": "Mat_HorseMane",
        "team": "Mat_HorseSaddle",
        "trim": "Mat_Gold",
        "ink": "Mat_DarkIron",
        "red": "Mat_HorseSaddle",
        "amber": "Mat_Gold",
    }
    old_to_new: dict[int, int] = {}
    new_names: list[str] = []
    for idx, mat in enumerate(keep.data.materials):
        raw = mat.name.split(".")[0].lower() if mat else "leather"
        mapped = horse_remap.get(raw, "Mat_HorseCoat")
        if mapped not in new_names:
            new_names.append(mapped)
        old_to_new[idx] = new_names.index(mapped)
    mapped_indices = [old_to_new.get(poly.material_index, 0) for poly in keep.data.polygons]
    keep.data.materials.clear()
    for name in new_names:
        keep.data.materials.append(get_or_create_mat(name))
    for poly, mi in zip(keep.data.polygons, mapped_indices):
        poly.material_index = mi

    # Smooth Catmull-Clark subdivision (1 level) preserving all bone vertex weights cleanly
    bpy.ops.object.select_all(action="DESELECT")
    keep.select_set(True)
    bpy.context.view_layer.objects.active = keep
    arm_mod = next((m for m in keep.modifiers if m.type == "ARMATURE"), None)
    sub = keep.modifiers.new(name="Subsurf", type="SUBSURF")
    sub.levels = 1
    sub.render_levels = 1
    if arm_mod is not None:
        bpy.ops.object.modifier_move_to_index(modifier=sub.name, index=0)
    bpy.ops.object.modifier_apply(modifier=sub.name)

    # Box-projected UVs in mesh rest space + smooth normals
    bm = bmesh.new()
    bm.from_mesh(keep.data)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.normal_update()
    uv_layer = bm.loops.layers.uv.verify()
    for face in bm.faces:
        n = face.normal
        ax, ay, az = abs(n.x), abs(n.y), abs(n.z)
        for loop in face.loops:
            co = loop.vert.co
            if az >= ax and az >= ay:
                loop[uv_layer].uv = (co.x * 1.15, co.y * 1.15)
            elif ax >= ay:
                loop[uv_layer].uv = (co.y * 1.15, co.z * 1.15)
            else:
                loop[uv_layer].uv = (co.x * 1.15, co.z * 1.15)
        face.smooth = True
    bm.to_mesh(keep.data)
    bm.free()
    keep.data.update()
    keep.name = "WarHorseMesh"

    # Keep scene frame range aligned to the horse action
    if bpy.data.actions:
        act = bpy.data.actions[0]
        bpy.context.scene.frame_start = int(round(act.frame_range[0]))
        bpy.context.scene.frame_end = int(round(act.frame_range[1]))

    OUT_DIR.mkdir(parents=True, exist_ok=True)
    out_path = OUT_DIR / "WarHorse.fbx"
    bpy.ops.object.select_all(action="DESELECT")
    arm.select_set(True)
    keep.select_set(True)
    bpy.context.view_layer.objects.active = arm
    bpy.ops.export_scene.fbx(
        filepath=str(out_path),
        use_selection=True,
        object_types={"ARMATURE", "MESH"},
        axis_forward="-Z",
        axis_up="Y",
        apply_scale_options="FBX_SCALE_ALL",
        use_mesh_modifiers=False,
        mesh_smooth_type="FACE",
        add_leaf_bones=False,
        bake_anim=True,
        bake_anim_use_all_bones=True,
        bake_anim_use_nla_strips=False,
        bake_anim_use_all_actions=False,
        bake_anim_simplify_factor=0.0,
        path_mode="RELATIVE",
    )
    tris = sum(max(1, len(p.vertices) - 2) for p in keep.data.polygons)
    slot_counts = {new_names[i]: sum(1 for p in keep.data.polygons if p.material_index == i) for i in range(len(new_names))}
    print(f"[OK] WarHorse.fbx: tris={tris} mats={slot_counts} size={out_path.stat().st_size/1024:.1f} KB")


def main() -> None:
    for src_name, out_name, add_plinth, bevel_w in PROPS:
        upgrade_prop(src_name, out_name, add_plinth, bevel_w)
    upgrade_horse()
    print("[Done] Upgraded architectural props & WarHorse ready in Assets/Art/Environment/Props/")


if __name__ == "__main__":
    main()
