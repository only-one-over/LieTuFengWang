using System.Linq;
using RiverMarch.Battle;
using UnityEngine;
using UnityEditor;

namespace RiverMarch.Editor
{
    public static partial class BattleArtBuilder
    {
        // Fit rigid gear in the old weapon's bind frame. Preserve the skeleton and BAT indices.
        static void FitWeapon(GameObject actor, string slot, BattleArt.Prop prop, float length, string id)
        {
            var renderer = actor.GetComponentsInChildren<SkinnedMeshRenderer>(true).Single(x=>x.name==slot);
            var original = renderer.sharedMesh;
            var mesh = Object.Instantiate(prop.mesh);
            Vector3 size = mesh.bounds.size;
            bool bow = slot=="Weapon_Bow", shield = slot=="Weapon_Shield";
            Vector3 axis = size.y >= size.x && size.y >= size.z ? Vector3.up :
                size.x >= size.z ? Vector3.right : Vector3.forward;
            var points = original.vertices;
            Vector3 Farthest(Vector3 p) => points.OrderByDescending(v=>(p-v).sqrMagnitude).First();
            var a=Farthest(original.bounds.center);
            var b=Farthest(a);
            var world=actor.transform.worldToLocalMatrix * renderer.localToWorldMatrix;
            Vector3 direction = world.MultiplyVector(a-b).normalized;
            if (direction.y<0) direction=-direction;
            if (bow) direction=Vector3.forward;
            var facing = shield ? Quaternion.identity : Quaternion.FromToRotation(axis,direction);
            var bone=original.boneWeights.GroupBy(w=>w.boneIndex0).OrderByDescending(g=>g.Count()).First().Key;
            Vector3 center=world.MultiplyPoint3x4(original.bounds.center);
            if (bow) center=world.MultiplyPoint3x4(original.bindposes[bone].inverse.MultiplyPoint3x4(Vector3.zero))+Vector3.forward*.24f;
            float scale=length/Mathf.Max(size.x,Mathf.Max(size.y,size.z));
            var map=world.inverse * Matrix4x4.TRS(center,facing,Vector3.one*scale) * Matrix4x4.Translate(-mesh.bounds.center);
            mesh.vertices=mesh.vertices.Select(map.MultiplyPoint3x4).ToArray();
            mesh.normals=mesh.normals.Select(v=>map.MultiplyVector(v).normalized).ToArray();
            mesh.bindposes=original.bindposes;
            mesh.boneWeights=Enumerable.Repeat(new BoneWeight{boneIndex0=bone,weight0=1f},mesh.vertexCount).ToArray();
            mesh.RecalculateBounds();
            renderer.sharedMesh=Save(mesh,Output+id+".asset");
            renderer.sharedMaterials=new[]{prop.material};
            renderer.localBounds=renderer.sharedMesh.bounds;
        }

