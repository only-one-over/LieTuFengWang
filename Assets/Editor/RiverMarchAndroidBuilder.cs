using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace RiverMarch.Editor
{
    /// <summary>
    /// One-click reproducible Android APK builder for RiverMarch.
    /// Supports both Editor menu items and headless CLI invocation.
    /// </summary>
    public static class RiverMarchAndroidBuilder
    {
        private const string DefaultPackageId = "com.rivermarch.game";
        private const string DefaultApkPath = "Builds/RiverMarch_Android.apk";
        private const string DevApkPath = "Builds/RiverMarch_Android_Dev.apk";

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

            // Ensure sane Android player settings (replace Unity template defaults only).
            string currentId = PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android);
            if (string.IsNullOrEmpty(currentId) || currentId == "com.UnityTechnologies.URPBlank")
            {
                PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, DefaultPackageId);
            }

            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.LandscapeLeft;
            PlayerSettings.allowedAutorotateToPortrait = false;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
            PlayerSettings.allowedAutorotateToLandscapeLeft = true;
            PlayerSettings.allowedAutorotateToLandscapeRight = true;
            EditorUserBuildSettings.buildAppBundle = false;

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
