"""Run in an isolated bpy process. Never execute in a working artist scene."""
from pathlib import Path
from motion import GAITS, PATTERNS, CLIPS, HORSE_FRAMES, PERSON_FRAMES, animate, imports
from array import array
import json, base64, argparse
import bpy
from forms import PALETTE, wearable, person, horse, scenery, citadel

ROOT=Path(__file__).resolve().parents[2]
args=argparse.ArgumentParser()
args.add_argument('--build',type=float,default=1)
args.add_argument('--horse-length',type=float,default=1)
args.add_argument('--crest',type=float,default=1)
args.add_argument('--unity',type=Path,default=ROOT/'UnityBridge')
args.add_argument('--motions',type=Path)
opt=args.parse_args()
tracks=imports(opt.motions)
fbx=opt.unity/'Assets'/'RiverMarch'
fbx.mkdir(parents=True,exist_ok=True)
source=ROOT/'assets'
source.mkdir(exist_ok=True)
bpy.ops.wm.read_factory_settings(use_empty=True)
scene=bpy.context.scene
scene.render.fps_base=1
scene.frame_end=PERSON_FRAMES
bpy.context.preferences.filepaths.save_version=0
scene.render.fps=16
def xyz(v):
    return v[0],-v[2],v[1]

def material(name,value):
    m=bpy.data.materials.new(name)
    m.use_nodes=True
    rgba=tuple((int(value[i:i+2],16)/255)**2.2 for i in (0,2,4))+(1,)
    m.diffuse_color=rgba
    bsdf=m.node_tree.nodes.get('Principled BSDF')
    bsdf.inputs['Base Color'].default_value=rgba
    bsdf.inputs['Metallic'].default_value=.38 if name in ('steel','trim') else .02
    bsdf.inputs['Roughness'].default_value=.64
    return m
materials={k:material(k,v) for k,v in PALETTE.items()}

def link(name,data):
    obj=bpy.data.objects.new(name,data)
    scene.collection.objects.link(obj)
    return obj

def rig(form,name):
    data=bpy.data.armatures.new(name)
    obj=link(name,data)
    bpy.context.view_layer.objects.active=obj
    bpy.ops.object.mode_set(mode='EDIT')
    for label,(pivot,parent) in form.bones.items():
        bone=data.edit_bones.new(label)
        x,y,z=xyz(pivot)
        bone.head=(x,y,z)
        bone.tail=(x,y,z+.19)
        if parent: bone.parent=data.edit_bones[parent]
    bpy.ops.object.mode_set(mode='OBJECT')
    return obj

def model(form,name,arm):
    mesh=bpy.data.meshes.new(name)
    mesh.from_pydata([xyz(v) for v in form.vertices],[],form.faces)
    mesh.update()
    obj=link(name,mesh)
    slots=list(dict.fromkeys(form.colors))
    for label in slots: mesh.materials.append(materials[label])
    for poly,col in zip(mesh.polygons,form.colors): poly.material_index=slots.index(col)
    if arm:
        obj.parent=arm
        for joint in form.bones:
            ids=[i for i,k in enumerate(form.weights) if k==joint]
            if ids: obj.vertex_groups.new(name=joint).add(ids,1,'REPLACE')
        obj.modifiers.new('Shared skeleton','ARMATURE').object=arm
    return obj

def weather(obj):
    # Editable Geometry Nodes surface variation for boulders.
    g=bpy.data.node_groups.new('River erosion','GeometryNodeTree')
    for direction in ('INPUT','OUTPUT'):
        g.interface.new_socket(name='Geometry',in_out=direction,socket_type='NodeSocketGeometry')
    start=g.nodes.new('NodeGroupInput')
    noise=g.nodes.new('FunctionNodeRandomValue')
    noise.data_type='FLOAT_VECTOR'
    noise.inputs[0].default_value=(-.12,-.09,-.09)
    noise.inputs[1].default_value=(.12,.09,.09)
    move=g.nodes.new('GeometryNodeSetPosition')
    out=g.nodes.new('NodeGroupOutput')
    for i,n in enumerate([start,noise,move,out]): n.location=(210*i,0)
    g.links.new(start.outputs[0],move.inputs['Geometry'])
    g.links.new(noise.outputs[0],move.inputs['Offset'])
    g.links.new(move.outputs[0],out.inputs[0])
    obj.modifiers.new('Erosion','NODES').node_group=g

