using System;
using System.Collections.Generic;
using System.IO;
using RiverMarch.Campaign;
using UnityEngine;

namespace RiverMarch.City
{
    [Serializable]
    public sealed class CityTemplateEntry
    {
        public string buildingDefId = "";
        public int gridX;
        public int gridZ;
        public int rotSteps;
        public int targetLevel = 1;
        public int minTier = 1;
        public bool isWallUpgrade; // True for wall_stone -> tower_arrow / tower_ballista_wall / tower_catapult / gate_main
    }

    [Serializable]
    public sealed class CityTemplateDef
    {
        public string id = "";
        public string name = "";
        public string description = "";
        public bool isBuiltIn;
        public int recommendedTier = 1;
        public AutoBuildPolicy policy = AutoBuildPolicy.Balanced;
        public List<CityTemplateEntry> entries = new();
    }

    /// <summary>
    /// Built-in 3 foundational city templates (Fortress / Granary / Commerce),
    /// AI automatic template-driven city construction, and persistent Player Custom Template library.
    /// </summary>
    public static class CityTemplateLibrary
    {
        public const string IdFortress = "builtin_fortress";
        public const string IdGranary = "builtin_granary";
        public const string IdCommerce = "builtin_commerce";

        private static string CustomTemplatesDir => Path.Combine(Application.persistentDataPath, "CityTemplates");
        private static string CustomTemplatesFile => Path.Combine(CustomTemplatesDir, "custom_templates.json");

        [Serializable]
        private sealed class CustomTemplateListPayload
        {
            public List<CityTemplateDef> templates = new();
        }

        public static List<CityTemplateDef> GetBuiltInTemplates() => new()
        {
            BuildFortressTemplate(),
            BuildGranaryTemplate(),
            BuildCommerceTemplate()
        };

        public static List<CityTemplateDef> GetAllTemplates()
        {
            var list = GetBuiltInTemplates();
            var custom = LoadCustomTemplates();
            for (int i = 0; i < custom.Count; i++) list.Add(custom[i]);
            return list;
        }

        public static CityTemplateDef ResolveTemplate(string templateId)
        {
            if (string.IsNullOrEmpty(templateId)) return null;
            switch (templateId)
            {
                case IdFortress: return BuildFortressTemplate();
                case IdGranary: return BuildGranaryTemplate();
                case IdCommerce: return BuildCommerceTemplate();
            }
            var custom = LoadCustomTemplates();
            for (int i = 0; i < custom.Count; i++)
                if (custom[i] != null && custom[i].id == templateId) return custom[i];
            return null;
        }

        public static string GetTemplateDisplayName(string templateId)
        {
            var tpl = ResolveTemplate(templateId);
            return tpl != null ? tpl.name : "自由建造";
        }

        /// <summary>
        /// Deterministically assigns one of the 3 built-in templates to any AI settlement
        /// based on its settlement kind and regional identity.
        /// </summary>
        public static string PickDefaultTemplateForCity(CityData city)
        {
            if (city == null) return IdGranary;
            if (city.kind == SettlementKind.Castle) return IdFortress;
            if (city.kind == SettlementKind.Village) return IdGranary;
            if (city.kind == SettlementKind.Relic) return IdFortress;

            // Major Cities split across Commerce / Fortress / Granary by regional role
            string id = city.id ?? "";
            if (id is "ironhaven" or "crimsonvale" or "tidewatch" or "stonegate" or "ferryport")
                return IdCommerce;
            if (id is "crownhold" or "obsidian" or "frostfang" or "highridge" or "ashhearth")
                return IdFortress;

            int h = Math.Abs(id.GetHashCode()) % 3;
            return h == 0 ? IdFortress : (h == 1 ? IdGranary : IdCommerce);
        }

