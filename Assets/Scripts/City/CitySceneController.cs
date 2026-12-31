using System;
using System.Collections.Generic;
using System.Diagnostics;
using Cysharp.Threading.Tasks;
using RiverMarch.Audio;
using RiverMarch.Battle;
using RiverMarch.Campaign;
using RiverMarch.Dialogue;
using RiverMarch.Mobile;
using RiverMarch.Town;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Debug = UnityEngine.Debug;

namespace RiverMarch.City
{
    public enum CityViewMode
    {
        BuildTopDown = 0,
        WalkIn3D = 1
    }

    /// <summary>
    /// Dual-view modular city builder & 3D walk-in scene ("分区块自由城建 × 自动生路 × 塔防布阵 × 3D 进城"):
    /// - Strictly REVERSIBLE chunk batching (40m x 40m cloned Mesh.CombineMeshes per dirty chunk; never mutates editable buildings!)
    /// - Zero-GC auto-road planning & red flowing siege path prediction with drag debounce
    /// - Skyline-style scroll-zoom linked camera pitch (65 deg far <-> 32 deg near)
    /// - Tower defense green range ring + red blind-zone disc (URP_RangeRing.shader)
    /// - 0.7s smooth camera swoop into 3D hero view, mobile shadow clamp to 45m, 35m NPC streaming wakeup
    /// </summary>
    public sealed class CitySceneController : MonoBehaviour
    {
        public const string SceneName = "CityBuilder";
        public const float SwoopDuration = 0.7f;
        public const float NpcWakeRadius = 35f;
        public const float WalkInShadowDistance = 120f;

        [SerializeField] private Camera cityCamera;
        [SerializeField] private Light sunLight;
        [SerializeField] private Transform groundRoot;

        public CityViewMode Mode { get; private set; } = CityViewMode.BuildTopDown;
        public CityLayoutState Layout { get; private set; }
        public CityAutoRoadPlanner RoadPlanner { get; private set; } = new();
        public int ActiveBatchMeshCount { get; private set; }
        public int LastBatchRebuildCount { get; private set; }
        public int ActiveNpcCount { get; private set; }
        public int OpenGateCount { get; private set; }
        public int GateGuardCount { get; private set; }
        public int CitizenCount { get; private set; }
        public int PeddlerCount { get; private set; }
        public int TavernRecruitCount { get; private set; }
        public DialogueTheaterView Dialogue => _dialogue;
        public Canvas CityCanvas => _canvas;
        public TownPanelController Panel => _townPanel;
        public CityData ActiveCity => _cityData;

        private CityBuildingCatalog _catalog;
        private CampaignRuntime _runtime;
        private CityData _cityData;
        private TownPanelController _townPanel;
        private DialogueTheaterView _dialogue;
        private AudioSettingsPanel _audioPanel;
        private Text _audioBtnText;
        public bool IsCampaignCity => !s_labSandboxMode && _runtime?.State != null && _cityData != null;
        public bool CanBuild => !IsCampaignCity || CampaignRules.IsPlayerOwnedCity(_runtime.State, _cityData);
        private bool IsModalOpen => (_townPanel != null && _townPanel.IsOpen)
            || (_audioPanel != null && _audioPanel.IsOpen)
            || (_dialogue != null && _dialogue.IsOpen)
            || (_templateModal != null && _templateModal.activeSelf);

        private GameObject _templateModal;
        private Text _templateHeaderInfo;
        private InputField _templateNameInput;
        private RectTransform _templateListBody;

        private Transform _editableRoot;
        private Transform _batchRoot;
        private Transform _roadRoot;
        private Transform _propsRoot;
        private Transform _npcRoot;
        private Transform _fxRoot;

        // Per-building editable GameObjects (never mutated by StaticBatchingUtility!)
        private readonly Dictionary<int, GameObject> _buildingObjects = new();
        private readonly HashSet<int> _consumedGateUids = new();
        private readonly Dictionary<long, GameObject> _chunkBatchObjects = new();
        private readonly Dictionary<long, List<Mesh>> _chunkBatchMeshes = new();
        private readonly List<GameObject> _roadObjects = new();
        private readonly List<Mesh> _roadMeshes = new();
        private readonly List<NpcEntry> _npcs = new();
        private readonly List<Vector2Int> _siegePathScratch = new(256);

        private struct NpcEntry
        {
            public GameObject Go;
            public Animator Anim;
            public string AnimState;
            public Vector3 Anchor;
            public Vector3 PatrolEnd;
            public Quaternion RestRotation;
            public float Phase;
            public bool Stationary;
            public bool Dismissed;
            public CityNpcInfo Info;
        }

        private int _nearestNpcIndex = -1;
        private Button _npcInteractBtn;
        private Text _npcInteractBtnText;

        // Preview ghost, range ring & siege flow line
        private GameObject _ghostObj;
        private Renderer _ghostBox;
        private Material _ghostMat;
        private GameObject _rangeRingObj;
        private Material _rangeRingMat;
        private LineRenderer _siegeLine;
        private Material _siegeLineMat;

        // Hero for 3D walk-in
        private GameObject _heroObj;
        private ModularHeroAppearance _heroAppearance;
        private Animator _heroAnim;
        private string _heroAnimState = "";
        private bool _heroSpawnPositioned;
        private bool _heroIsOnWall;
        private bool _heroIsOnRamp;

        // Camera state
        private Vector3 _camFocus = Vector3.zero;
        private float _camZoom = 108f; // 18m (close, 32 deg) .. 168m (far, 68 deg)
        private float _camYaw = 18f;
        private float _walkYaw;
        private float _walkPitch = 18f;
        private float _walkDist = 6.2f;
        private float _swoopTimer = -1f;
        private Vector3 _swoopStartPos, _swoopEndPos;
        private Quaternion _swoopStartRot, _swoopEndRot;
        private float _savedShadowDist = -1f;

        // Build selection state
        private string _selectedToolDefId = "house_res";
        private int _selectedRotSteps;
        private int _selectedUid = -1;
        private bool _isDraggingWall;
        private Vector2Int _lastHoverCell = new(int.MinValue, int.MinValue);

        // UI
        private UiSkin _skin;
        private Canvas _canvas;
        private RectTransform _safe;
        private Text _hudStatus;
        private GameObject _toastGo;
        private Text _toastText;
        private float _toastTimer;
        private Button _modeToggleBtn;
        private readonly Dictionary<string, Button> _paletteButtons = new();
        private Material _npcGuardMat;
        private Material _npcCivMat;
        private GameObject _buildPaletteRoot;
        private GameObject _buildMobileTools;
        private GameObject _selectionBar;
        private Text _selectionLabel;
        private GameObject _walkOverlay;
        private Button _sprintBtn;
        private Text _sprintBtnText;
        private Texture2D _joyRingTex;
        private Sprite _joyRingSprite;
        private Texture2D _joyKnobTex;
        private Sprite _joyKnobSprite;

        // Mobile touch state (3D walk-in joystick/look/pinch + top-down pan/pinch/tap)
        private Vector2 _walkJoyInput;
        private Vector2 _walkLookDelta;
        private bool _walkSprint;
        private bool _walkPinching;
        private float _walkLastPinchDist;
        private bool _tdTouchDown;
        private bool _tdTouchDragging;
        private Vector2 _tdTouchStart;
        private Vector2 _tdTouchLast;
        private bool _tdPinching;
        private float _tdLastPinchDist;

        private static string s_pendingCityId = "";
        private static bool s_labSandboxMode;

        public static void PrepareCampaignEntry(string cityId)
        {
            s_pendingCityId = cityId ?? "";
            s_labSandboxMode = false;
        }

        public static void Enter(string cityId)
        {
            PrepareCampaignEntry(cityId);
            CampaignRuntime.NavigateTo(SceneName);
        }

        public static void EnterLabSandbox()
        {
            s_pendingCityId = "";
            s_labSandboxMode = true;
            CampaignRuntime.NavigateTo(SceneName);
        }

        public CityBuildingDef ResolveDef(string id) => _catalog != null ? _catalog.Find(id) : null;

        private void Awake()
        {
            _catalog = CityBuildingCatalog.Load();
            if (_catalog == null)
            {
                _catalog = ScriptableObject.CreateInstance<CityBuildingCatalog>();
                _catalog.buildings = CityBuildingCatalog.CreateDefaultDefinitions();
                _catalog.RebuildLookup();
            }
            EnsureSceneHierarchy();
        }

        private void Start()
        {
            var sw = Stopwatch.StartNew();
            Time.timeScale = 1f;
            if (cityCamera == null) cityCamera = Camera.main;
            if (sunLight == null)
            {
                foreach (var l in FindObjectsByType<Light>())
                    if (l.type == LightType.Directional) { sunLight = l; break; }
            }
            CityLightingPreset.ApplyToActiveScene(sunLight, cityCamera);
            if (!TryGetComponent<QualityManager>(out _)) gameObject.AddComponent<QualityManager>();

            BindOrCreateCity();
            BuildGroundPlane();
            BuildOverlays();
            long tVis0 = sw.ElapsedMilliseconds;
            RebuildAllVisuals();
            long visMs = sw.ElapsedMilliseconds - tVis0;

            long tEnv0 = sw.ElapsedMilliseconds;
            var envRoot = new GameObject("CitySurroundingLandscape").transform;
            envRoot.SetParent(transform, false);
            float wallHalf = 40f;
            foreach (var r in Layout.EnumerateAll())
            {
                var d = ResolveDef(r.buildingDefId);
                if (d != null && d.isWall)
                {
                    wallHalf = Mathf.Max(wallHalf, Mathf.Max(Mathf.Abs(r.gridX), Mathf.Abs(r.gridZ)) * CityBuildingCatalog.CellSize);
                }
            }
            _catalog?.PopulateSurroundingLandscape(envRoot, wallHalf);
            long envMs = sw.ElapsedMilliseconds - tEnv0;

            long tHero0 = sw.ElapsedMilliseconds;
            SpawnHero();
            long heroMs = sw.ElapsedMilliseconds - tHero0;

            ApplyCityAudio();
            BuildUi();
            ApplyBuildCamera(instant: true);
            RefreshStatusText();
            long tBatch0 = sw.ElapsedMilliseconds;
            if (IsCampaignCity)
            {
                if (_ghostObj != null) _ghostObj.SetActive(false);
                if (_siegeLine != null) _siegeLine.positionCount = 0;
                EnterWalkIn3D(instant: true);
            }
            else if (CanBuild)
            {
                UpdateSiegePrediction();
            }
            else
            {
                if (_ghostObj != null) _ghostObj.SetActive(false);
                if (_siegeLine != null) _siegeLine.positionCount = 0;
                EnterWalkIn3D(instant: true);
            }
            long batchMs = sw.ElapsedMilliseconds - tBatch0;
            if (IsCampaignCity && _runtime.PendingTownTab.HasValue)
            {
                TownTab tab = _runtime.PendingTownTab.Value;
                _runtime.ClearPendingTownTab();
                OpenTownTab(tab);
            }
            Debug.Log($"[LoadTiming] CityBuilder.Start total={sw.ElapsedMilliseconds}ms (visuals={visMs}ms, landscape={envMs}ms, hero={heroMs}ms, walkInBatch={batchMs}ms)");
        }

        public void OpenTownTab(TownTab tab)
        {
            if (!IsCampaignCity || _townPanel == null) return;
            _isDraggingWall = false;
            _townPanel.Open(_runtime.State, _cityData, tab);
        }

        private void ApplyCityAudio()
        {
            if (!Application.isPlaying) return;
            bool fest = _cityData != null && _cityData.festival > 0;
            GameAudioManager.Ensure().SetSceneAudio(
                fest ? BgmCue.TownFestival : BgmCue.Town,
                fest ? AmbienceCue.TownFestival : AmbienceCue.TownDay,
                1.0f);
        }

        private void SyncAudioButton()
        {
            if (_audioBtnText == null) return;
            GameAudioManager mgr = GameAudioManager.FindExisting();
            _audioBtnText.text = mgr != null && mgr.IsMuted ? "静音" : "音量";
        }

        private void LeaveCity()
        {
            SaveIfCampaign();
            if (s_labSandboxMode) LabPlan.Enter();
            else if (_runtime?.State != null) _runtime.ReturnToWorldMap();
            else CampaignRuntime.Ensure().ReturnToTitle();
        }

        private void OnDestroy()
        {
            _dialogue?.Dispose();
            _audioPanel?.Dispose();
            RestoreShadowDistance();
            DestroyAllChunkBatches();
            for (int i = 0; i < _roadMeshes.Count; i++)
                if (_roadMeshes[i] != null) Destroy(_roadMeshes[i]);
            _roadMeshes.Clear();
            if (_ghostMat != null) Destroy(_ghostMat);
            if (_rangeRingMat != null) Destroy(_rangeRingMat);
            if (_siegeLineMat != null) Destroy(_siegeLineMat);
            if (_npcGuardMat != null) Destroy(_npcGuardMat);
            if (_npcCivMat != null) Destroy(_npcCivMat);
            if (_joyRingSprite != null) Destroy(_joyRingSprite);
            if (_joyRingTex != null) Destroy(_joyRingTex);
            if (_joyKnobSprite != null) Destroy(_joyKnobSprite);
            if (_joyKnobTex != null) Destroy(_joyKnobTex);
            _skin?.Dispose();
            if (_canvas != null) Destroy(_canvas.gameObject);
        }

        private void EnsureSceneHierarchy()
        {
            if (_editableRoot == null) _editableRoot = new GameObject("EditableBuildings").transform;
            if (_batchRoot == null) _batchRoot = new GameObject("ReversibleChunkBatches").transform;
            if (_roadRoot == null) _roadRoot = new GameObject("AutoRoads").transform;
            if (_propsRoot == null) _propsRoot = new GameObject("StreetProps").transform;
            if (_npcRoot == null) _npcRoot = new GameObject("StreamingNPCs").transform;
            if (_fxRoot == null) _fxRoot = new GameObject("BuildOverlays").transform;

            _editableRoot.SetParent(transform, false);
            _batchRoot.SetParent(transform, false);
            _roadRoot.SetParent(transform, false);
            _propsRoot.SetParent(transform, false);
            _npcRoot.SetParent(transform, false);
            _fxRoot.SetParent(transform, false);

            _batchRoot.gameObject.SetActive(false);
            _propsRoot.gameObject.SetActive(true);
            _npcRoot.gameObject.SetActive(false);
        }

        private void BindOrCreateCity()
        {
            _runtime = CampaignRuntime.FindExisting();
            if (!s_labSandboxMode && _runtime != null && _runtime.State != null && _runtime.State.cities.Count > 0)
            {
                string id = !string.IsNullOrEmpty(s_pendingCityId) ? s_pendingCityId : _runtime.ActiveTownCityId;
                _cityData = _runtime.State.cities.Find(c => c.id == id) ?? _runtime.State.cities[0];
                _cityData.Ensure();
                Layout = new CityLayoutState(_cityData.citySummary, _cityData.cityChunks);
                Layout.SanitizeGatehouseClearances(ResolveDef);
            }
            else
            {
                // Sandbox city shared with Custom Battle ("城市工坊" <-> "城市攻坚模拟")
                Layout = CitySandboxStorage.LoadOrCreateDefault(ResolveDef);
                _cityData = new CityData
                {
                    id = Layout.Summary.cityId,
                    name = s_labSandboxMode ? "演武工坊城" : "圣冠堡",
                    kind = SettlementKind.City,
                    garrison = Layout.Summary.garrisonPool,
                    cityLayoutMigrated = true,
                    citySummary = Layout.Summary,
                    cityChunks = Layout.Chunks
                };
            }
        }

