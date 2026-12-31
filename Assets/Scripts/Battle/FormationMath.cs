using System.Collections.Generic;
using RiverMarch.Campaign;
using UnityEngine;

namespace RiverMarch.Battle
{
    public struct FormationPlacement
    {
        public Vector3 Center;
        public Quaternion Facing;
        public float Width;
        public bool HasCustomFacing;
    }

    /// <summary>
    /// Shared formation slot geometry ported from E:\game\src\battle\formation.ts.
    /// Used by BOTH preview rings and committed orders so preview never diverges from execution.
    /// Local +X is right, local -Z is rear (front rank faces local +Z).
    /// Dragging left-to-right defines the front line facing forward; reversing flips facing 180 deg.
    /// </summary>
    public static class FormationMath
    {
        public static void ComputeLocalOffsets(int size, FormationShape shape, float preferredWidth, List<Vector2> output)
        {
            output.Clear();
            if (size <= 0) return;

            if (shape == FormationShape.Circle)
            {
                ComputeCircleOffsets(size, output);
                return;
            }
            if (shape == FormationShape.Echelon)
            {
                ComputeEchelonOffsets(size, preferredWidth, output);
                return;
            }
            if (shape == FormationShape.CraneWing)
            {
                ComputeCraneWingOffsets(size, preferredWidth, output);
                return;
            }
            if (shape == FormationShape.FishScale)
            {
                ComputeFishScaleOffsets(size, output);
                return;
            }

            float spacing = shape == FormationShape.Loose ? 3.4f : (shape == FormationShape.Box ? 1.82f : 2.05f);
            float ratio = shape switch
            {
                FormationShape.Box => 1.0f,
                FormationShape.Wedge => 2.0f,
                _ => 5.0f
            };
            int preferred = preferredWidth > 1f
                ? 1 + Mathf.RoundToInt(preferredWidth / spacing)
                : Mathf.CeilToInt(Mathf.Sqrt(size * ratio));
            int minCols = Mathf.Max(1, Mathf.CeilToInt(size / 36f));
            int columns = Mathf.Clamp(preferred, minCols, Mathf.Min(size, 70));

            for (int row = 0; output.Count < size; row++)
            {
                int rowCap = shape == FormationShape.Wedge ? row * 2 + 1 : columns;
                int n = Mathf.Min(rowCap, Mathf.Min(columns, size - output.Count));
                float stagger = (shape == FormationShape.Loose && (row & 1) == 1) ? spacing * 0.45f : 0f;
                for (int i = 0; i < n; i++)
                {
                    float x = (i - (n - 1) * 0.5f) * spacing + stagger;
                    float z = -row * spacing;
                    output.Add(new Vector2(x, z));
                }
            }
        }

        private static void ComputeCircleOffsets(int size, List<Vector2> output)
        {
            const float spacing = 1.85f;
            int remaining = size;
            // Outer-to-inner concentric defensive rings
            float outerRadius = Mathf.Max(2.2f, Mathf.Sqrt(size) * 1.12f);
            float r = outerRadius;
            while (remaining > 0)
            {
                if (r < 1.1f || remaining <= 1)
                {
                    output.Add(Vector2.zero);
                    remaining--;
                    break;
                }
                int ringCap = Mathf.Clamp(Mathf.FloorToInt((2f * Mathf.PI * r) / spacing), 5, remaining);
                for (int i = 0; i < ringCap && remaining > 0; i++)
                {
                    float ang = (i / (float)ringCap) * Mathf.PI * 2f;
                    output.Add(new Vector2(Mathf.Sin(ang) * r, Mathf.Cos(ang) * r));
                    remaining--;
                }
                r -= spacing * 1.05f;
            }
        }

