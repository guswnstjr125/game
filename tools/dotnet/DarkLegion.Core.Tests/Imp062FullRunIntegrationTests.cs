using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DarkLegion.Core;
using DarkLegion.Sim;
using NUnit.Framework;

namespace DarkLegion.Core.Tests
{
    /// <summary>
    /// IMP-062: 공식 4클래스 × 3정책 전체 런, 45칸 완주, 종료 분류, 저장·복원·정산, 재현성, 통계 연결.
    /// "실행 자격"(끝까지 오류 없이 돌고 표본으로 받아들여짐)과 "자연 완주"(45칸 공식 승리)를 다른 시험으로 나눈다.
    /// </summary>
    [TestFixture]
    public sealed class Imp062FullRunIntegrationTests
    {
        private static readonly OfficialProductCatalog Catalog = DesignDataFiles.LoadOfficial();
        private static int Workers => Math.Max(1, Math.Min(4, Environment.ProcessorCount));

        private static readonly Lazy<OfficialFullRunReport> Combos = new Lazy<OfficialFullRunReport>(() =>
            OfficialFullRunSuite.Execute(2026L, 1, Workers, verifyResume: true, catalog: Catalog, keepInputs: true));

        /// <summary>체력·승패를 건드리지 않고 공식 정책이 스스로 45칸을 마친 시드. 클래스마다 하나다.</summary>
        private static readonly (string ClassId, string PolicyId, long Seed)[] CompletionSeeds =
        {
            ("NEC", OfficialStrategyPolicyIds.Tempo, 4L),
            ("ELE", OfficialStrategyPolicyIds.Tempo, 190L), ("BEA", OfficialStrategyPolicyIds.Survive, 20L), ("HOL", OfficialStrategyPolicyIds.Tempo, 210L)
        };

        private static readonly Lazy<OfficialFullRunReport> Completions = new Lazy<OfficialFullRunReport>(() =>
        {
            var runs = CompletionSeeds.AsParallel().AsOrdered().WithDegreeOfParallelism(Workers)
                .Select(c => OfficialFullRunSuite.RunOne(new OfficialCoreSimulator(Catalog), c.ClassId, c.PolicyId, c.Seed, true, out _)).ToArray();
            return new OfficialFullRunReport { ContentFingerprint = Catalog.ContentFingerprint, Runs = runs };
        });

        // ---------- V01 실행 자격 ----------

        [Test]
        public void TwelveCombos_RunToAnOfficialEnd_AndAreAcceptedAsSamples()
        {
            var report = Combos.Value;
            Assert.That(report.Runs.Select(r => r.ClassId + "/" + r.PolicyId).Distinct().Count(), Is.EqualTo(12));
            Assert.That(report.Failures, Is.Empty);
            Assert.That(report.Runs.All(r => r.IsNormalEnd && r.IsAcceptedFullRun && r.IsTcr1Valid), Is.True);
            Assert.That(report.Runs.Count(r => r.IsNaturalCompletion), Is.Zero, "이 시드의 런은 일찍 끝났다. 자격은 있어도 완주로 세면 안 된다");
            Assert.That((report.ErrorCount, report.UnfinishedCount, report.UnobservedBattleCount), Is.EqualTo((0, 0, 0)));
        }

        // ---------- V02 45칸 ----------

        [Test]
        public void EveryClass_CompletesAll45NodesNaturally()
        {
            var report = Completions.Value;
            Assert.That(report.Failures, Is.Empty);
            foreach (var r in report.Runs)
            {
                string id = r.RunId + "/" + r.PolicyId;
                Assert.That((r.Outcome, r.NodesCompleted, r.IsNaturalCompletion), Is.EqualTo((OfficialSimOutcome.Victory, 45, true)), id);
                Assert.That(r.ClearedFloors, Is.EqualTo(new[] { 1, 2, 3, 4, 5 }), id);
                Assert.That(r.Nodes.Count(n => n.Kind == NodeKind.Boss && n.Completed), Is.EqualTo(5), id + ": 층마다 보스");
            }
            Assert.That(report.Runs.Select(r => r.ClassId).Distinct(), Is.EquivalentTo(OfficialFullRunSuite.ClassIds));
        }