        private void BuildGroundPlane()
        {
            if (groundRoot == null)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Plane);
                go.name = "CityGround";
                go.transform.SetParent(transform, false);
                go.transform.localPosition = new Vector3(0f, -0.02f, 0f);
                go.transform.localScale = new Vector3(48f, 1f, 48f); // 480m x 480m for Tier-3 double-walled capitals!
                var mr = go.GetComponent<MeshRenderer>();
                if (_catalog != null && _catalog.groundGrassMaterial != null)
                {
                    mr.sharedMaterial = _catalog.groundGrassMaterial;
                    if (mr.sharedMaterial.HasProperty("_WearMap")) go.AddComponent<CityGroundWear>();
                }
                else
                {
                    Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Universal Render Pipeline/Simple Lit");
                    var gm = new Material(sh) { enableInstancing = false };
                    if (gm.HasProperty("_BaseColor")) gm.SetColor("_BaseColor", new Color(0.32f, 0.42f, 0.24f, 1f));
                    if (gm.HasProperty("_Smoothness")) gm.SetFloat("_Smoothness", 0.08f);
                    mr.sharedMaterial = gm;
                }
                groundRoot = go.transform;
            }
        }

        private void BuildOverlays()
        {
            // 1. Placement ghost footprint cube
            _ghostObj = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _ghostObj.name = "PlacementGhost";
            _ghostObj.transform.SetParent(_fxRoot, false);
            Destroy(_ghostObj.GetComponent<Collider>());
            _ghostBox = _ghostObj.GetComponent<MeshRenderer>();
            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit");
            _ghostMat = new Material(unlit) { enableInstancing = false };
            if (_ghostMat.HasProperty("_BaseColor")) _ghostMat.SetColor("_BaseColor", new Color(0.2f, 0.9f, 0.35f, 0.45f));
            _ghostMat.SetFloat("_Surface", 1f);
            _ghostMat.renderQueue = 3000;
            _ghostBox.sharedMaterial = _ghostMat;
            _ghostObj.SetActive(false);

            // 2. Tower defense SDF Range Ring (green outer range + red inner blind zone)
            _rangeRingObj = GameObject.CreatePrimitive(PrimitiveType.Quad);
            _rangeRingObj.name = "TowerRangeRing";
            _rangeRingObj.transform.SetParent(_fxRoot, false);
            _rangeRingObj.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            Destroy(_rangeRingObj.GetComponent<Collider>());
            Shader ringSh = Shader.Find("RiverMarch/URP_RangeRing") ?? unlit;
            _rangeRingMat = new Material(ringSh) { enableInstancing = false };
            _rangeRingObj.GetComponent<MeshRenderer>().sharedMaterial = _rangeRingMat;
            _rangeRingObj.SetActive(false);

            // 3. Flowing red dashed siege prediction line
            var lineGo = new GameObject("SiegePathLine");
            lineGo.transform.SetParent(_fxRoot, false);
            _siegeLine = lineGo.AddComponent<LineRenderer>();
            _siegeLine.textureMode = LineTextureMode.Tile;
            _siegeLine.alignment = LineAlignment.View;
            _siegeLine.widthMultiplier = 0.65f;
            _siegeLine.shadowCastingMode = ShadowCastingMode.Off;
            _siegeLine.receiveShadows = false;
            Shader flowSh = Shader.Find("RiverMarch/URP_FlowPathLine") ?? unlit;
            _siegeLineMat = new Material(flowSh) { enableInstancing = false };
            _siegeLine.sharedMaterial = _siegeLineMat;
            _siegeLine.positionCount = 0;
        }

        private void SpawnHero()
        {
            GameObject heroPrefab = ResourceCache.Load<GameObject>("ModularHero/CustomHero");
            if (heroPrefab != null)
            {
                _heroObj = Instantiate(heroPrefab, transform);
                _heroObj.name = "CityHero";
                _heroAppearance = _heroObj.GetComponent<ModularHeroAppearance>();
                RefreshHeroAppearance();
                _heroAnim = _heroObj.GetComponentInChildren<Animator>(true);
                if (_heroAnim != null)
                {
                    _heroAnim.applyRootMotion = false;
                    _heroAnim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                }
            }
            else
            {
                _heroObj = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                _heroObj.name = "CityHero_Fallback";
                _heroObj.transform.SetParent(transform, false);
            }
            _heroSpawnPositioned = false;
            ComputeWalkInSpawn(out Vector3 spawnPos, out Quaternion spawnRot);
            _heroObj.transform.SetPositionAndRotation(spawnPos, spawnRot);
            _heroObj.SetActive(false);
        }

        private void RefreshHeroAppearance()
        {
            if (_heroAppearance == null) return;
            var look = ModularHeroRecipe.Load();
            var outfit = IsCampaignCity ? _runtime?.State?.worn : null;
            if (outfit != null) LabGearVisualMap.ApplyCombatKitToRecipe(look, outfit);
            LabGearVisualMap.FillMissingClothing(look, outfit);
            _heroAppearance.Apply(look);
        }

        private void ComputeWalkInSpawn(out Vector3 spawnPos, out Quaternion spawnRot)
        {
            spawnRot = Quaternion.identity; // Face North (+Z) down the main stone avenue into the city!
            float southGateZ = float.MaxValue;
            float gateX = 0f;
            if (Layout != null)
            {
                foreach (var rec in Layout.EnumerateAll())
                {
                    if (rec.state == BuildingState.Ruined) continue;
                    var def = ResolveDef(rec.buildingDefId);
                    if (def == null || !def.isGate) continue;
                    if (Mathf.Abs(rec.gridX) > 2) continue;
                    float wz = (rec.gridZ + 0.5f) * CityBuildingCatalog.CellSize;
                    if (wz < southGateZ)
                    {
                        southGateZ = wz;
                        gateX = 0f;
                    }
                }
            }
            if (southGateZ > float.MaxValue * 0.5f)
            {
                int half = Layout != null ? CityLayoutState.TierHalfCells(Layout.Summary.cityTier) : 20;
                southGateZ = -Mathf.Min(half, 40) * CityBuildingCatalog.CellSize + 1f;
            }

            // Place cleanly inside the open South Gate archway on the main stone boulevard (clear of 4.6m tunnel & guards)
            spawnPos = new Vector3(gateX, 0f, southGateZ + 7.5f);
            for (int step = 0; step < 6; step++)
            {
                Vector3 test = spawnPos;
                BattleTerrainHeight.ConstrainObstacles(ref test, 0.55f, isAttacker: false, onWallOrRamp: false);
                if ((test - spawnPos).sqrMagnitude < 0.04f) break;
                spawnPos.z += 2.0f;
            }
            spawnPos.y = 0f;
        }

        private static float ResolveInwardGatehouseYaw(int gRot, Vector3 mid)
        {
            // Gatehouse_TwinTower local +Z runs along the wall, local +X is inward door-swing side,
            // and local -X carries the outward Hot Oil Cauldron.
            if (gRot % 2 == 1)
                return mid.z <= 0f ? 270f : 90f; // South gate -> +X faces +Z; North gate -> +X faces -Z
            return mid.x <= 0f ? 0f : 180f;      // West gate -> +X faces +X; East gate -> +X faces -X
        }

        public void RebuildAllVisuals()
        {
            // Clear existing editable building GOs
            foreach (var kv in _buildingObjects)
                if (kv.Value != null) Destroy(kv.Value);
            _buildingObjects.Clear();
            _consumedGateUids.Clear();
            OpenGateCount = 0;

            foreach (var rec in Layout.EnumerateAll())
                SpawnBuildingVisual(rec);

            RebuildRoadsAndProps();
            RebuildNpcPool();
        }

        private void OpenPortcullisForPeacefulVisit(GameObject gateGo)
        {
            if (gateGo == null) return;
            var gates = gateGo.GetComponentsInChildren<CityGatePortcullis>(true);
            for (int i = 0; i < gates.Length; i++)
            {
                if (gates[i] == null) continue;
                gates[i].SetOpen(true, instant: true);
                OpenGateCount++;
            }
        }

        private void SpawnBuildingVisual(PlacedBuildingRecord rec)
        {
            if (_consumedGateUids.Contains(rec.uid)) return;
            var def = ResolveDef(rec.buildingDefId);
            if (def == null) return;
            // Destroyed spike barricades & walls vanish cleanly (no rubble or fallback cube!)
            if ((def.id == "barricade_spike" || def.isWall) && rec.state == BuildingState.Ruined) return;

            if (def.isGate && rec.state == BuildingState.Intact && _catalog != null && _catalog.gatehousePrefab != null)
            {
                int gMask = Layout.GetWallBitmask(rec.gridX, rec.gridZ, ResolveDef);
                var (_, gRot) = CityLayoutState.ResolveWallShape(gMask);
                int dx = (gRot % 2 == 1) ? 1 : 0;
                int dz = (gRot % 2 == 0) ? 1 : 0;
                var partner = Layout.FindAtCell(rec.gridX + dx, rec.gridZ + dz, ResolveDef)
                           ?? Layout.FindAtCell(rec.gridX - dx, rec.gridZ - dz, ResolveDef);
                if (partner != null && !_consumedGateUids.Contains(partner.uid) && ResolveDef(partner.buildingDefId)?.isGate == true && partner.state == BuildingState.Intact)
                {
                    _consumedGateUids.Add(rec.uid);
                    _consumedGateUids.Add(partner.uid);
                    Vector3 cA = CityLayoutState.CellToWorldCenter(rec.gridX, rec.gridZ);
                    Vector3 cB = CityLayoutState.CellToWorldCenter(partner.gridX, partner.gridZ);
                    var gGo = Instantiate(_catalog.gatehousePrefab, _editableRoot);
                    gGo.name = $"B_{rec.uid}_gatehouse";
                    gGo.transform.position = (cA + cB) * 0.5f;
                    gGo.transform.rotation = Quaternion.Euler(0f, ResolveInwardGatehouseYaw(gRot, (cA + cB) * 0.5f), 0f);
                    OpenPortcullisForPeacefulVisit(gGo);
                    _buildingObjects[rec.uid] = gGo;
                    return;
                }
            }

            GameObject prefab = null;
            int rotSteps = rec.rotSteps;
            if (def.isWall && !def.isGate && rec.state == BuildingState.Intact)
            {
                int mask = Layout.GetWallBitmask(rec.gridX, rec.gridZ, ResolveDef);
                var (shape, wRot) = CityLayoutState.ResolveWallShape(mask);
                rotSteps = wRot;
                if (!def.isDefenseTower)
                {
                    if (shape == WallShape.Corner && _catalog.wallCornerPrefab != null) prefab = _catalog.wallCornerPrefab;
                    else if ((shape == WallShape.Tee || shape == WallShape.Cross) && _catalog.wallTeeCapPrefab != null) prefab = _catalog.wallTeeCapPrefab;
                }
            }
            else if (def.isGate && rec.state == BuildingState.Intact)
            {
                int mask = Layout.GetWallBitmask(rec.gridX, rec.gridZ, ResolveDef);
                var (_, gRot) = CityLayoutState.ResolveWallShape(mask);
                rotSteps = gRot;
            }
            if (prefab == null)
            {
                if (def.isWall && rec.state == BuildingState.Ruined && _catalog?.ruinedWallVariants != null && _catalog.ruinedWallVariants.Length > 0)
                    prefab = _catalog.ruinedWallVariants[Mathf.Abs(rec.uid) % _catalog.ruinedWallVariants.Length];
                else
                    prefab = def.ResolvePrefab(rec.level, rec.state);
            }

            Vector2Int fp = def.GetRotatedFootprint(rec.rotSteps);
            Vector3 center = new Vector3(
                (rec.gridX + fp.x * 0.5f) * CityBuildingCatalog.CellSize,
                0f,
                (rec.gridZ + fp.y * 0.5f) * CityBuildingCatalog.CellSize);

            GameObject go;
            if (prefab != null)
            {
                go = Instantiate(prefab, _editableRoot);
            }
            else
            {
                go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.transform.SetParent(_editableRoot, false);
                go.transform.localScale = new Vector3(fp.x * 1.8f, 3f, fp.y * 1.8f);
                center.y = 1.5f;
            }
            go.name = $"B_{rec.uid}_{def.id}";
            go.transform.position = center;
            go.transform.rotation = Quaternion.Euler(0f, rotSteps * 90f, 0f);
            if (def.isGate && rec.state == BuildingState.Intact) OpenPortcullisForPeacefulVisit(go);
            _buildingObjects[rec.uid] = go;
        }

        private void RebuildRoadsAndProps()
        {
            for (int i = 0; i < _roadObjects.Count; i++)
                if (_roadObjects[i] != null) Destroy(_roadObjects[i]);
            _roadObjects.Clear();
            for (int i = 0; i < _roadMeshes.Count; i++)
                if (_roadMeshes[i] != null) Destroy(_roadMeshes[i]);
            _roadMeshes.Clear();

            RoadPlanner.RebuildRoads(Layout, ResolveDef);
            CityRoadMeshBuilder.Build(_roadRoot, Layout, RoadPlanner, ResolveDef, _catalog, _roadObjects, _roadMeshes,
                groundRoot ? groundRoot.GetComponent<CityGroundWear>() : null);
            RebuildStreetProps();
        }

        private void RebuildStreetProps()
        {
            if (_propsRoot == null) return;
            for (int i = _propsRoot.childCount - 1; i >= 0; i--)
                Destroy(_propsRoot.GetChild(i).gameObject);
            if (_catalog == null || Layout == null) return;

            var occupied = new HashSet<long>();
            long Key(int x, int z) => ((long)x << 32) | (uint)z;
            foreach (var rec in Layout.EnumerateAll())
            {
                var d = ResolveDef(rec.buildingDefId);
                if (d == null) continue;
                Vector2Int fp = d.GetRotatedFootprint(rec.rotSteps);
                for (int dz = 0; dz < fp.y; dz++)
                    for (int dx = 0; dx < fp.x; dx++)
                        occupied.Add(Key(rec.gridX + dx, rec.gridZ + dz));
            }

            void TryProp(GameObject prefab, Vector3 pos, float yawDeg, float scale = 1f)
            {
                if (prefab == null) return;
                Vector2Int c = CityLayoutState.WorldToCell(pos);
                if (occupied.Contains(Key(c.x, c.y))) return;
                // Never block the 4m imperial central avenues
                if (Mathf.Abs(pos.x) < 2.25f || Mathf.Abs(pos.z) < 2.25f) return;
                var go = Instantiate(prefab, _propsRoot);
                go.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yawDeg, 0f));
                if (Mathf.Abs(scale - 1f) > 0.01f) go.transform.localScale = Vector3.one * scale;
                foreach (var col in go.GetComponentsInChildren<Collider>(true)) col.enabled = false;
            }

            // 1. Frame the central HQ Courtyard Plaza corners with banners, benches & planters
            int[] plazaSign = { -1, 1 };
            for (int sx = 0; sx < 2; sx++)
            {
                for (int sz = 0; sz < 2; sz++)
                {
                    float px = plazaSign[sx] * 6.4f;
                    float pz = plazaSign[sz] * 6.4f;
                    TryProp(_catalog.propBannerPole, new Vector3(px, 0f, pz), sx == 0 ? 45f : -45f);
                    TryProp(_catalog.propPlanterBox, new Vector3(plazaSign[sx] * 3.4f, 0f, plazaSign[sz] * 6.6f), sz == 0 ? 0f : 180f);
                }
            }
            TryProp(_catalog.propBench, new Vector3(-3.8f, 0f, -5.2f), 90f);
            TryProp(_catalog.propBench, new Vector3(3.8f, 0f, -5.2f), -90f);
            TryProp(_catalog.propBench, new Vector3(-3.8f, 0f, 5.2f), 90f);
            TryProp(_catalog.propBench, new Vector3(3.8f, 0f, 5.2f), -90f);

            // 2. Dress the South Imperial Boulevard with flanking banners & street lamps
            int wallHalf = Layout.Summary.cityTier >= 3 ? 40 : 20;
            for (int gz = -wallHalf + 6; gz <= -8; gz += 8)
            {
                if (Mathf.Abs(gz + 20) <= 3) continue; // clear inner wall & gatehouse
                float wz = (gz + 0.5f) * CityBuildingCatalog.CellSize;
                GameObject avenueProp = ((gz / 8) & 1) == 0 ? _catalog.propBannerPole : _catalog.propLampPost;
                TryProp(avenueProp, new Vector3(-3.15f, 0f, wz), 90f);
                TryProp(avenueProp, new Vector3(3.15f, 0f, wz), -90f);
            }

            // 3. Contextual doorway props next to Markets, Taverns, Smithies, Granaries & Farms
            foreach (var rec in Layout.EnumerateAll())
            {
                if (rec.state == BuildingState.Ruined || rec.state == BuildingState.Constructing) continue;
                var def = ResolveDef(rec.buildingDefId);
                if (def == null || def.isWall || def.category == BuildingCategory.Decoration) continue;

                Vector2Int door = def.GetRotatedDoorCell(rec.gridX, rec.gridZ, rec.rotSteps);
                Vector3 dp = CityLayoutState.CellToWorldCenter(door.x, door.y);
                float yaw = rec.rotSteps * 90f;
                switch (def.id)
                {
                    case "market_stall":
                        TryProp(_catalog.propCrateStack, dp + new Vector3(-1.35f, 0f, 0.25f), yaw + 15f);
                        TryProp(_catalog.propBarrelStack, dp + new Vector3(1.35f, 0f, 0.20f), yaw - 20f);
                        break;
                    case "tavern_inn":
                        TryProp(_catalog.propBarrelStack, dp + new Vector3(-1.65f, 0f, 0.45f), yaw);
                        TryProp(_catalog.propBench, dp + new Vector3(1.65f, 0f, 0.35f), yaw + 180f);
                        TryProp(_catalog.propBannerPole, dp + new Vector3(2.15f, 0f, -0.35f), yaw);
                        break;
                    case "workshop_smith":
                    case "workshop_carpenter":
                    case "granary_barn":
                        TryProp(_catalog.propCrateStack, dp + new Vector3(1.25f, 0f, 0.30f), yaw + 10f);
                        break;
                    case "farm_field":
                    case "stable_ranch":
                        TryProp(_catalog.propHayCart, dp + new Vector3(1.55f, 0f, -0.25f), yaw + 35f, 0.85f);
                        break;
                }
            }
        }

        private static void DisableWeaponsForCivilian(GameObject npc)
        {
            if (npc == null) return;
            foreach (var t in npc.GetComponentsInChildren<Transform>(true))
            {
                if (t == null) continue;
                string n = t.name;
                if (n == "WeaponSocket" || n == "ShieldSocket" || n.StartsWith("SM_Wep_", StringComparison.Ordinal) || n.StartsWith("NW_", StringComparison.Ordinal))
                    t.gameObject.SetActive(false);
            }
        }

        private Vector3 FindWalkablePatrolTarget(Vector3 anchor, int seed)
        {
            Vector2Int startCell = CityLayoutState.WorldToCell(anchor);
            Vector2Int[] dirs =
            {
                new(1, 0), new(-1, 0), new(0, 1), new(0, -1)
            };
            int startDir = Math.Abs(seed) % 4;
            Vector3 best = anchor;
            int bestSteps = 0;
            for (int d = 0; d < 4; d++)
            {
                Vector2Int dir = dirs[(startDir + d) % 4];
                int steps = 0;
                for (int s = 1; s <= 3; s++)
                {
                    int nx = startCell.x + dir.x * s;
                    int nz = startCell.y + dir.y * s;
                    if (!Layout.IsCellUnlocked(nx, nz)) break;
                    if (Layout.FindAtCell(nx, nz, ResolveDef) != null) break;
                    if (RoadPlanner.GetRoadTier(nx, nz) == RoadCellTier.None && s > 1) break;
                    steps = s;
                }
                if (steps > bestSteps)
                {
                    bestSteps = steps;
                    best = CityLayoutState.CellToWorldCenter(startCell.x + dir.x * steps, startCell.y + dir.y * steps);
                }
            }
            return best;
        }

        private static readonly string[] CitizenFirstNames = { "阿福", "王婶", "李木匠", "张老汉", "春娘", "赵二", "周大娘", "陈生", "林婆", "孙小哥" };
        private static readonly string[] PeddlerNames = { "货郎老钱", "布贩刘三", "茶商胡掌柜", "铁器行孙爷", "香料贩阿古", "鲜果小贩阿莲" };

        private void RebuildNpcPool()
        {
            for (int i = 0; i < _npcs.Count; i++)
                if (_npcs[i].Go != null) Destroy(_npcs[i].Go);
            _npcs.Clear();
            _nearestNpcIndex = -1;
            GateGuardCount = 0;
            CitizenCount = 0;
            PeddlerCount = 0;
            TavernRecruitCount = 0;

            if (_npcGuardMat == null || _npcCivMat == null)
            {
                Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Universal Render Pipeline/Simple Lit");
                if (_npcGuardMat == null) { _npcGuardMat = new Material(sh) { enableInstancing = false }; if (_npcGuardMat.HasProperty("_BaseColor")) _npcGuardMat.SetColor("_BaseColor", new Color(0.24f, 0.44f, 0.72f, 1f)); }
                if (_npcCivMat == null) { _npcCivMat = new Material(sh) { enableInstancing = false }; if (_npcCivMat.HasProperty("_BaseColor")) _npcCivMat.SetColor("_BaseColor", new Color(0.76f, 0.62f, 0.44f, 1f)); }
            }
            Material guardMat = _npcGuardMat;
            Material civMat = _npcCivMat;

            GameObject guardPrefab = ResourceCache.Load<GameObject>("Soldiers/Humanoid/T2_Shield");
            GameObject villagerPrefab = ResourceCache.Load<GameObject>("Soldiers/Humanoid/T1_Militia");
            GameObject recruitPrefab = ResourceCache.Load<GameObject>("Soldiers/Humanoid/T3_Heavy") ?? guardPrefab;

            void AddNpc(GameObject prefab, Material fallbackMat, Vector3 pos, Quaternion rot, bool stationary, Vector3 patrolEnd, CityNpcInfo info, string goName)
            {
                GameObject npc;
                float phase = (Math.Abs(info.Seed) * 1.37f) % (Mathf.PI * 2f);
                if (prefab != null)
                {
                    npc = Instantiate(prefab, _npcRoot);
                    if (info.Role == CityNpcRole.Citizen || info.Role == CityNpcRole.Peddler || info.Role == CityNpcRole.TavernKeeper)
                        DisableWeaponsForCivilian(npc);
                    var nAnim = npc.GetComponentInChildren<Animator>(true);
                    if (nAnim != null)
                    {
                        nAnim.applyRootMotion = false;
                        nAnim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                        if (nAnim.runtimeAnimatorController != null && nAnim.HasState(0, Animator.StringToHash("idle")))
                        {
                            nAnim.Play("idle", 0, phase / (Mathf.PI * 2f));
                            nAnim.Update(0.05f);
                        }
                    }
                    npc.transform.SetPositionAndRotation(pos, rot);
                }
                else
                {
                    npc = GameObject.CreatePrimitive(PrimitiveType.Capsule);
                    Destroy(npc.GetComponent<Collider>());
                    npc.transform.SetParent(_npcRoot, false);
                    npc.transform.localScale = new Vector3(0.45f, 0.85f, 0.45f);
                    npc.GetComponent<MeshRenderer>().sharedMaterial = fallbackMat;
                    npc.transform.SetPositionAndRotation(pos + Vector3.up * 0.85f, rot);
                }
                npc.name = goName;
                npc.SetActive(false);

                _npcs.Add(new NpcEntry
                {
                    Go = npc,
                    Anim = npc.GetComponentInChildren<Animator>(true),
                    AnimState = "idle",
                    Anchor = npc.transform.position,
                    PatrolEnd = stationary ? npc.transform.position : patrolEnd,
                    RestRotation = rot,
                    Phase = phase,
                    Stationary = stationary,
                    Dismissed = false,
                    Info = info
                });
            }

            // 1. Spawn EXACTLY 2 stationary Gate Guards flanking every intact city gate archway!
            var guardConsumed = new HashSet<int>();
            int gatePairIdx = 0;
            foreach (var rec in Layout.EnumerateAll())
            {
                if (guardConsumed.Contains(rec.uid) || rec.state != BuildingState.Intact) continue;
                var def = ResolveDef(rec.buildingDefId);
                if (def == null || !def.isGate) continue;

                int gMask = Layout.GetWallBitmask(rec.gridX, rec.gridZ, ResolveDef);
                var (_, gRot) = CityLayoutState.ResolveWallShape(gMask);
                int dx = (gRot % 2 == 1) ? 1 : 0;
                int dz = (gRot % 2 == 0) ? 1 : 0;
                var partner = Layout.FindAtCell(rec.gridX + dx, rec.gridZ + dz, ResolveDef)
                           ?? Layout.FindAtCell(rec.gridX - dx, rec.gridZ - dz, ResolveDef);

                Vector3 gateMid;
                guardConsumed.Add(rec.uid);
                if (partner != null && !guardConsumed.Contains(partner.uid) && ResolveDef(partner.buildingDefId)?.isGate == true && partner.state == BuildingState.Intact)
                {
                    guardConsumed.Add(partner.uid);
                    gateMid = (CityLayoutState.CellToWorldCenter(rec.gridX, rec.gridZ) + CityLayoutState.CellToWorldCenter(partner.gridX, partner.gridZ)) * 0.5f;
                }
                else
                {
                    gateMid = CityLayoutState.CellToWorldCenter(rec.gridX, rec.gridZ);
                }

                // Determine inward direction (pointing toward city center (0,0)) and along-wall lateral axis
                Vector3 alongWall = Quaternion.Euler(0f, gRot * 90f, 0f) * Vector3.forward;
                Vector3 normalA = Vector3.Cross(Vector3.up, alongWall).normalized;
                Vector3 toCenter = new Vector3(-gateMid.x, 0f, -gateMid.z);
                Vector3 inward = Vector3.Dot(normalA, toCenter) >= 0f ? normalA : -normalA;

                for (int side = -1; side <= 1; side += 2)
                {
                    // Stand cleanly in sunlit courtyard just inside the 4.6m gatehouse tunnel framing the open archway!
                    Vector3 gPos = gateMid + alongWall * (side * 2.45f) + inward * 3.10f;
                    Vector3 faceDir = (-alongWall * side * 0.65f - inward * 0.76f).normalized;
                    Quaternion gQuat = Quaternion.LookRotation(faceDir, Vector3.up);
                    int seed = rec.uid * 31 + gatePairIdx * 7 + (side > 0 ? 1 : 2);
                    AddNpc(guardPrefab, guardMat, gPos, gQuat, stationary: true, gPos, new CityNpcInfo
                    {
                        Role = CityNpcRole.GateGuard,
                        DisplayName = side < 0 ? "城门左卫" : "城门右卫",
                        Subtitle = "守门卫兵",
                        Seed = seed
                    }, $"NPC_GateGuard_{rec.uid}_{(side < 0 ? "L" : "R")}");
                    GateGuardCount++;
                }
                gatePairIdx++;
            }

            // 2. Spawn Citizens, Market Peddlers, and (for Tier 3 cities with Tavern) Tavern Keeper + Family Recruits!
            bool spawnedTavernSquad = false;
            int citizenIdx = 0;
            int peddlerIdx = 0;
            foreach (var rec in Layout.EnumerateAll())
            {
                var def = ResolveDef(rec.buildingDefId);
                if (def == null || def.isWall || def.category == BuildingCategory.Decoration || rec.state == BuildingState.Ruined || rec.state == BuildingState.Constructing) continue;
                Vector2Int door = def.GetRotatedDoorCell(rec.gridX, rec.gridZ, rec.rotSteps);
                Vector3 wp = CityLayoutState.CellToWorldCenter(door.x, door.y);

                if (def.id == "tavern_inn")
                {
                    if (Layout.Summary.cityTier >= 3 && !spawnedTavernSquad)
                    {
                        spawnedTavernSquad = true;
                        AddNpc(villagerPrefab, civMat, wp + new Vector3(-1.35f, 0f, -0.35f), Quaternion.Euler(0f, 170f, 0f), stationary: true, Vector3.zero, new CityNpcInfo
                        {
                            Role = CityNpcRole.TavernKeeper,
                            DisplayName = "酒馆掌柜",
                            Subtitle = "酒肆",
                            Seed = rec.uid * 19 + 3
                        }, $"NPC_TavernKeeper_{rec.uid}");

                        var recruits = NobleSystem.GetTavernRecruitsForCity(_runtime?.State, _cityData, includeTier3Retainers: true);
                        for (int rIdx = 0; rIdx < recruits.Count && rIdx < 3; rIdx++)
                        {
                            var comp = recruits[rIdx];
                            float ox = (rIdx - (Mathf.Min(recruits.Count, 3) - 1) * 0.5f) * 1.75f + 0.65f;
                            float oz = -1.65f - (rIdx % 2) * 0.45f;
                            AddNpc(recruitPrefab, guardMat, wp + new Vector3(ox, 0f, oz), Quaternion.Euler(0f, 180f, 0f), stationary: true, Vector3.zero, new CityNpcInfo
                            {
                                Role = CityNpcRole.ClanRecruit,
                                DisplayName = comp.Name,
                                Subtitle = "可招入家族",
                                CompanionId = comp.Id,
                                Seed = comp.AppearanceSeed
                            }, $"NPC_TavernRecruit_{comp.Id}");
                            TavernRecruitCount++;
                        }
                    }
                    continue;
                }

                if (def.id == "market_stall")
                {
                    string pName = PeddlerNames[(peddlerIdx++) % PeddlerNames.Length];
                    AddNpc(villagerPrefab, civMat, wp + new Vector3(0f, 0f, -0.45f), Quaternion.Euler(0f, 180f, 0f), stationary: true, Vector3.zero, new CityNpcInfo
                    {
                        Role = CityNpcRole.Peddler,
                        DisplayName = pName,
                        Subtitle = "街边小贩",
                        Seed = rec.uid * 23 + peddlerIdx
                    }, $"NPC_Peddler_{rec.uid}");
                    PeddlerCount++;
                    continue;
                }

                if (def.category == BuildingCategory.Military || def.isHQ) continue;

                string cName = CitizenFirstNames[(citizenIdx++) % CitizenFirstNames.Length];
                Vector3 patrolEnd = FindWalkablePatrolTarget(wp, rec.uid + citizenIdx);
                bool canWalk = (patrolEnd - wp).sqrMagnitude > 0.6f;
                AddNpc(villagerPrefab, civMat, wp, Quaternion.identity, stationary: !canWalk, patrolEnd, new CityNpcInfo
                {
                    Role = CityNpcRole.Citizen,
                    DisplayName = cName,
                    Subtitle = "城中百姓",
                    Seed = rec.uid * 17 + citizenIdx
                }, $"NPC_Citizen_{rec.uid}");
                CitizenCount++;
            }
        }

        /// <summary>
        /// REVERSIBLE chunk static batching (constraint #1):
        /// Combines cloned static meshes per 40m chunk ONLY for chunks marked isDirty,
        /// hides original editable MeshRenderers, and NEVER mutates editable GameObjects.
        /// </summary>
        public int BuildOrRefreshDirtyChunkBatches()
        {
            int rebuilt = 0;
            var activeKeys = new HashSet<long>();

            for (int c = 0; c < Layout.Chunks.Count; c++)
            {
                var ch = Layout.Chunks[c];
                if (ch == null || ch.buildings == null || ch.buildings.Count == 0) continue;
                long key = PackChunkKey(ch.chunkX, ch.chunkZ);
                activeKeys.Add(key);

                if (!ch.isDirty && _chunkBatchObjects.ContainsKey(key)) continue;

                DestroyChunkBatch(key);

                // Group child MeshFilters inside this chunk by sharedMaterial
                var groups = new Dictionary<Material, List<CombineInstance>>();
                for (int i = 0; i < ch.buildings.Count; i++)
                {
                    var rec = ch.buildings[i];
                    if (!_buildingObjects.TryGetValue(rec.uid, out var go) || go == null) continue;
                    foreach (var mf in go.GetComponentsInChildren<MeshFilter>(false))
                    {
                        var mr = mf.GetComponent<MeshRenderer>();
                        if (!CanCombineChunkRenderer(mf, mr)) continue;
                        if (!groups.TryGetValue(mr.sharedMaterial, out var list))
                        {
                            list = new List<CombineInstance>(16);
                            groups[mr.sharedMaterial] = list;
                        }
                        list.Add(new CombineInstance
                        {
                            mesh = mf.sharedMesh,
                            transform = mf.transform.localToWorldMatrix
                        });
                    }
                }

                if (groups.Count > 0)
                {
                    var batchGo = new GameObject($"ChunkBatch_{ch.chunkX}_{ch.chunkZ}");
                    batchGo.transform.SetParent(_batchRoot, false);
                    var meshes = new List<Mesh>(groups.Count);
                    foreach (var kv in groups)
                    {
                        var combined = new Mesh { name = $"CM_{ch.chunkX}_{ch.chunkZ}_{kv.Key.name}" };
                        combined.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                        combined.CombineMeshes(kv.Value.ToArray(), true, true, false);
                        combined.RecalculateBounds();
                        meshes.Add(combined);

                        var part = new GameObject($"Mat_{kv.Key.name}");
                        part.transform.SetParent(batchGo.transform, false);
                        part.AddComponent<MeshFilter>().sharedMesh = combined;
                        var mr = part.AddComponent<MeshRenderer>();
                        mr.sharedMaterial = kv.Key;
                        mr.shadowCastingMode = ShadowCastingMode.On;
                        mr.receiveShadows = true;
                    }
                    _chunkBatchObjects[key] = batchGo;
                    _chunkBatchMeshes[key] = meshes;
                }
                else
                {
                    // Record empty batch entry so clean chunks with only non-readable meshes are not rebuilt again.
                    _chunkBatchObjects[key] = null;
                }
                ch.isDirty = false;
                rebuilt++;
            }

            // Prune deleted/empty chunk batches
            var toRemove = new List<long>();
            foreach (var kv in _chunkBatchObjects)
                if (!activeKeys.Contains(kv.Key)) toRemove.Add(kv.Key);
            for (int i = 0; i < toRemove.Count; i++) DestroyChunkBatch(toRemove[i]);

            LastBatchRebuildCount = rebuilt;
            int meshCount = 0;
            foreach (var kv in _chunkBatchMeshes) meshCount += kv.Value.Count;
            ActiveBatchMeshCount = meshCount;
            return rebuilt;
        }

        private void DestroyChunkBatch(long key)
        {
            if (_chunkBatchObjects.TryGetValue(key, out var go) && go != null)
                Destroy(go);
            _chunkBatchObjects.Remove(key);
            if (_chunkBatchMeshes.TryGetValue(key, out var list))
            {
                for (int i = 0; i < list.Count; i++) if (list[i] != null) Destroy(list[i]);
                _chunkBatchMeshes.Remove(key);
            }
        }

        private void DestroyAllChunkBatches()
        {
            foreach (var kv in _chunkBatchObjects) if (kv.Value != null) Destroy(kv.Value);
            _chunkBatchObjects.Clear();
            foreach (var kv in _chunkBatchMeshes)
                for (int i = 0; i < kv.Value.Count; i++) if (kv.Value[i] != null) Destroy(kv.Value[i]);
            _chunkBatchMeshes.Clear();
            ActiveBatchMeshCount = 0;
        }

        private static long PackChunkKey(int cx, int cz) => ((long)cx << 32) | (uint)cz;

        private static bool CanCombineChunkRenderer(MeshFilter mf, MeshRenderer mr)
        {
            return mf != null
                && mr != null
                && mf.sharedMesh != null
                && mf.sharedMesh.isReadable
                && mf.sharedMesh.subMeshCount == 1
                && mr.sharedMaterial != null
                && mr.sharedMaterials != null
                && mr.sharedMaterials.Length == 1
                && mf.GetComponentInParent<CityGatePortcullis>() == null;
        }

        private void SetEditableRenderersVisible(bool visible)
        {
            foreach (var kv in _buildingObjects)
            {
                if (kv.Value == null) continue;
                foreach (var mr in kv.Value.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (visible)
                    {
                        mr.enabled = true;
                    }
                    else
                    {
                        // Only hide renderers whose meshes were actually combined into chunk batches;
                        // non-readable parts (e.g. castle doors / hot oil) stay rendered by their original MeshRenderer.
                        var mf = mr.GetComponent<MeshFilter>();
                        mr.enabled = !CanCombineChunkRenderer(mf, mr);
                    }
                }
            }
        }

        public void EnterWalkIn3D(bool instant = false)
        {
            if (Mode == CityViewMode.WalkIn3D && !instant) return;
            Mode = CityViewMode.WalkIn3D;
            BuildOrRefreshDirtyChunkBatches();
            SetEditableRenderersVisible(false);
            _batchRoot.gameObject.SetActive(true);
            _propsRoot.gameObject.SetActive(true);
            _npcRoot.gameObject.SetActive(true);
            _fxRoot.gameObject.SetActive(false);

            // Keep the selected quality budget when it is below the walk-in cap.
            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)
            {
                if (_savedShadowDist < 0f) _savedShadowDist = urp.shadowDistance;
                urp.shadowDistance = Mathf.Min(_savedShadowDist, WalkInShadowDistance);
            }

            if (_buildPaletteRoot != null) _buildPaletteRoot.SetActive(false);
            if (_buildMobileTools != null) _buildMobileTools.SetActive(false);
            if (_selectionBar != null) _selectionBar.SetActive(false);
            if (_walkOverlay != null) _walkOverlay.SetActive(true);
            _walkJoyInput = Vector2.zero;
            _walkLookDelta = Vector2.zero;
            _walkPinching = false;
            _tdTouchDown = false;
            _tdTouchDragging = false;
            _tdPinching = false;
            if (_modeToggleBtn != null) _modeToggleBtn.GetComponentInChildren<Text>().text = CanBuild ? "城建俯瞰" : "鸟瞰全城";

            _heroIsOnWall = false;
            _heroIsOnRamp = false;
            RegisterWalkInWallNavigation();

            if (_heroObj != null && !_heroSpawnPositioned)
            {
                ComputeWalkInSpawn(out Vector3 sPos, out Quaternion sRot);
                _heroObj.transform.SetPositionAndRotation(sPos, sRot);
                _heroSpawnPositioned = true;
            }
            if (_heroObj != null)
            {
                _heroObj.SetActive(true);
                RefreshHeroAppearance();
                if (_heroAppearance != null) _heroAppearance.EnsureIdlePose();
                _heroAnimState = ResolveHeroAnimState(moving: false, sprinting: false);
                if (_heroAnim != null && _heroAnim.runtimeAnimatorController != null && _heroAnim.HasState(0, Animator.StringToHash(_heroAnimState)))
                {
                    _heroAnim.Play(_heroAnimState, 0, 0f);
                    _heroAnim.Update(0.05f);
                }
            }

            // Camera sits BEHIND the hero facing North (+Z) down the main stone avenue into the city!
            _walkYaw = 0f;
            _walkPitch = 16f;
            _walkDist = 6.2f;
            Vector3 heroPos = _heroObj != null ? _heroObj.transform.position : new Vector3(0f, 0f, -12f);
            Vector3 pivot = heroPos + Vector3.up * 1.45f;
            Quaternion orbitRot = Quaternion.Euler(_walkPitch, _walkYaw, 0f);
            Vector3 desiredCamPos = pivot - (orbitRot * Vector3.forward) * _walkDist;
            Vector3 targetCamPos = ComputeClippedCameraPos(pivot, desiredCamPos);
            Quaternion targetCamRot = Quaternion.LookRotation(pivot - targetCamPos);

            if (instant)
            {
                _swoopTimer = -1f;
                if (cityCamera != null) { cityCamera.transform.SetPositionAndRotation(targetCamPos, targetCamRot); }
            }
            else if (cityCamera != null)
            {
                _swoopTimer = 0f;
                _swoopStartPos = cityCamera.transform.position;
                _swoopStartRot = cityCamera.transform.rotation;
                _swoopEndPos = targetCamPos;
                _swoopEndRot = targetCamRot;
            }
            UpdateStreamingNpcs(heroPos);
        }

        public void EnterTopDownBuild(bool instant = false)
        {
            if (Mode == CityViewMode.BuildTopDown && !instant) return;
            Mode = CityViewMode.BuildTopDown;
            // Reversible: simply hide batch objects and restore editable MeshRenderers!
            _batchRoot.gameObject.SetActive(false);
            SetEditableRenderersVisible(true);
            _propsRoot.gameObject.SetActive(true);
            _npcRoot.gameObject.SetActive(false);
            _fxRoot.gameObject.SetActive(true);
            if (_heroObj != null) _heroObj.SetActive(false);

            RestoreShadowDistance();
            if (_buildPaletteRoot != null) _buildPaletteRoot.SetActive(CanBuild);
            if (_buildMobileTools != null) _buildMobileTools.SetActive(true);
            if (_walkOverlay != null) _walkOverlay.SetActive(false);
            _walkJoyInput = Vector2.zero;
            _walkLookDelta = Vector2.zero;
            _walkPinching = false;
            if (_modeToggleBtn != null) _modeToggleBtn.GetComponentInChildren<Text>().text = "3D 巡城";
            if (CanBuild && !IsCampaignCity) UpdateSiegePrediction();
            else
            {
                if (_ghostObj != null) _ghostObj.SetActive(false);
                if (_siegeLine != null) _siegeLine.positionCount = 0;
            }
            ApplyBuildCamera(instant);
        }

        private void RestoreShadowDistance()
        {
            if (_savedShadowDist >= 0f && GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)
            {
                urp.shadowDistance = _savedShadowDist;
                _savedShadowDist = -1f;
            }
        }

        private void Update()
        {
            if (_toastTimer > 0f)
            {
                _toastTimer -= Time.unscaledDeltaTime;
                if (_toastTimer <= 0f)
                {
                    if (_toastText != null) _toastText.text = "";
                    if (_toastGo != null) _toastGo.SetActive(false);
                }
            }

            if (_dialogue != null && _dialogue.IsOpen)
            {
                _dialogue.Tick(Time.unscaledDeltaTime);
                return;
            }

            var kb = Keyboard.current;
            if (kb != null && kb.escapeKey.wasPressedThisFrame)
            {
                if (_templateModal != null && _templateModal.activeSelf) { _templateModal.SetActive(false); return; }
                if (_audioPanel != null && _audioPanel.IsOpen) { _audioPanel.Close(); return; }
                if (_townPanel != null && _townPanel.IsOpen) { _townPanel.Close(); return; }
                if (Mode == CityViewMode.WalkIn3D) { EnterTopDownBuild(false); return; }
                LeaveCity();
                return;
            }

            if (IsModalOpen)
            {
                if (Mode == CityViewMode.BuildTopDown) ApplyBuildCamera(instant: false);
                return;
            }

            if (_swoopTimer >= 0f && cityCamera != null)
            {
                _swoopTimer += Time.unscaledDeltaTime;
                float u = Mathf.Clamp01(_swoopTimer / SwoopDuration);
                float ease = u * u * (3f - 2f * u);
                cityCamera.transform.position = Vector3.Lerp(_swoopStartPos, _swoopEndPos, ease);
                cityCamera.transform.rotation = Quaternion.Slerp(_swoopStartRot, _swoopEndRot, ease);
                if (u >= 1f) _swoopTimer = -1f;
                return;
            }

            if (Mode == CityViewMode.BuildTopDown)
            {
                UpdateTopDownInput();
                ApplyBuildCamera(instant: false);
            }
            else
            {
                UpdateWalkInInput();
                UpdateStreamingNpcs(_heroObj != null ? _heroObj.transform.position : Vector3.zero);
            }
        }

        private void UpdateTopDownInput()
        {
            if (_dialogue != null && _dialogue.IsOpen)
            {
                _dialogue.Tick(Time.unscaledDeltaTime);
                return;
            }

            var kb = Keyboard.current;
            var mouse = Mouse.current;
            var touch = Touchscreen.current;
            float dt = Time.unscaledDeltaTime;
            float panSpeed = Mathf.Lerp(18f, 72f, Mathf.InverseLerp(18f, 168f, _camZoom));
            Vector3 camFwd = Quaternion.Euler(0f, _camYaw, 0f) * Vector3.forward;
            Vector3 camRgt = Quaternion.Euler(0f, _camYaw, 0f) * Vector3.right;

            if (kb != null)
            {
                if (kb.wKey.isPressed) _camFocus += camFwd * (panSpeed * dt);
                if (kb.sKey.isPressed) _camFocus -= camFwd * (panSpeed * dt);
                if (kb.dKey.isPressed) _camFocus += camRgt * (panSpeed * dt);
                if (kb.aKey.isPressed) _camFocus -= camRgt * (panSpeed * dt);
                if (kb.rKey.wasPressedThisFrame) _selectedRotSteps = (_selectedRotSteps + 1) % 4;
                if (kb.qKey.isPressed) _camYaw -= 60f * dt;
                if (kb.eKey.isPressed) _camYaw += 60f * dt;
            }

            // Mobile touch controls for top-down city view: 2-finger pinch zoom, 1-finger drag pan, short tap to select/build!
            bool handledTouch = false;
            if (touch != null)
            {
                var t0 = touch.touches[0];
                var t1 = touch.touches[1];
                bool a0 = t0.press.isPressed;
                bool a1 = t1.press.isPressed;
                if (a0 && a1)
                {
                    handledTouch = true;
                    float dist = Vector2.Distance(t0.position.ReadValue(), t1.position.ReadValue());
                    if (_tdPinching && _tdLastPinchDist > 8f)
                    {
                        float delta = dist - _tdLastPinchDist;
                        _camZoom = Mathf.Clamp(_camZoom - delta * 0.16f, 18f, 168f);
                    }
                    _tdPinching = true;
                    _tdLastPinchDist = dist;
                    _tdTouchDown = false;
                    _tdTouchDragging = false;
                }
                else
                {
                    _tdPinching = false;
                    if (t0.press.wasPressedThisFrame)
                    {
                        bool overUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject(t0.touchId.ReadValue());
                        if (!overUi)
                        {
                            _tdTouchDown = true;
                            _tdTouchDragging = false;
                            _tdTouchStart = _tdTouchLast = t0.position.ReadValue();
                            handledTouch = true;
                        }
                    }
                    else if (a0 && _tdTouchDown)
                    {
                        handledTouch = true;
                        Vector2 cur = t0.position.ReadValue();
                        if (!_tdTouchDragging && Vector2.Distance(cur, _tdTouchStart) > 14f)
                            _tdTouchDragging = true;
                        if (_tdTouchDragging)
                        {
                            Vector2 d = cur - _tdTouchLast;
                            float panPerPx = Mathf.Lerp(0.035f, 0.16f, Mathf.InverseLerp(18f, 168f, _camZoom));
                            _camFocus -= (camRgt * d.x + camFwd * d.y) * panPerPx;
                        }
                        _tdTouchLast = cur;
                    }
                    else if (t0.press.wasReleasedThisFrame && _tdTouchDown)
                    {
                        handledTouch = true;
                        if (!_tdTouchDragging && cityCamera != null && CanBuild)
                        {
                            Ray ray = cityCamera.ScreenPointToRay(t0.position.ReadValue());
                            var plane = new Plane(Vector3.up, Vector3.zero);
                            if (plane.Raycast(ray, out float enter))
                            {
                                Vector2Int cell = CityLayoutState.WorldToCell(ray.GetPoint(enter));
                                UpdateHoverGhost(cell);
                                var def = ResolveDef(_selectedToolDefId);
                                bool wallTool = def != null && def.isWall;
                                var existing = Layout.FindAtCell(cell.x, cell.y, ResolveDef);
                                if (existing != null && !wallTool) SelectBuilding(existing.uid);
                                else if (def != null) TryPlaceAt(def, cell.x, cell.y);
                            }
                        }
                        _tdTouchDown = false;
                        _tdTouchDragging = false;
                    }
                }
            }

            if (!handledTouch && mouse != null && (EventSystem.current == null || !EventSystem.current.IsPointerOverGameObject()))
            {
                float scroll = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(scroll) > 0.01f)
                    _camZoom = Mathf.Clamp(_camZoom - scroll * 0.085f, 18f, 168f);

                if (cityCamera != null && CanBuild)
                {
                    Ray ray = cityCamera.ScreenPointToRay(mouse.position.ReadValue());
                    var plane = new Plane(Vector3.up, Vector3.zero);
                    if (plane.Raycast(ray, out float enter))
                    {
                        Vector3 hit = ray.GetPoint(enter);
                        Vector2Int cell = CityLayoutState.WorldToCell(hit);
                        UpdateHoverGhost(cell);

                        var def = ResolveDef(_selectedToolDefId);
                        bool wallDrag = def != null && def.isWall;
                        if (mouse.leftButton.wasPressedThisFrame)
                        {
                            var existing = Layout.FindAtCell(cell.x, cell.y, ResolveDef);
                            if (existing != null && !wallDrag)
                            {
                                SelectBuilding(existing.uid);
                            }
                            else if (def != null)
                            {
                                TryPlaceAt(def, cell.x, cell.y);
                                if (wallDrag) _isDraggingWall = true;
                            }
                        }
                        else if (mouse.leftButton.isPressed && _isDraggingWall && wallDrag && cell != _lastHoverCell)
                        {
                            TryPlaceAt(def, cell.x, cell.y);
                        }
                        if (mouse.leftButton.wasReleasedThisFrame) _isDraggingWall = false;
                        _lastHoverCell = cell;
                    }
                }
            }

            float maxPan = CityLayoutState.TierHalfCells(Layout.Summary.cityTier) * CityBuildingCatalog.CellSize;
            _camFocus.x = Mathf.Clamp(_camFocus.x, -maxPan, maxPan);
            _camFocus.z = Mathf.Clamp(_camFocus.z, -maxPan, maxPan);
        }

        private void UpdateHoverGhost(Vector2Int cell)
        {
            var def = ResolveDef(_selectedToolDefId);
            if (def == null) { _ghostObj.SetActive(false); return; }

            var reason = Layout.CanPlace(def, cell.x, cell.y, _selectedRotSteps, ResolveDef);
            Vector2Int fp = def.GetRotatedFootprint(_selectedRotSteps);
            Vector3 center = new Vector3(
                (cell.x + fp.x * 0.5f) * CityBuildingCatalog.CellSize,
                0.25f,
                (cell.y + fp.y * 0.5f) * CityBuildingCatalog.CellSize);
            _ghostObj.SetActive(true);
            _ghostObj.transform.position = center;
            _ghostObj.transform.localScale = new Vector3(fp.x * CityBuildingCatalog.CellSize, 0.5f, fp.y * CityBuildingCatalog.CellSize);
            if (_ghostMat.HasProperty("_BaseColor"))
                _ghostMat.SetColor("_BaseColor", reason == PlacementRejectReason.None
                    ? new Color(0.20f, 0.90f, 0.36f, 0.48f)
                    : new Color(0.95f, 0.22f, 0.18f, 0.52f));

            if (def.isDefenseTower) ShowRangeRing(center, def.attackRange, def.blindRadius);
            else if (_selectedUid < 0) _rangeRingObj.SetActive(false);

            // Debounced siege path preview (only recomputes when coord/rotation/id changes!)
            if (RoadPlanner.ShouldRecomputePreview(def.id, cell.x, cell.y, _selectedRotSteps))
            {
                UpdateSiegePrediction();
            }
        }

        public void ShowRangeRing(Vector3 worldCenter, float range, float blindRadius)
        {
            if (_rangeRingObj == null || range <= 0.1f) return;
            _rangeRingObj.SetActive(true);
            _rangeRingObj.transform.position = new Vector3(worldCenter.x, 0.14f, worldCenter.z);
            float d = range * 2f;
            _rangeRingObj.transform.localScale = new Vector3(d, d, 1f);
            _rangeRingMat.SetFloat("_BlindRatio", Mathf.Clamp01(blindRadius / Mathf.Max(0.1f, range)));
        }

        public void UpdateSiegePrediction()
        {
            if (_siegeLine == null) return;
            int half = CityLayoutState.TierHalfCells(Layout.Summary.cityTier);
            int len = RoadPlanner.PredictSiegePath(0, -half, 0, -3, Layout.Summary.cityTier, _siegePathScratch, out _, out _);
            _siegeLine.positionCount = len;
            for (int i = 0; i < len; i++)
            {
                var p = CityLayoutState.CellToWorldCenter(_siegePathScratch[i].x, _siegePathScratch[i].y);
                p.y = 0.22f;
                _siegeLine.SetPosition(i, p);
            }
        }

        private void TryPlaceAt(CityBuildingDef def, int gx, int gz)
        {
            if (!CanBuild) { Toast("仅主角打下或拥有的领地可建造"); return; }
            var reason = Layout.CanPlace(def, gx, gz, _selectedRotSteps, ResolveDef);
            if (reason != PlacementRejectReason.None)
            {
                Toast($"无法放置：{reason}");
                return;
            }
            var rec = Layout.Place(def, gx, gz, _selectedRotSteps, ResolveDef, BuildingState.Intact, 1, checkRules: false);
            if (rec == null) return;
            SpawnBuildingVisual(rec);
            if (def.isWall) RefreshNeighborWalls(gx, gz);
            RebuildRoadsAndProps();
            UpdateSiegePrediction();
            CityEconomySystem.Recalculate(Layout, ResolveDef);
            RefreshStatusText();
            SaveIfCampaign();
        }

        private void RefreshNeighborWalls(int x, int z)
        {
            Vector2Int[] dirs = { Vector2Int.up, Vector2Int.right, Vector2Int.down, Vector2Int.left };
            for (int i = 0; i < dirs.Length; i++)
            {
                var nb = Layout.FindAtCell(x + dirs[i].x, z + dirs[i].y, ResolveDef);
                if (nb == null) continue;
                var nd = ResolveDef(nb.buildingDefId);
                if (nd == null || !nd.isWall) continue;
                if (_buildingObjects.TryGetValue(nb.uid, out var old) && old != null) Destroy(old);
                SpawnBuildingVisual(nb);
            }
        }

        private void SelectBuilding(int uid)
        {
            _selectedUid = uid;
            var rec = Layout.FindByUid(uid);
            if (rec == null) { _selectionBar?.SetActive(false); _rangeRingObj.SetActive(false); return; }
            var def = ResolveDef(rec.buildingDefId);
            if (_selectionBar != null) _selectionBar.SetActive(true);
            if (_selectionLabel != null)
                _selectionLabel.text = $"{def?.displayName ?? rec.buildingDefId}  Lv.{rec.level}  [{rec.state}]";

            if (def != null && def.isDefenseTower && _buildingObjects.TryGetValue(uid, out var go))
                ShowRangeRing(go.transform.position, def.attackRange, def.blindRadius);
            else
                _rangeRingObj.SetActive(false);
        }

        private void ApplyBuildCamera(bool instant)
        {
            if (cityCamera == null) return;
            // Skyline-style zoom-linked pitch: far 168m -> 66 deg, near 18m -> 32 deg!
            // Keep linear fog pushed past camera zoom so high Tier-3 top-down view stays razor sharp!
            float t = Mathf.InverseLerp(18f, 168f, _camZoom);
            float pitchDeg = Mathf.Lerp(32f, 66f, t);
            Quaternion rot = Quaternion.Euler(pitchDeg, _camYaw, 0f);
            Vector3 desiredPos = _camFocus - (rot * Vector3.forward) * _camZoom;
            float k = instant ? 1f : Mathf.Min(1f, Time.unscaledDeltaTime * 9f);
            cityCamera.transform.position = Vector3.Lerp(cityCamera.transform.position, desiredPos, k);
            cityCamera.transform.rotation = Quaternion.Slerp(cityCamera.transform.rotation, rot, k);
            if (RenderSettings.fog)
            {
                RenderSettings.fogStartDistance = Mathf.Max(CityLightingPreset.FogStartDistance, _camZoom * 0.85f);
                RenderSettings.fogEndDistance = Mathf.Max(CityLightingPreset.FogEndDistance, _camZoom * 2.20f);
            }
        }

        private void UpdateWalkInInput()
        {
            if (_heroObj == null) return;
            if (_dialogue != null && _dialogue.IsOpen)
            {
                _dialogue.Tick(Time.unscaledDeltaTime);
                return;
            }

            var kb = Keyboard.current;
            var mouse = Mouse.current;
            var touch = Touchscreen.current;
            float dt = Time.unscaledDeltaTime;

            // 1. Mobile right-zone touch drag look + 2-finger pinch zoom
            if (_walkLookDelta.sqrMagnitude > 0.0001f)
            {
                _walkYaw += _walkLookDelta.x * 0.24f;
                _walkPitch = Mathf.Clamp(_walkPitch - _walkLookDelta.y * 0.18f, 6f, 55f);
                _walkLookDelta = Vector2.zero;
            }
            if (touch != null)
            {
                var t0 = touch.touches[0];
                var t1 = touch.touches[1];
                if (t0.press.isPressed && t1.press.isPressed && _walkJoyInput.sqrMagnitude < 0.01f)
                {
                    float dist = Vector2.Distance(t0.position.ReadValue(), t1.position.ReadValue());
                    if (_walkPinching && _walkLastPinchDist > 8f)
                    {
                        float delta = dist - _walkLastPinchDist;
                        _walkDist = Mathf.Clamp(_walkDist - delta * 0.016f, 3.2f, 14.0f);
                    }
                    _walkPinching = true;
                    _walkLastPinchDist = dist;
                }
                else
                {
                    _walkPinching = false;
                }
            }

            // 2. Desktop mouse orbit & scroll zoom (still works seamlessly alongside mobile controls)
            bool overUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
            if (mouse != null && !overUi)
            {
                if (mouse.rightButton.isPressed || mouse.leftButton.isPressed || mouse.middleButton.isPressed)
                {
                    Vector2 delta = mouse.delta.ReadValue();
                    _walkYaw += delta.x * 0.24f;
                    _walkPitch = Mathf.Clamp(_walkPitch - delta.y * 0.18f, 6f, 55f);
                }
                float scroll = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(scroll) > 0.01f)
                    _walkDist = Mathf.Clamp(_walkDist - scroll * 0.012f, 3.2f, 14.0f);
            }
            if (kb != null)
            {
                if (kb.qKey.isPressed) _walkYaw -= 90f * dt;
                if (kb.eKey.isPressed) _walkYaw += 90f * dt;
                if (kb.fKey.wasPressedThisFrame && _nearestNpcIndex >= 0)
                {
                    InteractWithNearestNpc();
                    return;
                }
            }

            // 3. Combined movement from mobile virtual joystick + PC WASD
            Quaternion yawRot = Quaternion.Euler(0f, _walkYaw, 0f);
            Vector3 fwd = yawRot * Vector3.forward;
            Vector3 rgt = yawRot * Vector3.right;
            Vector2 move2 = _walkJoyInput;
            if (kb != null)
            {
                if (kb.wKey.isPressed) move2.y += 1f;
                if (kb.sKey.isPressed) move2.y -= 1f;
                if (kb.dKey.isPressed) move2.x += 1f;
                if (kb.aKey.isPressed) move2.x -= 1f;
            }
            float mag = Mathf.Clamp01(move2.magnitude);
            bool moving = mag > 0.08f;
            bool sprinting = _walkSprint || (kb != null && kb.leftShiftKey.isPressed);
            if (moving)
            {
                Vector2 dir2 = move2 / Mathf.Max(0.001f, move2.magnitude);
                Vector3 move = (rgt * dir2.x + fwd * dir2.y).normalized;
                float moveSpeed = (sprinting ? 9.2f : 6.2f) * Mathf.Lerp(0.45f, 1f, mag);
                Vector3 nextPos = _heroObj.transform.position + move * (moveSpeed * dt);
                bool onWallOrRamp = BattleTerrainHeight.TryStepWallNavigation(ref nextPos, 0.55f, isMounted: false, ref _heroIsOnWall, ref _heroIsOnRamp);
                BattleTerrainHeight.ConstrainObstacles(ref nextPos, 0.55f, isAttacker: false, onWallOrRamp: onWallOrRamp);
                if (onWallOrRamp)
                    onWallOrRamp = BattleTerrainHeight.TryStepWallNavigation(ref nextPos, 0.55f, isMounted: false, ref _heroIsOnWall, ref _heroIsOnRamp);
                if (!onWallOrRamp) nextPos.y = 0f;
                _heroObj.transform.position = nextPos;
                _heroObj.transform.rotation = Quaternion.Slerp(_heroObj.transform.rotation, Quaternion.LookRotation(move), 12f * dt);
            }
            if (_heroAnim != null && _heroAnim.runtimeAnimatorController != null)
            {
                string want = ResolveHeroAnimState(moving, sprinting);
                if (_heroAnimState != want && _heroAnim.HasState(0, Animator.StringToHash(want)))
                {
                    _heroAnimState = want;
                    _heroAnim.CrossFadeInFixedTime(want, 0.14f, 0);
                }
            }
            if (cityCamera != null)
            {
                Vector3 pivot = _heroObj.transform.position + Vector3.up * 1.45f;
                Quaternion orbitRot = Quaternion.Euler(_walkPitch, _walkYaw, 0f);
                Vector3 desired = pivot - (orbitRot * Vector3.forward) * _walkDist;
                Vector3 target = ComputeClippedCameraPos(pivot, desired);
                cityCamera.transform.position = Vector3.Lerp(cityCamera.transform.position, target, Mathf.Min(1f, dt * 16f));
                cityCamera.transform.LookAt(pivot);
            }
        }

        private string ResolveHeroAnimState(bool moving, bool sprinting)
        {
            if (_heroAnim == null || _heroAnim.runtimeAnimatorController == null) return "idle";
            if (!moving)
            {
                // Prefer dignified upright standing idle over the wide-legged martial-arts crouch ("unarmed_idle")
                if (_heroAppearance != null)
                {
                    string candidate = _heroAppearance.GetIdleState();
                    if (!string.IsNullOrEmpty(candidate) && candidate != "unarmed_idle"
                        && _heroAnim.HasState(0, Animator.StringToHash(candidate)))
                        return candidate;
                }
                foreach (string s in new[] { "solo_idle", "blade_idle", "idle" })
                    if (_heroAnim.HasState(0, Animator.StringToHash(s))) return s;
                return "idle";
            }
            if (_heroAppearance != null)
            {
                string candidate = sprinting ? _heroAppearance.GetRunState() : _heroAppearance.GetWalkState();
                if (!string.IsNullOrEmpty(candidate) && _heroAnim.HasState(0, Animator.StringToHash(candidate)))
                    return candidate;
            }
            if (sprinting && _heroAnim.HasState(0, Animator.StringToHash("charge"))) return "charge";
            return "walk";
        }

        /// <summary>
        /// Pulls the 3rd-person walk-in camera cleanly in front of city walls and buildings
        /// using analytic OBB ray-slab intersection so the camera never clips inside masonry!
        /// </summary>
        private Vector3 ComputeClippedCameraPos(Vector3 pivot, Vector3 desired)
        {
            Vector3 seg = desired - pivot;
            float dist = seg.magnitude;
            if (dist < 0.05f) return desired;
            float bestT = 1f;
            const float pad = 0.42f;

            void ClipAgainstList(List<WallBox> boxes, float boxTopY)
            {
                for (int i = 0; i < boxes.Count; i++)
                {
                    WallBox b = boxes[i];
                    // Skip clipping against lower walls when standing atop a 6m rampart
                    if (pivot.y > boxTopY + 0.4f && desired.y > boxTopY + 0.4f) continue;

                    float ox = pivot.x - b.Cx, oz = pivot.z - b.Cz;
                    float lox = ox * b.CosY - oz * b.SinY;
                    float loz = ox * b.SinY + oz * b.CosY;
                    float ldx = seg.x * b.CosY - seg.z * b.SinY;
                    float ldz = seg.x * b.SinY + seg.z * b.CosY;

                    float hx = b.HalfX + pad;
                    float hz = b.HalfZ + pad;

                    float tMin = 0f, tMax = bestT;
                    if (Mathf.Abs(ldx) < 1e-5f)
                    {
                        if (lox < -hx || lox > hx) continue;
                    }
                    else
                    {
                        float t1 = (-hx - lox) / ldx;
                        float t2 = (hx - lox) / ldx;
                        if (t1 > t2) (t1, t2) = (t2, t1);
                        tMin = Mathf.Max(tMin, t1);
                        tMax = Mathf.Min(tMax, t2);
                        if (tMin > tMax) continue;
                    }

                    if (Mathf.Abs(ldz) < 1e-5f)
                    {
                        if (loz < -hz || loz > hz) continue;
                    }
                    else
                    {
                        float t1 = (-hz - loz) / ldz;
                        float t2 = (hz - loz) / ldz;
                        if (t1 > t2) (t1, t2) = (t2, t1);
                        tMin = Mathf.Max(tMin, t1);
                        tMax = Mathf.Min(tMax, t2);
                        if (tMin > tMax) continue;
                    }

                    if (tMin > 0.05f && tMin < bestT)
                        bestT = tMin;
                }
            }

            ClipAgainstList(BattleTerrainHeight.WallBoxes, 6.2f);
            ClipAgainstList(BattleTerrainHeight.BuildingBoxes, 8.0f);

            float minT = Mathf.Min(1f, 1.65f / dist);
            float finalT = Mathf.Clamp(bestT, minT, 1f);
            Vector3 res = pivot + seg * finalT;
            if (res.y < 0.75f) res.y = 0.75f;
            return res;
        }

        private void UpdateStreamingNpcs(Vector3 heroPos)
        {
            float r2 = NpcWakeRadius * NpcWakeRadius;
            const float interactDist = 4.2f;
            float bestTalkD2 = interactDist * interactDist;
            int nearestIdx = -1;
            int awake = 0;
            float t = Time.unscaledTime;
            float dt = Time.unscaledDeltaTime;
            for (int i = 0; i < _npcs.Count; i++)
            {
                var n = _npcs[i];
                if (n.Go == null) continue;
                if (n.Dismissed)
                {
                    if (n.Go.activeSelf) n.Go.SetActive(false);
                    continue;
                }
                bool inside = (n.Anchor - heroPos).sqrMagnitude <= r2;
                if (n.Go.activeSelf != inside)
                {
                    n.Go.SetActive(inside);
                    if (inside && n.Anim && n.Anim.runtimeAnimatorController && n.Anim.HasState(0, Animator.StringToHash("idle")))
                    {
                        n.Anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                        n.AnimState = "idle";
                        n.Anim.Play("idle", 0, n.Phase / (Mathf.PI * 2f));
                        n.Anim.Update(0.05f);
                    }
                }
                if (inside)
                {
                    Vector3 cur = n.Go.transform.position;
                    Vector3 toHero = heroPos - cur;
                    toHero.y = 0f;
                    float heroD2 = toHero.sqrMagnitude;
                    if (heroD2 <= bestTalkD2)
                    {
                        bestTalkD2 = heroD2;
                        nearestIdx = i;
                    }

                    if (n.Stationary || heroD2 <= interactDist * interactDist)
                    {
                        Quaternion wantRot = (heroD2 <= 5.0f * 5.0f && heroD2 > 0.04f)
                            ? Quaternion.LookRotation(toHero.normalized, Vector3.up)
                            : n.RestRotation;
                        n.Go.transform.rotation = Quaternion.Slerp(n.Go.transform.rotation, wantRot, Mathf.Min(1f, dt * 8f));
                        if (n.Anim != null && n.Anim.runtimeAnimatorController != null && n.AnimState != "idle" && n.Anim.HasState(0, Animator.StringToHash("idle")))
                        {
                            n.AnimState = "idle";
                            n.Anim.CrossFadeInFixedTime("idle", 0.16f, 0);
                        }
                    }
                    else
                    {
                        float s = 0.5f + 0.5f * Mathf.Sin(t * 0.55f + n.Phase);
                        Vector3 next = Vector3.Lerp(n.Anchor, n.PatrolEnd, s);
                        Vector3 delta = next - cur;
                        delta.y = 0f;
                        float speed = dt > 0.0001f ? delta.magnitude / dt : 0f;
                        n.Go.transform.position = next;
                        if (delta.sqrMagnitude > 0.000001f)
                        {
                            Quaternion targetRot = Quaternion.LookRotation(delta.normalized);
                            n.Go.transform.rotation = Quaternion.Slerp(n.Go.transform.rotation, targetRot, Mathf.Min(1f, dt * 10f));
                        }
                        if (n.Anim != null && n.Anim.runtimeAnimatorController != null)
                        {
                            string want = speed > 0.15f ? "walk" : "idle";
                            if (n.AnimState != want && n.Anim.HasState(0, Animator.StringToHash(want)))
                            {
                                n.AnimState = want;
                                n.Anim.CrossFadeInFixedTime(want, 0.16f, 0);
                            }
                        }
                    }
                    _npcs[i] = n;
                    awake++;
                }
            }
            ActiveNpcCount = awake;
            _nearestNpcIndex = nearestIdx;

            if (_npcInteractBtn != null)
            {
                bool show = Mode == CityViewMode.WalkIn3D && nearestIdx >= 0 && !IsModalOpen;
                if (_npcInteractBtn.gameObject.activeSelf != show)
                    _npcInteractBtn.gameObject.SetActive(show);
                if (show && _npcInteractBtnText != null)
                {
                    var info = _npcs[nearestIdx].Info;
                    _npcInteractBtnText.text = info.Role == CityNpcRole.ClanRecruit
                        ? $"招募：{info.DisplayName}"
                        : $"交谈：{info.DisplayName}";
                }
            }
        }

        public bool InteractWithNearestNpc()
        {
            return _nearestNpcIndex >= 0 && InteractWithNpc(_nearestNpcIndex);
        }

        public bool InteractWithNpcRole(CityNpcRole role)
        {
            for (int i = 0; i < _npcs.Count; i++)
            {
                if (!_npcs[i].Dismissed && _npcs[i].Info.Role == role)
                    return InteractWithNpc(i);
            }
            return false;
        }

        public bool InteractWithNpc(int index)
        {
            if (index < 0 || index >= _npcs.Count || _dialogue == null) return false;
            var entry = _npcs[index];
            if (entry.Dismissed) return false;

            int capturedIdx = index;
            DialogueGraph graph = CityNpcDialogueFactory.Build(
                _runtime?.State,
                _cityData,
                Layout,
                entry.Info,
                tab => OpenTownTab(tab),
                hiredCompId =>
                {
                    if (capturedIdx >= 0 && capturedIdx < _npcs.Count)
                    {
                        var e = _npcs[capturedIdx];
                        e.Dismissed = true;
                        if (e.Go != null) e.Go.SetActive(false);
                        _npcs[capturedIdx] = e;
                        if (e.Info.Role == CityNpcRole.ClanRecruit && TavernRecruitCount > 0)
                            TavernRecruitCount--;
                    }
                    RefreshStatusText();
                    SaveIfCampaign();
                });
            if (graph == null) return false;

            _dialogue.Open(graph, new DialogueContext
            {
                State = _runtime?.State,
                OnStateChanged = () =>
                {
                    RefreshStatusText();
                    SaveIfCampaign();
                },
                OnToast = msg => Toast(msg),
                OnDialogueEnded = () =>
                {
                    RefreshStatusText();
                    SaveIfCampaign();
                }
            });
            return true;
        }

        private void SaveIfCampaign()
        {
            if (!s_labSandboxMode && _runtime?.State != null)
            {
                if (Application.isPlaying) CampaignSave.SaveAsync(_runtime.State).Forget();
                else CampaignSave.Save(_runtime.State, out _);
            }
            else if (s_labSandboxMode || _runtime?.State == null)
            {
                CitySandboxStorage.Save(Layout);
            }
        }

        private void Toast(string msg)
        {
            if (_toastText != null) _toastText.text = msg;
            if (_toastGo != null) _toastGo.SetActive(!string.IsNullOrEmpty(msg));
            _toastTimer = 2.4f;
        }

        private void RefreshStatusText()
        {
            if (_hudStatus == null || Layout?.Summary == null) return;
            var s = Layout.Summary;
            var a = s.attributes;
            var caps = CityEconomySystem.GetYieldCaps(s.cityTier);
            var m = CityEconomySystem.EvaluateMarketShelf(a.specialty + a.production * 0.5f, a.loyalty);
            string qLbl = m.HighestUnlocked switch
            {
                MarketQualityTier.Exquisite => "极品",
                MarketQualityTier.Masterwork => "名匠",
                MarketQualityTier.Fine => "精良",
                _ => "普通"
            };
            string tplTag = $"[{CityTemplateLibrary.GetTemplateDisplayName(s.templateId)}]";
            string ownerTag = IsCampaignCity ? (CanBuild ? "" : " [观光]") : "";
            _hudStatus.text = $"{_cityData?.name ?? "主城"}·{s.cityTier}级{tplTag}{ownerTag}  劳{s.laborUsed}/{s.laborCap}  粮{a.food:F0}/{caps.FoodCap:F0} 人{a.population:F0}/{caps.PopulationCap:F0} 产{a.production:F0}/{caps.ProductionCap:F0} 特{a.specialty:F0}/{caps.SpecialtyCap:F0}  {qLbl}";
        }

        private void BuildUi()
        {
            _skin = new UiSkin();
            _canvas = _skin.CreateCanvas("CityBuilderCanvas", out _safe, 18);

            RectTransform top = _skin.Box(_safe, "TopBar", UiSkin.Lacquer, UiSkin.Brass, 1.3f, true);
            UiSkin.AnchorRect((RectTransform)top.parent, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -8f), new Vector2(1240f, 44f));
            _hudStatus = _skin.Label(top, "", 12, UiSkin.Parchment, TextAnchor.MiddleLeft, true, false);
            UiSkin.SetOffsets(_hudStatus.rectTransform, 12f, 2f, CanBuild ? (IsCampaignCity ? 684f : 708f) : 344f, 2f);

            _modeToggleBtn = _skin.Btn(top, "3D 巡城", UiSkin.Jade, () =>
            {
                if (Mode == CityViewMode.BuildTopDown) EnterWalkIn3D(false);
                else EnterTopDownBuild(false);
            }, 13, UiSkin.Parchment, UiSkin.Brass);
            UiSkin.AnchorRect((RectTransform)_modeToggleBtn.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-10f, 0f), new Vector2(84f, 32f));

            float nextRightX = -100f;
            if (CanBuild)
            {
                Button repairBtn = _skin.Btn(top, "一键修复", UiSkin.GoldBtn, () =>
                {
                    int n = CityEconomySystem.RepairAll(Layout, ResolveDef);
                    if (n > 0) { CityEconomySystem.AdvanceProductionTick(Layout, ResolveDef, 1f); RebuildAllVisuals(); RefreshStatusText(); SaveIfCampaign(); Toast($"已将 {n} 座废墟/受损建筑加入修复队列"); }
                    else Toast("当前无受损或废墟建筑");
                }, 12);
                UiSkin.AnchorRect((RectTransform)repairBtn.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-100f, 0f), new Vector2(78f, 32f));

                Button tierBtn = _skin.Btn(top, "升阶城池", UiSkin.Cobalt, () =>
                {
                    if (Layout.Summary.cityTier >= 3) { Toast("已达最高 3 级双城墙"); return; }
                    Layout.UpgradeCityTier(Layout.Summary.cityTier + 1, ResolveDef);
                    CityEconomySystem.Recalculate(Layout, ResolveDef);
                    RebuildAllVisuals();
                    UpdateSiegePrediction();
                    RefreshStatusText();
                    SaveIfCampaign();
                    var capsNow = CityEconomySystem.GetYieldCaps(Layout.Summary.cityTier);
                    Toast($"已扩建至 {Layout.Summary.cityTier} 级城（产量上限提升：粮{capsNow.FoodCap:F0}/人{capsNow.PopulationCap:F0}/产{capsNow.ProductionCap:F0}/特{capsNow.SpecialtyCap:F0}）");
                }, 12);
                UiSkin.AnchorRect((RectTransform)tierBtn.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-184f, 0f), new Vector2(78f, 32f));

                Button autoBtn = _skin.Btn(top, "总督代建", UiSkin.Slate, () =>
                {
                    if (Layout.Summary.autoBuildPolicy == AutoBuildPolicy.None) Layout.Summary.autoBuildPolicy = AutoBuildPolicy.Balanced;
                    var p = CityEconomySystem.TryGovernorAutoBuild(Layout, ResolveDef, out _);
                    if (p != null) { SpawnBuildingVisual(p); RebuildRoadsAndProps(); RefreshStatusText(); SaveIfCampaign(); Toast($"总督按【{CityTemplateLibrary.GetTemplateDisplayName(Layout.Summary.templateId)}】施工：{ResolveDef(p.buildingDefId)?.displayName}"); }
                    else Toast("当前蓝图已建齐或暂无空闲劳力/空位");
                }, 12);
                UiSkin.AnchorRect((RectTransform)autoBtn.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-268f, 0f), new Vector2(78f, 32f));

                Button tplBtn = _skin.Btn(top, "城市模板", UiSkin.GoldBtn, OpenTemplateModal, 12, UiSkin.BrassBright, UiSkin.Brass);
                UiSkin.AnchorRect((RectTransform)tplBtn.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-352f, 0f), new Vector2(80f, 32f));
                nextRightX = -438f;
            }

            Button backBtn = _skin.Btn(top, IsCampaignCity ? "出城" : "返回", UiSkin.Crimson, LeaveCity, 12, UiSkin.BrassBright, UiSkin.BrassDim);
            UiSkin.AnchorRect((RectTransform)backBtn.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(nextRightX, 0f), new Vector2(62f, 32f));
            nextRightX -= 68f;

            if (IsCampaignCity)
            {
                Button audBtn = _skin.Btn(top, "音量", UiSkin.Slate, () =>
                {
                    if (_audioPanel == null) _audioPanel = new AudioSettingsPanel(_skin, _safe, SyncAudioButton);
                    _audioPanel.Toggle();
                }, 12);
                _audioBtnText = audBtn.GetComponentInChildren<Text>();
                UiSkin.AnchorRect((RectTransform)audBtn.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(nextRightX, 0f), new Vector2(54f, 32f));
                if (Application.isPlaying) SyncAudioButton();
                nextRightX -= 60f;

                Button sortieBtn = _skin.Btn(top, "出征剿匪", UiSkin.SealRed, () =>
                {
                    _runtime.PursueOnExit = true;
                    _runtime.PendingOrderRouteCityId = "";
                    LeaveCity();
                }, 12, UiSkin.BrassBright, UiSkin.Brass);
                sortieBtn.interactable = CampaignRules.NearestBandit(_runtime.State, _cityData.x, _cityData.y) != null;
                UiSkin.AnchorRect((RectTransform)sortieBtn.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(nextRightX, 0f), new Vector2(78f, 32f));

                // Left quick-service strip anchored at top-left so bottom-left stays completely clear for mobile 3D joystick!
                RectTransform svcBox = _skin.Box(_safe, "CityServiceRail", new Color(0.068f, 0.060f, 0.052f, 0.90f), UiSkin.BrassDim, 1.2f, true);
                RectTransform svcOuter = (RectTransform)svcBox.parent;
                UiSkin.AnchorRect(svcOuter, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(12f, -62f), new Vector2(96f, 336f));
                var vlg = svcBox.gameObject.AddComponent<VerticalLayoutGroup>();
                vlg.padding = new RectOffset(6, 6, 8, 8);
                vlg.spacing = 6f;
                vlg.childControlWidth = true;
                vlg.childControlHeight = true;
                vlg.childForceExpandWidth = true;
                vlg.childForceExpandHeight = true;
                (string label, TownTab tab, Color col)[] railItems =
                {
                    ("西市贸易", TownTab.Market, UiSkin.GoldBtn),
                    ("军营募兵", TownTab.Barracks, UiSkin.Jade),
                    ("会馆商路", TownTab.Shipments, UiSkin.Cobalt),
                    ("客舍休整", TownTab.Inn, UiSkin.LacquerCard),
                    ("府衙政务", TownTab.Hall, UiSkin.LacquerCard),
                    ("马厩战马", TownTab.Horses, UiSkin.LacquerCard),
                    ("铁匠铺", TownTab.Smith, UiSkin.LacquerCard),
                    ("行囊披挂", TownTab.Pack, UiSkin.Slate),
                };
                for (int i = 0; i < railItems.Length; i++)
                {
                    var item = railItems[i];
                    _skin.Btn(svcBox, item.label, item.col, () => OpenTownTab(item.tab), 12, item.col == UiSkin.GoldBtn ? UiSkin.BrassBright : UiSkin.Parchment, UiSkin.BrassDim);
                }
            }
            else
            {
                Button attackBtn = _skin.Btn(top, "攻打此城", UiSkin.SealRed, () =>
                {
                    CitySandboxStorage.Save(Layout);
                    var plan = LabPlan.Load() ?? new LabPlan();
                    plan.map = BattleFieldKind.Siege;
                    plan.citySiegeSim = true;
                    if (plan.TotalAllies == 0) plan.blue = Roster.Create(30, 6, 14);
                    if (plan.TotalEnemies == 0) plan.red = Roster.Create(34, 4, 14);
                    plan.Launch();
                }, 12, UiSkin.Parchment, UiSkin.Brass);
                UiSkin.AnchorRect((RectTransform)attackBtn.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(nextRightX, 0f), new Vector2(78f, 32f));
                nextRightX -= 84f;

                Button resetBtn = _skin.Btn(top, "重置示例", UiSkin.Slate, () =>
                {
                    CitySandboxStorage.Clear();
                    Layout = CitySandboxStorage.LoadOrCreateDefault(ResolveDef);
                    RebuildAllVisuals();
                    UpdateSiegePrediction();
                    RefreshStatusText();
                    Toast("已重置为 3级双城墙皇城（含投石机/弩炮/箭塔/拒马/园林装饰）");
                }, 12);
                UiSkin.AnchorRect((RectTransform)resetBtn.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(nextRightX, 0f), new Vector2(76f, 32f));
            }

            // Bottom build palette with active selection highlight!
            var palGo = new GameObject("BuildPalette");
            palGo.transform.SetParent(_safe, false);
            _buildPaletteRoot = palGo;
            var palRt = palGo.AddComponent<RectTransform>();
            UiSkin.AnchorRect(palRt, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 10f), new Vector2(1260f, 46f));
            var hlg = palGo.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 3f; hlg.childControlWidth = true; hlg.childControlHeight = true; hlg.childForceExpandWidth = true;
            _paletteButtons.Clear();
            palGo.SetActive(CanBuild);
            string[] quickIds = { "house_res", "market_stall", "tavern_inn", "farm_field", "mill_wind", "granary_barn", "workshop_smith", "stable_ranch", "barracks_camp", "wall_stone", "gate_main", "wall_stairs", "tower_arrow", "tower_ballista_wall", "tower_catapult", "barricade_spike", "deco_tree", "deco_bush", "deco_rock", "deco_well" };
            for (int i = 0; i < quickIds.Length; i++)
            {
                var def = ResolveDef(quickIds[i]);
                if (def == null) continue;
                string cid = def.id;
                var btn = _skin.Btn(palRt, def.displayName, cid == _selectedToolDefId ? UiSkin.GoldBtn : UiSkin.LacquerCard, () =>
                {
                    _selectedToolDefId = cid;
                    _selectedUid = -1;
                    _selectionBar?.SetActive(false);
                    RefreshPaletteHighlight();
                    Toast($"已选择：{def.displayName}（R旋转，左键放置）");
                }, 11);
                _paletteButtons[cid] = btn;
            }

            // Selected building action bar
            _selectionBar = new GameObject("SelectionBar");
            _selectionBar.transform.SetParent(_safe, false);
            var sRt = _selectionBar.AddComponent<RectTransform>();
            UiSkin.AnchorRect(sRt, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 64f), new Vector2(700f, 38f));
            var sBox = _skin.Box(sRt, "SBox", UiSkin.Lacquer, UiSkin.Brass, 1f, true);
            UiSkin.Stretch(sBox);
            _selectionLabel = _skin.Label(sBox, "", 13, UiSkin.BrassBright, TextAnchor.MiddleLeft, true, false);
            UiSkin.SetOffsets(_selectionLabel.rectTransform, 10f, 2f, 430f, 2f);
            UiSkin.AnchorRect((RectTransform)_skin.Btn(sBox, "升城门", UiSkin.Jade, () => { if (Layout.UpgradeWallInPlace(_selectedUid, "gate_main", ResolveDef)) { RebuildAllVisuals(); UpdateSiegePrediction(); SaveIfCampaign(); } else Toast("仅直城墙可升城门"); }, 12).transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-346f, 0f), new Vector2(64f, 28f));
            UiSkin.AnchorRect((RectTransform)_skin.Btn(sBox, "升箭塔", UiSkin.Cobalt, () => { if (Layout.UpgradeWallInPlace(_selectedUid, "tower_arrow", ResolveDef)) { RebuildAllVisuals(); UpdateSiegePrediction(); SaveIfCampaign(); } else Toast("需选中城墙段"); }, 12).transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-276f, 0f), new Vector2(64f, 28f));
            UiSkin.AnchorRect((RectTransform)_skin.Btn(sBox, "升床弩", UiSkin.Slate, () => { if (Layout.UpgradeWallInPlace(_selectedUid, "tower_ballista_wall", ResolveDef)) { RebuildAllVisuals(); UpdateSiegePrediction(); SaveIfCampaign(); } else Toast("需选中城墙段"); }, 12).transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-206f, 0f), new Vector2(64f, 28f));
            UiSkin.AnchorRect((RectTransform)_skin.Btn(sBox, "升投石机", UiSkin.GoldBtn, () => { if (Layout.UpgradeWallInPlace(_selectedUid, "tower_catapult", ResolveDef)) { RebuildAllVisuals(); UpdateSiegePrediction(); SaveIfCampaign(); } else Toast("需选中城墙段"); }, 12).transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-124f, 0f), new Vector2(78f, 28f));
            UiSkin.AnchorRect((RectTransform)_skin.Btn(sBox, "拆除", UiSkin.Crimson, () => { if (Layout.Remove(_selectedUid)) { _selectedUid = -1; _selectionBar.SetActive(false); RebuildAllVisuals(); UpdateSiegePrediction(); RefreshStatusText(); SaveIfCampaign(); } }, 12).transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-50f, 0f), new Vector2(60f, 28f));
            _selectionBar.SetActive(false);

            // Right-side mobile helper strip for Top-Down view (Rotate 90° / Yaw Left-Right / Zoom +/-)
            RectTransform mToolsBox = _skin.Box(_safe, "BuildMobileTools", new Color(0.068f, 0.060f, 0.052f, 0.86f), UiSkin.BrassDim, 1.1f, true);
            _buildMobileTools = mToolsBox.parent.gameObject;
            UiSkin.AnchorRect((RectTransform)_buildMobileTools.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-12f, 20f), new Vector2(72f, CanBuild ? 212f : 170f));
            var mVlg = mToolsBox.gameObject.AddComponent<VerticalLayoutGroup>();
            mVlg.padding = new RectOffset(5, 5, 6, 6);
            mVlg.spacing = 5f;
            mVlg.childControlWidth = true; mVlg.childControlHeight = true;
            mVlg.childForceExpandWidth = true; mVlg.childForceExpandHeight = true;
            if (CanBuild)
            {
                _skin.Btn(mToolsBox, "旋转", UiSkin.GoldBtn, () =>
                {
                    _selectedRotSteps = (_selectedRotSteps + 1) % 4;
                    Toast($"建筑朝向已旋转至 {_selectedRotSteps * 90}°");
                }, 12, UiSkin.BrassBright, UiSkin.Brass);
            }
            _skin.Btn(mToolsBox, "左转", UiSkin.LacquerCard, () => _camYaw -= 30f, 12);
            _skin.Btn(mToolsBox, "右转", UiSkin.LacquerCard, () => _camYaw += 30f, 12);
            _skin.Btn(mToolsBox, "拉近", UiSkin.Cobalt, () => _camZoom = Mathf.Clamp(_camZoom * 0.78f, 18f, 168f), 12);
            _skin.Btn(mToolsBox, "拉远", UiSkin.Cobalt, () => _camZoom = Mathf.Clamp(_camZoom * 1.28f, 18f, 168f), 12);

            // Full mobile-adapted 3D Walk-In overlay (virtual joystick + right-side look pad + sprint + zoom +/-)
            BuildWalkInMobileOverlay();

            RectTransform toastBox = _skin.Box(_safe, "CityToast", new Color(0.062f, 0.054f, 0.046f, 0.88f), UiSkin.BrassDim, 1.1f, false);
            _toastGo = toastBox.parent.gameObject;
            UiSkin.AnchorRect((RectTransform)_toastGo.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -56f), new Vector2(560f, 30f));
            _toastText = _skin.Label(toastBox, "", 13, UiSkin.Parchment, TextAnchor.MiddleCenter, true, false);
            UiSkin.Stretch(_toastText.rectTransform, 10f, 2f);
            if (CanBuild && !IsCampaignCity)
            {
                _toastText.text = "点选建造 · 拖动平移 · 双指/滚轮缩放 · 右侧按钮旋转视角";
                _toastTimer = 4.5f;
            }
            else
            {
                _toastGo.SetActive(false);
            }

            _dialogue = new DialogueTheaterView(_skin, _safe);
            if (IsCampaignCity)
            {
                _townPanel = new TownPanelController(
                    _skin,
                    _safe,
                    () =>
                    {
                        RefreshHeroAppearance();
                        RefreshStatusText();
                        ApplyCityAudio();
                        SaveIfCampaign();
                    },
                    cityId =>
                    {
                        _runtime.PendingOrderRouteCityId = cityId;
                        LeaveCity();
                    },
                    RefreshStatusText);
                _townPanel.OnOpenLordDialogue = lord =>
                {
                    if (lord == null || _runtime?.State == null || _dialogue == null) return;
                    DialogueGraph graph = LordDialogueFactory.BuildForLord(_runtime.State, lord, allowChaseOption: false);
                    if (graph == null) return;
                    _dialogue.Open(graph, new DialogueContext
                    {
                        State = _runtime.State,
                        Lord = lord,
                        OnStateChanged = () =>
                        {
                            RefreshStatusText();
                            SaveIfCampaign();
                        },
                        OnEngageLord = target =>
                        {
                            if (target == null) return;
                            SaveIfCampaign();
                            BattleLaunchRequest req = CampaignRules.BuildBattleRequest(
                                _runtime.State, target.ToEnemyParty(),
                                BattleModeKind.CampaignField, BattleFieldKind.Bridge, target.faction);
                            _runtime.LaunchBattle(req);
                        },
                        OnToast = msg => Toast(msg),
                        OnDialogueEnded = () =>
                        {
                            RefreshStatusText();
                            SaveIfCampaign();
                        }
                    });
                };
            }

            BuildTemplateModal();
        }

        public void OpenTemplateModal()
        {
            if (!CanBuild || _templateModal == null) return;
            if (Mode == CityViewMode.WalkIn3D) EnterTopDownBuild(true);
            RefreshTemplateModal();
            _templateModal.SetActive(true);
            _templateModal.transform.SetAsLastSibling();
        }

        public CityTemplateDef SaveCurrentAsCustomTemplate(string customName)
        {
            if (!CanBuild || Layout == null) return null;
            var tpl = CityTemplateLibrary.CaptureFromLayout(Layout, customName, ResolveDef);
            if (tpl == null) return null;
            CityTemplateLibrary.SaveCustomTemplate(tpl);
            Layout.Summary.templateId = tpl.id;
            RefreshStatusText();
            SaveIfCampaign();
            RefreshTemplateModal();
            Toast($"已保存自定义模板【{tpl.name}】（含 {tpl.entries.Count} 座建筑蓝图，可在任意己方城池套用）");
            return tpl;
        }

        public bool ApplyTemplateToCurrentCity(string templateId, bool instantComplete)
        {
            if (!CanBuild || Layout == null) return false;
            var tpl = CityTemplateLibrary.ResolveTemplate(templateId);
            if (tpl == null) return false;

            int tier = Layout.Summary.cityTier;
            if (instantComplete && IsCampaignCity && _runtime?.State != null)
            {
                int rawCost = CityTemplateLibrary.EstimateTemplateCost(tpl, tier, ResolveDef, out _);
                int fee = Mathf.RoundToInt(rawCost * 0.45f);
                if (_runtime.State.player.gold < fee)
                {
                    Toast($"一键建成【{tpl.name}】需军资 {fee}（当前 {_runtime.State.player.gold}），可点「设为蓝图」由总督免费逐日施工！");
                    return false;
                }
                _runtime.State.player.gold -= fee;
            }

            if (instantComplete)
            {
                CityTemplateLibrary.ApplyTemplateToLayout(Layout, tpl, ResolveDef, instantComplete: true, out int placed, out int skipped, out _);
                RebuildAllVisuals();
                UpdateSiegePrediction();
                RefreshStatusText();
                SaveIfCampaign();
                string skipNote = skipped > 0 ? $"（{skipped} 座高阶建筑待升城后解锁）" : "";
                Toast($"已一键套用【{tpl.name}】：建成 {placed} 座建筑{skipNote}");
            }
            else
            {
                Layout.Summary.templateId = tpl.id;
                Layout.Summary.autoBuildPolicy = tpl.policy;
                RefreshStatusText();
                SaveIfCampaign();
                Toast($"已绑定蓝图【{tpl.name}】：总督将在每日政务中按模板逐步施工");
            }

            if (_templateModal != null) _templateModal.SetActive(false);
            return true;
        }

        private void BuildTemplateModal()
        {
            _templateModal = new GameObject("CityTemplateModal");
            _templateModal.transform.SetParent(_safe, false);
            var root = _templateModal.AddComponent<RectTransform>();
            UiSkin.Stretch(root);

            Image dim = _skin.Img(root, "Dim", _skin.White, UiSkin.DimScrim, true);
            UiSkin.Stretch(dim.rectTransform);
            var dimBtn = dim.gameObject.AddComponent<Button>();
            dimBtn.transition = Selectable.Transition.None;
            dimBtn.onClick.AddListener(() => _templateModal.SetActive(false));

            RectTransform panel = _skin.Box(root, "TemplatePanel", UiSkin.LacquerSolid, UiSkin.Brass, 1.6f, true);
            UiSkin.AnchorRect((RectTransform)panel.parent, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(840f, 540f));

            Text title = _skin.DisplayLabel(panel, "城 市 模 板 工 坊", 28, UiSkin.BrassBright, TextAnchor.MiddleLeft, true);
            UiSkin.AnchorRect(title.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(20f, -14f), new Vector2(320f, 36f));

            Button closeBtn = _skin.Btn(panel, "关闭", UiSkin.Slate, () => _templateModal.SetActive(false), 14, UiSkin.Parchment, UiSkin.BrassDim);
            UiSkin.AnchorRect((RectTransform)closeBtn.transform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-16f, -16f), new Vector2(74f, 32f));

            _templateHeaderInfo = _skin.Label(panel, "", 13, UiSkin.Brass, TextAnchor.MiddleLeft, false, false);
            UiSkin.AnchorRect(_templateHeaderInfo.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(20f, -54f), new Vector2(-40f, 24f));

            // Save Current City as Custom Template row
            RectTransform saveBar = _skin.Box(panel, "SaveCustomBar", UiSkin.LacquerCard, UiSkin.BrassDim, 1f, true);
            var saveOuter = (RectTransform)saveBar.parent;
            saveOuter.anchorMin = new Vector2(0f, 1f);
            saveOuter.anchorMax = new Vector2(1f, 1f);
            saveOuter.pivot = new Vector2(0.5f, 1f);
            saveOuter.offsetMin = new Vector2(20f, -126f);
            saveOuter.offsetMax = new Vector2(-20f, -82f);

            var inpGo = new GameObject("TemplateNameInput");
            inpGo.transform.SetParent(saveBar, false);
            var inpImg = inpGo.AddComponent<Image>();
            inpImg.color = new Color(0.055f, 0.048f, 0.042f, 0.96f);
            var inpRt = inpGo.GetComponent<RectTransform>();
            inpRt.anchorMin = new Vector2(0f, 0.5f);
            inpRt.anchorMax = new Vector2(1f, 0.5f);
            inpRt.pivot = new Vector2(0f, 0.5f);
            inpRt.offsetMin = new Vector2(10f, -15f);
            inpRt.offsetMax = new Vector2(-214f, 15f);

            Text ph = _skin.Label(inpRt, "输入自定义模板名称（例：北境铁骑要塞）...", 13, UiSkin.Muted, TextAnchor.MiddleLeft, false, false);
            UiSkin.SetOffsets(ph.rectTransform, 10f, 2f, 10f, 2f);
            Text txt = _skin.Label(inpRt, "", 14, UiSkin.Parchment, TextAnchor.MiddleLeft, false, false);
            UiSkin.SetOffsets(txt.rectTransform, 10f, 2f, 10f, 2f);
            _templateNameInput = inpGo.AddComponent<InputField>();
            _templateNameInput.textComponent = txt;
            _templateNameInput.placeholder = ph;
            _templateNameInput.characterLimit = 18;

            Button saveBtn = _skin.Btn(saveBar, "保存当前布局为模板", UiSkin.GoldBtn, () =>
            {
                string nm = _templateNameInput != null ? _templateNameInput.text : "";
                SaveCurrentAsCustomTemplate(nm);
                if (_templateNameInput != null) _templateNameInput.text = "";
            }, 13, UiSkin.BrassBright, UiSkin.Brass);
            UiSkin.AnchorRect((RectTransform)saveBtn.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-10f, 0f), new Vector2(194f, 32f));

            // Scrollable list of built-in + custom templates
            var scrollWrap = new GameObject("TemplateScrollWrap");
            scrollWrap.transform.SetParent(panel, false);
            var swRt = scrollWrap.AddComponent<RectTransform>();
            swRt.anchorMin = Vector2.zero;
            swRt.anchorMax = Vector2.one;
            swRt.offsetMin = new Vector2(20f, 16f);
            swRt.offsetMax = new Vector2(-20f, -136f);
            _templateListBody = _skin.CreateScrollArea(swRt, "TemplateScroll", 8f, 8f);

            _templateModal.SetActive(false);
        }

        private void RefreshTemplateModal()
        {
            if (_templateListBody == null || Layout?.Summary == null) return;
            int tier = Layout.Summary.cityTier;
            var caps = CityEconomySystem.GetYieldCaps(tier);
            if (_templateHeaderInfo != null)
            {
                _templateHeaderInfo.text =
                    $"当前：{tier}级城 · 绑定蓝图【{CityTemplateLibrary.GetTemplateDisplayName(Layout.Summary.templateId)}】 · 本级产量上限：劳力 {caps.LaborCapMax} / 产粮 {caps.FoodCap:F0} / 产人 {caps.PopulationCap:F0} / 生产力 {caps.ProductionCap:F0} / 特产 {caps.SpecialtyCap:F0}";
            }

            UiSkin.ClearChildren(_templateListBody);

            // 1. Built-in 3 templates
            var sec1 = UiSkin.AddFixedRow(_templateListBody, "SecBuiltIn", 24f, 0f);
            UiSkin.SetFlex(_skin.Label(sec1, "制式蓝图", 13, UiSkin.BrassBright, TextAnchor.MiddleLeft, true, false), 1f);
            var builtIns = CityTemplateLibrary.GetBuiltInTemplates();
            for (int i = 0; i < builtIns.Count; i++) AddTemplateCard(builtIns[i], tier);

            // 2. Custom player templates
            var sec2 = UiSkin.AddFixedRow(_templateListBody, "SecCustom", 26f, 0f);
            var customs = CityTemplateLibrary.LoadCustomTemplates();
            UiSkin.SetFlex(_skin.Label(sec2, $"我的自定义模板（{customs.Count} 套 · 跨城通用）", 13, UiSkin.BrassBright, TextAnchor.MiddleLeft, true, false), 1f);
            if (customs.Count == 0)
            {
                var emptyRow = UiSkin.AddFixedRow(_templateListBody, "EmptyCustom", 34f, 0f);
                UiSkin.SetFlex(_skin.Label(emptyRow, "暂无自制蓝图。", 12, UiSkin.Muted, TextAnchor.MiddleLeft, false, true), 1f);
            }
            else
            {
                for (int i = 0; i < customs.Count; i++) AddTemplateCard(customs[i], tier);
            }
        }

        private void AddTemplateCard(CityTemplateDef tpl, int cityTier)
        {
            if (tpl == null) return;
            bool isActive = Layout?.Summary != null && Layout.Summary.templateId == tpl.id;
            int rawCost = CityTemplateLibrary.EstimateTemplateCost(tpl, cityTier, ResolveDef, out int unlockedCnt);
            int fee = IsCampaignCity ? Mathf.RoundToInt(rawCost * 0.45f) : 0;

            var row = UiSkin.AddFixedRow(_templateListBody, "Tpl_" + tpl.id, 72f, 8f);
            RectTransform card = _skin.Box(row, "Card", isActive ? new Color(0.20f, 0.16f, 0.09f, 0.96f) : UiSkin.LacquerCard, isActive ? UiSkin.BrassBright : UiSkin.BrassDim, isActive ? 1.6f : 1.0f, true);
            UiSkin.SetFlex(card.parent, 1f);

            string tag = isActive ? " <color=#F2D488>[当前蓝图]</color>" : (tpl.isBuiltIn ? " <color=#88C4B4>[内置]</color>" : " <color=#E8B870>[自定]</color>");
            string costNote = fee > 0 ? $"一键建成约 {fee} 资" : "沙盘免费套用";
            Text info = _skin.Label(card,
                $"<b>{tpl.name}</b>{tag}　<size=12><color=#C8C0B0>{cityTier}级城可建 {unlockedCnt}/{tpl.entries.Count} 项 · {costNote}</color></size>\n<size=12><color=#B4AA98>{tpl.description}</color></size>",
                14, UiSkin.Parchment, TextAnchor.MiddleLeft, false, true);
            info.supportRichText = true;
            UiSkin.SetOffsets(info.rectTransform, 12f, 4f, tpl.isBuiltIn ? 206f : 272f, 4f);

            string tid = tpl.id;
            Button applyBtn = _skin.Btn(card, "一键套用", UiSkin.GoldBtn, () => ApplyTemplateToCurrentCity(tid, instantComplete: true), 13, UiSkin.BrassBright, UiSkin.Brass);
            UiSkin.AnchorRect((RectTransform)applyBtn.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-10f, 0f), new Vector2(88f, 34f));

            Button bindBtn = _skin.Btn(card, "设为蓝图", UiSkin.Jade, () => ApplyTemplateToCurrentCity(tid, instantComplete: false), 13, UiSkin.Parchment, UiSkin.BrassDim);
            UiSkin.AnchorRect((RectTransform)bindBtn.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-104f, 0f), new Vector2(88f, 34f));

            if (!tpl.isBuiltIn)
            {
                Button delBtn = _skin.Btn(card, "删除", UiSkin.Crimson, () =>
                {
                    CityTemplateLibrary.DeleteCustomTemplate(tid);
                    RefreshTemplateModal();
                    Toast($"已删除自定义模板【{tpl.name}】");
                }, 12, UiSkin.Parchment, UiSkin.BrassDim);
                UiSkin.AnchorRect((RectTransform)delBtn.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-198f, 0f), new Vector2(60f, 34f));
            }
        }

        private void RegisterWalkInWallNavigation()
        {
            BattleTerrainHeight.SetActiveField(BattleFieldKind.Court, true);
            var consumed = new HashSet<int>();
            foreach (var rec in Layout.EnumerateAll())
            {
                if (consumed.Contains(rec.uid) || rec.state == BuildingState.Ruined) continue;
                var def = ResolveDef(rec.buildingDefId);
                if (def == null) continue;

                if (def.isGate && _catalog != null && _catalog.gatehousePrefab != null)
                {
                    int mask = Layout.GetWallBitmask(rec.gridX, rec.gridZ, ResolveDef);
                    var (_, gRot) = CityLayoutState.ResolveWallShape(mask);
                    int dx = (gRot % 2 == 1) ? 1 : 0;
                    int dz = (gRot % 2 == 0) ? 1 : 0;
                    var partner = Layout.FindAtCell(rec.gridX + dx, rec.gridZ + dz, ResolveDef)
                               ?? Layout.FindAtCell(rec.gridX - dx, rec.gridZ - dz, ResolveDef);
                    if (partner != null && !consumed.Contains(partner.uid) && ResolveDef(partner.buildingDefId)?.isGate == true && partner.state != BuildingState.Ruined)
                    {
                        consumed.Add(rec.uid);
                        consumed.Add(partner.uid);
                        Vector3 mid = (CityLayoutState.CellToWorldCenter(rec.gridX, rec.gridZ) + CityLayoutState.CellToWorldCenter(partner.gridX, partner.gridZ)) * 0.5f;
                        float yawDeg = ResolveInwardGatehouseYaw(gRot, mid);
                        float yawRad = yawDeg * Mathf.Deg2Rad;
                        Vector3 alongWall = Quaternion.Euler(0f, yawDeg, 0f) * Vector3.forward;
                        BattleTerrainHeight.WallBoxes.Add(WallBox.Create(rec.uid, mid.x - alongWall.x * 4.50f, mid.z - alongWall.z * 4.50f, 2.30f, 1.80f, yawRad));
                        BattleTerrainHeight.WallBoxes.Add(WallBox.Create(partner.uid, mid.x + alongWall.x * 4.50f, mid.z + alongWall.z * 4.50f, 2.30f, 1.80f, yawRad));
                        BattleTerrainHeight.WallDecks.Add(WallDeck.Create(rec.uid, mid.x, mid.z, 2.35f, 6.30f, yawRad, 6.00f));
                        continue;
                    }
                }

                Vector2Int fp = def.GetRotatedFootprint(rec.rotSteps);
                Vector3 center = new((rec.gridX + fp.x * 0.5f) * CityBuildingCatalog.CellSize, 0f, (rec.gridZ + fp.y * 0.5f) * CityBuildingCatalog.CellSize);
                if (def.isWall && !def.isGate)
                {
                    int mask = Layout.GetWallBitmask(rec.gridX, rec.gridZ, ResolveDef);
                    var (_, wRot) = CityLayoutState.ResolveWallShape(mask);
                    float yawRad = wRot * 90f * Mathf.Deg2Rad;
                    float halfDepth = rec.level <= 1 ? 1.70f : 2.00f;
                    float deckY = rec.level <= 1 ? 4.50f : 6.00f;
                    BattleTerrainHeight.WallBoxes.Add(WallBox.Create(rec.uid, center.x, center.z, halfDepth, 1.04f, yawRad));
                    BattleTerrainHeight.WallDecks.Add(WallDeck.Create(rec.uid, center.x, center.z, halfDepth + 0.08f, 1.12f, yawRad, deckY));
                }
                else if (def.isStairs)
                {
                    float yawRad = rec.rotSteps * 90f * Mathf.Deg2Rad;
                    float topY = rec.level <= 1 ? 4.50f : 6.00f;
                    BattleTerrainHeight.WallRamps.Add(WallRamp.Create(rec.uid, center.x, center.z, 1.10f, 3.10f, yawRad, 0f, topY));
                }
                else if (!def.isWall && !def.isGate && def.id != "farm_field" && def.id != "deco_bush")
                {
                    if (def.category == BuildingCategory.Decoration || def.id == "barricade_spike")
                    {
                        float rad = def.id == "barricade_spike" ? 0.95f : 0.65f;
                        BattleTerrainHeight.Obstacles.Add(new FieldObstacle { Kind = def.id == "barricade_spike" ? "barricade" : "deco", X = center.x, Z = center.z, Radius = rad, Size = 1f });
                    }
                    else
                    {
                        if (_buildingObjects.TryGetValue(rec.uid, out var bGo) && bGo != null
                            && BattleTerrainHeight.TryComputeBuildingBoundsXZ(bGo, 0.30f, out Vector3 bc, out Vector2 bh))
                        {
                            BattleTerrainHeight.BuildingBoxes.Add(WallBox.Create(rec.uid, bc.x, bc.z, bh.x, bh.y, 0f));
                        }
                        else
                        {
                            BattleTerrainHeight.BuildingBoxes.Add(WallBox.Create(rec.uid, center.x, center.z, fp.x * CityBuildingCatalog.CellSize * 0.48f, fp.y * CityBuildingCatalog.CellSize * 0.48f, 0f));
                        }
                    }
                }
            }
        }

        private void BuildWalkInMobileOverlay()
        {
            _walkOverlay = new GameObject("WalkOverlay");
            _walkOverlay.transform.SetParent(_safe, false);
            // Place right behind TopBar/ServiceRail/Modals so right-side look drag never blocks top/left UI!
            _walkOverlay.transform.SetAsFirstSibling();
            var wRt = _walkOverlay.AddComponent<RectTransform>();
            UiSkin.Stretch(wRt);

            // 1. Right-side touch camera orbit pad (single-finger swipe rotates 3D walk-in camera!)
            var lookGo = new GameObject("WalkLookZone");
            lookGo.transform.SetParent(wRt, false);
            var lookRt = lookGo.AddComponent<RectTransform>();
            lookRt.anchorMin = new Vector2(0.32f, 0.06f);
            lookRt.anchorMax = new Vector2(1f, 0.90f);
            lookRt.offsetMin = Vector2.zero;
            lookRt.offsetMax = Vector2.zero;
            var lookImg = lookGo.AddComponent<Image>();
            lookImg.color = Color.clear;
            lookImg.raycastTarget = true;
            var lookDrag = lookGo.AddComponent<TouchDragHandler>();
            float scaleFac = _canvas != null ? Mathf.Max(0.1f, _canvas.scaleFactor) : 1f;
            lookDrag.OnDragDelta += delta => _walkLookDelta += delta / scaleFac;

            // 2. Bottom-left Virtual Joystick (360-degree walking & wall-stair climbing!)
            _joyRingTex = MakeCircleTexture(128, new Color(0.08f, 0.07f, 0.06f, 0.56f), new Color(UiSkin.Brass.r, UiSkin.Brass.g, UiSkin.Brass.b, 0.72f), 0.07f);
            _joyRingSprite = Sprite.Create(_joyRingTex, new Rect(0, 0, 128, 128), new Vector2(0.5f, 0.5f), 100f);
            _joyKnobTex = MakeCircleTexture(64, new Color(0.84f, 0.69f, 0.38f, 0.90f), new Color(1f, 0.94f, 0.78f, 0.95f), 0.10f);
            _joyKnobSprite = Sprite.Create(_joyKnobTex, new Rect(0, 0, 64, 64), new Vector2(0.5f, 0.5f), 100f);

            var joyBgGo = new GameObject("WalkJoystick");
            joyBgGo.transform.SetParent(wRt, false);
            var joyBgRt = joyBgGo.AddComponent<RectTransform>();
            UiSkin.AnchorRect(joyBgRt, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(36f, 28f), new Vector2(154f, 154f));
            var joyBgImg = joyBgGo.AddComponent<Image>();
            joyBgImg.sprite = _joyRingSprite;
            joyBgImg.raycastTarget = true;

            var knobGo = new GameObject("Knob");
            knobGo.transform.SetParent(joyBgRt, false);
            var knobRt = knobGo.AddComponent<RectTransform>();
            knobRt.anchorMin = new Vector2(0.5f, 0.5f);
            knobRt.anchorMax = new Vector2(0.5f, 0.5f);
            knobRt.anchoredPosition = Vector2.zero;
            knobRt.sizeDelta = new Vector2(62f, 62f);
            var knobImg = knobGo.AddComponent<Image>();
            knobImg.sprite = _joyKnobSprite;
            knobImg.raycastTarget = false;

            var joyHandler = joyBgGo.AddComponent<JoystickHandler>();
            joyHandler.Init(joyBgRt, knobRt, 54f, v => _walkJoyInput = v);

            // 3. Bottom-right mobile action buttons (NPC Talk prompt + Sprint toggle + Zoom +/-)
            _npcInteractBtn = _skin.Btn(wRt, "交谈", UiSkin.GoldBtn, () => InteractWithNearestNpc(), 14, UiSkin.BrassBright, UiSkin.BrassBright);
            _npcInteractBtnText = _npcInteractBtn.GetComponentInChildren<Text>();
            UiSkin.AnchorRect((RectTransform)_npcInteractBtn.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-134f, 36f), new Vector2(176f, 54f));
            _npcInteractBtn.gameObject.SetActive(false);

            _sprintBtn = _skin.Btn(wRt, "漫步", UiSkin.Lacquer, () =>
            {
                _walkSprint = !_walkSprint;
                if (_sprintBtnText != null) _sprintBtnText.text = _walkSprint ? "疾跑中" : "漫步";
                if (_sprintBtn != null && _sprintBtn.targetGraphic != null)
                    _sprintBtn.targetGraphic.color = _walkSprint ? UiSkin.GoldBtn : UiSkin.Lacquer;
            }, 15, UiSkin.BrassBright, UiSkin.Brass);
            _sprintBtnText = _sprintBtn.GetComponentInChildren<Text>();
            UiSkin.AnchorRect((RectTransform)_sprintBtn.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-28f, 36f), new Vector2(96f, 54f));

            Button zoomInBtn = _skin.Btn(wRt, "拉近", UiSkin.Cobalt, () => _walkDist = Mathf.Clamp(_walkDist - 1.8f, 3.2f, 14.0f), 13, UiSkin.Parchment, UiSkin.BrassDim);
            UiSkin.AnchorRect((RectTransform)zoomInBtn.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-28f, 100f), new Vector2(76f, 36f));

            Button zoomOutBtn = _skin.Btn(wRt, "拉远", UiSkin.Slate, () => _walkDist = Mathf.Clamp(_walkDist + 1.8f, 3.2f, 14.0f), 13, UiSkin.Parchment, UiSkin.BrassDim);
            UiSkin.AnchorRect((RectTransform)zoomOutBtn.transform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-28f, 144f), new Vector2(76f, 36f));

            // 4. Bottom center hint bar (mobile & PC friendly)
            Text walkHint = _skin.Label(wRt, "左摇杆巡城 · 右滑屏转视角 · 靠近城民可交谈", 13, UiSkin.BrassBright, TextAnchor.MiddleCenter, false, false);
            UiSkin.AnchorRect(walkHint.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 14f), new Vector2(540f, 26f));

            _walkOverlay.SetActive(false);
        }

        private static Texture2D MakeCircleTexture(int size, Color fill, Color border, float borderFrac)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            var px = new Color32[size * size];
            float inv = 1f / (size - 1);
            float innerEdge = 1f - borderFrac;
            for (int y = 0; y < size; y++)
            {
                float dy = y * inv * 2f - 1f;
                for (int x = 0; x < size; x++)
                {
                    float dx = x * inv * 2f - 1f;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    Color c;
                    if (r >= 1f)
                    {
                        c = Color.clear;
                    }
                    else if (r >= innerEdge)
                    {
                        float aa = Mathf.Clamp01((1f - r) * (size * 0.35f));
                        c = new Color(border.r, border.g, border.b, border.a * aa);
                    }
                    else
                    {
                        c = fill;
                    }
                    px[y * size + x] = (Color32)c;
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return tex;
        }

        private void RefreshPaletteHighlight()
        {
            foreach (var kv in _paletteButtons)
            {
                if (kv.Value != null && kv.Value.targetGraphic != null)
                    kv.Value.targetGraphic.color = kv.Key == _selectedToolDefId ? UiSkin.GoldBtn : UiSkin.LacquerCard;
            }
        }
    }
}
