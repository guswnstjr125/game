using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-037C 역사 테스트 12건의 DATA_VALIDATION 범위 (FIX-04/05).
    /// T6-24·T7-27·T7-40은 RD-18 스키마에 keywords/rangeType 등이 없어 BLOCKED(스키마 임의 확장 금지).
    /// 미승인 별칭 필드는 ForbiddenField로 거부한다.
    /// </summary>
    [Category("Stage1")]
    public class Imp037cHistoricalDataValidationTests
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
            return GameDataLoader.ValidateSchema(ToGameData(tables), SchemaValidationOptions.StructuralOnly);
        }

        private static void ReplaceSkill(Dictionary<string, List<DataRow>> tables, string classId, string effectId, params (string, object)[] extra)
        {
            var pairs = new List<(string, object)>
            {
                ("id", "RD15_C_S001"), ("displayName", "스킬1"), ("kind", "Skill"),
                ("classId", classId), ("cost", 1.0), ("effectId", effectId)
            };
            pairs.AddRange(extra);
            tables[SchemaTableNames.CardDef][90] = Row(pairs.ToArray());
        }

        [Test]
        public void T6_24_UnapprovedAoEAliasFields_AreForbidden_AndSchemaJudgmentBlocked()
        {
            // RD-18에 rangeType/isAoe 필드가 없어 광역 본검증은 BLOCKED. 임의 별칭으로 통과·확장하지 않는다.
            var withAlias = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.BossPatternDef][0] = Row(
                    ("id", "BP.F1"), ("displayName", "1층 보스"), ("kind", "Cycle"),
                    ("bossId", "RD16-B01"), ("phaseTransitionCount", 1.0), ("effectId", "EFF.DMG"),
                    ("isAoe", true), ("rangeType", "MonsterAoE"));
            });
            Assert.IsFalse(withAlias.IsValid);
            Assert.IsTrue(withAlias.Errors.Any(e => e.RecordId == "BP.F1" && e.Field == "isAoe" && e.ErrorKind == SchemaErrorKind.ForbiddenField));
            Assert.IsTrue(withAlias.Errors.Any(e => e.RecordId == "BP.F1" && e.Field == "rangeType" && e.ErrorKind == SchemaErrorKind.ForbiddenField));

            var singleTarget = ValidateMutated(_ => { });
            Assert.IsFalse(singleTarget.Errors.Any(e => e.Table == SchemaTableNames.BossPatternDef && e.Field == "rangeType"));
        }

        [Test]
        public void T7_27_UnapprovedKeywordAlias_IsForbidden_AndEchoJudgmentBlocked()
        {
            // RD-18 CardDef에 keywords 필드 없음 → Echo 타입 본검증 BLOCKED. 별칭으로 우회/확장 금지.
            var result = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.CardDef][0] = Row(
                    ("id", "RD15_C_M001"), ("displayName", "몬스터1"), ("kind", "Monster"),
                    ("classId", "CLASS.NEC"), ("cost", 1.0), ("monsterId", "RD15_M_N01"),
                    ("keywords", new List<object> { "Echo" }));
            });
            Assert.IsFalse(result.IsValid);
            Assert.IsTrue(result.Errors.Any(e => e.RecordId == "RD15_C_M001" && e.Field == "keywords" && e.ErrorKind == SchemaErrorKind.ForbiddenField));
        }

        [Test]
        public void T7_40_RepeatComboWarning_BlockedWithoutMultiEffectSchema()
        {
            // RD07-O12 경고는 유지 정책이나, 단일 effectId 스키마로는 Draw+CrystalGain 동시 표현이 없어 BLOCKED.
            // 임의 필드(effectIds/draw on card)로 경고를 흉내 내지 않으며, 오류로 승격하지 않는다.
            var result = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.EffectDef].Add(Row(
                    ("id", "EFF.LOOP"), ("displayName", "루프"), ("kind", "CrystalGain")));
                tables[SchemaTableNames.CardDef][90] = Row(
                    ("id", "RD15_C_S001"), ("displayName", "루프스킬"), ("kind", "Skill"),
                    ("classId", "CLASS.NEC"), ("cost", 0.0), ("effectId", "EFF.LOOP"));
            });
            Assert.IsTrue(result.IsValid, string.Join(";", result.Errors.Select(e => e.Reason)));
            Assert.IsFalse(result.Warnings.Any(w => w.Reason != null && w.Reason.Contains("T7-40")),
                "스키마 확장 없이 T7-40 경고를 임의 생성하지 않는다 (BLOCKED)");
            Assert.IsFalse(result.Errors.Any(e => e.Reason != null && e.Reason.Contains("T7-40")),
                "T7-40을 오류로 바꾸지 않는다");
        }

        [Test]
        public void T8_17_SacrificeOnEleBeaHol_IsRejected()
        {
            foreach (string cls in new[] { "CLASS.ELE", "CLASS.BEA", "CLASS.HOL" })
            {
                var result = ValidateMutated(tables => ReplaceSkill(tables, cls, "Sacrifice"));
                Assert.IsFalse(result.IsValid, cls);
                Assert.IsTrue(result.Errors.Any(e => e.RecordId == "RD15_C_S001" && e.Field == "effectId" && e.ActualOrTargetValue == "Sacrifice"), cls);
            }
        }

        [Test]
        public void T8_18_SacrificeOnCommonCard_IsRejected()
        {
            var result = ValidateMutated(tables => ReplaceSkill(tables, "COM", "Sacrifice"));
            Assert.IsFalse(result.IsValid);
            Assert.IsTrue(result.Errors.Any(e => e.RecordId == "RD15_C_S001" && e.ActualOrTargetValue == "Sacrifice"));
        }

        [Test]
        public void T8_21_SacrificeOnlySkillWithoutCompanion_IsRejected()
        {
            var result = ValidateMutated(tables => ReplaceSkill(tables, "CLASS.NEC", "Sacrifice"));
            Assert.IsFalse(result.IsValid);
            Assert.IsTrue(result.Errors.Any(e => e.RecordId == "RD15_C_S001" && e.Reason.Contains("T8-21")));
        }

        [Test]
        public void T8_21_SacrificeCompanionAliases_AreForbidden_EvenIfPresent()
        {
            foreach (string alias in new[] { "companionEffectId", "secondaryEffectId", "bonusEffectId", "rewardEffectId" })
            {
                var result = ValidateMutated(tables => ReplaceSkill(tables, "CLASS.NEC", "Sacrifice", (alias, "EFF.DMG")));
                Assert.IsFalse(result.IsValid, alias);
                Assert.IsTrue(result.Errors.Any(e => e.RecordId == "RD15_C_S001" && e.Field == alias && e.ErrorKind == SchemaErrorKind.ForbiddenField), alias);
                Assert.IsTrue(result.Errors.Any(e => e.RecordId == "RD15_C_S001" && e.Reason.Contains("T8-21")), alias + " still needs real companion");
            }
        }

        [Test]
        public void T8_21_SacrificeMonsterWithSummon_IsAllowed()
        {
            var result = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.CardDef][0] = Row(
                    ("id", "RD15_C_M001"), ("displayName", "희생몬스터"), ("kind", "Monster"),
                    ("classId", "CLASS.NEC"), ("cost", 1.0), ("monsterId", "RD15_M_N01"), ("effectId", "Sacrifice"));
            });
            Assert.IsFalse(result.Errors.Any(e => e.RecordId == "RD15_C_M001" && e.Reason.Contains("T8-21")));
        }

        [Test]
        public void T8_21_SacrificeMonsterEmptyOrBadMonsterId_IsRejected()
        {
            var empty = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.CardDef][0] = Row(
                    ("id", "RD15_C_M001"), ("displayName", "희생몬스터"), ("kind", "Monster"),
                    ("classId", "CLASS.NEC"), ("cost", 1.0), ("monsterId", ""), ("effectId", "Sacrifice"));
            });
            Assert.IsTrue(empty.Errors.Any(e => e.RecordId == "RD15_C_M001"));

            var wrongType = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.CardDef][0] = Row(
                    ("id", "RD15_C_M001"), ("displayName", "희생몬스터"), ("kind", "Monster"),
                    ("classId", "CLASS.NEC"), ("cost", 1.0), ("monsterId", 123.0), ("effectId", "Sacrifice"));
            });
            Assert.IsTrue(wrongType.Errors.Any(e => e.RecordId == "RD15_C_M001"));
        }

        [Test]
        public void T8_24_CombatHealOnNecEleBea_IsRejected_HolAllowed()
        {
            foreach (string cls in new[] { "CLASS.NEC", "CLASS.ELE", "CLASS.BEA" })
            {
                var tables = DataSchemaValidationTests.BuildValidFullCatalogRows();
                tables[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.HEAL"), ("displayName", "회복"), ("kind", "Heal")));
                tables[SchemaTableNames.CardDef][90] = Row(
                    ("id", "RD15_C_S001"), ("displayName", "회복스킬"), ("kind", "Skill"),
                    ("classId", cls), ("cost", 1.0), ("effectId", "EFF.HEAL"));
                var result = GameDataLoader.ValidateSchema(ToGameData(tables), SchemaValidationOptions.StructuralOnly);
                Assert.IsFalse(result.IsValid, cls);
                Assert.IsTrue(result.Errors.Any(e => e.RecordId == "RD15_C_S001" && e.Reason.Contains("T8-24")), cls);
            }

            var hol = DataSchemaValidationTests.BuildValidFullCatalogRows();
            hol[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.HEAL"), ("displayName", "회복"), ("kind", "Heal")));
            hol[SchemaTableNames.CardDef][90] = Row(
                ("id", "RD15_C_S001"), ("displayName", "회복스킬"), ("kind", "Skill"),
                ("classId", "CLASS.HOL"), ("cost", 1.0), ("effectId", "EFF.HEAL"));
            var holResult = GameDataLoader.ValidateSchema(ToGameData(hol), SchemaValidationOptions.StructuralOnly);
            Assert.IsFalse(holResult.Errors.Any(e => e.RecordId == "RD15_C_S001" && e.Reason.Contains("T8-24")));
        }

        [Test]
        public void T8_25_RelicRevive_IsRejected_AndHealTargetAliasesForbidden_BareHealAllowedAsH5()
        {
            var revive = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.RelicDef][0] = Row(
                    ("id", "RD17-N01"), ("displayName", "유물1"), ("kind", "Normal"),
                    ("poolId", "POOL.RELIC.NORMAL"), ("effectId", "Revive"),
                    ("limitScope", "Combat"), ("limitCount", 1.0), ("successRule", "ActualGainAtLeastOne"));
            });
            Assert.IsFalse(revive.IsValid);
            Assert.IsTrue(revive.Errors.Any(e => e.RecordId == "RD17-N01" && e.Field == "effectId" && e.ErrorKind == SchemaErrorKind.UnsupportedContent));

            var monsterAlias = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.HEAL"), ("displayName", "회복"), ("kind", "Heal")));
                tables[SchemaTableNames.RelicDef][0] = Row(
                    ("id", "RD17-N01"), ("displayName", "유물1"), ("kind", "Normal"),
                    ("poolId", "POOL.RELIC.NORMAL"), ("effectId", "EFF.HEAL"),
                    ("healTarget", "AllyMonster"),
                    ("limitScope", "Combat"), ("limitCount", 1.0), ("successRule", "ActualGainAtLeastOne"));
            });
            Assert.IsFalse(monsterAlias.IsValid);
            Assert.IsTrue(monsterAlias.Errors.Any(e => e.RecordId == "RD17-N01" && e.Field == "healTarget" && e.ErrorKind == SchemaErrorKind.ForbiddenField));

            // F113 H5: 대상 필드 없이 Heal EffectDef만 있으면 플레이어 회복으로 확정·허용
            var bareHeal = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.HEAL"), ("displayName", "회복"), ("kind", "Heal")));
                tables[SchemaTableNames.RelicDef][0] = Row(
                    ("id", "RD17-N01"), ("displayName", "유물1"), ("kind", "Normal"),
                    ("poolId", "POOL.RELIC.NORMAL"), ("effectId", "EFF.HEAL"),
                    ("limitScope", "Combat"), ("limitCount", 1.0), ("successRule", "ActualGainAtLeastOne"));
            });
            Assert.IsFalse(bareHeal.Errors.Any(e => e.RecordId == "RD17-N01" && e.ErrorKind == SchemaErrorKind.RuleInvariantViolation));
            Assert.IsTrue(bareHeal.IsValid || !bareHeal.Errors.Any(e => e.RecordId == "RD17-N01"),
                string.Join(";", bareHeal.Errors.Select(e => e.Reason)));
        }

        [Test]
        public void T8_30_ReviveOnNonHol_IsRejected()
        {
            foreach (string cls in new[] { "CLASS.NEC", "CLASS.ELE", "CLASS.BEA", "COM" })
            {
                var result = ValidateMutated(tables => ReplaceSkill(tables, cls, "Revive"));
                Assert.IsFalse(result.IsValid, cls);
                Assert.IsTrue(result.Errors.Any(e => e.RecordId == "RD15_C_S001" && e.ActualOrTargetValue == "Revive"), cls);
            }
        }

        [Test]
        public void T9_23_FusionEvolutionAuthority_WithoutCompanionAlias()
        {
            // companionEffectId는 미승인 — 권한 검사는 effectId만으로 한다.
            var eleFusion = ValidateMutated(tables => ReplaceSkill(tables, "CLASS.ELE", "Fusion"));
            Assert.IsFalse(eleFusion.Errors.Any(e => e.RecordId == "RD15_C_S001" && e.ActualOrTargetValue == "Fusion" && e.ErrorKind == SchemaErrorKind.RuleInvariantViolation));

            var necFusion = ValidateMutated(tables => ReplaceSkill(tables, "CLASS.NEC", "Fusion"));
            Assert.IsTrue(necFusion.Errors.Any(e => e.RecordId == "RD15_C_S001" && e.ActualOrTargetValue == "Fusion"));

            var beaEvo = ValidateMutated(tables => ReplaceSkill(tables, "CLASS.BEA", "Evolution"));
            Assert.IsFalse(beaEvo.Errors.Any(e => e.RecordId == "RD15_C_S001" && e.ActualOrTargetValue == "Evolution" && e.ErrorKind == SchemaErrorKind.RuleInvariantViolation));

            var comEvo = ValidateMutated(tables => ReplaceSkill(tables, "COM", "Evolution"));
            Assert.IsTrue(comEvo.Errors.Any(e => e.RecordId == "RD15_C_S001" && e.ActualOrTargetValue == "Evolution"));

            var aliasBypass = ValidateMutated(tables => ReplaceSkill(tables, "CLASS.NEC", "Fusion", ("companionEffectId", "EFF.DMG")));
            Assert.IsTrue(aliasBypass.Errors.Any(e => e.Field == "companionEffectId" && e.ErrorKind == SchemaErrorKind.ForbiddenField));
        }

        [Test]
        public void T10_17_NormalEncounterFloorDebuffGrant_IsRejected()
        {
            var result = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.EncounterDef][0] = Row(
                    ("id", "ENC.F1.N1"), ("displayName", "1층 일반1"), ("kind", "Normal"), ("floor", 1.0),
                    ("enemyIds", new List<object> { "RD16-N01" }),
                    ("floorEffectId", SchemaInvariants.CrusadePressureId));
            });
            Assert.IsFalse(result.IsValid);
            Assert.IsTrue(result.Errors.Any(e => e.RecordId == "ENC.F1.N1" && e.Reason.Contains("T10-17")));
        }

        [Test]
        public void T15_06_CommonG1toG4Violations_AreRejected()
        {
            var g1 = ValidateMutated(tables => ReplaceSkill(tables, "COM", "Sacrifice"));
            Assert.IsTrue(g1.Errors.Any(e => e.RecordId == "RD15_C_S001"));

            var revive = ValidateMutated(tables => ReplaceSkill(tables, "COM", "Revive"));
            Assert.IsTrue(revive.Errors.Any(e => e.RecordId == "RD15_C_S001"));

            var heal = ValidateMutated(tables =>
            {
                tables[SchemaTableNames.EffectDef].Add(Row(("id", "EFF.HEAL"), ("displayName", "회복"), ("kind", "Heal")));
                tables[SchemaTableNames.CardDef][90] = Row(
                    ("id", "RD15_C_S001"), ("displayName", "공용회복"), ("kind", "Skill"),
                    ("classId", "COM"), ("cost", 1.0), ("effectId", "EFF.HEAL"));
            });
            Assert.IsTrue(heal.Errors.Any(e => e.RecordId == "RD15_C_S001" && e.Reason.Contains("T15-06")));
        }
    }
}
