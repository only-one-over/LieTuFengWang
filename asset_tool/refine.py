"""Static hero and mount studies. Run from the project Python in a fresh process."""
import sys
from math import sin, cos, pi
from pathlib import Path
import bpy
from mathutils import Vector
from tiers import COLORS, soldier, horse, studio

OUT = Path(__file__).resolve().parent / "output" / "refined"
COLORS.update(brass="ba7839", plum="591f2b", brow="362631", tan="b76543",
              ivory="fff0c8", shadow="a29085", carbon="141724", garnet="cb3231")


def hand(f,s,x):
    f.loft("boot",(x,.084,.694,.061,.078),(x,.08,.76,.076,.087),
           (x-s*.009,.074,.818,.065,.073),n=10)
    for i in range(4):
        y=.024+i*.04
        z=.646+.009*abs(2-i)
        f.loft("skin",(x-s*.027,y,z,.016,.016),(x+s*.009,y,z+.016,.029,.021),
               (x+s*.032,y,.709,.033,.021),(x+s*.024,y,.737,.027,.02),n=7)
        f.oval("brass",x+s*.062,y,.73,.012,.017,.022,6)
    f.loft("skin",(x-s*.054,.115,.686,.025,.024),(x-s*.049,.157,.719,.036,.032),
           (x-s*.024,.128,.769,.032,.026),n=8)


def face(f):
    l,o=f.loft,f.oval
    l("skin",(0,.044,1.396,.126,.15),(0,.029,1.482,.186,.201),
      (0,.016,1.556,.213,.216),(0,.014,1.655,.212,.207),(0,0,1.744,.191,.2))
    l("ink",(0,.19,1.293,.037,.029),(0,.14,1.411,.186,.157),
      (0,.087,1.49,.206,.149),(0,.04,1.56,.2,.135))
    for s in (-1,1):
        o("tan",s*.087,.209,1.573,.073,.018,.031,8)
        o("ivory",s*.086,.222,1.578,.051,.012,.015,8)
        o("carbon",s*.087,.234,1.58,.023,.007,.019,8)
        o("snow",s*.081,.241,1.587,.005,.003,.005,5)
        l("ink",(s*.025,.232,1.595,.017,.01),(s*.08,.226,1.616,.061,.016),
          (s*.129,.198,1.642,.051,.017),(s*.158,.182,1.645,.017,.01),n=6)
        l("brow",(s*.167,.181,1.425,.008,.011),(s*.128,.224,1.485,.046,.029),
          (s*.055,.251,1.511,.063,.022),(s*.022,.252,1.525,.019,.015),n=7)
        for i in range(3):
            x=s*(.032+i*.052)
            l("brow" if i==1 else "ink",(x*.87,.255-i*.027,1.282+i*.049,.006,.008),
              (x,.257-i*.024,1.409,.053,.047),(x,.192-i*.022,1.46,.04,.049),n=7)
    o("plum",0,.234,1.478,.094,.019,.027,8)
    o("ivory",0,.251,1.484,.061,.01,.007,8)
    l("skin",(0,.249,1.514,.041,.029),(0,.248,1.539,.05,.043),
      (0,.227,1.602,.022,.019),n=7)


def armor(f):
    l,b,o=f.loft,f.band,f.oval
    for s in (-1,1):
        for j in range(3):
            b("brass",s*.223,.027,1.48+j*.053,.07,.17,.011,n=10)
        for j in range(4):
            a=s*(.34+j*.38)
            l("brass",(.278*sin(a),.278*cos(a),1.7,.012,.012),
              (.254*sin(a),.254*cos(a),1.777,.011,.011),
              (.142*sin(a),.142*cos(a),1.86,.009,.009),n=5)
            f.stud(.28*sin(a),.29*cos(a),1.683,.012)
        for j in range(4):
            x=s*(.362+j*.057)
            l("ivory",(x*1.12,.317-j*.036,1.121+j*.025,.004,.004),
              (x,.311-j*.034,1.306,.063,.06),(x*.77,.22-j*.013,1.412,.025,.04),n=7)
        for i in range(3):
            x=s*(.069+i*.043)
            l("gold",(x,.315,1.072+i*.021,.011,.01),(x,.319,1.124+i*.019,.033,.014),
              (x+s*.038,.303,1.175+i*.018,.009,.011),n=5)
        for i in range(3):
            x=s*(.071+i*.107)
            b("bronze",x,.264-i*.026,.889,.037,.018,.059,n=6)
        for i in range(3):
            x=s*(.06+i*.135)
            l("plum",(x*1.4,-.432+.023*i,.149,.071,.022),
              (x,-.321+.019*i,.883,.046,.021),(x*.79,-.236,1.331,.032,.014))
    for i in range(3):
        l("wine" if i==1 else "garnet",(-.677+.055*i,-.07,1.566+.009*i,.004,.006),
          (-.46+.038*i,.003,1.825+.048*i,.054,.039),
          (-.271+.04*i,.055,1.968+.029*i,.136,.044),(-.089,.034,2.037,.049,.03),n=7)
    o("garnet",0,.319,1.692,.027,.011,.036,8)
    for j in range(8):
        a=j*pi/4
        f.stud(.076*sin(a),.342,1.133+.074*cos(a),.011)


