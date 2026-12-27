using System;
using System.Collections;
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
    /// IMP-050B (#234): 실제 화면·키보드·버튼이 같은 입력 게이트를 지나는지 본다 (RC-UI03~05).
    /// 타이틀 → 새 게임 → F1-N1 전투의 제품 경로를 그대로 쓴다.
    /// </summary>
    [Category("IMP_050B")]
    public sealed class Imp050bInputGatingPlayModeTests
    {
        const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;

        GameObject _root;
        Component _view;
        string _saveDirectory;
        Keyboard _keyboard;
        bool _addedKeyboard;
        InputSettings.EditorInputBehaviorInPlayMode _editorInput;
        InputSettings.BackgroundBehavior _background;

        [UnitySetUp]
        public IEnumerator SetUp()
        {
            _editorInput = InputSystem.settings.editorInputBehaviorInPlayMode;
            _background = InputSystem.settings.backgroundBehavior;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            _addedKeyboard = Keyboard.current == null;
            _keyboard = Keyboard.current ?? InputSystem.AddDevice<Keyboard>();

            _saveDirectory = System.IO.Path.Combine(Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
            // 안내 전투의 잠금이 섞이지 않게 공식 설정(settings.json)에서 튜토리얼을 끈 상태로 시작한다 (LG-05).
            Assert.IsTrue(new AppSettingsStore(_saveDirectory).Update(s =>
            {
                s.TutorialOffered = true;
                s.TutorialEnabled = false;
            }));
            var type = Type.GetType("DarkLegion.UI.RunMapView, Assembly-CSharp");
            Assert.NotNull(type);
            _root = new GameObject("RunMap");
            _view = _root.AddComponent(type);
            type.GetProperty("SaveDirectory").SetValue(_view, _saveDirectory);
            yield return null;
            yield return null;
            yield return Press("NewGame");
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var name in new[] { "BattleScreen", "MapCanvas", "BattleCanvas", "BattleInspectCanvas", "EventSystem" })
            {
                var go = GameObject.Find(name);
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
            }
            if (_root != null) UnityEngine.Object.DestroyImmediate(_root);
            if (System.IO.Directory.Exists(_saveDirectory)) System.IO.Directory.Delete(_saveDirectory, true);
            if (_addedKeyboard) InputSystem.RemoveDevice(_keyboard);
            InputSystem.settings.editorInputBehaviorInPlayMode = _editorInput;
            InputSystem.settings.backgroundBehavior = _background;
        }

        static Button[] Buttons => UnityEngine.Object.FindObjectsByType<Button>(FindObjectsSortMode.None);
        static Button Named(string name) => Buttons.FirstOrDefault(b => b.name == name);
        static Button Labeled(string text) => Buttons.FirstOrDefault(b => b.GetComponentInChildren<TMP_Text>().text == text);
        static Button Node(string id) => Buttons.FirstOrDefault(b => b.GetComponentInChildren<TMP_Text>().text.StartsWith(id));

        static T Field<T>(object target, string name) => (T)target.GetType().GetField(name, Hidden).GetValue(target);

        IEnumerator Press(string name)
        {
            var button = Named(name);
            Assert.NotNull(button, name + " 버튼이 없습니다");
            button.onClick.Invoke();
            yield return null;
            yield return null;
        }

        /// <summary>키를 한 프레임 누른다. 돌아오는 시점은 그 키를 화면이 처리한 바로 그 프레임이다.</summary>
        IEnumerator Tap(Key key)
        {
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(key));
            yield return null;
            Assert.IsTrue(_keyboard[key].wasPressedThisFrame, key + " 입력이 화면까지 전달되지 않았습니다");
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
        }

        IEnumerator EnterBattle()
        {
            Node("F1-N1").onClick.Invoke();
            yield return null;
            yield return null;
            Assert.NotNull(Battle());
        }

        static Component Battle()
        {
            var go = GameObject.Find("BattleScreen");
            return go == null ? null : go.GetComponent(Type.GetType("DarkLegion.UI.BattleScreenView, Assembly-CSharp"));
        }

        static BattleScreenSession Session(Component battle) => Field<BattleScreenSession>(battle, "_session");
        UiInputGate Gate => Field<UiInputGate>(_view, "_gate");
        static bool InspectOpen => GameObject.Find("BattleInspectCanvas") != null;

        static string Print(Component battle)
        {
            var session = Session(battle);
            var c = session.Context;
            return string.Join("|", new[]
            {
                "HP " + c.Player.CurrentHP, "Crystal " + c.Player.CurrentCrystal, "Turn " + c.Turn, "State " + c.State,
                "Rng " + c.Random.ConsumedCount, "Ju " + c.Events.NextJuSequence,
                "Hand " + string.Join(",", c.Player.Deck.Hand.Select(card => card.InstanceId.ToString()).ToArray()),
                "Allies " + string.Join(",", c.Allies.Select(a => a.UnitId + "@" + c.Field.PositionOf(a) + ":" + a.RemainingAttacks).ToArray()),
                "Selected " + Field<int>(battle, "_selectedCard"), "Modal " + Field<bool>(battle, "_modal")
            });
        }

        static void ClickTop(Vector2 point, PointerEventData.InputButton button)
        {
            var data = new PointerEventData(EventSystem.current) { position = point, button = button };
            var hits = new System.Collections.Generic.List<RaycastResult>();
            EventSystem.current.RaycastAll(data, hits);
            Assert.IsNotEmpty(hits);
            data.pointerCurrentRaycast = hits[0];
            ExecuteEvents.ExecuteHierarchy(hits[0].gameObject, data, ExecuteEvents.pointerClickHandler);
        }

        static Vector2 Center(Component target) =>
            RectTransformUtility.WorldToScreenPoint(null, ((RectTransform)target.transform).position);

        static int SelectableMonster(Component battle) =>
            Array.FindIndex(Session(battle).Capture().Hand, c => c.Playable && c.Type == CardType.Monster);

        [UnityTest]
        public IEnumerator F01_F02_SpaceAndButtonInSameFrame_EndTurnOnce()
        {
            yield return EnterBattle();
            var battle = Battle();
            var end = Field<Button>(battle, "_endTurn");
            yield return Tap(Key.Space);
            Assert.AreEqual(2, Session(battle).Context.Turn, "Space로 턴 종료");
            end.onClick.Invoke();
            end.onClick.Invoke();
            Assert.AreEqual(2, Session(battle).Context.Turn, "같은 프레임의 버튼은 버린다");
            yield return null;
            yield return null;
            Assert.AreEqual(2, Session(battle).Context.Turn, "버린 입력이 나중에 실행되지 않는다");
            end.onClick.Invoke();
            Assert.AreEqual(3, Session(battle).Context.Turn, "다음 프레임에는 다시 받는다");
        }

        sealed class Probe : IBattleEventSink
        {
            readonly Action _act;
            public Probe(Action act) { _act = act; }
            public void OnJudgmentSettled(JudgmentEventBatch batch) => _act();
        }

        /// <summary>비용을 넉넉히 두고 손패에 소환 카드 두 장을 더한 뒤 화면을 맞춘다. 두 카드의 손패 위치를 돌려준다.</summary>
        static int[] GiveTwoMonsters(Component battle)
        {
            var ctx = Session(battle).Context;
            ctx.Player.CurrentCrystal = 6;
            foreach (int id in new[] { 901, 902 })
                Assert.IsTrue(ctx.Player.Deck.AddToHand(ctx.Cards.Get("RD15_C_NEC_NM01").CreateCard(id)));
            battle.GetType().GetMethod("Refresh", Hidden).Invoke(battle, null);
            var hand = Session(battle).Capture().Hand;
            return new[] { Array.FindIndex(hand, c => c.InstanceId == 901), Array.FindIndex(hand, c => c.InstanceId == 902) };
        }

        static void ClickHand(Component battle, int index) =>
            ClickTop(Center(Field<RectTransform>(battle, "_handRow").GetChild(index)), PointerEventData.InputButton.Left);

        static void ClickSlot(Component battle, SlotPosition position) =>
            ClickTop(Center(Field<RectTransform>(battle, "_allyRow").GetChild((int)position)), PointerEventData.InputButton.Left);

        [UnityTest]
        public IEnumerator F03_InputDuringJudgment_IsDropped_AndNeverRunsLater()
        {
            yield return EnterBattle();
            var battle = Battle();
            int index = GiveTwoMonsters(battle)[0];
            yield return null;
            var end = Field<Button>(battle, "_endTurn").onClick;
            var state = UiInputState.Ready;
            int probes = 0;
            Session(battle).Context.EventSink = new Probe(() =>
            {
                if (probes++ > 0) return;
                state = Gate.State;
                end.Invoke();
                ClickHand(battle, index);
            });
            end.Invoke();
            Assert.Greater(probes, 0, "판정 도중에 입력을 넣어야 의미가 있다");
            Assert.AreEqual(UiInputState.Resolving, state);
            Assert.AreEqual(2, Session(battle).Context.Turn);
            for (int i = 0; i < 3; i++) yield return null;
            Assert.AreEqual(2, Session(battle).Context.Turn, "판정 중 입력은 끝난 뒤에도 실행되지 않는다");
            Assert.AreEqual(-1, Field<int>(battle, "_selectedCard"));
        }

        [UnityTest]
        public IEnumerator F07_SelectionChange_CardStateAllows_TargetStateNeedsCancel()
        {
            yield return EnterBattle();
            var battle = Battle();
            var cards = GiveTwoMonsters(battle);
            yield return null;
            ClickHand(battle, cards[0]);
            yield return null;
            Assert.AreEqual(901, Field<int>(battle, "_selectedCard"));
            ClickHand(battle, cards[1]);
            yield return null;
            Assert.AreEqual(902, Field<int>(battle, "_selectedCard"), "상태 2: 다른 손패로 바꾼다");
            ClickSlot(battle, SlotPosition.Front);
            yield return null;
            var ally = Session(battle).Capture().Allies.Single(a => a.Position == SlotPosition.Front);
            Assert.IsTrue(ally.Occupied);

            ClickSlot(battle, SlotPosition.Front);
            yield return null;
            Assert.AreEqual(UiInputState.TargetSelecting, Gate.State);
            int left = Array.FindIndex(Session(battle).Capture().Hand, c => c.InstanceId == 901);
            ClickHand(battle, left);
            yield return null;
            Assert.AreEqual(-1, Field<int>(battle, "_selectedCard"), "상태 3: 합법 대상 확정만 받는다");
            Assert.AreEqual(ally.UnitId, Field<string>(battle, "_selectedAlly"));
            battle.GetType().GetMethod("DropOn").Invoke(battle, new object[] { SlotPosition.Middle, true, 901, null });
            Assert.IsFalse(Session(battle).Capture().Allies.Single(a => a.Position == SlotPosition.Middle).Occupied, "드래그도 같은 규칙이다");
            Assert.AreEqual(ally.UnitId, Field<string>(battle, "_selectedAlly"));
            yield return Tap(Key.Escape);
            yield return null;
            Assert.IsNull(Field<string>(battle, "_selectedAlly"));
            ClickHand(battle, left);
            yield return null;
            Assert.AreEqual(901, Field<int>(battle, "_selectedCard"), "취소한 뒤에는 고를 수 있다");
        }

        [UnityTest]
        public IEnumerator V01_BattleView_BindsOnce_UnbindsWhenDisabledOrLeft()
        {
            yield return EnterBattle();
            var battle = Battle();
            var model = Session(battle).ReadModel;
            Assert.AreEqual(1, model.ActiveSubscriberCount);
            ((Behaviour)battle).enabled = false;
            Assert.AreEqual(0, model.ActiveSubscriberCount);
            Field<Button>(battle, "_endTurn").onClick.Invoke();
            Assert.AreEqual(1, Session(battle).Context.Turn, "꺼진 화면의 버튼은 전투를 진행하지 않는다");
            ((Behaviour)battle).enabled = true;
            Assert.AreEqual(1, model.ActiveSubscriberCount);
            yield return Tap(Key.Space);
            Assert.AreEqual(2, Session(battle).Context.Turn);
            yield return null; // 턴 종료를 처리한 프레임의 나머지 입력은 버려진다 (RD-02 §5).
            yield return Press("PauseGame");
            yield return Press("PauseToTitle");
            Assert.IsTrue(model.IsClosed);
            Assert.AreEqual(0, model.ActiveSubscriberCount);
        }

        [UnityTest]
        public IEnumerator F07_CardSelected_BlocksSpaceAndEndTurn_EscCancelsWithoutChange()
        {
            yield return EnterBattle();
            var battle = Battle();
            string before = Print(battle);
            int index = SelectableMonster(battle);
            Assert.GreaterOrEqual(index, 0);
            ClickTop(Center(Field<RectTransform>(battle, "_handRow").GetChild(index)), PointerEventData.InputButton.Left);
            yield return null;
            Assert.AreNotEqual(-1, Field<int>(battle, "_selectedCard"));
            StringAssert.Contains("[선택 필요]", Field<TMP_Text>(battle, "_top").text);
            yield return Tap(Key.Space);
            Field<Button>(battle, "_endTurn").onClick.Invoke();
            Assert.AreEqual(1, Session(battle).Context.Turn);
            yield return null;
            yield return Tap(Key.Escape);
            Assert.AreEqual(before, Print(battle), "취소는 상태를 바꾸지 않는다");
            Assert.IsNull(Named("ResumeGame"), "선택 취소 Esc는 일시정지까지 이어지지 않는다");
        }

        [UnityTest]
        public IEnumerator F08_F09_Paused_OpensPilesAndDetails_WithoutChangingBattle()
        {
            yield return EnterBattle();
            var battle = Battle();
            yield return Press("PauseGame");
            string before = Print(battle);

            // D 키
            yield return Tap(Key.D);
            Assert.IsTrue(InspectOpen, "일시정지 중 D로 덱을 본다");
            yield return null;
            // Esc는 조회 창만 닫고 일시정지는 유지한다
            yield return Tap(Key.Escape);
            yield return null;
            Assert.IsFalse(InspectOpen);
            Assert.NotNull(Named("ResumeGame"));

            // 덱·버림·소멸 버튼 (차단막 위로 실제 클릭 위치를 누른다)
            foreach (var label in new[] { "덱", "버림", "소멸" })
            {
                ClickTop(Center(Labeled(label)), PointerEventData.InputButton.Left);
                Assert.IsTrue(InspectOpen, label);
                yield return null;
                ClickTop(Center(Named("CloseInspect")), PointerEventData.InputButton.Left);
                Assert.IsFalse(InspectOpen, label + " 닫기");
                yield return null;
            }

            // 손패·적 상세 (우클릭). 왼쪽 클릭은 선택하지 않는다
            var card = Field<RectTransform>(battle, "_handRow").GetChild(0);
            ClickTop(Center(card), PointerEventData.InputButton.Left);
            Assert.IsFalse(InspectOpen);
            ClickTop(Center(card), PointerEventData.InputButton.Right);
            Assert.IsTrue(InspectOpen, "카드 상세");
            yield return null;
            ClickTop(Center(Named("CloseInspect")), PointerEventData.InputButton.Left);

            // 진행 입력은 모두 막힌다
            yield return Tap(Key.Space);
            yield return null;
            yield return Tap(Key.Digit1);
            yield return null;
            Assert.AreEqual(before, Print(battle), "조회와 막힌 입력은 전투를 바꾸지 않는다");
            Assert.IsTrue(Session(battle).Paused);

            yield return Press("ResumeGame");
            Assert.IsFalse(InspectOpen);
            Assert.AreEqual(before, Print(battle), "일시정지 전후 상태가 같다");
        }

        [UnityTest]
        public IEnumerator F04_F05_F06_LeavingBattle_InvalidatesOldCallbacks_ReentryRunsOnce()
        {
            yield return EnterBattle();
            var oldBattle = Battle();
            var oldSession = Session(oldBattle);
            var oldEnd = Field<Button>(oldBattle, "_endTurn").onClick;
            yield return Press("PauseGame");
            yield return Press("PauseToTitle");
            Assert.IsTrue(oldSession.IsClosed);
            oldEnd.Invoke();
            Assert.AreEqual(1, oldSession.Context.Turn, "떠난 전투는 진행되지 않는다");

            yield return Press("NewGame");
            yield return EnterBattle();
            var battle = Battle();
            Assert.AreNotSame(oldSession, Session(battle));
            oldEnd.Invoke();
            Assert.AreEqual(1, Session(battle).Context.Turn, "이전 화면의 콜백이 새 전투를 진행하지 않는다");
            yield return Tap(Key.Space);
            Assert.AreEqual(2, Session(battle).Context.Turn, "다시 들어온 뒤 입력 한 번은 한 번만 실행된다");
            Assert.AreEqual(1, oldSession.Context.Turn);
        }

        [UnityTest]
        public IEnumerator F10_F11_AutoAttackFlag_BlocksInput_StopButtonRequestsOnce()
        {
            yield return EnterBattle();
            var battle = Battle();
            Assert.IsNull(Named("StopAutoAttack"));
            Assert.IsTrue(Gate.BeginAutoAttack(Gate.Owner));
            yield return null;
            string before = Print(battle);
            StringAssert.Contains("[처리 중]", Field<TMP_Text>(battle, "_top").text);
            yield return Tap(Key.Space);
            yield return null;
            Assert.AreEqual(before, Print(battle));
            Named("StopAutoAttack").onClick.Invoke();
            Assert.IsTrue(Gate.AutoAttackStopRequested);
            Assert.AreEqual(before, Print(battle), "중지 요청은 전투 상태를 바꾸지 않는다");
            Gate.EndAutoAttack(Gate.Owner);
            yield return null;
            Assert.IsNull(Named("StopAutoAttack"));
            yield return Tap(Key.Space);
            Assert.AreEqual(2, Session(battle).Context.Turn);
        }

        [UnityTest]
        public IEnumerator F12_Presentation_LocksUntilSync()
        {
            yield return EnterBattle();
            var battle = Battle();
            long play = Gate.BeginPresentation(Gate.Owner);
            yield return Tap(Key.Space);
            yield return null;
            Assert.AreEqual(1, Session(battle).Context.Turn);
            Assert.IsTrue(Gate.EndPresentation(play, null));
            yield return Tap(Key.Space);
            Assert.AreEqual(2, Session(battle).Context.Turn);
        }

        [UnityTest]
        public IEnumerator F13_SaveError_BlocksMap_RetryRunsOnceAndReopens()
        {
            int tries = 0;
            Action failing = () => { if (++tries < 3) throw new InvalidOperationException("시험용 저장 실패"); };
            _view.GetType().GetMethod("Attempt", Hidden).Invoke(_view, new object[] { failing });
            Assert.AreEqual(UiInputState.SaveFailed, Gate.State);
            Node("F1-N1").onClick.Invoke();
            yield return null;
            Assert.IsNull(Battle(), "오류 창이 떠 있으면 진행하지 않는다");

            var retry = Labeled("다시 시도");
            retry.onClick.Invoke();
            retry.onClick.Invoke();
            Assert.AreEqual(2, tries, "한 프레임에 재시도는 한 번");
            Assert.AreEqual(UiInputState.SaveFailed, Gate.State, "재시도가 실패하면 잠금 유지");
            yield return null;
            retry.onClick.Invoke();
            Assert.AreEqual(3, tries);
            Assert.AreEqual(UiInputState.Ready, Gate.State);
            yield return null;
            yield return EnterBattle();
        }
    }
}
