using System.IO;
using RiverMarch.Campaign;
using UnityEditor;
using UnityEngine;

namespace RiverMarch.Editor
{
    /// <summary>
    /// Module 3: Bakes a lightweight 512x512 2D Distance Mask Texture2D for the WorldMap terrain & road shaders:
    /// - R channel: normalized distance to nearest water/river (0 = water edge, 1 = far inland)
    /// - G channel: normalized distance to nearest road centerline (0 = road center, 1 = away from road)
    /// </summary>
    public static class WorldMapMaskBaker
    {
        public const string MaskPath = "Assets/ThirdParty/WorldMapFX/Masks/WorldMapDistanceMask.png";
        private const int Res = 512;

        [MenuItem("RiverMarch/World/Bake Distance Mask (512x512)")]
        public static Texture2D BakeDistanceMaskMenu()
        {
            return BakeDistanceMask(CampaignRules.CreateInitialCampaign(0));
        }

        public static Texture2D BakeDistanceMask(CampaignState state)
        {
            string dir = Path.GetDirectoryName(MaskPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

            var tex = new Texture2D(Res, Res, TextureFormat.RGB24, false, true)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            var px = new Color32[Res * Res];

            // Pre-sample exact continent world bounds ([-88..88] x [-71.88..71.88])
            float wMinX = CampaignReliefMath.ToWorldX(0f);
            float wMaxX = CampaignReliefMath.ToWorldX(CampaignConstants.MapWidth);
            float wMinZ = CampaignReliefMath.ToWorldZ(CampaignConstants.MapHeight); // South
            float wMaxZ = CampaignReliefMath.ToWorldZ(0f);                           // North

            // Pre-compute curved Bezier road polylines for fast exact G-channel distance
            var roadPts = BuildRoadPolylineSamples(state);

            for (int y = 0; y < Res; y++)
            {
                float vz = y / (float)(Res - 1);
                float wz = Mathf.Lerp(wMinZ, wMaxZ, vz);
                float my = CampaignReliefMath.ToMapY(wz);

                for (int x = 0; x < Res; x++)
                {
                    float ux = x / (float)(Res - 1);
                    float wx = Mathf.Lerp(wMinX, wMaxX, ux);
                    float mx = CampaignReliefMath.ToMapX(wx);

                    float wSdf = CampaignReliefMath.WaterSdf(mx, my);
                    float rDist = Mathf.Clamp01(Mathf.Max(0f, wSdf) / 26f);

                    float bestRoadSq = 99999f;
                    for (int i = 0; i < roadPts.Length; i++)
                    {
                        float dx = mx - roadPts[i].x;
                        float dy = my - roadPts[i].y;
                        float d2 = dx * dx + dy * dy;
                        if (d2 < bestRoadSq) bestRoadSq = d2;
                    }
                    float gDist = Mathf.Clamp01(Mathf.Sqrt(bestRoadSq) / 22f);

                    px[y * Res + x] = new Color32(
                        (byte)Mathf.RoundToInt(rDist * 255f),
                        (byte)Mathf.RoundToInt(gDist * 255f),
                        255,
                        255);
                }
            }

            tex.SetPixels32(px);
            tex.Apply(false, false);
            File.WriteAllBytes(Path.GetFullPath(MaskPath), tex.EncodeToPNG());
            Object.DestroyImmediate(tex);

            AssetDatabase.ImportAsset(MaskPath, ImportAssetOptions.ForceUpdate);
            var ti = AssetImporter.GetAtPath(MaskPath) as TextureImporter;
            if (ti != null)
            {
                ti.sRGBTexture = false;
                ti.wrapMode = TextureWrapMode.Clamp;
                ti.filterMode = FilterMode.Bilinear;
                ti.mipmapEnabled = false;
                ti.maxTextureSize = 512;
                ti.textureCompression = TextureImporterCompression.Uncompressed;
                ti.SaveAndReimport();
            }

            Debug.Log($"[WorldMapMaskBaker] Baked 512x512 distance mask (R=Water, G=Road) -> {MaskPath}");
            return AssetDatabase.LoadAssetAtPath<Texture2D>(MaskPath);
        }

        private static Vector2[] BuildRoadPolylineSamples(CampaignState state)
        {
            var list = new System.Collections.Generic.List<Vector2>(2400);
            int rCount = CampaignCatalog.Roads.GetLength(0);
            for (int r = 0; r < rCount; r++)
            {
                int i = CampaignCatalog.Roads[r, 0];
                int j = CampaignCatalog.Roads[r, 1];
                if (i >= state.cities.Count || j >= state.cities.Count) continue;
                Vector2 p0 = new(state.cities[i].x, state.cities[i].y);
                Vector2 p2 = new(state.cities[j].x, state.cities[j].y);
                Vector2 chord = p2 - p0;
                float dist = chord.magnitude;
                if (dist < 1f) continue;
                Vector2 perp = new(-chord.y / dist, chord.x / dist);
                float bendSign = ((r * 7 + i * 3 + j) % 2 == 0) ? 1f : -1f;
                float bendAmt = Mathf.Min(34f, dist * 0.14f) * bendSign;
                Vector2 p1 = (p0 + p2) * 0.5f + perp * bendAmt;
                int steps = Mathf.Max(8, Mathf.CeilToInt(dist / 10f));
                for (int k = 0; k <= steps; k++)
                {
                    float t = k / (float)steps;
                    float u = 1f - t;
                    list.Add(u * u * p0 + 2f * u * t * p1 + t * t * p2);
                }
            }
            return list.ToArray();
        }
    }
}
