using System;
using RiverMarch.Mobile;
using RiverMarch.Campaign;
using RiverMarch.Combat;
using UnityEngine;
using UnityEngine.UI;

namespace RiverMarch.Battle
{
    internal sealed class LabUI : IDisposable
    {
        internal readonly UiSkin skin = new();
        internal readonly Canvas canvas;
        internal readonly RectTransform root;
        internal LabUI(int order)
        {
            canvas=skin.CreateCanvas("BattleLabUI",out root,order);
        }

        internal RectTransform Area(string name,Vector2 min,Vector2 max,Vector2 lo,Vector2 hi,bool opaque=true)
        {
            var inner=skin.Box(root,name,opaque ? UiSkin.LacquerSolid : Color.clear,opaque ? UiSkin.BrassDim : Color.clear,1,opaque);
            var rt=(RectTransform)inner.parent;
            rt.anchorMin=min; rt.anchorMax=max;
            rt.offsetMin=lo; rt.offsetMax=hi;
            return inner;
        }

        internal RectTransform Bar(string name,float y,float height,bool top)
        {
            float a=top ? 1 : 0;
            float bottom=top ? -y-height : y;
            var panel=Area(name,new Vector2(0,a),new Vector2(1,a),new Vector2(10,bottom),new Vector2(-10,bottom+height));
            var row=UiSkin.AddFixedRow(panel,name,height-8,6);
            UiSkin.Stretch(row,5,4);
            return row;
        }

        internal Button Button(Transform parent,string name,Color color,Action action,float width=0,int size=16)
        {
            var b=skin.Btn(parent,name,color,action,size);
            UiSkin.SetFlex(b,width>0 ? 0 : 1,width>0 ? width : 0,0);
            return b;
        }

        internal Text Label(Transform parent,string text,Color color,int size=16,float width=0)
        {
            var t=skin.Label(parent,text,size,color,TextAnchor.MiddleCenter,true,false);
            UiSkin.SetFlex(t,width>0 ? 0 : 1,width>0 ? width : 0,0);
            return t;
        }
        internal static Text Caption(Button b) => b.GetComponentInChildren<Text>();
        public void Dispose()
        {
            if (canvas) UnityEngine.Object.Destroy(canvas.gameObject);
            skin.Dispose();
        }
    }

    public sealed partial class BattleLab
    {
        private LabPlan plan;
        private LabUI ui;
        private HeroWorkshopData heroData;
        private CustomTroopLibrary troopLib;
        private GameObject heroModal, troopModal;
        private int editTroopSlot;
        private Text info, totals, stepText, slotText;
        private RawImage heroPortraitImg;
        private Texture2D heroPortraitTex;
        private Text[] customNameLabels;
        private Button launch;
        private readonly int[] steps = {1,5,10,50,100};
        private int step=1;
        private Action sync;
        private Action syncHero;
        private Action syncTroop;

