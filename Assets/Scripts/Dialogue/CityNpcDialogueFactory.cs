using System;
using RiverMarch.Battle;
using RiverMarch.Campaign;
using RiverMarch.City;
using RiverMarch.Town;

namespace RiverMarch.Dialogue
{
    public enum CityNpcRole
    {
        GateGuard = 0,
        Citizen = 1,
        Peddler = 2,
        TavernKeeper = 3,
        ClanRecruit = 4
    }

    public struct CityNpcInfo
    {
        public CityNpcRole Role;
        public string DisplayName;
        public string Subtitle;
        public string CompanionId;
        public int Seed;
    }

    /// <summary>
    /// Builds concise, atmospheric Bottom-Theater dialogue graphs for in-city Walk-In NPCs:
    /// - GateGuard: brief 1-2 line duty greeting & directions (stationary at open gates)
    /// - Citizen: local gossip, morale/food impressions, and recent realm news
    /// - Peddler: market wares pitch + direct shortcut to open TownTab.Market
    /// - TavernKeeper: Tier-3 tavern welcome + direct shortcut to TownTab.Inn
    /// - ClanRecruit: full 3D-portrait recruitment dialogue in Tier-3 taverns to hire into the player's Clan!
    /// </summary>
    public static class CityNpcDialogueFactory
    {
        public static DialogueGraph Build(
            CampaignState state,
            CityData city,
            CityLayoutState layout,
            CityNpcInfo npc,
            Action<TownTab> onOpenTownTab,
            Action<string> onRecruitHired)
        {
            return npc.Role switch
            {
                CityNpcRole.GateGuard => BuildGateGuard(state, city, layout, npc),
                CityNpcRole.Peddler => BuildPeddler(state, city, layout, npc, onOpenTownTab),
                CityNpcRole.TavernKeeper => BuildTavernKeeper(state, city, layout, npc, onOpenTownTab),
                CityNpcRole.ClanRecruit => BuildClanRecruit(state, city, npc, onRecruitHired),
                _ => BuildCitizen(state, city, layout, npc)
            };
        }

        private static ModularHeroRecipe BuildNpcPortraitRecipe(CityData city, CityNpcInfo npc)
        {
            if (npc.Role == CityNpcRole.ClanRecruit && !string.IsNullOrEmpty(npc.CompanionId))
            {
                CompanionDef comp = NobleSystem.FindCompanion(npc.CompanionId);
                if (comp != null)
                {
                    var rComp = NobleAppearanceFactory.BuildCompanionRecipe(comp);
                    rComp.heroName = comp.Name;
                    return rComp;
                }
            }

            FactionId fac = city != null ? city.faction : FactionId.Wei;
            int h = Math.Abs(npc.Seed * 4999 + 37);
            int palBase = fac switch
            {
                FactionId.Wei => 0,
                FactionId.Shu => 3,
                FactionId.Wu => 6,
                _ => 9
            };
            bool isGuard = npc.Role == CityNpcRole.GateGuard;
            bool female = !isGuard && (h % 3 == 1);

            var r = new ModularHeroRecipe
            {
                heroName = npc.DisplayName,
                gender = female ? 1 : 0,
                headIndex = h % 10,
                hairIndex = 1 + ((h / 3) % 12),
                beardIndex = female ? 0 : (h % 2 == 0 ? 0 : 1 + (h % 5)),
                eyebrowIndex = h % 5,
                paletteIndex = palBase + (h % 3),
                tintIndex = isGuard ? ((int)fac + 1) : 0,
                helmetIndex = isGuard ? (3 + (h % 8)) : 0,
                torsoIndex = isGuard ? (14 + (h % 6)) : (npc.Role == CityNpcRole.Peddler ? 4 : 2 + (h % 5)),
                shoulderIndex = isGuard ? (2 + (h % 4)) : 0,
                armUpperIndex = isGuard ? 3 : 1,
                armLowerIndex = isGuard ? 3 : 1,
                handIndex = 1,
                hipsIndex = isGuard ? 8 : 2,
                legIndex = isGuard ? 4 : 2,
                heightScale = female ? 0.96f : 1.0f,
                widthScale = isGuard ? 1.04f : 0.98f
            };
            r.Clamp();
            return r;
        }

