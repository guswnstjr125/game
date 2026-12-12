using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-030A (#178) 카드·골드·회복·TOP 보상 공식 계약 테스트
    /// (`RP-06` F68~76·F87·F113, `RP-02` F31, `RD-07` Y06, `RD-11` P03·F01~F03, `RD-12` §§2~5 R01~R03·A-08·S01~S02·L01~L03).
    /// CHECK-01 ~ CHECK-05 전 항목을 검증한다.
    /// </summary>
    [Category("IMP-030A")]
    public class Imp030aBattleRewardsContractTests
    {
        private RelicCatalog _relics;
        private RewardCardCatalog _cards;
        private GameDataLoadResult _data;

        [SetUp]
        public void SetUp()
        {
            _relics = RelicCatalog.CreateOfficial();
            _cards = BuildTestCardCatalog();
            _data = GameDataLoader.Load(StageOneBattleSim.Data());
        }

        private static RewardCardCatalog BuildTestCardCatalog()
        {
            var cat = new RewardCardCatalog();

            // NEC 획득 가능 클래스 카드 + A-08 전용 시작 스킬 + 제외 범주(시작 몬스터/공통 시작/전투 생성/융합/진화/저주)
            cat.Add(new RewardCardDefinition("RD15_C_NEC_SS01", "NEC", RewardCardScope.ClassStartSkill)); // A-08 허용
            cat.Add(new RewardCardDefinition("RD15_C_NEC_M01", "NEC", RewardCardScope.ClassObtainable));
            cat.Add(new RewardCardDefinition("RD15_C_NEC_M02", "NEC", RewardCardScope.ClassObtainable));
            cat.Add(new RewardCardDefinition("RD15_C_NEC_S01", "NEC", RewardCardScope.ClassObtainable));
            cat.Add(new RewardCardDefinition("RD15_C_NEC_S02", "NEC", RewardCardScope.ClassObtainable));
            cat.Add(new RewardCardDefinition("RD15_C_NEC_SM01", "NEC", RewardCardScope.BasicStartMonster)); // 제외
            cat.Add(new RewardCardDefinition("RD15_C_COM_BASE", "COM", RewardCardScope.CommonStartCard));   // 제외
            cat.Add(new RewardCardDefinition("RD15_C_GEN_TOK", "NEC", RewardCardScope.BattleGenerated));    // 제외
            cat.Add(new RewardCardDefinition("RD15_C_FUS_RES", "NEC", RewardCardScope.FusionResult));       // 제외
            cat.Add(new RewardCardDefinition("RD15_C_EVO_RES", "NEC", RewardCardScope.EvolutionResult));    // 제외
            cat.Add(new RewardCardDefinition("CUR_001", "COM", RewardCardScope.Curse));                     // 제외

            // 타 클래스(ELE) 획득 가능 카드 (NEC 런에 혼입 금지)
            cat.Add(new RewardCardDefinition("RD15_C_ELE_M01", "ELE", RewardCardScope.ClassObtainable));
            cat.Add(new RewardCardDefinition("RD15_C_ELE_M02", "ELE", RewardCardScope.ClassObtainable));
            cat.Add(new RewardCardDefinition("RD15_C_ELE_S01", "ELE", RewardCardScope.ClassObtainable));

            // 공통 보스·상점 카드 (1·2·4층 보스 보상 전용)
            cat.Add(new RewardCardDefinition("RD15_C_G01", "COM", RewardCardScope.CommonObtainable));
            cat.Add(new RewardCardDefinition("RD15_C_G02", "COM", RewardCardScope.CommonObtainable));
            cat.Add(new RewardCardDefinition("RD15_C_G03", "COM", RewardCardScope.CommonObtainable));
            cat.Add(new RewardCardDefinition("RD15_C_G04", "COM", RewardCardScope.CommonObtainable));
            cat.Add(new RewardCardDefinition("RD15_C_G05", "COM", RewardCardScope.CommonObtainable));

            // 3층 TOP 몬스터 (클래스별 정식 3종, RD-18 부록)
            foreach (var id in OfficialTopCardIds.Nec)
                cat.Add(new RewardCardDefinition(id, "NEC", RewardCardScope.TopMonster));
            foreach (var id in OfficialTopCardIds.Ele)
                cat.Add(new RewardCardDefinition(id, "ELE", RewardCardScope.TopMonster));
            foreach (var id in OfficialTopCardIds.Bea)
                cat.Add(new RewardCardDefinition(id, "BEA", RewardCardScope.TopMonster));
            foreach (var id in OfficialTopCardIds.Hol)
                cat.Add(new RewardCardDefinition(id, "HOL", RewardCardScope.TopMonster));

            return cat;
        }

        private static RunState NewFiveFloorRun(string runId = "RUN-030A", long seed = 3012026L, string startClass = "NEC")
        {
            var meta = MetaSaveDTO.New();
            meta.UnlockedClasses.Add("ELE");
            meta.UnlockedClasses.Add("BEA");
            meta.UnlockedClasses.Add("HOL");
            var profile = RunStartProfile.FromMeta(meta);
            var res = ClassSelectionFlow.TryStartNewRun(runId, seed, startClass, profile);
            Assert.IsTrue(res.Started);
            return res.Run;
        }

        // =========================================================================
        // CHECK-01. 보상 분기, 층별 골드 기준(40/60/80/100/120), 승리 회복, F5 보상 없음
        // =========================================================================

        [Test]
        public void Check01_FloorGoldSupplyAndBattleBranches_MatchOfficialRd12_AndFinalBossHasNoReward()
        {
            // 층별 기본 공급: F1 40 / F2 60 / F3 80 / F4 100 / F5 120 (일반 3회 + 정예 1회, 총 400G)
            int[] expectedFloorSupply = { 40, 60, 80, 100, 120 };
            int[] expectedNormal = { 8, 12, 16, 20, 24 };
            int[] expectedElite = { 16, 24, 32, 40, 48 };
            int totalSupply = 0;

            for (int f = 1; f <= 5; f++)
            {
                Assert.AreEqual(expectedNormal[f - 1], BattleRewardEconomy.GoldFor(BattleRewardKind.Normal, f));
                Assert.AreEqual(expectedElite[f - 1], BattleRewardEconomy.GoldFor(BattleRewardKind.Elite, f));
                Assert.AreEqual(0, BattleRewardEconomy.GoldFor(BattleRewardKind.Boss, f), $"F{f} 보스 별도 골드 0G");
                int supply = BattleRewardEconomy.FloorBaselineSupply(f);
                Assert.AreEqual(expectedFloorSupply[f - 1], supply);
                Assert.AreEqual(3 * expectedNormal[f - 1] + expectedElite[f - 1], supply);
                totalSupply += supply;

                Assert.AreEqual(3, BattleRewardEconomy.VictoryHealRequestFor(BattleRewardKind.Normal, f));
                Assert.AreEqual(3, BattleRewardEconomy.VictoryHealRequestFor(BattleRewardKind.Elite, f));
                Assert.AreEqual(0, BattleRewardEconomy.VictoryHealRequestFor(BattleRewardKind.Boss, f));
            }
            Assert.AreEqual(400, totalSupply, "5층 기본 전투 골드 공급 합계 400G (RD-12 §5)");

            // 일반 전투: 클래스 카드 3후보, 유물 없음, 골드 8G, 승리 회복 3 HP (결손 2 -> 실제 2, 초과 1)
            var run = NewFiveFloorRun("RUN-CHK01-N", 30101L);
            run.CurrentHp = 78; // 78/80
            Assert.IsTrue(BattleRewards.TryGenerateOrGet(run, run.RunId, "F1-N1", BattleRewardKind.Normal, BattleOutcome.Victory, _cards, _relics, out var normalOffer, out var ns));
            Assert.AreEqual(BattleRewardStatus.Ok, ns);
            Assert.AreEqual(8, normalOffer.Gold);
            Assert.AreEqual(3, normalOffer.VictoryHealRequested);
            Assert.AreEqual(3, normalOffer.CardChoices.Count);
            Assert.IsNull(normalOffer.RelicOfferId);
            Assert.IsTrue(normalOffer.CanSkipCard);

            Assert.IsTrue(BattleRewards.TryConfirm(run, run.RunId, normalOffer, cardIndex: null, _relics, out var ncs));
            Assert.AreEqual(BattleRewardStatus.Ok, ncs);
            Assert.AreEqual(8, run.Gold);
            Assert.AreEqual(80, run.CurrentHp, "승리 회복 요청 3, 결손 2 -> 80 상한 보정");
            Assert.AreEqual((3, 2, 1), (normalOffer.VictoryHealApplied.Requested, normalOffer.VictoryHealApplied.Actual, normalOffer.VictoryHealApplied.Overheal));

            // 정예 전투: 클래스 카드 3후보 + 미보유 일반 유물 1개 + 정예 골드 + 승리 회복 3
            run.StageIndex = 4; // F1-N5 (Elite)
            run.CurrentHp = 70;
            Assert.IsTrue(BattleRewards.TryGenerateOrGet(run, run.RunId, "F1-N5", BattleRewardKind.Elite, BattleOutcome.Victory, _cards, _relics, out var eliteOffer, out var es));
            Assert.AreEqual(BattleRewardStatus.Ok, es);
            Assert.AreEqual(16, eliteOffer.Gold);
            Assert.AreEqual(3, eliteOffer.VictoryHealRequested);
            Assert.AreEqual(3, eliteOffer.CardChoices.Count);
            Assert.IsNotNull(eliteOffer.RelicOfferId);
            Assert.AreEqual(RelicAcquireChannel.EliteReward, eliteOffer.RelicChannel);

            Assert.IsTrue(BattleRewards.TryConfirm(run, run.RunId, eliteOffer, cardIndex: 0, _relics, out _));
            Assert.AreEqual(24, run.Gold);
            Assert.AreEqual(73, run.CurrentHp);
            Assert.IsTrue(run.HasRelic(eliteOffer.RelicOfferId));

            // 1·2·4층 보스: 공통 카드 3후보(건너뛰기 가능), 보스 유물 1개, 골드 0G, 승리 회복 0
            run.Floor = 2;
            run.StageIndex = 8; // F2-N9 (Boss)
            run.CurrentHp = 50;
            Assert.IsTrue(BattleRewards.TryGenerateOrGet(run, run.RunId, "F2-N9", BattleRewardKind.Boss, BattleOutcome.Victory, _cards, _relics, out var boss2Offer, out _));
            Assert.AreEqual(0, boss2Offer.Gold);
            Assert.AreEqual(0, boss2Offer.VictoryHealRequested);
            Assert.IsFalse(boss2Offer.IsTopReward);
            Assert.IsTrue(boss2Offer.CanSkipCard);
            Assert.AreEqual(3, boss2Offer.CardChoices.Count);
            Assert.IsTrue(boss2Offer.CardChoices.All(id => id.StartsWith("RD15_C_G", StringComparison.Ordinal)), "1·2·4층 보스는 공통 카드 풀");
            Assert.AreEqual(RelicAcquireChannel.BossReward, boss2Offer.RelicChannel);
            Assert.IsTrue(BattleRewards.TryConfirm(run, run.RunId, boss2Offer, cardIndex: null, _relics, out _));
            Assert.AreEqual(50, run.CurrentHp, "보스 보상은 승리 회복 3을 중복 적용하지 않는다 (층 이동 F90에서 별도 처리)");

            // 5층 일반·정예는 정상 골드(24/48G)지만, 5층 최종 보스는 보상 미생성(NoRewardFinalBoss, RNG 0)
            var run5 = NewFiveFloorRun("RUN-CHK01-F5", 30102L);
            run5.Floor = 5;
            run5.StageIndex = 0; // F5-N1
            Assert.IsTrue(BattleRewards.TryGenerateOrGet(run5, run5.RunId, "F5-N1", BattleRewardKind.Normal, BattleOutcome.Victory, _cards, _relics, out var f5Normal, out _));
            Assert.AreEqual(24, f5Normal.Gold);

            run5.StageIndex = 8; // F5-N9 (Final Boss)
            run5.CurrentHp = 41;
            var f5Rng = new BattleRandom(505);
            long rngBefore = f5Rng.ConsumedCount;
            Assert.IsFalse(BattleRewards.TryGenerateOrGet(run5, run5.RunId, "F5-N9", BattleRewardKind.Boss, BattleOutcome.Victory, _cards, _relics, out var f5Boss, out var f5Status, f5Rng));
            Assert.AreEqual(BattleRewardStatus.NoRewardFinalBoss, f5Status);
            Assert.IsNull(f5Boss);
            Assert.AreEqual(rngBefore, f5Rng.ConsumedCount, "5층 최종 보스는 RNG 미소비");
            Assert.AreEqual(41, run5.CurrentHp, "5층 최종 보스 승리 회복 없음");

            // 패배·포기·비상 중단은 정상 보상 미생성
            var failRun = NewFiveFloorRun("RUN-CHK01-FAIL", 30103L);
            foreach (var badOutcome in new[] { BattleOutcome.Defeat, BattleOutcome.EmergencyStopped, BattleOutcome.None })
            {
                Assert.IsFalse(BattleRewards.TryGenerateOrGet(failRun, failRun.RunId, "F1-N1", BattleRewardKind.Normal, badOutcome, _cards, _relics, out var badOffer, out var badSt));
                Assert.AreEqual(BattleRewardStatus.InvalidBattleOutcome, badSt);
                Assert.IsNull(badOffer);
            }
        }

        // =========================================================================
        // CHECK-02. 후보 고정, 부적격·TOP 혼입 방지, 결정성, 오류 시 RNG 미소비
        // =========================================================================

        [Test]
        public void Check02_CandidateEligibilityFixedOnRequery_Deterministic_AndZeroRngOnErrorsOrRequery()
        {
            var runA = NewFiveFloorRun("RUN-CHK02-A", 30201L, "NEC");
            var runB = NewFiveFloorRun("RUN-CHK02-B", 30201L, "NEC");

            // 1) 적격 풀 검증: NEC 일반·정예에는 시작 몬스터·공통 시작·전투 생성·융합·진화·저주·TOP·타 클래스 제외, A-08 시작 스킬 허용
            var eligibleNec = _cards.EligibleFor("NEC", BattleRewardKind.Normal, 1).Select(c => c.Id).ToArray();
            CollectionAssert.Contains(eligibleNec, "RD15_C_NEC_SS01", "A-08 클래스 전용 시작 스킬 허용");
            CollectionAssert.DoesNotContain(eligibleNec, "RD15_C_NEC_SM01");
            CollectionAssert.DoesNotContain(eligibleNec, "RD15_C_COM_BASE");
            CollectionAssert.DoesNotContain(eligibleNec, "RD15_C_GEN_TOK");
            CollectionAssert.DoesNotContain(eligibleNec, "RD15_C_FUS_RES");
            CollectionAssert.DoesNotContain(eligibleNec, "RD15_C_EVO_RES");
            CollectionAssert.DoesNotContain(eligibleNec, "CUR_001");
            CollectionAssert.DoesNotContain(eligibleNec, "RD15_C_ELE_M01");
            CollectionAssert.DoesNotContain(eligibleNec, "RD15_C_G01");
            foreach (var top in OfficialTopCardIds.Nec)
                CollectionAssert.DoesNotContain(eligibleNec, top, "TOP 카드는 일반 보상 풀 혼입 금지");

            // 2) 후보 3개 중복 없음 + 동일 보상 재조회 시 후보 고정 및 RNG 소비 0
            var rngA = new BattleRandom(30201);
            Assert.IsTrue(BattleRewards.TryGenerateOrGet(runA, runA.RunId, "F1-N1", BattleRewardKind.Normal, BattleOutcome.Victory, _cards, _relics, out var offerA1, out _, rngA));
            Assert.AreEqual(3, offerA1.CardChoices.Count);
            Assert.AreEqual(3, offerA1.CardChoices.Distinct(StringComparer.Ordinal).Count(), "서로 다른 카드 정의 3개");

            long consumedAfterGen = rngA.ConsumedCount;
            Assert.IsTrue(BattleRewards.TryGenerateOrGet(runA, runA.RunId, "F1-N1", BattleRewardKind.Normal, BattleOutcome.Victory, _cards, _relics, out var offerA2, out _, rngA));
            Assert.AreSame(offerA1, offerA2, "동일 보상 재조회 시 고정 후보 재반환");
            Assert.AreEqual(consumedAfterGen, rngA.ConsumedCount, "재조회 시 추가 RNG 소비 0");

            // 3) 동일 시드·동일 입력 결정성
            var rngB = new BattleRandom(30201);
            Assert.IsTrue(BattleRewards.TryGenerateOrGet(runB, runB.RunId, "F1-N1", BattleRewardKind.Normal, BattleOutcome.Victory, _cards, _relics, out var offerB1, out _, rngB));
            CollectionAssert.AreEqual(offerA1.CardChoices, offerB1.CardChoices, "동일 시드·동일 입력은 동일 후보 순서");

            // 4) 잘못된 선택·중복 확정 시 RNG 미소비
            Assert.IsFalse(BattleRewards.TryConfirm(runA, runA.RunId, offerA1, cardIndex: 99, _relics, out var badIdx));
            Assert.AreEqual(BattleRewardStatus.InvalidCardChoice, badIdx);
            Assert.AreEqual(consumedAfterGen, rngA.ConsumedCount);

            // 5) 필수 후보 3개 미만은 데이터 오류(InsufficientCardCandidates), 타 풀 편입·RNG 소비 금지
            var tinyCatalog = new RewardCardCatalog();
            tinyCatalog.Add(new RewardCardDefinition("ONLY_1", "NEC", RewardCardScope.ClassObtainable));
            tinyCatalog.Add(new RewardCardDefinition("ONLY_2", "NEC", RewardCardScope.ClassObtainable));
            tinyCatalog.Add(new RewardCardDefinition("COM_FALLBACK", "COM", RewardCardScope.CommonObtainable));
            var runTiny = NewFiveFloorRun("RUN-CHK02-TINY", 30202L, "NEC");
            var tinyRng = new BattleRandom(30202);
            Assert.IsFalse(BattleRewards.TryGenerateOrGet(runTiny, runTiny.RunId, "F1-N1", BattleRewardKind.Normal, BattleOutcome.Victory, tinyCatalog, _relics, out var tinyOffer, out var tinySt, tinyRng));
            Assert.AreEqual(BattleRewardStatus.InsufficientCardCandidates, tinySt);
            Assert.IsNull(tinyOffer);
            Assert.AreEqual(0, tinyRng.ConsumedCount, "후보 부족 데이터 오류 시 RNG 소비 0");
        }

        // =========================================================================
        // CHECK-03. 3층 보스 TOP 필수 선택, 미선택 진행 차단, 제거 후 재획득 방지
        // =========================================================================

        [Test]
        public void Check03_Floor3BossTopReward_IsMandatoryCannotSkipBlocksProgressionUntilClaimed_AndPreventsReacquisitionEvenAfterRemoval()
        {
            var run = NewFiveFloorRun("RUN-CHK03-TOP", 30301L, "NEC");
            run.Floor = 3;
            run.StageIndex = 8; // F3-N9 (Boss)
            int deckBefore = run.Deck.Count;
            int goldBefore = run.Gold;
            int hpBefore = run.CurrentHp;

            // 1) F3 보스 보상 생성: NEC TOP 3택1, 건너뛰기 불가, 보스 유물 1개, 골드 0G
            Assert.IsTrue(BattleRewards.TryGenerateOrGet(run, run.RunId, "F3-N9", BattleRewardKind.Boss, BattleOutcome.Victory, _cards, _relics, out var topOffer, out var st));
            Assert.AreEqual(BattleRewardStatus.Ok, st);
            Assert.IsTrue(topOffer.IsTopReward);
            Assert.IsFalse(topOffer.CanSkipCard);
            Assert.AreEqual(0, topOffer.Gold);
            CollectionAssert.AreEquivalent(OfficialTopCardIds.Nec, topOffer.CardChoices);

            // 2) TOP 미선택 상태에서 노드 완료②(4층 이동) 거부
            Assert.IsFalse(RunProgression.TryCompleteNode(run, run.RunId, "F3-N9", out var blockedComplete));
            Assert.AreEqual(NodeCompleteStatus.EffectNotConfirmed, blockedComplete.Status);
            Assert.AreEqual(3, run.Floor);

            // 3) TOP 건너뛰기(null) 및 잘못된 인덱스(-1 / 3) 원자적 거부 — 덱·골드·HP·유물·완료 키 전부 무변경
            Assert.IsFalse(BattleRewards.TryConfirm(run, run.RunId, topOffer, cardIndex: null, _relics, out var skipSt));
            Assert.AreEqual(BattleRewardStatus.SkipNotAllowedForTop, skipSt);
            Assert.IsFalse(BattleRewards.TryConfirm(run, run.RunId, topOffer, cardIndex: 3, _relics, out var badSt));
            Assert.AreEqual(BattleRewardStatus.InvalidCardChoice, badSt);
            Assert.IsFalse(topOffer.Confirmed);
            Assert.AreEqual(deckBefore, run.Deck.Count);
            Assert.AreEqual(goldBefore, run.Gold);
            Assert.AreEqual(hpBefore, run.CurrentHp);
            Assert.IsFalse(run.HasClaimedTopReward);
            Assert.IsFalse(run.HasRelic(topOffer.RelicOfferId));

            // 4) 유효한 TOP 선택 확정 -> 신규 런 카드 인스턴스 + TOP 완료 키 기록 + 효과① 기록(자동 4층 이동 없음)
            Assert.IsTrue(BattleRewards.TryConfirm(run, run.RunId, topOffer, cardIndex: 1, _relics, out var okTop));
            Assert.AreEqual(BattleRewardStatus.Ok, okTop);
            Assert.IsTrue(topOffer.Confirmed);
            Assert.IsTrue(run.HasClaimedTopReward);
            Assert.AreEqual(topOffer.CardChoices[1], run.ClaimedTopCardId);
            Assert.AreEqual(deckBefore + 1, run.Deck.Count);
            Assert.IsTrue(run.HasRelic(topOffer.RelicOfferId));
            Assert.AreEqual("F3-N9", run.CurrentNodeId, "TOP 확정①만으로 4층으로 자동 이동하지 않는다");

            // 5) 명시적 완료②로 4층 진입
            Assert.IsTrue(RunProgression.TryCompleteNode(run, run.RunId, "F3-N9", out var toF4));
            Assert.AreEqual(NodeCompleteStatus.Ok, toF4.Status);
            Assert.IsTrue(toF4.FloorTransitioned);
            Assert.AreEqual("F4-N1", run.CurrentNodeId);

            // 6) 상점·이벤트에서 TOP 카드를 영구 제거해도 TOP 획득 완료 키가 유지되어 재획득 차단 (RD-12 R03)
            var topCard = run.Deck.Single(c => c.InstanceId == topOffer.ClaimedCardInstanceId.Value);
            Assert.IsTrue(run.RemoveCard(topCard));
            Assert.IsTrue(run.HasClaimedTopReward, "TOP 카드 제거 후에도 획득 완료 키 유지");

            // 인위적으로 3층 보스 재생성 시도 시에도 중복 TOP 차단
            var dupRun = NewFiveFloorRun("RUN-CHK03-DUP", 30302L, "NEC");
            dupRun.Floor = 3;
            dupRun.StageIndex = 8;
            Assert.IsTrue(BattleRewards.TryGenerateOrGet(dupRun, dupRun.RunId, "F3-N9", BattleRewardKind.Boss, BattleOutcome.Victory, _cards, _relics, out var firstTop, out _));
            Assert.IsTrue(BattleRewards.TryConfirm(dupRun, dupRun.RunId, firstTop, cardIndex: 0, _relics, out _));
            var removedTop = dupRun.Deck.Single(c => c.InstanceId == firstTop.ClaimedCardInstanceId.Value);
            Assert.IsTrue(dupRun.RemoveCard(removedTop));
            Assert.IsFalse(BattleRewards.TryConfirm(dupRun, dupRun.RunId, firstTop, cardIndex: 1, _relics, out var dupConfirm));
            Assert.AreEqual(BattleRewardStatus.RewardAlreadyConfirmed, dupConfirm);
        }

        // =========================================================================
        // CHECK-04. 보상 지급 원자성 (HP 0·종료·완료 노드·스테일 요청·중복 확정·①/② 분리)
        // =========================================================================

        [Test]
        public void Check04_RewardAtomicity_BlocksHpZeroEndedCompletedStaleDuplicate_AndKeepsStep1AndStep2Separated()
        {
            var run = NewFiveFloorRun("RUN-CHK04", 30401L);
            run.CurrentHp = 60;
            Assert.IsTrue(BattleRewards.TryGenerateOrGet(run, run.RunId, "F1-N1", BattleRewardKind.Normal, BattleOutcome.Victory, _cards, _relics, out var offer1, out _));

            // 1) 다른 런 ID 요청 거부
            Assert.IsFalse(BattleRewards.TryConfirm(run, "OTHER-RUN", offer1, cardIndex: 0, _relics, out var runMis));
            Assert.AreEqual(BattleRewardStatus.RunIdMismatch, runMis);

            // 2) HP 0 상태에서 확정 거부 (승리 회복으로 부활 금지)
            run.CurrentHp = 0;
            Assert.IsFalse(BattleRewards.TryConfirm(run, run.RunId, offer1, cardIndex: 0, _relics, out var hp0));
            Assert.AreEqual(BattleRewardStatus.RunNotInProgress, hp0);
            Assert.AreEqual(0, run.CurrentHp);
            Assert.AreEqual(0, run.Gold);
            Assert.IsFalse(offer1.Confirmed);
            run.CurrentHp = 60;

            // 3) 유효 확정 1회 성공 -> 골드·회복·카드·효과① 기록, 완료②는 미실행
            int deckBefore = run.Deck.Count;
            Assert.IsTrue(BattleRewards.TryConfirm(run, run.RunId, offer1, cardIndex: 0, _relics, out var ok));
            Assert.AreEqual(BattleRewardStatus.Ok, ok);
            Assert.AreEqual(8, run.Gold);
            Assert.AreEqual(63, run.CurrentHp);
            Assert.AreEqual(deckBefore + 1, run.Deck.Count);
            Assert.IsTrue(run.HasConfirmedNodeEffect("F1-N1"));
            Assert.AreEqual("F1-N1", run.CurrentNodeId);

            // 4) 동일 보상 중복 확정 거부 -> 골드·회복·덱 불변
            Assert.IsFalse(BattleRewards.TryConfirm(run, run.RunId, offer1, cardIndex: 1, _relics, out var dup));
            Assert.AreEqual(BattleRewardStatus.RewardAlreadyConfirmed, dup);
            Assert.AreEqual(8, run.Gold);
            Assert.AreEqual(63, run.CurrentHp);
            Assert.AreEqual(deckBefore + 1, run.Deck.Count);

            // 5) 완료② 실행 후 완료된 노드(F1-N1) 보상 재요청 거부
            Assert.IsTrue(RunProgression.TryCompleteNode(run, run.RunId, "F1-N1", out _));
            Assert.AreEqual("F1-N2", run.CurrentNodeId);
            Assert.IsFalse(BattleRewards.TryGenerateOrGet(run, run.RunId, "F1-N1", BattleRewardKind.Normal, BattleOutcome.Victory, _cards, _relics, out _, out var doneGen));
            Assert.AreEqual(BattleRewardStatus.NodeAlreadyCompleted, doneGen);

            // 6) 스테일 노드 요청 (F1-N2에서 생성된 보상을 F1-N3로 이동 뒤 확정 시도) 거부
            Assert.IsTrue(BattleRewards.TryGenerateOrGet(run, run.RunId, "F1-N2", BattleRewardKind.Normal, BattleOutcome.Victory, _cards, _relics, out var staleOffer, out _));
            RunFlow.CompleteNode(run); // F1-N2 -> F1-N3
            Assert.IsFalse(BattleRewards.TryConfirm(run, run.RunId, staleOffer, cardIndex: 0, _relics, out var staleRes));
            Assert.AreEqual(BattleRewardStatus.NodeAlreadyCompleted, staleRes);
            Assert.AreEqual(8, run.Gold);

            // 7) 종료된 런(Forfeit)에서 생성·확정 거부
            RunFlow.Forfeit(run);
            Assert.IsFalse(BattleRewards.TryGenerateOrGet(run, run.RunId, "F1-N3", BattleRewardKind.Normal, BattleOutcome.Victory, _cards, _relics, out _, out var endedGen));
            Assert.AreEqual(BattleRewardStatus.RunNotInProgress, endedGen);
        }

        // =========================================================================
        // CHECK-05. 유물 고갈(IMP-030B)·유물 순서(IMP-077)·강제 전투·층 이동(IMP-029B) 회귀
        // =========================================================================

        [Test]
        public void Check05_RelicPoolExhaustion_ForcedEventBattleLinkage_AndFloorTransitionPreservation()
        {
            // 1) 보스 유물 고갈(T21-12 경계): B01·B04 보유 상태에서 F3 보스 보상 생성 -> 유물 null, 대체 골드 0, TOP 3택1은 정상
            var run = NewFiveFloorRun("RUN-CHK05", 30501L, "NEC");
            Assert.IsTrue(run.TryAcquireRelic(RelicIds.BossGraveKey, RelicAcquireChannel.BossReward, out _, out _, "PRE:B01", floorOverride: 1));
            Assert.IsTrue(run.TryAcquireRelic(RelicIds.BossCrownShard, RelicAcquireChannel.BossReward, out _, out _, "PRE:B04", floorOverride: 2));
            run.Floor = 3;
            run.StageIndex = 8; // F3-N9

            Assert.IsTrue(BattleRewards.TryGenerateOrGet(run, run.RunId, "F3-N9", BattleRewardKind.Boss, BattleOutcome.Victory, _cards, _relics, out var exhBoss, out var exhSt));
            Assert.AreEqual(BattleRewardStatus.Ok, exhSt);
            Assert.IsNull(exhBoss.RelicOfferId, "보스 풀 고갈 시 임의 유물 대체 금지");
            Assert.AreEqual(RelicAcquireStatus.PoolExhausted, exhBoss.RelicOfferStatus);
            Assert.AreEqual(0, exhBoss.Gold, "유물 고갈 시 대체 골드 0");
            Assert.IsTrue(BattleRewards.TryConfirm(run, run.RunId, exhBoss, cardIndex: 0, _relics, out _));
            Assert.AreEqual(0, run.Gold);
            Assert.AreEqual(3, run.OwnedRelicRecords.Count, "시작 1 + B01 + B04 유지");

            // 2) 강제 이벤트 전투(EVT_SOUL_PRISON) 보상 확정 후 대기 해제 및 노드 완료② 연동 (IMP-029B 보존)
            var forcedRun = NewFiveFloorRun("RUN-CHK05-FORCED", 30502L, "NEC");
            int eventPos = Enumerable.Range(1, RunMap.NodesPerFloor).First(p => forcedRun.Map.KindAt(1, p) == NodeKind.Event);
            forcedRun.StageIndex = eventPos - 1;
            string eventNodeId = forcedRun.CurrentNodeId;
            string nextNodeAfterEvent = RunState.NodeId(1, eventPos + 1);
            var forcedEvt = new EventOutcome { NodeId = eventNodeId, EventId = "EVT_SOUL_PRISON", Option = 1, ForcedBattle = true };
            Assert.IsTrue(EventFlow.Confirm(forcedRun, _data, forcedEvt, new EventChoice()));
            Assert.IsFalse(RunProgression.TryCompleteNode(forcedRun, forcedRun.RunId, eventNodeId, out var beforeForcedReward));
            Assert.AreEqual(NodeCompleteStatus.EffectNotConfirmed, beforeForcedReward.Status);

            Assert.IsTrue(BattleRewards.TryGenerateOrGet(forcedRun, forcedRun.RunId, eventNodeId, BattleRewardKind.Normal, BattleOutcome.Victory, _cards, _relics, out var forcedReward, out _));
            Assert.IsTrue(BattleRewards.TryConfirm(forcedRun, forcedRun.RunId, forcedReward, cardIndex: null, _relics, out _));
            Assert.IsTrue(RunProgression.TryCompleteNode(forcedRun, forcedRun.RunId, eventNodeId, out var afterForced));
            Assert.AreEqual(NodeCompleteStatus.Ok, afterForced.Status);
            Assert.AreEqual(nextNodeAfterEvent, forcedRun.CurrentNodeId);

            // 3) 정예 보상으로 획득한 공식 유물이 IMP-030B 소유 기록 순서 및 IMP-077 전투 효과 경로에 정상 연결
            forcedRun.StageIndex = 4; // F1-N5 (Elite)
            int recordsBefore = forcedRun.OwnedRelicRecords.Count;
            Assert.IsTrue(BattleRewards.TryGenerateOrGet(forcedRun, forcedRun.RunId, "F1-N5", BattleRewardKind.Elite, BattleOutcome.Victory, _cards, _relics, out var elOffer, out _));
            Assert.IsTrue(BattleRewards.TryConfirm(forcedRun, forcedRun.RunId, elOffer, cardIndex: null, _relics, out _));
            Assert.AreEqual(recordsBefore + 1, forcedRun.OwnedRelicRecords.Count);
            Assert.AreEqual(recordsBefore + 1, elOffer.ClaimedRelicRecord.AcquisitionOrder);
            Assert.IsTrue(forcedRun.IdRegistry.Validate(elOffer.ClaimedRelicRecord.InstanceId, RunInstanceKind.Relic).IsValid);

            var battle = RunBattle.Start(forcedRun, _data);
            CollectionAssert.Contains(battle.Relics, elOffer.RelicOfferId);
            battle.EndBattleCleanup();
        }

        [Test]
        public void Check02_Check03_Check04_OwnedNonTopDuplicateAllowedAsNewInstance_AllFourClassesGetOwnTopPool_AndRelicFailureIsAtomic()
        {
            // 1) 이미 보유한 비TOP 카드 정의도 새 런 카드 인스턴스로 획득 가능 (RD-12 R02)
            var run = NewFiveFloorRun("RUN-EXTRA-1", 30601L, "NEC");
            Assert.IsTrue(BattleRewards.TryGenerateOrGet(run, run.RunId, "F1-N1", BattleRewardKind.Normal, BattleOutcome.Victory, _cards, _relics, out var offer, out _));
            string chosenId = offer.CardChoices[0];
            var existingCard = run.AddCard(chosenId);
            Assert.IsTrue(BattleRewards.TryConfirm(run, run.RunId, offer, cardIndex: 0, _relics, out var ok));
            Assert.AreEqual(BattleRewardStatus.Ok, ok);
            Assert.IsTrue(offer.ClaimedCardInstanceId.HasValue);
            Assert.AreNotEqual(existingCard.InstanceId, offer.ClaimedCardInstanceId.Value, "새 런 카드 인스턴스 ID 발급");

            // 2) 4개 MVP 클래스 모두 각자 고유 3층 TOP 3택1 후보 구성 (RD-18 부록)
            var expectedByClass = new Dictionary<string, IReadOnlyList<string>>
            {
                ["NEC"] = OfficialTopCardIds.Nec,
                ["ELE"] = OfficialTopCardIds.Ele,
                ["BEA"] = OfficialTopCardIds.Bea,
                ["HOL"] = OfficialTopCardIds.Hol
            };
            foreach (var kv in expectedByClass)
            {
                var cRun = NewFiveFloorRun($"RUN-TOP-{kv.Key}", 30602L, kv.Key);
                cRun.Floor = 3;
                cRun.StageIndex = 8;
                Assert.IsTrue(BattleRewards.TryGenerateOrGet(cRun, cRun.RunId, "F3-N9", BattleRewardKind.Boss, BattleOutcome.Victory, _cards, _relics, out var topOffer, out _));
                CollectionAssert.AreEquivalent(kv.Value, topOffer.CardChoices, $"{kv.Key} F3 TOP 3후보 일치");
            }

            // 3) 유물 지급 검증 실패(예: 카탈로그 불일치) 시 골드·HP·덱·확정 상태 전부 원자적 무변경
            var atomicRun = NewFiveFloorRun("RUN-ATOMIC-RELIC", 30603L, "NEC");
            atomicRun.StageIndex = 4; // F1-N5 (Elite)
            atomicRun.CurrentHp = 60;
            Assert.IsTrue(BattleRewards.TryGenerateOrGet(atomicRun, atomicRun.RunId, "F1-N5", BattleRewardKind.Elite, BattleOutcome.Victory, _cards, _relics, out var elOffer, out _));
            int deckBefore = atomicRun.Deck.Count;
            var emptyRelics = new RelicCatalog(); // 미등록 카탈로그로 강제 실패 유도
            Assert.IsFalse(BattleRewards.TryConfirm(atomicRun, atomicRun.RunId, elOffer, cardIndex: 0, emptyRelics, out var relicFail));
            Assert.AreEqual(BattleRewardStatus.RelicGrantFailed, relicFail);
            Assert.IsFalse(elOffer.Confirmed);
            Assert.AreEqual(0, atomicRun.Gold);
            Assert.AreEqual(60, atomicRun.CurrentHp);
            Assert.AreEqual(deckBefore, atomicRun.Deck.Count);
            Assert.IsFalse(atomicRun.HasConfirmedNodeEffect("F1-N5"));
        }

        [Test]
        public void Check01_Check04_InvalidNodeKindAndNonForcedEvent_RejectedWithoutRngOrStateMutation()
        {
            var run = NewFiveFloorRun("RUN-NODEKIND", 30701L, "NEC");
            var rng = new BattleRandom(30701);

            // 1) 일반 전투 노드(F1-N1)에서 정예/보스 보상 요청 거부 + RNG 미소비
            Assert.IsFalse(BattleRewards.TryGenerateOrGet(run, run.RunId, "F1-N1", BattleRewardKind.Elite, BattleOutcome.Victory, _cards, _relics, out _, out var st1, rng));
            Assert.AreEqual(BattleRewardStatus.InvalidNodeKind, st1);
            Assert.IsFalse(BattleRewards.TryGenerateOrGet(run, run.RunId, "F1-N1", BattleRewardKind.Boss, BattleOutcome.Victory, _cards, _relics, out _, out var st2, rng));
            Assert.AreEqual(BattleRewardStatus.InvalidNodeKind, st2);

            // 2) 휴식 노드(F1-N8) 및 상점 노드(F2-N6)에서 전투 보상 요청 거부
            run.StageIndex = 7; // F1-N8 (Rest)
            Assert.IsFalse(BattleRewards.TryGenerateOrGet(run, run.RunId, "F1-N8", BattleRewardKind.Normal, BattleOutcome.Victory, _cards, _relics, out _, out var stRest, rng));
            Assert.AreEqual(BattleRewardStatus.InvalidNodeKind, stRest);

            run.Floor = 2;
            run.StageIndex = 5; // F2-N6 (Shop)
            Assert.IsFalse(BattleRewards.TryGenerateOrGet(run, run.RunId, "F2-N6", BattleRewardKind.Normal, BattleOutcome.Victory, _cards, _relics, out _, out var stShop, rng));
            Assert.AreEqual(BattleRewardStatus.InvalidNodeKind, stShop);

            // 3) 강제 전투가 등록되지 않은 일반 이벤트 노드에서 전투 보상 요청 거부
            run.Floor = 1;
            int eventPos = Enumerable.Range(1, RunMap.NodesPerFloor).First(p => run.Map.KindAt(1, p) == NodeKind.Event);
            run.StageIndex = eventPos - 1;
            Assert.IsFalse(BattleRewards.TryGenerateOrGet(run, run.RunId, run.CurrentNodeId, BattleRewardKind.Normal, BattleOutcome.Victory, _cards, _relics, out _, out var stEvt, rng));
            Assert.AreEqual(BattleRewardStatus.InvalidNodeKind, stEvt);

            Assert.AreEqual(0, rng.ConsumedCount, "부적격 노드 유형 거부 시 RNG 미소비");
        }

        // =========================================================================
        // PM-CHECK-01 ~ PM-CHECK-05 집중 검증 및 확정 결함 회귀
        // =========================================================================

        [Test]
        public void PmCheck01_FakeOrMissingOfficialTopCardInCatalog_IsRejectedAsInsufficientAndExcludedFromNonTopPools()
        {
            // 공식 TOP 3종 중 1종 누락 + 가짜 TopMonster ID 혼입 시 3층 보스 TOP 후보 생성 거부 (RNG 0)
            var badTopCatalog = new RewardCardCatalog();
            badTopCatalog.Add(new RewardCardDefinition("RD15_C_NEC_TP01", "NEC", RewardCardScope.TopMonster));
            badTopCatalog.Add(new RewardCardDefinition("RD15_C_NEC_TP02", "NEC", RewardCardScope.TopMonster));
            badTopCatalog.Add(new RewardCardDefinition("FAKE_NEC_TP99", "NEC", RewardCardScope.TopMonster));
            // 공식 TOP ID가 잘못 ClassObtainable로 태깅돼도 일반 풀에 혼입 금지
            badTopCatalog.Add(new RewardCardDefinition("RD15_C_NEC_TP03", "NEC", RewardCardScope.ClassObtainable));

            var run = NewFiveFloorRun("RUN-PM01", 30801L, "NEC");
            run.Floor = 3;
            run.StageIndex = 8; // F3-N9
            var rng = new BattleRandom(30801);
            Assert.IsFalse(BattleRewards.TryGenerateOrGet(run, run.RunId, "F3-N9", BattleRewardKind.Boss, BattleOutcome.Victory, badTopCatalog, _relics, out var offer, out var st, rng));
            Assert.AreEqual(BattleRewardStatus.InsufficientCardCandidates, st);
            Assert.IsNull(offer);
            Assert.AreEqual(0, rng.ConsumedCount);

            var normalEligible = badTopCatalog.EligibleFor("NEC", BattleRewardKind.Normal, 1).Select(c => c.Id).ToArray();
            CollectionAssert.DoesNotContain(normalEligible, "RD15_C_NEC_TP03", "공식 TOP ID는 스코프 오기재 시에도 일반 보상 풀 혼입 금지");
        }

        [Test]
        public void PmCheck02_InvalidRelicPoolData_IsRejectedNotMaskedAsPoolExhausted_WithZeroRngAndState()
        {
            // 빈 유물 카탈로그(InvalidPoolData)는 정상 소진(PoolExhausted)이 아니라 데이터 오류(RelicGrantFailed)로 거부 (RD-12 L02)
            var run = NewFiveFloorRun("RUN-PM02", 30802L, "NEC");
            run.StageIndex = 4; // F1-N5 (Elite)
            var emptyRelics = new RelicCatalog();
            var rng = new BattleRandom(30802);

            Assert.IsFalse(BattleRewards.TryGenerateOrGet(run, run.RunId, "F1-N5", BattleRewardKind.Elite, BattleOutcome.Victory, _cards, emptyRelics, out var offer, out var st, rng));
            Assert.AreEqual(BattleRewardStatus.RelicGrantFailed, st);
            Assert.IsNull(offer);
            Assert.AreEqual(0, rng.ConsumedCount, "유물 풀 데이터 오류 시 카드 추첨 RNG도 소비하지 않는다");
            Assert.IsFalse(run.TryGetFixedBattleReward("F1-N5", out _));
        }

        [Test]
        public void PmCheck03_DefaultPathUsesRunEnsureRngStreams_WithZeroLeakToOtherStreamsAndZeroConsumptionOnError()
        {
            var run = NewFiveFloorRun("RUN-PM03", 30803L, "NEC");
            var streams = run.EnsureRngStreams();
            var rewardKey = RngStreamKey.ForReward(1, 0);
            var battleKey = RngStreamKey.ForBattle(1, 0);
            var eventKey = RngStreamKey.ForEvent(1, 0);

            // 사전 검증 실패(비승리) 시 보상 스트림 미생성·미소비
            Assert.IsFalse(BattleRewards.TryGenerateOrGet(run, run.RunId, "F1-N1", BattleRewardKind.Normal, BattleOutcome.Defeat, _cards, _relics, out _, out _));
            Assert.IsFalse(streams.HasStream(rewardKey));
            Assert.AreEqual(0L, streams.ConsumedCountOf(rewardKey));

            // 정상 생성 시 run.EnsureRngStreams()의 Reward 스트림을 사용하며 다른 스트림 미오염
            Assert.IsTrue(BattleRewards.TryGenerateOrGet(run, run.RunId, "F1-N1", BattleRewardKind.Normal, BattleOutcome.Victory, _cards, _relics, out var offer1, out _));
            Assert.IsTrue(streams.HasStream(rewardKey), "기본 제품 경로는 run.EnsureRngStreams()의 공식 Reward 스트림을 사용해야 한다");
            long consumedAfterGen = streams.ConsumedCountOf(rewardKey);
            Assert.Greater(consumedAfterGen, 0L);
            Assert.IsFalse(streams.HasStream(battleKey));
            Assert.IsFalse(streams.HasStream(eventKey));

            // 재조회 시 추가 소비 0
            Assert.IsTrue(BattleRewards.TryGenerateOrGet(run, run.RunId, "F1-N1", BattleRewardKind.Normal, BattleOutcome.Victory, _cards, _relics, out var offer2, out _));
            Assert.AreSame(offer1, offer2);
            Assert.AreEqual(consumedAfterGen, streams.ConsumedCountOf(rewardKey));
        }

        [Test]
        public void PmCheck02_AlreadyOwnedAfterOfferGeneration_SkipsDuplicateRelicWithoutFallbackGold_AndInvalidGrantKeyIsAtomic()
        {
            // 1) 정예 유물 후보 확정 후 수령 직전 동일 유물을 이미 보유한 경우: 중복 지급·대체 골드 없이 골드/회복/카드/효과① 정상 확정 (RD-12 L02)
            var run = NewFiveFloorRun("RUN-PM02-OWN", 30804L, "NEC");
            run.StageIndex = 4; // F1-N5 (Elite)
            run.CurrentHp = 70;
            Assert.IsTrue(BattleRewards.TryGenerateOrGet(run, run.RunId, "F1-N5", BattleRewardKind.Elite, BattleOutcome.Victory, _cards, _relics, out var offer, out _));
            Assert.IsNotNull(offer.RelicOfferId);

            // 후보 생성 이후 다른 경로로 동일 유물 획득
            Assert.IsTrue(run.TryAcquireRelic(offer.RelicOfferId, RelicAcquireChannel.Event, out _, out _, "PRE-EVENT-RELIC"));
            int relicsBeforeConfirm = run.OwnedRelicRecords.Count;
            int deckBeforeConfirm = run.Deck.Count;

            Assert.IsTrue(BattleRewards.TryConfirm(run, run.RunId, offer, cardIndex: 0, _relics, out var ok));
            Assert.AreEqual(BattleRewardStatus.Ok, ok);
            Assert.IsNull(offer.ClaimedRelicRecord, "이미 보유한 유물은 중복 지급하지 않는다");
            Assert.AreEqual(relicsBeforeConfirm, run.OwnedRelicRecords.Count);
            Assert.AreEqual(16, run.Gold, "정예 기본 골드만 지급, 대체 골드 0");
            Assert.AreEqual(73, run.CurrentHp);
            Assert.AreEqual(deckBeforeConfirm + 1, run.Deck.Count);
            Assert.IsTrue(run.HasConfirmedNodeEffect("F1-N5"));

            // 2) 잘못된 채널·층 카탈로그로 유물 지급 검증 실패 시 골드·HP·덱·TOP 키·확정 키 일체 무변경
            var runFail = NewFiveFloorRun("RUN-PM02-FAIL", 30805L, "NEC");
            runFail.Floor = 3;
            runFail.StageIndex = 8; // F3-N9 (Boss TOP)
            runFail.CurrentHp = 60;
            Assert.IsTrue(BattleRewards.TryGenerateOrGet(runFail, runFail.RunId, "F3-N9", BattleRewardKind.Boss, BattleOutcome.Victory, _cards, _relics, out var topOffer, out _));
            Assert.IsNotNull(topOffer.RelicOfferId);
            int topDeckBefore = runFail.Deck.Count;
            // F3에서 허용되지 않는 층 조건의 카탈로그로 강제 실패 유도
            var wrongFloorRelics = new RelicCatalog();
            wrongFloorRelics.Add(new RelicDefinition(topOffer.RelicOfferId, RelicCategory.Boss, RelicPoolIds.Boss, new[] { 1 }));

            Assert.IsFalse(BattleRewards.TryConfirm(runFail, runFail.RunId, topOffer, cardIndex: 0, wrongFloorRelics, out var failSt));
            Assert.AreEqual(BattleRewardStatus.RelicGrantFailed, failSt);
            Assert.IsFalse(topOffer.Confirmed);
            Assert.IsFalse(runFail.HasClaimedTopReward, "유물 실패 시 TOP 획득 키도 기록하지 않는다");
            Assert.AreEqual(0, runFail.Gold);
            Assert.AreEqual(60, runFail.CurrentHp);
            Assert.AreEqual(topDeckBefore, runFail.Deck.Count);
            Assert.IsFalse(runFail.HasConfirmedNodeEffect("F3-N9"));
        }

        [Test]
        public void PmCheck04_SettledBattleBridge_RequiresFinishedVictoryAndPreventsAbandonedOrUnsettledReward()
        {
            var run = NewFiveFloorRun("RUN-PM04", 30806L, "NEC");
            var battle = RunBattle.Start(run, _data);

            // 1) 미정산·진행 중 전투에서는 보상 생성 거부
            Assert.IsFalse(BattleRewards.TryGenerateOrGetFromSettledBattle(run, battle, BattleRewardKind.Normal, _cards, _relics, out _, out var unsettledSt));
            Assert.AreEqual(BattleRewardStatus.InvalidBattleOutcome, unsettledSt);

            // 2) 정상 승리 + RunBattle.Finish 정산 완료 후에는 세션 실행 ID 바인딩과 함께 보상 생성·확정 성공
            int guard = 0;
            while (battle.Outcome == BattleOutcome.None && guard++ < 20)
            {
                var aliveEnemies = battle.Enemies.ToArray();
                if (aliveEnemies.Length == 0) break;
                foreach (var enemy in aliveEnemies)
                    battle.Queue.EnqueueMain(new DamageAction { Source = battle.Player, Target = enemy, BaseDamage = enemy.CurrentHP + enemy.Shield + 999, IsStatusTick = true });
                battle.Queue.Process();
                battle.EvaluateOutcome();
            }
            Assert.AreEqual(BattleOutcome.Victory, battle.Outcome);
            RunBattle.Finish(run, battle);

            Assert.IsTrue(BattleRewards.TryGenerateOrGetFromSettledBattle(run, battle, BattleRewardKind.Normal, _cards, _relics, out var settledOffer, out var settledSt));
            Assert.AreEqual(BattleRewardStatus.Ok, settledSt);
            Assert.AreEqual(battle.SessionId.ToString(), settledOffer.BattleExecutionId);
            Assert.IsTrue(BattleRewards.TryConfirm(run, run.RunId, settledOffer, cardIndex: null, _relics, out _));
            Assert.IsTrue(run.HasConfirmedBattleExecution(battle.SessionId.ToString()));

            // 3) 포기 전투는 RunBattle.Forfeit 후에도 보상 생성 거부
            var abandonRun = NewFiveFloorRun("RUN-PM04-AB", 30807L, "NEC");
            var abandonBattle = RunBattle.Start(abandonRun, _data);
            abandonBattle.State = BattleState.PlayerPhase;
            Assert.AreEqual(BattleAbandonStatus.Accepted, RunBattle.Forfeit(abandonRun, abandonBattle));
            Assert.IsTrue(abandonBattle.IsAbandoned);
            Assert.AreEqual(RunOutcome.Forfeit, abandonRun.Outcome);
            Assert.IsFalse(BattleRewards.TryGenerateOrGetFromSettledBattle(abandonRun, abandonBattle, BattleRewardKind.Normal, _cards, _relics, out _, out var abSt));
            Assert.AreEqual(BattleRewardStatus.RunNotInProgress, abSt);
        }

        [Test]
        public void PmCheck05_SpecialEventBattleReward_IsSingleAuthority_BlocksDuplicateNormalBundle_AndProtectsForcedPendingOnFailure()
        {
            var run = NewFiveFloorRun("RUN-PM05-SPEC", 30808L, "NEC");
            int eventPos = Enumerable.Range(1, RunMap.NodesPerFloor).First(p => run.Map.KindAt(1, p) == NodeKind.Event);
            run.StageIndex = eventPos - 1;
            string eventNodeId = run.CurrentNodeId;
            string nextNodeId = RunState.NodeId(1, eventPos + 1);
            run.CurrentHp = 70;

            // 1) 강제 전투 대기 미등록 상태에서는 특수 이벤트 보상 거부
            Assert.IsFalse(BattleRewards.TryGenerateOrGetSpecialEventReward(
                run, run.RunId, eventNodeId, "EVT_SOUL_PRISON", "EXEC-1", BattleOutcome.Victory, _cards, out _, out var noPendingSt));
            Assert.AreEqual(BattleRewardStatus.InvalidNodeKind, noPendingSt);

            // 이벤트 강제 전투 대기 등록 (EVT_SOUL_PRISON)
            var forcedEvt = new EventOutcome { NodeId = eventNodeId, EventId = "EVT_SOUL_PRISON", Option = 1, ForcedBattle = true };
            Assert.IsTrue(EventFlow.Confirm(run, _data, forcedEvt, new EventChoice()));

            // 2) 패배·비상중단·미완료 시 보상 거부 및 강제 전투 대기 상태 보존
            foreach (var badOutcome in new[] { BattleOutcome.Defeat, BattleOutcome.EmergencyStopped, BattleOutcome.None })
            {
                Assert.IsFalse(BattleRewards.TryGenerateOrGetSpecialEventReward(
                    run, run.RunId, eventNodeId, "EVT_SOUL_PRISON", "EXEC-1", badOutcome, _cards, out _, out var badSt));
                Assert.AreEqual(BattleRewardStatus.InvalidBattleOutcome, badSt);
            }
            Assert.IsFalse(RunProgression.TryCompleteNode(run, run.RunId, eventNodeId, out var blockedBeforeWin));
            Assert.AreEqual(NodeCompleteStatus.EffectNotConfirmed, blockedBeforeWin.Status);

            // 3) 사전 고정 3후보 등록 경로(TryRegisterFixedSpecialEventReward): TOP 카드 포함·중복·부족은 거부
            Assert.IsFalse(BattleRewards.TryRegisterFixedSpecialEventReward(
                run, run.RunId, eventNodeId, "EVT_SOUL_PRISON", "EXEC-1", BattleOutcome.Victory,
                new[] { "RD15_C_NEC_M01", "RD15_C_NEC_M02", OfficialTopCardIds.Nec[0] }, out _, out var topInSpecSt));
            Assert.AreEqual(BattleRewardStatus.InvalidRewardParameters, topInSpecSt);

            var fixedCards = new[] { "RD15_C_NEC_M01", "RD15_C_NEC_M02", "RD15_C_NEC_S01" };
            Assert.IsTrue(BattleRewards.TryRegisterFixedSpecialEventReward(
                run, run.RunId, eventNodeId, "EVT_SOUL_PRISON", "EXEC-1", BattleOutcome.Victory, fixedCards, out var specOffer, out var specSt));
            Assert.AreEqual(BattleRewardStatus.Ok, specSt);
            Assert.IsTrue(specOffer.IsSpecialEventReward);
            Assert.AreEqual(8, specOffer.Gold);
            Assert.AreEqual(3, specOffer.VictoryHealRequested);
            Assert.IsNull(specOffer.RelicOfferId);
            Assert.IsTrue(specOffer.CanSkipCard);

            // 4) 동일 이벤트 노드에서 일반 전투 보상 묶음 중복 등록 차단 (RD-12 §7.2·§8)
            Assert.IsFalse(BattleRewards.TryGenerateOrGet(
                run, run.RunId, eventNodeId, BattleRewardKind.Normal, BattleOutcome.Victory, _cards, _relics, out _, out var dupBundleSt));
            Assert.AreEqual(BattleRewardStatus.RewardKeyMismatch, dupBundleSt);

            // 5) 단일 TryConfirm 확정 -> 골드·회복·카드·강제 전투 대기 해제·효과① 1회 확정 (자동 완료② 없음)
            int deckBefore = run.Deck.Count;
            Assert.IsTrue(BattleRewards.TryConfirm(run, run.RunId, specOffer, cardIndex: 1, relicCatalog: null, out var confSt));
            Assert.AreEqual(BattleRewardStatus.Ok, confSt);
            Assert.AreEqual(8, run.Gold);
            Assert.AreEqual(73, run.CurrentHp);
            Assert.AreEqual(deckBefore + 1, run.Deck.Count);
            Assert.AreEqual("RD15_C_NEC_M02", specOffer.ClaimedCardId);
            Assert.IsTrue(run.HasConfirmedBattleExecution("EXEC-1"));
            Assert.IsTrue(run.HasConfirmedNodeEffect(eventNodeId));
            Assert.AreEqual(eventNodeId, run.CurrentNodeId);

            // 6) 동일 실행 단위 재확정·재등록 차단
            Assert.IsFalse(BattleRewards.TryConfirm(run, run.RunId, specOffer, cardIndex: 0, relicCatalog: null, out var reConfSt));
            Assert.AreEqual(BattleRewardStatus.RewardAlreadyConfirmed, reConfSt);
            Assert.IsFalse(BattleRewards.TryRegisterFixedSpecialEventReward(
                run, run.RunId, eventNodeId, "EVT_SOUL_PRISON", "EXEC-1", BattleOutcome.Victory, fixedCards, out _, out var reRegSt));
            Assert.AreEqual(BattleRewardStatus.RewardAlreadyConfirmed, reRegSt);

            // 7) 명시적 노드 완료②로 다음 노드 진행
            Assert.IsTrue(RunProgression.TryCompleteNode(run, run.RunId, eventNodeId, out var doneRes));
            Assert.AreEqual(NodeCompleteStatus.Ok, doneRes.Status);
            Assert.AreEqual(nextNodeId, run.CurrentNodeId);
        }
    }
}
