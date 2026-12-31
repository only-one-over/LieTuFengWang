using System;
using System.Collections.Generic;
using RiverMarch.Battle;
using RiverMarch.Campaign;

namespace RiverMarch.Dialogue
{
    /// <summary>
    /// Builds full multi-turn Bannerlord-style dialogue graphs for all 36 named Lords,
    /// Player Clan Parties, and Hostile Pre-Battle Parleys.
    /// Every choice writes state on transition (revisit-safe) and responds in character!
    /// </summary>
    public static class LordDialogueFactory
    {
        public static DialogueGraph BuildForLord(CampaignState state, LordData lord, bool allowChaseOption)
        {
            if (lord == null) return null;
            if (lord.isPlayerClanParty)
                return BuildClanPartyGraph(state, lord);

            bool hostile = state != null && state.hasPledge && state.pledge != lord.faction;
            if (hostile)
                return BuildHostileParleyGraph(state, lord);

            return BuildFriendlyOrNeutralLordGraph(state, lord, allowChaseOption);
        }

        private static DialogueGraph BuildClanPartyGraph(CampaignState state, LordData lord)
        {
            string compId = lord.leaderCompanionId;
            CompanionDef comp = NobleSystem.FindCompanion(compId);
            ModularHeroRecipe recipe = comp != null
                ? NobleAppearanceFactory.BuildCompanionRecipe(comp)
                : NobleAppearanceFactory.BuildLordRecipe(lord);
            recipe.heroName = lord.name;

            var g = new DialogueGraph
            {
                GraphId = "clan_party_" + lord.id,
                StartNodeId = "hub",
                AllowManualClose = true,
                DefaultRightPortraitKey = "comp_" + (string.IsNullOrEmpty(compId) ? lord.id : compId),
                DefaultRightPortraitRecipe = recipe,
                DefaultRightFaction = state != null && state.hasPledge ? state.pledge : (FactionId?)null
            };

            g.AddNode(new DialogueNode
            {
                Id = "hub",
                Side = DialogueSpeakerSide.Right,
                SpeakerName = lord.name,
                SpeakerTitle = "家族分队统领",
                DynamicRelationTag = _ => $"兵力 <b>{lord.troops.Total}</b> 人",
                DynamicText = _ =>
                {
                    string stance = lord.clanStance == ClanPartyStance.EscortPlayer ? "随军护卫" : "自主巡逻清剿";
                    return $"「主公亲临！末将麾下现有精兵 <b>{lord.troops.Total}</b> 人，当前奉命执行【{stance}】。请主公示下！」";
                },
                Choices =
                {
                    new DialogueChoice
                    {
                        Id = "toggle_stance",
                        Badge = "军令",
                        DynamicLabel = _ => lord.clanStance == ClanPartyStance.Patrol
                            ? "改令随军护卫"
                            : "改令巡防清匪",
                        Tone = DialogueChoiceTone.Positive,
                        OnSelect = ctx => ctx.LastResponseLine = ClanSystem.ToggleClanPartyStance(ctx.State, compId),
                        NextNodeId = "stance_reply"
                    },
                    new DialogueChoice
                    {
                        Id = "recall",
                        Badge = "召回",
                        Label = "整队归营",
                        Tone = DialogueChoiceTone.Gold,
                        OnSelect = ctx =>
                        {
                            string res = ClanSystem.RecallClanParty(ctx.State, compId);
                            ctx.LastResponseLine = res;
                            ctx.OnToast?.Invoke(res);
                        },
                        NextNodeId = "recall_reply"
                    },
                    new DialogueChoice
                    {
                        Id = "leave",
                        Badge = "告辞",
                        Label = "按原令行事。",
                        Tone = DialogueChoiceTone.Muted,
                        IsCloseChoice = true
                    }
                }
            });

            g.AddNode(new DialogueNode
            {
                Id = "stance_reply",
                Side = DialogueSpeakerSide.Right,
                SpeakerName = lord.name,
                SpeakerTitle = "家族分队统领",
                DynamicRelationTag = _ => $"兵力 <b>{lord.troops.Total}</b> 人",
                DynamicText = ctx => $"「遵命！{ctx.LastResponseLine}」",
                NextNodeId = "hub"
            });

            g.AddNode(new DialogueNode
            {
                Id = "recall_reply",
                Side = DialogueSpeakerSide.Right,
                SpeakerName = lord.name,
                SpeakerTitle = "家族分队统领",
                DynamicText = ctx => $"「得令！全队即刻拔营归建主公大帐。（{ctx.LastResponseLine}）」",
                NextNodeId = "end"
            });

            g.AddNode(new DialogueNode { Id = "end", IsEnd = true });
            return g;
        }

