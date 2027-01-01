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

        /// <summary>시험용 문구만 든 표. 화면에 박아 둔 글이 있으면 이 표로 바꿔도 그대로 남는다.</summary>
        internal static OfficialTextCatalog Texts(params (string key, string ko)[] rows)
        {
            var texts = OfficialTextCatalog.Parse("{\"rows\":[" + string.Join(",", rows.Select(r => "{\"key\":\"" + r.key + "\",\"ko\":\"" + r.ko + "\"}")) + "]}");
            Assert.IsEmpty(texts.Errors);
            return texts;
        }

        /// <summary>유물 분류와 시작 유물 표시의 자리마다 다른 글자 (D-120).</summary>
        internal static readonly (string key, string ko)[] RelicMarks =
        {
            ("ui.relic.starter", "#시작#"), ("ui.relic.normal", "#일반#"), ("ui.relic.boss", "#보스#"), ("ui.relic.starter_tag", "#꼬리표#"), ("ui.relic.starter_locked", "#잠금#")
        };

        void UseTexts(params (string key, string ko)[] rows)
        {
            _view.GetType().GetField("Display", Hidden).SetValue(_view, new UiDisplayText(Catalog.Raw.Schema, Field<GameData>("_data"), _ => { }, Texts(rows)));
            Redraw();
        }

        Dictionary<string, (string Title, string Body)> RelicTips()
        {
            var tips = new Dictionary<string, (string Title, string Body)>();
            Action<GameObject, string, string> record = (target, title, body) => tips[target.name] = (title, body);
            _view.GetType().GetField("Tip", Hidden).SetValue(_view, record);
            Redraw();
            return tips;
        }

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
            UseTexts(("ui.card.top_already_used", reason));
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

        /// <summary>예약 표시는 다음 턴에 더 받을 양이다 (RD-20 §6.1 `+예약n`). 줄어들 양은 보이지 않지만 값과 다음 턴 계산은 그대로다.</summary>
        [UnityTest]
        public IEnumerator Reservation_IsShownOnlyWhenPositive_AndEveryValueStillCounts()
        {
            foreach (var (reserved, shown, nextTurn) in new[] { (2, "크리스탈 3  (+예약2)", 5), (0, "크리스탈 3", 3), (-2, "크리스탈 3", 1), (-5, "크리스탈 3", 0) })
            {
                yield return Open("ENC.F1.N3", "ELE");
                Ctx.Player.NextTurnCrystal = reserved;
                Redraw();
                Assert.AreEqual((shown, reserved), (Field<TMP_Text>("_resources").text, Snap.NextTurnCrystal));
                Assert.IsTrue(Session.TryEndTurn());
                Redraw();
                Assert.AreEqual((nextTurn, 0, "크리스탈 " + nextTurn), (Ctx.Player.CurrentCrystal, Ctx.Player.NextTurnCrystal, Field<TMP_Text>("_resources").text));
            }
        }

        [UnityTest]
        public IEnumerator Discount_Reservation_Relics_AndLog_FollowTheTextTable()
        {
            yield return Open("ENC.F1.N3");
            Session.Run.Relics.AddRange(new[] { "RD17-N05", "RD17-B01" });
            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(Ctx, new CardPlay { Card = Give("RD15_C_NEC_SM01"), Position = SlotPosition.Front }));
            Ctx.ExecuteJudgment(new JudgmentInputRecord("Kill"), c => c.Queue.EnqueueMain(
                new DamageAction { Source = c.Enemies[0], Target = c.Allies[0], BaseDamage = 999, IgnoreDefense = true }));
            var cheap = Give("RD15_C_NEC_NM03", 9002, 3);
            Ctx.Player.NextTurnCrystal = 2;
            Redraw();
            yield return null;
            string card = "Card_" + (Array.FindIndex(Snap.Hand, c => c.InstanceId == cheap.InstanceId) + 1);
            StringAssert.Contains("비용 1 (-1)", TextOf(card), "손패");
            Hover(card);
            StringAssert.StartsWith("비용 1 (할인 -1)  몬스터", TextOf("HandZoom"), "확대");

            UseTexts(RelicMarks.Concat(new[] { ("ui.battle.crystal_reserved", "#예약 {amount}#"), ("ui.card.discount", "#할인 {amount}#"), ("log.relic.RD17-S01", "#기록 {relic} {amount}#") }).ToArray());
            var tips = RelicTips();
            yield return null;
            Assert.AreEqual("크리스탈 3  #예약 2#", Field<TMP_Text>("_resources").text);
            Hover(card);
            StringAssert.StartsWith("비용 1 #할인 1#  몬스터", TextOf("HandZoom"), "확대");
            StringAssert.StartsWith("#꼬리표# 망자의 왕관", TextOf("Relic_RD17-S01"));
            StringAssert.StartsWith("철 파편", TextOf("Relic_RD17-N05"));
            Assert.AreEqual(("#시작# · 망자의 왕관", "#일반# · 철 파편", "#보스# · 묘지 열쇠"),
                (tips["Relic_RD17-S01"].Title, tips["Relic_RD17-N05"].Title, tips["Relic_RD17-B01"].Title));
            StringAssert.EndsWith("\n전투당 1/1\n#잠금#", tips["Relic_RD17-S01"].Body);
            StringAssert.DoesNotContain("#잠금#", tips["Relic_RD17-N05"].Body + tips["Relic_RD17-B01"].Body);

            Assert.AreEqual(PlayResult.Ok, CardPlayer.Play(Ctx, new CardPlay { Card = cheap, Position = SlotPosition.Front }));
            Redraw();
            yield return Click("Pile_기록");
            StringAssert.Contains("#기록 망자의 왕관 -1#", TextOf("BattleLog"));
        }

        [UnityTest]
        public IEnumerator EmptyDiscardPile_ReadsTheSameAsTheOtherPiles()
        {
            yield return Open("ENC.F1.N3");
            foreach (var (pile, title) in new[] { ("Pile_버림", "버린 더미"), ("Pile_소멸", "소멸 더미") })
            {
                yield return Click(pile);
                Assert.AreEqual(title + "\n(없음)", Field<TMP_Text>("_modalText").text);
                yield return Tap(Key.Escape);
            }
        }

        [UnityTest]
        public IEnumerator RelicTips_NameTheKind_AndOnlyTheStarterIsLocked()
        {
            yield return Open("ENC.F1.N3");
            Session.Run.Relics.AddRange(new[] { "RD17-N05", "RD17-B01" });
            var tips = RelicTips();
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

        /// <summary>그 자리 한가운데에 마우스를 올린다. 신호를 곧바로 보내면 마우스가 닿지 않는 글에서도 설명이 뜬 것처럼 보인다.</summary>
        static (string Title, string Body) TipOf(string name)
        {
            var target = Named(name).gameObject;
            ScreenWheel.Reveal((RectTransform)target.transform);
            var corners = new Vector3[4];
            ((RectTransform)target.transform).GetWorldCorners(corners);
            var mouse = new PointerEventData(EventSystem.current) { position = (corners[0] + corners[2]) / 2f };
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(mouse, hits);
            Assert.AreEqual(target, hits.Count == 0 ? null : ExecuteEvents.GetEventHandler<IPointerEnterHandler>(hits[0].gameObject), name + "에 마우스가 닿지 않는다");
            ExecuteEvents.Execute(target, mouse, ExecuteEvents.pointerEnterHandler);
            return (Text("TipTitle"), Text("TipBody"));
        }

        /// <summary>같은 문장이 진짜 표와 시험용 표에서 모두 맞아야 한다. 화면에 박아 둔 글은 시험용 표에서 드러난다.</summary>
        [UnityTest]
        public IEnumerator ClassSelect_Map_Reward_AndResult_ReadTheRelicTextsFromTheTable()
        {
            const string relic = " · 망자의 왕관";
            yield return Press("NewRun");
            yield return Press("Class_NEC");
            StringAssert.StartsWith("시작 유물" + relic + " — 아군이 ", Text("StartRelicDesc"));

            var official = (OfficialProductCatalog)ControllerType.GetProperty("Official", Hidden).GetValue(_controller);
            var data = (GameData)ControllerType.GetField("_data", Hidden).GetValue(_controller);
            ControllerType.GetField("_display", Hidden).SetValue(_controller, new UiDisplayText(official.Raw.Schema, data, _ => { }, Imp109BattleDisplayPlayModeTests.Texts(Imp109BattleDisplayPlayModeTests.RelicMarks)));
            yield return Press("Class_NEC");
            StringAssert.StartsWith("#시작#" + relic + " — ", Text("StartRelicDesc"));

            yield return Press("StartRun");
            Assert.AreEqual(RunScreen.Map, View.Screen);
            StringAssert.StartsWith("#꼬리표# 망자의 왕관\n", Named("Relic_RD17-S01").GetComponentInChildren<TMP_Text>().text);
            var starter = TipOf("Relic_RD17-S01");
            Assert.AreEqual("#시작#" + relic, starter.Title);
            StringAssert.EndsWith("\n전투당 1/1\n#잠금#", starter.Body);

            foreach (var (node, kind) in new[] { (NodeKind.Elite, "#일반# · "), (NodeKind.Boss, "#보스# · ") })
            {
                yield return AdvanceTo(v => v.Screen == RunScreen.Reward && v.Run.NodeKind == node && v.Reward?.RelicOfferId != null);
                StringAssert.StartsWith(kind, TipOf("RewardRelic").Title);
            }
            yield return Tap(Key.Escape);
            yield return Press("OpenForfeit");
            yield return Press("ConfirmAccept");
            Assert.AreEqual(RunScreen.Result, View.Screen);
            Assert.AreEqual("#시작#" + relic, TipOf("Relic_RD17-S01").Title);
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
