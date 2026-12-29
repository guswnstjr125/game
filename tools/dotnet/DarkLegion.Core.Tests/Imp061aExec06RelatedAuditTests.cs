using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using DarkLegion.Sim;
using NUnit.Framework;
using static DarkLegion.Core.Tests.Imp061aRecordForge;

namespace DarkLegion.Core.Tests
{
    /// <summary>EXEC-06 관련 범위 — ExecutionOutcome 8종 경계, 기권·정산, Sink, 후속 활용 질문.</summary>
    public sealed partial class Imp061aExec06ExecutionProvenanceTests
    {
        private static readonly OfficialBoundaryKind[] OutcomeRequired =
        {
            OfficialBoundaryKind.AfterRunCommand, OfficialBoundaryKind.AfterBattleCommand, OfficialBoundaryKind.BattleFinal, OfficialBoundaryKind.RunFinal
        };

        /// <summary>런 스냅샷의 SimOutcome을 바꾸고 이어 쓴 글과 지문까지 맞춘 사본.</summary>
        private static OfficialRunStateSnapshot ForgeSimOutcome(OfficialRunStateSnapshot s, OfficialSimOutcome outcome)
        {
            var sections = s.Sections.Select(kv => kv.Key == "SimOutcome" ? new KeyValuePair<string, string>("SimOutcome", outcome.ToString()) : kv).ToList();
            string canonical = string.Join("\n", sections.Select(kv => kv.Key + "=" + kv.Value));
            return new OfficialRunStateSnapshot(sections, s.OfficialSaveJson, canonical, OfficialStateComparer.ComputeSha256(canonical));
        }

        /// <summary>
        /// 모든 종료 경로의 8종 경계에서 ExecutionOutcome을 다른 모든 값(누락 포함)으로 바꾼다.
        /// 경계만 바꾼 경우와, 스냅샷 SimOutcome·명령 실행 기록까지 같은 값으로 맞춘 경우를 모두 거부해야 한다.
        /// </summary>
        [Test]
        public void Error_WhenABattleCommandThrows_TheStartedCommandStaysInTheLedger([Values(true, false)] bool boundaries)
        {
            // 전투 안 기권이 공식 저장을 쓰는 도중 예외가 난다. 실행기가 오류로 받아 그 명령까지 기록하고, 결과는 오류 진단에만 쓰인다.
            bool inBattle = false;
            var policy = new ScriptedCommandPolicy("test-exec06-throw", null, (_, legal) =>
            {
                var forfeit = legal.First(c => c.Kind == OfficialSimCommandKind.Forfeit);
                var enter = legal.FirstOrDefault(c => c.Kind == OfficialSimCommandKind.EnterNode);
                inBattle = enter == null;
                return enter ?? forfeit;
            });
            var r = Run(policy, q =>
            {
                q.RecordBoundaryStates = boundaries;
                q.MemoryFileSystem = new SimMemoryFileSystem { ShouldFailWrite = (_, __) => inBattle ? throw new InvalidOperationException("시험 예외") : false };
            });
            Assert.That(r.Outcome, Is.EqualTo(OfficialSimOutcome.SimulationError));
            Assert.That(r.ErrorCode, Is.EqualTo("BATTLE_EXECUTION_ERROR"), r.ErrorDetail);
            Assert.That(r.CommandExecutions.Count, Is.EqualTo(r.CommandsExecuted));
            var last = r.CommandExecutions.Last();
            Assert.That(last.Command.Kind, Is.EqualTo(OfficialSimCommandKind.Forfeit));
            Assert.That(last.BattleIndex, Is.EqualTo(0));
            Assert.That(last.ExecutionOutcome, Is.EqualTo(OfficialSimOutcome.SimulationError));
            var normal = OfficialStateComparer.ValidateSimResult(r, boundaries);
            Assert.That(normal.Status, Is.EqualTo(OfficialRecordValidationStatus.ExecutionError));
            Assert.That(normal.UsageKind, Is.EqualTo(OfficialSimUsageKind.Rejected));
            var diagnostic = OfficialStateComparer.ValidateSimResult(r, boundaries, allowErrorOrIllegalTermination: true);
            Assert.That(diagnostic.Issues, Is.Empty, "진단 모드에서는 기록 사이의 모순이 없어야 한다");
            Assert.That(diagnostic.UsageKind, Is.EqualTo(OfficialSimUsageKind.ErrorDiagnostic));
            Assert.That(diagnostic.IsNormalStatsEligible, Is.False);
        }

