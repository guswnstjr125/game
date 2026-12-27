using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using DarkLegion.Core;

namespace DarkLegion.Tests.PlayMode
{
    /// <summary>
    /// 2차 MVP UI 연결 2단계: 상점 화면, 융합 성소 화면, 맵 소모품 칸. 저장 경로는 임시 폴더로 격리한다 (실제 저장 슬롯 미사용).
    /// 규칙은 Core(ShopFlow·SanctuaryFlow·ConsumableFlow)가 이미 검증한다. 여기서는 화면 연결과 저장·이어하기를 본다.
    /// </summary>
    public sealed class ShopShrineConsumablePlayModeTests
    {
        GameObject _root;
        Component _view;
        string _saveDirectory;

        [SetUp]
        public void SetUp()
        {
            _saveDirectory = System.IO.Path.Combine(Application.temporaryCachePath, Guid.NewGuid().ToString("N"));
        }

        [TearDown]
        public void TearDown()
        {
            CloseAll();
            if (System.IO.Directory.Exists(_saveDirectory)) System.IO.Directory.Delete(_saveDirectory, true);
        }

        void CloseAll()
        {
            foreach (var name in new[] { "BattleScreen", "EventScreen", "RestScreen", "ShopScreen", "CardPick", "MapCanvas", "BattleCanvas",
                "EventCanvas", "RestCanvas", "ShopCanvas", "CardPickCanvas", "EventSystem" })
            {
                var go = GameObject.Find(name);
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
            }
            if (_root != null) UnityEngine.Object.DestroyImmediate(_root);
            _root = null;
        }

        IEnumerator OpenTitle()
        {
            var type = Type.GetType("DarkLegion.UI.RunMapView, Assembly-CSharp");
            Assert.NotNull(type);
            _root = new GameObject("RunMap");
            _view = _root.AddComponent(type);
            type.GetProperty("SaveDirectory").SetValue(_view, _saveDirectory);
            yield return null;
            yield return null;
        }

        RunMapSession Map => (RunMapSession)_view.GetType().GetField("_map", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(_view);

        static Button[] Buttons => UnityEngine.Object.FindObjectsByType<Button>(FindObjectsSortMode.None);

        static string TextOf(Button b) => b.GetComponentInChildren<TMP_Text>().text;

        static Button Named(string name) => Buttons.FirstOrDefault(b => b.name == name);

        static bool Active(string name)
        {
            var go = GameObject.Find(name);
            return go != null && go.activeInHierarchy;
        }

        static string TextIn(string objectName)
        {
            var go = GameObject.Find(objectName);
            Assert.NotNull(go, objectName);
            return string.Join("\n", go.GetComponentsInChildren<TMP_Text>().Select(t => t.text));
        }

        IEnumerator Press(Func<Button, bool> match, string what)
        {
            var button = Buttons.FirstOrDefault(match);
            Assert.NotNull(button, what + " 버튼이 없습니다");
            Assert.IsTrue(button.interactable, what + " 버튼이 비활성입니다");
            button.onClick.Invoke();
            yield return null;
            yield return null;
        }

        IEnumerator PressNamed(string name) => Press(b => b.name == name, name);

        [UnityTest]
        public IEnumerator TwoFloorMode_KeepsEighteenNodesAndStartsWithoutShopOrShrine()
        {
            yield return OpenTitle();
            yield return PressNamed("NewGame");
            Assert.AreEqual(RunMode.TwoFloors, Map.Run.Mode);
            Assert.AreEqual(18, Buttons.Count(b => TextOf(b).StartsWith("F") && TextOf(b).Contains("-N")));
            Assert.IsFalse(Map.Capture().Nodes.Any(n => n.Kind == NodeKind.Shop || n.Kind == NodeKind.Sanctuary));
            Assert.IsFalse(Active("ShopCanvas"));
            Assert.IsFalse(Active("ShrineRoot"));
        }
    }
}
