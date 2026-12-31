using System;
using System.Collections.Generic;
using UnityEngine;

namespace RiverMarch.Campaign
{
    public sealed class CultureDef
    {
        public PlayerCulture Culture;
        public FactionId Faction;
        public string Name;
        public string Title;
        public string Lore;
        public string BonusSummary;
        public int StartInfantry;
        public int StartCavalry;
        public int StartArcher;
        public int OfficerFallbackIndex;
        public int[] BaseAttrBonus; // length 4: Might, Agility, Command, Intellect
        public HeroSkillKind SignatureSkill;
        public Color AccentColor;
    }

    public sealed class HeroPerkDef
    {
        public string Id;
        public HeroSkillKind Skill;
        public int Tier; // 0, 1, 2 -> unlocks at Skill Lv 4, 10, 18
        public int Slot; // 0 = A, 1 = B (mutually exclusive pair per tier)
        public string Name;
        public string Desc;
    }

    public struct HeroGrowthBonuses
    {
        public float MaxHpBonus;
        public float MeleeDamageMult;
        public float BowDamageMult;
        public float FootSpeedMult;
        public float HorseSpeedMult;
        public float ChargeDamageMult;
        public float StaminaRegenMult;
        public float DamageReduction;

        public int TroopCapacityBonus;
        public float WageReductionPct;      // 0..0.45
        public float FoodReductionPct;      // 0..0.40
        public float MapSpeedMult;          // >= 1.0
        public int CargoBonus;
        public float TradeEdgePct;          // 0..0.30
        public float LootGoldMult;          // >= 1.0
        public float RenownGainMult;        // >= 1.0
        public int DailyTrainingBonus;
        public int DeathRateReductionPct;   // percentage points subtracted from base 40%
        public float RansomBonusPct;        // e.g. 0.25 = +25%
        public int CaptureChanceBonusPct;   // e.g. +15%
        public int RestMoraleBonus;
        public float DefeatPenaltyMult;     // <= 1.0
    }

    /// <summary>
    /// Streamlined Bannerlord / Webband character progression system:
    /// - Hero Level & XP (each level grants +1 Attribute Point and +1 Focus Point)
    /// - 4 Core Attributes (Might, Agility, Command, Intellect)
    /// - 6 Use-to-Improve Skills with Bannerlord Focus Points (0..5)
    /// - 18 Two-Choice Perk Tiers (6 skills x 3 tiers x A/B = 36 perks) wired directly into battle & campaign rules.
    /// </summary>
    public static class HeroProgressionSystem
    {
        public const int MaxAttribute = 20;
        public const int MaxFocus = 5;
        public const int MaxSkillLevel = 60;
        public const int CreationAttributePoints = 6;
        public const int CreationFocusPoints = 4;
        public static readonly int[] PerkTierReqSkill = { 4, 10, 18 };

        public static readonly CultureDef[] Cultures =
        {
            new()
            {
                Culture = PlayerCulture.Crownhold,
                Faction = FactionId.Wei,
                Name = "圣冠骑士",
                Title = "圣冠王国 · 铁骑世家",
                Lore = "生于圣冠沃野的骑士领邦，世代精研重甲冲锋与贵族统军之道。",
                BonusSummary = "骑速 +10% · 骑乘冲撞 +15% · 全军日饷 -12% · 战后声望 +15%",
                StartInfantry = 5, StartCavalry = 8, StartArcher = 3,
                OfficerFallbackIndex = 0,
                BaseAttrBonus = new[] { 0, 1, 1, 0 },
                SignatureSkill = HeroSkillKind.Riding,
                AccentColor = new Color(0.84f, 0.68f, 0.32f, 1f)
            },
            new()
            {
                Culture = PlayerCulture.Obsidian,
                Faction = FactionId.Shu,
                Name = "曜石军团",
                Title = "曜石古帝国 · 军团法度",
                Lore = "承袭古帝国森严军律与营垒医制，步阵如山、兵员补给最稳。",
                BonusSummary = "主角生命 +25 · 带兵上限 +12 · 每日历练 +2 · 战场阵亡率 -5%",
                StartInfantry = 10, StartCavalry = 3, StartArcher = 3,
                OfficerFallbackIndex = 1,
                BaseAttrBonus = new[] { 1, 0, 1, 0 },
                SignatureSkill = HeroSkillKind.Leadership,
                AccentColor = new Color(0.42f, 0.68f, 0.88f, 1f)
            },
            new()
            {
                Culture = PlayerCulture.Crimsonvale,
                Faction = FactionId.Wu,
                Name = "绯岚幕府",
                Title = "绯岚枫谷 · 弓商世家",
                Lore = "擅以精准长弓制敌于百步之外，更精通东海港镇与商道贸易。",
                BonusSummary = "弓弩伤害 +12% · 步战移速 +8% · 贸易价差 +6% · 货舱载重 +12",
                StartInfantry = 6, StartCavalry = 2, StartArcher = 8,
                OfficerFallbackIndex = 2,
                BaseAttrBonus = new[] { 0, 1, 0, 1 },
                SignatureSkill = HeroSkillKind.Trade,
                AccentColor = new Color(0.86f, 0.42f, 0.42f, 1f)
            },
            new()
            {
                Culture = PlayerCulture.Frostfang,
                Faction = FactionId.Bandit,
                Name = "霜牙氏族",
                Title = "极北霜原 · 狼骑战帮",
                Lore = "长年征战苦寒荒原的猛士，行军疾如暴风、肉搏悍勇且善以战养战。",
                BonusSummary = "近战伤害 +10% · 大地图行速 +10% · 每日耗粮 -12% · 战后赏金 +20%",
                StartInfantry = 8, StartCavalry = 5, StartArcher = 3,
                OfficerFallbackIndex = 0,
                BaseAttrBonus = new[] { 2, 0, 0, 0 },
                SignatureSkill = HeroSkillKind.Melee,
                AccentColor = new Color(0.56f, 0.80f, 0.84f, 1f)
            }
        };

