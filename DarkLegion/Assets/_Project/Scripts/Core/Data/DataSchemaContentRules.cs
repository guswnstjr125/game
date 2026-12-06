using System;
using System.Collections.Generic;
using System.Globalization;

namespace DarkLegion.Core
{
    /// <summary>
    /// IMP-037C 역사 테스트용 정적 콘텐츠 규칙 (RD-07·08·09·10·15·18).
    /// 승인된 HandlerId·EffectDef kind와 기존/선택 필드만 사용한다. 새 필수 스키마 필드는 만들지 않는다.
    /// </summary>
    internal static class DataSchemaContentRules
    {
        private static readonly HashSet<string> ApprovedRangeTypes = new HashSet<string>(StringComparer.Ordinal)
        {
            "MonsterAoE", "FullAoE", "PlayerOnly"
        };

        private static readonly HashSet<string> AoEMarkers = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "AoE", "Area", "AllTargets", "MonsterAoE", "FullAoE", "All", "Splash"
        };

        private static readonly HashSet<string> MonsterHealTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Ally", "Monster", "AllyMonster", "Allies", "AllAllies"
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
            string classId = row.ContainsColumn("classId") ? row.Str("classId") : "";
            string classCode = ClassCode(classId);
            string effectId = row.ContainsColumn("effectId") ? AsString(row, "effectId") : null;

            if (HasKeyword(row, "Echo") && kind == "Monster")
            {
                errors.Add(new DataValidationError(SchemaTableNames.CardDef, id, "keywords", SchemaErrorKind.UnsupportedContent, "Echo",
                    "Echo 키워드는 몬스터 카드에 둘 수 없습니다 (RD-07 U07-4 / T7-27)."));
            }

