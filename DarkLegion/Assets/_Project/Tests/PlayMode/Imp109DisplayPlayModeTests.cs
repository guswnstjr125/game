using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;

namespace DarkLegion.Tests.PlayMode
{
    /// <summary>IMP-109 전투 화면의 표시 계약 (`RD-20` §6.1·§10.5): 사용 불가 사유 키, 예약 크리스탈, 유물 분류.</summary>
    [Category("IMP_109")]
    public sealed class Imp109BattleDisplayPlayModeTests : OfficialBattlePlayModeBase
    {
        internal static readonly string[] NormalAndBoss =
        {
            "RD17-N01", "RD17-N02", "RD17-N03", "RD17-N04", "RD17-N05", "RD17-N06", "RD17-N07", "RD17-N08", "RD17-B01", "RD17-B02", "RD17-B03", "RD17-B04"
        };

        static void Hover(string name) =>
            ExecuteEvents.ExecuteHierarchy(Rect(name).gameObject, new PointerEventData(EventSystem.current), ExecuteEvents.pointerEnterHandler);

        /// <summary>표의 문구만 바꿔 끼운다. 화면에 박아 둔 글이 있으면 바뀌지 않는다.</summary>
        [UnityTest]
        public IEnumerator UsedTop_ReasonFollowsTheTextTable_InHandZoomAndDetail()
        {
            yield return Open("ENC.F1.N3");
            var top = Give("RD15_C_NEC_TP01");
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(Ctx, new CardPlay { Card = top, Position = SlotPosition.Front }));
            Ctx.ExecuteJudgment(new JudgmentInputRecord("Kill"), c => c.Queue.EnqueueMain(
                new DamageAction { Source = c.Enemies[0], Target = c.Allies[0], BaseDamage = 999, IgnoreDefense = true }));
            Assert.IsTrue(Ctx.Player.Deck.AddToHand(top));
            Ctx.Player.CurrentCrystal = 9;

            const string reason = "표에서 바꾼 사유";
            var texts = OfficialTextCatalog.Parse("{\"rows\":[{\"key\":\"ui.card.top_already_used\",\"ko\":\"" + reason + "\"}]}");
            Assert.IsEmpty(texts.Errors);
            _view.GetType().GetField("Display", Hidden).SetValue(_view, new UiDisplayText(Catalog.Raw.Schema, Field<GameData>("_data"), _ => { }, texts));
            Redraw();
            yield return null;

            string card = "Card_" + (Array.FindIndex(Snap.Hand, c => c.InstanceId == top.InstanceId) + 1);
            StringAssert.Contains(reason, TextOf(card), "손패");
            Hover(card);
            StringAssert.Contains(reason, TextOf("HandZoom"), "확대");
            yield return Click(card);
            StringAssert.EndsWith("사용할 수 없습니다: " + reason, Field<TMP_Text>("_modalText").text, "상세");
        }