        public static CultureDef GetCulture(PlayerCulture culture)
        {
            int idx = Mathf.Clamp((int)culture, 0, Cultures.Length - 1);
            return Cultures[idx];
        }

        public static void ApplyCultureBonuses(PlayerCulture culture, ref HeroGrowthBonuses b)
        {
            switch (culture)
            {
                case PlayerCulture.Crownhold:
                    b.HorseSpeedMult += 0.10f;
                    b.ChargeDamageMult += 0.15f;
                    b.WageReductionPct += 0.12f;
                    b.RenownGainMult += 0.15f;
                    break;
                case PlayerCulture.Obsidian:
                    b.MaxHpBonus += 25f;
                    b.TroopCapacityBonus += 12;
                    b.DailyTrainingBonus += 2;
                    b.DeathRateReductionPct += 5;
                    break;
                case PlayerCulture.Crimsonvale:
                    b.BowDamageMult += 0.12f;
                    b.FootSpeedMult += 0.08f;
                    b.TradeEdgePct += 0.06f;
                    b.CargoBonus += 12;
                    break;
                case PlayerCulture.Frostfang:
                    b.MeleeDamageMult += 0.10f;
                    b.MapSpeedMult += 0.10f;
                    b.FoodReductionPct += 0.12f;
                    b.LootGoldMult += 0.20f;
                    break;
            }
        }

        public static void ApplyCreationBuild(CampaignState c, PlayerCulture culture, HeroCreationBuild build)
        {
            if (c == null) return;
            c.playerCulture = culture;
            CultureDef cd = GetCulture(culture);

            c.hero = new HeroProgression
            {
                initialized = true,
                level = 1,
                xp = 0,
                attributes = new[] { 5, 5, 5, 5 },
                skills = HeroProgression.CreateDefaultSkills(),
                perks = new List<string>()
            };

            // Culture base bonuses
            for (int a = 0; a < 4; a++)
                c.hero.attributes[a] = Mathf.Clamp(c.hero.attributes[a] + cd.BaseAttrBonus[a], 1, MaxAttribute);
            c.hero.skills[(int)cd.SignatureSkill].level = 3;
            c.hero.skills[(int)cd.SignatureSkill].focus = 1;

            if (build != null)
            {
                int usedAttr = 0;
                for (int a = 0; a < 4; a++)
                {
                    int add = build.ExtraAttributes != null && a < build.ExtraAttributes.Length
                        ? Mathf.Max(0, build.ExtraAttributes[a]) : 0;
                    int room = Math.Max(0, MaxAttribute - c.hero.attributes[a]);
                    int clamped = Math.Min(add, Math.Min(room, CreationAttributePoints - usedAttr));
                    c.hero.attributes[a] += clamped;
                    usedAttr += clamped;
                }
                c.hero.attributePoints = Math.Max(0, CreationAttributePoints - usedAttr);

                int usedFocus = 0;
                for (int s = 0; s < 6; s++)
                {
                    int add = build.ExtraFocus != null && s < build.ExtraFocus.Length
                        ? Mathf.Max(0, build.ExtraFocus[s]) : 0;
                    int room = Math.Max(0, MaxFocus - c.hero.skills[s].focus);
                    int clamped = Math.Min(add, Math.Min(room, CreationFocusPoints - usedFocus));
                    c.hero.skills[s].focus += clamped;
                    c.hero.skills[s].level = Mathf.Clamp(c.hero.skills[s].level + clamped * 2, 1, MaxSkillLevel);
                    usedFocus += clamped;
                }
                c.hero.focusPoints = Math.Max(0, CreationFocusPoints - usedFocus);
            }
            else
            {
                c.hero.attributePoints = CreationAttributePoints;
                c.hero.focusPoints = CreationFocusPoints;
            }
        }

