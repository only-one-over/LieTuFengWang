using System.Collections.Generic;
using UnityEngine;

namespace RiverMarch.Battle
{
    /// <summary>
    /// High-density GPU-instanced swaying wild steppe grass renderer (10,000+ tufts in ~10 draw calls).
    /// Runs in both Edit Mode and Play Mode, automatically avoiding the dirt road, creek bed, and steep cliffs.
    /// Density scales dynamically with MobileQualityTier.
    /// </summary>
    [ExecuteAlways]
    public sealed class BattleGrassRenderer : MonoBehaviour
    {
        [SerializeField] private Mesh grassMesh;
        [SerializeField] private Material grassMaterial;
        [SerializeField] private int targetInstances = 34000;
        [SerializeField] private float scatterHalfX = 148f;
        [SerializeField] private float scatterHalfZ = 148f;
        [SerializeField] private bool creeksideOnly;
        [Range(0.15f, 1f)]
        [SerializeField] private float densityScale = 1f;

        private readonly List<Matrix4x4[]> _batches = new();
        private bool _built;

        public void Configure(Mesh mesh, Material mat, int count = 11500, bool onlyCreekside = false)
        {
            grassMesh = mesh;
            grassMaterial = mat;
            targetInstances = count;
            creeksideOnly = onlyCreekside;
            if (grassMaterial != null)
            {
                grassMaterial.enableInstancing = true;
            }
            RebuildBatches();
        }

        public void SetDensityScale(float scale)
        {
            densityScale = Mathf.Clamp(scale, 0.15f, 1f);
        }

        private void OnEnable()
        {
            if (!_built && grassMesh != null && grassMaterial != null)
            {
                RebuildBatches();
            }
        }

        public void RebuildBatches()
        {
            _batches.Clear();
            if (grassMesh == null || grassMaterial == null) return;
            grassMaterial.enableInstancing = true;

            var rng = new System.Random(creeksideOnly ? 4242 : 1337);
            var list = new List<Matrix4x4>(targetInstances);
            int attempts = targetInstances * (creeksideOnly ? 8 : 3);

            for (int i = 0; i < attempts && list.Count < targetInstances; i++)
            {
                float x = ((float)rng.NextDouble() * 2f - 1f) * scatterHalfX;
                float z = ((float)rng.NextDouble() * 2f - 1f) * (creeksideOnly ? 26f : scatterHalfZ);
                if (!creeksideOnly && !BattleTerrainHeight.HasRiverAndBridge)
                {
                    float edge = Mathf.Max(Mathf.Abs(x) / Mathf.Max(1f, scatterHalfX), Mathf.Abs(z) / Mathf.Max(1f, scatterHalfZ));
                    if (edge > 0.68f && rng.NextDouble() < (edge - 0.68f) / 0.32f) continue;
                }
                if (creeksideOnly)
                {
                    if (Mathf.Abs(x) < BattleTerrainHeight.BridgeHalfWidth + 1.0f) continue;
                    z = BattleTerrainHeight.SampleCreekCenterZ(x) + ((float)rng.NextDouble() * 2f - 1f) * (BattleTerrainHeight.SampleCreekHalfWidth(x) + 1.45f);
                    float sd = BattleTerrainHeight.SampleCreekSignedDist(x, z);
                    if (sd < -0.55f || sd > 1.35f) continue;
                    float clumpR = Mathf.PerlinNoise(x * 0.42f + 3.1f, z * 0.42f + 11.7f);
                    if (clumpR < 0.34f) continue;
                    float hr = BattleTerrainHeight.SampleGroundHeight(x, z);
                    float syr = 0.78f + (float)rng.NextDouble() * 0.72f;
                    float sxzr = 0.85f + (float)rng.NextDouble() * 0.65f;
                    list.Add(Matrix4x4.TRS(new Vector3(x, hr - 0.04f, z), Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f), new Vector3(sxzr, syr, sxzr)));
                    continue;
                }

                if (BattleTerrainHeight.HasRiverAndBridge)
                {
                    float roadDist = BattleTerrainHeight.SampleRoadDistance(x, z);
                    if (roadDist < 4.1f + (float)rng.NextDouble() * 1.4f) continue;
                }
                else if (BattleTerrainHeight.ActiveField == RiverMarch.Campaign.BattleFieldKind.Siege)
                {
                    if (Mathf.Abs(z) < 6f || (Mathf.Abs(x) < 26f && z > -20f && z < 36f)) continue;
                }

                // Keep creek water & damp shoreline mud mostly clear (reeds along edges allowed)
                float h = BattleTerrainHeight.SampleGroundHeight(x, z);
                if (BattleTerrainHeight.HasRiverAndBridge && h < BattleTerrainHeight.WaterLevel + 0.18f) continue;

                // Keep steep rocky cliffs grass-free
                Vector3 n = BattleTerrainHeight.SampleNormal(x, z);
                if (n.y < 0.78f) continue;

                // Soft continuous Ghibli meadow coverage (no sparse bare-dirt hair-plug gaps!)
                float clump = Mathf.PerlinNoise(x * 0.14f + 7.2f, z * 0.14f + 19.8f);
                if (clump < 0.12f) continue;

                // Dry fields sit below waterLevel in several maps. Only reeds on a real bank get extra height.
                bool bank = BattleTerrainHeight.HasRiverAndBridge && h < BattleTerrainHeight.WaterLevel + .95f;
                float lane = Mathf.SmoothStep(.68f, 1f, Mathf.InverseLerp(3f, 16f, Mathf.Abs(x)));
                float sy = (.54f + (float)rng.NextDouble() * .67f) * (.72f + clump * .55f) * (bank ? 1.24f : lane);
                float sxz = 1.02f + (float)rng.NextDouble() * .92f;
                float yaw = (float)rng.NextDouble() * 360f;

                Quaternion rot = Quaternion.FromToRotation(Vector3.up, Vector3.Lerp(Vector3.up, n, 0.35f)) * Quaternion.Euler(0f, yaw, 0f);
                list.Add(Matrix4x4.TRS(new Vector3(x, h - 0.03f, z), rot, new Vector3(sxz, sy, sxz)));
            }

            const int batchLimit = 1023;
            for (int start = 0; start < list.Count; start += batchLimit)
            {
                int count = Mathf.Min(batchLimit, list.Count - start);
                var arr = new Matrix4x4[count];
                list.CopyTo(start, arr, 0, count);
                _batches.Add(arr);
            }
            _built = true;
        }

        private void Update()
        {
            RenderAll(null);
        }

        public void RenderAll(Camera targetCamera)
        {
            if (!_built)
            {
                RebuildBatches();
                if (!_built) return;
            }
            if (grassMesh == null || grassMaterial == null) return;

            int activeBatches = Mathf.Max(1, Mathf.RoundToInt(_batches.Count * densityScale));
            for (int i = 0; i < activeBatches && i < _batches.Count; i++)
            {
                Graphics.DrawMeshInstanced(
                    grassMesh,
                    0,
                    grassMaterial,
                    _batches[i],
                    _batches[i].Length,
                    null,
                    UnityEngine.Rendering.ShadowCastingMode.Off,
                    true,
                    0,
                    targetCamera);
            }
        }
    }
}
