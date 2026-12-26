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

        SaveFileStore Store => new SaveFileStore(_saveDirectory);

        [UnityTest]
        public IEnumerator MetaGrowth_TitleShowsUnlocksAndAchievements_PurchasePersistsAcrossViewReopen()
        {
            var meta = MetaSaveDTO.New();
            meta.MetaSoul = 80;
            meta.Stats.TotalSacrifice = 32;
            meta.Stats.TotalFusion = 12;
            Assert.IsTrue(Store.SaveMeta(meta));

            yield return OpenTitle();
            yield return PressNamed("OpenMetaGrowth");
            Assert.IsTrue(Active("MetaGrowthRoot"));
            StringAssert.Contains("타락의 영혼  80", TextIn("MetaGrowthRoot"));
            StringAssert.Contains("사령술사", TextIn("MetaGrowthRoot"));
            StringAssert.Contains("원소술사 클래스", TextIn("MetaGrowthRoot"));
            StringAssert.Contains("1층 클리어 3회 0/3", TextIn("MetaGrowthRoot"));
            Assert.IsTrue(Named("MetaBuy_UNL_CLASS_ELE").interactable);
            Assert.IsFalse(Named("MetaBuy_UNL_CLASS_BEA").interactable);
            Canvas.ForceUpdateCanvases();
            var legendary = (RectTransform)GameObject.Find("MetaUnlock_UNL_CARD_LEG").transform;
            var panel = (RectTransform)legendary.parent.parent;
            var back = (RectTransform)Named("MetaBack").transform;
            var corners = new Vector3[4];
            legendary.GetWorldCorners(corners);
            float legendaryBottom = panel.InverseTransformPoint(corners[0]).y;
            back.GetWorldCorners(corners);
            float backTop = panel.InverseTransformPoint(corners[1]).y;
            Assert.Greater(legendaryBottom, panel.rect.yMin, "전설 카드 풀 전체가 패널 안에 표시되어야 합니다.");
            Assert.Greater(legendaryBottom, backTop, "전설 카드 풀과 뒤로가기 영역은 분리되어야 합니다.");

            yield return PressNamed("MetaBuy_UNL_CLASS_ELE");
            Assert.IsTrue(Active("MetaConfirmRoot"));
            StringAssert.Contains("영혼 80", TextIn("MetaConfirmRoot"));
            yield return PressNamed("ConfirmMetaPurchase");
            Assert.AreEqual(0, Store.LoadMeta().MetaSoul);
            Assert.IsTrue(MetaProgression.IsClassUnlocked(Store.LoadMeta(), "ELE"));
            StringAssert.Contains("언락됨", TextIn("MetaGrowthRoot"));

            yield return PressNamed("MetaAchievementTab");
            StringAssert.Contains("누적 희생 50회", TextIn("MetaGrowthRoot"));
            StringAssert.Contains("32/50", TextIn("MetaGrowthRoot"));
            StringAssert.Contains("누적 융합 30회", TextIn("MetaGrowthRoot"));
            StringAssert.Contains("12/30", TextIn("MetaGrowthRoot"));
            Assert.NotNull(GameObject.Find("MetaAchievement_ACH_ALL_CLASS_WIN"));

            CloseAll();
            yield return OpenTitle();
            yield return PressNamed("OpenMetaGrowth");
            StringAssert.Contains("타락의 영혼  0", TextIn("MetaGrowthRoot"));
            StringAssert.Contains("원소술사 클래스", TextIn("MetaGrowthRoot"));
            Assert.IsNull(Named("MetaBuy_UNL_CLASS_ELE"));
        }

        [UnityTest]
        public IEnumerator RunSettlement_ShowsMetaPayoutNewAchievementAndSavedProgress()
        {
            var run = ClassSelectionFlow.StartNewRun("PM-META-SETTLE", 11, "NEC", MetaSaveDTO.New());
            run.MetaProgress.ClearedFloors.Add(1);
            run.Outcome = RunOutcome.Defeat;
            var settlement = Store.CreateSettlement(run);
            Assert.AreEqual(70, settlement.MetaSoul, "F1 보상 40 + 첫 1층 클리어 업적 30");
            Assert.IsTrue(Store.SaveRun(RunSave.CaptureSettlement(run, settlement)));

            yield return OpenTitle();
            yield return PressNamed("ContinueGame");
            string result = TextIn("ResultRoot");
            StringAssert.Contains("획득 메타 재화: 영혼 +70 · 인장 +0", result);
            StringAssert.Contains("현재 보유: 영혼 70 · 인장 0", result);
            Assert.AreEqual(1, result.Split(new[] { "영혼 +70" }, StringSplitOptions.None).Length - 1);
            Assert.AreEqual(1, result.Split(new[] { "인장 +0" }, StringSplitOptions.None).Length - 1);
            StringAssert.Contains("새 업적: 1층 클리어", TextIn("ResultRoot"));
            StringAssert.Contains("업적 달성 1/12", TextIn("ResultRoot"));
            StringAssert.Contains("층 클리어 F1 1/1", TextIn("ResultRoot"));
            Assert.AreEqual(70, Store.LoadMeta().MetaSoul);
        }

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
