using System.Collections;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace DarkLegion.Tests.PlayMode
{
    /// <summary>IMP-054A (#240) 실제 화면 자리로 넣는 희생·부활·회복 입력과 예약 칸 (RC-UI17·18).</summary>
    [Category("IMP_054A")]
    public sealed class Imp054aSacrificeRevivePlayModeTests : OfficialBattlePlayModeBase
    {
        IEnumerator OpenWith(string cls, int allies)
        {
            yield return Open("ENC.F1.N3", cls);
            for (int i = 0; i < allies; i++) Assert.IsTrue(Session.TryPlay(Session.BeginCard(Give("RD15_C_" + cls + "_NM01", 9100 + i).InstanceId)));
            Redraw();
            yield return null;
        }

        IEnumerator Pick(string cardId, int id = 9001)
        {
            Give(cardId, id);
            yield return null;
            yield return Click("Card_" + (System.Array.FindIndex(Snap.Hand, c => c.InstanceId == id) + 1));
        }

        void Kill(RuntimeUnit unit)
        {
            Ctx.ExecuteJudgment(new JudgmentInputRecord("Kill"), c => c.Queue.EnqueueMain(new DamageGroupAction(new[] { new DamageGroupHit
                { Source = c.Player, Target = unit, BaseDamage = 999, Multiplier = 1, IgnoreDefense = true, IgnoreShield = true, EventSource = BattleEventSource.Skill } })));
            Redraw();
        }

        static void Hover(string name) =>
            ExecuteEvents.ExecuteHierarchy(Rect(name).gameObject, new PointerEventData(EventSystem.current), ExecuteEvents.pointerEnterHandler);

        [UnityTest]
        public IEnumerator Sacrifice_ByClick_HasNoSeparateSacrificeButton()
        {
            yield return OpenWith("NEC", 2);
            Assert.IsFalse(Exists("Sacrifice"), "희생 단독 버튼은 없다");
            yield return Pick("RD15_C_NEC_GK01");
            StringAssert.Contains("희생할 아군을 고르세요 (0/1)", TextOf("GuideLine"));
            AssertTextFits();
            var victim = Ctx.Allies[0];
            yield return Click("Ally_1");
            Assert.IsTrue(victim.IsDead);
            Assert.AreEqual(8, Ctx.Player.CurrentCrystal);
            Assert.IsFalse(Exists("Target"));
        }

        [UnityTest]
        public IEnumerator SacrificeThenEnemy_ShowsTheFreedSlot_AndEscKeepsEverything()
        {
            yield return OpenWith("NEC", 2);
            yield return Pick("RD15_C_NEC_GK05");
            yield return Click("Ally_2");
            StringAssert.Contains("적을 고르세요", TextOf("GuideLine"));
            StringAssert.Contains("희생", TextOf("Picked"));
            AssertTextFits();
            yield return Tap(Key.Escape);
            Assert.AreEqual(9, Ctx.Player.CurrentCrystal);
            Assert.AreEqual(2, Ctx.Allies.Count(a => !a.IsDead));
            Assert.IsFalse(Exists("Picked"));
        }

        [UnityTest]
        public IEnumerator Reserve_MarksTheFreeSlot()
        {
            yield return OpenWith("NEC", 2);
            yield return Pick("RD15_C_NEC_GK06");
            Assert.That(Vector3.Distance(Rect("SummonSlot").position, Rect("Ally_3").position), Is.LessThan(1f));
            StringAssert.Contains("예약", TextOf("Reserved"));
            AssertTextFits();
            yield return Click("Ally_1");
            Assert.IsTrue(((RuntimeMonster)Ctx.Field.At(TeamType.Player, SlotPosition.Back)).IsToken);
        }

        [UnityTest]
        public IEnumerator OptionalSacrifice_WaitsForConfirm()
        {
            yield return OpenWith("NEC", 2);
            yield return Pick("RD15_C_NEC_NM12");
            StringAssert.Contains("희생 없이 확정해도 됩니다", TextOf("GuideLine"));
            AssertTextFits();
            var victim = Ctx.Allies[1];
            yield return Click("Ally_2");
            Assert.IsFalse(victim.IsDead, "확정하기 전에는 희생하지 않는다");
            StringAssert.Contains("비워질 칸 2", TextOf("GuideLine"));
            StringAssert.Contains("3번 칸에 소환", TextOf("GuideLine"));
            AssertTextFits();
            yield return Click("ConfirmPick");
            Assert.IsTrue(victim.IsDead);
            Assert.AreEqual("RD15_M_NEC_NM12", ((RuntimeMonster)Ctx.Field.At(TeamType.Player, SlotPosition.Back)).SourceCard.CardId.Replace("_C_", "_M_"));
        }

        [UnityTest]
        public IEnumerator OptionalSacrifice_EmptySlotClickSummonsWithoutSacrifice()
        {
            yield return OpenWith("NEC", 2);
            yield return Pick("RD15_C_NEC_NM13");
            yield return Click("Ally_4");
            Assert.AreEqual(3, Ctx.Allies.Count(a => !a.IsDead));
        }

        [UnityTest]
        public IEnumerator OptionalSacrifice_WithTwoVictims_TextFits()
        {
            yield return OpenWith("NEC", 3);
            yield return Pick("RD15_C_NEC_TP03");
            yield return Click("Enemy_1");
            yield return Click("Ally_1");
            AssertTextFits();
            yield return Click("Ally_3");
            StringAssert.Contains("비워질 칸 1·3", TextOf("GuideLine"));
            AssertTextFits();
            yield return Tap(Key.Enter);
            Assert.AreEqual(2, Ctx.Allies.Count(a => !a.IsDead));
        }

        [UnityTest]
        public IEnumerator Revive_ListShowsTheRealResult()
        {
            yield return OpenWith("HOL", 2);
            var dead = Ctx.Allies[0];
            Kill(dead);
            yield return null;
            yield return Pick("RD15_C_HOL_RK01");
            string row = "CardChoice_" + dead.SourceCard.InstanceId;
            var stats = MonsterFactory.StatsOf(Ctx.Cards.Get(dead.SourceCard.CardId));
            StringAssert.Contains("HP " + stats.hp + " · ATK " + stats.attack + " · DEF " + stats.defense, TextOf(row));
            string all = TextOf("Modal");
            StringAssert.Contains("빈 칸 3", all);
            StringAssert.Contains("1번 칸에 최대 HP로", all);
            AssertTextFits();
            yield return Click(row);
            var back = (RuntimeMonster)Ctx.Field.At(TeamType.Player, SlotPosition.Front);
            Assert.AreSame(dead.SourceCard, back.SourceCard);
            Assert.AreEqual((stats.hp, stats.attack), (back.CurrentHP, back.Attack.FinalValue));
            Assert.AreEqual(7, Ctx.Player.CurrentCrystal);
            Assert.IsFalse(Exists(row));
        }

        [UnityTest]
        public IEnumerator Revive_EscClosesTheListWithoutCost()
        {
            yield return OpenWith("HOL", 1);
            Kill(Ctx.Allies[0]);
            yield return null;
            yield return Pick("RD15_C_HOL_RK01");
            yield return Tap(Key.Escape);
            Assert.AreEqual(9, Ctx.Player.CurrentCrystal);
            Assert.IsFalse(Exists("CardChoices"));
            Assert.IsNull(Field<CardInputFlow>("_flow"));
        }

        /// <summary>RD08-R02: 부활 후보가 0이면 공식 부활 카드를 쓸 수 없고 목록도 열리지 않는다.</summary>
        [UnityTest]
        public IEnumerator Revive_EmptyCandidates_DoNotOpenTheList()
        {
            yield return Open("ENC.F1.N3", "HOL");
            Assert.AreEqual(0, Ctx.ReviveCandidates().Count);
            var card = Give("RD15_C_HOL_RK01");
            Assert.IsNull(Session.BeginCard(card.InstanceId));
            yield return Click("Card_" + (System.Array.FindIndex(Snap.Hand, c => c.InstanceId == card.InstanceId) + 1));
            Assert.IsFalse(Exists("CardChoices"));
            Assert.AreEqual(9, Ctx.Player.CurrentCrystal);
            Assert.IsNull(Field<CardInputFlow>("_flow"));
        }

        /// <summary>공식 부활 목록이 길어져도 취소 버튼은 스크롤 밖에 있고, 취소는 비용·전장·손패·버린 더미·소멸·무덤·후보를 바꾸지 않는다.</summary>
        [UnityTest]
        public IEnumerator Revive_CancelStaysOutsideScrollableTargets_AndCancelKeepsState()
        {
            yield return Open("ENC.F1.N3", "HOL");
            var fallen = new System.Collections.Generic.List<RuntimeMonster>();
            yield return FallHolMinions(7, fallen);

            yield return Pick("RD15_C_HOL_RK01");
            var scroll = UnityEngine.Object.FindObjectsByType<ScrollRect>(FindObjectsSortMode.None)
                .Single(x => x.name == "CardChoices");
            Assert.NotNull(scroll.viewport.GetComponent<RectMask2D>());
            Assert.AreEqual(7, scroll.content.childCount);
            var cancel = UnityEngine.Object.FindObjectsByType<Button>(FindObjectsSortMode.None)
                .Single(b => b.name == "Cancel");
            Assert.IsFalse(cancel.transform.IsChildOf(scroll.transform), "취소는 스크롤 목록 밖에 있다");
            Assert.Less(((RectTransform)cancel.transform).anchoredPosition.y + 20f,
                ((RectTransform)scroll.transform).anchoredPosition.y - scroll.viewport.rect.height / 2f);

            int crystal = Ctx.Player.CurrentCrystal;
            var alliesBefore = Ctx.Allies.ToArray();
            var handBefore = Ctx.Player.Deck.Hand.ToArray();
            var discardBefore = Ctx.Player.Deck.DiscardPile.ToArray();
            var exhaustBefore = Ctx.Player.Deck.ExhaustPile.ToArray();
            var graveyardBefore = Ctx.Graveyard.ToArray();
            var candidatesBefore = Ctx.ReviveCandidates().ToArray();
            yield return Click("Cancel");
            Assert.IsFalse(Exists("CardChoices"));
            Assert.AreEqual(crystal, Ctx.Player.CurrentCrystal);
            CollectionAssert.AreEqual(alliesBefore, Ctx.Allies);
            CollectionAssert.AreEqual(handBefore, Ctx.Player.Deck.Hand);
            CollectionAssert.AreEqual(discardBefore, Ctx.Player.Deck.DiscardPile);
            CollectionAssert.AreEqual(exhaustBefore, Ctx.Player.Deck.ExhaustPile);
            CollectionAssert.AreEqual(graveyardBefore, Ctx.Graveyard);
            CollectionAssert.AreEqual(candidatesBefore, Ctx.ReviveCandidates());
            Assert.IsNull(Field<CardInputFlow>("_flow"));
        }

        /// <summary>긴 공식 부활 목록의 마지막 대상은 스크롤로 닿고, 그 대상을 고르면 해당 원본 카드가 최대 HP로 부활한다.</summary>
        [UnityTest]
        public IEnumerator Revive_LastScrollableTarget_RevivesThatCardAtMaxHp()
        {
            yield return Open("ENC.F1.N3", "HOL");
            var fallen = new System.Collections.Generic.List<RuntimeMonster>();
            yield return FallHolMinions(7, fallen);
            var target = fallen[fallen.Count - 1];
            var prayer = Give("RD15_C_HOL_RK01");
            yield return null;
            yield return Click("Card_" + (System.Array.FindIndex(Snap.Hand, c => c.InstanceId == prayer.InstanceId) + 1));

            var scroll = UnityEngine.Object.FindObjectsByType<ScrollRect>(FindObjectsSortMode.None)
                .Single(x => x.name == "CardChoices");
            Assert.AreEqual(7, scroll.content.childCount);
            var last = scroll.content.GetChild(6).GetComponent<Button>();
            Assert.AreEqual("CardChoice_" + target.SourceCard.InstanceId, last.name);
            var stats = MonsterFactory.StatsOf(Ctx.Cards.Get(target.SourceCard.CardId));
            StringAssert.Contains("HP " + stats.hp + " · ATK " + stats.attack + " · DEF " + stats.defense, TextOf(last.name));

            scroll.verticalNormalizedPosition = 0f;
            yield return null;
            var pos = scroll.viewport.InverseTransformPoint(last.transform.position);
            Assert.IsTrue(scroll.viewport.rect.Contains(new Vector2(pos.x, pos.y)), "마지막 대상은 스크롤 뒤 목록 안에 있다");
            yield return Click(last.name);

            var revived = Ctx.Allies.Single(a => !a.IsDead && ReferenceEquals(a.SourceCard, target.SourceCard));
            Assert.AreNotSame(target, revived);
            Assert.AreNotEqual(target.EntityId, revived.EntityId);
            Assert.IsTrue(Ctx.Field.PositionOf(revived).HasValue);
            Assert.AreEqual(CardZone.OnField, target.SourceCard.Zone);
            Assert.AreEqual((stats.hp, stats.attack), (revived.CurrentHP, revived.Attack.FinalValue));
            Assert.AreEqual(7, Ctx.Player.CurrentCrystal);
            CollectionAssert.Contains(Ctx.Player.Deck.ExhaustPile, prayer);
            CollectionAssert.DoesNotContain(Ctx.ReviveCandidates(), target.SourceCard);
            Assert.IsFalse(Exists("CardChoices"));
        }

        IEnumerator FallHolMinions(int count, System.Collections.Generic.List<RuntimeMonster> fallen)
        {
            for (int i = 0; i < count; i++)
            {
                var monster = Give("RD15_C_HOL_NM01", 9200 + i);
                Assert.IsTrue(Session.TryPlay(Session.BeginCard(monster.InstanceId)));
                Redraw();
                yield return null;
                var ally = (RuntimeMonster)Ctx.Allies.Single(a => !a.IsDead && a.SourceCard.InstanceId == monster.InstanceId);
                Kill(ally);
                yield return null;
                fallen.Add(ally);
            }
        }

        [UnityTest]
        public IEnumerator Heal_ShowsActualAndOverflow()
        {
            yield return OpenWith("HOL", 2);
            var hurt = Ctx.Allies[0];
            hurt.CurrentHP = hurt.MaxHP.FinalValue - 1;
            Redraw();
            yield return null;
            yield return Pick("RD15_C_HOL_HK01");
            Hover("Ally_1");
            StringAssert.Contains("회복 +1\n초과 2", TextOf("HealPreview"));
            AssertTextFits();
            yield return Click("Ally_1");
            Assert.AreEqual(hurt.MaxHP.FinalValue, hurt.CurrentHP);
            Assert.IsFalse(Exists("HealPreview"));
        }

        [UnityTest]
        public IEnumerator ClassGuides_PointAtTheCard()
        {
            yield return OpenWith("NEC", 1);
            Give("RD15_C_NEC_GK01");
            yield return null;
            var target = (RectTransform)_view.GetType().GetMethod("GuideTarget", Hidden).Invoke(_view, new object[] { "C-NEC-1" });
            StringAssert.StartsWith("Card_", target.name);
        }
    }
}
