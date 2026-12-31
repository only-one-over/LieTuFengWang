using System;
using System.Collections.Generic;
using RiverMarch.City;
using UnityEngine;

namespace RiverMarch.Campaign
{
    /// <summary>
    /// Complete pure-data campaign simulation rules ported from E:\game\src\rules\*.ts.
    /// Zero Unity scene coupling; safe to execute in headless tests and runtime scenes alike.
    /// </summary>
    public static class CampaignRules
    {
        public static CampaignState CreateInitialCampaign(PlayerCulture culture, HeroCreationBuild build = null)
        {
            CultureDef cd = HeroProgressionSystem.GetCulture(culture);
            CampaignState c = CreateInitialCampaign(cd.OfficerFallbackIndex);
            c.playerCulture = culture;
            c.player.troops = Roster.Create(cd.StartInfantry, cd.StartCavalry, cd.StartArcher);
            c.news.Insert(0, $"出身【{cd.Name}】文化（{cd.BonusSummary}），整军起兵于诸境大陆！");
            HeroProgressionSystem.ApplyCreationBuild(c, culture, build);
            return c;
        }

        public static CampaignState CreateInitialCampaign(int officerIndex = 0)
        {
            OfficerDef off = CampaignCatalog.Officers[Mathf.Clamp(officerIndex, 0, CampaignCatalog.Officers.Length - 1)];
            var c = new CampaignState
            {
                version = CampaignSave.CurrentVersion,
                day = 1,
                hasPledge = false,
                pledge = FactionId.Shu,
                renown = 0,
                deliveries = 0,
                invitations = 0,
                training = 6,
                profit = 0,
                victories = 0,
                elapsed = 0f,
                report = "",
                contractEnemyId = "",
                paused = false,
                cargo = new CargoInventory(),
                basis = new CargoInventory(),
                bag = ItemBag.CreateDefault(),
                worn = new Outfit { weaponId = "sword_t1", shieldId = "shield_t1", armorId = "armor_t1" },
                shipment = new ShipmentContract(),
                news = new List<string> { "旧王崩，四境裂。圣冠、曜石、绯岚、霜牙并立争锋。" },
                player = new PartyState
                {
                    name = off.Army,
                    x = 1120f,
                    y = 560f,
                    gold = 550,
                    food = 80,
                    morale = 88,
                    troops = Roster.Create(off.StartInfantry, off.StartCavalry, off.StartArcher)
                }
            };

            // 32-node expanded fantasy continent (2200x1240):
            // 0-7: 8 Major Cities | 8-15: 8 Castles | 16-27: 12 Villages | 28-31: 4 Ancient Relics
            c.cities = new List<CityData>
            {
                // 0-7: Major Cities (far apart across 4 biomes)
                MakeNode("crownhold",   "圣冠堡",   FactionId.Wei,    SettlementKind.City,    1060f, 515f, 135),
                MakeNode("ironhaven",   "铁卫港",   FactionId.Wei,    SettlementKind.City,    1620f, 480f, 120),
                MakeNode("obsidian",    "曜石都",   FactionId.Shu,    SettlementKind.City,     460f, 945f, 130),
                MakeNode("stonegate",   "石扉关",   FactionId.Shu,    SettlementKind.City,     420f, 520f, 115),
                MakeNode("crimsonvale", "绯岚谷",   FactionId.Wu,     SettlementKind.City,    1460f, 940f, 128),
                MakeNode("tidewatch",   "汐见城",   FactionId.Wu,     SettlementKind.City,    1860f, 760f, 118),
                MakeNode("frostfang",   "霜牙堡",   FactionId.Bandit, SettlementKind.City,    1280f, 170f, 112),
                MakeNode("ashhearth",   "灰烬寨",   FactionId.Bandit, SettlementKind.City,     680f, 220f, 108),

                // 8-15: Strategic Castles between Major Cities
                MakeNode("bridgekeep",  "断桥堡",   FactionId.Wei,    SettlementKind.Castle,  1280f, 640f, 76),
                MakeNode("amberwall",   "琥珀关",   FactionId.Wei,    SettlementKind.Castle,  1480f, 680f, 72),
                MakeNode("highridge",   "高岭哨",   FactionId.Shu,    SettlementKind.Castle,   740f, 660f, 74),
                MakeNode("riverfort",   "河湾寨",   FactionId.Shu,    SettlementKind.Castle,   960f, 820f, 70),
                MakeNode("redmaple",    "红枫垒",   FactionId.Wu,     SettlementKind.Castle,  1640f, 860f, 76),
                MakeNode("mistkeep",    "雾隐砦",   FactionId.Wu,     SettlementKind.Castle,  1240f, 880f, 70),
                MakeNode("wolffort",    "狼脊堡",   FactionId.Bandit, SettlementKind.Castle,  1120f, 300f, 68),
                MakeNode("sunspire",    "日冕塔堡", FactionId.Wei,    SettlementKind.Castle,   920f, 412f, 72),

                // 16-27: Rural Villages providing supply, trade goods & recruits
                MakeNode("wheatvale",   "金麦村",   FactionId.Wei,    SettlementKind.Village, 1220f, 510f, 32),
                MakeNode("millbrook",   "磨溪镇",   FactionId.Wei,    SettlementKind.Village, 1430f, 520f, 30),
                MakeNode("oakrest",     "橡憩村",   FactionId.Wei,    SettlementKind.Village, 1200f, 786f, 28),
                MakeNode("ferryport",   "长渡村",   FactionId.Wu,     SettlementKind.Village, 1600f, 620f, 30),
                MakeNode("redclay",     "赤土聚落", FactionId.Bandit, SettlementKind.Village,  520f, 392f, 26),
                MakeNode("pinehollow",  "松谷村",   FactionId.Shu,    SettlementKind.Village,  580f, 720f, 32),
                MakeNode("silkmist",    "雾丝村",   FactionId.Shu,    SettlementKind.Village,  720f, 940f, 30),
                MakeNode("teaslope",    "岚茶村",   FactionId.Wu,     SettlementKind.Village, 1580f, 980f, 28),
                MakeNode("saltmarsh",   "盐滩渔村", FactionId.Wei,    SettlementKind.Village, 1780f, 562f, 28),
                MakeNode("furcamp",     "毛皮营地", FactionId.Bandit, SettlementKind.Village, 1020f, 210f, 24),
                MakeNode("coldspring",  "寒泉村",   FactionId.Bandit, SettlementKind.Village,  840f, 198f, 24),
                MakeNode("emberwell",   "炭井村",   FactionId.Bandit, SettlementKind.Village,  860f, 460f, 26),

                // 28-31: Low-Magic Ancient Relic Sites
                MakeNode("relic_crown",    "星陨祭坛",   FactionId.Wei,    SettlementKind.Relic, 1340f, 420f, 45),
                MakeNode("relic_obsidian", "曜石方尖碑", FactionId.Shu,    SettlementKind.Relic,  660f, 820f, 45),
                MakeNode("relic_crimson",  "绯樱神柱",   FactionId.Wu,     SettlementKind.Relic, 1380f, 1040f, 45),
                MakeNode("relic_frost",    "霜语石环",   FactionId.Bandit, SettlementKind.Relic, 1180f, 110f, 45),
            };
            for (int i = 0; i < c.cities.Count; i++) EnsureStores(c.cities[i]);

            c.officers = NobleSystem.CreateInitialLords(c);
            NobleSystem.EnsureState(c);
            HeroProgressionSystem.Ensure(c, officerIndex);
            ClanSystem.Ensure(c);
            EconomySystem.EnsureTraders(c);

            var black = Roster.Create(7, 5, 3);
            black[TroopKind.Cataphract] = 1;
            var river = Roster.Create(9, 2, 6);
            river[TroopKind.Runner] = 3;
            river[TroopKind.Sharpshooter] = 2;

            c.enemies = new List<EnemyParty>
            {
                new() { id = "yellow", name = "荒原掠夺者", x =  960f, y = 560f, troops = Roster.Create(8, 0, 2) },
                new() { id = "black",  name = "霜牙劫掠团", x = 1420f, y = 210f, troops = black },
                new() { id = "river",  name = "断桥私掠帮", x = 1380f, y = 685f, troops = river },
            };

            // Enforce safe dry-land spawns clear of rivers and settlement plinths
            for (int i = 0; i < c.officers.Count; i++)
            {
                float lx = c.officers[i].x, ly = c.officers[i].y;
                SnapToSafeLand(c, ref lx, ref ly, 12f, 58f);
                c.officers[i].x = lx; c.officers[i].y = ly;
            }
            for (int i = 0; i < c.enemies.Count; i++)
            {
                float ex = c.enemies[i].x, ey = c.enemies[i].y;
                SnapToSafeLand(c, ref ex, ref ey, 14f, 64f);
                c.enemies[i].x = ex; c.enemies[i].y = ey;
                c.enemies[i].targetX = ex; c.enemies[i].targetY = ey;
                c.enemies[i].banditKind = i == 0 ? BanditArchetype.Looters : (i == 1 ? BanditArchetype.SteppeRaiders : BanditArchetype.ForestBandits);
                c.enemies[i].speed = BanditEcologySystem.GetInfo(c.enemies[i].banditKind).BaseSpeed;
            }

            foreach (var party in c.enemies) TroopKit.Reinforce(party.troops,FactionId.Bandit,false);
            BanditEcologySystem.InitializeEcology(c);
            ProvisionSystem.EnsurePlayerProvisions(c);
            ArmorySystem.Sanitize(c);
            return c;
        }

