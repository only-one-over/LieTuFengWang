using System.Collections.Generic;
using System.IO;
using RiverMarch.Campaign;
using UnityEditor;
using UnityEngine;

namespace RiverMarch.Editor
{
    /// <summary>
    /// Bakes 1024x1024 Linear RGBA32 WorldRoadDataMap for both multi-layer terrain road rendering
    /// and seamless settlement/bridgehead approaches (ZERO floating road ribbons!):
    /// - R: Normalized distance to nearest road centerline (0 = center, 1 = >= 3.2m world away)
    /// - G: Road tier (1.0 = Main Imperial Highway, 0.5 = Rural Dirt Road, 0.0 = Wilderness)
    /// - B: Settlement Plaza / Bridgehead Approach mask (1.0 = stone/packed apron, 0.0 = open)
    /// - A: Normalized distance to water edge (0 = shore, 1 = inland >= 3.6m world away)
    /// </summary>
    public static class WorldRoadDataBaker
    {
        public const string OutputPath = "Assets/ThirdParty/WorldMapFX/Masks/WorldRoadDataMap.png";
        public const int Resolution = 1024;
        public static readonly Vector4 DataBounds = WorldWaterDataBaker.DataBounds; // (-104, -86, 208, 172)

        private const float RoadNormDist = 3.2f;
        private const float WaterNormDist = 3.6f;

        public static bool IsMainHighway(CampaignState state, int idxA, int idxB)
        {
            if (state == null || state.cities == null) return false;
            if (idxA < 0 || idxB < 0 || idxA >= state.cities.Count || idxB >= state.cities.Count) return false;
            var ka = state.cities[idxA].kind;
            var kb = state.cities[idxB].kind;
            bool aMajor = ka == SettlementKind.City || ka == SettlementKind.Castle;
            bool bMajor = kb == SettlementKind.City || kb == SettlementKind.Castle;
            return aMajor && bMajor;
        }

        [MenuItem("RiverMarch/World/Bake WorldRoadDataMap (1024x1024)")]
        public static Texture2D BakeMenu()
        {
            return Bake(CampaignRules.CreateInitialCampaign(0), null);
        }

