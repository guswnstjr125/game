using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using DarkLegion.Core;
using DarkLegion.Sim;
using NUnit.Framework;

namespace DarkLegion.Core.Tests
{
    /// <summary>
    /// IMP-061A EXEC-03 — REPRODUCIBILITY INTEGRITY AND COMPLETENESS (R01~R10 종합 검증 시험 세트).
    /// 계층 A(단일 실행 독립 유효성), 계층 B(결정적 일치), 계층 C(관측·비교 신뢰성 및 비침습성),
    /// 정책 독립성(72순열·216회), 추가 경계 사례, 후속 MS-08 소비자 적격성을 검증한다.
    /// 제품 Core 규칙·정책 가중치·공식 데이터·저장 계약·LegacyBotRegression을 변경하지 않는다.
    /// </summary>
    [TestFixture]
    [Category("IMP_061A")]
    [Category("IMP_061A_EXEC03")]
    public sealed class Imp061aExec03IntegrityTests
    {
        private const string ExpectedOfficialFingerprint = "9dfbde9774018daee13fb9d773f5867767b78cabb5d9079d86b2ec2d10d20b9b";
        private static readonly string[] AllClasses = { "NEC", "ELE", "BEA", "HOL" };
        private static readonly long[] FixedSeeds = { 2026L, 2027L, 2028L };

        private static readonly string[][] SixPolicyPermutations =
        {
            new[] { OfficialStrategyPolicyIds.Tempo, OfficialStrategyPolicyIds.Survive, OfficialStrategyPolicyIds.Synergy },
            new[] { OfficialStrategyPolicyIds.Tempo, OfficialStrategyPolicyIds.Synergy, OfficialStrategyPolicyIds.Survive },
            new[] { OfficialStrategyPolicyIds.Survive, OfficialStrategyPolicyIds.Tempo, OfficialStrategyPolicyIds.Synergy },
            new[] { OfficialStrategyPolicyIds.Survive, OfficialStrategyPolicyIds.Synergy, OfficialStrategyPolicyIds.Tempo },
            new[] { OfficialStrategyPolicyIds.Synergy, OfficialStrategyPolicyIds.Tempo, OfficialStrategyPolicyIds.Survive },
            new[] { OfficialStrategyPolicyIds.Synergy, OfficialStrategyPolicyIds.Survive, OfficialStrategyPolicyIds.Tempo }
        };

        private OfficialProductCatalog _catalog;
        private OfficialCoreSimulator _simulator;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            _catalog = DesignDataFiles.LoadOfficial();
            _simulator = new OfficialCoreSimulator(_catalog);
        }

        // =========================================================================
        // R01 — 필수 경계 완전성 (부정 10종 + 정상/수명주기 경계)
        // =========================================================================

        [Test]
        public void R01_N01_N10_MissingRequiredBoundaries_BothSidesIdenticalAndRenumbered_AllRejected()
        {
            var run = RunFloor1WithBoundaries("NEC", OfficialStrategyPolicyIds.Tempo, 2026L);
            Assert.That(OfficialStateComparer.ValidateSimResult(run, requireBoundaryStates: true).IsValid, Is.True);
            Assert.That(run.Battles.Count, Is.GreaterThanOrEqualTo(2), "복수 전투 런 기준선 필요");

            // N01: 양측 RunInitial 동일 누락 (+ 순번 재부여)
            {
                var dropped = Renumber(run.BoundaryStates.Where(r => r.BoundaryKind != OfficialBoundaryKind.RunInitial));
                AssertBothSidesRejected("R01_N01_MissingRunInitial", dropped, run.CommandsExecuted, run.Battles.Count, run.ExecutedCommands, isStandalone: false, expectedIssueSubstring: "MissingRunInitial");
            }

            // N02: 양측 RunFinal 동일 누락 (+ 순번 재부여)
            {
                var dropped = Renumber(run.BoundaryStates.Where(r => r.BoundaryKind != OfficialBoundaryKind.RunFinal));
                AssertBothSidesRejected("R01_N02_MissingRunFinal", dropped, run.CommandsExecuted, run.Battles.Count, run.ExecutedCommands, isStandalone: false, expectedIssueSubstring: "MissingRunFinal");
            }

            // N03: 양측 특정 전투(battle#1)의 BattleInitial 동일 누락 (+ 순번 재부여)
            {
                var dropped = Renumber(run.BoundaryStates.Where(r => !(r.BoundaryKind == OfficialBoundaryKind.BattleInitial && r.BattleIndex == 1)));
                AssertBothSidesRejected("R01_N03_MissingBattleInitial", dropped, run.CommandsExecuted, run.Battles.Count, run.ExecutedCommands, isStandalone: false, expectedIssueSubstring: "OutsideActiveBattle");
            }

            // N04: 양측 특정 전투(battle#0)의 BattleFinal 동일 누락 (+ 순번 재부여)
            {
                var dropped = Renumber(run.BoundaryStates.Where(r => !(r.BoundaryKind == OfficialBoundaryKind.BattleFinal && r.BattleIndex == 0)));
                AssertBothSidesRejected("R01_N04_MissingBattleFinal", dropped, run.CommandsExecuted, run.Battles.Count, run.ExecutedCommands, isStandalone: false, expectedIssueSubstring: "UnclosedBattle");
            }

            // N05: 양측 동일 명령의 Before 누락 (런 명령 & 전투 명령, 순번 재부여)
            {
                int runBeforeIdx = run.BoundaryStates.FindIndex(r => r.BoundaryKind == OfficialBoundaryKind.BeforeRunCommand);
                var dropRunBefore = Renumber(run.BoundaryStates.Where((_, i) => i != runBeforeIdx));
                AssertBothSidesRejected("R01_N05a_MissingBeforeRunCommand", dropRunBefore, run.CommandsExecuted, run.Battles.Count, run.ExecutedCommands, isStandalone: false, expectedIssueSubstring: "AfterRunCommandWithoutMatchingBefore");

                int battleBeforeIdx = run.BoundaryStates.FindIndex(r => r.BoundaryKind == OfficialBoundaryKind.BeforeBattleCommand);
                var dropBattleBefore = Renumber(run.BoundaryStates.Where((_, i) => i != battleBeforeIdx));
                AssertBothSidesRejected("R01_N05b_MissingBeforeBattleCommand", dropBattleBefore, run.CommandsExecuted, run.Battles.Count, run.ExecutedCommands, isStandalone: false, expectedIssueSubstring: "AfterBattleCommandWithoutMatchingBefore");
            }

            // N06: 양측 동일 명령의 After 누락 (런 명령 & 전투 명령, 순번 재부여)
            {
                int runAfterIdx = run.BoundaryStates.FindIndex(r => r.BoundaryKind == OfficialBoundaryKind.AfterRunCommand);
                var dropRunAfter = Renumber(run.BoundaryStates.Where((_, i) => i != runAfterIdx));
                AssertBothSidesRejected("R01_N06a_MissingAfterRunCommand", dropRunAfter, run.CommandsExecuted, run.Battles.Count, run.ExecutedCommands, isStandalone: false, expectedIssueSubstring: "UnclosedBeforeRunCommand");

                int battleAfterIdx = run.BoundaryStates.FindIndex(r => r.BoundaryKind == OfficialBoundaryKind.AfterBattleCommand);
                var dropBattleAfter = Renumber(run.BoundaryStates.Where((_, i) => i != battleAfterIdx));
                AssertBothSidesRejected("R01_N06b_MissingAfterBattleCommand", dropBattleAfter, run.CommandsExecuted, run.Battles.Count, run.ExecutedCommands, isStandalone: false, expectedIssueSubstring: "UnclosedBeforeBattleCommand");
            }

            // N07: 필수 경계 전체가 비어 있는 기록
            {
                var valEmpty = OfficialStateComparer.ValidateBoundaryTrace(Array.Empty<OfficialBoundaryStateRecord>(), run.CommandsExecuted, run.Battles.Count, isStandaloneBattle: false);
                Assert.That(valEmpty.Status, Is.EqualTo(OfficialRecordValidationStatus.MissingRequiredRecord));
                Assert.That(valEmpty.IsComparable, Is.False);
                var cmpEmpty = OfficialStateComparer.CompareBoundaryStates(Array.Empty<OfficialBoundaryStateRecord>(), Array.Empty<OfficialBoundaryStateRecord>(), run.CommandsExecuted, run.CommandsExecuted);
                Assert.That(cmpEmpty.IsComparable, Is.False);
                Assert.That(cmpEmpty.IsEquivalent, Is.False);
            }

            // N08: 실제 전투 수와 경계 기록의 전투 수 불일치
            {
                var valWrongBattles = OfficialStateComparer.ValidateBoundaryTrace(run.BoundaryStates, run.CommandsExecuted, expectedBattles: run.Battles.Count + 1, isStandaloneBattle: false);
                Assert.That(valWrongBattles.IsValid, Is.False);
                Assert.That(valWrongBattles.Issues.Any(x => x.Contains("ObservedBattleCountMismatch")), Is.True);
            }

            // N09: 실제 실행 명령 수와 경계 기록의 명령 수 불일치
            {
                var valWrongCmds = OfficialStateComparer.ValidateBoundaryTrace(run.BoundaryStates, expectedCommands: run.CommandsExecuted + 1, expectedBattles: run.Battles.Count, isStandaloneBattle: false);
                Assert.That(valWrongCmds.IsValid, Is.False);
                Assert.That(valWrongCmds.Issues.Any(x => x.Contains("ObservedCommandCountMismatch")), Is.True);
            }

            // N10: 단독 전투에서도 BattleInitial / BattleFinal 양측 동일 누락 + 순번 재부여 검출
            {
                var battleRes = _simulator.RunBattle(new OfficialBattleSimRequest
                {
                    ClassId = "NEC",
                    EncounterId = "ENC.F1.N1",
                    RunSeed = 2026L,
                    BattleSeed = 2026,
                    RecordBoundaryStates = true
                }, OfficialStrategyPolicies.CreateTempo(_catalog));
                Assert.That(OfficialStateComparer.ValidateSimResult(battleRes, requireBoundaryStates: true).IsValid, Is.True);

                var dropInit = Renumber(battleRes.BoundaryStates.Where(r => r.BoundaryKind != OfficialBoundaryKind.BattleInitial));
                AssertBothSidesRejected("R01_N10a_StandaloneMissingBattleInitial", dropInit, battleRes.CommandsExecuted, 1, battleRes.ExecutedCommands, isStandalone: true);

                var dropFinal = Renumber(battleRes.BoundaryStates.Where(r => r.BoundaryKind != OfficialBoundaryKind.BattleFinal));
                AssertBothSidesRejected("R01_N10b_StandaloneMissingBattleFinal", dropFinal, battleRes.CommandsExecuted, 1, battleRes.ExecutedCommands, isStandalone: true);
            }
        }