        partial void OpenLab()
        {
            Time.timeScale=1;
            plan=LabPlan.Load() ?? new LabPlan();
            plan.EnsureCustom();
            heroData=HeroWorkshopData.Load();
            troopLib=CustomTroopLibrary.Load();
            plan.ResizeCustom(troopLib.slots.Length);
            customNameLabels = new Text[troopLib.slots.Length];
            ui=new LabUI(40);
            var cameraGo=new GameObject("Lab backdrop");
            var cam=cameraGo.AddComponent<Camera>();
            cam.clearFlags=CameraClearFlags.SolidColor;
            cam.backgroundColor=new Color(.034f,.046f,.065f);
            cam.cullingMask=(1<<0)|(1<<5);
            cam.tag="MainCamera";
            cameraGo.AddComponent<AudioListener>();
            ui.Area("Backdrop",Vector2.zero,Vector2.one,Vector2.zero,Vector2.zero);
            var top=ui.Bar("Command",8,54,true);
            var seal=ui.skin.SealBadge(top,"演",32f,UiSkin.SealRed);
            UiSkin.SetFlex(seal,0,34,34);
            var heading=ui.skin.DisplayLabel(top,"演武场  ·  配兵",24,UiSkin.Parchment,TextAnchor.MiddleLeft,true);
            UiSkin.SetFlex(heading,0,174,174);
            ui.Button(top,"主菜单",UiSkin.Slate,()=>{plan.Save();CampaignRuntime.Ensure().ReturnToTitle();},88);
            totals=ui.Label(top,"",UiSkin.Parchment,17);
            slotText=LabUI.Caption(ui.Button(top,"方案 1",UiSkin.LacquerCard,()=>{
                plan.slot=(plan.slot+1)%3;
                Refresh("已选择方案槽，点击保存或读取");
            },100));
            ui.Button(top,"保存",UiSkin.LacquerCard,()=>{plan.Save("slot"+plan.slot);Refresh("已保存到方案 "+(plan.slot+1));},82);
            ui.Button(top,"读取",UiSkin.Slate,()=>{
                var loaded=LabPlan.Load("slot"+plan.slot);
                if (loaded!=null)
                {
                    loaded.ResizeCustom(troopLib.slots.Length);
                    plan=loaded;
                }
                Refresh(loaded==null?"此方案尚未保存":"已读取方案");
            },82);

            var maps=ui.Bar("Map",68,51,true);
            ui.Label(maps,"战场",UiSkin.Brass,16,70);
            foreach (BattleFieldKind f in Enum.GetValues(typeof(BattleFieldKind)))
            {
                if (f == BattleFieldKind.Siege)
                {
                    var siegeBtn = ui.Button(maps, "城市攻坚", UiSkin.Slate, () =>
                    {
                        plan.map = BattleFieldKind.Siege;
                        plan.citySiegeSim = true;
                        Refresh("已切换为自建城攻坚（舍弃旧版城关）：读取【城市工坊】保存的城防布局");
                    });
                    sync += () => siegeBtn.targetGraphic.color = plan.map == BattleFieldKind.Siege ? UiSkin.GoldBtn : UiSkin.Slate;
                    continue;
                }
                var btn=ui.Button(maps,CampaignCatalog.FieldName(f),UiSkin.Slate,()=>{
                    plan.map=f;
                    plan.citySiegeSim = false;
                    Refresh();
                });
                sync+=()=>btn.targetGraphic.color=plan.map==f ? UiSkin.GoldBtn : UiSkin.Slate;
            }

            var tools=ui.Bar("Presets",125,49,true);
            stepText=LabUI.Caption(ui.Button(tools,"每次 5",UiSkin.LacquerCard,()=>{step=(step+1)%steps.Length;Refresh();}));
            ui.Button(tools,"清空我军",UiSkin.Slate,()=>{plan.blue=new Roster();Array.Clear(plan.customBlue,0,plan.customBlue.Length);Refresh();});
            ui.Button(tools,"清空敌军",UiSkin.Slate,()=>{plan.red=new Roster();Array.Clear(plan.customRed,0,plan.customRed.Length);Refresh();});
            ui.Button(tools,"敌军镜像",UiSkin.Slate,()=>{plan.red=plan.blue.Clone();Array.Copy(plan.customBlue,plan.customRed,plan.customBlue.Length);Refresh();});
            ui.Button(tools,"骑兵对冲",UiSkin.LacquerCard,()=>Preset(Roster.Create(0,14,0)));
            ui.Button(tools,"百人会战",UiSkin.LacquerCard,()=>Preset(Roster.Create(25,10,15)));
            ui.Button(tools,"千人会战",UiSkin.Crimson,()=>Preset(Roster.Create(296,14,190)));
            ui.Button(tools,"城市工坊",UiSkin.Cobalt,()=>{
                plan.Save();
                RiverMarch.City.CitySceneController.EnterLabSandbox();
            });
            var citySiegeBtn = ui.Button(tools,"城市攻坚模拟",UiSkin.Jade,()=>{
                plan.map = BattleFieldKind.Siege;
                plan.citySiegeSim = true;
                plan.blue = Roster.Create(30, 6, 14);
                plan.red = Roster.Create(34, 4, 14);
                Refresh("已配置自建城攻坚：使用【城市工坊】城墙/城门/塔防/兵营布局（无旧版城关）");
            });
            sync += () => citySiegeBtn.targetGraphic.color = plan.map == BattleFieldKind.Siege ? UiSkin.GoldBtn : UiSkin.Jade;

            var left=ui.Area("Roster",Vector2.zero,new Vector2(.60f,1),new Vector2(10,70),new Vector2(-4,-181));
            var right=ui.Area("Commander",new Vector2(.60f,0),Vector2.one,new Vector2(4,70),new Vector2(-10,-181));
            var list=ui.skin.CreateScrollArea(left,"Units",5,7);
            var cHead=UiSkin.AddFixedRow(list,"CustomHead",33);
            ui.Label(cHead,"横列左侧 · 我军",UiSkin.Brass);
            ui.Label(cHead,"自创兵种",UiSkin.BrassBright,17,114);
            ui.Label(cHead,"右侧 · 敌军",UiSkin.Brass);
            for(int s=0;s<customNameLabels.Length;s++)
            {
                var row=UiSkin.AddFixedRow(list,"Custom_"+s,46,5);
                CustomCount(row,s,true);
                customNameLabels[s] = ui.Label(row, CustomTitle(troopLib.slots[s]), UiSkin.BrassBright, 16, 114);
                customNameLabels[s].supportRichText = false;
                CustomCount(row,s,false);
            }
            foreach (Branch branch in Enum.GetValues(typeof(Branch)))
            {
                string label=branch==Branch.Infantry?"步军":branch==Branch.Cavalry?"骑军":"弓弩";
                var head=UiSkin.AddFixedRow(list,label,33);
                ui.Label(head,"横列左侧 · 我军",UiSkin.Brass);
                ui.Label(head,label,UiSkin.BrassBright,17,114);
                ui.Label(head,"右侧 · 敌军",UiSkin.Brass);
                foreach (var unit in CampaignCatalog.Units)
                {
                    if (unit.Branch!=branch || unit.Deprecated) continue;
                    var row=UiSkin.AddFixedRow(list,unit.Name,46,5);
                    Count(row,unit.Kind,true);
                    var profile=TroopLoadout.Official(unit.Kind);
                    ui.Label(row,$"{unit.Name}\n<size=12><color=#D1B579>{unit.Tier}阶 · {profile.Specialty}</color></size>",UiSkin.Parchment,16,114);
                    Count(row,unit.Kind,false);
                }
            }
            var options=ui.skin.CreateScrollArea(right,"Options",6,7);
            var heroRow = UiSkin.AddFixedRow(options, "CustomHeroRow", 88, 6);
            var pFrame = ui.skin.Box(heroRow, "HeroPortrait", new Color(0.08f, 0.068f, 0.056f, 0.96f), UiSkin.Brass, 1.5f, false);
            UiSkin.SetFlex(pFrame.parent, 0, 82, 82);
            var pGo = new GameObject("Portrait");
            pGo.transform.SetParent(pFrame, false);
            heroPortraitImg = pGo.AddComponent<RawImage>();
            heroPortraitImg.raycastTarget = false;
            UiSkin.Stretch(heroPortraitImg.rectTransform, 1f, 1f);
            var heroLib = ModularHeroPresetLibrary.Load();
            int curSlot = ModularHeroPresetLibrary.GetActiveSlot();
            void SyncHeroPortrait()
            {
                int s = ModularHeroPresetLibrary.GetActiveSlot();
                var next = HeroPortraitService.LoadOrCaptureWithOutfit(s, heroLib.slots[s], plan.gear);
                if (next != null)
                {
                    if (heroPortraitTex != null) UnityEngine.Object.Destroy(heroPortraitTex);
                    heroPortraitTex = next;
                    heroPortraitImg.texture = heroPortraitTex;
                    heroPortraitImg.color = Color.white;
                }
            }
            SyncHeroPortrait();
            ui.Button(heroRow, "‹", UiSkin.Slate, () =>
            {
                curSlot = (curSlot + ModularHeroPresetLibrary.SlotCount - 1) % ModularHeroPresetLibrary.SlotCount;
                heroLib.LoadSlot(curSlot);
                SyncHeroPortrait();
                Refresh($"已切换出战主将：{heroLib.slots[curSlot].heroName}");
            }, 34, 18);
            var curHeroLabel = ui.Label(heroRow, heroLib.slots[curSlot].heroName, UiSkin.Parchment, 15, 96);
            sync += () => { int s = ModularHeroPresetLibrary.GetActiveSlot(); curHeroLabel.text = heroLib.slots[s].heroName; };
            ui.Button(heroRow, "›", UiSkin.Slate, () =>
            {
                curSlot = (curSlot + 1) % ModularHeroPresetLibrary.SlotCount;
                heroLib.LoadSlot(curSlot);
                SyncHeroPortrait();
                Refresh($"已切换出战主将：{heroLib.slots[curSlot].heroName}");
            }, 34, 18);
            ui.Button(heroRow, "3D工坊", UiSkin.Jade, () => { plan.Save(); CharacterForgeController.Enter(); }, 80, 14);
            Choice(options,"出战",2,()=>plan.mounted?1:0,i=>plan.mounted=i==1,i=>i==0?"步战":"骑乘");
            for (int j = 0; j < 4; j++)
            {
                int offset = j * 3;
                var slot = (EquipSlot)j;
                var gRow = UiSkin.AddFixedRow(options, "GearIconRow_" + j, 78f, 6f);
                ui.Label(gRow, CampaignCatalog.SlotName(slot), UiSkin.Brass, 14, 52f);
                for (int k = 0; k < 3; k++)
                {
                    int gearIdx = offset + k;
                    GearId gid = (GearId)gearIdx;
                    ItemTier gearTier = k == 0 ? ItemTier.T1 : (k == 1 ? ItemTier.T2 : ItemTier.T3);
                    ColorUtility.TryParseHtmlString(EquipmentCatalog.TierHex(gearTier), out Color tierColor);
                    string badge = $"T{(int)gearTier}";
                    Sprite ic = Resources.Load<Sprite>($"ItemIcons/gear_{gearIdx}");
                    var tile = ui.skin.ItemTile(gRow, "LabGear_" + gearIdx, ic, CampaignCatalog.Gear[gearIdx].Name.Substring(0, 1), tierColor, false, false, badge, CampaignCatalog.Gear[gearIdx].Name, () =>
                    {
                        plan.gear.Set(slot, gid);
                        if (slot == EquipSlot.Armor || slot == EquipSlot.Boots) SyncHeroPortrait();
                        Refresh($"已换装：{CampaignCatalog.Gear[gearIdx].Name}（将同步带入演武场）");
                    });
                    UiSkin.SetFlex(tile.transform, 1f, 0f, 0f);
                    var borderImg = tile.GetComponent<Image>();
                    var innerImg = tile.transform.Find("Inner")?.GetComponent<Image>();
                    var capTxt = tile.transform.Find("Inner/Text")?.GetComponent<Text>();
                    sync += () =>
                    {
                        bool sel = plan.gear.Get(slot) == gid;
                        if (borderImg != null) borderImg.color = sel ? UiSkin.BrassBright : tierColor;
                        if (innerImg != null) innerImg.color = sel ? new Color(0.24f, 0.19f, 0.11f, 0.96f) : new Color(0.095f, 0.086f, 0.076f, 0.95f);
                        if (capTxt != null) capTxt.color = sel ? UiSkin.BrassBright : UiSkin.Parchment;
                    };
                }
            }
            // Horse selector with live 3D mount icon + tier badge matching Stable.Catalog[0..7]
            string[] breedIconIds = LabGearVisualMap.BreedMountIds;
            ItemTier[] breedTiers = { ItemTier.T1, ItemTier.T1, ItemTier.T3, ItemTier.T4, ItemTier.T3, ItemTier.T4, ItemTier.Special, ItemTier.Special };
            var breedRow = UiSkin.AddFixedRow(options, "BreedVisualRow", 66f, 6f);
            ui.Label(breedRow, "战马", UiSkin.Brass, 16, 52f);
            var bFrame = ui.skin.Box(breedRow, "BreedIconBox", new Color(0.09f, 0.08f, 0.07f, 0.95f), UiSkin.BrassDim, 1.3f, false);
            UiSkin.SetFlex(bFrame.parent, 0, 60f, 60f);
            var bImgGo = new GameObject("BreedImg");
            bImgGo.transform.SetParent(bFrame, false);
            var bImg = bImgGo.AddComponent<Image>();
            bImg.preserveAspect = true;
            bImg.raycastTarget = false;
            UiSkin.Stretch(bImg.rectTransform, 2f, 2f);
            var bBadge = ui.skin.Label(bFrame, "T1", 10, UiSkin.BrassBright, TextAnchor.UpperRight, true, false);
            UiSkin.AnchorRect(bBadge.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-2f, -1f), new Vector2(26f, 14f));
            void ShiftBreed(int delta) { plan.breed = (plan.breed + delta + 8) % 8; Refresh(); }
            ui.Button(breedRow, "‹", UiSkin.Slate, () => ShiftBreed(-1), 40f, 22);
            var bNameTxt = LabUI.Caption(ui.Button(breedRow, "", UiSkin.LacquerCard, () => ShiftBreed(1)));
            ui.Button(breedRow, "›", UiSkin.Slate, () => ShiftBreed(1), 40f, 22);
            sync += () =>
            {
                int bi = Mathf.Clamp(plan.breed, 0, breedIconIds.Length - 1);
                bNameTxt.text = Stable.Catalog[bi].name;
                var sp = Resources.Load<Sprite>($"ItemIcons/{breedIconIds[bi]}");
                bImg.sprite = sp;
                bImg.enabled = sp != null;
                ItemTier bt = breedTiers[bi];
                bBadge.text = bt == ItemTier.Special ? "特" : $"T{(int)bt}";
                ColorUtility.TryParseHtmlString(EquipmentCatalog.TierHex(bt), out Color btc);
                bBadge.color = btc;
                if (bFrame.parent.TryGetComponent<Image>(out var bdr)) bdr.color = btc;
            };
            AddLabTileRow(options, "马甲", new[] { "barding_1", "barding_3", "barding_5" }, 8, () => plan.armor, v => plan.armor = v);
            AddLabTileRow(options, "马镫", new[] { "stirrup_0", "stirrup_1", "stirrup_2" }, 11, () => plan.irons, v => plan.irons = v);
            AddLabTileRow(options, "缰绳", new[] { "bridle_0", "bridle_1", "bridle_2" }, 14, () => plan.reins, v => plan.reins = v);
            Choice(options,"敌方",4,()=>(int)plan.enemy,i=>plan.enemy=(FactionId)i,i=>CampaignCatalog.FactionBanner((FactionId)i));
            Choice(options,"敌将",2,()=>plan.commander?1:0,i=>plan.commander=i==1,i=>i==1?"出战":"关闭");
            Choice(options,"阵距",6,()=>plan.distance/16-2,i=>plan.distance=(i+2)*16,
                i=>plan.map==BattleFieldKind.Siege?"自建城固定":((i+2)*16)+" 米");

