using System;
using System.Collections.Generic;
using System.Linq;

namespace DarkLegion.Core
{
    public enum OfficialRestChoiceKind
    {
        None = 0,
        Heal = 1,
        AcquireBuff = 2,
        PurifyDebuff = 3
    }

    public enum OfficialRestStatus
    {
        Ok = 0,
        RunNotInProgress = 1,
        RunIdMismatch = 2,
        NodeIdMismatch = 3,
        InvalidNodeKind = 4,
        NodeAlreadyCompleted = 5,
        RestChoiceAlreadyConsumed = 6,
        SessionNotFound = 7,
        SessionMismatch = 8,
        InsufficientBuffCandidates = 9,
        InvalidBuffPoolData = 10,
        HealDisabledAtFullHp = 11,
        HealDisabledZeroRequest = 12,
        InvalidBuffChoice = 13,
        BuffGrantFailed = 14,
        DuplicateCauseKey = 15,
        NoPurifiableTarget = 16,
        InvalidPurifyTarget = 17,
        WrongFloorDebuff = 18,
        DebuffNotPurifiable = 19,
        CurseCardNotPurifiable = 20,
        Cancelled = 21
    }

    public sealed class OfficialRestHealPreview
    {
        public int EffectiveMaxHp { get; }
        public int CurrentHp { get; }
        public int Requested { get; }
        public int Actual { get; }
        public int Overheal { get; }
        public bool CanHeal { get; }
        public OfficialRestStatus DisabledReason { get; }

        internal OfficialRestHealPreview(int maxHp, int curHp, int req, int actual, int overheal, bool canHeal, OfficialRestStatus reason)
        {
            EffectiveMaxHp = maxHp;
            CurrentHp = curHp;
            Requested = req;
            Actual = actual;
            Overheal = overheal;
            CanHeal = canHeal;
            DisabledReason = reason;
        }
    }

    public sealed class OfficialRestHealResult
    {
        public string EffectKey { get; }
        public int EffectiveMaxHp { get; }
        public int HpBefore { get; }
        public int HpAfter { get; }
        public int Requested { get; }
        public int Actual { get; }
        public int Overheal { get; }

        internal OfficialRestHealResult(string key, int maxHp, int hpBefore, int hpAfter, int req, int actual, int overheal)
        {
            EffectKey = key;
            EffectiveMaxHp = maxHp;
            HpBefore = hpBefore;
            HpAfter = hpAfter;
            Requested = req;
            Actual = actual;
            Overheal = overheal;
        }
    }

    public sealed class OfficialRestBuffResult
    {
        public string EffectKey { get; }
        public string BuffDefinitionId { get; }
        public RunNodeBuff AcquiredBuff { get; }

        internal OfficialRestBuffResult(string key, string defId, RunNodeBuff buff)
        {
            EffectKey = key;
            BuffDefinitionId = defId;
            AcquiredBuff = buff;
        }
    }

    public sealed class OfficialRestPurifyResult
    {
        public string EffectKey { get; }
        public string PurifiedDefinitionId { get; }
        public int PurifiedInstanceSequence { get; }
        public string PurifiedInstanceKey { get; }

        internal OfficialRestPurifyResult(string key, string defId, int seq, string instanceKey)
        {
            EffectKey = key;
            PurifiedDefinitionId = defId;
            PurifiedInstanceSequence = seq;
            PurifiedInstanceKey = instanceKey;
        }
    }

    /// <summary>노드 단위로 고정되는 공식 휴식 세션 (`RD-11` §4~5, PM-02~03).</summary>
    public sealed class OfficialRestSession
    {
        public string SessionId { get; }
        public string RunId { get; }
        public int Floor { get; }
        public string NodeId { get; }
        public IReadOnlyList<NodeBuffDefinition> BuffCandidates { get; }
        public bool Consumed { get; internal set; }
        public OfficialRestChoiceKind ConsumedChoice { get; internal set; }
        public string ConsumedEffectKey { get; internal set; }

        internal OfficialRestSession(string sessionId, string runId, int floor, string nodeId, IReadOnlyList<NodeBuffDefinition> candidates)
        {
            SessionId = sessionId;
            RunId = runId;
            Floor = floor;
            NodeId = nodeId;
            BuffCandidates = candidates ?? Array.Empty<NodeBuffDefinition>();
        }