        private static void ComputeEchelonOffsets(int size, float preferredWidth, List<Vector2> output)
        {
            // 雁行阵: V-shaped oblique firing line with open sightlines for archers & crossbows
            const float spacing = 2.35f;
            int cols = preferredWidth > 2f
                ? Mathf.Clamp(1 + Mathf.RoundToInt(preferredWidth / spacing), 4, Mathf.Min(size, 64))
                : Mathf.Clamp(Mathf.CeilToInt(Mathf.Sqrt(size * 5.2f)), 4, Mathf.Min(size, 64));
            for (int row = 0; output.Count < size; row++)
            {
                int n = Mathf.Min(cols, size - output.Count);
                float half = (n - 1) * 0.5f;
                for (int i = 0; i < n; i++)
                {
                    float dx = (i - half) * spacing;
                    float wingSweep = Mathf.Abs(i - half) * 0.72f; // outer wings sweep back like flying geese
                    float z = -row * (spacing * 1.05f) - wingSweep;
                    output.Add(new Vector2(dx, z));
                }
            }
        }

        private static void ComputeCraneWingOffsets(int size, float preferredWidth, List<Vector2> output)
        {
            // 鹤翼阵: concave crescent whose left & right wings curve FORWARD to envelop enemy flanks
            const float spacing = 2.10f;
            int cols = preferredWidth > 2f
                ? Mathf.Clamp(1 + Mathf.RoundToInt(preferredWidth / spacing), 5, Mathf.Min(size, 64))
                : Mathf.Clamp(Mathf.CeilToInt(Mathf.Sqrt(size * 5.6f)), 5, Mathf.Min(size, 64));
            for (int row = 0; output.Count < size; row++)
            {
                int n = Mathf.Min(cols, size - output.Count);
                float half = Mathf.Max(1f, (n - 1) * 0.5f);
                for (int i = 0; i < n; i++)
                {
                    float norm = (i - half) / half; // -1 .. +1
                    float x = (i - half) * spacing;
                    // Concave curve: center recedes slightly, outer wings reach forward (+Z)
                    float curveZ = (norm * norm) * Mathf.Min(9.5f, half * spacing * 0.42f);
                    float z = curveZ - row * spacing;
                    output.Add(new Vector2(x, z));
                }
            }
        }

        private static void ComputeFishScaleOffsets(int size, List<Vector2> output)
        {
            // 鱼鳞阵: layered diamond/scales — pointed front, dense armored belly, tapering rear
            const float spacing = 1.92f;
            int maxWidth = Mathf.Clamp(Mathf.CeilToInt(Mathf.Sqrt(size * 1.85f)), 3, 28);
            int peakRow = Mathf.Max(2, maxWidth / 2);
            for (int row = 0; output.Count < size; row++)
            {
                int want = row <= peakRow
                    ? Mathf.Min(maxWidth, 1 + row * 2)
                    : Mathf.Max(2, maxWidth - (row - peakRow) * 2);
                int n = Mathf.Min(want, size - output.Count);
                for (int i = 0; i < n; i++)
                {
                    float x = (i - (n - 1) * 0.5f) * spacing;
                    float z = -row * spacing;
                    output.Add(new Vector2(x, z));
                }
            }
        }