sockets=[]
hoof_keys=['lower'+str(i)+'_'+str(j) for i in (-1,1) for j in (-1,1)]
def region(joint,v):
    if joint in hoof_keys: return 10+hoof_keys.index(joint)
    if joint.startswith(('shin','thigh')): return 1
    if joint=='torso' and v[2]>.39: return 7
    return {'torso':2,'head':3,'arm-1':4,'arm1':5,'hand-1':6,'hand1':8}.get(joint,0)

def bake(obj,frames,form):
    result=array('h')
    trace=[]
    zones=[region(j,v) for j,v in zip(form.weights,form.vertices)]
    feet=[[i for i,k in enumerate(zones) if k==10+n] for n in range(4)] if 10 in zones else []
    corrections=[0]*4
    for frame in range(1,frames+1):
        scene.frame_set(frame)
        mesh=obj.evaluated_get(bpy.context.evaluated_depsgraph_get()).data
        if obj.name=='horse_LOD0':
            socket=obj.parent.pose.bones['saddleSocket']
            x,y,z=socket.head
            rx,ry,rz=obj.parent.pose.bones['root'].rotation_quaternion.to_euler()
            sockets.append([round(v,5) for v in (x,z,-y,rx,ry,rz)])
        if feet:
            key,c=next((k,v) for k,v in GAITS.items() if v['start']<=frame-1<v['start']+v['count'])
            for i,ids in enumerate(feet):
                t=(frame-1-c['start'])/c['count']
                weight=1
                if key in PATTERNS:
                    phases,stance,_=PATTERNS[key]
                    swing=max(0,((t-phases[i])%1-stance)/(1-stance))
                    weight=1-min(1,4*swing,4*(1-swing))
                lowest=min(mesh.vertices[j].co.z for j in ids)
                corrections[i]=0 if key=='fall' else max(-lowest*weight,-lowest)
        if frame==1:
            mesh.calc_loop_triangles()
            indices=[i for tri in mesh.loop_triangles for i in tri.vertices]
            color=[0]*len(mesh.vertices)
            for poly in mesh.polygons:
                for v in poly.vertices: color[v]=list(PALETTE).index(mesh.materials[poly.material_index].name)
        if form.trace_vertex>=0:
            # Each section has four symmetric vertices. Sample the actual skinned mesh.
            rings=getattr(form,'sections',None) or [range(i,i+4) for i in range(form.trace_vertex-8,form.trace_vertex+1,4)]
            for ring in rings:
                for axis in (0,2,1):
                    value=sum(mesh.vertices[j].co[axis] for j in ring)/4
                    trace.append(round(-value if axis==1 else value,4))
        for v in mesh.vertices:
            x,y,z=v.co
            if feet and zones[v.index]>=10:
                z+=corrections[zones[v.index]-10]*min(1,max(0,(.65-z)/.42))
            result.extend(round(t*1000) for t in (x,z,-y))
    legs=[i for i,joint in enumerate(form.weights) if joint.startswith(('thigh','shin'))]
    return dict(weaponSockets=trace,zones=zones,indices=indices,color=color,frames=frames,legs=legs,vat=base64.b64encode(result.tobytes()).decode())

