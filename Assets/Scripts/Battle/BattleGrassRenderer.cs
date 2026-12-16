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
        [SerializeField] private int targetInstances = 11500;
        [SerializeField] private float scatterHalfX = 48f;
        [SerializeField] private float scatterHalfZ = 42f;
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
                float z = ((float)rng.NextDouble() * 2f - 1f) * (creeksideOnly ? 18f : scatterHalfZ);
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

                // Keep central dirt road clear (allow sparse tufts right along shoulder edges!)
                float roadDist = BattleTerrainHeight.SampleRoadDistance(x, z);
                if (roadDist < 4.1f + (float)rng.NextDouble() * 1.4f) continue;

                // Keep creek water & damp shoreline mud mostly clear (reeds along edges allowed)
                float h = BattleTerrainHeight.SampleGroundHeight(x, z);
                if (h < BattleTerrainHeight.WaterLevel + 0.18f) continue;

                // Keep steep rocky cliffs grass-free
                Vector3 n = BattleTerrainHeight.SampleNormal(x, z);
                if (n.y < 0.80f) continue;

                // Slight clumping via Perlin noise so grass feels wild and organic, not like a manicured golf course
                float clump = Mathf.PerlinNoise(x * 0.19f + 7.2f, z * 0.19f + 19.8f);
                if (clump < 0.28f) continue;

                // Taller lush tufts near the creek bank!
                float bankBoost = h < BattleTerrainHeight.WaterLevel + 0.95f ? 1.55f : 1.0f;
                float sy = (0.68f + (float)rng.NextDouble() * 0.88f) * bankBoost * (0.75f + clump * 0.45f);
                float sxz = 0.78f + (float)rng.NextDouble() * 0.82f;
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