        private static CityData MakeNode(string id, string name, FactionId faction, SettlementKind kind, float x, float y, int garrison) => new()
        {
            id = id, name = name, faction = faction, kind = kind, x = x, y = y, garrison = garrison
        };

        // -------------------- World & Faction Helpers --------------------

        public static void AddNews(CampaignState c, string message)
        {
            if (c == null || string.IsNullOrEmpty(message)) return;
            c.news.Insert(0, $"第{c.day}日　{message}");
            if (c.news.Count > 8) c.news.RemoveRange(8, c.news.Count - 8);
        }

        public static Roster BuildMilitia(int n)
        {
            n = Math.Max(0, n);
            int cavalry = n / 6;
            int archer = n / 3;
            int grade = n / 22;
            var r = Roster.Create(
                Math.Max(0, n - archer - cavalry - 3 * grade),
                Math.Max(0, cavalry - grade),
                Math.Max(0, archer - grade));
            r[TroopKind.Guard] = grade;
            r[TroopKind.Sentinel] = grade;
            r[TroopKind.Runner] = grade;
            r[TroopKind.Cataphract] = grade;
            r[TroopKind.Sharpshooter] = grade;
            int veterans = grade / 2;
            r[TroopKind.Guard] -= veterans;
            r[TroopKind.Cataphract] -= veterans;
            r[TroopKind.Sharpshooter] -= veterans;
            r[TroopKind.Pikeman] = veterans;
            r[TroopKind.Lancer] = veterans;
            r[TroopKind.Longbow] = veterans;
            return r;
        }

        public static bool IsHostile(CampaignState c, CityData city) => c.hasPledge && c.pledge != city.faction && !city.playerOwned;
        public static bool IsCityAvailable(CampaignState c, CityData city) => !IsHostile(c, city);
        public static bool IsPlayerOwnedCity(CampaignState c, CityData city) => city != null && city.playerOwned;

        // CtxPilot shared/pass.ts, scaled to two short real-time capture objectives.
        public static int WallBonus(string cityId)
        {
            if (string.IsNullOrEmpty(cityId) || !HanRecords.Cities.TryGetValue(cityId, out var region)) return 0;
            return region.wall >= 280 ? 20 : region.wall >= 200 ? 12 : 0;
        }

        public static EnemyParty CreateCityArmy(CityData city)
        {
            var guard = BuildMilitia(city.garrison);
            TroopKit.Reinforce(guard,city.faction,true);
            return new EnemyParty {
            id = "siege-" + city.id,
            cityId = city.id,
            name = city.name + "守军",
            x = city.x,
            y = city.y,
            troops = guard
            };
        }

        public static CityData FindRetreatCity(CampaignState c)
        {
            CityData best = null;
            float bestD = float.MaxValue;
            for (int pass = 0; pass < 2; pass++)
            {
                for (int i = 0; i < c.cities.Count; i++)
                {
                    CityData city = c.cities[i];
                    if (pass == 0 && IsHostile(c, city)) continue;
                    float d = Distance(city.x, city.y, c.player.x, c.player.y);
                    if (d < bestD) { bestD = d; best = city; }
                }
                if (best != null) return best;
            }
            return c.cities[0];
        }

        public static void CaptureCity(CampaignState c, CityData city, FactionId faction, bool byPlayer = false)
        {
            city.faction = faction;
            city.playerOwned = byPlayer;
            city.garrison = 32;
            city.prosperity = Mathf.Max(15f, city.prosperity - 12f);
            AddNews(c, byPlayer
                ? $"{c.player.name}攻克{city.name}，纳入己方领地！"
                : $"{CampaignCatalog.FactionBanner(faction)}军占领{city.name}");
            bool allOwned = true;
            for (int i = 0; i < c.cities.Count; i++)
            {
                if (c.cities[i].faction != faction) { allOwned = false; break; }
            }
            if (allOwned) AddNews(c, $"{CampaignCatalog.FactionBanner(faction)}军一统十二城！");
        }

        private static void BeatLord(CampaignState c, LordData lord)
        {
            lord.recovery = 4;
            lord.troops = new Roster();
            lord.destination = "";
            AddNews(c, $"{lord.name}败走，回营整编");
            if (!lord.isPlayerClanParty && (c.day + lord.id.GetHashCode()) % 3 == 0)
                BanditEcologySystem.TrySpawnDesertersFromDefeat(c, lord);
        }

        public static void ResolveFront(CampaignState c, EnemyParty army, bool win)
        {
            if (army.IsCity)
            {
                CityData city = c.cities.Find(t => t.id == army.cityId);
                if (city != null)
                {
                    if (win) CaptureCity(c, city, c.hasPledge ? c.pledge : city.faction, byPlayer: true);
                    else city.garrison = Math.Max(1, army.troops.Total);
                }
            }
            if (army.IsLord)
            {
                LordData lord = c.officers.Find(o => o.id == army.lordId);
                if (lord != null)
                {
                    if (win)
                    {
                        if (!lord.capturedByPlayer) BeatLord(c, lord);
                    }
                    else
                    {
                        lord.troops = army.troops.Clone();
                    }
                }
            }
        }

        private static readonly Dictionary<string, CityBuildingDef> DefaultCityDefs = BuildDefaultCityDefMap();

        private static Dictionary<string, CityBuildingDef> BuildDefaultCityDefMap()
        {
            var list = CityBuildingCatalog.CreateDefaultDefinitions();
            var map = new Dictionary<string, CityBuildingDef>(list.Count, StringComparer.Ordinal);
            for (int i = 0; i < list.Count; i++) map[list[i].id] = list[i];
            return map;
        }

        private static CityBuildingDef ResolveDefaultCityDef(string id) =>
            !string.IsNullOrEmpty(id) && DefaultCityDefs.TryGetValue(id, out var d) ? d : null;

        public static void SimulateWorldDay(CampaignState c)
        {
            for (int i = 0; i < c.cities.Count; i++)
            {
                CityData city = c.cities[i];
                string completed = DevelopCity(city);
                if (!string.IsNullOrEmpty(completed)) AddNews(c, completed);
                if (!city.playerOwned)
                {
                    // AI cities automatically construct & upgrade along their assigned built-in template
                    CityTemplateLibrary.TickAiCityDay(city, ResolveDefaultCityDef);
                }
                else
                {
                    // Player-owned cities advance construction queue & auto-build if a template blueprint is assigned
                    city.Ensure();
                    var pLayout = new CityLayoutState(city.citySummary, city.cityChunks);
                    CityEconomySystem.AdvanceProductionTick(pLayout, ResolveDefaultCityDef, 1f);
                    if (city.citySummary.autoBuildPolicy != AutoBuildPolicy.None || !string.IsNullOrEmpty(city.citySummary.templateId))
                        CityEconomySystem.TryGovernorAutoBuild(pLayout, ResolveDefaultCityDef, out _);
                }
                ReplenishCity(city);
                ProvisionSystem.RefreshCityFoodStores(city);
                ArmorySystem.EnsureCityArmoryStock(c, city);
                if (c.hasPledge && city.faction == c.pledge) c.player.gold += 10;
            }

            for (int i = 0; i < c.officers.Count; i++)
            {
                LordData lord = c.officers[i];
                if (lord.isPlayerClanParty) continue;
                if (lord.capturedByPlayer)
                {
                    lord.aiState = LordAiState.Recovery;
                    continue;
                }
                CityData nearestHome = null;
                float homeDist = float.MaxValue;
                for (int k = 0; k < c.cities.Count; k++)
                {
                    CityData t = c.cities[k];
                    if (t.faction != lord.faction) continue;
                    float d = Distance(t.x, t.y, lord.x, lord.y);
                    if (d < homeDist) { homeDist = d; nearestHome = t; }
                }

                if (lord.recovery > 0)
                {
                    lord.aiState = LordAiState.Recovery;
                    if (nearestHome == null || --lord.recovery > 0) continue;
                    lord.x = nearestHome.x + 38f;
                    lord.y = nearestHome.y;
                    lord.troops = BuildMilitia(58);
                    lord.aiState = LordAiState.Patrol;
                }

                int n = lord.troops.Total;
                NobleSystem.DecideLordBehavior(c, lord, nearestHome);
                CityData target = c.cities.Find(t => t.id == lord.destination) ?? nearestHome;
                if (target == null) continue;
                lord.destination = target.id;

                LordData opp = null;
                for (int j = 0; j < c.officers.Count; j++)
                {
                    LordData o = c.officers[j];
                    if (o.recovery == 0 && !o.capturedByPlayer && !o.isPlayerClanParty && o.faction != lord.faction && Distance(lord.x, lord.y, o.x, o.y) < 34f)
                    {
                        opp = o;
                        break;
                    }
                }
                if (opp != null)
                {
                    int m = opp.troops.Total;
                    LordData winner = n >= m ? lord : opp;
                    LordData loser = winner == lord ? opp : lord;
                    winner.troops = BuildMilitia(Math.Max(10, Math.Max(n, m) - (int)Math.Floor(0.6 * Math.Min(n, m))));
                    BeatLord(c, loser);
                    continue;
                }

                if (Distance(lord.x, lord.y, target.x, target.y) > 26f) continue;

                if (target.faction == lord.faction)
                {
                    int gain = Math.Max(0, Math.Min(24, Math.Min(100 - n, target.garrison - 25)));
                    lord.troops = BuildMilitia(n + gain);
                    target.garrison -= gain;
                }
                else if (n > target.garrison * (1f + WallBonus(target.id) / 100f))
                {
                    lord.troops = BuildMilitia(Math.Max(12, n - (int)Math.Floor(target.garrison * 0.6) - 18));
                    CaptureCity(c, target, lord.faction);
                }
                else
                {
                    target.garrison = Math.Max(1, target.garrison - (int)Math.Floor(n * 0.8));
                    BeatLord(c, lord);
                }
            }

            if (c.hasPledge && c.cities.Find(t => t.faction == c.pledge) == null)
            {
                c.hasPledge = false;
                AddNews(c, "故主失去全部城池，部曲恢复独立。");
            }
        }