        public static readonly HeroPerkDef[] Perks =
        {
            // -------- 近战兵器 (Melee) --------
            new() { Id = "melee_t1_a", Skill = HeroSkillKind.Melee, Tier = 0, Slot = 0, Name = "锋刃",     Desc = "近战伤害 +10%" },
            new() { Id = "melee_t1_b", Skill = HeroSkillKind.Melee, Tier = 0, Slot = 1, Name = "铁壁",     Desc = "主角生命 +25" },
            new() { Id = "melee_t2_a", Skill = HeroSkillKind.Melee, Tier = 1, Slot = 0, Name = "重击",     Desc = "近战伤害 +12%" },
            new() { Id = "melee_t2_b", Skill = HeroSkillKind.Melee, Tier = 1, Slot = 1, Name = "坚韧",     Desc = "主角生命 +35、体力回复 +20%" },
            new() { Id = "melee_t3_a", Skill = HeroSkillKind.Melee, Tier = 2, Slot = 0, Name = "无双战神", Desc = "近战伤害 +18%" },
            new() { Id = "melee_t3_b", Skill = HeroSkillKind.Melee, Tier = 2, Slot = 1, Name = "不动如山", Desc = "主角生命 +50、战损减伤 +12%" },

            // -------- 骑术机动 (Riding) --------
            new() { Id = "ride_t1_a",  Skill = HeroSkillKind.Riding, Tier = 0, Slot = 0, Name = "铁鞍",     Desc = "骑乘移速 +8%" },
            new() { Id = "ride_t1_b",  Skill = HeroSkillKind.Riding, Tier = 0, Slot = 1, Name = "疾步",     Desc = "步战移速 +8%" },
            new() { Id = "ride_t2_a",  Skill = HeroSkillKind.Riding, Tier = 1, Slot = 0, Name = "长枪冲锋", Desc = "骑乘冲撞 +25%" },
            new() { Id = "ride_t2_b",  Skill = HeroSkillKind.Riding, Tier = 1, Slot = 1, Name = "百步穿杨", Desc = "弓弩伤害 +18%" },
            new() { Id = "ride_t3_a",  Skill = HeroSkillKind.Riding, Tier = 2, Slot = 0, Name = "风暴铁骑", Desc = "骑速 +12%、冲撞 +25%" },
            new() { Id = "ride_t3_b",  Skill = HeroSkillKind.Riding, Tier = 2, Slot = 1, Name = "踏风游侠", Desc = "步速 +10%、体力回复 +25%" },

            // -------- 统御治军 (Leadership) --------
            new() { Id = "lead_t1_a",  Skill = HeroSkillKind.Leadership, Tier = 0, Slot = 0, Name = "大纛",     Desc = "带兵上限 +10" },
            new() { Id = "lead_t1_b",  Skill = HeroSkillKind.Leadership, Tier = 0, Slot = 1, Name = "节饷",     Desc = "全军日饷 -10%" },
            new() { Id = "lead_t2_a",  Skill = HeroSkillKind.Leadership, Tier = 1, Slot = 0, Name = "严明军纪", Desc = "每日全军历练 +2" },
            new() { Id = "lead_t2_b",  Skill = HeroSkillKind.Leadership, Tier = 1, Slot = 1, Name = "名震四方", Desc = "战后声望获取 +25%" },
            new() { Id = "lead_t3_a",  Skill = HeroSkillKind.Leadership, Tier = 2, Slot = 0, Name = "万人敌帅", Desc = "带兵上限 +20" },
            new() { Id = "lead_t3_b",  Skill = HeroSkillKind.Leadership, Tier = 2, Slot = 1, Name = "铁血老兵", Desc = "每日历练 +4、日饷 -10%" },

            // -------- 向导行军 (Pathfinding) --------
            new() { Id = "path_t1_a",  Skill = HeroSkillKind.Pathfinding, Tier = 0, Slot = 0, Name = "轻装急行", Desc = "大地图行速 +8%" },
            new() { Id = "path_t1_b",  Skill = HeroSkillKind.Pathfinding, Tier = 0, Slot = 1, Name = "省粮行军", Desc = "每日耗粮 -12%" },
            new() { Id = "path_t2_a",  Skill = HeroSkillKind.Pathfinding, Tier = 1, Slot = 0, Name = "识途老马", Desc = "大地图行速 +10%" },
            new() { Id = "path_t2_b",  Skill = HeroSkillKind.Pathfinding, Tier = 1, Slot = 1, Name = "就地筹粮", Desc = "每日耗粮 -15%" },
            new() { Id = "path_t3_a",  Skill = HeroSkillKind.Pathfinding, Tier = 2, Slot = 0, Name = "奔袭如风", Desc = "大地图行速 +14%" },
            new() { Id = "path_t3_b",  Skill = HeroSkillKind.Pathfinding, Tier = 2, Slot = 1, Name = "千里转进", Desc = "战败损金减半、耗粮 -10%" },

            // -------- 商贾货殖 (Trade) --------
            new() { Id = "trade_t1_a", Skill = HeroSkillKind.Trade, Tier = 0, Slot = 0, Name = "精明议价", Desc = "买卖价差优势 +5%" },
            new() { Id = "trade_t1_b", Skill = HeroSkillKind.Trade, Tier = 0, Slot = 1, Name = "劫掠能手", Desc = "战后军资赏金 +15%" },
            new() { Id = "trade_t2_a", Skill = HeroSkillKind.Trade, Tier = 1, Slot = 0, Name = "商队扩仓", Desc = "货舱载重 +16" },
            new() { Id = "trade_t2_b", Skill = HeroSkillKind.Trade, Tier = 1, Slot = 1, Name = "大肆搜刮", Desc = "战后军资赏金 +20%" },
            new() { Id = "trade_t3_a", Skill = HeroSkillKind.Trade, Tier = 2, Slot = 0, Name = "货通天下", Desc = "价差优势 +8%、载重 +16" },
            new() { Id = "trade_t3_b", Skill = HeroSkillKind.Trade, Tier = 2, Slot = 1, Name = "战利霸主", Desc = "战后军资 +25%、声望 +15%" },

            // -------- 战地医术 (Medicine) --------
            new() { Id = "med_t1_a",   Skill = HeroSkillKind.Medicine, Tier = 0, Slot = 0, Name = "战地包扎", Desc = "战场阵亡率 -5%" },
            new() { Id = "med_t1_b",   Skill = HeroSkillKind.Medicine, Tier = 0, Slot = 1, Name = "生龙活虎", Desc = "主角生命 +20" },
            new() { Id = "med_t2_a",   Skill = HeroSkillKind.Medicine, Tier = 1, Slot = 0, Name = "名医圣手", Desc = "战场阵亡率 -8%" },
            new() { Id = "med_t2_b",   Skill = HeroSkillKind.Medicine, Tier = 1, Slot = 1, Name = "铁腕狱长", Desc = "俘虏赎金 +25%、捕获率 +15%" },
            new() { Id = "med_t3_a",   Skill = HeroSkillKind.Medicine, Tier = 2, Slot = 0, Name = "起死回生", Desc = "阵亡率 -10%、休整士气 +6" },
            new() { Id = "med_t3_b",   Skill = HeroSkillKind.Medicine, Tier = 2, Slot = 1, Name = "乱世枭雄", Desc = "俘虏赎金 +35%、带兵上限 +10" },
        };

