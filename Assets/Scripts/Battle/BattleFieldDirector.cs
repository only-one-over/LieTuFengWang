using System.Collections.Generic;
using RiverMarch.Campaign;
using UnityEngine;
using UnityEngine.Rendering;

namespace RiverMarch.Battle
{
    /// <summary>
    /// Dynamically configures MobileBattleSlice for any of the 7 PC battlefield presets:
    /// Plain (长风原), Bridge (渡河木桥), Grove (松林古道), Ridge (苍山隘口),
    /// Village (田庄村落), Siege (城关 / 虎牢关), Court (校场).
    /// When running the default standalone Bridge skirmish, leaves the hand-crafted baked scene untouched.
    /// </summary>
    public sealed class BattleFieldDirector : MonoBehaviour
    {
        [SerializeField] private GameObject gatehousePrefab;
        [SerializeField] private GameObject portcullisPrefab;
        [SerializeField] private GameObject rampartPrefab;
        [SerializeField] private GameObject cityFortPrefab;
        [SerializeField] private GameObject cityHousePrefab;
        [SerializeField] private GameObject cityBeaconPrefab;
        [SerializeField] private GameObject pineAPrefab;
        [SerializeField] private GameObject pineBPrefab;
        [SerializeField] private GameObject boulderAPrefab;
        [SerializeField] private GameObject boulderBPrefab;
        [SerializeField] private GameObject tentRoundPrefab;
        [SerializeField] private GameObject brazierPrefab;
        [SerializeField] private GameObject weaponRackPrefab;
        [SerializeField] private GameObject grainSackPrefab;
        [SerializeField] private GameObject cratePrefab;
        [SerializeField] private Material terrainMaterial;
        [SerializeField] private Material cityStoneMaterial;

        private GameObject _dynamicRoot;
        private Mesh _dynamicTerrainMesh;
        private Texture2D _dynamicSplat;
        private Material _dynamicTerrainMat;
        private SiegeController _siege;

        public SiegeController ActiveSiege => _siege;

        private void OnDestroy()
        {
            _siege?.Dispose();
            if (_dynamicTerrainMesh != null) Destroy(_dynamicTerrainMesh);
            if (_dynamicSplat != null) Destroy(_dynamicSplat);
            if (_dynamicTerrainMat != null) Destroy(_dynamicTerrainMat);
            BattleTerrainHeight.SetActiveField(BattleFieldKind.Bridge, false);
        }

        public void ConfigureField(BattleFieldKind field, bool expanded, int wallBonus = 0)
        {
            if (field == BattleFieldKind.Bridge && !expanded)
            {
                BattleTerrainHeight.SetActiveField(BattleFieldKind.Bridge, false);
                return;
            }

            BattleTerrainHeight.SetActiveField(field, expanded);

            // Hide default baked bridge-valley props & water (keep lighting, sky, reflection probe, volume!)
            GameObject defaultEnv = GameObject.Find("Environment");
            if (defaultEnv != null)
            {
                for (int i = 0; i < defaultEnv.transform.childCount; i++)
                {
                    Transform ch = defaultEnv.transform.GetChild(i);
                    if (field == BattleFieldKind.Bridge && expanded && (ch.name == "CreekWater" || ch.name == "TimberBridge"))
                        continue;
                    if (ch.name == "WildSteppeGrass" && field != BattleFieldKind.Court)
                        continue;
                    ch.gameObject.SetActive(false);
                }
            }

            if (_dynamicRoot != null) Destroy(_dynamicRoot);
            _dynamicRoot = new GameObject("DynamicFieldEnv");

            BuildDynamicTerrain(field, _dynamicRoot.transform);

            if (field == BattleFieldKind.Bridge && expanded && defaultEnv != null)
            {
                // Keep bridge & expand water across the 1280x1280 muster valley
                Transform water = defaultEnv.transform.Find("CreekWater");
                if (water != null) water.localScale = new Vector3(2.15f, 1f, 1.0f);
            }

            // Re-scatter swaying steppe grass onto the new terrain heightfield
            if (defaultEnv != null && field != BattleFieldKind.Court)
            {
                Transform grassT = defaultEnv.transform.Find("WildSteppeGrass");
                if (grassT != null)
                {
                    var gr = grassT.GetComponent<BattleGrassRenderer>();
                    if (gr != null) gr.RebuildBatches();
                }
            }

            if (field == BattleFieldKind.Siege)
            {
                BuildSiegeFortress(_dynamicRoot.transform, wallBonus);
            }
            else if (field == BattleFieldKind.Court)
            {
                BuildCourtArena(_dynamicRoot.transform);
            }
            else
            {
                BuildOpenFieldProps(field, _dynamicRoot.transform);
            }

            Camera cam = Camera.main;
            if (cam != null && cam.farClipPlane < 1200f) cam.farClipPlane = 1200f;
        }

