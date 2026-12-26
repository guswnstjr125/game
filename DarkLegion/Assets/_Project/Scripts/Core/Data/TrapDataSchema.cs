using System;
using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>
    /// 함정 카드·효과 데이터 계약 (전체 재설계 상세 설계 §6.3 DC-TRP-01·04·15, §8.2 DR-01~DR-04, IMP-093).
    /// Python `tools/trap_catalog_rules.py`와 같은 판정이다. ID·이름·클래스·참조는 고정하고,
    /// 비용과 효과 수치는 PROVISIONAL이라 여기서 고정하지 않는다 (MS-08 측정 뒤 확정).
    /// </summary>
    public static class TrapDataSchema
    {
        internal const string Family = "F23";
        internal const string BranchTarget = "TrapTriggered";
        public const string ScopeActor = "TriggerActor";
        public const string ScopeTarget = "TriggerTarget";
        public const string ScopeAllEnemies = "AllEnemyMonsters";
        public const string ScopePlayer = "Player";
        public const int ExpireRoundsMin = 1;
        public const int ExpireRoundsMax = 10;

        /// <summary>발동 조건 7종 (`triggerEvent` 값).</summary>
        public static readonly IReadOnlyList<string> Events = Enum.GetNames(typeof(TrapCondition)).Select(n => "Trap" + n).ToArray();

        private static readonly Dictionary<string, string[]> KindScopes = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["Damage"] = new[] { ScopeActor, ScopeAllEnemies },
            ["ApplyStatus"] = new[] { ScopeActor, ScopeAllEnemies },
            ["Shield"] = new[] { ScopeTarget },
            ["Draw"] = new[] { ScopePlayer },
        };

        private static readonly Dictionary<string, string> KindSource = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Damage"] = "SkillDamageFormula",
            ["Shield"] = "ShieldAbsorbAndExpire",
            ["ApplyStatus"] = null,
            ["Draw"] = null,
        };

        /// <summary>공식 함정 카드 10장 (상세 설계 §6.3.3): 이름, classId, 효과 ID.</summary>
        internal static readonly IReadOnlyDictionary<string, (string name, string classId, string effectId)> OfficialCards =
            new Dictionary<string, (string, string, string)>(StringComparer.Ordinal)
            {
                ["RD15_C_COM_TR01"] = ("가시 덫", "COM", "EFF.COM.TR01"),
                ["RD15_C_COM_TR02"] = ("버팀목 장치", "COM", "EFF.COM.TR02"),
                ["RD15_C_COM_TR03"] = ("경보 종", "COM", "EFF.COM.TR03"),
                ["RD15_C_COM_TR04"] = ("연막 통", "COM", "EFF.COM.TR04"),
                ["RD15_C_BEA_TR01"] = ("곰덫", "CLASS.BEA", "EFF.BEA.TR01"),
                ["RD15_C_BEA_TR02"] = ("독침 함정", "CLASS.BEA", "EFF.BEA.TR02"),
                ["RD15_C_BEA_TR03"] = ("몰이 그물", "CLASS.BEA", "EFF.BEA.TR03"),
                ["RD15_C_BEA_TR04"] = ("피 냄새", "CLASS.BEA", "EFF.BEA.TR04"),
                ["RD15_C_BEA_TR05"] = ("역습 신호", "CLASS.BEA", "EFF.BEA.TR05"),
                ["RD15_C_BEA_TR06"] = ("추적 표식", "CLASS.BEA", "EFF.BEA.TR06"),
            };

        private static readonly HashSet<string> OfficialEffects = new HashSet<string>(OfficialCards.Values.Select(c => c.effectId), StringComparer.Ordinal);

        internal static bool IsTrapCardId(string id) => StartsWithAny(id, "RD15_C_COM_TR", "RD15_C_BEA_TR");
        internal static bool IsTrapEffectId(string id) => StartsWithAny(id, "EFF.COM.TR", "EFF.BEA.TR");
        internal static bool IsTrapEffect(DataRow row) => Text(row, "triggerEvent")?.StartsWith("Trap", StringComparison.Ordinal) == true;
        internal static bool IsDelayed(DataRow card) => card != null && card.TryGetRaw("delayed", out object raw) && raw is bool b && b;

        /// <summary>DR-03: 함정 효과 한 행. 일반 효과가 함정 전용 대상을 빌려 쓰는 것도 막는다.</summary>
        internal static void ValidateEffect(string id, DataRow row, List<DataValidationError> errors)
        {
            if (row == null) return;
            void Err(string field, string message) => errors.Add(new DataValidationError(
                SchemaTableNames.EffectDef, id, field, SchemaErrorKind.RuleInvariantViolation, "", message));
            string scope = Text(row, "targetScope");
            if (IsTrapEffectId(id) && !OfficialEffects.Contains(id))
                Err("id", "공식 함정 효과 10종에 등록되지 않은 ID입니다 (DR-03).");
            if (!IsTrapEffect(row))
            {
                if (IsTrapEffectId(id))
                    Err("triggerEvent", $"함정 효과의 triggerEvent는 {string.Join("/", Events)} 중 하나여야 합니다 (DR-03).");
                if (scope == ScopeActor || scope == ScopeTarget)
                    Err("targetScope", $"'{scope}'는 함정 효과 전용 대상입니다 (DR-03).");
                return;
            }
            string trigger = Text(row, "triggerEvent");
            if (!Events.Contains(trigger))
            {
                Err("triggerEvent", $"승인되지 않은 함정 발동 조건 '{trigger}'입니다 (DR-03).");
                return;
            }
            string kind = Text(row, "kind");
            bool onStatus = trigger == "Trap" + nameof(TrapCondition.EnemyStatusApplied);
            if (kind == "Composite")
            {
                if (onStatus) Err("kind", "TrapEnemyStatusApplied의 statusId는 조건 상태이므로 Composite를 쓸 수 없습니다 (DR-03).");
                if (scope != ScopeActor) Err("targetScope", "함정 복합 효과의 대상은 TriggerActor여야 합니다 (DR-03).");
                ValidateComposite(row, Err);
                return;
            }
            if (kind == null || !KindScopes.TryGetValue(kind, out string[] scopes))
            {
                Err("kind", $"함정 효과 kind는 Damage/ApplyStatus/Shield/Draw/Composite만 허용됩니다 (실제 '{kind}', DR-03).");
                return;
            }
            bool hasTarget = trigger == "Trap" + nameof(TrapCondition.EnemyAttack) || trigger == "Trap" + nameof(TrapCondition.AllyLethal);
            if (scope == ScopeTarget && !hasTarget)
                Err("targetScope", $"TriggerTarget은 공격 대상이 있는 조건에서만 쓸 수 있습니다 (실제 {trigger}, DR-03).");
            else if (!scopes.Contains(scope))
                Err("targetScope", $"{kind} 함정의 대상은 {string.Join("/", scopes)}여야 합니다 (DR-03).");
            if (!(row.TryGetRaw("amount", out object amount) && PositiveInt(amount)))
                Err("amount", "1 이상의 32비트 정수가 필요합니다 (DR-03).");
            if (Text(row, "applicationMode") != "Grant") Err("applicationMode", "함정 효과는 Grant여야 합니다 (DR-03).");
            string source = KindSource[kind];
            if (Text(row, "sourceFilter") != source || row.ContainsColumn("sourceFilter") != (source != null))
                Err("sourceFilter", $"{kind} 함정의 sourceFilter는 {(source != null ? $"'{source}'여야" : "비워 두어야")} 합니다 (DR-03).");
            if (onStatus)
            {
                if (kind == "ApplyStatus") Err("kind", "TrapEnemyStatusApplied의 statusId는 조건 상태이므로 ApplyStatus를 쓸 수 없습니다 (DR-03).");
                if (string.IsNullOrWhiteSpace(Text(row, "statusId"))) Err("statusId", "TrapEnemyStatusApplied는 조건 상태 statusId가 필수입니다 (DR-03).");
            }
            else if (kind == "ApplyStatus")
            {
                if (string.IsNullOrWhiteSpace(Text(row, "statusId"))) Err("statusId", "ApplyStatus 함정은 statusId가 필수입니다 (DR-03).");
            }
            else if (row.ContainsColumn("statusId"))
            {
                Err("statusId", "상태를 쓰지 않는 함정에는 statusId를 둘 수 없습니다 (DR-03).");
            }
            var allowed = new[] { "id", "displayName", "kind", "applicationMode", "amount", "triggerEvent", "targetScope", "sourceFilter", "statusId" };
            foreach (string extra in row.Columns.Except(allowed).OrderBy(f => f, StringComparer.Ordinal))
                Err(extra, "함정 효과에 승인되지 않은 필드입니다 (DR-03).");
        }

        private static void ValidateComposite(DataRow row, Action<string, string> err)
        {
            if (!row.TryGetRaw("branches", out object raw) || !(raw is IReadOnlyList<object> branches) || branches.Count != 1 ||
                !(branches[0] is IReadOnlyDictionary<string, object> branch))
            {
                err("branches", "함정 복합 효과는 분기 1개여야 합니다 (DR-03).");
                return;
            }
            if (!HasExactly(branch, "target", "when", "steps") || branch["target"] as string != BranchTarget ||
                !(branch["when"] is IReadOnlyDictionary<string, object> when) || when.Count != 0)
            {
                err("branches[0]", $"분기는 target {BranchTarget}, when {{}}, steps만 가집니다 (DR-03).");
                return;
            }
            if (!(branch["steps"] is IReadOnlyList<object> steps) || steps.Count != 2 || steps.Any(s => !(s is IReadOnlyDictionary<string, object>)))
            {
                err("branches[0].steps", "함정 복합 효과는 단계가 정확히 2개여야 합니다 (DR-03).");
                return;
            }
            var shapes = new (string op, string[] fields)[]
            {
                ("Damage", new[] { "amount", "mode", "op", "to" }),
                ("ApplyStatus", new[] { "after", "amount", "op", "statusId", "to" }),
            };
            for (int i = 0; i < 2; i++)
            {
                var step = (IReadOnlyDictionary<string, object>)steps[i];
                string path = $"branches[0].steps[{i}]";
                var (op, fields) = shapes[i];
                if (!HasExactly(step, fields) || step["op"] as string != op)
                {
                    err(path, $"{i + 1}단계는 {op}({string.Join(", ", fields)})여야 합니다 (DR-03).");
                    continue;
                }
                if (step["to"] as string != ScopeActor) err(path + ".to", "단계 대상은 TriggerActor여야 합니다 (DR-03).");
                if (!PositiveInt(step["amount"])) err(path + ".amount", "1 이상의 32비트 정수가 필요합니다 (DR-03).");
                if (op == "Damage" && step["mode"] as string != "SkillDamageFormula") err(path + ".mode", "SkillDamageFormula가 필요합니다 (DR-03).");
                if (op != "ApplyStatus") continue;
                if (step["after"] as string != "Survived") err(path + ".after", "2단계 조건은 Survived여야 합니다 (DR-03).");
                if (string.IsNullOrWhiteSpace(step["statusId"] as string)) err(path + ".statusId", "참조 ID가 필요합니다.");
            }
        }

        /// <summary>DR-01·DR-02: `delayed`·`trapExpireRounds` 키워드와 공식 함정 카드 10장의 고정 항목.</summary>
        internal static void ValidateCard(string id, DataRow row, List<DataValidationError> errors)
        {
            if (row == null) return;
            void Err(string field, string message) => errors.Add(new DataValidationError(
                SchemaTableNames.CardDef, id, field, SchemaErrorKind.RuleInvariantViolation, "", message));
            bool delayed = IsDelayed(row);
            if (row.TryGetRaw("delayed", out object rawDelayed) && !(rawDelayed is bool)) Err("delayed", "delayed는 bool이어야 합니다 (DR-01).");
            if (row.TryGetRaw("trapExpireRounds", out object rounds))
            {
                if (!delayed) Err("trapExpireRounds", "trapExpireRounds는 delayed: true 카드에만 쓸 수 있습니다 (DR-02).");
                if (!PositiveInt(rounds) || Convert.ToDouble(rounds) > ExpireRoundsMax)
                    Err("trapExpireRounds", $"trapExpireRounds는 {ExpireRoundsMin}~{ExpireRoundsMax} 정수여야 합니다 (DR-02).");
            }
            if (delayed)
            {
                if (Text(row, "kind") != "Skill") Err("delayed", "delayed는 Skill 카드 전용입니다 (DR-01).");
                foreach (string field in new[] { "echo", "ethereal", "sacrificeMin", "sacrificeMax", "effectIds" })
                    if (row.TryGetRaw(field, out object other) && !(other is bool off && !off))
                        Err(field, $"delayed 카드는 {field}와 함께 쓸 수 없습니다 (DR-01).");
                if (Text(row, "effectId") == null) Err("effectId", "delayed 카드는 effectId 하나가 필수입니다 (DR-01).");
                if (!IsTrapCardId(id)) Err("id", "공식 함정 카드 10종에 등록되지 않은 ID입니다 (DR-04).");
            }
            if (!IsTrapCardId(id)) return;
            if (!OfficialCards.TryGetValue(id, out var spec))
            {
                Err("id", "공식 함정 카드 10종에 등록되지 않은 ID입니다 (DR-04).");
                return;
            }
            if (!delayed) Err("delayed", "공식 함정 카드는 delayed: true가 필수입니다 (DR-01).");
            foreach (var (field, expected) in new[] { ("displayName", spec.name), ("classId", spec.classId), ("effectId", spec.effectId) })
                if (Text(row, field) != expected) Err(field, $"공식 함정 카드 '{id}'의 {field}는 '{expected}'여야 합니다 (DR-04).");
        }

        /// <summary>함정 효과는 delayed 카드의 effectId만 가리키고, 가리키는 카드가 하나 이상 있어야 한다 (§6.3.6 통과 조건 1·2).</summary>
        internal static void ValidateReferences(Func<string, IEnumerable<KeyValuePair<string, DataRow>>> rowsOf, List<DataValidationError> errors)
        {
            var effects = rowsOf(SchemaTableNames.EffectDef).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
            var traps = new HashSet<string>(effects.Where(kv => IsTrapEffect(kv.Value)).Select(kv => kv.Key), StringComparer.Ordinal);
            var used = new HashSet<string>(StringComparer.Ordinal);
            foreach (string table in CompositeEffectSchema.AllEffectReferenceTables)
                foreach (var kv in rowsOf(table))
                {
                    var refs = new List<(string field, string effectId)>();
                    if (Text(kv.Value, "effectId") is string single) refs.Add(("effectId", single));
                    if (kv.Value.TryGetRaw("effectIds", out object rawList) && rawList is IReadOnlyList<object> list)
                        for (int i = 0; i < list.Count; i++)
                            if (list[i] is string item) refs.Add(($"effectIds[{i}]", item));
                    bool delayed = table == SchemaTableNames.CardDef && IsDelayed(kv.Value);
                    foreach (var (field, effectId) in refs)
                    {
                        if (traps.Contains(effectId))
                        {
                            if (delayed && field == "effectId") used.Add(effectId);
                            else errors.Add(new DataValidationError(table, kv.Key, field, SchemaErrorKind.RuleInvariantViolation, effectId,
                                $"함정 효과 '{effectId}'는 delayed 카드의 effectId만 가리킬 수 있습니다 (DR-01)."));
                        }
                        else if (delayed && effects.ContainsKey(effectId))
                        {
                            errors.Add(new DataValidationError(table, kv.Key, field, SchemaErrorKind.RuleInvariantViolation, effectId,
                                $"delayed 카드의 효과 '{effectId}'는 함정 발동 조건을 가져야 합니다 (DR-01)."));
                        }
                    }
                }
            foreach (string orphan in traps.Except(used).OrderBy(x => x, StringComparer.Ordinal))
                errors.Add(new DataValidationError(SchemaTableNames.EffectDef, orphan, "id", SchemaErrorKind.RuleInvariantViolation, orphan,
                    "가리키는 delayed 카드가 없는 함정 효과입니다 (DR-03)."));
        }

        private static bool StartsWithAny(string id, params string[] prefixes) =>
            id != null && prefixes.Any(p => id.StartsWith(p, StringComparison.Ordinal));

        private static string Text(DataRow row, string field) => row.TryGetRaw(field, out object raw) ? raw as string : null;

        private static bool HasExactly(IReadOnlyDictionary<string, object> map, params string[] fields) =>
            map.Count == fields.Length && fields.All(map.ContainsKey);

        private static bool PositiveInt(object value) => value switch
        {
            int i => i >= 1,
            long l => l >= 1 && l <= int.MaxValue,
            double d => d >= 1 && d <= int.MaxValue && Math.Floor(d) == d,
            _ => false
        };
    }
}
