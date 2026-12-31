using System.Collections.Generic;
using RiverMarch.Battle;
using RiverMarch.Campaign;

namespace RiverMarch.Dialogue
{
    /// <summary>
    /// Central story & narrative dialogue catalog.
    /// Ships the culture-aware Opening Prologue ("裂土初章") verifying the full story pipeline
    /// (narrator -> guide lord 3D bust -> protagonist response -> persistent storyFlags & bonus),
    /// plus ValidateAllStaticGraphs() for EditMode CI verification.
    /// </summary>
    public static class StoryDialogueCatalog
    {
        public const string FlagPrologueDone = "story_prologue_done";
        public const string FlagOathWar = "story_oath_war";
        public const string FlagOathTrade = "story_oath_trade";
        public const string FlagOathKing = "story_oath_king";

        public static DialogueGraph BuildOpeningPrologue(CampaignState state)
        {
            PlayerCulture culture = state != null ? state.playerCulture : PlayerCulture.Crownhold;
            CultureDef cd = HeroProgressionSystem.GetCulture(culture);

            // Pick an iconic mentor/guide lord from the player's chosen culture so the right portrait is a real 3D noble!
            string guideLordId = culture switch
            {
                PlayerCulture.Crownhold => "lord_roland",
                PlayerCulture.Obsidian => "lord_marcus",
                PlayerCulture.Crimsonvale => "lord_harukaze",
                _ => "lord_freya"
            };
            NobleProfile guideProf = NobleSystem.FindProfile(guideLordId) ?? NobleSystem.Profiles[0];
            LordData guideStub = new()
            {
                id = guideProf.Id,
                name = guideProf.Name,
                faction = guideProf.Faction,
                rank = guideProf.Rank,
                personality = guideProf.Personality,
                specialty = guideProf.Specialty,
                appearanceSeed = guideProf.AppearanceSeed,
                isFemale = guideProf.IsFemale
            };
            ModularHeroRecipe guideRecipe = NobleAppearanceFactory.BuildLordRecipe(guideStub);
            guideRecipe.heroName = guideProf.Name;

            string heroName = ModularHeroRecipe.Load().heroName;
            if (string.IsNullOrWhiteSpace(heroName))
                heroName = state?.player?.name ?? "无名先锋";

            var g = new DialogueGraph
            {
                GraphId = "story_opening_prologue",
                StartNodeId = "intro_1",
                AllowManualClose = false,
                DefaultRightPortraitKey = guideProf.Id,
                DefaultRightPortraitRecipe = guideRecipe,
                DefaultRightFaction = guideProf.Faction
            };

            g.AddNode(new DialogueNode
            {
                Id = "intro_1",
                Side = DialogueSpeakerSide.Narrator,
                SpeakerName = "裂土封王",
                SpeakerTitle = "四境烽烟",
                Text = "旧王座倾颓十三年，四境分崩——<b>圣冠</b>铁骑、<b>曜石</b>军团、<b>绯岚</b>长弓、<b>霜牙</b>战斧各据一方。官道匪患四起，城头战鼓不息。",
                NextNodeId = "intro_2"
            });

            g.AddNode(new DialogueNode
            {
                Id = "intro_2",
                Side = DialogueSpeakerSide.Right,
                SpeakerName = guideProf.Name,
                SpeakerTitle = $"{guideProf.ClanName} · {NobleSystem.RankTitle(guideProf.Rank)}",
                Faction = guideProf.Faction,
                Text = $"「{heroName}，部众既已点齐，便是出山之时。你出身<b>{cd.Name}</b>，自有家学渊源。乱世无常，诸侯都在等一把新刃——只是不知这把刃，替谁而挥。」",
                NextNodeId = "intro_3"
            });

            g.AddNode(new DialogueNode
            {
                Id = "intro_3",
                Side = DialogueSpeakerSide.Left,
                SpeakerName = heroName,
                SpeakerTitle = $"{cd.Name}",
                Text = "「天下无主，正是立功之秋。弟兄们提头相随，当先从何处立身？」",
                Choices =
                {
                    new DialogueChoice
                    {
                        Id = "oath_war",
                        Badge = "尚武",
                        Label = "「以刀兵开道——先剿匪患，沙场立威！」",
                        Subtitle = "士气 +5 · 声望 +3",
                        Tone = DialogueChoiceTone.Danger,
                        OnSelect = ctx =>
                        {
                            ctx.SetFlag(FlagPrologueDone);
                            ctx.SetFlag(FlagOathWar);
                            if (ctx.State != null)
                            {
                                ctx.State.player.morale = UnityEngine.Mathf.Min(100, ctx.State.player.morale + 5);
                                ctx.State.renown += 3;
                                NobleSystem.AddRelation(ctx.State, guideProf.Id, 6, rippleClan: false);
                                CampaignRules.AddNews(ctx.State, $"{heroName}誓师剿匪，军心大振。");
                            }
                        },
                        NextNodeId = "epilogue_war"
                    },
                    new DialogueChoice
                    {
                        Id = "oath_trade",
                        Badge = "筹谋",
                        Label = "「兵马未动，粮草先行——先通商积财、结交诸将。」",
                        Subtitle = "军资 +120",
                        Tone = DialogueChoiceTone.Gold,
                        OnSelect = ctx =>
                        {
                            ctx.SetFlag(FlagPrologueDone);
                            ctx.SetFlag(FlagOathTrade);
                            if (ctx.State != null)
                            {
                                ctx.State.player.gold += 120;
                                NobleSystem.AddRelation(ctx.State, guideProf.Id, 6, rippleClan: false);
                                CampaignRules.AddNews(ctx.State, $"{heroName}通商筹饷，广结豪杰。");
                            }
                        },
                        NextNodeId = "epilogue_trade"
                    },
                    new DialogueChoice
                    {
                        Id = "oath_king",
                        Badge = "封王",
                        Label = "「四境既裂，终须一统——我要裂土称王！」",
                        Subtitle = "声望 +5",
                        Tone = DialogueChoiceTone.Positive,
                        OnSelect = ctx =>
                        {
                            ctx.SetFlag(FlagPrologueDone);
                            ctx.SetFlag(FlagOathKing);
                            if (ctx.State != null)
                            {
                                ctx.State.renown += 5;
                                NobleSystem.AddRelation(ctx.State, guideProf.Id, 4, rippleClan: false);
                                CampaignRules.AddNews(ctx.State, $"{heroName}立誓裂土封王，风声传遍四境。");
                            }
                        },
                        NextNodeId = "epilogue_king"
                    }
                }
            });

            g.AddNode(new DialogueNode
            {
                Id = "epilogue_war",
                Side = DialogueSpeakerSide.Right,
                SpeakerName = guideProf.Name,
                SpeakerTitle = $"{guideProf.ClanName} · {NobleSystem.RankTitle(guideProf.Rank)}",
                Faction = guideProf.Faction,
                Text = "「好胆气！荒原与林莽间流寇猖獗，拿他们的首级作投名状，比千言万语管用。去吧，望沙场之上再闻君名！」",
                NextNodeId = "end"
            });

            g.AddNode(new DialogueNode
            {
                Id = "epilogue_trade",
                Side = DialogueSpeakerSide.Right,
                SpeakerName = guideProf.Name,
                SpeakerTitle = $"{guideProf.ClanName} · {NobleSystem.RankTitle(guideProf.Rank)}",
                Faction = guideProf.Faction,
                Text = "「稳重。这一百二十军资权作盘缠，四境商道物价悬殊，城郭之间大有可为。莫负今日之志！」",
                NextNodeId = "end"
            });

            g.AddNode(new DialogueNode
            {
                Id = "epilogue_king",
                Side = DialogueSpeakerSide.Right,
                SpeakerName = guideProf.Name,
                SpeakerTitle = $"{guideProf.ClanName} · {NobleSystem.RankTitle(guideProf.Rank)}",
                Faction = guideProf.Faction,
                Text = "「好大的口气！不过王侯宁有种乎——待你旌旗压城、裂土称孤那一日，我倒要亲眼瞧瞧！」",
                NextNodeId = "end"
            });

            g.AddNode(new DialogueNode { Id = "end", IsEnd = true });
            return g;
        }

