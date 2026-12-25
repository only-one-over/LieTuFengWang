using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace RiverMarch.Editor
{
    /// <summary>
    /// Creates URP_ForgeHero materials and clean reusable Prefabs for every curated asset extracted
    /// into Assets/ThirdParty/Synty/MultiCiv/ (banners, flags, tents, decor shields, helmets, crowns,
    /// quivers, horn, and eastern secondary weapons).
    /// </summary>
    public static class MultiCivImportSetup
    {
        public const string BaseDir = "Assets/ThirdParty/Synty/MultiCiv";
        public const string GenDir = BaseDir + "/Generated";

        public static readonly (string sub, string texFile, string matName)[] PackMats =
        {
            ("AncientEmpire", "PolygonAncientWorlds_Texture_01_A.png", "MC_AncientEmpire_URP.mat"),
            ("Samurai",       "PolygonSamurai_Tex_01.png",             "MC_Samurai_URP.mat"),
            ("Vikings",       "Texture_01.png",                        "MC_Vikings_URP.mat"),
            ("Kingdom",       "PolygonFantasyKingdom_Texture_01_A.png","MC_Kingdom_URP.mat"),
        };

        public static Material GetOrCreatePackMat(string sub)
        {
            var entry = PackMats.FirstOrDefault(p => p.sub == sub);
            if (string.IsNullOrEmpty(entry.matName)) return null;
            Directory.CreateDirectory(GenDir);
            string matPath = GenDir + "/" + entry.matName;
            string texPath = $"{BaseDir}/{entry.sub}/{entry.texFile}";
            Shader sh = Shader.Find("RiverMarch/URP_ForgeHero") ?? Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");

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
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            if (tex != null)
            {
                if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
                else mat.mainTexture = tex;
            }
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.28f);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0.08f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        public static readonly string[] SamuraiTinyWeaponPaths =
        {
            "Assets/ThirdParty/Synty/ModularHero/ExtraWeapons/SM_Wep_Odachi_01.fbx",
            "Assets/ThirdParty/Synty/ModularHero/ExtraWeapons/SM_Wep_Naginata_01.fbx",
            "Assets/ThirdParty/Synty/ModularHero/ExtraWeapons/SM_Wep_Naginata_02.fbx",
            "Assets/ThirdParty/Synty/ModularHero/ExtraWeapons/SM_Wep_JuMonjiYari_01.fbx",
            "Assets/ThirdParty/Synty/MultiCiv/Samurai/SM_Wep_BoStaff_01.fbx",
            "Assets/ThirdParty/Synty/MultiCiv/Samurai/SM_Wep_Ninjato_01.fbx",
            "Assets/ThirdParty/Synty/MultiCiv/Samurai/SM_Wep_Tanto_01.fbx",
        };

        /// <summary>
        /// Fixes the 7 PolygonSamurai weapon FBXs exported in cm without scale conversion (0.007-0.028m -> 0.70-2.78m)
        /// by setting ModelImporter.globalScale = 100 while preserving .meta GUIDs.
        /// </summary>
        [MenuItem("RiverMarch/MultiCiv/Fix Samurai Weapon Scales")]
        public static void FixSamuraiWeaponScales()
        {
            int updated = 0;
            for (int i = 0; i < SamuraiTinyWeaponPaths.Length; i++)
            {
                string p = SamuraiTinyWeaponPaths[i];
                var imp = AssetImporter.GetAtPath(p) as ModelImporter;
                if (imp == null)
                {
                    Debug.LogWarning($"[MultiCivImportSetup] ModelImporter missing: {p}");
                    continue;
                }
                if (Mathf.Abs(imp.globalScale - 100f) > 0.01f)
                {
                    imp.globalScale = 100f;
                    imp.SaveAndReimport();
                    updated++;
                }
            }
            if (updated > 0) AssetDatabase.SaveAssets();
            Debug.Log($"[MultiCivImportSetup] Samurai weapon scale check complete (updated={updated}/{SamuraiTinyWeaponPaths.Length}).");
        }

        [MenuItem("RiverMarch/MultiCiv/Build All Imported Prefabs")]
        public static void BuildAllPrefabs()
        {
            FixSamuraiWeaponScales();
            Directory.CreateDirectory(GenDir);
            int created = 0;

            foreach (var (sub, _, _) in PackMats)
            {
                string folder = $"{BaseDir}/{sub}";
                if (!Directory.Exists(folder)) continue;
                Material mat = GetOrCreatePackMat(sub);
                string outSub = $"{GenDir}/{sub}";
                Directory.CreateDirectory(outSub);

                foreach (string fbxFull in Directory.GetFiles(folder, "*.fbx"))
                {
                    string assetPath = fbxFull.Replace('\\', '/');
                    var src = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
                    if (src == null) continue;

                    var go = Object.Instantiate(src);
                    string stem = Path.GetFileNameWithoutExtension(assetPath);
                    go.name = stem;
                    foreach (var r in go.GetComponentsInChildren<Renderer>(true))
                    {
                        if (mat != null) r.sharedMaterial = mat;
                        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                    }
                    string prefabPath = $"{outSub}/{stem}.prefab";
                    PrefabUtility.SaveAsPrefabAsset(go, prefabPath);
                    Object.DestroyImmediate(go);
                    created++;
                }
            }

            AssetDatabase.SaveAssets();
            Debug.Log($"[MultiCivImportSetup] Built {created} URP prefabs across 4 civilizations in {GenDir}.");
        }

        [MenuItem("RiverMarch/MultiCiv/Audit Equipment Bounds")]
        public static void AuditEquipmentBounds()
        {
            var heroPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/ModularHero/CustomHero.prefab");
            if (heroPrefab == null) { Debug.LogError("[EquipAudit] CustomHero.prefab missing!"); return; }
            var app = heroPrefab.GetComponent<RiverMarch.Battle.ModularHeroAppearance>();
            if (app == null) { Debug.LogError("[EquipAudit] ModularHeroAppearance missing!"); return; }

            void AuditPool(string label, GameObject[] pool, Material[] mats)
            {
                if (pool == null) { Debug.LogWarning($"[EquipAudit] {label} pool is NULL"); return; }
                for (int i = 0; i < pool.Length; i++)
                {
                    var p = pool[i];
                    if (p == null) { Debug.LogError($"[EquipAudit] {label}[{i + 1}] IS NULL!"); continue; }
                    string path = AssetDatabase.GetAssetPath(p);
                    var inst = Object.Instantiate(p, Vector3.zero, Quaternion.identity);
                    int rCount = 0, vCount = 0;
                    Bounds b = default;
                    bool hasB = false;
                    foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
                    {
                        rCount++;
                        var mf = r.GetComponent<MeshFilter>();
                        if (mf != null && mf.sharedMesh != null) vCount += mf.sharedMesh.vertexCount;
                        var smr = r as SkinnedMeshRenderer;
                        if (smr != null && smr.sharedMesh != null) vCount += smr.sharedMesh.vertexCount;
                        if (!hasB) { b = r.bounds; hasB = true; }
                        else b.Encapsulate(r.bounds);
                    }
                    float maxDim = hasB ? Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z)) : 0f;
                    float pivotDist = hasB ? b.center.magnitude : 0f;
                    string matName = (mats != null && i < mats.Length && mats[i] != null) ? mats[i].name : "hero_shared";
                    string flag = (!hasB || rCount == 0 || vCount == 0) ? " [EMPTY!]"
                                : (maxDim < 0.25f ? " [TINY!]" : (maxDim > 4.5f ? " [HUGE!]" : (pivotDist > maxDim * 1.5f ? " [OFFSET!]" : "")));
                    Debug.Log($"[EquipAudit] {label}[{i + 1,2}]{flag} {p.name} max={maxDim:F4} size=({b.size.x:F3},{b.size.y:F3},{b.size.z:F3}) pScale={p.transform.localScale} ctr={b.center} r={rCount} v={vCount} mat={matName} path={path}");
                    Object.DestroyImmediate(inst);
                }
            }

            AuditPool("WEP", app.weapons, app.weaponMaterials);
            AuditPool("SHD", app.shields, app.shieldMaterials);
            AuditPool("HLM", app.extraHelms, app.extraHelmMaterials);
            AuditPool("BCK", app.extraBacks, app.extraBackMaterials);
        }
    }
}
