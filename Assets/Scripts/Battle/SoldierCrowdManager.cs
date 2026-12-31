using System;
using System.Collections.Generic;
using System.Diagnostics;
using Nebukam.ORCA;
using RiverMarch.Combat;
using RiverMarch.Mobile;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;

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
    /// 1. N:ORCA (Nebukam.ORCA v2.0.1, Burst/Jobs, AxisPair.XZ) multithreaded collision avoidance
    ///    with strict layer isolation (Ground vs WallTop vs RammerHull vs RammerCrew vs FriendlyCavalry)
    /// 2. Event-driven GPU macro flow field (BattleFlowField / NativeFlowField, 2m grid, AsyncGPUReadback)
    /// 3. O(N) zero-GC spatial hash grid for fast combat targeting & cavalry charge queries
    /// 4. Single-draw-call GPU-instanced Blob Shadows & distance-based GPU BAT crowd rendering
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public sealed class SoldierCrowdManager : MonoBehaviour
    {
        public const ORCALayer LayerGroundAlly = ORCALayer.L0;
        public const ORCALayer LayerGroundEnemy = ORCALayer.L1;
        public const ORCALayer LayerWallTop = ORCALayer.L2;
        public const ORCALayer LayerRammerHull = ORCALayer.L3;
        public const ORCALayer LayerRammerCrew = ORCALayer.L4;
        public const ORCALayer LayerFriendlyCavalry = ORCALayer.L5;
        public const ORCALayer LayerHero = ORCALayer.L6;
        public const ORCALayer LayerArcherAlly = ORCALayer.L7;
        private const ORCALayer MaskAllGround = LayerGroundAlly | LayerGroundEnemy | LayerFriendlyCavalry | LayerArcherAlly;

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
        // Compact contiguous cache of living non-ally (defender) units + positions built in the same RebuildSpatialHash pass
        private BattleSoldier[] _aliveEnemies = new BattleSoldier[128];
        private Vector3[] _aliveEnemyPositions = new Vector3[128];
        private int _aliveEnemyCount;
        public int AliveEnemyCount => _aliveEnemyCount;
        public BattleSoldier GetAliveEnemy(int index) => _aliveEnemies[index];
        public Vector3 GetAliveEnemyPosition(int index) => _aliveEnemyPositions[index];
        // Compact deployment groups remain spatially coherent through the first charge.
        private const int GroupSize = 16;
        private Vector4[] _groupBounds = new Vector4[64];

        private List<BattleSoldier> _soldiersRef;
        private Transform _heroRef;
        private HeroCombatController _heroCombat;
        private Vector3 _cameraRight;
        private Vector3 _cameraBack;
        public float CombatPressure { get; private set; }
        private Camera _cam;

        private float _batDist = 28f;
        private int _skinBudget = 96;
        private float _shadowDist = 18f;
        private bool _usingModularBat;

        // Zero-GC N:ORCA (AxisPair.XZ) + GPU FlowField navigation pipeline
        private ORCASimulation _orca;
        private BattleFlowField _flowField;
        private bool _obstaclesDirty = true;
        private int _lastWallCount = -1;
        private int _lastBuildingCount = -1;
        private int _lastObstacleCount = -1;
        private bool _orcaReady;
        private int _orcaStepCount;
        private AgentId _heroAgent;
        private bool _heroAgentValid;
        private Vector3 _lastHeroPos;
        private readonly Dictionary<int, AgentId> _rammerAgents = new(4);
        private readonly List<ObstacleId> _staticObstacleIds = new(128);
        private readonly float3[] _quadScratch = new float3[4];
        private readonly float3[] _octScratch = new float3[8];
        private readonly Dictionary<int, AgentId> _soldierAgents = new(1024);
        private readonly List<int> _staleAgentKeys = new(64);
        private NativeArray<float3> _orcaPositions;
        private NativeArray<float3> _orcaVelocities;
        private NativeArray<float3> _orcaPrefVelocities;
        private NativeArray<AgentSettings> _orcaSettings;
        private bool _orcaViewsValid;
        private readonly Stopwatch _navTimer = new();
        private Vector3 _flowTargetPos;
        private float _flowTargetHalfX;
        private float _flowTargetHalfZ;
        private bool _hasFlowTarget;

        public bool IsOrcaReady => _orcaReady;
        internal bool HasSpatialGrid => _gridCount > 0 && isActiveAndEnabled;
        public AxisPair OrcaPlane => _orca != null ? _orca.plane : AxisPair.XY;
        public BattleFlowField FlowField => _flowField;
        public int ActiveOrcaAgentCount => _orca != null ? _orca.agentCount : 0;
        public int ActiveOrcaObstacleCount => _orca != null ? _orca.obstacleCount : 0;
        public float LastSpatialHashMs { get; private set; }
        public float LastOrcaMs { get; private set; }
        public float LastFlowFieldMs { get; private set; }
        public float LastTotalNavAvoidMs => LastSpatialHashMs + LastOrcaMs + LastFlowFieldMs;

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
            _heroCombat = hero ? hero.GetComponent<HeroCombatController>() : null;
            _usingModularBat = false;

            for (int i = 0; i < ArchetypeCount; i++)
            {
                _batches[i] = new ArchetypeBatch();
            }

            BuildBlobShadowResources();

            // Prefer the 1:1 ModularHero BAT bundle so distant soldiers match close-up ModularHero models seamlessly.
            ModularHeroBatCatalog modBat = ModularHeroBatCatalog.Load();
            if (modBat != null && modBat.IsValid)
            {
                _batMeshes = new Mesh[ArchetypeCount];
                int copyCount = Math.Min(modBat.stockMeshes.Length, ArchetypeCount);
                Array.Copy(modBat.stockMeshes, 0, _batMeshes, 0, copyCount);
                LoadBatResources(modBat.batMaterial, modBat.batBytes, modBat.batMetaJson);
                if (_batReady && _batMaterial != null)
                {
                    if (modBat.allyPalette != null) _batMaterial.SetTexture("_AllyOutfit", modBat.allyPalette);
                    if (modBat.enemyPalette != null) _batMaterial.SetTexture("_EnemyOutfit", modBat.enemyPalette);
                    if (modBat.kitKingdom != null) _batMaterial.SetTexture("_KitKingdom", modBat.kitKingdom);
                    if (modBat.kitKnights != null) _batMaterial.SetTexture("_KitKnights", modBat.kitKnights);
                    _usingModularBat = true;
                }
            }

            if (!_usingModularBat)
            {
                var arsenal = ResourceCache.Load<Arsenal>("RiverMarch/Arsenal");
                if (batMeshes != null && batMeshes.Length >= 4)
                {
                    _batMeshes = new Mesh[ArchetypeCount];
                    Array.Copy(batMeshes, _batMeshes, 4);
                    if (arsenal && arsenal.far != null)
                        Array.Copy(arsenal.far, 0, _batMeshes, 4, Math.Min(arsenal.far.Length, ArchetypeCount - 4));
                }
                LoadBatResources(batMaterialAsset, batBytes, batMetaJson);
                if (_batMaterial && arsenal)
                {
                    _batMaterial.SetTexture("_KitKingdom", arsenal.kingdom);
                    _batMaterial.SetTexture("_KitKnights", arsenal.knights);
                }
            }
            EnsureOrcaAndFlowField();
        }

        public void EnsureOrcaAndFlowField()
        {
            if (_orca == null || _orca.isDisposed)
            {
                _orca = new ORCASimulation(AxisPair.XZ, 1024);
                _orcaReady = true;
                _orcaStepCount = 0;
                _obstaclesDirty = true;
                _orcaViewsValid = false;
                _soldierAgents.Clear();
                _rammerAgents.Clear();
                _staticObstacleIds.Clear();
                _heroAgentValid = false;
            }
            if (_flowField == null)
            {
                _flowField = new BattleFlowField();
                _flowField.MarkDirty();
            }
        }

        public void MarkNavObstaclesDirty()
        {
            _obstaclesDirty = true;
            _flowField?.MarkDirty();
        }

        public void SetFlowFieldTarget(Vector3 worldPos, float boxHalfX = 0f, float boxHalfZ = 0f)
        {
            bool changed = !_hasFlowTarget
                || (worldPos - _flowTargetPos).sqrMagnitude > 4f
                || Mathf.Abs(boxHalfX - _flowTargetHalfX) > 0.5f
                || Mathf.Abs(boxHalfZ - _flowTargetHalfZ) > 0.5f;
            _hasFlowTarget = true;
            _flowTargetPos = worldPos;
            _flowTargetHalfX = boxHalfX;
            _flowTargetHalfZ = boxHalfZ;
            if (changed) _flowField?.MarkDirty();
        }

        public void ClearFlowFieldTarget()
        {
            _hasFlowTarget = false;
        }

        public bool TrySampleFlowDirection(Vector3 worldPos, out Vector3 dirXZ)
        {
            if (_flowField != null && _flowField.HasValidField)
                return _flowField.TrySampleDirection(worldPos, out dirXZ);
            dirXZ = Vector3.zero;
            return false;
        }

        /// <summary>
        /// Registers or updates a siege rammer hull as a navigationEnabled=false oversized Agent
        /// so surrounding allied infantry smoothly part around it (never Dynamic Obstacle!).
        /// </summary>
        public void UpsertRammerAgent(int ownerUid, Vector3 worldPos, Vector3 velocityXZ, float radius, bool active)
        {
            if (!_orcaReady || _orca == null || _orca.isDisposed) return;
            EnsureOrcaCanWrite();
            if (!active)
            {
                if (_rammerAgents.TryGetValue(ownerUid, out AgentId oldId))
                {
                    if (_orca.Exists(oldId)) _orca.RemoveAgent(oldId);
                    _rammerAgents.Remove(ownerUid);
                    RefreshOrcaViews();
                }
                return;
            }
            if (!_rammerAgents.TryGetValue(ownerUid, out AgentId aid) || !_orca.Exists(aid))
            {
                var st = new AgentSettings
                {
                    radius = radius,
                    radiusObst = radius,
                    height = 2.8f,
                    maxSpeed = 6.0f,
                    maxNeighbors = 0,
                    neighborDist = 0f,
                    timeHorizon = 0.8f,
                    timeHorizonObst = 0.8f,
                    layerOccupation = LayerRammerHull,
                    layerIgnore = LayerWallTop | LayerRammerCrew,
                    navigationEnabled = false,
                    collisionEnabled = true
                };
                aid = _orca.AddAgent(new float3(worldPos.x, 0f, worldPos.z), st);
                _rammerAgents[ownerUid] = aid;
                RefreshOrcaViews();
            }
            int idx = aid.index;
            _orcaPositions[idx] = new float3(worldPos.x, 0f, worldPos.z);
            _orcaVelocities[idx] = new float3(velocityXZ.x, 0f, velocityXZ.z);
        }

        public void RegisterSoldierOrcaAgent(BattleSoldier s)
        {
            if (s == null || !_orcaReady || _orca == null || _orca.isDisposed) return;
            int key = s.GetEntityId().GetHashCode();
            if (_soldierAgents.TryGetValue(key, out AgentId existing) && _orca.Exists(existing)) return;
            EnsureOrcaCanWrite();
            Vector3 p = s.transform.position;
            AgentSettings st = BuildAgentSettings(s, inChoke: false, openFieldCharge: false);
            AgentId id = _orca.AddAgent(new float3(p.x, p.y, p.z), st);
            _soldierAgents[key] = id;
            RefreshOrcaViews();
        }

        public void UnregisterSoldierOrcaAgent(BattleSoldier s)
        {
            if (s == null || !_orcaReady || _orca == null || _orca.isDisposed) return;
            int key = s.GetEntityId().GetHashCode();
            if (!_soldierAgents.TryGetValue(key, out AgentId id)) return;
            EnsureOrcaCanWrite();
            if (_orca.Exists(id)) _orca.RemoveAgent(id);
            _soldierAgents.Remove(key);
            RefreshOrcaViews();
        }

        public void SetAgentPrefVelocity(BattleSoldier s, Vector3 prefVelXZ, float maxSpeed, bool inChoke, bool openFieldCharge)
        {
            if (s == null || !_orcaReady || !_orcaViewsValid || _orca == null || _orca.isDisposed) return;
            int key = s.GetEntityId().GetHashCode();
            if (!_soldierAgents.TryGetValue(key, out AgentId id) || (uint)id.index >= (uint)_orcaPrefVelocities.Length) return;
            int idx = id.index;
            Vector3 p = s.transform.position;
            _orcaPositions[idx] = new float3(p.x, s.IsOnWall ? p.y : 0f, p.z);
            _orcaPrefVelocities[idx] = new float3(prefVelXZ.x, 0f, prefVelXZ.z);
            AgentSettings st = _orcaSettings[idx];
            float targetR = inChoke ? 0.42f : (s.IsBoss ? 0.72f : (s.IsMounted ? 0.70f : 0.56f));
            st.radius = targetR;
            st.radiusObst = inChoke ? 0.40f : Mathf.Min(targetR, 0.54f);
            st.maxSpeed = Mathf.Max(maxSpeed, 0.5f);
            ApplySoldierLayers(s, openFieldCharge, ref st);
            _orcaSettings[idx] = st;
        }

        public bool TryGetSolvedVelocity(BattleSoldier s, out Vector3 velXZ)
        {
            velXZ = Vector3.zero;
            if (s == null || !_orcaReady || !_orcaViewsValid || _orcaStepCount == 0 || _orca == null || _orca.isDisposed)
                return false;
            int key = s.GetEntityId().GetHashCode();
            if (!_soldierAgents.TryGetValue(key, out AgentId id) || (uint)id.index >= (uint)_orcaVelocities.Length)
                return false;
            float3 v = _orcaVelocities[id.index];
            velXZ = new Vector3(v.x, 0f, v.z);
            return true;
        }

        public void SyncAgentPosition(BattleSoldier s, Vector3 pos)
        {
            if (s == null || !_orcaReady || !_orcaViewsValid || _orca == null || _orca.isDisposed) return;
            int key = s.GetEntityId().GetHashCode();
            if (!_soldierAgents.TryGetValue(key, out AgentId id) || (uint)id.index >= (uint)_orcaPositions.Length) return;
            _orcaPositions[id.index] = new float3(pos.x, s.IsOnWall ? pos.y : 0f, pos.z);
        }

        /// <summary>
        /// Runs one synchronous ORCA step immediately (used by EditMode/PlayMode unit tests & benchmarks).
        /// </summary>
        public void StepOrcaSync(float dt)
        {
            if (!_orcaReady || _orca == null || _orca.isDisposed) return;
            EnsureOrcaCanWrite();
            RebuildStaticObstaclesIfDirty();
            _orca.Run(Mathf.Max(0.001f, dt));
            _orcaStepCount++;
            RefreshOrcaViews();
        }

        private void EnsureOrcaCanWrite()
        {
            if (_orca != null && _orca.isRunning)
                _orca.Complete();
        }

        private void RefreshOrcaViews()
        {
            if (_orca == null || _orca.isDisposed) { _orcaViewsValid = false; return; }
            _orcaPositions = _orca.positions;
            _orcaVelocities = _orca.velocities;
            _orcaPrefVelocities = _orca.prefVelocities;
            _orcaSettings = _orca.settings;
            _orcaViewsValid = _orcaPositions.IsCreated && _orcaVelocities.IsCreated;
        }

        private static AgentSettings BuildAgentSettings(BattleSoldier s, bool inChoke, bool openFieldCharge)
        {
            float baseR = inChoke ? 0.42f : (s.IsBoss ? 0.72f : (s.IsMounted ? 0.70f : 0.56f));
            var st = new AgentSettings
            {
                radius = baseR,
                radiusObst = inChoke ? 0.40f : Mathf.Min(baseR, 0.54f),
                height = s.IsMounted ? 2.4f : 1.8f,
                maxSpeed = s.IsMounted ? 11.5f : (s.IsBoss ? 5.8f : 5.2f),
                maxNeighbors = 10,
                neighborDist = 4.2f,
                timeHorizon = 1.05f,
                timeHorizonObst = 0.65f,
                navigationEnabled = true,
                collisionEnabled = true
            };
            ApplySoldierLayers(s, openFieldCharge, ref st);
            return st;
        }

        private static void ApplySoldierLayers(BattleSoldier s, bool openFieldCharge, ref AgentSettings st)
        {
            if (s.IsOnWall)
            {
                st.layerOccupation = LayerWallTop;
                st.layerIgnore = LayerGroundAlly | LayerGroundEnemy | LayerRammerHull | LayerRammerCrew | LayerFriendlyCavalry | LayerHero;
                return;
            }
            if (s.AssignedSiegeRole == SiegeRole.RammerInnerOperator)
            {
                st.layerOccupation = LayerRammerCrew;
                st.layerIgnore = LayerGroundAlly | LayerWallTop | LayerRammerHull | LayerHero | LayerFriendlyCavalry;
                return;
            }
            if (s.IsMounted && openFieldCharge)
            {
                st.layerOccupation = LayerFriendlyCavalry;
                // Dynasty-Warriors style pass-through cavalry charge: ignore enemy infantry layer!
                st.layerIgnore = (s.IsAlly ? LayerGroundEnemy : LayerGroundAlly) | LayerWallTop;
                return;
            }
            if (s.IsAlly && s.Role == SoldierRole.Archer && s.AssignedSiegeRole == SiegeRole.ArcherSupport)
            {
                // Allied archer screen: stays spaced among archers & blocks enemies,
                // while letting advancing friendly infantry slip smoothly through!
                st.layerOccupation = LayerArcherAlly;
                st.layerIgnore = LayerWallTop | LayerGroundAlly | LayerRammerCrew | LayerFriendlyCavalry;
                return;
            }
            st.layerOccupation = s.IsAlly ? LayerGroundAlly : LayerGroundEnemy;
            st.layerIgnore = s.IsAlly ? (LayerWallTop | LayerArcherAlly) : LayerWallTop;
        }

        private void RebuildStaticObstaclesIfDirty()
        {
            if (_orca == null || _orca.isDisposed) return;
            int wCount = BattleTerrainHeight.WallBoxes.Count;
            int bCount = BattleTerrainHeight.BuildingBoxes.Count;
            int oCount = BattleTerrainHeight.Obstacles.Count;
            if (!_obstaclesDirty && wCount == _lastWallCount && bCount == _lastBuildingCount && oCount == _lastObstacleCount)
                return;

            _obstaclesDirty = false;
            _lastWallCount = wCount;
            _lastBuildingCount = bCount;
            _lastObstacleCount = oCount;
            _flowField?.MarkDirty();

            EnsureOrcaCanWrite();
            for (int i = 0; i < _staticObstacleIds.Count; i++)
            {
                if (_orca.Exists(_staticObstacleIds[i]))
                    _orca.RemoveObstacle(_staticObstacleIds[i]);
            }
            _staticObstacleIds.Clear();

            // Ground obstacles sit on Y in [-0.5, 3.0] — completely below WallTop (4.5~6.0m)!
            ObstacleSettings solidGround = new()
            {
                layerOccupation = MaskAllGround | LayerRammerCrew,
                collisionEnabled = true,
                thickness = 0f,
                baseline = -0.5f,
                height = 3.5f,
                edge = false
            };
            ObstacleSettings closedGateAttackerOnly = new()
            {
                layerOccupation = LayerGroundAlly | LayerFriendlyCavalry | LayerRammerCrew | LayerArcherAlly,
                collisionEnabled = true,
                thickness = 0f,
                baseline = -0.5f,
                height = 3.5f,
                edge = false
            };

            // 1. WallBoxes (2D OBB, exact CCW winding on XZ plane: (-x,-z) -> (+x,-z) -> (+x,+z) -> (-x,+z))
            var walls = BattleTerrainHeight.WallBoxes;
            for (int i = 0; i < walls.Count; i++)
            {
                WallBox wb = walls[i];
                FillObbCcwXZ(in wb, _quadScratch);
                _staticObstacleIds.Add(_orca.AddObstacle(_quadScratch, wb.BlocksOnlyAttacker ? closedGateAttackerOnly : solidGround, isDynamic: false));
            }

            // 2. BuildingBoxes (2D AABB from Renderer.bounds + 0.30m)
            var buildings = BattleTerrainHeight.BuildingBoxes;
            for (int i = 0; i < buildings.Count; i++)
            {
                WallBox bb = buildings[i];
                FillObbCcwXZ(in bb, _quadScratch);
                _staticObstacleIds.Add(_orca.AddObstacle(_quadScratch, solidGround, isDynamic: false));
            }

            // 3. Large circular Obstacles (barricades, towers, tents) as 8-vertex CCW octagons
            var obs = BattleTerrainHeight.Obstacles;
            for (int i = 0; i < obs.Count; i++)
            {
                FieldObstacle o = obs[i];
                if (o.Radius < 0.65f) continue;
                FillOctagonCcwXZ(o.X, o.Z, o.Radius, _octScratch);
                _staticObstacleIds.Add(_orca.AddObstacle(_octScratch, solidGround, isDynamic: false));
            }
        }

        public static void FillObbCcwXZ(in WallBox wb, float3[] dst)
        {
            // Counter-clockwise seen from above (+Y): (-hx,-hz), (+hx,-hz), (+hx,+hz), (-hx,+hz)
            float hx = wb.HalfX;
            float hz = wb.HalfZ;
            dst[0] = LocalToWorldObb(in wb, -hx, -hz);
            dst[1] = LocalToWorldObb(in wb,  hx, -hz);
            dst[2] = LocalToWorldObb(in wb,  hx,  hz);
            dst[3] = LocalToWorldObb(in wb, -hx,  hz);
        }

        private static float3 LocalToWorldObb(in WallBox wb, float lx, float lz)
        {
            float wx = wb.Cx + lx * wb.CosY + lz * wb.SinY;
            float wz = wb.Cz - lx * wb.SinY + lz * wb.CosY;
            return new float3(wx, 0f, wz);
        }

        private static void FillOctagonCcwXZ(float cx, float cz, float radius, float3[] dst)
        {
            const float step = Mathf.PI * 2f / 8f;
            for (int i = 0; i < 8; i++)
            {
                float a = i * step;
                dst[i] = new float3(cx + Mathf.Cos(a) * radius, 0f, cz + Mathf.Sin(a) * radius);
            }
        }

        public void ApplyQualityTier(MobileQualityTier tier)
        {
            switch (tier)
            {
                case MobileQualityTier.Low:
                    _skinBudget = 40;
                    _batDist = 16f;
                    _shadowDist = 10f;
                    break;
                case MobileQualityTier.Medium:
                    _skinBudget = 64;
                    _batDist = 22f;
                    _shadowDist = 14f;
                    break;
                case MobileQualityTier.High:
                    _skinBudget = 96;
                    _batDist = 28f;
                    _shadowDist = 18f;
                    break;
                default:
                    _skinBudget = 128;
                    _batDist = 34f;
                    _shadowDist = 22f;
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
            _orca?.Dispose();
            _orca = null;
            _orcaReady = false;
            _orcaViewsValid = false;
            _flowField?.Dispose();
            _flowField = null;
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
            float dt = Time.deltaTime;
            _navTimer.Restart();
            if (_orcaReady && _orca != null && !_orca.isDisposed)
            {
                // Complete previous frame's background Burst job (zero wasted wait while rendering happened!)
                if (_orca.isRunning)
                {
                    _orca.Complete();
                    _orcaStepCount++;
                }
                RebuildStaticObstaclesIfDirty();
                SyncAllOrcaAgents(dt);
                RefreshOrcaViews();
            }
            _navTimer.Stop();
            LastOrcaMs = (float)_navTimer.Elapsed.TotalMilliseconds;

            _navTimer.Restart();
            if (_flowField != null && _hasFlowTarget)
            {
                _flowField.BakeIfDirty(_flowTargetPos, _flowTargetHalfX, _flowTargetHalfZ, isAttacker: true);
            }
            _navTimer.Stop();
            LastFlowFieldMs = (float)_navTimer.Elapsed.TotalMilliseconds;

            _navTimer.Restart();
            if (_soldiersRef != null)
            {
                RebuildSpatialHash(_soldiersRef);
            }
            _navTimer.Stop();
            LastSpatialHashMs = (float)_navTimer.Elapsed.TotalMilliseconds;
        }

        private void SyncAllOrcaAgents(float dt)
        {
            if (_heroRef != null)
            {
                Vector3 hp = _heroRef.position;
                Vector3 hv = dt > 0.0001f ? (hp - _lastHeroPos) / dt : Vector3.zero;
                _lastHeroPos = hp;
                if (!_heroAgentValid || !_orca.Exists(_heroAgent))
                {
                    var hst = new AgentSettings
                    {
                        radius = 0.75f,
                        radiusObst = 0.65f,
                        height = 1.9f,
                        maxSpeed = 12f,
                        maxNeighbors = 0,
                        neighborDist = 0f,
                        timeHorizon = 0.6f,
                        timeHorizonObst = 0.6f,
                        layerOccupation = LayerHero,
                        layerIgnore = LayerWallTop | LayerRammerCrew,
                        navigationEnabled = false,
                        collisionEnabled = true
                    };
                    _heroAgent = _orca.AddAgent(new float3(hp.x, hp.y, hp.z), hst);
                    _heroAgentValid = true;
                }
                RefreshOrcaViews();
                int hi = _heroAgent.index;
                _orcaPositions[hi] = new float3(hp.x, hp.y, hp.z);
                _orcaVelocities[hi] = new float3(hv.x, 0f, hv.z);
            }

            if (_soldiersRef == null) return;
            _staleAgentKeys.Clear();
            // Ensure every living soldier owns an active ORCA agent slot (and dead ones are pruned!)
            for (int i = 0; i < _soldiersRef.Count; i++)
            {
                BattleSoldier s = _soldiersRef[i];
                if (s == null) continue;
                int key = s.GetEntityId().GetHashCode();
                if (!s.IsAlive)
                {
                    if (_soldierAgents.TryGetValue(key, out AgentId deadId))
                    {
                        if (_orca.Exists(deadId)) _orca.RemoveAgent(deadId);
                        _soldierAgents.Remove(key);
                    }
                    continue;
                }
                if (!_soldierAgents.TryGetValue(key, out AgentId aid) || !_orca.Exists(aid))
                {
                    Vector3 p = s.transform.position;
                    AgentSettings st = BuildAgentSettings(s, inChoke: false, openFieldCharge: false);
                    aid = _orca.AddAgent(new float3(p.x, s.IsOnWall ? p.y : 0f, p.z), st);
                    _soldierAgents[key] = aid;
                }
            }
        }

        private void LateUpdate()
        {
            PrepareBatches();
            RenderAll(null);

            // Kick off N:ORCA Burst Jobs AFTER all BattleSoldier.Update() wrote preferred velocities!
            // Jobs execute asynchronously on worker threads until next frame's Update() Complete().
            if (_orcaReady && _orca != null && !_orca.isDisposed && _orca.agentCount > 0)
            {
                _navTimer.Restart();
                _orca.Schedule(Mathf.Max(0.001f, Time.deltaTime));
                _navTimer.Stop();
                LastOrcaMs += (float)_navTimer.Elapsed.TotalMilliseconds;
            }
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

            if (n > _groupBounds.Length * GroupSize)
                _groupBounds = new Vector4[(n + GroupSize - 1) / GroupSize];
            int idx = 0;
            _aliveEnemyCount = 0;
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
                {
                    pressure += Mathf.Clamp01((49f - (p - heroPos).sqrMagnitude) / 40f);
                    if (_aliveEnemyCount >= _aliveEnemies.Length)
                    {
                        int newCap = _aliveEnemies.Length * 2;
                        Array.Resize(ref _aliveEnemies, newCap);
                        Array.Resize(ref _aliveEnemyPositions, newCap);
                    }
                    _aliveEnemies[_aliveEnemyCount] = s;
                    _aliveEnemyPositions[_aliveEnemyCount] = p;
                    _aliveEnemyCount++;
                }
                int key = CellKey(Mathf.FloorToInt(p.x * InvCellSize), Mathf.FloorToInt(p.z * InvCellSize));
                _cellHeads.TryGetValue(key, out int prevHeadPlusOne);
                _cellNext[idx] = prevHeadPlusOne - 1;
                _gridSoldiers[idx] = s;
                _gridPositions[idx] = p;
                ref Vector4 bounds = ref _groupBounds[idx / GroupSize];
                if (idx % GroupSize == 0) bounds = new Vector4(p.x, p.z, p.x, p.z);
                else
                {
                    bounds.x = Mathf.Min(bounds.x, p.x);
                    bounds.y = Mathf.Min(bounds.y, p.z);
                    bounds.z = Mathf.Max(bounds.z, p.x);
                    bounds.w = Mathf.Max(bounds.w, p.z);
                }
                _cellHeads[key] = idx + 1;
                idx++;
            }
            CombatPressure = Mathf.Clamp01(pressure / 5f);
            _gridCount = idx;
        }

        // All units perceive the same start-of-frame positions, independent of their Update order.
        // Uses expanding spatial rings for close targets,
        // then checks bounded groups for longer sight lines.
        public BattleSoldier FindOpponent(Vector3 origin, bool isAlly, float range)
        {
            if (_gridCount == 0 || range <= 0f) return null;

            BattleSoldier best = null;
            float nearest = range * range;
            int maxRing = Mathf.CeilToInt(range * InvCellSize);
            int capRing = Mathf.Min(maxRing, 4);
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

            float covered = capRing * CellSize;
            if (maxRing <= capRing || nearest <= covered * covered) return best;

            // Skip whole groups whose nearest possible point lies outside the search radius.
            for (int first = 0; first < _gridCount; first += GroupSize)
            {
                var b = _groupBounds[first / GroupSize];
                float dx = origin.x - Mathf.Clamp(origin.x, b.x, b.z);
                float dz = origin.z - Mathf.Clamp(origin.z, b.y, b.w);
                if (dx * dx + dz * dz >= nearest) continue;
                int stop = Mathf.Min(first + GroupSize, _gridCount);
                for (int i = first; i < stop; i++)
                {
                    BattleSoldier unit = _gridSoldiers[i];
                    if (unit.IsAlly == isAlly || !unit.IsAlive) continue;
                    Vector3 d = _gridPositions[i] - origin;
                    float distance = d.x * d.x + d.z * d.z;
                    if (distance >= nearest) continue;
                    nearest = distance;
                    best = unit;
                }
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

            const int MaxSeparationNeighbors = 10;
            int processedNeighbors = 0;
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
                            if (++processedNeighbors >= MaxSeparationNeighbors) return push;
                        }
                        else if (sqr < minSepSq)
                        {
                            float d = Mathf.Sqrt(sqr);
                            push += (diff / d) * (minSep - d);
                            if (++processedNeighbors >= MaxSeparationNeighbors) return push;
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
            CollectNearbySide(origin, !selfIsAlly, radius, results);
        }

        /// <summary>
        /// Zero-GC spatial hash query returning living soldiers on the requested faction side within `radius` on XZ.
        /// </summary>
        public void CollectNearbySide(Vector3 origin, bool wantAlly, float radius, List<BattleSoldier> results)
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
                        if (other == null || !other.IsAlive || other.IsAlly != wantAlly) continue;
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
                bool riding = _heroCombat && _heroCombat.IsMounted;
                Quaternion plane = riding
                    ? Quaternion.FromToRotation(Vector3.up, BattleTerrainHeight.SampleNormal(hp.x, hp.z)) * _heroRef.rotation * flatRot
                    : flatRot;
                _shadowMatrices[_shadowCount++] = Matrix4x4.TRS(hp + Vector3.up * .05f, plane,
                    riding ? new Vector3(1.74f, 3.76f, 1f) : new Vector3(1.55f, 1.55f, 1f));
            }

            if (_soldiersRef == null)
            {
                ShadowCount = _shadowCount;
                return;
            }

            int totalSoldiers = _soldiersRef.Count;
            float effBatDist = totalSoldiers > 480 ? Mathf.Min(_batDist, 20f)
                             : (totalSoldiers > 240 ? Mathf.Min(_batDist, 24f) : _batDist);
            int maxSkinnedCap = Mathf.Min(_skinBudget, totalSoldiers > 350 ? 56 : 128);
            int shadowCasters = 0;
            int casterBudget = Mathf.Min(28, _skinBudget / 3);

            for (int i = 0; i < totalSoldiers; i++)
            {
                BattleSoldier s = _soldiersRef[i];
                if (s == null || !s.gameObject.activeSelf) continue;

                Transform st = s.transform;
                Vector3 p = st.position;
                float cdx = camPos.x - p.x;
                float cdy = camPos.y - p.y;
                float cdz = camPos.z - p.z;
                float distSq = cdx * cdx + cdy * cdy + cdz * cdz;
                float dist = Mathf.Sqrt(distSq);

                if (s.IsAlive && _shadowCount < MaxShadowInstances)
                {
                    float sz = s.IsBoss ? 1.85f : (s.Role == SoldierRole.Archer ? 1.12f : 1.24f);
                    bool horse = s.IsMounted;
                    Quaternion plane = horse ? st.rotation * flatRot : flatRot;
                    if (horse && distSq < 24f * 24f)
                        plane = Quaternion.FromToRotation(Vector3.up, s.MountGroundNormal(p)) * plane;
                    _shadowMatrices[_shadowCount++] = Matrix4x4.TRS(p + Vector3.up * .055f, plane,
                        horse ? new Vector3(1.65f, 3.58f, 1f) : new Vector3(sz, sz, 1f));
                }

                // Named commanders/companions, ladder climbers, and knocked-down soldiers always stay on full Humanoid rig.
                // Distant Humanoid soldiers swap seamlessly to GPU BAT (Synty LOD2 + DrawMeshInstanced)!
                if (s.IsBoss || s.IsRepresentativeBoss || !_batReady || s.IsOnRamp || s.IsKnockedDown)
                {
                    if (s.IsUsingBat) s.SetUseBat(false);
                    if (s.IsMounted) s.AlignMountedVisual();
                    s.ApplyAnimatorLod(distSq, totalSoldiers);
                    bool cast = dist <= _shadowDist && (s.IsRepresentativeBoss || shadowCasters < casterBudget);
                    if (cast) shadowCasters++;
                    s.SetCastRealtimeShadow(cast);
                    if (s.IsAlive) SkinnedCount++;
                    continue;
                }

                bool mounted = s.IsMounted;
                float switchDistance = mounted ? effBatDist * 1.35f : effBatDist;
                // Reserve a quarter of the slots for close combat regardless of spawn order.
                int budget = dist <= effBatDist * .65f ? maxSkinnedCap : maxSkinnedCap * 3 / 4;
                bool wantBat = SkinnedCount >= budget || dist > switchDistance - (s.IsUsingBat ? 2f : 0f);
                int archIdx;
                if (_usingModularBat)
                {
                    archIdx = ResolveModularBatIndex(s);
                }
                else
                {
                    archIdx = Mathf.Clamp((int)s.BatArchetype, 0, ArchetypeCount - 1);
                    int kit = 4 + Arsenal.Variant(s.SourceTroopKind);
                    if (kit < ArchetypeCount && _batMeshes[kit]) archIdx = kit;
                }
                ArchetypeBatch batch = _batches[archIdx];
                if (wantBat && (_batMeshes[archIdx] == null || batch.Count >= MaxBatchInstances))
                {
                    wantBat = false;
                }

                s.SetUseBat(wantBat);
                if (!wantBat || !s.IsUsingBat)
                {
                    if (mounted) s.AlignMountedVisual();
                    s.ApplyAnimatorLod(distSq, totalSoldiers);
                    bool allowShadow = dist <= _shadowDist && shadowCasters < casterBudget;
                    if (allowShadow) shadowCasters++;
                    s.SetCastRealtimeShadow(allowShadow);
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

        private static int ResolveModularBatIndex(BattleSoldier s)
        {
            if (s == null) return 0;
            // Campaign / Lab troops carry their exact TroopKind -> 1:1 FieldUniforms.Stock silhouette.
            if (s.SourceTroopKind != Campaign.TroopKind.Infantry)
            {
                return ModularHeroBatCatalog.IndexForTroopKind(s.SourceTroopKind);
            }
            // Standalone / fallback wave units without explicit TroopKind map by role + tier.
            if (s.IsMounted) return s.Role == SoldierRole.Archer ? 8 : (s.IsElite ? 6 : 5);
            return s.Role switch
            {
                SoldierRole.Archer => 7,
                SoldierRole.Spearman => 2,
                _ => s.IsElite ? 4 : 0
            };
        }

        private float SampleBatFrame(string stateName, float elapsed, float speed)
        {
            if (string.IsNullOrEmpty(stateName))
            {
                stateName = "idle";
            }
            else if (!_clipMap.ContainsKey(stateName))
            {
                stateName = stateName switch
                {
                    "bow_aim" or "bow_fire" => "bow_draw",
                    "strafe_left" or "strafe_right" => "walk",
                    "guard_hit" => "guard_up",
                    "heavy" => "up",
                    _ => "idle"
                };
            }
            if (!_clipMap.TryGetValue(stateName, out BatClipInfo info))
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
