using System.Collections.Generic;
using System.IO;
using RiverMarch.City;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace RiverMarch.Editor
{
    /// <summary>
    /// Creates Assets/Scenes/CityBuilder.unity and registers it in EditorBuildSettings.
    /// </summary>
    public static class CitySceneSetup
    {
        public const string ScenePath = "Assets/Scenes/CityBuilder.unity";

        [MenuItem("RiverMarch/City/Build CityBuilder Scene")]
        public static void BuildScene()
        {
            // Ensure catalog & ACES volume profile exist
            if (AssetDatabase.LoadAssetAtPath<CityBuildingCatalog>("Assets/Resources/City/CityBuildingCatalog.asset") == null)
                CityBuildingAssetSetup.BuildCatalog();
            else
                CityBuildingAssetSetup.ConfigureGround();
            CityBuildingAssetSetup.DressGatehouse();
            VolumeProfile cityProfile = CityLightingSetup.BuildOrUpdateVolumeProfile();

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            var cam = camGo.AddComponent<Camera>();
            RenderSettings.skybox = AssetDatabase.LoadAssetAtPath<Material>("Assets/Art/Environment/ThreeKingdoms_Sky.mat");
            cam.clearFlags = RenderSettings.skybox ? CameraClearFlags.Skybox : CameraClearFlags.SolidColor;
            cam.backgroundColor = CityLightingPreset.FogColor;
            cam.fieldOfView = 42f;
            cam.nearClipPlane = 0.2f;
            cam.farClipPlane = 460f;
            cam.allowHDR = true;
            var camData = camGo.AddComponent<UniversalAdditionalCameraData>();
            camData.renderPostProcessing = true;
            camData.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            camData.antialiasingQuality = AntialiasingQuality.High;
            camGo.AddComponent<AudioListener>();

            var sunGo = new GameObject("Directional Light");
            var sun = sunGo.AddComponent<Light>();
            sun.type = LightType.Directional;

            var volGo = new GameObject("Global Volume");
            var vol = volGo.AddComponent<Volume>();
            vol.isGlobal = true;
            vol.priority = 2f;
            vol.sharedProfile = cityProfile;

            CityLightingPreset.ApplyToActiveScene(sun, cam, cityProfile, createVolumeIfMissing: false);

            var esGo = new GameObject("EventSystem");
            esGo.AddComponent<EventSystem>();
            esGo.AddComponent<InputSystemUIInputModule>();

            var ctrlGo = new GameObject("CitySceneController");
            var ctrl = ctrlGo.AddComponent<CitySceneController>();
            var so = new SerializedObject(ctrl);
            so.FindProperty("cityCamera").objectReferenceValue = cam;
            so.FindProperty("sunLight").objectReferenceValue = sun;
            so.ApplyModifiedPropertiesWithoutUndo();

            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
            EditorSceneManager.SaveScene(scene, ScenePath);
            RegisterInBuildSettings(ScenePath);
            AssetDatabase.SaveAssets();
            Debug.Log($"[CitySceneSetup] Built and registered {ScenePath}");
        }

        private static void RegisterInBuildSettings(string path)
        {
            var list = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            for (int i = 0; i < list.Count; i++)
                if (list[i].path == path) return;
            list.Add(new EditorBuildSettingsScene(path, true));
            EditorBuildSettings.scenes = list.ToArray();
        }
    }
}
