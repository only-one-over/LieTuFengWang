using System;
using System.Collections.Generic;
using RiverMarch.Audio;
using RiverMarch.Campaign;
using RiverMarch.Mobile;
using UnityEngine;
using UnityEngine.UI;

namespace RiverMarch.Town
{
    public enum TownTab
    {
        Market = 0,
        Shipments = 1,
        Barracks = 2,
        Inn = 3,
        Hall = 4,
        Build = 5,
        Pack = 6,
        Horses = 7,
        Smith = 8
    }

    /// <summary>
    /// Full touch-friendly Three Kingdoms city management, trade, shipment, barracks promotion,
    /// 6x4 district & neighborhood construction, lantern festival, and equipment/spoils modal.
    /// Shared across WorldMap quick-entry (Phase 1+) and the walkable 3D Town street view (Phase 4).
    /// </summary>
    public sealed class TownPanelController
    {
        private readonly UiSkin _skin;
        private readonly Action _onChanged;
        private readonly Action<string> _onTrackShipmentCity;
        private readonly Action _onClosed;

        private GameObject _root;
        private Text _titleText;
        private Text _resourceText;
        private Text _feedbackText;
        private RectTransform _tabBar;
        private GameObject _scrollWrap;
        private RectTransform _bodyContent;
        private GameObject _packRoot;
        private readonly Button[] _tabButtons = new Button[TabLabels.Length];
        private readonly Image[] _tabUnderlines = new Image[TabLabels.Length];
        private readonly Text[] _tabCaptions = new Text[TabLabels.Length];

        private CampaignState _state;
        private CityData _city;
        private TownTab _tab = TownTab.Market;
        private bool _bulkBuy = false;
        private int _selectedPlot = -1;
        private bool _buildLocalMode = false;
        private bool _relocating = false;
        private BuildingKind _relocateKind;

        // Bannerlord-style 3-column visual inventory state
        private int _packFilter = 0; // 0=全部 1=装备 2=战利品 3=特产 4=兵库
        private PackSelection _packSel = PackSelection.Gear(GearId.Tunic);
        private readonly Dictionary<string, Sprite> _iconCache = new();
        private Texture2D _heroPortrait;

        private enum PackEntryKind { Gear, Spoil, Good, Weapon, Shield, Mount }
        private struct PackSelection
        {
            public PackEntryKind Kind;
            public int Index;
            public static PackSelection Gear(GearId g) => new() { Kind = PackEntryKind.Gear, Index = (int)g };
            public static PackSelection Spoil(SpoilId s) => new() { Kind = PackEntryKind.Spoil, Index = (int)s };
            public static PackSelection Good(GoodKind g) => new() { Kind = PackEntryKind.Good, Index = (int)g };
            public static PackSelection Weapon(int i) => new() { Kind = PackEntryKind.Weapon, Index = i };
            public static PackSelection Shield(int i) => new() { Kind = PackEntryKind.Shield, Index = i };
            public static PackSelection Mount() => new() { Kind = PackEntryKind.Mount, Index = 0 };
            public bool Matches(PackEntryKind k, int idx) => Kind == k && Index == idx;
        }

        private static readonly string[] TabLabels = { "西市", "会馆", "军营", "客舍", "府衙", "营建", "行囊", "马厩", "铁匠铺" };
        private static readonly string[] PackFilterLabels = { "全部", "装备", "战利品", "特产", "兵库" };

        private Sprite LoadIcon(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            if (_iconCache.TryGetValue(key, out Sprite cached)) return cached;
            Sprite s = Resources.Load<Sprite>("ItemIcons/" + key);
            _iconCache[key] = s;
            return s;
        }

        public bool IsOpen => _root != null && _root.activeSelf;

        public TownPanelController(
            UiSkin skin,
            RectTransform parent,
            Action onChanged,
            Action<string> onTrackShipmentCity,
            Action onClosed)
        {
            _skin = skin;
            _onChanged = onChanged;
            _onTrackShipmentCity = onTrackShipmentCity;
            _onClosed = onClosed;
            Build(parent);
        }

        private void Build(RectTransform parent)
        {
            Image scrim = _skin.Img(parent, "TownModalScrim", _skin.White, UiSkin.DimScrim, true);
            UiSkin.Stretch(scrim.rectTransform);
            _root = scrim.gameObject;

            // Major ledger window with subtle bronze corner rivets
            RectTransform panel = _skin.Box(scrim.transform, "TownModal", UiSkin.LacquerSolid, UiSkin.BrassDim, 2.2f, true);
            RectTransform outer = (RectTransform)panel.parent;
            UiSkin.AnchorRect(outer, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1100f, 624f));

            // Header masthead
            _titleText = _skin.DisplayLabel(panel, "城池", 25, UiSkin.BrassBright, TextAnchor.MiddleLeft, true);
            UiSkin.AnchorRect(_titleText.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(20f, -10f), new Vector2(440f, 34f));

            _resourceText = _skin.Label(panel, "", 13, UiSkin.Parchment, TextAnchor.MiddleRight, false, false);
            UiSkin.AnchorRect(_resourceText.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-108f, -10f), new Vector2(540f, 34f));

