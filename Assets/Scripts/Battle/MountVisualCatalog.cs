using RiverMarch.Campaign;
using UnityEngine;

namespace RiverMarch.Battle
{
    /// <summary>
    /// Central catalog of style-matched low-poly horse prefabs, coat materials,
    /// and fantasy PolyArt attachments (unicorn horn / pegasus wings).
    /// Stored at Assets/Resources/HorsePro/MountVisualCatalog.asset.
    /// </summary>
    public sealed class MountVisualCatalog : ScriptableObject
    {
        public GameObject proWarHorsePrefab;
        public GameObject syntyWarHorsePrefab;
        public GameObject hornPrefab;
        public GameObject wingsPrefab;
        public Material[] syntyCoatMaterials;   // 10 coats (Horse_01..10)
        public Material[] polyArtCoatMaterials; // 3 coats (Tex1, Tex2, Chitu red)
        public Material hornMaterial;
        public Material wingsMaterial;
        public bool syntySkeletonCompatible;

        private static MountVisualCatalog s_cached;
        private Texture2D _coatPalette, _platePalette;

        // The PolyArt body and barding share UV cells but need different colors there.
        // In the original armor atlas cell 8 is blue cloth, also used by both hind legs.
        internal Texture2D FieldPalette(bool plates)
        {
            Texture2D palette = plates ? _platePalette : _coatPalette;
            if (palette) return palette;
            // Rows start at UV (0,0). The body map is neutral so each coat can tint it.
            int[] swatches = plates ? new[]
            {
                0x909ba1, 0xb6bbbd, 0x685741, 0xb99b63,
                0x372922, 0x352d2a, 0x413834, 0x453326,
                0x7b4b39, 0x533521, 0x40291e, 0x81858a,
                0x51392e, 0x443329, 0x443329, 0xc2bab1
            } : new[]
            {
                0x372823, 0xad8b70, 0x674438, 0x4c362c,
                0x231a17, 0x44322a, 0x422d21, 0x513526,
                0x97715a, 0x784e38, 0x815239, 0x49372e,
                0x96715a, 0x604437, 0x865942, 0x312623
            };
            palette = new Texture2D(4, 4, TextureFormat.RGBA32, false)
            {
                name = plates ? "FieldSteel" : "FieldBay",
                hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp
            };
            for (int i = 0; i < swatches.Length; i++)
            {
                int c = swatches[i];
                palette.SetPixel(i & 3, i >> 2, new Color32((byte)(c >> 16), (byte)(c >> 8), (byte)c, 255));
            }
            palette.Apply(false, true);
            if (plates) _platePalette = palette;
            else _coatPalette = palette;
            return palette;
        }

        private void OnDisable()
        {
            if (_coatPalette) { if (Application.isPlaying) Destroy(_coatPalette); else DestroyImmediate(_coatPalette); }
            if (_platePalette) { if (Application.isPlaying) Destroy(_platePalette); else DestroyImmediate(_platePalette); }
        }

        public static MountVisualCatalog Load()
        {
            if (s_cached != null) return s_cached;
            s_cached = Resources.Load<MountVisualCatalog>("HorsePro/MountVisualCatalog");
            return s_cached;
        }

        public static void ClearCache() => s_cached = null;

        public GameObject ResolveHorsePrefab(EquipMountDef mount)
        {
            if (mount != null && mount.UseSyntyModel && syntySkeletonCompatible && syntyWarHorsePrefab != null)
                return syntyWarHorsePrefab;
            if (proWarHorsePrefab != null)
                return proWarHorsePrefab;
            return Resources.Load<GameObject>("HorsePro/ProWarHorse") ?? Resources.Load<GameObject>("Architecture/WarHorse");
        }

        public Material ResolveCoatMaterial(EquipMountDef mount, bool isSyntyInstance)
        {
            if (mount == null) return null;
            if (isSyntyInstance && syntyCoatMaterials != null && syntyCoatMaterials.Length > 0)
                return syntyCoatMaterials[Mathf.Clamp(mount.CoatIndex, 0, syntyCoatMaterials.Length - 1)];
            if (polyArtCoatMaterials != null && polyArtCoatMaterials.Length > 0)
            {
                // When falling back to PolyArt horse for a Synty-only mount, map CoatIndex cleanly
                int idx = mount.UseSyntyModel ? (mount.CoatIndex % Mathf.Min(2, polyArtCoatMaterials.Length))
                    : Mathf.Clamp(mount.CoatIndex, 0, polyArtCoatMaterials.Length - 1);
                return polyArtCoatMaterials[idx];
            }
            return null;
        }

        public static GameObject ResolvePrefab(EquipMountDef mount)
        {
            var cat = Load();
            if (cat != null) return cat.ResolveHorsePrefab(mount);
            return Resources.Load<GameObject>("HorsePro/ProWarHorse") ?? Resources.Load<GameObject>("Architecture/WarHorse");
        }
    }
}