        private static DialogueGraph BuildHostileParleyGraph(CampaignState state, LordData lord)
        {
            NobleProfile np = NobleSystem.FindProfile(lord.id);
            ModularHeroRecipe recipe = NobleAppearanceFactory.BuildLordRecipe(lord);
            recipe.heroName = lord.name;
            string title = BuildLordTitle(lord, np);

            var g = new DialogueGraph
            {
                GraphId = "hostile_" + lord.id,
                StartNodeId = "parley",
                AllowManualClose = true,
                DefaultRightPortraitKey = lord.id,
                DefaultRightPortraitRecipe = recipe,
                DefaultRightFaction = lord.faction
            };

            g.AddNode(new DialogueNode
            {
                Id = "parley",
                Side = DialogueSpeakerSide.Right,
                SpeakerName = lord.name,
                SpeakerTitle = title,
                Faction = lord.faction,
                DynamicRelationTag = ctx => $"<color=#FF7868>[敌对交战]</color>  兵 {lord.troops.Total} · {NobleSystem.RelationLabel(NobleSystem.GetRelation(ctx.State, lord.id))}",
                DynamicText = ctx => HostileOpeningLine(lord, ctx.State),
                Choices =
                {
                    new DialogueChoice
                    {
                        Id = "fight_now",
                        Badge = "开战",
                        Label = "废话少说，阵前分生死！",
                        DynamicSubtitle = ctx => $"我军 {ctx.State.player.troops.Total} vs 敌 {lord.troops.Total}",
                        Tone = DialogueChoiceTone.Danger,
                        OnSelect = ctx => ctx.OnEngageLord?.Invoke(lord),
                        IsCloseChoice = true
                    },
                    new DialogueChoice
                    {
                        Id = "taunt_parley",
                        Badge = "喊话",
                        Label = "何不趁早卸甲归降，免折将士？",
                        Subtitle = "声望 +1",
                        Tone = DialogueChoiceTone.Gold,
                        OnSelect = ctx =>
                        {
                            ctx.State.renown += 1;
                            NobleSystem.AddRelation(ctx.State, lord.id, -3, rippleClan: false);
                        },
                        NextNodeId = "taunt_reply"
                    },
                    new DialogueChoice
                    {
                        Id = "withdraw",
                        Badge = "撤离",
                        Label = "暂避锋芒，来日再战。",
                        Tone = DialogueChoiceTone.Muted,
                        IsCloseChoice = true
                    }
                }
            });

            g.AddNode(new DialogueNode
            {
                Id = "taunt_reply",
                Side = DialogueSpeakerSide.Right,
                SpeakerName = lord.name,
                SpeakerTitle = title,
                Faction = lord.faction,
                DynamicRelationTag = ctx => $"<color=#FF7868>[敌对交战]</color>  兵 {lord.troops.Total}",
                DynamicText = ctx =>
                {
                    int playerPower = ctx.State.player.troops.Total;
                    if (playerPower > lord.troops.Total * 1.25f)
                        return $"「哼！莫以为仗着人多势众便能让我屈膝！{CampaignCatalog.FactionBanner(lord.faction)}旗下只有战死之将，没有降虏！来战！」";
                    return $"「狂妄小辈！凭你麾下这点残兵也敢口出狂言？叫你见识见识{lord.name}的厉害！」";
                },
                Choices =
                {
                    new DialogueChoice
                    {
                        Id = "fight_after_taunt",
                        Badge = "迎战",
                        Label = "既如此，拔剑吧！",
                        Tone = DialogueChoiceTone.Danger,
                        OnSelect = ctx => ctx.OnEngageLord?.Invoke(lord),
                        IsCloseChoice = true
                    },
                    new DialogueChoice
                    {
                        Id = "retreat_after_taunt",
                        Badge = "退去",
                        Label = "改日再来领教。",
                        Tone = DialogueChoiceTone.Muted,
                        IsCloseChoice = true
                    }
                }
            });

            return g;
        }

