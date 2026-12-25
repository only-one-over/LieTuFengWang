using System.Collections.Generic;
using RiverMarch.Campaign;
using RiverMarch.Mobile;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RiverMarch.WorldMap
{
    /// <summary>
    /// Interactive stylized miniature Minimap synced to the single-continent diorama WorldMap:
    /// - Generates a crisp 256x144 biome + river + road base texture directly from CampaignReliefMath
    /// - Displays all 32 settlements colored by faction + player beacon + live Main Camera viewport box
    /// - Click or drag anywhere (mouse or touch) to jump/pan the main camera directly
    /// </summary>
    public sealed class WorldMapMinimap : MonoBehaviour, IPointerDownHandler, IDragHandler
    {
        private const int TexW = 256;
        private const int TexH = 144;

        private WorldMapView _mapView;
        private CampaignState _state;
        private RectTransform _mapRt;
        private Texture2D _baseTex;
        private RawImage _baseImg;
        private RectTransform _playerDot;
        private RectTransform _viewBox;
        private readonly Dictionary<string, Image> _nodeDots = new();
        private readonly Vector3[] _corners = new Vector3[4];

        public void Initialize(UiSkin skin, RectTransform parent, WorldMapView mapView, CampaignState state)
        {
            _mapView = mapView;
            _state = state;

            // Framed diorama minimap anchored to bottom-right inside SafeArea (matches 880x720 = 1.222 continent aspect!)
            RectTransform frame = skin.Box(parent, "MinimapFrame", new Color(0.06f, 0.08f, 0.12f, 0.94f), UiSkin.Brass, 2f, true);
            RectTransform outer = (RectTransform)frame.parent;
            UiSkin.AnchorRect(outer, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-14f, 68f), new Vector2(204f, 168f));

            var imgGo = new GameObject("MinimapImage");
            imgGo.transform.SetParent(frame, false);
            _mapRt = imgGo.AddComponent<RectTransform>();
            UiSkin.Stretch(_mapRt, 4f, 4f);
            _baseImg = imgGo.AddComponent<RawImage>();
            _baseImg.raycastTarget = true;

            Texture2D baked = Resources.Load<Texture2D>("WorldMap/MinimapBase");
            if (baked != null)
            {
                _baseImg.texture = baked;
            }
            else
            {
                _baseTex = GenerateBaseTexture(state);
                _baseImg.texture = _baseTex;
            }

            // Settlement markers (City / Castle / Village / Relic)
            _nodeDots.Clear();
            if (state != null && state.cities != null)
            {
                for (int i = 0; i < state.cities.Count; i++)
                {
                    CityData city = state.cities[i];
                    var dotGo = new GameObject("Dot_" + city.id);
                    dotGo.transform.SetParent(_mapRt, false);
                    var img = dotGo.AddComponent<Image>();
                    img.color = city.kind == SettlementKind.Relic
                        ? new Color(0.45f, 0.95f, 1f, 1f)
                        : CampaignCatalog.FactionColor(city.faction);
                    img.raycastTarget = false;
                    float sz = city.kind switch
                    {
                        SettlementKind.City => 8.5f,
                        SettlementKind.Castle => 6.0f,
                        SettlementKind.Relic => 6.5f,
                        _ => 4.2f
                    };
                    var rt = img.rectTransform;
                    rt.anchorMin = rt.anchorMax = ToUv(city.x, city.y);
                    rt.pivot = new Vector2(0.5f, 0.5f);
                    rt.sizeDelta = new Vector2(sz, sz);
                    rt.anchoredPosition = Vector2.zero;
                    if (city.kind == SettlementKind.Castle || city.kind == SettlementKind.Relic)
                        rt.localRotation = Quaternion.Euler(0f, 0f, 45f);
                    _nodeDots[city.id] = img;
                }
            }

            // Player beacon dot
            var pGo = new GameObject("PlayerDot");
            pGo.transform.SetParent(_mapRt, false);
            var pImg = pGo.AddComponent<Image>();
            pImg.color = new Color(1f, 0.92f, 0.30f, 1f);
            pImg.raycastTarget = false;
            _playerDot = pImg.rectTransform;
            _playerDot.sizeDelta = new Vector2(7f, 7f);

            // Live camera viewport frustum box (outlined hollow rectangle)
            var vbGo = new GameObject("ViewBox");
            vbGo.transform.SetParent(_mapRt, false);
            _viewBox = vbGo.AddComponent<RectTransform>();
            _viewBox.pivot = new Vector2(0.5f, 0.5f);
            AddOutlineEdge(_viewBox, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1.5f), new Vector2(0f, -0.75f));
            AddOutlineEdge(_viewBox, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1.5f), new Vector2(0f, 0.75f));
            AddOutlineEdge(_viewBox, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1.5f, 0f), new Vector2(0.75f, 0f));
            AddOutlineEdge(_viewBox, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(1.5f, 0f), new Vector2(-0.75f, 0f));

            // Forward pointer clicks on the image to this component
            var forward = imgGo.AddComponent<MinimapPointerForwarder>();
            forward.Owner = this;

            // Quiet dark-backed corner title chip for crisp readability
            RectTransform titleBg = skin.Box(outer, "TitleChip", new Color(0.05f, 0.06f, 0.08f, 0.88f), UiSkin.BrassDim, 1f, false);
            UiSkin.AnchorRect((RectTransform)titleBg.parent, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, 12f), new Vector2(78f, 18f));
            Text title = skin.Label(titleBg, "大陆舆图", 11, UiSkin.BrassBright, TextAnchor.MiddleCenter, true, false, false);
            UiSkin.Stretch(title.rectTransform, 0f, 0f);
        }

        private static void AddOutlineEdge(RectTransform parent, Vector2 min, Vector2 max, Vector2 size, Vector2 pos)
        {
            var e = new GameObject("Edge");
            e.transform.SetParent(parent, false);
            var img = e.AddComponent<Image>();
            img.color = new Color(1f, 1f, 1f, 0.90f);
            img.raycastTarget = false;
            var rt = img.rectTransform;
            rt.anchorMin = min;
            rt.anchorMax = max;
            rt.sizeDelta = size;
            rt.anchoredPosition = pos;
        }

        private static Vector2 ToUv(float mapX, float mapY)
        {
            float u = Mathf.Clamp01(mapX / CampaignConstants.MapWidth);
            float v = Mathf.Clamp01(1f - mapY / CampaignConstants.MapHeight);
            return new Vector2(u, v);
        }

        private void OnDestroy()
        {
            if (_baseTex != null) Destroy(_baseTex);
        }

        private void LateUpdate()
        {
            if (_state == null || _mapView == null || _mapRt == null) return;

            if (_playerDot != null && _state.player != null)
            {
                _playerDot.anchorMin = _playerDot.anchorMax = ToUv(_state.player.x, _state.player.y);
                _playerDot.anchoredPosition = Vector2.zero;
            }

            if (_state.cities != null)
            {
                for (int i = 0; i < _state.cities.Count; i++)
                {
                    CityData city = _state.cities[i];
                    if (city.kind != SettlementKind.Relic && _nodeDots.TryGetValue(city.id, out var img) && img != null)
                    {
                        img.color = CampaignCatalog.FactionColor(city.faction);
                    }
                }
            }

            // Update live camera frustum box on minimap
            Camera cam = _mapView.MapCamera;
            if (cam != null && _viewBox != null)
            {
                Vector2 p00 = _mapView.ScreenToMapPoint(new Vector2(0f, 0f));
                Vector2 p10 = _mapView.ScreenToMapPoint(new Vector2(Screen.width, 0f));
                Vector2 p01 = _mapView.ScreenToMapPoint(new Vector2(0f, Screen.height));
                Vector2 p11 = _mapView.ScreenToMapPoint(new Vector2(Screen.width, Screen.height));

                float minX = Mathf.Min(Mathf.Min(p00.x, p10.x), Mathf.Min(p01.x, p11.x));
                float maxX = Mathf.Max(Mathf.Max(p00.x, p10.x), Mathf.Max(p01.x, p11.x));
                float minY = Mathf.Min(Mathf.Min(p00.y, p10.y), Mathf.Min(p01.y, p11.y));
                float maxY = Mathf.Max(Mathf.Max(p00.y, p10.y), Mathf.Max(p01.y, p11.y));

                Vector2 uvMin = ToUv(minX, maxY);
                Vector2 uvMax = ToUv(maxX, minY);
                _viewBox.anchorMin = uvMin;
                _viewBox.anchorMax = uvMax;
                _viewBox.offsetMin = Vector2.zero;
                _viewBox.offsetMax = Vector2.zero;
            }
        }

        public void OnPointerDown(PointerEventData eventData) => JumpToPointer(eventData);
        public void OnDrag(PointerEventData eventData) => JumpToPointer(eventData);

        internal void JumpToPointer(PointerEventData eventData)
        {
            if (_mapView == null || _mapRt == null) return;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_mapRt, eventData.position, eventData.pressEventCamera, out Vector2 local))
                return;

            Rect r = _mapRt.rect;
            float u = Mathf.Clamp01((local.x - r.xMin) / Mathf.Max(1f, r.width));
            float v = Mathf.Clamp01((local.y - r.yMin) / Mathf.Max(1f, r.height));
            float mapX = u * CampaignConstants.MapWidth;
            float mapY = (1f - v) * CampaignConstants.MapHeight;
            _mapView.FocusOn(new Vector2(mapX, mapY), _mapView.Zoom);
        }

        private static Texture2D GenerateBaseTexture(CampaignState state)
        {
            var tex = new Texture2D(TexW, TexH, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            var px = new Color[TexW * TexH];
            for (int y = 0; y < TexH; y++)
            {
                float my = (1f - y / (float)(TexH - 1)) * CampaignConstants.MapHeight;
                float ny = my / CampaignConstants.MapHeight;
                for (int x = 0; x < TexW; x++)
                {
                    float mx = (x / (float)(TexW - 1)) * CampaignConstants.MapWidth;
                    float nx = mx / CampaignConstants.MapWidth;
                    float h = CampaignReliefMath.Height(state, mx, my);
                    float wSdf = CampaignReliefMath.WaterSdf(mx, my);

                    Color col;
                    if (wSdf < 0f || h < 2.2f)
                    {
                        float d = Mathf.Clamp01(-wSdf / 28f);
                        col = Color.Lerp(new Color(0.28f, 0.78f, 0.88f), new Color(0.11f, 0.42f, 0.70f), d);
                    }
                    else
                    {
                        if (ny < 0.28f) col = new Color(0.86f, 0.92f, 0.96f);
                        else if (nx < 0.36f) col = new Color(0.89f, 0.74f, 0.46f);
                        else if (nx > 0.63f && ny > 0.48f) col = new Color(0.62f, 0.72f, 0.42f);
                        else if (ny > 0.72f) col = new Color(0.62f, 0.81f, 0.38f);
                        else col = new Color(0.42f, 0.75f, 0.38f);

                        if (h > 26f) col = Color.Lerp(col, new Color(0.92f, 0.95f, 0.98f), 0.7f);
                        else if (h > 16f) col *= 0.85f;
                        if (wSdf < 4f) col = new Color(0.94f, 0.87f, 0.64f);
                        else if (CampaignReliefMath.RoadDistance(state, mx, my) < 9f)
                            col = Color.Lerp(col, new Color(0.95f, 0.88f, 0.66f), 0.65f);
                    }
                    px[y * TexW + x] = col;
                }
            }
            tex.SetPixels(px);
            tex.Apply(false, false);
            return tex;
        }
    }

    internal sealed class MinimapPointerForwarder : MonoBehaviour, IPointerDownHandler, IDragHandler
    {
        public WorldMapMinimap Owner;
        public void OnPointerDown(PointerEventData eventData) => Owner?.JumpToPointer(eventData);
        public void OnDrag(PointerEventData eventData) => Owner?.JumpToPointer(eventData);
    }
}
