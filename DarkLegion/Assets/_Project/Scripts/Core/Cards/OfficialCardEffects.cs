using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>공식 EffectDef `triggerEvent` (IMP-088 지원 값). 그 밖의 값은 거부한다.</summary>
    public enum OfficialEffectTrigger
    {
        CardPlayConfirmed,
        /// <summary>실제 희생 수 ≥ 1일 때만 해결한다 (`Sacrifice` 맨 앞 카드 전용).</summary>
        SacrificeSucceeded,
        /// <summary>실제 손패 드로우(`ActualHandDrawOnly`)에만 반응한다. 저주 카드 전용, 사용 불가.</summary>
        OnDraw
    }

    /// <summary>공식 EffectDef `targetScope` (IMP-088 지원 값). `RD-18` §6.17 IMP-088 배정 범위만 받는다.</summary>
    public enum OfficialTargetScope
    {
        EnemyOne,
        AllEnemyMonsters,
        AllyOne,
        AllLivingAllyMonsters,
        SelectedEvolvableAlly,
        AllEvolvableAllies,
        SelectedLivingAllyFusionResult,
        SelectedHealableAlly,
        SelectedAllyWithStatus,
        PlayerHand,
        NextPlayerTurnCrystal,
        Player,
        EmptyAllySlots,
        RandomOtherEligibleHandCardByIdAsc,
        /// <summary>F1 `Composite` 분기의 `target`.</summary>
        SelectedLivingAlly
    }

    /// <summary>공식 EffectDef `kind` (IMP-088 실행 범위: 단일 kind 9종 + F1 Composite).</summary>
    public enum OfficialEffectKind
    {
        Damage,
        Shield,
        ApplyStatus,
        RemoveStatus,
        Draw,
        CrystalGain,
        CreateToken,
        Heal,
        Exhaust,
        /// <summary>F1 (`target: SelectedLivingAlly`) Composite.</summary>
        Composite
    }

    /// <summary>공식 EffectDef 실행 담당 (`RD-18` §6.17 인수 경계). IMP-044 제품 연결이 공식 행을 어디로 보낼지 정한다.</summary>
    public enum OfficialEffectRuntimeOwner
    {
        /// <summary>F6~F9 Composite: <see cref="OfficialCompositeCards"/> (IMP-082).</summary>
        Imp082Composite,
        /// <summary>단일 kind·F1·`GrantDeathTrait`·공식 저주: <see cref="OfficialCards"/> (IMP-088).</summary>
        Imp088,
        /// <summary>IMP-088·IMP-082가 실행하지 않는 효과 (IMP-089·090·091 등). 확장(<see cref="IOfficialCardEffectFamily"/>)이 없으면 거부한다.</summary>
        OtherWork
    }

    /// <summary>F1 분기 조건 (`RD-18` §6.1 `when`).</summary>
    public enum OfficialF1Condition
    {
        Unconditional,
        HpFull,
        HpBelowMax,
        Traitless,
        TransformableElemental,
        ElementEnhancementEligible,
        UnseededYoungWolf,
        Other
    }

    public enum OfficialF1Limit
    {
        None,
        ActiveSameDefinition,
        OncePerEntity
    }

    public enum OfficialF1Duration
    {
        None,
        RoundEnd,
        NextRoundEnd,
        EntityOrBattleEnd
    }

    /// <summary>F1 단계 1개. 연산별로 쓰지 않는 값은 0·None·null이다.</summary>
    public sealed class OfficialF1Step
    {
        public string Op { get; }
        public int Amount { get; }
        public OfficialF1Duration Duration { get; }
        /// <summary>`TransformElement.formCardId` 또는 `ActivateEvolution.pathId`.</summary>
        public string ReferenceId { get; }
        /// <summary>`GrantDeathTrait.followUp` 고정 피해 (`FixedShieldable`).</summary>
        public int FollowUpDamage { get; }

        internal OfficialF1Step(string op, int amount, OfficialF1Duration duration, string referenceId, int followUpDamage)
        {
            Op = op;
            Amount = amount;
            Duration = duration;
            ReferenceId = referenceId;
            FollowUpDamage = followUpDamage;
        }
    }

    public sealed class OfficialF1Branch
    {
        public OfficialF1Condition Condition { get; }
        public ElementKind? Element { get; }
        public OfficialF1Limit Limit { get; }
        public IReadOnlyList<OfficialF1Step> Steps { get; }

        internal OfficialF1Branch(OfficialF1Condition condition, ElementKind? element, OfficialF1Limit limit, IReadOnlyList<OfficialF1Step> steps)
        {
            Condition = condition;
            Element = element;
            Limit = limit;
            Steps = steps;
        }
    }

    /// <summary>
    /// 공식 F1 Composite (`RD-18` §6.1·§6.10 D-1·FIX-08). 허용 분기 집합 5종(무조건 1, 만피·결손 2, 무특성 1, 미활성 어린 늑대·기타 2,
    /// 원소 8)만 받는다. 시작 스킬 6종과 IMP-088 F1 효과(`EFF.BEA.SK04`·`EFF.COM.G05`·`EFF.COM.G19`·`EFF.NEC.BLOOD_MARK`)가 같은 해석기를 쓴다.
    /// </summary>
    public sealed class OfficialF1Effect
    {
        public string EffectId { get; }
        public IReadOnlyList<OfficialF1Branch> Branches { get; }
        /// <summary>원소 분기 8개 (원소 부여): 실행은 기존 원소 부여 Main(<see cref="ElementImbueAction"/>)이 한다.</summary>
        public bool UsesElement => Branches.Any(b => b.Element.HasValue);
        public bool UsesHeal => Branches.Any(b => b.Steps.Any(s => s.Op == "Heal"));

        private OfficialF1Effect(string effectId, IReadOnlyList<OfficialF1Branch> branches)
        {
            EffectId = effectId;
            Branches = branches;
        }

        // RD-18 §6.10 D-1·FIX-08: 무조건 분기의 연산·수명은 공식 ID별이다. 그 밖의 효과는 AllyAtkAdd·RoundEnd만 허용한다.
        private static readonly Dictionary<string, (string op, OfficialF1Duration duration)> UnconditionalOverrides =
            new Dictionary<string, (string, OfficialF1Duration)>(StringComparer.Ordinal)
            {
                ["EFF.COM.G05"] = ("AllyAtkAdd", OfficialF1Duration.NextRoundEnd),
                ["EFF.COM.G19"] = ("DefAdd", OfficialF1Duration.RoundEnd),
            };

        /// <summary>
        /// 원소 강화 분기 단계 (`RD-15` R3-A 강화표). 실행하는 기존 원소 부여 Main의 고정 표와 같아야 한다.
        /// 공식 행이 다르면 실행 결과가 행과 어긋나므로 거부한다 (fail-closed).
        /// </summary>
        private static readonly Dictionary<ElementKind, (string op, int amount)[]> EnhancementTable = new Dictionary<ElementKind, (string, int)[]>
        {
            [ElementKind.Fire] = new[] { ("AllyAtkAdd", 1) },
            [ElementKind.Water] = new[] { ("Shield", 4) },
            [ElementKind.Wind] = new[] { ("AllyAtkAdd", 1), ("Shield", 2) },
            [ElementKind.Earth] = new[] { ("DefAdd", 1) },
        };

        /// <summary>F1 행을 읽는다. 허용 분기 집합·단계·한도와 다르면 예외로 거부한다 (실행 전 fail-closed).</summary>
        public static OfficialF1Effect FromRow(DataRow effect)
        {
            const string t = SchemaTableNames.EffectDef;
            if (effect == null) throw new OfficialCombatDataException(t, "", "id", "EffectDef 행이 없습니다");
            string id = effect.Str("id");
            if (effect.Str("kind") != "Composite") throw Fail(id, "kind", "Composite가 아닙니다");
            foreach (string column in effect.Columns)
                if (effect.Has(column) && column != "id" && column != "displayName" && column != "kind" && column != "branches")
                    throw Fail(id, column, "F1 루트 필드는 id·displayName·kind·branches뿐입니다");
            var raw = OfficialRows.List(effect, "branches")?.Select(OfficialRows.Map).ToList();
            if (raw == null || raw.Count == 0 || raw.Any(b => b == null)) throw Fail(id, "branches", "분기 배열이 아닙니다");
            var branches = raw.Select(b => ReadBranch(id, b)).ToList();
            ValidateSet(id, branches);
            return new OfficialF1Effect(id, new ReadOnlyCollection<OfficialF1Branch>(branches));
        }

        private static OfficialF1Branch ReadBranch(string id, IReadOnlyDictionary<string, object> branch)
        {
            foreach (string key in branch.Keys)
                if (key != "target" && key != "when" && key != "steps" && key != "limit") throw Fail(id, "branches", $"미등록 분기 필드 {key}");
            if (OfficialRows.Text(branch, "target") != "SelectedLivingAlly") throw Fail(id, "branches", "F1 target은 SelectedLivingAlly");
            var when = OfficialRows.Map(OfficialRows.Value(branch, "when")) ?? throw Fail(id, "branches", "when 객체가 필요합니다");
            foreach (string key in when.Keys)
                if (key != "subject" && key != "element" && key != "hp") throw Fail(id, "branches", $"미등록 조건 {key}");
            string subject = OfficialRows.Text(when, "subject");
            string hp = OfficialRows.Text(when, "hp");
            string elementText = OfficialRows.Text(when, "element");
            ElementKind? element = null;
            if (elementText != null)
            {
                if (!Enum.TryParse(elementText, false, out ElementKind parsed) || !Enum.IsDefined(typeof(ElementKind), parsed))
                    throw Fail(id, "branches", "element는 Fire·Water·Wind·Earth");
                element = parsed;
            }
            if (when.Count != (subject != null ? 1 : 0) + (hp != null ? 1 : 0) + (elementText != null ? 1 : 0))
                throw Fail(id, "branches", "조건 값은 문자열이어야 합니다");
            OfficialF1Condition condition;
            if (when.Count == 0) condition = OfficialF1Condition.Unconditional;
            else if (hp != null && when.Count == 1)
                condition = hp == "Full" ? OfficialF1Condition.HpFull : hp == "BelowMax" ? OfficialF1Condition.HpBelowMax
                    : throw Fail(id, "branches", "hp는 Full·BelowMax");
            else if (subject != null && hp == null)
            {
                bool elemental = subject == "TransformableElemental" || subject == "ElementEnhancementEligible";
                if (elemental != element.HasValue) throw Fail(id, "branches", "원소 분기에만 element를 씁니다");
                switch (subject)
                {
                    case "Traitless": condition = OfficialF1Condition.Traitless; break;
                    case "TransformableElemental": condition = OfficialF1Condition.TransformableElemental; break;
                    case "ElementEnhancementEligible": condition = OfficialF1Condition.ElementEnhancementEligible; break;
                    case "UnseededYoungWolf": condition = OfficialF1Condition.UnseededYoungWolf; break;
                    case "Other": condition = OfficialF1Condition.Other; break;
                    default: throw Fail(id, "branches", $"미등록 subject {subject}");
                }
            }
            else throw Fail(id, "branches", "교차 조건은 허용하지 않습니다");
            string limitText = OfficialRows.Text(branch, "limit");
            if (branch.ContainsKey("limit") && limitText == null) throw Fail(id, "branches", "limit은 문자열");
            var limit = limitText == null ? OfficialF1Limit.None
                : limitText == "ActiveSameDefinition" ? OfficialF1Limit.ActiveSameDefinition
                : limitText == "OncePerEntity" ? OfficialF1Limit.OncePerEntity
                : throw Fail(id, "branches", $"미등록 limit {limitText}");
            var steps = OfficialRows.Value(branch, "steps") as IReadOnlyList<object>;
            if (steps == null || steps.Count == 0) throw Fail(id, "branches", "steps는 비어 있지 않은 배열");
            var read = steps.Select(s => ReadStep(id, OfficialRows.Map(s))).ToList();
            return new OfficialF1Branch(condition, element, limit, new ReadOnlyCollection<OfficialF1Step>(read));
        }

        private static OfficialF1Step ReadStep(string id, IReadOnlyDictionary<string, object> step)
        {
            if (step == null) throw Fail(id, "branches", "단계는 객체");
            string op = OfficialRows.Text(step, "op");
            void Fields(params string[] fields)
            {
                if (step.Count != fields.Length || fields.Any(f => !step.ContainsKey(f))) throw Fail(id, "branches", $"{op} 단계 필드는 {string.Join(",", fields)}");
            }
            switch (op)
            {
                case "AllyAtkAdd":
                case "MaxHpAdd":
                case "DefAdd":
                    Fields("op", "amount", "duration");
                    return new OfficialF1Step(op, OfficialRows.PositiveInt(step, id, "amount"), Duration(id, OfficialRows.Text(step, "duration")), null, 0);
                case "Shield":
                case "Heal":
                    Fields("op", "amount");
                    return new OfficialF1Step(op, OfficialRows.PositiveInt(step, id, "amount"), OfficialF1Duration.None, null, 0);
                case "TransformElement":
                    Fields("op", "formCardId");
                    return new OfficialF1Step(op, 0, OfficialF1Duration.None, Reference(id, step, "formCardId"), 0);
                case "ActivateEvolution":
                    Fields("op", "pathId");
                    return new OfficialF1Step(op, 0, OfficialF1Duration.None, Reference(id, step, "pathId"), 0);
                case "GrantDeathTrait":
                {
                    Fields("op", "duration", "deathTargets", "followUp");
                    if (OfficialRows.Text(step, "duration") != "EntityOrBattleEnd") throw Fail(id, "branches", "GrantDeathTrait 수명은 EntityOrBattleEnd");
                    var targets = OfficialRows.Map(OfficialRows.Value(step, "deathTargets"));
                    if (targets == null || targets.Count != 2 || OfficialRows.Text(targets, "DirectAttackCounter") != "RecordedDefender"
                        || OfficialRows.Text(targets, "EnemyDirectAttack") != "RecordedAttacker")
                        throw Fail(id, "branches", "deathTargets는 DirectAttackCounter: RecordedDefender, EnemyDirectAttack: RecordedAttacker");
                    var follow = OfficialRows.Map(OfficialRows.Value(step, "followUp"));
                    if (follow == null || follow.Count != 3 || OfficialRows.Text(follow, "op") != "Damage" || OfficialRows.Text(follow, "mode") != "FixedShieldable")
                        throw Fail(id, "branches", "followUp은 Damage·FixedShieldable·amount");
                    return new OfficialF1Step(op, 0, OfficialF1Duration.EntityOrBattleEnd, null, OfficialRows.PositiveInt(follow, id, "amount"));
                }
                default:
                    throw Fail(id, "branches", $"F1 단계 연산이 아닙니다: {op}");
            }
        }

        private static string Reference(string id, IReadOnlyDictionary<string, object> step, string field) =>
            OfficialRows.Text(step, field) is string s && s.Length > 0 ? s : throw Fail(id, "branches", field + " 참조 ID가 필요합니다");

        private static OfficialF1Duration Duration(string id, string text) => text switch
        {
            "RoundEnd" => OfficialF1Duration.RoundEnd,
            "NextRoundEnd" => OfficialF1Duration.NextRoundEnd,
            "EntityOrBattleEnd" => OfficialF1Duration.EntityOrBattleEnd,
            _ => throw Fail(id, "branches", $"미등록 duration {text}")
        };

        /// <summary>허용 분기 집합·단계 순서·한도 (`RD-18` §6.1). 집합 밖·중복·교차를 거부한다.</summary>
        private static void ValidateSet(string id, List<OfficialF1Branch> branches)
        {
            var conditions = branches.Select(b => b.Condition).ToList();
            void Steps(OfficialF1Branch b, params (string op, OfficialF1Duration duration)[] expected)
            {
                if (b.Steps.Count != expected.Length || b.Steps.Where((s, i) => s.Op != expected[i].op || s.Duration != expected[i].duration).Any())
                    throw Fail(id, "branches", $"{b.Condition} 분기 단계가 계약과 다릅니다");
            }
            void Limit(OfficialF1Branch b, OfficialF1Limit expected)
            {
                if (b.Limit != expected) throw Fail(id, "branches", $"{b.Condition} 분기 limit은 {expected}");
            }
            if (conditions.SequenceEqual(new[] { OfficialF1Condition.Unconditional }))
            {
                var spec = UnconditionalOverrides.TryGetValue(id, out var o) ? o : ("AllyAtkAdd", OfficialF1Duration.RoundEnd);
                Steps(branches[0], spec);
                Limit(branches[0], OfficialF1Limit.ActiveSameDefinition);
                return;
            }
            if (conditions.Count == 2 && conditions.Contains(OfficialF1Condition.HpFull) && conditions.Contains(OfficialF1Condition.HpBelowMax))
            {
                foreach (var b in branches)
                {
                    Steps(b, (b.Condition == OfficialF1Condition.HpFull ? "Shield" : "Heal", OfficialF1Duration.None));
                    Limit(b, OfficialF1Limit.None);
                }
                return;
            }
            if (conditions.SequenceEqual(new[] { OfficialF1Condition.Traitless }))
            {
                Steps(branches[0], ("GrantDeathTrait", OfficialF1Duration.EntityOrBattleEnd));
                Limit(branches[0], OfficialF1Limit.OncePerEntity);
                return;
            }
            if (conditions.Count == 2 && conditions.Contains(OfficialF1Condition.UnseededYoungWolf) && conditions.Contains(OfficialF1Condition.Other))
            {
                foreach (var b in branches)
                {
                    if (b.Condition == OfficialF1Condition.UnseededYoungWolf) Steps(b, ("ActivateEvolution", OfficialF1Duration.None));
                    else Steps(b, ("MaxHpAdd", OfficialF1Duration.EntityOrBattleEnd), ("AllyAtkAdd", OfficialF1Duration.EntityOrBattleEnd), ("Shield", OfficialF1Duration.None));
                    Limit(b, OfficialF1Limit.OncePerEntity);
                }
                return;
            }
            if (branches.Count == 8 && branches.All(b => b.Element.HasValue)
                && branches.Select(b => (b.Condition, b.Element.Value)).Distinct().Count() == 8
                && branches.All(b => b.Condition == OfficialF1Condition.TransformableElemental || b.Condition == OfficialF1Condition.ElementEnhancementEligible))
            {
                foreach (var b in branches)
                {
                    Limit(b, OfficialF1Limit.OncePerEntity);
                    if (b.Condition == OfficialF1Condition.TransformableElemental)
                    {
                        Steps(b, ("TransformElement", OfficialF1Duration.None));
                        continue;
                    }
                    var table = EnhancementTable[b.Element.Value];
                    if (b.Steps.Count != table.Length || b.Steps.Where((s, i) => s.Op != table[i].op || s.Amount != table[i].amount
                            || s.Duration != (s.Op == "Shield" ? OfficialF1Duration.None : OfficialF1Duration.EntityOrBattleEnd)).Any())
                        throw Fail(id, "branches", $"{b.Element} 강화 단계가 원소 부여 강화표와 다릅니다");
                }
                return;
            }
            throw Fail(id, "branches", "허용되지 않은 F1 분기 집합입니다");
        }

        internal static OfficialCombatDataException Fail(string id, string field, string reason) =>
            new OfficialCombatDataException(SchemaTableNames.EffectDef, id ?? "", field, reason);
    }

    /// <summary>
    /// 공식 EffectDef 1행의 실행 정의 (IMP-088 RT88-01·02·06): 단일 kind 9종 또는 F1 Composite.
    /// 수치·대상·필터·트리거·한도는 공식 행 그대로이며 카드 ID별 하드코딩이 없다. 쓰지 않는 값은 0·null이다.
    /// </summary>
    public sealed class OfficialCardEffect
    {
        public string EffectId { get; }
        public OfficialEffectKind Kind { get; }
        public OfficialEffectTrigger Trigger { get; private set; }
        public OfficialTargetScope Scope { get; private set; }
        public int Amount { get; private set; }
        public StatusType? Status { get; private set; }
        /// <summary>동일 정의 라운드 한도 (`limitScope Round`·`successRule CardPlayConfirmed`). 0이면 없음.</summary>
        public int RoundLimit { get; private set; }
        public OfficialTokenDefinition Token { get; private set; }
        public OfficialF1Effect Composite { get; private set; }

        private OfficialCardEffect(string effectId, OfficialEffectKind kind)
        {
            EffectId = effectId;
            Kind = kind;
        }

        private static readonly HashSet<string> RootFields = new HashSet<string>(StringComparer.Ordinal)
        {
            "id", "displayName", "kind", "applicationMode", "amount", "triggerEvent", "targetScope", "sourceFilter",
            "statusId", "tokenId", "limitScope", "limitCount", "successRule"
        };

        /// <summary>몬스터 정의 효과 ID 접두어 (`RD-18` §6.3 `EFF.MON.<class>.<monster>`).</summary>
        public const string MonsterEffectPrefix = "EFF.MON.";

        /// <summary>
        /// 공식 행의 실행 담당 (`RD-18` §6.17). 행을 실행 정의로 바꾸지 않으며 조회만 한다 (부작용 없음).
        /// F6~F9는 IMP-082, 단일 kind 9종과 F1은 IMP-088, 그 밖(F10~F22, 몬스터·유물 전용 등)은 다른 작업이다.
        /// </summary>
        public static OfficialEffectRuntimeOwner Classify(DataRow effect)
        {
            if (effect == null) return OfficialEffectRuntimeOwner.OtherWork;
            // 몬스터 정의 효과(`EFF.MON.*`)는 형태가 스킬 단일 kind와 같아도 몬스터 특성 실행(IMP-090) 담당이다 (`RD-18` §6.17).
            if (effect.Str("id")?.StartsWith(MonsterEffectPrefix, StringComparison.Ordinal) == true) return OfficialEffectRuntimeOwner.OtherWork;
            string kind = effect.Str("kind");
            if (kind == "Composite")
            {
                IReadOnlyList<object> branches;
                try { branches = OfficialRows.List(effect, "branches"); }
                catch (OfficialCombatDataException) { return OfficialEffectRuntimeOwner.OtherWork; }
                catch (FormatException) { return OfficialEffectRuntimeOwner.OtherWork; }
                string target = branches != null && branches.Count > 0 ? OfficialRows.Text(OfficialRows.Map(branches[0]), "target") : null;
                switch (target)
                {
                    case "SelectedDiscardCard":
                        // `RD-18` §6.6 C1: 루트 한도 3필드가 없는 F7(`EFF.BEA.GK08` 예외)은 IMP-089 담당이다. 한도가 있는 F7은 IMP-082 그대로.
                        return HasRootLimitField(effect) ? OfficialEffectRuntimeOwner.Imp082Composite : OfficialEffectRuntimeOwner.OtherWork;
                    case "LockedEnemyMonsters":
                    case "AllySlots":
                    case "OtherLivingAllies":
                        return OfficialEffectRuntimeOwner.Imp082Composite;
                    case "SelectedLivingAlly":
                        return OfficialEffectRuntimeOwner.Imp088;
                    default:
                        return OfficialEffectRuntimeOwner.OtherWork;
                }
            }
            return Enum.TryParse(kind, false, out OfficialEffectKind parsed) && parsed != OfficialEffectKind.Composite
                && Enum.IsDefined(typeof(OfficialEffectKind), parsed) && IsSingleShapeSupported(effect)
                ? OfficialEffectRuntimeOwner.Imp088 : OfficialEffectRuntimeOwner.OtherWork;
        }

        private static bool HasRootLimitField(DataRow effect) =>
            effect.Has("limitScope") || effect.Has("limitCount") || effect.Has("successRule");

        private static bool IsSingleShapeSupported(DataRow effect)
        {
            try
            {
                FromRow(effect, (_, __) => null, resolveReferences: false);
                return true;
            }
            catch (OfficialCombatDataException)
            {
                return false;
            }
        }

        /// <summary>공식 행을 읽는다. IMP-088 계약과 다르면 예외로 거부한다 (실행 전 fail-closed, 레거시 대체 없음).</summary>
        public static OfficialCardEffect FromRow(DataRow effect, Func<string, string, DataRow> lookup) => FromRow(effect, lookup, resolveReferences: true);

        private static OfficialCardEffect FromRow(DataRow effect, Func<string, string, DataRow> lookup, bool resolveReferences)
        {
            const string t = SchemaTableNames.EffectDef;
            if (effect == null) throw new OfficialCombatDataException(t, "", "id", "EffectDef 행이 없습니다");
            if (lookup == null) throw new ArgumentNullException(nameof(lookup));
            string id = effect.Str("id");
            string kindText = effect.Str("kind");
            if (kindText == "Composite")
                return new OfficialCardEffect(id, OfficialEffectKind.Composite)
                {
                    Trigger = OfficialEffectTrigger.CardPlayConfirmed,
                    Scope = OfficialTargetScope.SelectedLivingAlly,
                    Composite = OfficialF1Effect.FromRow(effect)
                };
            if (!Enum.TryParse(kindText, false, out OfficialEffectKind kind) || !Enum.IsDefined(typeof(OfficialEffectKind), kind))
                throw OfficialF1Effect.Fail(id, "kind", $"IMP-088 실행 kind가 아닙니다: {kindText}");
            foreach (string column in effect.Columns)
                if (effect.Has(column) && !RootFields.Contains(column)) throw OfficialF1Effect.Fail(id, column, "IMP-088 단일 효과에 없는 필드입니다");
            if (OfficialRows.OptionalString(effect, "applicationMode") != "Grant") throw OfficialF1Effect.Fail(id, "applicationMode", "Grant만 지원합니다");
            var result = new OfficialCardEffect(id, kind)
            {
                Trigger = ParseTrigger(id, OfficialRows.OptionalString(effect, "triggerEvent")),
                Scope = ParseScope(id, OfficialRows.OptionalString(effect, "targetScope"))
            };
            string filter = OfficialRows.OptionalString(effect, "sourceFilter");
            bool hasAmount = effect.Has("amount");
            bool hasStatus = effect.Has("statusId");
            bool hasToken = effect.Has("tokenId");
            bool hasLimit = effect.Has("limitScope") || effect.Has("limitCount") || effect.Has("successRule");
            var scope = result.Scope;
            var trigger = result.Trigger;
            bool ok;
            switch (kind)
            {
                case OfficialEffectKind.Damage:
                    ok = hasAmount && !hasStatus && !hasToken && !hasLimit
                        && (((scope == OfficialTargetScope.EnemyOne || scope == OfficialTargetScope.AllEnemyMonsters) && filter == "SkillDamageFormula"
                                && trigger != OfficialEffectTrigger.OnDraw)
                            || (scope == OfficialTargetScope.Player && filter == "CurseDamageShieldable" && trigger != OfficialEffectTrigger.SacrificeSucceeded));
                    break;
                case OfficialEffectKind.Shield:
                    ok = hasAmount && !hasStatus && !hasToken && !hasLimit && filter == "ShieldAbsorbAndExpire" && trigger == OfficialEffectTrigger.CardPlayConfirmed
                        && (scope == OfficialTargetScope.AllyOne || scope == OfficialTargetScope.AllLivingAllyMonsters || scope == OfficialTargetScope.SelectedEvolvableAlly
                            || scope == OfficialTargetScope.AllEvolvableAllies || scope == OfficialTargetScope.SelectedLivingAllyFusionResult);
                    break;
                case OfficialEffectKind.ApplyStatus:
                    ok = hasAmount && hasStatus && !hasToken && !hasLimit
                        && ((filter == null && trigger != OfficialEffectTrigger.OnDraw
                                && (scope == OfficialTargetScope.EnemyOne || scope == OfficialTargetScope.AllEnemyMonsters
                                    || (scope == OfficialTargetScope.AllyOne && trigger == OfficialEffectTrigger.CardPlayConfirmed)))
                            || (scope == OfficialTargetScope.Player && filter == "ActualHandDrawOnly" && trigger == OfficialEffectTrigger.OnDraw));
                    break;
                case OfficialEffectKind.RemoveStatus:
                    ok = !hasAmount && hasStatus && !hasToken && !hasLimit && filter == "RemoveAllStacks"
                        && scope == OfficialTargetScope.SelectedAllyWithStatus && trigger == OfficialEffectTrigger.CardPlayConfirmed;
                    break;
                case OfficialEffectKind.Draw:
                    ok = hasAmount && !hasStatus && !hasToken && filter == null && scope == OfficialTargetScope.PlayerHand
                        && trigger != OfficialEffectTrigger.OnDraw;
                    break;
                case OfficialEffectKind.CrystalGain:
                    ok = hasAmount && !hasStatus && !hasToken && !hasLimit && filter == null && scope == OfficialTargetScope.NextPlayerTurnCrystal
                        && trigger != OfficialEffectTrigger.OnDraw;
                    break;
                case OfficialEffectKind.CreateToken:
                    ok = hasAmount && !hasStatus && hasToken && !hasLimit && filter == null && scope == OfficialTargetScope.EmptyAllySlots
                        && trigger == OfficialEffectTrigger.CardPlayConfirmed;
                    break;
                case OfficialEffectKind.Heal:
                    ok = hasAmount && !hasStatus && !hasToken && !hasLimit && filter == null && scope == OfficialTargetScope.SelectedHealableAlly
                        && trigger == OfficialEffectTrigger.CardPlayConfirmed;
                    break;
                case OfficialEffectKind.Exhaust:
                    ok = hasAmount && !hasStatus && !hasToken && !hasLimit && filter == "EligibleHandExhaustRequireAtLeastOne"
                        && scope == OfficialTargetScope.RandomOtherEligibleHandCardByIdAsc && trigger == OfficialEffectTrigger.CardPlayConfirmed;
                    break;
                default:
                    ok = false;
                    break;
            }
            if (!ok) throw OfficialF1Effect.Fail(id, "targetScope", $"{kind}의 대상·필터·트리거·필드 조합이 IMP-088 계약과 다릅니다");
            if (hasAmount) result.Amount = OfficialRows.PositiveInt(effect, t, "amount");
            if (kind == OfficialEffectKind.Exhaust && result.Amount != 1) throw OfficialF1Effect.Fail(id, "amount", "망각은 1장");
            if (hasLimit)
            {
                if (OfficialRows.OptionalString(effect, "limitScope") != "Round" || OfficialRows.OptionalString(effect, "successRule") != "CardPlayConfirmed")
                    throw OfficialF1Effect.Fail(id, "limitScope", "한도는 limitScope Round·successRule CardPlayConfirmed");
                result.RoundLimit = OfficialRows.PositiveInt(effect, t, "limitCount");
            }
            if (!resolveReferences) return result;
            if (hasStatus) result.Status = OfficialRows.Status(lookup, OfficialRows.RequiredString(effect, t, "statusId"));
            if (hasToken)
            {
                string tokenId = OfficialRows.RequiredString(effect, t, "tokenId");
                result.Token = OfficialTokenDefinition.FromRow(
                    lookup(SchemaTableNames.AllyMonsterDef, tokenId) ?? throw OfficialF1Effect.Fail(id, "tokenId", $"토큰 정의가 없습니다: {tokenId}"), lookup);
            }
            return result;
        }

        private static OfficialEffectTrigger ParseTrigger(string id, string text) =>
            text != null && Enum.TryParse(text, false, out OfficialEffectTrigger v) && Enum.IsDefined(typeof(OfficialEffectTrigger), v)
                ? v : throw OfficialF1Effect.Fail(id, "triggerEvent", $"IMP-088 트리거가 아닙니다: {text}");

        private static OfficialTargetScope ParseScope(string id, string text) =>
            text != null && text != nameof(OfficialTargetScope.SelectedLivingAlly)
                && Enum.TryParse(text, false, out OfficialTargetScope v) && Enum.IsDefined(typeof(OfficialTargetScope), v)
                ? v : throw OfficialF1Effect.Fail(id, "targetScope", $"IMP-088 대상 범위가 아닙니다: {text}");
    }

    /// <summary>공식 카드의 IMP-088 실행 정의 (`CardDef.effectId`·`effectIds` 전체 순서).</summary>
    public sealed class OfficialCard
    {
        public IReadOnlyList<string> EffectIds { get; }
        public bool SacrificeFirst { get; }
        /// <summary>IMP-088 효과. 확장(<see cref="IOfficialCardEffectFamily"/>)이 만든 카드는 null.</summary>
        public OfficialCardEffect Effect { get; }
        /// <summary>사용 동작. `OnDraw` 저주(사용 불가)는 null이다.</summary>
        public CardHandler Handler { get; }
        /// <summary>확장이 만든 카드의 담당 작업 ID (예: IMP-089). IMP-088 카드는 null.</summary>
        public string ExtensionWorkId { get; }

        internal OfficialCard(IReadOnlyList<string> effectIds, bool sacrificeFirst, OfficialCardEffect effect, CardHandler handler, string extensionWorkId)
        {
            EffectIds = effectIds;
            SacrificeFirst = sacrificeFirst;
            Effect = effect;
            Handler = handler;
            ExtensionWorkId = extensionWorkId;
        }
    }

    /// <summary>
    /// 후속 작업 인수 인터페이스 (RT88-01 AC-08, `RD-18` §6.17): IMP-089(F10~F22 등 스킬 Composite)·IMP-090(몬스터 특성)이
    /// 자기 효과의 카드 동작을 공통 카드 경계에 붙인다. IMP-088은 구현체를 두지 않으며, 받는 쪽이 없으면 해당 효과는 거부된다.
    /// </summary>
    public interface IOfficialCardEffectFamily
    {
        /// <summary>담당 작업 ID (예: "IMP-089").</summary>
        string WorkId { get; }
        /// <summary>이 효과 행을 실행하는지. 부작용 없는 조회여야 한다.</summary>
        bool Accepts(DataRow effect);
        /// <summary>카드 동작을 만든다. 지원하지 않는 형태면 <see cref="OfficialCombatDataException"/>으로 거부한다.</summary>
        CardHandler CreateHandler(DataRow card, IReadOnlyList<string> effectIds, Func<string, string, DataRow> lookup);
    }

    /// <summary>
    /// 공식 `CardDef` 행 → 실행 가능한 <see cref="CardDefinition"/> (IMP-088 공통 카드 경계, RT88-01). IMP-044가 공식 카탈로그 행을 넘겨 쓴다.
    /// F6~F9 Composite 카드는 기존 IMP-082 경계(<see cref="OfficialCompositeCards"/>)로 보낸다. 미지원 효과·참조 누락은 예외로 거부한다.
    /// </summary>
    public static class OfficialCards
    {
        public static CardDefinition CreateCardDefinition(DataRow card, Func<string, string, DataRow> lookup,
            IReadOnlyList<IOfficialCardEffectFamily> extensions = null)
        {
            const string t = SchemaTableNames.CardDef;
            if (card == null) throw new OfficialCombatDataException(t, "", "id", "CardDef 행이 없습니다");
            if (lookup == null) throw new ArgumentNullException(nameof(lookup));
            string id = card.Str("id");
            string kindText = card.Str("kind");
            if (kindText != "Skill" && kindText != "Curse") throw new OfficialCombatDataException(t, id, "kind", "IMP-088 공식 카드는 Skill·Curse만 지원합니다");
            var ids = ReadEffectIds(card);
            if (ids.Count == 0 || ids.Skip(1).Contains(OfficialCompositeCards.SacrificeHandlerId))
                throw new OfficialCombatDataException(t, id, "effectIds", "Sacrifice는 맨 앞 1회만 허용합니다");
            bool sacrificeFirst = ids[0] == OfficialCompositeCards.SacrificeHandlerId;
            var rest = ids.Skip(sacrificeFirst ? 1 : 0).ToList();
            if (rest.Count != 1) throw new OfficialCombatDataException(t, id, "effectIds", "실행 효과는 정확히 1개입니다");
            if (sacrificeFirst && kindText != "Skill") throw new OfficialCombatDataException(t, id, "effectIds", "Sacrifice는 스킬 카드만 씁니다");
            var row = lookup(SchemaTableNames.EffectDef, rest[0]) ?? throw new OfficialCombatDataException(t, id, "effectId", $"EffectDef가 없습니다: {rest[0]}");
            if (card.TryGetRaw("delayed", out object delayed) && delayed is bool isTrap && isTrap)
            {
                if (kindText != "Skill" || sacrificeFirst || !TrapDataSchema.IsTrapEffect(row))
                    throw new OfficialCombatDataException(t, id, "delayed", "함정은 함정 효과 하나를 가진 스킬 카드입니다");
                var trap = NewDefinition(card, kindText);
                trap.Trap = TrapDefinition.FromRows(card, row, lookup);
                trap.Official = new OfficialCard(new ReadOnlyCollection<string>(ids), false, null, new CardHandler(), "IMP-093");
                return trap;
            }
            var owner = OfficialCardEffect.Classify(row);
            if (owner == OfficialEffectRuntimeOwner.Imp082Composite)
                return OfficialCompositeCards.CreateCardDefinition(card, lookup);
            var def = NewDefinition(card, kindText);
            var readOnlyIds = new ReadOnlyCollection<string>(ids);
            if (owner == OfficialEffectRuntimeOwner.OtherWork)
            {
                var family = extensions?.FirstOrDefault(f => f != null && f.Accepts(row));
                if (family == null)
                    throw new OfficialCombatDataException(SchemaTableNames.EffectDef, rest[0], "kind", "IMP-088 실행 범위가 아니며 받는 확장이 없습니다");
                def.Official = new OfficialCard(readOnlyIds, sacrificeFirst, null, family.CreateHandler(card, readOnlyIds, lookup), family.WorkId);
                return def;
            }
            var effect = OfficialCardEffect.FromRow(row, lookup);
            bool needsSacrifice = effect.Trigger == OfficialEffectTrigger.SacrificeSucceeded;
            if (sacrificeFirst != needsSacrifice)
                throw new OfficialCombatDataException(t, id, "effectIds", "SacrificeSucceeded 효과와 Sacrifice 위치가 맞지 않습니다");
            if (effect.Trigger == OfficialEffectTrigger.OnDraw && kindText != "Curse")
                throw new OfficialCombatDataException(t, id, "kind", "OnDraw 효과는 저주 카드만 씁니다");
            if (effect.Scope == OfficialTargetScope.Player && kindText != "Curse")
                throw new OfficialCombatDataException(t, id, "kind", "플레이어 대상 저주 효과는 저주 카드만 씁니다");
            if (effect.Composite?.UsesElement == true) def.ImbuesElement = true;
            def.Official = new OfficialCard(readOnlyIds, sacrificeFirst, effect, OfficialCardRuntime.CreateHandler(effect, sacrificeFirst), null);
            return def;
        }

        private static CardDefinition NewDefinition(DataRow card, string kindText)
        {
            const string t = SchemaTableNames.CardDef;
            string classId = OfficialRows.RequiredString(card, t, "classId");
            return new CardDefinition
            {
                Id = card.Str("id"),
                Type = kindText == "Curse" ? CardType.Curse : CardType.Skill,
                Cost = OfficialRows.NonNegativeInt(card, t, "cost"),
                Exhaust = card.TryGetRaw("exhaust", out object exhaust) && exhaust is bool e && e,
                Ethereal = card.TryGetRaw("ethereal", out object ethereal) && ethereal is bool h && h,
                Class = classId.StartsWith("CLASS.", StringComparison.Ordinal) ? classId.Substring("CLASS.".Length) : classId,
            };
        }

        private static List<string> ReadEffectIds(DataRow card)
        {
            string single = OfficialRows.OptionalString(card, "effectId");
            var list = OfficialRows.List(card, "effectIds");
            if ((single == null) == (list == null))
                throw new OfficialCombatDataException(SchemaTableNames.CardDef, card.Str("id"), "effectIds", "effectId·effectIds 중 정확히 하나");
            var ids = single != null ? new List<string> { single } : list.Select(x => x as string).ToList();
            if (ids.Any(string.IsNullOrEmpty))
                throw new OfficialCombatDataException(SchemaTableNames.CardDef, card.Str("id"), "effectIds", "빈 효과 ID");
            return ids;
        }
    }

    /// <summary>
    /// IMP-088 사전 검증과 해결 (RT88-01~06). 모든 실행은 기존 큐·피해·상태·드로우·회복·희생·토큰·사망 트리거 경로를 쓴다.
    /// 사전 검증 거부는 상태·난수·사건 변화 0이다 (`RD-07`). 실행 직전 대상을 다시 확인하며 다른 대상으로 바꾸지 않는다.
    /// </summary>
    public static class OfficialCardRuntime
    {
        internal static CardHandler CreateHandler(OfficialCardEffect effect, bool sacrificeFirst)
        {
            if (effect.Trigger == OfficialEffectTrigger.OnDraw) return null;
            var target = TargetRule(effect.Scope);
            var handler = new CardHandler
            {
                Target = sacrificeFirst && target == CardTarget.None ? CardTarget.SelectedAlly : target,
                Validate = (c, p) => Validate(c, p, effect),
                Enqueue = (c, p) => Enqueue(c, p, effect)
            };
            if (sacrificeFirst)
            {
                handler.RequiredClassAbility = ClassAbility.Sacrifice;
                handler.SacrificeMin = 1;
                handler.SacrificeMax = 1;
            }
            else if (effect.Kind == OfficialEffectKind.Heal || effect.Composite?.UsesHeal == true)
            {
                handler.RequiredClassAbility = ClassAbility.CombatHeal;
                handler.HealAmount = effect.Kind == OfficialEffectKind.Heal ? effect.Amount
                    : effect.Composite.Branches.SelectMany(b => b.Steps).First(s => s.Op == "Heal").Amount;
            }
            return handler;
        }

        private static CardTarget TargetRule(OfficialTargetScope scope)
        {
            switch (scope)
            {
                case OfficialTargetScope.EnemyOne:
                    return CardTarget.SelectedEnemy;
                case OfficialTargetScope.AllyOne:
                case OfficialTargetScope.SelectedEvolvableAlly:
                case OfficialTargetScope.SelectedLivingAllyFusionResult:
                case OfficialTargetScope.SelectedHealableAlly:
                case OfficialTargetScope.SelectedAllyWithStatus:
                case OfficialTargetScope.SelectedLivingAlly:
                    return CardTarget.SelectedAlly;
                default:
                    return CardTarget.None;
            }
        }

        // ---------- ① 사전 검증 (조회만) ----------

        internal static bool Validate(BattleContext ctx, CardPlay play, OfficialCardEffect effect)
        {
            if (effect.RoundLimit > 0 && ctx.CompositeRoundSuccessCount(effect.EffectId) >= effect.RoundLimit) return false;
            var ally = play.Target as RuntimeMonster;
            switch (effect.Scope)
            {
                case OfficialTargetScope.SelectedEvolvableAlly:
                case OfficialTargetScope.SelectedLivingAllyFusionResult:
                case OfficialTargetScope.SelectedHealableAlly:
                case OfficialTargetScope.SelectedAllyWithStatus:
                    return IsSelectedAllyEligible(ctx, ally, effect);
                case OfficialTargetScope.RandomOtherEligibleHandCardByIdAsc:
                    return ExhaustCandidates(ctx, play.Card).Count > 0;
                case OfficialTargetScope.SelectedLivingAlly:
                    return OfficialF1Runtime.CanApply(ctx, play, effect.Composite);
                default:
                    return true;
            }
        }

        /// <summary>새 대상 범위 판정 (RT88-04). 사전 검증·실행 직전 재검증·고정 집합이 같은 기준을 쓴다. 부작용 없음.</summary>
        internal static bool IsSelectedAllyEligible(BattleContext ctx, RuntimeMonster m, OfficialCardEffect effect)
        {
            if (!IsLivingFieldAlly(ctx, m)) return false;
            switch (effect.Scope)
            {
                case OfficialTargetScope.SelectedEvolvableAlly:
                case OfficialTargetScope.AllEvolvableAllies:
                    return IsEvolvable(ctx, m);
                case OfficialTargetScope.SelectedLivingAllyFusionResult:
                    return m.IsFusionResult;
                case OfficialTargetScope.SelectedHealableAlly:
                    return m.CurrentHP < m.MaxHP.FinalValue && !m.Flags.CannotHeal;
                case OfficialTargetScope.SelectedAllyWithStatus:
                    return effect.Status.HasValue && m.Statuses.Stacks(effect.Status.Value) > 0;
                default:
                    return true;
            }
        }

        internal static bool IsLivingFieldAlly(BattleContext ctx, RuntimeMonster m) =>
            m != null && ctx.IsValidLiveUnit(m, requireTargetable: false) && ctx.Allies.Contains(m) && ctx.Field.PositionOf(m).HasValue;

        /// <summary>
        /// 진화 가능 아군 (`RD-15` BEA 진화 보호·무리의 보호): 살아 있는 전장 아군이고, 현재 정의에 진화 권한(BEA·NEU)과 다음 단계가 있다.
        /// 최종형·진화 경로 없는 정의는 아니다. 활성화 대기 중인 어린 늑대도 다음 단계가 있으므로 진화 가능이다.
        /// </summary>
        internal static bool IsEvolvable(BattleContext ctx, RuntimeMonster m) =>
            IsLivingFieldAlly(ctx, m) && ctx.Evolution != null && EvolutionRules.HasAuthority(ctx, m.DataId) && ctx.Evolution.CanEvolve(m.DataId);

        /// <summary>
        /// 망각 후보 (`RD-15` CUR_005): 처리 중인 자기 자신을 뺀 손패. 융합 결과 카드(전투·런)·무효 전투 카드는 빼고, 카드 ID 오름차순(같으면 인스턴스 순).
        /// 토큰은 카드가 없고 소멸 영역·전장 연결 카드는 손패 영역 검사로 빠진다. 손패의 다른 저주(전투 생성 포함)는 후보다.
        /// </summary>
        internal static List<RuntimeCard> ExhaustCandidates(BattleContext ctx, RuntimeCard self)
        {
            var deck = ctx.Player?.Deck;
            if (deck == null) return new List<RuntimeCard>();
            return deck.Hand
                .Where(c => c != null && !ReferenceEquals(c, self) && c.Zone == CardZone.Hand && !c.IsBattleFusionResult && !c.FromFusion
                    && (!c.BattleCardId.HasValue || ctx.Ids.ValidateBattleCardReference(c.BattleCardId.Value).IsValid))
                .OrderBy(c => c.CardId, StringComparer.Ordinal).ThenBy(c => c.InstanceId)
                .ToList();
        }

        // ---------- ② 등록 ----------

        /// <summary>
        /// 효과 등록. 희생 카드는 희생 Main·Death·Trigger 뒤의 보상 Main 안에서 불리므로 바로 해결하고(실제 희생 0이면 효과 0),
        /// 그 밖의 카드는 카드 사용 처리 뒤 Main 1개로 해결한다. 라운드 한도는 `CardPlayConfirmed` 시점에 쓴다.
        /// </summary>
        internal static void Enqueue(BattleContext ctx, CardPlay play, OfficialCardEffect effect)
        {
            if (effect.RoundLimit > 0) ctx.RecordCompositeRoundSuccess(effect.EffectId);
            // 원소 부여: 실행은 카드 사용 흐름이 넣은 기존 원소 부여 Main이 한다 (`RD-15` R3-A, 재검증 포함).
            if (effect.Composite?.UsesElement == true) return;
            var expected = play.Target?.EntityId;
            if (play.SacrificeSession != null)
            {
                if (play.ActualSacrifices < 1)
                {
                    ctx.RecordCompositeSkip(effect.EffectId, play.Card, "SacrificeFailed");
                    return;
                }
                Resolve(ctx, play, effect, expected);
                return;
            }
            ctx.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, effect.EffectId, x => Resolve(x, play, effect, expected)));
        }

        // ---------- ③ 해결 ----------

        private static void Resolve(BattleContext ctx, CardPlay play, OfficialCardEffect effect, BattleEntityId? expected)
        {
            string cardId = play.Def?.Id;
            switch (effect.Kind)
            {
                case OfficialEffectKind.Damage:
                    if (effect.Scope == OfficialTargetScope.Player) CurseDamage(ctx, effect, BattleEventSource.Skill);
                    else if (effect.Scope == OfficialTargetScope.EnemyOne)
                    {
                        if (SelectedEnemy(ctx, play, effect, expected) is RuntimeEnemy enemy)
                            new DamageAction { Source = ctx.Player, Target = enemy, BaseDamage = effect.Amount, EventSource = BattleEventSource.Skill, AttributionCardId = cardId }.Execute(ctx);
                    }
                    else
                    {
                        var hits = LockedEnemyMonsters(ctx).Select(e => new DamageGroupHit
                        {
                            Source = ctx.Player, Target = e, BaseDamage = effect.Amount, IsArea = true,
                            EventSource = BattleEventSource.Area, AttributionCardId = cardId
                        }).ToList();
                        if (hits.Count > 0) new DamageGroupAction(hits).Execute(ctx);
                    }
                    break;
                case OfficialEffectKind.Shield:
                    foreach (var ally in AllyTargets(ctx, play, effect, expected))
                        ally.Statuses.Apply(StatusType.Shield, effect.Amount, ctx);
                    break;
                case OfficialEffectKind.ApplyStatus:
                    ResolveApplyStatus(ctx, play, effect, expected);
                    break;
                case OfficialEffectKind.RemoveStatus:
                    foreach (var ally in AllyTargets(ctx, play, effect, expected))
                        ally.Statuses.Remove(effect.Status.Value);
                    break;
                case OfficialEffectKind.Draw:
                    ctx.Player.Deck.Draw(effect.Amount);
                    break;
                case OfficialEffectKind.CrystalGain:
                    ctx.Player.NextTurnCrystal += effect.Amount;
                    break;
                case OfficialEffectKind.CreateToken:
                    OfficialCompositeRuntime.CreateTokensFirstEmpty(ctx, effect.EffectId, effect.Token, effect.Amount, 0);
                    break;
                case OfficialEffectKind.Heal:
                    foreach (var ally in AllyTargets(ctx, play, effect, expected))
                        ctx.Heal(ally, effect.Amount, CardEffects.HealSrc(play));
                    break;
                case OfficialEffectKind.Exhaust:
                    ResolveExhaust(ctx, play, effect);
                    break;
                case OfficialEffectKind.Composite:
                    OfficialF1Runtime.Resolve(ctx, play, effect.Composite, expected);
                    break;
            }
        }

        private static void ResolveApplyStatus(BattleContext ctx, CardPlay play, OfficialCardEffect effect, BattleEntityId? expected)
        {
            var status = effect.Status.Value;
            switch (effect.Scope)
            {
                case OfficialTargetScope.EnemyOne:
                    if (SelectedEnemy(ctx, play, effect, expected) is RuntimeEnemy enemy)
                        enemy.Statuses.Apply(status, effect.Amount, ctx, StatusSource.Of(ctx.Player, play.Def.Id));
                    break;
                case OfficialTargetScope.AllEnemyMonsters:
                    foreach (var e in LockedEnemyMonsters(ctx))
                    {
                        if (!ctx.IsValidLiveUnit(e, requireTargetable: false))
                        {
                            ctx.RecordInvalidTarget(effect.EffectId, e);
                            continue;
                        }
                        e.Statuses.Apply(status, effect.Amount, ctx, StatusSource.Of(ctx.Player, play.Def.Id));
                    }
                    break;
                case OfficialTargetScope.AllyOne:
                    foreach (var ally in AllyTargets(ctx, play, effect, expected))
                        ally.Statuses.Apply(status, effect.Amount, ctx);
                    break;
            }
        }

        /// <summary>
        /// 망각 해결: 실행 시점의 후보를 다시 고정해 기존 RNG로 1장을 소멸한다. 후보가 사라졌으면 난수·이동 없이 건너뛴다.
        /// 고른 카드의 사용 효과는 발동하지 않는다.
        /// </summary>
        private static void ResolveExhaust(BattleContext ctx, CardPlay play, OfficialCardEffect effect)
        {
            var candidates = ExhaustCandidates(ctx, play.Card);
            if (candidates.Count == 0)
            {
                ctx.RecordCompositeSkip(effect.EffectId, play.Card, "NoCandidate");
                return;
            }
            var chosen = candidates[ctx.Random.Next(0, candidates.Count)];
            ctx.Player.Deck.ExhaustFromHand(chosen);
            ctx.RecordKeywordMove(chosen, CardZone.Hand, "Effect:" + effect.EffectId);
        }

        /// <summary>저주 피해 (`RD-15` 저주 피해): 공격·반격이 아니며 Shield가 먼저 흡수하고 DEF·Weak·Vulnerable을 적용하지 않는다.</summary>
        private static void CurseDamage(BattleContext ctx, OfficialCardEffect effect, BattleEventSource source) =>
            new DamageAction { Source = null, Target = ctx.Player, BaseDamage = effect.Amount, IsStatusTick = true, EventSource = source }.Execute(ctx);

        private static RuntimeEnemy SelectedEnemy(BattleContext ctx, CardPlay play, OfficialCardEffect effect, BattleEntityId? expected)
        {
            var enemy = play.Target as RuntimeEnemy;
            if (enemy == null || !Equals(expected, enemy.EntityId) || !ctx.IsValidLiveUnit(enemy, requireTargetable: true) || !ctx.Enemies.Contains(enemy))
            {
                ctx.RecordInvalidTarget(effect.EffectId, play.Target, expectedTargetId: expected);
                return null;
            }
            return enemy;
        }

        /// <summary>
        /// 아군 대상: 지정 범위는 사전 선택한 그 개체를 실행 직전에 다시 확인하고(무효면 건너뜀, 교체 없음),
        /// 집합 범위는 해결 시작 시점에 등장 순서로 고정한다 (파생 충원 미포함).
        /// </summary>
        private static List<RuntimeMonster> AllyTargets(BattleContext ctx, CardPlay play, OfficialCardEffect effect, BattleEntityId? expected)
        {
            if (effect.Scope == OfficialTargetScope.AllLivingAllyMonsters || effect.Scope == OfficialTargetScope.AllEvolvableAllies)
                return ctx.Allies.Where(a => IsSelectedAllyEligible(ctx, a, effect))
                    .OrderBy(a => a.EntityId.Value.Sequence).ToList();
            var ally = play.Target as RuntimeMonster;
            if (ally == null || !Equals(expected, ally.EntityId) || !IsSelectedAllyEligible(ctx, ally, effect))
            {
                ctx.RecordInvalidTarget(effect.EffectId, play.Target, expectedTargetId: expected);
                return new List<RuntimeMonster>();
            }
            return new List<RuntimeMonster> { ally };
        }

        /// <summary>적 몬스터 집합: 해결 시작 시점의 적격 적(독립 보스 본체·대기열 제외, 보스 하수인 포함), 등장 순서 (F6과 같은 기준).</summary>
        internal static List<RuntimeEnemy> LockedEnemyMonsters(BattleContext ctx) =>
            ctx.Enemies
                .Where(e => !e.IsBoss && ctx.IsValidLiveUnit(e, requireTargetable: true) && ctx.Field.PositionOf(e).HasValue)
                .OrderBy(e => e.EntityId.Value.Sequence)
                .ToList();

        // ---------- 저주 OnDraw (RT88-06) ----------

        /// <summary>
        /// 공식 저주의 실제 손패 드로우 반응 (`ActualHandDrawOnly`). 드로우 기록 뒤 Trigger 큐에 넣는다.
        /// 드로우 경로(<see cref="BattleContext"/> 드로우 해결)만 부르며, 손패 초과·비드로우 손패 배치·저장 복원은 부르지 않는다.
        /// </summary>
        internal static void OnDrawn(BattleContext ctx, RuntimeCard card, OfficialCard official)
        {
            var effect = official?.Effect;
            if (effect == null || effect.Trigger != OfficialEffectTrigger.OnDraw || card == null) return;
            ctx.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, effect.EffectId, x =>
            {
                if (effect.Kind == OfficialEffectKind.ApplyStatus) x.Player.Statuses.Apply(effect.Status.Value, effect.Amount, x);
                else if (effect.Kind == OfficialEffectKind.Damage) CurseDamage(x, effect, BattleEventSource.Trigger);
            }));
        }

        // ---------- 무특성·사망 특성 (RT88-05) ----------

        /// <summary>
        /// 몬스터 특성 선언 인수 인터페이스 (IMP-090·IMP-044): 공식 AllyMonsterDef의 특성 효과 ID를 전투 개체에 기록한다.
        /// 기록된 개체는 무특성(`Traitless`)이 아니다. 실행은 하지 않는다.
        /// </summary>
        public static void DeclareMonsterTraits(RuntimeMonster monster, IEnumerable<string> traitEffectIds)
        {
            if (monster == null || traitEffectIds == null) return;
            foreach (string id in traitEffectIds)
                if (!string.IsNullOrEmpty(id)) monster.OfficialDeclaredTraits.Add(id);
        }

        /// <summary>
        /// 무특성 아군 (`RD-15` 피의 의식): 선언된 공식 특성·공식 직접 공격 후 특성·현재 개체가 받은 부여 특성이 없고,
        /// 기존 몬스터 효과 처리기·성장(진화 단계)·원소 변환 형태가 없는 정의. 부작용 없음.
        /// </summary>
        internal static bool IsTraitless(BattleContext ctx, RuntimeMonster m)
        {
            if (m == null || !m.EntityId.HasValue) return false;
            if (m.OfficialDeclaredTraits.Count > 0 || m.OfficialAttackTrait != null) return false;
            if (m.OfficialGrantedTraits.Values.Any(id => id.Equals(m.EntityId.Value))) return false;
            if (MonsterEffects.Handles(m.DataId)) return false;
            var def = ctx.Cards?.Get(m.DataId);
            if (def != null && (def.RequiresMonsterEffectHandler || def.TransformsByElement)) return false;
            if (ctx.Evolution != null && ctx.Evolution.CanEvolve(m.DataId)) return false;
            return true;
        }

        /// <summary>
        /// 피의 낙인 부여 (`EFF.NEC.BLOOD_MARK`): 그 개체의 사망 효과(Death)로 등록한다. 기존 RD-05 사망 확정 → 칸 해제 → 처치·사망·그 밖 등록 순서를 그대로 쓴다.
        /// 자기 직접 공격 뒤 반격 사망이면 기록된 방어자, 적 직접 공격 사망이면 기록된 공격자에게만 고정 피해(Shield 흡수)를 준다.
        /// 스킬·지속 피해·희생·광역·반사 사망은 미발동. 실행 시 그 상대가 사망 확정·전장 이탈이면 미발동이며 다른 적으로 바꾸지 않는다.
        /// 보스 본체는 칸이 없어도 전장에 있는 상대다 (RD04-B01).
        /// </summary>
        internal static void GrantDeathTrait(BattleContext ctx, RuntimeMonster marked, string effectId, int followUpDamage)
        {
            var markedId = marked.EntityId.Value;
            marked.OfficialGrantedTraits[effectId] = markedId;
            ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, marked, (x, info) =>
            {
                var opponent = RecordedDeathOpponent(x, info, markedId);
                if (opponent == null) return null;
                var opponentId = opponent.EntityId;
                return new EffectAction(BattleActionType.Trigger, effectId, y =>
                {
                    if (!Equals(opponentId, opponent.EntityId) || opponent.DeathConfirmed || !y.IsValidLiveUnit(opponent, requireTargetable: false)
                        || !y.Enemies.Contains(opponent) || (!ReferenceEquals(opponent, y.Field.Boss) && !y.Field.PositionOf(opponent).HasValue))
                    {
                        y.RecordInvalidTarget(effectId, opponent, expectedTargetId: opponentId);
                        return;
                    }
                    new DamageAction { Source = marked, Target = opponent, BaseDamage = followUpDamage, IsStatusTick = true, EventSource = BattleEventSource.Trigger }.Execute(y);
                });
            });
        }

        /// <summary>
        /// 사망 기록의 원인 피해 사건으로 상대를 고른다. 반격(B2) 사망: 행위자 = 기록된 방어자. 적 직접 공격(B1) 사망: 행위자 = 기록된 공격자.
        /// 원인 사건이 없거나 다른 원천이면 null (미발동).
        /// </summary>
        private static RuntimeEnemy RecordedDeathOpponent(BattleContext ctx, TriggerEventInfo info, BattleEntityId markedId)
        {
            var record = info.DeathRecord;
            if (info.IsSacrifice || record == null || record.Kind != DeathKind.Damage || !record.CauseDamageEventSequence.HasValue) return null;
            if (!(info.Killer is RuntimeEnemy killer) || !killer.EntityId.HasValue) return null;
            var cause = ctx.Events.FindActiveEvent(record.CauseDamageEventSequence.Value);
            if (cause == null || cause.Kind != BattleEventKind.DamageApplied || !Equals(cause.TargetEntityId, markedId)
                || !Equals(cause.ActorEntityId, killer.EntityId)) return null;
            return cause.Source == BattleEventSource.Counter || cause.Source == BattleEventSource.DirectAttack ? killer : null;
        }
    }

    /// <summary>F1 사전 검증과 해결 (RT88-03, `RD-18` §6.1). 해결 시 같은 대상의 적격 분기를 한 번 고른 뒤 단계를 배열 순서대로 처리한다.</summary>
    internal static class OfficialF1Runtime
    {
        internal static bool CanApply(BattleContext ctx, CardPlay play, OfficialF1Effect effect)
        {
            var m = play.Target as RuntimeMonster;
            if (!OfficialCardRuntime.IsLivingFieldAlly(ctx, m)) return false;
            var branch = SelectBranch(ctx, m, effect, play.Element);
            if (branch == null) return false;
            if (branch.Condition == OfficialF1Condition.TransformableElemental)
            {
                // 공식 행의 변환 형태와 대상 정의의 변환 형태가 같아야 한다 (기존 원소 부여 Main이 정의의 형태로 변환한다).
                var def = ctx.Cards?.Get(m.DataId);
                return def?.ElementForms != null && def.ElementForms.TryGetValue(branch.Element.Value, out var form)
                    && form == branch.Steps[0].ReferenceId;
            }
            return true;
        }

        /// <summary>대상의 적격 분기 (부작용 없음). 한도에 걸리면 null.</summary>
        internal static OfficialF1Branch SelectBranch(BattleContext ctx, RuntimeMonster m, OfficialF1Effect effect, ElementKind? element)
        {
            OfficialF1Branch Find(OfficialF1Condition c, ElementKind? e = null) => effect.Branches.FirstOrDefault(b => b.Condition == c && b.Element == e);
            OfficialF1Branch branch;
            var first = effect.Branches[0].Condition;
            if (effect.UsesElement)
            {
                if (!element.HasValue) return null;
                var def = ctx.Cards?.Get(m.DataId);
                branch = def != null && def.TransformsByElement
                    ? Find(OfficialF1Condition.TransformableElemental, element)
                    : Find(OfficialF1Condition.ElementEnhancementEligible, element);
            }
            else if (first == OfficialF1Condition.HpFull || first == OfficialF1Condition.HpBelowMax)
                branch = Find(m.CurrentHP >= m.MaxHP.FinalValue ? OfficialF1Condition.HpFull : OfficialF1Condition.HpBelowMax);
            else if (first == OfficialF1Condition.Traitless)
                branch = OfficialCardRuntime.IsTraitless(ctx, m) ? effect.Branches[0] : null;
            else if (first == OfficialF1Condition.UnseededYoungWolf || first == OfficialF1Condition.Other)
            {
                bool youngWolfPath = ctx.Evolution != null && ctx.Evolution.RequiresActivation(m.DataId);
                branch = !youngWolfPath ? Find(OfficialF1Condition.Other)
                    : EvolutionRules.CanActivate(ctx, m) ? Find(OfficialF1Condition.UnseededYoungWolf) : null;
            }
            else branch = effect.Branches[0];
            if (branch == null) return null;
            switch (branch.Limit)
            {
                case OfficialF1Limit.OncePerEntity:
                    return m.OfficialOncePerEntity.Contains(LedgerKey(effect.EffectId, m)) ? null : branch;
                case OfficialF1Limit.ActiveSameDefinition:
                    return m.Statuses.HasTimedAttackBuff(effect.EffectId) || m.Statuses.HasTimedDefenseBuff(effect.EffectId) ? null : branch;
                default:
                    return branch;
            }
        }

        private static string LedgerKey(string effectId, RuntimeMonster m) => effectId + "@" + m.EntityId.Value.Sequence;

        internal static void Resolve(BattleContext ctx, CardPlay play, OfficialF1Effect effect, BattleEntityId? expected)
        {
            var m = play.Target as RuntimeMonster;
            if (!Equals(expected, m?.EntityId) || !OfficialCardRuntime.IsLivingFieldAlly(ctx, m))
            {
                ctx.RecordInvalidTarget(effect.EffectId, play.Target, expectedTargetId: expected);
                return;
            }
            var branch = SelectBranch(ctx, m, effect, play.Element);
            if (branch == null)
            {
                ctx.RecordCompositeSkip(effect.EffectId, play.Card, "BranchIneligible");
                return;
            }
            if (branch.Limit == OfficialF1Limit.OncePerEntity) m.OfficialOncePerEntity.Add(LedgerKey(effect.EffectId, m));
            foreach (var step in branch.Steps)
            {
                if (!OfficialCardRuntime.IsLivingFieldAlly(ctx, m))
                {
                    ctx.RecordInvalidTarget(effect.EffectId, m, expectedTargetId: expected);
                    return;
                }
                switch (step.Op)
                {
                    case "AllyAtkAdd":
                        if (step.Duration == OfficialF1Duration.EntityOrBattleEnd) ctx.TryModifyAttack(m, step.Amount);
                        else ctx.TryApplyTimedAttackBuff(m, effect.EffectId, step.Amount, Rounds(step.Duration));
                        break;
                    case "DefAdd":
                        if (step.Duration == OfficialF1Duration.EntityOrBattleEnd)
                        {
                            m.Defense.AdditiveModifier += step.Amount;
                            m.MeasurementContext?.NotifyStateChange(m, BattleStateChangeKind.PermanentDefenseGained, null, 0, step.Amount, effect.EffectId);
                        }
                        else ctx.TryApplyTimedDefenseBuff(m, effect.EffectId, step.Amount, Rounds(step.Duration));
                        break;
                    case "MaxHpAdd":
                        // 현재 HP는 보존한다 (`RD-18` §6.1, `RD-15` 성장의 씨앗).
                        m.MaxHP.AdditiveModifier += step.Amount;
                        break;
                    case "Shield":
                        m.Statuses.Apply(StatusType.Shield, step.Amount, ctx);
                        break;
                    case "Heal":
                        ctx.Heal(m, step.Amount, CardEffects.HealSrc(play));
                        break;
                    case "ActivateEvolution":
                        new EvolutionActivationAction { Target = m, ExpectedEntityId = m.EntityId, SourceCard = play.Card }.Execute(ctx);
                        break;
                    case "GrantDeathTrait":
                        OfficialCardRuntime.GrantDeathTrait(ctx, m, effect.EffectId, step.FollowUpDamage);
                        break;
                }
            }
        }

        /// <summary>`RoundEnd`는 부여 라운드 단계 9, `NextRoundEnd`는 다음 라운드 단계 9 종료 (기간형 버프 라운드 수).</summary>
        private static int Rounds(OfficialF1Duration duration) =>
            duration == OfficialF1Duration.NextRoundEnd ? OfficialCompositeRuntime.NextRoundEndRounds : 1;
    }
}
