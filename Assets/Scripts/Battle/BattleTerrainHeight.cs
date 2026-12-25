using System.Collections.Generic;
using RiverMarch.Campaign;
using UnityEngine;

namespace RiverMarch.Battle
{
    public struct FieldObstacle
    {
        public string Kind;
        public float X;
        public float Z;
        public float Radius;
        public float Size;
    }

    /// <summary>
    /// Deterministic analytical Three Kingdoms battlefield topography.
    /// Expanded 16x-area (4x linear) scale:
    ///   - Bridge (default MobileBattleSlice): 800x800m (640,000 m^2)
    ///   - Campaign Open / Siege fields      : 1280x1280m (1,638,400 m^2)
    ///   - Court (Grand Palace Courtyard)    : 240x240m (57,600 m^2)
    /// Preserves exact central bridgehead & CombatPlayModeTests grounding.
    /// </summary>
    public static class BattleTerrainHeight
    {
        public const float WorldSize = 800f;
        public const float WaterLevel = -0.18f;
        public const float BridgeCenterX = 0f;
        public const float BridgeCenterZ = -2.0f;
        public const float BridgeHalfWidth = 3.25f;
        public const float BridgeHalfLength = 6.7f;
        public const float BridgeArchHeight = 0.88f;

        public static BattleFieldKind ActiveField { get; private set; } = BattleFieldKind.Bridge;
        public static bool ExpandedField { get; private set; }
        public static float ActiveHalfExtent => ActiveField == BattleFieldKind.Court ? 120f : (ActiveField == BattleFieldKind.Bridge && !ExpandedField ? 400f : 640f);
        public static float ActiveWorldSize => ActiveHalfExtent * 2f;
        public static bool HasRiverAndBridge => ActiveField == BattleFieldKind.Bridge;
        public static readonly List<FieldObstacle> Obstacles = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticField()
        {
            SetActiveField(BattleFieldKind.Bridge, false);
        }

        public static void SetActiveField(BattleFieldKind field, bool expanded = false)
        {
            ActiveField = field;
            ExpandedField = expanded;
            Obstacles.Clear();
            if (field == BattleFieldKind.Bridge)
            {
                AddBridgeCampObstacles();
                return;
            }
            if (field == BattleFieldKind.Siege || field == BattleFieldKind.Court) return;

            for (int si = -1; si <= 1; si += 2)
            {
                float s = si;
                // Outer 1280x1280 battlefield landmarks & cover clusters
                for (int i = -6; i <= 6; i++)
                {
                    float x = s * (165f + 52f * Mathf.Cos(i * 2.1f) + (Mathf.Abs(i) % 2) * 95f);
                    float z = i * 74f;
                    if (field == BattleFieldKind.Village) Obstacles.Add(new FieldObstacle { Kind = "house", X = x, Z = z, Radius = 4.4f, Size = 1.12f });
                    if (field == BattleFieldKind.Ridge || field == BattleFieldKind.Plain) Obstacles.Add(new FieldObstacle { Kind = "rock", X = x, Z = z, Radius = 3.4f, Size = 4.4f });
                    if (field == BattleFieldKind.Grove)
                    {
                        for (int j = 0; j < 4; j++)
                            Obstacles.Add(new FieldObstacle { Kind = "pine", X = x + s * j * 22f, Z = z + 14f * Mathf.Sin(j + i), Radius = 1.1f, Size = 1.75f });
                    }
                }
                if (field == BattleFieldKind.Village)
                {
                    foreach (float z in new[] { -140f, -84f, -32f, 0f, 32f, 84f, 140f })
                    {
                        foreach (float x in new[] { Mathf.Approximately(Mathf.Abs(z), 32f) ? 46f : 28f, 82f, 148f })
                            Obstacles.Add(new FieldObstacle { Kind = "house", X = x * s, Z = z, Radius = 4.2f, Size = 1.10f });
                    }
                }
                if (field == BattleFieldKind.Ridge)
                {
                    for (int i = -7; i <= 7; i++)
                    {
                        Obstacles.Add(new FieldObstacle { Kind = "rock", X = (44f - 18f * Mathf.Cos(i * 1.3f)) * s, Z = i * 32f, Radius = 3.8f, Size = 4.8f });
                        Obstacles.Add(new FieldObstacle { Kind = "rock", X = (128f + 34f * Mathf.Sin(i * 1.7f)) * s, Z = i * 48f, Radius = 4.4f, Size = 5.6f });
                    }
                }
                if (field == BattleFieldKind.Grove)
                {
                    for (int i = -7; i <= 7; i++)
                    {
                        for (int j = 0; j < 4; j++)
                        {
                            float x = 22f + j * 38f + 9f * Mathf.Cos(i * 3.2f + j);
                            if (x < 42f && i != 0 && Mathf.Abs(i) < 5) continue;
                            Obstacles.Add(new FieldObstacle { Kind = "pine", X = x * s, Z = i * 34f + 8f * Mathf.Sin(j * 3.5f + i), Radius = 1.05f, Size = 1.55f + 0.40f * Mathf.Cos(j - i) });
                        }
                    }
                }
            }
        }

