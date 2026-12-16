"""Design coordinates in metres: X right, Y up, -Z forward."""
from math import pi, sin, cos
from random import Random

PALETTE = dict(ink='25212a', steel='445462', trim='edb959', team='168a85',
               skin='da9460', light='ede2bd', leather='703c29', mane='342327',
               red='aa3621', stone='917b62', roof='324450', pine='315343',
               moss='58704b', amber='cf782f', wood='865331', wall='dac297')

class Form:
    def __init__(self, lod):
        self.lod = lod
        self.vertices, self.faces, self.colors, self.weights = [], [], [], []
        self.bones = {}
        self.joint = 'root'
        self.trace_vertex = -1
        self.layer = 'body'
        self.layers = []

    def bind(self, name, pivot, parent='root'):
        self.joint = name
        self.bones[name] = (pivot, parent)

    def rings(self, color, rings, n=8, tilt=0):
        """Loft a stack of elliptical cross sections, tapering each independently."""
        if self.lod:
            n = min(n, 4)
        start = len(self.vertices)
        for x,y,z,w,d in rings:
            for i in range(n):
                a = (i+.5)*2*pi/n
                r = .70710678 if n == 4 else 1
                self.vertices.append((x+cos(a)*w/(2*r), y+tilt*cos(a), z+sin(a)*d/(2*r)))
                self.weights.append(self.joint)
        end = len(self.vertices)
        faces = [list(range(start,start+n)), list(reversed(range(end-n,end)))]
        for k in range(start,end-n,n):
            for i in range(n):
                a,b = k+i,k+(i+1)%n
                faces.append((a,a+n,b+n,b))
        self.colors.extend([color]*len(faces))
        self.faces.extend(faces)
        self.layers.extend([self.layer]*len(faces))

    def block(self, color, x,y,z,w,h,d,n=4,taper=1,lean=0):
        self.rings(color,[(x,y-h/2,z,w,d),(x,y+h/2,z+lean,w*taper,d*taper)],n)


