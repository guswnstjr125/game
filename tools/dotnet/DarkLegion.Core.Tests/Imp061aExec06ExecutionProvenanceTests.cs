using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using DarkLegion.Sim;
using NUnit.Framework;

namespace DarkLegion.Core.Tests
{
    [TestFixture]
    [Category("IMP_061A")]
    [Category("IMP_061A_EXEC06")]
    public sealed partial class Imp061aExec06ExecutionProvenanceTests
    {
        private OfficialProductCatalog _catalog;
        private OfficialCoreSimulator _simulator;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            _catalog = DesignDataFiles.LoadOfficial();
            _simulator = new OfficialCoreSimulator(_catalog);
        }

        [Test]
        public void SV01_FullRunVictory_WithRealBattles_IsValid([Values(true, false)] bool boundaries)
        {
            var r = Imp061aFullRunFixture.Victory(_simulator, _catalog, 2026L, boundaries);
            var v = OfficialStateComparer.ValidateSimResult(r, requireBoundaryStates: boundaries);
            Assert.That(v.IsValid, Is.True, string.Join("\n", v.Issues));
            Assert.That(v.IsFullRunVictory, Is.True);
            Assert.That(v.UsageKind, Is.EqualTo(OfficialSimUsageKind.FullRun));
            TestContext.WriteLine($"SV01|battles={r.Battles.Count}|commands={r.CommandsExecuted}");
        }

        // ---------- 실행 헬퍼 ----------

        private static ScriptedCommandPolicy Script(string id, params Func<OfficialSimState, IReadOnlyList<OfficialSimCommand>, OfficialSimCommand>[] steps) =>
            new ScriptedCommandPolicy("test-exec06-" + id, steps);

        private static Func<OfficialSimState, IReadOnlyList<OfficialSimCommand>, OfficialSimCommand> Pick(OfficialSimCommandKind kind) =>
            (_, legal) => legal.First(c => c.Kind == kind);

