using UnityEngine;

namespace RiverMarch.Battle
{
    public sealed class MarchHorse : MonoBehaviour
    {
        public SkinnedMeshRenderer body;
        public Material[] coats;
        public SkinnedMeshRenderer barding;
        public Mesh[] suits;
        public Material[] hardware;

        public static void Apply(GameObject horse, int breed, int armor, int stirrups=0, int bridle=0)
        {
            if (!horse || !horse.TryGetComponent<MarchHorse>(out var kit)) return;
            kit.body.sharedMaterial = kit.coats[Mathf.Clamp(breed, 0, kit.coats.Length - 1)];
            kit.barding.sharedMesh = kit.suits[Mathf.Clamp(armor, 0, kit.suits.Length - 1)];
            if (kit.hardware?.Length == 6)
            {
                var materials = kit.barding.sharedMaterials;
                materials[3] = kit.hardware[Mathf.Clamp(stirrups,0,2)];
                materials[4] = kit.hardware[3+Mathf.Clamp(bridle,0,2)];
                kit.barding.sharedMaterials = materials;
            }
        }
    }
}
