using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-008 (#139) Core 기반 교차 통합 검증 (INT-008-01 ~ INT-008-06).
    /// 개별 모듈 단위 테스트(IMP-001~007, IMP-071, IMP-072)를 중복하지 않고,
    /// BattleIdRegistry·BattleRandom·QueueProcessor·TriggerBus·JudgmentRecorder·EventSink·BattleChoice·
    /// 비상 중단·기존 제품 호출 경로의 다중 시스템 상호작용과 결정성 계약을 검증한다.
    /// </summary>
    [Category("Stage1")]
    public class CoreFoundationIntegrationTests
    {
        private const string TestDataVersion = "IMP008-V1";

        private sealed class ThrowingEventSink : IBattleEventSink
        {
            public int CallCount { get; private set; }
            public void OnJudgmentSettled(JudgmentEventBatch batch)
            {
                CallCount++;
                throw new InvalidOperationException("simulated sink failure #" + CallCount);
            }
        }

        private sealed class CrossModuleRunReport
        {
            public BattleContext Context;
            public RecordingBattleEventSink Sink;
            public List<string> ExecutionLog;
            public JudgmentEventBatch Ju1Batch;
            public JudgmentEventBatch Ju2Batch;
            public BattleChoiceId IssuedChoiceId;
            public JudgmentUnitId ChoiceOpeningJuId;
            public RuntimeMonster AllyA;
            public RuntimeMonster AllyB;
            public RuntimeEnemy EnemyVictim;
            public RuntimeEnemy EnemySurvivor;
            public int InitialSurvivorHp;
            public int ExpectedSurvivorDamage;
        }

        private sealed class EmergencyRunReport
        {
            public RunState Run;
            public BattleContext Context;
            public JudgmentEventBatch Batch;
            public int SinkFailureCallbacks;
            public Exception SinkFailureException;
        }

        private static RunState NewCleanRun(string runId, long seed, bool tutorialEnabled = false, RunMode mode = RunMode.FiveFloors)
        {
            return RunFlow.NewRun(
                runId,
                seed,
                "NEC",
                80,
                BattleScreenSession.NecStartDeck,
                Array.Empty<string>(),
                tutorialEnabled: tutorialEnabled,
                mode: mode);
        }

        private static SlotPosition FindFreeEnemySlot(BattleContext ctx)
        {
            foreach (SlotPosition pos in new[]
            {
                SlotPosition.Front, SlotPosition.Middle, SlotPosition.Back, SlotPosition.Extra1, SlotPosition.Extra2
            })
            {
                if (ctx.Field.At(TeamType.Enemy, pos) == null) return pos;
            }
            throw new InvalidOperationException("no free enemy slot available");
        }

        private static object[] CaptureFullSnapshot(BattleContext ctx, RecordingBattleEventSink sink)
        {
            var deck = ctx.Player.Deck;
            return new object[]
            {
                ctx.State,
                ctx.Outcome,
                ctx.Turn,
                ctx.Player.CurrentHP,
                ctx.Player.CurrentCrystal,
                ctx.PendingDiscards,
                ctx.ActiveChoice != null ? (BattleChoiceId?)ctx.ActiveChoice.Id : null,
                ctx.Random.CaptureState(),
                ctx.Events.NextJuSequence,
                ctx.Events.NextEventSequence,
                ctx.Queue.PendingCount,
                ctx.Queue.TotalExecuted,
                ctx.Queue.EmergencyStopped,
                deck.Hand.Select(c => (c.InstanceId, c.CardId, c.Zone)).ToArray(),
                deck.DrawPile.Select(c => c.InstanceId).ToArray(),
                deck.DiscardPile.Select(c => c.InstanceId).ToArray(),
                deck.OnField.Select(c => c.InstanceId).ToArray(),
                deck.ExhaustPile.Select(c => c.InstanceId).ToArray(),
                ctx.Allies.Select(u => (u.EntityId, u.DataId, u.CurrentHP, u.IsDead, ctx.Field.PositionOf(u))).ToArray(),
                ctx.Enemies.Select(u => (u.EntityId, u.DataId, u.CurrentHP, u.IsDead, ctx.Field.PositionOf(u))).ToArray(),
                ctx.Graveyard.Select(u => (u.EntityId, u.DataId, u.IsDead)).ToArray(),
                sink != null ? sink.SnapshotBatches().ToArray() : Array.Empty<JudgmentEventBatch>()
            };
        }

        /// <summary>
        /// Main <-> Trigger 교대 연쇄로 TriggerDepth를 수동 조작 없이 1 -> 2 -> ... -> 33까지 자연 전파시켜
        /// MaxTriggerIterationsPerFlush(20)보다 먼저 실제 깊이 한도(RD05-B04: depth 33 > 32)에 도달한다.
        /// </summary>
        private static void EnqueueNaturalDepth33Chain(BattleContext ctx)
        {
            Action<BattleContext> mainStep = null;
            Action<BattleContext> triggerStep = null;

            triggerStep = c =>
            {
                // 파생 Main은 현재 TriggerDepth를 계승한다 (RD05-F12).
                c.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "DepthStepMain", mainStep));
            };

            mainStep = c =>
            {
                // Main에서 등록한 Trigger는 CurrentTriggerDepth + 1을 받아 깊이 33에서 비상 중단된다.
                c.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "DepthStepTrigger", triggerStep));
            };

            ctx.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "DepthStepTrigger", triggerStep));
        }

        /// <summary>
        /// INT-008-01 / INT-008-02 공통 교차 시나리오 실행기.
        /// RunFlow/RunBattle(BattleIdRegistry) -> QueryPreselection/SubmitPreselection(JU-1) ->
        /// DamageAction/DeathAction -> TriggerBus 결정적 순서(Death -> Other[allyA] -> Other[allyB]) +
        /// 깊이 전파(depth 1 -> 2) + 파생 Main + RNG -> AwaitChoice -> QueryChoice + 무효 입력 ->
        /// SubmitChoice(JU-2) -> AllyAttacked TriggerBus + 파생 Main -> 정상 정착.
        /// </summary>
        private static CrossModuleRunReport RunNormalCrossModuleScenario(string runId, long runSeed)
        {
            var data = StageOneBattleSim.Loaded();
            var run = NewCleanRun(runId, runSeed);
            var ctx = RunBattle.Start(run, data);
            ctx.DataVersion = TestDataVersion;
            var sink = new RecordingBattleEventSink();
            ctx.EventSink = sink;
            ctx.State = BattleState.PlayerPhase;
            ctx.Player.CurrentCrystal = 5;

            var allyA = new RuntimeMonster("ALLY_A", "NEC_MON_001", 12, 3, 0, null);
            var allyB = new RuntimeMonster("ALLY_B", "NEC_MON_002", 14, 2, 0, null);
            Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(allyA, SlotPosition.Front, ctx));
            Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(allyB, SlotPosition.Middle, ctx));
            ctx.Queue.Process();

            var enemyVictim = new RuntimeEnemy("EN_VICTIM", "EN_TEST_V", 4, 2, 0, isBoss: false);
            var enemySurvivor = new RuntimeEnemy("EN_SURVIVOR", "EN_TEST_S", 40, 2, 0, isBoss: false);
            Assert.IsTrue(ctx.Field.PlaceEnemy(enemyVictim, FindFreeEnemySlot(ctx), ctx));
            Assert.IsTrue(ctx.Field.PlaceEnemy(enemySurvivor, FindFreeEnemySlot(ctx), ctx));
            int initialSurvivorHp = enemySurvivor.CurrentHP;

            Assert.IsTrue(allyA.EntityId.HasValue);
            Assert.IsTrue(allyB.EntityId.HasValue);
            Assert.IsTrue(enemyVictim.EntityId.HasValue);
            Assert.IsTrue(enemySurvivor.EntityId.HasValue);
            Assert.Less(allyA.EntityId.Value.Sequence, allyB.EntityId.Value.Sequence);

            var log = new List<string>();
            int expectedSurvivorDamage = 0;

            // 의도적 역순 등록(Other[allyB] -> Other[allyA] -> Death[victim])으로
            // 등록 순서가 아닌 공식 결정적 순서(Death -> Other[EntityId 오름차순]) 적용을 검증한다.
            ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, allyB, (c, info) =>
            {
                if (!ReferenceEquals(info.Subject, enemyVictim)) return null;
                return new EffectAction(BattleActionType.Trigger, "OtherAllyB", x =>
                {
                    int roll = x.Random.Next(1, 4);
                    log.Add($"OtherAllyB:d={x.Queue.CurrentTriggerDepth}:r={roll}");
                    x.Queue.EnqueueMain(new EffectAction(BattleActionType.Damage, "DerivedMainFromB", m =>
                    {
                        log.Add($"DerivedMainFromB:d={m.Queue.CurrentTriggerDepth}:dmg={roll}");
                        expectedSurvivorDamage += roll;
                        m.Queue.EnqueueMain(new DamageAction
                        {
                            Source = allyB,
                            Target = enemySurvivor,
                            BaseDamage = roll,
                            IgnoreDefense = true
                        });
                    }));
                });
            });

            ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, allyA, (c, info) =>
            {
                if (!ReferenceEquals(info.Subject, enemyVictim)) return null;
                return new EffectAction(BattleActionType.Trigger, "OtherAllyA", x =>
                {
                    int roll = x.Random.Next(2, 5);
                    log.Add($"OtherAllyA:d={x.Queue.CurrentTriggerDepth}:r={roll}");
                    x.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "ChainDepth2FromA", t =>
                    {
                        log.Add($"ChainDepth2FromA:d={t.Queue.CurrentTriggerDepth}");
                        expectedSurvivorDamage += 1;
                        t.Queue.EnqueueMain(new DamageAction
                        {
                            Source = allyA,
                            Target = enemySurvivor,
                            BaseDamage = 1,
                            IgnoreDefense = true
                        });
                    }));
                });
            });

            ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Death, enemyVictim, (c, info) =>
            {
                return new EffectAction(BattleActionType.Trigger, "DeathVictim", x =>
                {
                    log.Add($"DeathVictim:d={x.Queue.CurrentTriggerDepth}");
                    expectedSurvivorDamage += 1;
                    x.Queue.EnqueueMain(new DamageAction
                    {
                        Source = allyA,
                        Target = enemySurvivor,
                        BaseDamage = 1,
                        IgnoreDefense = true
                    });
                });
            });

            // JU-2에서 아군 공격(IsAttack=true)으로 발동하는 후속 TriggerBus + 파생 Main
            ctx.Triggers.Register(TriggerEventKind.AllyAttacked, TriggerEffectClass.Other, allyB, (c, info) =>
            {
                if (!ReferenceEquals(info.Subject, enemySurvivor)) return null;
                return new EffectAction(BattleActionType.Trigger, "Ju2FollowupTrigger", x =>
                {
                    int bonus = x.Random.Next(1, 3);
                    log.Add($"Ju2FollowupTrigger:d={x.Queue.CurrentTriggerDepth}:b={bonus}");
                    expectedSurvivorDamage += bonus;
                    x.Queue.EnqueueMain(new DamageAction
                    {
                        Source = allyB,
                        Target = enemySurvivor,
                        BaseDamage = bonus,
                        IgnoreDefense = true
                    });
                });
            });

            // 1) 사전 선택 조회 및 무효 입력: 상태·RNG·JU·사건 불변
            var snapBeforePreselect = CaptureFullSnapshot(ctx, sink);
            var validTargets = ctx.QueryPreselection(ctx.Enemies, e => !e.IsDead && e.CurrentHP <= 5);
            CollectionAssert.AreEqual(new[] { enemyVictim }, validTargets);

            var invalidPre = ctx.SubmitPreselection(
                new JudgmentInputRecord("PreselectStrike", allyA.EntityId, enemySurvivor.EntityId),
                enemySurvivor,
                e => !e.IsDead && e.CurrentHP <= 5,
                (_, __) => Assert.Fail("무효 사전 선택은 실행되면 안 된다"));
            Assert.AreEqual(ChoiceSubmissionStatus.InvalidSelection, invalidPre.Status);
            CollectionAssert.AreEqual(snapBeforePreselect, CaptureFullSnapshot(ctx, sink));

            // 2) 유효 사전 선택 제출 -> JU-1 실행 및 AwaitChoice 정착
            var ju1Submit = ctx.SubmitPreselection(
                new JudgmentInputRecord("PreselectStrike", allyA.EntityId, enemyVictim.EntityId),
                enemyVictim,
                e => !e.IsDead && e.CurrentHP <= 5,
                (context, target) =>
                {
                    context.Player.CurrentCrystal -= 2;
                    log.Add("Ju1Execute:cost=2");
                    context.Queue.EnqueueMain(new DamageAction
                    {
                        Source = allyA,
                        Target = target,
                        BaseDamage = 4,
                        IgnoreDefense = true
                    });
                    Assert.IsTrue(context.RequestChoice<int>(
                        opt => opt == 10 || opt == 20,
                        (next, chosen) =>
                        {
                            int rngBonus = next.Random.Next(1, 4);
                            int dmg = (chosen / 10) + rngBonus;
                            log.Add($"Ju2Continue:choice={chosen}:r={rngBonus}:dmg={dmg}");
                            expectedSurvivorDamage += dmg;
                            next.Queue.EnqueueMain(new DamageAction
                            {
                                Source = allyA,
                                Target = enemySurvivor,
                                BaseDamage = dmg,
                                IgnoreDefense = true,
                                IsAttack = true
                            });
                        }));
                });

            Assert.AreEqual(ChoiceSubmissionStatus.Accepted, ju1Submit.Status);
            Assert.IsNotNull(ju1Submit.Batch);
            Assert.AreEqual(JudgmentResultCode.AwaitChoice, ju1Submit.Batch.ResultCode);
            Assert.IsNotNull(ctx.ActiveChoice);

            var choiceId = ctx.ActiveChoice.Id;
            var openingJuId = ctx.ActiveChoice.OpeningJudgment;

            // 3) 중간 선택 대기 중 후보 조회 및 무효 입력: 상태·RNG·JU·사건 불변
            var snapAwaiting = CaptureFullSnapshot(ctx, sink);
            CollectionAssert.AreEqual(new[] { 10, 20 }, ctx.QueryChoice(choiceId, new[] { 5, 10, 20, 99 }));
            var invalidChoice = ctx.SubmitChoice(choiceId, 99);
            Assert.AreEqual(ChoiceSubmissionStatus.InvalidSelection, invalidChoice.Status);
            CollectionAssert.AreEqual(snapAwaiting, CaptureFullSnapshot(ctx, sink));

            // 4) 유효 중간 선택 제출 -> JU-2 실행 및 정상 정착
            var ju2Submit = ctx.SubmitChoice(choiceId, 20);
            Assert.AreEqual(ChoiceSubmissionStatus.Accepted, ju2Submit.Status);
            Assert.IsNotNull(ju2Submit.Batch);

            return new CrossModuleRunReport
            {
                Context = ctx,
                Sink = sink,
                ExecutionLog = log,
                Ju1Batch = ju1Submit.Batch,
                Ju2Batch = ju2Submit.Batch,
                IssuedChoiceId = choiceId,
                ChoiceOpeningJuId = openingJuId,
                AllyA = allyA,
                AllyB = allyB,
                EnemyVictim = enemyVictim,
                EnemySurvivor = enemySurvivor,
                InitialSurvivorHp = initialSurvivorHp,
                ExpectedSurvivorDamage = expectedSurvivorDamage
            };
        }

        private static void AssertEventBatchMatchesByContract(
            JudgmentEventBatch expected,
            JudgmentEventBatch actual,
            BattleSessionId expectedSession,
            BattleSessionId actualSession)
        {
            Assert.AreEqual(expectedSession, expected.SessionId);
            Assert.AreEqual(actualSession, actual.SessionId);
            Assert.AreEqual(expected.BattleSeed, actual.BattleSeed);
            Assert.AreEqual(expected.JuId.Sequence, actual.JuId.Sequence);
            Assert.AreEqual(expectedSession, expected.JuId.SessionId);
            Assert.AreEqual(actualSession, actual.JuId.SessionId);
            Assert.AreEqual(expected.Input.ActionKind, actual.Input.ActionKind);
            Assert.AreEqual(expected.Input.ActorEntityId?.Sequence, actual.Input.ActorEntityId?.Sequence);
            Assert.AreEqual(expected.Input.TargetEntityId?.Sequence, actual.Input.TargetEntityId?.Sequence);
            Assert.AreEqual(expected.Input.CardInstanceId, actual.Input.CardInstanceId);
            Assert.AreEqual(expected.DataVersion, actual.DataVersion);
            Assert.AreEqual(expected.RngConsumedStart, actual.RngConsumedStart);
            Assert.AreEqual(expected.RngConsumedEnd, actual.RngConsumedEnd);
            Assert.AreEqual(expected.ResultCode, actual.ResultCode);
            Assert.AreEqual(expected.Events.Count, actual.Events.Count);

            for (int i = 0; i < expected.Events.Count; i++)
            {
                var a = expected.Events[i];
                var b = actual.Events[i];
                Assert.AreEqual(expectedSession, a.SessionId);
                Assert.AreEqual(actualSession, b.SessionId);
                Assert.AreEqual(expected.JuId, a.JuId);
                Assert.AreEqual(actual.JuId, b.JuId);
                Assert.AreEqual(a.Sequence, b.Sequence);
                Assert.AreEqual(a.CauseSequence, b.CauseSequence);
                Assert.AreEqual(a.RootSequence, b.RootSequence);
                Assert.AreEqual(a.Stage, b.Stage);
                Assert.AreEqual(a.Kind, b.Kind);
                Assert.AreEqual(a.Source, b.Source);
                Assert.AreEqual(a.ActorEntityId?.Sequence, b.ActorEntityId?.Sequence);
                Assert.AreEqual(a.TargetEntityId?.Sequence, b.TargetEntityId?.Sequence);
                Assert.AreEqual(a.CardInstanceId, b.CardInstanceId);
                Assert.AreEqual(a.DeltaValue, b.DeltaValue);
                Assert.AreEqual(a.AfterValue, b.AfterValue);
                Assert.AreEqual(a.DetailCode, b.DetailCode);
                Assert.AreEqual(a.IntentId, b.IntentId);
                Assert.AreEqual(a.ResolutionReason, b.ResolutionReason);
            }
        }

        private static EmergencyRunReport RunJu1EmergencyScenario(
            string runId,
            long seed,
            string limitMode,
            IBattleEventSink sink,
            bool triggerVictoryBeforeEmergency)
        {
            var data = StageOneBattleSim.Loaded();
            var run = NewCleanRun(runId, seed);
            var ctx = RunBattle.Start(run, data);
            ctx.DataVersion = TestDataVersion;
            ctx.EventSink = sink;
            ctx.State = BattleState.PlayerPhase;
            ctx.Player.CurrentCrystal = 5;

            int failureCallbacks = 0;
            Exception failureException = null;
            ctx.Events.SinkDeliveryFailed += (_, ex) =>
            {
                failureCallbacks++;
                failureException = ex;
            };

            var ally = new RuntimeMonster("ALLY_E", "NEC_MON_001", 12, 3, 0, null);
            Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(ally, SlotPosition.Front, ctx));
            ctx.Queue.Process();

            // 승리 조건 동시 충족 테스트를 위해 마지막 1체만 남기거나(depth33), 일반 적을 대상으로 한다.
            var targetEnemy = ctx.Enemies[0];
            if (triggerVictoryBeforeEmergency)
            {
                // 나머지 기존 적은 미리 제거하고 targetEnemy 1체만 남겨 JU-1에서 처치 시 승리 조건이 충족되게 한다.
                for (int i = ctx.Enemies.Count - 1; i >= 1; i--)
                {
                    var extra = ctx.Enemies[i];
                    ctx.Queue.EnqueueMain(new DamageAction
                    {
                        Source = ally,
                        Target = extra,
                        BaseDamage = extra.CurrentHP + 10,
                        IgnoreDefense = true
                    });
                }
                ctx.Queue.Process();
                Assert.AreEqual(1, ctx.LivingEnemyCount);
            }

            if (limitMode == "depth33")
            {
                ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, ally, (c, info) =>
                {
                    if (!ReferenceEquals(info.Subject, targetEnemy)) return null;
                    return new EffectAction(BattleActionType.Trigger, "StartDepth33", x =>
                    {
                        x.Random.Next(1, 5);
                        EnqueueNaturalDepth33Chain(x);
                    });
                });
            }
            else if (limitMode == "flush20")
            {
                ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, ally, (c, info) =>
                {
                    if (!ReferenceEquals(info.Subject, targetEnemy)) return null;
                    Action<BattleContext> loop = null;
                    loop = x => x.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "FlushLoop", loop));
                    return new EffectAction(BattleActionType.Trigger, "FlushLoopStart", loop);
                });
            }

            var submit = ctx.SubmitPreselection(
                new JudgmentInputRecord("Ju1Emergency_" + limitMode, ally.EntityId, targetEnemy.EntityId),
                targetEnemy,
                e => !e.IsDead,
                (context, enemy) =>
                {
                    context.Player.CurrentCrystal -= 2;
                    Assert.IsTrue(context.RequestChoice<int>(_ => true, (_, __) => Assert.Fail("비상 중단된 JU-1의 선택 연속 실행 금지")));

                    if (limitMode == "depth33" || limitMode == "flush20")
                    {
                        context.Queue.EnqueueMain(new DamageAction
                        {
                            Source = ally,
                            Target = enemy,
                            BaseDamage = enemy.CurrentHP + 10,
                            IgnoreDefense = true
                        });
                    }
                    else if (limitMode == "execute1000")
                    {
                        int count = 0;
                        Action<BattleContext> repeat = null;
                        repeat = x =>
                        {
                            count++;
                            if (count <= BattleLimits.MaxExecutePerProcess + 5)
                                x.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "BudgetStep", repeat));
                        };
                        context.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "BudgetStep", repeat));
                    }
                    else if (limitMode == "queue500")
                    {
                        context.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "QueueFlood", x =>
                        {
                            for (int i = 0; i <= BattleLimits.MaxQueueCount; i++)
                                x.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "FloodItem", _ => { }));
                        }));
                    }
                    else
                    {
                        throw new ArgumentException("unknown limitMode: " + limitMode);
                    }
                });

            Assert.AreEqual(ChoiceSubmissionStatus.Accepted, submit.Status);
            return new EmergencyRunReport
            {
                Run = run,
                Context = ctx,
                Batch = submit.Batch,
                SinkFailureCallbacks = failureCallbacks,
                SinkFailureException = failureException
            };
        }

        // =========================================================================
        // INT-008-01: 정상 다중 시스템 연쇄
        // =========================================================================
        [Test]
        public void INT_008_01_NormalCrossModuleChain_IdsPreselectionQueueTriggerRngChoiceAndJu2()
        {
            var r = RunNormalCrossModuleScenario("INT008-01", 20260401L);
            var ctx = r.Context;

            // JU-1 / JU-2 정착 결과 및 선택 요청 수명
            Assert.AreEqual(1, r.Ju1Batch.JuId.Sequence);
            Assert.AreEqual(JudgmentResultCode.AwaitChoice, r.Ju1Batch.ResultCode);
            Assert.AreEqual(r.Ju1Batch.JuId, r.ChoiceOpeningJuId);
            Assert.AreEqual(1, r.IssuedChoiceId.Sequence);
            Assert.AreEqual(ctx.SessionId, r.IssuedChoiceId.SessionId);

            Assert.AreEqual(2, r.Ju2Batch.JuId.Sequence);
            Assert.AreEqual(JudgmentResultCode.Ok, r.Ju2Batch.ResultCode);
            Assert.IsNull(ctx.ActiveChoice);
            Assert.AreEqual(0, ctx.Queue.PendingCount);
            Assert.IsFalse(ctx.Queue.EmergencyStopped);
            Assert.AreEqual(BattleOutcome.None, ctx.Outcome);
            Assert.AreEqual(3, ctx.Player.CurrentCrystal);

            // 사망 개체 폐기 및 생존 개체 피해 합산 검산
            Assert.IsTrue(r.EnemyVictim.IsDead);
            var retiredCheck = ctx.Ids.ValidateEntityReference(r.EnemyVictim.EntityId.Value);
            Assert.IsFalse(retiredCheck.IsValid);
            Assert.AreEqual(IdValidationError.RetiredOrRemoved, retiredCheck.Error);
            Assert.IsTrue(ctx.Ids.ValidateEntityReference(r.EnemySurvivor.EntityId.Value, requireTargetable: true).IsValid);
            Assert.AreEqual(r.InitialSurvivorHp - r.ExpectedSurvivorDamage, r.EnemySurvivor.CurrentHP);

            // 결정적 실행 순서 및 깊이 전파 검증:
            // Main(Damage) -> Death -> Trigger FIFO[DeathVictim(d=1), OtherAllyA(d=1), OtherAllyB(d=1), ChainDepth2FromA(d=2)]
            // -> DerivedMainFromB(d=1) -> JU-2 Continue -> AllyAttacked Ju2FollowupTrigger(d=1)
            Assert.AreEqual(8, r.ExecutionLog.Count);
            Assert.AreEqual("Ju1Execute:cost=2", r.ExecutionLog[0]);
            Assert.AreEqual("DeathVictim:d=1", r.ExecutionLog[1]);
            StringAssert.StartsWith("OtherAllyA:d=1:r=", r.ExecutionLog[2]);
            StringAssert.StartsWith("OtherAllyB:d=1:r=", r.ExecutionLog[3]);
            Assert.AreEqual("ChainDepth2FromA:d=2", r.ExecutionLog[4]);
            StringAssert.StartsWith("DerivedMainFromB:d=1:dmg=", r.ExecutionLog[5]);
            StringAssert.StartsWith("Ju2Continue:choice=20:r=", r.ExecutionLog[6]);
            StringAssert.StartsWith("Ju2FollowupTrigger:d=1:b=", r.ExecutionLog[7]);

            // 사건 무결성·원인/근원 사슬·단조 순번·RNG 소비 구간 검증
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(r.Ju1Batch).IsValid);
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(r.Ju2Batch).IsValid);
            Assert.AreEqual(
                r.Ju1Batch.Events[r.Ju1Batch.Events.Count - 1].Sequence + 1,
                r.Ju2Batch.Events[0].Sequence,
                "JU-1과 JU-2 사이의 사건 순번은 빈틈없이 단조 증가해야 한다");

            var victimDamageEv = r.Ju1Batch.Events.First(e =>
                e.Kind == BattleEventKind.DamageApplied && e.TargetEntityId.Equals(r.EnemyVictim.EntityId));
            var victimDeathEv = r.Ju1Batch.Events.First(e =>
                e.Kind == BattleEventKind.UnitDied && e.TargetEntityId.Equals(r.EnemyVictim.EntityId));
            Assert.AreEqual(victimDamageEv.Sequence, victimDeathEv.CauseSequence);
            Assert.AreEqual(victimDamageEv.RootSequence, victimDeathEv.RootSequence);

            var triggerEventsInJu1 = r.Ju1Batch.Events.Where(e =>
                e.Kind == BattleEventKind.ActionExecuted &&
                (e.DetailCode == "DeathVictim" || e.DetailCode == "OtherAllyA" || e.DetailCode == "OtherAllyB"
                 || e.DetailCode == "ChainDepth2FromA" || e.DetailCode == "DerivedMainFromB")).ToList();
            Assert.AreEqual(5, triggerEventsInJu1.Count);
            foreach (var tev in triggerEventsInJu1)
            {
                Assert.AreEqual(BattleEventStage.Derived, tev.Stage);
                Assert.IsTrue(tev.CauseSequence.HasValue);
                Assert.AreEqual(victimDamageEv.RootSequence, tev.RootSequence);
            }

            Assert.GreaterOrEqual(r.Ju1Batch.RngConsumedDelta, 2);
            Assert.AreEqual(r.Ju1Batch.RngConsumedEnd, r.Ju2Batch.RngConsumedStart);
            Assert.GreaterOrEqual(r.Ju2Batch.RngConsumedDelta, 2);
            Assert.AreEqual(ctx.Random.ConsumedCount, r.Ju2Batch.RngConsumedEnd);

            // EventSink 전달 및 세션 내 EventRef 검증
            Assert.AreEqual(2, r.Sink.BatchCount);
            Assert.AreEqual(r.Ju1Batch, r.Sink.SnapshotBatches()[0]);
            Assert.AreEqual(r.Ju2Batch, r.Sink.SnapshotBatches()[1]);
            foreach (var ev in r.Sink.SnapshotAllEvents())
                Assert.IsTrue(ctx.Events.ValidateEventRef(ev.EventRef).IsValid);
        }

        // =========================================================================
        // INT-008-02: 결정성 (동일 RunId 완전 일치 + 타 RunId 공식 ID 계약 비교)
        // =========================================================================
        [Test]
        public void INT_008_02_CrossModuleScenario_IsDeterministicAcrossIndependentRuns()
        {
            // A) 동일 RunId·동일 시드 독립 2회 실행: 세션 ID 포함 전체 완전 일치
            var sameA = RunNormalCrossModuleScenario("INT008-DET-SAME", 7777L);
            var sameB = RunNormalCrossModuleScenario("INT008-DET-SAME", 7777L);

            Assert.AreEqual(sameA.Context.SessionId, sameB.Context.SessionId);
            Assert.AreEqual(sameA.IssuedChoiceId, sameB.IssuedChoiceId);
            Assert.AreEqual(sameA.ChoiceOpeningJuId, sameB.ChoiceOpeningJuId);
            Assert.AreEqual(sameA.Context.Random.CaptureState(), sameB.Context.Random.CaptureState());
            CollectionAssert.AreEqual(sameA.ExecutionLog, sameB.ExecutionLog);
            Assert.AreEqual(sameA.Ju1Batch, sameB.Ju1Batch);
            Assert.AreEqual(sameA.Ju2Batch, sameB.Ju2Batch);
            CollectionAssert.AreEqual(
                CaptureFullSnapshot(sameA.Context, sameA.Sink),
                CaptureFullSnapshot(sameB.Context, sameB.Sink));

            // B) 서로 다른 RunId(다른 세션 ID)·동일 시드 독립 2회 실행:
            // 공식 ID 계약(각 세션 소속 검증 + Sequence 및 전 상태 필드)에 따라 누락 없이 비교한다.
            var diffA = RunNormalCrossModuleScenario("INT008-DET-RUN-A", 7777L);
            var diffB = RunNormalCrossModuleScenario("INT008-DET-RUN-B", 7777L);

            Assert.AreNotEqual(diffA.Context.SessionId, diffB.Context.SessionId);
            Assert.AreEqual(diffA.Context.State, diffB.Context.State);
            Assert.AreEqual(diffA.Context.Outcome, diffB.Context.Outcome);
            Assert.AreEqual(diffA.Context.Turn, diffB.Context.Turn);
            Assert.AreEqual(diffA.Context.Player.CurrentHP, diffB.Context.Player.CurrentHP);
            Assert.AreEqual(diffA.Context.Player.CurrentCrystal, diffB.Context.Player.CurrentCrystal);
            Assert.AreEqual(diffA.Context.Random.CaptureState(), diffB.Context.Random.CaptureState());
            Assert.AreEqual(diffA.Context.Queue.PendingCount, diffB.Context.Queue.PendingCount);
            Assert.AreEqual(diffA.Context.Queue.TotalExecuted, diffB.Context.Queue.TotalExecuted);
            Assert.AreEqual(diffA.Context.Queue.EmergencyStopped, diffB.Context.Queue.EmergencyStopped);
            Assert.AreEqual(diffA.Context.Events.NextJuSequence, diffB.Context.Events.NextJuSequence);
            Assert.AreEqual(diffA.Context.Events.NextEventSequence, diffB.Context.Events.NextEventSequence);
            CollectionAssert.AreEqual(diffA.ExecutionLog, diffB.ExecutionLog);

            Assert.AreEqual(diffA.IssuedChoiceId.Sequence, diffB.IssuedChoiceId.Sequence);
            Assert.AreEqual(diffA.Context.SessionId, diffA.IssuedChoiceId.SessionId);
            Assert.AreEqual(diffB.Context.SessionId, diffB.IssuedChoiceId.SessionId);
            Assert.AreEqual(diffA.ChoiceOpeningJuId.Sequence, diffB.ChoiceOpeningJuId.Sequence);

            CollectionAssert.AreEqual(
                diffA.Context.Allies.Select(u => (u.EntityId.Value.Sequence, u.DataId, u.CurrentHP, u.IsDead, diffA.Context.Field.PositionOf(u))).ToArray(),
                diffB.Context.Allies.Select(u => (u.EntityId.Value.Sequence, u.DataId, u.CurrentHP, u.IsDead, diffB.Context.Field.PositionOf(u))).ToArray());
            CollectionAssert.AreEqual(
                diffA.Context.Enemies.Select(u => (u.EntityId.Value.Sequence, u.DataId, u.CurrentHP, u.IsDead, diffA.Context.Field.PositionOf(u))).ToArray(),
                diffB.Context.Enemies.Select(u => (u.EntityId.Value.Sequence, u.DataId, u.CurrentHP, u.IsDead, diffB.Context.Field.PositionOf(u))).ToArray());
            CollectionAssert.AreEqual(
                diffA.Context.Graveyard.Select(u => (u.EntityId.Value.Sequence, u.DataId, u.IsDead)).ToArray(),
                diffB.Context.Graveyard.Select(u => (u.EntityId.Value.Sequence, u.DataId, u.IsDead)).ToArray());

            AssertEventBatchMatchesByContract(diffA.Ju1Batch, diffB.Ju1Batch, diffA.Context.SessionId, diffB.Context.SessionId);
            AssertEventBatchMatchesByContract(diffA.Ju2Batch, diffB.Ju2Batch, diffA.Context.SessionId, diffB.Context.SessionId);
        }

        // =========================================================================
        // INT-008-03: JU-1 오류 및 비상 중단 + EventSink 유무 동일성 및 예외 격리
        // =========================================================================
        [Test]
        public void INT_008_03_Ju1EmergencyStop_OverridesChoiceAndVictory_CoversAllLimitsAndIsolatesSink()
        {
            string dir = Path.Combine(Path.GetTempPath(), "dl-imp008-ju1-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                // 1) 깊이 33 자연 연쇄: 승리 조건 + 중간 선택 예약 동시 상황에서 EmergencyStopped 최우선 + 체크포인트 보호
                var recSink = new RecordingBattleEventSink();
                var depthRep = RunJu1EmergencyScenario("INT008-EM1", 3101L, "depth33", recSink, triggerVictoryBeforeEmergency: true);

                var store = new SaveFileStore(dir, new PhysicalSaveFileSystem());
                var entrySave = RunSave.Capture(depthRep.Run, RunSavePhase.BattleEntry);
                Assert.IsTrue(store.SaveRun(entrySave));
                string runFilePath = Path.Combine(dir, SaveFileStore.RunFileName);
                string checkpointBefore = File.ReadAllText(runFilePath);

                Assert.AreEqual(JudgmentResultCode.EmergencyStopped, depthRep.Batch.ResultCode);
                Assert.AreEqual(BattleOutcome.EmergencyStopped, depthRep.Context.Outcome);
                Assert.AreEqual(BattleState.End, depthRep.Context.State);
                Assert.IsTrue(depthRep.Context.Queue.EmergencyStopped);
                Assert.AreEqual(0, depthRep.Context.Queue.PendingCount);
                Assert.IsNull(depthRep.Context.ActiveChoice, "비상 중단 시 예약된 선택은 AwaitChoice로 발급되면 안 된다");
                Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(depthRep.Batch).IsValid);
                var emEvent = depthRep.Batch.Events.Single(e => e.Kind == BattleEventKind.EmergencyStopped);
                StringAssert.Contains("trigger depth 33 > 32", emEvent.DetailCode);

                // simulation_error 분류 및 정상 정산·체크포인트 덮어쓰기 차단
                Assert.AreEqual("simulation_error", BattleOutcomeClassification.ForSimulation(depthRep.Context.Outcome));
                Assert.IsFalse(BattleOutcomeClassification.AllowsNormalSettlement(depthRep.Context.Outcome));
                Assert.IsFalse(BattleOutcomePersistence.ShouldOverwriteBattleEntryCheckpoint(depthRep.Context.Outcome));

                int hpBeforeFinish = depthRep.Run.CurrentHp;
                var metaBefore = depthRep.Run.MetaProgress.Copy();
                RunBattle.Finish(depthRep.Run, depthRep.Context);
                Assert.AreEqual(RunOutcome.InProgress, depthRep.Run.Outcome);
                Assert.AreEqual(hpBeforeFinish, depthRep.Run.CurrentHp);
                Assert.AreEqual(metaBefore.CardsPlayed, depthRep.Run.MetaProgress.CardsPlayed);
                Assert.AreEqual(checkpointBefore, File.ReadAllText(runFilePath));

                // 후속 Preselection 및 ExecuteJudgment 차단
                var afterPre = depthRep.Context.SubmitPreselection(
                    new JudgmentInputRecord("AfterEmergency"),
                    1,
                    _ => true,
                    (_, __) => Assert.Fail("비상 중단 후 사전 선택 실행 금지"));
                Assert.AreEqual(ChoiceSubmissionStatus.EmergencyStopped, afterPre.Status);

                // IMP-009 FIX-009-02: 이미 비상 중단된 전투에서는 추가 JU 자체를 생성하지 않고 순번·배치를 보존한다.
                bool followUpExecuted = false;
                int juSeqBefore = depthRep.Context.Events.NextJuSequence;
                int evSeqBefore = depthRep.Context.Events.NextEventSequence;
                int sinkCountBefore = recSink.BatchCount;
                Assert.Throws<InvalidOperationException>(() => depthRep.Context.ExecuteJudgment(
                    new JudgmentInputRecord("AfterEmergencyJu"),
                    _ => followUpExecuted = true,
                    JudgmentInputKind.Player));
                Assert.IsFalse(followUpExecuted, "비상 중단 후 후속 JU 본문은 실행되면 안 된다");
                Assert.AreEqual(juSeqBefore, depthRep.Context.Events.NextJuSequence);
                Assert.AreEqual(evSeqBefore, depthRep.Context.Events.NextEventSequence);
                Assert.AreEqual(sinkCountBefore, recSink.BatchCount);

                // 2) 나머지 3종 공식 한도(실행 시도 1,000 / 대기 큐 500 / Flush 20)도 JU-1 선택 예약 중 비상 중단 계약 충족
                var extraLimits = new[]
                {
                    ("execute1000", "execute attempts > 1000"),
                    ("queue500", "queue count > 500"),
                    ("flush20", "trigger iterations > 20")
                };
                foreach (var pair in extraLimits)
                {
                    var rep = RunJu1EmergencyScenario("INT008-LIM-" + pair.Item1, 3102L, pair.Item1, new RecordingBattleEventSink(), triggerVictoryBeforeEmergency: false);
                    Assert.AreEqual(JudgmentResultCode.EmergencyStopped, rep.Batch.ResultCode, pair.Item1);
                    Assert.AreEqual(BattleOutcome.EmergencyStopped, rep.Context.Outcome, pair.Item1);
                    Assert.IsNull(rep.Context.ActiveChoice, pair.Item1);
                    Assert.AreEqual(0, rep.Context.Queue.PendingCount, pair.Item1);
                    Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(rep.Batch).IsValid, pair.Item1);
                    var ev = rep.Batch.Events.Single(e => e.Kind == BattleEventKind.EmergencyStopped);
                    StringAssert.Contains(pair.Item2, ev.DetailCode, pair.Item1);
                }

                // 3) EventSink 유무 동일성(Recording vs Null vs Throwing) 및 예외 격리
                var recRun = RunJu1EmergencyScenario("INT008-SINK", 3109L, "depth33", new RecordingBattleEventSink(), triggerVictoryBeforeEmergency: true);
                var nullRun = RunJu1EmergencyScenario("INT008-SINK", 3109L, "depth33", NullBattleEventSink.Instance, triggerVictoryBeforeEmergency: true);
                var throwingSink = new ThrowingEventSink();
                var throwRun = RunJu1EmergencyScenario("INT008-SINK", 3109L, "depth33", throwingSink, triggerVictoryBeforeEmergency: true);

                Assert.AreEqual(recRun.Batch, nullRun.Batch);
                Assert.AreEqual(recRun.Batch, throwRun.Batch);
                Assert.AreEqual(recRun.Context.Random.CaptureState(), nullRun.Context.Random.CaptureState());
                Assert.AreEqual(recRun.Context.Random.CaptureState(), throwRun.Context.Random.CaptureState());
                Assert.AreEqual(recRun.Context.Outcome, nullRun.Context.Outcome);
                Assert.AreEqual(recRun.Context.Outcome, throwRun.Context.Outcome);
                Assert.AreEqual(recRun.Context.Player.CurrentCrystal, throwRun.Context.Player.CurrentCrystal);
                Assert.AreEqual(recRun.Context.Queue.TotalExecuted, nullRun.Context.Queue.TotalExecuted);
                Assert.AreEqual(recRun.Context.Queue.TotalExecuted, throwRun.Context.Queue.TotalExecuted);

                Assert.AreEqual(1, throwingSink.CallCount);
                Assert.IsInstanceOf<InvalidOperationException>(throwRun.Context.Events.LastSinkException);
                Assert.AreEqual(1, throwRun.SinkFailureCallbacks);
                Assert.AreSame(throwRun.Context.Events.LastSinkException, throwRun.SinkFailureException);
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        // =========================================================================
        // INT-008-04: JU-2 오류 및 비상 중단 (JU-1 정착 결과 보존, 임의 롤백 금지)
        // =========================================================================
        [Test]
        public void INT_008_04_Ju2EmergencyStop_PreservesSettledJu1_BlocksReuseAndSettlement()
        {
            var data = StageOneBattleSim.Loaded();
            var run = NewCleanRun("INT008-04", 4101L);
            var ctx = RunBattle.Start(run, data);
            ctx.DataVersion = TestDataVersion;
            var sink = new RecordingBattleEventSink();
            ctx.EventSink = sink;
            ctx.State = BattleState.PlayerPhase;
            ctx.Player.CurrentCrystal = 5;

            var ally = new RuntimeMonster("ALLY_JU2", "NEC_MON_001", 12, 3, 0, null);
            Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(ally, SlotPosition.Front, ctx));
            ctx.Queue.Process();

            var enemyVictim = new RuntimeEnemy("EN_JU1_V", "EN_TEST_V", 4, 2, 0, isBoss: false);
            var enemyJu2Target = new RuntimeEnemy("EN_JU2_T", "EN_TEST_T", 5, 2, 0, isBoss: false);
            Assert.IsTrue(ctx.Field.PlaceEnemy(enemyVictim, FindFreeEnemySlot(ctx), ctx));
            Assert.IsTrue(ctx.Field.PlaceEnemy(enemyJu2Target, FindFreeEnemySlot(ctx), ctx));

            // JU-2에서 enemyJu2Target 사망 시 TriggerBus flush 한도(20)를 초과하도록 구독
            ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, ally, (c, info) =>
            {
                if (!ReferenceEquals(info.Subject, enemyJu2Target)) return null;
                Action<BattleContext> loop = null;
                loop = x => x.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "Ju2FlushLoop", loop));
                return new EffectAction(BattleActionType.Trigger, "Ju2FlushLoopStart", loop);
            });

            // JU-1 정상 정착 -> AwaitChoice
            var ju1Submit = ctx.SubmitPreselection(
                new JudgmentInputRecord("Ju1Open", ally.EntityId, enemyVictim.EntityId),
                enemyVictim,
                e => !e.IsDead,
                (context, victim) =>
                {
                    context.Player.CurrentCrystal -= 2;
                    context.Random.Next(1, 10);
                    context.Queue.EnqueueMain(new DamageAction
                    {
                        Source = ally,
                        Target = victim,
                        BaseDamage = 4,
                        IgnoreDefense = true
                    });
                    Assert.IsTrue(context.RequestChoice<RuntimeEnemy>(
                        e => !e.IsDead && ReferenceEquals(e, enemyJu2Target),
                        (next, chosenEnemy) =>
                        {
                            next.Random.Next(1, 10);
                            // JU-2에서도 추가 선택을 예약해 비상 중단이 이를 차단하는지 함께 확인
                            Assert.IsTrue(next.RequestChoice<int>(_ => true, (_, __) => Assert.Fail("비상 중단된 JU-2의 후속 선택 실행 금지")));
                            next.Queue.EnqueueMain(new DamageAction
                            {
                                Source = ally,
                                Target = chosenEnemy,
                                BaseDamage = 10,
                                IgnoreDefense = true
                            });
                        }));
                });

            Assert.AreEqual(ChoiceSubmissionStatus.Accepted, ju1Submit.Status);
            Assert.AreEqual(JudgmentResultCode.AwaitChoice, ju1Submit.Batch.ResultCode);
            Assert.AreEqual(3, ctx.Player.CurrentCrystal);
            Assert.IsTrue(enemyVictim.IsDead);
            var choiceId = ctx.ActiveChoice.Id;
            var ju1Batch = ju1Submit.Batch;
            long rngAfterJu1 = ctx.Random.ConsumedCount;

            // JU-2 실행 -> 실제 TriggerBus/Queue flush 한도 비상 중단
            var ju2Submit = ctx.SubmitChoice(choiceId, enemyJu2Target);
            Assert.AreEqual(ChoiceSubmissionStatus.Accepted, ju2Submit.Status);
            Assert.IsNotNull(ju2Submit.Batch);
            Assert.AreEqual(2, ju2Submit.Batch.JuId.Sequence);
            Assert.AreEqual(JudgmentResultCode.EmergencyStopped, ju2Submit.Batch.ResultCode);
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(ju2Submit.Batch).IsValid);
            var emEv = ju2Submit.Batch.Events.Single(e => e.Kind == BattleEventKind.EmergencyStopped);
            StringAssert.Contains("trigger iterations > 20", emEv.DetailCode);

            // 이미 정착한 JU-1 결과 보존(임의 롤백 금지)
            Assert.AreEqual(3, ctx.Player.CurrentCrystal, "JU-1에서 소비한 Crystal은 롤백되면 안 된다");
            Assert.IsTrue(enemyVictim.IsDead, "JU-1에서 사망한 적은 롤백되면 안 된다");
            Assert.AreEqual(2, sink.BatchCount);
            Assert.AreEqual(ju1Batch, sink.SnapshotBatches()[0]);
            Assert.AreEqual(ju2Submit.Batch, sink.SnapshotBatches()[1]);
            Assert.AreEqual(rngAfterJu1, ju2Submit.Batch.RngConsumedStart);
            Assert.Greater(ju2Submit.Batch.RngConsumedEnd, rngAfterJu1);
            Assert.AreEqual(ctx.Random.ConsumedCount, ju2Submit.Batch.RngConsumedEnd);

            // 큐 정리 및 선택 재사용·추가 선택·후속 JU·정상 정산 차단
            Assert.AreEqual(BattleOutcome.EmergencyStopped, ctx.Outcome);
            Assert.IsTrue(ctx.Queue.EmergencyStopped);
            Assert.AreEqual(0, ctx.Queue.PendingCount);
            Assert.IsNull(ctx.ActiveChoice);

            Assert.AreEqual(0, ctx.QueryChoice(choiceId, new[] { enemyJu2Target }).Count);
            Assert.AreEqual(ChoiceSubmissionStatus.EmergencyStopped, ctx.SubmitChoice(choiceId, enemyJu2Target).Status);
            Assert.AreEqual(ChoiceSubmissionStatus.EmergencyStopped,
                ctx.SubmitPreselection(new JudgmentInputRecord("AfterJu2Em"), 1, _ => true, (_, __) => Assert.Fail()).Status);

            // IMP-009 FIX-009-02: 이미 비상 중단된 전투에서는 추가 JU 자체를 생성하지 않고 순번·배치를 보존한다.
            bool ranAfterEm = false;
            int juSeqAfterJu2 = ctx.Events.NextJuSequence;
            int evSeqAfterJu2 = ctx.Events.NextEventSequence;
            Assert.Throws<InvalidOperationException>(() =>
                ctx.ExecuteJudgment(new JudgmentInputRecord("BlockedAfterJu2Em"), _ => ranAfterEm = true, JudgmentInputKind.Player));
            Assert.IsFalse(ranAfterEm);
            Assert.AreEqual(juSeqAfterJu2, ctx.Events.NextJuSequence);
            Assert.AreEqual(evSeqAfterJu2, ctx.Events.NextEventSequence);
            Assert.AreEqual(2, sink.BatchCount);

            Assert.AreEqual("simulation_error", BattleOutcomeClassification.ForSimulation(ctx.Outcome));
            int runHpBefore = run.CurrentHp;
            RunBattle.Finish(run, ctx);
            Assert.AreEqual(RunOutcome.InProgress, run.Outcome);
            Assert.AreEqual(runHpBefore, run.CurrentHp);
        }

        // =========================================================================
        // INT-008-05: 세션 소유권 및 오래된 입력 거부 (상태·RNG·JU·사건 불변)
        // =========================================================================
        [Test]
        public void INT_008_05_CrossSessionOwnershipAndStaleInputs_RejectedWithoutMutation()
        {
            var data = StageOneBattleSim.Loaded();
            var runA = NewCleanRun("INT008-OWN-A", 5101L);
            var runB = NewCleanRun("INT008-OWN-B", 5102L);

            var sessionA1 = RunBattle.Start(runA, data);
            var sessionA2 = RunBattle.Start(runA, data); // 같은 런의 다른 전투 세션
            var sessionB1 = RunBattle.Start(runB, data); // 다른 런의 전투 세션

            var sinkA1 = new RecordingBattleEventSink();
            sessionA1.EventSink = sinkA1;
            sessionA1.State = BattleState.PlayerPhase;
            sessionA2.State = BattleState.PlayerPhase;
            sessionB1.State = BattleState.PlayerPhase;

            var allyA2 = new RuntimeMonster("ALLY_A2", "NEC_MON_001", 10, 2, 0, null);
            var allyB1 = new RuntimeMonster("ALLY_B1", "NEC_MON_001", 10, 2, 0, null);
            Assert.AreEqual(SummonResult.Placed, sessionA2.Field.TrySummonAlly(allyA2, SlotPosition.Front, sessionA2));
            Assert.AreEqual(SummonResult.Placed, sessionB1.Field.TrySummonAlly(allyB1, SlotPosition.Front, sessionB1));
            sessionA2.Queue.Process();
            sessionB1.Queue.Process();

            // 각 세션에 선택 요청 및 사건 생성
            var openA1 = sessionA1.ExecuteJudgment(new JudgmentInputRecord("OpenA1"), c =>
            {
                Assert.IsTrue(c.RequestChoice<int>(
                    v => v == 1,
                    (next, _) => Assert.IsTrue(next.RequestChoice<int>(v2 => v2 == 2, (_, __) => { }))));
            }, JudgmentInputKind.Player);
            var openA2 = sessionA2.ExecuteJudgment(new JudgmentInputRecord("OpenA2"), c =>
            {
                Assert.IsTrue(c.RequestChoice<int>(v => v == 1, (_, __) => { }));
            }, JudgmentInputKind.Player);
            var openB1 = sessionB1.ExecuteJudgment(new JudgmentInputRecord("OpenB1"), c =>
            {
                Assert.IsTrue(c.RequestChoice<int>(v => v == 1, (_, __) => { }));
            }, JudgmentInputKind.Player);

            var choiceA1First = sessionA1.ActiveChoice.Id;
            var choiceA2 = sessionA2.ActiveChoice.Id;
            var choiceB1 = sessionB1.ActiveChoice.Id;
            var evRefA2 = openA2.Events[0].EventRef;
            var evRefB1 = openB1.Events[0].EventRef;

            // 1) 선택 대기 중 타 세션 ID·참조·TriggerBus·무효 입력 전면 거부 및 불변 확인
            var snap1 = CaptureFullSnapshot(sessionA1, sinkA1);

            Assert.AreEqual(IdValidationError.BattleSessionMismatch,
                sessionA1.Ids.ValidateEntityReference(allyA2.EntityId.Value).Error);
            Assert.AreEqual(IdValidationError.RunLifetimeMismatch,
                sessionA1.Ids.ValidateEntityReference(allyB1.EntityId.Value).Error);

            Assert.AreEqual(ChoiceSubmissionStatus.WrongSession, sessionA1.SubmitChoice(choiceA2, 1).Status);
            Assert.AreEqual(ChoiceSubmissionStatus.WrongSession, sessionA1.SubmitChoice(choiceB1, 1).Status);
            Assert.AreEqual(0, sessionA1.QueryChoice(choiceA2, new[] { 1 }).Count);
            Assert.AreEqual(0, sessionA1.QueryChoice(choiceB1, new[] { 1 }).Count);

            Assert.AreEqual(IdValidationError.BattleSessionMismatch, sessionA1.Events.ValidateEventRef(evRefA2).Error);
            Assert.AreEqual(IdValidationError.RunLifetimeMismatch, sessionA1.Events.ValidateEventRef(evRefB1).Error);

            Assert.Throws<InvalidOperationException>(() =>
                sessionA1.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, allyA2, (_, __) => null));
            Assert.Throws<InvalidOperationException>(() =>
                sessionA1.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, allyB1, (_, __) => null));
            Assert.Throws<InvalidOperationException>(() =>
                sessionA1.Triggers.Dispatch(sessionA2, new TriggerEventInfo(TriggerEventKind.UnitDied, allyA2)));

            Assert.AreEqual(ChoiceSubmissionStatus.InvalidSelection, sessionA1.SubmitChoice(choiceA1First, 999).Status);
            Assert.AreEqual(ChoiceSubmissionStatus.UnknownRequest, sessionA1.SubmitChoice(default, 1).Status);

            CollectionAssert.AreEqual(snap1, CaptureFullSnapshot(sessionA1, sinkA1));
            Assert.AreEqual(choiceA1First, sessionA1.ActiveChoice.Id);

            // 2) 첫 선택 제출 -> 두 번째 선택(Sequence=2) 생성 후 이전 요청 ID(오래된 입력) 거부 및 불변
            var step1 = sessionA1.SubmitChoice(choiceA1First, 1);
            Assert.AreEqual(ChoiceSubmissionStatus.Accepted, step1.Status);
            Assert.AreEqual(JudgmentResultCode.AwaitChoice, step1.Batch.ResultCode);
            var choiceA1Second = sessionA1.ActiveChoice.Id;
            Assert.AreEqual(2, choiceA1Second.Sequence);

            var snap2 = CaptureFullSnapshot(sessionA1, sinkA1);
            Assert.AreEqual(ChoiceSubmissionStatus.StaleRequest, sessionA1.SubmitChoice(choiceA1First, 1).Status);
            Assert.AreEqual(ChoiceSubmissionStatus.InvalidSelection, sessionA1.SubmitChoice(choiceA1Second, 1).Status);
            Assert.AreEqual(ChoiceSubmissionStatus.WrongSession, sessionA1.SubmitChoice(choiceB1, 2).Status);
            CollectionAssert.AreEqual(snap2, CaptureFullSnapshot(sessionA1, sinkA1));

            // 3) 두 번째 선택 완료 후 중복/오래된 선택 및 타 세션 개체 JU 입력 거부, 전부 불변
            var step2 = sessionA1.SubmitChoice(choiceA1Second, 2);
            Assert.AreEqual(ChoiceSubmissionStatus.Accepted, step2.Status);
            Assert.IsNull(sessionA1.ActiveChoice);

            var snap3 = CaptureFullSnapshot(sessionA1, sinkA1);
            Assert.AreEqual(ChoiceSubmissionStatus.StaleRequest, sessionA1.SubmitChoice(choiceA1Second, 2).Status);
            Assert.AreEqual(ChoiceSubmissionStatus.StaleRequest, sessionA1.SubmitChoice(choiceA1First, 1).Status);
            Assert.Throws<ArgumentException>(() =>
                sessionA1.ExecuteJudgment(new JudgmentInputRecord("ForeignActor", allyB1.EntityId), _ => Assert.Fail(), JudgmentInputKind.Player));
            Assert.Throws<ArgumentException>(() =>
                sessionA1.ExecuteJudgment(new JudgmentInputRecord("ForeignTarget", targetEntityId: allyA2.EntityId), _ => Assert.Fail(), JudgmentInputKind.Player));
            CollectionAssert.AreEqual(snap3, CaptureFullSnapshot(sessionA1, sinkA1));
        }

        // =========================================================================
        // INT-008-06: 기존 제품 호출 경로 (RunFlow -> RunBattle -> BattleScreenSession ->
        //             Discard/Replace -> Commit 비상 중단 -> Classification/Persistence -> Finish)
        // =========================================================================
        [Test]
        public void INT_008_06_ProductCallPaths_RunFlowBattleScreenSessionDiscardReplaceAndPersistence()
        {
            var data = StageOneBattleSim.Loaded();

            // --- 6A: 정상 Discard 2연속 + 오래된 요청 ID 차단 + 정상 승리 정산 ---
            var winRun = NewCleanRun("INT008-PROD-WIN", 6101L, tutorialEnabled: false);
            var winSession = BattleScreenSession.Start(winRun, data);
            var winCtx = winSession.Context;
            var winSink = new RecordingBattleEventSink();
            winCtx.EventSink = winSink;
            winCtx.Player.CurrentCrystal = 5;

            var oppDef = winCtx.Cards.Get("NEU_ACT_001");
            Assert.IsNotNull(oppDef);
            var opp1 = oppDef.CreateCard(901, upgraded: false);
            var opp2 = oppDef.CreateCard(902, upgraded: false);
            winCtx.Player.Deck.AddToHand(opp1);
            winCtx.Player.Deck.AddToHand(opp2);

            Assert.IsTrue(winSession.TryPlay(opp1.InstanceId, null));
            var snapD1 = winSession.Capture();
            Assert.AreEqual(BattleChoiceMode.Discard, snapD1.Choice);
            Assert.IsTrue(snapD1.ChoiceRequestId.HasValue);
            Assert.IsFalse(winSession.Allows(BattleScreenInput.EndTurn));
            Assert.IsTrue(winSession.Allows(BattleScreenInput.ChooseDiscard));
            var discardId1 = snapD1.ChoiceRequestId.Value;

            // 첫 번째 Discard 완료 (NEU_ACT_001은 1장 버리기)
            Assert.IsTrue(winSession.TryDiscard(snapD1.Hand[0].InstanceId, discardId1));
            Assert.AreEqual(BattleState.PlayerPhase, winCtx.State);

            // 완료 후 오래된 Discard ID 재제출 차단 + 불변
            var snapAfterD1 = CaptureFullSnapshot(winCtx, winSink);
            Assert.IsFalse(winSession.TryDiscard(winSession.Capture().Hand[0].InstanceId, discardId1));
            CollectionAssert.AreEqual(snapAfterD1, CaptureFullSnapshot(winCtx, winSink));

            // 두 번째 Discard 요청 생성 후 이전 ID 거부 + 신규 ID 정상 완료
            Assert.IsTrue(winSession.TryPlay(opp2.InstanceId, null));
            var snapD2 = winSession.Capture();
            Assert.AreEqual(BattleChoiceMode.Discard, snapD2.Choice);
            Assert.IsTrue(snapD2.ChoiceRequestId.HasValue);
            var discardId2 = snapD2.ChoiceRequestId.Value;
            Assert.AreNotEqual(discardId1, discardId2);

            var snapBeforeD2 = CaptureFullSnapshot(winCtx, winSink);
            Assert.IsFalse(winSession.TryDiscard(snapD2.Hand[0].InstanceId, discardId1));
            CollectionAssert.AreEqual(snapBeforeD2, CaptureFullSnapshot(winCtx, winSink));

            Assert.IsTrue(winSession.TryDiscard(snapD2.Hand[0].InstanceId, discardId2));
            Assert.AreEqual(BattleState.PlayerPhase, winCtx.State);
            var snapAfterD2 = CaptureFullSnapshot(winCtx, winSink);
            Assert.IsFalse(winSession.TryDiscard(winSession.Capture().Hand[0].InstanceId, discardId2));
            CollectionAssert.AreEqual(snapAfterD2, CaptureFullSnapshot(winCtx, winSink));

            // 정상 승리 정산 확인
            winCtx.Player.CurrentHP = 67;
            foreach (var enemy in winCtx.Enemies.ToArray())
            {
                winCtx.Queue.EnqueueMain(new DamageAction
                {
                    Source = winCtx.Player,
                    Target = enemy,
                    BaseDamage = enemy.CurrentHP + 10,
                    IgnoreDefense = true
                });
            }
            winCtx.Queue.Process();
            Assert.AreEqual(BattleOutcome.Victory, winCtx.EvaluateOutcome());
            Assert.AreEqual("Victory", BattleOutcomeClassification.ForSimulation(winCtx.Outcome));
            Assert.IsTrue(BattleOutcomeClassification.AllowsNormalSettlement(winCtx.Outcome));
            Assert.IsTrue(BattleOutcomePersistence.ShouldOverwriteBattleEntryCheckpoint(winCtx.Outcome));
            Assert.IsTrue(BattleOutcomePersistence.ShouldOfferBattleResultNavigation(winCtx.Outcome));
            winSession.Settle();
            Assert.AreEqual(67, winRun.CurrentHp);
            Assert.AreEqual(RunOutcome.InProgress, winRun.Outcome);
            Assert.IsFalse(winCtx.Ids.IsActive);

            // --- 6B: 정상 Replace + 오래된 요청 ID 차단 ---
            var repRun = NewCleanRun("INT008-PROD-REP", 6102L, tutorialEnabled: false);
            var repSession = BattleScreenSession.Start(repRun, data);
            var repCtx = repSession.Context;
            var repSink = new RecordingBattleEventSink();
            repCtx.EventSink = repSink;

            var frontAlly = new RuntimeMonster("FRONT_ALLY", "NEC_MON_001", 10, 2, 0, null);
            var midTok = MonsterFactory.Token(4, 2, 0);
            var backTok = MonsterFactory.Token(4, 2, 0);
            Assert.AreEqual(SummonResult.Placed, repCtx.Field.TrySummonAlly(frontAlly, SlotPosition.Front, repCtx));
            Assert.AreEqual(SummonResult.Placed, repCtx.Field.TrySummonAlly(midTok, SlotPosition.Middle, repCtx));
            Assert.AreEqual(SummonResult.Placed, repCtx.Field.TrySummonAlly(backTok, SlotPosition.Back, repCtx));
            repCtx.Queue.Process();

            var incomingToken = MonsterFactory.Token(4, 2, 0);
            var openReplace = repCtx.ExecuteJudgment(
                new JudgmentInputRecord("SummonReplaceToken"),
                c => Assert.AreEqual(SummonResult.WaitingReplace, c.Field.TrySummonAlly(incomingToken, null, c)),
                JudgmentInputKind.Player);
            Assert.AreEqual(JudgmentResultCode.AwaitChoice, openReplace.ResultCode);

            var snapRep = repSession.Capture();
            Assert.AreEqual(BattleChoiceMode.Replace, snapRep.Choice);
            Assert.IsTrue(snapRep.ChoiceRequestId.HasValue);
            var replaceId = snapRep.ChoiceRequestId.Value;

            // Front가 아닌 아군 지정 거부
            Assert.IsFalse(repSession.TryReplace(midTok.UnitId, replaceId));
            Assert.IsTrue(repSession.TryReplace(frontAlly.UnitId, replaceId));
            Assert.IsTrue(frontAlly.IsDead);
            Assert.AreEqual(SlotPosition.Front, repCtx.Field.PositionOf(incomingToken));
            Assert.IsTrue(incomingToken.EntityId.HasValue);
            Assert.AreNotEqual(frontAlly.EntityId.Value, incomingToken.EntityId.Value);

            // 완료 후 이전 Replace ID 재제출 거부 + 불변
            var snapAfterRep = CaptureFullSnapshot(repCtx, repSink);
            Assert.IsFalse(repSession.TryReplace(incomingToken.UnitId, replaceId));
            CollectionAssert.AreEqual(snapAfterRep, CaptureFullSnapshot(repCtx, repSink));

            // --- 6C: 비상 중단 시 BattleScreenSession.Commit after 콜백 차단 + 물리 체크포인트 보존 ---
            string dir = Path.Combine(Path.GetTempPath(), "dl-imp008-prod-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var emRun = NewCleanRun("INT008-PROD-EM", 6103L, tutorialEnabled: true);
                var entryDto = RunSave.Capture(emRun, RunSavePhase.BattleEntry);
                entryDto.TutorialCompleted = true;
                var store = new SaveFileStore(dir, new PhysicalSaveFileSystem());
                Assert.IsTrue(store.SaveRun(entryDto));
                Assert.IsTrue(store.SaveMeta(MetaSaveDTO.New()));

                string runPath = Path.Combine(dir, SaveFileStore.RunFileName);
                string metaPath = Path.Combine(dir, SaveFileStore.MetaFileName);
                string runBefore = File.ReadAllText(runPath);
                string metaBefore = File.ReadAllText(metaPath);

                var emSession = BattleScreenSession.Start(emRun, data);
                var emCtx = emSession.Context;
                Assert.AreEqual(1, emSession.TutorialStep, "튜토리얼 1단계(파편 소환)로 시작해야 한다");

                // 파편 소환 시 AllySummoned 트리거가 실제 깊이 33 비상 중단을 유발하도록 등록
                emCtx.Triggers.Register(TriggerEventKind.AllySummoned, TriggerEffectClass.Other, null, (c, info) =>
                {
                    return new EffectAction(BattleActionType.Trigger, "SummonDepth33", EnqueueNaturalDepth33Chain);
                });

                var shard = emCtx.Player.Deck.Hand.First(c => c.CardId == "NEU_MON_001");
                Assert.IsTrue(emSession.TrySummon(shard.InstanceId, SlotPosition.Front));

                // Commit이 비상 중단을 감지하고 AfterSummon(튜토리얼 1 -> 2 전이)을 차단해야 한다.
                Assert.AreEqual(BattleOutcome.EmergencyStopped, emCtx.Outcome);
                Assert.AreEqual(1, emSession.TutorialStep, "비상 중단 시 Commit의 after 콜백(AfterSummon)은 실행되면 안 된다");
                var emSnap = emSession.Capture();
                Assert.AreEqual(BattleOutcome.EmergencyStopped, emSnap.Outcome);
                Assert.AreEqual(BattleChoiceMode.None, emSnap.Choice);
                Assert.IsNull(emSnap.ChoiceRequestId);
                Assert.IsFalse(emSession.Allows(BattleScreenInput.EndTurn));
                Assert.IsFalse(emSession.Allows(BattleScreenInput.Summon));
                Assert.IsTrue(emSession.Allows(BattleScreenInput.Inspect));

                Assert.AreEqual("simulation_error", BattleOutcomeClassification.ForSimulation(emCtx.Outcome));
                Assert.IsFalse(BattleOutcomeClassification.AllowsNormalSettlement(emCtx.Outcome));
                Assert.IsFalse(BattleOutcomePersistence.ShouldOverwriteBattleEntryCheckpoint(emCtx.Outcome));
                Assert.IsFalse(BattleOutcomePersistence.ShouldReconcileTutorialAfterBattle(emCtx.Outcome));
                Assert.IsFalse(BattleOutcomePersistence.ShouldAutoResumeAfterBattle(emCtx.Outcome));
                Assert.IsFalse(BattleOutcomePersistence.ShouldOfferBattleResultNavigation(emCtx.Outcome));

                // 제품 저장 가드 경로 확인 및 물리 체크포인트 보존
                emSession.Settle();
                if (BattleOutcomePersistence.ShouldOverwriteBattleEntryCheckpoint(emCtx.Outcome))
                {
                    store.SaveRun(RunSave.CaptureSettlement(emRun, new SettlementPendingDTO
                    {
                        RunId = emRun.RunId,
                        Outcome = RunOutcome.Defeat,
                        ReachedFloor = emRun.Floor,
                        ReachedStageIndex = emRun.StageIndex
                    }));
                }
                if (BattleOutcomePersistence.ShouldReconcileTutorialAfterBattle(emCtx.Outcome))
                    store.ReconcileTutorialCompletion(entryDto);

                Assert.AreEqual(RunOutcome.InProgress, emRun.Outcome);
                Assert.IsFalse(emRun.TutorialCompleted);
                Assert.AreEqual(emRun.MaxHp, emRun.CurrentHp);
                Assert.AreEqual(runBefore, File.ReadAllText(runPath));
                Assert.AreEqual(metaBefore, File.ReadAllText(metaPath));
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }

            // --- 6D: 정상 패배 정산은 비상 중단과 분리되어 그대로 동작 ---
            var defRun = NewCleanRun("INT008-PROD-DEF", 6104L, tutorialEnabled: false);
            var defSession = BattleScreenSession.Start(defRun, data);
            var defCtx = defSession.Context;
            defCtx.Player.CurrentHP = 0;
            Assert.AreEqual(BattleOutcome.Defeat, defCtx.EvaluateOutcome());
            Assert.AreEqual("Defeat", BattleOutcomeClassification.ForSimulation(defCtx.Outcome));
            Assert.IsTrue(BattleOutcomeClassification.AllowsNormalSettlement(defCtx.Outcome));
            Assert.IsTrue(BattleOutcomePersistence.ShouldOfferBattleResultNavigation(defCtx.Outcome));
            defSession.Settle();
            Assert.AreEqual(RunOutcome.Defeat, defRun.Outcome);
            Assert.AreEqual(0, defRun.CurrentHp);
            Assert.IsFalse(defCtx.Ids.IsActive);
        }
    }
}
