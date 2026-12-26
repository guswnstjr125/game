using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>IMP-011 라운드·공격 횟수·30턴 제거 (`RD-05`, T5-03~09·42·49).</summary>
    [Category("Stage1")]
    public class Imp011RoundTurnContractTests
    {
        private static BattleContext NewBattle(int seed = 201)
        {
            var ctx = new BattleContext(seed) { DataVersion = "RD18-V1.0" };
            ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], ctx.Random));
            ctx.EnemyKits = StageOneEnemies.Create();
            return ctx;
        }

        private static RuntimeMonster Ally(string id, int hp = 20, int atk = 1) =>
            new RuntimeMonster(id, "NEC_MON_001", hp, atk, 0, null, false);

        private static RuntimeEnemy IdleEnemy(string id = "E", int hp = 50) =>
            new RuntimeEnemy(id, "ENE_TEST_IDLE", hp, 0, 0, false);

        [Test]
        public void T5_03_InherentMultiAttack_TwoAttacks_ThirdInvalid()
        {
            var ctx = NewBattle(203);
            var m = Ally("M");
            m.InherentMultiAttackBonus = 1; // M=1 → 총 2
            Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(m, SlotPosition.Front, ctx));
            ctx.Queue.Process();
            Assert.AreEqual(0, m.SpawnRound);
            ctx.StartPlayerTurn();
            Assert.AreEqual(1, ctx.Round);
            Assert.AreEqual(2, m.RemainingAttacks);
            Assert.IsTrue(m.TryConsumeAttack());
            Assert.IsTrue(m.TryConsumeAttack());
            Assert.AreEqual(0, m.RemainingAttacks);
            Assert.IsFalse(m.TryConsumeAttack(), "3회째 무효");
        }

        [Test]
        public void T5_04_BonusStack_Normal3_Multi4()
        {
            var normal = Ally("N");
            normal.BonusAttacksThisTurn = 2;
            Assert.AreEqual(3, normal.RemainingAttacks);

            var multi = Ally("K");
            multi.InherentMultiAttackBonus = 1;
            multi.BonusAttacksThisTurn = 2;
            Assert.AreEqual(4, multi.RemainingAttacks);
        }

        [Test]
        public void T5_05_GainBonusAfterOneAttack_AllowsOneMore()
        {
            var m = Ally("A");
            Assert.AreEqual(1, m.RemainingAttacks);
            Assert.IsTrue(m.TryConsumeAttack());
            Assert.AreEqual(0, m.RemainingAttacks);
            m.BonusAttacksThisTurn += 1;
            Assert.AreEqual(1, m.RemainingAttacks);
            Assert.IsTrue(m.TryConsumeAttack());
            Assert.AreEqual(0, m.RemainingAttacks);
        }

        [Test]
        public void T5_07_SummonTurn_BonusDoesNotGrantAttack_ClearsOnNextTurn()
        {
            var ctx = NewBattle(207);
            Assert.IsTrue(ctx.Field.PlaceEnemy(IdleEnemy("E7", 80), null, ctx));
            ctx.StartPlayerTurn(); // r=1
            var m = Ally("S");
            Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(m, SlotPosition.Front, ctx));
            ctx.Queue.Process();
            Assert.AreEqual(1, m.SpawnRound);
            m.BonusAttacksThisTurn = 1;
            Assert.AreEqual(2, m.RemainingAttacks);
            Assert.IsFalse(m.CanBasicAttack(ctx.Turn), "소환 턴·즉시공격 없음 → 자격 없음");
            Assert.AreEqual(BattleOutcome.None, ctx.EndPlayerTurn());
            Assert.AreEqual(0, m.BonusAttacksThisTurn, "FIX-011-02 / RD05-N06: 플레이어 턴 종료 직후 X=0");
            ctx.StartPlayerTurn(); // r=2: U·X 초기화(이미 X=0)
            Assert.AreEqual(0, m.BonusAttacksThisTurn);
            Assert.AreEqual(0, m.AttacksConsumedThisTurn);
            Assert.IsTrue(m.CanBasicAttack(ctx.Turn));
            Assert.AreEqual(1, m.RemainingAttacks);
        }

        [Test]
        public void T5_08_ImmediatePlusMulti_SummonTurn_TwoAttacks()
        {
            var ctx = NewBattle(208);
            ctx.StartPlayerTurn();
            var m = Ally("I");
            m.InherentMultiAttackBonus = 1;
            m.HasImmediateAttack = true;
            Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(m, null, ctx));
            ctx.Queue.Process();
            Assert.IsTrue(m.CanBasicAttack(ctx.Turn));
            Assert.AreEqual(2, m.RemainingAttacks);
        }

        [Test]
        public void T5_09_NextTurn_ResetsUX_KeepsM()
        {
            var ctx = NewBattle(209);
            Assert.IsTrue(ctx.Field.PlaceEnemy(IdleEnemy("E9", 80), null, ctx));
            var m = Ally("P");
            m.InherentMultiAttackBonus = 1;
            Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(m, null, ctx));
            ctx.Queue.Process();
            ctx.StartPlayerTurn();
            m.BonusAttacksThisTurn = 2;
            Assert.IsTrue(m.TryConsumeAttack());
            Assert.AreEqual(1, m.AttacksConsumedThisTurn);
            Assert.AreEqual(BattleOutcome.None, ctx.EndPlayerTurn());
            ctx.StartPlayerTurn();
            Assert.AreEqual(1, m.InherentMultiAttackBonus, "M 유지");
            Assert.AreEqual(0, m.BonusAttacksThisTurn);
            Assert.AreEqual(0, m.AttacksConsumedThisTurn);
            Assert.AreEqual(2, m.RemainingAttacks);
        }

        [Test]
        public void T5_42_LongRounds_DoNotEndByRoundCount()
        {
            var ctx = NewBattle(242);
            Assert.IsTrue(ctx.Field.PlaceEnemy(IdleEnemy("L", hp: 9999), null, ctx));
            foreach (int target in new[] { 31, 50, 100 })
            {
                while (ctx.Turn < target)
                {
                    ctx.StartPlayerTurn();
                    Assert.AreEqual(BattleOutcome.None, ctx.EndPlayerTurn(), "round " + ctx.Turn);
                }
                Assert.AreEqual(target, ctx.Round);
                Assert.AreEqual(BattleOutcome.None, ctx.Outcome);
            }
        }

        [Test]
        public void T5_49_AwaitChoice_BlocksEndTurn_RemainingAttacksStillOkToEnd()
        {
            var ctx = NewBattle(249);
            Assert.IsTrue(ctx.Field.PlaceEnemy(IdleEnemy(), null, ctx));
            var m = Ally("R");
            Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(m, null, ctx));
            ctx.Queue.Process();
            ctx.StartPlayerTurn();
            Assert.AreEqual(1, m.RemainingAttacks);

            // 남은 공격이 있어도 턴 종료 가능 (RD05-R05)
            Assert.AreEqual(BattleOutcome.None, ctx.EndPlayerTurn());
            Assert.AreEqual(1, ctx.Turn, "라운드 번호는 플레이어 턴 시작에서만 증가");

            ctx.StartPlayerTurn();
            Assert.AreEqual(2, ctx.Turn);

            int applied = 0;
            var batch = ctx.ExecuteJudgment(
                new JudgmentInputRecord("ChoiceBlockEnd"),
                c => Assert.IsTrue(c.RequestChoice<int>(n => n == 1, (_, n) => applied += n)),
                JudgmentInputKind.Player);
            Assert.AreEqual(JudgmentResultCode.AwaitChoice, batch.ResultCode);
            Assert.NotNull(ctx.ActiveChoice);
            long rngBefore = ctx.Random.ConsumedCount;
            int juBefore = ctx.Events.NextJuSequence;
            int evBefore = ctx.Events.NextEventSequence;

            var outcome = ctx.EndPlayerTurn();
            Assert.AreEqual(BattleOutcome.None, outcome);
            Assert.AreEqual(BattleState.PlayerPhase, ctx.State, "AwaitChoice 중 턴 종료 무효");
            Assert.NotNull(ctx.ActiveChoice);
            Assert.AreEqual(rngBefore, ctx.Random.ConsumedCount, "무효 턴 종료 시 RNG 불변");
            Assert.AreEqual(juBefore, ctx.Events.NextJuSequence, "무효 턴 종료 시 JU 순번 불변");
            Assert.AreEqual(evBefore, ctx.Events.NextEventSequence, "무효 턴 종료 시 사건 순번 불변");
            Assert.AreEqual(0, applied);
        }

        [Test]
        public void SAFE011_RoundIncrementsOnlyOnPlayerTurnStart()
        {
            var ctx = NewBattle(301);
            Assert.AreEqual(0, ctx.Round);
            Assert.IsTrue(ctx.Field.PlaceEnemy(IdleEnemy(), null, ctx));
            ctx.StartPlayerTurn();
            Assert.AreEqual(1, ctx.Round);
            int r = ctx.Round;
            ctx.EndPlayerTurn();
            Assert.AreEqual(r, ctx.Round, "적 턴·라운드 종료에서 번호 불변");
            ctx.StartPlayerTurn();
            Assert.AreEqual(r + 1, ctx.Round);
        }

        [Test]
        public void SAFE011_NoThirtyTurnDefeat()
        {
            var ctx = NewBattle(330);
            Assert.IsTrue(ctx.Field.PlaceEnemy(IdleEnemy("Z", 500), null, ctx));
            for (int i = 0; i < 35; i++)
            {
                ctx.StartPlayerTurn();
                Assert.AreEqual(BattleOutcome.None, ctx.EndPlayerTurn());
            }
            Assert.AreEqual(35, ctx.Turn);
            Assert.AreEqual(BattleOutcome.None, ctx.EvaluateOutcome(50, 1));
        }

        [Test]
        public void SAFE011_ProductPath_SystemJuPerPhase()
        {
            var ctx = NewBattle(311);
            Assert.IsTrue(ctx.Field.PlaceEnemy(IdleEnemy("J", 100), null, ctx));
            Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(Ally("A", atk: 0), null, ctx));
            ctx.Queue.Process();

            int ju0 = ctx.Events.NextJuSequence;
            ctx.StartPlayerTurn();
            Assert.AreEqual(ju0 + 1, ctx.Events.NextJuSequence, "PlayerTurnStart JU");

            int ju1 = ctx.Events.NextJuSequence;
            ctx.EndPlayerTurn();
            // PlayerTurnEnd + EnemyTurnStart + RoundEnd (적 행동 0이면 EnemyAction 없음)
            Assert.GreaterOrEqual(ctx.Events.NextJuSequence - ju1, 3, "단계별 System JU");
            Assert.AreEqual(BattleOutcome.None, ctx.Outcome);
        }

        [Test]
        public void SAFE011_HandDiscard_BeforeEnemyPhase_StatusTicks_AtRoundEnd_NoDouble()
        {
            var ctx = NewBattle(312);
            var deck = new RuntimeDeck(new[]
            {
                new RuntimeCard(1, "NEC_MON_001", 1),
                new RuntimeCard(2, "NEC_MON_001", 1),
                new RuntimeCard(3, "NEC_MON_001", 1),
                new RuntimeCard(4, "NEC_MON_001", 1),
                new RuntimeCard(5, "NEC_MON_001", 1),
                new RuntimeCard(6, "NEC_MON_001", 1),
                new RuntimeCard(7, "NEC_MON_001", 1),
            }, ctx.Random);
            ctx.Player = new RuntimePlayer("P", 80, deck);
            ctx.Player.Deck.Draw(2);
            Assert.AreEqual(2, ctx.Player.Deck.Hand.Count);

            var ally = Ally("H", hp: 20);
            Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(ally, null, ctx));
            ctx.Queue.Process();
            ally.Statuses.Apply(StatusType.Burn, 2, ctx);
            Assert.IsTrue(ctx.Field.PlaceEnemy(IdleEnemy("B", 50), null, ctx));

            ctx.StartPlayerTurn();
            // StartPlayerTurn이 드로우하면 손패가 늘 수 있음 — 턴 종료 전 손패 수를 기록
            int handBeforeEnd = ctx.Player.Deck.Hand.Count;
            Assert.Greater(handBeforeEnd, 0);

            // 플레이어 턴 종료만 호출하는 경로 대신 EndPlayerTurn 전체
            int hpBefore = ally.CurrentHP;
            ctx.EndPlayerTurn();
            Assert.AreEqual(0, ctx.Player.Deck.Hand.Count, "손패는 플레이어 턴 종료에서 처리");
            // Burn 틱 2 → HP -2, 스택 -1 (라운드 종료 1회)
            Assert.AreEqual(hpBefore - 2, ally.CurrentHP);
            Assert.AreEqual(1, ally.Statuses.Stacks(StatusType.Burn));
        }

        [Test]
        public void FIX011_01_DuplicateStartPlayerTurn_PreservesAllState()
        {
            var ctx = NewBattle(401);
            Assert.IsTrue(ctx.Field.PlaceEnemy(IdleEnemy("D", 80), null, ctx));
            var m = Ally("Dup");
            m.InherentMultiAttackBonus = 1;
            Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(m, null, ctx));
            ctx.Queue.Process();
            ctx.StartPlayerTurn();
            m.BonusAttacksThisTurn = 2;
            m.AttacksConsumedThisTurn = 1;
            int round = ctx.Round;
            int crystal = ctx.Player.CurrentCrystal;
            int hand = ctx.Player.Deck.Hand.Count;
            long rng = ctx.Random.ConsumedCount;
            int ju = ctx.Events.NextJuSequence;
            int ev = ctx.Events.NextEventSequence;
            var intentKeys = ctx.Intents.Keys.Select(e => e.UnitId).OrderBy(x => x).ToArray();

            ctx.StartPlayerTurn(); // 진행 중 중복 → 거부

            Assert.AreEqual(round, ctx.Round);
            Assert.AreEqual(crystal, ctx.Player.CurrentCrystal);
            Assert.AreEqual(hand, ctx.Player.Deck.Hand.Count);
            Assert.AreEqual(2, m.BonusAttacksThisTurn);
            Assert.AreEqual(1, m.AttacksConsumedThisTurn);
            Assert.AreEqual(1, m.InherentMultiAttackBonus);
            Assert.AreEqual(rng, ctx.Random.ConsumedCount);
            Assert.AreEqual(ju, ctx.Events.NextJuSequence);
            Assert.AreEqual(ev, ctx.Events.NextEventSequence);
            CollectionAssert.AreEqual(intentKeys, ctx.Intents.Keys.Select(e => e.UnitId).OrderBy(x => x).ToArray());
            Assert.AreEqual(BattleState.PlayerPhase, ctx.State);
        }

        [Test]
        public void FIX011_01_DuplicateEndPlayerPhaseAndEndRound_NoDoubleEffects()
        {
            var ctx = NewBattle(402);
            var deck = new RuntimeDeck(new[]
            {
                new RuntimeCard(1, "NEC_MON_001", 1),
                new RuntimeCard(2, "NEC_MON_001", 1),
                new RuntimeCard(3, "NEC_MON_001", 1),
            }, ctx.Random);
            ctx.Player = new RuntimePlayer("P", 80, deck);
            var ally = Ally("Ph", hp: 20);
            Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(ally, null, ctx));
            ctx.Queue.Process();
            ally.Statuses.Apply(StatusType.Burn, 3, ctx);
            Assert.IsTrue(ctx.Field.PlaceEnemy(IdleEnemy("P2", 50), null, ctx));
            ctx.StartPlayerTurn();
            ally.BonusAttacksThisTurn = 2;
            ctx.Player.Deck.Draw(1);
            Assert.Greater(ctx.Player.Deck.Hand.Count, 0);

            Assert.AreEqual(BattleOutcome.None, ctx.EndPlayerPhase());
            Assert.AreEqual(0, ally.BonusAttacksThisTurn);
            Assert.AreEqual(0, ctx.Player.Deck.Hand.Count);
            int hpAfter = ally.CurrentHP;
            int burnAfter = ally.Statuses.Stacks(StatusType.Burn);

            Assert.AreEqual(BattleOutcome.None, ctx.EndPlayerPhase()); // 중복
            Assert.AreEqual(0, ctx.Player.Deck.Hand.Count);
            Assert.AreEqual(hpAfter, ally.CurrentHP);

            Assert.AreEqual(BattleOutcome.None, ctx.EndRound());
            Assert.AreEqual(hpAfter - 3, ally.CurrentHP);
            Assert.AreEqual(burnAfter - 1, ally.Statuses.Stacks(StatusType.Burn));
            int hpRound = ally.CurrentHP;
            int burnRound = ally.Statuses.Stacks(StatusType.Burn);

            Assert.AreEqual(BattleOutcome.None, ctx.EndRound()); // 중복
            Assert.AreEqual(hpRound, ally.CurrentHP);
            Assert.AreEqual(burnRound, ally.Statuses.Stacks(StatusType.Burn));
        }

        [Test]
        public void FIX011_02_BonusAttacksClearedAtPlayerTurnEnd_KeepsM()
        {
            var ctx = NewBattle(403);
            Assert.IsTrue(ctx.Field.PlaceEnemy(IdleEnemy("X0", 80), null, ctx));
            var m = Ally("Xm");
            m.InherentMultiAttackBonus = 1;
            Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(m, null, ctx));
            ctx.Queue.Process();
            ctx.StartPlayerTurn();
            m.BonusAttacksThisTurn = 3;
            Assert.AreEqual(BattleOutcome.None, ctx.EndPlayerTurn());
            Assert.AreEqual(0, m.BonusAttacksThisTurn);
            Assert.AreEqual(1, m.InherentMultiAttackBonus);
        }

        [Test]
        public void FIX011_03_NoTarget_DoesNotConsumeAttack()
        {
            var ctx = NewBattle(404);
            // 적 없음 → DefaultAllyTarget null
            var m = Ally("Nt", atk: 5);
            Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(m, null, ctx));
            ctx.Queue.Process();
            ctx.StartPlayerTurn();
            Assert.AreEqual(0, m.AttacksConsumedThisTurn);
            // 적 전멸 승리로 끝날 수 있으므로 평가 전에 U만 본다 — EndPlayerTurn 중 대상 없으면 U 불변 후 승리 가능
            var outcome = ctx.EndPlayerTurn();
            Assert.AreEqual(0, m.AttacksConsumedThisTurn, "유효 대상 없으면 U 불변");
            Assert.That(outcome == BattleOutcome.None || outcome == BattleOutcome.Victory);
        }

        [Test]
        public void FIX011_01_RoundEndQueueCallbackCannotStartNextRound()
        {
            var ctx = NewBattle(406);
            var ally = Ally("A", atk: 0);
            Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(ally, null, ctx));
            ctx.Queue.Process();
            Assert.IsTrue(ctx.Field.PlaceEnemy(IdleEnemy(), null, ctx));
            ctx.StartPlayerTurn();
            ally.AttacksConsumedThisTurn = 1;
            ctx.Player.CurrentCrystal = 1;
            ctx.Player.Deck.AddToHand(new RuntimeCard(1, "NEC_MON_001", 1));
            ctx.Player.Deck.AddToHand(new RuntimeCard(2, "NEC_MON_002", 2));
            ctx.Player.Statuses.Apply(StatusType.Burn, 1, ctx);
            var sink = new RecordingBattleEventSink();
            ctx.EventSink = sink;
            int attempts = 0;
            void OnLog(string message)
            {
                if (ctx.State != BattleState.TurnEnd || attempts != 0) return;
                attempts++;
                var before = Snapshot();
                ctx.StartPlayerTurn();
                CollectionAssert.AreEqual(before, Snapshot(), "정착 중 재진입은 상태와 기록을 바꾸지 않는다");
                TurnFlow.StartPlayerTurn(ctx);
                CollectionAssert.AreEqual(before, Snapshot(), "직접 호출에도 같은 시작 조건을 적용한다");
            }
            object[] Snapshot() => new object[]
            {
                ctx.Turn, ctx.State, ctx.Player.CurrentCrystal,
                ctx.Player.Deck.Hand.Select(card => card.InstanceId).ToArray(),
                ally.AttacksConsumedThisTurn, ally.BonusAttacksThisTurn, ctx.Random.ConsumedCount,
                ctx.Events.NextJuSequence, ctx.Events.NextEventSequence, sink.BatchCount
            };
            ctx.Queue.Log += OnLog;
            Assert.AreEqual(BattleOutcome.None, ctx.EndPlayerTurn());
            ctx.Queue.Log -= OnLog;
            Assert.AreEqual(1, attempts);
            Assert.AreEqual(1, ctx.Turn);
            ctx.StartPlayerTurn();
            Assert.AreEqual(2, ctx.Turn);
            Assert.AreEqual("PlayerTurnStart", sink.SnapshotBatches().Last().Input.ActionKind);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FIX011_03_SkipsUntargetableFrontBeforeConsumingAttack(bool hasValidTarget)
        {
            var ctx = NewBattle(407);
            var ally = Ally("A", atk: 3);
            var hidden = IdleEnemy("Hidden");
            hidden.Flags.Untargetable = true;
            var visible = IdleEnemy("Visible");
            Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(ally, null, ctx));
            ctx.Queue.Process();
            Assert.IsTrue(ctx.Field.PlaceEnemy(hidden, SlotPosition.Front, ctx));
            if (hasValidTarget) Assert.IsTrue(ctx.Field.PlaceEnemy(visible, SlotPosition.Middle, ctx));
            ctx.StartPlayerTurn();

            var step = AutoAttackPlanner.Next(ctx);
            if (hasValidTarget)
            {
                Assert.AreEqual(AutoAttackStop.None, step.Stop);
                Assert.AreSame(visible, step.Target);
                Assert.IsTrue(ctx.TryAttack(step.Attacker, step.Target).Accepted);
            }
            else
            {
                Assert.AreEqual(AutoAttackStop.NoTarget, step.Stop);
            }
            Assert.AreEqual(BattleOutcome.None, ctx.EndPlayerTurn());

            Assert.AreEqual(hasValidTarget ? 1 : 0, ally.AttacksConsumedThisTurn);
            Assert.AreEqual(50, hidden.CurrentHP);
            Assert.AreEqual(hasValidTarget ? 47 : 50, visible.CurrentHP);
        }

        [Test]
        public void FIX011_04_LethalRoundEndTickPreventsWavePlacement()
        {
            var ctx = NewBattle(408);
            var ally = Ally("A", atk: 3);
            Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(ally, null, ctx));
            ctx.Queue.Process();
            var first = IdleEnemy("First", hp: 1);
            Assert.IsTrue(ctx.Field.PlaceEnemy(first, null, ctx));
            var next = IdleEnemy("Next");
            ctx.QueueWave(next);
            ctx.Player.CurrentHP = 1;
            ctx.Player.Statuses.Apply(StatusType.Burn, 1, ctx);
            ctx.StartPlayerTurn();
            // LG-02: 공식 개별 공격으로 1웨이브 처치 후, 라운드 종료 치명 Burn 틱이 2웨이브 배치를 막는지 검증
            Assert.IsTrue(ctx.TryAttack(ally, first).Accepted);
            Assert.IsTrue(first.IsDead);
            var sink = new RecordingBattleEventSink();
            ctx.EventSink = sink;

            Assert.AreEqual(BattleOutcome.Defeat, ctx.EndPlayerTurn());

            var batches = sink.SnapshotBatches();
            CollectionAssert.AreEqual(new[] { "PlayerTurnEnd", "EnemyTurnStart", "RoundEnd" },
                batches.Select(batch => batch.Input.ActionKind).ToArray());
            Assert.AreEqual(JudgmentResultCode.BattleEndedDefeat, batches.Last().ResultCode);
            Assert.AreEqual(1, ctx.PendingWaveCount);
            Assert.IsFalse(ctx.Field.PositionOf(next).HasValue);
            Assert.IsFalse(next.EntityId.HasValue);
        }

        [Test]
        public void FIX011_04_EnemyActionsStopOnBattleEnd()
        {
            // HIT_01_NoAlly 경로: 아군 없음 → 첫 적 단일 공격이 플레이어를 때림
            var ctx = NewBattle(405);
            var e1 = new RuntimeEnemy("E1", "ENE_TEST_HIT8", 50, 8, 0, false);
            var e2 = new RuntimeEnemy("E2", "ENE_TEST_HIT8", 50, 8, 0, false);
            Assert.IsTrue(ctx.Field.PlaceEnemy(e1, SlotPosition.Front, ctx));
            Assert.IsTrue(ctx.Field.PlaceEnemy(e2, SlotPosition.Middle, ctx));
            ctx.Player.CurrentHP = 1;
            ctx.StartPlayerTurn();
            Assert.AreEqual(IntentKind.SingleAttack, ctx.IntentOf(e1));
            Assert.AreEqual(IntentKind.SingleAttack, ctx.IntentOf(e2));
            var sink = new RecordingBattleEventSink();
            ctx.EventSink = sink;
            var outcome = ctx.EndPlayerTurn();
            Assert.AreEqual(BattleOutcome.Defeat, outcome);
            Assert.IsTrue(ctx.IsBattleEnded);
            Assert.AreEqual(BattleState.End, ctx.State);
            var batches = sink.SnapshotBatches();
            CollectionAssert.AreEqual(new[] { "PlayerTurnEnd", "EnemyTurnStart", "EnemyAction" },
                batches.Select(batch => batch.Input.ActionKind).ToArray());
            Assert.AreEqual(JudgmentResultCode.BattleEndedDefeat, batches.Last().ResultCode);
            var sources = batches.Last().Events.Where(record => record.Kind == BattleEventKind.DamageApplied)
                .Select(record => record.ActorEntityId).ToArray();
            CollectionAssert.AreEqual(new[] { e1.EntityId }, sources);
        }

        [Test]
        public void FIX011_04_BattleScreenSession_SystemJuOnEndTurn()
        {
            var data = StageOneBattleSim.Loaded();
            var run = RunFlow.NewRun("FIX011-BSS", 11, "NEC", BattleScreenSession.StartHp,
                BattleScreenSession.NecStartDeck, new[] { BattleScreenSession.StartRelicId }, tutorialEnabled: false);
            var session = BattleScreenSession.Start(run, data);
            int juAfterStart = session.Context.Events.NextJuSequence;
            Assert.GreaterOrEqual(juAfterStart, 1, "진입 시 PlayerTurnStart System JU");

            // 손패에서 소환 없이 턴 종료만 (적 있음)
            Assert.IsTrue(session.TryEndTurn());
            Assert.Greater(session.Context.Events.NextJuSequence, juAfterStart, "턴 종료 경로 단계별 System JU");
            Assert.AreEqual(2, session.Context.Turn);
        }
    }
}
