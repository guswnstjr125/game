using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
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
            RunLifecycle.Forfeit(run);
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
            RunLifecycle.Forfeit(conflictingRun);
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
            string legacyV1 = "{\"SaveVersion\":1,\"UnlockedClasses\":[],\"PermanentUnlocks\":[],\"MetaSoul\":0,\"MetaSigil\":0,\"UnlockedCards\":[],\"UnlockedRelics\":[],\"AchievementFlags\":{},\"LastSettledRunId\":null,\"LastSettlement\":null,\"TutorialDone\":false,\"Stats\":{\"FloorClearCount\":[0,0,0,0,0],\"TotalSacrifice\":0,\"TotalFusion\":0,\"TotalExecuteKill\":0,\"TotalBurnDamage\":0,\"TotalPoisonDamage\":0,\"ClassWins\":{},\"LastClass\":null}}";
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

        // ===== FIX-01 (CHECK-01 / F01~F03): 미정산 런 삭제 차단 & 실제 프로필 영수증 검증 후 종료 확정 =====

        [Test]
        public void Fix01_UnsettledRunDeletion_IsBlocked_AndRequiresPersistedMatchingProfileReceipt()
        {
            // F01: 공개 우회 API 없음 (public 메서드 제거)
            var publicMethod = typeof(OfficialRunCheckpointStore).GetMethod(
                "TryFinalizeSettledRun",
                BindingFlags.Public | BindingFlags.Instance);
            Assert.IsNull(publicMethod, "TryFinalizeSettledRun must not be publicly callable");

            var profileStore = NewProfileStore();
            var runStore = NewRunStore();
            Assert.AreEqual(OfficialProfileStoreStatus.Ok, profileStore.TryCreateNew(out _, out _, out _));

            PersistSettlementPendingRun(runStore, profileStore, "RUN-FIX01", "NEC", RunOutcome.Forfeit, 2, 11000L, 3, 0);
            Assert.AreEqual(OfficialCheckpointStatus.Ok, runStore.TryLoad(_official, out var runDto, out string runJson, out _));
            Assert.IsTrue(OfficialRunSave.TryRestore(runDto, _official, out var restoredRun, out _));
            var endSt = RunEndFlow.TryConfirmEnd(restoredRun, restoredRun.RunId, out var endConf);
            Assert.IsTrue(endSt == RunEndStatus.Confirmed || endSt == RunEndStatus.AlreadyConfirmed, endSt.ToString());
            var target = new RunSettlementTarget(restoredRun, endConf);

            // F01: 프로필 미반영 상태에서 종료 확정 시도 → 거부 및 런 파일 원문 보존
            Assert.IsFalse(runStore.TryFinalizeSettledRun(runJson, target, profileStore, _official, out var noReceiptFail));
            Assert.AreEqual("PROFILE_RECEIPT_NOT_PERSISTED", noReceiptFail.Code);
            Assert.IsTrue(runStore.HasCheckpoint);
            Assert.AreEqual(runJson, File.ReadAllText(runStore.FilePath));

            // F01: expectedJson null 전달 → 거부 및 런 파일 보존
            Assert.IsFalse(runStore.TryFinalizeSettledRun(null, target, profileStore, _official, out var nullExpectedFail));
            Assert.AreEqual("INVALID_FINALIZE_REQUEST", nullExpectedFail.Code);
            Assert.AreEqual(runJson, File.ReadAllText(runStore.FilePath));

            // F02: 정상 정산 복구 경계에서는 실제 프로필 저장 후 런 파일 제거
            Assert.AreEqual(OfficialSettlementRecoveryStatus.Settled,
                OfficialSettlementRecovery.TrySettlePendingFromFiles(runStore, profileStore, _official, out var settled));
            Assert.IsFalse(runStore.HasCheckpoint);
            Assert.AreEqual(1, settled.ProfileState.ForfeitCount);
            // 멱등성: 이미 삭제된 상태에서는 true
            Assert.IsTrue(runStore.TryFinalizeSettledRun(runJson, target, profileStore, _official, out _));
        }

        // ===== FIX-02 (CHECK-02 / F04~F05): 세션-디스크 일치 검증 & 종료된 세션 체크포인트 재생성 방지 =====

        [Test]
        public void Fix02_StaleOrMismatchedSession_IsRejected_AndFinalizedSessionCannotRecreateCheckpoint()
        {
            var profileStore = NewProfileStore();
            var runStore = NewRunStore();
            Assert.AreEqual(OfficialProfileStoreStatus.Ok, profileStore.TryCreateNew(out _, out _, out _));

            // 세션 A 시작 후 포기 → SettlementPending
            var sessionA = StartOfficialSession(runStore, profileStore, "RUN-FIX02-A", "NEC", seed: 48201L);
            SeedRunStats(sessionA.Run, 15000L, 4, 0);
            Assert.AreEqual(OfficialCheckpointStatus.Ok, sessionA.TryForfeit());
            Assert.AreEqual(OfficialRunSavePhase.SettlementPending, sessionA.Phase);

            // 다른 디렉터리의 Store를 전달하면 거부 (프로필·런 파일 불변)
            string otherDir = Path.Combine(_tempRoot, "other-store");
            Directory.CreateDirectory(otherDir);
            var otherRunStore = new OfficialRunCheckpointStore(otherDir);
            string profileBefore = File.ReadAllText(profileStore.FilePath);
            string runBefore = File.ReadAllText(runStore.FilePath);
            Assert.AreEqual(OfficialSettlementRecoveryStatus.SettlementConflict,
                OfficialSettlementRecovery.TrySettleSession(sessionA, otherRunStore, profileStore, _official, out _));
            Assert.AreEqual(profileBefore, File.ReadAllText(profileStore.FilePath));
            Assert.AreEqual(runBefore, File.ReadAllText(runStore.FilePath));

            // 정상 세션 A 정산 완료
            Assert.AreEqual(OfficialSettlementRecoveryStatus.Settled,
                OfficialSettlementRecovery.TrySettleSession(sessionA, runStore, profileStore, _official, out var settledA));
            Assert.IsFalse(runStore.HasCheckpoint);
            Assert.IsFalse(sessionA.IsPlayable);
            Assert.AreEqual(OfficialCheckpointStatus.NotPlayable, sessionA.RetrySave());
            Assert.AreEqual(OfficialCheckpointStatus.NotPlayable, sessionA.TryReturnToCheckpoint());
            Assert.AreEqual(OfficialCheckpointStatus.NotPlayable, sessionA.TryForfeit());
            Assert.IsFalse(runStore.HasCheckpoint, "종료된 세션은 체크포인트를 재생성할 수 없음");

            // 세션 B를 새로 시작·포기한 뒤, 오래된 세션 A로 정산 시도 → SettlementConflict, 파일 불변
            var sessionB = StartOfficialSession(runStore, profileStore, "RUN-FIX02-B", "NEC", seed: 48202L);
            SeedRunStats(sessionB.Run, 22000L, 5, 0);
            Assert.AreEqual(OfficialCheckpointStatus.Ok, sessionB.TryForfeit());
            string profileBeforeB = File.ReadAllText(profileStore.FilePath);
            string runBeforeB = File.ReadAllText(runStore.FilePath);

            Assert.AreEqual(OfficialSettlementRecoveryStatus.SettlementConflict,
                OfficialSettlementRecovery.TrySettleSession(sessionA, runStore, profileStore, _official, out _));
            Assert.AreEqual(profileBeforeB, File.ReadAllText(profileStore.FilePath));
            Assert.AreEqual(runBeforeB, File.ReadAllText(runStore.FilePath));

            // 정상 세션 B는 그대로 정산 가능
            Assert.AreEqual(OfficialSettlementRecoveryStatus.Settled,
                OfficialSettlementRecovery.TrySettleSession(sessionB, runStore, profileStore, _official, out var settledB));
            Assert.AreEqual(2, settledB.ProfileState.ForfeitCount);
            Assert.IsFalse(runStore.HasCheckpoint);
        }

        // ===== FIX-03 (CHECK-03 / F06~F07): 손상·v2·레거시 프로필 덮어쓰기 차단 & 암묵적 신규 생성 차단 =====

        [Test]
        public void Fix03_CorruptedV2LegacyOverwrite_AndImplicitCreationViaTrySave_AreRejected()
        {
            var profileStore = NewProfileStore();
            var freshState = PlayerProfileState.New();
            string validNewJson = OfficialProfileSave.ToJson(OfficialProfileSave.Capture(freshState));

            // F07: TrySave(null, ...) 및 파일 없을 때 TrySave(validJson, ...) 모두 거부 (파일 미생성)
            Assert.AreEqual(OfficialProfileStoreStatus.InvalidRequest,
                profileStore.TrySave(null, freshState, out _, out var nullFail));
            Assert.AreEqual("PROFILE_EXPECTED_REQUIRED", nullFail.Code);
            Assert.IsFalse(profileStore.HasProfile);

            Assert.AreEqual(OfficialProfileStoreStatus.NotFound,
                profileStore.TrySave(validNewJson, freshState, out _, out var notFoundFail));
            Assert.AreEqual("PROFILE_NOT_FOUND", notFoundFail.Code);
            Assert.IsFalse(profileStore.HasProfile);

            // F06: 손상 파일 원문을 expectedJson으로 전달해도 덮어쓰기 거부 및 원문 보존
            const string corrupted = "{broken-json-do-not-overwrite";
            File.WriteAllText(profileStore.FilePath, corrupted);
            Assert.AreEqual(OfficialProfileStoreStatus.Unreadable,
                profileStore.TrySave(corrupted, freshState, out _, out var corruptFail));
            Assert.AreEqual("PROFILE_EXISTING_INVALID", corruptFail.Code);
            Assert.AreEqual(corrupted, File.ReadAllText(profileStore.FilePath));

            // F06: v2 프로필 원문을 expectedJson으로 전달해도 덮어쓰기 거부 및 원문 보존
            string v2Raw = validNewJson.Replace("\"SaveVersion\":3,", "\"SaveVersion\":2,");
            File.WriteAllText(profileStore.FilePath, v2Raw);
            Assert.AreEqual(OfficialProfileStoreStatus.UnsupportedVersion,
                profileStore.TrySave(v2Raw, freshState, out _, out var v2Fail));
            Assert.AreEqual("PROFILE_EXISTING_INVALID", v2Fail.Code);
            Assert.AreEqual(v2Raw, File.ReadAllText(profileStore.FilePath));

            // F06: 레거시 v1 MetaSave 원문을 expectedJson으로 전달해도 덮어쓰기 거부 및 원문 보존
            string legacyV1 = "{\"SaveVersion\":1,\"UnlockedClasses\":[],\"PermanentUnlocks\":[],\"MetaSoul\":0,\"MetaSigil\":0,\"UnlockedCards\":[],\"UnlockedRelics\":[],\"AchievementFlags\":{},\"LastSettledRunId\":null,\"LastSettlement\":null,\"TutorialDone\":false,\"Stats\":{\"FloorClearCount\":[0,0,0,0,0],\"TotalSacrifice\":0,\"TotalFusion\":0,\"TotalExecuteKill\":0,\"TotalBurnDamage\":0,\"TotalPoisonDamage\":0,\"ClassWins\":{},\"LastClass\":null}}";
            File.WriteAllText(profileStore.FilePath, legacyV1);
            Assert.AreEqual(OfficialProfileStoreStatus.LegacyFormat,
                profileStore.TrySave(legacyV1, freshState, out _, out var legacyFail));
            Assert.AreEqual("PROFILE_EXISTING_INVALID", legacyFail.Code);
            Assert.AreEqual(legacyV1, File.ReadAllText(profileStore.FilePath));
        }

        // ===== FIX-04 (CHECK-04 / F08): 메모리 Ledger와 디스크 정산 대상 일치 검증 =====

        [Test]
        public void Fix04_ConflictingMemoryLedger_IsRejected_AndLedgerAloneNeverSkipsDiskProfileCheck()
        {
            var profileStore = NewProfileStore();
            var runStore = NewRunStore();
            Assert.AreEqual(OfficialProfileStoreStatus.Ok, profileStore.TryCreateNew(out _, out _, out _));

            PersistSettlementPendingRun(runStore, profileStore, "RUN-FIX04", "NEC", RunOutcome.Forfeit, 4, 18000L, 5, 0);
            string profileBefore = File.ReadAllText(profileStore.FilePath);
            string runBefore = File.ReadAllText(runStore.FilePath);

            // 동일 RunId·동일 Outcome·동일 EndNodeId이지만 Performance가 다른 상충 Pending Ledger 생성
            var fakeRun = ClassSelectionFlow.TryStartNewRun("RUN-FIX04", 48400L, "NEC", RunStartProfile.FromProfile(PlayerProfile.New())).Run;
            CompleteNodes(fakeRun, 4);
            SeedRunStats(fakeRun, 99999L, 12, 1); // 상충 실적
            RunLifecycle.Forfeit(fakeRun);
            Assert.AreEqual(RunEndStatus.Confirmed, RunEndFlow.TryConfirmEnd(fakeRun, fakeRun.RunId, out _));
            var conflictingPendingLedger = new RunSettlementLedger();
            Assert.AreEqual(RunSettlementStatus.Pending, RunSettlementFlow.TryBegin(conflictingPendingLedger, fakeRun, fakeRun.RunId, out _));

            Assert.AreEqual(OfficialSettlementRecoveryStatus.SettlementConflict,
                OfficialSettlementRecovery.TrySettlePendingFromFiles(runStore, profileStore, _official, out _, conflictingPendingLedger));
            Assert.AreEqual(profileBefore, File.ReadAllText(profileStore.FilePath));
            Assert.AreEqual(runBefore, File.ReadAllText(runStore.FilePath));

            // 상충 Settled 영수증을 가진 외부 Ledger도 거부
            var conflictingSettledLedger = new RunSettlementLedger();
            Assert.AreEqual(RunSettlementStatus.Pending, RunSettlementFlow.TryBegin(conflictingSettledLedger, fakeRun, fakeRun.RunId, out var fakeTarget));
            Assert.AreEqual(RunSettlementStatus.Settled, RunSettlementFlow.TryComplete(conflictingSettledLedger, PlayerProfile.New(), fakeTarget.Key, out _));
            Assert.AreEqual(OfficialSettlementRecoveryStatus.SettlementConflict,
                OfficialSettlementRecovery.TrySettlePendingFromFiles(runStore, profileStore, _official, out _, conflictingSettledLedger));
            Assert.AreEqual(profileBefore, File.ReadAllText(profileStore.FilePath));
            Assert.AreEqual(runBefore, File.ReadAllText(runStore.FilePath));

            // 정상 디스크 복구는 그대로 성공하며 디스크 실적(18000ms, 5처치) 반영
            Assert.AreEqual(OfficialSettlementRecoveryStatus.Settled,
                OfficialSettlementRecovery.TrySettlePendingFromFiles(runStore, profileStore, _official, out var ok));
            Assert.AreEqual(new RunSettlementPerformance(4, 18000L, 5, 0), ok.ProfileState.ForfeitPerformance);
        }

        // ===== FIX-05 (CHECK-05 / F09): 실제 EmergencyStop 발생 및 미확정 실적 제외 =====

        private static void ForceRealEmergencyStopByBudget(BattleContext ctx)
        {
            int executed = 0;
            Action<BattleContext> step = null;
            step = c =>
            {
                executed++;
                if (executed < 1001)
                    c.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "imp048-emergency-budget", step));
            };
            ctx.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "imp048-emergency-budget", step));
            ctx.Queue.Process();
        }

        [Test]
        public void Fix05_RealBattleEmergencyStop_IsNotDefeat_ExcludesUnsettledKills_AndPreservesPriorCheckpoint()
        {
            var profileStore = NewProfileStore();
            var runStore = NewRunStore();
            Assert.AreEqual(OfficialProfileStoreStatus.Ok, profileStore.TryCreateNew(out _, out string initialProfileJson, out _));

            var session = StartOfficialSession(runStore, profileStore, "RUN-FIX05-EMERG", "NEC", seed: 48500L);
            // 전투 진입 전 확정 실적 기록 후 체크포인트에 반영되도록 1노드 완료
            SeedRunStats(session.Run, 5000L, 2, 0);
            Assert.IsTrue(RunProgression.TryConfirmNodeEffect(session.Run, session.Run.RunId, session.Run.CurrentNodeId, "Imp048:Pre", out _, out _, "Imp048"));
            Assert.AreEqual(OfficialCheckpointStatus.Ok, session.TryCompleteNode(out _));
            Assert.AreEqual(2, session.Run.Statistics.EnemyKillCount);

            // 실제 전투 진입
            Assert.AreEqual(OfficialCheckpointStatus.Ok, session.TryEnterBattle(out var battle));
            // 전투 중 적 처치 후보 1건 발생(미정산 상태)
            var firstEnemy = battle.Enemies.First(e => !e.IsDead);
            battle.Queue.EnqueueMain(new DamageAction { Source = battle.Player, Target = firstEnemy, BaseDamage = 9999, IgnoreShield = true, IgnoreDefense = true });
            battle.Queue.Process();
            Assert.GreaterOrEqual(battle.PendingRunKills.Count, 1, "전투 중 미정산 처치 후보 발생");

            // 실제 QueueProcessor 실행 예산 초과로 EmergencyStop 발생
            ForceRealEmergencyStopByBudget(battle);
            Assert.IsTrue(battle.Queue.EmergencyStopped, "실제 Queue EmergencyStopped=true");
            Assert.AreEqual(BattleOutcome.EmergencyStopped, battle.EvaluateOutcome());
            Assert.AreEqual(BattleOutcome.EmergencyStopped, battle.Outcome);

            // 비상 중단 전투는 정상 종료/패배로 처리 불가
            Assert.AreEqual(OfficialCheckpointStatus.ActionRejected, session.TryFinishBattle(battle, out _));
            Assert.AreEqual("EmergencyStopped", session.LastActionStatus);
            Assert.AreEqual(RunOutcome.InProgress, session.Run.Outcome);

            // 직전 정상 체크포인트로 복귀 → 비상 중단 전투의 미확정 처치는 제외, 직전 확정 실적(2처치·5000ms) 보존
            Assert.AreEqual(OfficialCheckpointStatus.Ok, session.TryReturnToCheckpoint());
            Assert.AreEqual(RunOutcome.InProgress, session.Run.Outcome);
            Assert.AreEqual(2, session.Run.Statistics.EnemyKillCount);
            Assert.AreEqual(5000L, session.Run.Statistics.ActivePlayMilliseconds);

            // 정산 영수증 생성 없음, 프로필 파일·누계 완전 불변
            Assert.AreEqual(OfficialSettlementRecoveryStatus.RunNotEnded,
                OfficialSettlementRecovery.TrySettlePendingFromFiles(runStore, profileStore, _official, out _));
            Assert.AreEqual(initialProfileJson, File.ReadAllText(profileStore.FilePath));

            // 새 Store에서 정상 체크포인트 복원 가능
            var freshRunStore = NewRunStore();
            Assert.AreEqual(OfficialCheckpointStatus.Ok,
                OfficialRunCheckpointSession.TryResume(freshRunStore, _official, out var resumed, out _, out string err), err);
            Assert.AreEqual(2, resumed.Run.Statistics.EnemyKillCount);
            Assert.AreEqual(5000L, resumed.Run.Statistics.ActivePlayMilliseconds);
        }

        // ===== FIX-06 (CHECK-06 / F10): 실제 파일 기반 Outcome·EndNodeId·Performance 충돌 거부 =====

        private string BuildSettlementPendingJsonInIsolatedStore(
            string runId,
            string classId,
            RunOutcome desiredOutcome,
            int completedNodesBeforeEnd,
            long activeMs,
            int enemyKills,
            int bossKills)
        {
            string isoDir = Path.Combine(_tempRoot, "iso-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(isoDir);
            var isoProf = new OfficialProfileFileStore(isoDir);
            var isoRun = new OfficialRunCheckpointStore(isoDir);
            Assert.AreEqual(OfficialProfileStoreStatus.Ok, isoProf.TryCreateNew(out _, out _, out _));
            PersistSettlementPendingRun(isoRun, isoProf, runId, classId, desiredOutcome, completedNodesBeforeEnd, activeMs, enemyKills, bossKills);
            return File.ReadAllText(isoRun.FilePath);
        }

        [Test]
        public void Fix06_RealFileSettlementConflicts_Outcome_EndNodeId_Performance_AreRejectedWithoutMutation()
        {
            var profileStore = NewProfileStore();
            var runStore = NewRunStore();
            Assert.AreEqual(OfficialProfileStoreStatus.Ok, profileStore.TryCreateNew(out _, out _, out _));

            // 1. RUN-FIX06 정상 정산 (Forfeit at F1-N2, 1노드, 4000ms, 1처치, 0보스)
            PersistSettlementPendingRun(runStore, profileStore, "RUN-FIX06", "NEC", RunOutcome.Forfeit, 1, 4000L, 1, 0);
            string validRunJson = File.ReadAllText(runStore.FilePath);
            Assert.AreEqual(OfficialSettlementRecoveryStatus.Settled,
                OfficialSettlementRecovery.TrySettlePendingFromFiles(runStore, profileStore, _official, out _));
            string settledProfileJson = File.ReadAllText(profileStore.FilePath);

            // 2. 동일 RunId + 다른 Outcome (Defeat vs Forfeit) 파일 배치 → SettlementConflict, 양 파일 불변
            string conflictOutcomeRun = BuildSettlementPendingJsonInIsolatedStore("RUN-FIX06", "NEC", RunOutcome.Defeat, 1, 4000L, 1, 0);
            File.WriteAllText(runStore.FilePath, conflictOutcomeRun);
            Assert.AreEqual(OfficialSettlementRecoveryStatus.SettlementConflict,
                OfficialSettlementRecovery.TrySettlePendingFromFiles(runStore, profileStore, _official, out _));
            Assert.AreEqual(settledProfileJson, File.ReadAllText(profileStore.FilePath));
            Assert.AreEqual(conflictOutcomeRun, File.ReadAllText(runStore.FilePath));

            // 3. 동일 RunId + 동일 Outcome + 다른 EndNodeId (F1-N4 vs F1-N2) → SettlementConflict, 양 파일 불변
            string conflictNodeRun = BuildSettlementPendingJsonInIsolatedStore("RUN-FIX06", "NEC", RunOutcome.Forfeit, 3, 4000L, 1, 0);
            File.WriteAllText(runStore.FilePath, conflictNodeRun);
            Assert.AreEqual(OfficialSettlementRecoveryStatus.SettlementConflict,
                OfficialSettlementRecovery.TrySettlePendingFromFiles(runStore, profileStore, _official, out _));
            Assert.AreEqual(settledProfileJson, File.ReadAllText(profileStore.FilePath));
            Assert.AreEqual(conflictNodeRun, File.ReadAllText(runStore.FilePath));

            // 4. 동일 RunId + 동일 Outcome + 동일 EndNodeId + 다른 Performance (99999ms vs 4000ms) → SettlementConflict, 양 파일 불변
            string conflictPerfRun = BuildSettlementPendingJsonInIsolatedStore("RUN-FIX06", "NEC", RunOutcome.Forfeit, 1, 99999L, 1, 0);
            File.WriteAllText(runStore.FilePath, conflictPerfRun);
            Assert.AreEqual(OfficialSettlementRecoveryStatus.SettlementConflict,
                OfficialSettlementRecovery.TrySettlePendingFromFiles(runStore, profileStore, _official, out _));
            Assert.AreEqual(settledProfileJson, File.ReadAllText(profileStore.FilePath));
            Assert.AreEqual(conflictPerfRun, File.ReadAllText(runStore.FilePath));

            // 5. 정확한 동일 정산 파일 배치 시 정상 재사용 복구 가능 (실적·횟수 중복 증가 0)
            File.WriteAllText(runStore.FilePath, validRunJson);
            Assert.AreEqual(OfficialSettlementRecoveryStatus.Settled,
                OfficialSettlementRecovery.TrySettlePendingFromFiles(runStore, profileStore, _official, out var recovered));
            Assert.IsTrue(recovered.ReusedExistingProfileReceipt);
            Assert.AreEqual(1, recovered.ProfileState.ForfeitCount);
            Assert.AreEqual(new RunSettlementPerformance(1, 4000L, 1, 0), recovered.ProfileState.ForfeitPerformance);
            Assert.IsFalse(runStore.HasCheckpoint);
        }
    }
}
