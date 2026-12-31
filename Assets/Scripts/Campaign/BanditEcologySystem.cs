using System;
using System.Collections.Generic;
using UnityEngine;

namespace RiverMarch.Campaign
{
    public struct BanditArchetypeInfo
    {
        public BanditArchetype Kind;
        public string Name;
        public string Title;
        public int MinCount;
        public int MaxCount;
        public float BaseSpeed;
        public int UnlockDay;
        public string Lore;
    }

    /// <summary>
    /// Webband-inspired living Mount & Blade Bandit & Raiding Ecosystem:
    /// - 5 tiered raider archetypes (Looters, Forest Bandits, Mountain Bandits, Steppe Raiders, Deserters)
    /// - 4 regional Bandit Lairs accumulating stolen treasury, draining nearby prosperity, and spawning raiders
    /// - Living WorldMap AI: Patrol around lairs, Hunt weaker caravans/villagers, Flee stronger armies
    /// - Carried stolen loot ("赃物挂身"): raiding a caravan transfers its purse & cargo onto the bandit
    /// - Player Village Raiding with militia defense, cooldown, prosperity drop, infamy penalty, and lord response.
    /// </summary>
    public static class BanditEcologySystem
    {
        public const int TargetLairCount = 4;
        public const int TargetBanditCount = 7;
        public const int MaxBanditCount = 9;
        public const float LairInfluenceRange = 240f;
        public const float LairDailyProsperityDrain = 0.6f;
        public const int LairDailyPurseGain = 35;
        public const int LairRespawnIntervalDays = 6;
        public const int VillageRaidCooldownDays = 7;

        public static readonly BanditArchetypeInfo[] Archetypes =
        {
            new()
            {
                Kind = BanditArchetype.Looters,
                Name = "荒原劫匪",
                Title = "一阶游匪",
                MinCount = 8,
                MaxCount = 14,
                BaseSpeed = 13.5f,
                UnlockDay = 1,
                Lore = "「留下买路财，饶你们一条狗命！」"
            },
            new()
            {
                Kind = BanditArchetype.ForestBandits,
                Name = "密林游贼",
                Title = "二阶弓匪",
                MinCount = 10,
                MaxCount = 16,
                BaseSpeed = 15.0f,
                UnlockDay = 1,
                Lore = "「林中箭雨防不胜防，商队最怕经过此地。」"
            },
            new()
            {
                Kind = BanditArchetype.MountainBandits,
                Name = "山岭悍匪",
                Title = "三阶重匪",
                MinCount = 12,
                MaxCount = 20,
                BaseSpeed = 12.8f,
                UnlockDay = 5,
                Lore = "「此山是我开！重甲斧盾，寻常官兵不敢近前。」"
            },
            new()
            {
                Kind = BanditArchetype.SteppeRaiders,
                Name = "霜原马贼",
                Title = "三阶骑匪",
                MinCount = 10,
                MaxCount = 16,
                BaseSpeed = 17.2f,
                UnlockDay = 3,
                Lore = "「来去如风的北境骑射，专盯落单商队下手。」"
            },
            new()
            {
                Kind = BanditArchetype.Deserters,
                Name = "战场逃兵",
                Title = "四阶溃兵",
                MinCount = 14,
                MaxCount = 22,
                BaseSpeed = 14.5f,
                UnlockDay = 1,
                Lore = "「大战溃散的精锐正卒，军械齐整，凶悍异常。」"
            },
        };

        private static readonly (string id, string name, BanditArchetype kind, float x, float y)[] LairSites =
        {
            ("lair_waste",    "荒原匪营", BanditArchetype.Looters,         840f, 545f),
            ("lair_forest",   "松林贼寨", BanditArchetype.ForestBandits,   655f, 805f),
            ("lair_mountain", "断崖黑寨", BanditArchetype.MountainBandits, 1005f, 308f),
            ("lair_steppe",   "冰原狼窟", BanditArchetype.SteppeRaiders,   1475f, 255f),
        };

