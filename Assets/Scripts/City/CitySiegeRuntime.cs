using System;
using System.Collections.Generic;
using RiverMarch.Campaign;
using UnityEngine;

namespace RiverMarch.City
{
    public enum CityCaptureOutcome
    {
        None = 0,
        DirectAssault = 1, // HQ destroyed or garrisonPool == 0 (fast, ruins persist, loyalty drops!)
        Surrender = 2      // Starvation or low loyalty/morale deterrence (100% intact takeover!)
    }

    public struct TowerShotEvent
    {
        public int TowerUid;
        public string TowerDefId;
        public Vector3 Origin;
        public Vector3 TargetPos;
        public float Damage;
        public int TargetIndex;
    }

    public struct ReinforcementSpawnEvent
    {
        public int SpawnerUid;
        public string SpawnerDefId;
        public Vector3 WorldPos;
    }

    /// <summary>
    /// Decoupled, zero-GC siege runtime bridging modular CityLayoutState into 3D siege battles:
    /// 1. Dual-track capture:
    ///    - DirectAssault: HQ ruined OR garrisonPool depleted -> fast capture, loyalty drops, ruins persist
    ///    - Surrender: starvation days exhausted OR loyalty <= threshold -> 100% intact takeover
    /// 2. Screen-capped defender reinforcements spawning from intact Barracks / Stable / HQ.
    ///    Destroying a barracks/stable immediately disables its spawn anchor!
    /// 3. Wall-mounted defense towers (ArrowTower / WallCatapult) enforcing outer attackRange AND inner blindRadius.
    /// 4. Post-battle ruin persistence & seamless repair via CityEconomySystem.
    /// </summary>
    public sealed class CitySiegeRuntime
    {
        public CityLayoutState Layout { get; }
        public Func<string, CityBuildingDef> ResolveDef { get; }
        public CityCaptureOutcome Outcome { get; private set; } = CityCaptureOutcome.None;

        public int MaxActiveDefenders = 48;
        public float ReinforcementInterval = 4.5f;
        public float SurrenderLoyaltyThreshold = 15f;
        public int MaxStarvationDays = 5;
        public float DirectAssaultLoyaltyPenalty = 35f;

        public Func<int, bool> IsTowerCrewed;

        private float _reinforceTimer;
        private int _spawnRoundRobin;
        private readonly Dictionary<int, float> _towerCooldowns = new();
        private readonly List<PlacedBuildingRecord> _spawnerCache = new(8);
        private readonly List<PlacedBuildingRecord> _towerCache = new(16);
        private bool _cachesDirty = true;

        public event Action<CityCaptureOutcome> OnCityCaptured;
        public event Action<int> OnBuildingRuined;

        public CitySiegeRuntime(CityLayoutState layout, Func<string, CityBuildingDef> resolveDef)
        {
            Layout = layout ?? throw new ArgumentNullException(nameof(layout));
            ResolveDef = resolveDef ?? throw new ArgumentNullException(nameof(resolveDef));
            RebuildCaches();
        }

        public void MarkDirty() => _cachesDirty = true;

        public void RebuildCaches()
        {
            _spawnerCache.Clear();
            _towerCache.Clear();
            foreach (var rec in Layout.EnumerateAll())
            {
                if (rec.state == BuildingState.Ruined || rec.state == BuildingState.Constructing) continue;
                var def = ResolveDef(rec.buildingDefId);
                if (def == null) continue;
                if (def.isSpawnPoint) _spawnerCache.Add(rec);
                if (def.isDefenseTower) _towerCache.Add(rec);
            }
            _cachesDirty = false;
        }

        public int IntactSpawnerCount
        {
            get { if (_cachesDirty) RebuildCaches(); return _spawnerCache.Count; }
        }

        public int ActiveTowerCount
        {
            get { if (_cachesDirty) RebuildCaches(); return _towerCache.Count; }
        }

        public PlacedBuildingRecord FindHq()
        {
            foreach (var rec in Layout.EnumerateAll())
            {
                var def = ResolveDef(rec.buildingDefId);
                if (def != null && def.isHQ) return rec;
            }
            return null;
        }

