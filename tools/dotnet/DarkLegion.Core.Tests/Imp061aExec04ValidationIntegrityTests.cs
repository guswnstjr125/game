using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using DarkLegion.Core;
using DarkLegion.Sim;
using NUnit.Framework;

namespace DarkLegion.Core.Tests
{
    /// <summary>
    /// IMP-061A EXEC-04 — RESULT VALIDATION AND COMPARISON INTEGRITY 집중 검증 시험 세트.
    /// PM-F03-01~05, 전체 공개 필드 비교·독립 검증 계약(Reflection 누락 방지 감사 포함),
    /// 계층 A/B/C 분리, Sink 부착 경로 및 다전투 격리(§17), 후속 MS-08 소비자 질문 12건(§28)을 검증한다.
    /// </summary>
    [TestFixture]
    [Category("IMP_061A")]
    [Category("IMP_061A_EXEC04")]
    public sealed class Imp061aExec04ValidationIntegrityTests
    {
        private const string ExpectedOfficialFingerprint = "9dfbde9774018daee13fb9d773f5867767b78cabb5d9079d86b2ec2d10d20b9b";

        private OfficialProductCatalog _catalog;
        private OfficialCoreSimulator _simulator;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            _catalog = DesignDataFiles.LoadOfficial();
            _simulator = new OfficialCoreSimulator(_catalog);
        }

        // =========================================================================
        // PM-F03-01 — 실행 식별 정보 전체 비교 (PolicyVersion, ContentFingerprint, PolicySeed 포함)
        // =========================================================================

        [Test]
        public void PM_F03_01_ExecutionIdentityComparison_AllIdentityFieldsDetected_AndNormalControlPasses()
        {
            var runA = RunFloor1("NEC", OfficialStrategyPolicyIds.Tempo, 2026L, recordBoundaries: true);
            var runB = RunFloor1("NEC", OfficialStrategyPolicyIds.Tempo, 2026L, recordBoundaries: true);

            // 정상 대조군 PASS
            var okCmp = OfficialStateComparer.CompareSimResults(runA, runB, requireBoundaryStates: true);
            Assert.That(okCmp.IsComparable, Is.True);
            Assert.That(okCmp.IsNormalReproducibilityPass, Is.True);
            Assert.That(okCmp.IsEquivalent, Is.True, string.Join("; ", okCmp.Differences));

            // 1. PolicyVersion 단독 변조 -> 불일치 검출 (PM-F03-01 직접 재현 및 해결 확인)
            {
                var copy = CloneSimResult(runB);
                copy.PolicyVersion = "2.0-different";
                var cmp = OfficialStateComparer.CompareSimResults(runA, copy, requireBoundaryStates: true);
                Assert.That(cmp.IsEquivalent, Is.False);
                Assert.That(cmp.IsNormalReproducibilityPass, Is.False);
                Assert.That(cmp.Differences.Any(d => d.StartsWith("PolicyVersion:", StringComparison.Ordinal)), Is.True, string.Join("; ", cmp.Differences));
            }

            // 2. ContentFingerprint 단독 변조 -> 불일치 검출 (PM-F03-01 직접 재현 및 해결 확인)
            {
                var copy = CloneSimResult(runB);
                copy.ContentFingerprint = "0000000000000000000000000000000000000000000000000000000000000000";
                var cmp = OfficialStateComparer.CompareSimResults(runA, copy, requireBoundaryStates: true);
                Assert.That(cmp.IsEquivalent, Is.False);
                Assert.That(cmp.Differences.Any(d => d.StartsWith("ContentFingerprint:", StringComparison.Ordinal)), Is.True, string.Join("; ", cmp.Differences));
            }

            // 3. PolicySeed 단독 변조 -> 불일치 검출
            {
                var copy = CloneSimResult(runB);
                copy.PolicySeed = runB.PolicySeed + 1;
                var cmp = OfficialStateComparer.CompareSimResults(runA, copy, requireBoundaryStates: true);
                Assert.That(cmp.IsEquivalent, Is.False);
                Assert.That(cmp.Differences.Any(d => d.StartsWith("PolicySeed:", StringComparison.Ordinal)), Is.True, string.Join("; ", cmp.Differences));
            }

            // 4. ClassId / Seed / PolicyId / Scope / MaxFloor 단독 변조 및 실제 Run(SingleBattle) vs RunBattle(IsStandaloneBattle=true) 대조 -> 모두 검출
            AssertSingleFieldDiffDetected(runA, runB, r => r.ClassId = "HOL", "ClassId:");
            AssertSingleFieldDiffDetected(runA, runB, r => r.Seed = 9999L, "Seed:");
            AssertSingleFieldDiffDetected(runA, runB, r => r.PolicyId = "BOT-SURVIVE", "PolicyId:");
            AssertSingleFieldDiffDetected(runA, runB, r => r.Scope = OfficialSimScope.FullRun, "Scope:");
            AssertSingleFieldDiffDetected(runA, runB, r => r.MaxFloor = 5, "MaxFloor:");
            {
                var runSingle = _simulator.Run(new OfficialSimRequest
                {
                    ClassId = "NEC", Seed = 2026L, Scope = OfficialSimScope.SingleBattle, MaxFloor = 1, RecordBoundaryStates = true
                }, OfficialStrategyPolicies.CreateTempo(_catalog));
                var standaloneBattle = _simulator.RunBattle(new OfficialBattleSimRequest
                {
                    ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 2026L, BattleSeed = 2026, RecordBoundaryStates = true
                }, OfficialStrategyPolicies.CreateTempo(_catalog));
                Assert.That(OfficialStateComparer.ValidateSimResult(runSingle, requireBoundaryStates: true).IsValid, Is.True);
                Assert.That(OfficialStateComparer.ValidateSimResult(standaloneBattle, requireBoundaryStates: true).IsValid, Is.True);
                var cmpMode = OfficialStateComparer.CompareSimResults(runSingle, standaloneBattle, requireBoundaryStates: true);
                Assert.That(cmpMode.IsEquivalent, Is.False);
                Assert.That(cmpMode.Differences.Any(d => d.StartsWith("IsStandaloneBattle:", StringComparison.Ordinal)), Is.True, string.Join("; ", cmpMode.Differences));
            }

            // 5. 필수 식별 정보 양측 동일 누락 -> 계층 A 실패, 거짓 PASS 0건
            foreach (var (name, mutator, expected) in new (string, Action<OfficialSimResult>, string)[]
            {
                ("ClassId", r => r.ClassId = "", "MissingClassId"),
                ("PolicyId", r => r.PolicyId = "   ", "MissingPolicyId"),
                ("PolicyVersion", r => r.PolicyVersion = null, "MissingPolicyVersion"),
                ("ContentFingerprint", r => r.ContentFingerprint = "", "MissingContentFingerprint")
            })
            {
                var badA = CloneSimResult(runA);
                var badB = CloneSimResult(runB);
                mutator(badA);
                mutator(badB);
                var val = OfficialStateComparer.ValidateSimResult(badA, requireBoundaryStates: true);
                Assert.That(val.IsValid, Is.False, $"{name} missing must fail ValidateSimResult");
                Assert.That(val.Issues.Any(x => x.Contains(expected)), Is.True, $"{name}: {string.Join("; ", val.Issues)}");
                var cmpBoth = OfficialStateComparer.CompareSimResults(badA, badB, requireBoundaryStates: true);
                Assert.That(cmpBoth.IsEquivalent, Is.False, $"{name} missing on both sides must NOT PASS");
            }
        }

        // =========================================================================
        // PM-F03-02 — 정상 종료 분류 완전성 (OfficialSimOutcome 9종 + 미정의 Enum + 일관성)
        // =========================================================================

