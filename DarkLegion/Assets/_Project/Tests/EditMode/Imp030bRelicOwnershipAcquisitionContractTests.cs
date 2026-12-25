using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-030B (#179) 유물 획득 및 보유 관리 공식 계약 테스트
    /// (`RD-12` L01~L03, `RD-17` §1·§3, `RD-18` §5·§10·§12·부록 §5, `RD-21` §17.5 PACKAGE-04·§21 T21-12).
    /// 검증 그룹 G01~G06 및 T21-12(IMP-030B 담당 범위: 층별 보스 풀·L02 정상 소진)를 검증한다.
    /// </summary>
    [Category("IMP_030B")]
    public class Imp030bRelicOwnershipAcquisitionContractTests
    {
        private RelicCatalog _catalog;
        private GameDataLoadResult _data;

        [SetUp]
        public void SetUp()
        {
            _catalog = RelicCatalog.CreateOfficial();
            _data = GameDataLoader.Load(StageOneBattleSim.Data());
        }

        private static RunState NewRun(
            string id = "RUN-030B",
            long seed = 302026L,
            string startClass = "NEC",
            IEnumerable<string> startRelics = null,
            IEnumerable<string> unlockedRelics = null)
        {
            var meta = MetaSaveDTO.New();
            meta.UnlockedClasses.Add("ELE");
            meta.UnlockedClasses.Add("BEA");
            meta.UnlockedClasses.Add("HOL");
            if (unlockedRelics != null)
            {
                foreach (var u in unlockedRelics) meta.UnlockedRelics.Add(u);
            }
            var run = RunFlow.NewRun(
                id,
                seed,
                startClass,
                80,
                ClassSelectionFlow.StartDeck(startClass),
                startRelics ?? Array.Empty<string>(),
                tutorialEnabled: false,
                mode: RunMode.FiveFloors,
                meta: meta);
            return run;
        }

        // =========================================================================
        // G01. 유물 소유권 및 Run 간 격리
        // =========================================================================

        [Test]
        public void G01_ValidAcquisition_TracksOwnershipOrderRegistryId_AndIsolatesAcrossRuns()
        {
            var runA = NewRun("RUN-030B-A", 3001L);
            var runB = NewRun("RUN-030B-B", 3002L);
            int catalogCountBefore = _catalog.All.Count;

            Assert.IsTrue(RelicAcquisition.TryGrant(runA, _catalog, RelicIds.StarterCrown, RelicAcquireChannel.RunStart, "START:A", out var r1, out var s1));
            Assert.AreEqual(RelicAcquireStatus.Ok, s1);
            Assert.IsNotNull(r1);
            Assert.AreEqual(1, r1.AcquisitionOrder);
            Assert.AreEqual(RelicAcquireChannel.RunStart, r1.Source);
            Assert.IsTrue(runA.IdRegistry.Validate(r1.InstanceId, RunInstanceKind.Relic).IsValid);

            Assert.IsTrue(RelicAcquisition.TryGrant(runA, _catalog, RelicIds.BossGraveKey, RelicAcquireChannel.BossReward, "BOSS:F1", out var r2, out var s2, floorOverride: 1));
            Assert.AreEqual(RelicAcquireStatus.Ok, s2);
            Assert.AreEqual(2, r2.AcquisitionOrder);
            Assert.AreNotEqual(r1.InstanceId, r2.InstanceId);

            // 보유 상태 및 순서 보존
            Assert.IsTrue(runA.HasRelic(RelicIds.StarterCrown));
            Assert.IsTrue(runA.HasRelic(RelicIds.BossGraveKey));
            CollectionAssert.AreEqual(new[] { RelicIds.StarterCrown, RelicIds.BossGraveKey }, runA.Relics);
            CollectionAssert.AreEqual(new[] { RelicIds.StarterCrown, RelicIds.BossGraveKey }, runA.OwnedRelicRecords.Select(x => x.RelicId).ToArray());

            // 서로 다른 Run 완전 격리 & 원본 카탈로그 불변
            Assert.IsFalse(runB.HasRelic(RelicIds.StarterCrown), "다른 Run에 소유권이 누출되면 안 된다");
            Assert.IsFalse(runB.HasRelic(RelicIds.BossGraveKey));
            Assert.AreEqual(0, runB.Relics.Count);
            Assert.AreEqual(0, runB.OwnedRelicRecords.Count);
            Assert.AreEqual(catalogCountBefore, _catalog.All.Count, "원본 유물 카탈로그 불변");
            Assert.AreEqual(16, catalogCountBefore, "공식 유물 16종(시작 4 + 일반 8 + 보스 4)");
        }

        // =========================================================================
        // G02. 중복 획득 방지, 채널·층 유효성, 실패 시 상태·RNG 불변
        // =========================================================================

        [Test]
        public void G02_DuplicateOwnership_DuplicateGrantKey_InvalidRelic_ChannelMismatch_AllRejectedWithoutStateOrRngChange()
        {
            var run = NewRun("RUN-030B-DUP", 3003L);
            run.Gold = 100;
            var rng = new BattleRandom(3003);

            Assert.IsTrue(RelicAcquisition.TryGrant(run, _catalog, RelicIds.NormalOldMap, RelicAcquireChannel.EliteReward, "ELITE:F1-N5", out _, out var ok));
            Assert.AreEqual(RelicAcquireStatus.Ok, ok);
            long rngBefore = rng.ConsumedCount;

            // 1) 동일 유물 중복 획득 거부
            Assert.IsFalse(RelicAcquisition.TryGrant(run, _catalog, RelicIds.NormalOldMap, RelicAcquireChannel.Shop, "SHOP:F2-N6", out var dupRec, out var dupStatus));
            Assert.AreEqual(RelicAcquireStatus.AlreadyOwned, dupStatus);
            Assert.IsNull(dupRec);

            // 2) 동일 지급 키 재호출 거부 (다른 유물이라도 동일 지급 키면 재지급 금지, RD-12 L03)
            Assert.IsFalse(RelicAcquisition.TryGrant(run, _catalog, RelicIds.NormalThornRing, RelicAcquireChannel.EliteReward, "ELITE:F1-N5", out _, out var keyDup));
            Assert.AreEqual(RelicAcquireStatus.DuplicateGrantKey, keyDup);

            // RollAndGrant도 중복 지급 키에서 RNG를 소비하지 않는다
            var dupRoll = RelicAcquisition.RollAndGrant(run, _catalog, RelicAcquireChannel.EliteReward, rng, "ELITE:F1-N5");
            Assert.AreEqual(RelicAcquireStatus.DuplicateGrantKey, dupRoll.Status);
            Assert.AreEqual(rngBefore, rng.ConsumedCount, "중복 지급 키 거부는 RNG를 소비하지 않는다");

            // 3) 빈 ID / 미등록 ID 거부
            Assert.IsFalse(RelicAcquisition.TryGrant(run, _catalog, "", RelicAcquireChannel.Shop, "BAD:1", out _, out var emptyStatus));
            Assert.AreEqual(RelicAcquireStatus.InvalidRelicId, emptyStatus);
            Assert.IsFalse(RelicAcquisition.TryGrant(run, _catalog, "RD17-UNKNOWN", RelicAcquireChannel.Shop, "BAD:2", out _, out var unknownStatus));
            Assert.AreEqual(RelicAcquireStatus.UnknownDefinition, unknownStatus);

            // 4) 채널 불일치 거부 (보스 유물을 상점·이벤트·정예·시작으로 요청 / 일반 유물을 보스 보상으로 요청)
            Assert.IsFalse(RelicAcquisition.TryGrant(run, _catalog, RelicIds.BossGraveKey, RelicAcquireChannel.Event, "BAD:3", out _, out var ch1));
            Assert.AreEqual(RelicAcquireStatus.ChannelMismatch, ch1);
            Assert.IsFalse(RelicAcquisition.TryGrant(run, _catalog, RelicIds.BossGraveKey, RelicAcquireChannel.Shop, "BAD:4", out _, out var ch2));
            Assert.AreEqual(RelicAcquireStatus.ChannelMismatch, ch2);
            Assert.IsFalse(RelicAcquisition.TryGrant(run, _catalog, RelicIds.NormalBoneCharm, RelicAcquireChannel.BossReward, "BAD:5", out _, out var ch3, floorOverride: 1));
            Assert.AreEqual(RelicAcquireStatus.ChannelMismatch, ch3);

            // 5) 보유 유물은 후보 목록에서 제외
            var candidates = RelicAcquisition.GetCandidates(run, _catalog, RelicAcquireChannel.EliteReward);
            Assert.AreEqual(RelicAcquireStatus.Ok, candidates.Status);
            Assert.AreEqual(7, candidates.Candidates.Count);
            Assert.IsFalse(candidates.Candidates.Any(c => c.Id == RelicIds.NormalOldMap));
            Assert.AreEqual(rngBefore, rng.ConsumedCount, "후보 조회는 RNG를 소비하지 않는다");

            // 6) 모든 거부 이후 기존 상태·골드 보존
            Assert.AreEqual(1, run.Relics.Count);
            Assert.AreEqual(1, run.OwnedRelicRecords.Count);
            Assert.AreEqual(100, run.Gold);

            // 7) 종료된 런은 획득 거부
            RunFlow.Forfeit(run);
            Assert.IsFalse(RelicAcquisition.TryGrant(run, _catalog, RelicIds.NormalBoneCharm, RelicAcquireChannel.Shop, "AFTER:FORFEIT", out _, out var endedStatus));
            Assert.AreEqual(RelicAcquireStatus.RunNotInProgress, endedStatus);
        }

        // =========================================================================
        // G03. 층별 보스 유물 풀 (F1 B01~04, F2 B01/B03/B04, F3~4 B01/B04, F5 없음)
        // =========================================================================

        [Test]
        public void G03_BossRelicPoolByFloor_MatchesOfficialPackage04_AndRejectsIneligibleFloorsAndF5()
        {
            // 정적 층별 적격 풀 검증
            CollectionAssert.AreEqual(
                new[] { RelicIds.BossGraveKey, RelicIds.BossAntidoteMoss, RelicIds.BossSealPouch, RelicIds.BossCrownShard },
                _catalog.FloorEligibleBossRelics(1).Select(r => r.Id).ToArray(),
                "F1: B01, B02, B03, B04");
            CollectionAssert.AreEqual(
                new[] { RelicIds.BossGraveKey, RelicIds.BossSealPouch, RelicIds.BossCrownShard },
                _catalog.FloorEligibleBossRelics(2).Select(r => r.Id).ToArray(),
                "F2: B01, B03, B04 (B02 제외)");
            CollectionAssert.AreEqual(
                new[] { RelicIds.BossGraveKey, RelicIds.BossCrownShard },
                _catalog.FloorEligibleBossRelics(3).Select(r => r.Id).ToArray(),
                "F3: B01, B04");
            CollectionAssert.AreEqual(
                new[] { RelicIds.BossGraveKey, RelicIds.BossCrownShard },
                _catalog.FloorEligibleBossRelics(4).Select(r => r.Id).ToArray(),
                "F4: B01, B04");
            CollectionAssert.IsEmpty(_catalog.FloorEligibleBossRelics(5), "F5: 보스 유물 없음");

            var run = NewRun("RUN-030B-BOSS", 3004L);
            var rng = new BattleRandom(3004);
            long rngBefore = rng.ConsumedCount;

            // 비허용 층 직접 부여 거부 (B02 on F2, B03 on F3, B01 on F5)
            Assert.IsFalse(RelicAcquisition.TryGrant(run, _catalog, RelicIds.BossAntidoteMoss, RelicAcquireChannel.BossReward, "BOSS:F2:B02", out _, out var f2b02, floorOverride: 2));
            Assert.AreEqual(RelicAcquireStatus.FloorIneligible, f2b02);
            Assert.IsFalse(RelicAcquisition.TryGrant(run, _catalog, RelicIds.BossSealPouch, RelicAcquireChannel.BossReward, "BOSS:F3:B03", out _, out var f3b03, floorOverride: 3));
            Assert.AreEqual(RelicAcquireStatus.FloorIneligible, f3b03);
            Assert.IsFalse(RelicAcquisition.TryGrant(run, _catalog, RelicIds.BossGraveKey, RelicAcquireChannel.BossReward, "BOSS:F5:B01", out _, out var f5b01, floorOverride: 5));
            Assert.AreEqual(RelicAcquireStatus.FloorIneligible, f5b01);

            // F5 보스 보상 후보 조회 및 추첨: 보스 유물 생성 안 함, 대체 골드 0, RNG 소비 0
            var f5Cand = RelicAcquisition.GetCandidates(run, _catalog, RelicAcquireChannel.BossReward, floorOverride: 5);
            Assert.AreEqual(RelicAcquireStatus.FloorIneligible, f5Cand.Status);
            Assert.IsEmpty(f5Cand.Candidates);
            Assert.AreEqual(0, f5Cand.FallbackGold);

            var f5Roll = RelicAcquisition.RollAndGrant(run, _catalog, RelicAcquireChannel.BossReward, rng, "BOSS:F5", floorOverride: 5);
            Assert.AreEqual(RelicAcquireStatus.FloorIneligible, f5Roll.Status);
            Assert.IsNull(f5Roll.Selected);
            Assert.IsNull(f5Roll.GrantedRecord);
            Assert.AreEqual(0, f5Roll.FallbackGold);
            Assert.AreEqual(rngBefore, rng.ConsumedCount, "F5 보스 유물 미연결 시 RNG 미소비");

            // 보유 유물 제외 후 층별 후보 계산 (F1에서 B01 획득 -> F2 후보는 B03, B04만 남음)
            Assert.IsTrue(RelicAcquisition.TryGrant(run, _catalog, RelicIds.BossGraveKey, RelicAcquireChannel.BossReward, "BOSS:F1", out _, out _, floorOverride: 1));
            var f2AfterB01 = RelicAcquisition.GetCandidates(run, _catalog, RelicAcquireChannel.BossReward, floorOverride: 2);
            CollectionAssert.AreEqual(
                new[] { RelicIds.BossSealPouch, RelicIds.BossCrownShard },
                f2AfterB01.Candidates.Select(r => r.Id).ToArray());
        }

        // =========================================================================
        // G04. 고갈 처리 (일부 소진 / 전체 소진 / 대체 골드 0 / 임의 대체 없음 / RNG 0)
        // =========================================================================

        [Test]
        public void G04_NormalPoolExhaustion_ReturnsEmptyWithZeroFallbackGoldZeroReplacementAndZeroRng_StartEmptyIsDataError()
        {
            var run = NewRun("RUN-030B-EXH", 3005L);
            run.Gold = 75;
            var rng = new BattleRandom(3005);

            // 일반 유물 8종 순차 획득 (8 -> 7 -> ... -> 1 -> 0)
            var acquiredIds = new HashSet<string>(StringComparer.Ordinal);
            for (int step = 1; step <= 8; step++)
            {
                var beforeCand = RelicAcquisition.GetCandidates(run, _catalog, RelicAcquireChannel.EliteReward);
                Assert.AreEqual(9 - step, beforeCand.Candidates.Count);
                var rolled = RelicAcquisition.RollAndGrant(run, _catalog, RelicAcquireChannel.EliteReward, rng, $"GRANT:{step}");
                Assert.AreEqual(RelicAcquireStatus.Ok, rolled.Status);
                Assert.IsNotNull(rolled.Selected);
                Assert.AreEqual(RelicCategory.Normal, rolled.Selected.Category, "일반 풀 채널에 보스 유물이 편입되지 않는다");
                Assert.IsTrue(acquiredIds.Add(rolled.Selected.Id), "중복 획득 불가");
            }
            Assert.AreEqual(8, run.Relics.Count);

            // 8종 모두 보유 후 정예·상점·이벤트 모두 L02 정상 소진
            long rngAfterAll8 = rng.ConsumedCount;
            foreach (var channel in new[] { RelicAcquireChannel.EliteReward, RelicAcquireChannel.Shop, RelicAcquireChannel.Event })
            {
                var cand = RelicAcquisition.GetCandidates(run, _catalog, channel);
                Assert.AreEqual(RelicAcquireStatus.PoolExhausted, cand.Status);
                Assert.IsTrue(cand.IsExhausted);
                Assert.IsEmpty(cand.Candidates);
                Assert.AreEqual(0, cand.FallbackGold);

                var roll = RelicAcquisition.RollAndGrant(run, _catalog, channel, rng, $"EXH:{channel}");
                Assert.AreEqual(RelicAcquireStatus.PoolExhausted, roll.Status);
                Assert.IsNull(roll.Selected, "고갈 시 임의 대체 유물 또는 보스 풀 편입 금지");
                Assert.IsNull(roll.GrantedRecord);
                Assert.AreEqual(0, roll.FallbackGold, "고갈 시 대체 골드 지급 금지 (RD-12 L02)");
            }
            Assert.AreEqual(75, run.Gold, "고갈 후 런 골드 변화 0");
            Assert.AreEqual(8, run.Relics.Count, "고갈 후 런 유물 변화 0");
            Assert.AreEqual(rngAfterAll8, rng.ConsumedCount, "후보 0 고갈 상태에서는 RNG를 소비하지 않는다");

            // 시작 시 일반 풀 자체가 비어 있으면 정상 소진이 아니라 데이터 오류 (RD-12 L02, RD-17 §1)
            var emptyCatalog = new RelicCatalog();
            var freshRun = NewRun("RUN-030B-EMPTYCAT", 3006L);
            var startEmpty = RelicAcquisition.GetCandidates(freshRun, emptyCatalog, RelicAcquireChannel.RunStart);
            Assert.AreEqual(RelicAcquireStatus.InvalidPoolData, startEmpty.Status);
        }

        // =========================================================================
        // G06. 공식 추적 테스트 T21-12 (IMP-030B 담당 범위: 층별 보스 풀 및 L02 정상 소진)
        // =========================================================================

        [Test]
        public void G06_T21_12_BossPoolExhaustionAfterF1B01AndF2B04_F3AndF4ReturnEmptyWithZeroFallbackGoldAndZeroRng()
        {
            // RD-21 §21 T21-12 (IMP-030B 담당: 1F B01, 2F B04 보유 후 3F·4F 보스 승리 -> 적격 후보 0 -> L02 정상 소진, 대체 골드 0)
            // (참고: B01의 전투 중 첫 피격 고정 감소 +1 실행 계약은 IMP-077 담당 범위)
            var run = NewRun("RUN-T21-12", 2112L);
            run.Gold = 120;
            var rng = new BattleRandom(2112);

            // 1F 보스 승리: B01 획득
            Assert.IsTrue(RelicAcquisition.TryGrant(run, _catalog, RelicIds.BossGraveKey, RelicAcquireChannel.BossReward, "BOSS:F1", out _, out var f1Res, floorOverride: 1));
            Assert.AreEqual(RelicAcquireStatus.Ok, f1Res);

            // 2F 보스 승리: B04 획득
            Assert.IsTrue(RelicAcquisition.TryGrant(run, _catalog, RelicIds.BossCrownShard, RelicAcquireChannel.BossReward, "BOSS:F2", out _, out var f2Res, floorOverride: 2));
            Assert.AreEqual(RelicAcquireStatus.Ok, f2Res);

            long rngBefore = rng.ConsumedCount;

            // 3F 보스 승리: F3 적격 풀 {B01, B04} 모두 보유 -> 적격 후보 0 -> L02 정상 소진 (B02/B03/일반 유물 편입 금지, 대체 골드 0)
            var f3Cand = RelicAcquisition.GetCandidates(run, _catalog, RelicAcquireChannel.BossReward, floorOverride: 3);
            Assert.AreEqual(RelicAcquireStatus.PoolExhausted, f3Cand.Status);
            Assert.IsEmpty(f3Cand.Candidates);
            Assert.AreEqual(0, f3Cand.FallbackGold);

            var f3Roll = RelicAcquisition.RollAndGrant(run, _catalog, RelicAcquireChannel.BossReward, rng, "BOSS:F3", floorOverride: 3);
            Assert.AreEqual(RelicAcquireStatus.PoolExhausted, f3Roll.Status);
            Assert.IsNull(f3Roll.Selected);
            Assert.IsNull(f3Roll.GrantedRecord);
            Assert.AreEqual(0, f3Roll.FallbackGold);

            // 4F 보스 승리: F4 적격 풀 {B01, B04} 모두 보유 -> 동일하게 L02 정상 소진
            var f4Roll = RelicAcquisition.RollAndGrant(run, _catalog, RelicAcquireChannel.BossReward, rng, "BOSS:F4", floorOverride: 4);
            Assert.AreEqual(RelicAcquireStatus.PoolExhausted, f4Roll.Status);
            Assert.IsNull(f4Roll.Selected);
            Assert.IsNull(f4Roll.GrantedRecord);
            Assert.AreEqual(0, f4Roll.FallbackGold);

            Assert.AreEqual(120, run.Gold, "3F·4F 보스 풀 고갈 시 대체 골드 0");
            CollectionAssert.AreEqual(new[] { RelicIds.BossGraveKey, RelicIds.BossCrownShard }, run.Relics, "B02/B03/일반 유물 대체 금지");
            Assert.AreEqual(rngBefore, rng.ConsumedCount, "고갈 시 RNG 소비 0");
        }

        // =========================================================================
        // G05. 프로필 해금 스냅샷 분리, IMP-028 계약 및 기존 제품 경로 회귀
        // =========================================================================

        [Test]
        public void G05_ProfileUnlockSnapshotSeparation_ReadOnlyProfilePreserved_AndExistingImp028StartGuardMaintained()
        {
            // 해금 조건이 필요한 테스트 전용 유물 정의를 포함한 카탈로그 (공식 12종은 해금 조건 없음)
            var gatedCatalog = RelicCatalog.CreateOfficial();
            const string gatedRelicId = "TEST_GATED_RELIC";
            const string unlockKey = "UNL_RELIC_TEST";
            gatedCatalog.Add(new RelicDefinition(
                gatedRelicId,
                RelicCategory.Normal,
                RelicPoolIds.Normal,
                new[] { 1, 2, 3, 4, 5 },
                weight: 1,
                requiredUnlockId: unlockKey));

            var meta = MetaSaveDTO.New();
            var profileLocked = RunStartProfile.FromMeta(meta);
            var startLocked = ClassSelectionFlow.TryStartNewRun("RUN-LOCKED", 3010L, "NEC", profileLocked);
            Assert.IsTrue(startLocked.Started);
            var runLocked = startLocked.Run;

            // 해금 스냅샷에 없으면 후보 제외 및 직접 획득 거부
            var lockedCands = RelicAcquisition.GetCandidates(runLocked, gatedCatalog, RelicAcquireChannel.EliteReward);
            Assert.IsFalse(lockedCands.Candidates.Any(c => c.Id == gatedRelicId), "미해금 유물은 후보에서 제외");
            Assert.IsFalse(RelicAcquisition.TryGrant(runLocked, gatedCatalog, gatedRelicId, RelicAcquireChannel.EliteReward, "GATED:1", out _, out var lockStatus));
            Assert.AreEqual(RelicAcquireStatus.LockedByProfileSnapshot, lockStatus);

            // 이후 원본 프로필 메타가 바뀌어도 기존 런의 읽기 전용 스냅샷은 영향받지 않는다
            meta.UnlockedRelics.Add(unlockKey);
            Assert.IsFalse(runLocked.UnlockedRelicsAtStart.Contains(unlockKey));
            Assert.IsFalse(RelicAcquisition.TryGrant(runLocked, gatedCatalog, gatedRelicId, RelicAcquireChannel.EliteReward, "GATED:2", out _, out var stillLocked));
            Assert.AreEqual(RelicAcquireStatus.LockedByProfileSnapshot, stillLocked);

            // 새 스냅샷으로 시작한 런에서는 해금 유물이 후보에 포함되고 획득 가능하며, 런 소유가 프로필을 변경하지 않는다
            var profileUnlocked = RunStartProfile.FromMeta(meta);
            var runUnlocked = ClassSelectionFlow.TryStartNewRun("RUN-UNLOCKED", 3011L, "NEC", profileUnlocked).Run;
            Assert.IsTrue(RelicAcquisition.GetCandidates(runUnlocked, gatedCatalog, RelicAcquireChannel.EliteReward).Candidates.Any(c => c.Id == gatedRelicId));
            Assert.IsTrue(RelicAcquisition.TryGrant(runUnlocked, gatedCatalog, gatedRelicId, RelicAcquireChannel.EliteReward, "GATED:3", out _, out var okUnlock));
            Assert.AreEqual(RelicAcquireStatus.Ok, okUnlock);
            CollectionAssert.AreEqual(new[] { unlockKey }, profileUnlocked.UnlockedRelics, "런 유물 획득이 읽기 전용 프로필 스냅샷을 바꾸지 않는다");

            // 기존 시작 유물 소유 기록 동기화 + IMP-028 정산 대기 차단 회귀 유지
            Assert.IsTrue(runUnlocked.HasRelic(ClassSelectionFlow.StartRelic("NEC")));
            Assert.IsTrue(runUnlocked.OwnedRelicRecords.Any(r => r.RelicId == ClassSelectionFlow.StartRelic("NEC") && r.Source == RelicAcquireChannel.RunStart));
            var pendingProfile = RunStartProfile.FromMeta(meta, new SaveData { RunId = "PENDING-1", Phase = RunSavePhase.SettlementPending });
            Assert.AreEqual(RunStartStatus.PendingSettlement, ClassSelectionFlow.TryStartNewRun("RUN-BLOCKED", 3012L, "NEC", pendingProfile).Status);
        }

        [Test]
        public void G05_RealProductPaths_RewardEventShopAndBattleStart_EnforceDuplicateGuardAndOwnershipRecords()
        {
            var run = NewRun("RUN-030B-PROD", 3020L, startRelics: new[] { "REL_BLOOD_CHALICE" });
            Assert.IsTrue(run.HasRelic("REL_BLOOD_CHALICE"));
            Assert.AreEqual(1, run.OwnedRelicRecords.Count);

            // 1) RewardFlow.Confirm: 이미 보유한 선택 유물은 원자적으로 거부(골드·덱·확정 불변), 신규 보스 유물은 소유 기록에 등록
            var dupReward = new PendingReward
            {
                NodeId = "F1-N5",
                Source = RewardSource.Elite,
                Gold = 10,
                RelicChoices = new List<string> { "REL_BLOOD_CHALICE" }
            };
            int goldBeforeDupReward = run.Gold;
            Assert.IsFalse(RewardFlow.Confirm(run, dupReward, cardIndex: null, relicIndex: 0), "이미 보유한 선택 유물은 보상 확정 전 거부");
            Assert.IsFalse(dupReward.Confirmed);
            Assert.AreEqual(goldBeforeDupReward, run.Gold);
            Assert.AreEqual(1, run.Relics.Count(r => r == "REL_BLOOD_CHALICE"), "RewardFlow.Confirm 중복 유물 추가 방지");

            var newReward = new PendingReward
            {
                NodeId = "F1-N9",
                Source = RewardSource.Boss,
                Gold = 0,
                AutoRelic = "REL_BOSS_1F"
            };
            Assert.IsTrue(RewardFlow.Confirm(run, newReward, cardIndex: null, relicIndex: null));
            Assert.IsTrue(run.HasRelic("REL_BOSS_1F"));
            Assert.IsTrue(run.OwnedRelicRecords.Any(r => r.RelicId == "REL_BOSS_1F" && r.Source == RelicAcquireChannel.BossReward));

            // 2) EventFlow.Confirm: 중복 유물 추가 방지 + 신규 유물은 소유 기록에 등록
            var evt = new EventOutcome
            {
                NodeId = "F1-N3",
                EventId = "EVT_DEVIL_PACT",
                Option = 2,
                RelicChoices = new List<string> { "REL_BLOOD_CHALICE", "REL_COM_001" }
            };
            Assert.IsTrue(EventFlow.Confirm(run, _data, evt, new EventChoice { RelicIndex = 1 }));
            Assert.IsTrue(run.HasRelic("REL_COM_001"));
            Assert.IsTrue(run.OwnedRelicRecords.Any(r => r.RelicId == "REL_COM_001" && r.Source == RelicAcquireChannel.Event));

            // 3) RunBattle.Start 회귀: 보유 유물이 전투 컨텍스트에 정상 전달
            var battle = RunBattle.Start(run, _data);
            CollectionAssert.AreEqual(run.Relics, battle.Relics);
            battle.EndBattleCleanup();

            // 4) ShopFlow.Buy: 유물 구매 시 소유 기록 등록, 이미 보유한 유물 구매 시도 시 골드 차감 전 거부
            var shopRun = NewRun("RUN-030B-SHOP", 3021L);
            shopRun.Floor = 2;
            shopRun.StageIndex = 5; // F2-N6 (Shop)
            shopRun.Gold = 500;
            Assert.IsTrue(ShopFlow.Enter(shopRun, _data));
            var relicOffer = ShopFlow.Offers(shopRun, _data).FirstOrDefault(o => o.Kind == ShopItemKind.Relic && !o.Sold);
            Assert.IsNotNull(relicOffer);
            Assert.IsTrue(ShopFlow.Buy(shopRun, _data, relicOffer.Slot));
            Assert.IsTrue(shopRun.HasRelic(relicOffer.Id));
            Assert.IsTrue(shopRun.OwnedRelicRecords.Any(r => r.RelicId == relicOffer.Id && r.Source == RelicAcquireChannel.Shop));

            // 동일 유물을 이미 보유한 상태에서 슬롯 재구매 시도 -> 거부 및 골드 불변
            shopRun.Shop.PurchasedSlots.Remove(relicOffer.Slot);
            int goldBeforeDup = shopRun.Gold;
            Assert.IsFalse(ShopFlow.Buy(shopRun, _data, relicOffer.Slot), "이미 보유한 유물 상점 구매는 골드 차감 전 거부");
            Assert.AreEqual(goldBeforeDup, shopRun.Gold);
        }

        [Test]
        public void Determinism_SameSeedAndInputsProduceIdenticalCandidateOrderRollsAndInstanceIds()
        {
            string RunSequence()
            {
                var run = NewRun("DET-030B", 99030L);
                var rng = new BattleRandom(Seeds.StreamSeed(run.RngSeed, RngStreamKind.Reward, run.Floor, run.StageIndex));
                var rStart = RelicAcquisition.RollAndGrant(run, _catalog, RelicAcquireChannel.RunStart, rng, "START");
                var rElite = RelicAcquisition.RollAndGrant(run, _catalog, RelicAcquireChannel.EliteReward, rng, "ELITE:1");
                var rBoss1 = RelicAcquisition.RollAndGrant(run, _catalog, RelicAcquireChannel.BossReward, rng, "BOSS:F1", floorOverride: 1);
                var rBoss2 = RelicAcquisition.RollAndGrant(run, _catalog, RelicAcquireChannel.BossReward, rng, "BOSS:F2", floorOverride: 2);
                return string.Join("|",
                    rStart.GrantedRecord.InstanceId, rStart.Selected.Id,
                    rElite.GrantedRecord.InstanceId, rElite.Selected.Id,
                    rBoss1.GrantedRecord.InstanceId, rBoss1.Selected.Id,
                    rBoss2.GrantedRecord.InstanceId, rBoss2.Selected.Id,
                    rng.ConsumedCount);
            }

            Assert.AreEqual(RunSequence(), RunSequence(), "동일 시드·동일 입력은 후보 순서·추첨·인스턴스 ID·RNG 소비가 완전히 일치");
        }

        // =========================================================================
        // PM 추가 검증 CHECK-01 ~ CHECK-04 확정 결함 재발 방지 계약 테스트
        // =========================================================================

        [Test]
        public void Check01_Official12HaveNoUnlockRequirement_AndUnlockedRelicsAtStartSnapshotIsImmutable()
        {
            // 공식 유물 16종(시작 4 + 일반 8 + 보스 4)은 별도 해금 조건이 없는 기본 허용 정의 (RD-13 §§1·6, RD-17 §§1·3·3.5, RD-18 부록 §5)
            Assert.AreEqual(16, _catalog.All.Count);
            Assert.IsTrue(_catalog.All.All(d => string.IsNullOrEmpty(d.RequiredUnlockId)), "공식 16종은 RequiredUnlockId가 없다");

            var meta = MetaSaveDTO.New();
            var profile = RunStartProfile.FromMeta(meta);
            var run = ClassSelectionFlow.TryStartNewRun("RUN-CHK01", 3101L, "NEC", profile).Run;

            // 빈 해금 스냅샷에서도 공식 일반 8종은 모두 적격
            var normalCands = RelicAcquisition.GetCandidates(run, _catalog, RelicAcquireChannel.EliteReward);
            Assert.AreEqual(RelicAcquireStatus.Ok, normalCands.Status);
            Assert.AreEqual(8, normalCands.Candidates.Count);

            // UnlockedRelicsAtStart는 외부에서 직접 수정할 수 없는 읽기 전용 스냅샷이어야 한다
            Assert.IsNotInstanceOf<List<string>>(run.UnlockedRelicsAtStart, "외부에서 List<string>으로 직접 수정 불가");
            var asList = run.UnlockedRelicsAtStart as IList<string>;
            if (asList != null)
            {
                Assert.Throws<NotSupportedException>(() => asList.Add("UNL_RELIC_BYPASS"));
            }
            Assert.IsEmpty(run.UnlockedRelicsAtStart);
        }

        [Test]
        public void Check02_OfficialRelicsAndUnknownIdsCannotBypassValidationThroughPublicApiOrProductPaths()
        {
            var run = NewRun("RUN-CHK02", 3102L);
            run.Floor = 2;
            run.Gold = 100;
            int deckCountBefore = run.Deck.Count;

            // 1) 공개 RunState.TryAcquireRelic: 비허용 층(2F B02, 3F B03, 5F B01), 채널 불일치, 미등록 ID 전부 거부
            Assert.IsFalse(run.TryAcquireRelic(RelicIds.BossAntidoteMoss, RelicAcquireChannel.BossReward, out _, out var sF2B02, "CHK02:F2B02"));
            Assert.AreEqual(RelicAcquireStatus.FloorIneligible, sF2B02);

            run.Floor = 3;
            Assert.IsFalse(run.TryAcquireRelic(RelicIds.BossSealPouch, RelicAcquireChannel.BossReward, out _, out var sF3B03, "CHK02:F3B03"));
            Assert.AreEqual(RelicAcquireStatus.FloorIneligible, sF3B03);

            run.Floor = 5;
            Assert.IsFalse(run.TryAcquireRelic(RelicIds.BossGraveKey, RelicAcquireChannel.BossReward, out _, out var sF5B01, "CHK02:F5B01"));
            Assert.AreEqual(RelicAcquireStatus.FloorIneligible, sF5B01);

            run.Floor = 2;
            Assert.IsFalse(run.TryAcquireRelic(RelicIds.BossGraveKey, RelicAcquireChannel.Shop, out _, out var sShopBoss, "CHK02:SHOPBOSS"));
            Assert.AreEqual(RelicAcquireStatus.ChannelMismatch, sShopBoss);
            Assert.IsFalse(run.TryAcquireRelic(RelicIds.BossGraveKey, RelicAcquireChannel.Event, out _, out var sEvtBoss, "CHK02:EVTBOSS"));
            Assert.AreEqual(RelicAcquireStatus.ChannelMismatch, sEvtBoss);
            Assert.IsFalse(run.TryAcquireRelic(RelicIds.NormalBoneCharm, RelicAcquireChannel.BossReward, out _, out var sBossNorm, "CHK02:BOSSNORM"));
            Assert.AreEqual(RelicAcquireStatus.ChannelMismatch, sBossNorm);
            Assert.IsFalse(run.TryAcquireRelic("RD17-UNKNOWN", RelicAcquireChannel.EliteReward, out _, out var sUnknown, "CHK02:UNK"));
            Assert.AreEqual(RelicAcquireStatus.UnknownDefinition, sUnknown);

            // 2) 실제 제품 경로(RewardFlow.Confirm / EventFlow.Confirm)에서도 공식 유물 규칙 우회 불가
            var badBossReward = new PendingReward
            {
                NodeId = "F2-N9",
                Source = RewardSource.Boss,
                Gold = 30,
                AutoRelic = RelicIds.BossAntidoteMoss // F2에서 B02는 층 부적격
            };
            Assert.IsFalse(RewardFlow.Confirm(run, badBossReward, cardIndex: null, relicIndex: null), "F2 보스 보상에서 B02 지급 거부");
            Assert.IsFalse(badBossReward.Confirmed);

            var badEvent = new EventOutcome
            {
                NodeId = "F2-N3",
                EventId = "EVT_CURSED_CHEST",
                Option = 1,
                AutoRelic = RelicIds.BossGraveKey, // 이벤트에서 보스 유물 불가
                CursesToAdd = new List<string> { "CUR_003" }
            };
            Assert.IsFalse(EventFlow.Confirm(run, _data, badEvent, new EventChoice()), "이벤트에서 보스 유물 지급 거부");
            Assert.IsFalse(badEvent.Confirmed);

            var unknownEvent = new EventOutcome
            {
                NodeId = "F2-N3",
                EventId = "EVT_CURSED_CHEST",
                Option = 1,
                AutoRelic = "RD17-UNKNOWN"
            };
            Assert.IsFalse(EventFlow.Confirm(run, _data, unknownEvent, new EventChoice()), "이벤트에서 미등록 유물 지급 거부");

            // 거부 후 모든 상태 불변
            Assert.AreEqual(100, run.Gold);
            Assert.AreEqual(deckCountBefore, run.Deck.Count);
            Assert.AreEqual(0, run.Relics.Count);
            Assert.AreEqual(0, run.OwnedRelicRecords.Count);
            Assert.AreEqual(0, run.AppliedRelicGrantKeys.Count);

            // 3) 허용된 공식 유물 지급 및 기존 레거시 시작 유물 호환은 정상 동작
            run.Floor = 1;
            Assert.IsTrue(run.TryAcquireRelic(RelicIds.BossAntidoteMoss, RelicAcquireChannel.BossReward, out var okRec, out var okStatus, "CHK02:F1B02"));
            Assert.AreEqual(RelicAcquireStatus.Ok, okStatus);
            Assert.AreEqual(RelicIds.BossAntidoteMoss, okRec.RelicId);

            var legacyRun = NewRun("RUN-CHK02-LEG", 3103L, startRelics: new[] { "REL_BLOOD_CHALICE" });
            Assert.IsTrue(legacyRun.HasRelic("REL_BLOOD_CHALICE"));
            Assert.AreEqual(1, legacyRun.OwnedRelicRecords.Count);
        }

        [Test]
        public void Check03_RewardAndEventConfirmAreAtomicOnRelicFailure_WhileNormalExhaustionAndAutoBossDuplicateSkipSucceed()
        {
            var run = NewRun("RUN-CHK03", 3104L, startRelics: new[] { "REL_COM_001", "REL_BOSS_5F" });
            run.Gold = 50;
            int hpBefore = run.CurrentHp;
            int maxHpBefore = run.MaxHp;
            int deckBefore = run.Deck.Count;
            int recordsBefore = run.OwnedRelicRecords.Count;
            int keysBefore = run.AppliedRelicGrantKeys.Count;

            // 1) 이벤트 선택 유물 실패(이미 보유) -> 저주·HP·MaxHP·골드·확정 상태 일체 무변경
            var dupEvtChoice = new EventOutcome
            {
                NodeId = "F1-N3",
                EventId = "EVT_DEVIL_PACT",
                Option = 2,
                MaxHpDelta = -8,
                GoldDelta = -10,
                CursesToAdd = new List<string> { "CUR_002" },
                RelicChoices = new List<string> { "REL_COM_001" }
            };
            Assert.IsFalse(EventFlow.Confirm(run, _data, dupEvtChoice, new EventChoice { RelicIndex = 0 }));
            Assert.IsFalse(dupEvtChoice.Confirmed);
            Assert.AreEqual(hpBefore, run.CurrentHp);
            Assert.AreEqual(maxHpBefore, run.MaxHp);
            Assert.AreEqual(50, run.Gold);
            Assert.AreEqual(deckBefore, run.Deck.Count);
            Assert.AreEqual(recordsBefore, run.OwnedRelicRecords.Count);
            Assert.AreEqual(keysBefore, run.AppliedRelicGrantKeys.Count);

            // 2) 이벤트 자동 유물 실패(이미 보유) -> 저주 추가 없이 원자적 거부
            var dupEvtAuto = new EventOutcome
            {
                NodeId = "F1-N3",
                EventId = "EVT_CURSED_CHEST",
                Option = 1,
                AutoRelic = "REL_COM_001",
                CursesToAdd = new List<string> { "CUR_003" }
            };
            Assert.IsFalse(EventFlow.Confirm(run, _data, dupEvtAuto, new EventChoice()));
            Assert.IsFalse(dupEvtAuto.Confirmed);
            Assert.AreEqual(deckBefore, run.Deck.Count);

            // 3) 보상 선택 유물 실패(이미 보유) -> 골드·카드·확정 상태 무변경
            var dupEliteReward = new PendingReward
            {
                NodeId = "F1-N5",
                Source = RewardSource.Elite,
                Gold = 25,
                CardChoices = new List<string> { "NEC_MON_001" },
                RelicChoices = new List<string> { "REL_COM_001" }
            };
            Assert.IsFalse(RewardFlow.Confirm(run, dupEliteReward, cardIndex: 0, relicIndex: 0));
            Assert.IsFalse(dupEliteReward.Confirmed);
            Assert.AreEqual(50, run.Gold);
            Assert.AreEqual(deckBefore, run.Deck.Count);

            // 4) 정상 고갈(후보 없음) 보상은 다른 보상(골드·카드) 정상 확정 (RD-12 L02)
            var exhaustedReward = new PendingReward
            {
                NodeId = "F1-N5",
                Source = RewardSource.Elite,
                Gold = 20,
                CardChoices = new List<string> { "NEC_MON_001" }
            };
            Assert.IsTrue(RewardFlow.Confirm(run, exhaustedReward, cardIndex: 0, relicIndex: null));
            Assert.IsTrue(exhaustedReward.Confirmed);
            Assert.AreEqual(70, run.Gold);
            Assert.AreEqual(deckBefore + 1, run.Deck.Count);

            // 5) 이미 보유한 자동 보스 유물(AutoRelic)은 중복 추가 없이 나머지 보상을 정상 확정 (레거시 D-16 / L02 호환)
            var ownedAutoBoss = new PendingReward
            {
                NodeId = "F5-N9",
                Source = RewardSource.Boss,
                Gold = 15,
                AutoRelic = "REL_BOSS_5F"
            };
            Assert.IsTrue(RewardFlow.Confirm(run, ownedAutoBoss, cardIndex: null, relicIndex: null));
            Assert.IsTrue(ownedAutoBoss.Confirmed);
            Assert.AreEqual(85, run.Gold);
            Assert.AreEqual(1, run.Relics.Count(r => r == "REL_BOSS_5F"));
            Assert.AreEqual(recordsBefore, run.OwnedRelicRecords.Count);
        }

        [Test]
        public void Check04_OwnershipCollectionsAreReadOnly_AndRestoredRunBlocksReacquisitionWithMonotonicOrder()
        {
            // 시작 유물 중복 입력 정리 및 읽기 전용 컬렉션 경계 검증
            var run = NewRun("RUN-CHK04", 3105L, startRelics: new[] { "REL_BLOOD_CHALICE", "REL_BLOOD_CHALICE", "REL_COM_001" });
            CollectionAssert.AreEqual(new[] { "REL_BLOOD_CHALICE", "REL_COM_001" }, run.Relics);
            Assert.AreEqual(2, run.OwnedRelicRecords.Count);
            Assert.AreEqual(1, run.OwnedRelicRecords[0].AcquisitionOrder);
            Assert.AreEqual(2, run.OwnedRelicRecords[1].AcquisitionOrder);
            Assert.AreNotEqual(run.OwnedRelicRecords[0].InstanceId, run.OwnedRelicRecords[1].InstanceId);

            Assert.IsNotInstanceOf<List<RunRelicRecord>>(run.OwnedRelicRecords, "OwnedRelicRecords는 외부에서 List로 수정 불가");
            Assert.IsNotInstanceOf<HashSet<string>>(run.AppliedRelicGrantKeys, "AppliedRelicGrantKeys는 외부에서 HashSet으로 수정 불가");
            var recList = run.OwnedRelicRecords as IList<RunRelicRecord>;
            if (recList != null)
            {
                Assert.Throws<NotSupportedException>(() => recList.Clear());
            }

            // 기존 저장/복원 후 보유 유물 재획득 차단 및 신규 유물 획득 순서 단조 증가 확인
            var savedJson = SaveJson.Write(RunSave.Capture(run, RunSavePhase.Map));
            var restored = RunSave.Restore(SaveJson.Read(savedJson));
            CollectionAssert.AreEqual(new[] { "REL_BLOOD_CHALICE", "REL_COM_001" }, restored.Relics);
            Assert.IsTrue(restored.HasRelic("REL_BLOOD_CHALICE"));
            Assert.IsTrue(restored.HasRelic("REL_COM_001"));

            // 복원된 유물 재획득 거부
            var dupAfterRestore = new EventOutcome
            {
                NodeId = "F1-N3",
                EventId = "EVT_CURSED_CHEST",
                Option = 1,
                AutoRelic = "REL_COM_001"
            };
            Assert.IsFalse(EventFlow.Confirm(restored, _data, dupAfterRestore, new EventChoice()), "복원된 유물 재획득 차단");

            // 복원 이후 신규 공식 유물 획득 시 기존 2개 뒤인 순번 3으로 단조 증가
            Assert.IsTrue(restored.TryAcquireRelic(RelicIds.NormalBoneCharm, RelicAcquireChannel.EliteReward, out var newRec, out var newStatus, "POST-RESTORE:1"));
            Assert.AreEqual(RelicAcquireStatus.Ok, newStatus);
            Assert.AreEqual(3, newRec.AcquisitionOrder, "복원된 기존 유물 2개 뒤 순번 3 부여");
            Assert.IsTrue(restored.IdRegistry.Validate(newRec.InstanceId, RunInstanceKind.Relic).IsValid);
        }

        [Test]
        public void ParallelIntegration_Imp029aMapAndImp030bRelicOwnership_CoexistDeterministicallyAndIndependently()
        {
            var meta = MetaSaveDTO.New();
            var profile = RunStartProfile.FromMeta(meta);

            var startA = ClassSelectionFlow.TryStartNewRun("RUN-INT-A", 293001L, "NEC", profile);
            var startB = ClassSelectionFlow.TryStartNewRun("RUN-INT-B", 293001L, "NEC", profile);
            Assert.IsTrue(startA.Started);
            Assert.IsTrue(startB.Started);

            var runA = startA.Run;
            var runB = startB.Run;

            // 1) IMP-029A 5층 45노드 맵 최초 1회 생성 및 동일 시드 결정성
            Assert.IsNotNull(runA.Map);
            Assert.IsNotNull(runB.Map);
            Assert.AreEqual(45, runA.Map.Nodes.Count);
            var mapSigA = runA.Map.Nodes.Select(n => $"{n.Floor}:{n.Position}:{n.Kind}").ToArray();
            var mapSigB = runB.Map.Nodes.Select(n => $"{n.Floor}:{n.Position}:{n.Kind}").ToArray();
            CollectionAssert.AreEqual(mapSigA, mapSigB, "동일 시드 신규 런 맵 결정성 유지");

            // 2) 시작 유물 소유권·ID 레지스트리 정합성 및 런 간 격리
            Assert.AreEqual(1, runA.OwnedRelicRecords.Count);
            Assert.AreEqual(ClassSelectionFlow.StartRelic("NEC"), runA.OwnedRelicRecords[0].RelicId);
            Assert.IsTrue(runA.IdRegistry.Validate(runA.OwnedRelicRecords[0].InstanceId, RunInstanceKind.Relic).IsValid);

            // 3) 유물 추첨·지급이 맵과 맵 RNG·다른 런 소유권에 영향을 주지 않음
            var relicRngA = new BattleRandom(Seeds.StreamSeed(runA.RngSeed, RngStreamKind.Reward, runA.Floor, runA.StageIndex));
            var relicRngB = new BattleRandom(Seeds.StreamSeed(runB.RngSeed, RngStreamKind.Reward, runB.Floor, runB.StageIndex));
            var rollA = RelicAcquisition.RollAndGrant(runA, _catalog, RelicAcquireChannel.EliteReward, relicRngA, "INT:ELITE:A");
            Assert.AreEqual(RelicAcquireStatus.Ok, rollA.Status);
            Assert.IsFalse(runB.HasRelic(rollA.Selected.Id), "런 간 유물 소유권 격리");
            CollectionAssert.AreEqual(mapSigA, runA.Map.Nodes.Select(n => $"{n.Floor}:{n.Position}:{n.Kind}").ToArray(), "유물 획득이 맵을 변경하지 않는다");

            var rollB = RelicAcquisition.RollAndGrant(runB, _catalog, RelicAcquireChannel.EliteReward, relicRngB, "INT:ELITE:B");
            Assert.AreEqual(rollA.Selected.Id, rollB.Selected.Id, "맵 생성과 무관하게 동일 시드 유물 추첨 결정성 유지");

            // 4) 기존 정산 대기 차단(IMP-028) 및 전투·보상 경로 호환 유지
            var pendingProfile = RunStartProfile.FromMeta(meta, new SaveData { RunId = "PENDING-INT", Phase = RunSavePhase.SettlementPending });
            Assert.AreEqual(RunStartStatus.PendingSettlement, ClassSelectionFlow.TryStartNewRun("RUN-INT-BLK", 293002L, "NEC", pendingProfile).Status);

            var rewardA = RewardFlow.ForBattle(runA, NodeKind.Battle, _data);
            var rewardB = RewardFlow.ForBattle(runB, NodeKind.Battle, _data);
            Assert.AreEqual(rewardA.Gold, rewardB.Gold, "보상 RNG 계약 유지");

            var battle = RunBattle.Start(runA, _data);
            CollectionAssert.AreEqual(runA.Relics, battle.Relics);
            battle.EndBattleCleanup();
        }
    }
}