        [Test]
        public void ExecutionOutcome_EveryBoundaryKind_RejectsEveryOtherValue_EvenWhenSnapshotAndLedgerAgree()
        {
            var jobs = new List<(string Name, OfficialSimResult Good, int Index, OfficialSimOutcome? Forged)>();
            var values = Enum.GetValues(typeof(OfficialSimOutcome)).Cast<OfficialSimOutcome?>().Append(null).ToList();
            foreach (var (name, make, _, _) in Controls())
            {
                var r = make(true);
                Assert.That(OfficialStateComparer.ValidateSimResult(r, true, true).IsStructurallyValid, Is.True, name);
                foreach (var kind in r.BoundaryStates.GroupBy(b => b.BoundaryKind))
                {
                    var list = kind.ToList();
                    // 종류마다 첫·가운데·마지막 경계. 종료를 만드는 명령은 마지막에 있다.
                    foreach (var b in new[] { list[0], list[list.Count / 2], list[list.Count - 1] }.Distinct())
                        jobs.AddRange(values.Where(v => v != b.ExecutionOutcome).Select(v => (name, r, b.Sequence, v)));
                }
            }
            var missed = jobs.AsParallel().WithDegreeOfParallelism(Math.Min(8, Environment.ProcessorCount)).SelectMany(j =>
            {
                var bad = new List<string>();
                foreach (bool coherent in new[] { false, true })
                {
                    OfficialSimResult Forge()
                    {
                        var copy = Clone(j.Good);
                        var b = copy.BoundaryStates[j.Index];
                        var run = coherent && b.RunSnapshot != null && b.RunSnapshot.IsComparable && j.Forged.HasValue ? ForgeSimOutcome(b.RunSnapshot, j.Forged.Value) : b.RunSnapshot;
                        copy.BoundaryStates[j.Index] = With(b, ("ExecutionOutcome", j.Forged), ("RunSnapshot", run));
                        if (coherent && (b.BoundaryKind == OfficialBoundaryKind.AfterRunCommand || b.BoundaryKind == OfficialBoundaryKind.AfterBattleCommand))
                            EditCommand(copy, b.CommandIndex, ("ExecutionOutcome", j.Forged));
                        return copy;
                    }
                    var forged = Forge();
                    var v = OfficialStateComparer.ValidateSimResult(forged, true, true);
                    var both = OfficialStateComparer.CompareSimResultsForDiagnostics(forged, Forge(), true);
                    if (v.IsStructurallyValid || both.IsDiagnosticEquivalent)
                        bad.Add($"{j.Name}/{j.Good.BoundaryStates[j.Index].BoundaryKind}#{j.Index}: {j.Good.BoundaryStates[j.Index].ExecutionOutcome} → {j.Forged} (근거까지 맞춤={coherent})");
                }
                return bad;
            }).ToList();
            TestContext.WriteLine($"EXECUTION_OUTCOME|tamperings={jobs.Count * 2}|kinds={jobs.Select(x => x.Good.BoundaryStates[x.Index].BoundaryKind).Distinct().Count()}|missed={missed.Count}");
            Assert.That(jobs.Select(x => x.Good.BoundaryStates[x.Index].BoundaryKind).Distinct().Count(), Is.EqualTo(8), "8종 경계를 모두 시험해야 한다");
            Assert.That(missed, Is.Empty, string.Join("\n", missed));
        }

        [Test]
        public void ExecutionOutcome_PresenceAndOwnership_HaveTheirOwnDiagnostics()
        {
            var r = MixedFloor(true);
            void Reject(OfficialBoundaryKind kind, string code, params (string, object)[] edits)
            {
                int i = r.BoundaryStates.FindIndex(b => b.BoundaryKind == kind);
                AssertRejected(r, x => x.BoundaryStates[i] = With(x.BoundaryStates[i], edits), code, kind + "/" + code, requireBoundaries: true);
            }
            foreach (OfficialBoundaryKind kind in Enum.GetValues(typeof(OfficialBoundaryKind)))
            {
                bool required = OutcomeRequired.Contains(kind);
                Assert.That(r.BoundaryStates.Where(b => b.BoundaryKind == kind).All(b => b.ExecutionOutcome.HasValue == required), Is.True, kind.ToString());
                Reject(kind, "ExecutionOutcome", ("ExecutionOutcome", required ? (OfficialSimOutcome?)null : OfficialSimOutcome.InProgress));
            }
            // 다른 전투가 소유한 상태나 다른 단계로 바꿔 끼운다.
            var second = r.BoundaryStates.First(b => b.BoundaryKind == OfficialBoundaryKind.AfterBattleCommand && b.BattleIndex == 1);
            Reject(OfficialBoundaryKind.AfterBattleCommand, "BattleIndexMismatchLedger", ("BattleIndex", 1));
            Reject(OfficialBoundaryKind.AfterBattleCommand, "Boundary:", ("BattleSnapshot", second.BattleSnapshot));
            Reject(OfficialBoundaryKind.AfterBattleCommand, "PhaseMismatchBattleState", ("Phase", OfficialSimPhase.Terminal));
            Reject(OfficialBoundaryKind.BeforeRunCommand, "PhaseMismatchCommandKind", ("Phase", OfficialSimPhase.Shop));
            Reject(OfficialBoundaryKind.RunFinal, "PhaseMismatchRunFinal", ("Phase", OfficialSimPhase.Map));
        }

