"""Build high-craft realistic Three Kingdoms battlefield environment FBX props
+ procedural 512x512 alpha-cutout Chinese Pine needle bough texture
into E:\\game-app\\Assets\\Art\\Environment\\Props\\ and Textures\\.

All props include clean UVs mapped for CC0 PBR textures in Unity URP:
- PineTree_A.fbx / PineTree_B.fbx (gnarled curved trunks, spreading branches, dense layered needle bough cards + AO vertex colors)
- DeadTree.fbx (twisted ancient leafless battlefield tree)
- Boulder_A.fbx / Boulder_B.fbx (sculpted stratified jagged cliff boulders with triplanar/box UVs)
- MilitaryTent_Ridge.fbx / MilitaryTent_Round.fbx (authentic Han Dynasty canvas soldier & commander tents)
- Watchtower.fbx (heavy cross-braced Han arrow tower with curved upturned Chinese clay-tile eaves roof)
- TimberBridge.fbx (6.8m-wide arched aged-timber military plank bridge with stone abutments & sturdy railings)
- ChevalDeFrise.fbx (Three Kingdoms 鹿角拒马 spiked barricade)
- FireBrazier.fbx (forged-iron tripod war brazier with glowing ember mound)
- GrassClump.fbx (7-blade arched wild steppe grass tuft with root-to-tip vertex color R)

Run from e:\\game:
    .\\.asset-env\\Scripts\\python.exe -B .\\asset_tool\\build_unity_env_props.py
"""
from __future__ import annotations

import math
import random
from math import cos, pi, sin, sqrt, tau
from pathlib import Path

import bpy
import bmesh
import numpy as np
from mathutils import Euler, Matrix, Vector, noise

UNITY_ROOT = Path(r"E:\game-app")
OUT_PROPS = UNITY_ROOT / "Assets" / "Art" / "Environment" / "Props"
OUT_TEX = UNITY_ROOT / "Assets" / "Art" / "Environment" / "Textures"


def clear_scene() -> None:
    bpy.ops.wm.read_factory_settings(use_empty=True)


def get_mat(name: str, color: tuple[float, float, float] = (0.6, 0.6, 0.6)) -> bpy.types.Material:
    m = bpy.data.materials.get(name)
    if m is None:
        m = bpy.data.materials.new(name=name)
        m.use_nodes = True
        bsdf = m.node_tree.nodes.get("Principled BSDF")
        if bsdf:
            bsdf.inputs["Base Color"].default_value = (*color, 1.0)
    return m


def apply_box_uv(obj: bpy.types.Object, scale: float = 0.5) -> None:
    me = obj.data
    if not me.uv_layers:
        me.uv_layers.new(name="UVMap")
    uv_layer = me.uv_layers.active.data
    for poly in me.polygons:
        n = poly.normal
        ax, ay, az = abs(n.x), abs(n.y), abs(n.z)
        for li in poly.loop_indices:
            v = me.vertices[me.loops[li].vertex_index].co
            if az >= ax and az >= ay:
                uv_layer[li].uv = (v.x * scale, v.y * scale)
            elif ax >= ay:
                uv_layer[li].uv = (v.y * scale, v.z * scale)
            else:
                uv_layer[li].uv = (v.x * scale, v.z * scale)


def export_fbx(objs: list[bpy.types.Object], filename: str) -> None:
    OUT_PROPS.mkdir(parents=True, exist_ok=True)
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    dst = OUT_PROPS / filename
    bpy.ops.export_scene.fbx(
        filepath=str(dst),
        use_selection=True,
        apply_scale_options="FBX_SCALE_ALL",
        axis_forward="Z",
        axis_up="Y",
        bake_space_transform=True,
        mesh_smooth_type="FACE",
        add_leaf_bones=False,
        bake_anim=False,
        colors_type="SRGB",
    )
    tris = sum(len(o.data.polygons) for o in objs)
    print(f"[Prop FBX] {filename} -> {dst.stat().st_size // 1024} KB ({tris} polys)")


