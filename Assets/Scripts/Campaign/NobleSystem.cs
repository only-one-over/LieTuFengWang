using System;
using System.Collections.Generic;
using UnityEngine;

namespace RiverMarch.Campaign
{
    public sealed class NobleProfile
    {
        public string Id;
        public string Name;
        public string ClanName;
        public FactionId Faction;
        public LordRank Rank;
        public LordPersonality Personality;
        public LordSpecialty Specialty;
        public string HomeCityId;
        public int Command;
        public int War;
        public int Intellect;
        public int AppearanceSeed;
        public bool IsFemale;
        public string Lore;
    }

    public sealed class CompanionDef
    {
        public string Id;
        public string Name;
        public string HomeCityId;
        public int Cost;
        public CompanionSkill Skill;
        public Branch Branch;
        public int Level;
        public bool IsFemale;
        public int AppearanceSeed;
        public string Lore;
        public string SkillSummary;
        public string[] DislikesIds;
    }

    /// <summary>
    /// Full Bannerlord / Webband-inspired noble, companion, quest, captivity, and smart world-map AI system.
    /// Aligned to RiverMarch's 4 factions (圣冠 / 曜石 / 绯岚 / 霜牙) and 32 settlements.
    /// </summary>
    public static class NobleSystem
    {
        public const int MaxActiveQuests = 3;