        /// <summary>
        /// Returns the world Z coordinate of the southern-most intact wall or gate segment
        /// (e.g. -40m for the Tier-1/Tier-2 inner wall ring), so attackers deploy right outside
        /// the actual gatehouse instead of far out at TierHalfCells * CellSize (-90m)!
        /// </summary>
        public float GetSouthWallWorldZ()
        {
            float minZ = float.MaxValue;
            foreach (var rec in Layout.EnumerateAll())
            {
                var def = ResolveDef(rec.buildingDefId);
                if (def == null || !def.isWall || rec.state == BuildingState.Ruined) continue;
                float wz = (rec.gridZ + 0.5f) * CityBuildingCatalog.CellSize;
                if (wz < minZ) minZ = wz;
            }
            return minZ < float.MaxValue * 0.5f ? minZ : -40f;
        }

        /// <summary>
        /// Deals siege damage to a building. Flips Damaged (<60%) or Ruined (<=0%),
        /// marks its chunk isDirty, invalidates spawner/tower caches, and triggers DirectAssault if HQ falls.
        /// </summary>
        public bool DamageBuilding(int uid, float amount, FactionId attackerFaction)
        {
            if (amount <= 0f || Outcome != CityCaptureOutcome.None) return false;
            var rec = Layout.FindByUid(uid);
            if (rec == null || rec.state == BuildingState.Ruined) return false;
            var def = ResolveDef(rec.buildingDefId);
            if (def == null) return false;

            float maxHp = def.GetMaxHp(rec.level);
            rec.hp = Mathf.Max(0f, rec.hp - amount);
            var chunk = Layout.GetOrCreateChunk(CityLayoutState.GetChunkCoord(rec.gridX), CityLayoutState.GetChunkCoord(rec.gridZ));

            if (rec.hp <= 0.001f)
            {
                rec.state = BuildingState.Ruined;
                chunk.MarkDirty();
                _cachesDirty = true;
                OnBuildingRuined?.Invoke(rec.uid);
                if (def.isHQ) CompleteCapture(CityCaptureOutcome.DirectAssault, attackerFaction);
            }
            else if (rec.hp < maxHp * 0.60f && rec.state == BuildingState.Intact)
            {
                rec.state = BuildingState.Damaged;
                chunk.MarkDirty();
            }
            return true;
        }

        /// <summary>
        /// Registers defender casualties against garrisonPool and triggers DirectAssault if depleted.
        /// </summary>
        public void ReportDefenderCasualties(int lost, FactionId attackerFaction)
        {
            if (lost <= 0 || Outcome != CityCaptureOutcome.None) return;
            Layout.Summary.garrisonPool = Math.Max(0, Layout.Summary.garrisonPool - lost);
            if (Layout.Summary.garrisonPool == 0)
                CompleteCapture(CityCaptureOutcome.DirectAssault, attackerFaction);
        }

        /// <summary>
        /// Checks strategic siege surrender condition (starvation OR loyalty deterrence).
        /// On Surrender, 100% of buildings, market stock, and labor stay intact!
        /// </summary>
        public bool EvaluateSurrenderCondition(int starveDaysAdded, float moralePressure, FactionId attackerFaction)
        {
            if (Outcome != CityCaptureOutcome.None) return false;
            if (starveDaysAdded > 0)
            {
                Layout.Summary.siegeStarveDays += starveDaysAdded;
                Layout.Summary.attributes.loyalty = Mathf.Max(0f, Layout.Summary.attributes.loyalty - starveDaysAdded * 8f);
            }
            if (moralePressure > 0f)
                Layout.Summary.attributes.loyalty = Mathf.Max(0f, Layout.Summary.attributes.loyalty - moralePressure);

            bool starvedOut = Layout.Summary.siegeStarveDays >= MaxStarvationDays;
            bool deterrenceBroken = Layout.Summary.attributes.loyalty <= SurrenderLoyaltyThreshold;
            if (starvedOut || deterrenceBroken)
            {
                CompleteCapture(CityCaptureOutcome.Surrender, attackerFaction);
                return true;
            }
            return false;
        }

