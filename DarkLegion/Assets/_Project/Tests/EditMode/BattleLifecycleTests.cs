using System;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-009 (#148) BattleContext 및 전투 수명 검증.
    /// LIFE-009-01~04, 승인 A/B/C안, SAFE-009-01~05, 역사 테스트 4건(T5-37·T5-39·T5-40·T5-62) 담당 범위를 검증한다.
    /// </summary>
    [Category("Stage1")]
    public class BattleLifecycleTests
    {
        private const string TestDataVersion = "IMP009-V1";

        private static RunState NewCleanRun(string runId, long seed, RunMode mode = RunMode.FiveFloors)
        {
            return RunFlow.NewRun(
                runId,
                seed,
                "NEC",
                80,
                BattleScreenSession.NecStartDeck,
                Array.Empty<string>(),
                tutorialEnabled: false,
                mode: mode);
        }

        private static BattleContext StartControlledBattle(string runId, long seed, out RunState run, out RecordingBattleEventSink sink)
        {
            var data = StageOneBattleSim.Loaded();
            run = NewCleanRun(runId, seed);
            var ctx = RunBattle.Start(run, data);
            ctx.DataVersion = TestDataVersion;
            sink = new RecordingBattleEventSink();
            ctx.EventSink = sink;
            ctx.State = BattleState.PlayerPhase;
            ctx.Player.CurrentCrystal = 5;
            return ctx;
        }

        private static SlotPosition FindFreeEnemySlot(BattleContext ctx)
        {
            foreach (SlotPosition pos in new[]
            {
                SlotPosition.Front, SlotPosition.Middle, SlotPosition.Back, SlotPosition.Extra1
            })
            {
                if (ctx.Field.At(TeamType.Enemy, pos) == null) return pos;
            }
            throw new InvalidOperationException("no free enemy slot available");
        }

        private static void KillAllExistingEnemiesOutsideJu(BattleContext ctx)
        {
            foreach (var enemy in ctx.Enemies.ToArray())
            {
                ctx.Queue.EnqueueMain(new DamageAction
                {
                    Source = ctx.Player,
                    Target = enemy,
                    BaseDamage = enemy.CurrentHP + 100,
                    IgnoreDefense = true
                });
            }
            ctx.Queue.Process();
        }

        // =========================================================================
        // T5-37 (승인 A안): 일반 적 전멸·Q == 0 승리 / Q > 0 승리 아님
        // (실제 적 슬롯 즉시 충원 실행은 IMP-015 책임 유지)
        // =========================================================================
        [Test]
        public void T5_37_NormalEnemyWipe_VictoryOnlyWhenPendingQueueIsZero()
        {
            // 1) 대기열 Q > 0 상태에서 일반 적 전멸 -> 승리 아님
            var ctxQ = StartControlledBattle("IMP009-T537-Q", 9001L, out _, out var sinkQ);
            Assert.Throws<ArgumentOutOfRangeException>(() => ctxQ.SetPendingEnemyQueueCount(-1));
            ctxQ.SetPendingEnemyQueueCount(2);
            Assert.IsTrue(ctxQ.HasPendingEnemies);
            Assert.AreEqual(2, ctxQ.PendingReserveEnemyCount);
            Assert.AreEqual(2, ctxQ.PendingEnemyCount);

            var batchWithQueue = ctxQ.ExecuteJudgment(
                new JudgmentInputRecord("WipeWithPendingQ", ctxQ.Player.EntityId),
                c =>
                {
                    foreach (var enemy in c.Enemies.ToArray())
                    {
                        c.Queue.EnqueueMain(new DamageAction
                        {
                            Source = c.Player,
                            Target = enemy,
                            BaseDamage = enemy.CurrentHP + 50,
                            IgnoreDefense = true
                        });
                    }
                },
                JudgmentInputKind.Player);

            Assert.AreEqual(0, ctxQ.LivingEnemyCount);
            Assert.AreEqual(JudgmentResultCode.Ok, batchWithQueue.ResultCode);
            Assert.AreEqual(BattleOutcome.None, ctxQ.Outcome);
            Assert.AreNotEqual(BattleState.End, ctxQ.State);
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batchWithQueue).IsValid);

            // 대기열 Q가 0으로 비워지면 다음 JU ④에서 승리 확정
            ctxQ.SetPendingEnemyQueueCount(0);
            Assert.IsFalse(ctxQ.HasPendingEnemies);
            var batchAfterQueueZero = ctxQ.ExecuteJudgment(
                new JudgmentInputRecord("ConfirmVictoryAfterQZero", ctxQ.Player.EntityId),
                _ => { },
                JudgmentInputKind.System);
            Assert.AreEqual(JudgmentResultCode.BattleEndedVictory, batchAfterQueueZero.ResultCode);
            Assert.AreEqual(BattleOutcome.Victory, ctxQ.Outcome);
            Assert.AreEqual(BattleState.End, ctxQ.State);
            Assert.AreEqual(2, sinkQ.BatchCount);

            // 2) 기존 Wave 대기가 남아 있을 때도 일반 적 전멸 시 승리 아님
            var ctxWave = StartControlledBattle("IMP009-T537-W", 9002L, out _, out _);
            ctxWave.QueueWave(new RuntimeEnemy("W2_E1", "ENE_TEST", 10, 2, 0, isBoss: false));
            Assert.IsTrue(ctxWave.HasPendingEnemies);
            Assert.AreEqual(1, ctxWave.PendingEnemyCount);

            var batchWave = ctxWave.ExecuteJudgment(
                new JudgmentInputRecord("WipeWithPendingWave", ctxWave.Player.EntityId),
                c =>
                {
                    foreach (var enemy in c.Enemies.ToArray())
                    {
                        c.Queue.EnqueueMain(new DamageAction
                        {
                            Source = c.Player,
                            Target = enemy,
                            BaseDamage = enemy.CurrentHP + 50,
                            IgnoreDefense = true
                        });
                    }
                },
                JudgmentInputKind.Player);

            Assert.AreEqual(0, ctxWave.LivingEnemyCount);
            Assert.AreEqual(JudgmentResultCode.Ok, batchWave.ResultCode);
            Assert.AreEqual(BattleOutcome.None, ctxWave.Outcome);

            // 3) Q == 0 및 대기 Wave 없음 상태에서 일반 적 전멸 -> 즉시 ④ 승리
            var ctxZero = StartControlledBattle("IMP009-T537-Z", 9003L, out _, out _);
            Assert.IsFalse(ctxZero.HasPendingEnemies);
            Assert.AreEqual(0, ctxZero.PendingEnemyCount);
            var batchWin = ctxZero.ExecuteJudgment(
                new JudgmentInputRecord("WipeWithZeroQ", ctxZero.Player.EntityId),
                c =>
                {
                    foreach (var enemy in c.Enemies.ToArray())
                    {
                        c.Queue.EnqueueMain(new DamageAction
                        {
                            Source = c.Player,
                            Target = enemy,
                            BaseDamage = enemy.CurrentHP + 50,
                            IgnoreDefense = true
                        });
                    }
                },
                JudgmentInputKind.Player);

            Assert.AreEqual(JudgmentResultCode.BattleEndedVictory, batchWin.ResultCode);
            Assert.AreEqual(BattleOutcome.Victory, ctxZero.Outcome);
            Assert.AreEqual(BattleState.End, ctxZero.State);
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batchWin).IsValid);
        }

        // =========================================================================
        // T5-39: 실제 JU 안의 동시 사망 (플레이어 + 마지막 일반 적 / 플레이어 + 보스) -> 패배 우선
        // =========================================================================
        [Test]
        public void T5_39_SimultaneousDeathInJudgment_PlayerAndLastNormalOrBoss_ConfirmsDefeat()
        {
            // Case A: 플레이어와 마지막 일반 적 동시 사망
            var ctxNormal = StartControlledBattle("IMP009-T539-N", 9011L, out _, out var sinkNormal);
            var lastEnemy = ctxNormal.Enemies[0];
            for (int i = ctxNormal.Enemies.Count - 1; i >= 1; i--)
            {
                var extra = ctxNormal.Enemies[i];
                ctxNormal.Queue.EnqueueMain(new DamageAction
                {
                    Source = ctxNormal.Player,
                    Target = extra,
                    BaseDamage = extra.CurrentHP + 50,
                    IgnoreDefense = true
                });
            }
            ctxNormal.Queue.Process();
            Assert.AreEqual(1, ctxNormal.LivingEnemyCount);

            var batchNormal = ctxNormal.ExecuteJudgment(
                new JudgmentInputRecord("SimultaneousNormalDeath", ctxNormal.Player.EntityId, lastEnemy.EntityId),
                c =>
                {
                    c.Queue.EnqueueMain(new DamageAction
                    {
                        Source = c.Player,
                        Target = lastEnemy,
                        BaseDamage = lastEnemy.CurrentHP + 50,
                        IgnoreDefense = true
                    });
                    c.Queue.EnqueueMain(new DamageAction
                    {
                        Source = lastEnemy,
                        Target = c.Player,
                        BaseDamage = c.Player.CurrentHP + 50,
                        IgnoreDefense = true
                    });
                },
                JudgmentInputKind.Player);

            Assert.IsTrue(ctxNormal.Player.IsDead);
            Assert.IsTrue(lastEnemy.IsDead);
            Assert.AreEqual(0, ctxNormal.LivingEnemyCount);
            Assert.AreEqual(JudgmentResultCode.BattleEndedDefeat, batchNormal.ResultCode);
            Assert.AreEqual(BattleOutcome.Defeat, ctxNormal.Outcome);
            Assert.AreEqual(BattleState.End, ctxNormal.State);
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batchNormal).IsValid);
            Assert.AreEqual(1, sinkNormal.BatchCount);

            // Case B: 플레이어와 보스 동시 사망 (하수인 생존 무관, 패배 우선)
            var ctxBoss = StartControlledBattle("IMP009-T539-B", 9012L, out _, out var sinkBoss);
            KillAllExistingEnemiesOutsideJu(ctxBoss);
            var boss = new RuntimeEnemy("BOSS_1", "ENE_TEST_BOSS", 20, 5, 0, isBoss: true);
            var minion = new RuntimeEnemy("MINION_1", "ENE_TEST_MINION", 20, 2, 0, isBoss: false);
            Assert.IsTrue(ctxBoss.Field.PlaceBoss(boss, ctxBoss));
            Assert.IsTrue(ctxBoss.Field.PlaceEnemy(minion, SlotPosition.Middle, ctxBoss));

            var batchBoss = ctxBoss.ExecuteJudgment(
                new JudgmentInputRecord("SimultaneousBossDeath", ctxBoss.Player.EntityId, boss.EntityId),
                c =>
                {
                    c.Queue.EnqueueMain(new DamageAction
                    {
                        Source = c.Player,
                        Target = boss,
                        BaseDamage = 30,
                        IgnoreDefense = true
                    });
                    c.Queue.EnqueueMain(new DamageAction
                    {
                        Source = minion,
                        Target = c.Player,
                        BaseDamage = c.Player.CurrentHP + 30,
                        IgnoreDefense = true
                    });
                },
                JudgmentInputKind.Player);

            Assert.IsTrue(ctxBoss.Player.IsDead);
            Assert.IsTrue(boss.IsDead);
            Assert.IsFalse(minion.IsDead);
            Assert.AreEqual(JudgmentResultCode.BattleEndedDefeat, batchBoss.ResultCode);
            Assert.AreEqual(BattleOutcome.Defeat, ctxBoss.Outcome);
            Assert.AreEqual(BattleState.End, ctxBoss.State);
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batchBoss).IsValid);
            Assert.AreEqual(1, sinkBoss.BatchCount);
        }

        // =========================================================================
        // T5-40: 플레이어 HP 0 도달 -> 즉시 사망 확정 -> 같은 JU 대기 중 회복 무효 -> ④ 패배
        // =========================================================================
        [Test]
        public void T5_40_PlayerReachesZeroHp_PendingHealInSameJu_IsInvalidAndConfirmsDefeat()
        {
            // Case A: DamageAction으로 플레이어 HP 0 도달 뒤 같은 JU의 대기 중 회복 실행
            var ctxDmg = StartControlledBattle("IMP009-T540-D", 9021L, out _, out _);
            var attacker = ctxDmg.Enemies[0];
            ctxDmg.Player.CurrentHP = 5;

            var batchDmg = ctxDmg.ExecuteJudgment(
                new JudgmentInputRecord("LethalThenHeal", attacker.EntityId, ctxDmg.Player.EntityId),
                c =>
                {
                    c.Queue.EnqueueMain(new DamageAction
                    {
                        Source = attacker,
                        Target = c.Player,
                        BaseDamage = 10,
                        IgnoreDefense = true
                    });
                    c.Queue.EnqueueMain(new EffectAction(BattleActionType.Heal, "PendingPlayerHeal", x => x.Heal(x.Player, 20)));
                },
                JudgmentInputKind.System);

            Assert.IsTrue(ctxDmg.Player.IsDead);
            Assert.AreEqual(-5, ctxDmg.Player.CurrentHP, "사망 확정 뒤 대기 회복은 HP를 변경하면 안 된다");
            Assert.AreEqual(0, ctxDmg.MetaPlayerHeal);
            Assert.AreEqual(JudgmentResultCode.BattleEndedDefeat, batchDmg.ResultCode);
            Assert.AreEqual(BattleOutcome.Defeat, ctxDmg.Outcome);
            Assert.AreEqual(BattleState.End, ctxDmg.State);
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batchDmg).IsValid);
            Assert.IsTrue(batchDmg.Events.Any(e => e.Kind == BattleEventKind.Diagnostic && e.DetailCode == "InvalidTarget:Heal"));

            // Case B: DamageAction 외 직접 HP 손실 경로에서도 0 이하 도달 즉시 사망 확정, 후속 회복 무효
            var ctxDirect = StartControlledBattle("IMP009-T540-Direct", 9022L, out _, out _);
            ctxDirect.Player.CurrentHP = 3;

            var batchDirect = ctxDirect.ExecuteJudgment(
                new JudgmentInputRecord("DirectHpLossThenHeal", ctxDirect.Player.EntityId),
                c =>
                {
                    c.Queue.EnqueueMain(new EffectAction(BattleActionType.Damage, "BloodCost", x => x.Player.CurrentHP -= 3));
                    c.Queue.EnqueueMain(new EffectAction(BattleActionType.Heal, "QueuedHealAfterBloodCost", x => x.Heal(x.Player, 15)));
                },
                JudgmentInputKind.Player);

            Assert.IsTrue(ctxDirect.Player.IsDead);
            Assert.AreEqual(0, ctxDirect.Player.CurrentHP);
            Assert.AreEqual(0, ctxDirect.MetaPlayerHeal);
            Assert.AreEqual(JudgmentResultCode.BattleEndedDefeat, batchDirect.ResultCode);
            Assert.AreEqual(BattleOutcome.Defeat, ctxDirect.Outcome);
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batchDirect).IsValid);
        }

        // =========================================================================
        // T5-62: 플레이어 HP 0 뒤 같은 JU의 처치 효과 "플레이어 회복" -> "대상 무효" 진단·HP 불변·④ 패배
        // =========================================================================
        [Test]
        public void T5_62_PlayerDiesInJu_KillTriggerHealPlayer_EmitsInvalidTargetDiagnosticAndConfirmsDefeat()
        {
            var ctx = StartControlledBattle("IMP009-T562", 9031L, out _, out var sink);
            var ally = new RuntimeMonster("ALLY_KILLER", "NEC_MON_001", 12, 5, 0, null);
            Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(ally, SlotPosition.Front, ctx));
            ctx.Queue.Process();

            var enemyVictim = new RuntimeEnemy("EN_KILL_TARGET", "ENE_TEST_K", 4, 2, 0, isBoss: false);
            Assert.IsTrue(ctx.Field.PlaceEnemy(enemyVictim, FindFreeEnemySlot(ctx), ctx));
            ctx.Player.CurrentHP = 5;

            // 실제 TriggerBus Kill 구독: 아군이 적을 처치하면 플레이어 회복 효과를 Trigger 큐에 등록
            bool killHealAttempted = false;
            ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Kill, ally, (c, info) =>
            {
                if (!ReferenceEquals(info.Subject, enemyVictim)) return null;
                return new EffectAction(BattleActionType.Heal, "OnKillHealPlayer", x =>
                {
                    killHealAttempted = true;
                    x.Heal(x.Player, 10);
                });
            });

            var batch = ctx.ExecuteJudgment(
                new JudgmentInputRecord("KillHealAfterPlayerDeath", ally.EntityId, enemyVictim.EntityId),
                c =>
                {
                    // 1) 플레이어 사망 확정
                    c.Queue.EnqueueMain(new DamageAction
                    {
                        Source = enemyVictim,
                        Target = c.Player,
                        BaseDamage = 8,
                        IgnoreDefense = true
                    });
                    // 2) 같은 JU에서 아군이 적을 처치하고 Kill 트리거로 플레이어 회복을 시도
                    c.Queue.EnqueueMain(new DamageAction
                    {
                        Source = ally,
                        Target = enemyVictim,
                        BaseDamage = 10,
                        IgnoreDefense = true
                    });
                    c.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "DispatchKillForT562", x =>
                    {
                        x.Triggers.Dispatch(x, new TriggerEventInfo(TriggerEventKind.UnitDied, enemyVictim)
                        {
                            Killer = ally
                        });
                    }));
                },
                JudgmentInputKind.Player);

            Assert.IsTrue(killHealAttempted, "처치 효과 회복 액션 자체는 실행 시점에 대상 유효성을 검사해야 한다");
            Assert.IsTrue(ctx.Player.IsDead);
            Assert.AreEqual(-3, ctx.Player.CurrentHP, "사망한 플레이어의 HP는 그대로 유지되어야 한다");
            Assert.AreEqual(0, ctx.MetaPlayerHeal);
            Assert.AreEqual(JudgmentResultCode.BattleEndedDefeat, batch.ResultCode);
            Assert.AreEqual(BattleOutcome.Defeat, ctx.Outcome);
            Assert.AreEqual(BattleState.End, ctx.State);
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batch).IsValid);

            // "대상 무효" 진단 사건 기록 및 원인·근원 사건 연결 확인
            var triggerExecEv = batch.Events.Single(e => e.Kind == BattleEventKind.ActionExecuted && e.DetailCode == "OnKillHealPlayer");
            var invalidTargetEv = batch.Events.Single(e => e.Kind == BattleEventKind.Diagnostic && e.DetailCode == "InvalidTarget:Heal");
            Assert.AreEqual(BattleEventStage.Derived, invalidTargetEv.Stage);
            Assert.AreEqual(BattleEventSource.Diagnostic, invalidTargetEv.Source);
            Assert.AreEqual(triggerExecEv.Sequence, invalidTargetEv.CauseSequence);
            Assert.AreEqual(triggerExecEv.RootSequence, invalidTargetEv.RootSequence);
            Assert.AreEqual(ctx.Player.EntityId, invalidTargetEv.TargetEntityId);
            Assert.AreEqual(ctx.Player.CurrentHP, invalidTargetEv.AfterValue);
            Assert.AreEqual(1, sink.BatchCount);
        }

        // =========================================================================
        // LIFE-009-01 & SAFE-009-04: 신규 전투 초기화·세션 ID 분리·이전 전투 참조/구독 누출 차단
        // =========================================================================
        [Test]
        public void LIFE_009_01_RunBattleStart_InitializesFreshSessionAndPreventsCrossBattleLeak()
        {
            var data = StageOneBattleSim.Loaded();
            var run = NewCleanRun("IMP009-SEQ", 9041L);
            run.Relics.Add("REL_BLOOD_CHALICE");
            int initialDeckCount = run.Deck.Count;
            int initialRelicCount = run.Relics.Count;

            // 전투 1 시작 및 다양한 런타임 참조·구독·사건·선택 생성
            var b1 = RunBattle.Start(run, data);
            var sink1 = new RecordingBattleEventSink();
            b1.EventSink = sink1;
            b1.State = BattleState.PlayerPhase;
            b1.Player.CurrentHP = 64;

            var b1Ally = new RuntimeMonster("B1_ALLY", "NEC_MON_001", 10, 2, 0, null);
            Assert.AreEqual(SummonResult.Placed, b1.Field.TrySummonAlly(b1Ally, SlotPosition.Front, b1));
            b1.Queue.Process();
            var b1EntityId = b1Ally.EntityId.Value;
            var b1CardId = b1.Ids.IssueBattleCard(new StaticContentId(StaticContentKind.Card, "CUR_001"), 900);
            var b1Sub = b1.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, b1Ally, (_, __) => null);
            Assert.IsTrue(b1Sub.IsActive);

            var openChoice = b1.ExecuteJudgment(
                new JudgmentInputRecord("B1OpenChoice", b1Ally.EntityId),
                c => Assert.IsTrue(c.RequestChoice<int>(v => v == 1, (_, __) => { })),
                JudgmentInputKind.Player);
            var b1ChoiceId = b1.ActiveChoice.Id;
            var b1EventRef = openChoice.Events[0].EventRef;
            Assert.AreEqual(JudgmentResultCode.AwaitChoice, openChoice.ResultCode);

            // 선택 해소 후 전투 1 승리 종료 및 RunBattle.Finish
            Assert.AreEqual(ChoiceSubmissionStatus.Accepted, b1.SubmitChoice(b1ChoiceId, 1).Status);
            var b1WinBatch = b1.ExecuteJudgment(
                new JudgmentInputRecord("B1Win", b1.Player.EntityId),
                c =>
                {
                    foreach (var enemy in c.Enemies.ToArray())
                    {
                        c.Queue.EnqueueMain(new DamageAction
                        {
                            Source = c.Player,
                            Target = enemy,
                            BaseDamage = enemy.CurrentHP + 100,
                            IgnoreDefense = true
                        });
                    }
                },
                JudgmentInputKind.Player);
            Assert.AreEqual(JudgmentResultCode.BattleEndedVictory, b1WinBatch.ResultCode);
            Assert.AreEqual(BattleOutcome.Victory, b1.Outcome);

            RunBattle.Finish(run, b1);
            Assert.IsTrue(b1.IsSessionClosed);
            Assert.IsFalse(b1.Ids.IsActive);
            Assert.IsFalse(b1Sub.IsActive, "종료된 전투 1의 TriggerBus 구독은 해제되어야 한다");
            Assert.AreEqual(0, b1.Triggers.ActiveSubscriptionCount);
            Assert.AreEqual(0, b1.Queue.PendingCount);
            Assert.IsNull(b1.ActiveChoice);
            Assert.AreEqual(64, run.CurrentHp, "런 유지 HP는 정상 정산으로 보존된다");
            Assert.AreEqual(initialDeckCount, run.Deck.Count);
            Assert.AreEqual(initialRelicCount, run.Relics.Count);

            // 이전 전투의 확정된 기록 자체는 보존되어 조회 가능 (SAFE-009-04)
            Assert.AreEqual(3, sink1.BatchCount);
            Assert.AreEqual(b1WinBatch, sink1.SnapshotBatches()[2]);

            // 같은 런에서 전투 2 시작
            RunFlow.CompleteNode(run);
            var b2 = RunBattle.Start(run, data);
            var sink2 = new RecordingBattleEventSink();
            b2.EventSink = sink2;
            b2.State = BattleState.PlayerPhase;

            Assert.AreEqual(run.IdRegistry.RunId, b2.SessionId.RunId);
            Assert.AreEqual(b1.SessionId.RunId, b2.SessionId.RunId);
            Assert.AreNotEqual(b1.SessionId, b2.SessionId);
            Assert.AreEqual(1, b1.SessionId.SessionSequence);
            Assert.AreEqual(2, b2.SessionId.SessionSequence);
            Assert.IsFalse(b2.IsSessionClosed);
            Assert.IsTrue(b2.IsStableBoundary);
            Assert.AreEqual(64, b2.Player.CurrentHP);
            Assert.AreEqual(1, b2.Events.NextJuSequence);
            Assert.AreEqual(1, b2.Events.NextEventSequence);
            Assert.IsNull(b2.ActiveChoice);
            Assert.AreEqual(0, b2.Queue.PendingCount);

            // 이전 전투(b1)의 모든 참조는 신규 전투(b2)에서 거부되며 b2 상태를 변경하지 않는다
            var rngBefore = b2.Random.CaptureState();
            int hpBefore = b2.Player.CurrentHP;
            int crystalBefore = b2.Player.CurrentCrystal;

            Assert.AreEqual(IdValidationError.BattleSessionMismatch, b2.Ids.ValidateEntityReference(b1EntityId).Error);
            Assert.AreEqual(IdValidationError.BattleSessionMismatch, b2.Ids.ValidateBattleCardReference(b1CardId).Error);
            Assert.AreEqual(ChoiceSubmissionStatus.WrongSession, b2.SubmitChoice(b1ChoiceId, 1).Status);
            Assert.AreEqual(IdValidationError.BattleSessionMismatch, b2.Events.ValidateEventRef(b1EventRef).Error);
            Assert.Throws<InvalidOperationException>(() =>
                b2.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, b1Ally, (_, __) => null));
            Assert.Throws<ArgumentException>(() =>
                b2.ExecuteJudgment(new JudgmentInputRecord("LeakActor", b1EntityId), _ => Assert.Fail(), JudgmentInputKind.Player));

            Assert.AreEqual(rngBefore, b2.Random.CaptureState());
            Assert.AreEqual(hpBefore, b2.Player.CurrentHP);
            Assert.AreEqual(crystalBefore, b2.Player.CurrentCrystal);
            Assert.AreEqual(1, b2.Events.NextJuSequence);
            Assert.AreEqual(1, b2.Events.NextEventSequence);
            Assert.AreEqual(0, sink2.BatchCount);
        }

        // =========================================================================
        // LIFE-009-02 & SAFE-009-01: System/Player JU ④ 정착·불안정 조기 확정 금지·종료 후 차단·최종 JU 보존
        // =========================================================================
        [Test]
        public void LIFE_009_02_SystemAndPlayerJu_StabilityBoundary_BlocksPostEndAndPreservesFinalJu()
        {
            // 1) System JU 승패 정착 (승리) + 최종 JU 기록/EventSink 보존 + 종료 후 추가 JU·일반 입력·선택 차단
            var ctxWin = StartControlledBattle("IMP009-SYS-WIN", 9051L, out _, out var sinkWin);
            var ally = new RuntimeMonster("A_SYS", "NEC_MON_001", 10, 3, 0, null);
            Assert.AreEqual(SummonResult.Placed, ctxWin.Field.TrySummonAlly(ally, SlotPosition.Front, ctxWin));
            ctxWin.Queue.Process();

            var finalWinBatch = ctxWin.ExecuteJudgment(
                new JudgmentInputRecord("SystemKillAll", ctxWin.Player.EntityId),
                c =>
                {
                    foreach (var enemy in c.Enemies.ToArray())
                    {
                        c.Queue.EnqueueMain(new DamageAction
                        {
                            Source = c.Player,
                            Target = enemy,
                            BaseDamage = enemy.CurrentHP + 100,
                            IgnoreDefense = true
                        });
                    }
                },
                JudgmentInputKind.System);

            Assert.AreEqual(JudgmentResultCode.BattleEndedVictory, finalWinBatch.ResultCode);
            Assert.AreEqual(BattleOutcome.Victory, ctxWin.Outcome);
            Assert.AreEqual(BattleState.End, ctxWin.State);
            Assert.IsTrue(ctxWin.IsBattleEnded);
            Assert.IsTrue(ctxWin.IsStableBoundary);
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(finalWinBatch).IsValid);
            Assert.AreEqual(1, sinkWin.BatchCount);
            Assert.AreEqual(finalWinBatch, sinkWin.SnapshotBatches()[0]);
            foreach (var ev in finalWinBatch.Events)
                Assert.IsTrue(ctxWin.Events.ValidateEventRef(ev.EventRef).IsValid);

            int nextJuAfterEnd = ctxWin.Events.NextJuSequence;
            int nextEvAfterEnd = ctxWin.Events.NextEventSequence;
            var rngAfterEnd = ctxWin.Random.CaptureState();

            // 정상 종료 후 추가 JU(Player/System)·선택·일반 명령 전면 차단 (SAFE-009-01)
            Assert.Throws<InvalidOperationException>(() =>
                ctxWin.ExecuteJudgment(new JudgmentInputRecord("PostWinPlayer"), _ => Assert.Fail(), JudgmentInputKind.Player));
            Assert.Throws<InvalidOperationException>(() =>
                ctxWin.ExecuteJudgment(new JudgmentInputRecord("PostWinSystem"), _ => Assert.Fail(), JudgmentInputKind.System));
            Assert.AreEqual(ChoiceSubmissionStatus.BattleEnded,
                ctxWin.SubmitPreselection(new JudgmentInputRecord("PostWinPre"), 1, _ => true, (_, __) => Assert.Fail()).Status);
            Assert.AreEqual(SacrificeResult.InvalidPhase, ctxWin.Sacrifice(ally));
            Assert.IsFalse(ctxWin.SetCommand(ally, UnitCommand.Defend));
            Assert.IsFalse(ctxWin.TryMoveAlly(ally, SlotPosition.Middle));
            int turnBefore = ctxWin.Turn;
            ctxWin.StartPlayerTurn();
            ctxWin.BeginTurn();
            Assert.AreEqual(turnBefore, ctxWin.Turn);
            Assert.AreEqual(BattleState.End, ctxWin.State);
            Assert.AreEqual(nextJuAfterEnd, ctxWin.Events.NextJuSequence);
            Assert.AreEqual(nextEvAfterEnd, ctxWin.Events.NextEventSequence);
            Assert.AreEqual(rngAfterEnd, ctxWin.Random.CaptureState());
            Assert.AreEqual(1, sinkWin.BatchCount);

            // 2) 큐에 행동이 남아 있는 불안정 상태에서는 정상 승패를 조기 확정하지 않는다
            var ctxUnstable = StartControlledBattle("IMP009-UNSTABLE", 9052L, out _, out _);
            KillAllExistingEnemiesOutsideJu(ctxUnstable);
            // 새 전투 상태를 만들기 위해 대기 큐에 적 소환 액션이 남아 있는 불안정 상태를 구성
            var ctxPending = StartControlledBattle("IMP009-PENDING", 9053L, out _, out _);
            var spawnedLate = new RuntimeEnemy("LATE_E", "ENE_TEST_L", 10, 2, 0, isBoss: false);
            var firstE = ctxPending.Enemies[0];
            for (int i = ctxPending.Enemies.Count - 1; i >= 1; i--)
                ctxPending.Queue.EnqueueMain(new DamageAction { Source = ctxPending.Player, Target = ctxPending.Enemies[i], BaseDamage = 999, IgnoreDefense = true });
            ctxPending.Queue.Process();

            // 마지막 적 처치 후 추가 소환 액션이 큐에 남아 있는 동안(불안정 경계) EvaluateOutcome는 조기 승리를 확정하지 않는다
            BattleOutcome midOutcome = BattleOutcome.None;
            bool wasStableMid = true;
            var batchWithReinforce = ctxPending.ExecuteJudgment(
                new JudgmentInputRecord("KillThenCheckMidThenSummon", ctxPending.Player.EntityId),
                c =>
                {
                    c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = firstE, BaseDamage = 999, IgnoreDefense = true });
                    c.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "CheckMidOutcome", x =>
                    {
                        wasStableMid = x.IsStableBoundary;
                        midOutcome = x.EvaluateOutcome();
                    }));
                    c.Queue.EnqueueMain(new EffectAction(BattleActionType.Summon, "LateEnemyArrival", x =>
                    {
                        x.Field.PlaceEnemy(spawnedLate, SlotPosition.Front, x);
                    }));
                },
                JudgmentInputKind.Player);

            Assert.IsFalse(wasStableMid, "큐에 후속 행동이 남아 있는 동안은 안정 경계가 아니다");
            Assert.AreEqual(BattleOutcome.None, midOutcome, "불안정 경계에서 정상 승패를 조기 확정하면 안 된다");
            Assert.AreEqual(JudgmentResultCode.Ok, batchWithReinforce.ResultCode);
            Assert.AreEqual(BattleOutcome.None, ctxPending.Outcome);
            Assert.AreEqual(1, ctxPending.LivingEnemyCount);

            // 3) 적 없는 초기화/픽스처 System JU는 잘못 승리로 종료시키지 않는다
            var initCtx = new BattleContext(9054);
            var initBatch = initCtx.ExecuteJudgment(new JudgmentInputRecord("InitFixture"), _ => { }, JudgmentInputKind.System);
            Assert.AreEqual(JudgmentResultCode.Ok, initBatch.ResultCode);
            Assert.AreEqual(BattleOutcome.None, initCtx.Outcome);

            // 4) 종료 정착 시 미결 선택은 발급되지 않고 비활성화된다
            var ctxPendingChoice = StartControlledBattle("IMP009-ENDCHOICE", 9055L, out _, out _);
            var endWithChoice = ctxPendingChoice.ExecuteJudgment(
                new JudgmentInputRecord("RequestChoiceAndWin", ctxPendingChoice.Player.EntityId),
                c =>
                {
                    Assert.IsTrue(c.RequestChoice<int>(_ => true, (_, __) => Assert.Fail()));
                    foreach (var enemy in c.Enemies.ToArray())
                        c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = enemy, BaseDamage = 999, IgnoreDefense = true });
                },
                JudgmentInputKind.Player);
            Assert.AreEqual(JudgmentResultCode.BattleEndedVictory, endWithChoice.ResultCode);
            Assert.IsNull(ctxPendingChoice.ActiveChoice);
        }

        // =========================================================================
        // LIFE-009-04 & SAFE-009-02 & SAFE-009-03: 종료·정산 멱등성·구독 정리·비상 중단 보호
        // =========================================================================
        [Test]
        public void LIFE_009_04_CloseSession_Cleanup_FinishAndSettle_AreIdempotentAndProtectEmergency()
        {
            var data = StageOneBattleSim.Loaded();

            // 1) 정상 종료 후 EvaluateOutcome / EndBattleCleanup / RunBattle.Finish / Settle / CloseSession 반복 멱등성
            var winRun = NewCleanRun("IMP009-IDEMP", 9061L);
            var session = BattleScreenSession.Start(winRun, data);
            var ctx = session.Context;
            var sink = new RecordingBattleEventSink();
            ctx.EventSink = sink;
            ctx.Player.CurrentHP = 71;
            ctx.Player.NextTurnCrystal = 2;
            ctx.Player.Statuses.Apply(StatusType.Burn, 3, ctx);

            var batch = ctx.ExecuteJudgment(
                new JudgmentInputRecord("WinIdempotent", ctx.Player.EntityId),
                c =>
                {
                    foreach (var enemy in c.Enemies.ToArray())
                        c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = enemy, BaseDamage = 999, IgnoreDefense = true });
                },
                JudgmentInputKind.Player);

            Assert.AreEqual(JudgmentResultCode.BattleEndedVictory, batch.ResultCode);
            Assert.AreEqual(BattleOutcome.Victory, ctx.EvaluateOutcome());
            Assert.AreEqual(BattleOutcome.Victory, ctx.EvaluateOutcome());

            session.Settle();
            session.Settle();
            RunBattle.Finish(winRun, ctx);
            RunBattle.Finish(winRun, ctx);
            ctx.EndBattleCleanup();
            ctx.EndBattleCleanup();
            ctx.CloseSession();
            ctx.CloseSession();

            Assert.IsTrue(ctx.IsSessionClosed);
            Assert.AreEqual(71, winRun.CurrentHp);
            Assert.AreEqual(RunOutcome.InProgress, winRun.Outcome);
            Assert.AreEqual(0, ctx.Player.NextTurnCrystal);
            Assert.AreEqual(0, ctx.Player.Statuses.Stacks(StatusType.Burn));
            Assert.AreEqual(0, ctx.Intents.Count);
            Assert.AreEqual(0, ctx.Triggers.ActiveSubscriptionCount);
            Assert.AreEqual(0, ctx.Queue.PendingCount);
            Assert.AreEqual(BattleOutcome.Victory, session.Capture().Outcome, "종료 후에도 결과 화면 조회 정보는 보존된다");
            Assert.AreEqual(1, sink.BatchCount, "최종 JU 배치 조회는 종료 후에도 보존된다");

            // DrawnToHand 구독 해제 확인: 세션 종료 뒤 덱에서 저주 카드를 뽑아도 전투 큐에 효과가 등록되지 않는다
            var curseDef = ctx.Cards.Get("CUR_001");
            if (curseDef != null)
            {
                var curse = curseDef.CreateCard(999, upgraded: false);
                ctx.Player.Deck.PlaceOnTop(new[] { curse });
                ctx.Player.Deck.Draw(1);
                Assert.AreEqual(0, ctx.Queue.PendingCount);
            }

            // 2) 비상 중단 세션 보호 (SAFE-009-03): 체크포인트 보존, 정상 정산 차단, CloseSession 멱등 폐기
            string dir = Path.Combine(Path.GetTempPath(), "dl-imp009-em-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var emRun = NewCleanRun("IMP009-EM-PROTECT", 9062L);
                var store = new SaveFileStore(dir, new PhysicalSaveFileSystem());
                Assert.IsTrue(store.SaveRun(RunSave.Capture(emRun, RunSavePhase.BattleEntry)));
                string runPath = Path.Combine(dir, SaveFileStore.RunFileName);
                string checkpointBefore = File.ReadAllText(runPath);

                var emSession = BattleScreenSession.Start(emRun, data);
                var emCtx = emSession.Context;
                var emSink = new RecordingBattleEventSink();
                emCtx.EventSink = emSink;

                // JU-1 정상 정착 (비용 소비) -> JU-2 비상 중단
                var ju1 = emCtx.ExecuteJudgment(
                    new JudgmentInputRecord("Ju1BeforeEm", emCtx.Player.EntityId),
                    c =>
                    {
                        c.Player.CurrentCrystal -= 2;
                        Assert.IsTrue(c.RequestChoice<int>(v => v == 1, (next, _) =>
                        {
                            next.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "EmDepth33", _ => { })
                            {
                                TriggerDepth = BattleLimits.MaxTriggerDepth + 1
                            });
                        }));
                    },
                    JudgmentInputKind.Player);
                Assert.AreEqual(JudgmentResultCode.AwaitChoice, ju1.ResultCode);
                int crystalAfterJu1 = emCtx.Player.CurrentCrystal;

                var ju2 = emCtx.SubmitChoice(emCtx.ActiveChoice.Id, 1);
                Assert.AreEqual(ChoiceSubmissionStatus.Accepted, ju2.Status);
                Assert.AreEqual(JudgmentResultCode.EmergencyStopped, ju2.Batch.ResultCode);
                Assert.AreEqual(BattleOutcome.EmergencyStopped, emCtx.Outcome);
                Assert.AreEqual(crystalAfterJu1, emCtx.Player.CurrentCrystal, "이미 정착한 JU-1 결과는 임의 롤백되지 않는다");
                Assert.IsNull(emCtx.ActiveChoice);
                Assert.AreEqual(0, emCtx.Queue.PendingCount);

                emSession.Settle();
                RunBattle.Finish(emRun, emCtx);
                emCtx.CloseSession();
                emCtx.CloseSession();

                Assert.IsTrue(emCtx.IsSessionClosed);
                Assert.AreEqual(BattleOutcome.EmergencyStopped, emCtx.Outcome, "세션 종료 후에도 비상 중단 결과는 패배/승리로 덮이지 않는다");
                Assert.AreEqual(RunOutcome.InProgress, emRun.Outcome);
                Assert.AreEqual(emRun.MaxHp, emRun.CurrentHp);
                Assert.AreEqual(checkpointBefore, File.ReadAllText(runPath));
                Assert.AreEqual(2, emSink.BatchCount, "비상 중단 진단 배치는 세션 종료 후에도 보존된다");
                Assert.Throws<InvalidOperationException>(() =>
                    emCtx.ExecuteJudgment(new JudgmentInputRecord("AfterClosedEm"), _ => Assert.Fail(), JudgmentInputKind.Player));
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        // =========================================================================
        // 승인 C안 (보스 사망 승리 최소 구현) + 승인 B안 (30턴 제한 호환 유지)
        // =========================================================================
        [Test]
        public void C_Plan_BossDeathWinsWithLivingMinions_NormalBattleUnaffected_AndBPlanCompatibilityHeld()
        {
            // 1) 보스 + 하수인: 하수인만 처치 -> 미승리 / 보스 본체 처치(하수인 생존) -> ④ 승리
            var bossCtx = StartControlledBattle("IMP009-BOSS", 9071L, out _, out _);
            KillAllExistingEnemiesOutsideJu(bossCtx);
            var boss = new RuntimeEnemy("BOSS_MAIN", "ENE_TEST_BOSS", 15, 4, 0, isBoss: true);
            var minion1 = new RuntimeEnemy("MINION_A", "ENE_TEST_M1", 10, 2, 0, isBoss: false);
            var minion2 = new RuntimeEnemy("MINION_B", "ENE_TEST_M2", 10, 2, 0, isBoss: false);
            Assert.IsTrue(bossCtx.Field.PlaceBoss(boss, bossCtx));
            Assert.IsTrue(bossCtx.Field.PlaceEnemy(minion1, SlotPosition.Middle, bossCtx));
            Assert.IsTrue(bossCtx.Field.PlaceEnemy(minion2, SlotPosition.Back, bossCtx));

            var killMinion = bossCtx.ExecuteJudgment(
                new JudgmentInputRecord("KillMinionOnly", bossCtx.Player.EntityId, minion1.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = minion1, BaseDamage = 20, IgnoreDefense = true }),
                JudgmentInputKind.Player);
            Assert.AreEqual(JudgmentResultCode.Ok, killMinion.ResultCode);
            Assert.AreEqual(BattleOutcome.None, bossCtx.Outcome);

            var killBoss = bossCtx.ExecuteJudgment(
                new JudgmentInputRecord("KillBossWithLivingMinion", bossCtx.Player.EntityId, boss.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = boss, BaseDamage = 30, IgnoreDefense = true }),
                JudgmentInputKind.Player);
            Assert.IsTrue(boss.IsDead);
            Assert.IsFalse(minion2.IsDead);
            Assert.AreEqual(1, bossCtx.LivingEnemyCount, "하수인이 남아 있어도 보스 본체 사망으로 승리해야 한다");
            Assert.AreEqual(JudgmentResultCode.BattleEndedVictory, killBoss.ResultCode);
            Assert.AreEqual(BattleOutcome.Victory, bossCtx.Outcome);
            Assert.AreEqual(BattleState.End, bossCtx.State);

            // 2) 보스 사망 + 같은 JU 비상 중단 -> EmergencyStopped 최우선
            var bossEmCtx = StartControlledBattle("IMP009-BOSS-EM", 9072L, out _, out _);
            KillAllExistingEnemiesOutsideJu(bossEmCtx);
            var boss2 = new RuntimeEnemy("BOSS_EM", "ENE_TEST_BOSS", 10, 4, 0, isBoss: true);
            Assert.IsTrue(bossEmCtx.Field.PlaceBoss(boss2, bossEmCtx));
            var bossEmBatch = bossEmCtx.ExecuteJudgment(
                new JudgmentInputRecord("BossDeathThenEmergency", bossEmCtx.Player.EntityId, boss2.EntityId),
                c =>
                {
                    c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = boss2, BaseDamage = 20, IgnoreDefense = true });
                    c.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "EmAfterBoss", _ => { })
                    {
                        TriggerDepth = BattleLimits.MaxTriggerDepth + 1
                    });
                },
                JudgmentInputKind.Player);
            Assert.AreEqual(JudgmentResultCode.EmergencyStopped, bossEmBatch.ResultCode);
            Assert.AreEqual(BattleOutcome.EmergencyStopped, bossEmCtx.Outcome);

            // 3) 일반 전투(보스 없음)에서 적 1체만 처치 시 보스 승리 조건이 잘못 적용되지 않는다
            var normalCtx = StartControlledBattle("IMP009-NORMAL-2", 9073L, out _, out _);
            KillAllExistingEnemiesOutsideJu(normalCtx);
            var e1 = new RuntimeEnemy("N_E1", "ENE_TEST_N1", 5, 2, 0, isBoss: false);
            var e2 = new RuntimeEnemy("N_E2", "ENE_TEST_N2", 20, 2, 0, isBoss: false);
            Assert.IsTrue(normalCtx.Field.PlaceEnemy(e1, SlotPosition.Front, normalCtx));
            Assert.IsTrue(normalCtx.Field.PlaceEnemy(e2, SlotPosition.Middle, normalCtx));
            var partialKill = normalCtx.ExecuteJudgment(
                new JudgmentInputRecord("KillOneNormalEnemy", normalCtx.Player.EntityId, e1.EntityId),
                c => c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = e1, BaseDamage = 10, IgnoreDefense = true }),
                JudgmentInputKind.Player);
            Assert.IsTrue(e1.IsDead);
            Assert.IsFalse(e2.IsDead);
            Assert.AreEqual(JudgmentResultCode.Ok, partialKill.ResultCode);
            Assert.AreEqual(BattleOutcome.None, normalCtx.Outcome);

            // 4) IMP-011: 30턴 강제 패배 제거. MaxTurnCount는 측정 가드이며 제품 Defeat가 아니다.
            // 변경 전: MaxTurnCount==30, TurnEnd에서 Defeat. 변경 후: MeasurementTurnGuard, Defeat 없음.
            Assert.AreEqual(BattleLimits.MeasurementTurnGuard, BattleLimits.MaxTurnCount);
            Assert.AreNotEqual(30, BattleLimits.MaxTurnCount);
            var turn30Ctx = new BattleContext(9074);
            for (int t = 0; t < 30; t++) turn30Ctx.BeginTurn();
            turn30Ctx.State = BattleState.TurnEnd;
            Assert.AreEqual(BattleOutcome.None, turn30Ctx.EvaluateOutcome(50, 1));
        }

        private sealed class CallbackEventSink : IBattleEventSink
        {
            public Action<JudgmentEventBatch> Callback;
            public void OnJudgmentSettled(JudgmentEventBatch batch) => Callback?.Invoke(batch);
        }

        // =========================================================================
        // FIX-009-01: 안정 경계 승패 확정 보호 (마지막 액션 실행 중·JU execute 내부·읽기 전용 콜백)
        // =========================================================================
        [Test]
        public void FIX009_01_EvaluateOutcome_DoesNotConfirmNormalOutcomeBeforeStableBoundaryOrInReadOnlyCallbacks()
        {
            // 1) Queue.IsProcessing == true && PendingCount == 0인 마지막 행동 내부에서 EvaluateOutcome 호출 -> 조기 승리 금지
            var ctxLastAction = StartControlledBattle("IMP009-FIX01-LAST", 9101L, out _, out _);
            KillAllExistingEnemiesOutsideJu(ctxLastAction);
            var soleEnemy = new RuntimeEnemy("SOLE_E", "ENE_TEST_S", 5, 2, 0, isBoss: false);
            Assert.IsTrue(ctxLastAction.Field.PlaceEnemy(soleEnemy, SlotPosition.Front, ctxLastAction));

            bool sawProcessingWithZeroPending = false;
            BattleOutcome outcomeDuringLastAction = BattleOutcome.Victory;
            ctxLastAction.Queue.EnqueueMain(new DamageAction
            {
                Source = ctxLastAction.Player,
                Target = soleEnemy,
                BaseDamage = 10,
                IgnoreDefense = true
            });
            ctxLastAction.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "LastActionEvaluate", x =>
            {
                sawProcessingWithZeroPending = x.Queue.IsProcessing && x.Queue.PendingCount == 0;
                outcomeDuringLastAction = x.EvaluateOutcome();
            }));
            ctxLastAction.Queue.Process();

            Assert.IsTrue(sawProcessingWithZeroPending, "마지막 행동 실행 중에는 IsProcessing==true, PendingCount==0이어야 한다");
            Assert.AreEqual(BattleOutcome.None, outcomeDuringLastAction, "마지막 행동 실행 중에는 정상 승패를 조기 확정하면 안 된다");
            Assert.AreEqual(BattleOutcome.None, ctxLastAction.Outcome, "큐 처리 완료 전에는 승리가 확정되지 않아야 한다");
            Assert.AreEqual(BattleOutcome.Victory, ctxLastAction.EvaluateOutcome(), "안정 경계 도달 후에는 정상 승리가 확정되어야 한다");

            // 2) 활성 JU의 execute 콜백 내부 조기 승리 시도 이후 같은 JU에서 플레이어 사망 -> 최종 패배 우선
            var ctxEarlyWin = StartControlledBattle("IMP009-FIX01-EARLY", 9102L, out _, out var sinkEarlyWin);
            KillAllExistingEnemiesOutsideJu(ctxEarlyWin);
            var lastE = new RuntimeEnemy("EARLY_E", "ENE_TEST_E", 5, 2, 0, isBoss: false);
            Assert.IsTrue(ctxEarlyWin.Field.PlaceEnemy(lastE, SlotPosition.Front, ctxEarlyWin));

            BattleOutcome outcomeInExecute = BattleOutcome.Victory;
            var batchEarly = ctxEarlyWin.ExecuteJudgment(
                new JudgmentInputRecord("EarlyWinThenPlayerDeath", ctxEarlyWin.Player.EntityId),
                c =>
                {
                    c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = lastE, BaseDamage = 10, IgnoreDefense = true });
                    c.Queue.Process();
                    // JU execute 내부(④ 정착 전): 조기 EvaluateOutcome 호출은 승리를 확정하면 안 된다
                    outcomeInExecute = c.EvaluateOutcome();
                    // 같은 JU 안에서 이어서 플레이어가 사망하면 최종 ④에서 패배가 확정되어야 한다
                    c.Queue.EnqueueMain(new DamageAction { Source = lastE, Target = c.Player, BaseDamage = c.Player.CurrentHP + 10, IgnoreDefense = true });
                },
                JudgmentInputKind.Player);

            Assert.AreEqual(BattleOutcome.None, outcomeInExecute, "JU ④ 정착 이전 execute 내부 호출은 승리를 조기 확정하면 안 된다");
            Assert.AreEqual(JudgmentResultCode.BattleEndedDefeat, batchEarly.ResultCode);
            Assert.AreEqual(BattleOutcome.Defeat, ctxEarlyWin.Outcome);
            Assert.IsTrue(JudgmentRecorder.VerifyBatchIntegrity(batchEarly).IsValid);
            Assert.AreEqual(1, sinkEarlyWin.BatchCount);

            // 3) EventSink 및 선택 검증 콜백 내부 EvaluateOutcome 호출 -> 상태 변경 금지
            var ctxReadOnly = StartControlledBattle("IMP009-FIX01-RO", 9103L, out _, out _);
            var cbSink = new CallbackEventSink();
            ctxReadOnly.EventSink = cbSink;

            BattleOutcome sinkObserved = BattleOutcome.Victory;
            cbSink.Callback = _ =>
            {
                sinkObserved = ctxReadOnly.EvaluateOutcome(80, 0);
            };
            var openBatch = ctxReadOnly.ExecuteJudgment(
                new JudgmentInputRecord("OpenForRoEval", ctxReadOnly.Player.EntityId),
                c => Assert.IsTrue(c.RequestChoice<int>(
                    v =>
                    {
                        var inValidator = c.EvaluateOutcome(0, 1);
                        Assert.AreEqual(BattleOutcome.None, inValidator, "선택 검증 콜백에서 상태 변경 금지");
                        return v == 1;
                    },
                    (_, __) => { })),
                JudgmentInputKind.Player);

            Assert.AreEqual(JudgmentResultCode.AwaitChoice, openBatch.ResultCode);
            Assert.AreEqual(BattleOutcome.None, sinkObserved, "EventSink 전달 중 EvaluateOutcome은 상태를 변경하면 안 된다");
            Assert.AreEqual(BattleOutcome.None, ctxReadOnly.Outcome);
            Assert.IsNotNull(ctxReadOnly.ActiveChoice);
            Assert.IsNull(ctxReadOnly.Events.LastSinkException);

            // QueryChoice 검증 콜백 실행 확인
            var validOpts = ctxReadOnly.QueryChoice(ctxReadOnly.ActiveChoice.Id, new[] { 1, 2 });
            CollectionAssert.AreEqual(new[] { 1 }, validOpts);
            Assert.AreEqual(BattleOutcome.None, ctxReadOnly.Outcome);
            Assert.IsNotNull(ctxReadOnly.ActiveChoice);
        }

        // =========================================================================
        // FIX-009-02: 비상 중단 이후 추가 JU 생성 금지 + 실제 제품 종료 경로(Settle/Finish) 세션 폐기
        // =========================================================================
        [Test]
        public void FIX009_02_EmergencyStopped_BlocksFollowUpJuCreation_AndProductFinishClosesSession()
        {
            var data = StageOneBattleSim.Loaded();
            string dir = Path.Combine(Path.GetTempPath(), "dl-imp009-fix02-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var run = NewCleanRun("IMP009-FIX02", 9111L);
                var store = new SaveFileStore(dir, new PhysicalSaveFileSystem());
                Assert.IsTrue(store.SaveRun(RunSave.Capture(run, RunSavePhase.BattleEntry)));
                string runPath = Path.Combine(dir, SaveFileStore.RunFileName);
                string checkpointBefore = File.ReadAllText(runPath);

                var session = BattleScreenSession.Start(run, data);
                var ctx = session.Context;
                var sink = new RecordingBattleEventSink();
                ctx.EventSink = sink;

                var ally = new RuntimeMonster("FIX02_ALLY", "NEC_MON_001", 10, 2, 0, null);
                Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(ally, SlotPosition.Front, ctx));
                ctx.Queue.Process();
                var emEntityId = ally.EntityId.Value;
                var emSub = ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, ally, (_, __) => null);
                Assert.IsTrue(emSub.IsActive);

                // JU-1 정상 정착(비용 소비) -> JU-2 실제 비상 중단
                var ju1 = ctx.ExecuteJudgment(
                    new JudgmentInputRecord("Fix02Ju1", ctx.Player.EntityId),
                    c =>
                    {
                        c.Player.CurrentCrystal -= 1;
                        Assert.IsTrue(c.RequestChoice<int>(v => v == 1, (next, _) =>
                        {
                            next.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "Depth33", _ => { })
                            {
                                TriggerDepth = BattleLimits.MaxTriggerDepth + 1
                            });
                        }));
                    },
                    JudgmentInputKind.Player);
                Assert.AreEqual(JudgmentResultCode.AwaitChoice, ju1.ResultCode);
                int crystalAfterJu1 = ctx.Player.CurrentCrystal;
                var emChoiceId = ctx.ActiveChoice.Id;
                var emEventRef = ju1.Events[0].EventRef;

                var ju2 = ctx.SubmitChoice(emChoiceId, 1);
                Assert.AreEqual(ChoiceSubmissionStatus.Accepted, ju2.Status);
                Assert.AreEqual(JudgmentResultCode.EmergencyStopped, ju2.Batch.ResultCode);
                Assert.AreEqual(BattleOutcome.EmergencyStopped, ctx.Outcome);
                Assert.AreEqual(2, sink.BatchCount);

                // 1) JU 내부 비상 중단 확정 직후(Settle/Finish 전): 추가 Player/System JU 생성 금지 + 순번/RNG/배치 불변
                int juSeqBefore = ctx.Events.NextJuSequence;
                int evSeqBefore = ctx.Events.NextEventSequence;
                var rngBefore = ctx.Random.CaptureState();

                Assert.Throws<InvalidOperationException>(() =>
                    ctx.ExecuteJudgment(new JudgmentInputRecord("PostEmPlayer"), _ => Assert.Fail(), JudgmentInputKind.Player));
                Assert.Throws<InvalidOperationException>(() =>
                    ctx.ExecuteJudgment(new JudgmentInputRecord("PostEmSystem"), _ => Assert.Fail(), JudgmentInputKind.System));

                Assert.AreEqual(juSeqBefore, ctx.Events.NextJuSequence);
                Assert.AreEqual(evSeqBefore, ctx.Events.NextEventSequence);
                Assert.AreEqual(rngBefore, ctx.Random.CaptureState());
                Assert.AreEqual(2, sink.BatchCount);

                // 2) 실제 제품 종료 경로(BattleScreenSession.Settle -> RunBattle.Finish):
                //    CloseSession 직접 호출 없이 실제 제품 경로만으로 세션 ID 수명 종료·구독 정리 보장 + 정상 정산 차단 + 체크포인트 보존
                session.Settle();
                RunBattle.Finish(run, ctx); // 반복 호출 멱등성

                Assert.IsTrue(ctx.IsSessionClosed, "실제 제품 Finish/Settle 경로에서 비상 중단 세션 수명이 종료되어야 한다");
                Assert.IsFalse(ctx.Ids.IsActive, "비상 중단 Finish 후 BattleIdRegistry 수명이 종료되어야 한다");
                Assert.IsFalse(emSub.IsActive, "비상 중단 Finish 후 TriggerBus 구독이 해제되어야 한다");
                Assert.AreEqual(0, ctx.Triggers.ActiveSubscriptionCount);
                Assert.AreEqual(BattleOutcome.EmergencyStopped, ctx.Outcome);
                Assert.AreEqual(BattleOutcome.EmergencyStopped, session.Capture().Outcome);
                Assert.AreEqual(crystalAfterJu1, ctx.Player.CurrentCrystal, "정착한 JU-1 결과 임의 롤백 금지");
                Assert.AreEqual(2, sink.BatchCount, "최종 비상 중단 진단 배치 보존");
                Assert.AreEqual(RunOutcome.InProgress, run.Outcome, "비상 중단 정상 정산 금지");
                Assert.AreEqual(run.MaxHp, run.CurrentHp);
                Assert.AreEqual(checkpointBefore, File.ReadAllText(runPath));

                // Settle/Finish 이후 추가 JU 요청도 차단 및 불변
                Assert.Throws<InvalidOperationException>(() =>
                    ctx.ExecuteJudgment(new JudgmentInputRecord("PostSettleEm"), _ => Assert.Fail(), JudgmentInputKind.Player));
                Assert.AreEqual(juSeqBefore, ctx.Events.NextJuSequence);
                Assert.AreEqual(evSeqBefore, ctx.Events.NextEventSequence);
                Assert.AreEqual(2, sink.BatchCount);

                // 3) 이전 비상 중단 세션 참조를 다음 새 전투에서 사용하려는 경로 전면 거부 + 새 전투 불변
                var nextBattle = RunBattle.Start(run, data);
                var nextSink = new RecordingBattleEventSink();
                nextBattle.EventSink = nextSink;
                var nextRng = nextBattle.Random.CaptureState();

                Assert.AreNotEqual(ctx.SessionId, nextBattle.SessionId);
                Assert.AreEqual(IdValidationError.BattleSessionMismatch, nextBattle.Ids.ValidateEntityReference(emEntityId).Error);
                Assert.AreEqual(ChoiceSubmissionStatus.WrongSession, nextBattle.SubmitChoice(emChoiceId, 1).Status);
                Assert.AreEqual(IdValidationError.BattleSessionMismatch, nextBattle.Events.ValidateEventRef(emEventRef).Error);
                Assert.Throws<InvalidOperationException>(() =>
                    nextBattle.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, ally, (_, __) => null));
                Assert.AreEqual(nextRng, nextBattle.Random.CaptureState());
                Assert.AreEqual(1, nextBattle.Events.NextJuSequence);
                Assert.AreEqual(0, nextSink.BatchCount);
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        // =========================================================================
        // FIX-009-03: CloseSession / EndBattleCleanup / SetPendingEnemyQueueCount 재진입 및 종료 후 보호
        // =========================================================================
        [Test]
        public void FIX009_03_CloseSession_EndBattleCleanup_AndPendingQueueSetter_BlockReentrancyAndPostEnd()
        {
            // 1) 활성 JU 실행 중 및 Queue 처리 중 CloseSession / EndBattleCleanup 거부 -> 큐·선택·구독·최종 JU 보존
            var ctx = StartControlledBattle("IMP009-FIX03-JU", 9121L, out _, out var sink);
            var ally = new RuntimeMonster("FIX03_ALLY", "NEC_MON_001", 10, 2, 0, null);
            Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(ally, SlotPosition.Front, ctx));
            ctx.Queue.Process();
            var sub = ctx.Triggers.Register(TriggerEventKind.UnitDied, TriggerEffectClass.Other, ally, (_, __) => null);

            bool pendingActionRanAfterRejectedClose = false;
            var juBatch = ctx.ExecuteJudgment(
                new JudgmentInputRecord("ReentryInJuAndQueue", ctx.Player.EntityId),
                c =>
                {
                    Assert.IsTrue(c.RequestChoice<int>(v => v == 1, (_, __) => { }));
                    // 활성 JU 내부 직접 호출 거부
                    Assert.Throws<InvalidOperationException>(() => c.CloseSession());
                    Assert.Throws<InvalidOperationException>(() => c.EndBattleCleanup());

                    // Queue 처리 중 호출 거부 및 후속 대기 액션 보존
                    c.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "TryCloseInQueue", x =>
                    {
                        Assert.Throws<InvalidOperationException>(() => x.CloseSession());
                        Assert.Throws<InvalidOperationException>(() => x.EndBattleCleanup());
                    }));
                    c.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "MustStillRun", _ =>
                    {
                        pendingActionRanAfterRejectedClose = true;
                    }));
                },
                JudgmentInputKind.Player);

            Assert.IsTrue(pendingActionRanAfterRejectedClose, "재진입 거부 후 대기 큐 액션이 유실되면 안 된다");
            Assert.AreEqual(JudgmentResultCode.AwaitChoice, juBatch.ResultCode);
            Assert.IsNotNull(ctx.ActiveChoice, "정착 전 선택 요청이 임의 제거되면 안 된다");
            Assert.IsTrue(sub.IsActive, "정착 전 트리거 구독이 임의 제거되면 안 된다");
            Assert.IsFalse(ctx.IsSessionClosed);
            Assert.AreEqual(1, sink.BatchCount);
            Assert.AreEqual(juBatch, sink.SnapshotBatches()[0]);

            // 2) 선택 후보 검증 및 선택 유효성 검사 콜백 중 CloseSession / EndBattleCleanup / SetPendingEnemyQueueCount 거부
            var ctxVal = StartControlledBattle("IMP009-FIX03-VAL", 9122L, out _, out _);
            ctxVal.SetPendingEnemyQueueCount(2);
            bool validatorChecked = false;
            var openVal = ctxVal.ExecuteJudgment(
                new JudgmentInputRecord("OpenForValGuard", ctxVal.Player.EntityId),
                c => Assert.IsTrue(c.RequestChoice<int>(
                    v =>
                    {
                        validatorChecked = true;
                        Assert.Throws<InvalidOperationException>(() => c.CloseSession());
                        Assert.Throws<InvalidOperationException>(() => c.EndBattleCleanup());
                        Assert.Throws<InvalidOperationException>(() => c.SetPendingEnemyQueueCount(0));
                        return v == 7;
                    },
                    (_, __) => { })),
                JudgmentInputKind.Player);
            Assert.AreEqual(JudgmentResultCode.AwaitChoice, openVal.ResultCode);
            var valChoiceId = ctxVal.ActiveChoice.Id;
            CollectionAssert.AreEqual(new[] { 7 }, ctxVal.QueryChoice(valChoiceId, new[] { 7, 8 }));
            Assert.IsTrue(validatorChecked);
            Assert.AreEqual(2, ctxVal.PendingReserveEnemyCount);
            Assert.IsFalse(ctxVal.IsSessionClosed);
            Assert.AreEqual(ChoiceSubmissionStatus.InvalidSelection, ctxVal.SubmitChoice(valChoiceId, 8).Status);
            Assert.AreEqual(2, ctxVal.PendingReserveEnemyCount);
            Assert.IsFalse(ctxVal.IsSessionClosed);

            // 3) EventSink 전달 중 CloseSession / EndBattleCleanup / SetPendingEnemyQueueCount 거부 -> 세션 유지 + 최종 JU 보존
            var ctxSink = StartControlledBattle("IMP009-FIX03-SINK", 9123L, out _, out _);
            ctxSink.SetPendingEnemyQueueCount(1);
            var cbSink = new CallbackEventSink();
            ctxSink.EventSink = cbSink;
            bool sinkRan = false;
            cbSink.Callback = _ =>
            {
                sinkRan = true;
                Assert.Throws<InvalidOperationException>(() => ctxSink.CloseSession());
                Assert.Throws<InvalidOperationException>(() => ctxSink.EndBattleCleanup());
                Assert.Throws<InvalidOperationException>(() => ctxSink.SetPendingEnemyQueueCount(0));
            };
            var sinkBatch = ctxSink.ExecuteJudgment(new JudgmentInputRecord("SinkGuard", ctxSink.Player.EntityId), _ => { }, JudgmentInputKind.Player);
            Assert.IsTrue(sinkRan);
            Assert.IsNull(ctxSink.Events.LastSinkException, "Assert.Throws가 예외를 확인했으므로 싱크 자체는 정상 완료된다");
            Assert.AreEqual(JudgmentResultCode.Ok, sinkBatch.ResultCode);
            Assert.AreEqual(1, ctxSink.PendingReserveEnemyCount);
            Assert.IsFalse(ctxSink.IsSessionClosed);

            // 4) 정상 종료 후 SetPendingEnemyQueueCount 호출 차단 및 CloseSession/EndBattleCleanup 반복 멱등성
            ctxSink.SetPendingEnemyQueueCount(0);
            var endBatch = ctxSink.ExecuteJudgment(
                new JudgmentInputRecord("FinishForPostEndSetter", ctxSink.Player.EntityId),
                c =>
                {
                    foreach (var enemy in c.Enemies.ToArray())
                        c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = enemy, BaseDamage = 999, IgnoreDefense = true });
                },
                JudgmentInputKind.Player);
            Assert.AreEqual(JudgmentResultCode.BattleEndedVictory, endBatch.ResultCode);
            Assert.Throws<InvalidOperationException>(() => ctxSink.SetPendingEnemyQueueCount(3));
            Assert.AreEqual(0, ctxSink.PendingReserveEnemyCount);

            ctxSink.EndBattleCleanup();
            ctxSink.CloseSession();
            ctxSink.CloseSession();
            Assert.IsTrue(ctxSink.IsSessionClosed);
            Assert.Throws<InvalidOperationException>(() => ctxSink.SetPendingEnemyQueueCount(1));
        }
    }
}
