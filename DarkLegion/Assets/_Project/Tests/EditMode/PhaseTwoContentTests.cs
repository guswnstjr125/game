using System.Collections.Generic;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    [Category("Stage2")]
    public sealed class PhaseTwoContentTests
    {
        [Test]
        public void F3N3_ResolvesEventOrSanctuaryDeterministicallyFromNodeSeed()
        {
            var sanctuary = RunAt(2, 3, 3);
            var eventRun = RunAt(1, 3, 3);
            // D-37 hand calculation: seed 2 -> NodeSeed 2017, first random 0.11905; seed 1 -> 1056, first random 0.99477.
            Assert.AreEqual(NodeKind.Sanctuary, RunMap.KindOf(sanctuary));
            Assert.AreEqual(NodeKind.Event, RunMap.KindOf(eventRun));
            Assert.AreEqual(NodeKind.Event, RunMap.KindOf(1, 3, stage1Build: false), "다른 층의 노드 3은 기존 이벤트 유지");
            var data = StageOneBattleSim.Loaded();
            string eventId = EventFlow.Enter(eventRun, data);
            Assert.IsTrue(data.Events.Floor(3).Any(item => item.id == eventId));
            var restored = RunSave.Restore(SaveJson.Read(SaveJson.Write(RunSave.Capture(eventRun, RunSavePhase.Map))), StageOneBattleSim.Loaded());
            Assert.AreEqual(eventId, EventFlow.Enter(restored, data), "저장된 F3 이벤트는 같은 ID로 다시 열린다");
        }

        [Test]
        public void Sanctuary_CompletionAndFreeFusionSurviveSaveAndApplyOnlyOnce()
        {
            var data = StageOneBattleSim.Loaded();
            var files = new MemoryFiles();
            var store = new SaveFileStore("sanctuary", files, StageOneBattleSim.Loaded());
            var mapRun = RunAt(2, 3, 3);
            var map = new RunMapSession(mapRun, data);
            var sanctuaryNode = map.Capture().Nodes.Single(node => node.Id == "F3-N3");
            Assert.AreEqual((NodeKind.Sanctuary, true), (sanctuaryNode.Kind, sanctuaryNode.Enterable));
            Assert.IsTrue(map.VisitFusionSanctuary());
            Assert.AreEqual("F3-N4", mapRun.CurrentNodeId);

            var run = RunAt(2, 3, 3);
            var before = RunSave.Capture(run, RunSavePhase.Map);
            Assert.IsTrue(store.SaveRun(before));

            Assert.IsTrue(store.VisitFusionSanctuaryAndPersist(before));
            Assert.IsFalse(store.VisitFusionSanctuaryAndPersist(before), "낡은 체크포인트 재생은 두 번째 충전을 지급하지 않는다");
            var save = SaveJson.Read(SaveJson.Write(store.LoadRun()));
            var restored = RunSave.Restore(save, StageOneBattleSim.Loaded());
            Assert.AreEqual(("F3-N4", 1, true, true),
                (restored.CurrentNodeId, restored.FusionCharge, restored.FreeFusionUsed, restored.FreeFusionPending));
            CollectionAssert.AreEqual(new[] { "F3-N3" }, restored.VisitedNodeIds);
            Assert.IsFalse(SanctuaryFlow.Visit(restored), "이미 완료한 성소 노드는 재사용할 수 없다");

            var battle = RunBattle.Start(restored, data);
            Assert.IsTrue(battle.Player.FreeFusionAvailable, "다음 전투에만 무료 융합 허가가 전달된다");
            battle.StartPlayerTurn();
            foreach (var card in battle.Player.Deck.Hand.ToArray()) battle.Player.Deck.MoveAfterUse(card, isMonster: false);
            for (int i = 0; i < 6; i++)
                battle.Player.Deck.AddToHand(data.Cards.Get("NEC_MON_013").CreateCard(100 + i, false));

            var levelTwo = battle.Player.Deck.Hand.ToArray();
            battle.Player.CurrentCrystal = 2;
            Assert.AreEqual(FusionError.NotEnoughCrystal, battle.Fuse(levelTwo[0], levelTwo[1]).Error,
                "무료 융합도 Lv2 비용 Crystal 3은 필요하다");
            Assert.IsTrue(battle.Player.FreeFusionAvailable);

            battle.Player.CurrentCrystal = 3;
            var free = battle.Fuse(levelTwo[0], levelTwo[1]);
            Assert.AreEqual(FusionError.None, free.Error);
            Assert.AreEqual(1, battle.Player.FusionCharge, "무료 1회는 노드 완료 충전을 소모하지 않는다");
            Assert.IsFalse(battle.Player.FreeFusionAvailable);
            Assert.AreEqual(0, battle.Player.CurrentCrystal, "Lv2+Lv2 비용 3: 3 − 3");
            Assert.AreEqual(3, data.Cards.Get(free.Result.CardId).Level);
            Assert.AreEqual(FusionError.NotInHand, battle.Fuse(levelTwo[0], levelTwo[1]).Error,
                "사용한 재료 카드는 손패에서 소멸해 다시 쓸 수 없다");

            battle.Player.CurrentCrystal = 3;
            Assert.AreEqual(FusionError.None, battle.Fuse(levelTwo[2], levelTwo[3]).Error);
            Assert.AreEqual(0, battle.Player.FusionCharge, "두 번째 융합은 정상 충전을 사용한다");
            battle.Player.CurrentCrystal = 3;
            Assert.AreEqual(FusionError.NoCharge, battle.Fuse(levelTwo[4], levelTwo[5]).Error,
                "무료 융합은 한 번만 사용 가능");
            Assert.AreEqual(3, battle.Player.CurrentCrystal, "실패한 융합은 비용을 차감하지 않는다");

            battle.Player.CurrentHP = 0;
            Assert.AreEqual(BattleOutcome.Defeat, battle.EvaluateOutcome());
            RunBattle.Finish(restored, battle);
            Assert.AreEqual(RunOutcome.Defeat, restored.Outcome);
            Assert.IsFalse(restored.FreeFusionPending, "무료 사용권은 다음 전투가 끝나면 만료된다");
        }

        [Test]
        public void GraveWhisper_ChoiceAndRewardRestoreWithoutDoubleGrant()
        {
            var data = StageOneBattleSim.Loaded();
            var run = RunAt(1, 3, 3);
            run.NodeEventIds[run.CurrentNodeId] = "EVT_GRAVE_WHISPER";
            Assert.AreEqual("EVT_GRAVE_WHISPER", EventFlow.Enter(run, data));
            Assert.IsTrue(EventFlow.Implemented.Contains("EVT_GRAVE_WHISPER"));
            var screen = new EventScreenSession(3, "EVT_GRAVE_WHISPER", run, data);
            Assert.IsTrue(screen.Choose(1));
            Assert.AreEqual(EventScreenPhase.Picking, screen.Phase);
            Assert.AreEqual(3, screen.Capture().CardChoices.Length);
            Assert.IsTrue(screen.SelectCard(1));
            Assert.IsTrue(screen.Confirm());
            Assert.AreEqual("CUR_005", screen.Result.CursesGained.Single());
            Assert.AreEqual("목소리가 네 이름을 가져간다. 망각이 덱에 스며들고, 무덤 속 손이 카드 세 장을 펼친다.", screen.Result.Text);
            var gainedCard = screen.Result.CardsGained.Single();

            var files = new MemoryFiles();
            var store = new SaveFileStore("grave-whisper", files, StageOneBattleSim.Loaded());
            Assert.IsTrue(store.SaveRun(RunSave.Capture(run, RunSavePhase.Map)));
            Assert.IsTrue(store.SaveEventResult(run, screen.CapturePending()));
            var pending = store.LoadRun();
            var restoredRun = RunSave.Restore(pending, StageOneBattleSim.Loaded());
            var restoredScreen = EventScreenSession.RestorePending(restoredRun, data, pending.Reward.Event);
            Assert.AreEqual(EventScreenPhase.Result, restoredScreen.Phase);
            Assert.AreEqual(gainedCard, restoredScreen.Result.CardsGained.Single());
            Assert.AreEqual(1, restoredRun.Deck.Count(card => card.CardId == "CUR_005"));
            Assert.IsTrue(store.ContinueEventAndPersist(pending));
            Assert.IsFalse(store.ContinueEventAndPersist(pending), "확정된 이벤트 결과는 한 번만 완료된다");
            var after = RunSave.Restore(store.LoadRun(), StageOneBattleSim.Loaded());
            Assert.AreEqual("F3-N4", after.CurrentNodeId);
            Assert.AreEqual(1, after.Deck.Count(card => card.CardId == "CUR_005"));
            Assert.AreEqual(1, after.Deck.Count(card => card.CardId == gainedCard));

            var healingRun = RunAt(1, 3, 3);
            healingRun.NodeEventIds[healingRun.CurrentNodeId] = "EVT_GRAVE_WHISPER";
            healingRun.CurrentHp = 50;
            var healing = new EventScreenSession(3, "EVT_GRAVE_WHISPER", healingRun, data);
            Assert.IsTrue(healing.Choose(2));
            Assert.AreEqual((58, 8), (healingRun.CurrentHp, healing.Result.HpDelta), "HP 50 + 8");
        }

        private static RunState RunAt(long seed, int floor, int node)
        {
            var run = RunFlow.NewRun("RUN-STAGE2-CONTENT", seed, "NEC", 80,
                StageOneBattleSim.NecStartDeck, new string[0], mode: RunMode.FiveFloors);
            run.Floor = floor;
            run.StageIndex = node - 1;
            return run;
        }

        private sealed class MemoryFiles : ISaveFileSystem
        {
            private readonly Dictionary<string, string> _files = new Dictionary<string, string>();
            public void CreateDirectory(string path) { }
            public bool Exists(string path) => _files.ContainsKey(path);
            public string ReadAllText(string path) => _files[path];
            public void WriteAllText(string path, string contents) => _files[path] = contents;
            public void Move(string source, string destination) { _files[destination] = _files[source]; _files.Remove(source); }
            public void Replace(string source, string destination) { _files[destination] = _files[source]; _files.Remove(source); }
            public void Delete(string path) => _files.Remove(path);
            public string[] GetFiles(string path, string pattern) => _files.Keys.Where(key => key.EndsWith(".tmp")).ToArray();
        }
    }
}
