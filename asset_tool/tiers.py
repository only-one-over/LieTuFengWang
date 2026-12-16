"""RiverMarch art tiers. Run standalone with the project's bpy Python."""
import json
from math import sin, cos, pi
from pathlib import Path

import bpy
from mathutils import Vector
from generals import Figure, COLORS, head, studio

OUT = Path(__file__).resolve().parent / "output" / "tiers"
COLORS.update(slate="334251", blue="28394b", edge="748899", flax="b69365",
              bay="914e36", chestnut="723923", pearl="ddd1b9", dusk="323039",
              saffron="ecb650", rope="d1a375", rust="873523", linen="d8bf8b")


class Model(Figure):
    def __init__(self, name, sides):
        super().__init__(name, 0)
        self.sides = sides

    def loft(self, color, *rows, n=None):
        super().loft(color, *rows, n=n or self.sides)

    def oval(self,c,x,y,z,w,d,h,n=None):
        rings = 6 if self.sides >= 12 else 4
        self.loft(c,*[(x,y,z+h*sin(a),w*cos(a),d*cos(a))
                      for a in [(i/rings-.5)*3.02 for i in range(rings+1)]],n=n)

    def stud(self,x,y,z,r=.014):
        self.oval("gold",x,y,z,r,r,r,6)


def soldier(t, detail=None):
    f = Model(f"T{t}",[16,12,8,6][t])
    b,l,o = f.band,f.loft,f.oval
    w = [.346,.314,.283,.259][t]
    cloth = ["wine","navy","teal","flax"][t]
    trim = ["gold","bronze","boot","boot"][t]
    plate = ["blue","slate","bronze","flax"][t]
    for s in (-1,1):
        x = s*w*.56
        l("dusk",(x,0,.22,.085,.09),(x,.025,.45,.115,.12),(x*.78,0,.84,w*.53,.176))
        l("boot",(x,.057,.006,.119,.177),(x,.064,.072,.123,.175),
          (x,.009,.147,.092,.11),(x,0,.37,.109,.114))
        b("ink",x,.061,.004,.124,.182,.03)
        b(trim,x,0,.35,.116,.125,.035)
        if t<3:
            l(plate,(x,.089,.099,.062,.041),(x,.091,.341,.093,.055),(x,.089,.408,.033,.035))
            if t<2:
                f.stud(x,.146,.324,.019)
                b(trim,x,0,.166,.103,.132,.021)
        x = s*w*1.47
        l(cloth,(x,.024,.93,.104,.128),(x,.02,1.09,.128,.136),(x*.76,0,1.34,.157,.169))
        l("boot" if t<3 else "skin",(x*1.12,.082,.775,.068,.077),(x,.018,1.026,.105,.115))
        b(trim,x*1.1,.07,.79,.085,.095,.034)
        if detail:
            detail.hand(f,s,x*1.135)
        else:
            o("skin",x*1.135,.084,.732,.079,.087,.097)
        if t<3:
            if not detail:
                o("skin",x*1.135-s*.059,.13,.742,.038,.039,.058,6)
            b(plate,x*1.045,.103,.843,.076,.051,.147,1.19)
            for i in range(3-t):
                z = 1.155+i*.071
                r = w*(.63-i*.073)
                b(trim,x*.83,.006,z,r,.207,.021)
                b(plate,x*.83,.006,z+.021,r,.208,.085,.83)
                if t==0:
                    for a in (-.68,0,.68):
                        f.stud(x*.83+r*sin(a),.201*cos(a),z+.045)
        if t==0:
            for i in range(3):
                f.stud(x*1.049,.155,.863+i*.048,.011)
    l(cloth,(0,0,.48,w*1.34,.271),(0,0,.894,w,.221),(0,0,1.3,w*1.29,.26),(0,0,1.439,.184,.184))
    b("boot",0,0,.866,w*1.12,.271,.098)
    b(trim,0,.267,.877,.094,.033,.074)
    if t<3:
        b(plate,0,0,.963,w*1.085,.256,.346,1.22,n=f.sides)
        for j in range(3):
            b(plate,0,0,.572+j*.094,w*(1.35-.092*j),.299-j*.01,.092,.942,n=f.sides)
        b(trim,0,0,.55,w*1.36,.299,.026,n=f.sides)
        for j in range(2):
            b(trim,0,0,1.046+j*.114,w*(1.17+.09*j),.28+j*.021,.022,n=f.sides)
    else:
        l("boot",(-.187,.141,.958,.051,.035),(0,.235,1.147,.056,.036),(.233,.133,1.36,.061,.044))
    b(cloth if t<3 else "teal",0,0,1.316,w*1.23,.295,.112,.63)
    if t<2:
        l(cloth,(0,-.259,.15+t*.26,.65-t*.14,.188),(0,-.201,.99,.446,.138),(0,-.108,1.362,.417,.169))
        for s in (-1,1):
            l(trim,(s*(.58-t*.135),-.197,.156+t*.26,.033,.041),(s*.354,-.159,1.359,.03,.045))
        for i in range(-3,4):
            a=i*.345
            for j in range(3):
                x,y=(w*(1.29-j*.091))*sin(a),(.294-j*.009)*cos(a)
                b("slate" if i%2 else "blue",x,y,.58+j*.094,.057,.035,.081,.91,6)
                if not t:
                    f.stud(x,y+.033,.641+j*.094,.009)
        for s in (-1,1):
            for j in range(3):
                b(trim,s*.211,.243,1.004+j*.097,.028,.037,.079)
    if detail:
        detail.face(f)
    else:
        head(f,.21 if t<2 else .193)
    if t>0:
        b("wine",0,.219,1.487,.051,.012,.013)
    if t==3:
        b("teal",0,0,1.662,.231,.25,.073)
        o("ink",0,-.044,1.823,.093,.091,.086)
    else:
        l(plate,(0,0,1.678,.281,.282),(0,0,1.777,.251,.255),(0,0,1.864,.142,.143),(0,0,1.887,.054,.054))
        b(trim,0,0,1.662,.288,.296,.042,n=f.sides)
        for s in (-1,1):
            b(plate,s*.216,.013,1.476,.067,.166,.199,.94)
        if t<2:
            b(trim,0,.282,1.634,.061,.034,.119,.55,5)
            b(trim,0,0,1.851,.082,.081,.088)
            l("red",(0,0,1.911,.049,.058),(-.058,0,2.015,.076,.087),(-.117+.061*t,0,2.053,.056,.069))
            l("red",(-.64+.34*t,-.141,1.61+.23*t,.009,.012),(-.47+.24*t,-.108,1.883,.115,.075),
              (-.214+.108*t,-.043,1.99,.248-.103*t,.121),(-.122+.069*t,0,2.081,.145-.055*t,.044))
    if t==0:
        if not detail:
            l("ink",(0,.239,1.277,.024,.021),(0,.145,1.43,.221,.14),(0,.149,1.49,.196,.091))
            b("snow",0,.245,1.474,.074,.027,.025)
        b("fur",0,0,1.271,.628,.356,.158,.55,n=16)
        for s in (-1,1):
            for k in range(11):
                a=2*pi*k/11
                x,y=s*(.417+.227*cos(a)),.304*sin(a)
                l("shade" if k%3==0 else "fur",(x*1.135,y*1.199,1.128+.043*(k%4),.005,.01),
                  (x*.93,y,1.321,.107,.102),(x*.68,y*.68,1.458,.027,.053),n=6)
        for z,y,r in [(1.133,.308,.103),(.914,.307,.073)]:
            o("gold",0,y,z,r,.044,r)
            o("wine",0,y+.042,z,r*.52,.022,r*.52,8)
    if detail:
        detail.armor(f)
    return f.finish()