        /// <summary>
        /// Applies a template to a city layout:
        /// - Preserves HQ & builds clean perimeter walls for the city's current tier
        /// - Clears existing non-HQ interior buildings when clearInterior=true
        /// - Places all template entries unlocked for layout.Summary.cityTier (skips higher-tier outer rings)
        /// - Updates layout.Summary.templateId & autoBuildPolicy, and recalculates tier-capped economy
        /// </summary>
        public static void ApplyTemplateToLayout(
            CityLayoutState layout,
            CityTemplateDef template,
            Func<string, CityBuildingDef> resolveDef,
            bool instantComplete,
            out int placedCount,
            out int skippedHigherTierCount,
            out int totalCost,
            int maxEntriesToPlace = int.MaxValue)
        {
            placedCount = 0;
            skippedHigherTierCount = 0;
            totalCost = 0;
            if (layout == null || template == null || resolveDef == null) return;

            layout.Summary.Ensure();
            int tier = layout.Summary.cityTier;
            layout.Summary.templateId = template.id;
            layout.Summary.autoBuildPolicy = template.policy;

            // Remove non-HQ / non-perimeter-wall interior buildings for a clean template rebuild
            var toRemove = new List<int>(64);
            foreach (var rec in layout.EnumerateAll())
            {
                var d = resolveDef(rec.buildingDefId);
                if (d == null) continue;
                if (d.isHQ) continue;
                if (d.isWall && layout.IsWallSegmentCell(rec.gridX, rec.gridZ))
                {
                    // Reset upgraded wall turrets back to clean stone wall unless gate opening
                    if (d.isDefenseTower)
                    {
                        rec.buildingDefId = "wall_stone";
                        var stone = resolveDef("wall_stone");
                        if (stone != null) rec.hp = stone.GetMaxHp(rec.level);
                        layout.GetOrCreateChunk(CityLayoutState.GetChunkCoord(rec.gridX), CityLayoutState.GetChunkCoord(rec.gridZ)).MarkDirty();
                    }
                    continue;
                }
                toRemove.Add(rec.uid);
            }
            for (int i = 0; i < toRemove.Count; i++) layout.Remove(toRemove[i]);

            layout.EnsureDefaultStarterLayout(resolveDef);
            if (tier >= 3)
            {
                // Ensure outer wall exists if city is already Tier 3
                int curTier = layout.Summary.cityTier;
                layout.Summary.cityTier = 2;
                layout.UpgradeCityTier(curTier, resolveDef);
            }

            BuildingState targetState = instantComplete ? BuildingState.Intact : BuildingState.Constructing;
            for (int i = 0; i < template.entries.Count; i++)
            {
                if (placedCount >= maxEntriesToPlace) break;
                var e = template.entries[i];
                if (e == null || string.IsNullOrEmpty(e.buildingDefId)) continue;
                var def = resolveDef(e.buildingDefId);
                if (def == null) continue;

                int reqTier = Math.Max(e.minTier, def.minCityTier);
                if (reqTier > tier)
                {
                    skippedHigherTierCount++;
                    continue;
                }

                if (TryApplySingleEntry(layout, e, def, resolveDef, targetState, out int entryCost) != null)
                {
                    placedCount++;
                    totalCost += entryCost;
                }
            }

            CityEconomySystem.Recalculate(layout, resolveDef);
        }

        /// <summary>
        /// Estimates the gold cost to apply all tier-unlocked entries of a template to a city of the given tier.
        /// </summary>
        public static int EstimateTemplateCost(CityTemplateDef template, int cityTier, Func<string, CityBuildingDef> resolveDef, out int unlockedCount)
        {
            unlockedCount = 0;
            if (template == null || resolveDef == null) return 0;
            int cost = 0;
            for (int i = 0; i < template.entries.Count; i++)
            {
                var e = template.entries[i];
                var def = e != null ? resolveDef(e.buildingDefId) : null;
                if (def == null) continue;
                if (Math.Max(e.minTier, def.minCityTier) > cityTier) continue;
                unlockedCount++;
                cost += Mathf.Max(0, def.buildCost);
            }
            return cost;
        }

