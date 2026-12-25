using UnityEngine;

namespace RiverMarch.Battle
{
    // Editor source for direct scene bindings and reusable props for dynamic battlefields.
    public sealed class BattleArt : ScriptableObject
    {
        [System.Serializable]
        public struct Prop
        {
            public string original;
            public Mesh mesh;
            public Material material;
            public Material foliage;
        }

        public GameObject[] generals;
        public Mesh[] crowd;
        public GameObject boss, ally, enemy, archer;
        public GameObject[] specialistAllies, specialistEnemies;

        public GameObject Specialist(Campaign.TroopKind kind, bool friendly)
        {
            var set = friendly ? specialistAllies : specialistEnemies;
            int index = (int)kind - (int)Campaign.TroopKind.Pikeman;
            return set != null && index >= 0 && index < set.Length ? set[index] : null;
        }
        public Prop[] props;
        public Prop cart, bush;
        public Material enemyCanvas;

        public static BattleArt Load()
        {
            var art = Resources.Load<BattleArt>("RiverMarch/BattleArt");
            if (!art) return null;
            if (art.generals?.Length == 3 && System.Array.TrueForAll(art.generals, model => model != null)
                && art.boss && art.ally && art.enemy && art.archer && art.props != null)
                return art;
            Debug.LogWarning("Incomplete local battle art. Skipping dynamic field dressing.");
            return null;
        }

        public void DressField()
        {
            if (BattleTerrainHeight.ActiveField == Campaign.BattleFieldKind.Court) return;
            bool valley = BattleTerrainHeight.HasRiverAndBridge && !BattleTerrainHeight.ExpandedField;
            var env = GameObject.Find(valley ? "Environment" : "DynamicFieldEnv");
            if (!env || env.transform.Find("CampDetails")) return;
            var root = new GameObject("CampDetails").transform;
            root.SetParent(env.transform, false);
            foreach (var f in env.GetComponentsInChildren<MeshFilter>())
            {
                if (!f.sharedMesh || !f.TryGetComponent<MeshRenderer>(out var renderer)) continue;
                if (f.name == "BattlefieldTerrain" || f.sharedMesh.name.Contains("Terrain"))
                {
                    var block = new MaterialPropertyBlock();
                    renderer.GetPropertyBlock(block);
                    block.SetFloat("_PaletteMix", .74f);
                    renderer.SetPropertyBlock(block);
                }
                foreach (var p in props)
                {
                    if (p.original != f.sharedMesh.name || !p.mesh || !p.material) continue;
                    f.sharedMesh = p.mesh;
                    renderer.sharedMaterials = p.foliage ? new[] {p.material, p.foliage} : new[] {p.material};
                    if (enemyCanvas && p.original.StartsWith("MilitaryTent") && f.transform.position.z > 0)
                        renderer.sharedMaterial = enemyCanvas;
                    break;
                }
            }

            void Add(Prop p, float x, float z, float yaw, float scale)
            {
                if (!p.mesh || !p.material) return;
                var go = new GameObject(p.mesh.name);
                go.transform.SetParent(root, false);
                go.transform.position = new Vector3(x, BattleTerrainHeight.SampleGroundHeight(x, z) - .05f, z);
                go.transform.rotation = Quaternion.Euler(0, yaw, 0);
                go.transform.localScale = Vector3.one * scale;
                go.AddComponent<MeshFilter>().sharedMesh = p.mesh;
                go.AddComponent<MeshRenderer>().sharedMaterial = p.material;
            }

            foreach (int side in new[]{-1, 1})
            {
                if (valley) Add(cart, side*10.1f, side*20.5f, side*25, .88f);
                for (int i=0; i<18; i++)
                {
                    float z = (i-8.5f)*(valley ? 4.2f : 9);
                    float x = side*((valley ? 19 : 58) + i*13%9);
                    if (BattleTerrainHeight.HasRiverAndBridge && Mathf.Abs(z)<6) continue;
                    Add(bush, x, z, i*137, .52f+i%4*.14f);
                }
            }
        }
    }
}
