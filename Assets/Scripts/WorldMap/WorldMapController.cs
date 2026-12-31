using System;
using System.Collections.Generic;
using System.Diagnostics;
using Cysharp.Threading.Tasks;
using RiverMarch.Audio;
using RiverMarch.Campaign;
using RiverMarch.Dialogue;
using RiverMarch.Mobile;
using RiverMarch.Town;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Debug = UnityEngine.Debug;

namespace RiverMarch.WorldMap
{
    /// <summary>
    /// Full campaign World Map controller (ported from E:\game\src\scenes\WorldMapScene.ts).
    /// Supports touch tap-to-march, single-finger pan, two-finger pinch zoom, mouse wheel/drag,
    /// floating 12-city / 6-lord / bandit nameplates, day progression, encounters, council/routes/
    /// profile/report modals, quick battle modes (Hulao Pass siege, 1000-man muster, court spar),
    /// and the full TownPanelController.
    /// </summary>
    public sealed class WorldMapController : MonoBehaviour
    {
        [SerializeField] private WorldMapView mapView;

        private CampaignRuntime _runtime;
        private CampaignState _state;
        private QualityManager _quality;
        private UiSkin _skin;
        private Canvas _canvas;
        private RectTransform _safe;
        private RectTransform _realmLabelsLayer;
        private RectTransform _labelsLayer;
        private TownPanelController _townPanel;
        private DialogueTheaterView _dialogue;
        private AudioSettingsPanel _audioPanel;
        private Text _audioBtnText;
        private Button _atlasToggleBtn;
        private Text _atlasBtnText;
        private Texture2D _heroPortrait;
        private string _parleyCooldownLordId = "";
        private float _parleyCooldownTimer;

        // Bannerlord-style bottom 3-segment HUD (Left: Hero+Pack | Center: Day+SunDial+Wait | Right: Live Army/Resources)
        private Text _qualityBtnText;
        private Text _timeStatusText;
        private Image _sunDialFill;
        private Text _sunDialLabel;
        private Button _pauseBtn;
        private Button _waitBtn;
        private Button _fastWaitBtn;
        private Text _statGoldText;
        private Text _statRenownText;
        private Text _statMoraleText;
        private Text _statTroopsText;
        private Text _statFoodText;
        private Text _legionBtnText;
        private GameObject _heroBadgeGo;
        private Text _heroBadgeText;
        private float _waitSpeed; // 0 = paused/idle, 1 = waiting in place, 2.5 = fast wait

        private Text _toastText;
        private GameObject _toastGo;
        private float _toastTimer;

        private GameObject _modalScrim;
        private Text _modalTitle;
        private RectTransform _modalBody;

        // Non-blocking left city sidebar for quick trade/recruit/rest/services + unified CityBuilder entry
        private GameObject _citySidebarGo;
        private Text _citySidebarTitle;
        private Text _citySidebarEtaText;
        private RectTransform _citySidebarBody;
        private CityData _selectedCity;

        private readonly Dictionary<string, (RectTransform rt, Text txt, Image bg)> _cityLabels = new();
        private readonly Dictionary<string, (RectTransform rt, Text txt)> _lordLabels = new();
        private readonly Dictionary<string, (RectTransform rt, Text txt)> _banditLabels = new();
        private readonly Dictionary<string, (RectTransform rt, Text txt)> _traderLabels = new();
        private readonly Dictionary<string, (RectTransform rt, Text txt)> _lairLabels = new();
        private readonly Dictionary<int, (RectTransform rt, Text title, Text sub, CanvasGroup cg)> _realmLabels = new();

        private Vector2? _marchTarget;
        private readonly List<Vector3> _marchCorners = new();
        private int _marchCornerIdx;
        private WorldRoadQuery _roadQuery;
        private RoadTier _currentRoadTier = RoadTier.Wilderness;
        private float _currentRoadSpeedMult = 1.0f;
        private readonly Dictionary<string, (string destId, List<Vector3> corners, int idx, float retryAt)> _lordPaths = new();
        private readonly Dictionary<string, (string destId, List<Vector3> corners, int idx, float retryAt)> _traderPaths = new();
        private readonly Dictionary<string, (Vector2 target, List<Vector3> corners, int idx, float retryAt)> _banditPaths = new();
        private float _chaseRepathTimer;
        private Vector2 _lastChaseGoal;
        private UnityEngine.AI.NavMeshPath _scratchPath;
        private UnityEngine.AI.NavMeshPath ScratchPath => _scratchPath ??= new UnityEngine.AI.NavMeshPath();
        private CityData _arrivalCity;
        private TownTab _arrivalTab = TownTab.Market;
        private bool _arrivalAttack;
        private bool _arrivalEnterCity;
        private bool _arrivalRaidVillage;
        private string _arrivalLairId = "";
        private string _chaseLordId = "";
        private string _chaseBanditId = "";
        private string _chaseTraderId = "";
        private bool _showLabels = true;
        private float _hudRefreshTimer;

        // Pointer / touch gesture tracking (New Input System only)
        private bool _pointerDown;
        private bool _pointerDragging;
        private Vector2 _pointerStart;
        private Vector2 _pointerLast;
        private bool _pinching;
        private float _lastPinchDist;

        public Canvas WorldCanvas => _canvas;
        public WorldMapView MapView => mapView;
        public CampaignState State => _state;
        public TownPanelController TownPanel => _townPanel;
        public DialogueTheaterView Dialogue => _dialogue;
        public CityData SelectedCity => _selectedCity;
        public bool IsCitySidebarOpen => _citySidebarGo != null && _citySidebarGo.activeSelf;
        public bool IsWaitingInPlace => _waitSpeed > 0.01f;
        public string LiveTroopsLabel => _statTroopsText != null ? _statTroopsText.text : "";
        public bool IsModalOpen => (_modalScrim != null && _modalScrim.activeSelf)
            || (_townPanel != null && _townPanel.IsOpen)
            || (_audioPanel != null && _audioPanel.IsOpen)
            || (_dialogue != null && _dialogue.IsOpen);

        public void SelectCity(CityData city) => OpenCitySidebar(city);

        private void Start()
        {
            var sw = Stopwatch.StartNew();
            Time.timeScale = 1f;
            Time.fixedDeltaTime = 0.02f;
            _runtime = CampaignRuntime.Ensure();
            if (_runtime.State == null)
            {
                _runtime.StartNewCampaign(0);
                return;
            }
            _state = _runtime.State;
            _state.paused = false;
            _runtime.IsInWorldMap = true;
            GameAudioManager.Ensure().SetSceneAudio(BgmCue.WorldMap, AmbienceCue.MapBreeze, 1.0f);

            _quality = gameObject.GetComponent<QualityManager>();
            if (_quality == null) _quality = gameObject.AddComponent<QualityManager>();
            if (mapView == null) mapView = FindAnyObjectByType<WorldMapView>();
            long tMap0 = sw.ElapsedMilliseconds;
            mapView?.Initialize(_state);
            long mapMs = sw.ElapsedMilliseconds - tMap0;

            long tRoad0 = sw.ElapsedMilliseconds;
            _roadQuery = new WorldRoadQuery(_state);
            long roadMs = sw.ElapsedMilliseconds - tRoad0;
            _lordPaths.Clear();
            _traderPaths.Clear();
            _banditPaths.Clear();
            _marchCorners.Clear();
            _marchCornerIdx = 0;

            long tUi0 = sw.ElapsedMilliseconds;
            BuildUi();
            RefreshTopBar();
            RefreshNameplates();
            long uiMs = sw.ElapsedMilliseconds - tUi0;

            CampaignSave.SaveAsync(_state).Forget();
            Debug.Log($"[LoadTiming] WorldMap.Start total={sw.ElapsedMilliseconds}ms (mapView={mapMs}ms, road={roadMs}ms, ui={uiMs}ms)");

            if (!string.IsNullOrEmpty(_runtime.LastToast))
            {
                ShowToast(_runtime.LastToast, 3.6f);
                _runtime.LastToast = "";
            }

            if (_runtime.PursueOnExit)
            {
                _runtime.PursueOnExit = false;
                MarchNearestBandit();
            }
            else if (!string.IsNullOrEmpty(_runtime.PendingOrderRouteCityId))
            {
                CityData fwd = _state.cities.Find(t => t.id == _runtime.PendingOrderRouteCityId);
                _runtime.PendingOrderRouteCityId = "";
                if (fwd != null && string.IsNullOrEmpty(_state.report)) MarchToCity(fwd, TownTab.Shipments, false);
            }

            if (!string.IsNullOrEmpty(_state.report))
            {
                string rep = _state.report;
                _state.report = "";
                OpenReportModal(rep);
            }
            else if (_runtime.PendingPrologue && !_state.HasFlag(StoryDialogueCatalog.FlagPrologueDone))
            {
                _runtime.PendingPrologue = false;
                OpenOpeningPrologue();
            }
        }

        private void OnDestroy()
        {
            if (_runtime != null) _runtime.IsInWorldMap = false;
            _dialogue?.Dispose();
            _audioPanel?.Dispose();
            if (_heroPortrait != null) Destroy(_heroPortrait);
            _skin?.Dispose();
            if (_canvas != null) Destroy(_canvas.gameObject);
        }

        public void BuildPreviewUi(CampaignState previewState)
        {
            _state = previewState;
            if (mapView == null) mapView = FindAnyObjectByType<WorldMapView>();
            mapView?.SetPreviewState(previewState);
            _roadQuery = new WorldRoadQuery(_state);
            _lordPaths.Clear();
            _traderPaths.Clear();
            _banditPaths.Clear();
            _marchCorners.Clear();
            _marchCornerIdx = 0;
            BuildUi();
            RefreshTopBar();
            RefreshNameplates();
        }

        private void BuildUi()
        {
            if (_canvas != null) return;
            _skin = new UiSkin();
            _canvas = _skin.CreateCanvas("WorldMapCanvas", out _safe, 5);

            // Grand cartographic realm titles layer (behind city/troop pins, non-raycasted)
            var realmGo = new GameObject("RealmLabels");
            realmGo.transform.SetParent(_safe, false);
            _realmLabelsLayer = realmGo.AddComponent<RectTransform>();
            UiSkin.Stretch(_realmLabelsLayer);

            // Nameplate layer (under modals & HUD bars)
            var lblGo = new GameObject("Nameplates");
            lblGo.transform.SetParent(_safe, false);
            _labelsLayer = lblGo.AddComponent<RectTransform>();
            UiSkin.Stretch(_labelsLayer);

            CreateNameplates();

            // Minimal top-right system utility pill (keeps full strategic map view unobstructed)
            RectTransform sysBar = _skin.Box(_safe, "SystemBar", new Color(0.066f, 0.058f, 0.050f, 0.86f), UiSkin.BrassDim, 1.1f, true);
            UiSkin.AnchorRect((RectTransform)sysBar.parent, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-10f, -8f), new Vector2(308f, 32f));
            var sysHlg = sysBar.gameObject.AddComponent<HorizontalLayoutGroup>();
            sysHlg.padding = new RectOffset(4, 4, 3, 3);
            sysHlg.spacing = 4f;
            sysHlg.childControlWidth = true; sysHlg.childControlHeight = true;
            sysHlg.childForceExpandWidth = false; sysHlg.childForceExpandHeight = true;

            _atlasToggleBtn = _skin.Btn(sysBar, "版图", UiSkin.GoldBtn, () =>
            {
                if (mapView == null) return;
                mapView.SetStrategicView(!mapView.IsStrategicView);
                RefreshNameplates();
            }, 11, UiSkin.BrassBright, UiSkin.Brass);
            _atlasBtnText = _atlasToggleBtn.GetComponentInChildren<Text>();
            UiSkin.SetFlex(_atlasToggleBtn, 0f, 58f);

            Button audBtn = _skin.Btn(sysBar, "音量", UiSkin.LacquerCard, () =>
            {
                if (_audioPanel == null) _audioPanel = new AudioSettingsPanel(_skin, _safe, SyncAudioButton);
                _audioPanel.Toggle();
            }, 11, UiSkin.Parchment, UiSkin.BrassDim);
            _audioBtnText = audBtn.GetComponentInChildren<Text>();
            UiSkin.SetFlex(audBtn, 0f, 52f);
            if (Application.isPlaying) SyncAudioButton();

            Button qBtn = _skin.Btn(sysBar, _quality != null ? _quality.TierLabel : "画质", UiSkin.LacquerCard, () =>
            {
                if (_quality != null && _qualityBtnText != null) _qualityBtnText.text = _quality.CycleTier();
            }, 11, UiSkin.Parchment, UiSkin.BrassDim);
            _qualityBtnText = qBtn.GetComponentInChildren<Text>();
            UiSkin.SetFlex(qBtn, 1f, 108f);

            Button homeBtn = _skin.Btn(sysBar, "主菜单", UiSkin.Crimson, () => _runtime?.ReturnToTitle(), 11, UiSkin.BrassBright, UiSkin.BrassDim);
            UiSkin.SetFlex(homeBtn, 0f, 64f);

            // ---------------- Bannerlord-style Bottom 3-Segment HUD ----------------

            // 1. Bottom-Left Dock: Hero Portrait (party profile) + Pack ("行囊") + Legion/Quests/Captives ("军务")
            RectTransform leftDock = _skin.Box(_safe, "LeftActionDock", new Color(0.066f, 0.058f, 0.050f, 0.94f), UiSkin.Brass, 1.4f, true);
            UiSkin.AnchorRect((RectTransform)leftDock.parent, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(12f, 10f), new Vector2(224f, 46f));

            OfficerDef off = CampaignCatalog.FindOfficer(_state.player.name);
            _heroPortrait = RiverMarch.Battle.HeroPortraitService.LoadOrCapture(sourceHero: mapView != null ? mapView.PlayerAppearance : null);
            Texture2D pTex = _heroPortrait != null ? _heroPortrait : Resources.Load<Texture2D>(off.PortraitResource);
            Button heroBtn = _skin.Btn(leftDock, "", UiSkin.LacquerCard, OpenHeroGrowthModal, 12, UiSkin.Parchment, UiSkin.BrassDim);
            UiSkin.AnchorRect((RectTransform)heroBtn.transform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(6f, 0f), new Vector2(36f, 36f));
            var pGo = new GameObject("Thumb");
            pGo.transform.SetParent(heroBtn.transform, false);
            var pRaw = pGo.AddComponent<RawImage>();
            pRaw.texture = pTex;
            pRaw.uvRect = _heroPortrait != null ? new Rect(0f, 0f, 1f, 1f) : new Rect(0.12f, 0.14f, 0.76f, 0.80f);
            pRaw.color = pTex != null ? Color.white : UiSkin.Slate;
            pRaw.raycastTarget = false;
            UiSkin.Stretch(pRaw.rectTransform, 2f, 2f);

            RectTransform badgeBox = _skin.Box(heroBtn.transform, "HeroPtsBadge", UiSkin.Crimson, UiSkin.BrassBright, 1f, false);
            UiSkin.AnchorRect((RectTransform)badgeBox.parent, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(4f, 4f), new Vector2(20f, 16f));
            _heroBadgeGo = badgeBox.parent.gameObject;
            _heroBadgeText = _skin.Label(badgeBox, "+", 10, UiSkin.BrassBright, TextAnchor.MiddleCenter, true, false);
            UiSkin.Stretch(_heroBadgeText.rectTransform);
            _heroBadgeGo.SetActive(false);

            Button packBtn = _skin.Btn(leftDock, "行囊", UiSkin.GoldBtn, () => OpenTown(null, TownTab.Pack), 13, UiSkin.BrassBright, UiSkin.Brass);
            UiSkin.AnchorRect((RectTransform)packBtn.transform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(48f, 0f), new Vector2(84f, 34f));
            Sprite packIcon = Resources.Load<Sprite>("ItemIcons/gear_8") ?? Resources.Load<Sprite>("ItemIcons/spoil_4");
            if (packIcon != null)
            {
                var pIc = _skin.Img(packBtn.transform, "PackIcon", packIcon, Color.white, false);
                pIc.preserveAspect = true;
                UiSkin.AnchorRect(pIc.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(6f, 0f), new Vector2(20f, 20f));
                var packTxt = packBtn.GetComponentInChildren<Text>();
                if (packTxt != null) { packTxt.alignment = TextAnchor.MiddleRight; UiSkin.SetOffsets(packTxt.rectTransform, 26f, 0f, 12f, 0f); }
            }

            Button legionBtn = _skin.Btn(leftDock, "军务", UiSkin.LacquerCard, OpenProfileModal, 13, UiSkin.Parchment, UiSkin.BrassDim);
            UiSkin.AnchorRect((RectTransform)legionBtn.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-6f, 0f), new Vector2(82f, 34f));
            _legionBtnText = legionBtn.GetComponentInChildren<Text>();