        private void BuildDynamicTerrain(BattleFieldKind field, Transform parent)
        {
            float size = BattleTerrainHeight.ActiveWorldSize;
            float half = size * 0.5f;
            int res = field == BattleFieldKind.Court ? 64 : 192;
            var verts = new Vector3[(res + 1) * (res + 1)];
            var uvs = new Vector2[verts.Length];
            var tris = new int[res * res * 6];

            for (int j = 0; j <= res; j++)
            {
                float v = j / (float)res;
                float z = -half + v * size;
                for (int i = 0; i <= res; i++)
                {
                    float u = i / (float)res;
                    float x = -half + u * size;
                    int idx = j * (res + 1) + i;
                    verts[idx] = new Vector3(x, BattleTerrainHeight.SampleGroundHeight(x, z), z);
                    uvs[idx] = new Vector2(u, v);
                }
            }
            int ti = 0;
            for (int j = 0; j < res; j++)
            {
                for (int i = 0; i < res; i++)
                {
                    int k = j * (res + 1) + i;
                    int l = k + res + 1;
                    tris[ti++] = k; tris[ti++] = l; tris[ti++] = k + 1;
                    tris[ti++] = k + 1; tris[ti++] = l; tris[ti++] = l + 1;
                }
            }

            _dynamicTerrainMesh = new Mesh { name = "DynamicTerrain_" + field, indexFormat = IndexFormat.UInt32 };
            _dynamicTerrainMesh.vertices = verts;
            _dynamicTerrainMesh.uv = uvs;
            _dynamicTerrainMesh.triangles = tris;
            _dynamicTerrainMesh.RecalculateNormals();
            _dynamicTerrainMesh.RecalculateTangents();
            _dynamicTerrainMesh.RecalculateBounds();

            // Splatmap (R=Dirt, G=Grass, B=Rock, A=Pebble)
            const int sRes = 256;
            _dynamicSplat = new Texture2D(sRes, sRes, TextureFormat.RGBA32, false, true)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            var px = new Color[sRes * sRes];
            for (int j = 0; j < sRes; j++)
            {
                float z = -half + (j / (float)(sRes - 1)) * size;
                for (int i = 0; i < sRes; i++)
                {
                    float x = -half + (i / (float)(sRes - 1)) * size;
                    Vector3 n = BattleTerrainHeight.SampleNormal(x, z);
                    float slope = Mathf.Clamp01(1f - n.y);
                    float rock = Mathf.SmoothStep(0.08f, 0.30f, slope);
                    float dirt = 0f;
                    float pebble = 0f;
                    if (field == BattleFieldKind.Court) dirt = 1f;
                    else if (field == BattleFieldKind.Siege)
                    {
                        float road = 1f - Mathf.SmoothStep(5f, 12f, Mathf.Abs(x));
                        float yard = 1f - Mathf.SmoothStep(18f, 36f, Mathf.Max(Mathf.Abs(x), Mathf.Abs(z - 8f)));
                        dirt = Mathf.Clamp01(Mathf.Max(road, yard * 0.85f));
                    }
                    else if (field == BattleFieldKind.Bridge)
                    {
                        dirt = 1f - Mathf.SmoothStep(2.5f, 8.5f, BattleTerrainHeight.SampleRoadDistance(x, z));
                        pebble = 1f - Mathf.SmoothStep(0.5f, 4.5f, BattleTerrainHeight.SampleCreekSignedDist(x, z));
                    }
                    else if (field == BattleFieldKind.Village || field == BattleFieldKind.Grove)
                    {
                        dirt = 1f - Mathf.SmoothStep(3.5f, 9.5f, Mathf.Abs(x));
                    }
                    else if (field == BattleFieldKind.Ridge)
                    {
                        dirt = (1f - Mathf.SmoothStep(4f, 12f, Mathf.Abs(x))) * 0.72f;
                        rock = Mathf.Clamp01(rock + Mathf.SmoothStep(16f, 42f, Mathf.Abs(x)) * 0.55f);
                    }
                    float grass = Mathf.Clamp01(1f - Mathf.Max(dirt, Mathf.Max(rock, pebble)));
                    px[j * sRes + i] = new Color(dirt, grass, rock, pebble);
                }
            }
            _dynamicSplat.SetPixels(px);
            _dynamicSplat.Apply(false, true);

            var go = new GameObject("DynamicTerrain");
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = _dynamicTerrainMesh;
            var mr = go.AddComponent<MeshRenderer>();
            if (terrainMaterial != null)
            {
                _dynamicTerrainMat = new Material(terrainMaterial);
                _dynamicTerrainMat.SetTexture("_SplatMap", _dynamicSplat);
                _dynamicTerrainMat.SetFloat("_WorldSize", size);
                _dynamicTerrainMat.SetFloat("_WaterLevel", field == BattleFieldKind.Bridge ? BattleTerrainHeight.WaterLevel : -20f);
                if (field == BattleFieldKind.Plain) _dynamicTerrainMat.SetColor("_GrassTint", new Color(0.92f, 0.86f, 0.66f, 1f));
                else if (field == BattleFieldKind.Grove) _dynamicTerrainMat.SetColor("_GrassTint", new Color(0.68f, 0.78f, 0.58f, 1f));
                else if (field == BattleFieldKind.Ridge) _dynamicTerrainMat.SetColor("_GrassTint", new Color(0.76f, 0.72f, 0.60f, 1f));
                else if (field == BattleFieldKind.Court) _dynamicTerrainMat.SetColor("_DirtTint", new Color(0.86f, 0.78f, 0.64f, 1f));
                mr.sharedMaterial = _dynamicTerrainMat;
            }
            mr.receiveShadows = true;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            go.AddComponent<MeshCollider>().sharedMesh = _dynamicTerrainMesh;
        }

