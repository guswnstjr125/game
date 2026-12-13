using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>
    /// IMP-037C 역사 테스트용 정적 콘텐츠 규칙 (RD-06·07·08·09·10·15·18, FIX-08B).
    /// 승인 필드만 사용한다. keywords/isAoe 등 미승인 별칭은 거부한다.
    /// </summary>
    internal static class DataSchemaContentRules
    {
        private static readonly HashSet<string> UnapprovedTargetAliases = new HashSet<string>(StringComparer.Ordinal)
        {
            "healTarget", "targetKind", "target", "healScope", "targetScope"
        };

        private static readonly HashSet<string> UnapprovedCompanionAliases = new HashSet<string>(StringComparer.Ordinal)
        {
            "companionEffectId", "secondaryEffectId", "bonusEffectId", "rewardEffectId"
        };

        private static readonly HashSet<string> UnapprovedKeywordAliases = new HashSet<string>(StringComparer.Ordinal)
        {
            "keywords", "keyword"
        };

        private static readonly HashSet<string> UnapprovedAoEAliases = new HashSet<string>(StringComparer.Ordinal)
        {
            "isAoe", "rangeClass"
        };

        /// <summary>RD-06 §9·§12 행동 분류 (영문 코드).</summary>
        internal static readonly HashSet<string> ApprovedActionClasses = new HashSet<string>(StringComparer.Ordinal)
        {
            "DirectAttack", "SingleSpecial", "MonsterAoE", "AllAoE", "PlayerOnly",
            "AoEStatus", "StatusApply", "Buff", "Summon", "OtherSpecial", "SelfSide"
        };

        /// <summary>RD-06 §12 범위 유형 (영문 코드).</summary>
        internal static readonly HashSet<string> ApprovedRangeTypes = new HashSet<string>(StringComparer.Ordinal)
        {
            "MonsterAoE", "AllAoE", "PlayerOnly", "SelfMonsters", "SelfAll"
        };

        private static readonly HashSet<string> AoEActionClasses = new HashSet<string>(StringComparer.Ordinal)
        {
            "MonsterAoE", "AllAoE", "PlayerOnly", "AoEStatus", "SelfSide"
        };

        private static readonly HashSet<string> StatusActionsNeedingRange = new HashSet<string>(StringComparer.Ordinal)
        {
            "AoEStatus"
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
                case "Sacrifice": return ClassAbilityRules.Allows(classCode, ClassAbility.Sacrifice);
                case "Fusion": return ClassAbilityRules.Allows(classCode, ClassAbility.Fusion);
                case "Evolution": return ClassAbilityRules.Allows(classCode, ClassAbility.Evolution);
                case "Revive": return ClassAbilityRules.Allows(classCode, ClassAbility.Revive);
                default: return true;
            }
        }

        public static bool AllowsCombatHeal(string classCode) =>
            ClassAbilityRules.Allows(classCode, ClassAbility.CombatHeal);

        public static void ValidateCardContent(
            string id,
            DataRow row,
            string kind,
            Dictionary<string, string> effectKinds,
            Dictionary<string, DataRow> effectRows,
            List<DataValidationError> errors,
            List<DataValidationError> warnings)
        {
            RejectUnapprovedAliases(SchemaTableNames.CardDef, id, row, errors);
            ValidateCardKeywords(id, row, kind, errors);
            ValidateCardEffectRefs(id, row, kind, effectKinds, errors);
            ValidateT740RepeatComboWarning(id, row, kind, effectKinds, effectRows, warnings);

            string classId = row.ContainsColumn("classId") ? row.Str("classId") : "";
            string classCode = ClassCode(classId);

            bool hasSacrifice = false;
            bool hasNonSacrificeCompanion = false;
            int sacrificeRefs = 0;

            foreach (string effectId in EnumerateCardEffectTargets(row))
            {
                if (DataSchemaValidator.IsApprovedHandlerId(effectId))
                {
                    if (!AllowsHandler(classCode, effectId))
                    {
                        errors.Add(new DataValidationError(SchemaTableNames.CardDef, id, "effectId", SchemaErrorKind.RuleInvariantViolation, effectId,
                            $"클래스 '{classCode}'는 HandlerId '{effectId}'를 가질 수 없습니다 (RD-08·09 / T8·T9·T15-06)."));
                    }

                    if (string.Equals(effectId, "Sacrifice", StringComparison.Ordinal))
                    {
                        hasSacrifice = true;
                        sacrificeRefs++;
                    }
                    else
                    {
                        hasNonSacrificeCompanion = true;
                    }
                }
                else if (effectKinds != null && effectKinds.TryGetValue(effectId, out string effectKind))
                {
                    if (effectKind == "Heal" && !AllowsCombatHeal(classCode))
                    {
                        errors.Add(new DataValidationError(SchemaTableNames.CardDef, id, "effectId", SchemaErrorKind.RuleInvariantViolation, effectId,
                            $"클래스 '{classCode}'는 전투 중 전용 회복(Heal)을 가질 수 없습니다 (RD-08 H02 / T8-24·T15-06)."));
                    }

                    // PM-CHECK-01: 복합 효과 단계의 전용 능력도 카드 클래스 권한을 따른다 (RD-08 §4.1·P03·P04).
                    if (effectKind == "Composite" && effectRows != null && effectRows.TryGetValue(effectId, out DataRow compositeRow))
                    {
                        foreach (ClassAbility ability in CompositeEffectSchema.StepAbilities(compositeRow))
                        {
                            if (!ClassAbilityRules.Allows(classCode, ability))
                                errors.Add(new DataValidationError(SchemaTableNames.CardDef, id, "effectId", SchemaErrorKind.RuleInvariantViolation, effectId,
                                    $"클래스 '{classCode}'는 복합 효과의 전용 능력 '{ability}'를 가질 수 없습니다 (RD-08 §4.1·P03·P04)."));
                        }
                    }

                    if (string.Equals(effectKind, "Sacrifice", StringComparison.Ordinal))
                    {
                        hasSacrifice = true;
                        sacrificeRefs++;
                    }
                    else
                    {
                        hasNonSacrificeCompanion = true;
                    }
                }
            }

            // RD08-S02 / FIX-10C: 희생은 Monster+monsterId 소환이거나 effectIds의 비-Sacrifice 공식 추가 효과와 함께만 허용.
            if (hasSacrifice)
            {
                bool monsterSummon = string.Equals(kind, "Monster", StringComparison.Ordinal) && HasNonEmptyString(row, "monsterId");
                if (!monsterSummon)
                {
                    if (sacrificeRefs > 1 && !hasNonSacrificeCompanion)
                    {
                        errors.Add(new DataValidationError(SchemaTableNames.CardDef, id, "effectIds", SchemaErrorKind.RuleInvariantViolation, "Sacrifice",
                            "Sacrifice만 반복 참조하는 카드는 추가 효과로 인정하지 않습니다 (RD-08 S02 / T8-21 / FIX-10C)."));
                    }
                    else if (!hasNonSacrificeCompanion)
                    {
                        errors.Add(new DataValidationError(SchemaTableNames.CardDef, id, "effectId", SchemaErrorKind.RuleInvariantViolation, "Sacrifice",
                            "희생 전용(칸만 비우는) 카드는 허용되지 않습니다. Monster+monsterId 소환이거나 effectIds에 Sacrifice 외 공식 추가 효과가 필요합니다 (RD-08 S02 / T8-21 / FIX-10C)."));
                    }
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
            // RD-18 §6.3: AllyMonsterDef의 복수 특성 effectIds는 MonsterTraitSchema가 형식·권한을 검증한다.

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
            foreach (string field in UnapprovedTargetAliases)
            {
                if (!row.ContainsColumn(field)) continue;
                errors.Add(new DataValidationError(SchemaTableNames.RelicDef, id, field, SchemaErrorKind.ForbiddenField, DescribeRaw(row, field),
                    $"RelicDef의 '{field}'는 RD-18 승인 필드가 아닙니다. 대상 별칭으로 Heal/부활 검증을 우회할 수 없습니다 (FIX-05)."));
            }

            RejectEffectIdsOutsideCardDef(SchemaTableNames.RelicDef, id, row, errors);

            if (!row.ContainsColumn("effectId")) return;
            string effectId = AsNonEmptyString(row, "effectId");
            if (string.IsNullOrEmpty(effectId))
            {
                errors.Add(new DataValidationError(SchemaTableNames.RelicDef, id, "effectId", SchemaErrorKind.EmptyId, "",
                    "RelicDef effectId가 비어 있습니다."));
                return;
            }

            if (effectKinds != null && effectKinds.TryGetValue(effectId, out string kind) && kind == "Heal")
            {
                // F113 H5 bare Heal = player heal.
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
            RejectUnapprovedAliases(SchemaTableNames.EnemyDef, id, row, errors);
            RejectEffectIdsOutsideCardDef(SchemaTableNames.EnemyDef, id, row, errors);
            ValidateActionRangeContract(SchemaTableNames.EnemyDef, id, row, errors);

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
            RejectUnapprovedAliases(SchemaTableNames.BossPatternDef, id, row, errors);
            RejectEffectIdsOutsideCardDef(SchemaTableNames.BossPatternDef, id, row, errors);
            ValidateActionRangeContract(SchemaTableNames.BossPatternDef, id, row, errors);
        }

        /// <summary>
        /// FIX-08B-02: effectId·actionClass·rangeType이 하나라도 있으면 행동 정의로 본다.
        /// 능력치만 있는 EnemyDef 행에는 actionClass를 강제하지 않는다.
        /// </summary>
        internal static void ValidateActionRangeContract(string table, string id, DataRow row, List<DataValidationError> errors)
        {
            bool hasEffect = row.ContainsColumn("effectId");
            bool hasAction = row.ContainsColumn("actionClass");
            bool hasRange = row.ContainsColumn("rangeType");
            if (!hasEffect && !hasAction && !hasRange) return;

            string actionClass = null;
            if (hasAction)
            {
                if (!TryReadRequiredEnumString(table, id, row, "actionClass", ApprovedActionClasses, errors, out actionClass))
                    actionClass = null;
            }
            else
            {
                errors.Add(new DataValidationError(table, id, "actionClass", SchemaErrorKind.MissingRequiredField, "",
                    "행동 정의(effectId 또는 범위 필드가 있는 행)는 actionClass가 필수입니다 (RD06-W01 / T6-24)."));
            }

            string rangeType = null;
            if (hasRange)
            {
                if (!TryReadRequiredEnumString(table, id, row, "rangeType", ApprovedRangeTypes, errors, out rangeType))
                    rangeType = null;
            }

            if (actionClass == null) return;

            bool needsRange = AoEActionClasses.Contains(actionClass) || StatusActionsNeedingRange.Contains(actionClass);
            if (needsRange && rangeType == null)
            {
                errors.Add(new DataValidationError(table, id, "rangeType", SchemaErrorKind.MissingRequiredField, "",
                    $"actionClass '{actionClass}'는 rangeType이 필수입니다 (RD06-W01 / T6-24). 누락을 비광역으로 해석하지 않습니다."));
            }

            if (!needsRange && rangeType != null)
            {
                errors.Add(new DataValidationError(table, id, "rangeType", SchemaErrorKind.RuleInvariantViolation, rangeType,
                    $"actionClass '{actionClass}'에는 rangeType을 둘 수 없습니다 (행동 분류와 범위 모순, RD-06 §12)."));
            }

            if (actionClass != null && rangeType != null && !IsActionRangeConsistent(actionClass, rangeType))
            {
                errors.Add(new DataValidationError(table, id, "rangeType", SchemaErrorKind.RuleInvariantViolation, rangeType,
                    $"actionClass '{actionClass}'와 rangeType '{rangeType}'가 모순됩니다 (RD-06 §12 / T6-24)."));
            }

            // F89 / RD-16·18: 선언 floor 1~2 금지. 실제 Encounter 배치 교차는 ValidateAllAoEPlacementCrossCheck(FIX-10A).
            bool isAllAoE = IsAllAoEAction(actionClass, rangeType);
            if (isAllAoE)
            {
                if (!row.ContainsColumn("floor"))
                {
                    errors.Add(new DataValidationError(table, id, "floor", SchemaErrorKind.MissingRequiredField, "",
                        "전체 광역(AllAoE) 행동은 층별 제한(F89) 검증을 위해 floor가 필수입니다 (RD-18)."));
                }
                else if (TryReadOptionalInt(table, id, row, "floor", 1, 5, errors, out int floor) && floor <= 2)
                {
                    errors.Add(new DataValidationError(table, id, "rangeType", SchemaErrorKind.RuleInvariantViolation, rangeType ?? actionClass,
                        $"1~2층에는 전체 광역을 둘 수 없습니다 (F89 / RD-06 §12 / RD-18)."));
                }
            }
        }

        /// <summary>
        /// FIX-10A: EncounterDef 실제 배치 층과 AllAoE(및 AoEStatus+AllAoE) 선언 floor를 교차 검증한다.
        /// ID/표시 이름으로 층을 추정하지 않으며, 배치를 확인할 수 없으면 오류다.
        /// </summary>
        public static void ValidateAllAoEPlacementCrossCheck(
            IReadOnlyDictionary<string, DataRow> enemyRows,
            IReadOnlyDictionary<string, DataRow> bossPatternRows,
            IReadOnlyDictionary<string, DataRow> encounterRows,
            List<DataValidationError> errors)
        {
            if (errors == null) return;
            var floorsByEnemy = BuildEnemyPlacementFloors(encounterRows);

            if (enemyRows != null)
            {
                foreach (var kv in enemyRows)
                {
                    if (!TryReadAllAoEDeclaredFloor(kv.Value, out int declaredFloor)) continue;
                    ValidateAllAoEAgainstPlacement(
                        SchemaTableNames.EnemyDef, kv.Key, kv.Key, declaredFloor, floorsByEnemy, errors);
                }
            }

            if (bossPatternRows != null)
            {
                foreach (var kv in bossPatternRows)
                {
                    if (!TryReadAllAoEDeclaredFloor(kv.Value, out int declaredFloor)) continue;
                    string bossId = AsNonEmptyString(kv.Value, "bossId");
                    if (string.IsNullOrEmpty(bossId)) continue;
                    ValidateAllAoEAgainstPlacement(
                        SchemaTableNames.BossPatternDef, kv.Key, bossId, declaredFloor, floorsByEnemy, errors);
                }
            }
        }

        private static Dictionary<string, HashSet<int>> BuildEnemyPlacementFloors(
            IReadOnlyDictionary<string, DataRow> encounterRows)
        {
            var map = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);
            if (encounterRows == null) return map;

            foreach (var kv in encounterRows)
            {
                DataRow row = kv.Value;
                if (!TryPeekPositiveInt(row, "floor", out int floor) || floor < 1 || floor > 5)
                    continue;

                AddEncounterEnemyIds(map, row, "enemyIds", floor);
                AddEncounterEnemyIds(map, row, "queueEnemyIds", floor);
            }

            return map;
        }

        private static void AddEncounterEnemyIds(
            Dictionary<string, HashSet<int>> map, DataRow row, string field, int floor)
        {
            if (!row.ContainsColumn(field)) return;
            if (!row.TryGetRaw(field, out object raw) || !(raw is IReadOnlyList<object> list)) return;
            foreach (object item in list)
            {
                if (!(item is string enemyId) || string.IsNullOrWhiteSpace(enemyId)) continue;
                if (!map.TryGetValue(enemyId, out HashSet<int> floors))
                {
                    floors = new HashSet<int>();
                    map[enemyId] = floors;
                }
                floors.Add(floor);
            }
        }

        private static void ValidateAllAoEAgainstPlacement(
            string table,
            string recordId,
            string placementEnemyId,
            int declaredFloor,
            Dictionary<string, HashSet<int>> floorsByEnemy,
            List<DataValidationError> errors)
        {
            if (!floorsByEnemy.TryGetValue(placementEnemyId, out HashSet<int> actual) || actual == null || actual.Count == 0)
            {
                errors.Add(new DataValidationError(table, recordId, "floor", SchemaErrorKind.RuleInvariantViolation,
                    declaredFloor.ToString(CultureInfo.InvariantCulture),
                    $"전체 광역(AllAoE)의 실제 배치 층을 EncounterDef에서 확인할 수 없습니다. ID/이름으로 추정하지 않습니다 (F89 / FIX-10A). enemyId={placementEnemyId}"));
                return;
            }

            if (actual.Any(f => f <= 2))
            {
                string floors = string.Join(",", actual.OrderBy(f => f));
                errors.Add(new DataValidationError(table, recordId, "rangeType", SchemaErrorKind.RuleInvariantViolation, "AllAoE",
                    $"1~2층 실제 배치에는 전체 광역을 둘 수 없습니다 (F89 / RD-06 §12 / FIX-10A). 배치층=[{floors}]"));
            }

            if (!actual.Contains(declaredFloor))
            {
                string floors = string.Join(",", actual.OrderBy(f => f));
                errors.Add(new DataValidationError(table, recordId, "floor", SchemaErrorKind.RuleInvariantViolation,
                    declaredFloor.ToString(CultureInfo.InvariantCulture),
                    $"AllAoE 선언 floor={declaredFloor}가 EncounterDef 실제 배치 층 [{floors}]과 일치하지 않습니다 (F89 / FIX-10A)."));
            }
        }

        private static bool TryReadAllAoEDeclaredFloor(DataRow row, out int declaredFloor)
        {
            declaredFloor = 0;
            string actionClass = row.ContainsColumn("actionClass") ? AsNonEmptyString(row, "actionClass") : null;
            string rangeType = row.ContainsColumn("rangeType") ? AsNonEmptyString(row, "rangeType") : null;
            if (!IsAllAoEAction(actionClass, rangeType)) return false;
            return TryPeekPositiveInt(row, "floor", out declaredFloor) && declaredFloor >= 1 && declaredFloor <= 5;
        }

        private static bool IsAllAoEAction(string actionClass, string rangeType)
        {
            return actionClass == "AllAoE" || rangeType == "AllAoE"
                || (actionClass == "AoEStatus" && rangeType == "AllAoE");
        }

        private static bool TryPeekPositiveInt(DataRow row, string field, out int value)
        {
            value = 0;
            if (!row.ContainsColumn(field)) return false;
            if (!row.TryGetRaw(field, out object raw) || !(raw is double d) || double.IsNaN(d) || double.IsInfinity(d))
                return false;
            if (Math.Floor(d) != d) return false;
            value = (int)d;
            return true;
        }

        private static bool IsActionRangeConsistent(string actionClass, string rangeType)
        {
            switch (actionClass)
            {
                case "MonsterAoE": return rangeType == "MonsterAoE";
                case "AllAoE": return rangeType == "AllAoE";
                case "PlayerOnly": return rangeType == "PlayerOnly";
                case "AoEStatus": return rangeType == "MonsterAoE" || rangeType == "AllAoE";
                case "SelfSide": return rangeType == "SelfMonsters" || rangeType == "SelfAll";
                default: return false;
            }
        }

        private static void ValidateCardKeywords(string id, DataRow row, string kind, List<DataValidationError> errors)
        {
            bool exhaust = false, ethereal = false, echo = false;
            if (row.ContainsColumn("exhaust") && !TryReadOptionalBool(SchemaTableNames.CardDef, id, row, "exhaust", errors, out exhaust))
                return;
            if (row.ContainsColumn("ethereal") && !TryReadOptionalBool(SchemaTableNames.CardDef, id, row, "ethereal", errors, out ethereal))
                return;
            if (row.ContainsColumn("echo") && !TryReadOptionalBool(SchemaTableNames.CardDef, id, row, "echo", errors, out echo))
                return;

            if (echo && !string.Equals(kind, "Skill", StringComparison.Ordinal))
            {
                errors.Add(new DataValidationError(SchemaTableNames.CardDef, id, "echo", SchemaErrorKind.RuleInvariantViolation, "true",
                    $"Echo는 Skill 카드만 허용합니다 (RD07-Y02 / U07-4 / T7-27). kind={kind}"));
            }

            _ = exhaust;
            _ = ethereal;
        }

        private static void ValidateCardEffectRefs(
            string id,
            DataRow row,
            string kind,
            Dictionary<string, string> effectKinds,
            List<DataValidationError> errors)
        {
            bool hasId = row.ContainsColumn("effectId");
            bool hasIds = row.ContainsColumn("effectIds");
            if (hasId && hasIds)
            {
                errors.Add(new DataValidationError(SchemaTableNames.CardDef, id, "effectIds", SchemaErrorKind.RuleInvariantViolation, "effectId+effectIds",
                    "effectId와 effectIds를 동시에 지정할 수 없습니다 (RD-18 FIX-08B-03)."));
            }

            if (hasIds)
            {
                if (!TryReadNonEmptyStringArray(SchemaTableNames.CardDef, id, row, "effectIds", errors, out var ids))
                    return;
                foreach (string target in ids)
                {
                    if (DataSchemaValidator.IsApprovedHandlerId(target)) continue;
                    if (effectKinds == null || !effectKinds.ContainsKey(target))
                    {
                        errors.Add(new DataValidationError(SchemaTableNames.CardDef, id, "effectIds", SchemaErrorKind.MissingReference, target,
                            $"effectIds 요소 '{target}'가 EffectDef나 승인 HandlerId가 아닙니다."));
                    }
                }
            }

            if (string.Equals(kind, "Skill", StringComparison.Ordinal) && !hasId && !hasIds)
            {
                errors.Add(new DataValidationError(SchemaTableNames.CardDef, id, "effectId", SchemaErrorKind.MissingRequiredField, "",
                    "스킬 카드는 effectId 또는 effectIds가 필수입니다 (RD-18 §5 / FIX-08B-03)."));
            }
        }

        /// <summary>
        /// RD07-O12 / T7-40: 비용 ≤ 크리스탈 획득량이고 Draw가 있으며 Exhaust가 아닌 카드 → 경고.
        /// amount가 누락되어 판정할 수 없으면 별도 판정 불가 경고를 남긴다(수치 발명 금지, FIX-10B).
        /// </summary>
        private static void ValidateT740RepeatComboWarning(
            string id,
            DataRow row,
            string kind,
            Dictionary<string, string> effectKinds,
            Dictionary<string, DataRow> effectRows,
            List<DataValidationError> warnings)
        {
            if (warnings == null) return;
            if (!string.Equals(kind, "Skill", StringComparison.Ordinal) && !string.Equals(kind, "Curse", StringComparison.Ordinal))
                return;

            bool exhaust = row.ContainsColumn("exhaust") && row.Bool("exhaust");
            if (exhaust) return;

            if (!row.ContainsColumn("cost") || !row.TryGetRaw("cost", out object costRaw) || !(costRaw is double costD))
                return;
            int cost = (int)Math.Round(costD);

            bool hasDraw = false;
            bool sawCrystalGain = false;
            bool amountMissing = false;
            int? crystalGain = null;
            foreach (string effectId in EnumerateCardEffectTargets(row))
            {
                if (effectKinds == null || !effectKinds.TryGetValue(effectId, out string ekind)) continue;
                if (ekind == "Draw") hasDraw = true;
                if (ekind == "CrystalGain")
                {
                    sawCrystalGain = true;
                    if (effectRows == null || !effectRows.TryGetValue(effectId, out DataRow erow) || !erow.ContainsColumn("amount"))
                    {
                        amountMissing = true;
                        continue;
                    }
                    if (!erow.TryGetRaw("amount", out object amtRaw) || !(amtRaw is double amtD) || Math.Floor(amtD) != amtD)
                    {
                        // 잘못된 amount 자료형/범위는 기존 스키마 오류 경로에 맡긴다.
                        return;
                    }
                    int amt = (int)amtD;
                    crystalGain = (crystalGain ?? 0) + amt;
                }
            }

            if (hasDraw && amountMissing)
            {
                warnings.Add(new DataValidationError(SchemaTableNames.CardDef, id, "effectIds", SchemaErrorKind.RuleInvariantViolation,
                    "CrystalGain.amount missing",
                    "T7-40 판정 불가: Draw+CrystalGain 반복 조합이지만 CrystalGain.amount가 없어 한도를 판정할 수 없습니다 (RD07-O12 / FIX-10B)."));
                return;
            }

            if (hasDraw && sawCrystalGain && crystalGain.HasValue && cost <= crystalGain.Value)
            {
                warnings.Add(new DataValidationError(SchemaTableNames.CardDef, id, "effectIds", SchemaErrorKind.RuleInvariantViolation,
                    $"cost={cost},crystalGain={crystalGain.Value}",
                    "0비용·드로우·크리스탈 획득 반복 조합 후보입니다 (RD07-O12 / T7-40 경고)."));
            }
        }

        private static IEnumerable<string> EnumerateCardEffectTargets(DataRow row)
        {
            if (row.ContainsColumn("effectId"))
            {
                string one = AsNonEmptyString(row, "effectId");
                if (!string.IsNullOrEmpty(one)) yield return one;
                yield break;
            }
            if (!row.ContainsColumn("effectIds")) yield break;
            if (!row.TryGetRaw("effectIds", out object raw) || !(raw is IReadOnlyList<object> list)) yield break;
            foreach (object item in list)
            {
                if (item is string s && !string.IsNullOrWhiteSpace(s)) yield return s;
            }
        }

        private static void RejectEffectIdsOutsideCardDef(string table, string id, DataRow row, List<DataValidationError> errors)
        {
            if (!row.ContainsColumn("effectIds")) return;
            errors.Add(new DataValidationError(table, id, "effectIds", SchemaErrorKind.ForbiddenField, DescribeRaw(row, "effectIds"),
                "effectIds는 CardDef 전용입니다. 다른 테이블에서 클래스/콘텐츠 제한을 우회할 수 없습니다 (RD-18 / FIX-10D)."));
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
            foreach (string field in UnapprovedKeywordAliases)
            {
                if (!row.ContainsColumn(field)) continue;
                errors.Add(new DataValidationError(table, id, field, SchemaErrorKind.ForbiddenField, DescribeRaw(row, field),
                    $"'{field}'는 RD-18 승인 필드가 아닙니다. CardDef는 exhaust/ethereal/echo bool을 사용합니다 (FIX-08B-01)."));
            }
            foreach (string field in UnapprovedAoEAliases)
            {
                if (!row.ContainsColumn(field)) continue;
                errors.Add(new DataValidationError(table, id, field, SchemaErrorKind.ForbiddenField, DescribeRaw(row, field),
                    $"'{field}'는 RD-18 승인 필드가 아닙니다. actionClass/rangeType을 사용합니다 (FIX-08B-02)."));
            }
        }

        private static bool TryReadOptionalBool(
            string table, string id, DataRow row, string field, List<DataValidationError> errors, out bool value)
        {
            value = false;
            if (!row.TryGetRaw(field, out object raw) || raw == null)
            {
                errors.Add(new DataValidationError(table, id, field, SchemaErrorKind.InvalidType, "null",
                    $"필드 '{field}'는 JSON boolean이어야 합니다 (null 금지, 기본값은 필드 생략)."));
                return false;
            }
            if (!(raw is bool b))
            {
                errors.Add(new DataValidationError(table, id, field, SchemaErrorKind.InvalidType, DescribeRaw(row, field),
                    $"필드 '{field}'는 JSON boolean만 허용합니다 (문자열·숫자 묵시 변환 금지)."));
                return false;
            }
            value = b;
            return true;
        }

        private static bool TryReadRequiredEnumString(
            string table, string id, DataRow row, string field, HashSet<string> allowed,
            List<DataValidationError> errors, out string value)
        {
            value = null;
            if (!row.TryGetRaw(field, out object raw) || raw == null)
            {
                errors.Add(new DataValidationError(table, id, field, SchemaErrorKind.MissingRequiredField, "null",
                    $"필수 필드 '{field}'가 누락되었습니다."));
                return false;
            }
            if (!(raw is string s) || string.IsNullOrWhiteSpace(s))
            {
                errors.Add(new DataValidationError(table, id, field, SchemaErrorKind.InvalidType, DescribeRaw(row, field),
                    $"필드 '{field}'는 비어 있지 않은 문자열 열거형이어야 합니다."));
                return false;
            }
            if (!allowed.Contains(s))
            {
                errors.Add(new DataValidationError(table, id, field, SchemaErrorKind.InvalidEnum, s,
                    $"필드 '{field}' 값 '{s}'는 허용 열거형이 아닙니다 (RD-06 §12)."));
                return false;
            }
            value = s;
            return true;
        }

        private static bool TryReadOptionalInt(
            string table, string id, DataRow row, string field, int min, int max,
            List<DataValidationError> errors, out int value)
        {
            value = 0;
            if (!row.TryGetRaw(field, out object raw) || raw == null)
            {
                errors.Add(new DataValidationError(table, id, field, SchemaErrorKind.MissingRequiredField, "null",
                    $"필드 '{field}'가 누락되었습니다."));
                return false;
            }
            if (!(raw is double d) || Math.Floor(d) != d)
            {
                errors.Add(new DataValidationError(table, id, field, SchemaErrorKind.InvalidType, DescribeRaw(row, field),
                    $"필드 '{field}'는 정수여야 합니다."));
                return false;
            }
            int parsed = (int)d;
            if (parsed < min || parsed > max)
            {
                errors.Add(new DataValidationError(table, id, field, SchemaErrorKind.OutOfRange, parsed.ToString(CultureInfo.InvariantCulture),
                    $"필드 '{field}' 값 {parsed}가 허용 범위 [{min}, {max}] 밖입니다."));
                return false;
            }
            value = parsed;
            return true;
        }

        private static bool TryReadNonEmptyStringArray(
            string table, string id, DataRow row, string field, List<DataValidationError> errors, out List<string> values)
        {
            values = new List<string>();
            if (!row.TryGetRaw(field, out object raw) || raw == null)
            {
                errors.Add(new DataValidationError(table, id, field, SchemaErrorKind.MissingRequiredField, "null",
                    $"필수 배열 필드 '{field}'가 누락되었습니다."));
                return false;
            }
            if (!(raw is IReadOnlyList<object> list))
            {
                errors.Add(new DataValidationError(table, id, field, SchemaErrorKind.InvalidType, DescribeRaw(row, field),
                    $"필드 '{field}'는 배열이어야 합니다."));
                return false;
            }
            if (list.Count == 0)
            {
                errors.Add(new DataValidationError(table, id, field, SchemaErrorKind.OutOfRange, "[]",
                    $"배열 필드 '{field}'는 비어 있을 수 없습니다."));
                return false;
            }
            bool ok = true;
            for (int i = 0; i < list.Count; i++)
            {
                if (!(list[i] is string s) || string.IsNullOrWhiteSpace(s))
                {
                    errors.Add(new DataValidationError(table, id, $"{field}[{i}]", SchemaErrorKind.InvalidType, DescribeRaw(row, field),
                        "effectIds 요소는 비어 있지 않은 문자열이어야 합니다."));
                    ok = false;
                }
                else values.Add(s);
            }
            return ok;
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
            return null;
        }

        private static string DescribeRaw(DataRow row, string field)
        {
            if (!row.TryGetRaw(field, out object raw) || raw == null) return "<null>";
            if (raw is string s) return s;
            if (raw is bool b) return b ? "true" : "false";
            return raw.GetType().Name + ":" + raw;
        }
    }
}
