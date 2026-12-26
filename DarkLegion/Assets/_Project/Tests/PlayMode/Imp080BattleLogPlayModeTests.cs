using System;
using System.Collections;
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
    /// <summary>IMP-080 (#249) 전투 기록 패널을 실제 화면 자리와 키로 확인한다 (PNL-02, W-20, RC-UI32).</summary>
    [Category("IMP_080")]
    public sealed class Imp080BattleLogPlayModeTests : OfficialBattlePlayModeBase
    {
        string[] Rows() => _view == null ? new string[0] : UnityEngine.Object.FindObjectsByType<RectTransform>(FindObjectsSortMode.None)
            .Where(r => r.name.StartsWith("LogLine_")).OrderByDescending(r => r.position.y).Select(r => r.GetComponentInChildren<TMP_Text>().text).ToArray();

        /// <summary>그 점에서 맨 위에 있는 물건. 기록 줄은 클릭을 받지 않으므로 Hit로는 찾을 수 없다.</summary>
        static GameObject Top(Vector2 at)
        {
            var hits = new System.Collections.Generic.List<RaycastResult>();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = at }, hits);
            Assert.IsNotEmpty(hits);
            return hits[0].gameObject;
        }

        IEnumerator Wheel(float y)
        {
            var at = At(Rect("BattleLog"));
            var target = Top(at);
            ExecuteEvents.ExecuteHierarchy(target, new PointerEventData(EventSystem.current) { position = at, scrollDelta = new Vector2(0f, y) }, ExecuteEvents.scrollHandler);
            yield return null;
            yield return null;
        }

        [UnityTest]
        public IEnumerator Button_And_L_ToggleThePanel_WithoutBlockingPlay()
        {
            yield return Open("ENC.F1.E1");
            Assert.IsFalse(Exists("BattleLog"));
            yield return Click("Pile_기록");
            Assert.IsTrue(Exists("BattleLog"));
            StringAssert.Contains("— 라운드 1 —", string.Join("\n", Rows()));
            AssertTextFits();
            yield return Tap(Key.L);
            yield return null;
            Assert.IsFalse(Exists("BattleLog"));
            yield return Tap(Key.L);
            Assert.IsTrue(Exists("BattleLog"));

            // 열어 둔 채로 카드를 쓰고 턴을 끝낸다. 새 줄이 바로 보인다.
            var card = Give("RD15_C_COM_TR01", 9100);
            yield return null;
            string name = "Card_" + (Array.FindIndex(Snap.Hand, c => c.InstanceId == card.InstanceId) + 1);
            yield return Click(name);
            yield return Click(name);
            StringAssert.Contains("함정 설치: 가시 덫", string.Join("\n", Rows()));
            int turn = Snap.Turn;
            yield return Click("EndTurn");
            Assert.AreEqual(turn + 1, Snap.Turn);
            Assert.IsTrue(Exists("BattleLog"));
            AssertTextFits();
            yield return Click("CloseLog");
            yield return null;
            Assert.IsFalse(Exists("BattleLog"));
        }

        [UnityTest]
        public IEnumerator PageKeysAndWheel_ShowOlderLines_AndKeepThePlace()
        {
            yield return Open("ENC.F1.E1");
            for (int i = 0; i < 3 && Ctx.Outcome == BattleOutcome.None; i++) Session.TryEndTurn();
            Redraw();
            yield return Tap(Key.L);
            var latest = Rows();
            yield return Tap(Key.PageUp);
            yield return null;
            var older = Rows();
            CollectionAssert.AreNotEqual(latest, older);
            Session.TryEndTurn();
            Redraw();
            yield return null;
            yield return null;
            CollectionAssert.AreEqual(older, Rows(), "읽던 자리를 지킨다");
            yield return Wheel(1f);
            CollectionAssert.AreNotEqual(older, Rows());
            for (int i = 0; i < 40; i++) yield return Tap(Key.PageUp);
            yield return null;
            StringAssert.Contains("— 라운드 1 —", Rows()[0]);
            for (int i = 0; i < 60; i++) yield return Tap(Key.PageDown);
            yield return null;
            StringAssert.StartsWith((Session.Log.Lines.Count - Rows().Length + 1) + "~", TextOf("LogPosition"));
        }

        [UnityTest]
        public IEnumerator Hover_MarksTheUnitsOfThatLine()
        {
            yield return Open("ENC.F1.E1");
            yield return Tap(Key.L);
            var line = Session.Log.Lines.Last(l => l.Kind == BattleEventKind.IntentFixed);
            int enemy = Array.FindIndex(Snap.Enemies, e => e.UnitId == line.ActorUnitId) + 1;
            Assert.Greater(enemy, 0);
            Assert.IsFalse(Exists("LogTarget"));
            var row = Rect("LogLine_" + Rows().Length);
            var target = Top(At(row));
            ExecuteEvents.ExecuteHierarchy(target, new PointerEventData(EventSystem.current), ExecuteEvents.pointerEnterHandler);
            // 행위자와 대상에 표시가 하나씩 붙는다. 찾는 순서는 정해져 있지 않으므로 전부 본다.
            var marks = UnityEngine.Object.FindObjectsByType<RectTransform>(FindObjectsSortMode.None).Where(r => r.name == "LogTarget").ToArray();
            Assert.AreEqual(line.TargetUnitId == null || line.TargetUnitId == line.ActorUnitId ? 1 : 2, marks.Length);
            Assert.IsTrue(marks.Any(m => Vector2.Distance(At(m), At(Rect("Enemy_" + enemy))) < 2f), "행위자 칸에 표시");
            ExecuteEvents.ExecuteHierarchy(target, new PointerEventData(EventSystem.current), ExecuteEvents.pointerExitHandler);
            yield return null;
            Assert.IsFalse(Exists("LogTarget"));
        }

        [UnityTest]
        public IEnumerator Paused_OpensAboveTheMenu_AndEscapeClosesItFirst()
        {
            yield return Open("ENC.F1.E1");
            var type = _view.GetType();
            type.GetField("InputBlocked", Hidden).SetValue(_view, (Func<bool>)(() => Session.Paused));
            type.GetField("PauseInspect", Hidden).SetValue(_view, (Func<bool>)(() => true));
            type.GetMethod("SetPaused", Hidden).Invoke(_view, new object[] { true });
            yield return Tap(Key.L);
            Assert.IsTrue(Exists("BattleLog"));
            var canvas = Rect("BattleLog").GetComponent<Canvas>();
            Assert.IsTrue(canvas.overrideSorting && canvas.sortingOrder > 70 && canvas.sortingOrder < 100);
            AssertTextFits();
            int total = Session.Log.Total;
            Assert.IsTrue((bool)type.GetMethod("CloseInspect", Hidden).Invoke(_view, null), "Esc는 기록부터 닫는다");
            yield return null;
            Assert.IsFalse(Exists("BattleLog"));
            Assert.AreEqual(total, Session.Log.Total);
            yield return Tap(Key.L);
            type.GetMethod("SetPaused", Hidden).Invoke(_view, new object[] { false });
            yield return null;
            yield return null;
            Assert.IsFalse(Rect("BattleLog").GetComponent<Canvas>().overrideSorting, "다시 시작하면 아래 띠로 돌아간다");
        }
    }
}
