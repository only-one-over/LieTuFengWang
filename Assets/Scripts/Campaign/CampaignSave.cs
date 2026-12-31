using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using MemoryPack;
using UnityEngine;

namespace RiverMarch.Campaign
{
    /// <summary>
    /// Crash-safe, versioned save system using MemoryPack binary fast-path (RMMP envelope + checksum + .bak rotation)
    /// with transparent legacy JSON read/migration fallback.
    /// Stores plain data only — zero UnityEngine.Object references or scene paths.
    /// </summary>
    public static class CampaignSave
    {
        public const int CurrentVersion = 3;
        public const string DefaultFileName = "rivermarch_campaign.json";
        private const int BinaryHeaderSize = 16;
        private const byte Magic0 = (byte)'R';
        private const byte Magic1 = (byte)'M';
        private const byte Magic2 = (byte)'M';
        private const byte Magic3 = (byte)'P';
        private static readonly UTF8Encoding Utf8NoBom = new(false);
        private static readonly object IoLock = new();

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

        public static bool IsBinarySave(string path = null)
        {
            string target = string.IsNullOrEmpty(path) ? DefaultPath : path;
            lock (IoLock)
            {
                if (!File.Exists(target)) return false;
                using var fs = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (fs.Length < BinaryHeaderSize) return false;
                Span<byte> magic = stackalloc byte[4];
                return fs.Read(magic) == 4 && HasBinaryMagic(magic);
            }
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
            try
            {
                byte[] envelope = SerializeBinarySnapshot(state);
                WriteAtomicBytes(target, envelope);
                return true;
            }
            catch (Exception ex)
            {
                error = "保存失败：" + ex.Message;
                return false;
            }
        }

        /// <summary>
        /// Explicit legacy JSON save helper for diagnostics/export or backward-compatibility tests.
        /// </summary>
        public static bool SaveJson(CampaignState state, out string error, string path = null)
        {
            error = "";
            if (state == null)
            {
                error = "存档数据为空。";
                return false;
            }

            string target = string.IsNullOrEmpty(path) ? DefaultPath : path;
            try
            {
                string json = SerializeJsonSnapshot(state);
                WriteAtomicBytes(target, Utf8NoBom.GetBytes(json));
                return true;
            }
            catch (Exception ex)
            {
                error = "保存失败：" + ex.Message;
                return false;
            }
        }

        /// <summary>
        /// Captures a MemoryPack binary snapshot synchronously on the calling thread, then performs atomic
        /// .tmp/.bak disk I/O on a background thread via UniTask to avoid mobile main-thread hitches.
        /// </summary>
        public static async UniTask<bool> SaveAsync(CampaignState state, string path = null, CancellationToken cancellationToken = default)
        {
            if (state == null) return false;
            string target = string.IsNullOrEmpty(path) ? DefaultPath : path;
            byte[] envelope;
            try
            {
                envelope = SerializeBinarySnapshot(state);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[CampaignSave] Serialize snapshot failed: {ex.Message}");
                return false;
            }

            try
            {
                await UniTask.RunOnThreadPool(() => WriteAtomicBytes(target, envelope), cancellationToken: cancellationToken);
                return true;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[CampaignSave] Async save failed: {ex.Message}");
                return false;
            }
        }

