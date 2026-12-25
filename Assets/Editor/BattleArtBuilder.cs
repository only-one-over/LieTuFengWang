using System;
using System.IO;
using System.Linq;
using RiverMarch.Battle;
using RiverMarch.Campaign;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RiverMarch.Editor
{
    public static partial class BattleArtBuilder
    {
        const string Input = "Assets/ThirdParty/Synty/Battle/";
        const string Output = "Assets/ThirdParty/Synty/Generated/";
        const string Catalog = Output+"Resources/RiverMarch/BattleArt.asset";
        const string Pack = "Characters_POLYGON_Knights";
        public static bool Available => File.Exists(Input+Pack+".fbx");

        static T Save<T>(T item, string path) where T : Object
        {
            item.name = Path.GetFileNameWithoutExtension(path);
            var existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (!existing)
            {
                AssetDatabase.CreateAsset(item, path);
                return item;
            }
            EditorUtility.CopySerialized(item, existing);
            Object.DestroyImmediate(item);
            EditorUtility.SetDirty(existing);
            return existing;
        }

        static Material Paint(string texture, bool cutout = false, bool isCharacter = false, float groundAO = 0.24f, float rimStrength = 0.20f, string detailNormalPath = null, float detailScale = 2.4f, float detailStrength = 0f)
        {
            if (cutout)
            {
                var importer = (TextureImporter)AssetImporter.GetAtPath(Input+texture+".png");
                importer.mipmapEnabled = true;
                importer.mipMapsPreserveCoverage = true;
                importer.alphaTestReferenceValue = .45f;
                importer.filterMode = FilterMode.Trilinear;
                importer.anisoLevel = 2;
                importer.SaveAndReimport();
            }
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(Input+texture+".png");
            if (!tex) throw new FileNotFoundException(texture);
            Shader stylized = Shader.Find("RiverMarch/URP_StylizedLit");
            var mat = new Material(stylized ? stylized : Shader.Find("Universal Render Pipeline/Lit"));
            mat.SetTexture("_BaseMap", tex);
            mat.SetFloat("_Smoothness", isCharacter ? .24f : (cutout ? .16f : .20f));
            mat.SetFloat("_Cull", 0);
            if (stylized)
            {
                mat.SetFloat("_ArmorMetalBoost", isCharacter ? 1.0f : 0.0f);
                mat.SetFloat("_RimStrength", isCharacter ? 0.34f : rimStrength);
                mat.SetFloat("_RimPower", isCharacter ? 3.2f : 3.8f);
                mat.SetColor("_RimColor", new Color(1.0f, 0.96f, 0.86f, 1f));
                mat.SetColor("_ShadowTint", new Color(0.64f, 0.78f, 0.98f, 1f));
                mat.SetFloat("_GroundAO", isCharacter ? 0.0f : groundAO);
                mat.SetFloat("_GroundAOHeight", 0.80f);
                if (!string.IsNullOrEmpty(detailNormalPath) && detailStrength > 0.001f)
                {
                    var dNorm = AssetDatabase.LoadAssetAtPath<Texture2D>(detailNormalPath);
                    if (dNorm != null)
                    {
                        mat.SetTexture("_DetailNormalMap", dNorm);
                        mat.SetFloat("_DetailScale", detailScale);
                        mat.SetFloat("_DetailStrength", detailStrength);
                    }
                }
            }
            if (cutout)
            {
                mat.SetFloat("_AlphaClip",1);
                mat.SetFloat("_Cutoff",.45f);
                mat.EnableKeyword("_ALPHATEST_ON");
                mat.SetOverrideTag("RenderType","TransparentCutout");
                mat.renderQueue = 2450;
            }
            return Save(mat,Output+texture+".mat");
        }

        static BattleArt.Prop MakeProp(string original, string model, Material paint, float scale, Material leaves=null)
        {
            string fbxPath = model.StartsWith("Assets/") ? model : Input+model+".fbx";
            string assetName = Path.GetFileNameWithoutExtension(fbxPath);
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            if (!src) throw new FileNotFoundException(fbxPath);
            var parts = src.GetComponentsInChildren<MeshFilter>().SelectMany(f =>
                Enumerable.Range(0,f.sharedMesh.subMeshCount).Select(i=>new CombineInstance {
                    mesh=f.sharedMesh, subMeshIndex=i, transform=f.transform.localToWorldMatrix
                })).ToArray();
            var mesh = new Mesh();
            mesh.CombineMeshes(parts, !leaves, true);
            var bounds = mesh.bounds;
            Vector3 basePoint = new Vector3(bounds.center.x,bounds.min.y,bounds.center.z);
            mesh.vertices = mesh.vertices.Select(v=>(v-basePoint)*scale).ToArray();
            mesh.RecalculateBounds();
            Debug.Log($"[BattleArt] {assetName} bounds {mesh.bounds.size}");
            return new BattleArt.Prop {original=original, material=paint, foliage=leaves, mesh=Save(mesh,Output+assetName+".asset")};
        }

        static GameObject Dress(GameObject source, string actor, string costume, Material paint, bool infantry, string variant=null)
        {
            string name = variant ?? actor;
            string category = infantry ? "Soldiers" : "Generals";
            var original = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Prefabs/{category}/{actor}.prefab");
            var go = Object.Instantiate(original);
            try
            {
                go.name = name;
                if (!infantry) return General(source,go,name,costume,paint);
                var skin = source.GetComponentsInChildren<SkinnedMeshRenderer>(true).Single(s=>s.name==costume);
                var parts = go.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                var body = parts.Single(s=>infantry ? s.name.EndsWith("LOD0") : s.name=="Body_"+actor);
                var fitted = BattleSkinFit.Fit(skin,body,infantry);
                body.sharedMesh = Save(fitted, Output+name+".asset");
                body.sharedMaterials = new[]{paint};
                {
                    var group = go.GetComponentInChildren<LODGroup>(true);
                    var lods = group.GetLODs();
                    for (int i=0; i<lods.Length; i++)
                    {
                        lods[i].renderers = lods[i].renderers.Where(r=>!r.name.StartsWith("Helmet_")).ToArray();
                        if (i==0) continue;
                        var lower = parts.Single(r=>r.name.EndsWith("LOD"+i));
                        lower.sharedMesh = Save(BattleMeshLevels.Reduce(body.sharedMesh,i),Output+name+"_LOD"+i+".asset");
                        lower.sharedMaterials = new[]{paint};
                        lower.quality = SkinQuality.Bone2;
                    }
                    foreach (var helmet in parts.Where(r=>r.name.StartsWith("Helmet_")))
                        Object.DestroyImmediate(helmet.gameObject);
                    lods[0].screenRelativeTransitionHeight = .165f;
                    group.SetLODs(lods);
                }
                Debug.Log($"[BattleArt] {name}: {costume}, {body.sharedMesh.vertexCount} vertices");
                return PrefabUtility.SaveAsPrefabAsset(go,Output+name+".prefab");
            }
            finally { Object.DestroyImmediate(go); }
        }

        static void Specialists(GameObject source, BattleArt art, Material blue, Material red)
        {
            GameObject[] Team(string prefix, Material paint) => new[]{
                Dress(source,"AllySoldier","Character_Knight_03",paint,true,prefix+"Pikeman"),
                Dress(source,"AllySoldier","Character_Knight_01",paint,true,prefix+"Lancer"),
                Dress(source,"EnemyArcher","Character_Knight_02",paint,true,prefix+"Longbow")
            };
            art.specialistAllies = Team("Ally",blue);
            art.specialistEnemies = Team("Enemy",red);
        }

        [MenuItem("RiverMarch/Battle art/Refresh expedition")]
        public static void Expedition()
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var art=AssetDatabase.LoadAssetAtPath<BattleArt>(Catalog);
            var source=Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(Input+Pack+".fbx"));
            try
            {
                Specialists(source,art,Paint("Characters_Texture_Blue", isCharacter: true),Paint("Characters_Texture_Orange", isCharacter: true));
                EditorUtility.SetDirty(art);
                AssetDatabase.SaveAssets();
            }
            finally { Object.DestroyImmediate(source); }
            RiverMarchCampaignSetup.RefreshEnvironment(art);
        }

        internal static void Build()
        {
            if (!Available) throw new FileNotFoundException("Run python Tools/Studio/extract_battle.py first");
            Directory.CreateDirectory(Path.GetDirectoryName(Catalog));
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            var result = ScriptableObject.CreateInstance<BattleArt>();
            var nature = Paint("PolygonNature_01", groundAO: 0.16f, rimStrength: 0.24f);
            // Luminous Ghibli emerald & pastel sakura broad-leaf tree materials (replaces dark spooky pines!)
            var natureLush = new Material(nature);
            natureLush.SetColor("_BaseColor", new Color(1.06f, 1.18f, 0.96f, 1f));
            natureLush = Save(natureLush, Output+"GhibliCanopy_Emerald.mat");
            var natureBlossom = new Material(nature);
            natureBlossom.SetColor("_BaseColor", new Color(1.18f, 0.92f, 0.98f, 1f));
            natureBlossom = Save(natureBlossom, Output+"GhibliCanopy_Sakura.mat");
            var camp = Paint("PolygonFantasyKingdom_Texture_01_A", groundAO: 0.20f, rimStrength: 0.22f);
            result.enemyCanvas = Paint("PolygonFantasyKingdom_Texture_02_A", groundAO: 0.20f, rimStrength: 0.22f);
            // Clean sunlit fairytale cream-limestone boulders (zero gritty dark-gray photo noise!)
            var stone = new Material(nature);
            stone.SetColor("_BaseColor", new Color(.86f, .88f, .92f));
            stone.SetFloat("_Smoothness", 0.16f);
            stone.SetFloat("_GroundAO", 0.24f);
            stone.SetFloat("_GroundAOHeight", 0.85f);
            stone.SetFloat("_RimStrength", 0.26f);
            stone = Save(stone, Output+"ValleyStone.mat");
            var wood = Paint("Texture_01", groundAO: 0.18f, rimStrength: 0.20f);
            var pine = Paint("Leaves_Pine_Texture", true, groundAO: 0.08f, rimStrength: 0.28f);
            var twigs = Paint("Tree_Dead_Branch", true, groundAO: 0.08f, rimStrength: 0.22f);
            const string natPack = "Assets/ThirdParty/Synty/Packs/PolygonNature/Models/";
            bool hasRoundTrees = File.Exists(natPack + "SM_Tree_Round_01.fbx");
            result.props = new[]{
                hasRoundTrees ? MakeProp("PineTree_A", natPack+"SM_Tree_Round_01.fbx", natureLush, 1.35f) : MakeProp("PineTree_A","SM_Tree_Pine_01",nature,1.6f,pine),
                hasRoundTrees ? MakeProp("PineTree_B", natPack+"SM_Tree_Round_03.fbx", natureLush, 1.45f) : MakeProp("PineTree_B","SM_Tree_Pine_02",nature,1.86f,pine),
                hasRoundTrees ? MakeProp("DeadTree",   natPack+"SM_Tree_Birch_01.fbx", natureBlossom, 1.40f) : MakeProp("DeadTree","SM_Tree_Dead_01",nature,2f,twigs),
                MakeProp("Boulder_A","SM_Rock_01",stone,6.5f),
                MakeProp("Boulder_B","SM_Rock_Pile_04",stone,.64f),
                MakeProp("MilitaryTent_Round","SM_Bld_Tent_Round_01",camp,.99f),
                MakeProp("MilitaryTent_Ridge","SM_Bld_Tent_Small_01",camp,.92f),
                MakeProp("SupplyBarrel","SM_Prop_Barrel_01",camp,1f),
                MakeProp("SupplyCrate","SM_Prop_Crate_01",wood,1.12f)
            };
            result.cart = MakeProp(null,"SM_Veh_Cart_02",camp,1);
            result.bush = MakeProp(null,"SM_Plant_Bush_01",nature,1);
            var blue = Paint("Characters_Texture_Blue", isCharacter: true);
            var red = Paint("Characters_Texture_Orange", isCharacter: true);
            var source = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(Input+Pack+".fbx"));
            try
            {
                Specialists(source,result,blue,red);
                result.generals = new[]{
                    Dress(source,"HanShuo","Character_Knight_01",blue,false),
                    Dress(source,"ShenHeng","Character_Knight_03",blue,false),
                    Dress(source,"LuQingheng","Character_Knight_02",blue,false)
                };
                result.boss = Dress(source,"ShenHeng","Character_Knight_03",red,false,"EnemyLeader");
                result.ally = Dress(source,"AllySoldier","Character_Soldier_01",blue,true);
                result.enemy = Dress(source,"EnemySoldier","Character_Soldier_02",red,true);
                result.archer = Dress(source,"EnemyArcher","Character_Soldier_01",red,true);
            }
            finally { Object.DestroyImmediate(source); }
            result.crowd = new[]{
                Save(BattleMeshLevels.BakeCrowd(result.ally,"Weapon_Huanshoudao","Weapon_Shield"),Output+"Sword.asset"),
                Save(BattleMeshLevels.BakeCrowd(result.ally,"Weapon_Spear"),Output+"Spear.asset"),
                Save(BattleMeshLevels.BakeCrowd(result.archer,"Weapon_Bow","Gear_Quiver"),Output+"Archer.asset"),
                Save(BattleMeshLevels.BakeCrowd(result.ally,"Weapon_Huanshoudao","Weapon_Shield","Gear_BackFlag"),Output+"Elite.asset")
            };
            Save(result,Catalog);
            AssetDatabase.SaveAssets();
        }

        [MenuItem("RiverMarch/Battle art/Migrate battle and campaign")]
        public static void Migrate()
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            Apply();
            var art=AssetDatabase.LoadAssetAtPath<BattleArt>(Catalog);
            RiverMarchCampaignSetup.SetupCampaignAndScenes(art.generals,art.ally);
        }

        internal static GameObject Building(string model,float width)
        {
            if (!File.Exists(Input+model+".fbx")) return null;
            var prop=MakeProp(null,model,Paint("PolygonFantasyKingdom_Texture_01_A"),1f);
            var go=new GameObject(model);
            try
            {
                var child=new GameObject("Exterior");
                child.transform.SetParent(go.transform,false);
                child.transform.localScale=Vector3.one*(width/Mathf.Max(prop.mesh.bounds.size.x,prop.mesh.bounds.size.z));
                child.AddComponent<MeshFilter>().sharedMesh=prop.mesh;
                child.AddComponent<MeshRenderer>().sharedMaterial=prop.material;
                return PrefabUtility.SaveAsPrefabAsset(go,Output+model+".prefab");
            }
            finally { Object.DestroyImmediate(go); }
        }

        [MenuItem("RiverMarch/Battle art/Apply to MobileBattleSlice")]
        public static void Apply()
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var scene = EditorSceneManager.OpenScene("Assets/Scenes/MobileBattleSlice.unity");
            Build();
            var art = AssetDatabase.LoadAssetAtPath<BattleArt>(Catalog);
            var slice = new SerializedObject(Object.FindAnyObjectByType<BattleVerticalSlice>());
            void SetArray(string key, Object[] values)
            {
                var property = slice.FindProperty(key);
                property.arraySize = values.Length;
                for (int i=0; i<values.Length; ++i)
                    property.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
            }
            SetArray("generalPrefabs", art.generals);
            SetArray("batArchetypeMeshes",art.crowd);
            slice.FindProperty("bossGeneralPrefab").objectReferenceValue = art.boss;
            slice.FindProperty("allySoldierPrefab").objectReferenceValue = art.ally;
            slice.FindProperty("enemySoldierPrefab").objectReferenceValue = art.enemy;
            slice.FindProperty("enemyArcherPrefab").objectReferenceValue = art.archer;
            var atlas = new Material(AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/Soldier_BAT_Atlas.mat"));
            atlas.SetTexture("_AllyOutfit",AssetDatabase.LoadAssetAtPath<Texture2D>(Input+"Characters_Texture_Blue.png"));
            atlas.SetTexture("_EnemyOutfit",AssetDatabase.LoadAssetAtPath<Texture2D>(Input+"Characters_Texture_Orange.png"));
            slice.FindProperty("batSoldierMaterial").objectReferenceValue = Save(atlas,Output+"Crowd.mat");
            slice.ApplyModifiedPropertiesWithoutUndo();
            BattleTerrainHeight.SetActiveField(BattleFieldKind.Bridge,false);
            var env = GameObject.Find("Environment").transform;
            var details = env.Find("CampDetails");
            if (details) Object.DestroyImmediate(details.gameObject);
            art.DressField();
            foreach (var mf in env.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!mf.sharedMesh || !AssetDatabase.GetAssetPath(mf.sharedMesh).StartsWith(Output)) continue;
                if (!PrefabUtility.IsPartOfPrefabInstance(mf)) continue;
                PrefabUtility.RecordPrefabInstancePropertyModifications(mf);
                PrefabUtility.RecordPrefabInstancePropertyModifications(mf.GetComponent<MeshRenderer>());
            }
            var terrain = env.Find("BattlefieldTerrain").GetComponent<MeshRenderer>();
            var ground = new Material(AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Materials/Env_BattlefieldTerrain.mat"));
            ground.SetFloat("_PaletteMix", .74f);
            terrain.sharedMaterial = Save(ground,Output+"Ground.mat");
            var root = GameObject.Find("PreviewActors").transform;
            int poseIndex = 0;
            foreach (var t in root.Cast<Transform>().ToArray())
            {
                if (!t.name.StartsWith("Preview_")) continue;
                var pf = t.name=="Preview_HanShuo" ? art.generals[0] :
                    t.name=="Preview_EnemyBoss" ? art.boss :
                    t.name.StartsWith("Preview_Ally") ? art.ally : art.enemy;
                var actor = (GameObject)PrefabUtility.InstantiatePrefab(pf,root);
                actor.name = t.name;
                actor.transform.SetPositionAndRotation(t.position,t.rotation);
                actor.transform.localScale = t.localScale;
                RiverMarchSetup.PoseActor(actor,"idle",poseIndex++ * .19f % 1f);
                foreach (var bone in actor.GetComponentsInChildren<Transform>(true))
                    PrefabUtility.RecordPrefabInstancePropertyModifications(bone);
                PrefabUtility.RecordPrefabInstancePropertyModifications(actor);
                Object.DestroyImmediate(t.gameObject);
            }
            RiverMarchSetup.TuneBattleLighting();
            AssetDatabase.SaveAssets();
            if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Cannot save battlefield");
        }
    }
}