def make_tube(bm: bmesh.types.BMesh, pts: list[Vector], radii: list[float], segs: int, mat_idx: int,
              uv_layer, col_layer=None, uv_v_scale: float = 0.55, cap_end: bool = True) -> None:
    rings = []
    v_acc = 0.0
    prev_t = None
    prev_up = Vector((1, 0, 0))
    for i, (p, r) in enumerate(zip(pts, radii)):
        if i > 0:
            v_acc += (p - pts[i - 1]).length * uv_v_scale
        if i == 0:
            t = (pts[1] - pts[0]).normalized()
        elif i == len(pts) - 1:
            t = (pts[-1] - pts[-2]).normalized()
        else:
            t = (pts[i + 1] - pts[i - 1]).normalized()
        if t.length < 1e-5:
            t = Vector((0, 0, 1))
        if prev_t is None:
            ref = Vector((1, 0, 0)) if abs(t.x) < 0.85 else Vector((0, 1, 0))
            u_vec = t.cross(ref).normalized()
        else:
            u_vec = (prev_up - t * prev_up.dot(t))
            if u_vec.length < 1e-4:
                ref = Vector((1, 0, 0)) if abs(t.x) < 0.85 else Vector((0, 1, 0))
                u_vec = t.cross(ref)
            u_vec.normalize()
        v_vec = t.cross(u_vec).normalized()
        prev_t = t
        prev_up = u_vec

        ring = []
        for s in range(segs):
            a = tau * s / segs
            offset = (u_vec * cos(a) + v_vec * sin(a)) * r
            ring.append(bm.verts.new(p + offset))
        rings.append((ring, v_acc))

    for i in range(len(rings) - 1):
        r0, v0 = rings[i]
        r1, v1 = rings[i + 1]
        for s in range(segs):
            sn = (s + 1) % segs
            try:
                f = bm.faces.new((r0[s], r0[sn], r1[sn], r1[s]))
                f.material_index = mat_idx
                f.smooth = True
                u0 = s / segs
                u1 = (s + 1) / segs
                for loop, uv in zip(f.loops, ((u0, v0), (u1, v0), (u1, v1), (u0, v1))):
                    loop[uv_layer].uv = uv
                    if col_layer is not None:
                        loop[col_layer] = (1.0, 1.0, 1.0, 1.0)
            except ValueError:
                pass
    if cap_end and len(rings[-1][0]) >= 3 and radii[-1] > 0.004:
        try:
            f = bm.faces.new(rings[-1][0])
            f.material_index = mat_idx
        except ValueError:
            pass


def add_curved_frond_card(bm: bmesh.types.BMesh, origin: Vector, rot_mat: Matrix, width: float, length: float,
                          droop: float, arch: float, ao_val: float, mat_idx: int, uv_layer, col_layer) -> None:
    """Build a gracefully arched 2x3 subdivided pine needle bough card (not a stiff flat plane!)."""
    nx, ny = 2, 3
    grid = []
    for iy in range(ny + 1):
        v = iy / ny
        row = []
        for ix in range(nx + 1):
            u = ix / nx
            lx = (u - 0.5) * width * (0.55 + 0.72 * sin(v * pi * 0.82))
            ly = v * length
            lz = sin(v * pi) * arch - (v * v) * droop - abs(u - 0.5) * 0.16 * width
            wp = origin + rot_mat @ Vector((lx, ly, lz))
            row.append(bm.verts.new(wp))
        grid.append(row)

    for iy in range(ny):
        v0, v1 = iy / ny, (iy + 1) / ny
        for ix in range(nx):
            u0, u1 = ix / nx, (ix + 1) / nx
            try:
                f = bm.faces.new((grid[iy][ix], grid[iy][ix + 1], grid[iy + 1][ix + 1], grid[iy + 1][ix]))
                f.material_index = mat_idx
                f.smooth = True
                for loop, uv, vv in zip(f.loops, ((u0, v0), (u1, v0), (u1, v1), (u0, v1)), (v0, v0, v1, v1)):
                    loop[uv_layer].uv = uv
                    a = min(1.0, max(0.18, ao_val * (0.62 + 0.48 * vv)))
                    loop[col_layer] = (a, a, a, 1.0)
            except ValueError:
                pass


