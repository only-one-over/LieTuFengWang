using System.IO;
using UnityEditor;
using UnityEngine;

namespace RiverMarch.Editor
{
    /// <summary>
    /// Applies mobile-first texture compression & size limits (Android & iOS ASTC)
    /// across heavy 2K PBR terrain, MeadowPBR, and VFX textures so VRAM, bandwidth,
    /// and thermal load drop sharply with minimal visual change on mobile screens.
    /// </summary>
    public static class MobileTextureOptimizeSetup
    {
        private static readonly string[] TerrainDirs =
        {
            "Assets/ThirdParty/PBRTerrain",
            "Assets/ThirdParty/Synty/MeadowPBR",
        };

        [MenuItem("RiverMarch/Mobile/Optimize Texture Import (ASTC)")]
        public static void ApplyAll()
        {
            int updated = 0;
            foreach (string dir in TerrainDirs)
            {
                if (!Directory.Exists(dir)) continue;
                foreach (string file in Directory.GetFiles(dir, "*.png"))
                {
                    string assetPath = file.Replace('\\', '/');
                    bool isNormal = assetPath.IndexOf("Normal", System.StringComparison.OrdinalIgnoreCase) >= 0;
                    if (ApplyPlatformLimits(assetPath, 1024, isNormal ? TextureImporterFormat.ASTC_4x4 : TextureImporterFormat.ASTC_6x6))
                        updated++;
                }
            }

            const string vfxDir = "Assets/Resources/VFX";
            if (Directory.Exists(vfxDir))
            {
                foreach (string file in Directory.GetFiles(vfxDir, "*.png"))
                {
                    string assetPath = file.Replace('\\', '/');
                    if (ApplyPlatformLimits(assetPath, 512, TextureImporterFormat.ASTC_6x6))
                        updated++;
                }
            }

            if (updated > 0) AssetDatabase.SaveAssets();
            Debug.Log($"[MobileTextureOptimizeSetup] Applied Android/iOS ASTC overrides on {updated} textures.");
        }

        private static bool ApplyPlatformLimits(string assetPath, int maxSize, TextureImporterFormat fmt)
        {
            var imp = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (imp == null) return false;
            bool dirty = false;

            foreach (string platform in new[] { "Android", "iPhone" })
            {
                var ps = imp.GetPlatformTextureSettings(platform);
                if (!ps.overridden || ps.maxTextureSize != maxSize || ps.format != fmt)
                {
                    ps.name = platform;
                    ps.overridden = true;
                    ps.maxTextureSize = maxSize;
                    ps.format = fmt;
                    ps.compressionQuality = 50;
                    imp.SetPlatformTextureSettings(ps);
                    dirty = true;
                }
            }

            if (dirty) imp.SaveAndReimport();
            return dirty;
        }
    }
}