        /// <summary>
        /// Incremental AI / Governor construction step: finds the first missing entry (or under-leveled building)
        /// in the city's assigned template that is unlocked for its current cityTier and builds/upgrades it.
        /// </summary>
        public static PlacedBuildingRecord BuildNextStepFromTemplate(
            CityLayoutState layout,
            CityTemplateDef template,
            Func<string, CityBuildingDef> resolveDef,
            out PlacementRejectReason lastReason)
        {
            lastReason = PlacementRejectReason.None;
            if (layout?.Summary == null || template == null || resolveDef == null) return null;

            layout.Summary.Ensure();
            int tier = layout.Summary.cityTier;

            // Don't queue a new building if another is already under construction
            foreach (var r in layout.EnumerateAll())
                if (r.state == BuildingState.Constructing) return null;

            // Pass 1: Place next missing entry in template priority order
            for (int i = 0; i < template.entries.Count; i++)
            {
                var e = template.entries[i];
                if (e == null || string.IsNullOrEmpty(e.buildingDefId)) continue;
                var def = resolveDef(e.buildingDefId);
                if (def == null) continue;
                if (Math.Max(e.minTier, def.minCityTier) > tier) continue;

                var existing = layout.FindAtCell(e.gridX, e.gridZ, resolveDef);
                if (e.isWallUpgrade)
                {
                    if (existing != null && existing.buildingDefId == e.buildingDefId) continue;
                    if (existing != null && layout.UpgradeWallInPlace(existing.uid, e.buildingDefId, resolveDef))
                    {
                        existing.state = BuildingState.Constructing;
                        existing.buildProgress = 0.25f;
                        CityEconomySystem.Recalculate(layout, resolveDef);
                        return existing;
                    }
                    continue;
                }

                if (existing != null && existing.buildingDefId == e.buildingDefId) continue;

                var reason = layout.CanPlace(def, e.gridX, e.gridZ, e.rotSteps, resolveDef);
                if (reason == PlacementRejectReason.None)
                {
                    var placed = layout.Place(def, e.gridX, e.gridZ, e.rotSteps, resolveDef, BuildingState.Constructing, 1, checkRules: false);
                    CityEconomySystem.Recalculate(layout, resolveDef);
                    return placed;
                }
                lastReason = reason;
            }

            // Pass 2: Upgrade existing template buildings toward targetLevel (capped by cityTier)
            for (int i = 0; i < template.entries.Count; i++)
            {
                var e = template.entries[i];
                if (e == null) continue;
                var def = resolveDef(e.buildingDefId);
                if (def == null) continue;
                int maxAllowedLv = Mathf.Min(def.maxLevel, Mathf.Min(e.targetLevel, tier));
                if (maxAllowedLv <= 1) continue;

                var existing = layout.FindAtCell(e.gridX, e.gridZ, resolveDef);
                if (existing != null && existing.buildingDefId == e.buildingDefId && existing.state == BuildingState.Intact && existing.level < maxAllowedLv)
                {
                    existing.level++;
                    existing.state = BuildingState.Constructing;
                    existing.buildProgress = 0.35f;
                    existing.hp = def.GetMaxHp(existing.level);
                    layout.GetOrCreateChunk(CityLayoutState.GetChunkCoord(existing.gridX), CityLayoutState.GetChunkCoord(existing.gridZ)).MarkDirty();
                    CityEconomySystem.Recalculate(layout, resolveDef);
                    return existing;
                }
            }

            return null;
        }

        /// <summary>
        /// Daily AI city progression: advances construction, repairs damage, and builds the next step
        /// of the AI city's assigned built-in template.
        /// </summary>
        public static void TickAiCityDay(CityData city, Func<string, CityBuildingDef> resolveDef)
        {
            if (city == null || city.playerOwned || resolveDef == null) return;
            city.Ensure();
            if (string.IsNullOrEmpty(city.citySummary.templateId))
                city.citySummary.templateId = PickDefaultTemplateForCity(city);

            var layout = new CityLayoutState(city.citySummary, city.cityChunks);
            CityEconomySystem.RepairAll(layout, resolveDef);
            CityEconomySystem.AdvanceProductionTick(layout, resolveDef, 1f);

            var tpl = ResolveTemplate(city.citySummary.templateId);
            if (tpl != null)
            {
                BuildNextStepFromTemplate(layout, tpl, resolveDef, out _);
            }
            CityEconomySystem.Recalculate(layout, resolveDef);
        }

