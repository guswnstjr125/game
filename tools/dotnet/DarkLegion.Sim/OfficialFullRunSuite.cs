using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>전체 런 1건의 통합 검증 기록 (IMP-062).</summary>
    public sealed class OfficialFullRunRecord
    {
        public string ClassId { get; internal set; }
        public string PolicyId { get; internal set; }
        public string PolicyVersion { get; internal set; }
        public long Seed { get; internal set; }
        public long PolicySeed { get; internal set; }
        public string RunId { get; internal set; }
        public OfficialSimOutcome Outcome { get; internal set; }
        public string EndReason { get; internal set; }
        public string ErrorCode { get; internal set; }
        public string ErrorDetail { get; internal set; }
        public OfficialSafetyCapKind CapKind { get; internal set; }
        public int NodesCompleted { get; internal set; }
        public string FinalNodeId { get; internal set; }
        public IReadOnlyList<int> ClearedFloors { get; internal set; }
        /// <summary>이 런의 45칸 지도와, 그중 실제로 마친 칸.</summary>
        public IReadOnlyList<(int Floor, int Position, NodeKind Kind, bool Completed)> Nodes { get; internal set; }
        /// <summary>실제로 마친 칸의 ID를 마친 순서대로.</summary>
        public IReadOnlyList<string> VisitedNodeIds { get; internal set; }
        /// <summary>지도·완료 순서·전투가 45칸 공식 슬롯 계약과 다른 점. 비어 있어야 한다.</summary>
        public IReadOnlyList<string> SlotIssues { get; internal set; } = Array.Empty<string>();
        public IReadOnlyDictionary<OfficialSimCommandKind, int> RunCommands { get; internal set; }
        public string CommandTraceHash { get; internal set; }
        public string EventLedgerHash { get; internal set; }
        public string FinalStateHash { get; internal set; }
        public IReadOnlyList<OfficialBattleProgressRecord> Battles { get; internal set; }
        public OfficialPolicyConduct Conduct { get; internal set; }
        /// <summary>원본 요청 대조와 일반 검증을 통과해 통계 표본이 될 수 있는 전체 런인지.</summary>
        public bool IsAcceptedFullRun { get; internal set; }
        public bool IsTcr1Valid { get; internal set; }
        public IReadOnlyList<string> RejectionReasons { get; internal set; }
        public IReadOnlyList<string> UsageLimitViolations { get; internal set; }
        public OfficialFullRunSettlementRecord Settlement { get; internal set; }
        /// <summary>저장 파일로만 이어 간 같은 런과의 차이. 검증하지 않았으면 null이다.</summary>
        public OfficialFullRunResumeRecord Resume { get; internal set; }

        /// <summary>45칸을 서로 다른 칸으로 모두 마치고 공식 승리로 끝난 런. 일찍 끝난 런은 완주가 아니다.</summary>
        public bool IsNaturalCompletion => Outcome == OfficialSimOutcome.Victory && NodesCompleted == OfficialFullRunSuite.NodesPerRun && Nodes.Count(n => n.Completed) == OfficialFullRunSuite.NodesPerRun && SlotIssues.Count == 0;
        public bool IsNormalEnd => Outcome == OfficialSimOutcome.Victory || Outcome == OfficialSimOutcome.Defeat || Outcome == OfficialSimOutcome.Forfeited;

        /// <summary>같은 요청을 다시 실행했을 때 같아야 하는 값 전체.</summary>
        public string ReproductionKey => string.Join("|", new[]
        {
            RunId, PolicyId, PolicyVersion, PolicySeed.ToString(CultureInfo.InvariantCulture), Outcome.ToString(), EndReason, ErrorCode, NodesCompleted.ToString(CultureInfo.InvariantCulture),
            FinalNodeId, CommandTraceHash, EventLedgerHash, FinalStateHash,
            string.Join(",", Battles.Select(b => b.Rounds + ":" + b.ObservationCount + ":" + b.ExactRepeatCount + ":" + b.BoardOnlyRepeatCount))
        });
    }

    /// <summary>매 명령마다 저장하고 껐다 켠 런과, 한 번도 끄지 않은 런의 비교 결과.</summary>
    public sealed class OfficialFullRunResumeRecord
    {
        public IReadOnlyDictionary<OfficialRunSavePhase, int> ResumesByPhase { get; internal set; }
        public int InterruptedBattles { get; internal set; }
        public int InterruptedSpecialBattles { get; internal set; }
        public IReadOnlyList<string> Differences { get; internal set; }
        /// <summary>복원하지 못해 검증을 멈춘 경계와 원인. null이 아니면 이 런의 복원 검증은 끝나지 않았다.</summary>
        public string StoppedAt { get; internal set; }
        public bool IsIdentical => StoppedAt == null && Differences.Count == 0;
    }

    /// <summary>한 층에서 한 종류의 칸이 지도에 몇 번 있었고 몇 번 마쳤는지.</summary>
    public sealed class OfficialNodeCoverage
    {
        public int Floor { get; internal set; }
        public NodeKind Kind { get; internal set; }
        public int OnMap { get; internal set; }
        public int Completed { get; internal set; }
    }

    /// <summary>
    /// 4클래스 × 3정책 전체 런 묶음의 결과 (IMP-062). 실행 자격·실제 완주·미완료·반복·장기 전투를 서로 다른 값으로 둔다.
    /// 밸런스나 FV-05의 최종 판정이 아니다. 그 판정은 공식 60,000런을 맡은 IMP-064(#256)가 한다.
    /// </summary>
    public sealed class OfficialFullRunReport
    {
        public const string VerdictScope = "IMP-062는 감지와 실행 검증만 한다. 미완료 비율과 밸런스의 최종 판정은 IMP-064(#256)의 공식 측정에서 한다.";

        public string ContentFingerprint { get; internal set; }
        public long SeedStart { get; internal set; }
        public int SeedCount { get; internal set; }
        public IReadOnlyList<OfficialFullRunRecord> Runs { get; internal set; }
        /// <summary>IMP-063 통계 엔진에 그대로 넣는 입력. 요청했을 때만 남긴다.</summary>
        public IReadOnlyList<OfficialValidatedRunInput> Inputs { get; internal set; } = Array.Empty<OfficialValidatedRunInput>();

        public int Count(OfficialSimOutcome outcome) => Runs.Count(r => r.Outcome == outcome);
        public int ErrorCount => Count(OfficialSimOutcome.SimulationError) + Count(OfficialSimOutcome.IllegalCommand);
        public int UnfinishedCount => Count(OfficialSimOutcome.Unfinished);
        public double UnfinishedRatio => Runs.Count == 0 ? 0d : (double)UnfinishedCount / Runs.Count;
        public IEnumerable<(OfficialFullRunRecord Run, OfficialBattleProgressRecord Battle)> AllBattles => Runs.SelectMany(r => r.Battles.Select(b => (r, b)));
        public int LongBattleCount => AllBattles.Count(x => x.Battle.IsLongBattle);
        public int ExactRepeatBattleCount => AllBattles.Count(x => x.Battle.ExactRepeatCount > 0);
        public int UnobservedBattleCount => AllBattles.Count(x => !x.Battle.IsFullyObserved);
        /// <summary>상태를 읽다가 실패한 전투. 한 번도 관측하지 못한 전투까지 합친 수는 <see cref="UnobservedBattleCount"/>다.</summary>
        public int ObservationFailureCount => AllBattles.Count(x => x.Battle.ObservationFailure.Length > 0);
        public int EligibleRunCount => Runs.Count(r => r.IsAcceptedFullRun && r.IsTcr1Valid);
        public int SettlementMismatchCount => Runs.Count(r => !r.Settlement.IsConsistent);
        public int SlotMismatchCount => Runs.Count(r => r.SlotIssues.Count > 0);
        /// <summary>복원 검증을 한 런. 이 수가 전체 런보다 적으면 나머지는 확인하지 않은 것이다.</summary>
        public int ResumeCheckedCount => Runs.Count(r => r.Resume != null);
        public int ResumeMismatchCount => Runs.Count(r => r.Resume != null && r.Resume.StoppedAt == null && !r.Resume.IsIdentical);
        public int ResumeStoppedCount => Runs.Count(r => r.Resume?.StoppedAt != null);
        public int AutoAttackBypassCount => Runs.Sum(r => r.Conduct.AutoAttackBypasses);

        /// <summary>한 줄 요약. 기술 실패·검증 실패·미완료·밸런스 관측을 서로 다른 이름으로 적는다.</summary>
        public string ToSummary()
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            return string.Format(inv, "imp062-fullrun runs={0} victory={1} defeat={2} forfeit={3} natural45={4}", Runs.Count, Count(OfficialSimOutcome.Victory), Count(OfficialSimOutcome.Defeat), Count(OfficialSimOutcome.Forfeited), Runs.Count(r => r.IsNaturalCompletion))
                + string.Format(inv, " | errors={0} illegal={1}", Count(OfficialSimOutcome.SimulationError), Count(OfficialSimOutcome.IllegalCommand))
                + string.Format(inv, " | unfinished={0} unfinishedRatio={1:P2}", UnfinishedCount, UnfinishedRatio)
                + string.Format(inv, " | observationFailures={0} unobservedBattles={1}", ObservationFailureCount, UnobservedBattleCount)
                + string.Format(inv, " | resumeChecked={0} resumeMismatches={1} resumeStopped={2} settlementMismatches={3} slotMismatches={4}", ResumeCheckedCount, ResumeMismatchCount, ResumeStoppedCount, SettlementMismatchCount, SlotMismatchCount)
                + string.Format(inv, " | long={0} exactRepeat={1} autoAttackBypasses={2}", LongBattleCount, ExactRepeatBattleCount, AutoAttackBypassCount)
                + string.Format(inv, " | eligibleRuns={0} officialSample=no(TestOnly) failures={1}", EligibleRunCount, Failures.Count);
        }

        public IReadOnlyList<OfficialNodeCoverage> Coverage => Runs.SelectMany(r => r.Nodes).GroupBy(n => (n.Floor, n.Kind)).OrderBy(g => g.Key.Floor).ThenBy(g => g.Key.Kind)
            .Select(g => new OfficialNodeCoverage { Floor = g.Key.Floor, Kind = g.Key.Kind, OnMap = g.Count(), Completed = g.Count(n => n.Completed) }).ToArray();

        /// <summary>실행 도구로서 실패한 사항. 정상 패배·장기 전투·반복 기록은 측정 결과이지 도구의 실패가 아니다.</summary>
        public IReadOnlyList<string> Failures
        {
            get
            {
                var list = new List<string>();
                foreach (var r in Runs)
                {
                    string id = r.RunId + "/" + r.PolicyId;
                    if (r.Outcome == OfficialSimOutcome.SimulationError || r.Outcome == OfficialSimOutcome.IllegalCommand) list.Add(id + ": " + r.Outcome + " " + r.ErrorCode + " " + r.ErrorDetail + " " + r.EndReason);
                    if (r.IsNormalEnd && !r.IsAcceptedFullRun) list.Add(id + ": 통계 표본 거부 " + string.Join(",", r.RejectionReasons));
                    if (r.IsNormalEnd && !r.IsTcr1Valid) list.Add(id + ": TCR-1 무효");
                    if (r.SlotIssues.Count > 0) list.Add(id + ": 슬롯 계약 " + string.Join(", ", r.SlotIssues));
                    if (r.UsageLimitViolations.Count > 0) list.Add(id + ": " + string.Join(",", r.UsageLimitViolations));
                    if (!r.Settlement.IsConsistent) list.Add(id + ": 정산 " + string.Join(",", r.Settlement.Issues));
                    if (r.Resume?.StoppedAt != null) list.Add(id + ": 복원 검증 중단 " + r.Resume.StoppedAt);
                    else if (r.Resume != null && !r.Resume.IsIdentical) list.Add(id + ": 복원 " + string.Join(",", r.Resume.Differences));
                    foreach (var b in r.Battles.Where(x => !x.IsFullyObserved)) list.Add(id + "/" + b.NodeId + ": 상태 관측 실패 " + b.ObservationFailure);
                }
                return list;
            }
        }

        public string ToJson()
        {
            var body = new
            {
                item = "IMP-062",
                verdictScope = VerdictScope,
                contentFingerprint = ContentFingerprint,
                seeds = new { start = SeedStart, count = SeedCount, selection = "연속 시드 전체. 결과를 보고 고르거나 빼지 않는다." },
                totals = new
                {
                    runs = Runs.Count,
                    victory = Count(OfficialSimOutcome.Victory),
                    defeat = Count(OfficialSimOutcome.Defeat),
                    forfeit = Count(OfficialSimOutcome.Forfeited),
                    simulationError = Count(OfficialSimOutcome.SimulationError),
                    illegalCommand = Count(OfficialSimOutcome.IllegalCommand),
                    unfinished = UnfinishedCount,
                    unfinishedRatio = UnfinishedRatio,
                    naturalCompletions = Runs.Count(r => r.IsNaturalCompletion),
                    acceptedFullRuns = EligibleRunCount,
                    officialMeasurementSample = false,
                    battles = AllBattles.Count(),
                    longBattles = LongBattleCount,
                    maxRounds = AllBattles.Select(x => x.Battle.Rounds).DefaultIfEmpty(0).Max(),
                    battlesWithExactRepeat = ExactRepeatBattleCount,
                    battlesWithBoardOnlyRepeat = AllBattles.Count(x => x.Battle.BoardOnlyRepeatCount > 0),
                    unobservedBattles = UnobservedBattleCount,
                    observationFailures = ObservationFailureCount,
                    resumeChecked = ResumeCheckedCount,
                    resumeMismatches = ResumeMismatchCount,
                    resumeStopped = ResumeStoppedCount,
                    settlementMismatches = SettlementMismatchCount,
                    slotMismatches = SlotMismatchCount,
                    autoAttackBypasses = AutoAttackBypassCount
                },
                combos = Runs.GroupBy(r => (r.ClassId, r.PolicyId)).Select(g => new
                {
                    classId = g.Key.ClassId,
                    policyId = g.Key.PolicyId,
                    runs = g.Count(),
                    eligibleRuns = g.Count(r => r.IsAcceptedFullRun && r.IsTcr1Valid),
                    naturalCompletions = g.Count(r => r.IsNaturalCompletion),
                    maxNodes = g.Max(r => r.NodesCompleted),
                    defeats = g.Count(r => r.Outcome == OfficialSimOutcome.Defeat),
                    unfinished = g.Count(r => r.Outcome == OfficialSimOutcome.Unfinished),
                    conduct = OfficialFullRunSuite.Total(g.Select(r => r.Conduct)),
                    errors = g.Count(r => r.Outcome == OfficialSimOutcome.SimulationError || r.Outcome == OfficialSimOutcome.IllegalCommand)
                }),
                roundHistogram = AllBattles.GroupBy(x => x.Battle.Rounds).OrderBy(g => g.Key).Select(g => new { rounds = g.Key, battles = g.Count() }),
                coverage = Coverage.Select(c => new { floor = c.Floor, kind = c.Kind.ToString(), onMap = c.OnMap, completed = c.Completed }),
                runCommands = Runs.SelectMany(r => r.RunCommands).GroupBy(p => p.Key).OrderBy(g => g.Key).Select(g => new { command = g.Key.ToString(), count = g.Sum(p => p.Value) }),
                longBattles = AllBattles.Where(x => x.Battle.IsLongBattle).Select(x => new { run = x.Run.RunId, policyId = x.Run.PolicyId, node = x.Battle.NodeId, encounter = x.Battle.EncounterId, rounds = x.Battle.Rounds, outcome = x.Battle.Outcome.ToString(), exactRepeats = x.Battle.ExactRepeatCount }),
                repeats = AllBattles.Where(x => x.Battle.Repeats.Count > 0).Select(x => new
                {
                    run = x.Run.RunId, policyId = x.Run.PolicyId, seed = x.Run.Seed, node = x.Battle.NodeId, encounter = x.Battle.EncounterId, rounds = x.Battle.Rounds,
                    exact = x.Battle.ExactRepeatCount, boardOnly = x.Battle.BoardOnlyRepeatCount,
                    records = x.Battle.Repeats.Select(p => new { kind = p.Kind.ToString(), first = p.First.ToString(), again = p.Again.ToString(), hash = p.StateHash })
                }),
                runs = Runs.Select(r => new
                {
                    runId = r.RunId, classId = r.ClassId, policyId = r.PolicyId, policyVersion = r.PolicyVersion, seed = r.Seed, policySeed = r.PolicySeed,
                    outcome = r.Outcome.ToString(), endReason = r.EndReason, errorCode = r.ErrorCode, cap = r.CapKind.ToString(), nodesCompleted = r.NodesCompleted, finalNode = r.FinalNodeId, naturalCompletion = r.IsNaturalCompletion, conduct = r.Conduct,
                    commandTraceHash = r.CommandTraceHash, eventLedgerHash = r.EventLedgerHash, finalStateHash = r.FinalStateHash,
                    eligible = r.IsAcceptedFullRun && r.IsTcr1Valid, settled = r.Settlement.Settled, settlementIssues = r.Settlement.Issues,
                    resume = r.Resume == null ? null : new { identical = r.Resume.IsIdentical, stoppedAt = r.Resume.StoppedAt, battles = r.Resume.InterruptedBattles, specialBattles = r.Resume.InterruptedSpecialBattles, phases = r.Resume.ResumesByPhase.ToDictionary(p => p.Key.ToString(), p => p.Value), differences = r.Resume.Differences }
                }),
                failures = Failures
            };
            return JsonSerializer.Serialize(body, new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }).Replace("\r\n", "\n");
        }
    }

    /// <summary>
    /// 공식 4클래스 × 3정책으로 1층부터 5층까지 45칸 전체 런을 실행하고 검증하는 묶음 (IMP-062).
    /// 공식 Core·정책·저장·정산·통계 검증을 부르기만 하며, 체력이나 승패를 바꾸지 않는다.
    /// </summary>
    public static class OfficialFullRunSuite
    {
        public const int NodesPerRun = RunMapLayout.FloorCount * RunMap.NodesPerFloor;
        public static readonly IReadOnlyList<string> ClassIds = Array.AsReadOnly(new[] { "NEC", "ELE", "BEA", "HOL" });

        /// <param name="verifyResume">모든 명령 경계에서 저장 파일로만 이어 간 같은 런을 한 번 더 실행해 비교한다.</param>
        public static OfficialFullRunReport Execute(long seedStart, int seedCount, int parallelism = 1, bool verifyResume = false,
            OfficialProductCatalog catalog = null, IEnumerable<string> classIds = null, IEnumerable<string> policyIds = null, bool keepInputs = false)
        {
            if (seedCount < 1) throw new ArgumentOutOfRangeException(nameof(seedCount));
            catalog ??= DesignDataFiles.LoadOfficial();
            var seeds = Enumerable.Range(0, seedCount).Select(i => seedStart + i).ToArray();
            var plan = OfficialSeedPlan.CreateGrid("imp062-full-run", classIds ?? ClassIds, policyIds ?? OfficialStrategyPolicyIds.All, seeds,
                OfficialSimScope.FullRun, RunMapLayout.FloorCount, OfficialSeedSetKind.TestOnly, isOfficialSeedSet: false, note: "IMP-062 integration runs (not the official 60,000-run measurement)");
            if (!plan.IsValid) throw new ArgumentException("시드 계획이 올바르지 않다: " + string.Join(",", plan.DuplicateEntryKeys.Concat(plan.InvalidClassOrPolicyEntries)));
            var runs = new OfficialFullRunRecord[plan.Entries.Count];
            var inputs = new OfficialValidatedRunInput[keepInputs ? runs.Length : 0];
            // 시뮬레이터는 실행 중 상태를 가지므로 작업마다 따로 둔다. 결과는 계획 순서에 넣어 병렬 여부와 무관하게 같다.
            using (var local = new ThreadLocal<OfficialCoreSimulator>(() => new OfficialCoreSimulator(catalog)))
            {
                Parallel.For(0, runs.Length, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, parallelism) },
                    i =>
                    {
                        runs[i] = RunOne(local.Value, plan.Entries[i].ClassId, plan.Entries[i].PolicyId, plan.Entries[i].Seed, verifyResume, out var input);
                        if (keepInputs) inputs[i] = input;
                    });
            }
            return new OfficialFullRunReport { ContentFingerprint = catalog.ContentFingerprint, SeedStart = seedStart, SeedCount = seedCount, Runs = runs, Inputs = inputs };
        }

        internal static OfficialFullRunRecord RunOne(OfficialCoreSimulator simulator, string classId, string policyId, long seed, bool verifyResume, out OfficialValidatedRunInput input,
            Action<OfficialSimRequest> configure = null, IOfficialSimulationPolicy policy = null, Action<OfficialRunResumeProbe> configureProbe = null)
        {
            var request = Request(classId, seed, out var files);
            configure?.Invoke(request);
            policy ??= OfficialStrategyPolicies.Create(policyId, simulator.Catalog);
            var result = simulator.RunWithProgress(request, policy, out var telemetry, out var progress);
            input = new OfficialValidatedRunInput(result, request, policy, simulator.Catalog, OfficialSeedSetKind.TestOnly, telemetry: telemetry);
            var record = Describe(simulator.Catalog, input, progress, files);
            if (verifyResume) record.Resume = CompareWithResumed(simulator, policy, result, configure, classId, seed, configureProbe);
            return record;
        }

        private static OfficialSimRequest Request(string classId, long seed, out SimMemoryFileSystem files)
        {
            files = new SimMemoryFileSystem();
            return new OfficialSimRequest { ClassId = classId, Seed = seed, Scope = OfficialSimScope.FullRun, MaxFloor = RunMapLayout.FloorCount, RecordCommandTrace = true, MemoryFileSystem = files };
        }

        private static OfficialFullRunRecord Describe(OfficialProductCatalog catalog, OfficialValidatedRunInput input, IReadOnlyList<OfficialBattleProgressRecord> progress, SimMemoryFileSystem files)
        {
            var result = input.Result;
            var validation = OfficialStatisticsEngine.ValidateInput(input);
            bool tcr1 = validation.IsAcceptedForOfficialStats && OfficialStatisticsEngine.IsRunTcr1ValidAndBound(input, catalog, out _, out _);
            var nodes = NodesOf(catalog, files, result);
            var slots = new List<string>(OfficialRunSlotContract.CheckMap(catalog.MapSlots, nodes.Select(n => new OfficialRunSlot(n.Floor, n.Position, n.Kind))));
            slots.AddRange(OfficialRunSlotContract.CheckVisits(result.VisitedNodeIds.ToArray(), result.Outcome == OfficialSimOutcome.Victory));
            slots.AddRange(OfficialRunSlotContract.CheckBattles(result.VisitedNodeIds, progress.Select(b => (b.NodeId, b.EncounterId))));
            return new OfficialFullRunRecord
            {
                ClassId = result.ClassId,
                PolicyId = result.PolicyId,
                PolicyVersion = result.PolicyVersion,
                Seed = result.Seed,
                PolicySeed = result.PolicySeed,
                RunId = OfficialCoreSimulator.FullRunId(result.ClassId, result.Seed),
                Outcome = result.Outcome,
                EndReason = result.EndReason,
                ErrorCode = result.ErrorCode,
                ErrorDetail = result.ErrorDetail,
                CapKind = result.Termination?.CapKind ?? OfficialSafetyCapKind.None,
                NodesCompleted = result.NodesCompleted,
                FinalNodeId = result.FinalNodeId,
                ClearedFloors = result.ClearedFloors.ToArray(),
                Nodes = nodes,
                VisitedNodeIds = result.VisitedNodeIds.ToArray(),
                SlotIssues = slots,
                RunCommands = result.CommandExecutions.Where(c => c.BattleIndex < 0).GroupBy(c => c.Command.Kind).ToDictionary(g => g.Key, g => g.Count()),
                CommandTraceHash = OfficialStateComparer.ComputeSha256(string.Join("\n", result.CommandTrace)),
                EventLedgerHash = EventLedgerHash(result),
                FinalStateHash = result.FinalStateHash,
                Battles = progress,
                Conduct = Total(progress.Select(b => b.Conduct)),
                IsAcceptedFullRun = validation.IsAcceptedForOfficialStats && validation.IsFullRunEligible,
                IsTcr1Valid = tcr1,
                RejectionReasons = validation.RejectionReasons,
                UsageLimitViolations = OfficialSampleFact.From(input, validation, !tcr1).UsageLimitViolations,
                // 정산은 런 파일을 지우므로 파일을 다 읽은 뒤 마지막에 한다.
                Settlement = OfficialFullRunSettlement.Verify(result, files, catalog)
            };
        }

        internal static OfficialPolicyConduct Total(IEnumerable<OfficialPolicyConduct> parts)
        {
            var total = new OfficialPolicyConduct();
            foreach (var p in parts) total.Add(p);
            return total;
        }

        private static string EventLedgerHash(OfficialSimResult result) =>
            OfficialStateComparer.ComputeSha256(string.Join("\n", result.Battles.Select(b => b.EventLog?.SourceContentHash ?? "missing")));

        private static IReadOnlyList<(int Floor, int Position, NodeKind Kind, bool Completed)> NodesOf(OfficialProductCatalog catalog, SimMemoryFileSystem files, OfficialSimResult result)
        {
            var store = new OfficialRunCheckpointStore(OfficialCoreSimulator.VirtualSaveDir, files);
            if (store.TryLoad(catalog, out var dto, out _, out _) != OfficialCheckpointStatus.Ok || !OfficialRunSave.TryRestore(dto, catalog, out var run, out _)) return Array.Empty<(int, int, NodeKind, bool)>();
            var done = new HashSet<string>(result.VisitedNodeIds, StringComparer.Ordinal);
            return run.Map.Nodes.Select(n => (n.Floor, n.Position, n.Kind, done.Contains(n.Id))).ToArray();
        }

        private static OfficialFullRunResumeRecord CompareWithResumed(OfficialCoreSimulator simulator, IOfficialSimulationPolicy policy, OfficialSimResult original, Action<OfficialSimRequest> configure, string classId, long seed, Action<OfficialRunResumeProbe> configureProbe)
        {
            var request = Request(classId, seed, out _);
            configure?.Invoke(request);
            var probe = new OfficialRunResumeProbe();
            configureProbe?.Invoke(probe);
            var resumed = simulator.RunWithProgress(request, policy, out _, out _, probe);
            var diff = new List<string>(probe.Mismatches);
            // 도중에 멈춘 런을 끝까지 간 원본과 비교하면 뜻 없는 차이만 쌓인다. 멈춘 경계와 원인만 남긴다.
            if (probe.Failure != null)
                return new OfficialFullRunResumeRecord { ResumesByPhase = probe.ResumesByPhase, InterruptedBattles = probe.InterruptedBattles, InterruptedSpecialBattles = probe.InterruptedSpecialBattles, Differences = diff, StoppedAt = probe.Failure };
            void Same(string name, object a, object b) { if (!Equals(a, b)) diff.Add(name + ": " + a + " -> " + b); }
            Same("outcome", original.Outcome, resumed.Outcome);
            Same("endReason", original.EndReason, resumed.EndReason);
            Same("errorCode", original.ErrorCode, resumed.ErrorCode);
            Same("visitedNodes", string.Join(",", original.VisitedNodeIds), string.Join(",", resumed.VisitedNodeIds));
            Same("commandTrace", string.Join("\n", original.CommandTrace), string.Join("\n", resumed.CommandTrace));
            Same("hp", original.FinalHp, resumed.FinalHp);
            Same("gold", original.FinalGold, resumed.FinalGold);
            Same("deck", string.Join(",", original.FinalDeckCardIds), string.Join(",", resumed.FinalDeckCardIds));
            Same("relics", string.Join(",", original.FinalRelicIds), string.Join(",", resumed.FinalRelicIds));
            Same("battles", string.Join(",", original.Battles.Select(BattleKey)), string.Join(",", resumed.Battles.Select(BattleKey)));
            // 전투를 다시 열 때마다 새 세션 번호를 쓰는 것이 공식 계약이다 (RD-19 §3). 그 번호는 끈 횟수만큼만 늘어야 하고, 나머지는 모두 같아야 한다.
            Same("battleSessions", NextSession(original) + probe.InterruptedBattles + probe.InterruptedSpecialBattles, NextSession(resumed));
            Same("finalState", FinalState(original, false), FinalState(resumed, true));
            for (int i = 0; i < Math.Min(original.Battles.Count, resumed.Battles.Count); i++)
                Same("battleEvents#" + i.ToString(CultureInfo.InvariantCulture), Events(original.Battles[i], false), Events(resumed.Battles[i], true));
            return new OfficialFullRunResumeRecord { ResumesByPhase = probe.ResumesByPhase, InterruptedBattles = probe.InterruptedBattles, InterruptedSpecialBattles = probe.InterruptedSpecialBattles, Differences = diff };
        }

        private static readonly Regex SessionInKey = new Regex("(SIM-RUN-[A-Z]+--?\\d+(?:/B|#B|\\|S))(\\d+)", RegexOptions.CultureInvariant);

        private static int NextSession(OfficialSimResult result) =>
            OfficialRunSave.TryFromJson(result.FinalRunSnapshot?.OfficialSaveJson, out var dto, out _) ? dto.IdRegistry.NextBattleSessionSequence : -1;

        /// <summary>
        /// 이어 간 런은 모든 전투를 정확히 한 번씩 끄고 다시 열었으므로 n번째 전투의 세션 번호는 반드시 2n이다.
        /// 그 번호를 n으로 되돌린다. 홀수면 버린 세션의 기록이 저장에 남은 것이므로 표시를 남겨 차이로 드러낸다.
        /// </summary>
        private static string OriginalSession(string text) => text == null ? null : SessionInKey.Replace(text, m =>
        {
            int n = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            return m.Groups[1].Value + (n % 2 == 0 ? (n / 2).ToString(CultureInfo.InvariantCulture) : "discarded-" + m.Groups[2].Value);
        });

        private static string FinalState(OfficialSimResult result, bool resumed)
        {
            var root = JsonNode.Parse(result.FinalRunSnapshot?.OfficialSaveJson ?? "null");
            if (root == null) return "missing";
            root["IdRegistry"]["NextBattleSessionSequence"] = 0; // 위에서 끈 횟수와 따로 대조한다.
            var sb = new StringBuilder();
            Write(root, null);
            return OfficialStateComparer.ComputeSha256(sb.ToString());

            void Write(JsonNode node, string name)
            {
                if (node is JsonObject obj)
                {
                    sb.Append('{');
                    foreach (var p in obj) { sb.Append(p.Key).Append(':'); Write(p.Value, p.Key); sb.Append(','); }
                    sb.Append('}');
                }
                else if (node is JsonArray array)
                {
                    sb.Append('[');
                    // "…Keys"는 문자열 순으로 저장되는 집합이라 번호가 바뀌면 순서도 바뀐다. 덱·유물 같은 목록의 순서는 그대로 비교한다.
                    if (name != null && name.EndsWith("Keys", StringComparison.Ordinal))
                        sb.Append(string.Join(",", array.Select(Text).OrderBy(t => t, StringComparer.Ordinal)));
                    else
                        foreach (var item in array) { Write(item, null); sb.Append(','); }
                    sb.Append(']');
                }
                else sb.Append(Text(node));
            }

            string Text(JsonNode node) => node == null ? "null" : resumed ? OriginalSession(node.ToJsonString()) : node.ToJsonString();
        }

        private static string Events(OfficialSimBattleRecord battle, bool resumed)
        {
            var sb = new StringBuilder();
            foreach (var e in battle.EventLog.Events)
                sb.Append(string.Join("|", new object[]
                {
                    e.EventIndex, e.BatchIndex, e.JuSequence, e.Sequence, e.CauseSequence, e.RootSequence, e.Stage, e.Kind, e.Source, e.ActorEntitySequence, e.TargetEntitySequence,
                    e.CardInstanceId, e.DeltaValue, e.AfterValue, resumed ? OriginalSession(e.DetailCode) : e.DetailCode, e.IntentId, e.ResolutionReason, e.RemainingReserve
                })).Append('\n');
            return OfficialStateComparer.ComputeSha256(sb.ToString());
        }

        private static string BattleKey(OfficialSimBattleRecord b) => b.EncounterId + ":" + b.CoreOutcome + ":" + b.Turns + ":" + b.HpStart + ":" + b.HpEnd + ":" + b.BattleRngConsumed + ":" + b.EventCount;
    }
}
