using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>FIX-08B: 키워드·행동범위·effectIds·T7-40 스키마 계약.</summary>
    [Category("Stage1")]
    public class Imp037cFix08bSchemaTests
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

        [Test]
        public void Keywords_Omitted_DefaultsFalse_AndValid()
        {
            var result = ValidateMutated(_ => { });
            Assert.IsTrue(result.IsValid, string.Join(";", result.Errors.Select(e => e.Reason)));
        }

        [Test]
        public void Keywords_BoolInputs_Accepted_OnSkillEcho()
        {
            var result = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.CardDef][90] = Row(
                    ("id", "RD15_C_S001"), ("displayName", "스킬1"), ("kind", "Skill"),
                    ("classId", "CLASS.NEC"), ("cost", 1.0), ("effectId", "EFF.DMG"),
                    ("exhaust", true), ("ethereal", false), ("echo", true));
            });
            Assert.IsTrue(result.IsValid, string.Join(";", result.Errors.Select(e => e.Reason)));
        }

        [Test]
        public void Keywords_InvalidTypes_Rejected()
        {
            var result = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.CardDef][90] = Row(
                    ("id", "RD15_C_S001"), ("displayName", "스킬1"), ("kind", "Skill"),
                    ("classId", "CLASS.NEC"), ("cost", 1.0), ("effectId", "EFF.DMG"),
                    ("echo", "true"));
            });
            Assert.IsFalse(result.IsValid);
            Assert.IsTrue(result.Errors.Any(e => e.Field == "echo" && e.ErrorKind == SchemaErrorKind.InvalidType));
        }

        [Test]
        public void Echo_OnMonster_AndCurse_Rejected()
        {
            var monster = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.CardDef][0] = Row(
                    ("id", "RD15_C_M001"), ("displayName", "몬스터1"), ("kind", "Monster"),
                    ("classId", "CLASS.NEC"), ("cost", 1.0), ("monsterId", "RD15_M_N01"),
                    ("echo", true));
            });
            Assert.IsTrue(monster.Errors.Any(e => e.Field == "echo" && e.Reason.Contains("T7-27")));

            var curse = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.CardDef][177] = Row(
                    ("id", "CUR_001"), ("displayName", "저주1"), ("kind", "Curse"),
                    ("classId", "CUR"), ("cost", 0.0), ("echo", true));
            });
            Assert.IsTrue(curse.Errors.Any(e => e.Field == "echo" && e.Reason.Contains("T7-27")));
        }

        [Test]
        public void Action_SingleSpecial_WithoutRange_Ok()
        {
            var result = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.BossPatternDef][0] = Row(
                    ("id", "BP.F1"), ("displayName", "1층"), ("kind", "Cycle"),
                    ("bossId", "RD16-B01"), ("phaseTransitionCount", 1.0), ("effectId", "EFF.DMG"),
                    ("actionClass", "SingleSpecial"));
            });
            Assert.IsFalse(result.Errors.Any(e => e.RecordId == "BP.F1"));
        }

        [Test]
        public void Action_MonsterAoE_AllAoE_PlayerOnly_Status_Ok()
        {
            var monster = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.EnemyDef][0] = Row(
                    ("id", "RD16-N001"), ("displayName", "일반"), ("kind", "Normal"),
                    ("hp", 12.0), ("atk", 4.0), ("def", 0.0), ("effectId", "EFF.DMG"),
                    ("actionClass", "MonsterAoE"), ("rangeType", "MonsterAoE"));
            });
            Assert.IsFalse(monster.Errors.Any(e => e.RecordId == "RD16-N001"), string.Join(";", monster.Errors.Select(e => e.Reason)));

            // RD16-N007 = 3층 배치 (ENC.F3.N1). FIX-10A: 선언 floor와 실제 배치를 일치시킨다.
            var all = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.EnemyDef][6] = Row(
                    ("id", "RD16-N007"), ("displayName", "일반"), ("kind", "Normal"),
                    ("hp", 12.0), ("atk", 4.0), ("def", 0.0), ("effectId", "EFF.DMG"),
                    ("actionClass", "AllAoE"), ("rangeType", "AllAoE"), ("floor", 3.0));
            });
            Assert.IsFalse(all.Errors.Any(e => e.RecordId == "RD16-N007"), string.Join(";", all.Errors.Select(e => e.Reason)));

            var player = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.EnemyDef][0] = Row(
                    ("id", "RD16-N001"), ("displayName", "일반"), ("kind", "Normal"),
                    ("hp", 12.0), ("atk", 4.0), ("def", 0.0), ("effectId", "EFF.DMG"),
                    ("actionClass", "PlayerOnly"), ("rangeType", "PlayerOnly"));
            });
            Assert.IsFalse(player.Errors.Any(e => e.RecordId == "RD16-N001"));

            var status = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.EnemyDef][0] = Row(
                    ("id", "RD16-N001"), ("displayName", "일반"), ("kind", "Normal"),
                    ("hp", 12.0), ("atk", 4.0), ("def", 0.0), ("effectId", "EFF.APPLY_VULN"),
                    ("actionClass", "AoEStatus"), ("rangeType", "MonsterAoE"));
            });
            Assert.IsFalse(status.Errors.Any(e => e.RecordId == "RD16-N001"), string.Join(";", status.Errors.Select(e => e.Reason)));
        }

        [Test]
        public void Action_AoEMissingRange_AndMissingActionClass_Rejected()
        {
            var missingRange = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.BossPatternDef][0] = Row(
                    ("id", "BP.F1"), ("displayName", "1층"), ("kind", "Cycle"),
                    ("bossId", "RD16-B01"), ("phaseTransitionCount", 1.0), ("effectId", "EFF.DMG"),
                    ("actionClass", "MonsterAoE"));
            });
            Assert.IsTrue(missingRange.Errors.Any(e => e.Field == "rangeType" && e.Reason.Contains("T6-24")));

            var missingAction = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.BossPatternDef][0] = Row(
                    ("id", "BP.F1"), ("displayName", "1층"), ("kind", "Cycle"),
                    ("bossId", "RD16-B01"), ("phaseTransitionCount", 1.0), ("effectId", "EFF.DMG"));
            });
            Assert.IsTrue(missingAction.Errors.Any(e => e.Field == "actionClass" && e.Reason.Contains("T6-24")));
        }

        [Test]
        public void Action_BothFieldsMissing_OnEffectRow_CannotBypass()
        {
            var result = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.EnemyDef][0] = Row(
                    ("id", "RD16-N001"), ("displayName", "일반"), ("kind", "Normal"),
                    ("hp", 12.0), ("atk", 4.0), ("def", 0.0), ("effectId", "EFF.DMG"));
            });
            Assert.IsTrue(result.Errors.Any(e => e.RecordId == "RD16-N001" && e.Field == "actionClass"));
        }

        [Test]
        public void Action_StatsOnlyEnemy_DoesNotRequireActionClass()
        {
            var result = ValidateMutated(_ => { });
            Assert.IsFalse(result.Errors.Any(e => e.Table == SchemaTableNames.EnemyDef && e.Field == "actionClass"));
        }

        [Test]
        public void Action_Mismatch_AndBadEnum_Rejected()
        {
            var mismatch = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.BossPatternDef][0] = Row(
                    ("id", "BP.F1"), ("displayName", "1층"), ("kind", "Cycle"),
                    ("bossId", "RD16-B01"), ("phaseTransitionCount", 1.0), ("effectId", "EFF.DMG"),
                    ("actionClass", "MonsterAoE"), ("rangeType", "AllAoE"));
            });
            Assert.IsTrue(mismatch.Errors.Any(e => e.Field == "rangeType" && e.Reason.Contains("모순")));

            var bad = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.BossPatternDef][0] = Row(
                    ("id", "BP.F1"), ("displayName", "1층"), ("kind", "Cycle"),
                    ("bossId", "RD16-B01"), ("phaseTransitionCount", 1.0), ("effectId", "EFF.DMG"),
                    ("actionClass", "Everything"));
            });
            Assert.IsTrue(bad.Errors.Any(e => e.Field == "actionClass" && e.ErrorKind == SchemaErrorKind.InvalidEnum));
        }

        [Test]
        public void Action_Floor1AllAoE_Rejected_Floor3Allowed()
        {
            var f1 = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.BossPatternDef][0] = Row(
                    ("id", "BP.F1"), ("displayName", "1층"), ("kind", "Cycle"),
                    ("bossId", "RD16-B01"), ("phaseTransitionCount", 1.0), ("effectId", "EFF.DMG"),
                    ("actionClass", "AllAoE"), ("rangeType", "AllAoE"), ("floor", 1.0));
            });
            Assert.IsTrue(f1.Errors.Any(e => e.Reason != null && e.Reason.Contains("F89")));

            var f3 = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.BossPatternDef][2] = Row(
                    ("id", "BP.F3"), ("displayName", "3층"), ("kind", "Cycle"),
                    ("bossId", "RD16-B03"), ("phaseTransitionCount", 1.0), ("effectId", "EFF.DMG"),
                    ("actionClass", "AllAoE"), ("rangeType", "AllAoE"), ("floor", 3.0));
            });
            Assert.IsFalse(f3.Errors.Any(e => e.RecordId == "BP.F3" && e.Reason != null && e.Reason.Contains("F89")));
        }

        [Test]
        public void EffectIds_ValidOrdered_AndConflictsRejected()
        {
            var ok = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.DRAW"), ("displayName", "드로우"), ("kind", "Draw"), ("amount", 1.0)));
                tables[SchemaTableNames.CardDef][90] = Row(
                    ("id", "RD15_C_S001"), ("displayName", "복수효과"), ("kind", "Skill"),
                    ("classId", "CLASS.NEC"), ("cost", 1.0),
                    ("effectIds", new List<object> { "EFF.DMG", "EFF.DRAW" }));
            });
            Assert.IsTrue(ok.IsValid, string.Join(";", ok.Errors.Select(e => e.Reason)));

            var both = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.CardDef][90] = Row(
                    ("id", "RD15_C_S001"), ("displayName", "충돌"), ("kind", "Skill"),
                    ("classId", "CLASS.NEC"), ("cost", 1.0), ("effectId", "EFF.DMG"),
                    ("effectIds", new List<object> { "EFF.DMG" }));
            });
            Assert.IsTrue(both.Errors.Any(e => e.Field == "effectIds" && e.Reason.Contains("동시")));

            var empty = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.CardDef][90] = Row(
                    ("id", "RD15_C_S001"), ("displayName", "빈배열"), ("kind", "Skill"),
                    ("classId", "CLASS.NEC"), ("cost", 1.0),
                    ("effectIds", new List<object>()));
            });
            Assert.IsTrue(empty.Errors.Any(e => e.Field == "effectIds"));

            var missing = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.CardDef][90] = Row(
                    ("id", "RD15_C_S001"), ("displayName", "없는참조"), ("kind", "Skill"),
                    ("classId", "CLASS.NEC"), ("cost", 1.0),
                    ("effectIds", new List<object> { "EFF.NOPE" }));
            });
            Assert.IsTrue(missing.Errors.Any(e => e.ErrorKind == SchemaErrorKind.MissingReference));
        }

        [Test]
        public void T740_Warning_OnZeroCostDrawCrystal_NotError_ExhaustSuppresses()
        {
            var warn = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.DRAW"), ("displayName", "드로우"), ("kind", "Draw"), ("amount", 1.0)));
                tables[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.CG"), ("displayName", "크리스탈"), ("kind", "CrystalGain"), ("amount", 1.0)));
                tables[SchemaTableNames.CardDef][90] = Row(
                    ("id", "RD15_C_S001"), ("displayName", "루프"), ("kind", "Skill"),
                    ("classId", "CLASS.NEC"), ("cost", 0.0),
                    ("effectIds", new List<object> { "EFF.DRAW", "EFF.CG" }));
            });
            Assert.IsTrue(warn.IsValid, string.Join(";", warn.Errors.Select(e => e.Reason)));
            Assert.IsTrue(warn.Warnings.Any(w => w.Reason != null && w.Reason.Contains("T7-40")));

            var exhaust = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.DRAW"), ("displayName", "드로우"), ("kind", "Draw"), ("amount", 1.0)));
                tables[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.CG"), ("displayName", "크리스탈"), ("kind", "CrystalGain"), ("amount", 1.0)));
                tables[SchemaTableNames.CardDef][90] = Row(
                    ("id", "RD15_C_S001"), ("displayName", "루프"), ("kind", "Skill"),
                    ("classId", "CLASS.NEC"), ("cost", 0.0), ("exhaust", true),
                    ("effectIds", new List<object> { "EFF.DRAW", "EFF.CG" }));
            });
            Assert.IsFalse(exhaust.Warnings.Any(w => w.Reason != null && w.Reason.Contains("T7-40")));
        }
    }
}