        internal void MarkConsumed(OfficialRestChoiceKind choice, string effectKey)
        {
            Consumed = true;
            ConsumedChoice = choice;
            ConsumedEffectKey = effectKey;
        }
    }

    /// <summary>
    /// 공식 MVP 휴식·버프·정화 Core 계약 (`RD-11` §§4~5 U11-5~7·U11-9~10·PM-01~03, `RD-10` B01~B04·D04).
    /// 버프 획득과 층 디버프 정화는 `IMP-026B` <see cref="RunPersistentEffects"/>를,
    /// 유효 최대 HP 및 효과①/완료② 분리는 `IMP-029B` <see cref="RunProgression"/>을 재사용한다.
    /// </summary>
    public static class OfficialRestFlow
    {
        public const int RequiredBuffCandidateCount = 3;
        private const int RestCandidateRollSalt = 100;

        private static readonly IReadOnlyList<NodeBuffDefinition> OfficialBuffPool = Array.AsReadOnly(new[]
        {
            NodeBuffDefinition.OfficialAllyAtk,
            NodeBuffDefinition.OfficialFirstCrystal,
            NodeBuffDefinition.OfficialPlayerShield
        });

        /// <summary>공식 5층 확정 맵 기준 휴식 노드(`NodeKind.Rest`) 여부를 판정한다 (`RD-11` §2·§5).</summary>
        public static bool IsOfficialRestNode(RunState run, string expectedNodeId)
        {
            if (run == null || run.Map == null || string.IsNullOrWhiteSpace(expectedNodeId)) return false;
            if (run.Floor < 1 || run.Floor > 5 || run.Node < 1 || run.Node > RunMap.NodesPerFloor) return false;
            if (!string.Equals(run.CurrentNodeId, expectedNodeId, StringComparison.Ordinal)) return false;
            return run.Map.KindAt(run.Floor, run.Node) == NodeKind.Rest;
        }

        /// <summary>공식 휴식 회복 요청량 = floor(유효 최대 HP × 0.30). 최소 회복량 1을 강제하지 않는다 (`RD-11` §5 PM-01·U11-10).</summary>
        public static int CalculateHealRequest(int effectiveMaxHp) =>
            effectiveMaxHp <= 0 ? 0 : (effectiveMaxHp * 30) / 100;

        /// <summary>휴식 회복 가능 여부 및 요청·실제·초과량을 상태·난수 변경 없이 조회한다 (`RD-11` §5 U11-5·6·10).</summary>
        public static OfficialRestHealPreview PreviewHeal(RunState run)
        {
            if (run == null || run.Outcome != RunOutcome.InProgress || run.CurrentHp <= 0)
                return new OfficialRestHealPreview(0, 0, 0, 0, 0, false, OfficialRestStatus.RunNotInProgress);

            int effectiveMax = ReadOnlyEffectiveMaxHp(run);
            int clampedCurrent = Math.Min(run.CurrentHp, effectiveMax);
            int requested = CalculateHealRequest(effectiveMax);
            if (requested <= 0)
                return new OfficialRestHealPreview(effectiveMax, clampedCurrent, 0, 0, 0, false, OfficialRestStatus.HealDisabledZeroRequest);
            if (clampedCurrent >= effectiveMax)
                return new OfficialRestHealPreview(effectiveMax, clampedCurrent, requested, 0, requested, false, OfficialRestStatus.HealDisabledAtFullHp);

            int missing = effectiveMax - clampedCurrent;
            int actual = Math.Min(requested, missing);
            int overheal = requested - actual;
            return new OfficialRestHealPreview(effectiveMax, clampedCurrent, requested, actual, overheal, true, OfficialRestStatus.Ok);
        }

        /// <summary>현재 층에서 휴식 정화가 가능한 층 디버프 목록을 읽기 전용으로 조회한다 (`RD-10` D04).</summary>
        public static IReadOnlyList<RunFloorDebuff> PurifiableDebuffs(RunState run) =>
            RunPersistentEffects.PurifiableFloorDebuffs(run);