        [UnityTest]
        public IEnumerator CoreReservation_IsShownNextToTheCrystal_AndPaidOnTheNextTurn()
        {
            yield return Open("ENC.F1.N3", "ELE");
            string Crystal() => Field<TMP_Text>("_resources").text;
            Assert.AreEqual("크리스탈 3", Crystal());
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(Ctx, new CardPlay { Card = Give("RD15_C_ELE_SM01"), Position = SlotPosition.Front }));
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(Ctx, new CardPlay { Card = Give("RD15_C_ELE_SS01", 9002, 3), Target = Ctx.Allies[0], Element = ElementKind.Fire }));
            Redraw();
            Assert.AreEqual("크리스탈 2  (+예약1)", Crystal());
            AssertTextFits();
            Assert.IsTrue(Session.TryEndTurn());
            Redraw();
            Assert.AreEqual("크리스탈 4", Crystal());
        }

        [UnityTest]
        public IEnumerator RelicTips_NameTheKind_AndOnlyTheStarterIsLocked()
        {
            yield return Open("ENC.F1.N3");
            Session.Run.Relics.AddRange(new[] { "RD17-N05", "RD17-B01" });
            var tips = new Dictionary<string, (string Title, string Body)>();
            Action<GameObject, string, string> record = (target, title, body) => tips[target.name] = (title, body);
            _view.GetType().GetField("Tip", Hidden).SetValue(_view, record);
            Redraw();
            Assert.AreEqual(("시작 유물 · 망자의 왕관", "일반 유물 · 철 파편", "보스 유물 · 묘지 열쇠"),
                (tips["Relic_RD17-S01"].Title, tips["Relic_RD17-N05"].Title, tips["Relic_RD17-B01"].Title));
            StringAssert.EndsWith("\n전투당 1/1\n판매·제거 불가", tips["Relic_RD17-S01"].Body);
            StringAssert.EndsWith("\n라운드당 1/1", tips["Relic_RD17-N05"].Body);
            StringAssert.EndsWith("\n전투당 1/1", tips["Relic_RD17-B01"].Body);
        }

        [UnityTest]
        public IEnumerator AllThirteenRelics_FitInOneRow_WithTheStarterFirst()
        {
            foreach (var (cls, starter) in new[] { ("NEC", "RD17-S01"), ("ELE", "RD17-S02"), ("BEA", "RD17-S03"), ("HOL", "RD17-S04") })
            {
                yield return Open("ENC.F1.N3", cls);
                Session.Run.Relics.AddRange(NormalAndBoss);
                Redraw();
                yield return null;
                AssertTextFits();
                var chips = UnityEngine.Object.FindObjectsByType<RectTransform>(FindObjectsSortMode.None).Where(r => r.name.StartsWith("Relic_", StringComparison.Ordinal))
                    .OrderBy(r => r.position.x).Select(r => r.name).ToArray();
                Assert.AreEqual((13, "Relic_" + starter), (chips.Length, chips[0]));
            }
        }
    }

    /// <summary>IMP-109 런 화면의 유물 분류 표시 (`RD-20` §10.5): 맵의 유물 줄, 승리 보상, 결과.</summary>
    [Category("IMP_109")]
    public sealed class Imp109RunDisplayPlayModeTests : RunScreenPlayModeBase
    {
        static string Text(string name) => UnityEngine.Object.FindObjectsByType<TMP_Text>(FindObjectsSortMode.None).First(t => t.name == name).text;

        static (string Title, string Body) TipOf(string name)
        {
            ExecuteEvents.Execute(Named(name).gameObject, new PointerEventData(EventSystem.current), ExecuteEvents.pointerEnterHandler);
            return (Text("TipTitle"), Text("TipBody"));
        }

        [UnityTest]
        public IEnumerator Map_NamesTheRelicKind_LocksOnlyTheStarter_AndFitsThirteenRelics()
        {
            yield return StartRun();
            Run.Relics.AddRange(Imp109BattleDisplayPlayModeTests.NormalAndBoss);
            // 자리만 보는 확인이라 시작 유물의 ID만 바꿔 네 이름을 모두 그린다. 마지막은 원래의 NEC 유물이다.
            foreach (string id in new[] { "RD17-S02", "RD17-S03", "RD17-S04", "RD17-S01" })
            {
                Run.Relics[0] = id;
                Redraw();
                yield return null;
                AssertTextFits();
                var chips = Buttons("Relic_").OrderBy(b => b.transform.position.x).Select(b => b.name).ToArray();
                Assert.AreEqual((13, "Relic_" + id), (chips.Length, chips[0]));
            }

            var starter = TipOf("Relic_RD17-S01");
            Assert.AreEqual("시작 유물 · 망자의 왕관", starter.Title);
            StringAssert.EndsWith("\n전투당 1/1\n판매·제거 불가", starter.Body);
            AssertTextFits();
            var normal = TipOf("Relic_RD17-N08");
            Assert.AreEqual("일반 유물 · 상점 인장", normal.Title);
            StringAssert.EndsWith("\n상점당 1/1", normal.Body);
            var boss = TipOf("Relic_RD17-B04");
            Assert.AreEqual("보스 유물 · 왕관 파편", boss.Title);
            StringAssert.EndsWith("\n전투당 1/1", boss.Body);
        }

        [UnityTest]
        public IEnumerator RewardAndResult_NameTheRelicKind()
        {
            yield return StartRun();
            foreach (var (node, kind) in new[] { (NodeKind.Elite, "일반 유물 · "), (NodeKind.Boss, "보스 유물 · ") })
            {
                yield return AdvanceTo(v => v.Screen == RunScreen.Reward && v.Run.NodeKind == node && v.Reward?.RelicOfferId != null);
                StringAssert.StartsWith(kind, TipOf("RewardRelic").Title);
            }
            yield return Tap(Key.Escape);
            yield return Press("OpenForfeit");
            yield return Press("ConfirmAccept");
            Assert.AreEqual(RunScreen.Result, View.Screen);
            Assert.AreEqual("시작 유물 · 망자의 왕관", TipOf("Relic_RD17-S01").Title);
        }
    }
}
