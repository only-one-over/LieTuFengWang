using System;
using System.Collections.Generic;
using UnityEngine;

namespace RiverMarch.Campaign
{
    public struct RoadSegment
    {
        public float MapX;
        public float MapY;
        public float Height;
        public bool IsBridge;
        public float YawDeg;
        public float WorldLength;
    }

    /// <summary>
    /// Deterministic analytical 3D relief geography ported from E:\game\src\scenes\relief.ts.
    /// North is +Z, East is +X (right-handed China map orientation matching the PC campaign).
    /// </summary>
    public static class CampaignReliefMath
    {
        public const float Unit = 0.08f;
        public const float Tilt = 0.69f;
        public static readonly float Lift = Mathf.Sqrt(1f - Tilt * Tilt);

        public static float ToWorldX(float mapX) => (mapX - CampaignConstants.MapCenterX) * Unit;
        public static float ToWorldZ(float mapY) => -(mapY - CampaignConstants.MapCenterY) * Unit / Tilt;
        public static float ToMapX(float worldX) => worldX / Unit + CampaignConstants.MapCenterX;
        public static float ToMapY(float worldZ) => -worldZ * Tilt / Unit + CampaignConstants.MapCenterY;

        public static Vector3 ToWorldPos(CampaignState c, float mapX, float mapY, float extraHeight = 0f)
        {
            float h = Floor(c, mapX, mapY) + extraHeight;
            return new Vector3(ToWorldX(mapX), h * Unit, ToWorldZ(mapY));
        }

        private static float NormX(float x) => x * (1280f / CampaignConstants.MapWidth);
        private static float NormY(float y) => y * (720f / CampaignConstants.MapHeight);

        public static float Woodland(float x, float y)
        {
            float nx = NormX(x);
            float ny = NormY(y);
            return Mathf.Sin(nx * 0.035f + ny * 0.011f)
                 + Mathf.Cos(ny * 0.031f - nx * 0.009f)
                 + Mathf.Sin(nx * 0.066f + ny * 0.071f) * 0.55f;
        }

        public static float WaterSdf(float x, float y)
        {
            float nx = NormX(x);
            float ny = NormY(y);
            float eastCoast = 1165f + 42f * Mathf.Sin(ny * 0.018f) + 22f * Mathf.Cos(ny * 0.042f) + 38f * Mathf.Sin(ny * 0.007f);
            float westCoast = 18f + 26f * Mathf.Sin(ny * 0.016f) + 14f * Mathf.Cos(ny * 0.036f);
            float northCoast = 16f + 22f * Mathf.Sin(nx * 0.014f);
            float southCoast = 706f - 22f * Mathf.Cos(nx * 0.015f);
            float riverSouth = 420f + 36f * Mathf.Sin(nx * 0.009f) + 18f * Mathf.Cos(nx * 0.022f) + 46f * Mathf.Sin(nx * 0.0042f);
            float riverNorth = 195f + 44f * Mathf.Sin(nx * 0.012f) + 22f * Mathf.Sin(nx * 0.023f);
            float lake1 = Hypot(nx - 812f, (ny - 570f) * 0.82f) - 30f;
            float lake2 = Hypot(nx - 997f, ny - 330f) - 20f;
            float island = Mathf.Min(eastCoast - nx, Mathf.Min(nx - westCoast, Mathf.Min(ny - northCoast, southCoast - ny)));
            return Mathf.Min(island, Mathf.Min(Mathf.Abs(ny - riverSouth) - 11f, Mathf.Min(Mathf.Abs(ny - riverNorth) - 8.5f, Mathf.Min(lake1, lake2))));
        }

        public static float RoadDistance(CampaignState c, float x, float y)
        {
            if (c == null || c.cities == null || c.cities.Count == 0) return 9999f;
            float best = float.MaxValue;
            int count = CampaignCatalog.Roads.GetLength(0);
            for (int r = 0; r < count; r++)
            {
                int i = CampaignCatalog.Roads[r, 0];
                int j = CampaignCatalog.Roads[r, 1];
                if (i >= c.cities.Count || j >= c.cities.Count) continue;
                CityData a = c.cities[i];
                CityData b = c.cities[j];
                float dx = b.x - a.x;
                float dy = b.y - a.y;
                float denom = dx * dx + dy * dy;
                float t = denom > 0.0001f ? Mathf.Clamp01(((x - a.x) * dx + (y - a.y) * dy) / denom) : 0f;
                float px = x - a.x - dx * t;
                float py = y - a.y - dy * t;
                float d2 = px * px + py * py;
                if (d2 < best) best = d2;
            }
            return Mathf.Sqrt(best);
        }

