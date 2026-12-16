"""Export RiverMarch Shared GPU Bone Animation Texture (BAT) + LOD0/LOD1 Skinned GLBs.

Outputs to `public/bat/`:
- `bat_rig.bin`       : Float16 RGBA texture data (width = num_bones * 3, height = num_frames)
                        storing 3x4 affine skinning matrices (Pose @ InvBind) in Y-up glTF space.
- `bat_manifest.json` : Bone names, leg bone start index, clip frame ranges, and binary stats.
- `HanShuo_LOD0.glb`, `HanShuo_LOD1.glb`
- `ShenHeng_LOD0.glb`, `ShenHeng_LOD1.glb`
- `LuQingheng_LOD0.glb`, `LuQingheng_LOD1.glb`
- Also copies `HanShuo_AI_8k_1k_JPEG.glb` (if present) + generates its LOD1 for NormalMap testing.

Run from project root:
    .\\.asset-env\\Scripts\\python.exe -B .\\asset_tool\\export_bat.py
"""
from __future__ import annotations

import json
import sys
from math import pi
from pathlib import Path

import bpy
import numpy as np
from mathutils import Matrix

ROOT = Path(__file__).resolve().parent
PROJECT = ROOT.parent
OUT = PROJECT / "public" / "bat"

sys.path.insert(0, str(ROOT))
from rigged_generals import (
    BONE_DEFS,
    CLIPS,
    bake_shared_animations,
    build_han_shuo,
    build_lu_qingheng,
    build_shen_heng,
    create_shared_rig,
)

# Coordinate conversion matrix: Blender (X right, -Y forward, Z up) -> glTF/Three.js (X right, Y up, Z forward)
# v_gl = (x, z, -y) = C @ v_bl, det(C) = +1 (pure -90 deg rotation around X)
C_BL_TO_GL = Matrix((
    (1.0, 0.0, 0.0, 0.0),
    (0.0, 0.0, 1.0, 0.0),
    (0.0, -1.0, 0.0, 0.0),
    (0.0, 0.0, 0.0, 1.0),
))
C_GL_TO_BL = C_BL_TO_GL.inverted()


def bake_bat_binary(rig: bpy.types.Object, bone_names: list[str], num_frames: int) -> tuple[bytes, dict]:
    """Bake per-frame skinning matrices (Pose @ InvBind in glTF Y-up space) as Float16 RGBA texture."""
    scene = bpy.context.scene
    num_bones = len(bone_names)
    width = num_bones * 3  # 3 RGBA16F texels per bone -> 3x4 affine matrix rows 0, 1, 2
    height = num_frames

    # Precompute inverse rest matrices in armature space
    inv_rest = {
        bname: rig.data.bones[bname].matrix_local.inverted()
        for bname in bone_names
    }

    tex_f32 = np.zeros((height, width, 4), dtype=np.float32)

    for f_idx in range(num_frames):
        scene.frame_set(f_idx + 1)
        bpy.context.view_layer.update()
        for b_idx, bname in enumerate(bone_names):
            pb = rig.pose.bones[bname]
            # Skinning matrix in Blender armature space: transforms rest vertex -> posed vertex
            s_bl = pb.matrix @ inv_rest[bname]
            # Conjugate into glTF/Three.js Y-up space: S_gl = C @ S_bl @ C^-1
            s_gl = C_BL_TO_GL @ s_bl @ C_GL_TO_BL
            col0 = b_idx * 3
            tex_f32[f_idx, col0 + 0] = (s_gl[0][0], s_gl[0][1], s_gl[0][2], s_gl[0][3])
            tex_f32[f_idx, col0 + 1] = (s_gl[1][0], s_gl[1][1], s_gl[1][2], s_gl[1][3])
            tex_f32[f_idx, col0 + 2] = (s_gl[2][0], s_gl[2][1], s_gl[2][2], s_gl[2][3])

    tex_f16 = tex_f32.astype(np.float16)
    raw = tex_f16.tobytes()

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
            k: {"start": s - 1, "count": e - s + 1, "loop": k in ("idle", "walk", "ride_idle")}
            for k, (s, e) in CLIPS.items()
        },
    }
    return raw, meta


def merge_weapons_into_skin(hero_obj: bpy.types.Object, weapons: list[bpy.types.Object], rig: bpy.types.Object) -> bpy.types.Object:
    """Create a merged skinned copy where socket weapons are bound 100% to their socket bone.
    This lets an entire hero + weapon render in a single GPU InstancedMesh BAT draw call!
    """
    scene = bpy.context.scene
    scene.frame_set(1)
    # Reset rig to rest pose for clean bind-pose merge
    for pb in rig.pose.bones:
        pb.location = (0.0, 0.0, 0.0)
        pb.rotation_quaternion = (1.0, 0.0, 0.0, 0.0)
        pb.scale = (1.0, 1.0, 1.0)
    bpy.context.view_layer.update()

    parts = []
    # Copy hero mesh
    h_copy = hero_obj.copy()
    h_copy.data = hero_obj.data.copy()
    h_copy.modifiers.clear()
    h_copy.parent = None
    h_copy.matrix_world = hero_obj.matrix_world.copy()
    scene.collection.objects.link(h_copy)
    parts.append(h_copy)

    # Bake each socket weapon's rest world transform & bind 100% to its socket bone
    for w in weapons:
        wc = w.copy()
        wc.data = w.data.copy()
        world_m = w.matrix_world.copy()
        bone_name = w.parent_bone
        wc.parent = None
        wc.matrix_world = Matrix.Identity(4)
        wc.data.transform(world_m)
        wc.data.update()
        vg = wc.vertex_groups.new(name=bone_name)
        vg.add(list(range(len(wc.data.vertices))), 1.0, "REPLACE")
        scene.collection.objects.link(wc)
        parts.append(wc)

    bpy.ops.object.select_all(action="DESELECT")
    for p in parts:
        p.select_set(True)
    bpy.context.view_layer.objects.active = h_copy
    if len(parts) > 1:
        bpy.ops.object.join()

    h_copy.parent = rig
    mod = h_copy.modifiers.new("SharedRig", "ARMATURE")
    mod.object = rig
    return h_copy


