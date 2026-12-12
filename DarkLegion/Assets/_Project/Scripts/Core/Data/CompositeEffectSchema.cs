using System;
using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    internal static class CompositeEffectSchema
    {
        private const string Lifetime = "EntityOrBattleEnd";
        private static readonly string[] Elements = { "Fire", "Water", "Wind", "Earth" };
        private static readonly string[] ElementSubjects = { "TransformableElemental", "ElementEnhancementEligible" };
        private static readonly string[] Subjects = ElementSubjects.Concat(new[] { "Traitless", "UnseededYoungWolf", "Other" }).ToArray();
        private static readonly (string subject, string hp, string element)[][] Families =
        {
            new (string, string, string)[] { (null, null, null) },
            new (string, string, string)[] { (null, "Full", null), (null, "BelowMax", null) },
            new (string, string, string)[] { ("Traitless", null, null) },
            new (string, string, string)[] { ("UnseededYoungWolf", null, null), ("Other", null, null) },
            ElementSubjects.SelectMany(subject => Elements.Select(element => (subject, (string)null, element))).ToArray()
        };

        internal static IReadOnlyList<(string field, string id, StaticContentKind kind)> Validate(
            string id, DataRow row, List<DataValidationError> errors)
        {
            var refs = new List<(string, string, StaticContentKind)>();
            void Error(string field, string message) => errors.Add(new DataValidationError(
                SchemaTableNames.EffectDef, id, field, SchemaErrorKind.RuleInvariantViolation, "", message));

            if (row.Str("kind") != "Composite")
            {
                if (row.ContainsColumn("branches")) Error("branches", "Composite 전용 필드입니다.");
                return refs;
            }

            foreach (string field in row.Columns.Except(new[] { "id", "displayName", "kind", "branches" }))
                Error(field, "복합 효과 루트에서 허용되지 않는 필드입니다.");
            if (!row.TryGetRaw("branches", out var raw) || !(raw is IReadOnlyList<object> branches) || branches.Count == 0)
            {
                Error("branches", "비어 있지 않은 분기 배열이 필요합니다.");
                return refs;
            }

            var seen = new HashSet<(string, string, string)>();
            for (int i = 0; i < branches.Count; i++)
            {
                string path = $"branches[{i}]";
                if (!(branches[i] is IReadOnlyDictionary<string, object> branch) ||
                    branch.Keys.Except(new[] { "target", "when", "steps", "limit" }).Any())
                {
                    Error(path, "분기 객체 또는 필드가 잘못되었습니다.");
                    continue;
                }
                if (Value(branch, "target") as string != "SelectedLivingAlly")
                    Error(path + ".target", "SelectedLivingAlly가 필요합니다.");
                if (!(Value(branch, "when") is IReadOnlyDictionary<string, object> when) || when.Any(pair =>
                    !(pair.Value is string value) || !AllowedCondition(pair.Key, value)))
                {
                    Error(path + ".when", "분기 조건이 잘못되었습니다.");
                    continue;
                }
                string subject = Value(when, "subject") as string;
                string hp = Value(when, "hp") as string;
                string element = Value(when, "element") as string;
                if (!seen.Add((subject, hp, element))) Error(path + ".when", "중복 분기입니다.");
                string limit = subject != null ? "OncePerEntity" : hp != null ? null : "ActiveSameDefinition";
                if (limit == null ? branch.ContainsKey("limit") : Value(branch, "limit") as string != limit)
                    Error(path + ".limit", "분기 적용 한도가 잘못되었습니다.");
                if (!(Value(branch, "steps") is IReadOnlyList<object> steps) || steps.Count == 0)
                {
                    Error(path + ".steps", "비어 있지 않은 단계 배열이 필요합니다.");
                    continue;
                }
                var operations = new string[steps.Count];
                for (int j = 0; j < steps.Count; j++)
                {
                    string stepPath = $"{path}.steps[{j}]";
                    if (!(steps[j] is IReadOnlyDictionary<string, object> step))
                    {
                        Error(stepPath, "단계 객체가 필요합니다.");
                        continue;
                    }
                    operations[j] = Value(step, "op") as string;
                    ValidateStep(step, operations[j], subject == null ? "RoundEnd" : Lifetime, stepPath, refs, Error);
                }
                if (!operations.SequenceEqual(ExpectedOperations(subject, hp, element)))
                    Error(path + ".steps", "조건에 맞는 효과 단계와 순서가 필요합니다.");
            }
            if (!Families.Any(seen.SetEquals))
                Error("branches", "승인된 배타 분기 구성과 일치하지 않습니다.");
            return refs;
        }

        private static bool AllowedCondition(string key, string value) => key switch
        {
            "subject" => Subjects.Contains(value),
            "element" => Elements.Contains(value),
            "hp" => value == "Full" || value == "BelowMax",
            _ => false
        };

        private static IEnumerable<string> ExpectedOperations(string subject, string hp, string element) => subject switch
        {
            "Traitless" => new[] { "GrantDeathTrait" },
            "TransformableElemental" => new[] { "TransformElement" },
            "UnseededYoungWolf" => new[] { "ActivateEvolution" },
            "Other" => new[] { "MaxHpAdd", "AllyAtkAdd", "Shield" },
            "ElementEnhancementEligible" => element switch
            {
                "Fire" => new[] { "AllyAtkAdd" },
                "Water" => new[] { "Shield" },
                "Wind" => new[] { "AllyAtkAdd", "Shield" },
                "Earth" => new[] { "DefAdd" },
                _ => Array.Empty<string>()
            },
            _ => new[] { hp == "Full" ? "Shield" : hp == "BelowMax" ? "Heal" : "AllyAtkAdd" }
        };

        private static void ValidateStep(IReadOnlyDictionary<string, object> step, string op, string lifetime, string path,
            List<(string, string, StaticContentKind)> refs, Action<string, string> error)
        {
            void CheckFields(params string[] fields)
            {
                if (!HasFields(step, fields)) error(path, "연산별 필수·금지 필드가 일치하지 않습니다.");
            }
            void Reference(string field, StaticContentKind kind)
            {
                CheckFields("op", field);
                if (Value(step, field) is string target && !string.IsNullOrWhiteSpace(target))
                    refs.Add((path + "." + field, target, kind));
                else
                    error(path + "." + field, "참조 ID가 필요합니다.");
            }
            switch (op)
            {
                case "AllyAtkAdd":
                case "MaxHpAdd":
                case "DefAdd":
                    CheckFields("op", "amount", "duration");
                    if (Value(step, "duration") as string != lifetime)
                        error(path + ".duration", "능력치 강화 수명이 잘못되었습니다.");
                    break;
                case "Heal":
                case "Damage":
                case "Shield":
                    CheckFields("op", "amount");
                    break;
                case "TransformElement":
                    Reference("formCardId", StaticContentKind.Card);
                    return;
                case "ActivateEvolution":
                    Reference("pathId", StaticContentKind.EvolutionPath);
                    return;
                case "GrantDeathTrait":
                    CheckFields("op", "duration", "deathTargets", "followUp");
                    if (Value(step, "duration") as string != Lifetime ||
                        !(Value(step, "deathTargets") is IReadOnlyDictionary<string, object> targets) ||
                        !HasFields(targets, "DirectAttackCounter", "EnemyDirectAttack") ||
                        Value(targets, "DirectAttackCounter") as string != "RecordedDefender" ||
                        Value(targets, "EnemyDirectAttack") as string != "RecordedAttacker")
                        error(path, "사망 특성의 수명 또는 사망 원인별 대상이 잘못되었습니다.");
                    if (!(Value(step, "followUp") is IReadOnlyDictionary<string, object> follow) ||
                        !HasFields(follow, "op", "mode", "amount") || Value(follow, "op") as string != "Damage" ||
                        Value(follow, "mode") as string != "FixedShieldable" || !PositiveInt(Value(follow, "amount")))
                        error(path + ".followUp", "Shield가 흡수하는 고정 피해 단계가 필요합니다.");
                    return;
                default:
                    error(path + ".op", "승인된 단계 연산이 필요합니다.");
                    return;
            }
            if (!PositiveInt(Value(step, "amount"))) error(path + ".amount", "양의 32비트 정수가 필요합니다.");
        }

        private static bool HasFields(IReadOnlyDictionary<string, object> obj, params string[] fields) =>
            obj.Count == fields.Length && fields.All(obj.ContainsKey);

        private static object Value(IReadOnlyDictionary<string, object> obj, string key) =>
            obj.TryGetValue(key, out var value) ? value : null;

        private static bool PositiveInt(object value) =>
            value is int i && i > 0 || value is long l && l > 0 && l <= int.MaxValue;
    }
}