def person(lod, kit, scale=1, build=1, crest=1):
    f=Form(lod)
    b=f.block
    mounted=kit in ('rider','general','guardRide')
    hero=kit in ('general','captain','guardFoot','guardRide')
    heavy=kit.startswith('guard')
    civilian=kit=='porter'
    bronze='wood' if civilian else 'trim' if hero or kit=='sharpshooter' else 'steel'
    f.bind('root',(0,0,0),None)
    f.bind('torso',(0,.84,0))
    f.layer='armor'
    f.rings('team',[(0,.61,0,.78,.54),(0,.97,0,.48,.38),(0,1.37,0,.72,.46)])
    b('steel',0,1.15,0,.58,.39,.49,8,1.24)
    b('ink',0,.955,0,.64,.12,.51,8)
    b('team',0,1.39,0,.54,.14,.51,8)
    if not lod:
        b('trim',0,.96,-.26,.16,.103,.04)
        for i in range(3):
            b('ink',0,1.035+.098*i,0,.63+i*.028,.024,.506,8)
            b('trim' if hero else 'steel',0,.66+i*.086,0,.78-i*.065,.05,.55-i*.043,8)
        if hero:
            f.rings('team',[(0,.51,.51,.99,.07),(0,1.1,.29,.76,.09),(0,1.42,.21,.69,.14)])
            b('trim',0,.56,.50,.99,.05,.08)
            b('trim',0,1.15,.35,.09,.33,.052)
    if heavy:
        b('steel',0,1.205,-.04,.704,.48,.54,8)
        b('trim',0,1.155,-.322,.217,.173,.05,6)
        b('ink',0,1.166,.352,.254,.294,.054)
        b('trim',0,1.175,.39,.18,.18,.055)
        if not lod:
            for sign in (-1,1):
                b('trim',sign*.225,1.232,-.313,.034,.33,.04)
                b('ink',sign*.277,.748,.185,.18,.34,.154,6,.78)
                b('trim',sign*.277,.613,.19,.19,.037,.162,6)
    f.layer='body'
    f.bind('head',(0,1.41,0),'torso')
    f.rings('skin',[(0,1.4,-.06,.31,.33),(0,1.53,-.04,.51,.5),(0,1.79,0,.54,.56)])
    b('ink',0,1.64,.118,.57,.39,.38,8)
    f.rings(bronze,[(0,1.73,0,.68,.68),(0,1.93,0,.51,.54),(0,2,0,.16,.19)])
    b('ink',0,1.75,0,.69,.055,.72,8)
    if not lod:
        b('trim',0,1.78,-.33,.083,.13,.042)
        for s in [-1,1]:
            b('ink',s*.115,1.62,-.267,.06,.066,.038)
            b('ink',s*.115,1.69,-.272,.112,.022,.028)
            b('steel',s*.249,1.54,.053,.094,.31,.36,6,1.2)
        if hero:
            b('mane',0,1.426,-.212,.205,.14,.13,6,1.34)
    if civilian:
        b('amber',0,1.786,0,1.02,.08,1.02,8,.94)
        b('amber',0,1.93,0,.95,.25,.95,8,.11)
    if kit=='sharpshooter':
        b('team',0,1.38,.24,.72,.12,.23,8)
        b('trim',0,1.41,.35,.31,.18,.08,6)
    if hero or mounted or kit=='sharpshooter':
        f.rings('red' if hero else 'team',[(0,1.97,0,.112,.14),(0,2+.21*crest,.086,.21,.21),(0,2+.26*crest,.4,.043,.075)],6)
    for s in [-1,1]:
        x=s*.375
        f.bind('arm'+str(s),(x,1.317,0),'torso')
        f.layer='armor'
        b('team',x,1.12,0,.229,.422,.259,6,1.2)
        b(bronze,x,1.313,0,.348,.23,.47,6,.8)
        b('leather',x,.89,-.07,.212,.26,.217,6,1,.07)
        f.layer='body'
        b('skin',x,.761,-.117,.183,.165,.178,6)
        f.layer='armor'
        if not lod:
            b('trim',x,1.237,0,.36,.041,.481,6)
            b('ink',x,.823,-.1,.226,.041,.243,6)
            b('steel' if heavy else 'team',x,.921,-.06,.23,.123,.252,6)
            b(bronze,x,.859,-.09,.232,.027,.259,6)
        if heavy:
            b('steel',s*.421,1.29,0,.45,.34,.55,6,.74)
            b('trim',s*.421,1.14,0,.46,.05,.563,6)
        f.layer='body'
        f.bind('hand'+str(s),(x,.761,-.117),'arm'+str(s))
        if s==1 and not civilian:
            if kit in ('archer','sharpshooter'):
                f.rings('wood',[(x,.14,-.19,.038,.04),(x,.75,-.38,.054,.074),(x,1.36,-.19,.036,.041)],4)
            else:
                b('trim',x,.76,-.27,.263,.079,.071)
                f.rings('light',[(x,.72,-.27,.064,.111),(x,.94,-.73,.083,.12),(x,1.37 if hero else 1.2,-1.54 if mounted else -1.17,.018,.023)],4)
                f.trace_vertex=len(f.vertices)-4
        elif kit=='infantry' or heavy:
            f.layer='armor'
            w=.74 if heavy else .55
            h=.94 if heavy else .74
            b(bronze,x,.84,-.28,w,h,.115,6)
            b('team',x,.84,-.35,w-.08,h-.1,.048,6)
            if not lod:
                b('ink',x,.84,-.382,.105,h-.09,.033)
                for sign in (-1,1):
                    b('trim',x,.84+sign*h*.28,-.392,w*.7,.029,.04)
            b('trim',x,.84,-.412,.215,.21,.068,6)
            if heavy: b('red',x,.84,-.451,.097,.112,.038,6)
        f.layer='body'
        leg=s*(.41 if mounted else .166)
        f.bind('thigh'+str(s),(leg,.824,0))
        b('ink',leg,.62,0,.251,.467,.296,6)
        f.bind('shin'+str(s),(leg,.419,0),'thigh'+str(s))
        f.layer='boots'
        b('leather',leg,.267,0,.213,.396,.224,6,1.15)
        b('ink',leg,.083,-.06,.231,.155,.377,6)
    if civilian:
        f.colors=[{'steel':'team','trim':'leather','ink':'mane'}.get(c,c) for c in f.colors]
    def size(v): return (v[0]*build*scale,v[1]*scale,v[2]*scale)
    f.vertices=list(map(size,f.vertices))
    f.bones={k:(size(v),p) for k,(v,p) in f.bones.items()}
    return f


