using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using DarkLegion.Sim;
using NUnit.Framework;

namespace DarkLegion.Core.Tests
{
    /// <summary>
    /// 전체 런 승리 정상 대조군 (IMP-061A EXEC-06 §21). 공식 세션을 시작한 뒤 시작 체력만 시험이 준비하고,
    /// 나머지는 <see cref="OfficialCoreSimulator.Run"/>과 같은 실행 경로로 45노드를 모두 진행한다.
    /// 전투·명령·정산 기록은 실제 실행 결과지만, 시작 체력을 준비했으므로 자연 봇의 5층 완주 증거가 아니다.
    /// </summary>
    internal static class Imp061aFullRunFixture
    {
        private const string ClassId = "NEC";
        private const int PreparedHp = 1_000_000;

        public static OfficialSimResult Victory(OfficialCoreSimulator simulator, OfficialProductCatalog catalog, long seed, bool recordBoundaries = false)
        {
            var result = Drive(simulator, catalog, Request(seed, recordBoundaries), out var checkpoint);
            Assert.That(result.Outcome, Is.EqualTo(OfficialSimOutcome.Victory), result.EndReason + " " + result.ErrorDetail + " @" + result.FinalNodeId);
            Assert.That(checkpoint.Phase, Is.EqualTo(OfficialRunSavePhase.SettlementPending));
            Assert.That(result.Battles, Is.Not.Empty, "완주 대조군은 실제 전투 기록을 가져야 한다");
            return result;
        }

        /// <summary>마지막 보스 칸에 들어가기 직전에 멈춘 실제 기록에 전체 런 승리를 덧씌운 손상 결과 (SV14·SV15).</summary>
        public static OfficialSimResult VictoryClaimWithoutFinalNode(OfficialCoreSimulator simulator, OfficialProductCatalog catalog, long seed)
        {
            var full = Victory(simulator, catalog, seed);
            string finalNode = RunState.NodeId(RunMapLayout.FloorCount, RunMap.NodesPerFloor);
            int commandsBeforeFinal = full.CommandExecutions.Where(x => x.BattleIndex < 0).TakeWhile(x => x.NodeId != finalNode).Count();
            var request = Request(seed, false);
            request.MaxRunCommandsSafetyLimit = commandsBeforeFinal;
            var result = Drive(simulator, catalog, request, out var checkpoint);
            Assert.That(result.Outcome, Is.EqualTo(OfficialSimOutcome.Unfinished));
            Assert.That(result.FinalNodeId, Is.EqualTo(finalNode));
            Assert.That(OfficialStateComparer.ValidateSimResult(result, requireBoundaryStates: false).IsValid, Is.True, "덧씌우기 전에는 정상 결과여야 한다");

            result.Outcome = OfficialSimOutcome.Victory;
            result.Classification = OfficialCoreSimulator.ClassificationOf(OfficialSimOutcome.Victory);
            result.EndReason = "OfficialRunVictory";
            result.FinalRunSnapshot = OfficialStateComparer.CaptureRun(checkpoint.Run, checkpoint.Phase, result.Outcome, result.EndReason);
            result.FinalStateHash = result.FinalRunSnapshot.SummaryHash;
            return result;
        }

        private static OfficialSimRequest Request(long seed, bool recordBoundaries) => new OfficialSimRequest
        {
            ClassId = ClassId,
            Seed = seed,
            Scope = OfficialSimScope.FullRun,
            MaxFloor = 5,
            RecordBoundaryStates = recordBoundaries
        };

        private static OfficialSimResult Drive(OfficialCoreSimulator simulator, OfficialProductCatalog catalog, OfficialSimRequest request, out OfficialRunCheckpointSession checkpoint)
        {
            var store = new OfficialRunCheckpointStore("mem://sv01-fixture", new SimMemoryFileSystem());
            var eventData = new GameDataLoadResult();
            var status = OfficialRunCheckpointSession.TryStartNew(
                store,
                catalog,
                OfficialCoreSimulator.FullRunId(request.ClassId, request.Seed),
                request.Seed,
                request.ClassId,
                RunStartProfile.FromMeta(MetaSaveDTO.New()),
                out checkpoint,
                eventData);
            Assert.That(status, Is.EqualTo(OfficialCheckpointStatus.Ok));
            var run = checkpoint.Run;
            run.BaseMaxHp = run.MaxHp = run.LastComputedMaxHp = run.CurrentHp = PreparedHp;

            var policy = new FixturePolicy(OfficialStrategyPolicies.CreateTempo(catalog));
            var settings = OfficialAppliedExecutionSettings.ForRun(request, policy, catalog.ContentFingerprint, simulator.AutoAttackStepLimit);
            return simulator.DriveRun(checkpoint, eventData, request, settings, policy, OfficialCoreSimulator.CreateBaseResult(settings));
        }

        /// <summary>봇 이름으로 된 자연 실행과 섞이지 않도록 별도 정책 ID를 붙인다.</summary>
        private sealed class FixturePolicy : IOfficialSimulationPolicy
        {
            private readonly IOfficialSimulationPolicy _inner;
            public FixturePolicy(IOfficialSimulationPolicy inner) => _inner = inner;
            public string PolicyId => "fixture-sv01";
            public string PolicyVersion => "1.0";
            public void BeginRun(OfficialSimRunContext context) => _inner.BeginRun(context);
            public void BeginBattle(OfficialSimBattleContext context) => _inner.BeginBattle(context);
            public OfficialSimCommand SelectCommand(OfficialSimState state, IReadOnlyList<OfficialSimCommand> legalCommands) => _inner.SelectCommand(state, legalCommands);
        }
    }
}