        [Test]
        public void PM_F03_02_AllOutcomeValuesAndConsistencyChecks_StrictlyClassifiedAndValidated()
        {
            // 1. 실제 Enum 9종 전체 분류표 확인
            Assert.That(Enum.GetValues(typeof(OfficialSimOutcome)).Length, Is.EqualTo(9), "OfficialSimOutcome 정의 개수 확인");
            Assert.That(OfficialStateComparer.ClassifyTermination(OfficialSimOutcome.Victory), Is.EqualTo(OfficialSimTerminationKind.NormalVictory));
            Assert.That(OfficialStateComparer.ClassifyTermination(OfficialSimOutcome.Defeat), Is.EqualTo(OfficialSimTerminationKind.NormalDefeat));
            Assert.That(OfficialStateComparer.ClassifyTermination(OfficialSimOutcome.Forfeited), Is.EqualTo(OfficialSimTerminationKind.NormalForfeit));
            Assert.That(OfficialStateComparer.ClassifyTermination(OfficialSimOutcome.ScopeCompleted), Is.EqualTo(OfficialSimTerminationKind.NormalScopeCompleted));
            Assert.That(OfficialStateComparer.ClassifyTermination(OfficialSimOutcome.Unfinished), Is.EqualTo(OfficialSimTerminationKind.NormalUnfinished));
            Assert.That(OfficialStateComparer.ClassifyTermination(OfficialSimOutcome.InProgress), Is.EqualTo(OfficialSimTerminationKind.NonTerminal));
            Assert.That(OfficialStateComparer.ClassifyTermination(OfficialSimOutcome.AwaitingChoice), Is.EqualTo(OfficialSimTerminationKind.NonTerminal));
            Assert.That(OfficialStateComparer.ClassifyTermination(OfficialSimOutcome.IllegalCommand), Is.EqualTo(OfficialSimTerminationKind.IllegalCommand));
            Assert.That(OfficialStateComparer.ClassifyTermination(OfficialSimOutcome.SimulationError), Is.EqualTo(OfficialSimTerminationKind.SimulationError));
            Assert.That(OfficialStateComparer.ClassifyTermination((OfficialSimOutcome)999), Is.EqualTo(OfficialSimTerminationKind.Unknown));

            var baseRun = RunFloor1("NEC", OfficialStrategyPolicyIds.Tempo, 2026L, recordBoundaries: false);

            // 2. 비종료 상태(InProgress, AwaitingChoice)는 구조가 멀쩡해도 절대 Valid/PASS가 될 수 없다 (PM-F03-02 직접 재현 & 해결!)
            foreach (var nonTerm in new[] { OfficialSimOutcome.InProgress, OfficialSimOutcome.AwaitingChoice })
            {
                var rA = CloneSimResult(baseRun);
                var rB = CloneSimResult(baseRun);
                rA.Outcome = nonTerm;
                rA.Classification = OfficialCoreSimulator.ClassificationOf(nonTerm);
                rB.Outcome = nonTerm;
                rB.Classification = OfficialCoreSimulator.ClassificationOf(nonTerm);

                var val = OfficialStateComparer.ValidateSimResult(rA, requireBoundaryStates: false);
                Assert.That(val.Status, Is.EqualTo(OfficialRecordValidationStatus.NonTerminalOutcome), nonTerm.ToString());
                Assert.That(val.IsValid, Is.False, nonTerm.ToString());
                Assert.That(val.IsNormalExecution, Is.False, nonTerm.ToString());
                Assert.That(val.IsComparable, Is.False, nonTerm.ToString());

                var cmp = OfficialStateComparer.CompareSimResults(rA, rB, requireBoundaryStates: false);
                Assert.That(cmp.IsComparable, Is.False, nonTerm.ToString());
                Assert.That(cmp.IsEquivalent, Is.False, $"양측 동일 {nonTerm}는 정상 PASS 불가");
                Assert.That(cmp.IsNormalReproducibilityPass, Is.False);
            }

            // 3. 미정의 Enum (Outcome & Scope) -> UncomparableState, IsComparable=false, PASS 불가
            {
                var badOut = CloneSimResult(baseRun);
                badOut.Outcome = (OfficialSimOutcome)999;
                var valOut = OfficialStateComparer.ValidateSimResult(badOut, requireBoundaryStates: false);
                Assert.That(valOut.Status, Is.EqualTo(OfficialRecordValidationStatus.UncomparableState));
                Assert.That(valOut.IsComparable, Is.False);
                Assert.That(OfficialStateComparer.CompareSimResults(badOut, badOut, requireBoundaryStates: false).IsEquivalent, Is.False);

                var badScope = CloneSimResult(baseRun);
                badScope.Scope = (OfficialSimScope)999;
                var valScope = OfficialStateComparer.ValidateSimResult(badScope, requireBoundaryStates: false);
                Assert.That(valScope.Status, Is.EqualTo(OfficialRecordValidationStatus.UncomparableState));
                Assert.That(valScope.IsComparable, Is.False);
            }

            // 4. ScopeCompleted / Unfinished / Defeat / Forfeited 구분 확인
            {
                var valScopeComp = OfficialStateComparer.ValidateSimResult(baseRun, requireBoundaryStates: false);
                Assert.That(valScopeComp.IsValid, Is.True);
                Assert.That(valScopeComp.TerminationKind, Is.EqualTo(OfficialSimTerminationKind.NormalScopeCompleted));
                Assert.That(valScopeComp.IsFullRunVictory, Is.False, "ScopeCompleted를 전체 런 승리로 오분류 금지");

                var passOnly = new ScriptedCommandPolicy("test-pass-f0302", Array.Empty<Func<OfficialSimState, IReadOnlyList<OfficialSimCommand>, OfficialSimCommand>>());
                var defeat = _simulator.RunBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 502L, BattleSeed = 502, MaxBattleTurnsSafetyLimit = 100 }, passOnly);
                var valDefeat = OfficialStateComparer.ValidateSimResult(defeat, requireBoundaryStates: false);
                Assert.That(valDefeat.IsValid, Is.True);
                Assert.That(valDefeat.IsNormalExecution, Is.True);
                Assert.That(valDefeat.TerminationKind, Is.EqualTo(OfficialSimTerminationKind.NormalDefeat), "자연 패배는 오류 오분류 금지");
                Assert.That(valDefeat.IsFullRunVictory, Is.False);

                var unfin = _simulator.RunBattle(new OfficialBattleSimRequest { ClassId = "HOL", EncounterId = "ENC.F1.N1", RunSeed = 501L, BattleSeed = 501, MaxBattleTurnsSafetyLimit = 1 }, passOnly);
                var valUnfin = OfficialStateComparer.ValidateSimResult(unfin, requireBoundaryStates: false);
                Assert.That(valUnfin.IsValid, Is.True);
                Assert.That(valUnfin.TerminationKind, Is.EqualTo(OfficialSimTerminationKind.NormalUnfinished));
                Assert.That(valUnfin.IsFullRunVictory, Is.False);

