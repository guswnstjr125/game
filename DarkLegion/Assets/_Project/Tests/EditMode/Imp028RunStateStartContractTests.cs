using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-028 (#175) 런 상태 및 시작 계약.
    /// RD-13 §2 C01(신규 프로필 NEC만, 잠긴·미지원 요청은 런 ID·저장·난수·기록 변경 0, 이유 키 구분)·C03(NEU 달성과 플레이 구분),
    /// §5 S02(런 ID가 정산 키, 정산 대기 중 새 런으로 덮어쓰기 불가), RD-03 §4(런마다 새 실행 수명, 결정성),
    /// RD-19 §2(런/프로필 저장 경계), 정본 `18` 시작 덱·`04` Player_Stats(HP 80, Crystal 3).
    /// 역사 테스트 T13-01·04·05·19·20은 참고 후보이며 분류는 CANDIDATE 그대로다. 해금 갱신(IMP-034A)·정산 처리(IMP-033A)는 범위 밖이다.
    /// </summary>
    [Category("IMP_028")]
    public class Imp028RunStateStartContractTests
    {
        private static readonly string[] MvpClasses = { "NEC", "ELE", "BEA", "HOL" };

        private static MetaSaveDTO MetaWith(params string[] unlocked)
        {
            var meta = MetaSaveDTO.New();
            meta.UnlockedClasses.AddRange(unlocked);
            return meta;
        }

        private static string Snapshot(RunState run) => SaveJson.Write(RunSave.Capture(run, RunSavePhase.Map));

        private static OfficialProductCatalog Official => OfficialBattleFixture.Catalog;

        private static string MetaSnapshot(MetaSaveDTO meta) =>
            string.Join("|", string.Join(",", meta.UnlockedClasses), string.Join(",", meta.UnlockedCards), string.Join(",", meta.UnlockedRelics), meta.LastSettledRunId ?? "", meta.Stats?.LastClass ?? "");

        private static RunState EndedRun(string runId, MetaSaveDTO meta)
        {
            var run = ClassSelectionFlow.TryStartNewRun(runId, 41, "NEC", RunStartProfile.FromMeta(meta)).Run;
            run.Outcome = RunOutcome.Defeat;
            return run;
        }

        // ---------------------------------------------------------------- G01 정상 시작

        [TestCase("NEC")]
        [TestCase("ELE")]
        [TestCase("BEA")]
        [TestCase("HOL")]
        public void G01_UnlockedMvpClass_StartsWithRunId_Hp80_Crystal3_OfficialStartDeck(string classId)
        {
            var profile = RunStartProfile.FromMeta(MetaWith("ELE", "BEA", "HOL"));
            var result = ClassSelectionFlow.TryStartNewRun("RUN-" + classId, 2801, classId, profile);

            Assert.AreEqual(RunStartStatus.Started, result.Status);
            var run = result.Run;
            Assert.IsNotNull(run);
            Assert.AreEqual("RUN-" + classId, run.RunId);
            Assert.AreEqual("RUN-" + classId, run.IdRegistry.RunId.Value, "런 범위 ID 레지스트리는 요청 런 ID에 귀속");
            Assert.AreEqual(classId, run.StartClass);
            Assert.AreEqual((80, 80), (run.MaxHp, run.CurrentHp), "초기 최대·현재 HP 80");
            Assert.AreEqual(3, run.StartCrystal, "기본 Crystal 3");
            Assert.AreEqual(RunMode.FiveFloors, run.Mode);
            Assert.AreEqual((RunOutcome.InProgress, 1, 0), (run.Outcome, run.Floor, run.StageIndex), "첫 층 첫 노드에서 진행 중");
            Assert.AreEqual(ClassSelectionFlow.StartGold(classId), run.Gold);
            CollectionAssert.AreEqual(new[] { ClassSelectionFlow.StartRelic(classId) }, run.Relics);

            var deck = ClassSelectionFlow.StartDeck(classId);
            Assert.AreEqual(10, deck.Count, "시작 덱 10장");
            CollectionAssert.AreEqual(deck, run.Deck.Select(c => c.CardId), "클래스 공식 시작 덱 순서");
            Assert.AreEqual(10, run.Deck.Select(c => c.InstanceId).Distinct().Count(), "런 카드 인스턴스 ID 유일");
            Assert.IsTrue(run.Deck.All(c => c.InstanceId >= 1));
        }

        // ---------------------------------------------------------------- G02 클래스 선택 거부

        [TestCase("ELE", RunStartStatus.ClassLocked)]
        [TestCase("HOL", RunStartStatus.ClassLocked)]
        [TestCase("NEU", RunStartStatus.ClassNotPlayable)]
        [TestCase("COM", RunStartStatus.UnknownClass)]
        [TestCase("nec", RunStartStatus.UnknownClass)]
        [TestCase("", RunStartStatus.UnknownClass)]
        [TestCase(null, RunStartStatus.UnknownClass)]
        public void G02_LockedUnknownOrNeuClass_RejectedWithReasonKey_NoSideEffects(string classId, RunStartStatus expected)
        {
            var meta = MetaWith("NEU"); // NEU 달성 기록은 있으나 MVP 플레이는 불가 (C03)
            string metaBefore = MetaSnapshot(meta);
            var profile = RunStartProfile.FromMeta(meta);

            Assert.AreEqual(expected, ClassSelectionFlow.CheckStart("RUN-REJECT", classId, profile));
            var result = ClassSelectionFlow.TryStartNewRun("RUN-REJECT", 2802, classId, profile);

            Assert.AreEqual(expected, result.Status);
            Assert.IsNull(result.Run, "거부된 요청은 런을 만들지 않는다");
            Assert.AreEqual(metaBefore, MetaSnapshot(meta), "프로필 변경 0 (LastClass 포함)");

            // 거부가 이후 시작에 상태를 남기지 않는다: 같은 입력의 정상 시작은 거부 이력과 무관하게 같다.
            var after = ClassSelectionFlow.TryStartNewRun("RUN-OK", 2802, "NEC", profile).Run;
            var clean = ClassSelectionFlow.TryStartNewRun("RUN-OK", 2802, "NEC", RunStartProfile.FromMeta(MetaWith("NEU"))).Run;
            Assert.AreEqual(Snapshot(clean), Snapshot(after));
        }

        [Test]
        public void G02_NeuRecord_IsReportedButNeverPlayable()
        {
            var profile = RunStartProfile.FromMeta(MetaWith("ELE", "BEA", "HOL", "NEU"));
            Assert.IsTrue(profile.IsClassUnlocked("NEU"), "NEU 조건 달성 기록 보존·조회");
            Assert.AreEqual(RunStartStatus.ClassNotPlayable, ClassSelectionFlow.CheckStart("RUN-NEU", "NEU", profile),
                "기록과 실제 플레이 가능 여부 구분 (RD-13 C03)");
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("   ")]
        public void G02_MissingRunId_Rejected(string runId)
        {
            var result = ClassSelectionFlow.TryStartNewRun(runId, 2803, "NEC", RunStartProfile.FromMeta(MetaSaveDTO.New()));
            Assert.AreEqual(RunStartStatus.InvalidRunId, result.Status);
            Assert.IsNull(result.Run);
        }

        // ---------------------------------------------------------------- G03 미완료 정산 차단

        [Test]
        public void G03_PendingSettlement_BlocksNewRun_KeepsSettlementAndProfileUntouched()
        {
            var files = new MemoryFiles();
            var official = Official;
            var runStore = new OfficialRunCheckpointStore("save", files);
            var profileStore = new OfficialProfileFileStore("save", files);
            Assert.AreEqual(OfficialProfileStoreStatus.Ok, profileStore.TryCreateNew(out var pState, out _, out _));
            Assert.AreEqual(OfficialCheckpointStatus.Ok, OfficialRunCheckpointSession.TryStartNew(
                runStore, official, "RUN-ENDED", 28041L, "NEC", RunStartProfile.FromOfficialState(pState), out var session));
            Assert.AreEqual(OfficialCheckpointStatus.Ok, session.TryForfeit());
            var before = files.Contents();
            int writes = files.Writes;

            var profile = OfficialSettlementRecovery.ReadOfficialRunStartProfile(runStore, profileStore, official);
            Assert.IsTrue(profile.IsAvailable);
            Assert.IsTrue(profile.HasPendingSettlement);
            Assert.AreEqual("RUN-ENDED", profile.PendingSettlementRunId);

            var result = ClassSelectionFlow.TryStartNewRun("RUN-NEW", 2804, "NEC", profile);
            Assert.AreEqual(RunStartStatus.PendingSettlement, result.Status);
            Assert.IsNull(result.Run);
            CollectionAssert.AreEqual(before, files.Contents(), "정산 슬롯·프로필 파일 변경 0 (자동 완료·삭제 없음)");
            Assert.AreEqual(writes, files.Writes, "조회와 거부는 쓰기를 하지 않는다");
        }

        [Test]
        public void G03_SettlementAppliedToProfileButRunEndNotRecorded_StillBlocks_ThenAllowsAfterRunEnd()
        {
            var files = new MemoryFiles();
            var official = Official;
            var runStore = new OfficialRunCheckpointStore("save", files);
            var profileStore = new OfficialProfileFileStore("save", files);
            Assert.AreEqual(OfficialProfileStoreStatus.Ok, profileStore.TryCreateNew(out var pState, out string pJson, out _));
            Assert.AreEqual(OfficialCheckpointStatus.Ok, OfficialRunCheckpointSession.TryStartNew(
                runStore, official, "RUN-ENDED", 28042L, "NEC", RunStartProfile.FromOfficialState(pState), out var session));
            Assert.AreEqual(OfficialCheckpointStatus.Ok, session.TryForfeit());

            // 프로필 반영 완료, 런 종료 기록(슬롯 정리) 전 상태를 공식 경로로 재현
            Assert.AreEqual(RunSettlementStatus.Pending,
                RunSettlementFlow.TryBegin(new RunSettlementLedger(), session.Run, session.Run.RunId, out var target));
            var p = PlayerProfile.FromRestoredState(pState);
            Assert.IsTrue(p.TryApply(target, out _));
            Assert.AreEqual(OfficialProfileStoreStatus.Ok, profileStore.TrySave(pJson, p.State, out _, out _));

            var profile = OfficialSettlementRecovery.ReadOfficialRunStartProfile(runStore, profileStore, official);
            Assert.AreEqual("RUN-ENDED", profile.LastSettledRunId);
            Assert.IsTrue(profile.HasPendingSettlement, "RD-19 §3: 프로필 반영 후·런 종료 기록 전도 미완료 정산");
            Assert.AreEqual(RunStartStatus.PendingSettlement, ClassSelectionFlow.CheckStart("RUN-NEW", "NEC", profile));

            Assert.AreEqual(OfficialSettlementRecoveryStatus.Settled,
                OfficialSettlementRecovery.TrySettlePendingFromFiles(runStore, profileStore, official, out _));
            var cleared = OfficialSettlementRecovery.ReadOfficialRunStartProfile(runStore, profileStore, official);
            Assert.IsFalse(cleared.HasPendingSettlement);
            Assert.AreEqual(RunStartStatus.Started, ClassSelectionFlow.TryStartNewRun("RUN-NEW", 2805, "NEC", cleared).Status);
        }

        [Test]
        public void G03_NoSlotOrInProgressSlot_IsNotPendingSettlement()
        {
            var files = new MemoryFiles();
            var official = Official;
            var runStore = new OfficialRunCheckpointStore("save", files);
            var profileStore = new OfficialProfileFileStore("save", files);
            Assert.AreEqual(OfficialProfileStoreStatus.Ok, profileStore.TryCreateNew(out _, out _, out _));
            var empty = OfficialSettlementRecovery.ReadOfficialRunStartProfile(runStore, profileStore, official);
            Assert.IsTrue(empty.IsAvailable);
            Assert.IsFalse(empty.HasPendingSettlement);
            Assert.IsNull(empty.ActiveRunId);
            CollectionAssert.AreEqual(new[] { "NEC" }, MvpClasses.Where(empty.IsClassUnlocked), "신규 프로필은 NEC만");

            Assert.AreEqual(OfficialCheckpointStatus.Ok, OfficialRunCheckpointSession.TryStartNew(
                runStore, official, "RUN-ACTIVE", 2806, "NEC", empty, out _));
            var profile = OfficialSettlementRecovery.ReadOfficialRunStartProfile(runStore, profileStore, official);
            Assert.IsFalse(profile.HasPendingSettlement);
            Assert.AreEqual("RUN-ACTIVE", profile.ActiveRunId);
            Assert.AreEqual(RunStartStatus.Started, ClassSelectionFlow.CheckStart("RUN-OTHER", "NEC", profile));
        }

        [Test]
        public void G03_RunIdReuse_OfActiveSlotOrSettledRun_Rejected()
        {
            var meta = MetaSaveDTO.New();
            meta.LastSettledRunId = "RUN-SETTLED";
            var active = ClassSelectionFlow.TryStartNewRun("RUN-ACTIVE", 2807, "NEC", RunStartProfile.FromMeta(MetaSaveDTO.New())).Run;
            var profile = RunStartProfile.FromMeta(meta, RunSave.Capture(active, RunSavePhase.Map));

            Assert.AreEqual(RunStartStatus.RunIdInUse, ClassSelectionFlow.CheckStart("RUN-ACTIVE", "NEC", profile),
                "진행 중 슬롯의 런 ID 재사용 거부 (RD-03 §4 새 실행 수명)");
            Assert.AreEqual(RunStartStatus.RunIdInUse, ClassSelectionFlow.CheckStart("RUN-SETTLED", "NEC", profile),
                "정산 키인 런 ID 재사용 거부 (RD-13 S02)");
        }

        // ---------------------------------------------------------------- G04 시작 덱 및 상태 격리

        [Test]
        public void G04_TwoRunsFromSameProfile_AreIsolatedFromEachOtherDefinitionsAndProfile()
        {
            var meta = MetaWith("BEA");
            string metaBefore = MetaSnapshot(meta);
            var profile = RunStartProfile.FromMeta(meta);
            var a = ClassSelectionFlow.TryStartNewRun("RUN-A", 2808, "BEA", profile).Run;
            var b = ClassSelectionFlow.TryStartNewRun("RUN-B", 2808, "BEA", profile).Run;
            string bBefore = Snapshot(b);
            var definitionDeck = ClassSelectionFlow.StartDeck("BEA").ToArray();

            Assert.AreNotSame(a.Deck, b.Deck);
            Assert.IsFalse(a.Deck.Intersect(b.Deck).Any(), "카드 인스턴스 객체를 공유하지 않는다");
            Assert.AreNotEqual(a.IdRegistry.RunId, b.IdRegistry.RunId);

            a.CurrentHp = 12;
            a.Gold = 999;
            a.AddCard("NEU_MON_002");
            a.RemoveCard(a.Deck[0]);
            a.Relics.Clear();
            a.Deck[0].CardId = "CHANGED";

            Assert.AreEqual(bBefore, Snapshot(b), "다른 런 상태 불변");
            CollectionAssert.AreEqual(definitionDeck, ClassSelectionFlow.StartDeck("BEA"), "시작 덱 정의 불변");
            Assert.AreEqual(metaBefore, MetaSnapshot(meta), "TryStartNewRun은 프로필을 바꾸지 않는다");
            Assert.IsTrue(profile.IsClassUnlocked("BEA"));
        }

        // ---------------------------------------------------------------- G05 결정성 및 기존 계약

        [Test]
        public void G05_SameInputs_SameRunState()
        {
            var meta = MetaWith("HOL");
            meta.UnlockedCards.Add("UNL_CARD_RARE_T1");
            meta.UnlockedRelics.Add("UNL_RELIC_BOSS");
            var profile = RunStartProfile.FromMeta(meta);

            string first = Snapshot(ClassSelectionFlow.TryStartNewRun("RUN-DET", 2809, "HOL", profile).Run);
            string second = Snapshot(ClassSelectionFlow.TryStartNewRun("RUN-DET", 2809, "HOL", profile).Run);
            Assert.AreEqual(first, second, "같은 런 ID·시드·클래스·프로필 → 같은 초기 상태");
        }

        [Test]
        public void G05_RunIdAndBattleSessionIdsAreDistinct_FirstTurnCrystal3()
        {
            var data = StageOneBattleSim.Loaded();
            var run = ClassSelectionFlow.TryStartNewRun("RUN-SESSION", 2810, "NEC", RunStartProfile.FromMeta(MetaSaveDTO.New())).Run;
            run.Relics.Clear(); // 유물 효과 없이 기본 Crystal만 확인한다.

            var first = RunBattle.Start(run, data);
            first.StartPlayerTurn();
            Assert.AreEqual(3, first.Player.CurrentCrystal, "전투 첫 턴 기본 Crystal 3");
            Assert.AreEqual(80, first.Player.MaxHP.FinalValue);
            first.CloseSession();
            var second = RunBattle.Start(run, data);

            Assert.AreNotEqual(run.RunId, first.SessionId.ToString(), "런 ID와 전투 세션 ID는 다른 수명");
            Assert.AreNotEqual(first.SessionId, second.SessionId, "같은 런의 전투마다 새 세션");
            Assert.AreEqual("RUN-SESSION", run.RunId, "전투 시작은 런 ID를 바꾸지 않는다");
        }

        // ---------------------------------------------------------------- G06 프로필 조회 책임

        [Test]
        public void G06_ProfileQuery_IsReadOnlySnapshot_DetachedFromLaterProfileChanges()
        {
            var files = new MemoryFiles();
            var official = Official;
            var runStore = new OfficialRunCheckpointStore("save", files);
            var profileStore = new OfficialProfileFileStore("save", files);
            Assert.AreEqual(OfficialProfileStoreStatus.Ok, profileStore.TryCreateNew(out var pState, out string pJson, out _));
            int writes = files.Writes;

            var profile = OfficialSettlementRecovery.ReadOfficialRunStartProfile(runStore, profileStore, official);
            Assert.AreEqual(writes, files.Writes, "조회는 쓰기 0");
            Assert.IsTrue(profile.IsAvailable);
            CollectionAssert.AreEqual(new[] { "NEC" }, MvpClasses.Where(profile.IsClassUnlocked));

            // 이후 프로필이 승리 정산으로 ELE를 해금해도 기존 조회 스냅샷은 변하지 않는다
            var p = PlayerProfile.FromRestoredState(pState);
            var won = official.TryStartOfficialRun("RUN-UNLOCK-ELE", 28101L, "NEC", profile).Run;
            for (int i = 0; i < 45; i++)
            {
                string nid = won.CurrentNodeId;
                Assert.IsTrue(RunProgression.TryConfirmNodeEffect(won, won.RunId, nid, "Imp028:" + nid, out _, out _, "Imp028"));
                Assert.IsTrue(RunProgression.TryCompleteNode(won, won.RunId, nid, out _));
            }
            Assert.AreEqual(RunOutcome.Victory, won.Outcome);
            Assert.AreEqual(RunEndStatus.Confirmed, RunEndFlow.TryConfirmEnd(won, won.RunId, out _));
            Assert.AreEqual(RunSettlementStatus.Pending,
                RunSettlementFlow.TryBegin(new RunSettlementLedger(), won, won.RunId, out var target));
            Assert.IsTrue(p.TryApply(target, out _));
            Assert.AreEqual(OfficialProfileStoreStatus.Ok, profileStore.TrySave(pJson, p.State, out _, out _));

            Assert.IsFalse(profile.IsClassUnlocked("ELE"), "이미 받은 조회 결과는 이후 프로필 변경과 분리된다");
            Assert.IsTrue(OfficialSettlementRecovery.ReadOfficialRunStartProfile(runStore, profileStore, official).IsClassUnlocked("ELE"), "다시 조회하면 현재 상태");
        }

        [TestCase("profile")]
        [TestCase("run")]
        public void G06_UnreadableProfileOrSlot_IsUnavailable_NeverTreatedAsNewProfile(string broken)
        {
            var files = new MemoryFiles();
            var official = Official;
            var runStore = new OfficialRunCheckpointStore("save", files);
            var profileStore = new OfficialProfileFileStore("save", files);
            Assert.AreEqual(OfficialProfileStoreStatus.Ok, profileStore.TryCreateNew(out _, out _, out _));
            files.Put(System.IO.Path.Combine("save", broken == "profile" ? OfficialProfileFileStore.FileName : OfficialRunCheckpointStore.FileName), "{ not json");
            var before = files.Contents();

            var profile = OfficialSettlementRecovery.ReadOfficialRunStartProfile(runStore, profileStore, official);
            Assert.IsFalse(profile.IsAvailable, "읽기 실패를 신규 프로필로 대체하지 않는다 (RD-13 C01, T13-01 참고)");
            Assert.IsFalse(profile.IsClassUnlocked("NEC"), "조회 불가 상태에서는 어떤 클래스도 시작 가능으로 보고하지 않는다");
            var result = ClassSelectionFlow.TryStartNewRun("RUN-NEW", 2811, "NEC", profile);
            Assert.AreEqual(RunStartStatus.ProfileUnavailable, result.Status);
            Assert.IsNull(result.Run);
            Assert.AreEqual(RunStartStatus.ProfileUnavailable, ClassSelectionFlow.CheckStart("RUN-NEW", "NEC", null));
            CollectionAssert.AreEqual(before, files.Contents(), "손상 파일을 고치거나 지우지 않는다");
        }

        [Test]
        public void G06_TryStartNewRun_RejectsMissingRunIdAndSettledRunIdReuse_WithoutProfileChange()
        {
            var meta = MetaSaveDTO.New();
            meta.LastSettledRunId = "RUN-SETTLED";
            string before = MetaSnapshot(meta);
            var profile = RunStartProfile.FromMeta(meta);

            Assert.AreEqual(RunStartStatus.InvalidRunId, ClassSelectionFlow.TryStartNewRun(null, 2812, "NEC", profile).Status);
            Assert.AreEqual(RunStartStatus.InvalidRunId, ClassSelectionFlow.TryStartNewRun(" ", 2812, "NEC", profile).Status);
            Assert.AreEqual(RunStartStatus.RunIdInUse, ClassSelectionFlow.TryStartNewRun("RUN-SETTLED", 2812, "NEC", profile).Status);
            Assert.AreEqual(before, MetaSnapshot(meta), "거부 시 프로필 변경 0");
        }

        [Test]
        public void G06_SnapshotUnlockLists_CannotBeMutatedThroughCasts()
        {
            var meta = MetaSaveDTO.New();
            meta.UnlockedCards.Add("UNL_CARD_RARE_T1");
            meta.UnlockedRelics.Add("UNL_RELIC_BOSS");
            var profile = RunStartProfile.FromMeta(meta);

            Assert.IsNotInstanceOf<string[]>(profile.UnlockedCards, "변경 가능한 배열을 그대로 노출하지 않는다");
            Assert.IsNotInstanceOf<string[]>(profile.UnlockedRelics);
            if (profile.UnlockedCards is IList<string> cards) Assert.Throws<NotSupportedException>(() => cards[0] = "UNL_CARD_LEG");
            if (profile.UnlockedRelics is IList<string> relics) Assert.Throws<NotSupportedException>(() => relics.Add("UNL_RELIC_X"));

            var run = ClassSelectionFlow.TryStartNewRun("RUN-SNAP", 2813, "NEC", profile).Run;
            Assert.IsTrue(run.RareCardsUnlocked);
            Assert.IsFalse(run.LegendaryCardsUnlocked, "스냅샷 밖의 해금이 런에 들어가지 않는다");
            CollectionAssert.AreEqual(new[] { "UNL_RELIC_BOSS" }, run.UnlockedRelicsAtStart);
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("   ")]
        public void G03_SettlementPendingSlotWithMissingRunId_StillBlocksNewRun(string slotRunId)
        {
            var ended = EndedRun("RUN-ENDED", MetaSaveDTO.New());
            var slot = RunSave.CaptureSettlement(ended, new SettlementPendingDTO
            {
                RunId = ended.RunId, Outcome = ended.Outcome, ReachedFloor = ended.Floor, ReachedStageIndex = ended.StageIndex, Stats = new MetaStatsDTO()
            });
            slot.RunId = slotRunId;
            var profile = RunStartProfile.FromMeta(MetaSaveDTO.New(), slot);

            Assert.IsTrue(profile.HasPendingSettlement, "정산 대기 판정은 단계로 한다 (런 ID 누락으로 우회 불가)");
            var result = ClassSelectionFlow.TryStartNewRun("RUN-NEW", 2814, "NEC", profile);
            Assert.AreEqual(RunStartStatus.PendingSettlement, result.Status);
            Assert.IsNull(result.Run);
        }

        private sealed class MemoryFiles : ISaveFileSystem
        {
            private readonly Dictionary<string, string> _files = new Dictionary<string, string>();
            public int Writes { get; private set; }
            public void Put(string path, string contents) => _files[path] = contents;
            public KeyValuePair<string, string>[] Contents() => _files.OrderBy(p => p.Key, StringComparer.Ordinal).ToArray();
            public void CreateDirectory(string path) { }
            public bool Exists(string path) => _files.ContainsKey(path);
            public string ReadAllText(string path) => _files[path];
            public void WriteAllText(string path, string contents) { Writes++; _files[path] = contents; }
            public void Move(string source, string destination) { Writes++; _files[destination] = _files[source]; _files.Remove(source); }
            public void Replace(string source, string destination) { Writes++; _files[destination] = _files[source]; _files.Remove(source); }
            public void Delete(string path) { Writes++; _files.Remove(path); }
            public string[] GetFiles(string path, string pattern) => _files.Keys.Where(key => key.EndsWith(".tmp")).ToArray();
        }
    }
}
