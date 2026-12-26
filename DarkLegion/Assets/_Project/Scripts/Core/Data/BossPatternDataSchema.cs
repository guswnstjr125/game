using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>
    /// RD-18 §6.13 공식 보스 5종·BossPatternDef 5종·EFF.BOSS 2종 정적 데이터 계약 (IMP-041B, D-1~D-4, FIX-01~09, PM-01~06).
    /// DataSchemaValidator(전체 카탈로그)와 CatalogStagingValidator(staging)가 함께 쓰며,
    /// Python tools/check_catalog_staging.py의 보스 검증 함수와 1:1 동치 판정을 유지한다.
    /// 정적 데이터·스키마·참조 계약만 담당한다. 실제 보스 전투 실행과 BossPatternDef→BossStep 변환은
    /// BOSS-RT-01~05 (OWNER-UNRESOLVED, IMP-041C 직후 통합 검토·IMP-044 전 해결) 책임이다.
    /// </summary>
    public static class BossPatternDataSchema
    {
        internal const string BossDomain = "bosses.xlsx";
        internal const string PatternPrefix = "BP.BOSS.";
        internal const string EffectPrefix = "EFF.BOSS.";
        internal const string B2PoisonEffect = EffectPrefix + "B2_POISON";
        internal const string B5AoEEffect = EffectPrefix + "B5_AOE";
        internal const string OfficialKind = "OfficialCycle";
        internal const string LegacyKind = "Cycle";

        private static readonly HashSet<string> OfficialCycleOnlyTopFields = new HashSet<string>(StringComparer.Ordinal)
        {
            "postStepsRepeat", "recoveryRule", "phaseMode",
            "phaseTransitionHpThreshold", "phaseHandlerId",
            "phase2EffectId", "phase2ActionClass", "phase2RangeType", "phase2ReplacePolicy",
            "steps",
        };

        private static readonly HashSet<string> TwoPhaseConditionalFields = new HashSet<string>(StringComparer.Ordinal)
        {
            "phaseTransitionCount", "phaseTransitionHpThreshold", "phaseHandlerId",
            "phase2EffectId", "phase2ActionClass", "phase2RangeType", "phase2ReplacePolicy",
        };

        private static readonly HashSet<string> LegacyTopActionFields = new HashSet<string>(StringComparer.Ordinal)
        {
            "effectId", "actionClass", "rangeType", "curseCardId",
        };

        private static readonly HashSet<string> ForbiddenNestedFields = new HashSet<string>(
            EnemyDataSchema.EnemyOnlyFields.Concat(new[]
            {
                "effectIds", "taunt", "note", "keywords", "keyword", "isAoe", "rangeClass",
                "healTarget", "targetKind", "target", "healScope", "targetScope",
                "companionEffectId", "secondaryEffectId", "bonusEffectId", "rewardEffectId",
            }),
            StringComparer.Ordinal);

        private static readonly Dictionary<string, HashSet<string>> AllowedKeysByStepKind =
            new Dictionary<string, HashSet<string>>(StringComparer.Ordinal)
            {
                ["BasicAttack"] = new HashSet<string>(StringComparer.Ordinal) { "step", "stepKind", "actionClass" },
                ["DirectAttackWithEffect"] = new HashSet<string>(StringComparer.Ordinal) { "step", "stepKind", "actionClass", "effectId" },
                ["Summon"] = new HashSet<string>(StringComparer.Ordinal) { "step", "stepKind", "actionClass", "spawnEnemyId", "spawnCount", "spawnCombatLimit" },
                ["CreateCurse"] = new HashSet<string>(StringComparer.Ordinal)
                {
                    "step", "stepKind", "actionClass", "handlerId", "curseCardId",
                    "createCount", "curseDestination", "curseBattleSafetyCap",
                },
                ["ExecuteAttack"] = new HashSet<string>(StringComparer.Ordinal)
                {
                    "step", "stepKind", "actionClass", "handlerId",
                    "executeThresholdNum", "executeThresholdDen", "executeEligibleTarget", "executeFallbackAction",
                },
                ["PhaseAoE"] = new HashSet<string>(StringComparer.Ordinal)
                {
                    "step", "stepKind", "actionClass", "rangeType", "effectId",
                    "requiredPhase", "discardIfPhasePassed",
                },
            };

        private sealed class BossEnemySpec
        {
            public readonly string DisplayName;
            public readonly int Floor, Hp, Atk, Def;
            public BossEnemySpec(string name, int floor, int hp, int atk, int def)
            {
                DisplayName = name; Floor = floor; Hp = hp; Atk = atk; Def = def;
            }
        }

        private sealed class BossPatternSpec
        {
            public readonly string DisplayName, BossId, SummonEnemyId;
            public readonly int Floor, SummonStep;
            public readonly bool TwoPhase;
            public readonly Dictionary<int, Dictionary<string, object>> Steps;
            public BossPatternSpec(string name, string bossId, int floor, bool twoPhase, int summonStep, string summonEnemyId,
                Func<int, Dictionary<string, object>> custom)
            {
                DisplayName = name; BossId = bossId; Floor = floor; TwoPhase = twoPhase;
                SummonStep = summonStep; SummonEnemyId = summonEnemyId;
                Steps = new Dictionary<int, Dictionary<string, object>>();
                for (int s = 1; s <= 10; s++)
                {
                    Steps[s] = custom(s) ?? new Dictionary<string, object>(StringComparer.Ordinal)
                    {
                        ["step"] = s, ["stepKind"] = "BasicAttack", ["actionClass"] = "DirectAttack",
                    };
                }
            }
        }

        private static Dictionary<string, object> PoisonStep(int s) => new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["step"] = s, ["stepKind"] = "DirectAttackWithEffect", ["actionClass"] = "DirectAttack",
            ["effectId"] = B2PoisonEffect,
        };

        private static Dictionary<string, object> SummonStepOf(int s, string spawn) => new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["step"] = s, ["stepKind"] = "Summon", ["actionClass"] = "Summon",
            ["spawnEnemyId"] = spawn, ["spawnCount"] = 1, ["spawnCombatLimit"] = 1,
        };

        private static Dictionary<string, object> CurseStep(int s) => new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["step"] = s, ["stepKind"] = "CreateCurse", ["actionClass"] = "OtherSpecial",
            ["handlerId"] = "CreateBattleCurse", ["curseCardId"] = SchemaInvariants.BattleGeneratedCurseId,
            ["createCount"] = 1, ["curseDestination"] = "DiscardPile", ["curseBattleSafetyCap"] = 3,
        };

        private static Dictionary<string, object> ExecuteStep(int s) => new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["step"] = s, ["stepKind"] = "ExecuteAttack", ["actionClass"] = "DirectAttack",
            ["handlerId"] = "Execute", ["executeThresholdNum"] = 1, ["executeThresholdDen"] = 2,
            ["executeEligibleTarget"] = "AllyMonsterOnly", ["executeFallbackAction"] = "BasicAttack",
        };

        private static Dictionary<string, object> PhaseAoEStep(int s) => new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["step"] = s, ["stepKind"] = "PhaseAoE", ["actionClass"] = "AllAoE", ["rangeType"] = "AllAoE",
            ["effectId"] = B5AoEEffect, ["requiredPhase"] = 1, ["discardIfPhasePassed"] = true,
        };

        private static readonly Dictionary<string, BossEnemySpec> OfficialBosses = new Dictionary<string, BossEnemySpec>(StringComparer.Ordinal)
        {
            ["RD16-B1"] = new BossEnemySpec("묘지 파수꾼", 1, 28, 3, 1),
            ["RD16-B2"] = new BossEnemySpec("독림의 어미", 2, 35, 8, 1),
            ["RD16-B3"] = new BossEnemySpec("성소의 저주술사", 3, 40, 9, 1),
            ["RD16-B4"] = new BossEnemySpec("타락한 심판관", 4, 46, 10, 1),
            ["RD16-B5"] = new BossEnemySpec("심연의 왕", 5, 55, 10, 1),
        };

        private static readonly Dictionary<string, BossPatternSpec> OfficialPatterns = new Dictionary<string, BossPatternSpec>(StringComparer.Ordinal)
        {
            ["BP.BOSS.B1"] = new BossPatternSpec("묘지 파수꾼 패턴", "RD16-B1", 1, false, 5, "RD16-N13",
                s => s == 5 ? SummonStepOf(5, "RD16-N13") : null),
            ["BP.BOSS.B2"] = new BossPatternSpec("독림의 어미 패턴", "RD16-B2", 2, false, 5, "RD16-N21",
                s => s == 1 || s == 3 ? PoisonStep(s) : s == 5 ? SummonStepOf(5, "RD16-N21") : null),
            ["BP.BOSS.B3"] = new BossPatternSpec("성소의 저주술사 패턴", "RD16-B3", 3, false, 5, "RD16-N31",
                s => s == 2 || s == 4 ? CurseStep(s) : s == 5 ? SummonStepOf(5, "RD16-N31") : null),
            ["BP.BOSS.B4"] = new BossPatternSpec("타락한 심판관 패턴", "RD16-B4", 4, false, 5, "RD16-N42",
                s => s == 3 || s == 6 || s == 9 ? ExecuteStep(s) : s == 5 ? SummonStepOf(5, "RD16-N42") : null),
            ["BP.BOSS.B5"] = new BossPatternSpec("심연의 왕 패턴", "RD16-B5", 5, true, 6, "RD16-N51",
                s => s == 4 ? PhaseAoEStep(4) : s == 6 ? SummonStepOf(6, "RD16-N51") : null),
        };

        private static readonly Dictionary<string, Dictionary<string, object>> OfficialEffects = new Dictionary<string, Dictionary<string, object>>(StringComparer.Ordinal)
        {
            [B2PoisonEffect] = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["displayName"] = "독림의 어미 · 직접 공격 대상 아군 몬스터 Poison 2",
                ["kind"] = "ApplyStatus", ["amount"] = 2, ["statusId"] = "STATUS_POISON",
                ["triggerEvent"] = "OnOwnDirectAttack", ["targetScope"] = "AttackTargetMonster",
            },
            [B5AoEEffect] = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["displayName"] = "심연의 왕 · 페이즈별 전체 광역 피해 4",
                ["kind"] = "Damage", ["amount"] = 4,
                ["triggerEvent"] = "BossPhaseAoEAction",
                ["targetScope"] = "LivingAlliesAndPlayerInSpawnOrder",
                ["sourceFilter"] = "EnemyAreaDamageNoCounter",
            },
        };

        /// <summary>RD-18 §6.13: EFF.BOSS.B5_AOE 전용 신규 어휘 3종.</summary>
        private static readonly (string field, string value, string owner)[] BossOnlyVocabulary =
        {
            ("triggerEvent", "BossPhaseAoEAction", B5AoEEffect),
            ("targetScope", "LivingAlliesAndPlayerInSpawnOrder", B5AoEEffect),
            ("sourceFilter", "EnemyAreaDamageNoCounter", B5AoEEffect),
        };

        internal static bool IsBossEnemyNamespace(string id) => id != null && id.StartsWith("RD16-B", StringComparison.Ordinal);
        internal static bool IsBossPatternNamespace(string id) => id != null && id.StartsWith(PatternPrefix, StringComparison.Ordinal);
        internal static bool IsBossEffectNamespace(string id) => id != null && id.StartsWith(EffectPrefix, StringComparison.Ordinal);

        /// <summary>
        /// PM-01: 공식 보스 정수 필드의 엄격 판정.
        /// 정상 정수(int/long) 및 JSON 숫자 정규화로 생긴 정수값 실수(double, Floor==d)만 허용하고,
        /// 비정수 실수(1.5)·bool(true)·문자열("1")·null·배열·객체는 모두 거부한다.
        /// </summary>
        internal static bool TryReadStrictInt(object raw, out int value)
        {
            value = 0;
            if (raw == null || raw is bool) return false;
            if (raw is int i) { value = i; return true; }
            if (raw is long l && l >= int.MinValue && l <= int.MaxValue) { value = (int)l; return true; }
            if (raw is double d && !double.IsNaN(d) && !double.IsInfinity(d) && Math.Floor(d) == d && d >= int.MinValue && d <= int.MaxValue)
            {
                value = (int)d;
                return true;
            }
            return false;
        }

        internal static bool TryReadStrictBool(object raw, out bool value)
        {
            if (raw is bool b) { value = b; return true; }
            value = false;
            return false;
        }

        private static bool SameExpected(object raw, object expected)
        {
            if (expected is string s) return raw is string a && string.Equals(a, s, StringComparison.Ordinal);
            if (expected is int n) return TryReadStrictInt(raw, out int actual) && actual == n;
            if (expected is bool b) return TryReadStrictBool(raw, out bool actual) && actual == b;
            return false;
        }

        private static string Describe(object value)
        {
            if (value == null) return "null";
            if (value is bool b) return b ? "true" : "false";
            if (value is string s) return s;
            if (value is IFormattable f) return f.ToString(null, CultureInfo.InvariantCulture);
            return value.GetType().Name;
        }

        private static string RawOf(DataRow row, string field) => row.TryGetRaw(field, out object v) ? Describe(v) : "<missing>";

        /// <summary>
        /// FIX-01: 공식 보스 EnemyDef 5종 검증 및 비공식 보스 ID 차단.
        /// 공식 보스 5종은 id·displayName·kind(Boss)·floor·hp·atk·def 7열만 허용한다.
        /// </summary>
        internal static void ValidateBossEnemyRow(string id, DataRow row, bool rejectUnregistered, List<DataValidationError> errors)
        {
            if (row == null) return;
            if (OfficialBosses.TryGetValue(id, out var spec))
            {
                var expected = new (string field, object value)[]
                {
                    ("displayName", spec.DisplayName), ("kind", "Boss"),
                    ("floor", spec.Floor), ("hp", spec.Hp), ("atk", spec.Atk), ("def", spec.Def),
                };
                foreach (var (field, exp) in expected)
                {
                    if (!row.TryGetRaw(field, out object raw))
                    {
                        errors.Add(new DataValidationError(SchemaTableNames.EnemyDef, id, field, SchemaErrorKind.MissingRequiredField, "<missing>",
                            $"공식 보스 '{id}'의 {field}는 {Describe(exp)}여야 합니다 (RD-16 §7, RD-18 §6.13)."));
                        continue;
                    }
                    if (!SameExpected(raw, exp))
                    {
                        SchemaErrorKind ek = (exp is int && !TryReadStrictInt(raw, out _)) || (exp is string && !(raw is string))
                            ? SchemaErrorKind.InvalidType : SchemaErrorKind.RuleInvariantViolation;
                        errors.Add(new DataValidationError(SchemaTableNames.EnemyDef, id, field, ek, Describe(raw),
                            $"공식 보스 '{id}'의 {field}는 {Describe(exp)}여야 합니다 (RD-16 §7, RD-18 §6.13)."));
                    }
                }
                var allowed = new HashSet<string>(StringComparer.Ordinal) { "id", "displayName", "kind", "floor", "hp", "atk", "def" };
                foreach (string field in row.Columns.Where(c => !allowed.Contains(c)).OrderBy(c => c, StringComparer.Ordinal))
                {
                    errors.Add(new DataValidationError(SchemaTableNames.EnemyDef, id, field, SchemaErrorKind.ForbiddenField, RawOf(row, field),
                        $"공식 보스 EnemyDef '{id}'에 허용되지 않은 필드 '{field}'입니다 (RD-18 §6.13)."));
                }
                return;
            }
            if (rejectUnregistered && IsBossEnemyNamespace(id))
            {
                errors.Add(new DataValidationError(SchemaTableNames.EnemyDef, id, "id", SchemaErrorKind.RuleInvariantViolation, id,
                    "공식 보스 5종(RD16-B1~B5)에 등록되지 않은 ID입니다 (RD-18 §6.13, 부록 §3)."));
            }
        }

        /// <summary>BossPatternDef 전용 최상위 필드(steps, phaseMode 등)가 타 테이블에 나타나는 우회 차단.</summary>
        internal static void ValidateFieldPlacement(string table, string id, DataRow row, List<DataValidationError> errors)
        {
            if (row == null || table == SchemaTableNames.BossPatternDef) return;
            foreach (string field in OfficialCycleOnlyTopFields)
            {
                if (row.ContainsColumn(field))
                {
                    errors.Add(new DataValidationError(table, id, field, SchemaErrorKind.ForbiddenField, RawOf(row, field),
                        $"{field}는 BossPatternDef 전용 필드입니다 (RD-18 §6.13)."));
                }
            }
        }

        /// <summary>FIX-05: EFF.BOSS 2종 고정 검증 및 B5 신규 어휘 3종 소유권 제한.</summary>
        internal static void ValidateBossEffectContract(string id, DataRow row, List<DataValidationError> errors)
        {
            if (row == null) return;
            foreach (var (field, value, owner) in BossOnlyVocabulary)
            {
                if (row.TryGetRaw(field, out object raw) && raw is string s && s == value && id != owner)
                {
                    errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, field, SchemaErrorKind.RuleInvariantViolation, value,
                        $"{field} {value}는 공식 보스 효과 '{owner}' 전용 어휘입니다 (RD-18 §6.13 FIX-05)."));
                }
            }
            if (!IsBossEffectNamespace(id)) return;
            if (!OfficialEffects.TryGetValue(id, out var spec))
            {
                errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "id", SchemaErrorKind.RuleInvariantViolation, id,
                    "공식 보스 효과 2종(EFF.BOSS.B2_POISON, EFF.BOSS.B5_AOE)에 등록되지 않은 ID입니다 (RD-18 §6.13)."));
                return;
            }
            foreach (var f in spec)
            {
                if (!row.TryGetRaw(f.Key, out object raw))
                {
                    errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, f.Key, SchemaErrorKind.MissingRequiredField, "<missing>",
                        $"공식 보스 효과 '{id}'의 {f.Key}는 {Describe(f.Value)}여야 합니다 (RD-18 §6.13)."));
                    continue;
                }
                if (!SameExpected(raw, f.Value))
                {
                    SchemaErrorKind ek = (f.Value is int && !TryReadStrictInt(raw, out _)) || (f.Value is string && !(raw is string))
                        ? SchemaErrorKind.InvalidType : SchemaErrorKind.RuleInvariantViolation;
                    errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, f.Key, ek, Describe(raw),
                        $"공식 보스 효과 '{id}'의 {f.Key}는 {Describe(f.Value)}여야 합니다 (RD-18 §6.13)."));
                }
            }
            foreach (string field in row.Columns.Where(c => c != "id" && !spec.ContainsKey(c)).OrderBy(c => c, StringComparer.Ordinal))
            {
                errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, field, SchemaErrorKind.ForbiddenField, RawOf(row, field),
                    $"공식 보스 효과 '{id}'에 승인되지 않은 필드 '{field}'입니다 (RD-18 §6.13)."));
            }
        }

        /// <summary>FIX-06: EFF.BOSS.*는 BossPatternDef 밖 6개 효과 참조 테이블에서 금지한다.</summary>
        internal static void ValidateBossEffectReferences(string table, string id, DataRow row, List<DataValidationError> errors)
        {
            if (row == null) return;
            if (table == SchemaTableNames.BossPatternDef)
            {
                // 레거시 Cycle 행의 최상위 effectId로 EFF.BOSS.* 참조 차단
                if (row.TryGetRaw("effectId", out object topEff) && topEff is string te && IsBossEffectNamespace(te))
                {
                    errors.Add(new DataValidationError(table, id, "effectId", SchemaErrorKind.RuleInvariantViolation, te,
                        $"공식 보스 효과 '{te}'는 OfficialCycle 패턴의 승인 위치에서만 참조할 수 있습니다 (RD-18 §6.13 FIX-06)."));
                }
                return;
            }
            if (row.TryGetRaw("effectId", out object single) && single is string s && IsBossEffectNamespace(s))
                errors.Add(new DataValidationError(table, id, "effectId", SchemaErrorKind.RuleInvariantViolation, s,
                    $"보스 효과 '{s}'는 BossPatternDef만 참조할 수 있습니다 (RD-18 §6.13 FIX-06)."));
            if (row.TryGetRaw("effectIds", out object rawList) && rawList is IReadOnlyList<object> list)
                for (int i = 0; i < list.Count; i++)
                    if (list[i] is string item && IsBossEffectNamespace(item))
                        errors.Add(new DataValidationError(table, id, $"effectIds[{i}]", SchemaErrorKind.RuleInvariantViolation, item,
                            $"보스 효과 '{item}'는 BossPatternDef만 참조할 수 있습니다 (RD-18 §6.13 FIX-06)."));
        }

        internal static bool IsOfficialCycleRow(string id, DataRow row) =>
            OfficialPatterns.ContainsKey(id)
            || IsBossPatternNamespace(id)
            || (row != null && ((row.TryGetRaw("kind", out object k) && k is string ks && ks == OfficialKind) || row.ContainsColumn("steps")));

        /// <summary>
        /// FIX-01~06·PM-01: BossPatternDef 1행 검증 및 중첩 데이터 참조·HandlerId 수집.
        /// 반환된 references는 호출자(DataSchemaValidator / CatalogStagingValidator)가 참조 무결성·Resolved/Pending 집계에 사용한다.
        /// </summary>
        internal static void ValidateBossPatternRow(
            string id,
            DataRow row,
            bool rejectUnregistered,
            List<(string field, string targetId, StaticContentKind kind)> references,
            List<(string field, string handlerId)> handlerLinks,
            List<DataValidationError> errors)
        {
            if (row == null) return;
            bool isOfficial = IsOfficialCycleRow(id, row);
            if (!isOfficial)
            {
                // 레거시 Cycle 행에는 OfficialCycle 전용 필드 혼용 금지
                foreach (string field in OfficialCycleOnlyTopFields)
                {
                    if (row.ContainsColumn(field))
                    {
                        errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, id, field, SchemaErrorKind.ForbiddenField, RawOf(row, field),
                            $"레거시 Cycle BossPatternDef에는 OfficialCycle 필드 '{field}'를 혼용할 수 없습니다 (RD-18 §6.13 FIX-02)."));
                    }
                }
                return;
            }

            // 공식/OfficialCycle 행
            bool hasSpec = OfficialPatterns.TryGetValue(id, out var spec);
            if (!hasSpec)
            {
                if (rejectUnregistered || IsBossPatternNamespace(id))
                {
                    errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, id, "id", SchemaErrorKind.RuleInvariantViolation, id,
                        "공식 보스 패턴 5종(BP.BOSS.B1~B5)에 등록되지 않은 ID입니다 (RD-18 §6.13 FIX-01)."));
                }
            }

            // 최상위 레거시 행동 필드 혼재 금지
            foreach (string forbidden in LegacyTopActionFields)
            {
                if (row.ContainsColumn(forbidden))
                {
                    errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, id, forbidden, SchemaErrorKind.ForbiddenField, RawOf(row, forbidden),
                        $"OfficialCycle BossPatternDef는 최상위 '{forbidden}'를 둘 수 없습니다. steps[] 또는 phase2* 필드를 사용하세요 (RD-18 §6.13 FIX-02)."));
                }
            }

            bool twoPhase = hasSpec ? spec.TwoPhase : (row.TryGetRaw("phaseMode", out object pmRaw) && pmRaw is string pms && pms == "TwoPhase");
            var allowedTop = new HashSet<string>(StringComparer.Ordinal)
            {
                "id", "displayName", "kind", "bossId", "floor", "postStepsRepeat", "recoveryRule", "phaseMode", "steps",
            };
            if (twoPhase)
            {
                foreach (string f in TwoPhaseConditionalFields) allowedTop.Add(f);
            }

            foreach (string col in row.Columns.Where(c => !allowedTop.Contains(c) && !LegacyTopActionFields.Contains(c)).OrderBy(c => c, StringComparer.Ordinal))
            {
                string reason = TwoPhaseConditionalFields.Contains(col)
                    ? $"SinglePhase 보스 패턴 '{id}'에는 페이즈 전환/phase2 필드 '{col}'를 둘 수 없습니다 (RD-18 §6.13 FIX-03)."
                    : $"공식 보스 패턴 '{id}'에 승인되지 않은 최상위 필드 '{col}'입니다 (RD-18 §6.13 FIX-02).";
                errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, id, col, SchemaErrorKind.ForbiddenField, RawOf(row, col), reason));
            }

            // 필수 최상위 스칼라 검증
            CheckTopString(id, row, "displayName", hasSpec ? spec.DisplayName : null, errors);
            CheckTopString(id, row, "kind", OfficialKind, errors);
            string bossId = CheckTopString(id, row, "bossId", hasSpec ? spec.BossId : null, errors);
            if (!string.IsNullOrEmpty(bossId))
                references.Add(("bossId", bossId, StaticContentKind.Enemy));
            int declaredFloor = CheckTopInt(id, row, "floor", hasSpec ? spec.Floor : (int?)null, 1, 5, errors);
            CheckTopString(id, row, "postStepsRepeat", "BasicAttack", errors);
            CheckTopString(id, row, "recoveryRule", "UndoOnZeroExecution", errors);
            CheckTopString(id, row, "phaseMode", twoPhase ? "TwoPhase" : "SinglePhase", errors);

            if (twoPhase)
            {
                CheckTopInt(id, row, "phaseTransitionCount", SchemaInvariants.BossPhaseTransitionCount, 1, 1, errors);
                CheckTopInt(id, row, "phaseTransitionHpThreshold", 25, 1, 49, errors);
                string ph = CheckTopString(id, row, "phaseHandlerId", "BossPhase", errors);
                if (!string.IsNullOrEmpty(ph))
                {
                    if (!DataSchemaValidator.IsApprovedHandlerId(ph))
                        errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, id, "phaseHandlerId", SchemaErrorKind.MissingReference, ph,
                            $"승인되지 않은 HandlerId '{ph}'입니다 (RD-18 §6.13)."));
                    else
                        handlerLinks.Add(("phaseHandlerId", ph));
                }
                string p2Eff = CheckTopString(id, row, "phase2EffectId", B5AoEEffect, errors);
                if (!string.IsNullOrEmpty(p2Eff))
                {
                    if (DataSchemaValidator.IsApprovedHandlerId(p2Eff))
                        errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, id, "phase2EffectId", SchemaErrorKind.RuleInvariantViolation, p2Eff,
                            "phase2EffectId에는 HandlerId를 넣을 수 없습니다 (RD-18 §6.13 FIX-05)."));
                    else
                    {
                        if (!hasSpec && IsBossEffectNamespace(p2Eff))
                            errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, id, "phase2EffectId", SchemaErrorKind.RuleInvariantViolation, p2Eff,
                                $"비공식 보스 패턴 '{id}'는 공식 보스 효과 '{p2Eff}'를 참조할 수 없습니다 (RD-18 §6.13 FIX-06)."));
                        references.Add(("phase2EffectId", p2Eff, StaticContentKind.Effect));
                    }
                }
                string p2Ac = CheckTopString(id, row, "phase2ActionClass", "AllAoE", errors);
                string p2Rt = CheckTopString(id, row, "phase2RangeType", "AllAoE", errors);
                CheckTopString(id, row, "phase2ReplacePolicy", "NextBasicAttackKeepAfterFixedSteps", errors);
                if ((p2Ac == "AllAoE" || p2Rt == "AllAoE") && declaredFloor >= 1 && declaredFloor <= 2)
                {
                    errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, id, "phase2RangeType", SchemaErrorKind.RuleInvariantViolation, "AllAoE",
                        "1~2층 보스 패턴에는 전체 광역(AllAoE)을 둘 수 없습니다 (F89 / RD-18 §6.13)."));
                }
            }

            // steps[] 검증
            if (!row.TryGetRaw("steps", out object rawSteps))
            {
                errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, id, "steps", SchemaErrorKind.MissingRequiredField, "<missing>",
                    $"공식 보스 패턴 '{id}'는 10단계 steps 배열이 필수입니다 (RD-18 §6.13 FIX-02)."));
                return;
            }
            if (!(rawSteps is IReadOnlyList<object> steps))
            {
                errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, id, "steps", SchemaErrorKind.InvalidType, Describe(rawSteps),
                    "steps는 JSON 객체 배열이어야 합니다 (RD-18 §6.13 FIX-02)."));
                return;
            }
            if (steps.Count != 10)
            {
                errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, id, "steps", SchemaErrorKind.RuleInvariantViolation,
                    steps.Count.ToString(CultureInfo.InvariantCulture),
                    $"공식 보스 패턴 steps 길이는 정확히 10이어야 합니다 (실제: {steps.Count}, RD-18 §6.13 FIX-02)."));
            }

            for (int i = 0; i < steps.Count; i++)
            {
                string prefix = $"steps[{i}]";
                if (!(steps[i] is IReadOnlyDictionary<string, object> obj))
                {
                    errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, id, prefix, SchemaErrorKind.InvalidType, Describe(steps[i]),
                        $"{prefix}는 JSON 객체여야 합니다 (RD-18 §6.13 FIX-02)."));
                    continue;
                }
                ValidateStepObject(id, hasSpec ? spec : null, declaredFloor, i, prefix, obj, references, handlerLinks, errors);
            }
        }

        private static void ValidateStepObject(
            string patternId,
            BossPatternSpec spec,
            int declaredFloor,
            int index,
            string prefix,
            IReadOnlyDictionary<string, object> obj,
            List<(string field, string targetId, StaticContentKind kind)> references,
            List<(string field, string handlerId)> handlerLinks,
            List<DataValidationError> errors)
        {
            // 1) step 번호 == index + 1 엄격 검증 (중복·누락·역순·범위·자료형)
            int expectedStep = index + 1;
            if (!obj.TryGetValue("step", out object rawStep))
            {
                errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, patternId, prefix + ".step", SchemaErrorKind.MissingRequiredField, "<missing>",
                    $"{prefix}.step이 누락되었습니다 (기대: {expectedStep}, RD-18 §6.13 FIX-02)."));
            }
            else if (!TryReadStrictInt(rawStep, out int stepNum))
            {
                errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, patternId, prefix + ".step", SchemaErrorKind.InvalidType, Describe(rawStep),
                    $"{prefix}.step은 정수여야 합니다 (PM-01, RD-18 §6.13)."));
            }
            else if (stepNum < 1 || stepNum > 10 || stepNum != expectedStep)
            {
                errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, patternId, prefix + ".step", SchemaErrorKind.RuleInvariantViolation,
                    stepNum.ToString(CultureInfo.InvariantCulture),
                    $"{prefix}.step은 배열 순서({expectedStep})와 일치하는 1..10 정수여야 합니다 (중복·누락·역순·범위 초과 금지, 실제: {stepNum})."));
            }

            // 2) 금지 중첩 필드 우선 차단 (EnemyOnlyFields 9개, effectIds, 별칭, note)
            foreach (string key in obj.Keys.OrderBy(k => k, StringComparer.Ordinal))
            {
                if (ForbiddenNestedFields.Contains(key))
                {
                    errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, patternId, $"{prefix}.{key}", SchemaErrorKind.ForbiddenField, Describe(obj[key]),
                        $"중첩 단계에서 금지 필드 '{key}' 우회는 허용되지 않습니다 (RD-18 §6.13 FIX-04·06)."));
                }
            }

            // 3) stepKind 검증
            if (!obj.TryGetValue("stepKind", out object rawKind) || !(rawKind is string stepKind) || string.IsNullOrWhiteSpace(stepKind))
            {
                errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, patternId, prefix + ".stepKind",
                    rawKind == null ? SchemaErrorKind.MissingRequiredField : SchemaErrorKind.InvalidType, Describe(rawKind),
                    $"{prefix}.stepKind는 비어 있지 않은 문자열이어야 합니다."));
                return;
            }
            if (!AllowedKeysByStepKind.TryGetValue(stepKind, out var allowedKeys))
            {
                errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, patternId, prefix + ".stepKind", SchemaErrorKind.InvalidEnum, stepKind,
                    $"허용되지 않은 stepKind '{stepKind}'입니다 (RD-18 §6.13 FIX-02)."));
                return;
            }

            // 4) 알 수 없는 키 및 타 stepKind 키 거부
            foreach (string key in obj.Keys.OrderBy(k => k, StringComparer.Ordinal))
            {
                if (ForbiddenNestedFields.Contains(key) || allowedKeys.Contains(key)) continue;
                errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, patternId, $"{prefix}.{key}", SchemaErrorKind.ForbiddenField, Describe(obj[key]),
                    $"stepKind '{stepKind}'에 허용되지 않은 중첩 필드 '{key}'입니다 (RD-18 §6.13 FIX-02)."));
            }

            // 5) F89: 1~2층 보스의 중첩 AllAoE 차단 (공식 스펙 대조와 독립적으로도 반드시 진단)
            string ac = obj.TryGetValue("actionClass", out object acRaw) ? acRaw as string : null;
            string rt = obj.TryGetValue("rangeType", out object rtRaw) ? rtRaw as string : null;
            if ((ac == "AllAoE" || rt == "AllAoE") && declaredFloor >= 1 && declaredFloor <= 2)
            {
                errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, patternId, prefix + ".rangeType", SchemaErrorKind.RuleInvariantViolation, "AllAoE",
                    "1~2층 보스 단계에는 전체 광역(AllAoE)을 둘 수 없습니다 (F89 / RD-18 §6.13)."));
            }

            // 6) 일반 stepKind별 필수 키·자료형·참조 수집 (스펙 매칭과 독립적 검증 포함)
            if (stepKind == "DirectAttackWithEffect" || stepKind == "PhaseAoE")
            {
                if (obj.TryGetValue("effectId", out object effRaw))
                {
                    if (!(effRaw is string effId) || string.IsNullOrWhiteSpace(effId))
                    {
                        errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, patternId, prefix + ".effectId", SchemaErrorKind.InvalidType, Describe(effRaw),
                            $"{prefix}.effectId는 비어 있지 않은 EffectDef ID 문자열이어야 합니다."));
                    }
                    else if (DataSchemaValidator.IsApprovedHandlerId(effId))
                    {
                        errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, patternId, prefix + ".effectId", SchemaErrorKind.RuleInvariantViolation, effId,
                            $"{prefix}.effectId에는 HandlerId '{effId}'를 넣을 수 없습니다. handlerId 필드를 사용하세요 (RD-18 §6.13 FIX-05)."));
                    }
                    else
                    {
                        if (effId.StartsWith(EnemyDataSchema.EffectPrefix, StringComparison.Ordinal))
                            errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, patternId, prefix + ".effectId", SchemaErrorKind.RuleInvariantViolation, effId,
                                $"적 효과 '{effId}'는 BossPatternDef 단계에서 참조할 수 없습니다 (EnemyDef 전용, RD-18 §6.12·§6.13)."));
                        else if (!IsBossEffectNamespace(effId))
                            errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, patternId, prefix + ".effectId", SchemaErrorKind.RuleInvariantViolation, effId,
                                $"타 도메인 효과 '{effId}'는 공식 보스 패턴 단계에서 참조할 수 없습니다 (EFF.BOSS.* 전용, RD-18 §6.13 FIX-06)."));
                        else if (spec == null)
                            errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, patternId, prefix + ".effectId", SchemaErrorKind.RuleInvariantViolation, effId,
                                $"비공식 보스 패턴 '{patternId}'는 공식 보스 효과 '{effId}'를 참조할 수 없습니다 (RD-18 §6.13 FIX-06)."));
                        references.Add((prefix + ".effectId", effId, StaticContentKind.Effect));
                    }
                }
            }
            if (stepKind == "CreateCurse" || stepKind == "ExecuteAttack")
            {
                if (obj.TryGetValue("handlerId", out object hRaw))
                {
                    if (!(hRaw is string hid) || string.IsNullOrWhiteSpace(hid))
                        errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, patternId, prefix + ".handlerId", SchemaErrorKind.InvalidType, Describe(hRaw),
                            $"{prefix}.handlerId는 승인 HandlerId 문자열이어야 합니다."));
                    else if (!DataSchemaValidator.IsApprovedHandlerId(hid))
                        errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, patternId, prefix + ".handlerId", SchemaErrorKind.MissingReference, hid,
                            $"승인되지 않은 HandlerId '{hid}'입니다 (RD-18 §6.13 FIX-06)."));
                    else
                        handlerLinks.Add((prefix + ".handlerId", hid));
                }
            }
            if (stepKind == "Summon")
            {
                if (obj.TryGetValue("spawnEnemyId", out object spRaw))
                {
                    if (!(spRaw is string spId) || string.IsNullOrWhiteSpace(spId))
                        errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, patternId, prefix + ".spawnEnemyId", SchemaErrorKind.InvalidType, Describe(spRaw),
                            $"{prefix}.spawnEnemyId는 비어 있지 않은 EnemyDef ID 문자열이어야 합니다."));
                    else
                        references.Add((prefix + ".spawnEnemyId", spId, StaticContentKind.Enemy));
                }
            }
            if (stepKind == "CreateCurse")
            {
                if (obj.TryGetValue("curseCardId", out object cRaw))
                {
                    if (!(cRaw is string cid) || string.IsNullOrWhiteSpace(cid))
                        errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, patternId, prefix + ".curseCardId", SchemaErrorKind.InvalidType, Describe(cRaw),
                            $"{prefix}.curseCardId는 비어 있지 않은 문자열이어야 합니다."));
                    else
                    {
                        references.Add((prefix + ".curseCardId", cid, StaticContentKind.Card));
                        if (cid != SchemaInvariants.BattleGeneratedCurseId)
                            errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, patternId, prefix + ".curseCardId", SchemaErrorKind.RuleInvariantViolation, cid,
                                $"전투 생성 저주는 {SchemaInvariants.BattleGeneratedCurseId}만 허용됩니다 (RD-18 §11·§6.13)."));
                    }
                }
            }

            // 7) 공식 패턴 5종의 단계별 승인 스펙 정확 대조 (누락·값 변조·자료형 오류·교차 효과·비승인 단계)
            if (spec != null && spec.Steps.TryGetValue(expectedStep, out var expStep))
            {
                foreach (var kv in expStep)
                {
                    if (kv.Key == "step") continue; // 이미 1)에서 검증
                    string fieldPath = $"{prefix}.{kv.Key}";
                    if (!obj.TryGetValue(kv.Key, out object rawVal))
                    {
                        errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, patternId, fieldPath, SchemaErrorKind.MissingRequiredField, "<missing>",
                            $"공식 보스 패턴 '{patternId}' {expectedStep}단계의 {kv.Key}는 {Describe(kv.Value)}여야 합니다 (RD-18 §6.13)."));
                        continue;
                    }
                    if (!SameExpected(rawVal, kv.Value))
                    {
                        SchemaErrorKind ek;
                        if (kv.Value is int && !TryReadStrictInt(rawVal, out _)) ek = SchemaErrorKind.InvalidType;
                        else if (kv.Value is bool && !TryReadStrictBool(rawVal, out _)) ek = SchemaErrorKind.InvalidType;
                        else if (kv.Value is string && !(rawVal is string)) ek = SchemaErrorKind.InvalidType;
                        else ek = SchemaErrorKind.RuleInvariantViolation;
                        errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, patternId, fieldPath, ek, Describe(rawVal),
                            $"공식 보스 패턴 '{patternId}' {expectedStep}단계의 {kv.Key}는 {Describe(kv.Value)}여야 합니다 (실제: {Describe(rawVal)}, RD-18 §6.13)."));
                    }
                }
            }
        }

        private static string CheckTopString(string id, DataRow row, string field, string expected, List<DataValidationError> errors)
        {
            if (!row.TryGetRaw(field, out object raw))
            {
                errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, id, field, SchemaErrorKind.MissingRequiredField, "<missing>",
                    $"공식 보스 패턴 '{id}'의 {field}가 누락되었습니다 (RD-18 §6.13)."));
                return null;
            }
            if (!(raw is string s) || string.IsNullOrWhiteSpace(s))
            {
                errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, id, field, SchemaErrorKind.InvalidType, Describe(raw),
                    $"공식 보스 패턴 '{id}'의 {field}는 비어 있지 않은 문자열이어야 합니다 (RD-18 §6.13)."));
                return null;
            }
            if (expected != null && !string.Equals(s, expected, StringComparison.Ordinal))
            {
                errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, id, field, SchemaErrorKind.RuleInvariantViolation, s,
                    $"공식 보스 패턴 '{id}'의 {field}는 '{expected}'여야 합니다 (실제: '{s}', RD-18 §6.13)."));
            }
            return s;
        }

        private static int CheckTopInt(string id, DataRow row, string field, int? expected, int min, int max, List<DataValidationError> errors)
        {
            if (!row.TryGetRaw(field, out object raw))
            {
                errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, id, field, SchemaErrorKind.MissingRequiredField, "<missing>",
                    $"공식 보스 패턴 '{id}'의 {field}가 누락되었습니다 (RD-18 §6.13)."));
                return -1;
            }
            if (!TryReadStrictInt(raw, out int actual))
            {
                errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, id, field, SchemaErrorKind.InvalidType, Describe(raw),
                    $"공식 보스 패턴 '{id}'의 {field}는 정수여야 합니다 (PM-01, RD-18 §6.13)."));
                return -1;
            }
            if (actual < min || actual > max || (expected.HasValue && actual != expected.Value))
            {
                string expText = expected.HasValue ? expected.Value.ToString(CultureInfo.InvariantCulture) : $"{min}..{max}";
                errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, id, field, SchemaErrorKind.RuleInvariantViolation,
                    actual.ToString(CultureInfo.InvariantCulture),
                    $"공식 보스 패턴 '{id}'의 {field}는 {expText}여야 합니다 (실제: {actual}, RD-18 §6.13)."));
            }
            return actual;
        }

        /// <summary>
        /// FIX-01·PM-04: 공식 보스 5종·패턴 5종·효과 2종 전체 존재 강제.
        /// 전체 카탈로그는 Official + 수량 불변량 강제일 때, staging은 bosses.xlsx 적재 시 호출한다.
        /// </summary>
        internal static void ValidateOfficialPresence(
            ICollection<string> enemyIds,
            ICollection<string> patternIds,
            ICollection<string> effectIds,
            bool fullCatalog,
            List<DataValidationError> errors)
        {
            string where = fullCatalog ? "공식 전체 카탈로그" : $"적재된 보스 도메인({BossDomain})";
            foreach (string id in OfficialBosses.Keys)
                if (!enemyIds.Contains(id))
                    errors.Add(new DataValidationError(SchemaTableNames.EnemyDef, id, "id", SchemaErrorKind.MissingReference, id,
                        $"{where}에 공식 보스 '{id}'가 없습니다 (RD-18 §6.13 FIX-01)."));
            foreach (string id in OfficialPatterns.Keys)
                if (!patternIds.Contains(id))
                    errors.Add(new DataValidationError(SchemaTableNames.BossPatternDef, id, "id", SchemaErrorKind.MissingReference, id,
                        $"{where}에 공식 보스 패턴 '{id}'가 없습니다 (RD-18 §6.13 FIX-01)."));
            foreach (string id in OfficialEffects.Keys)
                if (!effectIds.Contains(id))
                    errors.Add(new DataValidationError(SchemaTableNames.EffectDef, id, "id", SchemaErrorKind.MissingReference, id,
                        $"{where}에 공식 보스 효과 '{id}'가 없습니다 (RD-18 §6.13 FIX-05)."));
        }

        /// <summary>F89/FIX-10A 확장: BossPatternDef의 최상위·phase2·steps[*] 중 하나라도 AllAoE인지 판정한다.</summary>
        internal static bool HasAnyAllAoE(DataRow row)
        {
            if (row == null) return false;
            if (IsAllAoEString(row, "phase2ActionClass") || IsAllAoEString(row, "phase2RangeType")) return true;
            if (row.TryGetRaw("steps", out object rawSteps) && rawSteps is IReadOnlyList<object> steps)
            {
                foreach (object item in steps)
                {
                    if (!(item is IReadOnlyDictionary<string, object> obj)) continue;
                    if (obj.TryGetValue("actionClass", out object ac) && ac is string acs && acs == "AllAoE") return true;
                    if (obj.TryGetValue("rangeType", out object rt) && rt is string rts && rts == "AllAoE") return true;
                }
            }
            return false;
        }

        private static bool IsAllAoEString(DataRow row, string field) =>
            row.TryGetRaw(field, out object v) && v is string s && s == "AllAoE";

        /// <summary>PM-03: OfficialCatalogLoader가 BossPatternDef의 중첩 effectId/handlerId 및 phase2EffectId/phaseHandlerId를 위치와 함께 수집한다.</summary>
        internal static IEnumerable<(string field, string targetId, EffectLinkKind expectedKind)> EnumerateBossPatternLinks(DataRow row)
        {
            if (row == null) yield break;
            if (row.TryGetRaw("phaseHandlerId", out object ph) && ph is string phs && !string.IsNullOrWhiteSpace(phs))
                yield return ("phaseHandlerId", phs, EffectLinkKind.Handler);
            if (row.TryGetRaw("phase2EffectId", out object p2) && p2 is string p2s && !string.IsNullOrWhiteSpace(p2s))
                yield return ("phase2EffectId", p2s, EffectLinkKind.EffectDef);
            if (row.TryGetRaw("steps", out object rawSteps) && rawSteps is IReadOnlyList<object> steps)
            {
                for (int i = 0; i < steps.Count; i++)
                {
                    if (!(steps[i] is IReadOnlyDictionary<string, object> obj)) continue;
                    if (obj.TryGetValue("effectId", out object eff) && eff is string effs && !string.IsNullOrWhiteSpace(effs))
                        yield return ($"steps[{i}].effectId", effs, EffectLinkKind.EffectDef);
                    if (obj.TryGetValue("handlerId", out object h) && h is string hs && !string.IsNullOrWhiteSpace(hs))
                        yield return ($"steps[{i}].handlerId", hs, EffectLinkKind.Handler);
                }
            }
        }
    }
}
