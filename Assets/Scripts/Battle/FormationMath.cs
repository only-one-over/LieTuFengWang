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

            float spacing = shape == FormationShape.Loose ? 3.4f : 2.05f;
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
                for (int i = 0; i < n; i++)
                {
                    float x = (i - (n - 1) * 0.5f) * spacing;
                    float z = -row * spacing;
                    output.Add(new Vector2(x, z));
                }
            }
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