def generate_pine_needle_texture() -> None:
    """Paint a rich, lush, feathery 512x512 RGBA Chinese Pine (油松/马尾松) branch bough texture."""
    OUT_TEX.mkdir(parents=True, exist_ok=True)
    size = 512
    buf = np.zeros((size, size, 4), dtype=np.float32)  # RGBA (0..1)
    rng = random.Random(31415)

    def draw_seg(x0: float, y0: float, x1: float, y1: float, thick: float, col: tuple[float, float, float]) -> None:
        steps = max(2, int(math.hypot(x1 - x0, y1 - y0) * 1.45))
        r_px = max(1, int(math.ceil(thick)))
        for s in range(steps + 1):
            t = s / steps
            cx = int(round(x0 + (x1 - x0) * t))
            cy = int(round(y0 + (y1 - y0) * t))
            if r_px == 1:
                if 0 <= cx < size and 0 <= cy < size:
                    buf[cy, cx, :3] = col
                    buf[cy, cx, 3] = 1.0
            else:
                x_min, x_max = max(0, cx - r_px), min(size - 1, cx + r_px)
                y_min, y_max = max(0, cy - r_px), min(size - 1, cy + r_px)
                yy, xx = np.ogrid[y_min : y_max + 1, x_min : x_max + 1]
                mask = (xx - cx) ** 2 + (yy - cy) ** 2 <= thick * thick
                buf[y_min : y_max + 1, x_min : x_max + 1, :3][mask] = col
                buf[y_min : y_max + 1, x_min : x_max + 1, 3][mask] = 1.0

    # Central woody twig + 10 paired side sub-twigs fanning outward
    twigs: list[tuple[float, float, float, float]] = [(256, 20, 256, 420)]
    for i in range(6):
        ty = 75 + i * 56 + rng.uniform(-10, 10)
        span = (175 - i * 19) * rng.uniform(0.9, 1.1)
        rise = 72 + rng.uniform(-12, 16)
        for side in (-1, 1):
            twigs.append((256, ty, 256 + side * span, ty + rise))
            # Secondary forklet
            mx = 256 + side * span * 0.55
            my = ty + rise * 0.55
            twigs.append((mx, my, mx + side * span * 0.28, my + rise * 0.72))

    # Draw feathery needle rosettes along every twig (dark inner pine -> warm sunlit olive-jade outer tips!)
    for (x0, y0, x1, y1) in twigs:
        length = math.hypot(x1 - x0, y1 - y0)
        base_ang = math.atan2(y1 - y0, x1 - x0)
        clusters = max(5, int(length / 13.0))
        for c in range(clusters):
            tc = c / max(1, clusters - 1)
            bx = x0 + (x1 - x0) * tc
            by = y0 + (y1 - y0) * tc
            n_needles = rng.randint(15, 22)
            for _ in range(n_needles):
                spread = rng.uniform(-1.35, 1.35)
                ang = base_ang + spread
                nlen = rng.uniform(34, 62) * (1.08 - 0.25 * tc)
                nx = bx + cos(ang) * nlen
                ny = by + sin(ang) * nlen
                shade = rng.uniform(0.76, 1.18) * (0.68 + 0.42 * tc)
                col = (
                    min(1.0, 0.14 * shade + rng.uniform(0.0, 0.04)),
                    min(1.0, 0.27 * shade + rng.uniform(0.0, 0.05)),
                    min(1.0, 0.11 * shade),
                )
                draw_seg(bx, by, nx, ny, rng.uniform(1.6, 2.5), col)

    # Paint woody brown twig cores cleanly over base
    for (x0, y0, x1, y1) in twigs[:13]:
        draw_seg(x0, y0, x1, y1, 3.8 if x0 == x1 else 2.2, (0.24, 0.16, 0.10))

    # Dilate RGB into transparent pixels (prevents ugly black mipmap fringe in Unity!)
    rgb = buf[:, :, :3].copy()
    alpha = buf[:, :, 3].copy()
    for _ in range(6):
        solid = alpha > 0.5
        padded_rgb = np.pad(rgb, ((1, 1), (1, 1), (0, 0)), mode="edge")
        padded_a = np.pad(solid.astype(np.float32), ((1, 1), (1, 1)), mode="constant")
        acc_rgb = (
            padded_rgb[:-2, 1:-1] * padded_a[:-2, 1:-1, None]
            + padded_rgb[2:, 1:-1] * padded_a[2:, 1:-1, None]
            + padded_rgb[1:-1, :-2] * padded_a[1:-1, :-2, None]
            + padded_rgb[1:-1, 2:] * padded_a[1:-1, 2:, None]
        )
        acc_w = padded_a[:-2, 1:-1] + padded_a[2:, 1:-1] + padded_a[1:-1, :-2] + padded_a[1:-1, 2:]
        fill = (~solid) & (acc_w > 0.5)
        rgb[fill] = acc_rgb[fill] / acc_w[fill, None]
        alpha[fill] = 0.0  # Keep real alpha untouched!

    out_rgba = np.concatenate([rgb, buf[:, :, 3:4]], axis=-1).astype(np.float32)
    img = bpy.data.images.new("PineNeedles", width=size, height=size, alpha=True)
    img.pixels.foreach_set(out_rgba.ravel())
    dst = OUT_TEX / "PineNeedles_RGBA.png"
    img.filepath_raw = str(dst)
    img.file_format = "PNG"
    img.save()
    print(f"[Tex] Saved {dst} ({dst.stat().st_size // 1024} KB)")