        private static DialogueGraph BuildFriendlyOrNeutralLordGraph(CampaignState state, LordData lord, bool allowChaseOption)
        {
            NobleProfile np = NobleSystem.FindProfile(lord.id);
            ModularHeroRecipe recipe = NobleAppearanceFactory.BuildLordRecipe(lord);
            recipe.heroName = lord.name;
            string title = BuildLordTitle(lord, np);
            string metFlag = "met_" + lord.id;

            var g = new DialogueGraph
            {
                GraphId = "lord_" + lord.id,
                StartNodeId = "hub",
                AllowManualClose = true,
                DefaultRightPortraitKey = lord.id,
                DefaultRightPortraitRecipe = recipe,
                DefaultRightFaction = lord.faction
            };

            string RelationTagFn(DialogueContext ctx)
            {
                int rel = NobleSystem.GetRelation(ctx.State, lord.id);
                string bond = ClanSystem.IsBondedLord(ctx.State, lord.id) ? "<color=#F2D488>★至亲</color> · " : "";
                return $"{bond}兵 {lord.troops.Total} · {NobleSystem.RelationLabel(rel)}";
            }

            // 1. Main Hub Node
            var hub = g.AddNode(new DialogueNode
            {
                Id = "hub",
                Side = DialogueSpeakerSide.Right,
                SpeakerName = lord.name,
                SpeakerTitle = title,
                Faction = lord.faction,
                DynamicRelationTag = RelationTagFn,
                OnEnter = ctx =>
                {
                    if (!ctx.HasFlag(metFlag))
                    {
                        ctx.Scratch["first_meet"] = "1";
                        ctx.SetFlag(metFlag);
                    }
                },
                DynamicText = ctx => BuildHubGreeting(ctx, lord, np)
            });

            // Option A: Chat / Build Relation
            hub.Choices.Add(new DialogueChoice
            {
                Id = "talk",
                Badge = "结交",
                Label = "与阁下叙旧攀谈",
                Tone = DialogueChoiceTone.Positive,
                OnSelect = ctx =>
                {
                    ctx.LastResponseLine = NobleSystem.TalkToLord(ctx.State, lord);
                    ctx.OnToast?.Invoke(ctx.LastResponseLine);
                },
                NextNodeId = "talk_reply"
            });

            // Option B: Quest (Accept / Turn-in / Check Progress)
            hub.Choices.Add(new DialogueChoice
            {
                Id = "quest",
                Badge = "委托",
                DynamicLabel = ctx =>
                {
                    ActiveQuest q = NobleSystem.FindQuestFromLord(ctx.State, lord.id);
                    return q != null ? $"复命：【{q.title}】" : "请问近日可有差事？";
                },
                Tone = DialogueChoiceTone.Gold,
                NextNodeId = "quest_menu"
            });

            // Option C: Intel & Realm News
            hub.Choices.Add(new DialogueChoice
            {
                Id = "intel",
                Badge = "军情",
                Label = "打听军情与四境大势",
                Tone = DialogueChoiceTone.Normal,
                NextNodeId = "intel_menu"
            });

            // Option D: Gift submenu
            hub.Choices.Add(new DialogueChoice
            {
                Id = "gift",
                Badge = "献礼",
                Label = "备下薄礼，聊表敬意",
                DynamicSubtitle = ctx =>
                {
                    GoodKind fav = NobleSystem.PreferredGiftGood(lord.personality);
                    string favName = CampaignCatalog.Wares[(int)fav].Name;
                    return ctx.State.cargo[fav] > 0 ? $"持有：{favName}" : $"偏爱：{favName} / 120资";
                },
                Tone = DialogueChoiceTone.Gold,
                NextNodeId = "gift_menu"
            });

            // Option E: Clan / Marriage / Sworn Oath / Recruit Clan (or King Fealty note)
            hub.Choices.Add(new DialogueChoice
            {
                Id = "clan_dip",
                Badge = "家族",
                Label = lord.rank == LordRank.King ? "请教效忠大业" : "商议联姻、结义或招安",
                Tone = DialogueChoiceTone.Normal,
                NextNodeId = "clan_menu"
            });

            // Option F: Chase on map (only when opened remotely from map)
            if (allowChaseOption)
            {
                hub.Choices.Add(new DialogueChoice
                {
                    Id = "chase",
                    Badge = "同行",
                    Label = "策马追随队列",
                    Tone = DialogueChoiceTone.Normal,
                    OnSelect = ctx => ctx.OnChaseLord?.Invoke(lord),
                    IsCloseChoice = true
                });
            }

            // Option G: Challenge / Duel / Battle
            hub.Choices.Add(new DialogueChoice
            {
                Id = "challenge",
                Badge = "邀战",
                Label = "阵前邀战",
                Tone = DialogueChoiceTone.Danger,
                NextNodeId = "challenge_confirm"
            });

            // Option H: Leave
            hub.Choices.Add(new DialogueChoice
            {
                Id = "leave",
                Badge = "告辞",
                Label = "就此别过。",
                Tone = DialogueChoiceTone.Muted,
                IsCloseChoice = true
            });

            // 2. Talk Reply Node
            g.AddNode(new DialogueNode
            {
                Id = "talk_reply",
                Side = DialogueSpeakerSide.Right,
                SpeakerName = lord.name,
                SpeakerTitle = title,
                Faction = lord.faction,
                DynamicRelationTag = RelationTagFn,
                DynamicText = ctx => BuildTalkReply(lord, ctx.LastResponseLine),
                NextNodeId = "hub"
            });

            // 3. Quest Submenu Node
            g.AddNode(new DialogueNode
            {
                Id = "quest_menu",
                Side = DialogueSpeakerSide.Right,
                SpeakerName = lord.name,
                SpeakerTitle = title,
                Faction = lord.faction,
                DynamicRelationTag = RelationTagFn,
                DynamicText = ctx =>
                {
                    ActiveQuest q = NobleSystem.FindQuestFromLord(ctx.State, lord.id);
                    if (q != null)
                        return $"「阁下先前接下的【<b>{q.title}</b>】进展如何？\n<color=#E8CA88>{NobleSystem.DescribeQuest(ctx.State, q)}</color>」";
                    if (ctx.State.activeQuests != null && ctx.State.activeQuests.Count >= NobleSystem.MaxActiveQuests)
                        return $"「我看阁下手中已接了 {NobleSystem.MaxActiveQuests} 件委托，还是先把眼下差事办妥再来找我吧。」";
                    return BuildQuestPitchLine(lord);
                },
                Choices =
                {
                    new DialogueChoice
                    {
                        Id = "quest_turnin",
                        Badge = "复命",
                        Label = "差事已办妥，前来复命。",
                        Tone = DialogueChoiceTone.Gold,
                        Condition = ctx => NobleSystem.FindQuestFromLord(ctx.State, lord.id) != null,
                        OnSelect = ctx =>
                        {
                            string res = NobleSystem.CheckQuestTurnIn(ctx.State, lord);
                            ctx.LastResponseLine = string.IsNullOrEmpty(res)
                                ? "差事尚未办妥，再接再厉。"
                                : res;
                            ctx.OnToast?.Invoke(ctx.LastResponseLine);
                        },
                        NextNodeId = "result_reply"
                    },
                    new DialogueChoice
                    {
                        Id = "quest_accept",
                        Badge = "接取",
                        Label = "此事包在我身上！",
                        Tone = DialogueChoiceTone.Positive,
                        Condition = ctx => NobleSystem.FindQuestFromLord(ctx.State, lord.id) == null
                            && (ctx.State.activeQuests == null || ctx.State.activeQuests.Count < NobleSystem.MaxActiveQuests),
                        OnSelect = ctx =>
                        {
                            ctx.LastResponseLine = NobleSystem.AcceptQuest(ctx.State, lord);
                            ctx.OnToast?.Invoke(ctx.LastResponseLine);
                        },
                        NextNodeId = "result_reply"
                    },
                    new DialogueChoice
                    {
                        Id = "quest_back",
                        Badge = "返回",
                        Label = "先谈别的事。",
                        Tone = DialogueChoiceTone.Muted,
                        NextNodeId = "hub"
                    }
                }
            });

            // 4. Intel Submenu Node
            g.AddNode(new DialogueNode
            {
                Id = "intel_menu",
                Side = DialogueSpeakerSide.Right,
                SpeakerName = lord.name,
                SpeakerTitle = title,
                Faction = lord.faction,
                DynamicRelationTag = RelationTagFn,
                Text = "「阁下想打听哪一方面的消息？只要不涉本军绝密，倒可相告一二。」",
                Choices =
                {
                    new DialogueChoice
                    {
                        Id = "intel_lords",
                        Badge = "诸将",
                        Label = "贵部诸将与周边匪情",
                        Tone = DialogueChoiceTone.Normal,
                        OnSelect = ctx => ctx.LastResponseLine = NobleSystem.AskLordIntel(ctx.State, lord),
                        NextNodeId = "result_reply"
                    },
                    new DialogueChoice
                    {
                        Id = "intel_realm",
                        Badge = "大势",
                        Label = "当下四境局势如何？",
                        Tone = DialogueChoiceTone.Normal,
                        OnSelect = ctx => ctx.LastResponseLine = BuildRealmOverviewLine(ctx.State, lord),
                        NextNodeId = "result_reply"
                    },
                    new DialogueChoice
                    {
                        Id = "intel_self",
                        Badge = "身世",
                        Label = "久仰威名，愿闻阁下渊源。",
                        Tone = DialogueChoiceTone.Normal,
                        OnSelect = ctx =>
                        {
                            string clan = np != null && !string.IsNullOrEmpty(np.ClanName) ? $"【{np.ClanName}】" : "本族";
                            string lore = np != null && !string.IsNullOrEmpty(np.Lore) ? np.Lore : "常年镇守边疆，以武立身。";
                            ctx.LastResponseLine = $"我乃{clan}{lord.name}。{lore}";
                        },
                        NextNodeId = "result_reply"
                    },
                    new DialogueChoice
                    {
                        Id = "intel_back",
                        Badge = "返回",
                        Label = "多谢相告。",
                        Tone = DialogueChoiceTone.Muted,
                        NextNodeId = "hub"
                    }
                }
            });

            // 5. Gift Submenu Node
            g.AddNode(new DialogueNode
            {
                Id = "gift_menu",
                Side = DialogueSpeakerSide.Right,
                SpeakerName = lord.name,
                SpeakerTitle = title,
                Faction = lord.faction,
                DynamicRelationTag = RelationTagFn,
                DynamicText = ctx =>
                {
                    GoodKind fav = NobleSystem.PreferredGiftGood(lord.personality);
                    string favName = CampaignCatalog.Wares[(int)fav].Name;
                    return $"「阁下有心了。说起来，军中最合我胃口的还是上好的【<b>{favName}</b>】，当然军中赏赐钱粮亦不嫌多。」";
                },
                Choices =
                {
                    new DialogueChoice
                    {
                        Id = "gift_do",
                        Badge = "献礼",
                        DynamicLabel = ctx =>
                        {
                            GoodKind fav = NobleSystem.PreferredGiftGood(lord.personality);
                            string favName = CampaignCatalog.Wares[(int)fav].Name;
                            return ctx.State.cargo[fav] > 0
                                ? $"献上【{favName}】×1（存 {ctx.State.cargo[fav]}）"
                                : "奉上 120 军资劳军";
                        },
                        Tone = DialogueChoiceTone.Gold,
                        OnSelect = ctx =>
                        {
                            ctx.LastResponseLine = NobleSystem.GiveGiftToLord(ctx.State, lord);
                            ctx.OnToast?.Invoke(ctx.LastResponseLine);
                        },
                        NextNodeId = "result_reply"
                    },
                    new DialogueChoice
                    {
                        Id = "gift_back",
                        Badge = "返回",
                        Label = "改日备齐厚礼再登门拜访。",
                        Tone = DialogueChoiceTone.Muted,
                        NextNodeId = "hub"
                    }
                }
            });

            // 6. Clan / Diplomacy Submenu Node
            g.AddNode(new DialogueNode
            {
                Id = "clan_menu",
                Side = DialogueSpeakerSide.Right,
                SpeakerName = lord.name,
                SpeakerTitle = title,
                Faction = lord.faction,
                DynamicRelationTag = RelationTagFn,
                DynamicText = ctx =>
                {
                    if (lord.rank == LordRank.King)
                    {
                        return $"「我乃{CampaignCatalog.FactionBanner(lord.faction)}之主。若阁下愿投效本国共图大业，可前往本国主城府衙递交投名状；若你欲自立门户，也须凭实力说话！」";
                    }
                    string clan = np != null && !string.IsNullOrEmpty(np.ClanName) ? np.ClanName : "本族";
                    int avg = ClanSystem.GetClanAverageRelation(ctx.State, clan);
                    return $"「我代表【<b>{clan}</b>】与阁下相交（全族均好感 {avg:+0;-0;0}）。乱世之中，家族盟约与血脉联姻胜过千纸空文，阁下意欲如何？」";
                },
                Choices =
                {
                    new DialogueChoice
                    {
                        Id = "clan_marry",
                        Badge = "联姻",
                        Label = "愿缔秦晋之好",
                        Subtitle = "需好感 ≥ 30",
                        Tone = DialogueChoiceTone.Gold,
                        Condition = ctx => lord.rank != LordRank.King
                            && string.IsNullOrEmpty(ctx.State.clan.spouseLordId)
                            && !ClanSystem.IsBondedLord(ctx.State, lord.id),
                        OnSelect = ctx =>
                        {
                            ctx.LastResponseLine = ClanSystem.FormClanBond(ctx.State, lord, asMarriage: true);
                            ctx.OnToast?.Invoke(ctx.LastResponseLine);
                        },
                        NextNodeId = "result_reply"
                    },
                    new DialogueChoice
                    {
                        Id = "clan_oath",
                        Badge = "结义",
                        Label = "愿与阁下歃血结义",
                        Subtitle = "需好感 ≥ 30",
                        Tone = DialogueChoiceTone.Positive,
                        Condition = ctx => lord.rank != LordRank.King && !ClanSystem.IsBondedLord(ctx.State, lord.id),
                        OnSelect = ctx =>
                        {
                            ctx.LastResponseLine = ClanSystem.FormClanBond(ctx.State, lord, asMarriage: false);
                            ctx.OnToast?.Invoke(ctx.LastResponseLine);
                        },
                        NextNodeId = "result_reply"
                    },
                    new DialogueChoice
                    {
                        Id = "clan_recruit",
                        Badge = "招安",
                        Label = "请率全族归附我帐下",
                        Subtitle = "需高好感与家族阶位",
                        Tone = DialogueChoiceTone.Gold,
                        Condition = ctx => lord.rank != LordRank.King,
                        OnSelect = ctx =>
                        {
                            ctx.LastResponseLine = ClanSystem.RecruitNpcClan(ctx.State, lord);
                            ctx.OnToast?.Invoke(ctx.LastResponseLine);
                        },
                        NextNodeId = "result_reply"
                    },
                    new DialogueChoice
                    {
                        Id = "clan_back",
                        Badge = "返回",
                        Label = "先谈他事。",
                        Tone = DialogueChoiceTone.Muted,
                        NextNodeId = "hub"
                    }
                }
            });

            // 7. Challenge Confirmation Node
            g.AddNode(new DialogueNode
            {
                Id = "challenge_confirm",
                Side = DialogueSpeakerSide.Right,
                SpeakerName = lord.name,
                SpeakerTitle = title,
                Faction = lord.faction,
                DynamicRelationTag = RelationTagFn,
                DynamicText = _ => $"「哦？阁下这是要与我{CampaignCatalog.FactionBanner(lord.faction)}军兵戎相见？刀剑无眼，你可想清楚了！」",
                Choices =
                {
                    new DialogueChoice
                    {
                        Id = "confirm_fight",
                        Badge = "开战",
                        Label = "正是如此，拔剑吧！",
                        DynamicSubtitle = ctx => $"我军 {ctx.State.player.troops.Total} vs 敌 {lord.troops.Total}",
                        Tone = DialogueChoiceTone.Danger,
                        OnSelect = ctx => ctx.OnEngageLord?.Invoke(lord),
                        IsCloseChoice = true
                    },
                    new DialogueChoice
                    {
                        Id = "cancel_fight",
                        Badge = "作罢",
                        Label = "方才戏言，切莫当真。",
                        Tone = DialogueChoiceTone.Muted,
                        NextNodeId = "hub"
                    }
                }
            });

            // 8. Generic Result Reply Node -> returns to hub cleanly
            g.AddNode(new DialogueNode
            {
                Id = "result_reply",
                Side = DialogueSpeakerSide.Right,
                SpeakerName = lord.name,
                SpeakerTitle = title,
                Faction = lord.faction,
                DynamicRelationTag = RelationTagFn,
                DynamicText = ctx => $"「{ctx.LastResponseLine}」",
                NextNodeId = "hub"
            });

            return g;
        }

