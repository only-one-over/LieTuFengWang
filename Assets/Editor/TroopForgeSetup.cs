using System.Linq;
using RiverMarch.Battle;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RiverMarch.Editor
{
    /// <summary>
    /// Builds and registers Assets/Scenes/TroopForge.unity ("兵种编辑"), reusing CustomHero.prefab
    /// and ProWarHorse.prefab on a circular bronze-rimmed turntable dais.
    /// </summary>
    public static class TroopForgeSetup
    {
        private const string ScenePath = "Assets/Scenes/TroopForge.unity";
        private const string HeroPrefabPath = "Assets/Resources/ModularHero/CustomHero.prefab";
        private const string HorsePrefabPath = "Assets/Resources/HorsePro/ProWarHorse.prefab";
        private const string DaisMatPath = "Assets/ThirdParty/Synty/ModularHero/ForgeDais_URP.mat";

        [MenuItem("RiverMarch/Build 3D Troop Forge (兵种编辑)")]
        public static void BuildScene()
        {
            var heroPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(HeroPrefabPath);
            if (heroPrefab == null)
            {
                Debug.LogWarning("[TroopForgeSetup] Missing " + HeroPrefabPath + " — run ModularHeroForgeSetup first.");
                return;
            }
            var horsePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(HorsePrefabPath);

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.20f, 0.19f, 0.18f);
            RenderSettings.ambientEquatorColor = new Color(0.14f, 0.12f, 0.10f);
            RenderSettings.ambientGroundColor = new Color(0.06f, 0.05f, 0.04f);

            // Larger turntable dais to accommodate both infantry and mounted cavalry previews
            var pedestal = new GameObject("TurntablePedestal").transform;
            var dais = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            dais.name = "StoneDais";
            dais.transform.SetParent(pedestal, false);
            dais.transform.localPosition = new Vector3(0f, -0.09f, 0f);
            dais.transform.localScale = new Vector3(2.35f, 0.09f, 2.35f);
            Material daisMat = AssetDatabase.LoadAssetAtPath<Material>(DaisMatPath);
            if (daisMat == null)
            {
                daisMat = new Material(Shader.Find("Universal Render Pipeline/Lit")) { enableInstancing = false };
                daisMat.SetColor("_BaseColor", new Color(0.14f, 0.12f, 0.10f));
                daisMat.SetFloat("_Smoothness", 0.24f);
            }
            dais.GetComponent<Renderer>().sharedMaterial = daisMat;

            // Warhorse preview (WarHorseVisual is attached at runtime because it lives inside CavalrySystem.cs)
            GameObject horseGo = null;
            if (horsePrefab != null)
            {
                horseGo = (GameObject)PrefabUtility.InstantiatePrefab(horsePrefab, pedestal);
                horseGo.name = "PreviewWarHorse";
                horseGo.transform.localPosition = Vector3.zero;
                horseGo.transform.localRotation = Quaternion.identity;
                horseGo.SetActive(false);
            }

            // Modular troop warrior
            var unitGo = (GameObject)PrefabUtility.InstantiatePrefab(heroPrefab, pedestal);
            unitGo.name = "PreviewTroopUnit";
            unitGo.transform.localPosition = Vector3.zero;
            unitGo.transform.localRotation = Quaternion.identity;
            var appearance = unitGo.GetComponent<ModularHeroAppearance>();
            if (appearance != null)
            {
                var firstDef = new CustomTroopDef();
                firstDef.EnsureLookDefaults();
                appearance.Apply(firstDef.ToHeroRecipe());
                appearance.EnsureIdlePose();
            }

            // Dramatic 3-point armory lighting matching CharacterForge
            AddLight("KeyLight", new Color(1.0f, 0.89f, 0.72f), 2.15f, Quaternion.Euler(28f, -38f, 0f), LightShadows.Soft);
            AddLight("RimLight", new Color(0.45f, 0.72f, 0.78f), 1.40f, Quaternion.Euler(18f, 145f, 0f), LightShadows.None);
            AddLight("FillLight", new Color(0.82f, 0.72f, 0.62f), 0.58f, Quaternion.Euler(10f, 35f, 0f), LightShadows.None);

            // Camera framed slightly right so warrior/horse sits in the open left-center viewport
            var camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.068f, 0.058f, 0.050f, 1f);
            cam.fieldOfView = 36f;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 45f;
            camGo.AddComponent<AudioListener>();
            camGo.transform.position = new Vector3(0.62f, 1.22f, -4.35f);
            camGo.transform.LookAt(new Vector3(0.62f, 1.04f, 0f));

            // Controller
            var ctrlGo = new GameObject("TroopForgeController");
            var ctrl = ctrlGo.AddComponent<TroopForgeController>();
            var so = new SerializedObject(ctrl);
            so.FindProperty("forgeCamera").objectReferenceValue = cam;
            so.FindProperty("pedestalRoot").objectReferenceValue = pedestal;
            so.FindProperty("previewUnit").objectReferenceValue = appearance;
            so.FindProperty("previewHorseObject").objectReferenceValue = horseGo;
            so.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.SaveScene(scene, ScenePath);
            RegisterInBuildSettings();
            AssetDatabase.SaveAssets();
            Debug.Log("[TroopForgeSetup] TroopForge scene built and registered.");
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

        public static void RegisterInBuildSettings()
        {
            var scenes = EditorBuildSettings.scenes;
            if (scenes.Any(s => s.path == ScenePath)) return;
            EditorBuildSettings.scenes = scenes.Append(new EditorBuildSettingsScene(ScenePath, true)).ToArray();
        }
    }
}