        private static void AddBridgeCampObstacles()
        {
            void Add(string kind, float x, float z, float radius)
            {
                Obstacles.Add(new FieldObstacle { Kind = kind, X = x, Z = z, Radius = radius, Size = 1f });
            }

            void AddPalisade(float xStart, float xEnd, float z)
            {
                int steps = Mathf.Max(2, Mathf.CeilToInt(Mathf.Abs(xEnd - xStart) / 2.2f));
                for (int i = 0; i <= steps; i++)
                {
                    Add("palisade", Mathf.Lerp(xStart, xEnd, i / (float)steps), z, 1.15f);
                }
            }

            // Forward watchtowers
            Add("tower", -12.8f, 18.5f, 2.0f);
            Add("tower", 12.8f, 18.5f, 2.0f);
            Add("tower", -13.2f, -25.5f, 2.0f);
            Add("tower", 13.2f, -25.5f, 2.0f);

            // Forward commander pavilions & ridge tents
            Add("tent", 0.2f, 24.5f, 3.2f);
            Add("tent", -7.2f, 23.6f, 2.7f);
            Add("tent", 7.6f, 23.6f, 2.7f);
            Add("tent", -19.2f, 24.8f, 2.6f);
            Add("tent", -1.0f, -29.0f, 3.1f);
            Add("tent", -7.6f, -28.0f, 2.7f);
            Add("tent", 7.6f, -28.0f, 2.7f);

            // Forward cheval-de-frise & palisades
            Add("barricade", -6.2f, 6.2f, 1.45f);
            Add("barricade", -9.8f, 5.4f, 1.45f);
            Add("barricade", 6.4f, 6.5f, 1.45f);
            Add("barricade", 10.0f, 6.0f, 1.45f);
            Add("barricade", -6.8f, -8.8f, 1.45f);
            Add("barricade", 6.8f, -8.8f, 1.45f);
            AddPalisade(-26f, -14.0f, 18.2f);
            AddPalisade(14.0f, 26f, 18.2f);
            AddPalisade(-26f, -14.4f, -25.2f);
            AddPalisade(14.4f, 26f, -25.2f);

            // Expanded South Han Grand Camp
            Add("tower", -22f, -86f, 2.2f);
            Add("tower", 22f, -86f, 2.2f);
            Add("tower", -44f, -112f, 2.1f);
            Add("tower", 44f, -112f, 2.1f);
            Add("tent", 0f, -114f, 4.0f);
            Add("tent", -16f, -104f, 2.9f);
            Add("tent", 16f, -104f, 2.9f);
            Add("tent", -28f, -116f, 2.9f);
            Add("tent", 28f, -116f, 2.9f);
            Add("tent", -18f, -128f, 2.9f);
            Add("tent", 18f, -128f, 2.9f);
            AddPalisade(-44f, -24f, -86f);
            AddPalisade(24f, 44f, -86f);

            // Expanded North Wei Grand Fortress Camp
            Add("tower", -24f, 92f, 2.3f);
            Add("tower", 24f, 92f, 2.3f);
            Add("tower", -50f, 116f, 2.2f);
            Add("tower", 50f, 116f, 2.2f);
            Add("tent", 0f, 120f, 4.2f);
            Add("tent", -18f, 108f, 2.9f);
            Add("tent", 18f, 108f, 2.9f);
            Add("tent", -34f, 122f, 2.9f);
            Add("tent", 34f, 122f, 2.9f);
            Add("tent", -18f, 136f, 2.9f);
            Add("tent", 18f, 136f, 2.9f);
            Add("tent", -42f, 104f, 2.9f);
            Add("tent", 42f, 104f, 2.9f);
            AddPalisade(-50f, -26f, 92f);
            AddPalisade(26f, 50f, 92f);

            // West & East Flank Outposts
            Add("tower", -116f, 16f, 2.2f);
            Add("tent", -126f, 12f, 2.8f);
            Add("tent", -124f, 24f, 2.8f);
            Add("tower", 118f, -18f, 2.2f);
            Add("tent", 130f, -22f, 3.2f);
            Add("tent", 126f, -10f, 2.8f);
        }

