using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>IMP-054A (#240) 희생·부활·회복 대상 입력과 예약 칸 (RC-UI17·18, 입력 유형 10·12~15).</summary>
    [Category("IMP_054A")]
    public sealed class Imp054aSacrificeReviveInputTests
    {
        const string Minion = "RD15_C_NEC_NM01", HolMinion = "RD15_C_HOL_NM01";

        static BattleScreenSession Open(string cls = "NEC", int allies = 2)
        {
            var s = OfficialBattleFixture.Open("ENC.F1.N3", cls);
            for (int i = 0; i < allies; i++) Summon(s, cls == "NEC" ? Minion : HolMinion);
            return s;
        }

        static RuntimeMonster Summon(BattleScreenSession s, string id)
        {
            var card = OfficialBattleFixture.Give(s, id);
            Assert.IsTrue(s.TryPlay(s.BeginCard(card.InstanceId)), id);
            return s.Context.Allies.Single(a => a.SourceCard == card);
        }

        static CardInputFlow Begin(BattleScreenSession s, string id)
        {
            var card = OfficialBattleFixture.Give(s, id);
            var flow = s.BeginCard(card.InstanceId);
            Assert.NotNull(flow, id + ": " + Blocked(s, card));
            return flow;
        }

        static void Kill(BattleScreenSession s, RuntimeUnit unit) =>
            Imp057bRunScreenSessionTests.Judge(s.Context, c => c.Queue.EnqueueMain(new DamageGroupAction(new[] { new DamageGroupHit
                { Source = c.Player, Target = unit, BaseDamage = 999, Multiplier = 1, IgnoreDefense = true, IgnoreShield = true, EventSource = BattleEventSource.Skill } })));

        static string Blocked(BattleScreenSession s, RuntimeCard card) => s.Capture().Hand.Single(c => c.InstanceId == card.InstanceId).BlockedReason;

        static string Print(BattleScreenSession s)
        {
            var c = s.Context;
            return string.Join("|", c.Turn, c.State, c.Random.ConsumedCount, c.Player.CurrentHP, c.Player.CurrentCrystal,
                string.Join(",", c.Allies.Select(a => a.UnitId + ":" + a.CurrentHP + ":" + a.Shield)), string.Join(",", c.Enemies.Select(e => e.UnitId + ":" + e.CurrentHP)),
                string.Join(",", c.Player.Deck.Hand.Select(x => x.InstanceId)), string.Join(",", c.Player.Deck.DiscardPile.Select(x => x.InstanceId)),
                string.Join(",", c.Player.Deck.ExhaustPile.Select(x => x.InstanceId)));
        }

        // ===== 희생 (유형 12~14) =====

        [Test]
        public void Sacrifice_PaysOnce_AndASecondSubmitIsRejected([Values("NEC_GK01", "NEC_GK03", "NEC_GK04", "NEC_GK07")] string id)
        {
            var s = Open();
            var victim = s.Context.Allies[1];
            var card = OfficialBattleFixture.Give(s, "RD15_C_" + id);
            string before = Print(s);
            var flow = s.BeginCard(card.InstanceId);
            Assert.AreEqual(CardInputStep.Sacrifice, flow.Step);
            Assert.AreEqual((1, 1), (flow.SacrificeMin, flow.SacrificeMax));
            Assert.IsFalse(s.TryPlay(flow), "희생할 아군을 고르기 전에는 쓸 수 없다");
            Assert.IsTrue(flow.Pick(victim.UnitId));
            Assert.AreEqual(SlotPosition.Middle, flow.FreedSlots.Single(), "비워질 칸");
            Assert.IsTrue(flow.Undo());
            Assert.AreEqual(before, Print(s), "그만두면 변화가 없다");
            Assert.IsTrue(flow.Pick(victim.UnitId));
            Assert.IsTrue(s.TryPlay(flow));
            Assert.IsTrue(victim.IsDead);
            Assert.AreEqual(9 - s.Context.Cards.Get(card.CardId).Cost, s.Context.Player.CurrentCrystal);
            string after = Print(s);
            Assert.IsFalse(s.TryPlay(flow), "같은 선택을 다시 내면 거부한다");
            Assert.AreEqual(after, Print(s));
        }

        [Test]
        public void SacrificeThenEnemy_IsTwoSteps()
        {
            var s = Open();
            var flow = Begin(s, "RD15_C_NEC_GK05");
            var victim = s.Context.Allies[0];
            var enemy = s.Context.Enemies[1];
            Assert.IsTrue(flow.Pick(victim.UnitId));
            Assert.AreEqual(CardInputStep.Enemy, flow.Step);
            Assert.IsFalse(flow.Ready);
            Assert.IsFalse(flow.Pick(victim.UnitId));
            Assert.IsTrue(flow.Pick(enemy.UnitId));
            Assert.IsTrue(s.TryPlay(flow));
            Assert.IsTrue(victim.IsDead);
            Assert.IsTrue(enemy.IsDead || enemy.Statuses.Stacks(StatusType.Poison) > 0);
        }

        [Test]
        public void SacrificeReserve_ShowsTheSlotTheTokenReallyTakes([Values(2, 4)] int allies)
        {
            var s = Open(allies: allies);
            var flow = Begin(s, "RD15_C_NEC_GK06");
            Assert.AreEqual(CardInputType.SacrificeReserve, flow.Type);
            Assert.AreEqual(allies == 4 ? (SlotPosition?)null : SlotPosition.Back, flow.LandingSlot);
            var victim = s.Context.Allies[1];
            Assert.IsTrue(flow.Pick(victim.UnitId));
            var expected = allies == 4 ? SlotPosition.Middle : SlotPosition.Back;
            Assert.AreEqual(expected, flow.LandingSlot);
            Assert.IsTrue(s.TryPlay(flow));
            Assert.IsTrue(victim.IsDead);
            Assert.IsTrue(((RuntimeMonster)s.Context.Field.At(TeamType.Player, expected)).IsToken);
        }

        [Test]
        public void Sacrifice_WithoutAnAlly_SaysWhy()
        {
            var s = Open(allies: 0);
            var card = OfficialBattleFixture.Give(s, "RD15_C_NEC_GK01");
            Assert.AreEqual("희생할 아군 없음", Blocked(s, card));
            Assert.IsNull(s.BeginCard(card.InstanceId));
        }

        [Test]
        public void SoulboundAlly_IsShownButCannotBeSacrificed()
        {
            var s = Open();
            s.Context.Allies[0].Tags.Add("Soulbound");
            var flow = Begin(s, "RD15_C_NEC_GK01");
            var option = flow.Options().Single(o => o.Key == s.Context.Allies[0].UnitId);
            Assert.IsFalse(option.Valid);
            Assert.AreEqual("희생할 수 없는 아군입니다", option.Reason);
            Assert.IsFalse(flow.Pick(option.Key));
        }

        // ===== 선택 희생 소환 (유형 15) =====

        [Test]
        public void OptionalSacrifice_ZeroIsValid([Values("NEC_NM12", "NEC_NM13", "NEC_TP03")] string id)
        {
            var s = Open();
            var flow = Begin(s, "RD15_C_" + id);
            if (id == "NEC_TP03")
            {
                Assert.AreEqual(CardInputStep.Enemy, flow.Step, "희생 피해를 받을 적을 먼저 고른다");
                Assert.IsTrue(flow.Pick(s.Context.Enemies[0].UnitId));
            }
            Assert.AreEqual(CardInputStep.Sacrifice, flow.Step);
            Assert.IsTrue(flow.Ready);
            Assert.AreEqual(0, flow.SacrificeMin);
            Assert.AreEqual(SlotPosition.Back, flow.LandingSlot);
            Assert.IsTrue(s.TryPlay(flow));
            Assert.AreEqual(3, s.Context.Allies.Count(a => !a.IsDead));
            Assert.AreEqual(flow.Card, ((RuntimeMonster)s.Context.Field.At(TeamType.Player, SlotPosition.Back)).SourceCard);
        }

        [Test]
        public void OptionalSacrifice_UpToTheMaximum_StillLandsOnTheFirstFreeSlot()
        {
            var s = Open(allies: 3);
            var flow = Begin(s, "RD15_C_NEC_TP03");
            var victims = new[] { s.Context.Allies[2], s.Context.Allies[0] };
            Assert.IsTrue(flow.Pick(s.Context.Enemies[0].UnitId));
            Assert.IsTrue(flow.Pick(victims[0].UnitId));
            Assert.IsTrue(flow.Ready);
            Assert.IsFalse(flow.Pick(victims[0].UnitId), "같은 아군을 두 번 고르지 못한다");
            Assert.IsTrue(flow.Pick(victims[1].UnitId));
            Assert.AreEqual(CardInputStep.Confirm, flow.Step);
            CollectionAssert.AreEqual(new[] { SlotPosition.Back, SlotPosition.Front }, flow.FreedSlots);
            Assert.AreEqual(SlotPosition.Extra1, flow.LandingSlot);
            Assert.IsTrue(s.TryPlay(flow));
            Assert.IsTrue(victims.All(v => v.IsDead));
            Assert.AreEqual(flow.Card, ((RuntimeMonster)s.Context.Field.At(TeamType.Player, SlotPosition.Extra1)).SourceCard);
        }

        [Test]
        public void OptionalSacrifice_OnAFullField_IsRejected([Values("NEC_NM12", "NEC_TP03")] string id)
        {
            // RD08-S14: 만석 예외는 필수 희생 몬스터 카드에만 있다.
            var s = Open(allies: 4);
            Assert.AreEqual("빈 칸 없음", Blocked(s, OfficialBattleFixture.Give(s, "RD15_C_" + id)));
        }

        // ===== 부활 (유형 10) =====

        [Test]
        public void Revive_PreviewIsTheRealResult([Values("HOL_RK01", "HOL_RK03")] string id, [Values(false, true)] bool upgraded)
        {
            var s = Open("HOL");
            var ally = s.Context.Allies[1];
            var source = ally.SourceCard;
            source.Upgraded = upgraded;
            ally.MaxHP.AdditiveModifier += 5;
            ally.Attack.AdditiveModifier += 3;
            ally.Statuses.Apply(StatusType.Shield, 7, s.Context);
            Kill(s, ally);
            var flow = Begin(s, "RD15_C_" + id);
            Assert.AreEqual(CardInputStep.Revive, flow.Step);
            var option = flow.Options().Single(o => o.Key == source.InstanceId.ToString());
            Assert.IsTrue(option.Valid);
            var preview = option.Form;
            Assert.IsTrue(flow.Pick(option.Key));
            var slot = flow.LandingSlot;
            Assert.AreEqual(SlotPosition.Middle, slot);
            Assert.IsTrue(s.TryPlay(flow));
            var back = (RuntimeMonster)s.Context.Field.At(TeamType.Player, slot.Value);
            Assert.AreSame(source, back.SourceCard, "원본 카드로 돌아온다");
            Assert.AreNotSame(ally, back);
            Assert.AreNotEqual(ally.EntityId, back.EntityId, "새 개체다");
            Assert.AreEqual((preview.Hp, preview.Hp, preview.Attack, preview.Defense),
                (back.CurrentHP, back.MaxHP.FinalValue, back.Attack.FinalValue, back.Defense.FinalValue));
            // IMP-109 (UD-02 A): HOL 고정 시작 유물 구원의 성서(RD17-S04)는 부활 완료 후 적격 전원 만피 시 보호막 +4를 부여한다.
            // 이전 생애의 보호막 7은 상속되지 않는다 (RK01: 0+4=4, RK03: 6+4=10).
            if (id == "HOL_RK01") Assert.AreEqual(4, back.Shield, "이전 보호막 7은 남지 않고 성서 보호막 4만 적용된다");
            else Assert.AreEqual(10, back.Shield, "이전 보호막 7은 더해지지 않고 RK03 보호막 6 + 성서 보호막 4 = 10");
            string after = Print(s);
            Assert.IsFalse(s.TryPlay(flow));
            Assert.AreEqual(after, Print(s));
        }

        [Test]
        public void Revive_OnlyOffersCardsTheCardCanRevive()
        {
            var s = Open("HOL", 1);
            var cheap = s.Context.Allies[0];
            var catalog = OfficialBattleFixture.Catalog.Cards;
            string costly = catalog.Ids.Where(i => i.StartsWith("RD15_C_HOL_NM")).First(i => catalog.Get(i).Cost >= 2
                && OfficialMonsterTraitRuntime.PreselectionOf(catalog.Get(i)) == OfficialTraitPreselection.None);
            var other = Summon(s, costly);
            Kill(s, cheap);
            Kill(s, other);
            Assume.That(s.Context.Cards.Get(HolMinion).Cost, Is.LessThanOrEqualTo(1));
            var flow = Begin(s, "RD15_C_HOL_RK02");
            var options = flow.Options();
            Assert.IsTrue(options.Single(o => o.DataId == HolMinion).Valid);
            Assert.IsFalse(options.Single(o => o.DataId == costly).Valid);
            Assert.AreEqual("이 카드로 부활할 수 없습니다", options.Single(o => o.DataId == costly).Reason);
        }

        [Test]
        public void Revive_SaysWhyItCannot()
        {
            var s = Open("HOL", 4);
            var card = OfficialBattleFixture.Give(s, "RD15_C_HOL_RK01");
            Assert.AreEqual("빈 칸 없음", Blocked(s, card));
            s = Open("HOL", 1);
            card = OfficialBattleFixture.Give(s, "RD15_C_HOL_RK01");
            Assert.AreEqual("부활할 카드 없음", Blocked(s, card));
            Assert.IsNull(s.BeginCard(card.InstanceId));
        }

        // ===== 회복 =====

        [Test]
        public void Heal_PreviewSplitsActualAndOverflow([Values("HOL_HK01", "HOL_HK02", "HOL_HK03", "HOL_HK04", "HOL_SS01")] string id, [Values(1, 20)] int missing)
        {
            var s = Open("HOL");
            var ally = s.Context.Allies[0];
            ally.MaxHP.AdditiveModifier += 30;
            ally.CurrentHP = ally.MaxHP.FinalValue - missing;
            var flow = Begin(s, "RD15_C_" + id);
            var preview = flow.HealOf(ally.UnitId);
            var sink = new RecordingBattleEventSink();
            s.Context.EventSink = sink;
            Assert.IsTrue(flow.Pick(ally.UnitId));
            Assert.IsTrue(s.TryPlay(flow));
            // IMP-109 (`01` D-113): 카드 회복(HK01 3, HK02 8, HK03 4, HK04 5, SS01 4) 뒤 구원의 성서가 4를 더 회복한다. 결손 20에서 남는 결손을 손으로 뺐다.
            int left = missing == 1 ? 0 : id == "HOL_HK01" ? 13 : id == "HOL_HK02" ? 8 : id == "HOL_HK04" ? 11 : 12;
            Assert.AreEqual(left, ally.MaxHP.FinalValue - ally.CurrentHP);
            var healed = sink.SnapshotBatches().SelectMany(b => b.Events).First(e => e.Kind == BattleEventKind.Healed);
            StringAssert.Contains("Actual=" + preview.Value.actual + ";Overflow=" + preview.Value.overflow, healed.DetailCode);
        }

        [Test]
        public void Heal_PreviewIsOnlyForHealingCards()
        {
            var s = Open("HOL");
            Assert.IsNull(Begin(s, "RD15_C_HOL_SK08").HealOf(s.Context.Allies[0].UnitId));
            Assert.IsNull(Begin(s, "RD15_C_HOL_SS01").HealOf(s.Context.Allies[0].UnitId), "HP가 가득하면 회복이 아니라 보호막이다");
        }

        [Test]
        public void EveryOfficialHealingCard_KnowsItsAmount()
        {
            var cards = OfficialBattleFixture.Catalog.Cards;
            var healing = cards.Ids.Select(cards.Get).Where(c => c.Type == CardType.Skill && CardEffects.For(c)?.RequiredClassAbility == ClassAbility.CombatHeal).ToArray();
            Assert.AreEqual(5, healing.Length);
            Assert.IsTrue(healing.All(c => CardEffects.For(c).HealAmount > 0));
        }

        // ===== 안내 =====

        static IEnumerable<string> Guides(BattleScreenSession s)
        {
            var settings = new AppSettings { TutorialEnabled = true };
            var view = new RunViewModel { Screen = RunScreen.Battle };
            for (string id; (id = GuideFlow.Next(settings, view, s)) != null;)
            {
                yield return id;
                settings.TutorialSeen.Add(id);
            }
        }

        [Test]
        public void ClassGuides_AppearWithTheirFirstCard()
        {
            var s = Open(allies: 1);
            s.Context.Player.Deck.DiscardHand();
            CollectionAssert.DoesNotContain(Guides(s), "C-NEC-1");
            OfficialBattleFixture.Give(s, "RD15_C_NEC_GK01");
            CollectionAssert.Contains(Guides(s), "C-NEC-1");

            s = Open("HOL", 1);
            s.Context.Player.Deck.DiscardHand();
            OfficialBattleFixture.Give(s, "RD15_C_HOL_RK01");
            CollectionAssert.DoesNotContain(Guides(s), "C-HOL-1", "후보가 생긴 뒤에 알린다");
            CollectionAssert.DoesNotContain(Guides(s), "C-HOL-2");
            Kill(s, s.Context.Allies[0]);
            CollectionAssert.Contains(Guides(s), "C-HOL-1");
            OfficialBattleFixture.Give(s, "RD15_C_HOL_HK01");
            CollectionAssert.Contains(Guides(s), "C-HOL-2");
        }
    }
}