        public static readonly NobleProfile[] Profiles =
        {
            // -------- 圣冠王国 (Wei · 9位领主 · 4大贵族家族) --------
            new() { Id = "lord_arthurian", Name = "圣冠王·亚瑟兰",   ClanName = "圣冠王室", Faction = FactionId.Wei, Rank = LordRank.King,   Personality = LordPersonality.Debauched,   Specialty = LordSpecialty.Cavalry,  HomeCityId = "crownhold",  Command = 96, War = 89, Intellect = 82, AppearanceSeed = 101, Lore = "圣冠平原的世袭君主，酷爱盛大宴会与骑士比武，身披重金板甲御驾亲征。" },
            new() { Id = "lord_gareth",    Name = "铁卫宰相·加雷斯", ClanName = "铁卫公爵家", Faction = FactionId.Wei, Rank = LordRank.Vizier, Personality = LordPersonality.Cunning,     Specialty = LordSpecialty.Infantry, HomeCityId = "ironhaven",  Command = 89, War = 84, Intellect = 91, AppearanceSeed = 102, Lore = "执掌铁卫港商税与军需，精于算计与外交纵横，从不打没有把握的仗。" },
            new() { Id = "lord_roland",    Name = "圣冠大骑士·罗兰", ClanName = "断桥骑士团", Faction = FactionId.Wei, Rank = LordRank.Vizier, Personality = LordPersonality.Martial,     Specialty = LordSpecialty.Cavalry,  HomeCityId = "bridgekeep", Command = 92, War = 93, Intellect = 76, AppearanceSeed = 103, Lore = "镇守断桥要塞的先锋名将，常说「和平不过是两场大战之间的喘息」。" },
            new() { Id = "lord_theodore",  Name = "琥珀男爵·狄奥多", ClanName = "琥珀领主家", Faction = FactionId.Wei, Rank = LordRank.Lord,   Personality = LordPersonality.GoodNatured, Specialty = LordSpecialty.Infantry, HomeCityId = "amberwall",  Command = 84, War = 80, Intellect = 83, AppearanceSeed = 104, Lore = "待兵卒与农夫宽厚仁慈，守卫南境琥珀防线多年深受百姓敬重。" },
            new() { Id = "lord_sebastian", Name = "日冕骑士·塞巴斯", ClanName = "圣冠王室", Faction = FactionId.Wei, Rank = LordRank.Lord,   Personality = LordPersonality.Quarrelsome, Specialty = LordSpecialty.Cavalry,  HomeCityId = "sunspire",   Command = 85, War = 90, Intellect = 71, AppearanceSeed = 105, Lore = "脾气暴烈、一言不合便拔剑相向，却从未在马上枪术对决中落败。" },
            new() { Id = "lord_eleanor",   Name = "金麦女爵·埃莉诺", ClanName = "铁卫公爵家", Faction = FactionId.Wei, Rank = LordRank.Lord,   Personality = LordPersonality.GoodNatured, Specialty = LordSpecialty.Balanced, HomeCityId = "wheatvale",  Command = 83, War = 78, Intellect = 87, AppearanceSeed = 106, IsFemale = true, Lore = "掌管王都粮仓金麦村的女爵，以严整辎重与轻骑护粮闻名。" },
            new() { Id = "lord_godfrey",   Name = "磨溪枪骑·戈弗雷", ClanName = "断桥骑士团", Faction = FactionId.Wei, Rank = LordRank.Lord,   Personality = LordPersonality.Martial,     Specialty = LordSpecialty.Cavalry,  HomeCityId = "millbrook",  Command = 82, War = 88, Intellect = 72, AppearanceSeed = 107, Lore = "冲锋时总一马当先的青年骑士，立誓在战场上赢得封地爵位。" },
            new() { Id = "lord_aldric",    Name = "橡憩堡主·奥德里克", ClanName = "琥珀领主家", Faction = FactionId.Wei, Rank = LordRank.Lord,   Personality = LordPersonality.Cunning,     Specialty = LordSpecialty.Siege,    HomeCityId = "oakrest",    Command = 81, War = 81, Intellect = 84, AppearanceSeed = 108, Lore = "善修工事与投石机阵地，总把敌军拖入漫长的消耗战。" },
            new() { Id = "lord_cedric",    Name = "盐滩海督·塞德里克", ClanName = "铁卫公爵家", Faction = FactionId.Wei, Rank = LordRank.Lord,   Personality = LordPersonality.Debauched,   Specialty = LordSpecialty.Ranged,   HomeCityId = "saltmarsh",  Command = 80, War = 83, Intellect = 77, AppearanceSeed = 109, Lore = "出身海商世家，嗜酒好赌，却把东岸强弩守备营练得密不透风。" },

            // -------- 曜石古帝国 (Shu · 9位领主 · 4大元老氏族) --------
            new() { Id = "lord_orian",     Name = "曜石大帝·奥利安", ClanName = "曜石皇室", Faction = FactionId.Shu, Rank = LordRank.King,   Personality = LordPersonality.Martial,     Specialty = LordSpecialty.Infantry, HomeCityId = "obsidian",   Command = 95, War = 86, Intellect = 93, AppearanceSeed = 201, Lore = "重整古帝国军团法度的雄主，治军森严，善以步阵与重弩碾压敌军。" },
            new() { Id = "lord_marcus",    Name = "石扉执政·马库斯", ClanName = "石扉元老院", Faction = FactionId.Shu, Rank = LordRank.Vizier, Personality = LordPersonality.GoodNatured, Specialty = LordSpecialty.Ranged,   HomeCityId = "stonegate",  Command = 88, War = 84, Intellect = 88, AppearanceSeed = 202, Lore = "早年出身商贾世家，守卫石扉雄关滴水不漏，待友军极讲信义。" },
            new() { Id = "lord_lucius",    Name = "高岭将军·卢修斯", ClanName = "高岭军团家", Faction = FactionId.Shu, Rank = LordRank.Vizier, Personality = LordPersonality.Quarrelsome, Specialty = LordSpecialty.Siege,    HomeCityId = "highridge",  Command = 86, War = 87, Intellect = 79, AppearanceSeed = 203, Lore = "曾遭盟友背叛，从此疑心极重，唯独对攻城器械与坚垒防务一丝不苟。" },
            new() { Id = "lord_cassius",   Name = "河湾督军·卡西乌斯", ClanName = "河湾督军家", Faction = FactionId.Shu, Rank = LordRank.Lord,   Personality = LordPersonality.Cunning,     Specialty = LordSpecialty.Ranged,   HomeCityId = "riverfort",  Command = 87, War = 82, Intellect = 89, AppearanceSeed = 204, Lore = "擅长设伏与渡口袭扰，总能在战局明朗前抢先站到胜者一方。" },
            new() { Id = "lord_valeria",   Name = "雾丝女将·瓦莱莉娅", ClanName = "曜石皇室", Faction = FactionId.Shu, Rank = LordRank.Lord,   Personality = LordPersonality.Martial,     Specialty = LordSpecialty.Ranged,   HomeCityId = "silkmist",   Command = 85, War = 88, Intellect = 84, AppearanceSeed = 205, IsFemale = true, Lore = "曜石禁卫神弩营统领，百步穿杨，以严明军纪闻名西南诸镇。" },
            new() { Id = "lord_titus",     Name = "松谷百夫长·提图斯", ClanName = "高岭军团家", Faction = FactionId.Shu, Rank = LordRank.Lord,   Personality = LordPersonality.GoodNatured, Specialty = LordSpecialty.Infantry, HomeCityId = "pinehollow", Command = 84, War = 85, Intellect = 78, AppearanceSeed = 206, Lore = "从普通盾兵一路升任领主的老兵，深受军团步卒爱戴。" },
            new() { Id = "lord_octavius",  Name = "方尖守卫·屋大维", ClanName = "曜石皇室", Faction = FactionId.Shu, Rank = LordRank.Lord,   Personality = LordPersonality.Cunning,     Specialty = LordSpecialty.Balanced, HomeCityId = "relic_obsidian", Command = 86, War = 80, Intellect = 90, AppearanceSeed = 207, Lore = "驻守曜石方尖碑的年轻皇亲，精于谋略与大阵调度。" },
            new() { Id = "lord_flavia",    Name = "石扉铁盾·弗拉维娅", ClanName = "石扉元老院", Faction = FactionId.Shu, Rank = LordRank.Lord,   Personality = LordPersonality.Martial,     Specialty = LordSpecialty.Infantry, HomeCityId = "stonegate",  Command = 82, War = 86, Intellect = 81, AppearanceSeed = 208, IsFemale = true, Lore = "马库斯之妹，亲率重步方阵死守峡口三昼夜不退半步。" },
            new() { Id = "lord_nero",      Name = "西境骑监·尼禄",   ClanName = "河湾督军家", Faction = FactionId.Shu, Rank = LordRank.Lord,   Personality = LordPersonality.Debauched,   Specialty = LordSpecialty.Cavalry,  HomeCityId = "obsidian",   Command = 79, War = 84, Intellect = 74, AppearanceSeed = 209, Lore = "好奢华爱排场，但麾下金甲护卫骑兵冲击力惊人。" },

            // -------- 绯岚幕府 (Wu · 9位领主 · 4大武家氏族) --------
            new() { Id = "lord_shinran",   Name = "绯岚大名·织田信岚", ClanName = "织田宗家", Faction = FactionId.Wu, Rank = LordRank.King,   Personality = LordPersonality.Cunning,     Specialty = LordSpecialty.Balanced, HomeCityId = "crimsonvale", Command = 95, War = 88, Intellect = 92, AppearanceSeed = 301, Lore = "绯岚枫谷之主，用兵奇正相生，既重弓骑奇袭亦善离间敌阵。" },
            new() { Id = "lord_ranyue",    Name = "汐见剑豪·岚月",   ClanName = "汐见武家", Faction = FactionId.Wu, Rank = LordRank.Vizier, Personality = LordPersonality.Martial,     Specialty = LordSpecialty.Infantry, HomeCityId = "tidewatch",   Command = 86, War = 96, Intellect = 80, AppearanceSeed = 302, IsFemale = true, Lore = "东海汐见港无双剑客，斩敌于电光石火之间，最重武者荣誉。" },
            new() { Id = "lord_harukaze",  Name = "红枫家老·明智晴风", ClanName = "明智家", Faction = FactionId.Wu, Rank = LordRank.Vizier, Personality = LordPersonality.GoodNatured, Specialty = LordSpecialty.Ranged,   HomeCityId = "redmaple",    Command = 87, War = 81, Intellect = 90, AppearanceSeed = 303, Lore = "熟记领内每座村镇收成与民情，被尊为绯岚幕府最稳重的长者。" },
            new() { Id = "lord_kage",      Name = "雾隐忍将·服部影", ClanName = "服部忍众", Faction = FactionId.Wu, Rank = LordRank.Lord,   Personality = LordPersonality.Cunning,     Specialty = LordSpecialty.Ranged,   HomeCityId = "mistkeep",    Command = 83, War = 89, Intellect = 88, AppearanceSeed = 304, Lore = "常年潜行于雾隐砦林间，军情灵通，善以轻装弓兵断敌粮道。" },
            new() { Id = "lord_shio",      Name = "长渡水军·真田潮", ClanName = "汐见武家", Faction = FactionId.Wu, Rank = LordRank.Lord,   Personality = LordPersonality.Debauched,   Specialty = LordSpecialty.Cavalry,  HomeCityId = "ferryport",   Command = 84, War = 87, Intellect = 75, AppearanceSeed = 305, Lore = "豪饮爱酒、行军如潮，每逢胜仗必在长渡村大摆三日流水席。" },
            new() { Id = "lord_kazuki",    Name = "岚茶弓将·斋藤一树", ClanName = "明智家", Faction = FactionId.Wu, Rank = LordRank.Lord,   Personality = LordPersonality.GoodNatured, Specialty = LordSpecialty.Ranged,   HomeCityId = "teaslope",    Command = 82, War = 84, Intellect = 83, AppearanceSeed = 306, Lore = "守卫茶山商道的温雅武士，精于山地长弓伏射。" },
            new() { Id = "lord_yukimura",  Name = "绯樱赤备·浅井雪村", ClanName = "织田宗家", Faction = FactionId.Wu, Rank = LordRank.Lord,   Personality = LordPersonality.Martial,     Specialty = LordSpecialty.Cavalry,  HomeCityId = "relic_crimson", Command = 86, War = 92, Intellect = 77, AppearanceSeed = 307, Lore = "统领赤甲突骑的年轻勇将，以死战不退闻名四境。" },
            new() { Id = "lord_kaede",     Name = "红枫薙刀·枫姬",   ClanName = "明智家", Faction = FactionId.Wu, Rank = LordRank.Lord,   Personality = LordPersonality.Quarrelsome, Specialty = LordSpecialty.Infantry, HomeCityId = "redmaple",    Command = 81, War = 90, Intellect = 76, AppearanceSeed = 308, IsFemale = true, Lore = "性情刚烈，手执长柄薙刀常与兄长争抢先锋之位。" },
            new() { Id = "lord_takeda",    Name = "东海铁炮·武田玄", ClanName = "服部忍众", Faction = FactionId.Wu, Rank = LordRank.Lord,   Personality = LordPersonality.Cunning,     Specialty = LordSpecialty.Siege,    HomeCityId = "tidewatch",   Command = 84, War = 82, Intellect = 86, AppearanceSeed = 309, Lore = "专研攻城云梯与火攻器械的幕府军师。" },

            // -------- 霜牙氏族 (Bandit · 9位领主 · 4大北境部族) --------
            new() { Id = "lord_thorfinn",  Name = "霜牙大酋长·托尔芬", ClanName = "霜牙大族", Faction = FactionId.Bandit, Rank = LordRank.King,   Personality = LordPersonality.Martial,     Specialty = LordSpecialty.Infantry, HomeCityId = "frostfang",  Command = 91, War = 95, Intellect = 72, AppearanceSeed = 401, Lore = "极北霜原的霸主，巨斧开路、所向披靡，誓要替族人夺下温暖南土。" },
            new() { Id = "lord_bjorn",     Name = "灰烬狼王·比约恩", ClanName = "灰烬狼族", Faction = FactionId.Bandit, Rank = LordRank.Vizier, Personality = LordPersonality.Debauched,   Specialty = LordSpecialty.Cavalry,  HomeCityId = "ashhearth",  Command = 87, War = 92, Intellect = 70, AppearanceSeed = 402, Lore = "率霜牙狼骑纵横西北荒岭，曾把整车麦酒当军粮带上战船。" },
            new() { Id = "lord_ragnar",    Name = "狼脊狂战·拉格纳", ClanName = "狼脊战帮", Faction = FactionId.Bandit, Rank = LordRank.Vizier, Personality = LordPersonality.Quarrelsome, Specialty = LordSpecialty.Infantry, HomeCityId = "wolffort",   Command = 83, War = 93, Intellect = 65, AppearanceSeed = 403, Lore = "暴躁好斗的北境猛将，连宴席上都能把战斧掷进梁柱。" },
            new() { Id = "lord_freya",     Name = "寒泉女战神·芙蕾雅", ClanName = "寒泉氏族", Faction = FactionId.Bandit, Rank = LordRank.Lord,   Personality = LordPersonality.GoodNatured, Specialty = LordSpecialty.Cavalry,  HomeCityId = "coldspring", Command = 86, War = 91, Intellect = 78, AppearanceSeed = 404, IsFemale = true, Lore = "守护寒泉部族的女战士，虽生于霜原却重诺守信，绝不劫掠贫民。" },
            new() { Id = "lord_ulf",       Name = "炭井铁锤·乌尔夫", ClanName = "灰烬狼族", Faction = FactionId.Bandit, Rank = LordRank.Lord,   Personality = LordPersonality.Cunning,     Specialty = LordSpecialty.Siege,    HomeCityId = "emberwell",  Command = 82, War = 86, Intellect = 79, AppearanceSeed = 405, Lore = "熟谙矿铁与攻城锤锻造，专挑防备松懈的关隘发动突袭。" },
            new() { Id = "lord_sigurd",    Name = "毛皮猎王·西格德", ClanName = "霜牙大族", Faction = FactionId.Bandit, Rank = LordRank.Lord,   Personality = LordPersonality.Cunning,     Specialty = LordSpecialty.Ranged,   HomeCityId = "furcamp",    Command = 81, War = 85, Intellect = 77, AppearanceSeed = 406, Lore = "自幼在雪林猎熊，麾下冰原猎手箭无虚发。" },
            new() { Id = "lord_astrid",    Name = "赤土女酋·阿斯特丽", ClanName = "狼脊战帮", Faction = FactionId.Bandit, Rank = LordRank.Lord,   Personality = LordPersonality.Martial,     Specialty = LordSpecialty.Cavalry,  HomeCityId = "redclay",    Command = 83, War = 89, Intellect = 73, AppearanceSeed = 407, IsFemale = true, Lore = "统领西境荒原骑队的女酋长，以长途奔袭闻名。" },
            new() { Id = "lord_ivar",      Name = "霜语祭司·伊瓦尔", ClanName = "寒泉氏族", Faction = FactionId.Bandit, Rank = LordRank.Lord,   Personality = LordPersonality.Cunning,     Specialty = LordSpecialty.Balanced, HomeCityId = "relic_frost", Command = 84, War = 81, Intellect = 85, AppearanceSeed = 408, Lore = "驻守霜语石环的智者，常为大酋长出谋划策调停氏族纷争。" },
            new() { Id = "lord_halvar",    Name = "霜原破盾·哈尔瓦", ClanName = "霜牙大族", Faction = FactionId.Bandit, Rank = LordRank.Lord,   Personality = LordPersonality.Quarrelsome, Specialty = LordSpecialty.Infantry, HomeCityId = "frostfang",  Command = 80, War = 91, Intellect = 66, AppearanceSeed = 409, Lore = "身背双斧的先锋悍将，专司正面撕裂敌军盾墙。" },
        };

