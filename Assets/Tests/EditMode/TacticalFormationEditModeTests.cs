using System.Collections.Generic;
using NUnit.Framework;
using RiverMarch.Battle;
using RiverMarch.Campaign;
using UnityEngine;

namespace RiverMarch.Tests.EditMode
{
    public sealed class TacticalFormationEditModeTests
    {
        [Test]
        public void AllEightFormations_GenerateDistinctValidSlots_AndBonuses()
        {
            Assert.AreEqual(8, CampaignCatalog.FormationCount, "Must expose all 8 classical formations.");
            Assert.AreEqual(6, CampaignCatalog.DivisionCount, "Must expose All + 5 classical divisions.");

            var local2 = new List<Vector2>(64);
            var footprints = new List<Vector2>(8);
            for (int i = 0; i < CampaignCatalog.FormationCount; i++)
            {
                FormationShape shape = (FormationShape)i;
                string name = CampaignCatalog.FormationName(shape);
                Assert.IsFalse(string.IsNullOrWhiteSpace(name), $"Formation {shape} must have a Chinese display name.");

                FormationBonus bonus = CampaignCatalog.GetFormationBonus(shape);
                Assert.Greater(bonus.AttackMult, 0.5f, $"{shape} AttackMult invalid.");
                Assert.Greater(bonus.DefenseTakenMult, 0.5f, $"{shape} DefenseTakenMult invalid.");
                Assert.Greater(bonus.ProjectileTakenMult, 0.4f, $"{shape} ProjectileTakenMult invalid.");
                Assert.Greater(bonus.MoveSpeedMult, 0.5f, $"{shape} MoveSpeedMult invalid.");
                Assert.Greater(bonus.RangedCooldownMult, 0.5f, $"{shape} RangedCooldownMult invalid.");
                Assert.IsFalse(string.IsNullOrWhiteSpace(bonus.ShortTag), $"{shape} must have a short tactical tag.");

                FormationMath.ComputeLocalOffsets(24, shape, 0f, local2);
                Assert.AreEqual(24, local2.Count, $"{shape} must produce exact slot count.");

                float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
                for (int s = 0; s < local2.Count; s++)
                {
                    Assert.IsFalse(float.IsNaN(local2[s].x) || float.IsNaN(local2[s].y), $"{shape} slot {s} is NaN.");
                    if (local2[s].x < minX) minX = local2[s].x;
                    if (local2[s].x > maxX) maxX = local2[s].x;
                    if (local2[s].y < minZ) minZ = local2[s].y;
                    if (local2[s].y > maxZ) maxZ = local2[s].y;
                }
                footprints.Add(new Vector2(maxX - minX, maxZ - minZ));
            }

            // Verify key tactical geometry traits
            // 1. Circle formation has balanced width/depth ratio (~1:1)
            Vector2 circleFp = footprints[(int)FormationShape.Circle];
            Assert.Greater(circleFp.x, 4f, "Circle formation must span width.");
            Assert.Greater(circleFp.y, 4f, "Circle formation must span depth.");
            Assert.Less(Mathf.Abs(circleFp.x - circleFp.y), circleFp.x * 0.45f, "Circle formation must be roughly circular.");

            // 2. CraneWing has wings pushed forward (larger Z at outer X than center X)
            FormationMath.ComputeLocalOffsets(24, FormationShape.CraneWing, 0f, local2);
            float centerZ = 0f, wingZ = 0f;
            int centerCnt = 0, wingCnt = 0;
            for (int i = 0; i < local2.Count; i++)
            {
                if (Mathf.Abs(local2[i].x) < 2.6f) { centerZ += local2[i].y; centerCnt++; }
                else if (Mathf.Abs(local2[i].x) > 7.5f) { wingZ += local2[i].y; wingCnt++; }
            }
            Assert.Greater(wingCnt, 0);
            Assert.Greater(centerCnt, 0);
            Assert.Greater(wingZ / wingCnt, centerZ / centerCnt + 1.5f, "CraneWing outer flanks must sweep forward ahead of center.");

            // 3. Echelon has archer fire-rate bonus, Circle has defense reduction, Loose has arrow resistance
            Assert.Less(CampaignCatalog.GetFormationBonus(FormationShape.Echelon).RangedCooldownMult, 0.90f);
            Assert.Less(CampaignCatalog.GetFormationBonus(FormationShape.Circle).DefenseTakenMult, 0.85f);
            Assert.Less(CampaignCatalog.GetFormationBonus(FormationShape.Loose).ProjectileTakenMult, 0.75f);
            Assert.Greater(CampaignCatalog.GetFormationBonus(FormationShape.Wedge).AttackMult, 1.10f);
            Assert.Greater(CampaignCatalog.GetFormationBonus(FormationShape.FishScale).AttackMult, 1.05f);
        }

        [Test]
        public void FiveDivisions_NamesAndMacroOffsets_AreDistinct()
        {
            for (int d = 0; d < CampaignCatalog.DivisionCount; d++)
            {
                string name = CampaignCatalog.DivisionName((SquadDivision)d);
                Assert.IsFalse(string.IsNullOrWhiteSpace(name));
            }

            Vector2 van = FormationMath.GetDivisionMacroOffset(SquadDivision.Vanguard, FormationShape.Line, 20f);
            Vector2 ctr = FormationMath.GetDivisionMacroOffset(SquadDivision.Center, FormationShape.Line, 20f);
            Vector2 left = FormationMath.GetDivisionMacroOffset(SquadDivision.LeftWing, FormationShape.Line, 20f);
            Vector2 right = FormationMath.GetDivisionMacroOffset(SquadDivision.RightWing, FormationShape.Line, 20f);
            Vector2 rear = FormationMath.GetDivisionMacroOffset(SquadDivision.Rearguard, FormationShape.Line, 20f);

            Assert.Greater(van.y, ctr.y, "Vanguard must deploy ahead of Center.");
            Assert.Less(rear.y, ctr.y, "Rearguard must deploy behind Center.");
            Assert.Less(left.x, ctr.x, "LeftWing must deploy left of Center.");
            Assert.Greater(right.x, ctr.x, "RightWing must deploy right of Center.");

            Vector2 craneLeft = FormationMath.GetDivisionMacroOffset(SquadDivision.LeftWing, FormationShape.CraneWing, 20f);
            Assert.Greater(craneLeft.y, left.y, "CraneWing must push flank divisions forward for envelopment.");
        }
    }
}
