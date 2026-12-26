using System;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>IMP-052A (#237) A안 전장 배치 (§7.4.1)와 보스 본체 독립 칸 (DC-UI-BTL-03, RC-UI10·RC-UI11).</summary>
    [Category("IMP_052A")]
    public sealed class Imp052aBattleLayoutTests
    {
        static BattleScreenSession Battle(string encounterId) => OfficialBattleFixture.Open(encounterId);

        static void AssertArea(UiArea area, float x, float y, float width, float height)
        {
            Assert.AreEqual((x, y, width, height), (area.X, area.Y, area.Width, area.Height), area.ToString());
        }

        [Test]
        public void Areas_MatchTheApprovedTable()
        {
            AssertArea(BattleLayout.TopBar, 0, 0, 1920, 56);
            AssertArea(BattleLayout.Effects, 0, 56, 1920, 48);
            AssertArea(BattleLayout.Player, 24, 180, 200, 400);
            int[] allies = { 240, 416, 592, 768 }, enemies = { 984, 1160, 1336, 1512 }, traps = { 240, 476, 712 };
            for (int i = 0; i < 4; i++)
            {
                AssertArea(BattleLayout.Ally(i), allies[i], 240, 168, 300);
                AssertArea(BattleLayout.Enemy(i), enemies[i], 240, 168, 300);
                AssertArea(BattleLayout.Intent(i), enemies[i], 184, 168, 52);
            }
            for (int i = 0; i < 3; i++) AssertArea(BattleLayout.Trap(i), traps[i], 600, 224, 88);
            AssertArea(BattleLayout.Boss, 1696, 180, 200, 400);
            AssertArea(BattleLayout.Reserve, 1696, 240, 200, 92);
            AssertArea(BattleLayout.Guide, 984, 600, 912, 88);
            AssertArea(BattleLayout.Crystal, 24, 700, 360, 64);
            AssertArea(BattleLayout.Presentation, 960, 700, 440, 64);
            AssertArea(BattleLayout.AutoAttack, 1440, 700, 216, 64);
            AssertArea(BattleLayout.EndTurn, 1680, 700, 216, 64);
            AssertArea(BattleLayout.Hand(0, 10), 26, 824, 176, 248);
            Assert.AreEqual(1894f, BattleLayout.Hand(9, 10).Right);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Areas_StayOnScreen_AndDoNotOverlap(bool boss)
        {
            var all = BattleLayout.All(boss).ToArray();
            for (int i = 0; i < all.Length; i++)
            {
                Assert.IsTrue(all[i].X >= 0 && all[i].Y >= 0 && all[i].Right <= 1920 && all[i].Bottom <= 1080, all[i].ToString());
                for (int j = i + 1; j < all.Length; j++) Assert.IsFalse(all[i].Overlaps(all[j]), all[i] + " / " + all[j]);
            }
        }

        [Test]
        public void Hand_IsCentered_AndZoomKeepsTheFieldVisible()
        {
            for (int count = 1; count <= 10; count++)
            {
                Assert.AreEqual(0f, BattleLayout.Hand(0, count).CenterX + BattleLayout.Hand(count - 1, count).CenterX, 0.001f);
                for (int i = 0; i < count; i++)
                {
                    var zoom = BattleLayout.HandZoom(i, count);
                    Assert.AreEqual((737f, 238f, 335f), (zoom.Y, zoom.Width, zoom.Height));
                    Assert.IsTrue(zoom.X >= 0 && zoom.Right <= 1920);
                    Assert.GreaterOrEqual(zoom.Y, BattleLayout.Trap(0).Bottom, "아군·함정 칸을 가리지 않는다");
                }
            }
            Assert.Throws<ArgumentOutOfRangeException>(() => BattleLayout.Hand(0, 11));
            Assert.Throws<ArgumentOutOfRangeException>(() => BattleLayout.Ally(4));
        }

        [Test]
        public void EveryOfficialBoss_HasItsOwnView_BesideTheFourSlots()
        {
            foreach (var id in new[] { "ENC.F1.B1", "ENC.F2.B1", "ENC.F3.B1", "ENC.F4.B1", "ENC.F5.B1" })
            {
                var session = Battle(id);
                var snap = session.Capture();
                Assert.IsTrue(snap.BossBattle, id);
                Assert.NotNull(snap.Boss, id);
                Assert.AreEqual(session.Context.Field.Boss.DataId, snap.Boss.DataId);
                Assert.AreEqual(session.Context.Field.Boss.CurrentHP, snap.Boss.Hp);
                Assert.AreEqual(4, snap.Enemies.Length);
                Assert.IsFalse(snap.Enemies.Any(e => e.UnitId == snap.Boss.UnitId), id + ": 본체는 적 칸을 쓰지 않는다");
            }
        }

        [Test]
        public void NormalBattle_HasNoBossView()
        {
            var snap = Battle("ENC.F1.N1").Capture();
            Assert.IsFalse(snap.BossBattle);
            Assert.IsNull(snap.Boss);
        }
    }
}