def leg(f,s,end):
    x=.218*s
    l,o=f.loft,f.oval
    if end>0:
        toe=.766-.103*s
        knee=.703-.049*s
        l("pearl",(x,knee,.53,.08,.084),(x,knee,.644,.101,.107),
          (x,.671,.817,.134,.15),(x,.646,1.016,.183,.232),
          (x,.713,1.227,.204,.265),(x,.613,1.449,.141,.178),
          (x,.517,1.519,.07,.11),n=12)
    else:
        toe=-.695-.154*s
        knee=-.85-.061*s
        l("pearl",(x,knee,.485,.073,.086),(x,knee,.576,.092,.133),
          (x,-.687,.764,.13,.21),(x,-.619,.933,.183,.268),
          (x,-.679,1.182,.198,.31),(x,-.698,1.391,.165,.261),
          (x,-.66,1.507,.115,.229),(x,-.611,1.537,.067,.133),n=12)
    ankle=toe-.071
    l("pearl",(x,toe-.026,.108,.078,.091),(x,ankle,.197,.085,.089),
      (x,ankle,.241,.077,.075),(x,knee,.46,.061,.066),(x,knee,.571,.083,.091),n=10)
    l("dusk",(x,toe,.009,.112,.147),(x,toe,.041,.115,.144),
      (x,toe-.026,.12,.088,.097),(x,toe-.038,.142,.081,.088),n=10)
    for z,h,c in [(.31,.139,"wine"),(.316,.022,"gold"),(.45,.018,"gold")]:
        l(c,(x,ankle+(knee-ankle)*(z-.24)/.22,z,.084,.088),
          (x,ankle+(knee-ankle)*(z+h-.24)/.22,z+h,.089,.093),n=10)
    o("blue",x,knee+.072,.555,.084,.054,.112,8)
    f.stud(x,knee+.128,.554,.021)


def tack(f):
    l,o,b=f.loft,f.oval,f.band
    l("shadow",(0,1.601,1.53,.104,.13),(0,1.608,1.578,.154,.171),
      (0,1.596,1.668,.177,.182),(0,1.563,1.743,.148,.152),n=12)
    b("boot",0,1.613,1.579,.159,.173,.015,n=12)
    for s in (-1,1):
        o("shadow",s*.199,1.34,2.023,.047,.084,.06,8)
        o("carbon",s*.222,1.357,2.017,.035,.062,.035,8)
        o("ivory",s*.251,1.374,2.029,.008,.013,.01,6)
        o("dusk",s*.116,1.717,1.664,.034,.037,.035,8)
        l("shade",(s*.122,1.115,2.239,.021,.013),(s*.134,1.126,2.305,.041,.014),
          (s*.157,1.096,2.414,.004,.006),n=6)
        l("gold",(s*.199,1.483,1.796,.016,.019),(s*.247,1.261,1.933,.019,.022),
          (s*.187,1.105,2.195,.017,.037),n=6)
        for i in range(5):
            x=s*(.51-.025*abs(i-2))
            y=-.417+i*.199
            l("brass",(x+s*.028,y,.851+.054*abs(i-2),.009,.008),
              (x+s*.055,y,1.014,.013,.064),(x+s*.056,y,1.268,.014,.069),n=6)
            o("garnet",x+s*.081,y,1.064,.019,.026,.027,6)
        for j in range(5):
            y=.46+j*.098
            z=1.56+j*.128
            l("ivory",(s*.183,y-.178,z-.121,.007,.01),
              (s*.136,y-.039,z+.088,.046,.101),(0,y+.082,z+.15,.014,.037),n=6)
        l("boot",(s*.469,-.02,.798,.018,.153),(s*.469,-.02,.835,.023,.168),
          (s*.467,-.02,1.048,.025,.039),n=6)

    o("garnet",0,1.553,2.099,.055,.032,.063,8)


def main():
    OUT.mkdir(parents=True,exist_ok=True)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene=bpy.context.scene
    detail=sys.modules[__name__]
    pairs=[]
    for factory in (soldier,horse):
        new=factory(0,detail)
        new.select_set(True)
        bpy.ops.export_scene.gltf(filepath=str(OUT/(new.name+".glb")),use_selection=True,export_animations=False)
        new.select_set(False)
        old=factory(0)
        old.name=new.name+"_original"
        pairs.append((old,new))
    studio(scene)
    scene.world.color=(.37,.408,.46)
    scene.cycles.samples=10
    for light in [a for a in scene.objects if a.type=="LIGHT"]:
        light.location.y*=-1
        light.rotation_euler=(Vector((0,0,1))-light.location).to_track_quat("-Z","Y").to_euler()
    cam=scene.camera

    def render(name,width,height,z,pixels):
        scene.render.resolution_x=pixels
        scene.render.resolution_y=round(pixels*height/width)
        cam.data.ortho_scale=width
        cam.location=(0,-10,z+1.19)
        cam.rotation_euler=(Vector((0,0,z))-cam.location).to_track_quat("-Z","Y").to_euler()
        scene.render.filepath=str(OUT/(name+".png"))
        bpy.ops.render.render(write_still=True)

    for i,(old,new) in enumerate(pairs):
        for group in pairs:
            for obj in group:
                obj.hide_render=obj not in pairs[i]
        width=3.52 if not i else 6.7
        for sign,obj in [(-1,old),(1,new)]:
            obj.location.x=sign*width/4
            obj.rotation_euler.z=.24 if not i else -1.04
        render(new.name+"_compare",width,2.34 if not i else 2.89,1.045 if not i else 1.24,1280)
    for old,new in pairs:
        old.hide_render=True
        old.hide_viewport=True
        new.hide_render=False
    rider,mount=pairs[0][1],pairs[1][1]
    rider.location.x=-1.43
    mount.location.x=.88
    render("duo",5.33,2.98,1.23,1600)
    scene.render.filepath="//duo.png"
    bpy.context.preferences.filepaths.save_version=0
    bpy.ops.wm.save_as_mainfile(filepath=str(OUT/"refined.blend"),compress=True,relative_remap=False)
    print({obj.name:sum(len(p.vertices)-2 for p in obj.data.polygons) for pair in pairs for obj in pair})


if __name__=="__main__":
    main()