def horse(lod, length=1):
    f=Form(lod)
    b=f.block
    f.bind('root',(0,0,0),None)
    f.rings('leather',[(0,.78,0,.46,1.38),(0,1.13,0,.87,2.08),(0,1.47,0,.71,1.92),(0,1.57,0,.48,1.42)],10)
    f.layer='saddle'
    b('team',0,1.36,.04,.91,.38,1.12,8)
    b('trim',0,1.212,.04,.93,.054,1.16,8)
    b('mane',0,1.55,.04,.77,.2,.85,8)
    f.layer='body'
    f.bind('saddleSocket',(0,1.62,.04))
    f.bind('neck',(0,1.31,-.63))
    f.rings('leather',[(0,1.07,-.72,.59,.56),(0,1.66,-.82,.58,.66),(0,2.21,-1.077,.366,.346)])
    b('mane',0,1.867,-.53,.199,.78,.17,6,1,-.324)
    f.rings('leather',[(0,1.69,-1.533,.32,.31),(0,1.96,-1.32,.44,.714),(0,2.265,-1.21,.391,.427)])
    b('mane',0,1.744,-1.521,.351,.16,.351,8)
    for s in [-1,1]:
        b('leather',s*.135,2.34,-1.09,.139,.26,.139,5,.16)
        b('ink',s*.2,2.086,-1.345,.05,.07,.083)
        if not lod:
            b('trim',s*.22,1.976,-1.301,.041,.05,.67)
            b('ink',s*.26,1.836,-1.15,.024,.022,1.41,4,1,1.19)
        for end in [-1,1]:
            x,z=s*.246,end*.697
            key=str(s)+'_'+str(end)
            f.bind('upper'+key,(x,1.21,z))
            b('leather',x,.923,z,.196,.702,.224,7,1.72)
            f.bind('lower'+key,(x,.594,z),'upper'+key)
            b('leather',x,.357,z,.143,.52,.156,6,1.27)
            b('mane',x,.087,z-.032,.217,.167,.263,6,.84)
    f.bind('tail',(0,1.44,.95))
    b('mane',0,.91,1.23,.18,1.05,.19,6,1.27,-.287)
    f.vertices=[(x,y,z*length) for x,y,z in f.vertices]
    f.bones={k:((v[0],v[1],v[2]*length),p) for k,(v,p) in f.bones.items()}
    return f


