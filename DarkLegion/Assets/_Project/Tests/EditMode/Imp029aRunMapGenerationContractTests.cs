using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using NUnit.Framework;

namespace DarkLegion.Tests.EditMode
{
    /// <summary>
    /// IMP-029A (#176) 5층 45노드 맵 생성 계약.
    /// RD-11 §2.1 층별 구성(U11-1~3 A), §2.2 생성 계약, §3 M01(런 시작 시 5층 전체 1회 생성, 조회 재추첨 없음)·
    /// M02(독립 맵 용도 난수, 같은 RunSeed·맵 버전이면 같은 배치), RP-06 F78·F84·F85·F86·F114.
    /// 역사 테스트 T11-01·02·03·04·07·29는 참고 후보이며 분류는 CANDIDATE 그대로다.
    /// 노드 실행·완료·층 이동(IMP-029B)과 노드 콘텐츠(IMP-030A/030B/032A/032B)는 범위 밖이다.
    /// </summary>
    [Category("IMP-029A")]
    public class Imp029aRunMapGenerationContractTests
    {
        private static RunState NewRun(long seed, string runId = "RUN-MAP", string classId = "NEC") =>
            ClassSelectionFlow.TryStartNewRun(runId, seed, classId, RunStartProfile.FromMeta(MetaSaveDTO.New())).Run;

        private static int[] MidRests(RunMapLayout map) =>
            Enumerable.Range(1, RunMapLayout.FloorCount).Select(map.MidRestPosition).ToArray();

        // ---------------------------------------------------------------- G01 구조 및 개수

        [TestCase(1L)]
        [TestCase(2026L)]
        [TestCase(-77L)]
        public void G01_NewRunMap_Is5FloorsOf9_45Nodes_OfficialTotals(long seed)
        {
            var map = NewRun(seed).Map;
            Assert.IsNotNull(map, "새 런은 시작 시 전체 맵을 갖는다");
            Assert.AreEqual(45, map.Nodes.Count);
            CollectionAssert.AreEqual(
                Enumerable.Range(1, 5).SelectMany(f => Enumerable.Range(1, 9).Select(p => (f, p))).ToArray(),
                map.Nodes.Select(n => (n.Floor, n.Position)).ToArray(),
                "층 1→5, 층 안 1→9 순서의 단일 경로");

            var totals = map.Nodes.GroupBy(n => n.Kind).ToDictionary(g => g.Key, g => g.Count());
            Assert.AreEqual(15, totals[NodeKind.Battle]);
            Assert.AreEqual(5, totals[NodeKind.Elite]);
            Assert.AreEqual(5, totals[NodeKind.Boss]);
            Assert.AreEqual(10, totals[NodeKind.Rest]);
            Assert.AreEqual(6, totals[NodeKind.Event]);
            Assert.AreEqual(4, totals[NodeKind.Shop]);
            Assert.AreEqual(6, totals.Count, "공식 6종 외 유형(성소·보물 등) 없음");
        }

        [Test]
        public void G01_EveryFloor_FollowsRd11FixedSlotsAndCounts()
        {
            for (long seed = 0; seed < 200; seed++)
            {
                var map = NewRun(seed).Map;
                for (int floor = 1; floor <= 5; floor++)
                {
                    var kinds = Enumerable.Range(1, 9).Select(p => map.KindAt(floor, p)).ToArray();
                    Assert.AreEqual(NodeKind.Battle, kinds[0]);
                    Assert.AreEqual(NodeKind.Battle, kinds[1]);
                    Assert.AreEqual(NodeKind.Elite, kinds[4]);
                    Assert.AreEqual(NodeKind.Battle, kinds[6]);
                    Assert.AreEqual(NodeKind.Rest, kinds[7], "8번 보스 직전 휴식 고정");
                    Assert.AreEqual(NodeKind.Boss, kinds[8], "9번 보스 고정");
                    if (floor == 1) Assert.AreNotEqual(NodeKind.Shop, kinds[5], "1층 무상점");
                    else Assert.AreEqual(NodeKind.Shop, kinds[5], "2~5층 6번 상점 고정 (D-34)");

                    int mid = map.MidRestPosition(floor);
                    CollectionAssert.Contains(floor == 1 ? new[] { 3, 4, 6 } : new[] { 3, 4 }, mid);
                    Assert.AreEqual(NodeKind.Rest, kinds[mid - 1]);
                    Assert.AreEqual(2, kinds.Count(k => k == NodeKind.Rest), "층당 휴식 2회 (중간 1 + 8번)");
                    Assert.AreEqual(3, kinds.Count(k => k == NodeKind.Battle));
                    Assert.AreEqual(1, kinds.Count(k => k == NodeKind.Elite));
                    Assert.AreEqual(1, kinds.Count(k => k == NodeKind.Boss));
                    Assert.AreEqual(floor == 1 ? 2 : 1, kinds.Count(k => k == NodeKind.Event));
                    Assert.AreEqual(floor == 1 ? 0 : 1, kinds.Count(k => k == NodeKind.Shop));
                    Assert.AreNotEqual(7, mid, "7번은 8번 휴식과 인접하므로 중간 휴식 불가");
                }
            }
        }