        public static readonly CompanionDef[] Companions =
        {
            new() { Id = "comp_ferhat",  Name = "军医·费哈特", HomeCityId = "crownhold",   Cost = 800, Skill = CompanionSkill.Surgery,      Branch = Branch.Infantry, Level = 10, AppearanceSeed = 901,
                SkillSummary = "军医：战后阵亡率大幅降低（更多士兵转入伤兵营存活）",
                Lore = "原王室军医，因拒绝草率截肢被逐出军营。「人治好了却丢了官，世道如此。」", DislikesIds = new[] { "comp_kudret" } },
            new() { Id = "comp_zeynep",  Name = "斥候·泽伊娜", HomeCityId = "frostfang",   Cost = 700, Skill = CompanionSkill.Spotting,     Branch = Branch.Archer,   Level = 11, AppearanceSeed = 902, IsFemale = true,
                SkillSummary = "斥候：全军行军速度 +8%，擅长远程支援",
                Lore = "能在暴雪迷雾里凭马蹄声分辨百步外敌骑。「我的眼睛比你的舆图管用。」", DislikesIds = Array.Empty<string>() },
            new() { Id = "comp_bahadir", Name = "向导·巴哈迪", HomeCityId = "obsidian",    Cost = 750, Skill = CompanionSkill.Pathfinding,  Branch = Branch.Cavalry,  Level = 10, AppearanceSeed = 903,
                SkillSummary = "向导：全军大地图行军速度 +14%",
                Lore = "生于高原商道，观星辨路从不迷途。「世上本无近路，只有认路人与迷路人。」", DislikesIds = Array.Empty<string>() },
            new() { Id = "comp_mervan",  Name = "行商·梅尔万", HomeCityId = "ironhaven",   Cost = 900, Skill = CompanionSkill.Trade,        Branch = Branch.Infantry, Level = 9,  AppearanceSeed = 904,
                SkillSummary = "商贾：全城买价 -10%、卖价 +10%",
                Lore = "两支商队被劫后愤而佩剑护商。「吃亏也是学问，只是学费太贵了些。」", DislikesIds = new[] { "comp_kudret" } },
            new() { Id = "comp_kudret",  Name = "劫掠者·库德烈", HomeCityId = "ashhearth", Cost = 650, Skill = CompanionSkill.Looting,      Branch = Branch.Infantry, Level = 12, AppearanceSeed = 905,
                SkillSummary = "劫掠：战后缴获军资赏金 +35%",
                Lore = "每次打完仗第一个摸敌军钱袋的狠人。「死人留着钱袋又有什么用？」", DislikesIds = new[] { "comp_ferhat", "comp_mervan" } },
            new() { Id = "comp_lale",    Name = "教官·岚铃",   HomeCityId = "crimsonvale", Cost = 850, Skill = CompanionSkill.Trainer,      Branch = Branch.Archer,   Level = 10, AppearanceSeed = 906, IsFemale = true,
                SkillSummary = "教官：每日全军历练 +3（加速士兵晋升）",
                Lore = "曾独自操练出一支精锐守备队却被上司抢功。「给我新兵，我还你虎狼之师。」", DislikesIds = Array.Empty<string>() },
            new() { Id = "comp_harun",   Name = "狱卒·哈伦",   HomeCityId = "stonegate",   Cost = 600, Skill = CompanionSkill.PrisonerMgmt, Branch = Branch.Infantry, Level = 9,  AppearanceSeed = 907,
                SkillSummary = "狱卒：带兵上限 +12，俘虏赎金收益 +30%",
                Lore = "守了十年石扉地牢，后来自己也坐过牢。「铁链两头我都握过，没人跑得掉。」", DislikesIds = Array.Empty<string>() },
        };

        private static readonly Dictionary<string, NobleProfile> ProfileById = BuildProfileMap();
        private static readonly Dictionary<string, CompanionDef> CompanionById = BuildCompanionMap();

        private static Dictionary<string, NobleProfile> BuildProfileMap()
        {
            var map = new Dictionary<string, NobleProfile>(Profiles.Length, StringComparer.Ordinal);
            for (int i = 0; i < Profiles.Length; i++) map[Profiles[i].Id] = Profiles[i];
            return map;
        }

        private static Dictionary<string, CompanionDef> BuildCompanionMap()
        {
            var map = new Dictionary<string, CompanionDef>(Companions.Length, StringComparer.Ordinal);
            for (int i = 0; i < Companions.Length; i++) map[Companions[i].Id] = Companions[i];
            return map;
        }

        public static NobleProfile FindProfile(string lordId) =>
            !string.IsNullOrEmpty(lordId) && ProfileById.TryGetValue(lordId, out var p) ? p : null;

        public static CompanionDef FindCompanion(string compId)
        {
            if (string.IsNullOrEmpty(compId)) return null;
            if (CompanionById.TryGetValue(compId, out var c)) return c;
            if (compId.StartsWith("retainer_", StringComparison.Ordinal))
                return BuildDeterministicRetainer(compId);
            return null;
        }

