using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using DarkLegion.Sim;
using NUnit.Framework;
using static DarkLegion.Core.Tests.Imp061aRecordForge;

namespace DarkLegion.Core.Tests
{
    /// <summary>명령 실행 기록·전투·공식 저장 사이의 규칙마다 그 규칙을 어기는 기록을 만들어 해당 진단을 확인한다.</summary>
    public sealed partial class Imp061aExec06ExecutionProvenanceTests
    {
        /// <summary>최종 저장을 고쳐 쓰고 스냅샷의 이어 쓴 글과 지문까지 맞춘다.</summary>
        private static void ForgeSave(OfficialSimResult r, Action<OfficialRunSaveDTO> edit)
        {
            var dto = SaveOf(r);
            edit(dto);
            string json = OfficialRunSave.ToJson(dto);
            var sections = r.FinalRunSnapshot.Sections.Select(kv => kv.Key == "OfficialRunSaveV4Json" ? new KeyValuePair<string, string>(kv.Key, json) : kv).ToList();
            string text = string.Join("\n", sections.Select(kv => kv.Key + "=" + kv.Value));
            r.FinalRunSnapshot = new OfficialRunStateSnapshot(sections, json, text, OfficialStateComparer.ComputeSha256(text));
            r.FinalStateHash = r.FinalRunSnapshot.SummaryHash;
        }

        private static void ForgeBatches(OfficialSimResult r, int battle, int index, params (string, object)[] edits)
        {
            var log = r.Battles[battle].EventLog;
            var batches = log.Batches.ToList();
            batches[index] = With(batches[index], edits);
            r.Battles[battle].EventLog = With(log, ("Batches", batches.AsReadOnly()), ("SourceContentHash", OfficialStateComparer.ComputeEventLogContentHash(log.Events, batches)));
        }

