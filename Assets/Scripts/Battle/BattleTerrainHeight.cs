using UnityEngine;

namespace RiverMarch.Battle
{
    /// <summary>
    /// Deterministic analytical Three Kingdoms valley topography:
    /// - Winding packed-earth road crossing a shallow meandering pebble creek under an arched timber bridge at (0, -2)
    /// - Gently rolling meadow fighting ground
    /// - Dramatic multi-octave craggy ridged mountain passes enclosing the horizon (Total War: Three Kingdoms feel)
    /// Use SampleGroundHeight() for terrain mesh / water / grass / props, and SampleHeight() for walkable units (includes bridge deck!).
    /// </summary>
    public static class BattleTerrainHeight
    {
        public const float WorldSize = 200f;
        public const float WaterLevel = -0.18f;
        public const float BridgeCenterX = 0f;
        public const float BridgeCenterZ = -2.0f;
        public const float BridgeHalfWidth = 3.25f;
        public const float BridgeHalfLength = 6.7f;
        public const float BridgeArchHeight = 0.88f;

        private static float SmoothStep(float e0, float e1, float x)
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
            float absX = Mathf.Abs(x);

            // Broad fighting valley rising gently into layered flanking ridges (|x| > 19; central arena unchanged!)
            float valleyT = SmoothStep(19f, 58f, absX);
            float ridgeNoise = RidgedFbm(x, z);
            float broadNoise = Mathf.PerlinNoise(x * 0.018f + 5.4f, z * 0.018f + 13.7f) * 0.65f
                             + Mathf.PerlinNoise(x * 0.036f + 21.1f, z * 0.036f + 3.2f) * 0.35f;
            float ridge = valleyT * (7.2f * broadNoise + 5.2f * ridgeNoise + 2.0f);

            // Scenic layered broad distant mountain horizon (softened from spiky cones into realistic northern pass ridges)
            float outerX = SmoothStep(46f, 96f, absX);
            float outerZ = SmoothStep(44f, 96f, Mathf.Abs(z));
            float perimeter = Mathf.Max(outerX, outerZ);
            float peaks = perimeter * perimeter * (11.5f * broadNoise + 6.8f * ridgeNoise + 3.8f);

            // Subtle north elevation behind the enemy camp for commanding sightlines
            float northRise = SmoothStep(22f, 72f, z);
            float northHill = northRise * (3.2f + 2.4f * ridgeNoise);

            // Gentle meadow roll across the fighting floor
            float nLow = Mathf.PerlinNoise(x * 0.045f + 4.1f, z * 0.045f + 12.6f) - 0.5f;
            float nMid = Mathf.PerlinNoise(x * 0.12f + 29.4f, z * 0.12f + 6.8f) - 0.5f;
            float roll = nLow * (1.1f + valleyT * 3.8f) + nMid * (0.40f + valleyT * 1.4f);

            // Flatten along the central loess road for clean military footwork (soft taper into far mountain pass)
            float roadDist = SampleRoadDistance(x, z);
            float roadFlat = SmoothStep(3.0f, 12.5f, roadDist);
            float nearMask = 1f - SmoothStep(32f, 58f, Mathf.Abs(z));
            float h = (ridge + northHill + peaks + roll) * Mathf.Lerp(1f, 0.12f + 0.88f * roadFlat, nearMask);

            // Gentle continuous far ridge across the road pass (no awkward narrow V-notch!)
            float farPass = SmoothStep(54f, 96f, Mathf.Abs(z));
            h += farPass * farPass * (6.5f * ridgeNoise + 2.5f);

            // Carve shallow, fordable pebble creek meandering across the valley
            float creekDist = Mathf.Abs(z - SampleCreekCenterZ(x));
            float creekHalf = SampleCreekHalfWidth(x);
            float bankMask = 1f - SmoothStep(creekHalf * 0.35f, creekHalf + 2.1f, creekDist);
            float valleyMask = 1f - SmoothStep(34f, 62f, absX);
            float bedTarget = WaterLevel - 0.36f + nMid * 0.07f;
            h = Mathf.Lerp(h, bedTarget, bankMask * valleyMask);

            return h;
        }

        /// <summary>Walkable surface height for heroes and soldiers (smoothly rides over the arched wooden bridge deck).</summary>
        public static float SampleHeight(float x, float z)
        {
            float ground = SampleGroundHeight(x, z);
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
