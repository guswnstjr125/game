using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using DarkLegion.Core;

namespace DarkLegion.Tests.PlayMode
{
    /// <summary>
    /// FIX-QA-04 (#375): 몬스터 카드 드래그 소환 회귀. 손패 카드와 칸의 실제 uGUI 처리기(DragSource·Clicker·SlotDrop)를
    /// 입력 모듈(InputSystemUIInputModule)과 같은 순서로 부르고, 이벤트 사이에 실제 프레임을 넘긴다.
    /// 마우스가 칸 위에서 멈춘 뒤(드래그 이벤트 없는 프레임) 놓아도 소환돼야 한다. 직접 TrySummon을 부르지 않는다.
    /// 안내(D-32)를 끈 전투를 붙여 안내 제한과 무관하게 소환 계약(비용·칸·차단)만 본다.
    /// </summary>
    public sealed class BattleDragSummonPlayModeTests
    {
        GameObject _root;
        Component _view;
        bool _blocked;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            var viewType = Type.GetType("DarkLegion.UI.BattleScreenView, Assembly-CSharp");
            Assert.NotNull(viewType, "BattleScreenView를 찾지 못했습니다");
            var data = (GameData)viewType.GetMethod("LoadData", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, null);
            var session = BattleScreenSession.StartFirstNecBattle(GameDataLoader.Load(data), 375L, tutorialEnabled: false);
            _root = new GameObject("BattleScreen");
            _view = _root.AddComponent(viewType);
            viewType.GetMethod("Attach", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(_view, new object[] { session, data, null });
            _blocked = false;
            viewType.GetField("InputBlocked", BindingFlags.NonPublic | BindingFlags.Instance)
                .SetValue(_view, new Func<bool>(() => _blocked));
            yield return null;
            yield return null;
            Assert.NotNull(EventSystem.current, "EventSystem이 없습니다");
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var name in new[] { "BattleCanvas", "EventSystem" })
            {
                var go = GameObject.Find(name);
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
            }
            if (_root != null) UnityEngine.Object.DestroyImmediate(_root);
        }

        T Field<T>(string name) => (T)_view.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(_view);

        BattleScreenSession Session => Field<BattleScreenSession>("_session");
        BattleScreenSnapshot Snap => Session.Capture();

