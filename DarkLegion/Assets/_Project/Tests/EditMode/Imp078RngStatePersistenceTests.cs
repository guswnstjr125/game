using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-078 (#214) RNG 상태 직렬화·복원 (`RD-19` §4·§6 SAVE-P1·§9 SAVE-P3·§10·§11, `RD-01` §7 RD01-D01~D05, `RD-10` S01·B01).
    /// 기존 <see cref="BattleRandom"/>·<see cref="RngStreams"/>·<see cref="Seeds"/> 알고리즘은 그대로 두고,
    /// 그 위의 직렬화 형식(버전 1)·검증·원자적 복원만 검증한다.
    /// </summary>
    [Category("IMP_078")]
    public class Imp078RngStatePersistenceTests
    {
        private static readonly RngStreamKind[] AllKinds =
        {
            RngStreamKind.Battle, RngStreamKind.Reward, RngStreamKind.Map,
            RngStreamKind.Event, RngStreamKind.Shop, RngStreamKind.NodeBuff
        };

        private static RngStreamKey KeyOf(RngStreamKind kind, int salt = 0) => new RngStreamKey(kind, 2, 3, salt);

        private static uint[] Draw(BattleRandom r, int n)
        {
            var values = new uint[n];
            for (int i = 0; i < n; i++) values[i] = r.NextUInt();
            return values;
        }

        private static RngStreams Restore(RngStreams source)
        {
            string json = source.CaptureSnapshot().ToJson();
            return RngStreams.FromSnapshot(RngStateSnapshot.FromJson(json));
        }

        // =====================================================================
        // 1. 6개 스트림 각각의 정상 직렬화·복원 (C-01·C-02, T08)
        // =====================================================================

        [Test]
        public void Test01_EachOfSixStreams_SerializeRestore_ReproducesSequenceAndState()
        {
            Assert.AreEqual(6, Enum.GetValues(typeof(RngStreamKind)).Length, "공식 스트림 6종");
            int consumed = 3;
            foreach (var kind in AllKinds)
            {
                var streams = new RngStreams(90210L);
                var key = KeyOf(kind);
                var live = streams.Get(key);
                Draw(live, consumed);
                consumed += 4;

                var snapshot = streams.CaptureSnapshot();
                Assert.AreEqual(RngStateSnapshot.CurrentVersion, snapshot.Version);
                Assert.AreEqual(90210L, snapshot.RunSeed);
                Assert.AreEqual(1, snapshot.Streams.Count, kind.ToString());
                Assert.AreEqual(key, snapshot.Streams[0].Key);
                Assert.AreEqual(live.CaptureState(), snapshot.Streams[0].State, "Seed·S0~S3·ConsumedCount 전체 저장");

                var restored = Restore(streams);
                Assert.AreEqual(90210L, restored.RunSeed);
                Assert.IsTrue(restored.TryCaptureState(key, out var state));
                Assert.AreEqual(live.CaptureState(), state, kind + " 상태 동일");
                CollectionAssert.AreEqual(Draw(live, 64), Draw(restored.Get(key), 64), kind + " 복원 뒤 같은 난수열");
                Assert.AreEqual(live.ConsumedCount, restored.ConsumedCountOf(key));
            }
        }

        // =====================================================================
        // 2·3. 복원 전후 동일 난수열, 여러 스트림 동시 사용 독립성 (C-02·C-03, T05)
        // =====================================================================

        [Test]
        public void Test02_MultipleStreams_RestoreKeepsEachSequence_AndStreamsStayIndependent()
        {
            var streams = new RngStreams(-4242L);
            var keys = AllKinds.Select(k => KeyOf(k)).Concat(new[] { RngStreamKey.ForShop(2, 3, 1), RngStreamKey.ForEvent(4, 1, 7) }).ToList();
            for (int round = 0; round < 5; round++)
                for (int i = 0; i < keys.Count; i++)
                    Draw(streams.Get(keys[i]), (i + round) % 4);

            var restoredA = Restore(streams);
            var restoredB = Restore(streams);

            // A는 정순, B는 역순으로 뽑아도 스트림별 수열은 같다 (다른 용도 소비가 영향을 주지 않음)
            var seqA = keys.ToDictionary(k => k, k => Draw(restoredA.Get(k), 20));
            var seqB = new Dictionary<RngStreamKey, uint[]>();
            for (int i = keys.Count - 1; i >= 0; i--) seqB[keys[i]] = Draw(restoredB.Get(keys[i]), 20);
            foreach (var k in keys)
            {
                CollectionAssert.AreEqual(seqA[k], seqB[k], k + " 독립");
                CollectionAssert.AreEqual(Draw(streams.Get(k), 20), seqA[k], k + " 원본과 같은 다음 난수열");
            }

            // Battle을 대량 소비해도 Reward 복원 수열은 바뀌지 않는다 (RD01-D04)
            var restoredC = Restore(streams);
            var restoredD = Restore(streams);
            Draw(restoredC.Get(KeyOf(RngStreamKind.Battle)), 500);
            CollectionAssert.AreEqual(Draw(restoredD.Get(KeyOf(RngStreamKind.Reward)), 30), Draw(restoredC.Get(KeyOf(RngStreamKind.Reward)), 30));
        }

        // =====================================================================
        // 4. 미사용 스트림 유지 (C-02)
        // =====================================================================

        [Test]
        public void Test03_UnusedStreams_NotSerializedNotMaterialized_FreshDerivationAfterRestore()
        {
            var streams = new RngStreams(31337L);
            var used = KeyOf(RngStreamKind.Map);
            Draw(streams.Get(used), 9);
            // 조회만 한 키는 생성되지 않는다
            Assert.AreEqual(0L, streams.ConsumedCountOf(KeyOf(RngStreamKind.Event)));
            Assert.IsFalse(streams.HasStream(KeyOf(RngStreamKind.Event)));

            var snapshot = streams.CaptureSnapshot();
            Assert.AreEqual(1, snapshot.Streams.Count, "생성된 스트림만 저장");
            var restored = RngStreams.FromSnapshot(RngStateSnapshot.FromJson(snapshot.ToJson()));
            foreach (var kind in AllKinds.Where(k => k != RngStreamKind.Map))
            {
                var key = KeyOf(kind);
                Assert.IsFalse(restored.HasStream(key), kind + " 미사용 스트림은 복원으로 생기지 않음");
                CollectionAssert.AreEqual(Draw(new RngStreams(31337L).CreateDetached(key), 16), Draw(restored.Get(key), 16),
                    kind + " 미사용 스트림은 처음 접근 때 원래 파생 시드로 시작");
            }
        }

        // =====================================================================
        // 5. 동일 상태의 결정적 직렬화 (C-01, RD01-D05)
        // =====================================================================

        [Test]
        public void Test04_DeterministicSerialization_SameStateSameText_IndependentOfCreationOrder_PinnedFormat()
        {
            var a = new RngStreams(555L);
            var b = new RngStreams(555L);
            var keys = new[] { RngStreamKey.ForNodeBuff(5, 2, 1), RngStreamKey.ForBattle(1, 0), RngStreamKey.ForShop(3, 5, 2), RngStreamKey.ForMap() };
            foreach (var k in keys) Draw(a.Get(k), 3);
            foreach (var k in keys.Reverse()) Draw(b.Get(k), 3);

            string jsonA = a.CaptureSnapshot().ToJson();
            Assert.AreEqual(jsonA, a.CaptureSnapshot().ToJson(), "같은 상태 → 같은 문자열");
            Assert.AreEqual(jsonA, b.CaptureSnapshot().ToJson(), "생성 순서와 무관 (키 정렬)");
            Assert.AreEqual(jsonA, RngStateSnapshot.FromJson(jsonA).ToJson(), "왕복 후 같은 문자열");
            CollectionAssert.AreEqual(keys.OrderBy(k => k).ToArray(), a.CaptureSnapshot().Streams.Select(s => s.Key).ToArray(),
                "Kind → Floor → StageIndex → Salt 순서");

            // 형식 고정 (버전 1)
            var single = new RngStreams(7L);
            var key = RngStreamKey.ForBattle(1, 2);
            Draw(single.Get(key), 3);
            single.TryCaptureState(key, out var st);
            string expected = "{\"RngStateVersion\":1,\"RunSeed\":7,\"Streams\":[{\"Kind\":\"Battle\",\"Floor\":1,\"StageIndex\":2,\"Salt\":0,"
                + $"\"Seed\":{st.Seed.ToString(CultureInfo.InvariantCulture)},\"S0\":{st.S0},\"S1\":{st.S1},\"S2\":{st.S2},\"S3\":{st.S3},\"ConsumedCount\":3}}]}}";
            Assert.AreEqual(expected, single.CaptureSnapshot().ToJson());
            Assert.AreEqual("{\"RngStateVersion\":1,\"RunSeed\":-9,\"Streams\":[]}", new RngStreams(-9L).CaptureSnapshot().ToJson());
        }

        // =====================================================================
        // 6. 조회·캡처·직렬화·복원 중 난수 소비 0 (C-03, T05)
        // =====================================================================

        [Test]
        public void Test05_QueryCaptureSerializeRestore_ConsumeZeroRandom_AndMaterializeNothing()
        {
            var streams = new RngStreams(808L);
            foreach (var kind in AllKinds) Draw(streams.Get(KeyOf(kind)), 5 + (int)kind);
            long total = streams.TotalConsumedCount;
            var before = streams.CaptureActiveStates();

            var snapshot = streams.CaptureSnapshot();
            string json = snapshot.ToJson();
            snapshot.ToJson();
            var parsed = RngStateSnapshot.FromJson(json);
            Assert.IsTrue(RngStateSnapshot.TryFromJson(json, out _, out _));
            streams.HasStream(KeyOf(RngStreamKind.Event, salt: 99));
            streams.SeedFor(KeyOf(RngStreamKind.Shop, salt: 5));

            Assert.AreEqual(total, streams.TotalConsumedCount, "원본 소비 0");
            CollectionAssert.AreEqual(before, streams.CaptureActiveStates(), "원본 상태·생성 목록 불변");

            var restored = RngStreams.FromSnapshot(parsed);
            Assert.AreEqual(total, restored.TotalConsumedCount, "복원 자체 소비 0 (소비 위치 그대로)");
            CollectionAssert.AreEqual(before, restored.CaptureActiveStates());

            Assert.IsTrue(restored.TryRestoreSnapshot(parsed, out _), "같은 상태 재복원");
            Assert.AreEqual(total, restored.TotalConsumedCount);
            CollectionAssert.AreEqual(before, restored.CaptureActiveStates());
        }

        // =====================================================================
        // 7. 정수 경계 및 정밀도 보존 (C-03)
        // =====================================================================

        [Test]
        public void Test06_IntegerBoundaries_ExactRoundTrip_NoPrecisionLoss()
        {
            foreach (long runSeed in new[] { long.MinValue, long.MaxValue, -1L, 0L, 9007199254740993L })
            {
                var streams = new RngStreams(runSeed);
                var maxKey = new RngStreamKey(RngStreamKind.NodeBuff, int.MaxValue, int.MaxValue, int.MaxValue);
                var maxState = new RngStreamState(streams.SeedFor(maxKey), uint.MaxValue, uint.MaxValue, uint.MaxValue, uint.MaxValue, long.MaxValue - 100);
                streams.RestoreStream(maxKey, maxState);
                var oneKey = KeyOf(RngStreamKind.Event);
                var oneState = new RngStreamState(streams.SeedFor(oneKey), 0, 0, 0, 1, 2);
                streams.RestoreStream(oneKey, oneState);

                string json = streams.CaptureSnapshot().ToJson();
                StringAssert.Contains("\"RunSeed\":" + runSeed.ToString(CultureInfo.InvariantCulture) + ",", json, "long 그대로 기록");
                StringAssert.Contains("\"S0\":4294967295", json);
                StringAssert.Contains("\"ConsumedCount\":" + (long.MaxValue - 100).ToString(CultureInfo.InvariantCulture), json);

                var restored = RngStreams.FromSnapshot(RngStateSnapshot.FromJson(json));
                Assert.AreEqual(runSeed, restored.RunSeed, "RunSeed 정밀도");
                Assert.IsTrue(restored.TryCaptureState(maxKey, out var s1));
                Assert.AreEqual(maxState, s1, "uint·long 최대값 정밀도");
                Assert.IsTrue(restored.TryCaptureState(oneKey, out var s2));
                Assert.AreEqual(oneState, s2);
                Assert.AreEqual(json, restored.CaptureSnapshot().ToJson());
            }
        }

        // =====================================================================
        // 8·9·10. 잘못된 버전·상태·중복 키·잘못된 Seed 거부 (C-04, SAVE-P3)
        // =====================================================================

        private static string ValidJson(out RngStreamState battle, out RngStreamState shop)
        {
            var streams = new RngStreams(1234L);
            Draw(streams.Get(RngStreamKey.ForBattle(1, 1)), 4);
            Draw(streams.Get(RngStreamKey.ForShop(1, 1)), 2);
            streams.TryCaptureState(RngStreamKey.ForBattle(1, 1), out battle);
            streams.TryCaptureState(RngStreamKey.ForShop(1, 1), out shop);
            return streams.CaptureSnapshot().ToJson();
        }

        private static string Stream(string kind, int floor, int stage, int salt, string seed, string s0, string s1, string s2, string s3, string consumed) =>
            $"{{\"Kind\":\"{kind}\",\"Floor\":{floor},\"StageIndex\":{stage},\"Salt\":{salt},\"Seed\":{seed},\"S0\":{s0},\"S1\":{s1},\"S2\":{s2},\"S3\":{s3},\"ConsumedCount\":{consumed}}}";

        private static string Doc(string version, string runSeed, params string[] streams) =>
            $"{{\"RngStateVersion\":{version},\"RunSeed\":{runSeed},\"Streams\":[{string.Join(",", streams)}]}}";

        private static void AssertRejected(string json, string because)
        {
            Assert.IsFalse(RngStateSnapshot.TryFromJson(json, out var snapshot, out string error), because);
            Assert.IsNull(snapshot, because + " (부분 객체 노출 없음)");
            Assert.IsFalse(string.IsNullOrEmpty(error), because + " (오류 사유)");
            Assert.Throws<RngStateFormatException>(() => RngStateSnapshot.FromJson(json), because);
        }

        [Test]
        public void Test07_InvalidVersionFormatFieldsAndRanges_Rejected()
        {
            string valid = ValidJson(out var b, out var sh);
            Assert.IsTrue(RngStateSnapshot.TryFromJson(valid, out _, out _));
            string seed = b.Seed.ToString(CultureInfo.InvariantCulture);
            string ok(string kind = "Battle", int floor = 1, int stage = 1, int salt = 0, string sd = null, string s0 = null, string s3 = null, string consumed = null) =>
                Stream(kind, floor, stage, salt, sd ?? seed, s0 ?? b.S0.ToString(), b.S1.ToString(), b.S2.ToString(), s3 ?? b.S3.ToString(), consumed ?? "4");

            // 버전
            AssertRejected(Doc("2", "1234", ok()), "미지원 버전 2");
            AssertRejected(Doc("0", "1234", ok()), "미지원 버전 0");
            AssertRejected(Doc("\"1\"", "1234", ok()), "버전 문자열");
            AssertRejected(Doc("1.0", "1234", ok()), "버전 실수");
            AssertRejected(valid.Replace("\"RngStateVersion\":1,", ""), "버전 누락");

            // 루트 필드
            AssertRejected(valid.Replace("\"RunSeed\":1234,", ""), "RunSeed 누락");
            AssertRejected(Doc("1", "\"1234\"", ok()), "RunSeed 문자열");
            AssertRejected(Doc("1", "1234.5", ok()), "RunSeed 실수");
            AssertRejected(Doc("1", "9223372036854775808", ok()), "RunSeed long 범위 밖");
            AssertRejected("{\"RngStateVersion\":1,\"RunSeed\":1234,\"Streams\":{}}", "Streams 배열 아님");
            AssertRejected("{\"RngStateVersion\":1,\"RunSeed\":1234}", "Streams 누락");
            AssertRejected(valid.Insert(valid.Length - 1, ",\"Extra\":1"), "알 수 없는 루트 필드");
            AssertRejected("[]", "루트 객체 아님");

            // 스트림 필드
            AssertRejected(Doc("1", "1234", ok().Replace(",\"Salt\":0", "")), "Salt 누락");
            AssertRejected(Doc("1", "1234", ok().Replace("\"ConsumedCount\":4", "\"ConsumedCount\":4,\"Note\":\"x\"")), "알 수 없는 스트림 필드");
            AssertRejected(Doc("1", "1234", "1"), "스트림 객체 아님");
            AssertRejected(Doc("1", "1234", ok(kind: "Bogus")), "잘못된 스트림 종류");
            AssertRejected(Doc("1", "1234", ok(kind: "0")), "숫자 문자열 종류");
            AssertRejected(Doc("1", "1234", ok(kind: "battle")), "대소문자 다른 종류");
            AssertRejected(Doc("1", "1234", ok().Replace("\"Kind\":\"Battle\"", "\"Kind\":0")), "종류 숫자");
            AssertRejected(Doc("1", "1234", ok(floor: -1)), "음수 Floor");
            AssertRejected(Doc("1", "1234", ok().Replace("\"StageIndex\":1", "\"StageIndex\":2147483648")), "StageIndex int 범위 밖");
            AssertRejected(Doc("1", "1234", ok(sd: "2147483648")), "Seed int 범위 밖");
            AssertRejected(Doc("1", "1234", ok(s0: "-1")), "S0 음수");
            AssertRejected(Doc("1", "1234", ok(s3: "4294967296")), "S3 uint 범위 밖");
            AssertRejected(Doc("1", "1234", ok(s0: "1.5")), "S0 실수");
            AssertRejected(Doc("1", "1234", Stream("Battle", 1, 1, 0, seed, "0", "0", "0", "0", "4")), "S0~S3 전체 0");
            AssertRejected(Doc("1", "1234", ok(consumed: "-1")), "음수 ConsumedCount");
            AssertRejected(Doc("1", "1234", ok(consumed: "0")), "ConsumedCount 0인데 초기 상태가 아님");

            // 손상
            AssertRejected(valid.Substring(0, valid.Length - 3), "잘린 데이터");
            AssertRejected(valid + "x", "끝 뒤 문자");
            AssertRejected("", "빈 문자열");
            AssertRejected(null, "null");
            AssertRejected(valid.Replace("\"Streams\"", "\"Streams\":[],\"Streams\""), "중복 루트 키");
        }

        [Test]
        public void Test08_DuplicateStreamKeys_UnsortedOrder_Rejected()
        {
            string valid = ValidJson(out var b, out var sh);
            string battle = Stream("Battle", 1, 1, 0, b.Seed.ToString(), b.S0.ToString(), b.S1.ToString(), b.S2.ToString(), b.S3.ToString(), "4");
            string shop = Stream("Shop", 1, 1, 0, sh.Seed.ToString(), sh.S0.ToString(), sh.S1.ToString(), sh.S2.ToString(), sh.S3.ToString(), "2");
            Assert.AreEqual(Doc("1", "1234", battle, shop), valid);
            AssertRejected(Doc("1", "1234", battle, battle), "중복 스트림 키");
            AssertRejected(Doc("1", "1234", battle, shop, battle), "떨어진 중복 키");
            AssertRejected(Doc("1", "1234", shop, battle), "결정적 정렬 위반");

            // 메모리 생성 경로도 같은 검증 (중복 키)
            var st = new RngStreams(1234L).CreateDetached(RngStreamKey.ForBattle(1, 1)).CaptureState();
            var pair = new KeyValuePair<RngStreamKey, RngStreamState>(RngStreamKey.ForBattle(1, 1), st);
            Assert.IsFalse(RngStateSnapshot.TryCreate(1234L, new[] { pair, pair }, out var snap, out string err));
            Assert.IsNull(snap);
            StringAssert.Contains("duplicate", err);
            Assert.IsTrue(RngStateSnapshot.TryCreate(1234L, new[] { pair }, out var okSnap, out _));
            Assert.AreEqual(1, okSnap.Streams.Count);
        }

        [Test]
        public void Test09_StreamSeedMismatch_AndRunSeedMismatch_Rejected()
        {
            string valid = ValidJson(out var b, out _);
            string seed = b.Seed.ToString(CultureInfo.InvariantCulture);
            string wrong = unchecked(b.Seed + 1).ToString(CultureInfo.InvariantCulture);
            AssertRejected(valid.Replace("\"Seed\":" + seed + ",", "\"Seed\":" + wrong + ","), "파생 Seed 불일치");
            AssertRejected(valid.Replace("\"RunSeed\":1234,", "\"RunSeed\":1235,"), "다른 RunSeed (모든 스트림 Seed 불일치)");
            AssertRejected(valid.Replace("\"Floor\":1,\"StageIndex\":1,\"Salt\":0,\"Seed\":" + seed, "\"Floor\":1,\"StageIndex\":2,\"Salt\":0,\"Seed\":" + seed),
                "키가 바뀌면 파생 Seed 불일치");

            var good = new RngStreams(1234L).CaptureSnapshot();
            var other = new RngStreams(1235L);
            Assert.IsFalse(other.TryRestoreSnapshot(good, out string err), "다른 RunSeed 런으로 복원 거부");
            StringAssert.Contains("RunSeed", err);
            Assert.Throws<ArgumentNullException>(() => RngStreams.FromSnapshot(null));
        }

        // =====================================================================
        // 11. 복원 실패 시 부분 변경 없음 (C-04, SAVE-P3)
        // =====================================================================

        [Test]
        public void Test10_FailedRestore_LeavesExistingStreamsUntouched_SuccessReplacesAtomically()
        {
            var live = new RngStreams(4040L);
            foreach (var kind in AllKinds) Draw(live.Get(KeyOf(kind)), 7);
            string before = live.CaptureSnapshot().ToJson();
            long total = live.TotalConsumedCount;

            var foreign = new RngStreams(4041L);
            Draw(foreign.Get(KeyOf(RngStreamKind.Battle)), 2);
            Assert.IsFalse(live.TryRestoreSnapshot(foreign.CaptureSnapshot(), out _));
            Assert.IsFalse(live.TryRestoreSnapshot(null, out _));
            Assert.AreEqual(before, live.CaptureSnapshot().ToJson(), "실패 → 기존 상태 그대로");
            Assert.AreEqual(total, live.TotalConsumedCount);

            // 성공 복원은 전체 교체: 체크포인트에 없던 스트림(이후 생성분)은 제거되어 처음 접근 때 새로 파생된다
            var checkpoint = new RngStreams(4040L);
            Draw(checkpoint.Get(KeyOf(RngStreamKind.Map)), 3);
            var snap = checkpoint.CaptureSnapshot();
            Assert.IsTrue(live.TryRestoreSnapshot(snap, out _));
            Assert.AreEqual(snap.ToJson(), live.CaptureSnapshot().ToJson());
            Assert.IsFalse(live.HasStream(KeyOf(RngStreamKind.Battle)));

            // RunState 경로: RunSeed 불일치면 거부하고 기존 스트림 유지
            var run = NewRun("RUN-078-RS", 7801L);
            Draw(run.EnsureRngStreams().Get(KeyOf(RngStreamKind.Event)), 6);
            string runBefore = run.CaptureRngState().ToJson();
            Assert.IsFalse(run.TryRestoreRngState(new RngStreams(7802L).CaptureSnapshot(), out string err));
            StringAssert.Contains("RunSeed", err);
            Assert.IsFalse(run.TryRestoreRngState(null, out _));
            Assert.AreEqual(runBefore, run.CaptureRngState().ToJson());
        }

        // =====================================================================
        // 전투 진입 체크포인트·같은 입력 같은 결과 (RD-19 §5·§6·§11)
        // =====================================================================

        private static RunState NewRun(string runId, long seed, int floor = 1, int stageIndex = 0)
        {
            var meta = MetaSaveDTO.New();
            meta.UnlockedClasses.Add("ELE");
            meta.UnlockedClasses.Add("BEA");
            meta.UnlockedClasses.Add("HOL");
            var res = ClassSelectionFlow.TryStartNewRun(runId, seed, "NEC", RunStartProfile.FromMeta(meta));
            Assert.IsTrue(res.Started);
            res.Run.Floor = floor;
            res.Run.StageIndex = stageIndex;
            return res.Run;
        }

        [Test]
        public void Test11_BattleEntryCheckpoint_SameStateSameInputsSameResult_ViaRunState()
        {
            var run = NewRun("RUN-078-BE", 7811L, floor: 2, stageIndex: 1);
            var streams = run.EnsureRngStreams();
            Draw(streams.Get(RngStreamKey.ForEvent(1, 3)), 5);
            Draw(streams.Get(RngStreamKey.ForNodeBuff(1, 4)), 2);

            // 전투 진입 체크포인트: 진입 시점 난수 상태 (전투 중간 상태는 저장하지 않음)
            string entry = run.CaptureRngState().ToJson();
            long entryTotal = run.EnsureRngStreams().TotalConsumedCount;
            var battleKey = RngStreamKey.ForBattle(run.Floor, run.StageIndex);
            var firstAttempt = Draw(run.EnsureRngStreams().Get(battleKey), 40);
            var firstReward = Draw(run.EnsureRngStreams().Get(RngStreamKey.ForReward(run.Floor, run.StageIndex)), 5);

            // 같은 런(비상 중단 → 진입 체크포인트 재시작)
            Assert.IsTrue(run.TryRestoreRngState(RngStateSnapshot.FromJson(entry), out _));
            Assert.AreEqual(entryTotal, run.EnsureRngStreams().TotalConsumedCount, "복원 소비 0");
            CollectionAssert.AreEqual(firstAttempt, Draw(run.EnsureRngStreams().Get(battleKey), 40), "같은 진입 난수 상태에서 새 전투");
            CollectionAssert.AreEqual(firstReward, Draw(run.EnsureRngStreams().Get(RngStreamKey.ForReward(run.Floor, run.StageIndex)), 5));

            // 새 RunState(같은 RunSeed)에 복원해도 같다
            var reopened = NewRun("RUN-078-BE", 7811L, floor: 2, stageIndex: 1);
            Assert.IsTrue(reopened.TryRestoreRngState(RngStateSnapshot.FromJson(entry), out _));
            Assert.AreEqual(entry, reopened.CaptureRngState().ToJson());
            CollectionAssert.AreEqual(firstAttempt, Draw(reopened.EnsureRngStreams().Get(battleKey), 40));
        }

        // =====================================================================
        // 확정 후보 재추첨 방지 (C-03, IMP-078 범위: 기존 공식 상점 엔진)
        // =====================================================================

        [Test]
        public void Test12_ConfirmedShopCandidates_NotRerolled_ByCaptureOrRestore()
        {
            var cards = new RewardCardCatalog();
            for (int i = 1; i <= 6; i++) cards.Add(new RewardCardDefinition("RD15_C_G0" + i, "COM", RewardCardScope.CommonObtainable));
            var relics = RelicCatalog.CreateOfficial();
            var run = NewRun("RUN-078-SHOP", 7821L, floor: 2, stageIndex: 5);
            var shopKey = RngStreamKey.ForShop(2, 5, refreshCount: 0);

            Assert.IsTrue(OfficialShopFlow.TryEnterOrGetVisit(run, run.RunId, "F2-N6", cards, relics, out var visit, out _));
            var offers = visit.Offers.Select(o => o.DefinitionId + ":" + o.Price).ToArray();
            long shopConsumed = run.EnsureRngStreams().ConsumedCountOf(shopKey);
            Assert.Greater(shopConsumed, 0L);

            var snapshot = run.CaptureRngState();
            Assert.IsTrue(run.TryRestoreRngState(RngStateSnapshot.FromJson(snapshot.ToJson()), out _));
            Assert.AreEqual(shopConsumed, run.EnsureRngStreams().ConsumedCountOf(shopKey), "복원이 후보를 다시 뽑지 않음");

            Assert.IsTrue(OfficialShopFlow.TryEnterOrGetVisit(run, run.RunId, "F2-N6", cards, relics, out var again, out _));
            Assert.AreSame(visit, again, "공개 후보 유지");
            CollectionAssert.AreEqual(offers, again.Offers.Select(o => o.DefinitionId + ":" + o.Price).ToArray());
            Assert.AreEqual(shopConsumed, run.EnsureRngStreams().ConsumedCountOf(shopKey), "재조회 소비 0");
        }

        // =====================================================================
        // 12. 기존 RNG 알고리즘·시드 파생 회귀 (T05)
        // =====================================================================

        [Test]
        public void Test13_ExistingAlgorithmAndSeedDerivation_Unchanged_BySnapshotLayer()
        {
            var streams = new RngStreams(20261216L);
            var battle = RngStreamKey.ForBattle(3, 4);
            var reward = RngStreamKey.ForReward(3, 4);
            Draw(streams.Get(battle), 2);
            Draw(streams.Get(reward), 1);
            var snap = streams.CaptureSnapshot();
            Assert.AreEqual(Seeds.NodeSeed(20261216L, 3, 4), snap.Streams[0].State.Seed, "Battle 시드 = NodeSeed");
            Assert.AreEqual(Seeds.RewardSeed(Seeds.NodeSeed(20261216L, 3, 4)), snap.Streams[1].State.Seed, "Reward 시드 = RewardSeed");

            var reference = new BattleRandom(Seeds.NodeSeed(20261216L, 3, 4));
            Draw(reference, 2);
            Assert.AreEqual(reference.CaptureState(), snap.Streams[0].State, "xoshiro128** 상태 그대로");
            var restored = RngStreams.FromSnapshot(snap);
            CollectionAssert.AreEqual(Draw(reference, 32), Draw(restored.Get(battle), 32));
            Assert.AreEqual(reference.ConsumedCount, restored.ConsumedCountOf(battle));
        }
    }
}
