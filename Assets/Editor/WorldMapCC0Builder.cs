using System.Collections.Generic;
using RiverMarch.Campaign;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace RiverMarch.Editor
{
    /// <summary>
    /// Manages selectively extracted Synty low-poly CC0 assets under Assets/Art/WorldMap_CC0/.
    /// Enforces matte URP/Lit materials (preserving 100% original Synty palette colors with ZERO whole-building tinting),
    /// bounds-measured uniform scaling, and flush ground/bridge snapping.
    /// </summary>
    public sealed class WorldMapCC0Bank
    {
        public const string Root = "Assets/Art/WorldMap_CC0";
        private const string MatOutDir = Root + "/Materials";

        public Material MatKingdom;
        public Material MatVikings;
        public Material MatAncient;
        public Material MatWestern;
        public Material MatSamurai;
        public Material MatNature;
        public Material MatFarm;
        public Material MatPirates;

        // Buildings
        public GameObject KingdomTower, KingdomHouse, KingdomTent;
        public GameObject VikingTower, VikingLongBase, VikingLongRoof, VikingBoatHouse;
        public GameObject AncientPillar;
        public GameObject SamuraiCastleBase, SamuraiCastleRoof, SamuraiHouseBase;

        // Bridges
        public GameObject BridgeStoneWood;
        public GameObject BridgeCurved;

        // Nature
        public GameObject Tree1, Tree2, TreeBirch, Bush1, RockCluster;
        public GameObject RockCliff, RockCliffLayers, RockAlt;
        public GameObject Cactus1, Cactus2, BambooGroup;

        // Props
        public GameObject WheatField, Barn, Windmill, Fence, Dock, RowingBoat;

        public static WorldMapCC0Bank Load()
        {
            if (!System.IO.Directory.Exists(MatOutDir)) System.IO.Directory.CreateDirectory(MatOutDir);

            var b = new WorldMapCC0Bank();
            b.MatKingdom = CreatePaletteMat("Kingdom", "PolygonFantasyKingdom_Texture_01_A.png");
            b.MatVikings = CreatePaletteMat("Vikings", "Vikings_Texture_01.png");
            b.MatAncient = CreatePaletteMat("Ancient", "PolygonAncientWorlds_Texture_01_A.png");
            b.MatWestern = CreatePaletteMat("Western", "PolygonWestern_Texture_01_A.png");
            b.MatSamurai = CreatePaletteMat("Samurai", "PolygonSamurai_Tex_01.png");
            b.MatNature  = CreatePaletteMat("Nature",  "PolygonNature_01.png");
            b.MatFarm    = CreatePaletteMat("Farm",    "PolygonFarm_Texture_01_A.png");
            b.MatPirates = CreatePaletteMat("Pirates", "Pirates_Texture_01_A.png");

            b.KingdomTower = LoadFbx("Buildings/SM_Bld_Preset_Tower_01_Optimized.fbx");
            b.KingdomHouse = LoadFbx("Buildings/SM_Bld_Preset_House_01_A_Optimized.fbx");
            b.KingdomTent  = LoadFbx("Buildings/SM_Bld_Tent_Large_01.fbx");

            b.VikingTower     = LoadFbx("Buildings/SM_Bld_Guard_Tower_01_Snow.fbx");
            b.VikingLongBase  = LoadFbx("Buildings/SM_Bld_Base_Long_01_Snow.fbx");
            b.VikingLongRoof  = LoadFbx("Buildings/SM_Bld_Roof_Long_01_Snow.fbx");
            b.VikingBoatHouse = LoadFbx("Buildings/SM_Bld_BoatHouse_01_Snow.fbx");

            b.AncientPillar = LoadFbx("Buildings/SM_Bld_Pillar_Large_01.fbx");

            b.SamuraiCastleBase = LoadFbx("Buildings/SM_Bld_Castle_Base_Large_Windows_01.fbx");
            b.SamuraiCastleRoof = LoadFbx("Buildings/SM_Bld_Castle_Roof_Large_01.fbx");
            b.SamuraiHouseBase  = LoadFbx("Buildings/SM_Bld_House_Base_01.fbx");

            b.BridgeStoneWood = LoadFbx("Bridges/SM_Bld_Bridge_01.fbx");
            b.BridgeCurved    = LoadFbx("Bridges/SM_Env_Bridge_Curved_01.fbx");

            b.Tree1           = LoadFbx("Nature/SM_Tree_01.fbx");
            b.Tree2           = LoadFbx("Nature/SM_Tree_02.fbx");
            b.TreeBirch       = LoadFbx("Nature/SM_Tree_Birch_01.fbx");
            b.Bush1           = LoadFbx("Nature/SM_Plant_Bush_01.fbx");
            b.RockCluster     = LoadFbx("Nature/SM_Rock_Cluster_Large_01.fbx");
            b.RockCliff       = LoadFbx("Nature/SM_Env_Rock_Cliff_01.fbx");
            b.RockCliffLayers = LoadFbx("Nature/SM_Env_Rock_Cliff_Layers_01.fbx");
            b.RockAlt         = LoadFbx("Nature/SM_Env_Rock_Alt_01.fbx");
            b.Cactus1         = LoadFbx("Nature/SM_Env_Cactus_01.fbx");
            b.Cactus2         = LoadFbx("Nature/SM_Env_Cactus_02.fbx");
            b.BambooGroup     = LoadFbx("Nature/SM_Env_Bamboo_Group_01.fbx");

            b.WheatField = LoadFbx("Props/SM_Generic_Ground_Flat_Wheat_01.fbx");
            b.Barn       = LoadFbx("Props/SM_Bld_Barn_01.fbx");
            b.Windmill   = LoadFbx("Props/SM_Bld_Preset_House_Windmill_01_Optimized.fbx");
            b.Fence      = LoadFbx("Props/SM_Prop_Fence_Fancy_01.fbx");
            b.Dock       = LoadFbx("Props/SM_Bld_Dock_01.fbx");
            b.RowingBoat = LoadFbx("Props/SM_Veh_Boat_Rowing_01_Hull.fbx");

            return b;
        }

        private static GameObject LoadFbx(string rel)
        {
            string path = $"{Root}/{rel}";
            return AssetDatabase.LoadAssetAtPath<GameObject>(path);
        }

        private static Material CreatePaletteMat(string name, string texFile)
        {
            string texPath = $"{Root}/Textures/{texFile}";
            var ti = AssetImporter.GetAtPath(texPath) as TextureImporter;
            if (ti != null)
            {
                bool dirty = false;
                if (!ti.sRGBTexture) { ti.sRGBTexture = true; dirty = true; }
                if (ti.maxTextureSize != 2048) { ti.maxTextureSize = 2048; dirty = true; }
                if (ti.wrapMode != TextureWrapMode.Clamp) { ti.wrapMode = TextureWrapMode.Clamp; dirty = true; }
                if (dirty) ti.SaveAndReimport();
            }

            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            string matPath = $"{MatOutDir}/WM_{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(sh) { enableInstancing = false };
                AssetDatabase.CreateAsset(mat, matPath);
            }
            else
            {
                mat.shader = sh;
                mat.enableInstancing = false;
            }
            if (tex != null && mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.04f);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0.0f);
            if (mat.HasProperty("_EnvironmentReflections")) mat.SetFloat("_EnvironmentReflections", 0.15f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        public static void ApplyPalette(GameObject go, Material mat)
        {
            if (go == null || mat == null) return;
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                var mats = new Material[r.sharedMaterials.Length];
                for (int i = 0; i < mats.Length; i++) mats[i] = mat;
                r.sharedMaterials = mats;
                r.shadowCastingMode = ShadowCastingMode.On;
                r.receiveShadows = true;
            }
        }

        public static bool TryComputeBounds(GameObject go, out Bounds bounds)
        {
            bounds = default;
            var rs = go.GetComponentsInChildren<Renderer>(true);
            bool any = false;
            foreach (var r in rs)
            {
                if (!any) { bounds = r.bounds; any = true; }
                else bounds.Encapsulate(r.bounds);
            }
            return any;
        }

        /// <summary>
        /// Spawns an FBX scaled uniformly so its largest horizontal/vertical dimension matches targetSize,
        /// then snaps bounds.min.y flush to worldPos.y + sinkOffset so nothing floats!
        /// </summary>
        public static GameObject PlaceGrounded(
            GameObject prefab, Material mat, Transform parent, Vector3 worldPos, float yawDeg, float targetSize, float sinkOffset = -0.06f)
        {
            if (prefab == null) return null;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            go.transform.position = worldPos;
            go.transform.rotation = Quaternion.Euler(0f, yawDeg, 0f);
            go.transform.localScale = Vector3.one;
            ApplyPalette(go, mat);

            if (TryComputeBounds(go, out Bounds b))
            {
                float maxDim = Mathf.Max(0.001f, Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z)));
                float s = targetSize / maxDim;
                go.transform.localScale = Vector3.one * s;
                if (TryComputeBounds(go, out Bounds b2))
                {
                    go.transform.position += new Vector3(0f, (worldPos.y + sinkOffset) - b2.min.y, 0f);
                }
            }
            return go;
        }

        /// <summary>
        /// Spawns a real low-poly stone/wood bridge aligned from bankA to bankB with deck height flush to roads.
        /// Measures unrotated local mesh bounds first so diagonal river bridges never skew or stretch!
        /// </summary>
        public static GameObject PlaceBridge(
            GameObject prefab, Material mat, Transform parent, Vector3 bankA, Vector3 bankB, float desiredWidth = 1.05f)
        {
            if (prefab == null) return null;
            Vector3 mid = (bankA + bankB) * 0.5f;
            Vector3 dir = bankB - bankA;
            dir.y = 0f;
            float span = dir.magnitude;
            if (span < 0.25f) return null;

            float yaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            // Measure unrotated unit bounds at origin first (prevents diagonal AABB distortion!)
            go.transform.position = Vector3.zero;
            go.transform.rotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
            ApplyPalette(go, mat);

            if (!TryComputeBounds(go, out Bounds localB))
            {
                go.transform.position = mid;
                go.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
                return go;
            }

            bool alongX = localB.size.x > localB.size.z;
            float natLen = Mathf.Max(0.01f, alongX ? localB.size.x : localB.size.z);
            float natWid = Mathf.Max(0.01f, alongX ? localB.size.z : localB.size.x);
            float natH   = Mathf.Max(0.01f, localB.size.y);

            float lenScale = Mathf.Clamp((span * 1.12f) / natLen, 0.22f, 4.8f);
            float widScale = Mathf.Clamp(desiredWidth / natWid, 0.22f, 2.5f);
            float hScale   = Mathf.Clamp(Mathf.Lerp(widScale, lenScale, 0.35f), 0.28f, 2.0f);

            go.transform.localScale = alongX
                ? new Vector3(lenScale, hScale, widScale)
                : new Vector3(widScale, hScale, lenScale);
            go.transform.rotation = Quaternion.Euler(0f, alongX ? yaw + 90f : yaw, 0f);
            go.transform.position = mid;

            if (TryComputeBounds(go, out Bounds worldB))
            {
                float bankY = Mathf.Max(bankA.y, bankB.y);
                // Re-center horizontal bounds directly onto mid (fixes off-center FBX pivots!)
                float targetCenterY = bankY + 0.04f;
                float currentDeckY = worldB.min.y + natH * hScale * 0.50f;
                go.transform.position += new Vector3(
                    mid.x - worldB.center.x,
                    targetCenterY - currentDeckY,
                    mid.z - worldB.center.z);
            }
            return go;
        }

        public static Transform BuildFactionSettlement(
            WorldMapCC0Bank bank, Transform parent, CityData city, int index, Material plinthStone, MeshCollider reliefCol = null)
        {
            var root = new GameObject("City_" + city.id).transform;
            root.SetParent(parent, false);
            float wx = CampaignReliefMath.ToWorldX(city.x);
            float wz = CampaignReliefMath.ToWorldZ(city.y);
            float groundY = 6f * CampaignReliefMath.Unit;
            if (reliefCol != null && reliefCol.Raycast(new Ray(new Vector3(wx, 40f, wz), Vector3.down), out RaycastHit hit, 80f))
            {
                groundY = hit.point.y;
            }
            root.position = new Vector3(wx, groundY, wz);
            float yaw = (((index * 7) % 5) - 2) * 8f;
            root.rotation = Quaternion.Euler(0f, yaw, 0f);

            float sz = city.kind switch
            {
                SettlementKind.City => 1.50f,
                SettlementKind.Castle => 1.15f,
                SettlementKind.Village => 0.88f,
                SettlementKind.Relic => 1.10f,
                _ => 1.0f
            };

            // Grounded circular stone plinth slightly sunk into terrain (zero floating on terraced edges!)
            var pad = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            pad.name = "Plinth";
            Object.DestroyImmediate(pad.GetComponent<Collider>());
            pad.transform.SetParent(root, false);
            pad.transform.localPosition = new Vector3(0f, -0.05f, 0f);
            pad.transform.localScale = new Vector3(3.1f * sz, 0.16f, 3.1f * sz);
            var padR = pad.GetComponent<MeshRenderer>();
            if (plinthStone != null) padR.sharedMaterial = plinthStone;
            padR.shadowCastingMode = ShadowCastingMode.On;
            padR.receiveShadows = true;

            float plinthTopY = groundY + 0.10f;
            Vector3 topOrigin = new(wx, plinthTopY, wz);

            if (city.kind == SettlementKind.Relic)
            {
                // Low-magic ancient monolith landmark
                PlaceGrounded(bank.AncientPillar, bank.MatAncient, root, topOrigin, yaw, 3.6f * sz, -0.04f);
                PlaceGrounded(bank.RockCluster, bank.MatNature, root, topOrigin + root.right * (0.95f * sz), yaw + 35f, 1.1f * sz, -0.08f);
                PlaceGrounded(bank.RockCluster, bank.MatNature, root, topOrigin - root.right * (0.95f * sz), yaw - 40f, 0.9f * sz, -0.08f);
                return root;
            }

            // Pick original Synty palette buildings — each FBX paired with its TRUE source atlas (ZERO UV scrambling, ZERO tinting!)
            if (city.faction == FactionId.Wei) // 中央 · 圣冠王国 (Fantasy Kingdom)
            {
                if (city.kind == SettlementKind.City)
                {
                    PlaceGrounded(bank.KingdomTower, bank.MatKingdom, root, topOrigin + root.forward * (0.4f * sz), yaw, 3.3f * sz, -0.05f);
                    PlaceGrounded(bank.KingdomHouse, bank.MatKingdom, root, topOrigin + root.right * (1.05f * sz) - root.forward * (0.3f * sz), yaw - 90f, 2.0f * sz, -0.05f);
                    PlaceGrounded(bank.KingdomHouse, bank.MatKingdom, root, topOrigin - root.right * (1.05f * sz) - root.forward * (0.2f * sz), yaw + 85f, 1.9f * sz, -0.05f);
                }
                else if (city.kind == SettlementKind.Castle)
                {
                    PlaceGrounded(bank.KingdomTower, bank.MatKingdom, root, topOrigin, yaw, 3.0f * sz, -0.05f);
                    PlaceGrounded(bank.KingdomTent,  bank.MatKingdom, root, topOrigin + root.right * (0.95f * sz), yaw + 25f, 1.4f * sz, -0.05f);
                }
                else
                {
                    PlaceGrounded(bank.KingdomHouse, bank.MatKingdom, root, topOrigin - root.right * (0.55f * sz), yaw + 18f, 2.1f * sz, -0.05f);
                    PlaceGrounded(bank.Windmill,     bank.MatKingdom, root, topOrigin + root.right * (0.72f * sz), yaw - 24f, 2.7f * sz, -0.05f);
                }
            }
            else if (city.faction == FactionId.Bandit) // 北方 · 霜牙氏族 (Snow Vikings)
            {
                if (city.kind == SettlementKind.City)
                {
                    PlaceGrounded(bank.VikingTower,     bank.MatVikings, root, topOrigin + root.forward * (0.4f * sz), yaw, 3.4f * sz, -0.05f);
                    PlaceGrounded(bank.VikingBoatHouse, bank.MatVikings, root, topOrigin - root.right * (1.05f * sz), yaw + 80f, 2.2f * sz, -0.05f);
                    PlaceGrounded(bank.VikingLongRoof,  bank.MatVikings, root, topOrigin + root.right * (0.95f * sz), yaw - 80f, 2.0f * sz, -0.05f);
                }
                else if (city.kind == SettlementKind.Castle)
                {
                    PlaceGrounded(bank.VikingTower, bank.MatVikings, root, topOrigin, yaw, 3.1f * sz, -0.05f);
                }
                else
                {
                    PlaceGrounded(bank.VikingBoatHouse, bank.MatVikings, root, topOrigin - root.right * (0.4f * sz), yaw + 15f, 2.2f * sz, -0.05f);
                    PlaceGrounded(bank.VikingLongRoof,  bank.MatVikings, root, topOrigin + root.right * (0.65f * sz), yaw - 20f, 1.8f * sz, -0.05f);
                }
            }
            else if (city.faction == FactionId.Shu) // 西方 · 曜石古帝国 (Ancient Pillars + Kingdom Masonry + Western Desert)
            {
                if (city.kind == SettlementKind.City)
                {
                    PlaceGrounded(bank.AncientPillar,   bank.MatAncient, root, topOrigin + root.forward * (0.65f * sz) - root.right * (0.62f * sz), yaw, 3.0f * sz, -0.05f);
                    PlaceGrounded(bank.AncientPillar,   bank.MatAncient, root, topOrigin + root.forward * (0.65f * sz) + root.right * (0.62f * sz), yaw, 3.0f * sz, -0.05f);
                    PlaceGrounded(bank.KingdomHouse,    bank.MatKingdom, root, topOrigin - root.forward * (0.35f * sz), yaw, 2.2f * sz, -0.05f);
                    PlaceGrounded(bank.RockCliffLayers, bank.MatAncient, root, topOrigin - root.right * (1.25f * sz), yaw + 45f, 1.55f * sz, -0.09f);
                }
                else if (city.kind == SettlementKind.Castle)
                {
                    PlaceGrounded(bank.KingdomTower,  bank.MatKingdom, root, topOrigin, yaw, 3.0f * sz, -0.05f);
                    PlaceGrounded(bank.AncientPillar, bank.MatAncient, root, topOrigin + root.right * (0.95f * sz), yaw, 2.3f * sz, -0.05f);
                }
                else
                {
                    PlaceGrounded(bank.KingdomHouse, bank.MatKingdom, root, topOrigin - root.right * (0.4f * sz), yaw + 15f, 2.0f * sz, -0.05f);
                    PlaceGrounded(bank.Cactus1,      bank.MatWestern, root, topOrigin + root.right * (0.85f * sz), yaw, 1.25f * sz, -0.05f);
                }
            }
            else // 东方 · 绯岚幕府 (Samurai)
            {
                if (city.kind == SettlementKind.City)
                {
                    var bBase = PlaceGrounded(bank.SamuraiCastleBase, bank.MatSamurai, root, topOrigin, yaw, 2.75f * sz, -0.05f);
                    float roofY = plinthTopY + 1.35f * sz;
                    if (bBase != null && TryComputeBounds(bBase, out Bounds bb)) roofY = bb.max.y - 0.14f;
                    PlaceGrounded(bank.SamuraiCastleRoof, bank.MatSamurai, root, new Vector3(wx, roofY, wz), yaw, 2.55f * sz, -0.08f);
                    PlaceGrounded(bank.SamuraiHouseBase,  bank.MatSamurai, root, topOrigin + root.right * (1.25f * sz), yaw - 90f, 1.85f * sz, -0.05f);
                    PlaceGrounded(bank.SamuraiHouseBase,  bank.MatSamurai, root, topOrigin - root.right * (1.25f * sz), yaw + 90f, 1.85f * sz, -0.05f);
                }
                else if (city.kind == SettlementKind.Castle)
                {
                    var bBase = PlaceGrounded(bank.SamuraiCastleBase, bank.MatSamurai, root, topOrigin, yaw, 2.4f * sz, -0.05f);
                    float roofY = plinthTopY + 1.15f * sz;
                    if (bBase != null && TryComputeBounds(bBase, out Bounds bb)) roofY = bb.max.y - 0.12f;
                    PlaceGrounded(bank.SamuraiCastleRoof, bank.MatSamurai, root, new Vector3(wx, roofY, wz), yaw, 2.25f * sz, -0.08f);
                }
                else
                {
                    PlaceGrounded(bank.SamuraiHouseBase, bank.MatSamurai, root, topOrigin - root.right * (0.45f * sz), yaw + 20f, 2.1f * sz, -0.05f);
                    PlaceGrounded(bank.BambooGroup,      bank.MatSamurai, root, topOrigin + root.right * (0.85f * sz), yaw, 2.4f * sz, -0.08f);
                }
            }

            return root;
        }
    }
}
