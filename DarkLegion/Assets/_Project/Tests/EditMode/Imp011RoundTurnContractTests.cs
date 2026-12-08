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
            ctx.StartPlayerTurn(); // r=2: X 초기화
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
    }
}
