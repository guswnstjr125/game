using System;
using System.Collections.Generic;

namespace DarkLegion.Core
{
    /// <summary>
    /// IMP-037C 역사 테스트용 정적 콘텐츠 규칙 (RD-07·08·09·10·15·18).
    /// RD-18 승인 필드(effectId, classId, kind, monsterId, cost 등)와 HandlerId/EffectDef kind만 사용한다.
    /// companionEffectId·keywords·rangeType·healTarget 등 미승인 별칭/선택 필드로 검증을 우회하거나 확장하지 않는다.
    /// T6-24·T7-27·T7-40은 공식 스키마 표현이 부족해 이 계층에서 판정하지 않는다(BLOCKED, PM 보고).
    /// </summary>
    internal static class DataSchemaContentRules
    {
        private static readonly HashSet<string> UnapprovedTargetAliases = new HashSet<string>(StringComparer.Ordinal)
        {
            "healTarget", "targetKind", "target", "healScope", "targetScope"
        };

        private static readonly HashSet<string> UnapprovedCompanionAliases = new HashSet<string>(StringComparer.Ordinal)
        {
            "companionEffectId", "secondaryEffectId", "bonusEffectId", "rewardEffectId", "effectIds"
        };

        public static string ClassCode(string classId)
        {
            if (string.IsNullOrEmpty(classId)) return "";
            if (classId.StartsWith("CLASS.", StringComparison.Ordinal)) return classId.Substring("CLASS.".Length);
            return classId;
        }

        public static bool AllowsHandler(string classCode, string handlerId)
        {
            switch (handlerId)
            {
                case "Sacrifice": return classCode == "NEC" || classCode == "NEU";
                case "Fusion": return classCode == "ELE" || classCode == "NEU";
                case "Evolution": return classCode == "BEA" || classCode == "NEU";
                case "Revive": return classCode == "HOL";
                default: return true;
            }
        }

        public static bool AllowsCombatHeal(string classCode) =>
            classCode == "HOL" || classCode == "NEU";

        public static void ValidateCardContent(
            string id,
            DataRow row,
            string kind,
            Dictionary<string, string> effectKinds,
            Dictionary<string, DataRow> effectRows,
            List<DataValidationError> errors,
            List<DataValidationError> warnings)
        {
            _ = effectRows;
            _ = warnings; // T7-40은 스키마에 Draw+CrystalGain 동시 표현이 없어 경고 판정하지 않는다.

            RejectUnapprovedAliases(SchemaTableNames.CardDef, id, row, errors);

            string classId = row.ContainsColumn("classId") ? row.Str("classId") : "";
            string classCode = ClassCode(classId);
            string effectId = row.ContainsColumn("effectId") ? AsNonEmptyString(row, "effectId") : null;

            if (!string.IsNullOrEmpty(effectId) && DataSchemaValidator.IsApprovedHandlerId(effectId))
            {
                if (!AllowsHandler(classCode, effectId))
                {
                    errors.Add(new DataValidationError(SchemaTableNames.CardDef, id, "effectId", SchemaErrorKind.RuleInvariantViolation, effectId,
                        $"클래스 '{classCode}'는 HandlerId '{effectId}'를 가질 수 없습니다 (RD-08·09 / T8·T9·T15-06)."));
                }

                // T8-21 / RD08-S02: 희생 외 효과는 RD-18 승인 표현만 인정한다.
                // 몬스터 카드의 monsterId(소환)만 추가 효과로 인정. 미승인 companion* 별칭은 위에서 거부한다.
                if (effectId == "Sacrifice")
                {
                    bool monsterSummon = kind == "Monster" && HasNonEmptyString(row, "monsterId");
                    if (!monsterSummon)
                    {
                        errors.Add(new DataValidationError(SchemaTableNames.CardDef, id, "effectId", SchemaErrorKind.RuleInvariantViolation, "Sacrifice",
                            "희생 전용(칸만 비우는) 카드는 허용되지 않습니다. 희생 외 효과(몬스터 소환 monsterId 등)가 필요합니다 (RD-08 S02 / T8-21)."));
                    }
                }
            }
            else if (!string.IsNullOrEmpty(effectId) && effectKinds != null && effectKinds.TryGetValue(effectId, out string effectKind))
            {
                if (effectKind == "Heal" && !AllowsCombatHeal(classCode))
                {
                    errors.Add(new DataValidationError(SchemaTableNames.CardDef, id, "effectId", SchemaErrorKind.RuleInvariantViolation, effectId,
                        $"클래스 '{classCode}'는 전투 중 전용 회복(Heal)을 가질 수 없습니다 (RD-08 H02 / T8-24·T15-06)."));
                }
            }
        }

