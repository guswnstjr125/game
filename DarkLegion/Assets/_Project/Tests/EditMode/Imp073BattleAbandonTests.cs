using System;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-073: 전투 중 런 포기 (RD-05 §13.6 RD05-L03~L10). T5-67·68·69·71·76, T13-13.
    /// 포기는 JU가 아니며 사건·난수를 쓰지 않고, 정착한 JU를 되돌리지 않으며, BattleEnded로 정착하지 않는다.
    /// </summary>
    [Category("Stage1")]
    public class Imp073BattleAbandonTests
    {
        private static RunState NewRun() =>
            RunFlow.NewRun("IMP073", 73L, "NEC", 80, StageOneBattleSim.NecStartDeck, Array.Empty<string>());

        private static BattleContext NewBattle(int seed = 73)
        {
            var battle = new BattleContext(seed) { DataVersion = "RD18-V1.0" };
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

        private static object[] Snapshot(BattleContext b)
        {
            var sink = (RecordingBattleEventSink)b.EventSink;
            return new object[]
            {
                b.Player.CurrentHP, b.Player.CurrentCrystal, b.State, b.Turn, b.Outcome,
                b.Player.Deck.Hand.Select(c => c.InstanceId).ToArray(),
                b.Allies.Select(u => (u.CurrentHP, u.IsDead)).ToArray(),
                b.Enemies.Select(u => (u.CurrentHP, u.IsDead)).ToArray(),
                b.Random.ConsumedCount, b.Events.NextJuSequence, b.Events.NextEventSequence, sink.BatchCount
            };
        }

        private static int Applied;

        private static void OpenChoice(BattleContext b)
        {
            Applied = 0;
            var batch = b.ExecuteJudgment(new JudgmentInputRecord("Play"), c =>
            {
                c.Player.CurrentCrystal -= 2;
                Applied += 2;
                Assert.IsTrue(c.RequestChoice<int>(v => v == 3, (next, v) => Applied += v));
            }, JudgmentInputKind.Player);
            Assert.AreEqual(JudgmentResultCode.AwaitChoice, batch.ResultCode);
        }

        private static void AssertAbandonedNoTrace(BattleContext b, object[] before)
        {
            var after = Snapshot(b);
            CollectionAssert.AreEqual(before, after, "포기는 사건·난수·정착한 상태를 바꾸지 않는다");
            Assert.AreEqual(BattleOutcome.None, b.Outcome, "BattleEnded로 정착하지 않는다");
            Assert.IsTrue(b.IsAbandoned);
            Assert.IsTrue(b.IsSessionClosed);
            Assert.IsNull(b.ActiveChoice);
        }

        // ---------- T5-67 ----------

        [Test]
        public void T5_67_PlayerActionable_Forfeit_Once_NoEvent_NoRng_NoReward()
        {
            var b = NewBattle(); var run = NewRun(); var before = Snapshot(b);
            Assert.AreEqual(BattleAbandonStatus.Accepted, RunBattle.Forfeit(run, b));
            Assert.AreEqual(RunOutcome.Forfeit, run.Outcome);
            AssertAbandonedNoTrace(b, before);
        }

        [Test]
        public void T5_67_Preselection_TemporarySelectionDiscarded_Forfeit()
        {
            var b = NewBattle(); var run = NewRun();
            var candidates = b.QueryPreselection(b.Allies, u => !u.IsDead); // 사전 선택 (읽기 전용)
            Assert.IsNotEmpty(candidates);
            var before = Snapshot(b);
            Assert.AreEqual(BattleAbandonStatus.Accepted, RunBattle.Forfeit(run, b));
            AssertAbandonedNoTrace(b, before);
            Assert.AreEqual(RunOutcome.Forfeit, run.Outcome);
        }

        [Test]
        public void T5_67_AwaitChoice_Forfeit_DiscardsRequest_KeepsSettledJu1()
        {
            var b = NewBattle(); var run = NewRun();
            OpenChoice(b);
            var request = b.ActiveChoice;
            var before = Snapshot(b);
            Assert.AreEqual(BattleAbandonStatus.Accepted, RunBattle.Forfeit(run, b));
            AssertAbandonedNoTrace(b, before);
            Assert.AreEqual(3, b.Player.CurrentCrystal, "정착한 JU-1 소비는 되돌리지 않는다");
            Assert.AreEqual(RunOutcome.Forfeit, run.Outcome);
            Assert.AreEqual(ChoiceSubmissionStatus.BattleEnded, b.SubmitChoice(request.Id, 3).Status);
            Assert.AreEqual(2, Applied, "JU-2는 실행되지 않는다");
        }

        // ---------- T5-68 ----------

        [TestCase(BattleState.Idle)]
        [TestCase(BattleState.CommandPhase)]
        [TestCase(BattleState.Resolving)]
        [TestCase(BattleState.EnemyPhase)]
        [TestCase(BattleState.TurnEnd)]
        public void T5_68_NotAllowedStates_Rejected_NoChange(BattleState state)
        {
            var b = NewBattle(); var run = NewRun(); b.State = state;
            var before = Snapshot(b);
            Assert.AreEqual(BattleAbandonStatus.NotAllowedState, RunBattle.Forfeit(run, b));
            Assert.AreEqual(RunOutcome.InProgress, run.Outcome);
            Assert.IsFalse(b.IsAbandoned);
            Assert.IsFalse(b.IsSessionClosed);
            CollectionAssert.AreEqual(before, Snapshot(b));
        }

        [Test]
        public void T5_68_DuringJudgment_And_QueueProcessing_Rejected()
        {
            var b = NewBattle(); var run = NewRun();
            BattleAbandonStatus inJu = BattleAbandonStatus.Accepted, inQueue = BattleAbandonStatus.Accepted;
            b.ExecuteJudgment(new JudgmentInputRecord("Play"), c =>
            {
                inJu = RunBattle.Forfeit(run, c);
                c.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "probe", x => inQueue = RunBattle.Forfeit(run, x)));
                c.Queue.Process();
            }, JudgmentInputKind.Player);
            Assert.AreEqual(BattleAbandonStatus.NotAllowedState, inJu);
            Assert.AreEqual(BattleAbandonStatus.NotAllowedState, inQueue);
            Assert.AreEqual(RunOutcome.InProgress, run.Outcome);
            Assert.IsFalse(b.IsAbandoned);
        }

        [Test]
        public void T5_68_NormallyEnded_Rejected_Defeat_And_Victory_Stay_Distinct()
        {
            var defeat = NewBattle(); var run = NewRun();
            defeat.ExecuteJudgment(new JudgmentInputRecord("Die"), c =>
            {
                c.Queue.EnqueueMain(new DamageAction { Source = c.Player, Target = c.Player, BaseDamage = 999, IsStatusTick = true, IgnoreShield = true });
                c.Queue.Process();
            });
            Assert.AreEqual(BattleOutcome.Defeat, defeat.Outcome);
            Assert.AreEqual(BattleAbandonStatus.AlreadyEnded, RunBattle.Forfeit(run, defeat));
            Assert.IsFalse(defeat.IsAbandoned);
            Assert.AreEqual(RunOutcome.InProgress, run.Outcome);
            RunBattle.Finish(run, defeat);
            Assert.AreEqual(RunOutcome.Defeat, run.Outcome, "정상 패배는 정상 정산 경로 (포기와 구분)");
        }

        [Test]
        public void T5_68_EmergencyStopped_Rejected_Distinct_From_Abandon()
        {
            var b = NewBattle(); var run = NewRun();
            b.Queue.EnqueueTrigger(new EffectAction(BattleActionType.Trigger, "d33", null) { TriggerDepth = BattleLimits.MaxTriggerDepth + 1 });
            Assert.IsTrue(b.IsBattleEnded);
            Assert.AreEqual(BattleAbandonStatus.EmergencyStopped, RunBattle.Forfeit(run, b));
            Assert.IsFalse(b.IsAbandoned);
            Assert.AreEqual(RunOutcome.InProgress, run.Outcome);
        }

        [Test]
        public void T5_68_RunAlreadyOver_Rejected_BattleUntouched()
        {
            var b = NewBattle(); var run = NewRun(); run.Outcome = RunOutcome.Defeat;
            var before = Snapshot(b);
            Assert.AreEqual(BattleAbandonStatus.RunNotInProgress, RunBattle.Forfeit(run, b));
            Assert.IsFalse(b.IsAbandoned);
            CollectionAssert.AreEqual(before, Snapshot(b));
        }

        // ---------- T5-69 ----------

        [Test]
        public void T5_69_Duplicate_Forfeit_ProcessedOnce()
        {
            var b = NewBattle(); var run = NewRun();
            Assert.AreEqual(BattleAbandonStatus.Accepted, RunBattle.Forfeit(run, b));
            var after = Snapshot(b);
            Assert.AreEqual(BattleAbandonStatus.RunNotInProgress, RunBattle.Forfeit(run, b), "런 결과는 한 번만");
            var other = NewRun();
            Assert.AreEqual(BattleAbandonStatus.AlreadyAbandoned, RunBattle.Forfeit(other, b), "전투 쪽 중복은 무효");
            Assert.AreEqual(RunOutcome.InProgress, other.Outcome, "거부된 요청은 런 결과를 기록하지 않는다");
            Assert.AreEqual(RunOutcome.Forfeit, run.Outcome);
            CollectionAssert.AreEqual(after, Snapshot(b));
        }

        [Test]
        public void T5_69_AfterAbandon_Finish_IsNoSettlement_NoReward()
        {
            var b = NewBattle(); var run = NewRun(); int hp = run.CurrentHp; int cards = run.Deck.Count;
            RunBattle.Forfeit(run, b);
            b.Player.CurrentHP = 1; // 포기 뒤 변화가 있어도 정산에 반영되지 않는다
            Assert.DoesNotThrow(() => RunBattle.Finish(run, b));
            Assert.AreEqual(hp, run.CurrentHp);
            Assert.AreEqual(cards, run.Deck.Count);
            Assert.AreEqual(RunOutcome.Forfeit, run.Outcome);
            Assert.AreEqual(BattleOutcome.None, b.EvaluateOutcome(), "포기 뒤 승패를 새로 확정하지 않는다");
        }

        [Test]
        public void T5_69_AfterAbandon_AllInputsBlocked()
        {
            var b = NewBattle(); var run = NewRun();
            RunBattle.Forfeit(run, b);
            Assert.Throws<InvalidOperationException>(() => b.ExecuteJudgment(new JudgmentInputRecord("Late"), c => { }));
            var before = Snapshot(b);
            b.EndPlayerTurn();
            Assert.AreEqual(ChoiceSubmissionStatus.BattleEnded, b.SubmitPreselection(new JudgmentInputRecord("Late"), 1, v => true, (c, v) => { }).Status);
            CollectionAssert.AreEqual(before, Snapshot(b));
        }

        // ---------- T5-71 ----------

        [Test]
        public void T5_71_SameInputsSameSeed_TwoAbandons_IdenticalEventsAndNoRng()
        {
            var a = NewBattle(5); var c = NewBattle(5);
            OpenChoice(a); OpenChoice(c);
            var beforeA = Snapshot(a); var beforeC = Snapshot(c);
            CollectionAssert.AreEqual(beforeA, beforeC);
            RunBattle.Forfeit(NewRun(), a); RunBattle.Forfeit(NewRun(), c);
            AssertAbandonedNoTrace(a, beforeA); AssertAbandonedNoTrace(c, beforeC);
            Assert.AreEqual(a.Random.ConsumedCount, beforeA[8]);
        }

        // ---------- RD05-L06 처리 순서 ----------

        [Test]
        public void L06_Order_InputBlockedAndChoiceDiscarded_BeforeRunRecord_SessionClosedAfter()
        {
            var b = NewBattle();
            OpenChoice(b);
            var request = b.ActiveChoice;
            int records = 0;
            // 런 결과 기록(③) 시점의 상태를 본다. Unity 테스트는 internal을 못 봐 리플렉션으로 부른다.
            Action record = () =>
            {
                records++;
                Assert.IsTrue(b.IsAbandoned, "① 입력 차단");
                Assert.IsNull(b.ActiveChoice, "② 선택 폐기");
                Assert.IsFalse(b.IsSessionClosed, "④ 세션 폐기는 아직");
                Assert.AreEqual(ChoiceSubmissionStatus.BattleEnded, b.SubmitChoice(request.Id, 3).Status, "이전 콜백 차단");
                Assert.Throws<InvalidOperationException>(() => b.ExecuteJudgment(new JudgmentInputRecord("Late"), c => { }));
                Assert.AreEqual(BattleAbandonStatus.AlreadyAbandoned, RunBattle.Forfeit(NewRun(), b), "재진입 무효");
            };
            Assert.AreEqual(BattleAbandonStatus.Accepted, Abandon(b, record));
            Assert.IsTrue(b.IsSessionClosed);
            Assert.AreEqual(BattleAbandonStatus.AlreadyAbandoned, Abandon(b, record));
            Assert.AreEqual(1, records, "기록 1회");
            Assert.AreEqual(2, Applied);
        }

        [Test]
        public void L06_NoPublicEntryPoint_DiscardsSessionWithoutRunResult()
        {
            var entries = typeof(BattleContext).GetMethods()
                .Where(m => m.ReturnType == typeof(BattleAbandonStatus)).ToArray();
            Assert.IsEmpty(entries, "외부 진입점은 RunBattle.Forfeit 하나");
        }

        private static BattleAbandonStatus Abandon(BattleContext b, Action record) =>
            (BattleAbandonStatus)typeof(BattleContext)
                .GetMethod("Abandon", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .Invoke(b, new object[] { record });

        // ---------- T5-76 · T13-13 ----------

        [Test]
        public void T5_76_T13_13_ConfirmMenuCancelled_ChoiceKept_Then_Confirm_ForfeitOnce_NoJu2_NoRefund()
        {
            var b = NewBattle(); var run = NewRun();
            OpenChoice(b);
            var request = b.ActiveChoice;
            var open = Snapshot(b);
            // 확인 메뉴를 열고 취소: Core에는 아무 호출도 없다. 선택 요청·JU-1 결과 유지, 대기로 복귀.
            Assert.AreSame(request, b.ActiveChoice);
            CollectionAssert.AreEqual(open, Snapshot(b));
            CollectionAssert.AreEqual(new[] { 3 }, b.QueryChoice(request.Id, new[] { 3, 4 }));
            // 확정
            Assert.AreEqual(BattleAbandonStatus.Accepted, RunBattle.Forfeit(run, b));
            AssertAbandonedNoTrace(b, open);
            Assert.AreEqual(3, b.Player.CurrentCrystal, "환불·롤백 없음");
            Assert.AreEqual(2, Applied);
            Assert.AreEqual(1, ((RecordingBattleEventSink)b.EventSink).BatchCount);
            Assert.AreEqual(RunOutcome.Forfeit, run.Outcome);
            Assert.AreEqual(ChoiceSubmissionStatus.BattleEnded, b.SubmitChoice(request.Id, 3).Status);
            Assert.AreEqual(0, b.QueryChoice(request.Id, new[] { 3 }).Count, "이전 선택 조회·콜백은 종료된 세션을 바꾸지 못한다");
        }
    }
}
