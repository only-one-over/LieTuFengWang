using System;
using System.Collections.Generic;
using UnityEngine;

namespace RiverMarch.Campaign
{
    public enum CompanionAssignmentKind
    {
        InPlayerParty = 0,
        LeadingClanParty = 1,
        GoverningCity = 2,
        LeadingCaravan = 3
    }

    public sealed class NpcClanInfo
    {
        public string ClanName;
        public FactionId Faction;
        public List<NobleProfile> Members = new();
    }

    /// <summary>
    /// Bannerlord-inspired streamlined Clan System:
    /// - Clan Tier (0..5) driven by renown (unlocks troop capacity, companion slots, and autonomous Clan Parties)
    /// - Companion role management: In Player Party / Autonomous WorldMap Clan Party / Owned City Governor
    /// - 16 NPC Noble Clans with kinship relation ripples, Marriage/Sworn Oath bonds, and whole-clan recruitment.
    /// </summary>
    public static class ClanSystem
    {
        public const int DispatchPartyCost = 250;
        public const int BondCeremonyCost = 500;
        public static readonly int[] TierRenownReq = { 0, 15, 40, 80, 140, 220 };
        public static readonly int[] TierTroopBonus = { 0, 15, 30, 50, 75, 100 };
        public static readonly string[] TierTitles = { "无名游骑", "初立门户", "声震一郡", "名门望族", "霸主豪强", "王佐之族" };
        public static readonly string[] PresetClanNames = { "玄羽氏", "破军氏", "苍狼氏", "星冠氏", "龙骧氏", "绯月氏" };

        private static List<NpcClanInfo> _cachedNpcClans;

        public static void Ensure(CampaignState c)
        {
            if (c == null) return;
            c.clan ??= new PlayerClanData();
            c.clan.Ensure();
            if (c.cities != null)
            {
                for (int i = 0; i < c.cities.Count; i++)
                {
                    var city = c.cities[i];
                    if (city == null) continue;
                    city.governorCompanionId ??= "";
                    // Clear stale governor if city lost player ownership or companion no longer hired
                    if (!string.IsNullOrEmpty(city.governorCompanionId))
                    {
                        bool valid = city.playerOwned && c.hiredCompanions != null && c.hiredCompanions.Contains(city.governorCompanionId);
                        if (!valid) city.governorCompanionId = "";
                    }
                }
            }
        }

        // -------------------- Clan Tier & Bonuses --------------------

        public static int GetTier(CampaignState c)
        {
            int renown = c != null ? c.renown : 0;
            int tier = 0;
            for (int i = TierRenownReq.Length - 1; i >= 0; i--)
            {
                if (renown >= TierRenownReq[i]) { tier = i; break; }
            }
            return tier;
        }

        public static string GetTierTitle(CampaignState c) => TierTitles[Mathf.Clamp(GetTier(c), 0, TierTitles.Length - 1)];

        public static int NextTierRenown(CampaignState c)
        {
            int t = GetTier(c);
            return t + 1 < TierRenownReq.Length ? TierRenownReq[t + 1] : TierRenownReq[TierRenownReq.Length - 1];
        }

        public static int MaxClanParties(CampaignState c)
        {
            int t = GetTier(c);
            return t >= 4 ? 3 : (t >= 2 ? 2 : 1);
        }

        public static int MaxCompanions(CampaignState c) =>
            Math.Min(NobleSystem.Companions.Length, 5 + GetTier(c));

        public static int TroopCapacityBonus(CampaignState c)
        {
            if (c == null) return 0;
            Ensure(c);
            int tierBonus = TierTroopBonus[Mathf.Clamp(GetTier(c), 0, TierTroopBonus.Length - 1)];
            int spouseBonus = !string.IsNullOrEmpty(c.clan.spouseLordId) ? 15 : 0;
            int swornBonus = (c.clan.swornLordIds != null ? c.clan.swornLordIds.Count : 0) * 8;
            return tierBonus + spouseBonus + swornBonus;
        }

        public static int CountActiveClanParties(CampaignState c)
        {
            if (c?.officers == null) return 0;
            int count = 0;
            for (int i = 0; i < c.officers.Count; i++)
                if (c.officers[i].isPlayerClanParty) count++;
            return count;
        }

