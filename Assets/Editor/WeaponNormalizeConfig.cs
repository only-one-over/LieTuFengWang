using System;
using System.Collections.Generic;
using UnityEngine;

namespace RiverMarch.Editor
{
    public enum NormalizedItemKind
    {
        Melee = 0,
        Polearm = 1,
        Bow = 2,
        Crossbow = 3,
        Shield = 4,
        Quiver = 5
    }

    [Serializable]
    public readonly struct NormalizeSpec
    {
        public readonly string SourcePath;
        public readonly string OutputName;
        public readonly NormalizedItemKind Kind;
        public readonly float GripRatio;
        public readonly Vector3 ExtraEuler;
        public readonly Vector3 ExtraOffset;
        public readonly float Scale;
        public readonly string MaterialPath;

        public NormalizeSpec(
            string sourcePath,
            string outputName,
            NormalizedItemKind kind,
            float gripRatio = -1f,
            Vector3 extraEuler = default,
            Vector3 extraOffset = default,
            float scale = 1f,
            string materialPath = null)
        {
            SourcePath = sourcePath;
            OutputName = outputName;
            Kind = kind;
            GripRatio = gripRatio;
            ExtraEuler = extraEuler;
            ExtraOffset = extraOffset;
            Scale = scale <= 0.001f ? 1f : scale;
            MaterialPath = materialPath;
        }
    }

    /// <summary>
    /// Declarative micro-tuning overrides for source weapon/shield/quiver assets whose native
    /// pivots or thicknesses differ from the standard Synty conventions.
    /// Assets not listed here automatically derive grip origins from Mesh.bounds.
    /// </summary>
    public static class WeaponNormalizeConfig
    {
        public const string OutputDir = "Assets/Prefabs/NormalizedWeapons";

        public readonly struct Override
        {
            public readonly float GripRatio;
            public readonly Vector3 ExtraEuler;
            public readonly Vector3 ExtraOffset;
            public readonly float Scale;

            public Override(float gripRatio = -1f, Vector3 extraEuler = default, Vector3 extraOffset = default, float scale = 1f)
            {
                GripRatio = gripRatio;
                ExtraEuler = extraEuler;
                ExtraOffset = extraOffset;
                Scale = scale <= 0.001f ? 1f : scale;
            }
        }

        public static readonly Dictionary<string, Override> Overrides = new(StringComparer.OrdinalIgnoreCase)
        {
            // Soldier kingdom sword (SM_Wep_Sword_08) scaled slightly sleeker for regular infantry
            ["NW_T2_Shield_Sword"] = new Override(gripRatio: 0.16f, scale: 0.88f),
            // Soldier halberd grip balanced closer to lower-middle shaft
            ["NW_SM_Wep_Halberd_01"] = new Override(gripRatio: 0.34f, extraEuler: new Vector3(0f, 90f, 0f), scale: 1.05f),
            // Soldier kite shield asset (pivot at bottom tip; tuned thickness clears fingers cleanly)
            ["NW_T2_SM_Wep_Shield_01"] = new Override(gripRatio: 0.52f, extraOffset: new Vector3(0f, 0f, 0.032f), scale: 0.78f),
            // Crossbow rotated so barrel points along +Z when mounted via HandGrip
            ["NW_SM_Prop_Crossbow_01"] = new Override(gripRatio: 0.28f, extraEuler: new Vector3(90f, 0f, 0f), scale: 1f),
            // Quivers scaled to realistic back size; Quiver_02 rotated so flat wide face hugs torso
            ["NW_SM_Prop_Quiver_01"] = new Override(gripRatio: 0.50f, extraEuler: Vector3.zero, scale: 0.62f),
            ["NW_SM_Prop_Quiver_02"] = new Override(gripRatio: 0.50f, extraEuler: new Vector3(0f, 90f, 0f), scale: 0.62f),
        };
    }
}