        [Test]
        public void EveryFloorAndNodeKindOnTheMap_IsCompleted_AndEveryRunCommandIsUsed()
        {
            var report = Completions.Value;
            Assert.That(report.Coverage.Where(c => c.Completed == 0), Is.Empty);
            foreach (int floor in Enumerable.Range(1, 5))
            {
                var kinds = report.Coverage.Where(c => c.Floor == floor).Select(c => c.Kind).ToArray();
                Assert.That(kinds, Is.SupersetOf(new[] { NodeKind.Battle, NodeKind.Elite, NodeKind.Boss, NodeKind.Event, NodeKind.Rest }), "층 " + floor);
            }
            var slots = Catalog.MapSlots.Select(s => s.Kind).Distinct().Count();
            Assert.That(report.Coverage.Select(c => c.Kind).Distinct().Count(), Is.GreaterThanOrEqualTo(Math.Min(slots, 6)));
            var used = new HashSet<OfficialSimCommandKind>(Combos.Value.Runs.Concat(report.Runs).SelectMany(r => r.RunCommands.Keys));
            TestContext.WriteLine("런 명령: " + string.Join(",", used.OrderBy(k => k)));
            Assert.That(used.Count, Is.GreaterThanOrEqualTo(8));
        }

        // ---------- V03·V09 종료 분류 ----------

        [TestCase(OfficialSafetyCapKind.BattleTurn)]
        [TestCase(OfficialSafetyCapKind.RunCommands)]
        public void DiagnosticCap_IsUnfinished_NotDefeat_AndIsNeverSettled(OfficialSafetyCapKind cap)
        {
            var run = One("NEC", OfficialStrategyPolicyIds.Tempo, 4L, out var input, r =>
            {
                if (cap == OfficialSafetyCapKind.BattleTurn) r.MaxBattleTurnsSafetyLimit = 2;
                else r.MaxRunCommandsSafetyLimit = 40;
            });
            Assert.Multiple(() =>
            {
                Assert.That((run.Outcome, run.CapKind), Is.EqualTo((OfficialSimOutcome.Unfinished, cap)));
                Assert.That((run.IsNormalEnd, run.IsAcceptedFullRun, run.Settlement.IsApplicable, run.Settlement.Settled), Is.EqualTo((false, false, false, false)));
                Assert.That(run.Settlement.Issues, Is.Empty);
                var stats = Evaluate(input).Population;
                Assert.That((stats.Defeats, stats.Forfeits, stats.EligibleFullRuns, stats.TechnicalIncompletions), Is.EqualTo((0, 0, 0, 1)), "미완료는 승률 분모에 들어가지 않는다");
            });
        }

        [Test]
        public void Forfeit_AndIllegalCommand_AreDifferentEnds()
        {
            var forfeit = One("NEC", "test", 2026L, out _, policy: new ScriptedEndPolicy(legal => legal.FirstOrDefault(c => c.Kind == OfficialSimCommandKind.Forfeit)));
            var illegal = One("NEC", "test", 2026L, out var illegalInput, policy: new ScriptedEndPolicy(_ => null));
            Assert.Multiple(() =>
            {
                Assert.That(forfeit.Outcome, Is.EqualTo(OfficialSimOutcome.Forfeited), forfeit.EndReason);
                Assert.That(forfeit.Settlement.Issues, Is.Empty);
                Assert.That((forfeit.Settlement.Settled, forfeit.Settlement.RecordedRuns), Is.EqualTo((true, 1)), "포기는 한 번만 기록된다");
                Assert.That(illegal.Outcome, Is.EqualTo(OfficialSimOutcome.IllegalCommand), illegal.EndReason);
                Assert.That((illegal.IsNormalEnd, illegal.Settlement.IsApplicable), Is.EqualTo((false, false)));
                Assert.That(illegal.Settlement.Issues, Is.Empty, "불법 명령으로 멈춘 런은 정산되지 않는다");
                Assert.That(new OfficialFullRunReport { Runs = new[] { illegal } }.Failures, Has.Count.EqualTo(1), "도구 실패로 드러나야 한다");
                Assert.That(Evaluate(illegalInput).Population.Defeats, Is.Zero);
            });
        }

