using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>정상 종료한 전체 런 1건을 공식 정산까지 이어 본 결과 (IMP-062, FV-12).</summary>
    public sealed class OfficialFullRunSettlementRecord
    {
        /// <summary>정산 대상이 아닌 종료(미완료·오류·불법 명령)면 false다. 그런 런은 정산하지 않는 것이 맞다.</summary>
        public bool IsApplicable { get; internal set; }
        public bool NewRunBlockedWhilePending { get; internal set; }
        public bool NotResumableAsPlayable { get; internal set; }
        public bool Settled { get; internal set; }
        public int RecordedRuns { get; internal set; }
        /// <summary>정산 뒤 런 파일이 남은 상태로 꺼졌다 켜진 경우. 처음 영수증을 다시 쓰고 프로필은 그대로여야 한다.</summary>
        public bool ReplayReusedReceipt { get; internal set; }
        public bool ProfileUnchangedByReplay { get; internal set; }
        public IReadOnlyList<string> Issues { get; internal set; } = Array.Empty<string>();
        public bool IsConsistent => Issues.Count == 0;
    }

    /// <summary>
    /// 시뮬레이터가 메모리 저장소에 남긴 공식 런 파일을 공식 정산 경로(<see cref="OfficialSettlementRecovery"/>)에 그대로 넣어 본다.
    /// 프로필도 같은 메모리 저장소에 새로 만들며 실제 사용자 파일은 열지 않는다.
    /// </summary>
    internal static class OfficialFullRunSettlement
    {
        private const string ProfileDir = "mem://official-sim-profile";

        public static OfficialFullRunSettlementRecord Verify(OfficialSimResult result, SimMemoryFileSystem files, OfficialProductCatalog catalog)
        {
            var record = new OfficialFullRunSettlementRecord
            {
                IsApplicable = result.Outcome == OfficialSimOutcome.Victory || result.Outcome == OfficialSimOutcome.Defeat || result.Outcome == OfficialSimOutcome.Forfeited
            };
            var issues = new List<string>();
            record.Issues = issues;
            var runs = new OfficialRunCheckpointStore(OfficialCoreSimulator.VirtualSaveDir, files);
            var profiles = new OfficialProfileFileStore(ProfileDir, files);
            if (!TryPrepareProfile(result.ClassId, files, profiles, out var before)) { issues.Add("PROFILE_CREATE_FAILED"); return record; }
            string profileBefore = files.ReadAllText(profiles.FilePath);
            string runFile = files.Exists(runs.FilePath) ? files.ReadAllText(runs.FilePath) : null;

            if (!record.IsApplicable)
            {
                // 미완료·오류 런이 정상 패배처럼 정산되면 안 된다.
                var refused = OfficialSettlementRecovery.TrySettlePendingFromFiles(runs, profiles, catalog, out _);
                if (refused == OfficialSettlementRecoveryStatus.Settled) issues.Add("UNFINISHED_RUN_WAS_SETTLED");
                if (files.ReadAllText(profiles.FilePath) != profileBefore) issues.Add("UNFINISHED_RUN_CHANGED_PROFILE");
                return record;
            }

            var loaded = runs.TryLoad(catalog, out var dto, out _, out _);
            if (loaded != OfficialCheckpointStatus.Ok || dto.Phase != OfficialRunSavePhase.SettlementPending || dto.Settlement == null)
            {
                issues.Add("RUN_FILE_NOT_SETTLEMENT_PENDING:" + loaded);
                return record;
            }
            CheckNoDuplicates(dto, result, issues);

            record.NewRunBlockedWhilePending = OfficialRunCheckpointSession.TryStartNew(runs, catalog, "SIM-RUN-BLOCKED-PROBE", result.Seed, "NEC",
                RunStartProfile.FromMeta(MetaSaveDTO.New()), out _) == OfficialCheckpointStatus.SettlementPending;
            if (!record.NewRunBlockedWhilePending) issues.Add("NEW_RUN_NOT_BLOCKED");
            record.NotResumableAsPlayable = OfficialRunCheckpointSession.TryResume(runs, catalog, out var playable, out _, out _) == OfficialCheckpointStatus.SettlementPending && playable == null;
            if (!record.NotResumableAsPlayable) issues.Add("SETTLEMENT_PENDING_WAS_PLAYABLE");
            if (files.ReadAllText(runs.FilePath) != runFile) issues.Add("RUN_FILE_CHANGED_BEFORE_SETTLEMENT");

            var status = OfficialSettlementRecovery.TrySettlePendingFromFiles(runs, profiles, catalog, out var first);
            record.Settled = status == OfficialSettlementRecoveryStatus.Settled;
            if (!record.Settled) { issues.Add("SETTLEMENT_FAILED:" + status + ":" + first?.Error); return record; }
            string settledProfile = files.ReadAllText(profiles.FilePath);
            record.RecordedRuns = first.ProfileState.SettledRunCount - before.SettledRunCount;
            if (record.RecordedRuns != 1) issues.Add("RECORDED_RUNS:" + record.RecordedRuns);
            CheckReceipt(first, before, result, issues);
            if (files.Exists(runs.FilePath)) issues.Add("RUN_FILE_LEFT_AFTER_SETTLEMENT");
            if (OfficialSettlementRecovery.TrySettlePendingFromFiles(runs, profiles, catalog, out _) != OfficialSettlementRecoveryStatus.NoPendingSettlement) issues.Add("SECOND_SETTLEMENT_ACCEPTED");

            // 프로필은 저장됐지만 런 파일을 지우기 전에 꺼진 경우를 되살린다.
            files.WriteAllText(runs.FilePath, runFile);
            var replay = OfficialSettlementRecovery.TrySettlePendingFromFiles(runs, profiles, catalog, out var second);
            record.ReplayReusedReceipt = replay == OfficialSettlementRecoveryStatus.Settled && second.ReusedExistingProfileReceipt;
            if (!record.ReplayReusedReceipt) issues.Add("REPLAY_DID_NOT_REUSE_RECEIPT:" + replay);
            record.ProfileUnchangedByReplay = files.ReadAllText(profiles.FilePath) == settledProfile;
            if (!record.ProfileUnchangedByReplay) issues.Add("PROFILE_CHANGED_BY_REPLAY");
            return record;
        }

        /// <summary>
        /// 시뮬레이터는 모든 클래스를 바로 시작할 수 있지만, 프로필은 앞 클래스를 이겨야 열리는 클래스의 런만 받는다 (RD-13 §2).
        /// 그래서 이 클래스가 열려 있도록 앞 클래스의 승리 기록만 미리 갖춘 프로필을 공식 저장 형식으로 만든다. 검증할 런의 기록은 넣지 않는다.
        /// </summary>
        private static bool TryPrepareProfile(string classId, SimMemoryFileSystem files, OfficialProfileFileStore profiles, out PlayerProfileState state)
        {
            if (profiles.TryCreateNew(out state, out _, out _) != OfficialProfileStoreStatus.Ok) return false;
            int index = Array.IndexOf(PlayerProfileState.ClassUnlockOrder, classId);
            if (index <= 0) return index == 0;

            var unlocked = new HashSet<string>(PlayerProfileState.ClassUnlockOrder.Take(index + 1), StringComparer.Ordinal);
            var clears = new Dictionary<(string ClassId, string DifficultyId), int>();
            var applied = new Dictionary<RunSettlementKey, RunSettlementApplication>();
            var byRunId = new Dictionary<string, RunSettlementKey>(StringComparer.Ordinal);
            var performance = new RunSettlementPerformance(OfficialFullRunSuite.NodesPerRun, 0, RunMapLayout.FloorCount, RunMapLayout.FloorCount);
            string last = null;
            for (int i = 0; i < index; i++)
            {
                last = "SIM-UNLOCK-" + PlayerProfileState.ClassUnlockOrder[i];
                var key = new RunSettlementKey(last, RunOutcome.Victory, RunState.NodeId(RunMapLayout.FloorCount, RunMap.NodesPerFloor));
                clears.Add((PlayerProfileState.ClassUnlockOrder[i], RunDifficulty.NormalId), 1);
                applied.Add(key, new RunSettlementApplication(new[] { PlayerProfileState.ClassUnlockOrder[i + 1] },
                    i == 0 ? PlayerProfileState.SupportedAchievementIds : Array.Empty<string>(), performance));
                byRunId.Add(last, key);
            }
            var prepared = new PlayerProfileState(unlocked, clears, index, 0, 0, applied, byRunId, last, new HashSet<string>(PlayerProfileState.SupportedAchievementIds, StringComparer.Ordinal));
            files.WriteAllText(profiles.FilePath, OfficialProfileSave.ToJson(OfficialProfileSave.Capture(prepared)));
            return profiles.TryLoad(out state, out _, out _) == OfficialProfileStoreStatus.Ok && state.IsClassUnlocked(classId);
        }

        private static void CheckNoDuplicates(OfficialRunSaveDTO dto, OfficialSimResult result, List<string> issues)
        {
            if (!string.Equals(dto.RunId, OfficialCoreSimulator.FullRunId(result.ClassId, result.Seed), StringComparison.Ordinal)) issues.Add("RUN_ID_MISMATCH");
            if (!Distinct(dto.Settlement.CompletedNodeIds)) issues.Add("DUPLICATE_COMPLETED_NODE");
            if (!dto.Settlement.CompletedNodeIds.SequenceEqual(result.VisitedNodeIds)) issues.Add("COMPLETED_NODES_DIFFER_FROM_RESULT");
            if (!Distinct(result.FinalRelicIds)) issues.Add("DUPLICATE_RELIC");
            if (!Distinct(dto.Settlement.BossKills.Select(k => (k.BossDefinitionId, k.Floor)))) issues.Add("DUPLICATE_BOSS_KILL");
        }

        private static void CheckReceipt(OfficialSettlementRecoveryResult settled, PlayerProfileState before, OfficialSimResult result, List<string> issues)
        {
            var profile = settled.ProfileState;
            var expected = result.Outcome == OfficialSimOutcome.Victory ? (1, 0, 0) : result.Outcome == OfficialSimOutcome.Defeat ? (0, 1, 0) : (0, 0, 1);
            if ((profile.VictoryCount - before.VictoryCount, profile.DefeatCount - before.DefeatCount, profile.ForfeitCount - before.ForfeitCount) != expected) issues.Add("PROFILE_OUTCOME_COUNT_MISMATCH");
            bool unlockExpected = result.Outcome == OfficialSimOutcome.Victory;
            if (settled.Receipt.NewUnlockIds.Count > 0 != unlockExpected) issues.Add("UNLOCK_MISMATCH:" + string.Join(",", settled.Receipt.NewUnlockIds));
            if (!settled.Receipt.NewUnlockIds.All(profile.IsClassUnlocked) || profile.UnlockedClassIds.Count != before.UnlockedClassIds.Count + settled.Receipt.NewUnlockIds.Count) issues.Add("UNLOCK_NOT_RECORDED_ONCE");
            if (settled.Receipt.Performance.CompletedNodeCount != result.NodesCompleted) issues.Add("RECEIPT_NODE_COUNT_MISMATCH");
            if (!RunSettlementPerformance.TryAdd(before.TotalPerformance, settled.Receipt.Performance, out var total) || !profile.TotalPerformance.Equals(total)) issues.Add("PROFILE_TOTAL_DIFFERS_FROM_RECEIPT");
        }

        private static bool Distinct<T>(IEnumerable<T> items) => items.GroupBy(x => x).All(g => g.Count() == 1);
    }
}