        /// <summary>
        /// Captures the player's current city layout into a reusable custom template.
        /// </summary>
        public static CityTemplateDef CaptureFromLayout(CityLayoutState layout, string templateName, Func<string, CityBuildingDef> resolveDef)
        {
            if (layout == null || resolveDef == null) return null;
            string cleanName = string.IsNullOrWhiteSpace(templateName) ? $"自定蓝图 {DateTime.Now:HHmm}" : templateName.Trim();
            var tpl = new CityTemplateDef
            {
                id = "custom_" + Guid.NewGuid().ToString("N").Substring(0, 8),
                name = cleanName,
                description = $"玩家自定城市模板（源自 {layout.Summary.cityTier} 级城布局）",
                isBuiltIn = false,
                recommendedTier = layout.Summary.cityTier,
                policy = layout.Summary.autoBuildPolicy == AutoBuildPolicy.None ? AutoBuildPolicy.Balanced : layout.Summary.autoBuildPolicy
            };

            foreach (var rec in layout.EnumerateAll())
            {
                var def = resolveDef(rec.buildingDefId);
                if (def == null || def.isHQ) continue;

                // Perimeter plain stone walls & default gates are auto-generated by EnsureDefaultStarterLayout / UpgradeCityTier;
                // capture wall turrets/upgrades & any interior walls/buildings!
                bool onPerimeter = layout.IsWallSegmentCell(rec.gridX, rec.gridZ);
                if (onPerimeter && (rec.buildingDefId == "wall_stone" || rec.buildingDefId == "gate_main"))
                    continue;

                int ringMinTier = ResolveCellMinTier(rec.gridX, rec.gridZ);
                tpl.entries.Add(new CityTemplateEntry
                {
                    buildingDefId = rec.buildingDefId,
                    gridX = rec.gridX,
                    gridZ = rec.gridZ,
                    rotSteps = rec.rotSteps,
                    targetLevel = rec.level,
                    minTier = Math.Max(def.minCityTier, ringMinTier),
                    isWallUpgrade = onPerimeter && def.isDefenseTower
                });
            }

            // Sort entries by tier -> category priority (Houses/Food first so labor & food build before workshops/turrets)
            tpl.entries.Sort((a, b) =>
            {
                int tc = a.minTier.CompareTo(b.minTier);
                if (tc != 0) return tc;
                int pa = EntryPriority(resolveDef(a.buildingDefId));
                int pb = EntryPriority(resolveDef(b.buildingDefId));
                return pa.CompareTo(pb);
            });

            return tpl;
        }

        public static List<CityTemplateDef> LoadCustomTemplates()
        {
            string path = CustomTemplatesFile;
            if (!File.Exists(path)) return new List<CityTemplateDef>();
            try
            {
                string json = File.ReadAllText(path);
                var payload = JsonUtility.FromJson<CustomTemplateListPayload>(json);
                return payload?.templates ?? new List<CityTemplateDef>();
            }
            catch (Exception)
            {
                return new List<CityTemplateDef>();
            }
        }

        public static void SaveCustomTemplate(CityTemplateDef template)
        {
            if (template == null || template.isBuiltIn) return;
            var list = LoadCustomTemplates();
            int idx = list.FindIndex(t => t != null && t.id == template.id);
            if (idx >= 0) list[idx] = template;
            else list.Add(template);
            WriteCustomTemplates(list);
        }

        public static bool DeleteCustomTemplate(string templateId)
        {
            if (string.IsNullOrEmpty(templateId)) return false;
            var list = LoadCustomTemplates();
            int removed = list.RemoveAll(t => t != null && t.id == templateId);
            if (removed > 0) WriteCustomTemplates(list);
            return removed > 0;
        }