            var bottom=ui.Bar("Start",8,55,false);
            info=ui.Label(bottom,"",UiSkin.Muted,15);
            launch=ui.Button(bottom,"进入部署  ›",UiSkin.SealRed,()=>plan.Launch(),210,19);
            BuildHeroModal();
            BuildTroopModal();
            Refresh();
        }

        private static string CustomTitle(CustomTroopDef def)
        {
            string name = def.name ?? "";
            return name.Length > 7 ? name.Substring(0, 6) + "…" : name;
        }

        private void CustomCount(Transform parent, int slotIndex, bool ally)
        {
            int[] Arr() => ally ? plan.customBlue : plan.customRed;
            int TeamTotal() => ally ? plan.TotalAllies : plan.TotalEnemies;
            void Change(int delta)
            {
                var arr = Arr();
                if (slotIndex >= troopLib.slots.Length)
                {
                    arr[slotIndex] = 0;
                    Refresh("此槽为空，可在兵种工坊中创建新兵种");
                    return;
                }
                int add = Math.Min(LabPlan.Limit - TeamTotal(), delta * steps[step]);
                arr[slotIndex] = Math.Max(0, arr[slotIndex] + add);
                var def = troopLib.slots[slotIndex];
                var stats = def.SyncFromEquipment();
                Refresh(UnitSummary(def.name, stats.FinalHp, TroopLoadout.Custom(def, stats)));
            }
            var color = ally ? UiSkin.Jade : UiSkin.Crimson;
            ui.Button(parent, "−", UiSkin.Slate, () => Change(-1), 0, 22);
            var value = ui.Label(parent, "0", ally ? UiSkin.BrassBright : new Color(0.95f, 0.72f, 0.66f), 18, 58);
            ui.Button(parent, "+", color, () => Change(1), 0, 22);
            sync += () => value.text = Arr()[slotIndex].ToString();
        }

