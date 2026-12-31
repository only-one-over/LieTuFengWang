using System;
using System.Collections.Generic;
using UnityEngine;

namespace RiverMarch.City
{
    public struct MarketShelfOffer
    {
        public int StockCount;
        public float CommonWeight;
        public float FineWeight;
        public float MasterworkWeight;
        public float ExquisiteWeight;

        public MarketQualityTier HighestUnlocked =>
            ExquisiteWeight > 0f ? MarketQualityTier.Exquisite :
            MasterworkWeight > 0f ? MarketQualityTier.Masterwork :
            FineWeight > 0f ? MarketQualityTier.Fine :
            MarketQualityTier.Common;
    }

    public struct CityYieldCaps
    {
        public int LaborCapMax;
        public float FoodCap;
        public float PopulationCap;
        public float ProductionCap;
        public float SpecialtyCap;
    }

    public sealed class CityEconomySystem
    {
        public static readonly float[] QualityThresholds = { 30f, 60f, 90f };

        /// <summary>
        /// Per-tier output ceilings so Tier 1 reaches Fine (30+), Tier 2 reaches Masterwork (60+),
        /// and Tier 3 unlocks Exquisite (90+) market goods without allowing Tier 1 spam to bypass upgrades.
        /// </summary>
        public static CityYieldCaps GetYieldCaps(int cityTier) => cityTier switch
        {
            <= 1 => new CityYieldCaps { LaborCapMax = 42, FoodCap = 45f, PopulationCap = 40f, ProductionCap = 40f, SpecialtyCap = 35f },
            2 => new CityYieldCaps { LaborCapMax = 84, FoodCap = 85f, PopulationCap = 75f, ProductionCap = 75f, SpecialtyCap = 70f },
            _ => new CityYieldCaps { LaborCapMax = 140, FoodCap = 135f, PopulationCap = 120f, ProductionCap = 120f, SpecialtyCap = 115f }
        };

        /// <summary>
        /// Computes labor capacity, allocates workers strictly by priority
        /// (Food -> Production -> Commerce/Defense), and updates all 5 city attributes.
        /// Efficiency = (assignedLabor / requiredLabor) * loyaltyFactor.
        /// </summary>
        public static void Recalculate(CityLayoutState layout, Func<string, CityBuildingDef> resolveDef)
        {
            if (layout == null || resolveDef == null) return;
            var sum = layout.Summary;
            sum.Ensure();

            int housing = 0;
            float basePopAttr = 0f;
            float baseLoyalty = 50f;
            var active = new List<(PlacedBuildingRecord rec, CityBuildingDef def)>(32);

            foreach (var rec in layout.EnumerateAll())
            {
                var def = resolveDef(rec.buildingDefId);
                if (def == null) continue;
                rec.assignedLabor = 0;
                if (rec.state == BuildingState.Constructing || rec.state == BuildingState.Ruined)
                    continue;
                housing += Mathf.RoundToInt(def.housingCapacity * def.GetLevelScale(rec.level));
                basePopAttr += def.populationYield * def.GetLevelScale(rec.level);
                baseLoyalty += def.loyaltyYield * (0.7f + 0.3f * rec.level);
                active.Add((rec, def));
            }

            // Loyalty baseline clamps [0..100]; siege starvation erodes it
            float loyalty = Mathf.Clamp(baseLoyalty - sum.siegeStarveDays * 8f, 0f, 100f);
            sum.attributes.loyalty = loyalty;
            float loyaltyFactor = Mathf.Lerp(0.55f, 1.15f, loyalty / 100f);

            CityYieldCaps caps = GetYieldCaps(sum.cityTier);
            sum.populationCount = Math.Max(8, housing);
            int rawLaborCap = Math.Max(4, Mathf.RoundToInt((housing + basePopAttr * 0.5f) * Mathf.Lerp(0.70f, 1.10f, loyalty / 100f)));
            sum.laborCap = Math.Min(rawLaborCap, caps.LaborCapMax);

            // Sort allocation priority: 0=Food, 1=Production(Workshop/Core), 2=Commerce/Defense/Military
            active.Sort((a, b) => PriorityOf(a.def).CompareTo(PriorityOf(b.def)));

            int remaining = sum.laborCap;
            int used = 0;
            float food = 0f, pop = 0f, prod = 0f, spec = 0f;

            for (int i = 0; i < active.Count; i++)
            {
                var (rec, def) = active[i];
                int req = Math.Max(0, def.laborRequired);
                int assigned = req == 0 ? 0 : Math.Min(req, remaining);
                rec.assignedLabor = assigned;
                remaining -= assigned;
                used += assigned;

                float laborRatio = req == 0 ? 1f : assigned / (float)req;
                float dmgMult = rec.state == BuildingState.Damaged ? 0.65f : 1f;
                float eff = laborRatio * loyaltyFactor * dmgMult;
                float lvScale = def.GetLevelScale(rec.level);

                food += def.foodYield * lvScale * eff;
                pop += def.populationYield * lvScale * eff;
                prod += def.productionYield * lvScale * eff;
                spec += def.specialtyYield * lvScale * eff;
            }

            sum.laborUsed = used;
            sum.attributes.food = Mathf.Min(food, caps.FoodCap);
            sum.attributes.population = Mathf.Min(pop, caps.PopulationCap);
            sum.attributes.production = Mathf.Min(prod, caps.ProductionCap);
            sum.attributes.specialty = Mathf.Min(spec, caps.SpecialtyCap);
        }

