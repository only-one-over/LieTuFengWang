# From EL4CTEO/blender-skills skills/blender-asset-qa/scripts/qa_check.py (MIT). See blender-skills.LICENSE
import bpy
import bmesh


def _mesh_world(ob, use_mods):
    """bmesh of the (evaluated) object in world space, triangulated copy kept separately."""
    bm = bmesh.new()
    if use_mods:
        dg = bpy.context.evaluated_depsgraph_get()
        bm.from_object(ob, dg)
    else:
        bm.from_mesh(ob.data)
    bm.transform(ob.matrix_world)
    if ob.matrix_world.determinant() < 0:  # mirrored: Blender (and exporters) flip winding back
        bmesh.ops.reverse_faces(bm, faces=bm.faces[:])
    bm.verts.ensure_lookup_table()
    bm.faces.ensure_lookup_table()
    return bm


def _islands(bm):
    parent = list(range(len(bm.verts)))

    def find(i):
        while parent[i] != i:
            parent[i] = parent[parent[i]]
            i = parent[i]
        return i
    for e in bm.edges:
        a, b = find(e.verts[0].index), find(e.verts[1].index)
        if a != b:
            parent[a] = b
    roots = [find(i) for i in range(len(bm.verts))]
    remap = {r: n for n, r in enumerate(dict.fromkeys(roots))}
    return [remap[r] for r in roots]