        // -------------------- Campaign Progression --------------------

        public static int TroopCapacity(CampaignState c) =>
            Math.Min(500, 36 + c.renown * 4 + (c.hasPledge ? 40 : 0)
                + (NobleSystem.HasCompanionSkill(c, CompanionSkill.PrisonerMgmt) ? 12 : 0)
                + (c.hiredCompanions != null ? c.hiredCompanions.Count * 2 : 0)
                + HeroProgressionSystem.ComputeBonuses(c).TroopCapacityBonus
                + ClanSystem.TroopCapacityBonus(c));

        public static (int food, int gold) DailyCost(CampaignState c, bool marching = true)
        {
            Roster t = c.player.troops;
            int n = t.Total;
            int forage = marching ? Mathf.CeilToInt(t.Horses / 4f) : 0;
            int wage = 0;
            for (int i = 0; i < CampaignConstants.TroopKindCount; i++)
            {
                wage += t.counts[i] * CampaignCatalog.Units[i].Wage;
            }
            var hb = HeroProgressionSystem.ComputeBonuses(c);
            int food = Math.Max(1, Mathf.RoundToInt((1 + n / 5 + forage) * (1f - hb.FoodReductionPct)));
            int finalWage = Mathf.RoundToInt(wage * (1f - hb.WageReductionPct));
            return (food, finalWage);
        }

        public static string AdvanceDay(CampaignState c, bool marching = true)
        {
            if (!marching)
            {
                MoveLords(c, CampaignConstants.DaySeconds);
                EconomySystem.MoveTraders(c, CampaignConstants.DaySeconds);
                BanditEcologySystem.MoveBandits(c, CampaignConstants.DaySeconds);
            }
            c.day++;
            FieldHospital.Advance(c);
            PartyState p = c.player;
            var (foodCost, goldCost) = DailyCost(c, marching);
            var (foodShortage, varietyMorale) = ProvisionSystem.ConsumeDailyRations(c, foodCost);
            bool shortage = foodShortage || p.gold < goldCost;
            p.gold = Math.Max(0, p.gold - goldCost);
            p.morale = Mathf.Clamp(p.morale + (shortage ? -12 : (1 + varietyMorale)), 0, 100);
            SimulateWorldDay(c);
            var hb = HeroProgressionSystem.ComputeBonuses(c);
            if (hb.DailyTrainingBonus > 0) c.training += hb.DailyTrainingBonus;
            string compMsg = NobleSystem.TickCompanionDaily(c);
            string questMsg = NobleSystem.TickQuestsDaily(c);
            string clanMsg = ClanSystem.TickDaily(c);
            int workshopInc = EconomySystem.TickWorkshopsDaily(c);
            var (caravanInc, caravanMsg) = EconomySystem.TickTradersDaily(c);
            BanditEcologySystem.TickDaily(c);
            c.clan.dailyClanIncome += workshopInc + caravanInc;
            var notes = new List<string>(7);
            if (marching)
            {
                HeroProgressionSystem.GainSkillXp(c, HeroSkillKind.Pathfinding, 12, notes);
                HeroProgressionSystem.GainSkillXp(c, HeroSkillKind.Leadership, 8, notes);
                if (p.troops.Horses > 0 || p.mountId > 0)
                    HeroProgressionSystem.GainSkillXp(c, HeroSkillKind.Riding, 6, notes);
            }
            else
            {
                HeroProgressionSystem.GainSkillXp(c, HeroSkillKind.Medicine, 6, notes);
            }
            if (shortage) notes.Insert(0, "粮饷不足，士气下降。");
            if (!string.IsNullOrEmpty(compMsg)) notes.Add(compMsg);
            if (!string.IsNullOrEmpty(questMsg)) notes.Add(questMsg);
            if (!string.IsNullOrEmpty(clanMsg)) notes.Add(clanMsg);
            if (!string.IsNullOrEmpty(caravanMsg)) notes.Add(caravanMsg);
            return notes.Count > 0 ? string.Join(" ", notes) : "";
        }

        public static Branch LocalBranch(CityData city) => city.id switch
        {
            "crownhold" or "ironhaven" or "frostfang" or "ashhearth" or "wolffort" or "bridgekeep" => Branch.Cavalry,
            "crimsonvale" or "tidewatch" or "redmaple" or "mistkeep" or "teaslope" or "silkmist" => Branch.Archer,
            _ => Branch.Infantry
        };

        public static int RecruitCost(CityData city, Branch branch)
        {
            int price = CampaignCatalog.Units[(int)branch].Cost;
            return LocalBranch(city) == branch ? Mathf.Max(1, Mathf.RoundToInt(price * .8f)) : price;
        }

        public static int GarrisonReserve(CityData city) => city.kind switch
            {
                SettlementKind.City => 50,
                SettlementKind.Castle => 25,
                SettlementKind.Village => 8,
                _ => 15
            };

        public static int RecruitLimit(CampaignState c, CityData city, Branch branch)
        {
            if (!IsCityAvailable(c, city)) return 0;
            int minReserve = GarrisonReserve(city);
            int slots = Mathf.Min(city.garrison - minReserve, TroopCapacity(c) - c.player.troops.Total);
            return Mathf.Max(0, Mathf.Min(slots, c.player.gold / RecruitCost(city, branch)));
        }

        public static string Recruit(CampaignState c, CityData city, Branch branch)
        {
            TroopKind kind = (TroopKind)branch;
            UnitDef u = CampaignCatalog.Units[(int)kind];
            if (!IsCityAvailable(c, city)) return "此城为敌城，无法招募。";
            if (c.player.troops.Total >= TroopCapacity(c)) return "编制已满。";
            int reserve = GarrisonReserve(city);
            if (city.garrison <= reserve) return $"守军需留守{reserve}人。";
            int price = RecruitCost(city, branch);
            if (c.player.gold < price) return "军资不足。";
            city.garrison--;
            c.player.gold -= price;
            c.player.troops[kind]++;
            return $"{u.Name}一人入伍。";
        }

        public static int PromotionCost(PromotionPath path)
        {
            int original = CampaignCatalog.Units[(int)path.From].Cost;
            int target = CampaignCatalog.Units[(int)path.To].Cost;
            return Mathf.Max((target + 1) / 2, target - Mathf.RoundToInt(original * .6f));
        }

        public static string Promote(CampaignState c, PromotionPath path)
        {
            UnitDef from = CampaignCatalog.Units[(int)path.From];
            UnitDef to = CampaignCatalog.Units[(int)path.To];
            if (c.player.troops[path.From] <= 0) return $"缺少可晋升的{from.Name}。";
            if (c.training < path.Points) return "历练不足，可参加操练或实战。";
            int fee = PromotionCost(path);
            if (c.player.gold < fee) return "军资不足。";
            c.training -= path.Points;
            c.player.gold -= fee;
            c.player.troops[path.From]--;
            c.player.troops[path.To]++;
            return $"{from.Name}一人晋升为{to.Name}。";
        }

