"""Render pixel-exact 1024x1024 orthographic flat-lit front head references for HD portrait restoration,
plus a tight 3-general BEFORE bust close-up from the current Unity FBXs."""
import json
import math
import sys
from pathlib import Path

import bpy
import numpy as np
from mathutils import Vector

TOOLS_DIR = Path(r"E:\game-app\Tools")
if str(TOOLS_DIR) not in sys.path:
    sys.path.insert(0, str(TOOLS_DIR))

from build_unity_generals_v2 import CHAR_PROFILES, WORK_DIR, _save_png, load_and_normalize_hy3d, load_rgba_topdown

# Per-general orthographic head framing & clean neck material split height (world meters, Z-up, -Y forward)
# z_neck_cut sits cleanly at the chin/beard/collar line so the Head/Body seam stays tucked and invisible!
HEAD_SPECS = {
    "HanShuo": dict(
        z_bot=1.34, z_top=2.04, x_pad=0.05,
        z_neck_cut=1.50, head_rx_max=0.25,
        hd_z_min=1.40,   # allow crisp HD beard/wolf-rim projection slightly onto upper collar
    ),
    "ShenHeng": dict(
        z_bot=1.32, z_top=2.06, x_pad=0.05,
        z_neck_cut=1.55, head_rx_max=0.22,
        hd_z_min=1.36,   # ShenHeng's long black beard drapes down to ~1.40m -> keep whole beard razor sharp!
    ),
    "LuQingheng": dict(
        z_bot=1.28, z_top=1.88, x_pad=0.05,
        z_neck_cut=1.44, head_rx_max=0.20,
        hd_z_min=1.34,
    ),
}


