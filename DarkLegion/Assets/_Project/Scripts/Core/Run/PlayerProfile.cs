using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace DarkLegion.Core
{
    /// <summary>클래스·난이도 조합의 정상 승리 기록 (`RD-13` §3 D02·§7). 영구 키는 클래스 ID와 난이도 정의 ID다.</summary>
    public sealed class PlayerClassClearRecord
    {
        public string ClassId { get; }
        public string DifficultyId { get; }
        /// <summary>정상 승리 정산 횟수. 1 이상이면 해당 조합의 클리어다. 반복 승리는 횟수만 더하고 해금을 다시 만들지 않는다.</summary>
        public int VictoryCount { get; }

        internal PlayerClassClearRecord(string classId, string difficultyId, int victoryCount)
        {
            ClassId = classId;
            DifficultyId = difficultyId;
            VictoryCount = victoryCount;
        }
    }

    /// <summary>종료 유형별(Victory·Defeat·Forfeit) 및 전체 정상 종료 U13-5 적격 실적 파생 누계 (IMP-048 D04). 불변.</summary>
    public sealed class PlayerProfilePerformanceTotals
    {
        public RunSettlementPerformance Victory { get; }
        public RunSettlementPerformance Defeat { get; }
        public RunSettlementPerformance Forfeit { get; }
        public RunSettlementPerformance Total { get; }

        internal PlayerProfilePerformanceTotals(
            RunSettlementPerformance victory,
            RunSettlementPerformance defeat,
            RunSettlementPerformance forfeit,
            RunSettlementPerformance total)
        {
            Victory = victory ?? RunSettlementPerformance.Zero;
            Defeat = defeat ?? RunSettlementPerformance.Zero;
            Forfeit = forfeit ?? RunSettlementPerformance.Zero;
            Total = total ?? RunSettlementPerformance.Zero;
        }

        public RunSettlementPerformance ForOutcome(RunOutcome outcome)
        {
            switch (outcome)
            {
                case RunOutcome.Victory: return Victory;
                case RunOutcome.Defeat: return Defeat;
                case RunOutcome.Forfeit: return Forfeit;
                default: return RunSettlementPerformance.Zero;
            }
        }

        internal static bool TryCompute(
            IEnumerable<KeyValuePair<RunSettlementKey, RunSettlementApplication>> applied,
            out PlayerProfilePerformanceTotals totals)
        {
            totals = null;
            var v = RunSettlementPerformance.Zero;
            var d = RunSettlementPerformance.Zero;
            var f = RunSettlementPerformance.Zero;
            foreach (var pair in applied)
            {
                var perf = pair.Value?.Performance ?? RunSettlementPerformance.Zero;
                switch (pair.Key.Outcome)
                {
                    case RunOutcome.Victory:
                        if (!RunSettlementPerformance.TryAdd(v, perf, out v)) return false;
                        break;
                    case RunOutcome.Defeat:
                        if (!RunSettlementPerformance.TryAdd(d, perf, out d)) return false;
                        break;
                    case RunOutcome.Forfeit:
                        if (!RunSettlementPerformance.TryAdd(f, perf, out f)) return false;
                        break;
                }
            }
            if (!RunSettlementPerformance.TryAdd(v, d, out var vd)
                || !RunSettlementPerformance.TryAdd(vd, f, out var total))
            {
                return false;
            }
            totals = new PlayerProfilePerformanceTotals(v, d, f, total);
            return true;
        }
    }

    /// <summary>
    /// 영구 프로필의 불변 상태 (`RD-19` §4: 클래스 개방·클리어, NEU 달성 표시, 기본 난이도 기록, 정산 완료 기록).
    /// 런 상태와 분리된다. 메타 재화·점수·영구 성장·카드/유물 해금은 없다 (RP-06-F91).
    /// 도전과제는 지원 정의만 정상 종료 정산에서 평가하고 정의 ID당 최초 1회 기록한다 (`RD-13` §7 U13-6·PM-05, IMP-034B).
    /// </summary>
    public sealed class PlayerProfileState
    {
        /// <summary>순차 해금 순서 (RP-06-F92, `RD-13` §2). 앞 클래스의 정상 승리가 다음 클래스를 연다.</summary>
        internal static readonly string[] ClassUnlockOrder = { "NEC", "ELE", "BEA", "HOL" };
        /// <summary>기본 4클래스 모두 클리어 시 조건 달성만 보존하는 클래스 (F50·F110, C03). MVP에서 시작은 거부된다.</summary>
        internal const string NeuClassId = "NEU";
        private static readonly string[] DisplayOrder = { "NEC", "ELE", "BEA", "HOL", NeuClassId };
        /// <summary>1층 정상 완료 업적 (`RD-13` §7 U13-6·PM-05). 정상 승리·패배·포기 정산에서 1층 정상 완료 표식을 읽는다.</summary>
        internal const string AchievementClearFloor1 = "ACH_CLEAR_F1";
        /// <summary>최종 클리어 업적. 정상 런 승리만 인정한다 (PM-05).</summary>
        internal const string AchievementClearFloor5 = "ACH_CLEAR_F5";
        /// <summary>
        /// 지원 도전과제 (U13-6 A 우선 적용 두 종, 평가·표시 순서). 기존 12종 중 나머지 10종은 검증·승인 전이므로 평가하지 않는다 (`RD-13` §7 표, T13-30).
        /// ID는 기존 `Meta_Achievement.json` 정의 ID이며 기존 보상(Soul·Sigil)은 지급하지 않는다 (RP-06-F91).
        /// </summary>
        internal static readonly string[] SupportedAchievementIds = { AchievementClearFloor1, AchievementClearFloor5 };

        private readonly HashSet<string> _unlocked;
        private readonly Dictionary<(string ClassId, string DifficultyId), int> _clears;
        private readonly Dictionary<RunSettlementKey, RunSettlementApplication> _applied;
        private readonly Dictionary<string, RunSettlementKey> _appliedByRunId;
        private readonly HashSet<string> _achievements;

        public IReadOnlyList<string> UnlockedClassIds { get; }
        public IReadOnlyList<PlayerClassClearRecord> ClassClears { get; }
        /// <summary>정상 승리 정산 수 (U13-5).</summary>
        public int VictoryCount { get; }
        /// <summary>정상 패배(HP 0·런 덱 0장) 정산 수 (U13-5).</summary>
        public int DefeatCount { get; }
        /// <summary>포기 정산 수 (U13-5).</summary>
        public int ForfeitCount { get; }
        /// <summary>마지막으로 반영한 정산의 런 ID. 없으면 null.</summary>
        public string LastSettledRunId { get; }
        /// <summary>프로필에 반영된 정산(정산 키) 수.</summary>
        public int SettledRunCount => _applied.Count;
        /// <summary>NEC·ELE·BEA·HOL 정상 클리어가 모두 확정돼 NEU 조건을 달성했다 (C03). 플레이 가능 여부와는 별개다.</summary>
        public bool IsNeuConditionAchieved => _unlocked.Contains(NeuClassId);
        /// <summary>영구 기록된 도전과제 ID (지원 정의 순서, 읽기 전용). 업적은 클래스 개방 조건이 아니다 (`RD-13` §7).</summary>
        public IReadOnlyList<string> AchievementIds { get; }
        /// <summary>영수증별 Performance에서 파생한 종료 유형별·전체 정상 종료 U13-5 실적 누계 (IMP-048 D04).</summary>
        public PlayerProfilePerformanceTotals PerformanceTotals { get; }
        public RunSettlementPerformance VictoryPerformance => PerformanceTotals.Victory;
        public RunSettlementPerformance DefeatPerformance => PerformanceTotals.Defeat;
        public RunSettlementPerformance ForfeitPerformance => PerformanceTotals.Forfeit;
        public RunSettlementPerformance TotalPerformance => PerformanceTotals.Total;

        internal PlayerProfileState(
            HashSet<string> unlocked,
            Dictionary<(string ClassId, string DifficultyId), int> clears,
            int victories, int defeats, int forfeits,
            Dictionary<RunSettlementKey, RunSettlementApplication> applied,
            Dictionary<string, RunSettlementKey> appliedByRunId,
            string lastSettledRunId,
            HashSet<string> achievements)
        {
            if (!PlayerProfilePerformanceTotals.TryCompute(applied, out var perfTotals))
                throw new OverflowException("profile performance totals overflow Int64");
            PerformanceTotals = perfTotals;
            _achievements = achievements;
            AchievementIds = Array.AsReadOnly(SupportedAchievementIds.Where(achievements.Contains).ToArray());
            _unlocked = unlocked;
            _clears = clears;
            _applied = applied;
            _appliedByRunId = appliedByRunId;
            VictoryCount = victories;
            DefeatCount = defeats;
            ForfeitCount = forfeits;
            LastSettledRunId = lastSettledRunId;
            UnlockedClassIds = Array.AsReadOnly(DisplayOrder.Where(unlocked.Contains).ToArray());
            ClassClears = Array.AsReadOnly(clears
                .OrderBy(c => Array.IndexOf(ClassUnlockOrder, c.Key.ClassId))
                .ThenBy(c => c.Key.DifficultyId, StringComparer.Ordinal)
                .Select(c => new PlayerClassClearRecord(c.Key.ClassId, c.Key.DifficultyId, c.Value))
                .ToArray());
        }

        /// <summary>유효한 신규 프로필: NEC만 개방, 기록 없음 (`RD-13` C01).</summary>
        internal static PlayerProfileState New() => new PlayerProfileState(
            new HashSet<string>(StringComparer.Ordinal) { "NEC" },
            new Dictionary<(string, string), int>(),
            0, 0, 0,
            new Dictionary<RunSettlementKey, RunSettlementApplication>(),
            new Dictionary<string, RunSettlementKey>(StringComparer.Ordinal),
            null,
            new HashSet<string>(StringComparer.Ordinal));

        public bool IsClassUnlocked(string classId) => classId != null && _unlocked.Contains(classId);

        public bool HasAchievement(string achievementId) => achievementId != null && _achievements.Contains(achievementId);

        public int GetClearCount(string classId, string difficultyId) =>
            classId != null && difficultyId != null && _clears.TryGetValue((classId, difficultyId), out int n) ? n : 0;

        /// <summary>이 런 ID의 정산이 프로필에 반영됐다.</summary>
        public bool IsRunSettled(string runId) => runId != null && _appliedByRunId.ContainsKey(runId);

        /// <summary>
        /// 적용된 정산 전부(정산 키와 그 정산이 확정한 신규 해금·업적)의 분리된 읽기 전용 사본 (IMP-045B 공식 프로필 저장 Capture 전용).
        /// 키와 적용 결과는 불변이며 내부 컬렉션을 노출하지 않는다. 상태·정산·해금 동작은 바꾸지 않는다.
        /// </summary>
        internal IReadOnlyList<KeyValuePair<RunSettlementKey, RunSettlementApplication>> SnapshotAppliedSettlements() =>
            Array.AsReadOnly(_applied.ToArray());

        internal bool TryGetApplied(RunSettlementKey key, out RunSettlementApplication applied)
        {
            applied = null;
            return key != null && _applied.TryGetValue(key, out applied);
        }

        /// <summary>
        /// 정산 대상 하나를 반영한 다음 상태를 만든다. 현재 상태는 바꾸지 않는다. 반영할 수 없으면 null.
        /// </summary>
        internal PlayerProfileState Apply(RunSettlementTarget target, out RunSettlementApplication application)
        {
            application = null;
            var key = target.Key;
            var diff = target.RecordDiff;
            if (_appliedByRunId.ContainsKey(key.RunId)) return null; // 같은 런 ID의 다른 종료 (같은 키는 호출자가 먼저 처리)
            if (diff == null || diff.Outcome == RunOutcome.InProgress) return null;
            if (Array.IndexOf(ClassUnlockOrder, diff.ClassId) < 0 || string.IsNullOrWhiteSpace(diff.DifficultyId)) return null;
            // 이 프로필에서 개방되지 않은 클래스의 런(다른 프로필·레거시 경로)은 반영하지 않는다.
            // 순차 해금(F92)을 건너뛰지 못하게 하며, 불일치는 지급 없이 실패다 (`RD-13` C01, `RD-19` §7 SAVE-P2). (PM-CHECK-01)
            if (!_unlocked.Contains(diff.ClassId)) return null;

            var unlocked = new HashSet<string>(_unlocked, StringComparer.Ordinal);
            var clears = new Dictionary<(string, string), int>(_clears);
            int victories = VictoryCount, defeats = DefeatCount, forfeits = ForfeitCount;
            var newUnlocks = new List<string>();

            switch (diff.Outcome)
            {
                case RunOutcome.Victory:
                    victories++;
                    var clearKey = (diff.ClassId, diff.DifficultyId);
                    clears[clearKey] = clears.TryGetValue(clearKey, out int n) ? n + 1 : 1;
                    int next = Array.IndexOf(ClassUnlockOrder, diff.ClassId) + 1;
                    if (next < ClassUnlockOrder.Length && unlocked.Add(ClassUnlockOrder[next]))
                        newUnlocks.Add(ClassUnlockOrder[next]);
                    if (!unlocked.Contains(NeuClassId)
                        && ClassUnlockOrder.All(c => clears.Keys.Any(k => k.Item1 == c)))
                    {
                        unlocked.Add(NeuClassId);
                        newUnlocks.Add(NeuClassId);
                    }
                    break;
                case RunOutcome.Defeat:
                    defeats++;
                    break;
                case RunOutcome.Forfeit:
                    forfeits++;
                    break;
            }

            var achievements = new HashSet<string>(_achievements, StringComparer.Ordinal);
            var newAchievements = new List<string>();
            // 정상 종료 정산에서만 평가한다(비상 중단·오류는 정산 대상이 없다). 정의 ID당 최초 1회 (`RD-13` §7 U13-6·PM-05, T13-27·30).
            foreach (var id in SupportedAchievementIds)
                if (IsAchievementMet(id, diff) && achievements.Add(id)) newAchievements.Add(id);
            var perf = diff.Performance ?? RunSettlementPerformance.Zero;
            if (!RunSettlementPerformance.TryAdd(PerformanceTotals.ForOutcome(diff.Outcome), perf, out _)
                || !RunSettlementPerformance.TryAdd(PerformanceTotals.Total, perf, out _))
            {
                return null;
            }
            application = new RunSettlementApplication(newUnlocks, newAchievements, perf);
            var applied = new Dictionary<RunSettlementKey, RunSettlementApplication>(_applied) { [key] = application };
            var byRunId = new Dictionary<string, RunSettlementKey>(_appliedByRunId, StringComparer.Ordinal) { [key.RunId] = key };
            return new PlayerProfileState(unlocked, clears, victories, defeats, forfeits, applied, byRunId, key.RunId, achievements);
        }

        /// <summary>
        /// 지원 도전과제의 달성 조건 (PM-05). 1층 업적은 이번 런의 1층 정상 완료 표식으로 판정하므로 이후 정상 패배·포기에도 인정하고,
        /// 미완료 층은 제외한다. 최종 클리어 업적은 정상 런 승리만 인정한다.
        /// </summary>
        private static bool IsAchievementMet(string achievementId, RunSettlementRecordDiff diff)
        {
            switch (achievementId)
            {
                case AchievementClearFloor1: return diff.NormallyCompletedFloors.Contains(1);
                case AchievementClearFloor5: return diff.IsVictoryRecord;
                default: return false;
            }
        }
    }

    /// <summary>
    /// 영구 프로필 (IMP-034A·034B). 정상 정산의 기록·클래스 해금·도전과제·정산 완료 키를 한 논리 경계에서 반영하는
    /// <see cref="IRunSettlementProfile"/> 구현이다 (`RD-13` §5 S02, `RD-19` §7 SAVE-P2 3·4단계).
    /// 새 상태를 만든 뒤 커밋 경계가 받아들일 때만 바꾸므로 실패하면 기록·해금·도전과제·완료 키가 모두 그대로다.
    /// 커밋 경계의 실제 파일 기록·복구는 IMP-048 책임이며 기본값은 메모리 반영이다.
    /// </summary>
    public sealed class PlayerProfile : IRunSettlementProfile
    {
        private readonly Func<PlayerProfileState, bool> _commit;
        private bool _committing;

        public PlayerProfileState State { get; private set; }

        private PlayerProfile(PlayerProfileState state, Func<PlayerProfileState, bool> commit)
        {
            State = state;
            _commit = commit;
        }

        /// <summary>
        /// 유효한 신규 프로필 (NEC만 개방). <paramref name="commit"/>은 반영 후보 상태를 받아 영구 반영 성공 여부를 돌려주는 경계다(IMP-048).
        /// 실패는 false로 알린다. 경계가 던진 예외는 상태를 바꾸지 않고 호출자에게 전달된다. 저장된 프로필의 복원 진입점은 IMP-048이 더한다.
        /// 기존 저장의 읽기 실패나 레거시 MetaSave를 신규 프로필로 대체하지 않는다 (`RD-13` C01, `RD-19` §10).
        /// </summary>
        public static PlayerProfile New(Func<PlayerProfileState, bool> commit = null) => new PlayerProfile(PlayerProfileState.New(), commit);

        /// <summary>
        /// 검증·복원된 <see cref="PlayerProfileState"/>로 영구 프로필 인스턴스를 연다 (IMP-048 D06).
        /// <paramref name="commit"/> 경계가 성공할 때만 상태를 교체한다.
        /// </summary>
        public static PlayerProfile FromRestoredState(PlayerProfileState state, Func<PlayerProfileState, bool> commit = null)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            return new PlayerProfile(state, commit);
        }

        public IReadOnlyList<string> UnlockedClassIds => State.UnlockedClassIds;
        public IReadOnlyList<PlayerClassClearRecord> ClassClears => State.ClassClears;
        public bool IsNeuConditionAchieved => State.IsNeuConditionAchieved;
        public IReadOnlyList<string> AchievementIds => State.AchievementIds;
        public bool HasAchievement(string achievementId) => State.HasAchievement(achievementId);
        public int VictoryCount => State.VictoryCount;
        public int DefeatCount => State.DefeatCount;
        public int ForfeitCount => State.ForfeitCount;
        public PlayerProfilePerformanceTotals PerformanceTotals => State.PerformanceTotals;
        public RunSettlementPerformance VictoryPerformance => State.VictoryPerformance;
        public RunSettlementPerformance DefeatPerformance => State.DefeatPerformance;
        public RunSettlementPerformance ForfeitPerformance => State.ForfeitPerformance;
        public RunSettlementPerformance TotalPerformance => State.TotalPerformance;
        public string LastSettledRunId => State.LastSettledRunId;
        public int SettledRunCount => State.SettledRunCount;
        public bool IsClassUnlocked(string classId) => State.IsClassUnlocked(classId);
        public int GetClearCount(string classId, string difficultyId) => State.GetClearCount(classId, difficultyId);
        public bool IsRunSettled(string runId) => State.IsRunSettled(runId);

        public bool TryGetApplied(RunSettlementKey key, out RunSettlementApplication applied) => State.TryGetApplied(key, out applied);

        public bool TryApply(RunSettlementTarget target, out RunSettlementApplication applied)
        {
            applied = null;
            if (target == null) return false;
            var current = State;
            if (current.TryGetApplied(target.Key, out var existing))
            {
                if (existing.Performance != null && target.RecordDiff?.Performance != null
                    && !existing.Performance.Equals(target.RecordDiff.Performance))
                {
                    return false;
                }
                applied = existing;
                return true; // 이미 반영: 최초 결과를 돌려준다
            }
            // 커밋 경계 안에서의 재진입 반영은 거부한다. 바깥 후보가 안쪽 결과를 덮어쓰거나 바깥 실패 뒤 일부만 남는 것을 막는다.
            // 조회는 막지 않으며, 보호는 커밋이 끝나면(예외 포함) 풀린다. (PM-CHECK-03)
            if (_committing) return false;
            var candidate = current.Apply(target, out var application);
            if (candidate == null) return false;
            if (_commit != null)
            {
                bool committed;
                _committing = true;
                try { committed = _commit(candidate); }
                finally { _committing = false; }
                if (!committed) return false;
            }
            State = candidate;
            applied = application;
            return true;
        }
    }
}
