using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using DarkLegion.Core;
using NUnit.Framework;
using Runs = DarkLegion.Tests.EditMode.Imp057bRunScreenSessionTests;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>IMP-056A (#243): 보상·상점 화면 값과 명령, 유물 한도 (RC-UI22·RC-UI23).</summary>
    [Category("IMP_056A")]
    public sealed class Imp056aRewardShopTests
    {
        string _dir;

        [SetUp]
        public void SetUp()
        {
            Runs.EnsureCatalog();
            _dir = Path.Combine(Path.GetTempPath(), "dl-imp056a-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_dir, true);

        static readonly Lazy<long> PlainSeed = new Lazy<long>(() => 1L);

        RunScreenSession ShopWithRelic(long seed, int floor, string extraNormalRelic)
        {
            var s = Runs.Open(_dir, seed: seed);
            Assert.IsTrue(s.StartNew("NEC"));
            if (!string.IsNullOrEmpty(extraNormalRelic))
            {
                var run = RunOf(s);
                Assert.IsTrue(RelicAcquisition.TryGrant(run, Runs._official.Relics, extraNormalRelic, RelicAcquireChannel.EliteReward, "TEST:" + extraNormalRelic, out _, out var st, floorOverride: 1), st.ToString());
            }
            Runs.PlayTo(s, r => r.Floor == floor && r.NodeKind == NodeKind.Shop);
            Assert.IsTrue(s.EnterNode());
            Assert.AreEqual(RunScreen.Shop, s.Screen);
            return s;
        }

        RunScreenSession Shop(long seed, int floor) => ShopWithRelic(seed, floor, null);

        static RunState RunOf(RunScreenSession s) =>
            ((OfficialRunCheckpointSession)typeof(RunScreenSession).GetField("_run", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(s)).Run;

        string FileText => File.ReadAllText(Runs.RunFile(_dir));
        static string Slots(RunScreenSession s) => string.Join("|", Runs.View(s).ShopSlots.Slots.Select(x => x.Slot + ":" + x.State + ":" + x.DefinitionId + ":" + x.Price));

        // ===== 상점 =====

        [Test]
        public void Shop_SellsThreeCardsOneRelicOneBuff_EachOnce_AndResumesTheSameShelves()
        {
            var s = Shop(PlainSeed.Value, 3);
            var slots = Runs.View(s).ShopSlots.Slots;
            CollectionAssert.AreEqual(new[] { OfficialShopItemKind.Card, OfficialShopItemKind.Card, OfficialShopItemKind.Card, OfficialShopItemKind.Relic, OfficialShopItemKind.NodeBuff }, slots.Select(x => x.Kind));
            CollectionAssert.AreEqual(new[] { 35, 35, 35, 60, 25 }, slots.Select(x => x.Price));
            Assert.IsTrue(slots.All(x => x.State == ShopSlotState.OnSale) && slots[4].BuffValue > 0);
            Assert.IsTrue(slots.Take(3).All(x => Runs._official.Cards.Get(x.DefinitionId) != null), "공식 카드만 진열한다");
            Assert.IsTrue(OfficialRelicEffects.IsOfficial(slots[3].DefinitionId));

            int gold = Runs.View(s).Run.Gold, deck = Runs.View(s).Run.Deck.Count;
            Assert.GreaterOrEqual(gold, 120);
            Assert.IsTrue(s.BuyShopOffer(slots[0].OfferId) && s.BuyShopOffer(slots[3].OfferId) && s.BuyShopOffer(slots[4].OfferId));
            var run = Runs.View(s).Run;
            Assert.AreEqual((gold - 120, deck + 1), (run.Gold, run.Deck.Count));
            Assert.AreEqual(slots[0].DefinitionId, run.Deck.Last().CardId);
            CollectionAssert.Contains(run.Relics, slots[3].DefinitionId);
            Assert.IsTrue(run.NodeBuffs.Any(b => b.DefinitionId == slots[4].DefinitionId));
            string saved = FileText;
            Assert.IsFalse(s.BuyShopOffer(slots[0].OfferId), "같은 상품은 한 번만");
            Assert.AreEqual("OfferAlreadySold", Runs.View(s).RejectedReason);
            Assert.AreEqual(saved, FileText);

            string shelves = Slots(s);
            var again = Runs.Open(_dir);
            Assert.IsTrue(again.Resume());
            Assert.AreEqual((RunScreen.Shop, shelves), (again.Screen, Slots(again)));
        }

        [Test]
        public void Shop_WithoutEnoughGold_ShowsWhy_AndChangesNothing()
        {
            var s = Shop(PlainSeed.Value, 2);
            RunOf(s).Gold = 24;
            string saved = FileText;
            var shop = Runs.View(s).ShopSlots;
            Assert.IsTrue(shop.Slots.All(x => !x.CanAfford && !x.CanBuy));
            Assert.IsFalse(shop.CanRemove || shop.CanStillBuy);
            Assert.IsFalse(s.BuyShopOffer(shop.Slots[4].OfferId));
            Assert.AreEqual("InsufficientGold", Runs.View(s).RejectedReason);
            Assert.IsFalse(s.RemoveShopCard(Runs.View(s).Run.Deck[0].InstanceId));
            Assert.AreEqual((24, saved), (Runs.View(s).Run.Gold, FileText));
        }

        [Test]
        public void Shop_RemovesOneCardPerVisit_FromTheWholeDeck()
        {
            var s = Shop(PlainSeed.Value, 2);
            var before = Runs.View(s).Run;
            Assert.IsTrue(Runs.View(s).ShopSlots.CanRemove);
            Assert.AreEqual(2, Runs.View(s).ShopSlots.RemovalsRemaining);
            Assert.IsTrue(s.RemoveShopCard(before.Deck[0].InstanceId));
            var after1 = Runs.View(s);
            Assert.AreEqual((before.Gold - 30, before.Deck.Count - 1), (after1.Run.Gold, after1.Run.Deck.Count));
            Assert.IsFalse(after1.ShopSlots.RemovalUsed);
            Assert.AreEqual(1, after1.ShopSlots.RemovalsRemaining);
            Assert.IsTrue(after1.ShopSlots.CanRemove);
            Assert.IsTrue(s.RemoveShopCard(after1.Run.Deck[0].InstanceId));
            var after2 = Runs.View(s);
            Assert.AreEqual((before.Gold - 60, before.Deck.Count - 2), (after2.Run.Gold, after2.Run.Deck.Count));
            Assert.IsTrue(after2.ShopSlots.RemovalUsed);
            Assert.AreEqual(0, after2.ShopSlots.RemovalsRemaining);
            Assert.IsFalse(after2.ShopSlots.CanRemove);
            Assert.IsFalse(s.RemoveShopCard(after2.Run.Deck[0].InstanceId));
            Assert.AreEqual("RemovalLimitReached", Runs.View(s).RejectedReason);
        }

        [Test]
        public void RemovingTheLastCard_NeedsConfirmation_CancelChangesNothing_ConfirmEndsTheRun()
        {
            var s = Shop(PlainSeed.Value, 2);
            var run = RunOf(s);
            foreach (var card in run.Deck.Skip(1).ToList()) run.RemoveCard(card);
            int id = run.Deck[0].InstanceId, gold = run.Gold;
            string saved = FileText;

            Assert.IsFalse(s.RemoveShopCard(id));
            Assert.IsTrue(Runs.View(s).Shop.HasPendingLethalRemoval);
            s.CancelShopRemoval();
            Assert.IsFalse(Runs.View(s).Shop.HasPendingLethalRemoval);
            Assert.AreEqual((1, gold, saved), (run.Deck.Count, run.Gold, FileText));

            Assert.IsFalse(s.RemoveShopCard(id));
            Assert.IsTrue(s.RemoveShopCard(id, true, Runs.View(s).Shop.PendingRemovalGeneration));
            Assert.AreEqual(RunScreen.Result, s.Screen);
            Assert.AreEqual(RunOutcome.Defeat, Runs.View(s).Receipt.Snapshot.Outcome);
        }

        [Test]
        public void ShopSeal_RefreshesUnsoldSlotsOnce_AndKeepsSoldOnesSold()
        {
            var s = ShopWithRelic(PlainSeed.Value, 2, RelicIds.NormalShopSeal);
            var before = Runs.View(s).ShopSlots;
            Assert.IsTrue(before.HasSeal && before.CanRefresh);
            Assert.IsTrue(s.BuyShopOffer(before.Slots[1].OfferId));
            int gold = Runs.View(s).Run.Gold;
            Assert.IsTrue(s.RefreshShop());
            var after = Runs.View(s);
            Assert.AreEqual(gold, after.Run.Gold, "무료");
            Assert.AreEqual((ShopSlotState.Sold, before.Slots[1].DefinitionId), (after.ShopSlots.Slots[1].State, after.ShopSlots.Slots[1].DefinitionId));
            Assert.IsFalse(after.ShopSlots.Slots.Any(x => x.State == ShopSlotState.OnSale && x.DefinitionId == before.Slots[1].DefinitionId));
            Assert.IsTrue(after.ShopSlots.RefreshUsed && !after.ShopSlots.CanRefresh);
            Assert.IsTrue(after.Run.RelicUses.Single(r => r.RelicId == RelicIds.NormalShopSeal).Used);
            Assert.IsFalse(s.RefreshShop());
        }

        [Test]
        public void WithoutTheSeal_ThereIsNoRefresh()
        {
            string root = _dir;
            RunScreenSession s = null;
            // 정예 보상으로 인장을 얻는 시드는 건너뛴다.
            for (long seed = PlainSeed.Value; seed < PlainSeed.Value + 10 && (s == null || Runs.View(s).Run.Relics.Contains(RelicIds.NormalShopSeal)); seed++)
            {
                _dir = Path.Combine(root, seed.ToString());
                Directory.CreateDirectory(_dir);
                s = Shop(seed, 2);
            }
            _dir = root;
            CollectionAssert.DoesNotContain(Runs.View(s).Run.Relics, RelicIds.NormalShopSeal);
            Assert.IsFalse(Runs.View(s).ShopSlots.HasSeal || Runs.View(s).ShopSlots.CanRefresh || s.RefreshShop());
        }

        [Test]
        public void FailedShopSave_HidesTheResult_AndRetryDoesNotPayTwice()
        {
            Shop(PlainSeed.Value, 2);
            var files = new FailingFiles();
            var s = Runs.Open(_dir, files);
            Assert.IsTrue(s.Resume());
            var view = Runs.View(s);
            files.Fail = true;
            Assert.IsFalse(s.BuyShopOffer(view.ShopSlots.Slots[4].OfferId));
            Assert.IsNull(Runs.View(s).ShopSlots);
            Assert.IsFalse(s.BuyShopOffer(view.ShopSlots.Slots[4].OfferId) || s.LeaveShop());
            files.Fail = false;
            Assert.IsTrue(s.Retry());
            Assert.AreEqual(view.Run.Gold - 25, Runs.View(s).Run.Gold);
        }

        sealed class FailingFiles : ISaveFileSystem
        {
            readonly PhysicalSaveFileSystem _p = new PhysicalSaveFileSystem();
            public bool Fail;
            public void CreateDirectory(string path) => _p.CreateDirectory(path);
            public bool Exists(string path) => _p.Exists(path);
            public string ReadAllText(string path) => _p.ReadAllText(path);
            public void WriteAllText(string path, string contents) { if (Fail) throw new IOException("injected"); _p.WriteAllText(path, contents); }
            public void Move(string source, string destination) => _p.Move(source, destination);
            public void Replace(string source, string destination) => _p.Replace(source, destination);
            public void Delete(string path) => _p.Delete(path);
            public string[] GetFiles(string path, string pattern) => _p.GetFiles(path, pattern);
        }

        // ===== 보상 =====

        [Test]
        public void Reward_ShowsTheActualHeal_StaysFixedOnResume_AndPaysOnce()
        {
            var s = Runs.Open(_dir, seed: PlainSeed.Value);
            Assert.IsTrue(s.StartNew("NEC") && s.EnterNode());
            Runs.Judge(s.Battle.Context, c => c.Player.CurrentHP = c.Player.MaxHP.FinalValue - 2);
            Runs.Win(s.Battle.Context);
            Assert.IsTrue(s.FinishBattle());
            var view = Runs.View(s);
            Assert.AreEqual((RunScreen.Reward, 3, 8), (view.Screen, view.Reward.VictoryHealRequested, view.Reward.Gold));
            Assert.AreEqual(Math.Min(3, view.Run.MaxHp - view.Run.Hp), view.RewardHealActual);
            Assert.AreEqual(3, view.Reward.CardChoices.Count);

            var again = Runs.Open(_dir);
            Assert.IsTrue(again.Resume());
            CollectionAssert.AreEqual(view.Reward.CardChoices, Runs.View(again).Reward.CardChoices);
            Assert.AreEqual(view.RewardHealActual, Runs.View(again).RewardHealActual);
            Assert.IsTrue(again.ConfirmReward(1));
            Assert.IsFalse(again.ConfirmReward(1));
            var done = Runs.View(again).Run;
            Assert.AreEqual((8, view.Run.Hp + view.RewardHealActual, 11, 2), (done.Gold, done.Hp, done.Deck.Count, done.Node));
        }

        // ===== 유물 한도 =====

        [Test]
        public void RelicLimits_FollowTheirScope()
        {
            var expected = new Dictionary<string, RelicLimitScope>
            {
                [RelicIds.NormalThornRing] = RelicLimitScope.Round,
                [RelicIds.NormalIronShard] = RelicLimitScope.Round,
                [RelicIds.NormalShopSeal] = RelicLimitScope.ShopVisit
            };
            var s = Runs.Open(_dir, seed: PlainSeed.Value);
            Assert.IsTrue(s.StartNew("NEC"));
            var run = RunOf(s);
            Assert.IsTrue(RelicAcquisition.TryGrant(run, Runs._official.Relics, RelicIds.NormalBoneCharm, RelicAcquireChannel.EliteReward, "TEST:N01", out _, out var st, floorOverride: 1), st.ToString());
            foreach (string id in OfficialRelicEffects.OfficialIds)
                Assert.AreEqual(expected.TryGetValue(id, out var scope) ? scope : RelicLimitScope.Battle, RelicUseView.Of(run, null, id).Scope, id);
            Assert.AreEqual(RelicLimitScope.None, RelicUseView.Of(run, null, "REL_BLOOD_CHALICE").Scope);

            var bone = Runs.View(s).Run.RelicUses.Single(r => r.RelicId == RelicIds.NormalBoneCharm);
            Assert.AreEqual((RelicIds.NormalBoneCharm, false), (bone.RelicId, bone.Used), "맵에서는 아직 쓰지 않았다");
            Assert.IsTrue(s.EnterNode());
            Assert.IsTrue(Runs.View(s).Run.RelicUses.Single(r => r.RelicId == RelicIds.NormalBoneCharm).Used, "전투 시작 Shield로 한도를 썼다");
        }
    }
}
