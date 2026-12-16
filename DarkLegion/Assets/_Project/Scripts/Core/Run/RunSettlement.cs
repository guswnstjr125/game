using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>런 종료 확정 요청의 결과. <see cref="Confirmed"/>·<see cref="AlreadyConfirmed"/> 외에는 런·통계·시간을 바꾸지 않는다.</summary>
    public enum RunEndStatus
    {
        Confirmed = 0,
        /// <summary>이미 확정된 종료. 같은 확정을 돌려주며 시계를 다시 읽지 않는다 (`RD-13` S02 반복 요청).</summary>
        AlreadyConfirmed = 1,
        InvalidRun = 2,
        RunIdMismatch = 3,
        /// <summary>진행 중이거나 비상 중단된 런. 정상 종료가 아니다 (`RD-13` §4 E03).</summary>
        RunNotEnded = 4,
        /// <summary>HP 0도 런 덱 0장 원인도 확인되지 않은 패배. 임의 분류하지 않는다 (IMP-033B).</summary>
        UnclassifiedDefeat = 5,
        /// <summary>활성 구간이 열려 있는데 종료 시각 기록이 없다. 정상 경로에서는 생기지 않으며, 시계를 읽지 않고 거부한다.</summary>
        ActivePlayOpen = 6
    }

    /// <summary>
    /// 정산 키 (`RD-13` §5 S02: 런 ID + 종료 확정). 종료 확정은 런당 1회이므로 종료 유형과 종료 노드 ID(기존 F#-N# 형식)로 식별한다.
    /// 새 문자열 형식을 만들지 않으며 직렬화 형식은 `RD-19`·IMP-048 책임이다.
    /// </summary>
    public sealed class RunSettlementKey : IEquatable<RunSettlementKey>
    {
        public string RunId { get; }
        public RunOutcome Outcome { get; }
        public string EndNodeId { get; }

        public RunSettlementKey(string runId, RunOutcome outcome, string endNodeId)
        {
            if (string.IsNullOrWhiteSpace(runId)) throw new ArgumentException("run id is required", nameof(runId));
            if (outcome == RunOutcome.InProgress) throw new ArgumentException("an ended outcome is required", nameof(outcome));
            if (string.IsNullOrWhiteSpace(endNodeId)) throw new ArgumentException("end node id is required", nameof(endNodeId));
            RunId = runId;
            Outcome = outcome;
            EndNodeId = endNodeId;
        }

        public bool Equals(RunSettlementKey other) =>
            other != null
            && string.Equals(RunId, other.RunId, StringComparison.Ordinal)
            && Outcome == other.Outcome
            && string.Equals(EndNodeId, other.EndNodeId, StringComparison.Ordinal);

        public override bool Equals(object obj) => Equals(obj as RunSettlementKey);

        public override int GetHashCode()
        {
            unchecked
            {
                int h = StringComparer.Ordinal.GetHashCode(RunId);
                h = h * 31 + (int)Outcome;
                return h * 31 + StringComparer.Ordinal.GetHashCode(EndNodeId);
            }
        }

        public override string ToString() => RunId + "/" + Outcome + "/" + EndNodeId;
    }

    /// <summary>
    /// 런 종료 확정 (`RD-13` §4·§5 S01). 종료 시각에 활성 시간을 닫고 IMP-033B 결과 스냅샷을 고정한 뒤 1회 만든다. 불변.
    /// </summary>
    public sealed class RunEndConfirmation
    {
        public string RunId { get; }
        public RunOutcome Outcome { get; }
        public RunDefeatCause DefeatCause { get; }
        public string DefeatCauseKey { get; }
        public string EndNodeId { get; }
        public RunResultSnapshot Snapshot { get; }
        public RunSettlementKey SettlementKey { get; }

        internal RunEndConfirmation(RunState run, RunResultSnapshot snapshot)
        {
            RunId = run.RunId;
            Outcome = snapshot.Outcome;
            DefeatCause = snapshot.DefeatCause;
            DefeatCauseKey = snapshot.DefeatCauseKey;
            EndNodeId = run.CurrentNodeId;
            Snapshot = snapshot;
            SettlementKey = new RunSettlementKey(RunId, Outcome, EndNodeId);
        }
    }

    /// <summary>
    /// 런 종료 확정 (`RD-13` §4 E01~E03, §5 S01, IMP-033B 순서). 결과가 정해진 순간(<see cref="RunState.Outcome"/>)에 기록된 종료 시각으로
    /// 열린 활성 구간을 닫고(시계를 읽지 않음) <see cref="RunStatisticsFlow.TryCaptureResult"/>로 스냅샷을 고정한다.
    /// 요청이 늦어도 종료 이후 시간은 더해지지 않는다 (PM-CHECK-01). 비상 중단·오류는 런을 끝내지 않으므로 확정하지 않는다.
    /// </summary>
    public static class RunEndFlow
    {
        public static RunEndStatus TryConfirmEnd(RunState run, string expectedRunId, out RunEndConfirmation end)
        {
            end = null;
            if (run == null) return RunEndStatus.InvalidRun;
            if (string.IsNullOrWhiteSpace(expectedRunId) || !string.Equals(run.RunId, expectedRunId, StringComparison.Ordinal))
                return RunEndStatus.RunIdMismatch;
            if (run.EndConfirmation != null)
            {
                end = run.EndConfirmation;
                return RunEndStatus.AlreadyConfirmed;
            }
            if (run.Outcome == RunOutcome.InProgress) return RunEndStatus.RunNotEnded;
            if (string.IsNullOrWhiteSpace(run.CurrentNodeId)) return RunEndStatus.InvalidRun; // 키를 만들 수 없으면 부작용 전에 거부
            if (!RunStatisticsFlow.TryClassifyDefeat(run, out _, out _)) return RunEndStatus.UnclassifiedDefeat;

            if (!run.Statistics.IsSealed && !run.Statistics.TryCloseAtRecordedRunEnd()) return RunEndStatus.ActivePlayOpen;

            var captured = RunStatisticsFlow.TryCaptureResult(run, expectedRunId, out var snapshot);
            if (captured != RunResultSnapshotStatus.Captured && captured != RunResultSnapshotStatus.AlreadyCaptured)
                throw new InvalidOperationException("run end could not capture the result snapshot: " + captured);

            end = new RunEndConfirmation(run, snapshot);
            run.EndConfirmation = end;
            return RunEndStatus.Confirmed;
        }
    }

    /// <summary>
    /// 정상 종료 런의 U13-5 적격 실적 4개 (`RD-13` §7 U13-5·U13-7·U13-8, IMP-048 D02).
    /// 원본은 확정된 <see cref="RunResultSnapshot"/>이며 불변이다. 보스 처치는 전체 적 처치 수에 이미 포함된다.
    /// </summary>
    public sealed class RunSettlementPerformance : IEquatable<RunSettlementPerformance>
    {
        public static readonly RunSettlementPerformance Zero = new RunSettlementPerformance(0, 0, 0, 0);

        public long CompletedNodeCount { get; }
        public long ActivePlayMilliseconds { get; }
        public long EnemyKillCount { get; }
        public long BossKillCount { get; }

        public RunSettlementPerformance(
            long completedNodeCount,
            long activePlayMilliseconds,
            long enemyKillCount,
            long bossKillCount)
        {
            if (completedNodeCount < 0) throw new ArgumentOutOfRangeException(nameof(completedNodeCount), "must be >= 0");
            if (activePlayMilliseconds < 0) throw new ArgumentOutOfRangeException(nameof(activePlayMilliseconds), "must be >= 0");
            if (enemyKillCount < 0) throw new ArgumentOutOfRangeException(nameof(enemyKillCount), "must be >= 0");
            if (bossKillCount < 0) throw new ArgumentOutOfRangeException(nameof(bossKillCount), "must be >= 0");
            if (bossKillCount > enemyKillCount) throw new ArgumentOutOfRangeException(nameof(bossKillCount), "must be <= enemyKillCount");
            CompletedNodeCount = completedNodeCount;
            ActivePlayMilliseconds = activePlayMilliseconds;
            EnemyKillCount = enemyKillCount;
            BossKillCount = bossKillCount;
        }

        public static RunSettlementPerformance FromSnapshot(RunResultSnapshot snapshot)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            return new RunSettlementPerformance(
                snapshot.CompletedNodeCount,
                snapshot.ActivePlayMilliseconds,
                snapshot.EnemyKillCount,
                snapshot.BossKills.Count);
        }

        public static bool TryAdd(RunSettlementPerformance left, RunSettlementPerformance right, out RunSettlementPerformance sum)
        {
            sum = null;
            if (left == null || right == null) return false;
            if (left.CompletedNodeCount > long.MaxValue - right.CompletedNodeCount
                || left.ActivePlayMilliseconds > long.MaxValue - right.ActivePlayMilliseconds
                || left.EnemyKillCount > long.MaxValue - right.EnemyKillCount
                || left.BossKillCount > long.MaxValue - right.BossKillCount)
            {
                return false;
            }
            sum = new RunSettlementPerformance(
                left.CompletedNodeCount + right.CompletedNodeCount,
                left.ActivePlayMilliseconds + right.ActivePlayMilliseconds,
                left.EnemyKillCount + right.EnemyKillCount,
                left.BossKillCount + right.BossKillCount);
            return true;
        }

        public bool Equals(RunSettlementPerformance other) =>
            other != null
            && CompletedNodeCount == other.CompletedNodeCount
            && ActivePlayMilliseconds == other.ActivePlayMilliseconds
            && EnemyKillCount == other.EnemyKillCount
            && BossKillCount == other.BossKillCount;

        public override bool Equals(object obj) => Equals(obj as RunSettlementPerformance);

        public override int GetHashCode()
        {
            unchecked
            {
                int h = CompletedNodeCount.GetHashCode();
                h = h * 31 + ActivePlayMilliseconds.GetHashCode();
                h = h * 31 + EnemyKillCount.GetHashCode();
                return h * 31 + BossKillCount.GetHashCode();
            }
        }
    }

    /// <summary>
    /// 이번 런이 프로필 기록에 넘기는 논리 차분 (`RD-13` §7 U13-5·T13-27, PM-05 입력). 메타 재화·점수·성장 항목은 없다 (T13-28).
    /// 기록·해금·업적 평가는 IMP-034A/B가 이 값으로 한다.
    /// </summary>
    public sealed class RunSettlementRecordDiff
    {
        public RunOutcome Outcome { get; }
        /// <summary>정상 승리만 true. 승리 전용 기록을 분리한다.</summary>
        public bool IsVictoryRecord { get; }
        public RunDefeatCause DefeatCause { get; }
        public string ClassId { get; }
        public string DifficultyId { get; }
        /// <summary>노드를 모두 정상 완료한 층. 미완료 층은 제외한다 (T13-27).</summary>
        public IReadOnlyList<int> NormallyCompletedFloors { get; }
        /// <summary>이번 런의 U13-5 적격 실적 4개 (IMP-048 D02).</summary>
        public RunSettlementPerformance Performance { get; }

        internal RunSettlementRecordDiff(RunState run, RunResultSnapshot snapshot)
        {
            Outcome = snapshot.Outcome;
            IsVictoryRecord = snapshot.Outcome == RunOutcome.Victory;
            DefeatCause = snapshot.DefeatCause;
            ClassId = snapshot.ClassId;
            DifficultyId = snapshot.DifficultyId;
            var completed = new HashSet<string>(snapshot.CompletedNodeIds, StringComparer.Ordinal);
            var floors = new List<int>();
            for (int floor = 1; floor <= run.LastFloor; floor++)
            {
                bool all = true;
                for (int node = 1; node <= RunMap.NodesPerFloor && all; node++)
                    all = completed.Contains(RunState.NodeId(floor, node));
                if (all) floors.Add(floor);
            }
            NormallyCompletedFloors = new ReadOnlyCollection<int>(floors);
            Performance = RunSettlementPerformance.FromSnapshot(snapshot);
        }
    }

    /// <summary>확정된 정산 대상 (`RD-19` §7 SAVE-P2 1단계). 키·스냅샷·기록 차분. 불변.</summary>
    public sealed class RunSettlementTarget
    {
        public RunSettlementKey Key { get; }
        public RunResultSnapshot Snapshot { get; }
        public RunSettlementRecordDiff RecordDiff { get; }

        internal RunSettlementTarget(RunState run, RunEndConfirmation end)
        {
            Key = end.SettlementKey;
            Snapshot = end.Snapshot;
            RecordDiff = new RunSettlementRecordDiff(run, end.Snapshot);
        }
    }

    /// <summary>프로필 반영 결과: 이번 정산으로 새로 확정된 해금·업적 ID 및 U13-5 적격 실적. 분리된 읽기 전용 사본.</summary>
    public sealed class RunSettlementApplication
    {
        public IReadOnlyList<string> NewUnlockIds { get; }
        public IReadOnlyList<string> NewAchievementIds { get; }
        public RunSettlementPerformance Performance { get; }

        public RunSettlementApplication(
            IEnumerable<string> newUnlockIds,
            IEnumerable<string> newAchievementIds,
            RunSettlementPerformance performance = null)
        {
            NewUnlockIds = Array.AsReadOnly((newUnlockIds ?? Enumerable.Empty<string>()).ToArray());
            NewAchievementIds = Array.AsReadOnly((newAchievementIds ?? Enumerable.Empty<string>()).ToArray());
            Performance = performance ?? RunSettlementPerformance.Zero;
        }
    }

    /// <summary>
    /// 프로필 쪽 정산 반영 경계 (`RD-19` §7 SAVE-P2 3·4단계). 구현은 기록·해금·업적과 정산 완료 키를 한 경계에서 반영하고,
    /// 실패하면 아무것도 반영하지 않는다. 기록 평가는 IMP-034A/B, 원자적 파일 기록과 복구는 IMP-048 책임이다.
    /// </summary>
    public interface IRunSettlementProfile
    {
        /// <summary>이 키의 정산이 이미 프로필에 반영됐으면 그때 확정한 신규 목록을 돌려준다 (재지급 없는 재개).</summary>
        bool TryGetApplied(RunSettlementKey key, out RunSettlementApplication applied);

        /// <summary>정산 대상을 1회 반영한다. false면 부분 반영 없이 실패다.</summary>
        bool TryApply(RunSettlementTarget target, out RunSettlementApplication applied);
    }

    /// <summary>정산 영수증 (`RD-13` §5 S02): 종료 키, 스냅샷 참조, 확정 기록 차분, U13-5 실적, 신규 해금·업적 ID, 완료 상태. 불변.</summary>
    public sealed class RunSettlementReceipt
    {
        public RunSettlementKey Key { get; }
        public RunResultSnapshot Snapshot { get; }
        public RunSettlementRecordDiff RecordDiff { get; }
        public RunSettlementPerformance Performance { get; }
        public IReadOnlyList<string> NewUnlockIds { get; }
        public IReadOnlyList<string> NewAchievementIds { get; }
        /// <summary>프로필 반영 완료. 영수증은 반영이 끝난 정산에만 만든다.</summary>
        public bool IsProfileApplied { get; }

        internal RunSettlementReceipt(RunSettlementTarget target, RunSettlementApplication applied)
        {
            Key = target.Key;
            Snapshot = target.Snapshot;
            RecordDiff = target.RecordDiff;
            Performance = applied.Performance ?? target.RecordDiff.Performance;
            NewUnlockIds = Array.AsReadOnly(applied.NewUnlockIds.ToArray());
            NewAchievementIds = Array.AsReadOnly(applied.NewAchievementIds.ToArray());
            IsProfileApplied = true;
        }
    }

    public enum RunSettlementStatus
    {
        /// <summary>정산 대상을 확정해 미완료 정산으로 두었다.</summary>
        Pending = 0,
        /// <summary>같은 런의 미완료 정산이 이미 있다. 기존 대상을 돌려준다.</summary>
        AlreadyPending = 1,
        Settled = 2,
        /// <summary>이미 끝난 정산. 같은 영수증을 돌려주며 다시 반영하지 않는다.</summary>
        AlreadySettled = 3,
        InvalidRequest = 4,
        RunIdMismatch = 5,
        /// <summary>정상 종료가 확정되지 않은 런 (진행 중·비상 중단·오류). 정산하지 않는다.</summary>
        RunNotEnded = 6,
        /// <summary>다른 런의 미완료 정산이 있다. 덮어쓰지 않는다.</summary>
        OtherSettlementPending = 7,
        NothingPending = 8,
        /// <summary>미완료 정산의 키와 다르다 (다른 런·이전 런의 요청).</summary>
        SettlementKeyMismatch = 9,
        /// <summary>프로필 반영 실패. 미완료 정산을 그대로 두며 같은 키로 재시도한다.</summary>
        ProfileApplyFailed = 10
    }

    /// <summary>
    /// 정산 진행 상태의 메모리 표현 (미완료 대상 1건 + 완료 영수증). 파일 기록·복원은 IMP-048이 이 경계 위에 만든다.
    /// 상태는 <see cref="RunSettlementFlow"/>만 바꾼다.
    /// </summary>
    public sealed class RunSettlementLedger
    {
        private readonly Dictionary<string, RunSettlementReceipt> _receipts = new Dictionary<string, RunSettlementReceipt>(StringComparer.Ordinal);

        public RunSettlementTarget PendingTarget { get; private set; }
        public bool HasPendingSettlement => PendingTarget != null;
        public string PendingSettlementRunId => PendingTarget?.Key.RunId;
        public string LastSettledRunId { get; private set; }

        public bool TryGetReceipt(string runId, out RunSettlementReceipt receipt)
        {
            receipt = null;
            return runId != null && _receipts.TryGetValue(runId, out receipt);
        }

        public bool IsRunSettled(string runId) => runId != null && _receipts.ContainsKey(runId);

        internal void SetPending(RunSettlementTarget target) => PendingTarget = target;

        internal void Complete(RunSettlementReceipt receipt)
        {
            _receipts[receipt.Key.RunId] = receipt;
            LastSettledRunId = receipt.Key.RunId;
            PendingTarget = null;
        }
    }

    /// <summary>
    /// 정산 1회 계약 (`RD-13` §5 S01·S02, `RD-19` §7 SAVE-P2). 대상 확정 → 키 확인 → 프로필 반영(경계 뒤) → 영수증.
    /// 반복 요청은 같은 결과, 실패는 부분 변경 없이 같은 키로 재개, 미완료 정산은 다른 런이 덮지 못한다.
    /// </summary>
    public static class RunSettlementFlow
    {
        public static RunSettlementStatus TryBegin(RunSettlementLedger ledger, RunState run, string expectedRunId, out RunSettlementTarget target)
        {
            target = null;
            if (ledger == null || run == null) return RunSettlementStatus.InvalidRequest;
            if (string.IsNullOrWhiteSpace(expectedRunId) || !string.Equals(run.RunId, expectedRunId, StringComparison.Ordinal))
                return RunSettlementStatus.RunIdMismatch;
            if (run.EndConfirmation == null) return RunSettlementStatus.RunNotEnded;
            var key = run.EndConfirmation.SettlementKey;
            // 같은 런 ID라도 종료 확정(키)이 다르면 반복 요청이 아니다 (PM-CHECK-03). 키 판정은 TryComplete와 같다.
            if (ledger.TryGetReceipt(run.RunId, out var receipt))
                return receipt.Key.Equals(key) ? RunSettlementStatus.AlreadySettled : RunSettlementStatus.SettlementKeyMismatch;
            if (ledger.HasPendingSettlement)
            {
                if (!string.Equals(ledger.PendingSettlementRunId, run.RunId, StringComparison.Ordinal))
                    return RunSettlementStatus.OtherSettlementPending;
                if (!ledger.PendingTarget.Key.Equals(key)) return RunSettlementStatus.SettlementKeyMismatch;
                target = ledger.PendingTarget;
                return RunSettlementStatus.AlreadyPending;
            }

            target = new RunSettlementTarget(run, run.EndConfirmation);
            ledger.SetPending(target);
            return RunSettlementStatus.Pending;
        }

        public static RunSettlementStatus TryComplete(RunSettlementLedger ledger, IRunSettlementProfile profile, RunSettlementKey key, out RunSettlementReceipt receipt)
        {
            receipt = null;
            if (ledger == null || profile == null || key == null) return RunSettlementStatus.InvalidRequest;
            if (ledger.TryGetReceipt(key.RunId, out var existing))
            {
                if (!existing.Key.Equals(key)) return RunSettlementStatus.SettlementKeyMismatch;
                receipt = existing;
                return RunSettlementStatus.AlreadySettled;
            }
            var target = ledger.PendingTarget;
            if (target == null) return RunSettlementStatus.NothingPending;
            if (!target.Key.Equals(key)) return RunSettlementStatus.SettlementKeyMismatch;

            if (profile.TryGetApplied(key, out var applied) && applied != null)
            {
                // 동일 정산 키에 상충하는 Performance가 들어오면 재지급·덮어쓰기 없이 거부한다 (IMP-048 D05·D07).
                if (applied.Performance != null && target.RecordDiff?.Performance != null
                    && !applied.Performance.Equals(target.RecordDiff.Performance))
                {
                    return RunSettlementStatus.SettlementKeyMismatch;
                }
            }
            else
            {
                if (!profile.TryApply(target, out applied) || applied == null)
                    return RunSettlementStatus.ProfileApplyFailed;
            }
            receipt = new RunSettlementReceipt(target, applied);
            ledger.Complete(receipt);
            return RunSettlementStatus.Settled;
        }
    }
}