        [Test]
        public void LedgerRules_EachBrokenRelation_HasItsOwnDiagnostic()
        {
            var run = MixedFloor(false);
            var bounded = MixedFloor(true);
            var full = Imp061aFullRunFixture.Victory(_simulator, _catalog, 2026L);
            var solo = Solo(MixedAttacks("ledger-solo"));
            var capped = Capped(OfficialSafetyCapKind.BattleTurn, false, false);
            var forfeit = Run(Script("ledger-ff", Pick(OfficialSimCommandKind.EnterNode), Pick(OfficialSimCommandKind.Forfeit)));

            int enter = run.CommandExecutions.First(x => x.OpenedBattleIndex == 0).CommandIndex;
            int inBattle = run.CommandExecutions.First(x => x.BattleIndex == 0).CommandIndex;
            int plainRun = run.CommandExecutions.First(x => x.BattleIndex < 0 && x.OpenedBattleIndex < 0).CommandIndex;
            int lastRun = run.CommandExecutions.Last(x => x.BattleIndex < 0).CommandIndex;
            void Reject(OfficialSimResult good, string code, Action<OfficialSimResult> tamper, bool boundaries = false) => AssertRejected(good, tamper, code, code, boundaries);

            // 명령 소유자
            Reject(run, "BattleCommandCarriesOpenedBattle", x => EditCommand(x, inBattle, ("OpenedBattleIndex", 0)));
            Reject(run, "BattleCommandWithoutBattleOwner", x => EditCommand(x, inBattle, ("BattleIndex", -1)));
            Reject(run, "RunCommandWithBattleOwner", x => EditCommand(x, plainRun, ("BattleIndex", 0)));
            Reject(run, "RunCommandCarriesBattleEvidence", x => EditCommand(x, plainRun, ("Turn", 1)));
            Reject(solo, "RunCommandInStandaloneBattle", x => EditCommand(x, 1, ("BattleIndex", -1)));
            Reject(run, "BattleOpenedByNonEnterNode", x => EditCommand(x, plainRun, ("OpenedBattleIndex", 1), ("OpenedEncounterId", "ENC.F1.N1")));
            Reject(run, "OpenedBattleEvidenceIncomplete", x => EditCommand(x, enter, ("OpenedEncounterId", null)));
            Reject(run, "NodeIdMismatchEnterNode", x => EditCommand(x, inBattle, ("NodeId", "F1-N9")));

            Reject(run, "BattleIndexOutOfRange", x => EditCommand(x, inBattle, ("BattleIndex", 99)));
            Reject(run, "InvalidBattleIndex", x => EditCommand(x, plainRun, ("BattleIndex", -2)));
            Reject(run, "OpenedBattleIndexMismatch", x => EditCommand(x, enter, ("OpenedBattleIndex", 1)));
            Reject(run, "EncounterIdMismatchOpenedBattle", x => EditCommand(x, enter, ("OpenedEncounterId", "ENC.F1.N9")));
            Reject(run, "CommandMismatchCommandTrace", x => x.CommandTrace[inBattle - 1] = "battle:other");
            // 경계 검증기에도 같은 이름의 진단이 있으므로 관측을 끈 기록에서 명령 실행 기록의 규칙만 확인한다.
            Reject(run, "]CommandMismatchExecutedCommands:record=", x => x.ExecutedCommands[inBattle - 1] = x.ExecutedCommands[enter - 1]);
            Reject(run, "]MissingExecutionOutcome", x => EditCommand(x, inBattle, ("ExecutionOutcome", null)));
            Reject(run, "UnknownExecutionOutcome", x => EditCommand(x, inBattle, ("ExecutionOutcome", (OfficialSimOutcome)99)));
            int manual = run.CommandExecutions.First(x => x.Command.Kind == OfficialSimCommandKind.Attack).CommandIndex;
            Reject(run, "NonAutoCommandCarriesAutoAttackSteps", x => EditCommand(x, manual, ("AutoAttackSteps", 1)));

            // 적용 설정의 형태
            Action<OfficialSimResult> Settings(string field, object value) => x => x.AppliedSettings = With(x.AppliedSettings, (field, value));
            Reject(run, "InvalidAutoAttackStepLimit", Settings("AutoAttackStepLimit", 0));
            Reject(run, "RunCarriesStandaloneBattleSeed", Settings("BattleSeed", 2026));
            Reject(run, "RunCarriesStandaloneEncounterId", Settings("EncounterId", "ENC.F1.N1"));
            Reject(run, "RunMissingAppliedRunCommandLimit", Settings("RunCommandLimit", null));
            Reject(run, "ExecutedBeyondRunCommandLimit", Settings("RunCommandLimit", 1));
            Reject(solo, "StandaloneBattleCarriesRunCommandLimit", Settings("RunCommandLimit", 10));
            Reject(solo, "StandaloneBattleMissingRequestedBattleSeed", Settings("BattleSeed", null));
            Reject(solo, "StandaloneBattleMissingRequestedEncounterId", Settings("EncounterId", null));
            Reject(solo, "EncounterIdMismatchAppliedSettings", Settings("EncounterId", "ENC.F1.N2"));

            // 종료 근거의 형태
            Action<OfficialSimResult> LastTermination(string field, object value) => x => x.Battles.Last().Termination = With(x.Battles.Last().Termination, (field, value));
            Reject(run, "TerminationTurnMismatch", LastTermination("Turn", 99));
            Reject(run, "TerminationUnknownCapKind", LastTermination("CapKind", (OfficialSafetyCapKind)99));
            Reject(capped, "TerminationRunCapInBattle", LastTermination("CapKind", OfficialSafetyCapKind.RunCommands));

            // 결과 사슬
            Reject(run, "OutcomeMismatchOpenedBattle", x => EditCommand(x, enter, ("ExecutionOutcome", OfficialSimOutcome.Unfinished)));
            Reject(run, "UnfinishedWithoutBattle", x => EditCommand(x, plainRun, ("ExecutionOutcome", OfficialSimOutcome.Unfinished)));
            Reject(run, "RunCommandAfterTerminalOutcome", x => EditCommand(x, plainRun, ("ExecutionOutcome", OfficialSimOutcome.Defeat)));
            Reject(run, "RunOutcomeMismatchLastCommand", x => EditCommand(x, lastRun, ("ExecutionOutcome", OfficialSimOutcome.Defeat)));
            Reject(run, "ScopeCompletedWithoutProgressingCommand", x => EditCommand(x, lastRun, ("ExecutionOutcome", null)));
            Reject(run, "ForfeitOutcomeMismatchCommand", x => EditCommand(x, inBattle, ("ExecutionOutcome", OfficialSimOutcome.Forfeited)));
            Reject(forfeit, "ForfeitWithoutForfeitCommand", x => EditCommand(x, 2, ("Command", run.CommandExecutions[inBattle - 1].Command)));
            Reject(run, "NonFinalBattleNotWon", x => { x.Battles[0].SimOutcome = OfficialSimOutcome.Defeat; x.Battles[0].Classification = "Defeat"; });
            Reject(capped, "RunOutcomeMismatchLastBattle", x => { x.Battles.Last().SimOutcome = OfficialSimOutcome.IllegalCommand; x.Battles.Last().Classification = "IllegalCommand"; });

            // JU 소유와 Core의 답
            Reject(run, "FirstJudgmentNotTurnStart", x => ForgeBatches(x, 0, 0, ("InputActionKind", "RoundEnd")));
            Reject(run, "InputShapeMismatchKind", x => ForgeBatches(x, 0, 0, ("InputActorEntitySequence", 1)));
            Reject(run, "JudgmentsNotOwnedByCommands", x =>
            {
                int last = x.CommandExecutions.Last(c => c.BattleIndex == 0).CommandIndex;
                EditCommand(x, last, ("LastJuSequence", 0), ("FirstJuSequence", 0));
            });
            Reject(run, "JuRangeBeyondCore", x =>
            {
                int last = x.CommandExecutions.Last(c => c.BattleIndex == 0).CommandIndex;
                EditCommand(x, last, ("LastJuSequence", x.CommandExecutions[last - 1].LastJuSequence + 1));
            });
            Reject(run, "MissingCoreAutoAttackBlock", x => EditCommand(x, inBattle, ("AutoAttackBlockAfter", null)));
            Reject(run, "CoreAutoAttackBlockContradictsNextAttack", x =>
            {
                int before = x.CommandExecutions.First(c => c.Command.Kind == OfficialSimCommandKind.AutoAttackStep).CommandIndex - 1;
                EditCommand(x, before, ("AutoAttackBlockAfter", AutoAttackStop.NoTarget));
            });
            Reject(run, "ChoiceStateContradictsNextCommand", x => EditCommand(x, inBattle, ("ExecutionOutcome", OfficialSimOutcome.AwaitingChoice)));

            // 경계와 명령 기록
            Reject(bounded, "CommandMismatchLedger", x =>
            {
                int i = x.BoundaryStates.FindIndex(b => b.BoundaryKind == OfficialBoundaryKind.BeforeBattleCommand);
                x.BoundaryStates[i] = With(x.BoundaryStates[i], ("Command", x.CommandExecutions[enter - 1].Command));
            }, true);
            Reject(bounded, "NodeIdMismatchLedger", x =>
            {
                int i = x.BoundaryStates.FindIndex(b => b.BoundaryKind == OfficialBoundaryKind.BeforeBattleCommand);
                x.BoundaryStates[i] = With(x.BoundaryStates[i], ("NodeId", "F1-N9"));
            }, true);
            Reject(bounded, "PhaseMismatchRunInitial", x => x.BoundaryStates[0] = With(x.BoundaryStates[0], ("Phase", OfficialSimPhase.Shop)), true);

            Action<OfficialSimResult> AfterRun(string field, object value) => x =>
            {
                int i = x.BoundaryStates.FindIndex(b => b.BoundaryKind == OfficialBoundaryKind.AfterRunCommand && b.ExecutionOutcome == OfficialSimOutcome.InProgress && b.Phase == OfficialSimPhase.BattleReward);
                x.BoundaryStates[i] = With(x.BoundaryStates[i], (field, value));
            };
            Reject(bounded, "ExecutionOutcomeMismatchLedger", AfterRun("ExecutionOutcome", OfficialSimOutcome.Defeat), true);
            Reject(bounded, "PhaseMismatchExecutionOutcome", AfterRun("Phase", OfficialSimPhase.Terminal), true);
            Reject(bounded, "PhaseMismatchSavePhase", AfterRun("Phase", OfficialSimPhase.Shop), true);

            // 공식 저장과의 관계
            Reject(run, "RunIdMismatchExecution", x => ForgeSave(x, s => s.RunId = "SIM-RUN-ELE-2026"));
            Reject(run, "RunIdMismatchSave", x => ForgeSave(x, s => s.RunId = "SIM-RUN-ELE-2026"));
            Reject(run, "RunIdInconsistent", x => ForgeBatches(x, 0, 1, ("RunId", "OTHER-RUN")));
            Reject(run, "BattleCountMismatchSessionRegistry", x => ForgeSave(x, s => s.IdRegistry.NextBattleSessionSequence++));
            Reject(run, "CompletedBattleNodeWithoutBattleRecord", x => x.Battles.RemoveAt(x.Battles.Count - 1));
            Reject(run, "NodeNotReachedInSave", x => { x.Battles.Last().Floor = 2; });
            Reject(run, "NodeOrderInvalid", x => { x.Battles[1].Node = x.Battles[0].Node; });
            Reject(run, "SettlementPresentForUnendedRun", x => ForgeSave(x, s => s.Settlement = SaveOf(full).Settlement));
            Reject(full, "SettlementRunIdMismatch", x => ForgeSave(x, s => s.Settlement.RunId = "SIM-RUN-ELE-2026"));
            Reject(full, "SettlementClassIdMismatch", x => ForgeSave(x, s => s.Settlement.ClassId = "ELE"));
            Reject(full, "SettlementEndNodeMismatch", x => ForgeSave(x, s => s.Settlement.EndNodeId = "F1-N1"));
            Reject(full, "SettlementReachedNodeMismatchEnterNode", x => ForgeSave(x, s => s.Settlement.ReachedNodeId = "F1-N1"));
            Reject(full, "SettlementCompletedNodesMismatch", x => ForgeSave(x, s => s.Settlement.CompletedNodeIds.RemoveAt(0)));
            Reject(full, "SettlementFinalDeckMismatch", x => ForgeSave(x, s => s.Settlement.FinalDeck.RemoveAt(0)));
            Reject(full, "SettlementFinalRelicsMismatch", x => ForgeSave(x, s => s.Settlement.FinalRelicIds.Add("RD17-N01")));
        }
    }
}
