# Extracted from blender-modeler/scripts/modelkit.py (MIT). See blender-modeler.LICENSE
from __future__ import annotations
import math
import bpy
import numpy as np
import bmesh
from mathutils import Euler


def _link(obj, coll):
    (coll or bpy.context.scene.collection).objects.link(obj)
    return obj


def _object_from_bmesh(name, bm, location, rotation, coll):
    me = bpy.data.meshes.new(name)
    bm.to_mesh(me)
    bm.free()
    obj = bpy.data.objects.new(name, me)
    obj.location = location
    obj.rotation_euler = Euler([math.radians(a) for a in rotation])
    return _link(obj, coll)


def lathe(name, profile, location=(0, 0, 0), rotation=(0, 0, 0), segments=64, coll=None):
    """Spin a profile [(radius, z), ...] around local Z. Bottom to top.

    Use for anything turned: vases, bottles, lamp bases, table legs, knobs.
    Start/end the profile at radius 0 to get closed caps.
    Built directly as rings (bmesh spin gets very slow above ~100k faces).
    """
    prof = []
    for r, z in profile:
        if not prof or abs(prof[-1][0] - r) > 1e-9 or abs(prof[-1][1] - z) > 1e-9:
            prof.append((float(r), float(z)))
    ang = np.linspace(0.0, math.tau, segments, endpoint=False)
    cs, sn = np.cos(ang), np.sin(ang)
    verts, rings = [], []
    for r, z in prof:
        if abs(r) < 1e-9:                       # on the axis: one pole vertex
            rings.append(np.full(segments, len(verts)))
            verts.append((0.0, 0.0, z))
        else:
            rings.append(np.arange(len(verts), len(verts) + segments))
            verts += list(zip(r * cs, r * sn, np.full(segments, z)))
    faces = []
    nxt = np.roll(np.arange(segments), -1)
    for a, b in zip(rings[:-1], rings[1:]):
        for q in np.stack([a, a[nxt], b[nxt], b], 1).tolist():
            f = [v for i, v in enumerate(q) if v != q[i - 1]]   # collapse pole duplicates
            if len(f) >= 3:
                faces.append(f)
    me = bpy.data.meshes.new(name)
    me.from_pydata(verts, [], faces)
    me.validate()
    bm = bmesh.new()
    bm.from_mesh(me)
    bpy.data.meshes.remove(me)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    return _object_from_bmesh(name, bm, location, rotation, coll)
