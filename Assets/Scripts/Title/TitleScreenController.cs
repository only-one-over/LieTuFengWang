using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using RiverMarch.Audio;
using RiverMarch.Campaign;
using RiverMarch.City;
using RiverMarch.Mobile;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace RiverMarch.Title
{
    /// <summary>
    /// Minimalist Three Kingdoms title screen backed by the ink-wash mountain valley illustration.
    /// Presents six focused actions: 新游戏, 继续游戏, 读取存档, 自定义战场 (BattleLab),
    /// 人物编辑 (3D CharacterForge), and 兵种编辑 (3D TroopForge).
    /// </summary>
    public sealed class TitleScreenController : MonoBehaviour
    {
        [SerializeField] private Camera showcaseCamera;
        [SerializeField] private Transform[] showcaseGenerals;

        private UiSkin _skin;
        private Canvas _canvas;
        private RectTransform _safe;
        private CampaignRuntime _runtime;
        private Text _statusText;
        private AudioSettingsPanel _audioPanel;
        private Text _audioBtnText;
        private RectTransform _bgRt;
        private GameObject _newGameModal;
        private GameObject _loadModal;
        private float _driftTime;

        public Canvas TitleCanvas => _canvas;

        private void Start()
        {
            Time.timeScale = 1f;
            Time.fixedDeltaTime = 0.02f;
            _runtime = CampaignRuntime.Ensure();
            _runtime.IsInWorldMap = false;
            GameAudioManager.Ensure().SetSceneAudio(BgmCue.Title, AmbienceCue.WindPlain, 1.0f);

            if (showcaseCamera == null) showcaseCamera = Camera.main;
            BuildUi();

            if (!Application.isEditor)
            {
                PrewarmSharedAssetsAsync(this.GetCancellationTokenOnDestroy()).Forget();
            }
        }

        private static async UniTaskVoid PrewarmSharedAssetsAsync(CancellationToken ct)
        {
            try
            {
                // Let the Title screen render smoothly first before background-warming heavy shared prefabs.
                await UniTask.Yield(PlayerLoopTiming.PostLateUpdate, ct);
                await ResourceCache.LoadAsync<GameObject>("ModularHero/CustomHero", ct);
                await ResourceCache.LoadAsync<GameObject>("HorsePro/ProWarHorse", ct);
                await ResourceCache.LoadAsync<GameObject>("Soldiers/Humanoid/Rider", ct);
                await ResourceCache.LoadAsync<GameObject>("Soldiers/Humanoid/Raider", ct);
                await ResourceCache.LoadAsync<CityBuildingCatalog>("City/CityBuildingCatalog", ct);
                await ResourceCache.LoadAsync<GameObject>("Soldiers/Humanoid/T2_Shield", ct);
                await ResourceCache.LoadAsync<GameObject>("Soldiers/Humanoid/T1_Militia", ct);
                await ResourceCache.LoadAsync<RiverMarch.Battle.Arsenal>("RiverMarch/Arsenal", ct);
                await ResourceCache.LoadAsync<RiverMarch.Battle.ModularHeroBatCatalog>(RiverMarch.Battle.ModularHeroBatCatalog.ResourcePath, ct);
            }
            catch (OperationCanceledException)
            {
                // Title exited before prewarm finished; remaining assets will load on demand and cache.
            }
        }

        private void OnDestroy()
        {
            _audioPanel?.Dispose();
            _skin?.Dispose();
            if (_canvas != null) Destroy(_canvas.gameObject);
        }

        private void Update()
        {
            var kb = Keyboard.current;
            if (kb != null && kb.escapeKey.wasPressedThisFrame)
            {
                if (_newGameModal != null && _newGameModal.activeSelf) _newGameModal.SetActive(false);
                else if (_loadModal != null && _loadModal.activeSelf) _loadModal.SetActive(false);
                else if (_audioPanel != null && _audioPanel.IsOpen) _audioPanel.Close();
            }

            if (_bgRt != null)
            {
                _driftTime += Time.unscaledDeltaTime;
                float px = Mathf.Sin(_driftTime * 0.14f) * 14f;
                float py = Mathf.Sin(_driftTime * 0.19f) * 6f;
                _bgRt.anchoredPosition = new Vector2(px, py);
            }
        }

        public void BuildUiForPreview()
        {
            if (_canvas != null) return;
            BuildUi();
        }

        private void BuildUi()
        {
            _skin = new UiSkin();
            _canvas = _skin.CreateCanvas("TitleCanvas", out _safe, 10);

            // Full-bleed painterly ink-wash mountain valley backdrop with aspect-preserving cover fit & drift margin
            Texture2D bgTex = Resources.Load<Texture2D>("Title/TitleBg");
            var bgFrameGo = new GameObject("TitleBackdropFrame");
            bgFrameGo.transform.SetParent(_canvas.transform, false);
            bgFrameGo.transform.SetAsFirstSibling();
            var bgFrameRt = bgFrameGo.AddComponent<RectTransform>();
            bgFrameRt.anchorMin = Vector2.zero;
            bgFrameRt.anchorMax = Vector2.one;
            bgFrameRt.offsetMin = new Vector2(-36f, -20f);
            bgFrameRt.offsetMax = new Vector2(36f, 20f);
            _bgRt = bgFrameRt;

            var bgGo = new GameObject("TitleBackdropArt");
            bgGo.transform.SetParent(bgFrameGo.transform, false);
            var bgRt = bgGo.AddComponent<RectTransform>();
            bgRt.anchorMin = Vector2.zero;
            bgRt.anchorMax = Vector2.one;
            bgRt.offsetMin = Vector2.zero;
            bgRt.offsetMax = Vector2.zero;
            var bgImg = bgGo.AddComponent<RawImage>();
            bgImg.texture = bgTex;
            bgImg.color = bgTex != null ? new Color(0.95f, 0.92f, 0.87f, 1f) : new Color(0.06f, 0.055f, 0.05f, 1f);
            bgImg.raycastTarget = false;
            var fitter = bgGo.AddComponent<AspectRatioFitter>();
            fitter.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
            fitter.aspectRatio = bgTex != null && bgTex.height > 0 ? bgTex.width / (float)bgTex.height : (16f / 9f);

            // Edge-to-edge ink-wash scrims on canvas root so notch/cutout areas never show a bright vertical seam
            Sprite leftGrad = MakeHorizontalGradient(96, new Color(0.03f, 0.025f, 0.02f, 0.88f), new Color(0.03f, 0.025f, 0.02f, 0.0f));
            Image leftBand = _skin.Img(_canvas.transform, "LeftScrim", leftGrad, Color.white);
            leftBand.transform.SetSiblingIndex(1);
            leftBand.rectTransform.anchorMin = Vector2.zero;
            leftBand.rectTransform.anchorMax = new Vector2(0.56f, 1f);
            leftBand.rectTransform.offsetMin = Vector2.zero;
            leftBand.rectTransform.offsetMax = Vector2.zero;

            // Subtle bottom vignette for crisp footer readability
            Sprite botGrad = MakeVerticalGradient(48, new Color(0.02f, 0.018f, 0.015f, 0.0f), new Color(0.02f, 0.018f, 0.015f, 0.72f));
            Image botBand = _skin.Img(_canvas.transform, "BottomScrim", botGrad, Color.white);
            botBand.transform.SetSiblingIndex(2);
            botBand.rectTransform.anchorMin = Vector2.zero;
            botBand.rectTransform.anchorMax = new Vector2(1f, 0.16f);
            botBand.rectTransform.offsetMin = Vector2.zero;
            botBand.rectTransform.offsetMax = Vector2.zero;

            // Save peek
            string peekErr = "";
            CampaignState saved = Application.isPlaying && _runtime != null && _runtime.HasSave()
                ? _runtime.PeekSave(out peekErr)
                : null;

            // Left-aligned vertical title & minimalist AAA editorial ink-wash menu (lets the valley painting breathe!)
            const float leftX = 82f;

            Text kicker = _skin.Label(_safe, "四 境 烽 烟   ·   群 雄 逐 鹿", 14, new Color(UiSkin.Brass.r, UiSkin.Brass.g, UiSkin.Brass.b, 0.88f), TextAnchor.UpperLeft, false, false);
            UiSkin.AnchorRect(kicker.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(leftX + 4f, 228f), new Vector2(420f, 24f));

            Text title = _skin.DisplayLabel(_safe, "裂土封王", 92, new Color(0.96f, 0.92f, 0.83f, 1f), TextAnchor.UpperLeft, true);
            UiSkin.AnchorRect(title.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(leftX, 178f), new Vector2(440f, 102f));

            RectTransform seal = _skin.SealBadge(_safe, "王", 40f, UiSkin.SealRed);
            UiSkin.AnchorRect(seal, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(leftX + 382f, 164f), new Vector2(40f, 40f));

            // Tapered antique-gold hairline rule beneath title
            Sprite ruleFade = MakeHorizontalGradient(96, new Color(UiSkin.Brass.r, UiSkin.Brass.g, UiSkin.Brass.b, 0.88f), new Color(UiSkin.Brass.r, UiSkin.Brass.g, UiSkin.Brass.b, 0.0f));
            Image rule = _skin.Img(_safe, "TitleRule", ruleFade, Color.white);
            UiSkin.AnchorRect(rule.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(leftX, 104f), new Vector2(360f, 1.5f));

            // Six minimalist borderless brush-wash menu items (Total War: Three Kingdoms / Ghost of Tsushima style!)
            const float btnW = 308f;
            const float btnH = 44f;
            const float stepY = 51f;
            const float startY = 56f;

            Sprite primaryWash = MakeHorizontalGradient(96, new Color(0.54f, 0.14f, 0.10f, 0.72f), new Color(0.54f, 0.14f, 0.10f, 0.0f));
            Sprite idleWash = MakeHorizontalGradient(96, new Color(0.06f, 0.05f, 0.04f, 0.42f), new Color(0.06f, 0.05f, 0.04f, 0.0f));

            MakeEditorialMenuItem("新 游 戏", "起兵称雄", leftX, startY, btnW, btnH, true, true, primaryWash, OpenNewGameModal);

            bool hasSave = saved != null;
            MakeEditorialMenuItem("继 续 游 戏", hasSave ? $"第 {saved.day} 日" : "无档", leftX, startY - stepY, btnW, btnH, false, hasSave, idleWash, OnContinueClicked);

            MakeEditorialMenuItem("读 取 存 档", "卷宗", leftX, startY - stepY * 2f, btnW, btnH, false, true, idleWash, () => OpenLoadModal(saved, peekErr));

            MakeEditorialMenuItem("自 定 义 战 场", "演武", leftX, startY - stepY * 3f, btnW, btnH, false, true, idleWash, RiverMarch.Battle.LabPlan.Enter);

            MakeEditorialMenuItem("人 物 编 辑", "塑形", leftX, startY - stepY * 4f, btnW, btnH, false, true, idleWash, RiverMarch.Battle.CharacterForgeController.Enter);

            MakeEditorialMenuItem("兵 种 编 辑", "校兵", leftX, startY - stepY * 5f, btnW, btnH, false, true, idleWash, RiverMarch.Battle.TroopForgeController.Enter);

            _statusText = _skin.Label(_safe, "裂土封王  ·  圣冠 · 曜石 · 绯岚 · 霜牙", 13, new Color(UiSkin.Muted.r, UiSkin.Muted.g, UiSkin.Muted.b, 0.68f), TextAnchor.MiddleLeft, false, false);
            UiSkin.AnchorRect(_statusText.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(32f, 18f), new Vector2(460f, 24f));

            // Quiet, sleek top-right audio link
            Button audioBtn = _skin.Btn(_safe, "音量", new Color(0.08f, 0.07f, 0.06f, 0.55f), () =>
            {
                if (_audioPanel == null) _audioPanel = new AudioSettingsPanel(_skin, _safe, SyncAudioButton);
                _audioPanel.Toggle();
            }, 14, UiSkin.Parchment, new Color(UiSkin.BrassDim.r, UiSkin.BrassDim.g, UiSkin.BrassDim.b, 0.55f));
            _audioBtnText = audioBtn.GetComponentInChildren<Text>();
            UiSkin.AnchorRect((RectTransform)audioBtn.transform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-28f, -20f), new Vector2(74f, 32f));
            if (Application.isPlaying) SyncAudioButton();

            BuildNewGameModal(hasSave);
            BuildLoadModal(saved, peekErr);
        }

        private void MakeEditorialMenuItem(string label, string hint, float x, float y, float w, float h, bool primary, bool interactable, Sprite washSprite, UnityEngine.Events.UnityAction onClick)
        {
            var go = new GameObject("Menu_" + label);
            go.transform.SetParent(_safe, false);
            var rt = go.AddComponent<RectTransform>();
            UiSkin.AnchorRect(rt, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(x, y), new Vector2(w, h));

            var bg = go.AddComponent<Image>();
            bg.sprite = washSprite;
            bg.color = interactable ? Color.white : new Color(1f, 1f, 1f, 0.35f);
            bg.raycastTarget = interactable;

            // Thin vertical accent bar (bright antique gold for primary, whisper bronze for secondary)
            var barGo = new GameObject("Accent");
            barGo.transform.SetParent(go.transform, false);
            var bar = barGo.AddComponent<Image>();
            bar.color = primary ? UiSkin.BrassBright : (interactable ? new Color(UiSkin.Brass.r, UiSkin.Brass.g, UiSkin.Brass.b, 0.45f) : new Color(0.4f, 0.38f, 0.35f, 0.25f));
            bar.raycastTarget = false;
            var barRt = bar.rectTransform;
            barRt.anchorMin = new Vector2(0f, 0.14f);
            barRt.anchorMax = new Vector2(0f, 0.86f);
            barRt.pivot = new Vector2(0f, 0.5f);
            barRt.anchoredPosition = Vector2.zero;
            barRt.sizeDelta = new Vector2(primary ? 3.5f : 2f, 0f);

            // Whisper bottom hairline fading out to the right
            var lineGo = new GameObject("Rule");
            lineGo.transform.SetParent(go.transform, false);
            var line = lineGo.AddComponent<Image>();
            line.sprite = MakeHorizontalGradient(64, new Color(UiSkin.Brass.r, UiSkin.Brass.g, UiSkin.Brass.b, primary ? 0.55f : 0.22f), new Color(UiSkin.Brass.r, UiSkin.Brass.g, UiSkin.Brass.b, 0f));
            line.raycastTarget = false;
            var lineRt = line.rectTransform;
            lineRt.anchorMin = new Vector2(0f, 0f);
            lineRt.anchorMax = new Vector2(1f, 0f);
            lineRt.pivot = new Vector2(0f, 0f);
            lineRt.anchoredPosition = Vector2.zero;
            lineRt.sizeDelta = new Vector2(0f, 1f);

            // Left-aligned calligraphy display text
            Color textCol = !interactable ? new Color(0.55f, 0.52f, 0.48f, 0.65f)
                          : (primary ? new Color(1.0f, 0.96f, 0.88f, 1f) : new Color(0.92f, 0.87f, 0.77f, 0.96f));
            Text mainTxt = _skin.DisplayLabel(rt, label, primary ? 28 : 25, textCol, TextAnchor.MiddleLeft, true);
            mainTxt.rectTransform.anchorMin = Vector2.zero;
            mainTxt.rectTransform.anchorMax = Vector2.one;
            mainTxt.rectTransform.offsetMin = new Vector2(20f, 0f);
            mainTxt.rectTransform.offsetMax = new Vector2(-88f, 0f);

            // Quiet right-side subtitle hint
            if (!string.IsNullOrEmpty(hint))
            {
                Color hintCol = interactable ? new Color(UiSkin.Brass.r, UiSkin.Brass.g, UiSkin.Brass.b, primary ? 0.85f : 0.56f) : new Color(0.48f, 0.45f, 0.42f, 0.5f);
                Text hintTxt = _skin.Label(rt, hint, 12, hintCol, TextAnchor.MiddleRight, false, false);
                hintTxt.rectTransform.anchorMin = Vector2.zero;
                hintTxt.rectTransform.anchorMax = Vector2.one;
                hintTxt.rectTransform.offsetMin = new Vector2(140f, 0f);
                hintTxt.rectTransform.offsetMax = new Vector2(-14f, 0f);
            }

            if (interactable)
            {
                var btn = go.AddComponent<Button>();
                btn.targetGraphic = bg;
                var cols = btn.colors;
                cols.normalColor = Color.white;
                cols.highlightedColor = new Color(1.30f, 1.18f, 1.05f, 1f);
                cols.pressedColor = new Color(0.85f, 0.78f, 0.70f, 1f);
                cols.fadeDuration = 0.12f;
                btn.colors = cols;
                btn.onClick.AddListener(onClick);
            }
        }

        private PlayerCulture _selectedCulture = PlayerCulture.Crownhold;

        private void BuildNewGameModal(bool hasSave)
        {
            _newGameModal = new GameObject("NewGameModal");
            _newGameModal.transform.SetParent(_safe, false);
            var root = _newGameModal.AddComponent<RectTransform>();
            UiSkin.Stretch(root);

            Image dim = _skin.Img(root, "Dim", _skin.White, UiSkin.DimScrim, true);
            UiSkin.Stretch(dim.rectTransform);
            var dimBtn = dim.gameObject.AddComponent<Button>();
            dimBtn.transition = Selectable.Transition.None;
            dimBtn.onClick.AddListener(() => _newGameModal.SetActive(false));

            RectTransform panel = _skin.Box(root, "PickerPanel", UiSkin.LacquerSolid, UiSkin.BrassDim, 1.6f, true);
            UiSkin.AnchorRect((RectTransform)panel.parent, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(820f, 500f));

            Text stepBadge = _skin.Label(panel, "一 · 择邦    二 · 塑形    三 · 授艺", 13, UiSkin.Brass, TextAnchor.MiddleCenter, true, false);
            UiSkin.AnchorRect(stepBadge.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -14f), new Vector2(460f, 22f));

            Text head = _skin.DisplayLabel(panel, "择 邦 起 兵", 32, UiSkin.Parchment, TextAnchor.MiddleCenter, true);
            UiSkin.AnchorRect(head.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -38f), new Vector2(480f, 40f));

            Button closeBtn = _skin.Btn(panel, "关闭", UiSkin.Slate, () => _newGameModal.SetActive(false), 14, UiSkin.Muted, UiSkin.BrassDim);
            UiSkin.AnchorRect((RectTransform)closeBtn.transform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-18f, -18f), new Vector2(74f, 32f));

            CultureDef[] cultures = HeroProgressionSystem.Cultures;
            var cardBtns = new Button[cultures.Length];
            Text detailText = _skin.Label(panel, "", 14, UiSkin.BrassBright, TextAnchor.MiddleCenter, false, true);
            UiSkin.AnchorRect(detailText.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 80f), new Vector2(760f, 48f));

            void RefreshCultureCards()
            {
                CultureDef cur = HeroProgressionSystem.GetCulture(_selectedCulture);
                for (int k = 0; k < cultures.Length; k++)
                {
                    bool sel = cultures[k].Culture == _selectedCulture;
                    if (cardBtns[k] != null && cardBtns[k].targetGraphic != null)
                        cardBtns[k].targetGraphic.color = sel ? UiSkin.GoldBtn : UiSkin.LacquerCard;
                }
                string attrStr = BuildCultureAttrText(cur);
                detailText.text = $"<b><color=#F5D694>{cur.Name}</color></b>（{cur.Title}）  ·  初始部众：步 {cur.StartInfantry} · 骑 {cur.StartCavalry} · 弓 {cur.StartArcher}  ·  出身属性：{attrStr}\n<color=#E6D7B8>{cur.Lore}</color>";
            }

            // 2x2 Culture Selection Cards
            const float cardW = 376f;
            const float cardH = 122f;
            for (int i = 0; i < cultures.Length; i++)
            {
                CultureDef cd = cultures[i];
                int col = i % 2;
                int row = i / 2;
                float cx = (col == 0 ? -1f : 1f) * (cardW * 0.5f + 10f);
                float cy = (row == 0 ? 1f : -1f) * (cardH * 0.5f + 8f) + 22f;

                string label = $"<b><size=17>{cd.Name}</size></b>  <size=12><color=#D8C59B>{cd.Title}</color></size>\n"
                             + $"<size=13><color=#F5D694>{cd.BonusSummary}</color></size>\n"
                             + $"<size=12><color=#B8AFA0>初始部众：步{cd.StartInfantry} 骑{cd.StartCavalry} 弓{cd.StartArcher} · 专长【{HeroProgressionSystem.SkillName(cd.SignatureSkill)}】</color></size>";

                cardBtns[i] = _skin.Btn(panel, label, cd.Culture == _selectedCulture ? UiSkin.GoldBtn : UiSkin.LacquerCard, () =>
                {
                    _selectedCulture = cd.Culture;
                    RefreshCultureCards();
                }, 13, UiSkin.Parchment, UiSkin.BrassDim);
                var btnTxt = cardBtns[i].GetComponentInChildren<Text>();
                if (btnTxt != null)
                {
                    btnTxt.alignment = TextAnchor.MiddleLeft;
                    UiSkin.SetOffsets(btnTxt.rectTransform, 16f, 8f, 14f, 8f);
                }
                UiSkin.AnchorRect((RectTransform)cardBtns[i].transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(cx, cy), new Vector2(cardW, cardH));
            }

            RefreshCultureCards();

            Button quickBtn = _skin.Btn(panel, "直接起兵", UiSkin.Slate, () => OnStartCultureQuick(_selectedCulture), 15, UiSkin.Parchment, UiSkin.BrassDim);
            UiSkin.AnchorRect((RectTransform)quickBtn.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(-150f, 22f), new Vector2(236f, 44f));

            string nextTxt = hasSave ? "塑形起兵（覆档）" : "下一步 · 塑形";
            Button nextBtn = _skin.Btn(panel, nextTxt, UiSkin.SealRed, () =>
            {
                GameAudioManager.FindExisting()?.PlayUi(UiSoundKind.Recruit);
                RiverMarch.Battle.CharacterForgeController.EnterNewGame(_selectedCulture);
            }, 17, UiSkin.Parchment, UiSkin.Brass);
            UiSkin.AnchorRect((RectTransform)nextBtn.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(142f, 22f), new Vector2(276f, 44f));

            _newGameModal.SetActive(false);
        }

        private static string BuildCultureAttrText(CultureDef cd)
        {
            var sb = new System.Text.StringBuilder();
            for (int a = 0; a < 4; a++)
            {
                if (cd.BaseAttrBonus[a] <= 0) continue;
                if (sb.Length > 0) sb.Append(" · ");
                sb.Append($"{HeroProgressionSystem.AttributeName((HeroAttributeKind)a)} +{cd.BaseAttrBonus[a]}");
            }
            return sb.Length > 0 ? sb.ToString() : "均衡";
        }

        private void BuildLoadModal(CampaignState saved, string peekErr)
        {
            _loadModal = new GameObject("LoadGameModal");
            _loadModal.transform.SetParent(_safe, false);
            var root = _loadModal.AddComponent<RectTransform>();
            UiSkin.Stretch(root);

            Image dim = _skin.Img(root, "Dim", _skin.White, UiSkin.DimScrim, true);
            UiSkin.Stretch(dim.rectTransform);
            var dimBtn = dim.gameObject.AddComponent<Button>();
            dimBtn.transition = Selectable.Transition.None;
            dimBtn.onClick.AddListener(() => _loadModal.SetActive(false));

            RectTransform panel = _skin.Box(root, "LoadPanel", UiSkin.LacquerSolid, UiSkin.BrassDim, 1.5f, true);
            UiSkin.AnchorRect((RectTransform)panel.parent, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(540f, 250f));

            Text head = _skin.DisplayLabel(panel, "存 档 卷 宗", 30, UiSkin.Parchment, TextAnchor.MiddleCenter, true);
            UiSkin.AnchorRect(head.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -18f), new Vector2(300f, 40f));

            string body;
            if (saved != null)
            {
                OfficerDef off = CampaignCatalog.FindOfficer(saved.player.name);
                body = $"自动存档  ·  {off.Name}（{saved.player.name}）\n第 {saved.day} 日   平匪 {saved.victories}   兵力 {saved.player.troops.Total}   军资 {saved.player.gold}";
            }
            else if (!string.IsNullOrEmpty(peekErr))
            {
                body = peekErr;
            }
            else
            {
                body = "暂无存档卷宗。";
            }

            Text info = _skin.Label(panel, body, 16, saved != null ? UiSkin.Parchment : UiSkin.Muted, TextAnchor.MiddleCenter, false, true);
            UiSkin.AnchorRect(info.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, 6f), new Vector2(460f, 76f));

            if (saved != null)
            {
                Button goBtn = _skin.Btn(panel, "读取此档", UiSkin.SealRed, OnContinueClicked, 17, UiSkin.Parchment, UiSkin.Brass);
                UiSkin.AnchorRect((RectTransform)goBtn.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(-84f, 24f), new Vector2(150f, 42f));

                Button closeBtn = _skin.Btn(panel, "关闭", UiSkin.Slate, () => _loadModal.SetActive(false), 16, UiSkin.Muted, UiSkin.BrassDim);
                UiSkin.AnchorRect((RectTransform)closeBtn.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(84f, 24f), new Vector2(150f, 42f));
            }
            else
            {
                Button closeBtn = _skin.Btn(panel, "关闭", UiSkin.Slate, () => _loadModal.SetActive(false), 16, UiSkin.Parchment, UiSkin.BrassDim);
                UiSkin.AnchorRect((RectTransform)closeBtn.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 24f), new Vector2(160f, 42f));
            }

            _loadModal.SetActive(false);
        }

        private void OpenNewGameModal()
        {
            if (_loadModal != null) _loadModal.SetActive(false);
            if (_newGameModal != null) _newGameModal.SetActive(true);
        }

        private void OpenLoadModal(CampaignState saved, string peekErr)
        {
            if (_newGameModal != null) _newGameModal.SetActive(false);
            if (_loadModal != null) _loadModal.SetActive(true);
        }

        private void SyncAudioButton()
        {
            if (_audioBtnText == null) return;
            GameAudioManager mgr = GameAudioManager.FindExisting();
            _audioBtnText.text = mgr != null && mgr.IsMuted ? "静音" : "音量";
        }

        private static Sprite MakeVerticalGradient(int height, Color topColor, Color bottomColor)
        {
            var tex = new Texture2D(1, height, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            for (int y = 0; y < height; y++)
            {
                float t = Mathf.SmoothStep(0f, 1f, y / (float)(height - 1));
                tex.SetPixel(0, y, Color.Lerp(bottomColor, topColor, t));
            }
            tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, 1, height), new Vector2(0.5f, 0.5f), 100f);
        }

        private static Sprite MakeHorizontalGradient(int width, Color leftColor, Color rightColor)
        {
            var tex = new Texture2D(width, 1, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            for (int x = 0; x < width; x++)
            {
                float t = Mathf.SmoothStep(0f, 1f, x / (float)(width - 1));
                tex.SetPixel(x, 0, Color.Lerp(leftColor, rightColor, t));
            }
            tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, width, 1), new Vector2(0.5f, 0.5f), 100f);
        }

        private void OnContinueClicked()
        {
            if (_runtime == null) return;
            GameAudioManager.FindExisting()?.PlayUi(UiSoundKind.March);
            if (!_runtime.ContinueCampaign(out string err) && _statusText != null)
            {
                _statusText.color = new Color(1f, 0.55f, 0.45f);
                _statusText.text = err;
            }
        }

        private void OnStartCultureQuick(PlayerCulture culture)
        {
            GameAudioManager.FindExisting()?.PlayUi(UiSoundKind.Recruit);
            _runtime?.StartNewCampaign(culture, null);
        }
    }
}