        /// <summary>
        /// 공식 휴식 노드에 진입해 서로 다른 적격 버프 후보 3종을 1회 고정하거나,
        /// 이미 열린 휴식 세션을 난수·기회 소비 없이 재조회한다 (`RD-11` §5 U11-7·PM-02).
        /// </summary>
        public static bool TryEnterOrGetSession(
            RunState run,
            string expectedRunId,
            string expectedNodeId,
            out OfficialRestSession session,
            out OfficialRestStatus status,
            IReadOnlyList<NodeBuffDefinition> buffPool = null)
        {
            session = null;
            if (!ValidateNodeAccess(run, expectedRunId, expectedNodeId, out status))
                return false;

            if (run.TryGetOfficialRestSession(expectedNodeId, out var existing))
            {
                if (existing.Consumed
                    || run.ConsumedRestNodeIds.Contains(expectedNodeId)
                    || run.HasConfirmedNodeEffect(expectedNodeId))
                {
                    status = OfficialRestStatus.RestChoiceAlreadyConsumed;
                    return false;
                }
                session = existing;
                status = OfficialRestStatus.Ok;
                return true;
            }

            if (run.ConsumedRestNodeIds.Contains(expectedNodeId) || run.HasConfirmedNodeEffect(expectedNodeId))
            {
                status = OfficialRestStatus.RestChoiceAlreadyConsumed;
                return false;
            }

            // 적격 버프 후보 3개 검증 (부족·잘못된 정의 시 데이터 오류, 기회·완료·차감·RNG 0; RD-11 PM-02)
            if (!ValidateAndResolveBuffCandidates(run, buffPool, out var fixedCandidates, out status))
                return false;

            string sessionId = $"RestSession:{run.RunId}:{expectedNodeId}";
            var created = new OfficialRestSession(sessionId, run.RunId, run.Floor, expectedNodeId, Array.AsReadOnly(fixedCandidates));
            run.RecordOfficialRestSession(expectedNodeId, created);
            session = created;
            status = OfficialRestStatus.Ok;
            return true;
        }

        /// <summary>
        /// 공식 휴식 플레이어 회복(효과①)을 1회 확정한다 (`RD-11` §5 U11-5·6·10, P03 ①).
        /// 최대 HP 도달·요청량 0·취소·실패 시 HP·기회·노드 상태를 변경하지 않으며, 노드 완료②는 자동 실행하지 않는다.
        /// </summary>
        public static bool TryHeal(
            RunState run,
            string expectedRunId,
            string expectedNodeId,
            string expectedSessionId,
            out OfficialRestHealResult result,
            out OfficialRestStatus status,
            bool cancel = false)
        {
            result = null;
            if (!ValidateActiveSession(run, expectedRunId, expectedNodeId, expectedSessionId, out var session, out status))
                return false;
            if (cancel)
            {
                status = OfficialRestStatus.Cancelled;
                return false;
            }

            // 실패 시 상태 무변경 보장: 먼저 읽기 전용 유효 최대 HP로 회복 가능 여부를 검증한다 (RD-11 §5 U11-6·U11-10)
            int previewMax = ReadOnlyEffectiveMaxHp(run);
            int previewRequested = CalculateHealRequest(previewMax);
            if (previewRequested <= 0)
            {
                status = OfficialRestStatus.HealDisabledZeroRequest;
                return false;
            }
            if (Math.Min(run.CurrentHp, previewMax) >= previewMax)
            {
                status = OfficialRestStatus.HealDisabledAtFullHp;
                return false;
            }

            string effectKey = $"OfficialRest:{run.RunId}:{expectedNodeId}:Heal";
            if (run.HasConfirmedRestCauseKey(effectKey))
            {
                status = OfficialRestStatus.DuplicateCauseKey;
                return false;
            }

            // 유효 회복 확정 시점에만 현재 유효 최대 HP 동기화 후 회복 적용
            RunProgression.RecalculateEffectiveMaxHp(run);
            int effectiveMax = run.MaxHp;
            int requested = CalculateHealRequest(effectiveMax);
            if (requested <= 0)
            {
                status = OfficialRestStatus.HealDisabledZeroRequest;
                return false;
            }
            if (run.CurrentHp >= effectiveMax)
            {
                status = OfficialRestStatus.HealDisabledAtFullHp;
                return false;
            }

            int hpBefore = run.CurrentHp;
            int missing = effectiveMax - hpBefore;
            int actual = Math.Min(requested, missing);
            int overheal = requested - actual;

            run.CurrentHp = hpBefore + actual;
            run.ConsumedRestNodeIds.Add(expectedNodeId);
            run.MarkRestCauseConfirmed(effectKey);
            session.MarkConsumed(OfficialRestChoiceKind.Heal, effectKey);
            RunProgression.RecordProductEffectConfirmation(run, expectedNodeId, effectKey, "OfficialRestHeal");

            result = new OfficialRestHealResult(effectKey, effectiveMax, hpBefore, run.CurrentHp, requested, actual, overheal);
            status = OfficialRestStatus.Ok;
            return true;
        }