        private OfficialSimResult Solo(IOfficialSimulationPolicy policy, Action<OfficialBattleSimRequest> edit = null)
        {
            var request = new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 2026L, BattleSeed = 2026 };
            edit?.Invoke(request);
            return _simulator.RunBattle(request, policy);
        }

        private OfficialSimResult Run(IOfficialSimulationPolicy policy, Action<OfficialSimRequest> edit = null)
        {
            var request = new OfficialSimRequest { ClassId = "NEC", Seed = 2026L, Scope = OfficialSimScope.UpToFloor, MaxFloor = 1 };
            edit?.Invoke(request);
            return _simulator.Run(request, policy);
        }

        private IOfficialSimulationPolicy Tempo() => OfficialStrategyPolicies.CreateTempo(_catalog);

        // ---------- 정상 대조군: 모든 종료 경로가 관측 ON·OFF에서 손상 없이 통과해야 변조 시험이 의미를 가진다 ----------

        private IEnumerable<(string Name, Func<bool, OfficialSimResult> Make, OfficialSimOutcome Outcome, OfficialSimUsageKind Usage)> Controls()
        {
            Func<OfficialSimState, IReadOnlyList<OfficialSimCommand>, OfficialSimCommand> forged = (_, __) => new OfficialSimCommand(OfficialSimCommandKind.PlayCard, "forged:exec06");
            var enter = Pick(OfficialSimCommandKind.EnterNode);
            var forfeit = Pick(OfficialSimCommandKind.Forfeit);
            yield return ("단독 승리", b => Solo(Tempo(), q => q.RecordBoundaryStates = b), OfficialSimOutcome.Victory, OfficialSimUsageKind.StandaloneBattle);
            yield return ("단독 패배", b => Solo(Script("solo-def"), q => q.RecordBoundaryStates = b), OfficialSimOutcome.Defeat, OfficialSimUsageKind.StandaloneBattle);
            yield return ("단독 기권", b => Solo(Script("solo-ff", forfeit), q => q.RecordBoundaryStates = b), OfficialSimOutcome.Forfeited, OfficialSimUsageKind.StandaloneBattle);
            yield return ("단독 턴 한도", b => Solo(Script("solo-turn"), q => { q.RecordBoundaryStates = b; q.MaxBattleTurnsSafetyLimit = 2; }), OfficialSimOutcome.Unfinished, OfficialSimUsageKind.TechnicalIncompletion);
            yield return ("단독 불법", b => Solo(Script("solo-ill", forged), q => q.RecordBoundaryStates = b), OfficialSimOutcome.IllegalCommand, OfficialSimUsageKind.IllegalCommandDiagnostic);
            yield return ("1층 완료", b => Run(Tempo(), q => q.RecordBoundaryStates = b), OfficialSimOutcome.ScopeCompleted, OfficialSimUsageKind.ScopedRun);
            yield return ("1층 범위 패배", b => Run(Script("run-def"), q => q.RecordBoundaryStates = b), OfficialSimOutcome.Defeat, OfficialSimUsageKind.ScopedRun);
            yield return ("맵 기권", b => Run(Script("map-ff", forfeit), q => { q.RecordBoundaryStates = b; q.Scope = OfficialSimScope.FullRun; q.MaxFloor = 5; }), OfficialSimOutcome.Forfeited, OfficialSimUsageKind.FullRun);
            yield return ("런 전투 중 기권", b => Run(Script("battle-ff", enter, forfeit), q => { q.RecordBoundaryStates = b; q.Scope = OfficialSimScope.FullRun; q.MaxFloor = 5; }), OfficialSimOutcome.Forfeited, OfficialSimUsageKind.FullRun);
            yield return ("런 명령 한도", b => Run(Tempo(), q => { q.RecordBoundaryStates = b; q.MaxRunCommandsSafetyLimit = 3; }), OfficialSimOutcome.Unfinished, OfficialSimUsageKind.TechnicalIncompletion);
            yield return ("런 전투 턴 한도", b => Run(Script("run-turn"), q => { q.RecordBoundaryStates = b; q.MaxBattleTurnsSafetyLimit = 2; }), OfficialSimOutcome.Unfinished, OfficialSimUsageKind.TechnicalIncompletion);
            yield return ("런 불법", b => Run(Script("run-ill", forged), q => q.RecordBoundaryStates = b), OfficialSimOutcome.IllegalCommand, OfficialSimUsageKind.IllegalCommandDiagnostic);
            yield return ("런 전투 중 불법", b => Run(Script("run-bill", enter, forged), q => q.RecordBoundaryStates = b), OfficialSimOutcome.IllegalCommand, OfficialSimUsageKind.IllegalCommandDiagnostic);
            yield return ("저장 실패 2회차", b => Run(Tempo(), q => { q.RecordBoundaryStates = b; q.MemoryFileSystem = new SimMemoryFileSystem { ShouldFailWrite = (_, c) => c >= 2 }; }), OfficialSimOutcome.SimulationError, OfficialSimUsageKind.ErrorDiagnostic);
            yield return ("저장 실패 4회차", b => Run(Tempo(), q => { q.RecordBoundaryStates = b; q.MemoryFileSystem = new SimMemoryFileSystem { ShouldFailWrite = (_, c) => c >= 4 }; }), OfficialSimOutcome.SimulationError, OfficialSimUsageKind.ErrorDiagnostic);
        }

        [Test]
        public void Controls_EveryTerminationPath_IsStructurallyValidAndClassified_WithObservationOnAndOff()
        {
            var failures = new List<string>();
            foreach (var (name, make, outcome, usage) in Controls())
            {
                foreach (bool boundaries in new[] { true, false })
                {
                    var r = make(boundaries);
                    var v = OfficialStateComparer.ValidateSimResult(r, boundaries, allowErrorOrIllegalTermination: true);
                    bool diagnostic = usage == OfficialSimUsageKind.ErrorDiagnostic || usage == OfficialSimUsageKind.IllegalCommandDiagnostic;
                    if (r.Outcome != outcome || !v.IsStructurallyValid || v.IsValid == diagnostic || v.IsNormalStatsEligible == diagnostic || v.UsageKind != usage || v.IsFullRunVictory)
                        failures.Add($"{name}/관측={boundaries}: outcome={r.Outcome}({r.EndReason}) usage={v.UsageKind} status={v.Status} issues=[{string.Join("; ", v.Issues)}]");
                }
            }
            Assert.That(failures, Is.Empty, string.Join("\n", failures));
        }
    }
}
