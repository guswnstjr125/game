using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using DarkLegion.Sim;
using NUnit.Framework;
using static DarkLegion.Core.Tests.Imp061aRecordForge;

namespace DarkLegion.Core.Tests
{
    /// <summary>PM-F05-02 — 자동 공격 호출 기록과 실제 명령·Core JU의 일대일 대응 (AA-01~AA-20).</summary>
    public sealed partial class Imp061aExec06ExecutionProvenanceTests
    {
        /// <summary>수동 공격 → 한 단계 → 전체 순서로 돌려가며 써서 세 종류의 공격 JU를 한 결과에 섞는다.</summary>
        private static ScriptedCommandPolicy MixedAttacks(string id)
        {
            int n = 0;
            return new ScriptedCommandPolicy("test-exec06-" + id, null, (_, legal) =>
            {
                var card = legal.FirstOrDefault(c => c.Kind == OfficialSimCommandKind.PlayCard) ?? legal.FirstOrDefault(c => c.Kind == OfficialSimCommandKind.ResolveDiscard);
                if (card != null) return card;
                var order = new[] { OfficialSimCommandKind.Attack, OfficialSimCommandKind.AutoAttackStep, OfficialSimCommandKind.AutoAttackAll };
                var attack = legal.FirstOrDefault(c => c.Kind == order[n % 3]);
                if (attack != null) { n++; return attack; }
                return legal.FirstOrDefault(c => c.Kind == OfficialSimCommandKind.EndTurn) ?? legal.First();
            });
        }

        private OfficialSimResult MixedFloor(bool boundaries) => _simulator.Run(new OfficialSimRequest
        {
            ClassId = "NEC", Seed = 2026L, Scope = OfficialSimScope.UpToFloor, MaxFloor = 1, RecordBoundaryStates = boundaries
        }, MixedAttacks("mixed"));

        private static OfficialCommandExecutionRecord FirstOf(OfficialSimResult r, OfficialSimCommandKind kind, int battle = 0) =>
            r.CommandExecutions.First(x => x.BattleIndex == battle && x.Command.Kind == kind);

        private static int TraceIndex(OfficialSimResult r, int battle, Func<OfficialAutoAttackInvocationRecord, bool> match)
        {
            int k = r.Battles[battle].AutoAttackTrace.FindIndex(x => match(x));
            Assert.That(k, Is.GreaterThanOrEqualTo(0), "변조할 정상 기록이 있어야 한다");
            return k;
        }

        [Test]
        public void AA01_AA02_AA04_AA19_AA20_EveryInvocation_MatchesOneCommandAndItsJudgments()
        {
            int step = 0, all = 0, multi = 0, manual = 0, ended = 0, special = 0, boss = 0;
            var runs = new List<OfficialSimResult> { MixedFloor(true), MixedFloor(false), Solo(MixedAttacks("solo-mixed")), Imp061aFullRunFixture.Victory(_simulator, _catalog, 2026L) };
            foreach (long seed in new[] { 2027L, 2028L })
                runs.Add(_simulator.Run(new OfficialSimRequest { ClassId = "HOL", Seed = seed, Scope = OfficialSimScope.UpToFloor, MaxFloor = 1 }, AutoAll("aa-hol")));
            foreach (var r in runs)
            {
                var v = OfficialStateComparer.ValidateSimResult(r, r.BoundaryStatesRecorded);
                Assert.That(v.IsValid, Is.True, string.Join("; ", v.Issues));
                for (int b = 0; b < r.Battles.Count; b++)
                {
                    var battle = r.Battles[b];
                    var auto = r.CommandExecutions.Where(x => x.BattleIndex == b && (x.Command.Kind == OfficialSimCommandKind.AutoAttackStep || x.Command.Kind == OfficialSimCommandKind.AutoAttackAll)).ToList();
                    Assert.That(battle.AutoAttackTrace.Select(x => x.CommandIndex), Is.EqualTo(auto.Select(x => x.CommandIndex)));
                    foreach (var inv in battle.AutoAttackTrace)
                    {
                        for (int ju = inv.FirstJuSequence; ju <= inv.LastJuSequence; ju++)
                            Assert.That(battle.EventLog.Batches[ju - 1].InputActionKind, Is.EqualTo("Attack"));
                        Assert.That(inv.LastJuSequence - inv.FirstJuSequence + 1, Is.EqualTo(inv.StepCount));
                        if (inv.IsAutoAll) all++; else step++;
                        if (inv.StepCount > 1) multi++;
                        if (inv.StopReason == AutoAttackStop.BattleEnded) ended++;
                    }
                    manual += r.CommandExecutions.Count(x => x.BattleIndex == b && x.Command.Kind == OfficialSimCommandKind.Attack);
                    if (battle.Kind == NodeKind.Event && battle.AutoAttackTrace.Count > 0) special++;
                    if (battle.Kind == NodeKind.Boss && battle.AutoAttackTrace.Count > 0) boss++;
                }
            }
            TestContext.WriteLine($"AA_CONTROLS|step={step}|all={all}|multi={multi}|manual={manual}|battleEnded={ended}|specialBattles={special}|bossBattles={boss}");
            Assert.That(new[] { step, all, multi, manual, ended, special, boss }, Has.All.GreaterThan(0), "대조군이 모든 갈래를 실제로 지나야 한다");
        }

