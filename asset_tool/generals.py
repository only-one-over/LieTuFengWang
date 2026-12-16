"""Three static silhouette studies. Coordinates are x, forward, height, half-width, half-depth."""
from math import cos, sin, tau
from pathlib import Path
import bpy
from mathutils import Vector
from build import studio

OUT = Path(__file__).parent.resolve() / "output" / "generals"
COLORS = dict(ink="201c29", boot="473033", skin="db9162", gold="e5a64c", fur="ecd2ad",
              iron="464459", navy="29294e", red="ac3023", wine="701d24", jade="415d52",
              bronze="81563a", teal="147577", silk="38aba4", snow="fff0cf", shade="b9987c")


def material(name):
    m = bpy.data.materials.new(name)
    m.use_nodes = True
    m.diffuse_color = (*(pow(v / 255, 2.2) for v in bytes.fromhex(COLORS[name])), 1)
    m.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = m.diffuse_color
    return m


class Figure:
    def __init__(self, name, offset):
        self.name, self.offset = name, offset
        self.vertices, self.faces, self.colors = [], [], []

    def loft(self, color, *rows, n=8):
        start = len(self.vertices)
        for x, y, z, w, d in rows:
            for j in range(n):
                a = tau * (j + .5) / n
                self.vertices.append((x + w*cos(a), -y + d*sin(a), z))
        self.faces.append(tuple(reversed(range(start, start+n))))
        for i in range(len(rows)-1):
            for j in range(n):
                a = start + i*n + j
                b = start + i*n + (j+1)%n
                self.faces.append((a,b,b+n,a+n))
        self.faces.append(tuple(range(len(self.vertices)-n, len(self.vertices))))
        self.colors.extend([color] * (2 + n*(len(rows)-1)))

    def band(self, c, x, y, z, w, d, h, taper=1, n=8):
        self.loft(c,(x,y,z,w,d),(x,y,z+h,w*taper,d*taper),n=n)

    def finish(self):
        mesh = bpy.data.meshes.new(self.name)
        mesh.from_pydata(self.vertices, [], self.faces)
        names = list(dict.fromkeys(self.colors))
        for name in names:
            mesh.materials.append(bpy.data.materials.get(name) or material(name))
        for poly, name in zip(mesh.polygons, self.colors):
            poly.material_index = names.index(name)
        mesh.update()
        obj = bpy.data.objects.new(self.name,mesh)
        bpy.context.collection.objects.link(obj)
        obj.location.x = self.offset
        return obj


def body(f, cloth, plate, width):
    b, l = f.band, f.loft
    for s in (-1,1):
        x = s * width * .54
        l("ink",(x,0,.26,.10,.10),(x*.75,0,.83,width*.53,.17))
        b("boot",x,.055,.01,.123,.183,.12,.9)
        b("boot",x,0,.10,.095,.105,.31,1.15)
        b("gold",x,0,.385,.114,.126,.036)
        b(plate,x,.10,.15,.061,.028,.2,1.4,6)
        x = s*width*1.45
        l(cloth,(x,.03,.95,.093,.115),(x*.78,0,1.34,width*.53,.177))
        l("boot",(x*1.13,.06,.78,.065,.08),(x,.03,1.04,.101,.116))
        b("gold",x*1.11,.05,.8,.081,.096,.042)
        b("skin",x*1.15,.06,.655,.071,.085,.13,1.16)
        for i in range(3):
            z = 1.17+i*.068
            r = width*(.65-i*.075)
            b("gold" if not i else "boot",x*.82,0,z,r,.21,.026)
            b(plate,x*.82,0,z+.025,r,.207,.076,.85)
    b(cloth,0,0,.49,width*1.35,.27,.43,.72)
    for i in range(3):
        b(plate,0,.035,.60+i*.092,width*(1.25-i*.09),.25-i*.008,.085,.94)
    b("gold",0,.035,.58,width*1.27,.252,.026)
    b(plate,0,0,.89,width,.224,.41,1.32)
    b(cloth,0,0,1.30,width*1.32,.30,.14,.56)
    b("boot",0,0,.88,width*1.09,.255,.108)
    b("gold",0,.25,.879,.125,.046,.107,.87,6)
    b(plate,0,.292,.907,.046,.018,.052)
    for z in (1.06,1.18):
        b("gold",0,.012,z,width*(1+(z-.89)*.79),.231+(z-.89)*.18,.025)


def head(f, size):
    b, l = f.band, f.loft
    l("skin",(0,.04,1.41,size*.63,.154),(0,.02,1.52,size,.213),(0,0,1.72,size,.214))
    b("ink",0,-.063,1.49,size*1.12,.21,.27,.91)
    b("ink",0,0,1.698,size*1.1,.244,.095,.71)
    for s in (-1,1):
        b("ink",s*.084,.212,1.563,.025,.014,.046)
        l("ink",(s*.057,.22,1.62,.036,.016),(s*.11,.195,1.65,.067,.015),n=4)
        b("skin",s*size,.023,1.52,.031,.041,.084)
    b("skin",0,.225,1.532,.035,.041,.058,.49,5)
    b("wine",0,.205,1.489,.049,.012,.012)


