using System;
using System.Collections.Generic;
using RiverMarch.Audio;
using RiverMarch.Battle;
using RiverMarch.Campaign;
using RiverMarch.Mobile;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace RiverMarch.Dialogue
{
    /// <summary>
    /// Bottom Horizontal Dialogue Theater (Bannerlord + AVG hybrid, SafeArea aware):
    /// - Left 3D Player Portrait & Right 3D Lord/NPC Portrait with active-speaker highlight/dimming
    /// - Bottom full-width lacquer dialogue bar with faction tag, speaker title, live relation badge,
    ///   rich-text-safe typewriter effect, and tap-to-complete / tap-to-continue
    /// - Center-floating 1- or 2-column choice cards with category badges & subtitles (zero portrait overlap)
    /// </summary>
    public sealed class DialogueTheaterView : IDisposable
    {
        private const float CharsPerSecond = 54f;

        private readonly UiSkin _skin;
        private readonly DialogueRunner _runner = new();
        private readonly Dictionary<string, Texture2D> _npcPortraits = new(StringComparer.Ordinal);
        private Texture2D _playerPortrait;

        private GameObject _root;
        private RectTransform _leftFrame;
        private Image _leftBorder;
        private RawImage _leftPortraitImg;
        private Text _leftCaption;

        private RectTransform _rightFrame;
        private Image _rightBorder;
        private RawImage _rightPortraitImg;
        private Text _rightCaption;
        private Image _rightFactionStrip;

        private RectTransform _choicesHost;
        private Text _factionBadgeText;
        private Image _factionBadgeBg;
        private Text _speakerNameText;
        private Text _speakerTitleText;
        private Text _relationTagText;
        private Button _closeBtn;
        private Text _bodyText;
        private Text _continueHintText;

        private string _fullText = "";
        private float _typeElapsed;
        private bool _typingDone = true;
        private bool _hasChoices;
        private string _currentRightKey = "";
        private bool _disposed;

        public bool IsOpen => _root != null && _root.activeSelf && _runner.IsActive;
        public DialogueRunner Runner => _runner;

        public DialogueTheaterView(UiSkin skin, RectTransform safeParent)
        {
            _skin = skin ?? throw new ArgumentNullException(nameof(skin));
            _runner.OnNodePresented += PresentNode;
            _runner.OnClosed += HandleRunnerClosed;
            BuildUi(safeParent);
        }

        public void Open(DialogueGraph graph, DialogueContext context)
        {
            if (_disposed || graph == null) return;
            EnsurePlayerPortrait();
            _root.SetActive(true);
            _root.transform.SetAsLastSibling();
            _currentRightKey = "";
            ApplyRightPortrait(graph.DefaultRightPortraitKey, graph.DefaultRightPortraitRecipe, graph.DefaultRightFaction);
            _runner.Start(graph, context);
        }

        public void Close()
        {
            if (_runner.IsActive) _runner.Close();
            else if (_root != null) _root.SetActive(false);
        }

        public void Tick(float unscaledDt)
        {
            if (!IsOpen) return;

            if (!_typingDone)
            {
                _typeElapsed += unscaledDt;
                int visibleChars = Mathf.FloorToInt(_typeElapsed * CharsPerSecond);
                string sliced = SliceRichText(_fullText, visibleChars, out bool finished);
                if (_bodyText != null) _bodyText.text = sliced;
                if (finished)
                {
                    _typingDone = true;
                    UpdateContinueHint();
                }
            }

            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.spaceKey.wasPressedThisFrame || kb.enterKey.wasPressedThisFrame)
                    OnDialogueSurfaceClicked();
                else if (kb.escapeKey.wasPressedThisFrame && _runner.Context != null && _runner.Context.CloseAllowed)
                    Close();
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _runner.OnNodePresented -= PresentNode;
            _runner.OnClosed -= HandleRunnerClosed;
            if (_playerPortrait != null)
            {
                UnityEngine.Object.Destroy(_playerPortrait);
                _playerPortrait = null;
            }
            foreach (var kv in _npcPortraits)
            {
                if (kv.Value != null) UnityEngine.Object.Destroy(kv.Value);
            }
            _npcPortraits.Clear();
            if (_root != null)
            {
                UnityEngine.Object.Destroy(_root);
                _root = null;
            }
        }

        private void BuildUi(RectTransform parent)
        {
            _root = new GameObject("DialogueTheater");
            _root.transform.SetParent(parent, false);
            var rootRt = _root.AddComponent<RectTransform>();
            UiSkin.Stretch(rootRt);

            // Subtle dark scrim keeping 3D WorldMap / City visible in upper screen
            Image scrim = _skin.Img(rootRt, "Scrim", _skin.White, new Color(0.03f, 0.028f, 0.024f, 0.56f), true);
            UiSkin.Stretch(scrim.rectTransform);
            var scrimBtn = scrim.gameObject.AddComponent<Button>();
            scrimBtn.transition = Selectable.Transition.None;
            scrimBtn.onClick.AddListener(OnDialogueSurfaceClicked);

            // Left Bust Portrait (Player)
            BuildPortraitFrame(rootRt, "LeftPortrait", isLeft: true, out _leftFrame, out _leftBorder, out _leftPortraitImg, out _leftCaption, out _);

            // Right Bust Portrait (Lord / NPC)
            BuildPortraitFrame(rootRt, "RightPortrait", isLeft: false, out _rightFrame, out _rightBorder, out _rightPortraitImg, out _rightCaption, out _rightFactionStrip);

            // Choices container centered between portraits, rising cleanly above the bottom bar
            var choicesGo = new GameObject("ChoicesHost");
            choicesGo.transform.SetParent(rootRt, false);
            _choicesHost = choicesGo.AddComponent<RectTransform>();
            _choicesHost.anchorMin = new Vector2(0f, 0f);
            _choicesHost.anchorMax = new Vector2(1f, 0f);
            _choicesHost.pivot = new Vector2(0.5f, 0f);
            _choicesHost.offsetMin = new Vector2(214f, 228f);
            _choicesHost.offsetMax = new Vector2(-214f, 590f);

            var vlg = choicesGo.AddComponent<VerticalLayoutGroup>();
            vlg.childAlignment = TextAnchor.LowerCenter;
            vlg.spacing = 8f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            // Bottom Horizontal Dialogue Bar (y: 14..216, full safe width minus 20px margins)
            RectTransform barInner = _skin.Box(rootRt, "DialogueBar", new Color(0.068f, 0.058f, 0.049f, 0.96f), UiSkin.Brass, 1.8f, true);
            var barOuter = (RectTransform)barInner.parent;
            barOuter.anchorMin = new Vector2(0f, 0f);
            barOuter.anchorMax = new Vector2(1f, 0f);
            barOuter.pivot = new Vector2(0.5f, 0f);
            barOuter.offsetMin = new Vector2(20f, 14f);
            barOuter.offsetMax = new Vector2(-20f, 216f);

            // Top brass accent strip
            Image topInlay = _skin.Img(barInner, "TopInlay", _skin.White, UiSkin.BrassBright, false);
            topInlay.rectTransform.anchorMin = new Vector2(0f, 1f);
            topInlay.rectTransform.anchorMax = new Vector2(1f, 1f);
            topInlay.rectTransform.pivot = new Vector2(0.5f, 1f);
            topInlay.rectTransform.offsetMin = new Vector2(16f, -2.5f);
            topInlay.rectTransform.offsetMax = new Vector2(-16f, 0f);

            // Tapping anywhere on the dialogue bar skips typewriter or advances linear story lines
            var barClick = barInner.gameObject.AddComponent<Button>();
            barClick.transition = Selectable.Transition.None;
            barClick.onClick.AddListener(OnDialogueSurfaceClicked);

            // Header row: Faction Badge + Speaker Name + Title (left) | Relation Badge + Close (right)
            var badgeBg = _skin.Img(barInner, "FactionBadge", _skin.White, UiSkin.Cobalt, false);
            _factionBadgeBg = badgeBg;
            UiSkin.AnchorRect(badgeBg.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(18f, -12f), new Vector2(64f, 28f));
            _factionBadgeText = _skin.Label(badgeBg.rectTransform, "纪事", 13, Color.white, TextAnchor.MiddleCenter, true, false);
            UiSkin.Stretch(_factionBadgeText.rectTransform);

            _speakerNameText = _skin.DisplayLabel(barInner, "", 22, UiSkin.BrassBright, TextAnchor.MiddleLeft, true);
            UiSkin.AnchorRect(_speakerNameText.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(92f, -10f), new Vector2(360f, 32f));

            _speakerTitleText = _skin.Label(barInner, "", 13, UiSkin.Muted, TextAnchor.MiddleLeft, false, false);
            UiSkin.AnchorRect(_speakerTitleText.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(456f, -13f), new Vector2(420f, 26f));

            _relationTagText = _skin.Label(barInner, "", 14, UiSkin.Parchment, TextAnchor.MiddleRight, true, false);
            _relationTagText.supportRichText = true;
            UiSkin.AnchorRect(_relationTagText.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-104f, -12f), new Vector2(220f, 28f));

            _closeBtn = _skin.Btn(barInner, "告辞", UiSkin.Slate, Close, 13, UiSkin.Muted, UiSkin.BrassDim);
            UiSkin.AnchorRect((RectTransform)_closeBtn.transform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-16f, -12f), new Vector2(76f, 28f));

            // Header divider line
            Image div = _skin.Img(barInner, "HeaderDiv", _skin.White, new Color(UiSkin.BrassDim.r, UiSkin.BrassDim.g, UiSkin.BrassDim.b, 0.45f), false);
            div.rectTransform.anchorMin = new Vector2(0f, 1f);
            div.rectTransform.anchorMax = new Vector2(1f, 1f);
            div.rectTransform.pivot = new Vector2(0.5f, 1f);
            div.rectTransform.offsetMin = new Vector2(18f, -46f);
            div.rectTransform.offsetMax = new Vector2(-18f, -45f);

            // Dialogue body text
            _bodyText = _skin.Label(barInner, "", 17, UiSkin.Parchment, TextAnchor.UpperLeft, false, true);
            _bodyText.supportRichText = true;
            _bodyText.lineSpacing = 1.28f;
            UiSkin.SetOffsets(_bodyText.rectTransform, 22f, 32f, 22f, 54f);

            // Bottom right continue / prompt hint
            _continueHintText = _skin.Label(barInner, "点击继续 ▸", 13, UiSkin.Brass, TextAnchor.MiddleRight, true, false);
            UiSkin.AnchorRect(_continueHintText.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-20f, 8f), new Vector2(360f, 24f));

            _root.SetActive(false);
        }

        private void BuildPortraitFrame(
            RectTransform parent, string name, bool isLeft,
            out RectTransform outerFrame, out Image borderImg, out RawImage rawImg,
            out Text captionTxt, out Image factionStrip)
        {
            RectTransform inner = _skin.Box(parent, name, new Color(0.085f, 0.072f, 0.058f, 0.96f), UiSkin.Brass, 2.0f, false);
            outerFrame = (RectTransform)inner.parent;
            borderImg = outerFrame.GetComponent<Image>();
            float ax = isLeft ? 0f : 1f;
            outerFrame.anchorMin = new Vector2(ax, 0f);
            outerFrame.anchorMax = new Vector2(ax, 0f);
            outerFrame.pivot = new Vector2(ax, 0f);
            outerFrame.anchoredPosition = new Vector2(isLeft ? 20f : -20f, 224f);
            outerFrame.sizeDelta = new Vector2(174f, 188f);

            var rawGo = new GameObject("PortraitTex");
            rawGo.transform.SetParent(inner, false);
            rawImg = rawGo.AddComponent<RawImage>();
            rawImg.raycastTarget = false;
            UiSkin.SetOffsets(rawImg.rectTransform, 3f, 24f, 3f, 3f);

            // Subtle dark bottom caption bar inside frame
            Image capBg = _skin.Img(inner, "CaptionBg", _skin.White, new Color(0.05f, 0.042f, 0.036f, 0.92f), false);
            capBg.rectTransform.anchorMin = new Vector2(0f, 0f);
            capBg.rectTransform.anchorMax = new Vector2(1f, 0f);
            capBg.rectTransform.pivot = new Vector2(0.5f, 0f);
            capBg.rectTransform.offsetMin = Vector2.zero;
            capBg.rectTransform.offsetMax = new Vector2(0f, 24f);

            factionStrip = _skin.Img(inner, "FactionStrip", _skin.White, UiSkin.Brass, false);
            factionStrip.rectTransform.anchorMin = new Vector2(0f, 0f);
            factionStrip.rectTransform.anchorMax = new Vector2(1f, 0f);
            factionStrip.rectTransform.pivot = new Vector2(0.5f, 0f);
            factionStrip.rectTransform.offsetMin = new Vector2(0f, 23f);
            factionStrip.rectTransform.offsetMax = new Vector2(0f, 25f);

            captionTxt = _skin.Label(capBg.rectTransform, isLeft ? "主公" : "", 12, UiSkin.BrassBright, TextAnchor.MiddleCenter, true, false);
            UiSkin.Stretch(captionTxt.rectTransform);
        }

        private void EnsurePlayerPortrait()
        {
            if (_playerPortrait == null)
                _playerPortrait = HeroPortraitService.LoadOrCapture();

            if (_leftPortraitImg != null)
            {
                Texture2D tex = _playerPortrait != null ? _playerPortrait : _skin.White.texture;
                _leftPortraitImg.texture = tex;
                _leftPortraitImg.uvRect = _playerPortrait != null ? new Rect(0f, 0.02f, 1f, 0.96f) : new Rect(0f, 0f, 1f, 1f);
            }

            if (_leftCaption != null)
            {
                string customName = ModularHeroRecipe.Load().heroName;
                string fallback = _runner.Context?.State?.player?.name ?? "主公";
                _leftCaption.text = string.IsNullOrWhiteSpace(customName) ? fallback : customName;
            }
        }

        private void ApplyRightPortrait(string key, ModularHeroRecipe recipe, FactionId? faction)
        {
            bool hasNpc = !string.IsNullOrEmpty(key) && recipe != null;
            if (_rightFrame != null) _rightFrame.gameObject.SetActive(hasNpc);
            if (!hasNpc)
            {
                _currentRightKey = "";
                return;
            }

            if (_currentRightKey != key)
            {
                _currentRightKey = key;
                if (!_npcPortraits.TryGetValue(key, out Texture2D tex) || tex == null)
                {
                    tex = HeroPortraitService.LoadOrCaptureNpc(key, recipe);
                    if (tex != null) _npcPortraits[key] = tex;
                }
                if (_rightPortraitImg != null)
                {
                    _rightPortraitImg.texture = tex != null ? tex : _skin.White.texture;
                    _rightPortraitImg.uvRect = tex != null ? new Rect(0f, 0.02f, 1f, 0.96f) : new Rect(0f, 0f, 1f, 1f);
                }
            }

            if (_rightCaption != null) _rightCaption.text = string.IsNullOrEmpty(recipe.heroName) ? "人物" : recipe.heroName;
            if (_rightFactionStrip != null)
                _rightFactionStrip.color = faction.HasValue ? CampaignCatalog.FactionColor(faction.Value) : UiSkin.Brass;
        }

        private void PresentNode(DialogueNode node, List<DialogueChoice> choices)
        {
            if (node == null || _runner.Context == null) return;
            DialogueContext ctx = _runner.Context;

            if (!string.IsNullOrEmpty(node.RightPortraitKey) && node.RightPortraitRecipe != null)
                ApplyRightPortrait(node.RightPortraitKey, node.RightPortraitRecipe, node.Faction ?? _runner.Graph.DefaultRightFaction);

            // Header identity & faction tag
            string spName = node.ResolveSpeakerName(ctx);
            string spTitle = node.ResolveSpeakerTitle(ctx);
            string relTag = node.ResolveRelationTag(ctx);

            if (node.Side == DialogueSpeakerSide.Left && string.IsNullOrEmpty(spName))
            {
                string customName = ModularHeroRecipe.Load().heroName;
                spName = string.IsNullOrWhiteSpace(customName) ? (ctx.State?.player?.name ?? "主公") : customName;
            }
            if (node.Side == DialogueSpeakerSide.Narrator && string.IsNullOrEmpty(spName))
                spName = "裂土纪事";

            if (_speakerNameText != null) _speakerNameText.text = spName;
            if (_speakerTitleText != null) _speakerTitleText.text = spTitle;
            if (_relationTagText != null) _relationTagText.text = relTag;

            FactionId? badgeFac = node.Faction ?? (node.Side == DialogueSpeakerSide.Right ? _runner.Graph.DefaultRightFaction : null);
            if (_factionBadgeBg != null && _factionBadgeText != null)
            {
                if (node.Side == DialogueSpeakerSide.Narrator)
                {
                    _factionBadgeBg.color = new Color(0.38f, 0.28f, 0.14f, 0.95f);
                    _factionBadgeText.text = "纪事";
                }
                else if (node.Side == DialogueSpeakerSide.Left)
                {
                    _factionBadgeBg.color = UiSkin.Jade;
                    _factionBadgeText.text = "主公";
                }
                else if (badgeFac.HasValue)
                {
                    _factionBadgeBg.color = CampaignCatalog.FactionColor(badgeFac.Value);
                    _factionBadgeText.text = CampaignCatalog.FactionBanner(badgeFac.Value);
                }
                else
                {
                    _factionBadgeBg.color = UiSkin.Cobalt;
                    _factionBadgeText.text = "来使";
                }
            }

            if (_closeBtn != null)
                _closeBtn.gameObject.SetActive(ctx.CloseAllowed);

            // Highlight active speaker portrait & dim listening side
            UpdatePortraitFocus(node.Side, badgeFac);

            // Start typewriter text
            _fullText = node.ResolveText(ctx);
            _typeElapsed = 0f;
            _typingDone = string.IsNullOrEmpty(_fullText);
            if (_bodyText != null)
                _bodyText.text = _typingDone ? _fullText : "";

            // Populate choice cards
            _hasChoices = choices != null && choices.Count > 0;
            RebuildChoices(choices, ctx);
            UpdateContinueHint();

            GameAudioManager.FindExisting()?.PlayUi(UiSoundKind.Click);
        }

        private void UpdatePortraitFocus(DialogueSpeakerSide side, FactionId? rightFaction)
        {
            bool leftActive = side == DialogueSpeakerSide.Left;
            bool rightActive = side == DialogueSpeakerSide.Right;
            Color dimCol = new(0.50f, 0.48f, 0.46f, 0.92f);

            if (_leftFrame != null)
            {
                _leftFrame.localScale = leftActive ? Vector3.one * 1.04f : Vector3.one * 0.95f;
                if (_leftPortraitImg != null) _leftPortraitImg.color = leftActive ? Color.white : dimCol;
                if (_leftBorder != null) _leftBorder.color = leftActive ? UiSkin.BrassBright : UiSkin.BrassDim;
            }
            if (_rightFrame != null && _rightFrame.gameObject.activeSelf)
            {
                _rightFrame.localScale = rightActive ? Vector3.one * 1.04f : Vector3.one * 0.95f;
                if (_rightPortraitImg != null) _rightPortraitImg.color = rightActive ? Color.white : dimCol;
                if (_rightBorder != null)
                {
                    Color activeBorder = rightFaction.HasValue
                        ? Color.Lerp(CampaignCatalog.FactionColor(rightFaction.Value), UiSkin.BrassBright, 0.45f)
                        : UiSkin.BrassBright;
                    _rightBorder.color = rightActive ? activeBorder : UiSkin.BrassDim;
                }
            }
        }

        private void RebuildChoices(List<DialogueChoice> choices, DialogueContext ctx)
        {
            if (_choicesHost == null) return;
            UiSkin.ClearChildren(_choicesHost);
            if (choices == null || choices.Count == 0) return;

            bool twoCol = choices.Count >= 4;
            if (!twoCol)
            {
                for (int i = 0; i < choices.Count; i++)
                {
                    var row = UiSkin.AddFixedRow(_choicesHost, $"ChoiceRow_{i}", 50f, 0f);
                    AddChoiceButton(row, choices[i], ctx, 1f);
                }
            }
            else
            {
                for (int i = 0; i < choices.Count; i += 2)
                {
                    var row = UiSkin.AddFixedRow(_choicesHost, $"ChoicePair_{i}", 52f, 10f);
                    AddChoiceButton(row, choices[i], ctx, 1f);
                    if (i + 1 < choices.Count)
                    {
                        AddChoiceButton(row, choices[i + 1], ctx, 1f);
                    }
                    else
                    {
                        var sp = new GameObject("Spacer");
                        sp.transform.SetParent(row, false);
                        sp.AddComponent<RectTransform>();
                        UiSkin.SetFlex(sp.GetComponent<RectTransform>(), 1f, 0f, 0f);
                    }
                }
            }
        }

        private void AddChoiceButton(RectTransform row, DialogueChoice choice, DialogueContext ctx, float flex)
        {
            (Color bg, Color border, Color badgeBg) = choice.Tone switch
            {
                DialogueChoiceTone.Positive => (new Color(0.09f, 0.22f, 0.18f, 0.95f), new Color(0.45f, 0.84f, 0.68f, 0.94f), UiSkin.Jade),
                DialogueChoiceTone.Gold => (new Color(0.24f, 0.17f, 0.08f, 0.96f), UiSkin.BrassBright, UiSkin.GoldBtn),
                DialogueChoiceTone.Danger => (new Color(0.30f, 0.10f, 0.09f, 0.95f), new Color(0.95f, 0.42f, 0.32f, 0.95f), UiSkin.Crimson),
                DialogueChoiceTone.Muted => (new Color(0.11f, 0.10f, 0.095f, 0.92f), UiSkin.BrassDim, UiSkin.Slate),
                _ => (new Color(0.10f, 0.09f, 0.082f, 0.95f), UiSkin.Brass, UiSkin.Cobalt)
            };

            RectTransform inner = _skin.Box(row, "Opt_" + choice.Id, bg, border, 1.4f, true);
            var outer = (RectTransform)inner.parent;
            UiSkin.SetFlex(outer, flex, 0f, 0f);

            var btn = outer.gameObject.AddComponent<Button>();
            btn.targetGraphic = inner.GetComponent<Image>();
            DialogueChoice captured = choice;
            btn.onClick.AddListener(() =>
            {
                _typingDone = true;
                GameAudioManager.FindExisting()?.PlayUi(captured.Tone == DialogueChoiceTone.Danger ? UiSoundKind.March : UiSoundKind.Click);
                _runner.Choose(captured);
            });

            float textLeft = 14f;
            if (!string.IsNullOrEmpty(choice.Badge))
            {
                Image bImg = _skin.Img(inner, "Badge", _skin.White, badgeBg, false);
                UiSkin.AnchorRect(bImg.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(10f, 0f), new Vector2(44f, 24f));
                Text bTxt = _skin.Label(bImg.rectTransform, choice.Badge, 11, Color.white, TextAnchor.MiddleCenter, true, false);
                UiSkin.Stretch(bTxt.rectTransform);
                textLeft = 62f;
            }

            string label = choice.ResolveLabel(ctx);
            string sub = choice.ResolveSubtitle(ctx);
            bool hasSub = !string.IsNullOrEmpty(sub);

            Text title = _skin.Label(inner, label, 15, UiSkin.Parchment, hasSub ? TextAnchor.UpperLeft : TextAnchor.MiddleLeft, true, false);
            title.supportRichText = true;
            UiSkin.SetOffsets(title.rectTransform, textLeft, hasSub ? 18f : 4f, 12f, hasSub ? 6f : 4f);

            if (hasSub)
            {
                Text subTxt = _skin.Label(inner, sub, 11, new Color(0.80f, 0.76f, 0.68f, 0.96f), TextAnchor.LowerLeft, false, false);
                subTxt.supportRichText = true;
                UiSkin.SetOffsets(subTxt.rectTransform, textLeft, 5f, 12f, 24f);
            }
        }

        private void OnDialogueSurfaceClicked()
        {
            if (!IsOpen) return;
            if (!_typingDone)
            {
                _typingDone = true;
                if (_bodyText != null) _bodyText.text = _fullText;
                UpdateContinueHint();
                return;
            }
            if (!_hasChoices)
                _runner.Advance();
        }

        private void UpdateContinueHint()
        {
            if (_continueHintText == null) return;
            if (!_typingDone) _continueHintText.text = "点击对话框跳过打字";
            else if (_hasChoices) _continueHintText.text = "请选择对话回应";
            else _continueHintText.text = "点击对话框继续 ▸";
        }

        private void HandleRunnerClosed()
        {
            if (_root != null) _root.SetActive(false);
        }

        /// <summary>
        /// Rich-text safe prefix slice so Unity &lt;b&gt; / &lt;color=#...&gt; tags never render raw brackets during typing.
        /// </summary>
        private static string SliceRichText(string text, int maxVisibleChars, out bool finished)
        {
            if (string.IsNullOrEmpty(text))
            {
                finished = true;
                return "";
            }
            int shown = 0;
            int i = 0;
            int openTags = 0;
            var tagStack = new Stack<string>();
            var sb = new System.Text.StringBuilder(text.Length);
            while (i < text.Length && shown < maxVisibleChars)
            {
                char ch = text[i];
                if (ch == '<')
                {
                    int close = text.IndexOf('>', i);
                    if (close > i)
                    {
                        string tag = text.Substring(i, close - i + 1);
                        sb.Append(tag);
                        if (tag.StartsWith("</", StringComparison.Ordinal))
                        {
                            if (tagStack.Count > 0) tagStack.Pop();
                            if (openTags > 0) openTags--;
                        }
                        else if (!tag.EndsWith("/>", StringComparison.Ordinal))
                        {
                            int eq = tag.IndexOf('=');
                            string name = eq > 1 ? tag.Substring(1, eq - 1) : tag.Substring(1, tag.Length - 2);
                            tagStack.Push($"</{name}>");
                            openTags++;
                        }
                        i = close + 1;
                        continue;
                    }
                }
                sb.Append(ch);
                shown++;
                i++;
            }
            finished = i >= text.Length;
            while (tagStack.Count > 0) sb.Append(tagStack.Pop());
            return sb.ToString();
        }
    }
}