        // ---------- V04 저장·복원·정산 ----------

        [Test]
        public void SaveQuitResume_AtEveryBoundary_GivesTheSameRun_ForEveryClass()
        {
            var runs = Combos.Value.Runs.Concat(Completions.Value.Runs).ToArray();
            Assert.That(runs.SelectMany(r => r.Resume.Differences), Is.Empty);
            var playable = new[]
            {
                OfficialRunSavePhase.Map, OfficialRunSavePhase.BattleEntry, OfficialRunSavePhase.RewardPending, OfficialRunSavePhase.ShopOpen, OfficialRunSavePhase.EventPending, OfficialRunSavePhase.RestPending
            };
            foreach (string classId in OfficialFullRunSuite.ClassIds)
            {
                var mine = runs.Where(r => r.ClassId == classId).ToArray();
                foreach (var phase in playable)
                    Assert.That(mine.Sum(r => r.Resume.ResumesByPhase.TryGetValue(phase, out int n) ? n : 0), Is.GreaterThan(0), classId + " " + phase);
                // 일곱 번째 단계: 정산 대기에서 껐다 켜면 정산으로만 이어진다.
                Assert.That(mine.All(r => r.Settlement.Settled && r.Settlement.NotResumableAsPlayable), Is.True, classId + " SettlementPending");
                Assert.That(mine.Sum(r => r.Resume.InterruptedBattles), Is.GreaterThan(0), classId);
            }
            Assert.That(runs.Sum(r => r.Resume.InterruptedSpecialBattles), Is.GreaterThan(0), "특수 이벤트 전투도 끄고 이어 본다");
        }

        [Test]
        public void Settlement_IsRecordedOnce_BlocksNewRunWhilePending_AndReplayChangesNothing()
        {
            foreach (var r in Combos.Value.Runs.Concat(Completions.Value.Runs))
            {
                var s = r.Settlement;
                Assert.That(s.Issues, Is.Empty, r.RunId);
                Assert.That((s.NewRunBlockedWhilePending, s.Settled, s.RecordedRuns, s.ReplayReusedReceipt, s.ProfileUnchangedByReplay), Is.EqualTo((true, true, 1, true, true)), r.RunId + "/" + r.PolicyId);
            }
        }

        /// <summary>
        /// 공식 정책이 고르지 않는 상점 카드 제거·보상 건너뛰기·이벤트 거절 같은 합법 선택도 끄고 이어서 같은지 본다.
        /// 시험용 선택이라 완주나 통계 근거로 쓰지 않는다.
        /// </summary>
        [Test]
        public void RarelyChosenLegalRunCommands_AlsoResumeIdentically()
        {
            var runs = Enumerable.Range(1, 12).AsParallel().AsOrdered().WithDegreeOfParallelism(Workers)
                .Select(i => OfficialFullRunSuite.RunOne(new OfficialCoreSimulator(Catalog), OfficialFullRunSuite.ClassIds[i % 4], "test", i, true, out _, policy: new VariedRunChoicePolicy())).ToArray();
            var used = runs.SelectMany(r => r.RunCommands).GroupBy(p => p.Key).ToDictionary(g => g.Key, g => g.Sum(p => p.Value));
            TestContext.WriteLine(string.Join(", ", used.OrderBy(p => p.Key).Select(p => p.Key + "=" + p.Value)));
            foreach (var r in runs)
            {
                Assert.That(r.IsNormalEnd, Is.True, r.RunId + " " + r.Outcome + " " + r.ErrorCode + " " + r.EndReason);
                Assert.That(r.Resume.Differences, Is.Empty, r.RunId);
                Assert.That(r.Settlement.Issues, Is.Empty, r.RunId);
            }
            Assert.That(used.Keys, Is.SupersetOf(new[]
            {
                OfficialSimCommandKind.ShopBuyOffer, OfficialSimCommandKind.ShopRemoveCard, OfficialSimCommandKind.ShopRefresh, OfficialSimCommandKind.ShopLeave, OfficialSimCommandKind.SkipRewardCard
            }));
        }