        // ---------- 기권과 공식 정산 ----------

        private static OfficialRunSaveDTO SaveOf(OfficialSimResult r)
        {
            Assert.That(OfficialRunSave.TryFromJson(r.FinalRunSnapshot.OfficialSaveJson, out var dto, out var error), Is.True, error);
            return dto;
        }

        [Test]
        public void Forfeit_ThreePaths_KeepTheirOwnStateSettlementAndUsage()
        {
            var enter = Pick(OfficialSimCommandKind.EnterNode);
            var forfeit = Pick(OfficialSimCommandKind.Forfeit);
            void Full(OfficialSimRequest q) { q.Scope = OfficialSimScope.FullRun; q.MaxFloor = 5; q.RecordBoundaryStates = true; }
            var map = Run(Script("ff-map", forfeit), Full);
            var battle = Run(Script("ff-battle", enter, forfeit), Full);
            var solo = Solo(Script("ff-solo", forfeit), q => q.RecordBoundaryStates = true);

            foreach (var (name, r, keys, reason, battles, end) in new[]
            {
                ("맵", map, new[] { "run:forfeit" }, "Forfeited", 0, "F1-N1"),
                ("런 전투", battle, new[] { "run:enter", "battle:forfeit" }, "ForfeitedInBattle", 1, "F1-N1")
            })
            {
                var save = SaveOf(r);
                Assert.That(r.CommandExecutions.Count, Is.EqualTo(keys.Length), name);
                Assert.That(r.CommandExecutions.Last().Command.Kind, Is.EqualTo(OfficialSimCommandKind.Forfeit), name);
                Assert.That(r.CommandExecutions.Last().Command.Key, Is.EqualTo(keys.Last()), name);
                Assert.That((r.Outcome, r.EndReason, r.Battles.Count, r.FinalNodeId), Is.EqualTo((OfficialSimOutcome.Forfeited, reason, battles, end)), name);
                Assert.That((save.Outcome, save.Phase), Is.EqualTo((RunOutcome.Forfeit, OfficialRunSavePhase.SettlementPending)), name);
                Assert.That(save.Settlement, Is.Not.Null, name);
                Assert.That((save.Settlement.Outcome, save.Settlement.EndNodeId, save.Settlement.RunId), Is.EqualTo((RunOutcome.Forfeit, end, save.RunId)), name);
                Assert.That((save.CurrentHp, save.Gold), Is.EqualTo((r.FinalHp, r.FinalGold)), name);
                Assert.That(save.Settlement.CompletedNodeIds, Is.Empty, name);
                Assert.That(r.VisitedNodeIds, Is.Empty, name);
                var v = OfficialStateComparer.ValidateSimResult(r, true);
                Assert.That((v.IsValid, v.TerminationKind, v.UsageKind, v.IsFullRunVictory), Is.EqualTo((true, OfficialSimTerminationKind.NormalForfeit, OfficialSimUsageKind.FullRun, false)), name);
            }
            Assert.That(battle.Battles[0].SimOutcome, Is.EqualTo(OfficialSimOutcome.Forfeited));
            Assert.That(OfficialStateComparer.BattleToken(battle.Battles[0].FinalBattleSnapshot, "Meta", "Abandoned="), Is.EqualTo("1"));

            // 단독 전투는 런이 끝난 것이 아니므로 정산을 만들지 않는다.
            Assert.That((solo.Outcome, solo.EndReason, solo.Battles.Count), Is.EqualTo((OfficialSimOutcome.Forfeited, "Forfeited", 1)));
            Assert.That(SaveOf(solo).Settlement, Is.Null);
            Assert.That(SaveOf(solo).Phase, Is.Not.EqualTo(OfficialRunSavePhase.SettlementPending));
            var vs = OfficialStateComparer.ValidateSimResult(solo, true);
            Assert.That((vs.IsValid, vs.UsageKind, vs.IsStandaloneBattleVictory), Is.EqualTo((true, OfficialSimUsageKind.StandaloneBattle, false)));

            // 세 경로를 서로 바꿔 적거나 승리로 적거나 기권을 되풀이한 기록은 거부한다.
            AssertRejected(battle, x => x.EndReason = "Forfeited", "EndReasonMismatchRunForfeit", "전투 기권을 맵 기권으로", true);
            AssertRejected(map, x => x.EndReason = "ForfeitedInBattle", "EndReasonMismatchRunForfeit", "맵 기권을 전투 기권으로", true);
            AssertRejected(map, x => { x.Outcome = OfficialSimOutcome.Victory; x.Classification = "Victory"; x.EndReason = "OfficialRunVictory"; }, "TerminationOutcomeMismatch", "기권을 승리로", true);
            AssertRejected(solo, x =>
            {
                // 런 식별자까지 단독 전투의 것으로 바꾼 정산 저장.
                string json = map.FinalRunSnapshot.OfficialSaveJson.Replace("SIM-RUN-NEC-2026", "SIM-BTL-NEC-2026");
                var sections = map.FinalRunSnapshot.Sections.Select(kv => kv.Key == "OfficialRunSaveV4Json" ? new KeyValuePair<string, string>(kv.Key, json) : kv).ToList();
                string text = string.Join("\n", sections.Select(kv => kv.Key + "=" + kv.Value));
                x.FinalRunSnapshot = new OfficialRunStateSnapshot(sections, json, text, OfficialStateComparer.ComputeSha256(text));
            }, "StandaloneBattleCarriesRunSettlement", "단독 기권에 런 정산을 붙임", true);
            AssertRejected(battle, x =>
            {
                var again = With(x.CommandExecutions[1], ("CommandIndex", 3), ("ActionOrdinal", 2));
                x.CommandExecutions.Add(again); x.ExecutedCommands.Add(again.Command); x.CommandTrace.Add(again.Command.Key);
                x.CommandsExecuted = 3; x.Battles[0].CommandsExecuted = 2;
                x.Termination = With(x.Termination, ("CommandIndex", 3)); x.Battles[0].Termination = With(x.Battles[0].Termination, ("CommandIndex", 3));
            }, "BattleCommandAfterTerminalOutcome", "기권을 두 번 실행한 기록");
        }

