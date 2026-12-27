using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// 18노드 맵과 전투 결과·보상 선택 화면의 값 (`37` §1·§2, `03` §2, D-16·D-37·D-66·D-67·D-73·D-75).
    /// 기대값은 노드 템플릿(`RunMap.KindOf`, 1단계 빌드)과 NEC 시작 값(HP 80, 덱 10장, 피의 잔),
    /// `Reward_EliteRelic` 1층 후보(A·B·C)에서 손으로 계산했다.
    /// </summary>
    [Category("Stage1")]
    public class RunMapSessionTests
    {
        static GameDataLoadResult Data => StageOneBattleSim.Loaded();

        static RunMapSession NewMap(bool tutorial = false) => RunMapSession.NewNecRun(Data, 20260601L, tutorial);

        static BattleResultView Win(RunMapSession map)
        {
            var session = map.EnterBattle();
            Assert.AreEqual(BattleOutcome.Victory, session.Context.EvaluateOutcome(session.Context.Player.CurrentHP, 0));
            return map.Result();
        }

        [Test]
        public void FiveFloorRun_ShowsFortyFiveNodes_AndTracksFloorThreeEntry()
        {
            var run = RunFlow.NewRun("RUN-5", 7, "NEC", 80, StageOneBattleSim.NecStartDeck,
                new[] { "REL_BLOOD_CHALICE" }, mode: RunMode.FiveFloors);
            var map = new RunMapSession(run, Data);
            var snap = map.Capture();
            Assert.AreEqual(45, snap.Nodes.Length);
            Assert.AreEqual(("F1-N1", MapNodeState.Current), (snap.Nodes[0].Id, snap.Nodes[0].State));
            Assert.AreEqual(("F5-N9", MapNodeState.Upcoming), (snap.Nodes[44].Id, snap.Nodes[44].State));
            Assert.AreEqual(NodeKind.Shop, snap.Nodes[14].Kind);

            for (int i = 0; i < 18; i++) RunFlow.CompleteNode(run);
            snap = map.Capture();
            Assert.AreEqual(("F2-N9", MapNodeState.Visited), (snap.Nodes[17].Id, snap.Nodes[17].State));
            Assert.AreEqual(("F3-N1", MapNodeState.Current), (snap.Nodes[18].Id, snap.Nodes[18].State));
        }

        [Test]
        public void NewRun_ShowsFortyFiveNodes_FirstOneCurrent()
        {
            var snap = NewMap().Capture();

            Assert.AreEqual(45, snap.Nodes.Length, "5층 × 9노드");
            Assert.AreEqual(5, snap.Floors);
            Assert.AreEqual(1, snap.Floor);
            Assert.AreEqual(1, snap.Node);
            Assert.AreEqual(80, snap.Hp);
            Assert.AreEqual(80, snap.MaxHp);
            Assert.AreEqual(0, snap.Gold);
            Assert.AreEqual(10, snap.DeckCount, "NEC 시작 덱 10장");
            CollectionAssert.AreEqual(new[] { "REL_BLOOD_CHALICE" }, snap.Relics);
            Assert.AreEqual(RunOutcome.InProgress, snap.Outcome);

            Assert.AreEqual(NodeKind.Event, snap.Nodes[5].Kind, "F1-N6 이벤트");
            Assert.AreEqual(NodeKind.Shop, snap.Nodes[14].Kind, "F2-N6 상점");
            Assert.AreEqual("F1-N1", snap.Nodes[0].Id);
            Assert.AreEqual("F5-N9", snap.Nodes[44].Id);
            Assert.AreEqual(MapNodeState.Current, snap.Nodes[0].State);
            Assert.IsTrue(snap.Nodes[0].Enterable);
            Assert.IsTrue(snap.Nodes.Skip(1).All(x => x.State == MapNodeState.Upcoming && !x.Enterable));
        }

        [Test]
        public void CurrentEvent_CannotOpenAsBattle()
        {
            var map = NewMap();
            map.Run.StageIndex = 2; // F1-N3 이벤트

            var snap = map.Capture();
            Assert.AreEqual(MapNodeState.Current, snap.Nodes[2].State);
            Assert.AreEqual(NodeKind.Event, snap.Nodes[2].Kind);
            Assert.IsFalse(snap.Nodes[2].Enterable, "LG-04: 레거시 RunMapSession은 비전투 노드를 열지 않는다");
            Assert.IsFalse(map.CanEnter(1, 3));
            Assert.IsFalse(map.CanEnter(1, 4), "현재 노드가 아니면 들어갈 수 없다");
            Assert.Throws<System.InvalidOperationException>(() => map.EnterBattle());
            Assert.AreEqual(MapNodeState.Visited, snap.Nodes[0].State);
            Assert.AreEqual(MapNodeState.Visited, snap.Nodes[1].State);
        }

        [Test]
        public void SecondFloor_CurrentNodeIsInSecondRow()
        {
            var map = NewMap();
            map.Run.Floor = 2;
            map.Run.StageIndex = 4; // F2-N5 엘리트

            var snap = map.Capture();
            Assert.AreEqual(MapNodeState.Visited, snap.Nodes[0].State, "1층은 모두 지나갔다");
            Assert.AreEqual(MapNodeState.Visited, snap.Nodes[8].State);
            Assert.AreEqual(MapNodeState.Visited, snap.Nodes[9 + 3].State, "F2-N4");
            Assert.AreEqual(MapNodeState.Current, snap.Nodes[9 + 4].State);
            Assert.IsTrue(map.CanEnter(2, 5), "엘리트 전투는 들어갈 수 있다");
            Assert.AreEqual(MapNodeState.Upcoming, snap.Nodes[9 + 5].State);
        }

        [Test]
        public void EnterBattle_UsesRunStateAndNodeSeed()
        {
            var map = NewMap();
            var session = map.EnterBattle();

            Assert.AreSame(map.Run, session.Run);
            Assert.AreEqual(1, session.Capture().Floor);
            Assert.AreEqual(1, session.Capture().Node);
            Assert.AreEqual(80, session.Capture().Hp);
            Assert.AreEqual(BattleOutcome.None, session.Context.Outcome);
            Assert.Throws<System.InvalidOperationException>(() => map.EnterBattle(), "전투가 끝나기 전에 다시 들어갈 수 없다");
        }

        [Test]
        public void Victory_ShowsRewardChoices_WithoutAdvancing()
        {
            var map = NewMap();
            var result = Win(map);

            Assert.AreEqual(BattleOutcome.Victory, result.Battle);
            Assert.AreEqual("F1-N1", result.NodeId);
            Assert.AreEqual(NodeKind.Battle, result.Kind);
            Assert.AreEqual(80, result.HpBefore);
            Assert.AreEqual(80, result.HpAfter);
            Assert.IsTrue(result.CanConfirm);
            Assert.IsFalse(result.NeedsRelicChoice);
            Assert.AreEqual(3, result.CardChoices.Length, "카드 3택1 (D-37)");
            var expected = RewardFlow.ForBattle(map.Run, NodeKind.Battle, Data);
            CollectionAssert.AreEqual(expected.CardChoices, result.CardChoices, "보상 난수는 노드 시드에서 같은 값 (D-75)");
            Assert.AreEqual(expected.Gold, result.RewardGold);
            var row = Data.Rewards.Row(NodeKind.Battle, 1);
            Assert.That(result.RewardGold, Is.InRange(row.GoldMin, row.GoldMax));
            Assert.AreEqual(1, map.Run.Node, "결과를 보는 동안 노드는 그대로");
            Assert.AreEqual(0, map.Run.Gold, "확정 전에는 골드도 그대로");
            Assert.AreEqual(10, map.Run.Deck.Count);
            CollectionAssert.AreEqual(result.CardChoices, map.Result().CardChoices, "다시 읽어도 같은 후보");
        }

        [Test]
        public void ConfirmCard_AddsChosenCardAndGold_AdvancesOnce()
        {
            var map = NewMap();
            var result = Win(map);

            Assert.IsTrue(map.ConfirmReward(1, null));
            var snap = map.Capture();
            Assert.AreEqual(2, snap.Node);
            Assert.AreEqual(result.RewardGold, snap.Gold);
            Assert.AreEqual(11, snap.DeckCount, "10장 + 고른 카드 1장");
            Assert.AreEqual(result.CardChoices[1], map.Run.Deck.Last().CardId, "고른 카드가 덱 끝에 들어간다");
            Assert.AreEqual(MapNodeState.Visited, snap.Nodes[0].State);
            Assert.AreEqual(MapNodeState.Current, snap.Nodes[1].State);

            Assert.IsFalse(map.ConfirmReward(1, null), "두 번째 확정은 아무것도 바꾸지 않는다");
            Assert.AreEqual(2, map.Capture().Node);
            Assert.AreEqual(result.RewardGold, map.Capture().Gold, "골드 중복 지급 없음");
            Assert.AreEqual(11, map.Capture().DeckCount);
        }

        [Test]
        public void ConfirmSkip_TakesGoldOnly()
        {
            var map = NewMap();
            var result = Win(map);

            Assert.IsTrue(map.ConfirmReward(null, null));
            Assert.AreEqual(10, map.Capture().DeckCount);
            Assert.AreEqual(result.RewardGold, map.Capture().Gold);
            Assert.AreEqual(2, map.Capture().Node);
        }

        [Test]
        public void ConfirmReward_WithBadInput_ChangesNothingAndCanRetry()
        {
            var map = NewMap();
            var result = Win(map);

            Assert.IsFalse(map.ConfirmReward(3, null), "카드 후보는 0~2");
            Assert.IsFalse(map.ConfirmReward(-1, null));
            Assert.IsFalse(map.ConfirmReward(null, 0), "유물 후보가 없는 보상에 유물을 고를 수 없다");
            Assert.AreEqual(1, map.Capture().Node);
            Assert.AreEqual(0, map.Capture().Gold);
            Assert.AreEqual(10, map.Capture().DeckCount);

            Assert.IsTrue(map.ConfirmReward(0, null), "잘못된 입력 뒤에도 바로 확정할 수 있다");
            Assert.AreEqual(2, map.Capture().Node);
            Assert.AreEqual(result.RewardGold, map.Capture().Gold);
        }

        [Test]
        public void Defeat_EndsRun_NoRewardToConfirm()
        {
            var map = NewMap();
            var session = map.EnterBattle();
            session.Context.Player.CurrentHP = 0;
            Assert.AreEqual(BattleOutcome.Defeat, session.Context.EvaluateOutcome(0, 2));

            var result = map.Result();
            Assert.AreEqual(BattleOutcome.Defeat, result.Battle);
            Assert.AreEqual(RunOutcome.Defeat, result.Run);
            Assert.AreEqual(0, result.HpAfter);
            Assert.IsFalse(result.CanConfirm);
            Assert.AreEqual(0, result.CardChoices.Length);
            Assert.AreEqual(0, result.RewardGold);

            Assert.IsFalse(map.ConfirmReward(null, null));
            Assert.AreEqual(1, map.Capture().Node, "패배하면 노드가 넘어가지 않는다");
            Assert.AreEqual(RunOutcome.Defeat, map.Capture().Outcome);
            Assert.IsTrue(map.Capture().Nodes.All(x => !x.Enterable));
        }

        [Test]
        public void Result_BeforeBattleEnds_Throws()
        {
            var map = NewMap();
            Assert.Throws<System.InvalidOperationException>(() => map.Result(), "전투를 시작하기 전");
            map.EnterBattle();
            Assert.Throws<System.InvalidOperationException>(() => map.Result(), "전투가 끝나기 전");
        }

        [Test]
        public void EliteVictory_RequiresRelicChoice_ThenAddsIt()
        {
            var map = NewMap();
            map.Run.StageIndex = 4; // F1-N5 엘리트
            var result = Win(map);

            Assert.AreEqual(NodeKind.Elite, result.Kind);
            Assert.IsTrue(result.NeedsRelicChoice);
            CollectionAssert.AreEqual(new[] { "REL_COM_001", "REL_COM_002", "REL_COM_003" }, result.RelicChoices, "Reward_EliteRelic 1층 A·B·C (시작 유물과 겹치지 않음)");
            Assert.AreEqual(3, result.CardChoices.Length);

            Assert.IsFalse(map.ConfirmReward(null, null), "유물을 고르지 않으면 확정되지 않는다");
            Assert.IsFalse(map.ConfirmReward(0, null));
            Assert.IsFalse(map.ConfirmReward(null, 3));
            Assert.AreEqual(5, map.Capture().Node);
            Assert.AreEqual(0, map.Run.Gold, "확정하지 않았으므로 골드도 그대로");
            Assert.AreEqual(1, map.Run.Relics.Count);

            Assert.IsTrue(map.ConfirmReward(2, 1));
            Assert.AreEqual(6, map.Capture().Node);
            CollectionAssert.AreEqual(new[] { "REL_BLOOD_CHALICE", "REL_COM_002" }, map.Run.Relics);
            Assert.AreEqual(11, map.Capture().DeckCount);
            Assert.AreEqual(result.RewardGold, map.Capture().Gold);
            Assert.IsFalse(map.ConfirmReward(null, 1), "유물 중복 지급 없음");
            Assert.AreEqual(2, map.Run.Relics.Count);
        }

        [Test]
        public void BossVictoryOnLastFloor_GivesBossRelicAndEndsRunAsVictory()
        {
            var map = NewMap();
            map.Run.Floor = 2;
            map.Run.StageIndex = 8; // F2-N9 보스: 5층 런에서는 3층으로 진행
            var f2Result = Win(map);
            Assert.AreEqual(NodeKind.Boss, f2Result.Kind);
            Assert.AreEqual(Data.Rewards.BossRelic(2), f2Result.AutoRelic);
            Assert.IsTrue(map.ConfirmReward(null, null));
            Assert.AreEqual((RunOutcome.InProgress, 3, 1), (map.Capture().Outcome, map.Capture().Floor, map.Capture().Node), "LG-01: 2층 보스 완료 후 3층 이동");

            map.Run.Floor = 5;
            map.Run.StageIndex = 8; // F5-N9 최종 보스
            var result = Win(map);
            Assert.AreEqual(NodeKind.Boss, result.Kind);
            Assert.IsFalse(result.NeedsRelicChoice, "보스 유물은 자동 지급 (D-16)");
            Assert.IsNotNull(result.AutoRelic);
            Assert.AreEqual(Data.Rewards.BossRelic(5), result.AutoRelic);
            Assert.IsTrue(map.ConfirmReward(null, null));
            Assert.AreEqual(RunOutcome.Victory, map.Capture().Outcome, "5층 최종 보스를 잡고 보상을 확정하면 런 승리");
            CollectionAssert.Contains(map.Capture().Relics, result.AutoRelic);
            Assert.IsTrue(map.Capture().Nodes.All(x => !x.Enterable));
        }

        [Test]
        public void Restart_StartsNewRunWithStartValues()
        {
            var map = NewMap();
            var session = map.EnterBattle();
            session.Context.Player.CurrentHP = 0;
            session.Context.EvaluateOutcome(0, 2);
            map.Result();

            map.Restart(7L);

            var snap = map.Capture();
            Assert.AreEqual(RunOutcome.InProgress, snap.Outcome);
            Assert.AreEqual(1, snap.Floor);
            Assert.AreEqual(1, snap.Node);
            Assert.AreEqual(80, snap.Hp);
            Assert.AreEqual(7L, map.Run.RngSeed);
            Assert.IsTrue(snap.Nodes[0].Enterable);
        }
    }
}