        // ---------------------------------------------------------------- G02 허용 배치 48종

        [Test]
        public void G02_AllowedLayouts_Are3x2pow4_48_DistinctAndValid()
        {
            var all = RunMapLayout.EnumerateAllowed();
            Assert.AreEqual(48, all.Count, "RD-11 §2: 전체 교차 조합 3×2⁴=48");
            Assert.AreEqual(48, all.Select(m => string.Join(",", MidRests(m))).Distinct().Count());
            CollectionAssert.AreEqual(new[] { 3, 4, 6 }, RunMapLayout.MidRestCandidates(1));
            for (int floor = 2; floor <= 5; floor++) CollectionAssert.AreEqual(new[] { 3, 4 }, RunMapLayout.MidRestCandidates(floor));

            foreach (var map in all)
            {
                Assert.AreEqual(45, map.Nodes.Count);
                Assert.AreEqual(10, map.Nodes.Count(n => n.Kind == NodeKind.Rest));
                Assert.AreEqual(6, map.Nodes.Count(n => n.Kind == NodeKind.Event));
                Assert.AreEqual(4, map.Nodes.Count(n => n.Kind == NodeKind.Shop));
            }
            CollectionAssert.AreEqual(new[] { 3, 3, 3, 3, 3 }, MidRests(all[0]), "휴식 위치 오름차순의 안정된 열거 순서");
            CollectionAssert.AreEqual(new[] { 6, 4, 4, 4, 4 }, MidRests(all[47]));
        }

        [TestCase(new[] { 7, 3, 3, 3, 3 })]
        [TestCase(new[] { 8, 3, 3, 3, 3 })]
        [TestCase(new[] { 5, 3, 3, 3, 3 })]
        [TestCase(new[] { 3, 6, 3, 3, 3 })]
        [TestCase(new[] { 3, 3, 1, 3, 3 })]
        [TestCase(new[] { 3, 3, 3, 9, 3 })]
        [TestCase(new[] { 3, 3, 3, 3 })]
        [TestCase(new[] { 3, 3, 3, 3, 3, 3 })]
        public void G02_ForbiddenLayouts_AreRejected(int[] midRests)
        {
            Assert.Throws<ArgumentException>(() => RunMapLayout.FromMidRestPositions(midRests));
        }

        [Test]
        public void G02_GeneratedMaps_AreAlwaysOneOfTheAllowedLayouts()
        {
            var allowed = new HashSet<string>(RunMapLayout.EnumerateAllowed().Select(m => string.Join(",", MidRests(m))));
            for (long seed = 0; seed < 500; seed++)
                Assert.IsTrue(allowed.Contains(string.Join(",", MidRests(NewRun(seed).Map))), "seed " + seed);
        }

        // ---------------------------------------------------------------- G03 결정성

        [Test]
        public void G03_SameSeed_SameMap_DistinctRunsAndObjects()
        {
            var a = NewRun(4242, "RUN-A", "NEC");
            var b = NewRun(4242, "RUN-B", "NEC");
            Assert.AreNotSame(a.Map, b.Map, "런마다 자기 맵을 갖는다");
            CollectionAssert.AreEqual(a.Map.Nodes.Select(n => (n.Floor, n.Position, n.Kind)).ToArray(),
                b.Map.Nodes.Select(n => (n.Floor, n.Position, n.Kind)).ToArray(), "런 ID와 무관하게 같은 RunSeed면 같은 배치");

            var varied = Enumerable.Range(0, 64).Select(s => string.Join(",", MidRests(NewRun(s).Map))).Distinct().Count();
            Assert.Greater(varied, 1, "시드에 따라 배치가 달라진다");
        }

        [Test]
        public void G03_MapUsesOnlyIsolatedMapStream_OneUniformDrawPerFloor()
        {
            const long seed = 9001;
            var run = NewRun(seed);
            var streams = run.EnsureRngStreams();
            for (int floor = 1; floor <= 5; floor++)
            {
                var key = RunMapLayout.StreamKey(floor);
                Assert.AreEqual(RngStreamKind.Map, key.Kind);
                var expected = new BattleRandom(Seeds.StreamSeed(seed, key));
                var candidates = RunMapLayout.MidRestCandidates(floor);
                int pick = candidates[expected.Next(0, candidates.Count)];
                Assert.AreEqual(pick, run.Map.MidRestPosition(floor), "층별 휴식 위치 오름차순 목록에서 균등 범위 추첨 1회");
                Assert.AreEqual(expected.ConsumedCount, streams.ConsumedCountOf(key));
                Assert.IsFalse(streams.HasStream(RngStreamKey.ForBattle(floor, 0)), "전투 스트림 생성·소비 없음");
                Assert.IsFalse(streams.HasStream(RngStreamKey.ForReward(floor, 0)), "보상 스트림 생성·소비 없음");
            }
            Assert.AreEqual(Seeds.NodeSeed(seed, 1, 0), run.NodeSeed, "기존 노드 시드(D-37) 도출 유지");
            Assert.AreEqual(5, Enum.GetValues(typeof(RngStreamKind)).Cast<RngStreamKind>()
                .SelectMany(k => Enumerable.Range(1, 5).Select(f => new RngStreamKey(k, f, 0, RunMapLayout.RuleVersion)))
                .Count(streams.HasStream), "활성 스트림은 층별 맵 용도 5개뿐");
        }