        private static readonly string[] RetainerTitles = { "游侠", "幕僚", "铁卫", "神射", "药师", "商监", "斥候" };
        private static readonly string[] WeiNames = { "格雷戈", "赛琳娜", "奥文", "艾莉亚", "兰斯", "薇拉" };
        private static readonly string[] ShuNames = { "安东尼", "莉维娅", "卡修斯", "克劳迪娅", "马克西", "尤利娅" };
        private static readonly string[] WuNames = { "晴明", "千雪", "宗介", "葵姬", "信长", "夕雾" };
        private static readonly string[] FrostNames = { "埃里克", "希尔达", "斯文", "英格丽", "哈康", "布伦希" };

        private static CompanionDef BuildDeterministicRetainer(string compId)
        {
            // Format: retainer_<cityId>_<slot>
            string rest = compId.Substring("retainer_".Length);
            int lastUs = rest.LastIndexOf('_');
            if (lastUs <= 0 || lastUs >= rest.Length - 1) return null;
            string cityId = rest.Substring(0, lastUs);
            if (!int.TryParse(rest.Substring(lastUs + 1), out int slot)) return null;

            int h = Math.Abs((cityId.GetHashCode() * 397) ^ (slot * 7919) ^ 0x5A3C);
            FactionId fac = ResolveCityFactionHint(cityId);
            string[] namePool = fac switch
            {
                FactionId.Wei => WeiNames,
                FactionId.Shu => ShuNames,
                FactionId.Wu => WuNames,
                _ => FrostNames
            };
            int nameIdx = (h + slot * 3) % namePool.Length;
            bool isFemale = (nameIdx % 2) == 1;
            CompanionSkill skill = (CompanionSkill)((h / 5 + slot * 2) % 7);
            Branch branch = (Branch)((h / 11 + slot) % 3);
            string roleTitle = RetainerTitles[(int)skill % RetainerTitles.Length];
            int cost = 480 + (h % 5) * 45;
            string skillDesc = skill switch
            {
                CompanionSkill.Surgery => "军医：战后阵亡率大幅降低（更多士兵转入伤兵营）",
                CompanionSkill.Spotting => "斥候：全军行军速度 +8%，擅长远程支援",
                CompanionSkill.Pathfinding => "向导：全军大地图行军速度 +14%",
                CompanionSkill.Trade => "商贾：全城买价 -10%、卖价 +10%",
                CompanionSkill.Looting => "劫掠：战后缴获军资赏金 +35%",
                CompanionSkill.Trainer => "教官：每日全军历练 +3（加速士兵晋升）",
                _ => "狱卒：带兵上限 +12，俘虏赎金收益 +30%"
            };
            return new CompanionDef
            {
                Id = compId,
                Name = $"{roleTitle}·{namePool[nameIdx]}",
                HomeCityId = cityId,
                Cost = cost,
                Skill = skill,
                Branch = branch,
                Level = 9 + (h % 4),
                IsFemale = isFemale,
                AppearanceSeed = 1400 + (h % 9000),
                SkillSummary = skillDesc,
                Lore = $"常年在三阶主城酒馆落脚的{CampaignCatalog.FactionBanner(fac)}门客，精通{roleTitle}之道，愿效忠明主入族效力。",
                DislikesIds = Array.Empty<string>()
            };
        }

        private static FactionId ResolveCityFactionHint(string cityId) => cityId switch
        {
            "crownhold" or "ironhaven" or "bridgekeep" or "amberwall" or "sunspire" or "wheatvale" or "millbrook" or "oakrest" or "saltmarsh" => FactionId.Wei,
            "obsidian" or "stonegate" or "highridge" or "riverfort" or "silkmist" or "pinehollow" or "relic_obsidian" => FactionId.Shu,
            "crimsonvale" or "tidewatch" or "redmaple" or "mistkeep" or "ferryport" or "teaslope" or "relic_crimson" => FactionId.Wu,
            _ => FactionId.Bandit
        };

        /// <summary>
        /// Returns available recruits at a Tier-3 city's Tavern:
        /// prioritizes un-hired named Companions stationed at this city, then fills up to 3 total
        /// with deterministic culture-matched Tavern Family Retainers (sharing ClanSystem.MaxCompanions).
        /// </summary>
        public static List<CompanionDef> GetTavernRecruitsForCity(CampaignState c, CityData city, bool includeTier3Retainers)
        {
            var res = new List<CompanionDef>(4);
            if (city == null) return res;
            var hired = c?.hiredCompanions;

            // 1. Named companions whose home city matches
            for (int i = 0; i < Companions.Length; i++)
            {
                var def = Companions[i];
                if (hired != null && hired.Contains(def.Id)) continue;
                if (def.HomeCityId == city.id) res.Add(def);
            }

            // 2. Tier-3 tavern resident family retainers (always 2 deterministic slots per Tier-3 city)
            if (includeTier3Retainers)
            {
                for (int slot = 0; slot < 2 && res.Count < 3; slot++)
                {
                    string rid = $"retainer_{city.id}_{slot}";
                    if (hired != null && hired.Contains(rid)) continue;
                    var ret = BuildDeterministicRetainer(rid);
                    if (ret != null) res.Add(ret);
                }
            }
            return res;
        }

        public static bool HasIntactTavern(RiverMarch.City.CityLayoutState layout)
        {
            if (layout?.Summary == null || layout.Summary.cityTier < 3) return false;
            foreach (var rec in layout.EnumerateAll())
            {
                if (rec.buildingDefId == "tavern_inn" && rec.state == RiverMarch.City.BuildingState.Intact)
                    return true;
            }
            return false;
        }

        public static string PersonalityName(LordPersonality p) => p switch
        {
            LordPersonality.Martial => "尚武",
            LordPersonality.Cunning => "狡黠",
            LordPersonality.Debauched => "享乐",
            LordPersonality.GoodNatured => "仁厚",
            _ => "暴躁"
        };

        public static string RankTitle(LordRank r) => r switch
        {
            LordRank.King => "君主",
            LordRank.Vizier => "重臣",
            _ => "领主"
        };

        public static string SpecialtyName(LordSpecialty s) => s switch
        {
            LordSpecialty.Infantry => "步阵专精",
            LordSpecialty.Cavalry => "骑战专精",
            LordSpecialty.Ranged => "弓弩专精",
            LordSpecialty.Siege => "攻城专精",
            _ => "全能统帅"
        };

        public static string AiStateName(LordAiState s) => s switch
        {
            LordAiState.Campaign => "主动追击",
            LordAiState.Retreat => "避战撤退",
            LordAiState.Recruit => "回城补兵",
            LordAiState.Siege => "集结攻城",
            LordAiState.Recovery => "败走整编",
            _ => "巡逻防务"
        };

        public static string GreetingLine(LordPersonality p, int relation)
        {
            if (relation <= -30) return "「你竟敢出现在我面前？拔出你的兵器吧！」";
            return p switch
            {
                LordPersonality.Martial => relation >= 25
                    ? "「好久不见，战友！今日剑锋可仍犀利？愿与你共赴沙场。」"
                    : "「少说废话，在这里只有钢铁和战功说了算。」",
                LordPersonality.Cunning => relation >= 25
                    ? "「聪明人总能找到共同利益。说吧，今天带来什么好筹码？」"
                    : "「每一场谈话都有价码，我还看不清你的底牌。」",
                LordPersonality.Debauched => relation >= 25
                    ? "「哈哈！快满上美酒，有你在的宴席才算热闹！」"
                    : "「酒杯空着，谈兴也淡。不如先干一杯再谈正事？」",
                LordPersonality.GoodNatured => relation >= 25
                    ? "「远道而来的挚友，营中粮水随时为你敞开，请坐。」"
                    : "「旅途辛劳，若无敌意，不妨坐下分些干粮再走。」",
                _ => relation >= 25
                    ? "「哼，算你小子还顺眼。有事快说，别耽误我操练。」"
                    : "「干什么？有话快说，别在我阵前挡路！」"
            };
        }

        public static GoodKind PreferredGiftGood(LordPersonality p) => p switch
        {
            LordPersonality.Martial => GoodKind.Iron,
            LordPersonality.Cunning => GoodKind.Salt,
            LordPersonality.Debauched => GoodKind.Silk,
            LordPersonality.GoodNatured => GoodKind.Tea,
            _ => GoodKind.Iron
        };