        // ---------- 자동 공격과 Sink ----------

        private sealed class ThrowOnceSink : IBattleEventSink
        {
            public int Seen;
            public void OnJudgmentSettled(JudgmentEventBatch batch)
            {
                if (++Seen == 4) throw new InvalidOperationException("시험용 수신 실패");
            }
        }

        /// <summary>기존 Sink가 있는 전투를 자동 공격으로 끝까지 진행한 뒤 이벤트 기록을 돌려준다.</summary>
        private (OfficialBattleEventLog Log, int Autos, OfficialSimOutcome Outcome) DriveWithExisting(IBattleEventSink existing)
        {
            var started = _catalog.TryStartOfficialRun("SIM-SINK-EXEC06", 2026L, "NEC", RunStartProfile.FromMeta(MetaSaveDTO.New()), tutorialEnabled: false);
            var battle = RunBattle.StartOfficial(started.Run, _catalog, "ENC.F1.N1", 2026);
            battle.EventSink = existing;
            var sink = OfficialBattleSessionAdapter.AttachPreOpenEventSink(battle);
            var adapter = new OfficialBattleSessionAdapter(started.Run, BattleScreenSession.Open(started.Run, battle), "ENC.F1.N1", _catalog.ContentFingerprint, sink);
            var policy = AutoAll("sink");
            int autos = 0;
            var outcome = OfficialSimOutcome.InProgress;
            for (int i = 0; i < 500 && (outcome == OfficialSimOutcome.InProgress || outcome == OfficialSimOutcome.AwaitingChoice); i++)
            {
                var legal = adapter.GetLegalCommands(false);
                var command = policy.SelectCommand(adapter.CaptureState(), legal);
                if (command.Kind == OfficialSimCommandKind.AutoAttackAll) autos++;
                outcome = adapter.TryExecute(command, legal, out _);
            }
            return (adapter.CaptureEventLog(), autos, outcome);
        }