        public static Texture2D Bake(CampaignState state, List<(Vector3 a, Vector3 b, bool eastern)> bridgeSpans)
        {
            string dir = Path.GetDirectoryName(OutputPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

            // Pre-sample world-space road segments with tier
            var segs = new List<(Vector2 a, Vector2 b, bool main)>(1024);
            int rCount = CampaignCatalog.Roads.GetLength(0);
            for (int r = 0; r < rCount; r++)
            {
                int i = CampaignCatalog.Roads[r, 0];
                int j = CampaignCatalog.Roads[r, 1];
                if (i >= state.cities.Count || j >= state.cities.Count) continue;
                bool main = IsMainHighway(state, i, j);
                Vector2 p0 = new(state.cities[i].x, state.cities[i].y);
                Vector2 p2 = new(state.cities[j].x, state.cities[j].y);
                Vector2 chord = p2 - p0;
                float dist = chord.magnitude;
                if (dist < 1f) continue;
                Vector2 perp = new(-chord.y / dist, chord.x / dist);
                float bendSign = ((r * 7 + i * 3 + j) % 2 == 0) ? 1f : -1f;
                float bendAmt = Mathf.Min(34f, dist * 0.14f) * bendSign;
                Vector2 p1 = (p0 + p2) * 0.5f + perp * bendAmt;

                int steps = Mathf.Max(10, Mathf.CeilToInt(dist / 14f));
                Vector2 prev = new(CampaignReliefMath.ToWorldX(p0.x), CampaignReliefMath.ToWorldZ(p0.y));
                for (int k = 1; k <= steps; k++)
                {
                    float t = k / (float)steps;
                    float u = 1f - t;
                    Vector2 mp = u * u * p0 + 2f * u * t * p1 + t * t * p2;
                    Vector2 cur = new(CampaignReliefMath.ToWorldX(mp.x), CampaignReliefMath.ToWorldZ(mp.y));
                    segs.Add((prev, cur, main));
                    prev = cur;
                }
            }

            // Collect plaza circles & bridgehead approach aprons (world XZ, radius)
            var aprons = new List<Vector3>(96);
            for (int i = 0; i < state.cities.Count; i++)
            {
                var c = state.cities[i];
                float r = c.kind switch
                {
                    SettlementKind.City => 3.1f,
                    SettlementKind.Castle => 2.2f,
                    SettlementKind.Relic => 2.0f,
                    _ => 1.65f
                };
                aprons.Add(new Vector3(CampaignReliefMath.ToWorldX(c.x), CampaignReliefMath.ToWorldZ(c.y), r));
            }
            if (bridgeSpans != null)
            {
                for (int i = 0; i < bridgeSpans.Count; i++)
                {
                    aprons.Add(new Vector3(bridgeSpans[i].a.x, bridgeSpans[i].a.z, 1.55f));
                    aprons.Add(new Vector3(bridgeSpans[i].b.x, bridgeSpans[i].b.z, 1.55f));
                }
            }

            float minX = DataBounds.x, minZ = DataBounds.y, width = DataBounds.z, depth = DataBounds.w;
            var segArr = segs.ToArray();
            var aprArr = aprons.ToArray();

            // Pre-bucket segments into a 64x64 spatial grid so 1024x1024 bake finishes in < 150ms!
            const int G = 64;
            var buckets = new List<int>[G * G];
            for (int s = 0; s < segArr.Length; s++)
            {
                float sx0 = Mathf.Min(segArr[s].a.x, segArr[s].b.x) - RoadNormDist - 0.5f;
                float sx1 = Mathf.Max(segArr[s].a.x, segArr[s].b.x) + RoadNormDist + 0.5f;
                float sz0 = Mathf.Min(segArr[s].a.y, segArr[s].b.y) - RoadNormDist - 0.5f;
                float sz1 = Mathf.Max(segArr[s].a.y, segArr[s].b.y) + RoadNormDist + 0.5f;
                int gx0 = Mathf.Clamp(Mathf.FloorToInt(((sx0 - minX) / width) * G), 0, G - 1);
                int gx1 = Mathf.Clamp(Mathf.FloorToInt(((sx1 - minX) / width) * G), 0, G - 1);
                int gz0 = Mathf.Clamp(Mathf.FloorToInt(((sz0 - minZ) / depth) * G), 0, G - 1);
                int gz1 = Mathf.Clamp(Mathf.FloorToInt(((sz1 - minZ) / depth) * G), 0, G - 1);
                for (int gz = gz0; gz <= gz1; gz++)
                {
                    for (int gx = gx0; gx <= gx1; gx++)
                    {
                        int bi = gz * G + gx;
                        if (buckets[bi] == null) buckets[bi] = new List<int>(8);
                        buckets[bi].Add(s);
                    }
                }
            }

            var tex = new Texture2D(Resolution, Resolution, TextureFormat.RGBA32, false, true);
            var px = new Color32[Resolution * Resolution];

            for (int y = 0; y < Resolution; y++)
            {
                float wz = minZ + ((y + 0.5f) / Resolution) * depth;
                float my = CampaignReliefMath.ToMapY(wz);
                int gz = Mathf.Clamp(Mathf.FloorToInt(((wz - minZ) / depth) * G), 0, G - 1);

                for (int x = 0; x < Resolution; x++)
                {
                    float wx = minX + ((x + 0.5f) / Resolution) * width;
                    float mx = CampaignReliefMath.ToMapX(wx);
                    int gx = Mathf.Clamp(Mathf.FloorToInt(((wx - minX) / width) * G), 0, G - 1);

                    float bestDistSq = RoadNormDist * RoadNormDist * 4f;
                    float bestTier = 0f;
                    var list = buckets[gz * G + gx];
                    if (list != null)
                    {
                        for (int k = 0; k < list.Count; k++)
                        {
                            var sg = segArr[list[k]];
                            Vector2 ab = sg.b - sg.a;
                            float denom = ab.x * ab.x + ab.y * ab.y;
                            float t = denom > 1e-6f ? Mathf.Clamp01(((wx - sg.a.x) * ab.x + (wz - sg.a.y) * ab.y) / denom) : 0f;
                            float dx = wx - (sg.a.x + ab.x * t);
                            float dz = wz - (sg.a.y + ab.y * t);
                            float d2 = dx * dx + dz * dz;
                            if (d2 < bestDistSq)
                            {
                                bestDistSq = d2;
                                bestTier = sg.main ? 1.0f : 0.5f;
                            }
                        }
                    }

                    float rDist = Mathf.Sqrt(bestDistSq);
                    float rNorm = Mathf.Clamp01(rDist / RoadNormDist);
                    float gTier = rNorm < 0.98f ? bestTier : 0f;

                    float plaza = 0f;
                    for (int a = 0; a < aprArr.Length; a++)
                    {
                        float dx = wx - aprArr[a].x;
                        float dz = wz - aprArr[a].y;
                        float rad = aprArr[a].z;
                        float d = Mathf.Sqrt(dx * dx + dz * dz);
                        if (d < rad * 1.35f)
                        {
                            float t = Mathf.Clamp01((d - rad * 0.55f) / (rad * 0.80f));
                            float v = 1f - t * t * (3f - 2f * t);
                            if (v > plaza) plaza = v;
                        }
                    }

                    float wSdfWorld = Mathf.Max(0f, CampaignReliefMath.WaterSdf(mx, my)) * CampaignReliefMath.Unit;
                    float aWater = Mathf.Clamp01(wSdfWorld / WaterNormDist);

                    px[y * Resolution + x] = new Color32(
                        (byte)Mathf.RoundToInt(rNorm * 255f),
                        (byte)Mathf.RoundToInt(gTier * 255f),
                        (byte)Mathf.RoundToInt(plaza * 255f),
                        (byte)Mathf.RoundToInt(aWater * 255f));
                }
            }

            tex.SetPixels32(px);
            tex.Apply(false, false);
            File.WriteAllBytes(Path.GetFullPath(OutputPath), tex.EncodeToPNG());
            Object.DestroyImmediate(tex);

            AssetDatabase.ImportAsset(OutputPath, ImportAssetOptions.ForceUpdate);
            var ti = AssetImporter.GetAtPath(OutputPath) as TextureImporter;
            if (ti != null)
            {
                ti.textureType = TextureImporterType.Default;
                ti.sRGBTexture = false; // MANDATORY Linear data map!
                ti.alphaSource = TextureImporterAlphaSource.FromInput;
                ti.alphaIsTransparency = false;
                ti.filterMode = FilterMode.Bilinear;
                ti.wrapMode = TextureWrapMode.Clamp;
                ti.mipmapEnabled = false;
                ti.maxTextureSize = Resolution;
                ti.textureCompression = TextureImporterCompression.Uncompressed;
                ti.SaveAndReimport();
            }

            Debug.Log($"[WorldRoadDataBaker] Baked 1024x1024 Linear RGBA32 WorldRoadDataMap -> {OutputPath}");
            return AssetDatabase.LoadAssetAtPath<Texture2D>(OutputPath);
        }
    }
}