        [Test]
        public void R01_P01_ZeroCommandAndLifecycleVariants_ValidBoundariesVerified()
        {
            // 명령 0건 런 (MaxRunCommandsSafetyLimit=0 -> 즉시 Unfinished, RunInitial + RunFinal만 존재)
            var zeroCmdRun = _simulator.Run(new OfficialSimRequest
            {
                ClassId = "NEC",
                Seed = 2026L,
                Scope = OfficialSimScope.UpToFloor,
                MaxFloor = 1,
                MaxRunCommandsSafetyLimit = 0,
                RecordBoundaryStates = true
            }, OfficialStrategyPolicies.CreateTempo(_catalog));

            Assert.That(zeroCmdRun.Outcome, Is.EqualTo(OfficialSimOutcome.Unfinished));
            Assert.That(zeroCmdRun.CommandsExecuted, Is.EqualTo(0));
            Assert.That(zeroCmdRun.Battles.Count, Is.EqualTo(0));
            Assert.That(zeroCmdRun.BoundaryStates.Count, Is.EqualTo(2));
            Assert.That(zeroCmdRun.BoundaryStates[0].BoundaryKind, Is.EqualTo(OfficialBoundaryKind.RunInitial));
            Assert.That(zeroCmdRun.BoundaryStates[1].BoundaryKind, Is.EqualTo(OfficialBoundaryKind.RunFinal));
            var valZero = OfficialStateComparer.ValidateSimResult(zeroCmdRun, requireBoundaryStates: true);
            Assert.That(valZero.IsValid, Is.True, string.Join("; ", valZero.Issues));
            Assert.That(valZero.IsNormalExecution, Is.True);

            // 명령 0건 단독 전투 (MaxBattleTurnsSafetyLimit=0 -> 즉시 Unfinished, BattleInitial + BattleFinal만 존재)
            var zeroCmdBattle = _simulator.RunBattle(new OfficialBattleSimRequest
            {
                ClassId = "NEC",
                EncounterId = "ENC.F1.N1",
                RunSeed = 2026L,
                BattleSeed = 2026,
                MaxBattleTurnsSafetyLimit = 0,
                RecordBoundaryStates = true
            }, OfficialStrategyPolicies.CreateTempo(_catalog));
            Assert.That(zeroCmdBattle.Outcome, Is.EqualTo(OfficialSimOutcome.Unfinished));
            Assert.That(zeroCmdBattle.CommandsExecuted, Is.EqualTo(0));
            Assert.That(zeroCmdBattle.BoundaryStates.Count, Is.EqualTo(2));
            Assert.That(zeroCmdBattle.BoundaryStates[0].BoundaryKind, Is.EqualTo(OfficialBoundaryKind.BattleInitial));
            Assert.That(zeroCmdBattle.BoundaryStates[1].BoundaryKind, Is.EqualTo(OfficialBoundaryKind.BattleFinal));
            var valZeroBattle = OfficialStateComparer.ValidateSimResult(zeroCmdBattle, requireBoundaryStates: true);
            Assert.That(valZeroBattle.IsValid, Is.True, string.Join("; ", valZeroBattle.Issues));
        }

        // =========================================================================
        // R02 — 경계 중복 및 순서 무결성 (부정 10종, 양측 동일 주입 포함)
        // =========================================================================

        [Test]
        public void R02_N01_N10_DuplicatesReorderingNestingAndAffiliationViolations_AllRejectedEvenWhenIdenticalOnBothSides()
        {
            var run = RunFloor1WithBoundaries("ELE", OfficialStrategyPolicyIds.Tempo, 2026L);
            Assert.That(run.Battles.Count, Is.GreaterThanOrEqualTo(2));

            // N01: 동일 Before 경계 중복 (양측 동일 + 순번 재부여)
            {
                int idx = run.BoundaryStates.FindIndex(r => r.BoundaryKind == OfficialBoundaryKind.BeforeBattleCommand);
                var dup = InsertCopyAt(run.BoundaryStates, idx, idx);
                AssertBothSidesRejected("R02_N01_DuplicateBefore", dup, run.CommandsExecuted, run.Battles.Count, run.ExecutedCommands, isStandalone: false);
            }

            // N02: 동일 After 경계 중복 (양측 동일 + 순번 재부여)
            {
                int idx = run.BoundaryStates.FindIndex(r => r.BoundaryKind == OfficialBoundaryKind.AfterBattleCommand);
                var dup = InsertCopyAt(run.BoundaryStates, idx, idx);
                AssertBothSidesRejected("R02_N02_DuplicateAfter", dup, run.CommandsExecuted, run.Battles.Count, run.ExecutedCommands, isStandalone: false);
            }

            // N03: 초기 경계 중복 (RunInitial & BattleInitial)
            {
                var dupRunInit = InsertCopyAt(run.BoundaryStates, 0, 1);
                AssertBothSidesRejected("R02_N03a_DuplicateRunInitial", dupRunInit, run.CommandsExecuted, run.Battles.Count, run.ExecutedCommands, isStandalone: false);

                int bInit = run.BoundaryStates.FindIndex(r => r.BoundaryKind == OfficialBoundaryKind.BattleInitial);
                var dupBattleInit = InsertCopyAt(run.BoundaryStates, bInit, bInit + 1);
                AssertBothSidesRejected("R02_N03b_DuplicateBattleInitial", dupBattleInit, run.CommandsExecuted, run.Battles.Count, run.ExecutedCommands, isStandalone: false);
            }

            // N04: 최종 경계 중복 (RunFinal & BattleFinal)
            {
                var dupRunFinal = InsertCopyAt(run.BoundaryStates, run.BoundaryStates.Count - 1, run.BoundaryStates.Count);
                AssertBothSidesRejected("R02_N04a_DuplicateRunFinal", dupRunFinal, run.CommandsExecuted, run.Battles.Count, run.ExecutedCommands, isStandalone: false);

                int bFinal = run.BoundaryStates.FindIndex(r => r.BoundaryKind == OfficialBoundaryKind.BattleFinal);
                var dupBattleFinal = InsertCopyAt(run.BoundaryStates, bFinal, bFinal + 1);
                AssertBothSidesRejected("R02_N04b_DuplicateBattleFinal", dupBattleFinal, run.CommandsExecuted, run.Battles.Count, run.ExecutedCommands, isStandalone: false);
            }

            // N05: Before / After 역순 (양측 동일 + 순번 재부여)
            {
                int bIdx = run.BoundaryStates.FindIndex(r => r.BoundaryKind == OfficialBoundaryKind.BeforeBattleCommand);
                var list = run.BoundaryStates.ToList();
                var tmp = list[bIdx];
                list[bIdx] = list[bIdx + 1];
                list[bIdx + 1] = tmp;
                var swapped = Renumber(list);
                AssertBothSidesRejected("R02_N05_BeforeAfterReversed", swapped, run.CommandsExecuted, run.Battles.Count, run.ExecutedCommands, isStandalone: false);
            }

            // N06: 서로 다른 전투의 경계 교환 / 잘못된 전투 소속
            {
                int b0Cmd = run.BoundaryStates.FindIndex(r => r.BoundaryKind == OfficialBoundaryKind.BeforeBattleCommand && r.BattleIndex == 0);
                int b1Cmd = run.BoundaryStates.FindIndex(r => r.BoundaryKind == OfficialBoundaryKind.BeforeBattleCommand && r.BattleIndex == 1);
                Assert.That(b0Cmd, Is.GreaterThan(0));
                Assert.That(b1Cmd, Is.GreaterThan(b0Cmd));
                var list = run.BoundaryStates.ToList();
                var tmp = list[b0Cmd];
                list[b0Cmd] = list[b1Cmd];
                list[b1Cmd] = tmp;
                var crossSwapped = Renumber(list);
                AssertBothSidesRejected("R02_N06_CrossBattleSwapped", crossSwapped, run.CommandsExecuted, run.Battles.Count, run.ExecutedCommands, isStandalone: false);
            }

            // N07: 명령 인덱스 변조 (건너뛰기)
            {
                int idx = run.BoundaryStates.FindIndex(r => r.BoundaryKind == OfficialBoundaryKind.BeforeBattleCommand);
                var list = run.BoundaryStates.ToList();
                var orig = list[idx];
                list[idx] = CloneBoundary(orig, commandIndex: orig.CommandIndex + 5);
                AssertBothSidesRejected("R02_N07_CommandIndexSkipped", list, run.CommandsExecuted, run.Battles.Count, run.ExecutedCommands, isStandalone: false);
            }

            // N08: 전투 시작 전 전투 명령 경계 / 전투 종료 후 추가 전투 명령 / 런 종료 후 추가 경계 (+ 순번 재부여)
            {
                int bInit = run.BoundaryStates.FindIndex(r => r.BoundaryKind == OfficialBoundaryKind.BattleInitial);
                var bCmd = run.BoundaryStates.First(r => r.BoundaryKind == OfficialBoundaryKind.BeforeBattleCommand);
                var beforeInitList = run.BoundaryStates.ToList();
                beforeInitList.Insert(bInit, bCmd);
                AssertBothSidesRejected("R02_N08a_BattleCommandBeforeBattleInitial", Renumber(beforeInitList), run.CommandsExecuted, run.Battles.Count, run.ExecutedCommands, isStandalone: false);

                int bFinal = run.BoundaryStates.FindIndex(r => r.BoundaryKind == OfficialBoundaryKind.BattleFinal);
                var afterFinalList = run.BoundaryStates.ToList();
                afterFinalList.Insert(bFinal + 1, bCmd);
                AssertBothSidesRejected("R02_N08b_BattleCommandAfterBattleFinal", Renumber(afterFinalList), run.CommandsExecuted, run.Battles.Count, run.ExecutedCommands, isStandalone: false);

                var runCmd = run.BoundaryStates.First(r => r.BoundaryKind == OfficialBoundaryKind.BeforeRunCommand);
                var afterRunFinal = run.BoundaryStates.ToList();
                afterRunFinal.Add(runCmd);
                AssertBothSidesRejected("R02_N08c_RunCommandAfterRunFinal", Renumber(afterRunFinal), run.CommandsExecuted, run.Battles.Count, run.ExecutedCommands, isStandalone: false);
            }

            // N09 & N10: 스냅샷 종류 불일치 (BeforeRunCommand에 BattleSnapshot 부착)
            {
                int rIdx = run.BoundaryStates.FindIndex(r => r.BoundaryKind == OfficialBoundaryKind.BeforeRunCommand);
                var anyBattleSnap = run.Battles[0].FinalBattleSnapshot;
                var list = run.BoundaryStates.ToList();
                var o = list[rIdx];
                list[rIdx] = new OfficialBoundaryStateRecord(
                    o.Sequence, o.CommandIndex, o.Command, o.Phase, o.NodeId, o.EncounterId, o.BattleIndex, o.BoundaryKind,
                    runSnapshot: null, battleSnapshot: anyBattleSnap, executionOutcome: o.ExecutionOutcome);
                AssertBothSidesRejected("R02_N09_SnapshotKindMismatch", list, run.CommandsExecuted, run.Battles.Count, run.ExecutedCommands, isStandalone: false);
            }
        }