        public static BanditArchetypeInfo GetInfo(BanditArchetype kind) =>
            Archetypes[Mathf.Clamp((int)kind, 0, Archetypes.Length - 1)];

        public static string AiModeLabel(BanditAiMode mode) => mode switch
        {
            BanditAiMode.HuntCaravan => "猎杀商队",
            BanditAiMode.Flee => "望风逃窜",
            _ => "游荡劫掠"
        };

        public static Roster BuildBanditRoster(BanditArchetype kind, int count)
        {
            count = Math.Max(4, count);
            var r = new Roster();
            switch (kind)
            {
                case BanditArchetype.Looters:
                {
                    int arc = Math.Max(1, count / 4);
                    int cav = count >= 11 ? 1 : 0;
                    r[TroopKind.Infantry] = Math.Max(2, count - arc - cav);
                    r[TroopKind.Archer] = arc;
                    r[TroopKind.Cavalry] = cav;
                    break;
                }
                case BanditArchetype.ForestBandits:
                {
                    int sharp = Math.Max(2, count / 3);
                    int arc = Math.Max(2, count / 3);
                    r[TroopKind.Sharpshooter] = sharp;
                    r[TroopKind.Archer] = arc;
                    r[TroopKind.Runner] = Math.Max(2, count - sharp - arc);
                    break;
                }
                case BanditArchetype.MountainBandits:
                {
                    int axe = Math.Max(3, count / 3);
                    int guard = Math.Max(2, count / 3);
                    int xbow = Math.Max(1, count / 5);
                    r[TroopKind.Axe] = axe;
                    r[TroopKind.Guard] = guard;
                    r[TroopKind.Crossbow] = xbow;
                    r[TroopKind.Infantry] = Math.Max(0, count - axe - guard - xbow);
                    break;
                }
                case BanditArchetype.SteppeRaiders:
                {
                    int ha = Math.Max(2, count / 3);
                    int qiang = Math.Max(2, count / 4);
                    r[TroopKind.HorseArcher] = ha;
                    r[TroopKind.Qiang] = qiang;
                    r[TroopKind.Cavalry] = Math.Max(2, count - ha - qiang);
                    break;
                }
                default: // Deserters
                {
                    int guard = Math.Max(3, count / 3);
                    int pike = Math.Max(2, count / 4);
                    int cav = Math.Max(2, count / 5);
                    int xbow = Math.Max(2, count - guard - pike - cav);
                    r[TroopKind.Guard] = guard;
                    r[TroopKind.Pikeman] = pike;
                    r[TroopKind.Cataphract] = cav;
                    r[TroopKind.HeavyCrossbow] = xbow;
                    break;
                }
            }
            return r;
        }

        // -------------------- Initialization & Sanitization --------------------

        public static void InitializeEcology(CampaignState c)
        {
            if (c == null) return;
            c.EnsureCargoOrigins();
            c.lairs.Clear();
            EnsureLairs(c, forceFull: true);
            EnsureBandits(c);
        }

        public static void Sanitize(CampaignState c)
        {
            if (c == null) return;
            c.EnsureCargoOrigins();
            for (int i = c.lairs.Count - 1; i >= 0; i--)
            {
                BanditLairData l = c.lairs[i];
                if (l == null || string.IsNullOrEmpty(l.id) || float.IsNaN(l.x) || float.IsNaN(l.y))
                {
                    c.lairs.RemoveAt(i);
                    continue;
                }
                l.Ensure();
            }
            if (c.lairs.Count == 0 && c.clearedLairs == 0)
                EnsureLairs(c, forceFull: true);

            for (int i = c.enemies.Count - 1; i >= 0; i--)
            {
                EnemyParty e = c.enemies[i];
                if (e == null) { c.enemies.RemoveAt(i); continue; }
                e.Ensure();
                if (e.targetX <= 1f && e.targetY <= 1f) { e.targetX = e.x; e.targetY = e.y; }
            }
        }