def build_pine_tree(filename: str, seed: int, height: float = 8.4, dead: bool = False) -> None:
    clear_scene()
    rng = random.Random(seed)
    bm = bmesh.new()
    uv_layer = bm.loops.layers.uv.new("UVMap")
    col_layer = bm.loops.layers.color.new("Col")

    # 1. Curved gnarled trunk with flared root base
    segs_h = 9
    trunk_pts = []
    trunk_rad = []
    lean_x = rng.uniform(-0.35, 0.35)
    lean_y = rng.uniform(-0.35, 0.35)
    for i in range(segs_h + 1):
        t = i / segs_h
        z = -0.25 + t * (height + 0.25)
        wob_x = sin(t * 4.2 + seed) * 0.16 * t + lean_x * t * t
        wob_y = cos(t * 3.6 + seed * 1.7) * 0.14 * t + lean_y * t * t
        r = 0.38 * ((1.0 - t) ** 1.15) + 0.055 + (0.16 if i == 0 else (0.06 if i == 1 else 0.0))
        trunk_pts.append(Vector((wob_x, wob_y, z)))
        trunk_rad.append(r)
    make_tube(bm, trunk_pts, trunk_rad, 8, 0, uv_layer, col_layer, uv_v_scale=0.45)

    # 2. Spreading tiered branches (authentic Chinese pine umbrella-tiered silhouette!)
    tiers = 5 if not dead else 4
    for tier in range(tiers):
        tt = tier / max(1, tiers - 1)
        z_base = height * (0.36 + 0.56 * tt)
        idx = min(segs_h - 1, int(tt * (segs_h - 3)) + 2)
        origin = trunk_pts[idx].lerp(trunk_pts[idx + 1], 0.5)
        origin.z = z_base
        n_branches = 4 - (1 if tt > 0.75 else 0)
        for b in range(n_branches):
            az = (b / n_branches) * tau + tier * 0.92 + rng.uniform(-0.32, 0.32)
            blen = height * (0.36 * (1.0 - tt * 0.62) + 0.08) * rng.uniform(0.84, 1.16)
            pitch = rng.uniform(0.08, 0.34) if tt < 0.7 else rng.uniform(0.32, 0.58)
            dir_v = Vector((cos(az) * cos(pitch), sin(az) * cos(pitch), sin(pitch)))
            p1 = origin + dir_v * (blen * 0.45) + Vector((0, 0, rng.uniform(-0.18, 0.15)))
            p2 = origin + dir_v * blen + Vector((0, 0, rng.uniform(-0.22, 0.25)))
            r0 = 0.11 * (1.0 - tt * 0.5)
            make_tube(bm, [origin, p1, p2], [r0, r0 * 0.62, r0 * 0.24], 5, 0, uv_layer, col_layer)

            if dead:
                # Add a couple sharp forked twigs
                for fk in (-0.55, 0.55):
                    fd = Vector((cos(az + fk), sin(az + fk), 0.42)).normalized()
                    make_tube(bm, [p1, p1 + fd * (blen * 0.48)], [r0 * 0.5, 0.015], 4, 0, uv_layer, col_layer)
            else:
                # Lush fan of curved crossed pine-needle bough cards around branch mid & tip!
                for anchor, sc, ao in ((p1, 0.82, 0.48 + 0.25 * tt), (p2, 1.05, 0.76 + 0.24 * tt)):
                    cards = 5 if sc > 0.9 else 4
                    for c in range(cards):
                        caz = az + rng.uniform(-1.25, 1.25)
                        cpitch = rng.uniform(-0.26, 0.38)
                        croll = rng.uniform(-0.42, 0.42)
                        rot = Euler((cpitch, croll, caz - pi * 0.5), "XYZ").to_matrix()
                        add_curved_frond_card(
                            bm,
                            anchor + Vector((rng.uniform(-0.22, 0.22), rng.uniform(-0.22, 0.22), rng.uniform(-0.12, 0.18))),
                            rot,
                            width=rng.uniform(1.65, 2.35) * sc * (1.0 - tt * 0.28),
                            length=rng.uniform(1.75, 2.45) * sc * (1.0 - tt * 0.26),
                            droop=rng.uniform(0.32, 0.58),
                            arch=rng.uniform(0.18, 0.36),
                            ao_val=ao,
                            mat_idx=1,
                            uv_layer=uv_layer,
                            col_layer=col_layer,
                        )

    # Crown apex foliage cluster
    if not dead:
        top = trunk_pts[-1]
        for c in range(7):
            caz = (c / 7.0) * tau + rng.uniform(-0.2, 0.2)
            rot = Euler((rng.uniform(0.05, 0.55), rng.uniform(-0.3, 0.3), caz - pi * 0.5), "XYZ").to_matrix()
            add_curved_frond_card(bm, top - Vector((0, 0, 0.35)), rot, 1.75, 1.85, 0.36, 0.28, 0.96, 1, uv_layer, col_layer)

    me = bpy.data.meshes.new(filename.replace(".fbx", ""))
    me.materials.append(get_mat("Mat_PineBark", (0.28, 0.19, 0.13)))
    if not dead:
        me.materials.append(get_mat("Mat_PineNeedles", (0.18, 0.30, 0.15)))
    bm.to_mesh(me)
    bm.free()
    obj = bpy.data.objects.new(me.name, me)
    bpy.context.scene.collection.objects.link(obj)
    export_fbx([obj], filename)


