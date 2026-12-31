using System;
using System.Collections.Generic;
using UnityEngine;

namespace RiverMarch.Combat
{
    /// <summary>
    /// Shares Material variants per (baseMaterial, paletteTexture, baseColor32) so BattleSoldier
    /// renderers stay 100% URP SRP-Batcher compatible with ZERO idle MaterialPropertyBlocks.
    /// </summary>
    internal static class SoldierMaterialCache
    {
        private readonly struct Key : IEquatable<Key>
        {
            public readonly EntityId BaseMatId;
            public readonly EntityId PaletteId;
            public readonly uint ColorRgba;

            public Key(Material baseMat, Texture palette, Color32 color)
            {
                BaseMatId = baseMat != null ? baseMat.GetEntityId() : default;
                PaletteId = palette != null ? palette.GetEntityId() : default;
                ColorRgba = ((uint)color.r << 24) | ((uint)color.g << 16) | ((uint)color.b << 8) | color.a;
            }

            public bool Equals(Key other) =>
                BaseMatId == other.BaseMatId && PaletteId == other.PaletteId && ColorRgba == other.ColorRgba;

            public override bool Equals(object obj) => obj is Key other && Equals(other);

            public override int GetHashCode() => HashCode.Combine(BaseMatId, PaletteId, ColorRgba);
        }

        private static readonly int IdBaseMap = Shader.PropertyToID("_BaseMap");
        private static readonly int IdBaseColor = Shader.PropertyToID("_BaseColor");
        private static readonly Dictionary<Key, Material> Cache = new(32);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCache()
        {
            foreach (var kv in Cache)
            {
                if (kv.Value != null)
                {
                    if (Application.isPlaying) UnityEngine.Object.Destroy(kv.Value);
                    else UnityEngine.Object.DestroyImmediate(kv.Value);
                }
            }
            Cache.Clear();
        }

        public static Material GetOrCreate(Material baseMat, Texture paletteOverride, Color baseColor)
        {
            if (baseMat == null) return null;
            Color32 wantC32 = baseColor;
            bool hasBaseColorProp = baseMat.HasProperty(IdBaseColor);
            Color32 origC32 = hasBaseColorProp ? (Color32)baseMat.GetColor(IdBaseColor) : new Color32(255, 255, 255, 255);
            bool sameColor = !hasBaseColorProp ||
                (wantC32.r == origC32.r && wantC32.g == origC32.g && wantC32.b == origC32.b && wantC32.a == origC32.a);
            bool sameTex = paletteOverride == null ||
                (baseMat.HasProperty(IdBaseMap) && baseMat.GetTexture(IdBaseMap) == paletteOverride);

            // Exact match with the original shared asset -> reuse directly (zero new material!)
            if (sameColor && sameTex) return baseMat;

            var key = new Key(baseMat, paletteOverride, wantC32);
            if (Cache.TryGetValue(key, out Material cached) && cached != null)
                return cached;

            var variant = new Material(baseMat)
            {
                name = $"{baseMat.name}_SRPB_{wantC32.r:X2}{wantC32.g:X2}{wantC32.b:X2}",
                enableInstancing = false
            };
            if (paletteOverride != null && variant.HasProperty(IdBaseMap))
                variant.SetTexture(IdBaseMap, paletteOverride);
            if (hasBaseColorProp)
                variant.SetColor(IdBaseColor, baseColor);

            Cache[key] = variant;
            return variant;
        }
    }
}
