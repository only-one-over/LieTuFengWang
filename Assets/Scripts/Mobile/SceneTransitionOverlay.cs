using UnityEngine;
using UnityEngine.UI;

namespace RiverMarch.Mobile
{
    /// <summary>
    /// Lightweight persistent loading curtain shown immediately on scene transitions
    /// so mobile players never see a frozen button while Unity streams and initializes the next scene.
    /// Zero mutable static fields (Domain-Reload safe via FindAnyObjectByType).
    /// </summary>
    public sealed class SceneTransitionOverlay : MonoBehaviour
    {
        private Canvas _canvas;
        private CanvasGroup _group;
        private Text _titleText;
        private Text _subText;
        private Image _barFill;
        private Texture2D _whiteTex;
        private Sprite _whiteSprite;
        private Font _font;

        public bool IsVisible => _canvas != null && _canvas.enabled;

        public static SceneTransitionOverlay FindExisting() => FindAnyObjectByType<SceneTransitionOverlay>();

        public static SceneTransitionOverlay Ensure()
        {
            SceneTransitionOverlay existing = FindAnyObjectByType<SceneTransitionOverlay>();
            if (existing != null) return existing;
            var go = new GameObject("SceneTransitionOverlay");
            DontDestroyOnLoad(go);
            var overlay = go.AddComponent<SceneTransitionOverlay>();
            overlay.BuildIfNeeded();
            return overlay;
        }