def build_boulder(filename: str, seed: int) -> None:
    clear_scene()
    bpy.ops.mesh.primitive_ico_sphere_add(subdivisions=3, radius=1.0)
    obj = bpy.context.active_object
    obj.name = filename.replace(".fbx", "")
    obj.data.materials.append(get_mat("Mat_CliffRock", (0.45, 0.42, 0.38)))
    off = Vector((seed * 7.1, seed * 3.7, seed * 11.3))
    for v in obj.data.vertices:
        p = v.co.copy()
        n1 = noise.noise(p * 1.4 + off)
        n2 = noise.noise(p * 3.2 + off * 1.7)
        strata = math.sin(p.z * 7.5 + n1 * 2.5) * 0.08
        r = 0.85 + n1 * 0.38 + abs(n2) * 0.18 + strata
        p *= r
        p.z *= 0.72
        if p.z < -0.35:
            p.z = -0.35 + (p.z + 0.35) * 0.2
        v.co = p
    for poly in obj.data.polygons:
        poly.use_smooth = False
    apply_box_uv(obj, scale=0.45)
    export_fbx([obj], filename)


def build_box(name: str, loc: tuple[float, float, float], size: tuple[float, float, float],
              mat: bpy.types.Material, rot: tuple[float, float, float] = (0, 0, 0), uv_scale: float = 0.5) -> bpy.types.Object:
    bpy.ops.mesh.primitive_cube_add(size=1.0, location=loc, rotation=rot)
    o = bpy.context.active_object
    o.name = name
    o.scale = size
    bpy.ops.object.transform_apply(location=False, rotation=False, scale=True)
    o.data.materials.append(mat)
    apply_box_uv(o, uv_scale)
    return o


def build_cyl(name: str, loc: tuple[float, float, float], r: float, h: float, mat: bpy.types.Material,
              verts: int = 8, rot: tuple[float, float, float] = (0, 0, 0), r2: float | None = None) -> bpy.types.Object:
    bpy.ops.mesh.primitive_cone_add(vertices=verts, radius1=r, radius2=r if r2 is None else r2, depth=h, location=loc, rotation=rot)
    o = bpy.context.active_object
    o.name = name
    o.data.materials.append(mat)
    apply_box_uv(o, 0.55)
    return o


def join_objs(objs: list[bpy.types.Object], name: str) -> bpy.types.Object:
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    bpy.ops.object.join()
    res = bpy.context.active_object
    # CRITICAL: Reset joined pivot origin back to exact world (0,0,0) so props never sink or shift!
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)
    res.name = name
    return res


def build_watchtower() -> None:
    clear_scene()
    m_wood = get_mat("Mat_TimberWood", (0.34, 0.22, 0.13))
    m_bark = get_mat("Mat_PineBark", (0.26, 0.18, 0.12))
    m_roof = get_mat("Mat_RoofTiles", (0.24, 0.26, 0.28))
    parts = []

    # Heavy slightly splayed corner logs extended deep below z=0 (-1.8m) so posts NEVER float on sloped hills
    for sx in (-1, 1):
        for sy in (-1, 1):
            parts.append(build_cyl("Post", (sx * 1.35, sy * 1.35, 2.8), 0.20, 9.2, m_bark, 8, (sy * -0.04, sx * 0.04, 0), 0.15))
            # Diagonal X-brace struts
            parts.append(build_box("BraceX", (0, sy * 1.38, 2.35), (3.4, 0.12, 0.16), m_wood, (0, 0.68 * sx, 0)))
            parts.append(build_box("BraceY", (sx * 1.38, 0, 2.35), (0.12, 3.4, 0.16), m_wood, (0.68 * sy, 0, 0)))

    # Platform floor planks
    for i in range(-5, 6):
        parts.append(build_box("Plank", (i * 0.34, 0, 4.95), (0.31, 3.65, 0.14), m_wood))
    # Support girder beams
    for s in (-1.35, 0.0, 1.35):
        parts.append(build_box("Girder", (0, s, 4.76), (3.85, 0.24, 0.26), m_bark))
        parts.append(build_box("MidBeam", (0, s, 2.4), (3.1, 0.18, 0.20), m_bark))

    # Notched battlement parapet walls (4 sides)
    for sy in (-1, 1):
        parts.append(build_box("ParapetF", (0, sy * 1.72, 5.45), (3.55, 0.16, 0.88), m_wood))
        for cx in (-1.35, 0.0, 1.35):
            parts.append(build_box("MerlonF", (cx, sy * 1.72, 6.08), (0.68, 0.18, 0.38), m_wood))
    for sx in (-1, 1):
        parts.append(build_box("ParapetS", (sx * 1.72, 0, 5.45), (0.16, 3.55, 0.88), m_wood))
        for cy in (-1.35, 0.0, 1.35):
            parts.append(build_box("MerlonS", (sx * 1.72, cy, 6.08), (0.18, 0.68, 0.38), m_wood))

    # Upturned curved Chinese hip-and-gable overhanging tile roof (飞檐)
    bm = bmesh.new()
    uv_layer = bm.loops.layers.uv.new("UVMap")
    rings = [
        (3.15, 7.18, 0.36),  # wide upturned flared eaves
        (2.45, 7.24, 0.16),
        (1.65, 7.62, 0.04),
        (0.82, 8.28, 0.0),
        (0.06, 8.95, 0.0),
    ]
    r_verts = []
    for half, z, lift in rings:
        pts = [
            Vector((-half, -half, z + lift)),
            Vector((0, -half, z)),
            Vector((half, -half, z + lift)),
            Vector((half, 0, z)),
            Vector((half, half, z + lift)),
            Vector((0, half, z)),
            Vector((-half, half, z + lift)),
            Vector((-half, 0, z)),
        ]
        r_verts.append([bm.verts.new(p) for p in pts])
    for i in range(len(r_verts) - 1):
        for s in range(8):
            sn = (s + 1) % 8
            f = bm.faces.new((r_verts[i][s], r_verts[i][sn], r_verts[i + 1][sn], r_verts[i + 1][s]))
            f.material_index = 0
            for loop in f.loops:
                co = loop.vert.co
                loop[uv_layer].uv = (co.x * 0.55 + co.y * 0.55, co.z * 1.1)
    f_top = bm.faces.new(r_verts[-1])
    f_top.material_index = 0
    roof_me = bpy.data.meshes.new("Roof")
    roof_me.materials.append(m_roof)
    bm.to_mesh(roof_me)
    bm.free()
    roof_obj = bpy.data.objects.new("Roof", roof_me)
    bpy.context.scene.collection.objects.link(roof_obj)
    parts.append(roof_obj)
    parts.append(build_box("RidgeBeam", (0, 0, 9.02), (0.24, 0.24, 0.22), m_roof))

    export_fbx([join_objs(parts, "Watchtower")], "Watchtower.fbx")


