using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-003 Action Queue 실행 기반 검증 (`RD-01` §3.3·§4.4·§6.1, `RD-05` §10.2·§10.4 `RD05-F07`~`F13`, `T5-57`/`T5-75` 큐 실행 책임 범위).
    /// DUP-04 준수: 적 대기열·예약 충원 정착(`IMP-015`), TriggerBus/한도 확장(`IMP-004`), 실행 예산 1000/깊이 33 비상 중단(`IMP-005`), 비상 정리/체크포인트(`IMP-006`)는 범위 외다.
    /// </summary>
    [Category("Stage1")]
    public class ActionQueueExecutionTests
    {
        private sealed class ProbeAction : BattleAction
        {
            private readonly string _name;
            private readonly BattleActionType _type;
            private readonly List<string> _log;
            public Action<BattleContext> OnExecute;

            public ProbeAction(string name, List<string> log, BattleActionType type = BattleActionType.Trigger)
            {
                _name = name;
                _log = log;
                _type = type;
            }

            public override BattleActionType Type => _type;

            public override void Execute(BattleContext context)
            {
                _log.Add(_name);
                OnExecute?.Invoke(context);
            }

            public override string ToString() => _name;
        }

        private static BattleContext StartRealBattle(string runId, long seed, IBattleEventSink sink)
        {
            var run = RunFlow.NewRun(runId, seed, "NEC", 80, StageOneBattleSim.NecStartDeck,
                new[] { "REL_BLOOD_CHALICE" }, tutorialEnabled: false, mode: RunMode.FiveFloors);
            var ctx = RunBattle.Start(run, StageOneBattleSim.Loaded());
            ctx.DataVersion = "RD18-V1.0";
            ctx.EventSink = sink;
            ctx.StartPlayerTurn();
            return ctx;
        }

        [Test]
        public void TailFlushTrigger_EnqueuesDerivedMain_ReprocessesUntilAllQueuesDrained()
        {
            var ctx = new BattleContext(11);
            var log = new List<string>();

            var mDerived2 = new ProbeAction("M_derived2", log);
            var tAfter = new ProbeAction("T_after", log) { OnExecute = c => c.Queue.EnqueueMain(mDerived2) };
            var d1 = new ProbeAction("D1", log, BattleActionType.Death);
            var mDerived = new ProbeAction("M_derived", log)
            {
                OnExecute = c =>
                {
                    c.Queue.EnqueueTrigger(tAfter);
                    c.Queue.EnqueueDeath(d1);
                }
            };
            var tTail = new ProbeAction("T_tail", log) { OnExecute = c => c.Queue.EnqueueMain(mDerived) };

            // Main 액션 없이 Trigger만 들어온 꼬리 Flush에서 파생 Main이 생성된다 (FIX-02, RD05-F07·F10)
            ctx.Queue.EnqueueTrigger(tTail);
            ctx.Queue.Process();

            CollectionAssert.AreEqual(new[] { "T_tail", "M_derived", "D1", "T_after", "M_derived2" }, log);
            Assert.AreEqual(0, ctx.Queue.MainCount);
            Assert.AreEqual(0, ctx.Queue.DeathCount);
            Assert.AreEqual(0, ctx.Queue.TriggerCount);
        }

        [Test]
        public void TailFlushDeath_EnqueuesDeathTriggerAndDerivedMain_ProcessesAllInContractOrder()
        {
            var ctx = new BattleContext(12);
            var log = new List<string>();

            var d4 = new ProbeAction("D4", log, BattleActionType.Death);
            var t3 = new ProbeAction("T3", log);
            var m1 = new ProbeAction("M1", log)
            {
                OnExecute = c =>
                {
                    c.Queue.EnqueueTrigger(t3);
                    c.Queue.EnqueueDeath(d4);
                }
            };
            var d3 = new ProbeAction("D3", log, BattleActionType.Death);
            var t1 = new ProbeAction("T1", log) { OnExecute = c => c.Queue.EnqueueDeath(d3) };
            var t2 = new ProbeAction("T2", log);
            var d2 = new ProbeAction("D2", log, BattleActionType.Death) { OnExecute = c => c.Queue.EnqueueTrigger(t2) };
            var d1 = new ProbeAction("D1", log, BattleActionType.Death)
            {
                OnExecute = c =>
                {
                    c.Queue.EnqueueDeath(d2);
                    c.Queue.EnqueueTrigger(t1);
                    c.Queue.EnqueueMain(m1);
                }
            };

            ctx.Queue.EnqueueDeath(d1);
            ctx.Queue.Process();

            // 꼬리 FlushDeath(D1→D2) → FlushTrigger(T1→D3→T2) → 재처리 Main(M1→D4→T3)
            CollectionAssert.AreEqual(new[] { "D1", "D2", "T1", "D3", "T2", "M1", "D4", "T3" }, log);
            Assert.AreEqual(0, ctx.Queue.MainCount + ctx.Queue.DeathCount + ctx.Queue.TriggerCount);
        }

        [Test]
        public void MainDeathTrigger_StrictFifoBreadthFirstOrder_AndDerivedMainWaitsForCurrentChain()
        {
            var ctx = new BattleContext(13);
            var log = new List<string>();

            var m2 = new ProbeAction("M2", log);
            var m3 = new ProbeAction("M3", log);
            var t2 = new ProbeAction("T2", log);
            var t3 = new ProbeAction("T3", log);
            var t4 = new ProbeAction("T4", log);
            var t5 = new ProbeAction("T5", log);
            var d2 = new ProbeAction("D2", log, BattleActionType.Death) { OnExecute = c => c.Queue.EnqueueTrigger(t5) };
            var t1 = new ProbeAction("T1", log)
            {
                OnExecute = c =>
                {
                    c.Queue.EnqueueDeath(d2);
                    c.Queue.EnqueueTrigger(t4);
                    c.Queue.EnqueueMain(m3);
                }
            };
            var d1 = new ProbeAction("D1", log, BattleActionType.Death) { OnExecute = c => c.Queue.EnqueueTrigger(t3) };
            var m1 = new ProbeAction("M1", log)
            {
                OnExecute = c =>
                {
                    c.Queue.EnqueueTrigger(t1);
                    c.Queue.EnqueueTrigger(t2);
                    c.Queue.EnqueueDeath(d1);
                }
            };

            ctx.Queue.EnqueueMain(m1);
            ctx.Queue.EnqueueMain(m2);
            ctx.Queue.Process();

            // RD05-F07·F09·F10: M1 → D1 → T1 → D2 → T2 → T3 → T4 → T5 → M2 → M3
            CollectionAssert.AreEqual(new[] { "M1", "D1", "T1", "D2", "T2", "T3", "T4", "T5", "M2", "M3" }, log);
            Assert.AreEqual(0, ctx.Queue.MainCount + ctx.Queue.DeathCount + ctx.Queue.TriggerCount);
        }

        [Test]
        public void DerivedMainFromTriggerAndTailFlush_PreservesJuCauseRootChainAndCompletesBeforeSettle()
        {
            var sink = new RecordingBattleEventSink();
            var ctx = StartRealBattle("RUN-IMP003-JU", 7777L, sink);

            var card = new RuntimeCard(ctx.Player.Deck.NextInstanceId(), "NEC_MON_001", 1);
            ctx.Player.Deck.AddToHand(card);
            ctx.Player.Deck.MoveAfterUse(card, isMonster: true);
            var ally = new RuntimeMonster("A1", "NEC_MON_001", 10, 5, 0, card);
            ctx.Field.TrySummonAlly(ally, SlotPosition.Front, ctx);
            ctx.Queue.Process();

            // 적 2체 준비: enemy0 사망 트리거가 enemy1을 공격하는 파생 Main을 등록한다
            var enemy0 = ctx.Enemies[0];
            enemy0.CurrentHP = 5;
            var enemy1 = new RuntimeEnemy("E_SECOND", "ENM_SLIME", 4, 2, 0, false);
            ctx.Field.PlaceEnemy(enemy1, null, ctx);

            ctx.Triggers.UnitDied += (c, dead, isSac) =>
            {
                if (dead == enemy0)
                {
                    c.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "SpawnDerivedMain", x =>
                    {
                        x.Queue.EnqueueMain(new DamageAction
                        {
                            Source = ally,
                            Target = enemy1,
                            BaseDamage = 10
                        });
                    }));
                }
            };

            var ju1 = ctx.ExecuteJudgment(
                new JudgmentInputRecord("PrimaryAttack", ally.EntityId, enemy0.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction
                {
                    Source = ally,
                    Target = enemy0,
                    BaseDamage = 10,
                    IsAttack = true
                }));

            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(ju1).IsValid);
            Assert.IsTrue(enemy0.IsDead);
            Assert.IsTrue(enemy1.IsDead, "트리거가 생성한 파생 Main 피해가 같은 JU 안에서 실행되어야 한다");
            Assert.AreEqual(0, ctx.Queue.MainCount + ctx.Queue.DeathCount + ctx.Queue.TriggerCount);

            var primaryDmg = ju1.Events.First(e => e.Kind == BattleEventKind.DamageApplied && e.TargetEntityId == enemy0.EntityId);
            var death0 = ju1.Events.Single(e => e.Kind == BattleEventKind.UnitDied && e.TargetEntityId == enemy0.EntityId);
            var triggerEv = ju1.Events.Single(e => e.Kind == BattleEventKind.ActionExecuted && e.DetailCode == "SpawnDerivedMain");
            var derivedDmg = ju1.Events.Single(e => e.Kind == BattleEventKind.DamageApplied && e.TargetEntityId == enemy1.EntityId);
            var death1 = ju1.Events.Single(e => e.Kind == BattleEventKind.UnitDied && e.TargetEntityId == enemy1.EntityId);

            Assert.AreEqual(BattleEventStage.Primary, primaryDmg.Stage);
            Assert.AreEqual(primaryDmg.Sequence, primaryDmg.RootSequence);
            Assert.AreEqual(primaryDmg.Sequence, death0.CauseSequence);
            Assert.AreEqual(death0.Sequence, triggerEv.CauseSequence);
            Assert.AreEqual(BattleEventStage.Derived, derivedDmg.Stage, "트리거에서 등록된 파생 Main은 Derived 단계여야 한다");
            Assert.AreEqual(triggerEv.Sequence, derivedDmg.CauseSequence, "파생 Main의 원인은 등록 트리거 사건이어야 한다");
            Assert.AreEqual(primaryDmg.Sequence, derivedDmg.RootSequence, "파생 Main의 근원은 최초 1차 행동 사건이어야 한다");
            Assert.AreEqual(derivedDmg.Sequence, death1.CauseSequence);
            Assert.AreEqual(primaryDmg.Sequence, death1.RootSequence);

            // 시나리오 B: Main 없는 꼬리 Trigger JU에서 파생 Main을 생성해도 같은 JU 정착 전에 완료된다
            bool tailDerivedExecuted = false;
            var ju2 = ctx.ExecuteJudgment(
                new JudgmentInputRecord("TailOnlyTrigger"),
                c => c.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "TailRootTrigger", x =>
                {
                    x.Queue.EnqueueMain(new EffectAction(BattleActionType.GainCrystal, "TailDerivedMain", y =>
                    {
                        tailDerivedExecuted = true;
                        y.Player.CurrentCrystal += 1;
                    }));
                })));

            Assert.IsTrue(tailDerivedExecuted, "꼬리 Flush에서 생긴 파생 Main이 정착 전에 실행되어야 한다");
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(ju2).IsValid);
            var tailRoot = ju2.Events.Single(e => e.DetailCode == "TailRootTrigger");
            var tailDerived = ju2.Events.Single(e => e.DetailCode == "TailDerivedMain");
            Assert.AreEqual(BattleEventStage.Derived, tailDerived.Stage);
            Assert.AreEqual(tailRoot.Sequence, tailDerived.CauseSequence);
            Assert.AreEqual(tailRoot.Sequence, tailDerived.RootSequence);
        }

        [Test]
        public void T5_57_QueueContract_DerivedMainAndItsChainCompleteBeforePostDrainSettlement()
        {
            // T5-57 (CANDIDATE, DUP-04 경계):
            // IMP-003은 "효과가 파생 Main을 만들었을 때 파생 Main과 그 연쇄가 끝나기 전에는 큐 3종 소진 후 단계로 넘어가지 않는다"는
            // Action Queue 실행 순서 계약(RD05-F11)만 검증한다. 실제 적 예약 칸·충원 정착은 후속 IMP-015 범위다.
            var ctx = new BattleContext(57);
            var log = new List<string>();

            var d2 = new ProbeAction("D2", log, BattleActionType.Death);
            var t2 = new ProbeAction("T2", log);
            var mDerived = new ProbeAction("M_derived", log)
            {
                OnExecute = c =>
                {
                    c.Queue.EnqueueTrigger(t2);
                    c.Queue.EnqueueDeath(d2);
                }
            };
            var t1 = new ProbeAction("T1_spawnDerivedMain", log) { OnExecute = c => c.Queue.EnqueueMain(mDerived) };
            var d1 = new ProbeAction("D1", log, BattleActionType.Death) { OnExecute = c => c.Queue.EnqueueTrigger(t1) };
            var m1 = new ProbeAction("M1", log) { OnExecute = c => c.Queue.EnqueueDeath(d1) };

            int postDrainCalls = 0;
            ctx.Queue.EnqueueMain(m1);
            ctx.Queue.Process(c =>
            {
                postDrainCalls++;
                Assert.IsFalse(c.Queue.HasPendingActions, "후속 소진 단계 진입 시 3개 큐가 모두 비어 있어야 한다");
                Assert.AreEqual(0, c.Queue.PendingCount);
                log.Add($"POST_DRAIN_{postDrainCalls}");

                // 첫 소진 훅에서 후속 등장 트리거가 등록되면 다시 3개 큐가 빌 때까지 재처리된다 (RD05-F11)
                if (postDrainCalls == 1)
                {
                    c.Queue.EnqueueTrigger(new ProbeAction("T_postDrainFollowUp", log));
                }
            });

            CollectionAssert.AreEqual(
                new[] { "M1", "D1", "T1_spawnDerivedMain", "M_derived", "D2", "T2", "POST_DRAIN_1", "T_postDrainFollowUp", "POST_DRAIN_2" },
                log);
            Assert.AreEqual(2, postDrainCalls);
            Assert.IsFalse(ctx.Queue.HasPendingActions);
            Assert.AreEqual(7, ctx.Queue.TotalExecuted);
        }

        [Test]
        public void T5_75_QueueContract_MultiMainInputAndAllChainsCompleteBeforePostDrainSettlement()
        {
            // T5-75 (CANDIDATE, DUP-04 경계):
            // IMP-003은 "한 입력이 Main 3건을 등록했을 때 3건과 그 모든 파생 연쇄가 끝나 큐 3종이 완전히 비기 전에는
            // 후속 소진 단계로 넘어가지 않는다"는 큐 순서 계약(RD05-F13)만 검증한다.
            // 적 대기열 대상 후보·예약 칸 소환 차단·대상 재선택 규칙은 후속 IMP-015·IMP-022 범위다.
            var ctx = new BattleContext(75);
            var log = new List<string>();

            var m4Derived = new ProbeAction("M4_derivedFromM1", log);
            var t1 = new ProbeAction("T1", log) { OnExecute = c => c.Queue.EnqueueMain(m4Derived) };
            var d1 = new ProbeAction("D1", log, BattleActionType.Death) { OnExecute = c => c.Queue.EnqueueTrigger(t1) };
            var m1 = new ProbeAction("M1_hit1", log) { OnExecute = c => c.Queue.EnqueueDeath(d1) };

            var t2 = new ProbeAction("T2", log);
            var m2 = new ProbeAction("M2_hit2", log) { OnExecute = c => c.Queue.EnqueueTrigger(t2) };

            var d3 = new ProbeAction("D3", log, BattleActionType.Death);
            var m3 = new ProbeAction("M3_hit3", log) { OnExecute = c => c.Queue.EnqueueDeath(d3) };

            ctx.Queue.EnqueueMain(m1);
            ctx.Queue.EnqueueMain(m2);
            ctx.Queue.EnqueueMain(m3);

            int drainCount = 0;
            ctx.Queue.Process(c =>
            {
                drainCount++;
                Assert.AreEqual(0, c.Queue.PendingCount);
                log.Add("POST_DRAIN");
            });

            CollectionAssert.AreEqual(
                new[] { "M1_hit1", "D1", "T1", "M2_hit2", "T2", "M3_hit3", "D3", "M4_derivedFromM1", "POST_DRAIN" },
                log);
            Assert.AreEqual(1, drainCount);
            Assert.AreEqual(0, ctx.Queue.PendingCount);
        }

        [Test]
        public void DeterministicExecution_IdenticalSeedAndInputOrder_ProducesIdenticalQueueOrderAndJuBatches()
        {
            (List<string> trace, int playerCrystal, int enemy0Hp, int enemy1Hp, long rngCount, RngStreamState rngState, JudgmentEventBatch batch) RunScenario()
            {
                var trace = new List<string>();
                var sink = new RecordingBattleEventSink();
                var ctx = StartRealBattle("RUN-IMP003-DET", 20261206L, sink);

                var card = new RuntimeCard(ctx.Player.Deck.NextInstanceId(), "NEC_MON_001", 1);
                ctx.Player.Deck.AddToHand(card);
                ctx.Player.Deck.MoveAfterUse(card, isMonster: true);
                var ally = new RuntimeMonster("A1", "NEC_MON_001", 10, 5, 0, card);
                ctx.Field.TrySummonAlly(ally, SlotPosition.Front, ctx);
                ctx.Queue.Process();

                var e0 = ctx.Enemies[0];
                e0.CurrentHP = 5;
                var e1 = new RuntimeEnemy("E_DET", "ENM_SLIME", 15, 2, 0, false);
                ctx.Field.PlaceEnemy(e1, null, ctx);

                ctx.Triggers.UnitDied += (c, dead, isSac) =>
                {
                    if (dead == e0)
                    {
                        c.Queue.EnqueueTrigger(new ProbeAction("T_onE0Death", trace)
                        {
                            OnExecute = x =>
                            {
                                x.Queue.EnqueueMain(new DamageAction { Source = ally, Target = e1, BaseDamage = 4 });
                                x.Queue.EnqueueMain(new EffectAction(BattleActionType.Draw, "DrawDerived", y =>
                                {
                                    trace.Add("M_drawDerived");
                                    y.Player.Deck.DiscardHand();
                                    y.Player.Deck.Draw(5);
                                }));
                            }
                        });
                    }
                };

                var batch = ctx.ExecuteJudgment(
                    new JudgmentInputRecord("DeterministicChain", ally.EntityId, e0.EntityId),
                    c =>
                    {
                        c.Queue.EnqueueMain(new DamageAction { Source = ally, Target = e0, BaseDamage = 10, IsAttack = true });
                        c.Queue.EnqueueMain(new ProbeAction("M_secondInput", trace) { OnExecute = x => x.Player.CurrentCrystal += 1 });
                    });

                return (trace, ctx.Player.CurrentCrystal, e0.CurrentHP, e1.CurrentHP, ctx.Random.ConsumedCount, ctx.Random.CaptureState(), batch);
            }

            var run1 = RunScenario();
            var run2 = RunScenario();

            CollectionAssert.AreEqual(new[] { "T_onE0Death", "M_secondInput", "M_drawDerived" }, run1.trace);
            CollectionAssert.AreEqual(run1.trace, run2.trace);
            Assert.AreEqual(run1.playerCrystal, run2.playerCrystal);
            Assert.AreEqual(run1.enemy0Hp, run2.enemy0Hp);
            Assert.AreEqual(run1.enemy1Hp, run2.enemy1Hp);
            Assert.AreEqual(run1.rngCount, run2.rngCount);
            Assert.AreEqual(run1.rngState, run2.rngState);
            Assert.AreEqual(run1.batch, run2.batch);
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(run1.batch).IsValid);
        }

        [Test]
        public void NullActionGuards_DynamicCancellation_IsProcessingAndEmergencyStopPostDrainSkip()
        {
            var ctx = new BattleContext(99);
            Assert.IsFalse(ctx.Queue.IsProcessing);
            Assert.IsFalse(ctx.Queue.HasPendingActions);

            // 1) null 액션은 큐 상태나 TotalEnqueued를 오염시키지 않고 즉시 거부
            Assert.Throws<ArgumentNullException>(() => ctx.Queue.EnqueueMain(null));
            Assert.Throws<ArgumentNullException>(() => ctx.Queue.EnqueueDeath(null));
            Assert.Throws<ArgumentNullException>(() => ctx.Queue.EnqueueTrigger(null));
            Assert.AreEqual(0, ctx.Queue.TotalEnqueued);
            Assert.AreEqual(0, ctx.Queue.PendingCount);

            // 2) 실행 중 선행 액션이 후속 액션을 동적 취소해도 이후 큐는 정상 실행 + IsProcessing 정확히 복원
            var log = new List<string>();
            bool processingInside = false;
            var m2Cancelled = new ProbeAction("M2_cancelled", log);
            var m3Alive = new ProbeAction("M3_alive", log);
            var m1 = new ProbeAction("M1_canceller", log)
            {
                OnExecute = c =>
                {
                    processingInside = c.Queue.IsProcessing;
                    m2Cancelled.Cancel();
                }
            };

            var ju = ctx.ExecuteJudgment(
                new JudgmentInputRecord("DynamicCancelProbe"),
                c =>
                {
                    c.Queue.EnqueueMain(m1);
                    c.Queue.EnqueueMain(m2Cancelled);
                    c.Queue.EnqueueMain(m3Alive);
                });

            Assert.IsTrue(processingInside);
            Assert.IsFalse(ctx.Queue.IsProcessing);
            CollectionAssert.AreEqual(new[] { "M1_canceller", "M3_alive" }, log);
            Assert.AreEqual(2, ctx.Queue.TotalExecuted);
            Assert.IsTrue(ju.Events.Any(e => e.Kind == BattleEventKind.Diagnostic && e.DetailCode == "Cancelled:M2_cancelled"));

            // 3) 실행 중 예외 발생 시에도 IsProcessing이 false로 복원된다
            ctx.Queue.EnqueueMain(new ProbeAction("Thrower", log) { OnExecute = _ => throw new InvalidOperationException("boom") });
            Assert.Throws<InvalidOperationException>(() => ctx.Queue.Process());
            Assert.IsFalse(ctx.Queue.IsProcessing);

            // 4) 비상 중단 시 onQueuesDrained는 호출되지 않고 이후 추가 등록도 무시된다 (RD05-S01·S03)
            var emergencyCtx = new BattleContext(100);
            bool postDrainCalled = false;
            void SelfLoop(BattleContext x) => x.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "Loop", SelfLoop));
            emergencyCtx.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "Loop", SelfLoop));
            emergencyCtx.Queue.Process(_ => postDrainCalled = true);

            Assert.IsTrue(emergencyCtx.Queue.EmergencyStopped);
            Assert.IsFalse(postDrainCalled, "비상 중단 시 후속 소진 단계는 실행되면 안 된다");
            Assert.AreEqual(0, emergencyCtx.Queue.PendingCount);
            int enqueuedAfterEmergency = emergencyCtx.Queue.TotalEnqueued;
            emergencyCtx.Queue.EnqueueMain(new ProbeAction("IgnoredMain", log));
            Assert.IsFalse(emergencyCtx.Queue.EnqueueTrigger(new ProbeAction("IgnoredDeep", log) { TriggerDepth = BattleLimits.MaxTriggerDepth + 5 }));
            // IMP-005 개정 (RD05-B04): 깊이 초과 자체도 비상 중단이다 (이전 기대: 해당 트리거만 버림). 진행 중이던 큐도 함께 정리된다.
            var depthCtx = new BattleContext(101);
            var depthLog = new List<string>();
            depthCtx.Queue.EnqueueMain(new ProbeAction("PendingMain", depthLog));
            Assert.IsFalse(depthCtx.Queue.EnqueueTrigger(new ProbeAction("Deep33", depthLog) { TriggerDepth = BattleLimits.MaxTriggerDepth + 1 }));
            Assert.IsTrue(depthCtx.Queue.EmergencyStopped);
            Assert.AreEqual(0, depthCtx.Queue.PendingCount);
            depthCtx.Queue.Process();
            CollectionAssert.IsEmpty(depthLog, "대기 중이던 Main도 실행되지 않는다");
            Assert.AreEqual(enqueuedAfterEmergency, emergencyCtx.Queue.TotalEnqueued);
            Assert.AreEqual(0, emergencyCtx.Queue.PendingCount);
        }
    }
}