        public static int CountGovernedCities(CampaignState c)
        {
            if (c?.cities == null) return 0;
            int count = 0;
            for (int i = 0; i < c.cities.Count; i++)
                if (c.cities[i].playerOwned && !string.IsNullOrEmpty(c.cities[i].governorCompanionId)) count++;
            return count;
        }

        public static int CountPlayerOwnedCities(CampaignState c)
        {
            if (c?.cities == null) return 0;
            int count = 0;
            for (int i = 0; i < c.cities.Count; i++)
                if (c.cities[i].playerOwned) count++;
            return count;
        }

        public static string CycleClanName(CampaignState c)
        {
            if (c == null) return "";
            Ensure(c);
            int idx = Array.IndexOf(PresetClanNames, c.clan.clanName);
            c.clan.clanName = PresetClanNames[(idx + 1) % PresetClanNames.Length];
            return $"家族旗号已更名为【{c.clan.clanName}】！";
        }

        // -------------------- Companion Roles (Party / Clan Party / Governor) --------------------

        public static LordData FindClanPartyByCompanion(CampaignState c, string compId)
        {
            if (c?.officers == null || string.IsNullOrEmpty(compId)) return null;
            for (int i = 0; i < c.officers.Count; i++)
            {
                var l = c.officers[i];
                if (l.isPlayerClanParty && l.leaderCompanionId == compId) return l;
            }
            return null;
        }

        public static CityData FindGovernedCityByCompanion(CampaignState c, string compId)
        {
            if (c?.cities == null || string.IsNullOrEmpty(compId)) return null;
            for (int i = 0; i < c.cities.Count; i++)
            {
                if (c.cities[i].governorCompanionId == compId) return c.cities[i];
            }
            return null;
        }

        public static CompanionAssignmentKind GetCompanionAssignment(CampaignState c, string compId)
        {
            if (FindClanPartyByCompanion(c, compId) != null) return CompanionAssignmentKind.LeadingClanParty;
            if (FindGovernedCityByCompanion(c, compId) != null) return CompanionAssignmentKind.GoverningCity;
            if (EconomySystem.FindClanCaravanByCompanion(c, compId) != null) return CompanionAssignmentKind.LeadingCaravan;
            return CompanionAssignmentKind.InPlayerParty;
        }

        public static bool IsCompanionInPlayerParty(CampaignState c, string compId) =>
            c?.hiredCompanions != null
            && c.hiredCompanions.Contains(compId)
            && GetCompanionAssignment(c, compId) == CompanionAssignmentKind.InPlayerParty;

        public static string DispatchClanParty(CampaignState c, string compId)
        {
            if (c == null || string.IsNullOrEmpty(compId)) return "";
            Ensure(c);
            var def = NobleSystem.FindCompanion(compId);
            if (def == null || c.hiredCompanions == null || !c.hiredCompanions.Contains(compId))
                return "该同伴尚未加入家族。";
            var role = GetCompanionAssignment(c, compId);
            if (role == CompanionAssignmentKind.LeadingClanParty) return $"{def.Name}已在统领家族分队。";
            if (role == CompanionAssignmentKind.GoverningCity) return $"{def.Name}正担任城池总督，请先召回。";
            if (role == CompanionAssignmentKind.LeadingCaravan) return $"{def.Name}正在率领家族商队跑商，请先召回。";

            int maxParties = MaxClanParties(c);
            if (CountActiveClanParties(c) >= maxParties)
                return $"当前家族阶位最多同时派出 {maxParties} 支分队（提升声望升阶可解锁更多）。";
            if (c.player.gold < DispatchPartyCost)
                return $"军资不足，组建家族分队需 {DispatchPartyCost} 资（自动征召 28 名部曲）。";

            c.player.gold -= DispatchPartyCost;
            float sx = c.player.x + 24f;
            float sy = c.player.y + 16f;
            CampaignRules.SnapToSafeLand(c, ref sx, ref sy, 10f, 32f);

            var troops = CampaignRules.BuildMilitia(28);
            troops[TroopKind.Guard] = Math.Max(2, troops[TroopKind.Guard]);
            FactionId fac = c.hasPledge ? c.pledge : FactionId.Shu;

            var party = new LordData
            {
                id = "clan_party_" + compId,
                name = $"{c.clan.clanName}·{def.Name}",
                faction = fac,
                personality = LordPersonality.GoodNatured,
                rank = LordRank.Lord,
                specialty = def.Branch == Branch.Cavalry ? LordSpecialty.Cavalry : (def.Branch == Branch.Archer ? LordSpecialty.Ranged : LordSpecialty.Infantry),
                aiState = LordAiState.Patrol,
                homeCityId = c.cities.Find(t => t.playerOwned)?.id ?? (c.cities.Count > 0 ? c.cities[0].id : ""),
                appearanceSeed = def.AppearanceSeed,
                isFemale = def.IsFemale,
                isPlayerClanParty = true,
                leaderCompanionId = compId,
                clanStance = ClanPartyStance.Patrol,
                x = sx,
                y = sy,
                troops = troops,
                destination = c.cities.Find(t => t.playerOwned)?.id ?? (c.cities.Count > 0 ? c.cities[0].id : "")
            };
            c.officers.Add(party);
            CampaignRules.AddNews(c, $"{c.clan.clanName}委派{def.Name}率领家族分队（{troops.Total}人）出征巡防！");
            return $"已委派【{def.Name}】组建家族分队（28 兵）出征！在大地图可随时切换护卫/巡逻或召回。";
        }

