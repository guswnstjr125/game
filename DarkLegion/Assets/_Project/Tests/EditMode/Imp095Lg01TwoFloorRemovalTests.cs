using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-095 (#391) LG-01 레거시 2층 모드 제거 집중 검증 (REVISION-DESIGN-01 DC-RUN-08, §15.2 LG-01).
    /// 모든 파일 I/O는 임시 격리 디렉터리에서만 수행하며 실제 사용자 저장 경로를 건드리지 않는다.
    /// </summary>
    [Category("IMP_095_LG01")]
    public sealed class Imp095Lg01TwoFloorRemovalTests
    {
        private const string OfficialContentFingerprint =
            "8a57833b3a778e0e0dae8c2154ee8242ef5b986c3cfb4110d301829e83af863f";

        private OfficialProductCatalog _official;
        private GameDataLoadResult _data;

        [SetUp]
        public void SetUp()
        {
            _official = OfficialBattleFixture.Catalog;
            _data = GameDataLoader.Load(StageOneBattleSim.Data());
        }

        private static string NewTempDir(string tag)
        {
            string dir = Path.Combine(Path.GetTempPath(), "dl-lg01-" + tag + "-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        private static void DeleteDir(string dir)
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        private static (bool exists, long size, string sha256, long mtimeTicks) FileFingerprint(string path)
        {
            if (!File.Exists(path)) return (false, 0, null, 0);
            byte[] bytes = File.ReadAllBytes(path);
            using (var sha = SHA256.Create())
            {
                string hex = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
                return (true, bytes.LongLength, hex, File.GetLastWriteTimeUtc(path).Ticks);
            }
        }

        private static RunStartProfile UnlockedAllProfile()
        {
            var meta = MetaSaveDTO.New();
            foreach (var cls in new[] { "NEC", "ELE", "BEA", "HOL" })
                if (!meta.UnlockedClasses.Contains(cls)) meta.UnlockedClasses.Add(cls);
            return RunStartProfile.FromMeta(meta);
        }

        private static NodeCompletionResult ConfirmAndComplete(RunState run)
        {
            string nid = run.CurrentNodeId;
            Assert.IsTrue(RunProgression.TryConfirmNodeEffect(run, run.RunId, nid, "LG01:" + nid, out _, out var st, "LG01"), st.ToString());
            Assert.IsTrue(RunProgression.TryCompleteNode(run, run.RunId, nid, out var res), res?.Status.ToString());
            return res;
        }

        // V01: RunMode.TwoFloors 및 Stage1Build 부재, 열거값 번호(FiveFloors=1) 보존, v1 저장 복원 거부
        [Test]
        public void V01_LegacyTwoFloorModeSymbolsAreRemoved_AndEnumNumberingIsPreserved()
        {
            var names = Enum.GetNames(typeof(RunMode));
            CollectionAssert.AreEqual(new[] { "FiveFloors" }, names, "RunMode에는 FiveFloors만 남아야 한다");
            Assert.AreEqual(1, (int)RunMode.FiveFloors, "LG-08: 열거값 번호 1 보존");
            Assert.Throws<ArgumentOutOfRangeException>(() => new RunState((RunMode)0), "제거된 TwoFloors(0) 생성 차단");

            const BindingFlags any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
            Assert.IsNull(typeof(RunState).GetProperty("Stage1Build", any), "Stage1Build 속성 제거");
            Assert.IsNull(typeof(RunMap).GetMethod("KindOf", new[] { typeof(int), typeof(int), typeof(bool) }), "stage1Build 맵 오버로드 제거");
            Assert.IsNull(typeof(CardPool).GetMethod("Candidates", new[] { typeof(CardCatalog), typeof(int), typeof(string), typeof(NodeKind), typeof(bool) }), "CardPool.Candidates stage1 오버로드 제거 (PM-F02)");

            var defaultRun = new RunState();
            Assert.AreEqual(RunMode.FiveFloors, defaultRun.Mode);
            Assert.AreEqual(5, defaultRun.LastFloor);

            // 레거시 v1(2층) SaveData는 RunSave.Restore에서 거부된다
            var v1Save = new SaveData { SaveVersion = 1, RunId = "LEGACY-V1" };
            Assert.Throws<InvalidOperationException>(() => RunSave.Restore(v1Save), "v1 2층 저장 복원 차단");
        }

        // V02, V03: 공식 4클래스 신규 런이 항상 5층 45노드 계약을 사용하며 UI 모드 선택에 2층이 없다
        [TestCase("NEC", "RD17-S01")]
        [TestCase("ELE", "RD17-S02")]
        [TestCase("BEA", "RD17-S03")]
        [TestCase("HOL", "RD17-S04")]
        public void V02_V03_AllFourOfficialClasses_StartFiveFloor45NodeRun(string classId, string starterRelic)
        {
            var started = _official.TryStartOfficialRun("LG01-START-" + classId, 101L, classId, UnlockedAllProfile());
            Assert.IsTrue(started.Started, started.Status.ToString());
            var run = started.Run;
            Assert.AreEqual(RunMode.FiveFloors, run.Mode);
            Assert.AreEqual(5, run.LastFloor);
            Assert.AreEqual(OfficialContentFingerprint, run.ContentFingerprint);
            CollectionAssert.AreEqual(new[] { starterRelic }, run.Relics.ToArray());
            Assert.IsNotNull(run.Map);
            Assert.AreEqual(45, run.Map.Nodes.Count, "5층 x 9노드 = 45노드");
            Assert.AreEqual(15, run.Map.Nodes.Count(n => n.Kind == NodeKind.Battle));
            Assert.AreEqual(5, run.Map.Nodes.Count(n => n.Kind == NodeKind.Elite));
            Assert.AreEqual(4, run.Map.Nodes.Count(n => n.Kind == NodeKind.Shop));
            Assert.AreEqual(6, run.Map.Nodes.Count(n => n.Kind == NodeKind.Event));
            Assert.AreEqual(10, run.Map.Nodes.Count(n => n.Kind == NodeKind.Rest));
            Assert.AreEqual(5, run.Map.Nodes.Count(n => n.Kind == NodeKind.Boss));
            Assert.AreEqual(5, new RunMapSession(run, _data).Capture().Floors);
        }

        // V04, V05, V06, V07, V08: 1→2→3→4→5층 전이, 특히 2층 보스 승리 시 종료·정산 없이 3층 진입, 5층 보스 승리 시 최종 정산 1회
        [Test]
        public void V04_To_V08_FloorTransitionsThroughFloor5_F2BossNeverEndsRun_AndF5BossSettlesOnce()
        {
            var profile = PlayerProfile.New();
            var started = _official.TryStartOfficialRun("LG01-5F-FULL", 2026L, "NEC", RunStartProfile.FromProfile(profile));
            Assert.IsTrue(started.Started);
            var run = started.Run;

            // V04: 1층 보스(F1-N9) 완료 → 2층(F2-N1) 진입 + 완전 회복
            for (int i = 0; i < 8; i++) ConfirmAndComplete(run);
            Assert.AreEqual("F1-N9", run.CurrentNodeId);
            run.CurrentHp = 40;
            var f1Boss = ConfirmAndComplete(run);
            Assert.IsTrue(f1Boss.FloorTransitioned);
            Assert.IsFalse(f1Boss.RunWon);
            Assert.IsTrue(f1Boss.FullHealApplied);
            Assert.AreEqual((2, "F2-N1", 80, RunOutcome.InProgress), (run.Floor, run.CurrentNodeId, run.CurrentHp, run.Outcome));

            // V05 핵심: 2층 보스(F2-N9) 완료 → 전체 런 승리/최종 정산 금지, 3층(F3-N1) 정상 진입 + 완전 회복
            for (int i = 0; i < 8; i++) ConfirmAndComplete(run);
            Assert.AreEqual("F2-N9", run.CurrentNodeId);
            run.CurrentHp = 33;
            var f2Boss = ConfirmAndComplete(run);
            Assert.IsTrue(f2Boss.FloorTransitioned, "V05: 2층 보스 완료는 3층 이동이어야 한다");
            Assert.IsFalse(f2Boss.RunWon, "V05: 2층 보스 완료는 전체 런 승리가 아니다");
            Assert.IsTrue(f2Boss.FullHealApplied, "V05: 2층→3층 이동 시 완전 회복 1회");
            Assert.AreEqual((3, "F3-N1", 80, RunOutcome.InProgress, 18), (run.Floor, run.CurrentNodeId, run.CurrentHp, run.Outcome, run.VisitedNodeIds.Count));
            Assert.AreEqual(RunSettlementStatus.RunNotEnded, RunSettlementFlow.TryBegin(new RunSettlementLedger(), run, run.RunId, out _), "V05: 2층 완료 시 최종 정산 불가");

            // V06: 3층 보스(F3-N9) 완료 → 4층(F4-N1) 진입 (3층 상점 1·휴식 2·이벤트 1 구성 유지)
            Assert.AreEqual(1, run.Map.Nodes.Count(n => n.Floor == 3 && n.Kind == NodeKind.Shop));
            Assert.AreEqual(2, run.Map.Nodes.Count(n => n.Floor == 3 && n.Kind == NodeKind.Rest));
            Assert.AreEqual(1, run.Map.Nodes.Count(n => n.Floor == 3 && n.Kind == NodeKind.Event));
            for (int i = 0; i < 8; i++) ConfirmAndComplete(run);
            Assert.AreEqual("F3-N9", run.CurrentNodeId);
            run.CurrentHp = 50;
            var f3Boss = ConfirmAndComplete(run);
            Assert.IsTrue(f3Boss.FloorTransitioned);
            Assert.IsFalse(f3Boss.RunWon);
            Assert.AreEqual((4, "F4-N1", 80, RunOutcome.InProgress), (run.Floor, run.CurrentNodeId, run.CurrentHp, run.Outcome));

            // V07: 4층 보스(F4-N9) 완료 → 5층(F5-N1) 진입
            for (int i = 0; i < 8; i++) ConfirmAndComplete(run);
            Assert.AreEqual("F4-N9", run.CurrentNodeId);
            run.CurrentHp = 45;
            var f4Boss = ConfirmAndComplete(run);
            Assert.IsTrue(f4Boss.FloorTransitioned);
            Assert.IsFalse(f4Boss.RunWon);
            Assert.AreEqual((5, "F5-N1", 80, RunOutcome.InProgress), (run.Floor, run.CurrentNodeId, run.CurrentHp, run.Outcome));

            // V08: 5층 보스(F5-N9) 완료 → 최종 승리, 6층 진입 없음, 층 이동 회복 없음, 공식 정산 1회
            for (int i = 0; i < 8; i++) ConfirmAndComplete(run);
            Assert.AreEqual("F5-N9", run.CurrentNodeId);
            run.CurrentHp = 27;
            var f5Boss = ConfirmAndComplete(run);
            Assert.IsFalse(f5Boss.FloorTransitioned, "V08: 6층 없음");
            Assert.IsTrue(f5Boss.RunWon, "V08: 5층 보스 완료로 최종 승리");
            Assert.IsFalse(f5Boss.FullHealApplied, "V08: 최종 승리 시 층 이동 회복 없음");
            Assert.AreEqual((5, "F5-N9", 27, RunOutcome.Victory, 45), (run.Floor, run.CurrentNodeId, run.CurrentHp, run.Outcome, run.VisitedNodeIds.Count));

            Assert.AreEqual(RunEndStatus.Confirmed, RunEndFlow.TryConfirmEnd(run, run.RunId, out var end));
            var ledger = new RunSettlementLedger();
            Assert.AreEqual(RunSettlementStatus.Pending, RunSettlementFlow.TryBegin(ledger, run, run.RunId, out _));
            Assert.AreEqual(RunSettlementStatus.Settled, RunSettlementFlow.TryComplete(ledger, profile, end.SettlementKey, out var receipt));
            Assert.AreEqual(1, profile.VictoryCount);
            Assert.IsTrue(profile.IsClassUnlocked("ELE"));
            CollectionAssert.AreEqual(new[] { "ACH_CLEAR_F1", "ACH_CLEAR_F5" }, receipt.NewAchievementIds.ToArray());
        }

        // V09: 공식 패배(덱 0장) 및 공식 포기 종료 정산 유지
        [Test]
        public void V09_OfficialDefeatAndForfeit_RemainFunctionalAndSettledOnce()
        {
            var profile = PlayerProfile.New();

            // 패배 정산
            var lost = _official.TryStartOfficialRun("LG01-DEF", 301L, "NEC", RunStartProfile.FromProfile(profile)).Run;
            lost.RecordEmptyDeckDefeat("SHOP:F1-N1:REMOVE");
            Assert.AreEqual(RunOutcome.Defeat, lost.Outcome);
            Assert.AreEqual(RunEndStatus.Confirmed, RunEndFlow.TryConfirmEnd(lost, lost.RunId, out var defEnd));
            var ledger1 = new RunSettlementLedger();
            Assert.AreEqual(RunSettlementStatus.Pending, RunSettlementFlow.TryBegin(ledger1, lost, lost.RunId, out _));
            Assert.AreEqual(RunSettlementStatus.Settled, RunSettlementFlow.TryComplete(ledger1, profile, defEnd.SettlementKey, out _));
            Assert.AreEqual(1, profile.DefeatCount);

            // 포기 정산
            var quit = _official.TryStartOfficialRun("LG01-QUIT", 302L, "NEC", RunStartProfile.FromProfile(profile)).Run;
            RunLifecycle.Forfeit(quit);
            Assert.AreEqual(RunOutcome.Forfeit, quit.Outcome);
            Assert.AreEqual(RunEndStatus.Confirmed, RunEndFlow.TryConfirmEnd(quit, quit.RunId, out var quitEnd));
            var ledger2 = new RunSettlementLedger();
            Assert.AreEqual(RunSettlementStatus.Pending, RunSettlementFlow.TryBegin(ledger2, quit, quit.RunId, out _));
            Assert.AreEqual(RunSettlementStatus.Settled, RunSettlementFlow.TryComplete(ledger2, profile, quitEnd.SettlementKey, out _));
            Assert.AreEqual(1, profile.ForfeitCount);
        }

        // V10, V11: 공식 Run v4 2층→3층 경계 저장·복원 후에도 5층 진행 유지 + 레거시 2층 파일 읽기 전용 감지·원본 불변
        [Test]
        public void V10_V11_OfficialRunV4_Floor2ToFloor3SaveResume_AndLegacyV1FilePreservedUntouched()
        {
            string dir = NewTempDir("v10");
            try
            {
                // 레거시 2층 v1 파일 준비 (원본 보존 대상)
                string legacyPath = Path.Combine(dir, LegacySaveFiles.RunFileName);
                File.WriteAllText(legacyPath, "{\"SaveVersion\":1,\"RunId\":\"OLD-2F\",\"Phase\":\"Map\",\"Floor\":2,\"StageIndex\":8}");
                File.SetLastWriteTimeUtc(legacyPath, new DateTime(2025, 5, 1, 0, 0, 0, DateTimeKind.Utc));
                var legacyBefore = FileFingerprint(legacyPath);

                // RunScreenSession은 레거시 파일 존재만 감지하고 5층 새 공식 런 시작을 허용
                var titleSession = new RunScreenSession(dir, _official, _data);
                Assert.IsTrue(titleSession.ReadModel.CaptureSnapshot().Title.HasLegacySave);
                Assert.IsTrue(titleSession.ReadModel.CaptureSnapshot().Title.CanStartNew);

                var runStore = new OfficialRunCheckpointStore(dir);
                var profileStore = new OfficialProfileFileStore(dir);
                Assert.AreEqual(OfficialProfileStoreStatus.Ok, profileStore.TryCreateNew(out var p0, out _, out _));

                // 2층 보스(F2-N9) 직전까지 진행하며 공식 Run v4 체크포인트 저장
                Assert.AreEqual(OfficialCheckpointStatus.Ok, OfficialRunCheckpointSession.TryStartNew(
                    runStore, _official, "LG01-F2F3", 404L, "NEC", RunStartProfile.FromOfficialState(p0), out var ckpt));
                for (int i = 0; i < 17; i++)
                {
                    string nid = ckpt.Run.CurrentNodeId;
                    Assert.IsTrue(RunProgression.TryConfirmNodeEffect(ckpt.Run, ckpt.Run.RunId, nid, "LG01:" + nid, out _, out _, "LG01"));
                    Assert.AreEqual(OfficialCheckpointStatus.Ok, ckpt.TryCompleteNode(out _));
                }
                Assert.AreEqual("F2-N9", ckpt.Run.CurrentNodeId);

                // 종료 후 이어하기: 복원 후 5층 모드 유지, F2-N9 완료 시 3층(F3-N1) 진입 및 v4 저장 유지
                Assert.AreEqual(OfficialCheckpointStatus.Ok, OfficialRunCheckpointSession.TryResume(runStore, _official, out var resumed, out _, out _));
                Assert.AreEqual((RunMode.FiveFloors, 5, "F2-N9"), (resumed.Run.Mode, resumed.Run.LastFloor, resumed.Run.CurrentNodeId));
                Assert.IsTrue(RunProgression.TryConfirmNodeEffect(resumed.Run, resumed.Run.RunId, "F2-N9", "LG01:F2N9", out _, out _, "LG01"));
                Assert.AreEqual(OfficialCheckpointStatus.Ok, resumed.TryCompleteNode(out _));
                Assert.AreEqual((RunOutcome.InProgress, 3, "F3-N1", OfficialRunSavePhase.Map), (resumed.Run.Outcome, resumed.Run.Floor, resumed.Run.CurrentNodeId, resumed.Phase));

                // F3-N1 상태에서 다시 저장→종료→이어하기 검증
                Assert.AreEqual(OfficialCheckpointStatus.Ok, OfficialRunCheckpointSession.TryResume(runStore, _official, out var resumedF3, out _, out _));
                Assert.AreEqual((RunMode.FiveFloors, 3, "F3-N1", OfficialContentFingerprint), (resumedF3.Run.Mode, resumedF3.Run.Floor, resumedF3.Run.CurrentNodeId, resumedF3.Run.ContentFingerprint));

                // 레거시 2층 v1 파일의 존재·크기·SHA-256·LastWriteTimeUtc 100% 불변
                Assert.AreEqual(legacyBefore, FileFingerprint(legacyPath), "레거시 2층 파일 원본 불변");
            }
            finally { DeleteDir(dir); }
        }

        // PM-F01 (D08): PROG-01 레거시 2층 시험 삭제 후 공식 5층 런(F1-N1..F2-N9 -> F3-N1)에서
        // 보상 카드 누적 · 이벤트 비반복 · 공식 보스 유물 · 누적 골드 · 2층 종료 계약을 직접 검증한다.
        // 주의: 전투 승리 판정만 결정적 BattleOutcome.Victory(ScriptedVictory)로 공급하며,
        // 보상 생성/확정 · 이벤트 진입/확정 · 상점/휴식 · 노드 완료는 모두 현행 공식 API를 사용한다.
        [Test]
        public void D08_OfficialFiveFloorRun_ThroughFloor2_PreservesRewardsEventsBossRelicsAndGold()
        {
            var profile = PlayerProfile.New();
            var started = _official.TryStartOfficialRun("LG01-PMF01-NEC", 2026L, "NEC", RunStartProfile.FromProfile(profile));
            Assert.IsTrue(started.Started, started.Status.ToString());
            var run = started.Run;

            var necConfig = _official.Classes["NEC"];
            int startDeckCount = necConfig.StartDeckSize;
            int startGold = run.Gold;
            var officialCardSet = new HashSet<string>(_official.OfficialCardIds, StringComparer.Ordinal);
            var officialEventSet = new HashSet<string>(OfficialEventFlow.OfficialIds, StringComparer.Ordinal);

            Assert.AreEqual(RunMode.FiveFloors, run.Mode);
            Assert.AreEqual(5, run.LastFloor);
            Assert.AreEqual(45, run.Map.Nodes.Count, "공식 5층 45노드 맵");
            Assert.AreEqual(startDeckCount, run.Deck.Count, "공식 시작 덱 수 일치");
            CollectionAssert.AreEqual(new[] { necConfig.StartRelicId }, run.Relics.ToArray(), "공식 시작 유물 일치");
            Assert.AreEqual(0, startGold, "공식 시작 골드 0");

            var claimedCards = new List<string>();
            var visitedEvents = new List<(string nodeId, string eventId)>();
            var grantedBossRelics = new List<(string nodeId, string relicId)>();
            var grantedEliteRelics = new List<(string nodeId, string relicId)>();
            var goldLedger = new List<string>();

            int battleNodes = 0;
            int expectedBattleGold = 0;
            int eventGoldDelta = 0;
            int shopGoldDelta = 0;
            int expectedEventNodesOnF1F2 = run.Map.Nodes.Count(n => (n.Floor == 1 || n.Floor == 2) && n.Kind == NodeKind.Event);
            NodeCompletionResult f2BossCompletion = null;

            for (int step = 0; step < 18; step++)
            {
                string nid = run.CurrentNodeId;
                int floor = run.Floor;
                var kind = run.Map.KindAt(floor, run.Node);

                if (kind == NodeKind.Battle || kind == NodeKind.Elite || kind == NodeKind.Boss)
                {
                    battleNodes++;
                    var rewardKind = kind == NodeKind.Boss
                        ? BattleRewardKind.Boss
                        : kind == NodeKind.Elite
                            ? BattleRewardKind.Elite
                            : BattleRewardKind.Normal;

                    // 전투 승리만 결정적 ScriptedVictory로 전달하고 보상 생성·확정은 공식 BattleRewards 경로 실행
                    Assert.IsTrue(
                        BattleRewards.TryGenerateOrGet(
                            run, run.RunId, nid, rewardKind, BattleOutcome.Victory,
                            _official.RewardCards, _official.Relics,
                            out var offer, out var genStatus),
                        $"{nid} 공식 보상 생성 실패: {genStatus}");
                    Assert.AreEqual(BattleRewardStatus.Ok, genStatus);

                    int contractGold = BattleRewardEconomy.GoldFor(rewardKind, floor);
                    Assert.AreEqual(contractGold, offer.Gold, $"{nid} 골드는 공식 BattleRewardEconomy 표와 일치해야 한다");
                    Assert.AreEqual(3, offer.CardChoices.Count, $"{nid} 카드 보상 3택1");
                    Assert.AreEqual(3, offer.CardChoices.Distinct(StringComparer.Ordinal).Count(), $"{nid} 카드 후보 3장은 서로 달라야 한다");
                    foreach (var cid in offer.CardChoices)
                        Assert.IsTrue(officialCardSet.Contains(cid), $"{nid} 보상 카드 {cid}는 공식 카탈로그에 속해야 한다");

                    if (kind == NodeKind.Boss)
                    {
                        Assert.IsFalse(string.IsNullOrEmpty(offer.RelicOfferId), $"{nid} 1~2층 보스는 공식 보스 유물을 제시해야 한다");
                        Assert.IsTrue(RelicIds.IsBoss(offer.RelicOfferId), $"{nid} 보스 유물 {offer.RelicOfferId}는 공식 보스 유물 ID여야 한다");
                        Assert.AreNotEqual("REL_BOSS_1F", offer.RelicOfferId, "레거시 보스 유물 ID 금지");
                        Assert.AreNotEqual("REL_BOSS_2F", offer.RelicOfferId, "레거시 보스 유물 ID 금지");
                        Assert.IsFalse(run.Relics.Contains(offer.RelicOfferId), $"{nid} 확정 전에는 보스 유물 미보유");
                    }

                    int deckBefore = run.Deck.Count;
                    int goldBefore = run.Gold;
                    string chosenCard = offer.CardChoices[0];

                    Assert.IsTrue(
                        BattleRewards.TryConfirm(run, run.RunId, offer, cardIndex: 0, _official.Relics, out var confStatus),
                        $"{nid} 공식 보상 확정 실패: {confStatus}");
                    Assert.AreEqual(BattleRewardStatus.Ok, confStatus);

                    // 보상 중복 확정 차단 (이중 지급 금지)
                    Assert.IsFalse(
                        BattleRewards.TryConfirm(run, run.RunId, offer, cardIndex: 0, _official.Relics, out var dupStatus),
                        $"{nid} 보상 중복 확정 차단");
                    Assert.AreEqual(BattleRewardStatus.RewardAlreadyConfirmed, dupStatus);

                    Assert.AreEqual(deckBefore + 1, run.Deck.Count, $"{nid} 카드 선택 후 덱 +1");
                    Assert.AreEqual(chosenCard, run.Deck[run.Deck.Count - 1].CardId, $"{nid} 선택한 카드가 덱에 지급");
                    Assert.AreEqual(goldBefore + contractGold, run.Gold, $"{nid} 골드 누적 일치");

                    claimedCards.Add($"{nid}:{chosenCard}");
                    expectedBattleGold += contractGold;
                    goldLedger.Add($"{nid}({rewardKind})=+{contractGold}->{run.Gold}");

                    if (kind == NodeKind.Boss)
                    {
                        Assert.IsTrue(run.Relics.Contains(offer.RelicOfferId), $"{nid} 확정 후 공식 보스 유물 보유");
                        Assert.IsTrue(
                            run.OwnedRelicRecords.Any(r => r.RelicId == offer.RelicOfferId && r.Source == RelicAcquireChannel.BossReward && r.AcquiredFloor == floor && r.AcquiredNodeId == nid),
                            $"{nid} 보스 유물 소유권 기록 존재");
                        grantedBossRelics.Add((nid, offer.RelicOfferId));
                    }
                    else if (kind == NodeKind.Elite && !string.IsNullOrEmpty(offer.RelicOfferId))
                    {
                        Assert.IsTrue(run.Relics.Contains(offer.RelicOfferId), $"{nid} 정예 유물 보유");
                        grantedEliteRelics.Add((nid, offer.RelicOfferId));
                    }
                }
                else if (kind == NodeKind.Event)
                {
                    int goldBefore = run.Gold;
                    var entered = OfficialEventFlow.Enter(run, _data, run.RunId, nid);
                    Assert.IsTrue(entered.Ok, $"{nid} 공식 이벤트 진입 실패: {entered.Reason}");
                    Assert.IsTrue(officialEventSet.Contains(entered.EventId), $"{nid} 이벤트 {entered.EventId}는 공식 8종 중 하나");

                    // 옵션 3(안전 떠나기)으로 실제 공식 이벤트 확정 경로 실행
                    var selected = OfficialEventFlow.Select(run, _data, new OfficialEventRequest
                    {
                        RunId = run.RunId,
                        NodeId = nid,
                        Option = 3
                    });
                    Assert.IsTrue(selected.Ok, $"{nid} 공식 이벤트 확정 실패: {selected.Reason}");
                    Assert.AreEqual(entered.EventId, run.NodeEventIds[nid], $"{nid} 이벤트 ID 런 기록 일치");

                    visitedEvents.Add((nid, entered.EventId));
                    int delta = run.Gold - goldBefore;
                    eventGoldDelta += delta;
                    goldLedger.Add($"{nid}(Event:{entered.EventId})={(delta >= 0 ? "+" : "")}{delta}->{run.Gold}");
                }
                else if (kind == NodeKind.Shop)
                {
                    int goldBefore = run.Gold;
                    Assert.IsTrue(
                        OfficialShopFlow.TryEnterOrGetVisit(run, run.RunId, nid, _official.RewardCards, _official.Relics, out var visit, out var shopStatus),
                        $"{nid} 공식 상점 진입 실패: {shopStatus}");
                    Assert.IsTrue(
                        OfficialShopFlow.TryLeaveShop(run, run.RunId, nid, visit.VisitId, out var leaveStatus),
                        $"{nid} 공식 상점 퇴장 실패: {leaveStatus}");
                    int delta = run.Gold - goldBefore;
                    shopGoldDelta += delta;
                    goldLedger.Add($"{nid}(Shop)={(delta >= 0 ? "+" : "")}{delta}->{run.Gold}");
                }
                else if (kind == NodeKind.Rest)
                {
                    Assert.IsTrue(
                        OfficialRestFlow.TryEnterOrGetSession(run, run.RunId, nid, out var restSession, out var restStatus),
                        $"{nid} 공식 휴식 진입 실패: {restStatus}");
                    Assert.IsTrue(
                        OfficialRestFlow.TryAcquireBuff(run, run.RunId, nid, restSession.SessionId, restSession.BuffCandidates[0].Id, out _, out var buffStatus),
                        $"{nid} 공식 휴식 버프 선택 실패: {buffStatus}");
                }
                else
                {
                    Assert.Fail($"예상치 못한 공식 노드 유형: {nid} {kind}");
                }

                Assert.IsTrue(RunProgression.TryCompleteNode(run, run.RunId, nid, out var comp), $"{nid} 완료 실패: {comp?.Status}");
                if (nid == "F2-N9") f2BossCompletion = comp;
            }

            // B. 카드 보상 누적: 1~2층 전투 10회(일반 6 + 정예 2 + 보스 2) 각각 1장 획득
            Assert.AreEqual(10, battleNodes, "공식 1~2층 전투 노드 = 10개(일반6·정예2·보스2)");
            Assert.AreEqual(startDeckCount + battleNodes, run.Deck.Count, "전투 10회 카드 보상 누적 일치");
            Assert.AreEqual(battleNodes, claimedCards.Count);

            // C. 이벤트 비반복: 1~2층 실제 공식 이벤트 노드 전부 비반복
            Assert.AreEqual(expectedEventNodesOnF1F2, visitedEvents.Count, "1~2층 공식 이벤트 노드 수 일치");
            Assert.GreaterOrEqual(visitedEvents.Count, 2, "1~2층에 공식 이벤트 2회 이상 발생");
            Assert.AreEqual(
                visitedEvents.Count,
                visitedEvents.Select(e => e.eventId).Distinct(StringComparer.Ordinal).Count(),
                "동일 런 내 공식 이벤트 비반복 계약 위반");

            // D. 보스 유물: 1층·2층 보스 유물 2종 지급·보유 및 서로 상이
            Assert.AreEqual(2, grantedBossRelics.Count, "1·2층 보스 유물 2건 지급");
            Assert.AreEqual(2, grantedBossRelics.Select(r => r.relicId).Distinct(StringComparer.Ordinal).Count(), "1·2층 보스 유물은 서로 중복되지 않는다");
            foreach (var (_, relicId) in grantedBossRelics)
            {
                Assert.IsTrue(RelicIds.IsBoss(relicId));
                Assert.IsTrue(run.Relics.Contains(relicId));
            }

            // E. 누적 골드: 공식 BattleRewardEconomy(F1=40G + F2=60G = 100G) + 이벤트/상점 변동 일치
            int expectedBaselineGold = BattleRewardEconomy.FloorBaselineSupply(1) + BattleRewardEconomy.FloorBaselineSupply(2);
            Assert.AreEqual(100, expectedBaselineGold, "공식 1~2층 전투 골드 공급 합 = 40 + 60 = 100G");
            Assert.AreEqual(expectedBaselineGold, expectedBattleGold);
            Assert.AreEqual(startGold + expectedBattleGold + eventGoldDelta + shopGoldDelta, run.Gold, "최종 골드 = 시작 + 전투 + 이벤트/상점 변동");

            // F. 2층 종료 계약: F2-N9 완료 후 F3-N1 진입, 18노드 완료, InProgress, 최종 승리/정산 차단
            Assert.IsNotNull(f2BossCompletion);
            Assert.IsTrue(f2BossCompletion.FloorTransitioned, "F2-N9 완료 시 3층 이동");
            Assert.IsFalse(f2BossCompletion.RunWon, "F2-N9 완료는 전체 런 승리가 아니다");
            Assert.AreEqual((3, "F3-N1", 18, RunOutcome.InProgress), (run.Floor, run.CurrentNodeId, run.VisitedNodeIds.Count, run.Outcome));
            Assert.AreEqual(RunSettlementStatus.RunNotEnded, RunSettlementFlow.TryBegin(new RunSettlementLedger(), run, run.RunId, out _), "2층 완료 시 최종 프로필 정산 불가");
            Assert.AreEqual(0, profile.VictoryCount, "최종 프로필 승리 정산 미발생");

            TestContext.Progress.WriteLine(
                $"[PM-F01] startDeck={startDeckCount} endDeck={run.Deck.Count} battles={battleNodes} " +
                $"cards=[{string.Join(", ", claimedCards)}] " +
                $"events=[{string.Join(", ", visitedEvents.Select(e => e.nodeId + ":" + e.eventId))}] " +
                $"bossRelics=[{string.Join(", ", grantedBossRelics.Select(r => r.nodeId + ":" + r.relicId))}] " +
                $"eliteRelics=[{string.Join(", ", grantedEliteRelics.Select(r => r.nodeId + ":" + r.relicId))}] " +
                $"gold={run.Gold} (start={startGold}, battle={expectedBattleGold}, eventDelta={eventGoldDelta}, shopDelta={shopGoldDelta}) " +
                $"next={run.CurrentNodeId} visited={run.VisitedNodeIds.Count} outcome={run.Outcome}");
        }
    }
}
