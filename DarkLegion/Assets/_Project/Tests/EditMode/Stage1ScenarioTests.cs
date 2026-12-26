using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// `32` §10 1단계 Must/Should Pass 중 코어로 확인할 수 있고 ID가 붙은 테스트가 없던 시나리오.
    /// AI-01·AI-03·CARD-01·REST-01·UPG-01·TUT-01·EVT-02·EVT-03 (저장·화면 쪽 절반은 #46·#47).
    /// </summary>
    [Category("Stage1")]
    public class Stage1ScenarioTests
    {
        private static GameDataLoadResult Data => StageOneBattleSim.Loaded();

        private static RunState Run(long seed = 1, bool tutorial = false) =>
            RunFlow.NewRun("RUN-S1", seed, "NEC", 80, StageOneBattleSim.NecStartDeck, new[] { "REL_BLOOD_CHALICE" }, tutorialEnabled: tutorial);

        private static RuntimeMonster Ally(BattleContext ctx, SlotPosition pos, int hp)
        {
            var m = new RuntimeMonster("A" + pos, "NEC_MON_001", hp, 3, 0, null);
            ctx.State = BattleState.PlayerPhase;
            ctx.Field.TrySummonAlly(m, pos, ctx);
            ctx.Queue.Process();
            return m;
        }

        private static BattleContext EmptyBattle()
        {
            var ctx = new BattleContext(5) { Cards = Data.Cards };
            ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], ctx.Random));
            return ctx;
        }

        // ---------- AI-01 / AI-03 (Should Pass) ----------

        [Test]
        public void AI_01_StandardTargetRules()
        {
            var ctx = EmptyBattle();
            var front = Ally(ctx, SlotPosition.Front, 20);
            var middle = Ally(ctx, SlotPosition.Middle, 5);
            var back = Ally(ctx, SlotPosition.Back, 30);
            Assert.AreEqual(front, EnemyAi.SingleTarget(ctx, "FrontLine"));
            Assert.AreEqual(back, EnemyAi.SingleTarget(ctx, "Back"));
            Assert.AreEqual(middle, EnemyAi.SingleTarget(ctx, "LowestHp"));
            back.Statuses.Apply(StatusType.Taunt, 1, ctx);
            Assert.AreEqual(back, EnemyAi.SingleTarget(ctx, "FrontLine"), "Taunt 우선");
        }

        [Test]
        public void AI_03_NoTargetFallback()
        {
            var ctx = EmptyBattle();
            Assert.AreEqual(ctx.Player, EnemyAi.SingleTarget(ctx, "FrontLine"), "아군 0 → 플레이어 (D-29)");
            var middle = Ally(ctx, SlotPosition.Middle, 10);
            Assert.AreEqual(middle, EnemyAi.SingleTarget(ctx, "FrontLine"), "Front가 비면 앞줄 = Middle");
            Assert.AreEqual(middle, EnemyAi.SingleTarget(ctx, "Back"), "Back이 비면 가장 뒤의 아군");
            var front = Ally(ctx, SlotPosition.Front, 10);
            front.CurrentHP = 0;
            front.Statuses.Apply(StatusType.Shield, 0, ctx);
            ctx.Queue.EnqueueMain(new DamageAction { Target = front, BaseDamage = 99, IsStatusTick = true }); // 사망 처리 대기
            ctx.Queue.Process();
            Assert.AreEqual(middle, EnemyAi.SingleTarget(ctx, "FrontLine"), "죽은 유닛은 고르지 않는다");
        }

        // ---------- CARD-01 ----------

        [Test]
        public void CARD_01_EveryStage1SkillActionAndCursePlaysById()
        {
            foreach (var id in Stage1Scope.Cards.Where(id => Data.Cards.Get(id).Type != CardType.Monster).Concat(new[] { "CUR_003" }))
            {
                var run = RunFlow.NewRun("RUN-C1", 3, "NEC", 80, new[] { id, "NEC_MON_001", "NEC_MON_002" }, new string[0]);
                var ctx = RunBattle.Start(run, Data);
                ctx.StartPlayerTurn();
                ctx.Player.CurrentCrystal = 10;
                var card = ctx.Player.Deck.Hand.First(c => c.CardId == id);
                var mon = ctx.Player.Deck.Hand.First(c => c.CardId == "NEC_MON_001");
                Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(mon, null, SlotPosition.Front));
                ctx.Queue.Process();
                var ally = ctx.Allies[0];
                var enemy = ctx.Enemies[0];
                var other = ctx.Player.Deck.Hand.First(c => c.CardId == "NEC_MON_002");
                PlayResult r;
                switch (id)
                {
                    case "NEC_SKL_001":
                    case "NEC_ACT_001":
                    case "CUR_003": r = ctx.PlayCard(card, ally); break;
                    case "NEC_SKL_003":
                    case "NEC_ACT_004": r = ctx.PlayCard(card, enemy); break;
                    case "NEU_SKL_001": r = ctx.PlayCard(card, ally, SlotPosition.Middle); break;
                    case "NEU_ACT_002": r = ctx.PlayCard(card, null, chosenCard: other); break;
                    case "NEC_SKL_004":
                        ctx.Player.Deck.DiscardFromHand(other);
                        r = ctx.PlayCard(card, null, chosenCard: other);
                        break;
                    default: r = ctx.PlayCard(card, null); break;
                }
                Assert.AreEqual(PlayResult.Ok, r, id);
                ctx.Queue.Process();
                while (ctx.State == BattleState.WaitingDiscard) ctx.ResolveDiscard(ctx.Player.Deck.Hand.First());
            }
        }

        // ---------- TUT-01 (코어 절반) ----------

        [Test]
        public void TUT_01_FirstRunOnly_AfterCompletionNormal()
        {
            var first = Run(tutorial: true);
            var ctx = RunBattle.Start(first, Data);
            Assert.IsTrue(ctx.IsTutorial);
            foreach (var e in ctx.Enemies.ToList()) ctx.Queue.EnqueueMain(new DamageAction { Target = e, BaseDamage = 999, IsStatusTick = true });
            ctx.Queue.Process();
            ctx.EvaluateOutcome();
            RunBattle.Finish(first, ctx);
            Assert.IsTrue(first.TutorialCompleted);
            Assert.IsFalse(RunBattle.Start(first, Data).IsTutorial, "같은 런에서 다시 열어도 일반 전투");
            var second = Run(seed: 2, tutorial: false); // 두 번째 런: meta.TutorialDone = true → tutorialEnabled false
            Assert.IsFalse(RunBattle.Start(second, Data).IsTutorial);
        }
    }
}