        public static string RelationLabel(int value)
        {
            if (value >= 60) return $"<color=#4EE090>死忠 ({value:+0;-0;0})</color>";
            if (value >= 25) return $"<color=#8EE078>挚友 ({value:+0;-0;0})</color>";
            if (value >= 8)  return $"<color=#D8E4B8>友善 ({value:+0;-0;0})</color>";
            if (value > -8)  return $"<color=#B4AA98>中立 ({value:+0;-0;0})</color>";
            if (value > -25) return $"<color=#E8A456>冷淡 ({value:+0;-0;0})</color>";
            if (value > -60) return $"<color=#F0725E>敌视 ({value:+0;-0;0})</color>";
            return $"<color=#FF4A4A>宿敌 ({value:+0;-0;0})</color>";
        }

        public static void EnsureState(CampaignState c)
        {
            if (c == null) return;
            c.lordRelations ??= new List<LordRelationEntry>();
            c.hiredCompanions ??= new List<string>();
            c.activeQuests ??= new List<ActiveQuest>();
            c.captives ??= new List<CaptiveLordRecord>();
            c.officers ??= new List<LordData>();

            // Upgrade legacy 8-lord saves or fresh campaigns to the full 20-lord roster cleanly
            var existing = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < c.officers.Count; i++)
            {
                var l = c.officers[i];
                if (l == null) continue;
                existing.Add(l.id);
                // Hydrate profile metadata on legacy records
                var prof = FindProfile(l.id);
                if (prof == null)
                {
                    for (int p = 0; p < Profiles.Length; p++)
                    {
                        if (Profiles[p].Name == l.name) { prof = Profiles[p]; break; }
                    }
                }
                if (prof != null)
                {
                    l.personality = prof.Personality;
                    l.rank = prof.Rank;
                    l.specialty = prof.Specialty;
                    if (string.IsNullOrEmpty(l.homeCityId)) l.homeCityId = prof.HomeCityId;
                    if (l.appearanceSeed == 0) l.appearanceSeed = prof.AppearanceSeed;
                    l.isFemale = prof.IsFemale;
                }
            }

            if (c.officers.Count < Profiles.Length)
            {
                for (int i = 0; i < Profiles.Length; i++)
                {
                    var p = Profiles[i];
                    if (existing.Contains(p.Id)) continue;
                    // Avoid duplicating a renamed legacy lord sitting at same home city
                    bool sameName = c.officers.Exists(o => o.name == p.Name);
                    if (sameName) continue;
                    c.officers.Add(CreateLordFromProfile(c, p, i));
                }
            }
        }

        public static List<LordData> CreateInitialLords(CampaignState c)
        {
            var list = new List<LordData>(Profiles.Length);
            for (int i = 0; i < Profiles.Length; i++)
            {
                list.Add(CreateLordFromProfile(c, Profiles[i], i));
            }
            return list;
        }

        private static LordData CreateLordFromProfile(CampaignState c, NobleProfile p, int idx)
        {
            CityData home = c.cities.Find(t => t.id == p.HomeCityId)
                ?? c.cities.Find(t => t.faction == p.Faction)
                ?? (c.cities.Count > 0 ? c.cities[0] : null);
            float angle = (idx * 1.37f) % (Mathf.PI * 2f);
            float dist = p.Rank == LordRank.King ? 28f : 42f;
            float x = (home != null ? home.x : 1100f) + Mathf.Cos(angle) * dist;
            float y = (home != null ? home.y : 600f) + Mathf.Sin(angle) * dist;

            int baseInf = p.Rank == LordRank.King ? 44 : (p.Rank == LordRank.Vizier ? 36 : 28);
            int baseCav = p.Specialty == LordSpecialty.Cavalry ? 18 : 10;
            int baseArc = p.Specialty == LordSpecialty.Ranged ? 22 : 14;
            var r = Roster.Create(baseInf, baseCav, baseArc);
            r[TroopKind.Guard] = p.Rank == LordRank.King ? 6 : 3;
            TroopKit.Reinforce(r, p.Faction, true);

            return new LordData
            {
                id = p.Id,
                name = p.Name,
                faction = p.Faction,
                personality = p.Personality,
                rank = p.Rank,
                specialty = p.Specialty,
                aiState = LordAiState.Patrol,
                homeCityId = home != null ? home.id : "",
                appearanceSeed = p.AppearanceSeed,
                isFemale = p.IsFemale,
                x = x,
                y = y,
                troops = r,
                destination = home != null ? home.id : ""
            };
        }

        // -------------------- Relations & Dialogue --------------------

        private static LordRelationEntry GetOrCreateRel(CampaignState c, string lordId)
        {
            c.lordRelations ??= new List<LordRelationEntry>();
            for (int i = 0; i < c.lordRelations.Count; i++)
                if (c.lordRelations[i].lordId == lordId) return c.lordRelations[i];
            var created = new LordRelationEntry { lordId = lordId };
            c.lordRelations.Add(created);
            return created;
        }

        public static int GetRelation(CampaignState c, string lordId)
        {
            if (c?.lordRelations == null || string.IsNullOrEmpty(lordId)) return 0;
            for (int i = 0; i < c.lordRelations.Count; i++)
                if (c.lordRelations[i].lordId == lordId) return c.lordRelations[i].value;
            return 0;
        }

        public static int AddRelation(CampaignState c, string lordId, int delta, bool rippleClan = true)
        {
            if (c == null || string.IsNullOrEmpty(lordId)) return 0;
            var e = GetOrCreateRel(c, lordId);
            e.value = Mathf.Clamp(e.value + delta, -100, 100);
            if (rippleClan && Math.Abs(delta) >= 4)
                ClanSystem.ApplyClanKinshipRipple(c, lordId, delta);
            return e.value;
        }

        public static string TalkToLord(CampaignState c, LordData lord)
        {
            if (c == null || lord == null) return "";
            var entry = GetOrCreateRel(c, lord.id);
            string questDone = CheckQuestTurnIn(c, lord);
            if (!string.IsNullOrEmpty(questDone)) return questDone;

            if (entry.lastTalkDay == c.day)
                return $"{lord.name}：「今日已叙过旧，改日再谈军务吧。」";

            entry.lastTalkDay = c.day;
            int gain = lord.personality == LordPersonality.Quarrelsome ? 2 : (lord.personality == LordPersonality.GoodNatured ? 5 : 3);
            int cur = AddRelation(c, lord.id, gain);
            return $"{lord.name}与你攀谈甚欢，好感 +{gain}（当前 {cur:+0;-0;0}）。";
        }

        public static string GiveGiftToLord(CampaignState c, LordData lord)
        {
            if (c == null || lord == null) return "";
            var entry = GetOrCreateRel(c, lord.id);
            if (entry.lastGiftDay == c.day)
                return $"{lord.name}：「今日礼数已够，明日再叙。」";

            GoodKind fav = PreferredGiftGood(lord.personality);
            if (c.cargo[fav] > 0)
            {
                c.cargo[fav]--;
                entry.lastGiftDay = c.day;
                int gain = lord.personality == LordPersonality.Quarrelsome ? 10 : 16;
                int cur = AddRelation(c, lord.id, gain);
                return $"献上{lord.name}偏爱的【{CampaignCatalog.Wares[(int)fav].Name}】，好感 +{gain}（当前 {cur:+0;-0;0}）！";
            }

            const int goldGift = 120;
            if (c.player.gold < goldGift)
                return $"行囊无【{CampaignCatalog.Wares[(int)fav].Name}】，且军资不足 {goldGift}。";
            c.player.gold -= goldGift;
            entry.lastGiftDay = c.day;
            int gGain = lord.personality == LordPersonality.Cunning ? 12 : 8;
            int now = AddRelation(c, lord.id, gGain);
            return $"赠予{lord.name}劳军礼金 {goldGift} 资，好感 +{gGain}（当前 {now:+0;-0;0}）。";
        }