        private static DialogueGraph BuildGateGuard(CampaignState state, CityData city, CityLayoutState layout, CityNpcInfo npc)
        {
            string cityName = city?.name ?? "本城";
            int tier = layout?.Summary?.cityTier ?? 1;
            bool owned = city != null && city.playerOwned;
            bool hasTavern = NobleSystem.HasIntactTavern(layout);
            var recipe = BuildNpcPortraitRecipe(city, npc);

            var g = new DialogueGraph
            {
                GraphId = "npc_guard_" + npc.Seed,
                StartNodeId = "greet",
                AllowManualClose = true,
                DefaultRightPortraitKey = $"city_guard_{(city?.id ?? "s")}_{Math.Abs(npc.Seed) % 6}",
                DefaultRightPortraitRecipe = recipe,
                DefaultRightFaction = city?.faction
            };

            string[] greetPool = owned
                ? new[]
                {
                    $"「参见主公！{cityName}城门大开、四境太平，属下在此值守，一切安好！」",
                    $"「主公巡城辛苦！各处防务严整，商旅往来井然有序。」"
                }
                : new[]
                {
                    $"「城门洞开，过往客商尽可入内，切勿滋事。」",
                    $"「站岗当值，闲话少叙。入城请便。」"
                };

            g.AddNode(new DialogueNode
            {
                Id = "greet",
                Side = DialogueSpeakerSide.Right,
                SpeakerName = npc.DisplayName,
                SpeakerTitle = $"{cityName} · 守门军卒",
                Faction = city?.faction,
                RelationTag = $"守军 {city?.garrison ?? 0}",
                Text = greetPool[Math.Abs(npc.Seed) % greetPool.Length],
                Choices =
                {
                    new DialogueChoice
                    {
                        Id = "ask_way",
                        Badge = "问路",
                        Label = "西市与酒肆在何处？",
                        Tone = DialogueChoiceTone.Normal,
                        NextNodeId = "way_reply"
                    },
                    new DialogueChoice
                    {
                        Id = "leave",
                        Badge = "告辞",
                        Label = "辛苦值守。",
                        Tone = DialogueChoiceTone.Muted,
                        IsCloseChoice = true
                    }
                }
            });

            g.AddNode(new DialogueNode
            {
                Id = "way_reply",
                Side = DialogueSpeakerSide.Right,
                SpeakerName = npc.DisplayName,
                SpeakerTitle = $"{cityName} · 守门军卒",
                Faction = city?.faction,
                Text = hasTavern
                    ? $"「顺石板大道直走便是西市；前头挂旗那座【<b>酒肆</b>】里，正聚着不少四方游侠门客。」"
                    : $"「顺大道直行便是西市与府衙。城里暂未起大酒肆，客官若寻江湖门客，得去大城碰碰运气。」",
                NextNodeId = "end"
            });

            g.AddNode(new DialogueNode { Id = "end", IsEnd = true });
            return g;
        }

        private static DialogueGraph BuildCitizen(CampaignState state, CityData city, CityLayoutState layout, CityNpcInfo npc)
        {
            string cityName = city?.name ?? "城中";
            float loyalty = layout?.Summary?.attributes?.loyalty ?? 60f;
            var recipe = BuildNpcPortraitRecipe(city, npc);

            var g = new DialogueGraph
            {
                GraphId = "npc_citizen_" + npc.Seed,
                StartNodeId = "greet",
                AllowManualClose = true,
                DefaultRightPortraitKey = $"city_civ_{Math.Abs(npc.Seed) % 8}",
                DefaultRightPortraitRecipe = recipe,
                DefaultRightFaction = city?.faction
            };

            string moodLine = loyalty >= 70f
                ? $"「托老天爷的福，如今{cityName}粮仓充实、集市热闹，咱们平头百姓也能过几天安稳日子！」"
                : (loyalty >= 45f
                    ? $"「唉，外面四境天天打仗，好在咱们{cityName}城墙还算结实，日子勉强过得去。」"
                    : $"「世道不太平啊……粮价见涨，听说城外还有流寇转悠，盼着有明主来整顿一番。」");

            g.AddNode(new DialogueNode
            {
                Id = "greet",
                Side = DialogueSpeakerSide.Right,
                SpeakerName = npc.DisplayName,
                SpeakerTitle = $"{cityName} · 普通市民",
                Faction = city?.faction,
                RelationTag = $"城内民心 {loyalty:F0}",
                Text = moodLine,
                Choices =
                {
                    new DialogueChoice
                    {
                        Id = "gossip",
                        Badge = "近闻",
                        Label = "最近城里或四境可有什么新鲜传闻？",
                        Tone = DialogueChoiceTone.Normal,
                        NextNodeId = "gossip_reply"
                    },
                    new DialogueChoice
                    {
                        Id = "leave",
                        Badge = "告辞",
                        Label = "打扰了，保重身体。",
                        Tone = DialogueChoiceTone.Muted,
                        IsCloseChoice = true
                    }
                }
            });

            g.AddNode(new DialogueNode
            {
                Id = "gossip_reply",
                Side = DialogueSpeakerSide.Right,
                SpeakerName = npc.DisplayName,
                SpeakerTitle = $"{cityName} · 普通市民",
                Faction = city?.faction,
                DynamicText = _ =>
                {
                    if (state?.news != null && state.news.Count > 0)
                        return $"「听说前几日外面传回消息：{state.news[0]}　也不知道这天下何时才能太平哟！」";
                    string tplName = CityTemplateLibrary.GetTemplateDisplayName(layout?.Summary?.templateId);
                    return $"「听说官府正照着【{tplName}】的章程修缮城池，街坊邻里都在议论以后商队会越来越多呢。」";
                },
                NextNodeId = "end"
            });

            g.AddNode(new DialogueNode { Id = "end", IsEnd = true });
            return g;
        }