        [MenuItem("RiverMarch/Battle art/Build arsenal and horses")]
        public static void BuildArsenal()
        {
            var art=AssetDatabase.LoadAssetAtPath<BattleArt>(Catalog);
            if (!art) throw new System.InvalidOperationException("Generate BattleArt first");
            var bank=ScriptableObject.CreateInstance<Arsenal>();
            bank.horse=MarchHorseBuilder.Build();
            var kingdom=AssetDatabase.LoadAssetAtPath<Material>(Output+"PolygonFantasyKingdom_Texture_01_A.mat");
            var knight=AssetDatabase.LoadAssetAtPath<Material>(Output+"Texture_01.mat");
            if (!kingdom) kingdom=Paint("PolygonFantasyKingdom_Texture_01_A");
            if (!knight) knight=Paint("Texture_01");
            bank.kingdom=AssetDatabase.LoadAssetAtPath<Texture2D>(Input+"PolygonFantasyKingdom_Texture_01_A.png");
            bank.knights=AssetDatabase.LoadAssetAtPath<Texture2D>(Input+"Texture_01.png");
            var cross=MakeProp(null,"SM_Prop_Crossbow_01",kingdom,1);
            var axe=MakeProp(null,"SM_Wep_Axe_01",kingdom,1);
            var shield=MakeProp(null,"SM_Wep_Shield_01",kingdom,1);
            var halberd=MakeProp(null,"SM_Wep_Halberd_01",knight,1);
            var machine=Building("SM_Wep_Ballista_Mobile_01",2.25f);
            var ram=Building("SM_Wep_Rammer_01",3.2f);
            var ladder=Building("SM_Prop_Ladder_01",1.15f);
            var catapult=Building("SM_Wep_Catapult_01",2.8f);
            bank.troops=new GameObject[34];
            bank.far=new Mesh[14];
            int[] kits={0,1,2,3,4,5,6,7,0,3,4,5,6,1,0,0,7};
            for (int variant=2;variant<kits.Length;variant++)
            {
                int kit=kits[variant];
                string[] slots=kit switch {
                    3=>new[]{"Weapon_Bow","Gear_Quiver"},
                    4 or 1=>new[]{"Weapon_Spear"},
                    0 or 5=>new[]{"Weapon_Huanshoudao","Weapon_Shield"},
                    _=>new[]{"Weapon_Bow","Gear_Quiver"}
                };
                for(int side=0;side<2;side++)
                {
                    var special=side==0 ? art.specialistAllies : art.specialistEnemies;
                    var basic=side==0 ? art.ally : art.enemy;
                    var src=kit switch {
                        2 or 3 or 6 or 7=>art.archer,
                        4 or 1=>special[variant==10 ? 1 : 0],
                        _=>variant==8 || variant==11 ? special[0] : basic
                    };
                    string id="Kit"+variant+"_"+side;
                    var go=Object.Instantiate(src);
                    try
                    {
                        go.name=id;
                        if (kit is 2 or 3 or 6 or 7)
                        {
                            var body=variant>=9 ? special[2] : basic;
                            var parts=body.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                            foreach(var r in go.GetComponentsInChildren<SkinnedMeshRenderer>(true).Where(x=>x.name.Contains("LOD")))
                            {
                                var donor=parts.Single(x=>x.name.EndsWith("LOD"+r.name[^1]));
                                if (r.bones.Select(x=>x.name).SequenceEqual(donor.bones.Select(x=>x.name)))
                                    r.sharedMesh=donor.sharedMesh;
                                r.sharedMaterials=donor.sharedMaterials;
                            }
                        }
                        if (kit==3) FitWeapon(go,"Weapon_Bow",cross,variant==9 ? 1.18f : .93f,id+"Cross");
                        if (kit==4) FitWeapon(go,"Weapon_Spear",halberd,2.55f,id+"Halberd");
                        if (kit==5) FitWeapon(go,"Weapon_Huanshoudao",axe,1.04f,id+"Axe");
                        if (variant==8) FitWeapon(go,"Weapon_Shield",shield,1.04f,id+"Shield");
                        if (kit==7)
                        {
                            var rig=Object.Instantiate(variant==16 ? catapult : machine,go.transform,false);
                            rig.transform.localPosition=Vector3.forward*1.15f;
                            go.GetComponentsInChildren<SkinnedMeshRenderer>(true).Single(r=>r.name=="Weapon_Bow").enabled=false;
                        }
                        if (variant==14 || variant==15)
                        {
                            var rig=Object.Instantiate(variant==14 ? ram : ladder,go.transform,false);
                            if (variant==14) rig.transform.localPosition=Vector3.forward*1.48f;
                            else
                            {
                                var bounds=rig.GetComponentInChildren<Renderer>().bounds;
                                rig.transform.localScale=Vector3.one*(3.8f/Mathf.Max(.1f,bounds.size.magnitude));
                                rig.transform.localPosition=new Vector3(.58f,.12f,-.68f);
                                rig.transform.localRotation=Quaternion.Euler(24f,0,0);
                            }
                        }
                        bank.troops[2*variant+side]=PrefabUtility.SaveAsPrefabAsset(go,Output+id+".prefab");
                        if(side==0 && kit!=7 && variant<bank.far.Length)
                            bank.far[variant]=Save(BattleMeshLevels.BakeCrowd(go,slots),Output+id+"BAT.asset");
                    }
                    finally { Object.DestroyImmediate(go); }
                }
            }
            Save(bank,Output+"Resources/RiverMarch/Arsenal.asset");
            AssetDatabase.SaveAssets();
        }
    }
}