        [Test]
        public void AA03_ZeroStepAutoAttack_IsNeverALegalCommand_AndForgedZeroIsRejected()
        {
            // 공격할 대상이 없으면 Core가 멈춤을 답하고, 열거기는 자동 공격을 합법 명령에 넣지 않는다. 0단계 호출은 정상 기록에 없다.
            var adapter = _simulator.OpenBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 2026L, BattleSeed = 2026 });
            Assert.That(adapter.Session.NextAutoAttack(null).Stop, Is.EqualTo(AutoAttackStop.NoAttacker));
            var legal = adapter.GetLegalCommands();
            Assert.That(legal.Any(c => c.Kind == OfficialSimCommandKind.AutoAttackAll || c.Kind == OfficialSimCommandKind.AutoAttackStep), Is.False);
            var forced = new OfficialSimCommand(OfficialSimCommandKind.AutoAttackAll, "battle:auto_attack_all");
            Assert.That(adapter.TryExecute(forced, legal, out _), Is.EqualTo(OfficialSimOutcome.IllegalCommand));
            Assert.That(adapter.AutoAttackStepsExecuted, Is.EqualTo(0));

            var r = MixedFloor(false);
            int k = TraceIndex(r, 0, x => x.IsAutoAll);
            int cmd = r.Battles[0].AutoAttackTrace[k].CommandIndex;
            AssertRejected(r, x =>
            {
                EditInvocation(x, 0, k, ("StepCount", 0), ("FirstJuSequence", 0), ("LastJuSequence", 0));
                EditCommand(x, cmd, ("AutoAttackSteps", 0), ("FirstJuSequence", 0), ("LastJuSequence", 0));
            }, "JudgmentsMismatchCommandKind", "0단계 위조");
        }

        [Test]
        public void AA05_ThroughAA13_WrongDuplicateMissingOrForeignCommand_IsRejected([Values(true, false)] bool boundaries)
        {
            var r = MixedFloor(boundaries);
            var trace = r.Battles[0].AutoAttackTrace;
            Assert.That(trace.Count, Is.GreaterThan(1));
            Assert.That(r.Battles.Count, Is.GreaterThan(1));
            void Reject(Action<OfficialSimResult> t, string code, string label) => AssertRejected(r, t, code, label, boundaries);

            foreach (int index in new[] { 0, -1, r.CommandsExecuted + 1 })
                Reject(x => EditInvocation(x, 0, 0, ("CommandIndex", index)), "CommandIndexOutOfRange", "AA-05 범위 밖 " + index);
            Reject(x => EditInvocation(x, 0, 0, ("CommandIndex", FirstOf(r, OfficialSimCommandKind.Attack).CommandIndex)), "CommandIsNotAutoAttack", "AA-06 수동 공격");
            Reject(x => EditInvocation(x, 0, 0, ("CommandIndex", FirstOf(r, OfficialSimCommandKind.EndTurn).CommandIndex)), "CommandIsNotAutoAttack", "AA-07 턴 종료");
            Reject(x => EditInvocation(x, 0, 0, ("CommandIndex", FirstOf(r, OfficialSimCommandKind.PlayCard).CommandIndex)), "CommandIsNotAutoAttack", "AA-07 카드");
            Reject(x => EditInvocation(x, 0, 0, ("CommandIndex", trace[1].CommandIndex)), "InvocationOrderMismatch", "AA-08 다른 자동 공격");
            foreach (bool all in new[] { true, false })
                Reject(x => EditInvocation(x, 0, TraceIndex(r, 0, i => i.IsAutoAll == all), ("IsAutoAll", !all)), "IsAutoAllMismatchCommand", "AA-09 반전 " + all);
            Reject(x => x.Battles[0].AutoAttackTrace.Insert(1, trace[0]), "DuplicateInvocation", "AA-10 중복");
            Reject(x => x.Battles[0].AutoAttackTrace.RemoveAt(1), "InvocationMissing", "AA-11 누락");
            Reject(x => { var t = x.Battles[0].AutoAttackTrace; (t[0], t[1]) = (t[1], t[0]); }, "InvocationOrderMismatch", "AA-12 순서");
            Reject(x => EditInvocation(x, 0, 0, ("CommandIndex", r.Battles[1].AutoAttackTrace[0].CommandIndex)), "CommandBelongsToOtherBattle", "AA-13 다른 전투의 명령");
            Reject(x => EditInvocation(x, 0, 0, ("CommandIndex", 1)), "CommandBelongsToOtherBattle", "AA-13 런 명령");
            Reject(x => (x.Battles[0].AutoAttackTrace[0], x.Battles[1].AutoAttackTrace[0]) = (x.Battles[1].AutoAttackTrace[0], x.Battles[0].AutoAttackTrace[0]), "CommandBelongsToOtherBattle", "AA-13 전투끼리 교환");
        }

        [Test]
        public void AA14_ThroughAA19_JudgmentsAndStopReason_CannotBeStolenOrForged([Values(true, false)] bool boundaries)
        {
            var r = MixedFloor(boundaries);
            void Reject(Action<OfficialSimResult> t, string code, string label) => AssertRejected(r, t, code, label, boundaries);
            var stepRec = FirstOf(r, OfficialSimCommandKind.AutoAttackStep);
            var manual = FirstOf(r, OfficialSimCommandKind.Attack);
            int k = TraceIndex(r, 0, i => i.CommandIndex == stepRec.CommandIndex);

            // AA-14: 다른 전투의 세션으로 옮긴 명령·JU
            Reject(x => EditCommand(x, stepRec.CommandIndex, ("SessionSequence", stepRec.SessionSequence + 1)), "SessionSequenceMismatch", "AA-14 세션 번호");
            Reject(x => EditCommand(x, stepRec.CommandIndex, ("BattleIndex", 1)), "BattleOwnerMismatch", "AA-14 전투 소유자");

            // AA-15: 수동 공격이 만든 JU를 자동 공격 결과로 주장. 호출 기록만, 명령 기록까지 함께 두 단계로 위조한다.
            Reject(x => EditInvocation(x, 0, k, ("FirstJuSequence", manual.FirstJuSequence), ("LastJuSequence", manual.LastJuSequence)), "JuOwnedByOtherCommand", "AA-15 호출 기록");
            Reject(x =>
            {
                EditInvocation(x, 0, k, ("FirstJuSequence", manual.FirstJuSequence), ("LastJuSequence", manual.LastJuSequence));
                EditCommand(x, stepRec.CommandIndex, ("FirstJuSequence", manual.FirstJuSequence), ("LastJuSequence", manual.LastJuSequence));
            }, "JuRangeNotContiguous", "AA-15 명령 기록까지");

            // AA-16: 단계 수와 JU 구간을 함께 늘려 이웃 JU를 흡수
            Reject(x => EditInvocation(x, 0, k, ("StepCount", 2), ("LastJuSequence", stepRec.LastJuSequence + 1)), "StepCountMismatchExecutor", "AA-16 호출 기록");
            Reject(x =>
            {
                EditInvocation(x, 0, k, ("StepCount", 2), ("LastJuSequence", stepRec.LastJuSequence + 1));
                EditCommand(x, stepRec.CommandIndex, ("AutoAttackSteps", 2), ("LastJuSequence", stepRec.LastJuSequence + 1));
                x.Battles[0].AutoAttackSteps++;
            }, "JuRangeNotContiguous", "AA-16 명령 기록·합계까지");

            // AA-17: 정지 사유. 요약 필드가 아니라 실행 직후 Core가 답한 값과 맞춘다.
            foreach (AutoAttackStop stop in Enum.GetValues(typeof(AutoAttackStop)))
            {
                foreach (int t in new[] { TraceIndex(r, 0, i => i.IsAutoAll), k })
                {
                    if (r.Battles[0].AutoAttackTrace[t].StopReason == stop) continue;
                    Reject(x => EditInvocation(x, 0, t, ("StopReason", stop)), "StopReasonMismatchCore", $"AA-17 {stop}/{t}");
                }
            }
            int last = r.Battles[0].AutoAttackTrace.Count - 1;
            var lastInv = r.Battles[0].AutoAttackTrace[last];
            Assert.That(lastInv.StopReason, Is.Not.EqualTo(AutoAttackStop.NoTarget));
            Reject(x => { EditInvocation(x, 0, last, ("StopReason", AutoAttackStop.NoTarget)); x.Battles[0].LastAutoAttackStop = AutoAttackStop.NoTarget; }, "StopReasonMismatchCore", "AA-17 요약까지 함께");
            var all = r.CommandExecutions.First(x => x.BattleIndex == 0 && x.Command.Kind == OfficialSimCommandKind.AutoAttackAll && x.AutoAttackBlockAfter == AutoAttackStop.NoAttacker);
            Reject(x => EditCommand(x, all.CommandIndex, ("AutoAttackBlockAfter", AutoAttackStop.BattleEnded)), "CoreAutoAttackBlockContradictsOutcome", "AA-17 Core 답까지");
        }

        [Test]
        public void AA17_SafetyCapStop_IsDistinguishedFromCoreStops()
        {
            var r = Capped(OfficialSafetyCapKind.AutoAttackSteps, true, false);
            var inv = r.Battles[0].AutoAttackTrace.Last();
            var rec = r.CommandExecutions[inv.CommandIndex - 1];
            Assert.That(inv.StopReason, Is.EqualTo(AutoAttackStop.StopRequested));
            Assert.That(rec.AutoAttackBlockAfter, Is.EqualTo(AutoAttackStop.None), "한도로 멈췄다면 Core는 아직 공격할 수 있다고 답한다");
            Assert.That(rec.ExecutionOutcome, Is.EqualTo(OfficialSimOutcome.Unfinished));
            AssertRejected(r, x => { EditInvocation(x, 0, x.Battles[0].AutoAttackTrace.Count - 1, ("StopReason", AutoAttackStop.NoAttacker)); x.Battles[0].LastAutoAttackStop = AutoAttackStop.NoAttacker; }, "StopReasonMismatchCore", "한도 정지를 자연 정지로");
        }

        [Test]
        public void AA_ErrorAndIllegalRuns_KeepTheirInvocationCorrespondence()
        {
            var inner = AutoAll("aa-ill-inner");
            bool attacked = false;
            var illegalAfterAuto = new ScriptedCommandPolicy("test-exec06-aa-ill", null, (state, legal) =>
            {
                if (attacked) return new OfficialSimCommand(OfficialSimCommandKind.EndTurn, "forged");
                var chosen = inner.SelectCommand(state, legal);
                attacked = chosen.Kind == OfficialSimCommandKind.AutoAttackAll;
                return chosen;
            });
            foreach (var r in new[]
            {
                Solo(illegalAfterAuto),
                Run(AutoAll("aa-err"), q => q.MemoryFileSystem = new SimMemoryFileSystem { ShouldFailWrite = (_, c) => c >= 4 })
            })
            {
                Assert.That(r.Outcome, Is.EqualTo(OfficialSimOutcome.IllegalCommand).Or.EqualTo(OfficialSimOutcome.SimulationError));
                Assert.That(r.Battles[0].AutoAttackTrace, Is.Not.Empty);
                AssertRejected(r, x => EditInvocation(x, 0, 0, ("CommandIndex", 10_000)), "CommandIndexOutOfRange", r.Outcome.ToString());
            }
        }
    }
}
