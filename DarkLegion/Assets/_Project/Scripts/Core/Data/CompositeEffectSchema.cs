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
                if (OfficialBeaShapes.ContainsKey(id)) Error("kind", $"공식 BEA 효과 '{id}'는 Composite여야 합니다 (RD-15 R3-D, RD-18 §6.4·§6.6 PM-FIX-01).");
                if (OfficialMonsterFamilies.TryGetValue(id, out string officialFamily))
                    Error("kind", $"공식 몬스터 복합 특성 '{id}'는 Composite {officialFamily}여야 합니다 (RD-18 §6.5·§6.7 FIX-04).");
                if (row.ContainsColumn("branches")) Error("branches", "Composite 전용 필드입니다.");
                return refs;
            }

            row.TryGetRaw("branches", out var raw);
            var branchList = raw as IReadOnlyList<object>;
            string family = branchList != null && branchList.Count > 0 ? ClassFamily(branchList) : null;
            var rootFields = family == "F7" && !IsF7ExhaustLimitOmittedId(id) ? RootFields.Concat(LimitFields)
                : MonsterFamilyRootFields.TryGetValue(family ?? "", out string[] monsterRoot) ? RootFields.Concat(monsterRoot) : RootFields;
            foreach (string field in row.Columns.Except(rootFields).OrderBy(f => f, StringComparer.Ordinal))
                Error(field, "복합 효과 루트에서 허용되지 않는 필드입니다.");
            if (!(raw is IReadOnlyList<object> branches) || branches.Count == 0)
            {
                Error("branches", "비어 있지 않은 분기 배열이 필요합니다.");
                return refs;
            }
            if (family == TrapDataSchema.Family)
            {
                // 묶음의 모양은 TrapDataSchema.ValidateEffect가 맡고, 여기서는 상태 참조만 넘긴다.
                if (!TrapDataSchema.IsTrapEffect(row)) Error("triggerEvent", "TrapTriggered 묶음은 함정 발동 조건이 필요합니다 (DR-03).");
                foreach (var (step, path) in StepsOf(branches))
                    if (Value(step, "statusId") is string status && !string.IsNullOrWhiteSpace(status))
                        refs.Add((path + ".statusId", status, StaticContentKind.Status));
                return refs;
            }
            if (OfficialFusionRecipes.ContainsKey(id) && family != "F10")
                Error("branches", "공식 융합 스킬은 F10 융합 레시피 선택이어야 합니다 (FIX-02).");
            if (OfficialBeaShapes.TryGetValue(id, out var beaShape) && (family != beaShape.family || BeaShapeSignature(family, branches) != beaShape.signature))
                Error("branches", $"공식 BEA 효과 '{id}'는 승인된 {beaShape.family} 형태({beaShape.signature})여야 합니다 (RD-15 R3-D, RD-18 §6.4·§6.6 PM-FIX-01).");
            if (OfficialMonsterFamilies.TryGetValue(id, out string monsterFamily) && family != monsterFamily)
                Error("branches", $"공식 몬스터 복합 특성 '{id}'는 승인된 {monsterFamily} 형태여야 합니다 (RD-18 §6.5·§6.7 FIX-04).");
            if (IsMonsterFamily(family))
            {
                ValidateMonsterFamily(id, family, row, branches, refs, Error);
                return refs;
            }
            if (family == "F11")
            {
                ValidateSequenceFamily(id, branches, refs, Error);
                return refs;
            }
            if (family == "F16")
            {
                ValidateBeaSkillFamily(id, branches, Error);
                return refs;
            }
            if (family == "F17")
            {
                ValidateRoundAllyEvolutionFamily(id, branches, Error);
                return refs;
            }
            if (family == "F19")
            {
                ValidateMultiHealFamily(branches, Error);
                return refs;
            }
            if (family == "F20")
            {
                ValidateReviveFamily(branches, Error);
                return refs;
            }
            if (family == "F22")
            {
                ValidateCommonSkillRecallFamily(id, branches, Error);
                return refs;
            }
            if (IsEleSingleStepFamily(family))
            {
                ValidateSingleStepFamily(id, family, branches, refs, Error);
                return refs;
            }
            if (family != null)
            {
                ValidateClassFamily(id, family, row, branches, refs, Error);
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
                    // RD-18 §6.10 D-1: 무조건 분기의 수명은 공식 ID별(G05 NextRoundEnd)로 정하고, 그 밖은 RoundEnd다.
                    string stepLife = subject != null ? Lifetime : hp == null && element == null ? F1Unconditional(id).duration : "RoundEnd";
                    ValidateStep(step, operations[j], stepLife, stepPath, refs, Error);
                }
                if (!operations.SequenceEqual(ExpectedOperations(id, subject, hp, element)))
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
            // RD-18 §6.6 (IMP-039C 사용자 A안 승인): BEA 클래스 스킬 F16(진화 진행·진화 후 강화·진화 조건 피해), F17(라운드 진화 반응 드로우)
            ["SelectedActiveIncompleteAlly"] = "F16",
            ["SelectedEvolvedAlly"] = "F16",
            ["SelectedEnemy"] = "F16",
            ["RoundAllyEvolution"] = "F17",
            // RD-18 §6.7 (IMP-040C 사용자 A안 승인 D-5): 몬스터 특성 전용 F18 진화 아군 강화 묶음
            ["EvolvedAllyBundle"] = "F18",
            // RD-18 §6.8 (IMP-039D 사용자 A안 승인 D-2·D-3): HOL 스킬 전용 F19 다중 대상 회복, F20 부활
            ["SelectedHealableAllies"] = "F19",
            ["SelectedReviveCandidate"] = "F20",
            // RD-18 §6.9 (IMP-040D 사용자 A안 승인 D-1): 몬스터 특성 전용 F21 부활 아군 지원 묶음 (EFF.MON.HOL.TP01.B 전용)
            ["RevivedAllyBundle"] = "F21",
            // RD-18 §6.10 (IMP-039E 사용자 A안 승인 D-2): 공용 스킬 전용 F22 버린 더미 공용 비몬스터 스킬 회수 (EFF.COM.G23 전용)
            ["SelectedDiscardCommonSkill"] = "F22",
            // 상세 설계 §6.3.6·§8.2 DR-03 (IMP-093): 함정 전용 F23 두 단계 묶음 (delayed 카드 전용)
            [TrapDataSchema.BranchTarget] = TrapDataSchema.Family,
        };
        private static readonly string[] LockedCounts = { "One", "TwoOrMore" };
        private static readonly string[] TokenSlots = { "FirstEmpty", "SacrificeReserved" };

        // RD-15 R3-D·RD-18 §6.2·§6.4·§6.6 (IMP-039C PM-FIX-01): 공식 BEA 복합 효과 ID별 승인 패밀리와 형태 서명.
        // 서명은 F11이면 (1단계 op/to/2단계 op/to), 그 밖에는 분기 target이다. 나머지 조건·한도·필드·수치는 각 패밀리 검사가 맡는다.
        private static readonly Dictionary<string, (string family, string signature)> OfficialBeaShapes =
            new Dictionary<string, (string, string)>(StringComparer.Ordinal)
            {
                ["EFF.BEA.GK08"] = ("F7", "SelectedDiscardCard"),
                ["EFF.BEA.SK02"] = ("F11", "Shield/SelectedAlly/Draw/Player"),
                ["EFF.BEA.SK08"] = ("F11", "MaxHpAdd/SelectedAlly/Shield/SelectedAlly"),
                ["EFF.BEA.GK07"] = ("F11", "MaxHpAdd/SelectedEvolvableAlly/Shield/SelectedEvolvableAlly"),
                ["EFF.BEA.GK01"] = ("F16", "SelectedActiveIncompleteAlly"),
                ["EFF.BEA.GK03"] = ("F16", "SelectedEvolvedAlly"),
                ["EFF.BEA.GK06"] = ("F16", "SelectedEnemy"),
                ["EFF.BEA.GK04"] = ("F17", "RoundAllyEvolution"),
            };

        private static string BeaShapeSignature(string family, IReadOnlyList<object> branches)
        {
            if (!(branches[0] is IReadOnlyDictionary<string, object> branch)) return null;
            if (family != "F11") return Value(branch, "target") as string;
            if (!(Value(branch, "steps") is IReadOnlyList<object> steps) || steps.Count != 2) return null;
            return string.Join("/", steps.Select(s => s is IReadOnlyDictionary<string, object> d ? $"{Value(d, "op")}/{Value(d, "to")}" : "?"));
        }

        // RD-18 §6.2·§6.6 (IMP-039C C1·FIX-01): 공식 F7 Exhaust 예외는 EFF.BEA.GK08 하나만 허용한다.
        private static bool IsF7ExhaustLimitOmittedId(string effectId) =>
            string.Equals(effectId, "EFF.BEA.GK08", StringComparison.Ordinal);

        // RD-18 §6.2·§6.6·§6.8 (IMP-039C·IMP-039D FIX-05): Exhaust가 필수인 공식 BEA·HOL 스킬 효과.
        private static readonly HashSet<string> ExhaustRequiredEffectIds = new HashSet<string>(StringComparer.Ordinal)
        {
            "EFF.BEA.GK01", "EFF.BEA.GK08",
            "EFF.HOL.SK04", "EFF.HOL.SK05", "EFF.HOL.RK01", "EFF.HOL.RK02", "EFF.HOL.RK03", "EFF.HOL.RK04",
            // RD-15 R4-B·R4-C (IMP-039E FIX-04): 예비 자원·예비 패 회수·허무·타락한 의지·망각
            "EFF.COM.G08", "EFF.COM.G23", "EFF.CUR_001", "EFF.CUR_003", "EFF.CUR_005",
        };

        /// <summary>RD-18 §6.2·§6.6: CardDef.exhaust == true가 필수인 공식 효과(EFF.BEA.GK01, EFF.BEA.GK08)의 누락 여부를 검증한다.</summary>
        internal static void ValidateRequiredCardExhaust(string cardId, DataRow cardRow, List<DataValidationError> errors)
        {
            if (cardRow == null) return;
            var refs = new List<string>();
            if (cardRow.TryGetRaw("effectId", out object single) && single is string eid) refs.Add(eid);
            if (cardRow.TryGetRaw("effectIds", out object rawList) && rawList is IReadOnlyList<object> list)
                foreach (object item in list)
                    if (item is string s) refs.Add(s);
            bool hasExhaust = cardRow.TryGetRaw("exhaust", out object rawExhaust) && rawExhaust is bool b && b;
            foreach (string target in refs)
            {
                if (ExhaustRequiredEffectIds.Contains(target) && !hasExhaust)
                {
                    errors.Add(new DataValidationError(SchemaTableNames.CardDef, cardId, "exhaust",
                        SchemaErrorKind.RuleInvariantViolation, target,
                        $"효과 '{target}'를 참조하는 카드는 exhaust: true가 필수입니다 (RD-18 §6.2·§6.6)."));
                }
            }
        }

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
                else if (op == "ActivateEvolution" || op == "AdvanceEvolutionProgress") found.Add(ClassAbility.Evolution); // RD-18 §6.6 F16 (FIX-05)
                else if (op == "Fuse") found.Add(ClassAbility.Fusion); // RD-18 §6.4 F10 (FIX-05)
                else if (op == "Revive") found.Add(ClassAbility.Revive); // RD-18 §6.8 F20 (FIX-06)
                foreach (var child in obj.Values) CollectStepAbilities(child, found);
            }
            else if (node is IReadOnlyList<object> list)
            {
                foreach (var child in list) CollectStepAbilities(child, found);
            }
        }

        /// <summary>
        /// RD-18 §6.2·§6.4·§6.6 (IMP-039B·IMP-039C FIX-06): 스킬 카드의 effectId 단독으로만 참조하는 복합 효과인지.
        /// F7, F10~F13, F16, F17이 대상이다.
        /// </summary>
        internal static bool IsSkillOnlyComposite(DataRow row)
        {
            if (row == null || row.Str("kind") != "Composite" || !row.TryGetRaw("branches", out var raw) ||
                !(raw is IReadOnlyList<object> branches) || branches.Count == 0)
                return false;
            return IsSkillOnlyFamily(ClassFamily(branches));
        }

        /// <summary>RD-18 §6.6 FIX-06: 모든 공식 효과 참조 위치(7개 논리 테이블) 목록.</summary>
        internal static readonly string[] AllEffectReferenceTables =
        {
            SchemaTableNames.CardDef,
            SchemaTableNames.AllyMonsterDef,
            SchemaTableNames.RelicDef,
            SchemaTableNames.NodeBuffDef,
            SchemaTableNames.FloorEffectDef,
            SchemaTableNames.EnemyDef,
            SchemaTableNames.BossPatternDef,
        };

        /// <summary>
        /// RD-18 §6.2·§6.4·§6.6 FIX-06: 스킬 전용 복합 효과(F7·F10~F13·F16·F17)는 스킬 카드의 effectId 단독으로만 참조한다.
        /// CardDef.effectIds, 비스킬 CardDef, AllyMonsterDef, RelicDef, NodeBuffDef, FloorEffectDef, EnemyDef, BossPatternDef 참조를 모두 거부한다.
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
                        $"스킬 복합 효과 '{target}'는 스킬 카드의 effectId 단독으로만 참조할 수 있습니다 (RD-18 §6.2·§6.4·§6.6)."));
            }
        }

        private static bool IsMonsterFamily(string family) => family == "F14" || family == "F15" || family == "F18" || family == "F21";

        // RD-18 §6.5·§6.7·§6.9 FIX-02·FIX-04: 공식 몬스터 복합 특성 ID별 승인 패밀리. 단일 kind나 다른 유효 Composite 형태로 바꾸는 우회를 막는다.
        private static readonly Dictionary<string, string> OfficialMonsterFamilies = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["EFF.MON.ELE.FS07"] = "F14", ["EFF.MON.ELE.TP03.B"] = "F15",
            ["EFF.MON.BEA.TP01"] = "F18", ["EFF.MON.BEA.EV05"] = "F18",
            ["EFF.MON.HOL.TP01.B"] = "F21",
        };

        /// <summary>RD-18 §6.5·§6.7·§6.9 F14·F15·F18·F21: 같은 클래스 몬스터 도메인의 AllyMonsterDef만 참조하는 몬스터 특성 전용 복합 효과인지 (FIX-05).</summary>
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
            ["F18"] = new[] { "triggerEvent", "targetScope", "entityCombatLimit", "successRule", "limitShareKey" },
            ["F21"] = new[] { "triggerEvent", "targetScope", "originalCardCombatLimit", "successRule" },
            [TrapDataSchema.Family] = new[] { "triggerEvent", "targetScope" },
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
            // RD-18 §6.7 D-5: F15 구조를 재사용하되 Fusion 전용 발동·대상과 분기 OncePerEntity를 상속하지 않는다. 성공 1회가 공유 한도 1회를 쓴다.
            ["F18"] = new MonsterFamilyShape
            {
                Trigger = "OtherAllyEvolved", Scope = "EvolvedAlly", SuccessRule = "BundleTargetBuffed", To = "EvolvedAlly",
                BranchFields = new[] { "target", "when", "steps" },
                Operations = new[] { "AllyAtkAdd", "Shield" },
                StepFields = new[] { new[] { "op", "to", "amount", "duration" }, new[] { "op", "to", "amount" } },
            },
            // RD-18 §6.9 D-1·FIX-02·03 (IMP-040D): EFF.MON.HOL.TP01.B 발키리 부활 지원 묶음 전용. 원본 카드 한도 3 + 결과 개체당 최대 1회(OncePerEntity).
            ["F21"] = new MonsterFamilyShape
            {
                Trigger = "OtherAllyRevived", Scope = "RevivedAlly", SuccessRule = "BundleTargetBuffed", Limit = "OncePerEntity", To = "RevivedAlly",
                BranchFields = new[] { "target", "when", "limit", "steps" },
                Operations = new[] { "AllyAtkAdd", "Shield" },
                StepFields = new[] { new[] { "op", "to", "amount", "duration" }, new[] { "op", "to", "amount" } },
            },
        };

        // RD-15 공식 수치: 단계별 amount, 전투 한도(F15·F18 entityCombatLimit / F21 originalCardCombatLimit), F14 상태
        private static readonly Dictionary<string, (long[] amounts, int? entityLimit, string statusId)> OfficialMonsterComposites =
            new Dictionary<string, (long[], int?, string)>(StringComparer.Ordinal)
            {
                ["EFF.MON.ELE.FS07"] = (new long[] { 6, 3 }, null, "STATUS_BURN"),
                ["EFF.MON.ELE.TP03.B"] = (new long[] { 3, 2, 5 }, 2, null),
                // RD-15 R3-D (IMP-040C D-5): 숲의 군주 ATK +2·Shield 3, 고대 늑대신 ATK +2·Shield 5, 합산 개체당 3회
                ["EFF.MON.BEA.TP01"] = (new long[] { 2, 3 }, 3, null),
                ["EFF.MON.BEA.EV05"] = (new long[] { 2, 5 }, 3, null),
                // RD-15 R3-E (IMP-040D D-1): 발키리 ATK +2·Shield 3, 원본 카드당 3회
                ["EFF.MON.HOL.TP01.B"] = (new long[] { 2, 3 }, 3, null),
            };

        /// <summary>RD-18 §6.5 F14·F15, §6.7 F18, §6.9 F21 검증. Python validate_monster_family와 같은 판정.</summary>
        private static void ValidateMonsterFamily(string id, string family, DataRow row, IReadOnlyList<object> branches,
            List<(string, string, StaticContentKind)> refs, Action<string, string> error)
        {
            var shape = MonsterFamilyShapes[family];
            OfficialMonsterComposites.TryGetValue(id, out var official);
            if (family == "F21" && id != "EFF.MON.HOL.TP01.B")
                error("branches", "F21(RevivedAllyBundle)은 공식 효과 'EFF.MON.HOL.TP01.B' 전용입니다 (RD-18 §6.9 FIX-02).");
            if (!(row.TryGetRaw("triggerEvent", out object trigger) && trigger as string == shape.Trigger))
                error("triggerEvent", $"{family}는 triggerEvent {shape.Trigger}가 필요합니다.");
            if (!(row.TryGetRaw("targetScope", out object scope) && scope as string == shape.Scope))
                error("targetScope", $"{family}는 targetScope {shape.Scope}가 필요합니다.");
            if (family == "F15" || family == "F18")
            {
                if (!(row.TryGetRaw("entityCombatLimit", out object limit) && MonsterTraitSchema.TryInt(limit, out int count) && count >= 1))
                    error("entityCombatLimit", "1 이상 정수 entityCombatLimit가 필요합니다.");
                else if (official.entityLimit.HasValue && count != official.entityLimit.Value)
                    error("entityCombatLimit", $"공식 수치 {official.entityLimit.Value}와 다릅니다 (RD-15 R3-C).");
                if (!(row.TryGetRaw("successRule", out object rule) && rule as string == shape.SuccessRule))
                    error("successRule", $"successRule {shape.SuccessRule}가 필요합니다.");
            }
            else if (family == "F21")
            {
                if (!(row.TryGetRaw("originalCardCombatLimit", out object limit) && MonsterTraitSchema.TryInt(limit, out int count) && count >= 1))
                    error("originalCardCombatLimit", "1 이상 정수 originalCardCombatLimit가 필요합니다 (RD-18 §6.9 D-1).");
                else if (official.entityLimit.HasValue && count != official.entityLimit.Value)
                    error("originalCardCombatLimit", $"공식 수치 {official.entityLimit.Value}와 다릅니다 (RD-15 R3-E).");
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

        private static bool IsEleSingleStepFamily(string family) => family == "F10" || family == "F12" || family == "F13";

        private static bool IsSkillOnlyFamily(string family) =>
            family == "F7" || family == "F10" || family == "F11" || family == "F12" || family == "F13"
            || family == "F16" || family == "F17" || family == "F19" || family == "F20" || family == "F22" || family == TrapDataSchema.Family;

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
            public Dictionary<string, string>[] AllowedWhens;
            public string Limit, After, Duration;
            public string[] First, Second;
        }

        private static Dictionary<string, string>[] Whens(params Dictionary<string, string>[] list) => list;

        // F11 승인 형태 13종 (ELE 6 + IMP-039C BEA 3 + IMP-039D HOL 4): (1단계 op, to, 2단계 op, to) -> 허용 분기 조건 목록, 분기 한도, 단계별 필드 집합, after, duration
        private static readonly Dictionary<(string, string, string, string), SequenceShape> SequenceShapes =
            new Dictionary<(string, string, string, string), SequenceShape>
            {
                [("RemoveStatus", "SelectedEnemy", "Shield", "SelectedAlly")] = new SequenceShape
                {
                    First = new[] { "op", "to", "statusId", "maxAmount" }, Second = new[] { "op", "to", "amountPerRemoved" }
                },
                [("AllyAtkAdd", "SelectedAlly", "ApplyStatus", "SelectedAlly")] = new SequenceShape
                {
                    Limit = "ActiveSameDefinition", Duration = "NextRoundEnd",
                    First = new[] { "op", "to", "amount", "duration" }, Second = new[] { "op", "to", "statusId", "amount" }
                },
                [("Damage", "SelectedEnemy", "Damage", "RemainingEnemyMonsters")] = new SequenceShape
                {
                    After = "Killed",
                    First = new[] { "op", "to", "amount", "mode" }, Second = new[] { "op", "to", "amount", "mode", "after" }
                },
                [("RemoveStatus", "SelectedAlly", "Shield", "SelectedAlly")] = new SequenceShape
                {
                    AllowedWhens = Whens(new Dictionary<string, string> { ["precondition"] = "SelectedAllyHasStatus" }),
                    First = new[] { "op", "to", "statusId", "all" }, Second = new[] { "op", "to", "amount" }
                },
                [("Draw", "Player", "Shield", "SelectedAlly")] = new SequenceShape
                {
                    First = new[] { "op", "to", "amount" }, Second = new[] { "op", "to", "amount" }
                },
                [("Damage", "SelectedEnemy", "ApplyStatus", "SelectedEnemy")] = new SequenceShape
                {
                    AllowedWhens = Whens(new Dictionary<string, string> { ["precondition"] = "LivingAllyFusionResult" }, new Dictionary<string, string>()),
                    After = "Survived",
                    First = new[] { "op", "to", "amount", "mode" }, Second = new[] { "op", "to", "statusId", "amount", "after" }
                },
                // RD-18 §6.4 (IMP-039C C2·FIX-02): BEA 순차 스킬 3종
                [("Shield", "SelectedAlly", "Draw", "Player")] = new SequenceShape
                {
                    First = new[] { "op", "to", "amount" }, Second = new[] { "op", "to", "amount" }
                },
                [("MaxHpAdd", "SelectedAlly", "Shield", "SelectedAlly")] = new SequenceShape
                {
                    Limit = "OncePerEntity", Duration = Lifetime,
                    First = new[] { "op", "to", "amount", "duration" }, Second = new[] { "op", "to", "amount" }
                },
                [("MaxHpAdd", "SelectedEvolvableAlly", "Shield", "SelectedEvolvableAlly")] = new SequenceShape
                {
                    Limit = "OncePerEntity", Duration = Lifetime,
                    First = new[] { "op", "to", "amount", "duration" }, Second = new[] { "op", "to", "amount" }
                },
                // RD-18 §6.8 (IMP-039D D-1·FIX-02): HOL 순차 스킬 신규 3키 (SK02는 위 Damage→ApplyStatus의 when={} 변형)
                [("ApplyStatus", "SelectedEnemy", "Shield", "SelectedAlly")] = new SequenceShape
                {
                    First = new[] { "op", "to", "statusId", "amount" }, Second = new[] { "op", "to", "amount" }
                },
                [("Heal", "SelectedHealableAlly", "Shield", "SelectedHealableAlly")] = new SequenceShape
                {
                    After = "Healed",
                    First = new[] { "op", "to", "amount" }, Second = new[] { "op", "to", "amount", "after" }
                },
                [("Heal", "SelectedHealableAlly", "Draw", "Player")] = new SequenceShape
                {
                    After = "Healed",
                    First = new[] { "op", "to", "amount" }, Second = new[] { "op", "to", "amount", "after" }
                },
                // RD-18 §6.10 (IMP-039E D-2·FIX-08): G22 보급 선별 전용 형태 (SequenceShapeOwners)
                [("Discard", "SelectedHandCard", "Draw", "Player")] = new SequenceShape
                {
                    First = new[] { "op", "to", "cardFilter" }, Second = new[] { "op", "to", "amount" }
                },
            };

        private static readonly Dictionary<string, Dictionary<string, string>> OfficialSequenceWhenExact =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal)
            {
                ["EFF.ELE.GK08"] = new Dictionary<string, string>(StringComparer.Ordinal) { ["precondition"] = "LivingAllyFusionResult" },
            };

        private static readonly HashSet<string> F20CandidateFilters = new HashSet<string>(StringComparer.Ordinal)
        {
            "EligibleOriginal", "OriginalCostAtMost", "HasOwnOnReviveTrait"
        };

        // RD-15 R3-E · RD-18 §6.8 (IMP-039D): 공식 HOL 카드 34종 고정 명세
        private static readonly Dictionary<string, (string name, string kind, int cost, string reference, bool exhaust)> OfficialHolCards =
            new Dictionary<string, (string, string, int, string, bool)>(StringComparer.Ordinal)
            {
                ["RD15_C_HOL_NM01"] = ("이단 심판관", "Monster", 1, "RD15_M_HOL_NM01", false),
                ["RD15_C_HOL_NM02"] = ("철퇴병", "Monster", 1, "RD15_M_HOL_NM02", false),
                ["RD15_C_HOL_NM03"] = ("고위 심판관", "Monster", 2, "RD15_M_HOL_NM03", false),
                ["RD15_C_HOL_NM04"] = ("빛의 창병", "Monster", 2, "RD15_M_HOL_NM04", false),
                ["RD15_C_HOL_NM05"] = ("방패병", "Monster", 2, "RD15_M_HOL_NM05", false),
                ["RD15_C_HOL_NM06"] = ("신성한 수도사", "Monster", 1, "RD15_M_HOL_NM06", false),
                ["RD15_C_HOL_NM07"] = ("견습 사제", "Monster", 1, "RD15_M_HOL_NM07", false),
                ["RD15_C_HOL_NM08"] = ("분향의 시종", "Monster", 1, "RD15_M_HOL_NM08", false),
                ["RD15_C_HOL_NM09"] = ("구원자", "Monster", 2, "RD15_M_HOL_NM09", false),
                ["RD15_C_HOL_NM10"] = ("성소 수호자", "Monster", 2, "RD15_M_HOL_NM10", false),
                ["RD15_C_HOL_NM11"] = ("축복받은 성기사", "Monster", 2, "RD15_M_HOL_NM11", false),
                ["RD15_C_HOL_NM12"] = ("성소 종지기", "Monster", 1, "RD15_M_HOL_NM12", false),
                ["RD15_C_HOL_NM13"] = ("전장의 부제", "Monster", 2, "RD15_M_HOL_NM13", false),
                ["RD15_C_HOL_NM14"] = ("순례의 수문장", "Monster", 2, "RD15_M_HOL_NM14", false),
                ["RD15_C_HOL_NM15"] = ("서임 기사", "Monster", 2, "RD15_M_HOL_NM15", false),
                ["RD15_C_HOL_TP01"] = ("발키리", "Monster", 3, "RD15_M_HOL_TP01", false),
                ["RD15_C_HOL_TP02"] = ("대천사", "Monster", 3, "RD15_M_HOL_TP02", false),
                ["RD15_C_HOL_TP03"] = ("성역 기사", "Monster", 3, "RD15_M_HOL_TP03", false),
                ["RD15_C_HOL_SK01"] = ("빛의 장막", "Skill", 1, "EFF.HOL.SK01", false),
                ["RD15_C_HOL_SK02"] = ("징벌의 십자가", "Skill", 2, "EFF.HOL.SK02", false),
                ["RD15_C_HOL_SK03"] = ("심판의 일격", "Skill", 2, "EFF.HOL.SK03", false),
                ["RD15_C_HOL_SK04"] = ("최후의 심판", "Skill", 3, "EFF.HOL.SK04", true),
                ["RD15_C_HOL_SK05"] = ("신의 가호", "Skill", 3, "EFF.HOL.SK05", true),
                ["RD15_C_HOL_SK06"] = ("성수 봉함", "Skill", 1, "EFF.HOL.SK06", false),
                ["RD15_C_HOL_SK07"] = ("금빛 사슬", "Skill", 2, "EFF.HOL.SK07", false),
                ["RD15_C_HOL_SK08"] = ("묵도의 장막", "Skill", 2, "EFF.HOL.SK08", false),
                ["RD15_C_HOL_HK01"] = ("응급 축도", "Skill", 1, "EFF.HOL.HK01", false),
                ["RD15_C_HOL_HK02"] = ("봉합의 성언", "Skill", 2, "EFF.HOL.HK02", false),
                ["RD15_C_HOL_HK03"] = ("나누는 은총", "Skill", 2, "EFF.HOL.HK03", false),
                ["RD15_C_HOL_HK04"] = ("상흔의 준비", "Skill", 2, "EFF.HOL.HK04", false),
                ["RD15_C_HOL_RK01"] = ("부활의 기도", "Skill", 2, "EFF.HOL.RK01", true),
                ["RD15_C_HOL_RK02"] = ("새벽의 호명", "Skill", 1, "EFF.HOL.RK02", true),
                ["RD15_C_HOL_RK03"] = ("구국의 종소리", "Skill", 3, "EFF.HOL.RK03", true),
                ["RD15_C_HOL_RK04"] = ("잃은 이름의 성가", "Skill", 2, "EFF.HOL.RK04", true),
            };

        private static readonly Dictionary<string, (string kind, int amount, string scope, string filter)> OfficialHolSingleEffects =
            new Dictionary<string, (string, int, string, string)>(StringComparer.Ordinal)
            {
                ["EFF.HOL.SK01"] = ("Shield", 2, "AllLivingAllyMonsters", "ShieldAbsorbAndExpire"),
                ["EFF.HOL.SK03"] = ("Damage", 7, "EnemyOne", "SkillDamageFormula"),
                ["EFF.HOL.SK04"] = ("Damage", 5, "AllEnemyMonsters", "SkillDamageFormula"),
                ["EFF.HOL.SK05"] = ("Shield", 5, "AllLivingAllyMonsters", "ShieldAbsorbAndExpire"),
                ["EFF.HOL.SK08"] = ("Shield", 7, "AllyOne", "ShieldAbsorbAndExpire"),
                ["EFF.HOL.HK02"] = ("Heal", 8, "SelectedHealableAlly", null),
            };

        private static readonly Dictionary<string, string> OfficialHolCompositeBranches =
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["EFF.HOL.SK02"] = "[{\"steps\":[{\"amount\":5,\"mode\":\"SkillDamageFormula\",\"op\":\"Damage\",\"to\":\"SelectedEnemy\"},{\"after\":\"Survived\",\"amount\":1,\"op\":\"ApplyStatus\",\"statusId\":\"STATUS_WEAK\",\"to\":\"SelectedEnemy\"}],\"target\":\"PreSelectedSequence\",\"when\":{}}]",
                ["EFF.HOL.SK06"] = "[{\"steps\":[{\"all\":true,\"op\":\"RemoveStatus\",\"statusId\":\"STATUS_POISON\",\"to\":\"SelectedAlly\"},{\"amount\":2,\"op\":\"Shield\",\"to\":\"SelectedAlly\"}],\"target\":\"PreSelectedSequence\",\"when\":{\"precondition\":\"SelectedAllyHasStatus\"}}]",
                ["EFF.HOL.SK07"] = "[{\"steps\":[{\"amount\":1,\"op\":\"ApplyStatus\",\"statusId\":\"STATUS_BIND\",\"to\":\"SelectedEnemy\"},{\"amount\":3,\"op\":\"Shield\",\"to\":\"SelectedAlly\"}],\"target\":\"PreSelectedSequence\",\"when\":{}}]",
                ["EFF.HOL.HK01"] = "[{\"steps\":[{\"amount\":3,\"op\":\"Heal\",\"to\":\"SelectedHealableAlly\"},{\"after\":\"Healed\",\"amount\":2,\"op\":\"Shield\",\"to\":\"SelectedHealableAlly\"}],\"target\":\"PreSelectedSequence\",\"when\":{}}]",
                ["EFF.HOL.HK03"] = "[{\"maxTargets\":2,\"minTargets\":1,\"steps\":[{\"amount\":4,\"op\":\"Heal\"}],\"target\":\"SelectedHealableAllies\",\"when\":{}}]",
                ["EFF.HOL.HK04"] = "[{\"steps\":[{\"amount\":5,\"op\":\"Heal\",\"to\":\"SelectedHealableAlly\"},{\"after\":\"Healed\",\"amount\":1,\"op\":\"Draw\",\"to\":\"Player\"}],\"target\":\"PreSelectedSequence\",\"when\":{}}]",
                ["EFF.HOL.RK01"] = "[{\"steps\":[{\"candidateFilter\":\"EligibleOriginal\",\"op\":\"Revive\"}],\"target\":\"SelectedReviveCandidate\",\"when\":{}}]",
                ["EFF.HOL.RK02"] = "[{\"steps\":[{\"candidateFilter\":\"OriginalCostAtMost\",\"maxCost\":1,\"op\":\"Revive\"}],\"target\":\"SelectedReviveCandidate\",\"when\":{}}]",
                ["EFF.HOL.RK03"] = "[{\"steps\":[{\"candidateFilter\":\"EligibleOriginal\",\"onRevived\":[{\"amount\":6,\"op\":\"Shield\"}],\"op\":\"Revive\"}],\"target\":\"SelectedReviveCandidate\",\"when\":{}}]",
                ["EFF.HOL.RK04"] = "[{\"steps\":[{\"candidateFilter\":\"HasOwnOnReviveTrait\",\"onRevived\":[{\"amount\":3,\"op\":\"Shield\"}],\"op\":\"Revive\"}],\"target\":\"SelectedReviveCandidate\",\"when\":{}}]",
            };

        private static string CanonicalJson(object value)
        {
            switch (value)
            {
                case null: return "null";
                case string s: return "\"" + s + "\"";
                case bool b: return b ? "true" : "false";
                case IReadOnlyDictionary<string, object> map:
                    return "{" + string.Join(",", map.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => "\"" + k.Key + "\":" + CanonicalJson(k.Value))) + "}";
                case IReadOnlyList<object> list:
                    return "[" + string.Join(",", list.Select(CanonicalJson)) + "]";
                case double d when Math.Floor(d) == d && d >= long.MinValue && d <= long.MaxValue:
                    return ((long)d).ToString(System.Globalization.CultureInfo.InvariantCulture);
                default:
                    return Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        /// <summary>RD-18 §6.8 (IMP-039D FIX-05): 공식 HOL 카드 34종 고정 검증 (staging·전체 카탈로그 공통).</summary>
        internal static void ValidateOfficialHolCardContract(string id, DataRow row, List<DataValidationError> errors)
        {
            if (row == null || !id.StartsWith("RD15_C_HOL_", StringComparison.Ordinal) ||
                id == "RD15_C_HOL_SM01" || id == "RD15_C_HOL_SS01")
                return;
            void Err(string field, string msg) => errors.Add(new DataValidationError(
                SchemaTableNames.CardDef, id, field, SchemaErrorKind.RuleInvariantViolation, "", msg));
            if (!OfficialHolCards.TryGetValue(id, out var spec))
            {
                Err("id", "공식 HOL 카드 34종에 등록되지 않은 ID입니다 (RD-18 §6.8).");
                return;
            }
            if (row.Str("displayName") != spec.name)
                Err("displayName", $"공식 HOL 카드 '{id}'의 displayName은 '{spec.name}'여야 합니다.");
            if (row.Str("kind") != spec.kind)
                Err("kind", $"공식 HOL 카드 '{id}'의 kind는 '{spec.kind}'여야 합니다.");
            if (row.Str("classId") != "CLASS.HOL")
                Err("classId", $"공식 HOL 카드 '{id}'의 classId는 'CLASS.HOL'이어야 합니다.");
            if (!row.TryGetRaw("cost", out object rawCost) || !IsInteger(rawCost, spec.cost))
                Err("cost", $"공식 HOL 카드 '{id}'의 cost는 {spec.cost}여야 합니다.");
            string[] allowed;
            if (spec.kind == "Monster")
            {
                if (row.Str("monsterId") != spec.reference)
                    Err("monsterId", $"공식 HOL 카드 '{id}'의 monsterId는 '{spec.reference}'여야 합니다.");
                allowed = new[] { "id", "displayName", "kind", "classId", "cost", "monsterId", "exhaust", "poolId" };
            }
            else
            {
                if (row.Str("effectId") != spec.reference)
                    Err("effectId", $"공식 HOL 카드 '{id}'의 effectId는 '{spec.reference}'여야 합니다.");
                allowed = new[] { "id", "displayName", "kind", "classId", "cost", "effectId", "exhaust", "poolId" };
            }
            bool hasExhaustCol = row.ContainsColumn("exhaust");
            bool isExhaustTrue = row.TryGetRaw("exhaust", out object rawEx) && rawEx is bool b && b;
            if (spec.exhaust)
            {
                if (!isExhaustTrue)
                    Err("exhaust", $"공식 HOL 카드 '{id}'는 exhaust: true가 필수입니다 (RD-15 R3-E, FIX-05).");
            }
            else if (hasExhaustCol)
            {
                Err("exhaust", $"공식 HOL 카드 '{id}'는 Exhaust가 금지된 카드입니다 (RD-15 R3-E, FIX-05).");
            }
            foreach (string extra in row.Columns.Except(allowed).OrderBy(f => f, StringComparer.Ordinal))
                Err(extra, $"공식 HOL 카드 '{id}'에 승인되지 않은 필드 '{extra}'입니다 (RD-18 §6.8).");
        }

        /// <summary>RD-18 §6.8 (IMP-039D D-1·FIX-01~04): SelectedHealableAlly Heal 전용 검사 및 공식 HOL 효과 16종 고정 검증.</summary>
        internal static void ValidateOfficialHolEffectContract(string id, DataRow row, List<DataValidationError> errors)
        {
            if (row == null) return;
            void Err(string field, string msg) => errors.Add(new DataValidationError(
                SchemaTableNames.EffectDef, id, field, SchemaErrorKind.RuleInvariantViolation, "", msg));
            string kind = row.Str("kind");
            if (kind != "Composite" && row.Str("targetScope") == "SelectedHealableAlly" && kind != "Heal")
                Err("targetScope", "SelectedHealableAlly는 Heal 전용 대상입니다 (RD-18 §6.8).");
            if (!id.StartsWith("EFF.HOL.", StringComparison.Ordinal) || id == "EFF.HOL.LIGHT")
                return;
            if (OfficialHolSingleEffects.TryGetValue(id, out var single))
            {
                if (kind != single.kind)
                    Err("kind", $"공식 HOL 효과 '{id}'의 kind는 '{single.kind}'여야 합니다 (RD-18 §6.8).");
                if (row.Str("applicationMode") != "Grant")
                    Err("applicationMode", $"공식 HOL 효과 '{id}'의 applicationMode는 'Grant'여야 합니다.");
                if (!row.TryGetRaw("amount", out object rawAmt) || !IsInteger(rawAmt, single.amount))
                    Err("amount", $"공식 HOL 효과 '{id}'의 amount는 {single.amount}여야 합니다.");
                if (row.Str("triggerEvent") != "CardPlayConfirmed")
                    Err("triggerEvent", $"공식 HOL 효과 '{id}'의 triggerEvent는 'CardPlayConfirmed'여야 합니다.");
                if (row.Str("targetScope") != single.scope)
                    Err("targetScope", $"공식 HOL 효과 '{id}'의 targetScope는 '{single.scope}'여야 합니다.");
                var allowed = new List<string> { "id", "displayName", "kind", "applicationMode", "amount", "triggerEvent", "targetScope" };
                if (single.filter != null)
                {
                    allowed.Add("sourceFilter");
                    if (row.Str("sourceFilter") != single.filter)
                        Err("sourceFilter", $"공식 HOL 효과 '{id}'의 sourceFilter는 '{single.filter}'여야 합니다.");
                }
                foreach (string extra in row.Columns.Except(allowed).OrderBy(f => f, StringComparer.Ordinal))
                    Err(extra, $"공식 HOL 효과 '{id}'에 승인되지 않은 필드 '{extra}'입니다 (RD-18 §6.8).");
                return;
            }
            if (OfficialHolCompositeBranches.TryGetValue(id, out string expectedBranches))
            {
                if (kind != "Composite")
                {
                    Err("kind", $"공식 HOL 효과 '{id}'는 Composite여야 합니다 (RD-18 §6.8).");
                    return;
                }
                row.TryGetRaw("branches", out object rawBranches);
                if (CanonicalJson(rawBranches) != expectedBranches)
                    Err("branches", $"공식 HOL 효과 '{id}'의 branches가 승인된 공식 계약과 일치하지 않습니다 (RD-15 R3-E, RD-18 §6.8).");
                return;
            }
            Err("id", "공식 HOL 효과 16종에 등록되지 않은 ID입니다 (RD-18 §6.8).");
        }

        // RD-15 R3-D 공식 BEA F11 수치 대조
        private static readonly Dictionary<string, long[]> OfficialSequenceAmounts = new Dictionary<string, long[]>(StringComparer.Ordinal)
        {
            ["EFF.BEA.SK02"] = new long[] { 2, 1 },
            ["EFF.BEA.SK08"] = new long[] { 2, 3 },
            ["EFF.BEA.GK07"] = new long[] { 3, 3 },
        };

        // RD-15 R3-D 공식 BEA F16·F17 수치 대조
        private static readonly Dictionary<string, long> OfficialBeaSingleAmounts = new Dictionary<string, long>(StringComparer.Ordinal)
        {
            ["EFF.BEA.GK01"] = 1,
            ["EFF.BEA.GK03"] = 3,
            ["EFF.BEA.GK04"] = 2,
            ["EFF.BEA.GK06"] = 8,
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

        /// <summary>F11 지정 대상 순차 효과: 승인 형태 9종(ELE 6 + BEA 3)만 허용한다 (RD-18 §6.4).</summary>
        private static void ValidateSequenceFamily(string id, IReadOnlyList<object> branches,
            List<(string, string, StaticContentKind)> refs, Action<string, string> error)
        {
            OfficialSequenceAmounts.TryGetValue(id, out long[] officialAmounts);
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
                if (SequenceShapeOwners.TryGetValue(key, out string shapeOwner) && id != shapeOwner)
                {
                    error(path + ".steps", $"이 순차 효과 형태는 {shapeOwner} 전용입니다 (RD-18 §6.10 FIX-08).");
                    continue;
                }
                var when = Value(branch, "when") as IReadOnlyDictionary<string, object>;
                bool WhenMatches(Dictionary<string, string> expectedWhen) =>
                    when != null && when.Count == expectedWhen.Count && expectedWhen.All(p => Value(when, p.Key) as string == p.Value);
                if (OfficialSequenceWhenExact.TryGetValue(id, out var exactWhen))
                {
                    if (!WhenMatches(exactWhen)) error(path + ".when", "분기 조건이 잘못되었습니다.");
                }
                else
                {
                    var allowedWhens = shape.AllowedWhens ?? Whens(new Dictionary<string, string>());
                    if (!allowedWhens.Any(WhenMatches))
                        error(path + ".when", "분기 조건이 잘못되었습니다.");
                }
                if (shape.Limit == null ? branch.ContainsKey("limit") : Value(branch, "limit") as string != shape.Limit)
                    error(path + ".limit", "분기 적용 한도가 잘못되었습니다.");
                var fields = new[] { shape.First, shape.Second };
                for (int j = 0; j < 2; j++)
                {
                    string stepPath = $"{path}.steps[{j}]";
                    var step = (IReadOnlyDictionary<string, object>)steps[j];
                    foreach (string field in fields[j].Where(step.ContainsKey).Where(f => f != "op" && f != "to").OrderBy(f => f, StringComparer.Ordinal))
                    {
                        string message = SequenceValueError(field, Value(step, field), shape.After, shape.Duration);
                        if (message != null) error(stepPath + "." + field, message);
                        else if (field == "amount" && officialAmounts != null && !IsInteger(Value(step, field), officialAmounts[j]))
                            error(stepPath + ".amount", $"공식 수치 {officialAmounts[j]}와 다릅니다 (RD-15 R3-D).");
                    }
                    if (!HasFields(step, fields[j]))
                        error(stepPath, "연산별 필수·금지 필드가 일치하지 않습니다.");
                }
            }
        }

        private static string SequenceValueError(string field, object value, string after, string duration)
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
                    return duration != null && value as string == duration ? null : "능력치 강화 수명이 잘못되었습니다.";
                case "mode":
                    return value as string == "SkillDamageFormula" ? null : "SkillDamageFormula가 필요합니다.";
                case "all":
                    return value is bool b && b ? null : "all: true가 필요합니다.";
                case "cardFilter":
                    return value as string == CommonSkillCardFilter ? null : "CommonNonMonsterSkillCard만 허용됩니다 (RD-18 §6.10).";
                case "after":
                    if (value as string == after) return null;
                    return after == "Healed" ? "선행 회복 결과 조건은 Healed여야 합니다 (RD-18 §6.8)." : "선행 피해 결과 조건이 잘못되었습니다.";
                default:
                    return null;
            }
        }

        /// <summary>RD-18 §6.8 F19: 다중 대상 회복(SelectedHealableAllies, HK03) 패밀리 (D-2·FIX-03).</summary>
        private static void ValidateMultiHealFamily(IReadOnlyList<object> branches, Action<string, string> error)
        {
            if (branches.Count != 1)
                error("branches", "분기 1개가 필요합니다.");
            for (int i = 0; i < branches.Count; i++)
            {
                string path = $"branches[{i}]";
                var branch = (IReadOnlyDictionary<string, object>)branches[i];
                if (branch.Keys.Except(new[] { "target", "when", "minTargets", "maxTargets", "steps" }).Any())
                {
                    error(path, "분기 객체 또는 필드가 잘못되었습니다.");
                    continue;
                }
                if (!(Value(branch, "when") is IReadOnlyDictionary<string, object> when) || when.Count != 0)
                    error(path + ".when", "분기 조건이 잘못되었습니다.");
                if (!IsInteger(Value(branch, "minTargets"), 1))
                    error(path + ".minTargets", "F19 minTargets는 정수 1이어야 합니다 (RD-18 §6.8).");
                if (!IsInteger(Value(branch, "maxTargets"), 2))
                    error(path + ".maxTargets", "F19 maxTargets는 정수 2여야 합니다 (RD-18 §6.8).");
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
                if (Value(step, "op") as string != "Heal")
                {
                    error(stepPath + ".op", "승인된 단계 연산이 필요합니다.");
                    continue;
                }
                if (!PositiveInt(Value(step, "amount")))
                    error(stepPath + ".amount", "양의 32비트 정수가 필요합니다.");
                if (!HasFields(step, "op", "amount"))
                    error(stepPath, "연산별 필수·금지 필드가 일치하지 않습니다.");
            }
        }

        /// <summary>RD-18 §6.8 F20: 부활(SelectedReviveCandidate, RK01~04) 패밀리 (D-3·FIX-04).</summary>
        private static void ValidateReviveFamily(IReadOnlyList<object> branches, Action<string, string> error)
        {
            if (branches.Count != 1)
                error("branches", "분기 1개가 필요합니다.");
            for (int i = 0; i < branches.Count; i++)
            {
                string path = $"branches[{i}]";
                var branch = (IReadOnlyDictionary<string, object>)branches[i];
                if (branch.Keys.Except(new[] { "target", "when", "steps" }).Any())
                {
                    error(path, "분기 객체 또는 필드가 잘못되었습니다.");
                    continue;
                }
                if (!(Value(branch, "when") is IReadOnlyDictionary<string, object> when) || when.Count != 0)
                    error(path + ".when", "분기 조건이 잘못되었습니다.");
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
                if (Value(step, "op") as string != "Revive")
                {
                    error(stepPath + ".op", "승인된 단계 연산이 필요합니다.");
                    continue;
                }
                string cf = Value(step, "candidateFilter") as string;
                if (cf == null || !F20CandidateFilters.Contains(cf))
                    error(stepPath + ".candidateFilter", "승인된 candidateFilter가 필요합니다 (RD-18 §6.8).");
                if (cf == "OriginalCostAtMost")
                {
                    object mc = Value(step, "maxCost");
                    bool validMc = mc is int mi && mi >= 0 || mc is long ml && ml >= 0 && ml <= int.MaxValue;
                    if (!validMc)
                        error(stepPath + ".maxCost", "OriginalCostAtMost는 0 이상 정수 maxCost가 필요합니다 (RD-18 §6.8).");
                }
                else if (step.ContainsKey("maxCost"))
                {
                    error(stepPath + ".maxCost", "maxCost는 OriginalCostAtMost 전용 필드입니다 (RD-18 §6.8).");
                }
                if (step.ContainsKey("onRevived"))
                {
                    if (!(Value(step, "onRevived") is IReadOnlyList<object> follow) || follow.Count != 1 ||
                        !(follow[0] is IReadOnlyDictionary<string, object> shield) || !HasFields(shield, "op", "amount") ||
                        Value(shield, "op") as string != "Shield" || !PositiveInt(Value(shield, "amount")))
                        error(stepPath + ".onRevived", "onRevived는 부활한 결과 개체에만 적용하는 Shield 단계 1개가 필요합니다 (RD-18 §6.8).");
                }
                var allowedStepKeys = new HashSet<string>(StringComparer.Ordinal) { "op", "candidateFilter" };
                if (step.ContainsKey("maxCost")) allowedStepKeys.Add("maxCost");
                if (step.ContainsKey("onRevived")) allowedStepKeys.Add("onRevived");
                if (step.Keys.Except(allowedStepKeys).Any())
                    error(stepPath, "연산별 필수·금지 필드가 일치하지 않습니다.");
            }
        }

        /// <summary>RD-18 §6.6 F16: BEA 진화 진행(GK01)·진화 후 영구 ATK(GK03)·진화 조건 피해(GK06) 3종 단일 단계 패밀리 (FIX-03).</summary>
        private static void ValidateBeaSkillFamily(string id, IReadOnlyList<object> branches, Action<string, string> error)
        {
            bool hasOfficial = OfficialBeaSingleAmounts.TryGetValue(id, out long officialAmount);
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
                string target = Value(branch, "target") as string;
                var when = Value(branch, "when") as IReadOnlyDictionary<string, object>;
                string expectedLimit = target == "SelectedActiveIncompleteAlly" ? "OncePerStage"
                    : target == "SelectedEvolvedAlly" ? "OncePerEntity" : null;
                if (target == "SelectedEnemy")
                {
                    if (when == null || when.Count != 1 || Value(when, "precondition") as string != "LivingEvolvedAlly")
                        error(path + ".when", "분기 조건이 잘못되었습니다.");
                }
                else if (when == null || when.Count != 0)
                {
                    error(path + ".when", "분기 조건이 잘못되었습니다.");
                }
                if (expectedLimit == null ? branch.ContainsKey("limit") : Value(branch, "limit") as string != expectedLimit)
                    error(path + ".limit", "분기 적용 한도가 잘못되었습니다.");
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
                string[] expectedFields;
                if (target == "SelectedActiveIncompleteAlly")
                {
                    if (op != "AdvanceEvolutionProgress")
                    {
                        error(stepPath + ".op", "승인된 단계 연산이 필요합니다.");
                        continue;
                    }
                    expectedFields = new[] { "op", "amount" };
                    if (!IsInteger(Value(step, "amount"), 1))
                        error(stepPath + ".amount", "AdvanceEvolutionProgress amount는 정수 1이어야 합니다 (RD-18 §6.6).");
                }
                else if (target == "SelectedEvolvedAlly")
                {
                    if (op != "AllyAtkAdd")
                    {
                        error(stepPath + ".op", "승인된 단계 연산이 필요합니다.");
                        continue;
                    }
                    expectedFields = new[] { "op", "amount", "duration" };
                    if (!PositiveInt(Value(step, "amount")))
                        error(stepPath + ".amount", "양의 32비트 정수가 필요합니다.");
                    else if (hasOfficial && !IsInteger(Value(step, "amount"), officialAmount))
                        error(stepPath + ".amount", $"공식 수치 {officialAmount}와 다릅니다 (RD-15 R3-D).");
                    if (Value(step, "duration") as string != Lifetime)
                        error(stepPath + ".duration", "능력치 강화 수명이 잘못되었습니다.");
                }
                else
                {
                    if (op != "Damage")
                    {
                        error(stepPath + ".op", "승인된 단계 연산이 필요합니다.");
                        continue;
                    }
                    expectedFields = new[] { "op", "amount", "mode" };
                    if (!PositiveInt(Value(step, "amount")))
                        error(stepPath + ".amount", "양의 32비트 정수가 필요합니다.");
                    else if (hasOfficial && !IsInteger(Value(step, "amount"), officialAmount))
                        error(stepPath + ".amount", $"공식 수치 {officialAmount}와 다릅니다 (RD-15 R3-D).");
                    if (Value(step, "mode") as string != "SkillDamageFormula")
                        error(stepPath + ".mode", "SkillDamageFormula가 필요합니다.");
                }
                if (!HasFields(step, expectedFields))
                    error(stepPath, "연산별 필수·금지 필드가 일치하지 않습니다.");
            }
        }

        /// <summary>RD-18 §6.6 F17: 라운드 최초 유효 아군 진화 반응 드로우(GK04) 패밀리 (FIX-04).</summary>
        private static void ValidateRoundAllyEvolutionFamily(string id, IReadOnlyList<object> branches, Action<string, string> error)
        {
            bool hasOfficial = OfficialBeaSingleAmounts.TryGetValue(id, out long officialAmount);
            if (branches.Count != 1)
                error("branches", "승인된 배타 분기 구성과 일치하지 않습니다.");
            for (int i = 0; i < branches.Count; i++)
            {
                string path = $"branches[{i}]";
                var branch = (IReadOnlyDictionary<string, object>)branches[i];
                if (branch.Keys.Except(new[] { "target", "when", "limit", "expireAt", "steps" }).Any())
                {
                    error(path, "분기 객체 또는 필드가 잘못되었습니다.");
                    continue;
                }
                var when = Value(branch, "when") as IReadOnlyDictionary<string, object>;
                if (when == null || when.Count != 1 || Value(when, "trigger") as string != "FirstValidAllyEvolution")
                    error(path + ".when", "분기 조건이 잘못되었습니다.");
                if (Value(branch, "limit") as string != "OncePerRoundRegistrationAndTrigger")
                    error(path + ".limit", "분기 적용 한도가 잘못되었습니다.");
                if (Value(branch, "expireAt") as string != "AfterRoundEndEvolution")
                    error(path + ".expireAt", "만료 시점은 AfterRoundEndEvolution이어야 합니다 (RD-18 §6.6).");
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
                if (Value(step, "op") as string != "Draw")
                {
                    error(stepPath + ".op", "승인된 단계 연산이 필요합니다.");
                    continue;
                }
                if (Value(step, "to") as string != "Player")
                    error(stepPath + ".to", "대상은 Player여야 합니다.");
                if (!PositiveInt(Value(step, "amount")))
                    error(stepPath + ".amount", "양의 32비트 정수가 필요합니다.");
                else if (hasOfficial && !IsInteger(Value(step, "amount"), officialAmount))
                    error(stepPath + ".amount", $"공식 수치 {officialAmount}와 다릅니다 (RD-15 R3-D).");
                if (!HasFields(step, "op", "to", "amount"))
                    error(stepPath, "연산별 필수·금지 필드가 일치하지 않습니다.");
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

        private static void ValidateClassFamily(string id, string family, DataRow row, IReadOnlyList<object> branches,
            List<(string, string, StaticContentKind)> refs, Action<string, string> error)
        {
            if (family == "F7" && !IsF7ExhaustLimitOmittedId(id))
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

        private static IEnumerable<string> ExpectedOperations(string id, string subject, string hp, string element) => subject switch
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
            _ => new[] { hp == "Full" ? "Shield" : hp == "BelowMax" ? "Heal" : F1Unconditional(id).op }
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


        // ---------- RD-18 §6.10 (IMP-039E 사용자 A안 승인 D-1~D-3, FIX-01~09): 공용 카드·저주 계약 ----------

        // RD-18 §6.10 D-1: F1 무조건 분기(when {})의 공식 ID별 단계 (연산, 수명). 그 밖의 효과는 기존 AllyAtkAdd·RoundEnd만 허용한다.
        private static readonly Dictionary<string, (string op, string duration)> F1UnconditionalOverrides =
            new Dictionary<string, (string, string)>(StringComparer.Ordinal)
            {
                ["EFF.COM.G05"] = ("AllyAtkAdd", "NextRoundEnd"),
                ["EFF.COM.G19"] = ("DefAdd", "RoundEnd"),
            };

        private static (string op, string duration) F1Unconditional(string id) =>
            F1UnconditionalOverrides.TryGetValue(id ?? "", out var spec) ? spec : ("AllyAtkAdd", "RoundEnd");

        // RD-18 §6.10 FIX-08: 공식 ID 전용 F11 형태. 다른 효과는 이 형태를 쓸 수 없다.
        private static readonly Dictionary<(string, string, string, string), string> SequenceShapeOwners =
            new Dictionary<(string, string, string, string), string>
            {
                [("Discard", "SelectedHandCard", "Draw", "Player")] = "EFF.COM.G22",
            };

        internal const string CommonSkillCardFilter = "CommonNonMonsterSkillCard";
        private const string F22EffectId = "EFF.COM.G23";

        /// <summary>RD-18 §6.10 F22: 버린 더미 공용 비몬스터 스킬 회수(SelectedDiscardCommonSkill, EFF.COM.G23 전용) 패밀리 (D-2·FIX-08).</summary>
        private static void ValidateCommonSkillRecallFamily(string id, IReadOnlyList<object> branches, Action<string, string> error)
        {
            if (id != F22EffectId)
                error("branches", $"F22 버린 더미 공용 스킬 회수는 {F22EffectId} 전용입니다 (RD-18 §6.10 FIX-08).");
            if (branches.Count != 1)
                error("branches", "분기 1개가 필요합니다.");
            for (int i = 0; i < branches.Count; i++)
            {
                string path = $"branches[{i}]";
                if (!(branches[i] is IReadOnlyDictionary<string, object> branch) || branch.Keys.Except(new[] { "target", "when", "steps" }).Any())
                {
                    error(path, "분기 객체 또는 필드가 잘못되었습니다.");
                    continue;
                }
                if (!(Value(branch, "when") is IReadOnlyDictionary<string, object> when) || when.Count != 0)
                    error(path + ".when", "분기 조건이 잘못되었습니다.");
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
                if (Value(step, "op") as string != "MoveToHand")
                {
                    error(stepPath + ".op", "승인된 단계 연산이 필요합니다.");
                    continue;
                }
                if (Value(step, "cardFilter") as string != CommonSkillCardFilter)
                    error(stepPath + ".cardFilter", "CommonNonMonsterSkillCard만 허용됩니다 (RD-18 §6.10).");
                if (!HasFields(step, "op", "cardFilter"))
                    error(stepPath, "연산별 필수·금지 필드가 일치하지 않습니다.");
            }
        }

        // RD-15 R4-A·R4-B·R4-C · RD-21 PACKAGE-03 · RD-18 §6.10 (IMP-039E FIX-04): 공식 공용·저주 카드 28종
        private static readonly Dictionary<string, (string name, string kind, string classId, long cost, string reference, bool exhaust, bool ethereal)> OfficialCommonCards =
            new Dictionary<string, (string, string, string, long, string, bool, bool)>(StringComparer.Ordinal)
            {
                ["RD15_C_G10"] = ("예비 교대병", "Monster", "COM", 1, "RD15_M_G10", false, false),
                ["RD15_C_G11"] = ("쇠뇌 지원병", "Monster", "COM", 2, "RD15_M_G11", false, false),
                ["RD15_C_G09"] = ("전선 방벽병", "Monster", "COM", 2, "RD15_M_G09", false, false),
                ["RD15_C_G25"] = ("중열 보병", "Monster", "COM", 2, "RD15_M_G25", false, false),
                ["RD15_C_G26"] = ("전열 호위병", "Monster", "COM", 2, "RD15_M_G26", false, false),
                ["RD15_C_G12"] = ("포대 운반병", "Monster", "COM", 3, "RD15_M_G12", false, false),
                ["RD15_C_G01"] = ("중갑 수비병", "Monster", "COM", 3, "RD15_M_G01", false, false),
                ["RD15_C_G02"] = ("정밀 사격", "Skill", "COM", 2, "EFF.COM.G02", false, false),
                ["RD15_C_G03"] = ("파편탄", "Skill", "COM", 2, "EFF.COM.G03", false, false),
                ["RD15_C_G04"] = ("방진", "Skill", "COM", 2, "EFF.COM.G04", false, false),
                ["RD15_C_G05"] = ("전열 정비", "Skill", "COM", 2, "EFF.COM.G05", false, false),
                ["RD15_C_G06"] = ("응급 해독", "Skill", "COM", 1, "EFF.COM.G06", false, false),
                ["RD15_C_G07"] = ("재배치", "Skill", "COM", 2, "EFF.COM.G07", false, false),
                ["RD15_C_G08"] = ("예비 자원", "Skill", "COM", 1, "EFF.COM.G08", true, false),
                ["RD15_C_G13"] = ("불씨 조명", "Skill", "COM", 1, "EFF.COM.G13", false, false),
                ["RD15_C_G14"] = ("화상 진정", "Skill", "COM", 1, "EFF.COM.G14", false, false),
                ["RD15_C_G15"] = ("박자 끊기", "Skill", "COM", 2, "EFF.COM.G15", false, false),
                ["RD15_C_G16"] = ("근력 저하", "Skill", "COM", 1, "EFF.COM.G16", false, false),
                ["RD15_C_G17"] = ("급소 표시", "Skill", "COM", 1, "EFF.COM.G17", false, false),
                ["RD15_C_G18"] = ("비상 엄호", "Skill", "COM", 2, "EFF.COM.G18", false, false),
                ["RD15_C_G19"] = ("방어 태세", "Skill", "COM", 1, "EFF.COM.G19", false, false),
                ["RD15_C_G22"] = ("보급 선별", "Skill", "COM", 1, "EFF.COM.G22", false, false),
                ["RD15_C_G23"] = ("예비 패 회수", "Skill", "COM", 2, "EFF.COM.G23", true, false),
                ["CUR_001"] = ("허무", "Curse", "CUR", 1, "EFF.CUR_001", true, false),
                ["CUR_002"] = ("저주의 낙인", "Curse", "CUR", 0, "EFF.CUR_002", false, true),
                ["CUR_003"] = ("타락한 의지", "Curse", "CUR", 2, "EFF.CUR_003", true, false),
                ["CUR_004"] = ("피의 대가", "Curse", "CUR", 0, "EFF.CUR_004", false, true),
                ["CUR_005"] = ("망각", "Curse", "CUR", 1, "EFF.CUR_005", true, false),
            };

        /// <summary>RD-12·RD-15 R4-A·R4-B: POOL.COMMON 공식 27종 (공통 몬스터 7 + 공통 획득 스킬 16 + 공용 함정 4, DR-04).</summary>
        internal static readonly string[] OfficialCommonPool =
            OfficialCommonCards.Where(kv => kv.Value.classId == "COM").Select(kv => kv.Key)
                .Concat(TrapDataSchema.OfficialCards.Where(kv => kv.Value.classId == "COM").Select(kv => kv.Key)).ToArray();

        // 공식 단일 효과 15종 (id·displayName을 뺀 전체 필드, 정렬 JSON). 사용 불가 저주 2종은 OnDraw, 사용 가능 3종은 CardPlayConfirmed (D-3).
        private static readonly Dictionary<string, string> OfficialCommonSingleEffects = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["EFF.COM.G02"] = "{\"amount\":5,\"applicationMode\":\"Grant\",\"kind\":\"Damage\",\"sourceFilter\":\"SkillDamageFormula\",\"targetScope\":\"EnemyOne\",\"triggerEvent\":\"CardPlayConfirmed\"}",
            ["EFF.COM.G03"] = "{\"amount\":2,\"applicationMode\":\"Grant\",\"kind\":\"Damage\",\"sourceFilter\":\"SkillDamageFormula\",\"targetScope\":\"AllEnemyMonsters\",\"triggerEvent\":\"CardPlayConfirmed\"}",
            ["EFF.COM.G04"] = "{\"amount\":6,\"applicationMode\":\"Grant\",\"kind\":\"Shield\",\"sourceFilter\":\"ShieldAbsorbAndExpire\",\"targetScope\":\"AllyOne\",\"triggerEvent\":\"CardPlayConfirmed\"}",
            ["EFF.COM.G06"] = "{\"applicationMode\":\"Grant\",\"kind\":\"RemoveStatus\",\"sourceFilter\":\"RemoveAllStacks\",\"statusId\":\"STATUS_POISON\",\"targetScope\":\"SelectedAllyWithStatus\",\"triggerEvent\":\"CardPlayConfirmed\"}",
            ["EFF.COM.G07"] = "{\"amount\":2,\"applicationMode\":\"Grant\",\"kind\":\"Draw\",\"targetScope\":\"PlayerHand\",\"triggerEvent\":\"CardPlayConfirmed\"}",
            ["EFF.COM.G08"] = "{\"amount\":1,\"applicationMode\":\"Grant\",\"kind\":\"CrystalGain\",\"targetScope\":\"NextPlayerTurnCrystal\",\"triggerEvent\":\"CardPlayConfirmed\"}",
            ["EFF.COM.G14"] = "{\"applicationMode\":\"Grant\",\"kind\":\"RemoveStatus\",\"sourceFilter\":\"RemoveAllStacks\",\"statusId\":\"STATUS_BURN\",\"targetScope\":\"SelectedAllyWithStatus\",\"triggerEvent\":\"CardPlayConfirmed\"}",
            ["EFF.COM.G16"] = "{\"amount\":2,\"applicationMode\":\"Grant\",\"kind\":\"ApplyStatus\",\"statusId\":\"STATUS_WEAK\",\"targetScope\":\"EnemyOne\",\"triggerEvent\":\"CardPlayConfirmed\"}",
            ["EFF.COM.G17"] = "{\"amount\":1,\"applicationMode\":\"Grant\",\"kind\":\"ApplyStatus\",\"statusId\":\"STATUS_VULNERABLE\",\"targetScope\":\"EnemyOne\",\"triggerEvent\":\"CardPlayConfirmed\"}",
            ["EFF.COM.G18"] = "{\"amount\":3,\"applicationMode\":\"Grant\",\"kind\":\"Shield\",\"sourceFilter\":\"ShieldAbsorbAndExpire\",\"targetScope\":\"AllLivingAllyMonsters\",\"triggerEvent\":\"CardPlayConfirmed\"}",
            ["EFF.CUR_001"] = "{\"amount\":1,\"applicationMode\":\"Grant\",\"kind\":\"Damage\",\"sourceFilter\":\"CurseDamageShieldable\",\"targetScope\":\"Player\",\"triggerEvent\":\"CardPlayConfirmed\"}",
            ["EFF.CUR_002"] = "{\"amount\":2,\"applicationMode\":\"Grant\",\"kind\":\"ApplyStatus\",\"sourceFilter\":\"ActualHandDrawOnly\",\"statusId\":\"STATUS_BURN\",\"targetScope\":\"Player\",\"triggerEvent\":\"OnDraw\"}",
            ["EFF.CUR_003"] = "{\"amount\":2,\"applicationMode\":\"Grant\",\"kind\":\"ApplyStatus\",\"statusId\":\"STATUS_WEAK\",\"targetScope\":\"AllyOne\",\"triggerEvent\":\"CardPlayConfirmed\"}",
            ["EFF.CUR_004"] = "{\"amount\":3,\"applicationMode\":\"Grant\",\"kind\":\"Damage\",\"sourceFilter\":\"CurseDamageShieldable\",\"targetScope\":\"Player\",\"triggerEvent\":\"OnDraw\"}",
            ["EFF.CUR_005"] = "{\"amount\":1,\"applicationMode\":\"Grant\",\"kind\":\"Exhaust\",\"sourceFilter\":\"EligibleHandExhaustRequireAtLeastOne\",\"targetScope\":\"RandomOtherEligibleHandCardByIdAsc\",\"triggerEvent\":\"CardPlayConfirmed\"}",
        };

        // 공식 복합 효과 6종 (정확한 branches 정렬 JSON): F1 G05·G19, F11 G13·G15·G22, F22 G23
        private static readonly Dictionary<string, string> OfficialCommonCompositeBranches = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["EFF.COM.G05"] = "[{\"limit\":\"ActiveSameDefinition\",\"steps\":[{\"amount\":2,\"duration\":\"NextRoundEnd\",\"op\":\"AllyAtkAdd\"}],\"target\":\"SelectedLivingAlly\",\"when\":{}}]",
            ["EFF.COM.G19"] = "[{\"limit\":\"ActiveSameDefinition\",\"steps\":[{\"amount\":2,\"duration\":\"RoundEnd\",\"op\":\"DefAdd\"}],\"target\":\"SelectedLivingAlly\",\"when\":{}}]",
            ["EFF.COM.G13"] = "[{\"steps\":[{\"amount\":2,\"mode\":\"SkillDamageFormula\",\"op\":\"Damage\",\"to\":\"SelectedEnemy\"},{\"after\":\"Survived\",\"amount\":1,\"op\":\"ApplyStatus\",\"statusId\":\"STATUS_BURN\",\"to\":\"SelectedEnemy\"}],\"target\":\"PreSelectedSequence\",\"when\":{}}]",
            ["EFF.COM.G15"] = "[{\"steps\":[{\"amount\":1,\"op\":\"ApplyStatus\",\"statusId\":\"STATUS_BIND\",\"to\":\"SelectedEnemy\"},{\"amount\":2,\"op\":\"Shield\",\"to\":\"SelectedAlly\"}],\"target\":\"PreSelectedSequence\",\"when\":{}}]",
            ["EFF.COM.G22"] = "[{\"steps\":[{\"cardFilter\":\"CommonNonMonsterSkillCard\",\"op\":\"Discard\",\"to\":\"SelectedHandCard\"},{\"amount\":2,\"op\":\"Draw\",\"to\":\"Player\"}],\"target\":\"PreSelectedSequence\",\"when\":{}}]",
            ["EFF.COM.G23"] = "[{\"steps\":[{\"cardFilter\":\"CommonNonMonsterSkillCard\",\"op\":\"MoveToHand\"}],\"target\":\"SelectedDiscardCommonSkill\",\"when\":{}}]",
        };

        private static readonly string[] CardKindValues = { "Monster", "Skill", "Curse" };

        /// <summary>RD-18 §6.10 FIX-05: EFF.COM.*은 COM 카드, EFF.CUR_*은 CUR 카드만 참조한다. 그 밖에는 null.</summary>
        internal static string CommonEffectCardClass(string effectId)
        {
            if (effectId == null) return null;
            if (effectId.StartsWith("EFF.COM.", StringComparison.Ordinal)) return "COM";
            if (effectId.StartsWith("EFF.CUR_", StringComparison.Ordinal)) return "CUR";
            return null;
        }

        private static bool IsCommonOfficialCardOnlyId(string id) => id != null && id.StartsWith("RD15_C_G", StringComparison.Ordinal);

        private static string SingleFieldsJson(DataRow row) =>
            "{" + string.Join(",", row.Columns.Where(c => c != "id" && c != "displayName").OrderBy(c => c, StringComparer.Ordinal)
                .Select(c => "\"" + c + "\":" + CanonicalJson(row.TryGetRaw(c, out object v) ? v : null))) + "}";

        /// <summary>RD-18 §6.10 (IMP-039E FIX-04·08·D-1~3): 공식 공용·저주 효과 21종 고정 검증 (단일·복합). staging·전체 카탈로그 공통.</summary>
        internal static void ValidateOfficialCommonEffectContract(string id, DataRow row, List<DataValidationError> errors)
        {
            if (row == null || CommonEffectCardClass(id) == null || TrapDataSchema.IsTrapEffectId(id)) return;
            void Err(string field, string msg) => errors.Add(new DataValidationError(
                SchemaTableNames.EffectDef, id, field, SchemaErrorKind.RuleInvariantViolation, "", msg));
            string label = $"공식 공용·저주 효과 '{id}'";
            if (OfficialCommonSingleEffects.TryGetValue(id, out string singleJson))
            {
                var spec = (IReadOnlyDictionary<string, object>)Json.ParseExactIntegers(singleJson);
                if (row.Str("kind") != (string)spec["kind"])
                {
                    Err("kind", $"{label}의 kind는 '{spec["kind"]}'여야 합니다 (RD-18 §6.10).");
                    return;
                }
                foreach (var kv in spec.Where(kv => kv.Key != "kind").OrderBy(kv => kv.Key, StringComparer.Ordinal))
                {
                    bool same = row.TryGetRaw(kv.Key, out object actual) &&
                        (kv.Value is string s ? actual is string a && a == s : IsInteger(actual, Convert.ToInt64(kv.Value, System.Globalization.CultureInfo.InvariantCulture)));
                    if (!same)
                        Err(kv.Key, $"{label}의 {kv.Key}는 {CanonicalJson(kv.Value)}여야 합니다 (RD-15 R4-B·R4-C, RD-18 §6.10).");
                }
                foreach (string extra in row.Columns.Except(spec.Keys).Except(new[] { "id", "displayName" }).OrderBy(f => f, StringComparer.Ordinal))
                    Err(extra, $"{label}에 승인되지 않은 필드 '{extra}'입니다 (RD-18 §6.10).");
                return;
            }
            if (OfficialCommonCompositeBranches.TryGetValue(id, out string expectedBranches))
            {
                if (row.Str("kind") != "Composite")
                {
                    Err("kind", $"{label}는 Composite여야 합니다 (RD-18 §6.10).");
                    return;
                }
                row.TryGetRaw("branches", out object rawBranches);
                if (CanonicalJson(rawBranches) != expectedBranches)
                    Err("branches", $"{label}의 branches가 승인된 공식 계약과 일치하지 않습니다 (RD-15 R4-B, RD-21 PACKAGE-03, RD-18 §6.10).");
                return;
            }
            Err("id", "공식 공용·저주 효과 21종에 등록되지 않은 ID입니다 (RD-18 §6.10).");
        }

        /// <summary>
        /// RD-18 §6.10 (IMP-039E FIX-02·04·D-3·PM-FIX-01): 공식 공용·저주 카드 28종 고정 검증. 효과 적재 여부와 무관하다.
        /// RD15_C_G*는 항상, CUR_*는 <paramref name="curseOfficial"/>(staging, 또는 Official 문맥의 전체 카탈로그)일 때 검증한다 (PM-FIX-02).
        /// </summary>
        internal static void ValidateOfficialCommonCardContract(string id, DataRow row, bool curseOfficial, List<DataValidationError> errors)
        {
            if (row == null) return;
            bool curse = id.StartsWith("CUR_", StringComparison.Ordinal);
            if (!(IsCommonOfficialCardOnlyId(id) || (curse && curseOfficial))) return;
            void Err(string field, string msg) => errors.Add(new DataValidationError(
                SchemaTableNames.CardDef, id, field, SchemaErrorKind.RuleInvariantViolation, "", msg));
            if (!OfficialCommonCards.TryGetValue(id, out var spec))
            {
                Err("id", "공식 공용·저주 카드 28종에 등록되지 않은 ID입니다 (RD-18 §6.10).");
                return;
            }
            string label = $"공식 공용·저주 카드 '{id}'";
            foreach (var (field, expected) in new[] { ("displayName", spec.name), ("kind", spec.kind), ("classId", spec.classId) })
                if (row.Str(field) != expected)
                    Err(field, $"{label}의 {field}는 '{expected}'여야 합니다 (RD-15 R4-A·R4-B·R4-C).");
            if (!row.TryGetRaw("cost", out object rawCost) || !IsInteger(rawCost, spec.cost))
                Err("cost", $"{label}의 cost는 {spec.cost}여야 합니다 (RD-15 R4-A·R4-B·R4-C, D-3).");
            string refField = spec.kind == "Monster" ? "monsterId" : "effectId";
            if (row.Str(refField) != spec.reference)
                Err(refField, $"{label}의 {refField}는 '{spec.reference}'여야 합니다.");
            bool exhaust = row.TryGetRaw("exhaust", out object rawEx) && rawEx is bool ex && ex;
            bool ethereal = row.TryGetRaw("ethereal", out object rawEth) && rawEth is bool eth && eth;
            if (spec.exhaust)
            {
                if (!exhaust) Err("exhaust", $"{label}는 exhaust: true가 필수입니다 (RD-15 R4-B·R4-C, FIX-04).");
            }
            else if (row.ContainsColumn("exhaust"))
            {
                Err("exhaust", $"{label}는 Exhaust가 금지된 카드입니다 (RD-15 R4-B·R4-C, FIX-04).");
            }
            if (spec.ethereal)
            {
                if (!ethereal) Err("ethereal", $"{label}는 사용 불가 저주로 ethereal: true가 필수입니다 (RD-15 R4-C, D-3).");
            }
            else if (row.ContainsColumn("ethereal"))
            {
                Err("ethereal", $"{label}는 Ethereal이 금지된 카드입니다 (RD-15 R4-C, D-3).");
            }
            var allowed = new[] { "id", "displayName", "kind", "classId", "cost", refField, "exhaust", "ethereal" };
            foreach (string extra in row.Columns.Except(allowed).OrderBy(f => f, StringComparer.Ordinal))
                Err(extra, $"{label}에 승인되지 않은 필드 '{extra}'입니다 (RD-18 §6.10).");
        }

        /// <summary>RD-18 §5·§6.10 (IMP-039E FIX-02): 카드 종류 열거, kind Curse ⇔ classId CUR, monsterId는 Monster 전용, Echo는 Skill 전용, 저주 효과 참조 형식.</summary>
        internal static void ValidateCardKindContract(string id, DataRow row, bool commonOfficial, List<DataValidationError> errors)
        {
            if (row == null) return;
            void Err(string field, string msg) => errors.Add(new DataValidationError(
                SchemaTableNames.CardDef, id, field, SchemaErrorKind.RuleInvariantViolation, "", msg));
            string kind = row.Str("kind");
            string classId = row.Str("classId");
            if (!CardKindValues.Contains(kind))
                Err("kind", $"카드 종류는 Monster/Skill/Curse만 허용됩니다 (실제 '{kind}').");
            else if ((kind == "Curse") != (classId == "CUR"))
            {
                Err("kind", "kind Curse와 classId CUR는 함께만 쓸 수 있습니다 (RD-18 §6.10 FIX-02).");
                Err("classId", "classId CUR는 kind Curse 카드 전용이고, Curse 카드의 classId는 CUR여야 합니다 (RD-18 §6.10 FIX-02).");
            }
            if (row.ContainsColumn("monsterId") && kind != "Monster")
                Err("monsterId", "monsterId는 Monster 카드 전용 필드입니다 (RD-18 §6.10 FIX-02).");
            if (row.TryGetRaw("echo", out object rawEcho) && rawEcho is bool echo && echo && kind != "Skill")
                Err("echo", "Echo는 Skill 카드 전용입니다 (RD07-Y02, T7-27).");
            if (kind != "Curse") return;
            if (row.ContainsColumn("effectIds"))
                Err("effectIds", "Curse 카드는 effectIds를 쓸 수 없고 effectId 하나만 참조합니다 (RD-18 §6.10 FIX-02).");
            string effectId = row.TryGetRaw("effectId", out object rawEffect) ? rawEffect as string : null;
            if (DataSchemaValidator.IsApprovedHandlerId(effectId))
                Err("effectId", $"Curse 카드는 HandlerId '{effectId}'를 쓸 수 없습니다 (RD-18 §6.10 FIX-02).");
            else if (commonOfficial && string.IsNullOrWhiteSpace(effectId))
                Err("effectId", "Curse 카드는 effectId가 필수입니다 (RD-18 §6.10 FIX-02).");
        }

        /// <summary>RD-08 G1~G4·RD-15 R4-B (IMP-039E FIX-05): COM·CUR 카드의 HandlerId, 몬스터 특성, 토큰 생성·Poison 부여 우회를 막는다.</summary>
        internal static void ValidateCommonCardCapabilities(string cardId, string field, string effectId, DataRow effectRow, List<DataValidationError> errors)
        {
            void Err(string msg) => errors.Add(new DataValidationError(
                SchemaTableNames.CardDef, cardId, field, SchemaErrorKind.RuleInvariantViolation, effectId, msg));
            if (DataSchemaValidator.IsApprovedHandlerId(effectId))
            {
                Err($"공용·저주 카드는 HandlerId '{effectId}'를 사용할 수 없습니다 (RD-08 G1~G4, RD-18 §6.10 FIX-05).");
                return;
            }
            string owner = CatalogStagingValidator.ResolveRowOwnerDomain(SchemaTableNames.EffectDef, effectId);
            if (owner != null && owner.StartsWith("monsters-", StringComparison.Ordinal))
                Err($"공용·저주 카드는 몬스터 특성 효과 '{effectId}'를 사용할 수 없습니다 (RD-18 §6.10 FIX-05).");
            if (effectRow == null) return;
            var nodes = new List<IReadOnlyDictionary<string, object>>();
            if (effectRow.Str("kind") == "Composite")
            {
                if (effectRow.TryGetRaw("branches", out object raw) && raw is IReadOnlyList<object> branches)
                    foreach (var branch in branches.OfType<IReadOnlyDictionary<string, object>>())
                        if (Value(branch, "steps") is IReadOnlyList<object> steps)
                            nodes.AddRange(steps.OfType<IReadOnlyDictionary<string, object>>());
            }
            else
            {
                nodes.Add(effectRow.Columns.ToDictionary(c => c == "kind" ? "op" : c, c => effectRow.TryGetRaw(c, out object v) ? v : null, StringComparer.Ordinal));
            }
            foreach (var node in nodes)
            {
                string op = Value(node, "op") as string;
                if (op == "CreateToken")
                    Err($"공용·저주 카드는 '{effectId}'의 전용 능력 토큰 생성을 사용할 수 없습니다 (RD-08 G1~G4, FIX-05).");
                else if (op == "ApplyStatus" && Value(node, "statusId") as string == "STATUS_POISON")
                    Err($"공용·저주 카드는 '{effectId}'의 Poison 부여를 사용할 수 없습니다 (RD-08 G1~G4, RD-15 R4-B, FIX-05).");
            }
        }

        /// <summary>RD-18 §6.10 FIX-05: 공용·저주 카드 효과(EFF.COM.*·EFF.CUR_*)는 7개 효과 참조 테이블 중 CardDef만 참조한다.</summary>
        internal static void ValidateCommonEffectReferences(string table, string id, DataRow row, List<DataValidationError> errors)
        {
            if (row == null || table == SchemaTableNames.CardDef) return;
            var refs = new List<(string field, string effectId)>();
            if (row.TryGetRaw("effectId", out object single) && single is string s) refs.Add(("effectId", s));
            if (row.TryGetRaw("effectIds", out object rawList) && rawList is IReadOnlyList<object> list)
                for (int i = 0; i < list.Count; i++)
                    if (list[i] is string item) refs.Add(($"effectIds[{i}]", item));
            foreach (var (field, effectId) in refs)
                if (CommonEffectCardClass(effectId) != null)
                    errors.Add(new DataValidationError(table, id, field, SchemaErrorKind.RuleInvariantViolation, effectId,
                        $"공용·저주 카드 효과 '{effectId}'는 카드만 참조할 수 있습니다 (RD-18 §6.10 FIX-05)."));
        }

        /// <summary>RD-18 §11 (IMP-039E FIX-01): 적재된 curseCardId 대상은 kind Curse·classId CUR여야 한다. 미적재는 기존 참조·보류 계약을 따른다.</summary>
        internal static void ValidateCurseCardTarget(string table, string id, string target, DataRow card, List<DataValidationError> errors)
        {
            if (card == null || (card.Str("kind") == "Curse" && card.Str("classId") == "CUR")) return;
            errors.Add(new DataValidationError(table, id, "curseCardId", SchemaErrorKind.RuleInvariantViolation, target,
                $"'{target}'는 저주 카드(kind Curse·classId CUR)여야 합니다 (RD-18 §11, FIX-01)."));
        }

        /// <summary>RD-12·RD-15 R4-C (IMP-039E FIX-03): 카드 풀에 저주 금지, POOL.COMMON은 공식 27종과 정확히 일치.</summary>
        internal static void ValidateCommonPoolRules(string poolId, DataRow row, Func<string, DataRow> loadedCard, List<DataValidationError> errors)
        {
            if (row == null || row.Str("kind") != "Card" || !row.TryGetRaw("entries", out object raw) || !(raw is IReadOnlyList<object> entries)) return;
            for (int i = 0; i < entries.Count; i++)
            {
                if (!(entries[i] is string entry)) continue;
                DataRow card = loadedCard(entry);
                if (entry.StartsWith("CUR_", StringComparison.Ordinal) || (card != null && card.Str("kind") == "Curse"))
                    errors.Add(new DataValidationError(SchemaTableNames.PoolDef, poolId, $"entries[{i}]", SchemaErrorKind.RuleInvariantViolation, entry,
                        $"저주 카드 '{entry}'는 카드 풀에 넣을 수 없습니다 (RD-12, RD-15 R4-C, FIX-03)."));
            }
            if (poolId != "POOL.COMMON") return;
            var actual = entries.OfType<string>().ToList();
            if (actual.Count != OfficialCommonPool.Length || !new HashSet<string>(actual, StringComparer.Ordinal).SetEquals(OfficialCommonPool))
                errors.Add(new DataValidationError(SchemaTableNames.PoolDef, poolId, "entries", SchemaErrorKind.RuleInvariantViolation, "",
                    "공식 공통 획득 카드 27종과 일치해야 합니다 (RD-12, RD-15 R4-A·R4-B, FIX-03, DR-04)."));
        }

        private static IEnumerable<(IReadOnlyDictionary<string, object> step, string path)> StepsOf(IReadOnlyList<object> branches)
        {
            for (int i = 0; i < branches.Count; i++)
                if (branches[i] is IReadOnlyDictionary<string, object> branch && Value(branch, "steps") is IReadOnlyList<object> steps)
                    for (int j = 0; j < steps.Count; j++)
                        if (steps[j] is IReadOnlyDictionary<string, object> step)
                            yield return (step, $"branches[{i}].steps[{j}]");
        }

        private static bool HasFields(IReadOnlyDictionary<string, object> obj, params string[] fields) =>
            obj.Count == fields.Length && fields.All(obj.ContainsKey);

        private static object Value(IReadOnlyDictionary<string, object> obj, string key) =>
            obj.TryGetValue(key, out var value) ? value : null;

        private static bool PositiveInt(object value) =>
            value is int i && i > 0 || value is long l && l > 0 && l <= int.MaxValue;
    }
}
