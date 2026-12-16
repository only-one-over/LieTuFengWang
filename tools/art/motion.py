"""Clip authoring, optional FBX resampling and local-space retargeting."""
import json
from math import sin, cos, pi
import bpy
from mathutils import Euler

CLIPS = {}
def clip(key, count, seconds, loop=False, contact=None):
    CLIPS[key] = dict(start=sum(c['count'] for c in CLIPS.values()), count=count,
                      duration=seconds, loop=loop, contact=contact or [])

clip('walk',12,.64,True)
clip('idle',9,2.1,True)
clip('charge',10,.46,True)
clip('fall',15,.86)
# Hooves ordered left front, left rear, right front, right rear.
GAITS=dict(CLIPS)
def horse_clip(key,count,seconds,loop=False):
    GAITS[key]=dict(start=sum(c['count'] for c in GAITS.values()),count=count,duration=seconds,loop=loop,contact=[])
horse_clip('trot',12,.53,True)
horse_clip('canter',14,.49,True)
horse_clip('reverse',10,.83,True)
horse_clip('brake',9,.38)
horse_clip('flinch',7,.31)
horse_clip('stumble',13,.67)
# First contact phase per leg, stance fraction and excursion.
PATTERNS={
    'walk':([0,.75,.5,.25],.59,.31),
    'trot':([0,.5,.5,0],.43,.48),
    'canter':([.51,0,.25,.25],.35,.58),
    'charge':([.48,0,.36,.12],.27,.73),
    'reverse':([.5,0,0,.5],.61,-.26),
}
HORSE_FRAMES=sum(c['count'] for c in GAITS.values())
for side in ('right','left','up','down'):
    clip(side,17 if side=='up' else 15,.78 if side=='up' else .62,contact=[.33,.67])
    clip('guard_'+side,5,.12)
    clip('hit_'+side,7,.24)
clip('rebound',6,.18)
clip('break',10,.62)
PERSON_FRAMES=sum(c['count'] for c in CLIPS.values())

for key,c in list(CLIPS.items())+list(GAITS.items()):
    c.update(startFrame=c['start'],frameCount=c['count'],contactWindow=c['contact'],
             footContactEvents=PATTERNS[key][0] if key in PATTERNS else [],
             blendProfile=.14 if c['loop'] else .085)

def samples(c):
    for i in range(c['count']):
        yield c['start']+i+1, i/(c['count'] if c['loop'] else c['count']-1)

def imports(path):
    if not path:
        return {}
    tracks={}
    for key,spec in json.loads(path.read_text(encoding='utf-8-sig')).items():
        c=CLIPS[key]
        if not spec['license'].strip() or not spec['bones']:
            raise ValueError('Supply license and bone map for '+key)
        bpy.ops.wm.read_factory_settings(use_empty=True)
        bpy.ops.import_scene.fbx(filepath=str((path.parent/spec['file']).resolve()),use_anim=True)
        arm,=[o for o in bpy.context.scene.objects if o.type=='ARMATURE' and
              ('rig' not in spec or o.name==spec['rig'])]
        start,end=spec['range']
        if end<=start or not arm.animation_data or not arm.animation_data.action:
            raise ValueError('Missing animation or invalid frame range for '+key)
        for frame,t in samples(c):
            f=start+t*(end-start)
            bpy.context.scene.frame_set(int(f),subframe=f-int(f))
            for target,source in spec['bones'].items():
                p=arm.pose.bones[source]
                # Express local rotation delta in the target rig's common rest axes.
                rest=p.bone.matrix_local.to_quaternion()
                basis=arm.matrix_world.to_quaternion() @ rest
                axes=Euler(spec.get('axes',{}).get(target,(0,0,0))).to_quaternion()
                basis=axes @ basis
                q=basis @ p.matrix_basis.to_quaternion() @ basis.inverted()
                tracks[frame,target]=(q,min(1,max(0,spec.get('weight',.82))),spec.get('models',[]))
    return tracks

def ease(v):
    v=min(1,max(0,v))
    return v*v*(3-2*v)

