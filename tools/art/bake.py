"""Run in an isolated bpy process. Never execute in a working artist scene."""
from pathlib import Path
from math import sin, cos, pi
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
opt=args.parse_args()
fbx=opt.unity/'Assets'/'RiverMarch'
fbx.mkdir(parents=True,exist_ok=True)
source=ROOT/'assets'
source.mkdir(exist_ok=True)
bpy.ops.wm.read_factory_settings(use_empty=True)
scene=bpy.context.scene
scene.render.fps_base=1
PERSON_FRAMES=88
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

def animate(obj,name):
    riding=name in ('rider','general','guardRide')
    for i in range(32 if name=="horse" else PERSON_FRAMES):
        clip,step=divmod(i,8)
        phase=step*pi/4
        stride=sin(phase) if clip==0 else 0
        attack=clip in (1,4,5,6)
        guard=clip in (2,7,8,9)
        side=1 if clip in (1,2) else -1 if clip in (4,7) else 0
        lift=[0,.6,1,1,.96,.86,.43,0][step] if attack else 0
        travel=[0,.6,1,.33,-.34,-1,-.55,0][step] if attack else 0
        block=min(1,step/3) if guard else 0
        flinch=[0,.9,1,.84,.54,.3,.11,0][step] if clip==10 else 0
        thrust=[0,-.15,-.22,.6,1,.76,.36,0][step] if clip==6 else 0
        high=lift if clip==5 else 0
        arc=side*travel
        base=.76 if name in ('archer','sharpshooter') else .91 if riding else .34
        for bone in obj.pose.bones:
            k=bone.name
            s=-1 if k.endswith('-1') else 1
            a=b=c=0
            if k.startswith('thigh'): a=.67 if riding else .58*stride*s
            if k.startswith('shin'): a=-.83 if riding else -.67*max(0,s*cos(phase))*(clip==0)
            if k.startswith('arm'):
                a=base-(0 if riding else .46*stride*s)
                if s>0:
                    a+=(1.38-base)*lift+.96*high*travel+.26*thrust
                    if name in ('archer','sharpshooter'): a=base+.67*lift
                    b=-.64*arc
                    c=.35*arc
                else:
                    a+=.24*lift
                if guard:
                    target=1.18+.43*(clip==8)-.48*(clip==9)
                    a+=(target-base)*block
                    b=-.41*side*block
                    c=(side*.32-s*.38)*block
                a-=.41*flinch
            if k.startswith('hand'):
                if s>0 and name not in ('archer','sharpshooter'):
                    a=-.96*lift-.95*thrust-.37*base-.86*block
                    if side and attack:
                        a-=(.64 if riding else .46)*lift
                    b=-.34*arc-.38*side*block+.26*lift
                    c=-.45*side*block
                elif s<0:
                    a=-base-.24*lift
                    if guard: a-=(1.18+.43*(clip==8)-.48*(clip==9)-base)*block
            if k=='torso':
                a=.32*flinch-.19*thrust-.12*lift
                b=-.51*arc-.16*side*block
                c=.14*flinch-.08*side*block
            if k=='head':
                b=.32*arc
                a=.16*flinch+.09*lift
            if k=='neck': a=.08*stride
            if k=='tail': b=.2*sin(phase)
            if k.startswith(('upper','lower')):
                side,end=map(int,k[5:].split('_'))
                a=side*end*stride*.59 if k.startswith('upper') else -.61*end*max(0,side*end*cos(phase))*(clip==0)
            bone.rotation_mode='XYZ'
            bone.rotation_euler=(a,b,c)
            bone.keyframe_insert('rotation_euler',frame=i+1)
            if k=='root':
                bone.location=(0,.055*abs(stride) if clip==0 else .012*sin(phase)-.055*flinch,0)
                bone.keyframe_insert('location',frame=i+1)
    obj.animation_data.action.name=name+'__stride_strike_guard_idle_directions_recoil'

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

def bake(obj,frames,form):
    result=array('h')
    for frame in range(1,frames+1):
        scene.frame_set(frame)
        mesh=obj.evaluated_get(bpy.context.evaluated_depsgraph_get()).data
        if frame==1:
            mesh.calc_loop_triangles()
            indices=[i for tri in mesh.loop_triangles for i in tri.vertices]
            color=[0]*len(mesh.vertices)
            for poly in mesh.polygons:
                for v in poly.vertices: color[v]=list(PALETTE).index(mesh.materials[poly.material_index].name)
        for v in mesh.vertices:
            x,y,z=v.co
            result.extend(round(t*1000) for t in (x,z,-y))
    legs=[i for i,joint in enumerate(form.weights) if joint.startswith(('thigh','shin'))]
    return dict(indices=indices,color=color,frames=frames,legs=legs,vat=base64.b64encode(result.tobytes()).decode())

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
            animate(arm,name)
            objects.append(arm)
        obj=model(form,name+'_LOD'+str(lod),arm)
        if name=='rock': weather(obj)
        objects.append(obj)
        data=bake(obj,PERSON_FRAMES if name in people else 32 if arm else 1,form)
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
                baked=bake(mesh,32 if name=='horse' else PERSON_FRAMES,part)
                baked['trace']=part.trace_vertex
                library.setdefault(key,dict(lods=[],radius=0,height=0))['lods'].append(baked)
    radius=.72 if name=='horse' else .43 if arm else max(abs(v[0]) for v in form.vertices)
    height=max(v[1] for v in form.vertices)
    library[name]=dict(lods=lods,radius=radius,height=height)
    scene.frame_set(1)
    bpy.ops.object.select_all(action='DESELECT')
    for item in objects: item.select_set(True)
    bpy.context.view_layer.objects.active=objects[0]
    scene.frame_end=PERSON_FRAMES if name in people else 32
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
catalog=dict(palette=[int(c,16) for c in PALETTE.values()],models=library)
(ROOT/'src/generated/catalog.json').write_text(json.dumps(catalog,separators=(',',':')))
(fbx/'collisions.json').write_text(json.dumps(dict(entries=[dict(name=k,radius=v['radius'],height=v['height'])
    for k,v in library.items() if v['radius']>0])))
bpy.ops.wm.save_as_mainfile(filepath=str(source/'RiverMarch.blend'),compress=True)
