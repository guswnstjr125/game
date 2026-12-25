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
    /// <summary>공식 인카운터 하나를 전투 화면으로 바로 연다. 클릭은 모두 실제 화면 자리에 레이캐스트로 넣는다.</summary>
    [NoLegacyCalls]
    public abstract class OfficialBattlePlayModeBase
    {
        protected const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
        static readonly Type ViewType = Type.GetType("DarkLegion.UI.BattleScreenView, Assembly-CSharp");
        static OfficialProductCatalog _catalog;
        static GameData _data;

        protected GameObject _root;
        protected Component _view;
        protected BattleScreenSession Session;
        protected Keyboard _keyboard;
        bool _addedKeyboard;
        InputSettings.EditorInputBehaviorInPlayMode _editorInput;
        InputSettings.BackgroundBehavior _background;

        protected static OfficialProductCatalog Catalog => _catalog;
        protected BattleContext Ctx => Session.Context;
        protected BattleScreenSnapshot Snap => Session.Capture();

        [SetUp]
        public void PrepareInput()
        {
            _editorInput = InputSystem.settings.editorInputBehaviorInPlayMode;
            _background = InputSystem.settings.backgroundBehavior;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            _addedKeyboard = Keyboard.current == null;
            _keyboard = Keyboard.current ?? InputSystem.AddDevice<Keyboard>();
            _data ??= (GameData)ViewType.GetMethod("LoadData", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, null);
            _catalog ??= (OfficialProductCatalog)Type.GetType("DarkLegion.Data.OfficialCatalogRuntimeLoader, DarkLegion.Data")
                .GetMethod("LoadRequired").Invoke(null, new object[] { null });
        }

        [TearDown]
        public void TearDown()
        {
            CloseBattle();
            if (_addedKeyboard) InputSystem.RemoveDevice(_keyboard);
            InputSystem.settings.editorInputBehaviorInPlayMode = _editorInput;
            InputSystem.settings.backgroundBehavior = _background;
        }

        protected void CloseBattle()
        {
            foreach (var name in new[] { "BattleCanvas", "BattleInspectCanvas", "EventSystem" })
            {
                var go = GameObject.Find(name);
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
            }
            if (_root != null) UnityEngine.Object.DestroyImmediate(_root);
        }

        protected IEnumerator Open(string encounterId, string classId = "NEC", int seed = 100)
        {
            CloseBattle();
            var meta = MetaSaveDTO.New();
            foreach (var id in new[] { "NEC", "ELE", "BEA", "HOL" }) if (!meta.UnlockedClasses.Contains(id)) meta.UnlockedClasses.Add(id);
            var start = _catalog.TryStartOfficialRun("PLAY-" + Guid.NewGuid().ToString("N"), 4401, classId, RunStartProfile.FromMeta(meta));
            Assert.IsTrue(start.Started, classId);
            Session = BattleScreenSession.Open(start.Run, RunBattle.StartOfficial(start.Run, _catalog, encounterId, seed));
            _root = new GameObject("BattleScreen");
            _view = _root.AddComponent(ViewType);
            ViewType.GetMethod("Attach", Hidden).Invoke(_view, new object[] { Session, _data, null });
            yield return null;
            yield return null;
        }

        /// <summary>카드 한 장을 손패에 더하고 비용을 넉넉히 둔다.</summary>
        protected RuntimeCard Give(string cardId, int id = 9001, int crystal = 9)
        {
            Ctx.Player.CurrentCrystal = crystal;
            var card = Ctx.Cards.Get(cardId).CreateCard(id, false);
            Assert.IsTrue(Ctx.Player.Deck.AddToHand(card), cardId);
            Redraw();
            return card;
        }

        protected void Redraw() => ViewType.GetMethod("Refresh", Hidden).Invoke(_view, null);

        protected T Field<T>(string name) => (T)ViewType.GetField(name, Hidden).GetValue(_view);

        protected static RectTransform Rect(string name)
        {
            var found = UnityEngine.Object.FindObjectsByType<RectTransform>(FindObjectsSortMode.None).FirstOrDefault(r => r.name == name);
            Assert.NotNull(found, name + " 없음");
            return found;
        }

        protected static bool Exists(string name) =>
            UnityEngine.Object.FindObjectsByType<RectTransform>(FindObjectsSortMode.None).Any(r => r.name == name);

        protected static string TextOf(string name) =>
            string.Join("\n", Rect(name).GetComponentsInChildren<TMP_Text>().Select(t => t.text).Where(t => t != ""));

        /// <summary>자리 안의 한 점 (0~1). 기본은 가운데.</summary>
        protected static Vector2 At(RectTransform rect, float x = 0.5f, float y = 0.5f)
        {
            var corners = new Vector3[4];
            rect.GetWorldCorners(corners);
            return new Vector2(Mathf.LerpUnclamped(corners[0].x, corners[2].x, x), Mathf.LerpUnclamped(corners[0].y, corners[2].y, y));
        }

        /// <summary>그 점에서 맨 위에 있는 클릭 받는 물건.</summary>
        protected static GameObject Hit(Vector2 at)
        {
            var data = new PointerEventData(EventSystem.current) { position = at };
            var hits = new System.Collections.Generic.List<RaycastResult>();
            EventSystem.current.RaycastAll(data, hits);
            return hits.Count == 0 ? null : ExecuteEvents.GetEventHandler<IPointerClickHandler>(hits[0].gameObject);
        }

        protected IEnumerator Click(string name, PointerEventData.InputButton button = PointerEventData.InputButton.Left)
        {
            var at = At(Rect(name));
            var target = Hit(at);
            Assert.NotNull(target, name + " 자리에서 클릭을 받지 않는다");
            ExecuteEvents.Execute(target, new PointerEventData(EventSystem.current) { button = button, position = at }, ExecuteEvents.pointerClickHandler);
            yield return null;
            yield return null;
        }

        protected IEnumerator Tap(Key key)
        {
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(key));
            yield return null;
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
            yield return null;
        }

        protected static void AssertTextFits()
        {
            foreach (var text in UnityEngine.Object.FindObjectsByType<TMP_Text>(FindObjectsSortMode.None))
            {
                StringAssert.DoesNotContain("[MISSING", text.text, text.name);
                Assert.GreaterOrEqual(text.fontSize, 20.9f, text.name + " 글자 크기");
                text.ForceMeshUpdate();
                Assert.IsFalse(text.isTextOverflowing, text.transform.parent.name + "/" + text.name + " 넘침: " + text.text);
            }
        }
    }
}