        public static string Train(CampaignState c, CityData city)
        {
            if (c.player.troops.Total <= 0) return "请先招募士兵。";
            var (food, gold) = DailyCost(c, false);
            if (c.player.gold < gold + 30 || c.player.food < food) return "军资或粮草不足以训练一日。";
            c.player.gold -= 30;
            AdvanceDay(c, false);
            int gain = TrainingGain(city);
            c.training += gain;
            return $"操练一日，全军历练 +{gain}。";
        }

        public static string Supply(CampaignState c, bool rest)
        {
            int price = rest ? 15 : 30;
            if (c.player.gold < price) return "军资不足。";
            c.player.gold -= price;
            if (!rest)
            {
                c.player.food += 20;
                ProvisionSystem.SyncExternalFoodDelta(c);
                return "补入粮草二十份。";
            }
            string warning = AdvanceDay(c, false);
            int restGain = 14 + HeroProgressionSystem.ComputeBonuses(c).RestMoraleBonus;
            HeroProgressionSystem.GainSkillXp(c, HeroSkillKind.Medicine, 10);
            if (string.IsNullOrEmpty(warning)) c.player.morale = Math.Min(100, c.player.morale + restGain);
            return string.IsNullOrEmpty(warning) ? $"休整一日，士气恢复 +{restGain}。" : warning;
        }

        public static string PledgeTo(CampaignState c, FactionId faction)
        {
            if (faction == FactionId.Bandit) return "无法投效匪众。";
            c.hasPledge = true;
            c.pledge = faction;
            AddNews(c, $"{c.player.name}投效{CampaignCatalog.FactionBanner(faction)}。");
            return $"已投效{CampaignCatalog.FactionBanner(faction)}军！每座己方城池每日发放 10 军资，带兵上限 +40。";
        }

        public static EnemyParty NearestBandit(CampaignState c, float x, float y)
        {
            EnemyParty best = null;
            float bestD = float.MaxValue;
            for (int i = 0; i < c.enemies.Count; i++)
            {
                float d = Distance(c.enemies[i].x, c.enemies[i].y, x, y);
                if (d < bestD) { bestD = d; best = c.enemies[i]; }
            }
            return best;
        }

        public static void SettleBattle(CampaignState c, EnemyParty enemy, BattleResultKind result, Roster allies, Roster foes, int heroKills = 0)
        {
            int losses = Math.Max(0, c.player.troops.Total - allies.Total);
            int kills = Math.Max(0, enemy.troops.Total - foes.Total);
            enemy.troops = foes.Clone();
            var hb = HeroProgressionSystem.ComputeBonuses(c);

            var lines = new List<string>
            {
                $"{enemy.name} · {CampaignCatalog.ResultName(result)}",
                $"我军损失 {losses} 人，歼敌 {kills} 人" + (heroKills > 0 ? $"（主将亲斩 {heroKills} 人）" : "")
            };

            bool isTraderRaid = enemy.id != null && enemy.id.StartsWith("trader_", StringComparison.Ordinal);
            bool isLairAssault = enemy.IsLairAssault;
            bool isVillageRaid = enemy.IsVillageRaid;
            bool fieldBattle = enemy.IsLord || enemy.IsCity || isTraderRaid || isLairAssault || isVillageRaid;
            if (enemy.IsLord && result == BattleResultKind.Victory)
            {
                LordData defeated = c.officers.Find(o => o.id == enemy.lordId);
                if (defeated != null)
                {
                    NobleSystem.AddRelation(c, defeated.id, -8);
                    NobleSystem.TryCaptureDefeatedLord(c, defeated, lines);
                }
            }
            ResolveFront(c, enemy, result == BattleResultKind.Victory);

            FieldHospital.Admit(c, allies, lines);
            c.player.troops = allies.Clone();
            int xp = Math.Min(36, kills + (result == BattleResultKind.Victory ? 5 : 0));
            c.training += xp;
            if (xp > 0) lines.Add($"全军历练 +{xp}，可在城中军营晋升。");

            // Hero Bannerlord-style battle XP & skill growth
            var progNotices = new List<string>();
            HeroProgressionSystem.GainSkillXp(c, HeroSkillKind.Melee, 12 + heroKills * 10 + Math.Min(30, kills), progNotices);
            HeroProgressionSystem.GainSkillXp(c, HeroSkillKind.Riding, 8 + heroKills * 5, progNotices);
            HeroProgressionSystem.GainSkillXp(c, HeroSkillKind.Leadership, (result == BattleResultKind.Victory ? 24 : 10) + Math.Min(20, kills / 2), progNotices);
            HeroProgressionSystem.GainHeroXp(c, (result == BattleResultKind.Victory ? 45 : 15) + heroKills * 14 + kills * 2, progNotices);
            for (int pi = 0; pi < progNotices.Count; pi++) lines.Add(progNotices[pi]);

            if (result == BattleResultKind.Victory)
            {
                lines.Add(CollectLoot(c, enemy, kills));
                if (isTraderRaid)
                {
                    string traderLoot = EconomySystem.CollectTraderBattleLoot(c, enemy.id);
                    if (!string.IsNullOrEmpty(traderLoot)) lines.Add(traderLoot);
                }
                else if (isLairAssault)
                {
                    string lairRes = BanditEcologySystem.ClearLair(c, enemy.assaultLairId);
                    if (!string.IsNullOrEmpty(lairRes)) lines.Add(lairRes);
                }
                else if (isVillageRaid)
                {
                    CityData raidedVil = c.cities.Find(t => t.id == enemy.raidVillageCityId);
                    string raidRes = BanditEcologySystem.CompleteVillageRaid(c, raidedVil);
                    if (!string.IsNullOrEmpty(raidRes)) lines.Add(raidRes);
                }
                else if (!fieldBattle)
                {
                    string stolenLoot = BanditEcologySystem.CollectBanditStolenLoot(c, enemy);
                    if (!string.IsNullOrEmpty(stolenLoot)) lines.Add(stolenLoot);
                }
                int bonus = c.contractEnemyId == enemy.id ? CampaignConstants.BountyGold : 0;
                if (bonus > 0) c.contractEnemyId = "";
                c.enemies.RemoveAll(e => e.id == enemy.id);
                if (!fieldBattle) c.victories++;
                int baseRenown = enemy.IsCity ? 12 : (isLairAssault ? 6 : (enemy.IsLord ? 6 : 3));
                int renownGain = Math.Max(1, Mathf.RoundToInt(baseRenown * hb.RenownGainMult));
                c.renown += renownGain;
                lines.Add(enemy.IsCity ? $"城池易主，声望 +{renownGain}" : $"声望 +{renownGain}");
                int reward = 80 + kills * 10 + bonus;
                bool hasLooter = NobleSystem.HasCompanionSkill(c, CompanionSkill.Looting);
                float lootMult = (hasLooter ? 1.35f : 1f) * hb.LootGoldMult;
                reward = Mathf.RoundToInt(reward * lootMult);
                c.player.gold += reward;
                c.player.food += 12;
                ProvisionSystem.SyncExternalFoodDelta(c);
                c.player.morale = Math.Min(100, c.player.morale + 8);
                lines.Add($"军资 +{reward}，粮草 +12"
                    + (bonus > 0 ? $"（含悬赏 {bonus}）" : "")
                    + (lootMult > 1.01f ? $"（劫掠 ×{lootMult:F2}）" : ""));
                string questDone = NobleSystem.OnBattleVictory(c, enemy);
                if (!string.IsNullOrEmpty(questDone)) lines.Add(questDone);
                if (!fieldBattle && c.enemies.Count == 0 && c.lairs.Count == 0)
                    lines.Add("四境匪患暂已肃清。可投军夺城，继续沙盒征途。");
            }
            else
            {
                if (!fieldBattle)
                {
                    EnemyParty live = c.enemies.Find(e => e.id == enemy.id);
                    if (live != null) live.troops = foes.Clone();
                }
                int penalty = result == BattleResultKind.Defeat ? Mathf.RoundToInt((c.player.gold / 5) * hb.DefeatPenaltyMult) : 0;
                c.player.gold = Math.Max(0, c.player.gold - penalty);
                c.player.morale = Math.Max(0, c.player.morale - (penalty > 0 ? 15 : 5));
                CityData city = FindRetreatCity(c);
                c.player.x = city.x;
                c.player.y = city.y;
                lines.Add($"退至{city.name}，损失军资 {penalty}。敌军保留剩余兵力。");
            }
            c.report = string.Join("\n", lines);
        }

