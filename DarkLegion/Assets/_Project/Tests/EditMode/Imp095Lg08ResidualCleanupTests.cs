using System;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-095 (#391) LG-08 잔여 주석·열거값 정리 집중 검증.
    /// Extra1 공식 4번째 슬롯과 열거 숫자값을 보존하고, 쓰지 않는 Extra2·CommandPhase만 제거했는지 확인한다.
    /// </summary>
    [Category("IMP_095_LG08")]
    public sealed class Imp095Lg08ResidualCleanupTests
    {
        [Test]
        public void SlotAndBattleStateNumericValues_AreUnchanged_AndUnusedLegacyEnumsAreAbsent()
        {
            Assert.AreEqual(0, (int)SlotPosition.Front);
            Assert.AreEqual(1, (int)SlotPosition.Middle);
            Assert.AreEqual(2, (int)SlotPosition.Back);
            Assert.AreEqual(3, (int)SlotPosition.Extra1);
            Assert.IsFalse(Enum.IsDefined(typeof(SlotPosition), "Extra2"));
            Assert.AreEqual(4, BattleField.AllySlotCount);
            Assert.AreEqual(4, BattleField.EnemySlotCount);

            Assert.AreEqual(0, (int)BattleState.Idle);
            Assert.AreEqual(1, (int)BattleState.PlayerPhase);
            Assert.AreEqual(3, (int)BattleState.WaitingDiscard);
            Assert.IsFalse(Enum.IsDefined(typeof(BattleState), "CommandPhase"));
            Assert.AreEqual(5, (int)BattleState.Resolving);
            Assert.AreEqual(6, (int)BattleState.EnemyPhase);
            Assert.AreEqual(7, (int)BattleState.TurnEnd);
            Assert.AreEqual(8, (int)BattleState.End);
        }

        [Test]
        public void OfficialFourthSlots_AllyAndEnemyExtra1_AcceptPlacement()
        {
            var ctx = new BattleContext(21) { DataVersion = "RD18-V1.0" };
            ctx.Player = new RuntimePlayer("P", 80, new RuntimeDeck(new RuntimeCard[0], ctx.Random));
            ctx.BeginTurn();
            ctx.Player.ResetCrystalForTurn();

            var ally = new RuntimeMonster("A4", "NEC_MON_001", 10, 3, 1, null, false);
            Assert.AreEqual(SummonResult.Placed, ctx.Field.TrySummonAlly(ally, SlotPosition.Extra1, ctx));
            ctx.Queue.Process();
            Assert.AreSame(ally, ctx.Field.At(TeamType.Player, SlotPosition.Extra1));

            var enemy = new RuntimeEnemy("E4", "ENE_1F_GHO_001", 10, 5, 1, false);
            Assert.IsTrue(ctx.Field.PlaceEnemy(enemy, SlotPosition.Extra1, ctx));
            Assert.AreSame(enemy, ctx.Field.At(TeamType.Enemy, SlotPosition.Extra1));

            Assert.AreEqual(SummonResult.InvalidPosition, ctx.Field.TrySummonAlly(
                new RuntimeMonster("AX", "NEC_MON_001", 10, 3, 1, null, false), (SlotPosition)4, ctx));
            Assert.IsFalse(ctx.Field.PlaceEnemy(new RuntimeEnemy("EX", "ENE_1F_GHO_001", 10, 5, 1, false), (SlotPosition)4, ctx));
        }
    }
}