        private void CompleteCapture(CityCaptureOutcome outcome, FactionId attackerFaction)
        {
            if (Outcome != CityCaptureOutcome.None) return;
            Outcome = outcome;
            if (outcome == CityCaptureOutcome.DirectAssault)
            {
                Layout.Summary.attributes.loyalty = Mathf.Max(5f, Layout.Summary.attributes.loyalty - DirectAssaultLoyaltyPenalty);
            }
            else if (outcome == CityCaptureOutcome.Surrender)
            {
                // Intact peaceful takeover restores slight order & preserves 100% of structures
                Layout.Summary.siegeStarveDays = 0;
                Layout.Summary.attributes.loyalty = Mathf.Max(35f, Layout.Summary.attributes.loyalty);
            }
            OnCityCaptured?.Invoke(outcome);
        }

        /// <summary>
        /// Spawns a single defender reinforcement when activeDefenderCount < MaxActiveDefenders
        /// and garrisonPool > 0, picking round-robin from intact Barracks / Stable / HQ anchors.
        /// </summary>
        public bool TrySpawnReinforcement(float dt, int activeDefenderCount, out ReinforcementSpawnEvent evt)
        {
            evt = default;
            if (Outcome != CityCaptureOutcome.None) return false;
            if (Layout.Summary.garrisonPool <= 0 || activeDefenderCount >= MaxActiveDefenders) return false;

            if (_cachesDirty) RebuildCaches();
            if (_spawnerCache.Count == 0) return false;

            _reinforceTimer += dt;
            if (_reinforceTimer < ReinforcementInterval) return false;
            _reinforceTimer = 0f;

            var sp = _spawnerCache[_spawnRoundRobin % _spawnerCache.Count];
            _spawnRoundRobin++;
            var def = ResolveDef(sp.buildingDefId);
            if (def == null) return false;

            Vector2Int door = def.GetRotatedDoorCell(sp.gridX, sp.gridZ, sp.rotSteps);
            Vector3 wp = CityLayoutState.CellToWorldCenter(door.x, door.y);

            Layout.Summary.garrisonPool--;
            evt = new ReinforcementSpawnEvent
            {
                SpawnerUid = sp.uid,
                SpawnerDefId = sp.buildingDefId,
                WorldPos = wp
            };
            return true;
        }

        /// <summary>
        /// Updates all intact defense towers and emits TowerShotEvents for targets strictly
        /// inside [blindRadius, attackRange]. Respects tower cooldown & level scaling.
        /// </summary>
        public int TickDefenseTowers(float dt, IList<Vector3> attackerPositions, List<TowerShotEvent> outShots)
        {
            outShots?.Clear();
            if (Outcome != CityCaptureOutcome.None || attackerPositions == null || attackerPositions.Count == 0)
                return 0;

            if (_cachesDirty) RebuildCaches();
            int fired = 0;
            for (int i = 0; i < _towerCache.Count; i++)
            {
                var rec = _towerCache[i];
                var def = ResolveDef(rec.buildingDefId);
                if (def == null || def.attackRange <= 0.1f) continue;
                // Unmanned wall engines stop firing until/unless an operator mans them!
                if (IsTowerCrewed != null && !IsTowerCrewed(rec.uid)) continue;

                float cd = _towerCooldowns.TryGetValue(rec.uid, out var curCd) ? curCd - dt : 0f;
                if (cd > 0f) { _towerCooldowns[rec.uid] = cd; continue; }

                Vector2Int fp = def.GetRotatedFootprint(rec.rotSteps);
                float muzzleY = rec.buildingDefId == "tower_arrow" ? 9.4f
                    : (rec.buildingDefId == "tower_catapult" ? 8.6f
                    : (rec.buildingDefId == "tower_ballista_wall" ? 7.6f : 7.0f));
                Vector3 origin = new(
                    (rec.gridX + fp.x * 0.5f) * CityBuildingCatalog.CellSize,
                    muzzleY,
                    (rec.gridZ + fp.y * 0.5f) * CityBuildingCatalog.CellSize);

                float minR2 = def.blindRadius * def.blindRadius;
                float maxR2 = def.attackRange * def.attackRange;
                int bestIdx = -1;
                float bestDist2 = float.MaxValue;

                for (int a = 0; a < attackerPositions.Count; a++)
                {
                    Vector3 ap = attackerPositions[a];
                    float dx = ap.x - origin.x;
                    float dz = ap.z - origin.z;
                    float d2 = dx * dx + dz * dz;
                    // Enforce blind zone AND outer attack range!
                    if (d2 < minR2 || d2 > maxR2) continue;
                    if (d2 < bestDist2) { bestDist2 = d2; bestIdx = a; }
                }

                if (bestIdx >= 0)
                {
                    _towerCooldowns[rec.uid] = Mathf.Max(0.25f, def.attackInterval);
                    float dmg = def.attackDamage * def.GetLevelScale(rec.level);
                    outShots?.Add(new TowerShotEvent
                    {
                        TowerUid = rec.uid,
                        TowerDefId = rec.buildingDefId,
                        Origin = origin,
                        TargetPos = attackerPositions[bestIdx],
                        Damage = dmg,
                        TargetIndex = bestIdx
                    });
                    fired++;
                }
                else
                {
                    _towerCooldowns[rec.uid] = 0f;
                }
            }
            return fired;
        }

