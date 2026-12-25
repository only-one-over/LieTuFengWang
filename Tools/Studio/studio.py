"""Local batch runner for RiverMarch. Run in a fresh Python process with bpy."""
import argparse
from datetime import datetime
import hashlib
import json
from pathlib import Path
import sys

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
LIB = json.loads((HERE / "library.json").read_text(encoding="utf8"))
OUTPUT = ROOT / "Artifacts" / "Studio"


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def pack_colors(out, obj):
    """Bake solid RM colors to one shared 32px palette, with stable UV cell centers."""
    import bpy
    colors = list(LIB["materials"].items())
    if len(colors) > 8:
        raise ValueError("32px palette supports eight swatches")
    tex = bpy.data.images.new("RM_Palette", width=32, height=32)
    row = []
    centers = {}
    for i, (name, rgb) in enumerate(colors):
        centers["RM_"+name] = ((i+.5)/8, .5)
        row.extend([*(v/255 for v in bytes.fromhex(rgb)), 1.0]*4)
    tex.pixels.foreach_set((row + [0,0,0,1]*(32-len(row)//4))*32)
    tex.filepath_raw = str(out/"palette.png")
    tex.file_format = "PNG"
    tex.save()
    mesh = obj.data
    while mesh.uv_layers:
        mesh.uv_layers.remove(mesh.uv_layers[0])
    uv = mesh.uv_layers.new(name="UVMap")
    for face in mesh.polygons:
        color = centers[mesh.materials[face.material_index].name]
        for corner in face.loop_indices:
            uv.data[corner].uv = color
    mat = bpy.data.materials.new("RM_Palette")
    mat.use_nodes = True
    tree = mat.node_tree
    image = tree.nodes.new("ShaderNodeTexImage")
    image.image = tex
    image.interpolation = "Closest"
    tree.links.new(image.outputs["Color"], tree.nodes["Principled BSDF"].inputs["Base Color"])
    mesh.materials.clear()
    mesh.materials.append(mat)


def inspect(obj):
    from vendor.qa_mesh import _mesh_world, _islands
    bm = _mesh_world(obj, True)
    try:
        return dict(triangles=sum(len(f.verts)-2 for f in bm.faces),
                    slots=len(obj.material_slots), islands=len(set(_islands(bm))),
                    open_or_nonmanifold=sum(not e.is_manifold for e in bm.edges),
                    degenerate=sum(f.calc_area() < 1e-12 for f in bm.faces),
                    floor=round(min(v.co.z for v in bm.verts), 5))
    finally:
        bm.free()


def render(out, objects, front):
    import bpy
    from mathutils import Vector
    from vendor.render_evidence import create_contact_sheet
    scene = bpy.context.scene
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 6
    scene.cycles.use_denoising = True
    scene.render.resolution_percentage = 100
    scene.render.resolution_x = scene.render.resolution_y = 448
    scene.world = bpy.data.worlds.new("Neutral")
    scene.world.color = (.21, .235, .27)
    corners = [ob.matrix_world @ Vector(p) for ob in objects for p in ob.bound_box]
    center = Vector([(min(axis)+max(axis))/2 for axis in zip(*corners)])
    diameter = 2 * max((v-center).length for v in corners)
    for direction, power in [((-2,-3,4), 360), ((2,1,3), 290)]:
        bpy.ops.object.light_add(type="AREA", location=center+Vector(direction)*diameter*.45)
        light = bpy.context.object
        light.rotation_euler = (center-light.location).to_track_quat("-Z","Y").to_euler()
        light.data.energy = power*diameter**2
        light.data.size = diameter
    bpy.ops.object.camera_add()
    cam = scene.camera = bpy.context.object
    cam.data.type = "ORTHO"
    cam.data.ortho_scale = diameter * 1.02
    paths = []
    for label, xyz in [("front",(0,-1,0)), ("angle",(1,-1.65,.65)), ("back",(-1,1.65,.35))]:
        if front == "+Y":
            xyz = (-xyz[0], -xyz[1], xyz[2])
        cam.location = center + Vector(xyz)*diameter*2
        cam.rotation_euler = (center-cam.location).to_track_quat("-Z","Y").to_euler()
        paths.append(out/(label+".png"))
        scene.render.filepath = str(paths[-1])
        bpy.ops.render.render(write_still=True)
    create_contact_sheet(paths, out/"sheet.png", 448)


def load_model(key, report):
    import bpy
    entry = LIB["models"][key]
    path = ROOT / entry["file"]
    if not path.is_file():
        raise FileNotFoundError(path)
    bpy.ops.import_scene.fbx(filepath=str(path), use_anim=False, automatic_bone_orientation=False)
    meshes = [o for o in bpy.context.scene.objects if o.type=="MESH"]
    if "parts" in entry:
        for obj in meshes:
            obj.hide_render = obj.name not in entry["parts"]
        meshes = [o for o in meshes if not o.hide_render]
        if len(meshes) != len(entry["parts"]):
            raise ValueError("Missing modular parts in "+key)
    for obj in bpy.context.scene.objects:
        if obj.type == "ARMATURE":
            obj.data.pose_position = "REST"
    if "proof" in entry:
        proof = (path.parent / entry["proof"]).resolve()
        if entry["license"] not in proof.read_text(encoding="utf8"):
            raise ValueError("Check local license for "+key)
        report["license_sha256"] = digest(proof)
    if "albedo" in entry and report["settings"]["action"] == "preview":
        texture = (path.parent / entry["albedo"]).resolve()
        report["albedo_sha256"] = digest(texture)
        mat = bpy.data.materials.new("Preview")
        mat.use_nodes = True
        tree = mat.node_tree
        node = tree.nodes.new("ShaderNodeTexImage")
        node.image = bpy.data.images.load(str(texture))
        tree.links.new(node.outputs["Color"], tree.nodes["Principled BSDF"].inputs["Base Color"])
        for obj in meshes:
            obj.data.materials.clear()
            obj.data.materials.append(mat)
    report["parts"] = [o.name for o in meshes]
    bpy.context.view_layer.update()
    return meshes


def run(args, out, report):
    import bpy
    from models import RECIPES, palette
    if not bpy.app.background or bpy.data.filepath:
        raise RuntimeError("Use an isolated bpy Python process")
    bpy.ops.wm.read_factory_settings(use_empty=True)
    report["blender"] = bpy.app.version_string
    key = args.asset
    if args.action == "rig":
        key = LIB["rigs"][key]["model"]
    item = LIB["models"][key]
    if "file" in item:
        report["source_sha256"] = digest(ROOT/item["file"])
        meshes = load_model(key, report)
        if args.action == "rig":
            rig, = [o for o in bpy.context.scene.objects if o.type == "ARMATURE"]
            rig.data.pose_position = "POSE"
            for bone in rig.pose.bones:
                bone.matrix_basis.identity()
            report["parents"] = {b.name:b.parent.name if b.parent else None for b in rig.data.bones}
            if not report["parents"]:
                raise ValueError("Empty armature")
            for obj in list(bpy.context.scene.objects):
                if obj != rig:
                    bpy.data.objects.remove(obj, do_unlink=True)
            bpy.data.orphans_purge(do_recursive=True)
            bpy.ops.wm.save_as_mainfile(filepath=str(out/"rig.blend"))
            return
    else:
        meshes = [RECIPES[item["recipe"]](palette(LIB["materials"]),args.faction,args.segments)]
    bpy.context.view_layer.update()
    if not meshes:
        raise ValueError("No mesh")
    checks = [inspect(o) for o in meshes]
    report["geometry"] = checks
    report["triangles"] = sum(c["triangles"] for c in checks)
    if args.action == "build":
        c = checks[0]
        if (not 0 < c["triangles"] <= item["triangles"] or not 0 < c["slots"] <= item["slots"]
                or c["degenerate"] or c["open_or_nonmanifold"] or abs(c["floor"]) > .002):
            raise ValueError(f"Prop QA failed: {c}")
        bpy.ops.wm.save_as_mainfile(filepath=str(out/"model.blend"))
        pack_colors(out, meshes[0])
        bpy.ops.object.select_all(action="DESELECT")
        meshes[0].select_set(True)
        bpy.ops.export_scene.fbx(filepath=str(out/"model.fbx"), use_selection=True,
            apply_scale_options="FBX_SCALE_ALL", axis_forward="-Z", axis_up="Y",
            bake_space_transform=True, add_leaf_bones=False, bake_anim=False, path_mode="RELATIVE")
        report["fbx_sha256"] = digest(out/"model.fbx")
        report["palette_sha256"] = digest(out/"palette.png")
        bpy.ops.wm.read_factory_settings(use_empty=True)
        bpy.ops.import_scene.fbx(filepath=str(out/"model.fbx"), use_anim=False)
        bpy.context.view_layer.update()
        meshes = [o for o in bpy.context.scene.objects if o.type=="MESH"]
        obj, = meshes
        result = report["roundtrip"] = inspect(obj)
        if (result["triangles"] != c["triangles"] or result["slots"] != 1
                or not obj.data.uv_layers or abs(result["floor"]) > .002
                or not any(n.type == "TEX_IMAGE" and n.image and n.image.has_data
                           for n in obj.data.materials[0].node_tree.nodes)):
            raise ValueError(f"FBX round trip failed: {result}")
    render(out, meshes, item.get("front", "-Y"))
    report["visual_review"] = "pending"


def main():
    parser = argparse.ArgumentParser()
    sub = parser.add_subparsers(dest="action", required=True)
    sub.add_parser("list")
    for cmd, group, field in [("build","models","recipe"), ("preview","models","file"), ("rig","rigs","model")]:
        p = sub.add_parser(cmd)
        p.add_argument("asset", choices=[k for k,v in LIB[group].items() if field in v])
        if cmd == "build":
            p.add_argument("--faction", choices=("wei","shu","wu"), default="wu")
            p.add_argument("--segments", type=int, choices=(12,16,20,24), default=16)
    args = parser.parse_args()
    if args.action == "list":
        print(json.dumps(LIB, indent=2))
        return
    sys.path.insert(0, str(HERE.parent))
    out = OUTPUT / (datetime.now().strftime("%Y%m%d-%H%M%S-%f")+"-"+args.asset)
    out.mkdir(parents=True, exist_ok=False)
    report = dict(settings=vars(args), library_sha256=digest(HERE/"library.json"),
                  recipe_sha256=digest(HERE/"models.py"), renderer_sha256=digest(Path(__file__)))
    try:
        run(args, out, report)
        report["status"] = "completed"
    except Exception as error:
        report.update(status="failed", error=str(error))
        raise
    finally:
        (out/"report.json").write_text(json.dumps(report, indent=2), encoding="utf8")
        print(out)


if __name__ == "__main__":
    main()