        private static void WriteCustomTemplates(List<CityTemplateDef> list)
        {
            try
            {
                Directory.CreateDirectory(CustomTemplatesDir);
                var payload = new CustomTemplateListPayload { templates = list ?? new List<CityTemplateDef>() };
                File.WriteAllText(CustomTemplatesFile, JsonUtility.ToJson(payload, true));
            }
            catch (Exception)
            {
                // Non-fatal in sandboxed environments
            }
        }

        private static PlacedBuildingRecord TryApplySingleEntry(
            CityLayoutState layout,
            CityTemplateEntry e,
            CityBuildingDef def,
            Func<string, CityBuildingDef> resolveDef,
            BuildingState state,
            out int cost)
        {
            cost = 0;
            int lv = Mathf.Clamp(Mathf.Min(e.targetLevel, layout.Summary.cityTier), 1, def.maxLevel);
            if (e.isWallUpgrade)
            {
                var wall = layout.FindAtCell(e.gridX, e.gridZ, resolveDef);
                if (wall != null && layout.UpgradeWallInPlace(wall.uid, e.buildingDefId, resolveDef))
                {
                    wall.level = lv;
                    wall.state = state;
                    wall.buildProgress = state == BuildingState.Intact ? 1f : 0.25f;
                    wall.hp = def.GetMaxHp(lv);
                    cost = Mathf.Max(0, def.buildCost);
                    return wall;
                }
                return null;
            }

            if (layout.CanPlace(def, e.gridX, e.gridZ, e.rotSteps, resolveDef) != PlacementRejectReason.None)
                return null;

            var placed = layout.Place(def, e.gridX, e.gridZ, e.rotSteps, resolveDef, state, lv, checkRules: false);
            if (placed != null) cost = Mathf.Max(0, def.buildCost);
            return placed;
        }

        private static int ResolveCellMinTier(int x, int z)
        {
            int ax = Math.Abs(x < 0 ? x + 1 : x);
            int az = Math.Abs(z < 0 ? z + 1 : z);
            int m = Math.Max(ax, az);
            if (m < 20) return 1;
            if (m < 39) return 2;
            return 3;
        }

        private static int EntryPriority(CityBuildingDef def)
        {
            if (def == null) return 9;
            if (def.housingCapacity > 0) return 0;
            return def.category switch
            {
                BuildingCategory.Food => 1,
                BuildingCategory.Civic => 2,
                BuildingCategory.Workshop => 3,
                BuildingCategory.Military => 4,
                BuildingCategory.Defense => 5,
                _ => 6
            };
        }

        // ==================== Built-In 3 Foundational Templates ====================

        private static CityTemplateEntry E(string id, int x, int z, int minTier = 1, int lv = 2, int rot = 0, bool wallUp = false) => new()
        {
            buildingDefId = id, gridX = x, gridZ = z, minTier = minTier, targetLevel = lv, rotSteps = rot, isWallUpgrade = wallUp
        };

