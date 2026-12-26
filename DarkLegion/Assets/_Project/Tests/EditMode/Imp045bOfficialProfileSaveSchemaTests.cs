using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-045B (#209) 공식 프로필 저장 스키마 v2 (`RD-19` §4·§9·§10, `RD-13` C01~C03·D01~D02·S02·§7, Issue #209 완료 조건).
    /// 사용자 승인 D-01~05 A안, FIX-01~07. RC-SAVE04~05 원본은 미확보 상태이며 위 RD 계약을 대체 근거로 쓴다 (D-01).
    /// 이 Issue는 DTO ⇄ <see cref="PlayerProfileState"/> 인메모리 왕복까지다. PlayerProfile 복원 진입점·커밋·파일·정산 장부는 IMP-048 책임이다 (D-04).
    /// </summary>
    [Category("IMP_045B")]
    public class Imp045bOfficialProfileSaveSchemaTests
    {
        private const string F1 = "ACH_CLEAR_F1";
        private const string F5 = "ACH_CLEAR_F5";

        // 실제 시작·종료·정산 경로로 만든 프로필 (불변 상태이므로 테스트 사이에 공유한다).
        private static PlayerProfile _rich;
        private static List<RunState> _richRuns;

        [OneTimeSetUp]
        public void BuildRichProfile()
        {
            _richRuns = new List<RunState>();
            _rich = PlayerProfile.New();
            Settle(_rich, Keep(Win(_rich, "NEC", "RUN-045B-01")));
            var deck = Keep(Start(_rich, "ELE", "RUN-045B-02"));
            CompleteNodes(deck, RunMap.NodesPerFloor); // 1층 정상 완료 → 패배여도 F1 (PM-05)
            deck.RecordEmptyDeckDefeat("SHOP:F2-N1:REMOVE");
            Settle(_rich, deck);
            var quit = Keep(Start(_rich, "ELE", "RUN-045B-03"));
            RunLifecycle.Forfeit(quit);
            Settle(_rich, quit);
            Settle(_rich, Keep(Win(_rich, "ELE", "RUN-045B-04")));
            Settle(_rich, Keep(Win(_rich, "BEA", "RUN-045B-05")));
            Settle(_rich, Keep(Win(_rich, "HOL", "RUN-045B-06"))); // NEU 조건 달성
            Settle(_rich, Keep(Win(_rich, "NEC", "RUN-045B-07"))); // 반복 승리: 횟수만 증가
        }

        // ---------- helpers ----------

        private static RunState Keep(RunState run)
        {
            _richRuns.Add(run);
            return run;
        }

        private static RunState Start(PlayerProfile profile, string classId, string runId)
        {
            var start = ClassSelectionFlow.TryStartNewRun(runId, 4502, classId, RunStartProfile.FromProfile(profile));
            Assert.IsTrue(start.Started, classId + ": " + start.Status);
            start.Run.TutorialEnabled = false;
            return start.Run;
        }

        private static void CompleteNodes(RunState run, int count)
        {
            for (int i = 0; i < count; i++)
            {
                string nodeId = run.CurrentNodeId;
                Assert.IsTrue(RunProgression.TryConfirmNodeEffect(run, run.RunId, nodeId, "Imp045b:" + nodeId, out _, out var st, "Imp045b"), st.ToString());
                Assert.IsTrue(RunFlow.TryCompleteNode(run, run.RunId, nodeId, out var result), result?.Status.ToString());
            }
        }

        private static RunState Win(PlayerProfile profile, string classId, string runId)
        {
            var run = Start(profile, classId, runId);
            int guard = 0;
            while (run.Outcome == RunOutcome.InProgress && guard++ < 60) CompleteNodes(run, 1);
            Assert.AreEqual(RunOutcome.Victory, run.Outcome);
            return run;
        }

        private static RunSettlementReceipt Settle(PlayerProfile profile, RunState run)
        {
            var ledger = new RunSettlementLedger();
            if (run.EndConfirmation == null)
                Assert.AreEqual(RunEndStatus.Confirmed, RunEndFlow.TryConfirmEnd(run, run.RunId, out _));
            Assert.AreEqual(RunSettlementStatus.Pending, RunSettlementFlow.TryBegin(ledger, run, run.RunId, out _));
            Assert.AreEqual(RunSettlementStatus.Settled, RunSettlementFlow.TryComplete(ledger, profile, run.EndConfirmation.SettlementKey, out var receipt));
            return receipt;
        }

        private static string Describe(PlayerProfileState s) =>
            string.Join(",", s.UnlockedClassIds) + "|" + s.IsNeuConditionAchieved + "|"
            + string.Join(",", s.ClassClears.Select(c => c.ClassId + "/" + c.DifficultyId + "=" + c.VictoryCount)) + "|"
            + s.VictoryCount + "/" + s.DefeatCount + "/" + s.ForfeitCount + "|" + s.LastSettledRunId + "|" + s.SettledRunCount + "|"
            + string.Join(",", s.AchievementIds);

        private static OfficialProfileSaveDTO RichDto() => OfficialProfileSave.Capture(_rich.State);

        private static OfficialProfileSaveDTO Clone(OfficialProfileSaveDTO dto) => OfficialProfileSave.FromJson(OfficialProfileSave.ToJson(dto));

        private static OfficialProfileSaveDTO.Receipt ReceiptOf(OfficialProfileSaveDTO dto, string runId) => dto.Receipts.Single(r => r.RunId == runId);

        private static void AssertRejected(OfficialProfileSaveDTO dto, string fragment)
        {
            Assert.IsFalse(OfficialProfileSave.Validate(dto, out var errors), "Validate must reject: " + fragment);
            Assert.That(errors.Any(e => e.Contains(fragment)), "expected an error containing '" + fragment + "' but got: " + string.Join(" | ", errors));
            Assert.IsFalse(OfficialProfileSave.TryRestore(dto, out var state, out var restoreErrors));
            Assert.IsNull(state);
            Assert.IsNotEmpty(restoreErrors);
            Assert.Throws<OfficialProfileSaveFormatException>(() => OfficialProfileSave.Restore(dto));
            Assert.Throws<OfficialProfileSaveFormatException>(() => OfficialProfileSave.ToJson(dto), "invalid profiles are never written");
        }

        private static void AssertJsonRejected(string json, string label)
        {
            Assert.IsFalse(OfficialProfileSave.TryFromJson(json, out var dto, out var error), label + " must be rejected");
            Assert.IsNull(dto, label);
            Assert.IsFalse(string.IsNullOrEmpty(error), label);
            Assert.Throws<OfficialProfileSaveFormatException>(() => OfficialProfileSave.FromJson(json), label);
        }

        private static string Replace(string json, string from, string to)
        {
            int at = json.IndexOf(from, StringComparison.Ordinal);
            Assert.GreaterOrEqual(at, 0, "fixture text not found: " + from);
            Assert.AreEqual(at, json.LastIndexOf(from, StringComparison.Ordinal), "fixture text is not unique: " + from);
            return json.Substring(0, at) + to + json.Substring(at + from.Length);
        }

        // ========== A. 정상 상태와 왕복 (RD-19 §4, RD-13 C01~C03·S02) ==========

        [Test]
        public void A01_NewProfile_RoundTrips_AsNecOnly_WithoutReceipts()
        {
            var state = PlayerProfile.New().State;
            var dto = OfficialProfileSave.Capture(state);
            Assert.AreEqual(3, dto.SaveVersion);
            CollectionAssert.AreEqual(new[] { "NEC" }, dto.UnlockedClassIds);
            Assert.IsEmpty(dto.ClassClears);
            Assert.IsEmpty(dto.Receipts);
            Assert.IsEmpty(dto.AchievementIds);
            Assert.IsNull(dto.LastSettledRunId);
            Assert.AreEqual(0, dto.VictoryCount + dto.DefeatCount + dto.ForfeitCount);

            string json = OfficialProfileSave.ToJson(dto);
            var restored = OfficialProfileSave.Restore(OfficialProfileSave.FromJson(json));
            Assert.AreEqual(Describe(state), Describe(restored));
            Assert.IsTrue(restored.IsClassUnlocked("NEC"));
            Assert.IsFalse(restored.IsClassUnlocked("ELE"));
        }

        [Test]
        public void A02_RichProfileFromRealSettlements_RoundTripsEveryPersistentField()
        {
            var state = _rich.State;
            CollectionAssert.AreEqual(new[] { "NEC", "ELE", "BEA", "HOL", "NEU" }, state.UnlockedClassIds.ToArray(), "fixture: sequential unlock + NEU");
            Assert.AreEqual(5, state.VictoryCount);
            Assert.AreEqual(1, state.DefeatCount);
            Assert.AreEqual(1, state.ForfeitCount);
            Assert.AreEqual(2, state.GetClearCount("NEC", RunDifficulty.NormalId));
            CollectionAssert.AreEqual(new[] { F1, F5 }, state.AchievementIds.ToArray());

            var dto = OfficialProfileSave.Capture(state);
            Assert.AreEqual(7, dto.Receipts.Count, "every applied settlement is persisted, not only the last (D-03)");
            Assert.AreEqual("RUN-045B-07", dto.LastSettledRunId);
            foreach (var r in dto.Receipts.Where(x => x.Outcome == RunOutcome.Victory))
                StringAssert.EndsWith("-N" + RunMap.NodesPerFloor, r.EndNodeId, "victory ends on the final node");

            var restored = OfficialProfileSave.Restore(OfficialProfileSave.FromJson(OfficialProfileSave.ToJson(dto)));
            Assert.AreEqual(Describe(state), Describe(restored));
            Assert.IsTrue(restored.IsNeuConditionAchieved);
            Assert.IsTrue(restored.HasAchievement(F1) && restored.HasAchievement(F5));
            foreach (var run in _richRuns)
                Assert.IsTrue(restored.IsRunSettled(run.RunId), run.RunId);
        }

        [Test]
        public void A03_RestoredState_TryGetApplied_ReturnsTheOriginalApplication_ForEverySettlementKey()
        {
            var restored = OfficialProfileSave.Restore(Clone(RichDto()));
            foreach (var run in _richRuns)
            {
                var key = run.EndConfirmation.SettlementKey;
                Assert.IsTrue(_rich.State.TryGetApplied(key, out var original), run.RunId);
                Assert.IsTrue(restored.TryGetApplied(key, out var again), run.RunId + " key survives restore");
                CollectionAssert.AreEqual(original.NewUnlockIds.ToArray(), again.NewUnlockIds.ToArray(), run.RunId);
                CollectionAssert.AreEqual(original.NewAchievementIds.ToArray(), again.NewAchievementIds.ToArray(), run.RunId);
                Assert.IsFalse(restored.TryGetApplied(new RunSettlementKey(run.RunId, run.Outcome, "F1-N2"), out _), "a different end is a different key");
            }
            var hol = _richRuns.Single(r => r.RunId == "RUN-045B-06").EndConfirmation.SettlementKey;
            Assert.IsTrue(restored.TryGetApplied(hol, out var holApplied));
            CollectionAssert.AreEqual(new[] { "NEU" }, holApplied.NewUnlockIds.ToArray(), "NEU first achievement is recorded once, on its receipt");
        }

        [Test]
        public void A04_Serialization_IsDeterministic_AndStableAcrossRoundTrips()
        {
            string first = OfficialProfileSave.ToJson(RichDto());
            Assert.AreEqual(first, OfficialProfileSave.ToJson(RichDto()));
            string second = OfficialProfileSave.ToJson(OfficialProfileSave.Capture(OfficialProfileSave.Restore(OfficialProfileSave.FromJson(first))));
            Assert.AreEqual(first, second);

            // 같은 내용을 다른 순서로 적은 입력도 같은 상태로 복원되고, 다시 쓰면 같은 정규 형식이 된다.
            var shuffled = Clone(RichDto());
            shuffled.Receipts.Reverse();
            shuffled.ClassClears.Reverse();
            shuffled.UnlockedClassIds.Reverse();
            shuffled.AchievementIds.Reverse();
            Assert.AreEqual(first, OfficialProfileSave.ToJson(OfficialProfileSave.Capture(OfficialProfileSave.Restore(shuffled))));
        }

        // ========== B. 스키마 버전과 레거시 분리 (RD-19 §10, D-02) ==========

        [Test]
        public void B01_OnlyVersionThreeIsAccepted()
        {
            string json = OfficialProfileSave.ToJson(RichDto());
            StringAssert.StartsWith("{\"SaveVersion\":3,", json);
            foreach (var v in new[] { "0", "1", "2", "4", "-1", "2147483647", "\"3\"", "3.0", "null" })
                AssertJsonRejected(Replace(json, "\"SaveVersion\":3,", "\"SaveVersion\":" + v + ","), "SaveVersion " + v);
            var dto = RichDto();
            dto.SaveVersion = 2;
            AssertRejected(dto, "SaveVersion");
        }

        [Test]
        public void B02_LegacyMetaSave_V0V1_AndVersionPatchedLegacy_AreNotOfficialProfiles()
        {
            var legacy = MetaSaveDTO.New();
            legacy.UnlockedClasses.Add("NEC");
            legacy.LastSettledRunId = "RUN-LEGACY";
            string v1 = MetaSaveJson.Write(legacy);
            AssertJsonRejected(v1, "MetaSave v1");
            AssertJsonRejected(Replace(v1, "\"SaveVersion\":1", "\"SaveVersion\":3"), "MetaSave v1 with version patched to 3");
            AssertJsonRejected(Replace(v1, "\"SaveVersion\":1", "\"SaveVersion\":0"), "MetaSave v0");
            AssertJsonRejected("{\"UnlockedClasses\":[\"NEC\"],\"MetaSoul\":5}", "MetaSave v0 without version");
        }

        [Test]
        public void B03_LegacyMetaReader_RejectsOfficialProfile_AndLegacyRoundTripIsUnchanged()
        {
            string official = OfficialProfileSave.ToJson(RichDto());
            Assert.Throws<InvalidOperationException>(() => MetaSaveJson.Read(official), "legacy reader must not accept v2");

            var legacy = MetaSaveDTO.New();
            legacy.UnlockedClasses.Add("NEC");
            legacy.MetaSoul = 7;
            string v1 = MetaSaveJson.Write(legacy);
            Assert.AreEqual(v1, MetaSaveJson.Write(MetaSaveJson.Read(v1)), "legacy MetaSave v1 keeps working");
        }

        // ========== C. 형식 검증 (RD-19 §9, FIX-01) ==========

        [Test]
        public void C01_MissingUnknownDuplicateWrongTypeTruncatedAndCorruptedJson_AreRejected()
        {
            string json = OfficialProfileSave.ToJson(RichDto());
            var cases = new Dictionary<string, string>
            {
                ["missing root field"] = Replace(json, ",\"ForfeitCount\":1", ""),
                ["unknown root field"] = Replace(json, "\"SaveVersion\":3,", "\"SaveVersion\":3,\"MetaSoul\":0,"),
                ["duplicate root key"] = Replace(json, "\"SaveVersion\":3,", "\"SaveVersion\":3,\"SaveVersion\":3,"),
                ["missing clear field"] = Replace(json, "{\"ClassId\":\"BEA\",\"DifficultyId\":\"DIFF.NORMAL\",\"VictoryCount\":1}", "{\"ClassId\":\"BEA\",\"DifficultyId\":\"DIFF.NORMAL\"}"),
                ["unknown receipt field"] = Replace(json, "{\"RunId\":\"RUN-045B-03\",", "{\"Snapshot\":null,\"RunId\":\"RUN-045B-03\","),
                ["wrong type: count as string"] = Replace(json, "\"DefeatCount\":1", "\"DefeatCount\":\"1\""),
                ["wrong type: list as object"] = Replace(json, "\"AchievementIds\":[\"ACH_CLEAR_F1\",\"ACH_CLEAR_F5\"]", "\"AchievementIds\":{\"ACH_CLEAR_F1\":true}"),
                ["wrong type: outcome as number"] = Replace(json, "\"Outcome\":\"Forfeit\"", "\"Outcome\":3"),
                ["wrong type: null list"] = Replace(json, "\"UnlockedClassIds\":[\"NEC\",\"ELE\",\"BEA\",\"HOL\",\"NEU\"]", "\"UnlockedClassIds\":null"),
                ["null string in list"] = Replace(json, "\"UnlockedClassIds\":[\"NEC\"", "\"UnlockedClassIds\":[null,\"NEC\""),
                ["truncated"] = json.Substring(0, json.Length / 2),
                ["trailing garbage"] = json + "x",
                ["not an object"] = "[" + json + "]",
                ["empty"] = "",
                ["null text"] = null,
            };
            foreach (var c in cases)
                AssertJsonRejected(c.Value, c.Key);
        }

        [Test]
        public void C02_IntegerPrecisionAndRange_AreEnforced()
        {
            string json = OfficialProfileSave.ToJson(RichDto());
            foreach (var bad in new[] { "2147483648", "-1", "1.5", "1e0", "99999999999999999999" })
                AssertJsonRejected(Replace(json, "\"DefeatCount\":1", "\"DefeatCount\":" + bad), "DefeatCount " + bad);
            AssertJsonRejected(Replace(json, "{\"ClassId\":\"BEA\",\"DifficultyId\":\"DIFF.NORMAL\",\"VictoryCount\":1}",
                "{\"ClassId\":\"BEA\",\"DifficultyId\":\"DIFF.NORMAL\",\"VictoryCount\":0}"), "clear VictoryCount 0");
        }

        // ========== D. 클래스 해금·클리어·업적 무결성 (RD-13 C01~C03·D01~D02·§7, FIX-02) ==========

        [Test]
        public void D01_InvalidClassAndDifficultyIds_AreRejected()
        {
            var dto = Clone(RichDto()); dto.UnlockedClassIds.Add("XYZ"); AssertRejected(dto, "UnlockedClassIds");
            dto = Clone(RichDto()); dto.ClassClears[0].ClassId = "NEU"; AssertRejected(dto, "ClassClears[0].ClassId");
            dto = Clone(RichDto()); dto.ClassClears[0].ClassId = "XYZ"; AssertRejected(dto, "ClassClears[0].ClassId");
            dto = Clone(RichDto()); dto.ClassClears[0].DifficultyId = "DIFF.HARD"; AssertRejected(dto, "ClassClears[0].DifficultyId");
            dto = Clone(RichDto()); dto.ClassClears[0].DifficultyId = null; AssertRejected(dto, "ClassClears[0].DifficultyId");
        }

        [Test]
        public void D02_DuplicateClearKeysUnlocksAndAchievements_AreRejected()
        {
            var dto = Clone(RichDto());
            dto.ClassClears.Add(new OfficialProfileSaveDTO.ClassClear { ClassId = "NEC", DifficultyId = RunDifficulty.NormalId, VictoryCount = 1 });
            AssertRejected(dto, "duplicate");
            dto = Clone(RichDto()); dto.UnlockedClassIds.Add("ELE"); AssertRejected(dto, "duplicate");
            dto = Clone(RichDto()); dto.AchievementIds.Add(F1); AssertRejected(dto, "duplicate");
        }

        [Test]
        public void D03_UnlockOrderContradictions_AreRejected()
        {
            // NEC 승리만 있는 정상 상태: NEC, ELE 개방
            var p = PlayerProfile.New();
            Settle(p, Win(p, "NEC", "RUN-045B-D03"));
            var basis = OfficialProfileSave.Capture(p.State);
            Assert.IsTrue(OfficialProfileSave.Validate(basis, out var ok), string.Join(" | ", ok));

            var dto = Clone(basis); dto.UnlockedClassIds.Remove("NEC"); AssertRejected(dto, "NEC");
            dto = Clone(basis); dto.UnlockedClassIds.Add("BEA"); AssertRejected(dto, "UnlockedClassIds"); // ELE 클리어 없이 BEA
            dto = Clone(basis); dto.UnlockedClassIds.Remove("ELE"); AssertRejected(dto, "UnlockedClassIds"); // NEC 클리어 뒤 ELE 미개방
            dto = Clone(basis); // 잠긴 클래스의 클리어
            dto.ClassClears.Add(new OfficialProfileSaveDTO.ClassClear { ClassId = "BEA", DifficultyId = RunDifficulty.NormalId, VictoryCount = 1 });
            dto.VictoryCount = 2;
            AssertRejected(dto, "BEA");
        }

        [Test]
        public void D04_NeuConditionContradictions_AreRejected()
        {
            var dto = Clone(RichDto());
            dto.UnlockedClassIds.Remove("NEU");
            ReceiptOf(dto, "RUN-045B-06").NewUnlockIds.Remove("NEU");
            AssertRejected(dto, "NEU"); // 4클래스 클리어가 모두 있는데 NEU 없음

            var p = PlayerProfile.New();
            Settle(p, Win(p, "NEC", "RUN-045B-D04"));
            dto = OfficialProfileSave.Capture(p.State);
            dto.UnlockedClassIds.Add("NEU");
            ReceiptOf(dto, "RUN-045B-D04").NewUnlockIds.Add("NEU");
            AssertRejected(dto, "NEU"); // 클리어가 모자란데 NEU 달성
        }

        [Test]
        public void D05_InvalidAchievements_AreRejected()
        {
            var dto = Clone(RichDto()); dto.AchievementIds.Add("ACH_SACRIFICE_50"); AssertRejected(dto, "AchievementIds"); // 보류 10종
            dto = Clone(RichDto()); dto.AchievementIds.Add("ACH_UNKNOWN"); AssertRejected(dto, "AchievementIds");

            var p = PlayerProfile.New();
            var quit = Start(p, "NEC", "RUN-045B-D05");
            RunLifecycle.Forfeit(quit);
            Settle(p, quit);
            dto = OfficialProfileSave.Capture(p.State);
            dto.AchievementIds.Add(F5);
            dto.Receipts[0].NewAchievementIds.Add(F5);
            AssertRejected(dto, F5); // 승리 없이 최종 클리어 업적

            dto = Clone(RichDto());
            dto.AchievementIds.Remove(F5);
            foreach (var r in dto.Receipts) r.NewAchievementIds.Remove(F5);
            AssertRejected(dto, F5); // 승리가 있는데 최종 클리어 업적 없음
        }

        // ========== E. 정산 영수증 무결성 (RD-13 S02, Issue 완료 조건 "영수증 식별자 중복 금지", FIX-03) ==========

        [Test]
        public void E01_DuplicateRunIdsAndSettlementKeys_AreRejected()
        {
            var dto = Clone(RichDto());
            var copy = Clone(dto).Receipts.Single(r => r.RunId == "RUN-045B-03");
            dto.Receipts.Add(copy); dto.ForfeitCount++;
            AssertRejected(dto, "duplicate"); // 같은 키

            dto = Clone(RichDto());
            var other = Clone(dto).Receipts.Single(r => r.RunId == "RUN-045B-03");
            other.EndNodeId = "F1-N2";
            dto.Receipts.Add(other); dto.ForfeitCount++;
            AssertRejected(dto, "duplicate"); // 같은 런 ID, 다른 종료
        }

        [Test]
        public void E02_InvalidOutcomeAndEndNode_AreRejected()
        {
            var dto = Clone(RichDto()); ReceiptOf(dto, "RUN-045B-03").Outcome = RunOutcome.InProgress; dto.ForfeitCount--; AssertRejected(dto, "Outcome");
            dto = Clone(RichDto()); ReceiptOf(dto, "RUN-045B-03").Outcome = (RunOutcome)99; dto.ForfeitCount--; AssertRejected(dto, "Outcome");
            foreach (var node in new[] { "F6-N1", "F1-N10", "F0-N1", "F1-N0", "X", "", null, "F01-N1", " F1-N1" })
            {
                dto = Clone(RichDto()); ReceiptOf(dto, "RUN-045B-03").EndNodeId = node; AssertRejected(dto, "EndNodeId");
            }
            dto = Clone(RichDto()); ReceiptOf(dto, "RUN-045B-01").EndNodeId = "F1-N3"; AssertRejected(dto, "EndNodeId"); // 승리는 최종 칸
            dto = Clone(RichDto()); ReceiptOf(dto, "RUN-045B-03").RunId = " "; AssertRejected(dto, "RunId");

            string json = OfficialProfileSave.ToJson(RichDto());
            AssertJsonRejected(Replace(json, "\"Outcome\":\"Forfeit\"", "\"Outcome\":\"Abandoned\""), "unknown outcome name");
            AssertJsonRejected(Replace(json, "\"Outcome\":\"Forfeit\"", "\"Outcome\":\"InProgress\""), "in-progress outcome");
        }

        [Test]
        public void E03_LastSettledRunIdMustReferenceAReceipt()
        {
            var dto = Clone(RichDto()); dto.LastSettledRunId = null; AssertRejected(dto, "LastSettledRunId");
            dto = Clone(RichDto()); dto.LastSettledRunId = "RUN-UNKNOWN"; AssertRejected(dto, "LastSettledRunId");
            dto = OfficialProfileSave.Capture(PlayerProfile.New().State); dto.LastSettledRunId = "RUN-045B-01"; AssertRejected(dto, "LastSettledRunId");
        }

        [Test]
        public void E04_ReceiptsMustExplainUnlocksAndAchievements()
        {
            var dto = Clone(RichDto()); ReceiptOf(dto, "RUN-045B-05").NewUnlockIds.Clear(); AssertRejected(dto, "HOL"); // 개방 근거 없음
            dto = Clone(RichDto()); ReceiptOf(dto, "RUN-045B-07").NewUnlockIds.Add("ELE"); AssertRejected(dto, "ELE"); // 같은 해금 두 번
            dto = Clone(RichDto()); ReceiptOf(dto, "RUN-045B-03").NewUnlockIds.Add("BEA"); ReceiptOf(dto, "RUN-045B-04").NewUnlockIds.Clear(); AssertRejected(dto, "Receipts"); // 포기 영수증의 해금
            dto = Clone(RichDto()); ReceiptOf(dto, "RUN-045B-01").NewUnlockIds.Insert(0, "NEC"); AssertRejected(dto, "NEC"); // NEC는 기본 개방
            dto = Clone(RichDto()); foreach (var r in dto.Receipts) r.NewAchievementIds.Remove(F1); AssertRejected(dto, F1); // 업적 근거 없음
            dto = Clone(RichDto()); ReceiptOf(dto, "RUN-045B-07").NewAchievementIds.Add(F5); AssertRejected(dto, F5); // 같은 업적 두 번
            dto = Clone(RichDto()); ReceiptOf(dto, "RUN-045B-03").NewAchievementIds.Add(F5); foreach (var r in dto.Receipts.Where(r => r.RunId != "RUN-045B-03")) r.NewAchievementIds.Remove(F5);
            AssertRejected(dto, F5); // 포기 영수증의 최종 클리어 업적
        }

        [Test]
        public void E05_VictoryReceipt_MustEndOnTheOfficialFinalNode_F5N9_Only()
        {
            // RD-13 §4·T13-09: 5층 최종 보스 정상 승리와 최종 노드 처리 완료가 공식 런 승리다 (IMP-045B FIX-01 CHECK-01).
            var basis = RichDto();
            foreach (var r in basis.Receipts.Where(x => x.Outcome == RunOutcome.Victory))
                Assert.AreEqual("F5-N9", r.EndNodeId, "real official victories end on F5-N9");
            Assert.IsTrue(OfficialProfileSave.Validate(basis, out var ok), string.Join(" | ", ok));

            foreach (var node in new[] { "F1-N9", "F2-N9", "F3-N9", "F4-N9" })
            {
                var dto = Clone(basis);
                ReceiptOf(dto, "RUN-045B-01").EndNodeId = node;
                AssertRejected(dto, "EndNodeId");
            }

            // 정상 패배·포기 영수증에는 승리 전용 종료 노드 조건을 적용하지 않는다.
            foreach (var node in new[] { "F1-N9", "F3-N9", "F4-N9", "F2-N4", "F5-N9" })
            {
                var dto = Clone(basis);
                ReceiptOf(dto, "RUN-045B-02").EndNodeId = node; // 패배
                ReceiptOf(dto, "RUN-045B-03").EndNodeId = node; // 포기
                Assert.IsTrue(OfficialProfileSave.Validate(dto, out var errors), node + ": " + string.Join(" | ", errors));
            }
        }

        [Test]
        public void D06_SettledVictory_RequiresFloorOneAchievement_WhereverItWasFirstGranted()
        {
            // RD-13 §7 PM-05·T13-27·T13-30: 정상 승리는 1층 정상 완료를 포함하므로 ACH_CLEAR_F1이 반드시 있다 (CHECK-02).
            var before = _rich.State;
            string snapshot = Describe(before);
            var dto = Clone(RichDto());
            dto.AchievementIds.Remove(F1);
            foreach (var r in dto.Receipts) r.NewAchievementIds.Remove(F1);
            AssertRejected(dto, F1); // 영수증·업적끼리는 일치해도 승리와 모순
            Assert.IsFalse(OfficialProfileSave.TryRestore(dto, out var none, out _));
            Assert.IsNull(none, "no new profile and no auto-granted achievement");
            Assert.IsFalse(dto.AchievementIds.Contains(F1), "input is not corrected");
            Assert.AreSame(before, _rich.State);
            Assert.AreEqual(snapshot, Describe(_rich.State));

            // 정상: 승리와 1층·최종 업적이 같은 영수증에서 확정된 프로필
            var rich = OfficialProfileSave.Restore(OfficialProfileSave.FromJson(OfficialProfileSave.ToJson(RichDto())));
            Assert.IsTrue(rich.HasAchievement(F1) && rich.HasAchievement(F5));

            // 정상: 승리 전에 1층 정상 완료 후 패배로 F1을 먼저 얻은 프로필 (승리 영수증에는 F5만)
            var early = PlayerProfile.New();
            var lost = Start(early, "NEC", "RUN-045B-D06-DEF");
            CompleteNodes(lost, RunMap.NodesPerFloor);
            lost.RecordEmptyDeckDefeat("SHOP:F2-N1:REMOVE");
            CollectionAssert.AreEqual(new[] { F1 }, Settle(early, lost).NewAchievementIds.ToArray());
            CollectionAssert.AreEqual(new[] { F5 }, Settle(early, Win(early, "NEC", "RUN-045B-D06-WIN")).NewAchievementIds.ToArray());
            var earlyDto = OfficialProfileSave.Capture(early.State);
            var earlyRestored = OfficialProfileSave.Restore(OfficialProfileSave.FromJson(OfficialProfileSave.ToJson(earlyDto)));
            Assert.AreEqual(Describe(early.State), Describe(earlyRestored));

            // 정상: 승리 없이 1층 정상 완료 후 포기로 얻은 F1
            var quitter = PlayerProfile.New();
            var quit = Start(quitter, "NEC", "RUN-045B-D06-QUIT");
            CompleteNodes(quit, RunMap.NodesPerFloor + 2);
            RunLifecycle.Forfeit(quit);
            CollectionAssert.AreEqual(new[] { F1 }, Settle(quitter, quit).NewAchievementIds.ToArray());
            var quitRestored = OfficialProfileSave.Restore(OfficialProfileSave.FromJson(OfficialProfileSave.ToJson(OfficialProfileSave.Capture(quitter.State))));
            Assert.AreEqual(Describe(quitter.State), Describe(quitRestored));
            Assert.AreEqual(0, quitRestored.VictoryCount);
            Assert.IsFalse(quitRestored.HasAchievement(F5));
        }

        // ========== F. 종료 유형별 통계 (RD-13 §7 U13-5, FIX-04) ==========

        [Test]
        public void F01_PerOutcomeCounts_MustEachMatchTheirReceipts_EvenWhenTheTotalMatches()
        {
            var dto = Clone(RichDto()); dto.DefeatCount = 2; dto.ForfeitCount = 0; // 합계 7 그대로, 유형별 불일치
            AssertRejected(dto, "DefeatCount");
            dto = Clone(RichDto()); dto.VictoryCount = 4; dto.DefeatCount = 2; AssertRejected(dto, "VictoryCount");
            dto = Clone(RichDto()); dto.ForfeitCount = 2; AssertRejected(dto, "ForfeitCount");
            dto = Clone(RichDto()); dto.ClassClears.Single(c => c.ClassId == "NEC").VictoryCount = 1; AssertRejected(dto, "VictoryCount"); // 클리어 합계 불일치
            dto = Clone(RichDto()); dto.DefeatCount = -1; AssertRejected(dto, "DefeatCount");
            dto = Clone(RichDto()); dto.VictoryCount = -5; AssertRejected(dto, "VictoryCount");
        }

        [Test]
        public void F02_ClearSumOverflow_IsRejectedWithoutThrowing()
        {
            var dto = Clone(RichDto());
            foreach (var c in dto.ClassClears) c.VictoryCount = int.MaxValue;
            Assert.DoesNotThrow(() => OfficialProfileSave.Validate(dto, out _));
            AssertRejected(dto, "VictoryCount");
            Assert.DoesNotThrow(() => OfficialProfileSave.TryRestore(dto, out _, out _));
        }

        // ========== G. 원자성과 책임 경계 (RD-19 §3·§9, FIX-05·FIX-06) ==========

        [Test]
        public void G01_FailedRestore_ChangesNothing_AndNeverFallsBackToANewProfile()
        {
            var before = _rich.State;
            string snapshot = Describe(before);
            var dto = Clone(RichDto());
            dto.ForfeitCount = 2;
            string dtoJsonBefore = string.Join("|", dto.Receipts.Select(r => r.RunId)) + dto.ForfeitCount;

            Assert.IsFalse(OfficialProfileSave.TryRestore(dto, out var state, out var errors));
            Assert.IsNull(state, "no new or partial profile on failure");
            Assert.IsNotEmpty(errors);
            Assert.Throws<OfficialProfileSaveFormatException>(() => OfficialProfileSave.Restore(dto));
            Assert.AreSame(before, _rich.State);
            Assert.AreEqual(snapshot, Describe(_rich.State));
            Assert.AreEqual(dtoJsonBefore, string.Join("|", dto.Receipts.Select(r => r.RunId)) + dto.ForfeitCount, "input is not corrected in place");

            Assert.IsFalse(OfficialProfileSave.TryRestore(null, out state, out errors));
            Assert.IsNull(state);
            Assert.IsFalse(OfficialProfileSave.TryFromJson("{}", out var none, out _));
            Assert.IsNull(none);
        }

        [Test]
        public void G02_Restore_RunsNoSettlement_NoCommit_AndNoReapplication()
        {
            int commits = 0;
            var profile = PlayerProfile.New(candidate => { commits++; return true; });
            var ledger = new RunSettlementLedger();
            var run = Win(profile, "NEC", "RUN-045B-G02");
            RunEndFlow.TryConfirmEnd(run, run.RunId, out var end);
            RunSettlementFlow.TryBegin(ledger, run, run.RunId, out var target);
            Assert.AreEqual(RunSettlementStatus.Settled, RunSettlementFlow.TryComplete(ledger, profile, end.SettlementKey, out _));
            Assert.AreEqual(1, commits);

            var restored = OfficialProfileSave.Restore(Clone(OfficialProfileSave.Capture(profile.State)));
            Assert.AreEqual(1, commits, "restore never goes through the profile commit boundary");
            Assert.IsFalse(ledger.HasPendingSettlement);
            Assert.IsTrue(ledger.IsRunSettled(run.RunId));
            Assert.AreEqual(1, restored.VictoryCount, "no re-applied victory");
            Assert.AreEqual(1, restored.SettledRunCount);
            Assert.IsNull(restored.Apply(target, out _), "the same run is never applied twice after restore");
            Assert.IsTrue(restored.TryGetApplied(end.SettlementKey, out var applied));
            CollectionAssert.AreEqual(new[] { "ELE" }, applied.NewUnlockIds.ToArray());
        }
    }
}
