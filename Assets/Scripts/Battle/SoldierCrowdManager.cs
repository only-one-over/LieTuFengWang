using System;
using System.Collections.Generic;
using RiverMarch.Combat;
using RiverMarch.Mobile;
using UnityEngine;
using UnityEngine.Rendering;

namespace RiverMarch.Battle
{
    public enum SoldierBatArchetype
    {
        SwordShield = 0,
        Spearman = 1,
        Archer = 2,
        Elite = 3
    }

    [Serializable]
    public struct BatClipInfo
    {
        public string name;
        public int start;
        public int count;
        public bool loop;
    }

    [Serializable]
    public struct BatMetadata
    {
        public int numBones;
        public int numFrames;
        public float fps;
        public BatClipInfo[] clips;
    }

    /// <summary>
    /// High-performance crowd manager combining:
    /// 1. O(N) zero-GC spatial hash grid for soldier neighbor separation (replaces O(N^2) scan)
    /// 2. Single-draw-call GPU-instanced soft dark Blob Shadows (contact shadows) under all warriors
    /// 3. Seamless distance-based SkinnedMeshRenderer <-> GPU-instanced BAT (Bone Animation Texture) switching
    ///    scaled by MobileQualityTier, with linear-space faction/armor colors & per-soldier 2x2 face index.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public sealed class SoldierCrowdManager : MonoBehaviour
    {
        private const int ArchetypeCount = 4;
        private const int MaxBatchInstances = 512;
        private const int MaxShadowInstances = 1023;
        private const float CellSize = 2.2f;
        private const float InvCellSize = 1f / CellSize;

        private sealed class ArchetypeBatch
        {
            public readonly Matrix4x4[] Matrices = new Matrix4x4[MaxBatchInstances];
            public readonly Vector4[] BatData = new Vector4[MaxBatchInstances];
            public readonly Vector4[] TeamColors = new Vector4[MaxBatchInstances];
            public readonly Vector4[] ArmorColors = new Vector4[MaxBatchInstances];
            public readonly MaterialPropertyBlock Mpb = new();
            public int Count;
        }

        private static readonly int IdBatTex = Shader.PropertyToID("_BatTex");
        private static readonly int IdBatTexParams = Shader.PropertyToID("_BatTexParams");
        private static readonly int IdBatData = Shader.PropertyToID("_BatData");
        private static readonly int IdInstTeamColor = Shader.PropertyToID("_InstTeamColor");
        private static readonly int IdInstArmorColor = Shader.PropertyToID("_InstArmorColor");

        private Mesh[] _batMeshes;
        private Material _batMaterial;
        private Texture2D _batTex;
        private BatMetadata _meta;
        private readonly Dictionary<string, BatClipInfo> _clipMap = new(StringComparer.OrdinalIgnoreCase);
        private bool _batReady;

        private Mesh _quadMesh;
        private Texture2D _shadowTex;
        private Material _shadowMat;
        private readonly Matrix4x4[] _shadowMatrices = new Matrix4x4[MaxShadowInstances];
        private int _shadowCount;

        private readonly ArchetypeBatch[] _batches = new ArchetypeBatch[ArchetypeCount];

        // Zero-GC spatial hash grid
        private readonly Dictionary<int, int> _cellHeads = new(256);
        private int[] _cellNext = new int[512];
        private BattleSoldier[] _gridSoldiers = new BattleSoldier[512];

        private List<BattleSoldier> _soldiersRef;
        private Transform _heroRef;
        private Camera _cam;

        private float _batDist = 19f;
        private float _shadowDist = 16f;

        public int SkinnedCount { get; private set; }
        public int BatCount { get; private set; }
        public int ShadowCount { get; private set; }
        public bool IsBatReady => _batReady;
        public float BatSwitchDistance => _batDist;

        public void Configure(
            Camera cam,
            List<BattleSoldier> soldiers,
            Transform hero,
            Mesh[] batMeshes,
            Material batMaterialAsset,
            TextAsset batBytes,
            TextAsset batMetaJson)
        {
            _cam = cam;
            _soldiersRef = soldiers;
            _heroRef = hero;
            _batMeshes = batMeshes;

            for (int i = 0; i < ArchetypeCount; i++)
            {
                _batches[i] = new ArchetypeBatch();
            }

            BuildBlobShadowResources();
            LoadBatResources(batMaterialAsset, batBytes, batMetaJson);
        }

        public void ApplyQualityTier(MobileQualityTier tier)
        {
            switch (tier)
            {
                case MobileQualityTier.Low:
                    _batDist = 9f;
                    _shadowDist = 8f;
                    break;
                case MobileQualityTier.Medium:
                    _batDist = 14f;
                    _shadowDist = 12f;
                    break;
                case MobileQualityTier.High:
                    _batDist = 19f;
                    _shadowDist = 16f;
                    break;
                default:
                    _batDist = 24f;
                    _shadowDist = 20f;
                    break;
            }
        }

        public void SetBatSwitchDistance(float dist)
        {
            _batDist = Mathf.Max(4f, dist);
        }

        private void LoadBatResources(Material batMatAsset, TextAsset batBytes, TextAsset batMetaJson)
        {
            _batReady = false;
            if (batMatAsset == null || batBytes == null || batMetaJson == null || _batMeshes == null || _batMeshes.Length < ArchetypeCount)
                return;

            _meta = JsonUtility.FromJson<BatMetadata>(batMetaJson.text);
            if (_meta.numBones <= 0 || _meta.numFrames <= 0) return;

            int width = _meta.numBones * 3;
            int height = _meta.numFrames;
            byte[] raw = batBytes.bytes;
            if (raw == null || raw.Length != width * height * 8)
            {
                Debug.LogWarning($"[SoldierCrowdManager] BAT byte length mismatch: got {raw?.Length ?? 0}, expected {width * height * 8}");
                return;
            }

            _batTex = new Texture2D(width, height, TextureFormat.RGBAHalf, false, true)
            {
                name = "Soldier_BAT_Runtime",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };
            _batTex.LoadRawTextureData(raw);
            _batTex.Apply(false, true);

            _batMaterial = new Material(batMatAsset)
            {
                enableInstancing = true
            };
            _batMaterial.SetTexture(IdBatTex, _batTex);
            _batMaterial.SetVector(IdBatTexParams, new Vector4(1f / width, 1f / height, _meta.numBones, height));

            _clipMap.Clear();
            if (_meta.clips != null)
            {
                for (int i = 0; i < _meta.clips.Length; i++)
                {
                    if (!string.IsNullOrEmpty(_meta.clips[i].name))
                    {
                        _clipMap[_meta.clips[i].name] = _meta.clips[i];
                    }
                }
            }

            _batReady = true;
        }

        private void BuildBlobShadowResources()
        {
            _quadMesh = new Mesh
            {
                name = "BlobShadowQuad",
                vertices = new[]
                {
                    new Vector3(-0.5f, -0.5f, 0f),
                    new Vector3(0.5f, -0.5f, 0f),
                    new Vector3(-0.5f, 0.5f, 0f),
                    new Vector3(0.5f, 0.5f, 0f)
                },
                uv = new[] { Vector2.zero, Vector2.right, Vector2.up, Vector2.one },
                triangles = new[] { 0, 2, 1, 2, 3, 1 }
            };
            _quadMesh.RecalculateNormals();

            const int s = 64;
            _shadowTex = new Texture2D(s, s, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            var px = new Color32[s * s];
            for (int y = 0; y < s; y++)
            {
                float dy = (y / (float)(s - 1)) * 2f - 1f;
                for (int x = 0; x < s; x++)
                {
                    float dx = (x / (float)(s - 1)) * 2f - 1f;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = 1f - Mathf.SmoothStep(0.18f, 0.96f, r);
                    a *= a * 0.62f;
                    px[y * s + x] = new Color32(12, 10, 8, (byte)Mathf.Clamp(Mathf.RoundToInt(a * 255f), 0, 255));
                }
            }
            _shadowTex.SetPixels32(px);
            _shadowTex.Apply(false, true);

            Shader sh = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Universal Render Pipeline/Particles/Unlit");
            _shadowMat = new Material(sh) { enableInstancing = true };
            _shadowMat.SetTexture("_BaseMap", _shadowTex);
            _shadowMat.SetColor("_BaseColor", Color.white);
            _shadowMat.SetFloat("_Surface", 1f);
            _shadowMat.SetFloat("_Blend", 0f);
            _shadowMat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            _shadowMat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            _shadowMat.SetFloat("_ZWrite", 0f);
            _shadowMat.renderQueue = 2990;
            _shadowMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        }

        private void OnDestroy()
        {
            DestroySafe(_batTex);
            DestroySafe(_batMaterial);
            DestroySafe(_quadMesh);
            DestroySafe(_shadowTex);
            DestroySafe(_shadowMat);
        }

        private static void DestroySafe(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) Destroy(obj);
            else DestroyImmediate(obj);
        }

        private void Update()
        {
            if (_soldiersRef != null)
            {
                RebuildSpatialHash(_soldiersRef);
            }
        }

        private void LateUpdate()
        {
            PrepareBatches();
            RenderAll(null);
        }

        public void RebuildSpatialHash(List<BattleSoldier> soldiers)
        {
            _cellHeads.Clear();
            int n = soldiers.Count;
            if (n > _cellNext.Length)
            {
                int cap = Mathf.NextPowerOfTwo(n);
                _cellNext = new int[cap];
                _gridSoldiers = new BattleSoldier[cap];
            }

            int idx = 0;
            for (int i = 0; i < n; i++)
            {
                BattleSoldier s = soldiers[i];
                if (s == null || !s.IsAlive) continue;
                Vector3 p = s.transform.position;
                int key = CellKey(Mathf.FloorToInt(p.x * InvCellSize), Mathf.FloorToInt(p.z * InvCellSize));
                _cellHeads.TryGetValue(key, out int prevHeadPlusOne);
                _cellNext[idx] = prevHeadPlusOne - 1;
                _gridSoldiers[idx] = s;
                _cellHeads[key] = idx + 1;
                idx++;
            }
        }

        public Vector3 ComputeSeparation(BattleSoldier self, float minSep)
        {
            Vector3 push = Vector3.zero;
            Vector3 myPos = self.transform.position;
            int cx = Mathf.FloorToInt(myPos.x * InvCellSize);
            int cz = Mathf.FloorToInt(myPos.z * InvCellSize);
            float minSepSq = minSep * minSep;

            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (!_cellHeads.TryGetValue(CellKey(cx + dx, cz + dz), out int headPlusOne)) continue;
                    int cur = headPlusOne - 1;
                    while (cur >= 0)
                    {
                        BattleSoldier other = _gridSoldiers[cur];
                        cur = _cellNext[cur];
                        if (other == null || other == self || !other.IsAlive) continue;
                        Vector3 diff = myPos - other.transform.position;
                        diff.y = 0f;
                        float sqr = diff.sqrMagnitude;
                        if (sqr > 0.0001f && sqr < minSepSq)
                        {
                            float d = Mathf.Sqrt(sqr);
                            push += (diff / d) * (minSep - d);
                        }
                    }
                }
            }
            return push;
        }

        private static int CellKey(int cx, int cz) => (cx * 73856093) ^ (cz * 19349663);

        public void PrepareBatches()
        {
            _shadowCount = 0;
            SkinnedCount = 0;
            BatCount = 0;
            if (_batches[0] == null) return;
            for (int i = 0; i < ArchetypeCount; i++) _batches[i].Count = 0;

            if (_cam == null) _cam = Camera.main;
            Vector3 camPos = _cam != null ? _cam.transform.position : Vector3.zero;
            Quaternion flatRot = Quaternion.Euler(90f, 0f, 0f);

            if (_heroRef != null && _shadowCount < MaxShadowInstances)
            {
                Vector3 hp = _heroRef.position;
                _shadowMatrices[_shadowCount++] = Matrix4x4.TRS(new Vector3(hp.x, hp.y + 0.045f, hp.z), flatRot, new Vector3(1.55f, 1.55f, 1f));
            }

            if (_soldiersRef == null)
            {
                ShadowCount = _shadowCount;
                return;
            }

            for (int i = 0; i < _soldiersRef.Count; i++)
            {
                BattleSoldier s = _soldiersRef[i];
                if (s == null || !s.gameObject.activeSelf) continue;

                Transform st = s.transform;
                Vector3 p = st.position;
                float dist = Vector3.Distance(camPos, p);

                if (s.IsAlive && _shadowCount < MaxShadowInstances)
                {
                    float sz = s.IsBoss ? 1.85f : (s.Role == SoldierRole.Archer ? 1.12f : 1.24f);
                    _shadowMatrices[_shadowCount++] = Matrix4x4.TRS(new Vector3(p.x, p.y + 0.045f, p.z), flatRot, new Vector3(sz, sz, 1f));
                }

                if (s.IsBoss || !_batReady)
                {
                    s.SetUseBat(false);
                    s.SetCastRealtimeShadow(dist <= _shadowDist + 10f);
                    if (s.IsAlive) SkinnedCount++;
                    continue;
                }

                bool wantBat = s.IsUsingBat ? (dist > _batDist - 2.0f) : (dist > _batDist);
                int archIdx = Mathf.Clamp((int)s.BatArchetype, 0, ArchetypeCount - 1);
                ArchetypeBatch batch = _batches[archIdx];
                if (wantBat && (_batMeshes[archIdx] == null || batch.Count >= MaxBatchInstances))
                {
                    wantBat = false;
                }

                s.SetUseBat(wantBat);
                if (!wantBat)
                {
                    s.SetCastRealtimeShadow(dist <= _shadowDist);
                    if (s.IsAlive) SkinnedCount++;
                    continue;
                }

                int slot = batch.Count++;
                batch.Matrices[slot] = Matrix4x4.TRS(p, st.rotation, st.localScale);
                float frame = SampleBatFrame(s.CurrentAnimState, s.AnimStateTime, s.AnimSpeed);
                batch.BatData[slot] = new Vector4(frame, s.FaceIndex, s.TintVariation, s.HitFlash01);
                batch.TeamColors[slot] = (Vector4)s.TeamColor.linear;
                batch.ArmorColors[slot] = (Vector4)s.ArmorColor.linear;
                if (s.IsAlive) BatCount++;
            }

            ShadowCount = _shadowCount;
        }

        public void RenderAll(Camera targetCamera)
        {
            if (_shadowMat != null && _quadMesh != null && _shadowCount > 0)
            {
                Graphics.DrawMeshInstanced(
                    _quadMesh,
                    0,
                    _shadowMat,
                    _shadowMatrices,
                    _shadowCount,
                    null,
                    ShadowCastingMode.Off,
                    false,
                    0,
                    targetCamera);
            }

            if (!_batReady || _batMaterial == null) return;
            for (int i = 0; i < ArchetypeCount; i++)
            {
                ArchetypeBatch batch = _batches[i];
                if (batch == null || batch.Count == 0 || _batMeshes[i] == null) continue;
                batch.Mpb.SetVectorArray(IdBatData, batch.BatData);
                batch.Mpb.SetVectorArray(IdInstTeamColor, batch.TeamColors);
                batch.Mpb.SetVectorArray(IdInstArmorColor, batch.ArmorColors);
                Graphics.DrawMeshInstanced(
                    _batMeshes[i],
                    0,
                    _batMaterial,
                    batch.Matrices,
                    batch.Count,
                    batch.Mpb,
                    ShadowCastingMode.Off,
                    true,
                    0,
                    targetCamera);
            }
        }

        private float SampleBatFrame(string stateName, float elapsed, float speed)
        {
            if (string.IsNullOrEmpty(stateName) || !_clipMap.TryGetValue(stateName, out BatClipInfo info))
            {
                if (!_clipMap.TryGetValue("idle", out info)) return 0f;
            }
            if (info.count <= 1) return info.start;
            float fps = _meta.fps > 1f ? _meta.fps : 24f;
            float f = elapsed * speed * fps;
            if (info.loop)
            {
                f = Mathf.Repeat(f, info.count);
            }
            else
            {
                f = Mathf.Clamp(f, 0f, info.count - 1);
            }
            return info.start + f;
        }
    }
}