            // 2. Bottom-Center Time & Wait-in-Place Console (Bannerlord sun dial + pause/wait/fast-wait)
            RectTransform centerDock = _skin.Box(_safe, "CenterTimeBar", new Color(0.066f, 0.058f, 0.050f, 0.94f), UiSkin.Brass, 1.4f, true);
            UiSkin.AnchorRect((RectTransform)centerDock.parent, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 10f), new Vector2(360f, 44f));

            _timeStatusText = _skin.Label(centerDock, "", 12, UiSkin.Parchment, TextAnchor.MiddleCenter, true, false);
            UiSkin.AnchorRect(_timeStatusText.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(6f, 0f), new Vector2(122f, 34f));

            // Center circular Sun/Day dial medallion (sits prominently in middle of bar like Bannerlord)
            RectTransform dialRing = _skin.Box(centerDock, "SunDial", new Color(0.14f, 0.16f, 0.22f, 0.98f), UiSkin.BrassBright, 1.8f, false);
            UiSkin.AnchorRect((RectTransform)dialRing.parent, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-26f, 3f), new Vector2(44f, 44f));
            _sunDialFill = dialRing.GetComponent<Image>();
            _sunDialLabel = _skin.Label(dialRing, "昼", 14, UiSkin.BrassBright, TextAnchor.MiddleCenter, true, false);
            UiSkin.Stretch(_sunDialLabel.rectTransform);

            _pauseBtn = _skin.Btn(centerDock, "停步", UiSkin.LacquerCard, StopMarch, 12, UiSkin.Parchment, UiSkin.BrassDim);
            UiSkin.AnchorRect((RectTransform)_pauseBtn.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-126f, 0f), new Vector2(48f, 32f));

            _waitBtn = _skin.Btn(centerDock, "原地等待", UiSkin.GoldBtn, () => SetWaitSpeed(_waitSpeed == 1f ? 0f : 1f), 12, UiSkin.BrassBright, UiSkin.Brass);
            UiSkin.AnchorRect((RectTransform)_waitBtn.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-54f, 0f), new Vector2(68f, 32f));

            _fastWaitBtn = _skin.Btn(centerDock, "快进", UiSkin.LacquerCard, () => SetWaitSpeed(_waitSpeed > 1.5f ? 0f : 2.5f), 12, UiSkin.Parchment, UiSkin.BrassDim);
            UiSkin.AnchorRect((RectTransform)_fastWaitBtn.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-6f, 0f), new Vector2(44f, 32f));

            // 3. Bottom-Right Live Army & Resource Status Strip (Bannerlord gold / renown / morale / troops / food)
            RectTransform rightDock = _skin.Box(_safe, "RightStatusBar", new Color(0.066f, 0.058f, 0.050f, 0.94f), UiSkin.Brass, 1.4f, true);
            UiSkin.AnchorRect((RectTransform)rightDock.parent, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-12f, 10f), new Vector2(418f, 44f));
            var statusClick = rightDock.gameObject.AddComponent<Button>();
            statusClick.transition = Selectable.Transition.None;
            statusClick.onClick.AddListener(OpenProfileModal);

            var rHlg = rightDock.gameObject.AddComponent<HorizontalLayoutGroup>();
            rHlg.padding = new RectOffset(8, 8, 4, 4);
            rHlg.spacing = 4f;
            rHlg.childControlWidth = true; rHlg.childControlHeight = true;
            rHlg.childForceExpandWidth = false; rHlg.childForceExpandHeight = true;

            Text AddStatCell(string cellName, float prefW, float flex, string iconPath, Color tint)
            {
                var cellGo = new GameObject(cellName);
                cellGo.transform.SetParent(rightDock, false);
                var cellRt = cellGo.AddComponent<RectTransform>();
                var cLe = cellGo.AddComponent<LayoutElement>();
                cLe.minWidth = prefW * 0.85f;
                cLe.preferredWidth = prefW;
                cLe.flexibleWidth = flex;
                var cHlg = cellGo.AddComponent<HorizontalLayoutGroup>();
                cHlg.spacing = 4f;
                cHlg.childAlignment = TextAnchor.MiddleCenter;
                cHlg.childControlWidth = true; cHlg.childControlHeight = true;
                cHlg.childForceExpandWidth = false; cHlg.childForceExpandHeight = false;

                Sprite sp = !string.IsNullOrEmpty(iconPath) ? Resources.Load<Sprite>(iconPath) : null;
                if (sp != null)
                {
                    var ic = _skin.Img(cellRt, "Icon", sp, tint, false);
                    ic.preserveAspect = true;
                    UiSkin.SetFlex(ic, 0f, 20f, 20f);
                }
                Text lbl = _skin.Label(cellRt, "", 13, UiSkin.Parchment, TextAnchor.MiddleLeft, true, false);
                UiSkin.SetFlex(lbl, 1f);
                return lbl;
            }

            void AddStatSep()
            {
                Image sep = _skin.Img(rightDock, "Sep", _skin.White, new Color(UiSkin.BrassDim.r, UiSkin.BrassDim.g, UiSkin.BrassDim.b, 0.40f), false);
                var sepLe = sep.gameObject.AddComponent<LayoutElement>();
                sepLe.minWidth = 1f; sepLe.preferredWidth = 1f; sepLe.flexibleWidth = 0f;
            }

            _statGoldText = AddStatCell("GoldStat", 72f, 0.8f, "ItemIcons/good_3", new Color(1f, 0.88f, 0.45f));
            AddStatSep();
            _statRenownText = AddStatCell("RenownStat", 58f, 0.7f, "ItemIcons/gear_11", new Color(0.95f, 0.78f, 0.42f));
            AddStatSep();
            _statMoraleText = AddStatCell("MoraleStat", 66f, 0.7f, null, Color.white);
            AddStatSep();
            _statTroopsText = AddStatCell("TroopsStat", 112f, 1.3f, "ItemIcons/part_helm_1", Color.white);
            AddStatSep();
            _statFoodText = AddStatCell("FoodStat", 66f, 0.8f, "ItemIcons/spoil_4", new Color(0.92f, 0.96f, 0.76f));

            // Toast notification banner
            RectTransform tBox = _skin.Box(_safe, "Toast", UiSkin.LacquerSolid, UiSkin.Brass, 2f, false);
            _toastGo = tBox.parent.gameObject;
            UiSkin.AnchorRect((RectTransform)_toastGo.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -14f), new Vector2(540f, 38f));
            _toastText = _skin.Label(tBox, "", 16, UiSkin.BrassBright, TextAnchor.MiddleCenter, true, false);
            UiSkin.Stretch(_toastText.rectTransform, 10f, 2f);
            _toastGo.SetActive(false);

            // Non-blocking left City Sidebar (quick trade / barracks / shipments / inn / hall / horses / smith / pack + enter CityBuilder)
            RectTransform sbBox = _skin.Box(_safe, "CitySidebar", UiSkin.LacquerSolid, UiSkin.Brass, 1.8f, true);
            _citySidebarGo = sbBox.parent.gameObject;
            var sbRt = (RectTransform)_citySidebarGo.transform;
            sbRt.anchorMin = new Vector2(0f, 0f);
            sbRt.anchorMax = new Vector2(0f, 1f);
            sbRt.pivot = new Vector2(0f, 0.5f);
            sbRt.offsetMin = new Vector2(12f, 66f);
            sbRt.offsetMax = new Vector2(332f, -14f);

            _citySidebarTitle = _skin.DisplayLabel(sbBox, "", 19, UiSkin.BrassBright, TextAnchor.MiddleLeft, true);
            UiSkin.AnchorRect(_citySidebarTitle.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(14f, -10f), new Vector2(248f, 32f));
            Button sbClose = _skin.Btn(sbBox, "×", UiSkin.LacquerCard, CloseCitySidebar, 16, UiSkin.BrassBright, UiSkin.BrassDim);
            UiSkin.AnchorRect((RectTransform)sbClose.transform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-10f, -10f), new Vector2(32f, 30f));

            Image sbRule = _skin.Divider(sbBox, "SbRule", UiSkin.BrassDim);
            sbRule.rectTransform.anchorMin = new Vector2(0f, 1f);
            sbRule.rectTransform.anchorMax = new Vector2(1f, 1f);
            sbRule.rectTransform.pivot = new Vector2(0.5f, 1f);
            sbRule.rectTransform.anchoredPosition = new Vector2(0f, -46f);
            sbRule.rectTransform.sizeDelta = new Vector2(-20f, 1.2f);

            var sbWrap = new GameObject("CitySidebarWrap");
            sbWrap.transform.SetParent(sbBox, false);
            var sbWrapRt = sbWrap.AddComponent<RectTransform>();
            UiSkin.SetOffsets(sbWrapRt, 10f, 10f, 10f, 52f);
            _citySidebarBody = _skin.CreateScrollArea(sbWrapRt, "CitySidebarScroll", 6f, 6f);
            _citySidebarGo.SetActive(false);

            // Generic reusable modal dialog
            Image scrim = _skin.Img(_safe, "ModalScrim", _skin.White, UiSkin.DimScrim, true);
            UiSkin.Stretch(scrim.rectTransform);
            _modalScrim = scrim.gameObject;

            RectTransform mBox = _skin.Box(scrim.transform, "ModalBox", UiSkin.LacquerSolid, UiSkin.Brass, 2f, true);
            UiSkin.AnchorRect((RectTransform)mBox.parent, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(720f, 500f));
            _modalTitle = _skin.Label(mBox, "", 22, UiSkin.BrassBright, TextAnchor.MiddleLeft, true, false);
            UiSkin.AnchorRect(_modalTitle.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(18f, -12f), new Vector2(560f, 34f));
            Button mClose = _skin.Btn(mBox, "关闭", UiSkin.Crimson, CloseModal, 15, UiSkin.BrassBright);
            UiSkin.AnchorRect((RectTransform)mClose.transform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-12f, -11f), new Vector2(82f, 34f));

            var wrap = new GameObject("ModalWrap");
            wrap.transform.SetParent(mBox, false);
            var wRt = wrap.AddComponent<RectTransform>();
            UiSkin.SetOffsets(wRt, 12f, 12f, 12f, 54f);
            _modalBody = _skin.CreateScrollArea(wRt, "ModalScroll", 8f, 8f);
            _modalScrim.SetActive(false);

            // Full Town panel
            _townPanel = new TownPanelController(
                _skin,
                _safe,
                () =>
                {
                    RefreshTopBar();
                    mapView?.RefreshPlayerEquipment();
                    mapView?.SyncActors(false, 0f);
                    RefreshNameplates();
                    if (IsCitySidebarOpen && _selectedCity != null) OpenCitySidebar(_selectedCity);
                    _runtime?.Checkpoint();
                },
                cityId =>
                {
                    CityData dest = _state.cities.Find(t => t.id == cityId);
                    if (dest != null) MarchToCity(dest, TownTab.Shipments, false);
                },
                () =>
                {
                    _state.paused = false;
                    _runtime?.Checkpoint();
                    RefreshTopBar();
                    RefreshNameplates();
                    if (IsCitySidebarOpen && _selectedCity != null) OpenCitySidebar(_selectedCity);
                });
            _townPanel.OnOpenLordDialogue = lord => OpenLordDialogue(lord, allowChase: false);
            _dialogue = new DialogueTheaterView(_skin, _safe);
        }

        private void CreateNameplates()
        {
            for (int i = 0; i < _state.cities.Count; i++)
            {
                CityData city = _state.cities[i];
                Button b = _skin.Btn(_labelsLayer, city.name, new Color(0.08f, 0.10f, 0.11f, 0.88f), () => OpenCitySidebar(city), 13, CampaignCatalog.FactionLabelColor(city.faction), UiSkin.BrassDim);
                var rt = (RectTransform)b.transform;
                rt.sizeDelta = new Vector2(118f, 26f);
                _cityLabels[city.id] = (rt, b.GetComponentInChildren<Text>(), b.targetGraphic as Image);
            }
            for (int i = 0; i < _state.officers.Count; i++)
            {
                LordData lord = _state.officers[i];
                Button b = _skin.Btn(_labelsLayer, lord.name, new Color(0.09f, 0.11f, 0.14f, 0.86f), () => OpenLordModal(lord), 12, CampaignCatalog.FactionLabelColor(lord.faction), UiSkin.BrassDim);
                var rt = (RectTransform)b.transform;
                rt.sizeDelta = new Vector2(106f, 22f);
                _lordLabels[lord.id] = (rt, b.GetComponentInChildren<Text>());
            }
            for (int i = 0; i < _state.enemies.Count; i++)
            {
                EnemyParty e = _state.enemies[i];
                Button b = _skin.Btn(_labelsLayer, e.name, new Color(0.18f, 0.10f, 0.06f, 0.88f), () => OpenBanditModal(e), 11, new Color(1.0f, 0.78f, 0.48f), new Color(0.86f, 0.48f, 0.20f, 0.85f));
                var rt = (RectTransform)b.transform;
                rt.sizeDelta = new Vector2(118f, 21f);
                _banditLabels[e.id] = (rt, b.GetComponentInChildren<Text>());
            }
        }

        private void Update()
        {
            if (_state == null) return;
            float dt = Time.deltaTime;
            float udt = Time.unscaledDeltaTime;

            if (_toastTimer > 0f)
            {
                _toastTimer -= udt;
                if (_toastTimer <= 0f && _toastGo != null) _toastGo.SetActive(false);
            }
            if (_parleyCooldownTimer > 0f)
            {
                _parleyCooldownTimer -= dt;
                if (_parleyCooldownTimer <= 0f) _parleyCooldownLordId = "";
            }
            if (_dialogue != null && _dialogue.IsOpen)
            {
                _dialogue.Tick(udt);
                return;
            }

            HandleKeyboard(udt);
            if (!IsModalOpen) HandlePointerAndTouch();

            bool moving = false;
            if (!IsModalOpen && !_state.paused)
            {
                moving = StepMarch(dt);
                if (!moving && _waitSpeed > 0.01f)
                    StepWait(dt * _waitSpeed);
            }

            mapView?.SyncActors(moving, dt);
            if (_marchCorners.Count > _marchCornerIdx)
                mapView?.SetRouteCorners(_marchCorners, _marchCornerIdx);
            else
                mapView?.SetRoute(_marchTarget);
            RefreshNameplates();

            _hudRefreshTimer += udt;
            if (_hudRefreshTimer >= 0.20f)
            {
                _hudRefreshTimer = 0f;
                RefreshTopBar();
            }
        }

        private void HandleKeyboard(float udt)
        {
            var kb = Keyboard.current;
            if (kb == null) return;

            if (kb.escapeKey.wasPressedThisFrame)
            {
                if (_audioPanel != null && _audioPanel.IsOpen) { _audioPanel.Close(); return; }
                if (_townPanel != null && _townPanel.IsOpen) { _townPanel.Close(); return; }
                if (_modalScrim != null && _modalScrim.activeSelf) { CloseModal(); return; }
                if (IsCitySidebarOpen) { CloseCitySidebar(); return; }
            }
            if (IsModalOpen) return;

            Vector2 pan = Vector2.zero;
            if (kb.wKey.isPressed || kb.upArrowKey.isPressed) pan.y -= 1f;
            if (kb.sKey.isPressed || kb.downArrowKey.isPressed) pan.y += 1f;
            if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) pan.x -= 1f;
            if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) pan.x += 1f;
            if (pan.sqrMagnitude > 0.01f && mapView != null)
            {
                mapView.PanByMapDelta(pan.normalized * (360f / mapView.Zoom) * udt);
            }

            if (kb.spaceKey.wasPressedThisFrame)
            {
                if (_marchTarget.HasValue || _waitSpeed > 0.01f) StopMarch();
                else SetWaitSpeed(1f);
            }
            if (kb.digit1Key.wasPressedThisFrame) StopMarch();
            if (kb.digit2Key.wasPressedThisFrame) SetWaitSpeed(1f);
            if (kb.digit3Key.wasPressedThisFrame) SetWaitSpeed(2.5f);
            if (kb.homeKey.wasPressedThisFrame) mapView?.ResetView();
            if (kb.mKey.wasPressedThisFrame && mapView != null)
            {
                mapView.SetStrategicView(!mapView.IsStrategicView);
                RefreshNameplates();
            }
            if (kb.lKey.wasPressedThisFrame) _showLabels = !_showLabels;
            if (kb.kKey.wasPressedThisFrame) OpenTown(null, TownTab.Pack);
            if (kb.cKey.wasPressedThisFrame) OpenProfileModal();
        }

        private void HandlePointerAndTouch()
        {
            if (mapView == null) return;

            // Touch (pinch zoom + single-finger drag / tap)
            var ts = Touchscreen.current;
            if (ts != null)
            {
                var t0 = ts.touches[0];
                var t1 = ts.touches[1];
                bool a0 = t0.press.isPressed;
                bool a1 = t1.press.isPressed;
                if (a0 && a1)
                {
                    Vector2 p0 = t0.position.ReadValue();
                    Vector2 p1 = t1.position.ReadValue();
                    float dist = Vector2.Distance(p0, p1);
                    if (_pinching && _lastPinchDist > 8f)
                    {
                        float factor = dist / _lastPinchDist;
                        mapView.SetZoom(mapView.Zoom * factor, mapView.ScreenToMapPoint((p0 + p1) * 0.5f));
                    }
                    _pinching = true;
                    _lastPinchDist = dist;
                    _pointerDown = false;
                    _pointerDragging = false;
                    return;
                }
                if (_pinching)
                {
                    _pinching = false;
                    if (!a0 && !a1) return;
                }

                if (t0.press.wasPressedThisFrame)
                {
                    if (!IsOverUi(t0.touchId.ReadValue()))
                    {
                        _pointerDown = true;
                        _pointerDragging = false;
                        _pointerStart = _pointerLast = t0.position.ReadValue();
                    }
                    return;
                }
                if (a0 && _pointerDown)
                {
                    Vector2 cur = t0.position.ReadValue();
                    if (!_pointerDragging && Vector2.Distance(cur, _pointerStart) > 14f) _pointerDragging = true;
                    if (_pointerDragging) mapView.PanByScreenDelta(cur - _pointerLast);
                    _pointerLast = cur;
                    return;
                }
                if (t0.press.wasReleasedThisFrame && _pointerDown)
                {
                    if (!_pointerDragging) OnMapTap(_pointerStart);
                    _pointerDown = false;
                    _pointerDragging = false;
                    return;
                }
            }

            // Mouse (wheel zoom, right/middle/left drag pan, left click march)
            var mouse = Mouse.current;
            if (mouse == null) return;
            Vector2 mPos = mouse.position.ReadValue();
            float scroll = mouse.scroll.ReadValue().y;
            if (Mathf.Abs(scroll) > 0.01f && !IsOverUi(-1))
            {
                float factor = Mathf.Exp(scroll * 0.0014f);
                mapView.SetZoom(mapView.Zoom * factor, mapView.ScreenToMapPoint(mPos));
            }
            if (mouse.rightButton.isPressed || mouse.middleButton.isPressed)
            {
                Vector2 delta = mouse.delta.ReadValue();
                if (delta.sqrMagnitude > 0.01f) mapView.PanByScreenDelta(delta);
                return;
            }
            if (mouse.leftButton.wasPressedThisFrame && !IsOverUi(-1))
            {
                _pointerDown = true;
                _pointerDragging = false;
                _pointerStart = _pointerLast = mPos;
            }
            else if (mouse.leftButton.isPressed && _pointerDown)
            {
                if (!_pointerDragging && Vector2.Distance(mPos, _pointerStart) > 12f) _pointerDragging = true;
                if (_pointerDragging) mapView.PanByScreenDelta(mPos - _pointerLast);
                _pointerLast = mPos;
            }
            else if (mouse.leftButton.wasReleasedThisFrame && _pointerDown)
            {
                if (!_pointerDragging) OnMapTap(_pointerStart);
                _pointerDown = false;
                _pointerDragging = false;
            }
        }

        private static bool IsOverUi(int pointerId)
        {
            if (EventSystem.current == null) return false;
            return pointerId >= 0
                ? EventSystem.current.IsPointerOverGameObject(pointerId)
                : EventSystem.current.IsPointerOverGameObject();
        }

        private void OnMapTap(Vector2 screenPos)
        {
            Vector2 pt = mapView.ScreenToMapPoint(screenPos);
            for (int i = 0; i < _state.cities.Count; i++)
            {
                if (CampaignRules.Distance(pt.x, pt.y, _state.cities[i].x, _state.cities[i].y) < 36f)
                {
                    OpenCitySidebar(_state.cities[i]);
                    return;
                }
            }
            for (int i = 0; i < _state.officers.Count; i++)
            {
                LordData l = _state.officers[i];
                if (l.recovery <= 0 && CampaignRules.Distance(pt.x, pt.y, l.x, l.y) < 24f)
                {
                    OpenLordModal(l);
                    return;
                }
            }
            for (int i = 0; i < _state.enemies.Count; i++)
            {
                if (CampaignRules.Distance(pt.x, pt.y, _state.enemies[i].x, _state.enemies[i].y) < 26f)
                {
                    CloseCitySidebar();
                    OpenBanditModal(_state.enemies[i]);
                    return;
                }
            }
            if (_state.lairs != null)
            {
                for (int i = 0; i < _state.lairs.Count; i++)
                {
                    BanditLairData lair = _state.lairs[i];
                    if (lair != null && CampaignRules.Distance(pt.x, pt.y, lair.x, lair.y) < 28f)
                    {
                        CloseCitySidebar();
                        OpenLairModal(lair);
                        return;
                    }
                }
            }
            if (_state.traders != null)
            {
                for (int i = 0; i < _state.traders.Count; i++)
                {
                    TraderPartyData trd = _state.traders[i];
                    if (trd != null && trd.recoveryDays <= 0 && CampaignRules.Distance(pt.x, pt.y, trd.x, trd.y) < 24f)
                    {
                        OpenTraderModal(trd);
                        return;
                    }
                }
            }
            CloseCitySidebar();
            _arrivalCity = null;
            _arrivalRaidVillage = false;
            _arrivalLairId = "";
            _chaseLordId = "";
            _chaseBanditId = "";
            _chaseTraderId = "";
            SetNavDestination(pt);
        }

        private bool SampleWorldNavPoint(float mapX, float mapY, out Vector3 navPos, float maxDist = 14f)
        {
            float wx = CampaignReliefMath.ToWorldX(mapX);
            float wz = CampaignReliefMath.ToWorldZ(mapY);
            float wy = _state != null
                ? CampaignReliefMath.Floor(_state, mapX, mapY) * CampaignReliefMath.Unit
                : 0.6f;
            Vector3 probe = new(wx, wy, wz);
            // Stage 1: tight local snap so dry land/mountain/bridge points never jump across a river!
            float tight = Mathf.Min(3.6f, maxDist);
            if (UnityEngine.AI.NavMesh.SamplePosition(probe, out var tightHit, tight, UnityEngine.AI.NavMesh.AllAreas))
            {
                navPos = tightHit.position;
                return true;
            }
            // Stage 2: wider snap for water clicks -> nearest dry walkable shore.
            if (UnityEngine.AI.NavMesh.SamplePosition(probe, out var wideHit, maxDist, UnityEngine.AI.NavMesh.AllAreas))
            {
                navPos = wideHit.position;
                return true;
            }
            navPos = probe;
            return false;
        }

        private static void PopulateCleanCorners(Vector3[] raw, List<Vector3> dst)
        {
            dst.Clear();
            if (raw == null || raw.Length == 0) return;
            dst.Add(raw[0]);
            Vector3 last = raw[0];
            for (int i = 1; i < raw.Length - 1; i++)
            {
                Vector3 c = raw[i];
                float dx = c.x - last.x;
                float dz = c.z - last.z;
                if (dx * dx + dz * dz >= 0.30f * 0.30f)
                {
                    dst.Add(c);
                    last = c;
                }
            }
            if (raw.Length > 1)
            {
                Vector3 end = raw[raw.Length - 1];
                float dx = end.x - last.x;
                float dz = end.z - last.z;
                if (dx * dx + dz * dz >= 0.04f * 0.04f || dst.Count == 1)
                    dst.Add(end);
            }
        }

        private void SetNavDestination(Vector2 mapPt)
        {
            if (_state == null) return;
            _waitSpeed = 0f;

            // Snap clicked water targets cleanly onto the nearest dry walkable NavMesh point using true terrain height!
            if (SampleWorldNavPoint(mapPt.x, mapPt.y, out Vector3 destW, 18f))
            {
                mapPt = new Vector2(CampaignReliefMath.ToMapX(destW.x), CampaignReliefMath.ToMapY(destW.z));
            }
            _marchTarget = mapPt;
            _marchCorners.Clear();
            _marchCornerIdx = 0;

            if (SampleWorldNavPoint(_state.player.x, _state.player.y, out Vector3 startW, 12f) &&
                UnityEngine.AI.NavMesh.CalculatePath(startW, destW, UnityEngine.AI.NavMesh.AllAreas, ScratchPath) &&
                ScratchPath.corners.Length >= 2)
            {
                PopulateCleanCorners(ScratchPath.corners, _marchCorners);
                _marchCornerIdx = _marchCorners.Count >= 2 ? 1 : 0;
                if (ScratchPath.status == UnityEngine.AI.NavMeshPathStatus.PathPartial && _marchCorners.Count > 0)
                {
                    // Stop cleanly at the reachable end instead of walking straight through water!
                    Vector3 reachEnd = _marchCorners[_marchCorners.Count - 1];
                    _marchTarget = new Vector2(CampaignReliefMath.ToMapX(reachEnd.x), CampaignReliefMath.ToMapY(reachEnd.z));
                }
            }
        }

        private void StepLordsNavMesh(float dt)
        {
            if (_state == null || _state.officers == null) return;
            float now = Time.unscaledTime;
            for (int i = 0; i < _state.officers.Count; i++)
            {
                LordData lord = _state.officers[i];
                if (lord.recovery > 0 || lord.capturedByPlayer) continue;
                if (lord.isPlayerClanParty && lord.clanStance == ClanPartyStance.EscortPlayer)
                {
                    float distToPlayer = CampaignRules.Distance(lord.x, lord.y, _state.player.x, _state.player.y);
                    if (distToPlayer <= 28f) continue; // Park cleanly beside player; never circle/jitter!
                    StepSingleEntityNavPath(
                        lord.id, "__escort__", ref lord.x, ref lord.y,
                        _state.player.x + 18f, _state.player.y + 10f,
                        CampaignRules.LordSpeed(_state, lord) * 1.35f, dt, now, _lordPaths, forceRepathDist: 24f);
                    continue;
                }
                CityData dest = _state.cities.Find(t => t.id == lord.destination);
                if (dest == null) continue;

                // Already arrived at destination city: hold cleanly outside plinth until SimulateWorldDay updates orders!
                if (CampaignRules.Distance(lord.x, lord.y, dest.x, dest.y) <= 24f)
                {
                    _lordPaths.Remove(lord.id);
                    continue;
                }

                float lx = lord.x, ly = lord.y;
                bool finished = StepSingleEntityNavPath(
                    lord.id, dest.id, ref lx, ref ly,
                    dest.x, dest.y,
                    CampaignRules.LordSpeed(_state, lord), dt, now, _lordPaths);
                lord.x = lx;
                lord.y = ly;
                if (finished && CampaignRules.Distance(lord.x, lord.y, dest.x, dest.y) <= 34f)
                {
                    // Close enough to city outskirts: snap cleanly within daily arrival threshold and wait!
                    _lordPaths.Remove(lord.id);
                }
            }
        }

        private void StepTradersNavMesh(float dt)
        {
            if (_state?.traders == null) return;
            float now = Time.unscaledTime;
            for (int i = 0; i < _state.traders.Count; i++)
            {
                TraderPartyData trd = _state.traders[i];
                if (trd == null || trd.recoveryDays > 0) continue;
                CityData dest = _state.cities.Find(t => t.id == trd.destCityId);
                if (dest == null) { EconomySystem.PickNextTraderDest(_state, trd, i); continue; }

                if (CampaignRules.Distance(trd.x, trd.y, dest.x, dest.y) <= 26f)
                {
                    EconomySystem.OnTraderArrive(_state, trd, dest);
                    _traderPaths.Remove(trd.id);
                    continue;
                }

                float tx = trd.x, ty = trd.y;
                bool finished = StepSingleEntityNavPath(
                    trd.id, dest.id, ref tx, ref ty,
                    dest.x, dest.y,
                    trd.speed, dt, now, _traderPaths);
                trd.x = tx;
                trd.y = ty;

                if (CampaignRules.Distance(trd.x, trd.y, dest.x, dest.y) <= (finished ? 34f : 26f))
                {
                    EconomySystem.OnTraderArrive(_state, trd, dest);
                    _traderPaths.Remove(trd.id);
                }
            }
        }

        private void StepBanditsNavMesh(float dt)
        {
            if (_state?.enemies == null || dt <= 0f) return;
            float now = Time.unscaledTime;
            for (int i = 0; i < _state.enemies.Count; i++)
            {
                EnemyParty band = _state.enemies[i];
                if (band == null) continue;
                BanditEcologySystem.DecideBanditBehavior(_state, band, i);

                float bx = band.x, by = band.y;
                if (CampaignRules.Distance(bx, by, band.targetX, band.targetY) <= 10f)
                {
                    _banditPaths.Remove(band.id);
                    continue;
                }

                Vector2 goal = new(band.targetX, band.targetY);
                float roadMult = 1.0f;
                Vector3 curW = new(CampaignReliefMath.ToWorldX(bx), 0f, CampaignReliefMath.ToWorldZ(by));
                if (_roadQuery != null) _roadQuery.Query(curW, out _, out roadMult);
                float spd = band.speed * Mathf.Max(1f, roadMult * 0.92f) * CampaignReliefMath.Unit;

                bool needRepath = !_banditPaths.TryGetValue(band.id, out var cached)
                    || cached.corners == null
                    || cached.idx >= cached.corners.Count
                    || (Vector2.Distance(cached.target, goal) > 22f && now >= cached.retryAt);

                if (needRepath)
                {
                    if (cached.corners != null && now < cached.retryAt) continue;
                    var corners = new List<Vector3>();
                    if (SampleWorldNavPoint(bx, by, out Vector3 sh, 12f) &&
                        SampleWorldNavPoint(goal.x, goal.y, out Vector3 dh, 14f) &&
                        UnityEngine.AI.NavMesh.CalculatePath(sh, dh, UnityEngine.AI.NavMesh.AllAreas, ScratchPath) &&
                        ScratchPath.corners.Length >= 2)
                    {
                        PopulateCleanCorners(ScratchPath.corners, corners);
                        cached = (goal, corners, corners.Count >= 2 ? 1 : 0, now + 0.55f);
                        _banditPaths[band.id] = cached;
                    }
                    else
                    {
                        // Unreachable target (e.g. across disconnected water) -> pick fresh nearby dry patrol target next tick!
                        band.targetX = bx;
                        band.targetY = by;
                        _banditPaths[band.id] = (new Vector2(bx, by), null, 0, now + 0.8f);
                        continue;
                    }
                }

                if (cached.corners == null || cached.idx >= cached.corners.Count) continue;
                Vector3 nextW = cached.corners[cached.idx];
                Vector3 toNext = new(nextW.x - curW.x, 0f, nextW.z - curW.z);
                float step = spd * dt;
                if (toNext.magnitude <= step + 0.14f)
                {
                    band.x = CampaignReliefMath.ToMapX(nextW.x);
                    band.y = CampaignReliefMath.ToMapY(nextW.z);
                    cached.idx++;
                    _banditPaths[band.id] = cached;
                }
                else
                {
                    Vector3 np = curW + toNext.normalized * step;
                    band.x = CampaignReliefMath.ToMapX(np.x);
                    band.y = CampaignReliefMath.ToMapY(np.z);
                }
            }
        }

        private bool StepSingleEntityNavPath(
            string id, string destKey, ref float mx, ref float my, float destX, float destY,
            float baseMapSpeed, float dt, float now,
            Dictionary<string, (string destId, List<Vector3> corners, int idx, float retryAt)> cache,
            float forceRepathDist = 0f)
        {
            Vector3 curW = new(CampaignReliefMath.ToWorldX(mx), 0f, CampaignReliefMath.ToWorldZ(my));
            float roadMult = 1.0f;
            if (_roadQuery != null) _roadQuery.Query(curW, out _, out roadMult);
            float worldSpeed = baseMapSpeed * roadMult * CampaignReliefMath.Unit;

            bool hasCached = cache.TryGetValue(id, out var cached);
            bool needRepath = !hasCached || cached.destId != destKey || cached.corners == null || cached.idx >= cached.corners.Count;
            if (!needRepath && forceRepathDist > 0f && now >= cached.retryAt && cached.corners.Count > 0)
            {
                Vector3 endW = cached.corners[cached.corners.Count - 1];
                if (CampaignRules.Distance(CampaignReliefMath.ToMapX(endW.x), CampaignReliefMath.ToMapY(endW.z), destX, destY) > forceRepathDist)
                    needRepath = true;
            }

            if (needRepath)
            {
                if (hasCached && now < cached.retryAt) return cached.corners == null || cached.idx >= cached.corners.Count;
                var corners = new List<Vector3>();
                if (SampleWorldNavPoint(mx, my, out Vector3 sh, 12f) &&
                    SampleWorldNavPoint(destX, destY, out Vector3 dh, 14f) &&
                    UnityEngine.AI.NavMesh.CalculatePath(sh, dh, UnityEngine.AI.NavMesh.AllAreas, ScratchPath) &&
                    ScratchPath.corners.Length >= 2)
                {
                    PopulateCleanCorners(ScratchPath.corners, corners);
                    cached = (destKey, corners, corners.Count >= 2 ? 1 : 0, now + 0.6f);
                    cache[id] = cached;
                }
                else
                {
                    // Fallback only if dry path is clear; never wade blindly through deep water!
                    float nx = mx, ny = my;
                    CampaignRules.MoveTowards(ref nx, ref ny, destX, destY, baseMapSpeed * dt);
                    if (CampaignReliefMath.WaterSdf(nx, ny) >= 2f) { mx = nx; my = ny; }
                    cache[id] = (destKey, null, 0, now + 1.2f);
                    return false;
                }
            }

            if (cached.corners == null || cached.idx >= cached.corners.Count) return true;
            Vector3 nextW = cached.corners[cached.idx];
            Vector3 toNext = new(nextW.x - curW.x, 0f, nextW.z - curW.z);
            float step = worldSpeed * dt;
            if (toNext.magnitude <= step + 0.14f)
            {
                mx = CampaignReliefMath.ToMapX(nextW.x);
                my = CampaignReliefMath.ToMapY(nextW.z);
                cached.idx++;
                cache[id] = cached;
                return cached.idx >= cached.corners.Count;
            }
            Vector3 np = curW + toNext.normalized * step;
            mx = CampaignReliefMath.ToMapX(np.x);
            my = CampaignReliefMath.ToMapY(np.z);
            return false;
        }

        private bool StepMarch(float dt)
        {
            _chaseRepathTimer = Mathf.Max(0f, _chaseRepathTimer - dt);
            Vector2? chaseGoal = null;
            if (!string.IsNullOrEmpty(_chaseBanditId))
            {
                EnemyParty b = _state.enemies.Find(x => x.id == _chaseBanditId);
                if (b != null) chaseGoal = new Vector2(b.x, b.y);
                else _chaseBanditId = "";
            }
            else if (!string.IsNullOrEmpty(_chaseLordId))
            {
                LordData l = _state.officers.Find(x => x.id == _chaseLordId && x.recovery <= 0 && !x.capturedByPlayer);
                if (l != null) chaseGoal = new Vector2(l.x, l.y);
                else _chaseLordId = "";
            }
            else if (!string.IsNullOrEmpty(_chaseTraderId))
            {
                TraderPartyData trd = _state.traders?.Find(x => x.id == _chaseTraderId && x.recoveryDays <= 0);
                if (trd != null) chaseGoal = new Vector2(trd.x, trd.y);
                else _chaseTraderId = "";
            }
            if (chaseGoal.HasValue)
            {
                bool needChaseRepath = _marchCorners.Count <= _marchCornerIdx
                    || (_chaseRepathTimer <= 0f && Vector2.Distance(_lastChaseGoal, chaseGoal.Value) > 10f);
                if (needChaseRepath)
                {
                    _lastChaseGoal = chaseGoal.Value;
                    _chaseRepathTimer = 0.25f;
                    SetNavDestination(chaseGoal.Value);
                }
            }

            if (!_marchTarget.HasValue)
            {
                _currentRoadTier = RoadTier.Wilderness;
                _currentRoadSpeedMult = 1.0f;
                return false;
            }

            // Real-time O(1) road speed multiplier (Main Highway 1.45x / Dirt Road 1.25x / Wilderness 1.0x)
            Vector3 curW = new(CampaignReliefMath.ToWorldX(_state.player.x), 0.6f, CampaignReliefMath.ToWorldZ(_state.player.y));
            if (_roadQuery != null)
                _currentRoadTier = _roadQuery.Query(curW, out _, out _currentRoadSpeedMult);
            else
                _currentRoadSpeedMult = 1.0f;

            float baseSpeed = CampaignRules.GetTravelInfo(_state, _state.player.x, _state.player.y).Speed;
            float speed = baseSpeed * _currentRoadSpeedMult;
            bool arrived = false;

            if (_marchCorners.Count > _marchCornerIdx)
            {
                Vector3 nextCorner = _marchCorners[_marchCornerIdx];
                Vector2 nextMap = new(CampaignReliefMath.ToMapX(nextCorner.x), CampaignReliefMath.ToMapY(nextCorner.z));
                float px = _state.player.x, py = _state.player.y;
                if (CampaignRules.MoveTowards(ref px, ref py, nextMap.x, nextMap.y, speed * dt))
                {
                    _marchCornerIdx++;
                    if (_marchCornerIdx >= _marchCorners.Count) arrived = true;
                }
                _state.player.x = px;
                _state.player.y = py;
            }
            else
            {
                float px = _state.player.x, py = _state.player.y;
                arrived = CampaignRules.MoveTowards(ref px, ref py, _marchTarget.Value.x, _marchTarget.Value.y, speed * dt);
                _state.player.x = px;
                _state.player.y = py;
            }

            StepLordsNavMesh(dt);
            StepTradersNavMesh(dt);
            StepBanditsNavMesh(dt);
            _state.elapsed += dt;
            while (_state.elapsed >= CampaignConstants.DaySeconds)
            {
                _state.elapsed -= CampaignConstants.DaySeconds;
                string warn = CampaignRules.AdvanceDay(_state, true);
                if (!string.IsNullOrEmpty(warn)) ShowToast(warn, 2.8f);
                RefreshTopBar();
            }

            mapView?.FollowPlayerIfNearEdge();

            // Check bandit encounter
            for (int i = 0; i < _state.enemies.Count; i++)
            {
                EnemyParty e = _state.enemies[i];
                if (CampaignRules.Distance(_state.player.x, _state.player.y, e.x, e.y) <= 28f)
                {
                    StopMarch();
                    EngageEnemy(e, BattleModeKind.CampaignField, FactionId.Bandit);
                    return false;
                }
            }

            // Check lord encounter (if chasing or hostile)
            for (int i = 0; i < _state.officers.Count; i++)
            {
                LordData l = _state.officers[i];
                if (l.recovery > 0 || l.capturedByPlayer) continue;
                bool isHostile = !l.isPlayerClanParty && _state.hasPledge && _state.pledge != l.faction;
                if (isHostile && l.id == _parleyCooldownLordId && _parleyCooldownTimer > 0f) continue;
                if ((_chaseLordId == l.id || isHostile) && CampaignRules.Distance(_state.player.x, _state.player.y, l.x, l.y) <= 30f)
                {
                    StopMarch();
                    OpenLordDialogue(l, allowChase: false);
                    return false;
                }
            }

            // Check chased trader encounter
            if (!string.IsNullOrEmpty(_chaseTraderId) && _state.traders != null)
            {
                TraderPartyData trd = _state.traders.Find(x => x.id == _chaseTraderId && x.recoveryDays <= 0);
                if (trd != null && CampaignRules.Distance(_state.player.x, _state.player.y, trd.x, trd.y) <= 32f)
                {
                    StopMarch();
                    OpenTraderModal(trd);
                    return false;
                }
            }

            // Check lair assault arrival
            if (!string.IsNullOrEmpty(_arrivalLairId) && _state.lairs != null)
            {
                BanditLairData lair = _state.lairs.Find(x => x.id == _arrivalLairId);
                if (lair == null) _arrivalLairId = "";
                else if (CampaignRules.Distance(_state.player.x, _state.player.y, lair.x, lair.y) <= 36f)
                {
                    StopMarch();
                    EngageEnemy(BanditEcologySystem.BuildLairAssaultEnemy(lair), BattleModeKind.CampaignField, FactionId.Bandit);
                    return false;
                }
            }

            // Check city arrival
            if (_arrivalCity != null && CampaignRules.Distance(_state.player.x, _state.player.y, _arrivalCity.x, _arrivalCity.y) <= 38f)
            {
                CityData city = _arrivalCity;
                TownTab tab = _arrivalTab;
                bool atk = _arrivalAttack;
                bool enterCity = _arrivalEnterCity;
                bool raidVil = _arrivalRaidVillage;
                _state.player.x = city.x;
                _state.player.y = city.y;
                StopMarch();
                if (raidVil && city.kind == SettlementKind.Village)
                {
                    LaunchVillageRaid(city);
                }
                else if (atk || CampaignRules.IsHostile(_state, city))
                {
                    EngageCity(city);
                }
                else if (enterCity)
                {
                    EnterCityScene(city);
                }
                else
                {
                    OpenTown(city, tab);
                }
                return false;
            }

            if (arrived)
            {
                StopMarch();
            }
            return true;
        }

        private void StepWait(float scaledDt)
        {
            StepLordsNavMesh(scaledDt);
            StepTradersNavMesh(scaledDt);
            StepBanditsNavMesh(scaledDt);
            _state.elapsed += scaledDt;
            while (_state.elapsed >= CampaignConstants.DaySeconds)
            {
                _state.elapsed -= CampaignConstants.DaySeconds;
                string warn = CampaignRules.AdvanceDay(_state, false);
                if (!string.IsNullOrEmpty(warn)) ShowToast(warn, 2.8f);
                RefreshTopBar();
            }

            // Check enemy encounters while waiting in place
            for (int i = 0; i < _state.enemies.Count; i++)
            {
                EnemyParty e = _state.enemies[i];
                if (CampaignRules.Distance(_state.player.x, _state.player.y, e.x, e.y) <= 28f)
                {
                    StopMarch();
                    EngageEnemy(e, BattleModeKind.CampaignField, FactionId.Bandit);
                    return;
                }
            }
            for (int i = 0; i < _state.officers.Count; i++)
            {
                LordData l = _state.officers[i];
                if (l.recovery > 0 || l.capturedByPlayer) continue;
                bool isHostile = !l.isPlayerClanParty && _state.hasPledge && _state.pledge != l.faction;
                if (isHostile && l.id == _parleyCooldownLordId && _parleyCooldownTimer > 0f) continue;
                if (isHostile && CampaignRules.Distance(_state.player.x, _state.player.y, l.x, l.y) <= 30f)
                {
                    StopMarch();
                    OpenLordDialogue(l, allowChase: false);
                    return;
                }
            }
        }

        public void SetWaitSpeed(float speed)
        {
            if (speed > 0.01f)
            {
                _marchTarget = null;
                _marchCorners.Clear();
                _marchCornerIdx = 0;
                _arrivalCity = null;
                _arrivalEnterCity = false;
                _arrivalRaidVillage = false;
                _arrivalLairId = "";
                _chaseLordId = "";
                _chaseBanditId = "";
                _chaseTraderId = "";
            }
            _waitSpeed = Mathf.Max(0f, speed);
            RefreshTopBar();
        }

        public void StopMarch()
        {
            _waitSpeed = 0f;
            _marchTarget = null;
            _marchCorners.Clear();
            _marchCornerIdx = 0;
            _arrivalCity = null;
            _arrivalEnterCity = false;
            _arrivalRaidVillage = false;
            _arrivalLairId = "";
            _chaseLordId = "";
            _chaseBanditId = "";
            _chaseTraderId = "";
            _runtime?.Checkpoint();
            RefreshTopBar();
        }

        private void WaitOneDay()
        {
            StopMarch();
            string warn = CampaignRules.AdvanceDay(_state, false);
            _runtime?.Checkpoint();
            ShowToast(string.IsNullOrEmpty(warn) ? $"驻留一日，现为第 {_state.day} 日。" : warn, 2.5f);
            RefreshTopBar();
            RefreshNameplates();
        }

        private void MarchNearestBandit()
        {
            EnemyParty near = CampaignRules.NearestBandit(_state, _state.player.x, _state.player.y);
            if (near == null) { ShowToast("三路匪患已平！可投军夺城。", 2.4f); return; }
            MarchToBandit(near);
        }

        private void MarchToBandit(EnemyParty e)
        {
            CloseModal();
            _arrivalCity = null;
            _arrivalRaidVillage = false;
            _arrivalLairId = "";
            _chaseLordId = "";
            _chaseBanditId = e.id;
            SetNavDestination(new Vector2(e.x, e.y));
            GameAudioManager.FindExisting()?.PlayUi(UiSoundKind.March);
            ShowToast($"进军追击：{e.name}", 1.8f);
        }

        private void MarchToLair(BanditLairData lair)
        {
            if (lair == null) return;
            CloseModal();
            _arrivalCity = null;
            _arrivalRaidVillage = false;
            _chaseBanditId = "";
            _chaseLordId = "";
            _chaseTraderId = "";
            if (CampaignRules.Distance(_state.player.x, _state.player.y, lair.x, lair.y) <= 42f)
            {
                StopMarch();
                EngageEnemy(BanditEcologySystem.BuildLairAssaultEnemy(lair), BattleModeKind.CampaignField, FactionId.Bandit);
                return;
            }
            _arrivalLairId = lair.id;
            SetNavDestination(new Vector2(lair.x, lair.y));
            GameAudioManager.FindExisting()?.PlayUi(UiSoundKind.March);
            ShowToast($"大军开拔清剿匪巢：{lair.name}！", 2.0f);
        }

        private void LaunchVillageRaid(CityData village)
        {
            if (village == null) return;
            string pen = BanditEcologySystem.ApplyVillageRaidPenalty(_state, village);
            if (!string.IsNullOrEmpty(pen)) ShowToast(pen, 3.2f);
            EnemyParty militia = BanditEcologySystem.BuildVillageMilitiaEnemy(village);
            BattleLaunchRequest req = CampaignRules.BuildBattleRequest(_state, militia, BattleModeKind.CampaignField, BattleFieldKind.Village, village.faction);
            _runtime?.LaunchBattle(req);
        }

        private void MarchToCity(CityData city, TownTab tab, bool attack, bool enterCityScene = false)
        {
            CloseModal();
            _chaseBanditId = "";
            _chaseLordId = "";
            if (CampaignRules.Distance(_state.player.x, _state.player.y, city.x, city.y) <= 44f)
            {
                _state.player.x = city.x;
                _state.player.y = city.y;
                StopMarch();
                if (attack || CampaignRules.IsHostile(_state, city)) EngageCity(city);
                else if (enterCityScene) EnterCityScene(city);
                else OpenTown(city, tab);
                return;
            }
            _arrivalCity = city;
            _arrivalTab = tab;
            _arrivalAttack = attack;
            _arrivalEnterCity = enterCityScene;
            SetNavDestination(new Vector2(city.x, city.y));
            GameAudioManager.FindExisting()?.PlayUi(UiSoundKind.March);
            ShowToast(attack
                ? $"大军开拔攻打{city.name}！"
                : (enterCityScene ? $"行军前往{city.name}进城建造…" : $"行军前往{city.name}…"), 1.8f);
        }

        private void EnterCityScene(CityData city)
        {
            CloseModal();
            CloseCitySidebar();
            if (city != null)
            {
                string qMsg = NobleSystem.OnCityVisited(_state, city);
                if (!string.IsNullOrEmpty(qMsg) && _runtime != null) _runtime.LastToast = qMsg;
                _runtime?.EnterCity(city.id);
            }
        }

        private void OpenTown(CityData city, TownTab tab)
        {
            CloseModal();
            if (city != null)
            {
                string qMsg = NobleSystem.OnCityVisited(_state, city);
                if (!string.IsNullOrEmpty(qMsg)) ShowToast(qMsg, 3.6f);
            }
            _state.paused = true;
            _runtime?.Checkpoint();
            _townPanel?.Open(_state, city, tab);
        }

        private void EngageEnemy(EnemyParty enemy, BattleModeKind mode, FactionId faction)
        {
            BattleFieldKind field = mode == BattleModeKind.CampaignSiege
                ? BattleFieldKind.Siege
                : CampaignReliefMath.EncounterField(_state, new Vector2(_state.player.x, _state.player.y), new Vector2(enemy.x, enemy.y));
            _runtime?.LaunchBattle(CampaignRules.BuildBattleRequest(_state, enemy, mode, field, faction));
        }

        private void EngageLord(LordData lord)
        {
            EngageEnemy(lord.ToEnemyParty(), BattleModeKind.CampaignField, lord.faction);
        }

        private void EngageCity(CityData city)
        {
            EngageEnemy(CampaignRules.CreateCityArmy(city), BattleModeKind.CampaignSiege, city.faction);
        }

        private void LaunchHulao() => _runtime?.LaunchBattle(CampaignRules.BuildHulaoRequest(_state));
        private void LaunchCourt() => _runtime?.LaunchBattle(CampaignRules.BuildCourtRequest(_state));
        private void LaunchMuster(BattleFieldKind field) => _runtime?.LaunchBattle(CampaignRules.BuildMusterRequest(_state, field, 500));

        // -------------------- Modals --------------------

        private void OpenModal(string title)
        {
            CloseCitySidebar();
            StopMarch();
            _state.paused = true;
            _modalTitle.text = title;
            UiSkin.ClearChildren(_modalBody);
            _modalScrim.SetActive(true);
        }

        private void CloseModal()
        {
            if (_modalScrim != null) _modalScrim.SetActive(false);
            if (_state != null) _state.paused = false;
        }

        private void AddModalText(string text, float height = 34f, int size = 15, Color? color = null)
        {
            RectTransform r = UiSkin.AddFixedRow(_modalBody, "Line", height, 6f);
            Text t = _skin.Label(r, text, size, color ?? UiSkin.Parchment, TextAnchor.MiddleLeft, false, true);
            UiSkin.SetFlex(t, 1f);
        }

        private void CloseCitySidebar()
        {
            _selectedCity = null;
            _citySidebarEtaText = null;
            if (_citySidebarGo != null) _citySidebarGo.SetActive(false);
        }

        private void AddSidebarText(string text, float height = 24f, int size = 13, Color? color = null)
        {
            RectTransform r = UiSkin.AddFixedRow(_citySidebarBody, "SbLine", height, 4f);
            Text t = _skin.Label(r, text, size, color ?? UiSkin.Parchment, TextAnchor.MiddleLeft, false, true);
            UiSkin.SetFlex(t, 1f);
        }

        private void OpenCitySidebar(CityData city)
        {
            if (city == null || _citySidebarGo == null) return;
            CloseModal();
            _selectedCity = city;
            city.Ensure();
            UiSkin.ClearChildren(_citySidebarBody);

            _citySidebarTitle.text = $"[{CampaignCatalog.SettlementLabel(city.kind)}] {CampaignCatalog.FactionBanner(city.faction)} · {city.name}";

            GoodKind spec = CampaignRules.Specialty(city);
            MarketQuote m = CampaignRules.GetMarket(city, spec);
            float dist = CampaignRules.Distance(_state.player.x, _state.player.y, city.x, city.y);
            float eta = CampaignRules.EtaSeconds(_state, city.x, city.y);
            bool hostile = CampaignRules.IsHostile(_state, city);
            bool owned = CampaignRules.IsPlayerOwnedCity(_state, city);
            bool atGate = dist <= 44f;
            int tier = city.citySummary != null ? city.citySummary.cityTier : 1;

            RectTransform etaRow = UiSkin.AddFixedRow(_citySidebarBody, "Eta", 24f, 4f);
            _citySidebarEtaText = _skin.Label(etaRow, FormatSidebarEta(city, atGate, eta, hostile), 13, UiSkin.Parchment, TextAnchor.MiddleLeft, true, false);
            UiSkin.SetFlex(_citySidebarEtaText, 1f);

            AddSidebarText(
                owned ? "★ 己方领地" : (hostile ? "敌境城池" : "中立 / 友邦"),
                22f, 12, owned ? UiSkin.BrassBright : UiSkin.Muted);

            if (HanRecords.Cities.TryGetValue(city.id, out var region))
                AddSidebarText($"{region.province} · {region.seat}　农 +{region.farm / 150}粮　商 +{region.trade / 100}资", 22f, 12, UiSkin.Muted);

            AddSidebarText($"守军 {city.garrison} 人　{tier}级城　繁荣 {city.prosperity:F0}" + (city.festival > 0 ? $"　<color=#F0C86E>灯市剩{city.festival}日</color>" : ""), 22f, 13);
            AddSidebarText($"特产 <b>{CampaignCatalog.Wares[(int)spec].Name}</b> {EconomySystem.FormatPriceDeltaRich(m.DeltaPct)}：买 {m.BuyPrice} / 卖 {m.SellPrice} · 库存 {m.Stock}", 24f, 13, UiSkin.BrassBright);

            if (city.wounded.Total + city.recovered.Total > 0)
                AddSidebarText($"伤兵营：疗养 {city.wounded.Total} · 待归队 {city.recovered.Total}", 22f, 12, UiSkin.Jade);

            if (hostile)
            {
                if (CampaignRules.WallBonus(city.id) > 0)
                    AddSidebarText($"城防坚固 · 攻城耗时 +{CampaignRules.WallBonus(city.id)}%", 22f, 12, UiSkin.Crimson);

                RectTransform atkRow = UiSkin.AddFixedRow(_citySidebarBody, "AtkAct", 44f, 6f);
                UiSkin.SetFlex(_skin.Btn(atkRow, "出兵攻城", UiSkin.Crimson, () => MarchToCity(city, TownTab.Market, true, false), 14, UiSkin.BrassBright, UiSkin.Brass), 1f);
                if (city.kind == SettlementKind.Village)
                {
                    RectTransform raidRow = UiSkin.AddFixedRow(_citySidebarBody, "RaidVilHostile", 38f, 6f);
                    int cd = BanditEcologySystem.VillageRaidCooldownLeft(_state, city);
                    Button rBtn = _skin.Btn(raidRow, cd > 0 ? $"焦土未复（剩{cd}日）" : "劫掠敌村",
                        cd > 0 ? UiSkin.Slate : UiSkin.Crimson, () => OpenVillageRaidModal(city), 13, cd > 0 ? UiSkin.Muted : UiSkin.BrassBright);
                    rBtn.interactable = cd <= 0;
                    UiSkin.SetFlex(rBtn, 1f);
                }
            }
            else
            {
                Branch local = CampaignRules.LocalBranch(city);
                string troop = CampaignCatalog.Units[(int)local].Name;
                AddSidebarText($"乡勇：{troop}八折（{CampaignRules.RecruitCost(city, local)}资/人 · 可招{CampaignRules.RecruitLimit(_state, city, local)}）", 22f, 12, UiSkin.Muted);

                // Unified CityBuilder entry: autonomous construction unlocked ONLY on player-owned territory!
                RectTransform enterRow = UiSkin.AddFixedRow(_citySidebarBody, "EnterCityAct", 42f, 6f);
                string enterLabel = owned ? "入城治政" : "入城巡游";
                Color enterBg = owned ? UiSkin.GoldBtn : UiSkin.Slate;
                Color enterTxt = owned ? UiSkin.BrassBright : UiSkin.Parchment;
                UiSkin.SetFlex(_skin.Btn(enterRow, enterLabel, enterBg, () => MarchToCity(city, TownTab.Market, false, enterCityScene: true), 14, enterTxt, UiSkin.Brass), 1f);

                AddSidebarText("城务", 22f, 12, UiSkin.Brass);

                // 2-column quick action grid covering trade, barracks, shipments, inn, hall, horses, smith, pack
                (string label, TownTab tab, Color col, bool instantPack)[] quickActs =
                {
                    ("西市 · 贸易", TownTab.Market, UiSkin.GoldBtn, false),
                    ("军营 · 募兵", TownTab.Barracks, UiSkin.Jade, false),
                    ("会馆 · 商路", TownTab.Shipments, UiSkin.Cobalt, false),
                    ("客舍 · 休整", TownTab.Inn, UiSkin.LacquerCard, false),
                    ("府衙 · 政务", TownTab.Hall, UiSkin.LacquerCard, false),
                    ("马厩 · 战马", TownTab.Horses, UiSkin.LacquerCard, false),
                    ("铁匠铺", TownTab.Smith, UiSkin.LacquerCard, false),
                    ("行囊 · 披挂", TownTab.Pack, UiSkin.Slate, true),
                };
                for (int i = 0; i < quickActs.Length; i += 2)
                {
                    RectTransform qRow = UiSkin.AddFixedRow(_citySidebarBody, "QuickRow_" + i, 38f, 6f);
                    for (int k = 0; k < 2 && i + k < quickActs.Length; k++)
                    {
                        var act = quickActs[i + k];
                        Action onClick = act.instantPack
                            ? () => OpenTown(null, TownTab.Pack)
                            : () => MarchToCity(city, act.tab, false, enterCityScene: false);
                        Color textCol = act.col == UiSkin.GoldBtn ? UiSkin.BrassBright : UiSkin.Parchment;
                        UiSkin.SetFlex(_skin.Btn(qRow, act.label, act.col, onClick, 13, textCol, UiSkin.BrassDim), 1f);
                    }
                }

                if (city.kind == SettlementKind.Village && !owned)
                {
                    int cd = BanditEcologySystem.VillageRaidCooldownLeft(_state, city);
                    RectTransform raidRow = UiSkin.AddFixedRow(_citySidebarBody, "RaidVilPeace", 36f, 6f);
                    Button rBtn = _skin.Btn(raidRow, cd > 0 ? $"焦土未复（剩{cd}日）" : "强行劫掠村庄",
                        UiSkin.LacquerCard, () => OpenVillageRaidModal(city), 12, cd > 0 ? UiSkin.Muted : new Color(1f, 0.56f, 0.48f), UiSkin.Crimson);
                    rBtn.interactable = cd <= 0;
                    UiSkin.SetFlex(rBtn, 1f);
                }
            }

            _citySidebarGo.SetActive(true);
            GameAudioManager.FindExisting()?.PlayUi(UiSoundKind.Click);
        }

        private static string FormatSidebarEta(CityData city, bool atGate, float eta, bool hostile)
        {
            if (hostile) return $"<color=#FF8870>敌境</color> · 行程 {eta:F1} 秒";
            return atGate
                ? "<color=#7BE0B8>已抵城下</color>"
                : $"<color=#7BE0B8>可入城</color> · 行程 {eta:F1} 秒";
        }

        public void OpenOpeningPrologue()
        {
            if (_dialogue == null || _state == null) return;
            CloseModal();
            CloseCitySidebar();
            StopMarch();
            DialogueGraph graph = StoryDialogueCatalog.BuildOpeningPrologue(_state);
            var ctx = new DialogueContext
            {
                State = _state,
                OnStateChanged = () =>
                {
                    RefreshTopBar();
                    RefreshNameplates();
                },
                OnToast = msg => ShowToast(msg, 3.2f),
                OnDialogueEnded = () =>
                {
                    RefreshTopBar();
                    _runtime?.Checkpoint();
                }
            };
            _dialogue.Open(graph, ctx);
        }

        public void OpenLordDialogue(LordData lord, bool allowChase = true)
        {
            if (lord == null || _state == null) return;
            if (_dialogue == null)
            {
                OpenLordModalLegacy(lord);
                return;
            }
            CloseModal();
            CloseCitySidebar();
            StopMarch();

            bool near = CampaignRules.Distance(_state.player.x, _state.player.y, lord.x, lord.y) <= 45f;
            DialogueGraph graph = LordDialogueFactory.BuildForLord(_state, lord, allowChase && !near);
            if (graph == null) return;

            var ctx = new DialogueContext
            {
                State = _state,
                Lord = lord,
                OnStateChanged = () =>
                {
                    RefreshTopBar();
                    RefreshNameplates();
                },
                OnEngageLord = target => EngageLord(target),
                OnChaseLord = target =>
                {
                    _chaseLordId = target.id;
                    SetNavDestination(new Vector2(target.x, target.y));
                },
                OnToast = msg => ShowToast(msg, 3.4f),
                OnDialogueEnded = () =>
                {
                    bool hostile = !lord.isPlayerClanParty && _state.hasPledge && _state.pledge != lord.faction;
                    if (hostile)
                    {
                        _parleyCooldownLordId = lord.id;
                        _parleyCooldownTimer = 4.0f;
                    }
                    RefreshTopBar();
                    RefreshNameplates();
                    _runtime?.Checkpoint();
                }
            };
            _dialogue.Open(graph, ctx);
        }

        private void OpenLordModal(LordData lord) => OpenLordDialogue(lord, allowChase: true);

        public void OpenLairModal(BanditLairData lair)
        {
            if (lair == null || _state == null) return;
            lair.Ensure();
            BanditArchetypeInfo info = BanditEcologySystem.GetInfo(lair.kind);
            var affected = new List<string>();
            for (int i = 0; i < _state.cities.Count; i++)
            {
                if (_state.cities[i].kind != SettlementKind.Relic &&
                    CampaignRules.Distance(_state.cities[i].x, _state.cities[i].y, lair.x, lair.y) <= BanditEcologySystem.LairInfluenceRange)
                    affected.Add(_state.cities[i].name);
            }

            OpenModal($"匪巢 · {lair.name}");
            AddModalText($"<b><color=#F26E5B>{info.Name}</color></b>（{info.Title}）　守匪约 <b>{Mathf.RoundToInt(lair.strength)}</b> 人　赃款 <b><color=#E8CA88>{lair.purse} 资</color></b>", 30f, 15);
            AddModalText(info.Lore, 26f, 13, UiSkin.Muted);
            if (affected.Count > 0)
                AddModalText($"受祸聚落：<b>{string.Join("、", affected)}</b>（端巢繁荣 +6 · 声望 +8）", 30f, 13, UiSkin.Parchment);

            RectTransform row = UiSkin.AddFixedRow(_modalBody, "LairActs", 44f, 10f);
            UiSkin.SetFlex(_skin.Btn(row, "强攻端巢", UiSkin.Crimson, () => MarchToLair(lair), 15, UiSkin.BrassBright, UiSkin.Brass), 1f);
            UiSkin.SetFlex(_skin.Btn(row, "撤回", UiSkin.Slate, CloseModal, 14), 0.6f);
        }

        private void OpenBanditModal(EnemyParty band)
        {
            if (band == null || _state == null) return;
            band.Ensure();
            BanditArchetypeInfo info = BanditEcologySystem.GetInfo(band.banditKind);
            OpenModal($"劫掠匪帮 · {band.name}");
            AddModalText($"类型：<b>{info.Title}</b>　兵力 <b>{band.troops.Total}</b> 人　当前态势：<color=#E8CA88>{BanditEcologySystem.AiModeLabel(band.aiMode)}</color>", 30f, 14);
            AddModalText(info.Lore, 26f, 13, UiSkin.Muted);

            if (band.HasStolenLoot)
            {
                var loot = new List<string>();
                if (band.lootPurse > 0) loot.Add($"赃银 {band.lootPurse} 资");
                for (int i = 0; i < CampaignConstants.GoodCount; i++)
                {
                    int q = band.lootCargo[(GoodKind)i];
                    if (q > 0) loot.Add($"{CampaignCatalog.Wares[i].Name} ×{q}");
                }
                AddModalText($"<color=#52E088><b>[满载赃物]</b></color> 随身携有：{string.Join(" · ", loot)}（剿灭可追缴！）", 34f, 14);
            }
            else
            {
                AddModalText("随身仅有少量银钱，击败可获战利品与全军历练。", 26f, 13, UiSkin.Muted);
            }

            RectTransform row = UiSkin.AddFixedRow(_modalBody, "BanditActs", 44f, 10f);
            UiSkin.SetFlex(_skin.Btn(row, "追击剿灭", UiSkin.Crimson, () => MarchToBandit(band), 15, UiSkin.BrassBright), 1f);
            UiSkin.SetFlex(_skin.Btn(row, "暂不理会", UiSkin.Slate, CloseModal, 14), 0.6f);
        }

        private void OpenVillageRaidModal(CityData village)
        {
            if (village == null || _state == null) return;
            int cd = BanditEcologySystem.VillageRaidCooldownLeft(_state, village);
            if (cd > 0)
            {
                ShowToast($"{village.name}已被洗劫一空，还需 {cd} 日才能恢复。", 2.8f);
                return;
            }
            int militia = BanditEcologySystem.EstimateVillageMilitia(village);
            bool atWar = CampaignRules.IsHostile(_state, village);

            OpenModal($"劫掠 · {village.name}");
            AddModalText($"护村民兵约 <b>{militia}</b> 人 · 繁荣 <b>{village.prosperity:F0}</b>", 28f, 14, UiSkin.BrassBright);
            AddModalText(
                atWar
                    ? $"<color=#52E088>敌境村落 · 胜后夺粮掠货，村落焦土 7 日，附近敌将可能驰援。</color>"
                    : $"<color=#F26E5B>和平村落 · 强行洗劫将致声望 -6、{CampaignCatalog.FactionBanner(village.faction)}诸将好感 -6，并招致追兵。</color>",
                38f, 13);

            RectTransform row = UiSkin.AddFixedRow(_modalBody, "RaidVilActs", 44f, 10f);
            UiSkin.SetFlex(_skin.Btn(row, "发兵劫掠", UiSkin.Crimson, () =>
            {
                CloseModal();
                if (CampaignRules.Distance(_state.player.x, _state.player.y, village.x, village.y) <= 44f)
                {
                    StopMarch();
                    LaunchVillageRaid(village);
                }
                else
                {
                    _arrivalCity = village;
                    _arrivalRaidVillage = true;
                    _arrivalAttack = false;
                    _arrivalEnterCity = false;
                    _arrivalLairId = "";
                    SetNavDestination(new Vector2(village.x, village.y));
                    ShowToast($"发兵前往劫掠{village.name}…", 2.0f);
                }
            }, 15, UiSkin.BrassBright), 1f);
            UiSkin.SetFlex(_skin.Btn(row, "作罢", UiSkin.Slate, CloseModal, 14), 0.6f);
        }

        private void OpenTraderModal(TraderPartyData trader)
        {
            if (trader == null || _state == null) return;
            trader.Ensure();
            CityData dest = _state.cities.Find(t => t.id == trader.destCityId);
            CityData from = _state.cities.Find(t => t.id == trader.fromCityId);
            string route = $"{(from != null ? from.name : "出发地")} → {(dest != null ? dest.name : "下一城")}";
            bool isClan = trader.kind == TraderKind.PlayerClanCaravan;
            bool isVillager = trader.kind == TraderKind.VillagerConvoy;
            float dist = CampaignRules.Distance(_state.player.x, _state.player.y, trader.x, trader.y);
            bool near = dist <= 48f;

            string titlePrefix = isClan ? "家族商队" : (isVillager ? "运粮村民" : "远行商队");
            OpenModal($"{titlePrefix} · {trader.name}");
            AddModalText($"阵营：{CampaignCatalog.FactionBanner(trader.faction)}　护卫 <b>{trader.troops.Total}</b> 人　商路：<b>{route}</b>　随行银钱 {trader.purse} 资", 30f, 14, UiSkin.BrassBright);

            if (isClan)
            {
                AddModalText($"累计净利 <b><color=#52E088>+{trader.totalProfit} 资</color></b> · 最近 +{trader.lastDailyProfit} 资", 28f, 14, UiSkin.Parchment);
                string compId = trader.leaderCompanionId;
                RectTransform cRow = UiSkin.AddFixedRow(_modalBody, "ClanCaravanActs", 44f, 8f);
                UiSkin.SetFlex(_skin.Btn(cRow, $"召回商队 (+{EconomySystem.DispatchCaravanCost / 2}资)", UiSkin.GoldBtn, () =>
                {
                    ShowToast(EconomySystem.RecallClanCaravan(_state, compId), 3.4f);
                    CloseModal();
                    RefreshTopBar();
                    RefreshNameplates();
                }, 14, UiSkin.BrassBright), 1f);
                return;
            }

            // Build carried cargo summary
            var cargoItems = new List<string>();
            for (int i = 0; i < CampaignConstants.GoodCount; i++)
            {
                int cnt = trader.cargo[(GoodKind)i];
                if (cnt > 0) cargoItems.Add($"{CampaignCatalog.Wares[i].Name} ×{cnt}");
            }
            AddModalText("随车货物：" + (cargoItems.Count > 0 ? string.Join(" · ", cargoItems) : "空车返程"), 28f, 13, UiSkin.Parchment);

            if (!near)
            {
                AddModalText($"距离该商队尚有 {dist:F0} 里，需行军追上后方可路边交易或拦截。", 28f, 13, UiSkin.Muted);
                RectTransform chaseRow = UiSkin.AddFixedRow(_modalBody, "ChaseTrader", 44f, 10f);
                UiSkin.SetFlex(_skin.Btn(chaseRow, "纵马追上商队", UiSkin.GoldBtn, () =>
                {
                    CloseModal();
                    _chaseTraderId = trader.id;
                    SetNavDestination(new Vector2(trader.x, trader.y));
                    ShowToast($"正在追赶 {trader.name}…", 2.0f);
                }, 14, UiSkin.BrassBright), 1f);
                return;
            }

            // Roadside trading right on the road!
            AddModalText($"<b>路边交易</b>（货舱 {CampaignRules.CargoLoad(_state)}/{CampaignRules.CargoHoldCapacity(_state)} · 商队现银 {trader.purse} 资）", 26f, 14, UiSkin.Brass);
            for (int i = 0; i < CampaignConstants.GoodCount; i++)
            {
                GoodKind g = (GoodKind)i;
                int tStock = trader.cargo[g];
                int pStock = _state.cargo[g];
                if (tStock <= 0 && pStock <= 0) continue;
                int buyU = EconomySystem.RoadTradeUnitPrice(_state, trader, g, true);
                int sellU = EconomySystem.RoadTradeUnitPrice(_state, trader, g, false);
                RectTransform r = UiSkin.AddFixedRow(_modalBody, "RoadTrade_" + i, 38f, 6f);
                Text lbl = _skin.Label(r, $"<b>{CampaignCatalog.Wares[i].Name}</b>　商队存 {tStock}（买 {buyU}） · 我有 {pStock}（卖 {sellU}）", 13, UiSkin.Parchment);
                UiSkin.SetFlex(lbl, 1f);

                GoodKind capturedG = g;
                Button bBtn = _skin.Btn(r, "买×1", tStock > 0 ? UiSkin.GoldBtn : UiSkin.Slate, () =>
                {
                    ShowToast(EconomySystem.ExecuteRoadTrade(_state, trader, capturedG, true, 1), 2.4f);
                    RefreshTopBar();
                    OpenTraderModal(trader);
                }, 12, tStock > 0 ? UiSkin.BrassBright : UiSkin.Muted);
                bBtn.interactable = tStock > 0;
                UiSkin.SetFlex(bBtn, 0f, 66f);

                Button sBtn = _skin.Btn(r, "卖×1", pStock > 0 ? UiSkin.Jade : UiSkin.Slate, () =>
                {
                    ShowToast(EconomySystem.ExecuteRoadTrade(_state, trader, capturedG, false, 1), 2.4f);
                    RefreshTopBar();
                    OpenTraderModal(trader);
                }, 12);
                sBtn.interactable = pStock > 0;
                UiSkin.SetFlex(sBtn, 0f, 66f);
            }

            // Rob or let pass (Webband #22)
            bool atWar = _state.hasPledge && _state.pledge != trader.faction;
            AddModalText(
                atWar
                    ? $"<color=#52E088>我军与{CampaignCatalog.FactionBanner(trader.faction)}正处交战，截击此商队属正当军掠！</color>"
                    : $"<color=#F26E5B>警告：劫掠和平势力商队将视为匪行（声望 -5，{CampaignCatalog.FactionBanner(trader.faction)}领主好感 -4）。</color>",
                28f, 12);

            RectTransform actRow = UiSkin.AddFixedRow(_modalBody, "TraderActs", 44f, 10f);
            UiSkin.SetFlex(_skin.Btn(actRow, "劫掠商队（开战夺货）", UiSkin.Crimson, () =>
            {
                string pen = EconomySystem.ApplyRobberyPenaltyIfPeace(_state, trader);
                if (!string.IsNullOrEmpty(pen)) ShowToast(pen, 3.2f);
                CloseModal();
                EngageEnemy(trader.ToEnemyParty(), BattleModeKind.CampaignField, trader.faction);
            }, 14, UiSkin.BrassBright), 1f);
            UiSkin.SetFlex(_skin.Btn(actRow, "和平放行", UiSkin.Slate, CloseModal, 14), 0.7f);
        }

        private void OpenLordModalLegacy(LordData lord)
        {
            if (lord.isPlayerClanParty)
            {
                string compId = lord.leaderCompanionId;
                OpenModal($"家族分队 · {lord.name}");
                string stanceLabel = lord.clanStance == ClanPartyStance.EscortPlayer ? "随军护卫（紧随主公）" : "自主巡逻清剿";
                AddModalText($"当前兵力：<b>{lord.troops.Total}</b> 人　态势：<b><color=#7BE0B8>{stanceLabel}</color></b>", 30f, 15);
                AddModalText("家族分队每日自动为主公赚取巡防军资与声望，并在巡逻模式下自动清剿附近弱小匪帮。", 32f, 13, UiSkin.Muted);
                RectTransform actRow = UiSkin.AddFixedRow(_modalBody, "ClanPartyActs", 44f, 8f);
                UiSkin.SetFlex(_skin.Btn(actRow, lord.clanStance == ClanPartyStance.Patrol ? "切换为：随军护卫" : "切换为：巡逻清剿", UiSkin.Jade, () =>
                {
                    ShowToast(ClanSystem.ToggleClanPartyStance(_state, compId), 3.0f);
                    OpenLordModal(lord);
                }, 14), 1f);
                UiSkin.SetFlex(_skin.Btn(actRow, "召回入队（收回兵力）", UiSkin.GoldBtn, () =>
                {
                    ShowToast(ClanSystem.RecallClanParty(_state, compId), 3.4f);
                    CloseModal();
                    RefreshTopBar();
                    RefreshNameplates();
                }, 14, UiSkin.BrassBright), 1f);
                return;
            }

            NobleProfile np = NobleSystem.FindProfile(lord.id);
            int rel = NobleSystem.GetRelation(_state, lord.id);
            CityData dest = _state.cities.Find(t => t.id == lord.destination);
            bool hostile = _state.hasPledge && _state.pledge != lord.faction;

            string clanTag = np != null && !string.IsNullOrEmpty(np.ClanName) ? $" · {np.ClanName}" : "";
            OpenModal($"{CampaignCatalog.FactionBanner(lord.faction)}{clanTag} · [{NobleSystem.RankTitle(lord.rank)}] {lord.name}");

            string statsLine = np != null
                ? $"性格：<b>{NobleSystem.PersonalityName(lord.personality)}</b>　专精：{NobleSystem.SpecialtyName(lord.specialty)}　统率 {np.Command} · 武力 {np.War} · 智略 {np.Intellect}"
                : $"性格：<b>{NobleSystem.PersonalityName(lord.personality)}</b>　专精：{NobleSystem.SpecialtyName(lord.specialty)}";
            AddModalText(statsLine, 26f, 14, UiSkin.BrassBright);

            if (np != null && !string.IsNullOrEmpty(np.ClanName))
            {
                int clanAvg = ClanSystem.GetClanAverageRelation(_state, np.ClanName);
                string bondStr = ClanSystem.IsBondedLord(_state, lord.id) ? "　<color=#E8CA88>★ 家族至亲</color>" : "";
                AddModalText($"所属家族：<b>{np.ClanName}</b>（全族均好感 {clanAvg:+0;-0;0} · 大幅升降好感将联动同族亲友）{bondStr}", 24f, 12, UiSkin.Muted);
            }

            if (np != null && !string.IsNullOrEmpty(np.Lore))
                AddModalText(np.Lore, 38f, 13, UiSkin.Muted);

            AddModalText(
                $"兵力：<b>{lord.troops.Total}</b> 人　态势：{NobleSystem.AiStateName(lord.aiState)} → {(dest != null ? dest.name : "整编中")}　关系：{NobleSystem.RelationLabel(rel)}"
                + (hostile ? "　<color=#FF8870>[阵营交战]</color>" : ""),
                30f, 14);

            AddModalText(NobleSystem.GreetingLine(lord.personality, rel), 34f, 15, UiSkin.Parchment);

            // Diplomatic / Quest / Clan Bond interaction rows for non-hostile lords
            if (!hostile)
            {
                GoodKind fav = NobleSystem.PreferredGiftGood(lord.personality);
                string giftLabel = _state.cargo[fav] > 0
                    ? $"献礼：{CampaignCatalog.Wares[(int)fav].Name}（+好感）"
                    : "赠礼劳军（120资）";

                RectTransform dipRow = UiSkin.AddFixedRow(_modalBody, "LordDip", 42f, 8f);
                UiSkin.SetFlex(_skin.Btn(dipRow, "攀谈结交", UiSkin.Jade, () =>
                {
                    string msg = NobleSystem.TalkToLord(_state, lord);
                    ShowToast(msg, 3.2f);
                    RefreshTopBar();
                    OpenLordModal(lord);
                }, 14), 1f);
                UiSkin.SetFlex(_skin.Btn(dipRow, giftLabel, UiSkin.GoldBtn, () =>
                {
                    string msg = NobleSystem.GiveGiftToLord(_state, lord);
                    ShowToast(msg, 3.2f);
                    RefreshTopBar();
                    OpenLordModal(lord);
                }, 14, UiSkin.BrassBright), 1f);
                UiSkin.SetFlex(_skin.Btn(dipRow, "打听军情", UiSkin.Cobalt, () =>
                {
                    ShowToast(NobleSystem.AskLordIntel(_state, lord), 4.2f);
                }, 14), 0.9f);

                // Clan Bond (Marriage / Sworn Oath) & Whole-Clan Recruitment row
                if (lord.rank != LordRank.King)
                {
                    RectTransform clanRow = UiSkin.AddFixedRow(_modalBody, "LordClanDip", 38f, 8f);
                    bool canMarry = string.IsNullOrEmpty(_state.clan.spouseLordId) && !ClanSystem.IsBondedLord(_state, lord.id);
                    if (canMarry)
                    {
                        UiSkin.SetFlex(_skin.Btn(clanRow, "提亲联姻(好感30)", UiSkin.GoldBtn, () =>
                        {
                            ShowToast(ClanSystem.FormClanBond(_state, lord, asMarriage: true), 3.6f);
                            RefreshTopBar();
                            OpenLordModal(lord);
                        }, 13, UiSkin.BrassBright), 1f);
                    }
                    if (!ClanSystem.IsBondedLord(_state, lord.id))
                    {
                        UiSkin.SetFlex(_skin.Btn(clanRow, "结义入族(好感30)", UiSkin.Jade, () =>
                        {
                            ShowToast(ClanSystem.FormClanBond(_state, lord, asMarriage: false), 3.6f);
                            RefreshTopBar();
                            OpenLordModal(lord);
                        }, 13), 1f);
                    }
                    UiSkin.SetFlex(_skin.Btn(clanRow, "招安整族", UiSkin.Cobalt, () =>
                    {
                        ShowToast(ClanSystem.RecruitNpcClan(_state, lord), 3.8f);
                        RefreshTopBar();
                        OpenLordModal(lord);
                    }, 13), 0.9f);
                }

                ActiveQuest existingQ = NobleSystem.FindQuestFromLord(_state, lord.id);
                if (existingQ != null)
                {
                    AddModalText($"已接委托：<b>{existingQ.title}</b> — {NobleSystem.DescribeQuest(_state, existingQ)}", 34f, 13, UiSkin.BrassBright);
                    RectTransform qRow = UiSkin.AddFixedRow(_modalBody, "LordQuestTurn", 40f, 8f);
                    UiSkin.SetFlex(_skin.Btn(qRow, "复命交差", UiSkin.GoldBtn, () =>
                    {
                        string res = NobleSystem.CheckQuestTurnIn(_state, lord);
                        ShowToast(string.IsNullOrEmpty(res) ? "任务尚未满足交付条件。" : res, 3.4f);
                        RefreshTopBar();
                        OpenLordModal(lord);
                    }, 14, UiSkin.BrassBright), 1f);
                }
                else
                {
                    RectTransform qRow = UiSkin.AddFixedRow(_modalBody, "LordQuestTake", 40f, 8f);
                    UiSkin.SetFlex(_skin.Btn(qRow, "询问并承接领主委托", UiSkin.GoldBtn, () =>
                    {
                        string res = NobleSystem.AcceptQuest(_state, lord);
                        ShowToast(res, 3.6f);
                        RefreshTopBar();
                        OpenLordModal(lord);
                    }, 14, UiSkin.BrassBright), 1f);
                }
            }

            RectTransform row = UiSkin.AddFixedRow(_modalBody, "LordActs", 44f, 10f);
            UiSkin.SetFlex(_skin.Btn(row, hostile ? "追击交战" : "追随接近", UiSkin.Slate, () =>
            {
                CloseModal();
                _chaseLordId = lord.id;
                SetNavDestination(new Vector2(lord.x, lord.y));
            }, 14), 1f);
            UiSkin.SetFlex(_skin.Btn(row, hostile ? "立即交战" : "强行邀战", UiSkin.Crimson, () => { CloseModal(); EngageLord(lord); }, 14, UiSkin.BrassBright), 1f);
        }

        private void OpenCouncilModal()
        {
            int wei = 0, shu = 0, wu = 0;
            for (int i = 0; i < _state.cities.Count; i++)
            {
                if (_state.cities[i].faction == FactionId.Wei) wei++;
                else if (_state.cities[i].faction == FactionId.Shu) shu++;
                else if (_state.cities[i].faction == FactionId.Wu) wu++;
            }
            OpenModal($"天下军情　（魏 {wei} · 蜀 {shu} · 吴 {wu}）");

            AddModalText("<b>六路将领</b>", 28f, 16, UiSkin.Brass);
            for (int i = 0; i < _state.officers.Count; i++)
            {
                LordData l = _state.officers[i];
                CityData d = _state.cities.Find(t => t.id == l.destination);
                RectTransform r = UiSkin.AddFixedRow(_modalBody, "L_" + i, 36f, 8f);
                string status = l.recovery > 0 ? $"败走整编（剩 {l.recovery} 日）" : $"兵力 {l.troops.Total} · 赴 {(d != null ? d.name : "—")}";
                Text t = _skin.Label(r, $"{CampaignCatalog.FactionBanner(l.faction)} · <b>{l.name}</b>　{status}", 14, CampaignCatalog.FactionLabelColor(l.faction));
                UiSkin.SetFlex(t, 1f);
                if (l.recovery <= 0)
                {
                    Button fb = _skin.Btn(r, "查看", UiSkin.Slate, () => OpenLordModal(l), 13);
                    UiSkin.SetFlex(fb, 0f, 76f);
                }
            }

            AddModalText("<b>近期天下大事</b>", 28f, 16, UiSkin.Brass);
            for (int i = 0; i < _state.news.Count; i++)
            {
                AddModalText(_state.news[i], 24f, 13, UiSkin.Muted);
            }
        }

        private void OpenRoutesModal()
        {
            OpenModal("商路与行情");
            if (_state.shipment.active)
            {
                CityData dest = _state.cities.Find(t => t.id == _state.shipment.dest);
                string gName = CampaignCatalog.Wares[(int)_state.shipment.good].Name;
                int need = CampaignRules.ShipmentNeeded(_state, _state.shipment);
                AddModalText($"当前货契：送 <b>{gName} × {_state.shipment.count}</b> 至 <b>{dest?.name}</b>　货款 {_state.shipment.payment}　" + (need > 0 ? $"尚缺 {need}" : "已备齐"), 36f, 15, UiSkin.BrassBright);
                if (dest != null)
                {
                    RectTransform r = UiSkin.AddFixedRow(_modalBody, "Track", 42f, 8f);
                    UiSkin.SetFlex(_skin.Btn(r, $"前往交货：{dest.name}", UiSkin.Jade, () => MarchToCity(dest, TownTab.Shipments, false), 15), 0f, 220f);
                }
            }
            AddModalText("<b>各城特产行情（点击直奔该城会馆）</b>", 28f, 15, UiSkin.Brass);
            for (int i = 0; i < _state.cities.Count; i++)
            {
                CityData c = _state.cities[i];
                if (!CampaignRules.IsCityAvailable(_state, c)) continue;
                GoodKind spec = CampaignRules.Specialty(c);
                MarketQuote m = CampaignRules.GetMarket(c, spec);
                RectTransform r = UiSkin.AddFixedRow(_modalBody, "CityM_" + i, 36f, 8f);
                Text t = _skin.Label(r, $"<b>{c.name}</b>　特产 {CampaignCatalog.Wares[(int)spec].Name}　买 {m.BuyPrice} / 卖 {m.SellPrice}　库存 {m.Stock}　约 {CampaignRules.EtaSeconds(_state, c.x, c.y):F1} 秒", 14, UiSkin.Parchment);
                UiSkin.SetFlex(t, 1f);
                UiSkin.SetFlex(_skin.Btn(r, "前往", UiSkin.Cobalt, () => MarchToCity(c, TownTab.Shipments, false), 13), 0f, 76f);
            }
        }

        private void OpenHeroGrowthModal()
        {
            HeroProgressionSystem.Ensure(_state);
            HeroProgression h = _state.hero;
            HeroGrowthBonuses b = HeroProgressionSystem.ComputeBonuses(_state);
            OfficerDef off = CampaignCatalog.FindOfficer(_state.player.name);
            CultureDef cultureDef = HeroProgressionSystem.GetCulture(_state.playerCulture);

            OpenModal($"主角培养 · {off.Name}（{cultureDef.Name} · Lv.{h.level}）");

            // Top summary + unified 3-tab Bannerlord navigation (主角培养 / 家族管理 / 军务总览)
            RectTransform navBar = UiSkin.AddFixedRow(_modalBody, "ModalNav3", 36f, 6f);
            UiSkin.SetFlex(_skin.Btn(navBar, "主角培养", UiSkin.GoldBtn, OpenHeroGrowthModal, 13, UiSkin.BrassBright, UiSkin.Brass), 1f);
            UiSkin.SetFlex(_skin.Btn(navBar, $"家族管理 · {ClanSystem.GetTier(_state)}阶", UiSkin.LacquerCard, OpenClanModal, 13), 1f);
            UiSkin.SetFlex(_skin.Btn(navBar, "军务总览", UiSkin.LacquerCard, OpenProfileModal, 13), 1f);

            AddModalText($"<b>出身文化：{cultureDef.Name}</b>（{cultureDef.Title}） · <color=#E8CA88>{cultureDef.BonusSummary}</color>", 26f, 12, UiSkin.Parchment);

            RectTransform topBar = UiSkin.AddFixedRow(_modalBody, "HeroGrowTop", 34f, 8f);
            int nextXp = HeroProgressionSystem.HeroXpForNextLevel(h.level);
            Text lvTxt = _skin.Label(topBar,
                $"等级 <b><color=#E8CA88>Lv.{h.level}</color></b>　经验 {h.xp}/{nextXp}　待分配：属性点 <b><color=#7BE0B8>{h.attributePoints}</color></b> · 专精点 <b><color=#E8CA88>{h.focusPoints}</color></b>",
                14, UiSkin.Parchment);
            UiSkin.SetFlex(lvTxt, 1f);

            AddModalText(
                $"当前总加成：生命 <b>+{b.MaxHpBonus:F0}</b> · 近战 <b>×{b.MeleeDamageMult:F2}</b> · 骑速 <b>×{b.HorseSpeedMult:F2}</b> · 行军 <b>×{b.MapSpeedMult:F2}</b> · 带兵 <b>+{b.TroopCapacityBonus}</b> · 日饷 <b>-{b.WageReductionPct * 100f:F0}%</b> · 交易 <b>+{b.TradeEdgePct * 100f:F0}%</b>",
                32f, 12, UiSkin.BrassBright);

            // 4 Core Attributes (2 rows x 2 columns)
            AddModalText("<b>四大属性</b>", 24f, 14, UiSkin.Brass);
            for (int a = 0; a < 4; a += 2)
            {
                RectTransform aRow = UiSkin.AddFixedRow(_modalBody, "AttrRow_" + a, 40f, 8f);
                for (int k = 0; k < 2; k++)
                {
                    HeroAttributeKind kind = (HeroAttributeKind)(a + k);
                    int val = h.attributes[(int)kind];
                    bool canAdd = h.attributePoints > 0 && val < HeroProgressionSystem.MaxAttribute;
                    Text aLbl = _skin.Label(aRow,
                        $"<b>{HeroProgressionSystem.AttributeName(kind)} {val}</b>\n<size=11><color=#A59B8A>{HeroProgressionSystem.AttributeDesc(kind)}</color></size>",
                        13, UiSkin.Parchment);
                    UiSkin.SetFlex(aLbl, 1f);
                    Button addBtn = _skin.Btn(aRow, "+1", canAdd ? UiSkin.GoldBtn : UiSkin.Slate, () =>
                    {
                        ShowToast(HeroProgressionSystem.AllocateAttribute(_state, kind), 2.4f);
                        RefreshTopBar();
                        OpenHeroGrowthModal();
                    }, 13, canAdd ? UiSkin.BrassBright : UiSkin.Muted);
                    addBtn.interactable = canAdd;
                    UiSkin.SetFlex(addBtn, 0f, 44f);
                }
            }

            // 6 Use-to-Improve Skills + Focus + 3-Tier Two-Choice Perks
            AddModalText("<b>六艺专长</b>", 26f, 14, UiSkin.Brass);
            for (int s = 0; s < 6; s++)
            {
                HeroSkillKind sk = (HeroSkillKind)s;
                HeroSkillEntry entry = h.skills[s];
                int skNext = HeroProgressionSystem.SkillXpForNextLevel(entry.level);
                float rate = HeroProgressionSystem.LearningRate(h, sk);
                int softCap = HeroProgressionSystem.SkillSoftCap(entry.focus);
                string stars = new string('★', entry.focus) + new string('☆', HeroProgressionSystem.MaxFocus - entry.focus);

                RectTransform sHead = UiSkin.AddFixedRow(_modalBody, "Skill_" + s, 34f, 6f);
                Text sLbl = _skin.Label(sHead,
                    $"<b><color=#E8CA88>{HeroProgressionSystem.SkillName(sk)}</color></b> Lv.{entry.level} <size=12>({entry.xp}/{skNext})</size>  <color=#D6AE66>{stars}</color> <size=11><color=#9F9584>×{rate:F2} · 软上限{softCap} · {HeroProgressionSystem.SkillSourceHint(sk)}</color></size>",
                    13, UiSkin.Parchment);
                UiSkin.SetFlex(sLbl, 1f);

                bool canFocus = h.focusPoints > 0 && entry.focus < HeroProgressionSystem.MaxFocus;
                Button fBtn = _skin.Btn(sHead, "+专精", canFocus ? UiSkin.Jade : UiSkin.Slate, () =>
                {
                    ShowToast(HeroProgressionSystem.AllocateFocus(_state, sk), 2.8f);
                    RefreshTopBar();
                    OpenHeroGrowthModal();
                }, 12, canFocus ? UiSkin.Parchment : UiSkin.Muted);
                fBtn.interactable = canFocus;
                UiSkin.SetFlex(fBtn, 0f, 62f);

                // 3-tier two-choice perks compactly arranged on 3 neat sub-rows or 1 combined strip per tier
                for (int t = 0; t < HeroProgressionSystem.PerkTierReqSkill.Length; t++)
                {
                    int req = HeroProgressionSystem.PerkTierReqSkill[t];
                    var (pa, pb) = HeroProgressionSystem.GetTierPair(sk, t);
                    HeroPerkDef chosen = HeroProgressionSystem.GetChosenPerkForTier(_state, sk, t);
                    bool unlocked = entry.level >= req && chosen == null;

                    RectTransform pRow = UiSkin.AddFixedRow(_modalBody, $"Perk_{s}_{t}", 32f, 6f);
                    Text tierTag = _skin.Label(pRow,
                        chosen != null ? $"<color=#7BE0B8>{req}级</color>" : (unlocked ? $"<color=#E8CA88>{req}级!</color>" : $"<color=#7A7266>{req}级</color>"),
                        11, UiSkin.Muted, TextAnchor.MiddleCenter, true, false);
                    UiSkin.SetFlex(tierTag, 0f, 40f);

                    void AddChoiceBtn(HeroPerkDef pk)
                    {
                        if (pk == null) return;
                        bool isPicked = chosen != null && chosen.Id == pk.Id;
                        string label = (isPicked ? "✓ " : "") + $"{pk.Name}（{pk.Desc}）";
                        Color bg = isPicked ? UiSkin.GoldBtn : (unlocked ? UiSkin.Jade : UiSkin.LacquerCard);
                        Color fg = isPicked ? UiSkin.BrassBright : (unlocked ? UiSkin.Parchment : UiSkin.Muted);
                        string pid = pk.Id;
                        Button btn = _skin.Btn(pRow, label, bg, () =>
                        {
                            ShowToast(HeroProgressionSystem.ChoosePerk(_state, pid), 3.0f);
                            RefreshTopBar();
                            OpenHeroGrowthModal();
                        }, 11, fg, isPicked || unlocked ? UiSkin.Brass : UiSkin.BrassDim);
                        btn.interactable = unlocked;
                        UiSkin.SetFlex(btn, 1f);
                    }
                    AddChoiceBtn(pa);
                    AddChoiceBtn(pb);
                }
            }
        }

        private void OpenClanModal()
        {
            ClanSystem.Ensure(_state);
            int tier = ClanSystem.GetTier(_state);
            int nextRen = ClanSystem.NextTierRenown(_state);
            int activeParties = ClanSystem.CountActiveClanParties(_state);
            int maxParties = ClanSystem.MaxClanParties(_state);
            int activeCaravans = EconomySystem.CountActiveClanCaravans(_state);
            int maxCaravans = EconomySystem.MaxClanCaravans(_state);
            int ownedWorkshops = _state.workshops != null ? _state.workshops.Count : 0;
            int maxWorkshops = EconomySystem.MaxWorkshops(_state);
            int ownedCities = ClanSystem.CountPlayerOwnedCities(_state);
            int govCities = ClanSystem.CountGovernedCities(_state);
            int hiredCount = _state.hiredCompanions != null ? _state.hiredCompanions.Count : 0;
            int maxComp = ClanSystem.MaxCompanions(_state);

            OpenModal($"家族管理 · {_state.clan.clanName}（{tier}阶 · {ClanSystem.GetTierTitle(_state)}）");

            // Unified 3-tab Bannerlord navigation
            RectTransform navBar = UiSkin.AddFixedRow(_modalBody, "ModalNav3", 36f, 6f);
            int pendingPts = HeroProgressionSystem.CountPendingActions(_state);
            UiSkin.SetFlex(_skin.Btn(navBar, pendingPts > 0 ? $"主角培养 (+{pendingPts})" : "主角培养", UiSkin.LacquerCard, OpenHeroGrowthModal, 13), 1f);
            UiSkin.SetFlex(_skin.Btn(navBar, $"家族管理 · {tier}阶", UiSkin.GoldBtn, OpenClanModal, 13, UiSkin.BrassBright, UiSkin.Brass), 1f);
            UiSkin.SetFlex(_skin.Btn(navBar, "军务总览", UiSkin.LacquerCard, OpenProfileModal, 13), 1f);

            // 1. Clan Overview & Tier
            RectTransform nameRow = UiSkin.AddFixedRow(_modalBody, "ClanHead", 36f, 8f);
            Text headTxt = _skin.Label(nameRow,
                $"<b><color=#E8CA88>{_state.clan.clanName}</color></b>　声望 {_state.renown}{(tier < 5 ? $"/{nextRen} 升{tier + 1}阶" : "（已达满阶）")}　带兵加成 <b>+{ClanSystem.TroopCapacityBonus(_state)}</b>　日家族进项 +{_state.clan.dailyClanIncome} 资",
                13, UiSkin.Parchment);
            UiSkin.SetFlex(headTxt, 1f);
            UiSkin.SetFlex(_skin.Btn(nameRow, "更换旗号", UiSkin.Slate, () =>
            {
                ShowToast(ClanSystem.CycleClanName(_state), 2.2f);
                OpenClanModal();
            }, 12), 0f, 86f);

            string bondLine = (!string.IsNullOrEmpty(_state.clan.spouseName) ? $"配偶：<b><color=#E8CA88>{_state.clan.spouseName}</color></b>（+15带兵）　" : "配偶：未联姻　")
                            + $"结义：{_state.clan.swornLordIds.Count}/3　分队：{activeParties}/{maxParties}　商队：{activeCaravans}/{maxCaravans}　工坊：{ownedWorkshops}/{maxWorkshops}　同伴：{hiredCount}/{maxComp}";
            AddModalText(bondLine, 26f, 13, UiSkin.Muted);

            // 2. Companion Role Assignment (Party / Clan Party / City Governor)
            AddModalText("<b>家族任免</b>", 26f, 14, UiSkin.Brass);
            if (hiredCount == 0)
            {
                AddModalText("尚无家族门客，可赴大城酒肆延揽。", 26f, 13, UiSkin.Muted);
            }
            else
            {
                CityData ungovernedOwned = _state.cities.Find(t => t.playerOwned && string.IsNullOrEmpty(t.governorCompanionId));
                for (int i = 0; i < _state.hiredCompanions.Count; i++)
                {
                    string cid = _state.hiredCompanions[i];
                    CompanionDef def = NobleSystem.FindCompanion(cid);
                    if (def == null) continue;
                    var role = ClanSystem.GetCompanionAssignment(_state, cid);

                    RectTransform r = UiSkin.AddFixedRow(_modalBody, "ClanMem_" + i, 44f, 6f);
                    if (role == CompanionAssignmentKind.LeadingClanParty)
                    {
                        LordData party = ClanSystem.FindClanPartyByCompanion(_state, cid);
                        string st = party != null && party.clanStance == ClanPartyStance.EscortPlayer ? "护卫主公" : "巡逻清剿";
                        Text lbl = _skin.Label(r, $"<b><color=#7BE0B8>{def.Name}</color></b>　[领军分队 · {party?.troops.Total ?? 0}人 · {st}]", 13, UiSkin.Parchment);
                        UiSkin.SetFlex(lbl, 1f);
                        UiSkin.SetFlex(_skin.Btn(r, "切护卫/巡逻", UiSkin.Cobalt, () =>
                        {
                            ShowToast(ClanSystem.ToggleClanPartyStance(_state, cid), 2.8f);
                            OpenClanModal();
                        }, 12), 0f, 92f);
                        UiSkin.SetFlex(_skin.Btn(r, "召回入队", UiSkin.GoldBtn, () =>
                        {
                            ShowToast(ClanSystem.RecallClanParty(_state, cid), 3.2f);
                            RefreshTopBar();
                            RefreshNameplates();
                            OpenClanModal();
                        }, 12, UiSkin.BrassBright), 0f, 78f);
                    }
                    else if (role == CompanionAssignmentKind.GoverningCity)
                    {
                        CityData govCity = ClanSystem.FindGovernedCityByCompanion(_state, cid);
                        Text lbl = _skin.Label(r, $"<b><color=#E8CA88>{def.Name}</color></b>　[总督 · {govCity?.name ?? "领地"} · 税+35%/粮+4/兵+3]", 13, UiSkin.Parchment);
                        UiSkin.SetFlex(lbl, 1f);
                        UiSkin.SetFlex(_skin.Btn(r, "免职归队", UiSkin.Slate, () =>
                        {
                            ShowToast(ClanSystem.RecallGovernorByCompanion(_state, cid), 2.8f);
                            OpenClanModal();
                        }, 12), 0f, 84f);
                    }
                    else if (role == CompanionAssignmentKind.LeadingCaravan)
                    {
                        TraderPartyData car = EconomySystem.FindClanCaravanByCompanion(_state, cid);
                        CityData carDest = car != null ? _state.cities.Find(t => t.id == car.destCityId) : null;
                        string statusStr = car != null && car.recoveryDays > 0
                            ? $"整编中(剩{car.recoveryDays}日)"
                            : $"赴{carDest?.name ?? "商路"} · 累计+{car?.totalProfit ?? 0}资";
                        Text lbl = _skin.Label(r, $"<b><color=#52E088>{def.Name}</color></b>　[家族商队 · {statusStr}]", 13, UiSkin.Parchment);
                        UiSkin.SetFlex(lbl, 1f);
                        UiSkin.SetFlex(_skin.Btn(r, "召回商队", UiSkin.GoldBtn, () =>
                        {
                            ShowToast(EconomySystem.RecallClanCaravan(_state, cid), 3.2f);
                            RefreshTopBar();
                            RefreshNameplates();
                            OpenClanModal();
                        }, 12, UiSkin.BrassBright), 0f, 88f);
                    }
                    else
                    {
                        Text lbl = _skin.Label(r, $"<b>{def.Name}</b>　[随军效力]\n<size=11><color=#A59B8A>{def.SkillSummary}</color></size>", 13, UiSkin.Parchment);
                        UiSkin.SetFlex(lbl, 1f);
                        bool canCaravan = activeCaravans < maxCaravans && _state.player.gold >= EconomySystem.DispatchCaravanCost;
                        Button cBtn = _skin.Btn(r, $"派商队({EconomySystem.DispatchCaravanCost})", canCaravan ? UiSkin.GoldBtn : UiSkin.Slate, () =>
                        {
                            ShowToast(EconomySystem.DispatchClanCaravan(_state, cid), 3.4f);
                            RefreshTopBar();
                            RefreshNameplates();
                            OpenClanModal();
                        }, 12, canCaravan ? UiSkin.BrassBright : UiSkin.Muted);
                        cBtn.interactable = canCaravan;
                        UiSkin.SetFlex(cBtn, 0f, 94f);

                        bool canDispatch = activeParties < maxParties && _state.player.gold >= ClanSystem.DispatchPartyCost;
                        Button dBtn = _skin.Btn(r, $"派分队({ClanSystem.DispatchPartyCost})", canDispatch ? UiSkin.Jade : UiSkin.Slate, () =>
                        {
                            ShowToast(ClanSystem.DispatchClanParty(_state, cid), 3.4f);
                            RefreshTopBar();
                            RefreshNameplates();
                            OpenClanModal();
                        }, 12);
                        dBtn.interactable = canDispatch;
                        UiSkin.SetFlex(dBtn, 0f, 94f);

                        if (ungovernedOwned != null)
                        {
                            string targetCityId = ungovernedOwned.id;
                            UiSkin.SetFlex(_skin.Btn(r, $"任{ungovernedOwned.name}总督", UiSkin.Cobalt, () =>
                            {
                                ShowToast(ClanSystem.AssignGovernor(_state, cid, targetCityId), 3.4f);
                                OpenClanModal();
                            }, 12), 0f, 102f);
                        }
                    }
                }
            }

            // 3. 16 NPC Noble Clans Overview
            var clans = ClanSystem.GetAllNpcClans();
            AddModalText("<b>四境十六望族</b>", 26f, 14, UiSkin.Brass);
            for (int i = 0; i < clans.Count; i++)
            {
                var cl = clans[i];
                int avgRel = ClanSystem.GetClanAverageRelation(_state, cl.ClanName);
                bool recruited = _state.clan.recruitedClans.Contains(cl.ClanName);
                string recTag = recruited ? " <color=#7BE0B8>[已归附]</color>" : "";
                LordData rep = _state.officers.Find(o => !o.isPlayerClanParty && ClanSystem.GetLordClanName(o.id) == cl.ClanName);

                RectTransform cr = UiSkin.AddFixedRow(_modalBody, "NpcClan_" + i, 34f, 6f);
                Text ct = _skin.Label(cr,
                    $"{CampaignCatalog.FactionBanner(cl.Faction)} · <b>{cl.ClanName}</b>{recTag}（{cl.Members.Count}位领主）　家族均好感：{NobleSystem.RelationLabel(avgRel)}",
                    13, CampaignCatalog.FactionLabelColor(cl.Faction));
                UiSkin.SetFlex(ct, 1f);
                if (rep != null)
                {
                    LordData targetLord = rep;
                    UiSkin.SetFlex(_skin.Btn(cr, "拜会族长", UiSkin.Slate, () => OpenLordModal(targetLord), 12), 0f, 76f);
                }
            }
        }

        private void OpenProfileModal()
        {
            OfficerDef off = CampaignCatalog.FindOfficer(_state.player.name);
            TravelInfo ti = CampaignRules.GetTravelInfo(_state, _state.player.x, _state.player.y);
            var (df, dg) = CampaignRules.DailyCost(_state, true);
            OpenModal($"军务总览 · {off.Name}（{off.Army}）");

            // Unified 3-tab Bannerlord navigation
            RectTransform navBar = UiSkin.AddFixedRow(_modalBody, "ModalNav3", 36f, 6f);
            HeroProgressionSystem.Ensure(_state);
            int pendingPts = HeroProgressionSystem.CountPendingActions(_state);
            UiSkin.SetFlex(_skin.Btn(navBar, pendingPts > 0 ? $"主角培养 (+{pendingPts})" : "主角培养", UiSkin.LacquerCard, OpenHeroGrowthModal, 13), 1f);
            UiSkin.SetFlex(_skin.Btn(navBar, $"家族管理 · {ClanSystem.GetTier(_state)}阶", UiSkin.LacquerCard, OpenClanModal, 13), 1f);
            UiSkin.SetFlex(_skin.Btn(navBar, "军务总览", UiSkin.GoldBtn, OpenProfileModal, 13, UiSkin.BrassBright, UiSkin.Brass), 1f);

            // 1. Active Noble Quests
            int qCount = _state.activeQuests != null ? _state.activeQuests.Count : 0;
            AddModalText($"<b>领主委托 ({qCount}/{NobleSystem.MaxActiveQuests})</b>", 26f, 15, UiSkin.Brass);
            if (qCount == 0)
            {
                AddModalText("暂无委托。", 24f, 13, UiSkin.Muted);
            }
            else
            {
                for (int i = 0; i < _state.activeQuests.Count; i++)
                {
                    ActiveQuest q = _state.activeQuests[i];
                    RectTransform qr = UiSkin.AddFixedRow(_modalBody, "Q_" + i, 44f, 6f);
                    Text qt = _skin.Label(qr, $"<b>{q.title}</b>（{q.giverName}）\n<size=12>{NobleSystem.DescribeQuest(_state, q)}</size>", 13, UiSkin.Parchment);
                    UiSkin.SetFlex(qt, 1f);
                    CityData targetCity = !string.IsNullOrEmpty(q.targetCityId) ? _state.cities.Find(t => t.id == q.targetCityId) : null;
                    if (targetCity != null)
                    {
                        CityData goCity = targetCity;
                        UiSkin.SetFlex(_skin.Btn(qr, "前往", UiSkin.Cobalt, () => MarchToCity(goCity, TownTab.Market, false), 12), 0f, 62f);
                    }
                    string qId = q.id;
                    UiSkin.SetFlex(_skin.Btn(qr, "放弃", UiSkin.Crimson, () =>
                    {
                        ShowToast(NobleSystem.AbandonQuest(_state, qId), 2.8f);
                        RefreshTopBar();
                        OpenProfileModal();
                    }, 12), 0f, 58f);
                }
            }

            // 2. Captive Lords
            int capCount = _state.captives != null ? _state.captives.Count : 0;
            AddModalText($"<b>在押俘将 ({capCount})</b>", 26f, 15, UiSkin.Brass);
            if (capCount == 0)
            {
                AddModalText("暂无俘将。", 24f, 13, UiSkin.Muted);
            }
            else
            {
                for (int i = 0; i < _state.captives.Count; i++)
                {
                    CaptiveLordRecord cap = _state.captives[i];
                    int ransom = NobleSystem.RansomValue(_state, cap);
                    string capId = cap.lordId;
                    RectTransform cr = UiSkin.AddFixedRow(_modalBody, "Cap_" + i, 40f, 6f);
                    Text ct = _skin.Label(cr, $"<b>{cap.lordName}</b>（{CampaignCatalog.FactionBanner(cap.faction)}·{NobleSystem.RankTitle(cap.rank)}）", 13, CampaignCatalog.FactionLabelColor(cap.faction));
                    UiSkin.SetFlex(ct, 1f);
                    UiSkin.SetFlex(_skin.Btn(cr, "释放+18好感", UiSkin.Jade, () =>
                    {
                        ShowToast(NobleSystem.ReleaseCaptive(_state, capId), 3.4f);
                        RefreshTopBar();
                        OpenProfileModal();
                    }, 12), 0f, 98f);
                    UiSkin.SetFlex(_skin.Btn(cr, $"索赎+{ransom}", UiSkin.GoldBtn, () =>
                    {
                        ShowToast(NobleSystem.RansomCaptive(_state, capId), 3.4f);
                        RefreshTopBar();
                        OpenProfileModal();
                    }, 12, UiSkin.BrassBright), 0f, 88f);
                    UiSkin.SetFlex(_skin.Btn(cr, "劝降", UiSkin.Cobalt, () =>
                    {
                        ShowToast(NobleSystem.PersuadeCaptive(_state, capId), 3.4f);
                        RefreshTopBar();
                        OpenProfileModal();
                    }, 12), 0f, 60f);
                }
            }

            // 3. Hired Tavern Companions
            int compCount = _state.hiredCompanions != null ? _state.hiredCompanions.Count : 0;
            AddModalText($"<b>帐下门客 ({compCount}/{NobleSystem.Companions.Length})</b>", 26f, 15, UiSkin.Brass);
            if (compCount == 0)
            {
                AddModalText("暂无门客。", 24f, 13, UiSkin.Muted);
            }
            else
            {
                for (int i = 0; i < _state.hiredCompanions.Count; i++)
                {
                    CompanionDef def = NobleSystem.FindCompanion(_state.hiredCompanions[i]);
                    if (def == null) continue;
                    string cid = def.Id;
                    RectTransform mr = UiSkin.AddFixedRow(_modalBody, "Comp_" + i, 38f, 6f);
                    Text mt = _skin.Label(mr, $"<b>{def.Name}</b>　<size=12><color=#C9B996>{def.SkillSummary}</color></size>", 13, UiSkin.Parchment);
                    UiSkin.SetFlex(mt, 1f);
                    UiSkin.SetFlex(_skin.Btn(mr, "遣散", UiSkin.Slate, () =>
                    {
                        ShowToast(NobleSystem.DismissCompanion(_state, cid), 2.8f);
                        RefreshTopBar();
                        OpenProfileModal();
                    }, 12), 0f, 60f);
                }
            }

            // 4. Army & Commander Stats
            AddModalText("<b>军团与兵册</b>", 26f, 15, UiSkin.Brass);
            AddModalText($"特长：<b>{off.Trait}</b>（{off.Bonus}）　效力：" + (_state.hasPledge ? CampaignCatalog.FactionBanner(_state.pledge) + "军" : "独立义军"), 26f, 13);
            AddModalText($"声望：{_state.renown}　带兵上限：{CampaignRules.TroopCapacity(_state)}　平匪：{_state.victories}　端巢：{_state.clearedLairs}　履约：{_state.deliveries}　贸易盈亏：{_state.profit}", 26f, 13);
            AddModalText($"行速：{ti.Speed:F0} 里/秒（{ti.LandName} ×{ti.RoadFactor:F2} · 骑兵 ×{ti.CavalryFactor:F2} · 负重 ×{ti.CargoFactor:F2}）　日耗：粮 {df} / 饷 {dg}", 30f, 12, UiSkin.Muted);
            var parts = new List<string>();
            for (int i = 0; i < CampaignConstants.TroopKindCount; i++)
            {
                int n = _state.player.troops.counts[i];
                if (n > 0) parts.Add($"{CampaignCatalog.Units[i].Name} ×{n}");
            }
            AddModalText(parts.Count > 0 ? string.Join("　", parts) : "暂无士兵", 42f, 13);
        }

        private void OpenSkirmishModal()
        {
            OpenModal("快捷演武（不影响战役兵册与钱粮）");
            RectTransform special = UiSkin.AddFixedRow(_modalBody, "Spec", 48f, 10f);
            UiSkin.SetFlex(_skin.Btn(special, "虎牢关夺关演武（32 vs 28）", UiSkin.Crimson, () => { CloseModal(); LaunchHulao(); }, 15, UiSkin.BrassBright), 1f);
            UiSkin.SetFlex(_skin.Btn(special, "校场单挑切磋", UiSkin.Jade, () => { CloseModal(); LaunchCourt(); }, 15), 1f);

            AddModalText("<b>千人演武（择一野战地形 · 我方 500 vs 敌方 500）</b>", 32f, 15, UiSkin.Brass);
            for (int i = 0; i < CampaignCatalog.OpenFields.Length; i++)
            {
                BattleFieldKind f = CampaignCatalog.OpenFields[i];
                RectTransform r = UiSkin.AddFixedRow(_modalBody, "Fld_" + i, 42f, 8f);
                Text t = _skin.Label(r, $"<b>{CampaignCatalog.FieldName(f)}</b>", 15, UiSkin.Parchment);
                UiSkin.SetFlex(t, 1f);
                UiSkin.SetFlex(_skin.Btn(r, "开战", UiSkin.GoldBtn, () => { CloseModal(); LaunchMuster(f); }, 14, UiSkin.BrassBright), 0f, 120f);
            }
        }

        private void OpenReportModal(string report)
        {
            GameAudioManager.FindExisting()?.PlayUi(UiSoundKind.Toast);
            OpenModal("前线战报");
            AddModalText(report, 180f, 16, UiSkin.Parchment);
        }

        // -------------------- HUD Sync --------------------

        private void RefreshTopBar()
        {
            if (_state == null) return;

            int cap = CampaignRules.TroopCapacity(_state);
            int alive = _state.player.troops.Total;
            int wounded = 0;
            for (int i = 0; i < _state.cities.Count; i++)
                wounded += _state.cities[i].wounded.Total;

            if (_statGoldText != null) _statGoldText.text = $"<color=#E8CA88>{_state.player.gold}</color>";
            if (_statRenownText != null) _statRenownText.text = $"<color=#D6AE66>{_state.renown}</color>";
            if (_statMoraleText != null)
            {
                string mCol = _state.player.morale >= 60 ? "#7BE0B8" : (_state.player.morale >= 35 ? "#E8CA88" : "#FF8870");
                _statMoraleText.text = $"士 <color={mCol}>{_state.player.morale}%</color>";
            }
            if (_statTroopsText != null)
            {
                string wStr = wounded > 0 ? $"<color=#F0A672>+{wounded}伤</color>" : "";
                _statTroopsText.text = $"兵 <color=#FFF3D6><b>{alive}/{cap}</b></color>{wStr}";
            }
            if (_statFoodText != null)
            {
                string fCol = _state.player.food <= 15 ? "#FF8870" : "#DCE8B0";
                _statFoodText.text = $"<color={fCol}>{_state.player.food}</color>";
            }
            if (_legionBtnText != null)
            {
                int badge = (_state.activeQuests != null ? _state.activeQuests.Count : 0)
                          + (_state.captives != null ? _state.captives.Count : 0);
                _legionBtnText.text = badge > 0 ? $"军务({badge})" : "军务";
            }
            if (_heroBadgeGo != null && _heroBadgeText != null)
            {
                int pts = HeroProgressionSystem.CountPendingActions(_state);
                _heroBadgeGo.SetActive(pts > 0);
                if (pts > 0) _heroBadgeText.text = pts > 9 ? "9+" : $"+{pts}";
            }

            if (_timeStatusText != null)
            {
                string stateStr;
                if (_marchTarget.HasValue)
                {
                    Vector3 curW = new(CampaignReliefMath.ToWorldX(_state.player.x), 0.6f, CampaignReliefMath.ToWorldZ(_state.player.y));
                    if (_roadQuery != null) _roadQuery.Query(curW, out _, out _currentRoadSpeedMult);
                    stateStr = _currentRoadTier == RoadTier.MainHighway ? "官道行军" : (_currentRoadTier == RoadTier.DirtRoad ? "土路行军" : "野外行军");
                }
                else if (_waitSpeed > 1.5f) stateStr = "快速等待";
                else if (_waitSpeed > 0.01f) stateStr = "原地等待";
                else stateStr = "驻步";
                _timeStatusText.text = $"<color=#E8CA88>第 {_state.day} 日</color> · {stateStr}";
            }

            // Update Bannerlord-style center sun/day medallion color & phase
            float dayPhase = Mathf.Clamp01(_state.elapsed / Mathf.Max(0.1f, CampaignConstants.DaySeconds));
            if (_sunDialFill != null && _sunDialLabel != null)
            {
                if (dayPhase < 0.55f)
                {
                    _sunDialFill.color = new Color(0.24f, 0.22f, 0.14f, 0.98f);
                    _sunDialLabel.text = "昼";
                    _sunDialLabel.color = UiSkin.BrassBright;
                }
                else if (dayPhase < 0.80f)
                {
                    _sunDialFill.color = new Color(0.30f, 0.16f, 0.10f, 0.98f);
                    _sunDialLabel.text = "暮";
                    _sunDialLabel.color = new Color(1f, 0.72f, 0.36f);
                }
                else
                {
                    _sunDialFill.color = new Color(0.10f, 0.14f, 0.24f, 0.98f);
                    _sunDialLabel.text = "夜";
                    _sunDialLabel.color = new Color(0.74f, 0.84f, 1f);
                }
            }

            void StyleCtrlBtn(Button btn, bool active)
            {
                if (btn == null) return;
                if (btn.targetGraphic != null) btn.targetGraphic.color = active ? UiSkin.GoldBtn : UiSkin.LacquerCard;
                var txt = btn.GetComponentInChildren<Text>();
                if (txt != null) txt.color = active ? UiSkin.BrassBright : UiSkin.Parchment;
            }
            StyleCtrlBtn(_pauseBtn, !_marchTarget.HasValue && _waitSpeed <= 0.01f);
            StyleCtrlBtn(_waitBtn, _waitSpeed > 0.01f && _waitSpeed <= 1.5f);
            StyleCtrlBtn(_fastWaitBtn, _waitSpeed > 1.5f);

            if (IsCitySidebarOpen && _selectedCity != null && _citySidebarEtaText != null)
            {
                float dist = CampaignRules.Distance(_state.player.x, _state.player.y, _selectedCity.x, _selectedCity.y);
                float eta = CampaignRules.EtaSeconds(_state, _selectedCity.x, _selectedCity.y);
                bool hostile = CampaignRules.IsHostile(_state, _selectedCity);
                _citySidebarEtaText.text = FormatSidebarEta(_selectedCity, dist <= 44f, eta, hostile);
            }
        }

        public void RefreshNameplates()
        {
            if (mapView == null || _labelsLayer == null || _state == null) return;
            Camera uiCam = _canvas != null && _canvas.renderMode == RenderMode.ScreenSpaceCamera ? _canvas.worldCamera : null;
            Camera viewCam = mapView.MapCamera != null ? mapView.MapCamera : Camera.main;
            float viewW = viewCam != null ? viewCam.pixelWidth : Screen.width;
            float viewH = viewCam != null ? viewCam.pixelHeight : Screen.height;
            float strat = mapView.StrategicBlend;

            if (_atlasBtnText != null)
                _atlasBtnText.text = mapView.IsStrategicView ? "近景" : "版图";

            bool Place(RectTransform rt, float mx, float my, float extraH, bool offsetCity, float yNudge)
            {
                if (!_showLabels) { rt.gameObject.SetActive(false); return false; }
                Vector3 sp = mapView.ProjectToScreen(mx, my, extraH, offsetCity);
                if (sp.z < 0f || sp.x < -30f || sp.x > viewW + 30f || sp.y < 68f || sp.y > viewH - 28f)
                {
                    rt.gameObject.SetActive(false);
                    return false;
                }
                if (sp.x > viewW - 330f && sp.y > viewH - 52f)
                {
                    rt.gameObject.SetActive(false);
                    return false;
                }
                rt.gameObject.SetActive(true);
                RectTransformUtility.ScreenPointToLocalPointInRectangle(_labelsLayer, sp, uiCam, out Vector2 lp);
                rt.anchoredPosition = lp + new Vector2(0f, yNudge);
                return true;
            }

            // 0. Grand Cartographic Realm Labels (fade in smoothly as camera zooms out to Bannerlord realm atlas!)
            RefreshRealmLabels(uiCam, viewW, viewH, strat);

            bool showVillages = strat < 0.24f;
            bool showTroopTags = strat < 0.30f;
            bool showVillagerConvoys = strat < 0.18f;
            bool compactCityTags = strat >= 0.55f;

            var placedLabels = new List<(RectTransform rt, bool movable)>(48);

            for (int i = 0; i < _state.cities.Count; i++)
            {
                CityData c = _state.cities[i];
                if (!_cityLabels.TryGetValue(c.id, out var entry)) continue;
                bool isMajor = c.kind == SettlementKind.City || c.kind == SettlementKind.Castle;
                if (!isMajor && !showVillages)
                {
                    entry.rt.gameObject.SetActive(false);
                    continue;
                }
                if (Place(entry.rt, c.x, c.y, 1.2f, false, compactCityTags ? -18f : -26f))
                {
                    string ownMark = CampaignRules.IsPlayerOwnedCity(_state, c) ? "★ " : "";
                    string shipMark = _state.shipment.active && _state.shipment.dest == c.id ? "◆ " : "";
                    entry.txt.text = compactCityTags
                        ? $"{ownMark}{shipMark}{c.name}"
                        : $"{ownMark}{shipMark}{c.name} · {c.garrison}";
                    entry.rt.sizeDelta = compactCityTags
                        ? new Vector2(c.kind == SettlementKind.City ? 92f : 78f, 22f)
                        : new Vector2(118f, 26f);
                    entry.txt.color = CampaignRules.IsPlayerOwnedCity(_state, c) ? UiSkin.BrassBright : CampaignCatalog.FactionLabelColor(c.faction);
                    placedLabels.Add((entry.rt, false));
                }
            }

            string ShortLordName(string full)
            {
                int dot = full.IndexOf('·');
                return dot >= 0 && dot + 1 < full.Length ? full.Substring(dot + 1) : full;
            }

            var liveIds = new HashSet<string>();
            for (int i = 0; i < _state.officers.Count; i++)
            {
                LordData l = _state.officers[i];
                liveIds.Add(l.id);
                if (!_lordLabels.TryGetValue(l.id, out var entry))
                {
                    LordData captured = l;
                    Color bg = l.isPlayerClanParty ? new Color(0.10f, 0.22f, 0.16f, 0.92f) : new Color(0.09f, 0.11f, 0.14f, 0.86f);
                    Color fg = l.isPlayerClanParty ? UiSkin.BrassBright : CampaignCatalog.FactionLabelColor(l.faction);
                    Button b = _skin.Btn(_labelsLayer, l.name, bg, () => OpenLordModal(captured), 12, fg, l.isPlayerClanParty ? UiSkin.Brass : UiSkin.BrassDim);
                    var rt = (RectTransform)b.transform;
                    rt.sizeDelta = new Vector2(l.isPlayerClanParty ? 124f : 106f, 22f);
                    entry = (rt, b.GetComponentInChildren<Text>());
                    _lordLabels[l.id] = entry;
                }
                if (l.recovery > 0 || l.capturedByPlayer || (!showTroopTags && !(l.isPlayerClanParty && strat < 0.70f)))
                {
                    entry.rt.gameObject.SetActive(false);
                    continue;
                }
                if (Place(entry.rt, l.x, l.y, 2.5f, true, 24f))
                {
                    string prefix = l.isPlayerClanParty ? "★ " : "";
                    entry.txt.text = $"{prefix}{ShortLordName(l.name)} · {l.troops.Total}";
                    entry.txt.color = l.isPlayerClanParty ? UiSkin.BrassBright : CampaignCatalog.FactionLabelColor(l.faction);
                    placedLabels.Add((entry.rt, true));
                }
            }
            if (_lordLabels.Count > liveIds.Count)
            {
                var stale = new List<string>();
                foreach (var kv in _lordLabels)
                    if (!liveIds.Contains(kv.Key)) stale.Add(kv.Key);
                for (int i = 0; i < stale.Count; i++)
                {
                    if (_lordLabels.TryGetValue(stale[i], out var e) && e.rt != null) Destroy(e.rt.gameObject);
                    _lordLabels.Remove(stale[i]);
                }
            }

            // Bandits (dynamic add/remove + stolen loot badge)
            var liveBanditIds = new HashSet<string>();
            if (_state.enemies != null)
            {
                for (int i = 0; i < _state.enemies.Count; i++)
                {
                    EnemyParty e = _state.enemies[i];
                    if (e == null) continue;
                    liveBanditIds.Add(e.id);
                    if (!_banditLabels.TryGetValue(e.id, out var entry))
                    {
                        EnemyParty captured = e;
                        Button b = _skin.Btn(_labelsLayer, e.name, new Color(0.18f, 0.10f, 0.06f, 0.88f), () => OpenBanditModal(captured), 11, new Color(1.0f, 0.78f, 0.48f), new Color(0.86f, 0.48f, 0.20f, 0.85f));
                        var rt = (RectTransform)b.transform;
                        rt.sizeDelta = new Vector2(118f, 21f);
                        entry = (rt, b.GetComponentInChildren<Text>());
                        _banditLabels[e.id] = entry;
                    }
                    if (!showTroopTags && _state.contractEnemyId != e.id)
                    {
                        entry.rt.gameObject.SetActive(false);
                        continue;
                    }
                    if (Place(entry.rt, e.x, e.y, 2.2f, false, 20f))
                    {
                        string mark = _state.contractEnemyId == e.id ? "★ " : "";
                        string lootTag = e.HasStolenLoot ? " <color=#52E088>[满载]</color>" : "";
                        entry.txt.text = $"{mark}{e.name}·{e.troops.Total}{lootTag}";
                        placedLabels.Add((entry.rt, true));
                    }
                }
            }
            if (_banditLabels.Count > liveBanditIds.Count)
            {
                var staleB = new List<string>();
                foreach (var kv in _banditLabels)
                    if (!liveBanditIds.Contains(kv.Key)) staleB.Add(kv.Key);
                for (int i = 0; i < staleB.Count; i++)
                {
                    if (_banditLabels.TryGetValue(staleB[i], out var e) && e.rt != null) Destroy(e.rt.gameObject);
                    _banditLabels.Remove(staleB[i]);
                }
            }

            // Bandit Lairs / Hideouts nameplates
            var liveLairIds = new HashSet<string>();
            if (_state.lairs != null)
            {
                for (int i = 0; i < _state.lairs.Count; i++)
                {
                    BanditLairData lair = _state.lairs[i];
                    if (lair == null) continue;
                    liveLairIds.Add(lair.id);
                    if (!_lairLabels.TryGetValue(lair.id, out var entry))
                    {
                        BanditLairData captured = lair;
                        Button b = _skin.Btn(_labelsLayer, lair.name, new Color(0.24f, 0.06f, 0.06f, 0.90f), () => OpenLairModal(captured), 11, new Color(1.0f, 0.62f, 0.54f), new Color(0.86f, 0.24f, 0.20f, 0.90f));
                        var rt = (RectTransform)b.transform;
                        rt.sizeDelta = new Vector2(118f, 22f);
                        entry = (rt, b.GetComponentInChildren<Text>());
                        _lairLabels[lair.id] = entry;
                    }
                    if (!showTroopTags)
                    {
                        entry.rt.gameObject.SetActive(false);
                        continue;
                    }
                    if (Place(entry.rt, lair.x, lair.y, 2.0f, false, -20f))
                    {
                        entry.txt.text = $"匪巢·{lair.name}";
                        placedLabels.Add((entry.rt, false));
                    }
                }
            }
            if (_lairLabels.Count > liveLairIds.Count)
            {
                var staleL = new List<string>();
                foreach (var kv in _lairLabels)
                    if (!liveLairIds.Contains(kv.Key)) staleL.Add(kv.Key);
                for (int i = 0; i < staleL.Count; i++)
                {
                    if (_lairLabels.TryGetValue(staleL[i], out var e) && e.rt != null) Destroy(e.rt.gameObject);
                    _lairLabels.Remove(staleL[i]);
                }
            }

            // Living Caravans, Villager Convoys & Player Clan Caravans nameplates
            var liveTraderIds = new HashSet<string>();
            if (_state.traders != null)
            {
                for (int i = 0; i < _state.traders.Count; i++)
                {
                    TraderPartyData trd = _state.traders[i];
                    if (trd == null) continue;
                    liveTraderIds.Add(trd.id);
                    if (!_traderLabels.TryGetValue(trd.id, out var entry))
                    {
                        TraderPartyData captured = trd;
                        bool isClan = trd.kind == TraderKind.PlayerClanCaravan;
                        bool isVil = trd.kind == TraderKind.VillagerConvoy;
                        Color bg = isClan ? new Color(0.18f, 0.16f, 0.08f, 0.92f)
                            : (isVil ? new Color(0.08f, 0.14f, 0.10f, 0.80f) : new Color(0.14f, 0.11f, 0.07f, 0.84f));
                        Color fg = isClan ? UiSkin.BrassBright
                            : (isVil ? new Color(0.68f, 0.90f, 0.72f) : new Color(0.95f, 0.82f, 0.56f));
                        Button b = _skin.Btn(_labelsLayer, trd.name, bg, () => OpenTraderModal(captured), 11, fg, isClan ? UiSkin.Brass : UiSkin.BrassDim);
                        var rt = (RectTransform)b.transform;
                        rt.sizeDelta = new Vector2(isClan ? 128f : (isVil ? 104f : 108f), 20f);
                        entry = (rt, b.GetComponentInChildren<Text>());
                        _traderLabels[trd.id] = entry;
                    }
                    bool hideTrader = trd.recoveryDays > 0
                        || (trd.kind == TraderKind.VillagerConvoy && !showVillagerConvoys)
                        || (trd.kind == TraderKind.NpcCaravan && !showTroopTags)
                        || (trd.kind == TraderKind.PlayerClanCaravan && strat >= 0.70f);
                    if (hideTrader) { entry.rt.gameObject.SetActive(false); continue; }
                    if (Place(entry.rt, trd.x, trd.y, 1.8f, true, 20f))
                    {
                        string displayName = trd.name;
                        if (trd.kind == TraderKind.PlayerClanCaravan)
                        {
                            int lastDot = trd.name.LastIndexOf('·');
                            string shortLeader = lastDot >= 0 && lastDot + 1 < trd.name.Length ? trd.name.Substring(lastDot + 1) : trd.name;
                            displayName = "★ 商队·" + shortLeader;
                        }
                        entry.txt.text = $"{displayName} · {trd.troops.Total}";
                        placedLabels.Add((entry.rt, true));
                    }
                }
            }
            if (_traderLabels.Count > liveTraderIds.Count)
            {
                var stale = new List<string>();
                foreach (var kv in _traderLabels)
                    if (!liveTraderIds.Contains(kv.Key)) stale.Add(kv.Key);
                for (int i = 0; i < stale.Count; i++)
                {
                    if (_traderLabels.TryGetValue(stale[i], out var e) && e.rt != null) Destroy(e.rt.gameObject);
                    _traderLabels.Remove(stale[i]);
                }
            }

            // Lightweight screen-space label de-overlapping (moves troop tags away from city tags & each other!)
            for (int pass = 0; pass < 3; pass++)
            {
                for (int a = 0; a < placedLabels.Count; a++)
                {
                    if (!placedLabels[a].movable) continue;
                    RectTransform ra = placedLabels[a].rt;
                    Vector2 pa = ra.anchoredPosition;
                    Vector2 sa = ra.sizeDelta * 0.5f;
                    for (int b = 0; b < placedLabels.Count; b++)
                    {
                        if (a == b) continue;
                        RectTransform rb = placedLabels[b].rt;
                        Vector2 pb = rb.anchoredPosition;
                        Vector2 sb = rb.sizeDelta * 0.5f;
                        float ox = (sa.x + sb.x + 6f) - Mathf.Abs(pa.x - pb.x);
                        float oy = (sa.y + sb.y + 4f) - Mathf.Abs(pa.y - pb.y);
                        if (ox > 0f && oy > 0f)
                        {
                            float dirY = pa.y >= pb.y ? 1f : -1f;
                            pa.y += dirY * (oy + 1f);
                        }
                    }
                    ra.anchoredPosition = pa;
                }
            }
        }

        private void RefreshRealmLabels(Camera uiCam, float viewW, float viewH, float strat)
        {
            if (_realmLabelsLayer == null || mapView == null) return;
            float alpha = _showLabels ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.32f, 0.74f, strat)) : 0f;
            var infos = mapView.RealmInfos;
            var activeBuckets = new HashSet<int>();
            var activeRts = new List<RectTransform>(6);

            if (alpha > 0.02f && infos != null)
            {
                for (int i = 0; i < infos.Count; i++)
                {
                    var info = infos[i];
                    activeBuckets.Add(info.Bucket);
                    if (!_realmLabels.TryGetValue(info.Bucket, out var entry))
                    {
                        var holder = new GameObject("Realm_" + info.Bucket);
                        holder.transform.SetParent(_realmLabelsLayer, false);
                        var rt = holder.AddComponent<RectTransform>();
                        rt.sizeDelta = new Vector2(280f, 64f);
                        var cg = holder.AddComponent<CanvasGroup>();
                        cg.blocksRaycasts = false;
                        cg.interactable = false;

                        Text title = _skin.DisplayLabel(rt, info.DisplayName, 30, info.LabelColor, TextAnchor.MiddleCenter, true);
                        title.raycastTarget = false;
                        UiSkin.AnchorRect(title.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 8f), new Vector2(280f, 40f));
                        var outline = title.gameObject.AddComponent<Outline>();
                        outline.effectColor = new Color(0.05f, 0.04f, 0.03f, 0.94f);
                        outline.effectDistance = new Vector2(2.0f, -2.0f);

                        Text sub = _skin.Label(rt, "", 13, new Color(0.95f, 0.89f, 0.74f, 0.92f), TextAnchor.MiddleCenter, true, false);
                        sub.raycastTarget = false;
                        UiSkin.AnchorRect(sub.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -18f), new Vector2(200f, 20f));
                        var subOut = sub.gameObject.AddComponent<Outline>();
                        subOut.effectColor = new Color(0.05f, 0.04f, 0.03f, 0.88f);
                        subOut.effectDistance = new Vector2(1.2f, -1.2f);

                        entry = (rt, title, sub, cg);
                        _realmLabels[info.Bucket] = entry;
                    }

                    Vector3 sp = mapView.ProjectToScreen(info.MapX, info.MapY, 3.5f, false);
                    if (sp.z < 0f || sp.x < -120f || sp.x > viewW + 120f || sp.y < 52f || sp.y > viewH - 20f)
                    {
                        entry.rt.gameObject.SetActive(false);
                        continue;
                    }
                    entry.rt.gameObject.SetActive(true);
                    RectTransformUtility.ScreenPointToLocalPointInRectangle(_realmLabelsLayer, sp, uiCam, out Vector2 lp);
                    entry.rt.anchoredPosition = lp;
                    entry.title.fontSize = info.SettlementCount >= 6 ? 32 : (info.SettlementCount >= 3 ? 28 : 22);
                    entry.title.text = info.DisplayName;
                    entry.title.color = info.LabelColor;
                    entry.sub.text = $"领 {info.SettlementCount} 邑";
                    entry.cg.alpha = alpha * 0.94f;
                    activeRts.Add(entry.rt);
                }

                // Prevent neighboring realm banners from colliding when a new independent faction carves out a capital
                for (int pass = 0; pass < 2; pass++)
                {
                    for (int a = 0; a < activeRts.Count; a++)
                    {
                        for (int b = a + 1; b < activeRts.Count; b++)
                        {
                            Vector2 pa = activeRts[a].anchoredPosition;
                            Vector2 pb = activeRts[b].anchoredPosition;
                            float ox = 155f - Mathf.Abs(pa.x - pb.x);
                            float oy = 46f - Mathf.Abs(pa.y - pb.y);
                            if (ox > 0f && oy > 0f)
                            {
                                float pushY = (oy * 0.5f + 4f) * (pa.y >= pb.y ? 1f : -1f);
                                activeRts[a].anchoredPosition = pa + new Vector2(0f, pushY);
                                activeRts[b].anchoredPosition = pb - new Vector2(0f, pushY);
                            }
                        }
                    }
                }
            }

            foreach (var kv in _realmLabels)
            {
                if (!activeBuckets.Contains(kv.Key) && kv.Value.rt != null)
                    kv.Value.rt.gameObject.SetActive(false);
            }
        }

        private void SyncAudioButton()
        {
            if (_audioBtnText == null) return;
            GameAudioManager mgr = GameAudioManager.FindExisting();
            _audioBtnText.text = mgr != null && mgr.IsMuted ? "静音" : "音量";
        }

        private void ShowToast(string msg, float duration = 2.4f)
        {
            if (_toastGo == null || _toastText == null) return;
            _toastText.text = msg;
            _toastTimer = duration;
            _toastGo.SetActive(true);
        }
    }
}
