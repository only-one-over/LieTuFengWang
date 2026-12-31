using System;

namespace RiverMarch.Campaign
{
    // Adapted from CtxPilot shared/hospital.ts and server/src/engine/hospital.ts (MIT).
    public static class FieldHospital
    {
        public const int Funding = 100;
        public const int Duration = 3;

        public static void Admit(CampaignState state, Roster survivors, System.Collections.Generic.List<string> report)
        {
            var before = state.player.troops;
            int lost = Math.Max(0, before.Total - survivors.Total);
            if (lost == 0) return;
            bool hasSurgeon = NobleSystem.HasCompanionSkill(state, CompanionSkill.Surgery);
            int medRed = HeroProgressionSystem.ComputeBonuses(state).DeathRateReductionPct;
            int basePct = hasSurgeon ? 25 : 40;
            int finalPct = Math.Max(10, basePct - medRed);
            int dead = (lost * finalPct + 50) / 100;
            var city = CampaignRules.FindRetreatCity(state);
            if (city == null || !CampaignRules.IsCityAvailable(state, city)) return;
            // Round cumulative shares so a mixed force receives exactly the reported survivor count.
            int seen = 0, placed = 0;
            for (int i = 0; i < CampaignConstants.TroopKindCount; i++)
            {
                var kind = (TroopKind)i;
                seen += Math.Max(0, before[kind] - survivors[kind]);
                int target = (Math.Min(seen, lost) * (lost - dead) + lost / 2) / lost;
                city.wounded[kind] += target - placed;
                placed = target;
            }
            string medTag = hasSurgeon
                ? $"（军医救治生效·阵亡率{finalPct}%）"
                : (medRed > 0 ? $"（医术救治·阵亡率{finalPct}%）" : "");
            report.Add($"阵亡 {dead} 人，负伤 {placed} 人送至{city.name}。康复后可在该城军营归队。{medTag}");
            HeroProgressionSystem.GainSkillXp(state, HeroSkillKind.Medicine, Math.Min(40, lost * 4), report);
        }

        public static void Advance(CampaignState state)
        {
            foreach (var city in state.cities)
            {
                int total = city.wounded.Total;
                bool funded = city.medicalDays > 0;
                if (funded) city.medicalDays--;
                if (total == 0) continue;
                int slots = Math.Max(funded ? 2 : 1, total / (funded ? 5 : 10));
                for (int i = 0; i < CampaignConstants.TroopKindCount && slots > 0; i++)
                {
                    var kind = (TroopKind)i;
                    int n = Math.Min(city.wounded[kind], slots);
                    city.wounded[kind] -= n;
                    city.recovered[kind] += n;
                    slots -= n;
                }
                if (city.wounded.Total == 0)
                    CampaignRules.AddNews(state, $"{city.name}伤兵已全部康复，军营有 {city.recovered.Total} 人待归队。");
            }
        }

        public static string Fund(CampaignState state, CityData city)
        {
            if (!CampaignRules.IsCityAvailable(state, city)) return "无法在敌城拨款。";
            if (city.medicalDays > 0 || city.wounded.Total == 0) return "当前无需拨款。";
            if (state.player.gold < Funding) return "军资不足。";
            state.player.gold -= Funding;
            city.medicalDays = Duration;
            return $"已拨款，未来 {Duration} 日加速疗伤。";
        }

        public static string Recall(CampaignState state, CityData city)
        {
            if (!CampaignRules.IsCityAvailable(state, city)) return "无法在敌城接回伤兵。";
            var troops = state.player.troops;
            int slots = CampaignRules.TroopCapacity(state) - troops.Total;
            int moved = 0;
            for (int i = 0; i < CampaignConstants.TroopKindCount && slots > 0; i++)
            {
                var kind = (TroopKind)i;
                int n = Math.Min(city.recovered[kind], slots);
                city.recovered[kind] -= n;
                troops[kind] += n;
                moved += n;
                slots -= n;
            }
            return moved > 0 ? $"{moved} 人按原兵种归队。" : "暂无康复士兵或编制已满。";
        }
    }
}
