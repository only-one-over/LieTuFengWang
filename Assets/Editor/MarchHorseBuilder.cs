using System.Collections.Generic;
using System.Linq;
using System.IO;
using RiverMarch.Battle;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RiverMarch.Editor
{
    public static class MarchHorseBuilder
    {
        const string Input = "Assets/ThirdParty/Synty/Mounts/";
        const string Output = "Assets/ThirdParty/Synty/Generated/";
        const string Folder = Output+"Resources/RiverMarch/";

        static T Save<T>(T item, string file) where T : Object
        {
            string path = Output+"Mount_"+file;
            item.name = Path.GetFileNameWithoutExtension(path);
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (!asset)
            {
                AssetDatabase.CreateAsset(item,path);
                return item;
            }
            EditorUtility.CopySerialized(item,asset);
            Object.DestroyImmediate(item);
            EditorUtility.SetDirty(asset);
            return asset;
        }

        static Material Paint(string name, Color col, int texture = 0)
        {
            var mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            mat.SetColor("_BaseColor",col);
            mat.SetFloat("_Smoothness",.18f);
            mat.SetFloat("_Cull",0);
            if (texture > 0)
            {
                var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(Input+$"Horse_{texture:00}.png");
                if (!tex) throw new FileNotFoundException("Run stage_horse.py");
                mat.SetTexture("_BaseMap",tex);
            }
            return Save(mat,name+".mat");
        }

        public static GameObject Build()
        {
            Directory.CreateDirectory(Folder);
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            string path = Input+"SyntyHorse.FBX";
            var importer = AssetImporter.GetAtPath(path) as ModelImporter;
            if (!importer) throw new FileNotFoundException(path);
            if (!importer.isReadable || importer.optimizeGameObjects)
            {
                importer.isReadable = true;
                importer.optimizeGameObjects = false;
                importer.SaveAndReimport();
            }
            var source = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(path));
            var horse = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Architecture/WarHorse.prefab"));
            try
            {
                horse.name="MarchHorse";
                var kit=horse.AddComponent<MarchHorse>();
                var skin=kit.body=horse.GetComponentInChildren<SkinnedMeshRenderer>(true);
                var oldBones=skin.bones;
                var bind=oldBones.Select(t=>t.worldToLocalMatrix*skin.localToWorldMatrix).ToArray();
                var old=horse.GetComponentsInChildren<Transform>(true);
                var all=source.GetComponentsInChildren<Transform>(true);
                var head=all.First(t=>t.name.EndsWith("Head"));
                var pelvis=all.First(t=>t.name.EndsWith("Pelvis"));
                var forward=head.position-pelvis.position;
                forward.y=0;
                source.transform.rotation=Quaternion.FromToRotation(forward,Vector3.forward)*source.transform.rotation;
                var meshes=source.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                var main=meshes.OrderByDescending(m=>m.sharedMesh.vertexCount).First();
                var points=main.sharedMesh.vertices.Select(v=>main.transform.TransformPoint(v)).ToArray();
                float floor=points.Min(v=>v.y);
                var socket=old.First(t=>t.name=="saddleSocket");
                float seatZ=(head.position.z-pelvis.position.z)*.32f+pelvis.position.z;
                float back=points.Where(p=>Mathf.Abs(p.z-seatZ)<.15f*(head.position.z-pelvis.position.z)).Select(p=>p.y).DefaultIfEmpty(pelvis.position.y).Max();
                float size=Mathf.Clamp(socket.position.y,1.36f,1.78f)/Mathf.Max(.0001f,back-floor);
                Vector3 Fit(Vector3 p) => (p-new Vector3(pelvis.position.x,floor,seatZ))*size + Vector3.forward*socket.position.z;
                int Index(string name) => System.Array.FindIndex(oldBones,b=>b.name==name);
                int root=System.Math.Max(0,Index("root"));
                int Map(Transform bone)
                {
                    string n=bone.name;
                    if(n.Contains("Tail")) return Mathf.Max(0,Index("tail"));
                    if(n.Contains("Head") || n.Contains("Ear") || n.Contains("Jaw") || n.Contains("Neck"))
                        return Mathf.Max(0,Index("neck"));
                    bool upper=n.Contains("UpperArm") || n.Contains("Thigh");
                    bool lower=n.Contains("Forearm") || n.Contains("Hand") || n.Contains("Calf") || n.Contains("Foot") || n.Contains("HorseLink");
                    if(!upper && !lower) return root;
                    Vector3 target=Fit(bone.position);
                    string tag=upper?"upper":"lower";
                    return Enumerable.Range(0,oldBones.Length).Where(i=>oldBones[i].name.StartsWith(tag))
                        .OrderBy(i=>(oldBones[i].position-target).sqrMagnitude).DefaultIfEmpty(root).First();
                }

                var verts=new List<Vector3>();
                var normals=new List<Vector3>();
                var uvs=new List<Vector2>();
                var weights=new List<BoneWeight>();
                var triangles=new List<int>();
                void Append(Mesh mesh,Transform frame,Transform[] bones)
                {
                    int start=verts.Count;
                    var positions=mesh.vertices;
                    var ns=mesh.normals;
                    var uv=mesh.uv;
                    var bw=mesh.boneWeights;
                    var map=bones.Select(Map).ToArray();
                    for(int i=0;i<positions.Length;i++)
                    {
                        verts.Add(skin.transform.InverseTransformPoint(Fit(frame.TransformPoint(positions[i]))));
                        normals.Add(skin.transform.InverseTransformDirection(frame.TransformDirection(ns.Length>i?ns[i]:Vector3.up)));
                        uvs.Add(uv.Length>i?uv[i]:Vector2.zero);
                        var w=new BoneWeight { boneIndex0=root,weight0=1f };
                        if(map.Length>0 && bw.Length>i)
                        {
                            w=bw[i];
                            w.boneIndex0=map[w.boneIndex0]; w.boneIndex1=map[w.boneIndex1];
                            w.boneIndex2=map[w.boneIndex2]; w.boneIndex3=map[w.boneIndex3];
                        }
                        weights.Add(w);
                    }
                    triangles.AddRange(mesh.triangles.Select(i=>i+start));
                }
                foreach(var r in meshes) Append(r.sharedMesh,r.transform,r.bones);
                foreach(var f in source.GetComponentsInChildren<MeshFilter>(true))
                    if(f.sharedMesh) Append(f.sharedMesh,f.transform,System.Array.Empty<Transform>());
                var body=new Mesh();
                if (verts.Count>65535) body.indexFormat=UnityEngine.Rendering.IndexFormat.UInt32;
                body.SetVertices(verts); body.SetNormals(normals); body.SetUVs(0,uvs); body.SetTriangles(triangles,0);
                body.bindposes=bind; body.boneWeights=weights.ToArray();
                skin.sharedMesh=Save(body,"Horse.asset");
                var bounds=skin.sharedMesh.bounds; bounds.extents*=1.45f;
                skin.localBounds=bounds;
                kit.coats=new[]{1,2,5,3,6,4,8,7}.Select((id,i)=>Paint("Coat"+i,
                    i==7 ? new Color(1,.53f,.38f) : Color.white,id)).ToArray();
                skin.sharedMaterials=new[]{kit.coats[1]};
                var bard=new GameObject("Barding");
                bard.transform.SetParent(skin.transform,false);
                var gear=kit.barding=bard.AddComponent<SkinnedMeshRenderer>();
                gear.bones=oldBones; gear.rootBone=skin.rootBone;
                kit.hardware=new[]{
                    Paint("ClothLoop",new Color(.53f,.4f,.29f)), Paint("WoodLoop",new Color(.45f,.22f,.09f)),
                    Paint("IronLoop",new Color(.52f,.56f,.60f)),Paint("Rope",new Color(.59f,.46f,.3f)),
                    Paint("Leather",new Color(.22f,.1f,.05f)),Paint("Brass",new Color(.88f,.53f,.16f))};
                gear.sharedMaterials=new[]{Paint("HorseSaddle",new Color(.29f,.18f,.12f)),Paint("Steel",new Color(.24f,.28f,.32f)),Paint("Trim",new Color(.8f,.56f,.24f)),kit.hardware[0],kit.hardware[3]};
                var samples=points.Select(Fit).ToArray();
                kit.suits=Enumerable.Range(0,3).Select(i=>BuildBarding(i,samples,socket.position,skin.transform,bind,root,
                    Fit(head.position),Mathf.Max(0,Index("neck")))).ToArray();
                gear.localBounds=bounds;
                MarchHorse.Apply(horse,1,0);
                AssetDatabase.SaveAssets();
                return PrefabUtility.SaveAsPrefabAsset(horse,Folder+"MarchHorse.prefab");
            }
            finally {Object.DestroyImmediate(horse);Object.DestroyImmediate(source);}
        }

        static Mesh BuildBarding(int level,Vector3[] samples,Vector3 seat,Transform frame,Matrix4x4[] bind,int root,Vector3 head,int neck)
        {
            var vertices=new List<Vector3>();
            var tris=Enumerable.Range(0,5).Select(_=>new List<int>()).ToArray();
            var weights=new List<BoneWeight>();
            float top=Mathf.Clamp(seat.y,1.36f,1.78f);
            float width=samples.Where(p=>p.y>top*.55f && p.y<top).Max(p=>Mathf.Abs(p.x));
            void Quad(int mat,Vector3 a,Vector3 b,Vector3 c,Vector3 d)
            {
                int i=vertices.Count;
                foreach(var p in new[]{a,b,c,d})
                {
                    vertices.Add(frame.InverseTransformPoint(p));
                    float follow=mat==4 ? Mathf.InverseLerp(seat.z+.24f,head.z,p.z) : 0;
                    weights.Add(new BoneWeight{boneIndex0=root,weight0=1-follow,boneIndex1=neck,weight1=follow});
                }
                tris[mat].AddRange(new[]{i,i+1,i+2,i,i+2,i+3});
            }
            // Fit saddlecloth and overlapping bronze-edged lamellae around both flanks.
            foreach(int side in new[]{-1,1})
            {
                Vector3 P(float z,float drop,float extra=0)
                {
                    float x=width*Mathf.Lerp(.74f,1,Mathf.Clamp01(drop/.18f))+.025f+extra;
                    return new Vector3(side*x,top-drop,seat.z+z);
                }
                Quad(0,P(-.46f,.09f),P(.30f,.09f),P(.25f,.50f),P(-.39f,.56f));
                Vector3 loop=new Vector3(side*(width+.105f),top-.67f,seat.z+.13f);
                Vector3 along=Vector3.forward*.11f, up=Vector3.up*.14f;
                void Strap(int mat,Vector3 a,Vector3 b,float thickness)
                {
                    Vector3 edge=Vector3.Cross(Vector3.right,(b-a).normalized)*thickness;
                    Quad(mat,a-edge,a+edge,b+edge,b-edge);
                    edge=Vector3.right*thickness;
                    Quad(mat,a-edge,a+edge,b+edge,b-edge);
                }
                Strap(3,P(.1f,.08f,.09f),loop+up,.023f);
                Strap(3,loop+up,loop-along,.017f);
                Strap(3,loop+up,loop+along,.017f);
                Strap(3,loop-along,loop+along,.026f);
                Vector3 bit=head+new Vector3(side*.135f,-.13f,.13f);
                Strap(4,bit,head+new Vector3(side*.14f,.12f,-.025f),.018f);
                Strap(4,bit,new Vector3(side*.16f,top+.28f,seat.z+.24f),.012f);
                Quad(2,P(-.39f,.56f),P(.25f,.50f),P(.24f,.53f),P(-.38f,.59f));
                for(int row=0;row<level;row++)
                {
                    int count=level==1?5:9;
                    for(int j=0;j<count;j++)
                    {
                        float z=(j-count*.5f)*.18f;
                        float y=.19f+row*.19f+Mathf.Abs(z)*.11f;
                        float offset=.025f+.012f*row;
                        Vector3 V(float u,float v)=>P(z+u,y+v,offset+v*.12f);
                        Quad(1,V(0,0),V(.17f,0),V(.15f,.20f),V(.02f,.20f));
                        Quad(2,V(.02f,.20f),V(.15f,.20f),V(.14f,.22f),V(.03f,.22f));
                    }
                }
            }
            var mesh=new Mesh();
            mesh.SetVertices(vertices);
            mesh.subMeshCount=tris.Length;
            for(int i=0;i<tris.Length;i++) mesh.SetTriangles(tris[i],i);
            mesh.bindposes=bind;
            mesh.boneWeights=weights.ToArray();
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            return Save(mesh,"Barding"+level+".asset");
        }
    }
}