        private static readonly Dictionary<string, HeroPerkDef> PerkById = BuildPerkMap();

        private static Dictionary<string, HeroPerkDef> BuildPerkMap()
        {
            var map = new Dictionary<string, HeroPerkDef>(Perks.Length, StringComparer.Ordinal);
            for (int i = 0; i < Perks.Length; i++) map[Perks[i].Id] = Perks[i];
            return map;
        }

        public static HeroPerkDef FindPerk(string id) =>
            !string.IsNullOrEmpty(id) && PerkById.TryGetValue(id, out var p) ? p : null;

        public static string AttributeName(HeroAttributeKind a) => a switch
        {
            HeroAttributeKind.Might => "武力",
            HeroAttributeKind.Agility => "身法",
            HeroAttributeKind.Command => "统御",
            _ => "智略"
        };

        public static string AttributeDesc(HeroAttributeKind a) => a switch
        {
            HeroAttributeKind.Might => "每点 +8 主角生命、+3% 近战伤害",
            HeroAttributeKind.Agility => "每点 +2% 步/骑移速、弓弩与冲锋",
            HeroAttributeKind.Command => "每点 +3 带兵上限",
            _ => "每点 +4% 全技能成长速度与营务效率"
        };

        public static string SkillName(HeroSkillKind s) => s switch
        {
            HeroSkillKind.Melee => "近战兵器",
            HeroSkillKind.Riding => "骑术机动",
            HeroSkillKind.Leadership => "统御治军",
            HeroSkillKind.Pathfinding => "向导行军",
            HeroSkillKind.Trade => "商贾货殖",
            _ => "战地医术"
        };