                var forfeitPol = new ScriptedCommandPolicy("test-forfeit-f0302", new Func<OfficialSimState, IReadOnlyList<OfficialSimCommand>, OfficialSimCommand>[] { (_, l) => l.Single(c => c.Kind == OfficialSimCommandKind.Forfeit) });
                var forfeited = _simulator.Run(new OfficialSimRequest { ClassId = "BEA", Seed = 2026L, Scope = OfficialSimScope.UpToFloor, MaxFloor = 1 }, forfeitPol);
                var valForf = OfficialStateComparer.ValidateSimResult(forfeited, requireBoundaryStates: false);
                Assert.That(valForf.IsValid, Is.True);
                Assert.That(valForf.TerminationKind, Is.EqualTo(OfficialSimTerminationKind.NormalForfeit), "기권과 자연 패배 분리");
            }

            // 5. 결과 분류·종료 사유·오류 코드 일관성 위반 -> 양측 동일 변조여도 100% 검출
            {
                var wrongClass = CloneSimResult(baseRun);
                wrongClass.Classification = "Victory"; // Outcome=ScopeCompleted와 모순
                var v = OfficialStateComparer.ValidateSimResult(wrongClass, requireBoundaryStates: false);
                Assert.That(v.IsValid, Is.False);
                Assert.That(v.Issues.Any(x => x.Contains("ClassificationMismatchOutcome")), Is.True);
                Assert.That(OfficialStateComparer.CompareSimResults(wrongClass, wrongClass, requireBoundaryStates: false).IsEquivalent, Is.False);

                var missingReason = CloneSimResult(baseRun);
                missingReason.EndReason = "";
                var vReason = OfficialStateComparer.ValidateSimResult(missingReason, requireBoundaryStates: false);
                Assert.That(vReason.IsValid, Is.False);
                Assert.That(vReason.Issues.Any(x => x.Contains("MissingEndReason")), Is.True);

                var normalWithErr = CloneSimResult(baseRun);
                normalWithErr.ErrorCode = "SPURIOUS_ERROR";
                var vErr = OfficialStateComparer.ValidateSimResult(normalWithErr, requireBoundaryStates: false);
                Assert.That(vErr.IsValid, Is.False);
                Assert.That(vErr.Issues.Any(x => x.Contains("NormalOutcomeCarriesErrorCode")), Is.True);
            }
        }

        // =========================================================================
        // PM-F03-03 — 오류 진단과 정상 재현성 판정 엄격 분리 (필수 10가지 사례)
        // =========================================================================

        [Test]
        public void PM_F03_03_ErrorDiagnosticVsNormalReproducibility_StrictlySeparatedAcrossAllTenCases()
        {
            var normalRun = RunFloor1("NEC", OfficialStrategyPolicyIds.Tempo, 2026L, recordBoundaries: true);

            OfficialSimResult RunSaveError(int failAtWrite)
            {
                var fs = new SimMemoryFileSystem { ShouldFailWrite = (_, c) => c >= failAtWrite };
                return _simulator.Run(new OfficialSimRequest
                {
                    ClassId = "NEC", Seed = 2026L, Scope = OfficialSimScope.SingleBattle, MaxFloor = 1,
                    RecordBoundaryStates = true, MemoryFileSystem = fs
                }, OfficialStrategyPolicies.CreateTempo(_catalog));
            }

            OfficialSimResult RunIllegal(string forgedKey)
            {
                var forged = new OfficialSimCommand(OfficialSimCommandKind.PlayCard, forgedKey, cardInstanceId: 99999, cardId: "NO_CARD");
                var pol = new ScriptedCommandPolicy("test-ill-" + forgedKey, new Func<OfficialSimState, IReadOnlyList<OfficialSimCommand>, OfficialSimCommand>[] { (_, __) => forged });
                return _simulator.Run(new OfficialSimRequest
                {
                    ClassId = "NEC", Seed = 2026L, Scope = OfficialSimScope.SingleBattle, MaxFloor = 1, RecordBoundaryStates = true
                }, pol);
            }

            var simErrA = RunSaveError(2);
            var simErrB = RunSaveError(2);
            var simErrDiff = CloneSimResult(simErrB);
            simErrDiff.ErrorDetail = "DIFFERENT_DETAIL";

            var illA = RunIllegal("forged:illegal:A");
            var illB = RunIllegal("forged:illegal:A");
            var illDiff = RunIllegal("forged:illegal:B");

            // 사례 1: 양측 동일 SimulationError -> 정상 PASS 절대 false, 진단 비교는 IsDiagnosticEquivalent=true & Status=ExecutionError
            {
                var normCmp = OfficialStateComparer.CompareSimResults(simErrA, simErrB, requireBoundaryStates: true);
                Assert.That(normCmp.Mode, Is.EqualTo(OfficialSimComparisonMode.NormalReproducibility));
                Assert.That(normCmp.IsEquivalent, Is.False);
                Assert.That(normCmp.IsNormalReproducibilityPass, Is.False);
                Assert.That(normCmp.ValidationA.Status, Is.EqualTo(OfficialRecordValidationStatus.ExecutionError));

                var diagCmp = OfficialStateComparer.CompareSimResultsForDiagnostics(simErrA, simErrB, requireBoundaryStates: true);
                Assert.That(diagCmp.Mode, Is.EqualTo(OfficialSimComparisonMode.Diagnostic));
                Assert.That(diagCmp.IsEquivalent, Is.False, "진단 모드에서도 정상 재현성 IsEquivalent는 반드시 false");
                Assert.That(diagCmp.IsNormalReproducibilityPass, Is.False);
                Assert.That(diagCmp.ValidationA.Status, Is.EqualTo(OfficialRecordValidationStatus.ExecutionError));
                Assert.That(diagCmp.ValidationA.IsValid, Is.False);
                Assert.That(diagCmp.ValidationA.IsStructurallyValid, Is.True);
                Assert.That(diagCmp.IsDiagnosticEquivalent, Is.True, string.Join("; ", diagCmp.Differences));
            }

            // 사례 2: 양측 서로 다른 SimulationError -> 진단 비교도 IsDiagnosticEquivalent=false + ErrorDetail 차이 보존
            {
                var diagDiff = OfficialStateComparer.CompareSimResultsForDiagnostics(simErrA, simErrDiff, requireBoundaryStates: true);
                Assert.That(diagDiff.IsEquivalent, Is.False);
                Assert.That(diagDiff.IsDiagnosticEquivalent, Is.False);
                Assert.That(diagDiff.Differences.Any(d => d.StartsWith("ErrorDetail:", StringComparison.Ordinal)), Is.True);
            }

            // 사례 3: 양측 동일 IllegalCommand -> 정상 PASS false, 진단 동등성 true & Status=IllegalCommandTermination
            {
                var normCmp = OfficialStateComparer.CompareSimResults(illA, illB, requireBoundaryStates: true);
                Assert.That(normCmp.IsEquivalent, Is.False);
                Assert.That(normCmp.IsNormalReproducibilityPass, Is.False);

                var diagCmp = OfficialStateComparer.CompareSimResultsForDiagnostics(illA, illB, requireBoundaryStates: true);
                Assert.That(diagCmp.IsEquivalent, Is.False);
                Assert.That(diagCmp.IsNormalReproducibilityPass, Is.False);
                Assert.That(diagCmp.ValidationA.Status, Is.EqualTo(OfficialRecordValidationStatus.IllegalCommandTermination));
                Assert.That(diagCmp.ValidationA.IsValid, Is.False);
                Assert.That(diagCmp.IsDiagnosticEquivalent, Is.True, string.Join("; ", diagCmp.Differences));
            }

            // 사례 4: 양측 서로 다른 IllegalCommand -> 진단 동등성 false
            {
                var diagDiff = OfficialStateComparer.CompareSimResultsForDiagnostics(illA, illDiff, requireBoundaryStates: true);
                Assert.That(diagDiff.IsEquivalent, Is.False);
                Assert.That(diagDiff.IsDiagnosticEquivalent, Is.False);
            }

            // 사례 5 & 6: 정상 실행 vs 오류 실행 / 정상 실행 vs 불법 명령 실행 -> 정상·진단 모두 false
            {
                var cmpErr = OfficialStateComparer.CompareSimResultsForDiagnostics(normalRun, simErrA, requireBoundaryStates: true);
                Assert.That(cmpErr.IsEquivalent, Is.False);
                Assert.That(cmpErr.IsDiagnosticEquivalent, Is.False);

                var cmpIll = OfficialStateComparer.CompareSimResultsForDiagnostics(normalRun, illA, requireBoundaryStates: true);
                Assert.That(cmpIll.IsEquivalent, Is.False);
                Assert.That(cmpIll.IsDiagnosticEquivalent, Is.False);
            }

            // 사례 7: allowErrorOrIllegalTermination=true 호환 오버로드도 절대 IsEquivalent=true를 반환하지 않음
            {
                var legacyDiag = OfficialStateComparer.CompareSimResults(simErrA, simErrB, requireBoundaryStates: true, allowErrorOrIllegalTermination: true);
                Assert.That(legacyDiag.Mode, Is.EqualTo(OfficialSimComparisonMode.Diagnostic));
                Assert.That(legacyDiag.IsEquivalent, Is.False);
                Assert.That(legacyDiag.IsNormalReproducibilityPass, Is.False);
                Assert.That(legacyDiag.IsDiagnosticEquivalent, Is.True);
            }

            // 사례 8: 오류 정보 누락(ErrorCode 공백) -> 구조 불완전으로 진단 동등성도 false
            {
                var missingCode = CloneSimResult(simErrA);
                missingCode.ErrorCode = "";
                var v = OfficialStateComparer.ValidateSimResult(missingCode, requireBoundaryStates: true, allowErrorOrIllegalTermination: true);
                Assert.That(v.IsStructurallyValid, Is.False);
                Assert.That(v.Issues.Any(x => x.Contains("SimulationErrorMissingErrorCode")), Is.True);
                Assert.That(OfficialStateComparer.CompareSimResultsForDiagnostics(missingCode, missingCode, requireBoundaryStates: true).IsDiagnosticEquivalent, Is.False);
            }

            // 사례 9: 오류 상태와 정상 분류의 모순 -> 구조 불완전으로 진단 동등성도 false
            {
                var contra = CloneSimResult(simErrA);
                contra.Classification = "Defeat";
                var v = OfficialStateComparer.ValidateSimResult(contra, requireBoundaryStates: true, allowErrorOrIllegalTermination: true);
                Assert.That(v.IsStructurallyValid, Is.False);
                Assert.That(OfficialStateComparer.CompareSimResultsForDiagnostics(contra, contra, requireBoundaryStates: true).IsDiagnosticEquivalent, Is.False);
            }

            // 사례 10: 오류 진단 기록 자체 불완전(경계 누락) -> 진단 동등성도 false
            {
                var brokenDiag = CloneSimResult(illA);
                brokenDiag.BoundaryStates.RemoveAt(0);
                var v = OfficialStateComparer.ValidateSimResult(brokenDiag, requireBoundaryStates: true, allowErrorOrIllegalTermination: true);
                Assert.That(v.IsStructurallyValid, Is.False);
                Assert.That(OfficialStateComparer.CompareSimResultsForDiagnostics(brokenDiag, brokenDiag, requireBoundaryStates: true).IsDiagnosticEquivalent, Is.False);
            }
        }

        // =========================================================================
        // PM-F03-04 — 잘못된 결과 입력 안전성 (NullReferenceException 0건, 거짓 PASS 0건)
        // =========================================================================

        [Test]
        public void PM_F03_04_MalformedNullAndOutOfRangeInputs_ZeroUnhandledExceptionsAndZeroFalsePass()
        {
            var good = RunFloor1("NEC", OfficialStrategyPolicyIds.Tempo, 2026L, recordBoundaries: true);

            // 1. null Battle 레코드 (PM-F03-04 직접 재현: 기존 EXEC-03에서 NullReferenceException 발생하던 경로!)
            {
                var withNullBattleA = CloneSimResult(good);
                var withNullBattleB = CloneSimResult(good);
                withNullBattleA.Battles[0] = null;
                withNullBattleB.Battles[0] = null;

                var val = OfficialStateComparer.ValidateSimResult(withNullBattleA, requireBoundaryStates: false);
                Assert.That(val.Status, Is.EqualTo(OfficialRecordValidationStatus.MissingRequiredRecord));
                Assert.That(val.IsComparable, Is.False);
                Assert.That(val.Issues.Any(x => x.Contains("Battle[0]Null")), Is.True);

                OfficialSimComparisonResult cmpBoth = null;
                Assert.DoesNotThrow(() => cmpBoth = OfficialStateComparer.CompareSimResults(withNullBattleA, withNullBattleB, requireBoundaryStates: false));
                Assert.That(cmpBoth.IsComparable, Is.False);
                Assert.That(cmpBoth.IsEquivalent, Is.False);
                Assert.That(cmpBoth.Differences.Any(d => d.Contains("Battle[0]Null")), Is.True);

                OfficialSimComparisonResult cmpOne = null;
                Assert.DoesNotThrow(() => cmpOne = OfficialStateComparer.CompareSimResults(good, withNullBattleB, requireBoundaryStates: false));
                Assert.That(cmpOne.IsComparable, Is.False);
                Assert.That(cmpOne.IsEquivalent, Is.False);
            }

            // 2. null ExecutedCommand 원소 (단측 & 양측)
            {
                var nullCmd = CloneSimResult(good);
                nullCmd.ExecutedCommands[0] = null;
                var val = OfficialStateComparer.ValidateSimResult(nullCmd, requireBoundaryStates: true);
                Assert.That(val.Status, Is.EqualTo(OfficialRecordValidationStatus.MissingRequiredRecord));
                Assert.That(val.IsComparable, Is.False);
                Assert.DoesNotThrow(() =>
                {
                    var cmp = OfficialStateComparer.CompareSimResults(nullCmd, nullCmd, requireBoundaryStates: true);
                    Assert.That(cmp.IsComparable, Is.False);
                    Assert.That(cmp.IsEquivalent, Is.False);
                });
            }

            // 3. null OfficialSimResult (단측 & 양측)
            {
                Assert.DoesNotThrow(() =>
                {
                    var cmpBothNull = OfficialStateComparer.CompareSimResults(null, null, requireBoundaryStates: true);
                    Assert.That(cmpBothNull.IsComparable, Is.False);
                    Assert.That(cmpBothNull.IsEquivalent, Is.False);
                    var cmpOneNull = OfficialStateComparer.CompareSimResults(good, null, requireBoundaryStates: true);
                    Assert.That(cmpOneNull.IsComparable, Is.False);
                    Assert.That(cmpOneNull.IsEquivalent, Is.False);
                });
            }

            // 4. null BoundaryStateRecord 원소 / null FinalRunSnapshot / null Battle.EventLog
            {
                var nullBound = CloneSimResult(good);
                nullBound.BoundaryStates[0] = null;
                Assert.That(OfficialStateComparer.ValidateSimResult(nullBound, requireBoundaryStates: true).IsComparable, Is.False);
                Assert.That(OfficialStateComparer.CompareSimResults(nullBound, nullBound, requireBoundaryStates: true).IsEquivalent, Is.False);

                var nullRunSnap = CloneSimResult(good);
                nullRunSnap.FinalRunSnapshot = null;
                Assert.That(OfficialStateComparer.ValidateSimResult(nullRunSnap, requireBoundaryStates: false).IsComparable, Is.False);

                var nullEvLog = CloneSimResult(good);
                nullEvLog.Battles[0] = CloneBattleRecord(good.Battles[0]);
                nullEvLog.Battles[0].EventLog = null;
                Assert.That(OfficialStateComparer.ValidateSimResult(nullEvLog, requireBoundaryStates: false).IsComparable, Is.False);
            }

            // 5. 음수·범위 밖 수치·컬렉션 null 원소·모순 상태
            var badCases = new (string Label, Action<OfficialSimResult> Mutate, string ExpectedIssue)[]
            {
                ("MaxFloor=0", r => r.MaxFloor = 0, "InvalidMaxFloor"),
                ("MaxFloor=6", r => r.MaxFloor = 6, "InvalidMaxFloor"),
                ("CommandsExecuted=-1", r => r.CommandsExecuted = -1, "NegativeCommandsExecuted"),
                ("IllegalAttempts=-1", r => r.IllegalCommandAttempts = -1, "NegativeIllegalCommandAttempts"),
                ("NodesCompleted=-1", r => r.NodesCompleted = -1, "NegativeNodesCompleted"),
                ("FloorReached=9", r => r.FloorReached = 9, "InvalidFloorReached"),
                ("FinalMaxHp=-1", r => r.FinalMaxHp = -1, "NegativeFinalMaxHp"),
                ("FinalGold=-1", r => r.FinalGold = -1, "NegativeFinalGold"),
                ("DeckNullItem", r => r.FinalDeckCardIds.Add(null), "FinalDeckCardIds"),
                ("RelicNullItem", r => r.FinalRelicIds.Add(""), "FinalRelicIds"),
                ("VisitedNullItem", r => r.VisitedNodeIds.Add(null), "VisitedNodeIds"),
                ("ClearedFloorOutOfRange", r => r.ClearedFloors.Add(9), "ClearedFloors"),
                ("NodesVsVisitedMismatch", r => r.NodesCompleted = r.VisitedNodeIds.Count + 1, "NodesCompletedMismatchVisitedNodes"),
                ("FinalStateHashTampered", r => r.FinalStateHash = "deadbeef", "FinalStateHashMismatchRunSnapshot"),
                ("BattleFloorInvalid", r => { r.Battles[0] = CloneBattleRecord(r.Battles[0]); r.Battles[0].Floor = 0; }, "InvalidFloor"),
                ("BattleNodeInvalid", r => { r.Battles[0] = CloneBattleRecord(r.Battles[0]); r.Battles[0].Node = 10; }, "InvalidNode"),
                ("BattleNegativeTurns", r => { r.Battles[0] = CloneBattleRecord(r.Battles[0]); r.Battles[0].Turns = -1; }, "NegativeTurns"),
                ("BattleNegativeRng", r => { r.Battles[0] = CloneBattleRecord(r.Battles[0]); r.Battles[0].BattleRngConsumed = -1; }, "NegativeBattleRngConsumed"),
                ("BattleHashTampered", r => { r.Battles[0] = CloneBattleRecord(r.Battles[0]); r.Battles[0].FinalStateHash = "badhash"; }, "FinalStateHashMismatchSnapshot"),
                ("BattleClassificationWrong", r => { r.Battles[0] = CloneBattleRecord(r.Battles[0]); r.Battles[0].Classification = "Defeat"; }, "ClassificationMismatch")
            };

            foreach (var (label, mutate, expectedIssue) in badCases)
            {
                var bad = CloneSimResult(good);
                mutate(bad);
                OfficialSimValidationResult val = null;
                Assert.DoesNotThrow(() => val = OfficialStateComparer.ValidateSimResult(bad, requireBoundaryStates: false), label);
                Assert.That(val.IsValid, Is.False, $"{label} must fail ValidateSimResult");
                Assert.That(val.Issues.Any(x => x.Contains(expectedIssue)), Is.True, $"{label}: expected '{expectedIssue}', got [{string.Join("; ", val.Issues)}]");

                OfficialSimComparisonResult cmpBoth = null;
                Assert.DoesNotThrow(() => cmpBoth = OfficialStateComparer.CompareSimResults(bad, bad, requireBoundaryStates: false), label);
                Assert.That(cmpBoth.IsEquivalent, Is.False, $"{label}: identical corrupted pair must NOT PASS");
            }

            // 6. 생성자/진입점 보호 계약 확인
            Assert.Throws<ArgumentNullException>(() => new OfficialSimCommand(OfficialSimCommandKind.EndTurn, null));
            Assert.Throws<ArgumentNullException>(() => _simulator.Run(null, OfficialStrategyPolicies.CreateTempo(_catalog)));
            Assert.Throws<ArgumentNullException>(() => _simulator.Run(new OfficialSimRequest(), null));
            Assert.Throws<ArgumentOutOfRangeException>(() => _simulator.Run(new OfficialSimRequest { MaxFloor = 0 }, OfficialStrategyPolicies.CreateTempo(_catalog)));
            Assert.Throws<ArgumentOutOfRangeException>(() => _simulator.Run(new OfficialSimRequest { MaxFloor = 6 }, OfficialStrategyPolicies.CreateTempo(_catalog)));
        }

        // =========================================================================
        // PM-F03-05 — 명령 실행 결과(ExecutionOutcome) 전체 경계 대응 계약 검증
        // =========================================================================

        [Test]
        public void PM_F03_05_BoundaryExecutionOutcome_PresenceProhibitionAndCrossCheck_AllViolationsDetectedEvenOnBothSides()
        {
            var run = RunFloor1("NEC", OfficialStrategyPolicyIds.Tempo, 2026L, recordBoundaries: true);
            Assert.That(OfficialStateComparer.ValidateSimResult(run, requireBoundaryStates: true).IsValid, Is.True);

            // 1. 실행 결과가 금지된 경계 4종(RunInitial, BeforeRunCommand, BattleInitial, BeforeBattleCommand)에 값 주입 -> 양측 동일 거부
            foreach (var kind in new[]
            {
                OfficialBoundaryKind.RunInitial,
                OfficialBoundaryKind.BeforeRunCommand,
                OfficialBoundaryKind.BattleInitial,
                OfficialBoundaryKind.BeforeBattleCommand
            })
            {
                int idx = run.BoundaryStates.FindIndex(r => r.BoundaryKind == kind);
                Assert.That(idx, Is.GreaterThanOrEqualTo(0), kind.ToString());
                var bad = CloneSimResult(run);
                bad.BoundaryStates[idx] = WithExecutionOutcome(bad.BoundaryStates[idx], OfficialSimOutcome.InProgress);

                var val = OfficialStateComparer.ValidateSimResult(bad, requireBoundaryStates: true);
                Assert.That(val.IsValid, Is.False, $"{kind} must reject non-null ExecutionOutcome");
                Assert.That(val.Issues.Any(x => x.Contains("MustNotCarryExecutionOutcome")), Is.True, string.Join("; ", val.Issues));
                Assert.That(OfficialStateComparer.CompareSimResults(bad, bad, requireBoundaryStates: true).IsEquivalent, Is.False, $"{kind} both-sides forbidden outcome must fail");
            }

            // 2. 실행 결과가 필수인 경계 4종(AfterRunCommand, AfterBattleCommand, BattleFinal, RunFinal)에서 null 누락 -> 양측 동일 거부
            foreach (var kind in new[]
            {
                OfficialBoundaryKind.AfterRunCommand,
                OfficialBoundaryKind.AfterBattleCommand,
                OfficialBoundaryKind.BattleFinal,
                OfficialBoundaryKind.RunFinal
            })
            {
                int idx = run.BoundaryStates.FindIndex(r => r.BoundaryKind == kind);
                Assert.That(idx, Is.GreaterThanOrEqualTo(0), kind.ToString());
                var bad = CloneSimResult(run);
                bad.BoundaryStates[idx] = WithExecutionOutcome(bad.BoundaryStates[idx], null);

                var val = OfficialStateComparer.ValidateSimResult(bad, requireBoundaryStates: true);
                Assert.That(val.IsValid, Is.False, $"{kind} must reject missing ExecutionOutcome");
                Assert.That(val.Issues.Any(x => x.Contains("MissingExecutionOutcome")), Is.True, string.Join("; ", val.Issues));
                Assert.That(OfficialStateComparer.CompareSimResults(bad, bad, requireBoundaryStates: true).IsEquivalent, Is.False, $"{kind} both-sides missing outcome must fail");
            }

            // 3. 유효한 Enum 값으로 ExecutionOutcome 변조 (양측 동일 변조 포함!) -> 권위 스냅샷/레코드 교차 검증으로 100% 검출!
            {
                // 3a. AfterRunCommand: InProgress -> Defeat 변조 (RunSnapshot["SimOutcome"]과 불일치!)
                int idxAfterRun = run.BoundaryStates.FindIndex(r => r.BoundaryKind == OfficialBoundaryKind.AfterRunCommand && r.ExecutionOutcome == OfficialSimOutcome.InProgress);
                var badAfterRun = CloneSimResult(run);
                badAfterRun.BoundaryStates[idxAfterRun] = WithExecutionOutcome(badAfterRun.BoundaryStates[idxAfterRun], OfficialSimOutcome.Defeat);
                var v1 = OfficialStateComparer.ValidateSimResult(badAfterRun, requireBoundaryStates: true);
                Assert.That(v1.IsValid, Is.False);
                Assert.That(v1.Issues.Any(x => x.Contains("ExecutionOutcomeMismatchRunSnapshot")), Is.True, string.Join("; ", v1.Issues));
                Assert.That(OfficialStateComparer.CompareSimResults(badAfterRun, badAfterRun, requireBoundaryStates: true).IsEquivalent, Is.False);

                // 3b. AfterBattleCommand: InProgress -> Victory 변조 (BattleSnapshot["Meta"].Outcome=None과 불일치!)
                int idxAfterBattle = run.BoundaryStates.FindIndex(r => r.BoundaryKind == OfficialBoundaryKind.AfterBattleCommand && r.ExecutionOutcome == OfficialSimOutcome.InProgress);
                var badAfterBattle = CloneSimResult(run);
                badAfterBattle.BoundaryStates[idxAfterBattle] = WithExecutionOutcome(badAfterBattle.BoundaryStates[idxAfterBattle], OfficialSimOutcome.Victory);
                var v2 = OfficialStateComparer.ValidateSimResult(badAfterBattle, requireBoundaryStates: true);
                Assert.That(v2.IsValid, Is.False);
                Assert.That(v2.Issues.Any(x => x.Contains("ExecutionOutcomeVictoryMismatchBattleSnapshot")), Is.True, string.Join("; ", v2.Issues));
                Assert.That(OfficialStateComparer.CompareSimResults(badAfterBattle, badAfterBattle, requireBoundaryStates: true).IsEquivalent, Is.False);

                // 3c. AfterBattleCommand: InProgress -> ScopeCompleted (전투 경계에서 금지된 런 전용 결과!)
                var badBattleScope = CloneSimResult(run);
                badBattleScope.BoundaryStates[idxAfterBattle] = WithExecutionOutcome(badBattleScope.BoundaryStates[idxAfterBattle], OfficialSimOutcome.ScopeCompleted);
                var v3 = OfficialStateComparer.ValidateSimResult(badBattleScope, requireBoundaryStates: true);
                Assert.That(v3.IsValid, Is.False);
                Assert.That(v3.Issues.Any(x => x.Contains("ScopeCompletedInvalidInBattleBoundary")), Is.True, string.Join("; ", v3.Issues));

                // 3d. BattleFinal: Victory -> Defeat 변조 (BattleRecord.SimOutcome 및 BattleSnapshot 모두와 불일치!)
                int idxBattleFinal = run.BoundaryStates.FindIndex(r => r.BoundaryKind == OfficialBoundaryKind.BattleFinal);
                var badBattleFinal = CloneSimResult(run);
                badBattleFinal.BoundaryStates[idxBattleFinal] = WithExecutionOutcome(badBattleFinal.BoundaryStates[idxBattleFinal], OfficialSimOutcome.Defeat);
                var v4 = OfficialStateComparer.ValidateSimResult(badBattleFinal, requireBoundaryStates: true);
                Assert.That(v4.IsValid, Is.False);
                Assert.That(v4.Issues.Any(x => x.Contains("ExecutionOutcomeDefeatMismatchBattleSnapshot") || x.Contains("ExecutionOutcomeMismatchRecord")), Is.True, string.Join("; ", v4.Issues));
                Assert.That(OfficialStateComparer.CompareSimResults(badBattleFinal, badBattleFinal, requireBoundaryStates: true).IsEquivalent, Is.False);

                // 3e. RunFinal: ScopeCompleted -> Victory 변조 (result.Outcome 및 RunSnapshot["SimOutcome"]과 불일치!)
                int idxRunFinal = run.BoundaryStates.FindIndex(r => r.BoundaryKind == OfficialBoundaryKind.RunFinal);
                var badRunFinal = CloneSimResult(run);
                badRunFinal.BoundaryStates[idxRunFinal] = WithExecutionOutcome(badRunFinal.BoundaryStates[idxRunFinal], OfficialSimOutcome.Victory);
                var v5 = OfficialStateComparer.ValidateSimResult(badRunFinal, requireBoundaryStates: true);
                Assert.That(v5.IsValid, Is.False);
                Assert.That(v5.Issues.Any(x => x.Contains("RunFinalExecutionOutcomeMismatchResult") || x.Contains("ExecutionOutcomeMismatchRunSnapshot")), Is.True, string.Join("; ", v5.Issues));
                Assert.That(OfficialStateComparer.CompareSimResults(badRunFinal, badRunFinal, requireBoundaryStates: true).IsEquivalent, Is.False);
            }
        }

        // =========================================================================
        // §14 — 전체 공개 필드 비교 계약 감사 (Reflection 누락 방지 + 전 필드 단독 변조 검출)
        // =========================================================================

        [Test]
        public void EXEC04_PublicFieldAudit_ReflectionGuard_AndSingleFieldMutationCoverage()
        {
            // 1. Reflection 기반 17개 공개 타입 전수 필드 분류 감사 (신규 미분류 필드 추가 시 즉시 FAIL!)
            var classified = new Dictionary<Type, string[]>
            {
                [typeof(OfficialSimResult)] = new[]
                {
                    "ClassId", "Seed", "PolicySeed", "PolicyId", "PolicyVersion", "ContentFingerprint",
                    "Scope", "MaxFloor", "IsStandaloneBattle", "Outcome", "Classification", "EndReason",
                    "ErrorCode", "ErrorDetail", "FloorReached", "NodesCompleted", "FinalNodeId",
                    "FinalHp", "FinalMaxHp", "FinalGold", "CommandsExecuted", "IllegalCommandAttempts",
                    "FinalStateHash", "FinalRunSnapshot", "FinalBattleSnapshot",
                    "FinalDeckCardIds", "FinalRelicIds", "VisitedNodeIds", "ClearedFloors",
                    "Battles", "CommandTrace", "ExecutedCommands", "BoundaryStates", "BoundaryStatesRecorded",
                    "AppliedSettings", "Termination", "CommandExecutions" // EXEC-06
                },
                [typeof(OfficialSimBattleRecord)] = new[]
                {
                    "EncounterId", "Floor", "Node", "Kind", "CoreOutcome", "SimOutcome", "Classification",
                    "Turns", "HpStart", "HpEnd", "TrapsInstalled", "TrapsFired", "AutoAttackSteps",
                    "LastAutoAttackStop", "AutoAttackTrace", "CommandsExecuted", "EventCount", "EventLog",
                    "BattleRngConsumed", "InitialBattleSnapshot", "FinalStateHash", "FinalBattleSnapshot", "EndReason",
                    "Termination" // EXEC-06
                },
                [typeof(OfficialAutoAttackInvocationRecord)] = new[]
                {
                    "CommandIndex", "IsAutoAll", "StepCount", "StopReason", "FirstJuSequence", "LastJuSequence"
                },
                [typeof(OfficialBoundaryStateRecord)] = new[]
                {
                    "Sequence", "CommandIndex", "Command", "Phase", "NodeId", "EncounterId",
                    "BattleIndex", "BoundaryKind", "ExecutionOutcome", "RunSnapshot", "BattleSnapshot",
                    "IsComparable", "UncomparableReason"
                },
                [typeof(OfficialBattleEventLog)] = new[]
                {
                    "Events", "Batches", "BatchCount", "SourceBatchCount", "SourceEventCount",
                    "HasBatchMetadata", "IsComparable", "UncomparableReason", "SourceContentHash" // EXEC-06
                },
                [typeof(OfficialBattleEventBatchRecord)] = new[]
                {
                    "BatchIndex", "RunId", "SessionSequence", "BattleSeed", "JuSequence",
                    "InputActionKind", "InputActorEntitySequence", "InputTargetEntitySequence",
                    "InputCardInstanceId", "DataVersion", "RngConsumedStart", "RngConsumedEnd",
                    "RngConsumedDelta", "ResultCode", "EventStartIndex", "EventCount"
                },
                [typeof(OfficialBattleEventEntry)] = new[]
                {
                    "EventIndex", "BatchIndex", "RunId", "SessionSequence", "JuSequence", "Sequence",
                    "CauseSequence", "RootSequence", "Stage", "Kind", "Source",
                    "ActorEntitySequence", "TargetEntitySequence", "CardInstanceId",
                    "DeltaValue", "AfterValue", "DetailCode", "IntentId", "ResolutionReason", "RemainingReserve"
                },
                [typeof(OfficialRunStateSnapshot)] = new[]
                {
                    "Sections", "OfficialSaveJson", "CanonicalText", "SummaryHash", "IsComparable", "UncomparableReason"
                },
                [typeof(OfficialBattleStateSnapshot)] = new[]
                {
                    "Sections", "CanonicalText", "SummaryHash", "IsComparable", "UncomparableReason"
                },
                [typeof(OfficialSimCommand)] = new[]
                {
                    "Kind", "Key", "CardInstanceId", "CardId", "CardInputType", "PickKeys",
                    "AttackerUnitId", "TargetUnitId", "ChoiceIndex", "TargetId", "RemoveCardInstanceId", "Generation"
                },
                [typeof(OfficialSimRequest)] = new[]
                {
                    "ClassId", "Seed", "PolicySeed", "Scope", "MaxFloor", "RecordCommandTrace",
                    "RecordBoundaryStates", "MaxBattleTurnsSafetyLimit", "MaxActionsPerTurnSafetyLimit",
                    "MaxRunCommandsSafetyLimit", "MemoryFileSystem"
                },
                [typeof(OfficialBattleSimRequest)] = new[]
                {
                    "ClassId", "EncounterId", "RunSeed", "BattleSeed", "PolicySeed", "RecordCommandTrace",
                    "RecordBoundaryStates", "MaxBattleTurnsSafetyLimit", "MaxActionsPerTurnSafetyLimit"
                },
                [typeof(OfficialStateComparisonResult)] = new[]
                {
                    "IsEquivalent", "IsComparable", "Differences", "SummaryHashA", "SummaryHashB"
                },
                [typeof(OfficialEventLogComparisonResult)] = new[]
                {
                    "IsComparable", "IsEquivalent", "EventCountA", "EventCountB", "Differences"
                },
                [typeof(OfficialBoundaryTraceComparisonResult)] = new[]
                {
                    "IsComparable", "IsEquivalent", "CountA", "CountB", "UncomparableCountA", "UncomparableCountB", "Differences"
                },
                [typeof(OfficialRecordValidationResult)] = new[]
                {
                    "Status", "IsValid", "IsComparable", "Issues"
                },
                [typeof(OfficialSimValidationResult)] = new[]
                {
                    "Status", "TerminationKind", "IsValid", "IsNormalExecution", "IsStructurallyValid",
                    "IsFullRunVictory", "IsStandaloneBattleVictory", "IsNormalStatsEligible",
                    "IsRecordingActive", "IsComparable", "Issues", "UsageKind" // EXEC-06
                },
                [typeof(OfficialSimComparisonResult)] = new[]
                {
                    "Mode", "IsComparable", "IsNormalReproducibilityPass", "IsDiagnosticEquivalent",
                    "IsEquivalent", "ValidationA", "ValidationB", "Differences"
                }
            };

            int totalTypes = classified.Count;
            int totalFields = 0;
            foreach (var kv in classified)
            {
                var actualProps = kv.Key
                    .GetProperties(BindingFlags.Public | BindingFlags.Instance)
                    .Select(p => p.Name)
                    .OrderBy(n => n, StringComparer.Ordinal)
                    .ToArray();
                var actualFields = kv.Key
                    .GetFields(BindingFlags.Public | BindingFlags.Instance)
                    .Select(f => f.Name)
                    .ToArray();
                Assert.That(actualFields, Is.Empty, $"{kv.Key.Name} must not expose unclassified public fields");

                var expectedProps = kv.Value.OrderBy(n => n, StringComparer.Ordinal).ToArray();
                CollectionAssert.AreEqual(expectedProps, actualProps, $"Unclassified or mismatched public properties on {kv.Key.Name}");
                totalFields += actualProps.Length;
            }
            TestContext.WriteLine($"EXEC04_FIELD_AUDIT|types={totalTypes}|fields={totalFields}|unclassified=0");

            // 2. EXEC04-D01: OfficialSimResult 및 OfficialSimBattleRecord 전체 비교 필드 단독 변조 검출 시험
            var runA = RunFloor1("NEC", OfficialStrategyPolicyIds.Tempo, 2026L, recordBoundaries: false);
            var runB = RunFloor1("NEC", OfficialStrategyPolicyIds.Tempo, 2026L, recordBoundaries: false);

            AssertSingleFieldDiffDetected(runA, runB, r => r.FloorReached = 3, "FloorReached:", requireBoundaries: false);
            AssertSingleFieldDiffDetected(runA, runB, r => r.NodesCompleted = r.NodesCompleted + 1, "NodesCompleted:", requireBoundaries: false);
            AssertSingleFieldDiffDetected(runA, runB, r => r.FinalNodeId = "F5-N9", "FinalNodeId:", requireBoundaries: false);
            AssertSingleFieldDiffDetected(runA, runB, r => r.FinalHp = r.FinalHp - 1, "FinalHp:", requireBoundaries: false);
            AssertSingleFieldDiffDetected(runA, runB, r => r.FinalMaxHp = r.FinalMaxHp + 5, "FinalMaxHp:", requireBoundaries: false);
            AssertSingleFieldDiffDetected(runA, runB, r => r.FinalGold = r.FinalGold + 1, "FinalGold:", requireBoundaries: false);
            AssertSingleFieldDiffDetected(runA, runB, r => r.ErrorDetail = "extra_detail", "ErrorDetail:", requireBoundaries: false);
            AssertSingleFieldDiffDetected(runA, runB, r => r.FinalDeckCardIds.Add("RD15_C_COM_SS01"), "FinalDeckCardIds", requireBoundaries: false);
            AssertSingleFieldDiffDetected(runA, runB, r => r.FinalRelicIds.Add("RD17-N01"), "FinalRelicIds", requireBoundaries: false);
            AssertSingleFieldDiffDetected(runA, runB, r => r.VisitedNodeIds.Add("F2-N1"), "VisitedNodeIds", requireBoundaries: false);
            AssertSingleFieldDiffDetected(runA, runB, r => r.ClearedFloors.Add(2), "ClearedFloors", requireBoundaries: false);
            AssertSingleFieldDiffDetected(runA, runB, r => r.CommandTrace[0] = "tampered:trace", "CommandTrace", requireBoundaries: false);

            // OfficialSimBattleRecord 개별 필드 변조 검출
            AssertSingleBattleFieldDiffDetected(runA, runB, b => b.EncounterId = "ENC.F1.N9", "Battle[0].EncounterId:");
            AssertSingleBattleFieldDiffDetected(runA, runB, b => b.Floor = 2, "Battle[0].Floor:");
            AssertSingleBattleFieldDiffDetected(runA, runB, b => b.Node = 9, "Battle[0].Node:");
            AssertSingleBattleFieldDiffDetected(runA, runB, b => b.Kind = NodeKind.Boss, "Battle[0].Kind:");
            AssertSingleBattleFieldDiffDetected(runA, runB, b => b.CoreOutcome = BattleOutcome.Defeat, "Battle[0].CoreOutcome:");
            AssertSingleBattleFieldDiffDetected(runA, runB, b => { b.SimOutcome = OfficialSimOutcome.Defeat; b.Classification = "Defeat"; }, "Battle[0].SimOutcome:");
            AssertSingleBattleFieldDiffDetected(runA, runB, b => b.Turns = b.Turns + 1, "Battle[0].Turns:");
            AssertSingleBattleFieldDiffDetected(runA, runB, b => b.HpStart = b.HpStart - 1, "Battle[0].HpStart:");
            AssertSingleBattleFieldDiffDetected(runA, runB, b => b.HpEnd = b.HpEnd - 1, "Battle[0].HpEnd:");
            AssertSingleBattleFieldDiffDetected(runA, runB, b => b.TrapsInstalled = b.TrapsInstalled + 1, "Battle[0].TrapsInstalled:");
            AssertSingleBattleFieldDiffDetected(runA, runB, b => b.TrapsFired = b.TrapsFired + 1, "Battle[0].TrapsFired:");
            AssertSingleBattleFieldDiffDetected(runA, runB, b => b.AutoAttackSteps = b.AutoAttackSteps + 1, "Battle[0].AutoAttackSteps:");
            AssertSingleBattleFieldDiffDetected(runA, runB, b => b.LastAutoAttackStop = AutoAttackStop.NoTarget, "Battle[0].LastAutoAttackStop:");
            AssertSingleBattleFieldDiffDetected(runA, runB, b => b.CommandsExecuted = b.CommandsExecuted + 1, "Battle[0].CommandsExecuted:");
            AssertSingleBattleFieldDiffDetected(runA, runB, b => b.BattleRngConsumed = b.BattleRngConsumed + 1, "Battle[0].BattleRngConsumed:");
            AssertSingleBattleFieldDiffDetected(runA, runB, b => b.EndReason = "DifferentReason", "Battle[0].EndReason:");
        }

        // =========================================================================
        // §17 — Sink 부착 경로, 기존 Sink 보존, 중복 방지, 다전투 격리 감사
        // =========================================================================

        [Test]
        public void EXEC04_SinkAttachmentAudit_PreOpenPreservesExistingSinkZeroDuplicatesAndMultiBattleIsolated()
        {
            // 1. 기존 사용자/외부 Sink가 BattleContext에 이미 등록된 상태에서 AttachPreOpenEventSink + BattleScreenSession.Open 호출:
            //    BattleLog, 기존 Sink, RecordingBattleEventSink 모두 JU#1부터 1회씩 정확히 수신(중복 0, 누락 0)!
            {
                var profile = RunStartProfile.FromMeta(MetaSaveDTO.New());
                var started = _catalog.TryStartOfficialRun("SIM-SINK-AUDIT", 2026L, "NEC", profile, tutorialEnabled: false);
                Assert.That(started.Started, Is.True);
                var battle = RunBattle.StartOfficial(started.Run, _catalog, "ENC.F1.N1", 2026);
                Assert.That(battle.Events.NextJuSequence, Is.EqualTo(1), "BattleScreenSession.Open 이전에는 아직 JU가 시작되지 않아야 한다.");

                var preExistingSink = new RecordingBattleEventSink();
                battle.EventSink = preExistingSink;

                var simSink = OfficialBattleSessionAdapter.AttachPreOpenEventSink(battle);
                var session = BattleScreenSession.Open(started.Run, battle);
                var adapter = new OfficialBattleSessionAdapter(started.Run, session, "ENC.F1.N1", _catalog.ContentFingerprint, simSink);

                // JU#1(BeginPlayerTurn)이 BattleLog, preExistingSink, simSink 모두에 정확히 1회씩 전달되었는지 확인
                Assert.That(battle.Events.NextJuSequence - 1, Is.GreaterThanOrEqualTo(1));
                Assert.That(preExistingSink.BatchCount, Is.EqualTo(battle.Events.NextJuSequence - 1), "기존 Sink 포워딩 보존 및 중복 0");
                Assert.That(simSink.BatchCount, Is.EqualTo(battle.Events.NextJuSequence - 1), "Sim Sink JU#1 포착 및 중복 0");
                Assert.That(simSink.SnapshotBatches()[0].JuId.Sequence, Is.EqualTo(1));
                Assert.That(preExistingSink.SnapshotBatches()[0].JuId.Sequence, Is.EqualTo(1));

                var log = adapter.CaptureEventLog();
                Assert.That(log.IsComparable, Is.True);
                Assert.That(OfficialStateComparer.ValidateEventLog(log, expectedSink: preExistingSink).IsValid, Is.True);
                session.Close();
            }

            // 2. Open 이후 뒤늦게 부착된(preAttachedSink=null) 레거시 호출자는 JU#1 누락을 Core 카운터 교차 검증이 즉시 검출!
            {
                var profile = RunStartProfile.FromMeta(MetaSaveDTO.New());
                var started = _catalog.TryStartOfficialRun("SIM-SINK-LATE", 2026L, "NEC", profile, tutorialEnabled: false);
                var battle = RunBattle.StartOfficial(started.Run, _catalog, "ENC.F1.N1", 2026);
                var session = BattleScreenSession.Open(started.Run, battle); // JU#1 이미 발생!
                var lateAdapter = new OfficialBattleSessionAdapter(started.Run, session, "ENC.F1.N1", _catalog.ContentFingerprint, preAttachedSink: null);
                var lateLog = lateAdapter.CaptureEventLog();
                Assert.That(lateLog.IsComparable, Is.False, "JU#1 누락 시 Core 카운터 교차 검증이 비교 불가로 차단해야 한다.");
                Assert.That(lateLog.UncomparableReason, Does.Contain("MISMATCH_VS_CORE"));
                session.Close();
            }

            // 3. 다전투 런(1층 전체)에서 전투 간 이벤트 세션 분리 및 각 전투 JU#1/EV#1 시작 확인 (전투 간 오염 0건)
            {
                var multiRun = RunFloor1("ELE", OfficialStrategyPolicyIds.Synergy, 2026L, recordBoundaries: true);
                Assert.That(multiRun.Battles.Count, Is.GreaterThanOrEqualTo(4));
                var seenSessions = new HashSet<int>();
                for (int b = 0; b < multiRun.Battles.Count; b++)
                {
                    var log = multiRun.Battles[b].EventLog;
                    Assert.That(log.IsComparable, Is.True, $"Battle[{b}]");
                    Assert.That(log.Batches[0].JuSequence, Is.EqualTo(1), $"Battle[{b}] must start at JU#1");
                    Assert.That(log.Events[0].Sequence, Is.EqualTo(1), $"Battle[{b}] must start at EV#1");
                    Assert.That(seenSessions.Add(log.Batches[0].SessionSequence), Is.True, $"Battle[{b}] must have distinct SessionSequence");
                    Assert.That(OfficialStateComparer.ValidateEventLog(log, requireBatchMetadata: true, requireNonEmpty: true, expectedFinalRngConsumed: multiRun.Battles[b].BattleRngConsumed).IsValid, Is.True);
                }
            }

            TestContext.WriteLine("EXEC04_SINK_AUDIT|preExistingPreserved=PASS|ju1Captured=PASS|zeroDuplicate=PASS|lateAttachBlocked=PASS|multiBattleIsolated=PASS");
        }

        // =========================================================================
        // §28 — R10 후속 MS-08 활용 적격성 12개 질문 전수 검증
        // =========================================================================

        [Test]
        public void EXEC04_R10_TwelveDownstreamConsumerQuestions_AllVerified()
        {
            var runTempo = RunFloor1("NEC", OfficialStrategyPolicyIds.Tempo, 2026L, recordBoundaries: true);
            var runTempoOff = RunFloor1("NEC", OfficialStrategyPolicyIds.Tempo, 2026L, recordBoundaries: false);
            var passOnly = new ScriptedCommandPolicy("test-r10-pass", Array.Empty<Func<OfficialSimState, IReadOnlyList<OfficialSimCommand>, OfficialSimCommand>>());
            var defeat = _simulator.RunBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 502L, BattleSeed = 502, MaxBattleTurnsSafetyLimit = 100 }, passOnly);
            var unfin = _simulator.RunBattle(new OfficialBattleSimRequest { ClassId = "HOL", EncounterId = "ENC.F1.N1", RunSeed = 501L, BattleSeed = 501, MaxBattleTurnsSafetyLimit = 1 }, passOnly);
            var failFs = new SimMemoryFileSystem { ShouldFailWrite = (_, c) => c >= 2 };
            var simErr = _simulator.Run(new OfficialSimRequest { ClassId = "NEC", Seed = 2026L, Scope = OfficialSimScope.SingleBattle, MaxFloor = 1, RecordBoundaryStates = true, MemoryFileSystem = failFs }, OfficialStrategyPolicies.CreateTempo(_catalog));
            var illPol = new ScriptedCommandPolicy("test-r10-ill", new Func<OfficialSimState, IReadOnlyList<OfficialSimCommand>, OfficialSimCommand>[] { (_, __) => new OfficialSimCommand(OfficialSimCommandKind.EndTurn, "bad:key") });
            var illRun = _simulator.Run(new OfficialSimRequest { ClassId = "NEC", Seed = 2026L, Scope = OfficialSimScope.SingleBattle, MaxFloor = 1, RecordBoundaryStates = true }, illPol);

            // Q1: 서로 다른 정책 버전 구분
            var diffVer = CloneSimResult(runTempo);
            diffVer.PolicyVersion = "9.9";
            Assert.That(OfficialStateComparer.CompareSimResults(runTempo, diffVer, requireBoundaryStates: true).IsEquivalent, Is.False);

            // Q2: 서로 다른 콘텐츠 지문 구분
            var diffFp = CloneSimResult(runTempo);
            diffFp.ContentFingerprint = "ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff";
            Assert.That(OfficialStateComparer.CompareSimResults(runTempo, diffFp, requireBoundaryStates: true).IsEquivalent, Is.False);

            // Q3: 정상 패배와 시뮬레이션 오류 구분
            var vDef = OfficialStateComparer.ValidateSimResult(defeat, requireBoundaryStates: false);
            var vErr = OfficialStateComparer.ValidateSimResult(simErr, requireBoundaryStates: true);
            Assert.That(vDef.IsNormalExecution, Is.True);
            Assert.That(vDef.TerminationKind, Is.EqualTo(OfficialSimTerminationKind.NormalDefeat));
            Assert.That(vErr.IsNormalExecution, Is.False);
            Assert.That(vErr.Status, Is.EqualTo(OfficialRecordValidationStatus.ExecutionError));

            // Q4: 미종료와 실제 완료 구분
            var vUnf = OfficialStateComparer.ValidateSimResult(unfin, requireBoundaryStates: false);
            Assert.That(vUnf.TerminationKind, Is.EqualTo(OfficialSimTerminationKind.NormalUnfinished));
            Assert.That(vUnf.IsFullRunVictory, Is.False);

            // Q5: 범위 완료와 전체 런 완료 구분
            var vScope = OfficialStateComparer.ValidateSimResult(runTempo, requireBoundaryStates: true);
            Assert.That(vScope.TerminationKind, Is.EqualTo(OfficialSimTerminationKind.NormalScopeCompleted));
            Assert.That(vScope.IsFullRunVictory, Is.False);

            // Q6: 불법 명령 결과를 정상 통계에서 제외 가능
            var vIll = OfficialStateComparer.ValidateSimResult(illRun, requireBoundaryStates: true);
            Assert.That(vIll.IsNormalExecution, Is.False);
            Assert.That(vIll.IsValid, Is.False);
            Assert.That(vIll.Status, Is.EqualTo(OfficialRecordValidationStatus.IllegalCommandTermination));

            // Q7: 진단용 동등성과 정상 재현성 구분
            var diagCmp = OfficialStateComparer.CompareSimResultsForDiagnostics(simErr, simErr, requireBoundaryStates: true);
            Assert.That(diagCmp.IsNormalReproducibilityPass, Is.False);
            Assert.That(diagCmp.IsEquivalent, Is.False);
            Assert.That(diagCmp.IsDiagnosticEquivalent, Is.True);

            // Q8: 관측 비활성 상태와 관측 실패 구분
            var vOffStrict = OfficialStateComparer.ValidateSimResult(runTempoOff, requireBoundaryStates: true);
            var corruptedBound = CloneSimResult(runTempo);
            corruptedBound.BoundaryStates.Clear();
            var vCorrupted = OfficialStateComparer.ValidateSimResult(corruptedBound, requireBoundaryStates: true);
            Assert.That(vOffStrict.Status, Is.EqualTo(OfficialRecordValidationStatus.RecordingDisabled));
            Assert.That(vCorrupted.Status, Is.EqualTo(OfficialRecordValidationStatus.MissingRequiredRecord));

            // Q9: 불완전한 이벤트·경계 기록 검출
            var badEvRun = CloneSimResult(runTempo);
            badEvRun.Battles[0] = CloneBattleRecord(runTempo.Battles[0]);
            badEvRun.Battles[0].EventLog = OfficialBattleEventLog.FromSink(null);
            Assert.That(OfficialStateComparer.ValidateSimResult(badEvRun, requireBoundaryStates: true).IsValid, Is.False);

            // Q10: 서로 다른 실험 조건 혼합 방지 (Seed / PolicySeed / Scope / MaxFloor)
            var diffSeed = CloneSimResult(runTempo);
            diffSeed.Seed = 9999L;
            Assert.That(OfficialStateComparer.CompareSimResults(runTempo, diffSeed, requireBoundaryStates: true).IsEquivalent, Is.False);

            // Q11: 기존 호출자(RecordBoundaryStates=false 기본값) 정상 호환
            Assert.That(OfficialStateComparer.ValidateSimResult(runTempoOff, requireBoundaryStates: false).IsValid, Is.True);
            Assert.That(OfficialStateComparer.CompareSimResults(runTempoOff, runTempo, requireBoundaryStates: false).IsEquivalent, Is.True);

            // Q12: 결정적 필드와 비결정적 측정(Stopwatch/GC는 결과 DTO에 미혼입) 명확 분리
            Assert.That(runTempo.ContentFingerprint, Is.EqualTo(ExpectedOfficialFingerprint));
            Assert.That(OfficialStateComparer.CompareSimResults(runTempo, RunFloor1("NEC", OfficialStrategyPolicyIds.Tempo, 2026L, recordBoundaries: true), requireBoundaryStates: true).IsEquivalent, Is.True);

            TestContext.WriteLine("EXEC04_R10_12Q|all12=PASS");
        }

        // =========================================================================
        // 내부 헬퍼
        // =========================================================================

        private OfficialSimResult RunFloor1(string classId, string policyId, long seed, bool recordBoundaries) =>
            _simulator.Run(new OfficialSimRequest
            {
                ClassId = classId,
                Seed = seed,
                Scope = OfficialSimScope.UpToFloor,
                MaxFloor = 1,
                RecordCommandTrace = true,
                RecordBoundaryStates = recordBoundaries
            }, OfficialStrategyPolicies.Create(policyId, _catalog));

        private static void AssertSingleFieldDiffDetected(
            OfficialSimResult runA,
            OfficialSimResult runB,
            Action<OfficialSimResult> mutateB,
            string expectedDiffPrefix,
            bool requireBoundaries = true)
        {
            var copy = CloneSimResult(runB);
            mutateB(copy);
            var cmp = OfficialStateComparer.CompareSimResults(runA, copy, requireBoundaryStates: requireBoundaries);
            Assert.That(cmp.IsEquivalent, Is.False, $"Mutation for '{expectedDiffPrefix}' must not PASS");
            Assert.That(cmp.Differences.Any(d => d.Contains(expectedDiffPrefix)), Is.True,
                $"Expected diff containing '{expectedDiffPrefix}', actual=[{string.Join("; ", cmp.Differences)}]");
        }

        private static void AssertSingleBattleFieldDiffDetected(
            OfficialSimResult runA,
            OfficialSimResult runB,
            Action<OfficialSimBattleRecord> mutateBattle0,
            string expectedDiffPrefix)
        {
            var copy = CloneSimResult(runB);
            copy.Battles[0] = CloneBattleRecord(runB.Battles[0]);
            mutateBattle0(copy.Battles[0]);
            var cmp = OfficialStateComparer.CompareSimResults(runA, copy, requireBoundaryStates: false);
            Assert.That(cmp.IsEquivalent, Is.False, $"Battle mutation for '{expectedDiffPrefix}' must not PASS");
            Assert.That(cmp.Differences.Any(d => d.Contains(expectedDiffPrefix)), Is.True,
                $"Expected diff containing '{expectedDiffPrefix}', actual=[{string.Join("; ", cmp.Differences)}]");
        }

        private static OfficialSimResult CloneSimResult(OfficialSimResult src)
        {
            var copy = new OfficialSimResult
            {
                ClassId = src.ClassId,
                Seed = src.Seed,
                PolicySeed = src.PolicySeed,
                PolicyId = src.PolicyId,
                PolicyVersion = src.PolicyVersion,
                ContentFingerprint = src.ContentFingerprint,
                Scope = src.Scope,
                MaxFloor = src.MaxFloor,
                IsStandaloneBattle = src.IsStandaloneBattle,
                Outcome = src.Outcome,
                Classification = src.Classification,
                EndReason = src.EndReason,
                ErrorCode = src.ErrorCode,
                ErrorDetail = src.ErrorDetail,
                FloorReached = src.FloorReached,
                NodesCompleted = src.NodesCompleted,
                FinalNodeId = src.FinalNodeId,
                FinalHp = src.FinalHp,
                FinalMaxHp = src.FinalMaxHp,
                FinalGold = src.FinalGold,
                CommandsExecuted = src.CommandsExecuted,
                IllegalCommandAttempts = src.IllegalCommandAttempts,
                FinalStateHash = src.FinalStateHash,
                FinalRunSnapshot = src.FinalRunSnapshot,
                FinalBattleSnapshot = src.FinalBattleSnapshot,
                BoundaryStatesRecorded = src.BoundaryStatesRecorded,
                AppliedSettings = src.AppliedSettings,
                Termination = src.Termination
            };
            copy.FinalDeckCardIds.AddRange(src.FinalDeckCardIds);
            copy.FinalRelicIds.AddRange(src.FinalRelicIds);
            copy.VisitedNodeIds.AddRange(src.VisitedNodeIds);
            copy.ClearedFloors.AddRange(src.ClearedFloors);
            copy.Battles.AddRange(src.Battles);
            copy.CommandTrace.AddRange(src.CommandTrace);
            copy.ExecutedCommands.AddRange(src.ExecutedCommands);
            copy.BoundaryStates.AddRange(src.BoundaryStates);
            copy.CommandExecutions.AddRange(src.CommandExecutions);
            return copy;
        }

        private static OfficialSimBattleRecord CloneBattleRecord(OfficialSimBattleRecord src)
        {
            var copy = new OfficialSimBattleRecord
            {
                EncounterId = src.EncounterId,
                Floor = src.Floor,
                Node = src.Node,
                Kind = src.Kind,
                CoreOutcome = src.CoreOutcome,
                SimOutcome = src.SimOutcome,
                Classification = src.Classification,
                Turns = src.Turns,
                HpStart = src.HpStart,
                HpEnd = src.HpEnd,
                TrapsInstalled = src.TrapsInstalled,
                TrapsFired = src.TrapsFired,
                AutoAttackSteps = src.AutoAttackSteps,
                LastAutoAttackStop = src.LastAutoAttackStop,
                CommandsExecuted = src.CommandsExecuted,
                EventCount = src.EventCount,
                EventLog = src.EventLog,
                BattleRngConsumed = src.BattleRngConsumed,
                InitialBattleSnapshot = src.InitialBattleSnapshot,
                FinalStateHash = src.FinalStateHash,
                FinalBattleSnapshot = src.FinalBattleSnapshot,
                EndReason = src.EndReason,
                Termination = src.Termination
            };
            copy.AutoAttackTrace.AddRange(src.AutoAttackTrace);
            return copy;
        }

        private static OfficialBoundaryStateRecord WithExecutionOutcome(OfficialBoundaryStateRecord r, OfficialSimOutcome? outcome) =>
            new OfficialBoundaryStateRecord(
                sequence: r.Sequence,
                commandIndex: r.CommandIndex,
                command: r.Command,
                phase: r.Phase,
                nodeId: r.NodeId,
                encounterId: r.EncounterId,
                battleIndex: r.BattleIndex,
                boundaryKind: r.BoundaryKind,
                runSnapshot: r.RunSnapshot,
                battleSnapshot: r.BattleSnapshot,
                executionOutcome: outcome);
    }
}