        public static void EnsureLairs(CampaignState c, bool forceFull = false)
        {
            if (c == null) return;
            c.EnsureCargoOrigins();
            for (int i = 0; i < LairSites.Length && c.lairs.Count < TargetLairCount; i++)
            {
                var site = LairSites[i];
                if (c.lairs.Exists(x => x.id == site.id)) continue;
                float lx = site.x, ly = site.y;
                CampaignRules.SnapToSafeLand(c, ref lx, ref ly, 14f, 68f);
                int tierBoost = (int)site.kind * 3;
                c.lairs.Add(new BanditLairData
                {
                    id = site.id,
                    name = site.name,
                    kind = site.kind,
                    x = lx,
                    y = ly,
                    strength = 14f + tierBoost,
                    purse = 200 + tierBoost * 35,
                    createdDay = Math.Max(1, c.day),
                    discovered = true
                });
                if (!forceFull) break; // Respawn at most 1 lair per cycle
            }
        }

        public static void EnsureBandits(CampaignState c)
        {
            if (c == null) return;
            c.EnsureCargoOrigins();
            if (c.lairs.Count == 0) return;

            int guardIter = 0;
            while (c.enemies.Count < TargetBanditCount && guardIter++ < 12)
            {
                // Pick the lair with the fewest active bands
                BanditLairData pick = null;
                int minAlive = int.MaxValue;
                for (int i = 0; i < c.lairs.Count; i++)
                {
                    BanditLairData l = c.lairs[i];
                    if (c.day < GetInfo(l.kind).UnlockDay && c.enemies.Count >= 3) continue;
                    int alive = 0;
                    for (int j = 0; j < c.enemies.Count; j++)
                        if (c.enemies[j].lairId == l.id) alive++;
                    if (alive < minAlive) { minAlive = alive; pick = l; }
                }
                if (pick == null) pick = c.lairs[0];
                SpawnBandFromLair(c, pick, c.day * 17 + c.enemies.Count * 11 + guardIter);
            }
        }

        public static EnemyParty SpawnBandFromLair(CampaignState c, BanditLairData lair, int seed)
        {
            if (c == null || lair == null) return null;
            BanditArchetypeInfo info = GetInfo(lair.kind);
            // Webband early-day scaling: small manageable parties early, full strength by Day 16
            int earlyMax = Math.Min(info.MaxCount, 9 + c.day / 2);
            int low = Math.Min(info.MinCount, earlyMax);
            int size = low + Math.Abs(seed * 7) % Math.Max(1, earlyMax - low + 1);

            float ang = (Math.Abs(seed * 41) % 360) * Mathf.Deg2Rad;
            float dist = 45f + (Math.Abs(seed * 19) % 75);
            float bx = lair.x + Mathf.Cos(ang) * dist;
            float by = lair.y + Mathf.Sin(ang) * dist;
            CampaignRules.SnapToSafeLand(c, ref bx, ref by, 14f, 60f);

            var band = new EnemyParty
            {
                id = $"band_{lair.kind}_{c.day}_{Math.Abs(seed)}_{c.enemies.Count}",
                name = info.Name,
                x = bx,
                y = by,
                targetX = bx,
                targetY = by,
                banditKind = lair.kind,
                aiMode = BanditAiMode.Patrol,
                lairId = lair.id,
                speed = info.BaseSpeed,
                troops = BuildBanditRoster(lair.kind, size),
                lootPurse = 25 + (int)lair.kind * 20,
                lootCargo = new CargoInventory()
            };
            c.enemies.Add(band);
            return band;
        }