        public static void ValidateAllyMonsterContent(
            string id,
            DataRow row,
            Dictionary<string, string> effectKinds,
            List<DataValidationError> errors)
        {
            RejectUnapprovedAliases(SchemaTableNames.AllyMonsterDef, id, row, errors);

            string classCode = ClassCode(row.ContainsColumn("classId") ? row.Str("classId") : "");
            string effectId = row.ContainsColumn("effectId") ? AsNonEmptyString(row, "effectId") : null;
            if (string.IsNullOrEmpty(effectId)) return;

            if (DataSchemaValidator.IsApprovedHandlerId(effectId))
            {
                if (!AllowsHandler(classCode, effectId))
                {
                    errors.Add(new DataValidationError(SchemaTableNames.AllyMonsterDef, id, "effectId", SchemaErrorKind.RuleInvariantViolation, effectId,
                        $"클래스 '{classCode}' 아군은 HandlerId '{effectId}'를 가질 수 없습니다 (RD-08·09)."));
                }
            }
            else if (effectKinds != null && effectKinds.TryGetValue(effectId, out string effectKind) && effectKind == "Heal" && !AllowsCombatHeal(classCode))
            {
                errors.Add(new DataValidationError(SchemaTableNames.AllyMonsterDef, id, "effectId", SchemaErrorKind.RuleInvariantViolation, effectId,
                    $"클래스 '{classCode}' 아군은 전투 중 전용 회복을 가질 수 없습니다 (RD-08 H02 / T8-24)."));
            }
        }

        public static void ValidateRelicContent(
            string id,
            DataRow row,
            Dictionary<string, string> effectKinds,
            List<DataValidationError> errors)
        {
            // RD-18에 없는 대상 별칭으로 검증을 우회·모호하게 만들지 않는다.
            foreach (string field in UnapprovedTargetAliases)
            {
                if (!row.ContainsColumn(field)) continue;
                errors.Add(new DataValidationError(SchemaTableNames.RelicDef, id, field, SchemaErrorKind.ForbiddenField, DescribeRaw(row, field),
                    $"RelicDef의 '{field}'는 RD-18 승인 필드가 아닙니다. 대상 별칭으로 Heal/부활 검증을 우회할 수 없습니다 (FIX-05)."));
            }

            if (!row.ContainsColumn("effectId")) return;
            string effectId = AsNonEmptyString(row, "effectId");
            if (string.IsNullOrEmpty(effectId))
            {
                errors.Add(new DataValidationError(SchemaTableNames.RelicDef, id, "effectId", SchemaErrorKind.EmptyId, "",
                    "RelicDef effectId가 비어 있습니다."));
                return;
            }

            // HandlerId(Revive 등)는 기존 allowHandlerId:false로 이미 거부된다.
            // Heal: F113 H5 — 조건부 공용 유물의 플레이어 회복은 대상 필드 없이 플레이어로 확정된다.
            // 몬스터 회복을 별도 필드로 표현하는 공식 계약이 없으므로, 미승인 대상 별칭은 위에서 거부하고
            // 순수 Heal EffectDef만 H5 플레이어 회복으로 허용한다.
            if (effectKinds != null && effectKinds.TryGetValue(effectId, out string kind) && kind == "Heal")
            {
                // bare Heal on relic => allowed player heal (H5). Nothing else to do.
            }
        }

