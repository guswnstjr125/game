using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace DarkLegion.Core
{
    /// <summary>공식 프로필 저장(v3) 형식·검증 실패. <see cref="OfficialProfileSave.Restore"/>·<see cref="OfficialProfileSave.FromJson"/>·<see cref="OfficialProfileSave.ToJson"/>가 던진다.</summary>
    public sealed class OfficialProfileSaveFormatException : FormatException
    {
        public OfficialProfileSaveFormatException(string message) : base(message) { }
        public OfficialProfileSaveFormatException(string message, Exception inner) : base(message, inner) { }
    }

    /// <summary>
    /// 공식 MVP 프로필 저장 스키마 DTO (IMP-045B·IMP-048, SaveVersion = 3, `RD-19` §4·§9·§10).
    /// 저장 대상은 <see cref="PlayerProfileState"/>의 영속 상태뿐이다: 클래스 개방·클리어, NEU 달성, 기본 난이도 기록, 지원 도전과제,
    /// 종료 유형별 누계(U13-5 중 현재 모델에 있는 승리·패배·포기 횟수), 적용된 정산 영수증 전부(`RD-13` S02, D-03).
    /// 레거시 MetaSave의 재화·카드/유물 해금·업적 플래그·통계·튜토리얼은 없다 (RP-06-F91, D-02).
    /// 결과 스냅숏·기록 차분·미완료 정산 대상은 IMP-045A 런 저장과 IMP-048 정산 장부 책임이다 (D-03).
    /// </summary>
    public sealed class OfficialProfileSaveDTO
    {
        /// <summary>클래스·난이도 조합의 정상 승리 기록 (`RD-13` D02).</summary>
        public sealed class ClassClear
        {
            public string ClassId;
            public string DifficultyId;
            public int VictoryCount;
        }

        /// <summary>영수증 1건의 U13-5 적격 실적 4개 (IMP-048 D02·D03). 권위 데이터이며 JSON 루트에 중복 저장하지 않는다.</summary>
        public sealed class Performance
        {
            public long CompletedNodeCount;
            public long ActivePlayMilliseconds;
            public long EnemyKillCount;
            public long BossKillCount;
        }

        /// <summary>
        /// 적용된 정산 1건 (`RD-13` S02, IMP-048 D03). 정산 키(<see cref="RunSettlementKey"/>: 런 ID·종료 유형·종료 노드),
        /// 그 정산이 새로 확정한 해금·업적 ID(<see cref="RunSettlementApplication"/>), U13-5 적격 실적(<see cref="Performance"/>)이다.
        /// </summary>
        public sealed class Receipt
        {
            public string RunId;
            public RunOutcome Outcome;
            public string EndNodeId;
            public List<string> NewUnlockIds = new List<string>();
            public List<string> NewAchievementIds = new List<string>();
            public Performance Performance = new Performance();
        }

        public int SaveVersion = OfficialProfileSave.CurrentVersion;
        public List<string> UnlockedClassIds = new List<string>();
        public List<ClassClear> ClassClears = new List<ClassClear>();
        public int VictoryCount;
        public int DefeatCount;
        public int ForfeitCount;
        public List<string> AchievementIds = new List<string>();
        public List<Receipt> Receipts = new List<Receipt>();
        public string LastSettledRunId;
    }

    /// <summary>
    /// 공식 프로필 저장(v3)의 인메모리 Capture·Validate·직렬화·복원 (IMP-045B, 사용자 승인 D-01~05 A안).
    /// - SaveVersion = 3 (<see cref="CurrentVersion"/>). 공식 런 저장 v4·RNG 스냅숏 v1과 독립이다. 레거시 MetaSave v0/v1과 형식이 분리되며 변환·fallback이 없다 (`RD-19` §10).
    /// - 손상·필수 누락·알 수 없는 필드·중복·없는 정의 ID·모순·미지원 버전은 거부하고, 값을 채우거나 고치지 않는다 (`RD-19` §9).
    /// - 복원은 검증이 끝난 뒤 새 <see cref="PlayerProfileState"/>를 만들 뿐이다. 정산·해금·업적 지급·커밋·파일 기록을 하지 않으며,
    ///   실패하면 아무것도 만들지 않는다. <see cref="PlayerProfile"/> 복원 진입점·커밋 경계·파일·정산 장부는 IMP-048 책임이다 (D-04).
    /// </summary>
    public static class OfficialProfileSave
    {
        public const int CurrentVersion = 3;
        public const string FileName = "official_profile_v3.json";

        private const string NecClassId = "NEC";
        private const string AchievementFinalClear = PlayerProfileState.AchievementClearFloor5;
        private const string AchievementFloorOneClear = PlayerProfileState.AchievementClearFloor1;
        /// <summary>공식 노드 ID의 최대 층 (5층 공식 런). 노드 번호는 <see cref="RunMap.NodesPerFloor"/>까지다.</summary>
        private const int MaxFloor = 5;
        private const int MaxOfficialNodes = MaxFloor * RunMap.NodesPerFloor;
        /// <summary>MVP 지원 난이도 정의 ID (`RD-13` D01, A-03).</summary>
        private static readonly string[] SupportedDifficultyIds = { RunDifficulty.NormalId };

        private static readonly string[] RootFields =
        {
            "SaveVersion", "UnlockedClassIds", "ClassClears", "VictoryCount", "DefeatCount", "ForfeitCount",
            "AchievementIds", "Receipts", "LastSettledRunId",
        };
        private static readonly string[] ClassClearFields = { "ClassId", "DifficultyId", "VictoryCount" };
        private static readonly string[] ReceiptFields = { "RunId", "Outcome", "EndNodeId", "NewUnlockIds", "NewAchievementIds", "Performance" };
        private static readonly string[] PerformanceFields = { "CompletedNodeCount", "ActivePlayMilliseconds", "EnemyKillCount", "BossKillCount" };

        // ---------- Capture ----------

        /// <summary>프로필 상태를 DTO로 옮긴다. 컬렉션은 의미를 바꾸지 않는 정규 순서(표시 순서·RunId 서수 순서)로 둔다.</summary>
        public static OfficialProfileSaveDTO Capture(PlayerProfileState state)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            return new OfficialProfileSaveDTO
            {
                SaveVersion = CurrentVersion,
                UnlockedClassIds = state.UnlockedClassIds.ToList(),
                ClassClears = state.ClassClears
                    .Select(c => new OfficialProfileSaveDTO.ClassClear { ClassId = c.ClassId, DifficultyId = c.DifficultyId, VictoryCount = c.VictoryCount })
                    .ToList(),
                VictoryCount = state.VictoryCount,
                DefeatCount = state.DefeatCount,
                ForfeitCount = state.ForfeitCount,
                AchievementIds = state.AchievementIds.ToList(),
                Receipts = state.SnapshotAppliedSettlements()
                    .OrderBy(p => p.Key.RunId, StringComparer.Ordinal)
                    .Select(p => new OfficialProfileSaveDTO.Receipt
                    {
                        RunId = p.Key.RunId,
                        Outcome = p.Key.Outcome,
                        EndNodeId = p.Key.EndNodeId,
                        NewUnlockIds = p.Value.NewUnlockIds.ToList(),
                        NewAchievementIds = p.Value.NewAchievementIds.ToList(),
                        Performance = new OfficialProfileSaveDTO.Performance
                        {
                            CompletedNodeCount = p.Value.Performance.CompletedNodeCount,
                            ActivePlayMilliseconds = p.Value.Performance.ActivePlayMilliseconds,
                            EnemyKillCount = p.Value.Performance.EnemyKillCount,
                            BossKillCount = p.Value.Performance.BossKillCount,
                        },
                    })
                    .ToList(),
                LastSettledRunId = state.LastSettledRunId,
            };
        }

        // ---------- Validate ----------

        /// <summary>
        /// 버전·필수 값·공식 ID·중복·해금 순서·NEU·업적·영수증·종료 유형별 누계를 모두 검사한다.
        /// 정상 정산 경로(<see cref="PlayerProfileState"/>.Apply)가 만들 수 있는 상태만 통과한다. 입력을 바꾸지 않는다.
        /// </summary>
        public static bool Validate(OfficialProfileSaveDTO dto, out IReadOnlyList<string> errors)
        {
            var err = new List<string>();
            errors = err;
            if (dto == null)
            {
                err.Add("profile is null");
                return false;
            }
            if (dto.SaveVersion != CurrentVersion)
                err.Add($"SaveVersion {dto.SaveVersion} is not supported (expected {CurrentVersion})");
            if (dto.UnlockedClassIds == null) err.Add("UnlockedClassIds is required");
            if (dto.ClassClears == null) err.Add("ClassClears is required");
            if (dto.AchievementIds == null) err.Add("AchievementIds is required");
            if (dto.Receipts == null) err.Add("Receipts is required");
            if (err.Count > 0 && (dto.UnlockedClassIds == null || dto.ClassClears == null || dto.AchievementIds == null || dto.Receipts == null))
                return false;

            var order = PlayerProfileState.ClassUnlockOrder;
            string neu = PlayerProfileState.NeuClassId;
            var supportedAchievements = PlayerProfileState.SupportedAchievementIds;

            // 클래스 개방 (`RD-13` C01: 신규는 NEC만, 공식 클래스 ID만)
            var unlocked = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < dto.UnlockedClassIds.Count; i++)
            {
                string id = dto.UnlockedClassIds[i];
                if (id == null || (Array.IndexOf(order, id) < 0 && id != neu))
                    err.Add($"UnlockedClassIds[{i}] '{id}' is not an official class id");
                else if (!unlocked.Add(id))
                    err.Add($"UnlockedClassIds has duplicate '{id}'");
            }
            if (!unlocked.Contains(NecClassId))
                err.Add("UnlockedClassIds must contain NEC (new profile default, RD-13 C01)");

            // 클래스·난이도 클리어 (`RD-13` D02: 영구 키는 클래스 ID + 난이도 정의 ID, NEU는 플레이·클리어 대상이 아니다)
            var cleared = new HashSet<string>(StringComparer.Ordinal);
            var clearKeys = new HashSet<(string, string)>();
            long clearVictories = 0;
            for (int i = 0; i < dto.ClassClears.Count; i++)
            {
                var c = dto.ClassClears[i];
                if (c == null)
                {
                    err.Add($"ClassClears[{i}] is null");
                    continue;
                }
                bool classOk = c.ClassId != null && Array.IndexOf(order, c.ClassId) >= 0;
                bool difficultyOk = c.DifficultyId != null && Array.IndexOf(SupportedDifficultyIds, c.DifficultyId) >= 0;
                if (!classOk) err.Add($"ClassClears[{i}].ClassId '{c.ClassId}' is not a playable official class");
                if (!difficultyOk) err.Add($"ClassClears[{i}].DifficultyId '{c.DifficultyId}' is not a supported difficulty");
                if (c.VictoryCount < 1) err.Add($"ClassClears[{i}].VictoryCount {c.VictoryCount} must be >= 1");
                else clearVictories += c.VictoryCount;
                if (!classOk || !difficultyOk) continue;
                if (!clearKeys.Add((c.ClassId, c.DifficultyId)))
                    err.Add($"ClassClears has duplicate key ({c.ClassId}, {c.DifficultyId})");
                cleared.Add(c.ClassId);
                if (!unlocked.Contains(c.ClassId))
                    err.Add($"ClassClears[{i}] clears locked class '{c.ClassId}'");
            }

            // 순차 해금 (`RD-13` §2 C02): 앞 클래스의 정상 승리 기록이 있으면 그리고 그때에만 다음 클래스가 열린다.
            for (int k = 1; k < order.Length; k++)
            {
                bool previousCleared = cleared.Contains(order[k - 1]);
                if (unlocked.Contains(order[k]) != previousCleared)
                    err.Add($"UnlockedClassIds: '{order[k]}' unlocked={unlocked.Contains(order[k])} contradicts the clear record of '{order[k - 1]}' (sequential unlock, RD-13 §2)");
            }
            // NEU (`RD-13` C03): 기본 4클래스 정상 클리어가 모두 있으면 그리고 그때에만 달성 기록이 있다.
            bool allCleared = order.All(cleared.Contains);
            if (unlocked.Contains(neu) != allCleared)
                err.Add($"UnlockedClassIds: NEU condition recorded={unlocked.Contains(neu)} contradicts the four class clears (RD-13 C03)");

            // 도전과제 (`RD-13` §7 U13-6·PM-05: 지원 정의만, 정의 ID당 1회)
            var achievements = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < dto.AchievementIds.Count; i++)
            {
                string id = dto.AchievementIds[i];
                if (id == null || Array.IndexOf(supportedAchievements, id) < 0)
                    err.Add($"AchievementIds[{i}] '{id}' is not a supported achievement");
                else if (!achievements.Add(id))
                    err.Add($"AchievementIds has duplicate '{id}'");
            }

            if (dto.VictoryCount < 0) err.Add($"VictoryCount {dto.VictoryCount} must be >= 0");
            if (dto.DefeatCount < 0) err.Add($"DefeatCount {dto.DefeatCount} must be >= 0");
            if (dto.ForfeitCount < 0) err.Add($"ForfeitCount {dto.ForfeitCount} must be >= 0");

            // 정산 영수증 (`RD-13` S02, Issue #209 "영수증 식별자 중복 금지")
            var runIds = new HashSet<string>(StringComparer.Ordinal);
            var keys = new HashSet<(string, RunOutcome, string)>();
            var unlockSources = new Dictionary<string, int>(StringComparer.Ordinal);
            var achievementSources = new Dictionary<string, int>(StringComparer.Ordinal);
            int victories = 0, defeats = 0, forfeits = 0;
            var perfVictory = RunSettlementPerformance.Zero;
            var perfDefeat = RunSettlementPerformance.Zero;
            var perfForfeit = RunSettlementPerformance.Zero;
            bool perfOverflow = false;
            for (int i = 0; i < dto.Receipts.Count; i++)
            {
                var r = dto.Receipts[i];
                if (r == null)
                {
                    err.Add($"Receipts[{i}] is null");
                    continue;
                }
                string where = $"Receipts[{i}]";
                bool runIdOk = !string.IsNullOrWhiteSpace(r.RunId);
                if (!runIdOk) err.Add($"{where}.RunId is required");
                bool ended = r.Outcome == RunOutcome.Victory || r.Outcome == RunOutcome.Defeat || r.Outcome == RunOutcome.Forfeit;
                if (!ended) err.Add($"{where}.Outcome '{r.Outcome}' is not an ended outcome");
                if (!TryParseNodeId(r.EndNodeId, out int floor, out int node))
                    err.Add($"{where}.EndNodeId '{r.EndNodeId}' is not an official node id");
                else if (r.Outcome == RunOutcome.Victory && (floor != MaxFloor || node != RunMap.NodesPerFloor))
                    // 공식 런 승리는 5층 최종 노드 정상 완료다 (RD-13 §4·T13-09). 패배·포기에는 적용하지 않는다.
                    err.Add($"{where}.EndNodeId '{r.EndNodeId}' is not the official final node {RunState.NodeId(MaxFloor, RunMap.NodesPerFloor)} for a victory (RD-13 §4)");
                if (runIdOk)
                {
                    if (!keys.Add((r.RunId, r.Outcome, r.EndNodeId)))
                        err.Add($"{where} duplicate settlement key {r.RunId}/{r.Outcome}/{r.EndNodeId}");
                    else if (!runIds.Add(r.RunId))
                        err.Add($"{where} duplicate RunId '{r.RunId}' (one settlement per run, RD-13 S02)");
                }

                switch (r.Outcome)
                {
                    case RunOutcome.Victory: victories++; break;
                    case RunOutcome.Defeat: defeats++; break;
                    case RunOutcome.Forfeit: forfeits++; break;
                }

                if (r.NewUnlockIds == null) err.Add($"{where}.NewUnlockIds is required");
                else
                {
                    var seen = new HashSet<string>(StringComparer.Ordinal);
                    foreach (string id in r.NewUnlockIds)
                    {
                        if (id == NecClassId) err.Add($"{where}.NewUnlockIds contains NEC, which is open by default (RD-13 C01)");
                        else if (id == null || (Array.IndexOf(order, id) < 0 && id != neu)) err.Add($"{where}.NewUnlockIds '{id}' is not an official class id");
                        else if (!seen.Add(id)) err.Add($"{where}.NewUnlockIds has duplicate '{id}'");
                        else unlockSources[id] = unlockSources.TryGetValue(id, out int n) ? n + 1 : 1;
                    }
                    if (r.Outcome != RunOutcome.Victory && r.NewUnlockIds.Count > 0)
                        err.Add($"{where} is not a victory but lists new unlocks (RD-13 C02)");
                }

                if (r.NewAchievementIds == null) err.Add($"{where}.NewAchievementIds is required");
                else
                {
                    var seen = new HashSet<string>(StringComparer.Ordinal);
                    foreach (string id in r.NewAchievementIds)
                    {
                        if (id == null || Array.IndexOf(supportedAchievements, id) < 0) err.Add($"{where}.NewAchievementIds '{id}' is not a supported achievement");
                        else if (!seen.Add(id)) err.Add($"{where}.NewAchievementIds has duplicate '{id}'");
                        else achievementSources[id] = achievementSources.TryGetValue(id, out int n) ? n + 1 : 1;
                    }
                    if (r.Outcome != RunOutcome.Victory && r.NewAchievementIds.Contains(AchievementFinalClear))
                        err.Add($"{where} is not a victory but lists {AchievementFinalClear} (PM-05)");
                }

                // U13-5 영수증별 Performance 검증 (IMP-048 D02·D03·D05)
                if (r.Performance == null)
                {
                    err.Add($"{where}.Performance is required");
                }
                else
                {
                    var p = r.Performance;
                    bool perfValid = true;
                    if (p.CompletedNodeCount < 0 || p.CompletedNodeCount > MaxOfficialNodes)
                    {
                        err.Add($"{where}.Performance.CompletedNodeCount {p.CompletedNodeCount} must be in [0, {MaxOfficialNodes}]");
                        perfValid = false;
                    }
                    else if (r.Outcome == RunOutcome.Victory && p.CompletedNodeCount != MaxOfficialNodes)
                    {
                        err.Add($"{where}.Performance.CompletedNodeCount {p.CompletedNodeCount} must be {MaxOfficialNodes} for a normal victory");
                        perfValid = false;
                    }
                    else if (r.NewAchievementIds != null && r.NewAchievementIds.Contains(AchievementFloorOneClear) && p.CompletedNodeCount < RunMap.NodesPerFloor)
                    {
                        err.Add($"{where}.Performance.CompletedNodeCount {p.CompletedNodeCount} must be >= {RunMap.NodesPerFloor} when {AchievementFloorOneClear} is granted");
                        perfValid = false;
                    }
                    if (p.ActivePlayMilliseconds < 0)
                    {
                        err.Add($"{where}.Performance.ActivePlayMilliseconds {p.ActivePlayMilliseconds} must be >= 0");
                        perfValid = false;
                    }
                    if (p.EnemyKillCount < 0)
                    {
                        err.Add($"{where}.Performance.EnemyKillCount {p.EnemyKillCount} must be >= 0");
                        perfValid = false;
                    }
                    if (p.BossKillCount < 0)
                    {
                        err.Add($"{where}.Performance.BossKillCount {p.BossKillCount} must be >= 0");
                        perfValid = false;
                    }
                    else if (p.EnemyKillCount >= 0 && p.BossKillCount > p.EnemyKillCount)
                    {
                        err.Add($"{where}.Performance.BossKillCount {p.BossKillCount} must be <= EnemyKillCount {p.EnemyKillCount}");
                        perfValid = false;
                    }
                    if (perfValid && ended && !perfOverflow)
                    {
                        var itemPerf = new RunSettlementPerformance(p.CompletedNodeCount, p.ActivePlayMilliseconds, p.EnemyKillCount, p.BossKillCount);
                        bool added = r.Outcome == RunOutcome.Victory
                            ? RunSettlementPerformance.TryAdd(perfVictory, itemPerf, out perfVictory)
                            : r.Outcome == RunOutcome.Defeat
                                ? RunSettlementPerformance.TryAdd(perfDefeat, itemPerf, out perfDefeat)
                                : RunSettlementPerformance.TryAdd(perfForfeit, itemPerf, out perfForfeit);
                        if (!added)
                        {
                            perfOverflow = true;
                            err.Add($"{where}.Performance causes Int64 overflow in {r.Outcome} aggregate");
                        }
                    }
                }
            }

            if (!perfOverflow
                && (!RunSettlementPerformance.TryAdd(perfVictory, perfDefeat, out var perfVD)
                    || !RunSettlementPerformance.TryAdd(perfVD, perfForfeit, out _)))
            {
                err.Add("Receipts Performance total sum overflows Int64");
            }

            // 영수증이 개방·업적을 설명해야 한다: 각 해금·업적은 정확히 한 영수증이 처음 확정했다 (C02·C03, U13-6).
            foreach (var p in unlockSources.Where(p => p.Value > 1))
                err.Add($"unlock '{p.Key}' is recorded by more than one receipt");
            foreach (string id in unlocked.Where(id => id != NecClassId && !unlockSources.ContainsKey(id)))
                err.Add($"UnlockedClassIds '{id}' has no receipt that unlocked it");
            foreach (string id in unlockSources.Keys.Where(id => !unlocked.Contains(id)))
                err.Add($"Receipts unlock '{id}' which is not in UnlockedClassIds");
            foreach (var p in achievementSources.Where(p => p.Value > 1))
                err.Add($"achievement '{p.Key}' is recorded by more than one receipt");
            foreach (string id in achievements.Where(id => !achievementSources.ContainsKey(id)))
                err.Add($"AchievementIds '{id}' has no receipt that granted it");
            foreach (string id in achievementSources.Keys.Where(id => !achievements.Contains(id)))
                err.Add($"Receipts grant '{id}' which is not in AchievementIds");
            // 최종 클리어 업적은 정상 승리만, 첫 승리 정산에서 반드시 확정된다 (PM-05).
            if (victories > 0 && !achievements.Contains(AchievementFinalClear))
                err.Add($"{AchievementFinalClear} is missing although a victory was settled");
            if (victories == 0 && achievements.Contains(AchievementFinalClear))
                err.Add($"{AchievementFinalClear} is recorded without a settled victory");
            // 정상 승리는 1층 정상 완료를 포함한다. 1층 업적은 승리 정산 또는 그 전의 패배·포기 정산 중 하나에서 이미 확정됐어야 한다 (PM-05, T13-27·30).
            if (victories > 0 && !achievements.Contains(AchievementFloorOneClear))
                err.Add($"{AchievementFloorOneClear} is missing although a victory was settled");

            // 종료 유형별 누계 (U13-5): 유형마다 그 유형의 영수증 수와 같다. 승리 수는 클리어 횟수 합과도 같다.
            if (dto.VictoryCount != victories) err.Add($"VictoryCount {dto.VictoryCount} != victory receipts {victories}");
            if (dto.DefeatCount != defeats) err.Add($"DefeatCount {dto.DefeatCount} != defeat receipts {defeats}");
            if (dto.ForfeitCount != forfeits) err.Add($"ForfeitCount {dto.ForfeitCount} != forfeit receipts {forfeits}");
            if (clearVictories != dto.VictoryCount)
                err.Add($"VictoryCount {dto.VictoryCount} != sum of ClassClears VictoryCount {clearVictories}");

            // 마지막 정산 런 ID: 영수증이 없으면 null, 있으면 그중 하나를 가리킨다.
            if (dto.Receipts.Count == 0)
            {
                if (dto.LastSettledRunId != null) err.Add($"LastSettledRunId '{dto.LastSettledRunId}' must be null when there are no receipts");
            }
            else if (dto.LastSettledRunId == null)
                err.Add("LastSettledRunId is required when receipts exist");
            else if (!runIds.Contains(dto.LastSettledRunId))
                err.Add($"LastSettledRunId '{dto.LastSettledRunId}' does not reference a receipt");

            return err.Count == 0;
        }

        // ---------- Restore ----------

        /// <summary>검증한 뒤 새 프로필 상태를 만든다. 실패하면 <see cref="OfficialProfileSaveFormatException"/>이며 아무것도 만들지 않는다.</summary>
        public static PlayerProfileState Restore(OfficialProfileSaveDTO dto)
        {
            if (!TryRestore(dto, out var state, out var errors))
                throw new OfficialProfileSaveFormatException("OfficialProfileSave restore rejected: " + string.Join("; ", errors));
            return state;
        }

        /// <summary>
        /// 검증을 모두 통과한 경우에만 새 <see cref="PlayerProfileState"/>를 돌려준다. 실패하면 null과 오류다.
        /// 기존 상태·입력 DTO를 바꾸지 않고, 정산·해금·업적 평가·커밋·파일 기록을 하지 않으며, 신규 프로필로 대체하지 않는다.
        /// 영수증을 다시 적용해 상태를 만들지 않고 저장된 값을 그대로 옮긴다.
        /// </summary>
        public static bool TryRestore(OfficialProfileSaveDTO dto, out PlayerProfileState state, out IReadOnlyList<string> errors)
        {
            state = null;
            if (!Validate(dto, out errors)) return false;

            var unlocked = new HashSet<string>(dto.UnlockedClassIds, StringComparer.Ordinal);
            var clears = new Dictionary<(string ClassId, string DifficultyId), int>();
            foreach (var c in dto.ClassClears) clears.Add((c.ClassId, c.DifficultyId), c.VictoryCount);
            var applied = new Dictionary<RunSettlementKey, RunSettlementApplication>();
            var appliedByRunId = new Dictionary<string, RunSettlementKey>(StringComparer.Ordinal);
            foreach (var r in dto.Receipts.OrderBy(x => x.RunId, StringComparer.Ordinal))
            {
                var key = new RunSettlementKey(r.RunId, r.Outcome, r.EndNodeId);
                var perf = new RunSettlementPerformance(
                    r.Performance.CompletedNodeCount,
                    r.Performance.ActivePlayMilliseconds,
                    r.Performance.EnemyKillCount,
                    r.Performance.BossKillCount);
                applied.Add(key, new RunSettlementApplication(r.NewUnlockIds.ToArray(), r.NewAchievementIds.ToArray(), perf));
                appliedByRunId.Add(r.RunId, key);
            }
            var achievements = new HashSet<string>(dto.AchievementIds, StringComparer.Ordinal);
            state = new PlayerProfileState(unlocked, clears, dto.VictoryCount, dto.DefeatCount, dto.ForfeitCount,
                applied, appliedByRunId, dto.LastSettledRunId, achievements);
            return true;
        }

        // ---------- JSON ----------

        /// <summary>유효한 DTO만 쓴다. 필드 순서는 고정이며 같은 DTO는 같은 문자열이 된다.</summary>
        public static string ToJson(OfficialProfileSaveDTO dto)
        {
            if (!Validate(dto, out var errors))
                throw new OfficialProfileSaveFormatException("OfficialProfileSave write rejected: " + string.Join("; ", errors));
            var b = new StringBuilder();
            b.Append("{\"SaveVersion\":").Append(dto.SaveVersion.ToString(CultureInfo.InvariantCulture));
            b.Append(",\"UnlockedClassIds\":"); WriteStrings(b, dto.UnlockedClassIds);
            b.Append(",\"ClassClears\":[");
            for (int i = 0; i < dto.ClassClears.Count; i++)
            {
                var c = dto.ClassClears[i];
                if (i > 0) b.Append(',');
                b.Append("{\"ClassId\":"); WriteString(b, c.ClassId);
                b.Append(",\"DifficultyId\":"); WriteString(b, c.DifficultyId);
                b.Append(",\"VictoryCount\":").Append(c.VictoryCount.ToString(CultureInfo.InvariantCulture)).Append('}');
            }
            b.Append(']');
            b.Append(",\"VictoryCount\":").Append(dto.VictoryCount.ToString(CultureInfo.InvariantCulture));
            b.Append(",\"DefeatCount\":").Append(dto.DefeatCount.ToString(CultureInfo.InvariantCulture));
            b.Append(",\"ForfeitCount\":").Append(dto.ForfeitCount.ToString(CultureInfo.InvariantCulture));
            b.Append(",\"AchievementIds\":"); WriteStrings(b, dto.AchievementIds);
            b.Append(",\"Receipts\":[");
            for (int i = 0; i < dto.Receipts.Count; i++)
            {
                var r = dto.Receipts[i];
                if (i > 0) b.Append(',');
                b.Append("{\"RunId\":"); WriteString(b, r.RunId);
                b.Append(",\"Outcome\":"); WriteString(b, r.Outcome.ToString());
                b.Append(",\"EndNodeId\":"); WriteString(b, r.EndNodeId);
                b.Append(",\"NewUnlockIds\":"); WriteStrings(b, r.NewUnlockIds);
                b.Append(",\"NewAchievementIds\":"); WriteStrings(b, r.NewAchievementIds);
                b.Append(",\"Performance\":{\"CompletedNodeCount\":")
                    .Append(r.Performance.CompletedNodeCount.ToString(CultureInfo.InvariantCulture))
                    .Append(",\"ActivePlayMilliseconds\":")
                    .Append(r.Performance.ActivePlayMilliseconds.ToString(CultureInfo.InvariantCulture))
                    .Append(",\"EnemyKillCount\":")
                    .Append(r.Performance.EnemyKillCount.ToString(CultureInfo.InvariantCulture))
                    .Append(",\"BossKillCount\":")
                    .Append(r.Performance.BossKillCount.ToString(CultureInfo.InvariantCulture))
                    .Append('}');
                b.Append('}');
            }
            b.Append(']');
            b.Append(",\"LastSettledRunId\":"); WriteString(b, dto.LastSettledRunId);
            b.Append('}');
            return b.ToString();
        }

        public static OfficialProfileSaveDTO FromJson(string json)
        {
            if (!TryFromJson(json, out var dto, out string error))
                throw new OfficialProfileSaveFormatException("OfficialProfileSave read rejected: " + error);
            return dto;
        }

        /// <summary>
        /// 정확한 필드 집합·타입·Int32 범위로 읽은 뒤 <see cref="Validate"/>까지 통과해야 성공이다.
        /// 레거시 MetaSave(v0/v1, 버전 숫자만 바꾼 것 포함)는 필드 집합이 달라 거부된다. 실패하면 dto는 null이다.
        /// </summary>
        public static bool TryFromJson(string json, out OfficialProfileSaveDTO dto, out string error)
        {
            dto = null;
            if (json == null)
            {
                error = "json is null";
                return false;
            }
            object parsed;
            try { parsed = Json.ParseExactIntegers(json); }
            catch (FormatException ex)
            {
                error = "corrupted json: " + ex.Message;
                return false;
            }
            catch (OverflowException ex)
            {
                error = "corrupted json: " + ex.Message;
                return false;
            }
            if (!(parsed is Dictionary<string, object> root))
            {
                error = "root is not a JSON object";
                return false;
            }
            if (!ExactFields(root, RootFields, "root", out error)) return false;

            var result = new OfficialProfileSaveDTO();
            if (!ReadInt(root, "SaveVersion", "root", out result.SaveVersion, out error)) return false;
            if (result.SaveVersion != CurrentVersion)
            {
                error = $"SaveVersion {result.SaveVersion} is not supported (expected {CurrentVersion})";
                return false;
            }
            if (!ReadStringList(root, "UnlockedClassIds", "root", out result.UnlockedClassIds, out error)) return false;
            if (!ReadObjectList(root, "ClassClears", "root", out var clears, out error)) return false;
            result.ClassClears = new List<OfficialProfileSaveDTO.ClassClear>();
            for (int i = 0; i < clears.Count; i++)
            {
                string where = $"ClassClears[{i}]";
                var o = clears[i];
                if (!ExactFields(o, ClassClearFields, where, out error)) return false;
                var c = new OfficialProfileSaveDTO.ClassClear();
                if (!ReadString(o, "ClassId", where, out c.ClassId, out error)) return false;
                if (!ReadString(o, "DifficultyId", where, out c.DifficultyId, out error)) return false;
                if (!ReadInt(o, "VictoryCount", where, out c.VictoryCount, out error)) return false;
                result.ClassClears.Add(c);
            }
            if (!ReadInt(root, "VictoryCount", "root", out result.VictoryCount, out error)) return false;
            if (!ReadInt(root, "DefeatCount", "root", out result.DefeatCount, out error)) return false;
            if (!ReadInt(root, "ForfeitCount", "root", out result.ForfeitCount, out error)) return false;
            if (!ReadStringList(root, "AchievementIds", "root", out result.AchievementIds, out error)) return false;
            if (!ReadObjectList(root, "Receipts", "root", out var receipts, out error)) return false;
            result.Receipts = new List<OfficialProfileSaveDTO.Receipt>();
            for (int i = 0; i < receipts.Count; i++)
            {
                string where = $"Receipts[{i}]";
                var o = receipts[i];
                if (!ExactFields(o, ReceiptFields, where, out error)) return false;
                var r = new OfficialProfileSaveDTO.Receipt();
                if (!ReadString(o, "RunId", where, out r.RunId, out error)) return false;
                if (!ReadString(o, "Outcome", where, out string outcome, out error)) return false;
                if (!TryParseEndedOutcome(outcome, out r.Outcome))
                {
                    error = $"{where}.Outcome '{outcome}' is not an ended outcome";
                    return false;
                }
                if (!ReadString(o, "EndNodeId", where, out r.EndNodeId, out error)) return false;
                if (!ReadStringList(o, "NewUnlockIds", where, out r.NewUnlockIds, out error)) return false;
                if (!ReadStringList(o, "NewAchievementIds", where, out r.NewAchievementIds, out error)) return false;
                if (!(o["Performance"] is Dictionary<string, object> po))
                {
                    error = $"{where}.Performance must be an object";
                    return false;
                }
                string perfWhere = where + ".Performance";
                if (!ExactFields(po, PerformanceFields, perfWhere, out error)) return false;
                r.Performance = new OfficialProfileSaveDTO.Performance();
                if (!ReadLong(po, "CompletedNodeCount", perfWhere, out r.Performance.CompletedNodeCount, out error)) return false;
                if (!ReadLong(po, "ActivePlayMilliseconds", perfWhere, out r.Performance.ActivePlayMilliseconds, out error)) return false;
                if (!ReadLong(po, "EnemyKillCount", perfWhere, out r.Performance.EnemyKillCount, out error)) return false;
                if (!ReadLong(po, "BossKillCount", perfWhere, out r.Performance.BossKillCount, out error)) return false;
                result.Receipts.Add(r);
            }
            if (root["LastSettledRunId"] == null) result.LastSettledRunId = null;
            else if (root["LastSettledRunId"] is string last) result.LastSettledRunId = last;
            else
            {
                error = "root.LastSettledRunId must be null or a string";
                return false;
            }

            if (!Validate(result, out var errors))
            {
                error = string.Join("; ", errors);
                return false;
            }
            dto = result;
            error = null;
            return true;
        }

        // ---------- helpers ----------

        /// <summary>공식 노드 ID `F{층}-N{번호}` (`RunState.NodeId`). 층 1~5, 번호 1~<see cref="RunMap.NodesPerFloor"/>, 앞자리 0·공백 없음.</summary>
        private static bool TryParseNodeId(string id, out int floor, out int node)
        {
            floor = 0;
            node = 0;
            if (id == null) return false;
            int dash = id.IndexOf("-N", StringComparison.Ordinal);
            if (!id.StartsWith("F", StringComparison.Ordinal) || dash < 2) return false;
            if (!TryParseSmallPositive(id.Substring(1, dash - 1), out floor) || !TryParseSmallPositive(id.Substring(dash + 2), out node)) return false;
            return floor <= MaxFloor && node <= RunMap.NodesPerFloor
                && string.Equals(RunState.NodeId(floor, node), id, StringComparison.Ordinal);
        }

        private static bool TryParseSmallPositive(string s, out int value)
        {
            value = 0;
            if (s.Length == 0 || s.Length > 2 || s[0] == '0') return false;
            foreach (char ch in s)
            {
                if (ch < '0' || ch > '9') return false;
                value = value * 10 + (ch - '0');
            }
            return value > 0;
        }

        private static bool TryParseEndedOutcome(string name, out RunOutcome outcome)
        {
            switch (name)
            {
                case "Victory": outcome = RunOutcome.Victory; return true;
                case "Defeat": outcome = RunOutcome.Defeat; return true;
                case "Forfeit": outcome = RunOutcome.Forfeit; return true;
                default: outcome = RunOutcome.InProgress; return false;
            }
        }

        private static bool ExactFields(Dictionary<string, object> o, string[] fields, string where, out string error)
        {
            foreach (string f in fields)
            {
                if (!o.ContainsKey(f))
                {
                    error = $"{where} is missing required field '{f}'";
                    return false;
                }
            }
            foreach (string k in o.Keys)
            {
                if (Array.IndexOf(fields, k) < 0)
                {
                    error = $"{where} contains unknown or forbidden field '{k}'";
                    return false;
                }
            }
            error = null;
            return true;
        }

        private static bool ReadInt(Dictionary<string, object> o, string field, string where, out int value, out string error)
        {
            if (!(o[field] is long l) || l < int.MinValue || l > int.MaxValue)
            {
                value = 0;
                error = $"{where}.{field} must be an Int32";
                return false;
            }
            value = (int)l;
            error = null;
            return true;
        }

        private static bool ReadLong(Dictionary<string, object> o, string field, string where, out long value, out string error)
        {
            if (!(o[field] is long l))
            {
                value = 0;
                error = $"{where}.{field} must be an Int64";
                return false;
            }
            value = l;
            error = null;
            return true;
        }

        private static bool ReadString(Dictionary<string, object> o, string field, string where, out string value, out string error)
        {
            value = o[field] as string;
            error = value == null ? $"{where}.{field} must be a string" : null;
            return value != null;
        }

        private static bool ReadStringList(Dictionary<string, object> o, string field, string where, out List<string> value, out string error)
        {
            value = null;
            if (!(o[field] is List<object> list))
            {
                error = $"{where}.{field} must be an array of strings";
                return false;
            }
            var result = new List<string>(list.Count);
            for (int i = 0; i < list.Count; i++)
            {
                if (!(list[i] is string s))
                {
                    error = $"{where}.{field}[{i}] must be a string";
                    return false;
                }
                result.Add(s);
            }
            value = result;
            error = null;
            return true;
        }

        private static bool ReadObjectList(Dictionary<string, object> o, string field, string where, out List<Dictionary<string, object>> value, out string error)
        {
            value = null;
            if (!(o[field] is List<object> list))
            {
                error = $"{where}.{field} must be an array of objects";
                return false;
            }
            var result = new List<Dictionary<string, object>>(list.Count);
            for (int i = 0; i < list.Count; i++)
            {
                if (!(list[i] is Dictionary<string, object> item))
                {
                    error = $"{where}.{field}[{i}] must be an object";
                    return false;
                }
                result.Add(item);
            }
            value = result;
            error = null;
            return true;
        }

        private static void WriteStrings(StringBuilder b, List<string> values)
        {
            b.Append('[');
            for (int i = 0; i < values.Count; i++)
            {
                if (i > 0) b.Append(',');
                WriteString(b, values[i]);
            }
            b.Append(']');
        }

        private static void WriteString(StringBuilder b, string s)
        {
            if (s == null)
            {
                b.Append("null");
                return;
            }
            b.Append('"');
            foreach (char ch in s)
            {
                switch (ch)
                {
                    case '"': b.Append("\\\""); break;
                    case '\\': b.Append("\\\\"); break;
                    case '\n': b.Append("\\n"); break;
                    case '\r': b.Append("\\r"); break;
                    case '\t': b.Append("\\t"); break;
                    default:
                        if (ch < 0x20) b.Append("\\u").Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                        else b.Append(ch);
                        break;
                }
            }
            b.Append('"');
        }
    }
}