        public static string RecallClanParty(CampaignState c, string compId)
        {
            if (c?.officers == null || string.IsNullOrEmpty(compId)) return "";
            var party = FindClanPartyByCompanion(c, compId);
            if (party == null) return "未找到该同伴统领的家族分队。";

            int slots = Math.Max(0, CampaignRules.TroopCapacity(c) - c.player.troops.Total);
            int absorbed = 0;
            for (int i = 0; i < CampaignConstants.TroopKindCount && slots > 0; i++)
            {
                var k = (TroopKind)i;
                int move = Math.Min(party.troops[k], slots);
                c.player.troops[k] += move;
                absorbed += move;
                slots -= move;
            }
            c.officers.Remove(party);
            var def = NobleSystem.FindCompanion(compId);
            return $"已召回【{def?.Name ?? compId}】归队！" + (absorbed > 0 ? $"其麾下 {absorbed} 名士兵并入本阵。" : "本阵编制已满，余部已就地解散。");
        }

        public static string ToggleClanPartyStance(CampaignState c, string compId)
        {
            var party = FindClanPartyByCompanion(c, compId);
            if (party == null) return "未找到该家族分队。";
            party.clanStance = party.clanStance == ClanPartyStance.Patrol ? ClanPartyStance.EscortPlayer : ClanPartyStance.Patrol;
            return party.clanStance == ClanPartyStance.EscortPlayer
                ? $"{party.name}已切换为【随军护卫】，将紧随主公行军！"
                : $"{party.name}已切换为【巡逻清剿】，将自主巡防并清剿匪患！";
        }

        public static string AssignGovernor(CampaignState c, string compId, string cityId)
        {
            if (c == null || string.IsNullOrEmpty(compId) || string.IsNullOrEmpty(cityId)) return "";
            Ensure(c);
            var def = NobleSystem.FindCompanion(compId);
            if (def == null || c.hiredCompanions == null || !c.hiredCompanions.Contains(compId))
                return "该同伴不在家族中。";
            CityData city = c.cities.Find(t => t.id == cityId);
            if (city == null || !city.playerOwned)
                return "只能在主角拥有的领地任命总督。";
            var role = GetCompanionAssignment(c, compId);
            if (role == CompanionAssignmentKind.LeadingClanParty)
                return $"{def.Name}正在外领军，请先召回分队再任命总督。";
            if (role == CompanionAssignmentKind.LeadingCaravan)
                return $"{def.Name}正在外率领家族商队，请先召回商队再任命总督。";
            if (role == CompanionAssignmentKind.GoverningCity)
                RecallGovernorByCompanion(c, compId);

            city.governorCompanionId = compId;
            CampaignRules.AddNews(c, $"{c.clan.clanName}任命{def.Name}为{city.name}总督。");
            return $"已任命【{def.Name}】为{city.name}总督（每日税银 +35%、粮产 +4、守军恢复 +3，税款自动入库）！";
        }

