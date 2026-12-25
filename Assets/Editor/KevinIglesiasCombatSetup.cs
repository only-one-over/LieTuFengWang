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
    /// Configures the precisely extracted Kevin Iglesias Human Mega Animations Pack 2.2 (Male In-Place) FBX files:
    /// 1. Enforces Humanoid Rig, Optimal compression with 0.05 rotation error on attack clips,
    ///    and Bake Into Pose for Root Transform Rotation & Position Y (Feet).
    /// 2. Builds UpperBody.mask, HumanCombatBase.controller (Base + UpperBody masked layer),
    ///    and 4 AnimatorOverrideControllers (AOC_Hero, AOC_T1_Militia, AOC_T2_Shield, AOC_T3_Heavy).
    /// 3. Calibrates WeaponSocket / ShieldSocket on CustomHero.prefab and builds 3 Humanoid tier prefabs
    ///    (T1_Militia, T2_Shield, T3_Heavy) under Assets/Resources/Soldiers/Humanoid/.
    /// 4. Provides a cold-boot Play/Scene showcase capture verifying Hero combo, T2 shield guard,
    ///    T3 heavy cleave, and soldier hit/knockdown animations inside MobileBattleSlice.
    /// </summary>
    public static class KevinIglesiasCombatSetup
    {
        private const string AnimRoot = "Assets/Art/Animations/KevinIglesias";
        private const string CtrlDir = AnimRoot + "/Controllers";
        private const string MaskPath = CtrlDir + "/UpperBody.mask";
        private const string BaseCtrlPath = CtrlDir + "/HumanCombatBase.controller";
        private const string WeaponMovesCtrlPath = "Assets/ThirdParty/CuratedAnims/WeaponMoves.controller";
        private const string AocHeroPath = CtrlDir + "/AOC_Hero.overrideController";
        private const string AocT1Path = CtrlDir + "/AOC_T1_Militia.overrideController";
        private const string AocT2Path = CtrlDir + "/AOC_T2_Shield.overrideController";
        private const string AocT3Path = CtrlDir + "/AOC_T3_Heavy.overrideController";

        private const string CustomHeroPath = "Assets/Resources/ModularHero/CustomHero.prefab";
        private const string HumanoidSoldierDir = "Assets/Resources/Soldiers/Humanoid";

        private static readonly string[] AttackKeywords =
        {
            "Attack1H", "Attack2H", "AttackPolearm", "AttackShield", "Dodge01"
        };

        private static readonly string[] LoopKeywords =
        {
            "Idle", "- Loop", "Ground", "Sprint", "StrafeRun", "WeaponHold", "HandsClosed", "Stun01"
        };

        [MenuItem("RiverMarch/Animations/Setup Kevin Iglesias Combat Pack")]
        public static void SetupAll()
        {
            if (!Directory.Exists(AnimRoot))
            {
                Debug.LogError("[KevinIglesias] Missing folder: " + AnimRoot);
                return;
            }
            Directory.CreateDirectory(CtrlDir);
            Directory.CreateDirectory(HumanoidSoldierDir);
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            int configured = ConfigureAllFbxImporters();
            AvatarMask mask = BuildOrUpdateUpperBodyMask();
            Dictionary<string, AnimationClip> clips = LoadAllClips();
            Debug.Log($"[KevinIglesias] Configured {configured} FBX importers, loaded {clips.Count} Humanoid clips.");

            AnimatorController baseCtrl = BuildBaseController(mask, clips);
            // IMPORTANT: Build AOC_Hero on top of WeaponMoves.controller so ALL 75+ hero states
            // (unarmed_*, sword_walk/run, heavy_walk/run, bow_*, ride_*, hero_*, Mounted Arms layer)
            // stay intact while melee 1H/2H/Polearm/Shield/Parry/Dodge/Hit/Death use Kevin Iglesias clips!
            AnimatorController heroBaseCtrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(WeaponMovesCtrlPath) ?? baseCtrl;
            var aocHero = BuildOverride(AocHeroPath, heroBaseCtrl, clips, new Dictionary<string, string>
            {
                ["right"] = "HumanM@Attack1H01_R",
                ["left"] = "HumanM@Attack1H02_R",
                ["up"] = "HumanM@Attack1H03_R",
                ["down"] = "HumanM@Attack1H04_R",
                ["sword_slash"] = "HumanM@Attack1H01_R",
                ["sword_slash_2"] = "HumanM@Attack1H02_R",
                ["sword_slash_3"] = "HumanM@Attack1H03_R",
                ["sword_slash_4"] = "HumanM@Attack1H04_R",
                ["sword_heavy"] = "HumanM@Attack1H05_R",
                ["hero_sword_slash"] = "HumanM@Attack1H01_R",
                ["hero_sword_slash_2"] = "HumanM@Attack1H02_R",
                ["hero_sword_slash_3"] = "HumanM@Attack1H03_R",
                ["hero_sword_slash_4"] = "HumanM@Attack1H04_R",
                ["hero_sword_heavy"] = "HumanM@Attack1H05_R",
                ["sword_idle"] = "HumanM@CombatIdle1H01",
                ["heavy"] = "HumanM@Attack2H01",
                ["heavy_right"] = "HumanM@Attack2H01",
                ["heavy_left"] = "HumanM@Attack2H02",
                ["heavy_up"] = "HumanM@Attack2H03",
                ["heavy_down"] = "HumanM@Attack2H04",
                ["hero_heavy_right"] = "HumanM@Attack2H01",
                ["hero_heavy_left"] = "HumanM@Attack2H02",
                ["hero_heavy_up"] = "HumanM@Attack2H03",
                ["hero_heavy_down"] = "HumanM@Attack2H04",
                ["heavy_idle"] = "HumanM@CombatIdle2H01",
                ["greatsword_idle"] = "HumanM@CombatIdle2H01",
                ["greatsword_slash"] = "HumanM@Attack2H02",
                ["polearm_idle"] = "HumanM@CombatIdlePolearm01",
                ["spear_stab"] = "HumanM@AttackPolearm01",
                ["hero_spear_stab"] = "HumanM@AttackPolearm01",
                ["guard_up"] = "HumanM@Parry1H01_R - Loop",
                ["block_idle"] = "HumanM@BlockShield01 - Loop",
                ["heavy_block"] = "HumanM@Parry2H01 - Loop",
                ["dash"] = "HumanM@Dodge01",
                ["hit_right"] = "HumanM@CombatDamage01",
                ["hero_hit_right"] = "HumanM@CombatDamage01",
                ["hit_left"] = "HumanM@CombatDamage02",
                ["hit_up"] = "HumanM@CombatDamage01",
                ["hit_down"] = "HumanM@CombatDamage02",
                ["fall"] = "HumanM@CombatDeath01",
                ["fall_back"] = "HumanM@CombatDeath02",
                ["charge"] = "HumanM@Sprint01_Forward"
            });

            var aocT1 = BuildOverride(AocT1Path, baseCtrl, clips, new Dictionary<string, string>
            {
                ["idle"] = "HumanM@CombatIdle01",
                ["right"] = "HumanM@Attack1H01_R",
                ["left"] = "HumanM@Attack1H02_R",
                ["up"] = "HumanM@Attack1H01_R",
                ["down"] = "HumanM@Attack1H02_R",
                ["heavy"] = "HumanM@Attack1H03_R",
                ["guard_up"] = "HumanM@CombatIdle01",
                ["guard_hit"] = "HumanM@CombatDamage01",
                ["hit_right"] = "HumanM@CombatDamage01",
                ["hit_left"] = "HumanM@CombatDamage02",
                ["fall"] = "HumanM@CombatDeath02"
            });

            var aocT2 = BuildOverride(AocT2Path, baseCtrl, clips, new Dictionary<string, string>
            {
                ["idle"] = "HumanM@CombatIdle1H01",
                ["right"] = "HumanM@Attack1H03_R",
                ["left"] = "HumanM@AttackShield01",
                ["up"] = "HumanM@Attack1H04_R",
                ["down"] = "HumanM@AttackShield02",
                ["heavy"] = "HumanM@AttackShield02",
                ["attack_shield"] = "HumanM@AttackShield01",
                ["guard_up"] = "HumanM@BlockShield01 - Loop",
                ["guard_hit"] = "HumanM@BlockShield01 - Hit",
                ["shield_guard"] = "HumanM@BlockShield01 - Loop",
                ["hit_right"] = "HumanM@CombatDamage01",
                ["hit_left"] = "HumanM@CombatDamage02",
                ["fall"] = "HumanM@CombatDeath03"
            });

            var aocT3 = BuildOverride(AocT3Path, baseCtrl, clips, new Dictionary<string, string>
            {
                ["idle"] = "HumanM@CombatIdle2H01",
                ["right"] = "HumanM@Attack2H01",
                ["left"] = "HumanM@Attack2H02",
                ["up"] = "HumanM@Attack2H03",
                ["down"] = "HumanM@Attack2H04",
                ["heavy"] = "HumanM@Attack2H04",
                ["spear_thrust"] = "HumanM@AttackPolearm02",
                ["spear_stab"] = "HumanM@AttackPolearm02",
                ["guard_up"] = "HumanM@Parry2H01 - Loop",
                ["guard_hit"] = "HumanM@Parry2H01 - Hit",
                ["hit_right"] = "HumanM@CombatDamage02",
                ["hit_left"] = "HumanM@CombatDamage01",
                ["fall"] = "HumanM@CombatDeath05",
                ["hold_2h"] = "HumanM@WeaponHold2H01"
            });

            BindCustomHero(aocHero);
            BuildHumanoidSoldierPrefab(
                "T1_Militia",
                "Assets/ThirdParty/Synty/Packs/PolygonFantasyKingdom/Prefabs/Characters/SM_Chr_Peasant_Male_01.prefab",
                aocT1,
                "NW_T1_SM_Wep_Axe_01",
                null,
                1.00f);
            BuildHumanoidSoldierPrefab(
                "T2_Shield",
                "Assets/ThirdParty/Synty/Packs/PolygonFantasyKingdom/Prefabs/Characters/SM_Chr_Soldier_Male_01.prefab",
                aocT2,
                "NW_T2_Shield_Sword",
                "NW_T2_SM_Wep_Shield_01",
                1.02f);
            BuildHumanoidSoldierPrefab(
                "T3_Heavy",
                "Assets/ThirdParty/Synty/Packs/PolygonFantasyKingdom/Prefabs/Characters/SM_Chr_Headsman_01.prefab",
                aocT3,
                "NW_SM_Wep_Halberd_01",
                null,
                1.08f);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            RigSanityValidator.ValidateAll(throwOnError: false);
            Debug.Log("[KevinIglesias] SetupAll COMPLETE — controllers, AOCs, Hero & T1/T2/T3 Humanoid prefabs saved.");
        }

        private static int ConfigureAllFbxImporters()
        {
            string[] guids = AssetDatabase.FindAssets("t:Model", new[] { AnimRoot });
            int count = 0;
            AssetDatabase.StartAssetEditing();
            try
            {
                for (int i = 0; i < guids.Length; i++)
                {
                    string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                    if (!path.EndsWith(".fbx", StringComparison.OrdinalIgnoreCase)) continue;
                    var imp = AssetImporter.GetAtPath(path) as ModelImporter;
                    if (imp == null) continue;

                    string fileName = Path.GetFileNameWithoutExtension(path);
                    bool isAttack = AttackKeywords.Any(k => fileName.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0);
                    bool isLoop = LoopKeywords.Any(k => fileName.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0)
                                  && !fileName.EndsWith("- Hit", StringComparison.OrdinalIgnoreCase);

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
                            ModelImporterClipAnimation ca = defaults[c];
                            ca.name = fileName;
                            ca.loopTime = isLoop;
                            ca.loopPose = isLoop;
                            // Bake Into Pose: Root Transform Rotation & Position (Y) referencing Feet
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

        private static AvatarMask BuildOrUpdateUpperBodyMask()
        {
            AvatarMask mask = AssetDatabase.LoadAssetAtPath<AvatarMask>(MaskPath);
            if (mask == null)
            {
                mask = new AvatarMask { name = "UpperBody" };
                AssetDatabase.CreateAsset(mask, MaskPath);
            }
            for (int i = 0; i < (int)AvatarMaskBodyPart.LastBodyPart; i++)
            {
                var part = (AvatarMaskBodyPart)i;
                bool active = part == AvatarMaskBodyPart.Body
                           || part == AvatarMaskBodyPart.Head
                           || part == AvatarMaskBodyPart.LeftArm
                           || part == AvatarMaskBodyPart.RightArm
                           || part == AvatarMaskBodyPart.LeftFingers
                           || part == AvatarMaskBodyPart.RightFingers
                           || part == AvatarMaskBodyPart.LeftHandIK
                           || part == AvatarMaskBodyPart.RightHandIK;
                mask.SetHumanoidBodyPartActive(part, active);
            }
            EditorUtility.SetDirty(mask);
            return mask;
        }

        private static Dictionary<string, AnimationClip> LoadAllClips()
        {
            var dict = new Dictionary<string, AnimationClip>(StringComparer.OrdinalIgnoreCase);
            string[] guids = AssetDatabase.FindAssets("t:Model", new[] { AnimRoot });
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                var assets = AssetDatabase.LoadAllAssetsAtPath(path);
                foreach (var obj in assets)
                {
                    if (obj is AnimationClip clip && !clip.name.StartsWith("__preview__", StringComparison.Ordinal))
                    {
                        if (!dict.ContainsKey(clip.name)) dict[clip.name] = clip;
                    }
                }
            }
            return dict;
        }

        private static AnimationClip Pick(Dictionary<string, AnimationClip> clips, string name, string fallback = "HumanM@CombatIdle01")
        {
            if (!string.IsNullOrEmpty(name) && clips.TryGetValue(name, out var c)) return c;
            if (!string.IsNullOrEmpty(fallback) && clips.TryGetValue(fallback, out var f)) return f;
            return clips.Values.FirstOrDefault();
        }

        private static AnimatorController BuildBaseController(AvatarMask mask, Dictionary<string, AnimationClip> clips)
        {
            if (AssetDatabase.LoadAssetAtPath<AnimatorController>(BaseCtrlPath) != null)
            {
                AssetDatabase.DeleteAsset(BaseCtrlPath);
            }
            AnimatorController ctrl = AnimatorController.CreateAnimatorControllerAtPath(BaseCtrlPath);
            ctrl.AddParameter(new AnimatorControllerParameter
            {
                name = HeroMotion.RiderSpeed,
                type = AnimatorControllerParameterType.Float,
                defaultFloat = 1f
            });

            AnimatorControllerLayer[] layers = ctrl.layers;
            layers[0].name = "Base Layer";
            layers[0].iKPass = true;
            AnimatorStateMachine baseSm = layers[0].stateMachine;

            var baseMap = new (string state, string clip)[]
            {
                ("idle", "HumanM@CombatIdle1H01"),
                ("walk", "HumanM@StrafeRun01_ForwardLeft"),
                ("charge", "HumanM@Sprint01_Forward"),
                ("sprint", "HumanM@Sprint01_Forward"),
                ("strafe_left", "HumanM@StrafeRun01_Left"),
                ("strafe_right", "HumanM@StrafeRun01_Right"),
                ("turn_left", "HumanM@Turn01_Left"),
                ("turn_right", "HumanM@Turn01_Right"),
                ("right", "HumanM@Attack1H01_R"),
                ("left", "HumanM@Attack1H02_R"),
                ("up", "HumanM@Attack1H03_R"),
                ("down", "HumanM@Attack1H04_R"),
                ("combo_5", "HumanM@Attack1H05_R"),
                ("heavy", "HumanM@Attack2H01"),
                ("attack_shield", "HumanM@AttackShield01"),
                ("spear_thrust", "HumanM@AttackPolearm01"),
                ("guard_up", "HumanM@BlockShield01 - Loop"),
                ("guard_hit", "HumanM@BlockShield01 - Hit"),
                ("parry_loop", "HumanM@Parry1H01_R - Loop"),
                ("parry_hit", "HumanM@Parry1H01_R - Hit"),
                ("dash", "HumanM@Dodge01"),
                ("stun", "HumanM@Stun01"),
                ("hit_right", "HumanM@CombatDamage01"),
                ("hit_left", "HumanM@CombatDamage02"),
                ("hit_up", "HumanM@CombatDamage01"),
                ("hit_down", "HumanM@CombatDamage02"),
                ("fall", "HumanM@CombatDeath01"),
                ("knockdown_fall", "HumanM@Knockdown01 - Fall"),
                ("knockdown_ground", "HumanM@Knockdown01 - Ground"),
                ("knockdown_standup", "HumanM@Knockdown01 - StandUp"),
                ("unsheathe", "HumanM@UnsheatheHips01_R"),
                ("sheathe", "HumanM@SheatheHips01_R"),
                ("hold_2h", "HumanM@WeaponHold2H01"),
                ("hold_polearm", "HumanM@WeaponHoldPolearm01"),
                ("hands_closed", "Human@HandsClosed01"),
                // Weapon-class aliases used by ModularHeroAppearance / HeroCombatController
                ("solo_idle", "HumanM@CombatIdle1H01"),
                ("solo_cut", "HumanM@Attack1H01_R"),
                ("shield_ready", "HumanM@CombatIdle1H01"),
                ("shield_cut", "HumanM@Attack1H03_R"),
                ("shield_strike", "HumanM@AttackShield01"),
                ("shield_guard", "HumanM@BlockShield01 - Loop"),
                ("sword_slash", "HumanM@Attack1H01_R"),
                ("sword_slash_2", "HumanM@Attack1H02_R"),
                ("sword_slash_3", "HumanM@Attack1H03_R"),
                ("sword_slash_4", "HumanM@Attack1H04_R"),
                ("sword_heavy", "HumanM@Attack1H05_R"),
                ("heavy_idle", "HumanM@CombatIdle2H01"),
                ("heavy_right", "HumanM@Attack2H01"),
                ("heavy_left", "HumanM@Attack2H02"),
                ("heavy_up", "HumanM@Attack2H03"),
                ("heavy_down", "HumanM@Attack2H04"),
                ("heavy_block", "HumanM@Parry2H01 - Loop"),
                ("blade_idle", "HumanM@CombatIdle2H01"),
                ("blade_slash", "HumanM@Attack2H02"),
                ("lance_idle", "HumanM@CombatIdlePolearm01"),
                ("spear_stab", "HumanM@AttackPolearm01")
            };

            for (int i = 0; i < baseMap.Length; i++)
            {
                var st = baseSm.AddState(baseMap[i].state);
                st.motion = Pick(clips, baseMap[i].clip);
                if (i == 0) baseSm.defaultState = st;
            }
            ctrl.layers = layers;

            // UpperBody masked layer for movement/mounted layered actions
            ctrl.AddLayer("UpperBody");
            layers = ctrl.layers;
            var ub = layers[layers.Length - 1];
            ub.avatarMask = mask;
            ub.defaultWeight = 0f;
            ub.blendingMode = AnimatorLayerBlendingMode.Override;
            AnimatorStateMachine ubSm = ub.stateMachine;
            var emptySt = ubSm.AddState("Empty");
            ubSm.defaultState = emptySt;
            var upperStates = new (string state, string clip)[]
            {
                ("right", "HumanM@Attack1H01_R"),
                ("left", "HumanM@Attack1H02_R"),
                ("up", "HumanM@Attack1H03_R"),
                ("down", "HumanM@Attack1H04_R"),
                ("heavy", "HumanM@Attack2H01"),
                ("attack_shield", "HumanM@AttackShield01"),
                ("spear_thrust", "HumanM@AttackPolearm01"),
                ("guard_up", "HumanM@BlockShield01 - Loop"),
                ("guard_hit", "HumanM@BlockShield01 - Hit"),
                ("parry_loop", "HumanM@Parry1H01_R - Loop"),
                ("parry_hit", "HumanM@Parry1H01_R - Hit"),
                ("unsheathe", "HumanM@UnsheatheHips01_R"),
                ("sheathe", "HumanM@SheatheHips01_R"),
                ("hold_2h", "HumanM@WeaponHold2H01"),
                ("hold_polearm", "HumanM@WeaponHoldPolearm01"),
                ("hands_closed", "Human@HandsClosed01"),
                ("shield_guard", "HumanM@BlockShield01 - Loop"),
                ("heavy_block", "HumanM@Parry2H01 - Loop")
            };
            foreach (var entry in upperStates)
            {
                var st = ubSm.AddState(entry.state);
                st.motion = Pick(clips, entry.clip);
                st.speedParameter = HeroMotion.RiderSpeed;
                st.speedParameterActive = true;
            }
            ctrl.layers = layers;
            EditorUtility.SetDirty(ctrl);
            return ctrl;
        }

        private static AnimatorOverrideController BuildOverride(
            string path,
            AnimatorController baseCtrl,
            Dictionary<string, AnimationClip> clips,
            Dictionary<string, string> stateToClipName)
        {
            if (AssetDatabase.LoadAssetAtPath<AnimatorOverrideController>(path) != null)
            {
                AssetDatabase.DeleteAsset(path);
            }
            var aoc = new AnimatorOverrideController(baseCtrl)
            {
                name = Path.GetFileNameWithoutExtension(path)
            };
            // Build clip-level override map from state names across all layers (so Mounted Arms / UpperBody match too)
            var stateClipByName = new Dictionary<string, AnimationClip>(StringComparer.OrdinalIgnoreCase);
            foreach (var layer in baseCtrl.layers)
            {
                foreach (var cs in layer.stateMachine.states)
                {
                    if (cs.state.motion is AnimationClip mc && !stateClipByName.ContainsKey(cs.state.name))
                        stateClipByName[cs.state.name] = mc;
                }
            }
            var overrides = new List<KeyValuePair<AnimationClip, AnimationClip>>();
            aoc.GetOverrides(overrides);
            var desired = new Dictionary<AnimationClip, AnimationClip>();
            foreach (var kv in stateToClipName)
            {
                if (stateClipByName.TryGetValue(kv.Key, out var origClip) && clips.TryGetValue(kv.Value, out var newClip))
                {
                    desired[origClip] = newClip;
                }
            }
            for (int i = 0; i < overrides.Count; i++)
            {
                if (overrides[i].Key != null && desired.TryGetValue(overrides[i].Key, out var rep))
                {
                    overrides[i] = new KeyValuePair<AnimationClip, AnimationClip>(overrides[i].Key, rep);
                }
            }
            aoc.ApplyOverrides(overrides);
            AssetDatabase.CreateAsset(aoc, path);
            EditorUtility.SetDirty(aoc);
            return aoc;
        }

        private static void EnsureSocket(Transform parent, string socketName, Vector3 localPos, Vector3 localEuler)
        {
            if (parent == null) return;
            Transform s = parent.Find(socketName);
            if (s == null)
            {
                var go = new GameObject(socketName);
                go.transform.SetParent(parent, false);
                s = go.transform;
            }
            s.localPosition = localPos;
            s.localRotation = Quaternion.Euler(localEuler);
            s.localScale = Vector3.one;
        }

        private static Transform FindHandBone(Animator anim, bool right)
        {
            if (anim != null && anim.isHuman)
            {
                var b = anim.GetBoneTransform(right ? HumanBodyBones.RightHand : HumanBodyBones.LeftHand);
                if (b != null) return b;
            }
            string[] names = right
                ? new[] { "Hand_R", "RightHand", "hand_r", "mixamorig:RightHand" }
                : new[] { "Hand_L", "LeftHand", "hand_l", "mixamorig:LeftHand" };
            foreach (var t in anim.GetComponentsInChildren<Transform>(true))
            {
                if (names.Contains(t.name)) return t;
            }
            return null;
        }

        private static void BindCustomHero(AnimatorOverrideController aocHero)
        {
            GameObject root = PrefabUtility.LoadPrefabContents(CustomHeroPath);
            if (root == null)
            {
                Debug.LogWarning("[KevinIglesias] CustomHero.prefab not found at " + CustomHeroPath);
                return;
            }
            try
            {
                var anim = root.GetComponentInChildren<Animator>(true);
                if (anim != null)
                {
                    anim.runtimeAnimatorController = aocHero;
                    anim.applyRootMotion = false;
                    Transform handR = FindHandBone(anim, right: true);
                    Transform handL = FindHandBone(anim, right: false);
                    EnsureSocket(handR, "WeaponSocket", new Vector3(0.06f, 0.02f, 0.01f), new Vector3(0f, 90f, 90f));
                    EnsureSocket(handL, "ShieldSocket", new Vector3(-0.07f, 0.03f, 0.02f), new Vector3(0f, -90f, 0f));
                }
                PrefabUtility.SaveAsPrefabAsset(root, CustomHeroPath);
                Debug.Log("[KevinIglesias] Bound AOC_Hero + calibrated WeaponSocket/ShieldSocket on CustomHero.prefab");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static Material ResolveKingdomUrpMat(string preferredName, string fallbackTexName)
        {
            string genPath = $"Assets/ThirdParty/Synty/Generated/{preferredName}.mat";
            Material m = AssetDatabase.LoadAssetAtPath<Material>(genPath);
            if (m != null && m.shader != null && m.shader.name.StartsWith("Universal Render Pipeline", StringComparison.Ordinal))
                return m;

            string matPath = $"{HumanoidSoldierDir}/Mat_{preferredName}.mat";
            Material created = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (created == null)
            {
                Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Universal Render Pipeline/Simple Lit");
                created = new Material(sh) { enableInstancing = false };
                Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>($"Assets/ThirdParty/Synty/Packs/PolygonFantasyKingdom/Textures/{fallbackTexName}.png");
                if (tex != null) created.SetTexture("_BaseMap", tex);
                created.SetFloat("_Smoothness", 0.16f);
                created.SetFloat("_Metallic", 0.05f);
                AssetDatabase.CreateAsset(created, matPath);
            }
            return created;
        }

        private static void FixRenderersToUrp(GameObject root, Material mat)
        {
            if (root == null || mat == null) return;
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r is TrailRenderer) continue;
                Material[] sms = r.sharedMaterials;
                bool needsFix = false;
                for (int i = 0; i < sms.Length; i++)
                {
                    if (sms[i] == null || sms[i].shader == null || !sms[i].shader.name.StartsWith("Universal Render Pipeline", StringComparison.Ordinal))
                    {
                        needsFix = true;
                        break;
                    }
                }
                if (needsFix)
                {
                    var repl = new Material[Mathf.Max(1, sms.Length)];
                    for (int i = 0; i < repl.Length; i++) repl[i] = mat;
                    r.sharedMaterials = repl;
                }
            }
        }

        private static void BuildHumanoidSoldierPrefab(
            string unitName,
            string sourcePrefabPath,
            AnimatorOverrideController aoc,
            string weaponNormalizedName,
            string shieldNormalizedName,
            float scale)
        {
            GameObject src = AssetDatabase.LoadAssetAtPath<GameObject>(sourcePrefabPath);
            if (src == null)
            {
                Debug.LogWarning($"[KevinIglesias] Source prefab missing: {sourcePrefabPath}");
                return;
            }

            Material kingdomMat = ResolveKingdomUrpMat(
                unitName == "T1_Militia" ? "PolygonFantasyKingdom_Texture_02_A" : "PolygonFantasyKingdom_Texture_01_A",
                unitName == "T1_Militia" ? "PolygonFantasyKingdom_Texture_04_A" : "PolygonFantasyKingdom_Texture_03_A");
            Material weaponMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/ThirdParty/Synty/Generated/PolygonFantasyKingdom_Texture_01_A.mat")
                              ?? kingdomMat;
            if (weaponMat.shader == null || !weaponMat.shader.name.StartsWith("Universal Render Pipeline", StringComparison.Ordinal))
                weaponMat = kingdomMat;

            var wrapper = new GameObject(unitName);
            var visual = (GameObject)PrefabUtility.InstantiatePrefab(src, wrapper.transform);
            visual.name = "VisualRoot";
            visual.transform.localPosition = Vector3.zero;
            visual.transform.localRotation = Quaternion.identity;
            visual.transform.localScale = Vector3.one * scale;
            FixRenderersToUrp(visual, kingdomMat);

            var anim = visual.GetComponentInChildren<Animator>(true);
            if (anim != null)
            {
                anim.runtimeAnimatorController = aoc;
                anim.applyRootMotion = false;
                anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                Transform handR = FindHandBone(anim, right: true);
                Transform handL = FindHandBone(anim, right: false);
                // Calibrated right-hand grip socket (+Y blade up/forward) & left-hand forearm shield socket
                EnsureSocket(handR, "WeaponSocket", new Vector3(0.03f, 0.02f, 0.02f), new Vector3(0f, 0f, -90f));
                EnsureSocket(handL, "ShieldSocket", Vector3.zero, new Vector3(0f, -90f, 0f));

                if (!string.IsNullOrEmpty(weaponNormalizedName) && handR != null)
                {
                    AttachNormalized(handR.Find("WeaponSocket"), "Weapon_" + unitName, weaponNormalizedName);
                }
                if (!string.IsNullOrEmpty(shieldNormalizedName) && handL != null)
                {
                    AttachNormalized(handL.Find("ShieldSocket"), "Weapon_Shield", shieldNormalizedName);
                }
            }

            string outPath = $"{HumanoidSoldierDir}/{unitName}.prefab";
            PrefabUtility.SaveAsPrefabAsset(wrapper, outPath);
            UnityEngine.Object.DestroyImmediate(wrapper);
            Debug.Log($"[KevinIglesias] Built Humanoid prefab: {outPath} (AOC={aoc.name})");
        }

        private static void AttachNormalized(Transform socket, string name, string normalizedName)
        {
            if (socket == null) return;
            GameObject pf = WeaponNormalizer.LoadNormalized(normalizedName);
            if (pf == null)
            {
                Debug.LogError($"[KevinIglesias] Normalized prefab missing: {normalizedName} (run WeaponNormalizer.NormalizeAll first!)");
                return;
            }
            var go = (GameObject)PrefabUtility.InstantiatePrefab(pf, socket);
            go.name = name;
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
        }

        public static void FixHeroOnlyAndVerify()
        {
            Dictionary<string, AnimationClip> clips = LoadAllClips();
            AnimatorController heroBaseCtrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(WeaponMovesCtrlPath);
            if (heroBaseCtrl == null)
            {
                Debug.LogError("[KevinIglesias] Missing WeaponMoves.controller at " + WeaponMovesCtrlPath);
                return;
            }
            var aocHero = BuildOverride(AocHeroPath, heroBaseCtrl, clips, new Dictionary<string, string>
            {
                ["right"] = "HumanM@Attack1H01_R",
                ["left"] = "HumanM@Attack1H02_R",
                ["up"] = "HumanM@Attack1H03_R",
                ["down"] = "HumanM@Attack1H04_R",
                ["sword_slash"] = "HumanM@Attack1H01_R",
                ["sword_slash_2"] = "HumanM@Attack1H02_R",
                ["sword_slash_3"] = "HumanM@Attack1H03_R",
                ["sword_slash_4"] = "HumanM@Attack1H04_R",
                ["sword_heavy"] = "HumanM@Attack1H05_R",
                ["hero_sword_slash"] = "HumanM@Attack1H01_R",
                ["hero_sword_slash_2"] = "HumanM@Attack1H02_R",
                ["hero_sword_slash_3"] = "HumanM@Attack1H03_R",
                ["hero_sword_slash_4"] = "HumanM@Attack1H04_R",
                ["hero_sword_heavy"] = "HumanM@Attack1H05_R",
                ["sword_idle"] = "HumanM@CombatIdle1H01",
                ["heavy"] = "HumanM@Attack2H01",
                ["heavy_right"] = "HumanM@Attack2H01",
                ["heavy_left"] = "HumanM@Attack2H02",
                ["heavy_up"] = "HumanM@Attack2H03",
                ["heavy_down"] = "HumanM@Attack2H04",
                ["hero_heavy_right"] = "HumanM@Attack2H01",
                ["hero_heavy_left"] = "HumanM@Attack2H02",
                ["hero_heavy_up"] = "HumanM@Attack2H03",
                ["hero_heavy_down"] = "HumanM@Attack2H04",
                ["heavy_idle"] = "HumanM@CombatIdle2H01",
                ["greatsword_idle"] = "HumanM@CombatIdle2H01",
                ["greatsword_slash"] = "HumanM@Attack2H02",
                ["polearm_idle"] = "HumanM@CombatIdlePolearm01",
                ["spear_stab"] = "HumanM@AttackPolearm01",
                ["hero_spear_stab"] = "HumanM@AttackPolearm01",
                ["guard_up"] = "HumanM@Parry1H01_R - Loop",
                ["block_idle"] = "HumanM@BlockShield01 - Loop",
                ["heavy_block"] = "HumanM@Parry2H01 - Loop",
                ["dash"] = "HumanM@Dodge01",
                ["hit_right"] = "HumanM@CombatDamage01",
                ["hero_hit_right"] = "HumanM@CombatDamage01",
                ["hit_left"] = "HumanM@CombatDamage02",
                ["hit_up"] = "HumanM@CombatDamage01",
                ["hit_down"] = "HumanM@CombatDamage02",
                ["fall"] = "HumanM@CombatDeath01",
                ["fall_back"] = "HumanM@CombatDeath02",
                ["charge"] = "HumanM@Sprint01_Forward"
            });
            BindCustomHero(aocHero);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            // Audit every critical hero state & layer inside a fresh instance
            GameObject heroPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CustomHeroPath);
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(heroPrefab);
            try
            {
                var anim = inst.GetComponentInChildren<Animator>(true);
                string[] required =
                {
                    "idle", "walk", "charge", "dash", "right", "left", "up", "down", "heavy",
                    "unarmed_idle", "unarmed_walk", "unarmed_run", "unarmed_attack",
                    "sword_idle", "sword_walk", "sword_run", "sword_slash", "sword_slash_2", "sword_slash_3", "sword_slash_4", "sword_heavy",
                    "heavy_idle", "heavy_walk", "heavy_run", "heavy_right", "heavy_left", "heavy_up", "heavy_down", "heavy_block",
                    "greatsword_idle", "greatsword_walk", "greatsword_run", "greatsword_slash",
                    "polearm_idle", "polearm_walk", "polearm_run", "spear_stab",
                    "bow_aim", "bow_draw", "bow_fire",
                    "ride_idle", "ride_walk", "ride_trot", "ride_gallop", "ride_legs",
                    "guard_up", "block_idle", "hit_right", "hit_left", "fall"
                };
                int missing = 0;
                foreach (var st in required)
                {
                    if (!anim.HasState(0, Animator.StringToHash(st)))
                    {
                        Debug.LogError("[HeroAudit] MISSING state: " + st);
                        missing++;
                    }
                }
                int riderLayer = anim.GetLayerIndex(HeroMotion.RiderLayer);
                int clipCount = aocHero.animationClips != null ? aocHero.animationClips.Length : 0;
                int humanCount = 0;
                if (aocHero.animationClips != null)
                {
                    foreach (var c in aocHero.animationClips) if (c != null && c.humanMotion) humanCount++;
                }
                Debug.Log($"[HeroAudit] ctrl={anim.runtimeAnimatorController.name}, base={heroBaseCtrl.name}, layers={anim.layerCount}, riderLayer={riderLayer}, required={required.Length}, missing={missing}, clips={clipCount}, humanClips={humanCount}");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(inst);
            }
        }

        /// <summary>
        /// Fresh cold-boot verification shot inside MobileBattleSlice showcasing:
        /// Hero combo (AOC_Hero), T2 Shield Block (AOC_T2_Shield), T3 Heavy Cleave (AOC_T3_Heavy),
        /// and Soldier Hit/Knockdown (CombatDamage01 + Knockdown01 - Fall).
        /// </summary>
        public static void CaptureShowcase()
        {
            EditorSceneManager.OpenScene("Assets/Scenes/MobileBattleSlice.unity", OpenSceneMode.Single);
            var stage = new GameObject("KevinIglesiasShowcase");
            try
            {
                // Disable PreviewActors so showcase stands cleanly on sunlit open battleground
                var oldPreview = GameObject.Find("PreviewActors");
                if (oldPreview != null) oldPreview.SetActive(false);

                GameObject heroPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(CustomHeroPath);
                GameObject t1Prefab = AssetDatabase.LoadAssetAtPath<GameObject>(HumanoidSoldierDir + "/T1_Militia.prefab");
                GameObject t2Prefab = AssetDatabase.LoadAssetAtPath<GameObject>(HumanoidSoldierDir + "/T2_Shield.prefab");
                GameObject t3Prefab = AssetDatabase.LoadAssetAtPath<GameObject>(HumanoidSoldierDir + "/T3_Heavy.prefab");

                // Stand cleanly on the open sunlit south camp courtyard (no railing clipping, clear view of knockdown!)
                float z = -12.5f;
                Vector3 Place(float x, float dz) => new Vector3(x, BattleTerrainHeight.SampleHeight(x, z + dz), z + dz);

                GameObject SpawnPose(GameObject prefab, string label, float x, float dz, float yaw, string state, float normTime, bool applyHeroDefault = false)
                {
                    if (prefab == null) return null;
                    var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, stage.transform);
                    go.name = label;
                    go.transform.position = Place(x, dz);
                    go.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
                    if (applyHeroDefault)
                    {
                        var appear = go.GetComponent<ModularHeroAppearance>();
                        if (appear != null)
                        {
                            var r = new ModularHeroRecipe { gender = 0, weaponIndex = 1, shieldIndex = 1, torsoIndex = 3, helmetIndex = 1 };
                            appear.Apply(r);
                        }
                    }
                    var anim = go.GetComponentInChildren<Animator>(true);
                    if (anim != null && anim.runtimeAnimatorController != null)
                    {
                        anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                        anim.Play(state, 0, normTime);
                        anim.Update(0.01f);
                        Debug.Log($"[KevinIglesiasVerify] {label}: ctrl={anim.runtimeAnimatorController.name}, isHuman={anim.isHuman}, state={state}@{normTime:F2}");
                    }
                    return go;
                }

                // Open-ground showcase row: Hero combo | T2 Shield Guard | T3 Heavy Cleave | T1 Militia Hit | T1 Knockdown
                SpawnPose(heroPrefab, "Hero_Combo", -3.4f, 0.0f, 165f, "right", 0.44f, applyHeroDefault: true);
                SpawnPose(t2Prefab, "T2_Shield_Guard", -1.6f, 0.2f, 175f, "guard_up", 0.35f);
                SpawnPose(t3Prefab, "T3_Heavy_Cleave", 0.3f, 0.1f, 185f, "up", 0.38f);
                SpawnPose(t1Prefab, "T1_Militia_Hit", 2.0f, -0.1f, 200f, "hit_right", 0.35f);
                SpawnPose(t1Prefab, "T1_Militia_Knockdown", 3.6f, 0.2f, 200f, "knockdown_fall", 0.65f);

                // Render crisp close-up angle with main camera & URP post-processing
                Camera cam = Camera.main;
                var rt = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                cam.targetTexture = rt;
                cam.fieldOfView = 36f;
                Vector3 center = Place(0.15f, 0.1f) + Vector3.up * 0.95f;
                cam.transform.position = center + new Vector3(0.15f, 1.85f, -7.8f);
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

                string outPng = Path.Combine(Directory.GetCurrentDirectory(), "verify_kevin_iglesias_showcase.png");
                File.WriteAllBytes(outPng, tex.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(tex);
                Debug.Log("[KevinIglesiasVerify] Saved " + outPng);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(stage);
            }
        }
    }
}