        /// <summary>
        /// 공식 휴식 버프 선택(효과①)을 1회 확정한다 (`RD-11` §5 U11-7·PM-02, `RD-10` B01~B04).
        /// 실패·취소 시 기회·버프 목록·원인 키·NodeBuff RNG 스트림 생성 여부와 상태를 전혀 변경하지 않는다.
        /// </summary>
        public static bool TryAcquireBuff(
            RunState run,
            string expectedRunId,
            string expectedNodeId,
            string expectedSessionId,
            string buffDefinitionId,
            out OfficialRestBuffResult result,
            out OfficialRestStatus status,
            BattleRandom durationRngOverride = null,
            bool cancel = false)
        {
            result = null;
            if (!ValidateActiveSession(run, expectedRunId, expectedNodeId, expectedSessionId, out var session, out status))
                return false;
            if (cancel)
            {
                status = OfficialRestStatus.Cancelled;
                return false;
            }
            if (string.IsNullOrWhiteSpace(buffDefinitionId)
                || !session.BuffCandidates.Any(c => string.Equals(c.Id, buffDefinitionId, StringComparison.Ordinal)))
            {
                status = OfficialRestStatus.InvalidBuffChoice;
                return false;
            }
            if (!NodeBuffDefinition.TryGetOfficial(buffDefinitionId, out var buffDef) || buffDef.Value <= 0)
            {
                status = OfficialRestStatus.BuffGrantFailed;
                return false;
            }

            string effectKey = $"OfficialRest:{run.RunId}:{expectedNodeId}:Buff:{buffDefinitionId}";
            if (run.HasConfirmedRestCauseKey(effectKey))
            {
                status = OfficialRestStatus.DuplicateCauseKey;
                return false;
            }

            // 실패 시 RNG 스트림 생성 여부 및 상태 롤백 보장 (IMP-031 PM-CHECK-02 원자성 원칙)
            var buffKey = RngStreamKey.ForNodeBuff(run.Floor, run.StageIndex, salt: 0);
            var streams = run.EnsureRngStreams();
            bool existedBefore = durationRngOverride == null && streams.HasStream(buffKey);
            RngStreamState savedState = default;
            if (existedBefore) streams.TryCaptureState(buffKey, out savedState);
            var buffRng = durationRngOverride ?? streams.Get(buffKey);

            if (!RunPersistentEffects.TryAcquireNodeBuff(run, buffDefinitionId, buffRng, out var acquiredBuff, out _, causeId: effectKey))
            {
                if (durationRngOverride == null)
                {
                    if (existedBefore) streams.RestoreStream(buffKey, savedState);
                    else streams.ResetStream(buffKey);
                }
                status = OfficialRestStatus.BuffGrantFailed;
                return false;
            }

            run.ConsumedRestNodeIds.Add(expectedNodeId);
            run.MarkRestCauseConfirmed(effectKey);
            session.MarkConsumed(OfficialRestChoiceKind.AcquireBuff, effectKey);
            RunProgression.RecordProductEffectConfirmation(run, expectedNodeId, effectKey, "OfficialRestBuff");

            result = new OfficialRestBuffResult(effectKey, buffDefinitionId, acquiredBuff);
            status = OfficialRestStatus.Ok;
            return true;
        }