        /// <summary>
        /// Template 1: 铁壁边城 (Fortress — strong barracks, arrow/ballista/catapult towers, spike barricades, iron smithy).
        /// </summary>
        private static CityTemplateDef BuildFortressTemplate() => new()
        {
            id = IdFortress,
            name = "铁壁边城",
            description = "军防要塞蓝图：双兵营配密集箭塔、床弩、投石机与城门拒马，守城与募兵能力极强。",
            isBuiltIn = true,
            recommendedTier = 2,
            policy = AutoBuildPolicy.Defense,
            entries = new List<CityTemplateEntry>
            {
                // Tier 1 Inner Citadel ([-18..17] clear of 4m walls & HQ [-2..1])
                E("house_res", -10, -11, 1, 2),
                E("house_res", -15, -11, 1, 2),
                E("house_res", 6, -11, 1, 2),
                E("house_res", 11, -11, 1, 2),
                E("market_stall", -10, -16, 1, 2),
                E("farm_field", 6, -16, 1, 2),
                E("granary_barn", 12, -5, 1, 2),
                E("workshop_smith", -15, -5, 1, 2),
                E("barracks_camp", 6, 8, 1, 3),
                E("barracks_camp", -11, 8, 1, 3),
                E("house_res", -15, 3, 1, 2),
                E("house_res", 12, 3, 1, 2),
                E("wall_stairs", -6, -19, 1, 2, rot: 2),
                E("wall_stairs", 5, -19, 1, 2, rot: 2),
                E("tower_arrow", -9, -20, 1, 3, wallUp: true),
                E("tower_arrow", 8, -20, 1, 3, wallUp: true),
                E("tower_arrow", -9, 19, 1, 2, wallUp: true),
                E("tower_arrow", 8, 19, 1, 2, wallUp: true),
                E("barricade_spike", -4, -18, 1, 2),
                E("barricade_spike", 3, -18, 1, 2),
                E("deco_well", 4, -5, 1, 1),
                E("deco_tree", -5, -5, 1, 1),
                E("deco_tree", -5, 4, 1, 1),
                E("deco_tree", 4, 4, 1, 1),

                // Tier 2 Outer Ward ([-37..36])
                E("house_res", -28, 10, 2, 2),
                E("house_res", -28, 15, 2, 2),
                E("house_res", -28, 4, 2, 2),
                E("stable_ranch", 24, -10, 2, 2),
                E("workshop_bowyer", -28, -10, 2, 2),
                E("barracks_camp", 24, 10, 2, 3),
                E("tower_ballista_wall", -14, -20, 2, 3, wallUp: true),
                E("tower_ballista_wall", 13, -20, 2, 3, wallUp: true),
                E("tower_catapult", -13, 19, 2, 3, wallUp: true),
                E("tower_catapult", 12, 19, 2, 3, wallUp: true),

                // Tier 3 Outer Wall & Bastion Ring
                E("tavern_inn", 8, -30, 3, 3),
                E("house_res", 24, -22, 3, 3),
                E("workshop_quarry", -28, -22, 3, 3),
                E("wall_stairs", -15, -39, 3, 3, rot: 2),
                E("wall_stairs", 14, -39, 3, 3, rot: 2),
                E("tower_arrow", -12, -40, 3, 3, wallUp: true),
                E("tower_arrow", 11, -40, 3, 3, wallUp: true),
                E("tower_catapult", -20, -40, 3, 3, wallUp: true),
                E("tower_catapult", 19, -40, 3, 3, wallUp: true),
            }
        };

        /// <summary>
        /// Template 2: 粮仓农镇 (Granary — high food, population & loyalty with farms, windmills, granaries & gardens).
        /// </summary>
        private static CityTemplateDef BuildGranaryTemplate() => new()
        {
            id = IdGranary,
            name = "粮仓农镇",
            description = "农耕民生蓝图：多农田、磨坊、粮仓与民居群落，产粮与人口增长迅猛、民心高稳。",
            isBuiltIn = true,
            recommendedTier = 1,
            policy = AutoBuildPolicy.Civic,
            entries = new List<CityTemplateEntry>
            {
                // Tier 1 Inner Citadel
                E("house_res", -10, -10, 1, 2),
                E("house_res", -15, -10, 1, 2),
                E("house_res", -10, -15, 1, 2),
                E("house_res", 6, -10, 1, 2),
                E("house_res", 11, -10, 1, 2),
                E("house_res", 6, -15, 1, 2),
                E("farm_field", -14, 7, 1, 3),
                E("farm_field", 6, 7, 1, 3),
                E("mill_wind", -15, -4, 1, 2),
                E("mill_wind", 11, -4, 1, 2),
                E("granary_barn", -10, 2, 1, 2),
                E("granary_barn", 11, 2, 1, 2),
                E("market_stall", -5, -15, 1, 2),
                E("barracks_camp", -6, 12, 1, 2),
                E("wall_stairs", -6, -19, 1, 2, rot: 2),
                E("wall_stairs", 5, -19, 1, 2, rot: 2),
                E("tower_arrow", -9, -20, 1, 2, wallUp: true),
                E("tower_arrow", 8, -20, 1, 2, wallUp: true),
                E("deco_well", 4, -5, 1, 1),
                E("deco_tree", -5, -5, 1, 1),
                E("deco_tree", 4, 4, 1, 1),
                E("deco_tree", 14, -12, 1, 1),

                // Tier 2 Outer Ward
                E("house_res", -30, 16, 2, 2),
                E("house_res", -24, 16, 2, 2),
                E("house_res", 24, -22, 2, 2),
                E("farm_field", -30, -12, 2, 3),
                E("farm_field", 24, -12, 2, 3),
                E("farm_field", -30, 8, 2, 3),
                E("mill_wind", 24, 10, 2, 2),
                E("granary_barn", 24, 16, 2, 3),
                E("barracks_camp", -28, -22, 2, 2),

                // Tier 3 Outer Ring
                E("tavern_inn", 8, -30, 3, 3),
                E("farm_field", 24, -30, 3, 3),
                E("house_res", -30, -30, 3, 3),
                E("wall_stairs", -15, -39, 3, 3, rot: 2),
                E("wall_stairs", 14, -39, 3, 3, rot: 2),
                E("tower_arrow", -12, -40, 3, 3, wallUp: true),
                E("tower_arrow", 11, -40, 3, 3, wallUp: true),
            }
        };