        /// <summary>
        /// Mount & Blade Deserters: when a lord loses a battle, scattered veterans may form a dangerous
        /// Deserter raiding party carrying army gear and silver.
        /// </summary>
        public static EnemyParty TrySpawnDesertersFromDefeat(CampaignState c, LordData defeated)
        {
            if (c == null || defeated == null || c.enemies.Count >= MaxBanditCount) return null;
            float dx = defeated.x + 22f, dy = defeated.y - 18f;
            CampaignRules.SnapToSafeLand(c, ref dx, ref dy, 12f, 52f);
            int size = Mathf.Clamp(12 + c.day / 4, 12, 20);
            var des = new EnemyParty
            {
                id = $"deserters_{defeated.faction}_{c.day}_{c.enemies.Count}",
                name = $"{CampaignCatalog.FactionBanner(defeated.faction)}溃散逃兵",
                x = dx,
                y = dy,
                targetX = dx,
                targetY = dy,
                banditKind = BanditArchetype.Deserters,
                aiMode = BanditAiMode.Patrol,
                speed = GetInfo(BanditArchetype.Deserters).BaseSpeed,
                troops = BuildBanditRoster(BanditArchetype.Deserters, size),
                lootPurse = 120,
                lootCargo = new CargoInventory()
            };
            c.enemies.Add(des);
            CampaignRules.AddNews(c, $"{defeated.name}部溃散，部分兵卒沦为【{des.name}】在附近流窜！");
            return des;
        }

        // -------------------- Living WorldMap Raider AI (Patrol / Hunt Caravan / Flee) --------------------

