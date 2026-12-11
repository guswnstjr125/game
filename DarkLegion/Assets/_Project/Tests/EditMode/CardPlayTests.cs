using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// 카드 사용 (`10` §3·§4, `08` Cards_Effect·Cards_Upgrade, `09` Monster_Effects, D-20·D-24·D-42·D-61·D-63).
    /// 1단계 스킬·액션 12장과 1단계 몬스터의 소환·사망 효과. 기대값은 문서에서 손으로 계산한다.
    /// </summary>
    [Category("Stage1")]
    public class CardPlayTests
    {
        private BattleContext _ctx;
        private int _nextId;

        [SetUp]
        public void SetUp()
        {
            _ctx = new BattleContext(11);
            _ctx.Cards = StageOneCards.Create();
            _ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], _ctx.Random));
            _ctx.BeginTurn();
            _ctx.Player.ResetCrystalForTurn();
        }

        private RuntimeCard InHand(string cardId, bool upgraded = false)
        {
            // 카드 인스턴스는 정의에서 만든다 (Exhaust·Ethereal·비용은 데이터가 정본)
            var card = _ctx.Cards.Get(cardId).CreateCard(++_nextId, upgraded);
            _ctx.Player.Deck.AddToHand(card);
            return card;
        }

        [Test]
        public void T7_20_24_EchoAfterExhaustCopiesDefinitionCostAndCannotRecur()
        {
            var definition = _ctx.Cards.Get("NEC_SKL_002");
            definition.Echo = definition.Exhaust = definition.Ethereal = true;
            var original = InHand(definition.Id);
            original.Cost = -1;
            var enemy = Enemy(SlotPosition.Front);

            var sink = new KeywordEventSink();
            _ctx.EventSink = sink;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(original, null));
            var use = sink.Last;
            Assert.AreEqual(3, _ctx.Player.CurrentCrystal);
            Assert.AreEqual(CardZone.ExhaustPile, original.Zone);
            Assert.IsEmpty(_ctx.Player.Deck.Hand);
            var reserved = use.Events.Single(e => e.Kind == BattleEventKind.EchoReserved);
            var cardUsed = use.Events.Single(e => e.Kind == BattleEventKind.CardUsed);
            var moved = use.Events.Single(e => e.Kind == BattleEventKind.CardMoved && e.DetailCode == "InUse>ExhaustPile");
            Assert.AreEqual(moved.Sequence + 1, reserved.Sequence);
            Assert.AreEqual(cardUsed.Sequence, moved.CauseSequence);
            Assert.AreEqual(cardUsed.Sequence, reserved.CauseSequence);
            Assert.AreEqual(cardUsed.Sequence, reserved.RootSequence);

            Assert.AreEqual(BattleOutcome.None, _ctx.EndPlayerTurn());
            _ctx.StartPlayerTurn();
            var copy = _ctx.Player.Deck.Hand.Single();
            Assert.AreNotEqual(original.InstanceId, copy.InstanceId);
            Assert.AreEqual(original.InstanceId, copy.EchoOriginalInstanceId);
            Assert.AreEqual(definition.Cost, copy.Cost);
            Assert.IsFalse(copy.HasEcho);
            Assert.IsTrue(copy.ExhaustOnUse && copy.IsEthereal);
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(copy, null));
            _ctx.Queue.Process();
            Assert.AreEqual(CardZone.Removed, copy.Zone);
            Assert.IsFalse(_ctx.Player.Deck.AddToHand(copy));
            Assert.IsFalse(_ctx.Ids.ValidateBattleCardReference(copy.BattleCardId.Value).IsValid);
            Assert.AreEqual(BattleOutcome.None, _ctx.EndPlayerTurn());
            _ctx.StartPlayerTurn();
            Assert.IsEmpty(_ctx.Player.Deck.Hand);
            Assert.IsFalse(enemy.IsDead);
        }

        [TestCase(9, 1)]
        [TestCase(10, 0)]
        public void T7_25_26_EchoReservationsConsumeInOrderEvenAtHandLimit(int handSize, int kept)
        {
            var definition = _ctx.Cards.Get("NEC_SKL_002");
            definition.Echo = true;
            Enemy(SlotPosition.Front);
            var originals = Enumerable.Range(0, 3).Select(_ => InHand(definition.Id)).ToArray();
            foreach (var original in originals)
                Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(original, null));
            _ctx.Queue.Process();
            _ctx.EndPlayerTurn();
            for (int i = 0; i < handSize; i++) InHand("NEC_MON_001");
            var sink = new KeywordEventSink();
            _ctx.EventSink = sink;

            _ctx.StartPlayerTurn();
            var events = sink.Last.Events;
            var executions = events.Where(e => e.Kind == BattleEventKind.EchoExecuted).ToArray();
            Assert.AreEqual(3, executions.Length);
            var created = events.Where(e => e.Kind == BattleEventKind.CardCreated).ToArray();
            Assert.AreEqual(3, created.Select(e => e.CardInstanceId).Distinct().Count());
            CollectionAssert.AreEqual(originals.Select(c => c.InstanceId),
                executions.Select(e => int.Parse(e.DetailCode.Split('>')[0])));
            CollectionAssert.AreEqual(executions.Select(e => e.Sequence), created.Select(e => e.CauseSequence));
            Assert.Less(executions.Last().Sequence, events.Single(e => e.Kind == BattleEventKind.CardsDrawn).Sequence);
            Assert.AreEqual(3 - kept, events.Count(e => e.Kind == BattleEventKind.CardRemoved && e.ResolutionReason == "HandOverflow"));
            var deck = _ctx.Player.Deck;
            var survivingCopies = deck.Hand.Where(c => c.IsTemporary).ToArray();
            Assert.AreEqual(kept, survivingCopies.Length);
            Assert.IsFalse(deck.DiscardPile.Any(c => c.IsTemporary));
            Assert.IsEmpty(deck.ExhaustPile);
            _ctx.StartPlayerTurn();
            _ctx.EndPlayerTurn();
            _ctx.StartPlayerTurn();
            Assert.IsFalse(sink.Last.Events.Any(e => e.Kind == BattleEventKind.EchoExecuted));
            Assert.IsTrue(survivingCopies.All(c => c.Zone == CardZone.Removed));
            Assert.IsFalse(deck.Hand.Any(c => c.IsTemporary));
        }

        private sealed class KeywordEventSink : IBattleEventSink
        {
            public JudgmentEventBatch Last { get; private set; }
            public void OnJudgmentSettled(JudgmentEventBatch batch) => Last = batch;
        }

        [Test]
        public void T7_14_15_ExhaustMonsterStaysLinkedUntilDeathAndIsNotRecycled()
        {
            var definition = _ctx.Cards.Get("NEC_MON_001");
            definition.Exhaust = true;
            var card = InHand(definition.Id);
            var enemy = Enemy(SlotPosition.Front);
            _ctx.Player.CurrentCrystal = 0;
            Assert.AreEqual(PlayResult.NotEnoughCrystal, _ctx.PlayCard(card, null));
            Assert.AreEqual(CardZone.Hand, card.Zone);
            _ctx.Player.ResetCrystalForTurn();
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(card, null));
            _ctx.Queue.Process();
            var linked = _ctx.Allies.Single();
            Assert.AreSame(card, linked.SourceCard);
            Assert.AreEqual(CardZone.OnField, card.Zone);
            var death = _ctx.ExecuteJudgment(new JudgmentInputRecord("Damage"), c =>
                c.Queue.EnqueueMain(new DamageAction { Source = enemy, Target = linked, BaseDamage = 50 }));
            var release = death.Events.Single(e => e.Kind == BattleEventKind.SlotReleased);
            var moved = death.Events.Single(e => e.Kind == BattleEventKind.CardMoved);
            Assert.AreEqual(release.Sequence, moved.CauseSequence);
            Assert.AreEqual("OnField>ExhaustPile", moved.DetailCode);
            Assert.AreEqual(CardZone.ExhaustPile, card.Zone);
            Assert.IsFalse(_ctx.Player.Deck.AddToHand(card));
            Assert.IsEmpty(_ctx.Player.Deck.Draw(1));
        }

        [Test]
        public void T7_17_19_EtherealUsesTheHandAfterTurnEndEffects()
        {
            Enemy(SlotPosition.Front);
            var definition = _ctx.Cards.Get("NEC_SKL_002");
            definition.Ethereal = true;
            var used = InHand(definition.Id);
            var retained = InHand(definition.Id);
            var ordinary = InHand("NEC_MON_001");
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(used, null));
            _ctx.Queue.Process();
            Assert.AreEqual(CardZone.DiscardPile, used.Zone);
            var late = definition.CreateCard(++_nextId, false);
            _ctx.ExecuteJudgment(new JudgmentInputRecord("PlayerTurnEnd"), c =>
            {
                c.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "AddEthereal", next => next.Player.Deck.AddToHand(late)));
                c.EndPlayerPhase();
            });
            CollectionAssert.AreEqual(new[] { retained, late }, _ctx.Player.Deck.ExhaustPile);
            CollectionAssert.AreEqual(new[] { used, ordinary }, _ctx.Player.Deck.DiscardPile);
        }

        [Test]
        public void EchoReservesOnlyAfterChoiceContinuationFinishesAndCanReserveAgainAfterRedraw()
        {
            var definition = _ctx.Cards.Get("NEU_ACT_001");
            definition.Type = CardType.Skill;
            definition.Echo = true;
            var original = InHand(definition.Id);
            var filler = InHand("NEC_MON_001");
            Enemy(SlotPosition.Front);
            var sink = new KeywordEventSink();
            _ctx.EventSink = sink;

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(original, null));
            Assert.AreEqual(CardZone.InUse, original.Zone);
            Assert.IsFalse(sink.Last.Events.Any(e => e.Kind == BattleEventKind.EchoReserved));
            Assert.IsTrue(_ctx.ResolveDiscard(filler));
            Assert.AreEqual(CardZone.DiscardPile, original.Zone);
            Assert.AreEqual(1, sink.Last.Events.Count(e => e.Kind == BattleEventKind.EchoReserved));
            Assert.AreEqual(sink.Last.Events[0].Sequence,
                sink.Last.Events.Single(e => e.Kind == BattleEventKind.EchoReserved).CauseSequence);
            _ctx.EndPlayerTurn();
            _ctx.StartPlayerTurn();
            Assert.IsTrue(_ctx.Player.Deck.Hand.Contains(original));
            Assert.AreEqual(1, _ctx.Player.Deck.Hand.Count(c => c.IsTemporary));
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(original, null));
            Assert.IsTrue(_ctx.ResolveDiscard(filler));
            Assert.AreEqual(1, sink.Last.Events.Count(e => e.Kind == BattleEventKind.EchoReserved));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void T7_26_EchoCopiesAndPendingReservationsAreDiscardedWithTheSession(bool emergency)
        {
            var definition = _ctx.Cards.Get("NEC_SKL_002");
            definition.Echo = definition.Exhaust = true;
            var run = new RunState();
            var runCard = run.AddCard(definition.Id);
            var existing = InHand(definition.Id);
            var next = InHand(definition.Id);
            Enemy(SlotPosition.Front);
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(existing, null));
            _ctx.Queue.Process();
            _ctx.EndPlayerTurn();
            _ctx.Player.Deck.AddToHand(next);
            _ctx.StartPlayerTurn();
            var copy = _ctx.Player.Deck.Hand.Single(c => c.IsTemporary);
            Assert.IsTrue(copy.BattleCardId.HasValue);
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(next, null));
            _ctx.Queue.Process();

            if (emergency)
            {
                var result = _ctx.ExecuteJudgment(new JudgmentInputRecord("Emergency"), c =>
                    c.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "TooDeep", _ => Assert.Fail())
                    { TriggerDepth = BattleLimits.MaxTriggerDepth + 1 }));
                Assert.AreEqual(JudgmentResultCode.EmergencyStopped, result.ResultCode);
                Assert.IsFalse(result.Events.Any(e => e.Kind == BattleEventKind.EchoExecuted || e.Kind == BattleEventKind.CardRemoved));
                Assert.AreEqual(CardZone.Hand, copy.Zone);
                RunBattle.Finish(run, _ctx);
            }
            else
            {
                Assert.AreEqual(BattleAbandonStatus.Accepted, RunBattle.Forfeit(run, _ctx));
            }
            Assert.IsTrue(_ctx.IsSessionClosed);
            Assert.AreEqual(CardZone.Removed, copy.Zone);
            Assert.IsFalse(_ctx.Ids.ValidateBattleCardReference(copy.BattleCardId.Value).IsValid);
            Assert.AreSame(runCard, run.Deck.Single());
            _ctx.StartPlayerTurn();
            Assert.IsFalse(_ctx.Player.Deck.Hand.Any(c => c.IsTemporary));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void T7_21_CopyTargetedByDiscardOrExhaustIsRemoved(bool exhaust)
        {
            var definition = _ctx.Cards.Get("NEC_SKL_002");
            definition.Echo = definition.Exhaust = true;
            var card = InHand(definition.Id);
            Enemy(SlotPosition.Front);
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(card, null));
            _ctx.Queue.Process();
            _ctx.EndPlayerTurn();
            _ctx.StartPlayerTurn();
            var copy = _ctx.Player.Deck.Hand.Single();
            if (exhaust) _ctx.Player.Deck.ExhaustFromHand(copy);
            else _ctx.Player.Deck.DiscardFromHand(copy);
            Assert.AreEqual(CardZone.Removed, copy.Zone);
            Assert.IsEmpty(_ctx.Player.Deck.Draw(1));
            CollectionAssert.AreEqual(new[] { card }, _ctx.Player.Deck.ExhaustPile);
        }

        private RuntimeMonster Ally(string cardId, SlotPosition pos, int hp = 10, bool upgraded = false)
        {
            var card = InHand(cardId, upgraded);
            _ctx.Player.CurrentCrystal += card.Cost;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(card, null, pos), cardId);
            _ctx.Queue.Process();
            var m = (RuntimeMonster)_ctx.Field.At(TeamType.Player, pos);
            m.CurrentHP = hp;
            return m;
        }

        private RuntimeEnemy Enemy(SlotPosition pos, int hp = 30, int def = 0)
        {
            var e = new RuntimeEnemy("E" + (++_nextId), "ENE_TEST", hp, 5, def, false);
            _ctx.Field.PlaceEnemy(e, pos, _ctx);
            return e;
        }

        // ---------- 공통 사용 규칙 ----------

        [Test]
        public void PlayCardCommitsOneJudgmentWithOrderedCostMoveAndEffect()
        {
            var enemy = Enemy(SlotPosition.Front, hp: 50);
            var card = InHand("NEC_SKL_003");
            var sink = new KeywordEventSink();
            _ctx.EventSink = sink;

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(card, enemy));

            Assert.IsNotNull(sink.Last);
            var events = sink.Last.Events;
            var use = events.Single(e => e.Kind == BattleEventKind.CardUsed);
            var cost = events.Single(e => e.Kind == BattleEventKind.CrystalChanged);
            var moves = events.Where(e => e.Kind == BattleEventKind.CardMoved).ToArray();
            var effect = events.First(e => e.Kind == BattleEventKind.StatusChanged);
            Assert.AreEqual(use.Sequence + 1, cost.Sequence);
            Assert.AreEqual(cost.Sequence + 1, moves[0].Sequence);
            Assert.AreEqual("Hand>InUse", moves[0].DetailCode);
            Assert.AreEqual("InUse>DiscardPile", moves[1].DetailCode);
            Assert.Less(effect.Sequence, moves[1].Sequence);
            Assert.AreEqual(use.Sequence, effect.RootSequence);
            Assert.AreEqual(use.Sequence, moves[1].CauseSequence);
            Assert.AreEqual(CardZone.DiscardPile, card.Zone);
        }

        [Test]
        public void T7_30_ChoiceSettlesOnceWithoutRechargingOrRepeatingEcho()
        {
            var definition = _ctx.Cards.Get("NEU_ACT_001");
            definition.Type = CardType.Skill;
            definition.Echo = true;
            definition.Cost = 1;
            var card = InHand(definition.Id);
            var choice = InHand("NEC_MON_001");
            Enemy(SlotPosition.Front);
            var sink = new KeywordEventSink();
            _ctx.EventSink = sink;

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(card, null));
            Assert.AreEqual(JudgmentResultCode.AwaitChoice, sink.Last.ResultCode);
            Assert.AreEqual(1, sink.Last.Events.Count(e => e.Kind == BattleEventKind.CrystalChanged));
            Assert.AreEqual(CardZone.InUse, card.Zone);
            var id = _ctx.ActiveChoice.Id;
            int nextJu = _ctx.Events.NextJuSequence;
            int crystalAfterJu1 = _ctx.Player.CurrentCrystal;
            for (int i = 0; i < 3; i++)
            {
                // UI 닫기·다시 열기: 요청 조회만 반복해도 요청·비용·카드 위치가 그대로다 (RD-07 §8.2).
                Assert.AreEqual(id, _ctx.ActiveChoice.Id);
                Assert.AreEqual(crystalAfterJu1, _ctx.Player.CurrentCrystal);
                Assert.AreEqual(CardZone.InUse, card.Zone);
            }
            Assert.AreEqual(nextJu, _ctx.Events.NextJuSequence);
            Assert.AreEqual(PlayResult.InvalidPhase, _ctx.PlayCard(choice, null));
            Assert.AreEqual(ChoiceSubmissionStatus.InvalidSelection, _ctx.SubmitChoice(id, card).Status);
            Assert.AreEqual(nextJu, _ctx.Events.NextJuSequence);
            Assert.AreEqual(ChoiceSubmissionStatus.Accepted, _ctx.SubmitChoice(id, choice).Status);
            Assert.AreEqual(2, _ctx.Player.CurrentCrystal);
            Assert.AreEqual(CardZone.DiscardPile, card.Zone);
            Assert.IsFalse(sink.Last.Events.Any(e => e.Kind == BattleEventKind.CrystalChanged || e.Kind == BattleEventKind.CardUsed));
            Assert.AreEqual(1, sink.Last.Events.Count(e => e.Kind == BattleEventKind.CardMoved && e.CardInstanceId == card.InstanceId));
            Assert.AreEqual(sink.Last.Events[0].Sequence,
                sink.Last.Events.Single(e => e.Kind == BattleEventKind.EchoReserved).RootSequence);
            int nextEvent = _ctx.Events.NextEventSequence;
            Assert.AreEqual(ChoiceSubmissionStatus.StaleRequest, _ctx.SubmitChoice(id, choice).Status);
            Assert.AreEqual(nextEvent, _ctx.Events.NextEventSequence);
        }

        [Test]
        public void T7_38_ChoiceCardCannotStartInsideSystemTurnJudgment()
        {
            var card = InHand("NEU_ACT_001");
            InHand("NEC_MON_001");
            var batch = _ctx.ExecuteJudgment(new JudgmentInputRecord("PlayerTurnEnd"), c =>
                Assert.AreEqual(PlayResult.InvalidPhase, c.PlayCard(card, null)));
            Assert.AreEqual(JudgmentResultCode.Ok, batch.ResultCode);
            Assert.IsNull(_ctx.ActiveChoice);
            Assert.AreEqual(CardZone.Hand, card.Zone);
            CollectionAssert.AreEqual(new[] { BattleEventKind.JuStarted, BattleEventKind.Settled }, batch.Events.Select(e => e.Kind));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void T7_34_JudgmentStrikeKeepsItsTargetWhenDeadOrUntargetable(bool lethal)
        {
            var formation = Enumerable.Range(1, 5)
                .Select(i => new RuntimeEnemy($"E{i}", "ENE_TEST", i == 1 && lethal ? 3 : 30, 0, 0, false)).ToArray();
            _ctx.InitializeEnemyFormation(formation);
            var target = formation[0];
            var definition = new CardDefinition { Id = "HOL_ACT_001", Type = CardType.Skill, Class = "HOL", Cost = 1 };
            definition.Params["Damage"] = 5;
            definition.Params["ExecuteThreshold"] = 100;
            _ctx.Cards.Add(definition);
            var card = InHand(definition.Id);
            if (!lethal)
                _ctx.Queue.Log += message =>
                {
                    if (message.Contains("execute JudgmentStrike")) target.Flags.Untargetable = true;
                };
            var sink = new KeywordEventSink();
            _ctx.EventSink = sink;
            long rng = _ctx.Random.ConsumedCount;

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(card, target));
            var events = sink.Last.Events;
            var use = events.Single(e => e.Kind == BattleEventKind.CardUsed);
            Assert.AreEqual(target.EntityId, events.Single(e => e.Kind == BattleEventKind.DamageApplied).TargetEntityId);
            var skipped = events.Single(e => e.DetailCode == "InvalidTarget:JudgmentStrike");
            Assert.AreEqual(target.EntityId, skipped.TargetEntityId);
            Assert.AreEqual(use.Sequence, skipped.RootSequence);
            Assert.AreEqual(lethal ? -2 : 25, target.CurrentHP);
            Assert.AreEqual(30, formation[4].CurrentHP);
            Assert.AreEqual(lethal, _ctx.Enemies.Contains(formation[4]));
            Assert.AreEqual(rng, _ctx.Random.ConsumedCount);
        }

        [Test]
        public void InvalidEffectOwnerClassAndForeignChosenCardDoNotStartJudgment()
        {
            var classCard = InHand("NEC_ACT_001");
            _ctx.Cards.Get(classCard.CardId).Class = "ELE";
            var graveRob = InHand("NEC_SKL_004");
            var foreignDeck = new RuntimeDeck(new RuntimeCard[0], new BattleRandom(8));
            var foreign = new RuntimeCard(700, "NEC_MON_001", 1);
            foreignDeck.AddToHand(foreign);
            foreignDeck.DiscardFromHand(foreign);
            var ally = Ally("NEC_MON_001", SlotPosition.Front);
            var before = (_ctx.Player.CurrentCrystal, _ctx.Ids.NextEntitySequence, _ctx.Random.ConsumedCount,
                _ctx.Events.NextJuSequence, _ctx.Events.NextEventSequence, _ctx.Queue.TotalEnqueued);
            Assert.AreEqual(PlayResult.InvalidDefinition, _ctx.PlayCard(classCard, ally));
            Assert.AreEqual(PlayResult.InvalidTarget, _ctx.PlayCard(graveRob, null, chosenCard: foreign));
            Assert.AreEqual(before, (_ctx.Player.CurrentCrystal, _ctx.Ids.NextEntitySequence, _ctx.Random.ConsumedCount,
                _ctx.Events.NextJuSequence, _ctx.Events.NextEventSequence, _ctx.Queue.TotalEnqueued));
            CollectionAssert.AreEqual(new[] { classCard, graveRob }, _ctx.Player.Deck.Hand);
        }

        [TestCase(3)]
        [TestCase(-1)]
        public void T7_06_InvalidOrUnaffordableCostRejectsBeforeEffects(int cost)
        {
            _ctx.Cards.Get("NEC_SKL_003").Cost = cost;
            var card = InHand("NEC_SKL_003");
            var enemy = Enemy(SlotPosition.Front);
            _ctx.Player.CurrentCrystal = 2;
            var before = (_ctx.Random.ConsumedCount, _ctx.Events.NextJuSequence,
                _ctx.Events.NextEventSequence, _ctx.Queue.TotalEnqueued, _ctx.MetaCardsPlayed);

            Assert.AreEqual(PlayResult.NotEnoughCrystal, _ctx.PlayCard(card, enemy));
            Assert.AreEqual(2, _ctx.Player.CurrentCrystal);
            CollectionAssert.AreEqual(new[] { card }, _ctx.Player.Deck.Hand);
            Assert.AreEqual(30, enemy.CurrentHP);
            Assert.AreEqual(before, (_ctx.Random.ConsumedCount, _ctx.Events.NextJuSequence,
                _ctx.Events.NextEventSequence, _ctx.Queue.TotalEnqueued, _ctx.MetaCardsPlayed));
        }

        [TestCase(0, 0, 0, 0)]
        [TestCase(3, 2, 1, 1)]
        public void Crystal_CardPlayChargesOnlyOnce(int initial, int cost, int remaining, int spendEvents)
        {
            _ctx.Cards.Get("NEC_SKL_003").Cost = cost;
            var card = InHand("NEC_SKL_003");
            var enemy = Enemy(SlotPosition.Front);
            _ctx.Player.CurrentCrystal = initial;
            int spends = 0;
            _ctx.Player.CrystalSpent += (_, _) => spends++;

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(card, enemy));
            Assert.AreEqual(PlayResult.NotInHand, _ctx.PlayCard(card, enemy));
            Assert.AreEqual(remaining, _ctx.Player.CurrentCrystal);
            Assert.AreEqual(spendEvents, spends);
            Assert.AreEqual(1, _ctx.MetaCardsPlayed);
        }

        [Test]
        public void Crystal_SpendCallbackCannotReplayCardBeforeItsMove()
        {
            _ctx.Cards.Get("NEC_SKL_003").Cost = 1;
            var card = InHand("NEC_SKL_003");
            var enemy = Enemy(SlotPosition.Front);
            PlayResult? replay = null;
            _ctx.Player.CrystalSpent += (before, _) =>
            {
                if (before == 3) replay = _ctx.PlayCard(card, enemy);
            };

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(card, enemy));
            Assert.AreEqual(PlayResult.InvalidPhase, replay);
            Assert.AreEqual(2, _ctx.Player.CurrentCrystal);
            Assert.AreEqual(1, _ctx.MetaCardsPlayed);
        }

        [Test]
        public void CARD_PlayChecksPhaseCostAndHand()
        {
            var card = InHand("NEC_SKL_003");
            _ctx.Player.CurrentCrystal = 0;
            Assert.AreEqual(PlayResult.NotEnoughCrystal, _ctx.PlayCard(card, Enemy(SlotPosition.Front)));
            Assert.AreEqual(CardZone.Hand, card.Zone);
            _ctx.Player.CurrentCrystal = 3;
            _ctx.State = BattleState.EnemyPhase;
            Assert.AreEqual(PlayResult.InvalidPhase, _ctx.PlayCard(card, _ctx.Enemies[0]));
        }

        [Test]
        public void CARD_02_UnknownCardIdFailsSafely()
        {
            var card = new RuntimeCard(999, "NOPE_000", 0);
            _ctx.Player.Deck.AddToHand(card);
            Assert.AreEqual(PlayResult.UnknownCard, _ctx.PlayCard(card, null));
            Assert.AreEqual(CardZone.Hand, card.Zone);
        }

        [Test]
        public void CARD_WrongTargetRejected_NoCost()
        {
            var ally = Ally("NEC_MON_001", SlotPosition.Front);
            var card = InHand("NEC_SKL_003");
            Assert.AreEqual(PlayResult.InvalidTarget, _ctx.PlayCard(card, ally), "적 대상 카드에 아군");
            Assert.AreEqual(3, _ctx.Player.CurrentCrystal);
        }

        [Test]
        public void SUM_MonsterCardOnFullField_RejectedWithoutCost()
        {
            Ally("NEC_MON_001", SlotPosition.Front);
            Ally("NEC_MON_001", SlotPosition.Middle);
            Ally("NEC_MON_001", SlotPosition.Back);
            Ally("NEC_MON_001", SlotPosition.Extra1);
            var card = InHand("NEC_MON_001");
            var before = _ctx.Allies.ToArray();
            int nextEntity = _ctx.Ids.NextEntitySequence;
            long rng = _ctx.Random.ConsumedCount;
            var batch = _ctx.ExecuteJudgment(new JudgmentInputRecord("RejectFullSummon"), c =>
                Assert.AreEqual(PlayResult.FieldFull, c.PlayCard(card, null)), JudgmentInputKind.Player);
            Assert.AreEqual(3, _ctx.Player.CurrentCrystal, "`09` §3: Cost 미소모");
            Assert.AreEqual(CardZone.Hand, card.Zone, "패는 Hand 유지");
            Assert.AreEqual(nextEntity, _ctx.Ids.NextEntitySequence);
            Assert.AreEqual(rng, _ctx.Random.ConsumedCount);
            CollectionAssert.AreEqual(before, _ctx.Allies);
            CollectionAssert.AreEqual(new[] { BattleEventKind.JuStarted, BattleEventKind.Settled }, batch.Events.Select(e => e.Kind));
        }

        [Test]
        public void RejectedSummonQueueDoesNotSpendCrystalOrMoveCard()
        {
            var card = InHand("NEC_MON_001");
            var noop = new EffectAction(BattleActionType.Trigger, "Pending", _ => Assert.Fail());
            for (int i = 0; i < BattleLimits.MaxQueueCount; i++) _ctx.Queue.EnqueueMain(noop);
            int nextEntity = _ctx.Ids.NextEntitySequence;

            Assert.AreEqual(PlayResult.InvalidPhase, _ctx.PlayCard(card, null));
            Assert.IsFalse(_ctx.Queue.EmergencyStopped);
            Assert.AreEqual(BattleLimits.MaxQueueCount, _ctx.Queue.PendingCount);
            Assert.AreEqual(3, _ctx.Player.CurrentCrystal);
            Assert.AreEqual(CardZone.Hand, card.Zone);
            Assert.AreEqual(SlotPosition.Front, _ctx.Field.AutoAllySlot());
            Assert.AreEqual(nextEntity, _ctx.Ids.NextEntitySequence);
        }

        [Test]
        public void T7_09_11_DeathReturnsCardOnceAndNormalResummonStartsNewLifetime()
        {
            var enemy = Enemy(SlotPosition.Front, hp: 50);
            var card = InHand("NEC_MON_001");
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(card, null));
            _ctx.Queue.Process();
            var first = _ctx.Allies.Single();
            var firstId = first.EntityId.Value;
            first.Attack.AdditiveModifier = 6;
            first.Statuses.Apply(StatusType.Bind, 2, _ctx);
            first.AttacksConsumedThisTurn = 1;

            var death = _ctx.ExecuteJudgment(new JudgmentInputRecord("LethalDamage"), c =>
            {
                c.Queue.EnqueueMain(new DamageAction { Source = enemy, Target = first, BaseDamage = 50 });
                c.Queue.EnqueueMain(new DamageAction { Source = enemy, Target = first, BaseDamage = 50 });
                c.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "DrawAfterDeath", next =>
                {
                    CollectionAssert.AreEqual(new[] { card }, next.Player.Deck.DiscardPile);
                    CollectionAssert.AreEqual(new[] { card }, next.Player.Deck.Draw(1));
                }));
            });
            var release = death.Events.Single(e => e.Kind == BattleEventKind.SlotReleased);
            var move = death.Events.Single(e => e.Kind == BattleEventKind.CardMoved && e.DetailCode == "OnField>DiscardPile");
            Assert.AreEqual(release.Sequence + 1, move.Sequence);
            Assert.AreEqual(release.Sequence, move.CauseSequence);
            Assert.AreEqual(card.InstanceId, move.CardInstanceId);
            Assert.AreEqual("OnField>DiscardPile", move.DetailCode);
            Assert.Less(move.Sequence, death.Events.Single(e => e.Kind == BattleEventKind.DeckRecycled).Sequence);
            CollectionAssert.AreEqual(new[] { card }, _ctx.Player.Deck.Hand);
            _ctx.Player.ResetCrystalForTurn();
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(card, null));
            _ctx.Queue.Process();
            var second = _ctx.Allies.Single(a => !a.IsDead);
            Assert.AreSame(card, second.SourceCard);
            Assert.AreNotEqual(firstId, second.EntityId.Value);
            Assert.IsFalse(_ctx.Ids.ValidateEntityReference(firstId, requireTargetable: true).IsValid);
            Assert.AreEqual(AttackRejection.InvalidAttacker, _ctx.TryAttack(first, enemy).Rejection);
            Assert.AreEqual(10, second.CurrentHP);
            Assert.AreEqual(3, second.Attack.FinalValue);
            Assert.IsFalse(second.Statuses.Has(StatusType.Bind));
            Assert.AreEqual(0, second.AttacksConsumedThisTurn);
            Assert.AreEqual(AttackRejection.NotEligibleThisRound, _ctx.TryAttack(second, enemy).Rejection);
        }

        [Test]
        public void EnemyAttackCannotUseAnotherBattlesSummonedTarget()
        {
            var foreign = Ally("NEC_MON_001", SlotPosition.Front);
            var battle = new BattleContext(23);
            battle.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], battle.Random));
            var enemy = new RuntimeEnemy("E", "ENE_TEST", 30, 5, 0, false);
            Assert.IsTrue(battle.Field.PlaceEnemy(enemy, SlotPosition.Front, battle));

            var batch = battle.ExecuteJudgment(new JudgmentInputRecord("EnemyAttack"), c =>
                EnemyAi.Execute(c, enemy, new EnemyActionDef { ActionType = "Attack", Value = 1 }, foreign, null));

            Assert.AreEqual(10, foreign.CurrentHP);
            Assert.AreEqual(30, enemy.CurrentHP);
            Assert.IsFalse(batch.Events.Any(e => e.Kind == BattleEventKind.DamageApplied));
        }

        [Test]
        public void T8_39_NormalResummonRunsExistingOnSummonAgain()
        {
            var definition = new CardDefinition { Id = "NEC_MON_012", Type = CardType.Monster, Cost = 1, Hp = 8, Atk = 2 };
            definition.MonsterEffectValues["OnSummon/SummonToken:Skeleton"] = 1;
            _ctx.Cards.Add(definition);
            var enemy = Enemy(SlotPosition.Front, hp: 50);
            var card = InHand(definition.Id);
            var first = _ctx.ExecuteJudgment(new JudgmentInputRecord("Summon"), c =>
                Assert.AreEqual(PlayResult.Ok, c.PlayCard(card, null)), JudgmentInputKind.Player);
            var monster = _ctx.Allies.Single(a => !a.IsToken);
            _ctx.ExecuteJudgment(new JudgmentInputRecord("LethalDamage"), c =>
                c.Queue.EnqueueMain(new DamageAction { Source = enemy, Target = monster, BaseDamage = 50 }));
            CollectionAssert.AreEqual(new[] { card }, _ctx.Player.Deck.Draw(1));

            var second = _ctx.ExecuteJudgment(new JudgmentInputRecord("Resummon"), c =>
                Assert.AreEqual(PlayResult.Ok, c.PlayCard(card, null)), JudgmentInputKind.Player);
            Assert.AreEqual(1, first.Events.Single(e => e.Kind == BattleEventKind.TokensCreated).AfterValue);
            var result = second.Events.Single(e => e.Kind == BattleEventKind.TokensCreated);
            var effect = second.Events.Single(e => e.Sequence == result.CauseSequence);
            Assert.AreEqual("SummonSkeletons", effect.DetailCode);
            Assert.AreEqual(1, result.AfterValue);
            Assert.AreEqual(2, _ctx.Allies.Count(a => a.IsToken));
            Assert.AreNotEqual(monster.EntityId, _ctx.Allies.Single(a => !a.IsToken).EntityId);
        }

        [Test]
        public void SUM_MonsterCardSummonsWithCardStats_CardStaysOnField()
        {
            var card = InHand("NEC_MON_001");
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(card, null, SlotPosition.Front));
            Assert.AreEqual(PlayResult.NotInHand, _ctx.PlayCard(card, null, SlotPosition.Middle));
            _ctx.Queue.Process();
            var m = (RuntimeMonster)_ctx.Field.At(TeamType.Player, SlotPosition.Front);
            Assert.AreSame(card, m.SourceCard);
            Assert.AreEqual(1, _ctx.Allies.Count);
            Assert.AreEqual(10, m.MaxHP.FinalValue);  // 뼈 병사 10/3/1 (`08`)
            Assert.AreEqual(3, m.Attack.FinalValue);
            Assert.AreEqual(1, m.Defense.FinalValue);
            Assert.AreEqual(2, _ctx.Player.CurrentCrystal);
            Assert.AreEqual(CardZone.OnField, card.Zone);
        }

        // ---------- 스킬 6장 ----------

        [Test]
        public void NEC_SKL_001_SoulExtract_DrawsWhenTargetDiesThisTurn_IncludingSacrifice()
        {
            for (int i = 0; i < 5; i++) _ctx.Player.Deck.AddToHand(new RuntimeCard(500 + i, "FILLER", 0));
            _ctx.Player.Deck.EndTurn(); // 버린 더미 5장 → 드로우할 카드
            var ally = Ally("NEC_MON_001", SlotPosition.Front);
            var hand = _ctx.Player.Deck.Hand.Count;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(InHand("NEC_SKL_001"), ally));
            _ctx.Queue.Process();
            Assert.AreEqual(hand, _ctx.Player.Deck.Hand.Count, "아직 안 죽음");
            Assert.AreEqual(PlayResult.Ok, SacrificeTestSupport.SacrificeByBloodRite(_ctx, ally)); // 카드 JU 희생 (RD08-S01)
            Assert.AreEqual(hand + 2, _ctx.Player.Deck.Hand.Count, "희생 사망도 발동 (D-42)");
        }

        [Test]
        public void NEC_SKL_001_SoulExtract_ExpiresAtTurnEnd()
        {
            var ally = Ally("NEC_MON_001", SlotPosition.Front);
            _ctx.PlayCard(InHand("NEC_SKL_001"), ally);
            _ctx.Queue.Process();
            _ctx.EndTurn();
            _ctx.BeginTurn();
            _ctx.Player.ResetCrystalForTurn();
            int discard = _ctx.Player.Deck.DiscardPile.Count;
            Assert.AreEqual(PlayResult.Ok, SacrificeTestSupport.SacrificeByBloodRite(_ctx, ally)); // 카드 JU 희생 (RD08-S01)
            Assert.AreEqual(0, _ctx.Player.Deck.Hand.Count, "지난 턴 지정은 효과 없음");
        }

        [Test]
        public void NEC_SKL_002_DarkBarrier_Shield3All_Front5()
        {
            var front = Ally("NEC_MON_001", SlotPosition.Front);
            var back = Ally("NEC_MON_001", SlotPosition.Back);
            _ctx.PlayCard(InHand("NEC_SKL_002"), null);
            _ctx.Queue.Process();
            Assert.AreEqual(5, front.Shield);
            Assert.AreEqual(3, back.Shield);
        }

        [Test]
        public void NEC_SKL_003_DecayTouch_Poison3Weak2()
        {
            var e = Enemy(SlotPosition.Front);
            _ctx.PlayCard(InHand("NEC_SKL_003"), e);
            _ctx.Queue.Process();
            Assert.AreEqual(3, e.Statuses.Stacks(StatusType.Poison));
            Assert.AreEqual(2, e.Statuses.Stacks(StatusType.Weak));
        }

        [Test]
        public void NEC_SKL_004_GraveRob_MonsterFromDiscardToHand()
        {
            var monster = new RuntimeCard(700, "NEC_MON_001", 1);
            _ctx.Player.Deck.AddToHand(monster);
            _ctx.Player.Deck.EndTurn();
            Assert.AreEqual(CardZone.DiscardPile, monster.Zone);
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(InHand("NEC_SKL_004"), null, chosenCard: monster));
            _ctx.Queue.Process();
            Assert.AreEqual(CardZone.Hand, monster.Zone);
        }

        [Test]
        public void NEU_SKL_001_QuickCommand_MovesToAdjacentEmpty_AndGrantsExtraAction()
        {
            var m = Ally("NEC_MON_001", SlotPosition.Front);
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(InHand("NEU_SKL_001"), m, SlotPosition.Middle));
            _ctx.Queue.Process();
            Assert.AreEqual(SlotPosition.Middle, _ctx.Field.PositionOf(m));
            Assert.AreEqual(0, m.PositionDefBonus, "Front를 떠나면 DEF 보너스 없음");
            Assert.AreEqual(1, m.ExtraActionsThisTurn);
        }

        [Test]
        public void NEU_SKL_002_Reorganize_DiscardHandDrawSame()
        {
            for (int i = 0; i < 6; i++) _ctx.Player.Deck.AddToHand(new RuntimeCard(600 + i, "FILLER", 0));
            _ctx.Player.Deck.EndTurn();
            _ctx.Player.Deck.AddToHand(new RuntimeCard(610, "FILLER", 0));
            _ctx.Player.Deck.AddToHand(new RuntimeCard(611, "FILLER", 0));
            _ctx.PlayCard(InHand("NEU_SKL_002"), null);
            _ctx.Queue.Process();
            Assert.AreEqual(2, _ctx.Player.Deck.Hand.Count, "재정비 자신을 뺀 손패 2장 → 2장 드로우");
            Assert.IsFalse(_ctx.Player.Deck.Hand.Any(c => c.InstanceId == 610 || c.InstanceId == 611) && _ctx.Player.Deck.ShuffleCount == 0);
        }

        // ---------- 액션 6장 ----------

        [Test]
        public void NEC_ACT_001_BloodRite_SacrificePlusBonus1_Exhaust()
        {
            var m = Ally("NEC_MON_001", SlotPosition.Front);
            var card = InHand("NEC_ACT_001");
            _ctx.PlayCard(card, m);
            _ctx.Queue.Process();
            // Ally()가 소환 비용을 채워 주므로 시작 3 그대로. 3 − 카드 1 + 보너스 1 = 3 (D-20).
            // IMP-024A: 희생 Lv1 +1은 RD08-D06으로 제거 (기존 4). 보너스는 카드 개별 보상이라 남는다.
            Assert.AreEqual(3, _ctx.Player.CurrentCrystal);
            Assert.IsTrue(m.IsDead);
            Assert.AreEqual(CardZone.ExhaustPile, card.Zone, "D-24");
        }

        [Test]
        public void NEC_ACT_001_Upgraded_Bonus2()
        {
            var m = Ally("NEC_MON_001", SlotPosition.Front);
            _ctx.PlayCard(InHand("NEC_ACT_001", upgraded: true), m);
            _ctx.Queue.Process();
            Assert.AreEqual(4, _ctx.Player.CurrentCrystal, "3 − 1 + 보너스 2 (희생 +1은 RD08-D06으로 제거, 기존 5)");
        }

        [TestCase(1, 3)]
        [TestCase(3, 1)]
        [TestCase(4, 0)]
        public void T7_35_T8_15_TokenCardRecordsRequestedAndActualPlacements(int occupied, int expected)
        {
            var card = InHand("NEC_ACT_002");
            var batch = _ctx.ExecuteJudgment(new JudgmentInputRecord("TokenWithReservedSlots"), c =>
            {
                for (int i = 0; i < occupied; i++)
                {
                    var pending = MonsterFactory.Token(4, 2, 0);
                    Assert.AreEqual(SummonResult.Placed, c.Field.TrySummonAlly(pending, (SlotPosition)i, c));
                }
                Assert.IsEmpty(c.Allies, "일반 소환이 배치 전에 슬롯을 예약한다");
                c.Player.ResetCrystalForTurn();
                Assert.AreEqual(PlayResult.Ok, c.PlayCard(card, null));
            }, JudgmentInputKind.Player);

            var tokens = _ctx.Allies.Where(a => a.IsToken && (int)_ctx.Field.PositionOf(a).Value >= occupied).ToArray();
            Assert.AreEqual(expected, tokens.Length);
            CollectionAssert.AreEqual(Enumerable.Range(occupied, expected).Select(i => (SlotPosition?)i),
                tokens.Select(t => _ctx.Field.PositionOf(t)));
            Assert.AreEqual(expected, tokens.Select(t => t.EntityId.Value).Distinct().Count());
            Assert.IsTrue(tokens.All(t => t.SourceCard == null && t.SpawnRound == _ctx.Round));
            var result = batch.Events.Single(e => e.Kind == BattleEventKind.TokensCreated);
            Assert.AreEqual(3, result.DeltaValue);
            Assert.AreEqual(expected, result.AfterValue);
            Assert.AreEqual(card.InstanceId, result.CardInstanceId);
            Assert.AreEqual($"TOKEN_SKELETON:{string.Join(",", tokens.Select(t => t.EntityId.Value))}", result.DetailCode);
            Assert.AreEqual(1, _ctx.Player.CurrentCrystal);
            Assert.AreEqual(CardZone.ExhaustPile, card.Zone);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void T8_16_SummonedMonsterCountersBeforeItsFirstDirectAttack(bool token)
        {
            var enemy = Enemy(SlotPosition.Front, hp: 50);
            var card = InHand(token ? "NEC_ACT_002" : "NEC_MON_001");
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(card, null));
            _ctx.Queue.Process();
            var unit = (RuntimeMonster)_ctx.Field.At(TeamType.Player, SlotPosition.Front);
            Assert.AreEqual(_ctx.Round, unit.SpawnRound);
            Assert.AreEqual(AttackRejection.NotEligibleThisRound, _ctx.TryAttack(unit, enemy).Rejection);
            unit.Statuses.Apply(StatusType.Bind, 1, _ctx);
            Assert.IsFalse(unit.Statuses.CanDirectAttack);
            var incoming = _ctx.ExecuteJudgment(new JudgmentInputRecord("EnemyAttack"), c =>
                EnemyAi.Execute(c, enemy, new EnemyActionDef { ActionType = "Attack", Value = 0.2 }, unit, null));
            var counter = incoming.Events.Single(e => e.Kind == BattleEventKind.DamageApplied && e.Source == BattleEventSource.Counter);
            Assert.AreEqual(unit.EntityId, counter.ActorEntityId);
            Assert.AreEqual(token ? 48 : 47, enemy.CurrentHP);
            Assert.AreEqual(0, unit.AttacksConsumedThisTurn);

            int round = _ctx.Round;
            Assert.AreEqual(BattleOutcome.None, _ctx.EndPlayerTurn());
            _ctx.StartPlayerTurn();
            Assert.AreEqual(round + 1, _ctx.Round);
            Assert.IsTrue(unit.Statuses.CanDirectAttack);
            Assert.IsTrue(_ctx.TryAttack(unit, enemy).Accepted);
        }

        [Test]
        public void T7_10_TokenDeathReleasesSlotWithoutMovingOrCreatingCard()
        {
            var enemy = Enemy(SlotPosition.Front, hp: 50);
            var card = InHand("NEC_ACT_002");
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(card, null));
            _ctx.Queue.Process();
            var token = (RuntimeMonster)_ctx.Field.At(TeamType.Player, SlotPosition.Front);
            var batch = _ctx.ExecuteJudgment(new JudgmentInputRecord("LethalDamage"), c =>
                c.Queue.EnqueueMain(new DamageAction { Source = enemy, Target = token, BaseDamage = 50 }));

            Assert.AreEqual(token.EntityId, batch.Events.Single(e => e.Kind == BattleEventKind.SlotReleased).TargetEntityId);
            Assert.IsFalse(batch.Events.Any(e => e.Kind == BattleEventKind.CardMoved));
            Assert.IsFalse(_ctx.Ids.ValidateEntityReference(token.EntityId.Value).IsValid);
            Assert.IsFalse(_ctx.Graveyard.Contains(token));
            Assert.AreEqual(1, _ctx.Player.Deck.TotalCount);
            CollectionAssert.AreEqual(new[] { card }, _ctx.Player.Deck.ExhaustPile);
        }

        [Test]
        public void NEC_ACT_002_UndeadArmy_ThreeSkeletons_FitWhatFits()
        {
            Ally("NEC_MON_001", SlotPosition.Front);
            _ctx.Player.CurrentCrystal = 3;
            var card = InHand("NEC_ACT_002");
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(card, null));
            _ctx.Queue.Process();
            var tokens = _ctx.Allies.Where(a => a.IsToken).ToList();
            // SAFE-010-08: 3칸→4칸. Front 1 점유 시 빈 칸 3 → 토큰 3 (카드 상한). 근거 RD04-S01.
            Assert.AreEqual(3, tokens.Count, "빈 칸 3개만큼 (D-63, 4슬롯)");
            Assert.AreEqual(4, tokens[0].MaxHP.FinalValue);
            Assert.AreEqual(2, tokens[0].Attack.FinalValue);
            Assert.AreEqual(CardZone.ExhaustPile, card.Zone);
            Assert.AreEqual(BattleState.PlayerPhase, _ctx.State, "남는 토큰은 사라지고 교체 대기로 가지 않는다 (D-63)");
        }

        [Test]
        public void NEC_ACT_002_UndeadArmy_FullField_NoTokens_NoReplaceWait()
        {
            Ally("NEC_MON_001", SlotPosition.Front);
            Ally("NEC_MON_001", SlotPosition.Middle);
            Ally("NEC_MON_001", SlotPosition.Back);
            Ally("NEC_MON_001", SlotPosition.Extra1);
            _ctx.Player.CurrentCrystal = 2;
            var card = InHand("NEC_ACT_002");
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(card, null));
            _ctx.Queue.Process();
            Assert.AreEqual(0, _ctx.Allies.Count(a => a.IsToken), "빈 칸 0개 → 토큰 0 (D-63)");
            Assert.AreEqual(4, _ctx.Allies.Count(a => !a.IsDead), "교체로 아군이 죽지 않는다");
            Assert.AreEqual(BattleState.PlayerPhase, _ctx.State, "교체 선택은 토큰 1개 소환일 때만 (D-63)");
        }

        [Test]
        public void NEC_ACT_003_DeathWhirl_EachAllyHitsOppositeEnemyForItsHp()
        {
            var a1 = Ally("NEC_MON_001", SlotPosition.Front, hp: 7);
            var a2 = Ally("NEC_MON_001", SlotPosition.Back, hp: 4);
            _ctx.Player.CurrentCrystal = 3;
            var front = Enemy(SlotPosition.Front, hp: 30, def: 1);
            var back = Enemy(SlotPosition.Back, hp: 30, def: 0);
            _ctx.PlayCard(InHand("NEC_ACT_003"), null);
            _ctx.Queue.Process();
            // 카드 피해 D-01: Front 적 DEF 1 + 0 = 1 → 7 − 1 = 6. Back 적 4 − 0 = 4 (T5-21)
            Assert.AreEqual(24, front.CurrentHP);
            Assert.AreEqual(26, back.CurrentHP);
        }

        [Test]
        public void NEC_ACT_004_LifeDrain_15Damage_HealLowestHalf()
        {
            var hurt = Ally("NEC_MON_001", SlotPosition.Front, hp: 2);
            Ally("NEC_MON_001", SlotPosition.Back, hp: 9);
            _ctx.Player.CurrentCrystal = 3;
            var e = Enemy(SlotPosition.Back, hp: 30, def: 0);
            _ctx.PlayCard(InHand("NEC_ACT_004"), e);
            _ctx.Queue.Process();
            Assert.AreEqual(15, e.CurrentHP);
            Assert.AreEqual(9, hurt.CurrentHP, "2 + floor(15 × 0.5)=7, 최대 HP 10 이하");
        }

        [Test]
        public void T7_33_OrdinarySkillCannotDrawItsOwnInstance()
        {
            var ally = Ally("NEC_MON_001", SlotPosition.Front);
            var definition = new CardDefinition { Id = "BEA_SKL_003", Type = CardType.Skill, Cost = 1 };
            definition.Params["Draw"] = 1;
            _ctx.Cards.Add(definition);
            var card = InHand("BEA_SKL_003");

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(card, ally));
            _ctx.Queue.Process();

            Assert.IsEmpty(_ctx.Player.Deck.Hand);
            CollectionAssert.AreEqual(new[] { card }, _ctx.Player.Deck.DiscardPile);
            Assert.AreEqual(0, _ctx.Player.Deck.ShuffleCount);
        }

        [Test]
        public void CardInUseStaysOutOfRecycleThroughChoiceAndNestedProcessing()
        {
            var ally = Ally("NEC_MON_001", SlotPosition.Front);
            _ctx.Cards.Add(new CardDefinition { Id = "BEA_SKL_003", Type = CardType.Skill, Cost = 1 });
            var card = InHand("BEA_SKL_003");
            var deck = _ctx.Player.Deck;

            var opening = _ctx.ExecuteJudgment(new JudgmentInputRecord("PlayCard"), battle =>
            {
                Assert.AreEqual(PlayResult.Ok, battle.PlayCard(card, ally));
                battle.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "Choose", context =>
                {
                    context.Queue.Process();
                    Assert.AreEqual(CardZone.InUse, card.Zone);
                    Assert.IsTrue(context.RequestChoice<int>(value => value == 1, (next, _) =>
                    {
                        next.Queue.Process();
                        Assert.AreEqual(CardZone.InUse, card.Zone);
                        next.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "DrawAfterChoice", resumed =>
                            Assert.IsEmpty(resumed.Player.Deck.Draw(1))));
                    }));
                }));
            }, JudgmentInputKind.Player);

            Assert.AreEqual(JudgmentResultCode.AwaitChoice, opening.ResultCode);
            Assert.AreEqual(CardZone.InUse, card.Zone);
            Assert.AreEqual(ChoiceSubmissionStatus.Accepted, _ctx.SubmitChoice(_ctx.ActiveChoice.Id, 1).Status);
            Assert.AreEqual(CardZone.DiscardPile, card.Zone);
            Assert.AreEqual(0, deck.ShuffleCount);
        }

        [TestCase(false, JudgmentResultCode.BattleEndedDefeat, CardZone.DiscardPile)]
        [TestCase(true, JudgmentResultCode.EmergencyStopped, CardZone.InUse)]
        public void ChoiceCannotOverrideNormalOrEmergencyBattleEnd(
            bool emergency, JudgmentResultCode result, CardZone finalZone)
        {
            var ally = Ally("NEC_MON_001", SlotPosition.Front);
            _ctx.Cards.Add(new CardDefinition { Id = "BEA_SKL_003", Type = CardType.Skill, Cost = 1 });
            var card = InHand("BEA_SKL_003");
            var batch = _ctx.ExecuteJudgment(new JudgmentInputRecord("PlayCard"), battle =>
            {
                Assert.AreEqual(PlayResult.Ok, battle.PlayCard(card, ally));
                battle.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "Choose", context =>
                {
                    Assert.IsTrue(context.RequestChoice<int>(_ => true, (_, __) => Assert.Fail()));
                    if (emergency)
                        context.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "TooDeep", _ => Assert.Fail())
                        { TriggerDepth = BattleLimits.MaxTriggerDepth + 1 });
                    else
                        context.Player.CurrentHP = 0;
                }));
            }, JudgmentInputKind.Player);

            Assert.AreEqual(result, batch.ResultCode);
            Assert.IsNull(_ctx.ActiveChoice);
            Assert.AreEqual(finalZone, card.Zone);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void NEU_ACT_001_Opportunity_CannotDrawItsOwnInstance(bool upgraded)
        {
            var deck = _ctx.Player.Deck;
            var filler = InHand("NEU_MON_003");
            deck.DiscardFromHand(filler);
            var opportunity = InHand("NEU_ACT_001", upgraded);

            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(opportunity, null));
            _ctx.Queue.Process();

            CollectionAssert.AreEqual(new[] { filler }, deck.Hand);
            Assert.AreEqual(1, deck.ShuffleCount);
            Assert.IsTrue(_ctx.ResolveDiscard(filler));
        }

        // IMP-024A: 파편 희생 +1(D-04)은 RD08-D06으로 제거되어 Crystal은 시작값 3 그대로다 (기존 5·6).
        // 반복 횟수 제한은 실제 희생 수(MetaSacrifices = copies + 1)로 계속 확인한다.
        [TestCase(1, 3)]
        [TestCase(2, 3)]
        public void NEU_ACT_001_Opportunity_CannotLoopShardSacrifices(int copies, int expectedCrystal)
        {
            var deck = _ctx.Player.Deck;
            var filler = InHand("NEU_MON_003");
            var shard = InHand("NEU_MON_001");
            for (int i = 0; i < copies; i++) InHand("NEU_ACT_001", upgraded: true);
            deck.DiscardFromHand(filler);

            SacrificeShard();
            for (int attempt = 0; attempt < 4; attempt++)
            {
                var opportunity = deck.Hand.FirstOrDefault(c => c.CardId == "NEU_ACT_001");
                if (opportunity == null) break;

                Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(opportunity, null));
                _ctx.Queue.Process();
                Assert.IsTrue(_ctx.ResolveDiscard(filler));
                SacrificeShard();
            }

            Assert.AreEqual(expectedCrystal, _ctx.Player.CurrentCrystal);
            Assert.AreEqual(copies + 1, _ctx.MetaSacrifices, "기회 포착 장수만큼만 파편을 다시 쓴다");
            Assert.AreEqual(CardZone.DiscardPile, shard.Zone);
            Assert.AreEqual(copies + 2, deck.TotalCount);
            Assert.AreEqual(0, deck.Draw(5).Count(c => c.CardId == "NEU_ACT_001"));

            _ctx.EndTurn();
            _ctx.BeginTurn();
            deck.Draw(5);
            Assert.AreEqual(copies, deck.Hand.Count(c => c.CardId == "NEU_ACT_001"));

            void SacrificeShard()
            {
                Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(shard, null, SlotPosition.Front));
                _ctx.Queue.Process();
                var monster = (RuntimeMonster)_ctx.Field.At(TeamType.Player, SlotPosition.Front);
                SacrificeTestSupport.SacrificeByEffect(_ctx, monster); // 효과 희생 (RD08-S11)
                Assert.IsTrue(monster.IsDead);
            }
        }

        [Test]
        public void NEU_ACT_001_Opportunity_Draw2ThenDiscardChosen()
        {
            for (int i = 0; i < 4; i++) _ctx.Player.Deck.AddToHand(new RuntimeCard(800 + i, "FILLER", 0));
            _ctx.Player.Deck.EndTurn();
            var keep = new RuntimeCard(900, "FILLER", 0);
            _ctx.Player.Deck.AddToHand(keep);
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(InHand("NEU_ACT_001"), null));
            _ctx.Queue.Process();
            Assert.AreEqual(3, _ctx.Player.Deck.Hand.Count, "1 + 2 드로우");
            Assert.AreEqual(BattleState.WaitingDiscard, _ctx.State, "드로우 뒤에 버릴 카드를 고른다 (D-63)");
            var drawn = _ctx.Player.Deck.Hand.First(c => c != keep);
            Assert.IsTrue(_ctx.ResolveDiscard(drawn), "방금 뽑은 카드도 고를 수 있다");
            Assert.AreEqual(CardZone.DiscardPile, drawn.Zone);
            Assert.AreEqual(2, _ctx.Player.Deck.Hand.Count);
            Assert.AreEqual(BattleState.PlayerPhase, _ctx.State);
        }

        [Test]
        public void NEU_ACT_002_Alchemy_BanishMonsterGainCostTimesTwo()
        {
            var golem = new RuntimeCard(950, "NEC_MON_001", 1);
            _ctx.Player.Deck.AddToHand(golem);
            var card = InHand("NEU_ACT_002");
            _ctx.PlayCard(card, null, chosenCard: golem);
            _ctx.Queue.Process();
            // 3 − 2 + 1×2 = 3
            Assert.AreEqual(3, _ctx.Player.CurrentCrystal);
            Assert.AreEqual(CardZone.ExhaustPile, golem.Zone);
            Assert.AreEqual(CardZone.ExhaustPile, card.Zone);
        }

        // ---------- 1단계 몬스터 효과 ----------

        [Test]
        public void NEC_MON_003_CursedSkeleton_OnSummonPoison1RandomEnemy()
        {
            var e = Enemy(SlotPosition.Front);
            Ally("NEC_MON_003", SlotPosition.Back);
            Assert.AreEqual(1, e.Statuses.Stacks(StatusType.Poison));
        }

        [Test]
        public void NEC_MON_002_HungryGhoul_OnDeathHealsRandomAlly3()
        {
            var ghoul = Ally("NEC_MON_002", SlotPosition.Front, hp: 5);
            var other = Ally("NEC_MON_001", SlotPosition.Back, hp: 4);
            Assert.AreEqual(PlayResult.Ok, SacrificeTestSupport.SacrificeByBloodRite(_ctx, ghoul)); // 희생도 사망 효과 발동 (RD08-D02)
            Assert.AreEqual(7, other.CurrentHP);
        }

        [Test]
        public void NEC_MON_005_Wraith_AtkPlus1PerAllyDeath_Max4()
        {
            var wraith = Ally("NEC_MON_005", SlotPosition.Back);
            int baseAtk = wraith.Attack.FinalValue;
            for (int i = 0; i < 6; i++)
            {
                _ctx.Player.CurrentCrystal = 3;
                var m = Ally("NEU_MON_001", SlotPosition.Front);
                Assert.AreEqual(PlayResult.Ok, SacrificeTestSupport.SacrificeByBloodRite(_ctx, m));
            }
            Assert.AreEqual(baseAtk + 4, wraith.Attack.FinalValue);
        }

        [Test]
        public void NEU_MON_004_SupplyWagon_OnSummonDraw1_AndSoulbound()
        {
            _ctx.Player.Deck.AddToHand(new RuntimeCard(990, "FILLER", 0));
            _ctx.Player.Deck.EndTurn();
            var wagon = Ally("NEU_MON_004", SlotPosition.Back);
            Assert.AreEqual(1, _ctx.Player.Deck.Hand.Count);
            Assert.AreEqual(PlayResult.InvalidTarget, SacrificeTestSupport.SacrificeByBloodRite(_ctx, wagon), "Soulbound는 희생 대상 아님 (RD08-S06)");
            Assert.IsFalse(wagon.IsDead);
        }

        [Test]
        public void NEU_MON_001_Shard_SacrificeGivesNoCommonCrystal()
        {
            // IMP-024A: 기존 "파편 희생 +1"(D-04)은 RD08-D06·T8-14로 교체. 공통 희생 Crystal 0, 카드 보상만 남는다.
            var shard = Ally("NEU_MON_001", SlotPosition.Front);
            int before = _ctx.Player.CurrentCrystal;
            SacrificeTestSupport.SacrificeByEffect(_ctx, shard);
            Assert.IsTrue(shard.IsDead);
            Assert.AreEqual(before, _ctx.Player.CurrentCrystal);
        }

        [Test]
        public void NEC_MON_007_BloodPriest_OptionalSacrificeDraws2()
        {
            for (int i = 0; i < 3; i++) _ctx.Player.Deck.AddToHand(new RuntimeCard(1000 + i, "FILLER", 0));
            _ctx.Player.Deck.EndTurn();
            var fodder = Ally("NEU_MON_001", SlotPosition.Front);
            _ctx.Player.CurrentCrystal = 3;
            var priest = InHand("NEC_MON_007");
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(priest, fodder, SlotPosition.Back));
            _ctx.Queue.Process();
            Assert.IsTrue(fodder.IsDead);
            Assert.AreEqual(2, _ctx.Player.Deck.Hand.Count);
            Assert.AreEqual(3 - 2, _ctx.Player.CurrentCrystal, "비용 2, 공통 희생 Crystal 없음 (RD08-D06, 기존 +1 기대 변경)");
        }

        // ---------- 데이터·강화 (리뷰 반영) ----------

        [Test]
        public void CARD_04_ExhaustAndEtherealComeFromDefinition()
        {
            foreach (var id in new[] { "NEC_ACT_001", "NEC_ACT_002", "NEC_ACT_003", "NEC_ACT_004" })
            {
                Assert.IsTrue(_ctx.Cards.Get(id).CreateCard(1, false).ExhaustOnUse, id + " D-24");
            }
            Assert.IsTrue(_ctx.Cards.Get("NEU_ACT_001").CreateCard(1, false).IsEthereal);
            // 카드 인스턴스의 플래그가 빠져 있어도 사용 시에는 정의를 따른다
            var bare = new RuntimeCard(77, "NEC_ACT_004", 3);
            _ctx.Player.Deck.AddToHand(bare);
            var e = Enemy(SlotPosition.Front);
            _ctx.PlayCard(bare, e);
            _ctx.Queue.Process();
            Assert.AreEqual(CardZone.ExhaustPile, bare.Zone);
        }

        [Test]
        public void Upgrade_MonsterStatsFromCardsUpgrade()
        {
            var m = Ally("NEC_MON_002", SlotPosition.Front, hp: 16, upgraded: true);
            Assert.AreEqual(16, m.MaxHP.FinalValue, "Up_Params HP=16");
        }

        [Test]
        public void Upgrade_CostMinus_SkillCostsZero()
        {
            var card = InHand("NEC_SKL_003", upgraded: true);
            Assert.AreEqual(0, card.Cost);
            _ctx.Player.CurrentCrystal = 0;
            Assert.AreEqual(PlayResult.Ok, _ctx.PlayCard(card, Enemy(SlotPosition.Front)));
        }

        [Test]
        public void Upgrade_SoulExtractDraws3_LifeDrain19_DeathWhirlTimes12()
        {
            for (int i = 0; i < 5; i++) _ctx.Player.Deck.AddToHand(new RuntimeCard(1100 + i, "FILLER", 0));
            _ctx.Player.Deck.EndTurn();
            var a = Ally("NEC_MON_001", SlotPosition.Front, hp: 10);
            _ctx.PlayCard(InHand("NEC_SKL_001", upgraded: true), a);
            _ctx.Queue.Process();
            int hand = _ctx.Player.Deck.Hand.Count;
            _ctx.Player.CurrentCrystal = 6;
            var e = Enemy(SlotPosition.Front, hp: 60, def: 0);
            _ctx.PlayCard(InHand("NEC_ACT_003", upgraded: true), null);
            _ctx.Queue.Process();
            // floor(10 × 1.2) = 12, Front 적 DEF 0 → 12 (T5-21)
            Assert.AreEqual(48, e.CurrentHP);
            _ctx.PlayCard(InHand("NEC_ACT_004", upgraded: true), e);
            _ctx.Queue.Process();
            Assert.AreEqual(48 - 19, e.CurrentHP, "19 − DEF 0");
            Assert.AreEqual(PlayResult.Ok, SacrificeTestSupport.SacrificeByBloodRite(_ctx, a)); // 카드 JU 희생 (RD08-S01)
            Assert.AreEqual(hand + 3, _ctx.Player.Deck.Hand.Count, "DeathThisTurnDraw=3");
        }

        [Test]
        public void NEU_MON_008_Machine_OnSummonDraw1()
        {
            _ctx.Player.Deck.AddToHand(new RuntimeCard(1200, "FILLER", 0));
            _ctx.Player.Deck.EndTurn();
            Ally("NEU_MON_008", SlotPosition.Back);
            Assert.AreEqual(1, _ctx.Player.Deck.Hand.Count);
        }

        [Test]
        public void NEC_SKL_004_GraveRob_OnlyFromDiscardPile()
        {
            var exhausted = _ctx.Cards.Get("NEC_MON_001").CreateCard(1300, false);
            _ctx.Player.Deck.AddToHand(exhausted);
            _ctx.Player.Deck.ExhaustFromHand(exhausted);
            Assert.AreEqual(PlayResult.InvalidTarget, _ctx.PlayCard(InHand("NEC_SKL_004"), null, chosenCard: exhausted));
        }
    }
}