        public static string AskLordIntel(CampaignState c, LordData lord)
        {
            if (c == null || lord == null) return "";
            if (GetRelation(c, lord.id) < -10)
                return $"{lord.name}冷哼一声：「凭你也配打听我军虚实？」";

            var sb = new List<string>();
            for (int i = 0; i < c.officers.Count && sb.Count < 3; i++)
            {
                var o = c.officers[i];
                if (o == lord || o.faction != lord.faction || o.recovery > 0 || o.capturedByPlayer) continue;
                CityData d = c.cities.Find(t => t.id == o.destination);
                sb.Add($"{o.name}（{o.troops.Total}人·{AiStateName(o.aiState)}→{d?.name ?? "周边"}）");
            }
            if (c.enemies.Count > 0)
                sb.Add($"匪情：{c.enemies[0].name}（{c.enemies[0].troops.Total}人）正在作乱");
            return sb.Count > 0
                ? $"{lord.name}相告：" + string.Join("；", sb)
                : $"{lord.name}：「近日四境尚算安宁。」";
        }

        public static List<LordData> GetLordsNearCity(CampaignState c, CityData city)
        {
            var list = new List<LordData>();
            if (c?.officers == null || city == null) return list;
            for (int i = 0; i < c.officers.Count; i++)
            {
                var l = c.officers[i];
                if (l.recovery > 0 || l.capturedByPlayer) continue;
                if (CampaignRules.Distance(l.x, l.y, city.x, city.y) <= 180f || l.homeCityId == city.id)
                    list.Add(l);
            }
            return list;
        }

        // -------------------- Tavern Companions --------------------

        public static bool HasCompanionSkill(CampaignState c, CompanionSkill skill)
        {
            if (c?.hiredCompanions == null) return false;
            for (int i = 0; i < c.hiredCompanions.Count; i++)
            {
                string cid = c.hiredCompanions[i];
                if (!ClanSystem.IsCompanionInPlayerParty(c, cid)) continue;
                var def = FindCompanion(cid);
                if (def != null && def.Skill == skill) return true;
            }
            return false;
        }

        public static List<CompanionDef> GetAvailableCompanionsAtCity(CampaignState c, CityData city)
        {
            var res = new List<CompanionDef>();
            if (c == null || city == null) return res;
            c.hiredCompanions ??= new List<string>();
            for (int i = 0; i < Companions.Length; i++)
            {
                var def = Companions[i];
                if (c.hiredCompanions.Contains(def.Id)) continue;
                if (def.HomeCityId == city.id) res.Add(def);
            }
            return res;
        }

        public static string HireCompanion(CampaignState c, string compId)
        {
            if (c == null) return "";
            c.hiredCompanions ??= new List<string>();
            var def = FindCompanion(compId);
            if (def == null) return "未找到该同伴。";
            if (c.hiredCompanions.Contains(compId)) return $"{def.Name}已在帐下效力。";
            int maxComp = ClanSystem.MaxCompanions(c);
            if (c.hiredCompanions.Count >= maxComp)
                return $"当前家族阶位最多招募 {maxComp} 位同伴（提升声望升阶可解锁更多）。";
            if (c.player.gold < def.Cost) return $"军资不足，招募{def.Name}需要 {def.Cost} 资。";
            c.player.gold -= def.Cost;
            c.hiredCompanions.Add(compId);
            string clash = "";
            if (def.DislikesIds != null)
            {
                for (int i = 0; i < def.DislikesIds.Length; i++)
                {
                    if (c.hiredCompanions.Contains(def.DislikesIds[i]))
                    {
                        var rival = FindCompanion(def.DislikesIds[i]);
                        clash = $"（注意：{def.Name}与{rival?.Name}素来不和！）";
                        break;
                    }
                }
            }
            CampaignRules.AddNews(c, $"{def.Name}加入{c.player.name}帐下。");
            return $"已招募【{def.Name}】！{def.SkillSummary}{clash}";
        }

        public static string DismissCompanion(CampaignState c, string compId)
        {
            if (c?.hiredCompanions == null) return "";
            ClanSystem.CleanupCompanionAssignments(c, compId);
            var def = FindCompanion(compId);
            if (c.hiredCompanions.Remove(compId))
                return $"已遣散{def?.Name ?? compId}，其回到故城酒馆候命。";
            return "该同伴不在队伍中。";
        }

        public static string TickCompanionDaily(CampaignState c)
        {
            if (c?.hiredCompanions == null || c.hiredCompanions.Count == 0) return "";
            if (HasCompanionSkill(c, CompanionSkill.Trainer))
                c.training += 3;

            // Check companion personality friction every 4 days
            if (c.day % 4 == 0)
            {
                for (int i = 0; i < c.hiredCompanions.Count; i++)
                {
                    var a = FindCompanion(c.hiredCompanions[i]);
                    if (a?.DislikesIds == null) continue;
                    for (int k = 0; k < a.DislikesIds.Length; k++)
                    {
                        if (c.hiredCompanions.Contains(a.DislikesIds[k]))
                        {
                            var b = FindCompanion(a.DislikesIds[k]);
                            c.player.morale = Math.Max(10, c.player.morale - 2);
                            return $"{a.Name}与{b?.Name}在营中争执，士气 -2。";
                        }
                    }
                }
            }
            return "";
        }

        // -------------------- Noble Quests (Webband quests.js adapted) --------------------

        public static ActiveQuest FindQuestFromLord(CampaignState c, string lordId)
        {
            if (c?.activeQuests == null) return null;
            for (int i = 0; i < c.activeQuests.Count; i++)
                if (c.activeQuests[i].giverLordId == lordId) return c.activeQuests[i];
            return null;
        }

        public static ActiveQuest GenerateOfferForLord(CampaignState c, LordData lord)
        {
            if (c == null || lord == null) return null;
            if (FindQuestFromLord(c, lord.id) != null) return null;

            int seed = Math.Abs((lord.id.GetHashCode() * 31) ^ (c.day / 3));
            QuestKind kind = lord.personality switch
            {
                LordPersonality.Cunning or LordPersonality.Debauched => (seed % 2 == 0) ? QuestKind.MarketCorner : QuestKind.DeliverMissive,
                LordPersonality.Martial => (seed % 3 == 0) ? QuestKind.EliteReview : (c.enemies.Count > 0 ? QuestKind.BanditHunt : QuestKind.SupplyConvoy),
                LordPersonality.GoodNatured => (seed % 2 == 0) ? QuestKind.SupplyConvoy : QuestKind.DeliverMissive,
                _ => c.enemies.Count > 0 ? QuestKind.BanditHunt : QuestKind.MarketCorner
            };

            var q = new ActiveQuest
            {
                id = $"q_{lord.id}_{c.day}",
                kind = kind,
                giverLordId = lord.id,
                giverName = lord.name
            };

            switch (kind)
            {
                case QuestKind.MarketCorner:
                {
                    CityData hostileCity = c.cities.Find(t => t.faction != lord.faction && t.kind == SettlementKind.City) ?? c.cities[0];
                    GoodKind spec = CampaignRules.Specialty(hostileCity);
                    q.title = $"扫货抬价 · {hostileCity.name}";
                    q.targetCityId = hostileCity.id;
                    q.targetCityName = hostileCity.name;
                    q.targetGood = spec;
                    q.targetCount = 6;
                    q.dueDay = c.day + 16;
                    q.rewardGold = 680;
                    q.rewardRenown = 6;
                    q.rewardRelation = 14;
                    break;
                }
                case QuestKind.EliteReview:
                {
                    q.title = "精锐检阅";
                    q.targetCityId = lord.homeCityId;
                    q.targetCityName = c.cities.Find(t => t.id == lord.homeCityId)?.name ?? "本城";
                    q.targetCount = 6;
                    q.dueDay = c.day + 20;
                    q.rewardGold = 820;
                    q.rewardRenown = 10;
                    q.rewardRelation = 15;
                    break;
                }
                case QuestKind.SupplyConvoy:
                {
                    CityData vil = c.cities.Find(t => t.faction == lord.faction && t.kind == SettlementKind.Village)
                        ?? c.cities.Find(t => t.faction == lord.faction) ?? c.cities[0];
                    q.title = $"押运军粮 · {vil.name}";
                    q.targetCityId = vil.id;
                    q.targetCityName = vil.name;
                    q.targetCount = 25;
                    q.dueDay = c.day + 12;
                    q.rewardGold = 640;
                    q.rewardRenown = 5;
                    q.rewardRelation = 16;
                    break;
                }
                case QuestKind.BanditHunt:
                {
                    EnemyParty band = CampaignRules.NearestBandit(c, lord.x, lord.y);
                    if (band == null) goto default;
                    q.title = $"清剿匪患 · {band.name}";
                    q.targetEnemyId = band.id;
                    q.targetCityName = band.name;
                    q.targetCount = 1;
                    q.dueDay = c.day + 15;
                    q.rewardGold = 720;
                    q.rewardRenown = 8;
                    q.rewardRelation = 16;
                    break;
                }
                default:
                {
                    CityData dest = c.cities.Find(t => t.faction == lord.faction && t.id != lord.homeCityId) ?? c.cities[0];
                    q.kind = QuestKind.DeliverMissive;
                    q.title = $"军情急报 · {dest.name}";
                    q.targetCityId = dest.id;
                    q.targetCityName = dest.name;
                    q.targetCount = 1;
                    q.dueDay = c.day + 10;
                    q.rewardGold = 460;
                    q.rewardRenown = 4;
                    q.rewardRelation = 12;
                    break;
                }
            }
            return q;
        }

