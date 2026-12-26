using System;
using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>공식 노드 버프 정의 ID (`RD-10` B04, `RD-18` §7).</summary>
    public static class NodeBuffIds
    {
        public const string AllyAtk = "NB.ALLY_ATK";
        public const string FirstCrystal = "NB.FIRST_CRYSTAL";
        public const string PlayerShield = "NB.PLAYER_SHIELD";
        public const string PoolId = SchemaInvariants.NodeBuffPoolId;
    }

    public enum NodeBuffEffectKind
    {
        AllyAttackBonus = 0,
        FirstTurnCrystal = 1,
        BattleStartPlayerShield = 2,
        Custom = 3
    }

    public enum FloorDebuffSourceKind
    {
        NormalBattle = 0,
        EliteBattle = 1,
        BossBattle = 2,
        Event = 3
    }

    public enum FloorDebuffEffectKind
    {
        BattleStartPlayerVulnerable = 0,
        Custom = 1
    }

    public enum NodeBuffAcquireResult
    {
        Ok = 0,
        RunNotInProgress = 1,
        InvalidDefinition = 2,
        InvalidValue = 3,
        Cancelled = 4
    }

    public enum FloorDebuffAcquireResult
    {
        Ok = 0,
        RunNotInProgress = 1,
        BattleEndedOrInvalid = 2,
        InvalidDefinition = 3,
        InvalidCause = 4,
        ForbiddenSource = 5,
        AlreadyPresent = 6
    }

    public enum RestPurifyResult
    {
        Ok = 0,
        RunNotInProgress = 1,
        NoPurifiableTarget = 2,
        InvalidTarget = 3,
        WrongFloor = 4,
        NotPurifiable = 5,
        CurseCardNotPurifiable = 6,
        RestChoiceAlreadyConsumed = 7,
        Cancelled = 8
    }

    public enum RunEffectEventKind
    {
        NodeBuffAcquired = 0,
        NodeBuffDecremented = 1,
        NodeBuffExpired = 2,
        NodeBuffClearedOnFloorChange = 3,
        FloorDebuffAcquired = 4,
        FloorDebuffPurified = 5,
        FloorDebuffClearedOnFloorChange = 6
    }

    /// <summary>노드 버프 기간 확률표 (`RD-10` B01: 1노드 70%, 2노드 25%, 3노드 5%, 기대 1.35노드).</summary>
    public static class NodeBuffDurationTable
    {
        public const int Weight1Node = 70;
        public const int Weight2Nodes = 25;
        public const int Weight3Nodes = 5;
        public const int TotalWeight = Weight1Node + Weight2Nodes + Weight3Nodes;
        public const double ExpectedDuration =
            (1.0 * Weight1Node + 2.0 * Weight2Nodes + 3.0 * Weight3Nodes) / TotalWeight;

        /// <summary>0..99 결정적 구간 값을 1·2·3노드로 변환한다 (`0..69 -> 1`, `70..94 -> 2`, `95..99 -> 3`).</summary>
        public static int DurationFromRoll(int roll0To99)
        {
            if (roll0To99 < 0 || roll0To99 >= TotalWeight)
                throw new ArgumentOutOfRangeException(nameof(roll0To99), roll0To99, "roll must be in [0, 99]");
            if (roll0To99 < Weight1Node) return 1;
            if (roll0To99 < Weight1Node + Weight2Nodes) return 2;
            return 3;
        }

        /// <summary>Core <see cref="BattleRandom"/>으로 기간을 1회 추첨한다 (`RD-10` B01).</summary>
        public static int RollDuration(BattleRandom rng)
        {
            if (rng == null) throw new ArgumentNullException(nameof(rng));
            return DurationFromRoll(rng.Next(0, TotalWeight));
        }
    }

    /// <summary>노드 버프 정의 (`RD-10` B04, `RD-18` §7).</summary>
    public sealed class NodeBuffDefinition
    {
        public string Id { get; }
        public NodeBuffEffectKind EffectKind { get; }
        public int Value { get; }
        public string PoolId { get; }

        public NodeBuffDefinition(string id, NodeBuffEffectKind effectKind, int value, string poolId = NodeBuffIds.PoolId)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("node buff id must not be empty", nameof(id));
            if (value <= 0) throw new ArgumentOutOfRangeException(nameof(value), "node buff value must be >= 1");
            Id = id;
            EffectKind = effectKind;
            Value = value;
            PoolId = poolId ?? NodeBuffIds.PoolId;
        }

        /// <summary>공식 노드 버프 정의. 모르는 ID면 null.</summary>
        public static NodeBuffDefinition Official(string id) =>
            id == NodeBuffIds.AllyAtk ? OfficialAllyAtk : id == NodeBuffIds.FirstCrystal ? OfficialFirstCrystal : id == NodeBuffIds.PlayerShield ? OfficialPlayerShield : null;

        public static readonly NodeBuffDefinition OfficialAllyAtk =
            new NodeBuffDefinition(NodeBuffIds.AllyAtk, NodeBuffEffectKind.AllyAttackBonus, 1);
        public static readonly NodeBuffDefinition OfficialFirstCrystal =
            new NodeBuffDefinition(NodeBuffIds.FirstCrystal, NodeBuffEffectKind.FirstTurnCrystal, 1);
        public static readonly NodeBuffDefinition OfficialPlayerShield =
            new NodeBuffDefinition(NodeBuffIds.PlayerShield, NodeBuffEffectKind.BattleStartPlayerShield, 4);

        public static bool TryGetOfficial(string id, out NodeBuffDefinition definition)
        {
            switch (id)
            {
                case NodeBuffIds.AllyAtk:
                    definition = OfficialAllyAtk;
                    return true;
                case NodeBuffIds.FirstCrystal:
                    definition = OfficialFirstCrystal;
                    return true;
                case NodeBuffIds.PlayerShield:
                    definition = OfficialPlayerShield;
                    return true;
                default:
                    definition = null;
                    return false;
            }
        }
    }

    /// <summary>런에 귀속되는 노드 단위 지속형 버프 인스턴스 (`RD-10` §2·B01~B04).</summary>
    public sealed class RunNodeBuff
    {
        public RunInstanceId InstanceId { get; }
        public string DefinitionId { get; }
        public NodeBuffEffectKind EffectKind { get; }
        public int Value { get; }
        public int RemainingNodes { get; internal set; }
        public string AcquiredNodeId { get; }
        public int AcquiredFloor { get; }
        public int AcquisitionOrder { get; }

        public RunNodeBuff(
            RunInstanceId instanceId,
            string definitionId,
            NodeBuffEffectKind effectKind,
            int value,
            int remainingNodes,
            string acquiredNodeId,
            int acquiredFloor,
            int acquisitionOrder)
        {
            InstanceId = instanceId;
            DefinitionId = definitionId;
            EffectKind = effectKind;
            Value = value;
            RemainingNodes = remainingNodes;
            AcquiredNodeId = acquiredNodeId;
            AcquiredFloor = acquiredFloor;
            AcquisitionOrder = acquisitionOrder;
        }

        /// <summary>획득 노드가 아닌 다음 노드 진입부터 활성 적용한다 (`RD-10` B02·U10-3, T10-13).</summary>
        public bool IsActiveAtNode(string nodeId) =>
            RemainingNodes > 0 && !string.Equals(AcquiredNodeId, nodeId, StringComparison.Ordinal);
    }

    /// <summary>런의 현재 층에 귀속되는 층 단위 지속형 디버프 인스턴스 (`RD-10` §2·D01~D04).</summary>
    public sealed class RunFloorDebuff
    {
        public int InstanceSequence { get; }
        public string InstanceKey { get; }
        public StaticContentId StaticDefinitionId { get; }
        public string DefinitionId { get; }
        public int Floor { get; }
        public FloorDebuffSourceKind SourceKind { get; }
        public string CauseId { get; }
        public bool Purifiable { get; }
        public FloorDebuffEffectKind EffectKind { get; }
        public int Value { get; }

        public RunFloorDebuff(
            int instanceSequence,
            string runId,
            string definitionId,
            int floor,
            FloorDebuffSourceKind sourceKind,
            string causeId,
            bool purifiable,
            FloorDebuffEffectKind effectKind,
            int value)
        {
            InstanceSequence = instanceSequence;
            InstanceKey = $"{runId}/FloorDebuff#{instanceSequence}";
            StaticDefinitionId = new StaticContentId(StaticContentKind.FloorEffect, definitionId);
            DefinitionId = definitionId;
            Floor = floor;
            SourceKind = sourceKind;
            CauseId = causeId;
            Purifiable = purifiable;
            EffectKind = effectKind;
            Value = value;
        }
    }

    /// <summary>정예·보스 전투 중 발생한 미정산 층 디버프 후보 (`RD-10` D02·D03).</summary>
    public sealed class PendingFloorDebuffCandidate
    {
        public string DefinitionId { get; }
        public int Floor { get; }
        public FloorDebuffSourceKind SourceKind { get; }
        public string CauseId { get; }
        public bool Purifiable { get; }
        public FloorDebuffEffectKind EffectKind { get; }
        public int Value { get; }

        public PendingFloorDebuffCandidate(
            string definitionId,
            int floor,
            FloorDebuffSourceKind sourceKind,
            string causeId,
            bool purifiable,
            FloorDebuffEffectKind effectKind,
            int value)
        {
            DefinitionId = definitionId;
            Floor = floor;
            SourceKind = sourceKind;
            CauseId = causeId;
            Purifiable = purifiable;
            EffectKind = effectKind;
            Value = value;
        }
    }

    /// <summary>전투 한정 보스 전용 디버프 (`RD-10` §8, U10-7, T10-29).</summary>
    public sealed class BossBattleDebuff
    {
        public int Sequence { get; }
        public string DefinitionId { get; }
        public string SourceActionId { get; }
        public int AppliedTurn { get; }
        public bool ExpireOnPhaseTransition { get; }
        public int? ExpireOnPhase { get; }

        public BossBattleDebuff(
            int sequence,
            string definitionId,
            string sourceActionId,
            int appliedTurn,
            bool expireOnPhaseTransition = false,
            int? expireOnPhase = null)
        {
            Sequence = sequence;
            DefinitionId = definitionId;
            SourceActionId = sourceActionId;
            AppliedTurn = appliedTurn;
            ExpireOnPhaseTransition = expireOnPhaseTransition;
            ExpireOnPhase = expireOnPhase;
        }
    }

    /// <summary>런 지속 효과 결정적 사건 기록 (`RD-10` §10, T10-25).</summary>
    public sealed class RunEffectEventRecord
    {
        public int Sequence { get; }
        public RunEffectEventKind Kind { get; }
        public string DefinitionId { get; }
        public string InstanceKey { get; }
        public int Floor { get; }
        public string NodeId { get; }
        public string CauseId { get; }
        public int BeforeValue { get; }
        public int AfterValue { get; }

        public RunEffectEventRecord(
            int sequence,
            RunEffectEventKind kind,
            string definitionId,
            string instanceKey,
            int floor,
            string nodeId,
            string causeId,
            int beforeValue,
            int afterValue)
        {
            Sequence = sequence;
            Kind = kind;
            DefinitionId = definitionId;
            InstanceKey = instanceKey;
            Floor = floor;
            NodeId = nodeId;
            CauseId = causeId;
            BeforeValue = beforeValue;
            AfterValue = afterValue;
        }
    }

    /// <summary>
    /// 노드 버프·층 디버프·휴식 정화 런 수명 계약 (`RD-10` §§6~10, `RD-11` P03, `IMP-026B`).
    /// </summary>
    public static class RunPersistentEffects
    {
        /// <summary>
        /// 노드 버프 획득 거래 확정 (`RD-10` B01). 유효성 검증 통과 후에만 Core RNG로 1~3노드(70/25/5)를 1회 추첨한다.
        /// </summary>
        public static bool TryAcquireNodeBuff(
            RunState run,
            string definitionId,
            BattleRandom rng,
            out RunNodeBuff acquired,
            out NodeBuffAcquireResult result,
            NodeBuffEffectKind? effectKindOverride = null,
            int? valueOverride = null,
            string causeId = null)
        {
            acquired = null;
            if (run == null || run.Outcome != RunOutcome.InProgress)
            {
                result = NodeBuffAcquireResult.RunNotInProgress;
                return false;
            }
            if (string.IsNullOrWhiteSpace(definitionId) || rng == null)
            {
                result = NodeBuffAcquireResult.InvalidDefinition;
                return false;
            }

            NodeBuffEffectKind kind;
            int value;
            if (NodeBuffDefinition.TryGetOfficial(definitionId, out var official))
            {
                kind = effectKindOverride ?? official.EffectKind;
                value = valueOverride ?? official.Value;
            }
            else
            {
                kind = effectKindOverride ?? NodeBuffEffectKind.Custom;
                value = valueOverride ?? 1;
            }

            if (value <= 0)
            {
                result = NodeBuffAcquireResult.InvalidValue;
                return false;
            }

            int duration = NodeBuffDurationTable.RollDuration(rng);
            var instanceId = run.EnsureIdRegistry().IssueNodeBuff(new StaticContentId(StaticContentKind.NodeBuff, definitionId));
            int order = checked(run.NextNodeBuffAcquisitionOrder++);
            var buff = new RunNodeBuff(
                instanceId,
                definitionId,
                kind,
                value,
                duration,
                run.CurrentNodeId,
                run.Floor,
                order);
            run.NodeBuffs.Add(buff);
            RecordEvent(run, RunEffectEventKind.NodeBuffAcquired, definitionId, instanceId.ToString(),
                run.Floor, run.CurrentNodeId, causeId ?? run.CurrentNodeId, 0, duration);

            acquired = buff;
            result = NodeBuffAcquireResult.Ok;
            return true;
        }

        /// <summary>노드 버프 획득 취소 (`RD-10` B01). 난수·상태·사건 변화 0.</summary>
        public static NodeBuffAcquireResult CancelNodeBuffAcquisition(RunState run) => NodeBuffAcquireResult.Cancelled;

        /// <summary>
        /// 노드 완료 확정 시 기존 노드 버프만 1 차감하고 0이 된 인스턴스만 만료한다 (`RD-10` B03, `RD-11` P03 ②).
        /// 획득 노드 ID와 완료 노드 ID가 같은 신규 버프는 차감하지 않으며, 동일 노드 키 재호출은 무시한다.
        /// </summary>
        public static bool ProcessNodeCompletion(RunState run, string completedNodeId = null)
        {
            if (run == null || run.Outcome != RunOutcome.InProgress) return false;
            string nodeId = string.IsNullOrWhiteSpace(completedNodeId) ? run.CurrentNodeId : completedNodeId;
            string runKey = string.IsNullOrWhiteSpace(run.RunId) ? "RUN-UNASSIGNED" : run.RunId;
            string completionKey = $"{runKey}:{nodeId}";
            if (!run.CompletedNodeKeys.Add(completionKey)) return false;

            var expired = new List<RunNodeBuff>();
            foreach (var buff in run.NodeBuffs.OrderBy(b => b.AcquisitionOrder).ToList())
            {
                if (string.Equals(buff.AcquiredNodeId, nodeId, StringComparison.Ordinal))
                    continue;

                int before = buff.RemainingNodes;
                buff.RemainingNodes = Math.Max(0, before - 1);
                RecordEvent(run, RunEffectEventKind.NodeBuffDecremented, buff.DefinitionId, buff.InstanceId.ToString(),
                    run.Floor, nodeId, completionKey, before, buff.RemainingNodes);

                if (buff.RemainingNodes <= 0)
                    expired.Add(buff);
            }

            foreach (var buff in expired)
            {
                run.NodeBuffs.Remove(buff);
                run.IdRegistry?.Retire(buff.InstanceId);
                RecordEvent(run, RunEffectEventKind.NodeBuffExpired, buff.DefinitionId, buff.InstanceId.ToString(),
                    run.Floor, nodeId, completionKey, 1, 0);
            }

            return true;
        }

        /// <summary>
        /// 층 이동 시 잔여 기간과 무관하게 노드 버프 전부와 이전 층의 층 디버프 전부를 제거한다 (`RD-10` B03·D02, T10-20·T10-29).
        /// 동일 층 이동 재호출은 멱등하게 무시하여 새 층 효과를 보호한다.
        /// </summary>
        public static bool ProcessFloorTransition(RunState run, int fromFloor, int toFloor)
        {
            if (run == null || fromFloor < 1 || toFloor <= fromFloor) return false;
            string runKey = string.IsNullOrWhiteSpace(run.RunId) ? "RUN-UNASSIGNED" : run.RunId;
            string transitionKey = $"{runKey}:FloorTransition:{fromFloor}->{toFloor}";
            if (!run.CompletedFloorTransitionKeys.Add(transitionKey)) return false;

            foreach (var buff in run.NodeBuffs.OrderBy(b => b.AcquisitionOrder).ToList())
            {
                int before = buff.RemainingNodes;
                run.NodeBuffs.Remove(buff);
                run.IdRegistry?.Retire(buff.InstanceId);
                RecordEvent(run, RunEffectEventKind.NodeBuffClearedOnFloorChange, buff.DefinitionId, buff.InstanceId.ToString(),
                    fromFloor, run.CurrentNodeId, transitionKey, before, 0);
            }

            foreach (var debuff in run.FloorDebuffs.Where(d => d.Floor == fromFloor).OrderBy(d => d.InstanceSequence).ToList())
            {
                run.FloorDebuffs.Remove(debuff);
                RecordEvent(run, RunEffectEventKind.FloorDebuffClearedOnFloorChange, debuff.DefinitionId, debuff.InstanceKey,
                    fromFloor, run.CurrentNodeId, transitionKey, 1, 0);
            }

            return true;
        }

        /// <summary>이벤트 선택 확정으로 현재 층의 층 디버프를 1회 반영한다 (`RD-10` D01~D03, T10-16·T10-18).</summary>
        public static bool TryAcquireFloorDebuffFromEvent(
            RunState run,
            string definitionId,
            string causeId,
            out RunFloorDebuff acquired,
            out FloorDebuffAcquireResult result,
            FloorDebuffEffectKind effectKind = FloorDebuffEffectKind.BattleStartPlayerVulnerable,
            int value = 1,
            bool purifiable = true)
        {
            acquired = null;
            if (run == null || run.Outcome != RunOutcome.InProgress)
            {
                result = FloorDebuffAcquireResult.RunNotInProgress;
                return false;
            }
            if (string.IsNullOrWhiteSpace(definitionId))
            {
                result = FloorDebuffAcquireResult.InvalidDefinition;
                return false;
            }
            if (string.IsNullOrWhiteSpace(causeId))
            {
                result = FloorDebuffAcquireResult.InvalidCause;
                return false;
            }

            string causeKey = $"Cause:{causeId}";
            if (run.AppliedFloorDebuffSettlementKeys.Contains(causeKey)
                || HasFloorDebuff(run, run.Floor, definitionId))
            {
                result = FloorDebuffAcquireResult.AlreadyPresent;
                return false;
            }

            run.AppliedFloorDebuffSettlementKeys.Add(causeKey);
            acquired = AddConfirmedFloorDebuff(run, definitionId, run.Floor, FloorDebuffSourceKind.Event, causeId, purifiable, effectKind, value);
            result = FloorDebuffAcquireResult.Ok;
            return true;
        }

        /// <summary>
        /// 정예·보스 전투 정상 승리 정산 시 세션 후보를 런 층 디버프로 1회 반영한다 (`RD-10` D02·D03, T10-16·T10-18·T10-29).
        /// 비상 중단·포기·패배 및 동일 정산 재호출에서는 반영하지 않는다.
        /// </summary>
        public static int SettleBattleFloorDebuffs(RunState run, BattleContext ctx)
        {
            if (run == null || ctx == null || run.Outcome != RunOutcome.InProgress) return 0;
            if (ctx.IsAbandoned || ctx.Outcome != BattleOutcome.Victory || ctx.Queue.EmergencyStopped) return 0;

            string sessionKey = $"BattleSettlement:{ctx.Ids.SessionId}";
            if (!run.AppliedFloorDebuffSettlementKeys.Add(sessionKey)) return 0;

            int settled = 0;
            foreach (var candidate in ctx.PendingFloorDebuffCandidates.ToList())
            {
                if (candidate.SourceKind != FloorDebuffSourceKind.EliteBattle
                    && candidate.SourceKind != FloorDebuffSourceKind.BossBattle)
                    continue;

                string causeKey = $"Cause:{candidate.CauseId}";
                if (run.AppliedFloorDebuffSettlementKeys.Contains(causeKey)
                    || HasFloorDebuff(run, candidate.Floor, candidate.DefinitionId))
                    continue;

                run.AppliedFloorDebuffSettlementKeys.Add(causeKey);
                AddConfirmedFloorDebuff(
                    run,
                    candidate.DefinitionId,
                    candidate.Floor,
                    candidate.SourceKind,
                    candidate.CauseId,
                    candidate.Purifiable,
                    candidate.EffectKind,
                    candidate.Value);
                settled++;
            }

            ctx.ClearPendingFloorDebuffCandidates();
            return settled;
        }

        /// <summary>현재 층에서 휴식 정화가 가능한 층 디버프 목록을 조회한다 (`RD-10` D04). 난수·상태 변화 0.</summary>
        public static IReadOnlyList<RunFloorDebuff> PurifiableFloorDebuffs(RunState run)
        {
            if (run == null) return Array.Empty<RunFloorDebuff>();
            return run.FloorDebuffs
                .Where(d => d.Floor == run.Floor && d.Purifiable)
                .OrderBy(d => d.InstanceSequence)
                .ToArray();
        }

        /// <summary>현재 휴식 노드에서 정화를 선택할 수 있는지 여부 (`RD-10` D04, U10-6 A).</summary>
        public static bool CanPurifyAtRest(RunState run)
        {
            if (run == null || run.Outcome != RunOutcome.InProgress || run.CurrentHp <= 0) return false;
            if (run.IsNodeCompleted(run.CurrentNodeId)
                || run.ConsumedRestNodeIds.Contains(run.CurrentNodeId)
                || run.HasConfirmedNodeEffect(run.CurrentNodeId))
                return false;
            if (run.TryGetOfficialRestSession(run.CurrentNodeId, out var session) && session.Consumed)
                return false;
            if (run.Map != null)
            {
                if (!OfficialRestFlow.IsOfficialRestNode(run, run.CurrentNodeId)) return false;
            }
            else if (!run.Stage1Build && RunMap.KindOf(run) != NodeKind.Rest)
            {
                return false;
            }
            return PurifiableFloorDebuffs(run).Count > 0;
        }

        /// <summary>휴식 정화 취소 (`RD-10` D04). 기회·대상·난수 변화 0.</summary>
        public static RestPurifyResult CancelRestPurify(RunState run) => RestPurifyResult.Cancelled;

        /// <summary>
        /// 휴식 정화 실행 (`RD-10` D04, T10-19). 확정 직전 존재·층·제거 가능 여부를 재검증하고,
        /// 성공 시 해당 1개만 제거하며 휴식 기회를 소비한다. 실패·취소 시 기회를 소비하지 않고 난수도 쓰지 않는다.
        /// </summary>
        public static bool TryPurifyFloorDebuff(
            RunState run,
            int targetInstanceSequence,
            out RestPurifyResult result,
            string causeId = null)
        {
            if (run == null || run.Outcome != RunOutcome.InProgress || run.CurrentHp <= 0)
            {
                result = RestPurifyResult.RunNotInProgress;
                return false;
            }
            bool hasOfficialSession = run.TryGetOfficialRestSession(run.CurrentNodeId, out var officialSession);
            if (run.IsNodeCompleted(run.CurrentNodeId)
                || run.ConsumedRestNodeIds.Contains(run.CurrentNodeId)
                || run.HasConfirmedNodeEffect(run.CurrentNodeId)
                || (hasOfficialSession && officialSession.Consumed))
            {
                result = RestPurifyResult.RestChoiceAlreadyConsumed;
                return false;
            }
            if (run.Map != null)
            {
                if (!OfficialRestFlow.IsOfficialRestNode(run, run.CurrentNodeId))
                {
                    result = RestPurifyResult.InvalidTarget;
                    return false;
                }
            }
            else if (!run.Stage1Build && RunMap.KindOf(run) != NodeKind.Rest)
            {
                result = RestPurifyResult.InvalidTarget;
                return false;
            }
            if (run.FloorDebuffs.Count == 0)
            {
                result = RestPurifyResult.NoPurifiableTarget;
                return false;
            }

            var target = run.FloorDebuffs.FirstOrDefault(d => d.InstanceSequence == targetInstanceSequence);
            if (target == null)
            {
                result = RestPurifyResult.InvalidTarget;
                return false;
            }
            if (target.Floor != run.Floor)
            {
                result = RestPurifyResult.WrongFloor;
                return false;
            }
            if (!target.Purifiable)
            {
                result = RestPurifyResult.NotPurifiable;
                return false;
            }

            string effectKey = !string.IsNullOrWhiteSpace(causeId)
                ? causeId
                : (run.Map != null
                    ? $"OfficialRest:{run.RunId}:{run.CurrentNodeId}:Purify:{target.InstanceKey}"
                    : $"Rest:{run.CurrentNodeId}:Purify:{target.InstanceKey}");
            if (run.HasConfirmedRestCauseKey(effectKey))
            {
                result = RestPurifyResult.RestChoiceAlreadyConsumed;
                return false;
            }

            run.FloorDebuffs.Remove(target);
            run.ConsumedRestNodeIds.Add(run.CurrentNodeId);
            run.MarkRestCauseConfirmed(effectKey);
            if (hasOfficialSession)
                officialSession.MarkConsumed(OfficialRestChoiceKind.PurifyDebuff, effectKey);
            RunProgression.RecordProductEffectConfirmation(
                run,
                run.CurrentNodeId,
                effectKey,
                run.Map != null ? "OfficialRestPurify" : "Rest");
            RecordEvent(run, RunEffectEventKind.FloorDebuffPurified, target.DefinitionId, target.InstanceKey,
                run.Floor, run.CurrentNodeId, causeId ?? $"RestPurify:{run.CurrentNodeId}", 1, 0);
            result = RestPurifyResult.Ok;
            return true;
        }

        /// <summary>저주 카드는 휴식 정화 대상이 아니다 (`RD-10` D04·C02, T10-23). 기회·덱·난수 불변.</summary>
        public static bool TryPurifyCurseCard(RunState run, RunCard curseCard, out RestPurifyResult result)
        {
            result = RestPurifyResult.CurseCardNotPurifiable;
            return false;
        }

        private static bool HasFloorDebuff(RunState run, int floor, string definitionId) =>
            run.FloorDebuffs.Any(d => d.Floor == floor && string.Equals(d.DefinitionId, definitionId, StringComparison.Ordinal));

        private static RunFloorDebuff AddConfirmedFloorDebuff(
            RunState run,
            string definitionId,
            int floor,
            FloorDebuffSourceKind sourceKind,
            string causeId,
            bool purifiable,
            FloorDebuffEffectKind effectKind,
            int value)
        {
            int seq = checked(run.NextFloorDebuffSequence++);
            string runKey = string.IsNullOrWhiteSpace(run.RunId) ? "RUN-UNASSIGNED" : run.RunId;
            var debuff = new RunFloorDebuff(seq, runKey, definitionId, floor, sourceKind, causeId, purifiable, effectKind, value);
            run.FloorDebuffs.Add(debuff);
            RecordEvent(run, RunEffectEventKind.FloorDebuffAcquired, definitionId, debuff.InstanceKey,
                floor, run.CurrentNodeId, causeId, 0, 1);
            return debuff;
        }

        private static void RecordEvent(
            RunState run,
            RunEffectEventKind kind,
            string definitionId,
            string instanceKey,
            int floor,
            string nodeId,
            string causeId,
            int beforeValue,
            int afterValue)
        {
            int seq = checked(run.NextRunEffectEventSequence++);
            run.EffectEvents.Add(new RunEffectEventRecord(
                seq, kind, definitionId, instanceKey, floor, nodeId, causeId, beforeValue, afterValue));
        }
    }
}