        public static string SkillSourceHint(HeroSkillKind s) => s switch
        {
            HeroSkillKind.Melee => "战斗杀敌与野战攻城提升",
            HeroSkillKind.Riding => "骑乘冲锋与大地图奔袭提升",
            HeroSkillKind.Leadership => "带兵日行、胜仗与完成委托提升",
            HeroSkillKind.Pathfinding => "大地图行军与探路提升",
            HeroSkillKind.Trade => "西市买卖与交付商路货契提升",
            _ => "战后救治伤兵与城内休整提升"
        };

        public static int HeroXpForNextLevel(int level) => 100 + Math.Max(0, level - 1) * 65;

        public static int SkillXpForNextLevel(int skillLevel) => 35 + Math.Max(0, skillLevel - 1) * 22;

        public static int SkillSoftCap(int focus) => 10 + Mathf.Clamp(focus, 0, MaxFocus) * 10;

        public static float LearningRate(HeroProgression h, HeroSkillKind skill)
        {
            if (h == null) return 1f;
            h.Ensure();
            var entry = h.skills[(int)skill];
            int intel = h.attributes[(int)HeroAttributeKind.Intellect];
            float mult = 1f + entry.focus * 0.45f + Math.Max(0, intel - 5) * 0.04f;
            if (entry.level >= SkillSoftCap(entry.focus)) mult *= 0.25f; // Bannerlord soft-cap slowdown
            return mult;
        }

        public static void Ensure(CampaignState c, int officerIndex = -1)
        {
            if (c == null) return;
            c.hero ??= new HeroProgression();
            c.hero.Ensure();
            if (c.hero.initialized) return;

            c.hero.initialized = true;
            c.hero.level = 1;
            c.hero.xp = 0;
            c.hero.attributePoints = 3;
            c.hero.focusPoints = 2;
            c.hero.attributes = new[] { 5, 5, 5, 5 };

            // Thematic starting profile matching selected officer background (Webband-style origin bonus)
            int idx = officerIndex >= 0 ? officerIndex : Math.Max(0, Array.FindIndex(CampaignCatalog.Officers, o => o.Army == c.player?.name));
            switch (idx % 3)
            {
                case 0: // 偏骑射/轻骑出身
                    c.hero.attributes[(int)HeroAttributeKind.Agility] += 2;
                    c.hero.skills[(int)HeroSkillKind.Riding].level = 3;
                    c.hero.skills[(int)HeroSkillKind.Riding].focus = 1;
                    break;
                case 1: // 偏步战重甲出身
                    c.hero.attributes[(int)HeroAttributeKind.Might] += 2;
                    c.hero.skills[(int)HeroSkillKind.Melee].level = 3;
                    c.hero.skills[(int)HeroSkillKind.Melee].focus = 1;
                    break;
                default: // 偏统御谋略出身
                    c.hero.attributes[(int)HeroAttributeKind.Command] += 1;
                    c.hero.attributes[(int)HeroAttributeKind.Intellect] += 1;
                    c.hero.skills[(int)HeroSkillKind.Leadership].level = 3;
                    c.hero.skills[(int)HeroSkillKind.Leadership].focus = 1;
                    break;
            }
        }

        // -------------------- Point Allocation & Perks --------------------