            if (!string.IsNullOrEmpty(effectId) && DataSchemaValidator.IsApprovedHandlerId(effectId))
            {
                if (!AllowsHandler(classCode, effectId))
                {
                    errors.Add(new DataValidationError(SchemaTableNames.CardDef, id, "effectId", SchemaErrorKind.RuleInvariantViolation, effectId,
                        $"클래스 '{classCode}'는 HandlerId '{effectId}'를 가질 수 없습니다 (RD-08·09 / T8·T9·T15-06)."));
                }

                if (effectId == "Sacrifice")
                {
                    bool hasCompanion = row.ContainsColumn("companionEffectId") || row.ContainsColumn("secondaryEffectId")
                        || row.ContainsColumn("bonusEffectId") || row.ContainsColumn("rewardEffectId");
                    bool monsterSummon = kind == "Monster" && row.ContainsColumn("monsterId");
                    if (!hasCompanion && !monsterSummon)
                    {
                        errors.Add(new DataValidationError(SchemaTableNames.CardDef, id, "effectId", SchemaErrorKind.RuleInvariantViolation, "Sacrifice",
                            "희생 전용(칸만 비우는) 카드는 허용되지 않습니다. 희생 외 효과가 필요합니다 (RD-08 S02 / T8-21)."));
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

            if (row.ContainsColumn("cost") && row.IsNumber("cost"))
            {
                int cost = row.Int("cost");
                bool hasDraw = EffectKindIs(effectId, effectKinds, "Draw")
                    || PositiveNumber(row, "draw") || PositiveNumber(row, "drawCount");
                int crystalGain = 0;
                bool hasCrystal = EffectKindIs(effectId, effectKinds, "CrystalGain");
                if (hasCrystal) crystalGain = Math.Max(crystalGain, 1);
                if (PositiveNumber(row, "crystalGain", out int cg)) { hasCrystal = true; crystalGain = Math.Max(crystalGain, cg); }

                if (effectRows != null && !string.IsNullOrEmpty(effectId) && effectRows.TryGetValue(effectId, out DataRow effectRow))
                {
                    if (PositiveNumber(effectRow, "draw") || PositiveNumber(effectRow, "drawCount")) hasDraw = true;
                    if (PositiveNumber(effectRow, "crystalGain", out int eg)) { hasCrystal = true; crystalGain = Math.Max(crystalGain, eg); }
                    if (EffectKindIs(effectId, effectKinds, "CrystalGain") && PositiveNumber(effectRow, "amount", out int am))
                    { hasCrystal = true; crystalGain = Math.Max(crystalGain, am); }
                    if (EffectKindIs(effectId, effectKinds, "Draw") && PositiveNumber(effectRow, "amount", out _)) hasDraw = true;
                }

                if (TryGetObjectList(row, "effectIds", out var effectIds) && effectKinds != null)
                {
                    foreach (object item in effectIds)
                    {
                        string eid = item as string;
                        if (string.IsNullOrEmpty(eid)) continue;
                        if (!effectKinds.TryGetValue(eid, out string ek)) continue;
                        if (ek == "Draw") hasDraw = true;
                        if (ek == "CrystalGain") { hasCrystal = true; crystalGain = Math.Max(crystalGain, 1); }
                    }
                }

                if (hasDraw && hasCrystal && cost <= crystalGain)
                {
                    warnings.Add(new DataValidationError(SchemaTableNames.CardDef, id, "cost", SchemaErrorKind.RuleInvariantViolation,
                        cost.ToString(CultureInfo.InvariantCulture),
                        "0비용·드로우·크리스탈 획득 반복 조합입니다. 콘텐츠 검사 경고 (RD-07 O12 / T7-40)."));
                }
            }

            ValidateOptionalAoERange(SchemaTableNames.CardDef, id, row, errors);
        }

        public static void ValidateAllyMonsterContent(
            string id,
            DataRow row,
            Dictionary<string, string> effectKinds,
            List<DataValidationError> errors)
        {
            string classCode = ClassCode(row.ContainsColumn("classId") ? row.Str("classId") : "");
            string effectId = row.ContainsColumn("effectId") ? AsString(row, "effectId") : null;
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
            if (!row.ContainsColumn("effectId")) return;
            string effectId = AsString(row, "effectId");
            if (string.IsNullOrEmpty(effectId) || effectKinds == null || !effectKinds.TryGetValue(effectId, out string kind) || kind != "Heal")
                return;

            string target = null;
            foreach (string field in new[] { "healTarget", "targetKind", "target" })
            {
                if (!row.ContainsColumn(field)) continue;
                target = AsString(row, field);
                break;
            }
            if (!string.IsNullOrEmpty(target) && MonsterHealTargets.Contains(target))
            {
                errors.Add(new DataValidationError(SchemaTableNames.RelicDef, id, "effectId", SchemaErrorKind.RuleInvariantViolation, effectId,
                    "공용 유물의 아군 몬스터 회복은 G4 위반입니다 (RD-08 / T8-25)."));
            }
        }

        public static void ValidateEncounterContent(string id, DataRow row, string kind, List<DataValidationError> errors)
        {
            if (!string.Equals(kind, "Normal", StringComparison.Ordinal)) return;
            foreach (string field in new[] { "floorEffectId", "grantFloorEffectId", "floorDebuffId" })
            {
                if (!row.ContainsColumn(field)) continue;
                errors.Add(new DataValidationError(SchemaTableNames.EncounterDef, id, field, SchemaErrorKind.RuleInvariantViolation, AsString(row, field),
                    "일반 전투는 층 디버프를 신규 부여할 수 없습니다 (RD-10 D01 / T10-17)."));
            }
            if (!row.ContainsColumn("effectId")) return;
            string effectId = AsString(row, "effectId");
            if (effectId == "CrusadePressure" || (effectId != null && effectId.StartsWith("FD.", StringComparison.Ordinal)))
            {
                errors.Add(new DataValidationError(SchemaTableNames.EncounterDef, id, "effectId", SchemaErrorKind.RuleInvariantViolation, effectId,
                    "일반 전투는 층 디버프를 신규 부여할 수 없습니다 (RD-10 D01 / T10-17)."));
            }
        }

        public static void ValidateEnemyContent(string id, DataRow row, string kind, List<DataValidationError> errors)
        {
            ValidateOptionalAoERange(SchemaTableNames.EnemyDef, id, row, errors);
            if (!string.Equals(kind, "Normal", StringComparison.Ordinal)) return;
            if (!row.ContainsColumn("effectId")) return;
            string effectId = AsString(row, "effectId");
            if (effectId == "CrusadePressure")
            {
                errors.Add(new DataValidationError(SchemaTableNames.EnemyDef, id, "effectId", SchemaErrorKind.RuleInvariantViolation, effectId,
                    "일반 적은 층 디버프(성전 압박)를 부여할 수 없습니다 (RD-10 D01 / T10-17)."));
            }
        }

        public static void ValidateBossPatternContent(string id, DataRow row, List<DataValidationError> errors)
        {
            ValidateOptionalAoERange(SchemaTableNames.BossPatternDef, id, row, errors);
        }

        private static void ValidateOptionalAoERange(string table, string id, DataRow row, List<DataValidationError> errors)
        {
            bool markedAoe = false;
            if (row.ContainsColumn("isAoe") && row.Bool("isAoe")) markedAoe = true;
            if (row.ContainsColumn("isAoe") && row.IsNumber("isAoe") && row.Int("isAoe") == 1) markedAoe = true;
            if (row.ContainsColumn("actionClass"))
            {
                string ac = AsString(row, "actionClass");
                if (!string.IsNullOrEmpty(ac) && AoEMarkers.Contains(ac)) markedAoe = true;
            }
            if (row.ContainsColumn("rangeClass"))
            {
                string rc = AsString(row, "rangeClass");
                if (!string.IsNullOrEmpty(rc) && AoEMarkers.Contains(rc)) markedAoe = true;
            }

            if (row.ContainsColumn("rangeType"))
            {
                string rt = AsString(row, "rangeType");
                if (string.IsNullOrEmpty(rt))
                {
                    errors.Add(new DataValidationError(table, id, "rangeType", SchemaErrorKind.MissingRequiredField, "",
                        "광역 데이터의 범위 유형(rangeType)이 비어 있습니다 (RD-06 W01 / T6-24)."));
                }
                else if (!ApprovedRangeTypes.Contains(rt))
                {
                    errors.Add(new DataValidationError(table, id, "rangeType", SchemaErrorKind.InvalidEnum, rt,
                        "승인되지 않은 범위 유형입니다 (MonsterAoE/FullAoE/PlayerOnly, RD-06 §12)."));
                }
            }
            else if (markedAoe)
            {
                errors.Add(new DataValidationError(table, id, "rangeType", SchemaErrorKind.MissingRequiredField, "",
                    "광역 데이터에 범위 유형(rangeType)이 없습니다 (RD-06 W01 / T6-24)."));
            }
        }

        private static bool EffectKindIs(string effectId, Dictionary<string, string> effectKinds, string kind) =>
            !string.IsNullOrEmpty(effectId) && effectKinds != null && effectKinds.TryGetValue(effectId, out string k) && k == kind;

        private static bool HasKeyword(DataRow row, string keyword)
        {
            if (TryGetObjectList(row, "keywords", out var list))
            {
                foreach (object item in list)
                {
                    if (item is string s && string.Equals(s, keyword, StringComparison.Ordinal)) return true;
                }
            }
            if (row.ContainsColumn("keyword"))
            {
                string k = AsString(row, "keyword");
                if (string.Equals(k, keyword, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private static bool PositiveNumber(DataRow row, string field) => PositiveNumber(row, field, out _);

        private static bool PositiveNumber(DataRow row, string field, out int value)
        {
            value = 0;
            if (!row.ContainsColumn(field) || !row.IsNumber(field)) return false;
            value = row.Int(field);
            return value > 0;
        }

        private static bool TryGetObjectList(DataRow row, string field, out IList<object> list)
        {
            list = null;
            if (!row.TryGetRaw(field, out object raw) || raw == null) return false;
            if (raw is IList<object> mutable)
            {
                list = mutable;
                return true;
            }
            if (raw is IReadOnlyList<object> readOnly)
            {
                list = new List<object>(readOnly);
                return true;
            }
            return false;
        }

        private static string AsString(DataRow row, string field)
        {
            if (!row.TryGetRaw(field, out object raw) || raw == null) return "";
            return raw as string ?? row.Str(field);
        }
    }
}
