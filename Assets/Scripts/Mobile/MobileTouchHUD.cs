using System;
using System.Collections.Generic;
using RiverMarch.Battle;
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

        public Canvas HudCanvas => _canvas;
        public RectTransform WorldOverlayLayer => _worldOverlayLayer;
        public Font UiFont => _uiFont;
        public Sprite WhiteSprite => _whiteSprite;
        public bool IsOverlayOpen => _victoryPanel != null && _victoryPanel.activeSelf;

        private Canvas _canvas;
        private RectTransform _worldOverlayLayer;
        private Font _uiFont;

        private RectTransform _joyBg;
        private RectTransform _joyKnob;
        private RectTransform _atkBtnRt;
        private Image _atkBtnImg;
        private Text _atkSubText;
        private Image _grdBtnImg;

        private Text _heroNameText;
        private Text _killText;
        private Image _hpFill;
        private Image _staminaFill;

        private Image _allyBarFill;
        private Text _armyCountText;
        private Text _orderBadgeText;
        private Text _fpsText;
        private Text _qualityBtnText;
        private Text _muteBtnText;
        private GameObject _victoryPanel;
        private Image _victoryBorderImg;
        private Text _victoryTitle;
        private Text _victorySub;
        private GameObject _victoryNextBtnGo;
        private RectTransform _victoryRestartBtnRt;
        private Text _victoryRestartBtnText;
        private bool _isDefeatPanel;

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
            bool overlayOpen = _victoryPanel != null && _victoryPanel.activeSelf;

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
                    if (kb.oKey.wasPressedThisFrame) OnCycleQuality?.Invoke();
                    if (kb.mKey.wasPressedThisFrame) OnToggleMute?.Invoke();
                    if (overlayOpen && (kb.rKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame))
                    {
                        if (_isDefeatPanel) OnRestartBattle?.Invoke();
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
                    : new Color(0.16f, 0.36f, 0.44f, 0.88f);
            }

            if (IsChargingAttack && !overlayOpen)
            {
                _attackHoldTime += udt;
                float c = AttackCharge01;
                if (_atkBtnRt != null)
                {
                    float s = 1f + c * 0.10f;
                    _atkBtnRt.localScale = new Vector3(s, s, 1f);
                }
                if (_atkBtnImg != null)
                {
                    _atkBtnImg.color = Color.Lerp(
                        new Color(0.74f, 0.24f, 0.16f, 0.92f),
                        new Color(0.95f, 0.56f, 0.14f, 0.98f),
                        c);
                }
            }
            else
            {
                if (_atkBtnRt != null) _atkBtnRt.localScale = Vector3.one;
                if (_atkBtnImg != null) _atkBtnImg.color = new Color(0.74f, 0.24f, 0.16f, 0.92f);
            }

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
                float s = 1f + _comboPop * 0.28f;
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
            if (_killText != null) _killText.text = $"斩敌 {kills}";
        }

        public void SetArmyCounts(int alliesAlive, int enemiesAlive, ArmyOrder order, int wave = 1)
        {
            int total = Mathf.Max(1, alliesAlive + enemiesAlive);
            if (_allyBarFill != null) _allyBarFill.fillAmount = (float)alliesAlive / total;
            if (_armyCountText != null) _armyCountText.text = $"第 {wave} 波 · 我军 {alliesAlive}  VS  敌军 {enemiesAlive}";
            if (_orderBadgeText != null)
            {
                string label = order switch
                {
                    ArmyOrder.Charge => "军令：全军冲锋",
                    ArmyOrder.Follow => "军令：紧随主将",
                    _ => "军令：结阵坚守"
                };
                _orderBadgeText.text = label;
            }
            HighlightOrder(order);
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
            if (_muteBtnText != null) _muteBtnText.text = muted ? "静音 (M)" : "音效 (M)";
        }

        public void SetAttackSubtitle(string subtitle)
        {
            if (_atkSubText != null) _atkSubText.text = subtitle;
        }

        public void TriggerHurtFlash(float alpha)
        {
            _hurtAlpha = Mathf.Clamp(Mathf.Max(_hurtAlpha, alpha), 0f, 0.28f);
            if (_hurtVignette != null)
            {
                _hurtVignette.color = new Color(0.84f, 0.08f, 0.06f, _hurtAlpha);
            }
        }

        public void SetBossBar(bool visible, string title, float hp01)
        {
            if (_bossBarGo == null) return;
            if (_bossBarGo.activeSelf != visible) _bossBarGo.SetActive(visible);
            if (!visible) return;
            if (_bossNameText != null) _bossNameText.text = title;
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
            if (FindAnyObjectByType<EventSystem>() != null) return;
            var es = new GameObject("EventSystem");
            es.AddComponent<EventSystem>();
            es.AddComponent<InputSystemUIInputModule>();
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
            _pillSprite = MakeRoundedRectSprite(96, 48, 16);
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
            float innerR = outerR - size * 0.065f;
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

        private static Sprite MakeRoundedRectSprite(int w, int h, int radius)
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
                    float dist = Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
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
            Rect sa = Screen.safeArea;
            float sw = Mathf.Max(1f, Screen.width);
            float sh = Mathf.Max(1f, Screen.height);
            safeRt.anchorMin = new Vector2(sa.x / sw, sa.y / sh);
            safeRt.anchorMax = new Vector2((sa.x + sa.width) / sw, (sa.y + sa.height) / sh);
            safeRt.offsetMin = Vector2.zero;
            safeRt.offsetMax = Vector2.zero;

            Font uiFont = LoadCjkFont();
            _uiFont = uiFont;

            // Right-half invisible touch camera orbit zone (behind buttons)
            var lookZone = CreateImage(safeRt, "LookZone", null, new Color(0f, 0f, 0f, 0f));
            lookZone.rectTransform.anchorMin = new Vector2(0.40f, 0f);
            lookZone.rectTransform.anchorMax = Vector2.one;
            lookZone.rectTransform.offsetMin = Vector2.zero;
            lookZone.rectTransform.offsetMax = Vector2.zero;
            var lookDrag = lookZone.gameObject.AddComponent<TouchDragHandler>();
            lookDrag.OnDragDelta += delta => _pendingTouchLook += delta * 0.25f;

            // 1. TOP-LEFT HERO STATUS CARD
            var heroCard = CreatePillPanel(safeRt, "HeroCard", new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(20f, -20f), new Vector2(300f, 88f), new Color(0.08f, 0.09f, 0.11f, 0.78f));
            heroCard.pivot = new Vector2(0f, 1f);
            heroCard.anchoredPosition = new Vector2(20f, -16f);

            _heroNameText = CreateText(heroCard, uiFont, "韩朔 · 北地游骑", 18, TextAnchor.UpperLeft, new Color(0.97f, 0.86f, 0.58f));
            _heroNameText.fontStyle = FontStyle.Bold;
            SetOffsets(_heroNameText.rectTransform, 14f, 44f, 96f, 10f);

            _killText = CreateText(heroCard, uiFont, "斩敌 0", 16, TextAnchor.UpperRight, new Color(0.98f, 0.68f, 0.42f));
            _killText.fontStyle = FontStyle.Bold;
            SetOffsets(_killText.rectTransform, 170f, 44f, 14f, 11f);

            // HP Bar
            CreateBar(heroCard, "HpBar", new Vector2(14f, 34f), new Vector2(272f, 13f), new Color(0.18f, 0.10f, 0.10f, 0.9f), new Color(0.84f, 0.24f, 0.18f, 1f), out _hpFill);
            // Stamina Bar
            CreateBar(heroCard, "StaminaBar", new Vector2(14f, 15f), new Vector2(272f, 9f), new Color(0.10f, 0.16f, 0.15f, 0.9f), new Color(0.28f, 0.78f, 0.64f, 1f), out _staminaFill);

            // 1B. COMPACT CIRCULAR TACTICAL RADAR (Top-Left below HeroCard)
            BuildRadar(safeRt, uiFont);

            // 2. TOP-CENTER BATTLE BALANCE BAR
            var battleCard = CreatePillPanel(safeRt, "BattleBar", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -16f), new Vector2(390f, 68f), new Color(0.08f, 0.09f, 0.11f, 0.78f));
            battleCard.pivot = new Vector2(0.5f, 1f);
            battleCard.anchoredPosition = new Vector2(0f, -16f);

            _armyCountText = CreateText(battleCard, uiFont, "第 1 波 · 我军 24  VS  敌军 28", 16, TextAnchor.UpperCenter, Color.white);
            _armyCountText.fontStyle = FontStyle.Bold;
            SetOffsets(_armyCountText.rectTransform, 10f, 30f, 10f, 6f);

            CreateBar(battleCard, "TroopBalance", new Vector2(24f, 26f), new Vector2(342f, 10f), new Color(0.76f, 0.22f, 0.18f, 0.95f), new Color(0.16f, 0.62f, 0.58f, 1f), out _allyBarFill);

            _orderBadgeText = CreateText(battleCard, uiFont, "军令：结阵坚守", 13, TextAnchor.LowerCenter, new Color(0.95f, 0.85f, 0.58f));
            SetOffsets(_orderBadgeText.rectTransform, 10f, 6f, 10f, 40f);

            // 2B. BOSS HP BAR (Top-Center below BattleBar, aligned to same 390px width)
            var bossBorder = CreatePillPanel(safeRt, "BossBar", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -92f), new Vector2(390f, 42f), new Color(0.86f, 0.24f, 0.18f, 0.92f));
            bossBorder.pivot = new Vector2(0.5f, 1f);
            bossBorder.anchoredPosition = new Vector2(0f, -92f);
            var bossInner = CreateImage(bossBorder, "Inner", _pillSprite, new Color(0.08f, 0.06f, 0.07f, 0.90f));
            bossInner.raycastTarget = false;
            SetOffsets(bossInner.rectTransform, 2f, 2f, 2f, 2f);
            _bossNameText = CreateText(bossInner.rectTransform, uiFont, "【敌将】李典", 14, TextAnchor.UpperCenter, new Color(1f, 0.86f, 0.58f));
            _bossNameText.fontStyle = FontStyle.Bold;
            _bossNameText.raycastTarget = false;
            SetOffsets(_bossNameText.rectTransform, 8f, 16f, 8f, 3f);
            CreateBar(bossInner.rectTransform, "BossHp", new Vector2(14f, 6f), new Vector2(358f, 11f), new Color(0.22f, 0.08f, 0.08f, 0.95f), new Color(0.92f, 0.20f, 0.16f, 1f), out _bossHpFill);
            _bossBarGo = bossBorder.gameObject;
            _bossBarGo.SetActive(false);

            // 2C. CINEMATIC TOAST BANNER (wave starts, orders, boss defeated)
            var bannerBorder = CreatePillPanel(safeRt, "ToastBanner", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -142f), new Vector2(450f, 42f), new Color(0.92f, 0.76f, 0.36f, 0.88f));
            bannerBorder.pivot = new Vector2(0.5f, 1f);
            bannerBorder.anchoredPosition = new Vector2(0f, -142f);
            bannerBorder.GetComponent<Image>().raycastTarget = false;
            var bannerBg = CreateImage(bannerBorder, "Inner", _pillSprite, new Color(0.07f, 0.08f, 0.10f, 0.86f));
            bannerBg.raycastTarget = false;
            SetOffsets(bannerBg.rectTransform, 2f, 2f, 2f, 2f);
            _bannerText = CreateText(bannerBg.rectTransform, uiFont, "", 20, TextAnchor.MiddleCenter, new Color(0.99f, 0.90f, 0.62f));
            _bannerText.fontStyle = FontStyle.Bold;
            _bannerText.raycastTarget = false;
            SetOffsets(_bannerText.rectTransform, 10f, 2f, 10f, 2f);
            _bannerGroup = bannerBorder.gameObject.AddComponent<CanvasGroup>();
            _bannerGroup.blocksRaycasts = false;
            _bannerGroup.interactable = false;
            _bannerGroup.alpha = 0f;
            bannerBorder.gameObject.SetActive(false);

            // 3. TOP-RIGHT UTILITY CLUSTER (FPS + Switch General + Quality)
            var fpsPill = CreatePillPanel(safeRt, "FpsPill", new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-20f, -16f), new Vector2(96f, 36f), new Color(0.08f, 0.09f, 0.11f, 0.76f));
            fpsPill.pivot = new Vector2(1f, 1f);
            fpsPill.anchoredPosition = new Vector2(-20f, -16f);
            _fpsText = CreateText(fpsPill, uiFont, "60 FPS", 16, TextAnchor.MiddleCenter, new Color(0.52f, 0.95f, 0.74f));
            _fpsText.fontStyle = FontStyle.Bold;
            SetOffsets(_fpsText.rectTransform, 4f, 2f, 4f, 2f);

            CreateTopPillButton(safeRt, uiFont, "换将 (Tab)", new Vector2(-124f, -16f), new Vector2(118f, 36f), new Color(0.48f, 0.36f, 0.16f, 0.88f), () => OnSwitchGeneral?.Invoke());
            var qBtn = CreateTopPillButton(safeRt, uiFont, "高·精画 60FPS", new Vector2(-20f, -60f), new Vector2(154f, 34f), new Color(0.14f, 0.18f, 0.22f, 0.84f), () => OnCycleQuality?.Invoke());
            _qualityBtnText = qBtn.GetComponentInChildren<Text>();
            var mBtn = CreateTopPillButton(safeRt, uiFont, "音效 (M)", new Vector2(-182f, -60f), new Vector2(88f, 34f), new Color(0.16f, 0.20f, 0.24f, 0.84f), () => OnToggleMute?.Invoke());
            _muteBtnText = mBtn.GetComponentInChildren<Text>();

            // 3B. LIVE COMBO COUNTER (Mid-Right, hidden below 2 hits)
            var comboGo = new GameObject("ComboCounter");
            comboGo.transform.SetParent(safeRt, false);
            _comboRt = comboGo.AddComponent<RectTransform>();
            _comboRt.anchorMin = new Vector2(1f, 0.5f);
            _comboRt.anchorMax = new Vector2(1f, 0.5f);
            _comboRt.pivot = new Vector2(1f, 0.5f);
            _comboRt.anchoredPosition = new Vector2(-36f, 68f);
            _comboRt.sizeDelta = new Vector2(120f, 76f);
            _comboText = CreateText(_comboRt, uiFont, "0\n连击", 32, TextAnchor.MiddleCenter, new Color(0.99f, 0.89f, 0.52f));
            _comboText.fontStyle = FontStyle.Bold;
            _comboText.lineSpacing = 0.82f;
            _comboText.raycastTarget = false;
            SetOffsets(_comboText.rectTransform, 0f, 0f, 0f, 0f);
            _comboGo = comboGo;
            _comboGo.SetActive(false);

            // 4. BOTTOM-LEFT VIRTUAL JOYSTICK (Circular Obsidian + Antique Gold Ring)
            var joyBgImg = CreateImage(safeRt, "JoystickBG", _circleSprite, new Color(0.07f, 0.09f, 0.11f, 0.54f));
            _joyBg = joyBgImg.rectTransform;
            _joyBg.anchorMin = Vector2.zero;
            _joyBg.anchorMax = Vector2.zero;
            _joyBg.pivot = new Vector2(0.5f, 0.5f);
            _joyBg.anchoredPosition = new Vector2(132f, 178f);
            _joyBg.sizeDelta = new Vector2(166f, 166f);

            var joyRing = CreateImage(_joyBg, "JoystickRing", _ringSprite, new Color(0.92f, 0.76f, 0.42f, 0.62f));
            joyRing.raycastTarget = false;
            SetOffsets(joyRing.rectTransform, 0f, 0f, 0f, 0f);

            var joyKnobImg = CreateImage(_joyBg, "JoystickKnob", _circleSprite, new Color(0.95f, 0.80f, 0.46f, 0.88f));
            joyKnobImg.raycastTarget = false;
            _joyKnob = joyKnobImg.rectTransform;
            _joyKnob.anchorMin = new Vector2(0.5f, 0.5f);
            _joyKnob.anchorMax = new Vector2(0.5f, 0.5f);
            _joyKnob.sizeDelta = new Vector2(62f, 62f);

            var joyHandler = _joyBg.gameObject.AddComponent<JoystickHandler>();
            joyHandler.Init(_joyBg, _joyKnob, 58f, v => _joyInput = v);

            // 5. BOTTOM-LEFT COMPACT ARMY ORDER PILLS
            _orderPillBorders = new Image[3];
            _orderPillBorders[0] = CreateOrderButton(safeRt, uiFont, "1 冲锋", new Vector2(26f, 24f), new Color(0.62f, 0.20f, 0.15f, 0.88f), () => IssueOrder(ArmyOrder.Charge));
            _orderPillBorders[1] = CreateOrderButton(safeRt, uiFont, "2 跟随", new Vector2(124f, 24f), new Color(0.14f, 0.44f, 0.42f, 0.88f), () => IssueOrder(ArmyOrder.Follow));
            _orderPillBorders[2] = CreateOrderButton(safeRt, uiFont, "3 坚守", new Vector2(222f, 24f), new Color(0.24f, 0.30f, 0.38f, 0.88f), () => IssueOrder(ArmyOrder.Hold));
            HighlightOrder(ArmyOrder.Hold);

            // 6. BOTTOM-RIGHT CIRCULAR COMBAT BUTTONS
            var atkBtn = CreateCircleHoldButton(safeRt, uiFont, "挥砍", "蓄力重劈", new Vector2(-114f, 114f), 132f, new Color(0.74f, 0.24f, 0.16f, 0.92f), out _atkBtnImg, out _atkBtnRt);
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

            var grdBtn = CreateCircleHoldButton(safeRt, uiFont, "格挡", "举兵弹反", new Vector2(-252f, 84f), 96f, new Color(0.16f, 0.36f, 0.44f, 0.88f), out _grdBtnImg, out _);
            grdBtn.OnHoldChanged += down => _touchGuarding = down;

            CreateCircleTapButton(safeRt, uiFont, "疾步", new Vector2(-216f, 206f), 78f, new Color(0.56f, 0.42f, 0.18f, 0.88f), () => OnDashPressed?.Invoke());

            // Subtle PC/Emulator keybind hint bar at very bottom center
            var hint = CreateText(safeRt, uiFont, "WASD 移动 · 左键/J/空格 挥砍 · F 重劈/齐射 · 右键视角 · K 格挡 · Shift 疾步 · Tab 换将 · 1/2/3 军令 · M 静音", 12, TextAnchor.LowerCenter, new Color(1f, 0.96f, 0.86f, 0.74f));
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
            var restartBtn = CreateCenterPillButton(vBg.rectTransform, uiFont, "重开本局", new Vector2(94f, 24f), new Vector2(160f, 46f), new Color(0.18f, 0.42f, 0.40f, 0.94f), () => OnRestartBattle?.Invoke());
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
            float half = (RadarSize - 1) * 0.5f;
            float maxR = half - 1.5f;
            for (int y = 0; y < RadarSize; y++)
            {
                float dy = y - half;
                float wz = (dy / maxR) * RadarWorldRange;
                for (int x = 0; x < RadarSize; x++)
                {
                    float dx = x - half;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    if (dist > half)
                    {
                        _radarBasePixels[y * RadarSize + x] = new Color32(0, 0, 0, 0);
                        continue;
                    }
                    if (dist > maxR)
                    {
                        _radarBasePixels[y * RadarSize + x] = new Color32(24, 30, 28, 220);
                        continue;
                    }
                    float wx = (dx / maxR) * RadarWorldRange;
                    bool onBridge = Mathf.Abs(wx - BattleTerrainHeight.BridgeCenterX) <= BattleTerrainHeight.BridgeHalfWidth + 0.4f
                                    && Mathf.Abs(wz - BattleTerrainHeight.BridgeCenterZ) <= BattleTerrainHeight.BridgeHalfLength;
                    bool inCreek = !onBridge && BattleTerrainHeight.SampleCreekSignedDist(wx, wz) <= 0.1f;
                    bool onRoad = !inCreek && !onBridge && BattleTerrainHeight.SampleRoadDistance(wx, wz) <= 2.6f;

                    if (onBridge)
                        _radarBasePixels[y * RadarSize + x] = new Color32(168, 128, 76, 230);
                    else if (inCreek)
                        _radarBasePixels[y * RadarSize + x] = new Color32(42, 92, 118, 220);
                    else if (onRoad)
                        _radarBasePixels[y * RadarSize + x] = new Color32(82, 72, 54, 210);
                    else
                        _radarBasePixels[y * RadarSize + x] = new Color32(24, 30, 28, 200);
                }
            }
            Array.Copy(_radarBasePixels, _radarPixels, _radarBasePixels.Length);
            _radarTex.SetPixels32(_radarPixels);
            _radarTex.Apply(false, false);

            var radarGo = new GameObject("TacticalRadar");
            radarGo.transform.SetParent(safeRt, false);
            var rrt = radarGo.AddComponent<RectTransform>();
            rrt.anchorMin = new Vector2(0f, 1f);
            rrt.anchorMax = new Vector2(0f, 1f);
            rrt.pivot = new Vector2(0f, 1f);
            rrt.anchoredPosition = new Vector2(24f, -114f);
            rrt.sizeDelta = new Vector2(124f, 124f);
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
            SetOffsets(nLbl.rectTransform, 0f, 94f, 0f, 8f);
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
                    float a = Mathf.SmoothStep(0.56f, 1.32f, d);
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
            fill.type = Image.Type.Filled;
            fill.fillMethod = Image.FillMethod.Horizontal;
            fill.fillOrigin = 0;
            fill.fillAmount = 1f;
            SetOffsets(fill.rectTransform, 4f, 2f, 4f, 2f);
            fillImg = fill;
            return rt;
        }

        private static Text CreateText(Transform parent, Font font, string content, int fontSize, TextAnchor align, Color color)
        {
            var go = new GameObject("Text");
            go.transform.SetParent(parent, false);
            var txt = go.AddComponent<Text>();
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
            SetOffsets(tMain.rectTransform, 6f, 16f, 6f, 4f);

            var tSub = CreateText(rt, font, sub, 12, TextAnchor.MiddleCenter, new Color(0.98f, 0.90f, 0.72f, 0.92f));
            tSub.raycastTarget = false;
            SetOffsets(tSub.rectTransform, 6f, 4f, 6f, diameter * 0.56f);

            imgOut = img;
            rtOut = rt;
            return img.gameObject.AddComponent<HoldButtonHandler>();
        }

        private void CreateCircleTapButton(Transform parent, Font font, string title, Vector2 pos, float diameter, Color bg, Action onClick)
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
