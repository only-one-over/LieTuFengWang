using NUnit.Framework;
using RiverMarch.Mobile;
using UnityEditor;
using UnityEditor.Android;
using UnityEditor.Build;
using UnityEngine;
using UnityEngine.Rendering;

namespace RiverMarch.Tests.EditMode
{
    public sealed class MobileSchedulingEditModeTests
    {
        [Test]
        public void AndroidBuildSettings_IconAndCpuGpuScheduling_AreConfigured()
        {
            Assert.AreEqual("裂土封王", PlayerSettings.productName, "ProductName must be 裂土封王.");
            Assert.IsTrue(PlayerSettings.GetMobileMTRendering(NamedBuildTarget.Android), "Android Multithreaded Rendering must be enabled.");
            Assert.IsTrue(PlayerSettings.graphicsJobs, "Graphics Jobs must be enabled for Vulkan multicore command recording.");
            Assert.AreEqual(GraphicsJobMode.Native, PlayerSettings.graphicsJobMode, "GraphicsJobMode must be Native.");
            Assert.AreEqual(MeshDeformation.GPU, PlayerSettings.meshDeformation, "GPU Mesh Deformation / Skinning must be enabled.");
            Assert.IsTrue(PlayerSettings.Android.optimizedFramePacing, "Android Swappy (Optimized Frame Pacing) must be enabled.");
            Assert.IsTrue(PlayerSettings.vulkanEnablePreTransform, "Vulkan Pre-Transform must be enabled to eliminate landscape rotation blit.");
            Assert.IsTrue(PlayerSettings.vulkanEnableLateAcquireNextImage, "Vulkan Late Acquire Next Image must be enabled.");

            GraphicsDeviceType[] apis = PlayerSettings.GetGraphicsAPIs(BuildTarget.Android);
            Assert.IsNotNull(apis);
            Assert.GreaterOrEqual(apis.Length, 2);
            Assert.AreEqual(GraphicsDeviceType.Vulkan, apis[0], "Android primary Graphics API must be Vulkan.");
            Assert.AreEqual(GraphicsDeviceType.OpenGLES3, apis[1], "Android fallback Graphics API must be OpenGLES3.");

            Texture2D icon = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/Icons/AppIcon_LieTuFengWang.png");
            Assert.IsNotNull(icon, "AppIcon_LieTuFengWang.png must exist.");

            Texture2D[] defaultIcons = PlayerSettings.GetIcons(NamedBuildTarget.Unknown, IconKind.Any);
            Assert.IsNotNull(defaultIcons);
            Assert.Greater(defaultIcons.Length, 0);
            Assert.AreEqual(icon, defaultIcons[0], "Default app icon must point to AppIcon_LieTuFengWang.png.");

            PlatformIcon[] adaptive = PlayerSettings.GetPlatformIcons(NamedBuildTarget.Android, AndroidPlatformIconKind.Adaptive);
            Assert.IsNotNull(adaptive);
            Assert.Greater(adaptive.Length, 0);
            Assert.AreEqual(icon, adaptive[0].GetTexture(0), "Android Adaptive icon background must point to AppIcon_LieTuFengWang.png.");
            Assert.AreEqual(icon, adaptive[0].GetTexture(1), "Android Adaptive icon foreground must point to AppIcon_LieTuFengWang.png.");
        }

        [Test]
        public void MobileUrpAsset_AndQualityManager_EliminateTbdrWaste_AndSupportHighRefresh()
        {
            Object mobileUrp = AssetDatabase.LoadAssetAtPath<Object>("Assets/Settings/Mobile_RPAsset.asset");
            Assert.IsNotNull(mobileUrp, "Mobile_RPAsset.asset must load cleanly.");
            var so = new SerializedObject(mobileUrp);
            SerializedProperty scaleProp = so.FindProperty("m_RenderScale");
            SerializedProperty storeProp = so.FindProperty("m_StoreActionsOptimization");
            Assert.IsNotNull(scaleProp);
            Assert.IsNotNull(storeProp);
            Assert.AreEqual(1.0f, scaleProp.floatValue, 0.001f, "Mobile URP default renderScale must be 1.0 (avoid redundant 0.99 upscale blit).");
            Assert.AreEqual(1, storeProp.intValue, "Mobile URP must use StoreActionsOptimization.Discard (1) to save TBDR GPU bandwidth.");

            Assert.AreEqual(30, QualityManager.ResolveTargetFps(MobileQualityTier.Low));
            Assert.AreEqual(60, QualityManager.ResolveTargetFps(MobileQualityTier.Medium));
            Assert.GreaterOrEqual(QualityManager.ResolveTargetFps(MobileQualityTier.High), 60);
            Assert.LessOrEqual(QualityManager.ResolveTargetFps(MobileQualityTier.High), 90);
            Assert.GreaterOrEqual(QualityManager.ResolveTargetFps(MobileQualityTier.Ultra), 60);
            Assert.LessOrEqual(QualityManager.ResolveTargetFps(MobileQualityTier.Ultra), 120);
        }
    }
}
