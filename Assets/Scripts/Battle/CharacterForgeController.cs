using System;
using RiverMarch.Campaign;
using RiverMarch.Mobile;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace RiverMarch.Battle
{
    /// <summary>
    /// Bannerlord-inspired 3D Character Forge turntable editor built on POLYGON Modular Fantasy Hero.
    /// Allows real-time part swapping (head/hair/beard/helmet/torso/shoulders/arms/hands/hips/legs/cape/weapon/shield),
    /// palette & mineral tint selection, body proportion sliders, 360-degree drag rotation, scroll zoom, and camera focus presets.
    /// </summary>
    public sealed class CharacterForgeController : MonoBehaviour
    {
        public const string SceneName = "CharacterForge";

        [SerializeField] private Camera forgeCamera;
        [SerializeField] private Transform pedestalRoot;
        [SerializeField] private ModularHeroAppearance hero;

        private UiSkin _skin;
        private ItemPreviewStudio _previewStudio;
        private Canvas _canvas;
        private RectTransform _safe;
        private ModularHeroRecipe _recipe;
        private ModularHeroPresetLibrary _presets;
        private int _activeSlot;
        private readonly Button[] _slotBtns = new Button[ModularHeroPresetLibrary.SlotCount];
        private int _activeTab;
        private RectTransform _drawerBody;
        private Text _toast;
        private float _toastTimer;
        private readonly Button[] _tabBtns = new Button[5];
        private readonly Image[] _tabUnderlines = new Image[5];
        private readonly Text[] _tabCaptions = new Text[5];
        private RawImage _portraitPreview;
        private Texture2D _portraitTex;

        // Turntable camera state
        private float _yaw = 180f;
        private float _targetYaw = 180f;
        private float _dist = 3.55f;
        private float _targetDist = 3.55f;
        private float _focusY = 1.02f;
        private float _targetFocusY = 1.02f;
        private bool _dragging;
        private bool _touchDragging;
        private bool _touchPinching;
        private float _lastPinchDist;
        private Vector2 _lastMouse;

        private bool _newGameMode;
        private int _newGameOrigin;
        private PlayerCulture _newGameCulture = PlayerCulture.Crownhold;
        private readonly int[] _allocAttrs = new int[4];
        private readonly int[] _allocFocus = new int[6];
        private Text _mastheadTitle;
        private Text _primaryActionLabel;
        private ModularHeroRecipe _savedGearBackup; // Preserve equipped items when editing bare face outside NewGame

        private static void CopyGearFrom(ModularHeroRecipe dst, ModularHeroRecipe src)
        {
            if (dst == null || src == null) return;
            dst.helmetIndex = src.helmetIndex;
            dst.extraHelmIndex = src.extraHelmIndex;
            dst.torsoIndex = src.torsoIndex;
            dst.shoulderIndex = src.shoulderIndex;
            dst.armUpperIndex = src.armUpperIndex;
            dst.armLowerIndex = src.armLowerIndex;
            dst.handIndex = src.handIndex;
            dst.hipsIndex = src.hipsIndex;
            dst.legIndex = src.legIndex;
            dst.backIndex = src.backIndex;
            dst.extraBackIndex = src.extraBackIndex;
            dst.weaponIndex = src.weaponIndex;
            dst.shieldIndex = src.shieldIndex;
            dst.tintIndex = src.tintIndex;
            dst.capeTintIndex = src.capeTintIndex;
            dst.weaponTintIndex = src.weaponTintIndex;
        }

        private static ModularHeroRecipe CloneRecipe(ModularHeroRecipe r) =>
            r == null ? new ModularHeroRecipe() : r.Clone();

        public Canvas ForgeCanvas => _canvas;
        public ModularHeroAppearance Hero => hero;

        public static void Enter()
        {
            var rt = CampaignRuntime.FindExisting();
            if (rt != null)
            {
                rt.PendingNewGameOrigin = -1;
                rt.HasPendingNewGameCulture = false;
            }
            CampaignRuntime.NavigateTo(SceneName);
        }

        public static void EnterNewGame(int originIndex)
        {
            PlayerCulture culture = (PlayerCulture)Mathf.Clamp(originIndex, 0, HeroProgressionSystem.Cultures.Length - 1);
            EnterNewGame(culture);
        }

        public static void EnterNewGame(PlayerCulture culture)
        {
            var rt = CampaignRuntime.Ensure();
            rt.PendingNewGameCulture = culture;
            rt.HasPendingNewGameCulture = true;
            rt.PendingNewGameOrigin = HeroProgressionSystem.GetCulture(culture).OfficerFallbackIndex;
            CampaignRuntime.NavigateTo(SceneName);
        }

        private static void StripGearForCreator(ModularHeroRecipe r)
        {
            if (r == null) return;
            r.helmetIndex = 0;
            r.extraHelmIndex = 0;
            r.torsoIndex = 0;
            r.shoulderIndex = 0;
            r.armUpperIndex = 0;
            r.armLowerIndex = 0;
            r.handIndex = 0;
            r.hipsIndex = 0;
            r.legIndex = 0;
            r.backIndex = 0;
            r.extraBackIndex = 0;
            r.weaponIndex = 0;
            r.shieldIndex = 0;
            r.tintIndex = 0;
            r.capeTintIndex = 0;
            r.weaponTintIndex = 0;
        }

        private void Start()
        {
            Time.timeScale = 1f;
            var rt = CampaignRuntime.FindExisting();
            if (rt != null && (rt.HasPendingNewGameCulture || rt.PendingNewGameOrigin >= 0))
            {
                _newGameMode = true;
                _newGameCulture = rt.HasPendingNewGameCulture
                    ? rt.PendingNewGameCulture
                    : (PlayerCulture)Mathf.Clamp(rt.PendingNewGameOrigin, 0, HeroProgressionSystem.Cultures.Length - 1);
                _newGameOrigin = HeroProgressionSystem.GetCulture(_newGameCulture).OfficerFallbackIndex;
                rt.PendingNewGameOrigin = -1;
                rt.HasPendingNewGameCulture = false;
                Array.Clear(_allocAttrs, 0, _allocAttrs.Length);
                Array.Clear(_allocFocus, 0, _allocFocus.Length);
            }

            _presets = ModularHeroPresetLibrary.Load();
            _activeSlot = ModularHeroPresetLibrary.GetActiveSlot();
            _recipe = _presets.LoadSlot(_activeSlot);
            // Always enter Character Forge showing bare unequipped hero body; actual gear changes appearance later!
            _savedGearBackup = _newGameMode ? null : CloneRecipe(_recipe);
            StripGearForCreator(_recipe);
            if (_newGameMode)
            {
                _focusY = 1.50f;
                _targetFocusY = 1.50f;
                _dist = 1.85f;
                _targetDist = 1.85f;
            }

            if (forgeCamera == null) forgeCamera = Camera.main;
            QualityManager.ConfigureForgeCamera(forgeCamera);
            if (hero == null) hero = FindAnyObjectByType<ModularHeroAppearance>();
            if (hero != null)
            {
                hero.Apply(_recipe);
            }
            BuildUi();
            ApplyCamera(true);
        }

        private void OnDestroy()
        {
            _previewStudio?.Dispose();
            if (_portraitTex != null) Destroy(_portraitTex);
            _skin?.Dispose();
            if (_canvas != null) Destroy(_canvas.gameObject);
        }

        private void Update()
        {
            HandleTurntableInput();
            ApplyCamera(false);
            if (_toastTimer > 0f && _toast != null)
            {
                _toastTimer -= Time.unscaledDeltaTime;
                if (_toastTimer <= 0f) _toast.text = "";
            }
        }

        private void HandleTurntableInput()
        {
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
                        _targetDist = Mathf.Clamp(_targetDist - delta * 0.008f, 1.45f, 5.2f);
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
                    return;
                }
            }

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
                    _targetDist = Mathf.Clamp(_targetDist - scroll * 0.0022f, 1.45f, 5.2f);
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
                // Offset slightly right so the character sits cleanly in the left-center open viewport away from the right drawer
                Vector3 look = new(0.46f, _focusY, 0f);
                forgeCamera.transform.position = new Vector3(0.46f, _focusY + 0.14f, -_dist);
                forgeCamera.transform.LookAt(look);
            }
        }

        public void BuildUiForPreview()
        {
            if (_canvas != null) return;
            _presets = ModularHeroPresetLibrary.Load();
            _activeSlot = ModularHeroPresetLibrary.GetActiveSlot();
            _recipe = _presets.LoadSlot(_activeSlot);
            if (hero == null) hero = FindAnyObjectByType<ModularHeroAppearance>();
            if (hero != null)
            {
                hero.Apply(_recipe);
            }
            BuildUi();
            ApplyCamera(true);
        }

        private void BuildUi()
        {
            _skin = new UiSkin();
            _canvas = _skin.CreateCanvas("CharacterForgeCanvas", out _safe, 20);

            // Top-left masthead & navigation
            RectTransform seal = _skin.SealBadge(_safe, "造", 34f, UiSkin.SealRed);
            UiSkin.AnchorRect(seal, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(24f, -20f), new Vector2(34f, 34f));

            Text title = _skin.DisplayLabel(_safe, _newGameMode ? "二 · 塑形立像" : "主将塑形", 32, UiSkin.Parchment, TextAnchor.MiddleLeft, true);
            UiSkin.AnchorRect(title.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(68f, -15f), new Vector2(360f, 44f));
            _mastheadTitle = title;

            Button backBtn = _skin.Btn(_safe, "返回主页", UiSkin.Lacquer, () => CampaignRuntime.Ensure().ReturnToTitle(), 14, UiSkin.Parchment, UiSkin.BrassDim);
            UiSkin.AnchorRect((RectTransform)backBtn.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(24f, -66f), new Vector2(106f, 34f));

            if (!_newGameMode)
            {
                Button labBtn = _skin.Btn(_safe, "进入演武场", UiSkin.Jade, LabPlan.Enter, 14, UiSkin.Parchment, UiSkin.BrassDim);
                UiSkin.AnchorRect((RectTransform)labBtn.transform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(138f, -66f), new Vector2(116f, 34f));
            }

            // Live 3D bust portrait badge reflecting the player's actual sculpted hero
            RectTransform pFrame = _skin.Box(_safe, "HeroPortraitBadge", new Color(0.08f, 0.068f, 0.056f, 0.96f), UiSkin.Brass, 1.5f, false);
            UiSkin.AnchorRect((RectTransform)pFrame.parent, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(24f, -110f), new Vector2(68f, 68f));
            var pGo = new GameObject("Portrait");
            pGo.transform.SetParent(pFrame, false);
            _portraitPreview = pGo.AddComponent<RawImage>();
            _portraitPreview.raycastTarget = false;
            UiSkin.Stretch(_portraitPreview.rectTransform, 2f, 2f);
            RefreshPortraitPreview(forceRecapture: false);

            _toast = _skin.Label(_safe, "拖动空白处 360° 旋转 · 滚轮缩放", 14, UiSkin.Muted, TextAnchor.MiddleLeft, false, false);
            UiSkin.AnchorRect(_toast.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(24f, 18f), new Vector2(380f, 26f));

            // Bottom-left camera focus & utility bar
            var focusGo = new GameObject("FocusBar");
            focusGo.transform.SetParent(_safe, false);
            var fRt = focusGo.AddComponent<RectTransform>();
            UiSkin.AnchorRect(fRt, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(24f, 52f), new Vector2(560f, 38f));
            var fhlg = focusGo.AddComponent<HorizontalLayoutGroup>();
            fhlg.spacing = 8f;
            fhlg.childControlWidth = true;
            fhlg.childControlHeight = true;
            fhlg.childForceExpandWidth = true;

            if (_newGameMode)
            {
                _skin.Btn(fRt, "面容特写", UiSkin.Lacquer, () => SetFocus(1.56f, 1.48f), 14);
                _skin.Btn(fRt, "半身", UiSkin.Lacquer, () => SetFocus(1.38f, 2.05f), 14);
                _skin.Btn(fRt, "全身", UiSkin.Lacquer, () => SetFocus(1.00f, 3.35f), 14);
                _skin.Btn(fRt, "随机捏脸", UiSkin.Cobalt, RandomizeAppearanceOnly, 14);
                _skin.Btn(fRt, "重置", UiSkin.Slate, ResetRecipe, 14);
            }
            else
            {
                _skin.Btn(fRt, "全身", UiSkin.Lacquer, () => SetFocus(1.00f, 3.55f), 14);
                _skin.Btn(fRt, "头盔面容", UiSkin.Lacquer, () => SetFocus(1.62f, 1.55f), 14);
                _skin.Btn(fRt, "胸甲披风", UiSkin.Lacquer, () => SetFocus(1.22f, 2.20f), 14);
                _skin.Btn(fRt, "下肢战靴", UiSkin.Lacquer, () => SetFocus(0.56f, 2.15f), 14);
                _skin.Btn(fRt, "随机搭配", UiSkin.Cobalt, RandomizeRecipe, 14);
                _skin.Btn(fRt, "重置", UiSkin.Slate, ResetRecipe, 14);
            }

            // Right-side sleek customization drawer
            RectTransform drawer = _skin.Box(_safe, "ForgeDrawer", new Color(0.062f, 0.053f, 0.045f, 0.92f), UiSkin.BrassDim, 1.2f, true);
            UiSkin.AnchorRect((RectTransform)drawer.parent, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-18f, 0f), new Vector2(400f, 680f));

            // Tab bar
            var tabGo = new GameObject("Tabs");
            tabGo.transform.SetParent(drawer, false);
            var tabRt = tabGo.AddComponent<RectTransform>();
            tabRt.anchorMin = new Vector2(0f, 1f);
            tabRt.anchorMax = new Vector2(1f, 1f);
            tabRt.pivot = new Vector2(0.5f, 1f);
            tabRt.anchoredPosition = new Vector2(0f, -12f);
            tabRt.sizeDelta = new Vector2(-24f, 40f);
            var thlg = tabGo.AddComponent<HorizontalLayoutGroup>();
            thlg.spacing = 6f;
            thlg.childControlWidth = true;
            thlg.childControlHeight = true;
            thlg.childForceExpandWidth = true;

            string[] names = _newGameMode
                ? new[] { "② 角色捏脸", "③ 属性分配" }
                : new[] { "人物捏脸", "甲胄试穿", "披饰", "兵器", "配色" };
            for (int i = 0; i < names.Length; i++)
            {
                int idx = i;
                _tabBtns[i] = _skin.TabBtn(tabRt, names[i], () => SelectTab(idx), out _tabUnderlines[i], out _tabCaptions[i], 15);
            }

            Image div = _skin.Divider(drawer, "TabRule", new Color(UiSkin.Brass.r, UiSkin.Brass.g, UiSkin.Brass.b, 0.55f));
            div.rectTransform.anchorMin = new Vector2(0f, 1f);
            div.rectTransform.anchorMax = new Vector2(1f, 1f);
            div.rectTransform.pivot = new Vector2(0.5f, 1f);
            div.rectTransform.anchoredPosition = new Vector2(0f, -54f);
            div.rectTransform.sizeDelta = new Vector2(-28f, 1.2f);

            // Scroll body (clears HeroSlots y=64..94 cleanly!)
            var bodyWrap = new GameObject("BodyWrap");
            bodyWrap.transform.SetParent(drawer, false);
            var bwRt = bodyWrap.AddComponent<RectTransform>();
            bodyWrap.AddComponent<RectMask2D>();
            UiSkin.SetOffsets(bwRt, 12f, 102f, 12f, 62f);
            _drawerBody = _skin.CreateScrollArea(bwRt, "Options", 8f, 6f);

            // Saved character preset slot bar (1..4) right above save button so players can save, switch & load heroes!
            var slotGo = new GameObject("HeroSlots");
            slotGo.transform.SetParent(drawer, false);
            var slotRt = slotGo.AddComponent<RectTransform>();
            slotRt.anchorMin = new Vector2(0f, 0f);
            slotRt.anchorMax = new Vector2(1f, 0f);
            slotRt.pivot = new Vector2(0.5f, 0f);
            slotRt.anchoredPosition = new Vector2(0f, 64f);
            slotRt.sizeDelta = new Vector2(-24f, 30f);
            var shlg = slotGo.AddComponent<HorizontalLayoutGroup>();
            shlg.spacing = 6f;
            shlg.childControlWidth = true;
            shlg.childControlHeight = true;
            shlg.childForceExpandWidth = true;
            for (int i = 0; i < ModularHeroPresetLibrary.SlotCount; i++)
            {
                int slotIdx = i;
                string lbl = string.IsNullOrEmpty(_presets.slots[i].heroName) ? $"角色{i + 1}" : _presets.slots[i].heroName;
                _slotBtns[i] = _skin.Btn(slotRt, lbl, i == _activeSlot ? UiSkin.BrassDim : UiSkin.Slate, () => SwitchSlot(slotIdx), 12);
            }

            // Bottom Primary Action button (New Game: Step 2 Face -> Step 3 Attributes -> Launch WorldMap!)
            string saveLbl = _newGameMode ? "下一步：属性与专精分配" : "保存到当前槽位并出战";
            Button saveBtn = _skin.Btn(drawer, saveLbl, UiSkin.SealRed, () =>
            {
                if (_newGameMode)
                {
                    if (_activeTab == 0)
                    {
                        StripGearForCreator(_recipe);
                        _presets.SaveSlot(_activeSlot, _recipe);
                        RefreshPortraitPreview(forceRecapture: true);
                        RefreshSlotButtons();
                        SelectTab(1);
                        SetFocus(1.04f, 3.15f);
                        ShowToast("请授属性与六艺专精，毕即起兵。");
                        return;
                    }

                    StripGearForCreator(_recipe);
                    _presets.SaveSlot(_activeSlot, _recipe);
                    RefreshPortraitPreview(forceRecapture: true);
                    RefreshSlotButtons();
                    var build = BuildCreationAlloc();
                    CampaignRuntime.Ensure().StartNewCampaign(_newGameCulture, build);
                    return;
                }

                if (_activeTab == 0 && _savedGearBackup != null)
                {
                    // When saving from pure face-editing tab, keep player's real equipped gear intact
                    // while persisting any face/hair/beard/gender/proportion edits.
                    var toSave = CloneRecipe(_recipe);
                    CopyGearFrom(toSave, _savedGearBackup);
                    _presets.SaveSlot(_activeSlot, toSave);
                    RefreshPortraitPreview(forceRecapture: true);
                    RefreshSlotButtons();
                    ShowToast($"已保存【{_recipe.heroName}】容貌（装备随穿戴自动变更）");
                    return;
                }
                _presets.SaveSlot(_activeSlot, _recipe);
                _savedGearBackup = CloneRecipe(_recipe);
                RefreshPortraitPreview(forceRecapture: true);
                RefreshSlotButtons();
                ShowToast($"已保存【{_recipe.heroName}】与头像到槽位 {_activeSlot + 1}");
            }, 17, UiSkin.Parchment, UiSkin.Brass);
            _primaryActionLabel = saveBtn.GetComponentInChildren<Text>();
            UiSkin.AnchorRect((RectTransform)saveBtn.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 14f), new Vector2(360f, 42f));

            RefreshSlotButtons();
            SelectTab(0);
        }

        private void SwitchSlot(int slot)
        {
            if (_presets == null) return;
            _activeSlot = Mathf.Clamp(slot, 0, ModularHeroPresetLibrary.SlotCount - 1);
            _recipe = _presets.LoadSlot(_activeSlot);
            _savedGearBackup = _newGameMode ? null : CloneRecipe(_recipe);
            StripGearForCreator(_recipe);
            ApplyNow();
            RefreshPortraitPreview(forceRecapture: false);
            RefreshSlotButtons();
            RebuildTab();
            ShowToast($"已切换并读取槽位 {_activeSlot + 1}：【{_recipe.heroName}】");
        }

        private void RefreshPortraitPreview(bool forceRecapture)
        {
            if (_portraitPreview == null || hero == null) return;
            Texture2D next = forceRecapture
                ? HeroPortraitService.CaptureAndSave(hero, _activeSlot, _recipe)
                : HeroPortraitService.LoadOrCapture(_activeSlot, _recipe);
            if (next != null)
            {
                if (_portraitTex != null) Destroy(_portraitTex);
                _portraitTex = next;
                _portraitPreview.texture = _portraitTex;
                _portraitPreview.color = Color.white;
            }
        }

        private void RefreshSlotButtons()
        {
            if (_presets == null) return;
            for (int i = 0; i < _slotBtns.Length; i++)
            {
                if (_slotBtns[i] == null) continue;
                var img = _slotBtns[i].GetComponent<Image>();
                if (img != null) img.color = i == _activeSlot ? UiSkin.BrassDim : UiSkin.Slate;
                var txt = _slotBtns[i].GetComponentInChildren<Text>();
                if (txt != null)
                {
                    string n = string.IsNullOrEmpty(_presets.slots[i].heroName) ? $"角色{i + 1}" : _presets.slots[i].heroName;
                    txt.text = n.Length > 5 ? n.Substring(0, 5) : n;
                }
            }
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
            if (_newGameMode)
            {
                if (_mastheadTitle != null)
                    _mastheadTitle.text = idx == 0 ? "二 · 塑形立像" : "三 · 授艺起兵";
                if (_primaryActionLabel != null)
                    _primaryActionLabel.text = idx == 0 ? "下一步：属性与专精分配" : "誓师起兵，踏入四境大陆";
            }
            RebuildTab();
        }

        private int RemainingCreationAttrPoints()
        {
            int used = 0;
            for (int i = 0; i < _allocAttrs.Length; i++) used += _allocAttrs[i];
            return Mathf.Max(0, HeroProgressionSystem.CreationAttributePoints - used);
        }

        private int RemainingCreationFocusPoints()
        {
            int used = 0;
            for (int i = 0; i < _allocFocus.Length; i++) used += _allocFocus[i];
            return Mathf.Max(0, HeroProgressionSystem.CreationFocusPoints - used);
        }

        private HeroCreationBuild BuildCreationAlloc()
        {
            var b = new HeroCreationBuild
            {
                Culture = _newGameCulture,
                UnspentAttributePoints = RemainingCreationAttrPoints(),
                UnspentFocusPoints = RemainingCreationFocusPoints()
            };
            Array.Copy(_allocAttrs, b.ExtraAttributes, 4);
            Array.Copy(_allocFocus, b.ExtraFocus, 6);
            return b;
        }

        private void ApplyRecommendedAlloc()
        {
            Array.Clear(_allocAttrs, 0, _allocAttrs.Length);
            Array.Clear(_allocFocus, 0, _allocFocus.Length);
            switch (_newGameCulture)
            {
                case PlayerCulture.Crownhold:
                    _allocAttrs[(int)HeroAttributeKind.Agility] = 3;
                    _allocAttrs[(int)HeroAttributeKind.Command] = 2;
                    _allocAttrs[(int)HeroAttributeKind.Might] = 1;
                    _allocFocus[(int)HeroSkillKind.Riding] = 2;
                    _allocFocus[(int)HeroSkillKind.Leadership] = 1;
                    _allocFocus[(int)HeroSkillKind.Melee] = 1;
                    break;
                case PlayerCulture.Obsidian:
                    _allocAttrs[(int)HeroAttributeKind.Might] = 2;
                    _allocAttrs[(int)HeroAttributeKind.Command] = 3;
                    _allocAttrs[(int)HeroAttributeKind.Intellect] = 1;
                    _allocFocus[(int)HeroSkillKind.Leadership] = 2;
                    _allocFocus[(int)HeroSkillKind.Melee] = 1;
                    _allocFocus[(int)HeroSkillKind.Medicine] = 1;
                    break;
                case PlayerCulture.Crimsonvale:
                    _allocAttrs[(int)HeroAttributeKind.Agility] = 3;
                    _allocAttrs[(int)HeroAttributeKind.Intellect] = 2;
                    _allocAttrs[(int)HeroAttributeKind.Command] = 1;
                    _allocFocus[(int)HeroSkillKind.Trade] = 2;
                    _allocFocus[(int)HeroSkillKind.Riding] = 1;
                    _allocFocus[(int)HeroSkillKind.Pathfinding] = 1;
                    break;
                default: // Frostfang
                    _allocAttrs[(int)HeroAttributeKind.Might] = 3;
                    _allocAttrs[(int)HeroAttributeKind.Agility] = 2;
                    _allocAttrs[(int)HeroAttributeKind.Command] = 1;
                    _allocFocus[(int)HeroSkillKind.Melee] = 2;
                    _allocFocus[(int)HeroSkillKind.Pathfinding] = 1;
                    _allocFocus[(int)HeroSkillKind.Leadership] = 1;
                    break;
            }
            RebuildTab();
            ShowToast("已按所选文化套用推荐加点方案");
        }

        private void BuildNewGameAttributeTab()
        {
            CultureDef cd = HeroProgressionSystem.GetCulture(_newGameCulture);
            int remAttr = RemainingCreationAttrPoints();
            int remFocus = RemainingCreationFocusPoints();

            // Culture summary banner
            RectTransform cultBox = _skin.Box(_drawerBody, "CultureCard", UiSkin.LacquerCard, UiSkin.Brass, 1.2f, false);
            var cLe = ((RectTransform)cultBox.parent).gameObject.AddComponent<LayoutElement>();
            cLe.minHeight = 64f; cLe.preferredHeight = 64f;
            Text cTxt = _skin.Label(cultBox,
                $"<b><color=#F5D694>出身文化：{cd.Name}</color></b>（{cd.Title}）\n<size=12><color=#E8CA88>{cd.BonusSummary}</color></size>",
                13, UiSkin.Parchment, TextAnchor.MiddleLeft, false, true);
            UiSkin.Stretch(cTxt.rectTransform, 10f, 6f);

            // Quick utility bar (Recommended / Reset / Back to Face Sculpt)
            RectTransform utilRow = UiSkin.AddFixedRow(_drawerBody, "AllocUtil", 34f, 6f);
            UiSkin.SetFlex(_skin.Btn(utilRow, "推荐加点", UiSkin.GoldBtn, ApplyRecommendedAlloc, 13, UiSkin.BrassBright, UiSkin.Brass), 1f);
            UiSkin.SetFlex(_skin.Btn(utilRow, "重置点数", UiSkin.Slate, () =>
            {
                Array.Clear(_allocAttrs, 0, _allocAttrs.Length);
                Array.Clear(_allocFocus, 0, _allocFocus.Length);
                RebuildTab();
            }, 13), 1f);
            UiSkin.SetFlex(_skin.Btn(utilRow, "返回捏脸", UiSkin.LacquerCard, () => { SelectTab(0); SetFocus(1.50f, 1.85f); }, 13), 1f);

            // 4 Core Attributes allocator
            AddSectionTitle($"四大核心属性  ·  剩余可分配：<color=#7BE0B8>{remAttr}</color> / {HeroProgressionSystem.CreationAttributePoints}");
            for (int a = 0; a < 4; a++)
            {
                int idx = a;
                HeroAttributeKind kind = (HeroAttributeKind)a;
                int baseVal = 5 + cd.BaseAttrBonus[a];
                int curVal = baseVal + _allocAttrs[a];
                bool canSub = _allocAttrs[a] > 0;
                bool canAdd = remAttr > 0 && curVal < HeroProgressionSystem.MaxAttribute;

                RectTransform row = UiSkin.AddFixedRow(_drawerBody, "NewAttr_" + a, 44f, 6f);
                Text lbl = _skin.Label(row,
                    $"<b>{HeroProgressionSystem.AttributeName(kind)}  <color=#F5D694>{curVal}</color></b>" +
                    (_allocAttrs[a] > 0 ? $" <color=#7BE0B8>(+{_allocAttrs[a]})</color>" : "") +
                    $"\n<size=11><color=#A59B8A>{HeroProgressionSystem.AttributeDesc(kind)}</color></size>",
                    13, UiSkin.Parchment, TextAnchor.MiddleLeft, false, true);
                UiSkin.SetFlex(lbl, 1f);

                Button subBtn = _skin.Btn(row, "-", canSub ? UiSkin.Slate : UiSkin.Lacquer, () =>
                {
                    if (_allocAttrs[idx] > 0) { _allocAttrs[idx]--; RebuildTab(); }
                }, 16);
                subBtn.interactable = canSub;
                UiSkin.SetFlex(subBtn, 0f, 34f);

                Button addBtn = _skin.Btn(row, "+", canAdd ? UiSkin.Jade : UiSkin.Lacquer, () =>
                {
                    if (RemainingCreationAttrPoints() > 0 && 5 + cd.BaseAttrBonus[idx] + _allocAttrs[idx] < HeroProgressionSystem.MaxAttribute)
                    {
                        _allocAttrs[idx]++;
                        RebuildTab();
                    }
                }, 16);
                addBtn.interactable = canAdd;
                UiSkin.SetFlex(addBtn, 0f, 34f);
            }

            // 6 Skill Focus allocator
            AddSectionTitle($"六大技能专精  ·  剩余可分配：<color=#E8CA88>{remFocus}</color> / {HeroProgressionSystem.CreationFocusPoints}（每点初始技能 +2）");
            for (int s = 0; s < 6; s++)
            {
                int idx = s;
                HeroSkillKind sk = (HeroSkillKind)s;
                int baseFoc = sk == cd.SignatureSkill ? 1 : 0;
                int baseLv = sk == cd.SignatureSkill ? 3 : 1;
                int curFoc = baseFoc + _allocFocus[s];
                int curLv = baseLv + _allocFocus[s] * 2;
                bool canSub = _allocFocus[s] > 0;
                bool canAdd = remFocus > 0 && curFoc < HeroProgressionSystem.MaxFocus;
                string dots = new string('●', curFoc) + new string('○', HeroProgressionSystem.MaxFocus - curFoc);

                RectTransform row = UiSkin.AddFixedRow(_drawerBody, "NewSkill_" + s, 36f, 6f);
                Text lbl = _skin.Label(row,
                    $"<b>{HeroProgressionSystem.SkillName(sk)}</b>  Lv.{curLv}  <color=#E8CA88>{dots}</color>",
                    13, UiSkin.Parchment, TextAnchor.MiddleLeft, false, false);
                UiSkin.SetFlex(lbl, 1f);

                Button subBtn = _skin.Btn(row, "-", canSub ? UiSkin.Slate : UiSkin.Lacquer, () =>
                {
                    if (_allocFocus[idx] > 0) { _allocFocus[idx]--; RebuildTab(); }
                }, 15);
                subBtn.interactable = canSub;
                UiSkin.SetFlex(subBtn, 0f, 34f);

                Button addBtn = _skin.Btn(row, "+", canAdd ? UiSkin.GoldBtn : UiSkin.Lacquer, () =>
                {
                    if (RemainingCreationFocusPoints() > 0 && (sk == cd.SignatureSkill ? 1 : 0) + _allocFocus[idx] < HeroProgressionSystem.MaxFocus)
                    {
                        _allocFocus[idx]++;
                        RebuildTab();
                    }
                }, 15);
                addBtn.interactable = canAdd;
                UiSkin.SetFlex(addBtn, 0f, 34f);
            }

            // Live Total Preview (combining Culture + Allocated Attributes + Skills!)
            var previewState = new CampaignState { playerCulture = _newGameCulture };
            HeroProgressionSystem.ApplyCreationBuild(previewState, _newGameCulture, BuildCreationAlloc());
            HeroGrowthBonuses pb = HeroProgressionSystem.ComputeBonuses(previewState);
            AddSectionTitle($"实时开局总加成：生命 +{pb.MaxHpBonus:F0} · 近战 ×{pb.MeleeDamageMult:F2} · 弓弩 ×{pb.BowDamageMult:F2} · 骑速 ×{pb.HorseSpeedMult:F2} · 行军 ×{pb.MapSpeedMult:F2} · 带兵 +{pb.TroopCapacityBonus}");
        }

        private void RebuildTab()
        {
            if (_drawerBody == null || hero == null) return;
            UiSkin.ClearChildren(_drawerBody);
            hero.EnsureIndexed();
            int g = _recipe.gender;

            if (_newGameMode && _activeTab == 1)
            {
                BuildNewGameAttributeTab();
                return;
            }

            switch (_activeTab)
            {
                case 0: // 体貌 / 纯捏脸（默认素体无装备）
                    if (_newGameMode)
                    {
                        CultureDef curCult = HeroProgressionSystem.GetCulture(_newGameCulture);
                        AddSectionTitle($"已选文化：{curCult.Name}（{curCult.BonusSummary}）");
                    }
                    AddSectionTitle("人物编辑默认展示素体（无装备），穿戴装备后外观自动变化");
                    AddNameInput("自定名号", _recipe.heroName, val =>
                    {
                        _recipe.heroName = string.IsNullOrWhiteSpace(val) ? "自由领主" : val.Trim();
                    });
                    var nameRow = UiSkin.AddFixedRow(_drawerBody, "randNameRow", 32f, 6f);
                    Button rnBtn = _skin.Btn(nameRow, "随机奇幻名号", UiSkin.Cobalt, () =>
                    {
                        string[] fantasyNames = _recipe.gender == 0
                            ? new[] { "罗兰", "凯尔", "阿瑞斯", "托尔芬", "奥利安", "比约恩", "信岚", "加雷斯", "马库斯", "塞勒斯", "西格德", "岚月" }
                            : new[] { "芙蕾雅", "艾琳", "凛音", "希尔薇", "瑟拉", "阿斯特拉", "雾月", "伊莉丝", "卡莲", "雪音" };
                        _recipe.heroName = fantasyNames[UnityEngine.Random.Range(0, fantasyNames.Length)];
                        RebuildTab();
                    }, 13);
                    UiSkin.SetFlex(rnBtn, 1f, 0f, 0f);
                    Button rFaceBtn = _skin.Btn(nameRow, "随机容貌", UiSkin.Slate, RandomizeAppearanceOnly, 13);
                    UiSkin.SetFlex(rFaceBtn, 1f, 0f, 0f);

                    AddChoice("性别", 2, () => _recipe.gender, v => { _recipe.gender = v; _recipe.headIndex = 0; _recipe.eyebrowIndex = 0; if (_newGameMode) StripGearForCreator(_recipe); ApplyNow(); RebuildTab(); }, v => v == 0 ? "男将" : "女将");
                    AddChoice("脸型头部", hero.CountHeads(g), () => _recipe.headIndex, v => { _recipe.headIndex = v; ApplyNow(); SetFocus(1.56f, 1.48f); }, v => $"头型 {v + 1}");
                    AddChoice("眉型", hero.CountEyebrows(g), () => _recipe.eyebrowIndex, v => { _recipe.eyebrowIndex = v; ApplyNow(); SetFocus(1.58f, 1.42f); }, v => $"眉型 {v + 1}");
                    AddChoice("发型", hero.CountHair, () => _recipe.hairIndex, v => { _recipe.hairIndex = v; ApplyNow(); SetFocus(1.56f, 1.56f); }, v => v == 0 ? "光头" : $"发型 {v}");
                    if (g == 0)
                        AddChoice("胡须", hero.CountBeards, () => _recipe.beardIndex, v => { _recipe.beardIndex = v; ApplyNow(); SetFocus(1.52f, 1.46f); }, v => v == 0 ? "无胡" : $"胡须 {v}");
                    AddSectionTitle("身材体格");
                    AddSlider("身高比例", _recipe.heightScale, 0.88f, 1.18f, v => { _recipe.heightScale = v; ApplyNow(); SetFocus(1.05f, 3.25f); }, v => $"{v:F2}x");
                    AddSlider("肩宽体格", _recipe.widthScale, 0.88f, 1.22f, v => { _recipe.widthScale = v; ApplyNow(); SetFocus(1.18f, 2.75f); }, v => $"{v:F2}x");
                    AddSectionTitle("肤色与常服色调");
                    AddChoice("配色方案", hero.CountPalettes, () => _recipe.paletteIndex, v => { _recipe.paletteIndex = v; ApplyNow(); }, v => $"套色 {v + 1}");
                    break;
                case 1: // 甲胄 — visual 3D icon grids for Helmets, MultiCiv Crowns, Torsos, and Boots/Legs!
                    AddSectionTitle("头盔样式");
                    AddVisualPartGrid(hero.CountHelmets, _recipe.helmetIndex, i => i == 0 ? null : $"part_helm_{i}", i => i == 0 ? "无盔" : $"头盔 {i}", v => { _recipe.helmetIndex = v; _recipe.extraHelmIndex = 0; ApplyNow(); SetFocus(1.55f, 1.95f); RebuildTab(); });
                    AddSectionTitle("文明头饰 / 皇冠");
                    AddVisualPartGrid(hero.CountExtraHelms, _recipe.extraHelmIndex, i => i == 0 ? null : $"helm_ext_{i}", i => i == 0 ? "无" : (hero.extraHelmNames != null && i - 1 < hero.extraHelmNames.Length ? hero.extraHelmNames[i - 1] : $"头饰 {i}"), v => { _recipe.extraHelmIndex = v; ApplyNow(); SetFocus(1.60f, 1.95f); RebuildTab(); });
                    AddSectionTitle("胸甲躯干");
                    AddVisualPartGrid(hero.CountTorso(g), _recipe.torsoIndex, i => $"part_torso_{i}", i => $"胸甲 {i + 1}", v => { _recipe.torsoIndex = v; ApplyNow(); RebuildTab(); });
                    AddSectionTitle("腿甲战靴");
                    AddVisualPartGrid(hero.CountLegs(g), _recipe.legIndex, i => $"part_leg_{i}", i => $"胫甲 {i + 1}", v => { _recipe.legIndex = v; ApplyNow(); RebuildTab(); });
                    AddSectionTitle("细部微调");
                    AddChoice("上臂护甲", hero.CountArmUpper(g), () => _recipe.armUpperIndex, v => { _recipe.armUpperIndex = v; ApplyNow(); }, v => $"臂甲 {v + 1}");
                    AddChoice("前臂护腕", hero.CountArmLower(g), () => _recipe.armLowerIndex, v => { _recipe.armLowerIndex = v; ApplyNow(); }, v => $"护腕 {v + 1}");
                    AddChoice("护手", hero.CountHands(g), () => _recipe.handIndex, v => { _recipe.handIndex = v; ApplyNow(); }, v => $"护手 {v + 1}");
                    AddChoice("腰裙甲", hero.CountHips(g), () => _recipe.hipsIndex, v => { _recipe.hipsIndex = v; ApplyNow(); }, v => $"腰甲 {v + 1}");
                    break;
                case 2: // 披饰 — visual 3D icon grids for Shoulders, Capes, and Quivers!
                    AddSectionTitle("双肩甲");
                    AddVisualPartGrid(hero.CountShoulders, _recipe.shoulderIndex, i => i == 0 ? null : $"part_shld_{i}", i => i == 0 ? "无" : $"肩甲 {i}", v => { _recipe.shoulderIndex = v; ApplyNow(); RebuildTab(); });
                    AddSectionTitle("披风背饰");
                    AddVisualPartGrid(hero.CountBack, _recipe.backIndex, i => i == 0 ? null : $"part_back_{i}", i => i == 0 ? "无" : $"背饰 {i}", v => { _recipe.backIndex = v; ApplyNow(); _targetYaw = 0f; RebuildTab(); });
                    AddSectionTitle("箭袋挂饰");
                    AddVisualPartGrid(hero.CountExtraBacks, _recipe.extraBackIndex, i => i == 0 ? null : $"back_ext_{i}", i => i == 0 ? "无" : (hero.extraBackNames != null && i - 1 < hero.extraBackNames.Length ? hero.extraBackNames[i - 1] : $"箭袋 {i}"), v => { _recipe.extraBackIndex = v; ApplyNow(); _targetYaw = 0f; RebuildTab(); });
                    break;
                case 3: // 兵器 — mini 3D rendered model cards instead of plain text!
                    AddSectionTitle("主手兵器");
                    Add3DItemGrid(hero.weapons, hero.weaponNames, "wep", _recipe.weaponIndex, idx =>
                    {
                        _recipe.weaponIndex = idx;
                        ApplyNow();
                        RebuildTab();
                    });
                    AddSectionTitle("副手盾牌 · 选盾时自动配单手武器");
                    Add3DItemGrid(hero.shields, hero.shieldNames, "shd", _recipe.shieldIndex, idx =>
                    {
                        if (idx > 0 && !ModularHeroAppearance.CanPairShield(_recipe.weaponIndex))
                            _recipe.weaponIndex = 1;
                        _recipe.shieldIndex = idx;
                        ApplyNow();
                        RebuildTab();
                    });
                    AddMotionControls();
                    break;
                case 4: // 配色 — 3 independent dye zones
                    AddChoice("纹样套色", hero.CountPalettes, () => _recipe.paletteIndex, v => { _recipe.paletteIndex = v; _previewStudio?.Dispose(); ApplyNow(); }, v => $"配色方案 {v + 1}");
                    AddChoice("甲胄战袍", HeroWorkshopData.ColorNames.Length, () => _recipe.tintIndex, v => { _recipe.tintIndex = v; ApplyNow(); }, v => HeroWorkshopData.ColorNames[v]);
                    AddChoice("披风肩甲", HeroWorkshopData.ColorNames.Length, () => _recipe.capeTintIndex, v => { _recipe.capeTintIndex = v; ApplyNow(); }, v => HeroWorkshopData.ColorNames[v]);
                    AddChoice("兵器盾牌", HeroWorkshopData.ColorNames.Length, () => _recipe.weaponTintIndex, v => { _recipe.weaponTintIndex = v; _previewStudio?.Dispose(); ApplyNow(); }, v => HeroWorkshopData.ColorNames[v]);
                    break;
            }
        }

        private void AddSectionTitle(string text)
        {
            var row = UiSkin.AddFixedRow(_drawerBody, text, 26f, 0f);
            Text l = _skin.Label(row, text, 14, UiSkin.Brass, TextAnchor.MiddleLeft, true, false);
            UiSkin.SetFlex(l, 1f, 0f, 0f);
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

        private void Add3DItemGrid(GameObject[] pool, string[] names, string prefix, int activeIdx, Action<int> onPick)
        {
            if (_previewStudio == null) _previewStudio = new ItemPreviewStudio();
            int total = (pool?.Length ?? 0) + 1; // 0 = None / Empty
            const int perRow = 3;
            Material mat = hero.GetSharedHeroMaterial();
            Texture2D pal = hero.GetActivePalette();
            Color wepTint = _recipe.weaponTintIndex > 0 ? HeroWorkshopData.ColorValues[_recipe.weaponTintIndex] : Color.white;

            for (int r = 0; r < total; r += perRow)
            {
                var row = UiSkin.AddFixedRow(_drawerBody, $"{prefix}_row_{r}", 104f, 8f);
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
                    string label = idx == 0 ? (prefix == "wep" ? "空手" : "无盾")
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
                            Material ovMat = prefix == "wep" ? hero.GetWeaponMaterial(idx) : hero.GetShieldMaterial(idx);
                            string key = $"{iconPrefix}_{idx}_{_recipe.paletteIndex}_{_recipe.weaponTintIndex}";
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
                        Text empty = _skin.Label(card, "∅", 28, UiSkin.Muted, TextAnchor.MiddleCenter, false, false);
                        UiSkin.SetOffsets(empty.rectTransform, 4f, 22f, 4f, 4f);
                    }

                    Text cap = _skin.Label(card, label, 13, selected ? UiSkin.BrassBright : UiSkin.Parchment, TextAnchor.MiddleCenter, selected, false);
                    cap.rectTransform.anchorMin = new Vector2(0f, 0f);
                    cap.rectTransform.anchorMax = new Vector2(1f, 0f);
                    cap.rectTransform.pivot = new Vector2(0.5f, 0f);
                    cap.rectTransform.anchoredPosition = new Vector2(0f, 2f);
                    cap.rectTransform.sizeDelta = new Vector2(-4f, 20f);
                }
            }
        }

        private void AddMotionControls()
        {
            AddSectionTitle("动作工坊 · 当前装备");
            AddActionRow("待机 / 重击", "idle", "heavy");
            AddActionRow("行走 / 奔跑", "walk", "dash");
            if (_recipe.weaponIndex == 1 || _recipe.weaponIndex == 5 || _recipe.weaponIndex == 6)
            {
                AddActionRow("左击 / 右击", "left", "right");
                AddActionRow("上击 / 下击", "up", "down");
            }
            if (_recipe.weaponIndex != 0) AddActionRow("格挡 / 受击", "guard_up", "hit_right");
            AddActionRow("出招 / 倒地", "right", "fall");
            AddSectionTitle("骑乘姿势 · 仅骑手");
            AddActionRow("驻马 / 缓行", "ride_idle", "ride_walk");
            AddActionRow("快步 / 疾驰", "ride_trot", "ride_gallop");
            AddActionRow("马上攻击 / 回到步战", "mounted_attack", "idle");
            AddSectionTitle("播放控制 · 暂停后可逐步查看");
            AddActionRow("暂停 / 继续", "pause", "resume");
            AddActionRow("前进 1/30 秒 / 重播", "step", "replay");
            float[] rates = { .25f, .5f, .75f, 1f };
            AddChoice("播放速度", rates.Length, () => Mathf.Max(0, Array.IndexOf(rates, hero.PreviewRate)),
                i => hero.SetPreviewRate(rates[i]), i => $"{rates[i]:0.##} 倍");
            AddChoice("姿态 IK", 2, () => _recipe.disablePoseIK ? 0 : 1,
                i => _recipe.disablePoseIK = i == 0, i => i == 0 ? "关" : "开");
            int weapon = _recipe.weaponIndex;
            if (weapon > 0)
                AddChoice("握点偏移", 17, () => 8 + _recipe.gripMillimeters[weapon] / 5,
                    i => _recipe.gripMillimeters[weapon] = (i - 8) * 5, i => $"{(i-8)*5:+0;-0;0} mm");
            AddSectionTitle("动作库对照 · 保留当前装备");
            AddActionRow("剑盾待机 / 剑盾防守", "shield_ready", "shield_guard");
            AddActionRow("大剑挥斩 / 战斧横扫", "blade_slash", "heavy_right");
            AddActionRow("长枪原步 / 突刺", "pike_drill", "spear_stab");
            AddActionRow("徒手待机 / 拳击", "unarmed_idle", "unarmed_attack");
            AddActionRow("拉弓 / 放箭", "bow_draw", "bow_fire");
        }

        private string _lastMotion = "idle";

        private void PreviewCommand(string command)
        {
            if (!hero) return;
            switch (command)
            {
                case "pause": hero.SetPreviewRate(0); return;
                case "resume": hero.SetPreviewRate(hero.PreviewRate); return;
                case "step": hero.StepPreview(); return;
                case "replay": command = _lastMotion; break;
            }
            _lastMotion = command;
            hero.PlayPreview(command);
        }

        private void AddActionRow(string label, string stateA, string stateB)
        {
            var row = UiSkin.AddFixedRow(_drawerBody, label, 40f, 6f);
            string[] parts = label.Split('/');
            string aTxt = parts.Length > 0 ? parts[0].Trim() : stateA;
            string bTxt = parts.Length > 1 ? parts[1].Trim() : stateB;
            Button ba = _skin.Btn(row, aTxt, UiSkin.LacquerCard, () => PreviewCommand(stateA), 14, UiSkin.BrassBright, UiSkin.BrassDim);
            UiSkin.SetFlex(ba, 1f, 0f, 0f);
            Button bb = _skin.Btn(row, bTxt, UiSkin.LacquerCard, () => PreviewCommand(stateB), 14, UiSkin.Parchment, UiSkin.BrassDim);
            UiSkin.SetFlex(bb, 1f, 0f, 0f);
        }

        private void AddNameInput(string label, string initial, Action<string> onChanged)
        {
            var row = UiSkin.AddFixedRow(_drawerBody, label, 44f, 6f);
            Text l = _skin.Label(row, label, 15, UiSkin.Brass, TextAnchor.MiddleLeft, true, false);
            UiSkin.SetFlex(l, 0f, 82f, 82f);

            var fieldGo = _skin.Box(row, "NameInput", UiSkin.LacquerCard, UiSkin.BrassDim, 1.2f, true);
            UiSkin.SetFlex(fieldGo.parent, 1f, 0f, 0f);

            var textGo = new GameObject("Text");
            textGo.transform.SetParent(fieldGo, false);
            var t = textGo.AddComponent<Text>();
            t.font = _skin.Font;
            t.fontSize = 16;
            t.color = UiSkin.Parchment;
            t.alignment = TextAnchor.MiddleLeft;
            t.supportRichText = false;
            UiSkin.Stretch(t.rectTransform, 10f, 2f);

            var phGo = new GameObject("Placeholder");
            phGo.transform.SetParent(fieldGo, false);
            var ph = phGo.AddComponent<Text>();
            ph.font = _skin.Font;
            ph.fontSize = 15;
            ph.color = new Color(UiSkin.Muted.r, UiSkin.Muted.g, UiSkin.Muted.b, 0.55f);
            ph.alignment = TextAnchor.MiddleLeft;
            ph.text = "输入主将名号";
            UiSkin.Stretch(ph.rectTransform, 10f, 2f);

            var input = fieldGo.gameObject.AddComponent<InputField>();
            input.textComponent = t;
            input.placeholder = ph;
            input.characterLimit = 10;
            input.text = initial;
            input.onValueChanged.AddListener(v => onChanged?.Invoke(v));
        }

        private void AddChoice(string label, int count, Func<int> getter, Action<int> setter, Func<int, string> fmt)
        {
            if (count <= 0) count = 1;
            var row = UiSkin.AddFixedRow(_drawerBody, label, 44f, 6f);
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
            UiSkin.SetFlex(prev, 0f, 44f, 44f);
            Button mid = _skin.Btn(row, $"{fmt(getter())}  ({((getter() % count) + count) % count + 1}/{count})", UiSkin.LacquerCard, () => Step(1), 14);
            UiSkin.SetFlex(mid, 1f, 0f, 0f);
            valText = mid.GetComponentInChildren<Text>();
            Button nextB = _skin.Btn(row, "›", UiSkin.Slate, () => Step(1), 22);
            UiSkin.SetFlex(nextB, 0f, 44f, 44f);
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

        private void ApplyNow()
        {
            if (hero != null) hero.Apply(_recipe);
        }

        private void RandomizeAppearanceOnly()
        {
            if (hero == null) return;
            hero.EnsureIndexed();
            var g = UnityEngine.Random.Range(0, 2);
            _recipe.gender = g;
            _recipe.headIndex = UnityEngine.Random.Range(0, Mathf.Max(1, hero.CountHeads(g)));
            _recipe.eyebrowIndex = UnityEngine.Random.Range(0, Mathf.Max(1, hero.CountEyebrows(g)));
            _recipe.hairIndex = UnityEngine.Random.Range(1, Mathf.Max(2, hero.CountHair));
            _recipe.beardIndex = g == 0 ? UnityEngine.Random.Range(0, Mathf.Max(1, hero.CountBeards)) : 0;
            _recipe.heightScale = UnityEngine.Random.Range(0.92f, 1.12f);
            _recipe.widthScale = UnityEngine.Random.Range(0.92f, 1.14f);
            _recipe.paletteIndex = UnityEngine.Random.Range(0, Mathf.Max(1, hero.CountPalettes));
            if (_newGameMode) StripGearForCreator(_recipe);
            ApplyNow();
            RebuildTab();
            ShowToast("已随机生成一套主角容貌与体型");
        }

        private void RandomizeRecipe()
        {
            if (hero == null) return;
            hero.EnsureIndexed();
            var g = UnityEngine.Random.Range(0, 2);
            _recipe.gender = g;
            _recipe.headIndex = UnityEngine.Random.Range(0, Mathf.Max(1, hero.CountHeads(g)));
            _recipe.hairIndex = UnityEngine.Random.Range(1, Mathf.Max(2, hero.CountHair));
            _recipe.beardIndex = g == 0 ? UnityEngine.Random.Range(0, Mathf.Max(1, hero.CountBeards)) : 0;
            _recipe.helmetIndex = UnityEngine.Random.Range(0, Mathf.Max(1, hero.CountHelmets));
            _recipe.torsoIndex = UnityEngine.Random.Range(0, Mathf.Max(1, hero.CountTorso(g)));
            _recipe.shoulderIndex = UnityEngine.Random.Range(0, Mathf.Max(1, hero.CountShoulders));
            _recipe.armUpperIndex = UnityEngine.Random.Range(0, Mathf.Max(1, hero.CountArmUpper(g)));
            _recipe.armLowerIndex = UnityEngine.Random.Range(0, Mathf.Max(1, hero.CountArmLower(g)));
            _recipe.hipsIndex = UnityEngine.Random.Range(0, Mathf.Max(1, hero.CountHips(g)));
            _recipe.legIndex = UnityEngine.Random.Range(0, Mathf.Max(1, hero.CountLegs(g)));
            _recipe.backIndex = UnityEngine.Random.Range(0, Mathf.Max(1, hero.CountBack));
            _recipe.weaponIndex = UnityEngine.Random.Range(1, Mathf.Max(2, hero.CountWeapons));
            _recipe.shieldIndex = UnityEngine.Random.Range(0, Mathf.Max(1, hero.CountShields));
            _recipe.paletteIndex = UnityEngine.Random.Range(0, Mathf.Max(1, hero.CountPalettes));
            ApplyNow();
            RebuildTab();
            ShowToast("已随机生成一套主将搭配");
        }

        private void ResetRecipe()
        {
            _recipe = new ModularHeroRecipe();
            if (_newGameMode) StripGearForCreator(_recipe);
            ApplyNow();
            RebuildTab();
            SetFocus(_newGameMode ? 1.50f : 1.00f, _newGameMode ? 1.85f : 3.55f);
            _targetYaw = 180f;
            ShowToast(_newGameMode ? "已恢复默认素体容貌" : "已恢复默认搭配");
        }

        private void ShowToast(string msg)
        {
            if (_toast == null) return;
            _toast.text = msg;
            _toastTimer = 2.6f;
        }
    }
}
