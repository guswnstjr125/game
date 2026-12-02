using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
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
        static GameDataLoadResult TestCatalog()
        {
            string dir = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "..", "DesignData"));
            var sheets = System.IO.Directory.GetFiles(dir, "*.json").ToDictionary(f => System.IO.Path.GetFileNameWithoutExtension(f), f => System.IO.File.ReadAllText(f));
            return GameDataLoader.Load(GameData.FromJson(sheets));
        }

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

        static string TextOf(Button b) => b.GetComponentInChildren<Text>().text;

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
            return string.Join("\n", go.GetComponentsInChildren<Text>().Select(t => t.text));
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

        SaveFileStore Store => new SaveFileStore(_saveDirectory, TestCatalog());

        RunState SaveAt(int floor, int stageIndex, Action<RunState> setup = null)
        {
            var run = ClassSelectionFlow.StartNewRun("PM-SHOP", 11, "NEC", MetaSaveDTO.New());
            run.Floor = floor;
            run.StageIndex = stageIndex;
            setup?.Invoke(run);
            Assert.IsTrue(Store.SaveRun(RunSave.Capture(run, RunSavePhase.Map)));
            return run;
        }

        static RunState Saved(SaveFileStore store) => RunSave.Restore(store.LoadRun(), TestCatalog());

        IEnumerator ContinueRun()
        {
            yield return OpenTitle();
            yield return PressNamed("ContinueGame");
        }

        [UnityTest]
        public IEnumerator Shop_NodeOpensScreen_BuyRefreshRemoveAndLeaveAreSaved()
        {
            SaveAt(3, 5, r => r.Gold = 500);
            yield return ContinueRun();
            Assert.AreEqual("F3-N6", Map.Run.CurrentNodeId);
            yield return Press(b => TextOf(b).StartsWith("F3-N6"), "상점 노드");

            // 노드에 들어가면 즉시 지나가지 않고 상점 화면이 열린다.
            Assert.IsTrue(Active("ShopCanvas"));
            Assert.AreEqual("F3-N6", Map.Run.CurrentNodeId);
            var open = Saved(Store);
            Assert.IsNotNull(open.Shop);
            Assert.AreEqual(7, open.Shop.StockIds.Count);
            for (int slot = 0; slot < 7; slot++) Assert.NotNull(Named("Buy" + slot), "Buy" + slot);
            StringAssert.Contains("골드 500", TextIn("Header"));
            StringAssert.Contains("남은 제거: 2회", TextIn("Header"));
            StringAssert.Contains("구매 (", TextOf(Named("Buy0")));
            StringAssert.Contains("무료", TextOf(Named("Refresh")));

            // 구매
            var offer = ShopFlow.Offers(open, Loaded()).First(o => o.Slot == 0);
            yield return PressNamed("Buy0");
            var bought = Saved(Store);
            Assert.AreEqual(500 - offer.Price, bought.Gold);
            CollectionAssert.Contains(bought.Shop.PurchasedSlots, 0);
            Assert.AreEqual(11, bought.Deck.Count);
            Assert.AreEqual("판매 완료", TextOf(Named("Buy0")));
            Assert.IsFalse(Named("Buy0").interactable);

            // 새로고침 (첫 1회 무료)
            string soldCard = bought.Shop.StockIds[0];
            yield return PressNamed("Refresh");
            var refreshed = Saved(Store);
            Assert.AreEqual(bought.Gold, refreshed.Gold);
            Assert.AreEqual(1, refreshed.Shop.RefreshCount);
            Assert.AreEqual(soldCard, refreshed.Shop.StockIds[0]);
            StringAssert.Contains("15 골드", TextOf(Named("Refresh")));

            // 카드 제거: 공용 카드 선택 창에서 1장을 골라 확인
            yield return PressNamed("RemoveCard");
            Assert.IsTrue(Active("CardPickCanvas"));
            Assert.IsFalse(Named("PickConfirm").interactable);
            int target = refreshed.Deck[0].InstanceId;
            yield return PressNamed("Card" + target);
            yield return PressNamed("PickConfirm");
            var removed = Saved(Store);
            Assert.AreEqual(refreshed.Deck.Count - 1, removed.Deck.Count);
            Assert.AreEqual(refreshed.Gold - 80, removed.Gold);
            Assert.AreEqual(1, removed.ShopRemovalsUsed);
            Assert.IsFalse(Active("CardPickCanvas"));
            StringAssert.Contains("남은 제거: 1회", TextIn("Header"));

            // 떠나기
            yield return PressNamed("LeaveShop");
            var left = Saved(Store);
            Assert.IsNull(left.Shop);
            Assert.AreEqual("F3-N7", left.CurrentNodeId);
            Assert.IsFalse(Active("ShopCanvas"));
            Assert.IsTrue(Active("MapCanvas"));
            Assert.AreEqual("F3-N7", Map.Run.CurrentNodeId);
        }

        [UnityTest]
        public IEnumerator Shop_ReopenAfterRestart_KeepsStockAndSoldState()
        {
            SaveAt(3, 5, r => r.Gold = 500);
            yield return ContinueRun();
            yield return Press(b => TextOf(b).StartsWith("F3-N6"), "상점 노드");
            var stock = Saved(Store).Shop.StockIds.ToArray();
            yield return PressNamed("Buy5"); // 유물
            Assert.AreEqual("판매 완료", TextOf(Named("Buy5")));
            var afterBuy = Saved(Store);
            Assert.AreEqual(1, afterBuy.Relics.Count(r => r == stock[5]));

            // 앱을 껐다 켜는 것과 같다: 화면을 모두 지우고 이어하기
            CloseAll();
            yield return ContinueRun();
            Assert.IsTrue(Active("ShopCanvas"), "저장된 상점을 바로 다시 연다");
            Assert.AreEqual("판매 완료", TextOf(Named("Buy5")));
            Assert.AreEqual(afterBuy.Gold, Map.Run.Gold);
            CollectionAssert.AreEqual(stock, Saved(Store).Shop.StockIds);
            Assert.AreEqual(1, Saved(Store).Relics.Count(r => r == stock[5]), "유물이 두 번 지급되지 않는다");

            // 구매할 수 없는 칸은 비활성이고 이유가 보인다.
            yield return PressNamed("LeaveShop");
            Assert.IsNull(Saved(Store).Shop);
        }

        [UnityTest]
        public IEnumerator Shop_WithoutGold_DisablesBuyAndShowsReason()
        {
            SaveAt(3, 5, r => { r.Gold = 5; r.Consumables.AddRange(new[] { "CON_HP_SMALL", "CON_HP_SMALL", "CON_HP_SMALL" }); });
            yield return ContinueRun();
            yield return Press(b => TextOf(b).StartsWith("F3-N6"), "상점 노드");
            for (int slot = 0; slot < 7; slot++) Assert.IsFalse(Named("Buy" + slot).interactable, "Buy" + slot);
            StringAssert.Contains("골드가 부족합니다.", TextIn("ShopCanvas"));
            Assert.IsFalse(Named("RemoveCard").interactable);
            StringAssert.Contains("소모품 3/3", TextIn("Header"));
            Assert.AreEqual(5, Saved(Store).Gold);
        }

        [UnityTest]
        public IEnumerator Shop_FullConsumableSlots_DisablesConsumableBuyWithReason()
        {
            SaveAt(3, 5, r => { r.Gold = 500; r.Consumables.AddRange(new[] { "CON_HP_SMALL", "CON_HP_SMALL", "CON_PURIFY" }); });
            yield return ContinueRun();
            yield return Press(b => TextOf(b).StartsWith("F3-N6"), "상점 노드");
            Assert.IsFalse(Named("Buy6").interactable);
            Assert.IsTrue(Named("Buy0").interactable);
            StringAssert.Contains("소모품 칸이 가득 찼습니다", TextIn("Reason6"));
        }

        static GameDataLoadResult Loaded() => GameDataLoader.Load(LoadData());

        static GameData LoadData()
        {
            string dir = System.IO.Path.GetFullPath(System.IO.Path.Combine(Application.dataPath, "..", "DesignData"));
            var texts = System.IO.Directory.GetFiles(dir, "*.json").ToDictionary(
                f => System.IO.Path.GetFileNameWithoutExtension(f), f => System.IO.File.ReadAllText(f));
            return GameData.FromJson(texts);
        }

        static RunState SanctuaryRunState()
        {
            for (long seed = 1; seed < 400; seed++)
            {
                var run = ClassSelectionFlow.StartNewRun("PM-SHRINE", seed, "NEC", MetaSaveDTO.New());
                run.Floor = 3;
                run.StageIndex = 2;
                if (RunMap.KindOf(run) == NodeKind.Sanctuary) return run;
            }
            throw new InvalidOperationException("성소 시드를 찾지 못했습니다");
        }

        [UnityTest]
        public IEnumerator Sanctuary_NodeShowsEffectAndGrantsFreeFusionOnlyAfterAccept()
        {
            var run = SanctuaryRunState();
            Assert.IsTrue(Store.SaveRun(RunSave.Capture(run, RunSavePhase.Map)));
            yield return ContinueRun();
            Assert.AreEqual("F3-N3", Map.Run.CurrentNodeId);
            yield return Press(b => TextOf(b).StartsWith("F3-N3"), "성소 노드");

            // 자동으로 지나가지 않는다: 위치와 저장은 그대로이고 선택지가 보인다.
            Assert.IsTrue(Active("ShrineRoot"));
            string body = TextIn("Shrine");
            StringAssert.Contains("충전 없이 융합", body);
            StringAssert.Contains("무료 융합 1회", body);
            StringAssert.Contains("Crystal 비용은 그대로", body);
            Assert.AreEqual("F3-N3", Saved(Store).CurrentNodeId);
            Assert.IsFalse(Saved(Store).FreeFusionPending);

            // 나중에: 받지 않고 닫는다.
            yield return PressNamed("CloseShrine");
            Assert.IsFalse(Active("ShrineRoot"));
            Assert.AreEqual("F3-N3", Saved(Store).CurrentNodeId);
            Assert.IsFalse(Saved(Store).FreeFusionPending);

            // 나중에로 닫은 상태에서 앱을 다시 열어도 노드는 미완료라 재진입할 수 있다.
            CloseAll();
            yield return ContinueRun();
            Assert.AreEqual("F3-N3", Map.Run.CurrentNodeId);
            Assert.IsFalse(Map.Run.FreeFusionPending);
            yield return Press(b => TextOf(b).StartsWith("F3-N3"), "성소 노드 재진입");

            yield return PressNamed("AcceptShrine");
            var after = Saved(Store);
            Assert.IsTrue(after.FreeFusionPending);
            Assert.IsTrue(after.FreeFusionUsed);
            Assert.AreEqual("F3-N4", after.CurrentNodeId);
            Assert.IsFalse(Active("ShrineRoot"));
            Assert.IsTrue(Map.Capture().FreeFusionPending);
            StringAssert.Contains("무료 융합 1회", TextIn("MapRoot"));

            // 이어하기 뒤에도 유지된다.
            CloseAll();
            yield return ContinueRun();
            Assert.IsTrue(Map.Run.FreeFusionPending);
            Assert.AreEqual("F3-N4", Map.Run.CurrentNodeId);
        }

        [UnityTest]
        public IEnumerator Consumables_MapShowsSlotsLimitAndUsesHealAndPurifyWithSave()
        {
            SaveAt(1, 0, r =>
            {
                r.CurrentHp = 40;
                r.Relics.Add("REL_ABYSS_HEART");
                r.Consumables.AddRange(new[] { "CON_HP_SMALL", "CON_PURIFY" });
                r.AddCard("CUR_001");
                r.AddCard("CUR_004");
            });
            yield return ContinueRun();
            StringAssert.Contains("소모품 2/3", TextIn("Consumables"));
            StringAssert.Contains("심연의 심장", TextIn("MapRoot"));
            StringAssert.DoesNotContain("REL_ABYSS_HEART", TextIn("MapRoot"));
            var useRect = (RectTransform)Named("UseConsumable").transform;
            var bar = (RectTransform)useRect.parent;
            var lastSlot = (RectTransform)Named("ConsumableSlot2").transform;
            var infoRect = (RectTransform)bar.Find("ConsumableInfo");
            Assert.Less(lastSlot.anchoredPosition.x + lastSlot.rect.xMax, useRect.anchoredPosition.x + useRect.rect.xMin);
            Assert.Less(useRect.anchoredPosition.x + useRect.rect.xMax, infoRect.anchoredPosition.x + infoRect.rect.xMin);
            Assert.Less(infoRect.anchoredPosition.x + infoRect.rect.xMax, bar.rect.xMax);
            Assert.IsTrue(Named("ConsumableSlot0").interactable);
            Assert.IsTrue(Named("ConsumableSlot1").interactable);
            Assert.IsFalse(Named("ConsumableSlot2").interactable);
            StringAssert.Contains("빈 칸", TextOf(Named("ConsumableSlot2")));
            StringAssert.Contains("맵에서만", TextIn("ConsumableInfo"));
            Assert.IsFalse(Named("UseConsumable").interactable);

            yield return PressNamed("ConsumableSlot0");
            StringAssert.Contains("사용 가능", TextIn("ConsumableInfo"));
            StringAssert.Contains("15", TextIn("ConsumableInfo"));
            yield return PressNamed("UseConsumable");
            var healed = Saved(Store);
            Assert.AreEqual(55, healed.CurrentHp);
            CollectionAssert.AreEqual(new[] { "CON_PURIFY" }, healed.Consumables);
            StringAssert.Contains("소모품 1/3", TextIn("Consumables"));
            StringAssert.Contains("HP 55/", TextIn("MapRoot"));

            // 정화의 물: 카드 선택 창에서 제거할 수 있는 저주만 고를 수 있다.
            yield return PressNamed("ConsumableSlot0");
            yield return PressNamed("UseConsumable");
            Assert.IsTrue(Active("CardPickCanvas"));
            int curse = healed.Deck.Single(c => c.CardId == "CUR_001").InstanceId;
            int stuck = healed.Deck.Single(c => c.CardId == "CUR_004").InstanceId;
            int normal = healed.Deck.First(c => c.CardId != "CUR_001" && c.CardId != "CUR_004").InstanceId;
            Assert.IsFalse(Named("Card" + stuck).interactable);
            Assert.IsFalse(Named("Card" + normal).interactable);
            Assert.IsTrue(Named("Card" + curse).interactable);
            yield return PressNamed("Card" + curse);
            yield return PressNamed("PickConfirm");

            var purified = Saved(Store);
            Assert.IsEmpty(purified.Consumables);
            Assert.AreEqual(healed.Deck.Count - 1, purified.Deck.Count);
            Assert.IsFalse(purified.Deck.Any(c => c.CardId == "CUR_001"));
            Assert.IsFalse(Active("CardPickCanvas"));
            StringAssert.Contains("소모품 0/3", TextIn("Consumables"));

            CloseAll();
            yield return ContinueRun();
            Assert.AreEqual(55, Map.Run.CurrentHp);
            Assert.IsEmpty(Map.Run.Consumables);
            Assert.AreEqual(purified.Deck.Count, Map.Run.Deck.Count);
        }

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
            StringAssert.Contains("네크로맨서", TextIn("MetaGrowthRoot"));
            StringAssert.Contains("정령 클래스", TextIn("MetaGrowthRoot"));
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
            StringAssert.Contains("정령 클래스", TextIn("MetaGrowthRoot"));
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
        public IEnumerator Consumables_PurifyWithoutCurse_ShowsWhyItCannotBeUsed()
        {
            SaveAt(1, 0, r => r.Consumables.AddRange(new[] { "CON_PURIFY", "CON_HP_SMALL", "CON_HP_SMALL" }));
            yield return ContinueRun();
            StringAssert.Contains("소모품 3/3", TextIn("Consumables"));
            yield return PressNamed("ConsumableSlot0");
            StringAssert.Contains("저주 카드가 없습니다", TextIn("ConsumableInfo"));
            Assert.IsFalse(Named("UseConsumable").interactable);
            Assert.AreEqual(3, Saved(Store).Consumables.Count);
        }

        [UnityTest]
        public IEnumerator TwoFloorMode_KeepsEighteenNodesAndStartsWithoutShopOrShrine()
        {
            yield return OpenTitle();
            yield return PressNamed("NewGame");
            Assert.AreEqual(RunMode.TwoFloors, Map.Run.Mode);
            Assert.AreEqual(18, Buttons.Count(b => TextOf(b).StartsWith("F") && TextOf(b).Contains("-N")));
            Assert.IsFalse(Map.Capture().Nodes.Any(n => n.Kind == NodeKind.Shop || n.Kind == NodeKind.Sanctuary));
            StringAssert.Contains("소모품 0/3", TextIn("Consumables"));
            Assert.IsFalse(Active("ShopCanvas"));
            Assert.IsFalse(Active("ShrineRoot"));
        }
    }
}