        [Test]
        public void ResumeProbe_ReportsATamperedSave()
        {
            var probe = new OfficialRunResumeProbe();
            var files = new SimMemoryFileSystem();
            var store = new OfficialRunCheckpointStore(OfficialCoreSimulator.VirtualSaveDir, files);
            Assert.That(OfficialRunCheckpointSession.TryStartNew(store, Catalog, "SIM-RUN-NEC-1", 1L, "NEC", RunStartProfile.FromMeta(MetaSaveDTO.New()), out var session), Is.EqualTo(OfficialCheckpointStatus.Ok));
            probe.Attach(files, Catalog, null);
            Assert.That(probe.TryResumeAtBoundary(session, out _), Is.True);
            Assert.That(probe.Mismatches, Is.Empty, "대조군");
            string json = files.ReadAllText(store.FilePath);
            files.WriteAllText(store.FilePath, json.Replace("\"Gold\":" + session.Run.Gold, "\"Gold\":" + (session.Run.Gold + 1)));
            probe.TryResumeAtBoundary(session, out _);
            Assert.That(probe.Mismatches, Is.Not.Empty);
        }

        // ---------- V05 재현성 ----------

        [Test]
        public void SameSeedAndPolicy_ReproduceEveryHash_RegardlessOfParallelism()
        {
            var again = OfficialFullRunSuite.Execute(2026L, 1, parallelism: Math.Max(1, Workers - 1), catalog: Catalog, keepInputs: false);
            Assert.That(again.Runs.Select(r => r.ReproductionKey), Is.EqualTo(Combos.Value.Runs.Select(r => r.ReproductionKey)));
            Assert.That(again.Runs.Select(r => r.ReproductionKey), Is.Unique);
            Assert.That(again.Runs.All(r => r.RunId == "SIM-RUN-" + r.ClassId + "-2026" && r.PolicyVersion.Length > 0), Is.True);
        }

        [Test]
        public void Observation_DoesNotChangeTheRun()
        {
            var policy = OfficialStrategyPolicies.Create(OfficialStrategyPolicyIds.Survive, Catalog);
            var request = new OfficialSimRequest { ClassId = "HOL", Seed = 2026L };
            var plain = new OfficialCoreSimulator(Catalog).Run(request, policy);
            var watched = new OfficialCoreSimulator(Catalog).RunWithProgress(request, policy, out _, out var progress);
            Assert.That(watched.FinalStateHash, Is.EqualTo(plain.FinalStateHash));
            Assert.That(watched.CommandTrace, Is.EqualTo(plain.CommandTrace));
            Assert.That(watched.Battles.Select(b => b.EventLog.SourceContentHash), Is.EqualTo(plain.Battles.Select(b => b.EventLog.SourceContentHash)));
            Assert.That(progress.Select(p => (p.EncounterId, p.Rounds)), Is.EqualTo(plain.Battles.Select(b => (b.EncounterId, b.Turns))));
        }

        // ---------- V07 통계 연결 ----------