        private void BuildSiegeFortress(Transform parent, int wallBonus)
        {
            GameObject gate = gatehousePrefab != null ? gatehousePrefab : Resources.Load<GameObject>("Architecture/SiegeGatehouse");
            GameObject port = portcullisPrefab != null ? portcullisPrefab : Resources.Load<GameObject>("Architecture/SiegePortcullis");
            GameObject ramp = rampartPrefab != null ? rampartPrefab : Resources.Load<GameObject>("Architecture/SiegeRampart");
            GameObject fort = cityFortPrefab != null ? cityFortPrefab : Resources.Load<GameObject>("Architecture/CityFort");
            GameObject house = cityHousePrefab != null ? cityHousePrefab : Resources.Load<GameObject>("Architecture/CityHouse");
            GameObject beacon = cityBeaconPrefab != null ? cityBeaconPrefab : Resources.Load<GameObject>("Architecture/CityBeacon");

            if (gate != null) SpawnAt(gate, parent, 0f, 0f, 0f, 1f);
            Transform portT = null;
            if (port != null)
            {
                GameObject p = SpawnAt(port, parent, 0f, 0f, 0f, 1f);
                p.name = "SiegePortcullis_Active";
                portT = p.transform;
            }
            if (ramp != null)
            {
                for (float x = 13.8f; x <= 162f; x += 6.0f)
                {
                    SpawnAt(ramp, parent, x, 0f, 0f, 1f);
                    SpawnAt(ramp, parent, -x, 0f, 0f, 1f);
                }
            }
            if (fort != null)
            {
                SpawnAt(fort, parent, 0f, 38f, 180f, 1.35f);
                BattleTerrainHeight.Obstacles.Add(new FieldObstacle { Kind = "fort", X = 0f, Z = 38f, Radius = 5.4f, Size = 1.35f });
            }
            if (house != null)
            {
                foreach (Vector3 h in new[] { new Vector3(-18f, 22f, 90f), new Vector3(18f, 22f, -90f), new Vector3(-22f, 36f, 8f), new Vector3(22f, 36f, -8f) })
                {
                    SpawnAt(house, parent, h.x, h.y, h.z, 1.15f);
                    BattleTerrainHeight.Obstacles.Add(new FieldObstacle { Kind = "house", X = h.x, Z = h.y, Radius = 4.2f, Size = 1.15f });
                }
            }
            if (beacon != null)
            {
                SpawnAt(beacon, parent, -10.5f, -3.6f, 0f, 1.1f);
                SpawnAt(beacon, parent, 10.5f, -3.6f, 0f, 1.1f);
                SpawnAt(beacon, parent, -18f, -13f, 0f, 1.0f);
                SpawnAt(beacon, parent, 18f, -13f, 0f, 1.0f);
                SpawnAt(beacon, parent, 0f, 24f, 0f, 1.25f);
            }
            if (brazierPrefab != null)
            {
                foreach (Vector2 bp in new[] { new Vector2(-7.5f, -4.2f), new Vector2(7.5f, -4.2f), new Vector2(-18f, -18f), new Vector2(18f, -18f), new Vector2(-5f, 24f), new Vector2(5f, 24f) })
                    SpawnAt(brazierPrefab, parent, bp.x, bp.y, 0f, 1.15f);
            }
            if (tentRoundPrefab != null)
            {
                SpawnSolidPavilion(tentRoundPrefab, parent, -18f, -8.5f, 180f, 0.72f);
                SpawnSolidPavilion(tentRoundPrefab, parent, 18f, -8.5f, 180f, 0.72f);
            }

            _siege = new SiegeController(parent, portT, wallBonus);
        }