        // ---------------------------------------------------------------- G04 최초 1회 생성

        [Test]
        public void G04_MapIsCreatedOnce_QueriesNeverConsumeOrRegenerate()
        {
            var run = NewRun(77);
            var map = run.Map;
            var streams = run.EnsureRngStreams();
            long consumed = streams.TotalConsumedCount;
            string before = string.Join(",", map.Nodes.Select(n => n.Kind));

            for (int i = 0; i < 3; i++)
            {
                Assert.AreSame(map, run.Map);
                foreach (var node in run.Map.Nodes) run.Map.KindAt(node.Floor, node.Position);
                MidRests(run.Map);
            }
            Assert.AreEqual(consumed, streams.TotalConsumedCount, "조회 난수 소비 0");
            Assert.AreEqual(before, string.Join(",", run.Map.Nodes.Select(n => n.Kind)));
            Assert.Throws<InvalidOperationException>(() => run.InitializeMap(), "중복 초기화 거부");
            Assert.AreSame(map, run.Map);
            Assert.AreEqual(consumed, streams.TotalConsumedCount);
        }

        [Test]
        public void G04_MapNodesListIsReadOnly()
        {
            var nodes = NewRun(5).Map.Nodes;
            Assert.IsNotInstanceOf<RunMapNode[]>(nodes);
            if (nodes is IList<RunMapNode> list) Assert.Throws<NotSupportedException>(() => list[0] = list[1]);
        }

        [Test]
        public void G04_RejectedStart_CreatesNoRunAndNoMap()
        {
            var locked = ClassSelectionFlow.TryStartNewRun("RUN-LOCKED", 77, "ELE", RunStartProfile.FromMeta(MetaSaveDTO.New()));
            Assert.AreEqual(RunStartStatus.ClassLocked, locked.Status);
            Assert.IsNull(locked.Run);
            var unavailable = ClassSelectionFlow.TryStartNewRun("RUN-X", 77, "NEC", RunStartProfile.Unavailable());
            Assert.AreEqual(RunStartStatus.ProfileUnavailable, unavailable.Status);
            Assert.IsNull(unavailable.Run);
        }

        // ---------------------------------------------------------------- G05 기존 계약 회귀

        [Test]
        public void G05_MapInitialization_KeepsImp028StartState()
        {
            var meta = MetaSaveDTO.New();
            meta.UnlockedClasses.Add("HOL");
            var viaTry = ClassSelectionFlow.TryStartNewRun("RUN-H", 31, "HOL", RunStartProfile.FromMeta(meta)).Run;
            var viaLegacy = ClassSelectionFlow.StartNewRun("RUN-H", 31, "HOL", meta);

            foreach (var run in new[] { viaTry, viaLegacy })
            {
                Assert.IsNotNull(run.Map, "기존 진입점도 같은 시작 경계에서 맵을 만든다");
                Assert.AreEqual((80, 80, 3), (run.MaxHp, run.CurrentHp, run.StartCrystal));
                CollectionAssert.AreEqual(ClassSelectionFlow.StartDeck("HOL"), run.Deck.Select(c => c.CardId));
                Assert.AreEqual((1, 0, RunOutcome.InProgress), (run.Floor, run.StageIndex, run.Outcome));
            }
            Assert.AreEqual(SaveJson.Write(RunSave.Capture(viaTry, RunSavePhase.Map)),
                SaveJson.Write(RunSave.Capture(viaLegacy, RunSavePhase.Map)));
            Assert.AreEqual(string.Join(",", MidRests(viaTry.Map)), string.Join(",", MidRests(viaLegacy.Map)));
        }

        [Test]
        public void G05_LegacyStageOneRunsAndNodeExecutionPathAreUnchanged()
        {
            var legacy = RunFlow.NewRun("RUN-2F", 31, "NEC", 80, ClassSelectionFlow.StartDeck("NEC"), Array.Empty<string>());
            Assert.IsNull(legacy.Map, "2층 레거시 런에는 5층 맵을 만들지 않는다");
            var run = NewRun(31);
            Assert.AreEqual(RunMap.KindOf(1, 1, false), RunMap.KindOf(run), "노드 실행 조회 경로는 IMP-029B 전까지 기존 그대로");
        }
    }
}