        public static bool IsWaterBlocked(float x, float z)
        {
            if (!HasRiverAndBridge) return false;
            float dist = SampleCreekSignedDist(x, z);
            if (dist > 0.2f) return false;
            bool onBridge = Mathf.Abs(x - BridgeCenterX) <= BridgeHalfWidth && Mathf.Abs(z - BridgeCenterZ) <= BridgeHalfLength;
            return !onBridge;
        }

        public static void ConstrainObstacles(ref Vector3 pos, float radius)
        {
            float half = ActiveHalfExtent - 2.5f;
            pos.x = Mathf.Clamp(pos.x, -half, half);
            pos.z = Mathf.Clamp(pos.z, -half, half);
            for (int i = 0; i < Obstacles.Count; i++)
            {
                FieldObstacle b = Obstacles[i];
                float dx = pos.x - b.X;
                float dz = pos.z - b.Z;
                float limit = b.Radius + radius;
                float d2 = dx * dx + dz * dz;
                if (d2 >= limit * limit) continue;
                float d = Mathf.Sqrt(d2);
                pos.x = b.X + (d > 0.0001f ? dx / d : 1f) * limit;
                pos.z = b.Z + (d > 0.0001f ? dz / d : 0f) * limit;
            }
        }

        public static Vector3 WaypointAroundObstacles(Vector3 pos, Vector3 goal, float radius)
        {
            if (Obstacles.Count == 0) return goal;
            float dx = goal.x - pos.x;
            float dz = goal.z - pos.z;
            float d = Mathf.Sqrt(dx * dx + dz * dz);
            if (d < 0.3f) return goal;
            float nearest = Mathf.Min(11f, d);
            Vector3 result = goal;
            for (int i = 0; i < Obstacles.Count; i++)
            {
                FieldObstacle b = Obstacles[i];
                float x = b.X - pos.x;
                float z = b.Z - pos.z;
                float forward = (dx * x + dz * z) / d;
                float side = (dx * z - dz * x) / d;
                float gap = b.Radius + radius + 0.42f;
                if (forward <= 0f || forward > nearest || Mathf.Abs(side) > gap) continue;
                nearest = forward;
                float detour = (side > 0f ? -1f : 1f) * (gap + 0.78f);
                result = new Vector3(b.X - dz / d * detour, goal.y, b.Z + dx / d * detour);
            }
            return result;
        }

        public static float SmoothStep(float e0, float e1, float x)
        {
            float t = Mathf.Clamp01((x - e0) / Mathf.Max(0.0001f, e1 - e0));
            return t * t * (3f - 2f * t);
        }

        private static float RidgedFbm(float x, float z)
        {
            float sum = 0f;
            float amp = 0.56f;
            float freq = 0.028f;
            for (int i = 0; i < 4; i++)
            {
                float n = Mathf.PerlinNoise(x * freq + 17.3f + i * 31.1f, z * freq + 9.7f + i * 47.2f);
                float r = 1f - Mathf.Abs(n * 2f - 1f);
                sum += r * r * amp;
                freq *= 2.08f;
                amp *= 0.48f;
            }
            return sum;
        }

        public static float SampleRoadCenterX(float z)
        {
            return Mathf.Sin((z - BridgeCenterZ) * 0.042f) * 3.8f;
        }

        public static float SampleRoadDistance(float x, float z)
        {
            return Mathf.Abs(x - SampleRoadCenterX(z));
        }

        public static float SampleCreekCenterZ(float x)
        {
            return BridgeCenterZ + Mathf.Sin(x * 0.075f) * 2.2f + x * 0.08f;
        }

        public static float SampleCreekHalfWidth(float x)
        {
            // Slightly narrower right beneath the arched wooden bridge so both stone abutments anchor firmly into dry dirt banks
            float bridgePinch = Mathf.Exp(-(x * x) / 36f) * 0.65f;
            return 3.05f - bridgePinch + 0.75f * Mathf.Sin(x * 0.13f + 0.8f);
        }

        public static float SampleCreekSignedDist(float x, float z)
        {
            return Mathf.Abs(z - SampleCreekCenterZ(x)) - SampleCreekHalfWidth(x);
        }

