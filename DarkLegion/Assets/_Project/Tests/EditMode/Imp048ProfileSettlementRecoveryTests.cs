using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-048 (#211) 공식 프로필 v3 파일 저장·복원, U13-5 적격 실적 4개 영구 누계, H01 정산 복구 집중 테스트 (TEST-01~18).
    /// TEST-11, TEST-12, TEST-15, TEST-16은 실제 파일 시스템 래퍼에 오류를 주입하고 새 Store/세션을 생성해 복구를 검증한다.
    /// </summary>
    [TestFixture]
    [Category("IMP_048")]
    public sealed class Imp048ProfileSettlementRecoveryTests
    {
        private OfficialProductCatalog _official;
        private string _tempRoot;

        private sealed class FakePlayClock : IRunPlayClock
        {
            public long MonotonicMilliseconds { get; set; }
        }

        /// <summary>실제 디스크 파일 시스템 위에 오류를 주입할 수 있는 래퍼 (TEST-11/12/15/16).</summary>
        private sealed class FaultInjectingSaveFileSystem : ISaveFileSystem
        {
            private readonly PhysicalSaveFileSystem _inner = new PhysicalSaveFileSystem();
            public Func<string, bool> FailWriteOnPath { get; set; }
            public Func<string, bool> FailReplaceOnDestination { get; set; }
            public Func<string, bool> FailMoveOnDestination { get; set; }
            public Func<string, bool> FailDeleteOnPath { get; set; }

            public void CreateDirectory(string path) => _inner.CreateDirectory(path);
            public bool Exists(string path) => _inner.Exists(path);
            public string ReadAllText(string path) => _inner.ReadAllText(path);

            public void WriteAllText(string path, string contents)
            {
                if (FailWriteOnPath != null && FailWriteOnPath(path))
                    throw new IOException("injected write failure: " + path);
                _inner.WriteAllText(path, contents);
            }

            public void Move(string source, string destination)
            {
                if (FailMoveOnDestination != null && FailMoveOnDestination(destination))
                    throw new IOException("injected move failure: " + destination);
                _inner.Move(source, destination);
            }

            public void Replace(string source, string destination)
            {
                if (FailReplaceOnDestination != null && FailReplaceOnDestination(destination))
                    throw new IOException("injected replace failure: " + destination);
                _inner.Replace(source, destination);
            }

            public void Delete(string path)
            {
                if (FailDeleteOnPath != null && FailDeleteOnPath(path))
                    throw new IOException("injected delete failure: " + path);
                _inner.Delete(path);
            }

            public string[] GetFiles(string path, string pattern) => _inner.GetFiles(path, pattern);
        }

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            string dir = Path.Combine(RepoRoot(), "DarkLegion", "OfficialCatalog");
            _official = OfficialProductCatalog.LoadRequired(dir);
        }

        [SetUp]
        public void SetUp()
        {
            _tempRoot = Path.Combine(Path.GetTempPath(), "dl-imp048-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempRoot);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_tempRoot))
            {
                try { Directory.Delete(_tempRoot, recursive: true); }
                catch (IOException) { }
            }
        }

        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (dir != null)
            {
                if (Directory.Exists(Path.Combine(dir.FullName, "DarkLegion", "OfficialCatalog")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new InvalidOperationException("Repository root not found");
        }

        private OfficialProfileFileStore NewProfileStore(ISaveFileSystem fs = null) =>
            new OfficialProfileFileStore(_tempRoot, fs);

        private OfficialRunCheckpointStore NewRunStore(ISaveFileSystem fs = null) =>
            new OfficialRunCheckpointStore(_tempRoot, fs);

        private string OfficialBossId() => _official.Combat.Enemies.First(e => e.Kind == OfficialEnemyKind.Boss).Id;

        private OfficialRunCheckpointSession StartOfficialSession(
            OfficialRunCheckpointStore runStore,
            OfficialProfileFileStore profileStore,
            string runId,
            string classId,
            long seed = 48001L)
        {
            var startProfile = OfficialSettlementRecovery.ReadOfficialRunStartProfile(runStore, profileStore, _official);
            var status = OfficialRunCheckpointSession.TryStartNew(
                runStore, _official, runId, seed, classId, startProfile, out var session);
            Assert.AreEqual(OfficialCheckpointStatus.Ok, status, $"Start failed for {runId}/{classId}");
            return session;
        }

        private void SeedRunStats(RunState run, long activeMs, int enemyKills, int bossKills)
        {
            string bossId = OfficialBossId();
            var killKeys = Enumerable.Range(1, enemyKills).Select(i => $"{run.RunId}|S1|E{i}").ToArray();
            var bosses = Enumerable.Range(1, bossKills).Select(i => new RunBossKillRecord(bossId, i, $"{run.RunId}#B{i}")).ToArray();
            run.Statistics.RestorePersistentState(
                activeMs,
                killKeys,
                new[] { $"{run.RunId}#B1" },
                new[] { $"{run.RunId}:F1-N1" },
                bosses);
        }

        private void CompleteNodes(RunState run, int count)
        {
            for (int i = 0; i < count; i++)
            {
                string nodeId = run.CurrentNodeId;
                Assert.IsTrue(RunProgression.TryConfirmNodeEffect(run, run.RunId, nodeId, "Imp048:" + nodeId, out _, out var st, "Imp048"), st.ToString());
                Assert.IsTrue(RunFlow.TryCompleteNode(run, run.RunId, nodeId, out var res), res?.Status.ToString());
            }
        }

        /// <summary>공식 런을 실제 체크포인트 파일(SettlementPending)까지 진행해 저장한다.</summary>
        private void PersistSettlementPendingRun(
            OfficialRunCheckpointStore runStore,
            OfficialProfileFileStore profileStore,
            string runId,
            string classId,
            RunOutcome desiredOutcome,
            int completedNodesBeforeEnd,
            long activeMs,
            int enemyKills,
            int bossKills,
            bool emptyDeckDefeat = false)
        {
            var session = StartOfficialSession(runStore, profileStore, runId, classId, seed: 48000L + enemyKills);
            var run = session.Run;

            if (desiredOutcome == RunOutcome.Victory)
            {
                CompleteNodes(run, 44);
                SeedRunStats(run, activeMs, enemyKills, bossKills);
                string finalNode = run.CurrentNodeId;
                Assert.AreEqual("F5-N9", finalNode);
                Assert.IsTrue(RunProgression.TryConfirmNodeEffect(run, run.RunId, finalNode, "Imp048:FinalBoss", out _, out _, "Imp048"));
                var st = session.TryCompleteNode(out _);
                Assert.AreEqual(OfficialCheckpointStatus.Ok, st);
                Assert.AreEqual(OfficialRunSavePhase.SettlementPending, session.Phase);
                Assert.AreEqual(RunOutcome.Victory, run.Outcome);
                return;
            }

            if (completedNodesBeforeEnd > 0)
                CompleteNodes(run, completedNodesBeforeEnd);
            SeedRunStats(run, activeMs, enemyKills, bossKills);

            if (desiredOutcome == RunOutcome.Forfeit)
            {
                var st = session.TryForfeit();
                Assert.AreEqual(OfficialCheckpointStatus.Ok, st);
                Assert.AreEqual(OfficialRunSavePhase.SettlementPending, session.Phase);
                return;
            }

            // Defeat (HP 0 or empty deck)
            if (emptyDeckDefeat)
                run.RecordEmptyDeckDefeat("SHOP:F2-N1:REMOVE");
            else
            {
                run.CurrentHp = 0;
                run.Outcome = RunOutcome.Defeat;
            }
            Assert.AreEqual(RunEndStatus.Confirmed, RunEndFlow.TryConfirmEnd(run, run.RunId, out _));
            var dto = OfficialRunSave.Capture(run, OfficialRunSavePhase.SettlementPending);
            string json = OfficialRunSave.ToJson(dto);
            Assert.IsTrue(runStore.TryReplace(session.SavedJson, json, _official, out var fail), fail?.Code);
        }

        // ===== TEST-01 & TEST-02: 신규 프로필 생성(NEC만 개방) 및 v3 파일 저장·복원 =====

        [Test]
        public void Test01_02_ExplicitNewProfile_CreatesOfficialProfileV3_NecOnly_AndRoundTripsFromDisk()
        {
            var store = NewProfileStore();
            Assert.IsFalse(store.HasProfile);
            Assert.AreEqual(OfficialProfileStoreStatus.NotFound, store.TryLoad(out _, out _, out _));

            var createStatus = store.TryCreateAndOpenNewProfile(out var profile, out var failure);
            Assert.AreEqual(OfficialProfileStoreStatus.Ok, createStatus, failure?.Code);
            Assert.IsTrue(File.Exists(Path.Combine(_tempRoot, "official_profile_v3.json")));
            CollectionAssert.AreEqual(new[] { "NEC" }, profile.UnlockedClassIds.ToArray());
            Assert.IsFalse(profile.IsClassUnlocked("ELE"));
            Assert.AreEqual(0, profile.VictoryCount + profile.DefeatCount + profile.ForfeitCount);
            Assert.AreEqual(RunSettlementPerformance.Zero, profile.TotalPerformance);

            // 이미 존재할 때 명시적 신규 생성은 덮어쓰지 않고 거부
            Assert.AreEqual(OfficialProfileStoreStatus.AlreadyExists, store.TryCreateNew(out _, out _, out _));

            // 새 Store 인스턴스에서 실제 파일 복원
            var freshStore = NewProfileStore();
            Assert.AreEqual(OfficialProfileStoreStatus.Ok, freshStore.TryOpenProfile(out var restored, out string err), err);
            CollectionAssert.AreEqual(new[] { "NEC" }, restored.UnlockedClassIds.ToArray());
            Assert.AreEqual(RunSettlementPerformance.Zero, restored.TotalPerformance);
        }

        // ===== TEST-03, TEST-04, TEST-05, TEST-07, TEST-08, TEST-18: 정상 승리·패배(HP0/덱0장)·포기 정산, 순차 해금, 업적 2종, U13-5 4종 유형별 누계 =====

        [Test]
        public void Test03_04_05_07_08_18_NormalEndings_SequentialUnlocks_Achievements_AndPerOutcomePerformanceTotals()
        {
            var profileStore = NewProfileStore();
            var runStore = NewRunStore();
            Assert.AreEqual(OfficialProfileStoreStatus.Ok, profileStore.TryCreateNew(out _, out _, out _));

            // 1. NEC 정상 승리 (45노드, 120000ms, 30처치, 5보스) → ELE 해금 + ACH_CLEAR_F1 + ACH_CLEAR_F5
            PersistSettlementPendingRun(runStore, profileStore, "RUN-048-V1", "NEC", RunOutcome.Victory, 45, 120000L, 30, 5);
            Assert.AreEqual(OfficialSettlementRecoveryStatus.Settled,
                OfficialSettlementRecovery.TrySettlePendingFromFiles(runStore, profileStore, _official, out var rV1));
            Assert.IsFalse(rV1.ReusedExistingProfileReceipt);
            CollectionAssert.AreEqual(new[] { "ELE" }, rV1.Receipt.NewUnlockIds.ToArray());
            CollectionAssert.AreEqual(new[] { "ACH_CLEAR_F1", "ACH_CLEAR_F5" }, rV1.Receipt.NewAchievementIds.ToArray());
            Assert.AreEqual(new RunSettlementPerformance(45, 120000L, 30, 5), rV1.Receipt.Performance);
            Assert.IsFalse(runStore.HasCheckpoint, "런 종료 확정 후 체크포인트 제거");

            // 2. ELE HP 0 패배 (10노드, 40000ms, 8처치, 1보스)
            PersistSettlementPendingRun(runStore, profileStore, "RUN-048-D1", "ELE", RunOutcome.Defeat, 10, 40000L, 8, 1, emptyDeckDefeat: false);
            Assert.AreEqual(OfficialSettlementRecoveryStatus.Settled,
                OfficialSettlementRecovery.TrySettlePendingFromFiles(runStore, profileStore, _official, out var rD1));
            Assert.IsEmpty(rD1.Receipt.NewUnlockIds);
            Assert.IsEmpty(rD1.Receipt.NewAchievementIds);
            Assert.AreEqual(RunDefeatCause.PlayerHpZero, rD1.Receipt.RecordDiff.DefeatCause);

            // 3. ELE 영구 덱 0장 패배 (12노드, 55000ms, 11처치, 1보스)
            PersistSettlementPendingRun(runStore, profileStore, "RUN-048-D2", "ELE", RunOutcome.Defeat, 12, 55000L, 11, 1, emptyDeckDefeat: true);
            Assert.AreEqual(OfficialSettlementRecoveryStatus.Settled,
                OfficialSettlementRecovery.TrySettlePendingFromFiles(runStore, profileStore, _official, out var rD2));
            Assert.AreEqual(RunDefeatCause.RunDeckEmpty, rD2.Receipt.RecordDiff.DefeatCause);

            // 4. NEC 포기 (5노드, 15000ms, 4처치, 0보스)
            PersistSettlementPendingRun(runStore, profileStore, "RUN-048-F1", "NEC", RunOutcome.Forfeit, 5, 15000L, 4, 0);
            Assert.AreEqual(OfficialSettlementRecoveryStatus.Settled,
                OfficialSettlementRecovery.TrySettlePendingFromFiles(runStore, profileStore, _official, out var rF1));
            Assert.IsEmpty(rF1.Receipt.NewUnlockIds);

            // 5. NEC 반복 승리 (45노드, 100000ms, 28처치, 5보스) → 중복 해금·중복 업적 없음
            PersistSettlementPendingRun(runStore, profileStore, "RUN-048-V2", "NEC", RunOutcome.Victory, 45, 100000L, 28, 5);
            Assert.AreEqual(OfficialSettlementRecoveryStatus.Settled,
                OfficialSettlementRecovery.TrySettlePendingFromFiles(runStore, profileStore, _official, out var rV2));
            Assert.IsEmpty(rV2.Receipt.NewUnlockIds, "반복 승리는 중복 해금 없음");
            Assert.IsEmpty(rV2.Receipt.NewAchievementIds, "반복 승리는 중복 업적 없음");

            // 새 Store에서 실제 파일 복원 후 U13-5 유형별 누계 및 전체 누계 검증
            var freshStore = NewProfileStore();
            Assert.AreEqual(OfficialProfileStoreStatus.Ok, freshStore.TryLoad(out var restored, out string savedJson, out string err), err);
            Assert.AreEqual(2, restored.VictoryCount);
            Assert.AreEqual(2, restored.DefeatCount);
            Assert.AreEqual(1, restored.ForfeitCount);
            Assert.AreEqual(new RunSettlementPerformance(90, 220000L, 58, 10), restored.VictoryPerformance);
            Assert.AreEqual(new RunSettlementPerformance(22, 95000L, 19, 2), restored.DefeatPerformance);
            Assert.AreEqual(new RunSettlementPerformance(5, 15000L, 4, 0), restored.ForfeitPerformance);
            Assert.AreEqual(new RunSettlementPerformance(117, 330000L, 81, 12), restored.TotalPerformance);
            // 보스 처치는 적 처치 수에 중복 합산되지 않음 (30+28+8+11+4 = 81)
            Assert.AreEqual(81L, restored.TotalPerformance.EnemyKillCount);
            // JSON 루트에 별도 누계 필드 중복 저장 없음 (D04)
            Assert.That(savedJson, Does.Not.Contain("\"TotalPerformance\""));
            Assert.That(savedJson, Does.Not.Contain("\"PerformanceTotals\""));
        }

        // ===== TEST-06: 시스템 오류·비상 중단 정산 제외 =====

        [Test]
        public void Test06_EmergencyStop_AndInProgressRun_AreExcludedFromSettlement()
        {
            var profileStore = NewProfileStore();
            var runStore = NewRunStore();
            Assert.AreEqual(OfficialProfileStoreStatus.Ok, profileStore.TryCreateNew(out _, out _, out _));

            var session = StartOfficialSession(runStore, profileStore, "RUN-048-EMERG", "NEC");
            Assert.AreEqual(OfficialCheckpointStatus.Ok, session.TryEnterBattle(out var battle));

            // 비상 중단·오류 복귀는 정상 종료가 아니므로 정산 제외, 직전 체크포인트 복귀, 프로필 무변경
            Assert.AreEqual(OfficialCheckpointStatus.ActionRejected, session.TryFinishBattle(battle, out _));
            Assert.AreEqual(OfficialCheckpointStatus.Ok, session.TryReturnToCheckpoint());
            Assert.AreEqual(RunOutcome.InProgress, session.Run.Outcome);
            Assert.AreEqual(OfficialSettlementRecoveryStatus.RunNotEnded,
                OfficialSettlementRecovery.TrySettlePendingFromFiles(runStore, profileStore, _official, out _));

            Assert.AreEqual(OfficialProfileStoreStatus.Ok, profileStore.TryLoad(out var prof, out _, out _));
            Assert.AreEqual(0, prof.SettledRunCount);
            Assert.AreEqual(RunSettlementPerformance.Zero, prof.TotalPerformance);
        }

        // ===== TEST-09 & TEST-10: 동일 정산 반복 시 최초 영수증 유지 & 상충하는 종료/실적 거부 =====

        [Test]
        public void Test09_10_RepeatedSameSettlement_ReusesFirstReceipt_AndConflictingOutcomeOrPerformanceIsRejected()
        {
            var profile = PlayerProfile.New();
            var ledger = new RunSettlementLedger();

            var run = ClassSelectionFlow.TryStartNewRun("RUN-048-IDEMP", 48009L, "NEC", RunStartProfile.FromProfile(profile)).Run;
            CompleteNodes(run, 5);
            SeedRunStats(run, 25000L, 6, 0);
            RunFlow.Forfeit(run);
            Assert.AreEqual(RunEndStatus.Confirmed, RunEndFlow.TryConfirmEnd(run, run.RunId, out var endConf));
            Assert.AreEqual(RunSettlementStatus.Pending, RunSettlementFlow.TryBegin(ledger, run, run.RunId, out var target));
            Assert.AreEqual(RunSettlementStatus.Settled, RunSettlementFlow.TryComplete(ledger, profile, target.Key, out var firstReceipt));

            // 동일 정산 반복 → 최초 영수증 재사용, 실적 증가 0
            Assert.AreEqual(RunSettlementStatus.AlreadySettled, RunSettlementFlow.TryComplete(ledger, profile, target.Key, out var secondReceipt));
            Assert.AreSame(firstReceipt, secondReceipt);
            Assert.AreEqual(new RunSettlementPerformance(5, 25000L, 6, 0), profile.TotalPerformance);

            // 동일 RunId + 동일 키이지만 상충하는 Performance → 거부
            var conflictingRun = ClassSelectionFlow.TryStartNewRun("RUN-048-IDEMP", 48009L, "NEC", RunStartProfile.FromProfile(PlayerProfile.New())).Run;
            CompleteNodes(conflictingRun, 5);
            SeedRunStats(conflictingRun, 99999L, 12, 1); // 다른 실적
            RunFlow.Forfeit(conflictingRun);
            Assert.AreEqual(RunEndStatus.Confirmed, RunEndFlow.TryConfirmEnd(conflictingRun, conflictingRun.RunId, out _));
            var freshLedger = new RunSettlementLedger();
            Assert.AreEqual(RunSettlementStatus.Pending, RunSettlementFlow.TryBegin(freshLedger, conflictingRun, conflictingRun.RunId, out var conflictTarget));
            Assert.AreEqual(RunSettlementStatus.SettlementKeyMismatch,
                RunSettlementFlow.TryComplete(freshLedger, profile, conflictTarget.Key, out _));
            Assert.AreEqual(new RunSettlementPerformance(5, 25000L, 6, 0), profile.TotalPerformance, "상충 실적 거부로 기존 누계 불변");
        }

        // ===== TEST-11, TEST-14: 프로필 반영 전 중단 → 실제 파일 복구 & 미완료 정산 중 신규 런 차단 =====

        [Test]
        public void Test11_14_CrashBeforeProfileApply_BlocksNewRun_AndFreshStoreRecoversExactlyOnce()
        {
            var profileStore = NewProfileStore();
            var runStore = NewRunStore();
            Assert.AreEqual(OfficialProfileStoreStatus.Ok, profileStore.TryCreateNew(out _, out _, out _));

            // 런이 SettlementPending으로 저장된 직후 프로세스 중단 가정
            PersistSettlementPendingRun(runStore, profileStore, "RUN-048-CRASH1", "NEC", RunOutcome.Victory, 45, 88000L, 25, 5);

            // TEST-14: 미완료 정산 중 새 런 시작 차단
            var blockedStartProfile = OfficialSettlementRecovery.ReadOfficialRunStartProfile(runStore, profileStore, _official);
            Assert.IsTrue(blockedStartProfile.HasPendingSettlement);
            Assert.AreEqual("RUN-048-CRASH1", blockedStartProfile.PendingSettlementRunId);
            Assert.AreEqual(OfficialCheckpointStatus.SettlementPending,
                OfficialRunCheckpointSession.TryStartNew(runStore, _official, "RUN-048-NEW-BLOCKED", 1L, "NEC", blockedStartProfile, out _));

            // 새 Store 인스턴스로 재시작 복구
            var freshRunStore = NewRunStore();
            var freshProfileStore = NewProfileStore();
            Assert.AreEqual(OfficialSettlementRecoveryStatus.Settled,
                OfficialSettlementRecovery.TrySettlePendingFromFiles(freshRunStore, freshProfileStore, _official, out var recovered));
            Assert.IsFalse(recovered.ReusedExistingProfileReceipt);
            Assert.AreEqual(new RunSettlementPerformance(45, 88000L, 25, 5), recovered.ProfileState.VictoryPerformance);
            Assert.IsTrue(recovered.ProfileState.IsClassUnlocked("ELE"));
            Assert.IsFalse(freshRunStore.HasCheckpoint);

            // 복구 완료 후 신규 런 허용
            var allowedStartProfile = OfficialSettlementRecovery.ReadOfficialRunStartProfile(freshRunStore, freshProfileStore, _official);
            Assert.IsFalse(allowedStartProfile.HasPendingSettlement);
            Assert.IsTrue(allowedStartProfile.IsClassUnlocked("ELE"));
            Assert.AreEqual(OfficialCheckpointStatus.Ok,
                OfficialRunCheckpointSession.TryStartNew(freshRunStore, _official, "RUN-048-AFTER-RECOVERY", 2L, "ELE", allowedStartProfile, out _));
        }

        // ===== TEST-12, TEST-13, TEST-16: 프로필 저장 후 런 종료 저장(삭제) 실패 중단 → 재지급 없이 종료 확정 & 재정산·이어하기 금지 =====

        [Test]
        public void Test12_13_16_RunFinalizeDeleteFailure_RecoversWithoutDoubleGrant_AndDisablesContinueAndResettlement()
        {
            var fs = new FaultInjectingSaveFileSystem();
            var profileStore = NewProfileStore(fs);
            var runStore = NewRunStore(fs);
            Assert.AreEqual(OfficialProfileStoreStatus.Ok, profileStore.TryCreateNew(out _, out _, out _));

            PersistSettlementPendingRun(runStore, profileStore, "RUN-048-CRASH2", "NEC", RunOutcome.Victory, 45, 77000L, 20, 5);

            // 프로필 저장은 성공시키고, 런 종료 확정(Delete)에서 실제 IOException 주입
            fs.FailDeleteOnPath = p => p.EndsWith(OfficialRunCheckpointStore.FileName, StringComparison.OrdinalIgnoreCase);
            var firstStatus = OfficialSettlementRecovery.TrySettlePendingFromFiles(runStore, profileStore, _official, out var firstResult);
            Assert.AreEqual(OfficialSettlementRecoveryStatus.RunFinalizeFailed, firstStatus);
            Assert.IsNotNull(firstResult.Failure);
            Assert.IsTrue(runStore.HasCheckpoint, "런 삭제 실패로 체크포인트 유지");
            Assert.AreEqual(OfficialProfileStoreStatus.Ok, profileStore.TryLoad(out var midProfile, out _, out _));
            Assert.AreEqual(1, midProfile.VictoryCount, "프로필은 이미 1회 저장됨");

            // 장애 해소 후 완전히 새로운 Store 인스턴스로 복구 실행
            var cleanRunStore = NewRunStore();
            var cleanProfileStore = NewProfileStore();
            var recoverStatus = OfficialSettlementRecovery.TrySettlePendingFromFiles(cleanRunStore, cleanProfileStore, _official, out var recovered);
            Assert.AreEqual(OfficialSettlementRecoveryStatus.Settled, recoverStatus);
            Assert.IsTrue(recovered.ReusedExistingProfileReceipt, "이미 저장된 최초 영수증을 재사용해야 함");
            Assert.AreEqual(1, recovered.ProfileState.VictoryCount, "중복 지급 금지");
            Assert.AreEqual(new RunSettlementPerformance(45, 77000L, 20, 5), recovered.ProfileState.VictoryPerformance, "실적 중복 합산 금지");
            CollectionAssert.AreEqual(new[] { "ELE" }, recovered.Receipt.NewUnlockIds.ToArray());
            Assert.IsFalse(cleanRunStore.HasCheckpoint);

            // TEST-13: 종료 완료 후 재정산·이어하기 금지
            Assert.AreEqual(OfficialSettlementRecoveryStatus.NoPendingSettlement,
                OfficialSettlementRecovery.TrySettlePendingFromFiles(cleanRunStore, cleanProfileStore, _official, out _));
            Assert.AreEqual(OfficialCheckpointStatus.NoCheckpoint,
                OfficialRunCheckpointSession.TryResume(cleanRunStore, _official, out _, out _, out _));
        }

        // ===== TEST-15: 프로필 저장 실패(실제 오류 주입) 및 정상본 보호 + 오래된 프로필 덮어쓰기 차단 =====

        [Test]
        public void Test15_ProfileSaveFailure_PreservesOriginalFile_AndStaleProfileOverwriteIsRejected()
        {
            var fs = new FaultInjectingSaveFileSystem();
            var profileStore = NewProfileStore(fs);
            var runStore = NewRunStore(fs);
            Assert.AreEqual(OfficialProfileStoreStatus.Ok, profileStore.TryCreateNew(out _, out string originalJson, out _));

            PersistSettlementPendingRun(runStore, profileStore, "RUN-048-PFAIL", "NEC", RunOutcome.Forfeit, 3, 9000L, 2, 0);

            // 프로필 교체(Replace) 단계에 실제 IOException 주입
            fs.FailReplaceOnDestination = p => p.EndsWith(OfficialProfileFileStore.FileName, StringComparison.OrdinalIgnoreCase);
            var failed = OfficialSettlementRecovery.TrySettlePendingFromFiles(runStore, profileStore, _official, out var failResult);
            Assert.AreEqual(OfficialSettlementRecoveryStatus.ProfileSaveFailed, failed);
            Assert.IsNotNull(failResult.Failure);

            // 정상본 100% 보존 및 미완료 정산 유지
            Assert.AreEqual(originalJson, File.ReadAllText(profileStore.FilePath));
            Assert.IsTrue(runStore.HasCheckpoint);

            // 장애 해제 후 새 Store로 정상 복구 1회 완료
            var freshProfileStore = NewProfileStore();
            var freshRunStore = NewRunStore();
            Assert.AreEqual(OfficialSettlementRecoveryStatus.Settled,
                OfficialSettlementRecovery.TrySettlePendingFromFiles(freshRunStore, freshProfileStore, _official, out var okResult));
            Assert.AreEqual(1, okResult.ProfileState.ForfeitCount);
            Assert.AreEqual(new RunSettlementPerformance(3, 9000L, 2, 0), okResult.ProfileState.ForfeitPerformance);

            // 오래된 expectedJson으로 덮어쓰기 시도 → StaleProfile 거부
            Assert.AreEqual(OfficialProfileStoreStatus.StaleProfile,
                freshProfileStore.TrySave(originalJson, PlayerProfileState.New(), out _, out var staleFail));
            Assert.AreEqual("PROFILE_STALE_OVERWRITE", staleFail.Code);
        }

        // ===== TEST-17: 손상·버전(v2/레거시)·필드·자료형·범위(0~45, Boss<=Enemy, 음수, 오버플로)·불일치 거부 =====

        [Test]
        public void Test17_Corrupted_Legacy_V2_MissingPerformance_OutOfRange_Negative_AndOverflow_AreRejected()
        {
            var profileStore = NewProfileStore();
            var runStore = NewRunStore();
            Assert.AreEqual(OfficialProfileStoreStatus.Ok, profileStore.TryCreateNew(out _, out _, out _));
            PersistSettlementPendingRun(runStore, profileStore, "RUN-048-VAL", "NEC", RunOutcome.Victory, 45, 50000L, 15, 5);
            Assert.AreEqual(OfficialSettlementRecoveryStatus.Settled,
                OfficialSettlementRecovery.TrySettlePendingFromFiles(runStore, profileStore, _official, out _));
            Assert.AreEqual(OfficialProfileStoreStatus.Ok, profileStore.TryLoad(out _, out string validJson, out _));

            // v2 거부 (자동 변환 금지)
            string v2Json = validJson.Replace("\"SaveVersion\":3,", "\"SaveVersion\":2,");
            Assert.AreEqual(OfficialProfileStoreStatus.UnsupportedVersion,
                OfficialProfileFileStore.ClassifyAndRestore(v2Json, out _, out _));

            // 레거시 v1 거부
            string legacyV1 = MetaSaveJson.Write(MetaSaveDTO.New());
            Assert.AreEqual(OfficialProfileStoreStatus.LegacyFormat,
                OfficialProfileFileStore.ClassifyAndRestore(legacyV1, out _, out _));

            // Performance 누락 / 음수 / CompletedNodeCount > 45 / 승리 노드 != 45 / BossKillCount > EnemyKillCount / 실수형
            Assert.IsFalse(OfficialProfileSave.TryFromJson(
                validJson.Replace(",\"Performance\":{\"CompletedNodeCount\":45,\"ActivePlayMilliseconds\":50000,\"EnemyKillCount\":15,\"BossKillCount\":5}", ""),
                out _, out _));
            Assert.IsFalse(OfficialProfileSave.TryFromJson(
                validJson.Replace("\"ActivePlayMilliseconds\":50000", "\"ActivePlayMilliseconds\":-1"),
                out _, out _));
            Assert.IsFalse(OfficialProfileSave.TryFromJson(
                validJson.Replace("\"CompletedNodeCount\":45", "\"CompletedNodeCount\":46"),
                out _, out _));
            Assert.IsFalse(OfficialProfileSave.TryFromJson(
                validJson.Replace("\"CompletedNodeCount\":45", "\"CompletedNodeCount\":44"),
                out _, out _));
            Assert.IsFalse(OfficialProfileSave.TryFromJson(
                validJson.Replace("\"BossKillCount\":5", "\"BossKillCount\":16"),
                out _, out _));
            Assert.IsFalse(OfficialProfileSave.TryFromJson(
                validJson.Replace("\"EnemyKillCount\":15", "\"EnemyKillCount\":15.5"),
                out _, out _));

            // 누계 합산 Int64 오버플로 거부
            var dto = OfficialProfileSave.FromJson(validJson);
            dto.Receipts[0].Performance.ActivePlayMilliseconds = long.MaxValue;
            dto.ForfeitCount = 1;
            dto.Receipts.Add(new OfficialProfileSaveDTO.Receipt
            {
                RunId = "RUN-048-OVERFLOW",
                Outcome = RunOutcome.Forfeit,
                EndNodeId = "F1-N1",
                Performance = new OfficialProfileSaveDTO.Performance
                {
                    CompletedNodeCount = 0,
                    ActivePlayMilliseconds = 1L,
                    EnemyKillCount = 0,
                    BossKillCount = 0
                }
            });
            Assert.IsFalse(OfficialProfileSave.Validate(dto, out var overflowErrs));
            Assert.IsTrue(overflowErrs.Any(e => e.Contains("overflow", StringComparison.OrdinalIgnoreCase)));

            // 손상된 파일이 디스크에 있을 때 읽기 실패 → 신규 프로필 자동 생성 금지 및 새 런 차단
            File.WriteAllText(profileStore.FilePath, "{corrupted-json");
            Assert.AreEqual(OfficialProfileStoreStatus.Unreadable, profileStore.TryLoad(out _, out _, out _));
            Assert.AreEqual(OfficialProfileStoreStatus.AlreadyExists, profileStore.TryCreateNew(out _, out _, out _));
            Assert.IsFalse(OfficialSettlementRecovery.ReadOfficialRunStartProfile(runStore, profileStore, _official).IsAvailable);
        }
    }
}