def animate(obj,name,tracks):
    riding=name in ('rider','general','guardRide')
    ranged=name in ('archer','sharpshooter')
    for key,c in (GAITS if name=='horse' else CLIPS).items():
        for frame,t in samples(c):
            phase=t*2*pi
            gallop=key=='charge'
            pattern=PATTERNS.get(key)
            jolt=sin(pi*t)**2 if key in ('brake','flinch','stumble') else 0
            walking=gallop or key=='walk'
            stride=sin(phase) if walking else 0
            guard=key.startswith('guard_')
            attack=bool(c['contact'])
            side=1 if key.endswith('right') else -1 if key.endswith('left') else 0
            block=ease(t) if guard else 0
            fall=ease((t-.08)/.79) if key=='fall' else 0
            hit=key.startswith('hit_') or key in ('break','rebound')
            recoil=(1.5 if key=='break' else .65 if key=='rebound' else 1)*ease(t*5)*(1-ease((t-.23)/.77)) if hit else 0
            lift=travel=drive=arc=0
            if attack:
                begin,end=c['contact']
                lift=ease(t/begin)*(1-ease((t-end-.045)/(1-end-.045)))
                travel=(1-2*ease((t-begin)/(end-begin)))*lift
                arc=side*travel
                drive=ease((t-begin+.09)/.32)*(1-ease((t-end)/.33))
            base=.76 if ranged else .91 if riding else .34
            for bone in obj.pose.bones:
                k=bone.name
                s=-1 if k.endswith('-1') else 1
                a=b=z=0
                if k.startswith('thigh'):
                    a=.67 if riding else .57*stride*s+.23*lift*s
                if k.startswith('shin'):
                    a=-.83 if riding else -.68*max(0,s*cos(phase))*walking-.25*lift*(s<0)
                if k.startswith('arm'):
                    a=base-(0 if riding else .46*stride*s)
                    if s>0:
                        a+=(1.41-base)*lift+(.55 if travel>0 else .26)*travel*(key=='up')+.18*drive
                        if ranged: a=base+.67*lift
                        b=-.66*arc
                    else:
                        a+=.35*lift
                        z=.27*lift
                    if guard:
                        a+=(1.18+.43*(key=='guard_up')-.48*(key=='guard_down')-base)*block
                        b=-.41*side*block
                        z=(side*.32-s*.38)*block
                    a-=.5*recoil+.6*fall
                    z+=s*.54*fall
                    if key=='rebound': a+=1.02*recoil
                if k.startswith('hand'):
                    if s>0 and not ranged:
                        a=-.37*base*(1-lift)-1.83*lift-.85*block-.38*drive
                        a+=(.56 if travel>0 else .14)*travel*(key=='up')-.21*lift*riding
                        b=-.36*arc-.38*side*block+.31*lift
                        z=-.45*side*block
                    elif s<0:
                        a=-base-.35*lift
                        if guard: a-=(1.18+.43*(key=='guard_up')-.48*(key=='guard_down')-base)*block
                if k=='torso':
                    a=(.42 if key!='hit_down' else -.34)*recoil+.09*lift-.35*drive-.28*gallop-.07*walking
                    b=-.56*arc-.16*side*block+.29*side*recoil+.11*stride
                    z=.32*side*recoil-.11*side*lift+.24*fall
                if k=='head':
                    b=.36*arc-.09*stride
                    a=.21*recoil+.15*drive+.13*gallop
                if k=='neck': a=(.06+.085*gallop)*sin(phase+.65)-.18*gallop-.33*jolt
                if k=='tail': b=.27*sin(phase)
                if k.startswith(('upper','lower')):
                    leg,end=map(int,k[5:].split('_'))
                    if pattern:
                        offsets,stance,span=pattern
                        local=(t-offsets[(leg+1)+int(end>0)])%1
                        swing=max(0,(local-stance)/(1-stance))
                        travel=local/stance if local<stance else 1-ease(swing)
                        a=span*(1-2*travel) if k.startswith('upper') else .79*end*sin(pi*swing)
                    else: a=jolt*(-end*.43 if key=='brake' else .43)
                if k=='root':
                    a=1.49*fall if name!='horse' else 0
                    z=1.48*fall if name=='horse' else 0
                    bob=(.092 if gallop else .045)*abs(stride) if walking else .012*sin(phase)
                    if name=='horse' and not fall:
                        amp={'walk':.025,'trot':.073,'canter':.103,'charge':.14,'reverse':.024}.get(key,.012)
                        bob=-amp*cos(phase*(2 if key in ('trot','walk') else 1))-.14*jolt
                        a=amp*.55*sin(phase)+jolt*(.16 if key=='brake' else -.17)
                        z=.038*sin(phase) if pattern else .12*jolt
                    if riding and walking: bob=0
                    bone.location=(.075*side*lift-.12*side*recoil+.55*z,
                                   bob-.09*lift-.06*recoil+(.25 if name!='horse' else .45)*fall,
                                   .13*lift-.35*drive+.11*recoil)
                    bone.keyframe_insert('location',frame=frame)
                q=Euler((a,b,z)).to_quaternion()
                if (frame,k) in tracks and name!='horse':
                    imported,weight,models=tracks[frame,k]
                    if not models or name in models: q=q.slerp(imported,weight)
                bone.rotation_mode='QUATERNION'
                bone.rotation_quaternion=q
                bone.keyframe_insert('rotation_quaternion',frame=frame)
    obj.animation_data.action.name=name+'__RiverMarch'
