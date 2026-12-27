using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-095 (#391) LG-05 레거시 저장·메타·TutorialDone 제거 집중 검증 (REVISION-DESIGN-01 §9.1~9.7, §15.2 LG-05).
    /// 모든 파일 I/O는 임시 격리 디렉터리에서만 수행하며 실제 사용자 저장 경로를 건드리지 않는다.
    /// </summary>
    [Category("IMP_095_LG05")]
    public sealed class Imp095Lg05LegacySaveMetaRemovalTests
    {
        private const string OfficialContentFingerprint =
            "8a57833b3a778e0e0dae8c2154ee8242ef5b986c3cfb4110d301829e83af863f";

        private const string FrozenLegacyRunV2Json =
            "{\"SaveVersion\":2,\"RareCardsUnlocked\":false,\"LegendaryCardsUnlocked\":false,\"FinalJudgmentUsed\":false,\"RunId\":\"LEGACY-V2-01\",\"TutorialEnabled\":false,\"TutorialCompleted\":true,\"Phase\":\"Map\",\"Reward\":null,\"Player\":{\"CurrentHp\":80,\"MaxHp\":80},\"Deck\":[{\"InstanceId\":1,\"CardId\":\"NEC_MON_001\",\"UpgradeLevel\":0,\"FromFusion\":false}],\"NextCardInstanceId\":2,\"Map\":{\"CurrentNodeId\":\"F1-N1\",\"VisitedNodeIds\":[],\"NodeEventIds\":{}},\"Relics\":[],\"RngSeed\":77,\"StartClass\":\"NEC\",\"Floor\":1,\"StageIndex\":0,\"Gold\":0,\"FusionCharge\":0}";

        private const string FrozenLegacyMetaV1Json =
            "{\"SaveVersion\":1,\"UnlockedClasses\":[\"NEC\",\"ELE\"],\"PermanentUnlocks\":[],\"MetaSoul\":99,\"MetaSigil\":2,\"UnlockedCards\":[],\"UnlockedRelics\":[],\"AchievementFlags\":{\"ACH_CLEAR_F1\":true},\"LastSettledRunId\":\"LEGACY-R0\",\"LastSettlement\":null,\"TutorialDone\":true,\"Stats\":{\"FloorClearCount\":[1,0,0,0,0],\"TotalSacrifice\":5,\"TotalFusion\":0,\"TotalExecuteKill\":0,\"TotalBurnDamage\":0,\"TotalPoisonDamage\":0,\"ClassWins\":{\"NEC\":1},\"LastClass\":\"ELE\"}}";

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
            string dir = Path.Combine(Path.GetTempPath(), "dl-lg05-" + tag + "-" + Guid.NewGuid().ToString("N"));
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

        private static RunViewModel View(RunScreenSession s) => s.ReadModel.CaptureSnapshot();

        // V01: LG-05 제거 심볼 부재 및 공식·공용 기반 보존 확인
        [Test]
        public void V01_Lg05RemovedSymbolsAreAbsent_AndOfficialSaveFoundationIsPreserved()
        {
            var core = typeof(RunScreenSession).Assembly;
            const BindingFlags any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

            foreach (string removed in new[]
            {
                "DarkLegion.Core.SaveFileStore",
                "DarkLegion.Core.MetaProgression",
                "DarkLegion.Core.MetaGrowthScreenSession",
                "DarkLegion.Core.ClassSelectScreenSession",
                "DarkLegion.Core.MetaSaveJson",
                "DarkLegion.Core.SettlementReceiptDTO",
                "DarkLegion.Core.UnsupportedRunSaveVersionException",
                "DarkLegion.Core.MetaUnlockResult",
                "DarkLegion.Core.MetaUnlockProgress",
                "DarkLegion.Core.ClassAvailability",
                "DarkLegion.Core.ClassSelectionOption"
            })
                Assert.IsNull(core.GetType(removed), "LG-05 제거 대상 잔존: " + removed);

            Assert.IsNull(typeof(MetaSaveDTO).GetField("TutorialDone", any));
            Assert.IsNull(typeof(MetaSaveDTO).GetField("LastSettlement", any));
            Assert.IsNull(typeof(ClassSelectionFlow).GetMethod("List", any));
            Assert.IsNull(typeof(ClassSelectionFlow).GetMethod("LastSelectedClass", any));
            Assert.IsNull(typeof(ClassSelectionFlow).GetMethod("StartNewRun", any));

            // 필수 보존: 공식 저장/프로필/설정/안전 교체/레거시 존재 감지
            Assert.IsNotNull(typeof(ISaveFileSystem));
            Assert.IsNotNull(typeof(PhysicalSaveFileSystem));
            Assert.IsNotNull(typeof(LegacySaveFiles));
            Assert.IsNotNull(core.GetType("DarkLegion.Core.AtomicSaveFile"));
            Assert.IsNotNull(typeof(OfficialRunCheckpointStore));
            Assert.IsNotNull(typeof(OfficialRunCheckpointSession));
            Assert.IsNotNull(typeof(OfficialProfileFileStore));
            Assert.IsNotNull(typeof(OfficialSettlementRecovery));
            Assert.IsNotNull(typeof(AppSettingsStore));
            Assert.IsNotNull(typeof(RunScreenSession));
            Assert.AreEqual(OfficialContentFingerprint, _official.ContentFingerprint);
        }

        // V02, V03, V05, V15: 공식 새 런 v4 저장 → 종료 → 이어하기, 전투 중 종료 BattleEntry 재시작, 직렬화 불변
        [Test]
        public void V02_V03_V05_V15_OfficialRunV4_SaveCloseResume_BattleEntryRestart_AndNoLegacyFilesCreated()
        {
            string dir = NewTempDir("v02");
            try
            {
                var session = new RunScreenSession(dir, _official, _data);
                Assert.IsFalse(View(session).Title.HasLegacySave);
                Assert.IsTrue(session.StartNew("NEC"));

                string v4Path = Path.Combine(dir, OfficialRunCheckpointStore.FileName);
                Assert.IsTrue(File.Exists(v4Path), "official_run_v4.json 생성");
                Assert.IsFalse(File.Exists(Path.Combine(dir, LegacySaveFiles.RunFileName)), "save_slot_0.json 미생성");
                Assert.IsFalse(File.Exists(Path.Combine(dir, LegacySaveFiles.MetaFileName)), "meta.json 미생성");

                string mapJson = File.ReadAllText(v4Path);
                Assert.IsTrue(OfficialRunSave.TryFromJson(mapJson, out var mapDto, out _));
                Assert.AreEqual(4, mapDto.SaveVersion);
                Assert.AreEqual(OfficialContentFingerprint, mapDto.ContentFingerprint);
                Assert.AreEqual(OfficialRunSavePhase.Map, mapDto.Phase);
                Assert.AreEqual(mapJson, OfficialRunSave.ToJson(mapDto), "V15: v4 직렬화 왕복 결정성");

                // 전투 진입(BattleEntry) 저장 후 세션 종료 모의(새 RunScreenSession 생성)
                Assert.IsTrue(session.EnterNode());
                string battleEntryJson = File.ReadAllText(v4Path);
                Assert.IsTrue(OfficialRunSave.TryFromJson(battleEntryJson, out var battleDto, out _));
                Assert.AreEqual(OfficialRunSavePhase.BattleEntry, battleDto.Phase);
                Assert.IsNotNull(session.Battle);

                // 전투 중 강제 종료 모의: 전투 상태는 저장하지 않고 BattleEntry에서 재시작
                var reopened = new RunScreenSession(dir, _official, _data);
                Assert.AreEqual(RunSlotState.InProgress, View(reopened).Title.Slot);
                Assert.IsTrue(reopened.Resume());
                Assert.AreEqual(RunScreen.Battle, View(reopened).Screen);
                Assert.IsTrue(View(reopened).BattleResumed);
                Assert.AreEqual(mapDto.RunId, View(reopened).Run.RunId);
                Assert.AreEqual("F1-N1", View(reopened).Run.NodeId);
                Assert.IsFalse(File.Exists(Path.Combine(dir, LegacySaveFiles.RunFileName)));
                Assert.IsFalse(File.Exists(Path.Combine(dir, LegacySaveFiles.MetaFileName)));
            }
            finally { DeleteDir(dir); }
        }

        // V07, V08, V09: 공식 정산 1회·중단 복구·중복 방지·해금/업적/프로필 v3 보존
        [Test]
        public void V07_V08_V09_OfficialSettlement_IdempotentRecovery_AndProfileV3Preserved()
        {
            string dir = NewTempDir("v07");
            try
            {
                var runStore = new OfficialRunCheckpointStore(dir);
                var profileStore = new OfficialProfileFileStore(dir);
                Assert.AreEqual(OfficialProfileStoreStatus.Ok, profileStore.TryCreateNew(out var p0, out string p0Json, out _));

                // 1) 정상 포기 정산: 프로필 반영 후 런 종료 삭제 전 중단(crash) 시나리오 재개
                Assert.AreEqual(OfficialCheckpointStatus.Ok, OfficialRunCheckpointSession.TryStartNew(
                    runStore, _official, "LG05-SETTLE-1", 5001L, "NEC", RunStartProfile.FromOfficialState(p0), out var ckpt));
                Assert.AreEqual(OfficialCheckpointStatus.Ok, ckpt.TryForfeit());
                Assert.AreEqual(OfficialRunSavePhase.SettlementPending, ckpt.Phase);

                // 프로필 v3에만 영수증 반영 (런 파일은 아직 SettlementPending으로 잔존)
                Assert.AreEqual(RunSettlementStatus.Pending,
                    RunSettlementFlow.TryBegin(new RunSettlementLedger(), ckpt.Run, ckpt.Run.RunId, out var target));
                var memProfile = PlayerProfile.FromRestoredState(p0);
                Assert.IsTrue(memProfile.TryApply(target, out _));
                Assert.AreEqual(OfficialProfileStoreStatus.Ok, profileStore.TrySave(p0Json, memProfile.State, out _, out _));

                // 중단 후 재개: 새 런 차단 상태 유지 → 공식 복구 실행 시 중복 지급 0으로 마무리
                var blockedStart = OfficialSettlementRecovery.ReadOfficialRunStartProfile(runStore, profileStore, _official);
                Assert.IsTrue(blockedStart.HasPendingSettlement);
                Assert.AreEqual(RunStartStatus.PendingSettlement, ClassSelectionFlow.CheckStart("LG05-NEW", "NEC", blockedStart));

                Assert.AreEqual(OfficialSettlementRecoveryStatus.Settled,
                    OfficialSettlementRecovery.TrySettlePendingFromFiles(runStore, profileStore, _official, out var rec));
                Assert.IsNotNull(rec.Receipt);
                Assert.IsFalse(runStore.HasCheckpoint, "정산 완료 후 공식 런 슬롯 정리");

                Assert.AreEqual(OfficialProfileStoreStatus.Ok, profileStore.TryLoad(out var p1, out _, out _));
                Assert.AreEqual(1, p1.ForfeitCount, "중복 정산 0");
                Assert.AreEqual(1, p1.SettledRunCount);
                Assert.AreEqual("LG05-SETTLE-1", p1.LastSettledRunId);
                Assert.IsFalse(File.Exists(Path.Combine(dir, LegacySaveFiles.MetaFileName)));

                // 2) NEC 정상 5층 승리 정산 시 ELE 해금 + ACH_CLEAR_F1/F5 기록 확인 (MetaProgression 미사용)
                var won = _official.TryStartOfficialRun("LG05-WIN-NEC", 5002L, "NEC", RunStartProfile.FromOfficialState(p1)).Run;
                for (int i = 0; i < 45; i++)
                {
                    string nid = won.CurrentNodeId;
                    Assert.IsTrue(RunProgression.TryConfirmNodeEffect(won, won.RunId, nid, "Lg05:" + nid, out _, out _, "Lg05"));
                    Assert.IsTrue(RunProgression.TryCompleteNode(won, won.RunId, nid, out _));
                }
                Assert.AreEqual(RunOutcome.Victory, won.Outcome);
                Assert.AreEqual(RunEndStatus.Confirmed, RunEndFlow.TryConfirmEnd(won, won.RunId, out _));
                Assert.AreEqual(RunSettlementStatus.Pending,
                    RunSettlementFlow.TryBegin(new RunSettlementLedger(), won, won.RunId, out var winTarget));
                var pWin = PlayerProfile.FromRestoredState(p1);
                Assert.IsTrue(pWin.TryApply(winTarget, out var applied));
                CollectionAssert.Contains(applied.NewUnlockIds, "ELE");
                CollectionAssert.Contains(applied.NewAchievementIds, "ACH_CLEAR_F1");
                CollectionAssert.Contains(applied.NewAchievementIds, "ACH_CLEAR_F5");
                Assert.IsTrue(pWin.State.UnlockedClassIds.Contains("ELE"));
            }
            finally { DeleteDir(dir); }
        }

        // V10: settings.json 공식 튜토리얼 권위 보존 (레거시 TutorialDone 제거와 무관하게 왕복)
        [Test]
        public void V10_SettingsJson_IsSoleTutorialAuthority_IndependentOfRunAndProfile()
        {
            string dir = NewTempDir("v10");
            try
            {
                var store = new AppSettingsStore(dir);
                Assert.IsFalse(store.Current.TutorialOffered);
                Assert.IsTrue(store.Current.TutorialEnabled);
                Assert.IsEmpty(store.Current.TutorialSeen);

                Assert.IsTrue(store.Update(s =>
                {
                    s.TutorialOffered = true;
                    s.TutorialEnabled = true;
                    s.TutorialSeen.Add("T01");
                    s.TutorialSeen.Add("C01");
                }));

                string settingsPath = Path.Combine(dir, AppSettingsStore.FileName);
                Assert.IsTrue(File.Exists(settingsPath));
                Assert.IsFalse(File.Exists(Path.Combine(dir, LegacySaveFiles.MetaFileName)));

                var reloaded = new AppSettingsStore(dir);
                Assert.IsTrue(reloaded.Current.TutorialOffered);
                Assert.IsTrue(reloaded.Current.TutorialEnabled);
                CollectionAssert.AreEquivalent(new[] { "C01", "T01" }, reloaded.Current.TutorialSeen.ToArray());
                Assert.AreEqual(store.Current.ToJson(), reloaded.Current.ToJson());
            }
            finally { DeleteDir(dir); }
        }

        // V11, V12: 레거시 v2/MetaSave 파일 존재 감지 + 새 공식 런/정산 전후 레거시 파일 크기·SHA-256·LastWriteTimeUtc 100% 불변
        [Test]
        public void V11_V12_LegacyFilesDetected_NewOfficialRunWorks_AndLegacyBytesHashMtimeAreUntouched()
        {
            string dir = NewTempDir("v11");
            try
            {
                string legacyRunPath = Path.Combine(dir, LegacySaveFiles.RunFileName);
                string legacyMetaPath = Path.Combine(dir, LegacySaveFiles.MetaFileName);
                File.WriteAllText(legacyRunPath, FrozenLegacyRunV2Json);
                File.WriteAllText(legacyMetaPath, FrozenLegacyMetaV1Json);
                var fixedTime = new DateTime(2025, 6, 15, 12, 34, 56, DateTimeKind.Utc);
                File.SetLastWriteTimeUtc(legacyRunPath, fixedTime);
                File.SetLastWriteTimeUtc(legacyMetaPath, fixedTime);

                var runBefore = FileFingerprint(legacyRunPath);
                var metaBefore = FileFingerprint(legacyMetaPath);

                // 레거시 파일만 있는 폴더: HasLegacySave == true 이며 새 공식 런 시작 가능 (V12)
                var session = new RunScreenSession(dir, _official, _data);
                Assert.IsTrue(View(session).Title.HasLegacySave, "V11: 레거시 파일 존재 감지");
                Assert.IsTrue(View(session).Title.CanStartNew, "V12: 레거시만 있으면 새 공식 런 허용");
                Assert.IsTrue(session.StartNew("NEC"), "V12: 레거시 폴더에서 새 공식 런 생성 성공");
                Assert.IsTrue(session.Forfeit(), "공식 포기 및 정산 완료");
                Assert.AreEqual(RunScreen.Result, View(session).Screen);

                // 공식 v4·v3 생성 후에도 레거시 파일 2종의 존재·크기·SHA-256·LastWriteTimeUtc가 100% 불변
                Assert.AreEqual(runBefore, FileFingerprint(legacyRunPath), "save_slot_0.json 크기·SHA-256·시각 불변");
                Assert.AreEqual(metaBefore, FileFingerprint(legacyMetaPath), "meta.json 크기·SHA-256·시각 불변");
                Assert.IsTrue(File.Exists(Path.Combine(dir, OfficialProfileFileStore.FileName)), "official_profile_v3.json 생성");
            }
            finally { DeleteDir(dir); }
        }

        // V13, V14: 공식 v3, 손상 v4, 지문 불일치 v4, 손상 프로필 v3 모두 새 런 차단 및 원본 크기·SHA-256·시각 불변
        [Test]
        public void V13_V14_OfficialV3_Corrupted_AndFingerprintMismatch_BlockNewRunAndPreserveOriginalFiles()
        {
            var fixedTime = new DateTime(2025, 7, 1, 8, 0, 0, DateTimeKind.Utc);

            // 1) official_run_v3.json 존재 시 새 런 차단 및 원본 불변
            string dirV3 = NewTempDir("v13-v3");
            try
            {
                string v3Path = Path.Combine(dirV3, OfficialRunCheckpointStore.PreviousVersionFileName);
                File.WriteAllText(v3Path, "{\"SaveVersion\":3,\"RunId\":\"OLD-V3\"}");
                File.SetLastWriteTimeUtc(v3Path, fixedTime);
                var before = FileFingerprint(v3Path);

                var session = new RunScreenSession(dirV3, _official, _data);
                Assert.AreEqual(RunSlotState.Blocked, View(session).Title.Slot);
                Assert.AreEqual(RunErrorKind.PreviousVersion, View(session).Title.Problem.Kind);
                Assert.IsFalse(session.StartNew("NEC"));
                Assert.AreEqual(before, FileFingerprint(v3Path), "official_run_v3.json 불변");
                Assert.IsFalse(File.Exists(Path.Combine(dirV3, OfficialRunCheckpointStore.FileName)));
            }
            finally { DeleteDir(dirV3); }

            // 2) ContentFingerprint 불일치 official_run_v4.json 차단 및 원본 불변 (V14)
            string dirFp = NewTempDir("v14-fp");
            try
            {
                var run = _official.TryStartOfficialRun("LG05-FP", 5009L, "NEC", RunStartProfile.FromOfficialState(PlayerProfileState.New())).Run;
                string validJson = OfficialRunSave.ToJson(OfficialRunSave.Capture(run, OfficialRunSavePhase.Map));
                string mismatched = validJson.Replace(OfficialContentFingerprint, new string('0', 64));
                string v4Path = Path.Combine(dirFp, OfficialRunCheckpointStore.FileName);
                File.WriteAllText(v4Path, mismatched);
                File.SetLastWriteTimeUtc(v4Path, fixedTime);
                var before = FileFingerprint(v4Path);

                var session = new RunScreenSession(dirFp, _official, _data);
                Assert.AreEqual(RunSlotState.Blocked, View(session).Title.Slot);
                Assert.AreEqual(RunErrorKind.ContentChanged, View(session).Title.Problem.Kind);
                Assert.IsFalse(session.StartNew("NEC"));
                Assert.IsFalse(session.Resume());
                Assert.AreEqual(before, FileFingerprint(v4Path), "지문 불일치 파일 원문·해시·시각 불변");
            }
            finally { DeleteDir(dirFp); }

            // 3) 손상된 official_profile_v3.json은 신규 프로필로 자동 대체하지 않고 차단 및 원본 불변
            string dirProf = NewTempDir("v13-prof");
            try
            {
                string profPath = Path.Combine(dirProf, OfficialProfileFileStore.FileName);
                File.WriteAllText(profPath, "{ corrupted official profile");
                File.SetLastWriteTimeUtc(profPath, fixedTime);
                var before = FileFingerprint(profPath);

                var session = new RunScreenSession(dirProf, _official, _data);
                Assert.IsNotNull(View(session).Title.ProfileProblem);
                Assert.AreEqual(RunErrorKind.ProfileUnreadable, View(session).Title.ProfileProblem.Kind);
                Assert.IsFalse(session.StartNew("NEC"));
                Assert.AreEqual(before, FileFingerprint(profPath), "손상 프로필 자동 대체 금지 및 원문 불변");
            }
            finally { DeleteDir(dirProf); }
        }
    }
}