def scenery(lod, kind, seed=6):
    rng=Random(seed)
    f=Form(lod)
    b=f.block
    if kind=='rock':
        f.rings('stone',[(0,-.17,0,1.2,.95),(.12,.34,0,1.73,1.27),(-.16,.97,.04,.66,.67)],7,.12)
    elif kind=='pine':
        b('wood',0,1.7,0,.37,3.4,.37,6,.5)
        for i in range(4 if not lod else 2):
            w=3.75-.69*i
            b('pine' if i%2==0 else 'moss',0,2.64+i*.92,0,w,2.73,w,7,.088)
    elif kind=='crate':
        b('wood',0,.5,0,1,1,1)
        for s in [-1,1]: b('ink',s*.35,.5,0,.07,1.04,1.04)
    else:
        levels=3 if kind=='fort' else 1
        width=6 if kind=='fort' else 4.8
        base=4 if levels>1 else .45
        b('stone',0,base/2,0,width+1,base,width+1,4,.89)
        for i in range(levels):
            y=base+3.27*i
            w=width-.79*i
            b('wall',0,y+1.22,0,w,2.47,w)
            for s in [-1,1]:
                b('wood',0,y+1.1,s*w*.5,1.23,2.22,.1)
                if not lod:
                    for j in [-1,1]:
                        b('red',j*(w/2-.06),y+1.18,s*w*.5,.23,2.52,.25)
                        b('ink',j*w*.28,y+1.46,s*w*.5,.81,.78,.12)
                        for k in [-1,0,1]: b('wood',j*w*.28+k*.25,y+1.46,s*(w/2+.07),.04,.8,.03)
            b('red',0,y+2.33,0,w+.66,.23,w+.66)
            f.rings('roof',[(0,y+2.47,0,w+2,w+2),(0,y+2.8,0,w+.44,w+.44),(0,y+3.86,0,w-.31,.32)],4)
            b('ink',0,y+3.86,0,w+.51,.21,.28)
            if not lod:
                for j in range(5):
                    b('trim',rng.uniform(-w*.42,w*.42),y+2.175,-w*.52,.104,.16,.104)
    return f


def citadel(lod, kind):
    """Twin-eaved frontier keep; the opening spans x=-6..6 in world units."""
    f=Form(lod)
    b=f.block
    def roof(y,w,d):
        b('red',0,y-.21,0,w-.6,.38,d-.5)
        f.rings('roof',[(0,y,0,w,d),(0,y+.25,0,w-1.2,d-1.1),
                        (0,y+1.85,0,w-4,.44)],4)
        b('ink',0,y+1.91,0,w-3,.24,.44)
        for side in [-1,1]:
            b('trim',side*(w-3)/2,y+2.09,0,.29,.6,.27,6,.32)
            if not lod:
                for i in range(-6,7):
                    b('wood',i*(w-2)/13,y-.33,side*(d/2-.47),.2,.31,.64)
                for j in [-1,1]:
                    b('roof',j*(w/2-.34),y+.2,side*(d/2-.48),.76,.53,1.12,4,.55)
    if kind=='gatehouse':
        for side in [-1,1]:
            b('stone',side*8,2.55,0,4,7.1,4)
            b('ink',side*8,5.87,0,4.12,.31,4.16)
            for face in [-1,1]:
                b('red',side*6.25,3.35,face*1.96,.49,7.32,.46,8)
                b('trim',side*6.25,5.85,face*1.96,.55,.22,.56,8)
                b('red',side*8.15,3.46,face*2.07,1.21,4.26,.085)
                b('trim',side*8.15,1.47,face*2.07,1.23,.18,.13)
                b('trim',side*8.15,4.21,face*2.07,.66,.63,.15,6)
        b('wood',0,6.97,0,20,1.8,4)
        b('wall',0,8.24,0,16.8,1.9,4.05)
        b('wall',0,10.97,0,13.4,2.55,3.64)
        for face in [-1,1]:
            b('ink',0,7.14,face*2.1,4.8,1.15,.28)
            for i in [-1,0,1]:
                b('trim',i*1.18,7.14,face*2.24,.51,.52,.08,6)
            for i in range(-4,5):
                b('red',i*2.06,8.38,face*2.04,.22,2.02,.23)
            for i in range(-3,4):
                b('ink',i*1.85,11.21,face*1.85,1.49,1.38,.17)
                if not lod:
                    for j in [-1,0,1]:
                        b('wood',i*1.85+j*.42,11.2,face*1.97,.094,1.41,.09)
                    b('red',i*1.85,10.51,face*1.98,1.85,.11,.15)
        roof(9.42,21.8,6.42)
        roof(12.48,17.9,6.24)
    elif kind=='rampart':
        b('stone',0,2.32,0,6.02,7,4)
        b('roof',0,5.84,0,6.02,.27,4.2)
        for face in [-1,1]:
            for i in [-2,0,2]:
                b('stone',i,6.47,face*1.6,1.19,1.04,.84)
                b('ink',i,7,face*1.6,1.29,.105,.9)
            if not lod:
                for i in range(6):
                    b('wood',0,.4+i*.92,face*2.004,6,.041,.024)
                    for j in [-1,1]:
                        b('wood',j*1.46+(i%2)*.88,i*.92,face*2.004,.034,.81,.024)
    elif kind=='portcullis':
        for i in range(-7,8):
            b('red',i*.8,2.6,0,.793,7.2,.33)
            if not lod:
                for y in [1.31,2.67,4.13,5.47]:
                    for face in [-1,1]:
                        b('trim',i*.8,y,face*.16,.127,.14,.147,6)
        for y in [.62,3.37,5.91]:
            b('ink',0,y,0,12,.28,.44)
        for x in [-5.8,0,5.8]:
            b('ink',x,2.67,0,.28,7.26,.46)
    elif kind=='beacon':
        b('stone',0,.25,0,1.65,.58,1.65,8,.87)
        b('red',0,1.22,0,.86,1.5,.86,8,.69)
        b('ink',0,2.02,0,1.07,.62,1.07,8,1.72)
        b('trim',0,2.31,0,1.86,.092,1.86,8)
        for i in range(7):
            a=2*pi*i/7
            b('amber',.42*cos(a),2.72,.42*sin(a),.53,1.28+.5*sin(i*3),.56,5,.05,.23)
        b('light',0,2.97,0,.58,1.83,.59,6,.06)
    return f

