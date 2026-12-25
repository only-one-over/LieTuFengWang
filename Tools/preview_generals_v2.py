"""Fast Blender EEVEE preview render of the 3 mocap-retargeted V2 general FBXs."""
import bpy, json, math
from pathlib import Path
from mathutils import Vector

bpy.ops.wm.read_factory_settings(use_empty=True)
scene = bpy.context.scene
scene.render.engine = "BLENDER_EEVEE_NEXT"
scene.render.resolution_x = 1280
scene.render.resolution_y = 720
scene.view_settings.view_transform = "Standard"

world = bpy.data.worlds.new("W")
scene.world = world
world.use_nodes = True
bg = world.node_tree.nodes["Background"]
bg.inputs[0].default_value = (0.34, 0.37, 0.42, 1.0)
bg.inputs[1].default_value = 1.15

def add_sun(name, rot, energy, col=(1, 1, 1)):
    ld = bpy.data.lights.new(name, "SUN")
    ld.energy = energy
    ld.color = col
    lo = bpy.data.objects.new(name, ld)
    lo.rotation_euler = rot
    scene.collection.objects.link(lo)

add_sun("Key", (math.radians(52), 0, math.radians(-30)), 2.4, (1.0, 0.96, 0.90))
add_sun("Fill", (math.radians(60), 0, math.radians(150)), 1.0, (0.86, 0.92, 1.0))

# Subtle ground grid plane at z=0 to verify exact foot grounding!
bpy.ops.mesh.primitive_plane_add(size=12.0, location=(0, 0, 0))
gnd = bpy.context.active_object
gnd.name = "_Floor"
gm = bpy.data.materials.new("FloorMat")
gm.use_nodes = True
gm.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.24, 0.25, 0.27, 1.0)
gm.node_tree.nodes["Principled BSDF"].inputs["Roughness"].default_value = 0.88
gnd.data.materials.append(gm)

shared = Path(r"E:\game-app\Assets\Art\Generals\SharedTextures")
def load_mat(name, col, tex=None, dbl=False):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    m.use_backface_culling = not dbl
    nt = m.node_tree
    bsdf = nt.nodes["Principled BSDF"]
    bsdf.inputs["Base Color"].default_value = (*col, 1)
    bsdf.inputs["Roughness"].default_value = 0.62
    if tex and Path(tex).exists():
        ti = nt.nodes.new("ShaderNodeTexImage")
        ti.image = bpy.data.images.load(str(tex), check_existing=False)
        nt.links.new(ti.outputs["Color"], bsdf.inputs["Base Color"])
    return m

def load_clips(gen):
    jp = Path(rf"E:\game-app\Assets\Art\Generals\{gen}\{gen}_clips.json")
    if not jp.exists():
        return {}
    data = json.loads(jp.read_text(encoding="utf-8"))
    return {c["name"]: c for c in data["clips"]}

CLIP_DB = {g: load_clips(g) for g in ("HanShuo", "ShenHeng", "LuQingheng")}

def clip_frame(gen, clip_name, norm_t):
    c = CLIP_DB.get(gen, {}).get(clip_name)
    if not c:
        return 1
    return int(round((c["first"] + 1) + (c["last"] - c["first"]) * norm_t))

