using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using DarkLegion.Sim;
using NUnit.Framework;
using static DarkLegion.Core.Tests.Imp061aRecordForge;

namespace DarkLegion.Core.Tests
{
    /// <summary>PM-F05-01 — 실제 적용 한도·도달 카운터·종료 사유의 대응 (CAP-01~CAP-16).</summary>
    public sealed partial class Imp061aExec06ExecutionProvenanceTests
    {
        /// <summary>한도 종류별로 실제 실행이 그 한도에서 멈춘 결과. 단독·런, 관측 ON·OFF에서 만든다.</summary>
        private OfficialSimResult Capped(OfficialSafetyCapKind kind, bool standalone, bool boundaries)
        {
            var simulator = _simulator;
            int turns = 200, actions = 200, runs = 20000;
            IOfficialSimulationPolicy policy = Script("cap");
            switch (kind)
            {
                case OfficialSafetyCapKind.BattleTurn: turns = 2; break;
                case OfficialSafetyCapKind.ActionsPerTurn: actions = 2; policy = Tempo(); break;
                case OfficialSafetyCapKind.RunCommands: runs = 3; policy = Tempo(); break;
                case OfficialSafetyCapKind.AutoAttackSteps:
                    simulator = new OfficialCoreSimulator(_catalog) { AutoAttackStepLimit = 1 };
                    policy = AutoAll("cap-auto");
                    break;
            }
            return standalone
                ? simulator.RunBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 2026L, BattleSeed = 2026, MaxBattleTurnsSafetyLimit = turns, MaxActionsPerTurnSafetyLimit = actions, RecordBoundaryStates = boundaries }, policy)
                : simulator.Run(new OfficialSimRequest { ClassId = "NEC", Seed = 2026L, Scope = OfficialSimScope.UpToFloor, MaxFloor = 1, MaxBattleTurnsSafetyLimit = turns, MaxActionsPerTurnSafetyLimit = actions, MaxRunCommandsSafetyLimit = runs, RecordBoundaryStates = boundaries }, policy);
        }

        /// <summary>낼 수 있는 카드를 다 낸 뒤 전체 자동 공격, 없으면 턴 종료. 여러 단계 자동 공격이 자연스럽게 생긴다.</summary>
        private static ScriptedCommandPolicy AutoAll(string id) => new ScriptedCommandPolicy("test-exec06-" + id, null, (_, legal) =>
            legal.FirstOrDefault(c => c.Kind == OfficialSimCommandKind.PlayCard)
            ?? legal.FirstOrDefault(c => c.Kind == OfficialSimCommandKind.ResolveDiscard)
            ?? legal.FirstOrDefault(c => c.Kind == OfficialSimCommandKind.AutoAttackAll)
            ?? legal.FirstOrDefault(c => c.Kind == OfficialSimCommandKind.EndTurn)
            ?? legal.First());

        private static readonly (OfficialSafetyCapKind Kind, string SettingField, bool Standalone)[] CapCases =
        {
            (OfficialSafetyCapKind.BattleTurn, "BattleTurnLimit", true),
            (OfficialSafetyCapKind.BattleTurn, "BattleTurnLimit", false),
            (OfficialSafetyCapKind.ActionsPerTurn, "ActionsPerTurnLimit", true),
            (OfficialSafetyCapKind.ActionsPerTurn, "ActionsPerTurnLimit", false),
            (OfficialSafetyCapKind.AutoAttackSteps, "AutoAttackStepLimit", true),
            (OfficialSafetyCapKind.AutoAttackSteps, "AutoAttackStepLimit", false),
            (OfficialSafetyCapKind.RunCommands, "RunCommandLimit", false),
        };

        /// <summary>설정·종료 근거·사유 문자열을 서로 맞춰 한도값만 위조한다. 도달 카운터와 실행 기록은 그대로다.</summary>
        private static void ForgeLimitEverywhere(OfficialSimResult r, OfficialSafetyCapKind kind, string field, int limit)
        {
            string reason = OfficialTerminationEvidence.CapReason(kind, limit);
            r.AppliedSettings = With(r.AppliedSettings, (field, limit));
            r.Termination = With(r.Termination, ("AppliedLimit", limit), ("Reason", reason));
            r.EndReason = reason;
            if (kind == OfficialSafetyCapKind.RunCommands) return;
            var last = r.Battles[r.Battles.Count - 1];
            last.Termination = With(last.Termination, ("AppliedLimit", limit), ("Reason", reason));
            last.EndReason = reason;
        }

        private static void ForgeTermination(OfficialSimResult r, params (string, object)[] edits)
        {
            r.Termination = With(r.Termination, edits);
            if (r.Termination.OriginBattleIndex < 0) return;
            var last = r.Battles[r.Battles.Count - 1];
            last.Termination = With(last.Termination, edits);
        }

        [Test]
        public void CAP01_CAP15_RealCaps_RecordAppliedLimitAndCounter_WithObservationOnAndOff()
        {
            foreach (var (kind, field, standalone) in CapCases)
            {
                foreach (bool boundaries in new[] { true, false })
                {
                    string label = $"{kind}/단독={standalone}/관측={boundaries}";
                    var r = Capped(kind, standalone, boundaries);
                    var v = OfficialStateComparer.ValidateSimResult(r, boundaries);
                    Assert.That(v.IsValid, Is.True, label + ": " + string.Join("; ", v.Issues));
                    Assert.That(v.UsageKind, Is.EqualTo(OfficialSimUsageKind.TechnicalIncompletion), label);
                    Assert.That(r.Termination.CapKind, Is.EqualTo(kind), label);
                    int limit = (int)typeof(OfficialAppliedExecutionSettings).GetProperty(field).GetValue(r.AppliedSettings);
                    Assert.That(r.Termination.AppliedLimit, Is.EqualTo(limit), label);
                    int expectedCounter = kind == OfficialSafetyCapKind.BattleTurn || kind == OfficialSafetyCapKind.RunCommands ? limit + 1 : limit;
                    Assert.That(r.Termination.ObservedCounter, Is.EqualTo(expectedCounter), label);
                    Assert.That(r.EndReason, Is.EqualTo(OfficialTerminationEvidence.CapReason(kind, limit)), label);
                    if (boundaries) continue;
                    // CAP-15: 관측 OFF에서도 같은 변조를 거부한다.
                    AssertRejected(r, x => ForgeTermination(x, ("ObservedCounter", expectedCounter + 1)), "CapCounterMismatchExecution", label);
                }
            }
        }

        [Test]
        public void CAP02_CAP03_CAP14_CoherentlyForgedLimits_ContradictTheExecution()
        {
            foreach (var (kind, field, standalone) in CapCases)
            {
                foreach (bool boundaries in new[] { true, false })
                {
                    var r = Capped(kind, standalone, boundaries);
                    int limit = r.Termination.AppliedLimit.Value;
                    string label = $"{kind}/단독={standalone}/관측={boundaries}";
                    AssertRejected(r, x => ForgeLimitEverywhere(x, kind, field, limit + 5), "CapNotReached", label + "/큰 한도", boundaries);
                    string beyond = kind == OfficialSafetyCapKind.BattleTurn ? "ExecutedBeyondTurnLimit"
                        : kind == OfficialSafetyCapKind.ActionsPerTurn ? "ExecutedBeyondActionLimit"
                        : kind == OfficialSafetyCapKind.AutoAttackSteps ? "ExecutedBeyondAutoAttackLimit" : "CapCounterMismatchExecution";
                    if (kind == OfficialSafetyCapKind.RunCommands)
                    {
                        // 런 한도는 도달하는 첫 검사에서 멈추므로 카운터는 항상 한도+1이다.
                        AssertRejected(r, x => ForgeLimitEverywhere(x, kind, field, limit - 1), "CapOvershoot", label + "/작은 한도", boundaries);
                        continue;
                    }
                    AssertRejected(r, x => ForgeLimitEverywhere(x, kind, field, limit - 1), beyond, label + "/작은 한도", boundaries);
                }
            }
        }

        [Test]
        public void CAP04_CAP05_ZeroAndNegativeLimits_StopBeforeTheFirstCommand()
        {
            foreach (int limit in new[] { 0, -1 })
            {
                var turn = Solo(Tempo(), q => q.MaxBattleTurnsSafetyLimit = limit);
                var action = Solo(Tempo(), q => q.MaxActionsPerTurnSafetyLimit = limit);
                var run = Run(Tempo(), q => q.MaxRunCommandsSafetyLimit = limit);
                foreach (var (r, counter) in new[] { (turn, 1), (action, 0), (run, 1) })
                {
                    Assert.That(r.Outcome, Is.EqualTo(OfficialSimOutcome.Unfinished));
                    Assert.That(r.CommandsExecuted, Is.EqualTo(0));
                    Assert.That(r.Termination.AppliedLimit, Is.EqualTo(limit));
                    Assert.That(r.Termination.ObservedCounter, Is.EqualTo(counter));
                    var v = OfficialStateComparer.ValidateSimResult(r, false);
                    // 0은 합법 경계다. 음수는 실행은 멈추지만 유효한 요청값이 아니므로 통계에 쓸 수 없다.
                    Assert.That(v.IsValid, Is.EqualTo(limit == 0), r.EndReason + ": " + string.Join("; ", v.Issues));
                    if (limit < 0) Assert.That(v.Issues.Any(x => x.Contains("NegativeSafetyLimit")), Is.True);
                }
                if (limit == 0) Assert.That(turn.EndReason, Is.EqualTo("TurnSafetyCap:0"));
            }
        }

        [Test]
        public void CAP06_CAP07_OneBelowAndExactlyAtTheBoundary()
        {
            // 한도 없이 끝까지 간 실행의 실제 크기를 재고, 그 값과 바로 아래 값을 한도로 준다.
            var free = Solo(Tempo());
            Assert.That(free.Outcome, Is.EqualTo(OfficialSimOutcome.Victory));
            int turns = free.Battles[0].Turns;
            int maxActions = free.CommandExecutions.Max(x => x.ActionOrdinal);
            Assert.That(turns, Is.GreaterThan(1));

            var turnAt = Solo(Tempo(), q => q.MaxBattleTurnsSafetyLimit = turns);
            var turnBelow = Solo(Tempo(), q => q.MaxBattleTurnsSafetyLimit = turns - 1);
            Assert.That(turnAt.Outcome, Is.EqualTo(OfficialSimOutcome.Victory), "턴 한도와 같은 턴은 허용된다");
            Assert.That(turnBelow.EndReason, Is.EqualTo("TurnSafetyCap:" + (turns - 1)));

            var actionAt = Solo(Tempo(), q => q.MaxActionsPerTurnSafetyLimit = maxActions);
            var actionBelow = Solo(Tempo(), q => q.MaxActionsPerTurnSafetyLimit = maxActions - 1);
            Assert.That(actionAt.Outcome, Is.EqualTo(OfficialSimOutcome.Victory), "한 턴 명령 수가 한도와 같으면 끝까지 간다");
            Assert.That(actionBelow.EndReason, Is.EqualTo("ActionSafetyCap:" + (maxActions - 1)));

            var floor = Run(Tempo());
            Assert.That(floor.Outcome, Is.EqualTo(OfficialSimOutcome.ScopeCompleted));
            int runCommands = floor.CommandExecutions.Count(x => x.BattleIndex < 0);
            var runAt = Run(Tempo(), q => q.MaxRunCommandsSafetyLimit = runCommands);
            var runBelow = Run(Tempo(), q => q.MaxRunCommandsSafetyLimit = runCommands - 1);
            Assert.That(runAt.Outcome, Is.EqualTo(OfficialSimOutcome.ScopeCompleted), "마지막 명령 뒤에는 범위 완료가 한도보다 먼저다");
            Assert.That(runBelow.EndReason, Is.EqualTo("RunCommandSafetyCap"));

            foreach (var r in new[] { turnAt, turnBelow, actionAt, actionBelow, runAt, runBelow })
                Assert.That(OfficialStateComparer.ValidateSimResult(r, false).IsValid, Is.True, r.EndReason + ": " + string.Join("; ", OfficialStateComparer.ValidateSimResult(r, false).Issues));
        }

        [Test]
        public void CAP07_AutoAttackCap_OnlyWhenAnotherAttackRemains()
        {
            var free = Solo(AutoAll("auto-free"));
            var alls = free.CommandExecutions.Where(x => x.Command.Kind == OfficialSimCommandKind.AutoAttackAll).ToList();
            int max = alls.Max(x => x.AutoAttackSteps);
            Assert.That(max, Is.GreaterThan(1), "여러 단계 자동 공격이 있어야 경계를 시험할 수 있다");

            // EXEC06-D02 회귀: 마지막 단계에서 할 일이 끝나면 한도와 같은 단계 수라도 한도 종료가 아니다.
            var at = new OfficialCoreSimulator(_catalog) { AutoAttackStepLimit = max }.RunBattle(
                new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 2026L, BattleSeed = 2026 }, AutoAll("auto-free"));
            Assert.That(at.Outcome, Is.EqualTo(free.Outcome), at.EndReason);
            Assert.That(at.FinalStateHash, Is.EqualTo(free.FinalStateHash));
            Assert.That(OfficialStateComparer.ValidateSimResult(at, false).IsValid, Is.True);

            var below = new OfficialCoreSimulator(_catalog) { AutoAttackStepLimit = max - 1 }.RunBattle(
                new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 2026L, BattleSeed = 2026 }, AutoAll("auto-free"));
            Assert.That(below.EndReason, Is.EqualTo("AutoAttackSafetyCap"));
            Assert.That(OfficialStateComparer.ValidateSimResult(below, false).IsValid, Is.True);
        }

        [Test]
        public void CAP08_ReasonOfAnotherCapKind_IsRejected()
        {
            var r = Capped(OfficialSafetyCapKind.BattleTurn, true, false);
            AssertRejected(r, x => { x.EndReason = x.Battles[0].EndReason = "ActionSafetyCap:2"; }, "TerminationReasonMismatch", "요약 사유만 교체");
            AssertRejected(r, x => { x.EndReason = x.Battles[0].EndReason = "ActionSafetyCap:2"; ForgeTermination(x, ("Reason", "ActionSafetyCap:2")); }, "CapReasonMismatchEvidence", "사유 문자열 전체 교체");
            AssertRejected(r, x =>
            {
                x.EndReason = x.Battles[0].EndReason = "ActionSafetyCap:2";
                x.AppliedSettings = With(x.AppliedSettings, ("ActionsPerTurnLimit", 2));
                ForgeTermination(x, ("Reason", "ActionSafetyCap:2"), ("CapKind", OfficialSafetyCapKind.ActionsPerTurn), ("AppliedLimit", 2), ("ObservedCounter", 2));
            }, "CapNotReached", "한도 종류까지 모두 교체");
            AssertRejected(r, x =>
            {
                x.EndReason = x.Battles[0].EndReason = "AutoAttackSafetyCap";
                ForgeTermination(x, ("Reason", "AutoAttackSafetyCap"), ("CapKind", OfficialSafetyCapKind.AutoAttackSteps), ("AppliedLimit", 1000), ("ObservedCounter", 1000));
            }, "CapCounterMismatchExecution", "자동 공격 한도로 교체");
        }

        [Test]
        public void CAP09_CAP10_MissingBasisOrAlteredCounter_IsRejected()
        {
            foreach (var (kind, _, standalone) in CapCases)
            {
                var r = Capped(kind, standalone, false);
                string label = $"{kind}/단독={standalone}";
                AssertRejected(r, x => x.AppliedSettings = null, "AppliedSettingsMissing", label);
                AssertRejected(r, x => x.Termination = null, "TerminationEvidenceMissing", label);
                AssertRejected(r, x => ForgeTermination(x, ("AppliedLimit", null)), "TerminationCapValuesIncomplete", label);
                AssertRejected(r, x => ForgeTermination(x, ("ObservedCounter", null)), "TerminationCapValuesIncomplete", label);
                AssertRejected(r, x => ForgeTermination(x, ("AppliedLimit", x.Termination.AppliedLimit + 1)), "CapLimitMismatchAppliedSettings", label);
                AssertRejected(r, x => ForgeTermination(x, ("ObservedCounter", x.Termination.ObservedCounter + 1)), "CapCounterMismatchExecution", label);
            }
        }

        [Test]
        public void CAP11_CAP12_CapAndFinishedOutcomes_CannotBeSwapped()
        {
            var win = Solo(Tempo());
            Assert.That(win.Outcome, Is.EqualTo(OfficialSimOutcome.Victory));
            AssertRejected(win, x => x.EndReason = x.Battles[0].EndReason = "TurnSafetyCap:200", "TerminationReasonMismatch", "승리에 한도 사유");
            AssertRejected(win, x => ForgeTermination(x, ("CapKind", OfficialSafetyCapKind.BattleTurn), ("AppliedLimit", 200), ("ObservedCounter", 201)), "TerminationCapContradictsOutcome", "승리에 한도 근거");
            // 정상 승리를 미완료로 바꾸면 한도에 닿은 흔적이 없다.
            AssertRejected(win, x =>
            {
                Relabel(x, OfficialSimOutcome.Unfinished, "TurnSafetyCap:200");
                ForgeTermination(x, ("CapKind", OfficialSafetyCapKind.BattleTurn), ("AppliedLimit", 200), ("ObservedCounter", 201));
            }, "CapNotReached", "승리를 한도 종료로");

            var capped = Capped(OfficialSafetyCapKind.BattleTurn, true, false);
            AssertRejected(capped, x =>
            {
                Relabel(x, OfficialSimOutcome.Victory, "BattleVictory");
                ForgeTermination(x, ("CapKind", OfficialSafetyCapKind.None), ("AppliedLimit", null), ("ObservedCounter", null));
            }, "LastOutcomeMismatchBattle", "한도 종료를 승리로");
            foreach (var (outcome, reason) in new[] { (OfficialSimOutcome.Defeat, "HPDepleted"), (OfficialSimOutcome.Forfeited, "Forfeited") })
                AssertRejected(capped, x => { Relabel(x, outcome, reason); ForgeTermination(x, ("CapKind", OfficialSafetyCapKind.None), ("AppliedLimit", null), ("ObservedCounter", null)); }, "LastOutcomeMismatchBattle", "한도 종료를 " + outcome);
        }

        private static void Relabel(OfficialSimResult r, OfficialSimOutcome outcome, string reason)
        {
            r.Outcome = r.Battles[0].SimOutcome = outcome;
            r.Classification = r.Battles[0].Classification = OfficialCoreSimulator.ClassificationOf(outcome);
            r.EndReason = r.Battles[0].EndReason = reason;
            ForgeTermination(r, ("Outcome", outcome), ("Reason", reason));
        }

        [Test]
        public void CAP13_BattleAndRunEvidence_MustDescribeTheSameStop()
        {
            var battleCap = Capped(OfficialSafetyCapKind.BattleTurn, false, false);
            AssertRejected(battleCap, x => x.Termination = With(x.Termination, ("OriginBattleIndex", -1)), "TerminationMismatchLastBattle", "전투 한도의 발생 위치 제거");
            AssertRejected(battleCap, x =>
            {
                x.EndReason = "RunCommandSafetyCap";
                x.AppliedSettings = With(x.AppliedSettings, ("RunCommandLimit", 1));
                x.Termination = With(x.Termination, ("Reason", "RunCommandSafetyCap"), ("CapKind", OfficialSafetyCapKind.RunCommands), ("AppliedLimit", 1), ("ObservedCounter", 2), ("OriginBattleIndex", -1), ("Turn", null));
            }, "TerminationMismatchLastBattle", "전투 한도를 런 한도로");

            var runCap = Capped(OfficialSafetyCapKind.RunCommands, false, false);
            Assert.That(runCap.Battles, Has.Count.GreaterThan(0));
            AssertRejected(runCap, x =>
            {
                x.EndReason = "TurnSafetyCap:200";
                x.Termination = With(x.Termination, ("Reason", "TurnSafetyCap:200"), ("CapKind", OfficialSafetyCapKind.BattleTurn), ("AppliedLimit", 200), ("ObservedCounter", 201));
            }, "TerminationBattleCapWithoutUnfinishedBattle", "런 한도를 전투 한도로");
        }

        [Test]
        public void CAP16_WhenSeveralLimitsAreReached_TurnComesBeforeActions_AndScopeBeforeRunCap()
        {
            // 두 한도가 처음부터 모두 도달한 상태: 실행 루프는 턴을 먼저 검사한다.
            var both = Solo(Tempo(), q => { q.MaxBattleTurnsSafetyLimit = 0; q.MaxActionsPerTurnSafetyLimit = 0; });
            Assert.That(both.EndReason, Is.EqualTo("TurnSafetyCap:0"));
            Assert.That(OfficialStateComparer.ValidateSimResult(both, false).IsValid, Is.True);
            AssertRejected(both, x =>
            {
                x.EndReason = x.Battles[0].EndReason = "ActionSafetyCap:0";
                ForgeTermination(x, ("Reason", "ActionSafetyCap:0"), ("CapKind", OfficialSafetyCapKind.ActionsPerTurn), ("ObservedCounter", 0));
            }, "CapPriorityViolation", "행동 한도를 먼저 적음");

            var runBoth = Run(Tempo(), q => { q.MaxRunCommandsSafetyLimit = 0; q.MaxBattleTurnsSafetyLimit = 0; });
            Assert.That(runBoth.EndReason, Is.EqualTo("RunCommandSafetyCap"), "전투에 들어가기 전에 런 한도가 먼저 걸린다");

            // 같은 지점에서 범위 완료와 런 한도가 모두 성립하면 범위 완료가 먼저다.
            var single = Run(Tempo(), q => { q.Scope = OfficialSimScope.SingleBattle; });
            Assert.That(single.Outcome, Is.EqualTo(OfficialSimOutcome.ScopeCompleted));
            int used = single.CommandExecutions.Count(x => x.BattleIndex < 0);
            var tight = Run(Tempo(), q => { q.Scope = OfficialSimScope.SingleBattle; q.MaxRunCommandsSafetyLimit = used; });
            Assert.That(tight.Outcome, Is.EqualTo(OfficialSimOutcome.ScopeCompleted));
            AssertRejected(tight, x =>
            {
                x.Outcome = OfficialSimOutcome.Unfinished;
                x.Classification = OfficialCoreSimulator.ClassificationOf(x.Outcome);
                x.EndReason = "RunCommandSafetyCap";
                x.Termination = With(x.Termination, ("Outcome", x.Outcome), ("Reason", x.EndReason), ("CapKind", OfficialSafetyCapKind.RunCommands), ("AppliedLimit", used), ("ObservedCounter", used + 1));
            }, "CapPriorityViolation", "범위 완료를 런 한도로");
        }

        [Test]
        public void CAP_RequestMutatedDuringExecution_DoesNotChangeAppliedLimits()
        {
            var request = new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 2026L, BattleSeed = 2026, MaxBattleTurnsSafetyLimit = 2 };
            var policy = new ScriptedCommandPolicy("test-exec06-mutate", null, (_, legal) =>
            {
                request.MaxBattleTurnsSafetyLimit = 100;
                request.EncounterId = "ENC.F1.N2";
                request.RecordCommandTrace = false;
                return legal.First(c => c.Kind == OfficialSimCommandKind.EndTurn);
            });
            var r = _simulator.RunBattle(request, policy);
            Assert.That(r.EndReason, Is.EqualTo("TurnSafetyCap:2"));
            Assert.That(r.AppliedSettings.BattleTurnLimit, Is.EqualTo(2));
            Assert.That(r.Battles[0].EncounterId, Is.EqualTo("ENC.F1.N1"));
            Assert.That(OfficialStateComparer.ValidateSimResult(r, false).IsValid, Is.True);

            // 바뀐 요청과 대조하면 어긋난 값만 정확히 지목한다.
            var origin = OfficialStateComparer.ValidateSimResultAgainstRequest(r, request, policy, _catalog);
            Assert.That(origin.IsValid, Is.False);
            Assert.That(origin.Issues.Select(x => x.Split(':')[0]), Is.EquivalentTo(new[] { "AppliedSettingsMismatchRequest.BattleTurnLimit", "AppliedSettingsMismatchRequest.EncounterId", "AppliedSettingsMismatchRequest.RecordCommandTrace" }));
        }
    }
}