        public static BattleLaunchRequest BuildBattleRequest(
            CampaignState c, EnemyParty enemy, BattleModeKind mode, BattleFieldKind field, FactionId enemyFaction)
        {
            OfficerDef off = CampaignCatalog.FindOfficer(c.player.name);
            string boss = enemy.IsLord
                ? (c.officers.Find(o => o.id == enemy.lordId)?.name ?? enemy.name)
                : (enemy.IsCity ? enemy.name + "校尉" : enemy.name + "渠帅");
            return new BattleLaunchRequest
            {
                Mode = mode,
                Field = field,
                Title = $"{enemy.name} · {CampaignCatalog.FieldName(field)}",
                BossName = boss,
                EnemyFaction = enemyFaction,
                PreferredGeneralIndex = off.GeneralPrefabIndex,
                EnemySource = enemy,
                AllyRoster = c.player.troops.Clone(),
                EnemyRoster = enemy.troops.Clone(),
                PlayerOutfit = new Outfit
                {
                    armor = c.worn.armor,
                    boots = c.worn.boots,
                    saddle = c.worn.saddle,
                    token = c.worn.token,
                    weaponId = c.worn.weaponId,
                    shieldId = c.worn.shieldId,
                    armorId = c.worn.armorId
                },
                PlayerMorale = c.player.morale,
                PlayerArmyName = c.player.name
            };
        }

        public static BattleLaunchRequest BuildMusterRequest(CampaignState c, BattleFieldKind field, int perSide = 500)
        {
            OfficerDef off = CampaignCatalog.FindOfficer(c != null ? c.player.name : "北地游骑");
            return new BattleLaunchRequest
            {
                Mode = BattleModeKind.Muster1000,
                Field = field,
                Title = $"千人演武 · {CampaignCatalog.FieldName(field)}",
                BossName = "张辽",
                EnemyFaction = FactionId.Wei,
                PreferredGeneralIndex = off.GeneralPrefabIndex,
                AllyRoster = BuildMilitia(Math.Max(20, perSide - 1)),
                EnemyRoster = BuildMilitia(Math.Max(20, perSide)),
                PlayerOutfit = c != null ? c.worn : new Outfit(),
                PlayerMorale = 95,
                PlayerArmyName = off.Army
            };
        }

        public static BattleLaunchRequest BuildHulaoRequest(CampaignState c)
        {
            OfficerDef off = CampaignCatalog.FindOfficer(c != null ? c.player.name : "北地游骑");
            return new BattleLaunchRequest
            {
                Mode = BattleModeKind.HulaoSiege,
                Field = BattleFieldKind.Siege,
                Title = "虎牢关夺关演武",
                BossName = "徐晃",
                EnemyFaction = FactionId.Wei,
                PreferredGeneralIndex = off.GeneralPrefabIndex,
                AllyRoster = BuildMilitia(32),
                EnemyRoster = BuildMilitia(28),
                PlayerOutfit = c != null ? c.worn : new Outfit(),
                PlayerMorale = 95,
                PlayerArmyName = off.Army
            };
        }

        public static BattleLaunchRequest BuildCourtRequest(CampaignState c)
        {
            OfficerDef off = CampaignCatalog.FindOfficer(c != null ? c.player.name : "北地游骑");
            var enemy = new Roster();
            return new BattleLaunchRequest
            {
                Mode = BattleModeKind.CourtSpar,
                Field = BattleFieldKind.Court,
                Title = "校场切磋",
                BossName = "武学教头",
                EnemyFaction = FactionId.Wei,
                PreferredGeneralIndex = off.GeneralPrefabIndex,
                AllyRoster = new Roster(),
                EnemyRoster = enemy,
                PlayerOutfit = c != null ? c.worn : new Outfit(),
                PlayerMorale = 100,
                PlayerArmyName = off.Army
            };
        }

        // -------------------- Travel --------------------

        public static float Distance(float ax, float ay, float bx, float by)
        {
            float dx = bx - ax;
            float dy = by - ay;
            return Mathf.Sqrt(dx * dx + dy * dy);
        }

        public static bool MoveTowards(ref float x, ref float y, float tx, float ty, float step)
        {
            float d = Distance(x, y, tx, ty);
            if (d <= step || d < 0.0001f)
            {
                x = tx; y = ty;
                return true;
            }
            float inv = step / d;
            x += (tx - x) * inv;
            y += (ty - y) * inv;
            return false;
        }

        public static (string name, float factor) TerrainAt(CampaignState c, float x, float y)
        {
            if (CampaignReliefMath.RoadDistance(c, x, y) < 11f) return ("官道", 1.24f);
            if (x < 460f || (y < 175f && x < 620f)) return ("山地", 0.75f);
            if (y > 470f) return ("丘陵", 0.86f);
            return ("平野", 1.0f);
        }

        private static (float cavalry, float size) CompositionFactor(Roster t)
        {
            float n = Math.Max(1, t.Total);
            float cav = 1f + (t[TroopKind.Cavalry] * 0.56f
                            + t[TroopKind.Scout] * 0.75f
                            + (t[TroopKind.WhiteHorse] + t[TroopKind.HorseArcher]) * 0.60f
                            + (t[TroopKind.Qiang] + t[TroopKind.Lancer] + t[TroopKind.WolfRider]) * 0.42f
                            + (t[TroopKind.Cataphract] + t[TroopKind.Tiger] + t[TroopKind.LiangRider]) * 0.29f
                            + (t[TroopKind.Runner] + t[TroopKind.Vanguard]) * 0.14f
                            - (t[TroopKind.Guard] + t[TroopKind.Sentinel]) * 0.12f) / n;
            float size = 1f / (1f + Mathf.Sqrt(n) * 0.032f);
            return (cav, size);
        }

        public static TravelInfo GetTravelInfo(CampaignState c, float x, float y)
        {
            var (land, road) = TerrainAt(c, x, y);
            var (cav, size) = CompositionFactor(c.player.troops);
            float cap = Math.Max(1, CargoHoldCapacity(c));
            float cargo = Mathf.Max(0.5f, 1f - 0.32f * CargoLoad(c) / cap);
            float morale = 0.72f + 0.0035f * c.player.morale;
            float supply = c.player.food > 0 ? 1f : 0.72f;
            float token = c.worn.token == GearId.Seal ? 1.1f : 1f;
            float pace = Mathf.Lerp(1f, Stable.Speed(c), .25f);
            float compPace = (NobleSystem.HasCompanionSkill(c, CompanionSkill.Pathfinding) ? 1.14f : 1f)
                           * (NobleSystem.HasCompanionSkill(c, CompanionSkill.Spotting) ? 1.08f : 1f)
                           * HeroProgressionSystem.ComputeBonuses(c).MapSpeedMult;
            float speed = 52f * cav * size * morale * cargo * supply * road * token * pace * compPace * ProvisionSystem.HerdSpeedMult(c);
            return new TravelInfo
            {
                Speed = speed,
                LandName = land,
                RoadFactor = road,
                CavalryFactor = cav,
                SizeFactor = size,
                MoraleFactor = morale,
                CargoFactor = cargo,
                SupplyFactor = supply
            };
        }

        public static float EtaSeconds(CampaignState c, float tx, float ty)
        {
            float px = c.player.x, py = c.player.y;
            float totalDist = Distance(px, py, tx, ty);
            float seconds = 0f;
            for (float walked = 0f; walked < totalDist; walked += 8f)
            {
                float step = Mathf.Min(totalDist - walked, 8f);
                float spd = Mathf.Max(1f, GetTravelInfo(c, px, py).Speed);
                seconds += step / spd;
                MoveTowards(ref px, ref py, tx, ty, step);
            }
            return seconds;
        }

        public static float LordSpeed(CampaignState c, LordData lord)
        {
            var (cav, size) = CompositionFactor(lord.troops);
            NobleProfile np = NobleSystem.FindProfile(lord.id);
            float command = np != null
                ? 1f + (np.Command - 80) * .004f
                : (HanRecords.Lords.TryGetValue(lord.name, out var profile) ? 1f + (profile.command - 80) * .004f : 1f);
            return 14f * cav * size * command * TerrainAt(c, lord.x, lord.y).factor;
        }

