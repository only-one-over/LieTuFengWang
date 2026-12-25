using System.IO;
using System.Linq;
using RiverMarch.Battle;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RiverMarch.Editor
{
    public static class ModularHeroForgeSetup
    {
        private const string BaseDir = "Assets/ThirdParty/Synty/ModularHero";
        private const string HeroFbx = BaseDir + "/ModularCharacters.fbx";
        private const string ScenePath = "Assets/Scenes/CharacterForge.unity";
        private const string MatPath = BaseDir + "/ModularHero_URP.mat";

        private static readonly string[] PaletteFiles =
        {
            "PolygonFantasyHero_Texture_01_A.png",
            "PolygonFantasyHero_Texture_01_B.png",
            "PolygonFantasyHero_Texture_01_C.png",
            "PolygonFantasyHero_Texture_02_A.png",
            "PolygonFantasyHero_Texture_02_B.png",
            "PolygonFantasyHero_Texture_02_C.png",
            "PolygonFantasyHero_Texture_03_A.png",
            "PolygonFantasyHero_Texture_03_B.png",
            "PolygonFantasyHero_Texture_03_C.png",
            "PolygonFantasyHero_Texture_04_A.png",
            "PolygonFantasyHero_Texture_04_B.png",
            "PolygonFantasyHero_Texture_04_C.png",
        };

        private const string ExtraDir = BaseDir + "/ExtraWeapons";
        private const string KingdomModels = "Assets/ThirdParty/Synty/Packs/PolygonFantasyKingdom/Models";
        private const string RivalsModels = "Assets/ThirdParty/Synty/Packs/PolygonFantasyRivals/Models";

        // packTag: "hero", "kingdom", "samurai", "ae" (Ancient Empire), "vk" (Vikings), "rivals" (Special Boss)
        private static readonly (string path, string label, string pack)[] WeaponDefs =
        {
            (BaseDir + "/SM_Wep_Sword_01.fbx",              "王国长剑",     "hero"),    // 1
            (BaseDir + "/SM_Wep_Sword_Large_01.fbx",        "重刃大剑",     "hero"),    // 2
            (BaseDir + "/SM_Wep_Joust_01.fbx",              "骑士骑枪",     "hero"),    // 3
            (BaseDir + "/SM_Wep_Joust_02.fbx",              "制式长矛",     "hero"),    // 4
            (BaseDir + "/SM_Wep_Axe_01.fbx",                "长柄战斧",     "hero"),    // 5
            (BaseDir + "/SM_Wep_Mace_01.fbx",               "单手重锤",     "hero"),    // 6
            (KingdomModels + "/SM_Wep_Sword_03.fbx",        "环首战刀",     "kingdom"), // 7
            (KingdomModels + "/SM_Wep_Sword_08.fbx",        "精钢阔剑",     "kingdom"), // 8
            (KingdomModels + "/SM_Wep_Sword_14.fbx",        "禁军玄剑",     "kingdom"), // 9
            (KingdomModels + "/SM_Wep_Sword_18.fbx",        "古王圣剑",     "kingdom"), // 10
            (ExtraDir + "/SM_Wep_Odachi_01.fbx",            "东境野太刀",   "samurai"), // 11
            (ExtraDir + "/SM_Wep_Naginata_01.fbx",          "青龙薙刀",     "samurai"), // 12
            (ExtraDir + "/SM_Wep_Naginata_02.fbx",          "朱漆薙刀",     "samurai"), // 13
            (ExtraDir + "/SM_Wep_JuMonjiYari_01.fbx",       "十文字画戟",   "samurai"), // 14
            (KingdomModels + "/SM_Wep_Spear_06.fbx",        "玄铁长枪",     "kingdom"), // 15
            (KingdomModels + "/SM_Wep_Spear_11.fbx",        "龙胆重矛",     "kingdom"), // 16
            (KingdomModels + "/SM_Wep_Axe_05.fbx",          "开山战斧",     "kingdom"), // 17
            (KingdomModels + "/SM_Wep_Axe_10.fbx",          "玄铁巨斧",     "kingdom"), // 18
            (KingdomModels + "/SM_Prop_Bow_01.fbx",         "桑木长弓",     "kingdom"), // 19
            (KingdomModels + "/SM_Prop_Crossbow_01.fbx",    "精铁强弩",     "kingdom"), // 20
            (ExtraDir + "/AE_Sword_02.fbx",                 "帝国短剑",     "ae"),      // 21
            (ExtraDir + "/AE_Spear_02.fbx",                 "帝国长矛",     "ae"),      // 22
            (ExtraDir + "/AE_Axe_02.fbx",                   "帝国战斧",     "ae"),      // 23
            (ExtraDir + "/VK_LargeAxe_01.fbx",              "维京巨斧",     "vk"),      // 24
            (ExtraDir + "/VK_HammerLarge_01.fbx",           "北境战锤",     "vk"),      // 25
            (RivalsModels + "/SM_Wep_AncientWarrior_01.fbx","古战神刃",     "rivals"),  // 26
            (RivalsModels + "/SM_Wep_Slayer_01.fbx",        "弑神巨刃",     "rivals"),  // 27
            (RivalsModels + "/SM_Wep_EvilGod_01.fbx",       "魔神重戟",     "rivals"),  // 28
            (MultiCivImportSetup.BaseDir + "/Samurai/SM_Wep_BoStaff_01.fbx",   "东境长棍", "mc_samurai"), // 29
            (MultiCivImportSetup.BaseDir + "/Samurai/SM_Wep_Ninjato_01.fbx",   "东境忍刀", "mc_samurai"), // 30
            (MultiCivImportSetup.BaseDir + "/Samurai/SM_Wep_Tanto_01.fbx",     "东境短刀", "mc_samurai"), // 31
            (MultiCivImportSetup.BaseDir + "/Vikings/SM_Wep_Horn_01.fbx",      "维京战号", "mc_vikings"), // 32
        };

        private static readonly (string path, string label, string pack)[] ShieldDefs =
        {
            (BaseDir + "/SM_Wep_Shield_01.fbx",             "鸢盾",         "hero"),    // 1
            (BaseDir + "/SM_Wep_Shield_Long_01.fbx",        "长鸢盾",       "hero"),    // 2
            (KingdomModels + "/SM_Wep_Shield_02.fbx",       "圆木盾",       "kingdom"), // 3
            (KingdomModels + "/SM_Wep_Shield_05.fbx",       "铁缘方盾",     "kingdom"), // 4
            (KingdomModels + "/SM_Wep_Shield_08.fbx",       "玄铁重盾",     "kingdom"), // 5
            (KingdomModels + "/SM_Wep_Shield_10.fbx",       "盘龙金盾",     "kingdom"), // 6
            (ExtraDir + "/AE_Shield_03.fbx",                "帝国圆盾",     "ae"),      // 7
            (ExtraDir + "/VK_Shield_04.fbx",                "北境圆盾",     "vk"),      // 8
            (MultiCivImportSetup.BaseDir + "/Vikings/SM_Prop_Shield_Decor_01.fbx", "北境彩绘盾", "mc_vikings"), // 9
            (MultiCivImportSetup.BaseDir + "/Vikings/SM_Prop_Shield_Decor_02.fbx", "北境战纹盾", "mc_vikings"), // 10
        };

        private static readonly (string path, string label, string pack)[] ExtraHelmDefs =
        {
            (MultiCivImportSetup.BaseDir + "/AncientEmpire/SM_Chr_Attach_Helmet_01.fbx", "帝国羽盔1", "mc_ae"),
            (MultiCivImportSetup.BaseDir + "/AncientEmpire/SM_Chr_Attach_Helmet_02.fbx", "帝国羽盔2", "mc_ae"),
            (MultiCivImportSetup.BaseDir + "/AncientEmpire/SM_Chr_Attach_Helmet_03.fbx", "帝国军盔3", "mc_ae"),
            (MultiCivImportSetup.BaseDir + "/AncientEmpire/SM_Chr_Attach_Helmet_04.fbx", "帝国军盔4", "mc_ae"),
            (MultiCivImportSetup.BaseDir + "/AncientEmpire/SM_Chr_Attach_Helmet_05.fbx", "帝国百夫盔", "mc_ae"),
            (MultiCivImportSetup.BaseDir + "/AncientEmpire/SM_Chr_Attach_Helmet_06.fbx", "帝国重盔6", "mc_ae"),
            (MultiCivImportSetup.BaseDir + "/AncientEmpire/SM_Chr_Attach_Helmet_07.fbx", "帝国重盔7", "mc_ae"),
            (MultiCivImportSetup.BaseDir + "/AncientEmpire/SM_Chr_Attach_Helmet_08.fbx", "帝国统帅盔", "mc_ae"),
            (MultiCivImportSetup.BaseDir + "/AncientEmpire/SM_Chr_Attach_Crown_Leaf_01.fbx", "月桂皇冠", "mc_ae"),
            (MultiCivImportSetup.BaseDir + "/Kingdom/SM_Chr_Attach_King_Crown_01.fbx",   "王国金冠", "mc_kingdom"),
            (MultiCivImportSetup.BaseDir + "/Kingdom/SM_Chr_Attach_Queen_Crown_01.fbx",  "王后冠冕", "mc_kingdom"),
        };

        private static readonly (string path, string label, string pack)[] ExtraBackDefs =
        {
            (MultiCivImportSetup.BaseDir + "/Kingdom/SM_Prop_Quiver_01.fbx", "皮制箭袋1", "mc_kingdom"),
            (MultiCivImportSetup.BaseDir + "/Kingdom/SM_Prop_Quiver_02.fbx", "军用箭袋2", "mc_kingdom"),
        };

        private static Material CreateOrUpdateAtlasMat(string matPath, string texPath)
        {
            Shader sh = Shader.Find("RiverMarch/URP_ForgeHero") ?? Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var m = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (m == null)
            {
                m = new Material(sh) { enableInstancing = false };
                AssetDatabase.CreateAsset(m, matPath);
            }
            else
            {
                m.shader = sh;
                m.enableInstancing = false;
            }
            var t = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            if (t != null)
            {
                if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", t);
                else m.mainTexture = t;
            }
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", Color.white);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.28f);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0.08f);
            EditorUtility.SetDirty(m);
            return m;
        }

        [MenuItem("RiverMarch/Character Forge/Build & Open")]
        public static void BuildAndOpen()
        {
            BuildScene();
            if (!Application.isPlaying)
                EditorSceneManager.OpenScene(ScenePath);
        }

        /// <summary>
        /// Bakes QuiverSocket onto Spine_03 using character-root orthogonal axes and cm-to-m bone scale
        /// compensation, so normalized quiver prefabs mount at pure (0,0,0) / identity / (1,1,1) at runtime.
        /// </summary>
        public static void BakeQuiverSocket(GameObject heroRoot)
        {
            if (heroRoot == null) return;
            var anim = heroRoot.GetComponentInChildren<Animator>(true);
            Transform spine = anim != null && anim.isHuman
                ? (anim.GetBoneTransform(HumanBodyBones.UpperChest) ?? anim.GetBoneTransform(HumanBodyBones.Chest) ?? anim.GetBoneTransform(HumanBodyBones.Spine))
                : null;
            if (spine == null)
            {
                foreach (var t in heroRoot.GetComponentsInChildren<Transform>(true))
                    if (t.name is "Spine_03" or "Spine_02" or "Chest") { spine = t; break; }
            }
            if (spine == null)
            {
                Debug.LogWarning("[ModularHeroForgeSetup] Could not find Spine bone for QuiverSocket.");
                return;
            }
            Transform qs = spine.Find("QuiverSocket");
            if (qs == null)
            {
                var go = new GameObject("QuiverSocket");
                go.transform.SetParent(spine, false);
                qs = go.transform;
            }
            Vector3 anchor = spine.position
                - heroRoot.transform.forward * 0.17f
                + heroRoot.transform.right * 0.015f
                - heroRoot.transform.up * 0.045f;
            Quaternion rot = heroRoot.transform.rotation * Quaternion.Euler(0f, 0f, -26f);
            qs.SetPositionAndRotation(anchor, rot);
            float boneScale = heroRoot.transform.InverseTransformVector(spine.TransformVector(Vector3.right)).magnitude;
            float inv = 1f / Mathf.Max(0.0005f, boneScale);
            qs.localScale = Vector3.one * inv;
        }

        [MenuItem("RiverMarch/Animations/Bind Normalized Gear & QuiverSocket to CustomHero")]
        public static void BindNormalizedToCustomHeroPrefab()
        {
            const string prefabPath = "Assets/Resources/ModularHero/CustomHero.prefab";
            GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                var ap = root.GetComponent<ModularHeroAppearance>();
                if (ap == null) { Debug.LogError("[ModularHeroForgeSetup] ModularHeroAppearance missing on CustomHero.prefab"); return; }
                BakeQuiverSocket(root);
                ap.weapons = WeaponNormalizer.HeroWeaponNames().Select(n => WeaponNormalizer.LoadNormalized(n)).ToArray();
                ap.shields = WeaponNormalizer.HeroShieldNames().Select(n => WeaponNormalizer.LoadNormalized(n)).ToArray();
                ap.extraBacks = WeaponNormalizer.HeroQuiverNames().Select(n => WeaponNormalizer.LoadNormalized(n)).ToArray();
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                Debug.Log($"[ModularHeroForgeSetup] Bound normalized prefabs + QuiverSocket to {prefabPath} (wep={ap.weapons.Length}, shd={ap.shields.Length}, bck={ap.extraBacks.Length})");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        public static void BuildScene()
        {
            if (!File.Exists(HeroFbx))
            {
                Debug.LogWarning("[ModularHeroForgeSetup] Missing " + HeroFbx + " — run Tools/Studio/stage_modular_hero.py first.");
                return;
            }

            // Configure ModularCharacters.fbx as Humanoid with explicit Synty bone map (auto-map leaves human[] empty!)
            var importer = AssetImporter.GetAtPath(HeroFbx) as ModelImporter;
            if (importer != null)
            {
                bool hasHumanMap = importer.humanDescription.human != null && importer.humanDescription.human.Length >= 15;
                if (importer.animationType != ModelImporterAnimationType.Human || !hasHumanMap)
                {
                    importer.animationType = ModelImporterAnimationType.Human;
                    importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                    var hd = importer.humanDescription;
                    hd.human = BuildSyntyHumanMap();
                    importer.humanDescription = hd;
                    importer.SaveAndReimport();
                    Debug.Log($"[ModularHeroForgeSetup] Reimported {HeroFbx} with explicit {hd.human.Length}-bone Humanoid map.");
                }
            }

            // Load palettes & create clean URP/Lit material (enableInstancing = false per Unity 6.7 Iron Law)
            var palettes = PaletteFiles
                .Select(f => AssetDatabase.LoadAssetAtPath<Texture2D>(BaseDir + "/" + f))
                .Where(t => t != null)
                .ToArray();

            Shader heroSh = Shader.Find("RiverMarch/URP_ForgeHero") ?? Shader.Find("Universal Render Pipeline/Lit");
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(MatPath);
            if (mat == null)
            {
                mat = new Material(heroSh);
                AssetDatabase.CreateAsset(mat, MatPath);
            }
            else if (mat.shader != heroSh)
            {
                mat.shader = heroSh;
            }
            mat.enableInstancing = false;
            mat.SetFloat("_Smoothness", 0.30f);
            mat.SetFloat("_Metallic", 0.14f);
            if (mat.HasProperty("_RimStrength")) mat.SetFloat("_RimStrength", 0.34f);
            if (palettes.Length > 0) mat.SetTexture("_BaseMap", palettes[0]);
            EditorUtility.SetDirty(mat);

            // Create dramatic Bannerlord-style armory scene
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.20f, 0.19f, 0.18f);
            RenderSettings.ambientEquatorColor = new Color(0.14f, 0.12f, 0.10f);
            RenderSettings.ambientGroundColor = new Color(0.06f, 0.05f, 0.04f);

            // Stone turntable pedestal
            var pedestal = new GameObject("TurntablePedestal").transform;
            var dais = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            dais.name = "StoneDais";
            dais.transform.SetParent(pedestal, false);
            dais.transform.localPosition = new Vector3(0f, -0.09f, 0f);
            dais.transform.localScale = new Vector3(1.55f, 0.09f, 1.55f);
            var daisMat = new Material(Shader.Find("Universal Render Pipeline/Lit")) { enableInstancing = false };
            daisMat.SetColor("_BaseColor", new Color(0.14f, 0.12f, 0.10f));
            daisMat.SetFloat("_Smoothness", 0.24f);
            string daisMatPath = BaseDir + "/ForgeDais_URP.mat";
            if (AssetDatabase.LoadAssetAtPath<Material>(daisMatPath) == null)
                AssetDatabase.CreateAsset(daisMat, daisMatPath);
            else
                daisMat = AssetDatabase.LoadAssetAtPath<Material>(daisMatPath);
            dais.GetComponent<Renderer>().sharedMaterial = daisMat;

            // Instantiate modular hero
            var heroPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(HeroFbx);
            var heroGo = (GameObject)PrefabUtility.InstantiatePrefab(heroPrefab, pedestal);
            heroGo.name = "ModularHero";
            heroGo.transform.localPosition = Vector3.zero;
            heroGo.transform.localRotation = Quaternion.identity;

            foreach (var r in heroGo.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                r.sharedMaterial = mat;

            // Build an explicit, valid Humanoid Avatar directly from ModularCharacters' fresh T-pose skeleton
            // and bind the matched Mixamo Sword-and-Shield WeaponMoves.controller (eliminates ShenHeng Generic 12cm hip drop!)
            var anim = heroGo.GetComponent<Animator>();
            if (anim == null) anim = heroGo.AddComponent<Animator>();
            const string avatarPath = BaseDir + "/ModularHero_Avatar.asset";
            Avatar humanAvatar = BuildAndSaveSyntyAvatar(heroGo, avatarPath);
            RuntimeAnimatorController weaponCtrl = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(CuratedAnimsSetup.CtrlPath)
                ?? CuratedAnimsSetup.BuildController();
            if (humanAvatar != null && humanAvatar.isValid && humanAvatar.isHuman && weaponCtrl != null)
            {
                anim.avatar = humanAvatar;
                anim.runtimeAnimatorController = weaponCtrl;
                anim.applyRootMotion = false;
                anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                Debug.Log($"[ModularHeroForgeSetup] Bound Humanoid avatar '{humanAvatar.name}' (valid={humanAvatar.isValid}, isHuman={humanAvatar.isHuman}) -> WeaponMoves.controller");
            }
            else
            {
                Debug.LogWarning($"[ModularHeroForgeSetup] Humanoid bind failed (avatar={humanAvatar != null}, valid={humanAvatar?.isValid}, isHuman={humanAvatar?.isHuman}, ctrl={weaponCtrl != null}); falling back.");
                var syntyCtrl = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>("Assets/ThirdParty/Synty/Generated/ShenHeng.overrideController");
                if (syntyCtrl != null)
                {
                    anim.avatar = null;
                    anim.runtimeAnimatorController = syntyCtrl;
                    anim.applyRootMotion = false;
                    anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                }
            }

            MultiCivImportSetup.BuildAllPrefabs();
            Material mcAeMat = MultiCivImportSetup.GetOrCreatePackMat("AncientEmpire");
            Material mcSamuraiMat = MultiCivImportSetup.GetOrCreatePackMat("Samurai");
            Material mcVikingsMat = MultiCivImportSetup.GetOrCreatePackMat("Vikings");
            Material mcKingdomMat = MultiCivImportSetup.GetOrCreatePackMat("Kingdom");

            Material kingdomMat = CreateOrUpdateAtlasMat(ExtraDir + "/KingdomWeapons_URP.mat", ExtraDir + "/PolygonFantasyKingdom_Texture_01_A.png");
            Material samuraiMat = CreateOrUpdateAtlasMat(ExtraDir + "/SamuraiWeapons_URP.mat", ExtraDir + "/PolygonSamurai_Tex_01.png");
            Material aeMat = CreateOrUpdateAtlasMat(ExtraDir + "/AncientEmpireWeapons_URP.mat", ExtraDir + "/PolygonAncientWorlds_Texture_01_A.png");
            Material vkMat = CreateOrUpdateAtlasMat(ExtraDir + "/VikingsWeapons_URP.mat", ExtraDir + "/Vikings_Texture_01.png");
            Material rivalsMat = CreateOrUpdateAtlasMat(ExtraDir + "/FantasyRivalsWeapons_URP.mat", "Assets/ThirdParty/Synty/Packs/PolygonFantasyRivals/Textures/FantasyRivals_Texture_01_A.png");
            Material PickMat(string pack) => pack switch
            {
                "kingdom" => kingdomMat,
                "samurai" => samuraiMat,
                "ae" => aeMat,
                "vk" => vkMat,
                "rivals" => rivalsMat,
                "mc_ae" => mcAeMat,
                "mc_samurai" => mcSamuraiMat,
                "mc_vikings" => mcVikingsMat,
                "mc_kingdom" => mcKingdomMat,
                _ => null
            };

            var appearance = heroGo.AddComponent<ModularHeroAppearance>();
            appearance.palettes = palettes;
            appearance.weapons = WeaponNormalizer.HeroWeaponNames().Select(n => WeaponNormalizer.LoadNormalized(n)).ToArray();
            appearance.weaponNames = WeaponDefs.Select(w => w.label).ToArray();
            appearance.weaponMaterials = WeaponDefs.Select(w => PickMat(w.pack)).ToArray();
            appearance.shields = WeaponNormalizer.HeroShieldNames().Select(n => WeaponNormalizer.LoadNormalized(n)).ToArray();
            appearance.shieldNames = ShieldDefs.Select(s => s.label).ToArray();
            appearance.shieldMaterials = ShieldDefs.Select(s => PickMat(s.pack)).ToArray();
            appearance.extraHelms = ExtraHelmDefs.Select(h => AssetDatabase.LoadAssetAtPath<GameObject>(h.path)).ToArray();
            appearance.extraHelmNames = ExtraHelmDefs.Select(h => h.label).ToArray();
            appearance.extraHelmMaterials = ExtraHelmDefs.Select(h => PickMat(h.pack)).ToArray();
            appearance.extraBacks = WeaponNormalizer.HeroQuiverNames().Select(n => WeaponNormalizer.LoadNormalized(n)).ToArray();
            appearance.extraBackNames = ExtraBackDefs.Select(b => b.label).ToArray();
            appearance.extraBackMaterials = ExtraBackDefs.Select(b => PickMat(b.pack)).ToArray();
            BakeQuiverSocket(heroGo);
            appearance.Apply(new ModularHeroRecipe());
            appearance.EnsureIdlePose();

            // Save reusable CustomHero prefab into Resources so battles spawn the player's own sculpted hero!
            const string resDir = "Assets/Resources/ModularHero";
            Directory.CreateDirectory(resDir);
            string prefabPath = resDir + "/CustomHero.prefab";
            var tempCopy = Object.Instantiate(heroGo);
            tempCopy.name = "CustomHero";
            PrefabUtility.SaveAsPrefabAsset(tempCopy, prefabPath);
            Object.DestroyImmediate(tempCopy);

            // Dramatic 3-point lighting: warm golden key, cool jade-teal rim, soft fill
            AddLight("KeyLight", new Color(1.0f, 0.89f, 0.72f), 2.1f, Quaternion.Euler(28f, -38f, 0f), LightShadows.Soft);
            AddLight("RimLight", new Color(0.45f, 0.72f, 0.78f), 1.35f, Quaternion.Euler(18f, 145f, 0f), LightShadows.None);
            AddLight("FillLight", new Color(0.82f, 0.72f, 0.62f), 0.55f, Quaternion.Euler(10f, 35f, 0f), LightShadows.None);

            // Camera
            var camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.068f, 0.058f, 0.050f, 1f);
            cam.fieldOfView = 36f;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 40f;
            camGo.AddComponent<AudioListener>();
            camGo.transform.position = new Vector3(0.46f, 1.16f, -3.55f);
            camGo.transform.LookAt(new Vector3(0.46f, 1.02f, 0f));

            // Controller
            var ctrlGo = new GameObject("CharacterForgeController");
            var ctrl = ctrlGo.AddComponent<CharacterForgeController>();
            var so = new SerializedObject(ctrl);
            so.FindProperty("forgeCamera").objectReferenceValue = cam;
            so.FindProperty("pedestalRoot").objectReferenceValue = pedestal;
            so.FindProperty("hero").objectReferenceValue = appearance;
            so.ApplyModifiedPropertiesWithoutUndo();

            // Save & register scene
            EditorSceneManager.SaveScene(scene, ScenePath);
            RegisterInBuildSettings();
            AssetDatabase.SaveAssets();
            Debug.Log("[ModularHeroForgeSetup] CharacterForge scene built and registered.");
        }

        private static void AddLight(string name, Color col, float intensity, Quaternion rot, LightShadows shadows)
        {
            var go = new GameObject(name);
            var l = go.AddComponent<Light>();
            l.type = LightType.Directional;
            l.color = col;
            l.intensity = intensity;
            l.shadows = shadows;
            go.transform.rotation = rot;
        }

        private static Avatar BuildAndSaveSyntyAvatar(GameObject root, string assetPath)
        {
            var transforms = root.GetComponentsInChildren<Transform>(true);
            var skel = new SkeletonBone[transforms.Length];
            for (int i = 0; i < transforms.Length; i++)
            {
                var t = transforms[i];
                skel[i] = new SkeletonBone
                {
                    name = t.name,
                    position = t.localPosition,
                    rotation = t.localRotation,
                    scale = t.localScale
                };
            }
            var hd = new HumanDescription
            {
                human = BuildSyntyHumanMap(),
                skeleton = skel,
                upperArmTwist = 0.5f,
                lowerArmTwist = 0.5f,
                upperLegTwist = 0.5f,
                lowerLegTwist = 0.5f,
                armStretch = 0.05f,
                legStretch = 0.05f,
                feetSpacing = 0f,
                hasTranslationDoF = false
            };
            Avatar av = AvatarBuilder.BuildHumanAvatar(root, hd);
            if (av == null || !av.isValid || !av.isHuman)
            {
                Debug.LogWarning($"[ModularHeroForgeSetup] AvatarBuilder failed (av={av != null}, valid={av?.isValid}, isHuman={av?.isHuman}).");
                return av;
            }
            av.name = "ModularHero_Avatar";
            if (AssetDatabase.LoadAssetAtPath<Avatar>(assetPath) != null)
                AssetDatabase.DeleteAsset(assetPath);
            AssetDatabase.CreateAsset(av, assetPath);
            AssetDatabase.SaveAssets();
            return AssetDatabase.LoadAssetAtPath<Avatar>(assetPath);
        }

        private static HumanBone[] BuildSyntyHumanMap()
        {
            var pairs = new (string human, string bone)[]
            {
                ("Hips", "Hips"),
                ("Spine", "Spine_01"),
                ("Chest", "Spine_02"),
                ("UpperChest", "Spine_03"),
                ("Neck", "Neck"),
                ("Head", "Head"),
                ("LeftShoulder", "Clavicle_L"),
                ("RightShoulder", "Clavicle_R"),
                ("LeftUpperArm", "Shoulder_L"),
                ("RightUpperArm", "Shoulder_R"),
                ("LeftLowerArm", "Elbow_L"),
                ("RightLowerArm", "Elbow_R"),
                ("LeftHand", "Hand_L"),
                ("RightHand", "Hand_R"),
                ("LeftUpperLeg", "UpperLeg_L"),
                ("RightUpperLeg", "UpperLeg_R"),
                ("LeftLowerLeg", "LowerLeg_L"),
                ("RightLowerLeg", "LowerLeg_R"),
                ("LeftFoot", "Ankle_L"),
                ("RightFoot", "Ankle_R"),
                ("LeftToes", "Ball_L"),
                ("RightToes", "Ball_R"),
            };
            var list = new HumanBone[pairs.Length];
            for (int i = 0; i < pairs.Length; i++)
            {
                list[i] = new HumanBone
                {
                    humanName = pairs[i].human,
                    boneName = pairs[i].bone,
                    limit = new HumanLimit { useDefaultValues = true }
                };
            }
            return list;
        }

        private static void RegisterInBuildSettings()
        {
            var scenes = EditorBuildSettings.scenes;
            if (scenes.Any(s => s.path == ScenePath)) return;
            EditorBuildSettings.scenes = scenes.Append(new EditorBuildSettingsScene(ScenePath, true)).ToArray();
        }
    }
}