def han():
    f = Figure("Han Shuo",-1.58)
    b,l = f.band,f.loft
    body(f,"navy","iron",.365)
    head(f,.223)
    b("iron",0,0,1.68,.278,.272,.186,.49)
    b("gold",0,0,1.668,.28,.279,.041)
    b("gold",0,.26,1.63,.066,.029,.113,.4,5)
    b("gold",0,0,1.84,.091,.089,.098)
    for i in range(2):
        l("wine" if i else "red",(-.76+i*.14,0,1.64-i*.07,.012,.012),
          (-.57+i*.12,0,1.83-i*.06,.14,.085),(-.26,0,1.99-i*.095,.278,.139),
          (-.143,0,2.075-i*.084,.155,.074),n=7)
    l("ink",(0,.205,1.292,.033,.054),(0,.14,1.45,.224,.155),(0,.14,1.51,.207,.099))
    b("snow",0,.244,1.476,.09,.028,.033)
    b("fur",0,0,1.225,.696,.388,.197,.52,10)
    for s in (-1,1):
        b("iron",s*.22,.021,1.485,.064,.173,.199,.85)
        for j in range(7):
            a = j*tau/7
            x,y = s*(.41+.29*cos(a)),.31*sin(a)
            l("fur" if j%3 else "shade",(x*1.15,y*1.2,1.11+.06*(j%3),.008,.01),
              (x*.87,y,1.31,.161,.134),(x*.66,y*.7,1.44,.052,.066),n=5)
    return f.finish()


def shen():
    f = Figure("Shen Heng",0)
    b,l = f.band,f.loft
    body(f,"wine","jade",.315)
    head(f,.205)
    l("wine",(0,-.29,.09,.74,.252),(0,-.22,.75,.536,.164),(0,-.133,1.357,.424,.152))
    for s in (-1,1):
        l("red",(s*.65,-.177,.108,.098,.109),(s*.38,-.041,1.345,.092,.164))
        b("bronze",s*.378,0,1.234,.218,.235,.122,.65)
        b("gold",s*.378,0,1.217,.224,.237,.027)
        for i in range(3):
            b("bronze",s*(.24-.016*i),.212,.611+i*.094,.114,.055,.084)
    b("red",0,0,1.32,.425,.302,.091,.64)
    b("gold",0,0,1.769,.103,.105,.135,1.17,4)
    b("gold",0,0,1.812,.184,.021,.03)
    l("ink",(0,.334,1.042,.008,.012),(0,.253,1.355,.123,.083),(0,.173,1.485,.169,.084))
    for s in (-1,1):
        l("ink",(s*.121,.217,1.443,.022,.025),(s*.05,.236,1.52,.069,.032))
    return f.finish()


def lu():
    f = Figure("Lu Qingheng",1.45)
    b,l = f.band,f.loft
    body(f,"teal","bronze",.236)
    head(f,.188)
    b("teal",0,0,1.335,.278,.296,.09,.77)
    b("gold",0,0,.883,.282,.284,.078)
    for s in (-1,1):
        l("teal",(s*.441,-.07,.29,.024,.027),(s*.294,0,.521,.151,.228),(s*.16,0,.88,.119,.207))
        l("gold",(s*.127,.289,.39+s*.071,.058,.021),(0,.28,.93,.052,.031))
    l("boot",(-.195,-.226,.851,.105,.102),(-.44,-.213,1.431,.114,.097))
    for i in range(3):
        b("snow",-.51+i*.062,-.219,1.405,.028,.028,.152+i*.026,1.2,5)
    b("gold",0,-.077,1.764,.082,.085,.093)
    l("ink",(.65,-.282,1.315,.009,.009),(.547,-.245,1.582,.119,.095),
      (.31,-.195,1.756,.18,.119),(.151,-.121,1.905,.186,.123),(.141,-.111,1.978,.063,.068))
    for i in range(2):
        l("silk",(.74-.11*i,-.303,1.19-i*.104,.011,.01),(.45-i*.09,-.29,1.38,.071,.024),
          (.08,-.141,1.814,.045,.032),n=4)
    return f.finish()


def main():
    OUT.mkdir(exist_ok=True, parents=True)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    scene = bpy.context.scene
    figures = [han(),shen(),lu()]
    for obj in figures:
        obj.select_set(True)
        location = obj.location.copy()
        obj.location.x = 0
        bpy.ops.export_scene.gltf(filepath=str(OUT / (obj.name.replace(" ","")+".glb")),
                                  use_selection=True, export_animations=False)
        obj.location = location
        obj.select_set(False)
    studio(scene)
    scene.render.film_transparent = True
    scene.render.image_settings.color_mode = "RGBA"
    scene.render.resolution_x, scene.render.resolution_y = 1440, 760
    scene.camera.data.ortho_scale = 5.05
    for name,y,turn in [("back",7,-.47),("front",-7,.19)]:
        for obj in figures:
            obj.rotation_euler.z = turn
        scene.camera.location = (0,y,2.06)
        scene.camera.rotation_euler = (Vector((0,0,1.03))-scene.camera.location).to_track_quat("-Z","Y").to_euler()
        scene.render.filepath = str(OUT / (name+".png"))
        bpy.ops.render.render(write_still=True)
    bpy.context.preferences.filepaths.save_version = 0
    scene.render.filepath = "//front.png"
    bpy.ops.wm.save_as_mainfile(filepath=str(OUT/"lineup.blend"),compress=True,relative_remap=False)


if __name__ == "__main__":
    main()