        [Test]
        public void Sink_AutoAttackRecording_KeepsExistingSink_AndExposesLostDeliveries()
        {
            var existing = new RecordingBattleEventSink();
            var (log, autos, outcome) = DriveWithExisting(existing);
            Assert.That(autos, Is.GreaterThan(0), "전체 자동 공격이 실제로 실행돼야 한다");
            Assert.That(outcome, Is.EqualTo(OfficialSimOutcome.Victory).Or.EqualTo(OfficialSimOutcome.Defeat));
            Assert.That(existing.BatchCount, Is.EqualTo(log.SourceBatchCount), "기존 수신부의 누락·중복 0");
            Assert.That(OfficialStateComparer.ValidateEventLog(log, expectedSink: existing).Issues, Is.Empty);

            // 기존 수신부가 없을 때와 이벤트가 같다.
            var (alone, _, _) = DriveWithExisting(NullBattleEventSink.Instance);
            Assert.That(OfficialStateComparer.CompareEventLogs(log, alone).IsEquivalent, Is.True);

            // 도중에 한 번 실패한 전달은 그 뒤가 정상이어도 숨지 않는다.
            var failing = new ThrowOnceSink();
            var (lost, _, _) = DriveWithExisting(failing);
            Assert.That(failing.Seen, Is.GreaterThan(4));
            Assert.That(lost.IsComparable, Is.False);
            Assert.That(lost.UncomparableReason, Does.Contain("MISMATCH_VS_CORE").Or.Contain("SINK_DELIVERY_EXCEPTION"));

            // 관측을 켜고 끈 실행의 이벤트도 같다.
            var on = MixedFloor(true);
            var off = MixedFloor(false);
            Assert.That(on.Battles.Sum(b => b.AutoAttackTrace.Count), Is.GreaterThan(4));
            for (int i = 0; i < on.Battles.Count; i++)
                Assert.That(on.Battles[i].EventLog.SourceContentHash, Is.EqualTo(off.Battles[i].EventLog.SourceContentHash), $"전투 {i}");
        }

        // ---------- R10: 새 질문 10개 가운데 기존 18개가 답하지 못하던 것 ----------

        [Test]
        public void R10_NewConsumerQuestions_AreAnswerableFromTheResultAlone()
        {
            // N1~N3: 한도·도달 값·원인
            foreach (var (kind, _, standalone) in CapCases)
            {
                var cap = Capped(kind, standalone, false);
                Assert.That(OfficialStateComparer.ValidateSimResult(cap, false).UsageKind, Is.EqualTo(OfficialSimUsageKind.TechnicalIncompletion), kind.ToString());
                Assert.That(cap.Termination.CapKind, Is.EqualTo(kind));
                Assert.That(cap.Termination.AppliedLimit, Is.EqualTo(cap.AppliedSettings.LimitFor(kind)));
                Assert.That(cap.EndReason, Is.EqualTo(OfficialTerminationEvidence.CapReason(kind, cap.Termination.AppliedLimit.Value)));
            }

            // N4·N5: 명령마다 결과가 있고, 공격 JU를 수동·자동으로 나눌 수 있다.
            var r = MixedFloor(false);
            for (int b = 0; b < r.Battles.Count; b++)
            {
                var attackJus = r.Battles[b].EventLog.Batches.Where(x => x.InputActionKind == "Attack").Select(x => x.JuSequence).ToList();
                var owned = r.CommandExecutions.Where(c => c.BattleIndex == b).ToList();
                int manual = 0, auto = 0;
                foreach (int ju in attackJus)
                {
                    var owner = owned.Single(c => c.FirstJuSequence <= ju && ju <= c.LastJuSequence);
                    if (owner.Command.Kind == OfficialSimCommandKind.Attack) manual++;
                    else if (owner.Command.Kind == OfficialSimCommandKind.AutoAttackStep || owner.Command.Kind == OfficialSimCommandKind.AutoAttackAll) auto++;
                }
                Assert.That(manual + auto, Is.EqualTo(attackJus.Count), $"전투 {b}");
                Assert.That(auto, Is.EqualTo(r.Battles[b].AutoAttackSteps), $"전투 {b}");
            }
            Assert.That(r.CommandExecutions.All(c => c.ExecutionOutcome.HasValue), Is.True);

            // N8: 기권과 정산. N10: 필드별 계약을 코드로 조회할 수 있다.
            Assert.That(SaveOf(Run(Script("r10-ff", Pick(OfficialSimCommandKind.Forfeit)))).Settlement.Outcome, Is.EqualTo(RunOutcome.Forfeit));
            Assert.That(Imp061aPublicFieldContract.Types.SelectMany(t => Imp061aPublicFieldContract.Parse(t.Type.Name, t.Rows)).Count(x => x.Field == "ObservedCounter" && x.Authority.Length > 0), Is.EqualTo(1));
            // N6(다른 전투 혼입)은 AA05·SwappedValidRecords, N7(런·전투 승리)은 기존 Q13, N9(무효 배제)는 기존 Q14·Q16이 답한다.
        }
    }
}