def build_timber_bridge() -> None:
    """Build a 6.8m-wide, 10.6m-long gently arched Han Dynasty wooden military plank bridge (spanning along Y in Blender -> Z in Unity)."""
    clear_scene()
    m_wood = get_mat("Mat_TimberWood", (0.36, 0.24, 0.14))
    m_bark = get_mat("Mat_PineBark", (0.26, 0.18, 0.12))
    m_rock = get_mat("Mat_CliffRock", (0.44, 0.41, 0.36))
    parts = []
    rng = random.Random(99)

    length = 13.4
    width = 6.8
    arch_h = 0.88
    n_planks = 28

    def deck_z(y: float) -> float:
        t = y / (length * 0.5)
        return max(0.0, (1.0 - t * t)) * arch_h + 0.08

    # Twin longitudinal curved stringer beams
    for sx in (-2.95, -1.45, 0.0, 1.45, 2.95):
        for i in range(6):
            y0 = -length * 0.5 + (i / 6.0) * length
            y1 = -length * 0.5 + ((i + 1) / 6.0) * length
            ym = (y0 + y1) * 0.5
            z0, z1 = deck_z(y0), deck_z(y1)
            pitch = math.atan2(z1 - z0, y1 - y0)
            parts.append(build_box("Stringer", (sx, ym, (z0 + z1) * 0.5 - 0.18), (0.28, (y1 - y0) + 0.15, 0.32), m_bark, (pitch, 0, 0)))

    # Slightly weathered cross-planks across the arch
    for i in range(n_planks):
        y = -length * 0.5 + ((i + 0.5) / n_planks) * length
        z = deck_z(y) + rng.uniform(-0.015, 0.015)
        pitch = math.atan2(deck_z(y + 0.2) - deck_z(y - 0.2), 0.4)
        parts.append(build_box("DeckPlank", (0, y, z), (width, (length / n_planks) - 0.05, 0.14), m_wood, (pitch, rng.uniform(-0.008, 0.008), 0)))

    # Side railing posts & top rails
    for sx in (-width * 0.47, width * 0.47):
        for i in range(7):
            y = -length * 0.46 + (i / 6.0) * (length * 0.92)
            z = deck_z(y)
            parts.append(build_cyl("RailPost", (sx, y, z + 0.58), 0.13, 1.38, m_bark, 8))
            if i < 6:
                yn = -length * 0.46 + ((i + 1) / 6.0) * (length * 0.92)
                zn = deck_z(yn)
                pitch = math.atan2(zn - z, yn - y)
                parts.append(build_box("TopRail", (sx, (y + yn) * 0.5, (z + zn) * 0.5 + 1.05), (0.16, (yn - y) + 0.12, 0.14), m_wood, (pitch, 0, 0)))
                parts.append(build_box("MidRail", (sx, (y + yn) * 0.5, (z + zn) * 0.5 + 0.55), (0.12, (yn - y) + 0.12, 0.11), m_wood, (pitch, 0, 0)))

    # Vertical river pilings + stone abutment piers buried cleanly into both riverbanks
    for sy in (-1, 1):
        parts.append(build_box("Abutment", (0, sy * (length * 0.5 + 0.05), -0.68), (width + 0.9, 1.85, 1.35), m_rock))
        for sx in (-2.7, 0.0, 2.7):
            parts.append(build_cyl("Piling", (sx, sy * 2.9, -0.85), 0.24, 3.0, m_bark, 8))

    export_fbx([join_objs(parts, "TimberBridge")], "TimberBridge.fbx")


