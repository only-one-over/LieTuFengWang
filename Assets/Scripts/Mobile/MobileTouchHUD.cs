using System;
using System.Collections.Generic;
using RiverMarch.Battle;
using RiverMarch.Campaign;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace RiverMarch.Mobile
{
    public enum ArmyOrder
    {
        Charge,
        Follow,
        Hold
    }

    public enum OverviewCombatMode
    {
        Manual = 0,       // 1 手动战斗：主角原地不动，士兵遵循主角操作
        HeroDelegate = 1, // 2 委派战斗：主角AI操作，士兵仍遵循主角操作
        FullAuto = 2      // 3 自动战斗：主角与士兵均由AI操作
    }

    /// <summary>
    /// Crisp Three Kingdoms Mobile Touch HUD (SafeArea aware, dynamic OS CJK font, anti-aliased circular controls):
    /// - Top-Left: General Name, HP bar, Stamina bar, Kill count
    /// - Top-Center: Ally vs Enemy live army strength bar + active Army Order
    /// - Top-Right: Live FPS + Switch General (Tab) + Quality Tier (O)
    /// - Bottom-Left: Tactile circular Virtual Joystick + Charge / Follow / Hold order pills
    /// - Bottom-Right: Circular Attack (tap combo / hold heavy), Guard (hold), Dash buttons
    /// - Works seamlessly on Mobile Touch AND PC/Emulator (WASD, Mouse Left Attack, Mouse Right Orbit, Q/E Turn, K Guard, Shift Dash)
    /// </summary>
    public sealed class MobileTouchHUD : MonoBehaviour
    {
        public Vector2 MoveVector { get; private set; }
        public Vector2 LookDelta { get; private set; }
        public bool IsGuarding { get; private set; }
        public bool IsChargingAttack { get; private set; }
        public float AttackCharge01 => IsChargingAttack ? Mathf.Clamp01(_attackHoldTime / 0.55f) : 0f;

        public event Action<float> OnAttackReleased;
        public event Action OnDashPressed;
        public event Action<ArmyOrder> OnOrderIssued;
        public event Action OnSwitchGeneral;
        public event Action OnCycleQuality;
        public event Action OnNextWave;
        public event Action OnRestartBattle;
        public event Action OnToggleMute;
        public event Action OnOpenAudioSettings;
        public event Action OnRetreatPressed;
        public event Action OnReturnToCampaign;
        public event Action OnToggleOverview;
        public event Action OnCycleGroup;
        public event Action OnCycleFormation;
        public event Action OnRallyPressed;
        public event Action OnToggleSiegeFocus;
        public event Action OnToggleMount;
        public event Action OnCycleAutoMode;
        public event Action OnCycleBattleSpeed;
        public event Action<float> OnZoomOverview;
        public event Action OnFocusOverview;
        public event Action OnToggleDrawMode;
        public event Action<SquadDivision> OnSelectDivision;
        public event Action<FormationShape> OnSelectFormation;
        public event Action<Branch, SquadDivision> OnReassignBranchToDivision;
        public event Action OnAutoAssignDivisions;

        public Canvas HudCanvas => _canvas;
        public RectTransform SafeArea => _safeRt;
        public RectTransform WorldOverlayLayer => _worldOverlayLayer;
        public Font UiFont => _uiFont;
        public Sprite WhiteSprite => _whiteSprite;
        public bool ExternalOverlayOpen { get; set; }
        public bool IsOverlayOpen => (_victoryPanel != null && _victoryPanel.activeSelf) || ExternalOverlayOpen;
        public bool IsLookZoneActive => _lookZoneGo != null && _lookZoneGo.activeSelf;
        public float HurtFlashAlpha => _hurtAlpha;
        public bool IsFormationPickerOpen => _formationPickerGo != null && _formationPickerGo.activeSelf;
        public bool IsDivisionEditorOpen => _divisionEditorGo != null && _divisionEditorGo.activeSelf;

        private Canvas _canvas;
        private RectTransform _safeRt;
        private RectTransform _worldOverlayLayer;
        private Font _uiFont;
        private GameObject _lookZoneGo;
        private GameObject _pcHintGo;

        private RectTransform _joyBg;
        private RectTransform _joyKnob;
        private RectTransform _atkBtnRt;
        private Image _atkBtnImg;
        private Image _chargeRing;
        private int _displayedKills = -1;
        private string _bossName;
        private static readonly Color Lacquer = new(0.078f, 0.068f, 0.060f, 0.86f);
        private static readonly Color Brass = new(0.79f, 0.64f, 0.36f, 0.90f);
        private static readonly Color Strike = new(0.48f, 0.14f, 0.10f, 0.88f);
        private Text _atkSubText;
        private Image _grdBtnImg;

        private Text _heroNameText;
        private Text _killText;
        private Image _hpFill;
        private Image _staminaFill;

        private Image _allyBarFill;
        private Text _armyCountText;
        private Text _fpsText;
        private Text _qualityBtnText;
        private Text _muteBtnText;
        private Image _muteBtnImg;
        private GameObject _victoryPanel;
        private Image _victoryBorderImg;
        private Text _victoryTitle;
        private Text _victorySub;
        private GameObject _victoryNextBtnGo;
        private RectTransform _victoryRestartBtnRt;
        private Text _victoryRestartBtnText;
        private bool _isDefeatPanel;
        private bool _campaignMode;
        private string _campaignHeader = "";
        private GameObject _retreatBtnGo;
        private Text _groupBtnText;
        private Text _formBtnText;
        private Text _overviewBtnText;
        private Image _overviewBtnImg;
        private GameObject _siegeBarGo;
        private Text _siegeBarText;
        private Button _siegeFocusBtn;
        private Text _mountBtnText;
        private GameObject _mountBtnGo;
        private GameObject _dashBtnGo;

        private GameObject _overviewCtrlRoot;
        private Image _autoModeBtnImg;
        private Image _autoModeBorderImg;
        private Text _autoModeTitleText;
        private Text _autoModeSubText;
        private Image _speedBtnImg;
        private Image _speedBorderImg;
        private Text _speedTitleText;
        private Text _speedSubText;
        private Image _drawModeBtnImg;
        private Image _drawModeBorderImg;
        private Text _drawModeTitleText;
        private Text _drawModeSubText;
        private GameObject _spectateBannerGo;
        private Text _spectateBannerText;
        private GameObject[] _divBtnGos;
        private Image[] _divBtnBorders;
        private Image[] _divBtnFills;
        private Text[] _divBtnTexts;
        private GameObject _formationPickerGo;
        private Image[] _formCardBorders;
        private Image[] _formCardFills;
        private GameObject _divisionEditorGo;
        private bool _overviewActive;
        private bool _heroFallen;
        private FormationShape _currentFormationShape = FormationShape.Line;

        private Image _hurtVignette;
        private float _hurtAlpha;
        private GameObject _bossBarGo;
        private Text _bossNameText;
        private Image _bossHpFill;
        private CanvasGroup _bannerGroup;
        private Text _bannerText;
        private float _bannerTimer;
        private float _bannerDuration;
        private GameObject _comboGo;
        private RectTransform _comboRt;
        private Text _comboText;
        private float _comboPop;
        private int _lastCombo;

        private const int RadarSize = 64;
        private const float RadarWorldRange = 46f;
        private Texture2D _radarTex;
        private Color32[] _radarBasePixels;
        private Color32[] _radarPixels;

        private bool _simEnabled;
        private Vector2 _simMove;
        private bool _simGuard;

        private Image[] _orderPillBorders;
        private Vector2 _joyInput;
        private Vector2 _pendingTouchLook;
        private float _attackHoldTime;
        private bool _touchGuarding;
        private float _fpsSmooth = 60f;
        private float _fpsTimer;

        private Sprite _circleSprite;
        private Sprite _ringSprite;
        private Sprite _pillSprite;
        private Sprite _whiteSprite;

        private bool _hudBuilt;

        private void Awake()
        {
            BuildHudIfNeeded();
        }

        public void BuildHudIfNeeded()
        {
            if (_hudBuilt) return;
            _hudBuilt = true;
            EnsureEventSystem();
            CreateProceduralSprites();
            BuildHud();
        }

        private void Update()
        {
            float udt = Time.unscaledDeltaTime;
            bool overlayOpen = IsOverlayOpen;

            if (_simEnabled)
            {
                MoveVector = _simMove.sqrMagnitude > 1f ? _simMove.normalized : _simMove;
                LookDelta = _pendingTouchLook;
                _pendingTouchLook = Vector2.zero;
                IsGuarding = _simGuard;
            }
            else
            {
                Vector2 kbMove = Vector2.zero;
                bool kbGuard = false;
                var kb = Keyboard.current;
                if (kb != null)
                {
                    if (kb.wKey.isPressed || kb.upArrowKey.isPressed) kbMove.y += 1f;
                    if (kb.sKey.isPressed || kb.downArrowKey.isPressed) kbMove.y -= 1f;
                    if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) kbMove.x += 1f;
                    if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) kbMove.x -= 1f;

                    if (kb.qKey.isPressed) _pendingTouchLook.x -= 120f * udt;
                    if (kb.eKey.isPressed) _pendingTouchLook.x += 120f * udt;

                    if (!overlayOpen)
                    {
                        if (kb.jKey.wasPressedThisFrame || kb.spaceKey.wasPressedThisFrame)
                        {
                            OnAttackReleased?.Invoke(0.15f);
                        }
                        if (kb.fKey.wasPressedThisFrame || kb.lKey.wasPressedThisFrame)
                        {
                            OnAttackReleased?.Invoke(1.0f);
                        }
                        if (kb.leftShiftKey.wasPressedThisFrame)
                        {
                            OnDashPressed?.Invoke();
                        }
                        kbGuard = kb.kKey.isPressed;
                    }

                    if (kb.digit1Key.wasPressedThisFrame) IssueOrder(ArmyOrder.Charge);
                    if (kb.digit2Key.wasPressedThisFrame) IssueOrder(ArmyOrder.Follow);
                    if (kb.digit3Key.wasPressedThisFrame) IssueOrder(ArmyOrder.Hold);
                    if (kb.tabKey.wasPressedThisFrame && !overlayOpen) OnSwitchGeneral?.Invoke();
                    if (kb.hKey.wasPressedThisFrame && !overlayOpen) OnToggleMount?.Invoke();
                    if (kb.oKey.wasPressedThisFrame) OnCycleQuality?.Invoke();
                    if (kb.mKey.wasPressedThisFrame) OnToggleMute?.Invoke();
                    if (overlayOpen && (kb.rKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame))
                    {
                        if (_campaignMode) OnReturnToCampaign?.Invoke();
                        else if (_isDefeatPanel) OnRestartBattle?.Invoke();
                        else OnNextWave?.Invoke();
                    }
                }

                Vector2 combined = _joyInput.sqrMagnitude > 0.001f ? _joyInput : kbMove;
                MoveVector = overlayOpen ? Vector2.zero : (combined.sqrMagnitude > 1f ? combined.normalized : combined);

                // Mouse desktop controls (Left click attacks when not hovering UI; Right drag orbits camera)
                Vector2 look = Vector2.zero;
                var mouse = Mouse.current;
                if (mouse != null && !overlayOpen)
                {
                    if (mouse.rightButton.isPressed)
                    {
                        look += mouse.delta.ReadValue() * 0.24f;
                    }
                    bool overUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
                    if (!overUi && mouse.leftButton.wasPressedThisFrame)
                    {
                        OnAttackReleased?.Invoke(0.15f);
                    }
                }

                LookDelta = look + _pendingTouchLook;
                _pendingTouchLook = Vector2.zero;

                IsGuarding = !overlayOpen && (_touchGuarding || kbGuard);
            }

            if (_grdBtnImg != null)
            {
                _grdBtnImg.color = IsGuarding
                    ? new Color(0.24f, 0.68f, 0.72f, 0.96f)
                    : new Color(0.09f, 0.23f, 0.26f, 0.84f);
            }

            if (IsChargingAttack && !overlayOpen)
            {
                _attackHoldTime += udt;
                float c = AttackCharge01;
                if (_atkBtnRt != null)
                {
                    float s = 1f + c * 0.045f;
                    _atkBtnRt.localScale = new Vector3(s, s, 1f);
                }
                if (_atkBtnImg != null)
                {
                    _atkBtnImg.color = Color.Lerp(
                        Strike,
                        new Color(0.95f, 0.56f, 0.14f, 0.98f),
                        c);
                }
            }
            else
            {
                if (_atkBtnRt != null) _atkBtnRt.localScale = Vector3.one;
                if (_atkBtnImg != null) _atkBtnImg.color = Strike;
            }

            if (_chargeRing != null)
                _chargeRing.fillAmount = Mathf.Clamp01(AttackCharge01 / 0.45f);

            // Hurt vignette decay (WCAG-safe, clamped <= 0.28)
            if (_hurtVignette != null && _hurtAlpha > 0.001f)
            {
                _hurtAlpha = Mathf.Max(0f, _hurtAlpha - udt * 0.68f);
                _hurtVignette.color = new Color(0.84f, 0.08f, 0.06f, _hurtAlpha);
            }

            // Cinematic toast banner fade
            if (_bannerGroup != null && _bannerTimer > 0f)
            {
                _bannerTimer = Mathf.Max(0f, _bannerTimer - udt);
                float elapsed = _bannerDuration - _bannerTimer;
                float fadeIn = Mathf.Clamp01(elapsed / 0.22f);
                float fadeOut = Mathf.Clamp01(_bannerTimer / 0.45f);
                _bannerGroup.alpha = Mathf.Min(fadeIn, fadeOut);
                if (_bannerTimer <= 0f)
                {
                    _bannerGroup.gameObject.SetActive(false);
                }
            }

            // Combo counter pop animation
            if (_comboRt != null && _comboPop > 0f)
            {
                _comboPop = Mathf.Max(0f, _comboPop - udt * 4.5f);
                float s = 1f + _comboPop * 0.15f;
                _comboRt.localScale = new Vector3(s, s, 1f);
            }

            if (udt > 0.0005f)
            {
                _fpsSmooth = Mathf.Lerp(_fpsSmooth, 1f / udt, 0.12f);
            }
            _fpsTimer += udt;
            if (_fpsTimer >= 0.25f && _fpsText != null)
            {
                _fpsTimer = 0f;
                _fpsText.text = $"{Mathf.RoundToInt(_fpsSmooth)} FPS";
            }
        }

        private void OnDestroy()
        {
            if (_radarTex != null)
            {
                if (Application.isPlaying) Destroy(_radarTex);
                else DestroyImmediate(_radarTex);
                _radarTex = null;
            }
        }

        public void SetSimulatedInput(bool enabled, Vector2 move, bool guard)
        {
            _simEnabled = enabled;
            _simMove = move;
            _simGuard = guard;
            if (enabled)
            {
                MoveVector = move.sqrMagnitude > 1f ? move.normalized : move;
                IsGuarding = guard;
            }
            else
            {
                MoveVector = Vector2.zero;
                IsGuarding = false;
            }
        }

        public void TriggerSimulatedAttack(float charge01) => OnAttackReleased?.Invoke(charge01);
        public void TriggerSimulatedDash() => OnDashPressed?.Invoke();
        public void TriggerSimulatedOrder(ArmyOrder order) => IssueOrder(order);

        private void IssueOrder(ArmyOrder order)
        {
            HighlightOrder(order);
            OnOrderIssued?.Invoke(order);
        }

        public void SetHeroInfo(string generalName, float hp01, float stamina01, int kills)
        {
            if (_heroNameText != null) _heroNameText.text = generalName;
            if (_hpFill != null) _hpFill.fillAmount = Mathf.Clamp01(hp01);
            if (_staminaFill != null) _staminaFill.fillAmount = Mathf.Clamp01(stamina01);
            if (_killText != null && _displayedKills != kills)
            {
                _displayedKills = kills;
                _killText.text = $"斩敌  {kills}";
            }
        }

        public void SetArmyCounts(int alliesAlive, int enemiesAlive, ArmyOrder order, int wave = 1)
        {
            int total = Mathf.Max(1, alliesAlive + enemiesAlive);
            if (_allyBarFill != null) _allyBarFill.fillAmount = (float)alliesAlive / total;
            string mid = _campaignMode && !string.IsNullOrEmpty(_campaignHeader) ? _campaignHeader : $"第 {wave} 波";
            if (_armyCountText != null) _armyCountText.text = $"<color=#83E0CB>我军  {alliesAlive}</color>    {mid}    <color=#FF9980>敌军  {enemiesAlive}</color>";
            HighlightOrder(order);
        }

        public void SetCampaignMode(bool active, string headerTitle = "")
        {
            _campaignMode = active;
            _campaignHeader = headerTitle ?? "";
            if (_retreatBtnGo != null) _retreatBtnGo.SetActive(active);
        }

        public void SetTacticalState(CommandGroup group, FormationShape shape, int count, string customGroupLabel = null)
        {
            _currentFormationShape = shape;
            string groupLabel = string.IsNullOrEmpty(customGroupLabel)
                ? CampaignCatalog.CommandGroupName(group)
                : customGroupLabel;
            if (_groupBtnText != null) _groupBtnText.text = $"{groupLabel}({count})";
            if (_formBtnText != null) _formBtnText.text = CampaignCatalog.FormationName(shape);
            RefreshFormationPickerHighlight();
        }

        public void SetDivisionCounts(int[] counts, SquadDivision selected)
        {
            if (_divBtnGos == null || counts == null) return;
            for (int i = 0; i < _divBtnGos.Length && i < counts.Length; i++)
            {
                if (_divBtnGos[i] == null) continue;
                bool show = i == 0 || counts[i] > 0;
                if (_divBtnGos[i].activeSelf != show) _divBtnGos[i].SetActive(show);
                if (!show) continue;
                bool active = i == (int)selected;
                if (_divBtnTexts != null && _divBtnTexts[i] != null)
                    _divBtnTexts[i].text = $"{CampaignCatalog.DivisionName((SquadDivision)i)} {counts[i]}";
                if (_divBtnBorders != null && _divBtnBorders[i] != null)
                    _divBtnBorders[i].color = active
                        ? new Color(1.00f, 0.84f, 0.36f, 0.98f)
                        : new Color(0.55f, 0.48f, 0.36f, 0.62f);
                if (_divBtnFills != null && _divBtnFills[i] != null)
                    _divBtnFills[i].color = active
                        ? new Color(0.42f, 0.28f, 0.10f, 0.94f)
                        : Lacquer;
            }
        }

        public void ToggleFormationPicker()
        {
            if (_formationPickerGo == null) return;
            bool next = !_formationPickerGo.activeSelf;
            if (next && _divisionEditorGo != null) _divisionEditorGo.SetActive(false);
            _formationPickerGo.SetActive(next);
            if (next) RefreshFormationPickerHighlight();
        }

        public void ToggleDivisionEditor()
        {
            if (_divisionEditorGo == null) return;
            bool next = !_divisionEditorGo.activeSelf;
            if (next && _formationPickerGo != null) _formationPickerGo.SetActive(false);
            _divisionEditorGo.SetActive(next);
        }

        public void CloseTacticalPopups()
        {
            if (_formationPickerGo != null) _formationPickerGo.SetActive(false);
            if (_divisionEditorGo != null) _divisionEditorGo.SetActive(false);
        }

        private void RefreshFormationPickerHighlight()
        {
            if (_formCardBorders == null || _formCardFills == null) return;
            int activeIdx = (int)_currentFormationShape;
            for (int i = 0; i < _formCardBorders.Length; i++)
            {
                bool active = i == activeIdx;
                if (_formCardBorders[i] != null)
                    _formCardBorders[i].color = active
                        ? new Color(1.00f, 0.84f, 0.36f, 0.98f)
                        : new Color(0.58f, 0.48f, 0.32f, 0.65f);
                if (_formCardFills[i] != null)
                    _formCardFills[i].color = active
                        ? new Color(0.34f, 0.22f, 0.09f, 0.95f)
                        : new Color(0.11f, 0.095f, 0.085f, 0.92f);
            }
        }

        public void SetMountedState(bool mounted, bool allowed, float energy01)
        {
            if (_mountBtnGo != null) _mountBtnGo.SetActive(allowed);
            if (_mountBtnText != null) _mountBtnText.text = mounted ? $"下马\n<size=11>{Mathf.RoundToInt(energy01 * 100f)}%</size>" : "上马";
        }

        public void RebuildRadarBackground()
        {
            if (_radarTex == null || _radarBasePixels == null) return;
            FillRadarBasePixels();
            Array.Copy(_radarBasePixels, _radarPixels, _radarBasePixels.Length);
            _radarTex.SetPixels32(_radarPixels);
            _radarTex.Apply(false, false);
        }

        public void SetOverviewActive(bool active)
        {
            _overviewActive = active;
            if (_overviewBtnText != null) _overviewBtnText.text = _heroFallen ? "观战" : (active ? "返回" : "俯瞰");
            if (_overviewBtnImg != null) _overviewBtnImg.color = active
                ? (_heroFallen ? new Color(0.56f, 0.22f, 0.14f, 0.96f) : new Color(0.62f, 0.44f, 0.14f, 0.96f))
                : Lacquer;
            bool showCombat = !active && !_heroFallen;
            if (_lookZoneGo != null) _lookZoneGo.SetActive(showCombat);
            if (_joyBg != null) _joyBg.gameObject.SetActive(showCombat);
            if (_atkBtnRt != null) _atkBtnRt.gameObject.SetActive(showCombat);
            if (_grdBtnImg != null) _grdBtnImg.gameObject.SetActive(showCombat);
            if (_dashBtnGo != null) _dashBtnGo.SetActive(showCombat);
            if (_mountBtnGo != null) _mountBtnGo.SetActive(showCombat);
            if (_overviewCtrlRoot != null) _overviewCtrlRoot.SetActive(active);
            if (_spectateBannerGo != null) _spectateBannerGo.SetActive(active && _heroFallen);
            if (_pcHintGo != null) _pcHintGo.SetActive(!active && !Application.isMobilePlatform && Keyboard.current != null);
            if (!active) CloseTacticalPopups();
            if (active) ClearHurtFlash();
        }

        public void SetRetreatVisible(bool visible)
        {
            if (_retreatBtnGo != null) _retreatBtnGo.SetActive(visible);
        }

        public void SetOverviewControlState(OverviewCombatMode mode, float speedScale, bool heroFallen, bool drawMode = false)
        {
            _heroFallen = heroFallen;
            if (_overviewBtnText != null) _overviewBtnText.text = heroFallen ? "观战" : (_overviewActive ? "返回" : "俯瞰");
            if (_overviewBtnImg != null && _overviewActive)
                _overviewBtnImg.color = heroFallen ? new Color(0.56f, 0.22f, 0.14f, 0.96f) : new Color(0.62f, 0.44f, 0.14f, 0.96f);

            if (_drawModeTitleText != null && _drawModeSubText != null && _drawModeBtnImg != null && _drawModeBorderImg != null)
            {
                if (drawMode)
                {
                    _drawModeTitleText.text = "画阵";
                    _drawModeSubText.text = "拖地拉线";
                    _drawModeBtnImg.color = new Color(0.46f, 0.28f, 0.10f, 0.95f);
                    _drawModeBorderImg.color = new Color(1.00f, 0.84f, 0.38f, 0.98f);
                }
                else
                {
                    _drawModeTitleText.text = "移镜";
                    _drawModeSubText.text = "拖屏视野";
                    _drawModeBtnImg.color = new Color(0.11f, 0.24f, 0.30f, 0.94f);
                    _drawModeBorderImg.color = new Color(0.50f, 0.86f, 0.92f, 0.92f);
                }
            }

            if (_autoModeTitleText != null && _autoModeSubText != null && _autoModeBtnImg != null && _autoModeBorderImg != null)
            {
                switch (mode)
                {
                    case OverviewCombatMode.Manual:
                        _autoModeTitleText.text = "手动战斗";
                        _autoModeSubText.text = heroFallen ? "手操余部" : "主将不动·手操士兵";
                        _autoModeBtnImg.color = Lacquer;
                        _autoModeBorderImg.color = new Color(0.68f, 0.56f, 0.34f, 0.85f);
                        break;
                    case OverviewCombatMode.HeroDelegate:
                        _autoModeTitleText.text = "委派战斗";
                        _autoModeSubText.text = "主将AI·手操士兵";
                        _autoModeBtnImg.color = new Color(0.11f, 0.30f, 0.36f, 0.94f);
                        _autoModeBorderImg.color = new Color(0.48f, 0.88f, 0.94f, 0.96f);
                        break;
                    default:
                        _autoModeTitleText.text = "自动战斗";
                        _autoModeSubText.text = heroFallen ? "余部AI自动作战" : "主将+全军AI作战";
                        _autoModeBtnImg.color = new Color(0.52f, 0.22f, 0.10f, 0.95f);
                        _autoModeBorderImg.color = new Color(1.00f, 0.82f, 0.36f, 0.98f);
                        break;
                }
            }

            if (_speedTitleText != null && _speedSubText != null && _speedBtnImg != null && _speedBorderImg != null)
            {
                if (speedScale <= 0.5f)
                {
                    _speedTitleText.text = "0.3x";
                    _speedSubText.text = "战术慢镜";
                    _speedBtnImg.color = new Color(0.12f, 0.20f, 0.32f, 0.94f);
                    _speedBorderImg.color = new Color(0.56f, 0.78f, 0.98f, 0.92f);
                }
                else if (speedScale <= 1.25f)
                {
                    _speedTitleText.text = "1x";
                    _speedSubText.text = "正常倍速";
                    _speedBtnImg.color = Lacquer;
                    _speedBorderImg.color = Brass;
                }
                else if (speedScale <= 2.25f)
                {
                    _speedTitleText.text = "2x";
                    _speedSubText.text = "二倍加速";
                    _speedBtnImg.color = new Color(0.44f, 0.30f, 0.10f, 0.95f);
                    _speedBorderImg.color = new Color(1.00f, 0.84f, 0.38f, 0.96f);
                }
                else
                {
                    _speedTitleText.text = "3x";
                    _speedSubText.text = "三倍极速";
                    _speedBtnImg.color = new Color(0.54f, 0.16f, 0.12f, 0.95f);
                    _speedBorderImg.color = new Color(1.00f, 0.62f, 0.32f, 0.98f);
                }
            }

            if (_spectateBannerGo != null)
                _spectateBannerGo.SetActive(_overviewActive && heroFallen);
            if (_spectateBannerText != null && heroFallen)
                _spectateBannerText.text = "主将重伤 · 余部死战观战中（可调倍速或撤军）";
        }

        public void SetSiegeStatus(bool visible, string text, bool canSwitchCamp)
        {
            if (_siegeBarGo == null) return;
            _siegeBarGo.SetActive(visible);
            if (visible && _siegeBarText != null) _siegeBarText.text = text;
            if (_siegeFocusBtn != null) _siegeFocusBtn.gameObject.SetActive(visible && canSwitchCamp);
        }

        public void ShowCampaignOutcome(string title, string subtitle, bool victory, bool lab = false)
        {
            if (_victoryPanel == null) return;
            _isDefeatPanel = !victory;
            if (_victoryBorderImg != null) _victoryBorderImg.color = victory ? new Color(0.92f, 0.76f, 0.36f, 0.95f) : new Color(0.88f, 0.22f, 0.16f, 0.96f);
            _victoryTitle.color = victory ? new Color(0.98f, 0.84f, 0.44f) : new Color(0.98f, 0.38f, 0.30f);
            _victoryTitle.text = title;
            _victorySub.text = subtitle;
            if (_victoryNextBtnGo != null) _victoryNextBtnGo.SetActive(false);
            if (_victoryRestartBtnRt != null) _victoryRestartBtnRt.anchoredPosition = new Vector2(0f, 24f);
            if (_victoryRestartBtnText != null) _victoryRestartBtnText.text = lab ? "返回配兵" : "返回大地图";
            _victoryPanel.SetActive(true);
        }

        public void ShowVictory(int wave, int kills, int alliesAlive, int maxCombo = 0)
        {
            if (_victoryPanel == null) return;
            _isDefeatPanel = false;
            if (_victoryBorderImg != null) _victoryBorderImg.color = new Color(0.92f, 0.76f, 0.36f, 0.95f);
            _victoryTitle.color = new Color(0.98f, 0.84f, 0.44f);
            _victoryTitle.text = "大 获 全 胜";
            _victorySub.text = $"第 {wave} 波魏军已全数击溃\n斩敌 {kills} 人 · 最高连击 {maxCombo} · 存留我军 {alliesAlive} 人";
            if (_victoryNextBtnGo != null) _victoryNextBtnGo.SetActive(true);
            if (_victoryRestartBtnRt != null) _victoryRestartBtnRt.anchoredPosition = new Vector2(94f, 24f);
            if (_victoryRestartBtnText != null) _victoryRestartBtnText.text = "重开本局";
            _victoryPanel.SetActive(true);
        }

        public void ShowDefeat(int wave, int kills, int maxCombo)
        {
            if (_victoryPanel == null) return;
            _isDefeatPanel = true;
            if (_victoryBorderImg != null) _victoryBorderImg.color = new Color(0.88f, 0.22f, 0.16f, 0.96f);
            _victoryTitle.color = new Color(0.98f, 0.38f, 0.30f);
            _victoryTitle.text = "败 阵 退 场";
            _victorySub.text = $"止步于第 {wave} 波 · 力战而竭\n本局斩敌 {kills} 人 · 最高连击 {maxCombo}";
            if (_victoryNextBtnGo != null) _victoryNextBtnGo.SetActive(false);
            if (_victoryRestartBtnRt != null) _victoryRestartBtnRt.anchoredPosition = new Vector2(0f, 24f);
            if (_victoryRestartBtnText != null) _victoryRestartBtnText.text = "重整旗鼓 (R)";
            _victoryPanel.SetActive(true);
        }

        public void HideVictory()
        {
            if (_victoryPanel != null) _victoryPanel.SetActive(false);
        }

        public void SetQualityLabel(string label)
        {
            if (_qualityBtnText != null) _qualityBtnText.text = label;
        }

        public void SetMuteLabel(bool muted)
        {
            if (_muteBtnText != null) _muteBtnText.text = muted ? "静音" : "音效";
            if (_muteBtnImg != null) _muteBtnImg.color = muted ? Strike : Lacquer;
        }

        public void SetAttackSubtitle(string subtitle)
        {
            if (_atkSubText != null) _atkSubText.text = subtitle;
        }

        public void TriggerHurtFlash(float alpha)
        {
            if (_overviewActive) return;
            _hurtAlpha = Mathf.Clamp(Mathf.Max(_hurtAlpha, alpha), 0f, 0.28f);
            if (_hurtVignette != null)
            {
                _hurtVignette.color = new Color(0.84f, 0.08f, 0.06f, _hurtAlpha);
            }
        }

        public void ClearHurtFlash()
        {
            _hurtAlpha = 0f;
            if (_hurtVignette != null)
            {
                _hurtVignette.color = new Color(0.84f, 0.08f, 0.06f, 0f);
            }
        }

        public bool IsBossBarVisible => _bossBarGo != null && _bossBarGo.activeSelf;

        public void SetBossBar(bool visible, string title, float hp01)
        {
            if (_bossBarGo == null) return;
            if (_bossBarGo.activeSelf != visible) _bossBarGo.SetActive(visible);
            if (!visible) return;
            if (_bossName != title)
            {
                _bossName = title;
                _bossNameText.text = $"敌将  {title}";
            }
            if (_bossHpFill != null) _bossHpFill.fillAmount = Mathf.Clamp01(hp01);
        }

        public void ShowBanner(string message, float duration = 2.2f)
        {
            if (_bannerGroup == null || _bannerText == null) return;
            _bannerText.text = message;
            _bannerDuration = Mathf.Max(0.8f, duration);
            _bannerTimer = _bannerDuration;
            _bannerGroup.alpha = 0f;
            _bannerGroup.gameObject.SetActive(true);
        }

        public void SetCombo(int combo)
        {
            if (_comboGo == null || _comboText == null) return;
            bool show = combo >= 2;
            if (_comboGo.activeSelf != show) _comboGo.SetActive(show);
            if (show)
            {
                if (combo > _lastCombo) _comboPop = 1f;
                _comboText.text = $"{combo}\n连击";
                _comboText.color = combo >= 20
                    ? new Color(1f, 0.42f, 0.18f)
                    : (combo >= 10 ? new Color(1f, 0.72f, 0.22f) : new Color(0.99f, 0.89f, 0.52f));
            }
            _lastCombo = combo;
        }

        /// <summary>
        /// Updates the compact circular north-up tactical radar.
        /// Each Vector4 in dots is (worldX, worldZ, type, 0): 0=ally, 1=enemy infantry, 2=archer, 3=boss.
        /// </summary>
        public void UpdateRadar(Vector3 heroPos, Vector3 heroForward, List<Vector4> dots)
        {
            if (_radarTex == null || _radarBasePixels == null || _radarPixels == null) return;
            Array.Copy(_radarBasePixels, _radarPixels, _radarBasePixels.Length);

            float half = (RadarSize - 1) * 0.5f;
            float maxR = half - 2f;

            if (dots != null)
            {
                for (int i = 0; i < dots.Count; i++)
                {
                    Vector4 d = dots[i];
                    int px = Mathf.RoundToInt(half + (d.x / RadarWorldRange) * maxR);
                    int py = Mathf.RoundToInt(half + (d.y / RadarWorldRange) * maxR);
                    int kind = Mathf.RoundToInt(d.z);
                    if (kind == 3)
                    {
                        PlotRadarDiamond(px, py, 2, new Color32(255, 212, 68, 255), half, maxR);
                    }
                    else
                    {
                        Color32 c = kind == 0
                            ? new Color32(62, 224, 192, 255)
                            : (kind == 2 ? new Color32(255, 148, 46, 255) : new Color32(236, 68, 56, 255));
                        PlotRadarDot(px, py, c, half, maxR);
                    }
                }
            }

            // Hero white-gold marker + facing pip
            int hx = Mathf.RoundToInt(half + (heroPos.x / RadarWorldRange) * maxR);
            int hy = Mathf.RoundToInt(half + (heroPos.z / RadarWorldRange) * maxR);
            Vector2 fwd = new Vector2(heroForward.x, heroForward.z);
            if (fwd.sqrMagnitude > 0.001f)
            {
                fwd.Normalize();
                PlotRadarDot(Mathf.RoundToInt(hx + fwd.x * 2.4f), Mathf.RoundToInt(hy + fwd.y * 2.4f), new Color32(255, 240, 160, 255), half, maxR);
            }
            PlotRadarDiamond(hx, hy, 1, new Color32(255, 255, 255, 255), half, maxR);

            _radarTex.SetPixels32(_radarPixels);
            _radarTex.Apply(false, false);
        }

        private void PlotRadarDot(int cx, int cy, Color32 c, float half, float maxR)
        {
            for (int dy = 0; dy <= 1; dy++)
            {
                for (int dx = 0; dx <= 1; dx++)
                {
                    int x = cx + dx;
                    int y = cy + dy;
                    if (x < 0 || x >= RadarSize || y < 0 || y >= RadarSize) continue;
                    float rx = x - half;
                    float ry = y - half;
                    if (rx * rx + ry * ry <= maxR * maxR)
                    {
                        _radarPixels[y * RadarSize + x] = c;
                    }
                }
            }
        }

        private void PlotRadarDiamond(int cx, int cy, int r, Color32 c, float half, float maxR)
        {
            for (int dy = -r; dy <= r; dy++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    if (Mathf.Abs(dx) + Mathf.Abs(dy) > r) continue;
                    int x = cx + dx;
                    int y = cy + dy;
                    if (x < 0 || x >= RadarSize || y < 0 || y >= RadarSize) continue;
                    float rx = x - half;
                    float ry = y - half;
                    if (rx * rx + ry * ry <= maxR * maxR)
                    {
                        _radarPixels[y * RadarSize + x] = c;
                    }
                }
            }
        }

        private void HighlightOrder(ArmyOrder order)
        {
            if (_orderPillBorders == null || _orderPillBorders.Length < 3) return;
            int active = (int)order;
            for (int i = 0; i < 3; i++)
            {
                _orderPillBorders[i].color = i == active
                    ? new Color(0.95f, 0.78f, 0.36f, 0.98f)
                    : new Color(0.45f, 0.42f, 0.36f, 0.45f);
            }
        }

        private static void EnsureEventSystem()
        {
            MobileBootstrap.EnsureInputSystemEventSystem();
        }

        private static Font LoadCjkFont()
        {
            // Dynamic OS CJK font so Chinese renders razor-sharp on Windows, Android, iOS, and Emulators
            string[] candidates =
            {
                "Microsoft YaHei UI",
                "Microsoft YaHei",
                "SimHei",
                "PingFang SC",
                "Noto Sans CJK SC",
                "Droid Sans Fallback",
                "Arial"
            };
            Font dynamicFont = Font.CreateDynamicFontFromOSFont(candidates, 24);
            if (dynamicFont != null) return dynamicFont;
            return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }

        private void CreateProceduralSprites()
        {
            _circleSprite = MakeDiskSprite(128, false);
            _ringSprite = MakeDiskSprite(128, true);
            _pillSprite = MakeClippedPanelSprite(64, 32, 2);
            _whiteSprite = MakeSolidWhiteSprite();
        }

        private static Sprite MakeSolidWhiteSprite()
        {
            var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false);
            var px = new Color32[16];
            for (int i = 0; i < px.Length; i++) px[i] = new Color32(255, 255, 255, 255);
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 100f);
        }

        private static Sprite MakeDiskSprite(int size, bool ringOnly)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            float half = (size - 1) * 0.5f;
            float outerR = half - 1.5f;
            float innerR = outerR - size * 0.022f;
            var pixels = new Color32[size * size];

            for (int y = 0; y < size; y++)
            {
                float dy = y - half;
                for (int x = 0; x < size; x++)
                {
                    float dx = x - half;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    float a;
                    if (ringOnly)
                    {
                        float aOut = Mathf.Clamp01((outerR - dist) * 0.85f + 0.5f);
                        float aIn = Mathf.Clamp01((dist - innerR) * 0.85f + 0.5f);
                        a = aOut * aIn;
                    }
                    else
                    {
                        a = Mathf.Clamp01((outerR - dist) * 0.85f + 0.5f);
                    }
                    // Subtle radial highlight for tactile button feel
                    float shade = ringOnly ? 1f : Mathf.Lerp(1.06f, 0.86f, Mathf.Clamp01(dist / outerR));
                    byte v = (byte)Mathf.Clamp(Mathf.RoundToInt(shade * 255f), 0, 255);
                    byte alpha = (byte)Mathf.Clamp(Mathf.RoundToInt(a * 255f), 0, 255);
                    pixels[y * size + x] = new Color32(v, v, v, alpha);
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        }

        private static Sprite MakeClippedPanelSprite(int w, int h, int radius)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            var pixels = new Color32[w * h];
            float r = radius;
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    float cx = Mathf.Clamp(x, r, w - 1 - r);
                    float cy = Mathf.Clamp(y, r, h - 1 - r);
                    float dist = Mathf.Abs(x - cx) + Mathf.Abs(y - cy);
                    float a = Mathf.Clamp01((r - dist) * 0.9f + 0.5f);
                    byte alpha = (byte)Mathf.Clamp(Mathf.RoundToInt(a * 255f), 0, 255);
                    pixels[y * w + x] = new Color32(255, 255, 255, alpha);
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(radius, radius, radius, radius));
        }

        private void BuildHud()
        {
            var canvasGo = new GameObject("MobileTouchCanvas");
            canvasGo.transform.SetParent(transform, false);
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 10;
            _canvas = canvas;

            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);
            scaler.matchWidthOrHeight = 0.5f;
            canvasGo.AddComponent<GraphicRaycaster>();

            // World-projected combat overlay (floating damage numbers & micro HP bars) behind HUD panels
            var worldLayerGo = new GameObject("WorldOverlayLayer");
            worldLayerGo.transform.SetParent(canvasGo.transform, false);
            _worldOverlayLayer = worldLayerGo.AddComponent<RectTransform>();
            _worldOverlayLayer.anchorMin = Vector2.zero;
            _worldOverlayLayer.anchorMax = Vector2.one;
            _worldOverlayLayer.pivot = new Vector2(0.5f, 0.5f);
            _worldOverlayLayer.offsetMin = Vector2.zero;
            _worldOverlayLayer.offsetMax = Vector2.zero;

            // Subtle WCAG-safe edge hurt vignette (clamped <= 0.28 alpha)
            _hurtVignette = CreateImage(canvasGo.transform, "HurtVignette", MakeVignetteSprite(128), new Color(0.84f, 0.08f, 0.06f, 0f));
            _hurtVignette.raycastTarget = false;
            SetOffsets(_hurtVignette.rectTransform, 0f, 0f, 0f, 0f);

            // SafeArea container for notched mobile screens
            var safeGo = new GameObject("SafeAreaRoot");
            safeGo.transform.SetParent(canvasGo.transform, false);
            var safeRt = safeGo.AddComponent<RectTransform>();
            safeGo.AddComponent<SafeAreaFitter>();
            Rect sa = Screen.safeArea;
            float sw = Mathf.Max(1f, Screen.width);
            float sh = Mathf.Max(1f, Screen.height);
            safeRt.anchorMin = new Vector2(sa.x / sw, sa.y / sh);
            safeRt.anchorMax = new Vector2((sa.x + sa.width) / sw, (sa.y + sa.height) / sh);
            safeRt.offsetMin = Vector2.zero;
            safeRt.offsetMax = Vector2.zero;
            _safeRt = safeRt;

            Font uiFont = LoadCjkFont();
            _uiFont = uiFont;

            // Right-half invisible touch camera orbit zone (behind buttons; disabled during Overview so pan/pinch works on mobile!)
            var lookZone = CreateImage(safeRt, "LookZone", null, new Color(0f, 0f, 0f, 0f));
            _lookZoneGo = lookZone.gameObject;
            lookZone.rectTransform.anchorMin = new Vector2(0.40f, 0f);
            lookZone.rectTransform.anchorMax = Vector2.one;
            lookZone.rectTransform.offsetMin = Vector2.zero;
            lookZone.rectTransform.offsetMax = Vector2.zero;
            lookZone.raycastTarget = Application.isMobilePlatform || Touchscreen.current != null;
            var lookDrag = lookZone.gameObject.AddComponent<TouchDragHandler>();
            lookDrag.OnDragDelta += delta => _pendingTouchLook += delta * (0.20f / Mathf.Max(0.1f, canvas.scaleFactor));

            // Keep the two status rows in the same top band, even while the boss is alive.
            var heroCard = TopPanel(safeRt, "HeroCard", 0f, 20f, 16f, 274f, 74f);
            string customHeroName = RiverMarch.Battle.ModularHeroRecipe.Load().heroName;
            _heroNameText = CreateText(heroCard, uiFont, string.IsNullOrEmpty(customHeroName) ? "无名先锋" : customHeroName, 18, TextAnchor.UpperLeft, new Color(1f, 0.91f, 0.73f));
            _heroNameText.fontStyle = FontStyle.Bold;
            SetOffsets(_heroNameText.rectTransform, 14f, 36f, 88f, 8f);
            _killText = CreateText(heroCard, uiFont, "斩敌  0", 15, TextAnchor.UpperRight, Brass);
            SetOffsets(_killText.rectTransform, 162f, 36f, 14f, 11f);
            CreateBar(heroCard, "HpBar", new Vector2(12f, 26f), new Vector2(250f, 12f), new Color(0.28f, 0.13f, 0.10f), new Color(0.94f, 0.32f, 0.21f), out _hpFill);
            CreateBar(heroCard, "StaminaBar", new Vector2(12f, 11f), new Vector2(250f, 8f), new Color(0.10f, 0.21f, 0.20f), new Color(0.32f, 0.82f, 0.69f), out _staminaFill);
            BuildRadar(safeRt, uiFont);

            var battleCard = TopPanel(safeRt, "BattleBar", 0.5f, 0f, 16f, 356f, 46f);
            _armyCountText = CreateText(battleCard, uiFont, "", 16, TextAnchor.UpperCenter, Color.white);
            _armyCountText.fontStyle = FontStyle.Bold;
            SetOffsets(_armyCountText.rectTransform, 4f, 14f, 4f, 6f);
            CreateBar(battleCard, "TroopBalance", new Vector2(14f, 6f), new Vector2(328f, 9f), new Color(0.82f, 0.24f, 0.18f), new Color(0.15f, 0.73f, 0.62f), out _allyBarFill);

            var boss = TopPanel(safeRt, "BossBar", 0.5f, 0f, 64f, 388f, 30f);
            _bossNameText = CreateText(boss, uiFont, "", 14, TextAnchor.MiddleLeft, Brass);
            _bossNameText.fontStyle = FontStyle.Bold;
            SetOffsets(_bossNameText.rectTransform, 12f, 0f, 224f, 0f);
            CreateBar(boss, "BossHp", new Vector2(168f, 9f), new Vector2(208f, 11f), new Color(0.28f, 0.09f, 0.08f), new Color(0.97f, 0.29f, 0.18f), out _bossHpFill);
            _bossBarGo = boss.gameObject;
            _bossBarGo.SetActive(false);

            var banner = TopPanel(safeRt, "ToastBanner", 0.5f, 0f, 144f, 360f, 36f);
            _bannerText = CreateText(banner, uiFont, "", 18, TextAnchor.MiddleCenter, new Color(1f, 0.87f, 0.61f));
            SetOffsets(_bannerText.rectTransform, 6f, 2f, 6f, 2f);
            _bannerGroup = banner.gameObject.AddComponent<CanvasGroup>();
            _bannerGroup.blocksRaycasts = false;
            _bannerGroup.interactable = false;
            _bannerGroup.alpha = 0f;
            banner.gameObject.SetActive(false);

            var fpsPill = TopPanel(safeRt, "FpsPill", 1f, -20f, 16f, 94f, 36f);
            _fpsText = CreateText(fpsPill, uiFont, "60 FPS", 15, TextAnchor.MiddleCenter, new Color(0.57f, 0.92f, 0.77f));
            SetOffsets(_fpsText.rectTransform, 4f, 2f, 4f, 2f);

            CreateTopPillButton(safeRt, uiFont, "换将", new Vector2(-120f, -16f), new Vector2(102f, 36f), new Color(0.36f, 0.24f, 0.14f, 0.86f), () => OnSwitchGeneral?.Invoke());
            var qBtn = CreateTopPillButton(safeRt, uiFont, "画质", new Vector2(-20f, -58f), new Vector2(138f, 36f), Lacquer, () => OnCycleQuality?.Invoke());
            _qualityBtnText = qBtn.GetComponentInChildren<Text>();
            var mBtn = CreateTopPillButton(safeRt, uiFont, "音效", new Vector2(-164f, -58f), new Vector2(58f, 36f), Lacquer, () => OnOpenAudioSettings?.Invoke());
            _muteBtnText = mBtn.GetComponentInChildren<Text>();
            _muteBtnImg = mBtn.targetGraphic as Image;
            var rBtn = CreateTopPillButton(safeRt, uiFont, "撤军", new Vector2(-228f, -16f), new Vector2(68f, 36f), Strike, () => OnRetreatPressed?.Invoke());
            _retreatBtnGo = rBtn.gameObject;
            _retreatBtnGo.SetActive(false);

            // Compact tactical row directly below top-right controls (group / formation / rally / overview)
            var ovBtn = CreateTopPillButton(safeRt, uiFont, "俯瞰", new Vector2(-20f, -100f), new Vector2(68f, 34f), Lacquer, () => OnToggleOverview?.Invoke());
            _overviewBtnText = ovBtn.GetComponentInChildren<Text>();
            _overviewBtnImg = ovBtn.targetGraphic as Image;
            var fmBtn = CreateTopPillButton(safeRt, uiFont, "横阵", new Vector2(-94f, -100f), new Vector2(62f, 34f), Lacquer, () => OnCycleFormation?.Invoke());
            _formBtnText = fmBtn.GetComponentInChildren<Text>();
            var grBtn = CreateTopPillButton(safeRt, uiFont, "全军", new Vector2(-162f, -100f), new Vector2(88f, 34f), Lacquer, () => OnCycleGroup?.Invoke());
            _groupBtnText = grBtn.GetComponentInChildren<Text>();
            CreateTopPillButton(safeRt, uiFont, "集结", new Vector2(-228f, -58f), new Vector2(68f, 36f), Lacquer, () => OnRallyPressed?.Invoke());

            // Siege capture progress strip (hidden outside Siege mode)
            var siegePanel = TopPanel(safeRt, "SiegeBar", 0.5f, 0f, 100f, 460f, 32f);
            _siegeBarText = CreateText(siegePanel, uiFont, "", 14, TextAnchor.MiddleCenter, new Color(1f, 0.88f, 0.54f));
            _siegeBarText.fontStyle = FontStyle.Bold;
            SetOffsets(_siegeBarText.rectTransform, 8f, 2f, 76f, 2f);
            _siegeFocusBtn = CreateTopPillButton(siegePanel, uiFont, "切营(R)", new Vector2(-6f, -4f), new Vector2(66f, 24f), new Color(0.46f, 0.28f, 0.12f, 0.94f), () => OnToggleSiegeFocus?.Invoke());
            var sfTxt = _siegeFocusBtn.GetComponentInChildren<Text>();
            if (sfTxt != null) sfTxt.fontSize = 12;
            _siegeBarGo = siegePanel.gameObject;
            _siegeBarGo.SetActive(false);

            // 3B. LIVE COMBO COUNTER (Mid-Right, hidden below 2 hits)
            var comboGo = new GameObject("ComboCounter");
            comboGo.transform.SetParent(safeRt, false);
            _comboRt = comboGo.AddComponent<RectTransform>();
            _comboRt.anchorMin = new Vector2(1f, 0.5f);
            _comboRt.anchorMax = new Vector2(1f, 0.5f);
            _comboRt.pivot = new Vector2(1f, 0.5f);
            _comboRt.anchoredPosition = new Vector2(-18f, 86f);
            _comboRt.sizeDelta = new Vector2(120f, 76f);
            _comboText = CreateText(_comboRt, uiFont, "0\n连击", 29, TextAnchor.MiddleCenter, new Color(0.99f, 0.89f, 0.52f));
            _comboText.fontStyle = FontStyle.Bold;
            _comboText.lineSpacing = 0.82f;
            _comboText.raycastTarget = false;
            SetOffsets(_comboText.rectTransform, 0f, 0f, 0f, 0f);
            _comboGo = comboGo;
            _comboGo.SetActive(false);

            // 4. BOTTOM-LEFT VIRTUAL JOYSTICK (Circular Obsidian + Antique Gold Ring)
            var joyBgImg = CreateImage(safeRt, "JoystickBG", _circleSprite, new Color(0.07f, 0.09f, 0.11f, 0.37f));
            _joyBg = joyBgImg.rectTransform;
            _joyBg.anchorMin = Vector2.zero;
            _joyBg.anchorMax = Vector2.zero;
            _joyBg.pivot = new Vector2(0.5f, 0.5f);
            _joyBg.anchoredPosition = new Vector2(123f, 166f);
            _joyBg.sizeDelta = new Vector2(156f, 156f);

            var joyRing = CreateImage(_joyBg, "JoystickRing", _ringSprite, new Color(0.92f, 0.76f, 0.42f, 0.62f));
            joyRing.raycastTarget = false;
            SetOffsets(joyRing.rectTransform, 0f, 0f, 0f, 0f);

            var joyKnobImg = CreateImage(_joyBg, "JoystickKnob", _circleSprite, new Color(0.96f, 0.84f, 0.60f, 0.70f));
            joyKnobImg.raycastTarget = false;
            _joyKnob = joyKnobImg.rectTransform;
            _joyKnob.anchorMin = new Vector2(0.5f, 0.5f);
            _joyKnob.anchorMax = new Vector2(0.5f, 0.5f);
            _joyKnob.sizeDelta = new Vector2(54f, 54f);

            var joyHandler = _joyBg.gameObject.AddComponent<JoystickHandler>();
            joyHandler.Init(_joyBg, _joyKnob, 58f, v => _joyInput = v);

            // 5. BOTTOM-LEFT COMPACT ARMY ORDER PILLS (restrained wrought-iron & wax-crimson ledger accents)
            _orderPillBorders = new Image[3];
            _orderPillBorders[0] = CreateOrderButton(safeRt, uiFont, "1 冲锋", new Vector2(26f, 24f), new Color(0.42f, 0.13f, 0.10f, 0.90f), () => IssueOrder(ArmyOrder.Charge));
            _orderPillBorders[1] = CreateOrderButton(safeRt, uiFont, "2 跟随", new Vector2(124f, 24f), new Color(0.14f, 0.23f, 0.19f, 0.90f), () => IssueOrder(ArmyOrder.Follow));
            _orderPillBorders[2] = CreateOrderButton(safeRt, uiFont, "3 坚守", new Vector2(222f, 24f), new Color(0.14f, 0.13f, 0.12f, 0.90f), () => IssueOrder(ArmyOrder.Hold));
            HighlightOrder(ArmyOrder.Hold);

            // 6. BOTTOM-RIGHT CIRCULAR COMBAT BUTTONS
            var atkBtn = CreateCircleHoldButton(safeRt, uiFont, "挥砍", "蓄力重劈", new Vector2(-113f, 114f), 124f, Strike, out _atkBtnImg, out _atkBtnRt);
            _chargeRing = CreateImage(_atkBtnRt, "HeavyCharge", _ringSprite, new Color(1f, 0.89f, 0.44f));
            _chargeRing.raycastTarget = false;
            _chargeRing.type = Image.Type.Filled;
            _chargeRing.fillMethod = Image.FillMethod.Radial360;
            _chargeRing.fillOrigin = (int)Image.Origin360.Top;
            _chargeRing.fillAmount = 0f;
            SetOffsets(_chargeRing.rectTransform, -6f, -6f, -6f, -6f);
            var atkTexts = atkBtn.GetComponentsInChildren<Text>();
            if (atkTexts != null && atkTexts.Length > 1) _atkSubText = atkTexts[1];
            atkBtn.OnHoldChanged += down =>
            {
                if (down)
                {
                    IsChargingAttack = true;
                    _attackHoldTime = 0f;
                }
                else if (IsChargingAttack)
                {
                    float c = AttackCharge01;
                    IsChargingAttack = false;
                    OnAttackReleased?.Invoke(c);
                }
            };

            var grdBtn = CreateCircleHoldButton(safeRt, uiFont, "格挡", "精准弹反", new Vector2(-247f, 83f), 96f, new Color(0.09f, 0.23f, 0.26f, 0.84f), out _grdBtnImg, out _);
            grdBtn.OnHoldChanged += down => _touchGuarding = down;

            var dashBtn = CreateCircleTapButton(safeRt, uiFont, "疾步", new Vector2(-216f, 206f), 78f, new Color(0.19f, 0.16f, 0.13f, 0.75f), () => OnDashPressed?.Invoke());
            _dashBtnGo = dashBtn.gameObject;
            var mntBtn = CreateCircleTapButton(safeRt, uiFont, "上马", new Vector2(-113f, 236f), 72f, new Color(0.32f, 0.22f, 0.12f, 0.86f), () => OnToggleMount?.Invoke());
            _mountBtnGo = mntBtn.gameObject;
            _mountBtnText = mntBtn.GetComponentInChildren<Text>();
            if (_mountBtnText != null) { _mountBtnText.fontSize = 16; _mountBtnText.supportRichText = true; }

            // 6B. OVERVIEW BOTTOM-RIGHT CONTROLS (Auto-Battle 3-state + Speed Multiplier + Spectator Badge)
            _overviewCtrlRoot = new GameObject("OverviewControls");
            _overviewCtrlRoot.transform.SetParent(safeRt, false);
            var ovCtrlRt = _overviewCtrlRoot.AddComponent<RectTransform>();
            ovCtrlRt.anchorMin = Vector2.zero;
            ovCtrlRt.anchorMax = Vector2.one;
            ovCtrlRt.offsetMin = Vector2.zero;
            ovCtrlRt.offsetMax = Vector2.zero;

            CreateOverviewActionButton(
                ovCtrlRt, uiFont, "Btn_OverviewSpeed",
                "0.3x", "战术慢镜",
                new Vector2(-20f, 24f), new Vector2(114f, 54f),
                new Color(0.12f, 0.20f, 0.32f, 0.94f), new Color(0.56f, 0.78f, 0.98f, 0.92f),
                () => OnCycleBattleSpeed?.Invoke(),
                out _speedBtnImg, out _speedBorderImg, out _speedTitleText, out _speedSubText);

            CreateOverviewActionButton(
                ovCtrlRt, uiFont, "Btn_OverviewAutoMode",
                "手动战斗", "主将不动·手操士兵",
                new Vector2(-144f, 24f), new Vector2(168f, 54f),
                Lacquer, Brass,
                () => OnCycleAutoMode?.Invoke(),
                out _autoModeBtnImg, out _autoModeBorderImg, out _autoModeTitleText, out _autoModeSubText);

            var specBorder = CreatePillPanel(ovCtrlRt, "SpectateBanner", new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-20f, 86f), new Vector2(292f, 30f), new Color(0.86f, 0.34f, 0.22f, 0.92f));
            specBorder.pivot = new Vector2(1f, 0f);
            specBorder.anchoredPosition = new Vector2(-20f, 86f);
            var specBg = CreateImage(specBorder, "Bg", _pillSprite, new Color(0.14f, 0.06f, 0.05f, 0.92f));
            specBg.raycastTarget = false;
            SetOffsets(specBg.rectTransform, 1.5f, 1.5f, 1.5f, 1.5f);
            _spectateBannerText = CreateText(specBg.rectTransform, uiFont, "主将重伤 · 余部死战观战中（可调倍速或撤军）", 12, TextAnchor.MiddleCenter, new Color(1f, 0.88f, 0.68f));
            _spectateBannerText.fontStyle = FontStyle.Bold;
            SetOffsets(_spectateBannerText.rectTransform, 6f, 2f, 6f, 2f);
            _spectateBannerGo = specBorder.gameObject;
            _spectateBannerGo.SetActive(false);

            // Right-side Overview camera navigation column: 移镜/画阵 toggle + 放大 + 缩小 + 回中
            CreateOverviewActionButton(
                ovCtrlRt, uiFont, "Btn_OverviewDrawMode",
                "移镜", "拖屏视野",
                new Vector2(-20f, 274f), new Vector2(92f, 52f),
                new Color(0.11f, 0.24f, 0.30f, 0.94f), new Color(0.50f, 0.86f, 0.92f, 0.92f),
                () => OnToggleDrawMode?.Invoke(),
                out _drawModeBtnImg, out _drawModeBorderImg, out _drawModeTitleText, out _drawModeSubText);

            CreateOverviewCompactButton(ovCtrlRt, uiFont, "Btn_OverviewZoomIn", "放大 +", new Vector2(-20f, 222f), new Vector2(82f, 42f), () => OnZoomOverview?.Invoke(0.78f));
            CreateOverviewCompactButton(ovCtrlRt, uiFont, "Btn_OverviewZoomOut", "缩小 -", new Vector2(-20f, 174f), new Vector2(82f, 42f), () => OnZoomOverview?.Invoke(1.28f));
            CreateOverviewCompactButton(ovCtrlRt, uiFont, "Btn_OverviewFocus", "回中", new Vector2(-20f, 126f), new Vector2(82f, 42f), () => OnFocusOverview?.Invoke());

            // Bottom-center Five-Division Squad Bar (全军 / 前锋 / 中军 / 左翼 / 右翼 / 后卫 + 编队 + 八阵)
            BuildOverviewDivisionBar(ovCtrlRt, uiFont);

            _overviewCtrlRoot.SetActive(false);

            // 6C. 2x4 Classical Eight-Formation Picker Popup & Branch-to-Division Editor Popup
            BuildFormationPickerPopup(safeRt, uiFont);
            BuildDivisionEditorPopup(safeRt, uiFont);

            // Subtle PC/Emulator keybind hint bar at very bottom center
            var hint = CreateText(safeRt, uiFont, "WASD 移动 · 左键/J/空格 挥砍 · F 重劈/齐射 · 右键视角 · K 格挡 · Shift 疾步 · Tab 换将 · 1/2/3 军令 · M 静音", 12, TextAnchor.LowerCenter, new Color(1f, 0.96f, 0.86f, 0.74f));
            _pcHintGo = hint.gameObject;
            _pcHintGo.SetActive(!Application.isMobilePlatform && Keyboard.current != null);
            hint.raycastTarget = false;
            var hintRt = hint.rectTransform;
            hintRt.anchorMin = new Vector2(0.20f, 0f);
            hintRt.anchorMax = new Vector2(0.80f, 0f);
            hintRt.pivot = new Vector2(0.5f, 0f);
            hintRt.anchoredPosition = new Vector2(0f, 8f);
            hintRt.sizeDelta = new Vector2(0f, 24f);

            // 7. VICTORY / DEFEAT OVERLAY (hidden until wave clear or hero defeat)
            var vBorder = CreatePillPanel(safeRt, "VictoryPanel", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 24f), new Vector2(468f, 230f), new Color(0.92f, 0.76f, 0.36f, 0.95f));
            _victoryBorderImg = vBorder.GetComponent<Image>();
            vBorder.pivot = new Vector2(0.5f, 0.5f);
            vBorder.anchoredPosition = new Vector2(0f, 24f);
            var vBg = CreateImage(vBorder, "Inner", _pillSprite, new Color(0.07f, 0.08f, 0.10f, 0.92f));
            SetOffsets(vBg.rectTransform, 3f, 3f, 3f, 3f);

            _victoryTitle = CreateText(vBg.rectTransform, uiFont, "大 获 全 胜", 36, TextAnchor.UpperCenter, new Color(0.98f, 0.84f, 0.44f));
            _victoryTitle.fontStyle = FontStyle.Bold;
            SetOffsets(_victoryTitle.rectTransform, 16f, 130f, 16f, 22f);

            _victorySub = CreateText(vBg.rectTransform, uiFont, "第 1 波魏军已全数击溃\n斩敌 0 人 · 最高连击 0 · 存留我军 24 人", 18, TextAnchor.MiddleCenter, new Color(0.94f, 0.91f, 0.84f));
            SetOffsets(_victorySub.rectTransform, 20f, 76f, 20f, 76f);

            var nextBtn = CreateCenterPillButton(vBg.rectTransform, uiFont, "迎战下一波 (R)", new Vector2(-94f, 24f), new Vector2(174f, 46f), new Color(0.72f, 0.24f, 0.16f, 0.96f), () => OnNextWave?.Invoke());
            _victoryNextBtnGo = nextBtn.gameObject;
            var restartBtn = CreateCenterPillButton(vBg.rectTransform, uiFont, "重开本局", new Vector2(94f, 24f), new Vector2(160f, 46f), new Color(0.18f, 0.42f, 0.40f, 0.94f), () =>
            {
                if (_campaignMode) OnReturnToCampaign?.Invoke();
                else OnRestartBattle?.Invoke();
            });
            _victoryRestartBtnRt = restartBtn.GetComponent<RectTransform>();
            _victoryRestartBtnText = restartBtn.GetComponentInChildren<Text>();

            _victoryPanel = vBorder.gameObject;
            _victoryPanel.SetActive(false);
        }

        private void BuildRadar(RectTransform safeRt, Font uiFont)
        {
            _radarTex = new Texture2D(RadarSize, RadarSize, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };
            _radarBasePixels = new Color32[RadarSize * RadarSize];
            _radarPixels = new Color32[RadarSize * RadarSize];
            FillRadarBasePixels();
            Array.Copy(_radarBasePixels, _radarPixels, _radarBasePixels.Length);
            _radarTex.SetPixels32(_radarPixels);
            _radarTex.Apply(false, false);

            var radarGo = new GameObject("TacticalRadar");
            radarGo.transform.SetParent(safeRt, false);
            var rrt = radarGo.AddComponent<RectTransform>();
            rrt.anchorMin = new Vector2(0f, 1f);
            rrt.anchorMax = new Vector2(0f, 1f);
            rrt.pivot = new Vector2(0f, 1f);
            rrt.anchoredPosition = new Vector2(24f, -102f);
            rrt.sizeDelta = new Vector2(110f, 110f);
            var raw = radarGo.AddComponent<RawImage>();
            raw.texture = _radarTex;
            raw.raycastTarget = false;

            // Smooth anti-aliased antique-gold bezel ring masking the point-filtered radar edge
            var rim = CreateImage(rrt, "RadarRim", _ringSprite, new Color(0.92f, 0.76f, 0.42f, 0.94f));
            rim.raycastTarget = false;
            SetOffsets(rim.rectTransform, -2f, -2f, -2f, -2f);

            var nLbl = CreateText(rrt, uiFont, "北", 11, TextAnchor.UpperCenter, new Color(0.98f, 0.88f, 0.56f, 0.96f));
            nLbl.fontStyle = FontStyle.Bold;
            nLbl.raycastTarget = false;
            SetOffsets(nLbl.rectTransform, 0f, 82f, 0f, 6f);
        }

        private void FillRadarBasePixels()
        {
            float half = (RadarSize - 1) * 0.5f;
            float maxR = half - 1.5f;
            bool isBridge = BattleTerrainHeight.HasRiverAndBridge;
            bool isSiege = BattleTerrainHeight.ActiveField == BattleFieldKind.Siege;
            for (int y = 0; y < RadarSize; y++)
            {
                float dy = y - half;
                float wz = (dy / maxR) * RadarWorldRange;
                for (int x = 0; x < RadarSize; x++)
                {
                    float dx = x - half;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    if (dist > half) { _radarBasePixels[y * RadarSize + x] = new Color32(0, 0, 0, 0); continue; }
                    if (dist > maxR) { _radarBasePixels[y * RadarSize + x] = new Color32(24, 30, 28, 220); continue; }
                    float wx = (dx / maxR) * RadarWorldRange;
                    if (isBridge)
                    {
                        bool onBridge = Mathf.Abs(wx - BattleTerrainHeight.BridgeCenterX) <= BattleTerrainHeight.BridgeHalfWidth + 0.4f
                                        && Mathf.Abs(wz - BattleTerrainHeight.BridgeCenterZ) <= BattleTerrainHeight.BridgeHalfLength;
                        bool inCreek = !onBridge && BattleTerrainHeight.SampleCreekSignedDist(wx, wz) <= 0.1f;
                        bool onRoad = !inCreek && !onBridge && BattleTerrainHeight.SampleRoadDistance(wx, wz) <= 2.6f;
                        if (onBridge) _radarBasePixels[y * RadarSize + x] = new Color32(168, 128, 76, 230);
                        else if (inCreek) _radarBasePixels[y * RadarSize + x] = new Color32(42, 92, 118, 220);
                        else if (onRoad) _radarBasePixels[y * RadarSize + x] = new Color32(82, 72, 54, 210);
                        else _radarBasePixels[y * RadarSize + x] = new Color32(24, 30, 28, 200);
                    }
                    else if (isSiege)
                    {
                        bool onWall = Mathf.Abs(wz) <= 2.4f && Mathf.Abs(wx) >= 5.5f;
                        bool onGate = Mathf.Abs(wz) <= 2.4f && Mathf.Abs(wx) < 5.5f;
                        if (onWall) _radarBasePixels[y * RadarSize + x] = new Color32(150, 148, 140, 235);
                        else if (onGate) _radarBasePixels[y * RadarSize + x] = new Color32(180, 74, 52, 235);
                        else _radarBasePixels[y * RadarSize + x] = new Color32(30, 34, 30, 205);
                    }
                    else
                    {
                        _radarBasePixels[y * RadarSize + x] = new Color32(26, 33, 28, 200);
                    }
                }
            }
        }

        private static Sprite MakeVignetteSprite(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                float ny = (y / (float)(size - 1)) * 2f - 1f;
                for (int x = 0; x < size; x++)
                {
                    float nx = (x / (float)(size - 1)) * 2f - 1f;
                    float d = Mathf.Sqrt(nx * nx + ny * ny);
                    float a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.56f, 1.32f, d));
                    px[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.Clamp(Mathf.RoundToInt(a * 255f), 0, 255));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        }

        private Button CreateCenterPillButton(Transform parent, Font font, string label, Vector2 pos, Vector2 size, Color bg, Action onClick)
        {
            var img = CreateImage(parent, "Btn_" + label, _pillSprite, bg);
            var rt = img.rectTransform;
            rt.anchorMin = new Vector2(0.5f, 0f);
            rt.anchorMax = new Vector2(0.5f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            var btn = img.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener(() => onClick?.Invoke());
            var txt = CreateText(rt, font, label, 18, TextAnchor.MiddleCenter, Color.white);
            txt.fontStyle = FontStyle.Bold;
            SetOffsets(txt.rectTransform, 6f, 2f, 6f, 2f);
            return btn;
        }

        private Image CreateImage(Transform parent, string name, Sprite sprite, Color color)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            img.sprite = sprite;
            img.color = color;
            if (sprite == _pillSprite) img.type = Image.Type.Sliced;
            return img;
        }

        private RectTransform TopPanel(RectTransform parent, string panelName, float anchorX, float x, float top, float width, float height)
        {
            var anchor = new Vector2(anchorX, 1f);
            var panel = CreatePillPanel(parent, panelName, anchor, anchor, Vector2.zero, new Vector2(width, height), Lacquer);
            panel.pivot = anchor;
            panel.anchoredPosition = new Vector2(x, -top);
            panel.GetComponent<Image>().raycastTarget = false;
            var rule = CreateImage(panel, "Inlay", _whiteSprite, Brass);
            rule.raycastTarget = false;
            SetOffsets(rule.rectTransform, 9f, height - 1.5f, 9f, 0f);
            return panel;
        }

        private RectTransform CreatePillPanel(Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax, Vector2 pos, Vector2 size, Color color)
        {
            var img = CreateImage(parent, name, _pillSprite, color);
            var rt = img.rectTransform;
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            return rt;
        }

        private RectTransform CreateBar(Transform parent, string name, Vector2 pos, Vector2 size, Color bgColor, Color fillColor, out Image fillImg)
        {
            var bg = CreateImage(parent, name, _pillSprite, bgColor);
            var rt = bg.rectTransform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.zero;
            rt.pivot = Vector2.zero;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;

            var fill = CreateImage(rt, "Fill", _whiteSprite, fillColor);
            bg.raycastTarget = false;
            fill.raycastTarget = false;
            fill.type = Image.Type.Filled;
            fill.fillMethod = Image.FillMethod.Horizontal;
            fill.fillOrigin = 0;
            fill.fillAmount = 1f;
            SetOffsets(fill.rectTransform, 1f, 1f, 1f, 1f);
            fillImg = fill;
            return rt;
        }

        private static Text CreateText(Transform parent, Font font, string content, int fontSize, TextAnchor align, Color color)
        {
            var go = new GameObject("Text");
            go.transform.SetParent(parent, false);
            var txt = go.AddComponent<Text>();
            txt.raycastTarget = false;
            txt.font = font;
            txt.text = content;
            txt.fontSize = fontSize;
            txt.alignment = align;
            txt.color = color;
            txt.horizontalOverflow = HorizontalWrapMode.Overflow;
            txt.verticalOverflow = VerticalWrapMode.Overflow;
            var shadow = go.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.72f);
            shadow.effectDistance = new Vector2(1f, -1f);
            return txt;
        }

        private static void SetOffsets(RectTransform rt, float left, float bottom, float right, float top)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
        }

        private void CreateOverviewActionButton(
            Transform parent, Font font, string name, string title, string sub,
            Vector2 pos, Vector2 size, Color bg, Color borderColor, Action onClick,
            out Image bgImg, out Image borderImg, out Text titleTxt, out Text subTxt)
        {
            var border = CreateImage(parent, name, _pillSprite, borderColor);
            var rt = border.rectTransform;
            rt.anchorMin = new Vector2(1f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(1f, 0f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            borderImg = border;

            bgImg = CreateImage(rt, "Fill", _pillSprite, bg);
            bgImg.raycastTarget = false;
            SetOffsets(bgImg.rectTransform, 1.5f, 1.5f, 1.5f, 1.5f);

            var btn = border.gameObject.AddComponent<Button>();
            btn.targetGraphic = bgImg;
            btn.onClick.AddListener(() => onClick?.Invoke());

            titleTxt = CreateText(rt, font, title, 16, TextAnchor.UpperCenter, new Color(1f, 0.94f, 0.80f));
            titleTxt.fontStyle = FontStyle.Bold;
            SetOffsets(titleTxt.rectTransform, 4f, 20f, 4f, 6f);

            subTxt = CreateText(rt, font, sub, 11, TextAnchor.LowerCenter, new Color(0.92f, 0.86f, 0.72f, 0.92f));
            SetOffsets(subTxt.rectTransform, 4f, 5f, 4f, 28f);
        }

        private void CreateOverviewCompactButton(Transform parent, Font font, string name, string label, Vector2 pos, Vector2 size, Action onClick)
        {
            var border = CreateImage(parent, name, _pillSprite, Brass);
            var rt = border.rectTransform;
            rt.anchorMin = new Vector2(1f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(1f, 0f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;

            var bg = CreateImage(rt, "Fill", _pillSprite, Lacquer);
            bg.raycastTarget = false;
            SetOffsets(bg.rectTransform, 1.5f, 1.5f, 1.5f, 1.5f);

            var btn = border.gameObject.AddComponent<Button>();
            btn.targetGraphic = bg;
            btn.onClick.AddListener(() => onClick?.Invoke());

            var txt = CreateText(rt, font, label, 15, TextAnchor.MiddleCenter, new Color(1f, 0.94f, 0.80f));
            txt.fontStyle = FontStyle.Bold;
            SetOffsets(txt.rectTransform, 4f, 2f, 4f, 2f);
        }

        private void BuildOverviewDivisionBar(Transform parent, Font font)
        {
            var barGo = new GameObject("OverviewDivisionBar");
            barGo.transform.SetParent(parent, false);
            var barRt = barGo.AddComponent<RectTransform>();
            barRt.anchorMin = new Vector2(0.5f, 0f);
            barRt.anchorMax = new Vector2(0.5f, 0f);
            barRt.pivot = new Vector2(0.5f, 0f);
            barRt.anchoredPosition = new Vector2(0f, 24f);
            barRt.sizeDelta = new Vector2(600f, 44f);

            var hlg = barGo.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 4f;
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.childControlWidth = false;
            hlg.childControlHeight = false;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = false;

            _divBtnGos = new GameObject[CampaignCatalog.DivisionCount];
            _divBtnBorders = new Image[CampaignCatalog.DivisionCount];
            _divBtnFills = new Image[CampaignCatalog.DivisionCount];
            _divBtnTexts = new Text[CampaignCatalog.DivisionCount];

            for (int i = 0; i < CampaignCatalog.DivisionCount; i++)
            {
                SquadDivision div = (SquadDivision)i;
                var border = CreateImage(barRt, $"DivBtn_{div}", _pillSprite, i == 0 ? new Color(1f, 0.84f, 0.36f, 0.98f) : new Color(0.55f, 0.48f, 0.36f, 0.62f));
                var rt = border.rectTransform;
                rt.sizeDelta = new Vector2(74f, 42f);

                var fill = CreateImage(rt, "Fill", _pillSprite, i == 0 ? new Color(0.42f, 0.28f, 0.10f, 0.94f) : Lacquer);
                fill.raycastTarget = false;
                SetOffsets(fill.rectTransform, 1.5f, 1.5f, 1.5f, 1.5f);

                var btn = border.gameObject.AddComponent<Button>();
                btn.targetGraphic = fill;
                btn.onClick.AddListener(() => OnSelectDivision?.Invoke(div));

                var txt = CreateText(rt, font, CampaignCatalog.DivisionName(div), 13, TextAnchor.MiddleCenter, new Color(1f, 0.95f, 0.84f));
                txt.fontStyle = FontStyle.Bold;
                SetOffsets(txt.rectTransform, 3f, 2f, 3f, 2f);

                _divBtnGos[i] = border.gameObject;
                _divBtnBorders[i] = border;
                _divBtnFills[i] = fill;
                _divBtnTexts[i] = txt;
            }

            CreateDivisionBarAction(barRt, font, "Btn_OpenFormationPicker", "八阵", new Color(0.36f, 0.22f, 0.10f, 0.94f), ToggleFormationPicker);
            CreateDivisionBarAction(barRt, font, "Btn_OpenDivisionEditor", "编队", new Color(0.14f, 0.28f, 0.32f, 0.94f), ToggleDivisionEditor);
        }

        private void CreateDivisionBarAction(Transform parent, Font font, string name, string label, Color bgCol, Action onClick)
        {
            var border = CreateImage(parent, name, _pillSprite, Brass);
            var rt = border.rectTransform;
            rt.sizeDelta = new Vector2(54f, 42f);
            var fill = CreateImage(rt, "Fill", _pillSprite, bgCol);
            fill.raycastTarget = false;
            SetOffsets(fill.rectTransform, 1.5f, 1.5f, 1.5f, 1.5f);
            var btn = border.gameObject.AddComponent<Button>();
            btn.targetGraphic = fill;
            btn.onClick.AddListener(() => onClick?.Invoke());
            var txt = CreateText(rt, font, label, 13, TextAnchor.MiddleCenter, new Color(1f, 0.94f, 0.78f));
            txt.fontStyle = FontStyle.Bold;
            SetOffsets(txt.rectTransform, 2f, 2f, 2f, 2f);
        }

        private void BuildFormationPickerPopup(RectTransform safeRt, Font font)
        {
            var frame = CreatePillPanel(safeRt, "FormationPickerPopup", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 16f), new Vector2(624f, 238f), Brass);
            frame.pivot = new Vector2(0.5f, 0.5f);
            frame.anchoredPosition = new Vector2(0f, 16f);

            var bg = CreateImage(frame, "Inner", _pillSprite, new Color(0.068f, 0.060f, 0.054f, 0.95f));
            SetOffsets(bg.rectTransform, 2f, 2f, 2f, 2f);

            var title = CreateText(bg.rectTransform, font, "八阵选阵", 19, TextAnchor.UpperLeft, new Color(1f, 0.89f, 0.62f));
            title.fontStyle = FontStyle.Bold;
            SetOffsets(title.rectTransform, 18f, 188f, 120f, 12f);

            var closeBtn = CreateTopPillButton(bg.rectTransform, font, "关闭", new Vector2(-12f, -10f), new Vector2(64f, 30f), Strike, () => _formationPickerGo.SetActive(false));
            var closeTxt = closeBtn.GetComponentInChildren<Text>();
            if (closeTxt != null) closeTxt.fontSize = 13;

            _formCardBorders = new Image[CampaignCatalog.FormationCount];
            _formCardFills = new Image[CampaignCatalog.FormationCount];

            const float cardW = 140f;
            const float cardH = 74f;
            const float gapX = 10f;
            const float gapY = 10f;
            float startX = -((cardW * 4f + gapX * 3f) * 0.5f) + cardW * 0.5f;

            for (int i = 0; i < CampaignCatalog.FormationCount; i++)
            {
                FormationShape shape = (FormationShape)i;
                FormationBonus bonus = CampaignCatalog.GetFormationBonus(shape);
                int row = i / 4;
                int col = i % 4;
                float cx = startX + col * (cardW + gapX);
                float cy = row == 0 ? 22f : -(cardH + gapY - 22f);

                var cBorder = CreateImage(bg.rectTransform, $"FormCard_{shape}", _pillSprite, new Color(0.58f, 0.48f, 0.32f, 0.65f));
                var crt = cBorder.rectTransform;
                crt.anchorMin = new Vector2(0.5f, 0.5f);
                crt.anchorMax = new Vector2(0.5f, 0.5f);
                crt.pivot = new Vector2(0.5f, 0.5f);
                crt.anchoredPosition = new Vector2(cx, cy);
                crt.sizeDelta = new Vector2(cardW, cardH);

                var cFill = CreateImage(crt, "Fill", _pillSprite, new Color(0.11f, 0.095f, 0.085f, 0.92f));
                cFill.raycastTarget = false;
                SetOffsets(cFill.rectTransform, 1.5f, 1.5f, 1.5f, 1.5f);

                var btn = cBorder.gameObject.AddComponent<Button>();
                btn.targetGraphic = cFill;
                btn.onClick.AddListener(() =>
                {
                    OnSelectFormation?.Invoke(shape);
                    _formationPickerGo.SetActive(false);
                });

                var nameTxt = CreateText(crt, font, CampaignCatalog.FormationName(shape), 16, TextAnchor.UpperCenter, new Color(1f, 0.93f, 0.76f));
                nameTxt.fontStyle = FontStyle.Bold;
                SetOffsets(nameTxt.rectTransform, 6f, 34f, 6f, 10f);

                var tagTxt = CreateText(crt, font, bonus.ShortTag, 11, TextAnchor.LowerCenter, new Color(0.82f, 0.88f, 0.76f, 0.95f));
                tagTxt.horizontalOverflow = HorizontalWrapMode.Wrap;
                SetOffsets(tagTxt.rectTransform, 6f, 8f, 6f, 38f);

                _formCardBorders[i] = cBorder;
                _formCardFills[i] = cFill;
            }

            _formationPickerGo = frame.gameObject;
            _formationPickerGo.SetActive(false);
        }

        private void BuildDivisionEditorPopup(RectTransform safeRt, Font font)
        {
            var frame = CreatePillPanel(safeRt, "DivisionEditorPopup", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 16f), new Vector2(548f, 224f), Brass);
            frame.pivot = new Vector2(0.5f, 0.5f);
            frame.anchoredPosition = new Vector2(0f, 16f);

            var bg = CreateImage(frame, "Inner", _pillSprite, new Color(0.068f, 0.060f, 0.054f, 0.95f));
            SetOffsets(bg.rectTransform, 2f, 2f, 2f, 2f);

            var title = CreateText(bg.rectTransform, font, "五部编队调整", 19, TextAnchor.UpperLeft, new Color(1f, 0.89f, 0.62f));
            title.fontStyle = FontStyle.Bold;
            SetOffsets(title.rectTransform, 18f, 174f, 180f, 12f);

            var autoBtn = CreateTopPillButton(bg.rectTransform, font, "自动分编", new Vector2(-84f, -10f), new Vector2(82f, 30f), new Color(0.16f, 0.36f, 0.32f, 0.94f), () => OnAutoAssignDivisions?.Invoke());
            var autoTxt = autoBtn.GetComponentInChildren<Text>();
            if (autoTxt != null) autoTxt.fontSize = 13;

            var closeBtn = CreateTopPillButton(bg.rectTransform, font, "关闭", new Vector2(-12f, -10f), new Vector2(64f, 30f), Strike, () => _divisionEditorGo.SetActive(false));
            var closeTxt = closeBtn.GetComponentInChildren<Text>();
            if (closeTxt != null) closeTxt.fontSize = 13;

            (Branch branch, string label)[] rows =
            {
                (Branch.Infantry, "步兵"),
                (Branch.Cavalry, "骑兵"),
                (Branch.Archer, "弓兵")
            };

            for (int r = 0; r < rows.Length; r++)
            {
                Branch br = rows[r].branch;
                float rowY = 36f - r * 48f;

                var lbl = CreateText(bg.rectTransform, font, rows[r].label, 16, TextAnchor.MiddleLeft, new Color(1f, 0.92f, 0.76f));
                lbl.fontStyle = FontStyle.Bold;
                var lrt = lbl.rectTransform;
                lrt.anchorMin = new Vector2(0.5f, 0.5f);
                lrt.anchorMax = new Vector2(0.5f, 0.5f);
                lrt.pivot = new Vector2(0.5f, 0.5f);
                lrt.anchoredPosition = new Vector2(-220f, rowY);
                lrt.sizeDelta = new Vector2(64f, 36f);

                for (int d = 1; d < CampaignCatalog.DivisionCount; d++)
                {
                    SquadDivision targetDiv = (SquadDivision)d;
                    float bx = -132f + (d - 1) * 86f;
                    var bImg = CreateImage(bg.rectTransform, $"Assign_{br}_{targetDiv}", _pillSprite, new Color(0.16f, 0.14f, 0.12f, 0.94f));
                    var brt = bImg.rectTransform;
                    brt.anchorMin = new Vector2(0.5f, 0.5f);
                    brt.anchorMax = new Vector2(0.5f, 0.5f);
                    brt.pivot = new Vector2(0.5f, 0.5f);
                    brt.anchoredPosition = new Vector2(bx, rowY);
                    brt.sizeDelta = new Vector2(78f, 36f);

                    var btn = bImg.gameObject.AddComponent<Button>();
                    btn.targetGraphic = bImg;
                    btn.onClick.AddListener(() => OnReassignBranchToDivision?.Invoke(br, targetDiv));

                    var bTxt = CreateText(brt, font, CampaignCatalog.DivisionName(targetDiv), 14, TextAnchor.MiddleCenter, new Color(0.98f, 0.94f, 0.84f));
                    bTxt.fontStyle = FontStyle.Bold;
                    SetOffsets(bTxt.rectTransform, 4f, 2f, 4f, 2f);
                }
            }

            _divisionEditorGo = frame.gameObject;
            _divisionEditorGo.SetActive(false);
        }

        private Button CreateTopPillButton(Transform parent, Font font, string label, Vector2 pos, Vector2 size, Color bg, Action onClick)
        {
            var img = CreateImage(parent, "Btn_" + label, _pillSprite, bg);
            var rt = img.rectTransform;
            rt.anchorMin = new Vector2(1f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(1f, 1f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            var btn = img.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener(() => onClick?.Invoke());
            var txt = CreateText(rt, font, label, 15, TextAnchor.MiddleCenter, new Color(0.98f, 0.94f, 0.84f));
            txt.fontStyle = FontStyle.Bold;
            SetOffsets(txt.rectTransform, 6f, 2f, 6f, 2f);
            return btn;
        }

        private Image CreateOrderButton(Transform parent, Font font, string label, Vector2 pos, Color bg, Action onClick)
        {
            var border = CreateImage(parent, "OrderBorder_" + label, _pillSprite, new Color(0.45f, 0.42f, 0.36f, 0.5f));
            var brt = border.rectTransform;
            brt.anchorMin = Vector2.zero;
            brt.anchorMax = Vector2.zero;
            brt.pivot = Vector2.zero;
            brt.anchoredPosition = pos;
            brt.sizeDelta = new Vector2(90f, 44f);

            var img = CreateImage(brt, "Fill", _pillSprite, bg);
            SetOffsets(img.rectTransform, 2.5f, 2.5f, 2.5f, 2.5f);
            var btn = border.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener(() => onClick?.Invoke());
            var txt = CreateText(img.rectTransform, font, label, 16, TextAnchor.MiddleCenter, Color.white);
            txt.fontStyle = FontStyle.Bold;
            SetOffsets(txt.rectTransform, 4f, 2f, 4f, 2f);
            return border;
        }

        private HoldButtonHandler CreateCircleHoldButton(Transform parent, Font font, string title, string sub, Vector2 pos, float diameter, Color bg, out Image imgOut, out RectTransform rtOut)
        {
            var img = CreateImage(parent, "CircleBtn_" + title, _circleSprite, bg);
            var rt = img.rectTransform;
            rt.anchorMin = new Vector2(1f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(diameter, diameter);

            var ring = CreateImage(rt, "Ring", _ringSprite, new Color(0.96f, 0.82f, 0.46f, 0.85f));
            ring.raycastTarget = false;
            SetOffsets(ring.rectTransform, 0f, 0f, 0f, 0f);

            var tMain = CreateText(rt, font, title, diameter > 110f ? 26 : 21, TextAnchor.MiddleCenter, Color.white);
            tMain.fontStyle = FontStyle.Bold;
            tMain.raycastTarget = false;
            SetOffsets(tMain.rectTransform, 6f, 21f, 6f, 4f);

            var tSub = CreateText(rt, font, sub, 12, TextAnchor.MiddleCenter, new Color(0.98f, 0.90f, 0.72f, 0.92f));
            tSub.raycastTarget = false;
            SetOffsets(tSub.rectTransform, 6f, 10f, 6f, diameter * 0.48f);

            imgOut = img;
            rtOut = rt;
            return img.gameObject.AddComponent<HoldButtonHandler>();
        }

        private Button CreateCircleTapButton(Transform parent, Font font, string title, Vector2 pos, float diameter, Color bg, Action onClick)
        {
            var img = CreateImage(parent, "CircleTap_" + title, _circleSprite, bg);
            var rt = img.rectTransform;
            rt.anchorMin = new Vector2(1f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(diameter, diameter);

            var ring = CreateImage(rt, "Ring", _ringSprite, new Color(0.94f, 0.80f, 0.46f, 0.78f));
            ring.raycastTarget = false;
            SetOffsets(ring.rectTransform, 0f, 0f, 0f, 0f);

            var btn = img.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener(() => onClick?.Invoke());

            var tMain = CreateText(rt, font, title, 18, TextAnchor.MiddleCenter, Color.white);
            tMain.fontStyle = FontStyle.Bold;
            tMain.raycastTarget = false;
            SetOffsets(tMain.rectTransform, 4f, 4f, 4f, 4f);
            return btn;
        }
    }

    internal sealed class JoystickHandler : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
    {
        private RectTransform _bg;
        private RectTransform _knob;
        private float _radius;
        private Action<Vector2> _onChange;

        public void Init(RectTransform bg, RectTransform knob, float radius, Action<Vector2> onChange)
        {
            _bg = bg;
            _knob = knob;
            _radius = radius;
            _onChange = onChange;
        }

        public void OnPointerDown(PointerEventData eventData) => OnDrag(eventData);

        public void OnDrag(PointerEventData eventData)
        {
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_bg, eventData.position, eventData.pressEventCamera, out Vector2 local))
                return;
            Vector2 clamped = Vector2.ClampMagnitude(local, _radius);
            _knob.anchoredPosition = clamped;
            _onChange?.Invoke(clamped / _radius);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            _knob.anchoredPosition = Vector2.zero;
            _onChange?.Invoke(Vector2.zero);
        }
    }

    internal sealed class TouchDragHandler : MonoBehaviour, IDragHandler
    {
        public event Action<Vector2> OnDragDelta;
        public void OnDrag(PointerEventData eventData) => OnDragDelta?.Invoke(eventData.delta);
    }

    internal sealed class HoldButtonHandler : MonoBehaviour, IPointerDownHandler, IPointerUpHandler
    {
        public event Action<bool> OnHoldChanged;
        public void OnPointerDown(PointerEventData eventData) => OnHoldChanged?.Invoke(true);
        public void OnPointerUp(PointerEventData eventData) => OnHoldChanged?.Invoke(false);
    }
}