        private static int PriorityOf(CityBuildingDef def) => def.category switch
        {
            BuildingCategory.Food => 0,
            BuildingCategory.Core => 1,
            BuildingCategory.Workshop => 1,
            _ => 2
        };

        /// <summary>
        /// Computes market shelf stock count & quality tier weights from an attribute value.
        /// Thresholds: 30 (Fine), 60 (Masterwork), 90 (Exquisite).
        /// </summary>
        public static MarketShelfOffer EvaluateMarketShelf(float attributeValue, float loyalty = 60f)
        {
            float v = Mathf.Max(0f, attributeValue);
            int stock = Mathf.Clamp(2 + Mathf.FloorToInt(v / 12f), 2, 24);
            float loyaltyBonus = Mathf.Lerp(-4f, 6f, Mathf.Clamp01(loyalty / 100f));
            float score = v + loyaltyBonus;

            float wFine = score >= QualityThresholds[0] ? Mathf.Lerp(0.18f, 0.42f, Mathf.Clamp01((score - 30f) / 30f)) : 0f;
            float wMast = score >= QualityThresholds[1] ? Mathf.Lerp(0.12f, 0.34f, Mathf.Clamp01((score - 60f) / 30f)) : 0f;
            float wExq  = score >= QualityThresholds[2] ? Mathf.Lerp(0.08f, 0.25f, Mathf.Clamp01((score - 90f) / 30f)) : 0f;
            float wCom  = Mathf.Max(0.15f, 1f - wFine - wMast - wExq);
            float sum = wCom + wFine + wMast + wExq;

            return new MarketShelfOffer
            {
                StockCount = stock,
                CommonWeight = wCom / sum,
                FineWeight = wFine / sum,
                MasterworkWeight = wMast / sum,
                ExquisiteWeight = wExq / sum
            };
        }

        /// <summary>
        /// Queues construction repair on a single Ruined or Damaged building.
        /// </summary>
        public static bool RepairSingle(CityLayoutState layout, int uid, Func<string, CityBuildingDef> resolveDef)
        {
            var rec = layout.FindByUid(uid);
            if (rec == null || (rec.state != BuildingState.Ruined && rec.state != BuildingState.Damaged)) return false;
            var def = resolveDef(rec.buildingDefId);
            if (def == null) return false;
            rec.state = BuildingState.Constructing;
            rec.buildProgress = 0.25f;
            layout.GetOrCreateChunk(CityLayoutState.GetChunkCoord(rec.gridX), CityLayoutState.GetChunkCoord(rec.gridZ)).MarkDirty();
            return true;
        }

        /// <summary>
        /// One-click repair queue for every Ruined or Damaged building in the city.
        /// </summary>
        public static int RepairAll(CityLayoutState layout, Func<string, CityBuildingDef> resolveDef)
        {
            int count = 0;
            foreach (var rec in layout.EnumerateAll())
            {
                if (rec.state != BuildingState.Ruined && rec.state != BuildingState.Damaged) continue;
                var def = resolveDef(rec.buildingDefId);
                if (def == null) continue;
                rec.state = BuildingState.Constructing;
                rec.buildProgress = 0.25f;
                layout.GetOrCreateChunk(CityLayoutState.GetChunkCoord(rec.gridX), CityLayoutState.GetChunkCoord(rec.gridZ)).MarkDirty();
                count++;
            }
            return count;
        }