        void SetPaused(bool paused)
        {
            _blocked = paused;
            _view.GetType().GetMethod("SetPaused", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(_view, new object[] { paused });
        }

        HandCardView Monster(int minCost = 0)
        {
            var card = Snap.Hand.FirstOrDefault(c => c.Type == CardType.Monster && c.Playable && c.Cost >= minCost);
            Assert.NotNull(card, "쓸 수 있는 몬스터 카드가 손패에 없습니다");
            return card;
        }

        GameObject HandBox(int instanceId)
        {
            int index = Array.FindIndex(Snap.Hand, c => c.InstanceId == instanceId);
            Assert.GreaterOrEqual(index, 0);
            return Field<RectTransform>("_handRow").GetChild(index).gameObject;
        }

        GameObject SlotBox(string row, SlotView[] slots, SlotPosition position)
        {
            // 화면은 숨긴 칸(적 Ex1·Ex2 빈 칸)을 만들지 않는다.
            int index = Array.FindIndex(slots.Where(s => !s.Hidden).ToArray(), s => s.Position == position);
            Assert.GreaterOrEqual(index, 0);
            return Field<RectTransform>(row).GetChild(index).gameObject;
        }

        GameObject AllyBox(SlotPosition position) => SlotBox("_allyRow", Snap.Allies, position);

        static Vector2 ScreenOf(GameObject go) => RectTransformUtility.WorldToScreenPoint(null, ((RectTransform)go.transform).position);

        static bool GhostVisible() => GameObject.Find("Drag") != null;

        /// <summary>
        /// 카드를 눌러 <paramref name="target"/> 위로 끌고, 드래그 이벤트 없이 <paramref name="holdFrames"/>프레임 머문 뒤 놓는다.
        /// 놓는 순서는 입력 모듈과 같다: PointerUp → (같은 대상이면) PointerClick → EndDrag.
        /// </summary>
        IEnumerator DragCard(int instanceId, Vector2 target, int holdFrames)
        {
            var source = HandBox(instanceId);
            var start = ScreenOf(source);
            var ev = new PointerEventData(EventSystem.current)
            {
                button = PointerEventData.InputButton.Left,
                position = start,
                pressPosition = start,
                eligibleForClick = true,
                useDragThreshold = true,
                pointerPress = source,
                rawPointerPress = source,
                pointerClick = source,
                pointerDrag = source,
            };
            ExecuteEvents.Execute(source, ev, ExecuteEvents.pointerDownHandler);
            ExecuteEvents.Execute(source, ev, ExecuteEvents.initializePotentialDrag);
            yield return null;

            ev.position = Vector2.Lerp(start, target, 0.5f);
            ExecuteEvents.Execute(source, ev, ExecuteEvents.beginDragHandler);
            ev.dragging = true;
            ExecuteEvents.Execute(source, ev, ExecuteEvents.dragHandler);
            Assert.IsTrue(GhostVisible(), "드래그 중 고스트가 보여야 합니다");
            yield return null;

            ev.position = target;
            ExecuteEvents.Execute(source, ev, ExecuteEvents.dragHandler);
            for (int i = 0; i < holdFrames; i++) yield return null;

            ExecuteEvents.Execute(source, ev, ExecuteEvents.pointerUpHandler);
            if (ReferenceEquals(source, OverHandBox(target)) && ev.eligibleForClick)
                ExecuteEvents.Execute(source, ev, ExecuteEvents.pointerClickHandler);
            ev.eligibleForClick = false;
            ExecuteEvents.Execute(source, ev, ExecuteEvents.endDragHandler);
            ev.dragging = false;
            yield return null;
        }

        GameObject OverHandBox(Vector2 position)
        {
            var row = Field<RectTransform>("_handRow");
            for (int i = 0; i < row.childCount; i++)
            {
                var child = (RectTransform)row.GetChild(i);
                if (RectTransformUtility.RectangleContainsScreenPoint(child, position, null)) return child.gameObject;
            }
            return null;
        }

        void AssertUnchanged(BattleScreenSnapshot before, string because)
        {
            var after = Snap;
            Assert.AreEqual(before.Crystal, after.Crystal, because + ": Crystal");
            CollectionAssert.AreEqual(before.Hand.Select(c => c.InstanceId), after.Hand.Select(c => c.InstanceId), because + ": 손패");
            CollectionAssert.AreEqual(before.Allies.Select(s => s.UnitId), after.Allies.Select(s => s.UnitId), because + ": 아군 칸");
            Assert.AreEqual(before.Turn, after.Turn, because + ": 턴");
            Assert.IsFalse(GhostVisible(), because + ": 고스트가 남으면 안 됩니다");
        }

        void AssertSummonedOnce(BattleScreenSnapshot before, HandCardView card, SlotPosition position)
        {
            var after = Snap;
            Assert.AreEqual(before.Crystal - card.Cost, after.Crystal, "비용은 정확히 한 번 냅니다");
            Assert.AreEqual(before.Hand.Length - 1, after.Hand.Length, "손패가 1장 줄어듭니다");
            Assert.IsFalse(after.Hand.Any(c => c.InstanceId == card.InstanceId), "드래그한 카드가 손패에서 빠집니다");
            var slot = after.Allies.Single(s => s.Position == position);
            Assert.IsTrue(slot.Occupied, "놓은 칸에 몬스터가 섭니다");
            Assert.AreEqual(before.Allies.Count(s => s.Occupied) + 1, after.Allies.Count(s => s.Occupied), "몬스터는 하나만 섭니다");
            Assert.Greater(slot.Hp, 0);
            Assert.AreEqual(-1, Field<int>("_selectedCard"), "드롭 후 카드 선택이 남지 않습니다");
            Assert.IsFalse(GhostVisible(), "고스트가 남으면 안 됩니다");
        }

        [UnityTest]
        public IEnumerator HoldOverEmptySlot_ThenDrop_SummonsOnce()
        {
            var card = Monster();
            var before = Snap;
            yield return DragCard(card.InstanceId, ScreenOf(AllyBox(SlotPosition.Front)), holdFrames: 5);
            AssertSummonedOnce(before, card, SlotPosition.Front);
        }

        [UnityTest]
        public IEnumerator DropInSameFrameAsLastMove_SummonsOnce()
        {
            var card = Monster();
            var before = Snap;
            yield return DragCard(card.InstanceId, ScreenOf(AllyBox(SlotPosition.Middle)), holdFrames: 0);
            AssertSummonedOnce(before, card, SlotPosition.Middle);
        }

        [UnityTest]
        public IEnumerator InvalidDrops_ChangeNothing_AndClearDrag()
        {
            var first = Monster();
            yield return DragCard(first.InstanceId, ScreenOf(AllyBox(SlotPosition.Front)), holdFrames: 3);
            Assert.IsTrue(Snap.Allies.Single(s => s.Position == SlotPosition.Front).Occupied, "준비: Front 소환");

            var card = Monster();
            var before = Snap;
            yield return DragCard(card.InstanceId, ScreenOf(AllyBox(SlotPosition.Front)), holdFrames: 3);
            AssertUnchanged(before, "이미 찬 칸");

            var enemy = Snap.Enemies.First(e => !e.Hidden);
            yield return DragCard(card.InstanceId, ScreenOf(SlotBox("_enemyRow", Snap.Enemies, enemy.Position)), holdFrames: 3);
            AssertUnchanged(before, "적 칸");

            yield return DragCard(card.InstanceId, new Vector2(2f, 2f), holdFrames: 3);
            AssertUnchanged(before, "칸 밖 (취소)");

            yield return DragCard(card.InstanceId, ScreenOf(AllyBox(SlotPosition.Back)), holdFrames: 3);
            AssertSummonedOnce(before, card, SlotPosition.Back);
        }

        [UnityTest]
        public IEnumerator NotEnoughCrystal_BlocksDragSummon()
        {
            var card = Monster(minCost: 1);
            Session.Context.Player.CurrentCrystal = card.Cost - 1;
            var before = Snap;
            yield return DragCard(card.InstanceId, ScreenOf(AllyBox(SlotPosition.Front)), holdFrames: 3);
            AssertUnchanged(before, "Crystal 부족");
            Assert.GreaterOrEqual(Snap.Crystal, 0);
        }

        [UnityTest]
        public IEnumerator Paused_BlocksDragSummon_ResumeRestoresIt()
        {
            var card = Monster();
            SetPaused(true);
            var before = Snap;
            yield return DragCard(card.InstanceId, ScreenOf(AllyBox(SlotPosition.Front)), holdFrames: 3);
            AssertUnchanged(before, "일시정지 중 드래그");
            Assert.AreEqual(-1, Field<int>("_selectedCard"), "일시정지 중 선택이 생기지 않습니다");

            SetPaused(false);
            yield return null;
            before = Snap;
            yield return DragCard(card.InstanceId, ScreenOf(AllyBox(SlotPosition.Front)), holdFrames: 3);
            AssertSummonedOnce(before, card, SlotPosition.Front);
        }

        [UnityTest]
        public IEnumerator DragStartedBeforePause_DroppedWhilePaused_DoesNotSummon()
        {
            var card = Monster();
            var before = Snap;
            var source = HandBox(card.InstanceId);
            var start = ScreenOf(source);
            var target = ScreenOf(AllyBox(SlotPosition.Front));
            var ev = new PointerEventData(EventSystem.current)
            {
                button = PointerEventData.InputButton.Left, position = start, pressPosition = start,
                eligibleForClick = true, pointerPress = source, pointerClick = source, pointerDrag = source,
            };
            ExecuteEvents.Execute(source, ev, ExecuteEvents.initializePotentialDrag);
            ev.position = target;
            ExecuteEvents.Execute(source, ev, ExecuteEvents.beginDragHandler);
            ev.dragging = true;
            ExecuteEvents.Execute(source, ev, ExecuteEvents.dragHandler);
            yield return null;
            SetPaused(true);
            yield return null;
            yield return null;
            ExecuteEvents.Execute(source, ev, ExecuteEvents.pointerUpHandler);
            ev.eligibleForClick = false;
            ExecuteEvents.Execute(source, ev, ExecuteEvents.endDragHandler);
            yield return null;
            AssertUnchanged(before, "일시정지 전에 시작한 드래그");

            SetPaused(false);
            yield return null;
            yield return DragCard(card.InstanceId, target, holdFrames: 3);
            AssertSummonedOnce(before, card, SlotPosition.Front);
        }

        [UnityTest]
        public IEnumerator DragBackOntoSameCard_AfterHold_DoesNotTurnIntoClick()
        {
            var card = Monster();
            var before = Snap;
            var source = HandBox(card.InstanceId);
            // 카드 위에서 크게 움직였다가 같은 카드 위로 돌아와 멈춘 뒤 놓는다. 입력 모듈은 이때 PointerClick도 보낸다.
            var back = ScreenOf(source) + new Vector2(12f, 0f);
            yield return DragCard(card.InstanceId, back, holdFrames: 3);
            AssertUnchanged(before, "같은 카드 위 드롭");
            Assert.AreEqual(-1, Field<int>("_selectedCard"), "드래그 끝이 카드 클릭(선택)으로 이어지면 안 됩니다");
        }

        [UnityTest]
        public IEnumerator ClickSummon_StillWorks_AfterDragSummon()
        {
            var dragged = Monster();
            var before = Snap;
            yield return DragCard(dragged.InstanceId, ScreenOf(AllyBox(SlotPosition.Front)), holdFrames: 3);
            AssertSummonedOnce(before, dragged, SlotPosition.Front);

            var card = Monster();
            before = Snap;
            Click(HandBox(card.InstanceId));
            yield return null;
            Assert.AreEqual(card.InstanceId, Field<int>("_selectedCard"), "클릭으로 카드를 고릅니다");
            Click(AllyBox(SlotPosition.Middle));
            yield return null;
            AssertSummonedOnce(before, card, SlotPosition.Middle);
        }

        static void Click(GameObject go)
        {
            var ev = new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left, position = ScreenOf(go) };
            ExecuteEvents.Execute(go, ev, ExecuteEvents.pointerClickHandler);
        }
    }
}
