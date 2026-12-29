using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DarkLegion.Core;
using DarkLegion.Sim;
using NUnit.Framework;
using static DarkLegion.Core.Tests.Imp061aRecordForge;

namespace DarkLegion.Core.Tests
{
    /// <summary>PM-F05-03 — 공개 필드 계약표의 약속을 필드마다 실제 변조로 확인한다.</summary>
    public sealed partial class Imp061aExec06ExecutionProvenanceTests
    {
        private static readonly Type[] SchemaRoots =
        {
            typeof(OfficialSimResult), typeof(OfficialSimRequest), typeof(OfficialBattleSimRequest), typeof(OfficialSimComparisonResult),
            typeof(OfficialStateComparisonResult), typeof(OfficialEventLogComparisonResult), typeof(OfficialBoundaryTraceComparisonResult), typeof(OfficialRecordValidationResult)
        };

        /// <summary>결과·요청·판정 타입에서 프로퍼티로 닿는 Sim 타입 전체. 새 기록 타입이 생기면 자동으로 들어온다.</summary>
        private static List<Type> ReachableTypes()
        {
            var found = new List<Type>();
            var queue = new Queue<Type>(SchemaRoots);
            while (queue.Count > 0)
            {
                var t = queue.Dequeue();
                if (found.Contains(t)) continue;
                found.Add(t);
                foreach (var p in t.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                {
                    var types = p.PropertyType.IsGenericType ? p.PropertyType.GetGenericArguments() : new[] { p.PropertyType };
                    foreach (var n in types.Where(x => x.IsClass && x.Namespace == typeof(OfficialSimResult).Namespace && x != typeof(SimMemoryFileSystem))) queue.Enqueue(n);
                }
            }
            return found;
        }

        [Test]
        public void FieldContract_ClassifiesEveryReachablePublicField_Once()
        {
            var issues = Imp061aPublicFieldContract.Audit(Imp061aPublicFieldContract.Types, ReachableTypes(), VerdictAssertions().Keys.ToHashSet());
            Assert.That(issues, Is.Empty, string.Join("\n", issues));
            int fields = Imp061aPublicFieldContract.Types.Sum(t => t.Type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Length);
            TestContext.WriteLine($"FIELD_CONTRACT|types={Imp061aPublicFieldContract.Types.Length}|fields={fields}|unclassified=0");

            // 제출용 필드 매트릭스는 이 출력에서 그대로 만든다.
            foreach (var t in Imp061aPublicFieldContract.Types)
            {
                TestContext.WriteLine($"TYPE|{t.Type.Name}|{t.Creation}|{t.Lifecycle}|{t.Downstream}");
                foreach (var r in Imp061aPublicFieldContract.Parse(t.Type.Name, t.Rows))
                    TestContext.WriteLine($"ROW|{r.Type}|{r.Field}|{TypeName(t.Type.GetProperty(r.Field).PropertyType)}|{r.Kind}|{r.Meaning}|{r.Authority}|{r.Range}|{r.Check}|{r.Code}|{r.Reason}");
            }
        }

        private static string TypeName(Type t)
        {
            var core = Nullable.GetUnderlyingType(t);
            if (core != null) return TypeName(core) + "?";
            return t.IsGenericType ? t.Name.Split('`')[0] + "<" + string.Join(", ", t.GetGenericArguments().Select(TypeName)) + ">" : t.Name;
        }

        private sealed class AuditSample
        {
            public int Source { get; }
            public int Summary { get; }
        }

        [Test]
        public void FieldContract_AuditItself_ReportsEachKindOfHole()
        {
            const string good = "Source|원본|원본 값|실행 루프|0 이상|S:X\nSummary|요약|요약 값|Source|0 이상|S:Y";
            List<string> Audit(string rows, Type required = null, string creation = "실행 중", int copies = 1) =>
                Imp061aPublicFieldContract.Audit(
                    Enumerable.Repeat(new Imp061aPublicFieldContract.TypeInfo { Type = typeof(AuditSample), Creation = creation, Lifecycle = "시험", Downstream = "시험", Rows = rows }, copies),
                    new[] { typeof(AuditSample), required }.Where(x => x != null), new HashSet<string>());
            Assert.That(Audit(good), Is.Empty, "정상 표는 통과해야 한다");
            void Reports(List<string> issues, string expected) => Assert.That(issues, Is.EqualTo(new[] { expected }));
            Reports(Audit(good.Split('\n')[0]), "UnclassifiedField:AuditSample.Summary");
            Reports(Audit(good + "\n" + good.Split('\n')[0]), "DuplicateField:AuditSample.Source");
            Reports(Audit(good + "\nGone|원본|없는 값|실행 루프|0 이상|S:X"), "UnknownField:AuditSample.Gone");
            Reports(Audit(good.Replace("|Source|0 이상|S:Y", "||0 이상|S:Y")), "MissingAuthority:AuditSample.Summary");
            Reports(Audit(good.Replace("S:Y", "")), "MissingCheck:AuditSample.Summary");
            Reports(Audit(good.Replace("S:Y", "S:")), "MissingDiagnosticCode:AuditSample.Summary");
            Reports(Audit(good.Replace("S:Y", "O:Y:")), "MissingReason:AuditSample.Summary");
            Reports(Audit(good.Replace("S:Y", "V")), "MissingAssertion:AuditSample.Summary");
            Reports(Audit(good.Replace("|요약|", "|기타|")), "UnknownKind:AuditSample.Summary");
            Reports(Audit(good.Replace("요약 값", "")), "MissingMeaning:AuditSample.Summary");
            Reports(Audit(good, creation: ""), "MissingTypeContract:AuditSample");
            Reports(Audit(good, required: typeof(OfficialSimResult)), "UnclassifiedType:OfficialSimResult");
            Reports(Audit(good, copies: 2), "DuplicateType:AuditSample");
        }

        private List<(string Label, OfficialSimResult Result)> SweepControls() => new List<(string, OfficialSimResult)>
        {
            ("런", MixedFloor(true)),
            ("단독", Solo(MixedAttacks("sweep-solo"), q => q.RecordBoundaryStates = true)),
            ("한도", Capped(OfficialSafetyCapKind.BattleTurn, true, true))
        };

        [Test]
        public void FieldContract_EveryStoredField_ReactsToTamperingAsDeclared()
        {
            var controls = SweepControls();
            foreach (var (label, r) in controls)
                Assert.That(OfficialStateComparer.ValidateSimResult(r, true).IsValid, Is.True, label);

            var failures = new List<string>();
            var output = new List<string>();
            foreach (var slot in Imp061aFieldSweep.Slots)
            {
                var info = Imp061aPublicFieldContract.Types.Single(t => t.Type == slot.Type);
                foreach (var row in Imp061aPublicFieldContract.Parse(slot.Type.Name, info.Rows).Where(r => r.Check != "V"))
                {
                    string id = row.Type + "." + row.Field;
                    var p = slot.Type.GetProperty(row.Field);
                    var jobs = controls.SelectMany(g => slot.Indices(g.Result).Where(i => slot.Get(g.Result, i) != null)
                        .Select(i => (g, i, forged: Imp061aFieldSweep.Other(p.PropertyType, p.GetValue(slot.Get(g.Result, i)))))).Where(x => x.forged != null).ToList();
                    if (jobs.Count == 0) { failures.Add(id + ": 바꿔 본 위치가 없다"); continue; }
                    var rs = jobs.AsParallel().WithDegreeOfParallelism(Math.Min(8, Environment.ProcessorCount))
                        .Select(j => Imp061aFieldSweep.Measure(j.g.Result, j.g.Label, slot, j.i, p, j.forged, true)).ToList();
                    int single = rs.Count(x => x.SingleRejected), both = rs.Count(x => x.BothSidesRejected), one = rs.Count(x => x.OneSideRejected);
                    bool coded = rs.Any(x => x.Codes.Any(c => c.Contains(row.Code)));
                    if (one != rs.Count) failures.Add($"{id}: 한쪽 변조를 놓침 {rs.First(x => !x.OneSideRejected).Where}");
                    if (row.Check == "S" && (single != rs.Count || both != rs.Count)) failures.Add($"{id}: 단독 {single}/{rs.Count} 양측 {both}/{rs.Count} 놓친 위치 {rs.FirstOrDefault(x => !x.SingleRejected)?.Where}");
                    if (row.Check == "P" && (single == 0 || single == rs.Count)) failures.Add($"{id}: 일부 검증이라 적었지만 실제는 {single}/{rs.Count}");
                    if (row.Check != "O" && !coded) failures.Add($"{id}: 진단 '{row.Code}' 없음, 실제 [{string.Join("; ", rs.SelectMany(x => x.Codes).Distinct().Take(4))}]");
                    if (row.Check == "O") coded = OriginRejects(controls[0].Result, row.Field, failures, id);
                    output.Add($"FIELD|{id}|{rs.Count}|{single}|{one}|{both}|{coded}");
                }
            }
            foreach (var line in output) TestContext.WriteLine(line);
            Assert.That(failures, Is.Empty, string.Join("\n", failures));
        }

        /// <summary>닿지 않은 한도를 양쪽에서 똑같이 위조해도 원본 요청과 대조하면 드러난다.</summary>
        private bool OriginRejects(OfficialSimResult good, string field, List<string> failures, string id)
        {
            var request = new OfficialSimRequest { ClassId = "NEC", Seed = 2026L, Scope = OfficialSimScope.UpToFloor, MaxFloor = 1, RecordBoundaryStates = true };
            var policy = MixedAttacks("mixed");
            var clean = OfficialStateComparer.ValidateSimResultAgainstRequest(good, request, policy, _catalog);
            var p = typeof(OfficialAppliedExecutionSettings).GetProperty(field);
            var forged = Clone(good);
            forged.AppliedSettings = With(good.AppliedSettings, (field, (int)p.GetValue(good.AppliedSettings) + 1));
            var bad = OfficialStateComparer.ValidateSimResultAgainstRequest(forged, request, policy, _catalog);
            bool ok = clean.IsValid && !bad.IsValid && bad.Issues.Count == 1 && bad.Issues[0].StartsWith("AppliedSettingsMismatchRequest." + field + ":", StringComparison.Ordinal);
            if (!ok) failures.Add($"{id}: 원본 대조 실패 정상=[{string.Join(";", clean.Issues)}] 변조=[{string.Join(";", bad.Issues)}]");
            return ok;
        }

        [Test]
        public void FieldContract_EveryRequestField_IsBoundToTheResult()
        {
            var runRequest = new OfficialSimRequest { ClassId = "NEC", Seed = 2026L, Scope = OfficialSimScope.UpToFloor, MaxFloor = 1 };
            var soloRequest = new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 2026L, BattleSeed = 2026 };
            var policy = Tempo();
            var run = _simulator.Run(runRequest, policy);
            var solo = _simulator.RunBattle(soloRequest, policy);
            Assert.That(OfficialStateComparer.ValidateSimResultAgainstRequest(run, runRequest, policy, _catalog).Issues, Is.Empty);
            Assert.That(OfficialStateComparer.ValidateSimResultAgainstRequest(solo, soloRequest, policy, _catalog).Issues, Is.Empty);
            Assert.That(OfficialStateComparer.ValidateSimResultAgainstRequest(run, runRequest, OfficialStrategyPolicies.CreateSurvive(_catalog), _catalog).Issues
                .Any(x => x.StartsWith("AppliedSettingsMismatchRequest.PolicyId:", StringComparison.Ordinal)), Is.True);

            foreach (var type in new[] { typeof(OfficialSimRequest), typeof(OfficialBattleSimRequest) })
            {
                foreach (var row in Imp061aPublicFieldContract.Parse(type.Name, Imp061aPublicFieldContract.Types.Single(t => t.Type == type).Rows).Where(r => r.Check == "R"))
                {
                    var p = type.GetProperty(row.Field);
                    OfficialRecordValidationResult v;
                    if (type == typeof(OfficialSimRequest))
                        v = OfficialStateComparer.ValidateSimResultAgainstRequest(run, With(runRequest, (row.Field, Imp061aFieldSweep.Other(p.PropertyType, p.GetValue(runRequest)))), policy, _catalog);
                    else
                        v = OfficialStateComparer.ValidateSimResultAgainstRequest(solo, With(soloRequest, (row.Field, Imp061aFieldSweep.Other(p.PropertyType, p.GetValue(soloRequest)))), policy, _catalog);
                    Assert.That(v.Issues.Any(x => x.StartsWith("AppliedSettingsMismatchRequest." + row.Code + ":", StringComparison.Ordinal)), Is.True, $"{type.Name}.{row.Field}: [{string.Join("; ", v.Issues)}]");
                    TestContext.WriteLine($"FIELD|{type.Name}.{row.Field}|1|-|-|-|True");
                }
            }
        }