        /// <summary>
        /// Guarantees a campaign coordinate rests on dry land outside river channels and settlement footprints.
        /// </summary>
        public static void SnapToSafeLand(CampaignState c, ref float x, ref float y, float minWaterSdf = 12f, float minCityDist = 56f)
        {
            bool IsSafe(float px, float py)
            {
                if (px < 60f || px > CampaignConstants.MapWidth - 60f || py < 60f || py > CampaignConstants.MapHeight - 60f) return false;
                if (CampaignReliefMath.WaterSdf(px, py) < minWaterSdf) return false;
                if (c != null && c.cities != null)
                {
                    for (int i = 0; i < c.cities.Count; i++)
                        if (Distance(px, py, c.cities[i].x, c.cities[i].y) < minCityDist) return false;
                }
                return true;
            }
            if (IsSafe(x, y)) return;
            for (float r = 18f; r <= 180f; r += 16f)
            {
                for (int a = 0; a < 16; a++)
                {
                    float ang = a * (Mathf.PI * 2f / 16f);
                    float tx = x + Mathf.Cos(ang) * r;
                    float ty = y + Mathf.Sin(ang) * r;
                    if (IsSafe(tx, ty)) { x = tx; y = ty; return; }
                }
            }
        }

        public static void MoveLords(CampaignState c, float dtSeconds)
        {
            for (int i = 0; i < c.officers.Count; i++)
            {
                LordData lord = c.officers[i];
                if (lord.recovery > 0 || lord.capturedByPlayer) continue;
                float tx, ty;
                if (lord.isPlayerClanParty && lord.clanStance == ClanPartyStance.EscortPlayer)
                {
                    tx = c.player.x + 22f;
                    ty = c.player.y + 12f;
                }
                else
                {
                    CityData dest = c.cities.Find(t => t.id == lord.destination);
                    if (dest == null) continue;
                    tx = dest.x;
                    ty = dest.y;
                }
                float lx = lord.x, ly = lord.y;
                MoveTowards(ref lx, ref ly, tx, ty, LordSpeed(c, lord) * dtSeconds);
                if (CampaignReliefMath.WaterSdf(lx, ly) < 4f && CampaignReliefMath.RoadDistance(c, lx, ly) > 12f)
                {
                    // Avoid wading off-road straight through deep river channels
                    SnapToSafeLand(c, ref lx, ref ly, 8f, 0f);
                }
                lord.x = lx; lord.y = ly;
            }
        }

        // -------------------- Trade & Shipments --------------------

        public static GoodKind Specialty(CityData city)
        {
            for (int i = 0; i < CampaignCatalog.Wares.Length; i++)
            {
                string[] src = CampaignCatalog.Wares[i].Sources;
                for (int j = 0; j < src.Length; j++)
                {
                    if (src[j] == city.id) return CampaignCatalog.Wares[i].Kind;
                }
            }
            return GoodKind.Silk;
        }

        public static int CargoLoad(CampaignState c)
        {
            int sum = 0;
            for (int i = 0; i < CampaignConstants.GoodCount; i++)
            {
                sum += CampaignCatalog.Wares[i].Weight * c.cargo.counts[i];
            }
            return sum;
        }

        public static int CargoHoldCapacity(CampaignState c) =>
            24 + c.player.troops.Horses / 2 + (c.worn.saddle == GearId.Pannier ? 12 : 0)
            + (Stable.Breed(c) == 0 ? 10 : 0)
            + ProvisionSystem.HerdCargoBonus(c)
            + HeroProgressionSystem.ComputeBonuses(c).CargoBonus;

        public static CargoInventory EnsureStores(CityData city)
        {
            city.Ensure();
            if (!city.storesInitialized)
            {
                EconomySystem.InitializeCityStores(city);
            }
            return city.stores;
        }

        public static void ReplenishCity(CityData city)
        {
            EconomySystem.TickCityStockAndProsperity(city);
        }

        public static MarketQuote GetMarket(CityData city, GoodKind good, int overrideStock = -1, CampaignState state = null)
        {
            return EconomySystem.BuildMarketQuote(city, good, overrideStock, state);
        }

        public static TradeQuote QuoteTrade(CampaignState c, CityData city, GoodKind good, bool buy, int count)
        {
            int stock = EnsureStores(city)[good];
            int weight = CampaignCatalog.Wares[(int)good].Weight;
            int limit = buy
                ? Math.Min(stock, Math.Max(0, (CargoHoldCapacity(c) - CargoLoad(c)) / weight))
                : Math.Min(c.cargo[good], Math.Max(0, WarehouseCapacity(city) - stock));
            int qty = 0, total = 0;
            int cap = Math.Min(count, limit);
            float edge = EconomySystem.ComputePlayerTradeEdge(c);
            while (qty < cap)
            {
                int unitPrice = EconomySystem.ComputeUnitTradePrice(c, city, good, buy, stock + (buy ? -qty : qty), edge);
                int next = total + unitPrice;
                if (buy && next > c.player.gold) break;
                qty++;
                total = next;
            }
            return new TradeQuote { Quantity = qty, TotalGold = total };
        }

        public static string ExecuteTrade(CampaignState c, CityData city, GoodKind good, bool buy, int count)
        {
            TradeQuote q = QuoteTrade(c, city, good, buy, count);
            if (q.Quantity <= 0) return buy ? "库存、军资或剩余载重不足。" : "无货可售或城中已满仓。";
            c.EnsureCargoOrigins();
            float farBonusPct = !buy ? EconomySystem.FarPremium(c, city, good) * 100f : 0f;
            if (buy) EconomySystem.NoteCargoOrigin(c, good, city.x, city.y, q.Quantity);

            int delta = buy ? q.Quantity : -q.Quantity;
            int cost = buy ? 0 : Mathf.RoundToInt((float)c.basis[good] * q.Quantity / Math.Max(1, c.cargo[good]));
            c.basis[good] += buy ? q.TotalGold : -cost;
            c.cargo[good] += delta;
            if (!buy && c.cargo[good] <= 0)
            {
                c.cargoOriginX[(int)good] = 0f;
                c.cargoOriginY[(int)good] = 0f;
            }
            EnsureStores(city)[good] -= delta;
            c.player.gold += buy ? -q.TotalGold : q.TotalGold;
            if (!buy) c.profit += q.TotalGold - cost;
            string name = CampaignCatalog.Wares[(int)good].Name;
            string farTag = (!buy && farBonusPct >= 2f) ? $"（远途溢价 +{farBonusPct:F0}%）" : "";
            string res = buy
                ? $"买入{name} × {q.Quantity}　军资 -{q.TotalGold}"
                : $"卖出{name} × {q.Quantity}　军资 +{q.TotalGold}　盈亏 {q.TotalGold - cost}{farTag}";
            var tradeNotes = new List<string>();
            HeroProgressionSystem.GainSkillXp(c, HeroSkillKind.Trade, Math.Max(4, q.Quantity * 5), tradeNotes);
            if (tradeNotes.Count > 0) res += "\n" + string.Join(" ", tradeNotes);
            if (buy)
            {
                string questDone = NobleSystem.OnTradeBought(c, city, good, q.Quantity);
                if (!string.IsNullOrEmpty(questDone)) res += "\n" + questDone;
            }
            return res;
        }

        public static List<ShipmentContract> GetShipmentOffers(CampaignState c, CityData from)
        {
            var result = new List<ShipmentContract>();
            if (!IsCityAvailable(c, from) || c.shipment.active || from.nextOrder > c.day) return result;
            GoodKind good = Specialty(from);
            int guild = BuildingLevel(from, BuildingKind.Guild);
            var candidates = new List<CityData>();
            for (int i = 0; i < c.cities.Count; i++)
            {
                CityData t = c.cities[i];
                if (t != from && Specialty(t) != good && IsCityAvailable(c, t)) candidates.Add(t);
            }
            if (candidates.Count == 0) return result;
            candidates.Sort((a, b) => Distance(a.x, a.y, from.x, from.y).CompareTo(Distance(b.x, b.y, from.x, from.y)));

            var picks = new List<CityData> { candidates[0] };
            if (candidates.Count > 1)
            {
                int idx = 1 + (Math.Abs(c.day + (int)from.x) / 2) % (candidates.Count - 1);
                picks.Add(candidates[idx]);
            }

            for (int i = 0; i < picks.Count; i++)
            {
                CityData dest = picks[i];
                float miles = Distance(from.x, from.y, dest.x, dest.y);
                int count = 3 + i * 2 + Math.Min(2, GetNeighborhood(dest).Families / 4);
                int payment = Mathf.RoundToInt(CampaignCatalog.Wares[(int)good].BasePrice * count * 1.13f + 20f + miles * 0.13f + guild * 15f);
                result.Add(new ShipmentContract
                {
                    active = true,
                    source = from.id,
                    dest = dest.id,
                    good = good,
                    count = count,
                    payment = payment,
                    due = c.day + 1 + Mathf.CeilToInt(miles / 170f),
                    wood = 1 + i + guild
                });
            }
            return result;
        }

        public static int ShipmentNeeded(CampaignState c, ShipmentContract order) =>
            order == null || !order.active ? 0 : Math.Max(0, order.count - c.cargo[order.good]);

