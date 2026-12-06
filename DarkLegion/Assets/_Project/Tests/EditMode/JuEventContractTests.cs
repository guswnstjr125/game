using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-071 JU 및 이벤트 계약 검증 (`RD-01` §4·§7, `RD-02` §8, `RD-03` §4, `RD-04` §7.1, `RD-05` `T5-47`/`T5-48`, `RD-06` `T6-27` 공통 필드 계약).
    /// 신규 JU/Event 계약과 실제 Core 행동 실행 경로(BattleContext·QueueProcessor·CoreActions·FieldActions·TriggerBus)를 함께 검증한다.
    /// </summary>
    [Category("Stage1")]
    public class JuEventContractTests
    {
        private static GameDataLoadResult Data => StageOneBattleSim.Loaded();

        private static BattleContext StartRealBattle(string runId, long seed, string dataVersion, IBattleEventSink sink)
        {
            var run = RunFlow.NewRun(runId, seed, "NEC", 80, StageOneBattleSim.NecStartDeck,
                new[] { "REL_BLOOD_CHALICE" }, tutorialEnabled: false, mode: RunMode.TwoFloors);
            var ctx = RunBattle.Start(run, Data);
            ctx.DataVersion = dataVersion;
            ctx.EventSink = sink;
            ctx.StartPlayerTurn();
            return ctx;
        }

        [Test]
        public void T5_47_IdenticalInitialStateDataVersionSeedAndInputs_ProduceIdenticalEventBatches()
        {
            List<JudgmentEventBatch> RunTwice()
            {
                var sink = new RecordingBattleEventSink();
                var ctx = StartRealBattle("RUN-T547", 4242L, "RD18-V1.0", sink);

                // JU #1: 소환 + 트리거 실행
                var card = new RuntimeCard(ctx.Player.Deck.NextInstanceId(), "NEC_MON_001", 1);
                ctx.Player.Deck.AddToHand(card);
                ctx.Player.Deck.MoveAfterUse(card, isMonster: true);
                var ally = new RuntimeMonster("A1", "NEC_MON_001", 10, 4, 0, card);

                var ju1 = ctx.ExecuteJudgment(
                    new JudgmentInputRecord("Summon", ctx.Player.EntityId, null, card.InstanceId),
                    c => c.Field.TrySummonAlly(ally, SlotPosition.Front, c));

                // JU #2: 적 공격 (실제 난수 소비 포함: 덱 드로우 트리거)
                var enemy = ctx.Enemies[0];
                var ju2 = ctx.ExecuteJudgment(
                    new JudgmentInputRecord("Attack", ally.EntityId, enemy.EntityId),
                    c =>
                    {
                        c.Queue.EnqueueMain(new DamageAction
                        {
                            Source = ally,
                            Target = enemy,
                            BaseDamage = 6,
                            IsAttack = true
                        });
                        c.Queue.EnqueueMain(new EffectAction(BattleActionType.Draw, "BonusDraw", x => x.Player.Deck.Draw(2)));
                    });

                Assert.AreEqual(1, ju1.JuId.Sequence);
                Assert.AreEqual(2, ju2.JuId.Sequence);
                Assert.Less(ju1.Events[ju1.Events.Count - 1].Sequence, ju2.Events[0].Sequence, "사건 순번은 JU 사이에서도 단조 증가해야 한다");
                return sink.SnapshotBatches().ToList();
            }

            var runA = RunTwice();
            var runB = RunTwice();

            Assert.AreEqual(2, runA.Count);
            Assert.AreEqual(runA.Count, runB.Count);
            for (int i = 0; i < runA.Count; i++)
            {
                Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(runA[i]).IsValid);
                Assert.AreEqual(runA[i], runB[i], $"T5-47: JU #{i + 1} 사건 목록(순번·원인·근원·RNG·결과)이 동일해야 한다");
            }
        }

        [Test]
        public void T5_48_RealCoreActionChain_TracksMultiStepCauseAndRootToJuRootAction()
        {
            var sink = new RecordingBattleEventSink();
            var ctx = StartRealBattle("RUN-T548", 1337L, "RD18-V1.0", sink);

            // 아군 소환 후, 적 사망 시 후속 트리거 액션이 연쇄 발동하도록 구독 연결
            var card = new RuntimeCard(ctx.Player.Deck.NextInstanceId(), "NEC_MON_001", 1);
            ctx.Player.Deck.AddToHand(card);
            ctx.Player.Deck.MoveAfterUse(card, isMonster: true);
            var ally = new RuntimeMonster("A1", "NEC_MON_001", 10, 5, 0, card);
            ctx.Field.TrySummonAlly(ally, SlotPosition.Front, ctx);
            ctx.Queue.Process();

            var enemy = ctx.Enemies[0];
            enemy.CurrentHP = 5;

            ctx.Triggers.UnitDied += (c, dead, isSac) =>
            {
                if (dead == enemy)
                {
                    c.Queue.EnqueueTrigger(new EffectAction(BattleActionType.GainCrystal, "OnDeathGainCrystal", x => x.Player.CurrentCrystal += 1));
                }
            };

            var batch = ctx.ExecuteJudgment(
                new JudgmentInputRecord("DirectAttack", ally.EntityId, enemy.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction
                {
                    Source = ally,
                    Target = enemy,
                    BaseDamage = 10,
                    IsAttack = true
                }));

            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batch).IsValid);

            var damageEv = batch.Events.Single(e => e.Kind == BattleEventKind.DamageApplied);
            var deathEv = batch.Events.Single(e => e.Kind == BattleEventKind.UnitDied);
            var triggerEv = batch.Events.Single(e => e.Kind == BattleEventKind.ActionExecuted && e.DetailCode == "OnDeathGainCrystal");

            // 1차 행동 사건: 원인 없음, 근원 == 자기 순번
            Assert.AreEqual(BattleEventStage.Primary, damageEv.Stage);
            Assert.IsNull(damageEv.CauseSequence);
            Assert.AreEqual(damageEv.Sequence, damageEv.RootSequence);
            Assert.AreEqual(ally.EntityId, damageEv.ActorEntityId);
            Assert.AreEqual(enemy.EntityId, damageEv.TargetEntityId);

            // 1단계 파생(사망): 직접 원인 == 피해 사건, 근원 == 피해 사건
            Assert.AreEqual(BattleEventStage.Derived, deathEv.Stage);
            Assert.AreEqual(damageEv.Sequence, deathEv.CauseSequence);
            Assert.AreEqual(damageEv.Sequence, deathEv.RootSequence);

            // 2단계 파생(사망 트리거): 직접 원인 == 사망 사건, 근원 == 피해 사건 (`T5-48`)
            Assert.AreEqual(BattleEventStage.Derived, triggerEv.Stage);
            Assert.AreEqual(deathEv.Sequence, triggerEv.CauseSequence);
            Assert.AreEqual(damageEv.Sequence, triggerEv.RootSequence);

            // 정착 사건으로 닫힘
            Assert.AreEqual(BattleEventKind.Settled, batch.Events[batch.Events.Count - 1].Kind);
        }

        [Test]
        public void T6_27_CommonEnemyActionEventContract_AcceptsIntentIdAndResolutionReason()
        {
            // 주의: T6-27의 실제 적 AI 예고 생성·행동 규칙 발행은 후속 IMP-016A/B 범위이며,
            // 여기서는 IMP-071 책임인 공통 필드 계약(IntentId·ResolutionReason)과 검증만 확인한다.
            var sink = new RecordingBattleEventSink();
            var ctx = StartRealBattle("RUN-T627", 9001L, "RD18-V1.0", sink);
            var enemy = ctx.Enemies[0];

            ctx.Events.BeginJudgment(new JudgmentInputRecord("EnemyTurn", enemy.EntityId, ctx.Player.EntityId), ctx.DataVersion);
            var ev = ctx.Events.RecordEnemyActionEvent(
                enemyEntityId: enemy.EntityId.Value,
                intentId: "INTENT-T1-E1",
                targetEntityId: ctx.Player.EntityId,
                resolutionReason: "BlockedByStun",
                detailCode: "EnemyAttackSkipped");
            var batch = ctx.Events.SettleJudgment(JudgmentResultCode.Ok);

            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batch).IsValid);
            Assert.AreEqual(BattleEventKind.EnemyActionResolved, ev.Kind);
            Assert.AreEqual("INTENT-T1-E1", ev.IntentId);
            Assert.AreEqual("BlockedByStun", ev.ResolutionReason);
            Assert.AreEqual(enemy.EntityId, ev.ActorEntityId);
            Assert.AreEqual(ctx.Player.EntityId, ev.TargetEntityId);

            // 빈 IntentId 거부
            ctx.Events.BeginJudgment(new JudgmentInputRecord("EnemyTurn", enemy.EntityId), ctx.DataVersion);
            Assert.Throws<ArgumentException>(() => ctx.Events.RecordEnemyActionEvent(enemy.EntityId.Value, ""));
            ctx.Events.SettleJudgment(JudgmentResultCode.Ok);
        }

        [Test]
        public void InvalidEventReferencesAndCrossSessionEntities_AreRejectedWithoutAdvancingSequence()
        {
            var ctx1 = StartRealBattle("RUN-ISO-1", 11L, "RD18-V1.0", NullBattleEventSink.Instance);
            var ctx2 = StartRealBattle("RUN-ISO-2", 11L, "RD18-V1.0", NullBattleEventSink.Instance);

            var foreignEnemy = ctx2.Enemies[0];
            int juBefore = ctx1.Events.NextJuSequence;
            int seqBefore = ctx1.Events.NextEventSequence;

            // 타 런/세션 개체 ID로 JU 시작 거부 → JU/사건 순번 불변
            Assert.Throws<ArgumentException>(() =>
                ctx1.Events.BeginJudgment(new JudgmentInputRecord("Attack", foreignEnemy.EntityId), ctx1.DataVersion));
            Assert.AreEqual(juBefore, ctx1.Events.NextJuSequence);
            Assert.AreEqual(seqBefore, ctx1.Events.NextEventSequence);

            // 빈 데이터 버전 거부
            Assert.Throws<ArgumentException>(() =>
                ctx1.Events.BeginJudgment(new JudgmentInputRecord("TurnStart"), "  "));

            // 활성 JU 안에서 잘못된 causeSequence 및 타 세션 개체 거부 → 사건 순번 전진 없음
            ctx1.Events.BeginJudgment(new JudgmentInputRecord("Test"), ctx1.DataVersion);
            int seqInside = ctx1.Events.NextEventSequence;
            Assert.Throws<ArgumentException>(() =>
                ctx1.Events.RecordEvent(BattleEventStage.Derived, BattleEventKind.DamageApplied, BattleEventSource.Trigger, causeSequence: 9999));
            Assert.AreEqual(seqInside, ctx1.Events.NextEventSequence, "무효 원인 순번은 사건 순번을 전진시키면 안 된다");

            Assert.Throws<ArgumentException>(() =>
                ctx1.Events.RecordEvent(BattleEventStage.Derived, BattleEventKind.DamageApplied, BattleEventSource.Trigger, causeSequence: null));
            Assert.Throws<ArgumentException>(() =>
                ctx1.Events.RecordEvent(BattleEventStage.Primary, BattleEventKind.ActionExecuted, BattleEventSource.System, targetEntityId: foreignEnemy.EntityId));

            var batch1 = ctx1.Events.SettleJudgment(JudgmentResultCode.Ok);
            var validRef = batch1.Events[0].EventRef;

            // 사건 참조 검증: 정상·미등록·타 런·타 세션·기본값
            Assert.IsTrue(ctx1.Events.ValidateEventRef(validRef).IsValid);
            Assert.AreEqual(IdValidationError.EmptyOrInvalidFormat, ctx1.Events.ValidateEventRef(default).Error);
            Assert.AreEqual(IdValidationError.NotRegistered, ctx1.Events.ValidateEventRef(new BattleEventRef(ctx1.SessionId, 999)).Error);
            Assert.AreEqual(IdValidationError.RunLifetimeMismatch, ctx2.Events.ValidateEventRef(validRef).Error);

            // 이전 JU의 사건을 다음 JU의 causeSequence로 참조하면 거부
            ctx1.Events.BeginJudgment(new JudgmentInputRecord("SecondJu"), ctx1.DataVersion);
            Assert.Throws<ArgumentException>(() =>
                ctx1.Events.RecordEvent(BattleEventStage.Derived, BattleEventKind.ActionExecuted, BattleEventSource.Trigger, causeSequence: validRef.Sequence));
            ctx1.Events.SettleJudgment(JudgmentResultCode.Ok);

            // 종료된 세션에서는 ExecuteJudgment 거부
            ctx1.Ids.EndSession();
            Assert.Throws<InvalidOperationException>(() =>
                ctx1.ExecuteJudgment(new JudgmentInputRecord("AfterEnd"), _ => { }));
        }

        [Test]
        public void RngCountSyncResultCodesDiagnosticsAndZeroRngOnQueries()
        {
            var sink = new RecordingBattleEventSink();
            var ctx = StartRealBattle("RUN-RNG-JU", 31415L, "RD18-V2.1", sink);

            long rngBefore = ctx.Random.ConsumedCount;

            // JU 안에서 실제 난수 소비(셔플 유도) + 취소 진단 사건 + 깊이 초과 진단 사건 기록 (`RD01-E07`)
            var batch = ctx.ExecuteJudgment(
                new JudgmentInputRecord("SkillAndDiagnostics", ctx.Player.EntityId),
                c =>
                {
                    var cancelled = new EffectAction(BattleActionType.Trigger, "CancelledProbe", _ => { });
                    cancelled.Cancel();
                    c.Queue.EnqueueMain(cancelled);
                    c.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "TooDeep", _ => { })
                    {
                        TriggerDepth = BattleLimits.MaxTriggerDepth + 1
                    });
                    // 버린 더미 셔플을 통해 실제 BattleRandom 소비 발생
                    c.Queue.EnqueueMain(new EffectAction(BattleActionType.Draw, "DrawTriggerShuffle", x =>
                    {
                        x.Player.Deck.DiscardHand();
                        x.Player.Deck.Draw(8);
                    }));
                });

            long rngAfter = ctx.Random.ConsumedCount;
            Assert.AreEqual("RD18-V2.1", batch.DataVersion);
            Assert.AreEqual(JudgmentResultCode.Ok, batch.ResultCode);
            Assert.AreEqual(rngBefore, batch.RngConsumedStart);
            Assert.AreEqual(rngAfter, batch.RngConsumedEnd);
            Assert.Greater(batch.RngConsumedDelta, 0L, "실제 난수 소비량이 JU 헤더에 반영되어야 한다");
            Assert.IsTrue(batch.Events.Any(e => e.Kind == BattleEventKind.Diagnostic && e.DetailCode.StartsWith("Cancelled:", StringComparison.Ordinal)));
            Assert.IsTrue(batch.Events.Any(e => e.Kind == BattleEventKind.Diagnostic && e.DetailCode.StartsWith("MaxTriggerDepthExceeded:", StringComparison.Ordinal)));

            // 사건 조회·검증·스냅숏 과정에서 RNG 소비 0
            var stateBeforeQuery = ctx.Random.CaptureState();
            _ = sink.SnapshotBatches();
            _ = sink.SnapshotAllEvents();
            _ = ctx.Events.ValidateEventRef(batch.Events[0].EventRef);
            _ = JudgmentRecorder.VerifyBatchIntegrity(batch);
            Assert.AreEqual(rngAfter, ctx.Random.ConsumedCount);
            Assert.AreEqual(stateBeforeQuery, ctx.Random.CaptureState());

            // 비상 중단 결과 코드 + EmergencyStopped 사건 기록 (`RD-01` §4.2)
            var emergencyBatch = ctx.ExecuteJudgment(
                new JudgmentInputRecord("InfiniteTriggerProbe"),
                c =>
                {
                    void SelfEnqueue(BattleContext x)
                    {
                        x.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "Loop", SelfEnqueue));
                    }
                    c.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "Loop", SelfEnqueue));
                });

            Assert.AreEqual(JudgmentResultCode.EmergencyStopped, emergencyBatch.ResultCode);
            Assert.IsTrue(emergencyBatch.Events.Any(e => e.Kind == BattleEventKind.EmergencyStopped));
            Assert.AreEqual(BattleEventKind.Settled, emergencyBatch.Events[emergencyBatch.Events.Count - 1].Kind);
        }

        [Test]
        public void SinkPresenceDoesNotAffectBattleOutcome_AndExposedCollectionsAreStrictlyImmutable()
        {
            (int hp, int enemyHp, long rngCount, RngStreamState rngState, int nextSeq, JudgmentEventBatch batch) ExecuteWith(IBattleEventSink sink)
            {
                var ctx = StartRealBattle("RUN-SINK", 8080L, "RD18-V1.0", sink);
                var enemy = ctx.Enemies[0];
                var batch = ctx.ExecuteJudgment(
                    new JudgmentInputRecord("TurnAction", ctx.Player.EntityId, enemy.EntityId),
                    c =>
                    {
                        c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = enemy, BaseDamage = 7 });
                        c.Queue.EnqueueMain(new EffectAction(BattleActionType.Draw, "Draw", x =>
                        {
                            x.Player.Deck.DiscardHand();
                            x.Player.Deck.Draw(6);
                        }));
                    });
                return (ctx.Player.CurrentHP, enemy.CurrentHP, ctx.Random.ConsumedCount, ctx.Random.CaptureState(), ctx.Events.NextEventSequence, batch);
            }

            var recordingSink = new RecordingBattleEventSink();
            var withNull = ExecuteWith(NullBattleEventSink.Instance);
            var withRecording = ExecuteWith(recordingSink);

            // TP-05 / RD01-E12: 수신부 유무·종류와 무관하게 전투 결과·난수 소비·사건 순번 완전 일치
            Assert.AreEqual(withNull.hp, withRecording.hp);
            Assert.AreEqual(withNull.enemyHp, withRecording.enemyHp);
            Assert.AreEqual(withNull.rngCount, withRecording.rngCount);
            Assert.AreEqual(withNull.rngState, withRecording.rngState);
            Assert.AreEqual(withNull.nextSeq, withRecording.nextSeq);
            Assert.AreEqual(withNull.batch, withRecording.batch);

            // 읽기 전용 불변성 검증: 외부에서 Events 컬렉션을 가변 List로 캐스팅하거나 수정할 수 없다
            var events = withRecording.batch.Events;
            Assert.IsNotInstanceOf<List<BattleEventRecord>>(events);
            Assert.Throws<NotSupportedException>(() => ((IList<BattleEventRecord>)events).Clear());

            var batches = recordingSink.SnapshotBatches();
            Assert.IsNotInstanceOf<List<JudgmentEventBatch>>(batches);
            Assert.Throws<NotSupportedException>(() => ((IList<JudgmentEventBatch>)batches).Clear());
        }
    }
}