        public static string AllocateAttribute(CampaignState c, HeroAttributeKind attr)
        {
            if (c == null) return "";
            Ensure(c);
            var h = c.hero;
            if (h.attributePoints <= 0) return "暂无可用属性点（主角升级可获得）。";
            int idx = (int)attr;
            if (h.attributes[idx] >= MaxAttribute) return $"{AttributeName(attr)}已达上限 {MaxAttribute}。";
            h.attributes[idx]++;
            h.attributePoints--;
            return $"{AttributeName(attr)}提升至 {h.attributes[idx]}！";
        }

        public static string AllocateFocus(CampaignState c, HeroSkillKind skill)
        {
            if (c == null) return "";
            Ensure(c);
            var h = c.hero;
            if (h.focusPoints <= 0) return "暂无可用专精点（主角升级可获得）。";
            var entry = h.skills[(int)skill];
            if (entry.focus >= MaxFocus) return $"{SkillName(skill)}专精已满（{MaxFocus}/{MaxFocus}）。";
            entry.focus++;
            h.focusPoints--;
            return $"【{SkillName(skill)}】专精 +1（学习倍率 ×{LearningRate(h, skill):F2}，软上限 {SkillSoftCap(entry.focus)} 级）！";
        }

        public static bool HasPerk(CampaignState c, string perkId)
        {
            if (c?.hero?.perks == null || string.IsNullOrEmpty(perkId)) return false;
            return c.hero.perks.Contains(perkId);
        }

        public static HeroPerkDef GetChosenPerkForTier(CampaignState c, HeroSkillKind skill, int tier)
        {
            if (c?.hero?.perks == null) return null;
            for (int i = 0; i < Perks.Length; i++)
            {
                var p = Perks[i];
                if (p.Skill == skill && p.Tier == tier && c.hero.perks.Contains(p.Id)) return p;
            }
            return null;
        }

        public static (HeroPerkDef a, HeroPerkDef b) GetTierPair(HeroSkillKind skill, int tier)
        {
            HeroPerkDef a = null, b = null;
            for (int i = 0; i < Perks.Length; i++)
            {
                var p = Perks[i];
                if (p.Skill != skill || p.Tier != tier) continue;
                if (p.Slot == 0) a = p;
                else b = p;
            }
            return (a, b);
        }

        public static bool CanClaimTier(CampaignState c, HeroSkillKind skill, int tier)
        {
            if (c == null || tier < 0 || tier >= PerkTierReqSkill.Length) return false;
            Ensure(c);
            if (GetChosenPerkForTier(c, skill, tier) != null) return false;
            return c.hero.skills[(int)skill].level >= PerkTierReqSkill[tier];
        }

        public static string ChoosePerk(CampaignState c, string perkId)
        {
            if (c == null) return "";
            Ensure(c);
            var perk = FindPerk(perkId);
            if (perk == null) return "未找到该专长。";
            int req = PerkTierReqSkill[perk.Tier];
            int curLv = c.hero.skills[(int)perk.Skill].level;
            if (curLv < req) return $"需要【{SkillName(perk.Skill)}】达到 {req} 级（当前 {curLv} 级）。";
            var existing = GetChosenPerkForTier(c, perk.Skill, perk.Tier);
            if (existing != null) return $"该阶专长已选择【{existing.Name}】，不可重复选择。";
            c.hero.perks.Add(perk.Id);
            return $"习得专长【{perk.Name}】：{perk.Desc}！";
        }

        public static int CountPendingActions(CampaignState c)
        {
            if (c == null) return 0;
            Ensure(c);
            int n = c.hero.attributePoints + c.hero.focusPoints;
            for (int s = 0; s < 6; s++)
                for (int t = 0; t < PerkTierReqSkill.Length; t++)
                    if (CanClaimTier(c, (HeroSkillKind)s, t)) n++;
            return n;
        }

        // -------------------- XP & Level-Up Engine --------------------

        public static int GainHeroXp(CampaignState c, int amount, List<string> notices = null)
        {
            if (c == null || amount <= 0) return 0;
            Ensure(c);
            var h = c.hero;
            h.xp += amount;
            int gainedLevels = 0;
            while (h.xp >= HeroXpForNextLevel(h.level))
            {
                h.xp -= HeroXpForNextLevel(h.level);
                h.level++;
                h.attributePoints++;
                h.focusPoints++;
                gainedLevels++;
            }
            if (gainedLevels > 0)
            {
                string msg = $"主角升级至 Lv.{h.level}！获得属性点 +{gainedLevels}、专精点 +{gainedLevels}。";
                notices?.Add(msg);
                CampaignRules.AddNews(c, $"{c.player.name}主将历练突破，升至 Lv.{h.level}！");
            }
            return gainedLevels;
        }

