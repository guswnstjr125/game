using System;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    [Category("Stage1")]
    public class BattleChoiceTests
    {
        [Test]
        public void T7_30_SettledChoiceKeepsEffectsAndConsumesOnlyOnce()
        {
            var battle = CreateBattle();
            var sink = new RecordingBattleEventSink();
            battle.EventSink = sink;
            int applied = 0;
            var first = battle.ExecuteJudgment(new JudgmentInputRecord("Play"), context =>
            {
                context.Player.CurrentCrystal -= 2;
                context.Player.CurrentHP -= 1;
                applied += 2;
                Assert.IsTrue(context.RequestChoice<int>(number => number == 3, (next, number) => applied += number));
            }, JudgmentInputKind.Player);

            Assert.AreEqual(JudgmentResultCode.AwaitChoice, first.ResultCode);
            var request = battle.ActiveChoice;
            Assert.AreEqual(2, applied);
            Assert.AreEqual(3, battle.Player.CurrentCrystal);
            Assert.AreEqual(29, battle.Player.CurrentHP);
            var settled = Snapshot(battle);
            Assert.AreSame(request, battle.ActiveChoice);
            Assert.AreEqual(ChoiceSubmissionStatus.InvalidSelection, battle.SubmitChoice(request.Id, 4).Status);
            Assert.AreSame(request, battle.ActiveChoice);
            CollectionAssert.AreEqual(new[] { 3 }, battle.QueryChoice(request.Id, new[] { 3, 4 }));
            Assert.AreEqual(1, sink.BatchCount);
            CollectionAssert.AreEqual(settled, Snapshot(battle));
            var result = battle.SubmitChoice(request.Id, 3);
            Assert.AreEqual(ChoiceSubmissionStatus.Accepted, result.Status);
            Assert.AreEqual(2, result.Batch.JuId.Sequence);
            Assert.AreEqual(ChoiceSubmissionStatus.StaleRequest, battle.SubmitChoice(request.Id, 3).Status);
            Assert.AreEqual(5, applied);
            Assert.AreEqual(3, battle.Player.CurrentCrystal);
            Assert.AreEqual(29, battle.Player.CurrentHP);
            Assert.AreEqual(2, sink.BatchCount);
        }

        private static BattleContext CreateBattle()
        {
            var battle = new BattleContext(42);
            var cards = new[] { new RuntimeCard(1, "card-a", 1), new RuntimeCard(2, "card-b", 2) };
            var deck = new RuntimeDeck(cards, battle.Random, shuffle: false);
            battle.Player = new RuntimePlayer("P", 30, deck) { CurrentCrystal = 5 };
            deck.Draw(2);
            battle.State = BattleState.PlayerPhase;
            battle.EventSink = new RecordingBattleEventSink();
            battle.Field.PlaceEnemy(new RuntimeEnemy("enemy", "test", 10, 2, 0, isBoss: false), SlotPosition.Front, battle);
            battle.Field.TrySummonAlly(new RuntimeMonster("ally", "test", 9, 2, 0, null), SlotPosition.Front, battle);
            battle.Queue.Process();
            return battle;
        }

        private static object[] Snapshot(BattleContext battle)
        {
            var sink = (RecordingBattleEventSink)battle.EventSink;
            var deck = battle.Player.Deck;
            return new object[]
            {
                battle.Player.CurrentHP, battle.Player.CurrentCrystal, battle.State, battle.Turn, battle.Outcome,
                deck.Hand.Select(card => (card.InstanceId, card.Zone)).ToArray(),
                deck.DrawPile.Select(card => card.InstanceId).ToArray(),
                deck.DiscardPile.Select(card => card.InstanceId).ToArray(),
                deck.OnField.Select(card => card.InstanceId).ToArray(),
                deck.ExhaustPile.Select(card => card.InstanceId).ToArray(),
                battle.Allies.Select(unit => (unit.EntityId, unit.CurrentHP, unit.IsDead, battle.Field.PositionOf(unit))).ToArray(),
                battle.Enemies.Select(unit => (unit.EntityId, unit.CurrentHP, unit.IsDead, battle.Field.PositionOf(unit))).ToArray(),
                battle.Random.ConsumedCount, battle.Events.NextJuSequence, battle.Events.NextEventSequence,
                sink.SnapshotBatches().ToArray(), battle.PendingDiscards, battle.Queue.PendingCount
            };
        }

        private static JudgmentEventBatch OpenChoice(BattleContext battle, Action<BattleContext, int> continuation)
        {
            return battle.ExecuteJudgment(new JudgmentInputRecord("Play"), context =>
                Assert.IsTrue(context.RequestChoice<int>(value => value == 1, continuation)), JudgmentInputKind.Player);
        }

        [TestCase(100, TestName = "T7_08_LookupAndCloseOneHundredTimes")]
        [TestCase(1, TestName = "T8_03_LookupValidationAndCloseConsumeNothing")]
        public void HistoricalPreselectionDoesNotMutate(int repeats)
        {
            var battle = CreateBattle();
            var before = Snapshot(battle);
            for (int index = 0; index < repeats; index++)
            {
                var candidates = battle.QueryPreselection(battle.Allies, unit => !unit.IsDead);
                CollectionAssert.AreEqual(battle.Allies, candidates);
            }
            CollectionAssert.AreEqual(before, Snapshot(battle));
        }

        [Test]
        public void T21_08_AllPreselectionConditionsMustPassBeforeCostOrJudgment()
        {
            var battle = CreateBattle();
            bool Valid((RuntimeMonster ally, RuntimeEnemy enemy) pair) =>
                battle.Allies.Contains(pair.ally) && battle.Enemies.Contains(pair.enemy);
            var before = Snapshot(battle);
            var input = new JudgmentInputRecord("Composite");
            var rejected = battle.SubmitPreselection(input, (battle.Allies[0], (RuntimeEnemy)null), Valid,
                (context, pair) => Assert.Fail("무효 입력의 효과 실행"));
            Assert.AreEqual(ChoiceSubmissionStatus.InvalidSelection, rejected.Status);
            CollectionAssert.AreEqual(before, Snapshot(battle));

            var accepted = battle.SubmitPreselection(input, (battle.Allies[0], battle.Enemies[0]), Valid,
                (context, pair) => { context.Player.CurrentCrystal -= 2; pair.Item2.CurrentHP -= 3; });
            Assert.AreEqual(ChoiceSubmissionStatus.Accepted, accepted.Status);
            Assert.AreEqual(1, accepted.Batch.JuId.Sequence);
            Assert.AreEqual(3, battle.Player.CurrentCrystal);
            Assert.AreEqual(7, battle.Enemies[0].CurrentHP);
        }

        [Test]
        public void T7_38_SystemJudgmentCannotCreateChoice()
        {
            var battle = CreateBattle();
            var batch = battle.ExecuteJudgment(new JudgmentInputRecord("TurnStart"), context =>
            {
                Assert.IsFalse(context.RequestChoice<int>(_ => true, (_, __) => Assert.Fail()));
            });
            Assert.AreEqual(JudgmentResultCode.Ok, batch.ResultCode);
            Assert.IsNull(battle.ActiveChoice);
            Assert.AreEqual(BattleState.PlayerPhase, battle.State);
            Assert.AreEqual(0, battle.PendingDiscards);
        }

        [Test]
        public void RequestsAreDeterministicAndRejectUnknownForeignAndOldIds()
        {
            var battle = CreateBattle();
            var replay = CreateBattle();
            var run = RunFlow.NewRun("IMP072-FOREIGN", 42L, "NEC", 80, StageOneBattleSim.NecStartDeck,
                Array.Empty<string>(), tutorialEnabled: false, mode: RunMode.TwoFloors);
            var foreign = RunBattle.Start(run, StageOneBattleSim.Loaded());
            OpenChoice(battle, (context, _) => context.RequestChoice<int>(value => value == 2, (_, __) => {}));
            OpenChoice(replay, (_, __) => {});
            OpenChoice(foreign, (_, __) => {});
            var first = battle.ActiveChoice.Id;
            Assert.AreEqual(replay.ActiveChoice.Id, first);
            Assert.AreEqual(1, first.Sequence);
            var before = Snapshot(battle);
            Assert.AreEqual(ChoiceSubmissionStatus.UnknownRequest, battle.SubmitChoice(default, 1).Status);
            Assert.AreEqual(ChoiceSubmissionStatus.WrongSession, battle.SubmitChoice(foreign.ActiveChoice.Id, 1).Status);
            Assert.Throws<InvalidOperationException>(() => battle.ExecuteJudgment(new JudgmentInputRecord("Bypass"), _ => {}));
            battle.StartPlayerTurn();
            battle.EndPlayerTurn();
            battle.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "Blocked", _ => Assert.Fail()));
            battle.Queue.Process();
            CollectionAssert.AreEqual(before, Snapshot(battle));

            var resumed = battle.SubmitChoice(first, 1);
            Assert.AreEqual(JudgmentResultCode.AwaitChoice, resumed.Batch.ResultCode);
            var second = battle.ActiveChoice.Id;
            Assert.AreEqual(2, second.Sequence);
            before = Snapshot(battle);
            Assert.AreEqual(ChoiceSubmissionStatus.StaleRequest, battle.SubmitChoice(first, 1).Status);
            Assert.AreEqual(ChoiceSubmissionStatus.InvalidSelection, battle.SubmitChoice(second, 1).Status);
            CollectionAssert.AreEqual(before, Snapshot(battle));
            Assert.AreEqual(second, battle.ActiveChoice.Id);
            Assert.AreEqual(ChoiceSubmissionStatus.Accepted, battle.SubmitChoice(second, 2).Status);
        }

        [TestCase(false, JudgmentResultCode.BattleEndedVictory)]
        [TestCase(true, JudgmentResultCode.BattleEndedDefeat)]
        public void OutcomeDuringJudgmentTakesPriorityOverPendingChoice(bool defeat, JudgmentResultCode expected)
        {
            var battle = CreateBattle();
            var batch = battle.ExecuteJudgment(new JudgmentInputRecord("Play"), context =>
            {
                Assert.IsTrue(context.RequestChoice<int>(_ => true, (_, __) => Assert.Fail()));
                if (defeat)
                    context.Player.CurrentHP = 0;
                else
                    context.Queue.EnqueueMain(new DamageAction { Source = context.Player, Target = context.Enemies[0], BaseDamage = 20 });
            }, JudgmentInputKind.Player);

            Assert.AreEqual(expected, batch.ResultCode);
            Assert.IsNull(battle.ActiveChoice);
        }

        [Test]
        public void EmergencyDuringJudgmentTakesPriorityOverVictoryAndPendingChoice()
        {
            var battle = CreateBattle();
            var batch = battle.ExecuteJudgment(new JudgmentInputRecord("Play"), context =>
            {
                Assert.IsTrue(context.RequestChoice<int>(_ => true, (_, __) => Assert.Fail()));
                context.Player.CurrentCrystal -= 2;
                context.EvaluateOutcome(30, 0);
                context.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "Overflow", _ => Assert.Fail())
                    { TriggerDepth = BattleLimits.MaxTriggerDepth + 1 });
            }, JudgmentInputKind.Player);

            Assert.AreEqual(JudgmentResultCode.EmergencyStopped, batch.ResultCode);
            Assert.AreEqual(BattleOutcome.EmergencyStopped, battle.Outcome);
            Assert.AreEqual(3, battle.Player.CurrentCrystal);
            Assert.IsNull(battle.ActiveChoice);
        }

        [TestCase(0, 1, BattleOutcome.Defeat)]
        [TestCase(30, 0, BattleOutcome.Victory)]
        public void EndedBattleRejectsAnOutstandingRequest(int hp, int enemies, BattleOutcome outcome)
        {
            var battle = CreateBattle();
            OpenChoice(battle, (_, __) => Assert.Fail());
            var id = battle.ActiveChoice.Id;
            Assert.AreEqual(outcome, battle.EvaluateOutcome(hp, enemies));
            var before = Snapshot(battle);
            Assert.AreEqual(ChoiceSubmissionStatus.BattleEnded, battle.SubmitChoice(id, 1).Status);
            CollectionAssert.AreEqual(before, Snapshot(battle));
            Assert.IsNull(battle.ActiveChoice);
        }

        [Test]
        public void EmergencyAfterSettledChoicePreventsContinuationAndPreservesCost()
        {
            var battle = CreateBattle();
            OpenChoice(battle, (_, __) => Assert.Fail());
            var id = battle.ActiveChoice.Id;
            battle.Player.CurrentCrystal = 3;
            battle.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "Overflow", _ => Assert.Fail())
                { TriggerDepth = BattleLimits.MaxTriggerDepth + 1 });
            var before = Snapshot(battle);
            Assert.AreEqual(ChoiceSubmissionStatus.EmergencyStopped, battle.SubmitChoice(id, 1).Status);
            CollectionAssert.AreEqual(before, Snapshot(battle));
            Assert.AreEqual(3, battle.Player.CurrentCrystal);
            Assert.IsNull(battle.ActiveChoice);
        }

        private sealed class CallbackSink : IBattleEventSink
        {
            public Action<JudgmentEventBatch> Callback;
            public void OnJudgmentSettled(JudgmentEventBatch batch) => Callback(batch);
        }

        [Test]
        public void SinkAndContinuationCannotReenterChoiceSubmission()
        {
            var battle = CreateBattle();
            var sink = new CallbackSink();
            battle.EventSink = sink;
            ChoiceSubmissionStatus fromSink = ChoiceSubmissionStatus.Accepted;
            ChoiceSubmissionStatus fromContinuation = ChoiceSubmissionStatus.Accepted;
            sink.Callback = _ =>
            {
                fromSink = battle.SubmitChoice(battle.ActiveChoice.Id, 1).Status;
                throw new InvalidOperationException("sink failure");
            };
            BattleChoiceId id = default;
            OpenChoice(battle, (context, _) => fromContinuation = context.SubmitChoice(id, 1).Status);
            Assert.AreEqual(ChoiceSubmissionStatus.Busy, fromSink);
            Assert.IsInstanceOf<InvalidOperationException>(battle.Events.LastSinkException);
            sink.Callback = _ => fromSink = battle.SubmitChoice(id, 1).Status;
            id = battle.ActiveChoice.Id;
            Assert.AreEqual(ChoiceSubmissionStatus.Accepted, battle.SubmitChoice(id, 1).Status);
            Assert.AreEqual(ChoiceSubmissionStatus.Busy, fromContinuation);
            Assert.AreEqual(ChoiceSubmissionStatus.Busy, fromSink);
            Assert.AreEqual(3, battle.Events.NextJuSequence);
        }

        [Test]
        public void LegacyDiscardConsumesOneRequestPerCardInPlayerJudgment()
        {
            var battle = CreateBattle();
            var first = battle.Player.Deck.Hand[0];
            var second = battle.Player.Deck.Hand[1];
            var definition = new CardDefinition { Id = "NEU_ACT_001", Type = CardType.Action, Cost = 2 };
            definition.Params["Draw"] = 0;
            definition.Params["Discard"] = 2;
            battle.Cards = new CardCatalog();
            battle.Cards.Add(definition);
            var action = definition.CreateCard(3, upgraded: false);
            battle.Player.Deck.AddToHand(action);
            var batch = battle.ExecuteJudgment(new JudgmentInputRecord("DrawThenDiscard"), context =>
                Assert.AreEqual(PlayResult.Ok, context.PlayCard(action, null)), JudgmentInputKind.Player);
            Assert.AreEqual(JudgmentResultCode.AwaitChoice, batch.ResultCode);
            Assert.AreEqual(BattleState.WaitingDiscard, battle.State);
            Assert.IsTrue(battle.ResolveDiscard(first));
            Assert.AreEqual(2, battle.ActiveChoice.Id.Sequence);
            Assert.IsFalse(battle.ResolveDiscard(first));
            Assert.IsTrue(battle.ResolveDiscard(second));
            Assert.AreEqual(BattleState.PlayerPhase, battle.State);
            Assert.AreEqual(2, battle.Player.Deck.DiscardPile.Count);
            Assert.AreEqual(4, battle.Events.NextJuSequence);
        }

        [Test]
        public void LegacyReplaceRunsOnceInItsContinuationJudgment()
        {
            var battle = CreateBattle();
            var victim = battle.Allies[0];
            battle.Field.TrySummonAlly(MonsterFactory.Token(4, 2, 0), SlotPosition.Middle, battle);
            battle.Field.TrySummonAlly(MonsterFactory.Token(4, 2, 0), SlotPosition.Back, battle);
            battle.Queue.Process();
            var token = MonsterFactory.Token(4, 2, 0);
            var batch = battle.ExecuteJudgment(new JudgmentInputRecord("Token"), context =>
                Assert.AreEqual(SummonResult.WaitingReplace, context.Field.TrySummonAlly(token, null, context)),
                JudgmentInputKind.Player);
            Assert.AreEqual(JudgmentResultCode.AwaitChoice, batch.ResultCode);
            Assert.IsFalse(battle.Field.ResolveReplace(battle.Allies[1], battle));
            Assert.IsTrue(battle.Field.ResolveReplace(victim, battle));
            Assert.IsFalse(battle.Field.ResolveReplace(victim, battle));
            Assert.IsTrue(victim.IsDead);
            Assert.AreEqual(SlotPosition.Front, battle.Field.PositionOf(token));
            Assert.AreEqual(3, battle.Events.NextJuSequence);
        }

    }
}