        private void BuildCourtArena(Transform parent)
        {
            GameObject ramp = rampartPrefab != null ? rampartPrefab : Resources.Load<GameObject>("Architecture/SiegeRampart");
            if (ramp != null)
            {
                for (float p = -60f; p <= 60f; p += 6f)
                {
                    SpawnAt(ramp, parent, p, 60f, 0f, 0.95f);
                    SpawnAt(ramp, parent, p, -60f, 180f, 0.95f);
                    SpawnAt(ramp, parent, -60f, p, 90f, 0.95f);
                    SpawnAt(ramp, parent, 60f, p, -90f, 0.95f);
                }
            }
            if (tentRoundPrefab != null)
            {
                SpawnSolidPavilion(tentRoundPrefab, parent, 0f, 44f, 180f, 1.15f);
                SpawnSolidPavilion(tentRoundPrefab, parent, -32f, 36f, 155f, 0.90f);
                SpawnSolidPavilion(tentRoundPrefab, parent, 32f, 36f, -155f, 0.90f);
            }
            if (weaponRackPrefab != null)
            {
                SpawnAt(weaponRackPrefab, parent, -18f, 0f, 90f, 1.2f);
                SpawnAt(weaponRackPrefab, parent, 18f, 0f, -90f, 1.2f);
                SpawnAt(weaponRackPrefab, parent, -18f, 24f, 90f, 1.2f);
                SpawnAt(weaponRackPrefab, parent, 18f, 24f, -90f, 1.2f);
            }
            if (brazierPrefab != null)
            {
                foreach (Vector2 bp in new[] { new Vector2(-14f, -14f), new Vector2(14f, -14f), new Vector2(-14f, 14f), new Vector2(14f, 14f), new Vector2(-36f, -36f), new Vector2(36f, -36f), new Vector2(-36f, 36f), new Vector2(36f, 36f) })
                    SpawnAt(brazierPrefab, parent, bp.x, bp.y, 0f, 1.2f);
            }
        }