        public static void DecideBanditBehavior(CampaignState c, EnemyParty band, int index)
        {
            if (c == null || band == null || band.troops.Total <= 0) return;
            band.Ensure();

            int myPower = band.troops.Total;

            // 1. Flee from visibly stronger Player or nearby Lords (with hysteresis: start < 105, stop > 165 so bandits never ping-pong!)
            float fleeRadius = band.aiMode == BanditAiMode.Flee ? 165f : 105f;
            float threatX = 0f, threatY = 0f;
            float threatDist = float.MaxValue;
            float pDist = CampaignRules.Distance(band.x, band.y, c.player.x, c.player.y);
            if (pDist < fleeRadius && c.player.troops.Total >= Mathf.CeilToInt(myPower * 1.25f))
            {
                threatDist = pDist;
                threatX = c.player.x;
                threatY = c.player.y;
            }
            if (c.officers != null)
            {
                float lordRadius = band.aiMode == BanditAiMode.Flee ? 150f : 95f;
                for (int i = 0; i < c.officers.Count; i++)
                {
                    LordData l = c.officers[i];
                    if (l.recovery > 0 || l.capturedByPlayer) continue;
                    float ld = CampaignRules.Distance(band.x, band.y, l.x, l.y);
                    if (ld < lordRadius && ld < threatDist && l.troops.Total >= Mathf.CeilToInt(myPower * 1.20f))
                    {
                        threatDist = ld;
                        threatX = l.x;
                        threatY = l.y;
                    }
                }
            }
            if (threatDist < fleeRadius)
            {
                bool alreadyFleeingFar = band.aiMode == BanditAiMode.Flee
                    && CampaignRules.Distance(band.x, band.y, band.targetX, band.targetY) > 36f;
                band.aiMode = BanditAiMode.Flee;
                band.huntingTraderId = "";
                if (!alreadyFleeingFar)
                {
                    float dx = band.x - threatX;
                    float dy = band.y - threatY;
                    float len = Mathf.Max(1f, Mathf.Sqrt(dx * dx + dy * dy));
                    float fx = Mathf.Clamp(band.x + (dx / len) * 160f, 80f, CampaignConstants.MapWidth - 80f);
                    float fy = Mathf.Clamp(band.y + (dy / len) * 160f, 80f, CampaignConstants.MapHeight - 80f);
                    CampaignRules.SnapToSafeLand(c, ref fx, ref fy, 10f, 45f);
                    band.targetX = fx;
                    band.targetY = fy;
                }
                return;
            }

            // 2. Hunt weaker Caravans / Villager Convoys (Webband 1-band-per-convoy rule!)
            if (c.traders != null && c.traders.Count > 0)
            {
                TraderPartyData prey = null;
                float bestScore = 270f;
                for (int i = 0; i < c.traders.Count; i++)
                {
                    TraderPartyData tr = c.traders[i];
                    if (tr == null || tr.recoveryDays > 0 || tr.troops.Total <= 0) continue;
                    if (tr.troops.Total > Mathf.CeilToInt(myPower * 1.15f)) continue;
                    // Don't double-team a convoy already hunted by another band
                    bool taken = false;
                    for (int j = 0; j < c.enemies.Count; j++)
                    {
                        if (c.enemies[j] != band && c.enemies[j].huntingTraderId == tr.id) { taken = true; break; }
                    }
                    if (taken) continue;
                    float d = CampaignRules.Distance(band.x, band.y, tr.x, tr.y);
                    float score = d - (tr.id == band.huntingTraderId ? 40f : 0f);
                    if (score < bestScore) { bestScore = score; prey = tr; }
                }
                if (prey != null)
                {
                    band.aiMode = BanditAiMode.HuntCaravan;
                    band.huntingTraderId = prey.id;
                    band.targetX = prey.x;
                    band.targetY = prey.y;
                    return;
                }
            }

            // 3. Patrol smoothly around home lair (salt with previous target so each waypoint rotates instead of repeating!)
            band.aiMode = BanditAiMode.Patrol;
            band.huntingTraderId = "";
            if (CampaignRules.Distance(band.x, band.y, band.targetX, band.targetY) <= 24f)
            {
                BanditLairData home = !string.IsNullOrEmpty(band.lairId) ? c.lairs.Find(x => x.id == band.lairId) : null;
                float cx = home != null ? home.x : band.x;
                float cy = home != null ? home.y : band.y;
                int salt = Mathf.RoundToInt(band.targetX * 13f + band.targetY * 29f);
                int baseHash = Math.Abs(c.day * 97 + index * 31 + salt + band.id.GetHashCode());
                float bestX = cx, bestY = cy;
                for (int attempt = 0; attempt < 6; attempt++)
                {
                    int h = Math.Abs(baseHash + attempt * 67);
                    float ang = (h % 360) * Mathf.Deg2Rad;
                    float r = 75f + (h % 145);
                    float px = Mathf.Clamp(cx + Mathf.Cos(ang) * r, 80f, CampaignConstants.MapWidth - 80f);
                    float py = Mathf.Clamp(cy + Mathf.Sin(ang) * r, 80f, CampaignConstants.MapHeight - 80f);
                    CampaignRules.SnapToSafeLand(c, ref px, ref py, 12f, 55f);
                    bestX = px; bestY = py;
                    // Prefer same-bank patrol points so bandits don't cross rivers unnecessarily
                    if (!CrossesDeepWaterSegment(band.x, band.y, px, py) && CampaignRules.Distance(band.x, band.y, px, py) >= 48f)
                        break;
                }
                band.targetX = bestX;
                band.targetY = bestY;
            }
        }

        private static bool CrossesDeepWaterSegment(float x0, float y0, float x1, float y1)
        {
            for (int k = 1; k <= 6; k++)
            {
                float t = k / 7f;
                float mx = Mathf.Lerp(x0, x1, t);
                float my = Mathf.Lerp(y0, y1, t);
                if (CampaignReliefMath.WaterSdf(mx, my) < 2f) return true;
            }
            return false;
        }

        public static void MoveBandits(CampaignState c, float dtSeconds)
        {
            if (c?.enemies == null || dtSeconds <= 0f) return;
            for (int i = 0; i < c.enemies.Count; i++)
            {
                EnemyParty band = c.enemies[i];
                if (band == null) continue;
                DecideBanditBehavior(c, band, i);
                float bx = band.x, by = band.y;
                float spd = band.speed * CampaignRules.TerrainAt(c, bx, by).factor;
                CampaignRules.MoveTowards(ref bx, ref by, band.targetX, band.targetY, spd * dtSeconds);
                if (CampaignReliefMath.WaterSdf(bx, by) < 4f && CampaignReliefMath.RoadDistance(c, bx, by) > 12f)
                    CampaignRules.SnapToSafeLand(c, ref bx, ref by, 8f, 0f);
                band.x = bx;
                band.y = by;
            }
        }