        public string BuildStatusText(string objective = "城市攻坚")
        {
            if (Outcome == CityCaptureOutcome.Surrender)
                return "夺城 · 守军开城纳降（城建100%完好）";
            if (Outcome == CityCaptureOutcome.DirectAssault)
                return "夺城 · 强攻破城（废墟待修）";
            var hq = FindHq();
            int hqPct = 0;
            if (hq != null)
            {
                var def = ResolveDef(hq.buildingDefId);
                float maxHp = def != null ? def.GetMaxHp(hq.level) : 1200f;
                hqPct = Mathf.RoundToInt(Mathf.Clamp01(hq.hp / Mathf.Max(1f, maxHp)) * 100f);
            }
            return $"{objective} · 主堡 {hqPct}%  |  守军池 {Layout.Summary.garrisonPool} · 兵营 {IntactSpawnerCount} · 塔防 {ActiveTowerCount}";
        }
    }

    /// <summary>
    /// Persists the Custom Battle / City Workshop sandbox city in PlayerPrefs so players can
    /// freely edit walls/gates/towers/barracks in CityBuilder and immediately assault THAT exact city!
    /// </summary>
    public static class CitySandboxStorage
    {
        public const string PrefKey = "RiverMarch.CityLab.Layout.v10";

        [Serializable]
        private sealed class Payload
        {
            public CitySummaryData summary = new();
            public List<CityChunkData> chunks = new();
        }

        public static void Save(CityLayoutState layout)
        {
            if (layout?.Summary == null) return;
            var payload = new Payload { summary = layout.Summary, chunks = layout.Chunks ?? new List<CityChunkData>() };
            PlayerPrefs.SetString(PrefKey, JsonUtility.ToJson(payload));
            PlayerPrefs.Save();
        }

        public static void Clear()
        {
            PlayerPrefs.DeleteKey(PrefKey);
            PlayerPrefs.Save();
        }

        public static CityLayoutState LoadOrCreateDefault(Func<string, CityBuildingDef> resolveDef)
        {
            string json = PlayerPrefs.GetString(PrefKey, "");
            if (!string.IsNullOrEmpty(json))
            {
                try
                {
                    var payload = JsonUtility.FromJson<Payload>(json);
                    if (payload?.summary != null && payload.chunks != null)
                    {
                        payload.summary.Ensure();
                        var loaded = new CityLayoutState(payload.summary, payload.chunks);
                        if (loaded.EnumerateAll() != null)
                        {
                            bool any = false;
                            foreach (var _ in loaded.EnumerateAll()) { any = true; break; }
                            if (any)
                            {
                                CityEconomySystem.Recalculate(loaded, resolveDef);
                                return loaded;
                            }
                        }
                    }
                }
                catch (Exception) { }
            }

            return CreateTier3CapitalLayout(resolveDef);
        }

