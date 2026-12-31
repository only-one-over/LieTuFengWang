using System;
using System.Collections.Generic;
using RiverMarch.Campaign;
using RiverMarch.Combat;
using RiverMarch.Mobile;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace RiverMarch.Battle
{
    /// <summary>
    /// 3D Troop Editor turntable scene ("兵种编辑") built on ModularHeroAppearance + ProWarHorse.
    /// Allows editing all 4 CustomTroopLibrary slots in 3D with real-time weapon/shield thumbnails,
    /// armor parts, faction dyeing, mounted warhorse preview for cavalry, stats, and motion trials.
    /// </summary>
    public sealed class TroopForgeController : MonoBehaviour
    {
        public const string SceneName = "TroopForge";

        [SerializeField] private Camera forgeCamera;
        [SerializeField] private Transform pedestalRoot;
        [SerializeField] private ModularHeroAppearance previewUnit;
        [SerializeField] private GameObject previewHorseObject;

        private WarHorseVisual _previewHorse;

        private UiSkin _skin;
        private ItemPreviewStudio _previewStudio;
        private Canvas _canvas;
        private RectTransform _safe;
        private CustomTroopLibrary _lib;
        private int _activeSlot;
        private int _activeTab;
        private RectTransform _drawerBody;
        private Text _toast;
        private Text _statCard;
        private float _toastTimer;
        private readonly Button[] _tabBtns = new Button[4];
        private readonly Image[] _tabUnderlines = new Image[4];
        private readonly Text[] _tabCaptions = new Text[4];
        private RectTransform _slotStripContent;
        private Button _overviewBtn;
        private Text _overviewBtnText;
        private GameObject _overviewOverlay;
        private RectTransform _overviewList;
        private Text _overviewHeader;
        private readonly Dictionary<string, Texture2D> _troopThumbs = new();

        private Transform _unitHips;
        private float _horseSpeedPreview;
        private float _horsePreviewTimer;

        // Turntable camera state (3/4 heroic Bannerlord framing!)
        private float _yaw = 158f;
        private float _targetYaw = 158f;
        private float _dist = 4.35f;
        private float _targetDist = 4.35f;
        private float _focusY = 1.04f;
        private float _targetFocusY = 1.04f;
        private bool _dragging;
        private bool _touchDragging;
        private bool _touchPinching;
        private float _lastPinchDist;
        private Vector2 _lastMouse;

        public Canvas ForgeCanvas => _canvas;
        private CustomTroopDef Current => _lib.slots[Mathf.Clamp(_activeSlot, 0, Mathf.Max(0, _lib.slots.Length - 1))];

        public static void Enter()
        {
            CampaignRuntime.NavigateTo(SceneName);
        }

        private void Start()
        {
            Time.timeScale = 1f;
            _lib = CustomTroopLibrary.Load();
            for (int i = 0; i < _lib.slots.Length; i++) _lib.slots[i].EnsureLookDefaults();

            if (forgeCamera == null) forgeCamera = Camera.main;
            QualityManager.ConfigureForgeCamera(forgeCamera);
            if (previewUnit == null) previewUnit = FindAnyObjectByType<ModularHeroAppearance>();
            EnsureHorseVisual();

            ApplyCurrent(updateCameraPreset: true);
            BuildUi();
            ApplyCamera(true);
        }

        private bool _previewHorseIsSynty;

        private void EnsureHorseVisual(EquipMountDef mount = null)
        {
            var cat = MountVisualCatalog.Load();
            bool wantSynty = mount != null && mount.UseSyntyModel && cat != null && cat.syntySkeletonCompatible && cat.syntyWarHorsePrefab != null;
            if (_previewHorse != null && _previewHorseIsSynty == wantSynty) return;

            if (_previewHorse != null)
            {
                _previewHorse.ClearRider();
                Destroy(previewHorseObject);
                previewHorseObject = null;
                _previewHorse = null;
            }
            if (previewHorseObject == null && pedestalRoot != null)
            {
                Transform found = pedestalRoot.Find("PreviewWarHorse");
                if (found != null)
                {
                    bool foundSynty = found.Find("SyntyHorseMesh") != null;
                    if (foundSynty == wantSynty) previewHorseObject = found.gameObject;
                    else Destroy(found.gameObject);
                }
            }
            if (previewHorseObject == null && pedestalRoot != null)
            {
                GameObject src = mount != null ? MountVisualCatalog.ResolvePrefab(mount)
                    : (Resources.Load<GameObject>("HorsePro/ProWarHorse") ?? Resources.Load<GameObject>("Architecture/WarHorse"));
                if (src != null)
                {
                    previewHorseObject = Instantiate(src, pedestalRoot);
                    previewHorseObject.name = wantSynty ? "PreviewWarHorse_Synty" : "PreviewWarHorse";
                    previewHorseObject.transform.localPosition = Vector3.zero;
                    previewHorseObject.transform.localRotation = Quaternion.identity;
                }
            }
            if (previewHorseObject != null)
            {
                // The serialized preview starts hidden. Its Animator needs to be live for gait detection.
                previewHorseObject.SetActive(true);
                _previewHorse = previewHorseObject.GetComponent<WarHorseVisual>() ?? previewHorseObject.AddComponent<WarHorseVisual>();
                _previewHorse.Init(null, crowdMount: false);
                _previewHorseIsSynty = _previewHorse.IsSyntyHorse;
            }
        }

        private void OnDestroy()
        {
            DisposeTroopThumbs();
            _previewStudio?.Dispose();
            _skin?.Dispose();
            if (_canvas != null) Destroy(_canvas.gameObject);
        }

        private void DisposeTroopThumbs()
        {
            foreach (var kv in _troopThumbs)
            {
                if (kv.Value == null) continue;
                if (Application.isPlaying) Destroy(kv.Value);
                else DestroyImmediate(kv.Value);
            }
            _troopThumbs.Clear();
        }

        private void Update()
        {
            HandleTurntableInput();
            if (_horsePreviewTimer > 0f)
            {
                _horsePreviewTimer -= Time.unscaledDeltaTime;
                if (_horsePreviewTimer <= 0f)
                {
                    _horseSpeedPreview = 0f;
                    if (previewUnit && Current.branch == Branch.Cavalry) previewUnit.PlayPreview("ride_idle");
                }
            }
            if (_previewHorse != null && _previewHorse.gameObject.activeInHierarchy)
            {
                var hAnim = _previewHorse.GetComponentInChildren<Animator>();
                if (hAnim != null && hAnim.runtimeAnimatorController != null)
                    _previewHorse.UpdatePose(_horseSpeedPreview, 0f, 0f, false);
            }
            ApplyCamera(false);

            if (_toastTimer > 0f && _toast != null)
            {
                _toastTimer -= Time.unscaledDeltaTime;
                if (_toastTimer <= 0f) _toast.text = "";
            }
        }

        private void LateUpdate()
        {
            if (previewUnit == null || _previewHorse == null) return;
            if (!_previewHorse.gameObject.activeSelf)
            {
                _previewHorse.ClearRider();
                return;
            }
            if (_unitHips == null)
            {
                var anim = previewUnit.GetComponent<Animator>();
                _unitHips = WarHorseVisual.FindRiderHips(anim);
            }
            if (_unitHips != null)
                _previewHorse.BindRider(previewUnit.transform, _unitHips);
        }

        private void HandleTurntableInput()
        {
            var mouse = Mouse.current;
            if (mouse != null)
            {
                bool overUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
                if (mouse.leftButton.wasPressedThisFrame && !overUi)
                {
                    _dragging = true;
                    _lastMouse = mouse.position.ReadValue();
                }
                else if (mouse.leftButton.wasReleasedThisFrame)
                {
                    _dragging = false;
                }
                if (_dragging)
                {
                    Vector2 cur = mouse.position.ReadValue();
                    float dx = cur.x - _lastMouse.x;
                    _lastMouse = cur;
                    _targetYaw += dx * 0.55f;
                }
                float scroll = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(scroll) > 0.01f && !overUi)
                {
                    _targetDist = Mathf.Clamp(_targetDist - scroll * 0.0024f, 1.55f, 6.2f);
                }
            }

            var ts = Touchscreen.current;
            if (ts != null)
            {
                var t0 = ts.touches[0];
                var t1 = ts.touches[1];
                bool a0 = t0.press.isPressed;
                bool a1 = t1.press.isPressed;
                if (a0 && a1)
                {
                    float dist = Vector2.Distance(t0.position.ReadValue(), t1.position.ReadValue());
                    if (_touchPinching && _lastPinchDist > 8f)
                    {
                        float delta = dist - _lastPinchDist;
                        _targetDist = Mathf.Clamp(_targetDist - delta * 0.008f, 1.55f, 6.2f);
                    }
                    _touchPinching = true;
                    _lastPinchDist = dist;
                    _touchDragging = false;
                    return;
                }
                _touchPinching = false;

                if (t0.press.wasPressedThisFrame)
                {
                    bool overUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject(t0.touchId.ReadValue());
                    _touchDragging = !overUi;
                }
                else if (t0.press.wasReleasedThisFrame)
                {
                    _touchDragging = false;
                }
                if (a0 && _touchDragging)
                {
                    _targetYaw += t0.delta.ReadValue().x * 0.40f;
                }
            }
        }

        private void ApplyCamera(bool instant)
        {
            float k = instant ? 1f : Mathf.Min(1f, Time.unscaledDeltaTime * 9f);
            _yaw = Mathf.Lerp(_yaw, _targetYaw, k);
            _dist = Mathf.Lerp(_dist, _targetDist, k);
            _focusY = Mathf.Lerp(_focusY, _targetFocusY, k);

            if (pedestalRoot != null)
                pedestalRoot.rotation = Quaternion.Euler(0f, _yaw, 0f);
            if (forgeCamera != null)
            {
                Vector3 look = new(0.62f, _focusY, 0f);
                forgeCamera.transform.position = new Vector3(0.62f, _focusY + 0.18f, -_dist);
                forgeCamera.transform.LookAt(look);
            }
        }

        public void BuildUiForPreview()
        {
            if (_canvas != null) return;
            if (forgeCamera == null) forgeCamera = Camera.main;
            _lib = CustomTroopLibrary.Load();
            for (int i = 0; i < _lib.slots.Length; i++) _lib.slots[i].EnsureLookDefaults();
            if (previewUnit == null) previewUnit = FindAnyObjectByType<ModularHeroAppearance>();
            EnsureHorseVisual();
            ApplyCurrent(updateCameraPreset: true);
            BuildUi();
            ApplyCamera(true);
        }

        private void BuildUi()
        {
            _skin = new UiSkin();
            _canvas = _skin.CreateCanvas("TroopForgeCanvas", out _safe, 20);

            // Top-left masthead & navigation
            RectTransform seal = _skin.SealBadge(_safe, "兵", 34f, UiSkin.SealRed);
            UiSkin.AnchorRect(seal, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(24f, -20f), new Vector2(34f, 34f));

            Text title = _skin.DisplayLabel(_safe, "兵种编辑", 34, UiSkin.Parchment, TextAnchor.MiddleLeft, true);
            UiSkin.AnchorRect(title.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(68f, -15f), new Vector2(220f, 44f));

            Button backBtn = _skin.Btn(_safe, "返回主页", UiSkin.Lacquer, () => CampaignRuntime.Ensure().ReturnToTitle(), 14, UiSkin.Parchment, UiSkin.BrassDim);
            UiSkin.AnchorRect((RectTransform)backBtn.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(24f, -66f), new Vector2(106f, 34f));

            Button labBtn = _skin.Btn(_safe, "进入演武场", UiSkin.Jade, LabPlan.Enter, 14, UiSkin.Parchment, UiSkin.BrassDim);
            UiSkin.AnchorRect((RectTransform)labBtn.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(138f, -66f), new Vector2(116f, 34f));

            Button heroBtn = _skin.Btn(_safe, "人物编辑", UiSkin.LacquerCard, CharacterForgeController.Enter, 14, UiSkin.BrassBright, UiSkin.BrassDim);
            UiSkin.AnchorRect((RectTransform)heroBtn.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(262f, -66f), new Vector2(100f, 34f));

            _overviewBtn = _skin.Btn(_safe, $"兵种总览 ({_lib.slots.Length})", UiSkin.GoldBtn, OpenOverview, 14, UiSkin.BrassBright, UiSkin.Brass);
            UiSkin.AnchorRect((RectTransform)_overviewBtn.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(370f, -66f), new Vector2(132f, 34f));
            _overviewBtnText = _overviewBtn.GetComponentInChildren<Text>();

            // Compact live stat breakdown card (Base + Weapon + Shield + 11 Armor Slots + Mount - Weight Penalty)
            RectTransform card = _skin.Box(_safe, "TroopStatCard", new Color(0.06f, 0.052f, 0.044f, 0.84f), new Color(UiSkin.BrassDim.r, UiSkin.BrassDim.g, UiSkin.BrassDim.b, 0.72f), 1f, false);
            UiSkin.AnchorRect((RectTransform)card.parent, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(24f, -110f), new Vector2(452f, 96f));
            _statCard = _skin.Label(card, "", 12, UiSkin.Parchment, TextAnchor.UpperLeft, false, false);
            UiSkin.SetOffsets(_statCard.rectTransform, 14f, 8f, 14f, 8f);
            RefreshStatCard();

            _toast = _skin.Label(_safe, "拖动空白处 360° 旋转 · 滚轮缩放 · 骑兵自动预览战马", 13, UiSkin.Muted, TextAnchor.MiddleLeft, false, false);
            UiSkin.AnchorRect(_toast.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(24f, 18f), new Vector2(520f, 24f));

            // Bottom-left camera focus & trial bar
            var focusGo = new GameObject("FocusBar");
            focusGo.transform.SetParent(_safe, false);
            var fRt = focusGo.AddComponent<RectTransform>();
            UiSkin.AnchorRect(fRt, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(24f, 52f), new Vector2(560f, 38f));
            var fhlg = focusGo.AddComponent<HorizontalLayoutGroup>();
            fhlg.spacing = 8f;
            fhlg.childControlWidth = true;
            fhlg.childControlHeight = true;
            fhlg.childForceExpandWidth = true;

            _skin.Btn(fRt, "全身", UiSkin.Lacquer, () => SetFocus(Current.branch == Branch.Cavalry ? 1.46f : 1.04f, Current.branch == Branch.Cavalry ? 6.10f : 4.35f), 14);
            _skin.Btn(fRt, "头盔甲胄", UiSkin.Lacquer, () => SetFocus(Current.branch == Branch.Cavalry ? 2.15f : 1.50f, 2.05f), 14);
            _skin.Btn(fRt, "兵器盾牌", UiSkin.Lacquer, () => SetFocus(Current.branch == Branch.Cavalry ? 1.72f : 1.18f, 2.55f), 14);
            _skin.Btn(fRt, "试招", UiSkin.GoldBtn, PlayTrialMotion, 14, UiSkin.BrassBright, UiSkin.BrassDim);
            _skin.Btn(fRt, "随机", UiSkin.LacquerCard, RandomizeTroop, 14, UiSkin.Parchment, UiSkin.BrassDim);
            _skin.Btn(fRt, "重置", UiSkin.Slate, ResetCurrentSlot, 14, UiSkin.Muted, UiSkin.BrassDim);

            // Right-side sleek customization drawer
            RectTransform drawer = _skin.Box(_safe, "TroopForgeDrawer", new Color(0.062f, 0.053f, 0.045f, 0.92f), UiSkin.BrassDim, 1.2f, true);
            UiSkin.AnchorRect((RectTransform)drawer.parent, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-18f, 0f), new Vector2(408f, 680f));

            // Tab bar (3 clean tabs)
            var tabGo = new GameObject("Tabs");
            tabGo.transform.SetParent(drawer, false);
            var tabRt = tabGo.AddComponent<RectTransform>();
            tabRt.anchorMin = new Vector2(0f, 1f);
            tabRt.anchorMax = new Vector2(1f, 1f);
            tabRt.pivot = new Vector2(0.5f, 1f);
            tabRt.anchoredPosition = new Vector2(0f, -12f);
            tabRt.sizeDelta = new Vector2(-24f, 40f);
            var thlg = tabGo.AddComponent<HorizontalLayoutGroup>();
            thlg.spacing = 8f;
            thlg.childControlWidth = true;
            thlg.childControlHeight = true;
            thlg.childForceExpandWidth = true;

            string[] tabNames = { "武装", "头身", "臂腿", "面染" };
            for (int i = 0; i < tabNames.Length; i++)
            {
                int idx = i;
                _tabBtns[i] = _skin.TabBtn(tabRt, tabNames[i], () => SelectTab(idx), out _tabUnderlines[i], out _tabCaptions[i], 15);
            }

            Image div = _skin.Divider(drawer, "TabRule", new Color(UiSkin.Brass.r, UiSkin.Brass.g, UiSkin.Brass.b, 0.55f));
            div.rectTransform.anchorMin = new Vector2(0f, 1f);
            div.rectTransform.anchorMax = new Vector2(1f, 1f);
            div.rectTransform.pivot = new Vector2(0.5f, 1f);
            div.rectTransform.anchoredPosition = new Vector2(0f, -54f);
            div.rectTransform.sizeDelta = new Vector2(-28f, 1.2f);

            // Scroll area (RectTransform added BEFORE RectMask2D to avoid NRE; clears TroopSlots y=64..98 cleanly!)
            var bodyWrap = new GameObject("BodyWrap");
            bodyWrap.transform.SetParent(drawer, false);
            var bwRt = bodyWrap.AddComponent<RectTransform>();
            bodyWrap.AddComponent<RectMask2D>();
            UiSkin.SetOffsets(bwRt, 12f, 108f, 12f, 62f);
            _drawerBody = _skin.CreateScrollArea(bwRt, "Options", 8f, 6f);

            // Dynamic scrollable troop slot strip + quick Create / Delete buttons
            var slotBar = new GameObject("TroopSlotsBar");
            slotBar.transform.SetParent(drawer, false);
            var sbRt = slotBar.AddComponent<RectTransform>();
            sbRt.anchorMin = new Vector2(0f, 0f);
            sbRt.anchorMax = new Vector2(1f, 0f);
            sbRt.pivot = new Vector2(0.5f, 0f);
            sbRt.anchoredPosition = new Vector2(0f, 64f);
            sbRt.sizeDelta = new Vector2(-24f, 34f);

            var scrollWrap = new GameObject("SlotsScroll");
            scrollWrap.transform.SetParent(sbRt, false);
            var swRt = scrollWrap.AddComponent<RectTransform>();
            scrollWrap.AddComponent<RectMask2D>();
            UiSkin.SetOffsets(swRt, 0f, 0f, 120f, 0f);
            var sr = scrollWrap.AddComponent<ScrollRect>();
            sr.vertical = false;
            sr.horizontal = true;
            sr.movementType = ScrollRect.MovementType.Clamped;
            sr.scrollSensitivity = 28f;
            var scContentGo = new GameObject("Content");
            scContentGo.transform.SetParent(swRt, false);
            _slotStripContent = scContentGo.AddComponent<RectTransform>();
            _slotStripContent.anchorMin = new Vector2(0f, 0f);
            _slotStripContent.anchorMax = new Vector2(0f, 1f);
            _slotStripContent.pivot = new Vector2(0f, 0.5f);
            _slotStripContent.sizeDelta = new Vector2(0f, 0f);
            var csf = scContentGo.AddComponent<ContentSizeFitter>();
            csf.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            csf.verticalFit = ContentSizeFitter.FitMode.Unconstrained;
            var shlg = scContentGo.AddComponent<HorizontalLayoutGroup>();
            shlg.spacing = 6f;
            shlg.childControlWidth = false;
            shlg.childControlHeight = true;
            shlg.childForceExpandWidth = false;
            shlg.childForceExpandHeight = true;
            sr.viewport = swRt;
            sr.content = _slotStripContent;

            Button addQuickBtn = _skin.Btn(sbRt, "+ 新建", UiSkin.Jade, CreateNewTroop, 12, UiSkin.Parchment, UiSkin.BrassDim);
            UiSkin.AnchorRect((RectTransform)addQuickBtn.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-58f, 0f), new Vector2(54f, 30f));

            Button delQuickBtn = _skin.Btn(sbRt, "删除", UiSkin.SealRed, () => DeleteTroopAt(_activeSlot), 12, UiSkin.Parchment, UiSkin.BrassDim);
            UiSkin.AnchorRect((RectTransform)delQuickBtn.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-2f, 0f), new Vector2(50f, 30f));

            // Bottom Save button
            Button saveBtn = _skin.Btn(drawer, "保存全部兵种配置", UiSkin.SealRed, () =>
            {
                _lib.Save();
                RefreshSlotButtons();
                RefreshStatCard();
                ShowToast($"已保存全部 {_lib.slots.Length} 个兵种（当前：【{Current.name}】）");
            }, 17, UiSkin.Parchment, UiSkin.Brass);
            UiSkin.AnchorRect((RectTransform)saveBtn.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 14f), new Vector2(368f, 42f));

            BuildOverviewOverlay();
            RefreshSlotButtons();
            SelectTab(0);
        }

        private string ShortSlotName(int i)
        {
            if (i < 0 || i >= _lib.slots.Length) return $"兵种{i + 1}";
            string n = _lib.slots[i]?.name;
            if (string.IsNullOrEmpty(n)) return $"兵种{i + 1}";
            return n.Length > 5 ? n.Substring(0, 5) : n;
        }

        private void SwitchSlot(int idx)
        {
            _activeSlot = Mathf.Clamp(idx, 0, Mathf.Max(0, _lib.slots.Length - 1));
            Current.EnsureLookDefaults();
            ApplyCurrent(updateCameraPreset: true);
            RefreshSlotButtons();
            RefreshStatCard();
            RebuildTab();
            ShowToast($"已切换至 #{_activeSlot + 1}：【{Current.name}】");
        }

        private void RefreshSlotButtons()
        {
            if (_overviewBtnText != null) _overviewBtnText.text = $"兵种总览 ({_lib.slots.Length})";
            if (_slotStripContent == null) return;
            UiSkin.ClearChildren(_slotStripContent);
            for (int i = 0; i < _lib.slots.Length; i++)
            {
                int slotIdx = i;
                Button b = _skin.Btn(_slotStripContent, $"{i + 1}.{ShortSlotName(i)}", i == _activeSlot ? UiSkin.BrassDim : UiSkin.Slate, () => SwitchSlot(slotIdx), 12);
                var le = b.gameObject.AddComponent<LayoutElement>();
                le.preferredWidth = 84f;
                le.minWidth = 74f;
            }
            if (_overviewOverlay != null && _overviewOverlay.activeSelf) RefreshOverviewList();
        }

        private void CreateNewTroop()
        {
            int newIdx = _lib.AddTroop(null, Branch.Infantry, 1);
            if (newIdx < 0)
            {
                ShowToast($"已达兵种数量上限（{CustomTroopLibrary.MaxSlotCount} 个）");
                return;
            }
            _lib.Save();
            _activeSlot = newIdx;
            ApplyCurrent(updateCameraPreset: true);
            RefreshSlotButtons();
            RefreshStatCard();
            RebuildTab();
            if (_overviewOverlay != null && _overviewOverlay.activeSelf) RefreshOverviewList();
            ShowToast($"已创建新兵种 #{newIdx + 1}：【{Current.name}】");
        }

        private void DuplicateTroopAt(int idx)
        {
            int newIdx = _lib.DuplicateTroop(idx);
            if (newIdx < 0)
            {
                ShowToast($"无法复制（已达上限 {CustomTroopLibrary.MaxSlotCount} 个）");
                return;
            }
            _lib.Save();
            _activeSlot = newIdx;
            ApplyCurrent(updateCameraPreset: true);
            RefreshSlotButtons();
            RefreshStatCard();
            RebuildTab();
            if (_overviewOverlay != null && _overviewOverlay.activeSelf) RefreshOverviewList();
            ShowToast($"已复制生成 #{newIdx + 1}：【{Current.name}】");
        }

        private void DeleteTroopAt(int idx)
        {
            if (_lib.slots.Length <= CustomTroopLibrary.MinSlotCount)
            {
                ShowToast("至少需保留 1 个兵种，无法继续删除");
                return;
            }
            string removedName = (idx >= 0 && idx < _lib.slots.Length) ? _lib.slots[idx].name : "";
            if (!_lib.DeleteTroop(idx)) return;
            _activeSlot = Mathf.Clamp(_activeSlot >= idx && _activeSlot > 0 ? _activeSlot - 1 : _activeSlot, 0, _lib.slots.Length - 1);
            _lib.Save();
            ApplyCurrent(updateCameraPreset: true);
            RefreshSlotButtons();
            RefreshStatCard();
            RebuildTab();
            if (_overviewOverlay != null && _overviewOverlay.activeSelf) RefreshOverviewList();
            ShowToast($"已删除兵种【{removedName}】，当前剩余 {_lib.slots.Length} 个");
        }

        private void BuildOverviewOverlay()
        {
            _overviewOverlay = new GameObject("TroopOverviewOverlay");
            _overviewOverlay.transform.SetParent(_safe, false);
            var ovRt = _overviewOverlay.AddComponent<RectTransform>();
            ovRt.anchorMin = Vector2.zero;
            ovRt.anchorMax = Vector2.one;
            ovRt.offsetMin = Vector2.zero;
            ovRt.offsetMax = Vector2.zero;
            var dim = _overviewOverlay.AddComponent<Image>();
            dim.color = new Color(0.02f, 0.018f, 0.015f, 0.78f);
            dim.raycastTarget = true;

            RectTransform panel = _skin.Box(ovRt, "OverviewCard", new Color(0.068f, 0.056f, 0.047f, 0.96f), UiSkin.Brass, 1.5f, true);
            UiSkin.AnchorRect((RectTransform)panel.parent, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1064f, 540f));

            // Header bar
            _overviewHeader = _skin.DisplayLabel(panel, "兵种总览", 26, UiSkin.BrassBright, TextAnchor.MiddleLeft, true);
            UiSkin.AnchorRect(_overviewHeader.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(24f, -18f), new Vector2(360f, 40f));

            Button newBtn = _skin.Btn(panel, "+ 新建兵种", UiSkin.Jade, CreateNewTroop, 14, UiSkin.Parchment, UiSkin.BrassDim);
            UiSkin.AnchorRect((RectTransform)newBtn.transform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-228f, -18f), new Vector2(118f, 36f));

            Button resetAllBtn = _skin.Btn(panel, "恢复默认", UiSkin.Slate, () =>
            {
                _lib.ResetDefaults();
                _activeSlot = 0;
                _lib.Save();
                ApplyCurrent(updateCameraPreset: true);
                RefreshSlotButtons();
                RefreshStatCard();
                RebuildTab();
                RefreshOverviewList();
                ShowToast("已恢复 4 个默认兵种配置");
            }, 14, UiSkin.Muted, UiSkin.BrassDim);
            UiSkin.AnchorRect((RectTransform)resetAllBtn.transform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-124f, -18f), new Vector2(94f, 36f));

            Button closeBtn = _skin.Btn(panel, "关闭", UiSkin.SealRed, () => _overviewOverlay.SetActive(false), 14, UiSkin.Parchment, UiSkin.Brass);
            UiSkin.AnchorRect((RectTransform)closeBtn.transform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-22f, -18f), new Vector2(92f, 36f));

            Image rule = _skin.Divider(panel, "OvRule", new Color(UiSkin.Brass.r, UiSkin.Brass.g, UiSkin.Brass.b, 0.55f));
            rule.rectTransform.anchorMin = new Vector2(0f, 1f);
            rule.rectTransform.anchorMax = new Vector2(1f, 1f);
            rule.rectTransform.pivot = new Vector2(0.5f, 1f);
            rule.rectTransform.anchoredPosition = new Vector2(0f, -66f);
            rule.rectTransform.sizeDelta = new Vector2(-40f, 1.2f);

            // Scrollable 4-column miniature 3D card grid
            var wrap = new GameObject("OverviewListWrap");
            wrap.transform.SetParent(panel, false);
            var wRt = wrap.AddComponent<RectTransform>();
            wrap.AddComponent<RectMask2D>();
            UiSkin.SetOffsets(wRt, 20f, 42f, 20f, 78f);

            var scroll = wrap.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 32f;
            var hit = wrap.AddComponent<Image>();
            hit.color = new Color(0f, 0f, 0f, 0f);
            hit.raycastTarget = true;

            var gridGo = new GameObject("TroopGrid");
            gridGo.transform.SetParent(wRt, false);
            _overviewList = gridGo.AddComponent<RectTransform>();
            _overviewList.anchorMin = new Vector2(0f, 1f);
            _overviewList.anchorMax = new Vector2(1f, 1f);
            _overviewList.pivot = new Vector2(0.5f, 1f);
            _overviewList.anchoredPosition = Vector2.zero;
            _overviewList.sizeDelta = new Vector2(0f, 0f);

            var glg = gridGo.AddComponent<GridLayoutGroup>();
            glg.cellSize = new Vector2(236f, 364f);
            glg.spacing = new Vector2(16f, 16f);
            glg.padding = new RectOffset(16, 16, 20, 20);
            glg.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            glg.constraintCount = 4;
            glg.startAxis = GridLayoutGroup.Axis.Horizontal;
            glg.childAlignment = TextAnchor.UpperCenter;

            var csf = gridGo.AddComponent<ContentSizeFitter>();
            csf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            scroll.viewport = wRt;
            scroll.content = _overviewList;

            Text hint = _skin.Label(panel, "点击兵种缩略形象即可进入编辑 · 滚轮翻页查看全部（1 ~ 16 种）", 12, UiSkin.Muted, TextAnchor.MiddleCenter, false, false);
            UiSkin.AnchorRect(hint.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 12f), new Vector2(640f, 22f));

            _overviewOverlay.SetActive(false);
        }

        public void OpenOverview()
        {
            if (_overviewOverlay == null) return;
            RefreshOverviewList();
            _overviewOverlay.SetActive(true);
        }

        private static string BuildPortraitKey(CustomTroopDef d) =>
            $"{(int)d.branch}_{d.gender}_{d.headIndex}_{d.hairIndex}_{d.beardIndex}_{d.helmetIndex}_{d.extraHelmIndex}_{d.torsoIndex}_{d.shoulderIndex}_{d.armUpperIndex}_{d.armLowerIndex}_{d.handIndex}_{d.hipsIndex}_{d.legIndex}_{d.backIndex}_{d.extraBackIndex}_{d.weaponIndex}_{d.shieldIndex}_{d.mountId}_{d.horseArmorTier}_{d.colorIndex}_{d.paletteIndex}_{d.horseTintIndex}_{Mathf.RoundToInt(d.heightScale * 100f)}_{Mathf.RoundToInt(d.widthScale * 100f)}";

        private void CaptureMissingTroopPortraits()
        {
            if (previewUnit == null || _lib == null || _lib.slots == null) return;
            bool anyMissing = false;
            for (int i = 0; i < _lib.slots.Length; i++)
            {
                string k = BuildPortraitKey(_lib.slots[i]);
                if (!_troopThumbs.TryGetValue(k, out var existing) || existing == null) { anyMissing = true; break; }
            }
            if (!anyMissing) return;

            Transform stage = pedestalRoot != null ? pedestalRoot : previewUnit.transform.parent;
            Quaternion prevStageRot = stage != null ? stage.rotation : Quaternion.identity;
            Vector3 prevUnitPos = previewUnit.transform.localPosition;
            Quaternion prevUnitRot = previewUnit.transform.localRotation;
            bool prevHorseActive = _previewHorse != null && _previewHorse.gameObject.activeSelf;

            Vector3 origin = stage != null ? stage.position : previewUnit.transform.position;

            var camGo = new GameObject("__TroopPortraitCam");
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.115f, 0.095f, 0.078f, 1f);
            cam.fieldOfView = 34f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 18f;
            cam.cullingMask = forgeCamera != null ? forgeCamera.cullingMask : ~0;
            cam.allowHDR = false;

            const int rtW = 256;
            const int rtH = 288;
            var rt = RenderTexture.GetTemporary(rtW, rtH, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            RenderTexture prevActive = RenderTexture.active;

            try
            {
                for (int i = 0; i < _lib.slots.Length; i++)
                {
                    CustomTroopDef d = _lib.slots[i];
                    d.Clamp();
                    string key = BuildPortraitKey(d);
                    if (_troopThumbs.TryGetValue(key, out var existing) && existing != null) continue;

                    bool mounted = d.branch == Branch.Cavalry;
                    if (mounted)
                    {
                        var mtDef = EquipmentCatalog.FindMount(d.mountId, d.MaxEquipTier);
                        EnsureHorseVisual(mtDef);
                    }
                    if (_previewHorse != null)
                    {
                        _previewHorse.gameObject.SetActive(mounted && _previewHorse != null);
                        if (mounted) ApplyHorseTintFor(d);
                    }

                    previewUnit.transform.localPosition = Vector3.zero;
                    previewUnit.transform.localRotation = Quaternion.identity;
                    previewUnit.Apply(d.ToHeroRecipe());

                    if (stage != null)
                        stage.rotation = Quaternion.Euler(0f, mounted ? 136f : 158f, 0f);

                    if (mounted)
                    {
                        var hAnim = _previewHorse.GetComponentInChildren<Animator>(true);
                        if (hAnim != null && hAnim.runtimeAnimatorController != null)
                        {
                            _previewHorse.UpdatePose(0f, 0f, 0f, false);
                            hAnim.Update(0.05f);
                        }
                        previewUnit.PlayPreview("ride_idle");
                        var uAnim = previewUnit.GetComponent<Animator>();
                        if (uAnim != null && uAnim.runtimeAnimatorController != null) uAnim.Update(0.05f);
                        Transform hips = WarHorseVisual.FindRiderHips(uAnim);
                        if (hips != null) _previewHorse.AlignRider(previewUnit.transform, hips);
                        Vector3 look = origin + new Vector3(0.22f, 1.38f, 0f);
                        cam.transform.position = origin + new Vector3(0.22f, 1.56f, -6.55f);
                        cam.transform.LookAt(look);
                    }
                    else
                    {
                        previewUnit.EnsureIdlePose();
                        float hScale = Mathf.Clamp(d.heightScale, 0.85f, 1.22f);
                        Vector3 look = origin + new Vector3(0f, 1.02f * hScale, 0f);
                        cam.transform.position = origin + new Vector3(0f, 1.14f * hScale, -3.88f * Mathf.Max(0.95f, hScale));
                        cam.transform.LookAt(look);
                    }

                    cam.targetTexture = rt;
                    cam.Render();
                    RenderTexture.active = rt;
                    var tex = new Texture2D(rtW, rtH, TextureFormat.RGBA32, false)
                    {
                        name = "TroopPortrait_" + i,
                        filterMode = FilterMode.Bilinear,
                        wrapMode = TextureWrapMode.Clamp
                    };
                    tex.ReadPixels(new Rect(0, 0, rtW, rtH), 0, 0);
                    tex.Apply(false, true);
                    _troopThumbs[key] = tex;
                }
            }
            finally
            {
                cam.targetTexture = null;
                RenderTexture.active = prevActive;
                RenderTexture.ReleaseTemporary(rt);
                if (Application.isPlaying) Destroy(camGo);
                else DestroyImmediate(camGo);

                if (stage != null) stage.rotation = prevStageRot;
                if (_previewHorse != null) _previewHorse.gameObject.SetActive(prevHorseActive);
                previewUnit.transform.localPosition = prevUnitPos;
                previewUnit.transform.localRotation = prevUnitRot;
                _unitHips = null;
                ApplyCurrent(updateCameraPreset: false);
            }
        }

        private void RefreshOverviewList()
        {
            if (_overviewList == null) return;
            if (_overviewHeader != null)
                _overviewHeader.text = $"兵种总览 · 共 {_lib.slots.Length} / {CustomTroopLibrary.MaxSlotCount} 种";

            CaptureMissingTroopPortraits();
            UiSkin.ClearChildren(_overviewList);

            for (int i = 0; i < _lib.slots.Length; i++)
            {
                int idx = i;
                CustomTroopDef d = _lib.slots[i];
                var s = d.SyncFromEquipment(updateLook: false);
                bool isActive = i == _activeSlot;
                bool canDelete = _lib.slots.Length > CustomTroopLibrary.MinSlotCount;

                // Card outer frame (highlighted bright brass when active)
                RectTransform card = _skin.Box(_overviewList, $"TroopCard_{i}",
                    isActive ? new Color(0.18f, 0.14f, 0.092f, 0.98f) : new Color(0.105f, 0.088f, 0.072f, 0.96f),
                    isActive ? UiSkin.BrassBright : UiSkin.BrassDim,
                    isActive ? 2.0f : 1.1f, true);

                // Clickable 3D miniature portrait window
                RectTransform portFrame = _skin.Box(card, "PortraitFrame", new Color(0.115f, 0.095f, 0.078f, 1f),
                    isActive ? UiSkin.Brass : new Color(UiSkin.BrassDim.r, UiSkin.BrassDim.g, UiSkin.BrassDim.b, 0.65f), 1f, false);
                UiSkin.AnchorRect((RectTransform)portFrame.parent, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -8f), new Vector2(220f, 248f));

                string key = BuildPortraitKey(d);
                if (_troopThumbs.TryGetValue(key, out var thumb) && thumb != null)
                {
                    var rawGo = new GameObject("PortraitImg");
                    rawGo.transform.SetParent(portFrame, false);
                    var raw = rawGo.AddComponent<RawImage>();
                    raw.texture = thumb;
                    raw.raycastTarget = false;
                    UiSkin.Stretch(raw.rectTransform, 1f, 1f);
                }
                else
                {
                    Text ph = _skin.Label(portFrame, "3D", 28, UiSkin.Muted, TextAnchor.MiddleCenter, false, false);
                    UiSkin.Stretch(ph.rectTransform, 0f, 0f);
                }

                // Make portrait directly open editor for this troop
                var portBtn = portFrame.parent.gameObject.AddComponent<Button>();
                portBtn.targetGraphic = portFrame.GetComponent<Image>();
                portBtn.onClick.AddListener(() =>
                {
                    _overviewOverlay.SetActive(false);
                    SwitchSlot(idx);
                    SelectTab(0);
                });

                // Top-left index / active badge
                var idxBg = _skin.Box(portFrame, "IdxBadge", isActive ? new Color(0.16f, 0.36f, 0.22f, 0.92f) : new Color(0.06f, 0.05f, 0.04f, 0.80f),
                    isActive ? new Color(0.54f, 0.83f, 0.59f, 0.9f) : new Color(UiSkin.BrassDim.r, UiSkin.BrassDim.g, UiSkin.BrassDim.b, 0.55f), 1f, false);
                UiSkin.AnchorRect((RectTransform)idxBg.parent, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(6f, -6f), new Vector2(isActive ? 74f : 38f, 22f));
                Text idxTxt = _skin.Label(idxBg, isActive ? $"#{i + 1} 编辑中" : $"#{i + 1}", 11, isActive ? new Color(0.75f, 0.96f, 0.78f) : UiSkin.Parchment, TextAnchor.MiddleCenter, true, false);
                UiSkin.Stretch(idxTxt.rectTransform, 2f, 0f);

                // Top-right branch + tier badge
                string branchShort = d.branch switch { Branch.Cavalry => "骑", Branch.Archer => "弓", _ => "步" };
                string tierShort = $"T{(int)s.PersonTier}";
                ColorUtility.TryParseHtmlString(EquipmentCatalog.TierHex((ItemTier)(int)s.PersonTier), out Color tierCol);
                var tierBg = _skin.Box(portFrame, "TierBadge", new Color(0.06f, 0.05f, 0.04f, 0.84f), tierCol, 1f, false);
                UiSkin.AnchorRect((RectTransform)tierBg.parent, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-6f, -6f), new Vector2(56f, 22f));
                Text tierTxt = _skin.Label(tierBg, $"{branchShort} · {tierShort}", 11, tierCol, TextAnchor.MiddleCenter, true, false);
                UiSkin.Stretch(tierTxt.rectTransform, 2f, 0f);

                // Compact name + 3-stat readout (no walls of text!)
                Text nameTxt = _skin.DisplayLabel(card, d.name, 16, isActive ? UiSkin.BrassBright : UiSkin.Parchment, TextAnchor.MiddleCenter, false);
                UiSkin.AnchorRect(nameTxt.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -264f), new Vector2(216f, 24f));

                Text statTxt = _skin.Label(card, $"血 {s.FinalHp:F0}  ·  攻 {s.FinalDamage:F0}  ·  防 {s.FinalDefense:F0}", 12, new Color(0.84f, 0.78f, 0.66f), TextAnchor.MiddleCenter, false, false);
                UiSkin.AnchorRect(statTxt.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -289f), new Vector2(216f, 19f));

                // Compact bottom action buttons
                var actGo = new GameObject("Actions");
                actGo.transform.SetParent(card, false);
                var actRt = actGo.AddComponent<RectTransform>();
                UiSkin.AnchorRect(actRt, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 10f), new Vector2(218f, 34f));
                var ahlg = actGo.AddComponent<HorizontalLayoutGroup>();
                ahlg.spacing = 6f;
                ahlg.childControlWidth = true;
                ahlg.childControlHeight = true;
                ahlg.childForceExpandWidth = true;

                _skin.Btn(actRt, "编辑", isActive ? UiSkin.BrassDim : UiSkin.GoldBtn, () =>
                {
                    _overviewOverlay.SetActive(false);
                    SwitchSlot(idx);
                    SelectTab(0);
                }, 13, UiSkin.BrassBright, UiSkin.BrassDim);

                _skin.Btn(actRt, "复制", UiSkin.LacquerCard, () => DuplicateTroopAt(idx), 13, UiSkin.Parchment, UiSkin.BrassDim);

                Button delBtn = _skin.Btn(actRt, "删除", canDelete ? UiSkin.SealRed : UiSkin.Slate, () => DeleteTroopAt(idx), 13, canDelete ? UiSkin.Parchment : UiSkin.Muted, UiSkin.BrassDim);
                delBtn.interactable = canDelete;
            }
        }

        private void RefreshStatCard()
        {
            if (_statCard == null) return;
            CustomTroopDef d = Current;
            var s = d.SyncFromEquipment();
            var kit = TroopLoadout.Custom(d, s);
            string roleStr = kit.Specialty;
            string tierStr = EquipmentCatalog.PersonTierShort(s.PersonTier);
            string capStr = d.freeMode ? "<color=#F5C256>自由模式·全解</color>" : $"上限{EquipmentCatalog.TierLabel(EquipmentCatalog.MaxEquipTierFor(s.PersonTier))}";
            string penColor = s.SpeedPenaltyPct >= 15f ? "#F07058" : (s.SpeedPenaltyPct > 0f ? "#E8C66A" : "#8AD496");
            _statCard.text =
                $"<color=#F5D694>{d.name}</color>  ·  {roleStr}  ·  {tierStr}（{capStr}）\n" +
                $"生命 {s.FinalHp:F0} <color=#9E9588>(底{s.PersonHp:F0}+装备{s.EquipHp:F0})</color>  |  攻击 {s.FinalDamage:F0} <color=#9E9588>(底{s.PersonDamage:F0}+武{s.EquipDamage:F0})</color>\n" +
                $"防御 {s.FinalDefense:F0} <color=#9E9588>(底{s.PersonDefense:F0}+装备{s.EquipDefense:F0})</color>  |  移速 {s.FinalSpeedMult:F2}x  |  重 {s.TotalWeight:F1}/{s.CarryCapacity:F0} <color={penColor}>(-{s.SpeedPenaltyPct:F0}%)</color>\n" +
                $"{(kit.Ranged ? "射程" : "触及")} {kit.Reach:0.##}m  |  间隔 {kit.Cooldown:F2}s  |  造价 {s.Cost}  |  军饷 {s.Wage}/日";
        }

        private void SetFocus(float y, float dist)
        {
            _targetFocusY = y;
            _targetDist = dist;
        }

        private void SelectTab(int idx)
        {
            _activeTab = idx;
            for (int i = 0; i < _tabBtns.Length; i++)
            {
                bool active = i == idx;
                if (_tabUnderlines[i] != null) _tabUnderlines[i].color = active ? UiSkin.BrassBright : Color.clear;
                if (_tabCaptions[i] != null)
                {
                    _tabCaptions[i].color = active ? UiSkin.BrassBright : UiSkin.Muted;
                    _tabCaptions[i].fontStyle = active ? FontStyle.Bold : FontStyle.Normal;
                }
            }
            RebuildTab();
        }

        private void RebuildTab()
        {
            if (_drawerBody == null || previewUnit == null) return;
            UiSkin.ClearChildren(_drawerBody);
            previewUnit.EnsureIndexed();
            CustomTroopDef d = Current;
            d.EnsureModularGearMigrated();
            ItemTier maxT = d.MaxEquipTier;
            int g = Mathf.Clamp(d.gender, 0, 1);

            switch (_activeTab)
            {
                case 0: // 武装: 兵种名 + 阶位 + 自由模式开关 + 全部武器/盾牌/坐骑 + 官方配方
                    AddNameInput("兵种名称", d.name, val =>
                    {
                        d.name = string.IsNullOrWhiteSpace(val) ? "自定义兵" : val.Trim();
                        RefreshSlotButtons();
                        RefreshStatCard();
                    });
                    AddPresetNameRow(d);

                    AddChoice("人物阶位", 3, () => Mathf.Clamp(d.personTier - 1, 0, 2), v =>
                    {
                        d.personTier = v + 1;
                        bool downgraded = d.ClampEquipToTier();
                        d.SyncFromEquipment(updateLook: false);
                        ApplyCurrent(updateCameraPreset: false);
                        RefreshStatCard();
                        RebuildTab();
                        if (downgraded) ShowToast($"已切为{EquipmentCatalog.PersonTierShort(d.SafePersonTier)}，超阶装备已自动降级");
                    }, v => EquipmentCatalog.PersonTierLabel((PersonTier)(v + 1)));

                    // Free Mode toggle row
                    var fmRow = UiSkin.AddFixedRow(_drawerBody, "FreeModeRow", 36f, 6f);
                    Text fmLbl = _skin.Label(fmRow, "配装规则", 15, UiSkin.Brass, TextAnchor.MiddleLeft, true, false);
                    UiSkin.SetFlex(fmLbl, 0f, 82f, 82f);
                    Button fmBtn = _skin.Btn(fmRow,
                        d.freeMode ? "★ 自由模式：全阶位已解锁（点击切回标准）" : "标准模式：按兵种阶位限制（点击开自由）",
                        d.freeMode ? new Color(0.28f, 0.22f, 0.08f, 0.96f) : UiSkin.Slate,
                        () =>
                        {
                            d.freeMode = !d.freeMode;
                            bool downgraded = !d.freeMode && d.ClampEquipToTier();
                            d.SyncFromEquipment(updateLook: false);
                            ApplyCurrent(updateCameraPreset: false);
                            RefreshStatCard();
                            RebuildTab();
                            ShowToast(d.freeMode ? "已开启自由模式：全部武器/盾牌/护甲/坐骑（含特阶）解锁" : (downgraded ? "已关闭自由模式，超阶装备已自动降级" : "已切回标准阶位限制"));
                        }, 12, d.freeMode ? UiSkin.BrassBright : UiSkin.Parchment, d.freeMode ? UiSkin.BrassBright : UiSkin.BrassDim);
                    UiSkin.SetFlex(fmBtn, 1f, 0f, 0f);

                    // All weapons matching current tier cap (or all 33 in Free Mode!)
                    var availWeapons = new List<ModularWeaponStat>();
                    int maxW = Mathf.Min(ModularGearCatalog.Weapons.Length, previewUnit.CountWeapons);
                    for (int wi = 0; wi < maxW; wi++)
                    {
                        var mw = ModularGearCatalog.Weapons[wi];
                        if (d.freeMode || mw.Tier <= maxT) availWeapons.Add(mw);
                    }
                    int WIdx()
                    {
                        int i = availWeapons.FindIndex(x => x.VisualIndex == d.weaponIndex);
                        return i >= 0 ? i : 0;
                    }
                    string wCapLabel = d.freeMode ? $"{availWeapons.Count}/{maxW}" : $"{availWeapons.Count}/{maxW}·限{EquipmentCatalog.TierLabel(maxT)}";
                    AddSectionTitle($"主手武器（{wCapLabel}）");
                    AddVisualEquipGrid(availWeapons.Count, WIdx(),
                        i => availWeapons[i].VisualIndex > 0 ? $"wep_{availWeapons[i].VisualIndex}" : null,
                        i =>
                        {
                            var w = availWeapons[i];
                            return $"{w.Name} +{EquipmentCatalog.WeaponContribution(w.Archetype, w.Damage, w.TwoHanded):F0}";
                        },
                        i => availWeapons[i].Tier,
                        v =>
                        {
                            d.weaponIndex = availWeapons[v].VisualIndex;
                            if (!ModularHeroAppearance.CanPairShield(d.weaponIndex)) d.shieldIndex = 0;
                            d.SyncFromEquipment(updateLook: false);
                            ApplyCurrent(updateCameraPreset: false);
                            RefreshStatCard();
                            RebuildTab();
                        });

                    if (ModularHeroAppearance.CanPairShield(d.weaponIndex))
                    {
                        var availShields = new List<ModularShieldStat>();
                        int maxS = Mathf.Min(ModularGearCatalog.Shields.Length, previewUnit.CountShields);
                        for (int si = 0; si < maxS; si++)
                        {
                            var ms = ModularGearCatalog.Shields[si];
                            if (d.freeMode || ms.Tier <= maxT) availShields.Add(ms);
                        }
                        int SIdx()
                        {
                            int i = availShields.FindIndex(x => x.VisualIndex == d.shieldIndex);
                            return i >= 0 ? i : 0;
                        }
                        AddSectionTitle($"副手盾牌（{availShields.Count}/{maxS}）");
                        AddVisualEquipGrid(availShields.Count, SIdx(),
                            i => availShields[i].VisualIndex > 0 ? $"shd_{availShields[i].VisualIndex}" : null,
                            i => availShields[i].VisualIndex > 0 ? $"{availShields[i].Name} +{availShields[i].Defense * EquipmentCatalog.ArmorDefenseShare:F0}" : "无盾",
                            i => availShields[i].Tier,
                            v =>
                            {
                                d.shieldIndex = availShields[v].VisualIndex;
                                d.SyncFromEquipment(updateLook: false);
                                ApplyCurrent(updateCameraPreset: false);
                                RefreshStatCard();
                                RebuildTab();
                            });
                    }
                    else
                    {
                        var infoRow = UiSkin.AddFixedRow(_drawerBody, "TwoHandHint", 28f, 0f);
                        Text hint = _skin.Label(infoRow, "副手盾牌：当前双手武器不可持盾（规则锁定）", 12, UiSkin.Muted, TextAnchor.MiddleLeft, false, false);
                        UiSkin.SetFlex(hint, 1f, 0f, 0f);
                    }

                    var availMounts = System.Array.FindAll(EquipmentCatalog.Mounts, x => d.freeMode || x.Tier <= maxT);
                    int MIdx() { int i = System.Array.FindIndex(availMounts, x => x.Id == d.mountId); return i >= 0 ? i : 0; }
                    AddSectionTitle($"坐骑战马（{availMounts.Length}/{EquipmentCatalog.Mounts.Length}）");
                    AddVisualEquipGrid(availMounts.Length, MIdx(),
                        i => availMounts[i].IsMounted ? availMounts[i].Id : null,
                        i =>
                        {
                            var m = availMounts[i];
                            if (!m.IsMounted) return "步战";
                            string tag = m.HasWings ? "·翼" : m.HasHorn ? "·角" : "";
                            return $"{m.Name}{tag} +{m.HpBonus * EquipmentCatalog.HorseHealthShare:F0}";
                        },
                        i => availMounts[i].Tier,
                        v =>
                        {
                            bool wasMounted = d.branch == Branch.Cavalry;
                            var chosen = availMounts[v];
                            d.mountId = chosen.Id;
                            if (!chosen.IsMounted) d.horseArmorTier = 0;
                            else if (!wasMounted && d.horseArmorTier == 0)
                                d.horseArmorTier = EquipmentCatalog.FindHorseArmor(chosen.DefaultHorseArmor, maxT).TierIndex;
                            d.SyncFromEquipment(updateLook: false);
                            bool nowMounted = d.branch == Branch.Cavalry;
                            ApplyCurrent(updateCameraPreset: wasMounted != nowMounted);
                            RefreshStatCard();
                            RebuildTab();
                        });

                    if (d.branch == Branch.Cavalry)
                    {
                        var availBarding = System.Array.FindAll(EquipmentCatalog.HorseArmors, x => d.freeMode || x.Tier <= maxT);
                        int BIdx() { int i = System.Array.FindIndex(availBarding, x => x.TierIndex == d.horseArmorTier); return i >= 0 ? i : 0; }
                        AddSectionTitle($"战马马甲（{availBarding.Length}/{EquipmentCatalog.HorseArmors.Length}）");
                        AddVisualEquipGrid(availBarding.Length, BIdx(),
                            i => i > 0 ? $"barding_{availBarding[i].TierIndex}" : null,
                            i =>
                            {
                                var ha = availBarding[i];
                                return ha.TierIndex == 0 ? "无马甲" : $"{ha.Name} +{ha.Defense * EquipmentCatalog.HorseDefenseShare:F0}防";
                            },
                            i => availBarding[i].Tier,
                            v =>
                            {
                                d.horseArmorTier = availBarding[v].TierIndex;
                                d.SyncFromEquipment(updateLook: false);
                                ApplyCurrent(updateCameraPreset: false);
                                RefreshStatCard();
                                RebuildTab();
                            });
                    }

                    AddSectionTitle("从官方兵种配方一键套用（会覆盖当前外观）");
                    AddChoice("套用模板", CampaignCatalog.Units.Length, () => (int)d.templateKind, v =>
                    {
                        var tk = (TroopKind)v;
                        d.templateKind = tk;
                        var rec = EquipmentCatalog.GetOfficialRecipe(tk);
                        d.personTier = Mathf.Clamp((int)rec.Tier, 1, 3);
                        d.weaponId = rec.WeaponId;
                        d.shieldId = rec.ShieldId;
                        d.armorId = rec.ArmorId;
                        d.mountId = rec.MountId;
                        var mtDef = EquipmentCatalog.FindMount(rec.MountId, d.MaxEquipTier);
                        d.horseArmorTier = mtDef.IsMounted ? EquipmentCatalog.FindHorseArmor(mtDef.DefaultHorseArmor, d.MaxEquipTier).TierIndex : 0;
                        d.SyncFromEquipment(updateLook: true);
                        ApplyCurrent(updateCameraPreset: true);
                        RefreshStatCard();
                        RebuildTab();
                        ShowToast($"已套用官方配方：{CampaignCatalog.Units[v].Name}");
                    }, v => CampaignCatalog.Units[v].Name);
                    break;

                case 1: // 头身: 头盔、头饰/冠、胸甲、双肩甲、披风背饰、箭袋挂饰（全部带真实防/血/重数值！）
                    AddModularArmorSection(GearSlot.Helmet, previewUnit.CountHelmets, d.helmetIndex, d.freeMode, maxT,
                        i => i == 0 ? null : $"part_helm_{i}", "盔", i => i == 0 ? "无盔" : $"头盔{i}",
                        v => { d.helmetIndex = v; d.extraHelmIndex = 0; OnModularPartChanged(); });
                    AddModularArmorSection(GearSlot.ExtraHelm, previewUnit.CountExtraHelms, d.extraHelmIndex, d.freeMode, maxT,
                        i => i == 0 ? null : $"helm_ext_{i}", "冠", i => i == 0 ? "无" : (previewUnit.extraHelmNames != null && i - 1 < previewUnit.extraHelmNames.Length ? previewUnit.extraHelmNames[i - 1] : $"头饰{i}"),
                        v => { d.extraHelmIndex = v; OnModularPartChanged(); });
                    AddModularArmorSection(GearSlot.Torso, previewUnit.CountTorso(g), d.torsoIndex, d.freeMode, maxT,
                        i => $"part_torso_{i}", "甲", i => $"胸甲{i + 1}",
                        v => { d.torsoIndex = v; OnModularPartChanged(); });
                    AddModularArmorSection(GearSlot.Shoulder, previewUnit.CountShoulders, d.shoulderIndex, d.freeMode, maxT,
                        i => i == 0 ? null : $"part_shld_{i}", "肩", i => i == 0 ? "无" : $"肩甲{i}",
                        v => { d.shoulderIndex = v; OnModularPartChanged(); });
                    AddModularArmorSection(GearSlot.Back, previewUnit.CountBack, d.backIndex, d.freeMode, maxT,
                        i => i == 0 ? null : $"part_back_{i}", "披", i => i == 0 ? "无" : $"背饰{i}",
                        v => { d.backIndex = v; _targetYaw = 0f; OnModularPartChanged(); });
                    AddModularArmorSection(GearSlot.ExtraBack, previewUnit.CountExtraBacks, d.extraBackIndex, d.freeMode, maxT,
                        i => i == 0 ? null : $"back_ext_{i}", "袋", i => i == 0 ? "无" : (previewUnit.extraBackNames != null && i - 1 < previewUnit.extraBackNames.Length ? previewUnit.extraBackNames[i - 1] : $"箭袋{i}"),
                        v => { d.extraBackIndex = v; _targetYaw = 0f; OnModularPartChanged(); });
                    break;

                case 2: // 臂腿: 上臂甲、前臂护腕、手套护手、腰胯甲、护腿战靴（全部独立算防/血/重！）
                    AddModularArmorSection(GearSlot.ArmUpper, previewUnit.CountArmUpper(g), d.armUpperIndex, d.freeMode, maxT,
                        i => $"part_armU_{i}", "臂", i => $"上臂{i + 1}",
                        v => { d.armUpperIndex = v; OnModularPartChanged(); });
                    AddModularArmorSection(GearSlot.ArmLower, previewUnit.CountArmLower(g), d.armLowerIndex, d.freeMode, maxT,
                        i => $"part_armL_{i}", "腕", i => $"护腕{i + 1}",
                        v => { d.armLowerIndex = v; OnModularPartChanged(); });
                    AddModularArmorSection(GearSlot.Hand, previewUnit.CountHands(g), d.handIndex, d.freeMode, maxT,
                        i => $"part_hand_{i}", "手", i => $"手套{i + 1}",
                        v => { d.handIndex = v; OnModularPartChanged(); });
                    AddModularArmorSection(GearSlot.Hips, previewUnit.CountHips(g), d.hipsIndex, d.freeMode, maxT,
                        i => $"part_hips_{i}", "腰", i => $"腰甲{i + 1}",
                        v => { d.hipsIndex = v; OnModularPartChanged(); });
                    AddModularArmorSection(GearSlot.Leg, previewUnit.CountLegs(g), d.legIndex, d.freeMode, maxT,
                        i => $"part_leg_{i}", "腿", i => $"护腿{i + 1}",
                        v => { d.legIndex = v; OnModularPartChanged(); });
                    break;

                case 3: // 面染: 纯外观（性别/脸型/发型/胡须/染色/体型），不影响数值
                    AddSectionTitle("人物容貌（纯外观，无数值影响）");
                    AddChoice("性别", 2, () => g, v =>
                    {
                        d.gender = v;
                        d.headIndex = 0;
                        d.torsoIndex = Mathf.Clamp(d.torsoIndex, 0, Mathf.Max(0, previewUnit.CountTorso(v) - 1));
                        d.armUpperIndex = Mathf.Clamp(d.armUpperIndex, 0, Mathf.Max(0, previewUnit.CountArmUpper(v) - 1));
                        d.armLowerIndex = Mathf.Clamp(d.armLowerIndex, 0, Mathf.Max(0, previewUnit.CountArmLower(v) - 1));
                        d.handIndex = Mathf.Clamp(d.handIndex, 0, Mathf.Max(0, previewUnit.CountHands(v) - 1));
                        d.hipsIndex = Mathf.Clamp(d.hipsIndex, 0, Mathf.Max(0, previewUnit.CountHips(v) - 1));
                        d.legIndex = Mathf.Clamp(d.legIndex, 0, Mathf.Max(0, previewUnit.CountLegs(v) - 1));
                        ApplyCurrent(false);
                        RefreshStatCard();
                        RebuildTab();
                    }, v => v == 0 ? "男" : "女");
                    AddChoice("脸型", Mathf.Max(1, previewUnit.CountHeads(g)), () => d.headIndex, v => { d.headIndex = v; ApplyCurrent(false); }, v => $"面容 {v + 1}");
                    AddChoice("发型", Mathf.Max(1, previewUnit.CountHair), () => d.hairIndex, v => { d.hairIndex = v; ApplyCurrent(false); }, v => v == 0 ? "光头" : $"发型 {v}");
                    if (g == 0)
                        AddChoice("胡须", Mathf.Max(1, previewUnit.CountBeards), () => d.beardIndex, v => { d.beardIndex = v; ApplyCurrent(false); }, v => v == 0 ? "无须" : $"胡须 {v}");

                    AddSectionTitle("阵营染色与体型");
                    AddChoice("兵种染色", CustomTroopDef.ColorNames.Length, () => d.colorIndex, v =>
                    {
                        d.colorIndex = v;
                        if (d.branch == Branch.Cavalry) d.horseTintIndex = v;
                        _previewStudio?.Dispose();
                        ApplyCurrent(false);
                    }, v => CustomTroopDef.ColorNames[v]);
                    AddChoice("纹样套色", previewUnit.CountPalettes, () => d.paletteIndex, v =>
                    {
                        d.paletteIndex = v;
                        _previewStudio?.Dispose();
                        ApplyCurrent(false);
                    }, v => $"配色板 {v + 1}");
                    if (d.branch == Branch.Cavalry)
                    {
                        AddChoice("战马鞍甲", CustomTroopDef.ColorNames.Length, () => d.horseTintIndex, v =>
                        {
                            d.horseTintIndex = v;
                            ApplyHorseTint();
                        }, v => CustomTroopDef.ColorNames[v]);
                    }
                    AddSlider("身高比例", d.heightScale, 0.88f, 1.18f, v => { d.heightScale = v; ApplyCurrent(false); }, v => $"{v:F2}x");
                    AddSlider("肩宽体格", d.widthScale, 0.88f, 1.22f, v => { d.widthScale = v; ApplyCurrent(false); }, v => $"{v:F2}x");
                    AddSectionTitle("说明");
                    var noteRow = UiSkin.AddFixedRow(_drawerBody, "Note", 74f, 0f);
                    Text note = _skin.Label(noteRow, "所有穿戴部位（武器/盾牌/坐骑/11项护甲配饰）均由统一规则自动派生防御、生命、重量、造价与军饷；容貌与染色为纯外观。保存后在演武场与总览中实时生效。", 12, UiSkin.Muted, TextAnchor.UpperLeft, false, false);
                    UiSkin.SetFlex(note, 1f, 0f, 0f);
                    break;
            }
        }

        private void OnModularPartChanged()
        {
            Current.hasModularGear = true;
            Current.SyncFromEquipment(updateLook: false);
            ApplyCurrent(false);
            RefreshStatCard();
            RebuildTab();
        }

        private void AddModularArmorSection(GearSlot slot, int totalCount, int activeIdx, bool freeMode, ItemTier maxT,
            Func<int, string> iconKeyFn, string fallbackGlyph, Func<int, string> nameFn, Action<int> onPick)
        {
            if (totalCount <= 0) return;
            var allowed = new List<ModularArmorStat>();
            for (int i = 0; i < totalCount; i++)
            {
                var st = ModularGearCatalog.GetArmorStat(slot, i, totalCount);
                if (freeMode || st.IsEmpty || st.Tier <= maxT) allowed.Add(st);
            }
            string cap = freeMode ? $"{allowed.Count}/{totalCount}" : $"{allowed.Count}/{totalCount}·限{EquipmentCatalog.TierLabel(maxT)}";
            AddSectionTitle($"{ModularGearCatalog.SlotLabel(slot)}（{cap}）");

            const int perRow = 4;
            for (int r = 0; r < allowed.Count; r += perRow)
            {
                var row = UiSkin.AddFixedRow(_drawerBody, $"mgrid_{slot}_{r}", 84f, 6f);
                for (int c = 0; c < perRow; c++)
                {
                    int k = r + c;
                    if (k >= allowed.Count)
                    {
                        var sp = new GameObject("Spacer");
                        sp.transform.SetParent(row, false);
                        sp.AddComponent<RectTransform>();
                        UiSkin.SetFlex(sp.GetComponent<RectTransform>(), 1f, 0f, 0f);
                        continue;
                    }
                    var st = allowed[k];
                    string key = iconKeyFn != null ? iconKeyFn(st.Index) : null;
                    Sprite ic = string.IsNullOrEmpty(key) ? null : Resources.Load<Sprite>("ItemIcons/" + key);
                    ColorUtility.TryParseHtmlString(EquipmentCatalog.TierHex(st.Tier), out Color tc);
                    string badge = st.IsEmpty ? "" : (st.Tier == ItemTier.Special ? "特" : $"T{(int)st.Tier}");
                    string label = st.IsEmpty ? nameFn(st.Index) : $"{nameFn(st.Index)} +{st.Defense * EquipmentCatalog.ArmorDefenseShare:F0}防";
                    string glyph = ic == null ? (st.IsEmpty ? "∅" : fallbackGlyph) : "";
                    int pick = st.Index;
                    var btn = _skin.ItemTile(row, $"mg_{slot}_{st.Index}", ic, glyph, tc, st.Index == activeIdx, false, badge, label, () => onPick?.Invoke(pick));
                    UiSkin.SetFlex(btn.transform, 1f, 0f, 0f);
                }
            }
        }

        private void ApplyCurrent(bool updateCameraPreset)
        {
            CustomTroopDef d = Current;
            d.Clamp();
            bool mounted = d.branch == Branch.Cavalry;
            if (mounted)
            {
                var mtDef = EquipmentCatalog.FindMount(d.mountId, d.MaxEquipTier);
                EnsureHorseVisual(mtDef);
            }

            if (_previewHorse != null)
            {
                _previewHorse.gameObject.SetActive(mounted);
                if (mounted) ApplyHorseTint();
            }

            if (previewUnit != null)
            {
                previewUnit.Apply(d.ToHeroRecipe());
                if (mounted)
                {
                    previewUnit.PlayPreview("ride_idle");
                    _unitHips = null;
                }
                else
                {
                    previewUnit.transform.localPosition = Vector3.zero;
                    previewUnit.transform.localRotation = Quaternion.identity;
                    previewUnit.EnsureIdlePose();
                }
            }

            if (updateCameraPreset)
            {
                if (mounted) { SetFocus(1.46f, 6.10f); _targetYaw = 142f; }
                else { SetFocus(1.04f, 4.35f); _targetYaw = 158f; }
            }
        }

        private void ApplyHorseTint() => ApplyHorseTintFor(Current);

        private void ApplyHorseTintFor(CustomTroopDef d)
        {
            if (_previewHorse == null || d == null) return;
            var mtDef = EquipmentCatalog.FindMount(d.mountId, d.MaxEquipTier);
            Color? faction = d.horseTintIndex > 0 ? CustomTroopDef.ColorValues[d.horseTintIndex] : (Color?)null;
            _previewHorse.ApplyMountAppearance(mtDef, d.horseArmorTier, faction);
        }

        private void PlayTrialMotion()
        {
            if (previewUnit == null) return;
            var kit = TroopLoadout.Custom(Current, Current.SyncFromEquipment());
            if (kit.Mounted)
            {
                _horseSpeedPreview = 10.5f;
                _horsePreviewTimer = 2.4f;
            }
            previewUnit.PlayPreview(kit.Mounted ? "mounted_attack" : "weapon_attack", kit.Windup);
            ShowToast($"试招 · {kit.Specialty} · 间隔 {kit.Cooldown:F2} 秒");
        }

        private void RandomizeTroop()
        {
            if (previewUnit == null) return;
            previewUnit.EnsureIndexed();
            CustomTroopDef d = Current;
            d.hasModularGear = true;
            int g = Mathf.Clamp(d.gender, 0, 1);
            d.helmetIndex = UnityEngine.Random.Range(0, Mathf.Max(1, previewUnit.CountHelmets));
            d.extraHelmIndex = 0;
            d.torsoIndex = UnityEngine.Random.Range(0, Mathf.Max(1, previewUnit.CountTorso(g)));
            d.shoulderIndex = UnityEngine.Random.Range(0, Mathf.Max(1, previewUnit.CountShoulders));
            d.armUpperIndex = UnityEngine.Random.Range(0, Mathf.Max(1, previewUnit.CountArmUpper(g)));
            d.armLowerIndex = UnityEngine.Random.Range(0, Mathf.Max(1, previewUnit.CountArmLower(g)));
            d.handIndex = UnityEngine.Random.Range(0, Mathf.Max(1, previewUnit.CountHands(g)));
            d.hipsIndex = UnityEngine.Random.Range(0, Mathf.Max(1, previewUnit.CountHips(g)));
            d.legIndex = UnityEngine.Random.Range(0, Mathf.Max(1, previewUnit.CountLegs(g)));
            d.backIndex = UnityEngine.Random.Range(0, Mathf.Max(1, previewUnit.CountBack));
            d.weaponIndex = UnityEngine.Random.Range(1, Mathf.Max(2, previewUnit.CountWeapons));
            d.shieldIndex = ModularHeroAppearance.CanPairShield(d.weaponIndex) ? UnityEngine.Random.Range(0, Mathf.Max(1, previewUnit.CountShields)) : 0;
            d.ClampEquipToTier();
            d.colorIndex = UnityEngine.Random.Range(0, CustomTroopDef.ColorNames.Length);
            d.horseTintIndex = d.colorIndex;
            d.paletteIndex = UnityEngine.Random.Range(0, Mathf.Max(1, previewUnit.CountPalettes));
            d.SyncFromEquipment(updateLook: false);
            ApplyCurrent(false);
            RefreshStatCard();
            RebuildTab();
            ShowToast(d.freeMode ? "已随机生成全自由搭配" : "已按当前阶位限制随机生成搭配");
        }

        private void ResetCurrentSlot()
        {
            var fresh = CustomTroopLibrary.Load();
            if (_activeSlot >= 0 && _activeSlot < fresh.slots.Length)
            {
                _lib.slots[_activeSlot] = fresh.slots[_activeSlot];
            }
            else
            {
                _lib.slots[_activeSlot] = new CustomTroopDef { name = Current.name, branch = Current.branch, templateKind = Current.templateKind, personTier = Current.personTier };
                _lib.slots[_activeSlot].EnsureEquipDefaults();
            }
            _lib.slots[_activeSlot].EnsureLookDefaults();
            ApplyCurrent(true);
            RefreshSlotButtons();
            RefreshStatCard();
            RebuildTab();
            ShowToast("已恢复当前槽位上次保存的配置");
        }

        private void AddSectionTitle(string text)
        {
            var row = UiSkin.AddFixedRow(_drawerBody, text, 26f, 0f);
            Text l = _skin.Label(row, text, 14, UiSkin.Brass, TextAnchor.MiddleLeft, true, false);
            UiSkin.SetFlex(l, 1f, 0f, 0f);
        }

        private void AddVisualEquipGrid(int count, int activeIdx, Func<int, string> iconKeyFn, Func<int, string> labelFn, Func<int, ItemTier> tierFn, Action<int> onPick)
        {
            if (count <= 0) return;
            const int perRow = 4;
            for (int r = 0; r < count; r += perRow)
            {
                var row = UiSkin.AddFixedRow(_drawerBody, $"egrid_{r}", 82f, 6f);
                for (int c = 0; c < perRow; c++)
                {
                    int idx = r + c;
                    if (idx >= count)
                    {
                        var sp = new GameObject("Spacer");
                        sp.transform.SetParent(row, false);
                        sp.AddComponent<RectTransform>();
                        UiSkin.SetFlex(sp.GetComponent<RectTransform>(), 1f, 0f, 0f);
                        continue;
                    }
                    string key = iconKeyFn(idx);
                    Sprite ic = string.IsNullOrEmpty(key) ? null : Resources.Load<Sprite>("ItemIcons/" + key);
                    ItemTier t = tierFn(idx);
                    ColorUtility.TryParseHtmlString(EquipmentCatalog.TierHex(t), out Color tc);
                    string badge = t == ItemTier.Special ? "特" : $"T{(int)t}";
                    int pick = idx;
                    var btn = _skin.ItemTile(row, $"eq_{idx}", ic, ic == null ? "∅" : "", tc, idx == activeIdx, false, badge, labelFn(idx), () => onPick?.Invoke(pick));
                    UiSkin.SetFlex(btn.transform, 1f, 0f, 0f);
                }
            }
        }

        private void AddVisualPartGrid(int count, int activeIdx, Func<int, string> iconKeyFn, Func<int, string> labelFn, Action<int> onPick)
        {
            if (count <= 0) return;
            const int perRow = 4;
            for (int r = 0; r < count; r += perRow)
            {
                var row = UiSkin.AddFixedRow(_drawerBody, $"pgrid_{r}", 82f, 6f);
                for (int c = 0; c < perRow; c++)
                {
                    int idx = r + c;
                    if (idx >= count)
                    {
                        var sp = new GameObject("Spacer");
                        sp.transform.SetParent(row, false);
                        sp.AddComponent<RectTransform>();
                        UiSkin.SetFlex(sp.GetComponent<RectTransform>(), 1f, 0f, 0f);
                        continue;
                    }
                    string key = iconKeyFn(idx);
                    Sprite ic = string.IsNullOrEmpty(key) ? null : Resources.Load<Sprite>("ItemIcons/" + key);
                    int pick = idx;
                    var btn = _skin.ItemTile(row, $"pt_{idx}", ic, ic == null ? "∅" : "", UiSkin.BrassDim, idx == activeIdx, false, "", labelFn(idx), () => onPick?.Invoke(pick));
                    UiSkin.SetFlex(btn.transform, 1f, 0f, 0f);
                }
            }
        }

        private void AddPresetNameRow(CustomTroopDef d)
        {
            for (int r = 0; r < CustomTroopDef.PresetNames.Length; r += 4)
            {
                var row = UiSkin.AddFixedRow(_drawerBody, $"Preset_{r}", 30f, 5f);
                for (int c = 0; c < 4 && r + c < CustomTroopDef.PresetNames.Length; c++)
                {
                    string n = CustomTroopDef.PresetNames[r + c];
                    Button b = _skin.Btn(row, n, d.name == n ? UiSkin.BrassDim : UiSkin.LacquerCard, () =>
                    {
                        d.name = n;
                        RefreshSlotButtons();
                        RefreshStatCard();
                        RebuildTab();
                    }, 12);
                    UiSkin.SetFlex(b, 1f, 0f, 0f);
                }
            }
        }

        private void Add3DItemGrid(GameObject[] pool, string[] names, string prefix, int activeIdx, Action<int> onPick)
        {
            if (_previewStudio == null) _previewStudio = new ItemPreviewStudio();
            int total = (pool?.Length ?? 0) + 1;
            const int perRow = 3;
            Material mat = previewUnit.GetSharedHeroMaterial();
            Texture2D pal = previewUnit.GetActivePalette();
            Color wepTint = Current.colorIndex > 0 ? CustomTroopDef.ColorValues[Current.colorIndex] : Color.white;

            for (int r = 0; r < total; r += perRow)
            {
                var row = UiSkin.AddFixedRow(_drawerBody, $"{prefix}_row_{r}", 100f, 8f);
                for (int c = 0; c < perRow; c++)
                {
                    int idx = r + c;
                    if (idx >= total)
                    {
                        var sp = new GameObject("Spacer");
                        sp.transform.SetParent(row, false);
                        sp.AddComponent<RectTransform>();
                        UiSkin.SetFlex(sp.GetComponent<RectTransform>(), 1f, 0f, 0f);
                        continue;
                    }
                    bool selected = idx == activeIdx;
                    string label = idx == 0 ? (prefix == "twep" ? "空手" : "无盾")
                        : (names != null && idx - 1 < names.Length ? names[idx - 1] : $"{prefix} {idx}");

                    var card = _skin.Box(row, $"{prefix}_{idx}", selected ? new Color(0.22f, 0.16f, 0.09f, 0.96f) : UiSkin.LacquerCard,
                        selected ? UiSkin.BrassBright : UiSkin.BrassDim, selected ? 2f : 1f, true);
                    UiSkin.SetFlex(card.parent, 1f, 0f, 0f);

                    var btn = card.parent.gameObject.AddComponent<Button>();
                    btn.targetGraphic = card.GetComponent<Image>();
                    int pick = idx;
                    btn.onClick.AddListener(() => onPick?.Invoke(pick));

                    if (idx > 0 && pool != null && pool[idx - 1] != null)
                    {
                        string iconPrefix = prefix == "shd" ? "shd" : "wep";
                        Sprite baked = Resources.Load<Sprite>($"ItemIcons/{iconPrefix}_{idx}");
                        if (baked != null)
                        {
                            var img = _skin.Img(card, "ThumbIcon", baked, Color.Lerp(Color.white, wepTint, 0.50f), false);
                            img.preserveAspect = true;
                            UiSkin.SetOffsets(img.rectTransform, 6f, 22f, 6f, 6f);
                        }
                        else
                        {
                            Material ovMat = prefix == "twep" ? previewUnit.GetWeaponMaterial(idx) : previewUnit.GetShieldMaterial(idx);
                            string key = $"{iconPrefix}_{idx}_{Current.paletteIndex}_{Current.colorIndex}";
                            Texture2D thumb = _previewStudio.GetThumbnail(pool[idx - 1], ovMat ?? mat, ovMat != null ? null : pal, wepTint, key, 128);
                            var rawGo = new GameObject("Thumb3D");
                            rawGo.transform.SetParent(card, false);
                            var raw = rawGo.AddComponent<RawImage>();
                            raw.texture = thumb;
                            raw.raycastTarget = false;
                            UiSkin.SetOffsets(raw.rectTransform, 4f, 22f, 4f, 4f);
                        }
                    }
                    else
                    {
                        Text empty = _skin.Label(card, "∅", 26, UiSkin.Muted, TextAnchor.MiddleCenter, false, false);
                        UiSkin.SetOffsets(empty.rectTransform, 4f, 22f, 4f, 4f);
                    }

                    Text cap = _skin.Label(card, label, 12, selected ? UiSkin.BrassBright : UiSkin.Parchment, TextAnchor.MiddleCenter, selected, false);
                    cap.rectTransform.anchorMin = new Vector2(0f, 0f);
                    cap.rectTransform.anchorMax = new Vector2(1f, 0f);
                    cap.rectTransform.pivot = new Vector2(0.5f, 0f);
                    cap.rectTransform.anchoredPosition = new Vector2(0f, 2f);
                    cap.rectTransform.sizeDelta = new Vector2(-4f, 20f);
                }
            }
        }

        private void AddNameInput(string label, string initial, Action<string> onChanged)
        {
            var row = UiSkin.AddFixedRow(_drawerBody, label, 42f, 6f);
            Text l = _skin.Label(row, label, 15, UiSkin.Brass, TextAnchor.MiddleLeft, true, false);
            UiSkin.SetFlex(l, 0f, 82f, 82f);

            var fieldGo = _skin.Box(row, "NameInput", UiSkin.LacquerCard, UiSkin.BrassDim, 1.2f, true);
            UiSkin.SetFlex(fieldGo.parent, 1f, 0f, 0f);

            var textGo = new GameObject("Text");
            textGo.transform.SetParent(fieldGo, false);
            var t = textGo.AddComponent<Text>();
            t.font = _skin.Font;
            t.fontSize = 15;
            t.color = UiSkin.Parchment;
            t.alignment = TextAnchor.MiddleLeft;
            t.supportRichText = false;
            UiSkin.Stretch(t.rectTransform, 10f, 2f);

            var phGo = new GameObject("Placeholder");
            phGo.transform.SetParent(fieldGo, false);
            var ph = phGo.AddComponent<Text>();
            ph.font = _skin.Font;
            ph.fontSize = 14;
            ph.color = new Color(UiSkin.Muted.r, UiSkin.Muted.g, UiSkin.Muted.b, 0.55f);
            ph.alignment = TextAnchor.MiddleLeft;
            ph.text = "点击输入兵种番号...";
            UiSkin.Stretch(ph.rectTransform, 10f, 2f);

            var input = fieldGo.gameObject.AddComponent<InputField>();
            input.textComponent = t;
            input.placeholder = ph;
            input.characterLimit = 8;
            input.text = initial;
            input.onValueChanged.AddListener(v => onChanged?.Invoke(v));
        }

        private void AddChoice(string label, int count, Func<int> getter, Action<int> setter, Func<int, string> fmt)
        {
            if (count <= 0) count = 1;
            var row = UiSkin.AddFixedRow(_drawerBody, label, 42f, 6f);
            Text l = _skin.Label(row, label, 15, UiSkin.Brass, TextAnchor.MiddleLeft, true, false);
            UiSkin.SetFlex(l, 0f, 82f, 82f);

            Text valText = null;
            void Step(int d)
            {
                int next = ((getter() + d) % count + count) % count;
                setter(next);
                if (valText != null) valText.text = $"{fmt(next)}  ({next + 1}/{count})";
            }

            Button prev = _skin.Btn(row, "‹", UiSkin.Slate, () => Step(-1), 22);
            UiSkin.SetFlex(prev, 0f, 42f, 42f);
            Button mid = _skin.Btn(row, $"{fmt(getter())}  ({((getter() % count) + count) % count + 1}/{count})", UiSkin.LacquerCard, () => Step(1), 14);
            UiSkin.SetFlex(mid, 1f, 0f, 0f);
            valText = mid.GetComponentInChildren<Text>();
            Button nextB = _skin.Btn(row, "›", UiSkin.Slate, () => Step(1), 22);
            UiSkin.SetFlex(nextB, 0f, 42f, 42f);
        }

        private void AddSlider(string label, float init, float min, float max, Action<float> setter, Func<float, string> fmt)
        {
            var row = _skin.CreateSliderRow(_drawerBody, label, label, Mathf.InverseLerp(min, max, init), null, out var sl, out var valTxt);
            sl.onValueChanged.AddListener(t =>
            {
                float v = Mathf.Lerp(min, max, t);
                setter(v);
                valTxt.text = fmt(v);
            });
            valTxt.text = fmt(init);
        }

        private void ShowToast(string msg)
        {
            if (_toast == null) return;
            _toast.text = msg;
            _toastTimer = 2.6f;
        }
    }
}
