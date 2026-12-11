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
            Assert.AreEqual(3, battle.Player.CurrentCrystal);
            Assert.IsTrue(battle.ResolveDiscard(first));
            Assert.AreEqual(2, battle.ActiveChoice.Id.Sequence);
            Assert.IsFalse(battle.ResolveDiscard(first));
            Assert.IsTrue(battle.ResolveDiscard(second));
            Assert.AreEqual(BattleState.PlayerPhase, battle.State);
            Assert.AreEqual(3, battle.Player.CurrentCrystal, "선택 재개와 중복 요청은 카드 비용을 다시 차감하지 않는다.");
            Assert.AreEqual(2, battle.Player.Deck.DiscardPile.Count);
            Assert.AreEqual(4, battle.Events.NextJuSequence);
        }

        [Test]
        public void FullFieldTokenSummon_RejectedWithoutAwaitChoice()
        {
            // SAFE-010-08: WaitingReplace JU → RejectedFullField. 근거 IMP-010 A안.
            // 공통 선택(요청 ID·연속성)은 Discard 계열 테스트로 유지.
            var battle = CreateBattle();
            battle.Field.TrySummonAlly(MonsterFactory.Token(4, 2, 0), SlotPosition.Middle, battle);
            battle.Field.TrySummonAlly(MonsterFactory.Token(4, 2, 0), SlotPosition.Back, battle);
            battle.Field.TrySummonAlly(MonsterFactory.Token(4, 2, 0), SlotPosition.Extra1, battle);
            battle.Queue.Process();
            var token = MonsterFactory.Token(4, 2, 0);
            var batch = battle.ExecuteJudgment(new JudgmentInputRecord("Token"), context =>
                Assert.AreEqual(SummonResult.RejectedFullField, context.Field.TrySummonAlly(token, null, context)),
                JudgmentInputKind.Player);
            Assert.AreNotEqual(JudgmentResultCode.AwaitChoice, batch.ResultCode);
            Assert.AreNotEqual(BattleState.WaitingReplace, battle.State);
            Assert.IsFalse(token.EntityId.HasValue);
            Assert.AreEqual(4, battle.Allies.Count);
        }

        [Test]
        public void FIX072_02_ValidationCallbacksBlockReentrancyAndKeepStateEventsRngUnchanged()
        {
            var battle = CreateBattle();
            var ally = battle.Allies[0];
            var enemy = battle.Enemies[0];
            var handCard = battle.Player.Deck.Hand[0];
            var before = Snapshot(battle);

            void AssertCoreReentrancyBlocked()
            {
                Assert.AreEqual(0, battle.QueryPreselection(battle.Allies, _ => true).Count);
                Assert.AreEqual(ChoiceSubmissionStatus.Busy,
                    battle.SubmitPreselection(new JudgmentInputRecord("NestedPre"), ally, _ => true, (_, __) => Assert.Fail()).Status);
                Assert.Throws<InvalidOperationException>(() =>
                    battle.ExecuteJudgment(new JudgmentInputRecord("NestedJu"), _ => Assert.Fail(), JudgmentInputKind.Player));
                Assert.Throws<InvalidOperationException>(() => battle.StartPlayerTurn());
                Assert.Throws<InvalidOperationException>(() => battle.EndPlayerTurn());
                Assert.Throws<InvalidOperationException>(() =>
                    battle.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "Blocked", _ => Assert.Fail())));
                Assert.Throws<InvalidOperationException>(() => battle.Queue.Process());
                Assert.AreEqual(PlayResult.InvalidPhase, battle.PlayCard(handCard, enemy));
                // IMP-024A: 직접 희생 API는 RD08-S01로 제거. 희생 선택을 가진 카드 사용도 같은 차단을 받는다.
                Assert.AreEqual(PlayResult.InvalidPhase, battle.PlayCard(new CardPlay { Card = handCard, Target = ally, Sacrifices = new[] { ally } }));
                Assert.IsFalse(battle.SetCommand(ally, UnitCommand.Defend));
                Assert.IsFalse(battle.SetAttackTarget(ally, enemy));
                Assert.IsFalse(battle.TryMoveAlly(ally, SlotPosition.Middle));
            }

            // 1) QueryPreselection 검증 콜백 내 재진입 차단 및 상태·RNG·사건 불변
            bool queryPreRan = false;
            var preResult = battle.QueryPreselection(battle.Allies, candidate =>
            {
                queryPreRan = true;
                AssertCoreReentrancyBlocked();
                return !candidate.IsDead;
            });
            Assert.IsTrue(queryPreRan);
            Assert.AreEqual(1, preResult.Count);
            CollectionAssert.AreEqual(before, Snapshot(battle));

            // 2) SubmitPreselection 무효 검증 콜백 내 재진입 차단 및 상태·RNG·사건 불변
            bool submitPreRan = false;
            var rejectedPre = battle.SubmitPreselection(
                new JudgmentInputRecord("PreInvalid"),
                ally,
                candidate =>
                {
                    submitPreRan = true;
                    AssertCoreReentrancyBlocked();
                    return false;
                },
                (_, __) => Assert.Fail("무효 검증 후 실행 금지"));
            Assert.IsTrue(submitPreRan);
            Assert.AreEqual(ChoiceSubmissionStatus.InvalidSelection, rejectedPre.Status);
            CollectionAssert.AreEqual(before, Snapshot(battle));

            // 3) QueryChoice 및 SubmitChoice 무효 검증 콜백 내 재진입 차단 + 예외 후 요청 보존
            bool throwInValidator = false;
            BattleChoiceId activeId = default;
            battle.ExecuteJudgment(new JudgmentInputRecord("OpenForValidate"), context =>
            {
                Assert.IsTrue(context.RequestChoice<int>(
                    value =>
                    {
                        if (throwInValidator) throw new InvalidOperationException("validator bug");
                        Assert.AreEqual(0, context.QueryChoice(activeId, new[] { 1, 2 }).Count);
                        Assert.AreEqual(ChoiceSubmissionStatus.Busy, context.SubmitChoice(activeId, 1).Status);
                        AssertCoreReentrancyBlocked();
                        return value == 1;
                    },
                    (_, __) => { }));
            }, JudgmentInputKind.Player);
            activeId = battle.ActiveChoice.Id;
            var afterOpen = Snapshot(battle);

            CollectionAssert.AreEqual(new[] { 1 }, battle.QueryChoice(activeId, new[] { 1, 2 }));
            Assert.AreEqual(ChoiceSubmissionStatus.InvalidSelection, battle.SubmitChoice(activeId, 2).Status);
            CollectionAssert.AreEqual(afterOpen, Snapshot(battle));
            Assert.AreEqual(activeId, battle.ActiveChoice.Id);

            // 검증 콜백 예외 발생 시에도 상태·요청이 소비되지 않고 가드가 복원된다
            throwInValidator = true;
            Assert.Throws<InvalidOperationException>(() => battle.SubmitChoice(activeId, 1));
            throwInValidator = false;
            Assert.AreEqual(activeId, battle.ActiveChoice.Id);
            CollectionAssert.AreEqual(afterOpen, Snapshot(battle));
            Assert.AreEqual(ChoiceSubmissionStatus.Accepted, battle.SubmitChoice(activeId, 1).Status);
        }

        [Test]
        public void FIX072_01_SessionTryDiscardAndTryReplace_RejectStaleIdAfterCompletionAndNextRequest()
        {
            var data = StageOneBattleSim.Loaded();
            var session = BattleScreenSession.StartFirstNecBattle(data, 7L, tutorialEnabled: false);
            var ctx = session.Context;
            ctx.EventSink = new RecordingBattleEventSink();
            ctx.Player.CurrentCrystal = 5;

            var oppDef = ctx.Cards.Get("NEU_ACT_001");
            var opp = oppDef.CreateCard(900, upgraded: false);
            ctx.Player.Deck.AddToHand(opp);
            Assert.IsTrue(session.TryPlay(opp.InstanceId, null));

            var snap1 = session.Capture();
            Assert.AreEqual(BattleChoiceMode.Discard, snap1.Choice);
            Assert.IsTrue(snap1.ChoiceRequestId.HasValue);
            var firstId = snap1.ChoiceRequestId.Value;

            // 첫 번째 버리기 완료 → 다음 버리기 요청 생성(또는 선택 종료)
            Assert.IsTrue(session.TryDiscard(snap1.Hand[0].InstanceId, firstId));
            var snap2 = session.Capture();
            var stateAfterFirst = Snapshot(ctx);

            // 이전 요청 ID 재제출 거부(선택 종료 또는 다음 요청 어느 경우든 불변)
            Assert.IsFalse(session.TryDiscard(snap2.Hand[0].InstanceId, firstId));
            CollectionAssert.AreEqual(stateAfterFirst, Snapshot(ctx));

            // 다음 선택 요청이 남아 있다면 정상 완료 후 다시 이전 ID 재제출 거부
            if (snap2.Choice == BattleChoiceMode.Discard && snap2.ChoiceRequestId.HasValue)
            {
                var secondId = snap2.ChoiceRequestId.Value;
                Assert.AreNotEqual(firstId, secondId);
                Assert.IsTrue(session.TryDiscard(snap2.Hand[0].InstanceId, secondId));
                var afterDone = Snapshot(ctx);
                Assert.IsFalse(session.TryDiscard(session.Capture().Hand[0].InstanceId, secondId));
                Assert.IsFalse(session.TryDiscard(session.Capture().Hand[0].InstanceId, firstId));
                CollectionAssert.AreEqual(afterDone, Snapshot(ctx));
            }
        }

    }
}