        private void OpenHeroModal()
        {
            if (troopModal) troopModal.SetActive(false);
            syncHero?.Invoke();
            if (heroModal) heroModal.SetActive(true);
        }

        private void OpenTroopModal()
        {
            if (heroModal) heroModal.SetActive(false);
            syncTroop?.Invoke();
            if (troopModal) troopModal.SetActive(true);
        }

        private void BuildHeroModal()
        {
            heroModal = new GameObject("HeroWorkshopModal");
            heroModal.transform.SetParent(ui.root, false);
            var root = heroModal.AddComponent<RectTransform>();
            UiSkin.Stretch(root);
            var dim = ui.skin.Img(root, "Dim", ui.skin.White, UiSkin.DimScrim, true);
            UiSkin.Stretch(dim.rectTransform);
            var panel = ui.skin.Box(root, "HeroPanel", UiSkin.LacquerSolid, UiSkin.BrassDim, 1.5f, true);
            UiSkin.AnchorRect((RectTransform)panel.parent, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(680f, 520f));

            var head = ui.skin.DisplayLabel(panel, "人 物 编 辑", 30, UiSkin.Parchment, TextAnchor.MiddleCenter, true);
            UiSkin.AnchorRect(head.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -14f), new Vector2(320f, 40f));

            var bodyGo = new GameObject("Body");
            bodyGo.transform.SetParent(panel, false);
            var body = bodyGo.AddComponent<RectTransform>();
            UiSkin.SetOffsets(body, 22f, 68f, 22f, 64f);
            var vlg = bodyGo.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 8f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;

