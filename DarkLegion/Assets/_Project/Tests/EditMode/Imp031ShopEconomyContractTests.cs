using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-031 (#180) 상점·경제·카드 제거 공식 계약 테스트
    /// (`RP-06-F83`, `RD-12` §5·§6.1~6.4, `RD-17` N08, `RD-10` B01~B04, `RD-11` P03).
    /// CHECK-01 ~ CHECK-06 및 필수 검증 계약 18개 항목을 검증한다.
    /// </summary>
    [Category("IMP-031")]
    public class Imp031ShopEconomyContractTests
    {
        private RelicCatalog _relics;
        private RewardCardCatalog _cards;
        private GameDataLoadResult _data;

        [SetUp]
        public void SetUp()
        {
            _relics = RelicCatalog.CreateOfficial();
            _cards = BuildShopTestCardCatalog();
            _data = GameDataLoader.Load(StageOneBattleSim.Data());
        }

        private static RewardCardCatalog BuildShopTestCardCatalog()
        {
            var cat = new RewardCardCatalog();
            // 획득 가능 공통 카드 6종 (상점 적격 풀, RD-12 §6.1)
            cat.Add(new RewardCardDefinition("RD15_C_G01", "COM", RewardCardScope.CommonObtainable));
            cat.Add(new RewardCardDefinition("RD15_C_G02", "COM", RewardCardScope.CommonObtainable));
            cat.Add(new RewardCardDefinition("RD15_C_G03", "COM", RewardCardScope.CommonObtainable));
            cat.Add(new RewardCardDefinition("RD15_C_G04", "COM", RewardCardScope.CommonObtainable));
            cat.Add(new RewardCardDefinition("RD15_C_G05", "COM", RewardCardScope.CommonObtainable));
            cat.Add(new RewardCardDefinition("RD15_C_G06", "COM", RewardCardScope.CommonObtainable));

            // 공식 상점 제외 범주: 클래스 전용·시작·생성·융합·진화·저주·TOP
            cat.Add(new RewardCardDefinition("RD15_C_NEC_M01", "NEC", RewardCardScope.ClassObtainable));
            cat.Add(new RewardCardDefinition("RD15_C_NEC_SS01", "NEC", RewardCardScope.ClassStartSkill));
            cat.Add(new RewardCardDefinition("RD15_C_NEC_SM01", "NEC", RewardCardScope.BasicStartMonster));
            cat.Add(new RewardCardDefinition("RD15_C_COM_BASE", "COM", RewardCardScope.CommonStartCard));
            cat.Add(new RewardCardDefinition("RD15_C_GEN_TOK", "COM", RewardCardScope.BattleGenerated));
            cat.Add(new RewardCardDefinition("RD15_C_FUS_RES", "COM", RewardCardScope.FusionResult));
            cat.Add(new RewardCardDefinition("RD15_C_EVO_RES", "COM", RewardCardScope.EvolutionResult));
            cat.Add(new RewardCardDefinition("CUR_001", "COM", RewardCardScope.Curse));
            foreach (var id in OfficialTopCardIds.Nec)
                cat.Add(new RewardCardDefinition(id, "NEC", RewardCardScope.TopMonster));

            return cat;
        }

        private static RunState NewOfficialRunAtShop(string runId = "RUN-031", long seed = 31001L, int floor = 2, int gold = 200)
        {
            var meta = MetaSaveDTO.New();
            meta.UnlockedClasses.Add("ELE");
            meta.UnlockedClasses.Add("BEA");
            meta.UnlockedClasses.Add("HOL");
            var res = ClassSelectionFlow.TryStartNewRun(runId, seed, "NEC", RunStartProfile.FromMeta(meta));
            Assert.IsTrue(res.Started);
            var run = res.Run;
            run.Floor = floor;
            run.StageIndex = 5; // F{floor}-N6 (2~5층 공식 상점 노드)
            run.Gold = gold;
            return run;
        }

        // =========================================================================
        // CHECK-01. 공식 상품 구성·가격·제외 대상·고정·결정성·Shop RNG·고갈 vs 오류
        // =========================================================================

        [Test]
        public void Check01_OfficialShopStockCompositionPrices_CandidateExclusion_FixedOnReentry_DeterministicAndShopRngStream()
        {
            var runA = NewOfficialRunAtShop("RUN-CHK01-A", 31101L, floor: 2, gold: 200);
            var runB = NewOfficialRunAtShop("RUN-CHK01-B", 31101L, floor: 2, gold: 200);
            var streamsA = runA.EnsureRngStreams();
            var shopKey = RngStreamKey.ForShop(2, 5, refreshCount: 0);
            var battleKey = RngStreamKey.ForBattle(2, 5);
            var rewardKey = RngStreamKey.ForReward(2, 5);

            Assert.IsTrue(OfficialShopFlow.TryEnterOrGetVisit(runA, runA.RunId, "F2-N6", _cards, _relics, out var visitA, out var stA));
            Assert.AreEqual(OfficialShopStatus.Ok, stA);
            Assert.AreEqual(0, visitA.Generation);
            Assert.AreEqual(5, visitA.Offers.Count, "공식 상품 5슬롯: 카드3 + 유물1 + 버프1");

            var cards = visitA.Offers.Where(o => o.Kind == OfficialShopItemKind.Card).ToArray();
            var relics = visitA.Offers.Where(o => o.Kind == OfficialShopItemKind.Relic).ToArray();
            var buffs = visitA.Offers.Where(o => o.Kind == OfficialShopItemKind.NodeBuff).ToArray();
            Assert.AreEqual(3, cards.Length);
            Assert.AreEqual(1, relics.Length);
            Assert.AreEqual(1, buffs.Length);

            Assert.IsTrue(cards.All(c => c.Price == 35 && c.DefinitionId.StartsWith("RD15_C_G", StringComparison.Ordinal)));
            Assert.AreEqual(3, cards.Select(c => c.DefinitionId).Distinct(StringComparer.Ordinal).Count(), "카드 후보 중복 금지");
            Assert.AreEqual(60, relics[0].Price);
            Assert.IsFalse(runA.HasRelic(relics[0].DefinitionId), "미보유 일반 유물만 후보");
            Assert.IsTrue(_relics.TryGet(relics[0].DefinitionId, out var rDef) && rDef.Category == RelicCategory.Normal);
            Assert.AreEqual(25, buffs[0].Price);
            Assert.IsTrue(NodeBuffDefinition.TryGetOfficial(buffs[0].DefinitionId, out _), "버프 정의 상품 공개 (U12-7)");

            // 공식 Shop RNG 스트림 사용, 타 스트림 미오염
            Assert.IsTrue(streamsA.HasStream(shopKey));
            long consumed = streamsA.ConsumedCountOf(shopKey);
            Assert.Greater(consumed, 0L);
            Assert.IsFalse(streamsA.HasStream(battleKey));
            Assert.IsFalse(streamsA.HasStream(rewardKey));

            // 재진입·재조회 시 후보 고정 및 추가 RNG 소비 0
            Assert.IsTrue(OfficialShopFlow.TryEnterOrGetVisit(runA, runA.RunId, "F2-N6", _cards, _relics, out var visitA2, out _));
            Assert.AreSame(visitA, visitA2);
            Assert.AreEqual(consumed, streamsA.ConsumedCountOf(shopKey));

            // 동일 시드·동일 입력 결정성
            Assert.IsTrue(OfficialShopFlow.TryEnterOrGetVisit(runB, runB.RunId, "F2-N6", _cards, _relics, out var visitB, out _));
            CollectionAssert.AreEqual(visitA.Offers.Select(o => o.DefinitionId).ToArray(), visitB.Offers.Select(o => o.DefinitionId).ToArray());

            // 정상 유물 고갈(PoolExhausted)은 빈 슬롯 허용, 타 유형 자동 삽입 금지, 대체 골드 0
            var runExh = NewOfficialRunAtShop("RUN-CHK01-EXH", 31102L, floor: 2, gold: 200);
            foreach (var rd in _relics.All.Where(r => r.Category == RelicCategory.Normal))
            {
                if (!runExh.HasRelic(rd.Id))
                    Assert.IsTrue(runExh.TryAcquireRelic(rd.Id, RelicAcquireChannel.Event, out _, out _, "PRE:" + rd.Id));
            }
            Assert.IsTrue(OfficialShopFlow.TryEnterOrGetVisit(runExh, runExh.RunId, "F2-N6", _cards, _relics, out var exhVisit, out var exhSt));
            Assert.AreEqual(OfficialShopStatus.Ok, exhSt);
            Assert.AreEqual(RelicAcquireStatus.PoolExhausted, exhVisit.RelicSlotStatus);
            Assert.AreEqual(4, exhVisit.Offers.Count, "유물 고갈 시 카드3 + 버프1만 존재 (타 유형 대체 삽입 금지)");
            Assert.IsFalse(exhVisit.Offers.Any(o => o.Kind == OfficialShopItemKind.Relic));

            // 빈 유물 카탈로그(InvalidPoolData)는 정상 소진으로 은폐하지 않고 데이터 오류 거부 (RNG 0)
            var runBad = NewOfficialRunAtShop("RUN-CHK01-BAD", 31103L, floor: 2, gold: 200);
            var badStreams = runBad.EnsureRngStreams();
            Assert.IsFalse(OfficialShopFlow.TryEnterOrGetVisit(runBad, runBad.RunId, "F2-N6", _cards, new RelicCatalog(), out var badVisit, out var badSt));
            Assert.AreEqual(OfficialShopStatus.InvalidCatalogData, badSt);
            Assert.IsNull(badVisit);
            Assert.IsFalse(badStreams.HasStream(shopKey), "데이터 오류 시 Shop RNG 소비 0");
        }

        // =========================================================================
        // CHECK-02. 구매·골드 차감 원자성 (카드 35G, 유물 60G, 버프 25G, 실패·중복·오래된 요청)
        // =========================================================================

        [Test]
        public void Check02_PurchaseAtomicity_CardRelicBuff_InsufficientGoldDuplicateAndGrantFailureUnchanged()
        {
            var run = NewOfficialRunAtShop("RUN-CHK02", 31201L, floor: 2, gold: 120);
            Assert.IsTrue(OfficialShopFlow.TryEnterOrGetVisit(run, run.RunId, "F2-N6", _cards, _relics, out var visit, out _));

            var cardOffer = visit.Offers.First(o => o.Kind == OfficialShopItemKind.Card);
            var relicOffer = visit.Offers.First(o => o.Kind == OfficialShopItemKind.Relic);
            var buffOffer = visit.Offers.First(o => o.Kind == OfficialShopItemKind.NodeBuff);

            // 1) 카드 구매 35G
            int deck0 = run.Deck.Count;
            Assert.IsTrue(OfficialShopFlow.TryBuyOffer(run, run.RunId, "F2-N6", visit.VisitId, visit.Generation, cardOffer.OfferId, _relics, out var cardBuy, out var st1));
            Assert.AreEqual(OfficialShopStatus.Ok, st1);
            Assert.AreEqual(85, run.Gold);
            Assert.AreEqual(deck0 + 1, run.Deck.Count);
            Assert.IsTrue(cardOffer.Sold);
            Assert.AreEqual(cardOffer.DefinitionId, cardBuy.AddedCard.CardId);
            Assert.IsFalse(run.HasConfirmedNodeEffect("F2-N6"), "개별 거래 성공만으로 노드가 완료되지 않는다");

            // 2) 동일 상품 중복 구매 거부 -> 상태 무변경
            Assert.IsFalse(OfficialShopFlow.TryBuyOffer(run, run.RunId, "F2-N6", visit.VisitId, visit.Generation, cardOffer.OfferId, _relics, out _, out var dupSt));
            Assert.AreEqual(OfficialShopStatus.OfferAlreadySold, dupSt);
            Assert.AreEqual(85, run.Gold);
            Assert.AreEqual(deck0 + 1, run.Deck.Count);

            // 3) 유물 지급 실패(미등록 카탈로그) -> 골드 0 차감·미판매 원자성
            Assert.IsFalse(OfficialShopFlow.TryBuyOffer(run, run.RunId, "F2-N6", visit.VisitId, visit.Generation, relicOffer.OfferId, new RelicCatalog(), out _, out var relFail));
            Assert.AreEqual(OfficialShopStatus.RelicGrantFailed, relFail);
            Assert.AreEqual(85, run.Gold);
            Assert.IsFalse(relicOffer.Sold);
            Assert.IsFalse(run.HasRelic(relicOffer.DefinitionId));

            // 4) 유물 정상 구매 60G (잔액 85 -> 25G)
            Assert.IsTrue(OfficialShopFlow.TryBuyOffer(run, run.RunId, "F2-N6", visit.VisitId, visit.Generation, relicOffer.OfferId, _relics, out var relBuy, out var st2));
            Assert.AreEqual(OfficialShopStatus.Ok, st2);
            Assert.AreEqual(25, run.Gold);
            Assert.IsTrue(relicOffer.Sold);
            Assert.IsTrue(run.HasRelic(relicOffer.DefinitionId));
            Assert.AreEqual(RelicAcquireChannel.Shop, relBuy.AcquiredRelic.Source);

            // 5) 골드 부족 시 버프 구매 거부 (잔액 24 < 25) -> 골드·버프·NodeBuff RNG 소비 0
            run.Gold = 24;
            var nbKey = RngStreamKey.ForNodeBuff(2, 5, 0);
            Assert.IsFalse(OfficialShopFlow.TryBuyOffer(run, run.RunId, "F2-N6", visit.VisitId, visit.Generation, buffOffer.OfferId, _relics, out _, out var goldFail));
            Assert.AreEqual(OfficialShopStatus.InsufficientGold, goldFail);
            Assert.AreEqual(24, run.Gold);
            Assert.AreEqual(0, run.NodeBuffs.Count);
            Assert.IsFalse(buffOffer.Sold);
            Assert.IsFalse(run.EnsureRngStreams().HasStream(nbKey), "골드 부족 시 버프 기간 추첨 RNG 소비 0");

            // 6) 버프 정상 구매 25G -> 기간 1~3노드 추첨, 획득 노드(F2-N6)에서는 미활성(다음 노드부터 활성)
            run.Gold = 25;
            Assert.IsTrue(OfficialShopFlow.TryBuyOffer(run, run.RunId, "F2-N6", visit.VisitId, visit.Generation, buffOffer.OfferId, _relics, out var buffBuy, out var st3));
            Assert.AreEqual(OfficialShopStatus.Ok, st3);
            Assert.AreEqual(0, run.Gold);
            Assert.IsTrue(buffOffer.Sold);
            Assert.AreEqual(1, run.NodeBuffs.Count);
            Assert.IsTrue(buffBuy.AcquiredNodeBuff.RemainingNodes >= 1 && buffBuy.AcquiredNodeBuff.RemainingNodes <= 3);
            Assert.IsFalse(buffBuy.AcquiredNodeBuff.IsActiveAtNode("F2-N6"));
            Assert.IsTrue(buffBuy.AcquiredNodeBuff.IsActiveAtNode("F2-N7"));

            // 7) 잘못된 방문 ID / 오래된 세대 요청 거부
            var unsoldCard = visit.Offers.First(o => !o.Sold);
            run.Gold = 100;
            Assert.IsFalse(OfficialShopFlow.TryBuyOffer(run, run.RunId, "F2-N6", "OLD-VISIT", visit.Generation, unsoldCard.OfferId, _relics, out _, out var visitMis));
            Assert.AreEqual(OfficialShopStatus.VisitMismatch, visitMis);
            Assert.IsFalse(OfficialShopFlow.TryBuyOffer(run, run.RunId, "F2-N6", visit.VisitId, visit.Generation + 1, unsoldCard.OfferId, _relics, out _, out var genMis));
            Assert.AreEqual(OfficialShopStatus.StaleGeneration, genMis);
            Assert.AreEqual(100, run.Gold);
        }

        // =========================================================================
        // CHECK-03. 상점 갱신 및 RD17-N08 상점 인장(IMP-077 후속 책임)
        // =========================================================================

        [Test]
        public void Check03_RefreshContract_NoDefaultFreeRefresh_ShopSealN08FreeOncePerVisit_PreservesSoldAndExcludesPurchased()
        {
            // 1) RD17-N08 미소유 시: 기본 갱신 없음 (RD-12 §6.3), RNG 소비 0
            var runNoSeal = NewOfficialRunAtShop("RUN-CHK03-NO", 31301L, floor: 2, gold: 200);
            // 시작 유물이 우연히 N08일 수 있으므로 제거해 미소유 상태 확정
            runNoSeal.Relics.Remove(RelicIds.NormalShopSeal);
            Assert.IsTrue(OfficialShopFlow.TryEnterOrGetVisit(runNoSeal, runNoSeal.RunId, "F2-N6", _cards, _relics, out var vNo, out _));
            Assert.IsFalse(OfficialShopFlow.TryRefresh(runNoSeal, runNoSeal.RunId, "F2-N6", vNo.VisitId, vNo.Generation, _cards, _relics, out _, out var noSealSt));
            Assert.AreEqual(OfficialShopStatus.RefreshNotAllowed, noSealSt);
            Assert.AreEqual(0, vNo.Generation);
            Assert.AreEqual(200, runNoSeal.Gold);
            Assert.IsFalse(runNoSeal.EnsureRngStreams().HasStream(RngStreamKey.ForShop(2, 5, 1)));

            // 2) RD17-N08 상점 인장 보유 시: 방문당 성공 1회 비용 0, 판매 슬롯 복원 금지, 구매 정의 제외
            var runSeal = NewOfficialRunAtShop("RUN-CHK03-SEAL", 31302L, floor: 2, gold: 200);
            if (!runSeal.HasRelic(RelicIds.NormalShopSeal))
                Assert.IsTrue(runSeal.TryAcquireRelic(RelicIds.NormalShopSeal, RelicAcquireChannel.Event, out _, out _, "TEST:N08"));
            Assert.IsTrue(OfficialShopFlow.TryEnterOrGetVisit(runSeal, runSeal.RunId, "F2-N6", _cards, _relics, out var vSeal, out _));

            // 카드 슬롯 0 구매 후 갱신
            var boughtCard = vSeal.Offers.First(o => o.Slot == 0);
            Assert.IsTrue(OfficialShopFlow.TryBuyOffer(runSeal, runSeal.RunId, "F2-N6", vSeal.VisitId, vSeal.Generation, boughtCard.OfferId, _relics, out _, out _));
            string boughtDefId = boughtCard.DefinitionId;
            int goldBeforeRefresh = runSeal.Gold;

            // 잘못된 카탈로그로 갱신 실패 시 혜택 미소모·세대 불변·RNG 0
            Assert.IsFalse(OfficialShopFlow.TryRefresh(runSeal, runSeal.RunId, "F2-N6", vSeal.VisitId, vSeal.Generation, _cards, new RelicCatalog(), out _, out var failRefSt));
            Assert.AreEqual(OfficialShopStatus.InvalidCatalogData, failRefSt);
            Assert.AreEqual(0, vSeal.Generation);
            Assert.IsTrue(OfficialRelicEffects.ShopSealMakesRefreshFree(runSeal), "실패 시 N08 혜택 미소모");

            // 정상 갱신 성공: 비용 0, 세대 0 -> 1, 슬롯 0 판매 상태 유지, 미판매 슬롯만 교체, 구매 정의 제외
            Assert.IsTrue(OfficialShopFlow.TryRefresh(runSeal, runSeal.RunId, "F2-N6", vSeal.VisitId, vSeal.Generation, _cards, _relics, out var refRes, out var refOk));
            Assert.AreEqual(OfficialShopStatus.Ok, refOk);
            Assert.AreEqual(1, refRes.NewGeneration);
            Assert.AreEqual(0, refRes.GoldSpent);
            Assert.IsTrue(refRes.UsedShopSeal);
            Assert.AreEqual(goldBeforeRefresh, runSeal.Gold);
            Assert.AreEqual("F2-N6", runSeal.ShopSealUsedNodeId);
            Assert.IsFalse(OfficialRelicEffects.ShopSealMakesRefreshFree(runSeal));
            Assert.IsTrue(vSeal.Offers.First(o => o.Slot == 0).Sold, "판매된 슬롯은 갱신으로 복원되지 않는다");
            CollectionAssert.DoesNotContain(refRes.RefreshedSlotIndices, 0);
            Assert.IsTrue(vSeal.Offers.Where(o => !o.Sold).All(o => o.Generation == 1 && !string.Equals(o.DefinitionId, boughtDefId, StringComparison.Ordinal)),
                "미판매 슬롯은 다음 세대로 갱신되며 이번 방문 구매 정의는 제외된다 (U12-9)");

            // 이전 세대(0) OfferId로 구매 시도 거부
            Assert.IsFalse(OfficialShopFlow.TryBuyOffer(runSeal, runSeal.RunId, "F2-N6", vSeal.VisitId, 0, boughtCard.OfferId, _relics, out _, out var staleGenSt));
            Assert.AreEqual(OfficialShopStatus.StaleGeneration, staleGenSt);

            // 동일 방문 2회차 갱신 거부 (방문당 성공 1회 한도)
            Assert.IsFalse(OfficialShopFlow.TryRefresh(runSeal, runSeal.RunId, "F2-N6", vSeal.VisitId, vSeal.Generation, _cards, _relics, out _, out var limitSt));
            Assert.AreEqual(OfficialShopStatus.RefreshLimitReached, limitSt);
            Assert.AreEqual(1, vSeal.Generation);

            // 새로운 방문(3층 상점 F3-N6)에서는 N08 사용 제한 초기화되어 1회 다시 무료 갱신 가능
            Assert.IsTrue(OfficialShopFlow.TryLeaveShop(runSeal, runSeal.RunId, "F2-N6", vSeal.VisitId, out _));
            Assert.IsTrue(RunProgression.TryCompleteNode(runSeal, runSeal.RunId, "F2-N6", out _));
            runSeal.Floor = 3;
            runSeal.StageIndex = 5; // F3-N6
            Assert.IsTrue(OfficialRelicEffects.ShopSealMakesRefreshFree(runSeal));
            Assert.IsTrue(OfficialShopFlow.TryEnterOrGetVisit(runSeal, runSeal.RunId, "F3-N6", _cards, _relics, out var vF3, out _));
            Assert.IsTrue(OfficialShopFlow.TryRefresh(runSeal, runSeal.RunId, "F3-N6", vF3.VisitId, vF3.Generation, _cards, _relics, out var refF3, out _));
            Assert.AreEqual(1, refF3.NewGeneration);
            Assert.AreEqual("F3-N6", runSeal.ShopSealUsedNodeId);

            // 모든 슬롯이 판매 완료된 상태에서 갱신 시도 -> NoUnsoldSlotsToRefresh, 혜택 미소모 (RD-17 N08)
            var runAllSold = NewOfficialRunAtShop("RUN-CHK03-SOLD", 31303L, floor: 2, gold: 500);
            if (!runAllSold.HasRelic(RelicIds.NormalShopSeal))
                Assert.IsTrue(runAllSold.TryAcquireRelic(RelicIds.NormalShopSeal, RelicAcquireChannel.Event, out _, out _, "TEST:N08-2"));
            Assert.IsTrue(OfficialShopFlow.TryEnterOrGetVisit(runAllSold, runAllSold.RunId, "F2-N6", _cards, _relics, out var vAll, out _));
            foreach (var offer in vAll.Offers.ToArray())
                Assert.IsTrue(OfficialShopFlow.TryBuyOffer(runAllSold, runAllSold.RunId, "F2-N6", vAll.VisitId, vAll.Generation, offer.OfferId, _relics, out _, out _));
            Assert.IsFalse(OfficialShopFlow.TryRefresh(runAllSold, runAllSold.RunId, "F2-N6", vAll.VisitId, vAll.Generation, _cards, _relics, out _, out var noUnsoldSt));
            Assert.AreEqual(OfficialShopStatus.NoUnsoldSlotsToRefresh, noUnsoldSt);
            Assert.IsTrue(OfficialRelicEffects.ShopSealMakesRefreshFree(runAllSold), "미판매 슬롯 0이면 N08 한도를 소비하지 않는다");

            // 일반 유물 풀이 고갈된 상태에서도 미판매 카드·버프 슬롯의 N08 갱신은 실행되고 유물 슬롯은 빈 채 유지 (RD-17 N08)
            var runExhRef = NewOfficialRunAtShop("RUN-CHK03-EXH", 31306L, floor: 2, gold: 200);
            foreach (var rd in _relics.All.Where(r => r.Category == RelicCategory.Normal))
            {
                if (!runExhRef.HasRelic(rd.Id))
                    Assert.IsTrue(runExhRef.TryAcquireRelic(rd.Id, RelicAcquireChannel.Event, out _, out _, "EXH:" + rd.Id));
            }
            Assert.IsTrue(OfficialShopFlow.TryEnterOrGetVisit(runExhRef, runExhRef.RunId, "F2-N6", _cards, _relics, out var vExh, out _));
            Assert.IsFalse(vExh.Offers.Any(o => o.Kind == OfficialShopItemKind.Relic));
            Assert.IsTrue(OfficialShopFlow.TryRefresh(runExhRef, runExhRef.RunId, "F2-N6", vExh.VisitId, vExh.Generation, _cards, _relics, out var exhRefRes, out var exhRefOk));
            Assert.AreEqual(OfficialShopStatus.Ok, exhRefOk);
            Assert.AreEqual(1, exhRefRes.NewGeneration);
            Assert.IsFalse(vExh.Offers.Any(o => o.Kind == OfficialShopItemKind.Relic), "유물 고갈 시 빈 슬롯 유지");
            Assert.AreEqual("F2-N6", runExhRef.ShopSealUsedNodeId);
        }

        [Test]
        public void Check03_LegacyShopFlowFiveFloorMap_DoesNotConflictLegacyFreeRefreshWithShopSealN08()
        {
            // 공식 5층 맵 런(run.Map != null)에서 레거시 ShopFlow.Refresh 호출 시:
            // N08 미소유면 기본 무료·유료 갱신 우회 차단, N08 소유면 1회 무료 후 2회차 차단
            var runNoSeal = NewOfficialRunAtShop("RUN-LEG-NO", 31304L, floor: 2, gold: 50);
            runNoSeal.Relics.Remove(RelicIds.NormalShopSeal);
            Assert.IsTrue(ShopFlow.Enter(runNoSeal, _data));
            Assert.IsFalse(ShopFlow.Refresh(runNoSeal, _data), "공식 5층 맵 런에서는 N08 미소유 시 레거시 갱신 우회 차단");
            Assert.AreEqual(50, runNoSeal.Gold);

            var runSeal = NewOfficialRunAtShop("RUN-LEG-SEAL", 31305L, floor: 2, gold: 50);
            if (!runSeal.HasRelic(RelicIds.NormalShopSeal))
                Assert.IsTrue(runSeal.TryAcquireRelic(RelicIds.NormalShopSeal, RelicAcquireChannel.Event, out _, out _, "TEST:N08-LEG"));
            Assert.IsTrue(ShopFlow.Enter(runSeal, _data));
            Assert.IsTrue(ShopFlow.Refresh(runSeal, _data));
            Assert.AreEqual(50, runSeal.Gold, "N08 소유 시 1회 무료");
            Assert.AreEqual("F2-N6", runSeal.ShopSealUsedNodeId);
            Assert.IsFalse(ShopFlow.Refresh(runSeal, _data), "공식 5층 맵 런에서 동일 방문 2회차 유료 갱신 우회 차단");
            Assert.AreEqual(50, runSeal.Gold);
        }

        // =========================================================================
        // CHECK-04. 카드 제거(30G, 방문당 1회), 동명 인스턴스 구분, TOP 재획득 금지, 영구 덱 0 패배
        // =========================================================================

        [Test]
        public void Check04_CardRemoval_30GoldOncePerVisit_DistinctInstances_CancelAndInvalidRejected_AndTopKeyPreserved()
        {
            var run = NewOfficialRunAtShop("RUN-CHK04-REM", 31401L, floor: 4, gold: 100);
            // 3층 TOP 보상 수령 이력을 먼저 기록 (RD-12 R03)
            run.Floor = 3;
            run.StageIndex = 8; // F3-N9
            Assert.IsTrue(BattleRewards.TryGenerateOrGet(run, run.RunId, "F3-N9", BattleRewardKind.Boss, BattleOutcome.Victory, _cards, _relics, out var topOffer, out _));
            Assert.IsTrue(BattleRewards.TryConfirm(run, run.RunId, topOffer, cardIndex: 0, _relics, out _));
            int topInstanceId = topOffer.ClaimedCardInstanceId.Value;
            Assert.IsTrue(run.HasClaimedTopReward);

            // 4층 상점 진입
            run.Floor = 4;
            run.StageIndex = 5; // F4-N6
            run.Gold = 100;
            // 동명 카드 2개 추가하여 인스턴스 ID 구분 검증
            var dupA = run.AddCard("RD15_C_G01");
            var dupB = run.AddCard("RD15_C_G01");
            Assert.IsTrue(OfficialShopFlow.TryEnterOrGetVisit(run, run.RunId, "F4-N6", _cards, _relics, out var visit, out _));

            // 1) 없는 인스턴스 ID 거부
            int deckBefore = run.Deck.Count;
            Assert.IsFalse(OfficialShopFlow.TryRemoveCard(run, run.RunId, "F4-N6", visit.VisitId, 999999, out _, out var invSt));
            Assert.AreEqual(OfficialShopStatus.InvalidCardInstance, invSt);
            Assert.AreEqual(100, run.Gold);
            Assert.AreEqual(deckBefore, run.Deck.Count);
            Assert.IsFalse(visit.RemovalUsed);

            // 2) 취소 시 무변경
            Assert.IsFalse(OfficialShopFlow.TryRemoveCard(run, run.RunId, "F4-N6", visit.VisitId, dupA.InstanceId, out _, out var cancelSt, cancel: true));
            Assert.AreEqual(OfficialShopStatus.Cancelled, cancelSt);
            Assert.AreEqual(100, run.Gold);
            Assert.IsFalse(visit.RemovalUsed);

            // 3) 골드 부족(< 30G) 시 무변경
            run.Gold = 29;
            Assert.IsFalse(OfficialShopFlow.TryRemoveCard(run, run.RunId, "F4-N6", visit.VisitId, dupA.InstanceId, out _, out var lowGold));
            Assert.AreEqual(OfficialShopStatus.InsufficientGold, lowGold);
            Assert.AreEqual(29, run.Gold);
            Assert.AreEqual(deckBefore, run.Deck.Count);

            // 4) 동명 카드 중 dupA만 제거(30G) -> dupB 보존, 방문당 1회 소비
            run.Gold = 100;
            Assert.IsTrue(OfficialShopFlow.TryRemoveCard(run, run.RunId, "F4-N6", visit.VisitId, dupA.InstanceId, out var remRes, out var remOk));
            Assert.AreEqual(OfficialShopStatus.Ok, remOk);
            Assert.AreEqual(70, run.Gold);
            Assert.AreEqual(30, remRes.GoldSpent);
            Assert.IsTrue(visit.RemovalUsed);
            Assert.IsFalse(run.Deck.Any(c => c.InstanceId == dupA.InstanceId));
            Assert.IsTrue(run.Deck.Any(c => c.InstanceId == dupB.InstanceId), "동명 카드의 다른 인스턴스는 유지");

            // 5) 동일 방문 2회차 제거 거부 (갱신 후에도 방문당 1회 제한 유지)
            if (!run.HasRelic(RelicIds.NormalShopSeal))
                Assert.IsTrue(run.TryAcquireRelic(RelicIds.NormalShopSeal, RelicAcquireChannel.Event, out _, out _, "TEST:N08-REM"));
            Assert.IsTrue(OfficialShopFlow.TryRefresh(run, run.RunId, "F4-N6", visit.VisitId, visit.Generation, _cards, _relics, out _, out _));
            Assert.IsFalse(OfficialShopFlow.TryRemoveCard(run, run.RunId, "F4-N6", visit.VisitId, dupB.InstanceId, out _, out var limSt));
            Assert.AreEqual(OfficialShopStatus.RemovalLimitReached, limSt);
            Assert.AreEqual(70, run.Gold);

            // 6) 5층 새 상점에서 TOP 카드 제거 가능하며, 제거 후에도 HasClaimedTopReward 유지 (재획득 금지 보존)
            Assert.IsTrue(OfficialShopFlow.TryLeaveShop(run, run.RunId, "F4-N6", visit.VisitId, out _));
            Assert.IsTrue(RunProgression.TryCompleteNode(run, run.RunId, "F4-N6", out _));
            run.Floor = 5;
            run.StageIndex = 5; // F5-N6
            Assert.IsTrue(OfficialShopFlow.TryEnterOrGetVisit(run, run.RunId, "F5-N6", _cards, _relics, out var visitF5, out _));
            Assert.IsTrue(OfficialShopFlow.TryRemoveCard(run, run.RunId, "F5-N6", visitF5.VisitId, topInstanceId, out _, out var topRemOk));
            Assert.AreEqual(OfficialShopStatus.Ok, topRemOk);
            Assert.IsFalse(run.Deck.Any(c => c.InstanceId == topInstanceId));
            Assert.IsTrue(run.HasClaimedTopReward, "TOP 카드 영구 제거 후에도 TOP 획득 완료 키 유지 (RD-12 R03)");
        }

        [Test]
        public void Check04_LastPermanentCardRemoval_RequiresLethalConfirmation_ValidatesStaleRequest_AndDefeatsOnEmptyDeck()
        {
            var run = NewOfficialRunAtShop("RUN-CHK04-ZERO", 31402L, floor: 2, gold: 100);
            // 런 덱을 정확히 1장만 남긴다
            var lastCard = run.Deck[0];
            foreach (var c in run.Deck.Skip(1).ToArray())
                Assert.IsTrue(run.RemoveCard(c));
            Assert.AreEqual(1, run.Deck.Count);

            Assert.IsTrue(OfficialShopFlow.TryEnterOrGetVisit(run, run.RunId, "F2-N6", _cards, _relics, out var visit, out _));

            // 1) 치명적 제거 1차 요청(확인 미제출) -> NeedsLethalConfirmation, 상태 무변경
            Assert.IsFalse(OfficialShopFlow.TryRemoveCard(run, run.RunId, "F2-N6", visit.VisitId, lastCard.InstanceId, out var pending, out var needSt));
            Assert.AreEqual(OfficialShopStatus.NeedsLethalConfirmation, needSt);
            Assert.IsTrue(pending.NeedsLethalConfirmation);
            Assert.Greater(pending.ConfirmationGeneration, 0);
            Assert.AreEqual(100, run.Gold);
            Assert.AreEqual(1, run.Deck.Count);
            Assert.AreEqual(RunOutcome.InProgress, run.Outcome);
            Assert.IsFalse(visit.RemovalUsed);

            // 2) 잘못된(오래된) 확인 세대 및 중간 상태(골드) 변경 시 재검증 거부 -> 상태 무변경
            Assert.IsFalse(OfficialShopFlow.TryRemoveCard(run, run.RunId, "F2-N6", visit.VisitId, lastCard.InstanceId, out _, out var staleSt,
                confirmLethalRemoval: true, confirmationGeneration: pending.ConfirmationGeneration + 99));
            Assert.AreEqual(OfficialShopStatus.StaleConfirmation, staleSt);
            run.Gold = 80; // 중간 골드 변화로 스냅샷 불일치 유도
            Assert.IsFalse(OfficialShopFlow.TryRemoveCard(run, run.RunId, "F2-N6", visit.VisitId, lastCard.InstanceId, out _, out var snapChangedSt,
                confirmLethalRemoval: true, confirmationGeneration: pending.ConfirmationGeneration));
            Assert.AreEqual(OfficialShopStatus.StaleConfirmation, snapChangedSt);
            run.Gold = 100;
            Assert.AreEqual(1, run.Deck.Count);

            // 3) 확인 대기 취소 -> 상태 무변경, 대기 해제
            Assert.IsTrue(OfficialShopFlow.TryCancelPendingRemoval(run, run.RunId, "F2-N6", visit.VisitId, out var cancelOk));
            Assert.AreEqual(OfficialShopStatus.Cancelled, cancelOk);
            Assert.IsFalse(visit.HasPendingLethalRemoval);
            Assert.AreEqual(100, run.Gold);
            Assert.AreEqual(1, run.Deck.Count);

            // 4) 재요청 -> 유효 확인 -> 30G 차감·마지막 카드 제거·영구 덱 0장 즉시 패배 (롤백 없음)
            Assert.IsFalse(OfficialShopFlow.TryRemoveCard(run, run.RunId, "F2-N6", visit.VisitId, lastCard.InstanceId, out var pending2, out _));
            Assert.IsTrue(OfficialShopFlow.TryRemoveCard(run, run.RunId, "F2-N6", visit.VisitId, lastCard.InstanceId, out var finalRem, out var finalSt,
                confirmLethalRemoval: true, confirmationGeneration: pending2.ConfirmationGeneration));
            Assert.AreEqual(OfficialShopStatus.Ok, finalSt);
            Assert.IsTrue(finalRem.DefeatedByEmptyDeck);
            Assert.AreEqual(70, run.Gold, "확정된 30G 비용은 롤백하지 않는다 (RD-12 §6.4)");
            Assert.AreEqual(0, run.Deck.Count);
            Assert.IsTrue(visit.RemovalUsed);
            Assert.AreEqual(RunOutcome.Defeat, run.Outcome);
            Assert.IsFalse(string.IsNullOrEmpty(run.EmptyDeckDefeatCauseKey));

            // 5) 패배 이후 추가 구매·갱신·제거·종료·노드 완료 전면 금지
            var anyOffer = visit.Offers[0];
            Assert.IsFalse(OfficialShopFlow.TryBuyOffer(run, run.RunId, "F2-N6", visit.VisitId, visit.Generation, anyOffer.OfferId, _relics, out _, out var postBuy));
            Assert.AreEqual(OfficialShopStatus.RunNotInProgress, postBuy);
            Assert.IsFalse(OfficialShopFlow.TryRefresh(run, run.RunId, "F2-N6", visit.VisitId, visit.Generation, _cards, _relics, out _, out var postRef));
            Assert.AreEqual(OfficialShopStatus.RunNotInProgress, postRef);
            Assert.IsFalse(OfficialShopFlow.TryLeaveShop(run, run.RunId, "F2-N6", visit.VisitId, out var postLeave));
            Assert.AreEqual(OfficialShopStatus.RunNotInProgress, postLeave);
            Assert.IsFalse(RunProgression.TryCompleteNode(run, run.RunId, "F2-N6", out var postComplete));
            Assert.AreEqual(NodeCompleteStatus.RunNotInProgress, postComplete.Status);
        }

        // =========================================================================
        // CHECK-05. 상점 노드 판정, 재진입, 종료(①)와 완료(②) 분리, 중복 방지
        // =========================================================================

        [Test]
        public void Check05_ShopNodeValidation_ReentryPreservation_LeaveStep1AndCompleteStep2_NoDuplicateCompletion()
        {
            var run = NewOfficialRunAtShop("RUN-CHK05", 31501L, floor: 2, gold: 100);

            // 1) 상점이 아닌 노드 거부 (1층 N6은 상점 아님, 2층 N1 전투/N5 정예/N8 휴식/N9 보스 모두 거부)
            run.Floor = 1;
            run.StageIndex = 5; // F1-N6 (Event or Rest, never Shop)
            Assert.IsFalse(OfficialShopFlow.IsOfficialShopNode(run, "F1-N6"));
            Assert.IsFalse(OfficialShopFlow.TryEnterOrGetVisit(run, run.RunId, "F1-N6", _cards, _relics, out _, out var f1St));
            Assert.AreEqual(OfficialShopStatus.InvalidNodeKind, f1St);

            run.Floor = 2;
            run.StageIndex = 0; // F2-N1 (Battle)
            Assert.IsFalse(OfficialShopFlow.TryEnterOrGetVisit(run, run.RunId, "F2-N1", _cards, _relics, out _, out var batSt));
            Assert.AreEqual(OfficialShopStatus.InvalidNodeKind, batSt);

            // 2) 기존 버프 1개를 앞 노드에서 보유한 상태로 F2-N6 상점 진입
            var priorRng = new BattleRandom(999);
            run.StageIndex = 4; // F2-N5
            Assert.IsTrue(RunPersistentEffects.TryAcquireNodeBuff(run, NodeBuffIds.AllyAtk, priorRng, out var priorBuff, out _));
            int priorRemainingBefore = priorBuff.RemainingNodes;

            run.StageIndex = 5; // F2-N6 (Shop)
            Assert.IsTrue(OfficialShopFlow.IsOfficialShopNode(run, "F2-N6"));
            Assert.IsTrue(OfficialShopFlow.TryEnterOrGetVisit(run, run.RunId, "F2-N6", _cards, _relics, out var visit, out _));

            // 3) 상점에서 버프 구매 후 종료① -> 완료② 전에는 이동 금지, 완료② 시 기존 버프만 1 차감·신규 상점 버프는 미차감
            var shopBuffOffer = visit.Offers.First(o => o.Kind == OfficialShopItemKind.NodeBuff);
            Assert.IsTrue(OfficialShopFlow.TryBuyOffer(run, run.RunId, "F2-N6", visit.VisitId, visit.Generation, shopBuffOffer.OfferId, _relics, out var boughtBuff, out _));
            int newBuffInitialRemaining = boughtBuff.AcquiredNodeBuff.RemainingNodes;

            // 종료 전 노드 완료② 거부 (EffectNotConfirmed)
            Assert.IsFalse(RunProgression.TryCompleteNode(run, run.RunId, "F2-N6", out var beforeLeave));
            Assert.AreEqual(NodeCompleteStatus.EffectNotConfirmed, beforeLeave.Status);

            // 상점 종료① -> 효과① 기록, 자동 노드 완료 없음
            Assert.IsTrue(OfficialShopFlow.TryLeaveShop(run, run.RunId, "F2-N6", visit.VisitId, out var leaveOk));
            Assert.AreEqual(OfficialShopStatus.Ok, leaveOk);
            Assert.IsTrue(visit.Closed);
            Assert.IsTrue(run.HasConfirmedNodeEffect("F2-N6"));
            Assert.AreEqual("F2-N6", run.CurrentNodeId);

            // 종료된 상점 중복 종료 및 재거래 거부
            Assert.IsFalse(OfficialShopFlow.TryLeaveShop(run, run.RunId, "F2-N6", visit.VisitId, out var dupLeave));
            Assert.AreEqual(OfficialShopStatus.VisitAlreadyClosed, dupLeave);
            Assert.IsFalse(OfficialShopFlow.TryEnterOrGetVisit(run, run.RunId, "F2-N6", _cards, _relics, out _, out var reentryClosed));
            Assert.AreEqual(OfficialShopStatus.VisitAlreadyClosed, reentryClosed);

            // 노드 완료② -> F2-N7 진입, 기존 버프 1 차감, 상점 신규 버프는 차감 제외 (RD-12 §6.2·§6.3)
            Assert.IsTrue(RunProgression.TryCompleteNode(run, run.RunId, "F2-N6", out var comp));
            Assert.AreEqual(NodeCompleteStatus.Ok, comp.Status);
            Assert.AreEqual("F2-N7", run.CurrentNodeId);
            Assert.AreEqual(Math.Max(0, priorRemainingBefore - 1), priorBuff.RemainingNodes);
            Assert.AreEqual(newBuffInitialRemaining, boughtBuff.AcquiredNodeBuff.RemainingNodes, "해당 상점 신규 버프는 상점 노드 완료에서 차감 제외");

            // 완료된 상점 노드 재진입 및 HP 0 거래 거부
            Assert.IsFalse(OfficialShopFlow.TryEnterOrGetVisit(run, run.RunId, "F2-N6", _cards, _relics, out _, out var doneSt));
            Assert.AreEqual(OfficialShopStatus.NodeAlreadyCompleted, doneSt);

            var runZeroHp = NewOfficialRunAtShop("RUN-CHK05-HP0", 31502L, floor: 2, gold: 100);
            runZeroHp.CurrentHp = 0;
            Assert.IsFalse(OfficialShopFlow.TryEnterOrGetVisit(runZeroHp, runZeroHp.RunId, "F2-N6", _cards, _relics, out _, out var hp0St));
            Assert.AreEqual(OfficialShopStatus.RunNotInProgress, hp0St);
        }

        // =========================================================================
        // CHECK-06. RP-06-F83 소비형 아이템 제외 및 구매 없이 떠나기
        // =========================================================================

        [Test]
        public void Check06_NoConsumablesInOfficialShop_AndLeaveWithoutPurchaseSucceeds()
        {
            // RP-06-F83: 공식 상점 품목 열거형에 소비형 아이템 미포함
            var allKinds = Enum.GetNames(typeof(OfficialShopItemKind));
            CollectionAssert.AreEquivalent(new[] { "Card", "Relic", "NodeBuff" }, allKinds);
            Assert.IsFalse(allKinds.Any(n => n.IndexOf("Consumable", StringComparison.OrdinalIgnoreCase) >= 0));

            // 2~5층 전 층 상점에서 소비형 상품 0건 + 구매 없이 떠나기 후 정상 노드 완료②
            for (int floor = 2; floor <= 5; floor++)
            {
                var run = NewOfficialRunAtShop($"RUN-CHK06-F{floor}", 31600L + floor, floor: floor, gold: 0);
                string nodeId = $"F{floor}-N6";
                Assert.IsTrue(OfficialShopFlow.TryEnterOrGetVisit(run, run.RunId, nodeId, _cards, _relics, out var visit, out _));
                Assert.IsTrue(visit.Offers.All(o => o.Kind == OfficialShopItemKind.Card || o.Kind == OfficialShopItemKind.Relic || o.Kind == OfficialShopItemKind.NodeBuff));
                Assert.AreEqual(0, run.Consumables.Count);

                Assert.IsTrue(OfficialShopFlow.TryLeaveShop(run, run.RunId, nodeId, visit.VisitId, out _));
                Assert.IsTrue(RunProgression.TryCompleteNode(run, run.RunId, nodeId, out var res));
                Assert.AreEqual(NodeCompleteStatus.Ok, res.Status);
                Assert.AreEqual($"F{floor}-N7", run.CurrentNodeId);
            }
        }

        // =========================================================================
        // PM-CHECK-01 ~ PM-CHECK-04 집중 검증 및 확정 결함 회귀
        // =========================================================================

        [Test]
        public void PmCheck01_LethalRemovalConfirm_BlocksDeckGrowthOtherCardCancelAndWrongGeneration_WithoutFallbackToNormalRemoval()
        {
            var run = NewOfficialRunAtShop("RUN-PM01", 31801L, floor: 2, gold: 200);
            var cardA = run.Deck[0];
            foreach (var c in run.Deck.Skip(1).ToArray()) Assert.IsTrue(run.RemoveCard(c));
            Assert.AreEqual(1, run.Deck.Count);

            Assert.IsTrue(OfficialShopFlow.TryEnterOrGetVisit(run, run.RunId, "F2-N6", _cards, _relics, out var visit, out _));

            // 1) 1차 치명 제거 요청 -> 확인 세대 발급
            Assert.IsFalse(OfficialShopFlow.TryRemoveCard(run, run.RunId, "F2-N6", visit.VisitId, cardA.InstanceId, out var p1, out var st1));
            Assert.AreEqual(OfficialShopStatus.NeedsLethalConfirmation, st1);

            // 2) 확인 요청 이후 덱이 1장 -> 2장(비치명)으로 변경된 상태에서 이전 확인 세대 재제출 -> 거부(일반 제거 전환 금지!)
            var cardB = run.AddCard("RD15_C_G01");
            Assert.AreEqual(2, run.Deck.Count);
            Assert.IsFalse(OfficialShopFlow.TryRemoveCard(run, run.RunId, "F2-N6", visit.VisitId, cardA.InstanceId, out _, out var grewSt,
                confirmLethalRemoval: true, confirmationGeneration: p1.ConfirmationGeneration));
            Assert.AreEqual(OfficialShopStatus.StaleConfirmation, grewSt, "덱이 2장 이상으로 변경되면 이전 치명 확인 요청을 거부해야 한다");
            Assert.AreEqual(2, run.Deck.Count);
            Assert.AreEqual(200, run.Gold);
            Assert.IsFalse(visit.RemovalUsed);

            // 3) 기존 확인 세대를 다른 카드(cardB)에 적용 시도 -> 거부
            Assert.IsFalse(OfficialShopFlow.TryRemoveCard(run, run.RunId, "F2-N6", visit.VisitId, cardB.InstanceId, out _, out var otherCardSt,
                confirmLethalRemoval: true, confirmationGeneration: p1.ConfirmationGeneration));
            Assert.AreEqual(OfficialShopStatus.StaleConfirmation, otherCardSt);
            Assert.AreEqual(2, run.Deck.Count);

            // 4) confirmLethalRemoval: true + 세대 0 또는 confirmLethalRemoval: false + 세대 > 0 -> 일반 제거로 자동 전환 금지
            Assert.IsFalse(OfficialShopFlow.TryRemoveCard(run, run.RunId, "F2-N6", visit.VisitId, cardB.InstanceId, out _, out var zeroGenSt,
                confirmLethalRemoval: true, confirmationGeneration: 0));
            Assert.AreEqual(OfficialShopStatus.StaleConfirmation, zeroGenSt);
            Assert.IsFalse(OfficialShopFlow.TryRemoveCard(run, run.RunId, "F2-N6", visit.VisitId, cardB.InstanceId, out _, out var strayGenSt,
                confirmLethalRemoval: false, confirmationGeneration: p1.ConfirmationGeneration));
            Assert.AreEqual(OfficialShopStatus.StaleConfirmation, strayGenSt);
            Assert.AreEqual(2, run.Deck.Count);
            Assert.AreEqual(200, run.Gold);

            // 5) 덱 수량(1장)은 같지만 카드 인스턴스가 교체된 경우(덱 구성 변경) -> 거부
            Assert.IsTrue(run.RemoveCard(cardA));
            Assert.AreEqual(1, run.Deck.Count);
            Assert.IsFalse(OfficialShopFlow.TryRemoveCard(run, run.RunId, "F2-N6", visit.VisitId, cardB.InstanceId, out _, out var swappedSt,
                confirmLethalRemoval: true, confirmationGeneration: p1.ConfirmationGeneration));
            Assert.AreEqual(OfficialShopStatus.StaleConfirmation, swappedSt);

            // 6) 취소 및 상품 구매(확인 무효화 거래) 이후 이전 확인 세대 재제출 -> 거부
            Assert.IsFalse(OfficialShopFlow.TryRemoveCard(run, run.RunId, "F2-N6", visit.VisitId, cardB.InstanceId, out var p2, out _));
            Assert.IsTrue(OfficialShopFlow.TryCancelPendingRemoval(run, run.RunId, "F2-N6", visit.VisitId, out _));
            Assert.IsFalse(OfficialShopFlow.TryRemoveCard(run, run.RunId, "F2-N6", visit.VisitId, cardB.InstanceId, out _, out var afterCancelSt,
                confirmLethalRemoval: true, confirmationGeneration: p2.ConfirmationGeneration));
            Assert.AreEqual(OfficialShopStatus.StaleConfirmation, afterCancelSt);

            // 재요청 후 카드 구매(덱 2장 + 확인 무효화) -> 이전 확인 세대 거부, 이후 정상 비치명 일반 제거는 허용
            Assert.IsFalse(OfficialShopFlow.TryRemoveCard(run, run.RunId, "F2-N6", visit.VisitId, cardB.InstanceId, out var p3, out _));
            var cardOffer = visit.Offers.First(o => o.Kind == OfficialShopItemKind.Card);
            Assert.IsTrue(OfficialShopFlow.TryBuyOffer(run, run.RunId, "F2-N6", visit.VisitId, visit.Generation, cardOffer.OfferId, _relics, out _, out _));
            Assert.IsFalse(OfficialShopFlow.TryRemoveCard(run, run.RunId, "F2-N6", visit.VisitId, cardB.InstanceId, out _, out var afterBuySt,
                confirmLethalRemoval: true, confirmationGeneration: p3.ConfirmationGeneration));
            Assert.AreEqual(OfficialShopStatus.StaleConfirmation, afterBuySt);

            // 정상 비치명 일반 제거(confirmLethalRemoval: false, confirmationGeneration: 0) 성공
            int goldBeforeNormalRem = run.Gold;
            Assert.IsTrue(OfficialShopFlow.TryRemoveCard(run, run.RunId, "F2-N6", visit.VisitId, cardB.InstanceId, out var normRem, out var normSt));
            Assert.AreEqual(OfficialShopStatus.Ok, normSt);
            Assert.IsFalse(normRem.DefeatedByEmptyDeck);
            Assert.AreEqual(goldBeforeNormalRem - 30, run.Gold);
            Assert.AreEqual(1, run.Deck.Count);
        }

        [Test]
        public void PmCheck02_BuffPurchaseFailure_PreservesGoldStateSaltAndNodeBuffRngStreamCreation()
        {
            var run = NewOfficialRunAtShop("RUN-PM02", 31802L, floor: 2, gold: 20);
            var streams = run.EnsureRngStreams();
            var nbKey0 = RngStreamKey.ForNodeBuff(2, 5, 0);
            Assert.IsTrue(OfficialShopFlow.TryEnterOrGetVisit(run, run.RunId, "F2-N6", _cards, _relics, out var visit, out _));
            var buffOffer = visit.Offers.First(o => o.Kind == OfficialShopItemKind.NodeBuff);

            // 1) 골드 부족 실패 -> NodeBuff RNG 스트림 미생성, 상태 무변경
            Assert.IsFalse(OfficialShopFlow.TryBuyOffer(run, run.RunId, "F2-N6", visit.VisitId, visit.Generation, buffOffer.OfferId, _relics, out _, out var lowGold));
            Assert.AreEqual(OfficialShopStatus.InsufficientGold, lowGold);
            Assert.IsFalse(streams.HasStream(nbKey0));
            Assert.AreEqual(0, visit.NextBuffDurationSalt);
            Assert.AreEqual(20, run.Gold);

            // 2) 종료된 런에서 버프 구매 실패 -> NodeBuff RNG 스트림 미생성
            var endedRun = NewOfficialRunAtShop("RUN-PM02-END", 31803L, floor: 2, gold: 100);
            Assert.IsTrue(OfficialShopFlow.TryEnterOrGetVisit(endedRun, endedRun.RunId, "F2-N6", _cards, _relics, out var endVisit, out _));
            var endBuffOffer = endVisit.Offers.First(o => o.Kind == OfficialShopItemKind.NodeBuff);
            RunFlow.Forfeit(endedRun);
            Assert.IsFalse(OfficialShopFlow.TryBuyOffer(endedRun, endedRun.RunId, "F2-N6", endVisit.VisitId, endVisit.Generation, endBuffOffer.OfferId, _relics, out _, out var endSt));
            Assert.AreEqual(OfficialShopStatus.RunNotInProgress, endSt);
            Assert.IsFalse(endedRun.EnsureRngStreams().HasStream(nbKey0));
            Assert.AreEqual(0, endVisit.NextBuffDurationSalt);

            // 3) 중복 거래 키 차단 -> NodeBuff RNG 스트림 미생성
            run.Gold = 100;
            string txKey = $"ShopBuy:{buffOffer.OfferId}";
            run.MarkShopTransactionConfirmed(txKey);
            Assert.IsFalse(OfficialShopFlow.TryBuyOffer(run, run.RunId, "F2-N6", visit.VisitId, visit.Generation, buffOffer.OfferId, _relics, out _, out var dupTxSt));
            Assert.AreEqual(OfficialShopStatus.DuplicateTransaction, dupTxSt);
            Assert.IsFalse(streams.HasStream(nbKey0));
            Assert.AreEqual(0, visit.NextBuffDurationSalt);
            Assert.AreEqual(100, run.Gold);

            // 4) 정상 버프 구매 시 공식 NodeBuff 스트림 생성·소비 및 70/25/5 수명 범위 확인
            var okRun = NewOfficialRunAtShop("RUN-PM02-OK", 31804L, floor: 2, gold: 100);
            Assert.IsTrue(OfficialShopFlow.TryEnterOrGetVisit(okRun, okRun.RunId, "F2-N6", _cards, _relics, out var okVisit, out _));
            var okBuffOffer = okVisit.Offers.First(o => o.Kind == OfficialShopItemKind.NodeBuff);
            Assert.IsFalse(okRun.EnsureRngStreams().HasStream(nbKey0));
            Assert.IsTrue(OfficialShopFlow.TryBuyOffer(okRun, okRun.RunId, "F2-N6", okVisit.VisitId, okVisit.Generation, okBuffOffer.OfferId, _relics, out var okBuy, out _));
            Assert.IsTrue(okRun.EnsureRngStreams().HasStream(nbKey0));
            Assert.AreEqual(1L, okRun.EnsureRngStreams().ConsumedCountOf(nbKey0));
            Assert.AreEqual(1, okVisit.NextBuffDurationSalt);
            Assert.AreEqual(75, okRun.Gold);
            Assert.IsTrue(okBuy.AcquiredNodeBuff.RemainingNodes >= 1 && okBuy.AcquiredNodeBuff.RemainingNodes <= 3);
        }

        [Test]
        public void PmCheck03_OfficialAndLegacyShopMutualExclusion_BlocksCrossRemovalConsumableRefreshAndPostLeaveBypass()
        {
            // 1) 공식 상점 진입 + 카드 제거 이후 레거시 ShopFlow 우회 진입·구매·제거·갱신·종료 전부 차단
            var run1 = NewOfficialRunAtShop("RUN-PM03-A", 31805L, floor: 2, gold: 300);
            Assert.IsTrue(OfficialShopFlow.TryEnterOrGetVisit(run1, run1.RunId, "F2-N6", _cards, _relics, out var v1, out _));
            Assert.IsTrue(OfficialShopFlow.TryRemoveCard(run1, run1.RunId, "F2-N6", v1.VisitId, run1.Deck[0].InstanceId, out _, out _));

            Assert.IsFalse(ShopFlow.Enter(run1, _data), "공식 상점이 열린 노드에서 레거시 상점 중복 진입 금지");
            Assert.IsEmpty(ShopFlow.Offers(run1, _data));
            Assert.IsFalse(ShopFlow.RemoveCard(run1, _data, run1.Deck[0].InstanceId));
            Assert.IsFalse(ShopFlow.Refresh(run1, _data));
            Assert.IsFalse(ShopFlow.Leave(run1));

            // 공식 상점 종료 이후에도 레거시 상점 진입·거래 차단
            Assert.IsTrue(OfficialShopFlow.TryLeaveShop(run1, run1.RunId, "F2-N6", v1.VisitId, out _));
            Assert.IsFalse(ShopFlow.Enter(run1, _data), "공식 상점 종료 이후 레거시 상점 진입 금지");

            // 2) 공식 5층 맵 런에서 레거시 ShopFlow 직접 진입 시: 소비형 상품 0, ConsumableFlow 차단, 기본/유료 갱신 차단, 제거 1회 제한, 공식 상점 중복 진입 차단
            var run2 = NewOfficialRunAtShop("RUN-PM03-B", 31806L, floor: 2, gold: 300);
            run2.Relics.Remove(RelicIds.NormalShopSeal);
            Assert.IsTrue(ShopFlow.Enter(run2, _data));
            Assert.IsFalse(OfficialShopFlow.TryEnterOrGetVisit(run2, run2.RunId, "F2-N6", _cards, _relics, out _, out var crossSt),
                "레거시 상점이 열린 노드에서 공식 상점 중복 진입 금지");
            Assert.AreEqual(OfficialShopStatus.VisitAlreadyClosed, crossSt);

            var legacyOffers = ShopFlow.Offers(run2, _data);
            Assert.IsFalse(legacyOffers.Any(o => o.Kind == ShopItemKind.Consumable), "공식 5층 맵 런은 레거시 상점에서도 소비형 상품 미생성 (RP-06-F83)");
            Assert.IsFalse(ShopFlow.Buy(run2, _data, ShopFlow.ConsumableSlot), "공식 5층 맵 런 소비형 구매 차단");
            Assert.IsFalse(ShopFlow.Refresh(run2, _data), "공식 5층 맵 런은 N08 미소유 시 레거시 갱신도 차단");

            // 레거시 카드 제거 1회 성공 후 2회차 거부 (방문당 1회 제한 공유)
            Assert.IsTrue(ShopFlow.RemoveCard(run2, _data, run2.Deck[0].InstanceId));
            Assert.IsFalse(ShopFlow.RemoveCard(run2, _data, run2.Deck[0].InstanceId), "공식 5층 맵 런은 레거시 경로에서도 방문당 제거 1회 제한");

            // 레거시 상점 종료 후 공식 상점 거래 차단
            Assert.IsTrue(ShopFlow.Leave(run2));
            Assert.IsFalse(OfficialShopFlow.TryEnterOrGetVisit(run2, run2.RunId, "F2-N6", _cards, _relics, out _, out var postLegSt));
            Assert.AreEqual(OfficialShopStatus.NodeAlreadyCompleted, postLegSt);

            // 공식 5층 맵 런 ConsumableFlow.Use 차단
            var run3 = NewOfficialRunAtShop("RUN-PM03-CON", 31807L, floor: 2, gold: 100);
            run3.CurrentHp = 50;
            run3.Consumables.Add(_data.Shop.Consumables.Keys.First());
            Assert.IsFalse(ConsumableFlow.Use(run3, _data, 0, null), "공식 5층 맵 런은 소비형 아이템 사용 차단 (RP-06-F83)");
            Assert.AreEqual(50, run3.CurrentHp);
        }

        [Test]
        public void PmCheck04_PartialCardPool1To2Allowed_ZeroCardsRejected_AndAllPresentOffersSoldBlocksRefreshWithoutConsumingSealOrRng()
        {
            // 1) 적격 공통 카드 0장 -> InvalidCatalogData 거부 (RNG 0)
            var zeroCardCatalog = new RewardCardCatalog();
            zeroCardCatalog.Add(new RewardCardDefinition("RD15_C_NEC_M01", "NEC", RewardCardScope.ClassObtainable));
            var runZero = NewOfficialRunAtShop("RUN-PM04-ZERO", 31808L, floor: 2, gold: 200);
            Assert.IsFalse(OfficialShopFlow.TryEnterOrGetVisit(runZero, runZero.RunId, "F2-N6", zeroCardCatalog, _relics, out _, out var zeroSt));
            Assert.AreEqual(OfficialShopStatus.InvalidCatalogData, zeroSt);
            Assert.IsFalse(runZero.EnsureRngStreams().HasStream(RngStreamKey.ForShop(2, 5, 0)));

            // 2) 적격 공통 카드 2장 -> 실제 적격 수(2장)만 채우고 빈 슬롯 허용 (타 유형·중복·TOP 미삽입, RD-12 §6.1)
            var twoCardCatalog = new RewardCardCatalog();
            twoCardCatalog.Add(new RewardCardDefinition("RD15_C_G01", "COM", RewardCardScope.CommonObtainable));
            twoCardCatalog.Add(new RewardCardDefinition("RD15_C_G02", "COM", RewardCardScope.CommonObtainable));
            twoCardCatalog.Add(new RewardCardDefinition("RD15_C_NEC_M01", "NEC", RewardCardScope.ClassObtainable));
            var runTwo = NewOfficialRunAtShop("RUN-PM04-TWO", 31809L, floor: 2, gold: 500);
            if (!runTwo.HasRelic(RelicIds.NormalShopSeal))
                Assert.IsTrue(runTwo.TryAcquireRelic(RelicIds.NormalShopSeal, RelicAcquireChannel.Event, out _, out _, "TEST:PM04-N08"));

            Assert.IsTrue(OfficialShopFlow.TryEnterOrGetVisit(runTwo, runTwo.RunId, "F2-N6", twoCardCatalog, _relics, out var vTwo, out _));
            Assert.AreEqual(2, vTwo.Offers.Count(o => o.Kind == OfficialShopItemKind.Card));
            Assert.AreEqual(4, vTwo.Offers.Count, "카드2 + 유물1 + 버프1 = 4슬롯 (빈 카드 슬롯에 타 유형 자동 삽입 금지)");

            // 3) 생성된 4개 상품을 모두 구매(실제 미판매 상품 0개)한 뒤 N08 갱신 시도 -> NoUnsoldSlotsToRefresh, 혜택·세대·RNG 미소비
            foreach (var offer in vTwo.Offers.ToArray())
                Assert.IsTrue(OfficialShopFlow.TryBuyOffer(runTwo, runTwo.RunId, "F2-N6", vTwo.VisitId, vTwo.Generation, offer.OfferId, _relics, out _, out _));

            Assert.IsFalse(OfficialShopFlow.TryRefresh(runTwo, runTwo.RunId, "F2-N6", vTwo.VisitId, vTwo.Generation, twoCardCatalog, _relics, out _, out var noUnsoldSt));
            Assert.AreEqual(OfficialShopStatus.NoUnsoldSlotsToRefresh, noUnsoldSt, "실제 미판매 상품이 0개면 빈 슬롯을 갱신 대상으로 삼지 않고 NoUnsoldSlotsToRefresh를 반환해야 한다");
            Assert.AreEqual(0, vTwo.Generation);
            Assert.IsTrue(OfficialRelicEffects.ShopSealMakesRefreshFree(runTwo));
            Assert.IsFalse(runTwo.EnsureRngStreams().HasStream(RngStreamKey.ForShop(2, 5, 1)));
        }
    }
}