        private void BuildOpenFieldProps(BattleFieldKind field, Transform parent)
        {
            GameObject house = cityHousePrefab != null ? cityHousePrefab : Resources.Load<GameObject>("Architecture/CityHouse");
            var rng = new System.Random((int)field * 1009 + 42);
            List<FieldObstacle> obs = BattleTerrainHeight.Obstacles;
            for (int i = 0; i < obs.Count; i++)
            {
                FieldObstacle b = obs[i];
                GameObject prefab = null;
                float scale = b.Size;
                if (b.Kind == "house") { prefab = house; scale = b.Size * 1.05f; }
                else if (b.Kind == "rock") { prefab = (i % 2 == 0 || boulderBPrefab == null) ? boulderAPrefab : boulderBPrefab; scale = b.Size * 0.9f; }
                else if (b.Kind == "pine") { prefab = (i % 2 == 0 || pineBPrefab == null) ? pineAPrefab : pineBPrefab; scale = b.Size * 1.15f; }
                if (prefab == null) continue;
                float yaw = b.Kind == "house" ? (b.X < 0f ? 90f : -90f) + (float)(rng.NextDouble() * 14.0 - 7.0) : (float)(rng.NextDouble() * 360.0);
                SpawnAt(prefab, parent, b.X, b.Z, yaw, scale, b.Kind == "rock" ? -0.35f : 0f);
                if (b.Kind == "house" && grainSackPrefab != null && i % 2 == 0)
                    SpawnAt(grainSackPrefab, parent, b.X + (b.X < 0f ? 3.8f : -3.8f), b.Z + 1.4f, yaw, 1.1f);
                if (b.Kind == "house" && cratePrefab != null && i % 3 == 0)
                    SpawnAt(cratePrefab, parent, b.X + (b.X < 0f ? 3.9f : -3.9f), b.Z - 1.5f, yaw, 1.05f);
            }

            // Perimeter scenic pines & flanking field camps across the 1280x1280 landscape
            if (pineAPrefab != null && field != BattleFieldKind.Grove)
            {
                int count = field == BattleFieldKind.Plain ? 64 : 84;
                for (int i = 0; i < count; i++)
                {
                    float ang = (i / (float)count) * Mathf.PI * 2f + (float)(rng.NextDouble() * 0.14);
                    float rad = 320f + (float)rng.NextDouble() * 210f;
                    float x = Mathf.Cos(ang) * rad;
                    float z = Mathf.Sin(ang) * rad;
                    SpawnAt((i % 2 == 0 || pineBPrefab == null) ? pineAPrefab : pineBPrefab, parent, x, z, (float)rng.NextDouble() * 360f, 1.6f + (float)rng.NextDouble() * 1.1f);
                }
            }
            if (tentRoundPrefab != null && (field == BattleFieldKind.Plain || field == BattleFieldKind.Village))
            {
                SpawnSolidPavilion(tentRoundPrefab, parent, 0f, -155f, 180f, 1.25f);
                SpawnSolidPavilion(tentRoundPrefab, parent, 0f, 155f, 0f, 1.25f);
                if (brazierPrefab != null)
                {
                    SpawnAt(brazierPrefab, parent, -10f, -142f, 0f, 1.2f);
                    SpawnAt(brazierPrefab, parent, 10f, -142f, 0f, 1.2f);
                    SpawnAt(brazierPrefab, parent, -10f, 142f, 0f, 1.2f);
                    SpawnAt(brazierPrefab, parent, 10f, 142f, 0f, 1.2f);
                }
            }
            _ = cityStoneMaterial;
        }

        private static GameObject SpawnSolidPavilion(GameObject prefab, Transform parent, float x, float z, float yaw, float scale)
        {
            GameObject go = SpawnAt(prefab, parent, x, z, yaw, scale);
            if (go != null && go.GetComponent<Collider>() == null)
            {
                var cc = go.AddComponent<CapsuleCollider>();
                cc.radius = 2.9f;
                cc.height = 4.4f;
                cc.center = new Vector3(0f, 2.0f, 0f);
            }
            BattleTerrainHeight.Obstacles.Add(new FieldObstacle { Kind = "tent", X = x, Z = z, Radius = 2.9f * scale, Size = scale });
            return go;
        }

        private static GameObject SpawnAt(GameObject prefab, Transform parent, float x, float z, float yaw, float scale, float yOffset = 0f)
        {
            float y = BattleTerrainHeight.SampleGroundHeight(x, z) + yOffset;
            GameObject g = Instantiate(prefab, new Vector3(x, y, z), Quaternion.Euler(0f, yaw, 0f), parent);
            g.transform.localScale = Vector3.one * scale;
            return g;
        }
    }
}