        public static string RecallGovernor(CampaignState c, string cityId)
        {
            if (c?.cities == null) return "";
            CityData city = c.cities.Find(t => t.id == cityId);
            if (city == null || string.IsNullOrEmpty(city.governorCompanionId)) return "该城当前无总督。";
            var def = NobleSystem.FindCompanion(city.governorCompanionId);
            city.governorCompanionId = "";
            return $"已免去【{def?.Name ?? "总督"}】的{city.name}总督职务，其已返回主公队伍。";
        }

        public static string RecallGovernorByCompanion(CampaignState c, string compId)
        {
            var city = FindGovernedCityByCompanion(c, compId);
            return city != null ? RecallGovernor(c, city.id) : "";
        }

        public static bool HasGovernor(CityData city) =>
            city != null && city.playerOwned && !string.IsNullOrEmpty(city.governorCompanionId);

        public static void CleanupCompanionAssignments(CampaignState c, string compId)
        {
            if (c == null || string.IsNullOrEmpty(compId)) return;
            var party = FindClanPartyByCompanion(c, compId);
            if (party != null) c.officers.Remove(party);
            var city = FindGovernedCityByCompanion(c, compId);
            if (city != null) city.governorCompanionId = "";
            var caravan = EconomySystem.FindClanCaravanByCompanion(c, compId);
            if (caravan != null && c.traders != null) c.traders.Remove(caravan);
        }

        // -------------------- 16 NPC Noble Clans: Kinship Ripple, Marriage/Oath & Recruitment --------------------

        public static List<NpcClanInfo> GetAllNpcClans()
        {
            if (_cachedNpcClans != null) return _cachedNpcClans;
            var map = new Dictionary<string, NpcClanInfo>(StringComparer.Ordinal);
            var list = new List<NpcClanInfo>();
            for (int i = 0; i < NobleSystem.Profiles.Length; i++)
            {
                var p = NobleSystem.Profiles[i];
                string cname = string.IsNullOrEmpty(p.ClanName) ? "游方豪族" : p.ClanName;
                if (!map.TryGetValue(cname, out var info))
                {
                    info = new NpcClanInfo { ClanName = cname, Faction = p.Faction };
                    map[cname] = info;
                    list.Add(info);
                }
                info.Members.Add(p);
            }
            _cachedNpcClans = list;
            return _cachedNpcClans;
        }

        public static string GetLordClanName(string lordId)
        {
            var p = NobleSystem.FindProfile(lordId);
            return p != null && !string.IsNullOrEmpty(p.ClanName) ? p.ClanName : "";
        }

        public static int GetClanAverageRelation(CampaignState c, string clanName)
        {
            if (c == null || string.IsNullOrEmpty(clanName)) return 0;
            int sum = 0, cnt = 0;
            for (int i = 0; i < NobleSystem.Profiles.Length; i++)
            {
                var p = NobleSystem.Profiles[i];
                if (p.ClanName == clanName)
                {
                    sum += NobleSystem.GetRelation(c, p.Id);
                    cnt++;
                }
            }
            return cnt > 0 ? Mathf.RoundToInt((float)sum / cnt) : 0;
        }

        public static void ApplyClanKinshipRipple(CampaignState c, string sourceLordId, int delta)
        {
            if (c == null || Math.Abs(delta) < 4) return;
            string clan = GetLordClanName(sourceLordId);
            if (string.IsNullOrEmpty(clan)) return;
            int ripple = delta > 0 ? Math.Max(1, Mathf.RoundToInt(delta * 0.30f)) : Math.Min(-1, Mathf.RoundToInt(delta * 0.30f));
            for (int i = 0; i < NobleSystem.Profiles.Length; i++)
            {
                var p = NobleSystem.Profiles[i];
                if (p.Id == sourceLordId || p.ClanName != clan) continue;
                NobleSystem.AddRelation(c, p.Id, ripple, rippleClan: false);
            }
        }

        public static bool IsBondedLord(CampaignState c, string lordId)
        {
            if (c?.clan == null || string.IsNullOrEmpty(lordId)) return false;
            return c.clan.spouseLordId == lordId || (c.clan.swornLordIds != null && c.clan.swornLordIds.Contains(lordId));
        }