        [Test]
        public void TwelveCombos_EnterTheOfficialStatistics_WithoutUsageLimitOrTcr1Violations()
        {
            var inputs = Combos.Value.Inputs;
            var report = OfficialStatisticsEngine.Evaluate(new OfficialStatisticsEvaluationRequest { RequestId = "imp062", Catalog = Catalog, Inputs = inputs });
            var p = report.Population;
            Assert.Multiple(() =>
            {
                Assert.That((p.ExecutedRuns, p.EligibleFullRuns, p.Errors, p.IllegalCommands, p.Rejected, p.Tcr1InvalidatedRuns, p.TechnicalIncompletions), Is.EqualTo((12, 12, 0, 0, 0, 0, 0)));
                Assert.That(p.Wins + p.Defeats + p.Forfeits, Is.EqualTo(12));
                Assert.That(report.Tcr1Summary.ValidRuns, Is.EqualTo(12));
                Assert.That(report.LongBattlesR20PlusCount, Is.EqualTo(Combos.Value.LongBattleCount), "장기 전투 수는 통계 엔진과 같은 기준이다");
                Assert.That(report.SampleEligibility.IsSatisfied, Is.False, "통합 검증 시드는 공식 60,000런 표본이 아니다");
                Assert.That(report.SampleEligibility.BlockingReasons.Where(r => !r.StartsWith("CELL_SHORT:", StringComparison.Ordinal)), Is.Empty, "표본 수 말고는 막는 이유가 없어야 한다");
                Assert.That(DlHbeEvaluator.EvaluateHRun01(report), Is.Not.Null);
            });
        }

        [Test]
        public void Report_StatesSelectionTotalsAndVerdictScope()
        {
            string json = Combos.Value.ToJson();
            Assert.That(json, Does.Contain("\"runs\": 12").And.Contain("\"unfinishedRatio\": 0").And.Contain("IMP-064"));
            Assert.That(json, Does.Not.Contain("PASS"));
        }

        [Test]
        public void Cli_ReturnsZeroForNormalDefeat_AndRejectsUnknownOptions()
        {
            var output = new StringWriter();
            Assert.That(Imp062FullRunCli.Run(new[] { "--imp062-fullrun", "--seed", "2026", "--class", "NEC", "--policy", "BOT-SYNERGY" }, output, TextWriter.Null), Is.Zero);
            Assert.That(output.ToString(), Does.Contain("SIM-RUN-NEC-2026"));
            foreach (var bad in new[] { new[] { "--count", "0" }, new[] { "--class", "NEU" }, new[] { "--policy", "random" }, new[] { "--hp", "999" } })
                Assert.That(Imp062FullRunCli.Run(new[] { "--imp062-fullrun" }.Concat(bad).ToArray(), TextWriter.Null, TextWriter.Null), Is.EqualTo(3), string.Join(" ", bad));
        }

        // ---------- V08 T09 공식 대체 ----------

        /// <summary>
        /// T09 원시 실패 시험은 옛 봇이 1층에서 지거나 옛 경제의 골드를 기대해 실패한다. 그 시험은 그대로 두고,
        /// 원래 목적인 "층을 마치고 다음 층에 들어간다"를 같은 시드에서 공식 규칙·공식 정책으로 확인한다.
        /// </summary>
        [TestCase(2026L, 1)]
        [TestCase(2026L, 2)]
        [TestCase(2L, 3)]
        public void T09_OfficialReplacement_ClearsTheFloorAndEntersTheNext(long seed, int floor)
        {
            var request = new OfficialSimRequest { ClassId = "NEC", Seed = seed, Scope = OfficialSimScope.UpToFloor, MaxFloor = floor };
            var result = new OfficialCoreSimulator(Catalog).Run(request, OfficialStrategyPolicies.Create(OfficialStrategyPolicyIds.Survive, Catalog));
            Assert.That((result.Outcome, result.NodesCompleted, result.FinalNodeId), Is.EqualTo((OfficialSimOutcome.ScopeCompleted, 9 * floor, "F" + (floor + 1) + "-N1")), result.EndReason);
            Assert.That(result.Battles.All(b => b.CoreOutcome == BattleOutcome.Victory), Is.True);
        }

