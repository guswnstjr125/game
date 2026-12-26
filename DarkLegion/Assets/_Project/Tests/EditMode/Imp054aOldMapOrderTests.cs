using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>D-108 (#240): 낡은 지도(RD17-N03)는 사용한 카드의 고유 효과가 모두 끝난 뒤 한 장을 뽑는다. 전투당 한 번이다.</summary>
    [Category("IMP_054A")]
    public sealed class Imp054aOldMapOrderTests
    {
        const string HolMinion = "RD15_C_HOL_NM01", DrawTwo = "RD15_C_NEC_SK05";

        static BattleScreenSession Open(string cls = "NEC", string relic = RelicIds.NormalOldMap)
        {
            var s = OfficialBattleFixture.Open("ENC.F1.N3", cls);
            s.Context.Relics.Clear();
            if (relic != null) s.Context.Relics.Add(relic);
            return s;
        }

        static bool Used(BattleScreenSession s) => s.Context.OfficialRelics.IsUsed(RelicIds.NormalOldMap);

        /// <summary>뽑을 더미와 손패를 비워 모두 버린 더미로 보낸다. 다음 드로우는 버린 더미를 섞는다.</summary>
        static void EmptyDrawPile(BattleScreenSession s)
        {
            var deck = s.Context.Player.Deck;
            deck.DiscardHand();
            while (deck.DrawPile.Count > 0) { deck.Draw(System.Math.Min(deck.DrawPile.Count, RuntimeDeck.HandLimit)); deck.DiscardHand(); }
        }

        static RuntimeCard DeadAlly(BattleScreenSession s)
        {
            // 소환 카드로 지도를 쓰지 않도록 소환하는 동안만 유물을 뺀다.
            s.Context.Relics.Remove(RelicIds.NormalOldMap);
            var card = OfficialBattleFixture.Give(s, HolMinion);
            Assert.IsTrue(s.TryPlay(s.BeginCard(card.InstanceId)));
            var ally = s.Context.Allies.Single(a => a.SourceCard == card);
            Imp057bRunScreenSessionTests.Judge(s.Context, c => c.Queue.EnqueueMain(new DamageGroupAction(new[] { new DamageGroupHit
                { Source = c.Player, Target = ally, BaseDamage = 999, Multiplier = 1, IgnoreDefense = true, IgnoreShield = true, EventSource = BattleEventSource.Skill } })));
            Assert.AreEqual(CardZone.DiscardPile, card.Zone);
            s.Context.Relics.Add(RelicIds.NormalOldMap);
            return card;
        }

        static BattleEventRecord[] Play(BattleScreenSession s, CardInputFlow flow)
        {
            var sink = new RecordingBattleEventSink();
            s.Context.EventSink = sink;
            Assert.IsTrue(s.TryPlay(flow));
            return sink.SnapshotBatches().SelectMany(b => b.Events).ToArray();
        }

        [Test]
        public void Revive_TargetInTheDiscardPile_IsNotTakenByTheReshuffle([Values("HOL_RK01", "HOL_RK03")] string id)
        {
            var s = Open("HOL");
            var target = DeadAlly(s);
            EmptyDrawPile(s);
            // 버린 더미에 대상만 남겨, 지도가 먼저 뽑으면 반드시 대상을 가져가게 한다.
            foreach (var other in s.Context.Player.Deck.DiscardPile.Where(c => c != target).ToArray()) s.Context.Player.Deck.ExhaustFromDiscard(other);
            var card = OfficialBattleFixture.Give(s, "RD15_C_" + id);
            var flow = s.BeginCard(card.InstanceId);
            Assert.IsTrue(flow.Pick(target.InstanceId.ToString()));
            var events = Play(s, flow);

            Assert.AreEqual(1, events.Count(e => e.Kind == BattleEventKind.Revived), "고른 아군이 되살아난다");
            Assert.AreEqual(CardZone.OnField, target.Zone);
            Assert.AreSame(target, s.Context.Allies.Single(a => !a.IsDead).SourceCard);
            Assert.AreEqual(9 - s.Context.Cards.Get(card.CardId).Cost, s.Context.Player.CurrentCrystal, "비용은 한 번만 낸다");
            Assert.AreEqual(0, s.Context.Player.Deck.InUse.Count);
            Assert.AreEqual(0, s.Context.Player.Deck.Hand.Count, "뽑을 카드가 없으면 뽑지 않는다");
            Assert.IsFalse(Used(s), "한 장도 못 뽑으면 한도를 쓰지 않는다");
        }

        [Test]
        public void Revive_ThenDrawsTheRest_AndRecordsInThatOrder()
        {
            var s = Open("HOL");
            var target = DeadAlly(s);
            EmptyDrawPile(s);
            var card = OfficialBattleFixture.Give(s, "RD15_C_HOL_RK01");
            var flow = s.BeginCard(card.InstanceId);
            Assert.IsTrue(flow.Pick(target.InstanceId.ToString()));
            var events = Play(s, flow);

            var order = events.Select(e => e.Kind).Where(k => k == BattleEventKind.CardUsed || k == BattleEventKind.Revived || k == BattleEventKind.CardsDrawn).ToArray();
            CollectionAssert.AreEqual(new[] { BattleEventKind.CardUsed, BattleEventKind.Revived, BattleEventKind.CardsDrawn }, order);
            var drawn = events.Single(e => e.Kind == BattleEventKind.CardsDrawn);
            Assert.AreEqual(1, drawn.DeltaValue);
            Assert.AreEqual(card.InstanceId, drawn.CardInstanceId);
            Assert.AreEqual(BattleEventSource.Skill, drawn.Source);
            Assert.AreEqual(1, s.Context.Player.Deck.Hand.Count);
            Assert.IsTrue(Used(s));
        }

        [Test]
        public void CardThatDraws_DrawsItsOwnCardsFirst_OncePerCombat()
        {
            var s = Open();
            var deck = s.Context.Player.Deck;
            deck.DiscardHand();
            var expected = deck.DrawPile.Reverse().Take(3).ToArray();
            var events = Play(s, s.BeginCard(OfficialBattleFixture.Give(s, DrawTwo).InstanceId));
            CollectionAssert.AreEqual(new int?[] { 2, 1 }, events.Where(e => e.Kind == BattleEventKind.CardsDrawn).Select(e => e.DeltaValue).ToArray());
            CollectionAssert.AreEqual(expected, deck.Hand, "카드가 먼저 2장, 지도가 그다음 1장");
            Assert.IsTrue(Used(s));

            var plain = OfficialBattleFixture.Give(s, "RD15_C_NEC_NM01");
            int hand = deck.Hand.Count;
            Play(s, s.BeginCard(plain.InstanceId));
            Assert.AreEqual(hand - 1, deck.Hand.Count, "두 번째 카드에는 발동하지 않는다");
        }

        [Test]
        public void HandFilledByTheCard_LeavesTheRelicUnused()
        {
            var s = Open();
            var deck = s.Context.Player.Deck;
            var card = OfficialBattleFixture.Give(s, DrawTwo);
            while (deck.Hand.Count < RuntimeDeck.HandLimit - 1) OfficialBattleFixture.Give(s, "RD15_C_NEC_NM01");
            Play(s, s.BeginCard(card.InstanceId));
            Assert.AreEqual(RuntimeDeck.HandLimit, deck.Hand.Count, "8장에서 카드가 2장을 뽑아 가득 찬다");
            Assert.IsFalse(Used(s));

            s.Context.Player.CurrentCrystal = 9;
            var monster = deck.Hand.First(c => c.CardId == "RD15_C_NEC_NM01");
            Play(s, s.BeginCard(monster.InstanceId));
            Assert.AreEqual(RuntimeDeck.HandLimit, deck.Hand.Count, "자리가 난 다음 카드에서 발동한다");
            Assert.IsTrue(Used(s));
        }

        [Test]
        public void CancelledOrRejectedCard_NeverDraws()
        {
            var s = Open("HOL");
            var target = DeadAlly(s);
            var card = OfficialBattleFixture.Give(s, "RD15_C_HOL_RK01");
            var deck = s.Context.Player.Deck;
            var hand = deck.Hand.ToArray();
            var flow = s.BeginCard(card.InstanceId);
            Assert.IsFalse(flow.Pick(card.InstanceId.ToString()), "되살릴 수 없는 카드");
            Assert.IsFalse(s.TryPlay(flow), "대상을 고르지 않음");
            Assert.IsTrue(flow.Pick(target.InstanceId.ToString()));
            Assert.IsTrue(flow.Undo());
            Assert.IsTrue(flow.Pick(target.InstanceId.ToString()));
            s.Context.Player.CurrentCrystal = 0;
            Assert.IsFalse(s.TryPlay(flow), "비용 부족");
            Imp057bRunScreenSessionTests.Judge(s.Context, _ => { });
            CollectionAssert.AreEqual(hand, deck.Hand);
            Assert.IsFalse(Used(s));
        }

        [Test]
        public void CardWaitingForAChoice_DrawsAfterTheChoice()
        {
            var s = Open();
            var c = s.Context;
            c.Player.Deck.DiscardHand();
            var first = c.ExecuteJudgment(new JudgmentInputRecord("Play"), x =>
            {
                x.RecordCardPlayed(1);
                Assert.IsTrue(x.RequestChoice<int>(_ => true, (y, _) => y.Queue.EnqueueMain(new EffectAction(BattleActionType.Trigger, "Rest", z => z.Player.Deck.Draw(2)))));
            }, JudgmentInputKind.Player);
            Assert.AreEqual(JudgmentResultCode.AwaitChoice, first.ResultCode);
            Assert.AreEqual(0, c.Player.Deck.Hand.Count, "효과가 끝나지 않았다");
            var rest = c.SubmitChoice(c.ActiveChoice.Id, 1).Batch;
            CollectionAssert.AreEqual(new int?[] { 2, 1 }, rest.Events.Where(e => e.Kind == BattleEventKind.CardsDrawn).Select(e => e.DeltaValue).ToArray());
            Assert.IsTrue(Used(s));
        }

        /// <summary>대상이 있는 카드와 여러 효과를 차례로 하는 카드도 효과 → 드로우 순서다.</summary>
        [TestCase("ELE", "RD15_C_ELE_SK08", BattleEventKind.StatusChanged)]
        [TestCase("BEA", "RD15_C_BEA_SK02", BattleEventKind.StatusChanged)]
        public void EveryEffectOfTheCard_ComesBeforeTheRelicDraw(string cls, string id, BattleEventKind effect)
        {
            var s = Open(cls, null);
            var minion = OfficialBattleFixture.Give(s, "RD15_C_" + cls + "_NM01");
            Assert.IsTrue(s.TryPlay(s.BeginCard(minion.InstanceId)));
            s.Context.Relics.Add(RelicIds.NormalOldMap);
            var flow = s.BeginCard(OfficialBattleFixture.Give(s, id).InstanceId);
            Assert.IsTrue(flow.Pick(s.Context.Allies.Single(a => !a.IsDead).UnitId));
            var events = Play(s, flow);
            var draws = events.Where(e => e.Kind == BattleEventKind.CardsDrawn).ToArray();
            Assert.AreEqual(2, draws.Length, "카드 1장과 지도 1장");
            Assert.Less(events.Last(e => e.Kind == effect).Sequence, draws[1].Sequence);
        }
    }
}
