using System;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// FIX-QA-01 (#371): 전투 일시정지 중 입력 차단 (RD-02 §3·§5·§7).
    /// 일시정지는 세션을 가리는 차단 사유이고, 소유자(일시정지 메뉴)만 해제한다. 다른 잠금(선택 대기·튜토리얼·종료)과 독립이다.
    /// 재현 A: 일시정지 중 손패 카드를 뒷줄에 소환. 재현 B: 일시정지 중 아군 명령을 공격→방어로 변경.
    /// </summary>
    [Category("Stage1")]
    public class FixQa01BattlePauseInputTests
    {
        static GameDataLoadResult Data => StageOneBattleSim.Loaded();

        static readonly BattleScreenInput[] StateChanging = Enum.GetValues(typeof(BattleScreenInput))
            .Cast<BattleScreenInput>().Where(input => input != BattleScreenInput.Inspect).ToArray();

        [Test]
        public void Paused_RejectsEveryStateChangingInput_InspectStaysAllowed()
        {
            var session = BattleScreenSession.Start(NewRun(false), Data);
            Assert.IsFalse(session.Paused);
            Assert.IsTrue(session.Allows(BattleScreenInput.Summon), "기준: 정상 상태에서는 소환 허용");

            session.Pause();

            Assert.IsTrue(session.Paused);
            foreach (var input in StateChanging)
                Assert.IsFalse(session.Allows(input), input + "은 일시정지 중 거부된다");
            Assert.IsTrue(session.Allows(BattleScreenInput.Inspect), "조회는 상태를 바꾸지 않는다");
            var snap = session.Capture();
            Assert.IsFalse(snap.EndTurnEnabled, "일시정지 중 턴 종료 비활성");
            Assert.IsTrue(snap.Hand.All(c => !c.Playable), "일시정지 중 손패 사용 불가");
        }

        [Test]
        public void ReproA_Paused_SummonFromHandToBack_ChangesNothing()
        {
            var session = BattleScreenSession.Start(NewRun(false), Data);
            var monster = Give(session, "NEC_MON_001", 901);
            session.Pause();
            var before = State.Of(session);

            Assert.IsFalse(session.TrySummon(monster.InstanceId, SlotPosition.Back), "재현 A: 뒷줄 소환 거부");
            Assert.IsFalse(session.TryPlay(monster.InstanceId, null));

            State.Of(session).AssertSame(before);
            session.Resume();
            Assert.IsTrue(session.TrySummon(monster.InstanceId, SlotPosition.Back), "재개 후 같은 소환은 정상 동작");
            Assert.AreEqual(before.Crystal - 1, session.Context.Player.CurrentCrystal, "재개 후 실제 비용 1 소비");
        }

        [Test]
        public void ReproB_Paused_ToggleAttackToDefend_ChangesNothing()
        {
            var session = BattleScreenSession.Start(NewRun(false), Data);
            var monster = Give(session, "NEC_MON_001", 901);
            Assert.IsTrue(session.TrySummon(monster.InstanceId, SlotPosition.Front));
            var ally = session.Context.Allies.Single(a => !a.IsDead && a.SourceCard?.InstanceId == 901);
            Assert.AreEqual(UnitCommand.Attack, ally.Command, "기준: 소환 직후 공격 명령");
            session.Pause();
            var before = State.Of(session);

            Assert.IsFalse(session.ToggleCommand(ally.UnitId), "재현 B: 공격→방어 전환 거부");
            Assert.AreEqual(UnitCommand.Attack, ally.Command);
            var enemy = session.Context.Enemies.First(e => !e.IsDead);
            Assert.IsFalse(session.TrySetAttackTarget(ally.UnitId, enemy.UnitId), "대상 선택 거부");
            Assert.IsFalse(session.TryMove(ally.UnitId, SlotPosition.Middle), "위치 이동 거부");
            Assert.IsFalse(session.TryEndTurn(), "턴 종료 거부");

            State.Of(session).AssertSame(before);
            session.Resume();
            Assert.IsTrue(session.ToggleCommand(ally.UnitId), "재개 후 명령 변경 정상");
            Assert.AreEqual(UnitCommand.Defend, ally.Command);
        }

        [Test]
        public void Paused_SkillFusionAndEndTurn_ChangeNothing_ResumeRestoresEndTurn()
        {
            var session = BattleScreenSession.Start(NewRun(false), Data);
            var action = Give(session, "NEU_ACT_001", 900);
            var a = Give(session, "NEC_MON_001", 901);
            var b = Give(session, "NEC_MON_001", 902);
            session.Context.Player.FusionCharge = 1;
            Assert.IsTrue(session.PreviewFusion(a.InstanceId, b.InstanceId).CanConfirm, "기준: 정상 상태에서는 융합 확정 가능");
            session.Pause();
            var before = State.Of(session);

            Assert.IsFalse(session.TryPlay(action.InstanceId, null), "스킬·행동 카드 거부");
            Assert.IsFalse(session.PreviewFusion(a.InstanceId, b.InstanceId).CanConfirm, "융합 확정 불가");
            Assert.IsFalse(session.TryFuse(a.InstanceId, b.InstanceId));
            Assert.IsFalse(session.TryEndTurn(), "턴 종료 거부");

            State.Of(session).AssertSame(before);
            session.Resume();
            Assert.IsTrue(session.Capture().EndTurnEnabled, "재개 후 턴 종료 활성");
            Assert.IsTrue(session.TryEndTurn());
            Assert.AreEqual(before.Turn + 1, session.Context.Turn);
        }

        [Test]
        public void PauseDuringDiscardWait_KeepsRequest_ResumeDoesNotReleaseIt()
        {
            var session = BattleScreenSession.Start(NewRun(false), Data);
            Give(session, "NEC_MON_001", 901);
            Give(session, "NEU_ACT_001", 900);
            Assert.IsTrue(session.TryPlay(900, null));
            var request = session.Capture().ChoiceRequestId;
            Assert.AreEqual(BattleChoiceMode.Discard, session.Capture().Choice);

            session.Pause();
            Assert.IsFalse(session.Allows(BattleScreenInput.ChooseDiscard), "일시정지 중 선택 제출 차단 (RD-02 §5)");
            Assert.IsFalse(session.TryDiscard(901, request));
            Assert.AreEqual(BattleChoiceMode.Discard, session.Capture().Choice, "요청은 유지된다 (RD-02 §6.2 4)");
            Assert.AreEqual(request, session.Capture().ChoiceRequestId);

            session.Resume();
            Assert.AreEqual(BattleChoiceMode.Discard, session.Capture().Choice, "재개는 선택 대기를 풀지 않는다");
            Assert.IsFalse(session.TryEndTurn(), "선택 대기 잠금은 그대로");
            Assert.IsTrue(session.TryDiscard(901, request), "재개 후 같은 요청 제출 가능");
            Assert.AreEqual(BattleChoiceMode.None, session.Capture().Choice);
        }

        [Test]
        public void PauseInTutorial_ResumeKeepsTutorialLock()
        {
            var session = BattleScreenSession.Start(NewRun(true), Data);
            Assert.IsTrue(session.TutorialBlocking);
            Assert.IsTrue(session.Allows(BattleScreenInput.Summon), "기준: 안내 1단계는 소환만 허용");

            session.Pause();
            Assert.IsFalse(session.Allows(BattleScreenInput.Summon));
            session.Resume();

            Assert.AreEqual(1, session.TutorialStep, "일시정지는 안내 단계를 바꾸지 않는다");
            Assert.IsTrue(session.Allows(BattleScreenInput.Summon));
            Assert.IsFalse(session.Allows(BattleScreenInput.EndTurn), "안내 잠금은 재개로 풀리지 않는다");
        }

        [Test]
        public void ResumeAfterOutcome_DoesNotReopenBattleInput()
        {
            var session = BattleScreenSession.Start(NewRun(false), Data);
            session.Pause();
            session.Context.Player.CurrentHP = 0;
            session.Context.EvaluateOutcome(0, 2);
            session.Resume();

            Assert.AreNotEqual(BattleOutcome.None, session.Context.Outcome);
            foreach (var input in StateChanging)
                Assert.IsFalse(session.Allows(input), input + "은 종료 뒤 재개해도 거부된다");
        }

        [Test]
        public void RepeatedPauseAndResume_IsIdempotent()
        {
            var session = BattleScreenSession.Start(NewRun(false), Data);
            session.Pause();
            session.Pause();
            Assert.IsTrue(session.Paused);
            session.Resume();
            Assert.IsFalse(session.Paused, "중복 Pause도 Resume 한 번으로 해제 (소유자 하나)");
            session.Resume();
            Assert.IsFalse(session.Paused);
            Assert.IsTrue(session.Allows(BattleScreenInput.EndTurn));
            for (int i = 0; i < 3; i++)
            {
                session.Pause();
                Assert.IsFalse(session.Allows(BattleScreenInput.EndTurn));
                session.Resume();
                Assert.IsTrue(session.Allows(BattleScreenInput.EndTurn));
            }
        }

        /// <summary>검증 전후 비교 대상: HP·Crystal·손패·아군 슬롯·전투 엔티티·명령·턴·상태·선택 요청.</summary>
        sealed class State
        {
            public int Hp;
            public int Crystal;
            public int Turn;
            public BattleState Phase;
            public string Hand;
            public string Allies;
            public string Enemies;
            public BattleChoiceMode Choice;

            public static State Of(BattleScreenSession session)
            {
                var c = session.Context;
                var snap = session.Capture();
                return new State
                {
                    Hp = c.Player.CurrentHP,
                    Crystal = c.Player.CurrentCrystal,
                    Turn = c.Turn,
                    Phase = c.State,
                    Hand = string.Join(",", c.Player.Deck.Hand.Select(card => card.InstanceId + ":" + card.CardId)),
                    Allies = string.Join(",", c.Allies.Select(a => a.UnitId + "@" + c.Field.PositionOf(a) + ":" + a.CurrentHP + ":" + a.Command + ":" + a.IsDead)),
                    Enemies = string.Join(",", c.Enemies.Select(e => e.UnitId + ":" + e.CurrentHP + ":" + e.IsDead)),
                    Choice = snap.Choice,
                };
            }

            public void AssertSame(State before)
            {
                Assert.AreEqual(before.Hp, Hp, "HP");
                Assert.AreEqual(before.Crystal, Crystal, "Crystal");
                Assert.AreEqual(before.Turn, Turn, "턴");
                Assert.AreEqual(before.Phase, Phase, "전투 단계");
                Assert.AreEqual(before.Hand, Hand, "손패");
                Assert.AreEqual(before.Allies, Allies, "아군 슬롯·명령");
                Assert.AreEqual(before.Enemies, Enemies, "적 엔티티");
                Assert.AreEqual(before.Choice, Choice, "선택 요청");
            }
        }

        static RuntimeCard Give(BattleScreenSession session, string cardId, int instanceId)
        {
            var card = session.Context.Cards.Get(cardId).CreateCard(instanceId, false);
            Assert.IsTrue(session.Context.Player.Deck.AddToHand(card));
            return card;
        }

        static RunState NewRun(bool tutorial)
        {
            return RunFlow.NewRun("RUN-T", 3, "NEC", BattleScreenSession.StartHp, BattleScreenSession.NecStartDeck,
                new[] { BattleScreenSession.StartRelicId }, tutorialEnabled: tutorial);
        }
    }
}
