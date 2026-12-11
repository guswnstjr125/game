using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    [Category("Stage1")]
    public class UnitsAndDeckTests
    {
        [Test]
        public void T7_01_DuplicateAndForeignCardsCannotEnterAnotherArea()
        {
            var card = new RuntimeCard(1, "CARD", 0);
            var deck = new RuntimeDeck(new[] { card }, new BattleRandom(1), shuffle: false);
            var other = new RuntimeDeck(System.Array.Empty<RuntimeCard>(), new BattleRandom(1));

            Assert.Throws<System.InvalidOperationException>(() => deck.PlaceOnTop(new[] { card }));
            Assert.Throws<System.InvalidOperationException>(() => deck.AddToHand(new RuntimeCard(1, "OTHER", 0)));
            Assert.Throws<System.InvalidOperationException>(() => other.AddToHand(card));
            CollectionAssert.AreEqual(new[] { card }, deck.Draw(1));
            Assert.Throws<System.NotSupportedException>(() => ((IList<RuntimeCard>)deck.Hand).Clear());
            other.DiscardFromHand(card);
            Assert.IsEmpty(other.DiscardPile);
            Assert.AreEqual(CardZone.Hand, card.Zone);
            Assert.AreEqual(1, deck.TotalCount);
        }

        [Test]
        public void T7_03_DrawRecordsTwoCardsThenRecycleThenThreeCards()
        {
            var battle = new BattleContext(7);
            var cards = Enumerable.Range(1, 8).Select(id => new RuntimeCard(id, "CARD", 0)).ToArray();
            var deck = new RuntimeDeck(cards, battle.Random, shuffle: false);
            battle.Player = new RuntimePlayer("P", 80, deck);
            deck.Draw(6);
            deck.DiscardHand();

            var batch = battle.ExecuteJudgment(new JudgmentInputRecord("Draw"), c => c.Player.Deck.Draw(5));
            var draw = batch.Events.Single(e => e.Kind == BattleEventKind.CardsDrawn);
            Assert.AreEqual(5, draw.DeltaValue);
            Assert.AreEqual(5, draw.AfterValue);
            var steps = batch.Events.Where(e => e.CauseSequence == draw.Sequence).ToArray();
            CollectionAssert.AreEqual(new[] { BattleEventKind.CardMoved, BattleEventKind.CardMoved,
                BattleEventKind.DeckRecycled, BattleEventKind.CardMoved, BattleEventKind.CardMoved,
                BattleEventKind.CardMoved }, steps.Select(e => e.Kind));
            CollectionAssert.AreEqual(new[] { 2, 1 }, deck.Hand.Take(2).Select(c => c.InstanceId));
            Assert.AreEqual(6, steps[2].AfterValue);
            Assert.AreEqual("3,4,6,5,8,7", steps[2].DetailCode, "seed 7");
            CollectionAssert.AreEqual(new[] { 2, 1, 3, 4, 6 }, deck.Hand.Select(c => c.InstanceId), "seed 7");
            Assert.AreEqual(5, battle.Random.ConsumedCount, "seed 7");
            Assert.AreEqual(8, deck.TotalCount);
        }

        [TestCase(0, 5, 0, 0, 0)]
        [TestCase(9, 3, 3, 10, 2)]
        public void T7_04_05_EmptyAndOverflowDrawRecordActualMoves(
            int initialHand, int requested, int actual, int finalHand, int overflow)
        {
            var battle = new BattleContext(8);
            var cards = Enumerable.Range(1, initialHand == 0 ? 0 : 12)
                .Select(id => new RuntimeCard(id, "CARD", 0)).ToArray();
            var deck = new RuntimeDeck(cards, battle.Random, shuffle: false);
            battle.Player = new RuntimePlayer("P", 80, deck);
            deck.Draw(initialHand);

            var batch = battle.ExecuteJudgment(new JudgmentInputRecord("Draw"), c => c.Player.Deck.Draw(requested));
            var draw = batch.Events.Single(e => e.Kind == BattleEventKind.CardsDrawn);
            Assert.AreEqual(requested, draw.DeltaValue);
            Assert.AreEqual(actual, draw.AfterValue);
            Assert.AreEqual(finalHand, deck.Hand.Count);
            Assert.AreEqual(overflow, deck.DiscardPile.Count);
            Assert.AreEqual(overflow, batch.Events.Count(e => e.Kind == BattleEventKind.CardMoved
                && e.ResolutionReason == "HandOverflow"));
            var overflows = batch.Events.Where(e => e.Kind == BattleEventKind.HandOverflow).ToArray();
            CollectionAssert.AreEqual(deck.DiscardPile.Select(c => c.InstanceId), overflows.Select(e => e.CardInstanceId));
            foreach (var eventRecord in overflows)
            {
                var move = batch.Events.Single(e => e.Sequence == eventRecord.Sequence - 1);
                Assert.AreEqual(BattleEventKind.CardMoved, move.Kind);
                Assert.AreEqual(eventRecord.CardInstanceId, move.CardInstanceId);
                Assert.AreEqual(move.Sequence, eventRecord.CauseSequence);
                Assert.AreEqual(draw.RootSequence, eventRecord.RootSequence);
            }
            Assert.AreEqual(80, battle.Player.CurrentHP);
            Assert.AreEqual(0, battle.Random.ConsumedCount);
            Assert.AreEqual(cards.Length, deck.TotalCount);
            if (overflow > 0)
            {
                var rejected = deck.DiscardPile[0];
                var retrieval = battle.ExecuteJudgment(new JudgmentInputRecord("Retrieve"),
                    c => c.Player.Deck.ReturnToHand(rejected));
                Assert.AreEqual(rejected.InstanceId, retrieval.Events.Single(e => e.Kind == BattleEventKind.HandOverflow).CardInstanceId);
                CollectionAssert.AreEqual(new[] { 2, 1 }, deck.DiscardPile.Select(c => c.InstanceId));
            }
        }
        [Test]
        public void DrawRegistersCurseWithItsOwnMoveAsCauseAfterRecordingRecycle()
        {
            var battle = new BattleContext(8) { Cards = new CardCatalog() };
            var curse = new CardDefinition { Id = "CUR_004", Type = CardType.Curse };
            curse.Params["Value1"] = 3;
            battle.Cards.Add(curse);
            var ordinary = new RuntimeCard(1, "CARD", 0);
            var deck = new RuntimeDeck(new[] { ordinary }, battle.Random, shuffle: false);
            battle.Player = new RuntimePlayer("P", 80, deck);
            deck.Draw(1);
            deck.DiscardHand();
            deck.PlaceOnTop(new[] { curse.CreateCard(2, false) });

            var batch = battle.ExecuteJudgment(new JudgmentInputRecord("Draw"), context =>
                context.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "DrawTwo", c => c.Player.Deck.Draw(2))));
            var events = batch.Events.Skip(1).Take(6).ToArray();
            CollectionAssert.AreEqual(new[] { BattleEventKind.ActionExecuted, BattleEventKind.CardsDrawn,
                BattleEventKind.CardMoved, BattleEventKind.DeckRecycled, BattleEventKind.CardMoved,
                BattleEventKind.ActionExecuted }, events.Select(e => e.Kind));
            var drawAction = events[0];
            var draw = events[1];
            var curseMove = events[2];
            var curseEffect = events[5];
            Assert.AreEqual(drawAction.Sequence, draw.CauseSequence);
            Assert.AreEqual(draw.Sequence, curseMove.CauseSequence);
            Assert.AreEqual(2, curseMove.CardInstanceId);
            Assert.AreEqual(curseMove.Sequence, curseEffect.CauseSequence);
            Assert.AreEqual(drawAction.Sequence, curseEffect.RootSequence);
            Assert.AreEqual(77, battle.Player.CurrentHP);
        }

        private static List<RuntimeCard> Cards(int n, int cost = 1)
        {
            return Enumerable.Range(1, n).Select(i => new RuntimeCard(i, "CARD_" + i, cost)).ToList();
        }

        [Test]
        public void StatFinalValue_RoundsHalfUp_AndNeverNegative()
        {
            var atk = new RuntimeStat(10) { MultiplicativeModifier = 0.75f };
            Assert.AreEqual(8, atk.FinalValue); // 7.5 → 8 (0.5 올림)
            var low = new RuntimeStat(2) { AdditiveModifier = -5 };
            Assert.AreEqual(0, low.FinalValue);
        }

        [Test]
        public void FloorScaleTable_MatchesFormula()
        {
            // `04` Floor_Scale 표 (손으로 옮김): (층, 인덱스) → HP, ATK, DEF
            var table = new[]
            {
                (1, 0, 14, 5, 1), (1, 8, 17, 6, 1), (2, 0, 18, 6, 1), (2, 8, 21, 7, 1),
                (3, 0, 22, 7, 1), (3, 8, 26, 8, 2), (4, 0, 26, 8, 2), (4, 8, 31, 9, 2),
                (5, 0, 30, 9, 2), (5, 8, 36, 11, 2),
            };
            foreach (var (floor, idx, hp, atk, def) in table)
            {
                Assert.AreEqual((hp, atk, def), EnemyScaler.Reference(floor, idx), $"floor {floor} index {idx}");
            }
        }

        [Test]
        public void EnemyScaler_NodeFactorOnly_BossFixed()
        {
            // 굶주린 구울 14/5/1 을 1층 노드 5(인덱스 4)에: 14×1.092=15.288→15, 5×1.112=5.56→6, 1×1.108→1
            Assert.AreEqual((15, 6, 1), EnemyScaler.Scale(14, 5, 1, 4, isBoss: false));
            Assert.AreEqual((47, 8, 1), EnemyScaler.Scale(47, 8, 1, 8, isBoss: true));
            Assert.Throws<System.ArgumentOutOfRangeException>(() => EnemyScaler.Scale(14, 5, 1, 9, false));
        }

        [Test]
        public void PlayerDefenseIsZero_PositionDefBonusIsNotAppliedByProductPath()
        {
            // SAFE-010-08: FrontBonusApplies → 위치 DEF 0. 근거 RD04-S07 / T5-21.
            var player = new RuntimePlayer("P", 80, new RuntimeDeck(Cards(0), new BattleRandom(1)));
            Assert.AreEqual(0, player.EffectiveDefense);
            var enemy = new RuntimeEnemy("E1", "ENE_1F_GHO_001", 14, 5, 1, false);
            Assert.AreEqual(0, enemy.PositionDefBonus);
            Assert.AreEqual(1, enemy.EffectiveDefense);
        }

        [Test]
        public void CrystalResetsEachTurn_NoCarryOver_NoCapDuringTurn()
        {
            var p = new RuntimePlayer("P", 80, new RuntimeDeck(Cards(0), new BattleRandom(1)));
            p.ResetCrystalForTurn();
            Assert.AreEqual(3, p.CurrentCrystal);
            p.CurrentCrystal += 4; // 희생 등으로 턴 중 3 초과 가능 (D-30)
            Assert.AreEqual(7, p.CurrentCrystal);
            Assert.IsTrue(p.TrySpendCrystal(2));
            Assert.IsFalse(p.TrySpendCrystal(6));
            p.ResetCrystalForTurn();
            Assert.AreEqual(3, p.CurrentCrystal);
        }

        [Test]
        public void DeathChain_UnitCreatedKilledRemoved_Repeat()
        {
            var ctx = new BattleContext(5);
            ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(Cards(0), ctx.Random));
            for (int round = 0; round < 20; round++)
            {
                var e = new RuntimeEnemy("E" + round, "ENE_1F_GHO_002", 3, 6, 0, false);
                ctx.Enemies.Add(e);
                ctx.Queue.EnqueueMain(new DamageAction { Target = e, BaseDamage = 5 });
                // 같은 대상에게 한 번 더: 이미 IsDead라 무시되어야 한다
                ctx.Queue.EnqueueMain(new DamageAction { Target = e, BaseDamage = 5 });
                ctx.Queue.Process();
                Assert.IsTrue(e.IsDead, "round " + round);
                Assert.AreEqual(0, ctx.Enemies.Count, "round " + round);
            }
            Assert.AreEqual(20, ctx.Graveyard.Count);
            Assert.AreEqual(BattleOutcome.Victory, ctx.EvaluateOutcome());
        }

        [Test]
        public void TeamTargetFilter()
        {
            var ctx = new BattleContext(1);
            var m = new RuntimeMonster("A1", "NEC_MON_001", 10, 3, 1, null);
            var e1 = new RuntimeEnemy("E1", "X", 10, 5, 1, false);
            var e2 = new RuntimeEnemy("E2", "X", 10, 5, 1, false);
            e2.Flags.Untargetable = true;
            ctx.Allies.Add(m);
            ctx.Enemies.Add(e1);
            ctx.Enemies.Add(e2);
            CollectionAssert.AreEqual(new[] { m }, ctx.Targetable(TeamType.Player));
            CollectionAssert.AreEqual(new[] { e1 }, ctx.Targetable(TeamType.Enemy));
        }

        [Test]
        public void DeckDrawShuffleWhenEmpty_AndStopsWhenAllEmpty()
        {
            var deck = new RuntimeDeck(Cards(7), new BattleRandom(11));
            Assert.AreEqual(5, deck.Draw(5).Count);
            deck.EndTurn();
            Assert.AreEqual(5, deck.DiscardPile.Count);
            var second = deck.Draw(5); // 남은 2장 + 버린 5장 섞어서 3장
            Assert.AreEqual(5, second.Count);
            Assert.AreEqual(1, deck.ShuffleCount);
            Assert.AreEqual(7, deck.TotalCount);

            var small = new RuntimeDeck(Cards(3), new BattleRandom(1));
            Assert.AreEqual(3, small.Draw(5).Count, "덱·버린 더미가 다 비면 더 뽑지 않는다");
        }

        [Test]
        public void HAND_01_OverflowGoesToDiscard()
        {
            var deck = new RuntimeDeck(Cards(15), new BattleRandom(2));
            var drawn = deck.Draw(12);
            Assert.AreEqual(10, drawn.Count);
            Assert.AreEqual(10, deck.Hand.Count);
            Assert.AreEqual(2, deck.DiscardPile.Count);
        }

        [Test]
        public void EtherealExhaustsAtTurnEnd_OthersDiscard()
        {
            var cards = Cards(2);
            cards[0].IsEthereal = true;
            var deck = new RuntimeDeck(cards, new BattleRandom(3), shuffle: false);
            deck.Draw(2);
            deck.EndTurn();
            Assert.AreEqual(1, deck.ExhaustPile.Count);
            Assert.IsTrue(deck.ExhaustPile[0].IsEthereal);
            Assert.AreEqual(1, deck.DiscardPile.Count);
        }

        [Test]
        public void MonsterCardStaysOnFieldUntilDeath()
        {
            var ctx = new BattleContext(4);
            var cards = Cards(1);
            ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(cards, ctx.Random));
            ctx.Player.Deck.Draw(1);
            ctx.Player.Deck.MoveAfterUse(cards[0], isMonster: true);
            Assert.AreEqual(CardZone.OnField, cards[0].Zone);
            var m = new RuntimeMonster("A1", cards[0].CardId, 2, 3, 0, cards[0]);
            ctx.Allies.Add(m);
            ctx.Queue.EnqueueMain(new DamageAction { Target = m, BaseDamage = 9 });
            ctx.Queue.Process();
            Assert.AreEqual(CardZone.DiscardPile, cards[0].Zone);
        }

        [Test]
        public void ShuffleIsReproducibleWithSameSeed()
        {
            var a = new RuntimeDeck(Cards(10), new BattleRandom(77)).Draw(5).Select(c => c.InstanceId).ToArray();
            var b = new RuntimeDeck(Cards(10), new BattleRandom(77)).Draw(5).Select(c => c.InstanceId).ToArray();
            CollectionAssert.AreEqual(a, b, "seed 77");
        }
    }
}
