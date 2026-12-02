using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// 전투 화면 입력·잠금·1층 노드 1 안내 (`37` §2.1·§3, `04` §3, D-27·D-28·D-32).
    /// 기대 수는 카드·적 스탯과 D-01·D-27로 손으로 계산했다.
    /// </summary>
    [Category("Stage1")]
    public class BattleScreenTests
    {
        static GameDataLoadResult Data => StageOneBattleSim.Loaded();

        [Test]
        public void CardPresentation_ShowsNameAndActualUpgradeText()
        {
            var row = StageOneBattleSim.Data().Rows("Cards_Text").Single(r => r.Str("Card_ID") == "NEC_SKL_001");
            var name = row.Str("Name_KO");
            Assert.AreEqual("영혼 추출 강화 · 비용 0", BattleScreenRules.CardLabel(name, true, 0));
        }

        [Test]
        public void CardPresentation_UsesUpgradeText()
        {
            var row = StageOneBattleSim.Data().Rows("Cards_Text").Single(r => r.Str("Card_ID") == "NEC_SKL_001");
            Assert.AreEqual("아군 몬스터 1마리를 지정한다. 이번 턴 해당 몬스터가 사망하면 카드 3장을 드로우한다. 희생으로 죽어도 발동한다.", BattleScreenRules.CardEffect(row.Str("Text_KO"), row.Str("Text_Up_KO"), true));
            Assert.AreEqual(row.Str("Text_KO"), BattleScreenRules.CardEffect(row.Str("Text_KO"), row.Str("Text_Up_KO"), false));
        }

        [Test]
        public void FailedPlay_ReportsCrystalAndPreservesState_ThenSuccessClearsError()
        {
            var session = BattleScreenSession.Start(NewRun(false), Data);
            var card = Data.Cards.Get("NEC_MON_001").CreateCard(900, false);
            session.Context.Player.Deck.AddToHand(card);
            session.Context.Player.CurrentCrystal = 0;
            int count = session.Context.Player.Deck.Hand.Count;
            Assert.IsFalse(session.TrySummon(900, SlotPosition.Front));
            Assert.AreEqual("Crystal이 부족합니다.", session.LastError);
            Assert.AreEqual(0, session.Context.Player.CurrentCrystal);
            Assert.AreEqual(count, session.Context.Player.Deck.Hand.Count);
            Assert.IsEmpty(session.Context.Allies);
            session.Context.Player.CurrentCrystal = 1;
            Assert.IsTrue(session.TrySummon(900, SlotPosition.Front));
            Assert.IsNull(session.LastError);
        }

        [Test]
        public void InvalidTarget_ReportsReasonWithoutSpendingOrMovingCard()
        {
            var session = BattleScreenSession.Start(NewRun(false), Data);
            var card = Data.Cards.Get("NEC_SKL_003").CreateCard(901, false);
            session.Context.Player.Deck.AddToHand(card);
            int crystal = session.Context.Player.CurrentCrystal;
            int count = session.Context.Player.Deck.Hand.Count;
            Assert.IsFalse(session.TryPlay(901, null));
            Assert.AreEqual("올바른 대상을 선택하세요.", session.LastError);
            Assert.AreEqual(crystal, session.Context.Player.CurrentCrystal);
            Assert.AreEqual(count, session.Context.Player.Deck.Hand.Count);
            Assert.AreEqual(CardZone.Hand, card.Zone);
        }

        [Test]
        public void FullField_DisabledMonsterReportsReasonWithoutChangingState()
        {
            var session = BattleScreenSession.Start(NewRun(false), Data);
            for (int i = 0; i < 3; i++)
            {
                var ally = Data.Cards.Get("NEC_MON_001").CreateCard(910 + i, false);
                session.Context.Player.Deck.AddToHand(ally);
                session.Context.Player.CurrentCrystal = 3;
                Assert.IsTrue(session.TrySummon(ally.InstanceId, (SlotPosition)i));
            }
            var card = Data.Cards.Get("NEC_MON_001").CreateCard(920, false);
            session.Context.Player.Deck.AddToHand(card);
            int crystal = session.Context.Player.CurrentCrystal;
            Assert.IsFalse(session.Capture().Hand.Single(c => c.InstanceId == 920).Playable);
            Assert.AreEqual("아군 칸이 가득 찼습니다.", session.CardUnavailableReason(920));
            Assert.AreEqual(crystal, session.Context.Player.CurrentCrystal);
            Assert.AreEqual(CardZone.Hand, card.Zone);
            Assert.AreEqual(3, session.Context.Allies.Count);
        }

        [Test]
        public void BoundAlly_CommandFailureReportsReason_ThenSuccessClearsIt()
        {
            var session = BattleScreenSession.Start(NewRun(false), Data);
            var card = Data.Cards.Get("NEC_MON_001").CreateCard(930, false);
            session.Context.Player.Deck.AddToHand(card);
            Assert.IsTrue(session.TrySummon(card.InstanceId, SlotPosition.Front));
            var ally = session.Context.Allies.Single();
            ally.Statuses.Apply(StatusType.Bind, 1, session.Context);
            var command = ally.Command;
            Assert.IsFalse(session.ToggleCommand(ally.UnitId));
            Assert.AreEqual("속박된 몬스터는 행동할 수 없습니다.", session.LastError);
            Assert.AreEqual(command, ally.Command);
            ally.Statuses.Remove(StatusType.Bind);
            Assert.IsTrue(session.ToggleCommand(ally.UnitId));
            Assert.IsNull(session.LastError);
        }

        [Test]
        public void PhaseAllows_MainAndCommand_FollowsScreenTable()
        {
            Assert.IsTrue(BattleScreenRules.PhaseAllows(BattleScreenInput.Summon, BattleState.PlayerPhase));
            Assert.IsFalse(BattleScreenRules.PhaseAllows(BattleScreenInput.Summon, BattleState.CommandPhase));
            Assert.IsFalse(BattleScreenRules.PhaseAllows(BattleScreenInput.Summon, BattleState.EnemyPhase));
            Assert.IsFalse(BattleScreenRules.PhaseAllows(BattleScreenInput.Fusion, BattleState.Resolving));
            Assert.IsFalse(BattleScreenRules.PhaseAllows(BattleScreenInput.Move, BattleState.TurnEnd));
            Assert.IsFalse(BattleScreenRules.PhaseAllows(BattleScreenInput.Sacrifice, BattleState.WaitingDiscard));

            Assert.IsTrue(BattleScreenRules.PhaseAllows(BattleScreenInput.ToggleCommand, BattleState.PlayerPhase));
            Assert.IsTrue(BattleScreenRules.PhaseAllows(BattleScreenInput.ToggleCommand, BattleState.CommandPhase));
            Assert.IsTrue(BattleScreenRules.PhaseAllows(BattleScreenInput.SetAttackTarget, BattleState.CommandPhase));
            Assert.IsTrue(BattleScreenRules.PhaseAllows(BattleScreenInput.EndTurn, BattleState.CommandPhase));
            Assert.IsFalse(BattleScreenRules.PhaseAllows(BattleScreenInput.EndTurn, BattleState.EnemyPhase));
            Assert.IsFalse(BattleScreenRules.PhaseAllows(BattleScreenInput.ToggleCommand, BattleState.Resolving));

            Assert.IsTrue(BattleScreenRules.PhaseAllows(BattleScreenInput.Inspect, BattleState.EnemyPhase));
            Assert.IsTrue(BattleScreenRules.PhaseAllows(BattleScreenInput.ChooseDiscard, BattleState.WaitingDiscard));
            Assert.IsFalse(BattleScreenRules.PhaseAllows(BattleScreenInput.ChooseDiscard, BattleState.PlayerPhase));
            Assert.IsTrue(BattleScreenRules.PhaseAllows(BattleScreenInput.ChooseReplace, BattleState.WaitingReplace));
            Assert.IsFalse(BattleScreenRules.PhaseAllows(BattleScreenInput.ChooseReplace, BattleState.PlayerPhase));
        }

        [Test]
        public void StartDeck_MatchesStageOneNecDeck()
        {
            CollectionAssert.AreEqual(StageOneBattleSim.NecStartDeck, BattleScreenSession.NecStartDeck);
        }

        [Test]
        public void NotTutorial_OpensEveryMainInput_Hand5_Crystal3()
        {
            var session = BattleScreenSession.Start(NewRun(false), Data);
            Assert.IsFalse(session.Context.IsTutorial);
            Assert.AreEqual(0, session.TutorialStep);
            Assert.IsNull(session.TutorialMessage);
            Assert.AreEqual(5, session.Context.Player.Deck.Hand.Count, "시작 패 5 (D-30)");
            Assert.AreEqual(3, session.Context.Player.CurrentCrystal, "MaxCrystal 3");
            Assert.IsTrue(session.Allows(BattleScreenInput.EndTurn));
            Assert.IsTrue(session.Allows(BattleScreenInput.Summon));
            Assert.IsFalse(session.Capture().FusionEnabled, "충전 0이면 융합 비활성");
        }

        [Test]
        public void Tutorial_StepsLockInputs_AndCrystalHandDefMatch()
        {
            var session = BattleScreenSession.Start(NewRun(true), Data);
            var snap = session.Capture();
            Assert.AreEqual((1, 1, 1), (snap.Floor, snap.Node, snap.Turn));
            Assert.AreEqual(30, snap.MaxTurn);
            Assert.AreEqual(80, snap.Hp);
            Assert.AreEqual(80, snap.MaxHp);
            Assert.AreEqual(1, session.TutorialStep);
            Assert.IsTrue(session.TutorialBlocking);
            Assert.IsFalse(snap.EndTurnEnabled);
            Assert.IsFalse(snap.FusionEnabled);
            Assert.AreEqual("NEU_MON_001", snap.HighlightCardId);
            Assert.AreEqual(SlotPosition.Front, snap.HighlightAllySlot);
            Assert.IsTrue(snap.Hand.Single(c => c.CardId == "NEU_MON_001").Playable);
            Assert.IsFalse(snap.Hand.Single(c => c.CardId == "NEC_MON_001").Playable);
            Assert.AreEqual("단일 공격", snap.Enemies[0].IntentLabel);
            Assert.AreEqual("단일 공격", snap.Enemies[1].IntentLabel);
            Assert.IsTrue(snap.Enemies[3].Hidden);
            Assert.IsTrue(snap.Enemies[4].Hidden);
            Assert.AreEqual(14, snap.Enemies[0].Hp, "스테이지 0은 배율 1, 구울 HP 14");
            Assert.AreEqual(14, snap.Enemies[1].Hp);

            int crystal = session.Context.Player.CurrentCrystal;
            Assert.IsFalse(session.TryEndTurn());
            Assert.IsFalse(session.TrySummon(Id(session, "NEC_MON_001"), SlotPosition.Back));
            Assert.IsFalse(session.TryFuse(Id(session, "NEC_MON_001"), Id(session, "NEC_MON_002")));
            Assert.AreEqual(crystal, session.Context.Player.CurrentCrystal);
            Assert.AreEqual(1, session.Context.Turn);
            Assert.AreEqual(5, session.Context.Player.Deck.Hand.Count);

            Assert.IsTrue(session.TrySummon(Id(session, "NEU_MON_001"), SlotPosition.Front));
            var shard = session.Context.Allies.Single();
            Assert.AreEqual(2, session.TutorialStep);
            Assert.AreEqual(3, session.Context.Player.CurrentCrystal, "파편 비용 0");
            Assert.AreEqual(4, session.Context.Player.Deck.Hand.Count);
            Assert.AreEqual(5, shard.CurrentHP);
            Assert.AreEqual(0, session.Context.EffectiveAttack(shard));
            Assert.AreEqual(1, shard.EffectiveDefense, "DEF 0 + Front 1");
            Assert.IsFalse(session.Allows(BattleScreenInput.EndTurn));
            Assert.IsFalse(session.Allows(BattleScreenInput.Fusion));

            Assert.AreEqual(2, session.SacrificeGain(shard.UnitId), "파편 1 + 피의 잔 1");
            Assert.IsFalse(session.TrySacrifice(shard.UnitId), "추출 전에 희생 불가");
            Assert.IsTrue(session.TryPlay(Id(session, "NEC_SKL_001"), shard.UnitId));
            Assert.AreEqual(3, session.Context.Player.CurrentCrystal, "영혼 추출 비용 0");
            Assert.AreEqual(3, session.Context.Player.Deck.Hand.Count, "5 - 파편 - 추출");
            Assert.AreEqual(1, session.Context.Player.Deck.DiscardPile.Count);

            int handBefore = session.Context.Player.Deck.Hand.Count;
            Assert.IsTrue(session.TrySacrifice(shard.UnitId));
            Assert.AreEqual(5, session.Context.Player.CurrentCrystal, "3 + 1 + 1");
            Assert.AreEqual(handBefore + 2, session.Context.Player.Deck.Hand.Count, "사망 드로우 2");
            Assert.AreEqual(3, session.TutorialStep);
            Assert.AreEqual(3, session.Context.Player.Deck.DrawPile.Count, "5장 중 2장");
            Assert.AreEqual(2, session.Context.Player.Deck.DiscardPile.Count, "추출 + 파편");
            Assert.IsFalse(session.Allows(BattleScreenInput.EndTurn));
            Assert.IsFalse(session.Allows(BattleScreenInput.Fusion));

            Assert.IsTrue(session.TrySummon(Id(session, "NEC_MON_001"), SlotPosition.Front));
            Assert.AreEqual(4, session.Context.Player.CurrentCrystal, "뼈 병사 비용 1");
            Assert.AreEqual(3, session.TutorialStep, "둘 다 나오기 전에는 단계 3");
            Assert.IsTrue(session.TrySummon(Id(session, "NEC_MON_002"), SlotPosition.Middle));
            Assert.AreEqual(3, session.Context.Player.CurrentCrystal, "구울 비용 1, 5 - 1 - 1");
            Assert.AreEqual(0, session.TutorialStep);
            Assert.IsFalse(session.TutorialBlocking);
            Assert.IsTrue(session.Allows(BattleScreenInput.EndTurn));
            var bone = Ally(session, "NEC_MON_001");
            var ghoul = Ally(session, "NEC_MON_002");
            Assert.AreEqual(3, session.Context.EffectiveAttack(bone));
            Assert.AreEqual(2, bone.EffectiveDefense, "DEF 1 + Front 1");
            Assert.AreEqual(2, session.Context.EffectiveAttack(ghoul));
            Assert.AreEqual(0, ghoul.EffectiveDefense);
            Assert.AreEqual(3, session.Context.Player.Deck.Hand.Count);
            Assert.AreEqual(0, session.Context.Player.Deck.ExhaustPile.Count);
            Assert.AreEqual(0, session.Context.Player.FusionCharge);
        }

        [Test]
        public void AfterGuidance_Move_ChangesOnlyAdjacentEmpty_AndFrontDef()
        {
            var session = Guide(SlotPosition.Middle, SlotPosition.Front);
            var bone = Ally(session, "NEC_MON_001");
            var ghoul = Ally(session, "NEC_MON_002");
            int crystal = session.Context.Player.CurrentCrystal;

            Assert.IsFalse(session.TryMove(bone.UnitId, SlotPosition.Front), "가운데에서 앞은 인접하지만 구울이 있다");
            Assert.AreEqual(SlotPosition.Middle, session.Context.Field.PositionOf(bone));
            Assert.IsTrue(session.TryMove(bone.UnitId, SlotPosition.Back));
            Assert.AreEqual(1, bone.EffectiveDefense, "DEF 1, Front 보너스 없음");
            Assert.IsFalse(session.TryMove(bone.UnitId, SlotPosition.Front), "뒤와 앞은 인접하지 않다");
            Assert.AreEqual(SlotPosition.Back, session.Context.Field.PositionOf(bone));
            Assert.AreEqual(1, ghoul.EffectiveDefense, "앞줄 DEF 0 + 1");
            Assert.IsTrue(session.TryMove(ghoul.UnitId, SlotPosition.Middle));
            Assert.AreEqual(0, ghoul.EffectiveDefense);
            Assert.AreEqual(crystal, session.Context.Player.CurrentCrystal, "위치 변경은 Crystal을 쓰지 않는다");
        }

        [Test]
        public void CommandPhase_AllowsCommandAndEndTurn_NotSummon()
        {
            var session = Guide(SlotPosition.Front, SlotPosition.Middle);
            var bone = Ally(session, "NEC_MON_001");
            session.Context.State = BattleState.CommandPhase;
            int crystal = session.Context.Player.CurrentCrystal;
            Assert.IsFalse(session.TrySummon(session.Context.Player.Deck.Hand[0].InstanceId, SlotPosition.Back));
            Assert.AreEqual(crystal, session.Context.Player.CurrentCrystal);
            Assert.IsTrue(session.ToggleCommand(bone.UnitId));
            Assert.AreEqual(UnitCommand.Defend, bone.Command);
            Assert.AreEqual("방어", session.Capture().Allies[0].CommandLabel);

            Assert.IsTrue(session.TryEndTurn());
            // 뼈 병사는 방어라 공격하지 않는다. 구울 ATK 2 - 앞 적 DEF 2 = 0 → 최소 1. 14 - 1 = 13.
            Assert.AreEqual(13, session.Context.Field.At(TeamType.Enemy, SlotPosition.Front).CurrentHP);
            Assert.AreEqual(14, session.Context.Field.At(TeamType.Enemy, SlotPosition.Middle).CurrentHP);
            Assert.AreEqual(80, session.Context.Player.CurrentHP, "아군이 있으면 단일 공격은 플레이어를 맞히지 않는다");
            Assert.AreEqual(2, session.Context.Turn);
            Assert.AreEqual(4, session.TutorialStep);
        }

        [Test]
        public void EnemyPhase_BlocksCommandAndEndTurn()
        {
            var session = Guide(SlotPosition.Front, SlotPosition.Middle);
            var bone = Ally(session, "NEC_MON_001");
            session.Context.State = BattleState.EnemyPhase;
            Assert.IsFalse(session.ToggleCommand(bone.UnitId));
            Assert.AreEqual(UnitCommand.Attack, bone.Command);
            Assert.IsFalse(session.TryEndTurn());
            Assert.AreEqual(1, session.Context.Turn);
            Assert.IsTrue(session.Allows(BattleScreenInput.Inspect));
        }

        [Test]
        public void FirstAttack_DealsTwo_ToFrontEnemy_AndOpensIntentTip()
        {
            var session = Guide(SlotPosition.Front, SlotPosition.Middle);
            var front = session.Context.Enemies.Single(e => session.Context.Field.PositionOf(e) == SlotPosition.Front);
            var back = session.Context.Enemies.Single(e => session.Context.Field.PositionOf(e) == SlotPosition.Middle);
            Assert.IsTrue(session.TrySetAttackTarget(Ally(session, "NEC_MON_001").UnitId, front.UnitId));
            Assert.IsTrue(session.TryEndTurn());
            // 뼈 ATK 3 - DEF 2 = 1, 구울 ATK 2 - DEF 2 = 0 → 1. 합 2. 14 - 2 = 12. 가운데 적은 0.
            Assert.AreEqual(12, front.CurrentHP);
            Assert.AreEqual(14, back.CurrentHP);
            Assert.AreEqual(80, session.Context.Player.CurrentHP);
            Assert.AreEqual(2, session.Context.Turn);
            Assert.AreEqual(3, session.Context.Player.CurrentCrystal, "턴 시작 MaxCrystal 3");
            var snap = session.Capture();
            Assert.AreEqual(4, snap.TutorialStep);
            StringAssert.Contains("행동의 종류", snap.TutorialMessage);
            Assert.IsFalse(snap.TutorialBlocking);
            Assert.IsTrue(snap.EndTurnEnabled);
            Assert.AreEqual("단일 공격", snap.Enemies[0].IntentLabel);
        }

        [Test]
        public void Tips_CloseAfterThreeSeconds_OrClick_ThenDone()
        {
            var session = Guide(SlotPosition.Front, SlotPosition.Middle);
            Assert.IsFalse(session.DismissTip());
            Assert.IsTrue(session.TryEndTurn());
            Assert.AreEqual(4, session.TutorialStep);
            session.AdvanceTipClock(2f);
            Assert.AreEqual(4, session.TutorialStep, "3초 전에는 닫히지 않는다");
            session.AdvanceTipClock(1f);
            Assert.AreEqual(5, session.TutorialStep);
            StringAssert.Contains("공격과 방어", session.TutorialMessage);
            Assert.IsTrue(session.Allows(BattleScreenInput.EndTurn), "팁은 입력을 막지 않는다");
            session.AdvanceTipClock(3f);
            Assert.AreEqual(0, session.TutorialStep);
            Assert.IsNull(session.TutorialMessage);
        }

        [Test]
        public void Fusion_PreviewAndCost_AfterGuidance()
        {
            var session = Guide(SlotPosition.Front, SlotPosition.Middle);
            session.Context.Player.FusionCharge = 1;
            var bone = session.Context.Cards.Get("NEC_MON_001").CreateCard(100, false);
            var ghoulA = session.Context.Cards.Get("NEC_MON_002").CreateCard(101, false);
            var ghoulB = session.Context.Cards.Get("NEC_MON_002").CreateCard(102, false);
            session.Context.Player.Deck.AddToHand(bone);
            session.Context.Player.Deck.AddToHand(ghoulA);
            var random = session.PreviewFusion(100, 101);
            Assert.AreEqual(2, random.Cost, "Lv1 융합 비용 2");
            Assert.IsTrue(random.Random, "뼈 병사 + 구울은 고정 레시피가 아니다");
            Assert.IsNull(random.ResultCardId);

            session.Context.Player.Deck.AddToHand(ghoulB);
            var fixedRecipe = session.PreviewFusion(101, 102);
            Assert.AreEqual("NEC_MON_013", fixedRecipe.ResultCardId, "FUS_001 식인 구울");
            Assert.IsFalse(fixedRecipe.Random);
            Assert.AreEqual(2, fixedRecipe.Cost);
            Assert.IsTrue(fixedRecipe.CanConfirm);

            Assert.IsTrue(session.TryFuse(101, 102));
            Assert.AreEqual(1, session.Context.Player.CurrentCrystal, "3 - 2");
            Assert.AreEqual(0, session.Context.Player.FusionCharge, "충전 1 - 1");
            Assert.IsTrue(session.Context.Player.Deck.Hand.Any(c => c.CardId == "NEC_MON_013"));
            Assert.IsFalse(session.Context.Player.Deck.Hand.Any(c => c.InstanceId == 101));
            Assert.IsFalse(session.Context.Player.Deck.Hand.Any(c => c.InstanceId == 102));
        }

        [Test]
        public void BattleEnd_MatchesCoreOutcome_AndDoesNotAdvanceNode()
        {
            var session = Guide(SlotPosition.Front, SlotPosition.Middle);
            for (int i = 0; i < 40 && session.Context.Outcome == BattleOutcome.None; i++)
                Assert.IsTrue(session.TryEndTurn(), "안내가 끝난 뒤에는 턴 종료가 된다");

            Assert.AreNotEqual(BattleOutcome.None, session.Context.Outcome);
            Assert.AreEqual(session.Context.Outcome, session.Capture().Outcome);
            Assert.IsTrue(session.Run.TutorialCompleted);
            Assert.AreEqual(System.Math.Max(0, session.Context.Player.CurrentHP), session.Run.CurrentHp);
            Assert.AreEqual(1, session.Run.Floor);
            Assert.AreEqual(1, session.Run.Node);
            if (session.Context.Outcome == BattleOutcome.Defeat)
                Assert.AreEqual(RunOutcome.Defeat, session.Run.Outcome);
            else
                Assert.AreEqual(RunOutcome.InProgress, session.Run.Outcome, "승리 보상 화면 전에는 노드를 넘기지 않는다");
            Assert.IsFalse(session.TryEndTurn());
        }

        // ---- GUI-08: 선택 대기 상태 안내 (기회 포착 버리기 D-63, 토큰 교체 `09` §3) ----

        [Test]
        public void GUI08_DiscardWait_ShowsPrompt_HandSelectable_BlocksOtherInputs()
        {
            var session = BattleScreenSession.Start(NewRun(false), Data);
            Give(session, "NEC_MON_001", 901);
            Give(session, "NEU_ACT_001", 900);
            Assert.IsTrue(session.TryPlay(900, null));

            var snap = session.Capture();
            Assert.AreEqual(BattleChoiceMode.Discard, snap.Choice);
            StringAssert.Contains("버릴 카드", snap.ChoicePrompt);
            Assert.AreEqual(1, snap.PendingDiscards);
            Assert.IsTrue(snap.Hand.All(c => c.Selectable), "손패는 전부 버릴 수 있다");
            Assert.IsTrue(snap.Hand.All(c => !c.Playable), "대기 중에는 카드를 쓸 수 없다");
            Assert.IsTrue(snap.Allies.All(a => !a.Selectable));
            Assert.IsFalse(snap.EndTurnEnabled);
            StringAssert.Contains("버릴 카드", snap.EndTurnBlockedReason, "턴 종료가 막힌 이유");
            Assert.IsFalse(session.TryEndTurn());
            Assert.IsFalse(session.TrySummon(901, SlotPosition.Back));
            Assert.AreEqual(BattleChoiceMode.Discard, session.Capture().Choice, "다른 입력으로 대기가 풀리지 않는다");
        }

        [Test]
        public void GUI08_DiscardPick_RestoresNormalUi_IgnoresSecondPick()
        {
            var session = BattleScreenSession.Start(NewRun(false), Data);
            Give(session, "NEU_ACT_001", 900);
            Assert.IsTrue(session.TryPlay(900, null));
            var waiting = session.Capture();
            int handBefore = waiting.Hand.Length;
            int discardBefore = waiting.DiscardCount;

            Assert.IsTrue(session.TryDiscard(waiting.Hand[0].InstanceId));
            var after = session.Capture();
            Assert.AreEqual(BattleChoiceMode.None, after.Choice);
            Assert.IsNull(after.ChoicePrompt);
            Assert.AreEqual(0, after.PendingDiscards);
            Assert.IsNull(after.EndTurnBlockedReason);
            Assert.IsTrue(after.EndTurnEnabled, "고른 뒤 턴 종료가 다시 열린다");
            Assert.IsTrue(after.Hand.All(c => !c.Selectable));
            Assert.AreEqual(handBefore - 1, after.Hand.Length);
            Assert.AreEqual(discardBefore + 1, after.DiscardCount);

            Assert.IsFalse(session.TryDiscard(after.Hand[0].InstanceId), "대기가 끝난 뒤의 버리기 입력은 무시");
            Assert.AreEqual(handBefore - 1, session.Capture().Hand.Length, "두 번 버리지 않는다");
            Assert.IsTrue(session.TryEndTurn());
        }

        [Test]
        public void GUI08_ReplaceWait_OnlyFrontSelectable_ThenRestores()
        {
            var session = BattleScreenSession.Start(NewRun(false), Data);
            var ctx = session.Context;
            for (int i = 0; i < 3; i++)
            {
                Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(MonsterFactory.Token(4, 2, 0), null, ctx));
                ctx.Queue.Process();
            }
            Assert.AreEqual(SummonResult.WaitingReplace, ctx.Field.TrySummonAlly(MonsterFactory.Token(4, 2, 0), null, ctx));

            var snap = session.Capture();
            Assert.AreEqual(BattleChoiceMode.Replace, snap.Choice);
            StringAssert.Contains("교체", snap.ChoicePrompt);
            Assert.IsTrue(snap.Allies[(int)SlotPosition.Front].Selectable, "Front 아군만 고른다 (`09` §3)");
            Assert.IsFalse(snap.Allies[(int)SlotPosition.Middle].Selectable);
            Assert.IsFalse(snap.Allies[(int)SlotPosition.Back].Selectable);
            Assert.IsTrue(snap.Hand.All(c => !c.Selectable && !c.Playable));
            Assert.IsFalse(snap.EndTurnEnabled);
            StringAssert.Contains("교체", snap.EndTurnBlockedReason);

            Assert.IsFalse(session.TryReplace(snap.Allies[(int)SlotPosition.Middle].UnitId), "Front가 아니면 거부");
            Assert.AreEqual(BattleChoiceMode.Replace, session.Capture().Choice);

            string front = snap.Allies[(int)SlotPosition.Front].UnitId;
            Assert.IsTrue(session.TryReplace(front));
            var after = session.Capture();
            Assert.AreEqual(BattleChoiceMode.None, after.Choice);
            Assert.IsTrue(after.Allies[(int)SlotPosition.Front].Occupied);
            Assert.AreNotEqual(front, after.Allies[(int)SlotPosition.Front].UnitId, "Front가 새 토큰으로 바뀐다");
            Assert.IsTrue(after.EndTurnEnabled);
            Assert.IsFalse(session.TryReplace(after.Allies[(int)SlotPosition.Front].UnitId), "대기가 끝난 뒤 교체 입력은 무시");
        }

        // ---- GUI-09: 고른 카드가 필요한 카드 (묘지 도굴, 연금술) ----

        [Test]
        public void GUI09_GraveRob_NoMonsterInDiscard_NotPlayable()
        {
            var session = BattleScreenSession.Start(NewRun(false), Data);
            var deck = session.Context.Player.Deck;
            session.Context.Player.CurrentCrystal = 3;
            Give(session, "NEC_SKL_004", 900);
            deck.DiscardFromHand(Give(session, "NEC_SKL_003", 901));

            var view = session.Capture().Hand.Single(c => c.InstanceId == 900);
            Assert.AreEqual(CardPick.DiscardMonster, view.Pick);
            Assert.IsFalse(view.Playable, "버린 더미에 몬스터가 없으면 쓸 수 없다");
            Assert.IsEmpty(session.CardChoices(900));
            Assert.IsFalse(session.TryPlayWithCard(900, 901));
            Assert.AreEqual(3, session.Context.Player.CurrentCrystal);
        }

        [Test]
        public void GUI09_GraveRob_PicksDiscardMonster_ToHand_Once()
        {
            var session = BattleScreenSession.Start(NewRun(false), Data);
            var deck = session.Context.Player.Deck;
            session.Context.Player.CurrentCrystal = 3;
            var rob = Give(session, "NEC_SKL_004", 900);
            var ghoul = Give(session, "NEC_MON_002", 901);
            var skill = Give(session, "NEC_SKL_003", 902);
            deck.DiscardFromHand(ghoul);
            deck.DiscardFromHand(skill);

            Assert.IsTrue(session.Capture().Hand.Single(c => c.InstanceId == 900).Playable);
            CollectionAssert.AreEqual(new[] { 901 }, session.CardChoices(900).Select(c => c.InstanceId).ToArray(),
                "버린 더미의 몬스터만 (`17` NEC_SKL_004)");
            Assert.IsFalse(session.TryPlay(900, null), "고르지 않고는 쓸 수 없다");
            Assert.IsFalse(session.TryPlayWithCard(900, 902), "몬스터가 아닌 카드는 고를 수 없다");
            Assert.AreEqual(3, session.Context.Player.CurrentCrystal, "거부되면 비용을 쓰지 않는다");

            Assert.IsTrue(session.TryPlayWithCard(900, 901));
            Assert.AreEqual(2, session.Context.Player.CurrentCrystal, "비용 1");
            Assert.AreEqual(CardZone.Hand, ghoul.Zone, "고른 몬스터가 손패로");
            Assert.AreNotEqual(CardZone.Hand, rob.Zone);
            Assert.AreEqual(CardZone.DiscardPile, skill.Zone);

            Assert.IsFalse(session.TryPlayWithCard(900, 901), "같은 카드로 두 번 쓰지 않는다");
            Assert.AreEqual(2, session.Context.Player.CurrentCrystal);
        }

        [Test]
        public void GUI09_Alchemy_PicksHandMonster_NotItself()
        {
            var session = BattleScreenSession.Start(NewRun(false), Data);
            session.Context.Player.CurrentCrystal = 3;
            var alchemy = Give(session, "NEU_ACT_002", 900);
            var ghoul = Give(session, "NEC_MON_002", 901);
            int ghoulCost = session.Context.Cards.Get("NEC_MON_002").CostFor(false);
            int alchemyCost = session.Context.Cards.Get("NEU_ACT_002").CostFor(false);

            var view = session.Capture().Hand.Single(c => c.InstanceId == 900);
            Assert.AreEqual(CardPick.HandMonster, view.Pick);
            var choices = session.CardChoices(900);
            CollectionAssert.Contains(choices.Select(c => c.InstanceId).ToArray(), 901);
            Assert.IsFalse(choices.Any(c => c.InstanceId == 900), "자기 자신은 고르지 않는다");
            Assert.IsTrue(choices.All(c => c.Type == CardType.Monster));

            Assert.IsTrue(session.TryPlayWithCard(900, 901));
            Assert.AreEqual(CardZone.ExhaustPile, ghoul.Zone, "고른 몬스터는 소멸 (`10`)");
            Assert.AreEqual(3 - alchemyCost + ghoulCost * 2, session.Context.Player.CurrentCrystal, "비용 × 2 Crystal");
            Assert.AreNotEqual(CardZone.Hand, alchemy.Zone);
        }

        static RuntimeCard Give(BattleScreenSession session, string cardId, int instanceId)
        {
            var card = session.Context.Cards.Get(cardId).CreateCard(instanceId, false);
            Assert.IsTrue(session.Context.Player.Deck.AddToHand(card));
            return card;
        }

        static BattleScreenSession Guide(SlotPosition boneSlot, SlotPosition ghoulSlot)
        {
            var session = BattleScreenSession.Start(NewRun(true), Data);
            Assert.IsTrue(session.TrySummon(Id(session, "NEU_MON_001"), SlotPosition.Front));
            var shard = Ally(session, "NEU_MON_001");
            Assert.IsTrue(session.TryPlay(Id(session, "NEC_SKL_001"), shard.UnitId));
            Assert.IsTrue(session.TrySacrifice(shard.UnitId));
            Assert.IsTrue(session.TrySummon(Id(session, "NEC_MON_001"), boneSlot));
            Assert.IsTrue(session.TrySummon(Id(session, "NEC_MON_002"), ghoulSlot));
            Assert.AreEqual(0, session.TutorialStep);
            return session;
        }

        static RunState NewRun(bool tutorial)
        {
            return RunFlow.NewRun("RUN-T", 3, "NEC", BattleScreenSession.StartHp, BattleScreenSession.NecStartDeck,
                new[] { BattleScreenSession.StartRelicId }, tutorialEnabled: tutorial);
        }

        static int Id(BattleScreenSession session, string cardId)
        {
            return session.Context.Player.Deck.Hand.First(c => c.CardId == cardId).InstanceId;
        }

        static RuntimeMonster Ally(BattleScreenSession session, string dataId)
        {
            return session.Context.Allies.Single(a => a.DataId == dataId && !a.IsDead);
        }
    }
}