def horse(t, detail=None):
    f = Model(f"H{t}",[16,10,7][t])
    b,l,o = f.band,f.loft,f.oval
    coat = ["pearl","dusk","bay"][t]
    hair = ["shade","ink","boot"][t]
    cloth = ["wine","teal","flax"][t]
    trim = ["gold","bronze","boot"][t]
    l(coat,(0,.088,.749,.206,.667),(0,0,.932,.389,.937),(0,0,1.264,.425,1.02),
      (0,0,1.478,.344,.913),(0,0,1.543,.213,.701))
    for s in (-1,1):
        x=s*.222
        for end in (-1,1):
            if detail:
                detail.leg(f,s,end)
                continue
            front = end==1
            p=.67*end
            toe=p-.142*s
            knee=p-.091*s+(.011 if front else -.164)
            o(coat,x,p,1.135,.209,.316,.414)
            l(coat,(x,knee,.491,.078,.093),(x,knee,.617,.111,.118),
              (x,p+.089,.853,.144,.176),(x,p,1.226,.194,.237))
            l(coat,(x,toe-.039,.124,.081,.093),(x,toe-.083,.224,.085,.088),
              (x,knee,.448,.06,.069),(x,knee,.565,.087,.099))
            l("ink",(x,toe,.006,.117,.151),(x,toe,.064,.112,.142),(x,toe-.032,.149,.085,.099))
            if t<2:
                b(cloth,x,knee,.384,.081,.085,.128,1.14)
                b(trim,x,knee,.477,.097,.103,.026)
                if not t:
                    o("slate",x,knee+.076,.556,.093,.051,.124,8)
                    f.stud(x,knee+.13,.557,.024)
    l(coat,(0,.591,1.081,.349,.412),(0,.713,1.427,.316,.429),
      (0,.898,1.768,.233,.336),(0,1.084,2.126,.178,.239))
    l(hair,(0,.401,1.41,.139,.141),(0,.54,1.77,.111,.141),
      (0,.858,2.203,.091,.134),(0,1.023,2.247,.041,.112))
    l(coat,(0,1.597,1.58,.128,.141),(0,1.527,1.758,.16,.216),
      (0,1.272,1.984,.235,.332),(0,1.151,2.206,.197,.24),(0,1.113,2.252,.139,.141))
    if not detail:
        o(hair,0,1.584,1.646,.166,.191,.115)
    for s in (-1,1):
        l(coat,(s*.118,1.041,2.141,.073,.088),(s*.128,1.052,2.296,.075,.076),
          (s*.159,1.072,2.453,.009,.012),n=6)
        if not detail:
            o("ink",s*.207,1.349,2.021,.043,.056,.042,6)
            o("ink",s*.112,1.711,1.673,.032,.03,.027,6)
        if t<2 and not detail:
            o("snow",s*.24,1.371,2.035,.011,.012,.011,5)
        l("boot",(s*.166,1.513,1.754,.023,.051),(s*.238,1.219,1.956,.021,.068),
          (s*.154,1.024,2.232,.026,.062),n=5)
        f.stud(s*.233,1.213,1.956,.042)
    b("boot",0,1.505,1.739,.177,.251,.052)
    l(hair,(0,-1.35,.277,.048,.059),(.043,-1.35,.536,.128,.126),
      (0,-1.153,1.175,.115,.129),(0,-.895,1.449,.136,.139))
    b(cloth,0,-.052,1.137,.471,.689,.344,.918,n=12)
    b(trim,0,-.052,1.117,.48,.699,.044,n=12)
    b("boot",0,-.025,1.421,.401,.534,.161,.895)
    for s in (-1,1):
        o("boot",0,s*.382,1.535,.322,.114,.134,8)
        b("boot",s*.442,-.02,.897,.034,.068,.601)
        b(trim,s*.442,-.02,.882,.061,.142,.058)
    if t<2:
        for j in range(4):
            z=1.33+.138*j
            y=.67+.084*j
            w=.349-j*.034
            l("slate",(0,y,z,w,.461-j*.039),(0,y+.079,z+.136,w-.028,.401-j*.033))
            b(trim,0,y,z,w+.008,.471-j*.039,.027,n=f.sides)
        for s in (-1,1):
            for j in range(3):
                y=-.582-.136*j
                x=s*(.416-.024*j)
                l("blue",(x,y,1.016+.038*j,.033,.125),(x,y,1.343,.065,.129),
                  (x*.66,y,1.511,.063,.104))
                f.stud(x+s*.055,y,1.177,.026)
            for j in range(5):
                y=.472+j*.094
                z=1.567+j*.128
                l(hair,(s*.129,y-.178,z-.139,.014,.024),
                  (s*.099,y-.051,z+.077,.081,.132),(0,y+.077,z+.156,.041,.064),n=6)
    if not t:
        l("slate",(0,1.729,1.775,.052,.034),(0,1.574,2.011,.118,.059),(0,1.352,2.203,.202,.077))
        l("gold",(0,1.759,1.806,.017,.017),(0,1.614,2.024,.039,.038),(0,1.425,2.204,.037,.035))
        b("gold",0,1.113,2.215,.082,.089,.16)
        l("red",(0,1.113,2.348,.049,.05),(0,1.074,2.463,.072,.116))
        l("red",(0,.49,2.105,.018,.018),(0,.778,2.328,.104,.143),
          (0,.935,2.451,.107,.259),(0,.975,2.546,.031,.117))
        for s in (-1,1):
            for j in range(5):
                y=-.417+j*.199
                x=s*(.51-.025*abs(j-2))
                l("wine",(x,y,.824+.054*abs(j-2),.019,.012),(x,y,1.131,.051,.123),
                  (x*.95,y,1.436,.048,.115),n=6)
                f.stud(x+s*.048,y,1.064,.038)
            for j in range(4):
                f.stud(s*(.343-j*.035),.731+j*.083,1.401+j*.139,.024)
        for i in range(3):
            l(hair,((i-1)*.104,-1.463,.24+.133*i,.011,.018),
              ((i-1)*.099,-1.338,.71,.079,.103),(0,-1.053,1.383,.102,.137),n=7)
    if detail:
        detail.tack(f)
    return f.finish()


