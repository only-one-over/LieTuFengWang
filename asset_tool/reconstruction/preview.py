import bpy,sys
budget="--budget" in sys.argv
from mathutils import Vector, Matrix
from math import pi
from pathlib import Path
root=Path.cwd()
bpy.ops.wm.read_factory_settings(use_empty=True)
scene=bpy.context.scene
scene.world=bpy.data.worlds.new("neutral")
scene.world.color=(.52,.55,.61)
scene.render.engine="CYCLES"
scene.cycles.samples=4
scene.render.resolution_x=1200
scene.render.resolution_y=860
scene.render.resolution_percentage=100
bpy.ops.object.camera_add(location=(0,-10,2.14))
cam=scene.camera=bpy.context.object
cam.data.type='ORTHO'
cam.data.ortho_scale=6.16
cam.rotation_euler=(1.5707963,0,0)
bpy.ops.object.light_add(type="AREA",location=(-2,-5,7))
light=bpy.context.object
light.rotation_euler=(Vector((0,0,2))-light.location).to_track_quat('-Z','Y').to_euler()
light.data.energy=580
light.data.shape='DISK'
light.data.size=5
for row,name in enumerate(['surface','single_clean']):
    bpy.ops.object.select_all(action='DESELECT')
    bpy.ops.wm.ply_import(filepath=str(root/(name+'.ply')))
    obj=bpy.context.object
    mesh=obj.data
    obj.name=name
    if row:
        mesh.transform(Matrix.Rotation(-pi/2,4,'Z'))

    mesh.update()
    coords=[v.co.copy() for v in mesh.vertices]
    lo=Vector(map(min,zip(*coords)))
    hi=Vector(map(max,zip(*coords)))
    mesh.transform(Matrix.Scale(2/(hi.z-lo.z),4) @ Matrix.Translation((lo-hi)*.5-lo))
    mesh.update()
    mat=bpy.data.materials.new(name)
    mat.use_nodes=True
    node=mat.node_tree.nodes.new('ShaderNodeVertexColor')
    node.layer_name=mesh.color_attributes[0].name
    mat.node_tree.links.new(node.outputs[0],mat.node_tree.nodes['Principled BSDF'].inputs['Base Color'])
    mesh.materials.clear()
    mesh.materials.append(mat)
    obj.location.z=1
    bpy.ops.export_scene.gltf(filepath=str(root/(name+'.glb')),use_selection=True,export_animations=False)
    if budget:
        modifier=obj.modifiers.new("Budget","DECIMATE")
        modifier.ratio=15000/len(mesh.polygons)
        bpy.ops.object.modifier_apply(modifier=modifier.name)
        print(name,len(obj.data.polygons),flush=True)
        bpy.ops.export_scene.gltf(filepath=str(root/(name+"_15k.glb")),use_selection=True,export_animations=False)
    for j,turn in enumerate([0,-.82,-pi/2,pi]):
        view=obj if j==0 else obj.copy()
        if j:scene.collection.objects.link(view)
        view.location=((j-1.5)*1.48,0,3.22-row*2.16)
        view.rotation_euler.z=turn
scene.render.filepath=str(root/('budget.png' if budget else 'final.png'))
bpy.ops.render.render(write_still=True)