def place_at_pose(gen, x, yaw_deg, clip_name, norm_t, show_lu_hand=False):
    before = set(scene.objects)
    bpy.ops.import_scene.fbx(filepath=rf"E:\game-app\Assets\Art\Generals\{gen}\{gen}.fbx")
    new = [o for o in scene.objects if o not in before]
    arm = next(o for o in new if o.type == "ARMATURE")
    # Evaluate exact requested frame, freeze pose by clearing animation_data
    f = clip_frame(gen, clip_name, norm_t)
    scene.frame_set(f)
    bpy.context.view_layer.update()
    saved_q = {pb.name: pb.rotation_quaternion.copy() for pb in arm.pose.bones}
    saved_e = {pb.name: pb.rotation_euler.copy() for pb in arm.pose.bones}
    saved_l = {pb.name: pb.location.copy() for pb in arm.pose.bones}
    saved_m = {pb.name: pb.rotation_mode for pb in arm.pose.bones}
    arm.animation_data_clear()
    arm.location = (0, 0, 0)
    arm.rotation_euler = (0, 0, 0)
    arm.scale = (1, 1, 1)
    for pb in arm.pose.bones:
        pb.rotation_mode = saved_m[pb.name]
        pb.rotation_quaternion = saved_q[pb.name]
        pb.rotation_euler = saved_e[pb.name]
        pb.location = saved_l[pb.name]

    wrap = bpy.data.objects.new(f"Wrap_{gen}_{x}", None)
    wrap.location = (x, 0, 0)
    wrap.rotation_euler = (0, 0, math.radians(yaw_deg))
    scene.collection.objects.link(wrap)
    arm.parent = wrap

    tex = Path(rf"E:\game-app\Assets\Art\Generals\{gen}\Textures\{gen}_BaseColor_2048.png")
    head_tex = Path(rf"E:\game-app\Assets\Art\Generals\{gen}\Textures\{gen}_Head_BaseColor_1024.png")
    for o in new:
        if o.type != "MESH":
            continue
        bn = o.name.split(".")[0]
        if gen == "LuQingheng" and bn == "Weapon_LuBlade":
            o.hide_render = not show_lu_hand
        if gen == "LuQingheng" and bn == "Weapon_LuBlade_Hip":
            o.hide_render = show_lu_hand
        for i, sl in enumerate(o.material_slots):
            mn = sl.material.name.split(".")[0] if sl.material else ""
            if mn == f"{gen}_Head" and head_tex.exists():
                o.material_slots[i].material = load_mat(f"{gen}_hm", (1, 1, 1), head_tex)
            elif mn == f"{gen}_PBR":
                o.material_slots[i].material = load_mat(f"{gen}_m", (1, 1, 1), tex)
            elif (shared / f"{mn}.png").exists():
                o.material_slots[i].material = load_mat(mn, (1, 1, 1), shared / f"{mn}.png", dbl=True)
            elif mn == "blade":
                o.material_slots[i].material = load_mat("blade", (0.85, 0.88, 0.92))
            elif mn == "gold":
                o.material_slots[i].material = load_mat("gold", (0.86, 0.66, 0.24))
            elif mn in ("leather", "wood"):
                o.material_slots[i].material = load_mat(mn, (0.42, 0.27, 0.16))
            elif mn == "leather_dark":
                o.material_slots[i].material = load_mat(mn, (0.18, 0.12, 0.09))
            elif mn == "cream":
                o.material_slots[i].material = load_mat(mn, (0.88, 0.82, 0.70))

cd = bpy.data.cameras.new("Cam")
cd.lens = 48
cam = bpy.data.objects.new("Cam", cd)
scene.collection.objects.link(cam)
scene.camera = cam

def render_shot(fname, items, cam_y=-5.8, cam_z=1.22, tgt_z=0.95):
    for o in [x for x in list(scene.objects) if x.type in ("MESH", "ARMATURE", "EMPTY") and x.name != "_Floor"]:
        bpy.data.objects.remove(o, do_unlink=True)
    for gen, x, yaw, cname, nt, sh in items:
        place_at_pose(gen, x, yaw, cname, nt, sh)
    bpy.context.view_layer.update()
    cam.location = (0, cam_y, cam_z)
    cam.rotation_euler = (Vector((0, 0, tgt_z)) - cam.location).to_track_quat("-Z", "Y").to_euler()
    scene.render.filepath = rf"E:\game-app\Tools\GeneralsV2_Work\{fname}"
    bpy.ops.render.render(write_still=True)

if __name__ == "__main__":
    render_shot("prev_front_idle.png", [
        ("HanShuo", -1.45, 0, "idle", 0.3, False),
        ("ShenHeng", 0.0, 0, "idle", 0.3, False),
        ("LuQingheng", 1.45, 0, "idle", 0.3, False),
    ])
    render_shot("prev_back_idle.png", [
        ("HanShuo", -1.45, 180, "idle", 0.3, False),
        ("ShenHeng", 0.0, 180, "idle", 0.3, False),
        ("LuQingheng", 1.45, 180, "idle", 0.3, False),
    ])
    render_shot("prev_heads_after.png", [
        ("HanShuo", -1.10, 22, "idle", 0.3, False),
        ("ShenHeng", 0.0, 18, "idle", 0.3, False),
        ("LuQingheng", 0.98, -4, "idle", 0.3, False),
    ], cam_y=-3.35, cam_z=1.52, tgt_z=1.48)
    render_shot("prev_action_slash.png", [
        ("HanShuo", -1.60, -22, "right", 0.42, False),
        ("ShenHeng", 0.0, -22, "right", 0.42, False),
        ("LuQingheng", 1.60, 22, "right", 0.45, True),
    ])
    render_shot("prev_lu_bow.png", [
        ("LuQingheng", -0.80, -32, "bow_draw", 0.50, False),
        ("LuQingheng", 0.80, 32, "bow_draw", 0.50, False),
    ], cam_y=-4.2, cam_z=1.12, tgt_z=0.98)
    print("PREVIEW DONE")
