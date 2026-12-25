using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace RiverMarch.Campaign
{
    /// <summary>
    /// Crash-safe, versioned JSON save system (temp write + .bak rotation + defensive validation).
    /// Stores plain data only — zero UnityEngine.Object references or scene paths.
    /// </summary>
    public static class CampaignSave
    {
        public const int CurrentVersion = 2;
        public const string DefaultFileName = "rivermarch_campaign.json";
        private static readonly UTF8Encoding Utf8NoBom = new(false);

        public static string DefaultPath => Path.Combine(Application.persistentDataPath, DefaultFileName);

        [Serializable]
        private sealed class VersionProbe
        {
            public int version = -1;
        }

        public static bool Exists(string path = null)
        {
            string p = string.IsNullOrEmpty(path) ? DefaultPath : path;
            return File.Exists(p) || File.Exists(p + ".bak");
        }

        public static bool Save(CampaignState state, out string error, string path = null)
        {
            error = "";
            if (state == null)
            {
                error = "存档数据为空。";
                return false;
            }

            string target = string.IsNullOrEmpty(path) ? DefaultPath : path;
            string tmp = target + ".tmp";
            string bak = target + ".bak";

            try
            {
                string dir = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

                state.version = CurrentVersion;
                bool prevPaused = state.paused;
                state.paused = false;
                string json = JsonUtility.ToJson(state, false);
                state.paused = prevPaused;

                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var sw = new StreamWriter(fs, Utf8NoBom))
                {
                    sw.Write(json);
                    sw.Flush();
                }

                if (File.Exists(target))
                {
                    File.Copy(target, bak, overwrite: true);
                    File.Delete(target);
                }
                File.Move(tmp, target);
                return true;
            }
            catch (Exception ex)
            {
                error = "保存失败：" + ex.Message;
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* ignore cleanup error */ }
                return false;
            }
        }

        public static CampaignState Load(out string error, out bool usedBackup, string path = null)
        {
            error = "";
            usedBackup = false;
            string target = string.IsNullOrEmpty(path) ? DefaultPath : path;
            string[] candidates = { target, target + ".bak" };

            for (int i = 0; i < candidates.Length; i++)
            {
                string candidate = candidates[i];
                if (!File.Exists(candidate)) continue;
                CampaignState parsed = TryParseAndValidate(candidate, out string localErr, out bool refusedNewer);
                if (parsed != null)
                {
                    usedBackup = i == 1;
                    error = usedBackup ? "主存档已损坏，已自动从备份恢复。" : "";
                    return parsed;
                }
                error = localErr;
                if (refusedNewer && i == 0) return null;
            }

            if (string.IsNullOrEmpty(error)) error = "未找到可用存档。";
            return null;
        }

        public static void Delete(string path = null)
        {
            string target = string.IsNullOrEmpty(path) ? DefaultPath : path;
            foreach (string p in new[] { target, target + ".bak", target + ".tmp" })
            {
                try { if (File.Exists(p)) File.Delete(p); } catch { /* ignore */ }
            }
        }

        private static CampaignState TryParseAndValidate(string filePath, out string error, out bool refusedNewer)
        {
            error = "";
            refusedNewer = false;
            try
            {
                string raw = File.ReadAllText(filePath, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(raw) || raw[0] != '{')
                {
                    error = "存档格式损坏。";
                    return null;
                }

                var probe = JsonUtility.FromJson<VersionProbe>(raw);
                if (probe == null || probe.version <= 0)
                {
                    error = "存档缺少有效版本号。";
                    return null;
                }
                if (probe.version > CurrentVersion)
                {
                    refusedNewer = true;
                    error = $"存档版本过新（v{probe.version} > v{CurrentVersion}），请更新游戏后再读取。";
                    return null;
                }

                var state = JsonUtility.FromJson<CampaignState>(raw);
                if (state == null)
                {
                    error = "存档解析失败。";
                    return null;
                }

                // Future schema migrations hook cleanly here in ascending order:
                // while (state.version < CurrentVersion) { ... state.version++; }
                state.version = CurrentVersion;

                if (!Sanitize(state))
                {
                    error = "存档核心数据校验未通过。";
                    return null;
                }
                return state;
            }
            catch (Exception ex)
            {
                error = "读取存档失败：" + ex.Message;
                return null;
            }
        }

        private static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        private static bool Sanitize(CampaignState c)
        {
            if (c.player == null || c.cities == null || c.cities.Count == 0 || c.day < 1) return false;
            if (!IsFinite(c.player.x) || !IsFinite(c.player.y)) return false;

            c.player.x = Mathf.Clamp(c.player.x, 10f, CampaignConstants.MapWidth - 10f);
            c.player.y = Mathf.Clamp(c.player.y, 10f, CampaignConstants.MapHeight - 10f);
            c.player.gold = Math.Max(0, c.player.gold);
            Stable.Restore(c.player);
            c.player.food = Math.Max(0, c.player.food);
            c.player.morale = Mathf.Clamp(c.player.morale, 0, 100);
            c.player.troops ??= Roster.Create(5, 8, 3);
            c.player.troops.Ensure();
            SanitizeRoster(c.player.troops);

            c.renown = Math.Max(0, c.renown);
            c.training = Math.Max(0, c.training);
            c.victories = Mathf.Clamp(c.victories, 0, 3);
            c.deliveries = Math.Max(0, c.deliveries);
            c.invitations = Mathf.Clamp(c.invitations, 0, c.deliveries);
            c.elapsed = IsFinite(c.elapsed) ? Mathf.Max(0f, c.elapsed) : 0f;
            c.paused = false;
            c.report ??= "";
            c.contractEnemyId ??= "";

            c.cargo ??= new CargoInventory();
            c.basis ??= new CargoInventory();
            c.cargo.Ensure();
            c.basis.Ensure();
            for (int i = 0; i < CampaignConstants.GoodCount; i++)
            {
                c.cargo.counts[i] = Math.Max(0, c.cargo.counts[i]);
                c.basis.counts[i] = Math.Max(0, c.basis.counts[i]);
            }

            c.bag ??= ItemBag.CreateDefault();
            c.bag.Ensure();
            for (int i = 0; i < CampaignConstants.GearCount; i++)
            {
                if (CampaignCatalog.Gear[i].Price == 0 && c.bag.gear[i] < 1) c.bag.gear[i] = 1;
                if (c.bag.gear[i] < 0) c.bag.gear[i] = 0;
            }
            for (int i = 0; i < CampaignConstants.SpoilCount; i++)
            {
                c.bag.spoils[i] = Math.Max(0, c.bag.spoils[i]);
            }

            c.worn ??= new Outfit();
            ValidateSlot(c, EquipSlot.Armor, GearId.Tunic);
            ValidateSlot(c, EquipSlot.Boots, GearId.Shoes);
            ValidateSlot(c, EquipSlot.Saddle, GearId.Plain);
            ValidateSlot(c, EquipSlot.Token, GearId.Knot);

            CampaignState template = CampaignRules.CreateInitialCampaign(0);
            var rebuiltCities = new List<CityData>(template.cities.Count);
            for (int i = 0; i < template.cities.Count; i++)
            {
                CityData baseCity = template.cities[i];
                CityData old = c.cities.Find(t => t != null && t.id == baseCity.id);
                if (old != null)
                {
                    old.Ensure();
                    baseCity.garrison = Mathf.Clamp(old.garrison, 1, 250);
                    if (Enum.IsDefined(typeof(FactionId), old.faction)) baseCity.faction = old.faction;
                    RestoreTown(baseCity, old);
                    int cap = CampaignRules.WarehouseCapacity(baseCity);
                    if (old.storesInitialized)
                    {
                        baseCity.storesInitialized = true;
                        for (int g = 0; g < CampaignConstants.GoodCount; g++)
                        {
                            baseCity.stores.counts[g] = Mathf.Clamp(old.stores.counts[g], 0, cap);
                        }
                    }
                    else
                    {
                        CampaignRules.EnsureStores(baseCity);
                    }
                }
                else
                {
                    CampaignRules.EnsureStores(baseCity);
                }
                rebuiltCities.Add(baseCity);
            }
            c.cities = rebuiltCities;

            c.enemies ??= new List<EnemyParty>();
            for (int i = c.enemies.Count - 1; i >= 0; i--)
            {
                EnemyParty e = c.enemies[i];
                if (e == null || string.IsNullOrEmpty(e.id) || !IsFinite(e.x) || !IsFinite(e.y))
                {
                    c.enemies.RemoveAt(i);
                    continue;
                }
                e.troops ??= Roster.Create(6, 0, 2);
                SanitizeRoster(e.troops);
                if (e.id == "river") { e.x = 773f; e.y = 431f; }
            }

            if (c.enemies.Count + c.victories != 3) return false;

            if (c.officers == null || c.officers.Count != template.officers.Count)
            {
                c.officers = template.officers;
            }
            else
            {
                for (int i = 0; i < c.officers.Count; i++)
                {
                    LordData l = c.officers[i];
                    if (l == null || !IsFinite(l.x) || !IsFinite(l.y))
                    {
                        c.officers[i] = template.officers[i];
                        continue;
                    }
                    l.recovery = Mathf.Clamp(l.recovery, 0, 10);
                    l.troops ??= new Roster();
                    SanitizeRoster(l.troops);
                    l.destination ??= "";
                }
            }

            if (string.IsNullOrEmpty(c.contractEnemyId) || c.enemies.Find(e => e.id == c.contractEnemyId) == null)
            {
                c.contractEnemyId = "";
            }

            c.shipment ??= new ShipmentContract();
            if (c.shipment.active)
            {
                CityData from = c.cities.Find(t => t.id == c.shipment.source);
                CityData dest = c.cities.Find(t => t.id == c.shipment.dest);
                if (from == null || dest == null || from == dest
                    || CampaignRules.Specialty(from) != c.shipment.good
                    || c.shipment.count < 1 || c.shipment.count > 7
                    || c.shipment.wood < 1 || c.shipment.wood > 6
                    || c.shipment.payment < 1 || c.shipment.payment > 2000
                    || c.shipment.due < 1)
                {
                    c.shipment = new ShipmentContract();
                }
            }

            c.news ??= new List<string>();
            if (c.news.Count > 8) c.news.RemoveRange(8, c.news.Count - 8);
            return true;
        }

        private static void SanitizeRoster(Roster r)
        {
            r.Ensure();
            for (int i = 0; i < r.counts.Length; i++)
            {
                r.counts[i] = Mathf.Clamp(r.counts[i], 0, 1000);
            }
        }

        private static void ValidateSlot(CampaignState c, EquipSlot slot, GearId fallback)
        {
            GearId g = c.worn.Get(slot);
            int idx = (int)g;
            if (idx < 0 || idx >= CampaignConstants.GearCount
                || CampaignCatalog.Gear[idx].Slot != slot
                || c.bag.GetGear(g) <= 0)
            {
                c.worn.Set(slot, fallback);
            }
        }

        private static void RestoreTown(CityData city, CityData old)
        {
            city.wounded = old.wounded ?? new Roster();
            city.recovered = old.recovered ?? new Roster();
            SanitizeRoster(city.wounded);
            SanitizeRoster(city.recovered);
            city.medicalDays = Mathf.Clamp(old.medicalDays, 0, FieldHospital.Duration);
            city.Ensure();
            for (int i = 0; i < CampaignConstants.BuildingCount; i++)
            {
                city.buildingLevels[i] = Mathf.Clamp(old.buildingLevels[i], 0, 3);
            }
            if (old.project != null && old.project.active)
            {
                int k = (int)old.project.kind;
                if (k >= 0 && k < CampaignConstants.BuildingCount
                    && city.buildingLevels[k] < 3
                    && old.project.days > 0
                    && old.project.remaining > 0
                    && old.project.remaining <= old.project.days)
                {
                    city.project = new BuildProject
                    {
                        active = true,
                        kind = old.project.kind,
                        days = old.project.days,
                        remaining = old.project.remaining
                    };
                }
            }
            for (int i = 0; i < CampaignConstants.BuildingCount; i++)
            {
                bool needsPlot = city.buildingLevels[i] > 0 || (city.project.active && (int)city.project.kind == i);
                if (!needsPlot) { city.buildingPlots[i] = -1; continue; }
                int p = old.buildingPlots[i];
                if (p >= 0 && p < CampaignConstants.PlotCount && CampaignRules.IsPlotEmpty(city, p))
                {
                    city.buildingPlots[i] = p;
                }
                else
                {
                    city.buildingPlots[i] = FindFirstEmptyPlot(city);
                }
            }
            for (int i = 0; i < CampaignConstants.PlotCount; i++)
            {
                int lk = old.localBlocks[i];
                if (lk >= (int)LocalKind.Home && lk <= (int)LocalKind.Stall && CampaignRules.IsPlotEmpty(city, i))
                {
                    city.localBlocks[i] = lk;
                }
            }
            city.festival = Mathf.Clamp(old.festival, 0, 3);
            city.nextOrder = Math.Max(0, old.nextOrder);
            city.families = Mathf.Clamp(old.families, 0, CampaignRules.GetNeighborhood(city).Beds);
            city.harvest = Mathf.Clamp(old.harvest, 0, CampaignRules.GranaryCapacity(city));
            city.revenue = Mathf.Clamp(old.revenue, 0, 300);
        }

        private static int FindFirstEmptyPlot(CityData city)
        {
            for (int i = 0; i < CampaignConstants.PlotCount; i++)
            {
                if (CampaignRules.IsPlotEmpty(city, i)) return i;
            }
            return -1;
        }
    }
}
