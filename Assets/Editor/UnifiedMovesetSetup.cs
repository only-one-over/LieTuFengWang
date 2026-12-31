using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RiverMarch.Battle;
using RiverMarch.Combat;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace RiverMarch.Editor
{
    /// <summary>
    /// Builds the unified weapon-driven Humanoid moveset architecture:
    /// 1. Imports all extracted Kevin Iglesias Male In-Place clips (including Walk/Run/Unarmed/Bow/DW)
    ///    as Humanoid, Optimal compression with 0.05 rotation error on attacks, and Bake Into Pose (Feet).
    /// 2. Creates UnifiedCombatBase.controller where EVERY state slot owns a UNIQUE embedded dummy
    ///    AnimationClip — making AnimatorOverrideController collisions mathematically impossible!
    ///    Includes Layer 1 "Mounted Arms" (UpperBody.mask) driven by "MountedArmSpeed".
    /// 3. Generates 7 WeaponMovesetDef assets + 7 AOC_MS_* override controllers under
    ///    Assets/Resources/Movesets/ and registers them in WeaponMovesetLibrary.asset.
    /// 4. Binds CustomHero.prefab (dynamic switch by weapon; default MS_Unarmed) and T1/T2/T3 prefabs.
    /// </summary>
    public static class UnifiedMovesetSetup
    {
        private const string AnimRoot = "Assets/Art/Animations/KevinIglesias";
        private const string CtrlDir = AnimRoot + "/Controllers";
        private const string MaskPath = CtrlDir + "/UpperBody.mask";
        private const string BaseCtrlPath = CtrlDir + "/UnifiedCombatBase.controller";
        private const string MovesetDir = "Assets/Resources/Movesets";
        private const string LibraryPath = MovesetDir + "/WeaponMovesetLibrary.asset";
        private const string CuratedDir = "Assets/ThirdParty/CuratedAnims";
        private const string CustomHeroPath = "Assets/Resources/ModularHero/CustomHero.prefab";
        private const string HumanoidSoldierDir = "Assets/Resources/Soldiers/Humanoid";

        private static readonly string[] AttackKeywords =
        {
            "Attack1H", "Attack2H", "AttackPolearm", "AttackShield", "AttackPunch", "AttackKick", "AttackDW", "Dodge01", "BowShot"
        };

        private static readonly string[] LoopKeywords =
        {
            "Idle", "- Loop", "Ground", "Sprint", "StrafeRun", "Walk01", "Run01", "WeaponHold", "HandsClosed", "Stun01", "- Hold", "ClimbLadder"
        };

        private static readonly string[] BaseStates =
        {
            "idle", "walk", "run", "charge", "sprint",
            "strafe_left", "strafe_right", "turn_left", "turn_right",
            "climb_up", "climb_down", "climb_idle",
            "right", "left", "up", "down", "heavy", "spear_thrust",
            "guard_up", "guard_hit", "dash", "stun",
            "hit_right", "hit_left", "hit_up", "hit_down",
            "fall", "fall_2", "fall_3", "fall_4", "fall_5", "fall_6",
            "knockdown_fall", "knockdown_ground", "knockdown_standup",
            "unsheathe", "sheathe", "upper_hold",
            "bow_aim", "bow_draw", "bow_fire",
            "ride_idle", "ride_walk", "ride_trot", "ride_gallop", "ride_sprint", "ride_legs"
        };

        private static readonly string[] UpperStates =
        {
            "right", "left", "up", "down", "heavy", "spear_thrust",
            "guard_up", "guard_hit", "bow_aim", "bow_draw", "bow_fire",
            "upper_hold", "unsheathe", "sheathe"
        };

        [MenuItem("RiverMarch/Animations/Build Unified Weapon Movesets")]
        public static void SetupAll()
        {
            Directory.CreateDirectory(CtrlDir);
            Directory.CreateDirectory(MovesetDir);
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            int configured = ConfigureAllKevinFbx();
            AvatarMask mask = EnsureUpperBodyMask();
            Dictionary<string, AnimationClip> kevinClips = LoadClipsInFolder(AnimRoot);
            Dictionary<string, AnimationClip> curatedClips = LoadClipsInFolder(CuratedDir);
            Debug.Log($"[UnifiedMoveset] Configured {configured} Kevin FBXs, loaded {kevinClips.Count} Kevin clips & {curatedClips.Count} Curated ride clips.");

            AnimationClip Ride(string name) => curatedClips.TryGetValue(name, out var c) ? c : Pick(kevinClips, "HumanM@CombatIdle01");
            AnimationClip K(string name, string fb = "HumanM@CombatIdle01") => Pick(kevinClips, name, fb);

            // Build conflict-free base controller with unique embedded placeholder clip per state slot
            var (baseCtrl, slotPlaceholders) = BuildConflictFreeBaseController(mask);

            // Common clips shared as defaults across all weapon sets
            var common = new Dictionary<string, AnimationClip>
            {
                ["walk"] = K("HumanM@Walk01_Forward"),
                ["run"] = K("HumanM@Run01_Forward"),
                ["charge"] = K("HumanM@Run01_Forward"),
                ["sprint"] = K("HumanM@Sprint01_Forward"),
                ["strafe_left"] = K("HumanM@StrafeRun01_Left"),
                ["strafe_right"] = K("HumanM@StrafeRun01_Right"),
                ["turn_left"] = K("HumanM@Turn01_Left"),
                ["turn_right"] = K("HumanM@Turn01_Right"),
                ["climb_up"] = K("HumanM@ClimbLadder01_75 - MoveUp_L"),
                ["climb_down"] = K("HumanM@ClimbLadder01_75 - MoveDown_L"),
                ["climb_idle"] = K("HumanM@ClimbLadder01_75 - Idle_L"),
                ["dash"] = K("HumanM@Dodge01"),
                ["stun"] = K("HumanM@Stun01"),
                ["hit_right"] = K("HumanM@CombatDamage01"),
                ["hit_left"] = K("HumanM@CombatDamage02"),
                ["hit_up"] = K("HumanM@CombatDamage01"),
                ["hit_down"] = K("HumanM@CombatDamage02"),
                ["fall"] = K("HumanM@CombatDeath01"),
                ["fall_2"] = K("HumanM@CombatDeath02"),
                ["fall_3"] = K("HumanM@CombatDeath03"),
                ["fall_4"] = K("HumanM@CombatDeath04"),
                ["fall_5"] = K("HumanM@CombatDeath05"),
                ["fall_6"] = K("HumanM@CombatDeath06"),
                ["knockdown_fall"] = K("HumanM@Knockdown01 - Fall"),
                ["knockdown_ground"] = K("HumanM@Knockdown01 - Ground"),
                ["knockdown_standup"] = K("HumanM@Knockdown01 - StandUp"),
                ["unsheathe"] = K("HumanM@UnsheatheHips01_R"),
                ["sheathe"] = K("HumanM@SheatheHips01_R"),
                ["upper_hold"] = K("Human@HandsClosed01"),
                ["bow_aim"] = K("HumanM@BowIdle01"),
                ["bow_draw"] = K("HumanM@BowShot01 - Load"),
                ["bow_fire"] = K("HumanM@BowShot01 - Release"),
                ["ride_idle"] = Ride("ride_idle"),
                ["ride_walk"] = Ride("ride_walk"),
                ["ride_trot"] = Ride("ride_trot"),
                ["ride_gallop"] = Ride("ride_gallop"),
                ["ride_sprint"] = Ride("ride_sprint"),
                ["ride_legs"] = Ride("ride_gallop")
            };

            var defs = new List<WeaponMovesetDef>();

            defs.Add(CreateMoveset(
                "MS_Unarmed", WeaponMovesetKind.Unarmed, "徒手搏击",
                baseCtrl, slotPlaceholders, common,
                new Dictionary<string, AnimationClip>
                {
                    ["idle"] = K("HumanM@CombatIdle01"),
                    ["right"] = K("HumanM@AttackPunch01_R"),
                    ["left"] = K("HumanM@AttackPunch01_L"),
                    ["up"] = K("HumanM@AttackPunch02_R"),
                    ["down"] = K("HumanM@AttackKick01_R"),
                    ["heavy"] = K("HumanM@AttackKick02_R"),
                    ["spear_thrust"] = K("HumanM@AttackPunch03_R"),
                    ["guard_up"] = K("HumanM@CombatIdle01"),
                    ["guard_hit"] = K("HumanM@CombatDamage01"),
                    ["fall"] = K("HumanM@CombatDeath02"),
                },
                durScale: 0.78f, lunge: 5.8f, cStart: 0.24f, cEnd: 0.54f,
                core: new Color(1.0f, 0.97f, 0.86f), edge: new Color(1.0f, 0.62f, 0.18f), arcW: 0.44f,
                wPos: Vector3.zero, wEuler: Vector3.zero,
                sPos: Vector3.zero, sEuler: Vector3.zero));

            defs.Add(CreateMoveset(
                "MS_1H_Blade", WeaponMovesetKind.OneHandBlade, "单手剑刀",
                baseCtrl, slotPlaceholders, common,
                new Dictionary<string, AnimationClip>
                {
                    ["idle"] = K("HumanM@CombatIdle1H01"),
                    ["right"] = K("HumanM@Attack1H01_R"),
                    ["left"] = K("HumanM@Attack1H02_R"),
                    ["up"] = K("HumanM@Attack1H03_R"),
                    ["down"] = K("HumanM@Attack1H04_R"),
                    ["heavy"] = K("HumanM@Attack1H05_R"),
                    ["spear_thrust"] = K("HumanM@Attack1H03_R"),
                    ["guard_up"] = K("HumanM@Parry1H01_R - Loop"),
                    ["guard_hit"] = K("HumanM@Parry1H01_R - Hit"),
                    ["fall"] = K("HumanM@CombatDeath01"),
                },
                durScale: 0.94f, lunge: 6.8f, cStart: 0.26f, cEnd: 0.56f,
                core: new Color(1.0f, 0.98f, 0.90f), edge: new Color(0.98f, 0.66f, 0.20f), arcW: 0.48f,
                wPos: new Vector3(0.03f, 0.02f, 0.02f), wEuler: new Vector3(0f, 0f, -90f),
                sPos: new Vector3(-0.08f, 0.03f, 0.04f), sEuler: new Vector3(0f, -90f, 0f)));

            defs.Add(CreateMoveset(
                "MS_1H_Shield", WeaponMovesetKind.OneHandShield, "剑盾",
                baseCtrl, slotPlaceholders, common,
                new Dictionary<string, AnimationClip>
                {
                    ["idle"] = K("HumanM@CombatIdle1H01"),
                    ["right"] = K("HumanM@Attack1H03_R"),
                    ["left"] = K("HumanM@AttackShield01"),
                    ["up"] = K("HumanM@Attack1H04_R"),
                    ["down"] = K("HumanM@AttackShield02"),
                    ["heavy"] = K("HumanM@AttackShield02"),
                    ["spear_thrust"] = K("HumanM@Attack1H01_R"),
                    ["guard_up"] = K("HumanM@BlockShield01 - Loop"),
                    ["guard_hit"] = K("HumanM@BlockShield01 - Hit"),
                    ["fall"] = K("HumanM@CombatDeath03"),
                },
                durScale: 0.98f, lunge: 6.4f, cStart: 0.28f, cEnd: 0.58f,
                core: new Color(1.0f, 0.97f, 0.88f), edge: new Color(0.96f, 0.72f, 0.24f), arcW: 0.50f,
                wPos: new Vector3(0.03f, 0.02f, 0.02f), wEuler: new Vector3(0f, 0f, -90f),
                sPos: new Vector3(-0.08f, 0.03f, 0.04f), sEuler: new Vector3(0f, -90f, 0f)));

            defs.Add(CreateMoveset(
                "MS_2H_Heavy", WeaponMovesetKind.TwoHandHeavy, "双手重武",
                baseCtrl, slotPlaceholders, common,
                new Dictionary<string, AnimationClip>
                {
                    ["idle"] = K("HumanM@CombatIdle2H01"),
                    ["right"] = K("HumanM@Attack2H01"),
                    ["left"] = K("HumanM@Attack2H02"),
                    ["up"] = K("HumanM@Attack2H03"),
                    ["down"] = K("HumanM@Attack2H04"),
                    ["heavy"] = K("HumanM@Attack2H04"),
                    ["spear_thrust"] = K("HumanM@Attack2H01"),
                    ["guard_up"] = K("HumanM@Parry2H01 - Loop"),
                    ["guard_hit"] = K("HumanM@Parry2H01 - Hit"),
                    ["upper_hold"] = K("HumanM@WeaponHold2H01"),
                    ["fall"] = K("HumanM@CombatDeath05"),
                },
                durScale: 1.24f, lunge: 9.2f, cStart: 0.36f, cEnd: 0.60f,
                core: new Color(1.0f, 0.93f, 0.70f), edge: new Color(1.0f, 0.28f, 0.08f), arcW: 0.70f,
                wPos: new Vector3(0.03f, 0.02f, 0.02f), wEuler: new Vector3(0f, 0f, -90f),
                sPos: Vector3.zero, sEuler: Vector3.zero));

            defs.Add(CreateMoveset(
                "MS_Polearm", WeaponMovesetKind.Polearm, "长柄枪戟",
                baseCtrl, slotPlaceholders, common,
                new Dictionary<string, AnimationClip>
                {
                    ["idle"] = K("HumanM@CombatIdlePolearm01"),
                    ["right"] = K("HumanM@AttackPolearm01"),
                    ["left"] = K("HumanM@AttackPolearm02"),
                    ["up"] = K("HumanM@AttackPolearm03"),
                    ["down"] = K("HumanM@AttackPolearm04"),
                    ["heavy"] = K("HumanM@AttackPolearm04"),
                    ["spear_thrust"] = K("HumanM@AttackPolearm01"),
                    ["guard_up"] = K("HumanM@ParryPolearm01 - Loop"),
                    ["guard_hit"] = K("HumanM@ParryPolearm01 - Hit"),
                    ["upper_hold"] = K("HumanM@WeaponHoldPolearm01"),
                    ["fall"] = K("HumanM@CombatDeath04"),
                },
                durScale: 0.98f, lunge: 7.4f, cStart: 0.30f, cEnd: 0.58f,
                core: new Color(0.90f, 0.98f, 1.0f), edge: new Color(0.32f, 0.86f, 1.0f), arcW: 0.38f,
                wPos: new Vector3(0.03f, 0.02f, 0.02f), wEuler: new Vector3(0f, 0f, -90f),
                sPos: Vector3.zero, sEuler: Vector3.zero));

            defs.Add(CreateMoveset(
                "MS_Bow", WeaponMovesetKind.Bow, "弓弩",
                baseCtrl, slotPlaceholders, common,
                new Dictionary<string, AnimationClip>
                {
                    ["idle"] = K("HumanM@BowIdle01"),
                    ["right"] = K("HumanM@BowShot01 - Release"),
                    ["left"] = K("HumanM@BowShot01 - Release"),
                    ["up"] = K("HumanM@BowShot01 - Load"),
                    ["down"] = K("HumanM@BowShot01 - Hold"),
                    ["heavy"] = K("HumanM@BowShot01 - Release"),
                    ["spear_thrust"] = K("HumanM@BowShot01 - Release"),
                    ["bow_aim"] = K("HumanM@BowShot01 - Hold"),
                    ["bow_draw"] = K("HumanM@BowShot01 - Load"),
                    ["bow_fire"] = K("HumanM@BowShot01 - Release"),
                    ["upper_hold"] = K("HumanM@BowIdle01"),
                    ["guard_up"] = K("HumanM@BowParry01 - Loop"),
                    ["guard_hit"] = K("HumanM@BowDamage01"),
                    ["hit_right"] = K("HumanM@BowDamage01"),
                    ["hit_left"] = K("HumanM@BowDamage02"),
                    ["fall"] = K("HumanM@BowDeath01"),
                },
                durScale: 1.0f, lunge: 0f, cStart: 0.40f, cEnd: 0.55f,
                core: new Color(0.86f, 1.0f, 0.94f), edge: new Color(0.38f, 0.92f, 0.78f), arcW: 0.34f,
                wPos: Vector3.zero, wEuler: Vector3.zero,
                sPos: Vector3.zero, sEuler: Vector3.zero));

            defs.Add(CreateMoveset(
                "MS_DualWield", WeaponMovesetKind.DualWield, "双持兵刃",
                baseCtrl, slotPlaceholders, common,
                new Dictionary<string, AnimationClip>
                {
                    ["idle"] = K("HumanM@CombatIdle1H01"),
                    ["right"] = K("HumanM@AttackDW01"),
                    ["left"] = K("HumanM@AttackDW02"),
                    ["up"] = K("HumanM@Attack1H03_R"),
                    ["down"] = K("HumanM@Attack1H04_R"),
                    ["heavy"] = K("HumanM@AttackDW02"),
                    ["spear_thrust"] = K("HumanM@AttackDW01"),
                    ["guard_up"] = K("HumanM@ParryDW01 - Loop"),
                    ["guard_hit"] = K("HumanM@ParryDW01 - Hit"),
                    ["fall"] = K("HumanM@CombatDeath06"),
                },
                durScale: 0.88f, lunge: 7.2f, cStart: 0.24f, cEnd: 0.56f,
                core: new Color(1.0f, 0.96f, 0.88f), edge: new Color(0.95f, 0.48f, 0.22f), arcW: 0.46f,
                wPos: new Vector3(0.03f, 0.02f, 0.02f), wEuler: new Vector3(0f, 0f, -90f),
                sPos: new Vector3(-0.08f, 0.03f, 0.04f), sEuler: new Vector3(0f, -90f, 0f)));

            // Recreate Library Registry so m_Script always binds cleanly
            if (AssetDatabase.LoadAssetAtPath<UnityEngine.Object>(LibraryPath) != null)
                AssetDatabase.DeleteAsset(LibraryPath);
            WeaponMovesetLibrary lib = ScriptableObject.CreateInstance<WeaponMovesetLibrary>();
            lib.movesets = defs.ToArray();
            AssetDatabase.CreateAsset(lib, LibraryPath);
            EditorUtility.SetDirty(lib);

            // Bind prefabs cleanly to their weapon movesets!
            BindController(CustomHeroPath, defs.First(d => d.kind == WeaponMovesetKind.Unarmed).overrideController);
            BindController($"{HumanoidSoldierDir}/T1_Militia.prefab", defs.First(d => d.kind == WeaponMovesetKind.OneHandBlade).overrideController);
            BindController($"{HumanoidSoldierDir}/T2_Shield.prefab", defs.First(d => d.kind == WeaponMovesetKind.OneHandShield).overrideController);
            BindController($"{HumanoidSoldierDir}/T3_Heavy.prefab", defs.First(d => d.kind == WeaponMovesetKind.TwoHandHeavy).overrideController);

            // Build T_Archer (MS_Bow) & Boss_Leader (MS_2H_Heavy) so 100% of battle roles share UnifiedCombatBase!
            BuildExtraUnifiedPrefabs(
                defs.First(d => d.kind == WeaponMovesetKind.Bow).overrideController,
                defs.First(d => d.kind == WeaponMovesetKind.TwoHandHeavy).overrideController);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            AuditAll(defs, baseCtrl);
            RigSanityValidator.ValidateAll(throwOnError: false);
        }

        private static void BuildExtraUnifiedPrefabs(RuntimeAnimatorController bowAoc, RuntimeAnimatorController bossAoc)
        {
            Directory.CreateDirectory(HumanoidSoldierDir);
            GameObject bowNorm = WeaponNormalizer.LoadNormalized("NW_SM_Prop_Bow_01");
            GameObject greatswordNorm = WeaponNormalizer.LoadNormalized("NW_SM_Wep_Sword_Large_01");
            Material kingdomMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/ThirdParty/Synty/Generated/PolygonFantasyKingdom_Texture_01_A.mat")
                               ?? AssetDatabase.LoadAssetAtPath<Material>($"{HumanoidSoldierDir}/Mat_PolygonFantasyKingdom_Texture_01_A.mat");
            if (kingdomMat == null || kingdomMat.shader == null || !kingdomMat.shader.name.StartsWith("Universal Render Pipeline", StringComparison.Ordinal))
            {
                Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Universal Render Pipeline/Simple Lit");
                kingdomMat = new Material(sh) { enableInstancing = false };
                var tex = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/ThirdParty/Synty/Packs/PolygonFantasyKingdom/Textures/PolygonFantasyKingdom_Texture_03_A.png");
                if (tex != null) kingdomMat.SetTexture("_BaseMap", tex);
                kingdomMat.SetFloat("_Smoothness", 0.16f);
                AssetDatabase.CreateAsset(kingdomMat, $"{HumanoidSoldierDir}/Mat_UnifiedKingdom.mat");
            }

            void BuildOne(string name, string srcPath, RuntimeAnimatorController aoc, GameObject wepNorm, bool leftHand, float scale, Vector3 wepPos, Vector3 wepEuler)
            {
                GameObject src = AssetDatabase.LoadAssetAtPath<GameObject>(srcPath);
                if (src == null) { Debug.LogWarning("[UnifiedMoveset] Missing source prefab: " + srcPath); return; }
                var wrapper = new GameObject(name);
                var visual = (GameObject)PrefabUtility.InstantiatePrefab(src, wrapper.transform);
                visual.name = "VisualRoot";
                visual.transform.localPosition = Vector3.zero;
                visual.transform.localRotation = Quaternion.identity;
                visual.transform.localScale = Vector3.one * scale;
                foreach (var r in visual.GetComponentsInChildren<Renderer>(true))
                {
                    if (r is TrailRenderer) continue;
                    var sms = r.sharedMaterials;
                    bool bad = sms.Any(m => m == null || m.shader == null || !m.shader.name.StartsWith("Universal Render Pipeline", StringComparison.Ordinal));
                    if (bad)
                    {
                        var repl = new Material[Mathf.Max(1, sms.Length)];
                        for (int i = 0; i < repl.Length; i++) repl[i] = kingdomMat;
                        r.sharedMaterials = repl;
                    }
                }
                var anim = visual.GetComponentInChildren<Animator>(true);
                if (anim != null)
                {
                    anim.runtimeAnimatorController = aoc;
                    anim.applyRootMotion = false;
                    anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                    Transform handR = anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.RightHand) : null;
                    Transform handL = anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.LeftHand) : null;
                    Transform targetHand = leftHand ? handL : handR;
                    if (targetHand != null && wepNorm != null)
                    {
                        var sock = new GameObject(leftHand ? "BowSocket" : "WeaponSocket").transform;
                        sock.SetParent(targetHand, false);
                        sock.localPosition = wepPos;
                        sock.localRotation = Quaternion.Euler(wepEuler);
                        var w = (GameObject)PrefabUtility.InstantiatePrefab(wepNorm, sock);
                        if (w != null)
                        {
                            w.name = "Weapon_" + name;
                            w.transform.localPosition = Vector3.zero;
                            w.transform.localRotation = Quaternion.identity;
                            w.transform.localScale = Vector3.one;
                        }
                    }
                }
                string outPath = $"{HumanoidSoldierDir}/{name}.prefab";
                PrefabUtility.SaveAsPrefabAsset(wrapper, outPath);
                UnityEngine.Object.DestroyImmediate(wrapper);
                Debug.Log($"[UnifiedMoveset] Built {outPath} (ctrl={aoc.name}, scale={scale:F2})");
            }

            BuildOne("T_Archer",
                "Assets/ThirdParty/Synty/Packs/PolygonFantasyKingdom/Prefabs/Characters/SM_Chr_Rider_01.prefab",
                bowAoc, bowNorm, leftHand: true, scale: 0.98f,
                wepPos: new Vector3(-0.02f, 0.02f, 0.02f), wepEuler: new Vector3(0f, -90f, 0f));
            BuildOne("Boss_Leader",
                "Assets/ThirdParty/Synty/Packs/PolygonFantasyKingdom/Prefabs/Characters/SM_Chr_King_01.prefab",
                bossAoc, greatswordNorm, leftHand: false, scale: 1.18f,
                wepPos: new Vector3(0.05f, 0.02f, 0.02f), wepEuler: new Vector3(0f, 0f, -90f));
        }

        public static void BuildExtrasAndCapture()
        {
            var lib = AssetDatabase.LoadAssetAtPath<WeaponMovesetLibrary>(LibraryPath);
            if (lib == null) { SetupAll(); return; }
            BuildExtraUnifiedPrefabs(
                lib.Get(WeaponMovesetKind.Bow).overrideController,
                lib.Get(WeaponMovesetKind.TwoHandHeavy).overrideController);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        public static void CaptureFullRosterShowcase()
        {
            EditorSceneManager.OpenScene("Assets/Scenes/MobileBattleSlice.unity", OpenSceneMode.Single);
            var stage = new GameObject("FullRosterShowcase");
            try
            {
                var oldPreview = GameObject.Find("PreviewActors");
                if (oldPreview != null) oldPreview.SetActive(false);
                float z = -13.0f;
                var items = new (string path, string label, string state, float t, float x, bool isHero)[]
                {
                    (CustomHeroPath, "Hero", "right", 0.44f, -4.0f, true),
                    ($"{HumanoidSoldierDir}/T1_Militia.prefab", "T1_Militia", "right", 0.44f, -2.4f, false),
                    ($"{HumanoidSoldierDir}/T2_Shield.prefab", "T2_Shield", "guard_up", 0.35f, -0.9f, false),
                    ($"{HumanoidSoldierDir}/T3_Heavy.prefab", "T3_Heavy", "up", 0.42f, 0.7f, false),
                    ($"{HumanoidSoldierDir}/T_Archer.prefab", "T_Archer", "bow_aim", 0.45f, 2.3f, false),
                    ($"{HumanoidSoldierDir}/Boss_Leader.prefab", "Boss_Leader", "down", 0.42f, 4.0f, false)
                };
                foreach (var it in items)
                {
                    var pf = AssetDatabase.LoadAssetAtPath<GameObject>(it.path);
                    if (pf == null) continue;
                    var go = (GameObject)PrefabUtility.InstantiatePrefab(pf, stage.transform);
                    go.name = it.label;
                    go.transform.position = new Vector3(it.x, BattleTerrainHeight.SampleHeight(it.x, z), z);
                    go.transform.rotation = Quaternion.Euler(0f, 175f, 0f);
                    if (it.isHero)
                    {
                        var ap = go.GetComponent<ModularHeroAppearance>();
                        if (ap != null) ap.Apply(new ModularHeroRecipe { gender = 0, weaponIndex = 1, shieldIndex = 0, torsoIndex = 3, helmetIndex = 1 });
                    }
                    var anim = go.GetComponentInChildren<Animator>(true);
                    if (anim != null && anim.runtimeAnimatorController != null)
                    {
                        anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                        anim.Play(it.state, 0, it.t);
                        anim.Update(0.01f);
                        Debug.Log($"[FullRoster] {it.label}: ctrl={anim.runtimeAnimatorController.name}, isHuman={anim.isHuman}, state={it.state}@{it.t:F2}");
                    }
                }
                Camera cam = Camera.main;
                var rt = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                cam.targetTexture = rt;
                cam.fieldOfView = 38f;
                Vector3 center = new Vector3(0f, BattleTerrainHeight.SampleHeight(0f, z) + 0.95f, z);
                cam.transform.position = center + new Vector3(0f, 1.9f, -9.2f);
                cam.transform.LookAt(center);
                cam.Render();
                RenderTexture prev = RenderTexture.active;
                RenderTexture.active = rt;
                var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;
                cam.targetTexture = null;
                UnityEngine.Object.DestroyImmediate(rt);
                string outPng = Path.Combine(Directory.GetCurrentDirectory(), "verify_full_roster.png");
                File.WriteAllBytes(outPng, tex.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(tex);
                Debug.Log("[FullRoster] Saved " + outPng);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(stage);
            }
        }

        private static int ConfigureAllKevinFbx()
        {
            string[] guids = AssetDatabase.FindAssets("t:Model", new[] { AnimRoot });
            int count = 0;
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (string g in guids)
                {
                    string path = AssetDatabase.GUIDToAssetPath(g);
                    if (!path.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase)) continue;
                    var imp = AssetImporter.GetAtPath(path) as ModelImporter;
                    if (imp == null) continue;

                    string fn = Path.GetFileNameWithoutExtension(path);
                    bool isAttack = AttackKeywords.Any(k => fn.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0);
                    bool isLoop = LoopKeywords.Any(k => fn.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0)
                                  && !fn.EndsWith("- Hit", StringComparison.OrdinalIgnoreCase)
                                  && !fn.EndsWith("- Load", StringComparison.OrdinalIgnoreCase)
                                  && !fn.EndsWith("- Release", StringComparison.OrdinalIgnoreCase);

                    // Skip reimport if already configured identically
                    if (imp.animationType == ModelImporterAnimationType.Human
                        && imp.materialImportMode == ModelImporterMaterialImportMode.None
                        && Mathf.Abs(imp.animationRotationError - (isAttack ? 0.05f : 0.20f)) < 0.005f
                        && imp.clipAnimations != null && imp.clipAnimations.Length > 0
                        && imp.clipAnimations[0].name == fn
                        && imp.clipAnimations[0].lockRootRotation
                        && imp.clipAnimations[0].heightFromFeet
                        && imp.clipAnimations[0].loopTime == isLoop)
                    {
                        count++;
                        continue;
                    }

                    imp.animationType = ModelImporterAnimationType.Human;
                    imp.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                    imp.importAnimation = true;
                    imp.materialImportMode = ModelImporterMaterialImportMode.None;
                    imp.animationCompression = ModelImporterAnimationCompression.Optimal;
                    imp.animationRotationError = isAttack ? 0.05f : 0.20f;
                    imp.animationPositionError = isAttack ? 0.10f : 0.30f;
                    imp.animationScaleError = 0.20f;

                    ModelImporterClipAnimation[] defaults = imp.defaultClipAnimations;
                    if (defaults != null && defaults.Length > 0)
                    {
                        var clips = new ModelImporterClipAnimation[defaults.Length];
                        for (int c = 0; c < defaults.Length; c++)
                        {
                            var ca = defaults[c];
                            ca.name = fn;
                            ca.loopTime = isLoop;
                            ca.loopPose = isLoop;
                            ca.lockRootRotation = true;
                            ca.keepOriginalOrientation = false;
                            ca.lockRootHeightY = true;
                            ca.keepOriginalPositionY = false;
                            ca.heightFromFeet = true;
                            ca.lockRootPositionXZ = true;
                            ca.keepOriginalPositionXZ = false;
                            clips[c] = ca;
                        }
                        imp.clipAnimations = clips;
                    }
                    imp.SaveAndReimport();
                    count++;
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }
            return count;
        }

        private static AvatarMask EnsureUpperBodyMask()
        {
            var mask = AssetDatabase.LoadAssetAtPath<AvatarMask>(MaskPath);
            if (mask == null)
            {
                mask = new AvatarMask { name = "UpperBody" };
                AssetDatabase.CreateAsset(mask, MaskPath);
            }
            for (int i = 0; i < (int)AvatarMaskBodyPart.LastBodyPart; i++)
            {
                var part = (AvatarMaskBodyPart)i;
                bool active = part is AvatarMaskBodyPart.Body or AvatarMaskBodyPart.Head
                    or AvatarMaskBodyPart.LeftArm or AvatarMaskBodyPart.RightArm
                    or AvatarMaskBodyPart.LeftFingers or AvatarMaskBodyPart.RightFingers
                    or AvatarMaskBodyPart.LeftHandIK or AvatarMaskBodyPart.RightHandIK;
                mask.SetHumanoidBodyPartActive(part, active);
            }
            bool bodyActive = mask.GetHumanoidBodyPartActive(AvatarMaskBodyPart.Body);
            Debug.Log($"[UnifiedMoveset] UpperBody.mask verified: Body(Spine/Chest)={bodyActive}, Head={mask.GetHumanoidBodyPartActive(AvatarMaskBodyPart.Head)}, LeftArm={mask.GetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftArm)}, RightArm={mask.GetHumanoidBodyPartActive(AvatarMaskBodyPart.RightArm)}");
            EditorUtility.SetDirty(mask);
            return mask;
        }

        private static Dictionary<string, AnimationClip> LoadClipsInFolder(string folder)
        {
            var dict = new Dictionary<string, AnimationClip>(StringComparer.OrdinalIgnoreCase);
            if (!Directory.Exists(folder)) return dict;
            string[] guids = AssetDatabase.FindAssets("t:Model", new[] { folder });
            foreach (var g in guids)
            {
                string p = AssetDatabase.GUIDToAssetPath(g);
                if (p.EndsWith("UAL1_Standard.fbx", StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var obj in AssetDatabase.LoadAllAssetsAtPath(p))
                {
                    if (obj is AnimationClip clip && !clip.name.StartsWith("__preview__", StringComparison.Ordinal))
                    {
                        if (!dict.ContainsKey(clip.name)) dict[clip.name] = clip;
                    }
                }
            }
            return dict;
        }

        private static AnimationClip Pick(Dictionary<string, AnimationClip> dict, string name, string fb = null)
        {
            if (!string.IsNullOrEmpty(name) && dict.TryGetValue(name, out var c)) return c;
            if (!string.IsNullOrEmpty(fb) && dict.TryGetValue(fb, out var f)) return f;
            Debug.LogWarning($"[UnifiedMoveset] Missing clip '{name}' (fallback '{fb}')");
            return null;
        }

        private static (AnimatorController ctrl, Dictionary<string, AnimationClip> placeholders) BuildConflictFreeBaseController(AvatarMask mask)
        {
            if (AssetDatabase.LoadAssetAtPath<AnimatorController>(BaseCtrlPath) != null)
                AssetDatabase.DeleteAsset(BaseCtrlPath);

            var ctrl = AnimatorController.CreateAnimatorControllerAtPath(BaseCtrlPath);
            ctrl.AddParameter(new AnimatorControllerParameter
            {
                name = HeroMotion.RiderSpeed,
                type = AnimatorControllerParameterType.Float,
                defaultFloat = 1f
            });

            var placeholders = new Dictionary<string, AnimationClip>(StringComparer.Ordinal);
            AnimationClip MakeUniqueSlot(string slotName)
            {
                var c = new AnimationClip { name = "_slot_" + slotName, frameRate = 24f };
                // Unique 2-frame empty curve guarantees Unity treats every placeholder as a distinct asset object
                c.SetCurve("", typeof(Transform), "localPosition.x", AnimationCurve.Constant(0f, 0.1f, 0f));
                AssetDatabase.AddObjectToAsset(c, ctrl);
                placeholders[slotName] = c;
                return c;
            }

            var layers = ctrl.layers;
            layers[0].name = "Base Layer";
            layers[0].iKPass = true;
            var baseSm = layers[0].stateMachine;
            for (int i = 0; i < BaseStates.Length; i++)
            {
                string stName = BaseStates[i];
                var st = baseSm.AddState(stName);
                st.motion = MakeUniqueSlot(stName);
                if (i == 0) baseSm.defaultState = st;
            }
            ctrl.layers = layers;

            // Layer 1 MUST be named HeroMotion.RiderLayer ("Mounted Arms") for full riding support
            ctrl.AddLayer(HeroMotion.RiderLayer);
            layers = ctrl.layers;
            var ub = layers[layers.Length - 1];
            ub.avatarMask = mask;
            ub.defaultWeight = 0f;
            ub.blendingMode = AnimatorLayerBlendingMode.Override;
            var ubSm = ub.stateMachine;
            ubSm.defaultState = ubSm.AddState("Empty");
            foreach (string stName in UpperStates)
            {
                var st = ubSm.AddState(stName);
                st.motion = placeholders[stName]; // Reuse the exact SAME slot placeholder so one override drives both layers!
                st.speedParameter = HeroMotion.RiderSpeed;
                st.speedParameterActive = true;
            }
            ctrl.layers = layers;
            EditorUtility.SetDirty(ctrl);
            return (ctrl, placeholders);
        }

        private static WeaponMovesetDef CreateMoveset(
            string assetName,
            WeaponMovesetKind kind,
            string displayName,
            AnimatorController baseCtrl,
            Dictionary<string, AnimationClip> placeholders,
            Dictionary<string, AnimationClip> common,
            Dictionary<string, AnimationClip> specific,
            float durScale, float lunge, float cStart, float cEnd,
            Color core, Color edge, float arcW,
            Vector3 wPos, Vector3 wEuler, Vector3 sPos, Vector3 sEuler)
        {
            string aocPath = $"{MovesetDir}/AOC_{assetName}.overrideController";
            if (AssetDatabase.LoadAssetAtPath<AnimatorOverrideController>(aocPath) != null)
                AssetDatabase.DeleteAsset(aocPath);

            var aoc = new AnimatorOverrideController(baseCtrl) { name = "AOC_" + assetName };
            var merged = new Dictionary<string, AnimationClip>(common, StringComparer.Ordinal);
            foreach (var kv in specific) merged[kv.Key] = kv.Value;

            var overrides = new List<KeyValuePair<AnimationClip, AnimationClip>>();
            aoc.GetOverrides(overrides);
            var lookup = new Dictionary<AnimationClip, AnimationClip>();
            foreach (var kv in merged)
            {
                if (placeholders.TryGetValue(kv.Key, out var ph) && kv.Value != null)
                    lookup[ph] = kv.Value;
            }
            for (int i = 0; i < overrides.Count; i++)
            {
                if (overrides[i].Key != null && lookup.TryGetValue(overrides[i].Key, out var rep))
                    overrides[i] = new KeyValuePair<AnimationClip, AnimationClip>(overrides[i].Key, rep);
            }
            aoc.ApplyOverrides(overrides);
            AssetDatabase.CreateAsset(aoc, aocPath);

            string defPath = $"{MovesetDir}/{assetName}.asset";
            var def = AssetDatabase.LoadAssetAtPath<WeaponMovesetDef>(defPath);
            if (def == null)
            {
                def = ScriptableObject.CreateInstance<WeaponMovesetDef>();
                AssetDatabase.CreateAsset(def, defPath);
            }
            def.kind = kind;
            def.displayName = displayName;
            def.overrideController = aoc;
            def.idle = merged.GetValueOrDefault("idle");
            def.walk = merged.GetValueOrDefault("walk");
            def.run = merged.GetValueOrDefault("run");
            def.sprint = merged.GetValueOrDefault("sprint");
            def.attack1 = merged.GetValueOrDefault("right");
            def.attack2 = merged.GetValueOrDefault("left");
            def.attack3 = merged.GetValueOrDefault("up");
            def.attack4 = merged.GetValueOrDefault("down");
            def.heavy = merged.GetValueOrDefault("heavy");
            def.guardLoop = merged.GetValueOrDefault("guard_up");
            def.guardHit = merged.GetValueOrDefault("guard_hit");
            def.dodge = merged.GetValueOrDefault("dash");
            def.hit1 = merged.GetValueOrDefault("hit_right");
            def.hit2 = merged.GetValueOrDefault("hit_left");
            def.death = merged.GetValueOrDefault("fall");
            def.upperHold = merged.GetValueOrDefault("upper_hold");
            def.weaponSocketPos = wPos;
            def.weaponSocketEuler = wEuler;
            def.shieldSocketPos = sPos;
            def.shieldSocketEuler = sEuler;
            def.attackDurationScale = durScale;
            def.lungePeakSpeed = lunge;
            def.contactStart = cStart;
            def.contactEnd = cEnd;
            def.slashCoreColor = core;
            def.slashEdgeColor = edge;
            def.slashArcWidth = arcW;
            EditorUtility.SetDirty(def);
            return def;
        }

        private static void BindController(string prefabPath, RuntimeAnimatorController ctrl)
        {
            if (ctrl == null || !File.Exists(prefabPath)) return;
            GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                var anim = root.GetComponentInChildren<Animator>(true);
                if (anim != null)
                {
                    anim.runtimeAnimatorController = ctrl;
                    anim.applyRootMotion = false;
                }
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
                Debug.Log($"[UnifiedMoveset] Bound {ctrl.name} -> {prefabPath}");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static void AuditAll(List<WeaponMovesetDef> defs, AnimatorController baseCtrl)
        {
            // Confirm ZERO shared placeholder clips across Base Layer states
            var seen = new HashSet<AnimationClip>();
            int dupes = 0;
            foreach (var cs in baseCtrl.layers[0].stateMachine.states)
            {
                var clip = cs.state.motion as AnimationClip;
                if (clip != null && !seen.Add(clip)) dupes++;
            }
            Debug.Log($"[UnifiedAudit] BaseCtrl={baseCtrl.name}, baseStates={baseCtrl.layers[0].stateMachine.states.Length}, layers={baseCtrl.layers.Length}, duplicatePlaceholders={dupes}");

            foreach (var d in defs)
            {
                var list = new List<KeyValuePair<AnimationClip, AnimationClip>>();
                d.overrideController.GetOverrides(list);
                int overridden = list.Count(kv => kv.Value != null);
                int human = list.Count(kv => kv.Value != null && kv.Value.humanMotion);
                Debug.Log($"[UnifiedAudit] {d.name} ({d.kind}): totalSlots={list.Count}, overridden={overridden}, human={human}, idle={d.idle?.name}, atk1={d.attack1?.name}, guard={d.guardLoop?.name}, death={d.death?.name}");
            }
        }

        /// <summary>
        /// Cold-boot showcase rendering ALL 6 core weapon movesets side-by-side inside MobileBattleSlice.
        /// </summary>
        public static void CaptureMovesetShowcase()
        {
            EditorSceneManager.OpenScene("Assets/Scenes/MobileBattleSlice.unity", OpenSceneMode.Single);
            var stage = new GameObject("UnifiedMovesetShowcase");
            try
            {
                var oldPreview = GameObject.Find("PreviewActors");
                if (oldPreview != null) oldPreview.SetActive(false);

                GameObject heroPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CustomHeroPath);
                // 6 weapon configs matching all 6 core movesets:
                var entries = new (string label, int wep, int shield, string state, float t, float x)[]
                {
                    ("Unarmed", 0, 0, "down", 0.45f, -4.1f),       // AttackKick01_R
                    ("1H_Blade", 1, 0, "right", 0.44f, -2.5f),     // Attack1H01_R
                    ("1H_Shield", 1, 1, "guard_up", 0.35f, -0.9f), // BlockShield01
                    ("2H_Heavy", 2, 0, "up", 0.42f, 0.8f),         // Attack2H03
                    ("Polearm", 3, 0, "right", 0.46f, 2.5f),       // AttackPolearm01
                    ("Bow", 19, 0, "bow_aim", 0.45f, 4.1f)         // BowShot01 - Hold
                };

                float z = -13.0f;
                foreach (var e in entries)
                {
                    var go = (GameObject)PrefabUtility.InstantiatePrefab(heroPrefab, stage.transform);
                    go.name = "MS_" + e.label;
                    go.transform.position = new Vector3(e.x, BattleTerrainHeight.SampleHeight(e.x, z), z);
                    go.transform.rotation = Quaternion.Euler(0f, 175f, 0f);
                    var appear = go.GetComponent<ModularHeroAppearance>();
                    if (appear != null)
                    {
                        var r = new ModularHeroRecipe { gender = 0, weaponIndex = e.wep, shieldIndex = e.shield, torsoIndex = 3, helmetIndex = 1 };
                        appear.Apply(r);
                    }
                    var anim = go.GetComponentInChildren<Animator>(true);
                    if (anim != null && anim.runtimeAnimatorController != null)
                    {
                        anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                        anim.Play(e.state, 0, e.t);
                        anim.Update(0.01f);
                        Debug.Log($"[MovesetShowcase] {e.label}: ctrl={anim.runtimeAnimatorController.name}, state={e.state}@{e.t:F2}, isHuman={anim.isHuman}");
                    }
                }

                Camera cam = Camera.main;
                var rt = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                cam.targetTexture = rt;
                cam.fieldOfView = 38f;
                Vector3 center = new Vector3(0f, BattleTerrainHeight.SampleHeight(0f, z) + 0.95f, z);
                cam.transform.position = center + new Vector3(0f, 1.85f, -9.2f);
                cam.transform.LookAt(center);
                cam.Render();

                RenderTexture prev = RenderTexture.active;
                RenderTexture.active = rt;
                var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;
                cam.targetTexture = null;
                UnityEngine.Object.DestroyImmediate(rt);

                string outPng = Path.Combine(Directory.GetCurrentDirectory(), "verify_unified_movesets.png");
                File.WriteAllBytes(outPng, tex.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(tex);
                Debug.Log("[MovesetShowcase] Saved " + outPng);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(stage);
            }
        }
    }
}