        public static string DescribeQuest(CampaignState c, ActiveQuest q)
        {
            if (q == null) return "";
            int left = Math.Max(0, q.dueDay - c.day);
            string tail = $"（剩 {left} 日 · 赏 {q.rewardGold}资/声望+{q.rewardRenown}/好感+{q.rewardRelation}）";
            if (q.readyToTurnIn) return $"<color=#7BE0B8>【已完成】</color>向{q.giverName}复命领赏！{tail}";
            return q.kind switch
            {
                QuestKind.MarketCorner => $"在<b>{q.targetCityName}</b>西市购入【{CampaignCatalog.Wares[(int)q.targetGood].Name}】 {q.progress}/{q.targetCount} {tail}",
                QuestKind.EliteReview => $"队伍中晋升并持有 T2+ 精锐士兵 {CountEliteTroops(c)}/{q.targetCount} 人后复命 {tail}",
                QuestKind.SupplyConvoy => $"携带至少 {q.targetCount} 份粮草抵达<b>{q.targetCityName}</b>交付（当前粮草 {c.player.food}）{tail}",
                QuestKind.BanditHunt => $"在大地图歼灭<b>{q.targetCityName}</b> {tail}",
                _ => $"将{q.giverName}密信送抵<b>{q.targetCityName}</b> {tail}"
            };
        }

        public static int CountEliteTroops(CampaignState c)
        {
            if (c?.player?.troops == null) return 0;
            int total = c.player.troops.Total;
            int militia = c.player.troops[TroopKind.Infantry] + c.player.troops[TroopKind.Cavalry] + c.player.troops[TroopKind.Archer];
            return Math.Max(0, total - militia);
        }

        public static string AcceptQuest(CampaignState c, LordData lord)
        {
            if (c == null || lord == null) return "";
            c.activeQuests ??= new List<ActiveQuest>();
            if (c.activeQuests.Count >= MaxActiveQuests) return $"同时最多承接 {MaxActiveQuests} 项领主委托。";
            if (FindQuestFromLord(c, lord.id) != null) return $"你已承接{lord.name}的委托。";
            if (GetRelation(c, lord.id) < -20) return $"{lord.name}对你怀有敌意，不愿托付任务。";
            var offer = GenerateOfferForLord(c, lord);
            if (offer == null) return "暂无可托付的事务。";
            c.activeQuests.Add(offer);
            return $"已接取【{offer.title}】！{DescribeQuest(c, offer)}";
        }

        public static string AbandonQuest(CampaignState c, string questId)
        {
            if (c?.activeQuests == null) return "";
            int idx = c.activeQuests.FindIndex(q => q.id == questId);
            if (idx < 0) return "";
            var q = c.activeQuests[idx];
            c.activeQuests.RemoveAt(idx);
            AddRelation(c, q.giverLordId, -6);
            return $"已放弃【{q.title}】，{q.giverName}好感 -6。";
        }

        public static string CompleteQuest(CampaignState c, ActiveQuest q)
        {
            if (c == null || q == null) return "";
            c.activeQuests.Remove(q);
            c.player.gold += q.rewardGold;
            c.renown += q.rewardRenown;
            AddRelation(c, q.giverLordId, q.rewardRelation);
            var qNotes = new List<string>();
            HeroProgressionSystem.GainSkillXp(c, HeroSkillKind.Leadership, 22, qNotes);
            HeroProgressionSystem.GainHeroXp(c, 40, qNotes);
            CampaignRules.AddNews(c, $"{c.player.name}完成{q.giverName}委托【{q.title}】。");
            string tail = qNotes.Count > 0 ? " " + string.Join(" ", qNotes) : "";
            return $"委托【{q.title}】完成！军资 +{q.rewardGold}、声望 +{q.rewardRenown}、{q.giverName}好感 +{q.rewardRelation}！{tail}";
        }

        public static string CheckQuestTurnIn(CampaignState c, LordData lord)
        {
            var q = FindQuestFromLord(c, lord.id);
            if (q == null) return "";
            if (q.kind == QuestKind.EliteReview && CountEliteTroops(c) >= q.targetCount)
                q.readyToTurnIn = true;
            return q.readyToTurnIn ? CompleteQuest(c, q) : "";
        }

        public static string OnTradeBought(CampaignState c, CityData city, GoodKind good, int qty)
        {
            if (c?.activeQuests == null || city == null || qty <= 0) return "";
            for (int i = c.activeQuests.Count - 1; i >= 0; i--)
            {
                var q = c.activeQuests[i];
                if (q.kind == QuestKind.MarketCorner && q.targetCityId == city.id && q.targetGood == good)
                {
                    q.progress += qty;
                    if (q.progress >= q.targetCount) return CompleteQuest(c, q);
                }
            }
            return "";
        }

        public static string OnCityVisited(CampaignState c, CityData city)
        {
            if (c?.activeQuests == null || city == null) return "";
            for (int i = c.activeQuests.Count - 1; i >= 0; i--)
            {
                var q = c.activeQuests[i];
                if (q.kind == QuestKind.DeliverMissive && q.targetCityId == city.id)
                    return CompleteQuest(c, q);
                if (q.kind == QuestKind.SupplyConvoy && q.targetCityId == city.id && c.player.food >= q.targetCount)
                {
                    c.player.food = Math.Max(0, c.player.food - q.targetCount);
                    return CompleteQuest(c, q);
                }
            }
            return "";
        }

        public static string OnBattleVictory(CampaignState c, EnemyParty enemy)
        {
            if (c?.activeQuests == null || enemy == null) return "";
            for (int i = c.activeQuests.Count - 1; i >= 0; i--)
            {
                var q = c.activeQuests[i];
                if (q.kind == QuestKind.BanditHunt && q.targetEnemyId == enemy.id)
                    return CompleteQuest(c, q);
            }
            return "";
        }

        public static string TickQuestsDaily(CampaignState c)
        {
            if (c?.activeQuests == null) return "";
            for (int i = c.activeQuests.Count - 1; i >= 0; i--)
            {
                var q = c.activeQuests[i];
                if (c.day > q.dueDay && !q.readyToTurnIn)
                {
                    c.activeQuests.RemoveAt(i);
                    AddRelation(c, q.giverLordId, -8);
                    return $"委托【{q.title}】已逾期失败，{q.giverName}好感 -8。";
                }
            }
            return "";
        }

        // -------------------- Captive Lords (Release / Ransom / Recruit) --------------------

