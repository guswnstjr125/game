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

            row.TryGetRaw("branches", out var raw);
            var branchList = raw as IReadOnlyList<object>;
            string family = branchList != null && branchList.Count > 0 ? ClassFamily(branchList) : null;
            var rootFields = family == "F7" ? RootFields.Concat(LimitFields) : RootFields;
            foreach (string field in row.Columns.Except(rootFields).OrderBy(f => f, StringComparer.Ordinal))
                Error(field, "복합 효과 루트에서 허용되지 않는 필드입니다.");
            if (!(raw is IReadOnlyList<object> branches) || branches.Count == 0)
            {
                Error("branches", "비어 있지 않은 분기 배열이 필요합니다.");
                return refs;
            }
            if (family != null)
            {
                ValidateClassFamily(family, row, branches, refs, Error);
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

        // RD-18 §6.2 (IMP-039A 사용자 승인): 클래스 스킬 복합 효과 패밀리 F6~F9. 대상 하나가 패밀리를 정한다.
        private static readonly string[] RootFields = { "id", "displayName", "kind", "branches" };
        private static readonly string[] LimitFields = { "limitScope", "limitCount", "successRule" };
        private static readonly Dictionary<string, string> ClassFamilies = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["LockedEnemyMonsters"] = "F6",
            ["SelectedDiscardCard"] = "F7",
            ["AllySlots"] = "F8",
            ["OtherLivingAllies"] = "F9",
        };
        private static readonly string[] LockedCounts = { "One", "TwoOrMore" };
        private static readonly string[] TokenSlots = { "FirstEmpty", "SacrificeReserved" };

        /// <summary>RD-18 §6.2 F8: 희생 예약 슬롯에 토큰을 만드는 복합 효과인지 (필수 희생 카드 전용, RD-08 R3-C).</summary>
        internal static bool UsesSacrificeReservedSlot(DataRow row)
        {
            if (row == null || row.Str("kind") != "Composite" || !row.TryGetRaw("branches", out var raw) || !(raw is IReadOnlyList<object> branches))
                return false;
            return branches.OfType<IReadOnlyDictionary<string, object>>()
                .Select(b => Value(b, "steps") as IReadOnlyList<object>)
                .Where(steps => steps != null)
                .Any(steps => steps.OfType<IReadOnlyDictionary<string, object>>().Any(step => Value(step, "slot") as string == "SacrificeReserved"));
        }

        /// <summary>
        /// RD-08 §4.1·P03·P04 (PM-CHECK-01): 복합 효과 단계가 실행하는 클래스 전용 능력. Heal은 전투 중 회복, ActivateEvolution은 진화다.
        /// 원소 변환·피의 낙인·Shield·ATK 강화 같은 비전용 단계는 권한 대상이 아니다.
        /// </summary>
        internal static IEnumerable<ClassAbility> StepAbilities(DataRow row)
        {
            var found = new HashSet<ClassAbility>();
            if (row != null && row.Str("kind") == "Composite" && row.TryGetRaw("branches", out var raw))
                CollectStepAbilities(raw, found);
            return found.OrderBy(a => a);
        }

        private static void CollectStepAbilities(object node, HashSet<ClassAbility> found)
        {
            if (node is IReadOnlyDictionary<string, object> obj)
            {
                string op = Value(obj, "op") as string;
                if (op == "Heal") found.Add(ClassAbility.CombatHeal);
                else if (op == "ActivateEvolution") found.Add(ClassAbility.Evolution);
                foreach (var child in obj.Values) CollectStepAbilities(child, found);
            }
            else if (node is IReadOnlyList<object> list)
            {
                foreach (var child in list) CollectStepAbilities(child, found);
            }
        }

        private static string ClassFamily(IReadOnlyList<object> branches)
        {
            if (!branches.All(b => b is IReadOnlyDictionary<string, object>)) return null;
            var targets = branches.Select(b => Value((IReadOnlyDictionary<string, object>)b, "target") as string).Distinct().ToArray();
            return targets.Length == 1 && targets[0] != null && ClassFamilies.TryGetValue(targets[0], out string family) ? family : null;
        }

        private static string[] ClassFamilyOperations(string family) => family switch
        {
            "F6" => new[] { "ApplyStatus" },
            "F7" => new[] { "MoveToHand" },
            "F8" => new[] { "CreateToken" },
            _ => new[] { "AllyAtkAdd" }
        };

        private static void ValidateClassFamily(string family, DataRow row, IReadOnlyList<object> branches,
            List<(string, string, StaticContentKind)> refs, Action<string, string> error)
        {
            if (family == "F7")
            {
                if (!row.TryGetRaw("limitScope", out var scope) || scope as string != "Round")
                    error("limitScope", "Round 한도가 필요합니다.");
                if (!row.TryGetRaw("limitCount", out var count) || !IsInteger(count, 1))
                    error("limitCount", "라운드당 1회 한도가 필요합니다.");
                if (!row.TryGetRaw("successRule", out var rule) || rule as string != "CardMovedToHand")
                    error("successRule", "CardMovedToHand 성공 규칙이 필요합니다.");
            }
            var seen = new List<string>();
            var statuses = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < branches.Count; i++)
            {
                string path = $"branches[{i}]";
                var branch = (IReadOnlyDictionary<string, object>)branches[i];
                if (branch.Keys.Except(new[] { "target", "when", "steps", "limit" }).Any())
                {
                    error(path, "분기 객체 또는 필드가 잘못되었습니다.");
                    continue;
                }
                var when = Value(branch, "when") as IReadOnlyDictionary<string, object>;
                if (family == "F6")
                {
                    if (when == null || when.Count != 1 || !(Value(when, "lockedCount") is string locked) || !LockedCounts.Contains(locked))
                    {
                        error(path + ".when", "분기 조건이 잘못되었습니다.");
                        continue;
                    }
                    if (seen.Contains(locked)) error(path + ".when", "중복 분기입니다.");
                    seen.Add(locked);
                }
                else if (when == null || when.Count != 0)
                {
                    error(path + ".when", "분기 조건이 잘못되었습니다.");
                    continue;
                }
                string limit = family == "F9" ? "ActiveSameDefinition" : null;
                if (limit == null ? branch.ContainsKey("limit") : Value(branch, "limit") as string != limit)
                    error(path + ".limit", "분기 적용 한도가 잘못되었습니다.");
                if (!(Value(branch, "steps") is IReadOnlyList<object> steps) || steps.Count == 0)
                {
                    error(path + ".steps", "비어 있지 않은 단계 배열이 필요합니다.");
                    continue;
                }
                var operations = new string[steps.Count];
                for (int j = 0; j < steps.Count; j++)
                {
                    string stepPath = $"{path}.steps[{j}]";
                    if (!(steps[j] is IReadOnlyDictionary<string, object> step))
                    {
                        error(stepPath, "단계 객체가 필요합니다.");
                        continue;
                    }
                    operations[j] = Value(step, "op") as string;
                    ValidateClassFamilyStep(family, step, operations[j], stepPath, refs, error);
                    if (operations[j] == "ApplyStatus") statuses.Add(Value(step, "statusId") as string ?? "");
                }
                if (!operations.SequenceEqual(ClassFamilyOperations(family)))
                    error(path + ".steps", "조건에 맞는 효과 단계와 순서가 필요합니다.");
            }
            int expectedBranches = family == "F6" ? 2 : 1;
            if (branches.Count != expectedBranches || family == "F6" && !(seen.Count == 2 && LockedCounts.All(seen.Contains)))
                error("branches", "승인된 배타 분기 구성과 일치하지 않습니다.");
            if (statuses.Count > 1)
                error("branches", "대상 수 분기는 같은 상태를 부여해야 합니다.");
        }

        private static void ValidateClassFamilyStep(string family, IReadOnlyDictionary<string, object> step, string op, string path,
            List<(string, string, StaticContentKind)> refs, Action<string, string> error)
        {
            string[] expected;
            void Reference(string field, StaticContentKind kind)
            {
                if (Value(step, field) is string target && !string.IsNullOrWhiteSpace(target))
                    refs.Add((path + "." + field, target, kind));
                else
                    error(path + "." + field, "참조 ID가 필요합니다.");
            }
            if (op == "ApplyStatus" && family == "F6")
            {
                expected = new[] { "op", "statusId", "amount" };
                Reference("statusId", StaticContentKind.Status);
            }
            else if (op == "MoveToHand" && family == "F7")
            {
                expected = new[] { "op", "cardFilter" };
                if (Value(step, "cardFilter") as string != "OriginalMonsterCard")
                    error(path + ".cardFilter", "OriginalMonsterCard만 허용됩니다.");
            }
            else if (op == "CreateToken" && family == "F8")
            {
                bool hasId = step.ContainsKey("tokenId"), hasChoices = step.ContainsKey("tokenChoices");
                expected = hasId && hasChoices
                    ? new[] { "op", "tokenId", "tokenChoices", "amount", "slot", "onCreated", "<exclusive>" }
                    : new[] { "op", hasChoices ? "tokenChoices" : "tokenId", "amount", "slot", "onCreated" };
                if (hasChoices)
                {
                    var choices = Value(step, "tokenChoices") as IReadOnlyList<object>;
                    if (choices == null || choices.Count < 2 || choices.Any(c => !(c is string t) || string.IsNullOrWhiteSpace(t)) ||
                        choices.Cast<object>().Distinct().Count() != choices.Count)
                        error(path + ".tokenChoices", "중복 없는 토큰 ID 2개 이상이 필요합니다.");
                    else
                        for (int k = 0; k < choices.Count; k++) refs.Add(($"{path}.tokenChoices[{k}]", (string)choices[k], StaticContentKind.Token));
                }
                if (hasId || !hasChoices) Reference("tokenId", StaticContentKind.Token);
                if (!(Value(step, "slot") is string slot) || !TokenSlots.Contains(slot))
                    error(path + ".slot", "FirstEmpty 또는 SacrificeReserved가 필요합니다.");
                if (!(Value(step, "onCreated") is IReadOnlyList<object> follow) || follow.Count != 1 ||
                    !(follow[0] is IReadOnlyDictionary<string, object> shield) || !HasFields(shield, "op", "amount") ||
                    Value(shield, "op") as string != "Shield" || !PositiveInt(Value(shield, "amount")))
                    error(path + ".onCreated", "생성된 개체에만 적용하는 Shield 단계 1개가 필요합니다.");
            }
            else if (op == "AllyAtkAdd" && family == "F9")
            {
                expected = new[] { "op", "amount", "duration" };
                if (Value(step, "duration") as string != "NextRoundEnd")
                    error(path + ".duration", "능력치 강화 수명이 잘못되었습니다.");
            }
            else
            {
                error(path + ".op", "승인된 단계 연산이 필요합니다.");
                return;
            }
            if (expected.Contains("amount") && !PositiveInt(Value(step, "amount")))
                error(path + ".amount", "양의 32비트 정수가 필요합니다.");
            if (!HasFields(step, expected))
                error(path, "연산별 필수·금지 필드가 일치하지 않습니다.");
        }

        private static bool IsInteger(object value, long expected) =>
            value is int i && i == expected || value is long l && l == expected || value is double d && d == expected && Math.Floor(d) == d;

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
