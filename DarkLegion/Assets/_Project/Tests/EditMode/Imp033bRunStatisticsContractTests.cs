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
    [Category("IMP-033B")]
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

            RunFlow.Forfeit(a);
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
            RunFlow.Forfeit(run);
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
            RunFlow.Forfeit(run);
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
            RunFlow.Forfeit(run);
            Assert.AreEqual(RunResultSnapshotStatus.RunIdMismatch, RunStatisticsFlow.TryCaptureResult(run, "OTHER", out _));
            Assert.IsNull(run.ResultSnapshot);
        }

        [Test]
        public void C04_ResultTypes_ForfeitHpZeroDeckEmpty_AndUnclassifiedDefeatIsRefused()
        {
            var forfeit = NewRun("RUN-033B-FORFEIT");
            RunFlow.Forfeit(forfeit);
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
            RunFlow.Forfeit(a);
            var sa = Capture(a);
            Assert.AreEqual(0, sa.ReachedFloor);
            Assert.AreEqual(0, sa.ReachedNode);
            Assert.IsNull(sa.ReachedNodeId);
            Assert.AreEqual(0, sa.CompletedNodeCount);

            var b = NewRun("RUN-033B-REACH-B");
            ConfirmAndComplete(b);
            Assert.AreEqual("F1-N2", b.CurrentNodeId);
            RunFlow.Forfeit(b);
            var sb = Capture(b);
            Assert.AreEqual("F1-N1", sb.ReachedNodeId, "미진입 활성 노드는 도달에 넣지 않는다");
            CollectionAssert.AreEqual(new[] { "F1-N1" }, sb.CompletedNodeIds.ToArray());

            var c = NewRun("RUN-033B-REACH-C");
            ConfirmAndComplete(c);
            Assert.AreEqual(RunNodeEntryStatus.Ok, RunStatisticsFlow.RecordNodeEntered(c, c.RunId, c.CurrentNodeId));
            RunFlow.Forfeit(c);
            var sc = Capture(c);
            Assert.AreEqual("F1-N2", sc.ReachedNodeId);
            Assert.AreEqual(1, sc.ReachedFloor);
            Assert.AreEqual(2, sc.ReachedNode);
            Assert.AreEqual(1, sc.CompletedNodeCount, "진입만 한 노드는 완료에 넣지 않는다");

            var d = NewRun("RUN-033B-REACH-D");
            RunBattle.Start(d, _data);
            RunFlow.Forfeit(d);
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
            RunFlow.Forfeit(run);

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
            RunFlow.Forfeit(run);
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
            RunFlow.Forfeit(run);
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
            RunFlow.Forfeit(run);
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
                RunFlow.Forfeit(run);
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