            WorkshopChoice(body, "底模主将", CampaignCatalog.Officers.Length, () => heroData.generalIndex,
                i => { heroData.generalIndex = i; plan.general = i; }, i => CampaignCatalog.Officers[i].Name, ref syncHero);
            WorkshopChoice(body, "武将名号", HeroWorkshopData.PresetNames.Length,
                () => Mathf.Max(0, System.Array.IndexOf(HeroWorkshopData.PresetNames, heroData.heroName)),
                i => heroData.heroName = HeroWorkshopData.PresetNames[i], i => HeroWorkshopData.PresetNames[i], ref syncHero);
            WorkshopChoice(body, "战袍配色", HeroWorkshopData.ColorNames.Length, () => heroData.colorIndex,
                i => heroData.colorIndex = i, i => HeroWorkshopData.ColorNames[i], ref syncHero);
            WorkshopChoice(body, "默认出战", 2, () => heroData.mounted ? 1 : 0,
                i => { heroData.mounted = i == 1; plan.mounted = heroData.mounted; }, i => i == 0 ? "步战" : "骑乘", ref syncHero);
            WorkshopSlider(body, "身高", heroData.heightScale, 0.88f, 1.18f, v => heroData.heightScale = v, v => $"{v:F2}x", ref syncHero, () => heroData.heightScale);
            WorkshopSlider(body, "肩宽体格", heroData.widthScale, 0.88f, 1.20f, v => heroData.widthScale = v, v => $"{v:F2}x", ref syncHero, () => heroData.widthScale);
            WorkshopSlider(body, "生命加成", heroData.hpBonus, -40f, 140f, v => heroData.hpBonus = v, v => $"{v:+0;-0;0}", ref syncHero, () => heroData.hpBonus);
            WorkshopSlider(body, "移速倍率", heroData.speedMult, 0.80f, 1.40f, v => heroData.speedMult = v, v => $"{v:F2}x", ref syncHero, () => heroData.speedMult);