        public static string SignShipment(CampaignState c, CityData from, string destId, bool autoBuy)
        {
            List<ShipmentContract> list = GetShipmentOffers(c, from);
            ShipmentContract job = list.Find(o => o.dest == destId);
            if (job == null) return "该货单已失效。";
            int need = ShipmentNeeded(c, job);
            if (autoBuy && need > 0)
            {
                TradeQuote q = QuoteTrade(c, from, job.good, true, need);
                if (q.Quantity < need) return "军资、库存或载重不足，可先接单再分次备货。";
                ExecuteTrade(c, from, job.good, true, need);
            }
            from.nextOrder = c.day + 2;
            c.shipment = job;
            return ShipmentNeeded(c, job) > 0 ? "已立契，可在任一西市补货。" : "货物已备齐，可启程送货。";
        }

        public static string FulfillShipment(CampaignState c, CityData city)
        {
            ShipmentContract job = c.shipment;
            if (!job.active || job.dest != city.id || !IsCityAvailable(c, city)) return "请在约定的城池交货。";
            if (ShipmentNeeded(c, job) > 0) return "货物尚未备齐。";
            int cost = Mathf.RoundToInt((float)c.basis[job.good] * job.count / Math.Max(1, c.cargo[job.good]));
            c.cargo[job.good] -= job.count;
            c.basis[job.good] -= cost;
            c.player.gold += job.payment;
            c.profit += job.payment - cost;
            c.deliveries++;
            c.invitations++;
            c.renown++;
            int timber = c.day <= job.due ? job.wood : 0;
            c.bag.AddSpoil(SpoilId.Timber, timber);
            c.shipment = new ShipmentContract();
            string goodName = CampaignCatalog.Wares[(int)job.good].Name;
            var shipNotes = new List<string>();
            HeroProgressionSystem.GainSkillXp(c, HeroSkillKind.Trade, 28, shipNotes);
            HeroProgressionSystem.GainSkillXp(c, HeroSkillKind.Pathfinding, 18, shipNotes);
            string msg = $"{city.name}签收{goodName} × {job.count}　军资 +{job.payment}　盈亏 {job.payment - cost}　声望 +1　灯帖 +1"
                       + (timber > 0 ? $"　营木 +{timber}" : "　迟交，无营木奖励")
                       + (shipNotes.Count > 0 ? "\n" + string.Join(" ", shipNotes) : "");
            AddNews(c, msg);
            return msg;
        }

        public static string CancelShipment(CampaignState c)
        {
            if (!c.shipment.active) return "当前没有进行中的货契。";
            c.shipment = new ShipmentContract();
            return "已解约，货物仍保留在货舱中。";
        }

        // -------------------- Building & District --------------------

        public static int BuildingLevel(CityData city, BuildingKind k) { city.Ensure(); return city.buildingLevels[(int)k]; }
        public static int WarehouseCapacity(CityData city) => 90 + 20 * BuildingLevel(city, BuildingKind.Granary);
        public static int GranaryCapacity(CityData city) => 40 + 40 * BuildingLevel(city, BuildingKind.Granary);

        public static bool ArePlotsAdjacent(int a, int b)
        {
            if (a < 0 || b < 0 || a >= CampaignConstants.PlotCount || b >= CampaignConstants.PlotCount) return false;
            Vector2 pa = CampaignCatalog.PlotCoord(a);
            Vector2 pb = CampaignCatalog.PlotCoord(b);
            return Mathf.Approximately(Mathf.Abs(pa.x - pb.x) + Mathf.Abs(pa.y - pb.y), 6f);
        }

        public static bool AreBuildingsAdjacent(CityData city, BuildingKind a, BuildingKind b)
        {
            if (BuildingLevel(city, a) <= 0 || BuildingLevel(city, b) <= 0) return false;
            return ArePlotsAdjacent(city.buildingPlots[(int)a], city.buildingPlots[(int)b]);
        }

        public static bool IsPlotEmpty(CityData city, int plotIndex)
        {
            if (plotIndex < 0 || plotIndex >= CampaignConstants.PlotCount) return false;
            city.Ensure();
            if ((LocalKind)city.localBlocks[plotIndex] != LocalKind.None) return false;
            for (int i = 0; i < CampaignConstants.BuildingCount; i++)
            {
                if (city.buildingPlots[i] == plotIndex) return false;
            }
            return true;
        }

        public static string PlotTenantLabel(CityData city, int plotIndex)
        {
            LocalKind lk = (LocalKind)city.localBlocks[plotIndex];
            if (lk != LocalKind.None) return CampaignCatalog.Locals[(int)lk].Name;
            for (int i = 0; i < CampaignConstants.BuildingCount; i++)
            {
                if (city.buildingPlots[i] == plotIndex)
                {
                    int lv = city.buildingLevels[i];
                    string name = CampaignCatalog.Buildings[i].Name;
                    bool working = city.project.active && (int)city.project.kind == i;
                    return working ? $"{name}\n施工中({city.project.remaining}日)" : $"{name}\nLv.{lv}";
                }
            }
            return "空地";
        }

        public static NeighborhoodStats GetNeighborhood(CityData city)
        {
            city.Ensure();
            int beds = 0, fruit = 0, markets = 0;
            int millPlot = city.buildingPlots[(int)BuildingKind.Mill];
            bool hasMill = BuildingLevel(city, BuildingKind.Mill) > 0 && millPlot >= 0;
            for (int i = 0; i < CampaignConstants.PlotCount; i++)
            {
                LocalKind lk = (LocalKind)city.localBlocks[i];
                if (lk == LocalKind.Home) beds += 4;
                else if (lk == LocalKind.Grove) fruit += (hasMill && ArePlotsAdjacent(i, millPlot)) ? 5 : 3;
                else if (lk == LocalKind.Stall)
                {
                    for (int j = 0; j < CampaignConstants.PlotCount; j++)
                    {
                        if ((LocalKind)city.localBlocks[j] == LocalKind.Home && ArePlotsAdjacent(i, j))
                        {
                            markets++;
                            break;
                        }
                    }
                }
            }
            int families = city.families;
            int open = Math.Min(markets, families / 2);
            return new NeighborhoodStats
            {
                Beds = beds,
                Families = families,
                Fruit = fruit,
                Markets = markets,
                OpenMarkets = open,
                Tax = families * 2 + open * 6
            };
        }

        public static int FoodDaily(CityData city) =>
            GetNeighborhood(city).Fruit
            + (HanRecords.Cities.TryGetValue(city.id, out var region) ? region.farm / 150 : 0)
            + 6 * BuildingLevel(city, BuildingKind.Farm)
            + (AreBuildingsAdjacent(city, BuildingKind.Farm, BuildingKind.Mill) ? 3 : 0)
            + (ClanSystem.HasGovernor(city) ? 4 : 0);

        public static int IncomeDaily(CityData city)
        {
            int raw = (city.festival > 0 ? 20 : 0)
                + (HanRecords.Cities.TryGetValue(city.id, out var region) ? region.trade / 100 : 0)
                + GetNeighborhood(city).Tax
                + 10 * BuildingLevel(city, BuildingKind.Guild)
                + (AreBuildingsAdjacent(city, BuildingKind.Guild, BuildingKind.Granary) ? 5 : 0);
            return ClanSystem.HasGovernor(city) ? Mathf.RoundToInt(raw * 1.35f) : raw;
        }

        public static int SpecialtyOutput(CityData city) => 4 + 3 * BuildingLevel(city, BuildingKind.Mill);

        public static int TrainingGain(CityData city) =>
            6 + 3 * BuildingLevel(city, BuildingKind.Academy)
            + (AreBuildingsAdjacent(city, BuildingKind.Academy, BuildingKind.Tower) ? 2 : 0);

        public static (int rank, int timber, int cost, int days) EstimateBuild(CampaignState c, CityData city, BuildingKind k)
        {
            int rank = BuildingLevel(city, k) + 1;
            int timber = Math.Min(c.bag.GetSpoil(SpoilId.Timber), rank * 2);
            BuildingDef def = CampaignCatalog.Buildings[(int)k];
            return (rank, timber, Math.Max(0, def.Cost * rank - timber * 20), def.Days + rank - 1);
        }

        public static string StartBuild(CampaignState c, CityData city, BuildingKind k, int plotIndex)
        {
            if (!IsCityAvailable(c, city)) return "此城已关闭。";
            if (city.project.active) return "本城工匠正在施工。";
            var (rank, timber, cost, days) = EstimateBuild(c, city, k);
            if (rank > 3) return "建筑已达最高等级。";
            if (c.player.gold < cost) return "军资不足。";
            int curPlot = city.buildingPlots[(int)k];
            if (BuildingLevel(city, k) > 0)
            {
                if (plotIndex != curPlot) return "请在原址升级。";
            }
            else if (!IsPlotEmpty(city, plotIndex))
            {
                return "请选择空地。";
            }
            city.buildingPlots[(int)k] = plotIndex;
            c.player.gold -= cost;
            c.bag.AddSpoil(SpoilId.Timber, -timber);
            city.project = new BuildProject { active = true, kind = k, days = days, remaining = days };
            return $"{CampaignCatalog.Buildings[(int)k].Name}开工，消耗军资 {cost}、营木 {timber}。";
        }