        private void Awake()
        {
            var all = FindObjectsByType<SceneTransitionOverlay>();
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != this)
                {
                    Destroy(gameObject);
                    return;
                }
            }
            DontDestroyOnLoad(gameObject);
            BuildIfNeeded();
        }

        private void OnDestroy()
        {
            if (_whiteSprite != null) Destroy(_whiteSprite);
            if (_whiteTex != null) Destroy(_whiteTex);
        }

        private void BuildIfNeeded()
        {
            if (_canvas != null) return;

            _whiteTex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            _whiteTex.SetPixel(0, 0, Color.white);
            _whiteTex.Apply(false, true);
            _whiteSprite = Sprite.Create(_whiteTex, new Rect(0, 0, 1, 1), new Vector2(0.5f, 0.5f), 100f);
            _font = LoadCjkFont();

            var canvasGo = new GameObject("TransitionCanvas");
            canvasGo.transform.SetParent(transform, false);
            _canvas = canvasGo.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 999;

            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = AdaptiveCanvasScaler.ComputeMatchWidthOrHeight(Screen.width, Screen.height, scaler.referenceResolution);
            canvasGo.AddComponent<AdaptiveCanvasScaler>();

            canvasGo.AddComponent<GraphicRaycaster>();
            _group = canvasGo.AddComponent<CanvasGroup>();
            _group.alpha = 1f;
            _group.blocksRaycasts = true;
            _group.interactable = true;

            // Dark ink-wash backdrop
            var bgGo = new GameObject("Backdrop");
            bgGo.transform.SetParent(canvasGo.transform, false);
            var bgRt = bgGo.AddComponent<RectTransform>();
            bgRt.anchorMin = Vector2.zero;
            bgRt.anchorMax = Vector2.one;
            bgRt.offsetMin = Vector2.zero;
            bgRt.offsetMax = Vector2.zero;
            var bgImg = bgGo.AddComponent<Image>();
            bgImg.sprite = _whiteSprite;
            bgImg.color = new Color(0.055f, 0.048f, 0.042f, 0.96f);

            // Centered lacquer card
            var cardGo = new GameObject("Card");
            cardGo.transform.SetParent(canvasGo.transform, false);
            var cardRt = cardGo.AddComponent<RectTransform>();
            cardRt.anchorMin = new Vector2(0.5f, 0.5f);
            cardRt.anchorMax = new Vector2(0.5f, 0.5f);
            cardRt.anchoredPosition = Vector2.zero;
            cardRt.sizeDelta = new Vector2(460f, 132f);
            var cardImg = cardGo.AddComponent<Image>();
            cardImg.sprite = _whiteSprite;
            cardImg.color = new Color(0.095f, 0.082f, 0.070f, 0.98f);

            var outline = cardGo.AddComponent<Outline>();
            outline.effectColor = new Color(0.76f, 0.61f, 0.34f, 0.85f);
            outline.effectDistance = new Vector2(1.5f, -1.5f);

            // Title label
            var titleGo = new GameObject("Title");
            titleGo.transform.SetParent(cardGo.transform, false);
            var titleRt = titleGo.AddComponent<RectTransform>();
            titleRt.anchorMin = new Vector2(0f, 1f);
            titleRt.anchorMax = new Vector2(1f, 1f);
            titleRt.pivot = new Vector2(0.5f, 1f);
            titleRt.anchoredPosition = new Vector2(0f, -18f);
            titleRt.sizeDelta = new Vector2(-36f, 36f);
            _titleText = titleGo.AddComponent<Text>();
            _titleText.font = _font;
            _titleText.fontSize = 24;
            _titleText.fontStyle = FontStyle.Bold;
            _titleText.alignment = TextAnchor.MiddleCenter;
            _titleText.color = new Color(0.95f, 0.90f, 0.78f, 1f);
            _titleText.raycastTarget = false;

            // Progress bar track
            var trackGo = new GameObject("BarTrack");
            trackGo.transform.SetParent(cardGo.transform, false);
            var trackRt = trackGo.AddComponent<RectTransform>();
            trackRt.anchorMin = new Vector2(0.5f, 0.5f);
            trackRt.anchorMax = new Vector2(0.5f, 0.5f);
            trackRt.anchoredPosition = new Vector2(0f, -8f);
            trackRt.sizeDelta = new Vector2(360f, 10f);
            var trackImg = trackGo.AddComponent<Image>();
            trackImg.sprite = _whiteSprite;
            trackImg.color = new Color(0.18f, 0.15f, 0.13f, 1f);
            trackImg.raycastTarget = false;

            var fillGo = new GameObject("BarFill");
            fillGo.transform.SetParent(trackGo.transform, false);
            var fillRt = fillGo.AddComponent<RectTransform>();
            fillRt.anchorMin = Vector2.zero;
            fillRt.anchorMax = Vector2.one;
            fillRt.offsetMin = Vector2.zero;
            fillRt.offsetMax = Vector2.zero;
            _barFill = fillGo.AddComponent<Image>();
            _barFill.sprite = _whiteSprite;
            _barFill.type = Image.Type.Filled;
            _barFill.fillMethod = Image.FillMethod.Horizontal;
            _barFill.fillOrigin = (int)Image.OriginHorizontal.Left;
            _barFill.fillAmount = 0.08f;
            _barFill.color = new Color(0.84f, 0.66f, 0.32f, 1f);
            _barFill.raycastTarget = false;

            // Subtitle status
            var subGo = new GameObject("Sub");
            subGo.transform.SetParent(cardGo.transform, false);
            var subRt = subGo.AddComponent<RectTransform>();
            subRt.anchorMin = new Vector2(0f, 0f);
            subRt.anchorMax = new Vector2(1f, 0f);
            subRt.pivot = new Vector2(0.5f, 0f);
            subRt.anchoredPosition = new Vector2(0f, 14f);
            subRt.sizeDelta = new Vector2(-36f, 24f);
            _subText = subGo.AddComponent<Text>();
            _subText.font = _font;
            _subText.fontSize = 13;
            _subText.alignment = TextAnchor.MiddleCenter;
            _subText.color = new Color(0.70f, 0.64f, 0.54f, 0.92f);
            _subText.raycastTarget = false;

            _canvas.enabled = false;
        }

        public void Show(string title, string subtitle = "整备军马与山川地形…", float progress01 = 0.08f)
        {
            BuildIfNeeded();
            if (_titleText != null) _titleText.text = string.IsNullOrEmpty(title) ? "正 在 载 入" : title;
            if (_subText != null) _subText.text = subtitle ?? "";
            if (_barFill != null) _barFill.fillAmount = Mathf.Clamp(progress01, 0.05f, 1f);
            if (_group != null) _group.alpha = 1f;
            if (_canvas != null) _canvas.enabled = true;
        }

        public void SetProgress(float progress01, string subtitle = null)
        {
            if (_barFill != null) _barFill.fillAmount = Mathf.Clamp(progress01, 0.05f, 1f);
            if (subtitle != null && _subText != null) _subText.text = subtitle;
        }

        public void Hide()
        {
            if (_canvas != null) _canvas.enabled = false;
        }

        private static Font LoadCjkFont()
        {
            Font resFont = ResourceCache.Load<Font>("Fonts/NotoSansSC-Regular");
            if (resFont != null) return resFont;
            string[] candidates =
            {
                "Microsoft YaHei UI", "Microsoft YaHei", "PingFang SC",
                "Noto Sans CJK SC", "Noto Sans SC", "Droid Sans Fallback", "Arial"
            };
            Font osFont = Font.CreateDynamicFontFromOSFont(candidates, 24);
            if (osFont != null) return osFont;
            return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }
    }
}
