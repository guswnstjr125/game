using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>IMP-093 (#389) 함정이 전투 화면 모델에 나오는 값: 설치 칸, 예고의 발동할 함정, 불가 사유, 안내 T14 (DC-UI-BTL-06·10).</summary>
    [Category("IMP_093")]
    public sealed class Imp093TrapScreenTests
    {
        const string Thorn = "RD15_C_COM_TR01", Smoke = "RD15_C_COM_TR04", Marker = "RD15_C_BEA_TR06", Net = "RD15_C_BEA_TR03";

        static BattleScreenSession Open() => OfficialBattleFixture.Open("ENC.F1.N1", "BEA", 100);

        static void Install(BattleScreenSession s, string id) =>
            Assert.IsTrue(s.TryPlay(s.BeginCard(OfficialBattleFixture.Give(s, id).InstanceId)), id);

        [Test]
        public void Slots_ShowOrderConditionEffectAndNoLimitWhenThereIsNone()
        {
            var s = Open();
            Assert.IsEmpty(s.Capture().Traps);
            Install(s, Marker);
            Install(s, Net);
            var traps = s.Capture().Traps;
            CollectionAssert.AreEqual(new[] { (1, Marker), (2, Net) }, traps.Select(t => (t.Order, t.CardId)));
            Assert.AreEqual((TrapCondition.EnemyStatusApplied, "STATUS_POISON"), (traps[0].Condition, traps[0].ConditionStatusId));
            Assert.AreEqual((TrapStepKind.Damage, 5, false), (traps[0].Effects.Single().Kind, traps[0].Effects.Single().Amount, traps[0].Effects.Single().AllEnemies));
            Assert.AreEqual((TrapStepKind.Damage, 4, true), (traps[1].Effects.Single().Kind, traps[1].Effects.Single().Amount, traps[1].Effects.Single().AllEnemies));
            Assert.IsTrue(traps.All(t => t.RoundsLeft == null));
        }

        [Test]
        public void Intent_NamesTheTrapsThatWillFire_AndTheyDoFireInThatOrder()
        {
            var s = Open();
            Install(s, Smoke);
            Install(s, Thorn);
            Install(s, Thorn);
            var attackers = s.Capture().Enemies.Where(e => e.Occupied && e.IntentInfo.Action == IntentAction.Attack).ToArray();
            Assert.IsNotEmpty(attackers);
            foreach (var enemy in attackers) CollectionAssert.AreEqual(new[] { 2, 3 }, enemy.IntentInfo.Traps, enemy.DataId);
            var sink = new RecordingBattleEventSink();
            s.Context.EventSink = sink;
            var expected = s.Context.Traps.Installed.Skip(1).Select(t => (int?)t.Card.InstanceId).ToArray();
            Assert.IsTrue(s.TryEndTurn());
            CollectionAssert.AreEqual(expected, sink.SnapshotBatches().SelectMany(b => b.Events).Where(e => e.Kind == BattleEventKind.TrapFired).Take(2).Select(e => e.CardInstanceId).ToArray());
        }

        [Test]
        public void HandCard_IsATrap_AndSaysWhyItCannotBeInstalled()
        {
            var s = Open();
            for (int i = 0; i < TrapZone.Limit; i++) Install(s, Thorn);
            var card = OfficialBattleFixture.Give(s, Thorn);
            var view = s.Capture().Hand.Single(c => c.InstanceId == card.InstanceId);
            Assert.AreEqual((CardInputType.Trap, false, "함정은 3개까지 설치"), (view.Input, view.Playable, view.BlockedReason));
        }

        [Test]
        public void Guide_T14_AppearsWithTheFirstTrapInHand()
        {
            var s = Open();
            var view = new RunViewModel { Screen = RunScreen.Battle };
            var settings = new AppSettings { TutorialEnabled = true };
            foreach (var id in GuideFlow.Ids.Where(i => i != "T14")) settings.TutorialSeen.Add(id);
            Assert.IsNull(GuideFlow.Next(settings, view, s));
            var card = OfficialBattleFixture.Give(s, Thorn);
            Assert.AreEqual("T14", GuideFlow.Next(settings, view, s));
            Assert.AreEqual(card.InstanceId, GuideFlow.CardOf("T14", s.Capture()).InstanceId);
        }
    }
}
