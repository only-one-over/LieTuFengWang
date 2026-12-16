"""Export RiverMarch Hunyuan3D-2 Mini Generals (HanShuo, ShenHeng, LuQingheng)
AND a rigged Three Kingdoms Armored Infantry Soldier (Soldier.fbx)
with full 184-frame 19-clip animations + Unity-native URP PBR textures
into E:\\game-app\\Assets\\Art\\.

Run from e:\\game:
    .\\.asset-env\\Scripts\\python.exe -B .\\asset_tool\\export_unity_generals.py
"""
from __future__ import annotations

import math
import shutil
import sys
from pathlib import Path

import bpy
import numpy as np

ROOT = Path(__file__).resolve().parent
PROJECT = ROOT.parent
BAT_DIR = PROJECT / "public" / "bat"
UNITY_ROOT = Path(r"E:\game-app")
UNITY_ART = UNITY_ROOT / "Assets" / "Art" / "Generals"
UNITY_SOLDIERS = UNITY_ROOT / "Assets" / "Art" / "Soldiers"
UNITY_BAT = UNITY_ROOT / "Assets" / "StreamingAssets" / "BAT"

sys.path.insert(0, str(ROOT))
from build_game_heroes import bake_full_game_animations, _place_weapon_in_hand
from rigged_generals import (
    SkinBuilder,
    build_limbs,
    build_sculpted_head,
    build_weapon_hanjian,
    create_shared_rig,
)


def repack_orm_for_unity(tex_dir: Path, name: str) -> None:
    """Convert glTF ORM (R=AO, G=Roughness, B=Metallic) into Unity URP Lit maps
    using Blender's built-in image buffer + numpy (no PIL needed):
    - {name}_MetallicSmoothness_1024.png (RGB=Metallic, A=1-Roughness)
    - {name}_AO_1024.png (RGB=AO)
    """
    orm_path = tex_dir / f"{name}_ORM_1024.png"
    if not orm_path.exists():
        cands = list(tex_dir.glob("*ORM*.png"))
        if not cands:
            return
        orm_path = cands[0]

    src_img = bpy.data.images.load(str(orm_path), check_existing=False)
    w, h = src_img.size[0], src_img.size[1]
    if w == 0 or h == 0:
        return
    px = np.empty(w * h * 4, dtype=np.float32)
    src_img.pixels.foreach_get(px)
    rgba = px.reshape((h, w, 4))

    ao = np.clip(rgba[:, :, 0], 0.0, 1.0)
    rough = np.clip(rgba[:, :, 1], 0.0, 1.0)
    metal = np.clip(rgba[:, :, 2], 0.0, 1.0)
    smooth = np.clip(1.0 - rough, 0.08, 0.90)

    ms_img = bpy.data.images.new(f"{name}_MetallicSmoothness", width=w, height=h, alpha=True)
    ms_img.colorspace_settings.name = "Non-Color"
    ms_rgba = np.stack([metal, metal, metal, smooth], axis=-1).astype(np.float32)
    ms_img.pixels.foreach_set(ms_rgba.ravel())
    ms_img.filepath_raw = str(tex_dir / f"{name}_MetallicSmoothness_1024.png")
    ms_img.file_format = "PNG"
    ms_img.save()

    ao_img = bpy.data.images.new(f"{name}_AO", width=w, height=h, alpha=False)
    ao_img.colorspace_settings.name = "Non-Color"
    ao_rgba = np.stack([ao, ao, ao, np.ones_like(ao)], axis=-1).astype(np.float32)
    ao_img.pixels.foreach_set(ao_rgba.ravel())
    ao_img.filepath_raw = str(tex_dir / f"{name}_AO_1024.png")
    ao_img.file_format = "PNG"
    ao_img.save()


