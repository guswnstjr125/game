using System;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// 2차 MVP 상점·성소·소모품 화면의 읽기 전용 스냅샷 (`37` §2.8·§2.10·§2.11, D-62).
    /// 규칙은 Core(ShopFlow·SanctuaryFlow·ConsumableFlow)가 이미 가지고 있고, 여기서는 화면이 보일 값과 저장 왕복만 본다.
    /// 저장은 임시 폴더로 격리한다 (실제 저장 슬롯을 건드리지 않는다).
    /// </summary>
    public sealed class ShopConsumableScreenTests
    {
        string _dir;
        SaveFileStore _store;

        static GameDataLoadResult Data => StageOneBattleSim.Loaded();

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "dl-shop-" + Guid.NewGuid().ToString("N"));
            _store = new SaveFileStore(_dir, StageOneBattleSim.Loaded());
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        void AssertSaveSucceeded(bool result)
        {
            if (result) return;
#if CHECKPOINT_DIAGNOSTICS
            var diagnostic = _store.LastCheckpointDiagnostic;
            if (diagnostic != null)
                Assert.Fail($"저장 실패: code={diagnostic.Code}, stage={diagnostic.Stage}, exception={diagnostic.ExceptionType ?? "none"}");
#endif
            Assert.Fail("저장 실패: diagnostic unavailable");
        }

        [Test]
        public void SaveAssertion_IncludesDiagnosticOrUnavailableMessage()
        {
            var unavailable = Assert.Throws<AssertionException>(() => AssertSaveSucceeded(false));
            StringAssert.Contains("diagnostic unavailable", unavailable.Message);
            var invalid = RunSave.Capture(ShopRun(), RunSavePhase.Map);
            invalid.SaveVersion = -1;
            bool result = _store.EnterShopAndPersist(invalid, Data);
            var failure = Assert.Throws<AssertionException>(() => AssertSaveSucceeded(result));
#if CHECKPOINT_DIAGNOSTICS
            StringAssert.Contains("code=RESTORE_FAILED", failure.Message);
            StringAssert.Contains("stage=Restore", failure.Message);
            StringAssert.Contains("exception=InvalidOperationException", failure.Message);
#else
            StringAssert.Contains("diagnostic unavailable", failure.Message);
#endif
        }

        static RunState ShopRun(int gold = 500)
        {
            var run = RunFlow.NewRun("RUN-SHOP-UI", 7, "NEC", 80, StageOneBattleSim.NecStartDeck, Array.Empty<string>(), mode: RunMode.FiveFloors);
            run.Floor = 3;
            run.StageIndex = 5; // 노드 6 = 상점
            run.Gold = gold;
            return run;
        }

        SaveData OpenShop(RunState run)
        {
            var map = RunSave.Capture(run, RunSavePhase.Map);
            AssertSaveSucceeded(_store.SaveRun(map));
            AssertSaveSucceeded(_store.EnterShopAndPersist(map, Data));
            return _store.LoadRun();
        }

        static ShopSnapshot Snap(SaveData save) => ShopScreenSession.Capture(RunSave.Restore(save, StageOneBattleSim.Loaded()), Data);

        [Test]
        public void Shop_ShowsFiveCardsOneRelicOneConsumableWithPricesGoldAndLimits()
        {
            var snap = Snap(OpenShop(ShopRun(500)));

            Assert.AreEqual(500, snap.Gold);
            Assert.AreEqual(7, snap.Offers.Length);
            Assert.AreEqual(5, snap.Offers.Count(o => o.Kind == ShopItemKind.Card));
            Assert.AreEqual(1, snap.Offers.Count(o => o.Kind == ShopItemKind.Relic));
            Assert.AreEqual(1, snap.Offers.Count(o => o.Kind == ShopItemKind.Consumable));
            Assert.AreEqual(120, snap.Offers.Single(o => o.Kind == ShopItemKind.Relic).Price);
            Assert.AreEqual(25, snap.Offers.Single(o => o.Kind == ShopItemKind.Consumable).Price);
            Assert.IsTrue(snap.Offers.All(o => o.CanBuy && !o.Sold));
            Assert.AreEqual((2, 2), (snap.RemovalsLeft, snap.RemovalLimit));
            Assert.IsTrue(snap.RefreshFree);
            Assert.AreEqual(0, snap.RefreshPrice);
            Assert.IsTrue(snap.CanRefresh);
            Assert.AreEqual((0, 3), (snap.ConsumableCount, snap.ConsumableLimit));
        }

        [TestCase("REL_COM_001")]
        [TestCase("REL_RARE_003")]
        [TestCase("REL_LEG_001")]
        [TestCase("")]
        public void Shop_FloorFiveStocksOnlyEligibleRelicsAndPreservesPurchases(string remaining)
        {
            var run = ShopRun();
            run.Floor = 5;
            run.Relics.AddRange(StageOneBattleSim.Data().Rows("Relics_MVP").Select(row => row.Str("Relic_ID"))
                .Where(id => !ClassSelectionFlow.IsBossRelic(id) && id != remaining));

            var open = OpenShop(run);
            var visible = Snap(open);
            Assert.IsFalse(visible.Offers.Any(o => ClassSelectionFlow.IsBossRelic(o.Id)));
            Assert.AreEqual(5, visible.Offers.Count(o => o.Kind == ShopItemKind.Card));
            Assert.AreEqual(1, visible.Offers.Count(o => o.Kind == ShopItemKind.Consumable));
            if (remaining.Length == 0)
            {
                Assert.AreEqual("", open.Shop.StockIds[5]);
                Assert.IsFalse(visible.Offers.Any(o => o.Kind == ShopItemKind.Relic));
                Assert.AreEqual(6, visible.Offers.Length);
                Assert.IsFalse(_store.BuyShopItemAndPersist(open, Data, 5));
                Assert.AreEqual(500, _store.LoadRun().Gold);
                return;
            }

            var relic = visible.Offers.Single(o => o.Kind == ShopItemKind.Relic);
            Assert.AreEqual(remaining, relic.Id);
            Assert.IsTrue(relic.CanBuy);
            Assert.AreEqual(120, relic.Price);
            Assert.IsTrue(_store.BuyShopItemAndPersist(open, Data, relic.Slot));
            var saved = _store.LoadRun();
            var restored = RunSave.Restore(saved, StageOneBattleSim.Loaded());
            Assert.AreEqual(380, restored.Gold);
            Assert.AreEqual(1, restored.Relics.Count(id => id == remaining));
            Assert.IsTrue(Snap(saved).Offers.Single(o => o.Id == remaining).Sold);
            Assert.IsFalse(_store.BuyShopItemAndPersist(saved, Data, relic.Slot));
        }

        [TestCase("REL_BOSS_1F")]
        [TestCase("REL_BOSS_2F")]
        [TestCase("REL_BOSS_3F")]
        [TestCase("REL_BOSS_4F")]
        [TestCase("REL_BOSS_5F")]
        public void Shop_ResumeReplacesLegacyBossOfferWithoutRerollingOtherSlots(string boss)
        {
            var run = ShopRun();
            run.Floor = 5;
            run.Relics.Add("REL_LEG_001");
            var old = OpenShop(run);
            Assert.IsTrue(_store.BuyShopItemAndPersist(old, Data, 0));
            old = _store.LoadRun();
            Assert.IsTrue(_store.RefreshShopAndPersist(old, Data));
            old = _store.LoadRun();
            old.Shop.StockIds[5] = boss;
            Assert.IsTrue(_store.SaveRun(old));

            var resumed = _store.LoadRun();
            var visible = Snap(resumed);
            var relic = visible.Offers.Single(o => o.Kind == ShopItemKind.Relic);
            Assert.AreEqual("REL_RARE_003", relic.Id);
            Assert.IsTrue(relic.CanBuy);
            Assert.AreEqual(1, resumed.Shop.RefreshCount);
            Assert.IsTrue(visible.Offers.Single(o => o.Slot == 0).Sold);
            CollectionAssert.AreEqual(old.Shop.StockIds.Where((_, slot) => slot != 5),
                visible.Offers.Where(o => o.Slot != 5).Select(o => o.Id));

            Assert.IsTrue(_store.BuyShopItemAndPersist(resumed, Data, relic.Slot));
            var bought = _store.LoadRun();
            Assert.AreEqual("REL_RARE_003", bought.Shop.StockIds[5]);
            Assert.AreEqual(resumed.Gold - 120, bought.Gold);
            Assert.IsTrue(Snap(bought).Offers.Single(o => o.Slot == 5).Sold);
        }

        [TestCase(NodeKind.Elite, 5)]
        [TestCase(NodeKind.Boss, 9)]
        public void Shop_BossRelicSaleRestrictionDoesNotAffectRewards(NodeKind kind, int node)
        {
            var run = ShopRun();
            run.Floor = 5;
            run.StageIndex = node - 1;
            var reward = RewardFlow.ForBattle(run, kind, Data);
            int? choice = null;
            if (kind == NodeKind.Elite)
            {
                choice = reward.RelicChoices.IndexOf("REL_BOSS_5F");
                Assert.GreaterOrEqual(choice.Value, 0);
            }
            else Assert.AreEqual("REL_BOSS_5F", reward.AutoRelic);

            Assert.IsTrue(RewardFlow.Confirm(run, reward, null, choice));
            CollectionAssert.Contains(run.Relics, "REL_BOSS_5F");
        }

        [Test]
        public void Shop_ExplainsWhyAnItemCannotBeBought()
        {
            var poor = Snap(OpenShop(ShopRun(10)));
            Assert.IsTrue(poor.Offers.All(o => !o.CanBuy && o.Reason == "골드가 부족합니다."));
            Assert.IsTrue(poor.Deck.All(c => !c.CanRemove));

            var run = ShopRun(500);
            run.Consumables.AddRange(new[] { "CON_HP_SMALL", "CON_HP_SMALL", "CON_PURIFY" });
            var full = Snap(OpenShop(run));
            var consumable = full.Offers.Single(o => o.Kind == ShopItemKind.Consumable);
            Assert.IsFalse(consumable.CanBuy);
            StringAssert.Contains("소모품 칸이 가득 찼습니다", consumable.Reason);
            Assert.IsTrue(full.Offers.Where(o => o.Kind != ShopItemKind.Consumable).All(o => o.CanBuy));
        }

        [Test]
        public void Shop_PurchaseIsMarkedSoldAndSurvivesSaveAndReentry()
        {
            var open = OpenShop(ShopRun(500));
            var before = Snap(open);
            var card = before.Offers.First(o => o.Kind == ShopItemKind.Card);
            Assert.IsTrue(_store.BuyShopItemAndPersist(open, Data, card.Slot));

            var after = Snap(_store.LoadRun());
            Assert.AreEqual(500 - card.Price, after.Gold);
            Assert.IsTrue(after.Offers.Single(o => o.Slot == card.Slot).Sold);
            Assert.IsFalse(after.Offers.Single(o => o.Slot == card.Slot).CanBuy);
            CollectionAssert.AreEqual(before.Offers.Select(o => o.Id), after.Offers.Select(o => o.Id));
            Assert.AreEqual(11, RunSave.Restore(_store.LoadRun(), StageOneBattleSim.Loaded()).Deck.Count);

            // 재진입: 같은 노드를 다시 열어도 새 진열을 뽑지 않는다.
            var again = RunSave.Restore(_store.LoadRun(), StageOneBattleSim.Loaded());
            Assert.IsTrue(ShopScreenSession.IsOpen(again, Data));
            Assert.IsFalse(_store.EnterShopAndPersist(_store.LoadRun(), Data));
            CollectionAssert.AreEqual(after.Offers.Select(o => (o.Slot, o.Id, o.Sold)), Snap(_store.LoadRun()).Offers.Select(o => (o.Slot, o.Id, o.Sold)));
        }

        [Test]
        public void Shop_RefreshIsFreeOnceThenCostsFifteenAndKeepsSoldCard()
        {
            var open = OpenShop(ShopRun(500));
            var first = Snap(open);
            Assert.IsTrue(_store.BuyShopItemAndPersist(open, Data, 0));
            var bought = _store.LoadRun();
            Assert.IsTrue(_store.RefreshShopAndPersist(bought, Data));

            var free = Snap(_store.LoadRun());
            Assert.IsFalse(free.RefreshFree);
            Assert.AreEqual(15, free.RefreshPrice);
            Assert.AreEqual(Snap(bought).Gold, free.Gold);
            Assert.IsTrue(free.Offers.Single(o => o.Slot == 0).Sold);
            Assert.AreEqual(first.Offers.Single(o => o.Slot == 0).Id, free.Offers.Single(o => o.Slot == 0).Id);

            var paidFrom = _store.LoadRun();
            Assert.IsTrue(_store.RefreshShopAndPersist(paidFrom, Data));
            Assert.AreEqual(free.Gold - 15, Snap(_store.LoadRun()).Gold);
        }

        [Test]
        public void Shop_RemovalShowsPricesLimitAndUnremovableCurse()
        {
            var run = ShopRun(500);
            run.AddCard("CUR_003"); // 제거 120G
            run.AddCard("CUR_004"); // 제거 불가
            var open = OpenShop(run);
            var snap = Snap(open);

            var plain = snap.Deck.First(c => !c.IsCurse);
            Assert.AreEqual((80, true), (plain.Price, plain.CanRemove));
            var priced = snap.Deck.Single(c => c.CardId == "CUR_003");
            Assert.AreEqual((120, true), (priced.Price, priced.CanRemove));
            var stuck = snap.Deck.Single(c => c.CardId == "CUR_004");
            Assert.AreEqual((-1, false, "제거할 수 없는 저주입니다."), (stuck.Price, stuck.CanRemove, stuck.Reason));

            Assert.IsTrue(_store.RemoveShopCardAndPersist(open, Data, priced.InstanceId));
            var one = Snap(_store.LoadRun());
            Assert.AreEqual((380, 1), (one.Gold, one.RemovalsLeft));
            Assert.IsFalse(one.Deck.Any(c => c.CardId == "CUR_003"));

            Assert.IsTrue(_store.RemoveShopCardAndPersist(_store.LoadRun(), Data, plain.InstanceId));
            var none = Snap(_store.LoadRun());
            Assert.AreEqual((300, 0), (none.Gold, none.RemovalsLeft));
            Assert.IsTrue(none.Deck.All(c => !c.CanRemove));
            Assert.IsFalse(_store.RemoveShopCardAndPersist(_store.LoadRun(), Data, none.Deck.First(c => !c.IsCurse).InstanceId));
        }

        [Test]
        public void Shop_LeaveCompletesNodeAndClosesShop()
        {
            var open = OpenShop(ShopRun(500));
            Assert.IsTrue(_store.LeaveShopAndPersist(open));
            var run = RunSave.Restore(_store.LoadRun(), StageOneBattleSim.Loaded());
            Assert.IsNull(run.Shop);
            Assert.AreEqual("F3-N7", run.CurrentNodeId);
            Assert.IsFalse(ShopScreenSession.IsOpen(run, Data));
        }

        [Test]
        public void Consumables_ShowUseConditionsAndHealthLimit()
        {
            var run = ShopRun();
            run.CurrentHp = 50;
            run.Consumables.AddRange(new[] { "CON_HP_SMALL", "CON_PURIFY" });
            var snap = ConsumableScreen.Capture(run, Data);

            Assert.AreEqual((2, 3), (snap.Count, ConsumableSnapshot.Limit));
            Assert.IsTrue(snap.Slots[0].Usable);
            Assert.AreEqual(15, snap.Slots[0].Value);
            Assert.IsFalse(snap.Slots[0].NeedsTarget);
            Assert.IsFalse(snap.Slots[1].Usable);
            Assert.IsTrue(snap.Slots[1].NeedsTarget);
            StringAssert.Contains("저주 카드가 없습니다", snap.Slots[1].Note);

            run.AddCard("CUR_001");
            run.AddCard("CUR_004");
            var withCurse = ConsumableScreen.Capture(run, Data).Slots[1];
            Assert.IsTrue(withCurse.Usable);
            CollectionAssert.AreEqual(run.Deck.Where(c => c.CardId == "CUR_001").Select(c => c.InstanceId), withCurse.TargetInstanceIds);

            run.CurrentHp = run.MaxHp;
            Assert.AreEqual("HP가 가득 차 있어 회복되지 않습니다.", ConsumableScreen.Capture(run, Data).Slots[0].Note);
        }

        [Test]
        public void Consumables_AreBlockedInsideShop()
        {
            var run = RunSave.Restore(OpenShop(ShopRun()), StageOneBattleSim.Loaded());
            run.Consumables.Add("CON_HP_SMALL");
            var slot = ConsumableScreen.Capture(run, Data).Slots[0];
            Assert.IsFalse(slot.Usable);
            Assert.AreEqual("상점 안에서는 사용할 수 없습니다.", slot.Note);
        }

        [Test]
        public void Consumables_UseHealsAndPurifyRemovesCurseAndBothSurviveReload()
        {
            var run = ShopRun();
            run.CurrentHp = 40;
            run.Consumables.AddRange(new[] { "CON_HP_SMALL", "CON_PURIFY" });
            run.AddCard("CUR_001");
            int curseId = run.Deck.Single(c => c.CardId == "CUR_001").InstanceId;
            int deckBefore = run.Deck.Count;
            var map = RunSave.Capture(run, RunSavePhase.Map);
            AssertSaveSucceeded(_store.SaveRun(map));

            Assert.IsFalse(_store.UseConsumableAndPersist(map, Data, 1, null), "정화의 물은 대상이 필요하다");
            AssertSaveSucceeded(_store.UseConsumableAndPersist(map, Data, 0, null));
            var healed = RunSave.Restore(_store.LoadRun(), StageOneBattleSim.Loaded());
            Assert.AreEqual(55, healed.CurrentHp);
            CollectionAssert.AreEqual(new[] { "CON_PURIFY" }, healed.Consumables);

            Assert.IsFalse(_store.UseConsumableAndPersist(_store.LoadRun(), Data, 0, 999), "저주가 아닌 대상");
            AssertSaveSucceeded(_store.UseConsumableAndPersist(_store.LoadRun(), Data, 0, curseId));
            var purified = RunSave.Restore(_store.LoadRun(), StageOneBattleSim.Loaded());
            Assert.IsEmpty(purified.Consumables);
            Assert.AreEqual(deckBefore - 1, purified.Deck.Count);
            Assert.AreEqual(55, purified.CurrentHp);
            Assert.AreEqual(0, ConsumableScreen.Capture(purified, Data).Count);
        }

        static RunState SanctuaryRun()
        {
            for (long seed = 1; seed < 200; seed++)
            {
                var run = RunFlow.NewRun("RUN-SHRINE-UI", seed, "NEC", 80, StageOneBattleSim.NecStartDeck, Array.Empty<string>(), mode: RunMode.FiveFloors);
                run.Floor = 3;
                run.StageIndex = 2; // 노드 3
                if (RunMap.KindOf(run) == NodeKind.Sanctuary) return run;
            }
            throw new InvalidOperationException("성소 시드를 찾지 못했습니다");
        }

        [Test]
        public void Sanctuary_VisitGrantsFreeFusionOnceAndMapShowsIt()
        {
            var run = SanctuaryRun();
            var map = RunSave.Capture(run, RunSavePhase.Map);
            Assert.IsTrue(_store.SaveRun(map));
            var before = new RunMapSession(RunSave.Restore(map, StageOneBattleSim.Loaded()), Data).Capture();
            Assert.IsFalse(before.FreeFusionPending);

            Assert.IsTrue(_store.VisitFusionSanctuaryAndPersist(map));
            var saved = _store.LoadRun();
            var after = new RunMapSession(RunSave.Restore(saved, StageOneBattleSim.Loaded()), Data).Capture();
            Assert.IsTrue(after.FreeFusionPending);
            Assert.AreEqual(before.FusionCharge + 1, after.FusionCharge, "노드 3은 어느 종류든 충전 +1 (D-66)");
            Assert.AreEqual("F3-N4", RunSave.Restore(saved, StageOneBattleSim.Loaded()).CurrentNodeId);
            Assert.IsFalse(_store.VisitFusionSanctuaryAndPersist(map), "같은 저장으로 다시 받을 수 없다");
        }

        [Test]
        public void Battle_FreeFusionEnablesFusionWithoutCharge()
        {
            var run = RunFlow.NewRun("RUN-FREE", 3, "NEC", BattleScreenSession.StartHp, BattleScreenSession.NecStartDeck,
                new[] { BattleScreenSession.StartRelicId });
            run.FreeFusionPending = true;
            var snap = BattleScreenSession.Start(run, Data).Capture();
            Assert.AreEqual(0, snap.FusionCharge);
            Assert.IsTrue(snap.FreeFusion);
            Assert.IsTrue(snap.FusionEnabled);

            var plain = RunFlow.NewRun("RUN-PLAIN", 3, "NEC", BattleScreenSession.StartHp, BattleScreenSession.NecStartDeck,
                new[] { BattleScreenSession.StartRelicId });
            var none = BattleScreenSession.Start(plain, Data).Capture();
            Assert.IsFalse(none.FreeFusion);
            Assert.IsFalse(none.FusionEnabled);
        }
    }
}
