using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// 휴식·이벤트·저주 (#44, #76 2-3): `03` §2, `24` §2, `06` RestNode_Rules·Events_MVP·Event_FloorPool, `08` Curse_Cards,
    /// D-45·D-51·D-68·D-69·D-75·D-77. PROG-06·EVT-01. 기대값은 손으로 적는다.
    /// </summary>
    [Category("Stage1")]
    public class RestEventCurseTests
    {
        private static GameDataLoadResult Data => StageOneBattleSim.Loaded();

        private static RunState Run(long seed = 1)
        {
            return RunFlow.NewRun("RUN-E", seed, "NEC", 80, StageOneBattleSim.NecStartDeck, new[] { "REL_BLOOD_CHALICE" });
        }

        private static void GoTo(RunState run, int floor, int node)
        {
            run.Floor = floor;
            run.StageIndex = node - 1;
        }

        // ---------- 이벤트 풀 (PROG-06) ----------

        [Test]
        public void PROG_06_FloorPoolsAndUnion7()
        {
            var f1 = Data.Events.Floor(1).Select(e => e.id).ToList();
            var f2 = Data.Events.Floor(2).Select(e => e.id).ToList();
            Assert.AreEqual(6, f1.Count, "층마다 활성 6종");
            Assert.AreEqual(6, f2.Count);
            Assert.AreEqual(1.0, Data.Events.Floor(1).Sum(e => e.weight), 1e-9, "공통 14% × 4 + 신규 22% × 2");
            CollectionAssert.AreEquivalent(Stage1Scope.Events.ToArray(), f1.Union(f2).ToArray(), "1~2층 합집합 7종");
            CollectionAssert.DoesNotContain(f1, "EVT_DARK_WAGER");
            CollectionAssert.DoesNotContain(f2, "EVT_WANDER_MERCHANT");
        }

        // ---------- 저주 카드 (D-45·D-75) ----------

        private static BattleContext BattleWith(params string[] deck)
        {
            var run = RunFlow.NewRun("RUN-C", 1, "NEC", 80, deck, new string[0]);
            return RunBattle.Start(run, Data);
        }

        [Test]
        public void Curse_DataLoaded()
        {
            var c2 = Data.Cards.Get("CUR_002");
            Assert.AreEqual((CardType.Curse, 0, true, false), (c2.Type, c2.Cost, c2.Ethereal, c2.Exhaust));
            var c3 = Data.Cards.Get("CUR_003");
            Assert.AreEqual((CardType.Curse, 2, false, true), (c3.Type, c3.Cost, c3.Ethereal, c3.Exhaust));
        }

        [Test]
        public void EVT_01_Cur002_OnDrawBurn2ToPlayer_Unplayable_EtherealExhausts()
        {
            var ctx = BattleWith("CUR_002", "NEC_SKL_003", "NEC_SKL_003", "NEC_SKL_003", "NEC_SKL_003");
            ctx.StartPlayerTurn();
            Assert.AreEqual(2, ctx.Player.Statuses.Stacks(StatusType.Burn), "드로우 시 Burn 2");
            var curse = ctx.Player.Deck.Hand.First(c => c.CardId == "CUR_002");
            Assert.AreEqual(PlayResult.Unplayable, ctx.PlayCard(curse, null), "쓸 수 없다 (D-75)");
            ctx.EndPlayerTurn();
            Assert.AreEqual(CardZone.ExhaustPile, curse.Zone, "Ethereal");
            Assert.AreEqual(1, ctx.Player.Statuses.Stacks(StatusType.Burn), "턴 종료 틱 뒤 Burn −1 (2 → 1)");
        }

        [Test]
        public void EVT_01_Cur004_OnDrawLoseHp3_IgnoresShield()
        {
            var ctx = BattleWith("CUR_004", "NEC_SKL_003", "NEC_SKL_003", "NEC_SKL_003", "NEC_SKL_003");
            ctx.Player.Shield = 10;
            ctx.StartPlayerTurn();
            Assert.AreEqual((77, 10), (ctx.Player.CurrentHP, ctx.Player.Shield), "HP 손실 3, Shield 그대로");
            Assert.AreEqual(3, ctx.MetaPlayerDirectDamage, "피의 대가 3은 직접 HP 손실이다");
            Assert.AreEqual(0, ctx.MetaPlayerHeal);
        }

        [Test]
        public void Cur004_CanKill()
        {
            var ctx = BattleWith("CUR_004", "NEC_SKL_003", "NEC_SKL_003", "NEC_SKL_003", "NEC_SKL_003");
            ctx.Player.CurrentHP = 3;
            ctx.StartPlayerTurn();
            Assert.AreEqual(BattleOutcome.Defeat, ctx.Outcome);
        }

        [Test]
        public void Cur002_OverflowToDiscard_DoesNotTrigger()
        {
            var ctx = BattleWith("CUR_002");
            for (int i = 0; i < 10; i++) ctx.Player.Deck.AddToHand(Data.Cards.Get("NEC_SKL_003").CreateCard(100 + i));
            ctx.StartPlayerTurn();
            Assert.AreEqual(0, ctx.Player.Statuses.Stacks(StatusType.Burn), "손패 10장 → 버린 더미, 발동 없음 (D-75)");
        }

        [Test]
        public void EVT_01_Cur003_Cost2_WeakSelectedAlly_Exhaust_NeedsAlly()
        {
            var ctx = BattleWith("CUR_003", "NEC_MON_001", "NEC_SKL_003", "NEC_SKL_003", "NEC_SKL_003");
            ctx.StartPlayerTurn();
            var curse = ctx.Player.Deck.Hand.First(c => c.CardId == "CUR_003");
            Assert.AreEqual(PlayResult.InvalidTarget, ctx.PlayCard(curse, null), "아군이 없으면 쓸 수 없다");
            var mon = ctx.Player.Deck.Hand.First(c => c.CardId == "NEC_MON_001");
            ctx.PlayCard(mon, null, SlotPosition.Front);
            ctx.Queue.Process();
            ctx.Player.CurrentCrystal = 2;
            var ally = ctx.Allies[0];
            Assert.AreEqual(PlayResult.Ok, ctx.PlayCard(curse, ally));
            ctx.Queue.Process();
            Assert.AreEqual(2, ally.Statuses.Stacks(StatusType.Weak), "Weak 2턴");
            Assert.AreEqual(0, ctx.Player.CurrentCrystal);
            Assert.AreEqual(CardZone.ExhaustPile, curse.Zone);
        }

        [Test]
        public void Curses_NotRewardsNotFusionNotUpgrade()
        {
            Assert.IsFalse(CardPool.Candidates(Data.Cards, 2, "NEC", NodeKind.Battle, stage1: false).Any(c => c.Type == CardType.Curse));
        }

        // ---------- 핸들러 등록 ----------

        [Test]
        public void Registry_CursesAndEventsRegistered()
        {
            var raw = StageOneBattleSim.Data();
            CollectionAssert.IsEmpty(HandlerRegistry.Missing(HandlerKind.Curse, Stage1Scope.Curses, raw));
            CollectionAssert.IsEmpty(HandlerRegistry.Missing(HandlerKind.Event, Stage1Scope.Events, raw));
        }
    }
}
