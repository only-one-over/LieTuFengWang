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
            Assert.IsFalse(PlayerSettings.vulkanEnablePreTransform, "Vulkan Pre-Transform must stay disabled to prevent Adreno portrait-to-landscape half-screen clipping.");
            Assert.IsFalse(PlayerSettings.vulkanEnableLateAcquireNextImage, "Vulkan Late Acquire Next Image must stay disabled for cross-GPU stability.");
            Assert.IsTrue(PlayerSettings.Android.resizeableActivity, "Android resizeableActivity must be enabled to prevent Android 12-16 / HyperOS size-compat half-screen letterboxing.");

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
        public void MobileUrpAsset_AndQualityManager_StayAdrenoSafe_AndSupportHighRefresh()
        {
            Object mobileUrp = AssetDatabase.LoadAssetAtPath<Object>("Assets/Settings/Mobile_RPAsset.asset");
            Assert.IsNotNull(mobileUrp, "Mobile_RPAsset.asset must load cleanly.");
            var so = new SerializedObject(mobileUrp);
            SerializedProperty scaleProp = so.FindProperty("m_RenderScale");
            SerializedProperty storeProp = so.FindProperty("m_StoreActionsOptimization");
            Assert.IsNotNull(scaleProp);
            Assert.IsNotNull(storeProp);
            Assert.AreEqual(0.99f, scaleProp.floatValue, 0.001f, "Mobile URP default renderScale must be 0.99 to guarantee Adreno Vulkan full-screen blit.");
            Assert.AreEqual(0, storeProp.intValue, "Mobile URP must use StoreActionsOptimization.Auto (0) for cross-driver Vulkan safety.");

            Assert.AreEqual(0.99f, QualityManager.ResolveMobileSafeRenderScale(1.0f, true), 0.0001f);
            Assert.AreEqual(1.0f, QualityManager.ResolveMobileSafeRenderScale(1.0f, false), 0.0001f);
            Assert.AreEqual(0.88f, QualityManager.ResolveMobileSafeRenderScale(0.88f, true), 0.0001f);

            Assert.AreEqual(30, QualityManager.ResolveTargetFps(MobileQualityTier.Low));
            Assert.AreEqual(60, QualityManager.ResolveTargetFps(MobileQualityTier.Medium));
            Assert.GreaterOrEqual(QualityManager.ResolveTargetFps(MobileQualityTier.High), 60);
            Assert.LessOrEqual(QualityManager.ResolveTargetFps(MobileQualityTier.High), 90);
            Assert.GreaterOrEqual(QualityManager.ResolveTargetFps(MobileQualityTier.Ultra), 60);
            Assert.LessOrEqual(QualityManager.ResolveTargetFps(MobileQualityTier.Ultra), 120);
        }

        [Test]
        public void MultiDeviceUiAdaptation_HandlesUltrawideTabletPortrait_AndTransposedSafeArea()
        {
            Vector2 refRes = new Vector2(1280f, 720f);
            // Xiaomi 14 landscape (2670x1200, ~20:9) -> match height (1f)
            Assert.AreEqual(1f, AdaptiveCanvasScaler.ComputeMatchWidthOrHeight(2670, 1200, refRes), 0.001f);
            // Standard 16:9 (1920x1080) -> match height (1f)
            Assert.AreEqual(1f, AdaptiveCanvasScaler.ComputeMatchWidthOrHeight(1920, 1080, refRes), 0.001f);
            // Tablet 4:3 (1600x1200) -> match width (0f)
            Assert.AreEqual(0f, AdaptiveCanvasScaler.ComputeMatchWidthOrHeight(1600, 1200, refRes), 0.001f);
            // Portrait / foldable square (1200x2670, 1800x1800) -> match width (0f)
            Assert.AreEqual(0f, AdaptiveCanvasScaler.ComputeMatchWidthOrHeight(1200, 2670, refRes), 0.001f);
            Assert.AreEqual(0f, AdaptiveCanvasScaler.ComputeMatchWidthOrHeight(1800, 1800, refRes), 0.001f);

            // HyperOS/MIUI transposed safeArea bug: landscape Screen (2670x1200) receiving stale portrait safeArea (1200x2670)
            SafeAreaFitter.ComputeSafeAnchors(2670, 1200, new Rect(0, 0, 1200, 2670), out Vector2 badMin, out Vector2 badMax);
            Assert.AreEqual(Vector2.zero, badMin, "Transposed safeArea must fall back to full screen min.");
            Assert.AreEqual(Vector2.one, badMax, "Transposed safeArea must fall back to full screen max.");

            // Valid Xiaomi 14 landscape notch safeArea (e.g. 110px left cutout)
            SafeAreaFitter.ComputeSafeAnchors(2670, 1200, new Rect(110, 0, 2560, 1200), out Vector2 okMin, out Vector2 okMax);
            Assert.AreEqual(110f / 2670f, okMin.x, 0.001f);
            Assert.AreEqual(1f, okMax.x, 0.001f);
            Assert.AreEqual(0f, okMin.y, 0.001f);
            Assert.AreEqual(1f, okMax.y, 0.001f);
        }
    }
}