        private static string BuildLordTitle(LordData lord, NobleProfile np)
        {
            string clan = np != null && !string.IsNullOrEmpty(np.ClanName) ? np.ClanName + " · " : "";
            return $"{clan}{NobleSystem.RankTitle(lord.rank)} · {NobleSystem.PersonalityName(lord.personality)} · {NobleSystem.SpecialtyName(lord.specialty)}";
        }

        private static string BuildHubGreeting(DialogueContext ctx, LordData lord, NobleProfile np)
        {
            int rel = NobleSystem.GetRelation(ctx.State, lord.id);
            string baseLine = NobleSystem.GreetingLine(lord.personality, rel);

            // First-meeting flavor referencing the player's opening story oath!
            if (ctx.Scratch.Remove("first_meet"))
            {
                string oathHook = "";
                if (ctx.HasFlag("story_oath_war"))
                    oathHook = "\n听说阁下起兵之初便立誓以铁骑荡平匪患，倒有几分豪气。";
                else if (ctx.HasFlag("story_oath_trade"))
                    oathHook = "\n听闻阁下初入四境便重商贾粮道，是个懂算计的明白人。";
                else if (ctx.HasFlag("story_oath_king"))
                    oathHook = "\n听闻阁下志在四境大业，野心不小啊——且看你有何本事。";

                string loreTail = np != null && !string.IsNullOrEmpty(np.Lore)
                    ? $"\n<color=#B4AA98>（{np.Lore}）</color>"
                    : "";
                return $"{baseLine}{oathHook}{loreTail}";
            }

            return baseLine;
        }