        [Test]
        public void Origin_WrongEncounterForTheMapSlot_IsRejectedByTheOfficialCatalog()
        {
            var request = new OfficialSimRequest { ClassId = "NEC", Seed = 2026L, Scope = OfficialSimScope.UpToFloor, MaxFloor = 1 };
            var run = _simulator.Run(request, Tempo());
            var forged = Clone(run);
            int enter = forged.CommandExecutions.First(x => x.OpenedBattleIndex == 0).CommandIndex;
            EditCommand(forged, enter, ("OpenedEncounterId", "ENC.F1.N2"));
            forged.Battles[0].EncounterId = "ENC.F1.N2";
            var v = OfficialStateComparer.ValidateSimResultAgainstRequest(forged, request, Tempo(), _catalog);
            Assert.That(v.Issues.Single(), Does.StartWith("Battle[0]EncounterIdMismatchCatalog"));
        }

        [Test]
        public void FieldContract_SwappedValidRecords_AreRejected()
        {
            // 지우는 대신 다른 자리의 멀쩡한 기록으로 바꿔 끼운다.
            var r = MixedFloor(true);
            var other = _simulator.Run(new OfficialSimRequest { ClassId = "NEC", Seed = 2027L, Scope = OfficialSimScope.UpToFloor, MaxFloor = 1, RecordBoundaryStates = true }, MixedAttacks("mixed"));
            void Reject(Action<OfficialSimResult> t, string code, string label) => AssertRejected(r, t, code, label, requireBoundaries: true);
            Reject(x => x.FinalRunSnapshot = other.FinalRunSnapshot, "FinalStateHashMismatchRunSnapshot", "다른 런의 최종 상태");
            Reject(x => { x.FinalRunSnapshot = other.FinalRunSnapshot; x.FinalStateHash = other.FinalStateHash; }, "SeedMismatchRunSnapshot", "지문까지 맞춘 다른 런의 상태");
            Reject(x => x.AppliedSettings = other.AppliedSettings, "AppliedSettingsMismatchResult.Seed", "다른 런의 설정");
            Reject(x => x.Battles[0].FinalBattleSnapshot = r.Battles[0].InitialBattleSnapshot, "FinalStateHashMismatchSnapshot", "시작 상태를 최종으로");
            Reject(x => x.Battles[0].InitialBattleSnapshot = r.Battles[0].FinalBattleSnapshot, "Boundary:", "최종 상태를 시작으로");
            Reject(x => x.Battles[0].EventLog = r.Battles[1].EventLog, "SessionSequenceMismatchRegistryOrder", "다른 전투의 이벤트");
            Reject(x => x.Battles[0].Termination = r.Battles[1].Termination, "TerminationOriginMismatch", "다른 전투의 종료 근거");
            Reject(x => (x.Battles[0], x.Battles[1]) = (x.Battles[1], x.Battles[0]), "SessionSequenceMismatchRegistryOrder", "전투 순서 교환");
        }