        // -------------------- Stolen Loot Transfer ("赃物挂身") --------------------

        /// <summary>
        /// Resolves a bandit ambush on a caravan/villager convoy. If the bandits win, the convoy's
        /// purse and cargo physically transfer onto the bandit party so whoever defeats them reclaims it!
        /// </summary>
        public static string ResolveCaravanAmbush(CampaignState c, EnemyParty raider, TraderPartyData trader)
        {
            if (c == null || raider == null || trader == null) return "";
            raider.Ensure();
            trader.Ensure();

            int guardPow = trader.troops.Total;
            int raidPow = raider.troops.Total;
            if (guardPow >= raidPow)
            {
                int bLoss = Math.Max(1, raidPow / 3);
                raider.troops = BuildBanditRoster(raider.banditKind, Math.Max(3, raidPow - bLoss));
                trader.troops = CampaignRules.BuildMilitia(Math.Max(4, guardPow - 2));
                raider.huntingTraderId = "";
                CampaignRules.AddNews(c, $"{trader.name}击退了{raider.name}的截杀！");
                return "";
            }

            // Bandits win -> transfer purse & cargo onto the bandit!
            raider.lootPurse += Math.Max(30, trader.purse);
            for (int i = 0; i < CampaignConstants.GoodCount; i++)
            {
                GoodKind g = (GoodKind)i;
                if (trader.cargo[g] > 0)
                {
                    raider.lootCargo[g] += trader.cargo[g];
                    trader.cargo[g] = 0;
                }
            }
            raider.huntingTraderId = "";
            CampaignRules.AddNews(c, $"{raider.name}劫掠了{trader.name}，满载赃货逃窜！");

            if (trader.kind == TraderKind.PlayerClanCaravan)
            {
                trader.recoveryDays = 3;
                trader.troops = new Roster();
                return $"警报：家族商队【{trader.name}】遭{raider.name}洗劫（赃物已挂在该匪帮身上，剿灭即可追回）！";
            }
            c.traders.Remove(trader);
            return "";
        }

        public static string CollectBanditStolenLoot(CampaignState c, EnemyParty enemy)
        {
            if (c == null || enemy == null) return "";
            enemy.Ensure();
            var parts = new List<string>();
            if (enemy.lootPurse > 0)
            {
                c.player.gold += enemy.lootPurse;
                parts.Add($"追回赃银 +{enemy.lootPurse} 资");
                enemy.lootPurse = 0;
            }
            int freeLoad = Math.Max(0, CampaignRules.CargoHoldCapacity(c) - CampaignRules.CargoLoad(c));
            for (int i = 0; i < CampaignConstants.GoodCount; i++)
            {
                GoodKind g = (GoodKind)i;
                int qty = enemy.lootCargo[g];
                if (qty <= 0) continue;
                int w = CampaignCatalog.Wares[i].Weight;
                int take = Math.Min(qty, freeLoad / w);
                if (take > 0)
                {
                    EconomySystem.NoteCargoOrigin(c, g, enemy.x, enemy.y, take);
                    c.cargo[g] += take;
                    freeLoad -= take * w;
                    parts.Add($"{CampaignCatalog.Wares[i].Name} ×{take}");
                }
                enemy.lootCargo[g] = 0;
            }
            return parts.Count > 0 ? "追缴商队赃物：" + string.Join("、", parts) : "";
        }

        // -------------------- Daily Lair & Ecology Tick --------------------

