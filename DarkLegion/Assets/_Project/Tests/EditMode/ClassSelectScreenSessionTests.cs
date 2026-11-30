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
        public void FreshMeta_ShowsFiveClassesWithOnlyNecSelectableAndLockedTextFromCoreCondition()
        {
            var rows = new ClassSelectScreenSession(MetaSaveDTO.New()).Rows();
            CollectionAssert.AreEqual(new[] { "NEC", "ELE", "BEA", "HOL", "NEU" }, rows.Select(r => r.ClassId).ToArray());
            CollectionAssert.AreEqual(new[] { true, false, false, false, false }, rows.Select(r => r.Selectable).ToArray());
            Assert.AreEqual("네크로맨서", rows[0].Name);
            Assert.AreEqual((80, 0, "REL_BLOOD_CHALICE", 10), (rows[0].Hp, rows[0].Gold, rows[0].RelicId, rows[0].DeckCount));
            Assert.AreEqual((80, 40, "REL_CURSED_SKULL"), (rows[4].Hp, rows[4].Gold, rows[4].RelicId));
            Assert.AreEqual(85, rows[3].Hp, "신성 HP 85 (`18` §2)");
            Assert.AreEqual("", rows[0].UnlockText);
            StringAssert.Contains("해금 조건: 없음", rows[1].UnlockText);
            StringAssert.Contains("영혼 80", rows[1].UnlockText);
            StringAssert.Contains("조건 충족 · 재화 부족", rows[1].UnlockText);
            StringAssert.Contains("2층 클리어 0/1", rows[2].UnlockText);
            StringAssert.Contains("조건 미충족 · 재화 부족", rows[2].UnlockText);
            StringAssert.Contains("3층 클리어 0/1", rows[3].UnlockText);
            StringAssert.Contains("4층 클리어 0/1", rows[4].UnlockText);
        }

        [Test]
        public void PurchasedClass_BecomesSelectableAndStartsRunWithItsLoadout()
        {
            var meta = MetaSaveDTO.New();
            meta.UnlockedClasses.Add("NEU");
            var session = new ClassSelectScreenSession(meta);
            Assert.IsTrue(session.Rows().Single(r => r.ClassId == "NEU").Selectable);
            Assert.Throws<System.InvalidOperationException>(() => session.Start("R", 1, "ELE", false), "잠긴 클래스는 시작할 수 없다");

            var run = session.Start("R-NEU", 7, "NEU", false);
            Assert.AreEqual(RunMode.FiveFloors, run.Mode);
            Assert.AreEqual(("NEU", 80, 80, 40), (run.StartClass, run.MaxHp, run.CurrentHp, run.Gold));
            CollectionAssert.AreEqual(new[] { "REL_CURSED_SKULL" }, run.Relics);
            CollectionAssert.AreEqual(ClassSelectionFlow.StartDeck("NEU"), run.Deck.Select(c => c.CardId).ToArray());
            Assert.AreEqual("NEU", session.DefaultClassId);
        }

        [Test]
        public void FiveFloorMap_Shows45NodesAndLetsShopAndSanctuaryNodesBePassed()
        {
            var data = StageOneBattleSim.Loaded();
            var run = ClassSelectionFlow.StartNewRun("R-MAP", 3, "NEC", MetaSaveDTO.New());
            var map = new RunMapSession(run, data);
            var snap = map.Capture();
            Assert.AreEqual((5, 45), (snap.Floors, snap.Nodes.Length));
            Assert.AreEqual("F5-N9", snap.Nodes.Last().Id);
            Assert.AreEqual(NodeKind.Boss, snap.Nodes.Last().Kind);

            run.Floor = 2;
            run.StageIndex = 5;
            var shop = map.Capture().Nodes.Single(n => n.State == MapNodeState.Current);
            Assert.AreEqual(("F2-N6", NodeKind.Shop, true), (shop.Id, shop.Kind, shop.Enterable));
        }

        [Test]
        public void FiveFloorRun_FloorBossAdvancesToNextFloorAndLastBossWins()
        {
            var run = ClassSelectionFlow.StartNewRun("R-FLOOR", 3, "NEC", MetaSaveDTO.New());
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
            var five = ClassSelectionFlow.StartNewRun("R-SAVE", 9, "BEA", UnlockedMeta("BEA"));
            var restored = RunSave.Restore(SaveJson.Read(SaveJson.Write(RunSave.Capture(five, RunSavePhase.Map))), StageOneBattleSim.Loaded());
            Assert.AreEqual((RunMode.FiveFloors, "BEA"), (restored.Mode, restored.StartClass));
            CollectionAssert.AreEqual(five.Relics, restored.Relics);

            var two = RunMapSession.NewNecRun(StageOneBattleSim.Loaded(), 5, false).Run;
            var twoSave = RunSave.Capture(two, RunSavePhase.Map);
            Assert.AreEqual(1, twoSave.SaveVersion);
            Assert.AreEqual(RunMode.TwoFloors, RunSave.Restore(SaveJson.Read(SaveJson.Write(twoSave)), StageOneBattleSim.Loaded()).Mode);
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