        /// <summary>
        /// Template 3: 商贸工都 (Commerce — rich workshops, markets, bowyer/quarry/stable for high production & specialty goods).
        /// </summary>
        private static CityTemplateDef BuildCommerceTemplate() => new()
        {
            id = IdCommerce,
            name = "商贸工都",
            description = "工坊商贸蓝图：集市、铁匠铺、木工坊、弓坊、矿坊与马场齐备，生产力与特产直冲高品质货架。",
            isBuiltIn = true,
            recommendedTier = 2,
            policy = AutoBuildPolicy.CommerceSpecialty,
            entries = new List<CityTemplateEntry>
            {
                // Tier 1 Inner Citadel
                E("house_res", -10, -10, 1, 2),
                E("house_res", -15, -10, 1, 2),
                E("house_res", 6, -10, 1, 2),
                E("house_res", -10, -15, 1, 2),
                E("farm_field", -14, 12, 1, 2),
                E("granary_barn", 12, 12, 1, 2),
                E("market_stall", 6, -15, 1, 3),
                E("market_stall", -12, 7, 1, 3),
                E("workshop_smith", 6, 7, 1, 3),
                E("workshop_smith", -15, -4, 1, 3),
                E("workshop_carpenter", 12, -4, 1, 2),
                E("barracks_camp", 12, -10, 1, 2),
                E("wall_stairs", -6, -19, 1, 2, rot: 2),
                E("wall_stairs", 5, -19, 1, 2, rot: 2),
                E("tower_arrow", -9, -20, 1, 2, wallUp: true),
                E("tower_arrow", 8, -20, 1, 2, wallUp: true),
                E("deco_well", 4, -5, 1, 1),
                E("deco_tree", -5, -5, 1, 1),
                E("deco_tree", 4, 4, 1, 1),

                // Tier 2 Outer Ward
                E("house_res", -28, 16, 2, 2),
                E("house_res", 24, 16, 2, 2),
                E("house_res", -28, -18, 2, 2),
                E("farm_field", 24, -18, 2, 2),
                E("market_stall", -28, -10, 2, 3),
                E("stable_ranch", 24, -10, 2, 3),
                E("workshop_bowyer", 24, 8, 2, 3),
                E("workshop_quarry", -28, 8, 2, 3),
                E("tower_ballista_wall", -14, -20, 2, 2, wallUp: true),
                E("tower_ballista_wall", 13, -20, 2, 2, wallUp: true),

                // Tier 3 Outer Ring
                E("tavern_inn", -12, -30, 3, 3),
                E("market_stall", 24, -28, 3, 3),
                E("workshop_smith", -28, -28, 3, 3),
                E("house_res", 16, 24, 3, 3),
                E("wall_stairs", -15, -39, 3, 3, rot: 2),
                E("wall_stairs", 14, -39, 3, 3, rot: 2),
                E("tower_arrow", -12, -40, 3, 3, wallUp: true),
                E("tower_arrow", 11, -40, 3, 3, wallUp: true),
            }
        };
    }
}