        /// <summary>
        /// Advances construction & repair queue consuming city Production per day.
        /// </summary>
        public static int AdvanceProductionTick(CityLayoutState layout, Func<string, CityBuildingDef> resolveDef, float days = 1f)
        {
            Recalculate(layout, resolveDef);
            float pool = Mathf.Max(4f, layout.Summary.attributes.production) * Mathf.Max(0.1f, days);
            int completed = 0;

            foreach (var rec in layout.EnumerateAll())
            {
                if (pool <= 0f) break;
                if (rec.state != BuildingState.Constructing) continue;
                var def = resolveDef(rec.buildingDefId);
                if (def == null) continue;
                float workNeeded = Mathf.Max(1f, def.buildWork * (1f - rec.buildProgress));
                float spend = Mathf.Min(pool, workNeeded);
                rec.buildProgress = Mathf.Clamp01(rec.buildProgress + spend / Mathf.Max(1f, def.buildWork));
                pool -= spend;
                if (rec.buildProgress >= 0.999f)
                {
                    rec.state = BuildingState.Intact;
                    rec.hp = def.GetMaxHp(rec.level);
                    rec.buildProgress = 1f;
                    layout.GetOrCreateChunk(CityLayoutState.GetChunkCoord(rec.gridX), CityLayoutState.GetChunkCoord(rec.gridZ)).MarkDirty();
                    completed++;
                }
            }
            if (completed > 0) Recalculate(layout, resolveDef);
            return completed;
        }

        /// <summary>
        /// Governor auto-build: if the city has an assigned template (built-in or player custom),
        /// prioritizes constructing/upgrading the next missing step in that template; otherwise falls back
        /// to AutoBuildPolicy when idle labor and production exist.
        /// </summary>
        public static PlacedBuildingRecord TryGovernorAutoBuild(
            CityLayoutState layout, Func<string, CityBuildingDef> resolveDef, out PlacementRejectReason lastReason)
        {
            lastReason = PlacementRejectReason.None;
            if (layout?.Summary == null || resolveDef == null) return null;

            // 1. Template-driven construction first (built-in or player custom blueprint!)
            if (!string.IsNullOrEmpty(layout.Summary.templateId))
            {
                var tpl = CityTemplateLibrary.ResolveTemplate(layout.Summary.templateId);
                if (tpl != null)
                {
                    var built = CityTemplateLibrary.BuildNextStepFromTemplate(layout, tpl, resolveDef, out lastReason);
                    if (built != null) return built;
                }
            }

            var policy = layout.Summary.autoBuildPolicy;
            if (policy == AutoBuildPolicy.None) return null;
            Recalculate(layout, resolveDef);

            int idleLabor = layout.Summary.laborCap - layout.Summary.laborUsed;
            if (idleLabor < 2 || layout.Summary.attributes.production < 4f) return null;

            string[] queue = policy switch
            {
                AutoBuildPolicy.Defense => new[] { "barracks_camp", "tower_arrow", "tower_catapult", "house_res" },
                AutoBuildPolicy.Civic => new[] { "house_res", "farm_field", "granary_barn", "mill_wind" },
                AutoBuildPolicy.CommerceSpecialty => new[] { "market_stall", "workshop_smith", "stable_ranch", "workshop_bowyer" },
                _ => new[] { "house_res", "farm_field", "workshop_smith", "market_stall", "barracks_camp" }
            };

            int half = CityLayoutState.TierHalfCells(layout.Summary.cityTier) - 4;
            for (int q = 0; q < queue.Length; q++)
            {
                var def = resolveDef(queue[q]);
                if (def == null || def.minCityTier > layout.Summary.cityTier) continue;
                for (int r = 4; r <= half; r += 3)
                {
                    for (int z = -r; z <= r; z += 3)
                    {
                        for (int x = -r; x <= r; x += 3)
                        {
                            if (Math.Abs(x) < r && Math.Abs(z) < r) continue;
                            var reason = layout.CanPlace(def, x, z, 0, resolveDef);
                            if (reason == PlacementRejectReason.None)
                            {
                                var placed = layout.Place(def, x, z, 0, resolveDef, BuildingState.Constructing, 1, checkRules: false);
                                Recalculate(layout, resolveDef);
                                return placed;
                            }
                            lastReason = reason;
                        }
                    }
                }
            }
            return null;
        }
    }
}