        // =========================================================================
        // R03 — 명령과 상태 대응 무결성 (부정 7종 + 불변성 + RecordCommandTrace=false 호환)
        // =========================================================================

        [Test]
        public void R03_N01_N07_CommandToStateCorrespondenceAndContinuity_AllViolationsRejected()
        {
            var battleRes = _simulator.RunBattle(new OfficialBattleSimRequest
            {
                ClassId = "NEC",
                EncounterId = "ENC.F1.N1",
                RunSeed = 2026L,
                BattleSeed = 2026,
                RecordBoundaryStates = true
            }, OfficialStrategyPolicies.CreateTempo(_catalog));
            Assert.That(OfficialStateComparer.ValidateSimResult(battleRes, requireBoundaryStates: true).IsValid, Is.True);
            Assert.That(battleRes.ExecutedCommands.Count, Is.GreaterThanOrEqualTo(3));

            int firstBeforeIdx = battleRes.BoundaryStates.FindIndex(r => r.BoundaryKind == OfficialBoundaryKind.BeforeBattleCommand);
            var origBefore = battleRes.BoundaryStates[firstBeforeIdx];
            var origCmd = origBefore.Command;

            // N01: 명령 종류 동일, 실제 대상 인자(TargetUnitId / PickKeys) 상이
            {
                var diffTargetCmd = new OfficialSimCommand(
                    origCmd.Kind, origCmd.Key,
                    origCmd.CardInstanceId, origCmd.CardId, origCmd.CardInputType,
                    pickKeys: new[] { "MUTATED_TARGET" },
                    attackerUnitId: origCmd.AttackerUnitId,
                    targetUnitId: "MUTATED_ENEMY",
                    choiceIndex: origCmd.ChoiceIndex,
                    targetId: origCmd.TargetId,
                    removeCardInstanceId: origCmd.RemoveCardInstanceId,
                    generation: origCmd.Generation);
                var mutated = battleRes.BoundaryStates.ToList();
                mutated[firstBeforeIdx] = CloneBoundary(origBefore, command: diffTargetCmd);
                var cmp = OfficialStateComparer.CompareBoundaryStates(battleRes.BoundaryStates, mutated, battleRes.CommandsExecuted, battleRes.CommandsExecuted, 1, 1, battleRes.ExecutedCommands, battleRes.ExecutedCommands, true);
                Assert.That(cmp.IsEquivalent, Is.False);
            }

            // N02: 명령 Key 동일, 실제 CardInstanceId 상이 (Before/After 모두 동일하게 변조해도 ExecutedCommands 대조에서 양측 동일 거부!)
            {
                var diffInstCmd = new OfficialSimCommand(
                    origCmd.Kind, origCmd.Key,
                    cardInstanceId: origCmd.CardInstanceId + 777,
                    cardId: origCmd.CardId, cardInputType: origCmd.CardInputType,
                    pickKeys: origCmd.PickKeys,
                    attackerUnitId: origCmd.AttackerUnitId, targetUnitId: origCmd.TargetUnitId,
                    choiceIndex: origCmd.ChoiceIndex, targetId: origCmd.TargetId,
                    removeCardInstanceId: origCmd.RemoveCardInstanceId, generation: origCmd.Generation);
                var mutated = battleRes.BoundaryStates.ToList();
                mutated[firstBeforeIdx] = CloneBoundary(origBefore, command: diffInstCmd);
                mutated[firstBeforeIdx + 1] = CloneBoundary(mutated[firstBeforeIdx + 1], command: diffInstCmd);
                // 양측 동일 변조 + 원본 ExecutedCommands 대조 -> 실패!
                AssertBothSidesRejected("R03_N02_SameKeyDiffCardInstance", mutated, battleRes.CommandsExecuted, 1, battleRes.ExecutedCommands, isStandalone: true);
            }

            // N03 & N06 & N07: 서로 다른 명령의 상태 기록 교환 (양측 동일하게 잘못 연결된 명령-상태 기록 -> 연속성 검증에서 실패!)
            {
                int after1 = battleRes.BoundaryStates.FindIndex(r => r.BoundaryKind == OfficialBoundaryKind.AfterBattleCommand && r.CommandIndex == 1);
                int after2 = battleRes.BoundaryStates.FindIndex(r => r.BoundaryKind == OfficialBoundaryKind.AfterBattleCommand && r.CommandIndex == 2);
                Assert.That(after1, Is.GreaterThan(0));
                Assert.That(after2, Is.GreaterThan(after1));
                Assert.That(OfficialStateComparer.CompareBattle(battleRes.BoundaryStates[after1].BattleSnapshot, battleRes.BoundaryStates[after2].BattleSnapshot).IsEquivalent, Is.False);

                var swappedState = battleRes.BoundaryStates.ToList();
                var snap1 = swappedState[after1].BattleSnapshot;
                var snap2 = swappedState[after2].BattleSnapshot;
                swappedState[after1] = CloneBoundary(swappedState[after1], battleSnapshot: snap2);
                swappedState[after2] = CloneBoundary(swappedState[after2], battleSnapshot: snap1);
                AssertBothSidesRejected("R03_N03_N06_N07_SwappedCommandStatesBothSides", swappedState, battleRes.CommandsExecuted, 1, battleRes.ExecutedCommands, isStandalone: true);
            }

            // N04 & N05: 경계 기록은 정상이나 ExecutedCommands 변조 -> 실패
            {
                var forgedExecuted = battleRes.ExecutedCommands.ToList();
                forgedExecuted[0] = new OfficialSimCommand(
                    forgedExecuted[0].Kind, forgedExecuted[0].Key,
                    cardInstanceId: forgedExecuted[0].CardInstanceId + 1,
                    cardId: forgedExecuted[0].CardId, cardInputType: forgedExecuted[0].CardInputType,
                    pickKeys: forgedExecuted[0].PickKeys,
                    attackerUnitId: forgedExecuted[0].AttackerUnitId, targetUnitId: forgedExecuted[0].TargetUnitId,
                    choiceIndex: forgedExecuted[0].ChoiceIndex, targetId: forgedExecuted[0].TargetId,
                    removeCardInstanceId: forgedExecuted[0].RemoveCardInstanceId, generation: forgedExecuted[0].Generation + 1);
                AssertBothSidesRejected("R03_N05_ExecutedCommandsMutated", battleRes.BoundaryStates, battleRes.CommandsExecuted, 1, forgedExecuted, isStandalone: true);
            }
        }

        [Test]
        public void R03_P01_RecordBoundaryStatesWithoutCommandTrace_StillPreservesFullExecutedCommandsCorrespondence()
        {
            // EXEC03-R03-D01 수정 검증: RecordCommandTrace=false, RecordBoundaryStates=true여도 ExecutedCommands와 경계 대응이 완전해야 한다.
            var res = _simulator.Run(new OfficialSimRequest
            {
                ClassId = "HOL",
                Seed = 2026L,
                Scope = OfficialSimScope.UpToFloor,
                MaxFloor = 1,
                RecordCommandTrace = false,
                RecordBoundaryStates = true
            }, OfficialStrategyPolicies.CreateSurvive(_catalog));

            Assert.That(res.CommandTrace.Count, Is.EqualTo(0), "RecordCommandTrace=false 계약 보존");
            Assert.That(res.ExecutedCommands.Count, Is.EqualTo(res.CommandsExecuted), "경계 기록 활성 시 ExecutedCommands 완전 보존");
            var val = OfficialStateComparer.ValidateSimResult(res, requireBoundaryStates: true);
            Assert.That(val.IsValid, Is.True, string.Join("; ", val.Issues));
        }

        // =========================================================================
        // R04 — 이벤트 기록 완전성 (원본 대조·Batch 경계·양측 동일 누락/중복·0건 vs 실패·불변성)
        // =========================================================================