        public static float Height(CampaignState c, float x, float y)
        {
            float townSq = float.MaxValue;
            if (c != null && c.cities != null)
            {
                for (int i = 0; i < c.cities.Count; i++)
                {
                    float dx = c.cities[i].x - x;
                    float dy = c.cities[i].y - y;
                    float d2 = dx * dx + dy * dy;
                    if (d2 < townSq) townSq = d2;
                }
            }
            if (townSq < 1600f) return 6f;

            float blend = Mathf.Clamp01((Mathf.Sqrt(townSq) - 40f) / 26f);
            float channel = WaterSdf(x, y);
            if (channel < -6f) return 6f - 14f * blend;

            float nx = NormX(x);
            float ny = NormY(y);
            float ridge = Mathf.Clamp01((494f - nx) / 263f)
                        + 0.78f * Mathf.Clamp01((135f - ny) / 97f)
                        + 0.62f * Mathf.Clamp01((ny - 554f) / 145f);
            float fold = Mathf.Sin(0.021f * nx + 0.007f * ny)
                       + 0.62f * Mathf.Cos(0.037f * ny - 0.017f * nx)
                       + 0.31f * Mathf.Sin(0.07f * nx + 0.034f * ny);
            float valley = Mathf.Clamp01((RoadDistance(c, x, y) - 10f) / 56f);
            float hill = (0.45f + 0.55f * Mathf.Abs(fold)) * (0.5f + 0.5f * Mathf.Cos(0.03f * nx + 0.015f * ny));
            float top = 6f + fold * 2.4f + valley * (ridge * 54f * hill + 6f * Mathf.Sin(nx * 0.019f + ny * 0.04f));
            // Break up long ridges without raising river beds or the road network.
            float fault = Mathf.PerlinNoise(nx * .014f + 8f, ny * .018f);
            float crest = 1f - Mathf.Abs(2f * fault - 1f);
            float spurs = Mathf.PerlinNoise(nx * .043f, ny * .038f + 12f);
            top += valley * Mathf.Clamp01(ridge) * Mathf.SmoothStep(0f, 1f, (channel - 8f) / 24f)
                * (crest * crest * (12f + spurs * 22f) - 4f);
            // Keep dry inland basins cleanly above sea/shore height (4.8 -> 0.384m) so inland plains never turn into fake sand pits or unwalkable NavMesh holes.
            float h = -7f + (Mathf.Max(4.8f, top) + 7f) * Mathf.Clamp01((channel + 5f) / 12f);
            return 6f + (h - 6f) * blend;
        }

        public static float Floor(CampaignState c, float x, float y) => Mathf.Max(1.6f, Height(c, x, y));

        public static List<RoadSegment> BuildRoadSegments(CampaignState c)
        {
            var list = new List<RoadSegment>(960);
            if (c == null || c.cities == null || c.cities.Count == 0) return list;
            int rCount = CampaignCatalog.Roads.GetLength(0);
            for (int r = 0; r < rCount; r++)
            {
                int i = CampaignCatalog.Roads[r, 0];
                int j = CampaignCatalog.Roads[r, 1];
                if (i >= c.cities.Count || j >= c.cities.Count) continue;
                CityData a = c.cities[i];
                CityData b = c.cities[j];
                Vector2 p0 = new(a.x, a.y);
                Vector2 p2 = new(b.x, b.y);
                Vector2 chord = p2 - p0;
                float dist = chord.magnitude;
                if (dist < 1f) continue;

                // Soft deterministic quadratic Bezier curve so roads wind organically instead of rigid straight sticks
                Vector2 perp = new(-chord.y / dist, chord.x / dist);
                float bendSign = ((r * 7 + i * 3 + j) % 2 == 0) ? 1f : -1f;
                float bendAmt = Mathf.Min(34f, dist * 0.14f) * bendSign;
                Vector2 p1 = (p0 + p2) * 0.5f + perp * bendAmt;

                int steps = Mathf.Max(6, Mathf.CeilToInt(dist / 10f));
                Vector2 prev = p0;
                for (int k = 1; k <= steps; k++)
                {
                    float t = k / (float)steps;
                    float u = 1f - t;
                    Vector2 cur = u * u * p0 + 2f * u * t * p1 + t * t * p2;
                    Vector2 mid = (prev + cur) * 0.5f;
                    float dx = cur.x - prev.x;
                    float dy = cur.y - prev.y;
                    float wx = dx * Unit;
                    float wz = -dy * Unit / Tilt;
                    float yaw = Mathf.Atan2(wx, wz) * Mathf.Rad2Deg;
                    float segLen = Hypot(wx, wz);
                    float h = Height(c, mid.x, mid.y);

                    list.Add(new RoadSegment
                    {
                        MapX = mid.x,
                        MapY = mid.y,
                        Height = h,
                        IsBridge = h < 3.4f && WaterSdf(mid.x, mid.y) < 2.5f,
                        YawDeg = yaw,
                        WorldLength = segLen * 1.08f
                    });
                    prev = cur;
                }
            }
            return list;
        }

        public static BattleFieldKind EncounterField(CampaignState c, Vector2 a, Vector2 b)
        {
            if (c != null && c.cities != null)
            {
                List<RoadSegment> segs = BuildRoadSegments(c);
                for (int i = 0; i < segs.Count; i++)
                {
                    RoadSegment p = segs[i];
                    if (p.IsBridge && (Hypot(p.MapX - a.x, p.MapY - a.y) < 64f || Hypot(p.MapX - b.x, p.MapY - b.y) < 64f))
                        return BattleFieldKind.Bridge;
                }
                float mx = (a.x + b.x) * 0.5f;
                float my = (a.y + b.y) * 0.5f;
                for (int i = 0; i < c.cities.Count; i++)
                {
                    if (Hypot(c.cities[i].x - mx, c.cities[i].y - my) < 73f)
                        return BattleFieldKind.Village;
                }
                if (Height(c, mx, my) > 15f || mx < 455f || my < 135f) return BattleFieldKind.Ridge;
                if (Woodland(mx, my) > 0.28f) return BattleFieldKind.Grove;
            }
            return BattleFieldKind.Plain;
        }

        private static float Hypot(float a, float b) => Mathf.Sqrt(a * a + b * b);
    }
}