people=['infantry','archer','rider','captain','general','guardFoot','guardRide','sharpshooter','porter']
walls=['gatehouse','rampart','portcullis','beacon']
library={}
for i,name in enumerate(people+['horse','fort','house','pine','rock','crate']+walls):
    objects=[]
    lods=[]
    arm=None
    modules=[]
    for lod in range(2):
        if name in people: form=person(lod,name,build=opt.build,crest=opt.crest)
        elif name=='horse': form=horse(lod,opt.horse_length)
        elif name in walls: form=citadel(lod,name)
        else: form=scenery(lod,name)
        if lod==0 and form.bones:
            arm=rig(form,name+'_rig')
            animate(arm,name,tracks)
            objects.append(arm)
        obj=model(form,name+'_LOD'+str(lod),arm)
        if name=='rock': weather(obj)
        objects.append(obj)
        data=bake(obj,PERSON_FRAMES if name in people else HORSE_FRAMES if arm else 1,form)
        data['trace']=form.trace_vertex
        lods.append(data)
        pieces={}
        if name in ('general','captain'):
            pieces={'body':['body'],'armor':['tunic','coat','scale'],'boots':['shoes','wraps','boots'],'token':['jade','seal','knot']}
        elif name=='horse': pieces={'body':['mount'],'saddle':['plain','saddle','pannier']}
        for slot,items in pieces.items():
            for item in items:
                key=item+('Ride' if name in ('general','guardRide') else 'Foot' if name!='horse' else '')
                template=form
                if item=='scale':
                    template=person(lod,'guardRide' if name=='general' else 'guardFoot',build=opt.build,crest=opt.crest)
                part=wearable(template,slot,item)
                mesh=model(part,key+'_LOD'+str(lod),arm)
                modules.append(mesh)
                baked=bake(mesh,HORSE_FRAMES if name=='horse' else PERSON_FRAMES,part)
                baked['trace']=part.trace_vertex
                library.setdefault(key,dict(lods=[],radius=0,height=0))['lods'].append(baked)
    radius=.72 if name=='horse' else .43 if arm else max(abs(v[0]) for v in form.vertices)
    height=max(v[1] for v in form.vertices)
    library[name]=dict(lods=lods,radius=radius,height=height)
    scene.frame_set(1)
    bpy.ops.object.select_all(action='DESELECT')
    for item in objects: item.select_set(True)
    bpy.context.view_layer.objects.active=objects[0]
    scene.frame_end=PERSON_FRAMES if name in people else HORSE_FRAMES
    bpy.ops.export_scene.fbx(filepath=str(fbx/(name+'.fbx')),use_selection=True,
        add_leaf_bones=False,bake_anim=bool(arm),bake_anim_use_all_actions=False,
        bake_anim_use_nla_strips=False,apply_unit_scale=True,axis_forward='-Z',axis_up='Y')
    if modules:
        bpy.ops.object.select_all(action='DESELECT')
        for piece in [arm]+modules: piece.select_set(True)
        bpy.ops.export_scene.fbx(filepath=str(fbx/(name+'_parts.fbx')),use_selection=True,
            add_leaf_bones=False,bake_anim=True,bake_anim_use_all_actions=False,bake_anim_use_nla_strips=False,
            apply_unit_scale=True,axis_forward='-Z',axis_up='Y')
        objects[1].hide_set(True)
        objects[1].hide_render=True
        for piece in modules:
            visible=piece.name.endswith('_LOD0') and piece.name.startswith(('body','tunic','shoes','knot','mount','plain'))
            piece.hide_set(not visible)
            piece.hide_render=not visible
    objects[-1].hide_set(True)
    objects[-1].hide_render=True
    objects[0]['collision_radius']=radius
    objects[0]['collision_height']=height
    if name in walls:
        objects[0].location=(walls.index(name)*24,34,0)
    else: objects[0].location=(i*3 if i<=len(people) else (i-len(people)-1)*10,0 if i<=len(people) else 12,0)
scene.frame_end=PERSON_FRAMES
if tracks:
    valid={b.name for b in bpy.data.objects['captain_rig'].pose.bones}
    invalid={k for _,k in tracks}-valid
    if invalid: raise ValueError('Unknown target bones '+str(invalid))
for key,c in CLIPS.items():
    scene.timeline_markers.new(key,frame=c['start']+1)
(fbx/'gaits.json').write_text(json.dumps(dict(gaits=GAITS,saddleSocket=sockets),indent=2))
(fbx/'clips.json').write_text(json.dumps(CLIPS,indent=2))
catalog=dict(clips=CLIPS,gaits=GAITS,saddleSocket=sockets,palette=[int(c,16) for c in PALETTE.values()],models=library)
(ROOT/'src/generated/catalog.json').write_text(json.dumps(catalog,separators=(',',':')))
(fbx/'collisions.json').write_text(json.dumps(dict(entries=[dict(name=k,radius=v['radius'],height=v['height'])
    for k,v in library.items() if v['radius']>0])))
bpy.ops.wm.save_as_mainfile(filepath=str(source/'RiverMarch.blend'),compress=True)
