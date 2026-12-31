using System;
using System.IO;
using System.Linq;
using RiverMarch.Battle;
using RiverMarch.Campaign;
using UnityEditor;
using UnityEngine;

namespace RiverMarch.Editor
{
    /// <summary>
    /// Offscreen 3D icon baker producing crisp transparent-background 160x160 Sprite PNGs
    /// for Bannerlord-style visual inventory grids (weapons, shields, hero gear, spoils, trade goods, warhorse).
    /// Uses dual-pass black + white background difference matting for razor-clean anti-aliased alpha.
    /// </summary>
    public static class ItemIconBakerSetup
    {
        public const string OutDir = "Assets/Resources/ItemIcons";
        private const string KingdomModels = "Assets/ThirdParty/Synty/Packs/PolygonFantasyKingdom/Models";
        private const string KingdomMatPath = "Assets/ThirdParty/Synty/ModularHero/ExtraWeapons/KingdomWeapons_URP.mat";
        private const string HeroPrefabPath = "Assets/Resources/ModularHero/CustomHero.prefab";
        private const string HorsePrefabPath = "Assets/Resources/HorsePro/ProWarHorse.prefab";
        private static readonly Vector3 StageOrigin = new(1400f, 620f, 1400f);

        [MenuItem("RiverMarch/UI/Bake All 3D Item Icons")]
        public static void BakeAll()
        {
            Directory.CreateDirectory(OutDir);
            Material kingdomMat = AssetDatabase.LoadAssetAtPath<Material>(KingdomMatPath);
            GameObject heroPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(HeroPrefabPath);
            GameObject horsePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(HorsePrefabPath);

            int baked = 0;

            // 1. Spoils (6) + Trade Goods (4) using real PolygonFantasyKingdom 3D props
            var propJobs = new (string outName, string fbxPath, Vector3 rot, float zoom)[]
            {
                ("spoil_0", KingdomModels + "/SM_Item_Wood_01.fbx",                new Vector3(18f, -38f, -14f), 1.08f), // 木材
                ("spoil_1", KingdomModels + "/SM_Item_Book_01.fbx",                new Vector3(24f, -32f, -8f),  1.10f), // 兵书
                ("spoil_2", KingdomModels + "/SM_Item_Plant_01.fbx",               new Vector3(14f, -26f, 0f),   1.08f), // 草药
                ("spoil_3", KingdomModels + "/SM_Item_Bread_01.fbx",               new Vector3(22f, -35f, -6f),  1.10f), // 干粮
                ("spoil_4", KingdomModels + "/SM_Item_Ingot_Iron_01.fbx",          new Vector3(22f, -40f, 0f),   1.12f), // 青铜/精铁
                ("spoil_5", KingdomModels + "/SM_Item_Gem_01.fbx",                 new Vector3(16f, -30f, -18f), 1.08f), // 玉璧/宝石

                ("good_0",  KingdomModels + "/SM_Prop_Bag_Explorer_01.fbx",        new Vector3(14f, -28f, 0f),   1.08f), // 蜀绢/丝织袋
                ("good_1",  KingdomModels + "/SM_Item_Tea_Pot_01.fbx",             new Vector3(14f, -36f, 0f),   1.10f), // 春茶/茶壶
                ("good_2",  KingdomModels + "/SM_Item_Crate_01.fbx",               new Vector3(18f, -35f, 0f),   1.10f), // 海盐/盐箱
                ("good_3",  KingdomModels + "/SM_Item_Ingot_Gold_01.fbx",          new Vector3(22f, -40f, 0f),   1.12f), // 精铁/金锭

                // Campaign Gear (12) — distinct real 3D silhouettes matching each slot & tier!
                ("gear_0",  KingdomModels + "/SM_Item_Coat_Hanger_01.fbx",         new Vector3(12f, -22f, 0f),   1.06f), // 布衣
                ("gear_1",  "Assets/ThirdParty/Synty/MultiCiv/AncientEmpire/SM_Chr_Attach_Helmet_03.fbx", new Vector3(12f, -30f, 0f), 1.12f), // 鳞甲/军盔
                ("gear_2",  "Assets/ThirdParty/Synty/MultiCiv/AncientEmpire/SM_Chr_Attach_Helmet_08.fbx", new Vector3(10f, -30f, 0f), 1.12f), // 披风重甲
                ("gear_3",  KingdomModels + "/SM_Item_Feather_01.fbx",             new Vector3(12f, -20f, -35f), 1.08f), // 草鞋/轻行
                ("gear_4",  KingdomModels + "/SM_Item_Horseshoe_01.fbx",           new Vector3(16f, -28f, -24f), 1.12f), // 疾行靴
                ("gear_5",  KingdomModels + "/SM_Item_Bracelet_01.fbx",            new Vector3(22f, -30f, 0f),   1.10f), // 绑腿
                ("gear_6",  KingdomModels + "/SM_Prop_Bag_Explorer_01.fbx",        new Vector3(12f, -30f, 0f),   1.08f), // 布鞍
                ("gear_7",  KingdomModels + "/SM_Item_Horseshoe_01.fbx",           new Vector3(18f, -35f, 18f),  1.10f), // 精鞍
                ("gear_8",  KingdomModels + "/SM_Prop_Chest_01.fbx",               new Vector3(16f, -34f, 0f),   1.10f), // 驮箱
                ("gear_9",  KingdomModels + "/SM_Item_Pouch_01.fbx",                 new Vector3(16f, -24f, 0f),    1.10f), // 平安结/香囊符袋
                ("gear_10", KingdomModels + "/SM_Item_Wargames_Piece_01.fbx",        new Vector3(16f, -28f, 0f),    1.12f), // 行商印/令牌印章
                ("gear_11", KingdomModels + "/SM_Item_Bracelet_02.fbx",              new Vector3(24f, -32f, -10f),  1.10f), // 白玉环
            };

            Material mcAeMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/ThirdParty/Synty/MultiCiv/Generated/MC_AncientEmpire_URP.mat");

            foreach (var job in propJobs)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(job.fbxPath);
                if (prefab == null) { Debug.LogWarning("[ItemIconBaker] Missing " + job.fbxPath); continue; }
                Material useMat = job.fbxPath.Contains("AncientEmpire") ? (mcAeMat ?? kingdomMat) : kingdomMat;
                if (RenderTransparentIcon(prefab, useMat, null, Color.white, job.rot, job.zoom, Path.Combine(OutDir, job.outName + ".png"), 160))
                    baked++;
            }

