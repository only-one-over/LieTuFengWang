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
        Pack = 5,
        Horses = 6,
        Smith = 7
    }

    /// <summary>
    /// Full touch-friendly Three Kingdoms city services modal (trade, shipments, barracks,
    /// inn, prefectural hall, stable, smithy, and Bannerlord-style equipment/cargo pack).
    /// Shared across WorldMap left city sidebar quick-entry and the unified CityBuilder scene.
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
        private int _marketSubView = 0; // 0=集市交易 1=商会五城账本 2=城内商铺工坊
        private int _smithSubView = 0;  // 0=本城军械库 1=马具锻造

        // Bannerlord-style 3-column visual inventory state
        private int _packFilter = 0; // 0=全部 1=装备 2=战利品 3=特产 4=兵库
        private PackSelection _packSel = PackSelection.Gear(GearId.Tunic);
        private readonly Dictionary<string, Sprite> _iconCache = new();
        private Texture2D _heroPortrait;

        private enum PackEntryKind { Gear, Spoil, Good, Weapon, Shield, Armor, Mount }
        private struct PackSelection
        {
            public PackEntryKind Kind;
            public int Index;
            public static PackSelection Gear(GearId g) => new() { Kind = PackEntryKind.Gear, Index = (int)g };
            public static PackSelection Spoil(SpoilId s) => new() { Kind = PackEntryKind.Spoil, Index = (int)s };
            public static PackSelection Good(GoodKind g) => new() { Kind = PackEntryKind.Good, Index = (int)g };
            public static PackSelection Weapon(int i) => new() { Kind = PackEntryKind.Weapon, Index = i };
            public static PackSelection Shield(int i) => new() { Kind = PackEntryKind.Shield, Index = i };
            public static PackSelection Armor(int i) => new() { Kind = PackEntryKind.Armor, Index = i };
            public static PackSelection Mount() => new() { Kind = PackEntryKind.Mount, Index = 0 };
            public bool Matches(PackEntryKind k, int idx) => Kind == k && Index == idx;
        }

        private static readonly string[] TabLabels = { "西市", "会馆", "军营", "客舍", "府衙", "行囊", "马厩", "铁匠铺" };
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
        public Action<LordData> OnOpenLordDialogue { get; set; }

        public void SetMarketSubView(int subView)
        {
            _marketSubView = Mathf.Clamp(subView, 0, 2);
            Refresh();
        }

        public void SetSmithSubView(int subView)
        {
            _smithSubView = Mathf.Clamp(subView, 0, 1);
            Refresh();
        }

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

            Button closeBtn = _skin.Btn(panel, "关闭", UiSkin.LacquerCard, Close, 14, UiSkin.BrassBright, UiSkin.BrassDim);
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

            // Standard scroll body (Market, Shipments, Barracks, Inn, Hall, Horses, Smith)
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
            _marketSubView = 0;
            _smithSubView = 0;
            _packSel = PackSelection.Gear(_state.worn.armor);
            if (_heroPortrait != null) { UnityEngine.Object.Destroy(_heroPortrait); _heroPortrait = null; }
            _heroPortrait = RiverMarch.Battle.HeroPortraitService.LoadOrCapture();
            _feedbackText.text = city != null ? $"{city.name}城务" : "行囊整备";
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
                case TownTab.Horses: BuildMountShop(true); break;
                case TownTab.Smith: BuildSmithy(); break;
            }
        }

        private void BuildSmithy()
        {
            ItemTier maxTier = ArmorySystem.MaxShopTierForCity(_city);
            int daysLeft = ArmorySystem.DaysUntilRefresh(_state, _city);

            RectTransform top = UiSkin.AddFixedRow(_bodyContent, "SmithTop", 38f, 8f);
            string wName = !string.IsNullOrEmpty(_state.worn.weaponId) ? EquipmentCatalog.FindWeapon(_state.worn.weaponId).Name : "制式兵器";
            string sName = !string.IsNullOrEmpty(_state.worn.shieldId) && _state.worn.shieldId != "none" ? EquipmentCatalog.FindShield(_state.worn.shieldId).Name : "无盾";
            string aName = !string.IsNullOrEmpty(_state.worn.armorId) ? EquipmentCatalog.FindArmor(_state.worn.armorId).Name : "基础护甲";
            Text curLbl = _skin.Label(top, $"当前兵甲：<color=#E8CA88>{wName}</color> · {sName} · {aName}", 14, UiSkin.Parchment);
            UiSkin.SetFlex(curLbl, 1f);

            Button armBtn = _skin.Btn(top, "本城军械库", _smithSubView == 0 ? UiSkin.GoldBtn : UiSkin.LacquerCard,
                () => { _smithSubView = 0; Refresh(); }, 13, _smithSubView == 0 ? UiSkin.BrassBright : UiSkin.Parchment);
            UiSkin.SetFlex(armBtn, 0f, 112f);

            Button tackBtn = _skin.Btn(top, "马具锻造", _smithSubView == 1 ? UiSkin.GoldBtn : UiSkin.LacquerCard,
                () => { _smithSubView = 1; Refresh(); }, 13, _smithSubView == 1 ? UiSkin.BrassBright : UiSkin.Parchment);
            UiSkin.SetFlex(tackBtn, 0f, 96f);

            if (_smithSubView == 1)
            {
                BuildMountShop(false);
                return;
            }

            AddSectionTitle($"{_city.name}军械库 · {CampaignCatalog.FactionBanner(_city.faction)}制式（最高 {EquipmentCatalog.TierLabel(maxTier)} · {daysLeft}日补货）");

            var stock = ArmorySystem.EnsureCityArmoryStock(_state, _city);
            if (stock.Count == 0)
            {
                AddNote("货架暂空，待日后补货。", 30f);
                return;
            }

            for (int i = 0; i < stock.Count; i++)
            {
                string eid = stock[i];
                ArmoryItemInfo info = ArmorySystem.ResolveItem(eid);
                if (!info.Valid) continue;
                int buyPrice = ArmorySystem.QuoteBuyPrice(_state, _city, eid);
                int ownedCnt = _state.bag.CountEquipment(eid);
                ColorUtility.TryParseHtmlString(EquipmentCatalog.TierHex(info.Tier), out Color tierCol);

                RectTransform card = _skin.Box(_bodyContent, "ArmItem_" + i, UiSkin.LacquerCard, tierCol, 1.2f, false);
                ((RectTransform)card.parent).sizeDelta = new Vector2(0f, 62f);
                var le = card.parent.gameObject.AddComponent<LayoutElement>();
                le.minHeight = 62f; le.preferredHeight = 62f;
                var hlg = card.gameObject.AddComponent<HorizontalLayoutGroup>();
                hlg.padding = new RectOffset(10, 12, 5, 5);
                hlg.spacing = 10f;
                hlg.childControlWidth = true; hlg.childControlHeight = true;
                hlg.childForceExpandWidth = false; hlg.childForceExpandHeight = true;

                Sprite icSp = LoadIcon(info.IconKey);
                if (icSp != null)
                {
                    RectTransform slot = _skin.Box(card, "IcBox", new Color(0.05f, 0.048f, 0.042f, 0.94f), tierCol, 1f, false);
                    UiSkin.SetFlex(slot.parent, 0f, 50f, 50f);
                    var ic = _skin.Img(slot, "Icon", icSp, Color.white, false);
                    ic.preserveAspect = true;
                    UiSkin.Stretch(ic.rectTransform, 3f, 3f);
                }

                string ownTag = ownedCnt > 0 ? $" <color=#7BE0B8>[已有×{ownedCnt}]</color>" : "";
                Text lbl = _skin.Label(card,
                    $"<b><color={EquipmentCatalog.TierHex(info.Tier)}>{info.Name}</color></b> <size=12>[{EquipmentCatalog.TierLabel(info.Tier)}]</size>{ownTag}\n" +
                    $"<size=12><color=#C9B996>{info.StatSummary}</color></size>",
                    14, UiSkin.Parchment);
                UiSkin.SetFlex(lbl, 1f);

                bool canAfford = _state.player.gold >= buyPrice;
                string capturedId = eid;
                Button buyBtn = _skin.Btn(card, $"购入 ({buyPrice}资)", canAfford ? UiSkin.Slate : UiSkin.LacquerCard,
                    () => Notify(ArmorySystem.BuyFromCity(_state, _city, capturedId, autoEquip: false), UiSoundKind.Coin),
                    13, canAfford ? UiSkin.Parchment : UiSkin.Muted, UiSkin.BrassDim);
                buyBtn.interactable = canAfford;
                UiSkin.SetFlex(buyBtn, 0f, 114f);

                Button eqBtn = _skin.Btn(card, "购入并装备", canAfford ? UiSkin.GoldBtn : UiSkin.Slate,
                    () => Notify(ArmorySystem.BuyFromCity(_state, _city, capturedId, autoEquip: true), UiSoundKind.Equip),
                    13, canAfford ? UiSkin.BrassBright : UiSkin.Muted, canAfford ? UiSkin.Brass : UiSkin.BrassDim);
                eqBtn.interactable = canAfford;
                UiSkin.SetFlex(eqBtn, 0f, 106f);
            }
        }

        private void BuildMountShop(bool horses)
        {
            PartyState party = _state.player;
            Sprite horseIcon = horses ? LoadIcon("mount_horse") : LoadIcon("gear_7");
            AddSectionTitle($"当前 · {Stable.Catalog[party.mountId].name}　{Stable.Catalog[8 + party.barding].name}　{Stable.Catalog[11 + party.stirrups].name}　{Stable.Catalog[14 + party.bridle].name}");

            // Herd Pack Horses section (adds cargo capacity + infantry march speed bonus!)
            if (horses)
            {
                int herd = party.packHorses;
                int cargoB = ProvisionSystem.HerdCargoBonus(_state);
                float spdPct = (ProvisionSystem.HerdSpeedMult(_state) - 1f) * 100f;
                RectTransform hCard = _skin.Box(_bodyContent, "HerdPackHorses", new Color(0.14f, 0.13f, 0.09f, 0.94f), UiSkin.Brass, 1.3f, false);
                ((RectTransform)hCard.parent).sizeDelta = new Vector2(0f, 62f);
                var hle = hCard.parent.gameObject.AddComponent<LayoutElement>();
                hle.minHeight = 62f; hle.preferredHeight = 62f;
                var hhlg = hCard.gameObject.AddComponent<HorizontalLayoutGroup>();
                hhlg.padding = new RectOffset(10, 12, 6, 6);
                hhlg.spacing = 10f;
                hhlg.childControlWidth = true; hhlg.childControlHeight = true;
                hhlg.childForceExpandWidth = false; hhlg.childForceExpandHeight = true;

                if (horseIcon != null)
                {
                    var ic = _skin.Img(hCard, "HerdIc", horseIcon, new Color(0.95f, 0.86f, 0.64f), false);
                    ic.preserveAspect = true;
                    UiSkin.SetFlex(ic, 0f, 44f, 44f);
                }
                Text hLbl = _skin.Label(hCard,
                    $"<b><color=#E8CA88>随军驮马（马群）</color></b>　当前 <b>{herd}/{ProvisionSystem.MaxPackHorses}</b> 匹\n" +
                    $"<size=12><color=#7BE0B8>总载重 +{cargoB} · 步卒行军提速 +{spdPct:F0}%（每匹载重 +{ProvisionSystem.PackHorseCargoBonus}）</color></size>",
                    14, UiSkin.Parchment);
                UiSkin.SetFlex(hLbl, 1f);

                Button buyH = _skin.Btn(hCard, $"购置 ({ProvisionSystem.PackHorsePrice}资)",
                    (herd < ProvisionSystem.MaxPackHorses && party.gold >= ProvisionSystem.PackHorsePrice) ? UiSkin.GoldBtn : UiSkin.Slate,
                    () => Notify(ProvisionSystem.BuyPackHorse(_state), UiSoundKind.Coin), 13, UiSkin.BrassBright);
                buyH.interactable = herd < ProvisionSystem.MaxPackHorses && party.gold >= ProvisionSystem.PackHorsePrice;
                UiSkin.SetFlex(buyH, 0f, 114f);

                Button sellH = _skin.Btn(hCard, $"出售 (+{ProvisionSystem.PackHorsePrice / 2})", UiSkin.Slate,
                    () => Notify(ProvisionSystem.SellPackHorse(_state), UiSoundKind.Coin), 13);
                sellH.interactable = herd > 0;
                UiSkin.SetFlex(sellH, 0f, 94f);
            }

            AddSectionTitle(horses ? "战马坐骑 · 速度 / 耐力 / 冲撞"
                : "马具锻造 · 速度 / 耐力 / 冲撞");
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
            bool ledgerOpen = EconomySystem.IsLedgerUnlockedToday(_state, _city);
            CityWorkshopData myWs = EconomySystem.FindWorkshopInCity(_state, _city.id);

            RectTransform top = UiSkin.AddFixedRow(_bodyContent, "MarketTop", 38f, 8f);
            Text info = _skin.Label(top,
                $"载重 <b>{load}/{hold}</b> · 繁荣 <b><color=#E8CA88>{_city.prosperity:F0}</color></b> · 行速 {spd:F0} · 累计盈亏 <color=#7BE0B8>{_state.profit:+0;-0;0}</color>",
                14, UiSkin.Parchment);
            UiSkin.SetFlex(info, 1f);

            Button subMarketBtn = _skin.Btn(top, "西市货摊", _marketSubView == 0 ? UiSkin.GoldBtn : UiSkin.LacquerCard,
                () => { _marketSubView = 0; Refresh(); }, 13, _marketSubView == 0 ? UiSkin.BrassBright : UiSkin.Parchment);
            UiSkin.SetFlex(subMarketBtn, 0f, 86f);

            string ledgerLbl = ledgerOpen ? "五城账本" : $"账本({EconomySystem.GuildLedgerFee}资)";
            Button subLedgerBtn = _skin.Btn(top, ledgerLbl, _marketSubView == 1 ? UiSkin.GoldBtn : UiSkin.Cobalt, () =>
            {
                if (!EconomySystem.IsLedgerUnlockedToday(_state, _city))
                {
                    string res = EconomySystem.UnlockGuildLedger(_state, _city);
                    if (!EconomySystem.IsLedgerUnlockedToday(_state, _city)) { Notify(res); return; }
                    _marketSubView = 1;
                    Notify(res, UiSoundKind.Coin);
                }
                else
                {
                    _marketSubView = 1;
                    Refresh();
                }
            }, 13, _marketSubView == 1 ? UiSkin.BrassBright : UiSkin.Parchment);
            UiSkin.SetFlex(subLedgerBtn, 0f, 108f);

            string wsLbl = myWs != null ? "商铺工坊★" : "商铺工坊";
            Button subWsBtn = _skin.Btn(top, wsLbl, _marketSubView == 2 ? UiSkin.GoldBtn : UiSkin.Jade,
                () => { _marketSubView = 2; Refresh(); }, 13, _marketSubView == 2 ? UiSkin.BrassBright : UiSkin.Parchment);
            UiSkin.SetFlex(subWsBtn, 0f, 96f);

            if (_marketSubView == 0)
            {
                Button bulkBtn = _skin.Btn(top, _bulkBuy ? "×5" : "×1", _bulkBuy ? UiSkin.GoldBtn : UiSkin.Slate,
                    () => { _bulkBuy = !_bulkBuy; Refresh(); }, 13);
                UiSkin.SetFlex(bulkBtn, 0f, 48f);
            }

            if (_marketSubView == 1)
            {
                BuildGuildLedgerView();
                return;
            }
            if (_marketSubView == 2)
            {
                BuildWorkshopsView();
                return;
            }

            if (ledgerOpen)
            {
                ArbitrageHint hint = EconomySystem.FindBestArbitrageFrom(_state, _city);
                if (hint.Valid)
                {
                    AddNote($"<color=#E8CA88>商会快讯</color>：{CampaignCatalog.Wares[(int)hint.Good].Name}（买 {hint.BuyPrice}）→ <b>{hint.SellCityName}</b>（卖约 {hint.SellPrice}），单件净赚 <color=#52E088><b>+{hint.NetProfit} 资</b></color>", 26f);
                }
            }

            GoodKind spec = CampaignRules.Specialty(_city);
            for (int i = 0; i < CampaignConstants.GoodCount; i++)
            {
                GoodKind g = (GoodKind)i;
                WareDef w = CampaignCatalog.Wares[i];
                MarketQuote m = CampaignRules.GetMarket(_city, g, -1, _state);
                int owned = _state.cargo[g];
                int avg = owned > 0 ? Mathf.RoundToInt((float)_state.basis[g] / owned) : 0;
                TradeQuote bq = CampaignRules.QuoteTrade(_state, _city, g, true, qty);
                TradeQuote sq = CampaignRules.QuoteTrade(_state, _city, g, false, qty);
                bool isLocal = EconomySystem.IsLocalSource(_city, g);

                RectTransform card = _skin.Box(_bodyContent, "Ware_" + w.Name, UiSkin.LacquerCard, (g == spec || isLocal) ? UiSkin.Brass : UiSkin.BrassDim, 1.2f, false);
                ((RectTransform)card.parent).sizeDelta = new Vector2(0f, 62f);
                var le = card.parent.gameObject.AddComponent<LayoutElement>();
                le.minHeight = 62f; le.preferredHeight = 62f;
                var hlg = card.gameObject.AddComponent<HorizontalLayoutGroup>();
                hlg.padding = new RectOffset(10, 14, 5, 5);
                hlg.spacing = 10f;
                hlg.childControlWidth = true; hlg.childControlHeight = true;
                hlg.childForceExpandWidth = false; hlg.childForceExpandHeight = true;

                Sprite goodIcon = LoadIcon(w.IconKey);
                if (goodIcon != null)
                {
                    RectTransform slotBox = _skin.Box(card, "IconBox", new Color(0.06f, 0.055f, 0.048f, 0.92f), (g == spec || isLocal) ? UiSkin.Brass : UiSkin.BrassDim, 1f, false);
                    UiSkin.SetFlex(slotBox.parent, 0f, 50f, 50f);
                    var ic = _skin.Img(slotBox, "Icon", goodIcon, Color.white, false);
                    ic.preserveAspect = true;
                    UiSkin.Stretch(ic.rectTransform, 3f, 3f);
                }

                string tag = isLocal ? " <color=#D6AE66>[产地]</color>" : "";
                string deltaRich = EconomySystem.FormatPriceDeltaRich(m.DeltaPct);
                string farStr = owned > 0 && m.FarPremiumPct >= 2f ? $" · <color=#7BE0B8>远途+{m.FarPremiumPct:F0}%</color>" : "";
                Text left = _skin.Label(card,
                    $"<b>{w.Name}</b>{tag}　{deltaRich}　<size=12><color=#A59B8A>重 {w.Weight}</color></size>\n" +
                    $"<size=13><color=#C9B996>库存 {m.Stock}/{m.StockBase} · 买 {m.BuyPrice} / 卖 {m.SellPrice}{farStr}</color></size>",
                    15, UiSkin.Parchment);
                UiSkin.SetFlex(left, 1f);

                Text own = _skin.Label(card, $"持有 {owned}\n<size=12><color=#D6AE66>均价 {(owned > 0 ? avg.ToString() : "—")}</color></size>", 14, UiSkin.Parchment, TextAnchor.MiddleCenter);
                UiSkin.SetFlex(own, 0f, 98f);

                Button buyBtn = _skin.Btn(card, bq.Quantity > 0 ? $"买 ×{bq.Quantity} (-{bq.TotalGold})" : "不可买",
                    bq.Quantity > 0 ? UiSkin.GoldBtn : UiSkin.Slate,
                    () => Notify(CampaignRules.ExecuteTrade(_state, _city, g, true, qty), UiSoundKind.Coin),
                    13, bq.Quantity > 0 ? UiSkin.BrassBright : UiSkin.Muted, bq.Quantity > 0 ? UiSkin.Brass : UiSkin.BrassDim);
                buyBtn.interactable = bq.Quantity > 0;
                UiSkin.SetFlex(buyBtn, 0f, 138f);

                Button sellBtn = _skin.Btn(card, sq.Quantity > 0 ? $"卖 ×{sq.Quantity} (+{sq.TotalGold})" : "不可卖",
                    UiSkin.Slate,
                    () => Notify(CampaignRules.ExecuteTrade(_state, _city, g, false, qty), UiSoundKind.Coin),
                    13, sq.Quantity > 0 ? UiSkin.Parchment : UiSkin.Muted, UiSkin.BrassDim);
                sellBtn.interactable = sq.Quantity > 0;
                UiSkin.SetFlex(sellBtn, 0f, 138f);
            }
        }

        private void BuildGuildLedgerView()
        {
            var towns = EconomySystem.GetNearestCitiesForLedger(_state, _city, 5);
            AddSectionTitle($"五城行情账本 · {_city.name}（第 {_state.day} 日）");
            ArbitrageHint best = EconomySystem.FindBestArbitrageFrom(_state, _city);
            if (best.Valid)
            {
                AddNote($"高差商路：{CampaignCatalog.Wares[(int)best.Good].Name}（{best.BuyPrice}资）→ <b>{best.SellCityName}</b>（约 {best.SellPrice}资），单件净赚 <color=#52E088><b>+{best.NetProfit} 资</b></color>", 26f);
            }

            // Table header row
            RectTransform headRow = UiSkin.AddFixedRow(_bodyContent, "LedgerHead", 32f, 4f);
            Text hGood = _skin.Label(headRow, "<b>商品</b>", 13, UiSkin.BrassBright, TextAnchor.MiddleLeft);
            UiSkin.SetFlex(hGood, 0f, 118f);
            for (int c = 0; c < towns.Count; c++)
            {
                CityData t = towns[c];
                string star = t == _city ? " *" : "";
                Text hCity = _skin.Label(headRow, $"<b>{t.name}{star}</b>", 13, CampaignCatalog.FactionLabelColor(t.faction), TextAnchor.MiddleCenter);
                UiSkin.SetFlex(hCity, 1f);
            }

            // One row per trade good
            for (int gIdx = 0; gIdx < CampaignConstants.GoodCount; gIdx++)
            {
                GoodKind g = (GoodKind)gIdx;
                WareDef w = CampaignCatalog.Wares[gIdx];
                RectTransform row = UiSkin.AddFixedRow(_bodyContent, "LedgerRow_" + gIdx, 42f, 4f);
                Text gLbl = _skin.Label(row, $"<b>{w.Name}</b>\n<size=11><color=#9F9584>基准 {w.BasePrice}</color></size>", 13, UiSkin.Parchment, TextAnchor.MiddleLeft);
                UiSkin.SetFlex(gLbl, 0f, 118f);
                for (int c = 0; c < towns.Count; c++)
                {
                    MarketQuote mq = CampaignRules.GetMarket(towns[c], g, -1, _state);
                    Text cell = _skin.Label(row, $"{mq.BuyPrice}资\n<size=11>{EconomySystem.FormatPriceDeltaRich(mq.DeltaPct)}</size>", 13, UiSkin.Parchment, TextAnchor.MiddleCenter);
                    UiSkin.SetFlex(cell, 1f);
                }
            }
            AddNote("* 当前所在城池", 22f);
        }

        private void BuildWorkshopsView()
        {
            int ownedCnt = _state.workshops != null ? _state.workshops.Count : 0;
            int maxCnt = EconomySystem.MaxWorkshops(_state);
            AddSectionTitle($"商铺工坊（{ownedCnt}/{maxCnt}）");

            CityWorkshopData hereWs = EconomySystem.FindWorkshopInCity(_state, _city.id);
            if (hereWs != null)
            {
                WorkshopDef wd = EconomySystem.Workshops[(int)hereWs.kind];
                int est = EconomySystem.EstimateWorkshopDailyProfit(_state, _city, hereWs.kind);
                RectTransform card = _skin.Box(_bodyContent, "OwnedWs", new Color(0.14f, 0.16f, 0.11f, 0.94f), UiSkin.BrassBright, 1.4f, false);
                ((RectTransform)card.parent).sizeDelta = new Vector2(0f, 76f);
                var le = card.parent.gameObject.AddComponent<LayoutElement>();
                le.minHeight = 76f; le.preferredHeight = 76f;
                var hlg = card.gameObject.AddComponent<HorizontalLayoutGroup>();
                hlg.padding = new RectOffset(14, 14, 8, 8);
                hlg.spacing = 12f;
                hlg.childControlWidth = true; hlg.childControlHeight = true;
                hlg.childForceExpandWidth = false; hlg.childForceExpandHeight = true;

                Text txt = _skin.Label(card,
                    $"<b><color=#E8CA88>{_city.name} · {wd.Name}</color></b>　<color=#7BE0B8>预估日入 +{est} 资</color>　累计盈利 {hereWs.totalProfit} 资\n" +
                    $"<size=12><color=#C9B996>{wd.Desc}</color></size>",
                    14, UiSkin.Parchment);
                UiSkin.SetFlex(txt, 1f);

                Button sellBtn = _skin.Btn(card, $"转让 (+{EconomySystem.WorkshopCost / 2}资)", UiSkin.Crimson,
                    () => Notify(EconomySystem.SellWorkshop(_state, _city.id), UiSoundKind.Coin), 13, UiSkin.BrassBright);
                UiSkin.SetFlex(sellBtn, 0f, 136f);
            }
            else if (_city.kind != SettlementKind.City)
            {
                AddNote("仅主城可置办工坊。", 28f);
            }
            else
            {
                for (int i = 0; i < EconomySystem.Workshops.Length; i++)
                {
                    WorkshopDef wd = EconomySystem.Workshops[i];
                    int est = EconomySystem.EstimateWorkshopDailyProfit(_state, _city, wd.Kind);
                    string inName = wd.UsesTwoInputs
                        ? $"{CampaignCatalog.Wares[(int)wd.PrimaryInput].Name}/{CampaignCatalog.Wares[(int)wd.SecondaryInput].Name}"
                        : CampaignCatalog.Wares[(int)wd.PrimaryInput].Name;

                    RectTransform card = _skin.Box(_bodyContent, "WsOpt_" + i, UiSkin.LacquerCard, est >= 65 ? UiSkin.Brass : UiSkin.BrassDim, 1.2f, false);
                    ((RectTransform)card.parent).sizeDelta = new Vector2(0f, 68f);
                    var le = card.parent.gameObject.AddComponent<LayoutElement>();
                    le.minHeight = 68f; le.preferredHeight = 68f;
                    var hlg = card.gameObject.AddComponent<HorizontalLayoutGroup>();
                    hlg.padding = new RectOffset(14, 14, 6, 6);
                    hlg.spacing = 12f;
                    hlg.childControlWidth = true; hlg.childControlHeight = true;
                    hlg.childForceExpandWidth = false; hlg.childForceExpandHeight = true;

                    string recTag = est >= 65 ? " <color=#52E088>[本地强推]</color>" : "";
                    Text txt = _skin.Label(card,
                        $"<b>{wd.Name}</b>{recTag}　<color=#E8CA88>预估日入 +{est} 资</color>　<size=12><color=#A59B8A>原料：{inName}</color></size>\n" +
                        $"<size=12><color=#B8C6C8>{wd.Desc}</color></size>",
                        14, UiSkin.Parchment);
                    UiSkin.SetFlex(txt, 1f);

                    WorkshopKind captured = wd.Kind;
                    bool canBuy = ownedCnt < maxCnt && _state.player.gold >= EconomySystem.WorkshopCost;
                    Button buyBtn = _skin.Btn(card, $"置办 ({EconomySystem.WorkshopCost}资)", canBuy ? UiSkin.GoldBtn : UiSkin.Slate,
                        () => Notify(EconomySystem.BuyWorkshop(_state, _city, captured), UiSoundKind.Coin),
                        13, canBuy ? UiSkin.BrassBright : UiSkin.Muted);
                    buyBtn.interactable = canBuy;
                    UiSkin.SetFlex(buyBtn, 0f, 126f);
                }
            }

            if (_state.workshops != null && _state.workshops.Count > 0)
            {
                AddSectionTitle("全境名下商铺一览");
                for (int i = 0; i < _state.workshops.Count; i++)
                {
                    CityWorkshopData ws = _state.workshops[i];
                    CityData ct = _state.cities.Find(t => t.id == ws.cityId);
                    WorkshopDef wd = EconomySystem.Workshops[(int)ws.kind];
                    AddNote($"· <b>{(ct != null ? ct.name : ws.cityId)}</b> · {wd.Name}　昨日收益 +{ws.lastDailyProfit} 资　累计 +{ws.totalProfit} 资", 24f);
                }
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
            AddSectionTitle($"募兵与操练　（守军 {_city.garrison} · 留守底线 {CampaignRules.GarrisonReserve(_city)} · 日耗粮 {df} / 日饷 {dg}）");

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
                int fee = CampaignRules.PromotionCost(p);
                int haveFrom = _state.player.troops[p.From];
                int haveTo = _state.player.troops[p.To];

                RectTransform row = UiSkin.AddFixedRow(_bodyContent, "Promo_" + i, 42f, 8f);
                Text lbl = _skin.Label(row, $"<b>{from.Name}</b>({haveFrom}) → <b><color=#E8BE73>{to.Name}</color></b>({haveTo})　<size=13><color=#B8C6C8>{p.Trait} · {fee} 资 · {p.Points} 历练 · 日饷 {to.Wage}</color></size>", 15, UiSkin.Parchment);
                UiSkin.SetFlex(lbl, 1f);
                bool can = haveFrom > 0 && _state.training >= p.Points && _state.player.gold >= fee;
                Button pb = _skin.Btn(row, "晋升", can ? UiSkin.Jade : UiSkin.Slate, () => Notify(CampaignRules.Promote(_state, p), UiSoundKind.Recruit), 14);
                pb.interactable = can;
                UiSkin.SetFlex(pb, 0f, 96f);
            }
        }

        private void BuildInn()
        {
            ProvisionSystem.EnsurePlayerProvisions(_state);
            var foodStores = ProvisionSystem.EnsureCityFoodStores(_city);
            var (sf, sg) = CampaignRules.DailyCost(_state, false);
            AddSectionTitle($"客舍 · {ProvisionSystem.VarietyLabel(_state)}");
            AddNote($"口粮 <b>{_state.player.food}</b>（驻留日耗 {sf}） · 日饷 {sg} · 士气 <b>{_state.player.morale}/100</b>", 24f);

            RectTransform row = UiSkin.AddFixedRow(_bodyContent, "InnRow", 44f, 10f);
            Button food1 = _skin.Btn(row, "急购干粮 +20（30资）", UiSkin.Jade, () => Notify(CampaignRules.Supply(_state, false), UiSoundKind.Coin), 14);
            UiSkin.SetFlex(food1, 1f);
            Button rest = _skin.Btn(row, "休整一日（15资 · 士气+14）", UiSkin.GoldBtn, () => Notify(CampaignRules.Supply(_state, true)), 14, UiSkin.BrassBright);
            UiSkin.SetFlex(rest, 1f);

            AddSectionTitle("随军给养");
            for (int i = 0; i < CampaignConstants.FoodKindCount; i++)
            {
                FoodKind fk = (FoodKind)i;
                FoodDef fd = ProvisionSystem.Foods[i];
                int unit = ProvisionSystem.QuoteFoodUnitPrice(_state, _city, fk);
                int store = foodStores[fk];
                int have = _state.player.provisions[fk];
                float regMult = ProvisionSystem.RegionalFoodMult(_city, fk);
                string tag = regMult <= 0.82f ? " <color=#52E088>[廉]</color>" : (regMult >= 1.15f ? " <color=#F26E5B>[贵]</color>" : "");

                RectTransform fCard = _skin.Box(_bodyContent, "Food_" + i, UiSkin.LacquerCard, have > 0 ? UiSkin.Brass : UiSkin.BrassDim, 1.1f, false);
                ((RectTransform)fCard.parent).sizeDelta = new Vector2(0f, 46f);
                var fle = fCard.parent.gameObject.AddComponent<LayoutElement>();
                fle.minHeight = 46f; fle.preferredHeight = 46f;
                var fhlg = fCard.gameObject.AddComponent<HorizontalLayoutGroup>();
                fhlg.padding = new RectOffset(10, 12, 4, 4);
                fhlg.spacing = 8f;
                fhlg.childControlWidth = true; fhlg.childControlHeight = true;
                fhlg.childForceExpandWidth = false; fhlg.childForceExpandHeight = true;

                Sprite fIc = LoadIcon(fd.IconKey);
                if (fIc != null)
                {
                    var ic = _skin.Img(fCard, "FIc", fIc, Color.white, false);
                    ic.preserveAspect = true;
                    UiSkin.SetFlex(ic, 0f, 34f, 34f);
                }

                Text flbl = _skin.Label(fCard,
                    $"<b>{fd.Name}</b>{tag}　<color=#E8CA88>{unit}资</color> · 饱腹×{fd.Nutrition} · 城存 {store} · 已有 <b>{have}</b>",
                    13, UiSkin.Parchment);
                UiSkin.SetFlex(flbl, 1f);

                FoodKind capturedFk = fk;
                Button b1 = _skin.Btn(fCard, $"买×1 (-{unit})", (store >= 1 && _state.player.gold >= unit) ? UiSkin.GoldBtn : UiSkin.Slate,
                    () => Notify(ProvisionSystem.BuyFood(_state, _city, capturedFk, 1), UiSoundKind.Coin), 12, UiSkin.BrassBright);
                b1.interactable = store >= 1 && _state.player.gold >= unit;
                UiSkin.SetFlex(b1, 0f, 94f);

                int q5 = Math.Min(5, store);
                Button b5 = _skin.Btn(fCard, q5 > 0 ? $"买×{q5}" : "售罄", (q5 > 0 && _state.player.gold >= unit) ? UiSkin.Jade : UiSkin.Slate,
                    () => Notify(ProvisionSystem.BuyFood(_state, _city, capturedFk, 5), UiSoundKind.Coin), 12);
                b5.interactable = q5 > 0 && _state.player.gold >= unit;
                UiSkin.SetFlex(b5, 0f, 66f);
            }

            // Tavern Companions & Tier-3 Tavern Family Retainers
            int hiredCount = _state.hiredCompanions != null ? _state.hiredCompanions.Count : 0;
            int maxComp = ClanSystem.MaxCompanions(_state);
            bool hasTier3Tavern = _city != null && _city.citySummary != null && _city.citySummary.cityTier >= 3
                && NobleSystem.HasIntactTavern(new RiverMarch.City.CityLayoutState(_city.citySummary, _city.cityChunks));
            AddSectionTitle(hasTier3Tavern
                ? $"酒肆招贤（家族 {hiredCount}/{maxComp}）"
                : $"酒肆名士（家族 {hiredCount}/{maxComp}）");
            var avail = NobleSystem.GetTavernRecruitsForCity(_state, _city, includeTier3Retainers: hasTier3Tavern);
            if (avail.Count == 0)
            {
                var hints = new List<string>();
                for (int i = 0; i < NobleSystem.Companions.Length; i++)
                {
                    var cd = NobleSystem.Companions[i];
                    if (_state.hiredCompanions != null && _state.hiredCompanions.Contains(cd.Id)) continue;
                    CityData hc = _state.cities.Find(t => t.id == cd.HomeCityId);
                    if (hc != null) hints.Add($"{cd.Name}（{hc.name}）");
                }
                AddNote(hints.Count > 0
                    ? "本城酒馆暂无待募名士。传闻下列城池酒馆有能人驻足：" + string.Join("、", hints)
                    : "天下七位酒馆名士均已尽入帐下！", 40f);
            }
            else
            {
                for (int i = 0; i < avail.Count; i++)
                {
                    var comp = avail[i];
                    RectTransform card = _skin.Box(_bodyContent, "CompHire_" + comp.Id, UiSkin.LacquerCard, UiSkin.Brass, 1.2f, false);
                    ((RectTransform)card.parent).sizeDelta = new Vector2(0f, 76f);
                    var cle = card.parent.gameObject.AddComponent<LayoutElement>();
                    cle.minHeight = 76f; cle.preferredHeight = 76f;
                    var chlg = card.gameObject.AddComponent<HorizontalLayoutGroup>();
                    chlg.padding = new RectOffset(12, 12, 6, 6);
                    chlg.spacing = 10f;
                    chlg.childControlWidth = true; chlg.childControlHeight = true;
                    chlg.childForceExpandWidth = false; chlg.childForceExpandHeight = true;

                    Text info = _skin.Label(card,
                        $"<b><color=#E8CA88>{comp.Name}</color></b>　Lv.{comp.Level}　<color=#7BE0B8>{comp.SkillSummary}</color>\n<size=12><color=#A59B8A>{comp.Lore}</color></size>",
                        14, UiSkin.Parchment, TextAnchor.MiddleLeft, false, true);
                    UiSkin.SetFlex(info, 1f);

                    bool canAfford = _state.player.gold >= comp.Cost;
                    string cid = comp.Id;
                    Button hireBtn = _skin.Btn(card, $"招募\n{comp.Cost} 资", canAfford ? UiSkin.GoldBtn : UiSkin.Slate,
                        () => Notify(NobleSystem.HireCompanion(_state, cid), UiSoundKind.Recruit),
                        14, canAfford ? UiSkin.BrassBright : UiSkin.Muted, canAfford ? UiSkin.Brass : UiSkin.BrassDim);
                    hireBtn.interactable = canAfford;
                    UiSkin.SetFlex(hireBtn, 0f, 110f);
                }
            }
        }

        private void BuildHall()
        {
            string facName = CampaignCatalog.FactionBanner(_city.faction);
            AddSectionTitle($"{_city.name}府衙 · 投军与悬赏");
            AddNote(_state.hasPledge
                ? $"效力：<b>{CampaignCatalog.FactionBanner(_state.pledge)}军</b>（带兵 +40 · 城俸 10 资/日）"
                : "身份：<b>独立义军</b>");

            if (!_state.hasPledge && _city.faction != FactionId.Bandit)
            {
                RectTransform pr = UiSkin.AddFixedRow(_bodyContent, "PledgeRow", 46f, 10f);
                Button pb = _skin.Btn(pr, $"投效{facName}军", UiSkin.GoldBtn, () => Notify(CampaignRules.PledgeTo(_state, _city.faction)), 16, UiSkin.BrassBright);
                UiSkin.SetFlex(pb, 0f, 220f);
            }

            AddSectionTitle($"平匪悬赏　（赏金 {CampaignConstants.BountyGold} 军资 · 累计平匪 {_state.victories} · 已端匪巢 {_state.clearedLairs}）");
            if (_state.enemies.Count == 0)
            {
                AddNote("当前四境流匪暂已肃清，可前往清剿匪巢或投军征战！");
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
            AddSectionTitle("府库钱粮与灯市");
            AddNote($"本城存粮 {_city.harvest}/{CampaignRules.GranaryCapacity(_city)}（+{CampaignRules.FoodDaily(_city)}/日）　税银 {_city.revenue}/300（+{CampaignRules.IncomeDaily(_city)}/日）　灯帖 {_state.invitations} 张", 28f);
            RectTransform civicRow = UiSkin.AddFixedRow(_bodyContent, "CivicAct", 40f, 8f);
            UiSkin.SetFlex(_skin.Btn(civicRow, "领税银", UiSkin.GoldBtn, () => Notify(CampaignRules.ClaimCityResource(_state, _city, true), UiSoundKind.Coin), 14), 0f, 96f);
            UiSkin.SetFlex(_skin.Btn(civicRow, "取余粮", UiSkin.Jade, () => Notify(CampaignRules.ClaimCityResource(_state, _city, false), UiSoundKind.Equip), 14), 0f, 96f);
            UiSkin.SetFlex(_skin.Btn(civicRow, "拨粮 +10", UiSkin.Cobalt, () => Notify(CampaignRules.StoreFoodInCity(_state, _city), UiSoundKind.Equip), 14), 0f, 102f);
            UiSkin.SetFlex(_skin.Btn(civicRow, $"办灯市(灯帖{_state.invitations})", UiSkin.Crimson, () => Notify(CampaignRules.HoldFestival(_state, _city), UiSoundKind.Festival), 14), 0f, 152f);
            UiSkin.SetFlex(_skin.Btn(civicRow, "驻留 1 日", UiSkin.Slate, () => { string w = CampaignRules.AdvanceDay(_state, false); Notify(string.IsNullOrEmpty(w) ? "驻留一日，城务推进。" : w); }, 14), 0f, 98f);

            // City Governor management for player-owned settlements
            if (_city.playerOwned)
            {
                AddSectionTitle("己方封地 · 家族总督");
                if (ClanSystem.HasGovernor(_city))
                {
                    var gov = NobleSystem.FindCompanion(_city.governorCompanionId);
                    RectTransform gRow = UiSkin.AddFixedRow(_bodyContent, "GovCur", 40f, 8f);
                    Text gTxt = _skin.Label(gRow, $"现任总督：<b><color=#E8CA88>{gov?.Name ?? "家族总督"}</color></b>（日税银 +35%、日粮 +4、日守军 +3，税银每日自动入库）", 13, UiSkin.Parchment);
                    UiSkin.SetFlex(gTxt, 1f);
                    UiSkin.SetFlex(_skin.Btn(gRow, "免职归队", UiSkin.Slate, () => Notify(ClanSystem.RecallGovernor(_state, _city.id)), 13), 0f, 96f);
                }
                else
                {
                    string freeCompId = _state.hiredCompanions?.Find(cid => ClanSystem.IsCompanionInPlayerParty(_state, cid));
                    if (!string.IsNullOrEmpty(freeCompId))
                    {
                        var comp = NobleSystem.FindCompanion(freeCompId);
                        RectTransform gRow = UiSkin.AddFixedRow(_bodyContent, "GovSet", 40f, 8f);
                        Text gTxt = _skin.Label(gRow, $"当前总督空缺。可任命随军同伴【{comp?.Name}】驻守治理本城。", 13, UiSkin.Muted);
                        UiSkin.SetFlex(gTxt, 1f);
                        UiSkin.SetFlex(_skin.Btn(gRow, $"任命{comp?.Name}", UiSkin.GoldBtn, () => Notify(ClanSystem.AssignGovernor(_state, freeCompId, _city.id), UiSoundKind.Click), 13, UiSkin.BrassBright), 0f, 148f);
                    }
                    else
                    {
                        AddNote("总督空缺。");
                    }
                }
            }

            // Visiting / Local Lords in Hall (Talk, Gift, Accept/Turn-In Quest)
            var nearLords = NobleSystem.GetLordsNearCity(_state, _city);
            AddSectionTitle($"府衙诸将（{nearLords.Count}）");
            if (nearLords.Count == 0)
            {
                AddNote("暂无驻留领主。");
            }
            else
            {
                for (int i = 0; i < nearLords.Count; i++)
                {
                    LordData l = nearLords[i];
                    int rel = NobleSystem.GetRelation(_state, l.id);
                    ActiveQuest lq = NobleSystem.FindQuestFromLord(_state, l.id);
                    RectTransform lRow = UiSkin.AddFixedRow(_bodyContent, "HallLord_" + l.id, 44f, 6f);
                    Text lTxt = _skin.Label(lRow,
                        $"<b>{l.name}</b> <size=12>[{NobleSystem.PersonalityName(l.personality)}·{NobleSystem.RankTitle(l.rank)}]</size>  {NobleSystem.RelationLabel(rel)}  <size=12>兵 {l.troops.Total}</size>",
                        13, CampaignCatalog.FactionLabelColor(l.faction));
                    UiSkin.SetFlex(lTxt, 1f);
                    if (OnOpenLordDialogue != null)
                    {
                        LordData capturedLord = l;
                        UiSkin.SetFlex(_skin.Btn(lRow, lq != null ? "拜会对话 (委托)" : "拜会对话", UiSkin.GoldBtn, () =>
                        {
                            Close();
                            OnOpenLordDialogue?.Invoke(capturedLord);
                        }, 13, UiSkin.BrassBright), 0f, 128f);
                    }
                    else
                    {
                        UiSkin.SetFlex(_skin.Btn(lRow, "攀谈", UiSkin.Jade, () => Notify(NobleSystem.TalkToLord(_state, l)), 13), 0f, 66f);
                        UiSkin.SetFlex(_skin.Btn(lRow, "赠礼", UiSkin.Cobalt, () => Notify(NobleSystem.GiveGiftToLord(_state, l), UiSoundKind.Coin), 13), 0f, 66f);
                        string qBtnLabel = lq != null ? "复命" : "接委托";
                        UiSkin.SetFlex(_skin.Btn(lRow, qBtnLabel, UiSkin.GoldBtn, () =>
                        {
                            if (lq != null)
                            {
                                string done = NobleSystem.CheckQuestTurnIn(_state, l);
                                Notify(string.IsNullOrEmpty(done) ? $"进行中：{NobleSystem.DescribeQuest(_state, lq)}" : done, UiSoundKind.Coin);
                            }
                            else
                            {
                                Notify(NobleSystem.AcceptQuest(_state, l), UiSoundKind.Click);
                            }
                        }, 13, UiSkin.BrassBright), 0f, 78f);
                    }
                }
            }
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
                    previewIcon = LoadIcon(w.IconKey);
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
                    int ownedCnt = _state.bag.CountEquipment(w.Id);
                    bool equipped = _state.worn.weaponId == w.Id;
                    title = w.Name;
                    subTag = $"兵器 · {EquipmentCatalog.TierLabel(w.Tier)} · {(w.TwoHanded ? "双手" : "单手")} · {(equipped ? "已装备" : ownedCnt > 0 ? $"拥有×{ownedCnt}" : "未拥有")}";
                    desc = ArmorySystem.GetOriginHint(w.Id, w.Tier);
                    detailRows =
                        $"攻击加成   <b>+{w.Damage:F0}</b>\n" +
                        $"打击距离   {w.Reach:F1}m  |  射程 {w.Range:F0}m\n" +
                        $"重量负重   {w.Weight:F1}  |  出手间隔 {w.Interval:F2}s\n" +
                        $"参考市价   {ArmorySystem.QuoteBuyPrice(_state, _city, w.Id)} 资";
                    if (equipped) { primaryLabel = "装备中"; primaryBg = UiSkin.Lacquer; primaryEnabled = false; }
                    else if (ownedCnt > 0) { primaryLabel = "装备兵器"; primaryBg = UiSkin.GoldBtn; primaryEnabled = true; primaryAction = () => Notify(ArmorySystem.EquipItem(_state, w.Id), UiSoundKind.Equip); }
                    else { primaryLabel = "未拥有"; primaryBg = UiSkin.Slate; primaryEnabled = false; }
                    if (_city != null && ownedCnt > (equipped ? 1 : 0))
                    {
                        int sellP = ArmorySystem.QuoteSellPrice(_state, _city, w.Id);
                        secondaryLabel = $"变卖 +{sellP}";
                        secondaryEnabled = true;
                        secondaryAction = () => Notify(ArmorySystem.SellToCity(_state, _city, w.Id), UiSoundKind.Coin);
                    }
                    break;
                }
                case PackEntryKind.Shield:
                {
                    int si = Mathf.Clamp(_packSel.Index, 1, EquipmentCatalog.Shields.Length - 1);
                    var sh = EquipmentCatalog.Shields[si];
                    previewIcon = LoadIcon($"shd_{sh.VisualShieldIndex}");
                    ColorUtility.TryParseHtmlString(EquipmentCatalog.TierHex(sh.Tier), out tierCol);
                    int ownedCnt = _state.bag.CountEquipment(sh.Id);
                    bool equipped = _state.worn.shieldId == sh.Id;
                    title = sh.Name;
                    subTag = $"盾牌 · {EquipmentCatalog.TierLabel(sh.Tier)} · {(equipped ? "已装备" : ownedCnt > 0 ? $"拥有×{ownedCnt}" : "未拥有")}";
                    desc = ArmorySystem.GetOriginHint(sh.Id, sh.Tier);
                    detailRows =
                        $"生命加成   <b>+{sh.HpBonus:F0}</b>\n" +
                        $"防御加成   <b>+{sh.Defense:F0}</b>\n" +
                        $"重量负重   {sh.Weight:F1}\n" +
                        $"参考市价   {ArmorySystem.QuoteBuyPrice(_state, _city, sh.Id)} 资";
                    if (equipped) { primaryLabel = "卸下盾牌"; primaryBg = UiSkin.Slate; primaryEnabled = true; primaryAction = () => Notify(ArmorySystem.UnequipShield(_state), UiSoundKind.Equip); }
                    else if (ownedCnt > 0) { primaryLabel = "装备盾牌"; primaryBg = UiSkin.GoldBtn; primaryEnabled = true; primaryAction = () => Notify(ArmorySystem.EquipItem(_state, sh.Id), UiSoundKind.Equip); }
                    else { primaryLabel = "未拥有"; primaryBg = UiSkin.Slate; primaryEnabled = false; }
                    if (_city != null && ownedCnt > (equipped ? 1 : 0))
                    {
                        int sellP = ArmorySystem.QuoteSellPrice(_state, _city, sh.Id);
                        secondaryLabel = $"变卖 +{sellP}";
                        secondaryEnabled = true;
                        secondaryAction = () => Notify(ArmorySystem.SellToCity(_state, _city, sh.Id), UiSoundKind.Coin);
                    }
                    break;
                }
                case PackEntryKind.Armor:
                {
                    int ai = Mathf.Clamp(_packSel.Index, 0, EquipmentCatalog.Armors.Length - 1);
                    var ar = EquipmentCatalog.Armors[ai];
                    previewIcon = LoadIcon(ar.Id);
                    ColorUtility.TryParseHtmlString(EquipmentCatalog.TierHex(ar.Tier), out tierCol);
                    int ownedCnt = _state.bag.CountEquipment(ar.Id);
                    bool equipped = _state.worn.armorId == ar.Id;
                    title = ar.Name;
                    subTag = $"护甲 · {EquipmentCatalog.TierLabel(ar.Tier)} · {(ar.Heavy ? "重甲" : "轻甲")} · {(equipped ? "已穿戴" : ownedCnt > 0 ? $"拥有×{ownedCnt}" : "未拥有")}";
                    desc = ArmorySystem.GetOriginHint(ar.Id, ar.Tier);
                    detailRows =
                        $"生命加成   <b>+{ar.HpBonus:F0}</b>\n" +
                        $"护甲防御   <b>+{ar.Defense:F0}</b>\n" +
                        $"重量负重   {ar.Weight:F1}\n" +
                        $"参考市价   {ArmorySystem.QuoteBuyPrice(_state, _city, ar.Id)} 资";
                    if (equipped) { primaryLabel = "穿戴中"; primaryBg = UiSkin.Lacquer; primaryEnabled = false; }
                    else if (ownedCnt > 0) { primaryLabel = "穿戴护甲"; primaryBg = UiSkin.GoldBtn; primaryEnabled = true; primaryAction = () => Notify(ArmorySystem.EquipItem(_state, ar.Id), UiSoundKind.Equip); }
                    else { primaryLabel = "未拥有"; primaryBg = UiSkin.Slate; primaryEnabled = false; }
                    if (_city != null && ownedCnt > (equipped ? 1 : 0))
                    {
                        int sellP = ArmorySystem.QuoteSellPrice(_state, _city, ar.Id);
                        secondaryLabel = $"变卖 +{sellP}";
                        secondaryEnabled = true;
                        secondaryAction = () => Notify(ArmorySystem.SellToCity(_state, _city, ar.Id), UiSoundKind.Coin);
                    }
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
                        cRt, "TileGood_" + i, LoadIcon(w.IconKey), w.Name.Substring(0, 1),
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
                    int cnt = _state.bag.CountEquipment(w.Id);
                    bool eq = _state.worn.weaponId == w.Id;
                    string badge = eq ? "<color=#F2D88A>穿</color>" : (cnt > 0 ? $"×{cnt}" : (w.Tier == ItemTier.Special ? "特" : $"T{(int)w.Tier}"));
                    _skin.ItemTile(
                        cRt, "TileWep_" + i, LoadIcon($"wep_{w.VisualWeaponIndex}"), w.Name.Substring(0, 1),
                        tc, _packSel.Matches(PackEntryKind.Weapon, i), cnt <= 0, badge, w.Name,
                        () => { _packSel = PackSelection.Weapon(idx); BuildPack(); });
                }
                for (int i = 1; i < EquipmentCatalog.Shields.Length; i++)
                {
                    int idx = i;
                    var sh = EquipmentCatalog.Shields[i];
                    ColorUtility.TryParseHtmlString(EquipmentCatalog.TierHex(sh.Tier), out Color tc);
                    int cnt = _state.bag.CountEquipment(sh.Id);
                    bool eq = _state.worn.shieldId == sh.Id;
                    string badge = eq ? "<color=#F2D88A>穿</color>" : (cnt > 0 ? $"×{cnt}" : (sh.Tier == ItemTier.Special ? "特" : $"T{(int)sh.Tier}"));
                    _skin.ItemTile(
                        cRt, "TileShd_" + i, LoadIcon($"shd_{sh.VisualShieldIndex}"), sh.Name.Substring(0, 1),
                        tc, _packSel.Matches(PackEntryKind.Shield, i), cnt <= 0, badge, sh.Name,
                        () => { _packSel = PackSelection.Shield(idx); BuildPack(); });
                }
                for (int i = 0; i < EquipmentCatalog.Armors.Length; i++)
                {
                    int idx = i;
                    var ar = EquipmentCatalog.Armors[i];
                    ColorUtility.TryParseHtmlString(EquipmentCatalog.TierHex(ar.Tier), out Color tc);
                    int cnt = _state.bag.CountEquipment(ar.Id);
                    bool eq = _state.worn.armorId == ar.Id;
                    string badge = eq ? "<color=#F2D88A>穿</color>" : (cnt > 0 ? $"×{cnt}" : (ar.Tier == ItemTier.Special ? "特" : $"T{(int)ar.Tier}"));
                    _skin.ItemTile(
                        cRt, "TileArm_" + i, LoadIcon(ar.Id), ar.Name.Substring(0, 1),
                        tc, _packSel.Matches(PackEntryKind.Armor, i), cnt <= 0, badge, ar.Name,
                        () => { _packSel = PackSelection.Armor(idx); BuildPack(); });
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