        /// <summary>
        /// Builds a showcase Tier-3 double-walled Imperial Capital ("皇城 · 3级主城")
        /// exercising EVERY building category, enlarged twin-tower gates, thickened 4.0m ramparts,
        /// wall-mounted Arrow Towers & nerfed Catapults (12.6s reload), spike barricades, and nature decorations!
        /// </summary>
        public static CityLayoutState CreateTier3CapitalLayout(Func<string, CityBuildingDef> resolveDef)
        {
            var summary = new CitySummaryData
            {
                cityId = "lab_tier3_capital",
                cityTier = 2, // Start at 2 so UpgradeCityTier(3) constructs the real outer wall ring cleanly!
                garrisonPool = 100,
                autoBuildPolicy = AutoBuildPolicy.Balanced
            };
            summary.attributes.loyalty = 78f;
            var layout = new CityLayoutState(summary, new List<CityChunkData>());
            layout.EnsureDefaultStarterLayout(resolveDef);
            layout.UpgradeCityTier(3, resolveDef); // Builds real double-wall outer ring at [-40..39] with 4 more Twin-Tower Gates!

            void Put(string id, int x, int z, int lv = 3, int rotSteps = 0)
            {
                var def = resolveDef(id);
                if (def != null) layout.Place(def, x, z, rotSteps, resolveDef, BuildingState.Intact, Mathf.Min(lv, def.maxLevel), checkRules: false);
            }
            void UpgradeWall(int x, int z, string toId, int lv = 3)
            {
                var w = layout.FindAtCell(x, z, resolveDef);
                if (w != null && layout.UpgradeWallInPlace(w.uid, toId, resolveDef))
                    w.level = lv;
            }

            // Clear 1 adjacent wall_stone cell on each side of every enlarged 5.4m Twin-Tower Gatehouse
            // so NO wall blocks encroach into the grand archway opening!
            void ClearWallAt(int x, int z)
            {
                var w = layout.FindAtCell(x, z, resolveDef);
                if (w != null && w.buildingDefId == "wall_stone") layout.Remove(w.uid);
            }
            foreach (int rz in new[] { -40, -20, 19, 39 }) { ClearWallAt(-2, rz); ClearWallAt(1, rz); } // S/N gates
            foreach (int rx in new[] { -40, -20, 19, 39 }) { ClearWallAt(rx, -2); ClearWallAt(rx, 1); } // W/E gates

            // Upgrade all Tier-3 capital wall & gate segments to level 3 so deckY = 6.00m matches
            // Gatehouse_TwinTower bridge deck (5.25m) AND wall_stairs Lv3 top (5.25m) with zero step mismatch!
            foreach (var rec in layout.EnumerateAll())
            {
                var d = resolveDef(rec.buildingDefId);
                if (d != null && (d.isWall || d.isGate))
                {
                    rec.level = 3;
                    rec.hp = d.GetMaxHp(3);
                }
            }

            // Inner Citadel HQ level 3
            var hq = layout.FindAtCell(0, 0, resolveDef);
            if (hq != null) { hq.level = 3; hq.hp = resolveDef("hq_keep").GetMaxHp(3); }

            // Inner Citadel Wards ([-17..16], cohesive urban blocks framing central HQ plaza)
            Put("barracks_camp", 7, 8, 3);
            Put("granary_barn", -10, 8, 3);
            Put("workshop_smith", -15, 8, 3);
            Put("market_stall", 5, -10, 3);
            Put("market_stall", -9, -10, 3);
            Put("house_res", -15, -10, 3);
            Put("house_res", -11, -15, 3);
            Put("house_res", -15, -15, 3);
            Put("house_res", -15, 3, 3);
            Put("house_res", 12, 3, 3);
            Put("house_res", 12, -4, 3);
            Put("house_res", -15, -4, 3);

            // Inner wall arrow towers & wall-mounted catapults (zero ground ballistas/catapults!)
            UpgradeWall(8, -20, "tower_arrow", 3);
            UpgradeWall(-9, -20, "tower_arrow", 3);
            UpgradeWall(8, 19, "tower_arrow", 3);
            UpgradeWall(-9, 19, "tower_arrow", 3);
            UpgradeWall(-13, -20, "tower_catapult", 3);
            UpgradeWall(12, -20, "tower_catapult", 3);

            // Inner Plaza Decorations (buildable nature/well props!)
            Put("deco_well", 5, -5, 1);
            // Tier-3 Capital Grand Tavern inside southern avenue ward (for 3D walk-in family recruitment!)
            Put("tavern_inn", 10, -15, 3);
            Put("deco_tree", -5, -5, 2);
            Put("deco_tree", 5, 5, 1);
            Put("deco_tree", -5, 5, 2);
            Put("deco_bush", -6, -5, 1);
            Put("deco_bush", 6, -5, 1);
            Put("deco_rock", -6, -14, 1);

            // Outer Wall arrow towers, wall-mounted ballistas & catapult batteries (all mounted atop thickened 4.0m walls!)
            UpgradeWall(-7, -40, "tower_arrow", 3);
            UpgradeWall(6, -40, "tower_arrow", 3);
            UpgradeWall(-9, -40, "tower_ballista_wall", 3);
            UpgradeWall(8, -40, "tower_ballista_wall", 3);
            UpgradeWall(-18, -40, "tower_arrow", 3);
            UpgradeWall(17, -40, "tower_arrow", 3);
            UpgradeWall(-12, -40, "tower_catapult", 3);
            UpgradeWall(11, -40, "tower_catapult", 3);

            // Walkable stone stairs (wall_stairs, 1x3 cells, rotSteps=2 => high end +Z flips to -Z overlapping cleanly into thickened 4.0m walls!)
            Put("wall_stairs", -15, -39, 3, rotSteps: 2); // Outer west stair (top z=-78.1m inside [-81,-77] wall, bottom z=-71.9m)
            Put("wall_stairs",  14, -39, 3, rotSteps: 2); // Outer east stair
            Put("wall_stairs",  -6, -19, 3, rotSteps: 2); // Inner west stair (top z=-38.1m inside [-41,-37] wall, bottom z=-31.9m)
            Put("wall_stairs",   5, -19, 3, rotSteps: 2); // Inner east stair

            // Spike barricades flanking south outer gatehouse
            foreach (int bx in new[] { -5, -4, -3, -2, 2, 3, 4, 5 })
                Put("barricade_spike", bx, -42, 1);

            // Outer Economic & Production Districts (grouped residential, market, farm & artisan quarters!)
            Put("farm_field", -32, 6, 3);
            Put("farm_field", -32, -8, 3);
            Put("farm_field", -32, -22, 3);
            Put("mill_wind", -26, 6, 3);
            Put("mill_wind", -26, -8, 3);
            Put("granary_barn", -26, -22, 3);
            Put("market_stall", -10, -32, 3);
            Put("market_stall", 6, -32, 3);
            Put("house_res", -15, -27, 2);
            Put("house_res", -10, -27, 2);
            Put("house_res", 6, -27, 2);
            Put("house_res", 11, -27, 2);
            Put("stable_ranch", 26, 6, 3);
            Put("workshop_carpenter", 26, -8, 3);
            Put("workshop_bowyer", 26, -18, 3);
            Put("workshop_quarry", 26, 18, 3);
            Put("house_res", -14, 26, 2);
            Put("house_res", -8, 26, 2);
            Put("house_res", 6, 26, 2);
            Put("house_res", 12, 26, 2);

            // Scenic boulevard trees, bushes & garden rocks lining the imperial south/north avenues!
            foreach (int az in new[] { -34, -29, -24, 24, 29, 34 })
            {
                Put("deco_tree", -3, az, az % 2 == 0 ? 2 : 1);
                Put("deco_tree", 2, az, az % 2 == 0 ? 1 : 2);
            }
            Put("deco_bush", -4, -34, 1);
            Put("deco_bush", 3, -34, 1);
            Put("deco_rock", -22, 22, 2);
            Put("deco_rock", 20, 22, 1);
            Put("deco_tree", -22, 25, 2);
            Put("deco_tree", 20, 25, 2);

            CityEconomySystem.Recalculate(layout, resolveDef);
            return layout;
        }
    }
}
