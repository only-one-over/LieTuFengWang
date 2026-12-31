using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Android;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering;

namespace RiverMarch.Editor
{
    /// <summary>
    /// One-click reproducible Android APK builder for RiverMarch.
    /// Supports both Editor menu items and headless CLI invocation.
    /// </summary>
    public static class RiverMarchAndroidBuilder
    {
        private const string DefaultProductName = "裂土封王";
        private const string DefaultPackageId = "com.rivermarch.game";
        private const string DefaultApkPath = "Builds/裂土封王.apk";
        private const string DevApkPath = "Builds/裂土封王_Dev.apk";
        private const string AppIconAssetPath = "Assets/Art/Icons/AppIcon_LieTuFengWang.png";

        [MenuItem("RiverMarch/Build/Apply Android Icon & Performance Settings")]
        public static void ApplyAndroidBuildSettings()
        {
            if (PlayerSettings.productName != DefaultProductName)
            {
                PlayerSettings.productName = DefaultProductName;
            }
            string currentId = PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android);
            if (string.IsNullOrEmpty(currentId) || currentId == "com.UnityTechnologies.URPBlank")
            {
                PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, DefaultPackageId);
            }

            // CPU / GPU scheduling & cross-device Vulkan/Swappy configuration
            // Keep vulkanEnablePreTransform & vulkanEnableLateAcquireNextImage OFF:
            // On Snapdragon 8 Gen 3 / Adreno 750 portrait-native screens rotated to landscape,
            // Unity 6 URP 17 RenderGraph + PreTransform crops the viewport to the physical short edge (half-screen).
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.SetMobileMTRendering(NamedBuildTarget.Android, true);
            PlayerSettings.graphicsJobs = true;
            PlayerSettings.graphicsJobMode = GraphicsJobMode.Native;
            PlayerSettings.meshDeformation = MeshDeformation.GPU;
            PlayerSettings.Android.optimizedFramePacing = true;
            PlayerSettings.vulkanEnablePreTransform = false;
            PlayerSettings.vulkanEnableLateAcquireNextImage = false;
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[]
            {
                GraphicsDeviceType.Vulkan,
                GraphicsDeviceType.OpenGLES3
            });

            PlayerSettings.defaultInterfaceOrientation = UIOrientation.LandscapeLeft;
            PlayerSettings.allowedAutorotateToPortrait = false;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
            PlayerSettings.allowedAutorotateToLandscapeLeft = true;
            PlayerSettings.allowedAutorotateToLandscapeRight = true;
            PlayerSettings.Android.resizeableActivity = true;
            EditorUserBuildSettings.buildAppBundle = false;

            ApplyAppIcon();
            AssetDatabase.SaveAssets();
            Debug.Log("[RiverMarchBuild] Applied Android App Icon + cross-device CPU/GPU scheduling settings (GraphicsJobs=Native, Swappy=ON, Vulkan PreTransform=OFF).");
        }

        private static void ApplyAppIcon()
        {
            if (!File.Exists(Path.GetFullPath(AppIconAssetPath)))
            {
                Debug.LogWarning($"[RiverMarchBuild] App icon asset missing: {AppIconAssetPath}");
                return;
            }

            AssetDatabase.ImportAsset(AppIconAssetPath, ImportAssetOptions.ForceSynchronousImport);
            if (AssetImporter.GetAtPath(AppIconAssetPath) is TextureImporter ti)
            {
                bool dirty = false;
                if (ti.textureType != TextureImporterType.Default) { ti.textureType = TextureImporterType.Default; dirty = true; }
                if (ti.mipmapEnabled) { ti.mipmapEnabled = false; dirty = true; }
                if (ti.maxTextureSize != 1024) { ti.maxTextureSize = 1024; dirty = true; }
                if (ti.npotScale != TextureImporterNPOTScale.None) { ti.npotScale = TextureImporterNPOTScale.None; dirty = true; }
                if (ti.textureCompression != TextureImporterCompression.Uncompressed) { ti.textureCompression = TextureImporterCompression.Uncompressed; dirty = true; }
                if (dirty) ti.SaveAndReimport();
            }

            Texture2D iconTex = AssetDatabase.LoadAssetAtPath<Texture2D>(AppIconAssetPath);
            if (iconTex == null) return;

            PlayerSettings.SetIcons(NamedBuildTarget.Unknown, new[] { iconTex }, IconKind.Any);

            PlatformIcon[] adaptiveIcons = PlayerSettings.GetPlatformIcons(NamedBuildTarget.Android, AndroidPlatformIconKind.Adaptive);
            if (adaptiveIcons != null && adaptiveIcons.Length > 0)
            {
                for (int i = 0; i < adaptiveIcons.Length; i++)
                {
                    int layers = Mathf.Max(3, adaptiveIcons[i].maxLayerCount);
                    var texs = new Texture2D[layers];
                    texs[0] = iconTex;
                    texs[1] = iconTex;
                    adaptiveIcons[i].SetTextures(texs);
                }
                PlayerSettings.SetPlatformIcons(NamedBuildTarget.Android, AndroidPlatformIconKind.Adaptive, adaptiveIcons);
            }
        }

        [MenuItem("RiverMarch/Build/Android APK")]
        public static void BuildApk()
        {
            BuildInternal(DefaultApkPath, development: false);
        }

        [MenuItem("RiverMarch/Build/Android APK (Development)")]
        public static void BuildApkDevelopment()
        {
            BuildInternal(DevApkPath, development: true);
        }

        private static void BuildInternal(string outputPath, bool development)
        {
            string[] scenes = EditorBuildSettings.scenes
                .Where(s => s != null && s.enabled && File.Exists(s.path))
                .Select(s => s.path)
                .ToArray();

            if (scenes.Length == 0)
            {
                throw new InvalidOperationException("[RiverMarchBuild] No enabled scenes found in EditorBuildSettings.");
            }

            string fullOutputPath = Path.GetFullPath(outputPath);
            string outputDir = Path.GetDirectoryName(fullOutputPath);
            if (!string.IsNullOrEmpty(outputDir))
            {
                Directory.CreateDirectory(outputDir);
            }

            // Ensure sane Android player settings, App Icon, and CPU/GPU scheduling flags.
            ApplyAndroidBuildSettings();

            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
            {
                bool switched = EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android, BuildTarget.Android);
                if (!switched)
                {
                    throw new InvalidOperationException("[RiverMarchBuild] Failed to switch active build target to Android.");
                }
            }

            var options = BuildOptions.None;
            if (development)
            {
                options |= BuildOptions.Development | BuildOptions.AllowDebugging;
            }

            var buildPlayerOptions = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = fullOutputPath,
                target = BuildTarget.Android,
                options = options
            };

            Debug.Log($"[RiverMarchBuild] Starting Android APK build: {fullOutputPath} (dev={development}, scenes={scenes.Length}, id={PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android)}, backend=IL2CPP, arch=ARM64)");
            BuildReport report = BuildPipeline.BuildPlayer(buildPlayerOptions);
            BuildSummary summary = report.summary;

            if (summary.result == BuildResult.Succeeded)
            {
                double sizeMb = summary.totalSize / (1024.0 * 1024.0);
                Debug.Log($"[RiverMarchBuild] SUCCEEDED: {fullOutputPath} ({sizeMb:F1} MB, time={summary.totalTime.TotalSeconds:F1}s, warnings={summary.totalWarnings}, errors={summary.totalErrors})");
            }
            else
            {
                Debug.LogError($"[RiverMarchBuild] FAILED: result={summary.result}, errors={summary.totalErrors}, warnings={summary.totalWarnings}");
                if (Application.isBatchMode)
                {
                    EditorApplication.Exit(1);
                }
            }
        }
    }
}