def export_general_to_unity(name: str) -> None:
    glb_path = BAT_DIR / f"{name}_LOD0.glb"
    assert glb_path.exists(), f"Missing {glb_path}"

    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=str(glb_path))

    arm = next((o for o in bpy.context.scene.objects if o.type == "ARMATURE"), None)
    assert arm is not None, f"No armature in {glb_path}"

    # CRITICAL FIX: Remove glTF helper objects (like the 2m Icosphere bone shape!) that are NOT parented to the armature!
    trash = [o for o in list(bpy.context.scene.objects) if o != arm and o.parent != arm]
    for obj in trash:
        print(f"  [Clean] Removing stray glTF helper object: {obj.name} ({obj.type})")
        bpy.data.objects.remove(obj, do_unlink=True)

    # Attach our full 184-frame 19-clip game animations onto the imported armature
    clips_meta, total_frames = bake_full_game_animations(arm)

    out_dir = UNITY_ART / name
    tex_dir = out_dir / "Textures"
    tex_dir.mkdir(parents=True, exist_ok=True)

    # Save embedded textures cleanly into Textures/
    for img in bpy.data.images:
        if img.size[0] == 0:
            continue
        clean_name = img.name.split(".")[0]
        if not clean_name.lower().endswith(".png"):
            clean_name += ".png"
        dst = tex_dir / clean_name
        img.filepath_raw = str(dst)
        img.file_format = "PNG"
        img.save()

    repack_orm_for_unity(tex_dir, name)

    # Select ONLY the armature + its actual child skinned meshes
    bpy.ops.object.select_all(action="DESELECT")
    arm.select_set(True)
    exported_meshes = []
    for o in bpy.context.scene.objects:
        if o.type == "MESH" and o.parent == arm:
            o.select_set(True)
            exported_meshes.append(o.name)
    bpy.context.view_layer.objects.active = arm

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
    print(
        f"[Unity FBX] {name} -> {fbx_path} ({fbx_path.stat().st_size / 1024:.1f} KB, "
        f"meshes={exported_meshes}, {total_frames} frames, {len(clips_meta)} clips)"
    )


def build_infantry_shield(rig: bpy.types.Object, name: str = "Soldier_Shield") -> bpy.types.Object:
    """Build a curved Three Kingdoms Han infantry wooden/iron-rimmed tower shield."""
    sb = SkinBuilder(name)
    # Build upright curved rectangular shield centered around local origin (grip at origin)
    w_half = 0.24
    h_half = 0.42
    curve = 0.06
    thick = 0.025
    segs = 6

    # Outer & inner wooden face
    rows_z = [-h_half, -h_half * 0.45, 0.0, h_half * 0.45, h_half]
    # Use ribbon_shell for clean curved double-sided shield body
    rows = [(0.0, -0.04, z, w_half * (0.90 if abs(z) > h_half * 0.8 else 1.0), curve) for z in rows_z]
    sb.ribbon_shell("wood", "leather_dark", rows, "hand_L", segs=segs, thickness=thick, smooth=False)

    # Central iron shield boss (dome in front)
    sb.sphere("iron", 0.0, -0.055, 0.0, 0.09, 0.045, 0.11, "hand_L", n=10, rings=5)
    # Top and bottom iron rim bars
    for rz in (-h_half + 0.025, h_half - 0.025):
        rim_rows = [
            (0.0, -0.05, rz - 0.022, w_half * 0.94, curve + 0.004),
            (0.0, -0.05, rz + 0.022, w_half * 0.94, curve + 0.004),
        ]
        sb.ribbon_shell("iron", "iron", rim_rows, "hand_L", segs=segs, thickness=0.032, smooth=False)

    obj = sb.build_object(None)
    return _place_weapon_in_hand(
        obj,
        rig,
        hand_pos=(0.33, -0.06, 0.84),
        rot_xyz=(math.radians(8.0), math.radians(10.0), math.radians(-58.0)),
        bone_name="hand_L",
        scale=1.0,
    )