        private static string HostileOpeningLine(LordData lord, CampaignState state)
        {
            string playerFac = state != null && state.hasPledge ? CampaignCatalog.FactionBanner(state.pledge) : "敌军";
            return lord.personality switch
            {
                LordPersonality.Martial => $"「来的正好！{playerFac}的贼将，报上名来，我剑下不斩无名之辈！」",
                LordPersonality.Cunning => $"「真是冤家路窄。既然落入我阵势之中，阁下是打算束手就擒，还是白白送死？」",
                LordPersonality.Debauched => $"「哈哈哈！刚喝完一坛好酒就撞见{playerFac}的肥羊，弟兄们，抄家伙！」",
                LordPersonality.GoodNatured => $"「各为其主，实非我愿……但既然两军交锋，请恕{lord.name}军令难违！」",
                _ => $"「{playerFac}的杂碎也敢在我眼前晃悠？给我碾碎他们！」"
            };
        }

        private static string BuildTalkReply(LordData lord, string systemMsg)
        {
            string flavor = lord.personality switch
            {
                LordPersonality.Martial => "「痛快！能与懂兵法、敢冲锋的人深谈，比喝十碗酒还舒坦！」",
                LordPersonality.Cunning => "「阁下眼光独到。这乱世棋盘上，多一个聪明盟友总比多一个蠢对手强。」",
                LordPersonality.Debauched => "「哈哈，合我脾气！下回在主城设宴，阁下务必赏脸多饮几杯！」",
                LordPersonality.GoodNatured => "「战火连年，百姓流离，能遇上心怀仁义的同道实属难得。」",
                _ => "「哼……听你说话倒不像那些酸儒般磨叽，还算顺耳。」"
            };
            return $"{flavor}\n<color=#E8CA88>（{systemMsg}）</color>";
        }

