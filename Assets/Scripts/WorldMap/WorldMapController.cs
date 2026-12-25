using System;
using System.Collections.Generic;
using RiverMarch.Audio;
using RiverMarch.Campaign;
using RiverMarch.Mobile;
using RiverMarch.Town;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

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
        private RectTransform _labelsLayer;
        private CanvasGroup _paperMapGroup;
        private RectTransform _paperMapRt;
        private float _paperAlpha;
        private bool _forcePaperMap;
        private Text _mapModeBtnText;
        private TownPanelController _townPanel;
        private AudioSettingsPanel _audioPanel;
        private Text _audioBtnText;
        private Texture2D _heroPortrait;

        private WorldMapMinimap _minimap;
        private Text _topInfoText;
        private Text _paceText;
        private Text _qualityBtnText;
        private Text _toastText;
        private GameObject _toastGo;
        private float _toastTimer;

        private GameObject _modalScrim;
        private Text _modalTitle;
        private RectTransform _modalBody;

        private readonly Dictionary<string, (RectTransform rt, Text txt, Image bg)> _cityLabels = new();
        private readonly Dictionary<string, (RectTransform rt, Text txt)> _lordLabels = new();
        private readonly Dictionary<string, (RectTransform rt, Text txt)> _banditLabels = new();

        private Vector2? _marchTarget;
        private readonly List<Vector3> _marchCorners = new();
        private int _marchCornerIdx;
        private WorldRoadQuery _roadQuery;
        private RoadTier _currentRoadTier = RoadTier.Wilderness;
        private float _currentRoadSpeedMult = 1.0f;
        private readonly Dictionary<string, (string destId, List<Vector3> corners, int idx)> _lordPaths = new();
        private UnityEngine.AI.NavMeshPath _scratchPath;
        private UnityEngine.AI.NavMeshPath ScratchPath => _scratchPath ??= new UnityEngine.AI.NavMeshPath();
        private CityData _arrivalCity;
        private TownTab _arrivalTab = TownTab.Market;
        private bool _arrivalAttack;
        private string _chaseLordId = "";
        private string _chaseBanditId = "";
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
        public bool IsModalOpen => (_modalScrim != null && _modalScrim.activeSelf) || (_townPanel != null && _townPanel.IsOpen) || (_audioPanel != null && _audioPanel.IsOpen);

        private void Start()
        {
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
            mapView?.Initialize(_state);

            _roadQuery = new WorldRoadQuery(_state);
            _lordPaths.Clear();
            _marchCorners.Clear();
            _marchCornerIdx = 0;
            BuildUi();
            RefreshTopBar();
            RefreshNameplates();
            _runtime.Checkpoint();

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
        }

        private void OnDestroy()
        {
            if (_runtime != null) _runtime.IsInWorldMap = false;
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

            // 2D Antique Parchment Strategic Map layer (Total War: Three Kingdoms / Mount & Blade zoom-out transition)
            Texture2D paperTex = Resources.Load<Texture2D>("WorldMap/StrategicMap2D");
            var paperGo = new GameObject("StrategicPaperMap2D");
            paperGo.transform.SetParent(_safe, false);
            _paperMapRt = paperGo.AddComponent<RectTransform>();
            UiSkin.Stretch(_paperMapRt);
            var paperRaw = paperGo.AddComponent<RawImage>();
            paperRaw.texture = paperTex;
            paperRaw.color = paperTex != null ? new Color(0.98f, 0.95f, 0.89f, 1f) : new Color(0.84f, 0.78f, 0.65f, 1f);
            paperRaw.raycastTarget = false;
            _paperMapGroup = paperGo.AddComponent<CanvasGroup>();
            _paperMapGroup.alpha = 0f;
            _paperMapGroup.blocksRaycasts = false;
            _paperMapGroup.interactable = false;

            // Nameplate layer (under modals & HUD bars, above 2D paper map)
            var lblGo = new GameObject("Nameplates");
            lblGo.transform.SetParent(_safe, false);
            _labelsLayer = lblGo.AddComponent<RectTransform>();
            UiSkin.Stretch(_labelsLayer);

            CreateNameplates();

            // Interactive miniature diorama minimap (bottom-right above bottom action bar)
            var mmGo = new GameObject("WorldMapMinimap");
            mmGo.transform.SetParent(_safe, false);
            _minimap = mmGo.AddComponent<WorldMapMinimap>();
            _minimap.Initialize(_skin, _safe, mapView, _state);

            // Top resource bar (clean wrought-iron ledger strip)
            RectTransform topBar = _skin.Box(_safe, "TopBar", UiSkin.Lacquer, UiSkin.BrassDim, 1.3f, true);
            RectTransform topOuter = (RectTransform)topBar.parent;
            topOuter.anchorMin = new Vector2(0f, 1f);
            topOuter.anchorMax = new Vector2(1f, 1f);
            topOuter.pivot = new Vector2(0.5f, 1f);
            topOuter.anchoredPosition = new Vector2(0f, -8f);
            topOuter.sizeDelta = new Vector2(-24f, 44f);

            OfficerDef off = CampaignCatalog.FindOfficer(_state.player.name);
            _heroPortrait = RiverMarch.Battle.HeroPortraitService.LoadOrCapture();
            Texture2D pTex = _heroPortrait != null ? _heroPortrait : Resources.Load<Texture2D>(off.PortraitResource);
            var pGo = new GameObject("Thumb");
            pGo.transform.SetParent(topBar, false);
            var pRaw = pGo.AddComponent<RawImage>();
            pRaw.texture = pTex;
            pRaw.uvRect = _heroPortrait != null ? new Rect(0f, 0f, 1f, 1f) : new Rect(0.12f, 0.14f, 0.76f, 0.80f);
            pRaw.color = pTex != null ? Color.white : UiSkin.Slate;
            UiSkin.AnchorRect(pRaw.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(8f, 0f), new Vector2(32f, 32f));

            _topInfoText = _skin.Label(topBar, "", 15, UiSkin.Parchment, TextAnchor.MiddleLeft, true, false);
            UiSkin.SetOffsets(_topInfoText.rectTransform, 50f, 2f, 296f, 2f);

            Button audBtn = _skin.Btn(topBar, "音量", UiSkin.LacquerCard, () =>
            {
                if (_audioPanel == null) _audioPanel = new AudioSettingsPanel(_skin, _safe, SyncAudioButton);
                _audioPanel.Toggle();
            }, 12, UiSkin.Parchment, UiSkin.BrassDim);
            _audioBtnText = audBtn.GetComponentInChildren<Text>();
            UiSkin.AnchorRect((RectTransform)audBtn.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-224f, 0f), new Vector2(58f, 28f));
            if (Application.isPlaying) SyncAudioButton();

            Button qBtn = _skin.Btn(topBar, _quality != null ? _quality.TierLabel : "画质", UiSkin.LacquerCard, () =>
            {
                if (_quality != null && _qualityBtnText != null) _qualityBtnText.text = _quality.CycleTier();
            }, 12, UiSkin.Parchment, UiSkin.BrassDim);
            _qualityBtnText = qBtn.GetComponentInChildren<Text>();
            UiSkin.AnchorRect((RectTransform)qBtn.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-94f, 0f), new Vector2(122f, 28f));

            Button homeBtn = _skin.Btn(topBar, "主菜单", UiSkin.Crimson, () => _runtime?.ReturnToTitle(), 12, UiSkin.BrassBright, UiSkin.BrassDim);
            UiSkin.AnchorRect((RectTransform)homeBtn.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-8f, 0f), new Vector2(78f, 28f));

            // Compact top-right terrain & 2D map toggle strip
            RectTransform paceBox = _skin.Box(_safe, "PacePill", new Color(0.068f, 0.060f, 0.052f, 0.82f), UiSkin.BrassDim, 1.0f, false);
            UiSkin.AnchorRect((RectTransform)paceBox.parent, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-12f, -58f), new Vector2(246f, 28f));
            _paceText = _skin.Label(paceBox, "", 12, UiSkin.Brass, TextAnchor.MiddleCenter, false, false);
            UiSkin.Stretch(_paceText.rectTransform, 6f, 2f);

            Button modeBtn = _skin.Btn(_safe, "舆图简图", new Color(0.068f, 0.060f, 0.052f, 0.86f), () =>
            {
                _forcePaperMap = !_forcePaperMap;
                if (_forcePaperMap)
                {
                    mapView?.ResetView();
                    _paperAlpha = 1f;
                    if (_paperMapGroup != null) _paperMapGroup.alpha = 1f;
                }
                if (_mapModeBtnText != null) _mapModeBtnText.text = _forcePaperMap ? "切回 3D 沙盘" : "舆图简图";
                RefreshNameplates();
            }, 12, UiSkin.BrassBright, UiSkin.BrassDim);
            _mapModeBtnText = modeBtn.GetComponentInChildren<Text>();
            UiSkin.AnchorRect((RectTransform)modeBtn.transform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-12f, -92f), new Vector2(116f, 28f));

            // Bottom unified wrought-iron command strip (replaces 9 rainbow jelly pills)
            RectTransform botBar = _skin.Box(_safe, "BottomBar", new Color(0.066f, 0.058f, 0.050f, 0.92f), UiSkin.BrassDim, 1.3f, true);
            RectTransform botRt = (RectTransform)botBar.parent;
            botRt.anchorMin = new Vector2(0.5f, 0f);
            botRt.anchorMax = new Vector2(0.5f, 0f);
            botRt.pivot = new Vector2(0.5f, 0f);
            botRt.anchoredPosition = new Vector2(0f, 12f);
            botRt.sizeDelta = new Vector2(936f, 42f);
            var hlg = botBar.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(6, 6, 3, 3);
            hlg.spacing = 2f;
            hlg.childControlWidth = true; hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false; hlg.childForceExpandHeight = true;

            (string label, Color textCol, Color washCol, Action act)[] botItems =
            {
                ("停步", UiSkin.Parchment, Color.clear, StopMarch),
                ("驻留1日", UiSkin.Parchment, Color.clear, WaitOneDay),
                ("剿匪", new Color(0.95f, 0.62f, 0.56f), new Color(0.32f, 0.10f, 0.08f, 0.55f), MarchNearestBandit),
                ("商路", UiSkin.Parchment, Color.clear, OpenRoutesModal),
                ("天下", UiSkin.Parchment, Color.clear, OpenCouncilModal),
                ("行囊", UiSkin.BrassBright, new Color(0.28f, 0.21f, 0.10f, 0.62f), () => OpenTown(null, TownTab.Pack)),
                ("档案", UiSkin.Parchment, Color.clear, OpenProfileModal),
                ("演武", new Color(0.95f, 0.62f, 0.56f), new Color(0.32f, 0.10f, 0.08f, 0.55f), OpenSkirmishModal),
                ("全图", UiSkin.Muted, Color.clear, () => mapView?.ResetView()),
            };
            for (int i = 0; i < botItems.Length; i++)
            {
                var item = botItems[i];
                Button b = _skin.Btn(botBar, item.label, item.washCol, item.act, 14, item.textCol, Color.clear);
                UiSkin.SetFlex(b, 1f, -1f, 80f);
                if (i < botItems.Length - 1)
                {
                    Image sep = _skin.Img(botBar, "Sep", _skin.White, new Color(UiSkin.BrassDim.r, UiSkin.BrassDim.g, UiSkin.BrassDim.b, 0.35f), false);
                    var sepLe = sep.gameObject.AddComponent<LayoutElement>();
                    sepLe.minWidth = 1f; sepLe.preferredWidth = 1f; sepLe.flexibleWidth = 0f;
                }
            }

            // Toast notification banner
            RectTransform tBox = _skin.Box(_safe, "Toast", UiSkin.LacquerSolid, UiSkin.Brass, 2f, false);
            _toastGo = tBox.parent.gameObject;
            UiSkin.AnchorRect((RectTransform)_toastGo.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -68f), new Vector2(540f, 38f));
            _toastText = _skin.Label(tBox, "", 16, UiSkin.BrassBright, TextAnchor.MiddleCenter, true, false);
            UiSkin.Stretch(_toastText.rectTransform, 10f, 2f);
            _toastGo.SetActive(false);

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
                    mapView?.SyncActors(false, 0f);
                    RefreshNameplates();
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
                });
        }

        private void CreateNameplates()
        {
            for (int i = 0; i < _state.cities.Count; i++)
            {
                CityData city = _state.cities[i];
                Button b = _skin.Btn(_labelsLayer, city.name, new Color(0.08f, 0.10f, 0.11f, 0.88f), () => OpenCityQuickModal(city), 13, CampaignCatalog.FactionLabelColor(city.faction), UiSkin.BrassDim);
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
                Button b = _skin.Btn(_labelsLayer, e.name, new Color(0.18f, 0.10f, 0.06f, 0.88f), () => MarchToBandit(e), 12, new Color(1.0f, 0.78f, 0.48f), new Color(0.86f, 0.48f, 0.20f, 0.85f));
                var rt = (RectTransform)b.transform;
                rt.sizeDelta = new Vector2(114f, 22f);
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

            HandleKeyboard(udt);
            if (!IsModalOpen) HandlePointerAndTouch();

            bool moving = false;
            if (!IsModalOpen && !_state.paused)
            {
                moving = StepMarch(dt);
            }

            mapView?.SyncActors(moving, dt);
            // Disable abrupt 2D sticker auto-crossfade: zoomed-out view now shows real chunked 3D faction territory rings
            // (players can still click "舆图简图" manually to view the antique parchment scroll)
            if (_paperMapGroup != null && mapView != null)
            {
                float targetAlpha = _forcePaperMap ? 1f : 0f;
                _paperAlpha = Mathf.MoveTowards(_paperAlpha, targetAlpha, udt * 4.5f);
                _paperMapGroup.alpha = _paperAlpha;
            }
            if (_marchCorners.Count > _marchCornerIdx)
                mapView?.SetRouteCorners(_marchCorners, _marchCornerIdx);
            else
                mapView?.SetRoute(_marchTarget);
            RefreshNameplates();

            _hudRefreshTimer += udt;
            if (_hudRefreshTimer >= 0.25f)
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

            if (kb.spaceKey.wasPressedThisFrame) StopMarch();
            if (kb.homeKey.wasPressedThisFrame) mapView?.ResetView();
            if (kb.lKey.wasPressedThisFrame) _showLabels = !_showLabels;
            if (kb.bKey.wasPressedThisFrame) MarchNearestBandit();
            if (kb.tKey.wasPressedThisFrame) OpenCouncilModal();
            if (kb.fKey.wasPressedThisFrame) OpenRoutesModal();
            if (kb.kKey.wasPressedThisFrame) OpenTown(null, TownTab.Pack);
            if (kb.cKey.wasPressedThisFrame) OpenProfileModal();
            if (kb.mKey.wasPressedThisFrame) OpenSkirmishModal();
            if (kb.gKey.wasPressedThisFrame) LaunchHulao();
            if (kb.jKey.wasPressedThisFrame) LaunchCourt();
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
                    OpenCityQuickModal(_state.cities[i]);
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
                    MarchToBandit(_state.enemies[i]);
                    return;
                }
            }
            _arrivalCity = null;
            _chaseLordId = "";
            _chaseBanditId = "";
            SetNavDestination(pt);
        }

        private void SetNavDestination(Vector2 mapPt)
        {
            if (_state == null) return;
            Vector3 startW = new(CampaignReliefMath.ToWorldX(_state.player.x), 0.6f, CampaignReliefMath.ToWorldZ(_state.player.y));
            Vector3 destW = new(CampaignReliefMath.ToWorldX(mapPt.x), 0.6f, CampaignReliefMath.ToWorldZ(mapPt.y));

            // Snap clicked water targets cleanly onto the nearest dry walkable NavMesh point!
            if (UnityEngine.AI.NavMesh.SamplePosition(destW, out var destHit, 18f, UnityEngine.AI.NavMesh.AllAreas))
            {
                destW = destHit.position;
                mapPt = new Vector2(CampaignReliefMath.ToMapX(destW.x), CampaignReliefMath.ToMapY(destW.z));
            }
            _marchTarget = mapPt;
            _marchCorners.Clear();
            _marchCornerIdx = 0;

            if (UnityEngine.AI.NavMesh.SamplePosition(startW, out var startHit, 10f, UnityEngine.AI.NavMesh.AllAreas) &&
                UnityEngine.AI.NavMesh.CalculatePath(startHit.position, destW, UnityEngine.AI.NavMesh.AllAreas, ScratchPath) &&
                ScratchPath.corners.Length >= 2)
            {
                _marchCorners.AddRange(ScratchPath.corners);
                _marchCornerIdx = 1;
            }
        }

        private void StepLordsNavMesh(float dt)
        {
            if (_state == null || _state.officers == null) return;
            for (int i = 0; i < _state.officers.Count; i++)
            {
                LordData lord = _state.officers[i];
                if (lord.recovery > 0) continue;
                CityData dest = _state.cities.Find(t => t.id == lord.destination);
                if (dest == null) continue;

                Vector3 lWorld = new(CampaignReliefMath.ToWorldX(lord.x), 0.6f, CampaignReliefMath.ToWorldZ(lord.y));
                float roadMult = 1.0f;
                if (_roadQuery != null) _roadQuery.Query(lWorld, out _, out roadMult);
                float worldSpeed = CampaignRules.LordSpeed(_state, lord) * roadMult * CampaignReliefMath.Unit;

                if (!_lordPaths.TryGetValue(lord.id, out var cached) || cached.destId != dest.id || cached.corners == null || cached.idx >= cached.corners.Count)
                {
                    Vector3 dWorld = new(CampaignReliefMath.ToWorldX(dest.x), 0.6f, CampaignReliefMath.ToWorldZ(dest.y));
                    var corners = new List<Vector3>();
                    if (UnityEngine.AI.NavMesh.SamplePosition(lWorld, out var sh, 10f, UnityEngine.AI.NavMesh.AllAreas) &&
                        UnityEngine.AI.NavMesh.SamplePosition(dWorld, out var dh, 10f, UnityEngine.AI.NavMesh.AllAreas) &&
                        UnityEngine.AI.NavMesh.CalculatePath(sh.position, dh.position, UnityEngine.AI.NavMesh.AllAreas, ScratchPath) &&
                        ScratchPath.corners.Length >= 2)
                    {
                        corners.AddRange(ScratchPath.corners);
                        cached = (dest.id, corners, 1);
                        _lordPaths[lord.id] = cached;
                    }
                    else
                    {
                        float lx = lord.x, ly = lord.y;
                        CampaignRules.MoveTowards(ref lx, ref ly, dest.x, dest.y, CampaignRules.LordSpeed(_state, lord) * dt);
                        lord.x = lx; lord.y = ly;
                        continue;
                    }
                }

                Vector3 nextW = cached.corners[cached.idx];
                Vector3 toNext = new(nextW.x - lWorld.x, 0f, nextW.z - lWorld.z);
                float step = worldSpeed * dt;
                if (toNext.magnitude <= step + 0.12f)
                {
                    lord.x = CampaignReliefMath.ToMapX(nextW.x);
                    lord.y = CampaignReliefMath.ToMapY(nextW.z);
                    cached.idx++;
                    _lordPaths[lord.id] = cached;
                }
                else
                {
                    Vector3 np = lWorld + toNext.normalized * step;
                    lord.x = CampaignReliefMath.ToMapX(np.x);
                    lord.y = CampaignReliefMath.ToMapY(np.z);
                }
            }
        }

        private bool StepMarch(float dt)
        {
            if (!string.IsNullOrEmpty(_chaseBanditId))
            {
                EnemyParty b = _state.enemies.Find(x => x.id == _chaseBanditId);
                if (b != null) SetNavDestination(new Vector2(b.x, b.y));
                else _chaseBanditId = "";
            }
            else if (!string.IsNullOrEmpty(_chaseLordId))
            {
                LordData l = _state.officers.Find(x => x.id == _chaseLordId && x.recovery <= 0);
                if (l != null) SetNavDestination(new Vector2(l.x, l.y));
                else _chaseLordId = "";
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
                if (l.recovery > 0) continue;
                bool isHostile = _state.hasPledge && _state.pledge != l.faction;
                if ((_chaseLordId == l.id || isHostile) && CampaignRules.Distance(_state.player.x, _state.player.y, l.x, l.y) <= 30f)
                {
                    StopMarch();
                    if (isHostile) EngageLord(l);
                    else OpenLordModal(l);
                    return false;
                }
            }

            // Check city arrival
            if (_arrivalCity != null && CampaignRules.Distance(_state.player.x, _state.player.y, _arrivalCity.x, _arrivalCity.y) <= 38f)
            {
                CityData city = _arrivalCity;
                TownTab tab = _arrivalTab;
                bool atk = _arrivalAttack;
                _state.player.x = city.x;
                _state.player.y = city.y;
                StopMarch();
                if (atk || CampaignRules.IsHostile(_state, city))
                {
                    EngageCity(city);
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

        public void StopMarch()
        {
            _marchTarget = null;
            _marchCorners.Clear();
            _marchCornerIdx = 0;
            _arrivalCity = null;
            _chaseLordId = "";
            _chaseBanditId = "";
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
            _chaseLordId = "";
            _chaseBanditId = e.id;
            SetNavDestination(new Vector2(e.x, e.y));
            GameAudioManager.FindExisting()?.PlayUi(UiSoundKind.March);
            ShowToast($"进军追击：{e.name}", 1.8f);
        }

        private void MarchToCity(CityData city, TownTab tab, bool attack)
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
                else OpenTown(city, tab);
                return;
            }
            _arrivalCity = city;
            _arrivalTab = tab;
            _arrivalAttack = attack;
            SetNavDestination(new Vector2(city.x, city.y));
            GameAudioManager.FindExisting()?.PlayUi(UiSoundKind.March);
            ShowToast(attack ? $"大军开拔攻打{city.name}！" : $"行军前往{city.name}…", 1.8f);
        }

        private void OpenTown(CityData city, TownTab tab)
        {
            CloseModal();
            if (city != null && _runtime != null)
            {
                _runtime.EnterTownStreet(city.id, tab);
                return;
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

        private void OpenCityQuickModal(CityData city)
        {
            OpenModal($"[{CampaignCatalog.SettlementLabel(city.kind)}] {CampaignCatalog.FactionBanner(city.faction)} · {city.name}");
            if (HanRecords.Cities.TryGetValue(city.id, out var region))
                AddModalText($"{region.province} · {region.seat}　农产 +{region.farm / 150} 粮/日　商税 +{region.trade / 100} 资/日", 26f);
            if (city.wounded.Total + city.recovered.Total > 0)
                AddModalText($"伤兵营　疗养 {city.wounded.Total} 人 · 可归队 {city.recovered.Total} 人", 26f);
            GoodKind spec = CampaignRules.Specialty(city);
            MarketQuote m = CampaignRules.GetMarket(city, spec);
            float eta = CampaignRules.EtaSeconds(_state, city.x, city.y);
            bool hostile = CampaignRules.IsHostile(_state, city);
            if (hostile && CampaignRules.WallBonus(city.id) > 0)
                AddModalText($"城防坚固 · 攻城夺营耗时 +{CampaignRules.WallBonus(city.id)}%", 26f);

            AddModalText($"守军：{city.garrison} 人　预计行程：约 {eta:F1} 秒　状态：" + (hostile ? "<color=#FF8870>敌对城池</color>" : "<color=#7BE0B8>可自由入城</color>"), 32f, 16);
            AddModalText($"特产：{CampaignCatalog.Wares[(int)spec].Name}　买价 {m.BuyPrice} / 卖价 {m.SellPrice}　库存 {m.Stock}　日产 {CampaignRules.SpecialtyOutput(city)}", 28f);
            if (city.project.active)
                AddModalText($"在建工程：{CampaignCatalog.Buildings[(int)city.project.kind].Name}（剩 {city.project.remaining} 日）", 26f, 14, UiSkin.Brass);

            RectTransform row = UiSkin.AddFixedRow(_modalBody, "CityActs", 48f, 10f);
            if (hostile)
            {
                UiSkin.SetFlex(_skin.Btn(row, "出兵攻城（夺关战）", UiSkin.Crimson, () => MarchToCity(city, TownTab.Market, true), 16, UiSkin.BrassBright), 1f);
            }
            else
            {
                Branch local = CampaignRules.LocalBranch(city);
                string troop = CampaignCatalog.Units[(int)local].Name;
                AddModalText($"本地募兵 · {troop} 八折　每人 {CampaignRules.RecruitCost(city, local)} 资　按当前军资与编制可招 {CampaignRules.RecruitLimit(_state, city, local)} 人", 28f);
                UiSkin.SetFlex(_skin.Btn(row, "赴营募兵", UiSkin.Jade, () => MarchToCity(city, TownTab.Barracks, false), 16), 1f);
                UiSkin.SetFlex(_skin.Btn(row, "入城", UiSkin.GoldBtn, () => MarchToCity(city, TownTab.Market, false), 16, UiSkin.BrassBright), 1f);

                UiSkin.SetFlex(_skin.Btn(row, "营建", UiSkin.Cobalt, () => MarchToCity(city, TownTab.Build, false), 16), 1f);
                UiSkin.SetFlex(_skin.Btn(row, "会馆", UiSkin.Slate, () => MarchToCity(city, TownTab.Shipments, false), 16), 1f);
            }
        }

        private void OpenLordModal(LordData lord)
        {
            OpenModal($"{CampaignCatalog.FactionBanner(lord.faction)} · {lord.name}");
            if (HanRecords.Lords.TryGetValue(lord.name, out var profile))
                AddModalText($"统率 {profile.command}　武力 {profile.war}　智略 {profile.intellect}", 28f);
            CityData dest = _state.cities.Find(t => t.id == lord.destination);
            bool hostile = _state.hasPledge && _state.pledge != lord.faction;
            AddModalText($"兵力：{lord.troops.Total} 人　动向：前往 {(dest != null ? dest.name : "整编中")}　关系：" + (hostile ? "<color=#FF8870>敌军</color>" : "中立/友军"), 34f, 16);
            RectTransform row = UiSkin.AddFixedRow(_modalBody, "LordActs", 46f, 10f);
            UiSkin.SetFlex(_skin.Btn(row, hostile ? "追击交战" : "追随接近", UiSkin.Jade, () =>
            {
                CloseModal();
                _chaseLordId = lord.id;
                SetNavDestination(new Vector2(lord.x, lord.y));
            }, 15), 1f);
            UiSkin.SetFlex(_skin.Btn(row, "立即邀战", UiSkin.Crimson, () => { CloseModal(); EngageLord(lord); }, 15, UiSkin.BrassBright), 1f);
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

        private void OpenProfileModal()
        {
            OfficerDef off = CampaignCatalog.FindOfficer(_state.player.name);
            TravelInfo ti = CampaignRules.GetTravelInfo(_state, _state.player.x, _state.player.y);
            var (df, dg) = CampaignRules.DailyCost(_state, true);
            OpenModal($"{off.Name} · {off.Army}");
            AddModalText($"特长：<b>{off.Trait}</b>（{off.Bonus}）　效力：" + (_state.hasPledge ? CampaignCatalog.FactionBanner(_state.pledge) + "军" : "独立义军"), 30f);
            AddModalText($"声望：{_state.renown}　带兵上限：{CampaignRules.TroopCapacity(_state)}　平匪：{_state.victories}/3　履约：{_state.deliveries}　贸易盈亏：{_state.profit}", 28f);
            AddModalText($"行速：{ti.Speed:F0} 里/秒（{ti.LandName} ×{ti.RoadFactor:F2} · 骑兵 ×{ti.CavalryFactor:F2} · 编制 ×{ti.SizeFactor:F2} · 士气 ×{ti.MoraleFactor:F2} · 负重 ×{ti.CargoFactor:F2}）", 42f, 13, UiSkin.Muted);
            AddModalText($"行军日耗：粮草 {df} / 军饷 {dg}　货舱：{CampaignRules.CargoLoad(_state)}/{CampaignRules.CargoHoldCapacity(_state)}", 26f, 14);
            AddModalText("<b>兵册明细</b>", 28f, 15, UiSkin.Brass);
            var parts = new List<string>();
            for (int i = 0; i < CampaignConstants.TroopKindCount; i++)
            {
                int n = _state.player.troops.counts[i];
                if (n > 0) parts.Add($"{CampaignCatalog.Units[i].Name} ×{n}");
            }
            AddModalText(parts.Count > 0 ? string.Join("　", parts) : "暂无士兵", 48f, 14);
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
            if (_state == null || _topInfoText == null) return;
            OfficerDef off = CampaignCatalog.FindOfficer(_state.player.name);
            string heroName = RiverMarch.Battle.ModularHeroRecipe.Load().heroName;
            string fac = _state.hasPledge ? CampaignCatalog.FactionBanner(_state.pledge) : "独";
            _topInfoText.text = $"<color=#E8BE73>[{fac}] {(string.IsNullOrEmpty(heroName) ? off.Name : heroName)}</color>   第 {_state.day} 日   军资 {_state.player.gold}   粮草 {_state.player.food}   士气 {_state.player.morale}   兵力 {_state.player.troops.Total}/{CampaignRules.TroopCapacity(_state)}   声望 {_state.renown}   平匪 {_state.victories}/3";
            if (_paceText != null)
            {
                Vector3 curW = new(CampaignReliefMath.ToWorldX(_state.player.x), 0.6f, CampaignReliefMath.ToWorldZ(_state.player.y));
                if (_roadQuery != null)
                    _currentRoadTier = _roadQuery.Query(curW, out _, out _currentRoadSpeedMult);
                string roadLabel = WorldRoadQuery.FormatStatus(_currentRoadTier);
                string act = _marchTarget.HasValue ? $"{roadLabel}" : "驻步 · 点击地图行军";
                _paceText.text = $"{act}";
            }
        }

        public void RefreshNameplates()
        {
            if (mapView == null || _labelsLayer == null || _state == null) return;
            Camera uiCam = _canvas != null && _canvas.renderMode == RenderMode.ScreenSpaceCamera ? _canvas.worldCamera : null;
            Camera viewCam = mapView.MapCamera != null ? mapView.MapCamera : Camera.main;
            float viewW = viewCam != null ? viewCam.pixelWidth : Screen.width;
            float viewH = viewCam != null ? viewCam.pixelHeight : Screen.height;

            bool Place(RectTransform rt, float mx, float my, float extraH, bool offsetCity, float yNudge)
            {
                if (!_showLabels) { rt.gameObject.SetActive(false); return false; }
                if (_paperAlpha > 0.55f && _paperMapRt != null)
                {
                    Rect r = _labelsLayer.rect;
                    float nx = Mathf.Clamp01(mx / CampaignConstants.MapWidth);
                    float ny = Mathf.Clamp01(1f - my / CampaignConstants.MapHeight);
                    // Exact inset matching WorldMapArtBaker's parchment ink border (4.5% X, 6.5% Y)
                    float padX = r.width * 0.045f;
                    float padY = r.height * 0.065f;
                    float px = Mathf.Lerp(r.xMin + padX, r.xMax - padX, nx);
                    float py = Mathf.Lerp(r.yMin + padY, r.yMax - padY, ny);
                    rt.gameObject.SetActive(true);
                    rt.anchoredPosition = new Vector2(px, py);
                    return true;
                }
                Vector3 sp = mapView.ProjectToScreen(mx, my, extraH, offsetCity);
                if (sp.z < 0f || sp.x < -30f || sp.x > viewW + 30f || sp.y < 96f || sp.y > viewH - 96f)
                {
                    rt.gameObject.SetActive(false);
                    return false;
                }
                if (sp.x > viewW - 350f && sp.y > viewH - 138f)
                {
                    rt.gameObject.SetActive(false);
                    return false;
                }
                rt.gameObject.SetActive(true);
                RectTransformUtility.ScreenPointToLocalPointInRectangle(_labelsLayer, sp, uiCam, out Vector2 lp);
                rt.anchoredPosition = lp + new Vector2(0f, yNudge);
                return true;
            }

            var placedLabels = new List<(RectTransform rt, bool movable)>(48);

            for (int i = 0; i < _state.cities.Count; i++)
            {
                CityData c = _state.cities[i];
                if (!_cityLabels.TryGetValue(c.id, out var entry)) continue;
                if (Place(entry.rt, c.x, c.y, 1.2f, false, -26f))
                {
                    string mark = _state.shipment.active && _state.shipment.dest == c.id ? "◆ " : "";
                    entry.txt.text = $"{mark}{c.name} · {c.garrison}";
                    entry.txt.color = CampaignCatalog.FactionLabelColor(c.faction);
                    placedLabels.Add((entry.rt, false));
                }
            }

            string ShortLordName(string full)
            {
                int dot = full.IndexOf('·');
                return dot >= 0 && dot + 1 < full.Length ? full.Substring(dot + 1) : full;
            }

            for (int i = 0; i < _state.officers.Count; i++)
            {
                LordData l = _state.officers[i];
                if (!_lordLabels.TryGetValue(l.id, out var entry)) continue;
                if (l.recovery > 0) { entry.rt.gameObject.SetActive(false); continue; }
                if (Place(entry.rt, l.x, l.y, 2.5f, true, 24f))
                {
                    entry.txt.text = $"{ShortLordName(l.name)} · {l.troops.Total}";
                    entry.txt.color = CampaignCatalog.FactionLabelColor(l.faction);
                    placedLabels.Add((entry.rt, true));
                }
            }

            foreach (var kv in _banditLabels)
            {
                EnemyParty e = _state.enemies.Find(x => x.id == kv.Key);
                if (e == null) { kv.Value.rt.gameObject.SetActive(false); continue; }
                if (Place(kv.Value.rt, e.x, e.y, 2.2f, false, 20f))
                {
                    string mark = _state.contractEnemyId == e.id ? "★ " : "";
                    kv.Value.txt.text = $"{mark}{e.name} · {e.troops.Total}";
                    placedLabels.Add((kv.Value.rt, true));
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
