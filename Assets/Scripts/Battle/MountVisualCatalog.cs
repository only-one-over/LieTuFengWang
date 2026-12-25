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