        public static byte[] SerializeBinarySnapshot(CampaignState state)
        {
            state.version = CurrentVersion;
            bool prevPaused = state.paused;
            state.paused = false;
            byte[] payload;
            try
            {
                payload = MemoryPackSerializer.Serialize(state);
            }
            finally
            {
                state.paused = prevPaused;
            }

            var envelope = new byte[BinaryHeaderSize + payload.Length];
            envelope[0] = Magic0;
            envelope[1] = Magic1;
            envelope[2] = Magic2;
            envelope[3] = Magic3;
            BinaryPrimitives.WriteInt32LittleEndian(envelope.AsSpan(4, 4), CurrentVersion);
            BinaryPrimitives.WriteInt32LittleEndian(envelope.AsSpan(8, 4), payload.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(envelope.AsSpan(12, 4), ComputeFnv1a32(payload));
            Buffer.BlockCopy(payload, 0, envelope, BinaryHeaderSize, payload.Length);
            return envelope;
        }

        private static string SerializeJsonSnapshot(CampaignState state)
        {
            state.version = CurrentVersion;
            bool prevPaused = state.paused;
            state.paused = false;
            try
            {
                return JsonUtility.ToJson(state, false);
            }
            finally
            {
                state.paused = prevPaused;
            }
        }

        private static bool HasBinaryMagic(ReadOnlySpan<byte> data) =>
            data.Length >= 4 && data[0] == Magic0 && data[1] == Magic1 && data[2] == Magic2 && data[3] == Magic3;

        private static uint ComputeFnv1a32(ReadOnlySpan<byte> data)
        {
            uint hash = 2166136261u;
            for (int i = 0; i < data.Length; i++)
            {
                hash ^= data[i];
                hash *= 16777619u;
            }
            return hash;
        }

        private static void WriteAtomicBytes(string target, byte[] bytes)
        {
            string tmp = target + ".tmp";
            string bak = target + ".bak";
            lock (IoLock)
            {
                try
                {
                    string dir = Path.GetDirectoryName(target);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

                    using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        fs.Write(bytes, 0, bytes.Length);
                        fs.Flush();
                    }

                    if (File.Exists(target))
                    {
                        File.Copy(target, bak, overwrite: true);
                        File.Delete(target);
                    }
                    File.Move(tmp, target);
                }
                catch
                {
                    try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* ignore cleanup error */ }
                    throw;
                }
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
                byte[] bytes;
                lock (IoLock)
                {
                    bytes = File.ReadAllBytes(filePath);
                }
                if (bytes == null || bytes.Length == 0)
                {
                    error = "存档格式损坏。";
                    return null;
                }

                CampaignState state;
                if (HasBinaryMagic(bytes))
                {
                    if (bytes.Length < BinaryHeaderSize)
                    {
                        error = "二进制存档头损坏。";
                        return null;
                    }
                    int binVersion = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(4, 4));
                    if (binVersion <= 0)
                    {
                        error = "存档缺少有效版本号。";
                        return null;
                    }
                    if (binVersion > CurrentVersion)
                    {
                        refusedNewer = true;
                        error = $"存档版本过新（v{binVersion} > v{CurrentVersion}），请更新游戏后再读取。";
                        return null;
                    }
                    int payloadLen = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(8, 4));
                    uint expectedHash = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(12, 4));
                    if (payloadLen <= 0 || BinaryHeaderSize + payloadLen != bytes.Length)
                    {
                        error = "二进制存档长度不匹配。";
                        return null;
                    }
                    ReadOnlySpan<byte> payload = bytes.AsSpan(BinaryHeaderSize, payloadLen);
                    if (ComputeFnv1a32(payload) != expectedHash)
                    {
                        error = "二进制存档校验和异常。";
                        return null;
                    }
                    state = MemoryPackSerializer.Deserialize<CampaignState>(payload);
                    if (state == null)
                    {
                        error = "二进制存档解析失败。";
                        return null;
                    }
                }
                else
                {
                    string raw = Encoding.UTF8.GetString(bytes);
                    if (raw.Length > 0 && raw[0] == '\uFEFF') raw = raw.Substring(1);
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

                    state = JsonUtility.FromJson<CampaignState>(raw);
                    if (state == null)
                    {
                        error = "存档解析失败。";
                        return null;
                    }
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
            c.player.packHorses = Mathf.Clamp(c.player.packHorses, 0, 24);
            c.player.provisions ??= new FoodInventory();
            c.player.provisions.Ensure();
            ProvisionSystem.EnsurePlayerProvisions(c);
            c.player.troops ??= Roster.Create(5, 8, 3);
            c.player.troops.Ensure();
            SanitizeRoster(c.player.troops);

            c.renown = Math.Max(0, c.renown);
            c.training = Math.Max(0, c.training);
            c.victories = Math.Max(0, c.victories);
            c.clearedLairs = Math.Max(0, c.clearedLairs);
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
            c.EnsureCargoOrigins();
            for (int i = 0; i < CampaignConstants.GoodCount; i++)
            {
                c.cargo.counts[i] = Math.Max(0, c.cargo.counts[i]);
                c.basis.counts[i] = Math.Max(0, c.basis.counts[i]);
                if (!IsFinite(c.cargoOriginX[i])) c.cargoOriginX[i] = 0f;
                if (!IsFinite(c.cargoOriginY[i])) c.cargoOriginY[i] = 0f;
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
                    baseCity.playerOwned = old.playerOwned;
                    baseCity.governorCompanionId = old.governorCompanionId ?? "";
                    RestoreTown(baseCity, old);
                    // Preserve migrated or existing v3 modular chunk layout
                    if (old.cityLayoutMigrated && old.citySummary != null && old.cityChunks != null && old.cityChunks.Count > 0)
                    {
                        baseCity.cityLayoutMigrated = true;
                        baseCity.citySummary = old.citySummary;
                        baseCity.cityChunks = old.cityChunks;
                        baseCity.citySummary.cityId = baseCity.id;
                        baseCity.citySummary.Ensure();
                    }
                    else
                    {
                        baseCity.cityLayoutMigrated = false;
                        baseCity.MigrateLegacyCityLayout();
                    }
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
                e.Ensure();
                SanitizeRoster(e.troops);
            }

            if (c.officers == null || c.officers.Count == 0)
            {
                c.officers = template.officers;
            }
            else
            {
                for (int i = c.officers.Count - 1; i >= 0; i--)
                {
                    LordData l = c.officers[i];
                    if (l == null || !IsFinite(l.x) || !IsFinite(l.y))
                    {
                        c.officers.RemoveAt(i);
                        continue;
                    }
                    l.recovery = l.capturedByPlayer ? 999 : Mathf.Clamp(l.recovery, 0, 10);
                    l.troops ??= new Roster();
                    SanitizeRoster(l.troops);
                    l.destination ??= "";
                }
            }
            NobleSystem.EnsureState(c);
            HeroProgressionSystem.Ensure(c);
            ClanSystem.Ensure(c);
            EconomySystem.Sanitize(c);
            BanditEcologySystem.Sanitize(c);
            ArmorySystem.Sanitize(c);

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
            city.prosperity = old.prosperity > 0.1f ? Mathf.Clamp(old.prosperity, 15f, 95f) : city.prosperity;
            city.ledgerPaidDay = old.ledgerPaidDay;
            city.raidedDay = old.raidedDay;
            city.armoryStockDay = old.armoryStockDay;
            city.armoryStock = old.armoryStock != null ? new List<string>(old.armoryStock) : new List<string>();
            city.foodStoresInitialized = old.foodStoresInitialized;
            if (old.foodStores != null)
            {
                old.foodStores.Ensure();
                city.foodStores = new FoodInventory();
                Array.Copy(old.foodStores.counts, city.foodStores.counts, CampaignConstants.FoodKindCount);
            }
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
