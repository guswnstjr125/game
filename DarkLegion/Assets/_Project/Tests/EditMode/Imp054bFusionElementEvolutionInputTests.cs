using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>IMP-054B (#241) 융합 레시피·재료, 원소 선택, 진화 진행도 (RC-UI19·20, 입력 유형 3·16).</summary>
    [Category("IMP_054B")]
    public sealed class Imp054bFusionElementEvolutionInputTests
    {
        const string C = "RD15_C_";

        static BattleScreenSession Open(string cls, params string[] allies)
        {
            var s = OfficialBattleFixture.Open("ENC.F1.N3", cls);
            foreach (var id in allies) Summon(s, id);
            return s;
        }

        static RuntimeMonster Summon(BattleScreenSession s, string id)
        {
            var flow = Begin(s, id);
            while (!flow.Ready) Assert.IsTrue(flow.Pick(flow.Options().First(o => o.Valid).Key), id);
            Assert.IsTrue(s.TryPlay(flow), id);
            return s.Context.Allies.Single(a => a.SourceCard == flow.Card);
        }

        static CardInputFlow Begin(BattleScreenSession s, string id)
        {
            var card = OfficialBattleFixture.Give(s, C + id);
            var flow = s.BeginCard(card.InstanceId);
            Assert.NotNull(flow, id + ": " + s.Capture().Hand.Single(c => c.InstanceId == card.InstanceId).BlockedReason);
            return flow;
        }

        static string Print(BattleScreenSession s)
        {
            var c = s.Context;
            return string.Join("|", c.Turn, c.State, c.Random.ConsumedCount, c.Player.CurrentCrystal, c.Player.FusionCharge,
                string.Join(",", c.Allies.Select(a => a.UnitId + ":" + a.DataId + ":" + a.CurrentHP + ":" + a.Shield + ":" + a.Attack.FinalValue + ":" + a.EvolutionProgress)),
                string.Join(",", c.Enemies.Select(e => e.UnitId + ":" + e.CurrentHP)), string.Join(",", c.Player.Deck.Hand.Select(x => x.InstanceId)),
                string.Join(",", c.Player.Deck.DiscardPile.Select(x => x.InstanceId)), string.Join(",", c.Player.Deck.ExhaustPile.Select(x => x.InstanceId)));
        }

        // ===== 융합 =====

        [Test]
        public void EveryRecipe_FusesOnTheField_WithThePreviewedResult()
        {
            var catalog = OfficialBattleFixture.Catalog;
            var recipes = catalog.Cards.Get(C + "ELE_GK04").FusionRecipeIds;
            Assert.AreEqual(7, recipes.Count);
            foreach (var id in recipes)
            {
                var s = Open("ELE");
                Assert.IsTrue(s.Context.Fusion.TryGetRecipe(id, out var a, out var b, out var result));
                // 앞에 다른 아군을 두어 결과가 첫 빈 칸이 아니라 앞쪽 재료 칸에 나오는지 본다.
                Summon(s, "ELE_SM01");
                Summon(s, b.Substring(C.Length));
                Summon(s, a.Substring(C.Length));
                var flow = Begin(s, "ELE_GK04");
                Assert.AreEqual(CardInputStep.Recipe, flow.Step);
                var option = flow.Options().Single(o => o.Key == id);
                CollectionAssert.AreEqual(new[] { a, b }, option.Materials);
                Assert.AreEqual(result, option.DataId);
                Assert.IsTrue(option.Valid, id);
                Assert.IsTrue(flow.Pick(id));
                Assert.AreEqual(CardInputStep.Material, flow.Step);
                var materials = s.Context.Allies.Where(x => x.DataId == a || x.DataId == b).ToArray();
                Assert.AreEqual(2, materials.Length);
                Assert.IsFalse(flow.Options().Single(o => o.DataId == C + "ELE_SM01").Valid);
                Assert.IsTrue(flow.Pick(materials[0].UnitId));
                Assert.IsFalse(flow.Pick(materials[0].UnitId), "같은 재료를 두 번 쓰지 못한다");
                Assert.IsTrue(flow.Pick(materials[1].UnitId));
                if (OfficialMonsterTraitRuntime.PreselectionOf(s.Context.Cards.Get(result)) == OfficialTraitPreselection.Enemy)
                {
                    Assert.AreEqual(CardInputStep.Enemy, flow.Step, id);
                    Assert.IsFalse(flow.Ready);
                    Assert.IsTrue(flow.Pick(s.Context.Enemies[0].UnitId));
                }
                Assert.AreEqual(CardInputStep.Confirm, flow.Step);
                Assert.AreEqual(SlotPosition.Middle, flow.LandingSlot);
                int crystal = s.Context.Player.CurrentCrystal;
                Assert.IsTrue(s.TryPlay(flow), id);
                Assert.AreEqual(crystal - s.Context.Cards.Get(C + "ELE_GK04").Cost, s.Context.Player.CurrentCrystal);
                var made = (RuntimeMonster)s.Context.Field.At(TeamType.Player, SlotPosition.Middle);
                Assert.AreEqual(result, made.DataId);
                Assert.AreEqual((option.Form.Hp, option.Form.Defense), (made.MaxHP.FinalValue, made.Defense.FinalValue), id);
                Assert.IsTrue(s.Capture().Allies[1].FusionResult);
                string after = Print(s);
                Assert.IsFalse(s.TryPlay(flow));
                Assert.AreEqual(after, Print(s));
            }
        }

        [Test]
        public void EachFusionCard_OffersOnlyItsRecipes([Values("ELE_GK01", "ELE_GK02", "ELE_GK03", "ELE_GK04")] string id)
        {
            var s = Open("ELE");
            var card = OfficialBattleFixture.Give(s, C + id);
            var flow = new CardInputFlow(s.Context, card);
            CollectionAssert.AreEqual(s.Context.Cards.Get(card.CardId).FusionRecipeIds, flow.Options().Select(o => o.Key));
            Assert.AreEqual("융합할 재료 없음", flow.BlockedReason());
            Assert.IsNull(s.BeginCard(card.InstanceId));
        }

        [Test]
        public void MissingMaterial_IsNamed()
        {
            var s = Open("ELE", "ELE_NM10", "ELE_NM09", "ELE_NM11");
            var options = Begin(s, "ELE_GK01").Options();
            Assert.IsTrue(options[0].Valid);
            Assert.IsFalse(options[1].Valid);
            CollectionAssert.AreEqual(new[] { C + "ELE_NM01", C + "ELE_NM08" }, options[1].Missing);
            Assert.AreEqual("재료가 없습니다", options[1].Reason);
            Assert.IsTrue(options[2].Valid);
        }

        [Test]
        public void HandMaterials_NeedAFullField()
        {
            var s = Open("ELE", "ELE_NM10", "ELE_SM01", "ELE_SM01");
            var card = OfficialBattleFixture.Give(s, C + "ELE_GK01");
            var a = OfficialBattleFixture.Give(s, C + "ELE_NM10");
            var b = OfficialBattleFixture.Give(s, C + "ELE_NM09");
            var option = new CardInputFlow(s.Context, card).Options()[0];
            Assert.IsFalse(option.Valid);
            Assert.IsEmpty(option.Missing);
            Assert.AreEqual("손패의 재료는 아군 칸이 가득 찼을 때만 쓸 수 있습니다", option.Reason);

            Summon(s, "ELE_SM01");
            var flow = s.BeginCard(card.InstanceId);
            Assert.IsTrue(flow.Pick("FUS.ELE.01"));
            var field = s.Context.Allies.First(x => x.DataId == C + "ELE_NM10");
            Assert.IsFalse(flow.Pick(field.UnitId), "전장과 손패를 섞지 못한다");
            Assert.IsTrue(flow.Pick(a.InstanceId.ToString()));
            Assert.IsTrue(flow.Pick(b.InstanceId.ToString()));
            Assert.AreEqual(CardInputStep.Confirm, flow.Step, "손패 융합은 적을 고르지 않는다");
            Assert.IsNull(flow.LandingSlot);
            Assert.IsTrue(s.TryPlay(flow));
            Assert.IsTrue(s.Context.Player.Deck.Hand.Any(c => c.CardId == C + "ELE_FS01"));
            Assert.AreEqual(4, s.Context.Allies.Count(x => !x.IsDead));
        }

        [Test]
        public void SplitMaterials_OnAFullField_SayWhy()
        {
            var s = Open("ELE", "ELE_NM10", "ELE_SM01", "ELE_SM01", "ELE_SM01");
            var card = OfficialBattleFixture.Give(s, C + "ELE_GK01");
            OfficialBattleFixture.Give(s, C + "ELE_NM09");
            var option = new CardInputFlow(s.Context, card).Options()[0];
            Assert.IsFalse(option.Valid);
            Assert.AreEqual("두 재료가 전장이나 손패 한쪽에 모여 있어야 합니다", option.Reason);
        }

        [Test]
        public void Fusion_CancelAtAnyStep_ChangesNothing()
        {
            var s = Open("ELE", "ELE_NM10", "ELE_NM09");
            var card = OfficialBattleFixture.Give(s, C + "ELE_GK01");
            string before = Print(s);
            var flow = s.BeginCard(card.InstanceId);
            Assert.IsTrue(flow.Pick("FUS.ELE.01"));
            Assert.IsTrue(flow.Pick(s.Context.Allies[0].UnitId));
            Assert.IsFalse(s.TryPlay(flow));
            Assert.IsTrue(flow.Undo() && flow.Undo());
            Assert.AreEqual(CardInputStep.Recipe, flow.Step);
            Assert.AreEqual(before, Print(s));
        }

        [Test]
        public void LegacyPermanentFusion_IsNotReachableInAnOfficialBattle()
        {
            var s = Open("ELE");
            OfficialBattleFixture.Give(s, C + "ELE_NM10");
            OfficialBattleFixture.Give(s, C + "ELE_NM10");
            s.Context.Player.FusionCharge = 3;
            string before = Print(s);
            Assert.IsNull(typeof(BattleScreenSession).GetMethod("PreviewFusion"));
            Assert.IsNull(typeof(BattleScreenSession).GetMethod("TryFuse"));
            Assert.IsFalse(System.Enum.IsDefined(typeof(BattleScreenInput), "Fusion"));
            Assert.AreEqual(before, Print(s));
        }

        // ===== 원소 =====

        [Test]
        public void Element_TransformsTheLowestSpirit_IntoThePreviewedForm([Values] ElementKind element)
        {
            var s = Open("ELE", "ELE_SM01");
            var ally = s.Context.Allies[0];
            var flow = Begin(s, "ELE_SS01");
            Assert.IsTrue(flow.Pick(ally.UnitId));
            Assert.AreEqual(CardInputStep.Element, flow.Step);
            Assert.AreEqual(4, flow.Options().Count);
            var option = flow.Options().Single(o => o.Element == element);
            Assert.IsNull(option.Gain);
            Assert.IsTrue(flow.Pick(option.Key));
            Assert.IsTrue(s.TryPlay(flow));
            Assert.AreEqual(option.DataId, ally.DataId);
            Assert.AreEqual((option.Form.Hp, option.Form.Attack, option.Form.Defense), (ally.MaxHP.FinalValue, ally.Attack.FinalValue, ally.Defense.FinalValue));
        }

        [TestCase(ElementKind.Fire, "ELE_NM10")]
        [TestCase(ElementKind.Water, "ELE_NM06")]
        [TestCase(ElementKind.Wind, "ELE_NM15")]
        [TestCase(ElementKind.Earth, "ELE_NM14")]
        public void Element_EnhancesOthers_ByThePreviewedAmount(ElementKind element, string id)
        {
            var s = Open("ELE", id);
            var ally = s.Context.Allies[0];
            var before = (ally.Attack.FinalValue, ally.Defense.FinalValue, ally.Shield);
            var flow = Begin(s, "ELE_SS01");
            Assert.IsTrue(flow.Pick(ally.UnitId));
            var option = flow.Options().Single(o => o.Element == element);
            Assert.IsNull(option.Form);
            Assert.IsTrue(flow.Pick(option.Key));
            Assert.IsTrue(s.TryPlay(flow));
            var gain = option.Gain.Value;
            Assert.AreEqual(before.Item1 + gain.attack, ally.Attack.FinalValue);
            Assert.AreEqual(before.Item2 + gain.defense, ally.Defense.FinalValue);
            Assert.GreaterOrEqual(ally.Shield, before.Item3 + gain.shield);
            Assert.AreEqual(element, s.Capture().Allies[0].Element);
            var again = OfficialBattleFixture.Give(s, C + "ELE_SS01");
            Assert.AreEqual("대상 없음", s.Capture().Hand.Single(c => c.InstanceId == again.InstanceId).BlockedReason, "강화는 개체당 한 번이다");
        }

        [Test]
        public void Element_NativeSpirit_TakesOnlyItsOwn()
        {
            var s = Open("ELE", "ELE_NM05");
            var flow = Begin(s, "ELE_SS01");
            Assert.IsTrue(flow.Pick(s.Context.Allies[0].UnitId));
            foreach (var option in flow.Options())
            {
                Assert.AreEqual(option.Element == ElementKind.Fire, option.Valid, option.Key);
                if (!option.Valid) Assert.AreEqual("이 아군이 받을 수 없는 원소입니다", option.Reason);
            }
        }

        // ===== 진화 =====

        [Test]
        public void Evolution_ShowsProgress_AndNeedsNoInput()
        {
            var s = Open("BEA", "BEA_NM12", "BEA_NM01");
            var ally = s.Context.Allies[0];
            ally.CurrentHP = ally.MaxHP.AdditiveModifier += 50;
            var view = s.Capture().Allies[0].Evolution;
            Assert.AreEqual((0, 2, false), (view.Progress, view.Required, view.NeedsSeed));
            CollectionAssert.AreEqual(new[] { "RD15_M_BEA_EV03" }, view.Next);
            Assert.IsNull(s.Capture().Allies[1].Evolution, "진화하지 않는 아군에는 보이지 않는다");
            Assert.IsTrue(s.TryEndTurn());
            Assert.AreEqual(0, s.Capture().Allies[0].Evolution.Progress, "소환한 라운드는 세지 않는다");
            Assert.IsTrue(s.TryEndTurn());
            Assert.AreEqual(1, s.Capture().Allies[0].Evolution.Progress);
            Assert.IsTrue(s.TryEndTurn());
            Assert.AreEqual(UiInputState.Ready, s.InputState);
            Assert.AreEqual("RD15_M_BEA_EV03", ally.DataId, "입력 없이 진화한다");
            Assert.IsNull(s.Capture().Allies[0].Evolution);
        }

        [Test]
        public void YoungWolf_NeedsASeed_AndShowsBothForms()
        {
            var s = Open("BEA", "BEA_SM01");
            var view = s.Capture().Allies[0].Evolution;
            Assert.IsTrue(view.NeedsSeed);
            CollectionAssert.AreEqual(new[] { C + "BEA_NM10", C + "BEA_NM11" }, view.Next);
            var flow = Begin(s, "BEA_SS01");
            Assert.IsTrue(flow.Pick(s.Context.Allies[0].UnitId));
            Assert.IsTrue(s.TryPlay(flow));
            Assert.IsFalse(s.Capture().Allies[0].Evolution.NeedsSeed);
        }

        // ===== 공통 =====

        [Test]
        public void EveryOfficialCardTypeButTraps_IsConnected()
        {
            var s = Open("ELE");
            var cards = OfficialBattleFixture.Catalog.Cards;
            foreach (var id in cards.Ids.Where(i => i.StartsWith("RD15_C_") || i.StartsWith("CUR_")))
                Assert.IsTrue(new CardInputFlow(s.Context, cards.Get(id).CreateCard(9500, false)).Connected, id);
        }

        [Test]
        public void ClassGuides_AppearWithTheirFirstCardOrAlly()
        {
            CollectionAssert.IsSubsetOf(new[] { "C-ELE-1", "C-ELE-2" }, Guides(With(Open("ELE"), "ELE_SS01", "ELE_GK01")));
            var s = Open("BEA");
            CollectionAssert.DoesNotContain(Guides(s), "C-BEA-1");
            Summon(s, "BEA_NM12");
            CollectionAssert.Contains(Guides(s), "C-BEA-1");
        }

        static BattleScreenSession With(BattleScreenSession s, params string[] cards)
        {
            foreach (var id in cards) OfficialBattleFixture.Give(s, C + id);
            return s;
        }

        static List<string> Guides(BattleScreenSession s)
        {
            var seen = new List<string>();
            var settings = new AppSettings { TutorialEnabled = true };
            for (string id; (id = GuideFlow.Next(settings, new RunViewModel { Screen = RunScreen.Battle }, s)) != null;)
            {
                seen.Add(id);
                settings.TutorialSeen.Add(id);
            }
            return seen;
        }
    }
}