def wearable(src,slot,item):
    f=Form(src.lod)
    f.bones=src.bones
    indices={}
    for face,col,layer in zip(src.faces,src.colors,src.layers):
        if layer!=slot: continue
        if item=='coat': col={'team':'red','steel':'light','ink':'leather'}.get(col,col)
        if item=='saddle' and col=='team': col='red'
        if item=='wraps' and col=='leather': col='light'
        f.colors.append(col)
        for i in face:
            if i not in indices:
                indices[i]=len(f.vertices)
                f.vertices.append(src.vertices[i])
                f.weights.append(src.weights[i])
        f.faces.append([indices[i] for i in face])
    f.trace_vertex=indices.get(src.trace_vertex,-1)
    if f.trace_vertex>=0:
        f.sections=[[indices[i+j] for j in range(4)] for i in range(src.trace_vertex-8,src.trace_vertex+1,4)]
    if item in ('saddle','pannier'):
        for s in (-1,1):
            if item=='pannier':
                f.block('leather',s*.51,1.22,.62,.41,.56,.62,6)
                f.block('amber',s*.51,1.44,.62,.44,.16,.66,6)
                f.block('trim',s*.51,1.25,.94,.08,.41,.05)
            else:
                f.block('red',s*.42,1.14,.32,.12,.52,1.0)
                f.block('trim',s*.42,.91,.32,.13,.07,1.03)
    if item in ('boots','wraps'):
        for s in (-1,1):
            f.joint='shin'+str(s)
            x=f.bones[f.joint][0][0]
            for j in range(3 if item=='wraps' else 1):
                f.block('red' if item=='wraps' else 'trim',x,.418-j*.092,0,.284,.045,.286,6)
            if item=='boots': f.block('steel',x,.27,-.109,.196,.26,.09,6)
    if slot=='token':
        f.joint='torso'
        color={'jade':'pine','seal':'amber','knot':'red'}[item]
        for z in (-.36,.47):
            f.block('trim',-.19,1.18,z,.034,.38,.036)
            f.block(color,-.19,1.035,z,.20,.22,.09,8 if item=='jade' else 4)
            f.block('trim',-.19,1.035,z,.085,.085,.11,6)
            if item=='knot': f.block('red',-.19,.83,z,.086,.25,.07,6,1.6)
    if item=='coat':
        f.joint='torso'
        f.block('red',0,.85,.51,.91,.83,.085,4,.79,-.17)
        f.block('trim',0,.475,.53,.94,.062,.12)
    return f