        public static int GainSkillXp(CampaignState c, HeroSkillKind skill, int baseXp, List<string> notices = null)
        {
            if (c == null || baseXp <= 0) return 0;
            Ensure(c);
            var h = c.hero;
            var entry = h.skills[(int)skill];
            if (entry.level >= MaxSkillLevel) return 0;

            float mult = LearningRate(h, skill);
            int actual = Math.Max(1, Mathf.RoundToInt(baseXp * mult));
            entry.xp += actual;

            int levelsUp = 0;
            while (entry.level < MaxSkillLevel && entry.xp >= SkillXpForNextLevel(entry.level))
            {
                entry.xp -= SkillXpForNextLevel(entry.level);
                entry.level++;
                levelsUp++;
            }

            if (levelsUp > 0)
            {
                string perkHint = "";
                for (int t = 0; t < PerkTierReqSkill.Length; t++)
                {
                    if (CanClaimTier(c, skill, t)) { perkHint = "（已解锁新专长二选一！）"; break; }
                }
                notices?.Add($"【{SkillName(skill)}】提升至 {entry.level} 级{perkHint}");
            }

            // Skill practice also feeds overall Hero Level XP (Bannerlord-style)
            int heroXp = Math.Max(1, Mathf.RoundToInt(actual * 0.25f));
            GainHeroXp(c, heroXp, notices);
            return levelsUp;
        }

        // -------------------- Unified Bonus Computation --------------------

