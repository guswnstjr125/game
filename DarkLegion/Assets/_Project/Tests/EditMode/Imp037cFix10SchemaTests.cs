using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>FIX-10A~D: AllAoE 배치 교차·T7-40 판정불가·Sacrifice 추가효과·effectIds 클래스 권한.</summary>
    [Category("Stage1")]
    public class Imp037cFix10SchemaTests
    {
        private static DataRow Row(params (string key, object value)[] pairs)
        {
            var dict = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var (k, v) in pairs) dict[k] = v;
            return new DataRow(dict);
        }

        private static GameData ToGameData(Dictionary<string, List<DataRow>> tables)
        {
            var sheets = tables.Select(kv => new DataSheet(kv.Key, "test", kv.Value)).ToArray();
            return new GameData(sheets);
        }

        private static SchemaValidationResult ValidateMutated(Action<Dictionary<string, List<DataRow>>> mutate)
        {
            var tables = DataSchemaValidationTests.BuildValidFullCatalogRows();
            mutate(tables);
            return GameDataLoader.ValidateSchema(ToGameData(tables), SchemaValidationOptions.LegacyStructuralOnly);
        }

        private static void SetEnemyAction(Dictionary<string, List<DataRow>> tables, string enemyId, params (string, object)[] extra)
        {
            int index = tables[SchemaTableNames.EnemyDef].FindIndex(r => r.Str("id") == enemyId);
            Assert.GreaterOrEqual(index, 0, enemyId);
            var pairs = new List<(string, object)>
            {
                ("id", enemyId), ("displayName", enemyId), ("kind", "Normal"),
                ("hp", 12.0), ("atk", 4.0), ("def", 0.0), ("effectId", "EFF.DMG")
            };
            pairs.AddRange(extra);
            tables[SchemaTableNames.EnemyDef][index] = Row(pairs.ToArray());
        }

        // --- FIX-10A ---

        [Test]
        public void Fix10A_AllAoE_OnFloor3To5_Passes()
        {
            var result = ValidateMutated(tables =>
            {
                SetEnemyAction(tables, "RD16-N007",
                    ("actionClass", "AllAoE"), ("rangeType", "AllAoE"), ("floor", 3.0));
                SetEnemyAction(tables, "RD16-N010",
                    ("actionClass", "AllAoE"), ("rangeType", "AllAoE"), ("floor", 4.0));
                SetEnemyAction(tables, "RD16-N013",
                    ("actionClass", "AllAoE"), ("rangeType", "AllAoE"), ("floor", 5.0));
            });
            Assert.IsFalse(result.Errors.Any(e => e.Reason != null && (e.Reason.Contains("F89") || e.Reason.Contains("FIX-10A"))),
                string.Join(";", result.Errors.Select(e => e.Reason)));
        }

        [Test]
        public void Fix10A_ActualFloor1_DeclaredFloor3_Rejected()
        {
            var result = ValidateMutated(tables =>
            {
                SetEnemyAction(tables, "RD16-N001",
                    ("actionClass", "AllAoE"), ("rangeType", "AllAoE"), ("floor", 3.0));
            });
            Assert.IsTrue(result.Errors.Any(e => e.RecordId == "RD16-N001" && e.Reason != null && e.Reason.Contains("FIX-10A")));
        }

        [Test]
        public void Fix10A_ActualFloor2_DeclaredFloor5_Rejected()
        {
            var result = ValidateMutated(tables =>
            {
                SetEnemyAction(tables, "RD16-N004",
                    ("actionClass", "AllAoE"), ("rangeType", "AllAoE"), ("floor", 5.0));
            });
            Assert.IsTrue(result.Errors.Any(e => e.RecordId == "RD16-N004" && e.Reason != null && e.Reason.Contains("FIX-10A")));
        }

        [Test]
        public void Fix10A_MultiFloorEnemy_WithFloor1Placement_Rejected()
        {
            var result = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.EncounterDef].Add(Row(
                    ("id", "ENC.EXTRA.N07"), ("displayName", "추가1층"), ("kind", "Normal"),
                    ("floor", 1.0), ("enemyIds", new List<object> { "RD16-N007" })));
                SetEnemyAction(tables, "RD16-N007",
                    ("actionClass", "AllAoE"), ("rangeType", "AllAoE"), ("floor", 3.0));
            });
            Assert.IsTrue(result.Errors.Any(e => e.RecordId == "RD16-N007" && e.Reason != null && e.Reason.Contains("F89")));
        }

        [Test]
        public void Fix10A_BossPattern_ActualFloorMismatch_Rejected()
        {
            var result = ValidateMutated(tables =>
            {
                // RD16-B01 is on floor 1; declaring floor 3 must fail cross-check.
                tables[SchemaTableNames.BossPatternDef][0] = Row(
                    ("id", "BP.F1"), ("displayName", "1층"), ("kind", "Cycle"),
                    ("bossId", "RD16-B01"), ("phaseTransitionCount", 1.0), ("effectId", "EFF.DMG"),
                    ("actionClass", "AllAoE"), ("rangeType", "AllAoE"), ("floor", 3.0));
            });
            Assert.IsTrue(result.Errors.Any(e => e.RecordId == "BP.F1" && e.Reason != null && e.Reason.Contains("FIX-10A")));
        }

        [Test]
        public void Fix10A_AoEStatus_AllAoE_SamePlacementRule()
        {
            var ok = ValidateMutated(tables =>
            {
                SetEnemyAction(tables, "RD16-N007",
                    ("effectId", "EFF.APPLY_VULN"),
                    ("actionClass", "AoEStatus"), ("rangeType", "AllAoE"), ("floor", 3.0));
            });
            Assert.IsFalse(ok.Errors.Any(e => e.RecordId == "RD16-N007" && e.Reason != null && e.Reason.Contains("FIX-10A")),
                string.Join(";", ok.Errors.Select(e => e.Reason)));

            var bad = ValidateMutated(tables =>
            {
                SetEnemyAction(tables, "RD16-N001",
                    ("effectId", "EFF.APPLY_VULN"),
                    ("actionClass", "AoEStatus"), ("rangeType", "AllAoE"), ("floor", 3.0));
            });
            Assert.IsTrue(bad.Errors.Any(e => e.RecordId == "RD16-N001" && e.Reason != null && e.Reason.Contains("FIX-10A")));
        }

        [Test]
        public void Fix10A_UnplacedEnemy_AllAoE_RejectedWithoutInventingFloor()
        {
            var result = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.EnemyDef].Add(Row(
                    ("id", "RD16-N99"), ("displayName", "미배치"), ("kind", "Normal"),
                    ("hp", 12.0), ("atk", 4.0), ("def", 0.0), ("effectId", "EFF.DMG"),
                    ("actionClass", "AllAoE"), ("rangeType", "AllAoE"), ("floor", 3.0)));
            });
            Assert.IsTrue(result.Errors.Any(e => e.RecordId == "RD16-N99" && e.Reason != null && e.Reason.Contains("확인할 수 없습니다")));
        }

        // --- FIX-10B ---

        [Test]
        public void Fix10B_T740_NormalWarning_StillEmitted()
        {
            var result = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.DRAW"), ("displayName", "드로우"), ("kind", "Draw"), ("amount", 1.0)));
                tables[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.CG"), ("displayName", "수정"), ("kind", "CrystalGain"), ("amount", 1.0)));
                tables[SchemaTableNames.CardDef][90] = Row(
                    ("id", "RD15_C_S001"), ("displayName", "루프"), ("kind", "Skill"),
                    ("classId", "CLASS.NEC"), ("cost", 0.0),
                    ("effectIds", new List<object> { "EFF.DRAW", "EFF.CG" }));
            });
            Assert.IsTrue(result.IsValid);
            Assert.IsTrue(result.Warnings.Any(w => w.Reason != null && w.Reason.Contains("T7-40") && !w.Reason.Contains("판정 불가")));
        }

        [Test]
        public void Fix10B_T740_AmountMissing_JudgmentImpossibleWarning()
        {
            var result = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.DRAW"), ("displayName", "드로우"), ("kind", "Draw"), ("amount", 1.0)));
                tables[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.CG_NOAMT"), ("displayName", "수정"), ("kind", "CrystalGain")));
                tables[SchemaTableNames.CardDef][90] = Row(
                    ("id", "RD15_C_S001"), ("displayName", "루프"), ("kind", "Skill"),
                    ("classId", "CLASS.NEC"), ("cost", 0.0),
                    ("effectIds", new List<object> { "EFF.DRAW", "EFF.CG_NOAMT" }));
            });
            Assert.IsTrue(result.IsValid, string.Join(";", result.Errors.Select(e => e.Reason)));
            Assert.IsTrue(result.Warnings.Any(w => w.Reason != null && w.Reason.Contains("판정 불가")));
            Assert.IsFalse(result.Warnings.Any(w => w.Reason != null && w.Reason.Contains("반복 조합 후보")));
        }

        [Test]
        public void Fix10B_T740_PartialAmountMissing_AmongMultipleCrystalGain_IsImpossible()
        {
            var result = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.DRAW"), ("displayName", "드로우"), ("kind", "Draw"), ("amount", 1.0)));
                tables[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.CG1"), ("displayName", "수정1"), ("kind", "CrystalGain"), ("amount", 1.0)));
                tables[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.CG2"), ("displayName", "수정2"), ("kind", "CrystalGain")));
                tables[SchemaTableNames.CardDef][90] = Row(
                    ("id", "RD15_C_S001"), ("displayName", "루프"), ("kind", "Skill"),
                    ("classId", "CLASS.NEC"), ("cost", 0.0),
                    ("effectIds", new List<object> { "EFF.DRAW", "EFF.CG1", "EFF.CG2" }));
            });
            Assert.IsTrue(result.IsValid);
            Assert.IsTrue(result.Warnings.Any(w => w.Reason != null && w.Reason.Contains("판정 불가")));
        }

        [Test]
        public void Fix10B_T740_NoDraw_NoComboWarning()
        {
            var result = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.CG"), ("displayName", "수정"), ("kind", "CrystalGain"), ("amount", 1.0)));
                tables[SchemaTableNames.CardDef][90] = Row(
                    ("id", "RD15_C_S001"), ("displayName", "수정만"), ("kind", "Skill"),
                    ("classId", "CLASS.NEC"), ("cost", 0.0), ("effectId", "EFF.CG"));
            });
            Assert.IsFalse(result.Warnings.Any(w => w.Reason != null && w.Reason.Contains("T7-40")));
        }

        [Test]
        public void Fix10B_T740_Exhaust_Suppresses_EvenWithMissingAmount()
        {
            var result = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.DRAW"), ("displayName", "드로우"), ("kind", "Draw"), ("amount", 1.0)));
                tables[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.CG_NOAMT"), ("displayName", "수정"), ("kind", "CrystalGain")));
                tables[SchemaTableNames.CardDef][90] = Row(
                    ("id", "RD15_C_S001"), ("displayName", "소모"), ("kind", "Skill"),
                    ("classId", "CLASS.NEC"), ("cost", 0.0), ("exhaust", true),
                    ("effectIds", new List<object> { "EFF.DRAW", "EFF.CG_NOAMT" }));
            });
            Assert.IsFalse(result.Warnings.Any(w => w.Reason != null && w.Reason.Contains("T7-40")));
        }

        [Test]
        public void Fix10B_T740_Ethereal_DoesNotSuppressWarning()
        {
            var result = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.DRAW"), ("displayName", "드로우"), ("kind", "Draw"), ("amount", 1.0)));
                tables[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.CG"), ("displayName", "수정"), ("kind", "CrystalGain"), ("amount", 1.0)));
                tables[SchemaTableNames.CardDef][90] = Row(
                    ("id", "RD15_C_S001"), ("displayName", "루프"), ("kind", "Skill"),
                    ("classId", "CLASS.NEC"), ("cost", 0.0), ("ethereal", true),
                    ("effectIds", new List<object> { "EFF.DRAW", "EFF.CG" }));
            });
            Assert.IsTrue(result.IsValid);
            Assert.IsTrue(result.Warnings.Any(w => w.Reason != null && w.Reason.Contains("T7-40")));
        }

        [Test]
        public void Fix10B_BadCrystalGainAmount_RemainsSchemaError()
        {
            var result = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.DRAW"), ("displayName", "드로우"), ("kind", "Draw"), ("amount", 1.0)));
                tables[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.CG_BAD"), ("displayName", "수정"), ("kind", "CrystalGain"), ("amount", 1.5)));
                tables[SchemaTableNames.CardDef][90] = Row(
                    ("id", "RD15_C_S001"), ("displayName", "루프"), ("kind", "Skill"),
                    ("classId", "CLASS.NEC"), ("cost", 0.0),
                    ("effectIds", new List<object> { "EFF.DRAW", "EFF.CG_BAD" }));
            });
            Assert.IsFalse(result.IsValid);
            Assert.IsTrue(result.Errors.Any(e => e.RecordId == "EFF.CG_BAD" && e.Field == "amount"));
        }

        // --- FIX-10C ---

        [Test]
        public void Fix10C_SacrificeOnly_Rejected()
        {
            var result = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.CardDef][90] = Row(
                    ("id", "RD15_C_S001"), ("displayName", "희생만"), ("kind", "Skill"),
                    ("classId", "CLASS.NEC"), ("cost", 1.0), ("effectId", "Sacrifice"));
            });
            Assert.IsTrue(result.Errors.Any(e => e.RecordId == "RD15_C_S001" && e.Reason.Contains("T8-21")));
        }

        [Test]
        public void Fix10C_SacrificeRepeatedOnly_Rejected()
        {
            var result = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.CardDef][90] = Row(
                    ("id", "RD15_C_S001"), ("displayName", "희생반복"), ("kind", "Skill"),
                    ("classId", "CLASS.NEC"), ("cost", 1.0),
                    ("effectIds", new List<object> { "Sacrifice", "Sacrifice" }));
            });
            Assert.IsTrue(result.Errors.Any(e => e.RecordId == "RD15_C_S001" && e.Reason.Contains("반복")));
        }

        [Test]
        public void Fix10C_SacrificePlusApprovedExtraEffect_Allowed()
        {
            var result = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.DRAW"), ("displayName", "드로우"), ("kind", "Draw"), ("amount", 1.0)));
                tables[SchemaTableNames.CardDef][90] = Row(
                    ("id", "RD15_C_S001"), ("displayName", "피의의식"), ("kind", "Skill"),
                    ("classId", "CLASS.NEC"), ("cost", 1.0),
                    ("effectIds", new List<object> { "Sacrifice", "EFF.DRAW" }));
            });
            Assert.IsFalse(result.Errors.Any(e => e.RecordId == "RD15_C_S001" && e.Reason != null && e.Reason.Contains("T8-21")),
                string.Join(";", result.Errors.Select(e => e.Reason)));
        }

        [Test]
        public void Fix10C_SacrificeMonsterSummon_StillAllowed()
        {
            var result = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.CardDef][0] = Row(
                    ("id", "RD15_C_M001"), ("displayName", "희생몬스터"), ("kind", "Monster"),
                    ("classId", "CLASS.NEC"), ("cost", 1.0), ("monsterId", "RD15_M_N01"), ("effectId", "Sacrifice"));
            });
            Assert.IsFalse(result.Errors.Any(e => e.RecordId == "RD15_C_M001" && e.Reason != null && e.Reason.Contains("T8-21")));
        }

        [Test]
        public void Fix10C_SacrificePlusMissingEffectRef_Rejected()
        {
            var result = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.CardDef][90] = Row(
                    ("id", "RD15_C_S001"), ("displayName", "잘못된추가"), ("kind", "Skill"),
                    ("classId", "CLASS.NEC"), ("cost", 1.0),
                    ("effectIds", new List<object> { "Sacrifice", "EFF.NOPE" }));
            });
            Assert.IsTrue(result.Errors.Any(e => e.ErrorKind == SchemaErrorKind.MissingReference));
        }

        [Test]
        public void Fix10C_ForbiddenClass_SacrificeCombo_Rejected()
        {
            var result = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.DRAW"), ("displayName", "드로우"), ("kind", "Draw"), ("amount", 1.0)));
                tables[SchemaTableNames.CardDef][90] = Row(
                    ("id", "RD15_C_S001"), ("displayName", "원소희생"), ("kind", "Skill"),
                    ("classId", "CLASS.ELE"), ("cost", 1.0),
                    ("effectIds", new List<object> { "Sacrifice", "EFF.DRAW" }));
            });
            Assert.IsTrue(result.Errors.Any(e => e.RecordId == "RD15_C_S001" && e.ActualOrTargetValue == "Sacrifice"));
        }

        [Test]
        public void Fix10C_CommonCard_Sacrifice_Rejected()
        {
            var result = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.DRAW"), ("displayName", "드로우"), ("kind", "Draw"), ("amount", 1.0)));
                tables[SchemaTableNames.CardDef][90] = Row(
                    ("id", "RD15_C_S001"), ("displayName", "공통희생"), ("kind", "Skill"),
                    ("classId", "COM"), ("cost", 1.0),
                    ("effectIds", new List<object> { "Sacrifice", "EFF.DRAW" }));
            });
            Assert.IsTrue(result.Errors.Any(e => e.RecordId == "RD15_C_S001" && e.ActualOrTargetValue == "Sacrifice"));
        }

        [Test]
        public void Fix10C_CompanionAlias_StillForbidden()
        {
            var result = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.CardDef][90] = Row(
                    ("id", "RD15_C_S001"), ("displayName", "별칭"), ("kind", "Skill"),
                    ("classId", "CLASS.NEC"), ("cost", 1.0), ("effectId", "Sacrifice"),
                    ("companionEffectId", "EFF.DMG"));
            });
            Assert.IsTrue(result.Errors.Any(e => e.Field == "companionEffectId" && e.ErrorKind == SchemaErrorKind.ForbiddenField));
            Assert.IsTrue(result.Errors.Any(e => e.Reason != null && e.Reason.Contains("T8-21")));
        }

        // --- FIX-10D ---

        [TestCase("Sacrifice", "CLASS.ELE", 0)]
        [TestCase("Sacrifice", "CLASS.ELE", 1)]
        [TestCase("Fusion", "CLASS.NEC", 0)]
        [TestCase("Fusion", "CLASS.NEC", 1)]
        [TestCase("Evolution", "CLASS.HOL", 0)]
        [TestCase("Evolution", "CLASS.HOL", 1)]
        [TestCase("Revive", "CLASS.NEC", 0)]
        [TestCase("Revive", "CLASS.NEC", 1)]
        public void Fix10D_EffectIds_ForbiddenHandlers_InAnyPosition_Rejected(
            string handler, string cls, int forbiddenIndex)
        {
            var result = ValidateMutated(tables =>
            {
                var ids = forbiddenIndex == 0
                    ? new List<object> { handler, "EFF.DMG" }
                    : new List<object> { "EFF.DMG", handler };
                tables[SchemaTableNames.CardDef][90] = Row(
                    ("id", "RD15_C_S001"), ("displayName", "복수권한"), ("kind", "Skill"),
                    ("classId", cls), ("cost", 1.0), ("effectIds", ids));
            });
            Assert.IsTrue(result.Errors.Any(e => e.ActualOrTargetValue == handler),
                $"{handler}@{forbiddenIndex}: {string.Join(";", result.Errors.Select(e => e.Reason))}");
        }

        [Test]
        public void Fix10D_EffectIds_ForbiddenHeal_Rejected()
        {
            var result = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.HEAL"), ("displayName", "회복"), ("kind", "Heal"), ("amount", 3.0)));
                tables[SchemaTableNames.CardDef][90] = Row(
                    ("id", "RD15_C_S001"), ("displayName", "금지회복"), ("kind", "Skill"),
                    ("classId", "CLASS.NEC"), ("cost", 1.0),
                    ("effectIds", new List<object> { "EFF.DMG", "EFF.HEAL" }));
            });
            Assert.IsTrue(result.Errors.Any(e => e.RecordId == "RD15_C_S001" && e.Reason.Contains("Heal")));
        }

        [Test]
        public void Fix10D_EffectIds_AllowedClassMultiEffect_Ok()
        {
            var result = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.DRAW"), ("displayName", "드로우"), ("kind", "Draw"), ("amount", 1.0)));
                tables[SchemaTableNames.CardDef][90] = Row(
                    ("id", "RD15_C_S001"), ("displayName", "허용복수"), ("kind", "Skill"),
                    ("classId", "CLASS.NEC"), ("cost", 1.0),
                    ("effectIds", new List<object> { "Sacrifice", "EFF.DRAW" }));
            });
            Assert.IsFalse(result.Errors.Any(e => e.RecordId == "RD15_C_S001"),
                string.Join(";", result.Errors.Select(e => e.Reason)));
        }

        [Test]
        public void Fix10D_EffectIds_UnapprovedHandler_AndMissingRef_Rejected()
        {
            var missing = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.CardDef][90] = Row(
                    ("id", "RD15_C_S001"), ("displayName", "미등록"), ("kind", "Skill"),
                    ("classId", "CLASS.NEC"), ("cost", 1.0),
                    ("effectIds", new List<object> { "EFF.DMG", "EFF.NOPE" }));
            });
            Assert.IsTrue(missing.Errors.Any(e => e.ErrorKind == SchemaErrorKind.MissingReference));

            var badHandler = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.CardDef][90] = Row(
                    ("id", "RD15_C_S001"), ("displayName", "미승인핸들러"), ("kind", "Skill"),
                    ("classId", "CLASS.NEC"), ("cost", 1.0),
                    ("effectIds", new List<object> { "EFF.DMG", "Teleport" }));
            });
            Assert.IsTrue(badHandler.Errors.Any(e => e.ErrorKind == SchemaErrorKind.MissingReference || e.Reason.Contains("Handler")));
        }

        [Test]
        public void Fix10D_EffectIdAndEffectIds_Conflict_Rejected()
        {
            var result = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.CardDef][90] = Row(
                    ("id", "RD15_C_S001"), ("displayName", "동시"), ("kind", "Skill"),
                    ("classId", "CLASS.NEC"), ("cost", 1.0), ("effectId", "EFF.DMG"),
                    ("effectIds", new List<object> { "EFF.DMG" }));
            });
            Assert.IsTrue(result.Errors.Any(e => e.Field == "effectIds" && e.Reason.Contains("동시")));
        }

        [Test]
        public void Fix10D_EffectIds_OrderPreserved_InLoader()
        {
            var tables = DataSchemaValidationTests.BuildValidFullCatalogRows();
            tables[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.DRAW"), ("displayName", "드로우"), ("kind", "Draw"), ("amount", 1.0)));
            tables[SchemaTableNames.CardDef][90] = Row(
                ("id", "RD15_C_S001"), ("displayName", "순서"), ("kind", "Skill"),
                ("classId", "CLASS.NEC"), ("cost", 1.0),
                ("effectIds", new List<object> { "EFF.DMG", "EFF.DRAW" }));
            var result = GameDataLoader.ValidateSchema(ToGameData(tables), SchemaValidationOptions.LegacyStructuralOnly);
            Assert.IsTrue(result.IsValid, string.Join(";", result.Errors.Select(e => e.Reason)));

            var row = result.Catalog.RowsOf(SchemaTableNames.CardDef).First(r => r.Str("id") == "RD15_C_S001");
            Assert.IsTrue(row.TryGetRaw("effectIds", out object raw));
            var list = (IReadOnlyList<object>)raw;
            Assert.AreEqual(2, list.Count);
            Assert.AreEqual("EFF.DMG", list[0]);
            Assert.AreEqual("EFF.DRAW", list[1]);
        }

        [Test]
        public void Fix10D_RelicAndNodeBuff_CannotUseEffectIdsBypass()
        {
            var relic = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.RelicDef][0] = Row(
                    ("id", "RD17-N01"), ("displayName", "일반 유물 1"), ("kind", "Normal"),
                    ("poolId", "POOL.RELIC.NORMAL"), ("effectId", "EFF.SHIELD"),
                    ("limitScope", "Combat"), ("limitCount", 1.0), ("successRule", "ActualGainAtLeastOne"),
                    ("effectIds", new List<object> { "EFF.SHIELD", "EFF.CRYSTAL" }));
            });
            Assert.IsTrue(relic.Errors.Any(e => e.Table == SchemaTableNames.RelicDef && e.Field == "effectIds"));

            var buff = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.NodeBuffDef][0] = Row(
                    ("id", "NB.ALLY_ATK"), ("displayName", "전열의 기세"), ("kind", "NodeBuff"),
                    ("poolId", SchemaInvariants.NodeBuffPoolId), ("effectId", "EFF.ALLY_ATK"), ("value", 1.0),
                    ("effectIds", new List<object> { "EFF.ALLY_ATK" }));
            });
            Assert.IsTrue(buff.Errors.Any(e => e.Table == SchemaTableNames.NodeBuffDef && e.Field == "effectIds"));
        }
    }
}
