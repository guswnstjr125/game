using System;
using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    public enum NodeEffectConfirmStatus
    {
        Ok = 0,
        RunNotInProgress = 1,
        RunIdMismatch = 2,
        NodeIdMismatch = 3,
        NodeAlreadyCompleted = 4,
        InvalidEffectId = 5,
        AlreadyConfirmedSameEffect = 6,
        AlreadyConfirmedOtherEffect = 7,
        CancelledOrFailed = 8
    }

    public enum NodeCompleteStatus
    {
        Ok = 0,
        RunNotInProgress = 1,
        RunIdMismatch = 2,
        NodeIdMismatch = 3,
        EffectNotConfirmed = 4,
        AlreadyCompleted = 5,
        InvalidNodeId = 6
    }

    /// <summary>노드 효과 확정(①) 기록 (`RD-11` P03 ①).</summary>
    public sealed class NodeEffectConfirmation
    {
        public string RunId { get; }
        public int Floor { get; }
        public string NodeId { get; }
        public string EffectId { get; }
        public string SourceTag { get; }
        public string ConfirmationKey { get; }

        public NodeEffectConfirmation(
            string runId,
            int floor,
            string nodeId,
            string effectId,
            string sourceTag,
            string confirmationKey)
        {
            RunId = runId;
            Floor = floor;
            NodeId = nodeId;
            EffectId = effectId;
            SourceTag = sourceTag;
            ConfirmationKey = confirmationKey;
        }
    }

    /// <summary>노드 완료(②) 및 층 이동 결과 (`RD-11` P03 ②, F01~F03).</summary>
    public sealed class NodeCompletionResult
    {
        public NodeCompleteStatus Status { get; }
        public string CompletedNodeId { get; }
        public int CompletedFloor { get; }
        public int NextFloor { get; }
        public string NextNodeId { get; }
        public bool FloorTransitioned { get; }
        public string FloorTransitionKey { get; }
        public int MaxHpBefore { get; }
        public int MaxHpAfter { get; }
        public int CurrentHpBefore { get; }
        public int CurrentHpAfter { get; }
        public bool FullHealApplied { get; }
        public bool RunWon { get; }
        public bool BuffsDecremented { get; }

        public NodeCompletionResult(
            NodeCompleteStatus status,
            string completedNodeId = null,
            int completedFloor = 0,
            int nextFloor = 0,
            string nextNodeId = null,
            bool floorTransitioned = false,
            string floorTransitionKey = null,
            int maxHpBefore = 0,
            int maxHpAfter = 0,
            int currentHpBefore = 0,
            int currentHpAfter = 0,
            bool fullHealApplied = false,
            bool runWon = false,
            bool buffsDecremented = false)
        {
            Status = status;
            CompletedNodeId = completedNodeId;
            CompletedFloor = completedFloor;
            NextFloor = nextFloor;
            NextNodeId = nextNodeId;
            FloorTransitioned = floorTransitioned;
            FloorTransitionKey = floorTransitionKey;
            MaxHpBefore = maxHpBefore;
            MaxHpAfter = maxHpAfter;
            CurrentHpBefore = currentHpBefore;
            CurrentHpAfter = currentHpAfter;
            FullHealApplied = fullHealApplied;
            RunWon = runWon;
            BuffsDecremented = buffsDecremented;
        }
    }

    /// <summary>최대 HP 재계산 및 상한 보정 결과 (`RD-11` F02, U11-9).</summary>
    public sealed class MaxHpRecalculationResult
    {
        public int MaxHpBefore { get; }
        public int MaxHpAfter { get; }
        public int CurrentHpBefore { get; }
        public int CurrentHpAfter { get; }
        public bool WasClamped { get; }

        public MaxHpRecalculationResult(int maxHpBefore, int maxHpAfter, int currentHpBefore, int currentHpAfter, bool wasClamped)
        {
            MaxHpBefore = maxHpBefore;
            MaxHpAfter = maxHpAfter;
            CurrentHpBefore = currentHpBefore;
            CurrentHpAfter = currentHpAfter;
            WasClamped = wasClamped;
        }
    }

    /// <summary>층 이동 또는 연결 버프 만료 시 제거되는 임시 최대 HP 수정치 (`RD-11` F02).</summary>
    public sealed class RunTemporaryMaxHpModifier
    {
        public string ModifierId { get; }
        public int Bonus { get; }
        public int ScopeFloor { get; }
        public RunInstanceId? BoundNodeBuffInstanceId { get; }

        public RunTemporaryMaxHpModifier(string modifierId, int bonus, int scopeFloor, RunInstanceId? boundNodeBuffInstanceId = null)
        {
            if (string.IsNullOrWhiteSpace(modifierId)) throw new ArgumentException("modifierId must not be empty", nameof(modifierId));
            ModifierId = modifierId;
            Bonus = bonus;
            ScopeFloor = scopeFloor;
            BoundNodeBuffInstanceId = boundNodeBuffInstanceId;
        }
    }

    /// <summary>
    /// 노드 효과 확정(①)·노드 완료(②) 분리, 중복 완료 방지, 최대 HP 재계산 및 층 이동 계약 (`RD-11` §§4·6·7, `RD-10` B03·D02).
    /// 기존 `RunPersistentEffects.ProcessNodeCompletion`·`ProcessFloorTransition`을 재사용한다.
    /// </summary>
    public static class RunProgression
    {
        private static string EffectiveRunKey(RunState run) =>
            string.IsNullOrWhiteSpace(run?.RunId) ? "RUN-UNASSIGNED" : run.RunId;

        internal static string NodeKey(RunState run, string nodeId) =>
            $"{EffectiveRunKey(run)}:{nodeId}";

        internal static string FloorTransitionKey(RunState run, int fromFloor, int toFloor) =>
            $"{EffectiveRunKey(run)}:FloorTransition:{fromFloor}->{toFloor}";

        /// <summary>
        /// 현재 노드의 효과 확정(①)을 기록한다 (`RD-11` P03 ①).
        /// 노드를 자동 완료하거나 이동시키지 않으며, 실패·취소 시 상태를 바꾸지 않는다.
        /// </summary>
        public static bool TryConfirmNodeEffect(
            RunState run,
            string expectedRunId,
            string expectedNodeId,
            string effectId,
            out NodeEffectConfirmation confirmation,
            out NodeEffectConfirmStatus status,
            string sourceTag = null,
            bool effectSucceeded = true)
        {
            confirmation = null;
            if (run == null || run.Outcome != RunOutcome.InProgress || run.CurrentHp <= 0)
            {
                status = NodeEffectConfirmStatus.RunNotInProgress;
                return false;
            }
            if (string.IsNullOrWhiteSpace(expectedRunId) || !string.Equals(run.RunId, expectedRunId, StringComparison.Ordinal))
            {
                status = NodeEffectConfirmStatus.RunIdMismatch;
                return false;
            }
            if (string.IsNullOrWhiteSpace(expectedNodeId))
            {
                status = NodeEffectConfirmStatus.NodeIdMismatch;
                return false;
            }
            if (run.IsNodeCompleted(expectedNodeId))
            {
                status = NodeEffectConfirmStatus.NodeAlreadyCompleted;
                return false;
            }
            if (!string.Equals(run.CurrentNodeId, expectedNodeId, StringComparison.Ordinal))
            {
                status = NodeEffectConfirmStatus.NodeIdMismatch;
                return false;
            }
            if (string.IsNullOrWhiteSpace(effectId))
            {
                status = NodeEffectConfirmStatus.InvalidEffectId;
                return false;
            }
            if (!effectSucceeded)
            {
                status = NodeEffectConfirmStatus.CancelledOrFailed;
                return false;
            }

            if (run.TryGetConfirmedNodeEffect(expectedNodeId, out var existing))
            {
                confirmation = existing;
                status = string.Equals(existing.EffectId, effectId, StringComparison.Ordinal)
                    ? NodeEffectConfirmStatus.AlreadyConfirmedSameEffect
                    : NodeEffectConfirmStatus.AlreadyConfirmedOtherEffect;
                return false;
            }

            string key = $"{NodeKey(run, expectedNodeId)}:{effectId}";
            confirmation = new NodeEffectConfirmation(
                EffectiveRunKey(run),
                run.Floor,
                expectedNodeId,
                effectId,
                sourceTag ?? string.Empty,
                key);
            run.RecordNodeEffectConfirmation(expectedNodeId, confirmation);
            status = NodeEffectConfirmStatus.Ok;
            return true;
        }

        /// <summary>기존 보상·이벤트·휴식 제품 경로에서 효과 확정 ①을 안전하게 기록한다 (이미 확정·불일치 시 무시).</summary>
        internal static void RecordProductEffectConfirmation(RunState run, string nodeId, string effectId, string sourceTag)
        {
            if (run == null || run.Outcome != RunOutcome.InProgress) return;
            string targetNodeId = string.IsNullOrWhiteSpace(nodeId) ? run.CurrentNodeId : nodeId;
            if (!string.Equals(run.CurrentNodeId, targetNodeId, StringComparison.Ordinal)) return;
            if (run.IsNodeCompleted(targetNodeId) || run.HasConfirmedNodeEffect(targetNodeId)) return;

            string key = $"{NodeKey(run, targetNodeId)}:{effectId}";
            var conf = new NodeEffectConfirmation(
                EffectiveRunKey(run),
                run.Floor,
                targetNodeId,
                effectId,
                sourceTag ?? string.Empty,
                key);
            run.RecordNodeEffectConfirmation(targetNodeId, conf);
        }

        /// <summary>
        /// 효과 확정(①) 이후 명시적 노드 완료(②) 및 필요 시 층 이동·최종 승리를 실행한다 (`RD-11` P02·P03·F01~F03).
        /// 런 ID·대상 노드 ID·중복 완료·효과 확정을 검증하며, 실패 시 상태를 전혀 바꾸지 않는다.
        /// </summary>
        public static bool TryCompleteNode(
            RunState run,
            string expectedRunId,
            string expectedNodeId,
            out NodeCompletionResult result)
        {
            if (run == null || run.Outcome != RunOutcome.InProgress || run.CurrentHp <= 0)
            {
                result = new NodeCompletionResult(NodeCompleteStatus.RunNotInProgress);
                return false;
            }
            if (string.IsNullOrWhiteSpace(expectedRunId) || !string.Equals(run.RunId, expectedRunId, StringComparison.Ordinal))
            {
                result = new NodeCompletionResult(NodeCompleteStatus.RunIdMismatch);
                return false;
            }
            if (string.IsNullOrWhiteSpace(expectedNodeId))
            {
                result = new NodeCompletionResult(NodeCompleteStatus.InvalidNodeId);
                return false;
            }
            if (run.IsNodeCompleted(expectedNodeId))
            {
                result = new NodeCompletionResult(NodeCompleteStatus.AlreadyCompleted, completedNodeId: expectedNodeId);
                return false;
            }
            if (!string.Equals(run.CurrentNodeId, expectedNodeId, StringComparison.Ordinal))
            {
                result = new NodeCompletionResult(NodeCompleteStatus.NodeIdMismatch);
                return false;
            }
            if (!run.HasConfirmedNodeEffect(expectedNodeId))
            {
                result = new NodeCompletionResult(NodeCompleteStatus.EffectNotConfirmed);
                return false;
            }

            result = CompleteNodeCore(run, expectedNodeId);
            return result.Status == NodeCompleteStatus.Ok;
        }

        /// <summary>기존 레거시 <see cref="RunFlow.CompleteNode"/> 호출 경로 호환 진입점.</summary>
        internal static NodeCompletionResult CompleteCurrentNodeLegacy(RunState run)
        {
            if (run == null) throw new ArgumentNullException(nameof(run));
            if (run.Outcome != RunOutcome.InProgress || run.CurrentHp <= 0)
                throw new InvalidOperationException($"run is over ({run.Outcome}, hp={run.CurrentHp})");

            string completingNodeId = run.CurrentNodeId;
            if (run.IsNodeCompleted(completingNodeId))
                return new NodeCompletionResult(NodeCompleteStatus.AlreadyCompleted, completedNodeId: completingNodeId);

            return CompleteNodeCore(run, completingNodeId);
        }

        private static NodeCompletionResult CompleteNodeCore(RunState run, string completingNodeId)
        {
            run.SyncMaxHpBaseline();
            int previousFloor = run.Floor;
            int maxHpBefore = run.MaxHp;
            int currentHpBefore = run.CurrentHp;

            // 1) 노드 완료 키 기록 (중복 완료·중복 이동 방지)
            run.MarkNodeProgressionCompleted(completingNodeId);
            if (run.UsesLegacyProgress && run.Node == RunMap.NodesPerFloor && !run.MetaProgress.ClearedFloors.Contains(run.Floor))
                run.MetaProgress.ClearedFloors.Add(run.Floor);
            if (!run.VisitedNodeIds.Contains(completingNodeId))
                run.VisitedNodeIds.Add(completingNodeId);

            // 2) 기존 노드 버프 1회 차감·만료 (IMP-026B 재사용)
            bool buffsDecremented = RunPersistentEffects.ProcessNodeCompletion(run, completingNodeId);

            // 3) 만료된 노드 버프에 연결된 임시 최대 HP 수정치 제거 및 U11-9 상한 보정 (회복·피해 트리거 0)
            RecalculateEffectiveMaxHp(run);

            // 4) 레거시 융합 충전 (+1, 노드 3·6·9, 상한 3). 공식 런에는 없는 규칙이다
            if (run.UsesLegacyProgress && RunMap.GivesFusionCharge(run.Node))
                run.FusionCharge = Math.Min(RunSave.LegacyMaxFusionCharge, run.FusionCharge + 1);

            // 5-A) 층 내부 일반 이동
            if (run.Node < RunMap.NodesPerFloor)
            {
                run.StageIndex++;
                return new NodeCompletionResult(
                    NodeCompleteStatus.Ok,
                    completedNodeId: completingNodeId,
                    completedFloor: previousFloor,
                    nextFloor: run.Floor,
                    nextNodeId: run.CurrentNodeId,
                    floorTransitioned: false,
                    floorTransitionKey: null,
                    maxHpBefore: maxHpBefore,
                    maxHpAfter: run.MaxHp,
                    currentHpBefore: currentHpBefore,
                    currentHpAfter: run.CurrentHp,
                    fullHealApplied: false,
                    runWon: false,
                    buffsDecremented: buffsDecremented);
            }

            // 5-B) 마지막 층(5층, 레거시 2층) 보스 완료 -> 최종 승리 (6층 없음, 층 이동 회복 없음, RD-11 F03)
            if (run.Floor >= run.LastFloor)
            {
                run.Outcome = RunOutcome.Victory;
                return new NodeCompletionResult(
                    NodeCompleteStatus.Ok,
                    completedNodeId: completingNodeId,
                    completedFloor: previousFloor,
                    nextFloor: run.Floor,
                    nextNodeId: run.CurrentNodeId,
                    floorTransitioned: false,
                    floorTransitionKey: null,
                    maxHpBefore: maxHpBefore,
                    maxHpAfter: run.MaxHp,
                    currentHpBefore: currentHpBefore,
                    currentHpAfter: run.CurrentHp,
                    fullHealApplied: false,
                    runWon: true,
                    buffsDecremented: buffsDecremented);
            }

            // 5-C) 1~4층 보스 완료 -> RD-11 F01 순서:
            // ④ 보스 노드 완료·차감(위 완료) -> ⑤ 이전 층 버프·디버프 전부 제거 -> ⑥ 유효 최대 HP 확정 -> ⑦ 완전 회복(1회) -> ⑧ 다음 층 노드 1 진입
            int nextFloor = previousFloor + 1;
            string transitionKey = FloorTransitionKey(run, previousFloor, nextFloor);

            RunPersistentEffects.ProcessFloorTransition(run, previousFloor, nextFloor);
            run.ClearTemporaryMaxHpModifiersForFloor(previousFloor);
            RecalculateEffectiveMaxHp(run);

            bool fullHealApplied = false;
            if (run.MarkFloorHealApplied(transitionKey))
            {
                run.CurrentHp = run.MaxHp;
                fullHealApplied = true;
            }

            run.Floor = nextFloor;
            run.StageIndex = 0;

            return new NodeCompletionResult(
                NodeCompleteStatus.Ok,
                completedNodeId: completingNodeId,
                completedFloor: previousFloor,
                nextFloor: run.Floor,
                nextNodeId: run.CurrentNodeId,
                floorTransitioned: true,
                floorTransitionKey: transitionKey,
                maxHpBefore: maxHpBefore,
                maxHpAfter: run.MaxHp,
                currentHpBefore: currentHpBefore,
                currentHpAfter: run.CurrentHp,
                fullHealApplied: fullHealApplied,
                runWon: false,
                buffsDecremented: buffsDecremented);
        }

        /// <summary>
        /// 영구 최대 HP 변경을 적용하고 U11-9 상한 보정(`CurrentHp = min(CurrentHp, MaxHp)`)을 수행한다 (`RD-11` F02).
        /// 증가만으로 현재 HP가 늘어나지 않으며, 회복·피해 트리거를 발행하지 않는다.
        /// </summary>
        public static MaxHpRecalculationResult ApplyPermanentMaxHpDelta(RunState run, int delta)
        {
            if (run == null) throw new ArgumentNullException(nameof(run));
            run.SyncMaxHpBaseline();
            int maxBefore = run.MaxHp;
            int curBefore = run.CurrentHp;

            run.PermanentMaxHpDelta += delta;
            return ApplyComputedMaxHp(run, maxBefore, curBefore);
        }

        /// <summary>
        /// 층 종료 또는 연결된 노드 버프 만료 시 제거되는 임시 최대 HP 수정치를 추가하고 유효 최대 HP를 재계산한다 (`RD-11` F02).
        /// </summary>
        public static bool TryAddTemporaryMaxHpModifier(
            RunState run,
            string modifierId,
            int bonus,
            out MaxHpRecalculationResult result,
            RunInstanceId? boundNodeBuffInstanceId = null)
        {
            if (run == null || run.Outcome != RunOutcome.InProgress || run.CurrentHp <= 0 || string.IsNullOrWhiteSpace(modifierId) || bonus == 0)
            {
                result = new MaxHpRecalculationResult(run?.MaxHp ?? 0, run?.MaxHp ?? 0, run?.CurrentHp ?? 0, run?.CurrentHp ?? 0, false);
                return false;
            }
            if (boundNodeBuffInstanceId.HasValue
                && !run.NodeBuffs.Any(b => b.InstanceId.Equals(boundNodeBuffInstanceId.Value)))
            {
                result = new MaxHpRecalculationResult(run.MaxHp, run.MaxHp, run.CurrentHp, run.CurrentHp, false);
                return false;
            }
            run.SyncMaxHpBaseline();
            if (run.HasOrRetiredTemporaryMaxHpModifier(modifierId))
            {
                result = new MaxHpRecalculationResult(run.MaxHp, run.MaxHp, run.CurrentHp, run.CurrentHp, false);
                return false;
            }

            int maxBefore = run.MaxHp;
            int curBefore = run.CurrentHp;
            run.AddTemporaryMaxHpModifier(new RunTemporaryMaxHpModifier(modifierId, bonus, run.Floor, boundNodeBuffInstanceId));
            result = ApplyComputedMaxHp(run, maxBefore, curBefore);
            return true;
        }

        /// <summary>
        /// 만료된 연결 버프 수정치를 정리하고 유효 최대 HP(`max(1, BaseMaxHp + PermanentMaxHpDelta + 활성 임시 수정치 합)`)를 재계산한다 (`RD-11` F02, U11-9).
        /// </summary>
        public static MaxHpRecalculationResult RecalculateEffectiveMaxHp(RunState run)
        {
            if (run == null) throw new ArgumentNullException(nameof(run));
            run.SyncMaxHpBaseline();
            int maxBefore = run.MaxHp;
            int curBefore = run.CurrentHp;

            run.PruneExpiredBoundTemporaryMaxHpModifiers();
            return ApplyComputedMaxHp(run, maxBefore, curBefore);
        }

        private static MaxHpRecalculationResult ApplyComputedMaxHp(RunState run, int maxBefore, int curBefore)
        {
            int tempBonus = 0;
            var mods = run.TemporaryMaxHpModifiers;
            for (int i = 0; i < mods.Count; i++)
                tempBonus += mods[i].Bonus;

            int effectiveMax = Math.Max(1, run.BaseMaxHp + run.PermanentMaxHpDelta + tempBonus);
            run.MaxHp = effectiveMax;
            run.LastComputedMaxHp = effectiveMax;

            bool clamped = run.CurrentHp > effectiveMax;
            if (clamped)
                run.CurrentHp = effectiveMax;

            return new MaxHpRecalculationResult(maxBefore, effectiveMax, curBefore, run.CurrentHp, clamped);
        }
    }
}