        public static void ValidateEncounterContent(string id, DataRow row, string kind, List<DataValidationError> errors)
        {
            if (!string.Equals(kind, "Normal", StringComparison.Ordinal)) return;
            foreach (string field in new[] { "floorEffectId", "grantFloorEffectId", "floorDebuffId" })
            {
                if (!row.ContainsColumn(field)) continue;
                errors.Add(new DataValidationError(SchemaTableNames.EncounterDef, id, field, SchemaErrorKind.RuleInvariantViolation, AsNonEmptyString(row, field) ?? DescribeRaw(row, field),
                    "일반 전투는 층 디버프를 신규 부여할 수 없습니다 (RD-10 D01 / T10-17)."));
            }
            if (!row.ContainsColumn("effectId")) return;
            string effectId = AsNonEmptyString(row, "effectId");
            if (effectId == "CrusadePressure" || (effectId != null && effectId.StartsWith("FD.", StringComparison.Ordinal)))
            {
                errors.Add(new DataValidationError(SchemaTableNames.EncounterDef, id, "effectId", SchemaErrorKind.RuleInvariantViolation, effectId,
                    "일반 전투는 층 디버프를 신규 부여할 수 없습니다 (RD-10 D01 / T10-17)."));
            }
        }

        public static void ValidateEnemyContent(string id, DataRow row, string kind, List<DataValidationError> errors)
        {
            // T6-24 본검증은 RD-18에 rangeType이 없어 BLOCKED. 미승인 별칭은 거부한다.
            RejectUnapprovedAliases(SchemaTableNames.EnemyDef, id, row, errors);
            if (!string.Equals(kind, "Normal", StringComparison.Ordinal)) return;
            if (!row.ContainsColumn("effectId")) return;
            string effectId = AsNonEmptyString(row, "effectId");
            if (effectId == "CrusadePressure")
            {
                errors.Add(new DataValidationError(SchemaTableNames.EnemyDef, id, "effectId", SchemaErrorKind.RuleInvariantViolation, effectId,
                    "일반 적은 층 디버프(성전 압박)를 부여할 수 없습니다 (RD-10 D01 / T10-17)."));
            }
        }

        public static void ValidateBossPatternContent(string id, DataRow row, List<DataValidationError> errors)
        {
            // T6-24 본검증 BLOCKED(스키마에 광역 식별 필드 없음). 임의 isAoe/rangeType 별칭으로 우회·확장 금지.
            RejectUnapprovedAliases(SchemaTableNames.BossPatternDef, id, row, errors);
        }

        private static void RejectUnapprovedAliases(string table, string id, DataRow row, List<DataValidationError> errors)
        {
            foreach (string field in UnapprovedCompanionAliases)
            {
                if (!row.ContainsColumn(field)) continue;
                errors.Add(new DataValidationError(table, id, field, SchemaErrorKind.ForbiddenField, DescribeRaw(row, field),
                    $"'{field}'는 RD-18 승인 필드가 아닙니다. 희생 추가 효과 검증을 우회할 수 없습니다 (RD-08 S02 / FIX-04)."));
            }
            foreach (string field in UnapprovedTargetAliases)
            {
                if (!row.ContainsColumn(field)) continue;
                errors.Add(new DataValidationError(table, id, field, SchemaErrorKind.ForbiddenField, DescribeRaw(row, field),
                    $"'{field}'는 RD-18 승인 필드가 아닙니다 (FIX-04/05)."));
            }
            foreach (string field in new[] { "keywords", "keyword", "isAoe", "actionClass", "rangeClass", "rangeType" })
            {
                if (!row.ContainsColumn(field)) continue;
                errors.Add(new DataValidationError(table, id, field, SchemaErrorKind.ForbiddenField, DescribeRaw(row, field),
                    $"'{field}'는 RD-18 승인 필드가 아닙니다. Echo/광역 검증용 임의 필드를 허용하지 않습니다 (FIX-04, T6-24/T7-27 BLOCKED)."));
            }
        }

        private static bool HasNonEmptyString(DataRow row, string field)
        {
            string value = AsNonEmptyString(row, field);
            return !string.IsNullOrEmpty(value);
        }

        private static string AsNonEmptyString(DataRow row, string field)
        {
            if (!row.TryGetRaw(field, out object raw) || raw == null) return null;
            if (raw is string s)
            {
                s = s.Trim();
                return s.Length == 0 ? null : s;
            }
            // 문자열 외 타입의 effectId/monsterId는 무효
            return null;
        }

        private static string DescribeRaw(DataRow row, string field)
        {
            if (!row.TryGetRaw(field, out object raw) || raw == null) return "<null>";
            if (raw is string s) return s;
            return raw.GetType().Name + ":" + raw;
        }
    }
}