        private static DialogueGraph BuildPeddler(CampaignState state, CityData city, CityLayoutState layout, CityNpcInfo npc, Action<TownTab> onOpenTownTab)
        {
            string cityName = city?.name ?? "西市";
            var attrs = layout?.Summary?.attributes;
            var shelf = CityEconomySystem.EvaluateMarketShelf((attrs?.specialty ?? 10f) + (attrs?.production ?? 10f) * 0.5f, attrs?.loyalty ?? 60f);
            string qLbl = shelf.HighestUnlocked switch
            {
                MarketQualityTier.Exquisite => "极品",
                MarketQualityTier.Masterwork => "名匠",
                MarketQualityTier.Fine => "精良",
                _ => "普通"
            };
            var recipe = BuildNpcPortraitRecipe(city, npc);

            var g = new DialogueGraph
            {
                GraphId = "npc_peddler_" + npc.Seed,
                StartNodeId = "greet",
                AllowManualClose = true,
                DefaultRightPortraitKey = $"city_peddler_{Math.Abs(npc.Seed) % 6}",
                DefaultRightPortraitRecipe = recipe,
                DefaultRightFaction = city?.faction
            };

            string specialtyNote = !string.IsNullOrEmpty(city?.citySummary?.specialtyTag) ? city.citySummary.specialtyTag : "土产百货";
            g.AddNode(new DialogueNode
            {
                Id = "greet",
                Side = DialogueSpeakerSide.Right,
                SpeakerName = npc.DisplayName,
                SpeakerTitle = $"{cityName} · 街边小贩",
                Faction = city?.faction,
                RelationTag = $"成色：{qLbl}",
                Text = $"「客官留步！咱们{cityName}刚到的【<b>{specialtyNote}</b>】，眼下集市能淘到【{qLbl}】好货，可要瞧瞧？」",
                Choices =
                {
                    new DialogueChoice
                    {
                        Id = "open_market",
                        Badge = "贸易",
                        Label = "看看西市货摊",
                        Tone = DialogueChoiceTone.Gold,
                        Condition = _ => onOpenTownTab != null && state != null && city != null,
                        OnSelect = _ => onOpenTownTab?.Invoke(TownTab.Market),
                        IsCloseChoice = true
                    },
                    new DialogueChoice
                    {
                        Id = "ask_price",
                        Badge = "行情",
                        Label = "打听近来什么货色抢手",
                        Tone = DialogueChoiceTone.Normal,
                        NextNodeId = "price_reply"
                    },
                    new DialogueChoice
                    {
                        Id = "leave",
                        Badge = "告辞",
                        Label = "改日再来。",
                        Tone = DialogueChoiceTone.Muted,
                        IsCloseChoice = true
                    }
                }
            });

            g.AddNode(new DialogueNode
            {
                Id = "price_reply",
                Side = DialogueSpeakerSide.Right,
                SpeakerName = npc.DisplayName,
                SpeakerTitle = $"{cityName} · 街边小贩",
                Faction = city?.faction,
                DynamicText = ctx =>
                {
                    if (ctx.State != null && city != null)
                    {
                        ArbitrageHint hint = EconomySystem.FindBestArbitrageFrom(ctx.State, city);
                        if (hint.Valid)
                        {
                            string wName = CampaignCatalog.Wares[(int)hint.Good].Name;
                            return $"「悄悄告诉客官：眼下在{cityName}吃进【<b>{wName}</b>】（约 {hint.BuyPrice} 资），拉去【<b>{hint.SellCityName}</b>】脱手，那边正缺货，一件能卖 <b>{hint.SellPrice} 资</b>，净赚 <color=#52E088><b>+{hint.NetProfit} 资</b></color>！」";
                        }
                    }
                    return $"「跑商就讲究个低买高卖。在{cityName}吃进【<b>{specialtyNote}</b>】，拉到缺货的大城脱手，稳赚不赔！」";
                },
                NextNodeId = "end"
            });

            g.AddNode(new DialogueNode { Id = "end", IsEnd = true });
            return g;
        }