        /// <summary>
        /// Macro-formation local offset for each of the 5 divisions (前锋/中军/左翼/右翼/后卫)
        /// when deploying the whole army together in an ancient classical grand formation!
        /// </summary>
        public static Vector2 GetDivisionMacroOffset(SquadDivision div, FormationShape grandShape, float spread)
        {
            float s = Mathf.Clamp(spread, 10f, 34f);
            return grandShape switch
            {
                FormationShape.CraneWing => div switch
                {
                    SquadDivision.Vanguard => new Vector2(0f, s * 0.25f),
                    SquadDivision.Center => new Vector2(0f, -s * 0.22f),
                    SquadDivision.LeftWing => new Vector2(-s * 0.95f, s * 0.55f),
                    SquadDivision.RightWing => new Vector2(s * 0.95f, s * 0.55f),
                    SquadDivision.Rearguard => new Vector2(0f, -s * 0.72f),
                    _ => Vector2.zero
                },
                FormationShape.Wedge or FormationShape.FishScale => div switch
                {
                    SquadDivision.Vanguard => new Vector2(0f, s * 0.78f),
                    SquadDivision.Center => new Vector2(0f, 0f),
                    SquadDivision.LeftWing => new Vector2(-s * 0.72f, -s * 0.12f),
                    SquadDivision.RightWing => new Vector2(s * 0.72f, -s * 0.12f),
                    SquadDivision.Rearguard => new Vector2(0f, -s * 0.78f),
                    _ => Vector2.zero
                },
                FormationShape.Circle or FormationShape.Box => div switch
                {
                    SquadDivision.Vanguard => new Vector2(0f, s * 0.48f),
                    SquadDivision.Center => new Vector2(0f, 0f),
                    SquadDivision.LeftWing => new Vector2(-s * 0.55f, 0f),
                    SquadDivision.RightWing => new Vector2(s * 0.55f, 0f),
                    SquadDivision.Rearguard => new Vector2(0f, -s * 0.52f),
                    _ => Vector2.zero
                },
                FormationShape.Echelon => div switch
                {
                    SquadDivision.Vanguard => new Vector2(0f, s * 0.45f),
                    SquadDivision.Center => new Vector2(0f, 0f),
                    SquadDivision.LeftWing => new Vector2(-s * 0.92f, -s * 0.32f),
                    SquadDivision.RightWing => new Vector2(s * 0.92f, -s * 0.32f),
                    SquadDivision.Rearguard => new Vector2(0f, -s * 0.65f),
                    _ => Vector2.zero
                },
                _ => div switch
                {
                    SquadDivision.Vanguard => new Vector2(0f, s * 0.52f),
                    SquadDivision.Center => new Vector2(0f, 0f),
                    SquadDivision.LeftWing => new Vector2(-s * 0.85f, 0.1f * s),
                    SquadDivision.RightWing => new Vector2(s * 0.85f, 0.1f * s),
                    SquadDivision.Rearguard => new Vector2(0f, -s * 0.62f),
                    _ => Vector2.zero
                }
            };
        }

        public static FormationPlacement FromDrag(Vector3 start, Vector3 end, Quaternion fallbackFacing)
        {
            Vector3 diff = end - start;
            diff.y = 0f;
            float width = diff.magnitude;
            if (width < 4f)
            {
                return new FormationPlacement
                {
                    Center = new Vector3(start.x, 0f, start.z),
                    Facing = fallbackFacing,
                    Width = 0f,
                    HasCustomFacing = false
                };
            }
            Vector3 right = diff / width;
            // Perpendicular to the left of drag vector: left-to-right drag faces +Z (north/forward).
            Vector3 forward = new Vector3(-right.z, 0f, right.x);
            return new FormationPlacement
            {
                Center = new Vector3((start.x + end.x) * 0.5f, 0f, (start.z + end.z) * 0.5f),
                Facing = Quaternion.LookRotation(forward, Vector3.up),
                Width = width,
                HasCustomFacing = true
            };
        }

        public static void ComputeWorldSlots(
            int size,
            FormationShape shape,
            Vector3 center,
            Quaternion facing,
            float width,
            List<Vector2> scratchLocal,
            List<Vector3> outWorld,
            List<Vector3> outLocal = null)
        {
            ComputeLocalOffsets(size, shape, width, scratchLocal);
            outWorld.Clear();
            outLocal?.Clear();
            for (int i = 0; i < scratchLocal.Count; i++)
            {
                Vector3 local = new Vector3(scratchLocal[i].x, 0f, scratchLocal[i].y);
                Vector3 wp = center + facing * local;
                float half = BattleTerrainHeight.ActiveHalfExtent - 4f;
                wp.x = Mathf.Clamp(wp.x, -half, half);
                wp.z = Mathf.Clamp(wp.z, -half, half);
                wp.y = BattleTerrainHeight.SampleHeight(wp.x, wp.z);
                outWorld.Add(wp);
                outLocal?.Add(local);
            }
        }
    }
}