            var saveBtn = ui.skin.Btn(panel, "保存人物", UiSkin.SealRed, () =>
            {
                heroData.Save();
                heroModal.SetActive(false);
                Refresh($"已保存主将配置：{heroData.heroName}");
            }, 17, UiSkin.Parchment, UiSkin.Brass);
            UiSkin.AnchorRect((RectTransform)saveBtn.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(-90f, 16f), new Vector2(160f, 40f));

            var closeBtn = ui.skin.Btn(panel, "关闭", UiSkin.Slate, () => heroModal.SetActive(false), 16, UiSkin.Muted, UiSkin.BrassDim);
            UiSkin.AnchorRect((RectTransform)closeBtn.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(90f, 16f), new Vector2(140f, 40f));

            var forgeBtn = ui.skin.Btn(panel, "3D 工坊", UiSkin.Jade, () => { heroData.Save(); CharacterForgeController.Enter(); }, 14, UiSkin.Parchment, UiSkin.BrassDim);
            UiSkin.AnchorRect((RectTransform)forgeBtn.transform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-18f, -16f), new Vector2(92f, 34f));

            heroModal.SetActive(false);
        }

        private void BuildTroopModal()
        {
            troopModal = new GameObject("TroopWorkshopModal");
            troopModal.transform.SetParent(ui.root, false);
            var root = troopModal.AddComponent<RectTransform>();
            UiSkin.Stretch(root);
            var dim = ui.skin.Img(root, "Dim", ui.skin.White, UiSkin.DimScrim, true);
            UiSkin.Stretch(dim.rectTransform);
            var panel = ui.skin.Box(root, "TroopPanel", UiSkin.LacquerSolid, UiSkin.BrassDim, 1.5f, true);
            UiSkin.AnchorRect((RectTransform)panel.parent, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(720f, 560f));

            var head = ui.skin.DisplayLabel(panel, "自 定 义 兵 种", 30, UiSkin.Parchment, TextAnchor.MiddleCenter, true);
            UiSkin.AnchorRect(head.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -14f), new Vector2(360f, 40f));

            var bodyGo = new GameObject("Body");
            bodyGo.transform.SetParent(panel, false);
            var body = bodyGo.AddComponent<RectTransform>();
            UiSkin.SetOffsets(body, 22f, 68f, 22f, 64f);
            var vlg = bodyGo.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 7f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;

            CustomTroopDef Cur() => troopLib.slots[Mathf.Clamp(editTroopSlot, 0, troopLib.slots.Length - 1)];

            WorkshopChoice(body, "编辑槽位", troopLib.slots.Length, () => Mathf.Clamp(editTroopSlot, 0, troopLib.slots.Length - 1),
                i => editTroopSlot = i, i => $"槽 {i + 1} · {troopLib.slots[i].name}", ref syncTroop);
            WorkshopChoice(body, "兵种番号", CustomTroopDef.PresetNames.Length,
                () => Mathf.Max(0, System.Array.IndexOf(CustomTroopDef.PresetNames, Cur().name)),
                i => Cur().name = CustomTroopDef.PresetNames[i], i => CustomTroopDef.PresetNames[i], ref syncTroop);
            WorkshopChoice(body, "兵科", 3, () => (int)Cur().branch,
                i => { Cur().branch = (Branch)i; Cur().templateKind = CustomTroopDef.DefaultTemplateFor((Branch)i); },
                i => ((Branch)i) == Branch.Infantry ? "步军" : ((Branch)i) == Branch.Cavalry ? "骑军" : "弓弩", ref syncTroop);
            WorkshopChoice(body, "外观模板", CampaignCatalog.Units.Length, () => (int)Cur().templateKind,
                i => Cur().templateKind = (TroopKind)i, i => CampaignCatalog.Units[i].Name, ref syncTroop);
            WorkshopChoice(body, "兵种染色", CustomTroopDef.ColorNames.Length, () => Cur().colorIndex,
                i => Cur().colorIndex = i, i => CustomTroopDef.ColorNames[i], ref syncTroop);
            WorkshopChoice(body, "甲胄等级", 2, () => Cur().heavy ? 1 : 0,
                i => Cur().heavy = i == 1, i => i == 1 ? "重甲精锐" : "轻装常规", ref syncTroop);
            WorkshopSlider(body, "生命值", Cur().hp, 45f, 260f, v => Cur().hp = v, v => $"{v:F0}", ref syncTroop, () => Cur().hp);
            WorkshopSlider(body, "攻击力", Cur().damage, 8f, 52f, v => Cur().damage = v, v => $"{v:F0}", ref syncTroop, () => Cur().damage);
            WorkshopSlider(body, "移速倍率", Cur().speedMult, 0.70f, 1.60f, v => Cur().speedMult = v, v => $"{v:F2}x", ref syncTroop, () => Cur().speedMult);
            WorkshopSlider(body, "射程(弓)", Cur().range, 2.2f, 48f, v => Cur().range = v, v => $"{v:F0}m", ref syncTroop, () => Cur().range);

            var saveBtn = ui.skin.Btn(panel, "保存兵种", UiSkin.SealRed, () =>
            {
                troopLib.Save();
                for (int i = 0; i < customNameLabels.Length; i++)
                    if (customNameLabels[i] != null)
                        customNameLabels[i].text = CustomTitle(troopLib.slots[i]);
                troopModal.SetActive(false);
                Refresh($"已保存自定义兵种：{Cur().name}");
            }, 17, UiSkin.Parchment, UiSkin.Brass);
            UiSkin.AnchorRect((RectTransform)saveBtn.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(-90f, 16f), new Vector2(160f, 40f));

            var closeBtn = ui.skin.Btn(panel, "关闭", UiSkin.Slate, () => troopModal.SetActive(false), 16, UiSkin.Muted, UiSkin.BrassDim);
            UiSkin.AnchorRect((RectTransform)closeBtn.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(90f, 16f), new Vector2(140f, 40f));

            troopModal.SetActive(false);
        }

        private void WorkshopChoice(Transform parent, string label, int count, Func<int> current, Action<int> set, Func<int, string> title, ref Action hook)
        {
            var row = UiSkin.AddFixedRow(parent, label, 38f, 6f);
            ui.Label(row, label, UiSkin.Brass, 15, 88f);
            Action local = hook;
            void Shift(int delta) { set((current() + delta + count) % count); syncHero?.Invoke(); syncTroop?.Invoke(); }
            ui.Button(row, "‹", UiSkin.Slate, () => Shift(-1), 44f, 20);
            var text = LabUI.Caption(ui.Button(row, "", UiSkin.LacquerCard, () => Shift(1)));
            ui.Button(row, "›", UiSkin.Slate, () => Shift(1), 44f, 20);
            hook = local + (() => text.text = title(current()));
        }

        private void WorkshopSlider(Transform parent, string label, float init, float min, float max, Action<float> setter, Func<float, string> fmt, ref Action hook, Func<float> getter)
        {
            var row = ui.skin.CreateSliderRow(parent, label, label, Mathf.InverseLerp(min, max, init), null, out var sl, out var valTxt);
            sl.onValueChanged.AddListener(t =>
            {
                float v = Mathf.Lerp(min, max, t);
                setter(v);
                valTxt.text = fmt(v);
            });
            valTxt.text = fmt(init);
            Action local = hook;
            hook = local + (() =>
            {
                float v = getter();
                sl.SetValueWithoutNotify(Mathf.InverseLerp(min, max, v));
                valTxt.text = fmt(v);
            });
        }

        private void AddLabTileRow(Transform parent, string label, string[] iconNames, int catalogOffset, Func<int> getter, Action<int> setter)
        {
            var row = UiSkin.AddFixedRow(parent, "TackTileRow_" + catalogOffset, 74f, 6f);
            ui.Label(row, label, UiSkin.Brass, 14, 52f);
            for (int k = 0; k < 3; k++)
            {
                int idx = k;
                string itemName = Stable.Catalog[catalogOffset + k].name;
                ItemTier tier = k == 0 ? ItemTier.T1 : (k == 1 ? ItemTier.T2 : ItemTier.T3);
                ColorUtility.TryParseHtmlString(EquipmentCatalog.TierHex(tier), out Color tierColor);
                Sprite ic = Resources.Load<Sprite>($"ItemIcons/{iconNames[k]}");
                var tile = ui.skin.ItemTile(row, $"LabTack_{catalogOffset}_{k}", ic, itemName.Substring(0, 1), tierColor, false, false, $"T{(int)tier}", itemName, () =>
                {
                    setter(idx);
                    Refresh($"已换装：{itemName}（将同步带入演武场）");
                });
                UiSkin.SetFlex(tile.transform, 1f, 0f, 0f);
                var borderImg = tile.GetComponent<Image>();
                var innerImg = tile.transform.Find("Inner")?.GetComponent<Image>();
                var capTxt = tile.transform.Find("Inner/Text")?.GetComponent<Text>();
                sync += () =>
                {
                    bool sel = getter() == idx;
                    if (borderImg != null) borderImg.color = sel ? UiSkin.BrassBright : tierColor;
                    if (innerImg != null) innerImg.color = sel ? new Color(0.24f, 0.19f, 0.11f, 0.96f) : new Color(0.095f, 0.086f, 0.076f, 0.95f);
                    if (capTxt != null) capTxt.color = sel ? UiSkin.BrassBright : UiSkin.Parchment;
                };
            }
        }

        private void Choice(Transform parent,string label,int count,Func<int> current,Action<int> set,Func<int,string> title)
        {
            var row=UiSkin.AddFixedRow(parent,label,46,5);
            ui.Label(row,label,UiSkin.Brass,16,78);
            void Shift(int delta) {set((current()+delta+count)%count);Refresh();}
            ui.Button(row,"‹",UiSkin.Slate,()=>Shift(-1),50,23);
            var text=LabUI.Caption(ui.Button(row,"",UiSkin.LacquerCard,()=>Shift(1)));
            ui.Button(row,"›",UiSkin.Slate,()=>Shift(1),50,23);
            sync+=()=>text.text=title(current());
        }

        private void Count(Transform parent,TroopKind kind,bool ally)
        {
            Roster Team()=>ally ? plan.blue : plan.red;
            void Change(int delta)
            {
                var team=Team();
                int total = ally ? plan.TotalAllies : plan.TotalEnemies;
                int add=Math.Min(LabPlan.Limit-total,delta*steps[step]);
                team[kind]=Math.Max(0,team[kind]+add);
                var def = CampaignCatalog.Units[(int)kind];
                Refresh(UnitSummary(def.Name, def.BattleHp, TroopLoadout.Official(kind)));
            }
            var color=ally?UiSkin.Jade:UiSkin.Crimson;
            ui.Button(parent,"−",UiSkin.Slate,()=>Change(-1),0,22);
            var value=ui.Label(parent,"0",ally?UiSkin.BrassBright:new Color(0.95f,0.72f,0.66f),18,58);
            ui.Button(parent,"+",color,()=>Change(1),0,22);
            sync+=()=>value.text=Team()[kind].ToString();
        }

        private static string UnitSummary(string title, float health, TroopLoadout kit)
        {
            string range = kit.Ranged ? "射程" : "触及";
            return $"{title} · {kit.Specialty} · 生命 {health:F0} · 攻击 {kit.Damage:F0} · 间隔 {kit.Cooldown:F2}秒 · {range} {kit.Reach:0.##}米";
        }

        private void Preset(Roster army)
        {
            plan.blue=army;
            plan.red=army.Clone();
            Array.Clear(plan.customBlue, 0, plan.customBlue.Length);
            Array.Clear(plan.customRed, 0, plan.customRed.Length);
            Refresh();
        }
        private void Refresh(string note=null)
        {
            sync?.Invoke();
            int a=plan.TotalAllies,b=plan.TotalEnemies;
            totals.text=$"我军 {a}   /   敌军 {b}    ·    共 {a+b} 兵";
            stepText.text="每次 ±"+steps[step];
            slotText.text="方案 "+(plan.slot+1);
            bool ok=b>0 && b<=LabPlan.Limit && a<=LabPlan.Limit;
            launch.interactable=ok;
            string cityHint = plan.map == BattleFieldKind.Siege ? " [自建城攻坚模式 · 点击城市工坊可自由编辑]" : "";
            info.text=!ok ? "敌军至少 1 人，每方上限 500 人" : note ?? "每方最多 500 兵，另计主将。"+cityHint;
        }
        private void OnDestroy()
        {
            if (heroPortraitTex != null) UnityEngine.Object.Destroy(heroPortraitTex);
            ui?.Dispose();
        }
    }
}