        /// <summary>
        /// 공식 휴식 층 디버프 1개 정화(효과①)를 실행한다 (`RD-11` §5, `RD-10` D04, `IMP-026B` 재사용).
        /// 정화된 디버프의 기존 원인 키(`AppliedFloorDebuffSettlementKeys`)를 제거하거나 재사용하지 않으며,
        /// 실패·취소·대상 없음 시 휴식 기회를 소비하지 않는다.
        /// </summary>
        public static bool TryPurifyFloorDebuff(
            RunState run,
            string expectedRunId,
            string expectedNodeId,
            string expectedSessionId,
            int targetInstanceSequence,
            out OfficialRestPurifyResult result,
            out OfficialRestStatus status,
            string expectedInstanceKey = null,
            bool cancel = false)
        {
            result = null;
            if (!ValidateActiveSession(run, expectedRunId, expectedNodeId, expectedSessionId, out var session, out status))
                return false;
            if (cancel)
            {
                status = OfficialRestStatus.Cancelled;
                return false;
            }

            if (RunPersistentEffects.PurifiableFloorDebuffs(run).Count == 0)
            {
                status = OfficialRestStatus.NoPurifiableTarget;
                return false;
            }

            var target = run.FloorDebuffs.FirstOrDefault(d => d.InstanceSequence == targetInstanceSequence);
            if (target == null)
            {
                status = OfficialRestStatus.InvalidPurifyTarget;
                return false;
            }
            if (target.Floor != run.Floor)
            {
                status = OfficialRestStatus.WrongFloorDebuff;
                return false;
            }
            if (!target.Purifiable)
            {
                status = OfficialRestStatus.DebuffNotPurifiable;
                return false;
            }
            if (!string.IsNullOrWhiteSpace(expectedInstanceKey)
                && !string.Equals(target.InstanceKey, expectedInstanceKey, StringComparison.Ordinal))
            {
                status = OfficialRestStatus.InvalidPurifyTarget;
                return false;
            }

            string effectKey = $"OfficialRest:{run.RunId}:{expectedNodeId}:Purify:{target.InstanceKey}";
            if (run.HasConfirmedRestCauseKey(effectKey))
            {
                status = OfficialRestStatus.DuplicateCauseKey;
                return false;
            }

            if (!RunPersistentEffects.TryPurifyFloorDebuff(run, targetInstanceSequence, out var purifyRes, causeId: effectKey))
            {
                status = MapPurifyStatus(purifyRes);
                return false;
            }

            run.MarkRestCauseConfirmed(effectKey);
            session.MarkConsumed(OfficialRestChoiceKind.PurifyDebuff, effectKey);

            result = new OfficialRestPurifyResult(effectKey, target.DefinitionId, target.InstanceSequence, target.InstanceKey);
            status = OfficialRestStatus.Ok;
            return true;
        }

        /// <summary>저주 카드는 휴식 정화 대상이 아니다 (`RD-10` D04·C02). 기회·덱·난수 불변.</summary>
        public static bool TryPurifyCurseCard(RunState run, RunCard curseCard, out OfficialRestStatus status)
        {
            RunPersistentEffects.TryPurifyCurseCard(run, curseCard, out _);
            status = OfficialRestStatus.CurseCardNotPurifiable;
            return false;
        }

        private static bool ValidateNodeAccess(RunState run, string expectedRunId, string expectedNodeId, out OfficialRestStatus status)
        {
            if (run == null || run.Outcome != RunOutcome.InProgress || run.CurrentHp <= 0)
            {
                status = OfficialRestStatus.RunNotInProgress;
                return false;
            }
            if (string.IsNullOrWhiteSpace(expectedRunId) || !string.Equals(run.RunId, expectedRunId, StringComparison.Ordinal))
            {
                status = OfficialRestStatus.RunIdMismatch;
                return false;
            }
            if (string.IsNullOrWhiteSpace(expectedNodeId))
            {
                status = OfficialRestStatus.NodeIdMismatch;
                return false;
            }
            if (run.IsNodeCompleted(expectedNodeId))
            {
                status = OfficialRestStatus.NodeAlreadyCompleted;
                return false;
            }
            if (!string.Equals(run.CurrentNodeId, expectedNodeId, StringComparison.Ordinal))
            {
                status = OfficialRestStatus.NodeIdMismatch;
                return false;
            }
            if (!IsOfficialRestNode(run, expectedNodeId))
            {
                status = OfficialRestStatus.InvalidNodeKind;
                return false;
            }
            status = OfficialRestStatus.Ok;
            return true;
        }

        private static bool ValidateActiveSession(
            RunState run,
            string expectedRunId,
            string expectedNodeId,
            string expectedSessionId,
            out OfficialRestSession session,
            out OfficialRestStatus status)
        {
            session = null;
            if (!ValidateNodeAccess(run, expectedRunId, expectedNodeId, out status))
                return false;
            if (!run.TryGetOfficialRestSession(expectedNodeId, out var stored))
            {
                status = OfficialRestStatus.SessionNotFound;
                return false;
            }
            if (string.IsNullOrWhiteSpace(expectedSessionId) || !string.Equals(stored.SessionId, expectedSessionId, StringComparison.Ordinal))
            {
                status = OfficialRestStatus.SessionMismatch;
                return false;
            }
            if (stored.Consumed
                || run.ConsumedRestNodeIds.Contains(expectedNodeId)
                || run.HasConfirmedNodeEffect(expectedNodeId))
            {
                status = OfficialRestStatus.RestChoiceAlreadyConsumed;
                return false;
            }
            session = stored;
            status = OfficialRestStatus.Ok;
            return true;
        }