        /// <summary>
        /// Validates all built-in story & lord dialogue graphs (used by EditMode tests to guarantee zero dead ends).
        /// </summary>
        public static List<string> ValidateAllBuiltInGraphs(CampaignState sampleState)
        {
            var allProblems = new List<string>();
            if (sampleState == null) return allProblems;

            allProblems.AddRange(BuildOpeningPrologue(sampleState).Validate());

            if (sampleState.officers != null && sampleState.officers.Count > 0)
            {
                // Validate neutral/friendly lord graph
                sampleState.hasPledge = false;
                allProblems.AddRange(LordDialogueFactory.BuildForLord(sampleState, sampleState.officers[0], true).Validate());

                // Validate hostile parley graph
                sampleState.hasPledge = true;
                sampleState.pledge = sampleState.officers[0].faction == FactionId.Wei ? FactionId.Shu : FactionId.Wei;
                allProblems.AddRange(LordDialogueFactory.BuildForLord(sampleState, sampleState.officers[0], false).Validate());
                sampleState.hasPledge = false;
            }

            // Validate clan party graph
            var dummyClanParty = new LordData
            {
                id = "clan_test",
                name = "测试分队",
                isPlayerClanParty = true,
                leaderCompanionId = "comp_ferhat",
                troops = Roster.Create(5, 2, 2)
            };
            allProblems.AddRange(LordDialogueFactory.BuildForLord(sampleState, dummyClanParty, false).Validate());

            return allProblems;
        }
    }
}