        [Test]
        public void R04_P01_RealBattleEventLog_MatchesCoreCountersAndLiveSink_IncludesTurn1Ju1()
        {
            var adapter = _simulator.OpenBattle(new OfficialBattleSimRequest
            {
                ClassId = "NEC",
                EncounterId = "ENC.F1.N1",
                RunSeed = 2026L,
                BattleSeed = 2026
            });

            // EXEC03-R04-D03 핵심 검증: BattleScreenSession.Open 직후 Turn-1 JU#1이 이미 포착되어 있어야 한다!
            var initialLog = adapter.CaptureEventLog();
            Assert.That(initialLog.IsComparable, Is.True, initialLog.UncomparableReason);
            Assert.That(initialLog.HasBatchMetadata, Is.True);
            Assert.That(initialLog.Batches.Count, Is.GreaterThanOrEqualTo(1));
            Assert.That(initialLog.Batches[0].JuSequence, Is.EqualTo(1), "JU#1(전투 시작·턴1 시작)이 누락되지 않아야 한다.");
            Assert.That(initialLog.Events[0].Sequence, Is.EqualTo(1), "EV#1부터 단조 연속 수집되어야 한다.");
            Assert.That(initialLog.Events[0].Kind, Is.EqualTo(BattleEventKind.JuStarted));
            Assert.That(initialLog.Batches.Count, Is.EqualTo(adapter.Context.Events.NextJuSequence - 1));
            Assert.That(initialLog.Events.Count, Is.EqualTo(adapter.Context.Events.NextEventSequence - 1));

            // 과거 캡처 로그 스냅샷 보관 (후속 실행 불변성 확인용)
            int initBatchCount = initialLog.Batches.Count;
            int initEventCount = initialLog.Events.Count;
            var initFirstKind = initialLog.Events[0].Kind;

            // 전투 진행 후 전체 Sink와 1:1 교차 검증
            var policy = OfficialStrategyPolicies.CreateTempo(_catalog);
            for (int step = 0; step < 5 && adapter.Context.Outcome == BattleOutcome.None; step++)
            {
                var legal = adapter.GetLegalCommands();
                var chosen = policy.SelectCommand(adapter.CaptureState(), legal);
                adapter.TryExecute(chosen, legal, out _);
            }

            var laterLog = adapter.CaptureEventLog();
            Assert.That(laterLog.Events.Count, Is.GreaterThan(initEventCount));
            // 과거 캡처한 initialLog는 후속 전투 진행에 의해 전혀 변경되지 않음
            Assert.That(initialLog.Batches.Count, Is.EqualTo(initBatchCount));
            Assert.That(initialLog.Events.Count, Is.EqualTo(initEventCount));
            Assert.That(initialLog.Events[0].Kind, Is.EqualTo(initFirstKind));

            var valLater = OfficialStateComparer.ValidateEventLog(laterLog, expectedSink: adapter.Events, requireBatchMetadata: true, requireNonEmpty: true, expectedFinalRngConsumed: adapter.Context.Random.ConsumedCount);
            Assert.That(valLater.IsValid, Is.True, string.Join("; ", valLater.Issues));
        }

        [Test]
        public void R04_N01_N07_EventLogSourceMismatchBatchBoundaryShiftBothSidesOmissionAndDuplication_AllDetected()
        {
            var adapter = _simulator.OpenBattle(new OfficialBattleSimRequest
            {
                ClassId = "ELE",
                EncounterId = "ENC.F1.N1",
                RunSeed = 2026L,
                BattleSeed = 2026
            });
            var policy = OfficialStrategyPolicies.CreateTempo(_catalog);
            for (int step = 0; step < 3 && adapter.Context.Outcome == BattleOutcome.None; step++)
            {
                var legal = adapter.GetLegalCommands();
                adapter.TryExecute(policy.SelectCommand(adapter.CaptureState(), legal), legal, out _);
            }
            var goodLog = adapter.CaptureEventLog();
            Assert.That(goodLog.Batches.Count, Is.GreaterThanOrEqualTo(2));
            Assert.That(OfficialStateComparer.ValidateEventLog(goodLog, expectedSink: adapter.Events).IsValid, Is.True);

            // N01: 원본 대비 변환 기록 누락 + 양측 동일 누락 (N05)
            {
                var droppedEvents = goodLog.Events.Where((_, idx) => idx != 1).Select((e, newIdx) => CloneEventEntry(e, eventIndex: newIdx)).ToList();
                var adjustedBatches = goodLog.Batches.Select((b, idx) => idx == 0
                    ? CloneBatch(b, eventCount: b.EventCount - 1)
                    : CloneBatch(b, eventStartIndex: b.EventStartIndex - 1)).ToList();
                var omittedLog = new OfficialBattleEventLog(droppedEvents, adjustedBatches, adjustedBatches.Count, droppedEvents.Count);

                // 원본 Sink 대조 실패 + 단일 독립 검증 실패 (Sequence 1 -> 3 갭 검출!) + 양측 동일 비교 실패!
                Assert.That(OfficialStateComparer.ValidateEventLog(omittedLog, expectedSink: adapter.Events).IsValid, Is.False);
                Assert.That(OfficialStateComparer.ValidateEventLog(omittedLog).IsValid, Is.False);
                var cmpBoth = OfficialStateComparer.CompareEventLogs(omittedLog, omittedLog);
                Assert.That(cmpBoth.IsEquivalent, Is.False, "양측 동일 이벤트 누락이 PASS로 통과하면 안 된다.");
            }

            // N02 & N06: 원본 대비 중복 + 양측 동일 이벤트 중복
            {
                var dupEvents = goodLog.Events.ToList();
                dupEvents.Insert(1, dupEvents[1]);
                var reindexed = dupEvents.Select((e, newIdx) => CloneEventEntry(e, eventIndex: newIdx)).ToList();
                var adjustedBatches = goodLog.Batches.Select((b, idx) => idx == 0
                    ? CloneBatch(b, eventCount: b.EventCount + 1)
                    : CloneBatch(b, eventStartIndex: b.EventStartIndex + 1)).ToList();
                var dupLog = new OfficialBattleEventLog(reindexed, adjustedBatches, adjustedBatches.Count, reindexed.Count);

                Assert.That(OfficialStateComparer.ValidateEventLog(dupLog, expectedSink: adapter.Events).IsValid, Is.False);
                Assert.That(OfficialStateComparer.ValidateEventLog(dupLog).IsValid, Is.False);
                var cmpBoth = OfficialStateComparer.CompareEventLogs(dupLog, dupLog);
                Assert.That(cmpBoth.IsEquivalent, Is.False, "양측 동일 이벤트 중복이 PASS로 통과하면 안 된다.");
            }

            // N03: 원본 대비 의미 있는 필드 변형 (Batch InputActionKind / RngConsumedEnd 변조)
            {
                var mutatedBatches = goodLog.Batches.ToList();
                mutatedBatches[0] = CloneBatch(mutatedBatches[0], inputActionKind: "FORGED_INPUT");
                var forgedBatchLog = new OfficialBattleEventLog(goodLog.Events, mutatedBatches, mutatedBatches.Count, goodLog.Events.Count);
                Assert.That(OfficialStateComparer.ValidateEventLog(forgedBatchLog, expectedSink: adapter.Events).IsValid, Is.False);
                var cmpMeta = OfficialStateComparer.CompareEventLogs(goodLog, forgedBatchLog);
                Assert.That(cmpMeta.IsEquivalent, Is.False);
                Assert.That(cmpMeta.Differences.Any(d => d.Contains("Batch[0].InputActionKind")), Is.True);
            }

            // N04: 의미 있는 Batch 경계 이동 (총 이벤트 수·내용 동일하지만 Batch 0 마지막 이벤트를 Batch 1로 이동)
            {
                var shiftedBatches = goodLog.Batches.ToList();
                shiftedBatches[0] = CloneBatch(shiftedBatches[0], eventCount: shiftedBatches[0].EventCount - 1);
                shiftedBatches[1] = CloneBatch(shiftedBatches[1], eventStartIndex: shiftedBatches[1].EventStartIndex - 1, eventCount: shiftedBatches[1].EventCount + 1);
                var shiftedLog = new OfficialBattleEventLog(goodLog.Events, shiftedBatches, shiftedBatches.Count, goodLog.Events.Count);
                Assert.That(OfficialStateComparer.ValidateEventLog(shiftedLog).IsValid, Is.False);
                var cmpShift = OfficialStateComparer.CompareEventLogs(shiftedLog, shiftedLog);
                Assert.That(cmpShift.IsEquivalent, Is.False, "Batch 경계 이동은 양측 동일 변조여도 실패해야 한다.");
            }

            // N07: 미정의 Batch ResultCode Enum -> IsComparable=false, IsEquivalent=false
            {
                var badEnumBatches = goodLog.Batches.ToList();
                badEnumBatches[0] = CloneBatch(badEnumBatches[0], resultCode: (JudgmentResultCode)999);
                var badEnumLog = new OfficialBattleEventLog(goodLog.Events, badEnumBatches, badEnumBatches.Count, goodLog.Events.Count);
                var val = OfficialStateComparer.ValidateEventLog(badEnumLog);
                Assert.That(val.IsComparable, Is.False);
                Assert.That(val.Status, Is.EqualTo(OfficialRecordValidationStatus.UncomparableState));
                var cmp = OfficialStateComparer.CompareEventLogs(badEnumLog, badEnumLog);
                Assert.That(cmp.IsComparable, Is.False);
                Assert.That(cmp.IsEquivalent, Is.False);
            }
        }

        [Test]
        public void R04_P02_ZeroEventsNormalSinkVsCollectionFailure_ClearlyDistinguished()
        {
            // 정상 0건(미실행 빈 Sink): IsComparable=true, requireNonEmpty=false 시 Valid
            var emptySink = new RecordingBattleEventSink();
            var emptyLog = OfficialBattleEventLog.FromSink(emptySink, expectedCoreJuCount: 0, expectedCoreEventCount: 0);
            Assert.That(emptyLog.IsComparable, Is.True);
            Assert.That(emptyLog.Events.Count, Is.EqualTo(0));
            Assert.That(OfficialStateComparer.ValidateEventLog(emptyLog, expectedSink: emptySink, requireBatchMetadata: true, requireNonEmpty: false).IsValid, Is.True);

            // 반면 실제 이벤트가 있어야 하는 전투에서 0건이면 MissingRequiredRecord!
            Assert.That(OfficialStateComparer.ValidateEventLog(emptyLog, requireBatchMetadata: true, requireNonEmpty: true).Status, Is.EqualTo(OfficialRecordValidationStatus.MissingRequiredRecord));

            // 이벤트 수집 실패들 (null Sink / SinkDeliveryException / Unsettled Active JU / Core 카운터 불일치) -> 모두 UncomparableState!
            var nullSinkLog = OfficialBattleEventLog.FromSink(null);
            Assert.That(nullSinkLog.IsComparable, Is.False);
            Assert.That(OfficialStateComparer.ValidateEventLog(nullSinkLog).Status, Is.EqualTo(OfficialRecordValidationStatus.UncomparableState));

            var sinkExLog = OfficialBattleEventLog.FromSink(emptySink, sinkException: new InvalidOperationException("sink_boom"));
            Assert.That(sinkExLog.IsComparable, Is.False);
            Assert.That(sinkExLog.UncomparableReason, Does.Contain("SINK_DELIVERY_EXCEPTION"));

            var activeJuLog = OfficialBattleEventLog.FromSink(emptySink, hasActiveJu: true);
            Assert.That(activeJuLog.IsComparable, Is.False);
            Assert.That(activeJuLog.UncomparableReason, Is.EqualTo("UNSETTLED_ACTIVE_JU"));

            var countMismatchLog = OfficialBattleEventLog.FromSink(emptySink, expectedCoreJuCount: 1, expectedCoreEventCount: 5);
            Assert.That(countMismatchLog.IsComparable, Is.False);
            Assert.That(countMismatchLog.UncomparableReason, Does.Contain("MISMATCH_VS_CORE"));
        }

