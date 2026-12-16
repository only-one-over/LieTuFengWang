"""Build a static, recolored RiverMarch cavalry study in a standalone bpy process."""
import argparse
import base64
import json
import sys
from pathlib import Path

import bpy
import numpy as np
from mathutils import Vector

ROOT = Path(__file__).resolve().parent
sys.path.insert(0, str(ROOT.parent / "tools/art"))
from forms import PALETTE


def sample_colors(config):
    recipe = json.loads(config.read_text(encoding="utf-8-sig"))
    image = bpy.data.images.load(str((config.parent / recipe["image"]).resolve()))
    # Read encoded RGB bytes consistently, then linearize once for the shader.
    image.colorspace_settings.name = "Non-Color"
    w, h = image.size
    pixels = np.empty(w * h * 4, dtype=np.float32)
    image.pixels.foreach_get(pixels)
    pixels = pixels.reshape(h, w, 4)[::-1]
    colors = {}
    for key, (x, y, right, bottom) in recipe["samples"].items():
        if key not in PALETTE or not (0 <= x < right <= w and 0 <= y < bottom <= h):
            raise ValueError(f"Invalid sample {key} for {w}x{h}")
        patch = pixels[y:bottom, x:right]
        rgb = patch[patch[:, :, 3] > 0.5, :3]
        if not len(rgb):
            raise ValueError(f"Transparent sample: {key}")
        colors[key] = np.quantile(rgb, 0.72, axis=0).clip(0, 1)
    bpy.data.images.remove(image)
    return colors


def materials(palette, samples):
    if palette != [int(c, 16) for c in PALETTE.values()]:
        raise ValueError("Catalog and template palettes differ")
    result = []
    for key, color in PALETTE.items():
        srgb = np.array(list(bytes.fromhex(color))) / 255
        srgb = samples.get(key, srgb)
        linear = np.where(srgb <= .04045, srgb / 12.92, ((srgb + .055) / 1.055) ** 2.4)
        mat = bpy.data.materials.new(key)
        mat.diffuse_color = (*linear, 1)
        mat.use_nodes = True
        shader = mat.node_tree.nodes["Principled BSDF"]
        shader.inputs["Base Color"].default_value = mat.diffuse_color
        shader.inputs["Roughness"].default_value = .42 if key in ("steel", "trim") else .8
        result.append(mat)
    return result


def add_pose(name, data, frame, height, mats):
    vat = np.frombuffer(base64.b64decode(data["vat"]), dtype="<i2")
    xyz = vat.reshape(data["frames"], len(data["color"]), 3)[frame]
    points = xyz[:, [0, 2, 1]] * [0.001, -0.001, 0.001]
    if name == "horse":
        # The template's two long rein strips extend past the muzzle and saddle.
        reins = (np.array(data["color"]) == list(PALETTE).index("ink")) & (points[:, 2] < 1.95)
        if reins.sum() == 16:
            t = (points[reins, 1] + .76) / 2.62
            points[reins, 1] = .45 + t * .99
            points[reins, 2] += (1 - t) * .20
    faces = np.array(data["indices"]).reshape(-1, 3)
    mesh = bpy.data.meshes.new(name)
    mesh.from_pydata(points.tolist(), [], faces.tolist())
    for mat in mats:
        mesh.materials.append(mat)
    for poly in mesh.polygons:
        poly.material_index = data["color"][poly.vertices[0]]
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    obj.location.z = height
    return len(faces)


def studio(scene):
    scene.world = bpy.data.worlds.new("Studio")
    scene.world.color = (.36, .39, .44)
    target = Vector((0, 0, 1.45))
    for kind, location in [("CAMERA", (5, 6, 3.6)), ("AREA", (3, 4, 6)), ("AREA", (-3, -3, 4))]:
        if kind == "CAMERA":
            data = bpy.data.cameras.new("Preview")
            data.type = "ORTHO"
            data.ortho_scale = 4.5
        else:
            data = bpy.data.lights.new("Softbox", kind)
            data.energy = 620
            data.shape = "DISK"
            data.size = 4
        obj = bpy.data.objects.new(data.name, data)
        scene.collection.objects.link(obj)
        obj.location = location
        obj.rotation_euler = (target - obj.location).to_track_quat("-Z", "Y").to_euler()
        if kind == "CAMERA":
            scene.camera = obj
    scene.render.engine = "CYCLES"
    scene.cycles.samples = 6
    scene.render.resolution_x = 800
    scene.render.resolution_y = 800
    scene.render.resolution_percentage = 100


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("recipe", nargs="?", type=Path, default=ROOT / "input/hanshuo.json")
    args = parser.parse_args()
    out = ROOT / "output" / args.recipe.stem
    out.mkdir(parents=True, exist_ok=True)
    catalog = json.loads((ROOT.parent / "src/generated/catalog.json").read_bytes())
    bpy.ops.wm.read_factory_settings(use_empty=True)
    samples = sample_colors(args.recipe)
    mats = materials(catalog["palette"], samples)
    gait = catalog["gaits"]["idle"]["start"]
    seat = catalog["saddleSocket"][gait][1] - .84
    counts = {}
    for name, frame, height in [("horse", gait, 0), ("guardRide", catalog["clips"]["idle"]["start"], seat)]:
        counts[name] = add_pose(name, catalog["models"][name]["lods"][0], frame, height, mats)
    colors = {}
    for mat in mats:
        rgb = np.array(mat.diffuse_color[:3])
        srgb = np.where(rgb <= .0031308, 12.92 * rgb, 1.055 * rgb ** (1 / 2.4) - .055)
        colors[mat.name] = "#" + bytes(np.rint(srgb * 255).astype("uint8")).hex()
    report = {"triangles": counts, "sampled": list(samples), "palette": colors}
    (out / "palette.json").write_text(json.dumps(report, indent=2), encoding="utf-8")
    bpy.ops.export_scene.gltf(filepath=str(out / "cavalry.glb"), export_format="GLB", export_animations=False)
    scene = bpy.context.scene
    studio(scene)
    scene.render.filepath = "//preview.png"
    bpy.context.preferences.filepaths.save_version = 0
    bpy.ops.wm.save_as_mainfile(filepath=str(out / "cavalry.blend"), compress=True, relative_remap=False)
    bpy.ops.render.render(write_still=True)


if __name__ == "__main__":
    main()

