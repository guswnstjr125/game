using System.Collections;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace DarkLegion.Tests.PlayMode
{
    /// <summary>IMP-054B (#241) 실제 화면 자리로 넣는 융합·원소 입력과 진화 표시 (RC-UI19·20).</summary>
    [Category("IMP_054B")]
    public sealed class Imp054bFusionElementEvolutionPlayModeTests : OfficialBattlePlayModeBase
    {
        const string C = "RD15_C_";

        IEnumerator OpenWith(string cls, params string[] allies)
        {
            yield return Open("ENC.F1.N3", cls);
            for (int i = 0; i < allies.Length; i++)
            {
                var flow = Session.BeginCard(Give(C + allies[i], 9100 + i).InstanceId);
                while (!flow.Ready) Assert.IsTrue(flow.Pick(flow.Options().First(o => o.Valid).Key));
                Assert.IsTrue(Session.TryPlay(flow), allies[i]);
            }
            Redraw();
            yield return null;
        }

        IEnumerator Pick(string cardId, int id = 9001)
        {
            Give(C + cardId, id);
            yield return null;
            yield return Click(CardAt(id));
        }

        string CardAt(int id) => "Card_" + (System.Array.FindIndex(Snap.Hand, c => c.InstanceId == id) + 1);

        static void Scroll(string row) => Rect(row).GetComponentInParent<ScrollRect>().verticalNormalizedPosition = 0f;

        [UnityTest]
        public IEnumerator Fusion_RecipeThenTwoMaterials()
        {
            yield return OpenWith("ELE", "ELE_NM10", "ELE_NM09");
            Assert.IsFalse(Exists("Fusion"), "레거시 융합 버튼은 없다");
            yield return Pick("ELE_GK04");
            StringAssert.Contains("비용 2", TextOf("Modal"));
            StringAssert.Contains("재료: ", TextOf("CardChoice_FUS.ELE.01"));
            StringAssert.Contains("재료 없음: ", TextOf("CardChoice_FUS.ELE.02"));
            Assert.IsFalse(Rect("CardChoice_FUS.ELE.02").GetComponent<Button>().interactable);
            AssertTextFits();
            yield return Click("CardChoice_FUS.ELE.01");
            Assert.IsFalse(Exists("CardChoices"));
            StringAssert.Contains("재료를 고르세요 (0/2)", TextOf("GuideLine"));
            Assert.AreEqual(9, Ctx.Player.CurrentCrystal, "레시피만 골라서는 쓰지 않는다");
            AssertTextFits();
            yield return Click("Ally_2");
            StringAssert.Contains("(1/2)", TextOf("GuideLine"));
            StringAssert.Contains("재료", TextOf("Picked"));
            yield return Click("Ally_1");
            StringAssert.Contains("적을 고르세요", TextOf("GuideLine"));
            StringAssert.Contains("예약", TextOf("Aims"));
            Assert.AreEqual(9, Ctx.Player.CurrentCrystal);
            AssertTextFits();
            yield return Click("Enemy_1");
            var made = (RuntimeMonster)Ctx.Field.At(TeamType.Player, SlotPosition.Front);
            Assert.AreEqual(C + "ELE_FS01", made.DataId);
            Assert.AreEqual(7, Ctx.Player.CurrentCrystal);
            StringAssert.Contains("융합 결과", TextOf("Ally_1"));
            AssertTextFits();
        }

        [UnityTest]
        public IEnumerator Fusion_EscAfterTheRecipe_KeepsEverything()
        {
            yield return OpenWith("ELE", "ELE_NM10", "ELE_NM09");
            yield return Pick("ELE_GK01");
            yield return Click("CardChoice_FUS.ELE.01");
            yield return Click("Ally_1");
            yield return Tap(Key.Escape);
            Assert.IsNull(Field<CardInputFlow>("_flow"));
            Assert.AreEqual(9, Ctx.Player.CurrentCrystal);
            Assert.AreEqual(2, Ctx.Allies.Count(a => !a.IsDead));
            yield return Click(CardAt(9001));
            yield return Tap(Key.Escape);
            Assert.IsFalse(Exists("CardChoices"));
            Assert.AreEqual(9, Ctx.Player.CurrentCrystal);
        }

        [UnityTest]
        public IEnumerator Fusion_FromHandOnAFullField()
        {
            yield return OpenWith("ELE", "ELE_SM01", "ELE_SM01", "ELE_SM01", "ELE_SM01");
            Give(C + "ELE_NM10", 9201);
            Give(C + "ELE_NM09", 9202);
            yield return Pick("ELE_GK01");
            yield return Click("CardChoice_FUS.ELE.01");
            AssertTextFits();
            yield return Click(CardAt(9201));
            StringAssert.Contains("재료", TextOf("Picked"));
            yield return Click(CardAt(9202));
            Assert.IsTrue(Ctx.Player.Deck.Hand.Any(c => c.CardId == C + "ELE_FS01"));
            Assert.AreEqual(8, Ctx.Player.CurrentCrystal);
        }

        [UnityTest]
        public IEnumerator Fusion_LastRecipe_IsReachableByScroll_AndAsksForAnEnemy()
        {
            yield return OpenWith("ELE", "ELE_NM05", "ELE_NM13");
            yield return Pick("ELE_GK04");
            Scroll("CardChoice_FUS.ELE.07");
            yield return null;
            yield return Click("CardChoice_FUS.ELE.07");
            yield return Click("Ally_1");
            yield return Click("Ally_2");
            if (Field<CardInputFlow>("_flow") != null)
            {
                StringAssert.Contains("적을 고르세요", TextOf("GuideLine"));
                AssertTextFits();
                yield return Click("Enemy_1");
            }
            Assert.AreEqual(C + "ELE_FS07", ((RuntimeMonster)Ctx.Field.At(TeamType.Player, SlotPosition.Front)).DataId);
        }

        [UnityTest]
        public IEnumerator Element_AllyThenElement()
        {
            yield return OpenWith("ELE", "ELE_SM01", "ELE_NM05");
            yield return Pick("ELE_SS01");
            yield return Click("Ally_1");
            StringAssert.Contains("DEF", TextOf("CardChoice_Water"));
            AssertTextFits();
            yield return Click("CardChoice_Water");
            Assert.AreEqual(C + "ELE_NM06", Ctx.Allies[0].DataId);
            Assert.AreEqual(8, Ctx.Player.CurrentCrystal);

            yield return Pick("ELE_SS01", 9002);
            yield return Click("Ally_2");
            Assert.IsFalse(Rect("CardChoice_Water").GetComponent<Button>().interactable);
            StringAssert.Contains("받을 수 없는 원소", TextOf("CardChoice_Water"));
            AssertTextFits();
            yield return Click("Cancel");
            Assert.IsNull(Field<CardInputFlow>("_flow"));
            Assert.AreEqual(9, Ctx.Player.CurrentCrystal);
        }

        [UnityTest]
        public IEnumerator Evolution_IsShownInTheSlot()
        {
            yield return OpenWith("BEA", "BEA_SM01", "BEA_NM12", "BEA_TP01", "BEA_NM01");
            StringAssert.Contains("씨앗 필요", TextOf("Ally_1"));
            StringAssert.Contains("진화 0/2", TextOf("Ally_2"));
            StringAssert.Contains("→ ", TextOf("Ally_3"));
            StringAssert.DoesNotContain("진화", TextOf("Ally_4"));
            AssertTextFits();
            var target = (RectTransform)_view.GetType().GetMethod("GuideTarget", Hidden).Invoke(_view, new object[] { "C-BEA-1" });
            Assert.AreEqual("Ally_1", target.name);
        }
    }
}