        public static float SampleGroundHeight(float x, float z)
        {
            if (ActiveField != BattleFieldKind.Bridge)
            {
                return SampleAlternateFieldHeight(ActiveField, x, z);
            }
            float absX = Mathf.Abs(x);
            float absZ = Mathf.Abs(z);

            // Vast 800x800m Three Kingdoms river-valley plain:
            //   - Central bridgehead & forward staging (|x| < 32, |z| < 40) stays clean and flat for infantry & bridge crossing
            //   - Broad cavalry flanking plains & terraced loess foothills (|x| = 36..240m)
            //   - Towering distant mountain ranges around the 400m perimeter (|x|,|z| = 210..400m)
            float valleyT = SmoothStep(36f, 185f, absX);
            float ridgeNoise = RidgedFbm(x * 0.45f, z * 0.45f);
            float broadNoise = Mathf.PerlinNoise(x * 0.0065f + 5.4f, z * 0.0065f + 13.7f) * 0.65f
                             + Mathf.PerlinNoise(x * 0.016f + 21.1f, z * 0.016f + 3.2f) * 0.35f;
            float ridge = valleyT * (14.5f * broadNoise + 10.5f * ridgeNoise + 2.8f);

            // Scenic grand mountain ring framing the 800m valley horizon
            float outerX = SmoothStep(195f, 395f, absX);
            float outerZ = SmoothStep(190f, 395f, absZ);
            float perimeter = Mathf.Max(outerX, outerZ);
            float peaks = perimeter * perimeter * (38.0f * broadNoise + 24.0f * ridgeNoise + 10.0f);

            // Commanding terraced plateaus for North Wei & South Han rear main camps (z = +-65..185m)
            float northRise = SmoothStep(46f, 155f, z);
            float southRise = SmoothStep(58f, 175f, -z);
            float campTerrace = northRise * (4.8f + 3.6f * ridgeNoise) + southRise * (3.2f + 2.4f * ridgeNoise);

            // Gentle organic steppe roll across the vast valley floor
            float nLow = Mathf.PerlinNoise(x * 0.018f + 4.1f, z * 0.018f + 12.6f) - 0.5f;
            float nMid = Mathf.PerlinNoise(x * 0.065f + 29.4f, z * 0.065f + 6.8f) - 0.5f;
            float roll = nLow * (1.6f + valleyT * 5.2f) + nMid * (0.45f + valleyT * 1.6f);

            // Flatten along the central loess highway across the bridge & rear camps
            float roadDist = SampleRoadDistance(x, z);
            float roadFlat = SmoothStep(4.0f, 18.0f, roadDist);
            float nearMask = 1f - SmoothStep(135f, 235f, absZ);
            float h = (ridge + campTerrace + peaks + roll) * Mathf.Lerp(1f, 0.14f + 0.86f * roadFlat, nearMask);

            // Continuous distant northern/southern mountain passes beyond the rear camps
            float farPass = SmoothStep(210f, 395f, absZ);
            h += farPass * farPass * (18.0f * ridgeNoise + 6.0f);

            // Carve shallow, fordable pebble river meandering across ±270m of the valley
            float creekDist = Mathf.Abs(z - SampleCreekCenterZ(x));
            float creekHalf = SampleCreekHalfWidth(x);
            float bankMask = 1f - SmoothStep(creekHalf * 0.35f, creekHalf + 2.6f, creekDist);
            float valleyMask = 1f - SmoothStep(175f, 285f, absX);
            float bedTarget = WaterLevel - 0.36f + nMid * 0.07f;
            h = Mathf.Lerp(h, bedTarget, bankMask * valleyMask);

            return h;
        }