def build_tents() -> None:
    # 1. Han Ridge-Pole Soldier Tent (长脊军帐)
    clear_scene()
    m_canvas = get_mat("Mat_TentCanvas", (0.76, 0.70, 0.58))
    m_wood = get_mat("Mat_TimberWood", (0.34, 0.22, 0.13))
    bm = bmesh.new()
    uv_layer = bm.loops.layers.uv.new("UVMap")
    hw, hl, h_eave, h_ridge = 2.05, 2.65, 1.15, 2.75
    ny = 4
    rows = []
    for iy in range(ny + 1):
        v = iy / ny
        y = -hl + v * hl * 2
        sag = -sin(v * pi) * 0.14
        pts = [
            Vector((-hw * 1.12, y, -0.90)),
            Vector((-hw, y, h_eave)),
            Vector((-hw * 0.5, y, (h_eave + h_ridge) * 0.5 + sag * 0.8)),
            Vector((0.0, y, h_ridge + sag)),
            Vector((hw * 0.5, y, (h_eave + h_ridge) * 0.5 + sag * 0.8)),
            Vector((hw, y, h_eave)),
            Vector((hw * 1.12, y, -0.90)),
        ]
        rows.append([bm.verts.new(p) for p in pts])
    for iy in range(ny):
        for ix in range(6):
            f = bm.faces.new((rows[iy][ix], rows[iy + 1][ix], rows[iy + 1][ix + 1], rows[iy][ix + 1]))
            f.material_index = 0
            f.smooth = True
            for loop in f.loops:
                loop[uv_layer].uv = (loop.vert.co.y * 0.35, loop.vert.co.x * 0.35 + loop.vert.co.z * 0.35)
    # Back gable wall + front side flaps
    for end_row in (rows[0], list(reversed(rows[-1]))):
        f = bm.faces.new(end_row)
        f.material_index = 0
    me = bpy.data.meshes.new("TentCanvas")
    me.materials.append(m_canvas)
    bm.to_mesh(me)
    bm.free()
    canvas_obj = bpy.data.objects.new("TentCanvas", me)
    bpy.context.scene.collection.objects.link(canvas_obj)
    parts = [
        canvas_obj,
        build_cyl("PoleF", (0, -hl - 0.05, 1.5), 0.09, 3.1, m_wood, 6),
        build_cyl("PoleB", (0, hl + 0.05, 1.5), 0.09, 3.1, m_wood, 6),
        build_box("RidgePole", (0, 0, h_ridge + 0.05), (0.14, hl * 2 + 0.4, 0.14), m_wood),
    ]
    export_fbx([join_objs(parts, "MilitaryTent_Ridge")], "MilitaryTent_Ridge.fbx")

    # 2. Round Commander Pavilion Tent (主帅圆穹大帐)
    clear_scene()
    m_canvas = get_mat("Mat_TentCanvas", (0.80, 0.74, 0.62))
    m_gold = get_mat("Mat_Gold", (0.86, 0.66, 0.26))
    bm = bmesh.new()
    uv_layer = bm.loops.layers.uv.new("UVMap")
    segs = 14
    profile = [(3.25, -0.90), (3.1, 1.85), (2.25, 2.75), (1.15, 3.65), (0.12, 4.45)]
    prings = []
    for r, z in profile:
        prings.append([bm.verts.new(Vector((cos(tau * s / segs) * r, sin(tau * s / segs) * r, z))) for s in range(segs)])
    for i in range(len(prings) - 1):
        for s in range(segs):
            sn = (s + 1) % segs
            f = bm.faces.new((prings[i][s], prings[i][sn], prings[i + 1][sn], prings[i + 1][s]))
            f.smooth = True
            for loop, u, v in zip(f.loops, (s / 4.0, (s + 1) / 4.0, (s + 1) / 4.0, s / 4.0), (i * 0.4, i * 0.4, (i + 1) * 0.4, (i + 1) * 0.4)):
                loop[uv_layer].uv = (u, v)
    bm.faces.new(prings[-1])
    me = bpy.data.meshes.new("RoundTent")
    me.materials.append(m_canvas)
    bm.to_mesh(me)
    bm.free()
    t_obj = bpy.data.objects.new("RoundTent", me)
    bpy.context.scene.collection.objects.link(t_obj)
    finial = build_cyl("Finial", (0, 0, 4.75), 0.14, 0.72, m_gold, 8, r2=0.02)
    export_fbx([join_objs([t_obj, finial], "MilitaryTent_Round")], "MilitaryTent_Round.fbx")