        public static string FormClanBond(CampaignState c, LordData lord, bool asMarriage)
        {
            if (c == null || lord == null || lord.isPlayerClanParty) return "";
            Ensure(c);
            if (lord.rank == LordRank.King) return "一国之君不可轻易联姻或结义入族。";
            if (IsBondedLord(c, lord.id)) return $"你已与{lord.name}结为家族至亲！";
            if (asMarriage && !string.IsNullOrEmpty(c.clan.spouseLordId))
                return $"已有配偶【{c.clan.spouseName}】，可改选「结义入族」。";
            if (!asMarriage && c.clan.swornLordIds.Count >= 3)
                return "家族结义至交已达上限（3 位）。";

            int rel = NobleSystem.GetRelation(c, lord.id);
            if (rel < 30) return $"需与{lord.name}好感达到 30（挚友）方可结亲/结义（当前 {rel}）。";

            int cost = rel >= 60 ? 0 : BondCeremonyCost;
            if (c.player.gold < cost) return $"筹备礼金需 {cost} 军资（好感 ≥ 60 可免礼金）。";
            c.player.gold -= cost;

            if (asMarriage)
            {
                c.clan.spouseLordId = lord.id;
                c.clan.spouseName = lord.name;
            }
            else
            {
                c.clan.swornLordIds.Add(lord.id);
            }

            string clanName = GetLordClanName(lord.id);
            if (!string.IsNullOrEmpty(clanName))
            {
                for (int i = 0; i < NobleSystem.Profiles.Length; i++)
                    if (NobleSystem.Profiles[i].ClanName == clanName)
                        NobleSystem.AddRelation(c, NobleSystem.Profiles[i].Id, 18, rippleClan: false);
            }
            c.renown += 8;
            string kindStr = asMarriage ? "联姻成婚" : "义结金兰";
            CampaignRules.AddNews(c, $"{c.clan.clanName}与{clanName}（{lord.name}）{kindStr}，声名大振！");
            return $"与【{lord.name}】{kindStr}成功！全族好感 +18、声望 +8、永久带兵上限 +{(asMarriage ? 15 : 8)}！";
        }

        public static string RecruitNpcClan(CampaignState c, LordData lord)
        {
            if (c == null || lord == null || lord.isPlayerClanParty) return "";
            Ensure(c);
            string clanName = GetLordClanName(lord.id);
            if (string.IsNullOrEmpty(clanName)) return "该领主无所属贵族家族。";
            if (c.clan.recruitedClans.Contains(clanName)) return $"【{clanName}】已归附我方家族！";

            // Cannot recruit a royal house while their king is still active in it
            for (int i = 0; i < NobleSystem.Profiles.Length; i++)
            {
                if (NobleSystem.Profiles[i].ClanName == clanName && NobleSystem.Profiles[i].Rank == LordRank.King)
                    return $"【{clanName}】乃一国王室宗亲，誓死效忠其国，无法招安！";
            }

            int reqRel = IsBondedLord(c, lord.id) ? 35 : 45;
            int rel = NobleSystem.GetRelation(c, lord.id);
            if (rel < reqRel) return $"需与{lord.name}好感 ≥ {reqRel} 方可招安整族（当前 {rel}）。";
            if (GetTier(c) < 2 && CountPlayerOwnedCities(c) < 1)
                return "需家族阶位 ≥ 2 阶（声望 40）或拥有至少 1 座己方领地方可招安贵族家族。";

            FactionId targetFaction = c.hasPledge ? c.pledge : FactionId.Shu;
            int switched = 0;
            for (int i = 0; i < c.officers.Count; i++)
            {
                var o = c.officers[i];
                if (o.isPlayerClanParty) continue;
                if (GetLordClanName(o.id) == clanName)
                {
                    o.faction = targetFaction;
                    o.capturedByPlayer = false;
                    if (o.recovery > 1) o.recovery = 0;
                    if (o.troops.Total < 35) o.troops = CampaignRules.BuildMilitia(45);
                    NobleSystem.AddRelation(c, o.id, 20, rippleClan: false);
                    switched++;
                }
            }
            c.clan.recruitedClans.Add(clanName);
            c.renown += 12;
            CampaignRules.AddNews(c, $"【{clanName}】全族 {switched} 位领主倾心归附{c.clan.clanName}！");
            return $"招安成功！【{clanName}】全族 {switched} 位领主已倒戈归附我方阵营，声望 +12！";
        }