        public static HeroGrowthBonuses ComputeBonuses(CampaignState c)
        {
            var b = new HeroGrowthBonuses
            {
                MeleeDamageMult = 1f,
                BowDamageMult = 1f,
                FootSpeedMult = 1f,
                HorseSpeedMult = 1f,
                ChargeDamageMult = 1f,
                StaminaRegenMult = 1f,
                DamageReduction = 0f,
                MapSpeedMult = 1f,
                LootGoldMult = 1f,
                RenownGainMult = 1f,
                DefeatPenaltyMult = 1f
            };
            if (c == null) return b;
            Ensure(c);
            var h = c.hero;

            int might = h.attributes[(int)HeroAttributeKind.Might];
            int agi = h.attributes[(int)HeroAttributeKind.Agility];
            int cmd = h.attributes[(int)HeroAttributeKind.Command];
            int intel = h.attributes[(int)HeroAttributeKind.Intellect];

            int lvMelee = h.skills[(int)HeroSkillKind.Melee].level;
            int lvRide = h.skills[(int)HeroSkillKind.Riding].level;
            int lvLead = h.skills[(int)HeroSkillKind.Leadership].level;
            int lvPath = h.skills[(int)HeroSkillKind.Pathfinding].level;
            int lvTrade = h.skills[(int)HeroSkillKind.Trade].level;
            int lvMed = h.skills[(int)HeroSkillKind.Medicine].level;

            // Base attribute + skill passive scaling (deltas above starting baseline 5 / 1)
            b.MaxHpBonus += Math.Max(0, might - 5) * 8f + (h.level - 1) * 4f;
            b.MeleeDamageMult += Math.Max(0, might - 5) * 0.03f + (lvMelee - 1) * 0.015f;
            b.BowDamageMult += Math.Max(0, agi - 5) * 0.02f + (lvRide - 1) * 0.012f;
            b.FootSpeedMult += Math.Max(0, agi - 5) * 0.015f + (lvRide - 1) * 0.006f;
            b.HorseSpeedMult += Math.Max(0, agi - 5) * 0.02f + (lvRide - 1) * 0.015f;
            b.ChargeDamageMult += Math.Max(0, agi - 5) * 0.02f + (lvRide - 1) * 0.02f;

            b.TroopCapacityBonus += Math.Max(0, cmd - 5) * 3 + (lvLead - 1) * 2;
            b.WageReductionPct += Math.Min(0.25f, (lvLead - 1) * 0.01f);
            b.MapSpeedMult += (lvPath - 1) * 0.015f + Math.Max(0, intel - 5) * 0.005f;
            b.TradeEdgePct += Math.Min(0.18f, (lvTrade - 1) * 0.008f + Math.Max(0, intel - 5) * 0.004f);
            b.DeathRateReductionPct += Math.Min(15, (lvMed - 1) / 2 + Math.Max(0, intel - 5) / 3);

            // Apply chosen perks
            if (h.perks != null)
            {
                for (int i = 0; i < h.perks.Count; i++)
                {
                    switch (h.perks[i])
                    {
                        case "melee_t1_a": b.MeleeDamageMult += 0.10f; break;
                        case "melee_t1_b": b.MaxHpBonus += 25f; break;
                        case "melee_t2_a": b.MeleeDamageMult += 0.12f; break;
                        case "melee_t2_b": b.MaxHpBonus += 35f; b.StaminaRegenMult += 0.20f; break;
                        case "melee_t3_a": b.MeleeDamageMult += 0.18f; break;
                        case "melee_t3_b": b.MaxHpBonus += 50f; b.DamageReduction += 0.12f; break;

                        case "ride_t1_a":  b.HorseSpeedMult += 0.08f; break;
                        case "ride_t1_b":  b.FootSpeedMult += 0.08f; break;
                        case "ride_t2_a":  b.ChargeDamageMult += 0.25f; break;
                        case "ride_t2_b":  b.BowDamageMult += 0.18f; break;
                        case "ride_t3_a":  b.HorseSpeedMult += 0.12f; b.ChargeDamageMult += 0.25f; break;
                        case "ride_t3_b":  b.FootSpeedMult += 0.10f; b.StaminaRegenMult += 0.25f; break;

                        case "lead_t1_a":  b.TroopCapacityBonus += 10; break;
                        case "lead_t1_b":  b.WageReductionPct += 0.10f; break;
                        case "lead_t2_a":  b.DailyTrainingBonus += 2; break;
                        case "lead_t2_b":  b.RenownGainMult += 0.25f; break;
                        case "lead_t3_a":  b.TroopCapacityBonus += 20; break;
                        case "lead_t3_b":  b.DailyTrainingBonus += 4; b.WageReductionPct += 0.10f; break;

                        case "path_t1_a":  b.MapSpeedMult += 0.08f; break;
                        case "path_t1_b":  b.FoodReductionPct += 0.12f; break;
                        case "path_t2_a":  b.MapSpeedMult += 0.10f; break;
                        case "path_t2_b":  b.FoodReductionPct += 0.15f; break;
                        case "path_t3_a":  b.MapSpeedMult += 0.14f; break;
                        case "path_t3_b":  b.DefeatPenaltyMult *= 0.50f; b.FoodReductionPct += 0.10f; break;

                        case "trade_t1_a": b.TradeEdgePct += 0.05f; break;
                        case "trade_t1_b": b.LootGoldMult += 0.15f; break;
                        case "trade_t2_a": b.CargoBonus += 16; break;
                        case "trade_t2_b": b.LootGoldMult += 0.20f; break;
                        case "trade_t3_a": b.TradeEdgePct += 0.08f; b.CargoBonus += 16; break;
                        case "trade_t3_b": b.LootGoldMult += 0.25f; b.RenownGainMult += 0.15f; break;

                        case "med_t1_a":   b.DeathRateReductionPct += 5; break;
                        case "med_t1_b":   b.MaxHpBonus += 20f; break;
                        case "med_t2_a":   b.DeathRateReductionPct += 8; break;
                        case "med_t2_b":   b.RansomBonusPct += 0.25f; b.CaptureChanceBonusPct += 15; break;
                        case "med_t3_a":   b.DeathRateReductionPct += 10; b.RestMoraleBonus += 6; break;
                        case "med_t3_b":   b.RansomBonusPct += 0.35f; b.TroopCapacityBonus += 10; break;
                    }
                }
            }

            // Apply chosen culture bonuses (Crownhold / Obsidian / Crimsonvale / Frostfang)
            ApplyCultureBonuses(c.playerCulture, ref b);

            b.WageReductionPct = Mathf.Clamp(b.WageReductionPct, 0f, 0.45f);
            b.FoodReductionPct = Mathf.Clamp(b.FoodReductionPct, 0f, 0.40f);
            b.TradeEdgePct = Mathf.Clamp(b.TradeEdgePct, 0f, 0.30f);
            b.DamageReduction = Mathf.Clamp(b.DamageReduction, 0f, 0.40f);
            b.DeathRateReductionPct = Mathf.Clamp(b.DeathRateReductionPct, 0, 28);
            return b;
        }
    }
}
