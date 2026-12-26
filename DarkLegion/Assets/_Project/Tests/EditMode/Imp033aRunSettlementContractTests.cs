using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-033A (#183) 런 종료·정산·영수증 계약 (`RD-13` §4 E01~E03·§5 S01·S02·§7 U13-5, `RD-19` §7 SAVE-P2, `RP-06` F96~F99).
    /// 프로필 기록 반영은 <see cref="IRunSettlementProfile"/> 경계 뒤 IMP-034A/B, 물리 저장은 IMP-048 책임이다.
    /// </summary>
    [Category("IMP_033A")]
    public class Imp033aRunSettlementContractTests
    {
        private GameDataLoadResult _data;

        [SetUp]
        public void SetUp()
        {
            _data = GameDataLoader.Load(StageOneBattleSim.Data());
        }

        // ---------- helpers ----------

        private sealed class FakeClock : IRunPlayClock
        {
            public long Now;
            public int Reads;
            public FakeClock(long now) { Now = now; }
            public long MonotonicMilliseconds { get { Reads++; return Now; } }
        }

        /// <summary>프로필 쪽 반영 경계의 시험용 대역. 실제 기록·해금·업적은 IMP-034A/B가 구현한다.</summary>
        private sealed class FakeProfile : IRunSettlementProfile
        {
            public readonly Dictionary<RunSettlementKey, RunSettlementApplication> Applied = new Dictionary<RunSettlementKey, RunSettlementApplication>();
            public int ApplyCalls;
            public int FailNext;
            public string[] UnlocksToGrant = new string[0];
            public string[] AchievementsToGrant = new string[0];

            public bool TryGetApplied(RunSettlementKey key, out RunSettlementApplication applied) => Applied.TryGetValue(key, out applied);

            public bool TryApply(RunSettlementTarget target, out RunSettlementApplication applied)
            {
                ApplyCalls++;
                applied = null;
                if (FailNext > 0) { FailNext--; return false; }
                applied = new RunSettlementApplication(UnlocksToGrant, AchievementsToGrant);
                Applied[target.Key] = applied;
                return true;
            }
        }

        private static RunState NewRun(string runId, long seed = 3301)
        {
            var start = ClassSelectionFlow.TryStartNewRun(runId, seed, "NEC", RunStartProfile.FromMeta(MetaSaveDTO.New()));
            Assert.IsTrue(start.Started, start.Status.ToString());
            start.Run.TutorialEnabled = false;
            return start.Run;
        }

        private static void ConfirmAndComplete(RunState run)
        {
            string nodeId = run.CurrentNodeId;
            Assert.IsTrue(RunProgression.TryConfirmNodeEffect(run, run.RunId, nodeId, "Imp033a:" + nodeId, out _, out var st, "Imp033a"), st.ToString());
            Assert.IsTrue(RunFlow.TryCompleteNode(run, run.RunId, nodeId, out var result), result?.Status.ToString());
        }

        private static RunState VictoryRun(string runId, FakeClock clock = null, long finalNodeAt = 0)
        {
            var run = NewRun(runId);
            if (clock != null) Assert.AreEqual(RunPlayTimeStatus.Ok, RunStatisticsFlow.BeginActivePlay(run, run.RunId, clock));
            if (clock != null && finalNodeAt > 0) clock.Now = finalNodeAt; // 최종 보스 노드 완료 시각
            int guard = 0;
            while (run.Outcome == RunOutcome.InProgress && guard++ < 60) ConfirmAndComplete(run);
            Assert.AreEqual(RunOutcome.Victory, run.Outcome);
            return run;
        }

        private static RunEndConfirmation ConfirmEnd(RunState run)
        {
            Assert.AreEqual(RunEndStatus.Confirmed, RunEndFlow.TryConfirmEnd(run, run.RunId, out var end));
            Assert.IsNotNull(end);
            return end;
        }

        private static RunSettlementTarget Begin(RunSettlementLedger ledger, RunState run)
        {
            Assert.AreEqual(RunSettlementStatus.Pending, RunSettlementFlow.TryBegin(ledger, run, run.RunId, out var target));
            return target;
        }

        private static RuntimeEnemy EnsureSecondEnemy(BattleContext ctx)
        {
            var extra = new RuntimeEnemy("X33A", "ENE_1F_GHO_001", 30, 1, 0, false);
            foreach (SlotPosition pos in Enum.GetValues(typeof(SlotPosition)))
            {
                if (ctx.Field.At(TeamType.Enemy, pos) == null && ctx.Field.PlaceEnemy(extra, pos, ctx)) return extra;
            }
            return null;
        }

        private static void Emergency(BattleContext ctx)
        {
            ctx.ExecuteJudgment(new JudgmentInputRecord("Imp033aEmergency", ctx.Player.EntityId),
                c => c.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "Imp033aDepth", _ => { })
                {
                    TriggerDepth = BattleLimits.MaxTriggerDepth + 1
                }), JudgmentInputKind.Player);
            Assert.AreEqual(BattleOutcome.EmergencyStopped, ctx.Outcome);
        }

        // ========== A. 런 종료 구분 (E01~E03, T13-09~13·15) ==========

        [Test]
        public void A01_FinalBossVictory_IsConfirmedOnce_AndTimeIsFrozenAtTheEnd()
        {
            var clock = new FakeClock(1_000);
            var run = VictoryRun("RUN-033A-WIN", clock, 5_000);
            clock.Now = 7_000; // 확정 요청은 종료 뒤
            var end = ConfirmEnd(run);
            int reads = clock.Reads;

            Assert.AreEqual(RunOutcome.Victory, end.Outcome);
            Assert.AreEqual(RunDefeatCause.None, end.DefeatCause);
            Assert.AreEqual(run.RunId, end.RunId);
            Assert.AreSame(end, run.EndConfirmation);
            Assert.AreSame(run.ResultSnapshot, end.Snapshot);
            Assert.AreEqual(4_000L, end.Snapshot.ActivePlayMilliseconds);
            Assert.AreEqual(45, end.Snapshot.CompletedNodeCount, "최종 노드 1회");
            Assert.AreEqual(RunDifficulty.NormalId, end.Snapshot.DifficultyId);

            clock.Now = 99_000; // 결과 조회까지의 지연
            Assert.AreEqual(RunEndStatus.AlreadyConfirmed, RunEndFlow.TryConfirmEnd(run, run.RunId, out var again));
            Assert.AreSame(end, again);
            Assert.AreEqual(reads, clock.Reads, "중복 종료는 시계를 다시 읽지 않는다");
            Assert.AreEqual(4_000L, again.Snapshot.ActivePlayMilliseconds);
            Assert.IsFalse(RunFlow.TryCompleteNode(run, run.RunId, run.CurrentNodeId, out var more));
            Assert.AreEqual(NodeCompleteStatus.RunNotInProgress, more.Status, "6층·추가 진행 없음");
            Assert.AreEqual(45, run.ResultSnapshot.CompletedNodeCount);
        }

        [Test]
        public void A02_NormalDefeats_HpZeroDeckZero_AndBothTogether_KeepTheApprovedCausePriority()
        {
            var hp = NewRun("RUN-033A-HP0");
            var ctx = RunBattle.Start(hp, _data);
            ctx.Player.CurrentHP = 1;
            ctx.ExecuteJudgment(new JudgmentInputRecord("Imp033aDie", ctx.Player.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction { Source = c.Enemies.First(), Target = c.Player, BaseDamage = 9999, IgnoreShield = true, IgnoreDefense = true }),
                JudgmentInputKind.System);
            Assert.AreEqual(BattleOutcome.Defeat, ctx.Outcome);
            RunBattle.Finish(hp, ctx);
            Assert.AreEqual(RunOutcome.Defeat, hp.Outcome);
            var hpEnd = ConfirmEnd(hp);
            Assert.AreEqual(RunDefeatCause.PlayerHpZero, hpEnd.DefeatCause);

            var deck = NewRun("RUN-033A-DECK0");
            deck.RecordEmptyDeckDefeat("SHOP:F2-N6:REMOVE");
            var deckEnd = ConfirmEnd(deck);
            Assert.AreEqual(RunDefeatCause.RunDeckEmpty, deckEnd.DefeatCause);
            Assert.AreEqual("SHOP:F2-N6:REMOVE", deckEnd.DefeatCauseKey);

            var both = NewRun("RUN-033A-BOTH");
            both.RecordEmptyDeckDefeat("EVT:F3-N4:REMOVE");
            both.CurrentHp = 0;
            Assert.AreEqual(RunDefeatCause.RunDeckEmpty, ConfirmEnd(both).DefeatCause, "IMP-033B 우선순위 유지");
        }

        [Test]
        public void A03_Forfeit_KeepsKillsSettledBeforeIt_WithoutOtherBattleSettlement()
        {
            var run = NewRun("RUN-033A-FORFEIT");
            var clock = new FakeClock(0);
            RunStatisticsFlow.BeginActivePlay(run, run.RunId, clock);
            var ctx = RunBattle.Start(run, _data);
            if (ctx.Enemies.Count(e => !e.IsDead) < 2) Assert.IsNotNull(EnsureSecondEnemy(ctx));
            var victim = ctx.Enemies.First(e => !e.IsDead);
            ctx.ExecuteJudgment(new JudgmentInputRecord("Imp033aKill", ctx.Player.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = victim, BaseDamage = 9999, IgnoreDefense = true, IgnoreShield = true }),
                JudgmentInputKind.System);
            int hpBefore = run.CurrentHp;
            ctx.Player.CurrentHP = 1;
            ctx.State = BattleState.PlayerPhase;
            clock.Now = 700;
            Assert.AreEqual(BattleAbandonStatus.Accepted, RunBattle.Forfeit(run, ctx));
            clock.Now = 900; // 확정 요청 지연

            var end = ConfirmEnd(run);
            Assert.AreEqual(RunOutcome.Forfeit, end.Outcome);
            Assert.AreEqual(1, end.Snapshot.EnemyKillCount);
            Assert.AreEqual(700L, end.Snapshot.ActivePlayMilliseconds);
            Assert.AreEqual(hpBefore, run.CurrentHp, "포기는 전투 HP를 정산하지 않는다");
        }

        [Test]
        public void A04_EmergencyStop_IsNotARunEnd_AndCannotBeSettled()
        {
            var run = NewRun("RUN-033A-EMERG");
            var ctx = RunBattle.Start(run, _data);
            Emergency(ctx);
            Assert.AreEqual(RunOutcome.InProgress, run.Outcome, "비상 중단은 패배가 아니다");
            Assert.AreEqual(RunEndStatus.RunNotEnded, RunEndFlow.TryConfirmEnd(run, run.RunId, out var end));
            Assert.IsNull(end);
            Assert.IsNull(run.EndConfirmation);

            var ledger = new RunSettlementLedger();
            Assert.AreEqual(RunSettlementStatus.RunNotEnded, RunSettlementFlow.TryBegin(ledger, run, run.RunId, out var target));
            Assert.IsNull(target);
            Assert.IsFalse(ledger.HasPendingSettlement);
            Assert.AreEqual(0, run.Statistics.EnemyKillCount, "실패 세션의 잠정 처치 제외");

            var retry = RunBattle.Start(run, _data);
            Assert.AreEqual(BattleOutcome.None, retry.Outcome, "진입 체크포인트에서 정상 재시도");
        }

        [Test]
        public void A05_InvalidEndRequests_ChangeNothing()
        {
            var clock = new FakeClock(10);
            Assert.AreEqual(RunEndStatus.InvalidRun, RunEndFlow.TryConfirmEnd(null, "X", out _));

            var run = NewRun("RUN-033A-BAD");
            RunStatisticsFlow.BeginActivePlay(run, run.RunId, clock);
            RunLifecycle.Forfeit(run);
            clock.Now = 50;
            Assert.AreEqual(RunEndStatus.RunIdMismatch, RunEndFlow.TryConfirmEnd(run, "RUN-OTHER", out var e1));
            Assert.IsNull(e1);
            Assert.IsNull(run.EndConfirmation);
            Assert.AreEqual(0L, run.Statistics.ActivePlayMilliseconds, "포기 순간(10) 고정, 확정 요청 시각(50) 무관");
            Assert.IsNull(run.ResultSnapshot);

            var odd = NewRun("RUN-033A-ODD");
            RunStatisticsFlow.BeginActivePlay(odd, odd.RunId, clock);
            odd.Outcome = RunOutcome.Defeat; // HP·덱 원인 없는 패배
            int reads = clock.Reads;
            Assert.AreEqual(RunEndStatus.UnclassifiedDefeat, RunEndFlow.TryConfirmEnd(odd, odd.RunId, out var e3));
            Assert.IsNull(e3);
            Assert.AreEqual(reads, clock.Reads, "거부는 시계를 읽지 않는다");
            Assert.IsFalse(odd.Statistics.IsSealed);
            Assert.IsNull(odd.ResultSnapshot);
        }

        [Test]
        public void A06_AfterTheRunEnds_BattleNodeEffectNodeProgressRestAndNodeEntryAreBlocked()
        {
            var run = NewRun("RUN-033A-AFTER");
            RunLifecycle.Forfeit(run);
            ConfirmEnd(run);

            Assert.Throws<InvalidOperationException>(() => RunBattle.Start(run, _data), "종료 런에 새 전투 없음");
            Assert.IsFalse(RunProgression.TryConfirmNodeEffect(run, run.RunId, run.CurrentNodeId, "Imp033a:after", out _, out var eff, "Imp033a"));
            Assert.AreEqual(NodeEffectConfirmStatus.RunNotInProgress, eff);
            Assert.IsFalse(RunFlow.TryCompleteNode(run, run.RunId, run.CurrentNodeId, out var done));
            Assert.AreEqual(NodeCompleteStatus.RunNotInProgress, done.Status);
            Assert.IsFalse(OfficialRestFlow.TryEnterOrGetSession(run, run.RunId, run.CurrentNodeId, out _, out var rest));
            Assert.AreEqual(OfficialRestStatus.RunNotInProgress, rest);
            Assert.AreEqual(RunNodeEntryStatus.Sealed, RunStatisticsFlow.RecordNodeEntered(run, run.RunId, run.CurrentNodeId), "확정 뒤 통계 봉인 (IMP-033B)");
            RunLifecycle.Forfeit(run);
            Assert.AreEqual(RunOutcome.Forfeit, run.Outcome, "종료 결과는 바뀌지 않는다");
        }

        // ========== B. 종료 시각·결과 스냅샷 연결 (IMP-033B 계약, T13-25) ==========

        [Test]
        public void B01_PausedTimeAndTheDelayBeforeTheResultQuery_AreExcluded()
        {
            var clock = new FakeClock(0);
            var run = NewRun("RUN-033A-TIME");
            RunStatisticsFlow.BeginActivePlay(run, run.RunId, clock);
            clock.Now = 100;
            RunStatisticsFlow.EndActivePlay(run, run.RunId, clock); // 일시정지·백그라운드
            clock.Now = 300;
            RunStatisticsFlow.BeginActivePlay(run, run.RunId, clock);
            clock.Now = 450;
            RunLifecycle.Forfeit(run);
            var end = ConfirmEnd(run);
            clock.Now = 10_000;
            Assert.AreEqual(250L, end.Snapshot.ActivePlayMilliseconds);
            Assert.AreEqual(RunPlayTimeStatus.Sealed, RunStatisticsFlow.EndActivePlay(run, run.RunId, clock), "이미 닫힌 구간 중복 종료 없음");
            Assert.AreEqual(250L, run.ResultSnapshot.ActivePlayMilliseconds);
        }

        // ========== C. 정산 대상·영수증 (S01·S02, U13-5, SAVE-P2, T13-16·17·27·28) ==========

        [Test]
        public void C01_SettlementTarget_FollowsTheEndTypeRules_WithoutMetaCurrency()
        {
            var win = VictoryRun("RUN-033A-T-WIN");
            var winEnd = ConfirmEnd(win);
            var ledger = new RunSettlementLedger();
            var t = Begin(ledger, win);
            Assert.AreEqual(new RunSettlementKey(win.RunId, RunOutcome.Victory, "F5-N9"), t.Key);
            Assert.AreEqual(winEnd.SettlementKey, t.Key);
            Assert.AreSame(winEnd.Snapshot, t.Snapshot);
            Assert.AreEqual(RunOutcome.Victory, t.RecordDiff.Outcome);
            Assert.IsTrue(t.RecordDiff.IsVictoryRecord, "승리 전용 기록");
            Assert.AreEqual("NEC", t.RecordDiff.ClassId);
            Assert.AreEqual(RunDifficulty.NormalId, t.RecordDiff.DifficultyId);
            CollectionAssert.AreEqual(new[] { 1, 2, 3, 4, 5 }, t.RecordDiff.NormallyCompletedFloors.ToArray());

            var quit = NewRun("RUN-033A-T-QUIT");
            for (int i = 0; i < 10; i++) ConfirmAndComplete(quit); // 1층 정상 완료 + 2층 1번
            RunLifecycle.Forfeit(quit);
            ConfirmEnd(quit);
            var other = new RunSettlementLedger();
            var q = Begin(other, quit);
            Assert.AreEqual(RunOutcome.Forfeit, q.RecordDiff.Outcome);
            Assert.IsFalse(q.RecordDiff.IsVictoryRecord);
            CollectionAssert.AreEqual(new[] { 1 }, q.RecordDiff.NormallyCompletedFloors.ToArray(), "미완료 층 제외 (PM-05 입력)");

            var forbidden = new[] { "soul", "sigil", "currency", "score", "rank", "gold" };
            foreach (var type in new[] { typeof(RunSettlementTarget), typeof(RunSettlementRecordDiff), typeof(RunSettlementReceipt) })
                foreach (var p in type.GetProperties())
                    Assert.IsFalse(forbidden.Any(f => p.Name.ToLowerInvariant().Contains(f)), type.Name + "." + p.Name + " (T13-28)");
        }

        [Test]
        public void C02_Receipt_IsKeyedByRunAndEndConfirmation_AndIsImmutable()
        {
            var run = NewRun("RUN-033A-RECEIPT");
            RunLifecycle.Forfeit(run);
            var end = ConfirmEnd(run);
            var ledger = new RunSettlementLedger();
            Begin(ledger, run);
            var profile = new FakeProfile { UnlocksToGrant = new[] { "CLASS.ELE" }, AchievementsToGrant = new[] { "ACH_CLEAR_F1" } };
            Assert.AreEqual(RunSettlementStatus.Settled, RunSettlementFlow.TryComplete(ledger, profile, end.SettlementKey, out var receipt));

            Assert.AreEqual(end.SettlementKey, receipt.Key);
            Assert.AreEqual(run.RunId, receipt.Key.RunId);
            Assert.AreEqual(RunOutcome.Forfeit, receipt.Key.Outcome);
            Assert.AreEqual(end.EndNodeId, receipt.Key.EndNodeId);
            Assert.AreEqual("F1-N1", end.EndNodeId);
            Assert.AreNotEqual(end.SettlementKey, new RunSettlementKey(run.RunId, RunOutcome.Victory, "F1-N1"), "같은 런의 다른 종료는 다른 키");
            Assert.AreSame(run.ResultSnapshot, receipt.Snapshot);
            Assert.AreEqual(RunOutcome.Forfeit, receipt.RecordDiff.Outcome);
            CollectionAssert.AreEqual(new[] { "CLASS.ELE" }, receipt.NewUnlockIds.ToArray());
            CollectionAssert.AreEqual(new[] { "ACH_CLEAR_F1" }, receipt.NewAchievementIds.ToArray());
            Assert.IsTrue(receipt.IsProfileApplied);
            Assert.IsTrue(ledger.TryGetReceipt(run.RunId, out var stored));
            Assert.AreSame(receipt, stored);

            profile.UnlocksToGrant[0] = "CHANGED";
            Assert.AreEqual("CLASS.ELE", receipt.NewUnlockIds[0], "영수증은 분리된 사본");
            Assert.Throws<NotSupportedException>(() => ((IList<string>)receipt.NewUnlockIds).Add("X"));
            Assert.Throws<NotSupportedException>(() => ((IList<int>)receipt.RecordDiff.NormallyCompletedFloors).Add(9));
            foreach (var t in new[] { typeof(RunSettlementReceipt), typeof(RunSettlementRecordDiff), typeof(RunSettlementTarget), typeof(RunEndConfirmation), typeof(RunSettlementKey) })
                foreach (var p in t.GetProperties())
                    Assert.IsNull(p.GetSetMethod(true), t.Name + "." + p.Name + " must be get-only");
        }

        [Test]
        public void C03_RepeatedRequests_ReturnTheSameReceipt_AndApplyTheProfileOnce()
        {
            var run = VictoryRun("RUN-033A-REPEAT");
            var end = ConfirmEnd(run);
            var ledger = new RunSettlementLedger();
            var target = Begin(ledger, run);
            Assert.AreEqual(RunSettlementStatus.AlreadyPending, RunSettlementFlow.TryBegin(ledger, run, run.RunId, out var again));
            Assert.AreSame(target, again);

            var profile = new FakeProfile();
            Assert.AreEqual(RunSettlementStatus.Settled, RunSettlementFlow.TryComplete(ledger, profile, end.SettlementKey, out var first));
            Assert.AreEqual(RunSettlementStatus.AlreadySettled, RunSettlementFlow.TryComplete(ledger, profile, end.SettlementKey, out var second));
            Assert.AreEqual(RunSettlementStatus.AlreadySettled, RunSettlementFlow.TryBegin(ledger, run, run.RunId, out var third));
            Assert.AreSame(first, second);
            Assert.IsNull(third);
            Assert.AreEqual(1, profile.ApplyCalls, "기록·해금·업적 중복 적용 0");
            Assert.IsEmpty(first.NewUnlockIds);
            Assert.IsEmpty(first.NewAchievementIds);
            Assert.IsFalse(ledger.HasPendingSettlement);
        }

        [Test]
        public void C04_FailedApply_LeavesNoPartialChange_AndTheSameKeyRetries()
        {
            var run = NewRun("RUN-033A-FAIL");
            RunLifecycle.Forfeit(run);
            var end = ConfirmEnd(run);
            var ledger = new RunSettlementLedger();
            var target = Begin(ledger, run);
            var profile = new FakeProfile { FailNext = 1 };

            Assert.AreEqual(RunSettlementStatus.ProfileApplyFailed, RunSettlementFlow.TryComplete(ledger, profile, end.SettlementKey, out var failed));
            Assert.IsNull(failed);
            Assert.IsTrue(ledger.HasPendingSettlement);
            Assert.AreSame(target, ledger.PendingTarget);
            Assert.IsFalse(ledger.TryGetReceipt(run.RunId, out _));
            Assert.IsEmpty(profile.Applied);

            Assert.AreEqual(RunSettlementStatus.Settled, RunSettlementFlow.TryComplete(ledger, profile, end.SettlementKey, out var receipt));
            Assert.AreEqual(2, profile.ApplyCalls);
            Assert.AreEqual(1, profile.Applied.Count);
            Assert.AreEqual(end.SettlementKey, receipt.Key);
        }

        [Test]
        public void C05_ProfileAlreadyApplied_BeforeTheRunWasClosed_IsNotReapplied()
        {
            // SAVE-P2: 프로필 반영 후·런 종료 기록 전에 끊긴 경우 재지급 없이 종료만 확정한다.
            var run = NewRun("RUN-033A-RESUME");
            RunLifecycle.Forfeit(run);
            var end = ConfirmEnd(run);
            var ledger = new RunSettlementLedger();
            Begin(ledger, run);
            var profile = new FakeProfile();
            profile.Applied[end.SettlementKey] = new RunSettlementApplication(new[] { "CLASS.ELE" }, new string[0]);

            Assert.AreEqual(RunSettlementStatus.Settled, RunSettlementFlow.TryComplete(ledger, profile, end.SettlementKey, out var receipt));
            Assert.AreEqual(0, profile.ApplyCalls);
            CollectionAssert.AreEqual(new[] { "CLASS.ELE" }, receipt.NewUnlockIds.ToArray(), "이미 확정된 신규 목록을 복원");
        }

        [Test]
        public void C06_OtherRunKeys_OtherPendingRuns_AndMissingRequests_AreRejectedWithoutChange()
        {
            var a = NewRun("RUN-033A-A");
            RunLifecycle.Forfeit(a);
            var endA = ConfirmEnd(a);
            var b = NewRun("RUN-033A-B");
            RunLifecycle.Forfeit(b);
            var endB = ConfirmEnd(b);
            var ledger = new RunSettlementLedger();
            var profile = new FakeProfile();

            Assert.AreEqual(RunSettlementStatus.NothingPending, RunSettlementFlow.TryComplete(ledger, profile, endA.SettlementKey, out _));
            var targetA = Begin(ledger, a);
            Assert.AreEqual(RunSettlementStatus.OtherSettlementPending, RunSettlementFlow.TryBegin(ledger, b, b.RunId, out var tb));
            Assert.IsNull(tb);
            Assert.AreEqual(RunSettlementStatus.SettlementKeyMismatch, RunSettlementFlow.TryComplete(ledger, profile, endB.SettlementKey, out var wrong));
            Assert.IsNull(wrong);
            Assert.AreEqual(RunSettlementStatus.RunIdMismatch, RunSettlementFlow.TryBegin(ledger, a, "RUN-033A-B", out _));
            Assert.AreEqual(RunSettlementStatus.InvalidRequest, RunSettlementFlow.TryBegin(null, a, a.RunId, out _));
            Assert.AreEqual(RunSettlementStatus.InvalidRequest, RunSettlementFlow.TryComplete(ledger, null, endA.SettlementKey, out _));
            Assert.AreSame(targetA, ledger.PendingTarget);
            Assert.AreEqual(0, profile.ApplyCalls);

            // 같은 런 ID를 가진 다른(이전) 런 객체의 종료는 이 정산을 대신하지 못한다.
            var stale = NewRun("RUN-033A-A", 9);
            RunLifecycle.Forfeit(stale);
            ConfirmEnd(stale);
            Assert.AreEqual(RunSettlementStatus.AlreadyPending, RunSettlementFlow.TryBegin(ledger, stale, stale.RunId, out var same));
            Assert.AreSame(targetA, same);
            Assert.AreSame(endA.Snapshot, ledger.PendingTarget.Snapshot);
        }

        // ========== D. 미완료 정산의 신규 런 차단 (S02, RD-19 §3, T13-19) ==========

        [Test]
        public void D01_PendingSettlement_BlocksNewRuns_UntilSettled_AndTheSettledRunIdCannotBeReused()
        {
            var meta = MetaSaveDTO.New();
            var run = NewRun("RUN-033A-PEND");
            RunLifecycle.Forfeit(run);
            var end = ConfirmEnd(run);
            var ledger = new RunSettlementLedger();
            Assert.AreEqual(RunStartStatus.Started, ClassSelectionFlow.CheckStart("RUN-NEXT", "NEC", RunStartProfile.FromMeta(meta, null, ledger)), "종료 확정만으로는 차단하지 않는다");
            Begin(ledger, run);

            var blocked = ClassSelectionFlow.TryStartNewRun("RUN-NEXT", 1, "NEC", RunStartProfile.FromMeta(meta, null, ledger));
            Assert.AreEqual(RunStartStatus.PendingSettlement, blocked.Status);
            Assert.IsNull(blocked.Run);
            Assert.AreEqual(run.RunId, RunStartProfile.FromMeta(meta, null, ledger).PendingSettlementRunId);

            var profile = new FakeProfile { FailNext = 1 };
            Assert.AreEqual(RunSettlementStatus.ProfileApplyFailed, RunSettlementFlow.TryComplete(ledger, profile, end.SettlementKey, out _));
            Assert.AreEqual(RunStartStatus.PendingSettlement, ClassSelectionFlow.CheckStart("RUN-NEXT", "NEC", RunStartProfile.FromMeta(meta, null, ledger)), "실패한 정산도 계속 차단");

            Assert.AreEqual(RunSettlementStatus.Settled, RunSettlementFlow.TryComplete(ledger, profile, end.SettlementKey, out _));
            var started = ClassSelectionFlow.TryStartNewRun("RUN-NEXT", 1, "NEC", RunStartProfile.FromMeta(meta, null, ledger));
            Assert.AreEqual(RunStartStatus.Started, started.Status);
            Assert.AreEqual(RunStartStatus.RunIdInUse, ClassSelectionFlow.CheckStart(run.RunId, "NEC", RunStartProfile.FromMeta(meta, null, ledger)));

            meta.LastSettledRunId = "RUN-OLDER";
            Assert.AreEqual(RunStartStatus.RunIdInUse, ClassSelectionFlow.CheckStart("RUN-OLDER", "NEC", RunStartProfile.FromMeta(meta, null, ledger)), "프로필에 기록된 정산 런 ID도 계속 막는다");
        }

        [Test]
        public void D02_ExistingProfileContracts_ArePreserved()
        {
            var ledger = new RunSettlementLedger();
            Assert.AreEqual(RunStartStatus.ProfileUnavailable, ClassSelectionFlow.CheckStart("R", "NEC", RunStartProfile.FromMeta(null, null, ledger)));
            Assert.AreEqual(RunStartStatus.ProfileUnavailable, ClassSelectionFlow.CheckStart("R", "NEC", RunStartProfile.Unavailable()));
            var meta = MetaSaveDTO.New();
            meta.LastSettledRunId = "RUN-OLD";
            Assert.AreEqual(RunStartStatus.RunIdInUse, ClassSelectionFlow.CheckStart("RUN-OLD", "NEC", RunStartProfile.FromMeta(meta, null, ledger)));
            Assert.AreEqual(RunStartStatus.ClassLocked, ClassSelectionFlow.CheckStart("R", "ELE", RunStartProfile.FromMeta(meta, null, ledger)));
            Assert.AreEqual(RunStartStatus.Started, ClassSelectionFlow.CheckStart("R", "NEC", RunStartProfile.FromMeta(meta)));
        }
        // ========== PM-CHECK-01: 실제 종료 시각 고정 (U13-8 결과·오류 대기 제외) ==========

        private static RunState Timed(string runId, FakeClock clock)
        {
            var run = NewRun(runId);
            Assert.AreEqual(RunPlayTimeStatus.Ok, RunStatisticsFlow.BeginActivePlay(run, run.RunId, clock));
            return run;
        }

        private static void AssertFrozenAt(RunState run, FakeClock clock, long expected)
        {
            clock.Now = 15_000; // 결과 확정 요청은 실제 종료 5초 뒤
            Assert.AreEqual(expected, run.Statistics.PeekActivePlayMilliseconds(clock), "종료 뒤 시간은 조회에도 더하지 않는다");
            var end = ConfirmEnd(run);
            Assert.IsFalse(run.Statistics.IsActivePlayOpen);
            Assert.AreEqual(expected, end.Snapshot.ActivePlayMilliseconds);
            clock.Now = 60_000; // 결과 화면 재조회 지연
            Assert.AreEqual(RunEndStatus.AlreadyConfirmed, RunEndFlow.TryConfirmEnd(run, run.RunId, out var again));
            Assert.AreEqual(expected, again.Snapshot.ActivePlayMilliseconds);
        }

        [Test]
        public void PM01_Victory_TimeStopsAtTheFinalNode_NotAtTheConfirmRequest()
        {
            var clock = new FakeClock(0);
            var run = Timed("RUN-033A-PM01-WIN", clock);
            clock.Now = 10_000;
            int guard = 0;
            while (run.Outcome == RunOutcome.InProgress && guard++ < 60) ConfirmAndComplete(run);
            Assert.AreEqual(RunOutcome.Victory, run.Outcome);
            AssertFrozenAt(run, clock, 10_000);
        }

        [Test]
        public void PM01_HpZeroDefeat_TimeStopsAtTheBattleSettlement()
        {
            var clock = new FakeClock(0);
            var run = Timed("RUN-033A-PM01-HP0", clock);
            var ctx = RunBattle.Start(run, _data);
            ctx.Player.CurrentHP = 1;
            ctx.ExecuteJudgment(new JudgmentInputRecord("Imp033aPm01Die", ctx.Player.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction { Source = c.Enemies.First(), Target = c.Player, BaseDamage = 9999, IgnoreShield = true, IgnoreDefense = true }),
                JudgmentInputKind.System);
            clock.Now = 10_000;
            RunBattle.Finish(run, ctx);
            Assert.AreEqual(RunOutcome.Defeat, run.Outcome);
            AssertFrozenAt(run, clock, 10_000);
        }

        [Test]
        public void PM01_EmptyDeckDefeat_TimeStopsAtTheRemoval()
        {
            var clock = new FakeClock(0);
            var run = Timed("RUN-033A-PM01-DECK0", clock);
            clock.Now = 10_000;
            run.RecordEmptyDeckDefeat("SHOP:F1-N1:REMOVE");
            AssertFrozenAt(run, clock, 10_000);
        }

        [Test]
        public void PM01_Forfeit_TimeStopsAtTheForfeit_AndAPausedForfeitAddsNothing()
        {
            var clock = new FakeClock(0);
            var run = Timed("RUN-033A-PM01-QUIT", clock);
            var ctx = RunBattle.Start(run, _data);
            ctx.State = BattleState.PlayerPhase;
            clock.Now = 10_000;
            Assert.AreEqual(BattleAbandonStatus.Accepted, RunBattle.Forfeit(run, ctx));
            AssertFrozenAt(run, clock, 10_000);

            var paused = Timed("RUN-033A-PM01-PAUSED", clock = new FakeClock(0));
            clock.Now = 4_000;
            RunStatisticsFlow.EndActivePlay(paused, paused.RunId, clock); // 포기 확인 메뉴(제외 구간)
            clock.Now = 10_000;
            RunLifecycle.Forfeit(paused);
            AssertFrozenAt(paused, clock, 4_000);
        }

        // ========== PM-CHECK-02: 이미 만든 시작 프로필의 재사용 ==========

        [Test]
        public void PM02_AProfileCreatedBeforeThePendingSettlement_StillBlocksTheNewRun()
        {
            var meta = MetaSaveDTO.New();
            var ledger = new RunSettlementLedger();
            var early = RunStartProfile.FromMeta(meta, null, ledger); // 정산 대기 없음
            Assert.IsFalse(early.HasPendingSettlement);

            var run = NewRun("RUN-033A-PM02");
            RunLifecycle.Forfeit(run);
            var end = ConfirmEnd(run);
            Begin(ledger, run);

            Assert.IsTrue(early.HasPendingSettlement);
            Assert.AreEqual(run.RunId, early.PendingSettlementRunId);
            var blocked = ClassSelectionFlow.TryStartNewRun("RUN-NEXT", 1, "NEC", early);
            Assert.AreEqual(RunStartStatus.PendingSettlement, blocked.Status);
            Assert.IsNull(blocked.Run);

            var profile = new FakeProfile { FailNext = 1 };
            RunSettlementFlow.TryComplete(ledger, profile, end.SettlementKey, out _);
            Assert.AreEqual(RunStartStatus.PendingSettlement, ClassSelectionFlow.CheckStart("RUN-NEXT", "NEC", early), "실패 뒤에도 차단");
            Assert.AreEqual(RunSettlementStatus.Settled, RunSettlementFlow.TryComplete(ledger, profile, end.SettlementKey, out _));

            Assert.AreEqual(RunStartStatus.Started, ClassSelectionFlow.CheckStart("RUN-NEXT", "NEC", early));
            Assert.AreEqual(RunStartStatus.RunIdInUse, ClassSelectionFlow.CheckStart(run.RunId, "NEC", early));
            Assert.AreEqual(run.RunId, early.LastSettledRunId);
            Assert.IsNull(meta.LastSettledRunId, "프로필 원본은 바꾸지 않는다 (파일 반영은 IMP-048)");
            CollectionAssert.AreEqual(new[] { "NEC" }.Where(c => early.IsClassUnlocked(c)).ToArray(), new[] { "NEC" }, "해금 스냅샷 유지");
        }

        [Test]
        public void PM02_SlotAndLedgerPending_TogetherKeepBlocking()
        {
            var meta = MetaSaveDTO.New();
            var ledger = new RunSettlementLedger();
            var run = NewRun("RUN-033A-PM02-LEDGER");
            RunLifecycle.Forfeit(run);
            var end = ConfirmEnd(run);
            Begin(ledger, run);
            var slot = new SaveData { RunId = "RUN-SLOT", Phase = RunSavePhase.SettlementPending };
            var profile = RunStartProfile.FromMeta(meta, slot, ledger);
            Assert.AreEqual("RUN-SLOT", profile.PendingSettlementRunId, "슬롯 대기가 우선 표시");
            RunSettlementFlow.TryComplete(ledger, new FakeProfile(), end.SettlementKey, out _);
            Assert.AreEqual(RunStartStatus.PendingSettlement, ClassSelectionFlow.CheckStart("RUN-NEXT", "NEC", profile), "장부 정산이 끝나도 슬롯 대기는 차단");
        }

        // ========== PM-CHECK-03: 같은 런 ID의 다른 종료 확정 ==========

        private static RunState EndedAt(string runId, int completedNodes, bool emptyDeck)
        {
            var run = NewRun(runId, 77);
            for (int i = 0; i < completedNodes; i++) ConfirmAndComplete(run);
            if (emptyDeck) run.RecordEmptyDeckDefeat("SHOP:" + run.CurrentNodeId + ":REMOVE");
            else RunLifecycle.Forfeit(run);
            ConfirmEnd(run);
            return run;
        }

        [Test]
        public void PM03_PendingSettlement_RejectsTheSameRunIdWithAnotherEnd_OrNoEnd()
        {
            var a = EndedAt("RUN-033A-PM03", 0, false);
            var ledger = new RunSettlementLedger();
            var target = Begin(ledger, a);

            Assert.AreEqual(RunSettlementStatus.AlreadyPending, RunSettlementFlow.TryBegin(ledger, EndedAt("RUN-033A-PM03", 0, false), "RUN-033A-PM03", out var same));
            Assert.AreSame(target, same, "같은 런·유형·노드는 정상 반복");

            foreach (var other in new[] { EndedAt("RUN-033A-PM03", 0, true), EndedAt("RUN-033A-PM03", 1, false) })
            {
                Assert.AreEqual(RunSettlementStatus.SettlementKeyMismatch, RunSettlementFlow.TryBegin(ledger, other, other.RunId, out var t));
                Assert.IsNull(t);
            }
            var unended = NewRun("RUN-033A-PM03", 5);
            Assert.AreEqual(RunSettlementStatus.RunNotEnded, RunSettlementFlow.TryBegin(ledger, unended, unended.RunId, out var u));
            Assert.IsNull(u);
            Assert.AreSame(target, ledger.PendingTarget, "기존 정산 대상 불변");
        }

        [Test]
        public void PM03_SettledRun_RejectsTheSameRunIdWithAnotherEnd_AndKeepsTheReceipt()
        {
            var a = EndedAt("RUN-033A-PM03S", 0, false);
            var ledger = new RunSettlementLedger();
            Begin(ledger, a);
            var profile = new FakeProfile { UnlocksToGrant = new[] { "CLASS.ELE" } };
            RunSettlementFlow.TryComplete(ledger, profile, a.EndConfirmation.SettlementKey, out var receipt);

            Assert.AreEqual(RunSettlementStatus.AlreadySettled, RunSettlementFlow.TryBegin(ledger, EndedAt("RUN-033A-PM03S", 0, false), "RUN-033A-PM03S", out _));
            var other = EndedAt("RUN-033A-PM03S", 0, true);
            Assert.AreEqual(RunSettlementStatus.SettlementKeyMismatch, RunSettlementFlow.TryBegin(ledger, other, other.RunId, out var t));
            Assert.IsNull(t);
            Assert.AreEqual(RunSettlementStatus.SettlementKeyMismatch, RunSettlementFlow.TryComplete(ledger, profile, other.EndConfirmation.SettlementKey, out var r));
            Assert.IsNull(r);
            var unended = NewRun("RUN-033A-PM03S", 5);
            Assert.AreEqual(RunSettlementStatus.RunNotEnded, RunSettlementFlow.TryBegin(ledger, unended, unended.RunId, out _));

            Assert.IsTrue(ledger.TryGetReceipt("RUN-033A-PM03S", out var kept));
            Assert.AreSame(receipt, kept);
            CollectionAssert.AreEqual(new[] { "CLASS.ELE" }, kept.NewUnlockIds.ToArray());
            Assert.AreEqual(1, profile.ApplyCalls);
            Assert.IsFalse(ledger.HasPendingSettlement);
        }
    }
}