        // -------------------- Daily Clan Simulation (Governors + Autonomous Clan Parties) --------------------

        public static string TickDaily(CampaignState c)
        {
            if (c == null) return "";
            Ensure(c);

            int totalIncome = 0;
            var notes = new List<string>();

            // 1. Governed player-owned cities: bonus garrison + auto-collect daily tax to player gold
            for (int i = 0; i < c.cities.Count; i++)
            {
                var city = c.cities[i];
                if (!HasGovernor(city)) continue;
                city.garrison = Math.Min(180, city.garrison + 3);
                if (city.revenue > 0)
                {
                    totalIncome += city.revenue;
                    c.player.gold += city.revenue;
                    city.revenue = 0;
                }
            }

            // 2. Player Clan Parties: patrol, hunt bandits, replenish, earn dividend
            for (int i = 0; i < c.officers.Count; i++)
            {
                var party = c.officers[i];
                if (!party.isPlayerClanParty) continue;

                if (party.recovery > 0)
                {
                    party.recovery--;
                    if (party.recovery == 0)
                    {
                        party.x = c.player.x + 20f;
                        party.y = c.player.y + 12f;
                        party.troops = CampaignRules.BuildMilitia(24);
                    }
                    continue;
                }

                // Daily patrol dividend + periodic renown
                c.player.gold += 20;
                totalIncome += 20;
                if (c.day % 3 == 0) c.renown += 1;

                // Autonomous bandit hunt in Patrol stance
                if (party.clanStance == ClanPartyStance.Patrol && c.enemies != null)
                {
                    for (int e = c.enemies.Count - 1; e >= 0; e--)
                    {
                        var band = c.enemies[e];
                        if (CampaignRules.Distance(party.x, party.y, band.x, band.y) <= 52f && party.troops.Total >= band.troops.Total)
                        {
                            int loss = Math.Max(1, band.troops.Total / 3);
                            party.troops = CampaignRules.BuildMilitia(Math.Max(12, party.troops.Total - loss));
                            c.enemies.RemoveAt(e);
                            c.player.gold += 120;
                            totalIncome += 120;
                            c.renown += 2;
                            c.victories++;
                            string msg = $"家族分队【{party.name}】清剿了{band.name}！军资 +120、声望 +2。";
                            CampaignRules.AddNews(c, msg);
                            notes.Add(msg);
                            break;
                        }
                    }
                }

                // Replenish gently when near friendly settlement
                if (party.troops.Total < 44)
                {
                    CityData near = c.cities.Find(t => !CampaignRules.IsHostile(c, t) && CampaignRules.Distance(party.x, party.y, t.x, t.y) <= 55f);
                    if (near != null)
                        party.troops = CampaignRules.BuildMilitia(Math.Min(44, party.troops.Total + 4));
                }

                // Choose next AI destination
                if (party.clanStance == ClanPartyStance.EscortPlayer)
                {
                    party.aiState = LordAiState.Patrol;
                    CityData nearPlayer = null;
                    float bestD = float.MaxValue;
                    for (int k = 0; k < c.cities.Count; k++)
                    {
                        float d = CampaignRules.Distance(c.player.x, c.player.y, c.cities[k].x, c.cities[k].y);
                        if (d < bestD) { bestD = d; nearPlayer = c.cities[k]; }
                    }
                    if (nearPlayer != null) party.destination = nearPlayer.id;
                }
                else
                {
                    party.aiState = LordAiState.Campaign;
                    CityData owned = c.cities.Find(t => t.playerOwned && t.id != party.destination)
                                  ?? c.cities.Find(t => !CampaignRules.IsHostile(c, t) && t.id != party.destination)
                                  ?? (c.cities.Count > 0 ? c.cities[0] : null);
                    if (owned != null && (string.IsNullOrEmpty(party.destination) || CampaignRules.Distance(party.x, party.y, owned.x, owned.y) > 20f))
                    {
                        CityData curDest = c.cities.Find(t => t.id == party.destination);
                        if (curDest == null || CampaignRules.Distance(party.x, party.y, curDest.x, curDest.y) <= 24f)
                            party.destination = owned.id;
                    }
                }
            }

            c.clan.dailyClanIncome = totalIncome;
            return notes.Count > 0 ? string.Join(" ", notes) : "";
        }
    }
}