        private static DialogueGraph BuildTavernKeeper(CampaignState state, CityData city, CityLayoutState layout, CityNpcInfo npc, Action<TownTab> onOpenTownTab)
        {
            string cityName = city?.name ?? "主城";
            var recruits = NobleSystem.GetTavernRecruitsForCity(state, city, includeTier3Retainers: true);
            var recipe = BuildNpcPortraitRecipe(city, npc);

            var g = new DialogueGraph
            {
                GraphId = "npc_tavern_keeper_" + npc.Seed,
                StartNodeId = "greet",
                AllowManualClose = true,
                DefaultRightPortraitKey = $"city_keeper_{Math.Abs(npc.Seed) % 4}",
                DefaultRightPortraitRecipe = recipe,
                DefaultRightFaction = city?.faction
            };

            string recHint = recruits.Count > 0
                ? $"今日堂中正坐着 <b>{recruits.Count}</b> 位寻主效力的门客，尽在门前候着。"
                : "今日店里待募的门客都已被延请一空，客官可去别处大城寻访。";

            g.AddNode(new DialogueNode
            {
                Id = "greet",
                Side = DialogueSpeakerSide.Right,
                SpeakerName = npc.DisplayName,
                SpeakerTitle = $"{cityName} · 酒肆掌柜",
                Faction = city?.faction,
                RelationTag = $"门客 {recruits.Count} 位",
                Text = $"「贵客里边请！{recHint}」",
                Choices =
                {
                    new DialogueChoice
                    {
                        Id = "open_inn",
                        Badge = "客舍",
                        Label = "入座客舍（补粮 / 休整 / 招贤）",
                        Tone = DialogueChoiceTone.Gold,
                        Condition = _ => onOpenTownTab != null && state != null && city != null,
                        OnSelect = _ => onOpenTownTab?.Invoke(TownTab.Inn),
                        IsCloseChoice = true
                    },
                    new DialogueChoice
                    {
                        Id = "leave",
                        Badge = "告辞",
                        Label = "多谢掌柜。",
                        Tone = DialogueChoiceTone.Muted,
                        IsCloseChoice = true
                    }
                }
            });

            return g;
        }

