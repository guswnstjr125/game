using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>
    /// 런 플레이 시간용 단조 시간 공급자 (`RD-13` §6.2 U13-8). 게임 RNG와 분리된 정수 밀리초를 준다.
    /// 실제 Unity 생명주기·백그라운드 연결은 후속 Issue가 이 공급자와 활성 구간 호출로 맞춘다.
    /// </summary>
    public interface IRunPlayClock
    {
        long MonotonicMilliseconds { get; }
    }

    /// <summary><see cref="System.Diagnostics.Stopwatch"/> 기반 기본 단조 시계. 벽시계 변경의 영향을 받지 않는다.</summary>
    public sealed class StopwatchRunPlayClock : IRunPlayClock
    {
        public long MonotonicMilliseconds
        {
            get
            {
                long ts = System.Diagnostics.Stopwatch.GetTimestamp();
                long freq = System.Diagnostics.Stopwatch.Frequency;
                return ts / freq * 1000L + ts % freq * 1000L / freq;
            }
        }
    }

    public enum RunPlayTimeStatus
    {
        Ok = 0,
        InvalidRun = 1,
        RunIdMismatch = 2,
        RunNotInProgress = 3,
        SegmentAlreadyOpen = 4,
        NoOpenSegment = 5,
        Sealed = 6,
        ClockMissing = 7,
        /// <summary>구간은 닫혔지만 시계가 시작보다 뒤로 가서 0을 더했다.</summary>
        ClockWentBackwards = 8
    }

    public enum RunNodeEntryStatus
    {
        Ok = 0,
        AlreadyEntered = 1,
        InvalidRun = 2,
        RunIdMismatch = 3,
        NodeIdMismatch = 4,
        RunNotInProgress = 5,
        Sealed = 6
    }

    public enum RunBattleStatisticsStatus
    {
        Ok = 0,
        AlreadySettled = 1,
        InvalidBattle = 2,
        InvalidRun = 3,
        RunIdMismatch = 4,
        RunNotInProgress = 5,
        Sealed = 6,
        /// <summary>정상 정산되지 않은 전투(진행 중·비상 중단).</summary>
        BattleNotSettled = 7
    }

    /// <summary>정상 패배 원인 (`RD-13` §4·§6). 승리·포기는 <see cref="None"/>.</summary>
    public enum RunDefeatCause
    {
        None = 0,
        PlayerHpZero = 1,
        RunDeckEmpty = 2
    }

    public enum RunResultSnapshotStatus
    {
        Captured = 0,
        AlreadyCaptured = 1,
        InvalidRun = 2,
        RunIdMismatch = 3,
        /// <summary>진행 중·비상 중단 상태. 정상 종료 결과가 아니다 (`RD-13` §4 E03).</summary>
        RunNotEnded = 4,
        /// <summary>HP 0도 런 덱 0장 원인도 확인되지 않은 패배. 임의 분류하지 않는다.</summary>
        UnclassifiedDefeat = 5,
        /// <summary>활성 구간이 아직 열려 있다. 종료 확정 시각에 <see cref="RunStatisticsFlow.EndActivePlay"/>로 먼저 닫는다.</summary>
        ActivePlayOpen = 6
    }

    /// <summary>처치 보스 기록 (`RD-13` §6 보스 정의 ID·층·전투 실행 ID). 불변.</summary>
    public sealed class RunBossKillRecord
    {
        public RunBossKillRecord(string bossDefinitionId, int floor, string battleExecutionId)
        {
            BossDefinitionId = bossDefinitionId;
            Floor = floor;
            BattleExecutionId = battleExecutionId;
        }

        public string BossDefinitionId { get; }
        public int Floor { get; }
        public string BattleExecutionId { get; }
    }

    /// <summary>결과 스냅샷의 최종 런 덱 카드 (`RD-13` §6 최종 덱). 불변.</summary>
    public sealed class RunResultCard
    {
        public RunResultCard(int instanceId, string cardId, bool upgraded)
        {
            InstanceId = instanceId;
            CardId = cardId;
            Upgraded = upgraded;
        }

        public int InstanceId { get; }
        public string CardId { get; }
        public bool Upgraded { get; }
    }

    /// <summary>
    /// 전투 세션에서 플레이어 측 귀속이 확인된 적 사망 후보 (`RD-13` §6.1·U13-7). 전투가 정상 정산될 때만 런 통계로 옮긴다.
    /// </summary>
    internal sealed class PendingRunKill
    {
        public PendingRunKill(BattleEntityId entityId, string dataId, bool isBossBody)
        {
            EntityId = entityId;
            DataId = dataId;
            IsBossBody = isBossBody;
        }

        public BattleEntityId EntityId { get; }
        public string DataId { get; }
        public bool IsBossBody { get; }
    }

    /// <summary>
    /// 런 단위 공식 통계 (`RD-13` §6·§6.1·§6.2). 런마다 하나이며 외부에서 만들거나 바꿀 수 없다.
    /// 레거시 <see cref="RunMetaProgressDTO"/>(메타 정산용, IMP-033A/034 교체 대상)와는 별개다.
    /// 집계·변경은 <see cref="RunStatisticsFlow"/>만 한다. 결과 스냅샷을 만든 뒤에는 봉인되어 더 이상 바뀌지 않는다.
    /// </summary>
    public sealed class RunStatistics
    {
        private readonly HashSet<string> _killKeys = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _settledBattleKeys = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _enteredNodeKeys = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<RunBossKillRecord> _bossKills = new List<RunBossKillRecord>();
        private readonly ReadOnlyCollection<RunBossKillRecord> _bossKillsView;
        private long? _openSegmentStart;
        private IRunPlayClock _openSegmentClock;
        private long? _runEndedAt;

        internal RunStatistics()
        {
            _bossKillsView = _bossKills.AsReadOnly();
        }

        /// <summary>플레이어 측 귀속 적 처치 수. 보스 본체는 한 번 포함한다 (`RD-13` §6.1, U13-7).</summary>
        public int EnemyKillCount => _killKeys.Count;

        /// <summary>처치 보스 목록(처치 순). 전체 처치 수에 다시 더하지 않는다.</summary>
        public IReadOnlyList<RunBossKillRecord> BossKills => _bossKillsView;

        /// <summary>닫힌 활성 구간의 누계(밀리초). 열린 구간은 닫힐 때 더한다 (`RD-13` §6.2).</summary>
        public long ActivePlayMilliseconds { get; private set; }

        public bool IsActivePlayOpen => _openSegmentStart.HasValue;

        /// <summary>결과 스냅샷 확정 뒤 true. 봉인된 통계는 더 이상 바뀌지 않는다.</summary>
        public bool IsSealed => ResultSnapshot != null;

        internal RunResultSnapshot ResultSnapshot { get; private set; }

        /// <summary>열린 구간을 포함한 현재 누계를 계산만 한다. 상태를 바꾸지 않는다.</summary>
        public long PeekActivePlayMilliseconds(IRunPlayClock clock)
        {
            if (!_openSegmentStart.HasValue || clock == null) return ActivePlayMilliseconds;
            long now = clock.MonotonicMilliseconds;
            if (_runEndedAt.HasValue && now > _runEndedAt.Value) now = _runEndedAt.Value;
            return SaturatingAdd(ActivePlayMilliseconds, Elapsed(_openSegmentStart.Value, now));
        }

        internal bool HasEnteredNode(string nodeKey) => _enteredNodeKeys.Contains(nodeKey);

        internal bool MarkNodeEntered(string nodeKey) => _enteredNodeKeys.Add(nodeKey);

        internal bool HasSettledBattle(string battleKey) => _settledBattleKeys.Contains(battleKey);

        internal void ApplyBattleKills(string battleKey, string runId, int floor, IEnumerable<PendingRunKill> kills)
        {
            _settledBattleKeys.Add(battleKey);
            foreach (var kill in kills)
            {
                string killKey = KillKey(runId, kill.EntityId);
                if (!_killKeys.Add(killKey)) continue;
                if (kill.IsBossBody) _bossKills.Add(new RunBossKillRecord(kill.DataId, floor, battleKey));
            }
        }

        internal void OpenSegment(long now, IRunPlayClock clock)
        {
            _openSegmentStart = now;
            _openSegmentClock = clock;
        }

        /// <summary>
        /// 런 결과가 정해지는 순간의 시각을 열린 구간의 시계로 기록한다 (IMP-033A PM-CHECK-01). 구간은 IMP-033B 계약대로 열어 두지만,
        /// 이후 닫기·조회는 이 시각을 넘지 않으므로 종료 뒤 결과 확정 지연·결과 화면 시간은 더해지지 않는다 (`RD-13` U13-8).
        /// </summary>
        internal void RecordRunEnd()
        {
            if (IsSealed || !_openSegmentStart.HasValue || _runEndedAt.HasValue || _openSegmentClock == null) return;
            _runEndedAt = _openSegmentClock.MonotonicMilliseconds;
        }

        /// <summary>기록된 종료 시각으로 열린 구간을 닫는다. 시계를 읽지 않는다. 종료 시각이 없으면 false.</summary>
        internal bool TryCloseAtRecordedRunEnd()
        {
            if (!_openSegmentStart.HasValue) return true;
            if (!_runEndedAt.HasValue) return false;
            CloseSegment(_runEndedAt.Value);
            return true;
        }

        /// <summary>열린 구간을 닫고 경과를 더한다. 시계가 뒤로 갔으면 0을 더하고 false.</summary>
        internal bool CloseSegment(long now)
        {
            if (_runEndedAt.HasValue && now > _runEndedAt.Value) now = _runEndedAt.Value; // 종료 뒤 시간 제외
            long start = _openSegmentStart ?? now;
            _openSegmentStart = null;
            _openSegmentClock = null;
            _runEndedAt = null;
            ActivePlayMilliseconds = SaturatingAdd(ActivePlayMilliseconds, Elapsed(start, now));
            return now >= start;
        }

        internal void Seal(RunResultSnapshot snapshot) => ResultSnapshot = snapshot;

        // IMP-045A 공식 런 저장(v3) 전용 내부 조회·복원 훅. 열린 타이머 핸들·미정산 전투 중간 상태는 제외한다.
        internal IReadOnlyCollection<string> KillKeysRaw => _killKeys;
        internal IReadOnlyCollection<string> SettledBattleKeysRaw => _settledBattleKeys;
        internal IReadOnlyCollection<string> EnteredNodeKeysRaw => _enteredNodeKeys;

        internal void RestorePersistentState(
            long activePlayMilliseconds,
            IEnumerable<string> killKeys,
            IEnumerable<string> settledBattleKeys,
            IEnumerable<string> enteredNodeKeys,
            IEnumerable<RunBossKillRecord> bossKills)
        {
            _killKeys.Clear();
            if (killKeys != null)
            {
                foreach (var k in killKeys) _killKeys.Add(k);
            }
            _settledBattleKeys.Clear();
            if (settledBattleKeys != null)
            {
                foreach (var k in settledBattleKeys) _settledBattleKeys.Add(k);
            }
            _enteredNodeKeys.Clear();
            if (enteredNodeKeys != null)
            {
                foreach (var k in enteredNodeKeys) _enteredNodeKeys.Add(k);
            }
            _bossKills.Clear();
            if (bossKills != null) _bossKills.AddRange(bossKills);
            _openSegmentStart = null;
            _openSegmentClock = null;
            _runEndedAt = null;
            ResultSnapshot = null;
            ActivePlayMilliseconds = activePlayMilliseconds;
        }

        private static string KillKey(string runId, BattleEntityId id) =>
            runId + "|S" + id.SessionId.SessionSequence + "|E" + id.Sequence;

        private static long Elapsed(long start, long now) => now <= start ? 0L : now - start;

        private static long SaturatingAdd(long a, long b) => b > long.MaxValue - a ? long.MaxValue : a + b;
    }

    /// <summary>
    /// 정상 종료 확정 뒤 한 번 고정하는 런 결과 스냅샷 (`RD-13` §5 S01·§6, `RD-20` 결과 표시 항목).
    /// 원본 <see cref="RunState"/>와 분리된 값만 가지며 이후 원본이 바뀌어도 그대로다. 정산·영수증·해금·업적은 IMP-033A/034 책임이다.
    /// </summary>
    public sealed class RunResultSnapshot
    {
        internal RunResultSnapshot(
            string runId,
            string classId,
            string difficultyId,
            RunMode mode,
            RunOutcome outcome,
            RunDefeatCause defeatCause,
            string defeatCauseKey,
            int reachedFloor,
            int reachedNode,
            string reachedNodeId,
            IEnumerable<string> completedNodeIds,
            long activePlayMilliseconds,
            int enemyKillCount,
            IEnumerable<RunBossKillRecord> bossKills,
            IEnumerable<RunResultCard> finalDeck,
            IEnumerable<string> finalRelicIds)
        {
            RunId = runId;
            ClassId = classId;
            DifficultyId = difficultyId;
            Mode = mode;
            Outcome = outcome;
            DefeatCause = defeatCause;
            DefeatCauseKey = defeatCauseKey;
            ReachedFloor = reachedFloor;
            ReachedNode = reachedNode;
            ReachedNodeId = reachedNodeId;
            CompletedNodeIds = Array.AsReadOnly(completedNodeIds.ToArray());
            ActivePlayMilliseconds = activePlayMilliseconds;
            EnemyKillCount = enemyKillCount;
            BossKills = Array.AsReadOnly(bossKills.ToArray());
            FinalDeck = Array.AsReadOnly(finalDeck.ToArray());
            FinalRelicIds = Array.AsReadOnly(finalRelicIds.ToArray());
        }

        public string RunId { get; }
        /// <summary>런 시작 때 고정한 클래스 ID.</summary>
        public string ClassId { get; }
        /// <summary>런 시작 때 고정한 난이도 정의 ID (`RD-13` D02, IMP-033B A-03).</summary>
        public string DifficultyId { get; }
        public RunMode Mode { get; }
        /// <summary>승리·패배·포기 중 하나. 진행 중·비상 중단은 스냅샷을 만들지 않는다.</summary>
        public RunOutcome Outcome { get; }
        public RunDefeatCause DefeatCause { get; }
        /// <summary>런 덱 0장 패배를 확정한 효과 키 (`RD-12` §6.4). 그 밖에는 null.</summary>
        public string DefeatCauseKey { get; }
        /// <summary>유효하게 진입한 마지막 층. 진입한 노드가 없으면 0.</summary>
        public int ReachedFloor { get; }
        /// <summary>그 층의 노드 순번(1~9). 진입한 노드가 없으면 0.</summary>
        public int ReachedNode { get; }
        public string ReachedNodeId { get; }
        /// <summary>RD11-P03 완료 표식이 있는 고유 노드 ID (층·노드 순).</summary>
        public IReadOnlyList<string> CompletedNodeIds { get; }
        public int CompletedNodeCount => CompletedNodeIds.Count;
        public long ActivePlayMilliseconds { get; }
        public int EnemyKillCount { get; }
        public IReadOnlyList<RunBossKillRecord> BossKills { get; }
        /// <summary>런 소유 카드(덱 순). 융합 결과는 제외한다.</summary>
        public IReadOnlyList<RunResultCard> FinalDeck { get; }
        /// <summary>보유 유물 정의 ID(획득 순).</summary>
        public IReadOnlyList<string> FinalRelicIds { get; }
    }

    /// <summary>
    /// IMP-033B 런 통계·시간·결과 스냅샷 계약 (`RD-13` §5·§6). 실제 보상·HP·덱·유물·노드 상태는 바꾸지 않으며 RNG를 쓰지 않는다.
    /// 처치는 <see cref="RunBattle.Finish"/>의 정상 승패 정산과 <see cref="RunBattle.Forfeit"/>의 정상 포기에서 옮기고, 비상 중단 세션의 잠정 기록은 버린다.
    /// </summary>
    public static class RunStatisticsFlow
    {
        /// <summary>활성 플레이 구간을 연다 (맵·전투·상점·휴식·이벤트·선택·적 행동·정상 연출, U13-8).</summary>
        public static RunPlayTimeStatus BeginActivePlay(RunState run, string expectedRunId, IRunPlayClock clock)
        {
            var status = CheckRun(run, expectedRunId);
            if (status != RunPlayTimeStatus.Ok) return status;
            if (run.Statistics.IsSealed || run.Outcome != RunOutcome.InProgress) return RunPlayTimeStatus.RunNotInProgress;
            if (clock == null) return RunPlayTimeStatus.ClockMissing;
            if (run.Statistics.IsActivePlayOpen) return RunPlayTimeStatus.SegmentAlreadyOpen;
            run.Statistics.OpenSegment(clock.MonotonicMilliseconds, clock);
            return RunPlayTimeStatus.Ok;
        }

        /// <summary>활성 구간을 닫는다 (일시정지·포기 확인·백그라운드·앱 종료·타이틀·결과·오류 대기 진입). 종료 직후 봉인 전에는 닫을 수 있다.</summary>
        public static RunPlayTimeStatus EndActivePlay(RunState run, string expectedRunId, IRunPlayClock clock)
        {
            var status = CheckRun(run, expectedRunId);
            if (status != RunPlayTimeStatus.Ok) return status;
            if (run.Statistics.IsSealed) return RunPlayTimeStatus.Sealed;
            if (!run.Statistics.IsActivePlayOpen) return RunPlayTimeStatus.NoOpenSegment;
            if (clock == null) return RunPlayTimeStatus.ClockMissing;
            return run.Statistics.CloseSegment(clock.MonotonicMilliseconds)
                ? RunPlayTimeStatus.Ok
                : RunPlayTimeStatus.ClockWentBackwards;
        }

        /// <summary>현재 노드에 유효하게 진입했음을 기록한다 (`RD-13` §6 도달 층·노드). 같은 노드는 한 번만 기록한다.</summary>
        public static RunNodeEntryStatus RecordNodeEntered(RunState run, string expectedRunId, string nodeId)
        {
            if (run == null) return RunNodeEntryStatus.InvalidRun;
            if (string.IsNullOrWhiteSpace(expectedRunId) || !string.Equals(run.RunId, expectedRunId, StringComparison.Ordinal))
                return RunNodeEntryStatus.RunIdMismatch;
            if (run.Statistics.IsSealed) return RunNodeEntryStatus.Sealed;
            if (run.Outcome != RunOutcome.InProgress || run.CurrentHp <= 0) return RunNodeEntryStatus.RunNotInProgress;
            if (string.IsNullOrWhiteSpace(nodeId) || !string.Equals(run.CurrentNodeId, nodeId, StringComparison.Ordinal))
                return RunNodeEntryStatus.NodeIdMismatch;
            return run.Statistics.MarkNodeEntered(RunProgression.NodeKey(run, nodeId))
                ? RunNodeEntryStatus.Ok
                : RunNodeEntryStatus.AlreadyEntered;
        }

        /// <summary>
        /// 정상 종료가 확정된 런의 결과 스냅샷을 한 번 고정한다 (`RD-13` §5 S01). 이미 있으면 같은 인스턴스를 돌려주고 다시 계산하지 않는다.
        /// 시계를 읽지 않는다. 호출 순서는 종료 확정 → 그 시각에 <see cref="EndActivePlay"/> → 이 메서드이며,
        /// 활성 구간이 열려 있으면 결과 조회 시각까지 세지 않도록 거부한다. 성공하면 통계를 봉인한다.
        /// </summary>
        /// <summary>패배 원인 분류 (런 덱 0장 우선, 그다음 HP 0). 패배가 아니면 None으로 true, 원인 없는 패배면 false. 종료 확정(IMP-033A)과 공유한다.</summary>
        internal static bool TryClassifyDefeat(RunState run, out RunDefeatCause cause, out string causeKey)
        {
            cause = RunDefeatCause.None;
            causeKey = null;
            if (run.Outcome != RunOutcome.Defeat) return true;
            if (!string.IsNullOrEmpty(run.EmptyDeckDefeatCauseKey))
            {
                cause = RunDefeatCause.RunDeckEmpty;
                causeKey = run.EmptyDeckDefeatCauseKey;
                return true;
            }
            if (run.CurrentHp <= 0)
            {
                cause = RunDefeatCause.PlayerHpZero;
                return true;
            }
            return false;
        }

        public static RunResultSnapshotStatus TryCaptureResult(RunState run, string expectedRunId, out RunResultSnapshot snapshot)
        {
            snapshot = null;
            if (run == null) return RunResultSnapshotStatus.InvalidRun;
            if (string.IsNullOrWhiteSpace(expectedRunId) || !string.Equals(run.RunId, expectedRunId, StringComparison.Ordinal))
                return RunResultSnapshotStatus.RunIdMismatch;
            var stats = run.Statistics;
            if (stats.IsSealed)
            {
                snapshot = stats.ResultSnapshot;
                return RunResultSnapshotStatus.AlreadyCaptured;
            }
            if (run.Outcome == RunOutcome.InProgress) return RunResultSnapshotStatus.RunNotEnded;

            if (!TryClassifyDefeat(run, out var cause, out var causeKey)) return RunResultSnapshotStatus.UnclassifiedDefeat;
            if (stats.IsActivePlayOpen) return RunResultSnapshotStatus.ActivePlayOpen;

            var completed = new List<string>();
            int reachedFloor = 0, reachedNode = 0;
            for (int floor = 1; floor <= run.LastFloor; floor++)
            {
                for (int node = 1; node <= RunMap.NodesPerFloor; node++)
                {
                    string id = RunState.NodeId(floor, node);
                    if (!run.IsNodeCompleted(id)) continue;
                    completed.Add(id);
                    reachedFloor = floor;
                    reachedNode = node;
                }
            }
            if (IsCurrentNodeEntered(run) && (run.Floor > reachedFloor || (run.Floor == reachedFloor && run.Node > reachedNode)))
            {
                reachedFloor = run.Floor;
                reachedNode = run.Node;
            }

            snapshot = new RunResultSnapshot(
                run.RunId,
                run.StartClass,
                run.DifficultyId,
                run.Mode,
                run.Outcome,
                cause,
                causeKey,
                reachedFloor,
                reachedNode,
                reachedFloor == 0 ? null : RunState.NodeId(reachedFloor, reachedNode),
                completed,
                stats.ActivePlayMilliseconds,
                stats.EnemyKillCount,
                stats.BossKills,
                run.Deck.Where(c => c != null && !c.FromFusion).Select(c => new RunResultCard(c.InstanceId, c.CardId, c.Upgraded)),
                run.Relics.Where(id => !string.IsNullOrEmpty(id)));
            stats.Seal(snapshot);
            return RunResultSnapshotStatus.Captured;
        }

        /// <summary>
        /// 정상 정산된 전투의 플레이어 측 처치를 런 통계로 옮긴다. 같은 전투 세션은 한 번만, 같은 적 개체는 한 번만 센다.
        /// 다른 런의 전투·정상 정산되지 않은 전투·종료된 런은 거부한다.
        /// </summary>
        internal static RunBattleStatisticsStatus SettleBattle(RunState run, BattleContext ctx)
        {
            if (ctx == null) return RunBattleStatisticsStatus.InvalidBattle;
            var status = CheckBattle(run, ctx);
            if (status != RunBattleStatisticsStatus.Ok) return status;
            if (ctx.Outcome == BattleOutcome.EmergencyStopped || ctx.Queue.EmergencyStopped)
                return RunBattleStatisticsStatus.BattleNotSettled;
            return run.Statistics.HasSettledBattle(BattleKey(ctx))
                ? RunBattleStatisticsStatus.AlreadySettled
                : RunBattleStatisticsStatus.BattleNotSettled;
        }

        /// <summary><see cref="RunBattle.Finish"/>의 정상 승패 정산 안에서, 런 결과를 바꾸기 전에 한 번 호출한다.</summary>
        internal static RunBattleStatisticsStatus ApplySettledBattle(RunState run, BattleContext ctx)
        {
            if (ctx == null) return RunBattleStatisticsStatus.InvalidBattle;
            var status = CheckBattle(run, ctx);
            if (status != RunBattleStatisticsStatus.Ok) return status;
            if (ctx.Outcome != BattleOutcome.Victory && ctx.Outcome != BattleOutcome.Defeat)
                return RunBattleStatisticsStatus.BattleNotSettled;
            string key = BattleKey(ctx);
            if (run.Statistics.HasSettledBattle(key)) return RunBattleStatisticsStatus.AlreadySettled;
            run.Statistics.ApplyBattleKills(key, run.RunId, ctx.BattleFloor, ctx.PendingRunKills);
            return RunBattleStatisticsStatus.Ok;
        }

        /// <summary>
        /// 전투 중 정상 포기(<see cref="RunBattle.Forfeit"/>)의 런 결과 기록 단계에서, 런 결과를 바꾸기 전에 한 번 호출한다.
        /// 포기는 안정 상태(활성 JU 없음)에서만 받으므로 남은 후보는 모두 정착한 JU의 처치다. 비상 중단 세션은 거부한다.
        /// HP·보상·융합 등 다른 전투 정산은 하지 않는다 (RD05-L08).
        /// </summary>
        internal static RunBattleStatisticsStatus ApplyAbandonedBattle(RunState run, BattleContext ctx)
        {
            if (ctx == null) return RunBattleStatisticsStatus.InvalidBattle;
            var status = CheckBattle(run, ctx);
            if (status != RunBattleStatisticsStatus.Ok) return status;
            if (!ctx.IsAbandoned || ctx.Outcome != BattleOutcome.None || ctx.Queue.EmergencyStopped || ctx.Events.HasActiveJu)
                return RunBattleStatisticsStatus.BattleNotSettled;
            string key = BattleKey(ctx);
            if (run.Statistics.HasSettledBattle(key)) return RunBattleStatisticsStatus.AlreadySettled;
            run.Statistics.ApplyBattleKills(key, run.RunId, ctx.BattleFloor, ctx.PendingRunKills);
            return RunBattleStatisticsStatus.Ok;
        }

        /// <summary>전투 세션을 연 노드를 진입한 노드로 기록한다 (`RunBattle` 세션 생성).</summary>
        internal static void NoteBattleEntry(RunState run)
        {
            if (run == null || run.Statistics.IsSealed || run.Outcome != RunOutcome.InProgress) return;
            run.Statistics.MarkNodeEntered(RunProgression.NodeKey(run, run.CurrentNodeId));
        }

        /// <summary>
        /// 사망 확정 시점에 처치 후보를 전투 세션에 적어 둔다 (`RD-13` §6.1, U13-7·PM-03).
        /// 피해 사망한 적 전장 개체이면서 처치자가 플레이어 팀으로 확인된 경우만 적격이다. 희생·융합·비사망 제거·적끼리·원천 불명은 제외한다.
        /// </summary>
        /// <summary>
        /// 플레이어 측 귀속이 확인된 적 처치만 잠정 기록한다 (`RD-13` U13-7, IMP-033B A-01).
        /// 피해 출처 개체가 있으면 그 팀으로, 출처 개체가 없는 Burn·Poison 틱은 틱 후보 때 고정한 스택 귀속으로 판정한다.
        /// </summary>
        internal static void NoteDeath(BattleContext ctx, RuntimeUnit unit, RuntimeUnit killer, DeathKind kind,
            StatusDamageAttribution statusTickAttribution = StatusDamageAttribution.None)
        {
            if (ctx == null || kind != DeathKind.Damage) return;
            if (!(unit is RuntimeEnemy enemy) || !unit.EntityId.HasValue) return;
            bool playerSide = killer != null
                ? killer.Team == TeamType.Player
                : statusTickAttribution == StatusDamageAttribution.Player;
            if (!playerSide) return;
            ctx.PendingRunKills.Add(new PendingRunKill(unit.EntityId.Value, enemy.DataId, enemy.IsBoss));
        }

        private static RunPlayTimeStatus CheckRun(RunState run, string expectedRunId)
        {
            if (run == null) return RunPlayTimeStatus.InvalidRun;
            if (string.IsNullOrWhiteSpace(expectedRunId) || !string.Equals(run.RunId, expectedRunId, StringComparison.Ordinal))
                return RunPlayTimeStatus.RunIdMismatch;
            return RunPlayTimeStatus.Ok;
        }

        private static RunBattleStatisticsStatus CheckBattle(RunState run, BattleContext ctx)
        {
            if (run == null) return RunBattleStatisticsStatus.InvalidRun;
            if (run.Statistics.IsSealed) return RunBattleStatisticsStatus.Sealed;
            if (run.Outcome != RunOutcome.InProgress) return RunBattleStatisticsStatus.RunNotInProgress;
            var ids = ctx.Ids;
            if (ids == null || !ids.SessionId.IsValid || string.IsNullOrWhiteSpace(run.RunId)
                || !string.Equals(ids.SessionId.RunId.Value, run.RunId, StringComparison.Ordinal))
                return RunBattleStatisticsStatus.RunIdMismatch;
            return RunBattleStatisticsStatus.Ok;
        }

        private static string BattleKey(BattleContext ctx) =>
            ctx.Ids.SessionId.RunId.Value + "#B" + ctx.Ids.SessionId.SessionSequence;

        /// <summary>현재 노드가 진입한 노드인가: 완료·효과 확정·전투 세션·공식 상점 방문·공식 이벤트 세션·명시 진입 기록.</summary>
        /// <summary>공식 휴식 세션이 열린 노드는 진입한 노드다. 세션 생성은 완료가 아니다 (`RD-11` §5, IMP-032B·PM-CHECK-04).</summary>
        private static bool HasOfficialRestSession(RunState run, string nodeId) =>
            run.TryGetOfficialRestSession(nodeId, out var session)
            && session != null
            && string.Equals(session.RunId, run.RunId, StringComparison.Ordinal)
            && string.Equals(session.NodeId, nodeId, StringComparison.Ordinal);

        private static bool IsCurrentNodeEntered(RunState run)
        {
            string nodeId = run.CurrentNodeId;
            return run.IsNodeCompleted(nodeId)
                || run.HasConfirmedNodeEffect(nodeId)
                || run.Statistics.HasEnteredNode(RunProgression.NodeKey(run, nodeId))
                || run.TryGetOfficialShopVisit(nodeId, out _)
                || OfficialEventFlow.FindSession(run, nodeId) != null
                || HasOfficialRestSession(run, nodeId);
        }
    }
}