def make_lod1(src_obj: bpy.types.Object, rig: bpy.types.Object, target_tris: int, name: str) -> bpy.types.Object:
    lod = src_obj.copy()
    lod.data = src_obj.data.copy()
    lod.name = name
    lod.modifiers.clear()
    bpy.context.scene.collection.objects.link(lod)

    bpy.ops.object.select_all(action="DESELECT")
    lod.select_set(True)
    bpy.context.view_layer.objects.active = lod
    cur_tris = sum(len(p.vertices) - 2 for p in lod.data.polygons)
    if target_tris < cur_tris:
        dec = lod.modifiers.new("LOD1Decimate", "DECIMATE")
        dec.ratio = max(0.08, target_tris / cur_tris)
        dec.use_collapse_triangulate = True
        bpy.ops.object.modifier_apply(modifier=dec.name)

    lod.parent = rig
    mod = lod.modifiers.new("SharedRig", "ARMATURE")
    mod.object = rig
    return lod


def export_skin_glb(rig: bpy.types.Object, mesh_obj: bpy.types.Object, filepath: Path) -> dict:
    bpy.ops.object.select_all(action="DESELECT")
    rig.select_set(True)
    mesh_obj.select_set(True)
    bpy.context.view_layer.objects.active = rig
    bpy.ops.export_scene.gltf(
        filepath=str(filepath),
        export_format="GLB",
        use_selection=True,
        export_animations=False,
        export_skins=True,
        export_image_format="JPEG",
        export_image_quality=88,
    )
    tris = sum(len(p.vertices) - 2 for p in mesh_obj.data.polygons)
    return {
        "file": filepath.name,
        "verts": len(mesh_obj.data.vertices),
        "tris": tris,
        "kb": round(filepath.stat().st_size / 1024, 1),
    }


def main() -> None:
    OUT.mkdir(parents=True, exist_ok=True)
    bpy.ops.wm.read_factory_settings(use_empty=True)

    rig = create_shared_rig("RiverMarch_Rig")
    bake_shared_animations(rig)
    bone_names = [b[0] for b in BONE_DEFS]

    # 1. Bake the SINGLE shared GPU Bone Animation Texture (BAT)
    bat_bytes, manifest = bake_bat_binary(rig, bone_names, num_frames=120)
    (OUT / "bat_rig.bin").write_bytes(bat_bytes)

    # Clear animation action temporarily so skin GLB exports sit cleanly in exact bind pose
    saved_action = rig.animation_data.action
    rig.animation_data.action = None
    for pb in rig.pose.bones:
        pb.location = (0.0, 0.0, 0.0)
        pb.rotation_quaternion = (1.0, 0.0, 0.0, 0.0)
        pb.scale = (1.0, 1.0, 1.0)
    bpy.context.view_layer.update()

    # 2. Export 3 General Skins (LOD0 + LOD1) bound to the shared skeleton
    skins_meta = {}
    for label, builder in [
        ("HanShuo", build_han_shuo),
        ("ShenHeng", build_shen_heng),
        ("LuQingheng", build_lu_qingheng),
    ]:
        hero_obj, weapons = builder(rig)
        merged = merge_weapons_into_skin(hero_obj, weapons, rig)
        merged.name = f"{label}_LOD0"
        lod0_info = export_skin_glb(rig, merged, OUT / f"{label}_LOD0.glb")

        lod1 = make_lod1(merged, rig, target_tris=460, name=f"{label}_LOD1")
        lod1_info = export_skin_glb(rig, lod1, OUT / f"{label}_LOD1.glb")
        skins_meta[label] = {"lod0": lod0_info, "lod1": lod1_info}

    # 3. Also export AI-Retopo Han Shuo (if available) to verify NormalMap + PBR on BAT!
    ai_blend = ROOT / "output" / "ai_retopo_pipeline" / "ai_retopo_pipeline.blend"
    if ai_blend.exists():
        # Append HanShuo_AI_8K mesh from ai_retopo_pipeline.blend cleanly onto our rig
        with bpy.data.libraries.load(str(ai_blend), link=False) as (data_from, data_to):
            if "HanShuo_AI_8K" in data_from.objects:
                data_to.objects = ["HanShuo_AI_8K"]
        ai_obj = bpy.data.objects.get("HanShuo_AI_8K")
        if ai_obj:
            bpy.context.scene.collection.objects.link(ai_obj)
            ai_obj.hide_viewport = False
            ai_obj.hide_render = False
            ai_obj.parent = rig
            ai_obj.modifiers.clear()
            ai_obj.modifiers.new("SharedRig", "ARMATURE").object = rig
            lod0_info = export_skin_glb(rig, ai_obj, OUT / "HanShuo_AI_LOD0.glb")
            ai_lod1 = make_lod1(ai_obj, rig, target_tris=520, name="HanShuo_AI_LOD1")
            lod1_info = export_skin_glb(rig, ai_lod1, OUT / "HanShuo_AI_LOD1.glb")
            skins_meta["HanShuo_AI"] = {"lod0": lod0_info, "lod1": lod1_info}

    manifest["skins"] = skins_meta
    (OUT / "bat_manifest.json").write_text(json.dumps(manifest, indent=2, ensure_ascii=False), encoding="utf-8")
    print(json.dumps(manifest, indent=2, ensure_ascii=False))


if __name__ == "__main__":
    main()