        private static float SampleAlternateFieldHeight(BattleFieldKind field, float x, float z)
        {
            float baseElev = 1.35f * Mathf.Sin(x * 0.022f) * Mathf.Cos(z * 0.019f)
                           + 0.65f * Mathf.Sin(z * 0.048f + x * 0.018f)
                           + 0.25f * Mathf.Cos(x * 0.095f - z * 0.085f);
            float outer = Mathf.Max(SmoothStep(360f, 632f, Mathf.Abs(x)), SmoothStep(360f, 632f, Mathf.Abs(z)));
            float rim = outer * outer * (36.0f * RidgedFbm(x * 0.35f, z * 0.35f) + 14.0f);
            switch (field)
            {
                case BattleFieldKind.Court:
                    return 0f;
                case BattleFieldKind.Siege:
                    float gateFlat = 1f - SmoothStep(95f, 240f, Mathf.Max(Mathf.Abs(x), Mathf.Abs(z)));
                    float wallRim = SmoothStep(240f, 625f, Mathf.Max(Mathf.Abs(x), Mathf.Abs(z)));
                    return (baseElev * 0.42f + wallRim * wallRim * (42f * RidgedFbm(x * 0.35f, z * 0.35f) + 14f)) * (1f - gateFlat * 0.94f);
                case BattleFieldKind.Ridge:
                    float gorge = Mathf.Pow(Mathf.Max(0f, Mathf.Abs(x) - 24f), 1.08f) * 0.065f * (0.85f + 0.25f * Mathf.Sin(z * 0.028f));
                    return baseElev + gorge + 2.4f * Mathf.Cos(z * 0.022f) * Mathf.Cos(x * 0.018f) + rim * 1.2f;
                case BattleFieldKind.Grove:
                    return baseElev + 1.85f * Mathf.Sin(x * 0.028f) * Mathf.Cos(z * 0.022f) + rim * 0.85f;
                case BattleFieldKind.Village:
                    return baseElev * 0.40f + rim * 0.65f;
                default: // Plain
                    return baseElev * 1.05f + rim * 0.72f;
            }
        }

        /// <summary>Walkable surface height for heroes and soldiers (smoothly rides over the arched wooden bridge deck).</summary>
        public static float SampleHeight(float x, float z)
        {
            float ground = SampleGroundHeight(x, z);
            if (!HasRiverAndBridge) return ground;
            float dx = Mathf.Abs(x - BridgeCenterX);
            float dz = z - BridgeCenterZ;
            if (dx <= BridgeHalfWidth && Mathf.Abs(dz) <= BridgeHalfLength)
            {
                float t = dz / BridgeHalfLength;
                float deck = Mathf.Max(0f, 1f - t * t) * BridgeArchHeight + 0.18f;
                if (deck > ground) return deck;
            }
            return ground;
        }

        // Aim for the near ramp first. Direct paths to the bridge centre catch the outside of the rails.
        public static Vector3 BridgeWaypoint(Vector3 position, Vector3 goal, float lane)
        {
            float z = position.z - BridgeCenterZ;
            float end = goal.z - BridgeCenterZ;
            bool onSpan = Mathf.Abs(z) <= BridgeHalfLength;
            bool onDeck = onSpan && Mathf.Abs(position.x) <= BridgeHalfWidth;
            bool goalOnDeck = Mathf.Abs(end) <= BridgeHalfLength && Mathf.Abs(goal.x) <= BridgeHalfWidth;
            if (onDeck)
            {
                if (goalOnDeck) return goal;
                float exit = Mathf.Abs(end) > BridgeHalfLength ? Mathf.Sign(end) : Mathf.Sign(z);
                goal.x = Mathf.Lerp(lane, Mathf.Clamp(goal.x, -2.5f, 2.5f), 0.25f);
                goal.z = BridgeCenterZ + exit * (BridgeHalfLength + 1.4f);
            }
            else if (onSpan)
            {
                // A soldier in the shallow ford must get clear of the railing before moving inwards.
                if (!goalOnDeck && position.x * goal.x > 0f && Mathf.Abs(goal.x) > BridgeHalfWidth) return goal;
                goal.x = Mathf.Sign(position.x) * 4.7f;
                goal.z = BridgeCenterZ + Mathf.Sign(goalOnDeck ? z : end) * (BridgeHalfLength + 1.6f);
            }
            else if (goalOnDeck || (z * end < 0f && Mathf.Abs(position.x) < 9f))
            {
                float side = Mathf.Sign(z);
                goal.x = lane;
                goal.z = BridgeCenterZ + side * (Mathf.Abs(position.x) > 2.8f
                    ? BridgeHalfLength + 1.2f : BridgeHalfLength - 2.2f);
            }
            return goal;
        }

        public static Vector3 SampleNormal(float x, float z)
        {
            const float eps = 0.55f;
            float hL = SampleGroundHeight(x - eps, z);
            float hR = SampleGroundHeight(x + eps, z);
            float hD = SampleGroundHeight(x, z - eps);
            float hU = SampleGroundHeight(x, z + eps);
            return new Vector3(hL - hR, 2f * eps, hD - hU).normalized;
        }
    }
}
