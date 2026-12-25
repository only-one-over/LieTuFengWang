using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RiverMarch.Battle;
using UnityEditor;
using UnityEngine;

namespace RiverMarch.Editor
{
    /// <summary>
    /// Batch-generates standardized weapon/shield/bow/quiver wrapper prefabs under
    /// Assets/Prefabs/NormalizedWeapons/.
    /// Every wrapper prefab places its grip/back-contact center at local (0,0,0) with Scale (1,1,1),
    /// eliminating per-weapon runtime bounds scanning and hardcoded offset branches.
    /// </summary>
    public static class WeaponNormalizer
    {
        private const string BaseDir = "Assets/ThirdParty/Synty/ModularHero";
        private const string ExtraDir = BaseDir + "/ExtraWeapons";
        private const string KingdomModels = "Assets/ThirdParty/Synty/Packs/PolygonFantasyKingdom/Models";
        private const string RivalsModels = "Assets/ThirdParty/Synty/Packs/PolygonFantasyRivals/Models";
        private const string GenDir = "Assets/ThirdParty/Synty/Generated";

        private const string HeroMatPath = BaseDir + "/ModularHero_URP.mat";
        private const string KingdomMatPath = ExtraDir + "/KingdomWeapons_URP.mat";
        private const string SamuraiMatPath = ExtraDir + "/SamuraiWeapons_URP.mat";
        private const string AeMatPath = ExtraDir + "/AncientEmpireWeapons_URP.mat";
        private const string VkMatPath = ExtraDir + "/VikingsWeapons_URP.mat";
        private const string RivalsMatPath = ExtraDir + "/FantasyRivalsWeapons_URP.mat";
        private const string GenKingdomMatPath = GenDir + "/PolygonFantasyKingdom_Texture_01_A.mat";