            Button closeBtn = _skin.Btn(panel, "出城", UiSkin.LacquerCard, Close, 14, UiSkin.BrassBright, UiSkin.BrassDim);
            UiSkin.AnchorRect((RectTransform)closeBtn.transform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-16f, -11f), new Vector2(78f, 32f));

            // Single-line underline ledger tab strip (no heavy boxy rainbow buttons)
            var tabGo = new GameObject("TabBar");
            tabGo.transform.SetParent(panel, false);
            _tabBar = tabGo.AddComponent<RectTransform>();
            _tabBar.anchorMin = new Vector2(0f, 1f);
            _tabBar.anchorMax = new Vector2(1f, 1f);
            _tabBar.pivot = new Vector2(0.5f, 1f);
            _tabBar.anchoredPosition = new Vector2(0f, -48f);
            _tabBar.sizeDelta = new Vector2(-32f, 34f);
            var hlg = tabGo.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 4f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;

            for (int i = 0; i < TabLabels.Length; i++)
            {
                TownTab t = (TownTab)i;
                Button b = _skin.TabBtn(_tabBar, TabLabels[i], () => SelectTab(t), out Image ul, out Text cap, 15);
                _tabButtons[i] = b;
                _tabUnderlines[i] = ul;
                _tabCaptions[i] = cap;
            }

            Image tabRule = _skin.Divider(panel, "TabRule", UiSkin.BrassDim);
            tabRule.rectTransform.anchorMin = new Vector2(0f, 1f);
            tabRule.rectTransform.anchorMax = new Vector2(1f, 1f);
            tabRule.rectTransform.pivot = new Vector2(0.5f, 1f);
            tabRule.rectTransform.anchoredPosition = new Vector2(0f, -83f);
            tabRule.rectTransform.sizeDelta = new Vector2(-32f, 1.2f);

            // Standard scroll body (Market, Shipments, Barracks, Inn, Hall, Build, Horses, Smith)
            _scrollWrap = new GameObject("BodyWrap");
            _scrollWrap.transform.SetParent(panel, false);
            var bwRt = _scrollWrap.AddComponent<RectTransform>();
            UiSkin.SetOffsets(bwRt, 16f, 40f, 16f, 92f);
            _bodyContent = _skin.CreateScrollArea(bwRt, "TownScroll", 8f, 10f);

            // Dedicated 3-column Bannerlord inventory surface (pinned Left/Center + scrollable Right icon grid)
            _packRoot = new GameObject("PackThreeColumnRoot");
            _packRoot.transform.SetParent(panel, false);
            var prRt = _packRoot.AddComponent<RectTransform>();
            UiSkin.SetOffsets(prRt, 16f, 40f, 16f, 92f);
            _packRoot.SetActive(false);

            // Subtle hairline footer
            Image footRule = _skin.Divider(panel, "FootRule", new Color(UiSkin.BrassDim.r, UiSkin.BrassDim.g, UiSkin.BrassDim.b, 0.45f));
            footRule.rectTransform.anchorMin = new Vector2(0f, 0f);
            footRule.rectTransform.anchorMax = new Vector2(1f, 0f);
            footRule.rectTransform.pivot = new Vector2(0.5f, 0f);
            footRule.rectTransform.anchoredPosition = new Vector2(0f, 36f);
            footRule.rectTransform.sizeDelta = new Vector2(-32f, 1f);

            Image footBg = _skin.Img(panel, "Footer", _skin.White, new Color(0f, 0f, 0f, 0.28f), false);
            footBg.rectTransform.anchorMin = Vector2.zero;
            footBg.rectTransform.anchorMax = new Vector2(1f, 0f);
            footBg.rectTransform.pivot = new Vector2(0.5f, 0f);
            footBg.rectTransform.anchoredPosition = Vector2.zero;
            footBg.rectTransform.sizeDelta = new Vector2(0f, 36f);
            _feedbackText = _skin.Label(footBg.transform, "", 13, UiSkin.Brass, TextAnchor.MiddleLeft, false, false);
            UiSkin.Stretch(_feedbackText.rectTransform, 18f, 2f);

            _root.SetActive(false);
        }

        public void Open(CampaignState state, CityData city, TownTab initialTab = TownTab.Market)
        {
            _state = state;
            _city = city;
            _tab = city == null ? TownTab.Pack : initialTab;
            _selectedPlot = -1;
            _relocating = false;
            _packSel = PackSelection.Gear(_state.worn.armor);
            if (_heroPortrait != null) { UnityEngine.Object.Destroy(_heroPortrait); _heroPortrait = null; }
            _heroPortrait = RiverMarch.Battle.HeroPortraitService.LoadOrCapture();
            _feedbackText.text = city != null ? $"已入{city.name}。" : "点击右侧图标查看详情、比对属性并穿戴或使用。";
            _root.SetActive(true);
            Refresh();
        }

        public void Close()
        {
            if (_root != null) _root.SetActive(false);
            if (_heroPortrait != null) { UnityEngine.Object.Destroy(_heroPortrait); _heroPortrait = null; }
            GameAudioManager.FindExisting()?.PlayUi(UiSoundKind.Cancel);
            _onClosed?.Invoke();
        }

        private void SelectTab(TownTab tab)
        {
            if (_city == null && tab != TownTab.Pack) return;
            _tab = tab;
            _relocating = false;
            GameAudioManager.FindExisting()?.PlayUi(UiSoundKind.Tab);
            Refresh();
        }

        private void Notify(string msg, UiSoundKind sound = UiSoundKind.Click)
        {
            if (_feedbackText != null) _feedbackText.text = msg ?? "";
            if (sound != UiSoundKind.Click) GameAudioManager.FindExisting()?.PlayUi(sound);
            _onChanged?.Invoke();
            Refresh();
        }

        public void Refresh()
        {
            if (_state == null || !IsOpen) return;
            int cap = CampaignRules.TroopCapacity(_state);
            _titleText.text = _city != null
                ? $"<color=#D6AE66>{CampaignCatalog.FactionBanner(_city.faction)}</color> · {_city.name}   <size=13><color=#A59B8A>守军 {_city.garrison}"
                  + (_city.festival > 0 ? $" · 灯市剩 {_city.festival} 日" : "") + "</color></size>"
                : "行囊  ·  披挂与军需";

            _resourceText.text = $"第 {_state.day} 日  |  军资 <color=#E8CA88>{_state.player.gold}</color>  |  粮草 {_state.player.food}  |  士气 {_state.player.morale}  |  兵力 {_state.player.troops.Total}/{cap}  |  历练 {_state.training}";

            for (int i = 0; i < _tabButtons.Length; i++)
            {
                bool allowed = _city != null || i == (int)TownTab.Pack;
                _tabButtons[i].gameObject.SetActive(allowed);
                bool active = (int)_tab == i;
                if (_tabUnderlines[i] != null) _tabUnderlines[i].color = active ? UiSkin.BrassBright : Color.clear;
                if (_tabCaptions[i] != null)
                {
                    _tabCaptions[i].color = active ? UiSkin.BrassBright : UiSkin.Muted;
                    _tabCaptions[i].fontStyle = active ? FontStyle.Bold : FontStyle.Normal;
                }
            }

            bool isPack = _tab == TownTab.Pack;
            if (_scrollWrap != null) _scrollWrap.SetActive(!isPack);
            if (_packRoot != null) _packRoot.SetActive(isPack);

            if (isPack)
            {
                BuildPack();
                return;
            }

            UiSkin.ClearChildren(_bodyContent);
            switch (_tab)
            {
                case TownTab.Market: BuildMarket(); break;
                case TownTab.Shipments: BuildShipments(); break;
                case TownTab.Barracks: BuildBarracks(); break;
                case TownTab.Inn: BuildInn(); break;
                case TownTab.Hall: BuildHall(); break;
                case TownTab.Build: BuildDistrict(); break;
                case TownTab.Horses: BuildMountShop(true); break;
                case TownTab.Smith: BuildMountShop(false); break;
            }
        }

        private void BuildMountShop(bool horses)
        {
            PartyState party = _state.player;
            Sprite horseIcon = horses ? LoadIcon("mount_horse") : LoadIcon("gear_7");
            AddSectionTitle($"当前 · {Stable.Catalog[party.mountId].name}　{Stable.Catalog[8 + party.barding].name}　{Stable.Catalog[11 + party.stirrups].name}　{Stable.Catalog[14 + party.bridle].name}");
            AddSectionTitle(horses ? "马厩 · 速度 / 耐力 / 冲撞　购入后自动换骑，闲置坐骑半价回收"
                : "铁匠铺 · 速度 / 耐力 / 冲撞 加值　马甲、镫、缰各选一件，马鞍在行囊中更换");
            for (int i = horses ? 0 : 8; i < (horses ? 8 : Stable.Catalog.Length); i++)
            {
                int id = i;
                var item = Stable.Catalog[id];
                bool owned = Stable.Owns(party, id);
                bool equipped = Stable.Worn(party, id);
                RectTransform card = _skin.Box(_bodyContent, "Mount_" + id, equipped ? new Color(0.18f, 0.14f, 0.09f, 0.94f) : UiSkin.LacquerCard, equipped ? UiSkin.Brass : UiSkin.BrassDim, 1.1f, false);
                ((RectTransform)card.parent).sizeDelta = new Vector2(0f, 54f);
                var mle = card.parent.gameObject.AddComponent<LayoutElement>();
                mle.minHeight = 54f; mle.preferredHeight = 54f;
                var row = card.gameObject.AddComponent<HorizontalLayoutGroup>();
                row.padding = new RectOffset(10, 12, 5, 5);
                row.spacing = 10f;
                row.childControlWidth = true; row.childControlHeight = true;
                row.childForceExpandWidth = false; row.childForceExpandHeight = true;

                if (horseIcon != null)
                {
                    var ic = _skin.Img(card, "Icon", horseIcon, owned ? Color.white : new Color(0.75f, 0.68f, 0.60f, 0.72f), false);
                    ic.preserveAspect = true;
                    UiSkin.SetFlex(ic, 0f, 44f, 44f);
                }

                var label = _skin.Label(card, $"<b>{item.name}</b>　<color=#C9B996>{item.speed} / {item.stamina} / {item.impact}</color>　<size=13><color=#9F9584>{item.note}</color></size>", 14, UiSkin.Parchment);
                UiSkin.SetFlex(label, 1f);
                if (owned && !equipped && item.price > 0)
                {
                    var sell = _skin.Btn(card, $"卖出 +{item.price / 2}", UiSkin.Slate,
                        () => Notify(Stable.Trade(_state, id, true), UiSoundKind.Coin), 13, UiSkin.Parchment, UiSkin.BrassDim);
                    UiSkin.SetFlex(sell, 0f, 108f);
                }
                string action = equipped ? "使用中" : owned ? "换用" : item.price < 0 ? "战斗缴获" : $"购入 {item.price} 资";
                var button = _skin.Btn(card, action, equipped ? UiSkin.Lacquer : (owned ? UiSkin.Jade : UiSkin.GoldBtn),
                    () => Notify(Stable.Trade(_state, id), UiSoundKind.Equip), 13, equipped ? UiSkin.Brass : UiSkin.Parchment, equipped ? UiSkin.BrassDim : UiSkin.Brass);
                button.interactable = !equipped && (owned || item.price >= 0 && party.gold >= item.price);
                UiSkin.SetFlex(button, 0f, 124f);
            }
        }

        private void AddSectionTitle(string text)
        {
            RectTransform r = UiSkin.AddFixedRow(_bodyContent, "Sec", 30f, 6f);
            Text t = _skin.Label(r, text, 17, UiSkin.Brass, TextAnchor.MiddleLeft, true, false);
            UiSkin.SetFlex(t, 1f);
        }

        private void AddNote(string text, float height = 28f)
        {
            RectTransform r = UiSkin.AddFixedRow(_bodyContent, "Note", height, 6f);
            Text t = _skin.Label(r, text, 14, UiSkin.Muted, TextAnchor.MiddleLeft, false, true);
            UiSkin.SetFlex(t, 1f);
        }

        private void BuildMarket()
        {
            int load = CampaignRules.CargoLoad(_state);
            int hold = CampaignRules.CargoHoldCapacity(_state);
            float spd = CampaignRules.GetTravelInfo(_state, _city.x, _city.y).Speed;
            int qty = _bulkBuy ? 5 : 1;

            RectTransform top = UiSkin.AddFixedRow(_bodyContent, "MarketTop", 38f, 10f);
            Text info = _skin.Label(top, $"货舱载重：{load} / {hold}   当前行速：{spd:F0} 里/秒   累计贸易盈亏：{_state.profit}   本城仓容：{CampaignRules.WarehouseCapacity(_city)}", 15, UiSkin.Parchment);
            UiSkin.SetFlex(info, 1f);
            Button bulkBtn = _skin.Btn(top, _bulkBuy ? "批量：×5（点击切×1）" : "批量：×1（点击切×5）", _bulkBuy ? UiSkin.GoldBtn : UiSkin.Slate, () => { _bulkBuy = !_bulkBuy; Refresh(); }, 14);
            UiSkin.SetFlex(bulkBtn, 0f, 200f);

            GoodKind spec = CampaignRules.Specialty(_city);
            for (int i = 0; i < CampaignConstants.GoodCount; i++)
            {
                GoodKind g = (GoodKind)i;
                WareDef w = CampaignCatalog.Wares[i];
                MarketQuote m = CampaignRules.GetMarket(_city, g);
                int owned = _state.cargo[g];
                int avg = owned > 0 ? Mathf.RoundToInt((float)_state.basis[g] / owned) : 0;
                TradeQuote bq = CampaignRules.QuoteTrade(_state, _city, g, true, qty);
                TradeQuote sq = CampaignRules.QuoteTrade(_state, _city, g, false, qty);

                // Find best external city sell price
                string bestCity = "";
                int bestBid = 0;
                for (int c = 0; c < _state.cities.Count; c++)
                {
                    CityData other = _state.cities[c];
                    if (other == _city) continue;
                    int bid = CampaignRules.GetMarket(other, g).SellPrice;
                    if (bid > bestBid) { bestBid = bid; bestCity = other.name; }
                }

                RectTransform card = _skin.Box(_bodyContent, "Ware_" + w.Name, UiSkin.LacquerCard, g == spec ? UiSkin.Brass : UiSkin.BrassDim, 1.2f, false);
                ((RectTransform)card.parent).sizeDelta = new Vector2(0f, 64f);
                var le = card.parent.gameObject.AddComponent<LayoutElement>();
                le.minHeight = 64f; le.preferredHeight = 64f;
                var hlg = card.gameObject.AddComponent<HorizontalLayoutGroup>();
                hlg.padding = new RectOffset(10, 14, 6, 6);
                hlg.spacing = 12f;
                hlg.childControlWidth = true; hlg.childControlHeight = true;
                hlg.childForceExpandWidth = false; hlg.childForceExpandHeight = true;

                Sprite goodIcon = LoadIcon($"good_{i}");
                if (goodIcon != null)
                {
                    RectTransform slotBox = _skin.Box(card, "IconBox", new Color(0.06f, 0.055f, 0.048f, 0.92f), g == spec ? UiSkin.Brass : UiSkin.BrassDim, 1f, false);
                    UiSkin.SetFlex(slotBox.parent, 0f, 52f, 52f);
                    var ic = _skin.Img(slotBox, "Icon", goodIcon, Color.white, false);
                    ic.preserveAspect = true;
                    UiSkin.Stretch(ic.rectTransform, 3f, 3f);
                }

                string tag = g == spec ? " <color=#D6AE66>[特产]</color>" : "";
                Text left = _skin.Label(card, $"<b>{w.Name}</b>{tag}　重 {w.Weight}\n<size=13><color=#A59B8A>库存 {m.Stock} · 买 {m.BuyPrice} / 卖 {m.SellPrice} · 最高外城：{bestCity}({bestBid})</color></size>", 15, UiSkin.Parchment);
                UiSkin.SetFlex(left, 1f);

                Text own = _skin.Label(card, $"持有 {owned}\n<size=13><color=#D6AE66>均价 {(owned > 0 ? avg.ToString() : "—")}</color></size>", 14, UiSkin.Parchment, TextAnchor.MiddleCenter);
                UiSkin.SetFlex(own, 0f, 108f);

                Button buyBtn = _skin.Btn(card, bq.Quantity > 0 ? $"买 ×{bq.Quantity} (-{bq.TotalGold})" : "不可买", bq.Quantity > 0 ? UiSkin.GoldBtn : UiSkin.Slate, () => Notify(CampaignRules.ExecuteTrade(_state, _city, g, true, qty), UiSoundKind.Coin), 13, bq.Quantity > 0 ? UiSkin.BrassBright : UiSkin.Muted, bq.Quantity > 0 ? UiSkin.Brass : UiSkin.BrassDim);
                buyBtn.interactable = bq.Quantity > 0;
                UiSkin.SetFlex(buyBtn, 0f, 146f);

                Button sellBtn = _skin.Btn(card, sq.Quantity > 0 ? $"卖 ×{sq.Quantity} (+{sq.TotalGold})" : "不可卖", UiSkin.Slate, () => Notify(CampaignRules.ExecuteTrade(_state, _city, g, false, qty), UiSoundKind.Coin), 13, sq.Quantity > 0 ? UiSkin.Parchment : UiSkin.Muted, UiSkin.BrassDim);
                sellBtn.interactable = sq.Quantity > 0;
                UiSkin.SetFlex(sellBtn, 0f, 146f);
            }
        }

        private void BuildShipments()
        {
            AddSectionTitle($"商旅会馆　（已履约 {_state.deliveries} 次 · 持有灯帖 {_state.invitations} 张 · 营木 {_state.bag.GetSpoil(SpoilId.Timber)} 份）");
            if (_state.shipment.active)
            {
                ShipmentContract j = _state.shipment;
                CityData dest = _state.cities.Find(t => t.id == j.dest);
                string destName = dest != null ? dest.name : j.dest;
                string gName = CampaignCatalog.Wares[(int)j.good].Name;
                int need = CampaignRules.ShipmentNeeded(_state, j);

                AddNote($"当前货契：运送 <b>{gName} × {j.count}</b> 至 <b>{destName}</b>　货款 {j.payment}　期限第 {j.due} 日（按期另奖营木 +{j.wood}）", 36f);
                AddNote(need > 0 ? $"尚缺 {gName} × {need}，请在西市补齐。" : "货物已备齐，前往目标城池交付！", 26f);

                RectTransform row = UiSkin.AddFixedRow(_bodyContent, "ShipAct", 44f, 10f);
                if (j.dest == _city.id)
                {
                    Button fin = _skin.Btn(row, "交付货契", UiSkin.GoldBtn, () => Notify(CampaignRules.FulfillShipment(_state, _city), UiSoundKind.Coin), 16, UiSkin.BrassBright, UiSkin.BrassBright);
                    fin.interactable = need == 0;
                    UiSkin.SetFlex(fin, 0f, 170f);
                }
                else
                {
                    Button go = _skin.Btn(row, $"启程前往{destName}", UiSkin.Jade, () => { string id = j.dest; Close(); _onTrackShipmentCity?.Invoke(id); }, 16);
                    UiSkin.SetFlex(go, 0f, 200f);
                }
                Button cancel = _skin.Btn(row, "解约（保留货物）", UiSkin.Crimson, () => Notify(CampaignRules.CancelShipment(_state)), 15);
                UiSkin.SetFlex(cancel, 0f, 170f);
                return;
            }

            List<ShipmentContract> offers = CampaignRules.GetShipmentOffers(_state, _city);
            if (offers.Count == 0)
            {
                AddNote(_city.nextOrder > _state.day ? $"本城货契冷却中，将于第 {_city.nextOrder} 日重新发单。" : "当前暂无可用商路货单。");
                return;
            }

            for (int i = 0; i < offers.Count; i++)
            {
                ShipmentContract o = offers[i];
                CityData dest = _state.cities.Find(t => t.id == o.dest);
                string destName = dest != null ? dest.name : o.dest;
                string gName = CampaignCatalog.Wares[(int)o.good].Name;
                string destId = o.dest;

                RectTransform card = _skin.Box(_bodyContent, "Offer_" + i, UiSkin.LacquerCard, UiSkin.BrassDim, 1.5f, false);
                ((RectTransform)card.parent).sizeDelta = new Vector2(0f, 68f);
                var le = card.parent.gameObject.AddComponent<LayoutElement>();
                le.minHeight = 68f; le.preferredHeight = 68f;
                var hlg = card.gameObject.AddComponent<HorizontalLayoutGroup>();
                hlg.padding = new RectOffset(14, 14, 6, 6);
                hlg.spacing = 10f;
                hlg.childControlWidth = true; hlg.childControlHeight = true;
                hlg.childForceExpandWidth = false; hlg.childForceExpandHeight = true;

                Text txt = _skin.Label(card, $"<b>送往 {destName}</b>：<b>{gName} × {o.count}</b>\n<size=13><color=#E8BE73>货款 {o.payment} · 声望 +1 · 灯帖 +1 · 按期（第 {o.due} 日前）奖营木 +{o.wood}</color></size>", 16, UiSkin.Parchment);
                UiSkin.SetFlex(txt, 1f);

                Button b1 = _skin.Btn(card, "采购并接单", UiSkin.Jade, () => Notify(CampaignRules.SignShipment(_state, _city, destId, true)), 14);
                UiSkin.SetFlex(b1, 0f, 140f);
                Button b2 = _skin.Btn(card, "仅接单", UiSkin.Cobalt, () => Notify(CampaignRules.SignShipment(_state, _city, destId, false)), 14);
                UiSkin.SetFlex(b2, 0f, 100f);
            }
        }

        private void BuildBarracks()
        {
            int injured = _city.wounded.Total, ready = _city.recovered.Total;
            if (injured + ready > 0)
            {
                AddSectionTitle($"伤兵营 · 疗养 {injured} 人　待归队 {ready} 人　医馆资助剩余 {_city.medicalDays} 日");
                var ward = UiSkin.AddFixedRow(_bodyContent, "Hospital", 46f, 10f);
                var fund = _skin.Btn(ward, $"拨款 {FieldHospital.Funding} 资 · 加速 {FieldHospital.Duration} 日", UiSkin.Cobalt,
                    () => Notify(FieldHospital.Fund(_state, _city)), 15);
                fund.interactable = injured > 0 && _city.medicalDays == 0;
                UiSkin.SetFlex(fund, 1f);
                var recall = _skin.Btn(ward, "康复士兵归队", UiSkin.Jade,
                    () => Notify(FieldHospital.Recall(_state, _city)), 15);
                recall.interactable = ready > 0;
                UiSkin.SetFlex(recall, 1f);
            }
            var (df, dg) = CampaignRules.DailyCost(_state, true);
            AddSectionTitle($"募兵与操练　（守军 {_city.garrison} · 留守底线 60 · 日耗粮 {df} / 日饷 {dg}）");

            RectTransform recRow = UiSkin.AddFixedRow(_bodyContent, "RecruitRow", 48f, 10f);
            for (int i = 0; i < 3; i++)
            {
                Branch br = (Branch)i;
                UnitDef u = CampaignCatalog.Units[i];
                bool local = CampaignRules.LocalBranch(_city) == br;
                int cost = CampaignRules.RecruitCost(_city, br);
                Button b = _skin.Btn(recRow, $"{(local ? "乡勇" : "招募")}{u.Name}（{cost} 资 · 日饷 {u.Wage}）", local ? UiSkin.GoldBtn : UiSkin.Jade, () => Notify(CampaignRules.Recruit(_state, _city, br), UiSoundKind.Recruit), 15);
                UiSkin.SetFlex(b, 1f);
                Button b5 = _skin.Btn(recRow, "×5", UiSkin.Cobalt, () =>
                {
                    int hired = 0; string last = "";
                    for (int k = 0; k < 5; k++)
                    {
                        last = CampaignRules.Recruit(_state, _city, br);
                        if (last.Contains("入伍")) hired++; else break;
                    }
                    Notify(hired > 0 ? $"招募{u.Name} ×{hired}。" : last, hired > 0 ? UiSoundKind.Recruit : UiSoundKind.Click);
                }, 15);
                UiSkin.SetFlex(b5, 0f, 52f);
            }

            RectTransform trRow = UiSkin.AddFixedRow(_bodyContent, "TrainRow", 42f, 10f);
            Button trainBtn = _skin.Btn(trRow, $"操练一日（30 资 + 驻留粮饷，历练 +{CampaignRules.TrainingGain(_city)}）", UiSkin.GoldBtn, () => Notify(CampaignRules.Train(_state, _city), UiSoundKind.Recruit), 15, UiSkin.BrassBright);
            UiSkin.SetFlex(trainBtn, 0f, 460f);
            Text rosterTxt = _skin.Label(trRow, $"现有：步系 {_state.player.troops.BranchTotal(Branch.Infantry)} · 骑系 {_state.player.troops.BranchTotal(Branch.Cavalry)} · 弓系 {_state.player.troops.BranchTotal(Branch.Archer)}", 14, UiSkin.Parchment);
            UiSkin.SetFlex(rosterTxt, 1f);

            AddSectionTitle($"兵种晋升　（当前历练 {_state.training}）");
            for (int i = 0; i < CampaignCatalog.Promotions.Length; i++)
            {
                PromotionPath p = CampaignCatalog.Promotions[i];
                UnitDef from = CampaignCatalog.Units[(int)p.From];
                UnitDef to = CampaignCatalog.Units[(int)p.To];
                int haveFrom = _state.player.troops[p.From];
                int haveTo = _state.player.troops[p.To];

                RectTransform row = UiSkin.AddFixedRow(_bodyContent, "Promo_" + i, 42f, 8f);
                Text lbl = _skin.Label(row, $"<b>{from.Name}</b>({haveFrom}) → <b><color=#E8BE73>{to.Name}</color></b>({haveTo})　<size=13><color=#B8C6C8>{p.Trait} · {to.Cost} 资 · {p.Points} 历练 · 日饷 {to.Wage}</color></size>", 15, UiSkin.Parchment);
                UiSkin.SetFlex(lbl, 1f);
                bool can = haveFrom > 0 && _state.training >= p.Points && _state.player.gold >= to.Cost;
                Button pb = _skin.Btn(row, "晋升", can ? UiSkin.Jade : UiSkin.Slate, () => Notify(CampaignRules.Promote(_state, p), UiSoundKind.Recruit), 14);
                pb.interactable = can;
                UiSkin.SetFlex(pb, 0f, 96f);
            }
        }

        private void BuildInn()
        {
            var (sf, sg) = CampaignRules.DailyCost(_state, false);
            AddSectionTitle("客舍 · 补给与休整");
            AddNote($"驻留一日消耗粮草 {sf}、军饷 {sg}，无行军马料消耗。当前粮草 {_state.player.food}，士气 {_state.player.morale}/100。");

            RectTransform row = UiSkin.AddFixedRow(_bodyContent, "InnRow", 50f, 12f);
            Button food1 = _skin.Btn(row, "购粮 +20 份（30 军资）", UiSkin.Jade, () => Notify(CampaignRules.Supply(_state, false)), 16);
            UiSkin.SetFlex(food1, 1f);
            Button food5 = _skin.Btn(row, "购粮 +100 份（150 军资）", UiSkin.Cobalt, () =>
            {
                int bought = 0;
                for (int k = 0; k < 5; k++)
                {
                    if (CampaignRules.Supply(_state, false).Contains("补入")) bought += 20; else break;
                }
                Notify(bought > 0 ? $"补入粮草 {bought} 份。" : "军资不足。");
            }, 16);
            UiSkin.SetFlex(food5, 1f);
            Button rest = _skin.Btn(row, "休整一日（15 资，士气 +14）", UiSkin.GoldBtn, () => Notify(CampaignRules.Supply(_state, true)), 16, UiSkin.BrassBright);
            UiSkin.SetFlex(rest, 1f);
        }

        private void BuildHall()
        {
            string facName = CampaignCatalog.FactionBanner(_city.faction);
            AddSectionTitle($"{_city.name}府衙 · 投军与悬赏");
            AddNote(_state.hasPledge
                ? $"当前效力：<b>{CampaignCatalog.FactionBanner(_state.pledge)}军</b>（带兵上限 +40，每座己方城池每日发放 10 军资）。"
                : "当前状态：<b>独立义军</b>（可自由进出十二城；投军后可攻打敌国城池并领取日饷）。");

            if (!_state.hasPledge && _city.faction != FactionId.Bandit)
            {
                RectTransform pr = UiSkin.AddFixedRow(_bodyContent, "PledgeRow", 46f, 10f);
                Button pb = _skin.Btn(pr, $"投效{facName}军", UiSkin.GoldBtn, () => Notify(CampaignRules.PledgeTo(_state, _city.faction)), 16, UiSkin.BrassBright);
                UiSkin.SetFlex(pb, 0f, 220f);
            }

            AddSectionTitle($"平匪悬赏　（赏金 {CampaignConstants.BountyGold} 军资 · 已平匪 {_state.victories}/3）");
            if (_state.enemies.Count == 0)
            {
                AddNote("三路匪患已全部肃清！");
            }
            else if (!string.IsNullOrEmpty(_state.contractEnemyId))
            {
                EnemyParty tgt = _state.enemies.Find(e => e.id == _state.contractEnemyId);
                AddNote($"已领悬赏：清剿 <b>{(tgt != null ? tgt.name : _state.contractEnemyId)}</b>（歼灭后自动领取 {CampaignConstants.BountyGold} 军资赏金）。");
            }
            else
            {
                EnemyParty near = CampaignRules.NearestBandit(_state, _city.x, _city.y);
                RectTransform br = UiSkin.AddFixedRow(_bodyContent, "BountyRow", 44f, 10f);
                Button bb = _skin.Btn(br, $"领取悬赏：清剿{near.name}（{near.troops.Total} 人）", UiSkin.Crimson, () =>
                {
                    _state.contractEnemyId = near.id;
                    Notify($"已领取平匪悬赏：{near.name}。");
                }, 15);
                UiSkin.SetFlex(bb, 0f, 340f);
            }
        }

        private void BuildDistrict()
        {
            NeighborhoodStats ward = CampaignRules.GetNeighborhood(_city);
            RectTransform top = UiSkin.AddFixedRow(_bodyContent, "BuildTop", 38f, 8f);
            Text stat = _skin.Label(top, $"存粮 {_city.harvest}/{CampaignRules.GranaryCapacity(_city)}（+{CampaignRules.FoodDaily(_city)}/日）  税银 {_city.revenue}/300（+{CampaignRules.IncomeDaily(_city)}/日）  住户 {ward.Families}/{ward.Beds}  营业市摊 {ward.OpenMarkets}/{ward.Markets}  营木 {_state.bag.GetSpoil(SpoilId.Timber)}", 14, UiSkin.Parchment);
            UiSkin.SetFlex(stat, 1f);

            RectTransform act = UiSkin.AddFixedRow(_bodyContent, "BuildAct", 38f, 8f);
            UiSkin.SetFlex(_skin.Btn(act, "领税银", UiSkin.GoldBtn, () => Notify(CampaignRules.ClaimCityResource(_state, _city, true), UiSoundKind.Coin), 14), 0f, 92f);
            UiSkin.SetFlex(_skin.Btn(act, "取余粮", UiSkin.Jade, () => Notify(CampaignRules.ClaimCityResource(_state, _city, false), UiSoundKind.Equip), 14), 0f, 92f);
            UiSkin.SetFlex(_skin.Btn(act, "拨粮+10", UiSkin.Cobalt, () => Notify(CampaignRules.StoreFoodInCity(_state, _city), UiSoundKind.Equip), 14), 0f, 96f);
            UiSkin.SetFlex(_skin.Btn(act, $"办灯市(灯帖{_state.invitations})", UiSkin.Crimson, () => Notify(CampaignRules.HoldFestival(_state, _city), UiSoundKind.Festival), 14), 0f, 146f);
            UiSkin.SetFlex(_skin.Btn(act, "驻留1日", UiSkin.Slate, () => { string w = CampaignRules.AdvanceDay(_state, false); Notify(string.IsNullOrEmpty(w) ? "驻留一日，城务推进。" : w); }, 14), 0f, 92f);
            UiSkin.SetFlex(_skin.Btn(act, _buildLocalMode ? "切：城建六坊" : "切：民生街巷", UiSkin.GoldBtn, () => { _buildLocalMode = !_buildLocalMode; _relocating = false; Refresh(); }, 14, UiSkin.BrassBright), 0f, 140f);

            if (_city.project.active)
            {
                AddNote($"施工中：<b>{CampaignCatalog.Buildings[(int)_city.project.kind].Name}</b>，剩余 <b>{_city.project.remaining}</b>/{_city.project.days} 日。", 24f);
            }

            // 6x4 plot grid
            var gridGo = new GameObject("PlotGrid");
            gridGo.transform.SetParent(_bodyContent, false);
            var gridRt = gridGo.AddComponent<RectTransform>();
            gridRt.sizeDelta = new Vector2(0f, 228f);
            var gridLe = gridGo.AddComponent<LayoutElement>();
            gridLe.minHeight = 224f; gridLe.preferredHeight = 224f;
            var glg = gridGo.AddComponent<GridLayoutGroup>();
            glg.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            glg.constraintCount = 6;
            glg.cellSize = new Vector2(158f, 50f);
            glg.spacing = new Vector2(6f, 6f);
            glg.childAlignment = TextAnchor.MiddleCenter;

            for (int i = 0; i < CampaignConstants.PlotCount; i++)
            {
                int idx = i;
                bool empty = CampaignRules.IsPlotEmpty(_city, i);
                bool selected = i == _selectedPlot;
                string label = CampaignRules.PlotTenantLabel(_city, i);
                Color bg = selected ? UiSkin.GoldBtn : (empty ? new Color(0.11f, 0.14f, 0.13f, 0.90f) : ((LocalKind)_city.localBlocks[i] != LocalKind.None ? UiSkin.Jade : UiSkin.Cobalt));
                Button pb = _skin.Btn(gridGo.transform, label, bg, () => OnPlotClicked(idx), 13, selected ? UiSkin.BrassBright : UiSkin.Parchment, selected ? UiSkin.BrassBright : UiSkin.BrassDim);
                Text pt = pb.GetComponentInChildren<Text>();
                if (pt != null) pt.lineSpacing = 0.9f;
            }

            if (_relocating)
            {
                AddNote($"正在迁建 <b>{CampaignCatalog.Buildings[(int)_relocateKind].Name}</b>：请点击上方任意空地完成迁建。", 26f);
                return;
            }

            if (!_buildLocalMode)
            {
                AddSectionTitle("城建六坊（选中空地开工 / 共边邻接：水田+水车+3粮，商会+常平仓+5钱，讲武堂+望楼+2历练）");
                for (int i = 0; i < CampaignConstants.BuildingCount; i++)
                {
                    BuildingKind k = (BuildingKind)i;
                    BuildingDef def = CampaignCatalog.Buildings[i];
                    int lv = CampaignRules.BuildingLevel(_city, k);
                    var (rank, timber, cost, days) = CampaignRules.EstimateBuild(_state, _city, k);
                    RectTransform row = UiSkin.AddFixedRow(_bodyContent, "Bld_" + i, 40f, 8f);
                    Text t = _skin.Label(row, $"<b>{def.Name}</b> Lv.{lv}　<size=13><color=#B8C6C8>{def.Detail}" + (lv < 3 ? $" · 下级 {cost} 资(抵木{timber})/{days}日" : " · 已满级") + "</color></size>", 14, UiSkin.Parchment);
                    UiSkin.SetFlex(t, 1f);
                    if (lv < 3)
                    {
                        Button bb = _skin.Btn(row, lv == 0 ? "在选地建造" : "原址升级", UiSkin.Jade, () =>
                        {
                            int plot = lv > 0 ? _city.buildingPlots[i] : _selectedPlot;
                            if (plot < 0) Notify("请先点击上方网格中的一块空地。");
                            else Notify(CampaignRules.StartBuild(_state, _city, k, plot), UiSoundKind.Build);
                        }, 13);
                        UiSkin.SetFlex(bb, 0f, 110f);
                    }
                    if (lv > 0)
                    {
                        Button rb = _skin.Btn(row, "迁建", UiSkin.Slate, () => { _relocating = true; _relocateKind = k; Refresh(); }, 13);
                        UiSkin.SetFlex(rb, 0f, 68f);
                    }
                }
            }
            else
            {
                AddSectionTitle("民生街巷（即刻落成，拆除返还一半军资）");
                for (int i = 1; i <= 3; i++)
                {
                    LocalKind lk = (LocalKind)i;
                    LocalDef def = CampaignCatalog.Locals[i];
                    RectTransform row = UiSkin.AddFixedRow(_bodyContent, "Loc_" + i, 40f, 8f);
                    Text t = _skin.Label(row, $"<b>{def.Name}</b>（{def.Cost} 资）　<size=13><color=#B8C6C8>{def.Detail}</color></size>", 14, UiSkin.Parchment);
                    UiSkin.SetFlex(t, 1f);
                    Button pb = _skin.Btn(row, "在选地落成", UiSkin.Jade, () =>
                    {
                        if (_selectedPlot < 0) Notify("请先点击上方网格中的一块空地。");
                        else Notify(CampaignRules.PlaceLocal(_state, _city, lk, _selectedPlot), UiSoundKind.Build);
                    }, 13);
                    UiSkin.SetFlex(pb, 0f, 116f);
                }
                if (_selectedPlot >= 0 && (LocalKind)_city.localBlocks[_selectedPlot] != LocalKind.None)
                {
                    RectTransform dr = UiSkin.AddFixedRow(_bodyContent, "DelLoc", 38f, 8f);
                    Button db = _skin.Btn(dr, "拆除当前选中民生建筑", UiSkin.Crimson, () => Notify(CampaignRules.RemoveLocal(_state, _city, _selectedPlot), UiSoundKind.Build), 14);
                    UiSkin.SetFlex(db, 0f, 220f);
                }
            }
        }

        private void OnPlotClicked(int index)
        {
            if (_relocating)
            {
                string msg = CampaignRules.RelocateBuilding(_city, _relocateKind, index);
                _relocating = false;
                _selectedPlot = index;
                Notify(msg);
                return;
            }
            _selectedPlot = index;
            Refresh();
        }

        private void BuildPack()
        {
            if (_packRoot == null) return;
            UiSkin.ClearChildren(_packRoot.transform);

            // Bannerlord-style 3-column layout: Left (Paperdoll + Equipped 2x2 + Ledger) | Center (Large 3D Item Preview + Delta + Action) | Right (Filter + 4-col Visual Icon Grid)
            BuildPackLeftColumn(_packRoot.transform);
            BuildPackCenterColumn(_packRoot.transform);
            BuildPackRightColumn(_packRoot.transform);
        }

        private void BuildPackLeftColumn(Transform parent)
        {
            RectTransform col = _skin.Box(parent, "PackLeft", new Color(0.068f, 0.060f, 0.052f, 0.94f), UiSkin.BrassDim, 1.2f, true);
            var outer = (RectTransform)col.parent;
            outer.anchorMin = new Vector2(0f, 0f);
            outer.anchorMax = new Vector2(0.245f, 1f);
            outer.offsetMin = Vector2.zero;
            outer.offsetMax = new Vector2(-5f, 0f);

            OfficerDef off = CampaignCatalog.FindOfficer(_state.player.name);
            string heroTitle = string.IsNullOrWhiteSpace(_state.player.name) ? off.Name : _state.player.name;

            // Portrait + Officer identity (uses player's actual customized 3D hero bust portrait!)
            var pGo = new GameObject("Portrait");
            pGo.transform.SetParent(col, false);
            var pRaw = pGo.AddComponent<RawImage>();
            Texture2D pTex = _heroPortrait != null ? _heroPortrait : Resources.Load<Texture2D>(off.PortraitResource);
            pRaw.texture = pTex;
            pRaw.uvRect = _heroPortrait != null ? new Rect(0f, 0f, 1f, 1f) : new Rect(0.18f, 0.08f, 0.64f, 0.86f);
            pRaw.color = pTex != null ? Color.white : UiSkin.Slate;
            UiSkin.AnchorRect(pRaw.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(12f, -12f), new Vector2(58f, 64f));

            Text nameTxt = _skin.Label(col, $"<b>{heroTitle}</b>\n<size=11><color=#B5A282>{off.Army} · {off.Trait}</color></size>\n<size=11><color=#8F8678>{off.Bonus}</color></size>", 14, UiSkin.BrassBright, TextAnchor.UpperLeft, false, true);
            nameTxt.rectTransform.anchorMin = new Vector2(0f, 1f);
            nameTxt.rectTransform.anchorMax = new Vector2(1f, 1f);
            nameTxt.rectTransform.pivot = new Vector2(0.5f, 1f);
            nameTxt.rectTransform.offsetMin = new Vector2(78f, -78f);
            nameTxt.rectTransform.offsetMax = new Vector2(-10f, -12f);

            Image div1 = _skin.Divider(col, "Div1", UiSkin.BrassDim);
            div1.rectTransform.anchorMin = new Vector2(0f, 1f);
            div1.rectTransform.anchorMax = new Vector2(1f, 1f);
            div1.rectTransform.pivot = new Vector2(0.5f, 1f);
            div1.rectTransform.anchoredPosition = new Vector2(0f, -84f);
            div1.rectTransform.sizeDelta = new Vector2(-20f, 1f);

            Text eqTitle = _skin.Label(col, "当前披挂", 12, UiSkin.Brass, TextAnchor.MiddleLeft, true, false);
            eqTitle.rectTransform.anchorMin = new Vector2(0f, 1f);
            eqTitle.rectTransform.anchorMax = new Vector2(1f, 1f);
            eqTitle.rectTransform.pivot = new Vector2(0.5f, 1f);
            eqTitle.rectTransform.anchoredPosition = new Vector2(0f, -90f);
            eqTitle.rectTransform.sizeDelta = new Vector2(-24f, 20f);

            // 2x2 square equipped icon slots
            var eqGridGo = new GameObject("EquippedGrid");
            eqGridGo.transform.SetParent(col, false);
            var eqRt = eqGridGo.AddComponent<RectTransform>();
            eqRt.anchorMin = new Vector2(0.5f, 1f);
            eqRt.anchorMax = new Vector2(0.5f, 1f);
            eqRt.pivot = new Vector2(0.5f, 1f);
            eqRt.anchoredPosition = new Vector2(0f, -112f);
            eqRt.sizeDelta = new Vector2(216f, 198f);
            var egl = eqGridGo.AddComponent<GridLayoutGroup>();
            egl.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            egl.constraintCount = 2;
            egl.cellSize = new Vector2(104f, 95f);
            egl.spacing = new Vector2(8f, 8f);

            GearId[] wornIds = { _state.worn.armor, _state.worn.boots, _state.worn.saddle, _state.worn.token };
            for (int s = 0; s < 4; s++)
            {
                GearId gid = wornIds[s];
                GearDef g = CampaignCatalog.Gear[(int)gid];
                bool sel = _packSel.Matches(PackEntryKind.Gear, (int)gid);
                _skin.ItemTile(
                    eqRt,
                    "EqSlot_" + s,
                    LoadIcon($"gear_{(int)gid}"),
                    g.Name.Substring(0, 1),
                    GearTierColor(gid),
                    sel,
                    false,
                    CampaignCatalog.SlotName(g.Slot),
                    g.Name,
                    () => { _packSel = PackSelection.Gear(gid); BuildPack(); });
            }

            Image div2 = _skin.Divider(col, "Div2", UiSkin.BrassDim);
            div2.rectTransform.anchorMin = new Vector2(0f, 1f);
            div2.rectTransform.anchorMax = new Vector2(1f, 1f);
            div2.rectTransform.pivot = new Vector2(0.5f, 1f);
            div2.rectTransform.anchoredPosition = new Vector2(0f, -318f);
            div2.rectTransform.sizeDelta = new Vector2(-20f, 1f);

            // Compact stat ledger
            var (hpBonus, movePct, horsePct, stamBonus, posture, cargoCap) = ComputePackStats(_state.worn);
            string statText =
                $"<color=#C9B996>生命加成</color>    <b>+{hpBonus}</b>\n" +
                $"<color=#C9B996>步战移速</color>    <b>{movePct:+0;-0;0}%</b>\n" +
                $"<color=#C9B996>坐骑速度</color>    <b>{horsePct:+0;-0;0}%</b>  <size=11><color=#8F8678>({Stable.Catalog[Stable.Breed(_state)].name})</color></size>\n" +
                $"<color=#C9B996>体力回复</color>    <b>+{stamBonus}/秒</b>\n" +
                $"<color=#C9B996>护甲架势</color>    <b>{posture:F0}</b>\n" +
                $"<color=#C9B996>商队载重</color>    <b>{CampaignRules.CargoLoad(_state)} / {cargoCap}</b>";

            Text statLbl = _skin.Label(col, statText, 12, UiSkin.Parchment, TextAnchor.UpperLeft, false, true);
            statLbl.lineSpacing = 1.42f;
            UiSkin.SetOffsets(statLbl.rectTransform, 14f, 10f, 12f, 326f);
        }

        private void BuildPackCenterColumn(Transform parent)
        {
            RectTransform col = _skin.Box(parent, "PackCenter", new Color(0.078f, 0.068f, 0.058f, 0.96f), UiSkin.BrassDim, 1.2f, true);
            var outer = (RectTransform)col.parent;
            outer.anchorMin = new Vector2(0.245f, 0f);
            outer.anchorMax = new Vector2(0.545f, 1f);
            outer.offsetMin = new Vector2(5f, 0f);
            outer.offsetMax = new Vector2(-5f, 0f);

            string title = "未选择";
            string subTag = "";
            string desc = "点击左侧已穿戴槽或右侧图标格查看物品详情。";
            string detailRows = "";
            Sprite previewIcon = null;
            Color tierCol = UiSkin.BrassDim;
            string primaryLabel = "";
            Color primaryBg = UiSkin.Slate;
            bool primaryEnabled = false;
            Action primaryAction = null;
            string secondaryLabel = "";
            bool secondaryEnabled = false;
            Action secondaryAction = null;

            switch (_packSel.Kind)
            {
                case PackEntryKind.Gear:
                {
                    GearId id = (GearId)Mathf.Clamp(_packSel.Index, 0, CampaignConstants.GearCount - 1);
                    GearDef g = CampaignCatalog.Gear[(int)id];
                    bool owned = _state.bag.GetGear(id) > 0;
                    bool worn = _state.worn.Get(g.Slot) == id;
                    previewIcon = LoadIcon($"gear_{(int)id}");
                    tierCol = GearTierColor(id);
                    title = g.Name;
                    subTag = $"{CampaignCatalog.SlotName(g.Slot)} · {(worn ? "穿戴中" : owned ? "已拥有" : g.Price > 0 ? $"售价 {g.Price} 资" : "初始")}";
                    desc = g.Detail;

                    // Compute Bannerlord-style green/red stat delta vs currently worn piece in same slot
                    var curStats = ComputePackStats(_state.worn);
                    var cand = new Outfit
                    {
                        armor = _state.worn.armor,
                        boots = _state.worn.boots,
                        saddle = _state.worn.saddle,
                        token = _state.worn.token
                    };
                    cand.Set(g.Slot, id);
                    var nextStats = ComputePackStats(cand);
                    detailRows =
                        $"生命加成   {FormatDelta(nextStats.hp - curStats.hp, "", false)}\n" +
                        $"步战移速   {FormatDelta(nextStats.move - curStats.move, "%", false)}\n" +
                        $"骑乘速度   {FormatDelta(nextStats.horse - curStats.horse, "%", false)}\n" +
                        $"体力回复   {FormatDelta(nextStats.stam - curStats.stam, "/秒", false)}\n" +
                        $"护甲架势   {FormatDelta(Mathf.RoundToInt(nextStats.posture - curStats.posture), "", false)}\n" +
                        $"商队载重   {FormatDelta(nextStats.cargo - curStats.cargo, "", false)}";

                    if (worn) { primaryLabel = "已穿戴"; primaryBg = UiSkin.Lacquer; primaryEnabled = false; }
                    else if (owned) { primaryLabel = "穿戴"; primaryBg = UiSkin.GoldBtn; primaryEnabled = true; primaryAction = () => Notify(CampaignRules.EquipGear(_state, id), UiSoundKind.Equip); }
                    else if (_city != null && g.Price > 0)
                    {
                        primaryLabel = $"购买 ({g.Price} 资)";
                        primaryBg = _state.player.gold >= g.Price ? UiSkin.Crimson : UiSkin.Slate;
                        primaryEnabled = _state.player.gold >= g.Price;
                        primaryAction = () => Notify(CampaignRules.BuyGear(_state, id), UiSoundKind.Coin);
                    }
                    else { primaryLabel = "进城购置"; primaryBg = UiSkin.Slate; primaryEnabled = false; }
                    break;
                }
                case PackEntryKind.Spoil:
                {
                    SpoilId id = (SpoilId)Mathf.Clamp(_packSel.Index, 0, CampaignConstants.SpoilCount - 1);
                    SpoilDef s = CampaignCatalog.Spoils[(int)id];
                    int cnt = _state.bag.GetSpoil(id);
                    previewIcon = LoadIcon($"spoil_{(int)id}");
                    tierCol = id == SpoilId.Gem ? new Color(0.88f, 0.72f, 0.34f) : (id == SpoilId.Bronze ? new Color(0.68f, 0.56f, 0.34f) : UiSkin.BrassDim);
                    title = s.Name;
                    subTag = $"战利品 · 持有 ×{cnt}";
                    desc = s.Detail;
                    detailRows =
                        $"回收单价   <color=#E8CA88>{s.Price} 军资</color>\n" +
                        $"库存总值   <color=#E8CA88>{s.Price * cnt} 军资</color>\n" +
                        $"当前状态   {(cnt > 0 ? "可用于军务或西市变卖" : "暂无库存")}";

                    bool usable = id == SpoilId.Manual || id == SpoilId.Herbs || id == SpoilId.Ration;
                    if (usable)
                    {
                        primaryLabel = "使用";
                        primaryBg = cnt > 0 ? UiSkin.Jade : UiSkin.Slate;
                        primaryEnabled = cnt > 0;
                        primaryAction = () => Notify(CampaignRules.UseSpoil(_state, id), UiSoundKind.Equip);
                        if (_city != null)
                        {
                            secondaryLabel = $"变卖 +{s.Price} 资";
                            secondaryEnabled = cnt > 0;
                            secondaryAction = () => Notify(CampaignRules.SellSpoil(_state, id), UiSoundKind.Coin);
                        }
                    }
                    else if (_city != null)
                    {
                        primaryLabel = $"变卖 (+{s.Price} 资)";
                        primaryBg = cnt > 0 ? UiSkin.GoldBtn : UiSkin.Slate;
                        primaryEnabled = cnt > 0;
                        primaryAction = () => Notify(CampaignRules.SellSpoil(_state, id), UiSoundKind.Coin);
                    }
                    else { primaryLabel = "进城可卖"; primaryBg = UiSkin.Slate; primaryEnabled = false; }
                    break;
                }
                case PackEntryKind.Good:
                {
                    int gi = Mathf.Clamp(_packSel.Index, 0, CampaignConstants.GoodCount - 1);
                    GoodKind gk = (GoodKind)gi;
                    WareDef w = CampaignCatalog.Wares[gi];
                    int owned = _state.cargo[gk];
                    int avg = owned > 0 ? Mathf.RoundToInt((float)_state.basis[gk] / owned) : 0;
                    previewIcon = LoadIcon($"good_{gi}");
                    tierCol = new Color(0.55f, 0.72f, 0.60f);
                    title = w.Name;
                    subTag = $"贸易特产 · 载重 {w.Weight} · 持有 ×{owned}";
                    desc = $"基准市价 {w.BasePrice} 军资，跨城低买高卖可赚取差价。";
                    detailRows =
                        $"持有数量   {owned}\n" +
                        $"买入均价   {(owned > 0 ? avg + " 资" : "—")}\n" +
                        $"总占载重   {owned * w.Weight}";
                    if (_city != null)
                    {
                        primaryLabel = "前往西市交易";
                        primaryBg = UiSkin.GoldBtn;
                        primaryEnabled = true;
                        primaryAction = () => SelectTab(TownTab.Market);
                    }
                    else { primaryLabel = "进城交易"; primaryBg = UiSkin.Slate; primaryEnabled = false; }
                    break;
                }
                case PackEntryKind.Weapon:
                {
                    int wi = Mathf.Clamp(_packSel.Index, 0, EquipmentCatalog.Weapons.Length - 1);
                    var w = EquipmentCatalog.Weapons[wi];
                    previewIcon = LoadIcon($"wep_{w.VisualWeaponIndex}");
                    ColorUtility.TryParseHtmlString(EquipmentCatalog.TierHex(w.Tier), out tierCol);
                    title = w.Name;
                    subTag = $"兵库图鉴 · {EquipmentCatalog.TierLabel(w.Tier)} · {(w.TwoHanded ? "双手" : "单手")}";
                    desc = "多文明制式/传奇兵器图鉴。可在主菜单「兵种编辑」中按人物阶位为自创兵种配发。";
                    detailRows =
                        $"攻击加成   <b>+{w.Damage:F0}</b>\n" +
                        $"打击距离   {w.Reach:F1}m  |  射程 {w.Range:F0}m\n" +
                        $"重量负重   {w.Weight:F1}  |  出手间隔 {w.Interval:F2}s\n" +
                        $"制式造价   {w.Cost} 资  |  日饷 +{w.Wage}";
                    break;
                }
                case PackEntryKind.Shield:
                {
                    int si = Mathf.Clamp(_packSel.Index, 0, EquipmentCatalog.Shields.Length - 1);
                    var sh = EquipmentCatalog.Shields[si];
                    previewIcon = LoadIcon($"shd_{sh.VisualShieldIndex}");
                    ColorUtility.TryParseHtmlString(EquipmentCatalog.TierHex(sh.Tier), out tierCol);
                    title = sh.Name;
                    subTag = $"兵库图鉴 · {EquipmentCatalog.TierLabel(sh.Tier)} · 盾牌";
                    desc = "搭配单手兵器可提升生命与格挡防御。可在「兵种编辑」中配置。";
                    detailRows =
                        $"生命加成   <b>+{sh.HpBonus:F0}</b>\n" +
                        $"防御加成   <b>+{sh.Defense:F0}</b>\n" +
                        $"重量负重   {sh.Weight:F1}\n" +
                        $"制式造价   {sh.Cost} 资  |  日饷 +{sh.Wage}";
                    break;
                }
                case PackEntryKind.Mount:
                {
                    int breed = Stable.Breed(_state);
                    var m = Stable.Catalog[breed];
                    previewIcon = LoadIcon("mount_horse");
                    tierCol = UiSkin.Brass;
                    title = m.name;
                    subTag = $"当前坐骑 · {m.note}";
                    desc = "可在城中「马厩」更换战马，在「铁匠铺」置办马甲、马镫与缰绳。";
                    detailRows =
                        $"速度评级   <b>{m.speed}</b>\n" +
                        $"耐力评级   <b>{m.stamina}</b>\n" +
                        $"冲撞冲击   <b>{m.impact}</b>\n" +
                        $"马具搭配   {Stable.Catalog[8 + _state.player.barding].name} / {Stable.Catalog[11 + _state.player.stirrups].name}";
                    if (_city != null)
                    {
                        primaryLabel = "前往马厩";
                        primaryBg = UiSkin.GoldBtn;
                        primaryEnabled = true;
                        primaryAction = () => SelectTab(TownTab.Horses);
                    }
                    break;
                }
            }

            // Large 3D silhouette showcase frame
            RectTransform stage = _skin.Box(col, "PreviewStage", new Color(0.052f, 0.046f, 0.040f, 0.98f), tierCol, 1.8f, false);
            var stOuter = (RectTransform)stage.parent;
            UiSkin.AnchorRect(stOuter, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -16f), new Vector2(152f, 152f));
            if (previewIcon != null)
            {
                var pImg = _skin.Img(stage, "BigIcon", previewIcon, Color.white, false);
                pImg.preserveAspect = true;
                UiSkin.Stretch(pImg.rectTransform, 10f, 10f);
            }
            else
            {
                Text g = _skin.Label(stage, title.Length > 0 ? title.Substring(0, 1) : "?", 48, UiSkin.Muted, TextAnchor.MiddleCenter, false, false);
                UiSkin.Stretch(g.rectTransform);
            }

            Text tLbl = _skin.DisplayLabel(col, title, 24, UiSkin.BrassBright, TextAnchor.MiddleCenter, true);
            UiSkin.AnchorRect(tLbl.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -176f), new Vector2(276f, 30f));

            Text sLbl = _skin.Label(col, subTag, 12, tierCol, TextAnchor.MiddleCenter, true, false);
            UiSkin.AnchorRect(sLbl.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -206f), new Vector2(276f, 20f));

            Image dRule = _skin.Divider(col, "DetailRule", UiSkin.BrassDim);
            dRule.rectTransform.anchorMin = new Vector2(0f, 1f);
            dRule.rectTransform.anchorMax = new Vector2(1f, 1f);
            dRule.rectTransform.pivot = new Vector2(0.5f, 1f);
            dRule.rectTransform.anchoredPosition = new Vector2(0f, -230f);
            dRule.rectTransform.sizeDelta = new Vector2(-36f, 1f);

            Text descLbl = _skin.Label(col, desc, 13, UiSkin.Muted, TextAnchor.UpperCenter, false, true);
            UiSkin.AnchorRect(descLbl.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -238f), new Vector2(266f, 44f));

            Text rowsLbl = _skin.Label(col, detailRows, 13, UiSkin.Parchment, TextAnchor.UpperLeft, false, true);
            rowsLbl.lineSpacing = 1.48f;
            UiSkin.SetOffsets(rowsLbl.rectTransform, 22f, 84f, 18f, 286f);

            if (!string.IsNullOrEmpty(primaryLabel))
            {
                bool hasSecondary = !string.IsNullOrEmpty(secondaryLabel);
                Button pBtn = _skin.Btn(col, primaryLabel, primaryBg, primaryAction, 14, primaryEnabled ? UiSkin.BrassBright : UiSkin.Muted, primaryEnabled ? UiSkin.Brass : UiSkin.BrassDim);
                pBtn.interactable = primaryEnabled;
                if (hasSecondary)
                {
                    UiSkin.AnchorRect((RectTransform)pBtn.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(-62f, 18f), new Vector2(118f, 40f));
                    Button sBtn = _skin.Btn(col, secondaryLabel, UiSkin.Slate, secondaryAction, 13, secondaryEnabled ? UiSkin.Parchment : UiSkin.Muted, UiSkin.BrassDim);
                    sBtn.interactable = secondaryEnabled;
                    UiSkin.AnchorRect((RectTransform)sBtn.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(62f, 18f), new Vector2(118f, 40f));
                }
                else
                {
                    UiSkin.AnchorRect((RectTransform)pBtn.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 18f), new Vector2(236f, 40f));
                }
            }
        }

        private void BuildPackRightColumn(Transform parent)
        {
            RectTransform col = _skin.Box(parent, "PackRight", new Color(0.068f, 0.060f, 0.052f, 0.94f), UiSkin.BrassDim, 1.2f, true);
            var outer = (RectTransform)col.parent;
            outer.anchorMin = new Vector2(0.545f, 0f);
            outer.anchorMax = new Vector2(1f, 1f);
            outer.offsetMin = new Vector2(5f, 0f);
            outer.offsetMax = Vector2.zero;

            // Clean underline filter strip
            var fGo = new GameObject("PackFilters");
            fGo.transform.SetParent(col, false);
            var fRt = fGo.AddComponent<RectTransform>();
            fRt.anchorMin = new Vector2(0f, 1f);
            fRt.anchorMax = new Vector2(1f, 1f);
            fRt.pivot = new Vector2(0.5f, 1f);
            fRt.anchoredPosition = new Vector2(0f, -6f);
            fRt.sizeDelta = new Vector2(-16f, 32f);
            var fhlg = fGo.AddComponent<HorizontalLayoutGroup>();
            fhlg.spacing = 4f;
            fhlg.childControlWidth = true; fhlg.childControlHeight = true;
            fhlg.childForceExpandWidth = true; fhlg.childForceExpandHeight = true;

            for (int i = 0; i < PackFilterLabels.Length; i++)
            {
                int idx = i;
                _skin.TabBtn(fRt, PackFilterLabels[i], () => { _packFilter = idx; BuildPack(); }, out Image ul, out Text cap, 14);
                bool active = _packFilter == idx;
                ul.color = active ? UiSkin.BrassBright : Color.clear;
                cap.color = active ? UiSkin.BrassBright : UiSkin.Muted;
                cap.fontStyle = active ? FontStyle.Bold : FontStyle.Normal;
            }

            Image fRule = _skin.Divider(col, "FilterRule", UiSkin.BrassDim);
            fRule.rectTransform.anchorMin = new Vector2(0f, 1f);
            fRule.rectTransform.anchorMax = new Vector2(1f, 1f);
            fRule.rectTransform.pivot = new Vector2(0.5f, 1f);
            fRule.rectTransform.anchoredPosition = new Vector2(0f, -39f);
            fRule.rectTransform.sizeDelta = new Vector2(-18f, 1f);

            // Scrollable 4-column visual icon grid
            var sGo = new GameObject("GridScroll");
            sGo.transform.SetParent(col, false);
            var sRt = sGo.AddComponent<RectTransform>();
            UiSkin.SetOffsets(sRt, 8f, 8f, 8f, 44f);
            var scroll = sGo.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.scrollSensitivity = 36f;

            var vp = new GameObject("Viewport");
            vp.transform.SetParent(sGo.transform, false);
            var vpRt = vp.AddComponent<RectTransform>();
            UiSkin.Stretch(vpRt);
            vp.AddComponent<RectMask2D>();
            scroll.viewport = vpRt;

            var content = new GameObject("GridContent");
            content.transform.SetParent(vp.transform, false);
            var cRt = content.AddComponent<RectTransform>();
            cRt.anchorMin = new Vector2(0f, 1f);
            cRt.anchorMax = new Vector2(1f, 1f);
            cRt.pivot = new Vector2(0.5f, 1f);
            cRt.anchoredPosition = Vector2.zero;
            cRt.sizeDelta = Vector2.zero;
            var glg = content.AddComponent<GridLayoutGroup>();
            glg.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            glg.constraintCount = 4;
            glg.childAlignment = TextAnchor.UpperCenter;
            glg.cellSize = new Vector2(102f, 102f);
            glg.spacing = new Vector2(7f, 7f);
            glg.padding = new RectOffset(6, 6, 6, 8);
            var csf = content.AddComponent<ContentSizeFitter>();
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scroll.content = cRt;

            bool showGear = _packFilter == 0 || _packFilter == 1;
            bool showSpoils = _packFilter == 0 || _packFilter == 2;
            bool showGoods = _packFilter == 0 || _packFilter == 3;
            bool showArmory = _packFilter == 4;

            if (showGear)
            {
                for (int i = 0; i < CampaignConstants.GearCount; i++)
                {
                    GearId id = (GearId)i;
                    GearDef g = CampaignCatalog.Gear[i];
                    bool owned = _state.bag.GetGear(id) > 0;
                    bool worn = _state.worn.Get(g.Slot) == id;
                    string badge = worn ? "<color=#F2D88A>穿</color>" : (owned ? "有" : $"{g.Price}");
                    _skin.ItemTile(
                        cRt, "TileGear_" + i, LoadIcon($"gear_{i}"), g.Name.Substring(0, 1),
                        GearTierColor(id), _packSel.Matches(PackEntryKind.Gear, i), !owned, badge, g.Name,
                        () => { _packSel = PackSelection.Gear(id); BuildPack(); });
                }
            }

            if (showSpoils)
            {
                for (int i = 0; i < CampaignConstants.SpoilCount; i++)
                {
                    SpoilId id = (SpoilId)i;
                    SpoilDef s = CampaignCatalog.Spoils[i];
                    int cnt = _state.bag.GetSpoil(id);
                    Color colS = id == SpoilId.Gem ? new Color(0.86f, 0.72f, 0.34f) : UiSkin.BrassDim;
                    _skin.ItemTile(
                        cRt, "TileSpoil_" + i, LoadIcon($"spoil_{i}"), s.Name.Substring(0, 1),
                        colS, _packSel.Matches(PackEntryKind.Spoil, i), cnt <= 0, $"×{cnt}", s.Name,
                        () => { _packSel = PackSelection.Spoil(id); BuildPack(); });
                }
            }

            if (showGoods)
            {
                for (int i = 0; i < CampaignConstants.GoodCount; i++)
                {
                    GoodKind gk = (GoodKind)i;
                    WareDef w = CampaignCatalog.Wares[i];
                    int cnt = _state.cargo[gk];
                    _skin.ItemTile(
                        cRt, "TileGood_" + i, LoadIcon($"good_{i}"), w.Name.Substring(0, 1),
                        new Color(0.48f, 0.66f, 0.56f), _packSel.Matches(PackEntryKind.Good, i), cnt <= 0, $"×{cnt}", w.Name,
                        () => { _packSel = PackSelection.Good(gk); BuildPack(); });
                }
            }

            if (_packFilter == 0)
            {
                _skin.ItemTile(
                    cRt, "TileMount", LoadIcon("mount_horse"), "马",
                    UiSkin.Brass, _packSel.Matches(PackEntryKind.Mount, 0), false, "骑", Stable.Catalog[Stable.Breed(_state)].name,
                    () => { _packSel = PackSelection.Mount(); BuildPack(); });
            }

            if (showArmory)
            {
                for (int i = 0; i < EquipmentCatalog.Weapons.Length; i++)
                {
                    int idx = i;
                    var w = EquipmentCatalog.Weapons[i];
                    ColorUtility.TryParseHtmlString(EquipmentCatalog.TierHex(w.Tier), out Color tc);
                    string shortT = w.Tier == ItemTier.Special ? "特" : $"T{(int)w.Tier}";
                    _skin.ItemTile(
                        cRt, "TileWep_" + i, LoadIcon($"wep_{w.VisualWeaponIndex}"), w.Name.Substring(0, 1),
                        tc, _packSel.Matches(PackEntryKind.Weapon, i), false, shortT, w.Name,
                        () => { _packSel = PackSelection.Weapon(idx); BuildPack(); });
                }
                for (int i = 1; i < EquipmentCatalog.Shields.Length; i++)
                {
                    int idx = i;
                    var sh = EquipmentCatalog.Shields[i];
                    ColorUtility.TryParseHtmlString(EquipmentCatalog.TierHex(sh.Tier), out Color tc);
                    string shortT = sh.Tier == ItemTier.Special ? "特" : $"T{(int)sh.Tier}";
                    _skin.ItemTile(
                        cRt, "TileShd_" + i, LoadIcon($"shd_{sh.VisualShieldIndex}"), sh.Name.Substring(0, 1),
                        tc, _packSel.Matches(PackEntryKind.Shield, i), false, shortT, sh.Name,
                        () => { _packSel = PackSelection.Shield(idx); BuildPack(); });
                }
                _skin.ItemTile(
                    cRt, "TileMountCodex", LoadIcon("mount_horse"), "马",
                    UiSkin.Brass, _packSel.Matches(PackEntryKind.Mount, 0), false, "骑", Stable.Catalog[Stable.Breed(_state)].name,
                    () => { _packSel = PackSelection.Mount(); BuildPack(); });
            }
        }

        private (int hp, int move, int horse, int stam, float posture, int cargo) ComputePackStats(Outfit eq)
        {
            ArmorTier at = CampaignCatalog.ArmorForGear(eq.armor);
            ArmorDef ad = CampaignCatalog.Armors[(int)at];
            int hp = (eq.armor == GearId.Coat ? 24 : 0) + (eq.token == GearId.Jade ? 16 : 0);
            int move = (eq.boots == GearId.Boots ? 15 : 0) - (eq.armor == GearId.Scale ? 12 : 0);
            int horse = Mathf.RoundToInt((Stable.Speed(_state) * (eq.saddle == GearId.Saddle ? 1.15f : 1f) - 1f) * 100f);
            int stam = eq.boots == GearId.Wraps ? 6 : 0;
            int cargo = 20 + (eq.saddle == GearId.Pannier ? 12 : 0) + (Stable.Breed(_state) == 0 ? 10 : 0);
            return (hp, move, horse, stam, ad.PostureCapacity, cargo);
        }

        private static string FormatDelta(int delta, string unit, bool invert)
        {
            if (delta == 0) return $"<color=#8F8678>0{unit}</color>";
            bool good = invert ? delta < 0 : delta > 0;
            string hex = good ? "#7EC98E" : "#E87260";
            return $"<color={hex}><b>{delta:+0;-0}{unit}</b></color>";
        }

        private static Color GearTierColor(GearId id) => id switch
        {
            GearId.Coat or GearId.Jade or GearId.Saddle => new Color(0.85f, 0.68f, 0.34f), // Fine gold
            GearId.Scale or GearId.Wraps or GearId.Seal or GearId.Pannier or GearId.Boots => new Color(0.45f, 0.64f, 0.78f), // Tempered iron-blue
            _ => UiSkin.BrassDim
        };
    }
}