        private static string BuildQuestPitchLine(LordData lord) => lord.personality switch
        {
            LordPersonality.Martial => "「眼下正好有桩见血的硬差事！若阁下能替我办妥，军资与声望绝不亏待！」",
            LordPersonality.Cunning => "「巧了，我手头正缺一位信得过、手脚利落的人替我跑一趟紧要差事。」",
            LordPersonality.Debauched => "「哈哈，有赏钱拿的好差事！替我把这桩烦心事摆平，咱们把酒言欢！」",
            LordPersonality.GoodNatured => "「周边百姓与防务正急需援手。若阁下肯施以援手，我必重谢！」",
            _ => "「我手下那群废物办不好差事！你若真有本事，就把这桩麻烦替我解决了！」"
        };

        private static string BuildRealmOverviewLine(CampaignState c, LordData lord)
        {
            int wei = 0, shu = 0, wu = 0, frost = 0;
            for (int i = 0; i < c.cities.Count; i++)
            {
                switch (c.cities[i].faction)
                {
                    case FactionId.Wei: wei++; break;
                    case FactionId.Shu: shu++; break;
                    case FactionId.Wu: wu++; break;
                    default: frost++; break;
                }
            }
            return $"如今四境版图：圣冠占 {wei} 城、曜石占 {shu} 城、绯岚占 {wu} 城、霜牙占 {frost} 城。"
                + $"眼下已至第 {c.day} 日，群雄各怀鬼胎，正是乱世建功立业之时。";
        }
    }
}