        [MenuItem("RiverMarch/Animations/Normalize Weapons & Shields")]
        public static void NormalizeAll()
        {
            Directory.CreateDirectory(WeaponNormalizeConfig.OutputDir);
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            var specs = BuildAllSpecs();
            int built = 0;
            int missing = 0;

            foreach (var spec in specs)
            {
                GameObject pf = BuildNormalizedPrefab(spec);
                if (pf != null) built++;
                else missing++;
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[WeaponNormalizer] COMPLETE: built={built}, missing={missing}, dir={WeaponNormalizeConfig.OutputDir}");
        }

        public static string GetPrefabPath(string outputName) =>
            $"{WeaponNormalizeConfig.OutputDir}/{outputName}.prefab";

        public static GameObject LoadNormalized(string outputName) =>
            AssetDatabase.LoadAssetAtPath<GameObject>(GetPrefabPath(outputName));

        private static string PackMat(string tag) => tag switch
        {
            "kingdom" => KingdomMatPath,
            "samurai" => SamuraiMatPath,
            "ae" => AeMatPath,
            "vk" => VkMatPath,
            "rivals" => RivalsMatPath,
            "gen_kingdom" => GenKingdomMatPath,
            _ => HeroMatPath
        };

        private static NormalizedItemKind ClassifyWeapon(string path)
        {
            string n = Path.GetFileNameWithoutExtension(path);
            if (n.Contains("Crossbow", StringComparison.OrdinalIgnoreCase)) return NormalizedItemKind.Crossbow;
            if (n.Contains("Bow", StringComparison.OrdinalIgnoreCase)) return NormalizedItemKind.Bow;
            if (n.Contains("Spear", StringComparison.OrdinalIgnoreCase)
                || n.Contains("Joust", StringComparison.OrdinalIgnoreCase)
                || n.Contains("Halberd", StringComparison.OrdinalIgnoreCase)
                || n.Contains("Naginata", StringComparison.OrdinalIgnoreCase)
                || n.Contains("Yari", StringComparison.OrdinalIgnoreCase)
                || n.Contains("BoStaff", StringComparison.OrdinalIgnoreCase)
                || n.Contains("EvilGod", StringComparison.OrdinalIgnoreCase))
                return NormalizedItemKind.Polearm;
            return NormalizedItemKind.Melee;
        }

        public static List<NormalizeSpec> BuildAllSpecs()
        {
            var list = new List<NormalizeSpec>();

            // 1. All 32 ModularHero weapons (indices 1..32 match ModularHeroForgeSetup.WeaponDefs verbatim)
            var heroWeapons = new (string path, string pack)[]
            {
                (BaseDir + "/SM_Wep_Sword_01.fbx",              "hero"),
                (BaseDir + "/SM_Wep_Sword_Large_01.fbx",        "hero"),
                (BaseDir + "/SM_Wep_Joust_01.fbx",              "hero"),
                (BaseDir + "/SM_Wep_Joust_02.fbx",              "hero"),
                (BaseDir + "/SM_Wep_Axe_01.fbx",                "hero"),
                (BaseDir + "/SM_Wep_Mace_01.fbx",               "hero"),
                (KingdomModels + "/SM_Wep_Sword_03.fbx",        "kingdom"),
                (KingdomModels + "/SM_Wep_Sword_08.fbx",        "kingdom"),
                (KingdomModels + "/SM_Wep_Sword_14.fbx",        "kingdom"),
                (KingdomModels + "/SM_Wep_Sword_18.fbx",        "kingdom"),
                (ExtraDir + "/SM_Wep_Odachi_01.fbx",            "samurai"),
                (ExtraDir + "/SM_Wep_Naginata_01.fbx",          "samurai"),
                (ExtraDir + "/SM_Wep_Naginata_02.fbx",          "samurai"),
                (ExtraDir + "/SM_Wep_JuMonjiYari_01.fbx",       "samurai"),
                (KingdomModels + "/SM_Wep_Spear_06.fbx",        "kingdom"),
                (KingdomModels + "/SM_Wep_Spear_11.fbx",        "kingdom"),
                (KingdomModels + "/SM_Wep_Axe_05.fbx",          "kingdom"),
                (KingdomModels + "/SM_Wep_Axe_10.fbx",          "kingdom"),
                (KingdomModels + "/SM_Prop_Bow_01.fbx",         "kingdom"),
                (KingdomModels + "/SM_Prop_Crossbow_01.fbx",    "kingdom"),
                (ExtraDir + "/AE_Sword_02.fbx",                 "ae"),
                (ExtraDir + "/AE_Spear_02.fbx",                 "ae"),
                (ExtraDir + "/AE_Axe_02.fbx",                   "ae"),
                (ExtraDir + "/VK_LargeAxe_01.fbx",              "vk"),
                (ExtraDir + "/VK_HammerLarge_01.fbx",           "vk"),
                (RivalsModels + "/SM_Wep_AncientWarrior_01.fbx","rivals"),
                (RivalsModels + "/SM_Wep_Slayer_01.fbx",        "rivals"),
                (RivalsModels + "/SM_Wep_EvilGod_01.fbx",       "rivals"),
                (MultiCivImportSetup.BaseDir + "/Samurai/SM_Wep_BoStaff_01.fbx", "samurai"),
                (MultiCivImportSetup.BaseDir + "/Samurai/SM_Wep_Ninjato_01.fbx", "samurai"),
                (MultiCivImportSetup.BaseDir + "/Samurai/SM_Wep_Tanto_01.fbx",   "samurai"),
                (MultiCivImportSetup.BaseDir + "/Vikings/SM_Wep_Horn_01.fbx",    "vk"),
            };
            foreach (var (p, pack) in heroWeapons)
            {
                string nm = "NW_" + Path.GetFileNameWithoutExtension(p);
                list.Add(new NormalizeSpec(p, nm, ClassifyWeapon(p), materialPath: PackMat(pack)));
            }

            // 2. All 10 ModularHero shields (indices 1..10)
            var heroShields = new (string path, string pack)[]
            {
                (BaseDir + "/SM_Wep_Shield_01.fbx",             "hero"),
                (BaseDir + "/SM_Wep_Shield_Long_01.fbx",        "hero"),
                (KingdomModels + "/SM_Wep_Shield_02.fbx",       "kingdom"),
                (KingdomModels + "/SM_Wep_Shield_05.fbx",       "kingdom"),
                (KingdomModels + "/SM_Wep_Shield_08.fbx",       "kingdom"),
                (KingdomModels + "/SM_Wep_Shield_10.fbx",       "kingdom"),
                (ExtraDir + "/AE_Shield_03.fbx",                "ae"),
                (ExtraDir + "/VK_Shield_04.fbx",                "vk"),
                (MultiCivImportSetup.BaseDir + "/Vikings/SM_Prop_Shield_Decor_01.fbx", "vk"),
                (MultiCivImportSetup.BaseDir + "/Vikings/SM_Prop_Shield_Decor_02.fbx", "vk"),
            };
            foreach (var (p, pack) in heroShields)
            {
                string nm = "NW_" + Path.GetFileNameWithoutExtension(p);
                list.Add(new NormalizeSpec(p, nm, NormalizedItemKind.Shield, materialPath: PackMat(pack)));
            }

            // 3. Quivers (extraBacks 1..2)
            list.Add(new NormalizeSpec(MultiCivImportSetup.BaseDir + "/Kingdom/SM_Prop_Quiver_01.fbx", "NW_SM_Prop_Quiver_01", NormalizedItemKind.Quiver, materialPath: KingdomMatPath));
            list.Add(new NormalizeSpec(MultiCivImportSetup.BaseDir + "/Kingdom/SM_Prop_Quiver_02.fbx", "NW_SM_Prop_Quiver_02", NormalizedItemKind.Quiver, materialPath: KingdomMatPath));

            // 4. Dedicated normalized soldier weapons/shield (used by T1/T2/T3/Boss/Archer prefabs)
            list.Add(new NormalizeSpec(GenDir + "/SM_Wep_Axe_01.asset", "NW_T1_SM_Wep_Axe_01", NormalizedItemKind.Melee, gripRatio: 0.16f, materialPath: "Assets/Resources/Soldiers/Humanoid/Mat_PolygonFantasyKingdom_Texture_02_A.mat"));
            list.Add(new NormalizeSpec(KingdomModels + "/SM_Wep_Sword_08.fbx", "NW_T2_Shield_Sword", NormalizedItemKind.Melee, gripRatio: 0.16f, scale: 0.88f, materialPath: KingdomMatPath));
            list.Add(new NormalizeSpec(GenDir + "/SM_Wep_Shield_01.asset", "NW_T2_SM_Wep_Shield_01", NormalizedItemKind.Shield, gripRatio: 0.52f, extraOffset: new Vector3(0f, 0f, 0.032f), scale: 0.78f, materialPath: GenKingdomMatPath));
            list.Add(new NormalizeSpec(GenDir + "/SM_Wep_Halberd_01.asset", "NW_SM_Wep_Halberd_01", NormalizedItemKind.Polearm, gripRatio: 0.34f, extraEuler: new Vector3(0f, 90f, 0f), scale: 1.05f, materialPath: GenKingdomMatPath));

            return list;
        }

        private static GameObject BuildNormalizedPrefab(NormalizeSpec spec)
        {
            var srcObj = AssetDatabase.LoadAssetAtPath<GameObject>(spec.SourcePath);
            var srcMesh = srcObj == null ? AssetDatabase.LoadAssetAtPath<Mesh>(spec.SourcePath) : null;
            if (srcObj == null && srcMesh == null)
            {
                Debug.LogWarning($"[WeaponNormalizer] Missing source asset: {spec.SourcePath}");
                return null;
            }

            // Apply declarative config override if defined
            float gripRatio = spec.GripRatio;
            Vector3 extraEuler = spec.ExtraEuler;
            Vector3 extraOffset = spec.ExtraOffset;
            float scale = spec.Scale;
            if (WeaponNormalizeConfig.Overrides.TryGetValue(spec.OutputName, out var ov))
            {
                if (ov.GripRatio >= 0f) gripRatio = ov.GripRatio;
                if (ov.ExtraEuler != Vector3.zero) extraEuler = ov.ExtraEuler;
                if (ov.ExtraOffset != Vector3.zero) extraOffset = ov.ExtraOffset;
                scale = ov.Scale;
            }
            if (gripRatio < 0f)
            {
                gripRatio = spec.Kind switch
                {
                    NormalizedItemKind.Polearm => 0.36f,
                    NormalizedItemKind.Bow => 0.50f,
                    NormalizedItemKind.Crossbow => 0.28f,
                    NormalizedItemKind.Shield => 0.54f,
                    NormalizedItemKind.Quiver => 0.50f,
                    _ => 0.16f
                };
            }

            Material mat = !string.IsNullOrEmpty(spec.MaterialPath)
                ? AssetDatabase.LoadAssetAtPath<Material>(spec.MaterialPath)
                : null;
            if (mat != null && (mat.shader == null || mat.shader.name == "Hidden/InternalErrorShader"))
                mat = AssetDatabase.LoadAssetAtPath<Material>(HeroMatPath);

            var root = new GameObject(spec.OutputName);
            GameObject model;
            if (srcObj != null)
            {
                model = (GameObject)PrefabUtility.InstantiatePrefab(srcObj, root.transform);
                model.name = "Model";
            }
            else
            {
                model = new GameObject("Model");
                model.transform.SetParent(root.transform, false);
                model.AddComponent<MeshFilter>().sharedMesh = srcMesh;
                model.AddComponent<MeshRenderer>();
            }
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            model.transform.localScale = Vector3.one * scale;

            foreach (var r in model.GetComponentsInChildren<Renderer>(true))
            {
                if (mat != null) r.sharedMaterial = mat;
                r.enabled = true;
                r.gameObject.SetActive(true);
            }

            // Compute combined mesh bounds in Model's local space (unrotated) to locate exact grip point
            Bounds localBounds = ComputeLocalBounds(model, out bool hasBounds);
            if (hasBounds)
            {
                Vector3 gripLocal = Vector3.zero;
                switch (spec.Kind)
                {
                    case NormalizedItemKind.Shield:
                        // Align rear inner face center (slightly above geometric center for kite shields) to (0,0,0)
                        gripLocal = new Vector3(
                            localBounds.center.x,
                            localBounds.center.y + Mathf.Max(0f, localBounds.size.y * 0.04f),
                            localBounds.min.z - 0.005f);
                        break;
                    case NormalizedItemKind.Crossbow:
                        gripLocal = new Vector3(
                            localBounds.center.x,
                            localBounds.center.y,
                            localBounds.min.z + localBounds.size.z * gripRatio);
                        break;
                    case NormalizedItemKind.Quiver:
                        gripLocal = localBounds.center;
                        break;
                    default:
                        // Melee / Polearm / Bow: longest axis is Y; grip at gripRatio from bottom
                        gripLocal = new Vector3(
                            localBounds.center.x,
                            localBounds.min.y + localBounds.size.y * gripRatio,
                            localBounds.center.z);
                        break;
                }

                Quaternion rot = Quaternion.Euler(extraEuler);
                model.transform.localRotation = rot;
                model.transform.localPosition = -(rot * (gripLocal * scale)) + extraOffset;
            }
            else
            {
                model.transform.localRotation = Quaternion.Euler(extraEuler);
                model.transform.localPosition = extraOffset;
            }

            string outPath = GetPrefabPath(spec.OutputName);
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, outPath);
            UnityEngine.Object.DestroyImmediate(root);
            return saved;
        }