        // =========================================================================
        // R05 — 비교 불가능 상태 및 검증 실패 처리 (부정·분류 10종)
        // =========================================================================

        [Test]
        public void R05_N01_N07_UncomparableNullRecordingDisabledAndErrorOutcomes_NeverFalsePass()
        {
            var goodRun = RunFloor1WithBoundaries("NEC", OfficialStrategyPolicyIds.Tempo, 2026L);
            var goodBattleSnap = goodRun.Battles[0].FinalBattleSnapshot;

            // N01 & N02 & N03: 한쪽/양측 비교 불가 & 양측 동일 검사 예외 스냅샷 -> IsComparable=false, IsEquivalent=false
            var uncompBattle = OfficialBattleStateSnapshot.CreateUncomparableFailure("STATE_INSPECTION_FAILED", "MissingField");
            var uncompRun = OfficialRunStateSnapshot.CreateUncomparableFailure("STATE_INSPECTION_FAILED", "MissingField");

            Assert.That(OfficialStateComparer.CompareBattle(goodBattleSnap, uncompBattle).IsComparable, Is.False);
            Assert.That(OfficialStateComparer.CompareBattle(uncompBattle, uncompBattle).IsComparable, Is.False);
            Assert.That(OfficialStateComparer.CompareBattle(uncompBattle, uncompBattle).IsEquivalent, Is.False);
            Assert.That(OfficialStateComparer.CompareRun(goodRun.FinalRunSnapshot, uncompRun).IsComparable, Is.False);
            Assert.That(OfficialStateComparer.CompareRun(uncompRun, uncompRun).IsComparable, Is.False);
            Assert.That(OfficialStateComparer.CompareRun(uncompRun, uncompRun).IsEquivalent, Is.False);

            // N04: 양측 동일 null 필수 상태 (EXEC03-R05-D01 검증) & CaptureBattle(null)
            Assert.That(OfficialStateComparer.CaptureBattle(null).IsComparable, Is.False);
            var cmpNullBattleBoth = OfficialStateComparer.CompareBattle(null, null);
            Assert.That(cmpNullBattleBoth.IsComparable, Is.False);
            Assert.That(cmpNullBattleBoth.IsEquivalent, Is.False);
            var cmpNullBattleOne = OfficialStateComparer.CompareBattle(goodBattleSnap, null);
            Assert.That(cmpNullBattleOne.IsComparable, Is.False);
            Assert.That(cmpNullBattleOne.IsEquivalent, Is.False);
            var cmpNullRunBoth = OfficialStateComparer.CompareRun(null, null);
            Assert.That(cmpNullRunBoth.IsComparable, Is.False);
            Assert.That(cmpNullRunBoth.IsEquivalent, Is.False);
            var cmpNullRunOne = OfficialStateComparer.CompareRun(goodRun.FinalRunSnapshot, null);
            Assert.That(cmpNullRunOne.IsComparable, Is.False);
            Assert.That(cmpNullRunOne.IsEquivalent, Is.False);

            // N05: 한쪽 및 양측 이벤트 수집 실패
            var failedLog = OfficialBattleEventLog.FromSink(null);
            var goodLog = goodRun.Battles[0].EventLog;
            Assert.That(OfficialStateComparer.CompareEventLogs(goodLog, failedLog).IsComparable, Is.False);
            Assert.That(OfficialStateComparer.CompareEventLogs(failedLog, failedLog).IsComparable, Is.False);
            Assert.That(OfficialStateComparer.CompareEventLogs(failedLog, failedLog).IsEquivalent, Is.False);

            // N06: 미정의 경계 종류 & 필수 상태 null 기록
            var badKindRec = new OfficialBoundaryStateRecord(
                0, 0, null, OfficialSimPhase.Map, "F1-N1", "", -1, (OfficialBoundaryKind)999, runSnapshot: goodRun.FinalRunSnapshot);
            var nullSnapRec = new OfficialBoundaryStateRecord(
                0, 0, null, OfficialSimPhase.Map, "F1-N1", "", -1, OfficialBoundaryKind.RunInitial, runSnapshot: null, battleSnapshot: null);
            Assert.That(OfficialStateComparer.ValidateBoundaryTrace(new[] { badKindRec }).Status, Is.EqualTo(OfficialRecordValidationStatus.UncomparableState));
            Assert.That(OfficialStateComparer.CompareBoundaryStates(new[] { badKindRec }, new[] { badKindRec }).IsComparable, Is.False);
            Assert.That(OfficialStateComparer.ValidateBoundaryTrace(new[] { nullSnapRec }).Status, Is.EqualTo(OfficialRecordValidationStatus.UncomparableState));
            Assert.That(OfficialStateComparer.CompareBoundaryStates(new[] { nullSnapRec }, new[] { nullSnapRec }).IsComparable, Is.False);

            // N07: 기록 비활성 상태(BoundaryStatesRecorded=false)를 경계 필수 비교로 넘길 때 RecordingDisabled로 명시 구분 (오류/PASS와 분리)
            var offRun = _simulator.Run(new OfficialSimRequest
            {
                ClassId = "NEC",
                Seed = 2026L,
                Scope = OfficialSimScope.UpToFloor,
                MaxFloor = 1,
                RecordBoundaryStates = false
            }, OfficialStrategyPolicies.CreateTempo(_catalog));
            var valOffRequireBoundary = OfficialStateComparer.ValidateSimResult(offRun, requireBoundaryStates: true);
            Assert.That(valOffRequireBoundary.Status, Is.EqualTo(OfficialRecordValidationStatus.RecordingDisabled));
            Assert.That(valOffRequireBoundary.IsNormalExecution, Is.True);
            Assert.That(valOffRequireBoundary.IsRecordingActive, Is.False);
            Assert.That(valOffRequireBoundary.IsValid, Is.False);
            var cmpOffRequireBoundary = OfficialStateComparer.CompareSimResults(offRun, offRun, requireBoundaryStates: true);
            Assert.That(cmpOffRequireBoundary.IsComparable, Is.False);
            Assert.That(cmpOffRequireBoundary.IsEquivalent, Is.False);
            // 반면 경계 비요구 모드에서는 정상 데이터 부재가 오류로 오인되지 않고 Valid PASS!
            var valOffAllowed = OfficialStateComparer.ValidateSimResult(offRun, requireBoundaryStates: false);
            Assert.That(valOffAllowed.Status, Is.EqualTo(OfficialRecordValidationStatus.Valid));
            Assert.That(OfficialStateComparer.CompareSimResults(offRun, offRun, requireBoundaryStates: false).IsEquivalent, Is.True);

            // 실행 오류(SimulationError)와 불법 명령(IllegalCommand)이 양측 동일하게 발생해도 정상 재현성 PASS로 변환 금지!
            var throwingPolicy = new ScriptedCommandPolicy("test-throw-r05", new Func<OfficialSimState, IReadOnlyList<OfficialSimCommand>, OfficialSimCommand>[]
            {
                (_, __) => throw new InvalidOperationException("intentional_r05_error")
            });
            var errA = _simulator.RunBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 2026L, BattleSeed = 2026, RecordBoundaryStates = true }, throwingPolicy);
            var errB = _simulator.RunBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 2026L, BattleSeed = 2026, RecordBoundaryStates = true }, throwingPolicy);
            Assert.That(errA.Outcome, Is.EqualTo(OfficialSimOutcome.SimulationError));
            Assert.That(errA.Classification, Is.EqualTo(BattleOutcomeClassification.SimulationError));
            var errVal = OfficialStateComparer.ValidateSimResult(errA, requireBoundaryStates: true);
            Assert.That(errVal.Status, Is.EqualTo(OfficialRecordValidationStatus.ExecutionError));
            Assert.That(errVal.IsNormalExecution, Is.False);
            var errCmp = OfficialStateComparer.CompareSimResults(errA, errB, requireBoundaryStates: true);
            Assert.That(errCmp.IsEquivalent, Is.False, "동일 SimulationError를 정상 재현성 PASS로 변환하면 안 된다.");
        }

        // =========================================================================
        // R06 & R07 — 36조합 ON/OFF 비침습성(36회) + 36조합 결정적 재현성(72회) + 성능·메모리 측정
        // =========================================================================

        [Test]
        public void R06_R07_Matrix_36Combinations_72On_36Off_WithPerformanceAndMemoryMeasurement()
        {
            int combinations = 0;
            int onExecutions = 0;
            int offExecutions = 0;
            int layerAPassed = 0;
            int scopeCompleted = 0;
            int defeats = 0;
            int unfinished = 0;
            int illegalTotal = 0;
            int simErrorTotal = 0;

            long totalCommandsPerSide = 0;
            long totalBatchesPerSide = 0;
            long totalEventsPerSide = 0;
            long totalBoundariesPerSide = 0;
            long totalRngPerSide = 0;

            long offTotalTicks = 0;
            long onTotalTicks = 0;
            long offTotalAllocBytes = 0;
            long onTotalAllocBytes = 0;

            foreach (string cls in AllClasses)
            {
                foreach (string policyId in OfficialStrategyPolicyIds.All)
                {
                    foreach (long seed in FixedSeeds)
                    {
                        var reqOn = new OfficialSimRequest
                        {
                            ClassId = cls,
                            Seed = seed,
                            Scope = OfficialSimScope.UpToFloor,
                            MaxFloor = 1,
                            RecordCommandTrace = true,
                            RecordBoundaryStates = true
                        };
                        var reqOff = new OfficialSimRequest
                        {
                            ClassId = cls,
                            Seed = seed,
                            Scope = OfficialSimScope.UpToFloor,
                            MaxFloor = 1,
                            RecordCommandTrace = true,
                            RecordBoundaryStates = false
                        };

                        long allocBeforeOff = GC.GetAllocatedBytesForCurrentThread();
                        var swOff = Stopwatch.StartNew();
                        var runOff = _simulator.Run(reqOff, OfficialStrategyPolicies.Create(policyId, _catalog));
                        swOff.Stop();
                        long allocOff = GC.GetAllocatedBytesForCurrentThread() - allocBeforeOff;
                        offTotalTicks += swOff.ElapsedTicks;
                        offTotalAllocBytes += Math.Max(0, allocOff);
                        offExecutions++;

                        long allocBeforeOnA = GC.GetAllocatedBytesForCurrentThread();
                        var swOnA = Stopwatch.StartNew();
                        var runOnA = _simulator.Run(reqOn, OfficialStrategyPolicies.Create(policyId, _catalog));
                        swOnA.Stop();
                        long allocOnA = GC.GetAllocatedBytesForCurrentThread() - allocBeforeOnA;
                        onTotalTicks += swOnA.ElapsedTicks;
                        onTotalAllocBytes += Math.Max(0, allocOnA);

                        var runOnB = _simulator.Run(reqOn, OfficialStrategyPolicies.Create(policyId, _catalog));
                        onExecutions += 2;
                        combinations++;

                        string label = $"{cls}/{policyId}/seed={seed}";

                        // 계층 A: 각 ON 실행 독립 유효성 검증 (72/72)
                        var valOnA = OfficialStateComparer.ValidateSimResult(runOnA, requireBoundaryStates: true);
                        var valOnB = OfficialStateComparer.ValidateSimResult(runOnB, requireBoundaryStates: true);
                        Assert.That(valOnA.IsValid, Is.True, $"{label} LayerA(OnA): {string.Join("; ", valOnA.Issues)}");
                        Assert.That(valOnB.IsValid, Is.True, $"{label} LayerA(OnB): {string.Join("; ", valOnB.Issues)}");
                        layerAPassed += 2;

                        // 계층 B (R07): ON A vs ON B 완전 결정적 일치
                        var cmpOn = OfficialStateComparer.CompareSimResults(runOnA, runOnB, requireBoundaryStates: true);
                        Assert.That(cmpOn.IsComparable, Is.True, label + " OnA vs OnB uncomparable");
                        Assert.That(cmpOn.IsEquivalent, Is.True, $"{label} OnA vs OnB diff: {string.Join("; ", cmpOn.Differences)}");

                        // R06: OFF 기록 비활성 계약 및 OFF vs ON 비침습성 완전 일치
                        Assert.That(runOff.BoundaryStatesRecorded, Is.False, label + " OFF BoundaryStatesRecorded");
                        Assert.That(runOff.BoundaryStates.Count, Is.EqualTo(0), label + " OFF BoundaryStates empty");
                        var valOff = OfficialStateComparer.ValidateSimResult(runOff, requireBoundaryStates: false);
                        Assert.That(valOff.IsValid, Is.True, $"{label} LayerA(Off): {string.Join("; ", valOff.Issues)}");
                        var cmpOffOn = OfficialStateComparer.CompareSimResults(runOff, runOnA, requireBoundaryStates: false);
                        Assert.That(cmpOffOn.IsComparable, Is.True, label + " Off vs On uncomparable");
                        Assert.That(cmpOffOn.IsEquivalent, Is.True, $"{label} Off vs On diff: {string.Join("; ", cmpOffOn.Differences)}");

                        if (runOnA.Outcome == OfficialSimOutcome.ScopeCompleted || runOnA.Outcome == OfficialSimOutcome.Victory) scopeCompleted++;
                        else if (runOnA.Outcome == OfficialSimOutcome.Defeat) defeats++;
                        else if (runOnA.Outcome == OfficialSimOutcome.Unfinished) unfinished++;
                        if (runOnA.Outcome == OfficialSimOutcome.SimulationError) simErrorTotal++;
                        illegalTotal += runOnA.IllegalCommandAttempts;

                        int batches = runOnA.Battles.Sum(b => b.EventLog.Batches.Count);
                        int events = runOnA.Battles.Sum(b => b.EventLog.Events.Count);
                        long rng = runOnA.Battles.Sum(b => b.BattleRngConsumed);
                        totalCommandsPerSide += runOnA.CommandsExecuted;
                        totalBatchesPerSide += batches;
                        totalEventsPerSide += events;
                        totalBoundariesPerSide += runOnA.BoundaryStates.Count;
                        totalRngPerSide += rng;

                        TestContext.WriteLine(
                            $"R06_R07_ROW|{cls}|{policyId}|{seed}|2ON+1OFF|VALID|{runOnA.CommandsExecuted}|{batches}|{events}|{runOnA.BoundaryStates.Count}|{rng}|{runOnA.Outcome}|{runOnA.IllegalCommandAttempts}|0|0|0");
                    }
                }
            }

            double offMs = offTotalTicks * 1000.0 / Stopwatch.Frequency;
            double onMs = onTotalTicks * 1000.0 / Stopwatch.Frequency;
            double offMb = offTotalAllocBytes / (1024.0 * 1024.0);
            double onMb = onTotalAllocBytes / (1024.0 * 1024.0);

            TestContext.WriteLine(
                $"R06_R07_SUMMARY|combos={combinations}|onExecs={onExecutions}|offExecs={offExecutions}|layerA={layerAPassed}/{onExecutions}|scopeCompleted={scopeCompleted}|defeats={defeats}|unfinished={unfinished}|illegal={illegalTotal}|simErrors={simErrorTotal}|cmds={totalCommandsPerSide}|batches={totalBatchesPerSide}|events={totalEventsPerSide}|boundaries={totalBoundariesPerSide}|rng={totalRngPerSide}");
            TestContext.WriteLine(
                $"R06_PERF|off36Ms={offMs:F1}|on36Ms={onMs:F1}|offAvgMs={offMs / combinations:F2}|onAvgMs={onMs / combinations:F2}|offAllocMB={offMb:F2}|onAllocMB={onMb:F2}|boundaries36={totalBoundariesPerSide}");

            Assert.That(combinations, Is.EqualTo(36));
            Assert.That(onExecutions, Is.EqualTo(72));
            Assert.That(offExecutions, Is.EqualTo(36));
            Assert.That(layerAPassed, Is.EqualTo(72));
            Assert.That(illegalTotal, Is.EqualTo(0));
            Assert.That(simErrorTotal, Is.EqualTo(0));
        }

        [Test]
        public void R07_AdditionalBoundaryCases_AllTenReachableCasesVerified()
        {
            // 1. 정상 범위 완료 + 5. 전투 종료→보상 단계 전환 + 6. 휴식/이벤트 비전투 단계 + 10. 복수 전투 경계 연결
            var normalRun = RunFloor1WithBoundaries("NEC", OfficialStrategyPolicyIds.Tempo, 2026L);
            Assert.That(normalRun.Outcome, Is.EqualTo(OfficialSimOutcome.ScopeCompleted));
            Assert.That(normalRun.Battles.Count, Is.GreaterThanOrEqualTo(4), "1층 복수 전투 포함");
            Assert.That(normalRun.BoundaryStates.Any(b => b.Phase == OfficialSimPhase.BattleReward), Is.True, "전투→보상 단계 관측");
            Assert.That(normalRun.BoundaryStates.Any(b => b.Phase == OfficialSimPhase.Rest), Is.True, "휴식 비전투 단계 관측");
            Assert.That(normalRun.BoundaryStates.Any(b => b.Phase == OfficialSimPhase.Event), Is.True, "이벤트 비전투 단계 관측");
            Assert.That(OfficialStateComparer.ValidateSimResult(normalRun, requireBoundaryStates: true).IsValid, Is.True);

            // 2. 정상 패배 (Pass-only 정책으로 HP 0 도달 — 경계 완전성 및 정상 패배 분류 확인)
            var passOnly = new ScriptedCommandPolicy("test-pass-only-r07", Array.Empty<Func<OfficialSimState, IReadOnlyList<OfficialSimCommand>, OfficialSimCommand>>());
            var defeatA = _simulator.RunBattle(new OfficialBattleSimRequest
            {
                ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 502L, BattleSeed = 502,
                MaxBattleTurnsSafetyLimit = 100, RecordBoundaryStates = true
            }, passOnly);
            var defeatB = _simulator.RunBattle(new OfficialBattleSimRequest
            {
                ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 502L, BattleSeed = 502,
                MaxBattleTurnsSafetyLimit = 100, RecordBoundaryStates = true
            }, passOnly);
            Assert.That(defeatA.Outcome, Is.EqualTo(OfficialSimOutcome.Defeat));
            Assert.That(defeatA.EndReason, Is.EqualTo("HPDepleted"));
            Assert.That(OfficialStateComparer.CompareSimResults(defeatA, defeatB, requireBoundaryStates: true).IsEquivalent, Is.True);

            // 3. 미종료 / 기술적 안전 한도 도달 (턴 한도 & 런 명령 한도)
            var unfinBattle = _simulator.RunBattle(new OfficialBattleSimRequest
            {
                ClassId = "HOL", EncounterId = "ENC.F1.N1", RunSeed = 501L, BattleSeed = 501,
                MaxBattleTurnsSafetyLimit = 1, RecordBoundaryStates = true
            }, passOnly);
            Assert.That(unfinBattle.Outcome, Is.EqualTo(OfficialSimOutcome.Unfinished));
            Assert.That(OfficialStateComparer.ValidateSimResult(unfinBattle, requireBoundaryStates: true).IsValid, Is.True);

            // 4. 공식 선택 대기(WaitingDiscard) 및 선택 완료 경계
            {
                var adapter = _simulator.OpenBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 850L, BattleSeed = 850 });
                adapter.Context.ExecuteJudgment(new JudgmentInputRecord("TestR07WaitingDiscard"), ctx => ctx.RequestDiscard(1), JudgmentInputKind.Player);
                var snapWait = adapter.CaptureBattleStateSnapshot();
                Assert.That(snapWait.IsComparable, Is.True, "WaitingDiscard는 비교 가능한 공식 선택 대기 경계다.");
                var legal = adapter.GetLegalCommands();
                var discardCmd = legal.First(c => c.Kind == OfficialSimCommandKind.ResolveDiscard);
                var stepOut = adapter.TryExecute(discardCmd, legal, out string detail);
                Assert.That(stepOut, Is.EqualTo(OfficialSimOutcome.InProgress), detail);
                var snapDone = adapter.CaptureBattleStateSnapshot();
                Assert.That(snapDone.IsComparable, Is.True);
                Assert.That(OfficialStateComparer.CompareBattle(snapWait, snapDone).IsEquivalent, Is.False);
            }

            // 7. 공식 실행기 불법 명령 거부 (런 & 전투 경계 모두 IllegalCommandTermination으로 격리)
            {
                var forgedCmd = new OfficialSimCommand(OfficialSimCommandKind.PlayCard, "forged:illegal", cardInstanceId: 99999, cardId: "NO_CARD");
                var illegalPolicy = new ScriptedCommandPolicy("test-illegal-r07", new Func<OfficialSimState, IReadOnlyList<OfficialSimCommand>, OfficialSimCommand>[]
                {
                    (_, __) => forgedCmd
                });
                var illRun = _simulator.Run(new OfficialSimRequest { ClassId = "NEC", Seed = 2026L, Scope = OfficialSimScope.SingleBattle, MaxFloor = 1, RecordBoundaryStates = true }, illegalPolicy);
                Assert.That(illRun.Outcome, Is.EqualTo(OfficialSimOutcome.IllegalCommand));
                Assert.That(illRun.IllegalCommandAttempts, Is.EqualTo(1));
                Assert.That(OfficialStateComparer.ValidateSimResult(illRun, requireBoundaryStates: true).Status, Is.EqualTo(OfficialRecordValidationStatus.IllegalCommandTermination));
                // 불법 명령 기록 자체의 경계 구조는 진단 검증 시 균형 유지 (PM-F03-03: IsValid는 항상 false, IsStructurallyValid만 true!)
                var diagVal = OfficialStateComparer.ValidateSimResult(illRun, requireBoundaryStates: true, allowErrorOrIllegalTermination: true);
                Assert.That(diagVal.Status, Is.EqualTo(OfficialRecordValidationStatus.IllegalCommandTermination));
                Assert.That(diagVal.IsValid, Is.False);
                Assert.That(diagVal.IsNormalExecution, Is.False);
                Assert.That(diagVal.IsStructurallyValid, Is.True, string.Join("; ", diagVal.Issues));
            }

            // 8. 실제 시뮬레이션 오류 분류 (CHECKPOINT_SAVE_FAILED)
            {
                var failFs = new SimMemoryFileSystem { ShouldFailWrite = (_, count) => count >= 2 };
                var errRun = _simulator.Run(new OfficialSimRequest
                {
                    ClassId = "NEC", Seed = 2026L, Scope = OfficialSimScope.SingleBattle, MaxFloor = 1,
                    RecordBoundaryStates = true, MemoryFileSystem = failFs
                }, OfficialStrategyPolicies.CreateTempo(_catalog));
                Assert.That(errRun.Outcome, Is.EqualTo(OfficialSimOutcome.SimulationError));
                Assert.That(errRun.Classification, Is.EqualTo(BattleOutcomeClassification.SimulationError));
                Assert.That(errRun.ErrorCode, Is.EqualTo("CHECKPOINT_SAVE_FAILED"));
                Assert.That(OfficialStateComparer.ValidateSimResult(errRun, requireBoundaryStates: true).Status, Is.EqualTo(OfficialRecordValidationStatus.ExecutionError));
            }

            // 9. 전투가 없는 구간의 초기·최종 경계 (첫 노드 진입 전 Map에서 공식 Forfeit)
            {
                var forfeitOnMap = new ScriptedCommandPolicy("test-forfeit-map-r07", new Func<OfficialSimState, IReadOnlyList<OfficialSimCommand>, OfficialSimCommand>[]
                {
                    (_, legal) => legal.Single(c => c.Kind == OfficialSimCommandKind.Forfeit)
                });
                var noBattleRun = _simulator.Run(new OfficialSimRequest
                {
                    ClassId = "BEA", Seed = 2026L, Scope = OfficialSimScope.UpToFloor, MaxFloor = 1, RecordBoundaryStates = true
                }, forfeitOnMap);
                Assert.That(noBattleRun.Outcome, Is.EqualTo(OfficialSimOutcome.Forfeited));
                Assert.That(noBattleRun.Battles.Count, Is.EqualTo(0));
                Assert.That(noBattleRun.CommandsExecuted, Is.EqualTo(1));
                Assert.That(noBattleRun.BoundaryStates.Count, Is.EqualTo(4)); // RunInitial, BeforeRunCommand(1), AfterRunCommand(1), RunFinal
                Assert.That(OfficialStateComparer.ValidateSimResult(noBattleRun, requireBoundaryStates: true).IsValid, Is.True);
            }

            TestContext.WriteLine("R07_BOUNDARY_CASES|verified=10/10|scopeCompleted=PASS|defeat=PASS|unfinished=PASS|waitingDiscard=PASS|battleToReward=PASS|restAndEvent=PASS|illegalRejected=PASS|simErrorClassified=PASS|zeroBattleSegment=PASS|multiBattleChaining=PASS");
        }

        // =========================================================================
        // R08 — 정책 독립성 및 상태 오염 방지 (72순열 조건 × 3정책 = 216회 + 재사용 + 무상태 감사)
        // =========================================================================

        [Test]
        public void R08_PolicyIndependence_6Permutations_12Conditions_216Executions_ZeroContamination()
        {
            // 1. 정적/인스턴스 가변 상태 부재 리플렉션 감사 (공유 상태 오염 원천 차단 검증)
            Type[] policyTypes = { typeof(OfficialStrategyPolicyBase), typeof(BotTempoPolicy), typeof(BotSurvivePolicy), typeof(BotSynergyPolicy) };
            foreach (var pt in policyTypes)
            {
                var instanceFields = pt.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                foreach (var f in instanceFields)
                {
                    Assert.That(f.IsInitOnly, Is.True, $"{pt.Name}.{f.Name} must be readonly");
                    Assert.That(f.FieldType, Is.EqualTo(typeof(OfficialPublicCatalogKnowledge)), $"{pt.Name}.{f.Name} unexpected field type");
                }
                var staticFields = pt.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);
                foreach (var sf in staticFields)
                {
                    Assert.That(sf.IsInitOnly || sf.IsLiteral, Is.True, $"{pt.Name}.{sf.Name} must not be mutable static state");
                }
            }

            // 2. 독립 기준 결과 확보 (4클래스 × 3시드 × 3정책 = 36 기준)
            var baseline = new Dictionary<(string ClassId, long Seed, string PolicyId), OfficialSimResult>();
            foreach (string cls in AllClasses)
            {
                foreach (long seed in FixedSeeds)
                {
                    foreach (string pid in OfficialStrategyPolicyIds.All)
                    {
                        var res = _simulator.Run(new OfficialSimRequest
                        {
                            ClassId = cls,
                            Seed = seed,
                            Scope = OfficialSimScope.UpToFloor,
                            MaxFloor = 1,
                            RecordCommandTrace = true,
                            RecordBoundaryStates = false
                        }, OfficialStrategyPolicies.Create(pid, _catalog));
                        Assert.That(OfficialStateComparer.ValidateSimResult(res, requireBoundaryStates: false).IsValid, Is.True);
                        baseline[(cls, seed, pid)] = res;
                    }
                }
            }

            // 3. 12개 클래스·시드 × 6개 정책 순열 × 3개 정책 = 72개 순열 조건 / 216회 동일 프로세스 순차 실행
            int permConditions = 0;
            int permExecutions = 0;
            int contaminations = 0;

            // 동일 인스턴스 재사용 계약도 동시에 검증하기 위해 홀수 순열은 신규 인스턴스, 짝수 순열은 프로세스 내 재사용 인스턴스 사용
            var reusedTempo = OfficialStrategyPolicies.CreateTempo(_catalog);
            var reusedSurvive = OfficialStrategyPolicies.CreateSurvive(_catalog);
            var reusedSynergy = OfficialStrategyPolicies.CreateSynergy(_catalog);

            foreach (string cls in AllClasses)
            {
                foreach (long seed in FixedSeeds)
                {
                    for (int pIdx = 0; pIdx < SixPolicyPermutations.Length; pIdx++)
                    {
                        var perm = SixPolicyPermutations[pIdx];
                        bool useReused = (pIdx % 2 == 1);
                        permConditions++;

                        foreach (string pid in perm)
                        {
                            IOfficialSimulationPolicy policy = useReused
                                ? (pid == OfficialStrategyPolicyIds.Tempo ? (IOfficialSimulationPolicy)reusedTempo
                                    : pid == OfficialStrategyPolicyIds.Survive ? reusedSurvive : reusedSynergy)
                                : OfficialStrategyPolicies.Create(pid, _catalog);

                            var runRes = _simulator.Run(new OfficialSimRequest
                            {
                                ClassId = cls,
                                Seed = seed,
                                Scope = OfficialSimScope.UpToFloor,
                                MaxFloor = 1,
                                RecordCommandTrace = true,
                                RecordBoundaryStates = false
                            }, policy);
                            permExecutions++;

                            var cmp = OfficialStateComparer.CompareSimResults(baseline[(cls, seed, pid)], runRes, requireBoundaryStates: false);
                            if (!cmp.IsEquivalent) contaminations++;
                            Assert.That(cmp.IsEquivalent, Is.True, $"{cls}/seed={seed}/perm#{pIdx + 1}({string.Join(">", perm)})/{pid}: {string.Join("; ", cmp.Differences)}");
                        }

                        TestContext.WriteLine($"R08_PERM_ROW|{permConditions}|{cls}|{seed}|P{pIdx + 1}:{string.Join(">", perm)}|{(useReused ? "REUSED" : "FRESH")}|3|0|PASS");
                    }
                }
            }

            TestContext.WriteLine($"R08_SUMMARY|conditions={permConditions}|executions={permExecutions}|contaminations={contaminations}");
            Assert.That(permConditions, Is.EqualTo(72));
            Assert.That(permExecutions, Is.EqualTo(216));
            Assert.That(contaminations, Is.EqualTo(0));
        }

        // =========================================================================
        // R10 — 후속 MS-08 활용 적격성 (소비자 관점 인터페이스 검증)
        // =========================================================================

        [Test]
        public void R10_DownstreamConsumerEligibility_ReadIdentifyValidateAndReproduceWithoutImplementingDownstream()
        {
            // 1. 정상 결과 읽기 및 식별 (#255 통계 / #254 자연 진행 / #256 기초 밸런스 소비자 관점)
            var reqDefaultOff = new OfficialSimRequest { ClassId = "ELE", Seed = 2026L, Scope = OfficialSimScope.UpToFloor, MaxFloor = 1 };
            var reqWithBoundary = new OfficialSimRequest { ClassId = "ELE", Seed = 2026L, Scope = OfficialSimScope.UpToFloor, MaxFloor = 1, RecordBoundaryStates = true };

            var offRes = _simulator.Run(reqDefaultOff, OfficialStrategyPolicies.CreateSynergy(_catalog));
            var onResA = _simulator.Run(reqWithBoundary, OfficialStrategyPolicies.CreateSynergy(_catalog));
            var onResB = _simulator.Run(reqWithBoundary, OfficialStrategyPolicies.CreateSynergy(_catalog));

            // 기존 호출자 기본 호환성 (RecordBoundaryStates 기본 false)
            Assert.That(reqDefaultOff.RecordBoundaryStates, Is.False);
            Assert.That(offRes.BoundaryStatesRecorded, Is.False);
            Assert.That(offRes.BoundaryStates.Count, Is.EqualTo(0));

            // 필수 식별자 읽기 가능
            Assert.That(onResA.PolicyId, Is.EqualTo("BOT-SYNERGY"));
            Assert.That(onResA.PolicyVersion, Is.Not.Null.And.Not.Empty);
            Assert.That(onResA.ClassId, Is.EqualTo("ELE"));
            Assert.That(onResA.Seed, Is.EqualTo(2026L));
            Assert.That(onResA.Scope, Is.EqualTo(OfficialSimScope.UpToFloor));
            Assert.That(onResA.MaxFloor, Is.EqualTo(1));
            Assert.That(onResA.ContentFingerprint, Is.EqualTo(ExpectedOfficialFingerprint));
            Assert.That(onResA.CommandsExecuted, Is.GreaterThan(0));
            Assert.That(onResA.ExecutedCommands.Count, Is.EqualTo(onResA.CommandsExecuted));
            Assert.That(onResA.Battles.Count, Is.GreaterThan(0));
            Assert.That(onResA.Battles.All(b => b.EventLog != null && b.EventLog.HasBatchMetadata && b.EventLog.Events.Count > 0 && b.BattleRngConsumed >= 0), Is.True);

            // 기록 비활성 vs 유효 기록 구분
            var vOffStrict = OfficialStateComparer.ValidateSimResult(offRes, requireBoundaryStates: true);
            var vOffNormal = OfficialStateComparer.ValidateSimResult(offRes, requireBoundaryStates: false);
            var vOnStrict = OfficialStateComparer.ValidateSimResult(onResA, requireBoundaryStates: true);
            Assert.That(vOffStrict.Status, Is.EqualTo(OfficialRecordValidationStatus.RecordingDisabled));
            Assert.That(vOffNormal.Status, Is.EqualTo(OfficialRecordValidationStatus.Valid));
            Assert.That(vOnStrict.Status, Is.EqualTo(OfficialRecordValidationStatus.Valid));

            // 2. 오류 결과와 정상 결과 구분 (오류를 정상 통계 입력으로 오인 금지)
            var failFs = new SimMemoryFileSystem { ShouldFailWrite = (_, c) => c >= 2 };
            var errRes = _simulator.Run(new OfficialSimRequest
            {
                ClassId = "ELE", Seed = 2026L, Scope = OfficialSimScope.UpToFloor, MaxFloor = 1, MemoryFileSystem = failFs
            }, OfficialStrategyPolicies.CreateSynergy(_catalog));
            var vErr = OfficialStateComparer.ValidateSimResult(errRes, requireBoundaryStates: false);
            Assert.That(vErr.Status, Is.EqualTo(OfficialRecordValidationStatus.ExecutionError));
            Assert.That(vErr.IsNormalExecution, Is.False);
            Assert.That(errRes.Classification, Is.EqualTo(BattleOutcomeClassification.SimulationError));

            // 3. 필수 기록 누락 결과를 정상 검증 완료로 인정 금지
            onResB.BoundaryStates.RemoveAt(0);
            var vCorrupted = OfficialStateComparer.ValidateSimResult(onResB, requireBoundaryStates: true);
            Assert.That(vCorrupted.IsValid, Is.False);
            Assert.That(vCorrupted.Status, Is.EqualTo(OfficialRecordValidationStatus.MissingRequiredRecord));

            // 4. 동일 입력 재실행 재현성 확인
            var onResC = _simulator.Run(reqWithBoundary, OfficialStrategyPolicies.CreateSynergy(_catalog));
            var cmpRepro = OfficialStateComparer.CompareSimResults(onResA, onResC, requireBoundaryStates: true);
            Assert.That(cmpRepro.IsEquivalent, Is.True, string.Join("; ", cmpRepro.Differences));

            TestContext.WriteLine("R10_CONSUMER_ELIGIBILITY|read=PASS|identify=PASS|errorSeparation=PASS|validityJudge=PASS|missingBlocked=PASS|inactiveVsFailed=PASS|reproducible=PASS|defaultCompat=PASS");
        }

        // =========================================================================
        // 내부 헬퍼
        // =========================================================================

        private OfficialSimResult RunFloor1WithBoundaries(string classId, string policyId, long seed)
        {
            return _simulator.Run(new OfficialSimRequest
            {
                ClassId = classId,
                Seed = seed,
                Scope = OfficialSimScope.UpToFloor,
                MaxFloor = 1,
                RecordCommandTrace = true,
                RecordBoundaryStates = true
            }, OfficialStrategyPolicies.Create(policyId, _catalog));
        }

        private static void AssertBothSidesRejected(
            string label,
            IReadOnlyList<OfficialBoundaryStateRecord> corrupted,
            int expectedCommands,
            int expectedBattles,
            IReadOnlyList<OfficialSimCommand> expectedExecutedCommands,
            bool isStandalone,
            string expectedIssueSubstring = null)
        {
            var val = OfficialStateComparer.ValidateBoundaryTrace(
                corrupted,
                expectedCommands: expectedCommands,
                expectedBattles: expectedBattles,
                expectedExecutedCommands: expectedExecutedCommands,
                isStandaloneBattle: isStandalone);
            Assert.That(val.IsValid, Is.False, $"{label}: ValidateBoundaryTrace must reject corrupted trace");
            if (!string.IsNullOrEmpty(expectedIssueSubstring))
            {
                Assert.That(val.Issues.Any(x => x.Contains(expectedIssueSubstring)), Is.True,
                    $"{label}: expected diagnostic containing '{expectedIssueSubstring}', actual=[{string.Join("; ", val.Issues)}]");
            }

            var cmpBoth = OfficialStateComparer.CompareBoundaryStates(
                corrupted,
                corrupted,
                expectedCommandsA: expectedCommands,
                expectedCommandsB: expectedCommands,
                expectedBattlesA: expectedBattles,
                expectedBattlesB: expectedBattles,
                expectedExecutedCommandsA: expectedExecutedCommands,
                expectedExecutedCommandsB: expectedExecutedCommands,
                isStandaloneBattle: isStandalone);
            Assert.That(cmpBoth.IsEquivalent, Is.False, $"{label}: CompareBoundaryStates must NOT false-pass identical corrupted traces");
        }

        private static List<OfficialBoundaryStateRecord> Renumber(IEnumerable<OfficialBoundaryStateRecord> records)
        {
            var list = new List<OfficialBoundaryStateRecord>();
            int seq = 0;
            foreach (var r in records)
            {
                list.Add(new OfficialBoundaryStateRecord(
                    sequence: seq++,
                    commandIndex: r.CommandIndex,
                    command: r.Command,
                    phase: r.Phase,
                    nodeId: r.NodeId,
                    encounterId: r.EncounterId,
                    battleIndex: r.BattleIndex,
                    boundaryKind: r.BoundaryKind,
                    runSnapshot: r.RunSnapshot,
                    battleSnapshot: r.BattleSnapshot,
                    executionOutcome: r.ExecutionOutcome));
            }
            return list;
        }

        private static List<OfficialBoundaryStateRecord> InsertCopyAt(IReadOnlyList<OfficialBoundaryStateRecord> source, int copyFromIdx, int insertAtIdx)
        {
            var list = source.ToList();
            list.Insert(insertAtIdx, list[copyFromIdx]);
            return Renumber(list);
        }

        private static OfficialBoundaryStateRecord CloneBoundary(
            OfficialBoundaryStateRecord r,
            int? commandIndex = null,
            OfficialSimCommand command = null,
            OfficialBattleStateSnapshot battleSnapshot = null)
        {
            return new OfficialBoundaryStateRecord(
                sequence: r.Sequence,
                commandIndex: commandIndex ?? r.CommandIndex,
                command: command ?? r.Command,
                phase: r.Phase,
                nodeId: r.NodeId,
                encounterId: r.EncounterId,
                battleIndex: r.BattleIndex,
                boundaryKind: r.BoundaryKind,
                runSnapshot: r.RunSnapshot,
                battleSnapshot: battleSnapshot ?? r.BattleSnapshot,
                executionOutcome: r.ExecutionOutcome);
        }

        private static OfficialBattleEventEntry CloneEventEntry(OfficialBattleEventEntry e, int? eventIndex = null) =>
            new OfficialBattleEventEntry(
                eventIndex ?? e.EventIndex, e.RunId, e.SessionSequence, e.JuSequence, e.Sequence,
                e.CauseSequence, e.RootSequence, e.Stage, e.Kind, e.Source,
                e.ActorEntitySequence, e.TargetEntitySequence, e.CardInstanceId,
                e.DeltaValue, e.AfterValue, e.DetailCode, e.IntentId, e.ResolutionReason, e.RemainingReserve,
                batchIndex: e.BatchIndex);

        private static OfficialBattleEventBatchRecord CloneBatch(
            OfficialBattleEventBatchRecord b,
            string inputActionKind = null,
            JudgmentResultCode? resultCode = null,
            int? eventStartIndex = null,
            int? eventCount = null) =>
            new OfficialBattleEventBatchRecord(
                b.BatchIndex, b.RunId, b.SessionSequence, b.BattleSeed, b.JuSequence,
                inputActionKind ?? b.InputActionKind,
                b.InputActorEntitySequence, b.InputTargetEntitySequence, b.InputCardInstanceId,
                b.DataVersion, b.RngConsumedStart, b.RngConsumedEnd,
                resultCode ?? b.ResultCode,
                eventStartIndex ?? b.EventStartIndex,
                eventCount ?? b.EventCount);
    }
}