            // 2. Hero modular weapons (32) + shields (10) from CustomHero.prefab
            if (heroPrefab != null)
            {
                var app = heroPrefab.GetComponent<ModularHeroAppearance>();
                if (app != null)
                {
                    Material heroMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/ThirdParty/Synty/ModularHero/ModularHero_URP.mat");
                    Texture2D heroPal = app.palettes != null && app.palettes.Length > 0 ? app.palettes[0] : null;

                    if (app.weapons != null)
                    {
                        for (int i = 0; i < app.weapons.Length; i++)
                        {
                            var wp = app.weapons[i];
                            if (wp == null) continue;
                            Material ov = app.GetWeaponMaterial(i + 1);
                            bool isBow = (i + 1) == 19;
                            bool isXbow = (i + 1) == 20;
                            Vector3 rot = isXbow ? new Vector3(28f, -38f, -14f)
                                        : (isBow ? new Vector3(10f, -34f, -24f) : new Vector3(12f, -28f, -42f));
                            if (RenderTransparentIcon(wp, ov ?? heroMat, ov != null ? null : heroPal, Color.white, rot, 1.08f, Path.Combine(OutDir, $"wep_{i + 1}.png"), 160))
                                baked++;
                        }
                    }

                    if (app.shields != null)
                    {
                        for (int i = 0; i < app.shields.Length; i++)
                        {
                            var sp = app.shields[i];
                            if (sp == null) continue;
                            Material ov = app.GetShieldMaterial(i + 1);
                            // Rotate +180 on Y so shield front emblems/bosses face the camera (not back straps!)
                            Vector3 rot = new(10f, 156f, 0f);
                            if (RenderTransparentIcon(sp, ov ?? heroMat, ov != null ? null : heroPal, Color.white, rot, 1.08f, Path.Combine(OutDir, $"shd_{i + 1}.png"), 160))
                                baked++;
                        }
                    }

                    // Upgrade armor gear_0..2 to actual ModularHero armor torsos if available
                    if (TryBakeHeroArmorParts(heroPrefab, heroMat, heroPal, ref baked)) { }

                    // MultiCiv extra helmets / crowns (helm_ext_1..11) + quivers (back_ext_1..2)
                    if (app.extraHelms != null)
                    {
                        for (int i = 0; i < app.extraHelms.Length; i++)
                        {
                            var hp = app.extraHelms[i];
                            if (hp == null) continue;
                            Material ov = app.extraHelmMaterials != null && i < app.extraHelmMaterials.Length ? app.extraHelmMaterials[i] : null;
                            if (RenderTransparentIcon(hp, ov ?? heroMat, ov != null ? null : heroPal, Color.white,
                                new Vector3(12f, 152f, 0f), 1.10f, Path.Combine(OutDir, $"helm_ext_{i + 1}.png"), 128))
                                baked++;
                        }
                    }
                    if (app.extraBacks != null)
                    {
                        for (int i = 0; i < app.extraBacks.Length; i++)
                        {
                            var bp = app.extraBacks[i];
                            if (bp == null) continue;
                            Material ov = app.extraBackMaterials != null && i < app.extraBackMaterials.Length ? app.extraBackMaterials[i] : null;
                            if (RenderTransparentIcon(bp, ov ?? heroMat, ov != null ? null : heroPal, Color.white,
                                new Vector3(12f, 24f, -20f), 1.10f, Path.Combine(OutDir, $"back_ext_{i + 1}.png"), 128))
                                baked++;
                        }
                    }

                    // Bake EquipmentCatalog tier armor icons (armor_t1..t5, armor_sp) + modular part icons
                    BakeCatalogArmors(heroPrefab, heroMat, heroPal, ref baked);
                    BakeModularPartIcons(heroPrefab, heroMat, heroPal, ref baked);
                }
            }

            // 3. Real 3D icons for ALL 15 catalog mounts (SyntyWarHorse coats + PolyArt armor/horn/wings) + 5 horse barding tiers!
            BakeAllMountAndBardingIcons(ref baked);

            AssetDatabase.Refresh();
            foreach (string png in Directory.GetFiles(OutDir, "*.png"))
            {
                string ap = png.Replace('\\', '/');
                var imp = AssetImporter.GetAtPath(ap) as TextureImporter;
                if (imp == null) continue;
                bool dirty = false;
                if (imp.textureType != TextureImporterType.Sprite) { imp.textureType = TextureImporterType.Sprite; dirty = true; }
                if (imp.spriteImportMode != SpriteImportMode.Single) { imp.spriteImportMode = SpriteImportMode.Single; dirty = true; }
                if (!imp.alphaIsTransparency) { imp.alphaIsTransparency = true; dirty = true; }
                if (imp.mipmapEnabled) { imp.mipmapEnabled = false; dirty = true; }
                if (imp.maxTextureSize != 256) { imp.maxTextureSize = 256; dirty = true; }
                if (dirty) imp.SaveAndReimport();
            }

            AssetDatabase.SaveAssets();
            Debug.Log($"[ItemIconBaker] Baked {baked} transparent 3D item icons into {OutDir}.");
        }

