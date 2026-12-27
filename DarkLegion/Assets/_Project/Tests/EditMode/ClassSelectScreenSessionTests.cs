using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>2차 MVP UI 연결 1단계: 클래스 선택 화면과 5층 맵 표시의 Core 경계.</summary>
    [Category("Stage2")]
    public sealed class ClassSelectScreenSessionTests
    {
        [Test]
        public void FiveFloorMap_Shows45Nodes_AndNonBattleNodesAreNotEnteredThroughLegacyRunMapSession()
        {
            var data = StageOneBattleSim.Loaded();
            var run = ClassSelectionFlow.TryStartNewRun("R-MAP", 3, "NEC", RunStartProfile.FromMeta(MetaSaveDTO.New())).Run;
            var map = new RunMapSession(run, data);
            var snap = map.Capture();
            Assert.AreEqual((5, 45), (snap.Floors, snap.Nodes.Length));
            Assert.AreEqual("F5-N9", snap.Nodes.Last().Id);
            Assert.AreEqual(NodeKind.Boss, snap.Nodes.Last().Kind);

            run.Floor = 2;
            run.StageIndex = 5;
            var shop = map.Capture().Nodes.Single(n => n.State == MapNodeState.Current);
            Assert.AreEqual(("F2-N6", NodeKind.Shop, false), (shop.Id, shop.Kind, shop.Enterable));
        }

        [Test]
        public void FiveFloorRun_FloorBossAdvancesToNextFloorAndLastBossWins()
        {
            var run = ClassSelectionFlow.TryStartNewRun("R-FLOOR", 3, "NEC", RunStartProfile.FromMeta(MetaSaveDTO.New())).Run;
            run.Floor = 2;
            run.StageIndex = 8;
            RunFlow.CompleteNode(run);
            Assert.AreEqual("F3-N1", run.CurrentNodeId);
            run.Floor = 5;
            run.StageIndex = 8;
            RunFlow.CompleteNode(run);
            Assert.AreEqual(RunOutcome.Victory, run.Outcome);
        }

        [Test]
        public void FiveFloorSave_RoundTripsClassAndTwoFloorSaveKeepsVersionOne()
        {
            var five = ClassSelectionFlow.TryStartNewRun("R-SAVE", 9, "BEA", RunStartProfile.FromMeta(UnlockedMeta("BEA"))).Run;
            var restored = RunSave.Restore(SaveJson.Read(SaveJson.Write(RunSave.Capture(five, RunSavePhase.Map))));
            Assert.AreEqual((RunMode.FiveFloors, "BEA"), (restored.Mode, restored.StartClass));
            CollectionAssert.AreEqual(five.Relics, restored.Relics);

            var two = RunMapSession.NewNecRun(StageOneBattleSim.Loaded(), 5, false).Run;
            var twoSave = RunSave.Capture(two, RunSavePhase.Map);
            Assert.AreEqual(1, twoSave.SaveVersion);
            Assert.AreEqual(RunMode.TwoFloors, RunSave.Restore(SaveJson.Read(SaveJson.Write(twoSave))).Mode);
            Assert.AreEqual(2, RunMapSession.NewNecRun(StageOneBattleSim.Loaded(), 5, false).Capture().Floors);
        }

        static MetaSaveDTO UnlockedMeta(string classId)
        {
            var meta = MetaSaveDTO.New();
            meta.UnlockedClasses.Add(classId);
            return meta;
        }
    }
}