        public static bool TryCaptureDefeatedLord(CampaignState c, LordData lord, List<string> reportLines)
        {
            if (c == null || lord == null) return false;
            c.captives ??= new List<CaptiveLordRecord>();
            if (c.captives.Exists(x => x.lordId == lord.id)) return false;

            // 75% base capture chance + Hero Medicine/Warden perk (100% if PrisonMgmt companion is in party!)
            int roll = Math.Abs((c.day * 73 + lord.id.GetHashCode()) % 100);
            int capChance = 75 + HeroProgressionSystem.ComputeBonuses(c).CaptureChanceBonusPct;
            if (!HasCompanionSkill(c, CompanionSkill.PrisonerMgmt) && roll >= capChance) return false;

            lord.capturedByPlayer = true;
            lord.recovery = 999;
            lord.troops = new Roster();
            c.captives.Add(new CaptiveLordRecord
            {
                lordId = lord.id,
                lordName = lord.name,
                faction = lord.faction,
                rank = lord.rank,
                capturedDay = c.day
            });
            reportLines?.Add($"生擒敌将【{lord.name}】！可在大地图左下「军团/俘虏」中释放、索赎或劝降。");
            CampaignRules.AddNews(c, $"{c.player.name}阵前生擒{lord.name}！");
            return true;
        }

        public static int RansomValue(CampaignState c, CaptiveLordRecord cap)
        {
            int baseVal = cap.rank switch
            {
                LordRank.King => 900,
                LordRank.Vizier => 600,
                _ => 380
            };
            float mult = (HasCompanionSkill(c, CompanionSkill.PrisonerMgmt) ? 1.30f : 1f)
                       * (1f + HeroProgressionSystem.ComputeBonuses(c).RansomBonusPct);
            return Mathf.RoundToInt(baseVal * mult);
        }

        public static string ReleaseCaptive(CampaignState c, string lordId)
        {
            if (c?.captives == null) return "";
            int idx = c.captives.FindIndex(x => x.lordId == lordId);
            if (idx < 0) return "";
            var cap = c.captives[idx];
            c.captives.RemoveAt(idx);
            var lord = c.officers.Find(o => o.id == lordId);
            if (lord != null) { lord.capturedByPlayer = false; lord.recovery = 3; }
            c.renown += 3;
            int rel = AddRelation(c, lordId, 18);
            CampaignRules.AddNews(c, $"{c.player.name}礼送俘将{cap.lordName}归国，名望大增。");
            return $"已释放【{cap.lordName}】！声望 +3，其好感 +18（当前 {rel:+0;-0;0}）。";
        }

        public static string RansomCaptive(CampaignState c, string lordId)
        {
            if (c?.captives == null) return "";
            int idx = c.captives.FindIndex(x => x.lordId == lordId);
            if (idx < 0) return "";
            var cap = c.captives[idx];
            c.captives.RemoveAt(idx);
            int gold = RansomValue(c, cap);
            c.player.gold += gold;
            var lord = c.officers.Find(o => o.id == lordId);
            if (lord != null) { lord.capturedByPlayer = false; lord.recovery = 4; }
            AddRelation(c, lordId, -4);
            return $"收到{cap.lordName}家族赎金 +{gold} 军资，已将其放还。";
        }

        public static string PersuadeCaptive(CampaignState c, string lordId)
        {
            if (c?.captives == null) return "";
            int idx = c.captives.FindIndex(x => x.lordId == lordId);
            if (idx < 0) return "";
            var cap = c.captives[idx];
            if (cap.rank == LordRank.King)
                return $"{cap.lordName}乃一国之君，宁死不降！只能释放或索取赎金。";
            int rel = GetRelation(c, lordId);
            if (rel < 10 && c.renown < 25)
                return $"劝降失败：{cap.lordName}对你不服（需好感 ≥ 10 或声望 ≥ 25，当前好感 {rel}、声望 {c.renown}）。";

            c.captives.RemoveAt(idx);
            var lord = c.officers.Find(o => o.id == lordId);
            if (lord != null)
            {
                lord.capturedByPlayer = false;
                lord.recovery = 1;
                if (c.hasPledge) lord.faction = c.pledge;
                lord.troops = CampaignRules.BuildMilitia(42);
            }
            AddRelation(c, lordId, 20);
            c.renown += 6;
            CampaignRules.AddNews(c, $"{cap.lordName}感念大义，弃暗投明归附{c.player.name}！");
            return $"劝降成功！【{cap.lordName}】已归顺我方阵营，声望 +6！";
        }

        // -------------------- Smart World-Map Lord AI (Avoid Strong / Chase Weak / Recruit / Siege) --------------------

        public static void DecideLordBehavior(CampaignState c, LordData lord, CityData nearestHome)
        {
            if (lord == null || lord.isPlayerClanParty) return;
            if (lord.recovery > 0 || lord.capturedByPlayer)
            {
                if (lord != null) lord.aiState = LordAiState.Recovery;
                return;
            }

            int myPower = lord.troops.Total;

            // 1. Threat Avoidance (Late-Eastern-Han / Bannerlord flee check):
            //    If a significantly stronger hostile army (enemy lord or hostile player) is within 115 map units, retreat to nearest home!
            float threatRadius = lord.personality == LordPersonality.Cunning ? 135f : (lord.personality == LordPersonality.Martial ? 85f : 110f);
            float fleeThreshold = lord.personality == LordPersonality.Martial ? 1.55f : 1.30f;
            bool threatened = false;

            if (c.hasPledge && c.pledge != lord.faction && c.player.troops.Total > myPower * fleeThreshold &&
                CampaignRules.Distance(lord.x, lord.y, c.player.x, c.player.y) <= threatRadius)
            {
                threatened = true;
            }
            if (!threatened)
            {
                for (int j = 0; j < c.officers.Count; j++)
                {
                    var other = c.officers[j];
                    if (other == lord || other.recovery > 0 || other.capturedByPlayer || other.faction == lord.faction) continue;
                    if (other.troops.Total > myPower * fleeThreshold &&
                        CampaignRules.Distance(lord.x, lord.y, other.x, other.y) <= threatRadius)
                    {
                        threatened = true;
                        break;
                    }
                }
            }
            if (threatened && nearestHome != null)
            {
                lord.aiState = LordAiState.Retreat;
                lord.destination = nearestHome.id;
                return;
            }

            // 2. Low-strength replenishment: head home to recruit when under 42 troops
            if (myPower < 42 && nearestHome != null)
            {
                lord.aiState = LordAiState.Recruit;
                lord.destination = nearestHome.id;
                return;
            }

            // 3. Aggressive intercept: Martial/Quarrelsome lords with strong armies hunt weaker enemy lords nearby
            if (myPower >= 52 && (lord.personality == LordPersonality.Martial || lord.personality == LordPersonality.Quarrelsome))
            {
                LordData prey = null;
                float bestPreyDist = 150f;
                for (int j = 0; j < c.officers.Count; j++)
                {
                    var o = c.officers[j];
                    if (o == lord || o.recovery > 0 || o.capturedByPlayer || o.faction == lord.faction) continue;
                    if (o.troops.Total > myPower * 0.78f) continue;
                    float d = CampaignRules.Distance(lord.x, lord.y, o.x, o.y);
                    if (d < bestPreyDist) { bestPreyDist = d; prey = o; }
                }
                if (prey != null)
                {
                    lord.aiState = LordAiState.Campaign;
                    if (!string.IsNullOrEmpty(prey.destination)) lord.destination = prey.destination;
                    return;
                }
            }

            // 4. Siege / Expansion: pick best enemy city with achievable garrison
            if (myPower >= 54)
            {
                CityData prev = c.cities.Find(t => t.id == lord.destination && t.faction != lord.faction);
                if (prev != null && myPower >= prev.garrison * 0.75f)
                {
                    lord.aiState = LordAiState.Siege;
                    return;
                }
                CityData bestEnemy = null;
                float bestScore = float.MaxValue;
                for (int k = 0; k < c.cities.Count; k++)
                {
                    CityData t = c.cities[k];
                    if (t.faction == lord.faction) continue;
                    float score = CampaignRules.Distance(t.x, t.y, lord.x, lord.y) + t.garrison * 1.9f * (1f + CampaignRules.WallBonus(t.id) / 100f);
                    if (score < bestScore) { bestScore = score; bestEnemy = t; }
                }
                if (bestEnemy != null)
                {
                    lord.aiState = LordAiState.Siege;
                    lord.destination = bestEnemy.id;
                    return;
                }
            }

            // 5. Fallback: patrol own realm settlements
            lord.aiState = LordAiState.Patrol;
            if (nearestHome != null) lord.destination = nearestHome.id;
        }
    }
}
