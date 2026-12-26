using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-033B 런 통계·시간·결과 스냅샷 (`RD-13` §4·§5 S01·§6·§6.1 U13-7/PM-03·§6.2 U13-8, `RD-20` 결과 표시 항목).
    /// 종료 정산·영수증(IMP-033A), 해금·업적(IMP-034A/B), 저장·복원(IMP-045A/047/049A), UI(IMP-067/068)는 범위 밖이다.
    /// </summary>
    [Category("IMP_033B")]
    public class Imp033bRunStatisticsContractTests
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

        private static RunState NewRun(string runId, long seed = 3300)
        {
            var meta = MetaSaveDTO.New();
            var start = ClassSelectionFlow.TryStartNewRun(runId, seed, "NEC", RunStartProfile.FromMeta(meta));
            Assert.IsTrue(start.Started);
            start.Run.TutorialEnabled = false;
            return start.Run;
        }

        private static void ConfirmAndComplete(RunState run)
        {
            string nodeId = run.CurrentNodeId;
            Assert.IsTrue(RunProgression.TryConfirmNodeEffect(run, run.RunId, nodeId, "Imp033b:" + nodeId, out _, out var confirmStatus, "Imp033b"), confirmStatus.ToString());
            Assert.IsTrue(RunFlow.TryCompleteNode(run, run.RunId, nodeId, out var result), result?.Status.ToString());
        }

        private static void KillAllByPlayer(BattleContext ctx)
        {
            int guard = 0;
            while (ctx.Outcome == BattleOutcome.None && guard++ < 60)
            {
                var alive = ctx.Enemies.Where(e => !e.IsDead).ToArray();
                if (alive.Length == 0)
                {
                    if (!ctx.HasPendingEnemies) break;
                    ctx.EndRound();
                    continue;
                }
                ctx.ExecuteJudgment(
                    new JudgmentInputRecord("Imp033bKill", ctx.Player.EntityId),
                    c =>
                    {
                        foreach (var e in alive)
                            c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = e, BaseDamage = 9999, IgnoreDefense = true, IgnoreShield = true });
                    },
                    JudgmentInputKind.System);
            }
            Assert.AreEqual(BattleOutcome.Victory, ctx.Outcome);
        }

        private static int DeadEnemies(BattleContext ctx) => ctx.Graveyard.OfType<RuntimeEnemy>().Count();

        private BattleContext WinBattleAtCurrentNode(RunState run)
        {
            var ctx = RunBattle.Start(run, _data);
            KillAllByPlayer(ctx);
            RunBattle.Finish(run, ctx);
            return ctx;
        }

        private static RuntimeEnemy EnsureSecondEnemy(BattleContext ctx)
        {
            var extra = new RuntimeEnemy("X33B", "ENE_1F_GHO_001", 30, 1, 0, false);
            foreach (SlotPosition pos in Enum.GetValues(typeof(SlotPosition)))
            {
                if (ctx.Field.At(TeamType.Enemy, pos) == null && ctx.Field.PlaceEnemy(extra, pos, ctx)) return extra;
            }
            return null;
        }

        private static void Emergency(BattleContext ctx)
        {
            ctx.ExecuteJudgment(
                new JudgmentInputRecord("Imp033bEmergency", ctx.Player.EntityId),
                c => c.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "Imp033bDepth", _ => { })
                {
                    TriggerDepth = BattleLimits.MaxTriggerDepth + 1
                }),
                JudgmentInputKind.Player);
            Assert.AreEqual(BattleOutcome.EmergencyStopped, ctx.Outcome);
        }

        private static RunResultSnapshot Capture(RunState run)
        {
            var status = RunStatisticsFlow.TryCaptureResult(run, run.RunId, out var snapshot);
            Assert.AreEqual(RunResultSnapshotStatus.Captured, status);
            Assert.IsNotNull(snapshot);
            return snapshot;
        }

        // ========== CHECK-01 공식 런 통계 모델 ==========

        [Test]
        public void C01_NewRun_StartsFromOfficialInitialValues_AndEachRunOwnsItsStatistics()
        {
            var a = NewRun("RUN-033B-A");
            var b = NewRun("RUN-033B-B");
            foreach (var run in new[] { a, b })
            {
                Assert.IsNotNull(run.Statistics);
                Assert.AreEqual(0, run.Statistics.EnemyKillCount);
                Assert.AreEqual(0, run.Statistics.BossKills.Count);
                Assert.AreEqual(0L, run.Statistics.ActivePlayMilliseconds);
                Assert.IsFalse(run.Statistics.IsActivePlayOpen);
                Assert.IsFalse(run.Statistics.IsSealed);
                Assert.IsNull(run.ResultSnapshot);
            }
            Assert.AreNotSame(a.Statistics, b.Statistics);

            WinBattleAtCurrentNode(a);
            Assert.Greater(a.Statistics.EnemyKillCount, 0);
            Assert.AreEqual(0, b.Statistics.EnemyKillCount, "다른 런 통계 혼입 금지");
        }

        [Test]
        public void C01_PublicSurface_CannotMutateStatistics()
        {
            var run = NewRun("RUN-033B-SURFACE");
            foreach (var p in typeof(RunStatistics).GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
                Assert.IsNull(p.GetSetMethod(false), p.Name + " must not have a public setter");
            foreach (var p in typeof(RunState).GetProperties().Where(p => p.Name == nameof(RunState.Statistics) || p.Name == nameof(RunState.ResultSnapshot)))
                Assert.IsNull(p.GetSetMethod(false), p.Name + " must not have a public setter");
            var bosses = (ICollection<RunBossKillRecord>)run.Statistics.BossKills;
            Assert.IsTrue(bosses.IsReadOnly);
            Assert.Throws<NotSupportedException>(() => bosses.Add(new RunBossKillRecord("B", 1, "X")));
            Assert.IsFalse(typeof(RunStatistics).GetConstructors().Any(), "외부 생성 금지");
        }

        // ========== CHECK-02 확정 사건 기반 집계 및 중복 방지 ==========

        [Test]
        public void C02_SettledPlayerKills_CountOncePerEntity_RepeatedFinishDoesNotRecount()
        {
            var run = NewRun("RUN-033B-KILL");
            var ctx = WinBattleAtCurrentNode(run);
            int dead = DeadEnemies(ctx);
            Assert.Greater(dead, 0);
            Assert.AreEqual(dead, run.Statistics.EnemyKillCount);

            RunBattle.Finish(run, ctx);
            Assert.AreEqual(RunBattleStatisticsStatus.AlreadySettled, RunStatisticsFlow.SettleBattle(run, ctx));
            Assert.AreEqual(dead, run.Statistics.EnemyKillCount);
        }

        [Test]
        public void C02_UnattributedAndEnemySideDeaths_AreExcluded()
        {
            var run = NewRun("RUN-033B-ATTR");
            var ctx = RunBattle.Start(run, _data);
            var alive = ctx.Enemies.Where(e => !e.IsDead).ToList();
            while (alive.Count < 3)
            {
                var extra = EnsureSecondEnemy(ctx);
                Assert.IsNotNull(extra, "test needs three enemies on the field");
                alive.Add(extra);
            }
            var attacker = alive[0];
            var victimByEnemy = alive[1];
            var victimByEnvironment = alive[2];

            ctx.ExecuteJudgment(new JudgmentInputRecord("Imp033bEnemyOnEnemy", ctx.Player.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction { Source = attacker, Target = victimByEnemy, BaseDamage = 9999, IgnoreDefense = true, IgnoreShield = true }),
                JudgmentInputKind.System);
            ctx.ExecuteJudgment(new JudgmentInputRecord("Imp033bNoSource", ctx.Player.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction { Target = victimByEnvironment, BaseDamage = 9999, IsStatusTick = true, IgnoreShield = true }),
                JudgmentInputKind.System);
            Assert.IsTrue(victimByEnemy.IsDead && victimByEnvironment.IsDead);
            int excluded = DeadEnemies(ctx);

            KillAllByPlayer(ctx);
            RunBattle.Finish(run, ctx);
            Assert.AreEqual(DeadEnemies(ctx) - excluded, run.Statistics.EnemyKillCount);
        }

        [Test]
        public void C02_EmergencyStoppedSession_TransfersNothing_RetryCountsOnlyTheSettledSession()
        {
            var run = NewRun("RUN-033B-EMERGENCY");
            var failed = RunBattle.Start(run, _data);
            var first = failed.Enemies.First(e => !e.IsDead);
            failed.ExecuteJudgment(new JudgmentInputRecord("Imp033bProvisional", failed.Player.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = first, BaseDamage = 9999, IgnoreDefense = true, IgnoreShield = true }),
                JudgmentInputKind.System);
            Assert.IsTrue(first.IsDead);
            Emergency(failed);
            RunBattle.Finish(run, failed);
            Assert.AreEqual(RunBattleStatisticsStatus.BattleNotSettled, RunStatisticsFlow.SettleBattle(run, failed));
            Assert.AreEqual(0, run.Statistics.EnemyKillCount);
            Assert.AreEqual(RunOutcome.InProgress, run.Outcome, "비상 중단은 패배·포기로 바꾸지 않는다");

            var retry = WinBattleAtCurrentNode(run);
            Assert.AreEqual(DeadEnemies(retry), run.Statistics.EnemyKillCount);
        }

        [Test]
        public void PM02_InBattleForfeit_KeepsKillsFromSettledJudgments_WithoutOtherBattleSettlement()
        {
            var run = NewRun("RUN-033B-FORFEIT-KILL");
            int hpBefore = run.CurrentHp;
            var ctx = RunBattle.Start(run, _data);
            if (ctx.Enemies.Count(e => !e.IsDead) < 2) Assert.IsNotNull(EnsureSecondEnemy(ctx));
            var victim = ctx.Enemies.First(e => !e.IsDead);
            ctx.ExecuteJudgment(new JudgmentInputRecord("Imp033bSettledKill", ctx.Player.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = victim, BaseDamage = 9999, IgnoreDefense = true, IgnoreShield = true }),
                JudgmentInputKind.System);
            Assert.IsTrue(victim.IsDead);
            Assert.AreEqual(BattleOutcome.None, ctx.Outcome);
            ctx.Player.CurrentHP = 1;
            ctx.State = BattleState.PlayerPhase; // 플레이어 조작 가능 경계 (IMP-073 T5-67)

            Assert.AreEqual(BattleAbandonStatus.Accepted, RunBattle.Forfeit(run, ctx));
            Assert.AreEqual(RunOutcome.Forfeit, run.Outcome);
            Assert.AreEqual(1, run.Statistics.EnemyKillCount, "포기 전 정착한 JU의 처치는 런 기록 (RD-13 §5 S01·§6.1)");
            Assert.AreEqual(hpBefore, run.CurrentHp, "포기한 전투의 HP 정산은 하지 않는다 (RD05-L08)");
            Assert.IsFalse(ctx.RunSettlementApplied);
            RunBattle.Finish(run, ctx);
            Assert.AreEqual(BattleAbandonStatus.RunNotInProgress, RunBattle.Forfeit(run, ctx));
            Assert.AreEqual(RunBattleStatisticsStatus.RunNotInProgress, RunStatisticsFlow.ApplyAbandonedBattle(run, ctx));
            Assert.AreEqual(1, run.Statistics.EnemyKillCount);
            Assert.AreEqual(1, Capture(run).EnemyKillCount);
        }

        [Test]
        public void C02_BattleFromAnotherRun_UnfinishedBattle_AndEndedRun_AreRejected()
        {
            var a = NewRun("RUN-033B-OWNER");
            var b = NewRun("RUN-033B-OTHER");
            var ctxA = RunBattle.Start(a, _data);
            Assert.AreEqual(RunBattleStatisticsStatus.BattleNotSettled, RunStatisticsFlow.SettleBattle(a, ctxA));
            KillAllByPlayer(ctxA);
            Assert.AreEqual(RunBattleStatisticsStatus.RunIdMismatch, RunStatisticsFlow.SettleBattle(b, ctxA));
            Assert.AreEqual(0, b.Statistics.EnemyKillCount);

            RunLifecycle.Forfeit(a);
            Assert.AreEqual(RunBattleStatisticsStatus.RunNotInProgress, RunStatisticsFlow.SettleBattle(a, ctxA));
            Assert.AreEqual(0, a.Statistics.EnemyKillCount);
            Assert.AreEqual(RunBattleStatisticsStatus.InvalidBattle, RunStatisticsFlow.SettleBattle(a, null));
        }

        [Test]
        public void C02_BossBody_CountsOnceInTotal_AndIsListedSeparately()
        {
            var run = NewRun("RUN-033B-BOSS");
            run.StageIndex = 8;
            Assert.AreEqual(NodeKind.Boss, RunMap.KindOf(run.Floor, run.Node, false));
            var ctx = WinBattleAtCurrentNode(run);
            var bosses = ctx.Graveyard.OfType<RuntimeEnemy>().Where(e => e.IsBoss).ToList();
            Assert.AreEqual(1, bosses.Count);

            Assert.AreEqual(DeadEnemies(ctx), run.Statistics.EnemyKillCount, "보스 본체는 전체 처치에 1회 포함");
            Assert.AreEqual(1, run.Statistics.BossKills.Count);
            var boss = run.Statistics.BossKills[0];
            Assert.AreEqual(bosses[0].DataId, boss.BossDefinitionId);
            Assert.AreEqual(1, boss.Floor);
            Assert.IsFalse(string.IsNullOrEmpty(boss.BattleExecutionId));
            StringAssert.Contains(run.RunId, boss.BattleExecutionId);
        }

        [Test]
        public void C02_NodeEntry_IsIdempotent_AndRejectsWrongRunNodeOrEndedRun()
        {
            var run = NewRun("RUN-033B-ENTRY");
            Assert.AreEqual(RunNodeEntryStatus.RunIdMismatch, RunStatisticsFlow.RecordNodeEntered(run, "OTHER", run.CurrentNodeId));
            Assert.AreEqual(RunNodeEntryStatus.NodeIdMismatch, RunStatisticsFlow.RecordNodeEntered(run, run.RunId, "F1-N2"));
            Assert.AreEqual(RunNodeEntryStatus.InvalidRun, RunStatisticsFlow.RecordNodeEntered(null, run.RunId, run.CurrentNodeId));
            Assert.AreEqual(RunNodeEntryStatus.Ok, RunStatisticsFlow.RecordNodeEntered(run, run.RunId, run.CurrentNodeId));
            Assert.AreEqual(RunNodeEntryStatus.AlreadyEntered, RunStatisticsFlow.RecordNodeEntered(run, run.RunId, run.CurrentNodeId));
            RunLifecycle.Forfeit(run);
            ConfirmEndedEntryRejected(run);
        }

        private static void ConfirmEndedEntryRejected(RunState run) =>
            Assert.AreEqual(RunNodeEntryStatus.RunNotInProgress, RunStatisticsFlow.RecordNodeEntered(run, run.RunId, run.CurrentNodeId));

        // ========== CHECK-03 런 시간 측정 계약 ==========

        [Test]
        public void C03_OnlyActiveSegmentsAccumulate_PauseIsExcluded_PeekDoesNotMutate()
        {
            var run = NewRun("RUN-033B-TIME");
            var clock = new FakeClock(1_000);
            Assert.AreEqual(RunPlayTimeStatus.Ok, RunStatisticsFlow.BeginActivePlay(run, run.RunId, clock));
            clock.Now = 4_000;
            Assert.AreEqual(3_000L, run.Statistics.PeekActivePlayMilliseconds(clock));
            Assert.AreEqual(3_000L, run.Statistics.PeekActivePlayMilliseconds(clock));
            Assert.AreEqual(0L, run.Statistics.ActivePlayMilliseconds, "조회는 누계를 바꾸지 않는다");
            Assert.IsTrue(run.Statistics.IsActivePlayOpen);
            Assert.AreEqual(RunPlayTimeStatus.Ok, RunStatisticsFlow.EndActivePlay(run, run.RunId, clock));
            Assert.AreEqual(3_000L, run.Statistics.ActivePlayMilliseconds);

            clock.Now = 60_000; // 일시정지·백그라운드 구간
            Assert.AreEqual(3_000L, run.Statistics.PeekActivePlayMilliseconds(clock));
            Assert.AreEqual(RunPlayTimeStatus.Ok, RunStatisticsFlow.BeginActivePlay(run, run.RunId, clock));
            clock.Now = 60_500;
            Assert.AreEqual(RunPlayTimeStatus.Ok, RunStatisticsFlow.EndActivePlay(run, run.RunId, clock));
            Assert.AreEqual(3_500L, run.Statistics.ActivePlayMilliseconds);
        }

        [Test]
        public void C03_InvalidSegmentRequests_AreRejectedWithoutChange()
        {
            var run = NewRun("RUN-033B-TIME-BAD");
            var clock = new FakeClock(10);
            Assert.AreEqual(RunPlayTimeStatus.NoOpenSegment, RunStatisticsFlow.EndActivePlay(run, run.RunId, clock));
            Assert.AreEqual(RunPlayTimeStatus.ClockMissing, RunStatisticsFlow.BeginActivePlay(run, run.RunId, null));
            Assert.AreEqual(RunPlayTimeStatus.RunIdMismatch, RunStatisticsFlow.BeginActivePlay(run, "OTHER", clock));
            Assert.AreEqual(RunPlayTimeStatus.InvalidRun, RunStatisticsFlow.BeginActivePlay(null, run.RunId, clock));
            Assert.AreEqual(RunPlayTimeStatus.Ok, RunStatisticsFlow.BeginActivePlay(run, run.RunId, clock));
            clock.Now = 20;
            Assert.AreEqual(RunPlayTimeStatus.SegmentAlreadyOpen, RunStatisticsFlow.BeginActivePlay(run, run.RunId, clock));
            Assert.AreEqual(10L, run.Statistics.PeekActivePlayMilliseconds(clock), "중복 시작은 시작 시점을 옮기지 않는다");
        }

        [Test]
        public void C03_ClockGoingBackwards_NeverProducesNegativeTime()
        {
            var run = NewRun("RUN-033B-TIME-BACK");
            var clock = new FakeClock(5_000);
            Assert.AreEqual(RunPlayTimeStatus.Ok, RunStatisticsFlow.BeginActivePlay(run, run.RunId, clock));
            clock.Now = 2_000;
            Assert.AreEqual(0L, run.Statistics.PeekActivePlayMilliseconds(clock));
            Assert.AreEqual(RunPlayTimeStatus.ClockWentBackwards, RunStatisticsFlow.EndActivePlay(run, run.RunId, clock));
            Assert.AreEqual(0L, run.Statistics.ActivePlayMilliseconds);
            Assert.IsFalse(run.Statistics.IsActivePlayOpen);
        }

        [Test]
        public void C03_EndTimeIsTheEndConfirmation_NotTheResultQuery_ThenTimeIsFrozen()
        {
            var run = NewRun("RUN-033B-TIME-END");
            var clock = new FakeClock(100);
            Assert.AreEqual(RunPlayTimeStatus.Ok, RunStatisticsFlow.BeginActivePlay(run, run.RunId, clock));
            clock.Now = 700;
            RunLifecycle.Forfeit(run);
            Assert.AreEqual(RunPlayTimeStatus.RunNotInProgress, RunStatisticsFlow.BeginActivePlay(run, run.RunId, clock));
            Assert.AreEqual(RunResultSnapshotStatus.ActivePlayOpen, RunStatisticsFlow.TryCaptureResult(run, run.RunId, out var none),
                "열린 구간을 결과 조회 시각으로 닫지 않는다");
            Assert.IsNull(none);
            Assert.IsNull(run.ResultSnapshot);
            Assert.IsFalse(run.Statistics.IsSealed);

            // 종료 확정 시각에 구간을 닫는다 (호출 순서: 종료 확정 → EndActivePlay → TryCaptureResult)
            Assert.AreEqual(RunPlayTimeStatus.Ok, RunStatisticsFlow.EndActivePlay(run, run.RunId, clock));
            clock.Now = 5_000; // 결과 화면 대기 (U13-8 제외 구간)
            var snapshot = Capture(run);
            Assert.AreEqual(600L, snapshot.ActivePlayMilliseconds);
            Assert.IsTrue(run.Statistics.IsSealed);
            Assert.IsFalse(run.Statistics.IsActivePlayOpen);

            clock.Now = 99_999;
            Assert.AreEqual(RunPlayTimeStatus.Sealed, RunStatisticsFlow.EndActivePlay(run, run.RunId, clock));
            Assert.AreEqual(RunPlayTimeStatus.RunNotInProgress, RunStatisticsFlow.BeginActivePlay(run, run.RunId, clock));
            Assert.AreEqual(600L, run.Statistics.ActivePlayMilliseconds);
            Assert.AreEqual(600L, run.Statistics.PeekActivePlayMilliseconds(clock));
            Assert.AreEqual(600L, run.ResultSnapshot.ActivePlayMilliseconds);
        }

        // ========== CHECK-04 종료 결과 불변 스냅샷 ==========

        [Test]
        public void C04_InProgressRun_IsNotCaptured_EmergencyStopIsNotConvertedToAResult()
        {
            var run = NewRun("RUN-033B-INPROGRESS");
            Assert.AreEqual(RunResultSnapshotStatus.RunNotEnded, RunStatisticsFlow.TryCaptureResult(run, run.RunId, out var s1));
            Assert.IsNull(s1);

            var ctx = RunBattle.Start(run, _data);
            Emergency(ctx);
            RunBattle.Finish(run, ctx);
            Assert.AreEqual(RunResultSnapshotStatus.RunNotEnded, RunStatisticsFlow.TryCaptureResult(run, run.RunId, out var s2));
            Assert.IsNull(s2);
            Assert.IsNull(run.ResultSnapshot);
            Assert.IsFalse(run.Statistics.IsSealed);
            Assert.AreEqual(RunResultSnapshotStatus.InvalidRun, RunStatisticsFlow.TryCaptureResult(null, run.RunId, out _));
            RunLifecycle.Forfeit(run);
            Assert.AreEqual(RunResultSnapshotStatus.RunIdMismatch, RunStatisticsFlow.TryCaptureResult(run, "OTHER", out _));
            Assert.IsNull(run.ResultSnapshot);
        }

        [Test]
        public void C04_ResultTypes_ForfeitHpZeroDeckEmpty_AndUnclassifiedDefeatIsRefused()
        {
            var forfeit = NewRun("RUN-033B-FORFEIT");
            RunLifecycle.Forfeit(forfeit);
            var fs = Capture(forfeit);
            Assert.AreEqual(RunOutcome.Forfeit, fs.Outcome);
            Assert.AreEqual(RunDefeatCause.None, fs.DefeatCause);

            var hp = NewRun("RUN-033B-HP0");
            hp.CurrentHp = 0;
            hp.Outcome = RunOutcome.Defeat;
            var hs = Capture(hp);
            Assert.AreEqual(RunOutcome.Defeat, hs.Outcome);
            Assert.AreEqual(RunDefeatCause.PlayerHpZero, hs.DefeatCause);
            Assert.IsNull(hs.DefeatCauseKey);

            var deck = NewRun("RUN-033B-DECK0");
            deck.RecordEmptyDeckDefeat("SHOP:F2-N6:REMOVE");
            var ds = Capture(deck);
            Assert.AreEqual(RunDefeatCause.RunDeckEmpty, ds.DefeatCause);
            Assert.AreEqual("SHOP:F2-N6:REMOVE", ds.DefeatCauseKey);

            var odd = NewRun("RUN-033B-ODD");
            odd.Outcome = RunOutcome.Defeat;
            Assert.AreEqual(RunResultSnapshotStatus.UnclassifiedDefeat, RunStatisticsFlow.TryCaptureResult(odd, odd.RunId, out var os));
            Assert.IsNull(os);
            Assert.IsNull(odd.ResultSnapshot);
            Assert.IsFalse(odd.Statistics.IsSealed);
        }

        [Test]
        public void C04_FinalBossVictory_AddsTheFinalNodeOnce_AndReportsTheFinalPosition()
        {
            var run = NewRun("RUN-033B-VICTORY");
            int guard = 0;
            while (run.Outcome == RunOutcome.InProgress && guard++ < 60) ConfirmAndComplete(run);
            Assert.AreEqual(RunOutcome.Victory, run.Outcome);

            var s = Capture(run);
            Assert.AreEqual(RunOutcome.Victory, s.Outcome);
            Assert.AreEqual(RunDefeatCause.None, s.DefeatCause);
            Assert.AreEqual(45, s.CompletedNodeCount);
            Assert.AreEqual(45, s.CompletedNodeIds.Distinct().Count());
            Assert.AreEqual("F1-N1", s.CompletedNodeIds[0]);
            Assert.AreEqual("F5-N9", s.CompletedNodeIds[44]);
            Assert.AreEqual(5, s.ReachedFloor);
            Assert.AreEqual(9, s.ReachedNode);
            Assert.AreEqual("F5-N9", s.ReachedNodeId);
            Assert.AreEqual("NEC", s.ClassId);
            Assert.AreEqual(run.RunId, s.RunId);
        }

        [Test]
        public void C04_ReachedNode_ExcludesAnUnenteredActiveNode()
        {
            var a = NewRun("RUN-033B-REACH-A");
            RunLifecycle.Forfeit(a);
            var sa = Capture(a);
            Assert.AreEqual(0, sa.ReachedFloor);
            Assert.AreEqual(0, sa.ReachedNode);
            Assert.IsNull(sa.ReachedNodeId);
            Assert.AreEqual(0, sa.CompletedNodeCount);

            var b = NewRun("RUN-033B-REACH-B");
            ConfirmAndComplete(b);
            Assert.AreEqual("F1-N2", b.CurrentNodeId);
            RunLifecycle.Forfeit(b);
            var sb = Capture(b);
            Assert.AreEqual("F1-N1", sb.ReachedNodeId, "미진입 활성 노드는 도달에 넣지 않는다");
            CollectionAssert.AreEqual(new[] { "F1-N1" }, sb.CompletedNodeIds.ToArray());

            var c = NewRun("RUN-033B-REACH-C");
            ConfirmAndComplete(c);
            Assert.AreEqual(RunNodeEntryStatus.Ok, RunStatisticsFlow.RecordNodeEntered(c, c.RunId, c.CurrentNodeId));
            RunLifecycle.Forfeit(c);
            var sc = Capture(c);
            Assert.AreEqual("F1-N2", sc.ReachedNodeId);
            Assert.AreEqual(1, sc.ReachedFloor);
            Assert.AreEqual(2, sc.ReachedNode);
            Assert.AreEqual(1, sc.CompletedNodeCount, "진입만 한 노드는 완료에 넣지 않는다");

            var d = NewRun("RUN-033B-REACH-D");
            RunBattle.Start(d, _data);
            RunLifecycle.Forfeit(d);
            Assert.AreEqual(RunOutcome.Forfeit, d.Outcome);
            Assert.AreEqual("F1-N1", Capture(d).ReachedNodeId, "전투를 연 노드는 진입한 노드다");
        }

        [Test]
        public void C04_FinalDeckAndRelics_FollowTheOfficialDefinition()
        {
            var run = NewRun("RUN-033B-DECK");
            var removed = run.Deck[0];
            Assert.IsTrue(run.RemoveCard(removed));
            var curse = run.AddCard("CUR_TEST_001");
            run.Deck.Add(new RunCard { InstanceId = 999, CardId = "FUS_TEST_001", FromFusion = true });
            var expectedCards = run.Deck.Where(c => !c.FromFusion).Select(c => (c.InstanceId, c.CardId, c.Upgraded)).ToList();
            var expectedRelics = run.Relics.ToList();
            RunLifecycle.Forfeit(run);

            var s = Capture(run);
            CollectionAssert.AreEqual(expectedCards, s.FinalDeck.Select(c => (c.InstanceId, c.CardId, c.Upgraded)).ToList());
            Assert.IsTrue(s.FinalDeck.Any(c => c.InstanceId == curse.InstanceId), "런 출신 저주 포함");
            Assert.IsFalse(s.FinalDeck.Any(c => c.InstanceId == removed.InstanceId), "영구 제거 카드 제외");
            Assert.IsFalse(s.FinalDeck.Any(c => c.InstanceId == 999), "융합 결과 제외");
            CollectionAssert.AreEqual(expectedRelics, s.FinalRelicIds.ToArray());
        }

        [Test]
        public void C04_RepeatedCapture_ReturnsTheSameSnapshot_WithoutRecountOrClockRead()
        {
            var run = NewRun("RUN-033B-REPEAT");
            WinBattleAtCurrentNode(run);
            var clock = new FakeClock(0);
            RunStatisticsFlow.BeginActivePlay(run, run.RunId, clock);
            clock.Now = 1_234;
            RunLifecycle.Forfeit(run);
            RunStatisticsFlow.EndActivePlay(run, run.RunId, clock);
            int reads = clock.Reads;
            var first = Capture(run);

            clock.Now = 50_000;
            Assert.AreEqual(RunResultSnapshotStatus.AlreadyCaptured, RunStatisticsFlow.TryCaptureResult(run, run.RunId, out var second));
            Assert.AreSame(first, second);
            Assert.AreSame(first, run.ResultSnapshot);
            Assert.AreEqual(reads, clock.Reads, "반복 종료 요청은 시간을 다시 읽지 않는다");
            Assert.AreEqual(1_234L, second.ActivePlayMilliseconds);
            Assert.AreEqual(RunResultSnapshotStatus.RunIdMismatch, RunStatisticsFlow.TryCaptureResult(run, "OTHER", out var third));
            Assert.IsNull(third);
        }

        [Test]
        public void C04_SnapshotIsDetachedFromLaterSourceChanges_AndItsCollectionsRejectWrites()
        {
            var run = NewRun("RUN-033B-DETACH");
            run.StageIndex = 8;
            WinBattleAtCurrentNode(run);
            run.StageIndex = 0;
            ConfirmAndComplete(run);
            RunLifecycle.Forfeit(run);
            var s = Capture(run);
            int deckCount = s.FinalDeck.Count;
            int relicCount = s.FinalRelicIds.Count;
            var bossBefore = s.BossKills.Single();
            int kills = s.EnemyKillCount;

            run.Deck.Clear();
            run.AddCard("NEC_MON_001");
            run.Relics.Add("REL_TEST_AFTER");
            run.Floor = 4;
            run.StageIndex = 6;
            run.Outcome = RunOutcome.Victory;
            Assert.AreEqual(RunBattleStatisticsStatus.Sealed, RunStatisticsFlow.SettleBattle(run, RunBattle.Start(NewRun("RUN-033B-DETACH-2"), _data)));

            Assert.AreEqual(deckCount, s.FinalDeck.Count);
            Assert.AreEqual(relicCount, s.FinalRelicIds.Count);
            Assert.AreEqual(RunOutcome.Forfeit, s.Outcome);
            Assert.AreEqual("F1-N1", s.ReachedNodeId);
            Assert.AreEqual(kills, s.EnemyKillCount);
            Assert.AreSame(bossBefore, s.BossKills.Single());

            Assert.Throws<NotSupportedException>(() => ((IList<RunResultCard>)s.FinalDeck).Add(s.FinalDeck[0]));
            Assert.Throws<NotSupportedException>(() => ((IList<RunResultCard>)s.FinalDeck)[0] = s.FinalDeck[0]);
            Assert.Throws<NotSupportedException>(() => ((IList<string>)s.FinalRelicIds).Clear());
            Assert.Throws<NotSupportedException>(() => ((IList<string>)s.CompletedNodeIds).Add("F9-N9"));
            Assert.Throws<NotSupportedException>(() => ((IList<RunBossKillRecord>)s.BossKills).RemoveAt(0));
            foreach (var t in new[] { typeof(RunResultSnapshot), typeof(RunResultCard), typeof(RunBossKillRecord) })
                foreach (var p in t.GetProperties())
                    Assert.IsNull(p.GetSetMethod(true), t.Name + "." + p.Name + " must be get-only");
        }

        // ========== IMP-033B 설계 A안: A-01 처치 귀속·A-02 상태 출처·A-03 기본 난이도 (2026-12-12 사용자 승인) ==========

        private static RuntimeEnemy[] Enemies(BattleContext ctx, int count)
        {
            var alive = ctx.Enemies.Where(e => !e.IsDead).ToList();
            while (alive.Count < count)
            {
                var extra = EnsureSecondEnemy(ctx);
                Assert.IsNotNull(extra, "test needs more enemies on the field");
                alive.Add(extra);
            }
            return alive.Take(count).ToArray();
        }

        private static RuntimeMonster Ally(BattleContext ctx, SlotPosition slot = SlotPosition.Front)
        {
            var ally = new RuntimeMonster("A33B" + slot, "test", 30, 1, 0, null);
            var result = SummonResult.RejectedFullField;
            Act(ctx, "Imp033bSummon", c => result = c.Field.TrySummonAlly(ally, slot, c));
            Assert.AreEqual(SummonResult.Placed, result);
            Assert.IsTrue(ctx.Allies.Contains(ally) && !ally.IsDead && ally.EntityId.HasValue);
            return ally;
        }

        private static void Act(BattleContext ctx, string id, Action<BattleContext> body) =>
            ctx.ExecuteJudgment(new JudgmentInputRecord(id, ctx.Player.EntityId), body, JudgmentInputKind.System);

        private static void EndTurnTicks(BattleContext ctx)
        {
            ctx.State = BattleState.PlayerPhase;
            ctx.EndPlayerTurn();
        }

        private static bool Pending(BattleContext ctx, RuntimeUnit unit) =>
            ctx.PendingRunKills.Any(k => k.EntityId.Equals(unit.EntityId.Value));

        private static void PlayCardOn(BattleContext ctx, string cardId, int instanceId, RuntimeUnit target)
        {
            var def = ctx.Cards.Get(cardId);
            Assert.IsNotNull(def, cardId);
            var card = def.CreateCard(instanceId);
            Assert.IsTrue(ctx.Player.Deck.AddToHand(card));
            ctx.Player.CurrentCrystal = 10;
            ctx.State = BattleState.PlayerPhase;
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(card, target), cardId);
        }

        [Test]
        public void A01_PlayerCardBurnAndPoison_KillsAreCounted_RegressionOfZeroCandidates()
        {
            // 재현: 플레이어 Burn으로 적이 죽어도 처치 후보가 0건이었다 (PM-CHECK-01).
            var run = NewRun("RUN-033B-A01-DOT");
            var ctx = RunBattle.Start(run, _data);
            var v = Enemies(ctx, 2);
            PlayCardOn(ctx, "ELE_SKL_001", 9301, v[0]);
            PlayCardOn(ctx, "NEC_SKL_003", 9302, v[1]);
            Assert.IsTrue(v[0].Statuses.Has(StatusType.Burn) && v[1].Statuses.Has(StatusType.Poison));
            v[0].CurrentHP = 1;
            v[1].CurrentHP = 1;
            Assert.AreEqual(StatusDamageAttribution.Player, v[0].Statuses.DamageAttribution(StatusType.Burn));
            Assert.AreEqual(StatusDamageAttribution.Player, v[1].Statuses.DamageAttribution(StatusType.Poison));

            EndTurnTicks(ctx);

            Assert.IsTrue(v[0].IsDead && v[1].IsDead);
            Assert.IsTrue(Pending(ctx, v[0]), "플레이어 Burn 처치");
            Assert.IsTrue(Pending(ctx, v[1]), "플레이어 Poison 처치");
        }

        [Test]
        public void A01_EnemySideAndUnattributedStatusDamage_AreExcluded()
        {
            var run = NewRun("RUN-033B-A01-EXCL");
            var ctx = RunBattle.Start(run, _data);
            var v = Enemies(ctx, 3);
            Act(ctx, "Imp033bEnemyDot", c =>
            {
                v[0].Statuses.Apply(StatusType.Burn, 3, c, StatusSource.Of(v[2], "TEST_ENEMY_BURN"));
                v[1].Statuses.Apply(StatusType.Poison, 3, c); // 귀속 없는 환경·시스템 부여
            });
            v[0].CurrentHP = 1;
            v[1].CurrentHP = 1;
            Assert.AreEqual(StatusDamageAttribution.Enemy, v[0].Statuses.DamageAttribution(StatusType.Burn));
            Assert.AreEqual(StatusDamageAttribution.None, v[1].Statuses.DamageAttribution(StatusType.Poison));

            EndTurnTicks(ctx);

            Assert.IsTrue(v[0].IsDead && v[1].IsDead);
            Assert.IsFalse(Pending(ctx, v[0]), "적 측 Burn 사망 제외");
            Assert.IsFalse(Pending(ctx, v[1]), "귀속 없는 환경 피해 제외");
        }

        [Test]
        public void A01_PlayerSideReflectAndDeathEffect_AreCounted_EnemySideOnesAreExcluded()
        {
            var run = NewRun("RUN-033B-A01-REFL");
            var ctx = RunBattle.Start(run, _data);
            var v = Enemies(ctx, 4);
            var ally = Ally(ctx);
            Act(ctx, "Imp033bAllyReflect", c => c.Queue.EnqueueTrigger(new DamageAction
            {
                Source = ally, Target = v[0], BaseDamage = 9999, IsReflect = true, IgnoreShield = true, EventSource = BattleEventSource.Reflect
            }));
            Act(ctx, "Imp033bEnemyReflect", c => c.Queue.EnqueueTrigger(new DamageAction
            {
                Source = v[3], Target = v[1], BaseDamage = 9999, IsReflect = true, IgnoreShield = true, EventSource = BattleEventSource.Reflect
            }));
            Act(ctx, "Imp033bAllyDies", c => c.Queue.EnqueueMain(new DamageAction { Source = v[3], Target = ally, BaseDamage = 9999, IgnoreDefense = true, IgnoreShield = true }));
            Assert.IsTrue(ally.IsDead);
            Act(ctx, "Imp033bAllyDeathEffect", c => c.Queue.EnqueueMain(new DamageAction
            {
                Source = ally, Target = v[2], BaseDamage = 9999, IsStatusTick = true, EventSource = BattleEventSource.Trigger
            }));

            Assert.IsTrue(v[0].IsDead && v[1].IsDead && v[2].IsDead);
            Assert.IsTrue(Pending(ctx, v[0]), "플레이어 측 반사 처치");
            Assert.IsFalse(Pending(ctx, v[1]), "적 측 반사 제외");
            Assert.IsTrue(Pending(ctx, v[2]), "플레이어 측 사망 효과 처치");

            // 적 측 사망 효과: 죽은 적(v[1])의 사망 효과 피해가 남은 적을 죽인다.
            Act(ctx, "Imp033bEnemyDeathEffect", c => c.Queue.EnqueueMain(new DamageAction
            {
                Source = v[1], Target = v[3], BaseDamage = 9999, IsStatusTick = true, EventSource = BattleEventSource.Trigger
            }));
            Assert.IsTrue(v[3].IsDead);
            Assert.IsFalse(Pending(ctx, v[3]), "적 측 사망 효과 제외");
        }

        [Test]
        public void A01_ApplierDeathDoesNotRemoveAttribution_DuplicateDeathCountsOnce()
        {
            var run = NewRun("RUN-033B-A01-APPLIER");
            var ctx = RunBattle.Start(run, _data);
            var v = Enemies(ctx, 2);
            var ally = Ally(ctx);
            Act(ctx, "Imp033bAllyBurn", c => v[0].Statuses.Apply(StatusType.Burn, 2, c, StatusSource.Of(ally, "test")));
            Act(ctx, "Imp033bAllyDies", c => c.Queue.EnqueueMain(new DamageAction { Source = v[1], Target = ally, BaseDamage = 9999, IgnoreDefense = true, IgnoreShield = true }));
            Assert.IsTrue(ally.IsDead);
            var record = v[0].Statuses.StackRecords(StatusType.Burn).Single();
            Assert.AreEqual(StatusSourceSide.Player, record.Side);
            Assert.AreEqual(ally.EntityId, record.EntityId, "부여 당시 출처를 보존한다");
            v[0].CurrentHP = 1;

            EndTurnTicks(ctx);

            Assert.IsTrue(v[0].IsDead);
            Assert.AreEqual(1, ctx.PendingRunKills.Count(k => k.EntityId.Equals(v[0].EntityId.Value)), "같은 사망 사건은 한 번");
            KillAllByPlayer(ctx);
            RunBattle.Finish(run, ctx);
            Assert.AreEqual(ctx.Graveyard.OfType<RuntimeEnemy>().Count(), run.Statistics.EnemyKillCount);
        }

        [Test]
        public void A02_CappedGrant_RecordsOnlyTheEffectiveAmount()
        {
            var run = NewRun("RUN-033B-A02-CAP");
            var ctx = RunBattle.Start(run, _data);
            var v = Enemies(ctx, 2);
            Act(ctx, "Imp033bCap", c =>
            {
                v[0].Statuses.Apply(StatusType.Burn, 18, c, StatusSource.Of(v[1], "TEST_ENEMY_BURN"));
                v[0].Statuses.Apply(StatusType.Burn, 5, c, StatusSource.Of(c.Player, "TEST_PLAYER_BURN"));
                v[1].Statuses.Apply(StatusType.Poison, 20, c, StatusSource.Of(c.Player, "TEST_PLAYER_POISON"));
                v[1].Statuses.Apply(StatusType.Poison, 3, c, StatusSource.Of(c.Player, "TEST_PLAYER_POISON"));
            });

            Assert.AreEqual(StatusContainer.MaxDotStacks, v[0].Statuses.Stacks(StatusType.Burn), "상한 20 유지");
            var burn = v[0].Statuses.StackRecords(StatusType.Burn);
            CollectionAssert.AreEqual(new[] { StatusSourceSide.Enemy, StatusSourceSide.Player }, burn.Select(r => r.Side).ToArray());
            CollectionAssert.AreEqual(new[] { 18, 2 }, burn.Select(r => r.Amount).ToArray(), "실제 증가분 2만 기록");
            Assert.Less(burn[0].Order, burn[1].Order, "적용 순서");
            Assert.AreEqual("TEST_PLAYER_BURN", burn[1].EffectId);
            Assert.AreEqual(StatusDamageAttribution.Unconfirmed, v[0].Statuses.DamageAttribution(StatusType.Burn));

            var poison = v[1].Statuses.StackRecords(StatusType.Poison);
            Assert.AreEqual(1, poison.Count, "상한에 막힌 부여는 기록하지 않는다");
            Assert.AreEqual(20, poison[0].Amount);
        }

        [Test]
        public void A02_DecayConsumeRemoveAndClear_KeepAttributionInStepWithStacks()
        {
            var run = NewRun("RUN-033B-A02-SYNC");
            var ctx = RunBattle.Start(run, _data);
            var v = Enemies(ctx, 1)[0];
            v.CurrentHP = 500;
            Act(ctx, "Imp033bSync", c => v.Statuses.Apply(StatusType.Burn, 5, c, StatusSource.Of(c.Player, "TEST")));

            EndTurnTicks(ctx); // Burn 틱 뒤 자연 감소 −1
            Assert.AreEqual(4, v.Statuses.Stacks(StatusType.Burn));
            Assert.IsTrue(v.Statuses.TryGetRemainingStacks(StatusType.Burn, StatusSourceSide.Player, out int remaining));
            Assert.AreEqual(4, remaining);
            Assert.AreEqual(StatusDamageAttribution.Player, v.Statuses.DamageAttribution(StatusType.Burn));

            v.Statuses.ConsumeBurn(3);
            Assert.IsTrue(v.Statuses.TryGetRemainingStacks(StatusType.Burn, StatusSourceSide.Player, out remaining));
            Assert.AreEqual(1, remaining);

            v.Statuses.Remove(StatusType.Burn); // 정화·제거
            Assert.IsEmpty(v.Statuses.StackRecords(StatusType.Burn));
            Assert.AreEqual(StatusDamageAttribution.None, v.Statuses.DamageAttribution(StatusType.Burn));

            Act(ctx, "Imp033bSync2", c => v.Statuses.Apply(StatusType.Poison, 4, c, StatusSource.Of(c.Player, "TEST")));
            v.Statuses.ClearAll(); // 전투 종료 초기화
            Assert.IsEmpty(v.Statuses.StackRecords(StatusType.Poison));
            Assert.AreEqual(StatusDamageAttribution.None, v.Statuses.DamageAttribution(StatusType.Poison));

            var fresh = new RuntimeEnemy("X33B-NEW", "ENE_1F_GHO_001", 30, 1, 0, false);
            Assert.IsEmpty(fresh.Statuses.StackRecords(StatusType.Burn), "새 개체는 기록 없이 시작");
        }

        [Test]
        public void A02_MixedSameTypeStack_FatalSourceIsUnconfirmed_AndIsNotCountedAsPlayer()
        {
            var run = NewRun("RUN-033B-A02-MIX");
            var ctx = RunBattle.Start(run, _data);
            var v = Enemies(ctx, 3);
            Act(ctx, "Imp033bMix", c =>
            {
                v[0].Statuses.Apply(StatusType.Burn, 1, c, StatusSource.Of(v[2], "TEST_ENEMY"));
                v[0].Statuses.Apply(StatusType.Burn, 3, c, StatusSource.Of(c.Player, "TEST_PLAYER"));
                v[1].Statuses.Apply(StatusType.Poison, 3, c, StatusSource.Of(c.Player, "TEST_PLAYER"));
                v[1].Statuses.Apply(StatusType.Poison, 1, c); // 환경
            });
            v[0].CurrentHP = 2;
            v[2].CurrentHP = 500;
            Act(ctx, "Imp033bMixSurvivor", c =>
            {
                v[2].Statuses.Apply(StatusType.Burn, 2, c, StatusSource.Of(c.Player, "TEST_PLAYER"));
                v[2].Statuses.Apply(StatusType.Burn, 2, c, StatusSource.Of(v[0], "TEST_ENEMY"));
            });
            v[1].CurrentHP = 2;

            EndTurnTicks(ctx);

            Assert.IsTrue(v[0].IsDead && v[1].IsDead);
            Assert.IsFalse(Pending(ctx, v[0]), "같은 틱 안의 혼합 출처는 치명 출처 확인 불가");
            Assert.IsFalse(Pending(ctx, v[1]), "플레이어+환경 혼합도 플레이어로 추정하지 않는다");
            Assert.AreEqual(3, v[2].Statuses.Stacks(StatusType.Burn));
            Assert.IsFalse(v[2].Statuses.TryGetRemainingStacks(StatusType.Burn, StatusSourceSide.Player, out _),
                "혼합 스택 감소 뒤 출처별 잔량은 소비 순서 없이 정하지 않는다");
            Assert.AreEqual(StatusDamageAttribution.Unconfirmed, v[2].Statuses.DamageAttribution(StatusType.Burn));
        }

        [Test]
        public void A02_DifferentDots_TheExistingTickOrderIdentifiesTheFatalSource()
        {
            var run = NewRun("RUN-033B-A02-ORDER");
            var ctx = RunBattle.Start(run, _data);
            var v = Enemies(ctx, 3);
            Act(ctx, "Imp033bOrder", c =>
            {
                v[0].Statuses.Apply(StatusType.Burn, 2, c, StatusSource.Of(c.Player, "TEST_PLAYER"));
                v[0].Statuses.Apply(StatusType.Poison, 5, c, StatusSource.Of(v[2], "TEST_ENEMY"));
                v[1].Statuses.Apply(StatusType.Burn, 2, c, StatusSource.Of(v[2], "TEST_ENEMY"));
                v[1].Statuses.Apply(StatusType.Poison, 5, c, StatusSource.Of(c.Player, "TEST_PLAYER"));
            });
            v[0].CurrentHP = 2;
            v[1].CurrentHP = 2;

            EndTurnTicks(ctx);

            Assert.IsTrue(v[0].IsDead && v[1].IsDead);
            Assert.IsTrue(Pending(ctx, v[0]), "Burn(플레이어)이 먼저 처리되어 치명");
            Assert.IsFalse(Pending(ctx, v[1]), "Burn(적)이 먼저 처리되어 치명");
        }

        [Test]
        public void A02_SourceTracking_LeavesBattleResultsEventsAndRngUnchanged()
        {
            (int[] hp, int[] stacks, BattleEventRecord[] events, long rng, BattleOutcome outcome) Play(bool attributed)
            {
                var run = NewRun("RUN-033B-A02-SAME", 7331);
                var ctx = RunBattle.Start(run, _data);
                var sink = new RecordingBattleEventSink();
                ctx.EventSink = sink;
                var v = Enemies(ctx, 2);
                v[0].CurrentHP = 3;
                Act(ctx, "Imp033bSame", c =>
                {
                    var src = attributed ? StatusSource.Of(c.Player, "TEST") : StatusSource.Unattributed;
                    v[0].Statuses.Apply(StatusType.Burn, 5, c, src);
                    v[1].Statuses.Apply(StatusType.Poison, 4, c, src);
                    v[1].Statuses.Apply(StatusType.Burn, 19, c, src);
                });
                EndTurnTicks(ctx);
                var units = ctx.Enemies.Cast<RuntimeUnit>().Concat(new[] { ctx.Player }).ToArray();
                return (units.Select(u => u.CurrentHP).ToArray(),
                    units.SelectMany(u => new[] { u.Statuses.Stacks(StatusType.Burn), u.Statuses.Stacks(StatusType.Poison) }).ToArray(),
                    sink.SnapshotAllEvents().ToArray(), run.EnsureRngStreams().TotalConsumedCount, ctx.Outcome);
            }

            var plain = Play(false);
            var tracked = Play(true);
            CollectionAssert.AreEqual(plain.hp, tracked.hp);
            CollectionAssert.AreEqual(plain.stacks, tracked.stacks);
            CollectionAssert.AreEqual(plain.events, tracked.events, "사건 목록·순서 동일");
            Assert.AreEqual(plain.rng, tracked.rng);
            Assert.AreEqual(plain.outcome, tracked.outcome);
        }

        [Test]
        public void A03_DefaultDifficulty_IsFixedAtRunStart_AndKeptInTheSnapshot()
        {
            Assert.AreEqual("DIFF.NORMAL", RunDifficulty.NormalId);
            Assert.AreEqual("일반", RunDifficulty.NormalDisplayName);
            var run = NewRun("RUN-033B-A03");
            Assert.AreEqual(RunDifficulty.NormalId, run.DifficultyId);
            Assert.IsNull(typeof(RunState).GetProperty(nameof(RunState.DifficultyId)).GetSetMethod(true), "런 진행 중 불변");

            WinBattleAtCurrentNode(run);
            ConfirmAndComplete(run);
            Assert.AreEqual(RunDifficulty.NormalId, run.DifficultyId);
            RunLifecycle.Forfeit(run);
            var s = Capture(run);
            Assert.AreEqual(RunDifficulty.NormalId, s.DifficultyId);
            Assert.AreEqual(RunResultSnapshotStatus.AlreadyCaptured, RunStatisticsFlow.TryCaptureResult(run, run.RunId, out var again));
            Assert.AreEqual(RunDifficulty.NormalId, again.DifficultyId);
        }

        // ========== PM-CHECK-04 공식 휴식 세션 진입 (IMP-032B 통합) ==========

        private static RunState NewRunAtRest(string runId)
        {
            var run = NewRun(runId);
            run.StageIndex = 7; // F1-N8 공식 휴식 노드
            Assert.IsTrue(OfficialRestFlow.IsOfficialRestNode(run, "F1-N8"));
            return run;
        }

        private static OfficialRestSession EnterRest(RunState run)
        {
            Assert.IsTrue(OfficialRestFlow.TryEnterOrGetSession(run, run.RunId, run.CurrentNodeId, out var session, out var status), status.ToString());
            return session;
        }

        private static void AssertReachedRestOnly(RunResultSnapshot s)
        {
            Assert.AreEqual("F1-N8", s.ReachedNodeId);
            Assert.AreEqual(1, s.ReachedFloor);
            Assert.AreEqual(8, s.ReachedNode);
            Assert.AreEqual(0, s.CompletedNodeCount, "휴식 세션만으로 완료 노드 수를 늘리지 않는다");
        }

        [Test]
        public void PM04_RestEntered_ThenForfeit_WithoutChoice_ReachesTheRestNode()
        {
            var run = NewRunAtRest("RUN-033B-R1");
            EnterRest(run);
            RunLifecycle.Forfeit(run);
            AssertReachedRestOnly(Capture(run));
        }

        [Test]
        public void PM04_RestHealBuffOrPurifyChoice_ThenForfeit_ReachesTheRestNode()
        {
            var heal = NewRunAtRest("RUN-033B-R2");
            heal.CurrentHp = 30;
            var hs = EnterRest(heal);
            Assert.IsTrue(OfficialRestFlow.TryHeal(heal, heal.RunId, "F1-N8", hs.SessionId, out _, out var healSt), healSt.ToString());
            RunLifecycle.Forfeit(heal);
            AssertReachedRestOnly(Capture(heal));

            var buff = NewRunAtRest("RUN-033B-R3");
            var bs = EnterRest(buff);
            Assert.IsTrue(OfficialRestFlow.TryAcquireBuff(buff, buff.RunId, "F1-N8", bs.SessionId, bs.BuffCandidates[0].Id, out _, out var buffSt), buffSt.ToString());
            RunLifecycle.Forfeit(buff);
            AssertReachedRestOnly(Capture(buff));

            var purify = NewRunAtRest("RUN-033B-R4");
            Assert.IsTrue(RunPersistentEffects.TryAcquireFloorDebuffFromEvent(purify, SchemaInvariants.CrusadePressureId, "EVT_033B", out var debuff, out _, purifiable: true));
            var ps = EnterRest(purify);
            Assert.IsTrue(OfficialRestFlow.TryPurifyFloorDebuff(purify, purify.RunId, "F1-N8", ps.SessionId, debuff.InstanceSequence, out _, out var purifySt, expectedInstanceKey: debuff.InstanceKey), purifySt.ToString());
            RunLifecycle.Forfeit(purify);
            AssertReachedRestOnly(Capture(purify));
        }

        [Test]
        public void PM04_RestEntryFailure_IsNotAnEntry()
        {
            var run = NewRunAtRest("RUN-033B-R5");
            Assert.IsFalse(OfficialRestFlow.TryEnterOrGetSession(run, "OTHER-RUN", "F1-N8", out _, out _));
            Assert.IsFalse(OfficialRestFlow.TryEnterOrGetSession(run, run.RunId, "F1-N7", out _, out _));
            Assert.IsFalse(OfficialRestFlow.TryEnterOrGetSession(run, run.RunId, "F1-N8", out _, out _,
                new[] { NodeBuffDefinition.OfficialAllyAtk }));
            RunLifecycle.Forfeit(run);
            var s = Capture(run);
            Assert.IsNull(s.ReachedNodeId, "진입 실패 노드는 도달에 넣지 않는다");
            Assert.AreEqual(0, s.CompletedNodeCount);
        }

        [Test]
        public void PM04_RestReentry_ReturnsTheSameSession_AndCountsTheNodeOnce()
        {
            var run = NewRunAtRest("RUN-033B-R6");
            var first = EnterRest(run);
            var second = EnterRest(run);
            Assert.AreSame(first, second);
            RunLifecycle.Forfeit(run);
            var s = Capture(run);
            AssertReachedRestOnly(s);
            Assert.AreEqual(0, s.CompletedNodeIds.Count);
        }

        [Test]
        public void PM04_RestCompleted_NextNodeNotYetEntered_ReachesTheRestNode()
        {
            var run = NewRunAtRest("RUN-033B-R7");
            run.CurrentHp = 30;
            var session = EnterRest(run);
            Assert.IsTrue(OfficialRestFlow.TryHeal(run, run.RunId, "F1-N8", session.SessionId, out _, out var st), st.ToString());
            Assert.IsTrue(RunFlow.TryCompleteNode(run, run.RunId, "F1-N8", out var done), done?.Status.ToString());
            Assert.AreEqual("F1-N9", run.CurrentNodeId);
            RunLifecycle.Forfeit(run);
            var s = Capture(run);
            Assert.AreEqual("F1-N8", s.ReachedNodeId, "다음 노드 미진입");
            Assert.AreEqual(1, s.CompletedNodeCount);
        }

        [Test]
        public void PM04_RestSessionOfAnotherRunOrAnEarlierNode_DoesNotMarkTheCurrentNode()
        {
            var a = NewRunAtRest("RUN-033B-R8A");
            EnterRest(a);
            var b = NewRunAtRest("RUN-033B-R8B");
            RunLifecycle.Forfeit(b);
            Assert.IsNull(Capture(b).ReachedNodeId, "다른 런의 휴식 세션");

            a.StageIndex = 8; // 휴식 세션은 F1-N8에 남고 현재 노드는 F1-N9
            RunLifecycle.Forfeit(a);
            var s = Capture(a);
            Assert.AreNotEqual("F1-N9", s.ReachedNodeId, "이전 노드의 휴식 세션은 현재 노드 진입이 아니다");
            Assert.AreEqual(0, s.CompletedNodeCount);
        }

        // ========== CHECK-06 조회 무변경 및 결정성 ==========

        [Test]
        public void C06_QueriesAndStatisticsOperations_ConsumeNoRngAndChangeNothing()
        {
            var run = NewRun("RUN-033B-RNG");
            WinBattleAtCurrentNode(run);
            var streams = run.EnsureRngStreams();
            long consumed = streams.TotalConsumedCount;
            int kills = run.Statistics.EnemyKillCount;
            var clock = new FakeClock(10);

            for (int i = 0; i < 3; i++)
            {
                _ = run.Statistics.EnemyKillCount;
                _ = run.Statistics.BossKills.Count;
                _ = run.Statistics.PeekActivePlayMilliseconds(clock);
                _ = run.ResultSnapshot;
            }
            RunStatisticsFlow.BeginActivePlay(run, run.RunId, clock);
            clock.Now = 20;
            RunStatisticsFlow.EndActivePlay(run, run.RunId, clock);
            RunStatisticsFlow.RecordNodeEntered(run, run.RunId, run.CurrentNodeId);
            RunLifecycle.Forfeit(run);
            var s = Capture(run);
            for (int i = 0; i < 3; i++) _ = RunStatisticsFlow.TryCaptureResult(run, run.RunId, out _);

            Assert.AreEqual(consumed, streams.TotalConsumedCount);
            Assert.AreSame(streams, run.EnsureRngStreams());
            Assert.AreEqual(kills, run.Statistics.EnemyKillCount);
            Assert.AreEqual(kills, s.EnemyKillCount);
            Assert.AreEqual(10L, s.ActivePlayMilliseconds);
        }

        [Test]
        public void C06_SameInputsAndClock_ReproduceTheSameSnapshot()
        {
            RunResultSnapshot Play()
            {
                var run = NewRun("RUN-033B-DET", 4242);
                var clock = new FakeClock(500);
                RunStatisticsFlow.BeginActivePlay(run, run.RunId, clock);
                WinBattleAtCurrentNode(run);
                ConfirmAndComplete(run);
                clock.Now = 2_750;
                RunStatisticsFlow.EndActivePlay(run, run.RunId, clock);
                RunLifecycle.Forfeit(run);
                return Capture(run);
            }

            var a = Play();
            var b = Play();
            Assert.AreEqual(a.RunId, b.RunId);
            Assert.AreEqual(a.Outcome, b.Outcome);
            Assert.AreEqual(a.EnemyKillCount, b.EnemyKillCount);
            Assert.AreEqual(a.ActivePlayMilliseconds, b.ActivePlayMilliseconds);
            Assert.AreEqual(2_250L, a.ActivePlayMilliseconds);
            CollectionAssert.AreEqual(a.CompletedNodeIds.ToArray(), b.CompletedNodeIds.ToArray());
            CollectionAssert.AreEqual(a.FinalDeck.Select(c => c.InstanceId + c.CardId).ToArray(), b.FinalDeck.Select(c => c.InstanceId + c.CardId).ToArray());
            Assert.AreEqual(a.ReachedNodeId, b.ReachedNodeId);
        }
    }
}
