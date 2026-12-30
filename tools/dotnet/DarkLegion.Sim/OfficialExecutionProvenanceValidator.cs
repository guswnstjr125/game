using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>
    /// 실행 근거(<see cref="OfficialAppliedExecutionSettings"/>·<see cref="OfficialCommandExecutionRecord"/>·<see cref="OfficialTerminationEvidence"/>)와
    /// 결과 요약·Core JU 기록·공식 저장 상태를 서로 대조하는 단일 결과 검증기 (IMP-061A EXEC-06 PM-F05-01/02).
    /// 관측 설정과 무관하게 같은 검증을 수행하고, 어긋난 계약마다 고유 진단 코드를 남긴다.
    /// </summary>
    internal static class OfficialExecutionProvenanceValidator
    {
        private const string AttackJu = "Attack";

        public static void Validate(OfficialSimResult result, OfficialRunSaveDTO save, List<string> issues, int maxIssues)
        {
            var ctx = new Context(result, save, issues, maxIssues);
            ValidateSettings(ctx);
            ValidateCommandLedger(ctx);
            ValidateCardSequences(ctx);
            ValidateBattleOwnership(ctx);
            ValidateAutoAttackInvocations(ctx);
            ValidateTermination(ctx);
            ValidateBoundaryAgainstLedger(ctx);
            ValidateRunLedgerAgainstSave(ctx);
        }

        private sealed class Context
        {
            public readonly OfficialSimResult Result;
            public readonly OfficialRunSaveDTO Save;
            public readonly OfficialAppliedExecutionSettings Settings;
            public readonly bool IsError;
            /// <summary>전투 인덱스별 실행 명령 기록(순서 보존).</summary>
            public readonly List<List<OfficialCommandExecutionRecord>> ByBattle = new List<List<OfficialCommandExecutionRecord>>();
            public readonly List<OfficialCommandExecutionRecord> RunCommands = new List<OfficialCommandExecutionRecord>();
            private readonly List<string> _issues;
            private readonly int _max;

            public Context(OfficialSimResult result, OfficialRunSaveDTO save, List<string> issues, int max)
            {
                Result = result;
                Save = save;
                Settings = result.AppliedSettings;
                IsError = result.Outcome == OfficialSimOutcome.SimulationError;
                _issues = issues;
                _max = max;
            }

            public void Add(string issue)
            {
                if (_issues.Count < _max) _issues.Add(issue);
            }
        }

        private static string Str(object value) => value == null ? "<null>" : Convert.ToString(value, CultureInfo.InvariantCulture);

        private static bool IsAuto(OfficialSimCommand command) =>
            command.Kind == OfficialSimCommandKind.AutoAttackStep || command.Kind == OfficialSimCommandKind.AutoAttackAll;

        private static bool IsBattleTerminal(OfficialSimOutcome outcome) =>
            outcome == OfficialSimOutcome.Victory || outcome == OfficialSimOutcome.Defeat || outcome == OfficialSimOutcome.Forfeited;

        // ---------- 1. 적용 설정 ↔ 결과 요약 ----------

        private static void ValidateSettings(Context c)
        {
            var r = c.Result;
            var s = c.Settings;
            if (s == null)
            {
                c.Add("AppliedSettingsMissing");
                return;
            }
            void Same(string field, object fromResult, object fromSettings)
            {
                if (!Equals(fromResult, fromSettings))
                    c.Add($"AppliedSettingsMismatchResult.{field}:result={Str(fromResult)},settings={Str(fromSettings)}");
            }
            Same("IsStandaloneBattle", r.IsStandaloneBattle, s.IsStandaloneBattle);
            Same("ClassId", r.ClassId, s.ClassId);
            Same("Seed", r.Seed, s.Seed);
            Same("Scope", r.Scope, s.Scope);
            Same("MaxFloor", r.MaxFloor, s.MaxFloor);
            Same("PolicyId", r.PolicyId, s.PolicyId);
            Same("PolicyVersion", r.PolicyVersion, s.PolicyVersion);
            Same("PolicySeed", r.PolicySeed, s.AppliedPolicySeed);
            Same("ContentFingerprint", r.ContentFingerprint, s.ContentFingerprint);
            Same("RecordBoundaryStates", r.BoundaryStatesRecorded, s.RecordBoundaryStates);

            // 정책 시드는 요청이 지정한 값이거나 (런 시드, 클래스, 정책 ID)의 공식 파생값이다.
            long expectedPolicySeed = s.RequestedPolicySeed
                ?? OfficialCoreSimulator.DerivePolicySeed(s.Seed, s.ClassId, s.PolicyId);
            if (s.AppliedPolicySeed != expectedPolicySeed)
                c.Add($"AppliedPolicySeedMismatchDerivation:applied={s.AppliedPolicySeed},expected={expectedPolicySeed},requested={Str(s.RequestedPolicySeed)}");

            if (s.AutoAttackStepLimit < 1)
                c.Add($"InvalidAutoAttackStepLimit:{s.AutoAttackStepLimit}");
            // 0은 첫 명령 전에 멈추는 합법 경계다. 음수는 의미 있는 요청값이 아니므로 실행이 멈췄더라도 유효 결과로 인정하지 않는다.
            if (s.BattleTurnLimit < 0) c.Add($"NegativeSafetyLimit:BattleTurn={s.BattleTurnLimit}");
            if (s.ActionsPerTurnLimit < 0) c.Add($"NegativeSafetyLimit:ActionsPerTurn={s.ActionsPerTurnLimit}");
            if (s.RunCommandLimit < 0) c.Add($"NegativeSafetyLimit:RunCommands={s.RunCommandLimit}");
            if (s.IsStandaloneBattle)
            {
                if (s.RunCommandLimit.HasValue) c.Add($"StandaloneBattleCarriesRunCommandLimit:{s.RunCommandLimit.Value}");
                if (string.IsNullOrWhiteSpace(s.EncounterId)) c.Add("StandaloneBattleMissingRequestedEncounterId");
                if (!s.BattleSeed.HasValue) c.Add("StandaloneBattleMissingRequestedBattleSeed");
            }
            else
            {
                if (!s.RunCommandLimit.HasValue) c.Add("RunMissingAppliedRunCommandLimit");
                if (s.EncounterId != null) c.Add($"RunCarriesStandaloneEncounterId:{s.EncounterId}");
                if (s.BattleSeed.HasValue) c.Add($"RunCarriesStandaloneBattleSeed:{s.BattleSeed.Value}");
            }

            // 관측 OFF와 기록 누락을 구분한다: 기록하기로 한 목록은 빠짐없이, 하지 않기로 한 목록은 비어 있어야 한다.
            int expectedTrace = s.RecordCommandTrace ? r.CommandsExecuted : 0;
            if (r.CommandTrace.Count != expectedTrace)
                c.Add($"CommandTraceCountMismatchSettings:trace={r.CommandTrace.Count},expected={expectedTrace},recordTrace={s.RecordCommandTrace}");
            int expectedExecuted = s.RecordCommandTrace || s.RecordBoundaryStates ? r.CommandsExecuted : 0;
            if (r.ExecutedCommands.Count != expectedExecuted)
                c.Add($"ExecutedCommandsCountMismatchSettings:executed={r.ExecutedCommands.Count},expected={expectedExecuted}");
        }

        // ---------- 2. 명령 실행 기록 자체의 순서·소유자·연속성 ----------

        private static void ValidateCommandLedger(Context c)
        {
            var r = c.Result;
            var ledger = r.CommandExecutions;
            for (int b = 0; b < r.Battles.Count; b++) c.ByBattle.Add(new List<OfficialCommandExecutionRecord>());

            if (ledger.Count != r.CommandsExecuted)
                c.Add($"CommandExecutionCountMismatch:records={ledger.Count},CommandsExecuted={r.CommandsExecuted}");

            int nextBattle = 0;
            int openBattle = r.IsStandaloneBattle ? 0 : -1;
            if (r.IsStandaloneBattle) nextBattle = 1;
            OfficialCommandExecutionRecord enter = null;

            for (int i = 0; i < ledger.Count; i++)
            {
                var rec = ledger[i];
                if (rec == null || rec.Command == null)
                {
                    c.Add($"CommandExecution[{i}]Null");
                    continue;
                }
                string at = $"CommandExecution[{i}]";
                if (rec.CommandIndex != i + 1)
                    c.Add($"{at}IndexMismatch:expected={i + 1},actual={rec.CommandIndex}");
                if (i < r.ExecutedCommands.Count && !Equals(r.ExecutedCommands[i], rec.Command))
                    c.Add($"{at}CommandMismatchExecutedCommands:record={rec.Command.Key},executed={r.ExecutedCommands[i]?.Key ?? "<null>"}");
                if (i < r.CommandTrace.Count && !string.Equals(r.CommandTrace[i], rec.Command.Key, StringComparison.Ordinal))
                    c.Add($"{at}CommandMismatchCommandTrace:record={rec.Command.Key},trace={r.CommandTrace[i] ?? "<null>"}");
                if (!rec.ExecutionOutcome.HasValue)
                {
                    if (!c.IsError) c.Add($"{at}MissingExecutionOutcome");
                }
                else if (!Enum.IsDefined(typeof(OfficialSimOutcome), rec.ExecutionOutcome.Value))
                    c.Add($"{at}UnknownExecutionOutcome:{(int)rec.ExecutionOutcome.Value}");

                if (rec.BattleIndex < 0)
                {
                    if (rec.BattleIndex != -1) c.Add($"{at}InvalidBattleIndex:{rec.BattleIndex}");
                    if (r.IsStandaloneBattle) c.Add($"{at}RunCommandInStandaloneBattle:{rec.Command.Key}");
                    if (rec.SessionSequence != 0 || rec.Turn != 0 || rec.ActionOrdinal != 0 || rec.FirstJuSequence != 0
                        || rec.LastJuSequence != 0 || rec.AutoAttackSteps != 0 || rec.AutoAttackBlockAfter.HasValue)
                        c.Add($"{at}RunCommandCarriesBattleEvidence:{rec.Command.Key}");
                    if (IsBattleOnly(rec.Command.Kind)) c.Add($"{at}BattleCommandWithoutBattleOwner:{rec.Command.Key}");
                    if ((rec.OpenedBattleIndex >= 0) != (rec.OpenedEncounterId != null))
                        c.Add($"{at}OpenedBattleEvidenceIncomplete:index={rec.OpenedBattleIndex},encounter={rec.OpenedEncounterId ?? "<null>"}");
                    openBattle = -1;
                    enter = null;
                    if (rec.OpenedBattleIndex >= 0)
                    {
                        if (rec.Command.Kind != OfficialSimCommandKind.EnterNode)
                            c.Add($"{at}BattleOpenedByNonEnterNode:{rec.Command.Kind}");
                        if (rec.OpenedBattleIndex != nextBattle)
                            c.Add($"{at}OpenedBattleIndexMismatch:expected={nextBattle},actual={rec.OpenedBattleIndex}");
                        openBattle = rec.OpenedBattleIndex;
                        enter = rec;
                        nextBattle++;
                        if (openBattle < r.Battles.Count && r.Battles[openBattle] != null
                            && !string.Equals(rec.OpenedEncounterId, r.Battles[openBattle].EncounterId, StringComparison.Ordinal))
                            c.Add($"Battle[{openBattle}]EncounterIdMismatchOpenedBattle:record={r.Battles[openBattle].EncounterId},opened={rec.OpenedEncounterId}");
                    }
                    c.RunCommands.Add(rec);
                    continue;
                }

                if (!IsBattleOnly(rec.Command.Kind) && rec.Command.Kind != OfficialSimCommandKind.Forfeit)
                    c.Add($"{at}RunCommandWithBattleOwner:{rec.Command.Key}");
                if (rec.OpenedBattleIndex != -1 || rec.OpenedEncounterId != null)
                    c.Add($"{at}BattleCommandCarriesOpenedBattle:{rec.OpenedBattleIndex}");
                if (rec.BattleIndex >= r.Battles.Count)
                {
                    // 전투 기록을 남기지 못한 채 예외로 끝난 실행만 허용한다.
                    if (!c.IsError) c.Add($"{at}BattleIndexOutOfRange:{rec.BattleIndex}");
                    continue;
                }
                if (rec.BattleIndex != openBattle)
                    c.Add($"{at}BattleOwnerMismatch:open={openBattle},record={rec.BattleIndex}");
                if (enter != null && !string.Equals(rec.NodeId, enter.NodeId, StringComparison.Ordinal))
                    c.Add($"{at}NodeIdMismatchEnterNode:enter={enter.NodeId},record={rec.NodeId}");
                c.ByBattle[rec.BattleIndex].Add(rec);
            }

            if (nextBattle != r.Battles.Count && !(c.IsError && nextBattle > r.Battles.Count) && !(c.IsError && r.IsStandaloneBattle))
                c.Add($"OpenedBattleCountMismatch:opened={nextBattle},battles={r.Battles.Count}");

            // 전투를 연 이동 명령은 그 전투의 결과를 그대로 이어받는다. 이긴 전투만 런을 계속한다.
            // 전투를 열지 않은 런 명령은 한도 종료를 만들 수 없다.
            foreach (var rec in c.RunCommands)
            {
                if (!rec.ExecutionOutcome.HasValue || c.IsError) continue;
                var opened = rec.OpenedBattleIndex >= 0 && rec.OpenedBattleIndex < r.Battles.Count ? r.Battles[rec.OpenedBattleIndex] : null;
                if (opened != null)
                {
                    var expected = opened.SimOutcome == OfficialSimOutcome.Victory ? OfficialSimOutcome.InProgress : opened.SimOutcome;
                    // 마지막 보스를 이기면 이동 명령이 곧바로 런 승리로 끝난다. 그 밖의 위치에서 승리로 적힌 값은 아래 결과 사슬이 거부한다.
                    bool finalVictory = opened.SimOutcome == OfficialSimOutcome.Victory && r.Outcome == OfficialSimOutcome.Victory && rec.ExecutionOutcome.Value == OfficialSimOutcome.Victory;
                    if (rec.ExecutionOutcome.Value != expected && !finalVictory)
                        c.Add($"CommandExecution[{rec.CommandIndex - 1}]OutcomeMismatchOpenedBattle:command={rec.ExecutionOutcome.Value},battle={opened.SimOutcome}");
                }
                else if (rec.ExecutionOutcome.Value == OfficialSimOutcome.Unfinished)
                    c.Add($"CommandExecution[{rec.CommandIndex - 1}]UnfinishedWithoutBattle:{rec.Command?.Key ?? "<null>"}");
            }

            // 런 단계 결과 사슬: 마지막 명령만 진행 상태를 끝낼 수 있고, 최종 결과는 그 명령의 결과와 이어진다.
            for (int k = 0; k + 1 < c.RunCommands.Count; k++)
            {
                if (c.RunCommands[k].ExecutionOutcome != OfficialSimOutcome.InProgress)
                    c.Add($"RunCommandAfterTerminalOutcome:cmd#{c.RunCommands[k].CommandIndex}={Str(c.RunCommands[k].ExecutionOutcome)}");
            }
            if (r.IsStandaloneBattle) return;
            var last = c.RunCommands.Count > 0 ? c.RunCommands[c.RunCommands.Count - 1].ExecutionOutcome : null;
            if (IsBattleTerminal(r.Outcome))
            {
                if (last != r.Outcome) c.Add($"RunOutcomeMismatchLastCommand:result={r.Outcome},lastCommand={Str(last)}");
            }
            else if (last.HasValue && last.Value != OfficialSimOutcome.InProgress && last.Value != r.Outcome)
                c.Add($"RunOutcomeMismatchLastCommand:result={r.Outcome},lastCommand={last.Value}");
            else if (r.Outcome == OfficialSimOutcome.ScopeCompleted && last != OfficialSimOutcome.InProgress)
                c.Add($"ScopeCompletedWithoutProgressingCommand:lastCommand={Str(last)}");

            if (r.Outcome == OfficialSimOutcome.Forfeited && c.RunCommands.Count > 0)
            {
                var tail = ledger[ledger.Count - 1];
                if (tail?.Command == null || tail.Command.Kind != OfficialSimCommandKind.Forfeit)
                    c.Add($"ForfeitWithoutForfeitCommand:last={tail?.Command?.Key ?? "<null>"}");
            }
        }

        /// <summary>런 명령이 적은 마지막 카드 번호는 줄지 않고, 카드를 줄 수 있는 명령에서만 늘며, 공식 저장의 카드 번호 기록에서 시작 덱으로 시작해 마지막 카드로 끝난다.</summary>
        private static void ValidateCardSequences(Context c)
        {
            foreach (var rec in c.ByBattle.SelectMany(b => b))
                if (rec.LastCardSequence.HasValue) c.Add($"CommandExecution[{rec.CommandIndex - 1}]CardSequenceOnBattleCommand:{rec.LastCardSequence}");
            if (c.IsError || c.Save?.IdRegistry?.Records == null || c.RunCommands.Count == 0) return;
            var cards = new HashSet<int>(c.Save.IdRegistry.Records.Where(r => r.Kind == RunInstanceKind.Card).Select(r => r.Sequence));
            int? last = null;
            // 첫 명령은 첫 전투로 들어가는 이동이라 카드를 주지 않는다. 그 전투의 시작 덱이 곧 시작 덱이다.
            var firstDeck = c.RunCommands[0].OpenedBattleIndex == 0 ? c.Result.Battles.FirstOrDefault()?.InitialBattleSnapshot : null;
            if (firstDeck != null)
                last = firstDeck.Sections.Where(s => s.Key.StartsWith("Deck.", StringComparison.Ordinal)).SelectMany(s => s.Value.Split('|'))
                    .Select(x => int.TryParse(x.Split(':')[0], NumberStyles.None, CultureInfo.InvariantCulture, out int id) && cards.Contains(id) ? id : 0).DefaultIfEmpty(0).Max();
            foreach (var rec in c.RunCommands)
            {
                string at = $"CommandExecution[{rec.CommandIndex - 1}]";
                if (!rec.LastCardSequence.HasValue) { c.Add($"{at}CardSequenceMissing"); continue; }
                int now = rec.LastCardSequence.Value;
                if (!cards.Contains(now)) c.Add($"{at}CardSequenceNotInSave:{now}");
                if (last.HasValue && now < last.Value) c.Add($"{at}CardSequenceReversed:{last}->{now}");
                if (last.HasValue && now > last.Value && OfficialCardRoutes.Of(rec.Command.Kind).StartsWith("Other:", StringComparison.Ordinal))
                    c.Add($"{at}CardSequenceIssuedByOtherCommand:{rec.Command.Kind}:{last}->{now}");
                last = now;
            }
            if (cards.Count > 0 && last.HasValue && last.Value != cards.Max()) c.Add($"CardSequenceMismatchSave:lastCommand={last},save={cards.Max()}");
        }

        private static bool IsBattleOnly(OfficialSimCommandKind kind) =>
            kind == OfficialSimCommandKind.PlayCard
            || kind == OfficialSimCommandKind.Attack
            || kind == OfficialSimCommandKind.AutoAttackStep
            || kind == OfficialSimCommandKind.AutoAttackAll
            || kind == OfficialSimCommandKind.EndTurn
            || kind == OfficialSimCommandKind.ResolveDiscard;

        // ---------- 3. 전투별 세션·턴·JU 소유권 ----------

        private static void ValidateBattleOwnership(Context c)
        {
            var r = c.Result;
            for (int b = 0; b < r.Battles.Count; b++)
            {
                var battle = r.Battles[b];
                if (battle == null) continue;
                string p = $"Battle[{b}]";
                var cmds = c.ByBattle[b];
                bool battleError = battle.SimOutcome == OfficialSimOutcome.SimulationError;
                var batches = battle.EventLog?.Batches;
                string nodeId = "F" + battle.Floor.ToString(CultureInfo.InvariantCulture) + "-N" + battle.Node.ToString(CultureInfo.InvariantCulture);

                if (battle.CommandsExecuted != cmds.Count)
                    c.Add($"{p}CommandsExecutedMismatchLedger:record={battle.CommandsExecuted},ledger={cmds.Count}");

                if (batches != null && batches.Count > 0 && batches[0] != null)
                    ValidateBattleIdentity(c, b, battle, batches[0], p);

                int expectedTurn = 1;
                int ordinal = 0;
                int nextJu = 2; // JU#1은 전투를 열 때 첫 턴 시작이 만든다.
                for (int k = 0; k < cmds.Count; k++)
                {
                    var rec = cmds[k];
                    string at = $"{p}Command#{rec.CommandIndex}";
                    if (!string.Equals(rec.NodeId, nodeId, StringComparison.Ordinal))
                        c.Add($"{at}NodeIdMismatchBattle:record={rec.NodeId},battle={nodeId}");
                    if (batches != null && batches.Count > 0 && batches[0] != null && rec.SessionSequence != batches[0].SessionSequence)
                        c.Add($"{at}SessionSequenceMismatch:record={rec.SessionSequence},session={batches[0].SessionSequence}");

                    if (rec.Turn != expectedTurn)
                        c.Add($"{at}TurnMismatchEndTurnHistory:record={rec.Turn},expected={expectedTurn}");
                    ordinal++;
                    if (rec.ActionOrdinal != ordinal)
                        c.Add($"{at}ActionOrdinalMismatch:record={rec.ActionOrdinal},expected={ordinal}");

                    // 이 명령이 실행됐다는 것은 직전 검사에서 한도에 닿지 않았다는 뜻이다.
                    if (c.Settings != null)
                    {
                        if (OfficialTerminationEvidence.IsCapReached(OfficialSafetyCapKind.BattleTurn, c.Settings.BattleTurnLimit, rec.Turn))
                            c.Add($"{at}ExecutedBeyondTurnLimit:turn={rec.Turn},limit={c.Settings.BattleTurnLimit}");
                        if (OfficialTerminationEvidence.IsCapReached(OfficialSafetyCapKind.ActionsPerTurn, c.Settings.ActionsPerTurnLimit, ordinal - 1))
                            c.Add($"{at}ExecutedBeyondActionLimit:ordinal={ordinal},limit={c.Settings.ActionsPerTurnLimit}");
                        if (rec.AutoAttackSteps > c.Settings.AutoAttackStepLimit)
                            c.Add($"{at}ExecutedBeyondAutoAttackLimit:steps={rec.AutoAttackSteps},limit={c.Settings.AutoAttackStepLimit}");
                    }

                    nextJu = ValidateCommandJudgments(c, rec, batches, nextJu, battleError && k == cmds.Count - 1, at);
                    ValidateCommandOutcome(c, battle, cmds, k, at);

                    if (rec.Command.Kind == OfficialSimCommandKind.EndTurn && rec.ExecutionOutcome.HasValue && !IsBattleTerminal(rec.ExecutionOutcome.Value))
                    {
                        expectedTurn++;
                        ordinal = 0;
                    }
                }

                if (batches != null && batches.Count > 0) ValidateJudgmentInputs(c, battle, batches, p);
                if (batches != null && nextJu != batches.Count + 1)
                    c.Add($"{p}JudgmentsNotOwnedByCommands:lastOwned={nextJu - 1},core={batches.Count}");
                if (!battleError)
                {
                    // 적 턴 도중 끝난 전투는 다음 턴을 열지 않으므로 마지막 EndTurn이 턴을 올리지 않는다.
                    // 다음 턴을 여는 처리 중에 끝났으면(드로우한 저주 피해 등) 그 턴은 이미 열렸다. 첫 처리 단위는 1턴을 연 것이다.
                    if (batches != null && batches.Count > 1 && batches[batches.Count - 1]?.InputActionKind == "PlayerTurnStart"
                        && cmds.Count > 0 && cmds[cmds.Count - 1].Command.Kind == OfficialSimCommandKind.EndTurn
                        && cmds[cmds.Count - 1].ExecutionOutcome.HasValue && IsBattleTerminal(cmds[cmds.Count - 1].ExecutionOutcome.Value))
                        expectedTurn++;
                    if (battle.Turns != expectedTurn)
                        c.Add($"{p}TurnsMismatchEndTurnHistory:record={battle.Turns},expected={expectedTurn}");
                }
            }
        }

        private static void ValidateBattleIdentity(Context c, int b, OfficialSimBattleRecord battle, OfficialBattleEventBatchRecord first, string p)
        {
            var r = c.Result;
            string expectedRunId = c.Save?.RunId;
            if (expectedRunId != null && !string.Equals(first.RunId, expectedRunId, StringComparison.Ordinal))
                c.Add($"{p}RunIdMismatchSave:battle={first.RunId},save={expectedRunId}");
            // 공식 레지스트리는 런마다 1부터 전투 세션 번호를 발급한다.
            if (first.SessionSequence != b + 1)
                c.Add($"{p}SessionSequenceMismatchRegistryOrder:battle={first.SessionSequence},expected={b + 1}");

            int? expectedSeed = r.IsStandaloneBattle
                ? c.Settings?.BattleSeed
                : Seeds.NodeSeed(r.Seed, battle.Floor, battle.Node - 1);
            var batches = battle.EventLog.Batches;
            for (int i = 0; i < batches.Count; i++)
            {
                var batch = batches[i];
                if (batch == null) continue;
                if (expectedSeed.HasValue && batch.BattleSeed != expectedSeed.Value)
                {
                    c.Add($"{p}BattleSeedMismatchAuthority:batch[{i}]={batch.BattleSeed},expected={expectedSeed.Value}");
                    break;
                }
                if (!string.Equals(batch.RunId, first.RunId, StringComparison.Ordinal))
                {
                    c.Add($"{p}RunIdInconsistent:batch[{i}]={batch.RunId},first={first.RunId}");
                    break;
                }
            }
            if (r.IsStandaloneBattle && c.Settings != null && !string.Equals(battle.EncounterId, c.Settings.EncounterId, StringComparison.Ordinal))
                c.Add($"{p}EncounterIdMismatchAppliedSettings:record={battle.EncounterId},settings={c.Settings.EncounterId}");
        }

        /// <summary>
        /// 명령이 소유한 JU 구간이 직전 명령에 바로 이어지고, 그 JU들이 그 명령이 만들 수 있는 종류·개수인지 확인한다.
        /// 모든 JU가 정확히 한 명령에 속하므로 수동 공격의 JU를 자동 공격이 가져갈 수 없다.
        /// </summary>
        private static int ValidateCommandJudgments(
            Context c,
            OfficialCommandExecutionRecord rec,
            IReadOnlyList<OfficialBattleEventBatchRecord> batches,
            int nextJu,
            bool failedCommand,
            string at)
        {
            int count = rec.FirstJuSequence == 0 && rec.LastJuSequence == 0 ? 0 : rec.LastJuSequence - rec.FirstJuSequence + 1;
            if (count < 0 || (count > 0 && rec.FirstJuSequence != nextJu))
            {
                c.Add($"{at}JuRangeNotContiguous:range={rec.FirstJuSequence}..{rec.LastJuSequence},expectedFirst={nextJu}");
                return Math.Max(nextJu, rec.LastJuSequence + 1);
            }
            int next = nextJu + count;
            if (batches == null || failedCommand) return next;
            if (next - 1 > batches.Count)
            {
                c.Add($"{at}JuRangeBeyondCore:last={next - 1},core={batches.Count}");
                return next;
            }

            int attackJus = 0;
            for (int ju = nextJu; ju < next; ju++)
                if (string.Equals(batches[ju - 1]?.InputActionKind, AttackJu, StringComparison.Ordinal)) attackJus++;

            string firstKind = count > 0 ? batches[nextJu - 1]?.InputActionKind : null;
            bool ok;
            switch (rec.Command.Kind)
            {
                case OfficialSimCommandKind.PlayCard:
                    ok = count == 1 && firstKind == "PlayCard" && batches[nextJu - 1].InputCardInstanceId == rec.Command.CardInstanceId;
                    break;
                case OfficialSimCommandKind.Attack:
                    ok = count == 1 && attackJus == 1;
                    break;
                case OfficialSimCommandKind.AutoAttackStep:
                    ok = count == 1 && attackJus == 1 && rec.AutoAttackSteps == 1;
                    break;
                case OfficialSimCommandKind.AutoAttackAll:
                    ok = count >= 1 && attackJus == count && rec.AutoAttackSteps == count;
                    break;
                case OfficialSimCommandKind.ResolveDiscard:
                    ok = count == 1 && firstKind == "SubmitChoice";
                    break;
                case OfficialSimCommandKind.EndTurn:
                    ok = count >= 1 && IsEndTurnChain(batches, nextJu, count, rec.ExecutionOutcome.HasValue && IsBattleTerminal(rec.ExecutionOutcome.Value));
                    break;
                case OfficialSimCommandKind.Forfeit:
                    ok = count == 0;
                    break;
                default:
                    ok = false;
                    break;
            }
            if (!ok)
                c.Add($"{at}JudgmentsMismatchCommandKind:kind={rec.Command.Kind},first={firstKind ?? "<none>"},count={count},attack={attackJus},steps={rec.AutoAttackSteps}");
            if (!IsAuto(rec.Command) && rec.AutoAttackSteps != 0)
                c.Add($"{at}NonAutoCommandCarriesAutoAttackSteps:{rec.AutoAttackSteps}");
            return next;
        }

        /// <summary>턴 종료 1회가 만드는 공식 JU 사슬: 턴 종료 → 적 턴 시작 → 적 행동들 → 라운드 끝 → 다음 턴 시작. 전투가 끝나면 도중에 멈춘다.</summary>
        private static bool IsEndTurnChain(IReadOnlyList<OfficialBattleEventBatchRecord> batches, int firstJu, int count, bool battleEnded)
        {
            string Kind(int i) => i < count ? batches[firstJu - 1 + i]?.InputActionKind : null;
            if (Kind(0) != "PlayerTurnEnd") return false;
            if (count == 1) return battleEnded;
            if (Kind(1) != "EnemyTurnStart") return false;
            int i = 2;
            while (Kind(i) == "EnemyAction") i++;
            if (i == count) return battleEnded;
            if (Kind(i++) != "RoundEnd") return false;
            if (i == count) return battleEnded;
            return Kind(i) == "PlayerTurnStart" && i + 1 == count;
        }

        /// <summary>JU 입력의 종류별 필수·금지 인자와 결과 코드를 확인한다. 전투를 끝낸 JU는 마지막 하나뿐이다.</summary>
        private static void ValidateJudgmentInputs(Context c, OfficialSimBattleRecord battle, IReadOnlyList<OfficialBattleEventBatchRecord> batches, string p)
        {
            if (batches[0] != null && batches[0].InputActionKind != "PlayerTurnStart")
                c.Add($"{p}FirstJudgmentNotTurnStart:{batches[0].InputActionKind}");
            for (int i = 0; i < batches.Count; i++)
            {
                var ju = batches[i];
                if (ju == null) continue;
                bool card = ju.InputActionKind == "PlayCard";
                bool attack = ju.InputActionKind == AttackJu;
                if (ju.InputActorEntitySequence.HasValue != (card || attack)
                    || (attack && !ju.InputTargetEntitySequence.HasValue)
                    || (!card && !attack && ju.InputTargetEntitySequence.HasValue)
                    || ju.InputCardInstanceId.HasValue != card)
                    c.Add($"{p}Judgment#{ju.JuSequence}InputShapeMismatchKind:kind={ju.InputActionKind},actor={Str(ju.InputActorEntitySequence)},target={Str(ju.InputTargetEntitySequence)},card={Str(ju.InputCardInstanceId)}");
                bool ended = ju.ResultCode == JudgmentResultCode.BattleEndedVictory || ju.ResultCode == JudgmentResultCode.BattleEndedDefeat || ju.ResultCode == JudgmentResultCode.EmergencyStopped;
                var expected = i < batches.Count - 1 ? (JudgmentResultCode?)null
                    : battle.CoreOutcome == BattleOutcome.Victory ? JudgmentResultCode.BattleEndedVictory
                    : battle.CoreOutcome == BattleOutcome.Defeat ? JudgmentResultCode.BattleEndedDefeat
                    : battle.CoreOutcome == BattleOutcome.EmergencyStopped ? JudgmentResultCode.EmergencyStopped
                    : (JudgmentResultCode?)null;
                if (expected.HasValue ? ju.ResultCode != expected.Value : ended)
                    c.Add($"{p}Judgment#{ju.JuSequence}ResultCodeMismatchBattle:code={ju.ResultCode},battle={battle.CoreOutcome}");
            }
        }

        private static void ValidateCommandOutcome(
            Context c,
            OfficialSimBattleRecord battle,
            List<OfficialCommandExecutionRecord> cmds,
            int k,
            string at)
        {
            var rec = cmds[k];
            if (!rec.ExecutionOutcome.HasValue) return;
            var outcome = rec.ExecutionOutcome.Value;
            bool last = k == cmds.Count - 1;
            bool continues = outcome == OfficialSimOutcome.InProgress || outcome == OfficialSimOutcome.AwaitingChoice;

            if (!last && !continues)
                c.Add($"{at}BattleCommandAfterTerminalOutcome:{outcome}");
            if (last && !continues && outcome != battle.SimOutcome)
                c.Add($"{at}LastOutcomeMismatchBattle:command={outcome},battle={battle.SimOutcome}");
            if (last && continues && IsBattleTerminal(battle.SimOutcome))
                c.Add($"{at}LastOutcomeMismatchBattle:command={outcome},battle={battle.SimOutcome}");
            if ((rec.Command.Kind == OfficialSimCommandKind.Forfeit) != (outcome == OfficialSimOutcome.Forfeited) && outcome != OfficialSimOutcome.SimulationError)
                c.Add($"{at}ForfeitOutcomeMismatchCommand:kind={rec.Command.Kind},outcome={outcome}");
            if (outcome == OfficialSimOutcome.SimulationError || outcome == OfficialSimOutcome.IllegalCommand) return;

            // Core가 실행 직후 답한 정지 사유는 실행 결과 및 다음 명령과 모순될 수 없다.
            if (!rec.AutoAttackBlockAfter.HasValue)
            {
                c.Add($"{at}MissingCoreAutoAttackBlock");
                return;
            }
            var block = rec.AutoAttackBlockAfter.Value;
            bool blockOk;
            switch (outcome)
            {
                case OfficialSimOutcome.Victory:
                case OfficialSimOutcome.Defeat:
                    blockOk = block == AutoAttackStop.BattleEnded;
                    break;
                case OfficialSimOutcome.Forfeited:
                    blockOk = block == AutoAttackStop.SessionClosed;
                    break;
                case OfficialSimOutcome.AwaitingChoice:
                    blockOk = block == AutoAttackStop.AwaitChoice;
                    break;
                case OfficialSimOutcome.Unfinished:
                    blockOk = block == AutoAttackStop.None;
                    break;
                default:
                    blockOk = block == AutoAttackStop.None || block == AutoAttackStop.NoAttacker || block == AutoAttackStop.NoTarget;
                    break;
            }
            if (!blockOk) c.Add($"{at}CoreAutoAttackBlockContradictsOutcome:block={block},outcome={outcome}");
            if (last) return;
            var next = cmds[k + 1].Command.Kind;
            bool nextIsAttack = next == OfficialSimCommandKind.Attack || next == OfficialSimCommandKind.AutoAttackStep || next == OfficialSimCommandKind.AutoAttackAll;
            if (nextIsAttack && block != AutoAttackStop.None)
                c.Add($"{at}CoreAutoAttackBlockContradictsNextAttack:block={block},next={cmds[k + 1].Command.Key}");
            if ((next == OfficialSimCommandKind.ResolveDiscard) != (outcome == OfficialSimOutcome.AwaitingChoice) && next != OfficialSimCommandKind.Forfeit)
                c.Add($"{at}ChoiceStateContradictsNextCommand:outcome={outcome},next={cmds[k + 1].Command.Key}");
        }

        // ---------- 4. 자동 공격 호출 기록 ↔ 실제 명령 일대일 대응 ----------

        private static void ValidateAutoAttackInvocations(Context c)
        {
            var r = c.Result;
            for (int b = 0; b < r.Battles.Count; b++)
            {
                var battle = r.Battles[b];
                if (battle == null) continue;
                string p = $"Battle[{b}]AutoAttackTrace";
                var expected = c.ByBattle[b].Where(x => IsAuto(x.Command)).ToList();
                var seen = new HashSet<int>();
                for (int k = 0; k < battle.AutoAttackTrace.Count; k++)
                {
                    var inv = battle.AutoAttackTrace[k];
                    if (inv == null) continue; // AutoAttackTrace[k]Null 은 요약 검증기가 기록한다.
                    string at = $"{p}[{k}]";
                    if (inv.CommandIndex < 1 || inv.CommandIndex > r.CommandExecutions.Count)
                    {
                        c.Add($"{at}CommandIndexOutOfRange:cmd#{inv.CommandIndex},executed={r.CommandExecutions.Count}");
                        continue;
                    }
                    if (!seen.Add(inv.CommandIndex))
                        c.Add($"{at}DuplicateInvocation:cmd#{inv.CommandIndex}");
                    var rec = r.CommandExecutions[inv.CommandIndex - 1];
                    if (rec?.Command == null) continue;
                    if (rec.BattleIndex != b)
                    {
                        c.Add($"{at}CommandBelongsToOtherBattle:cmd#{inv.CommandIndex},owner={rec.BattleIndex}");
                        continue;
                    }
                    if (!IsAuto(rec.Command))
                    {
                        c.Add($"{at}CommandIsNotAutoAttack:cmd#{inv.CommandIndex},kind={rec.Command.Kind}");
                        continue;
                    }
                    if (k < expected.Count && expected[k].CommandIndex != inv.CommandIndex)
                        c.Add($"{at}InvocationOrderMismatch:expected=cmd#{expected[k].CommandIndex},actual=cmd#{inv.CommandIndex}");
                    bool isAll = rec.Command.Kind == OfficialSimCommandKind.AutoAttackAll;
                    if (inv.IsAutoAll != isAll)
                        c.Add($"{at}IsAutoAllMismatchCommand:record={inv.IsAutoAll},kind={rec.Command.Kind}");
                    if (inv.StepCount != rec.AutoAttackSteps)
                        c.Add($"{at}StepCountMismatchExecutor:record={inv.StepCount},executor={rec.AutoAttackSteps}");
                    if (inv.FirstJuSequence != rec.FirstJuSequence || inv.LastJuSequence != rec.LastJuSequence)
                    {
                        var owner = c.ByBattle[b].FirstOrDefault(x => x != rec && x.FirstJuSequence > 0
                            && inv.FirstJuSequence <= x.LastJuSequence && inv.LastJuSequence >= x.FirstJuSequence);
                        c.Add($"{at}JuRangeMismatchCommand:record={inv.FirstJuSequence}..{inv.LastJuSequence},command={rec.FirstJuSequence}..{rec.LastJuSequence}");
                        if (owner != null)
                            c.Add($"{at}JuOwnedByOtherCommand:cmd#{owner.CommandIndex},kind={owner.Command.Kind}");
                    }
                    ValidateStopReason(c, inv, rec, isAll, at);
                }
                foreach (var missing in expected.Where(x => !seen.Contains(x.CommandIndex)))
                    c.Add($"{p}InvocationMissing:cmd#{missing.CommandIndex}");
            }
        }

        private static void ValidateStopReason(Context c, OfficialAutoAttackInvocationRecord inv, OfficialCommandExecutionRecord rec, bool isAll, string at)
        {
            if (rec.ExecutionOutcome == OfficialSimOutcome.SimulationError || !rec.AutoAttackBlockAfter.HasValue) return;
            AutoAttackStop expected;
            if (!isAll) expected = AutoAttackStop.None; // 한 단계 자동 공격은 성공하면 정지 사유가 없다.
            else if (rec.ExecutionOutcome == OfficialSimOutcome.Unfinished) expected = AutoAttackStop.StopRequested;
            else expected = rec.AutoAttackBlockAfter.Value;
            if (inv.StopReason != expected)
                c.Add($"{at}StopReasonMismatchCore:record={inv.StopReason},core={expected}");
        }

        // ---------- 5. 종료 근거 ----------

        private static void ValidateTermination(Context c)
        {
            var r = c.Result;
            for (int b = 0; b < r.Battles.Count; b++)
            {
                var battle = r.Battles[b];
                if (battle == null) continue;
                string p = $"Battle[{b}]";
                var t = battle.Termination;
                if (t == null)
                {
                    c.Add($"{p}TerminationEvidenceMissing");
                    continue;
                }
                CheckTerminationSummary(c, t, battle.SimOutcome, battle.EndReason, p);
                if (t.OriginBattleIndex != b) c.Add($"{p}TerminationOriginMismatch:origin={t.OriginBattleIndex}");
                if (t.Turn != battle.Turns) c.Add($"{p}TerminationTurnMismatch:evidence={Str(t.Turn)},battle={battle.Turns}");
                int lastIndex = c.ByBattle[b].Count > 0 ? c.ByBattle[b][c.ByBattle[b].Count - 1].CommandIndex : -1;
                if (lastIndex > 0 && t.CommandIndex != lastIndex)
                    c.Add($"{p}TerminationCommandIndexMismatch:evidence={t.CommandIndex},last={lastIndex}");
                if (t.CapKind == OfficialSafetyCapKind.RunCommands)
                    c.Add($"{p}TerminationRunCapInBattle");
                else if (t.CapKind != OfficialSafetyCapKind.None)
                    CheckCap(c, t, BattleCounter(c, b, t.CapKind), p);
                if (t.CapKind == OfficialSafetyCapKind.ActionsPerTurn && c.Settings != null
                    && OfficialTerminationEvidence.IsCapReached(OfficialSafetyCapKind.BattleTurn, c.Settings.BattleTurnLimit, battle.Turns))
                    c.Add($"{p}CapPriorityViolation:ActionsPerTurn after BattleTurn(turn={battle.Turns},limit={c.Settings.BattleTurnLimit})");
                if (!r.IsStandaloneBattle && b < r.Battles.Count - 1 && battle.SimOutcome != OfficialSimOutcome.Victory)
                    c.Add($"{p}NonFinalBattleNotWon:{battle.SimOutcome}");
            }

            var run = r.Termination;
            if (run == null)
            {
                c.Add("TerminationEvidenceMissing");
                return;
            }
            CheckTerminationSummary(c, run, r.Outcome, r.EndReason, string.Empty);
            if (run.CommandIndex != r.CommandsExecuted)
                c.Add($"TerminationCommandIndexMismatch:evidence={run.CommandIndex},executed={r.CommandsExecuted}");

            var lastBattle = r.Battles.Count > 0 ? r.Battles[r.Battles.Count - 1] : null;
            bool ownedByBattle = lastBattle != null
                && (r.IsStandaloneBattle || lastBattle.SimOutcome == OfficialSimOutcome.Unfinished || lastBattle.SimOutcome == OfficialSimOutcome.IllegalCommand);
            if (c.IsError && !(r.IsStandaloneBattle && lastBattle != null)) return;
            if (ownedByBattle)
            {
                // 전투에서 확정된 미완료·불법 명령은 런 결과로 그대로 이어진다.
                var t = lastBattle.Termination;
                if (t != null && (run.Outcome != t.Outcome || run.CapKind != t.CapKind || run.AppliedLimit != t.AppliedLimit
                    || run.ObservedCounter != t.ObservedCounter || run.OriginBattleIndex != t.OriginBattleIndex || run.Turn != t.Turn
                    || !string.Equals(run.Reason, t.Reason, StringComparison.Ordinal)))
                    c.Add($"TerminationMismatchLastBattle:run=({run.Outcome},{run.CapKind},{Str(run.AppliedLimit)},{Str(run.ObservedCounter)},origin={run.OriginBattleIndex}),battle=({t.Outcome},{t.CapKind},{Str(t.AppliedLimit)},{Str(t.ObservedCounter)},origin={t.OriginBattleIndex})");
                if (r.Outcome != lastBattle.SimOutcome)
                    c.Add($"RunOutcomeMismatchLastBattle:run={r.Outcome},battle={lastBattle.SimOutcome}");
                return;
            }

            if (run.OriginBattleIndex != -1 || run.Turn.HasValue)
                c.Add($"TerminationOriginMismatch:origin={run.OriginBattleIndex},turn={Str(run.Turn)}");
            if (run.CapKind == OfficialSafetyCapKind.None)
            {
                if (r.Outcome != OfficialSimOutcome.Unfinished && c.Settings?.RunCommandLimit != null
                    && c.RunCommands.Count > Math.Max(0, c.Settings.RunCommandLimit.Value))
                    c.Add($"ExecutedBeyondRunCommandLimit:commands={c.RunCommands.Count},limit={c.Settings.RunCommandLimit.Value}");
                return;
            }
            if (run.CapKind != OfficialSafetyCapKind.RunCommands)
            {
                c.Add($"TerminationBattleCapWithoutUnfinishedBattle:{run.CapKind}");
                return;
            }
            // 런 한도 검사는 다음 런 명령의 순번으로 비교한다. 범위 완료가 먼저 성립했다면 이 검사에 오지 않는다.
            CheckCap(c, run, c.RunCommands.Count + 1, string.Empty);
            if (c.Save != null)
            {
                bool scopeDone = (r.Scope == OfficialSimScope.UpToFloor && c.Save.Floor > r.MaxFloor)
                    || (r.Scope == OfficialSimScope.SingleBattle && r.Battles.Count >= 1 && (c.Save.Map?.VisitedNodeIds?.Count ?? 0) >= 1);
                if (scopeDone) c.Add($"CapPriorityViolation:RunCommands after ScopeCompleted(scope={r.Scope},floor={c.Save.Floor})");
            }
        }

        private static void CheckTerminationSummary(Context c, OfficialTerminationEvidence t, OfficialSimOutcome outcome, string reason, string p)
        {
            if (t.Outcome != outcome) c.Add($"{p}TerminationOutcomeMismatch:evidence={t.Outcome},summary={outcome}");
            if (!string.Equals(t.Reason, reason, StringComparison.Ordinal))
                c.Add($"{p}TerminationReasonMismatch:evidence={t.Reason ?? "<null>"},summary={reason ?? "<null>"}");
            if (!Enum.IsDefined(typeof(OfficialSafetyCapKind), t.CapKind))
            {
                c.Add($"{p}TerminationUnknownCapKind:{(int)t.CapKind}");
                return;
            }
            bool capped = t.CapKind != OfficialSafetyCapKind.None;
            if (capped != (t.Outcome == OfficialSimOutcome.Unfinished))
                c.Add($"{p}TerminationCapContradictsOutcome:cap={t.CapKind},outcome={t.Outcome}");
            if (capped != (t.AppliedLimit.HasValue && t.ObservedCounter.HasValue) || t.AppliedLimit.HasValue != t.ObservedCounter.HasValue)
                c.Add($"{p}TerminationCapValuesIncomplete:cap={t.CapKind},limit={Str(t.AppliedLimit)},counter={Str(t.ObservedCounter)}");
        }

        private static void CheckCap(Context c, OfficialTerminationEvidence t, int authoritativeCounter, string p)
        {
            if (!t.AppliedLimit.HasValue || !t.ObservedCounter.HasValue || !Enum.IsDefined(typeof(OfficialSafetyCapKind), t.CapKind)) return;
            int limit = t.AppliedLimit.Value;
            int? applied = c.Settings?.LimitFor(t.CapKind);
            if (applied != limit)
                c.Add($"{p}CapLimitMismatchAppliedSettings:cap={t.CapKind},evidence={limit},settings={Str(applied)}");
            string reason = OfficialTerminationEvidence.CapReason(t.CapKind, limit);
            if (!string.Equals(reason, t.Reason, StringComparison.Ordinal))
                c.Add($"{p}CapReasonMismatchEvidence:reason={t.Reason ?? "<null>"},expected={reason}");
            if (t.ObservedCounter.Value != authoritativeCounter)
                c.Add($"{p}CapCounterMismatchExecution:cap={t.CapKind},evidence={t.ObservedCounter.Value},execution={authoritativeCounter}");
            if (!OfficialTerminationEvidence.IsCapReached(t.CapKind, applied ?? limit, authoritativeCounter))
                c.Add($"{p}CapNotReached:cap={t.CapKind},counter={authoritativeCounter},limit={applied ?? limit}");
            // 매 단계 검사하므로 처음 도달한 값에서만 멈춘다. 턴과 런 순번은 1에서 시작한다.
            int first = t.CapKind == OfficialSafetyCapKind.BattleTurn || t.CapKind == OfficialSafetyCapKind.RunCommands
                ? Math.Max(1, (applied ?? limit) + 1) : Math.Max(0, applied ?? limit);
            if (authoritativeCounter > first)
                c.Add($"{p}CapOvershoot:cap={t.CapKind},counter={authoritativeCounter},firstReached={first}");
        }

        /// <summary>한도 종류별 실제 도달 카운터를 종료 근거가 아니라 최종 스냅샷 턴과 명령 실행 기록에서 다시 센다.</summary>
        private static int BattleCounter(Context c, int b, OfficialSafetyCapKind kind)
        {
            var cmds = c.ByBattle[b];
            int turn = c.Result.Battles[b].Turns;
            switch (kind)
            {
                case OfficialSafetyCapKind.BattleTurn: return turn;
                case OfficialSafetyCapKind.ActionsPerTurn: return cmds.Count(x => x.Turn == turn);
                case OfficialSafetyCapKind.AutoAttackSteps: return cmds.Count > 0 ? cmds[cmds.Count - 1].AutoAttackSteps : 0;
                default: return 0;
            }
        }

        // ---------- 6. 경계 기록 ↔ 명령 실행 기록 ----------

        private static void ValidateBoundaryAgainstLedger(Context c)
        {
            var r = c.Result;
            for (int i = 0; i < r.BoundaryStates.Count; i++)
            {
                var bd = r.BoundaryStates[i];
                if (bd == null) continue;
                bool isBefore = bd.BoundaryKind == OfficialBoundaryKind.BeforeRunCommand || bd.BoundaryKind == OfficialBoundaryKind.BeforeBattleCommand;
                bool isAfter = bd.BoundaryKind == OfficialBoundaryKind.AfterRunCommand || bd.BoundaryKind == OfficialBoundaryKind.AfterBattleCommand;
                string at = $"Boundary[{i}]({bd.BoundaryKind},cmd#{bd.CommandIndex})";
                if (bd.IsComparable && bd.UncomparableReason != null)
                    c.Add($"{at}ComparableBoundaryCarriesUncomparableReason:{bd.UncomparableReason}");
                if (bd.RunSnapshot != null && bd.RunSnapshot.OfficialSaveJson != null
                    && bd.RunSnapshot.OfficialSaveJson.IndexOf("\"CurrentNodeId\":\"" + bd.NodeId + "\"", StringComparison.Ordinal) < 0)
                    c.Add($"{at}NodeIdMismatchRunSnapshot:{bd.NodeId}");
                ValidateBoundaryPhase(c, bd, at);
                if (!isBefore && !isAfter) continue;
                if (bd.CommandIndex < 1 || bd.CommandIndex > r.CommandExecutions.Count) continue; // 경계 검증기가 범위를 기록한다.
                var rec = r.CommandExecutions[bd.CommandIndex - 1];
                if (rec?.Command == null) continue;
                if (!Equals(bd.Command, rec.Command))
                    c.Add($"{at}CommandMismatchLedger:boundary={bd.Command?.Key ?? "<null>"},ledger={rec.Command.Key}");
                if (bd.BattleIndex != rec.BattleIndex)
                    c.Add($"{at}BattleIndexMismatchLedger:boundary={bd.BattleIndex},ledger={rec.BattleIndex}");
                if ((isBefore || rec.BattleIndex >= 0) && !string.Equals(bd.NodeId, rec.NodeId, StringComparison.Ordinal))
                    c.Add($"{at}NodeIdMismatchLedger:boundary={bd.NodeId},ledger={rec.NodeId}");
                if (isAfter && bd.ExecutionOutcome != rec.ExecutionOutcome)
                    c.Add($"{at}ExecutionOutcomeMismatchLedger:boundary={Str(bd.ExecutionOutcome)},ledger={Str(rec.ExecutionOutcome)}");
            }
        }

        /// <summary>경계의 Phase를 명령 종류와 공식 상태로 다시 정해 대조한다.</summary>
        private static void ValidateBoundaryPhase(Context c, OfficialBoundaryStateRecord bd, string at)
        {
            if (bd.BattleSnapshot != null)
            {
                if (bd.ExecutionOutcome == OfficialSimOutcome.SimulationError) return;
                string outcome = OfficialStateComparer.BattleToken(bd.BattleSnapshot, "Meta", "Outcome=");
                bool closed = OfficialStateComparer.BattleToken(bd.BattleSnapshot, "Meta", "Abandoned=") == "1";
                bool choosing = OfficialStateComparer.BattleToken(bd.BattleSnapshot, "Meta", "State=") == "WaitingDiscard"
                    || OfficialStateComparer.BattleToken(bd.BattleSnapshot, "Choice", "Active=") == "1";
                var expected = outcome != "None" || closed ? OfficialSimPhase.Terminal
                    : choosing ? OfficialSimPhase.BattleChoice : OfficialSimPhase.Battle;
                if (bd.Phase != expected) c.Add($"{at}PhaseMismatchBattleState:phase={bd.Phase},expected={expected}");
                return;
            }
            if (bd.BoundaryKind == OfficialBoundaryKind.BeforeRunCommand && bd.Command != null)
            {
                if (!IsPhaseForRunCommand(bd.Phase, bd.Command.Kind))
                    c.Add($"{at}PhaseMismatchCommandKind:phase={bd.Phase},command={bd.Command.Kind}");
                return;
            }
            if (bd.BoundaryKind == OfficialBoundaryKind.RunInitial)
            {
                if (bd.Phase != OfficialSimPhase.Map) c.Add($"{at}PhaseMismatchRunInitial:{bd.Phase}");
                return;
            }
            if (bd.BoundaryKind == OfficialBoundaryKind.RunFinal)
            {
                if (bd.Phase != OfficialSimPhase.Terminal) c.Add($"{at}PhaseMismatchRunFinal:{bd.Phase}");
                return;
            }
            if (bd.BoundaryKind == OfficialBoundaryKind.AfterRunCommand && bd.ExecutionOutcome.HasValue)
            {
                // 저장이 막힌 실행 오류는 공식 저장 단계와 무관하게 Terminal이다.
                if (bd.ExecutionOutcome.Value == OfficialSimOutcome.SimulationError) return;
                bool terminal = IsBattleTerminal(bd.ExecutionOutcome.Value);
                if ((bd.Phase == OfficialSimPhase.Terminal) != terminal)
                    c.Add($"{at}PhaseMismatchExecutionOutcome:phase={bd.Phase},outcome={bd.ExecutionOutcome.Value}");
                else if (!terminal && !IsPhaseForSnapshot(bd.Phase, bd.RunSnapshot))
                    c.Add($"{at}PhaseMismatchSavePhase:phase={bd.Phase},save={OfficialStateComparer.RunSection(bd.RunSnapshot, "SavePhase")}");
            }
        }

        private static bool IsPhaseForRunCommand(OfficialSimPhase phase, OfficialSimCommandKind kind)
        {
            switch (kind)
            {
                case OfficialSimCommandKind.EnterNode:
                    return phase == OfficialSimPhase.Map;
                case OfficialSimCommandKind.CompleteNode:
                    // 효과를 확정한 이벤트·휴식 칸은 그 단계에서 바로 완료 명령을 낸다.
                    return phase == OfficialSimPhase.Map || phase == OfficialSimPhase.Event || phase == OfficialSimPhase.Rest;
                case OfficialSimCommandKind.ConfirmRewardCard:
                case OfficialSimCommandKind.SkipRewardCard:
                    return phase == OfficialSimPhase.BattleReward;
                case OfficialSimCommandKind.ShopBuyOffer:
                case OfficialSimCommandKind.ShopRefresh:
                case OfficialSimCommandKind.ShopRemoveCard:
                case OfficialSimCommandKind.ShopConfirmLethalRemove:
                case OfficialSimCommandKind.ShopCancelLethalRemove:
                case OfficialSimCommandKind.ShopLeave:
                    return phase == OfficialSimPhase.Shop;
                case OfficialSimCommandKind.RestHeal:
                case OfficialSimCommandKind.RestAcquireBuff:
                case OfficialSimCommandKind.RestPurifyDebuff:
                    return phase == OfficialSimPhase.Rest;
                case OfficialSimCommandKind.EventSelectOption:
                    return phase == OfficialSimPhase.Event;
                case OfficialSimCommandKind.EventChooseCard:
                case OfficialSimCommandKind.EventSkipCard:
                    return phase == OfficialSimPhase.EventCardChoice;
                case OfficialSimCommandKind.EventIntermediateChoice:
                    return phase == OfficialSimPhase.EventIntermediateChoice;
                case OfficialSimCommandKind.EventConfirmLethal:
                case OfficialSimCommandKind.EventCancelLethal:
                    return phase == OfficialSimPhase.EventLethalConfirm;
                case OfficialSimCommandKind.ConfirmSpecialRewardCard:
                case OfficialSimCommandKind.SkipSpecialRewardCard:
                    return phase == OfficialSimPhase.EventSpecialBattleReward;
                case OfficialSimCommandKind.Forfeit:
                    return phase != OfficialSimPhase.Terminal && phase != OfficialSimPhase.Battle && phase != OfficialSimPhase.BattleChoice;
                default:
                    return false;
            }
        }

        /// <summary>런 명령 직후의 단계를 스냅샷의 공식 저장 단계와 대기 상태만으로 다시 정한다.</summary>
        private static bool IsPhaseForSnapshot(OfficialSimPhase phase, OfficialRunStateSnapshot snapshot)
        {
            if (!string.IsNullOrEmpty(OfficialStateComparer.RunSection(snapshot, "PendingSpecialCards")))
                return phase == OfficialSimPhase.EventSpecialBattleReward;
            switch (OfficialStateComparer.RunSection(snapshot, "SavePhase"))
            {
                case nameof(OfficialRunSavePhase.ShopOpen): return phase == OfficialSimPhase.Shop;
                case nameof(OfficialRunSavePhase.RestPending): return phase == OfficialSimPhase.Rest;
                case nameof(OfficialRunSavePhase.EventPending):
                    if (OfficialStateComparer.RunSection(snapshot, "PendingEventLethalGen") != "0") return phase == OfficialSimPhase.EventLethalConfirm;
                    if (!string.IsNullOrEmpty(OfficialStateComparer.RunSection(snapshot, "PendingEventCardChoices"))) return phase == OfficialSimPhase.EventCardChoice;
                    return phase == OfficialSimPhase.Event;
                // 보상을 확정한 뒤 칸을 완료하기 전까지는 저장 단계가 그대로이고 화면 단계만 맵이다.
                case nameof(OfficialRunSavePhase.RewardPending): return phase == OfficialSimPhase.BattleReward || phase == OfficialSimPhase.Map;
                default: return phase == OfficialSimPhase.Map;
            }
        }

        // ---------- 7. 런 전체 기록 ↔ 공식 저장 상태 ----------

        private static void ValidateRunLedgerAgainstSave(Context c)
        {
            var r = c.Result;
            var save = c.Save;
            if (save == null) return;

            string expectedRunId = r.IsStandaloneBattle
                ? OfficialCoreSimulator.StandaloneRunId(r.ClassId, r.Seed)
                : OfficialCoreSimulator.FullRunId(r.ClassId, r.Seed);
            if (!string.Equals(save.RunId, expectedRunId, StringComparison.Ordinal))
                c.Add($"RunIdMismatchExecution:save={save.RunId ?? "<null>"},expected={expectedRunId}");
            if (!c.IsError && save.IdRegistry != null && save.IdRegistry.NextBattleSessionSequence != r.Battles.Count + 1)
                c.Add($"BattleCountMismatchSessionRegistry:battles={r.Battles.Count},nextSession={save.IdRegistry.NextBattleSessionSequence}");
            if (r.IsStandaloneBattle)
            {
                // 단독 전투는 런을 끝내지 않으므로 런 정산이 있을 수 없다.
                if (save.Settlement != null) c.Add($"StandaloneBattleCarriesRunSettlement:{save.Settlement.Outcome}");
                return;
            }

            var visited = save.Map?.VisitedNodeIds ?? new List<string>();

            // 완료한 전투·정예·보스 칸마다 이긴 전투 기록이 정확히 하나 있어야 한다. 전투 기록 없는 승리는 인정하지 않는다.
            RunMapLayout layout = null;
            if (save.Map?.MidRestPositions != null && save.Map.MidRestPositions.Count == RunMapLayout.FloorCount)
            {
                try { layout = RunMapLayout.FromMidRestPositions(save.Map.MidRestPositions); }
                catch (ArgumentException) { layout = null; } // 요약 검증기가 FinalRunSnapshotInvalidMidRestPositions를 기록한다.
            }
            var recordedNodes = new HashSet<string>(StringComparer.Ordinal);
            int previousPosition = 0;
            for (int b = 0; b < r.Battles.Count; b++)
            {
                var battle = r.Battles[b];
                if (battle == null) continue;
                string node = RunState.NodeId(battle.Floor, battle.Node);
                int position = battle.Floor * 100 + battle.Node;
                if (position <= previousPosition || !recordedNodes.Add(node))
                    c.Add($"Battle[{b}]NodeOrderInvalid:{node}");
                previousPosition = position;
                if (!visited.Contains(node) && !string.Equals(node, save.Map?.CurrentNodeId, StringComparison.Ordinal))
                    c.Add($"Battle[{b}]NodeNotReachedInSave:{node}");
            }
            if (layout != null)
            {
                for (int f = 1; f <= RunMapLayout.FloorCount; f++)
                {
                    for (int n = 1; n <= RunMap.NodesPerFloor; n++)
                    {
                        var kind = layout.KindAt(f, n);
                        if (kind != NodeKind.Battle && kind != NodeKind.Elite && kind != NodeKind.Boss) continue;
                        string node = RunState.NodeId(f, n);
                        if (visited.Contains(node) && !recordedNodes.Contains(node))
                            c.Add($"CompletedBattleNodeWithoutBattleRecord:{node}");
                    }
                }
            }

            // 공식 정산: 끝난 런에만 정확히 존재하고, 끝난 위치·진행·덱·유물이 결과와 같아야 한다.
            var st = save.Settlement;
            bool ended = IsBattleTerminal(r.Outcome);
            if (c.IsError) return;
            if (!ended)
            {
                if (st != null) c.Add($"SettlementPresentForUnendedRun:outcome={r.Outcome},settlement={st.Outcome}");
                return;
            }
            if (st == null) return; // ExecutionOutcome…MismatchOfficialSave가 누락을 기록한다.
            if (!string.Equals(st.RunId, save.RunId, StringComparison.Ordinal)) c.Add($"SettlementRunIdMismatch:{st.RunId}");
            if (!string.Equals(st.ClassId, r.ClassId, StringComparison.Ordinal)) c.Add($"SettlementClassIdMismatch:{st.ClassId}");
            if (!string.Equals(st.EndNodeId, r.FinalNodeId, StringComparison.Ordinal)) c.Add($"SettlementEndNodeMismatch:settlement={st.EndNodeId},result={r.FinalNodeId}");
            // 공식 도달 위치는 실제로 들어간 마지막 칸이다. 한 칸도 들어가지 않고 기권하면 없다.
            string entered = c.RunCommands.LastOrDefault(x => x.Command.Kind == OfficialSimCommandKind.EnterNode)?.NodeId;
            if (!string.Equals(st.ReachedNodeId, entered, StringComparison.Ordinal))
                c.Add($"SettlementReachedNodeMismatchEnterNode:settlement={st.ReachedNodeId ?? "<null>"},entered={entered ?? "<null>"}");
            if (st.CompletedNodeIds == null || !st.CompletedNodeIds.SequenceEqual(visited, StringComparer.Ordinal))
                c.Add($"SettlementCompletedNodesMismatch:settlement={st.CompletedNodeIds?.Count ?? -1},visited={visited.Count}");
            if (st.FinalDeck == null || !st.FinalDeck.Select(x => x?.CardId).SequenceEqual(r.FinalDeckCardIds, StringComparer.Ordinal))
                c.Add("SettlementFinalDeckMismatch");
            if (st.FinalRelicIds == null || !st.FinalRelicIds.SequenceEqual(r.FinalRelicIds, StringComparer.Ordinal))
                c.Add("SettlementFinalRelicsMismatch");
        }

        // ---------- 요청·정책·카탈로그 원본 대조 ----------

        /// <summary>
        /// 결과의 적용 설정을 호출자가 가진 원본 요청·정책·카탈로그와 대조한다.
        /// 도달하지 않은 한도처럼 결과 안에 다른 흔적이 없는 값은 이 원본 대조로만 확인할 수 있다.
        /// </summary>
        public static void ValidateOrigin(
            OfficialSimResult result,
            OfficialAppliedExecutionSettings expected,
            OfficialProductCatalog catalog,
            List<string> issues)
        {
            var actual = result.AppliedSettings;
            if (actual == null)
            {
                issues.Add("AppliedSettingsMissing");
                return;
            }
            foreach (var prop in typeof(OfficialAppliedExecutionSettings).GetProperties())
            {
                object want = prop.GetValue(expected);
                object got = prop.GetValue(actual);
                if (!Equals(want, got))
                    issues.Add($"AppliedSettingsMismatchRequest.{prop.Name}:request={Str(want)},settings={Str(got)}");
            }
            if (catalog == null) return;
            for (int b = 0; b < result.Battles.Count; b++)
            {
                var battle = result.Battles[b];
                if (battle == null || result.IsStandaloneBattle) continue;
                string official = battle.Kind == NodeKind.Event ? null : catalog.EncounterIdAt(battle.Floor, battle.Node);
                if (official != null && !string.Equals(official, battle.EncounterId, StringComparison.Ordinal))
                    issues.Add($"Battle[{b}]EncounterIdMismatchCatalog:record={battle.EncounterId},catalog={official}");
            }
        }

        // ---------- 결정적 비교 (계층 B) ----------

        public static void CompareSettings(OfficialAppliedExecutionSettings a, OfficialAppliedExecutionSettings b, bool compareObservation, Action<string> diff)
        {
            if (a == null || b == null)
            {
                if (a != b) diff($"AppliedSettings: a={(a == null ? "NULL" : "OK")} vs b={(b == null ? "NULL" : "OK")}");
                return;
            }
            void D(string field, object x, object y)
            {
                if (!Equals(x, y)) diff($"AppliedSettings.{field}: a={Str(x)} vs b={Str(y)}");
            }
            D("IsStandaloneBattle", a.IsStandaloneBattle, b.IsStandaloneBattle);
            D("ClassId", a.ClassId, b.ClassId);
            D("Seed", a.Seed, b.Seed);
            D("Scope", a.Scope, b.Scope);
            D("MaxFloor", a.MaxFloor, b.MaxFloor);
            D("EncounterId", a.EncounterId, b.EncounterId);
            D("BattleSeed", a.BattleSeed, b.BattleSeed);
            D("PolicyId", a.PolicyId, b.PolicyId);
            D("PolicyVersion", a.PolicyVersion, b.PolicyVersion);
            D("RequestedPolicySeed", a.RequestedPolicySeed, b.RequestedPolicySeed);
            D("AppliedPolicySeed", a.AppliedPolicySeed, b.AppliedPolicySeed);
            D("ContentFingerprint", a.ContentFingerprint, b.ContentFingerprint);
            D("BattleTurnLimit", a.BattleTurnLimit, b.BattleTurnLimit);
            D("ActionsPerTurnLimit", a.ActionsPerTurnLimit, b.ActionsPerTurnLimit);
            D("RunCommandLimit", a.RunCommandLimit, b.RunCommandLimit);
            D("AutoAttackStepLimit", a.AutoAttackStepLimit, b.AutoAttackStepLimit);
            D("RecordCommandTrace", a.RecordCommandTrace, b.RecordCommandTrace);
            if (compareObservation) D("RecordBoundaryStates", a.RecordBoundaryStates, b.RecordBoundaryStates);
        }

        public static void CompareTermination(string label, OfficialTerminationEvidence a, OfficialTerminationEvidence b, Action<string> diff)
        {
            if (a == null || b == null)
            {
                if (a != b) diff($"{label}: a={(a == null ? "NULL" : "OK")} vs b={(b == null ? "NULL" : "OK")}");
                return;
            }
            void D(string field, object x, object y)
            {
                if (!Equals(x, y)) diff($"{label}.{field}: a={Str(x)} vs b={Str(y)}");
            }
            D("Outcome", a.Outcome, b.Outcome);
            D("Reason", a.Reason, b.Reason);
            D("CapKind", a.CapKind, b.CapKind);
            D("AppliedLimit", a.AppliedLimit, b.AppliedLimit);
            D("ObservedCounter", a.ObservedCounter, b.ObservedCounter);
            D("CommandIndex", a.CommandIndex, b.CommandIndex);
            D("OriginBattleIndex", a.OriginBattleIndex, b.OriginBattleIndex);
            D("Turn", a.Turn, b.Turn);
        }

        public static void CompareCommandExecutions(IReadOnlyList<OfficialCommandExecutionRecord> a, IReadOnlyList<OfficialCommandExecutionRecord> b, Action<string> diff)
        {
            if (a.Count != b.Count)
            {
                diff($"CommandExecutions.Count: a={a.Count} vs b={b.Count}");
                return;
            }
            for (int i = 0; i < a.Count; i++)
            {
                var x = a[i];
                var y = b[i];
                if (x == null || y == null)
                {
                    if (x != y) diff($"CommandExecutions[{i}]Null");
                    continue;
                }
                void D(string field, object p, object q) => diff($"CommandExecutions[{i}].{field}: a={Str(p)} vs b={Str(q)}");
                if (x.CommandIndex != y.CommandIndex) D("CommandIndex", x.CommandIndex, y.CommandIndex);
                if (!Equals(x.Command, y.Command)) D("Command", x.Command?.Key, y.Command?.Key);
                if (x.BattleIndex != y.BattleIndex) D("BattleIndex", x.BattleIndex, y.BattleIndex);
                if (x.SessionSequence != y.SessionSequence) D("SessionSequence", x.SessionSequence, y.SessionSequence);
                if (!string.Equals(x.NodeId, y.NodeId, StringComparison.Ordinal)) D("NodeId", x.NodeId, y.NodeId);
                if (x.Turn != y.Turn) D("Turn", x.Turn, y.Turn);
                if (x.ActionOrdinal != y.ActionOrdinal) D("ActionOrdinal", x.ActionOrdinal, y.ActionOrdinal);
                if (x.FirstJuSequence != y.FirstJuSequence) D("FirstJuSequence", x.FirstJuSequence, y.FirstJuSequence);
                if (x.LastJuSequence != y.LastJuSequence) D("LastJuSequence", x.LastJuSequence, y.LastJuSequence);
                if (x.AutoAttackSteps != y.AutoAttackSteps) D("AutoAttackSteps", x.AutoAttackSteps, y.AutoAttackSteps);
                if (x.AutoAttackBlockAfter != y.AutoAttackBlockAfter) D("AutoAttackBlockAfter", x.AutoAttackBlockAfter, y.AutoAttackBlockAfter);
                if (x.ExecutionOutcome != y.ExecutionOutcome) D("ExecutionOutcome", x.ExecutionOutcome, y.ExecutionOutcome);
                if (x.LastCardSequence != y.LastCardSequence) D("LastCardSequence", x.LastCardSequence, y.LastCardSequence);
                if (x.OpenedBattleIndex != y.OpenedBattleIndex) D("OpenedBattleIndex", x.OpenedBattleIndex, y.OpenedBattleIndex);
                if (!string.Equals(x.OpenedEncounterId, y.OpenedEncounterId, StringComparison.Ordinal)) D("OpenedEncounterId", x.OpenedEncounterId, y.OpenedEncounterId);
            }
        }
    }
}