        public static void TickDaily(CampaignState c)
        {
            if (c == null) return;
            c.EnsureCargoOrigins();

            // 1. Lair treasury growth & strength scaling
            for (int i = 0; i < c.lairs.Count; i++)
            {
                BanditLairData l = c.lairs[i];
                l.Ensure();
                l.purse = Math.Min(1400, l.purse + LairDailyPurseGain);
                l.strength = Math.Min(36f, l.strength + 0.35f);
            }

            // 2. Non-stacking prosperity drain on nearby settlements (Webband fix: check nearest/any lair once)
            if (c.lairs.Count > 0 && c.cities != null)
            {
                for (int ci = 0; ci < c.cities.Count; ci++)
                {
                    CityData city = c.cities[ci];
                    if (city.kind == SettlementKind.Relic) continue;
                    bool threatened = false;
                    for (int li = 0; li < c.lairs.Count; li++)
                    {
                        if (CampaignRules.Distance(city.x, city.y, c.lairs[li].x, c.lairs[li].y) <= LairInfluenceRange)
                        {
                            threatened = true;
                            break;
                        }
                    }
                    if (threatened)
                        city.prosperity = Mathf.Max(15f, city.prosperity - LairDailyProsperityDrain);
                }
            }

            // 3. Periodically rebuild cleared lairs & replenish roaming bands from active lairs
            if (c.lairs.Count < TargetLairCount && c.day % LairRespawnIntervalDays == 0)
                EnsureLairs(c, forceFull: false);
            EnsureBandits(c);
        }

        // -------------------- Lair Assault & Clear --------------------

        public static EnemyParty BuildLairAssaultEnemy(BanditLairData lair)
        {
            if (lair == null) return null;
            lair.Ensure();
            int count = Mathf.Clamp(Mathf.RoundToInt(lair.strength), 10, 36);
            return new EnemyParty
            {
                id = "lair_" + lair.id,
                assaultLairId = lair.id,
                name = lair.name + "守匪",
                x = lair.x,
                y = lair.y,
                banditKind = lair.kind,
                troops = BuildBanditRoster(lair.kind, count),
                lootPurse = 0,
                lootCargo = new CargoInventory()
            };
        }

        public static string ClearLair(CampaignState c, string lairId)
        {
            if (c?.lairs == null || string.IsNullOrEmpty(lairId)) return "";
            int idx = c.lairs.FindIndex(x => x.id == lairId);
            if (idx < 0) return "";
            BanditLairData lair = c.lairs[idx];
            c.lairs.RemoveAt(idx);
            c.clearedLairs++;
            c.player.gold += lair.purse;
            c.renown += 8;

            // Clear lair link on surviving roaming bands
            for (int i = 0; i < c.enemies.Count; i++)
                if (c.enemies[i].lairId == lairId) c.enemies[i].lairId = "";

            // Restore prosperity (+6) to all nearby settlements!
            int relieved = 0;
            for (int i = 0; i < c.cities.Count; i++)
            {
                if (CampaignRules.Distance(c.cities[i].x, c.cities[i].y, lair.x, lair.y) <= LairInfluenceRange)
                {
                    c.cities[i].prosperity = Mathf.Min(95f, c.cities[i].prosperity + 6f);
                    relieved++;
                }
            }
            string msg = $"端掉匪巢【{lair.name}】！缴获巢穴赃款 +{lair.purse} 资，声望 +8，周边 {relieved} 处城村繁荣度 +6！";
            CampaignRules.AddNews(c, msg);
            return msg;
        }

        // -------------------- Player Village Raiding & Militia --------------------

        public static int VillageRaidCooldownLeft(CampaignState c, CityData village)
        {
            if (c == null || village == null || village.raidedDay < 0) return 0;
            return Math.Max(0, VillageRaidCooldownDays - (c.day - village.raidedDay));
        }

        public static int EstimateVillageMilitia(CityData village)
        {
            if (village == null) return 8;
            return Mathf.Clamp(Mathf.RoundToInt(village.prosperity / 3f) + village.garrison / 3, 8, 28);
        }

