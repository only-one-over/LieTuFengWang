using System.Collections.Generic;
using RiverMarch.Audio;
using RiverMarch.Campaign;
using RiverMarch.Mobile;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace RiverMarch.Town
{
    /// <summary>
    /// Walkable 3D Han-dynasty town street scene (ported from E:\game\src\scenes\TownScene.ts & townView.ts).
    /// Lets the player stroll their active V2 HD-head general down the faction-flagged street, see live
    /// lantern festival lights when city.festival > 0, walk to or tap any floating shop sign
    /// (西市 / 军营 / 客舍 / 府衙 / 营建 / 会馆 / 行囊), and open TownPanelController right over the street.
    /// Walking the street never consumes campaign days.
    /// </summary>
    public sealed class TownStreetController : MonoBehaviour
    {
        private struct StreetStop
        {
            public string Label;
            public TownTab Tab;
            public Vector3 WorldPos;
        }

        [SerializeField] private Camera streetCamera;
        [SerializeField] private GameObject[] generalPrefabs;
        [SerializeField] private GameObject festivalLanternRoot;
        [SerializeField] private Renderer[] factionBannerRenderers;
        [SerializeField] private Transform districtPreviewRoot;
        [SerializeField] private GameObject housePrefab;
        [SerializeField] private GameObject beaconPrefab;

        private static readonly StreetStop[] Stops =
        {
            new() { Label = "西市 · 交易", Tab = TownTab.Market,    WorldPos = new Vector3(-7.2f, 2.8f, -6f) },
            new() { Label = "军营 · 募兵", Tab = TownTab.Barracks,  WorldPos = new Vector3( 7.2f, 2.8f, -6f) },
            new() { Label = "客舍 · 休整", Tab = TownTab.Inn,       WorldPos = new Vector3(-7.2f, 2.8f,  6f) },
            new() { Label = "会馆 · 商路", Tab = TownTab.Shipments, WorldPos = new Vector3( 7.2f, 2.8f,  6f) },
            new() { Label = "府衙 · 政务", Tab = TownTab.Hall,      WorldPos = new Vector3( 0.0f, 3.6f, 18f) },
        };

        private CampaignRuntime _runtime;
        private CampaignState _state;
        private CityData _city;
        private UiSkin _skin;
        private Canvas _canvas;
        private RectTransform _safe;
        private RectTransform _signsLayer;
        private TownPanelController _panel;
        private AudioSettingsPanel _audioPanel;
        private Text _audioBtnText;
        private float _stepTimer = 0.24f;
        private Text _headerText;
        private Text _hintText;

        private Transform _hero;
        private Animator _heroAnim;
        private string _heroAnimState = "";
        private Vector3? _autoWalkTarget;
        private TownTab? _autoWalkTab;
        private readonly List<(RectTransform rt, StreetStop stop)> _signs = new();
        private readonly List<GameObject> _districtProps = new();

        public Canvas TownCanvas => _canvas;
        public TownPanelController Panel => _panel;
        public CityData ActiveCity => _city;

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
            _city = _state.cities.Find(t => t.id == _runtime.ActiveTownCityId) ?? _state.cities[0];
            if (streetCamera == null) streetCamera = Camera.main;

            GameObject preview = GameObject.Find("TownPreviewHero");
            if (preview != null) Destroy(preview);

            SpawnHero();
            ApplyCityTheme();
            RebuildDistrictWard();
            BuildUi();
            RefreshHeader();
            if (_runtime.PendingTownTab != TownTab.Market) OpenTab(_runtime.PendingTownTab);
            CampaignSave.Save(_state, out _);
        }

        private void OnDestroy()
        {
            _audioPanel?.Dispose();
            _skin?.Dispose();
            if (_canvas != null) Destroy(_canvas.gameObject);
        }

        private void SpawnHero()
        {
            OfficerDef off = CampaignCatalog.FindOfficer(_state.player.name);
            var go = new GameObject("TownHero");
            go.transform.position = new Vector3(0f, 0f, -14f);
            go.transform.rotation = Quaternion.identity;
            GameObject prefab = generalPrefabs != null && generalPrefabs.Length > 0
                ? generalPrefabs[Mathf.Clamp(off.GeneralPrefabIndex, 0, generalPrefabs.Length - 1)]
                : null;
            if (prefab != null)
            {
                GameObject inst = Instantiate(prefab, go.transform);
                inst.transform.localPosition = Vector3.zero;
                inst.transform.localRotation = Quaternion.identity;
                var trails = inst.GetComponentsInChildren<TrailRenderer>(true);
                for (int i = 0; i < trails.Length; i++) trails[i].emitting = false;
                _heroAnim = inst.GetComponentInChildren<Animator>(true);
                if (_heroAnim != null) { _heroAnim.applyRootMotion = false; _heroAnim.Play("idle", 0, 0f); }
            }
            _hero = go.transform;
        }

        private void ApplyCityTheme()
        {
            Color fac = CampaignCatalog.FactionColor(_city.faction);
            if (factionBannerRenderers != null)
            {
                for (int i = 0; i < factionBannerRenderers.Length; i++)
                {
                    Renderer r = factionBannerRenderers[i];
                    if (r == null) continue;
                    var m = new Material(r.sharedMaterial) { enableInstancing = false };
                    if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", fac);
                    r.sharedMaterial = m;
                }
            }
            if (festivalLanternRoot != null)
            {
                festivalLanternRoot.SetActive(_city.festival > 0);
            }
            if (Application.isPlaying)
            {
                bool fest = _city != null && _city.festival > 0;
                GameAudioManager.Ensure().SetSceneAudio(
                    fest ? BgmCue.TownFestival : BgmCue.Town,
                    fest ? AmbienceCue.TownFestival : AmbienceCue.TownDay,
                    1.0f);
            }
        }

        private void RebuildDistrictWard()
        {
            for (int i = 0; i < _districtProps.Count; i++)
            {
                if (_districtProps[i] != null) Destroy(_districtProps[i]);
            }
            _districtProps.Clear();
            if (districtPreviewRoot == null || _city == null) return;

            for (int i = 0; i < CampaignConstants.PlotCount; i++)
            {
                if (CampaignRules.IsPlotEmpty(_city, i)) continue;
                Vector2 pc = CampaignCatalog.PlotCoord(i);
                Vector3 wp = new Vector3(pc.x, 0f, -pc.y + 8f);
                bool isLocal = (LocalKind)_city.localBlocks[i] != LocalKind.None;
                GameObject src = isLocal && (LocalKind)_city.localBlocks[i] == LocalKind.Grove ? beaconPrefab : housePrefab;
                if (src == null) continue;
                GameObject inst = Instantiate(src, districtPreviewRoot);
                inst.transform.position = wp;
                inst.transform.localScale = Vector3.one * (isLocal ? 0.42f : 0.56f);
                _districtProps.Add(inst);
            }
        }

        private void BuildUi()
        {
            _skin = new UiSkin();
            _canvas = _skin.CreateCanvas("TownStreetCanvas", out _safe, 6);

            var signGo = new GameObject("ShopSigns");
            signGo.transform.SetParent(_safe, false);
            _signsLayer = signGo.AddComponent<RectTransform>();
            UiSkin.Stretch(_signsLayer);

            for (int i = 0; i < Stops.Length; i++)
            {
                StreetStop st = Stops[i];
                Button b = _skin.Btn(_signsLayer, st.Label, new Color(0.08f, 0.10f, 0.12f, 0.88f), () => WalkToOrOpen(st), 14, UiSkin.BrassBright, UiSkin.Brass);
                var rt = (RectTransform)b.transform;
                rt.sizeDelta = new Vector2(132f, 32f);
                _signs.Add((rt, st));
            }

            // Top bar
            RectTransform top = _skin.Box(_safe, "TownTop", UiSkin.Lacquer, UiSkin.Brass, 1.5f, true);
            RectTransform topOuter = (RectTransform)top.parent;
            topOuter.anchorMin = new Vector2(0f, 1f);
            topOuter.anchorMax = new Vector2(1f, 1f);
            topOuter.pivot = new Vector2(0.5f, 1f);
            topOuter.anchoredPosition = new Vector2(0f, -10f);
            topOuter.sizeDelta = new Vector2(-24f, 46f);

            _headerText = _skin.Label(top, "", 16, UiSkin.Parchment, TextAnchor.MiddleLeft, true, false);
            UiSkin.SetOffsets(_headerText.rectTransform, 16f, 2f, 412f, 2f);

            Button audBtn = _skin.Btn(top, "音量", UiSkin.Slate, () =>
            {
                if (_audioPanel == null) _audioPanel = new AudioSettingsPanel(_skin, _safe, SyncAudioButton);
                _audioPanel.Toggle();
            }, 14);
            _audioBtnText = audBtn.GetComponentInChildren<Text>();
            UiSkin.AnchorRect((RectTransform)audBtn.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-326f, 0f), new Vector2(66f, 32f));
            if (Application.isPlaying) SyncAudioButton();

            Button bldBtn = _skin.Btn(top, "营建", UiSkin.LacquerCard, () => OpenTab(TownTab.Build), 14, UiSkin.Parchment, UiSkin.BrassDim);
            UiSkin.AnchorRect((RectTransform)bldBtn.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-248f, 0f), new Vector2(72f, 32f));
            Button shpBtn = _skin.Btn(top, "会馆", UiSkin.LacquerCard, () => OpenTab(TownTab.Shipments), 14, UiSkin.Parchment, UiSkin.BrassDim);
            UiSkin.AnchorRect((RectTransform)shpBtn.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-170f, 0f), new Vector2(72f, 32f));
            Button pkBtn = _skin.Btn(top, "行囊", UiSkin.GoldBtn, () => OpenTab(TownTab.Pack), 14, UiSkin.BrassBright, UiSkin.Brass);
            UiSkin.AnchorRect((RectTransform)pkBtn.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-92f, 0f), new Vector2(72f, 32f));
            Button outBtn = _skin.Btn(top, "出城", UiSkin.Crimson, LeaveTown, 14, UiSkin.BrassBright, UiSkin.BrassDim);
            UiSkin.AnchorRect((RectTransform)outBtn.transform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-10f, 0f), new Vector2(74f, 32f));

            var sortie = _skin.Btn(top, "出征剿匪", UiSkin.Crimson, () =>
            {
                _runtime.PursueOnExit = true;
                _runtime.PendingOrderRouteCityId = "";
                LeaveTown();
            }, 14, UiSkin.BrassBright);
            sortie.interactable = CampaignRules.NearestBandit(_state, _city.x, _city.y) != null;
            UiSkin.AnchorRect((RectTransform)sortie.transform, new Vector2(1f,0f), new Vector2(1f,0f),
                new Vector2(-56f,-26f), new Vector2(100f,40f));

            // Bottom quick-nav bar (mobile tap shortcuts)
            var botGo = new GameObject("TownNav");
            botGo.transform.SetParent(_safe, false);
            var botRt = botGo.AddComponent<RectTransform>();
            botRt.anchorMin = new Vector2(0.5f, 0f);
            botRt.anchorMax = new Vector2(0.5f, 0f);
            botRt.pivot = new Vector2(0.5f, 0f);
            botRt.anchoredPosition = new Vector2(0f, 12f);
            botRt.sizeDelta = new Vector2(740f, 44f);
            var hlg = botGo.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 8f;
            hlg.childControlWidth = true; hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true; hlg.childForceExpandHeight = true;
            for (int i = 0; i < Stops.Length; i++)
            {
                StreetStop st = Stops[i];
                _skin.Btn(botRt, $"{i + 1} {st.Label}", UiSkin.LacquerCard, () => WalkToOrOpen(st), 14, UiSkin.Parchment, UiSkin.BrassDim);
            }

            _hintText = _skin.Label(_safe, "街市漫步不消耗天数 · 点击招牌前往或 WASD 漫步", 13, UiSkin.Muted, TextAnchor.MiddleCenter, false, false);
            UiSkin.AnchorRect(_hintText.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 62f), new Vector2(560f, 24f));

            _panel = new TownPanelController(
                _skin,
                _safe,
                () =>
                {
                    RefreshHeader();
                    ApplyCityTheme();
                    RebuildDistrictWard();
                    CampaignSave.Save(_state, out _);
                },
                cityId =>
                {
                    _runtime.PendingOrderRouteCityId = cityId;
                    LeaveTown();
                },
                RefreshHeader);
        }

        private void WalkToOrOpen(StreetStop stop)
        {
            if (_hero == null) { OpenTab(stop.Tab); return; }
            Vector3 target = new Vector3(Mathf.Clamp(stop.WorldPos.x * 0.55f, -4.2f, 4.2f), 0f, stop.WorldPos.z);
            if (Vector3.Distance(_hero.position, target) < 2.2f)
            {
                OpenTab(stop.Tab);
            }
            else
            {
                _autoWalkTarget = target;
                _autoWalkTab = stop.Tab;
            }
        }

        public void OpenTab(TownTab tab)
        {
            _autoWalkTarget = null;
            _autoWalkTab = null;
            _panel?.Open(_state, _city, tab);
        }

        private void SyncAudioButton()
        {
            if (_audioBtnText == null) return;
            GameAudioManager mgr = GameAudioManager.FindExisting();
            _audioBtnText.text = mgr != null && mgr.IsMuted ? "静音" : "音量";
        }

        private void LeaveTown()
        {
            CampaignSave.Save(_state, out _);
            _runtime?.ReturnToWorldMap();
        }

        private void Update()
        {
            if (_state == null || _hero == null) return;
            float dt = Time.deltaTime;
            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.escapeKey.wasPressedThisFrame)
                {
                    if (_audioPanel != null && _audioPanel.IsOpen) { _audioPanel.Close(); return; }
                    if (_panel != null && _panel.IsOpen) { _panel.Close(); return; }
                    LeaveTown();
                    return;
                }
                bool anyModal = (_panel != null && _panel.IsOpen) || (_audioPanel != null && _audioPanel.IsOpen);
                if (!anyModal)
                {
                    if (kb.digit1Key.wasPressedThisFrame) WalkToOrOpen(Stops[0]);
                    if (kb.digit2Key.wasPressedThisFrame) WalkToOrOpen(Stops[1]);
                    if (kb.digit3Key.wasPressedThisFrame) WalkToOrOpen(Stops[2]);
                    if (kb.digit4Key.wasPressedThisFrame) WalkToOrOpen(Stops[3]);
                    if (kb.digit5Key.wasPressedThisFrame) WalkToOrOpen(Stops[4]);
                    if (kb.bKey.wasPressedThisFrame) OpenTab(TownTab.Build);
                    if (kb.kKey.wasPressedThisFrame) OpenTab(TownTab.Pack);
                    if (kb.fKey.wasPressedThisFrame) OpenTab(TownTab.Shipments);
                }
            }

            bool moving = false;
            if ((_panel == null || !_panel.IsOpen) && (_audioPanel == null || !_audioPanel.IsOpen))
            {
                Vector2 input = Vector2.zero;
                if (kb != null)
                {
                    if (kb.wKey.isPressed || kb.upArrowKey.isPressed) input.y += 1f;
                    if (kb.sKey.isPressed || kb.downArrowKey.isPressed) input.y -= 1f;
                    if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) input.x += 1f;
                    if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) input.x -= 1f;
                }
                if (input.sqrMagnitude > 0.01f)
                {
                    _autoWalkTarget = null;
                    _autoWalkTab = null;
                    Vector3 dir = new Vector3(input.x, 0f, input.y).normalized;
                    _hero.position += dir * (5.6f * dt);
                    _hero.rotation = Quaternion.Slerp(_hero.rotation, Quaternion.LookRotation(dir), 10f * dt);
                    moving = true;
                }
                else if (_autoWalkTarget.HasValue)
                {
                    Vector3 to = _autoWalkTarget.Value - _hero.position;
                    to.y = 0f;
                    if (to.magnitude <= 0.45f)
                    {
                        TownTab? tab = _autoWalkTab;
                        _autoWalkTarget = null;
                        _autoWalkTab = null;
                        if (tab.HasValue) OpenTab(tab.Value);
                    }
                    else
                    {
                        Vector3 dir = to.normalized;
                        _hero.position += dir * (6.2f * dt);
                        _hero.rotation = Quaternion.Slerp(_hero.rotation, Quaternion.LookRotation(dir), 10f * dt);
                        moving = true;
                    }
                }
                else
                {
                    // Tap ground to stroll on touch/mouse
                    bool tryPick = false;
                    Vector2 pickPos = Vector2.zero;
                    var ts = Touchscreen.current;
                    if (ts != null && ts.primaryTouch.press.wasPressedThisFrame)
                    {
                        int tid = ts.primaryTouch.touchId.ReadValue();
                        if (EventSystem.current == null || !EventSystem.current.IsPointerOverGameObject(tid))
                        {
                            tryPick = true;
                            pickPos = ts.primaryTouch.position.ReadValue();
                        }
                    }
                    else
                    {
                        var mouse = Mouse.current;
                        if (mouse != null && mouse.leftButton.wasPressedThisFrame && (EventSystem.current == null || !EventSystem.current.IsPointerOverGameObject()))
                        {
                            tryPick = true;
                            pickPos = mouse.position.ReadValue();
                        }
                    }
                    if (tryPick && streetCamera != null)
                    {
                        Ray r = streetCamera.ScreenPointToRay(pickPos);
                        if (new Plane(Vector3.up, Vector3.zero).Raycast(r, out float enter))
                        {
                            _autoWalkTarget = r.GetPoint(enter);
                            _autoWalkTab = null;
                        }
                    }
                }

                Vector3 p = _hero.position;
                p.x = Mathf.Clamp(p.x, -4.6f, 4.6f);
                p.z = Mathf.Clamp(p.z, -16f, 17f);
                p.y = 0f;
                _hero.position = p;
            }

            if (_heroAnim != null)
            {
                string want = moving ? "walk" : "idle";
                if (_heroAnimState != want) { _heroAnimState = want; _heroAnim.CrossFadeInFixedTime(want, 0.14f, 0); }
            }

            if (moving)
            {
                _stepTimer -= dt;
                if (_stepTimer <= 0f)
                {
                    _stepTimer = 0.42f;
                    string surf = Mathf.Abs(_hero.position.x) <= 4.3f ? "stone" : "earth";
                    GameAudioManager.FindExisting()?.PlaySurfaceStep(surf);
                }
            }

            if (streetCamera != null)
            {
                Vector3 desired = _hero.position + new Vector3(0.4f, 4.2f, -8.2f);
                streetCamera.transform.position = Vector3.Lerp(streetCamera.transform.position, desired, 6f * dt);
                streetCamera.transform.LookAt(_hero.position + Vector3.up * 1.6f + Vector3.forward * 4.2f);
            }

            UpdateSigns();
        }

        private void UpdateSigns()
        {
            if (streetCamera == null || _signsLayer == null) return;
            bool show = _panel == null || !_panel.IsOpen;
            Camera uiCam = _canvas != null && _canvas.renderMode == RenderMode.ScreenSpaceCamera ? _canvas.worldCamera : null;
            for (int i = 0; i < _signs.Count; i++)
            {
                var (rt, stop) = _signs[i];
                if (!show) { rt.gameObject.SetActive(false); continue; }
                Vector3 sp = streetCamera.WorldToScreenPoint(stop.WorldPos);
                if (sp.z < 1f || sp.x < -30f || sp.x > streetCamera.pixelWidth + 30f || sp.y < 60f || sp.y > streetCamera.pixelHeight - 60f)
                {
                    rt.gameObject.SetActive(false);
                    continue;
                }
                rt.gameObject.SetActive(true);
                RectTransformUtility.ScreenPointToLocalPointInRectangle(_signsLayer, sp, uiCam, out Vector2 lp);
                rt.anchoredPosition = lp;
            }
        }

        private void RefreshHeader()
        {
            if (_headerText == null || _city == null || _state == null) return;
            _headerText.text = $"<color=#E8BE73>{CampaignCatalog.FactionBanner(_city.faction)} · {_city.name}街市</color>   第 {_state.day} 日   军资 {_state.player.gold}   粮草 {_state.player.food}   士气 {_state.player.morale}   兵力 {_state.player.troops.Total}/{CampaignRules.TroopCapacity(_state)}"
                             + (_city.festival > 0 ? "   <color=#FFB85C>◆ 华灯节庆中</color>" : "");
        }
    }
}
