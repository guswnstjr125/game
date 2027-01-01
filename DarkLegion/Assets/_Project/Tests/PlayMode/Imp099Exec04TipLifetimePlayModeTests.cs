using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DarkLegion.Core;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace DarkLegion.Tests.PlayMode
{
    /// <summary>
    /// IMP-099 EXEC-04 F10: 줄을 휠로 넘긴 뒤에도 짧은 상세는 지금 포인터나 초점이 있는, 눈에 보이는 칸의 것이어야 한다.
    /// 마우스 장치의 상태를 입력 대기열에 넣어 실제 입력 모듈과 같은 경로(이동 판정 → 휠)를 지난다.
    /// </summary>
    [Category("IMP_099")]
    public sealed class Imp099Exec04TipLifetimePlayModeTests : RunScreenPlayModeBase
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        readonly List<string> _trace = new List<string>();
        Mouse _mouse;
        bool _added;
        string _rowName;

        static RectTransform Find(string name) => UnityEngine.Object.FindObjectsByType<RectTransform>(FindObjectsSortMode.None).SingleOrDefault(r => r.name == name);
        ScrollRect Row => Find(_rowName).GetComponent<ScrollRect>();
        RectTransform[] Chips => Row.content.Cast<RectTransform>().ToArray();

        [TearDown]
        public void RemoveMouse()
        {
            if (_added) InputSystem.RemoveDevice(_mouse);
            _added = false;
            _trace.Clear();
        }

        IEnumerator Ready(string row)
        {
            _rowName = row;
            bool battle = row == "RelicZone";
            yield return battle ? EnterBattle() : StartRun();
            Run.Relics.AddRange(Imp109BattleDisplayPlayModeTests.NormalAndBoss);
            if (battle)
            {
                var view = GameObject.Find("BattleScreen").GetComponent("BattleScreenView");
                view.GetType().GetMethod("Refresh", Hidden).Invoke(view, null);
            }
            else Redraw();
            yield return null;
            _added = Mouse.current == null;
            _mouse = Mouse.current ?? InputSystem.AddDevice<Mouse>();
            Assert.IsTrue(Row.horizontal, "전제: 넘치는 줄");
        }

        void Put(Vector2 at, float wheel = 0f) => InputSystem.QueueStateEvent(_mouse, new MouseState { position = at, scroll = new Vector2(0f, wheel) });

        /// <summary>지금 상세의 주인. 안 보이면 null.</summary>
        string Owner()
        {
            var root = (Component)ControllerType.GetField("_tipRoot", Any).GetValue(_controller);
            var owner = (Component)ControllerType.GetField("_tipOwner", Any).GetValue(_controller);
            Assert.AreEqual(root.gameObject.activeInHierarchy, owner != null, "보이는 상세에는 주인이 있다");
            return owner == null ? null : owner.name;
        }

        /// <summary>실제로 포인터 아래에 있는 칸.</summary>
        string Under(Vector2 at)
        {
            var hits = new List<RaycastResult>();
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = at }, hits);
            var chip = hits.Count == 0 ? null : hits[0].gameObject.GetComponentsInParent<Transform>().FirstOrDefault(t => t.parent == Row.content);
            return chip == null ? null : chip.name;
        }

        void Check(string when, string expected, Vector2 at)
        {
            _trace.Add($"{when}: 포인터 아래 {Under(at) ?? "없음"}, 상세 {Owner() ?? "없음"}, 줄 {Row.content.anchoredPosition.x:0}");
            Assert.AreEqual(expected, Owner(), string.Join("\n", _trace));
        }

        static Vector2 Center(RectTransform rect) => ScreenWheel.WorldRect(rect).center;

        /// <summary>마우스를 가만히 두고 굴린다. 줄이 움직인 다음 프레임에 상세가 새 칸으로 옮겨 가야 한다.</summary>
        [UnityTest]
        public IEnumerator WheelWithoutMoving_TheTipFollowsTheChipUnderThePointer([Values("Row유물", "RelicZone")] string row, [Values(1, 3, 8)] int burst)
        {
            yield return Ready(row);
            // 칸의 오른쪽 끝 바로 안쪽. 줄이 조금만 움직여도 다음 칸이 포인터 아래로 온다.
            var chip = ScreenWheel.WorldRect(Chips[3]);
            var at = new Vector2(chip.xMax - 2f, chip.center.y);
            Put(at);
            yield return null;
            yield return null;
            Check("처음", Under(at), at);
            var owners = new HashSet<string>();
            foreach (float way in new[] { -1f, 1f })
                for (int i = 0; i < 24; i++)
                {
                    for (int n = 0; n < burst; n++) Put(at, way);
                    yield return null; // 이 프레임에 줄이 움직인다.
                    Put(at);
                    yield return null; // 이 프레임에 포인터 아래를 다시 찾는다.
                    Check("휠 " + way + " " + i, Under(at), at);
                    owners.Add(Owner());
                }
            TestContext.WriteLine(string.Join("\n", _trace));
            Assert.Greater(owners.Count, 1, "전제: 다른 칸으로 옮겨 갔다");
        }

        /// <summary>굴린 직후 밖으로 나가면 상세가 사라진다. 휠과 이동이 같은 프레임에 겹쳐도 같다.</summary>
        [UnityTest]
        public IEnumerator WheelThenLeaving_ClosesTheTip([Values("Row유물", "RelicZone")] string row, [Values(0, 1, 2)] int framesBetween)
        {
            yield return Ready(row);
            var outside = new Vector2(Screen.width * 0.5f, Screen.height * 0.002f);
            for (int i = 0; i < 30; i++)
            {
                var at = Center(Row.viewport) + new Vector2(i % 5 * 9f - 18f, 0f);
                Put(at);
                yield return null;
                yield return null;
                for (int n = 0; n < 1 + i % 4; n++) Put(at, i / 6 % 2 == 0 ? -1f : 1f);
                for (int f = 0; f < framesBetween; f++) yield return null;
                Put(outside);
                yield return null;
                yield return null;
                Check("나감 " + i, null, outside);
            }
        }

        /// <summary>
        /// 이동 신호가 전달되지 않으면 게임이 아는 포인터는 옛 자리에 있다. 그때 상세는 옛 자리의 칸 것이고, 다음 이동이 전달되면 바로 닫힌다.
        /// 자동 입력이 굴린 직후 한 번만 옮겼을 때 보인 모습과 같다.
        /// </summary>
        [UnityTest]
        public IEnumerator UndeliveredMove_KeepsTheTipOfTheLastDeliveredPosition_UntilTheNextMove()
        {
            yield return Ready("RelicZone");
            var at = Center(Row.viewport);
            Put(at);
            yield return null;
            for (int n = 0; n < 3; n++) Put(at, -1f);
            yield return null;
            for (int i = 0; i < 10; i++) yield return null; // 이동이 오지 않는다.
            Assert.IsNotNull(Under(at));
            Check("전달 안 됨", Under(at), at);
            var outside = new Vector2(Screen.width * 0.5f, Screen.height * 0.002f);
            Put(outside);
            yield return null;
            Check("다음 이동", null, outside);
        }

        /// <summary>키보드 초점으로 띄운 상세: 끝까지 넘겨도 초점 칸은 줄에 걸쳐 있고 상세는 초점을 따른다. 초점이 떠나면 닫힌다.</summary>
        [UnityTest]
        public IEnumerator FocusedChip_KeepsItsTipWhileFocused_AndClosesWithTheFocus()
        {
            yield return Ready("Row유물");
            var outside = new Vector2(Screen.width * 0.5f, Screen.height * 0.002f);
            Put(outside);
            yield return null;
            var first = Chips[0];
            EventSystem.current.SetSelectedGameObject(first.gameObject);
            yield return null;
            Check("초점", first.name, outside);
            float start = Row.content.anchoredPosition.x;
            for (int i = 0; i < 12; i++) { Put(Center(Row.viewport), -1f); yield return null; }
            Put(outside);
            yield return null;
            yield return null;
            Assert.Less(Row.content.anchoredPosition.x, start - 1f, "전제: 넘겼다");
            Assert.Greater(ScreenWheel.WorldRect(first).xMax, ScreenWheel.WorldRect(Row.viewport).xMin, "초점 칸은 아직 보인다");
            EventSystem.current.SetSelectedGameObject(null);
            yield return null;
            Check("초점 해제", null, outside);
        }

        /// <summary>다시 그리거나 화면이 꺼지면 주인과 함께 상세도 사라진다.</summary>
        [UnityTest]
        public IEnumerator RedrawOrDisable_ClosesTheTip([Values("Row유물", "RelicZone")] string row)
        {
            yield return Ready(row);
            var at = Center(Row.viewport);
            Put(at);
            yield return null;
            yield return null;
            Assert.IsNotNull(Owner(), "전제");
            var chip = Chips.Single(c => c.name == Owner()).gameObject;
            chip.SetActive(false);
            Assert.IsNull(Owner());
            yield return null;
            chip.SetActive(true);
            yield return null;
            yield return null;
            Check("다시 켬", Under(at), at);
        }
    }
}