        public static EnemyParty BuildVillageMilitiaEnemy(CityData village)
        {
            if (village == null) return null;
            int n = EstimateVillageMilitia(village);
            int arc = Math.Max(2, n / 3);
            int guard = Math.Max(1, n / 5);
            var r = Roster.Create(Math.Max(4, n - arc - guard), 0, arc);
            r[TroopKind.Guard] = guard;
            return new EnemyParty
            {
                id = "raid_village_" + village.id,
                raidVillageCityId = village.id,
                name = village.name + "护村民兵",
                x = village.x,
                y = village.y,
                troops = r
            };
        }

        public static string ApplyVillageRaidPenalty(CampaignState c, CityData village)
        {
            if (c == null || village == null) return "";
            bool atWar = CampaignRules.IsHostile(c, village);
            // Redirect nearest active lord of the village's faction to rush to defend/avenge!
            LordData nearestLord = null;
            float bestD = float.MaxValue;
            if (c.officers != null)
            {
                for (int i = 0; i < c.officers.Count; i++)
                {
                    LordData l = c.officers[i];
                    if (l.isPlayerClanParty || l.recovery > 0 || l.capturedByPlayer || l.faction != village.faction) continue;
                    float d = CampaignRules.Distance(l.x, l.y, village.x, village.y);
                    if (d < bestD) { bestD = d; nearestLord = l; }
                }
            }
            if (nearestLord != null) nearestLord.destination = village.id;

            if (atWar)
                return $"对敌国村庄【{village.name}】发动劫掠！" + (nearestLord != null ? $"敌将{nearestLord.name}已闻讯驰援！" : "");

            c.renown = Math.Max(0, c.renown - 6);
            if (c.officers != null)
            {
                for (int i = 0; i < c.officers.Count; i++)
                {
                    if (!c.officers[i].isPlayerClanParty && c.officers[i].faction == village.faction)
                        NobleSystem.AddRelation(c, c.officers[i].id, -6, rippleClan: false);
                }
            }
            CampaignRules.AddNews(c, $"{c.player.name}悍然洗劫和平村庄{village.name}，四境震怒！");
            return $"洗劫和平村庄！声望 -6，{CampaignCatalog.FactionBanner(village.faction)}诸领主好感 -6" +
                   (nearestLord != null ? $"，{nearestLord.name}已挥师赶来！" : "！");
        }

        public static string CompleteVillageRaid(CampaignState c, CityData village)
        {
            if (c == null || village == null) return "";
            village.Ensure();
            int gold = Mathf.RoundToInt(140f + village.prosperity * 2.4f);
            int food = 24;
            c.player.gold += gold;
            c.player.food += food;
            village.raidedDay = c.day;
            village.prosperity = Mathf.Max(15f, village.prosperity - 20f);
            village.garrison = Math.Max(4, village.garrison / 2);

            var plundered = new List<string> { $"军资 +{gold}", $"粮草 +{food}" };
            GoodKind spec = CampaignRules.Specialty(village);
            GoodKind[] goods = spec == GoodKind.Grain ? new[] { GoodKind.Grain } : new[] { GoodKind.Grain, spec };
            int freeLoad = Math.Max(0, CampaignRules.CargoHoldCapacity(c) - CampaignRules.CargoLoad(c));
            for (int i = 0; i < goods.Length; i++)
            {
                GoodKind g = goods[i];
                int w = CampaignCatalog.Wares[(int)g].Weight;
                int want = g == GoodKind.Grain ? 5 : 3;
                int take = Math.Min(want, freeLoad / w);
                if (take > 0)
                {
                    EconomySystem.NoteCargoOrigin(c, g, village.x, village.y, take);
                    c.cargo[g] += take;
                    freeLoad -= take * w;
                    plundered.Add($"{CampaignCatalog.Wares[(int)g].Name} ×{take}");
                }
            }
            string msg = $"洗劫【{village.name}】得手（村落繁荣度 -20）：{string.Join("、", plundered)}！";
            CampaignRules.AddNews(c, $"{village.name}遭{c.player.name}洗劫，浓烟滚滚。");
            return msg;
        }
    }
}