        public static string RelocateBuilding(CityData city, BuildingKind k, int plotIndex)
        {
            if (BuildingLevel(city, k) <= 0 || (city.project.active && city.project.kind == k) || !IsPlotEmpty(city, plotIndex))
                return "该地块不可迁入。";
            city.buildingPlots[(int)k] = plotIndex;
            return $"{CampaignCatalog.Buildings[(int)k].Name}已迁入新址。";
        }

        public static string PlaceLocal(CampaignState c, CityData city, LocalKind k, int plotIndex)
        {
            if (k == LocalKind.None || !IsCityAvailable(c, city) || !IsPlotEmpty(city, plotIndex)) return "请选择本城空地。";
            LocalDef def = CampaignCatalog.Locals[(int)k];
            if (c.player.gold < def.Cost) return "军资不足。";
            c.player.gold -= def.Cost;
            city.localBlocks[plotIndex] = (int)k;
            return $"{def.Name}已落成。";
        }

        public static string RemoveLocal(CampaignState c, CityData city, int plotIndex)
        {
            if (!IsCityAvailable(c, city) || plotIndex < 0 || plotIndex >= CampaignConstants.PlotCount) return "无法拆除。";
            LocalKind k = (LocalKind)city.localBlocks[plotIndex];
            if (k == LocalKind.None) return "该地块不是民生建筑。";
            NeighborhoodStats ward = GetNeighborhood(city);
            if (k == LocalKind.Home && ward.Beds - 4 < ward.Families) return "仍有住户，请先在其他位置增建民居。";
            city.localBlocks[plotIndex] = (int)LocalKind.None;
            int refund = CampaignCatalog.Locals[(int)k].Cost / 2;
            c.player.gold += refund;
            return $"拆除{CampaignCatalog.Locals[(int)k].Name}，收回 {refund} 军资。";
        }

        public static string DevelopCity(CityData city)
        {
            city.Ensure();
            string completed = "";
            if (city.project.active && --city.project.remaining <= 0)
            {
                int idx = (int)city.project.kind;
                city.buildingLevels[idx] = Math.Min(3, city.buildingLevels[idx] + 1);
                completed = $"{city.name} · {CampaignCatalog.Buildings[idx].Name}建成，达到 {city.buildingLevels[idx]} 级";
                city.project = new BuildProject();
            }
            int watch = BuildingLevel(city, BuildingKind.Tower);
            city.garrison = Math.Min(150 + watch * 15, city.garrison + 2 + 2 * watch);
            NeighborhoodStats ward = GetNeighborhood(city);
            int supply = city.harvest + FoodDaily(city);
            int nextFamilies = Math.Min(ward.Beds, Math.Min(ward.Families + 2, supply));
            city.harvest = Math.Min(GranaryCapacity(city), Math.Max(0, supply - nextFamilies));
            if (nextFamilies < ward.Families)
            {
                completed += (string.IsNullOrEmpty(completed) ? "" : "。") + $"{city.name}缺粮，迁出 {ward.Families - nextFamilies} 户";
            }
            city.families = nextFamilies;
            city.revenue = Math.Min(300, city.revenue + IncomeDaily(city));
            if (city.festival > 0) city.festival--;
            return completed;
        }

        public static string ClaimCityResource(CampaignState c, CityData city, bool gold)
        {
            if (!IsCityAvailable(c, city)) return "此城已关闭。";
            if (gold)
            {
                int amt = city.revenue;
                c.player.gold += amt;
                city.revenue = 0;
                return $"领取军资 {amt}。";
            }
            int reserve = Math.Max(0, city.families - FoodDaily(city));
            int food = Math.Max(0, city.harvest - reserve);
            c.player.food += food;
            city.harvest -= food;
            return $"取粮 {food}，已为现有住户留足明日口粮。";
        }

        public static string StoreFoodInCity(CampaignState c, CityData city)
        {
            if (!IsCityAvailable(c, city)) return "此城已关闭。";
            int count = Math.Min(10, Math.Min(c.player.food, GranaryCapacity(city) - city.harvest));
            if (count <= 0) return "军中无余粮或本城已满仓。";
            c.player.food -= count;
            city.harvest += count;
            return $"已拨 {count} 份粮草入城。";
        }

        public static string HoldFestival(CampaignState c, CityData city)
        {
            NeighborhoodStats ward = GetNeighborhood(city);
            if (!IsCityAvailable(c, city) || city.festival > 0 || c.invitations <= 0 || ward.Families < 4 || ward.OpenMarkets <= 0)
                return "尚未达到开市条件（需 4 户以上居民、至少 1 座营业市摊与 1 张灯帖）。";
            c.invitations--;
            city.festival = 3;
            c.player.morale = Math.Min(100, c.player.morale + 10);
            return "华灯初上！士气 +10，三日内每日收入额外 +20 军资。";
        }

        // -------------------- Items & Equipment --------------------

        public static string CollectLoot(CampaignState c, EnemyParty enemy, int kills)
        {
            var drops = new List<string>();
            void AddSpoil(SpoilId id, int n)
            {
                c.bag.AddSpoil(id, n);
                drops.Add($"{CampaignCatalog.Spoils[(int)id].Name} ×{n}");
            }
            void AddGear(GearId id)
            {
                c.bag.AddGear(id, 1);
                drops.Add($"{CampaignCatalog.Gear[(int)id].Name} ×1");
            }

            AddSpoil(SpoilId.Timber, 1 + kills / 12);
            SpoilId relic = enemy.IsCity ? SpoilId.Gem : (enemy.IsLord ? SpoilId.Bronze : (enemy.id == "river" ? SpoilId.Herbs : SpoilId.Ration));
            AddSpoil(relic, 1 + kills / 20);
            AddSpoil(SpoilId.Manual, 1 + kills / 35);

            GearId[] pool = enemy.IsCity ? new[] { GearId.Coat, GearId.Jade }
                          : enemy.IsLord ? new[] { GearId.Saddle, GearId.Seal, GearId.Wraps }
                          : enemy.id == "black" ? new[] { GearId.Saddle }
                          : enemy.id == "river" ? new[] { GearId.Pannier }
                          : new[] { GearId.Boots };
            AddGear(pool[(c.day + kills) % pool.Length]);
            string equipDrop = ArmorySystem.RollBattleEquipmentDrop(c, enemy, kills);
            if (!string.IsNullOrEmpty(equipDrop)) drops.Add($"军械 {equipDrop}");
            Stable.Award(c, enemy, kills, drops);
            return "缴获　" + string.Join("、", drops);
        }

        public static string UseSpoil(CampaignState c, SpoilId id)
        {
            if (c.bag.GetSpoil(id) <= 0) return "没有该物品。";
            switch (id)
            {
                case SpoilId.Manual: c.training += 4; break;
                case SpoilId.Ration: c.player.food += 12; break;
                case SpoilId.Herbs:
                    if (c.player.morale >= 100) return "士气已满。";
                    c.player.morale = Math.Min(100, c.player.morale + 8);
                    break;
                default:
                    return CampaignCatalog.Spoils[(int)id].Detail;
            }
            c.bag.AddSpoil(id, -1);
            return $"已使用{CampaignCatalog.Spoils[(int)id].Name}。";
        }

        public static string EquipGear(CampaignState c, GearId id)
        {
            if (c.bag.GetGear(id) <= 0) return "尚未拥有该装备。";
            GearDef def = CampaignCatalog.Gear[(int)id];
            c.worn.Set(def.Slot, id);
            return $"已装备{def.Name}。";
        }

        public static string BuyGear(CampaignState c, GearId id)
        {
            GearDef def = CampaignCatalog.Gear[(int)id];
            if (def.Price <= 0) return "该装备无需购买。";
            if (c.bag.GetGear(id) > 0) return "已拥有该装备。";
            if (c.player.gold < def.Price) return "军资不足。";
            c.player.gold -= def.Price;
            c.bag.AddGear(id, 1);
            c.worn.Set(def.Slot, id);
            return $"购入并装备{def.Name}（-{def.Price} 军资）。";
        }

        public static string SellSpoil(CampaignState c, SpoilId id)
        {
            if (c.bag.GetSpoil(id) <= 0) return "没有可出售的物品。";
            SpoilDef def = CampaignCatalog.Spoils[(int)id];
            c.bag.AddSpoil(id, -1);
            c.player.gold += def.Price;
            return $"售出{def.Name}，获得军资 +{def.Price}。";
        }
    }
}