def build_cheval_de_frise() -> None:
    """Three Kingdoms 鹿角拒马 sharpened timber barricade."""
    clear_scene()
    m_bark = get_mat("Mat_PineBark", (0.28, 0.20, 0.13))
    parts = [build_cyl("CoreLog", (0, 0, 0.78), 0.14, 3.1, m_bark, 8, (0, pi * 0.5, 0))]
    for i in range(-2, 3):
        x = i * 0.58
        parts.append(build_cyl("SpikeA", (x, 0, 0.88), 0.08, 2.25, m_bark, 6, (0.68, 0, 0), 0.015))
        parts.append(build_cyl("SpikeB", (x, 0, 0.88), 0.08, 2.25, m_bark, 6, (-0.68, 0, 0), 0.015))
    export_fbx([join_objs(parts, "ChevalDeFrise")], "ChevalDeFrise.fbx")


def build_fire_brazier() -> None:
    clear_scene()
    m_iron = get_mat("Mat_DarkIron", (0.18, 0.19, 0.22))
    m_ember = get_mat("Mat_Ember", (1.0, 0.42, 0.08))
    parts = [build_cyl("Bowl", (0, 0, 1.05), 0.24, 0.42, m_iron, 10, r2=0.52)]
    for i in range(3):
        a = tau * i / 3.0
        parts.append(build_cyl("Leg", (cos(a) * 0.36, sin(a) * 0.36, 0.38), 0.06, 1.72, m_iron, 6, (sin(a) * 0.22, -cos(a) * 0.22, 0)))
    bpy.ops.mesh.primitive_ico_sphere_add(subdivisions=2, radius=0.40, location=(0, 0, 1.24))
    ember = bpy.context.active_object
    ember.scale = (1.0, 1.0, 0.42)
    bpy.ops.object.transform_apply(scale=True)
    ember.data.materials.append(m_ember)
    parts.append(ember)
    export_fbx([join_objs(parts, "FireBrazier")], "FireBrazier.fbx")


def build_grass_clump() -> None:
    """Build an efficient arched 7-blade wild steppe grass tuft with vertex color R = height01 (0=root, 1=tip)."""
    clear_scene()
    bm = bmesh.new()
    col_layer = bm.loops.layers.color.new("Col")
    rng = random.Random(42)
    for i in range(10):
        ang = (i / 10.0) * tau + rng.uniform(-0.35, 0.35)
        dist = rng.uniform(0.0, 0.26)
        h = rng.uniform(0.24, 0.56)
        w = rng.uniform(0.028, 0.048)
        lean = rng.uniform(0.08, 0.22)
        bx, by = cos(ang) * dist, sin(ang) * dist
        dx, dy = cos(ang), sin(ang)
        px, py = -dy, dx

        v_bl = bm.verts.new((bx - px * w, by - py * w, -0.02))
        v_br = bm.verts.new((bx + px * w, by + py * w, -0.02))
        v_ml = bm.verts.new((bx + dx * lean * 0.35 - px * w * 0.62, by + dy * lean * 0.35 - py * w * 0.62, h * 0.52))
        v_mr = bm.verts.new((bx + dx * lean * 0.35 + px * w * 0.62, by + dy * lean * 0.35 + py * w * 0.62, h * 0.52))
        v_tip = bm.verts.new((bx + dx * lean, by + dy * lean, h))

        f1 = bm.faces.new((v_bl, v_br, v_mr, v_ml))
        f2 = bm.faces.new((v_ml, v_mr, v_tip))
        for loop, val in zip(f1.loops, (0.0, 0.0, 0.52, 0.52)):
            loop[col_layer] = (val, val, val, 1.0)
        for loop, val in zip(f2.loops, (0.52, 0.52, 1.0)):
            loop[col_layer] = (val, val, val, 1.0)

    me = bpy.data.meshes.new("GrassClump")
    bm.to_mesh(me)
    bm.free()
    obj = bpy.data.objects.new("GrassClump", me)
    bpy.context.scene.collection.objects.link(obj)
    export_fbx([obj], "GrassClump.fbx")


def main() -> None:
    OUT_PROPS.mkdir(parents=True, exist_ok=True)
    OUT_TEX.mkdir(parents=True, exist_ok=True)
    clear_scene()
    generate_pine_needle_texture()
    build_pine_tree("PineTree_A.fbx", seed=101, height=8.8)
    build_pine_tree("PineTree_B.fbx", seed=202, height=7.4)
    build_pine_tree("DeadTree.fbx", seed=303, height=6.8, dead=True)
    build_boulder("Boulder_A.fbx", seed=11)
    build_boulder("Boulder_B.fbx", seed=29)
    build_watchtower()
    build_timber_bridge()
    build_tents()
    build_cheval_de_frise()
    build_fire_brazier()
    build_grass_clump()
    print("[Done] All Three Kingdoms environment FBX props exported!")


if __name__ == "__main__":
    main()