        // ---------- 판정 타입: 필드마다 정상·손상·오류에서 기대값을 단언한다 ----------

        private Dictionary<string, Func<bool>> _verdicts;

        private Dictionary<string, Func<bool>> VerdictAssertions()
        {
            if (_verdicts != null) return _verdicts;
            var map = new Dictionary<string, Func<bool>>();
            void Add<T>(string field, Func<bool> check) => map.Add(typeof(T).Name + "." + field, check);

            var run = new Lazy<OfficialSimResult>(() => MixedFloor(true));
            var runOff = new Lazy<OfficialSimResult>(() => MixedFloor(false));
            var win = new Lazy<OfficialSimResult>(() => Solo(Tempo(), q => q.RecordBoundaryStates = true));
            var full = new Lazy<OfficialSimResult>(() => Imp061aFullRunFixture.Victory(_simulator, _catalog, 2026L));
            var error = new Lazy<OfficialSimResult>(() => Run(Tempo(), q => { q.RecordBoundaryStates = true; q.MemoryFileSystem = new SimMemoryFileSystem { ShouldFailWrite = (_, c) => c >= 2 }; }));
            var cap = new Lazy<OfficialSimResult>(() => Capped(OfficialSafetyCapKind.BattleTurn, true, true));
            var broken = new Lazy<OfficialSimResult>(() => { var x = Clone(run.Value); x.FinalGold++; return x; });
            var lost = new Lazy<OfficialSimResult>(() => { var x = Clone(run.Value); x.FinalRunSnapshot = null; return x; });

            OfficialSimValidationResult V(Lazy<OfficialSimResult> r, bool boundaries = true, bool diagnostic = true) => OfficialStateComparer.ValidateSimResult(r.Value, boundaries, diagnostic);
            Add<OfficialSimValidationResult>("Status", () => V(run).Status == OfficialRecordValidationStatus.Valid && V(broken).Status == OfficialRecordValidationStatus.InvalidStructure
                && V(error).Status == OfficialRecordValidationStatus.ExecutionError && V(runOff).Status == OfficialRecordValidationStatus.RecordingDisabled && V(lost).Status == OfficialRecordValidationStatus.MissingRequiredRecord);
            Add<OfficialSimValidationResult>("TerminationKind", () => V(run).TerminationKind == OfficialSimTerminationKind.NormalScopeCompleted && V(cap).TerminationKind == OfficialSimTerminationKind.NormalUnfinished && V(error).TerminationKind == OfficialSimTerminationKind.SimulationError);
            Add<OfficialSimValidationResult>("IsValid", () => V(run).IsValid && !V(broken).IsValid && !V(error).IsValid && !V(runOff).IsValid && V(runOff, false).IsValid);
            Add<OfficialSimValidationResult>("IsNormalExecution", () => V(run).IsNormalExecution && V(broken).IsNormalExecution && !V(error).IsNormalExecution);
            Add<OfficialSimValidationResult>("IsStructurallyValid", () => V(run).IsStructurallyValid && !V(broken).IsStructurallyValid && V(error).IsStructurallyValid && !V(error, diagnostic: false).IsStructurallyValid);
            Add<OfficialSimValidationResult>("IsFullRunVictory", () => V(full, false).IsFullRunVictory && !V(win).IsFullRunVictory && !V(run).IsFullRunVictory && !V(full).IsFullRunVictory);
            Add<OfficialSimValidationResult>("IsStandaloneBattleVictory", () => V(win).IsStandaloneBattleVictory && !V(full, false).IsStandaloneBattleVictory && !V(cap).IsStandaloneBattleVictory);
            Add<OfficialSimValidationResult>("IsNormalStatsEligible", () => V(run).IsNormalStatsEligible && V(cap).IsNormalStatsEligible && !V(broken).IsNormalStatsEligible && !V(error).IsNormalStatsEligible);
            Add<OfficialSimValidationResult>("UsageKind", () => V(run).UsageKind == OfficialSimUsageKind.ScopedRun && V(full, false).UsageKind == OfficialSimUsageKind.FullRun && V(win).UsageKind == OfficialSimUsageKind.StandaloneBattle
                && V(cap).UsageKind == OfficialSimUsageKind.TechnicalIncompletion && V(error).UsageKind == OfficialSimUsageKind.ErrorDiagnostic && V(broken).UsageKind == OfficialSimUsageKind.Rejected && V(runOff).UsageKind == OfficialSimUsageKind.Rejected);
            Add<OfficialSimValidationResult>("IsRecordingActive", () => V(run).IsRecordingActive && !V(runOff, false).IsRecordingActive);
            Add<OfficialSimValidationResult>("IsComparable", () => V(run).IsComparable && V(broken).IsComparable && !V(lost).IsComparable);
            Add<OfficialSimValidationResult>("Issues", () => V(run).Issues.Count == 0 && V(broken).Issues.Any(x => x.StartsWith("FinalGoldMismatchRunSnapshot", StringComparison.Ordinal)));

            OfficialSimComparisonResult C(Lazy<OfficialSimResult> a, Lazy<OfficialSimResult> b) => OfficialStateComparer.CompareSimResults(a.Value, b.Value);
            OfficialSimComparisonResult D(Lazy<OfficialSimResult> a, Lazy<OfficialSimResult> b) => OfficialStateComparer.CompareSimResultsForDiagnostics(a.Value, b.Value);
            Add<OfficialSimComparisonResult>("Mode", () => C(run, run).Mode == OfficialSimComparisonMode.NormalReproducibility && D(run, run).Mode == OfficialSimComparisonMode.Diagnostic);
            Add<OfficialSimComparisonResult>("IsComparable", () => C(run, run).IsComparable && !C(run, lost).IsComparable);
            Add<OfficialSimComparisonResult>("IsNormalReproducibilityPass", () => C(run, run).IsNormalReproducibilityPass && !D(run, run).IsNormalReproducibilityPass && !C(broken, broken).IsNormalReproducibilityPass && !C(error, error).IsNormalReproducibilityPass);
            Add<OfficialSimComparisonResult>("IsDiagnosticEquivalent", () => D(error, error).IsDiagnosticEquivalent && !D(broken, broken).IsDiagnosticEquivalent && !D(run, win).IsDiagnosticEquivalent);
            Add<OfficialSimComparisonResult>("IsEquivalent", () => C(run, run).IsEquivalent && !C(run, broken).IsEquivalent && !C(broken, broken).IsEquivalent);
            Add<OfficialSimComparisonResult>("ValidationA", () => !C(broken, run).ValidationA.IsValid && C(broken, run).ValidationB.IsValid);
            Add<OfficialSimComparisonResult>("ValidationB", () => C(run, broken).ValidationA.IsValid && !C(run, broken).ValidationB.IsValid);
            Add<OfficialSimComparisonResult>("Differences", () => C(run, run).Differences.Count == 0 && C(run, broken).Differences.Any(x => x.StartsWith("FinalGold:", StringComparison.Ordinal)));

            OfficialStateComparisonResult S(int a, int b) => OfficialStateComparer.CompareBattle(run.Value.Battles[a].FinalBattleSnapshot, b < 0 ? null : run.Value.Battles[b].FinalBattleSnapshot);
            Add<OfficialStateComparisonResult>("IsEquivalent", () => S(0, 0).IsEquivalent && !S(0, 1).IsEquivalent && !S(0, -1).IsEquivalent);
            Add<OfficialStateComparisonResult>("IsComparable", () => S(0, 1).IsComparable && !S(0, -1).IsComparable);
            Add<OfficialStateComparisonResult>("Differences", () => S(0, 0).Differences.Count == 0 && S(0, 1).Differences.Count > 0 && S(0, -1).Differences.Count > 0);
            Add<OfficialStateComparisonResult>("SummaryHashA", () => S(0, 1).SummaryHashA == run.Value.Battles[0].FinalStateHash);
            Add<OfficialStateComparisonResult>("SummaryHashB", () => S(0, 1).SummaryHashB == run.Value.Battles[1].FinalStateHash);

            OfficialEventLogComparisonResult E(int a, int b) => OfficialStateComparer.CompareEventLogs(run.Value.Battles[a].EventLog, b < 0 ? null : run.Value.Battles[b].EventLog);
            Add<OfficialEventLogComparisonResult>("IsComparable", () => E(0, 1).IsComparable && !E(0, -1).IsComparable);
            Add<OfficialEventLogComparisonResult>("IsEquivalent", () => E(0, 0).IsEquivalent && !E(0, 1).IsEquivalent && !E(0, -1).IsEquivalent);
            Add<OfficialEventLogComparisonResult>("EventCountA", () => E(0, 1).EventCountA == run.Value.Battles[0].EventCount);
            Add<OfficialEventLogComparisonResult>("EventCountB", () => E(0, 1).EventCountB == run.Value.Battles[1].EventCount && E(0, -1).EventCountB == -1);
            Add<OfficialEventLogComparisonResult>("Differences", () => E(0, 0).Differences.Count == 0 && E(0, 1).Differences.Count > 0);

            var damaged = new Lazy<List<OfficialBoundaryStateRecord>>(() => { var x = run.Value.BoundaryStates.ToList(); x[3] = With(x[3], ("IsComparable", false), ("UncomparableReason", "시험")); return x; });
            OfficialBoundaryTraceComparisonResult B(IReadOnlyList<OfficialBoundaryStateRecord> a, IReadOnlyList<OfficialBoundaryStateRecord> b) => OfficialStateComparer.CompareBoundaryStates(a, b, run.Value.CommandsExecuted, run.Value.CommandsExecuted,
                run.Value.Battles.Count, run.Value.Battles.Count, run.Value.ExecutedCommands, run.Value.ExecutedCommands, false, run.Value.Outcome, run.Value.Outcome);
            Add<OfficialBoundaryTraceComparisonResult>("IsComparable", () => B(run.Value.BoundaryStates, run.Value.BoundaryStates).IsComparable && !B(run.Value.BoundaryStates, damaged.Value).IsComparable);
            Add<OfficialBoundaryTraceComparisonResult>("IsEquivalent", () => B(run.Value.BoundaryStates, run.Value.BoundaryStates).IsEquivalent && !B(run.Value.BoundaryStates, run.Value.BoundaryStates.Skip(1).ToList()).IsEquivalent);
            Add<OfficialBoundaryTraceComparisonResult>("CountA", () => B(run.Value.BoundaryStates, damaged.Value).CountA == run.Value.BoundaryStates.Count);
            Add<OfficialBoundaryTraceComparisonResult>("CountB", () => B(run.Value.BoundaryStates, run.Value.BoundaryStates.Skip(1).ToList()).CountB == run.Value.BoundaryStates.Count - 1);
            Add<OfficialBoundaryTraceComparisonResult>("UncomparableCountA", () => B(damaged.Value, run.Value.BoundaryStates).UncomparableCountA == 1 && B(run.Value.BoundaryStates, damaged.Value).UncomparableCountA == 0);
            Add<OfficialBoundaryTraceComparisonResult>("UncomparableCountB", () => B(run.Value.BoundaryStates, damaged.Value).UncomparableCountB == 1);
            Add<OfficialBoundaryTraceComparisonResult>("Differences", () => B(run.Value.BoundaryStates, run.Value.BoundaryStates).Differences.Count == 0 && B(run.Value.BoundaryStates, damaged.Value).Differences.Count > 0);

            OfficialRecordValidationResult L(bool ok) => OfficialStateComparer.ValidateEventLog(ok ? run.Value.Battles[0].EventLog : With(run.Value.Battles[0].EventLog, ("SourceEventCount", 0)));
            Add<OfficialRecordValidationResult>("Status", () => L(true).Status == OfficialRecordValidationStatus.Valid && L(false).Status == OfficialRecordValidationStatus.InvalidStructure);
            Add<OfficialRecordValidationResult>("IsValid", () => L(true).IsValid && !L(false).IsValid);
            Add<OfficialRecordValidationResult>("IsComparable", () => L(false).IsComparable && !OfficialStateComparer.ValidateEventLog(null).IsComparable);
            Add<OfficialRecordValidationResult>("Issues", () => L(true).Issues.Count == 0 && L(false).Issues.Single().StartsWith("SourceEventCountMismatch", StringComparison.Ordinal));

            Add<OfficialBattleEventBatchRecord>("RngConsumedDelta", () => run.Value.Battles.All(x => x.EventLog.Batches.All(j => j.RngConsumedDelta == j.RngConsumedEnd - j.RngConsumedStart))
                && run.Value.Battles.Any(x => x.EventLog.Batches.Any(j => j.RngConsumedDelta > 0)));
            Add<OfficialSimRequest>("MemoryFileSystem", () => error.Value.ErrorCode == "CHECKPOINT_SAVE_FAILED" && string.IsNullOrEmpty(run.Value.ErrorCode));
            return _verdicts = map;
        }

        [Test]
        public void FieldContract_EveryVerdictField_AnswersCorrectlyForGoodBrokenAndErrorResults()
        {
            var failed = new List<string>();
            foreach (var kv in VerdictAssertions())
            {
                if (!kv.Value()) failed.Add(kv.Key);
                else TestContext.WriteLine($"FIELD|{kv.Key}|1|-|-|-|True");
            }
            Assert.That(failed, Is.Empty);
        }
    }
}
