using RiverMarch.Campaign;
using UnityEngine;

namespace RiverMarch.WorldMap
{
    public enum RoadTier
    {
        Wilderness = 0,
        DirtRoad = 1,
        MainHighway = 2
    }

    /// <summary>
    /// O(1) runtime road query (distance + tier + real-time speed multiplier) built once from campaign roads.
    /// Zero GC allocations per query, works identically on PC & Android without requiring CPU-readable textures!
    /// </summary>
    public sealed class WorldRoadQuery
    {
        private const int GridRes = 256;
        private static readonly Vector4 Bounds = new(-104f, -86f, 208f, 172f); // Matches WorldRoadDataBaker.DataBounds

        public const float MainRoadWorldWidth = 0.68f;
        public const float DirtRoadWorldWidth = 0.56f;

        private readonly byte[] _distGrid; // 0..255 mapped to 0..3.2m
        private readonly byte[] _tierGrid; // 0 = wilderness, 1 = dirt road, 2 = main highway

        public WorldRoadQuery(CampaignState state)
        {
            _distGrid = new byte[GridRes * GridRes];
            _tierGrid = new byte[GridRes * GridRes];
            for (int i = 0; i < _distGrid.Length; i++) _distGrid[i] = 255;

            if (state == null || state.cities == null) return;
            float minX = Bounds.x, minZ = Bounds.y, w = Bounds.z, d = Bounds.w;
            float pxPerUnitX = GridRes / w;
            float pxPerUnitZ = GridRes / d;

            int rCount = CampaignCatalog.Roads.GetLength(0);
            for (int r = 0; r < rCount; r++)
            {
                int i = CampaignCatalog.Roads[r, 0];
                int j = CampaignCatalog.Roads[r, 1];
                if (i >= state.cities.Count || j >= state.cities.Count) continue;
                var ka = state.cities[i].kind;
                var kb = state.cities[j].kind;
                byte tier = (byte)(((ka == SettlementKind.City || ka == SettlementKind.Castle) &&
                                    (kb == SettlementKind.City || kb == SettlementKind.Castle)) ? 2 : 1);

                Vector2 p0 = new(state.cities[i].x, state.cities[i].y);
                Vector2 p2 = new(state.cities[j].x, state.cities[j].y);
                Vector2 chord = p2 - p0;
                float dist = chord.magnitude;
                if (dist < 1f) continue;
                Vector2 perp = new(-chord.y / dist, chord.x / dist);
                float bendSign = ((r * 7 + i * 3 + j) % 2 == 0) ? 1f : -1f;
                float bendAmt = Mathf.Min(34f, dist * 0.14f) * bendSign;
                Vector2 p1 = (p0 + p2) * 0.5f + perp * bendAmt;

                int steps = Mathf.Max(24, Mathf.CeilToInt(dist * 0.7f));
                for (int s = 0; s <= steps; s++)
                {
                    float t = s / (float)steps;
                    float u = 1f - t;
                    Vector2 mp = u * u * p0 + 2f * u * t * p1 + t * t * p2;
                    float wx = CampaignReliefMath.ToWorldX(mp.x);
                    float wz = CampaignReliefMath.ToWorldZ(mp.y);
                    int cx = Mathf.RoundToInt((wx - minX) * pxPerUnitX);
                    int cz = Mathf.RoundToInt((wz - minZ) * pxPerUnitZ);
                    for (int oz = -2; oz <= 2; oz++)
                    {
                        int gz = cz + oz;
                        if (gz < 0 || gz >= GridRes) continue;
                        float gWz = minZ + (gz + 0.5f) / pxPerUnitZ;
                        for (int ox = -2; ox <= 2; ox++)
                        {
                            int gx = cx + ox;
                            if (gx < 0 || gx >= GridRes) continue;
                            float gWx = minX + (gx + 0.5f) / pxPerUnitX;
                            float worldD = Mathf.Sqrt((gWx - wx) * (gWx - wx) + (gWz - wz) * (gWz - wz));
                            byte q = (byte)Mathf.RoundToInt(Mathf.Clamp01(worldD / 3.2f) * 255f);
                            int idx = gz * GridRes + gx;
                            if (q < _distGrid[idx] || (q == _distGrid[idx] && tier > _tierGrid[idx]))
                            {
                                _distGrid[idx] = q;
                                _tierGrid[idx] = tier;
                            }
                        }
                    }
                }
            }
        }

        public RoadTier Query(Vector3 worldPos, out float distWorld, out float speedMult)
        {
            float u = (worldPos.x - Bounds.x) / Bounds.z;
            float v = (worldPos.z - Bounds.y) / Bounds.w;
            if (u < 0f || u > 1f || v < 0f || v > 1f)
            {
                distWorld = 99f;
                speedMult = 1.0f;
                return RoadTier.Wilderness;
            }
            int gx = Mathf.Clamp((int)(u * GridRes), 0, GridRes - 1);
            int gz = Mathf.Clamp((int)(v * GridRes), 0, GridRes - 1);
            int idx = gz * GridRes + gx;
            distWorld = (_distGrid[idx] / 255f) * 3.2f;
            byte t = _tierGrid[idx];
            if (t == 2 && distWorld <= MainRoadWorldWidth)
            {
                speedMult = 1.45f;
                return RoadTier.MainHighway;
            }
            if (t >= 1 && distWorld <= DirtRoadWorldWidth)
            {
                speedMult = 1.25f;
                return RoadTier.DirtRoad;
            }
            speedMult = 1.0f;
            return RoadTier.Wilderness;
        }

        public static string FormatStatus(RoadTier tier) => tier switch
        {
            RoadTier.MainHighway => "官道行军 · 移速+45%",
            RoadTier.DirtRoad => "土路行军 · 移速+25%",
            _ => "荒野行军"
        };
    }
}
