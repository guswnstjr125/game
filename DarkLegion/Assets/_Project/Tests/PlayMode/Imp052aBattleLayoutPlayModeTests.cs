using System.Collections;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace DarkLegion.Tests.PlayMode
{
    /// <summary>IMP-052A (#237) A안 배치가 실제 화면에 그려지고, 배율이 달라도 클릭 자리가 그림과 같다 (RC-UI10·RC-UI11).</summary>
    [Category("IMP_052A")]
    public sealed class Imp052aBattleLayoutPlayModeTests : OfficialBattlePlayModeBase
    {
        void AssertAt(string name, UiArea area)
        {
            var corners = new Vector3[4];
            Rect(name).GetWorldCorners(corners);
            var board = Rect("Board");
            Vector2 low = board.InverseTransformPoint(corners[0]), high = board.InverseTransformPoint(corners[2]);
            Assert.AreEqual(area.X, low.x + 960f, 0.5f, name + " x");
            Assert.AreEqual(area.Y, 540f - high.y, 0.5f, name + " y");
            Assert.AreEqual(area.Width, high.x - low.x, 0.5f, name + " 너비");
            Assert.AreEqual(area.Height, high.y - low.y, 0.5f, name + " 높이");
        }

        [UnityTest]
        public IEnumerator SecondFloorBoss_ShowsTheBossBodyAndItsOfficialName_InItsOwnPlace()
        {
            yield return Open("ENC.F2.B1");
            AssertAt("Boss", BattleLayout.Boss);
            StringAssert.Contains("독림의 어미", TextOf("Boss"));
            StringAssert.Contains("HP " + Ctx.Field.Boss.CurrentHP, TextOf("Boss"));
            StringAssert.Contains("독이끼", TextOf("Enemy_1"));
            StringAssert.Contains("하수인", TextOf("Enemy_1"));
            Assert.IsFalse(Exists("Reserve"), "보스전에는 대기 적 수 자리가 없다");
            AssertTextFits();
        }

        [UnityTest]
        public IEnumerator EveryFloorBoss_IsVisible([Values(1, 3, 4, 5)] int floor)
        {
            yield return Open("ENC.F" + floor + ".B1");
            Assert.IsTrue(Exists("Boss"));
            StringAssert.Contains("HP " + Ctx.Field.Boss.CurrentHP, TextOf("Boss"));
            AssertTextFits();
        }

        [UnityTest]
        public IEnumerator Slots_UseTheApprovedCoordinates_AndEmptyOnesStayVisible()
        {
            yield return Open("ENC.F1.N3");
            AssertAt("Player", BattleLayout.Player);
            for (int i = 0; i < 4; i++)
            {
                AssertAt("Ally_" + (i + 1), BattleLayout.Ally(i));
                AssertAt("Enemy_" + (i + 1), BattleLayout.Enemy(i));
                StringAssert.Contains("빈 칸", TextOf("Ally_" + (i + 1)));
            }
            for (int i = 0; i < 3; i++) AssertAt("Trap_" + (i + 1), BattleLayout.Trap(i));
            AssertAt("Reserve", BattleLayout.Reserve);
            AssertAt("TopBar", BattleLayout.TopBar);
            AssertAt("GuideLine", BattleLayout.Guide);
            AssertAt("Crystal", BattleLayout.Crystal);
            AssertAt("EndTurn", BattleLayout.EndTurn);
            for (int i = 0; i < Snap.Hand.Length; i++) AssertAt("Card_" + (i + 1), BattleLayout.Hand(i, Snap.Hand.Length));
            Assert.IsFalse(Exists("Boss"));
            AssertTextFits();
        }

        [UnityTest]
        public IEnumerator ClickAreas_MatchThePicture_AtAnyScale([Values(0.1f, 0.2f, 0.3f)] float scale)
        {
            yield return Open("ENC.F2.B1");
            var scaler = GameObject.Find("BattleCanvas").GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            // 기준 화면 전체가 시험 창 안에 들어오는 범위에서 배율을 바꾼다.
            scaler.scaleFactor = scale * Mathf.Min(Screen.width / 1920f, Screen.height / 1080f) / 0.3f;
            yield return null;
            Canvas.ForceUpdateCanvases();
            foreach (var name in new[] { "Boss", "Enemy_1", "Ally_1", "Ally_4", "Card_1", "Card_5", "EndTurn", "BattlePause" })
            {
                var rect = Rect(name);
                foreach (float x in new[] { 0.03f, 0.5f, 0.97f })
                    foreach (float y in new[] { 0.03f, 0.97f })
                        Assert.AreSame(rect.gameObject, Hit(At(rect, x, y)), name + " " + x + "," + y);
                Assert.AreNotSame(rect.gameObject, Hit(At(rect, 1.03f)), name + " 바깥");
            }
        }

        [UnityTest]
        public IEnumerator FullHand_ShowsTenCards_WithoutOverlap()
        {
            yield return Open("ENC.F1.N1");
            for (int i = 0; Ctx.Player.Deck.Hand.Count < 10; i++) Give("RD15_C_NEC_NM01", 9100 + i);
            yield return null;
            Assert.AreEqual(10, Snap.Hand.Length);
            for (int i = 0; i < 10; i++)
            {
                var rect = Rect("Card_" + (i + 1));
                Assert.AreSame(rect.gameObject, Hit(At(rect, 0.02f)));
                Assert.AreSame(rect.gameObject, Hit(At(rect, 0.98f)));
            }
            AssertTextFits();
        }

        [UnityTest]
        public IEnumerator Guides_PointAtTheThingTheyExplain()
        {
            yield return Open("ENC.F2.B1");
            var target = _view.GetType().GetMethod("GuideTarget", Hidden);
            foreach (var (id, name) in new[] { ("T01", "Hand"), ("T02", "Crystal"), ("T03", "Allies"), ("T04", "Intents"), ("T07", "EndTurn"), ("T08", "Enemies"), ("T13", "RightEnd") })
                Assert.AreEqual(name, ((RectTransform)target.Invoke(_view, new object[] { id })).name, id);
        }

        [UnityTest]
        public IEnumerator BossBody_OpensItsDetail_WithoutChangingTheBattle()
        {
            yield return Open("ENC.F2.B1");
            var rng = Ctx.Random.ConsumedCount;
            yield return Click("Boss", UnityEngine.EventSystems.PointerEventData.InputButton.Right);
            StringAssert.Contains("독림의 어미", Field<TMP_Text>("_modalText").text);
            Assert.AreEqual(rng, Ctx.Random.ConsumedCount);
        }
    }

    /// <summary>런 화면에서 전투로 들어가는 실제 경로. 런 화면의 배경이 전투를 가리면 안 된다.</summary>
    [Category("IMP_052A")]
    public sealed class Imp052aBattleInRunPlayModeTests : RunScreenPlayModeBase
    {
        [UnityTest]
        public IEnumerator Battle_IsDrawnAboveTheRunScreen()
        {
            yield return StartRun();
            yield return AdvanceTo(v => v.Screen == RunScreen.Battle);
            yield return null;
            var battle = GameObject.Find("BattleCanvas").GetComponent<Canvas>();
            var run = GameObject.Find("ScreenCanvas").GetComponent<Canvas>();
            Assert.Greater(battle.sortingOrder, run.sortingOrder);
        }
    }
}
