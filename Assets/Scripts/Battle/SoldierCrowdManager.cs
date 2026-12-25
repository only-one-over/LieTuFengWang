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
        private const int ArchetypeCount = 18;
        private const int MaxBatchInstances = 1023;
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
        private Vector3[] _gridPositions = new Vector3[512];
        private int _gridCount;

        private List<BattleSoldier> _soldiersRef;
        private Transform _heroRef;
        private Vector3 _cameraRight;
        private Vector3 _cameraBack;
        public float CombatPressure { get; private set; }
        private Camera _cam;

        private float _batDist = 19f;
        private int _skinBudget = 84;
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
            var arsenal = Resources.Load<Arsenal>("RiverMarch/Arsenal");
            if (batMeshes != null && batMeshes.Length >= 4)
            {
                _batMeshes = new Mesh[ArchetypeCount];
                Array.Copy(batMeshes,_batMeshes,4);
                if (arsenal && arsenal.far != null)
                    Array.Copy(arsenal.far,0,_batMeshes,4,Math.Min(arsenal.far.Length,ArchetypeCount-4));
            }

            for (int i = 0; i < ArchetypeCount; i++)
            {
                _batches[i] = new ArchetypeBatch();
            }

            BuildBlobShadowResources();
            LoadBatResources(batMaterialAsset, batBytes, batMetaJson);
            if (_batMaterial && arsenal)
            {
                _batMaterial.SetTexture("_KitKingdom", arsenal.kingdom);
                _batMaterial.SetTexture("_KitKnights", arsenal.knights);
            }
        }

        public void ApplyQualityTier(MobileQualityTier tier)
        {
            switch (tier)
            {
                case MobileQualityTier.Low:
                    _skinBudget = 32;
                    _batDist = 9f;
                    _shadowDist = 8f;
                    break;
                case MobileQualityTier.Medium:
                    _skinBudget = 56;
                    _batDist = 14f;
                    _shadowDist = 12f;
                    break;
                case MobileQualityTier.High:
                    _skinBudget = 84;
                    _batDist = 19f;
                    _shadowDist = 16f;
                    break;
                default:
                    _skinBudget = 120;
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
                    float a = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.10f, 0.98f, r));
                    a *= a * 0.52f;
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
                _gridPositions = new Vector3[cap];
            }

            int idx = 0;
            Vector3 heroPos = _heroRef != null ? _heroRef.position : Vector3.zero;
            _cameraBack = _cam != null ? _cam.transform.position - heroPos : Vector3.back;
            _cameraBack.y = 0f;
            _cameraBack.Normalize();
            _cameraRight = Vector3.Cross(_cameraBack, Vector3.up);
            float pressure = 0f;
            for (int i = 0; i < n; i++)
            {
                BattleSoldier s = soldiers[i];
                if (s == null || !s.IsAlive) continue;
                Vector3 p = s.transform.position;
                if (!s.IsAlly)
                    pressure += Mathf.Clamp01((49f - (p - heroPos).sqrMagnitude) / 40f);
                int key = CellKey(Mathf.FloorToInt(p.x * InvCellSize), Mathf.FloorToInt(p.z * InvCellSize));
                _cellHeads.TryGetValue(key, out int prevHeadPlusOne);
                _cellNext[idx] = prevHeadPlusOne - 1;
                _gridSoldiers[idx] = s;
                _gridPositions[idx] = p;
                _cellHeads[key] = idx + 1;
                idx++;
            }
            CombatPressure = Mathf.Clamp01(pressure / 5f);
            _gridCount = idx;
        }

        // All units perceive the same start-of-frame positions, independent of their Update order.
        // Uses expanding hollow-ring spatial grid shells up to ~22m with exact early-out,
        // falling back to a linear scan only when no enemy is nearby and `range` spans further.
        public BattleSoldier FindOpponent(Vector3 origin, bool isAlly, float range)
        {
            if (_gridCount == 0 || range <= 0f) return null;

            BattleSoldier best = null;
            float nearest = range * range;
            int maxRing = Mathf.CeilToInt(range * InvCellSize);
            int capRing = Mathf.Min(maxRing, 10);
            int cx = Mathf.FloorToInt(origin.x * InvCellSize);
            int cz = Mathf.FloorToInt(origin.z * InvCellSize);

            for (int r = 0; r <= capRing; r++)
            {
                if (best != null && (r - 1) * CellSize * ((r - 1) * CellSize) >= nearest)
                    return best;

                if (r == 0)
                {
                    ScanCellForOpponent(cx, cz, origin, isAlly, ref best, ref nearest);
                    continue;
                }

                for (int dx = -r; dx <= r; dx++)
                {
                    ScanCellForOpponent(cx + dx, cz - r, origin, isAlly, ref best, ref nearest);
                    ScanCellForOpponent(cx + dx, cz + r, origin, isAlly, ref best, ref nearest);
                }
                for (int dz = -r + 1; dz <= r - 1; dz++)
                {
                    ScanCellForOpponent(cx - r, cz + dz, origin, isAlly, ref best, ref nearest);
                    ScanCellForOpponent(cx + r, cz + dz, origin, isAlly, ref best, ref nearest);
                }
            }

            if (best != null || maxRing <= capRing) return best;

            // Long-range fallback when no opponent sits within ~22m (e.g. initial cross-field charge)
            for (int i = 0; i < _gridCount; i++)
            {
                BattleSoldier unit = _gridSoldiers[i];
                if (unit.IsAlly == isAlly || !unit.IsAlive) continue;
                Vector3 d = _gridPositions[i] - origin;
                float distance = d.x * d.x + d.z * d.z;
                if (distance >= nearest) continue;
                nearest = distance;
                best = unit;
            }
            return best;
        }

        private void ScanCellForOpponent(int cx, int cz, Vector3 origin, bool isAlly, ref BattleSoldier best, ref float nearest)
        {
            if (!_cellHeads.TryGetValue(CellKey(cx, cz), out int headPlusOne)) return;
            int cur = headPlusOne - 1;
            while (cur >= 0)
            {
                BattleSoldier unit = _gridSoldiers[cur];
                Vector3 p = _gridPositions[cur];
                cur = _cellNext[cur];
                if (unit == null || unit.IsAlly == isAlly || !unit.IsAlive) continue;
                float dx = p.x - origin.x;
                float dz = p.z - origin.z;
                float distance = dx * dx + dz * dz;
                if (distance >= nearest) continue;
                nearest = distance;
                best = unit;
            }
        }

        public Vector3 ComputeSeparation(BattleSoldier self, float minSep)
        {
            Vector3 push = Vector3.zero;
            Vector3 myPos = self.transform.position;
            int cx = Mathf.FloorToInt(myPos.x * InvCellSize);
            int cz = Mathf.FloorToInt(myPos.z * InvCellSize);
            float minSepSq = minSep * minSep;
            if (_heroRef != null)
            {
                Vector3 away = myPos - _heroRef.position;
                away.y = 0f;
                // Soft repulsion ring (1.42m for enemies, 1.72m for allies) prevents crowd pile-up burying the hero
                float radius = self.IsAlly ? 1.72f : 1.42f;
                if (away.sqrMagnitude < radius * radius)
                {
                    float d = away.magnitude;
                    Vector3 dir = d > 0.0001f ? (away / d) : self.transform.right;
                    push += dir * ((radius - d) * (self.IsAlly ? 1.35f : 1.95f));
                }
                // Let passing allies split around the short sightline behind the controlled general.
                if (self.IsAlly && away.sqrMagnitude < 16f)
                {
                    float depth = Vector3.Dot(away, _cameraBack);
                    float lateral = Vector3.Dot(away, _cameraRight);
                    if (depth > 0f && Mathf.Abs(lateral) < 1.15f)
                    {
                        float strength = Mathf.Clamp01((4f - depth) * 0.65f);
                        push += _cameraRight * (Mathf.Sign(lateral) * 1.15f - lateral) * strength;
                    }
                }
            }

            for (int dz = -1; dz <= 1; dz++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (!_cellHeads.TryGetValue(CellKey(cx + dx, cz + dz), out int headPlusOne)) continue;
                    int cur = headPlusOne - 1;
                    while (cur >= 0)
                    {
                        Vector3 diff = myPos - _gridPositions[cur];
                        BattleSoldier other = _gridSoldiers[cur];
                        cur = _cellNext[cur];
                        if (other == null || other == self || !other.IsAlive) continue;
                        diff.y = 0f;
                        float sqr = diff.sqrMagnitude;
                        if (sqr < 0.0001f)
                        {
                            push += self.transform.right * minSep;
                        }
                        else if (sqr < minSepSq)
                        {
                            float d = Mathf.Sqrt(sqr);
                            push += (diff / d) * (minSep - d);
                        }
                    }
                }
            }
            return push;
        }

        /// <summary>
        /// Zero-GC spatial hash query returning living opposing soldiers within `radius` on the XZ plane.
        /// For cavalry charge (`radius <= 2.2f`), checks only the 3x3 neighborhood instead of scanning the full army.
        /// </summary>
        public void CollectNearbyEnemies(Vector3 origin, bool selfIsAlly, float radius, List<BattleSoldier> results)
        {
            results.Clear();
            if (_gridCount == 0) return;
            int cellRad = Mathf.Max(1, Mathf.CeilToInt(radius * InvCellSize));
            int cx = Mathf.FloorToInt(origin.x * InvCellSize);
            int cz = Mathf.FloorToInt(origin.z * InvCellSize);
            float radSq = radius * radius;
            for (int dz = -cellRad; dz <= cellRad; dz++)
            {
                for (int dx = -cellRad; dx <= cellRad; dx++)
                {
                    if (!_cellHeads.TryGetValue(CellKey(cx + dx, cz + dz), out int headPlusOne)) continue;
                    int cur = headPlusOne - 1;
                    while (cur >= 0)
                    {
                        BattleSoldier other = _gridSoldiers[cur];
                        Vector3 p = _gridPositions[cur];
                        cur = _cellNext[cur];
                        if (other == null || !other.IsAlive || other.IsAlly == selfIsAlly) continue;
                        float ox = p.x - origin.x;
                        float oz = p.z - origin.z;
                        if (ox * ox + oz * oz <= radSq) results.Add(other);
                    }
                }
            }
        }

        /// <summary>
        /// Zero-GC spatial-grid predictive timeToCollision lateral wedge steering against friendly mounted riders ahead.
        /// Centers the 5x5 cell window 3m ahead of the rider to cover up to ~7.5m forward without scanning the whole army.
        /// </summary>
        public Vector2 ComputeFriendlyCavalryWedgeSteer(BattleSoldier self, Vector3 myPos, Vector3 myVel, Vector3 fwd, int seed)
        {
            if (_gridCount == 0) return Vector2.zero;
            Vector3 probe = myPos + fwd * 3.0f;
            int cx = Mathf.FloorToInt(probe.x * InvCellSize);
            int cz = Mathf.FloorToInt(probe.z * InvCellSize);
            Vector3 right = new(fwd.z, 0f, -fwd.x);
            const float combinedRadiusSq = 2.05f * 2.05f;
            const float maxDistSq = 7.5f * 7.5f;
            const float maxTtc = 1.15f;
            float shortestT = maxTtc;
            float bestLat = 0f;
            bool selfIsAlly = self.IsAlly;

            for (int dz = -2; dz <= 2; dz++)
            {
                for (int dx = -2; dx <= 2; dx++)
                {
                    if (!_cellHeads.TryGetValue(CellKey(cx + dx, cz + dz), out int headPlusOne)) continue;
                    int cur = headPlusOne - 1;
                    while (cur >= 0)
                    {
                        BattleSoldier s = _gridSoldiers[cur];
                        Vector3 p = _gridPositions[cur];
                        cur = _cellNext[cur];
                        if (s == null || s == self || !s.IsAlive || s.IsAlly != selfIsAlly || !s.IsMounted) continue;

                        float rx = p.x - myPos.x;
                        float rz = p.z - myPos.z;
                        float distSq = rx * rx + rz * rz;
                        if (distSq < 0.01f || distSq > maxDistSq) continue;
                        if (rx * fwd.x + rz * fwd.z <= 0.15f) continue;

                        Vector3 sv = s.Velocity;
                        float rvx = sv.x - myVel.x;
                        float rvz = sv.z - myVel.z;
                        float relSpdSq = rvx * rvx + rvz * rvz;
                        if (relSpdSq < 0.1f) continue;

                        float ttc = -(rx * rvx + rz * rvz) / relSpdSq;
                        if (ttc <= 0f || ttc >= shortestT) continue;
                        float sx = rx + rvx * ttc;
                        float sz = rz + rvz * ttc;
                        if (sx * sx + sz * sz >= combinedRadiusSq) continue;

                        shortestT = ttc;
                        float lat = sx * right.x + sz * right.z;
                        if (Mathf.Abs(lat) < 0.05f) lat = (seed % 2 == 0) ? 1f : -1f;
                        bestLat = -Mathf.Sign(lat) * Mathf.Clamp01(1f - ttc / maxTtc) * 3.2f;
                    }
                }
            }

            if (Mathf.Abs(bestLat) < 0.01f) return Vector2.zero;
            return new Vector2(right.x * bestLat, right.z * bestLat);
        }

        private static int CellKey(int cx, int cz) => (cx << 16) | (cz & 0xffff);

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

            int totalSoldiers = _soldiersRef.Count;
            float effBatDist = totalSoldiers > 480 ? Mathf.Min(_batDist, 10f)
                             : (totalSoldiers > 240 ? Mathf.Min(_batDist, 13.5f) : _batDist);
            int maxSkinnedCap = Mathf.Min(_skinBudget, totalSoldiers > 350 ? 44 : 120);

            for (int i = 0; i < totalSoldiers; i++)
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
                    if (s.IsMounted) s.AlignMountedVisual();
                    s.SetCastRealtimeShadow(dist <= _shadowDist + 10f);
                    if (s.IsAlive) SkinnedCount++;
                    continue;
                }

                bool mounted = s.IsMounted;
                float switchDistance = mounted ? effBatDist * 1.35f : effBatDist;
                // Reserve a quarter of the slots for close combat regardless of spawn order.
                int budget = dist <= effBatDist * .65f ? maxSkinnedCap : maxSkinnedCap * 3 / 4;
                bool wantBat = SkinnedCount >= budget || dist > switchDistance - (s.IsUsingBat ? 2f : 0f);
                int archIdx = Mathf.Clamp((int)s.BatArchetype, 0, ArchetypeCount - 1);
                int kit = 4 + Arsenal.Variant(s.SourceTroopKind);
                if (kit < ArchetypeCount && _batMeshes[kit]) archIdx = kit;
                ArchetypeBatch batch = _batches[archIdx];
                if (wantBat && (_batMeshes[archIdx] == null || batch.Count >= MaxBatchInstances))
                {
                    wantBat = false;
                }

                s.SetUseBat(wantBat);
                if (!wantBat)
                {
                    if (mounted) s.AlignMountedVisual();
                    s.SetCastRealtimeShadow(dist <= _shadowDist);
                    if (s.IsAlive) SkinnedCount++;
                    continue;
                }

                int slot = batch.Count++;
                batch.Matrices[slot] = Matrix4x4.TRS(mounted ? p + Vector3.up * (.96f * st.localScale.y) : p, st.rotation, st.localScale);
                float frame = SampleBatFrame(s.CurrentAnimState, s.AnimStateTime, s.AnimSpeed);
                batch.BatData[slot] = new Vector4(frame, s.FaceIndex, s.TintVariation, s.HitFlash01);
                var tint = s.TeamColor.linear;
                tint.a = s.IsAlly ? 1f : 0f;
                batch.TeamColors[slot] = tint;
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
