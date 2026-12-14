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
            var rootFields = family == "F7" ? RootFields.Concat(LimitFields)
                : MonsterFamilyRootFields.TryGetValue(family ?? "", out string[] monsterRoot) ? RootFields.Concat(monsterRoot) : RootFields;
            foreach (string field in row.Columns.Except(rootFields).OrderBy(f => f, StringComparer.Ordinal))
                Error(field, "복합 효과 루트에서 허용되지 않는 필드입니다.");
            if (!(raw is IReadOnlyList<object> branches) || branches.Count == 0)
            {
                Error("branches", "비어 있지 않은 분기 배열이 필요합니다.");
                return refs;
            }
            if (OfficialFusionRecipes.ContainsKey(id) && family != "F10")
                Error("branches", "공식 융합 스킬은 F10 융합 레시피 선택이어야 합니다 (FIX-02).");
            if (IsMonsterFamily(family))
            {
                ValidateMonsterFamily(id, family, row, branches, refs, Error);
                return refs;
            }
            if (family == "F11")
            {
                ValidateSequenceFamily(branches, refs, Error);
                return refs;
            }
            if (IsSkillFamily(family))
            {
                ValidateSingleStepFamily(id, family, branches, refs, Error);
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
            // RD-18 §6.4 (IMP-039B 사용자 A안 승인): ELE 클래스 스킬 F10~F13
            ["FusionRecipeSelection"] = "F10",
            ["PreSelectedSequence"] = "F11",
            ["SelectedDiscardFusionMaterial"] = "F12",
            ["DrawPileTop"] = "F13",
            // RD-18 §6.5 (IMP-040B 사용자 A안 승인): 몬스터 특성 전용 F14 소환 순차 효과, F15 융합 결과 강화 묶음
            ["MonsterSummonSequence"] = "F14",
            ["FusionResultBundle"] = "F15",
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
                else if (op == "Fuse") found.Add(ClassAbility.Fusion); // RD-18 §6.4 F10 (FIX-05)
                foreach (var child in obj.Values) CollectStepAbilities(child, found);
            }
            else if (node is IReadOnlyList<object> list)
            {
                foreach (var child in list) CollectStepAbilities(child, found);
            }
        }

        /// <summary>
        /// RD-18 §6.4 F10~F13 (IMP-039B): 스킬 카드의 effectId 단독으로만 참조하는 복합 효과인지 (FIX-05).
        /// </summary>
        internal static bool IsSkillOnlyComposite(DataRow row)
        {
            if (row == null || row.Str("kind") != "Composite" || !row.TryGetRaw("branches", out var raw) ||
                !(raw is IReadOnlyList<object> branches) || branches.Count == 0)
                return false;
            return IsSkillFamily(ClassFamily(branches));
        }

        /// <summary>
        /// RD-18 §6.4 FIX-05: F10~F13 효과는 스킬 카드의 effectId 단독으로만 참조한다.
        /// effectIds 결합(Sacrifice·Fusion HandlerId 포함), 몬스터 카드, 아군 몬스터 참조를 거부한다 (staging·전체 카탈로그 공통).
        /// </summary>
        internal static void ValidateSkillOnlyReferences(string table, string id, DataRow row,
            IReadOnlyDictionary<string, DataRow> effects, List<DataValidationError> errors)
        {
            var refs = new List<(string field, string effectId)>();
            if (row.TryGetRaw("effectId", out object single) && single is string effectId) refs.Add(("effectId", effectId));
            if (row.TryGetRaw("effectIds", out object rawList) && rawList is IReadOnlyList<object> list)
                for (int i = 0; i < list.Count; i++)
                    if (list[i] is string item) refs.Add(($"effectIds[{i}]", item));
            bool soleSkill = table == SchemaTableNames.CardDef && row.Str("kind") == "Skill" && !row.ContainsColumn("effectIds");
            foreach (var (field, target) in refs)
            {
                if (effects.TryGetValue(target, out DataRow effect) && IsSkillOnlyComposite(effect) && !(soleSkill && field == "effectId"))
                    errors.Add(new DataValidationError(table, id, field, SchemaErrorKind.RuleInvariantViolation, target,
                        $"ELE 스킬 복합 효과 '{target}'는 스킬 카드의 effectId 단독으로만 참조할 수 있습니다 (RD-18 §6.4)."));
            }
        }

        private static bool IsMonsterFamily(string family) => family == "F14" || family == "F15";

        /// <summary>RD-18 §6.5 F14·F15: 같은 클래스 몬스터 도메인의 AllyMonsterDef만 참조하는 몬스터 특성 전용 복합 효과인지 (FIX-05).</summary>
        internal static bool IsMonsterOnlyComposite(DataRow row)
        {
            if (row == null || row.Str("kind") != "Composite" || !row.TryGetRaw("branches", out var raw) ||
                !(raw is IReadOnlyList<object> branches) || branches.Count == 0)
                return false;
            return IsMonsterFamily(ClassFamily(branches));
        }

        private static readonly Dictionary<string, string[]> MonsterFamilyRootFields = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["F14"] = new[] { "triggerEvent", "targetScope" },
            ["F15"] = new[] { "triggerEvent", "targetScope", "entityCombatLimit", "successRule" },
        };

        private sealed class MonsterFamilyShape
        {
            public string Trigger, Scope, SuccessRule, Limit, To;
            public string[] BranchFields;
            public string[] Operations;
            public string[][] StepFields;
        }

        // RD-18 §6.5: 분기 1개, when {}, 단계 수·순서·대상·필드 고정
        private static readonly Dictionary<string, MonsterFamilyShape> MonsterFamilyShapes = new Dictionary<string, MonsterFamilyShape>(StringComparer.Ordinal)
        {
            ["F14"] = new MonsterFamilyShape
            {
                Trigger = "OnSummon", Scope = "EnemyOne", To = "SelectedEnemy",
                BranchFields = new[] { "target", "when", "steps" },
                Operations = new[] { "Damage", "ApplyStatus" },
                StepFields = new[] { new[] { "op", "to", "amount", "mode" }, new[] { "op", "to", "statusId", "amount", "after" } },
            },
            ["F15"] = new MonsterFamilyShape
            {
                Trigger = "FusionResultPlaced", Scope = "PlacedFusionResult", SuccessRule = "BundleTargetBuffed", Limit = "OncePerEntity",
                To = "PlacedFusionResult",
                BranchFields = new[] { "target", "when", "limit", "steps" },
                Operations = new[] { "MaxHpAdd", "AllyAtkAdd", "Shield" },
                StepFields = new[] { new[] { "op", "to", "amount", "duration" }, new[] { "op", "to", "amount", "duration" }, new[] { "op", "to", "amount" } },
            },
        };

        // RD-15 R3-C 공식 수치: 단계별 amount, F15 entityCombatLimit, F14 상태
        private static readonly Dictionary<string, (long[] amounts, int? entityLimit, string statusId)> OfficialMonsterComposites =
            new Dictionary<string, (long[], int?, string)>(StringComparer.Ordinal)
            {
                ["EFF.MON.ELE.FS07"] = (new long[] { 6, 3 }, null, "STATUS_BURN"),
                ["EFF.MON.ELE.TP03.B"] = (new long[] { 3, 2, 5 }, 2, null),
            };

        /// <summary>RD-18 §6.5 F14 분출 순차 효과·F15 융합 결과 강화 묶음 (FIX-03·FIX-04). Python validate_monster_family와 같은 판정.</summary>
        private static void ValidateMonsterFamily(string id, string family, DataRow row, IReadOnlyList<object> branches,
            List<(string, string, StaticContentKind)> refs, Action<string, string> error)
        {
            var shape = MonsterFamilyShapes[family];
            OfficialMonsterComposites.TryGetValue(id, out var official);
            if (!(row.TryGetRaw("triggerEvent", out object trigger) && trigger as string == shape.Trigger))
                error("triggerEvent", $"{family}는 triggerEvent {shape.Trigger}가 필요합니다.");
            if (!(row.TryGetRaw("targetScope", out object scope) && scope as string == shape.Scope))
                error("targetScope", $"{family}는 targetScope {shape.Scope}가 필요합니다.");
            if (family == "F15")
            {
                if (!(row.TryGetRaw("entityCombatLimit", out object limit) && MonsterTraitSchema.TryInt(limit, out int count) && count >= 1))
                    error("entityCombatLimit", "1 이상 정수 entityCombatLimit가 필요합니다.");
                else if (official.entityLimit.HasValue && count != official.entityLimit.Value)
                    error("entityCombatLimit", $"공식 수치 {official.entityLimit.Value}와 다릅니다 (RD-15 R3-C).");
                if (!(row.TryGetRaw("successRule", out object rule) && rule as string == shape.SuccessRule))
                    error("successRule", $"successRule {shape.SuccessRule}가 필요합니다.");
            }
            if (branches.Count != 1)
                error("branches", "분기 1개가 필요합니다.");
            for (int i = 0; i < branches.Count; i++)
            {
                string path = $"branches[{i}]";
                var branch = (IReadOnlyDictionary<string, object>)branches[i];
                if (branch.Keys.Except(shape.BranchFields).Any())
                    error(path, "분기 객체 또는 필드가 잘못되었습니다.");
                if (!(Value(branch, "when") is IReadOnlyDictionary<string, object> when) || when.Count != 0)
                    error(path + ".when", "분기 조건은 빈 객체여야 합니다.");
                if (shape.Limit != null && Value(branch, "limit") as string != shape.Limit)
                    error(path + ".limit", "분기 적용 한도가 잘못되었습니다.");
                if (!(Value(branch, "steps") is IReadOnlyList<object> steps) || steps.Count != shape.Operations.Length ||
                    !steps.All(s => s is IReadOnlyDictionary<string, object>) ||
                    !steps.Select(s => Value((IReadOnlyDictionary<string, object>)s, "op") as string).SequenceEqual(shape.Operations))
                {
                    error(path + ".steps", $"단계 {string.Join(" → ", shape.Operations)}가 순서대로 필요합니다.");
                    continue;
                }
                for (int j = 0; j < steps.Count; j++)
                {
                    string stepPath = $"{path}.steps[{j}]";
                    var step = (IReadOnlyDictionary<string, object>)steps[j];
                    if (Value(step, "to") as string != shape.To)
                        error(stepPath + ".to", $"대상은 {shape.To}여야 합니다.");
                    if (!PositiveInt(Value(step, "amount")))
                        error(stepPath + ".amount", "양의 32비트 정수가 필요합니다.");
                    else if (official.amounts != null && !IsInteger(Value(step, "amount"), official.amounts[j]))
                        error(stepPath + ".amount", $"공식 수치 {official.amounts[j]}와 다릅니다 (RD-15 R3-C).");
                    if (step.ContainsKey("mode") && Value(step, "mode") as string != "SkillDamageFormula")
                        error(stepPath + ".mode", "SkillDamageFormula가 필요합니다.");
                    if (step.ContainsKey("after") && Value(step, "after") as string != "Survived")
                        error(stepPath + ".after", "선행 피해 결과 조건은 Survived여야 합니다.");
                    if (step.ContainsKey("duration") && Value(step, "duration") as string != Lifetime)
                        error(stepPath + ".duration", "능력치 강화 수명이 잘못되었습니다.");
                    if (step.ContainsKey("statusId"))
                    {
                        if (!(Value(step, "statusId") is string status) || string.IsNullOrWhiteSpace(status))
                            error(stepPath + ".statusId", "참조 ID가 필요합니다.");
                        else
                        {
                            refs.Add((stepPath + ".statusId", status, StaticContentKind.Status));
                            if (official.statusId != null && status != official.statusId)
                                error(stepPath + ".statusId", $"공식 상태 {official.statusId}와 다릅니다 (RD-15 R3-C).");
                        }
                    }
                    if (!HasFields(step, shape.StepFields[j]))
                        error(stepPath, "연산별 필수·금지 필드가 일치하지 않습니다.");
                }
            }
        }

        private static bool IsSkillFamily(string family) => family == "F10" || family == "F11" || family == "F12" || family == "F13";

        // FIX-02: 공식 융합 스킬의 레시피 목록 (RD-15 R3-C 기믹 스킬, RD-18 부록 §6). 추가·누락·대체·순서 변경을 거부한다.
        private static readonly Dictionary<string, string[]> OfficialFusionRecipes = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["EFF.ELE.GK01"] = new[] { "FUS.ELE.01", "FUS.ELE.03", "FUS.ELE.04" },
            ["EFF.ELE.GK02"] = new[] { "FUS.ELE.02", "FUS.ELE.05", "FUS.ELE.06" },
            ["EFF.ELE.GK03"] = new[] { "FUS.ELE.01", "FUS.ELE.02", "FUS.ELE.07" },
            ["EFF.ELE.GK04"] = new[] { "FUS.ELE.01", "FUS.ELE.02", "FUS.ELE.03", "FUS.ELE.04", "FUS.ELE.05", "FUS.ELE.06", "FUS.ELE.07" },
        };

        private sealed class SequenceShape
        {
            public Dictionary<string, string> When;
            public string Limit, After;
            public string[] First, Second;
        }

        // F11 승인 형태 6종: (1단계 op, to, 2단계 op, to) -> 분기 조건, 분기 한도, 단계별 필드 집합, 2단계 after
        private static readonly Dictionary<(string, string, string, string), SequenceShape> SequenceShapes =
            new Dictionary<(string, string, string, string), SequenceShape>
            {
                [("RemoveStatus", "SelectedEnemy", "Shield", "SelectedAlly")] = new SequenceShape
                {
                    First = new[] { "op", "to", "statusId", "maxAmount" }, Second = new[] { "op", "to", "amountPerRemoved" }
                },
                [("AllyAtkAdd", "SelectedAlly", "ApplyStatus", "SelectedAlly")] = new SequenceShape
                {
                    Limit = "ActiveSameDefinition",
                    First = new[] { "op", "to", "amount", "duration" }, Second = new[] { "op", "to", "statusId", "amount" }
                },
                [("Damage", "SelectedEnemy", "Damage", "RemainingEnemyMonsters")] = new SequenceShape
                {
                    After = "Killed",
                    First = new[] { "op", "to", "amount", "mode" }, Second = new[] { "op", "to", "amount", "mode", "after" }
                },
                [("RemoveStatus", "SelectedAlly", "Shield", "SelectedAlly")] = new SequenceShape
                {
                    When = new Dictionary<string, string> { ["precondition"] = "SelectedAllyHasStatus" },
                    First = new[] { "op", "to", "statusId", "all" }, Second = new[] { "op", "to", "amount" }
                },
                [("Draw", "Player", "Shield", "SelectedAlly")] = new SequenceShape
                {
                    First = new[] { "op", "to", "amount" }, Second = new[] { "op", "to", "amount" }
                },
                [("Damage", "SelectedEnemy", "ApplyStatus", "SelectedEnemy")] = new SequenceShape
                {
                    When = new Dictionary<string, string> { ["precondition"] = "LivingAllyFusionResult" }, After = "Survived",
                    First = new[] { "op", "to", "amount", "mode" }, Second = new[] { "op", "to", "statusId", "amount", "after" }
                },
            };

        /// <summary>F10 융합 레시피 선택, F12 버린 더미 융합 재료 회수, F13 뽑을 더미 위 검사 (RD-18 §6.4).</summary>
        private static void ValidateSingleStepFamily(string id, string family, IReadOnlyList<object> branches,
            List<(string, string, StaticContentKind)> refs, Action<string, string> error)
        {
            if (branches.Count != 1)
                error("branches", "승인된 배타 분기 구성과 일치하지 않습니다.");
            for (int i = 0; i < branches.Count; i++)
            {
                string path = $"branches[{i}]";
                var branch = (IReadOnlyDictionary<string, object>)branches[i];
                if (branch.Keys.Except(new[] { "target", "when", "steps", "limit" }).Any())
                {
                    error(path, "분기 객체 또는 필드가 잘못되었습니다.");
                    continue;
                }
                if (branch.ContainsKey("limit")) error(path + ".limit", "분기 적용 한도가 잘못되었습니다.");
                if (!(Value(branch, "when") is IReadOnlyDictionary<string, object> when) || when.Count != 0)
                {
                    error(path + ".when", "분기 조건이 잘못되었습니다.");
                    continue;
                }
                if (!(Value(branch, "steps") is IReadOnlyList<object> steps) || steps.Count != 1)
                {
                    error(path + ".steps", "단계 1개가 필요합니다.");
                    continue;
                }
                string stepPath = path + ".steps[0]";
                if (!(steps[0] is IReadOnlyDictionary<string, object> step))
                {
                    error(stepPath, "단계 객체가 필요합니다.");
                    continue;
                }
                string op = Value(step, "op") as string;
                string[] expected;
                if (family == "F10")
                {
                    if (op != "Fuse")
                    {
                        error(stepPath + ".op", "승인된 단계 연산이 필요합니다.");
                        continue;
                    }
                    expected = new[] { "op", "recipeIds" };
                    var recipes = Value(step, "recipeIds") as IReadOnlyList<object>;
                    if (!IsUniqueIdList(recipes, 1))
                        error(stepPath + ".recipeIds", "중복 없는 융합 레시피 ID 1개 이상이 필요합니다.");
                    else
                    {
                        if (OfficialFusionRecipes.TryGetValue(id, out string[] official) && !recipes.Cast<string>().SequenceEqual(official))
                            error(stepPath + ".recipeIds", "승인된 레시피 목록과 정확히 일치해야 합니다 (FIX-02).");
                        for (int k = 0; k < recipes.Count; k++)
                            refs.Add(($"{stepPath}.recipeIds[{k}]", (string)recipes[k], StaticContentKind.FusionRecipe));
                    }
                }
                else
                {
                    if (op != "MoveToHand")
                    {
                        error(stepPath + ".op", "승인된 단계 연산이 필요합니다.");
                        continue;
                    }
                    expected = family == "F13" ? new[] { "op", "cardFilter", "depth" } : new[] { "op", "cardFilter" };
                    if (Value(step, "cardFilter") as string != "FusionMaterialMonsterCard")
                        error(stepPath + ".cardFilter", "FusionMaterialMonsterCard만 허용됩니다.");
                    object depth = Value(step, "depth");
                    if (family == "F13" && !(depth is int d && d == 3 || depth is long l && l == 3))
                        error(stepPath + ".depth", "depth는 정수 3이어야 합니다 (FIX-01).");
                }
                if (!HasFields(step, expected))
                    error(stepPath, "연산별 필수·금지 필드가 일치하지 않습니다.");
            }
        }

        /// <summary>F11 지정 대상 순차 효과: 승인 형태 6종만 허용한다 (RD-18 §6.4).</summary>
        private static void ValidateSequenceFamily(IReadOnlyList<object> branches,
            List<(string, string, StaticContentKind)> refs, Action<string, string> error)
        {
            if (branches.Count != 1)
                error("branches", "승인된 배타 분기 구성과 일치하지 않습니다.");
            for (int i = 0; i < branches.Count; i++)
            {
                string path = $"branches[{i}]";
                var branch = (IReadOnlyDictionary<string, object>)branches[i];
                if (branch.Keys.Except(new[] { "target", "when", "steps", "limit" }).Any())
                {
                    error(path, "분기 객체 또는 필드가 잘못되었습니다.");
                    continue;
                }
                if (!(Value(branch, "steps") is IReadOnlyList<object> steps) || steps.Count != 2)
                {
                    error(path + ".steps", "단계 2개가 필요합니다.");
                    continue;
                }
                bool objects = true;
                for (int j = 0; j < steps.Count; j++)
                {
                    if (steps[j] is IReadOnlyDictionary<string, object> s)
                    {
                        // Python composite_refs와 같이 상태 단계의 statusId는 형태 판정과 별개로 참조 검사한다.
                        string op = Value(s, "op") as string;
                        if ((op == "ApplyStatus" || op == "RemoveStatus") && Value(s, "statusId") is string status && !string.IsNullOrWhiteSpace(status))
                            refs.Add(($"{path}.steps[{j}].statusId", status, StaticContentKind.Status));
                        continue;
                    }
                    error($"{path}.steps[{j}]", "단계 객체가 필요합니다.");
                    objects = false;
                }
                if (!objects) continue;
                var first = (IReadOnlyDictionary<string, object>)steps[0];
                var second = (IReadOnlyDictionary<string, object>)steps[1];
                var key = (Value(first, "op") as string, Value(first, "to") as string, Value(second, "op") as string, Value(second, "to") as string);
                if (!SequenceShapes.TryGetValue(key, out var shape))
                {
                    error(path + ".steps", "승인된 순차 효과 형태와 일치하지 않습니다.");
                    continue;
                }
                var when = Value(branch, "when") as IReadOnlyDictionary<string, object>;
                var expectedWhen = shape.When ?? new Dictionary<string, string>();
                if (when == null || when.Count != expectedWhen.Count || expectedWhen.Any(p => Value(when, p.Key) as string != p.Value))
                    error(path + ".when", "분기 조건이 잘못되었습니다.");
                if (shape.Limit == null ? branch.ContainsKey("limit") : Value(branch, "limit") as string != shape.Limit)
                    error(path + ".limit", "분기 적용 한도가 잘못되었습니다.");
                var fields = new[] { shape.First, shape.Second };
                for (int j = 0; j < 2; j++)
                {
                    string stepPath = $"{path}.steps[{j}]";
                    var step = (IReadOnlyDictionary<string, object>)steps[j];
                    foreach (string field in fields[j].Where(step.ContainsKey).Where(f => f != "op" && f != "to").OrderBy(f => f, StringComparer.Ordinal))
                    {
                        string message = SequenceValueError(field, Value(step, field), shape.After);
                        if (message != null) error(stepPath + "." + field, message);
                    }
                    if (!HasFields(step, fields[j]))
                        error(stepPath, "연산별 필수·금지 필드가 일치하지 않습니다.");
                }
            }
        }

        private static string SequenceValueError(string field, object value, string after)
        {
            switch (field)
            {
                case "amount":
                case "maxAmount":
                case "amountPerRemoved":
                    return PositiveInt(value) ? null : "양의 32비트 정수가 필요합니다.";
                case "statusId":
                    return value is string s && !string.IsNullOrWhiteSpace(s) ? null : "참조 ID가 필요합니다.";
                case "duration":
                    return value as string == "NextRoundEnd" ? null : "능력치 강화 수명이 잘못되었습니다.";
                case "mode":
                    return value as string == "SkillDamageFormula" ? null : "SkillDamageFormula가 필요합니다.";
                case "all":
                    return value is bool b && b ? null : "all: true가 필요합니다.";
                case "after":
                    return value as string == after ? null : "선행 피해 결과 조건이 잘못되었습니다.";
                default:
                    return null;
            }
        }

        private static bool IsUniqueIdList(IReadOnlyList<object> list, int minimum) =>
            list != null && list.Count >= minimum && list.All(v => v is string t && !string.IsNullOrWhiteSpace(t)) &&
            list.Cast<string>().Distinct(StringComparer.Ordinal).Count() == list.Count;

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