def main():
    OUT.mkdir(exist_ok=True,parents=True)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    people = [soldier(i) for i in range(4)]
    horses = [horse(i) for i in range(3)]
    counts = {}
    for obj in people+horses:
        obj.select_set(True)
        counts[obj.name] = sum(len(p.vertices)-2 for p in obj.data.polygons)
        bpy.ops.export_scene.gltf(filepath=str(OUT/(obj.name+".glb")),use_selection=True,export_animations=False)
        obj.select_set(False)
    (OUT/"triangles.json").write_text(json.dumps(counts,indent=2))
    template = Path(__file__).with_suffix(".html").read_text(encoding="utf-8-sig")
    (OUT/"index.html").write_text(template.replace("COUNTS",json.dumps(counts)), encoding="utf-8")
    studio(scene)
    scene.world.color=(.54,.56,.61)
    for obj in scene.objects:
        if obj.type=="LIGHT":
            obj.location.y *= -1
            obj.rotation_euler=(Vector((0,0,1))-obj.location).to_track_quat("-Z","Y").to_euler()
    cam=scene.camera
    scene.render.film_transparent=True
    scene.render.image_settings.color_mode="RGBA"
    scene.render.resolution_x=1800
    for group,name,width,angle in [(people,"people",6.55,.26),(horses,"horses",9.9,-1.03)]:
        for obj in people+horses:
            obj.hide_render=obj not in group
        for i,obj in enumerate(group):
            obj.location.x=width*((i+.5)/len(group)-.5)
            obj.rotation_euler.z=angle
        scene.render.resolution_y=700 if group==people else 550
        cam.data.ortho_scale=width
        z=1.06 if group==people else 1.25
        cam.location=(0,-10,z+1.65)
        cam.rotation_euler=(Vector((0,0,z))-cam.location).to_track_quat("-Z","Y").to_euler()
        scene.render.filepath=str(OUT/(name+".png"))
        bpy.ops.render.render(write_still=True)
    for obj in people+horses:
        obj.hide_render=False
        if obj in horses:
            obj.location.y=4
    cam.location=(0,-10,7.8)
    cam.rotation_euler=(Vector((0,2,1.15))-cam.location).to_track_quat("-Z","Y").to_euler()
    scene.render.resolution_y=1050
    scene.render.filepath="//lineup.png"
    bpy.context.preferences.filepaths.save_version=0
    bpy.ops.wm.save_as_mainfile(filepath=str(OUT/"tiers.blend"),compress=True,relative_remap=False)
    print(counts)


if __name__=="__main__":
    main()