        private static DialogueGraph BuildClanRecruit(CampaignState state, CityData city, CityNpcInfo npc, Action<string> onRecruitHired)
        {
            CompanionDef comp = NobleSystem.FindCompanion(npc.CompanionId);
            var recipe = BuildNpcPortraitRecipe(city, npc);
            string compName = comp?.Name ?? npc.DisplayName;
            string cityName = city?.name ?? "主城";

            var g = new DialogueGraph
            {
                GraphId = "npc_recruit_" + (comp?.Id ?? npc.Seed.ToString()),
                StartNodeId = "intro",
                AllowManualClose = true,
                DefaultRightPortraitKey = "comp_" + (comp?.Id ?? npc.Seed.ToString()),
                DefaultRightPortraitRecipe = recipe,
                DefaultRightFaction = city?.faction
            };

            string branchLabel = comp != null ? CampaignCatalog.CommandGroupName((CommandGroup)((int)comp.Branch + 1)) : "全军";

            g.AddNode(new DialogueNode
            {
                Id = "intro",
                Side = DialogueSpeakerSide.Right,
                SpeakerName = compName,
                SpeakerTitle = $"{cityName}酒肆 · 游侠门客",
                Faction = city?.faction,
                DynamicRelationTag = ctx =>
                {
                    if (ctx.State == null) return $"身价 {comp?.Cost ?? 500} 资";
                    int cur = ctx.State.hiredCompanions?.Count ?? 0;
                    int max = ClanSystem.MaxCompanions(ctx.State);
                    return $"家族 {cur}/{max} · {comp?.Cost ?? 500} 资";
                },
                Text = comp != null
                    ? $"「在下 <b>{comp.Name}</b>，久闻阁下招贤纳士。\n{comp.Lore}\n<color=#F2D488>{comp.SkillSummary}</color>」"
                    : "「阁下若有意延揽人才，不妨坐下来喝一杯。」",
                Choices =
                {
                    new DialogueChoice
                    {
                        Id = "hire_now",
                        Badge = "招募",
                        DynamicLabel = _ => $"出资 {comp?.Cost ?? 500} 军资，延请入族",
                        DynamicSubtitle = ctx =>
                        {
                            if (ctx.State == null) return "演武预览";
                            int cur = ctx.State.hiredCompanions?.Count ?? 0;
                            int max = ClanSystem.MaxCompanions(ctx.State);
                            return $"军资 {ctx.State.player.gold} · 名额 {cur}/{max}";
                        },
                        Tone = DialogueChoiceTone.Gold,
                        Condition = _ => comp != null,
                        OnSelect = ctx =>
                        {
                            if (ctx.State == null)
                            {
                                ctx.LastResponseLine = "演武沙盘暂不可招募。";
                                ctx.Scratch["hired_ok"] = "0";
                                return;
                            }
                            bool hadBefore = ctx.State.hiredCompanions != null && ctx.State.hiredCompanions.Contains(comp.Id);
                            string msg = NobleSystem.HireCompanion(ctx.State, comp.Id);
                            bool nowHas = ctx.State.hiredCompanions != null && ctx.State.hiredCompanions.Contains(comp.Id);
                            ctx.LastResponseLine = msg;
                            ctx.Scratch["hired_ok"] = (!hadBefore && nowHas) ? "1" : "0";
                            ctx.OnToast?.Invoke(msg);
                            if (!hadBefore && nowHas) onRecruitHired?.Invoke(comp.Id);
                        },
                        NextNodeId = "hire_reply"
                    },
                    new DialogueChoice
                    {
                        Id = "ask_role",
                        Badge = "专长",
                        Label = "阁下擅长何事？",
                        Tone = DialogueChoiceTone.Normal,
                        NextNodeId = "role_reply"
                    },
                    new DialogueChoice
                    {
                        Id = "leave",
                        Badge = "告辞",
                        Label = "改日再请。",
                        Tone = DialogueChoiceTone.Muted,
                        IsCloseChoice = true
                    }
                }
            });

            g.AddNode(new DialogueNode
            {
                Id = "role_reply",
                Side = DialogueSpeakerSide.Right,
                SpeakerName = compName,
                SpeakerTitle = $"{cityName}酒肆 · 游侠门客",
                Faction = city?.faction,
                Text = comp != null
                    ? $"「平生所学不过【<b>{comp.SkillSummary}</b>】。随军冲阵、独领分队、押运商队或坐镇治城，皆凭主公差遣！」"
                    : "「随军、领兵、治城皆可听候差遣。」",
                NextNodeId = "intro"
            });

            g.AddNode(new DialogueNode
            {
                Id = "hire_reply",
                Side = DialogueSpeakerSide.Right,
                SpeakerName = compName,
                SpeakerTitle = $"{cityName}酒馆 · 家族成员",
                Faction = city?.faction,
                DynamicText = ctx => ctx.Scratch.TryGetValue("hired_ok", out string ok) && ok == "1"
                    ? $"「承蒙主公赏识！自今日起，{compName}愿入主公家族效犬马之劳，刀山火海绝不退缩！\n<color=#8EE078>（{ctx.LastResponseLine}）</color>」"
                    : $"「看来眼下条件尚不具备……\n<color=#E8A456>（{ctx.LastResponseLine}）</color>」",
                NextNodeId = "end"
            });

            g.AddNode(new DialogueNode { Id = "end", IsEnd = true });
            return g;
        }
    }
}