        [TestCase(OfficialStrategyPolicyIds.Tempo)]
        [TestCase(OfficialStrategyPolicyIds.Survive)]
        [TestCase(OfficialStrategyPolicyIds.Synergy)]
        public void T09_OfficialReplacement_HolSeed2389_EndsWithoutSaveError(string policyId)
        {
            var run = One("HOL", policyId, 2389L, out _);
            Assert.That(new OfficialFullRunReport { Runs = new[] { run } }.Failures, Is.Empty);
            Assert.That((run.IsNormalEnd, run.Settlement.Settled), Is.EqualTo((true, true)), run.ErrorCode);
        }

        // ---------- 도구 ----------

        private static OfficialFullRunRecord One(string classId, string policyId, long seed, out OfficialValidatedRunInput input, Action<OfficialSimRequest> configure = null, IOfficialSimulationPolicy policy = null) =>
            OfficialFullRunSuite.RunOne(new OfficialCoreSimulator(Catalog), classId, policyId, seed, false, out input, configure, policy);

        private static OfficialStatisticsReport Evaluate(OfficialValidatedRunInput input) =>
            OfficialStatisticsEngine.Evaluate(new OfficialStatisticsEvaluationRequest { RequestId = "imp062-one", Catalog = Catalog, Inputs = new[] { input } });

        /// <summary>전투는 공식 정책이 하고, 맵·보상·상점·이벤트·휴식에서는 합법 명령을 고정된 순서로 골고루 고른다.</summary>
        private sealed class VariedRunChoicePolicy : IOfficialSimulationPolicy
        {
            private readonly IOfficialSimulationPolicy _inner = OfficialStrategyPolicies.Create(OfficialStrategyPolicyIds.Tempo, Catalog);
            private int _step;
            public string PolicyId => "test-varied-run-choice";
            public string PolicyVersion => "1.0";
            public void BeginRun(OfficialSimRunContext context) { _step = 0; _inner.BeginRun(context); }
            public void BeginBattle(OfficialSimBattleContext context) => _inner.BeginBattle(context);

            public OfficialSimCommand SelectCommand(OfficialSimState state, IReadOnlyList<OfficialSimCommand> legal)
            {
                if (legal.Any(c => c.Kind == OfficialSimCommandKind.EndTurn || c.Kind == OfficialSimCommandKind.ResolveDiscard)) return _inner.SelectCommand(state, legal);
                // 종류를 먼저 고른 뒤 그 안에서 고른다. 제거 대상처럼 수가 많은 명령에 쏠리지 않게 한다.
                var kinds = legal.Where(c => c.Kind != OfficialSimCommandKind.Forfeit).GroupBy(c => c.Kind).OrderBy(g => g.Key).ToArray();
                if (kinds.Length == 0) return _inner.SelectCommand(state, legal);
                _step++;
                var group = kinds[_step * 7 / 3 % kinds.Length].ToArray();
                return group[_step * 5 % group.Length];
            }
        }

        /// <summary>첫 전투까지는 공식 정책으로 가고, 전투 안에서 정해진 방식으로 끝내는 시험용 정책.</summary>
        private sealed class ScriptedEndPolicy : IOfficialSimulationPolicy
        {
            private readonly IOfficialSimulationPolicy _inner = OfficialStrategyPolicies.Create(OfficialStrategyPolicyIds.Tempo, Catalog);
            private readonly Func<IReadOnlyList<OfficialSimCommand>, OfficialSimCommand> _end;
            public ScriptedEndPolicy(Func<IReadOnlyList<OfficialSimCommand>, OfficialSimCommand> end) => _end = end;
            public string PolicyId => "test-scripted-end";
            public string PolicyVersion => "1.0";
            public void BeginRun(OfficialSimRunContext context) => _inner.BeginRun(context);
            public void BeginBattle(OfficialSimBattleContext context) => _inner.BeginBattle(context);
            public OfficialSimCommand SelectCommand(OfficialSimState state, IReadOnlyList<OfficialSimCommand> legal) =>
                legal.Any(c => c.Kind == OfficialSimCommandKind.EndTurn) ? _end(legal) : _inner.SelectCommand(state, legal);
        }
    }
}