        private static bool TryBakeHeroArmorParts(GameObject heroPrefab, Material heroMat, Texture2D heroPal, ref int baked)
        {
            var root = new GameObject("__ArmorBake");
            root.transform.position = StageOrigin;
            var inst = UnityEngine.Object.Instantiate(heroPrefab, root.transform);
            inst.transform.localPosition = Vector3.zero;
            inst.transform.localRotation = Quaternion.identity;

            // Bake gear_0..2 directly from LabGearVisualMap.ArmorTorsoIndices so icons match in-battle hero 1:1!
            var allSmrs = inst.GetComponentsInChildren<SkinnedMeshRenderer>(true).OrderBy(s => s.name, StringComparer.Ordinal).ToArray();
            var torsoSmrs = allSmrs.Where(r => r.name.Contains("Chr_Torso_Male")).ToArray();
            bool any = false;
            for (int t = 0; t < LabGearVisualMap.ArmorTorsoIndices.Length && torsoSmrs.Length > 0; t++)
            {
                foreach (var smr in allSmrs)
                {
                    smr.enabled = false;
                    smr.gameObject.SetActive(false);
                }
                int ti = Mathf.Clamp(LabGearVisualMap.ArmorTorsoIndices[t], 0, torsoSmrs.Length - 1);
                SkinnedMeshRenderer match = torsoSmrs[ti];
                if (match == null || match.sharedMesh == null) continue;

                // Bake clean static snapshot of the torso mesh so bounds & angle are exact
                var snap = new Mesh();
                match.BakeMesh(snap);
                var proxy = new GameObject("ArmorProxy");
                proxy.transform.SetParent(root.transform, false);
                proxy.transform.position = StageOrigin;
                proxy.AddComponent<MeshFilter>().sharedMesh = snap;
                var mr = proxy.AddComponent<MeshRenderer>();
                mr.sharedMaterial = heroMat;
                Color tint = t == 2 ? new Color(0.96f, 0.86f, 0.68f) : (t == 1 ? new Color(0.84f, 0.88f, 0.94f) : new Color(0.76f, 0.86f, 0.80f));
                if (RenderTransparentIcon(proxy, heroMat, heroPal, tint,
                        new Vector3(10f, 162f, 0f), 1.12f, Path.Combine(OutDir, $"gear_{t}.png"), 160))
                {
                    baked++;
                    any = true;
                }
                UnityEngine.Object.DestroyImmediate(proxy);
                UnityEngine.Object.DestroyImmediate(snap);
            }

            // Upgrade LabMenu boots/legs (gear_3..5) from LabGearVisualMap.BootLegIndices (exact 1:1 match!)
            var legL = allSmrs.Where(r => r.name.Contains("Chr_LegLeft_Male")).ToArray();
            var legR = allSmrs.Where(r => r.name.Contains("Chr_LegRight_Male")).ToArray();
            int[] bootIndices = LabGearVisualMap.BootLegIndices;
            for (int b = 0; b < 3 && legL.Length > 0 && legR.Length > 0; b++)
            {
                int li = Mathf.Clamp(bootIndices[b], 0, Mathf.Min(legL.Length, legR.Length) - 1);
                var combo = new GameObject("BootCombo");
                combo.transform.SetParent(root.transform, false);
                combo.transform.position = StageOrigin;
                var m1 = new Mesh(); legL[li].BakeMesh(m1);
                var m2 = new Mesh(); legR[li].BakeMesh(m2);
                var p1 = new GameObject("L"); p1.transform.SetParent(combo.transform, false); p1.AddComponent<MeshFilter>().sharedMesh = m1; p1.AddComponent<MeshRenderer>().sharedMaterial = heroMat;
                var p2 = new GameObject("R"); p2.transform.SetParent(combo.transform, false); p2.AddComponent<MeshFilter>().sharedMesh = m2; p2.AddComponent<MeshRenderer>().sharedMaterial = heroMat;
                if (RenderTransparentIcon(combo, heroMat, heroPal, new Color(0.92f, 0.89f, 0.84f),
                        new Vector3(12f, 152f, 0f), 1.12f, Path.Combine(OutDir, $"gear_{3 + b}.png"), 160))
                {
                    baked++;
                    any = true;
                }
                UnityEngine.Object.DestroyImmediate(combo);
                UnityEngine.Object.DestroyImmediate(m1);
                UnityEngine.Object.DestroyImmediate(m2);
            }

            UnityEngine.Object.DestroyImmediate(root);
            return any;
        }