        private static bool ValidateAndResolveBuffCandidates(
            RunState run,
            IReadOnlyList<NodeBuffDefinition> buffPool,
            out NodeBuffDefinition[] fixedCandidates,
            out OfficialRestStatus status)
        {
            fixedCandidates = null;
            var raw = buffPool ?? OfficialBuffPool;
            if (raw == null)
            {
                status = OfficialRestStatus.InvalidBuffPoolData;
                return false;
            }

            var dedup = new Dictionary<string, NodeBuffDefinition>(StringComparer.Ordinal);
            foreach (var def in raw)
            {
                if (def == null
                    || string.IsNullOrWhiteSpace(def.Id)
                    || !string.Equals(def.PoolId, NodeBuffIds.PoolId, StringComparison.Ordinal)
                    || !NodeBuffDefinition.TryGetOfficial(def.Id, out _))
                {
                    status = OfficialRestStatus.InvalidBuffPoolData;
                    return false;
                }
                if (!dedup.ContainsKey(def.Id)) dedup[def.Id] = def;
            }

            var ordered = dedup.Values.OrderBy(d => d.Id, StringComparer.Ordinal).ToArray();
            if (ordered.Length < RequiredBuffCandidateCount)
            {
                status = OfficialRestStatus.InsufficientBuffCandidates;
                return false;
            }

            if (ordered.Length == RequiredBuffCandidateCount)
            {
                fixedCandidates = ordered;
                status = OfficialRestStatus.Ok;
                return true;
            }

            // 확장 풀(>3종)일 때는 버프 기간 추첨(salt: 0)과 분리된 후보 전용 스트림(salt: 100)으로 서로 다른 3종 고정
            var candidateRng = run.EnsureRngStreams().Get(RngStreamKey.ForNodeBuff(run.Floor, run.StageIndex, RestCandidateRollSalt));
            var remaining = new List<NodeBuffDefinition>(ordered);
            var picked = new NodeBuffDefinition[RequiredBuffCandidateCount];
            for (int i = 0; i < RequiredBuffCandidateCount; i++)
            {
                int idx = candidateRng.Next(0, remaining.Count);
                picked[i] = remaining[idx];
                remaining.RemoveAt(idx);
            }
            fixedCandidates = picked;
            status = OfficialRestStatus.Ok;
            return true;
        }

        private static int ReadOnlyEffectiveMaxHp(RunState run)
        {
            if (!run.MaxHpBaselineInitialized) return Math.Max(1, run.MaxHp);
            int permanentDelta = run.PermanentMaxHpDelta + (run.MaxHp - run.LastComputedMaxHp);
            int tempBonus = 0;
            foreach (var m in run.TemporaryMaxHpModifiers)
            {
                if (m.BoundNodeBuffInstanceId.HasValue
                    && !run.NodeBuffs.Any(b => b.InstanceId.Equals(m.BoundNodeBuffInstanceId.Value)))
                    continue;
                tempBonus += m.Bonus;
            }
            return Math.Max(1, run.BaseMaxHp + permanentDelta + tempBonus);
        }

        private static OfficialRestStatus MapPurifyStatus(RestPurifyResult r)
        {
            switch (r)
            {
                case RestPurifyResult.RunNotInProgress: return OfficialRestStatus.RunNotInProgress;
                case RestPurifyResult.RestChoiceAlreadyConsumed: return OfficialRestStatus.RestChoiceAlreadyConsumed;
                case RestPurifyResult.NoPurifiableTarget: return OfficialRestStatus.NoPurifiableTarget;
                case RestPurifyResult.WrongFloor: return OfficialRestStatus.WrongFloorDebuff;
                case RestPurifyResult.NotPurifiable: return OfficialRestStatus.DebuffNotPurifiable;
                case RestPurifyResult.CurseCardNotPurifiable: return OfficialRestStatus.CurseCardNotPurifiable;
                case RestPurifyResult.Cancelled: return OfficialRestStatus.Cancelled;
                default: return OfficialRestStatus.InvalidPurifyTarget;
            }
        }
    }
}
