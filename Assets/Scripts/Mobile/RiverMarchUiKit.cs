using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace RiverMarch.Mobile
{
    /// <summary>
    /// Shared medieval wrought-iron & aged-vellum ledger uGUI kit (UiSkin 2.0).
    /// Eliminates generic rounded dark-mode "AI dashboard" pills in favor of:
    /// - Crisp 1px engraved chamfered iron frames with subtle hammered grain & bronze corner rivets
    /// - Restrained historical mineral palette (smoked oak charcoal, antique gold, dried madder crimson)
    /// - Underline ledger tab strips and Bannerlord-style visual square item icon tiles
    /// Instance-based so zero mutable static fields exist under disabled Domain Reload.
    /// </summary>
    public sealed class UiSkin : IDisposable
    {
        // Historical mineral & iron ledger palette (restrained 2-accent hierarchy: antique gold + madder crimson)
        public static readonly Color Lacquer = new(0.082f, 0.074f, 0.066f, 0.90f);      // Smoked iron translucent
        public static readonly Color LacquerSolid = new(0.066f, 0.059f, 0.052f, 0.97f); // Stained oak ledger
        public static readonly Color LacquerCard = new(0.114f, 0.102f, 0.088f, 0.94f);  // Aged slate-leather tile
        public static readonly Color Brass = new(0.79f, 0.64f, 0.36f, 0.94f);           // Tarnished antique gold
        public static readonly Color BrassDim = new(0.42f, 0.35f, 0.24f, 0.56f);        // Engraved bronze hairline
        public static readonly Color BrassBright = new(0.95f, 0.85f, 0.62f, 1.00f);     // Burnished gold highlight
        public static readonly Color Parchment = new(0.91f, 0.87f, 0.78f, 1.00f);       // Warm vellum ink-white
        public static readonly Color Muted = new(0.60f, 0.56f, 0.49f, 0.92f);           // Weathered ash text
        public static readonly Color Crimson = new(0.46f, 0.14f, 0.11f, 0.96f);         // Madder-root wax red (danger/primary)
        public static readonly Color Jade = new(0.17f, 0.25f, 0.21f, 0.94f);            // Muted verdigris iron (confirm)
        public static readonly Color Cobalt = new(0.16f, 0.19f, 0.22f, 0.94f);          // Cold quenched steel
        public static readonly Color Slate = new(0.135f, 0.123f, 0.110f, 0.92f);        // Wrought iron default
        public static readonly Color GoldBtn = new(0.36f, 0.26f, 0.13f, 0.98f);         // Hammered bronze active
        public static readonly Color SealRed = new(0.60f, 0.15f, 0.11f, 0.96f);         // Wax seal stamp
        public static readonly Color DimScrim = new(0.02f, 0.018f, 0.015f, 0.76f);      // Warm blackout scrim

        public Font Font { get; private set; }
        public Font DisplayFont { get; private set; }
        public Sprite White { get; private set; }
        public Sprite Panel { get; private set; }
        public Sprite FrameOrnament { get; private set; }
        public Sprite ButtonFill { get; private set; }
        public Sprite Rule { get; private set; }
        public Sprite Seal { get; private set; }
        public Sprite Circle { get; private set; }
        public Sprite Ring { get; private set; }

        private Texture2D _whiteTex;
        private Texture2D _panelTex;
        private Texture2D _frameTex;
        private Texture2D _buttonTex;
        private Texture2D _ruleTex;
        private Texture2D _sealTex;
        private Texture2D _circleTex;
        private Texture2D _ringTex;

        public UiSkin()
        {
            Font = LoadCjkFont();
            DisplayFont = LoadDisplayFont(Font);
            _whiteTex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            _whiteTex.SetPixels(new[] { Color.white, Color.white, Color.white, Color.white });
            _whiteTex.Apply(false, true);
            White = Sprite.Create(_whiteTex, new Rect(0, 0, 2, 2), new Vector2(0.5f, 0.5f), 100f);

            // Sharp chamfered hammered-iron ledger frames (128x128 tactile grain, NOT glossy SaaS pills)
            Panel = MakeChamferedIronSprite(128, 128, 4, withRivets: false, out _panelTex);
            FrameOrnament = MakeChamferedIronSprite(128, 128, 6, withRivets: true, out _frameTex);
            ButtonFill = MakeMattePlateSprite(64, 40, 2, out _buttonTex);
            Rule = MakeTaperedRuleSprite(128, 2, out _ruleTex);
            Seal = MakeSealStampSprite(64, out _sealTex);
            Circle = MakeDiskSprite(64, false, out _circleTex);
            Ring = MakeDiskSprite(64, true, out _ringTex);
        }

        public void Dispose()
        {
            DestroyObj(White);
            DestroyObj(Panel);
            DestroyObj(FrameOrnament);
            DestroyObj(ButtonFill);
            DestroyObj(Rule);
            DestroyObj(Seal);
            DestroyObj(Circle);
            DestroyObj(Ring);
            DestroyObj(_whiteTex);
            DestroyObj(_panelTex);
            DestroyObj(_frameTex);
            DestroyObj(_buttonTex);
            DestroyObj(_ruleTex);
            DestroyObj(_sealTex);
            DestroyObj(_circleTex);
            DestroyObj(_ringTex);
        }

        private static void DestroyObj(UnityEngine.Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(o);
            else UnityEngine.Object.DestroyImmediate(o);
        }

        public static Font LoadCjkFont()
        {
            Font bundled = Resources.Load<Font>("Fonts/LXGWWenKai-Regular")
                        ?? Resources.Load<Font>("Fonts/NotoSerifSC-Regular");
            if (bundled != null) return bundled;

            string[] candidates =
            {
                "STSong", "SimKai", "STKaiti", "KaiTi",
                "Noto Serif CJK SC", "Noto Sans CJK SC",
                "Microsoft YaHei UI", "Microsoft YaHei", "SimSun", "Arial"
            };
            Font f = Font.CreateDynamicFontFromOSFont(candidates, 24);
            return f != null ? f : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }

        public static Font LoadDisplayFont(Font fallback)
        {
            Font bundled = Resources.Load<Font>("Fonts/MaShanZheng-Regular");
            if (bundled != null) return bundled;
            string[] candidates = { "STKaiti", "KaiTi", "SimKai", "STSong" };
            Font f = Font.CreateDynamicFontFromOSFont(candidates, 48);
            return f != null ? f : fallback;
        }

        public static void EnsureEventSystem()
        {
            MobileBootstrap.EnsureInputSystemEventSystem();
        }

        public Canvas CreateCanvas(string name, out RectTransform safeRoot, int sortOrder = 0)
        {
            EnsureEventSystem();
            var go = new GameObject(name);
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortOrder;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            go.AddComponent<GraphicRaycaster>();

            var safeGo = new GameObject("SafeArea");
            safeGo.transform.SetParent(go.transform, false);
            safeRoot = safeGo.AddComponent<RectTransform>();
            safeGo.AddComponent<SafeAreaFitter>();
            Rect sa = Screen.safeArea;
            if (Screen.width > 0 && Screen.height > 0 && sa.width > 0 && sa.height > 0)
            {
                safeRoot.anchorMin = new Vector2(sa.x / Screen.width, sa.y / Screen.height);
                safeRoot.anchorMax = new Vector2((sa.x + sa.width) / Screen.width, (sa.y + sa.height) / Screen.height);
            }
            else
            {
                safeRoot.anchorMin = Vector2.zero;
                safeRoot.anchorMax = Vector2.one;
            }
            safeRoot.offsetMin = Vector2.zero;
            safeRoot.offsetMax = Vector2.zero;
            return canvas;
        }

        public Image Img(Transform parent, string name, Sprite sprite, Color color, bool raycast = false)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            img.sprite = sprite;
            img.color = color;
            img.raycastTarget = raycast;
            if (sprite == Panel || sprite == FrameOrnament || sprite == ButtonFill) img.type = Image.Type.Sliced;
            return img;
        }

        public Image Divider(Transform parent, string name, Color color) => Img(parent, name, Rule, color, false);

        public RectTransform SealBadge(Transform parent, string glyph, float size = 34f, Color? bg = null)
        {
            Image stamp = Img(parent, "Seal_" + glyph, Seal, bg ?? SealRed, false);
            stamp.rectTransform.sizeDelta = new Vector2(size, size);
            Text txt = DisplayLabel(stamp.transform, glyph, Mathf.RoundToInt(size * 0.60f), Parchment, TextAnchor.MiddleCenter, false);
            Stretch(txt.rectTransform, 0f, 1f);
            return stamp.rectTransform;
        }

        public Text DisplayLabel(Transform parent, string text, int size, Color color, TextAnchor align = TextAnchor.MiddleCenter, bool shadow = true)
        {
            var go = new GameObject("DisplayText");
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<Text>();
            t.font = DisplayFont ?? Font;
            t.text = text;
            t.fontSize = size;
            t.color = color;
            t.alignment = align;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.supportRichText = true;
            t.raycastTarget = false;
            if (shadow)
            {
                var sh = go.AddComponent<Shadow>();
                sh.effectColor = new Color(0.02f, 0.01f, 0.01f, 0.88f);
                sh.effectDistance = new Vector2(1.5f, -2.5f);
            }
            return t;
        }

        /// <summary>
        /// Sharp wrought-iron framed panel. Major windows use FrameOrnament (with subtle bronze corner rivets).
        /// </summary>
        public RectTransform Box(Transform parent, string name, Color bg, Color border, float borderPx = 1.5f, bool raycast = true)
        {
            Sprite frameSprite = borderPx >= 1.8f ? FrameOrnament : Panel;
            Image outer = Img(parent, name, frameSprite, border, raycast);
            Image inner = Img(outer.transform, "Inner", Panel, bg, raycast);
            SetOffsets(inner.rectTransform, borderPx, borderPx, borderPx, borderPx);
            return inner.rectTransform;
        }

        public Text Label(Transform parent, string text, int size, Color color, TextAnchor align = TextAnchor.MiddleLeft, bool bold = false, bool wrap = true, bool raycast = false)
        {
            var go = new GameObject("Text");
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<Text>();
            t.font = Font;
            t.text = text;
            t.fontSize = size;
            t.color = color;
            t.alignment = align;
            t.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            t.horizontalOverflow = wrap ? HorizontalWrapMode.Wrap : HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            t.supportRichText = true;
            t.raycastTarget = raycast;
            var sh = go.AddComponent<Shadow>();
            sh.effectColor = new Color(0f, 0f, 0f, 0.65f);
            sh.effectDistance = new Vector2(1f, -1f);
            return t;
        }

        /// <summary>
        /// Crisp matte wrought-iron button with engraved border (no puffy rounded jelly gradient).
        /// </summary>
        public Button Btn(Transform parent, string label, Color bg, Action onClick, int fontSize = 15, Color? textColor = null, Color? borderColor = null)
        {
            Color border = borderColor ?? BrassDim;
            Image outer = Img(parent, "Btn_" + label, Panel, border, true);
            Image inner = Img(outer.transform, "Bg", ButtonFill, bg, true);
            SetOffsets(inner.rectTransform, 1f, 1f, 1f, 1f);

            var btn = outer.gameObject.AddComponent<Button>();
            btn.targetGraphic = inner;
            ColorBlock cb = btn.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(1.22f, 1.15f, 1.04f, 1f);
            cb.pressedColor = new Color(0.72f, 0.68f, 0.62f, 1f);
            cb.disabledColor = new Color(0.45f, 0.43f, 0.40f, 0.52f);
            cb.colorMultiplier = 1f;
            cb.fadeDuration = 0.08f;
            btn.colors = cb;
            btn.onClick.AddListener(() =>
            {
                onClick?.Invoke();
                if (Application.isPlaying) Audio.GameAudioManager.FindExisting()?.PlayUiClickIfIdle();
            });

            Text txt = Label(inner.transform, label, fontSize, textColor ?? Parchment, TextAnchor.MiddleCenter, false, false, false);
            Stretch(txt.rectTransform, 6f, 2f);
            return btn;
        }

        /// <summary>
        /// Clean borderless underline tab button (replaces heavy boxed tab bars for zero dashboard clutter).
        /// </summary>
        public Button TabBtn(Transform parent, string label, Action onClick, out Image underline, out Text caption, int fontSize = 15)
        {
            var go = new GameObject("Tab_" + label);
            go.transform.SetParent(parent, false);
            var hit = go.AddComponent<Image>();
            hit.color = new Color(1f, 1f, 1f, 0.004f);
            hit.raycastTarget = true;

            caption = Label(go.transform, label, fontSize, Muted, TextAnchor.MiddleCenter, false, false, false);
            Stretch(caption.rectTransform, 4f, 2f);

            underline = Img(go.transform, "Underline", White, Color.clear, false);
            underline.rectTransform.anchorMin = new Vector2(0.14f, 0f);
            underline.rectTransform.anchorMax = new Vector2(0.86f, 0f);
            underline.rectTransform.pivot = new Vector2(0.5f, 0f);
            underline.rectTransform.anchoredPosition = Vector2.zero;
            underline.rectTransform.sizeDelta = new Vector2(0f, 2.5f);

            var btn = go.AddComponent<Button>();
            btn.targetGraphic = hit;
            var cb = btn.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(1f, 1f, 1f, 0.14f);
            cb.pressedColor = new Color(1f, 1f, 1f, 0.22f);
            cb.fadeDuration = 0.06f;
            btn.colors = cb;
            btn.onClick.AddListener(() =>
            {
                onClick?.Invoke();
                if (Application.isPlaying) Audio.GameAudioManager.FindExisting()?.PlayUiClickIfIdle();
            });
            return btn;
        }

        /// <summary>
        /// Bannerlord-style square inventory icon tile displaying a real 3D-rendered sprite silhouette,
        /// tier-colored border, optional red invalid/unowned wash, and compact corner badge.
        /// </summary>
        public Button ItemTile(
            Transform parent,
            string name,
            Sprite icon,
            string fallbackGlyph,
            Color tierColor,
            bool selected,
            bool lockedOrUnowned,
            string topRightBadge,
            string bottomLabel,
            Action onClick)
        {
            Color borderCol = selected ? BrassBright : (lockedOrUnowned ? new Color(0.52f, 0.18f, 0.15f, 0.85f) : new Color(tierColor.r, tierColor.g, tierColor.b, 0.65f));
            Color bgCol = selected ? new Color(0.24f, 0.19f, 0.11f, 0.96f)
                        : (lockedOrUnowned ? new Color(0.17f, 0.095f, 0.085f, 0.93f) : new Color(0.095f, 0.086f, 0.076f, 0.95f));

            RectTransform inner = Box(parent, name, bgCol, borderCol, selected ? 2.2f : 1.1f, true);
            var btn = inner.parent.gameObject.AddComponent<Button>();
            btn.targetGraphic = inner.GetComponent<Image>();
            var cb = btn.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = new Color(1.25f, 1.18f, 1.05f, 1f);
            cb.pressedColor = new Color(0.80f, 0.74f, 0.66f, 1f);
            cb.fadeDuration = 0.06f;
            btn.colors = cb;
            btn.onClick.AddListener(() =>
            {
                onClick?.Invoke();
                if (Application.isPlaying) Audio.GameAudioManager.FindExisting()?.PlayUiClickIfIdle();
            });

            if (icon != null)
            {
                var ic = Img(inner, "Icon", icon, lockedOrUnowned ? new Color(0.92f, 0.78f, 0.76f, 0.90f) : Color.white, false);
                ic.preserveAspect = true;
                SetOffsets(ic.rectTransform, 6f, string.IsNullOrEmpty(bottomLabel) ? 6f : 18f, 6f, 6f);
            }
            else if (!string.IsNullOrEmpty(fallbackGlyph))
            {
                Text g = Label(inner, fallbackGlyph, 24, Muted, TextAnchor.MiddleCenter, false, false, false);
                SetOffsets(g.rectTransform, 2f, string.IsNullOrEmpty(bottomLabel) ? 2f : 16f, 2f, 2f);
            }

            if (!string.IsNullOrEmpty(topRightBadge))
            {
                Text badge = Label(inner, topRightBadge, 11, selected ? BrassBright : Parchment, TextAnchor.UpperRight, true, false, false);
                SetOffsets(badge.rectTransform, 2f, 2f, 5f, 3f);
            }

            if (!string.IsNullOrEmpty(bottomLabel))
            {
                Text cap = Label(inner, bottomLabel, 11, selected ? BrassBright : (lockedOrUnowned ? Muted : Parchment), TextAnchor.LowerCenter, false, false, false);
                SetOffsets(cap.rectTransform, 2f, 2f, 2f, 2f);
            }

            return btn;
        }

        public RectTransform CreateScrollArea(Transform parent, string name, float spacing = 8f, float padding = 8f)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            Stretch(rt);
            var bg = go.AddComponent<Image>();
            bg.color = new Color(0f, 0f, 0f, 0.12f);
            bg.raycastTarget = true;

            var scroll = go.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.scrollSensitivity = 36f;
            scroll.movementType = ScrollRect.MovementType.Elastic;

            var vp = new GameObject("Viewport");
            vp.transform.SetParent(go.transform, false);
            var vpRt = vp.AddComponent<RectTransform>();
            Stretch(vpRt);
            vp.AddComponent<RectMask2D>();
            scroll.viewport = vpRt;

            var content = new GameObject("Content");
            content.transform.SetParent(vp.transform, false);
            var cRt = content.AddComponent<RectTransform>();
            cRt.anchorMin = new Vector2(0f, 1f);
            cRt.anchorMax = new Vector2(1f, 1f);
            cRt.pivot = new Vector2(0.5f, 1f);
            cRt.anchoredPosition = Vector2.zero;
            cRt.sizeDelta = new Vector2(0f, 0f);

            var vlg = content.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = spacing;
            vlg.padding = new RectOffset((int)padding, (int)padding, (int)padding, (int)padding);
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            var csf = content.AddComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scroll.content = cRt;
            return cRt;
        }

        public RectTransform CreateSliderRow(Transform parent, string name, string label, float initial01, Action<float> onChanged, out Slider slider, out Text valueText)
        {
            RectTransform row = AddFixedRow(parent, name, 38f, 10f);
            Text lbl = Label(row, label, 15, Parchment, TextAnchor.MiddleLeft, false, false);
            SetFlex(lbl, 0f, 74f);

            var slGo = new GameObject("Slider");
            slGo.transform.SetParent(row, false);
            var slRt = slGo.AddComponent<RectTransform>();
            slRt.sizeDelta = new Vector2(0f, 28f);
            SetFlex(slRt, 1f, -1f, 160f);

            Image track = Img(slRt, "Background", White, new Color(0.18f, 0.16f, 0.14f, 0.96f), true);
            track.rectTransform.anchorMin = new Vector2(0f, 0.5f);
            track.rectTransform.anchorMax = new Vector2(1f, 0.5f);
            track.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            track.rectTransform.anchoredPosition = Vector2.zero;
            track.rectTransform.sizeDelta = new Vector2(0f, 6f);

            var fillArea = new GameObject("FillArea");
            fillArea.transform.SetParent(slRt, false);
            var faRt = fillArea.AddComponent<RectTransform>();
            faRt.anchorMin = new Vector2(0f, 0.5f);
            faRt.anchorMax = new Vector2(1f, 0.5f);
            faRt.sizeDelta = new Vector2(-4f, 6f);
            faRt.anchoredPosition = Vector2.zero;

            Image fill = Img(faRt, "Fill", White, Brass, false);
            Stretch(fill.rectTransform);

            var handleArea = new GameObject("HandleArea");
            handleArea.transform.SetParent(slRt, false);
            var haRt = handleArea.AddComponent<RectTransform>();
            haRt.anchorMin = new Vector2(0f, 0.5f);
            haRt.anchorMax = new Vector2(1f, 0.5f);
            haRt.pivot = new Vector2(0.5f, 0.5f);
            haRt.anchoredPosition = Vector2.zero;
            haRt.sizeDelta = new Vector2(-14f, 18f);

            Image handle = Img(haRt, "Handle", Panel, BrassBright, true);
            handle.rectTransform.sizeDelta = new Vector2(12f, 0f);

            slider = slGo.AddComponent<Slider>();
            slider.minValue = 0f;
            slider.maxValue = 1f;
            slider.wholeNumbers = false;
            slider.direction = Slider.Direction.LeftToRight;
            slider.fillRect = fill.rectTransform;
            slider.handleRect = handle.rectTransform;
            slider.targetGraphic = handle;
            slider.SetValueWithoutNotify(Mathf.Clamp01(initial01));
            slider.onValueChanged.AddListener(v => onChanged?.Invoke(v));

            valueText = Label(row, "", 13, BrassBright, TextAnchor.MiddleRight, false, false);
            SetFlex(valueText, 0f, 96f);
            return row;
        }

        public static RectTransform AddFixedRow(Transform parent, string name, float height, float spacing = 8f)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.sizeDelta = new Vector2(0f, height);
            var le = go.AddComponent<LayoutElement>();
            le.minHeight = height;
            le.preferredHeight = height;
            var hlg = go.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = spacing;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;
            hlg.childForceExpandHeight = true;
            return rt;
        }

        public static void SetFlex(Component c, float flexWidth, float prefWidth = -1f, float minWidth = -1f)
        {
            var le = c.gameObject.GetComponent<LayoutElement>();
            if (le == null) le = c.gameObject.AddComponent<LayoutElement>();
            le.flexibleWidth = flexWidth;
            if (prefWidth >= 0f) le.preferredWidth = prefWidth;
            if (minWidth >= 0f) le.minWidth = minWidth;
        }

        public static void SetOffsets(RectTransform rt, float left, float bottom, float right, float top)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
        }

        public static void Stretch(RectTransform rt, float padX = 0f, float padY = 0f) =>
            SetOffsets(rt, padX, padY, padX, padY);

        public static void AnchorRect(RectTransform rt, Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size)
        {
            rt.anchorMin = anchor;
            rt.anchorMax = anchor;
            rt.pivot = pivot;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
        }

        public static void ClearChildren(Transform t)
        {
            if (t == null) return;
            for (int i = t.childCount - 1; i >= 0; i--)
                DestroyObj(t.GetChild(i).gameObject);
        }

        private static float Grain(int x, int y, int seed)
        {
            int n = x * 374761393 + y * 668265263 + seed * 1442695041;
            n = (n ^ (n >> 13)) * 1274126177;
            return ((n ^ (n >> 16)) & 0xFFFF) / 65535f;
        }

        /// <summary>
        /// Sharp chamfered wrought-iron / parchment ledger plate (128x128) with fine organic grain,
        /// subtle edge vignette, and optional hammered corner rivets.
        /// </summary>
        private static Sprite MakeChamferedIronSprite(int w, int h, int cut, bool withRivets, out Texture2D tex)
        {
            tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
            {
                int dy = Mathf.Min(y, h - 1 - y);
                float vy = y / (float)(h - 1);
                float vigY = 1f - Mathf.Pow(Mathf.Abs(vy * 2f - 1f), 4f) * 0.14f;
                for (int x = 0; x < w; x++)
                {
                    int dx = Mathf.Min(x, w - 1 - x);
                    float vx = x / (float)(w - 1);
                    float vigX = 1f - Mathf.Pow(Mathf.Abs(vx * 2f - 1f), 4f) * 0.14f;
                    float d = (dx + dy) - cut;
                    float alpha = Mathf.SmoothStep(0f, 1f, d + 0.65f);

                    // Subtle aged vellum/iron hammer grain
                    float fine = Grain(x, y, 17) * 0.045f - 0.022f;
                    float brushed = Grain(x / 8, y / 2, 53) * 0.035f - 0.017f;
                    float edge = (dx == 0 || dy == 0) ? 0.72f : (dx == 1 || dy == 1 ? 0.96f : 1.0f);
                    float lum = vigX * vigY * edge + fine + brushed;

                    if (withRivets)
                    {
                        float rdx = dx - (cut + 3f);
                        float rdy = dy - (cut + 3f);
                        float r2 = rdx * rdx + rdy * rdy;
                        if (r2 < 6.2f) lum = r2 < 2.2f ? 1.0f : 0.64f;
                    }

                    byte c = (byte)Mathf.Clamp(Mathf.RoundToInt(lum * 255f), 0, 255);
                    byte a = (byte)Mathf.Clamp(Mathf.RoundToInt(alpha * 255f), 0, 255);
                    px[y * w + x] = new Color32(c, c, c, a);
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            int pad = withRivets ? cut + 9 : cut + 4;
            return Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(pad, pad, pad, pad));
        }

        private static Sprite MakeMattePlateSprite(int w, int h, int cut, out Texture2D tex)
        {
            tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
            {
                int dy = Mathf.Min(y, h - 1 - y);
                float v = y / (float)(h - 1);
                float subtle = Mathf.Lerp(0.88f, 1.04f, v);
                for (int x = 0; x < w; x++)
                {
                    int dx = Mathf.Min(x, w - 1 - x);
                    float alpha = Mathf.SmoothStep(0f, 1f, (dx + dy) - cut + 0.65f);
                    float grain = Grain(x / 3, y, 29) * 0.04f - 0.02f;
                    float lum = Mathf.Clamp(subtle + grain, 0.78f, 1.0f);
                    byte c = (byte)Mathf.RoundToInt(lum * 255f);
                    byte a = (byte)Mathf.Clamp(Mathf.RoundToInt(alpha * 255f), 0, 255);
                    px[y * w + x] = new Color32(c, c, c, a);
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            int pad = cut + 2;
            return Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(pad, pad, pad, pad));
        }

        private static Sprite MakeTaperedRuleSprite(int w, int h, out Texture2D tex)
        {
            tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    float vx = Mathf.Sin((x / (float)(w - 1)) * Mathf.PI);
                    float a = Mathf.Pow(vx, 0.65f);
                    px[y * w + x] = new Color32(255, 255, 255, (byte)Mathf.Clamp(Mathf.RoundToInt(a * 255f), 0, 255));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f);
        }

        private static Sprite MakeSealStampSprite(int size, out Texture2D tex)
        {
            tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                int dy = Mathf.Min(y, size - 1 - y);
                for (int x = 0; x < size; x++)
                {
                    int dx = Mathf.Min(x, size - 1 - x);
                    float edge = Mathf.Min(dx, dy);
                    float alpha = Mathf.SmoothStep(0f, 1f, (dx + dy) - 3f);
                    float speck = Grain(x, y, 97);
                    if (edge >= 3 && edge <= 4 && speck > 0.12f) alpha *= 0.25f;
                    else if (speck < 0.045f) alpha *= 0.55f;
                    px[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.Clamp(Mathf.RoundToInt(alpha * 255f), 0, 255));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        }

        private static Sprite MakeDiskSprite(int size, bool ringOnly, out Texture2D tex)
        {
            tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            var px = new Color32[size * size];
            float half = (size - 1) * 0.5f;
            float outerR = half - 1.5f;
            float innerR = outerR - 3.0f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float r = Mathf.Sqrt((x - half) * (x - half) + (y - half) * (y - half));
                    float a = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(outerR - 1.2f, outerR + 0.8f, r));
                    if (ringOnly) a *= Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(innerR - 1.0f, innerR + 1.0f, r));
                    px[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.Clamp(Mathf.RoundToInt(a * 255f), 0, 255));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        }
    }
}