def render_head_ref(name: str, res: int = 1024) -> None:
    cfg = CHAR_PROFILES[name]
    hs = HEAD_SPECS[name]
    gwork = WORK_DIR / name
    glb_path = gwork / f"{name}_hy3d_tpose.glb"
    front_p = gwork / f"{name}_front.png"

    bpy.ops.wm.read_factory_settings(use_empty=True)
    sc = bpy.context.scene
    sc.render.engine = "BLENDER_EEVEE_NEXT"
    sc.render.resolution_x = res
    sc.render.resolution_y = res
    sc.render.resolution_percentage = 100
    sc.render.film_transparent = True
    sc.view_settings.view_transform = "Raw"

    high = load_and_normalize_hy3d(glb_path, name, cfg["height"])
    pts = np.array([v.co for v in high.data.vertices], dtype=np.float32)
    z_max = float(pts[:, 2].max())
    x_min, x_max = float(pts[:, 0].min()), float(pts[:, 0].max())
    m_cx = 0.5 * (x_min + x_max)
    m_w = max(x_max - x_min, 1e-4)

    # Load pre-bled, defringed front.png (ZERO black/white silhouette halo!)
    f_arr = load_rgba_topdown(front_p, sharpen=0.25, erode_px=4)
    fh_i, fw_i, _ = f_arr.shape
    ys, xs = np.where(f_arr[..., 3] > 0.5)
    fcx = 0.5 * (float(xs.min()) + float(xs.max()))
    fw = max(float(xs.max() - xs.min()), 1.0)
    fy0, fy1 = float(ys.min()), float(ys.max())

    # Align X specifically on the head/helmet slice (above any asymmetric wolf-pelt shoulder!)
    z_band_lo = 1.72 if name == "HanShuo" else (hs["z_neck_cut"] + 0.04)
    z_band_hi = z_max - 0.04
    h_pts = pts[(pts[:, 2] >= z_band_lo) & (pts[:, 2] <= z_band_hi) & (np.abs(pts[:, 0]) < hs["head_rx_max"] + 0.02)]
    if len(h_pts) > 50:
        row_hi = int(np.clip(fy1 - (z_band_lo / z_max) * (fy1 - fy0), 0, fh_i - 1))
        row_lo = int(np.clip(fy1 - (z_band_hi / z_max) * (fy1 - fy0), 0, fh_i - 1))
        sub_fg = f_arr[row_lo:row_hi + 1, :, 3] > 0.5
        # Keep only central horizontal cluster around x=fw_i/2 (excludes HanShuo's right-side wolf ear spike!)
        ys_s, xs_s = np.where(sub_fg)
        col_xs = xs_s[np.abs(xs_s - fw_i * 0.5) < fw_i * 0.16]
        if len(col_xs) > 50:
            # Measure width of central head cluster in both 3D and image
            mesh_hx0, mesh_hx1 = float(np.percentile(h_pts[:, 0], 1)), float(np.percentile(h_pts[:, 0], 99))
            img_hx0, img_hx1 = float(np.percentile(col_xs, 1)), float(np.percentile(col_xs, 99))
            mesh_hcx = 0.5 * (mesh_hx0 + mesh_hx1)
            img_hcx = 0.5 * (img_hx0 + img_hx1)
            # Blend slight scale refinement (clamped +/-8%) so ears/helmet/hairpin match silhouette pixel-for-pixel!
            base_sx = fw / m_w
            head_sx = (img_hx1 - img_hx0) / max(mesh_hx1 - mesh_hx0, 1e-4)
            sx_use = float(np.clip(head_sx, base_sx * 0.92, base_sx * 1.08))
            fcx = img_hcx - (mesh_hcx - m_cx) * sx_use
            fw = sx_use * m_w
            print(f"  [HeadAlign] {name}: mesh_hcx={mesh_hcx:+.4f} img_hcx={img_hcx:.1f} sx {base_sx:.1f}->{sx_use:.1f}")

    # Upload pre-bled RGB (opaque everywhere) into Blender image so grazing mesh edges NEVER sample black (0,0,0)!
    clean_p = gwork / f"{name}_front_bled_tmp.png"
    bled_rgba = np.ones((fh_i, fw_i, 4), dtype=np.float32)
    bled_rgba[..., :3] = np.flipud(f_arr[..., :3])
    _save_png(clean_p, bled_rgba, non_color=True)
    fimg = bpy.data.images.load(str(clean_p.resolve()), check_existing=False)
    fimg.colorspace_settings.name = "Non-Color"

    # Center camera tightly on the head+neck+collar X cluster
    h_pts = pts[(pts[:, 2] >= hs["z_neck_cut"]) & (np.abs(pts[:, 0]) < hs["head_rx_max"] + 0.06)]
    head_cx = float(0.5 * (np.percentile(h_pts[:, 0], 2) + np.percentile(h_pts[:, 0], 98))) if len(h_pts) else m_cx
    head_cz = 0.5 * (hs["z_bot"] + hs["z_top"])
    ortho_scale = hs["z_top"] - hs["z_bot"]

    # Build flat Emission shader sampling exact (uf, vf) from *_front.png (ZERO shading!)
    # UV inside Blender ShaderNodeTexImage is bottom-up [0..1]:
    # u = (fcx + (X - m_cx) * (fw / m_w)) / fw_i
    # v_top = fy1 - (Z / z_max) * (fy1 - fy0)   -> v_bot = 1 - v_top / fh_i
    mat = bpy.data.materials.new("_RefEmit")
    mat.use_nodes = True
    nt = mat.node_tree
    nt.nodes.clear()
    out_n = nt.nodes.new("ShaderNodeOutputMaterial")
    emit_n = nt.nodes.new("ShaderNodeEmission")
    tex_n = nt.nodes.new("ShaderNodeTexImage")
    tex_n.image = fimg
    tex_n.extension = "EXTEND"
    tex_n.interpolation = "Cubic"
    geo_n = nt.nodes.new("ShaderNodeNewGeometry")
    sep_n = nt.nodes.new("ShaderNodeSeparateXYZ")
    comb_n = nt.nodes.new("ShaderNodeCombineXYZ")

    # u = X * su + ou
    su = (fw / m_w) / fw_i
    ou = (fcx - m_cx * (fw / m_w)) / fw_i
    # v_bot = Z * sv + ov
    sv = ((fy1 - fy0) / z_max) / fh_i
    ov = 1.0 - fy1 / fh_i

    mu = nt.nodes.new("ShaderNodeMath"); mu.operation = "MULTIPLY_ADD"
    mu.inputs[1].default_value = su; mu.inputs[2].default_value = ou
    mv = nt.nodes.new("ShaderNodeMath"); mv.operation = "MULTIPLY_ADD"
    mv.inputs[1].default_value = sv; mv.inputs[2].default_value = ov

    nt.links.new(geo_n.outputs["Position"], sep_n.inputs["Vector"])
    nt.links.new(sep_n.outputs["X"], mu.inputs[0])
    nt.links.new(sep_n.outputs["Z"], mv.inputs[0])
    nt.links.new(mu.outputs["Value"], comb_n.inputs["X"])
    nt.links.new(mv.outputs["Value"], comb_n.inputs["Y"])
    nt.links.new(comb_n.outputs["Vector"], tex_n.inputs["Vector"])
    nt.links.new(tex_n.outputs["Color"], emit_n.inputs["Color"])
    nt.links.new(emit_n.outputs["Emission"], out_n.inputs["Surface"])
    high.data.materials.append(mat)

    # Orthographic camera at -Y looking straight toward +Y (+X right on screen, +Z up!)
    cd = bpy.data.cameras.new("OrthoCam")
    cd.type = "ORTHO"
    cd.ortho_scale = ortho_scale
    cd.clip_start = 0.05
    cd.clip_end = 10.0
    cam = bpy.data.objects.new("OrthoCam", cd)
    cam.location = (head_cx, -2.5, head_cz)
    cam.rotation_euler = (math.pi * 0.5, 0.0, 0.0)
    sc.collection.objects.link(cam)
    sc.camera = cam

    rgba_path = gwork / f"{name}_head_ref_rgba.png"
    sc.render.image_settings.file_format = "PNG"
    sc.render.image_settings.color_mode = "RGBA"
    sc.render.filepath = str(rgba_path)
    bpy.ops.render.render(write_still=True)

    # Composite cleanly onto pure white (#FFFFFF) for Nano Banana strict pixel-aligned restoration
    ri = bpy.data.images.load(str(rgba_path), check_existing=False)
    ri.colorspace_settings.name = "Non-Color"
    rbuf = np.empty(res * res * 4, dtype=np.float32)
    ri.pixels.foreach_get(rbuf)
    bpy.data.images.remove(ri)
    rarr = rbuf.reshape((res, res, 4))
    a = np.clip(rarr[..., 3:4], 0.0, 1.0)
    comp = np.ones((res, res, 4), dtype=np.float32)
    comp[..., :3] = rarr[..., :3] * a + 1.0 * (1.0 - a)
    raw_path = gwork / f"{name}_head_ref_raw.png"
    _save_png(raw_path, comp, non_color=True)

    cam_meta = {
        "name": name,
        "res": res,
        "head_cx": round(head_cx, 6),
        "head_cz": round(head_cz, 6),
        "ortho_scale": round(ortho_scale, 6),
        "z_bot": hs["z_bot"],
        "z_top": hs["z_top"],
        "z_neck_cut": hs["z_neck_cut"],
        "head_rx_max": hs["head_rx_max"],
        "hd_z_min": hs["hd_z_min"],
        "z_max": round(z_max, 6),
        "m_cx": round(m_cx, 6),
        "m_w": round(m_w, 6),
        "fcx_head": round(fcx, 4),
        "fw_head": round(fw, 4),
        "fy0_head": round(fy0, 4),
        "fy1_head": round(fy1, 4),
    }
    (gwork / f"{name}_head_cam.json").write_text(json.dumps(cam_meta, indent=2), encoding="utf-8")
    print(f"[HeadRef] {name}: cx={head_cx:.4f} cz={head_cz:.4f} scale={ortho_scale:.3f} -> {raw_path.name}")


def render_before_bust(out_name: str = "prev_heads_before.png") -> None:
    """Render tight sunlit 3-general head-and-shoulders close-up for crisp before/after inspection."""
    import preview_generals_v2 as pv  # noqa: F401
    pv.render_shot(
        out_name,
        [
            ("HanShuo", -0.82, 0, "idle", 0.3, False),
            ("ShenHeng", 0.0, 0, "idle", 0.3, False),
            ("LuQingheng", 0.78, 0, "idle", 0.3, False),
        ],
        cam_y=-3.05, cam_z=1.52, tgt_z=1.48,
    )


if __name__ == "__main__":
    only_bust = "--bust" in sys.argv
    if only_bust:
        render_before_bust(sys.argv[sys.argv.index("--bust") + 1])
    else:
        for g in ("HanShuo", "ShenHeng", "LuQingheng"):
            render_head_ref(g)
        render_before_bust("prev_heads_before.png")