def export_soldier_to_unity() -> None:
    """Build and export a clean, rigged Three Kingdoms Armored Infantryman FBX (Soldier.fbx)
    bound to the exact same 27-bone RiverMarch_Rig + 184-frame 19-clip animations!
    Material slots:
      - teal        -> remapped to Ally/Enemy team tunic cloth in Unity URP
      - iron        -> remapped to Ally bronze / Enemy blackened iron armor
      - gold        -> brass/gold trim & helmet finial
      - leather     -> waist belt, straps, boots
      - skin_han    -> face & hands
      - blade / wood / leather_dark -> weapon & shield
    """
    bpy.ops.wm.read_factory_settings(use_empty=True)
    rig = create_shared_rig("RiverMarch_Rig")

    sb = SkinBuilder("Soldier_Body")
    # 1. Sculpted head + neck
    build_sculpted_head(sb, face_mat="skin_han", skin_mat="skin_han", width=0.112, depth=0.118, height_scale=0.90)

    # 2. Han crested iron helmet (兜鍪) + neck guard + crest plume
    sb.loft(
        "iron",
        [
            (0.0, 0.004, 1.655, 0.128, 0.136),
            (0.0, 0.004, 1.715, 0.132, 0.140),
            (0.0, 0.006, 1.785, 0.112, 0.120),
            (0.0, 0.008, 1.835, 0.068, 0.072),
            (0.0, 0.008, 1.862, 0.022, 0.024),
        ],
        "head",
        n=14,
        smooth=True,
        cap_bottom=True,
        cap_top=True,
    )
    # Helmet brow band + gold finial spike
    sb.loft(
        "gold",
        [
            (0.0, -0.002, 1.650, 0.133, 0.142),
            (0.0, -0.002, 1.676, 0.134, 0.143),
        ],
        "head",
        n=14,
        smooth=False,
    )
    sb.loft(
        "gold",
        [
            (0.0, 0.008, 1.855, 0.020, 0.020),
            (0.0, 0.008, 1.925, 0.006, 0.006),
        ],
        "head",
        n=8,
        smooth=False,
        cap_top=True,
    )
    # Short helmet tassel (team colored)
    sb.loft(
        "teal",
        [
            (0.0, 0.015, 1.915, 0.022, 0.024),
            (0.0, 0.085, 1.875, 0.030, 0.028),
            (0.0, 0.155, 1.790, 0.016, 0.018),
        ],
        "plume",
        n=8,
        smooth=True,
        cap_top=True,
    )
    # Neck lamellar guard (back half)
    sb.ribbon_shell(
        "iron",
        "leather_dark",
        [
            (0.0, 0.122, 1.665, 0.118, 0.055),
            (0.0, 0.140, 1.575, 0.132, 0.060),
            (0.0, 0.155, 1.495, 0.142, 0.062),
        ],
        "head",
        segs=8,
        thickness=0.014,
        smooth=False,
    )

    # 3. Torso: team-colored under-tunic + Han lamellar cuirass (札甲) + waist belt + battle skirt (战裙)
    sb.loft(
        "teal",
        [
            (0.0, 0.0, 0.62, 0.215, 0.165),
            (0.0, 0.0, 0.78, 0.185, 0.142),
            (0.0, 0.0, 0.94, 0.158, 0.122),
            (0.0, 0.0, 1.12, 0.168, 0.128),
            (0.0, 0.0, 1.36, 0.198, 0.136),
            (0.0, 0.0, 1.47, 0.138, 0.105),
        ],
        "torso",
        n=14,
        smooth=True,
        cap_bottom=True,
        cap_top=True,
    )
    # Lamellar chest armor shell over torso
    sb.loft(
        "iron",
        [
            (0.0, 0.0, 0.96, 0.172, 0.135),
            (0.0, 0.0, 1.09, 0.182, 0.142),
            (0.0, 0.0, 1.24, 0.206, 0.154),
            (0.0, 0.0, 1.39, 0.212, 0.152),
            (0.0, 0.0, 1.45, 0.165, 0.122),
        ],
        "torso",
        n=14,
        shape="hex",
        smooth=False,
        cap_bottom=True,
        cap_top=True,
    )
    # Leather waist belt + brass buckle
    sb.loft(
        "leather",
        [
            (0.0, 0.0, 0.915, 0.178, 0.142),
            (0.0, 0.0, 0.990, 0.178, 0.142),
        ],
        "torso",
        n=14,
        smooth=False,
    )
    sb.sphere("gold", 0.0, -0.145, 0.952, 0.042, 0.018, 0.036, "torso", n=8, rings=4)

    # Tasset armor plates (left, right, front)
    for sx in (-1.0, 1.0):
        sb.loft(
            "iron",
            [
                (sx * 0.165, 0.0, 0.72, 0.068, 0.115),
                (sx * 0.155, 0.0, 0.91, 0.062, 0.108),
            ],
            "skirt",
            n=10,
            smooth=False,
            cap_bottom=True,
            cap_top=True,
        )
    # Shoulder pauldrons (肩甲)
    for sx in (-1.0, 1.0):
        sb.loft(
            "iron",
            [
                (sx * 0.245, 0.005, 1.255, 0.095, 0.105),
                (sx * 0.228, 0.005, 1.355, 0.098, 0.110),
                (sx * 0.195, 0.005, 1.430, 0.082, 0.092),
            ],
            "arm_L" if sx > 0 else "arm_R",
            n=10,
            smooth=False,
            cap_bottom=True,
            cap_top=True,
        )

    # 4. Anatomical arms & legs (team sleeves, armored bracers/greaves, dark leather boots)
    build_limbs(
        sb,
        arm_sleeve_mat="teal",
        bracer_mat="iron",
        trim_mat="gold",
        skin_mat="skin_han",
        pant_mat="leather_dark",
        boot_mat="leather",
        greave_mat="iron",
        arm_scale=0.98,
        leg_scale=1.0,
        stance_x=0.115,
        arm_x_off=0.005,
        boot_top_z=0.44,
        heavy_boots=True,
    )

    body_obj = sb.build_object(rig)

    # 5. Infantry sword in hand_R + Curved Tower Shield in hand_L
    blade = build_weapon_hanjian(rig, "Soldier_Blade")
    blade = _place_weapon_in_hand(
        blade,
        rig,
        hand_pos=(-0.295, -0.03, 0.79),
        rot_xyz=(math.radians(125.0), 0.0, 0.0),
        bone_name="hand_R",
        scale=0.96,
    )
    shield = build_infantry_shield(rig, "Soldier_Shield")

    # 6. Attach ALL 184-frame 19-clip animations!
    clips_meta, total_frames = bake_full_game_animations(rig)

    # Export clean FBX facing +Z in Unity
    UNITY_SOLDIERS.mkdir(parents=True, exist_ok=True)
    bpy.ops.object.select_all(action="DESELECT")
    rig.select_set(True)
    body_obj.select_set(True)
    blade.select_set(True)
    shield.select_set(True)
    bpy.context.view_layer.objects.active = rig

    fbx_path = UNITY_SOLDIERS / "Soldier.fbx"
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
    tris = sum(len(o.data.polygons) for o in (body_obj, blade, shield))
    print(
        f"[Unity Soldier FBX] Soldier -> {fbx_path} ({fbx_path.stat().st_size / 1024:.1f} KB, "
        f"{tris} polys, {total_frames} frames, {len(clips_meta)} clips)"
    )


def main() -> None:
    UNITY_ART.mkdir(parents=True, exist_ok=True)
    UNITY_BAT.mkdir(parents=True, exist_ok=True)

    for name in ("HanShuo", "ShenHeng", "LuQingheng"):
        export_general_to_unity(name)

    export_soldier_to_unity()

    # Copy shared 116 KB BAT binary & manifest for Unity GPU Instancing crowd shader
    for fname in ("bat_rig.bin", "bat_manifest.json"):
        src = BAT_DIR / fname
        if src.exists():
            shutil.copy2(src, UNITY_BAT / fname)
    print("[Unity BAT] Copied bat_rig.bin + bat_manifest.json to Assets/StreamingAssets/BAT/")


if __name__ == "__main__":
    main()
