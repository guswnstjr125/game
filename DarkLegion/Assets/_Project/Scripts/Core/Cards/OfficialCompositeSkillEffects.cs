using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>IMP-089 공식 복합 스킬 효과 패밀리 (`RD-18` §6.2·6.4·6.6·6.8·6.10, §6.17 배정 30종).</summary>
    public enum OfficialSkillFamily
    {
        /// <summary>`EFF.BEA.GK08` 전용 F7 예외: 루트 한도 없음, IMP-082 F7 회수 경로 재사용.</summary>
        F7NoRootLimit,
        /// <summary>사전 선택 2단계 순차 효과 (`PreSelectedSequence`).</summary>
        F11,
        /// <summary>공개 버린 더미의 융합 재료 몬스터 카드 1장 회수 (`SelectedDiscardFusionMaterial`).</summary>
        F12,
        /// <summary>뽑을 더미 위 최대 N장 중 첫 융합 재료 1장 이동 (`DrawPileTop`).</summary>
        F13,
        /// <summary>활성 미완료 아군 진행도 +1 (`SelectedActiveIncompleteAlly`).</summary>
        F16Progress,
        /// <summary>진화 경험 아군 ATK (`SelectedEvolvedAlly`).</summary>
        F16Awaken,
        /// <summary>살아 있는 진화 경험 아군이 있을 때 지정 적 피해 (`SelectedEnemy`).</summary>
        F16Claw,
        /// <summary>이번 라운드 첫 유효 아군 진화 시 드로우 (`RoundAllyEvolution`).</summary>
        F17,
        /// <summary>서로 다른 회복 가능 아군 1~2기 회복 (`SelectedHealableAllies`).</summary>
        F19,
        /// <summary>부활 후보 1장 부활 (`SelectedReviveCandidate`).</summary>
        F20,
        /// <summary>버린 더미의 공용 비몬스터 스킬 1장 회수 (`SelectedDiscardCommonSkill`).</summary>
        F22
    }

    internal enum OfficialSkillOp { Damage, ApplyStatus, RemoveStatus, Shield, Draw, Heal, AllyAtkAdd, MaxHpAdd, Discard, MoveToHand, AdvanceEvolutionProgress, Revive }

    internal enum OfficialSkillTarget { None, SelectedEnemy, SelectedAlly, SelectedEvolvableAlly, SelectedHealableAlly, Player, RemainingEnemyMonsters, SelectedHandCard }

    internal enum OfficialSkillAfter { None, Killed, Survived, Healed }

    internal enum OfficialSkillPrecondition { None, SelectedAllyHasStatus, LivingAllyFusionResult, LivingEvolvedAlly }

    internal enum OfficialSkillLimit { None, OncePerEntity, ActiveSameDefinition, OncePerStage, OncePerRoundRegistrationAndTrigger }

    internal enum OfficialReviveFilter { None, EligibleOriginal, OriginalCostAtMost, HasOwnOnReviveTrait }

    internal sealed class OfficialSkillStep
    {
        public OfficialSkillOp Op;
        public OfficialSkillTarget To;
        public int Amount;
        public StatusType? Status;
        /// <summary>`RemoveStatus` 최대 제거량 (0이면 상한 없음).</summary>
        public int MaxAmount;
        /// <summary>`RemoveStatus` 전량 제거.</summary>
        public bool All;
        /// <summary>`Shield` 1단계 실제 제거량당 Shield (0이면 고정 `Amount`).</summary>
        public int AmountPerRemoved;
        public OfficialSkillAfter After;
        /// <summary>`AllyAtkAdd` 수명이 `NextRoundEnd`인지 (아니면 `EntityOrBattleEnd`).</summary>
        public bool NextRoundEnd;
        public string CardFilter;
        public int Depth;
        public OfficialReviveFilter ReviveFilter;
        public int MaxCost;
        /// <summary>부활 성공 결과에 줄 Shield (`onRevived`, 0이면 없음).</summary>
        public int OnRevivedShield;
    }

    /// <summary>
    /// IMP-089 공식 복합 스킬 효과 정의. 배정 30종의 승인 형태만 읽고, 다른 형태·필드·효과 ID는 예외로 거부한다 (실행 전 fail-closed, 레거시 대체 없음).
    /// </summary>
    public sealed class OfficialSkillEffect
    {
        public string EffectId { get; }
        public OfficialSkillFamily Family { get; }
        internal IReadOnlyList<OfficialSkillStep> Steps { get; private set; }
        internal OfficialSkillPrecondition Precondition { get; private set; }
        internal OfficialSkillLimit Limit { get; private set; }
        internal int MinTargets { get; private set; }
        internal int MaxTargets { get; private set; }
        /// <summary>`EFF.BEA.GK08`의 IMP-082 F7 회수 정의 (루트 한도 없음).</summary>
        internal OfficialCompositeEffect Recall { get; private set; }

        /// <summary>회복 단계가 있는지 (`ClassAbility.CombatHeal` 요구).</summary>
        public bool UsesHeal => Steps.Any(s => s.Op == OfficialSkillOp.Heal);

        /// <summary>적 지정 단계와 아군 지정 단계를 모두 쓰는 사전 2대상 형태 (적 = <see cref="CardPlay.Target"/>, 아군 = <see cref="CardPlay.SelectedAttackerOrAlly"/>).</summary>
        internal bool NeedsSecondaryAlly => Family == OfficialSkillFamily.F11 && Steps.Any(s => s.To == OfficialSkillTarget.SelectedEnemy) && AllyStepTarget != OfficialSkillTarget.None;

        /// <summary>F11 아군 단계의 대상 범위 (없으면 None). 한 효과 안에서는 하나로 고정된다.</summary>
        internal OfficialSkillTarget AllyStepTarget =>
            Steps.Select(s => s.To).FirstOrDefault(t => t == OfficialSkillTarget.SelectedAlly || t == OfficialSkillTarget.SelectedEvolvableAlly
                || t == OfficialSkillTarget.SelectedHealableAlly);

        private OfficialSkillEffect(string effectId, OfficialSkillFamily family)
        {
            EffectId = effectId;
            Family = family;
        }

        /// <summary>IMP-089 배정 효과 30종과 공식 패밀리 (`RD-18` §6.17 추적표). 이 표 밖의 ID는 받지 않는다.</summary>
        internal static readonly IReadOnlyDictionary<string, OfficialSkillFamily> Assigned =
            new ReadOnlyDictionary<string, OfficialSkillFamily>(new Dictionary<string, OfficialSkillFamily>(StringComparer.Ordinal)
            {
                ["EFF.BEA.SK02"] = OfficialSkillFamily.F11,
                ["EFF.BEA.SK08"] = OfficialSkillFamily.F11,
                ["EFF.BEA.GK01"] = OfficialSkillFamily.F16Progress,
                ["EFF.BEA.GK03"] = OfficialSkillFamily.F16Awaken,
                ["EFF.BEA.GK04"] = OfficialSkillFamily.F17,
                ["EFF.BEA.GK06"] = OfficialSkillFamily.F16Claw,
                ["EFF.BEA.GK07"] = OfficialSkillFamily.F11,
                ["EFF.BEA.GK08"] = OfficialSkillFamily.F7NoRootLimit,
                ["EFF.COM.G13"] = OfficialSkillFamily.F11,
                ["EFF.COM.G15"] = OfficialSkillFamily.F11,
                ["EFF.COM.G22"] = OfficialSkillFamily.F11,
                ["EFF.COM.G23"] = OfficialSkillFamily.F22,
                ["EFF.ELE.SK03"] = OfficialSkillFamily.F11,
                ["EFF.ELE.SK04"] = OfficialSkillFamily.F11,
                ["EFF.ELE.SK05"] = OfficialSkillFamily.F11,
                ["EFF.ELE.SK07"] = OfficialSkillFamily.F11,
                ["EFF.ELE.SK08"] = OfficialSkillFamily.F11,
                ["EFF.ELE.GK05"] = OfficialSkillFamily.F12,
                ["EFF.ELE.GK06"] = OfficialSkillFamily.F13,
                ["EFF.ELE.GK08"] = OfficialSkillFamily.F11,
                ["EFF.HOL.SK02"] = OfficialSkillFamily.F11,
                ["EFF.HOL.SK06"] = OfficialSkillFamily.F11,
                ["EFF.HOL.SK07"] = OfficialSkillFamily.F11,
                ["EFF.HOL.HK01"] = OfficialSkillFamily.F11,
                ["EFF.HOL.HK03"] = OfficialSkillFamily.F19,
                ["EFF.HOL.HK04"] = OfficialSkillFamily.F11,
                ["EFF.HOL.RK01"] = OfficialSkillFamily.F20,
                ["EFF.HOL.RK02"] = OfficialSkillFamily.F20,
                ["EFF.HOL.RK03"] = OfficialSkillFamily.F20,
                ["EFF.HOL.RK04"] = OfficialSkillFamily.F20,
            });

        /// <summary>`G22` 손패 버리기 형태 전용 효과 (`RD-18` §6.10 FIX-08).</summary>
        private const string DiscardSequenceEffectId = "EFF.COM.G22";

        private static readonly HashSet<string> RootFields = new HashSet<string>(StringComparer.Ordinal) { "id", "displayName", "kind", "branches" };

        public static OfficialSkillEffect FromRow(DataRow effect, Func<string, string, DataRow> lookup)
        {
            const string t = SchemaTableNames.EffectDef;
            if (effect == null) throw new OfficialCombatDataException(t, "", "id", "EffectDef 행이 없습니다");
            if (lookup == null) throw new ArgumentNullException(nameof(lookup));
            string id = effect.Str("id");
            if (id == null || !Assigned.TryGetValue(id, out var expected)) throw Fail(id ?? "", "id", "IMP-089 배정 효과가 아닙니다");
            if (effect.Str("kind") != "Composite") throw Fail(id, "kind", "Composite가 아닙니다");
            foreach (string column in effect.Columns)
                if (effect.Has(column) && !RootFields.Contains(column)) throw Fail(id, column, "루트 허용 필드(id·displayName·kind·branches) 밖입니다");
            var branches = OfficialRows.List(effect, "branches")?.Select(OfficialRows.Map).ToList();
            if (branches == null || branches.Count != 1 || branches[0] == null) throw Fail(id, "branches", "분기는 정확히 1개입니다");
            var branch = branches[0];
            var family = FamilyOf(id, OfficialRows.Text(branch, "target"));
            if (family != expected) throw Fail(id, "branches", $"공식 패밀리 {expected}와 다른 형태입니다: {family}");
            var result = new OfficialSkillEffect(id, family);
            CheckKeys(id, branch, BranchKeys(family), "분기");
            var when = OfficialRows.Map(OfficialRows.Value(branch, "when")) ?? throw Fail(id, "branches", "when 객체가 필요합니다");
            var stepMaps = OfficialRows.Value(branch, "steps") is IReadOnlyList<object> list ? list.Select(OfficialRows.Map).ToList() : null;
            if (stepMaps == null || stepMaps.Count == 0 || stepMaps.Any(s => s == null)) throw Fail(id, "branches", "steps 배열이 필요합니다");
            switch (family)
            {
                case OfficialSkillFamily.F11: ReadF11(result, branch, when, stepMaps, lookup); break;
                default: ReadSingle(result, branch, when, stepMaps); break;
            }
            return result;
        }

        private static OfficialSkillFamily FamilyOf(string id, string target)
        {
            switch (target)
            {
                case "PreSelectedSequence": return OfficialSkillFamily.F11;
                case "SelectedDiscardCard": return OfficialSkillFamily.F7NoRootLimit;
                case "SelectedDiscardFusionMaterial": return OfficialSkillFamily.F12;
                case "DrawPileTop": return OfficialSkillFamily.F13;
                case "SelectedActiveIncompleteAlly": return OfficialSkillFamily.F16Progress;
                case "SelectedEvolvedAlly": return OfficialSkillFamily.F16Awaken;
                case "SelectedEnemy": return OfficialSkillFamily.F16Claw;
                case "RoundAllyEvolution": return OfficialSkillFamily.F17;
                case "SelectedHealableAllies": return OfficialSkillFamily.F19;
                case "SelectedReviveCandidate": return OfficialSkillFamily.F20;
                case "SelectedDiscardCommonSkill": return OfficialSkillFamily.F22;
                default: throw Fail(id, "branches", $"IMP-089 실행 패밀리가 아닙니다: {target}");
            }
        }

        private static string[] BranchKeys(OfficialSkillFamily family)
        {
            switch (family)
            {
                case OfficialSkillFamily.F11:
                case OfficialSkillFamily.F16Progress:
                case OfficialSkillFamily.F16Awaken:
                    return new[] { "target", "when", "steps", "limit" };
                case OfficialSkillFamily.F17: return new[] { "target", "when", "steps", "limit", "expireAt" };
                case OfficialSkillFamily.F19: return new[] { "target", "when", "steps", "minTargets", "maxTargets" };
                default: return new[] { "target", "when", "steps" };
            }
        }

        private static void ReadF11(OfficialSkillEffect e, IReadOnlyDictionary<string, object> branch, IReadOnlyDictionary<string, object> when,
            List<IReadOnlyDictionary<string, object>> stepMaps, Func<string, string, DataRow> lookup)
        {
            string id = e.EffectId;
            CheckKeys(id, when, new[] { "precondition" }, "when");
            if (stepMaps.Count != 2) throw Fail(id, "branches", "F11은 2단계입니다");
            var steps = stepMaps.Select((m, i) => ReadF11Step(id, m, i, lookup)).ToList();
            e.Steps = steps.AsReadOnly();
            e.Precondition = ParsePrecondition(id, OfficialRows.Text(when, "precondition"));
            e.Limit = ParseLimit(id, OfficialRows.Text(branch, "limit"));
            var first = steps[0];
            var second = steps[1];
            switch (second.After)
            {
                case OfficialSkillAfter.Killed:
                    if (first.Op != OfficialSkillOp.Damage || first.To != OfficialSkillTarget.SelectedEnemy
                        || second.Op != OfficialSkillOp.Damage || second.To != OfficialSkillTarget.RemainingEnemyMonsters)
                        throw Fail(id, "branches", "after: Killed는 지정 적 피해 → 남은 적 몬스터 피해 형태만 허용합니다");
                    break;
                case OfficialSkillAfter.Survived:
                    if (first.Op != OfficialSkillOp.Damage || first.To != OfficialSkillTarget.SelectedEnemy
                        || second.Op != OfficialSkillOp.ApplyStatus || second.To != OfficialSkillTarget.SelectedEnemy)
                        throw Fail(id, "branches", "after: Survived는 지정 적 피해 → 같은 적 상태 부여 형태만 허용합니다");
                    break;
                case OfficialSkillAfter.Healed:
                    if (first.Op != OfficialSkillOp.Heal)
                        throw Fail(id, "branches", "after: Healed는 회복 선행 형태만 허용합니다");
                    break;
            }
            if (second.To == OfficialSkillTarget.RemainingEnemyMonsters && second.After != OfficialSkillAfter.Killed)
                throw Fail(id, "branches", "남은 적 몬스터 피해는 after: Killed에서만 씁니다");
            if (second.AmountPerRemoved > 0 && !(first.Op == OfficialSkillOp.RemoveStatus && first.MaxAmount > 0))
                throw Fail(id, "branches", "amountPerRemoved는 상한 있는 상태 제거 뒤에만 씁니다");
            var allyTargets = steps.Select(s => s.To).Where(t => t == OfficialSkillTarget.SelectedAlly || t == OfficialSkillTarget.SelectedEvolvableAlly
                || t == OfficialSkillTarget.SelectedHealableAlly).Distinct().ToList();
            if (allyTargets.Count > 1) throw Fail(id, "branches", "한 효과의 아군 단계 대상은 하나입니다");
            bool discard = steps.Any(s => s.Op == OfficialSkillOp.Discard);
            if (discard != (id == DiscardSequenceEffectId)) throw Fail(id, "branches", "손패 버리기 형태는 EFF.COM.G22 전용입니다");
            if (discard && (first.Op != OfficialSkillOp.Discard || second.Op != OfficialSkillOp.Draw)) throw Fail(id, "branches", "G22는 Discard → Draw입니다");
            switch (e.Limit)
            {
                case OfficialSkillLimit.None:
                    if (steps.Any(s => s.Op == OfficialSkillOp.MaxHpAdd || s.Op == OfficialSkillOp.AllyAtkAdd))
                        throw Fail(id, "limit", "MaxHpAdd·AllyAtkAdd 단계는 한도가 필요합니다");
                    break;
                case OfficialSkillLimit.OncePerEntity:
                    if (first.Op != OfficialSkillOp.MaxHpAdd) throw Fail(id, "limit", "F11 OncePerEntity는 MaxHpAdd 선행 형태만 허용합니다");
                    break;
                case OfficialSkillLimit.ActiveSameDefinition:
                    if (first.Op != OfficialSkillOp.AllyAtkAdd || !first.NextRoundEnd)
                        throw Fail(id, "limit", "ActiveSameDefinition은 AllyAtkAdd NextRoundEnd 선행 형태만 허용합니다");
                    break;
                default:
                    throw Fail(id, "limit", "F11 한도가 아닙니다");
            }
            if (steps.Any(s => s.Op == OfficialSkillOp.MaxHpAdd) && e.Limit != OfficialSkillLimit.OncePerEntity)
                throw Fail(id, "limit", "MaxHpAdd는 OncePerEntity가 필요합니다");
            switch (e.Precondition)
            {
                case OfficialSkillPrecondition.None: break;
                case OfficialSkillPrecondition.SelectedAllyHasStatus:
                    if (first.Op != OfficialSkillOp.RemoveStatus || first.To != OfficialSkillTarget.SelectedAlly || !first.All)
                        throw Fail(id, "when", "SelectedAllyHasStatus는 지정 아군 상태 전량 제거 선행 형태만 허용합니다");
                    break;
                case OfficialSkillPrecondition.LivingAllyFusionResult:
                    if (first.Op != OfficialSkillOp.Damage || first.To != OfficialSkillTarget.SelectedEnemy)
                        throw Fail(id, "when", "LivingAllyFusionResult는 지정 적 피해 선행 형태만 허용합니다");
                    break;
                default:
                    throw Fail(id, "when", "F11 전제 조건이 아닙니다");
            }
        }

        private static OfficialSkillStep ReadF11Step(string id, IReadOnlyDictionary<string, object> m, int index, Func<string, string, DataRow> lookup)
        {
            var step = new OfficialSkillStep { Op = ParseOp(id, OfficialRows.Text(m, "op")) };
            step.To = ParseTarget(id, OfficialRows.Text(m, "to"));
            string after = OfficialRows.Text(m, "after");
            if (after != null && index == 0) throw Fail(id, "branches", "after는 2단계에만 씁니다");
            step.After = after == null ? OfficialSkillAfter.None : ParseAfter(id, after);
            switch (step.Op)
            {
                case OfficialSkillOp.Damage:
                    CheckKeys(id, m, new[] { "op", "to", "amount", "mode", "after" }, "Damage");
                    RequireTarget(id, step, OfficialSkillTarget.SelectedEnemy, OfficialSkillTarget.RemainingEnemyMonsters);
                    RequireMode(id, m);
                    step.Amount = OfficialRows.PositiveInt(m, id, "amount");
                    break;
                case OfficialSkillOp.ApplyStatus:
                    CheckKeys(id, m, new[] { "op", "to", "statusId", "amount", "after" }, "ApplyStatus");
                    RequireTarget(id, step, OfficialSkillTarget.SelectedEnemy, OfficialSkillTarget.SelectedAlly);
                    step.Status = OfficialRows.Status(lookup, OfficialRows.Text(m, "statusId"));
                    step.Amount = OfficialRows.PositiveInt(m, id, "amount");
                    break;
                case OfficialSkillOp.RemoveStatus:
                    CheckKeys(id, m, new[] { "op", "to", "statusId", "maxAmount", "all" }, "RemoveStatus");
                    RequireTarget(id, step, OfficialSkillTarget.SelectedEnemy, OfficialSkillTarget.SelectedAlly);
                    step.Status = OfficialRows.Status(lookup, OfficialRows.Text(m, "statusId"));
                    bool all = OfficialRows.Value(m, "all") is bool b && b;
                    bool hasMax = OfficialRows.Value(m, "maxAmount") != null;
                    if (all == hasMax || (OfficialRows.Value(m, "all") != null && !all)) throw Fail(id, "branches", "RemoveStatus는 maxAmount·all: true 중 정확히 하나");
                    step.All = all;
                    if (hasMax)
                    {
                        step.MaxAmount = OfficialRows.PositiveInt(m, id, "maxAmount");
                        if (step.Status != StatusType.Burn) throw Fail(id, "branches", "상한 있는 상태 제거는 Burn만 지원합니다");
                    }
                    break;
                case OfficialSkillOp.Shield:
                    CheckKeys(id, m, new[] { "op", "to", "amount", "amountPerRemoved", "after" }, "Shield");
                    RequireTarget(id, step, OfficialSkillTarget.SelectedAlly, OfficialSkillTarget.SelectedEvolvableAlly, OfficialSkillTarget.SelectedHealableAlly);
                    bool perRemoved = OfficialRows.Value(m, "amountPerRemoved") != null;
                    if (perRemoved == (OfficialRows.Value(m, "amount") != null)) throw Fail(id, "branches", "Shield는 amount·amountPerRemoved 중 정확히 하나");
                    if (perRemoved) step.AmountPerRemoved = OfficialRows.PositiveInt(m, id, "amountPerRemoved");
                    else step.Amount = OfficialRows.PositiveInt(m, id, "amount");
                    break;
                case OfficialSkillOp.Draw:
                    CheckKeys(id, m, new[] { "op", "to", "amount", "after" }, "Draw");
                    RequireTarget(id, step, OfficialSkillTarget.Player);
                    step.Amount = OfficialRows.PositiveInt(m, id, "amount");
                    break;
                case OfficialSkillOp.Heal:
                    CheckKeys(id, m, new[] { "op", "to", "amount" }, "Heal");
                    RequireTarget(id, step, OfficialSkillTarget.SelectedHealableAlly);
                    step.Amount = OfficialRows.PositiveInt(m, id, "amount");
                    break;
                case OfficialSkillOp.AllyAtkAdd:
                    CheckKeys(id, m, new[] { "op", "to", "amount", "duration" }, "AllyAtkAdd");
                    RequireTarget(id, step, OfficialSkillTarget.SelectedAlly);
                    if (OfficialRows.Text(m, "duration") != "NextRoundEnd") throw Fail(id, "branches", "F11 AllyAtkAdd는 NextRoundEnd만 허용합니다");
                    step.NextRoundEnd = true;
                    step.Amount = OfficialRows.PositiveInt(m, id, "amount");
                    break;
                case OfficialSkillOp.MaxHpAdd:
                    CheckKeys(id, m, new[] { "op", "to", "amount", "duration" }, "MaxHpAdd");
                    RequireTarget(id, step, OfficialSkillTarget.SelectedAlly, OfficialSkillTarget.SelectedEvolvableAlly);
                    if (OfficialRows.Text(m, "duration") != "EntityOrBattleEnd") throw Fail(id, "branches", "MaxHpAdd는 EntityOrBattleEnd만 허용합니다");
                    step.Amount = OfficialRows.PositiveInt(m, id, "amount");
                    break;
                case OfficialSkillOp.Discard:
                    CheckKeys(id, m, new[] { "op", "to", "cardFilter" }, "Discard");
                    RequireTarget(id, step, OfficialSkillTarget.SelectedHandCard);
                    step.CardFilter = RequireFilter(id, m, "CommonNonMonsterSkillCard");
                    break;
                default:
                    throw Fail(id, "branches", $"F11 단계가 아닙니다: {step.Op}");
            }
            if (step.After != OfficialSkillAfter.None && index != 1) throw Fail(id, "branches", "after는 2단계에만 씁니다");
            return step;
        }

        private static void ReadSingle(OfficialSkillEffect e, IReadOnlyDictionary<string, object> branch, IReadOnlyDictionary<string, object> when,
            List<IReadOnlyDictionary<string, object>> stepMaps)
        {
            string id = e.EffectId;
            if (stepMaps.Count != 1) throw Fail(id, "branches", "단계는 정확히 1개입니다");
            var m = stepMaps[0];
            var op = ParseOp(id, OfficialRows.Text(m, "op"));
            var step = new OfficialSkillStep { Op = op };
            string limit = OfficialRows.Text(branch, "limit");
            switch (e.Family)
            {
                case OfficialSkillFamily.F7NoRootLimit:
                    RequireEmptyWhen(id, when);
                    CheckKeys(id, m, new[] { "op", "cardFilter" }, "MoveToHand");
                    RequireOp(id, op, OfficialSkillOp.MoveToHand);
                    step.CardFilter = RequireFilter(id, m, "OriginalMonsterCard");
                    e.Recall = OfficialCompositeEffect.RecallWithoutRootLimit(id);
                    break;
                case OfficialSkillFamily.F12:
                    RequireEmptyWhen(id, when);
                    CheckKeys(id, m, new[] { "op", "cardFilter" }, "MoveToHand");
                    RequireOp(id, op, OfficialSkillOp.MoveToHand);
                    step.CardFilter = RequireFilter(id, m, "FusionMaterialMonsterCard");
                    break;
                case OfficialSkillFamily.F13:
                    RequireEmptyWhen(id, when);
                    CheckKeys(id, m, new[] { "op", "cardFilter", "depth" }, "MoveToHand");
                    RequireOp(id, op, OfficialSkillOp.MoveToHand);
                    step.CardFilter = RequireFilter(id, m, "FusionMaterialMonsterCard");
                    step.Depth = OfficialRows.PositiveInt(m, id, "depth");
                    break;
                case OfficialSkillFamily.F16Progress:
                    RequireEmptyWhen(id, when);
                    CheckKeys(id, m, new[] { "op", "amount" }, "AdvanceEvolutionProgress");
                    RequireOp(id, op, OfficialSkillOp.AdvanceEvolutionProgress);
                    step.Amount = OfficialRows.PositiveInt(m, id, "amount");
                    if (step.Amount != 1) throw Fail(id, "branches", "AdvanceEvolutionProgress amount는 1 고정입니다");
                    if (limit != "OncePerStage") throw Fail(id, "limit", "F16 진행도는 OncePerStage가 필요합니다");
                    e.Limit = OfficialSkillLimit.OncePerStage;
                    break;
                case OfficialSkillFamily.F16Awaken:
                    RequireEmptyWhen(id, when);
                    CheckKeys(id, m, new[] { "op", "amount", "duration" }, "AllyAtkAdd");
                    RequireOp(id, op, OfficialSkillOp.AllyAtkAdd);
                    if (OfficialRows.Text(m, "duration") != "EntityOrBattleEnd") throw Fail(id, "branches", "F16 AllyAtkAdd는 EntityOrBattleEnd만 허용합니다");
                    step.Amount = OfficialRows.PositiveInt(m, id, "amount");
                    if (limit != "OncePerEntity") throw Fail(id, "limit", "F16 각성은 OncePerEntity가 필요합니다");
                    e.Limit = OfficialSkillLimit.OncePerEntity;
                    break;
                case OfficialSkillFamily.F16Claw:
                    CheckKeys(id, when, new[] { "precondition" }, "when");
                    if (OfficialRows.Text(when, "precondition") != "LivingEvolvedAlly") throw Fail(id, "when", "F16 지정 적 피해는 LivingEvolvedAlly 전제가 필요합니다");
                    e.Precondition = OfficialSkillPrecondition.LivingEvolvedAlly;
                    CheckKeys(id, m, new[] { "op", "amount", "mode" }, "Damage");
                    RequireOp(id, op, OfficialSkillOp.Damage);
                    RequireMode(id, m);
                    step.To = OfficialSkillTarget.SelectedEnemy;
                    step.Amount = OfficialRows.PositiveInt(m, id, "amount");
                    break;
                case OfficialSkillFamily.F17:
                    CheckKeys(id, when, new[] { "trigger" }, "when");
                    if (OfficialRows.Text(when, "trigger") != "FirstValidAllyEvolution") throw Fail(id, "when", "F17 trigger는 FirstValidAllyEvolution입니다");
                    if (limit != "OncePerRoundRegistrationAndTrigger") throw Fail(id, "limit", "F17 한도는 OncePerRoundRegistrationAndTrigger입니다");
                    if (OfficialRows.Text(branch, "expireAt") != "AfterRoundEndEvolution") throw Fail(id, "expireAt", "F17 만료는 AfterRoundEndEvolution입니다");
                    e.Limit = OfficialSkillLimit.OncePerRoundRegistrationAndTrigger;
                    CheckKeys(id, m, new[] { "op", "to", "amount" }, "Draw");
                    RequireOp(id, op, OfficialSkillOp.Draw);
                    step.To = ParseTarget(id, OfficialRows.Text(m, "to"));
                    RequireTarget(id, step, OfficialSkillTarget.Player);
                    step.Amount = OfficialRows.PositiveInt(m, id, "amount");
                    break;
                case OfficialSkillFamily.F19:
                    RequireEmptyWhen(id, when);
                    CheckKeys(id, m, new[] { "op", "amount" }, "Heal");
                    RequireOp(id, op, OfficialSkillOp.Heal);
                    step.Amount = OfficialRows.PositiveInt(m, id, "amount");
                    e.MinTargets = OfficialRows.PositiveInt(branch, id, "minTargets");
                    e.MaxTargets = OfficialRows.PositiveInt(branch, id, "maxTargets");
                    if (e.MinTargets != 1 || e.MaxTargets != 2) throw Fail(id, "branches", "F19 대상 수는 1~2입니다");
                    break;
                case OfficialSkillFamily.F20:
                    RequireEmptyWhen(id, when);
                    CheckKeys(id, m, new[] { "op", "candidateFilter", "maxCost", "onRevived" }, "Revive");
                    RequireOp(id, op, OfficialSkillOp.Revive);
                    ReadRevive(id, m, step);
                    break;
                case OfficialSkillFamily.F22:
                    RequireEmptyWhen(id, when);
                    CheckKeys(id, m, new[] { "op", "cardFilter" }, "MoveToHand");
                    RequireOp(id, op, OfficialSkillOp.MoveToHand);
                    step.CardFilter = RequireFilter(id, m, "CommonNonMonsterSkillCard");
                    break;
            }
            if (limit != null && e.Limit == OfficialSkillLimit.None) throw Fail(id, "limit", "이 패밀리는 분기 한도를 받지 않습니다");
            e.Steps = new ReadOnlyCollection<OfficialSkillStep>(new[] { step });
        }

        private static void ReadRevive(string id, IReadOnlyDictionary<string, object> m, OfficialSkillStep step)
        {
            switch (OfficialRows.Text(m, "candidateFilter"))
            {
                case "EligibleOriginal": step.ReviveFilter = OfficialReviveFilter.EligibleOriginal; break;
                case "OriginalCostAtMost": step.ReviveFilter = OfficialReviveFilter.OriginalCostAtMost; break;
                case "HasOwnOnReviveTrait": step.ReviveFilter = OfficialReviveFilter.HasOwnOnReviveTrait; break;
                default: throw Fail(id, "branches", "Revive candidateFilter가 아닙니다");
            }
            bool hasMax = OfficialRows.Value(m, "maxCost") != null;
            if (hasMax != (step.ReviveFilter == OfficialReviveFilter.OriginalCostAtMost)) throw Fail(id, "branches", "maxCost는 OriginalCostAtMost 전용입니다");
            if (hasMax) step.MaxCost = OfficialRows.PositiveInt(m, id, "maxCost");
            var onRevived = OfficialRows.Value(m, "onRevived");
            if (onRevived == null) return;
            var list = onRevived as IReadOnlyList<object>;
            var follow = list != null && list.Count == 1 ? OfficialRows.Map(list[0]) : null;
            if (follow == null) throw Fail(id, "branches", "onRevived는 단계 1개입니다");
            CheckKeys(id, follow, new[] { "op", "amount" }, "onRevived");
            if (OfficialRows.Text(follow, "op") != "Shield") throw Fail(id, "branches", "onRevived는 Shield만 허용합니다");
            step.OnRevivedShield = OfficialRows.PositiveInt(follow, id, "amount");
        }

        private static void CheckKeys(string id, IReadOnlyDictionary<string, object> map, string[] allowed, string where)
        {
            foreach (string key in map.Keys)
                if (Array.IndexOf(allowed, key) < 0) throw Fail(id, "branches", $"{where}에 없는 필드입니다: {key}");
        }

        private static void RequireEmptyWhen(string id, IReadOnlyDictionary<string, object> when)
        {
            if (when.Count != 0) throw Fail(id, "when", "when은 비어 있어야 합니다");
        }

        private static void RequireOp(string id, OfficialSkillOp op, OfficialSkillOp expected)
        {
            if (op != expected) throw Fail(id, "branches", $"단계는 {expected}입니다");
        }

        private static void RequireTarget(string id, OfficialSkillStep step, params OfficialSkillTarget[] allowed)
        {
            if (Array.IndexOf(allowed, step.To) < 0) throw Fail(id, "branches", $"{step.Op} 대상이 아닙니다: {step.To}");
        }

        private static void RequireMode(string id, IReadOnlyDictionary<string, object> m)
        {
            if (OfficialRows.Text(m, "mode") != "SkillDamageFormula") throw Fail(id, "branches", "Damage mode는 SkillDamageFormula입니다");
        }

        private static string RequireFilter(string id, IReadOnlyDictionary<string, object> m, string expected)
        {
            string filter = OfficialRows.Text(m, "cardFilter");
            return filter == expected ? filter : throw Fail(id, "branches", $"cardFilter는 {expected}입니다");
        }

        private static OfficialSkillOp ParseOp(string id, string text) =>
            text != null && Enum.TryParse(text, false, out OfficialSkillOp op) && Enum.IsDefined(typeof(OfficialSkillOp), op)
                ? op : throw Fail(id, "branches", $"IMP-089 단계가 아닙니다: {text}");

        private static OfficialSkillTarget ParseTarget(string id, string text) =>
            text != null && text != nameof(OfficialSkillTarget.None) && Enum.TryParse(text, false, out OfficialSkillTarget t) && Enum.IsDefined(typeof(OfficialSkillTarget), t)
                ? t : throw Fail(id, "branches", $"단계 대상이 아닙니다: {text}");

        private static OfficialSkillAfter ParseAfter(string id, string text) =>
            text != nameof(OfficialSkillAfter.None) && Enum.TryParse(text, false, out OfficialSkillAfter a) && Enum.IsDefined(typeof(OfficialSkillAfter), a)
                ? a : throw Fail(id, "branches", $"after 조건이 아닙니다: {text}");

        private static OfficialSkillPrecondition ParsePrecondition(string id, string text)
        {
            if (text == null) return OfficialSkillPrecondition.None;
            if (text == "SelectedAllyHasStatus") return OfficialSkillPrecondition.SelectedAllyHasStatus;
            if (text == "LivingAllyFusionResult") return OfficialSkillPrecondition.LivingAllyFusionResult;
            throw Fail(id, "when", $"F11 전제 조건이 아닙니다: {text}");
        }

        private static OfficialSkillLimit ParseLimit(string id, string text)
        {
            if (text == null) return OfficialSkillLimit.None;
            if (text == "OncePerEntity") return OfficialSkillLimit.OncePerEntity;
            if (text == "ActiveSameDefinition") return OfficialSkillLimit.ActiveSameDefinition;
            throw Fail(id, "limit", $"F11 한도가 아닙니다: {text}");
        }

        internal static OfficialCombatDataException Fail(string id, string field, string reason) =>
            new OfficialCombatDataException(SchemaTableNames.EffectDef, id, field, reason);
    }

    /// <summary>
    /// IMP-089 공식 복합 스킬 효과 패밀리 (<see cref="IOfficialCardEffectFamily"/> 구현, RT89-01~06). IMP-044가 공식 카드 경계
    /// (<see cref="OfficialCards.CreateCardDefinition"/>)에 확장으로 넘긴다. 배정 30종만 받으며 다른 효과는 받지 않는다.
    /// </summary>
    public sealed class OfficialCompositeSkillFamily : IOfficialCardEffectFamily
    {
        public const string Work = "IMP-089";

        private readonly Func<string, IReadOnlyList<string>> _monsterTraitEffectIds;

        /// <param name="monsterTraitEffectIds">
        /// 최소 훅 (`EFF.HOL.RK04` 후보 필터): 몬스터 카드 정의 ID → 그 몬스터의 공식 특성 효과 ID. IMP-044가 공식 `AllyMonsterDef`에서 채운다.
        /// null이면 자기 OnRevive 특성을 확인할 수 없으므로 RK04 후보가 없다 (fail-closed).
        /// </param>
        public OfficialCompositeSkillFamily(Func<string, IReadOnlyList<string>> monsterTraitEffectIds = null)
        {
            _monsterTraitEffectIds = monsterTraitEffectIds;
        }

        /// <summary>배정 효과 ID 30종 (`RD-18` §6.17).</summary>
        public static IReadOnlyCollection<string> AssignedEffectIds => OfficialSkillEffect.Assigned.Keys.ToList().AsReadOnly();

        public string WorkId => Work;

        public bool Accepts(DataRow effect) =>
            effect != null && effect.Str("kind") == "Composite" && effect.Str("id") is string id && OfficialSkillEffect.Assigned.ContainsKey(id);

        public CardHandler CreateHandler(DataRow card, IReadOnlyList<string> effectIds, Func<string, string, DataRow> lookup)
        {
            const string t = SchemaTableNames.CardDef;
            if (card == null) throw new OfficialCombatDataException(t, "", "id", "CardDef 행이 없습니다");
            if (lookup == null) throw new ArgumentNullException(nameof(lookup));
            string cardId = card.Str("id");
            if (card.Str("kind") != "Skill") throw new OfficialCombatDataException(t, cardId, "kind", "IMP-089 효과는 스킬 카드만 씁니다");
            if (effectIds == null || effectIds.Count != 1 || effectIds[0] == OfficialCompositeCards.SacrificeHandlerId)
                throw new OfficialCombatDataException(t, cardId, "effectIds", "IMP-089 효과는 스킬 카드 effectId 단독 참조만 허용합니다");
            var row = lookup(SchemaTableNames.EffectDef, effectIds[0])
                ?? throw new OfficialCombatDataException(t, cardId, "effectId", $"EffectDef가 없습니다: {effectIds[0]}");
            var effect = OfficialSkillEffect.FromRow(row, lookup);
            bool exhaust = card.TryGetRaw("exhaust", out object raw) && raw is bool b && b;
            if (RequiresExhaust(effect.Family) && !exhaust)
                throw new OfficialCombatDataException(t, cardId, "exhaust", $"{effect.EffectId} 카드는 exhaust: true가 필요합니다");
            Func<string, bool> hasOwnOnReviveTrait = null;
            if (_monsterTraitEffectIds != null)
            {
                var traits = _monsterTraitEffectIds;
                hasOwnOnReviveTrait = definitionId => (traits(definitionId) ?? Array.Empty<string>())
                    .Any(eid => IsOwnReviveTrigger(lookup(SchemaTableNames.EffectDef, eid)));
            }
            return OfficialSkillRuntime.CreateHandler(effect, hasOwnOnReviveTrait);
        }

        private static bool RequiresExhaust(OfficialSkillFamily family) =>
            family == OfficialSkillFamily.F7NoRootLimit || family == OfficialSkillFamily.F12 || family == OfficialSkillFamily.F13
            || family == OfficialSkillFamily.F16Progress || family == OfficialSkillFamily.F20 || family == OfficialSkillFamily.F22;

        /// <summary>자기 부활 반응 특성 (`OnSelfRevived`·`OnSummonOrSelfRevived`). 다른 아군 부활 지원(`OtherAllyRevived`)은 아니다 (`RD-15` 잃은 이름의 성가).</summary>
        private static bool IsOwnReviveTrigger(DataRow effect)
        {
            string trigger = effect == null ? null : OfficialRows.OptionalString(effect, "triggerEvent");
            return trigger == "OnSelfRevived" || trigger == "OnSummonOrSelfRevived";
        }
    }

    /// <summary>F17 이번 라운드 등록 1건 (`OncePerRoundRegistrationAndTrigger`).</summary>
    internal sealed class OfficialRoundEvolutionRegistration
    {
        public string EffectId;
        public int Round;
        public int DrawAmount;
        public bool Triggered;
        public TriggerSubscription Subscription;
    }

    /// <summary>
    /// IMP-089 사전 검증과 해결. 모든 실행은 기존 큐·피해·상태·드로우·회복·부활·진화·카드 이동 경로를 쓴다.
    /// 사전 검증 거부는 상태·난수·사건·비용 변화 0이다 (`RD-07`). 단계마다 대상을 다시 확인하고, 무효면 그 단계만 건너뛰며 다른 대상으로 바꾸지 않는다.
    /// </summary>
    public static class OfficialSkillRuntime
    {
        internal static CardHandler CreateHandler(OfficialSkillEffect effect, Func<string, bool> hasOwnOnReviveTrait)
        {
            var handler = new CardHandler
            {
                Target = TargetRule(effect),
                Validate = (c, p) => Validate(c, p, effect, hasOwnOnReviveTrait),
                Enqueue = (c, p) => Enqueue(c, p, effect)
            };
            switch (effect.Family)
            {
                case OfficialSkillFamily.F7NoRootLimit:
                    handler.Pick = CardPick.DiscardOriginalMonster;
                    break;
                case OfficialSkillFamily.F16Progress:
                    handler.RequiredClassAbility = ClassAbility.Evolution;
                    break;
                case OfficialSkillFamily.F20:
                    handler.RequiredClassAbility = ClassAbility.Revive;
                    handler.ReviveMax = 1;
                    break;
            }
            handler.TakesSecondAlly = effect.NeedsSecondaryAlly;
            handler.SecondAllyOptional = effect.Family == OfficialSkillFamily.F19;
            handler.SearchesDrawPile = effect.Family == OfficialSkillFamily.F13;
            if (effect.Family == OfficialSkillFamily.F12) handler.Pick = CardPick.DiscardFusionMaterial;
            else if (effect.Family == OfficialSkillFamily.F22) handler.Pick = CardPick.DiscardCommonSkill;
            else if (effect.Steps.Any(s => s.Op == OfficialSkillOp.Discard)) handler.Pick = CardPick.HandCommonSkill;
            if (effect.UsesHeal)
            {
                handler.RequiredClassAbility = ClassAbility.CombatHeal;
                handler.HealAmount = effect.Steps.First(s => s.Op == OfficialSkillOp.Heal).Amount;
            }
            return handler;
        }

        private static CardTarget TargetRule(OfficialSkillEffect effect)
        {
            switch (effect.Family)
            {
                case OfficialSkillFamily.F11:
                    if (effect.Steps.Any(s => s.To == OfficialSkillTarget.SelectedEnemy)) return CardTarget.SelectedEnemy;
                    return effect.AllyStepTarget != OfficialSkillTarget.None ? CardTarget.SelectedAlly : CardTarget.None;
                case OfficialSkillFamily.F16Progress:
                case OfficialSkillFamily.F16Awaken:
                case OfficialSkillFamily.F19:
                    return CardTarget.SelectedAlly;
                case OfficialSkillFamily.F16Claw:
                    return CardTarget.SelectedEnemy;
                default:
                    return CardTarget.None;
            }
        }

        // ---------- ① 사전 검증 (조회만) ----------

        internal static bool Validate(BattleContext ctx, CardPlay play, OfficialSkillEffect effect, Func<string, bool> hasOwnOnReviveTrait)
        {
            bool usesChosen = effect.Family == OfficialSkillFamily.F7NoRootLimit || effect.Family == OfficialSkillFamily.F12
                || effect.Family == OfficialSkillFamily.F22 || effect.Steps.Any(s => s.Op == OfficialSkillOp.Discard);
            if (!usesChosen && play.ChosenCard != null) return false;
            bool usesSecond = effect.NeedsSecondaryAlly || effect.Family == OfficialSkillFamily.F19;
            if (!usesSecond && play.SelectedAttackerOrAlly != null) return false;
            switch (effect.Family)
            {
                case OfficialSkillFamily.F11:
                    return CanSequence(ctx, play, effect);
                case OfficialSkillFamily.F7NoRootLimit:
                    return OfficialCompositeRuntime.IsRecallCandidate(ctx, play.ChosenCard);
                case OfficialSkillFamily.F12:
                    return IsFusionMaterialCandidate(ctx, play.ChosenCard);
                case OfficialSkillFamily.F13:
                    return ctx.Player.Deck.DrawPile.Count > 0;
                case OfficialSkillFamily.F16Progress:
                    return CanAdvance(ctx, play.Target as RuntimeMonster, effect);
                case OfficialSkillFamily.F16Awaken:
                    return CanAwaken(ctx, play.Target as RuntimeMonster, effect);
                case OfficialSkillFamily.F16Claw:
                    return HasLivingEvolvedAlly(ctx);
                case OfficialSkillFamily.F17:
                    return ctx.RoundEvolutionRegistration(effect.EffectId) == null;
                case OfficialSkillFamily.F19:
                {
                    var first = play.Target as RuntimeMonster;
                    var second = play.SelectedAttackerOrAlly;
                    if (!IsHealableAlly(ctx, first)) return false;
                    return second == null || (!ReferenceEquals(first, second) && IsHealableAlly(ctx, second));
                }
                case OfficialSkillFamily.F20:
                    return play.ReviveTargets != null && play.ReviveTargets.Count == 1
                        && IsReviveCandidate(ctx, play.ReviveTargets[0], effect.Steps[0], hasOwnOnReviveTrait);
                case OfficialSkillFamily.F22:
                    return IsCommonSkillCandidate(ctx, play.ChosenCard, CardZone.DiscardPile, play.Card);
                default:
                    return false;
            }
        }

        private static bool CanSequence(BattleContext ctx, CardPlay play, OfficialSkillEffect effect)
        {
            var ally = SelectedAlly(play, effect);
            if (effect.AllyStepTarget != OfficialSkillTarget.None && !IsAllyEligible(ctx, ally, effect.AllyStepTarget)) return false;
            var first = effect.Steps[0];
            switch (effect.Precondition)
            {
                case OfficialSkillPrecondition.SelectedAllyHasStatus:
                    if (ally.Statuses.Stacks(first.Status.Value) <= 0) return false;
                    break;
                case OfficialSkillPrecondition.LivingAllyFusionResult:
                    if (!HasLivingFusionResult(ctx)) return false;
                    break;
            }
            switch (effect.Limit)
            {
                case OfficialSkillLimit.OncePerEntity:
                    if (ally.OfficialOncePerEntity.Contains(EntityKey(effect.EffectId, ally))) return false;
                    break;
                case OfficialSkillLimit.ActiveSameDefinition:
                    if (ally.Statuses.HasTimedAttackBuff(effect.EffectId)) return false;
                    break;
            }
            if (effect.Steps.Any(s => s.Op == OfficialSkillOp.Discard) && !IsCommonSkillCandidate(ctx, play.ChosenCard, CardZone.Hand, play.Card)) return false;
            return true;
        }

        private static RuntimeMonster SelectedAlly(CardPlay play, OfficialSkillEffect effect) =>
            effect.NeedsSecondaryAlly ? play.SelectedAttackerOrAlly : play.Target as RuntimeMonster;

        private static bool IsAllyEligible(BattleContext ctx, RuntimeMonster m, OfficialSkillTarget target)
        {
            switch (target)
            {
                case OfficialSkillTarget.SelectedEvolvableAlly: return OfficialCardRuntime.IsEvolvable(ctx, m);
                case OfficialSkillTarget.SelectedHealableAlly: return IsHealableAlly(ctx, m);
                default: return OfficialCardRuntime.IsLivingFieldAlly(ctx, m);
            }
        }

        internal static bool IsHealableAlly(BattleContext ctx, RuntimeMonster m) =>
            OfficialCardRuntime.IsLivingFieldAlly(ctx, m) && m.CurrentHP < m.MaxHP.FinalValue && !m.Flags.CannotHeal;

        private static bool HasLivingFusionResult(BattleContext ctx) =>
            ctx.Allies.Any(a => a.IsFusionResult && OfficialCardRuntime.IsLivingFieldAlly(ctx, a));

        internal static bool HasLivingEvolvedAlly(BattleContext ctx) =>
            ctx.Allies.Any(a => a.HasEvolved && OfficialCardRuntime.IsLivingFieldAlly(ctx, a));

        /// <summary>
        /// 활성 미완료 (`RD-09` R3-D A-08): 살아 있는 전장 아군, 진화 권한(BEA·NEU)과 다음 단계, 소환·부활 라운드 아님,
        /// 활성화가 필요한 단계면 활성화됨.
        /// </summary>
        internal static bool IsActiveIncomplete(BattleContext ctx, RuntimeMonster m)
        {
            if (!OfficialCardRuntime.IsEvolvable(ctx, m) || !m.EntityId.HasValue) return false;
            if (m.SpawnRound >= ctx.Turn || (m.RevivedRound.HasValue && m.RevivedRound.Value >= ctx.Turn)) return false;
            return !ctx.Evolution.RequiresActivation(m.DataId) || m.EvolutionActivated;
        }

        /// <summary>성장 촉진 대상: 활성 미완료, 현재 단계 임계 미도달, 현재 단계 미사용 (`OncePerStage`).</summary>
        internal static bool CanAdvance(BattleContext ctx, RuntimeMonster m, OfficialSkillEffect effect) =>
            IsActiveIncomplete(ctx, m) && m.EvolutionProgress < ctx.Evolution.RequiredRounds(m.DataId)
            && !m.OfficialOncePerEntity.Contains(StageKey(effect.EffectId, m));

        /// <summary>야생 각성 대상: 같은 전장 개체의 실제 진화 경험, 개체당 1회.</summary>
        internal static bool CanAwaken(BattleContext ctx, RuntimeMonster m, OfficialSkillEffect effect) =>
            OfficialCardRuntime.IsLivingFieldAlly(ctx, m) && m.HasEvolved && m.EntityId.HasValue
            && !m.OfficialOncePerEntity.Contains(EntityKey(effect.EffectId, m));

        private static string EntityKey(string effectId, RuntimeMonster m) => effectId + "@" + m.EntityId.Value.Sequence;

        private static string StageKey(string effectId, RuntimeMonster m) => EntityKey(effectId, m) + "#" + m.EvolutionStage;

        /// <summary>공용 비몬스터 스킬 카드 (`CommonNonMonsterSkillCard`): 현재 정의가 공용(COM) 스킬. 클래스 스킬·몬스터·저주는 아니다.</summary>
        internal static bool IsCommonNonMonsterSkill(BattleContext ctx, RuntimeCard card)
        {
            var def = card == null ? null : ctx.Cards?.Get(card.CardId);
            return def != null && def.Type == CardType.Skill && def.Class == "COM";
        }

        /// <summary>지정 영역(손패·버린 더미)에 있는 자기 덱의 다른 공용 비몬스터 스킬 카드. 무효 전투 카드·소멸 영역은 제외된다.</summary>
        internal static bool IsCommonSkillCandidate(BattleContext ctx, RuntimeCard card, CardZone zone, RuntimeCard self)
        {
            var deck = ctx.Player?.Deck;
            if (deck == null || card == null || ReferenceEquals(card, self) || card.OwnerDeck != deck || card.Zone != zone) return false;
            bool present = zone == CardZone.Hand ? deck.ContainsInHand(card) : deck.DiscardPile.Contains(card);
            if (!present) return false;
            if (card.BattleCardId.HasValue && !ctx.Ids.ValidateBattleCardReference(card.BattleCardId.Value).IsValid) return false;
            return IsCommonNonMonsterSkill(ctx, card);
        }

        /// <summary>
        /// 융합 재료 몬스터 카드 (`FusionMaterialMonsterCard`): 현재 정의가 고정 융합 레시피의 재료 A·B인 몬스터 카드.
        /// 융합 결과(전투·런)·임시 카드는 제외한다. 토큰은 카드가 없다.
        /// </summary>
        internal static bool IsFusionMaterialCard(BattleContext ctx, RuntimeCard card)
        {
            if (card == null || card.IsTemporary || card.IsBattleFusionResult || card.FromFusion || ctx.Fusion == null) return false;
            var def = ctx.Cards?.Get(card.CardId);
            if (def == null || def.Type != CardType.Monster) return false;
            return ctx.Fusion.FixedRecipes.Any(r => r.a == def.Id || r.b == def.Id);
        }

        /// <summary>접합 예비재 후보: 공개 버린 더미의 자기 덱 융합 재료 몬스터 카드 (소멸 영역 제외).</summary>
        internal static bool IsFusionMaterialCandidate(BattleContext ctx, RuntimeCard card)
        {
            var deck = ctx.Player?.Deck;
            if (deck == null || card == null || card.OwnerDeck != deck || card.Zone != CardZone.DiscardPile || card.TopDirectUsedInBattle || !deck.DiscardPile.Contains(card)) return false;
            if (card.BattleCardId.HasValue && !ctx.Ids.ValidateBattleCardReference(card.BattleCardId.Value).IsValid) return false;
            return IsFusionMaterialCard(ctx, card);
        }

        /// <summary>
        /// F20 부활 후보 (`RD-08` §10.2 + `RD-15` R3-D): 일반 원본·버린 더미·사망 표식 조건 위에 카드별 필터.
        /// `OriginalCostAtMost`는 일시 비용 변경 전 원본 정의 비용, `HasOwnOnReviveTrait`는 자기 부활 반응 특성 보유.
        /// </summary>
        internal static bool IsReviveCandidate(BattleContext ctx, RuntimeCard card, OfficialSkillStep step, Func<string, bool> hasOwnOnReviveTrait)
        {
            if (!ctx.CanReviveCard(card)) return false;
            var def = ctx.Cards.Get(card.CardId);
            switch (step.ReviveFilter)
            {
                case OfficialReviveFilter.EligibleOriginal: return true;
                case OfficialReviveFilter.OriginalCostAtMost: return def.Cost <= step.MaxCost;
                case OfficialReviveFilter.HasOwnOnReviveTrait: return hasOwnOnReviveTrait != null && hasOwnOnReviveTrait(def.Id);
                default: return false;
            }
        }

        // ---------- ② 등록 ----------

        /// <summary>
        /// 효과 등록: 카드 사용 처리 뒤 Main 1개로 해결한다 (복합 효과 1회). F20은 카드 사용 흐름이 넣은 부활 Main 뒤에
        /// `onRevived` Main만 넣는다 (부활 실패·결과 사망이면 0).
        /// </summary>
        internal static void Enqueue(BattleContext ctx, CardPlay play, OfficialSkillEffect effect)
        {
            if (effect.Family == OfficialSkillFamily.F20)
            {
                var step = effect.Steps[0];
                var card = play.ReviveTargets?.FirstOrDefault();
                if (step.OnRevivedShield > 0 && card != null)
                    ctx.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, effect.EffectId, x => ResolveOnRevived(x, play, effect, card)));
                return;
            }
            var expectedTarget = play.Target?.EntityId;
            var expectedSecond = play.SelectedAttackerOrAlly?.EntityId;
            ctx.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, effect.EffectId, x => Resolve(x, play, effect, expectedTarget, expectedSecond)));
        }

        // ---------- ③ 해결 ----------

        private static void Resolve(BattleContext ctx, CardPlay play, OfficialSkillEffect effect, BattleEntityId? expectedTarget, BattleEntityId? expectedSecond)
        {
            switch (effect.Family)
            {
                case OfficialSkillFamily.F11: ResolveSequence(ctx, play, effect, expectedTarget, expectedSecond); break;
                case OfficialSkillFamily.F7NoRootLimit: OfficialCompositeRuntime.ExecuteRecall(ctx, effect.Recall, play.ChosenCard, play.Card); break;
                case OfficialSkillFamily.F12: ResolveDiscardRecall(ctx, play, effect, IsFusionMaterialCandidate(ctx, play.ChosenCard)); break;
                case OfficialSkillFamily.F13: ResolveDrawPileTop(ctx, play, effect); break;
                case OfficialSkillFamily.F16Progress: ResolveProgress(ctx, play, effect, expectedTarget); break;
                case OfficialSkillFamily.F16Awaken: ResolveAwaken(ctx, play, effect, expectedTarget); break;
                case OfficialSkillFamily.F16Claw: ResolveClaw(ctx, play, effect, expectedTarget); break;
                case OfficialSkillFamily.F17: Register(ctx, effect); break;
                case OfficialSkillFamily.F19: ResolveMultiHeal(ctx, play, effect, expectedTarget, expectedSecond); break;
                case OfficialSkillFamily.F22:
                    ResolveDiscardRecall(ctx, play, effect, IsCommonSkillCandidate(ctx, play.ChosenCard, CardZone.DiscardPile, play.Card));
                    break;
            }
        }

        /// <summary>1단계의 실제 결과 (RT89-01): 피해 사건·처치·생존·실제 회복량·실제 제거량. 2단계 조건은 이 값만 본다.</summary>
        private sealed class StepResult
        {
            public int? DamageEventSequence;
            public bool Killed;
            public bool Survived;
            public int Healed;
            public int Removed;
        }

        private static void ResolveSequence(BattleContext ctx, CardPlay play, OfficialSkillEffect effect, BattleEntityId? expectedTarget, BattleEntityId? expectedSecond)
        {
            var enemy = play.Target as RuntimeEnemy;
            var ally = SelectedAlly(play, effect);
            var expectedAlly = effect.NeedsSecondaryAlly ? expectedSecond : expectedTarget;
            if (effect.Precondition == OfficialSkillPrecondition.LivingAllyFusionResult && !HasLivingFusionResult(ctx))
            {
                ctx.RecordCompositeSkip(effect.EffectId, play.Card, "PreconditionLost");
                return;
            }
            // SK05: 1단계 해결 시작 시점의 적 몬스터 집합 (뒤 충원 제외). 2단계 직전에 생존자만 남긴다.
            var locked = effect.Steps.Any(s => s.To == OfficialSkillTarget.RemainingEnemyMonsters) ? OfficialCardRuntime.LockedEnemyMonsters(ctx) : null;
            var result = new StepResult();
            bool limitRecorded = false;
            string cardId = play.Def?.Id;
            for (int i = 0; i < effect.Steps.Count; i++)
            {
                var step = effect.Steps[i];
                if (i > 0 && !AfterSatisfied(step.After, result))
                {
                    ctx.RecordCompositeSkip(effect.EffectId, play.Card, "After" + step.After);
                    continue;
                }
                switch (step.To)
                {
                    case OfficialSkillTarget.SelectedEnemy:
                        if (!IsSameLiveEnemy(ctx, enemy, expectedTarget))
                        {
                            ctx.RecordInvalidTarget(effect.EffectId, play.Target, expectedTargetId: expectedTarget);
                            continue;
                        }
                        break;
                    case OfficialSkillTarget.SelectedAlly:
                    case OfficialSkillTarget.SelectedEvolvableAlly:
                    case OfficialSkillTarget.SelectedHealableAlly:
                        if (!IsSameLiveAlly(ctx, ally, expectedAlly)
                            || (step.To == OfficialSkillTarget.SelectedEvolvableAlly && !OfficialCardRuntime.IsEvolvable(ctx, ally)))
                        {
                            ctx.RecordInvalidTarget(effect.EffectId, ally, expectedTargetId: expectedAlly);
                            continue;
                        }
                        if (effect.Limit == OfficialSkillLimit.OncePerEntity && !limitRecorded)
                        {
                            if (!ally.OfficialOncePerEntity.Add(EntityKey(effect.EffectId, ally)))
                            {
                                ctx.RecordCompositeSkip(effect.EffectId, play.Card, "LimitReached");
                                return;
                            }
                            limitRecorded = true;
                        }
                        break;
                }
                ExecuteStep(ctx, play, effect, step, i == 0 ? result : null, enemy, ally, locked, cardId, result);
            }
        }

        private static bool AfterSatisfied(OfficialSkillAfter after, StepResult result)
        {
            switch (after)
            {
                case OfficialSkillAfter.Killed: return result.Killed;
                case OfficialSkillAfter.Survived: return result.Survived;
                case OfficialSkillAfter.Healed: return result.Healed > 0;
                default: return true;
            }
        }

        private static void ExecuteStep(BattleContext ctx, CardPlay play, OfficialSkillEffect effect, OfficialSkillStep step, StepResult record,
            RuntimeEnemy enemy, RuntimeMonster ally, List<RuntimeEnemy> locked, string cardId, StepResult previous)
        {
            switch (step.Op)
            {
                case OfficialSkillOp.Damage:
                    if (step.To == OfficialSkillTarget.SelectedEnemy) DamageSelected(ctx, enemy, step.Amount, cardId, record);
                    else DamageRemaining(ctx, play, effect, enemy, locked, step.Amount, cardId);
                    break;
                case OfficialSkillOp.ApplyStatus:
                    if (step.To == OfficialSkillTarget.SelectedEnemy) enemy.Statuses.Apply(step.Status.Value, step.Amount, ctx, StatusSource.Of(ctx.Player, cardId));
                    else ally.Statuses.Apply(step.Status.Value, step.Amount, ctx);
                    break;
                case OfficialSkillOp.RemoveStatus:
                {
                    RuntimeUnit unit = step.To == OfficialSkillTarget.SelectedEnemy ? (RuntimeUnit)enemy : ally;
                    int stacks = unit.Statuses.Stacks(step.Status.Value);
                    int removed = step.All ? stacks : Math.Min(step.MaxAmount, stacks);
                    if (step.All) unit.Statuses.Remove(step.Status.Value);
                    else if (removed > 0) unit.Statuses.ConsumeBurn(removed);
                    if (record != null) record.Removed = removed;
                    break;
                }
                case OfficialSkillOp.Shield:
                {
                    int amount = step.AmountPerRemoved > 0 ? previous.Removed * step.AmountPerRemoved : step.Amount;
                    if (amount <= 0)
                    {
                        ctx.RecordCompositeSkip(effect.EffectId, play.Card, "NothingRemoved");
                        break;
                    }
                    ally.Statuses.Apply(StatusType.Shield, amount, ctx);
                    break;
                }
                case OfficialSkillOp.Draw:
                    ctx.Player.Deck.Draw(step.Amount);
                    break;
                case OfficialSkillOp.Heal:
                {
                    int healed = ctx.Heal(ally, step.Amount, CardEffects.HealSrc(play));
                    if (record != null) record.Healed = healed;
                    break;
                }
                case OfficialSkillOp.AllyAtkAdd:
                    ctx.TryApplyTimedAttackBuff(ally, effect.EffectId, step.Amount, OfficialCompositeRuntime.NextRoundEndRounds);
                    break;
                case OfficialSkillOp.MaxHpAdd:
                    // 현재 HP는 보존한다 (`RD-18` §6.1, 생존 본능·성장 전승).
                    ally.MaxHP.AdditiveModifier += step.Amount;
                    break;
                case OfficialSkillOp.Discard:
                {
                    var chosen = play.ChosenCard;
                    if (!IsCommonSkillCandidate(ctx, chosen, CardZone.Hand, play.Card))
                    {
                        ctx.RecordCompositeSkip(effect.EffectId, play.Card, "TargetInvalid");
                        break;
                    }
                    ctx.Player.Deck.DiscardFromHand(chosen);
                    ctx.RecordKeywordMove(chosen, CardZone.Hand, "Effect:" + effect.EffectId);
                    break;
                }
            }
        }

        /// <summary>
        /// 지정 적 피해. 처치는 이 피해 사건을 원인으로 한 실제 사망 기록, 생존은 피해 사건 뒤 살아 있음(Shield 흡수 포함)이다 (`RD-18` §6.4 FIX-03).
        /// 피해 사건이 없으면 어느 조건도 성립하지 않는다.
        /// </summary>
        private static void DamageSelected(BattleContext ctx, RuntimeEnemy enemy, int amount, string cardId, StepResult record)
        {
            var events = ctx.Events;
            int before = events.NextEventSequence;
            bool confirmedBefore = enemy.DeathConfirmed;
            new DamageAction { Source = ctx.Player, Target = enemy, BaseDamage = amount, EventSource = BattleEventSource.Skill, AttributionCardId = cardId }.Execute(ctx);
            if (record == null) return;
            if (events.HasActiveJu)
            {
                for (int s = before; s < events.NextEventSequence; s++)
                {
                    var ev = events.FindActiveEvent(s);
                    if (ev != null && ev.Kind == BattleEventKind.DamageApplied && ev.Source != BattleEventSource.Counter && Equals(ev.TargetEntityId, enemy.EntityId))
                    {
                        record.DamageEventSequence = s;
                        break;
                    }
                }
                if (!record.DamageEventSequence.HasValue) return;
                record.Killed = enemy.EntityId.HasValue && ctx.TryGetActiveJuDeathRecord(enemy.EntityId.Value, out var death)
                    && death.CauseDamageEventSequence == record.DamageEventSequence;
            }
            else
            {
                // 판정 단위 밖(기록 없음): 이 피해로 새로 사망 확정됐는지로 본다.
                record.Killed = !confirmedBefore && enemy.DeathConfirmed;
            }
            record.Survived = !enemy.IsDead && !enemy.DeathConfirmed;
        }

        /// <summary>SK05 후속 광역: 1단계 시작 때 전장에 있던 적 몬스터 중 지정 대상을 뺀 생존자 (충원 제외, 재귀 없음).</summary>
        private static void DamageRemaining(BattleContext ctx, CardPlay play, OfficialSkillEffect effect, RuntimeEnemy selected, List<RuntimeEnemy> locked,
            int amount, string cardId)
        {
            var hits = (locked ?? new List<RuntimeEnemy>())
                .Where(e => !ReferenceEquals(e, selected) && ctx.Enemies.Contains(e) && ctx.IsValidLiveUnit(e, requireTargetable: true) && ctx.Field.PositionOf(e).HasValue)
                .Select(e => new DamageGroupHit
                {
                    Source = ctx.Player, Target = e, BaseDamage = amount, IsArea = true, EventSource = BattleEventSource.Area, AttributionCardId = cardId
                }).ToList();
            if (hits.Count == 0)
            {
                ctx.RecordCompositeSkip(effect.EffectId, play.Card, "NoTarget");
                return;
            }
            new DamageGroupAction(hits).Execute(ctx);
        }

        private static bool IsSameLiveEnemy(BattleContext ctx, RuntimeEnemy enemy, BattleEntityId? expected) =>
            enemy != null && Equals(expected, enemy.EntityId) && ctx.Enemies.Contains(enemy) && ctx.IsValidLiveUnit(enemy, requireTargetable: true);

        private static bool IsSameLiveAlly(BattleContext ctx, RuntimeMonster ally, BattleEntityId? expected) =>
            ally != null && Equals(expected, ally.EntityId) && OfficialCardRuntime.IsLivingFieldAlly(ctx, ally);

        /// <summary>F12·F22: 사전 선택한 그 카드 인스턴스를 실행 직전 다시 확인해 손패로 옮긴다. 손패 상한이면 버린 더미에 그대로 둔다 (비용·Exhaust 유지).</summary>
        private static void ResolveDiscardRecall(BattleContext ctx, CardPlay play, OfficialSkillEffect effect, bool stillEligible)
        {
            var chosen = play.ChosenCard;
            if (!stillEligible)
            {
                ctx.RecordCompositeSkip(effect.EffectId, play.Card, "TargetInvalid");
                return;
            }
            if (!ctx.Player.Deck.TryMoveDiscardToHand(chosen))
            {
                ctx.RecordCompositeSkip(effect.EffectId, play.Card, "HandFull");
                return;
            }
            ctx.RecordKeywordMove(chosen, CardZone.DiscardPile, "Composite:" + effect.EffectId);
        }

        /// <summary>
        /// F13 재료 탐색: 뽑을 더미 위에서부터 최대 깊이까지 보고 첫 적격 재료 1장만 손패로 옮긴다. 나머지 순서·셔플·드로우 판정 없음.
        /// 손패 상한이면 RD07-C10 초과 판정(버린 더미)을 그대로 쓴다.
        /// </summary>
        private static void ResolveDrawPileTop(BattleContext ctx, CardPlay play, OfficialSkillEffect effect)
        {
            var deck = ctx.Player.Deck;
            var pile = deck.DrawPile;
            int depth = Math.Min(effect.Steps[0].Depth, pile.Count);
            RuntimeCard found = null;
            for (int k = 0; k < depth; k++)
            {
                var card = pile[pile.Count - 1 - k];
                if (IsFusionMaterialCard(ctx, card))
                {
                    found = card;
                    break;
                }
            }
            if (found == null)
            {
                ctx.RecordCompositeSkip(effect.EffectId, play.Card, "NoCandidate");
                return;
            }
            if (deck.AddToHand(found)) ctx.RecordKeywordMove(found, CardZone.DrawPile, "Composite:" + effect.EffectId);
        }

        private static void ResolveProgress(BattleContext ctx, CardPlay play, OfficialSkillEffect effect, BattleEntityId? expected)
        {
            var m = play.Target as RuntimeMonster;
            if (m == null || !Equals(expected, m.EntityId) || !CanAdvance(ctx, m, effect))
            {
                ctx.RecordInvalidTarget(effect.EffectId, play.Target, expectedTargetId: expected);
                return;
            }
            m.OfficialOncePerEntity.Add(StageKey(effect.EffectId, m));
            int before = m.EvolutionProgress;
            // 즉시 진화하지 않는다: 전이는 단계 9의 정상 진화 판정이 한다 (`RD-09` R3-D A-08).
            m.EvolutionProgress = before + effect.Steps[0].Amount;
            var events = ctx.Events;
            if (!events.HasActiveJu) return;
            int? cause = events.CurrentCauseSequence;
            events.RecordEvent(cause.HasValue ? BattleEventStage.Derived : BattleEventStage.Primary, BattleEventKind.EvolutionProgressed,
                BattleEventSource.Skill, cause, targetEntityId: m.EntityId, cardInstanceId: play.Card?.InstanceId, afterValue: m.EvolutionProgress,
                detailCode: $"{m.DataId}:{m.EvolutionStage}:{before}>{m.EvolutionProgress}");
        }

        private static void ResolveAwaken(BattleContext ctx, CardPlay play, OfficialSkillEffect effect, BattleEntityId? expected)
        {
            var m = play.Target as RuntimeMonster;
            if (m == null || !Equals(expected, m.EntityId) || !CanAwaken(ctx, m, effect))
            {
                ctx.RecordInvalidTarget(effect.EffectId, play.Target, expectedTargetId: expected);
                return;
            }
            m.OfficialOncePerEntity.Add(EntityKey(effect.EffectId, m));
            ctx.TryModifyAttack(m, effect.Steps[0].Amount);
        }

        private static void ResolveClaw(BattleContext ctx, CardPlay play, OfficialSkillEffect effect, BattleEntityId? expected)
        {
            if (!HasLivingEvolvedAlly(ctx))
            {
                ctx.RecordCompositeSkip(effect.EffectId, play.Card, "PreconditionLost");
                return;
            }
            var enemy = play.Target as RuntimeEnemy;
            if (!IsSameLiveEnemy(ctx, enemy, expected))
            {
                ctx.RecordInvalidTarget(effect.EffectId, play.Target, expectedTargetId: expected);
                return;
            }
            DamageSelected(ctx, enemy, effect.Steps[0].Amount, play.Def?.Id, null);
        }

        /// <summary>F17 등록: 이번 라운드의 첫 유효 아군 진화에 드로우. 등록·발동 각각 라운드 1회, 단계 9 뒤 만료.</summary>
        private static void Register(BattleContext ctx, OfficialSkillEffect effect)
        {
            if (ctx.RoundEvolutionRegistration(effect.EffectId) != null)
            {
                ctx.RecordCompositeSkip(effect.EffectId, null, "LimitReached");
                return;
            }
            var registration = new OfficialRoundEvolutionRegistration { EffectId = effect.EffectId, Round = ctx.Turn, DrawAmount = effect.Steps[0].Amount };
            registration.Subscription = ctx.Triggers.Register(TriggerEventKind.AllyEvolved, TriggerEffectClass.Other, null,
                (x, info) => OnAllyEvolved(x, info, registration));
            ctx.AddRoundEvolutionRegistration(registration);
        }

        private static BattleAction OnAllyEvolved(BattleContext ctx, TriggerEventInfo info, OfficialRoundEvolutionRegistration registration)
        {
            if (registration.Triggered || registration.Round != ctx.Turn) return null;
            if (!(info.Subject is RuntimeMonster evolved) || !ctx.Allies.Contains(evolved) || evolved.IsDead) return null;
            // 발동은 라운드 1회: 같은 라운드의 다음 진화는 등록하지 않는다. 구독 해제는 실행 자격(구독 활성) 확인 뒤 액션 안에서 한다.
            registration.Triggered = true;
            return new EffectAction(BattleActionType.Trigger, registration.EffectId, x =>
            {
                x.Triggers.Unregister(registration.Subscription);
                x.Player.Deck.Draw(registration.DrawAmount);
            });
        }

        /// <summary>F19: 선택 순서대로 대상마다 다시 확인해 회복한다. 같은 개체는 한 번만 (중복 대상 없음).</summary>
        private static void ResolveMultiHeal(BattleContext ctx, CardPlay play, OfficialSkillEffect effect, BattleEntityId? expectedFirst, BattleEntityId? expectedSecond)
        {
            var targets = new List<(RuntimeMonster unit, BattleEntityId? expected)> { (play.Target as RuntimeMonster, expectedFirst) };
            if (play.SelectedAttackerOrAlly != null) targets.Add((play.SelectedAttackerOrAlly, expectedSecond));
            var healed = new HashSet<RuntimeMonster>();
            foreach (var (unit, expected) in targets)
            {
                if (unit == null || !healed.Add(unit) || !IsSameLiveAlly(ctx, unit, expected))
                {
                    ctx.RecordInvalidTarget(effect.EffectId, unit, expectedTargetId: expected);
                    continue;
                }
                ctx.Heal(unit, effect.Steps[0].Amount, CardEffects.HealSrc(play));
            }
        }

        /// <summary>
        /// `onRevived` (RK03·RK04): 부활 Main과 그 파생 처리 뒤, 이번 부활로 생긴 살아 있는 결과에만 Shield를 준다.
        /// 부활 실패·결과 사망·이탈이면 0이다.
        /// </summary>
        private static void ResolveOnRevived(BattleContext ctx, CardPlay play, OfficialSkillEffect effect, RuntimeCard card)
        {
            var revived = card.Zone == CardZone.OnField
                ? ctx.Allies.FirstOrDefault(a => ReferenceEquals(a.SourceCard, card) && a.RevivedRound == ctx.Turn && OfficialCardRuntime.IsLivingFieldAlly(ctx, a))
                : null;
            if (revived == null)
            {
                ctx.RecordCompositeSkip(effect.EffectId, play.Card, "NotRevived");
                return;
            }
            revived.Statuses.Apply(StatusType.Shield, effect.Steps[0].OnRevivedShield, ctx);
        }
    }
}