        [MenuItem("RiverMarch/UI/Bake Missing Mount, Barding & Part Icons")]
        public static void BakeMountsAndMissingPartsOnly()
        {
            Directory.CreateDirectory(OutDir);
            int baked = 0;
            BakeAllMountAndBardingIcons(ref baked);

            GameObject heroPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(HeroPrefabPath);
            if (heroPrefab != null)
            {
                Material heroMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/ThirdParty/Synty/ModularHero/ModularHero_URP.mat");
                var app = heroPrefab.GetComponent<ModularHeroAppearance>();
                Texture2D heroPal = app != null && app.palettes != null && app.palettes.Length > 0 ? app.palettes[0] : null;
                TryBakeHeroArmorParts(heroPrefab, heroMat, heroPal, ref baked);
                BakeModularPartIcons(heroPrefab, heroMat, heroPal, ref baked);
            }

            AssetDatabase.Refresh();
            foreach (string png in Directory.GetFiles(OutDir, "*.png"))
            {
                string ap = png.Replace('\\', '/');
                var imp = AssetImporter.GetAtPath(ap) as TextureImporter;
                if (imp == null) continue;
                bool dirty = false;
                if (imp.textureType != TextureImporterType.Sprite) { imp.textureType = TextureImporterType.Sprite; dirty = true; }
                if (imp.spriteImportMode != SpriteImportMode.Single) { imp.spriteImportMode = SpriteImportMode.Single; dirty = true; }
                if (!imp.alphaIsTransparency) { imp.alphaIsTransparency = true; dirty = true; }
                if (imp.mipmapEnabled) { imp.mipmapEnabled = false; dirty = true; }
                if (imp.maxTextureSize != 256) { imp.maxTextureSize = 256; dirty = true; }
                if (dirty) imp.SaveAndReimport();
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[ItemIconBaker] BakeMountsAndMissingPartsOnly baked {baked} crisp 3D icons into {OutDir}.");
        }

        private static void BakeAllMountAndBardingIcons(ref int baked)
        {
            MountVisualCatalog.ClearCache();
            var cat = MountVisualCatalog.Load();
            GameObject fallbackHorse = AssetDatabase.LoadAssetAtPath<GameObject>(HorsePrefabPath);

            // Default horse icon
            if (fallbackHorse != null)
            {
                var defMt = EquipmentCatalog.FindMount("mount_t1");
                if (RenderMountIcon(cat != null ? cat.ResolveHorsePrefab(defMt) : fallbackHorse, defMt, 0,
                        Path.Combine(OutDir, "mount_horse.png"), 160))
                    baked++;
            }

            // All 15 catalog mounts using their ACTUAL model (SyntyWarHorse coats vs PolyArt armor/horn/wings!)
            for (int i = 0; i < EquipmentCatalog.Mounts.Length; i++)
            {
                var mt = EquipmentCatalog.Mounts[i];
                if (!mt.IsMounted) continue;
                GameObject pf = cat != null ? cat.ResolveHorsePrefab(mt) : fallbackHorse;
                if (pf == null) continue;
                if (RenderMountIcon(pf, mt, mt.DefaultHorseArmor, Path.Combine(OutDir, mt.Id + ".png"), 144))
                    baked++;
            }

            // 5 horse barding tier icons (barding_1..5) + upgrade LabMenu gear_6..8 to real 3D tack/barding icons!
            var previewMount = EquipmentCatalog.FindMount("mount_t4");
            for (int tier = 1; tier <= 5; tier++)
            {
                if (fallbackHorse == null) break;
                if (RenderMountIcon(fallbackHorse, previewMount, tier, Path.Combine(OutDir, $"barding_{tier}.png"), 144))
                    baked++;
            }
            if (fallbackHorse != null)
            {
                // Avoid armorTier=0/mount_t1 cyan rump glitch on PolyArt Tex2: use clean mount_t4 bay coat with tiers 1/3/5!
                RenderMountIcon(fallbackHorse, EquipmentCatalog.FindMount("mount_t4"), 1, Path.Combine(OutDir, "gear_6.png"), 160);
                RenderMountIcon(fallbackHorse, EquipmentCatalog.FindMount("mount_t4"), 3, Path.Combine(OutDir, "gear_7.png"), 160);
                RenderMountIcon(fallbackHorse, EquipmentCatalog.FindMount("mount_t5"), 5, Path.Combine(OutDir, "gear_8.png"), 160);
                baked += 3;
            }
        }

        [MenuItem("RiverMarch/UI/Bake Lab 3D Gear Icons")]
        public static void BakeLab3DGearIcons()
        {
            Directory.CreateDirectory(OutDir);
            int baked = 0;

            Material kingdomMat = AssetDatabase.LoadAssetAtPath<Material>(KingdomMatPath);
            // 1. Re-bake gear_9..11 tokens (no cross/nut/stick/caliper!) + stirrup_0..2 + bridle_0..2
            (string outName, string fbxPath, Vector3 rot, float zoom, Color tint)[] labProps =
            {
                ("gear_9",    KingdomModels + "/SM_Item_Pouch_01.fbx",          new Vector3(16f, -24f, 0f),   1.10f, new Color(0.95f, 0.72f, 0.56f)), // 平安结/香囊
                ("gear_10",   KingdomModels + "/SM_Item_Wargames_Piece_01.fbx", new Vector3(16f, -28f, 0f),   1.12f, new Color(1.00f, 0.84f, 0.44f)), // 行商印/令牌印章
                ("gear_11",   KingdomModels + "/SM_Item_Bracelet_02.fbx",       new Vector3(24f, -32f, -10f), 1.10f, new Color(0.70f, 0.94f, 0.84f)), // 白玉环
                ("stirrup_0", KingdomModels + "/SM_Item_Bracelet_01.fbx",       new Vector3(20f, -28f, 0f),   1.08f, new Color(0.90f, 0.80f, 0.62f)), // 布镫
                ("stirrup_1", KingdomModels + "/SM_Item_Horseshoe_01.fbx",      new Vector3(18f, -28f, -18f), 1.10f, new Color(0.86f, 0.62f, 0.36f)), // 木芯镫
                ("stirrup_2", KingdomModels + "/SM_Item_Horseshoe_01.fbx",      new Vector3(18f, -28f, -18f), 1.10f, new Color(0.82f, 0.88f, 0.98f)), // 精铁镫
                ("bridle_0",  KingdomModels + "/SM_Item_Bracelet_03.fbx",       new Vector3(22f, -28f, 0f),   1.08f, new Color(0.92f, 0.84f, 0.66f)), // 麻缰
                ("bridle_1",  KingdomModels + "/SM_Item_Bracelet_04.fbx",       new Vector3(22f, -28f, 0f),   1.08f, new Color(0.72f, 0.46f, 0.28f)), // 皮缰
                ("bridle_2",  KingdomModels + "/SM_Item_Bracelet_05.fbx",       new Vector3(22f, -28f, 0f),   1.08f, new Color(1.00f, 0.82f, 0.38f)), // 铜饰缰
            };
            foreach (var job in labProps)
            {
                var pf = AssetDatabase.LoadAssetAtPath<GameObject>(job.fbxPath);
                if (pf == null) { Debug.LogWarning("[ItemIconBaker] Missing " + job.fbxPath); continue; }
                if (RenderTransparentIcon(pf, kingdomMat, null, job.tint, job.rot, job.zoom, Path.Combine(OutDir, job.outName + ".png"), 160))
                    baked++;
            }

            // 2. Re-bake gear_0..5 from LabGearVisualMap so icons match in-battle hero 1:1
            GameObject heroPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(HeroPrefabPath);
            if (heroPrefab != null)
            {
                Material heroMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/ThirdParty/Synty/ModularHero/ModularHero_URP.mat");
                var app = heroPrefab.GetComponent<ModularHeroAppearance>();
                Texture2D heroPal = app != null && app.palettes != null && app.palettes.Length > 0 ? app.palettes[0] : null;
                TryBakeHeroArmorParts(heroPrefab, heroMat, heroPal, ref baked);
            }

            // 3. Re-bake gear_6..8 (saddle/tack) cleanly with armor tiers 1/3/5
            GameObject fallbackHorse = AssetDatabase.LoadAssetAtPath<GameObject>(HorsePrefabPath);
            if (fallbackHorse != null)
            {
                RenderMountIcon(fallbackHorse, EquipmentCatalog.FindMount("mount_t4"), 1, Path.Combine(OutDir, "gear_6.png"), 160);
                RenderMountIcon(fallbackHorse, EquipmentCatalog.FindMount("mount_t4"), 3, Path.Combine(OutDir, "gear_7.png"), 160);
                RenderMountIcon(fallbackHorse, EquipmentCatalog.FindMount("mount_t5"), 5, Path.Combine(OutDir, "gear_8.png"), 160);
                baked += 3;
            }

            AssetDatabase.Refresh();
            foreach (string png in Directory.GetFiles(OutDir, "*.png"))
            {
                string ap = png.Replace('\\', '/');
                var imp = AssetImporter.GetAtPath(ap) as TextureImporter;
                if (imp == null) continue;
                bool dirty = false;
                if (imp.textureType != TextureImporterType.Sprite) { imp.textureType = TextureImporterType.Sprite; dirty = true; }
                if (imp.spriteImportMode != SpriteImportMode.Single) { imp.spriteImportMode = SpriteImportMode.Single; dirty = true; }
                if (!imp.alphaIsTransparency) { imp.alphaIsTransparency = true; dirty = true; }
                if (imp.mipmapEnabled) { imp.mipmapEnabled = false; dirty = true; }
                if (imp.maxTextureSize != 256) { imp.maxTextureSize = 256; dirty = true; }
                if (dirty) imp.SaveAndReimport();
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[ItemIconBaker] BakeLab3DGearIcons baked {baked} Lab 3D gear icons into {OutDir}.");
        }

        private static bool RenderMountIcon(GameObject horsePrefab, EquipMountDef mt, int armorTier, string outPng, int size)
        {
            if (horsePrefab == null) return false;
            var root = new GameObject("__MountIconStage");
            root.transform.position = StageOrigin;

            var inst = UnityEngine.Object.Instantiate(horsePrefab, root.transform);
            inst.transform.localPosition = Vector3.zero;
            inst.transform.localRotation = Quaternion.Euler(0f, 128f, 0f);
            inst.transform.localScale = Vector3.one;

            var hv = inst.GetComponent<WarHorseVisual>() ?? inst.AddComponent<WarHorseVisual>();
            hv.Init(null, crowdMount: false);
            hv.ApplyMountAppearance(mt, armorTier, null);

            var anim = inst.GetComponentInChildren<Animator>(true);
            if (anim != null && anim.runtimeAnimatorController != null)
            {
                anim.Play("idle", 0, 0f);
                anim.Update(0.05f);
            }

            Bounds bounds = default;
            bool hasBounds = false;
            foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
            {
                if (!r.gameObject.activeInHierarchy || !r.enabled) continue;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                if (!hasBounds) { bounds = r.bounds; hasBounds = true; }
                else bounds.Encapsulate(r.bounds);
            }
            if (!hasBounds) { UnityEngine.Object.DestroyImmediate(root); return false; }

            const int renderSize = 256;
            var camGo = new GameObject("Cam");
            camGo.transform.SetParent(root.transform, false);
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.fieldOfView = 28f;
            cam.allowHDR = false;
            float radius = Mathf.Max(0.2f, bounds.extents.magnitude);
            float dist = radius / Mathf.Sin(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * 1.10f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 40f;
            cam.transform.position = bounds.center + new Vector3(0f, radius * 0.14f, -dist);
            cam.transform.LookAt(bounds.center + Vector3.up * 0.06f);

            AddDirLight(root.transform, new Color(1.0f, 0.95f, 0.86f), 1.45f, Quaternion.Euler(30f, -34f, 0f));
            AddDirLight(root.transform, new Color(0.70f, 0.84f, 1.0f), 0.58f, Quaternion.Euler(16f, 148f, 0f));

            bool ok = CaptureDifferenceMatte(cam, renderSize, size, outPng);
            UnityEngine.Object.DestroyImmediate(root);
            return ok;
        }

        private static bool CaptureDifferenceMatte(Camera cam, int renderSize, int size, string outPng)
        {
            var rtBlack = RenderTexture.GetTemporary(renderSize, renderSize, 16, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var rtWhite = RenderTexture.GetTemporary(renderSize, renderSize, 16, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var prev = RenderTexture.active;

            cam.backgroundColor = Color.black;
            cam.targetTexture = rtBlack;
            cam.Render();
            var tBlack = new Texture2D(renderSize, renderSize, TextureFormat.RGB24, false);
            RenderTexture.active = rtBlack;
            tBlack.ReadPixels(new Rect(0, 0, renderSize, renderSize), 0, 0);
            tBlack.Apply();

            cam.backgroundColor = Color.white;
            cam.targetTexture = rtWhite;
            cam.Render();
            var tWhite = new Texture2D(renderSize, renderSize, TextureFormat.RGB24, false);
            RenderTexture.active = rtWhite;
            tWhite.ReadPixels(new Rect(0, 0, renderSize, renderSize), 0, 0);
            tWhite.Apply();

            cam.targetTexture = null;
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rtBlack);
            RenderTexture.ReleaseTemporary(rtWhite);

            var pb = tBlack.GetPixels();
            var pw = tWhite.GetPixels();
            var outPx = new Color[pb.Length];
            int minX = renderSize, maxX = -1, minY = renderSize, maxY = -1;
            for (int y = 0; y < renderSize; y++)
            {
                for (int x = 0; x < renderSize; x++)
                {
                    int i = y * renderSize + x;
                    float diff = ((pw[i].r - pb[i].r) + (pw[i].g - pb[i].g) + (pw[i].b - pb[i].b)) / 3f;
                    float a = Mathf.Clamp01(1f - diff);
                    if (a < 0.03f) outPx[i] = new Color(0f, 0f, 0f, 0f);
                    else
                    {
                        outPx[i] = new Color(Mathf.Clamp01(pb[i].r / a), Mathf.Clamp01(pb[i].g / a), Mathf.Clamp01(pb[i].b / a), a);
                        if (x < minX) minX = x; if (x > maxX) maxX = x;
                        if (y < minY) minY = y; if (y > maxY) maxY = y;
                    }
                }
            }
            var rawTex = new Texture2D(renderSize, renderSize, TextureFormat.RGBA32, false);
            rawTex.SetPixels(outPx);
            rawTex.Apply();
            var finalTex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var clear = new Color[size * size];
            if (maxX >= minX && maxY >= minY)
            {
                float span = Mathf.Max(maxX - minX + 1, maxY - minY + 1) * 1.18f;
                float cx = (minX + maxX) * 0.5f;
                float cy = (minY + maxY) * 0.5f;
                for (int y = 0; y < size; y++)
                {
                    float sy = cy + ((y + 0.5f) / size - 0.5f) * span;
                    for (int x = 0; x < size; x++)
                    {
                        float sx = cx + ((x + 0.5f) / size - 0.5f) * span;
                        float u = sx / renderSize, v = sy / renderSize;
                        clear[y * size + x] = (u >= 0f && u <= 1f && v >= 0f && v <= 1f) ? rawTex.GetPixelBilinear(u, v) : Color.clear;
                    }
                }
            }
            finalTex.SetPixels(clear);
            finalTex.Apply();
            File.WriteAllBytes(outPng, finalTex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tBlack);
            UnityEngine.Object.DestroyImmediate(tWhite);
            UnityEngine.Object.DestroyImmediate(rawTex);
            UnityEngine.Object.DestroyImmediate(finalTex);
            return maxX >= minX;
        }

        private static void BakeCatalogArmors(GameObject heroPrefab, Material heroMat, Texture2D heroPal, ref int baked)
        {
            var root = new GameObject("__CatalogArmorBake");
            root.transform.position = StageOrigin;
            var inst = UnityEngine.Object.Instantiate(heroPrefab, root.transform);
            inst.transform.localPosition = Vector3.zero;
            inst.transform.localRotation = Quaternion.identity;

            var smrs = inst.GetComponentsInChildren<SkinnedMeshRenderer>(true).OrderBy(s => s.name, StringComparer.Ordinal).ToArray();
            // Hide source hero renderers completely so only the isolated proxy meshes appear in icons!
            foreach (var s in smrs) { s.enabled = false; s.gameObject.SetActive(false); }
            var helmets = smrs.Where(r => r.name.Contains("Chr_Helmet_") || r.name.Contains("Chr_HeadCoverings_")).ToArray();
            var torsos = smrs.Where(r => r.name.Contains("Chr_Torso_Male")).ToArray();
            var shL = smrs.Where(r => r.name.Contains("Chr_ShoulderAttachLeft_")).ToArray();
            var shR = smrs.Where(r => r.name.Contains("Chr_ShoulderAttachRight_")).ToArray();

            for (int i = 0; i < EquipmentCatalog.Armors.Length; i++)
            {
                var ar = EquipmentCatalog.Armors[i];
                var combo = new GameObject("ArmorCombo");
                combo.transform.SetParent(root.transform, false);
                combo.transform.position = StageOrigin;
                var temps = new System.Collections.Generic.List<Mesh>();

                void AddPart(SkinnedMeshRenderer src)
                {
                    if (src == null || src.sharedMesh == null) return;
                    var m = new Mesh();
                    src.BakeMesh(m);
                    temps.Add(m);
                    var go = new GameObject(src.name);
                    go.transform.SetParent(combo.transform, false);
                    go.transform.localPosition = Vector3.zero;
                    go.transform.localRotation = Quaternion.identity;
                    go.transform.localScale = Vector3.one;
                    go.AddComponent<MeshFilter>().sharedMesh = m;
                    go.AddComponent<MeshRenderer>().sharedMaterial = heroMat;
                }

                if (torsos.Length > 0) AddPart(torsos[ar.TorsoVisual % torsos.Length]);
                if (ar.HelmetVisual > 0 && helmets.Length > 0) AddPart(helmets[(ar.HelmetVisual - 1) % helmets.Length]);
                if (ar.ShoulderVisual > 0 && shL.Length > 0 && shR.Length > 0)
                {
                    AddPart(shL[(ar.ShoulderVisual - 1) % shL.Length]);
                    AddPart(shR[(ar.ShoulderVisual - 1) % shR.Length]);
                }

                Color tierTint = ar.Tier == ItemTier.Special ? new Color(0.98f, 0.84f, 0.62f)
                               : ar.Tier == ItemTier.T5 ? new Color(0.96f, 0.88f, 0.72f)
                               : new Color(0.92f, 0.89f, 0.84f);
                if (RenderTransparentIcon(combo, heroMat, heroPal, tierTint, new Vector3(10f, 162f, 0f), 1.12f, Path.Combine(OutDir, ar.Id + ".png"), 128))
                    baked++;

                UnityEngine.Object.DestroyImmediate(combo);
                for (int m = 0; m < temps.Count; m++) UnityEngine.Object.DestroyImmediate(temps[m]);
            }

            UnityEngine.Object.DestroyImmediate(root);
        }

        private static void BakeModularPartIcons(GameObject heroPrefab, Material heroMat, Texture2D heroPal, ref int baked)
        {
            var root = new GameObject("__PartIconBake");
            root.transform.position = StageOrigin;
            var inst = UnityEngine.Object.Instantiate(heroPrefab, root.transform);
            inst.transform.localPosition = Vector3.zero;
            inst.transform.localRotation = Quaternion.identity;

            // Exact same Ordinal sorting as ModularHeroAppearance.EnsureIndexed() so indices match 1:1!
            var smrs = inst.GetComponentsInChildren<SkinnedMeshRenderer>(true).OrderBy(s => s.name, StringComparer.Ordinal).ToArray();
            // Hide source hero renderers completely so only the isolated proxy meshes appear in icons!
            foreach (var s in smrs) { s.enabled = false; s.gameObject.SetActive(false); }
            var helmets = smrs.Where(r => r.name.Contains("Chr_Helmet_") || r.name.Contains("Chr_HeadCoverings_")).ToArray();
            var torsos = smrs.Where(r => r.name.Contains("Chr_Torso_Male")).ToArray();
            var shL = smrs.Where(r => r.name.Contains("Chr_ShoulderAttachLeft_")).ToArray();
            var shR = smrs.Where(r => r.name.Contains("Chr_ShoulderAttachRight_")).ToArray();
            var legL = smrs.Where(r => r.name.Contains("Chr_LegLeft_Male")).ToArray();
            var legR = smrs.Where(r => r.name.Contains("Chr_LegRight_Male")).ToArray();
            var armUL = smrs.Where(r => r.name.Contains("Chr_ArmUpperLeft_Male")).ToArray();
            var armUR = smrs.Where(r => r.name.Contains("Chr_ArmUpperRight_Male")).ToArray();
            var armLL = smrs.Where(r => r.name.Contains("Chr_ArmLowerLeft_Male")).ToArray();
            var armLR = smrs.Where(r => r.name.Contains("Chr_ArmLowerRight_Male")).ToArray();
            var handL = smrs.Where(r => r.name.Contains("Chr_HandLeft_Male")).ToArray();
            var handR = smrs.Where(r => r.name.Contains("Chr_HandRight_Male")).ToArray();
            var hips = smrs.Where(r => r.name.Contains("Chr_Hips_Male")).ToArray();
            var backs = smrs.Where(r => r.name.Contains("Chr_BackAttachment_")).ToArray();

            int localBaked = 0;
            void BakeSingle(SkinnedMeshRenderer smr, string key, Vector3 rot)
            {
                if (smr == null || smr.sharedMesh == null) return;
                var snap = new Mesh();
                smr.BakeMesh(snap);
                var proxy = new GameObject("P");
                proxy.transform.SetParent(root.transform, false);
                proxy.transform.position = StageOrigin;
                proxy.AddComponent<MeshFilter>().sharedMesh = snap;
                proxy.AddComponent<MeshRenderer>().sharedMaterial = heroMat;
                if (RenderTransparentIcon(proxy, heroMat, heroPal, new Color(0.92f, 0.89f, 0.84f), rot, 1.12f, Path.Combine(OutDir, key + ".png"), 128))
                    localBaked++;
                UnityEngine.Object.DestroyImmediate(proxy);
                UnityEngine.Object.DestroyImmediate(snap);
            }

            void BakePair(SkinnedMeshRenderer a, SkinnedMeshRenderer b, string key, Vector3 rot)
            {
                if (a == null || a.sharedMesh == null || b == null || b.sharedMesh == null) return;
                var combo = new GameObject("Pair");
                combo.transform.SetParent(root.transform, false);
                combo.transform.position = StageOrigin;
                var m1 = new Mesh(); a.BakeMesh(m1);
                var m2 = new Mesh(); b.BakeMesh(m2);
                var p1 = new GameObject("A"); p1.transform.SetParent(combo.transform, false); p1.AddComponent<MeshFilter>().sharedMesh = m1; p1.AddComponent<MeshRenderer>().sharedMaterial = heroMat;
                var p2 = new GameObject("B"); p2.transform.SetParent(combo.transform, false); p2.AddComponent<MeshFilter>().sharedMesh = m2; p2.AddComponent<MeshRenderer>().sharedMaterial = heroMat;
                if (RenderTransparentIcon(combo, heroMat, heroPal, new Color(0.92f, 0.89f, 0.84f), rot, 1.12f, Path.Combine(OutDir, key + ".png"), 128))
                    localBaked++;
                UnityEngine.Object.DestroyImmediate(combo);
                UnityEngine.Object.DestroyImmediate(m1);
                UnityEngine.Object.DestroyImmediate(m2);
            }

            for (int i = 0; i < helmets.Length; i++) BakeSingle(helmets[i], $"part_helm_{i + 1}", new Vector3(10f, 162f, 0f));
            for (int i = 0; i < torsos.Length; i++) BakeSingle(torsos[i], $"part_torso_{i}", new Vector3(10f, 162f, 0f));
            for (int i = 0; i < Mathf.Min(shL.Length, shR.Length); i++) BakePair(shL[i], shR[i], $"part_shld_{i + 1}", new Vector3(14f, 162f, 0f));
            for (int i = 0; i < Mathf.Min(legL.Length, legR.Length); i++) BakePair(legL[i], legR[i], $"part_leg_{i}", new Vector3(10f, 162f, 0f));
            for (int i = 0; i < Mathf.Min(armUL.Length, armUR.Length); i++) BakePair(armUL[i], armUR[i], $"part_armU_{i}", new Vector3(12f, 162f, 0f));
            for (int i = 0; i < Mathf.Min(armLL.Length, armLR.Length); i++) BakePair(armLL[i], armLR[i], $"part_armL_{i}", new Vector3(12f, 162f, 0f));
            for (int i = 0; i < Mathf.Min(handL.Length, handR.Length); i++) BakePair(handL[i], handR[i], $"part_hand_{i}", new Vector3(12f, 162f, 0f));
            for (int i = 0; i < hips.Length; i++) BakeSingle(hips[i], $"part_hips_{i}", new Vector3(10f, 162f, 0f));
            for (int i = 0; i < backs.Length; i++) BakeSingle(backs[i], $"part_back_{i + 1}", new Vector3(8f, 22f, 0f));

            baked += localBaked;
            UnityEngine.Object.DestroyImmediate(root);
        }

        private static bool RenderTransparentIcon(
            GameObject prefab, Material mat, Texture2D palette, Color tint,
            Vector3 eulerRot, float zoomFactor, string outPng, int size)
        {
            var root = new GameObject("__IconBakeStage");
            root.transform.position = StageOrigin;

            var inst = UnityEngine.Object.Instantiate(prefab, root.transform);
            inst.transform.localPosition = Vector3.zero;
            inst.transform.localRotation = Quaternion.Euler(eulerRot);
            inst.transform.localScale = Vector3.one;

            var mpb = new MaterialPropertyBlock();
            Bounds bounds = default;
            bool hasBounds = false;
            foreach (var r in inst.GetComponentsInChildren<Renderer>(true))
            {
                if (mat != null) r.sharedMaterial = mat;
                r.enabled = true;
                r.gameObject.SetActive(true);
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mpb.Clear();
                if (palette != null) mpb.SetTexture("_BaseMap", palette);
                if (tint != Color.white) mpb.SetColor("_BaseColor", tint);
                if (palette != null || tint != Color.white) r.SetPropertyBlock(mpb);
                if (!hasBounds) { bounds = r.bounds; hasBounds = true; }
                else bounds.Encapsulate(r.bounds);
            }
            if (!hasBounds)
            {
                UnityEngine.Object.DestroyImmediate(root);
                return false;
            }

            float radius = Mathf.Max(0.005f, bounds.extents.magnitude);
            Vector3 center = bounds.center;
            string iconKey = Path.GetFileNameWithoutExtension(outPng);
            if (iconKey.StartsWith("wep_11") || iconKey.StartsWith("wep_12") || iconKey.StartsWith("wep_13") ||
                iconKey.StartsWith("wep_14") || iconKey.StartsWith("wep_29") || iconKey.StartsWith("wep_30") || iconKey.StartsWith("wep_31"))
            {
                Debug.Log($"[ItemIconBaker] {iconKey} boundsSize={bounds.size} center={center} scale={inst.transform.lossyScale}");
            }

            // Oversample at 256px for silky edges, then auto-crop to tight opaque silhouette & resample to 160px
            const int renderSize = 256;
            var camGo = new GameObject("Cam");
            camGo.transform.SetParent(root.transform, false);
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.fieldOfView = 28f;
            cam.allowHDR = false;
            float dist = radius / Mathf.Sin(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * zoomFactor;
            cam.nearClipPlane = Mathf.Max(0.005f, dist * 0.05f);
            cam.farClipPlane = Mathf.Max(60f, dist * 4f);
            cam.transform.position = center + new Vector3(0f, radius * 0.06f, -dist);
            cam.transform.LookAt(center);

            // Balanced 3-point warm key + cool rim + subtle fill (prevents blown-out ivory cloth/ceramics)
            AddDirLight(root.transform, new Color(1.0f, 0.94f, 0.84f), 1.48f, Quaternion.Euler(28f, -34f, 0f));
            AddDirLight(root.transform, new Color(0.58f, 0.78f, 0.88f), 0.72f, Quaternion.Euler(14f, 148f, 0f));
            AddDirLight(root.transform, new Color(0.90f, 0.84f, 0.76f), 0.35f, Quaternion.Euler(-12f, 20f, 0f));

            var rtBlack = RenderTexture.GetTemporary(renderSize, renderSize, 16, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var rtWhite = RenderTexture.GetTemporary(renderSize, renderSize, 16, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var prev = RenderTexture.active;

            // Pass 1: black background
            cam.backgroundColor = Color.black;
            cam.targetTexture = rtBlack;
            cam.Render();
            var tBlack = new Texture2D(renderSize, renderSize, TextureFormat.RGB24, false);
            RenderTexture.active = rtBlack;
            tBlack.ReadPixels(new Rect(0, 0, renderSize, renderSize), 0, 0);
            tBlack.Apply();

            // Pass 2: white background (exact difference matting gives silky transparent alpha!)
            cam.backgroundColor = Color.white;
            cam.targetTexture = rtWhite;
            cam.Render();
            var tWhite = new Texture2D(renderSize, renderSize, TextureFormat.RGB24, false);
            RenderTexture.active = rtWhite;
            tWhite.ReadPixels(new Rect(0, 0, renderSize, renderSize), 0, 0);
            tWhite.Apply();

            cam.targetTexture = null;
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rtBlack);
            RenderTexture.ReleaseTemporary(rtWhite);

            var pb = tBlack.GetPixels();
            var pw = tWhite.GetPixels();
            var outPx = new Color[pb.Length];
            int minX = renderSize, maxX = -1, minY = renderSize, maxY = -1;
            for (int y = 0; y < renderSize; y++)
            {
                for (int x = 0; x < renderSize; x++)
                {
                    int i = y * renderSize + x;
                    float diff = ((pw[i].r - pb[i].r) + (pw[i].g - pb[i].g) + (pw[i].b - pb[i].b)) / 3f;
                    float a = Mathf.Clamp01(1f - diff);
                    if (a < 0.03f)
                    {
                        outPx[i] = new Color(0f, 0f, 0f, 0f);
                    }
                    else
                    {
                        float r = Mathf.Clamp01(pb[i].r / a);
                        float g = Mathf.Clamp01(pb[i].g / a);
                        float b = Mathf.Clamp01(pb[i].b / a);
                        outPx[i] = new Color(r, g, b, a);
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
                }
            }

            var rawTex = new Texture2D(renderSize, renderSize, TextureFormat.RGBA32, false);
            rawTex.SetPixels(outPx);
            rawTex.Apply();

            // Tight square auto-frame centered with ~11% breathing margin so rings, gems, crossbows & spears look crisp & uniform
            var finalTex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var clear = new Color[size * size];
            if (maxX >= minX && maxY >= minY)
            {
                int bw = maxX - minX + 1;
                int bh = maxY - minY + 1;
                float span = Mathf.Max(bw, bh) * 1.24f; // 11% margin each side
                float cx = (minX + maxX) * 0.5f;
                float cy = (minY + maxY) * 0.5f;
                for (int y = 0; y < size; y++)
                {
                    float sy = cy + ((y + 0.5f) / size - 0.5f) * span;
                    for (int x = 0; x < size; x++)
                    {
                        float sx = cx + ((x + 0.5f) / size - 0.5f) * span;
                        float u = sx / renderSize;
                        float v = sy / renderSize;
                        clear[y * size + x] = (u >= 0f && u <= 1f && v >= 0f && v <= 1f)
                            ? rawTex.GetPixelBilinear(u, v)
                            : new Color(0f, 0f, 0f, 0f);
                    }
                }
            }
            else
            {
                Debug.LogWarning($"[ItemIconBaker] Empty silhouette rendered for {iconKey} (bounds={bounds.size}, mat={mat?.name})!");
            }

            finalTex.SetPixels(clear);
            finalTex.Apply();
            File.WriteAllBytes(outPng, finalTex.EncodeToPNG());

            UnityEngine.Object.DestroyImmediate(tBlack);
            UnityEngine.Object.DestroyImmediate(tWhite);
            UnityEngine.Object.DestroyImmediate(rawTex);
            UnityEngine.Object.DestroyImmediate(finalTex);
            UnityEngine.Object.DestroyImmediate(root);
            return true;
        }

        private static void AddDirLight(Transform parent, Color col, float intensity, Quaternion rot)
        {
            var go = new GameObject("Light");
            go.transform.SetParent(parent, false);
            var l = go.AddComponent<Light>();
            l.type = LightType.Directional;
            l.color = col;
            l.intensity = intensity;
            l.shadows = LightShadows.None;
            go.transform.rotation = rot;
        }
    }
}
