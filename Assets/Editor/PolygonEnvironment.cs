using System.Collections.Generic;
using System.Linq;
using RiverMarch.Battle;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Bank = RiverMarch.Editor.RiverMarchCampaignSetup.ArchitectureBank;

namespace RiverMarch.Editor
{
    public static partial class BattleArtBuilder
    {
        [MenuItem("RiverMarch/Battle art/Refresh campaign environment")]
        public static void RefreshEnvironment()
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var art = BattleArt.Load();
            if (!art) throw new System.InvalidOperationException("Generate BattleArt first.");
            RiverMarchCampaignSetup.RefreshEnvironment(art);
        }

        static GameObject Exterior(string name, Mesh mesh, params Material[] materials)
        {
            var go = new GameObject(name);
            try
            {
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                go.AddComponent<MeshRenderer>().sharedMaterials = materials;
                return PrefabUtility.SaveAsPrefabAsset(go, Output+"Env_"+name+".prefab");
            }
            finally { Object.DestroyImmediate(go); }
        }

        internal static Material FieldGround()
        {
            var mat=Available ? AssetDatabase.LoadAssetAtPath<Material>(Output+"Ground.mat") : null;
            return mat ? mat : AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/Env_BattlefieldTerrain.mat");
        }

        internal static GameObject Scenery(string name)
        {
            if (Available)
            {
                var local=AssetDatabase.LoadAssetAtPath<GameObject>(Output+"Env_"+name+".prefab");
                if (local) return local;
            }
            return AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Art/Environment/Props/"+name+".fbx");
        }

        internal static void StyleEnvironment(Bank bank, BattleArt art)
        {
            if (!System.IO.File.Exists(Input+"SM_Bld_Castle_Wall_01.fbx")) return;
            foreach (var p in art.props)
                Exterior(p.original,p.mesh,p.foliage ? new[]{p.material,p.foliage} : new[]{p.material});
            var atlas=Paint("PolygonFantasyKingdom_Texture_01_A");
            Mesh Part(string id) => MakeProp(null,"SM_"+id,atlas,1).mesh;
            var stone=Part("Bld_Castle_Wall_01");
            var crown=Part("Bld_Castle_Battlements_01");
            var tower=Part("Bld_Preset_Tower_01_Optimized");
            var pieces=new List<CombineInstance>();
            // Fit the widest horizontal axis along each wall. All staged pivots are at ground level.
            void Add(Mesh mesh,float x,float y,float z,float w,float h,float d)
            {
                var s=mesh.bounds.size;
                bool turn=s.z>s.x;
                var scale=turn ? new Vector3(d/s.x,h/s.y,w/s.z) : new Vector3(w/s.x,h/s.y,d/s.z);
                pieces.Add(new CombineInstance {mesh=mesh,transform=Matrix4x4.TRS(
                    new Vector3(x,y,z),Quaternion.Euler(0,turn?90:0,0),scale)});
            }
            GameObject Finish(string name,Material mat)
            {
                var mesh=new Mesh();
                if (pieces.Sum(p=>p.mesh.vertexCount)>65535) mesh.indexFormat=UnityEngine.Rendering.IndexFormat.UInt32;
                mesh.CombineMeshes(pieces.ToArray());
                pieces.Clear();
                return Exterior(name,Save(mesh,Output+"Env_"+name+".asset"),mat);
            }
            void Prop(string name,string id,float width)
            {
                var mesh=Part(id);
                var s=mesh.bounds.size;
                float k=width/Mathf.Max(s.x,s.z);
                pieces.Add(new CombineInstance {mesh=mesh,transform=Matrix4x4.Scale(Vector3.one*k)});
                Finish(name,atlas);
            }
            Prop("FireBrazier","Prop_Camp_Brazier_01",.9f);
            Prop("WeaponRack","Prop_Camp_Weapon_Rack_01",2.2f);
            Prop("GrainSack","Prop_Sack_Stack_01",1.55f);
            bank.CityBeacon=Building("SM_Bld_Wooden_Tower_01",2.8f);
            Add(stone,0,0,0,6.01f,5.4f,3.4f);
            Add(crown,0,5.35f,0,6,1.1f,3.5f);
            bank.Rampart=Finish("Rampart",atlas);
            float half=SiegeController.PassageHalfWidth;
            float flank=10.8f-half;
            foreach (int side in new[]{-1,1})
                Add(tower,side*(half+flank/2),0,0,flank,11,4.4f);
            Add(stone,0,6.6f,0,half*2+.5f,2.1f,3.4f);
            Add(crown,0,8.65f,0,half*2+.5f,1.1f,3.5f);
            bank.Gatehouse=Finish("TwinGate",atlas);
            Add(tower,0,0,0,7,12,7);
            foreach (int side in new[]{-1,1})
                Add(tower,side*4.35f,0,-1,3.5f,6.8f,3.5f);
            bank.CityFort=Finish("Keep",atlas);

            Material Matte(string id,Color color)
            {
                var mat=new Material(Shader.Find("Universal Render Pipeline/Lit"));
                mat.SetColor("_BaseColor",color);
                mat.SetFloat("_Smoothness",.09f);
                return Save(mat,Output+"Env_"+id+".mat");
            }
            // One rigid mesh, lifted by SiegeController independently of the towers.
            var box=GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                var cube=box.GetComponent<MeshFilter>().sharedMesh;
                void Bar(float x,float y,float w,float h,float d) =>
                    pieces.Add(new CombineInstance {mesh=cube,transform=Matrix4x4.TRS(
                        new Vector3(x,y,0),Quaternion.identity,new Vector3(w,h,d))});
                for (int i=-10;i<=10;i++) Bar(i*half/10,3.35f,.19f,6.7f,.24f);
                foreach (float y in new[]{.65f,3.35f,6.15f}) Bar(0,y,2*half+.2f,.28f,.36f);
                bank.Portcullis=Finish("IronGate",Matte("Iron",new Color(.19f,.21f,.24f)));
            }
            finally { Object.DestroyImmediate(box); }
            bank.CityStone=Matte("Stone",new Color(.48f,.49f,.49f));
            bank.WorldRoad=Matte("Ochre",new Color(.79f,.64f,.42f));
            bank.WorldRelief=Save(new Material(bank.WorldRelief),Output+"Env_Relief.mat");
            bank.WorldRelief.SetFloat("_BumpScale", .34f);
            if (bank.WorldRelief.HasProperty("_TextureMix")) bank.WorldRelief.SetFloat("_TextureMix", .24f);
            bank.WorldSea=Save(new Material(bank.WorldSea),Output+"Env_Sea.mat");
            bank.WorldSea.SetFloat("_BumpStrength", .36f);
            bank.WorldSea.SetColor("_ShallowColor",new Color(.34f,.86f,.84f));
            bank.WorldSea.SetColor("_DeepColor",new Color(.16f,.48f,.80f));
            EditorUtility.SetDirty(bank.WorldRelief);
            EditorUtility.SetDirty(bank.WorldSea);
        }
    }
}