        private static Bounds ComputeLocalBounds(GameObject model, out bool hasBounds)
        {
            hasBounds = false;
            Bounds combined = new Bounds(Vector3.zero, Vector3.zero);
            Matrix4x4 invRoot = model.transform.worldToLocalMatrix;
            foreach (var mf in model.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null) continue;
                Bounds mb = mf.sharedMesh.bounds;
                Matrix4x4 m = invRoot * mf.transform.localToWorldMatrix;
                for (int sx = -1; sx <= 1; sx += 2)
                for (int sy = -1; sy <= 1; sy += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                {
                    Vector3 corner = mb.center + Vector3.Scale(mb.extents, new Vector3(sx, sy, sz));
                    Vector3 lp = m.MultiplyPoint3x4(corner);
                    if (!hasBounds) { combined = new Bounds(lp, Vector3.zero); hasBounds = true; }
                    else combined.Encapsulate(lp);
                }
            }
            return combined;
        }

        /// <summary>Returns canonical output names for ModularHero weapons[0..31], shields[0..9], extraBacks[0..1].</summary>
        public static string[] HeroWeaponNames() => BuildAllSpecs().Take(32).Select(s => s.OutputName).ToArray();
        public static string[] HeroShieldNames() => BuildAllSpecs().Skip(32).Take(10).Select(s => s.OutputName).ToArray();
        public static string[] HeroQuiverNames() => BuildAllSpecs().Skip(42).Take(2).Select(s => s.OutputName).ToArray();
    }
}
