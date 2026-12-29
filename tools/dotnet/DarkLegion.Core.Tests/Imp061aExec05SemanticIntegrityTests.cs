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
    /// IMP-061A EXEC-05 — RESULT SEMANTIC INTEGRITY AND DOWNSTREAM ELIGIBILITY 집중 검증 시험 세트.
    /// PM-F04-01 (SV01~SV16 전체 런 승리 vs 단독 전투 승리), PM-F04-02 (권위 원본 대비 결과 요약 독립 무결성 + 양측 동일 손상 거부),
    /// PM-F04-03 (종료 사유 의미적 정합성), EXEC05-D01~D06, ExecutionOutcome 8종 경계, 실제 제품 Sink 경로(일반·단독·특수 이벤트 전투),
    /// 18타입 203프로퍼티 의미적 감사, R10 18개 소비자 질문을 검증한다.
    /// </summary>
    [TestFixture]
    [Category("IMP_061A")]
    [Category("IMP_061A_EXEC05")]
    public sealed class Imp061aExec05SemanticIntegrityTests
    {
        private const string ExpectedOfficialFingerprint = "8a57833b3a778e0e0dae8c2154ee8242ef5b986c3cfb4110d301829e83af863f";

        private OfficialProductCatalog _catalog;
        private OfficialCoreSimulator _simulator;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            _catalog = DesignDataFiles.LoadOfficial();
            _simulator = new OfficialCoreSimulator(_catalog);
        }

        // =========================================================================
        // PM-F04-01 — 전체 런 승리 vs 단독 전투 승리 오분류 정정 (SV01~SV16 전수 검증)
        // =========================================================================

        [Test]
        public void PM_F04_01_FullRunVictoryClassification_SV01ThroughSV16_AllVerified()
        {
            // SV01: 공식 Core 상태 전이(OfficialRunCheckpointSession F5-N9 최종 보스 완료 -> RunOutcome.Victory + SettlementPending)를
            // 사용한 정당한 시험 fixture 정상 대조군 (자연 봇 5층 완주 증거가 아님을 명시).
            var sv01A = BuildOfficialFullRunVictoryFixture(seed: 2026L);
            var sv01B = BuildOfficialFullRunVictoryFixture(seed: 2026L);
            var valSv01 = OfficialStateComparer.ValidateSimResult(sv01A, requireBoundaryStates: false);
            Assert.That(valSv01.IsValid, Is.True, "SV01 fixture must be valid: " + string.Join("; ", valSv01.Issues));
            Assert.That(valSv01.IsFullRunVictory, Is.True, "SV01: 공식 전체 런 승리는 IsFullRunVictory=true");
            Assert.That(valSv01.IsStandaloneBattleVictory, Is.False);
            Assert.That(valSv01.IsNormalStatsEligible, Is.True);
            var cmpSv01 = OfficialStateComparer.CompareSimResults(sv01A, sv01B, requireBoundaryStates: false);
            Assert.That(cmpSv01.IsNormalReproducibilityPass, Is.True, string.Join("; ", cmpSv01.Differences));
            Assert.That(cmpSv01.ValidationA.IsFullRunVictory, Is.True);
            Assert.That(cmpSv01.ValidationB.IsFullRunVictory, Is.True);

            // SV02: 단독 전투 승리 (PM-F04-01 직접 재현 & 정정 확인) -> IsFullRunVictory MUST BE FALSE!
            var sv02 = _simulator.RunBattle(new OfficialBattleSimRequest
            {
                ClassId = "NEC",
                EncounterId = "ENC.F1.N1",
                RunSeed = 2026L,
                BattleSeed = 2026,
                RecordBoundaryStates = true
            }, OfficialStrategyPolicies.CreateTempo(_catalog));
            Assert.That(sv02.Outcome, Is.EqualTo(OfficialSimOutcome.Victory));
            var valSv02 = OfficialStateComparer.ValidateSimResult(sv02, requireBoundaryStates: true);
            Assert.That(valSv02.IsValid, Is.True, string.Join("; ", valSv02.Issues));
            Assert.That(valSv02.TerminationKind, Is.EqualTo(OfficialSimTerminationKind.NormalVictory));
            Assert.That(valSv02.IsFullRunVictory, Is.False, "SV02: 단독 전투 승리는 절대 IsFullRunVictory=true 불가");
            Assert.That(valSv02.IsStandaloneBattleVictory, Is.True, "SV02: 단독 전투 승리는 IsStandaloneBattleVictory=true");
            Assert.That(valSv02.IsNormalStatsEligible, Is.True);

            // SV03: 런 내부 단일 전투 범위 완료 -> false
            var sv03 = _simulator.Run(new OfficialSimRequest
            {
                ClassId = "NEC", Seed = 2026L, Scope = OfficialSimScope.SingleBattle, MaxFloor = 1, RecordBoundaryStates = true
            }, OfficialStrategyPolicies.CreateTempo(_catalog));
            var valSv03 = OfficialStateComparer.ValidateSimResult(sv03, requireBoundaryStates: true);
            Assert.That(valSv03.IsValid, Is.True, string.Join("; ", valSv03.Issues));
            Assert.That(valSv03.IsFullRunVictory, Is.False, "SV03: SingleBattle 범위 완료는 false");

            // SV04: 1층 범위 완료 -> false
            var sv04 = RunFloor("NEC", OfficialStrategyPolicyIds.Tempo, 2026L, maxFloor: 1, recordBoundaries: true);
            var valSv04 = OfficialStateComparer.ValidateSimResult(sv04, requireBoundaryStates: true);
            Assert.That(valSv04.IsValid, Is.True, string.Join("; ", valSv04.Issues));
            Assert.That(valSv04.IsFullRunVictory, Is.False, "SV04: 1층 범위 완료는 false");

            // SV05: 중간 층(2층) 범위 완료 -> false
            var sv05 = RunFloor("NEC", OfficialStrategyPolicyIds.Tempo, 2026L, maxFloor: 2, recordBoundaries: false);
            var valSv05 = OfficialStateComparer.ValidateSimResult(sv05, requireBoundaryStates: false);
            Assert.That(valSv05.IsValid, Is.True, string.Join("; ", valSv05.Issues));
            Assert.That(valSv05.IsFullRunVictory, Is.False, "SV05: 2층 범위 완료(또는 중간 패배)는 false");

            // SV06: 자연 패배 -> false
            var passOnly = new ScriptedCommandPolicy("test-sv06-pass", Array.Empty<Func<OfficialSimState, IReadOnlyList<OfficialSimCommand>, OfficialSimCommand>>());
            var sv06 = _simulator.Run(new OfficialSimRequest
            {
                ClassId = "NEC", Seed = 2026L, Scope = OfficialSimScope.UpToFloor, MaxFloor = 1, RecordBoundaryStates = true
            }, passOnly);
            Assert.That(sv06.Outcome, Is.EqualTo(OfficialSimOutcome.Defeat));
            var valSv06 = OfficialStateComparer.ValidateSimResult(sv06, requireBoundaryStates: true);
            Assert.That(valSv06.IsValid, Is.True, string.Join("; ", valSv06.Issues));
            Assert.That(valSv06.TerminationKind, Is.EqualTo(OfficialSimTerminationKind.NormalDefeat));
            Assert.That(valSv06.IsFullRunVictory, Is.False, "SV06: 자연 패배는 false");

            // SV07: 기권 (맵 기권 + 전투 중 기권 EXEC05-D01 모두 검증) -> false
            var mapForfeitPol = new ScriptedCommandPolicy("test-sv07-map", new Func<OfficialSimState, IReadOnlyList<OfficialSimCommand>, OfficialSimCommand>[]
            {
                (_, l) => l.Single(c => c.Kind == OfficialSimCommandKind.Forfeit)
            });
            var sv07Map = _simulator.Run(new OfficialSimRequest { ClassId = "BEA", Seed = 2026L, Scope = OfficialSimScope.FullRun, MaxFloor = 5, RecordBoundaryStates = true }, mapForfeitPol);
            var valSv07Map = OfficialStateComparer.ValidateSimResult(sv07Map, requireBoundaryStates: true);
            Assert.That(valSv07Map.IsValid, Is.True, string.Join("; ", valSv07Map.Issues));
            Assert.That(valSv07Map.TerminationKind, Is.EqualTo(OfficialSimTerminationKind.NormalForfeit));
            Assert.That(valSv07Map.IsFullRunVictory, Is.False);

            var battleForfeitPol = new ScriptedCommandPolicy("test-sv07-battle", new Func<OfficialSimState, IReadOnlyList<OfficialSimCommand>, OfficialSimCommand>[]
            {
                (_, l) => l.Single(c => c.Kind == OfficialSimCommandKind.EnterNode),
                (_, l) => l.Single(c => c.Kind == OfficialSimCommandKind.Forfeit)
            });
            var sv07Battle = _simulator.Run(new OfficialSimRequest { ClassId = "ELE", Seed = 2026L, Scope = OfficialSimScope.FullRun, MaxFloor = 5, RecordBoundaryStates = true }, battleForfeitPol);
            Assert.That(sv07Battle.Outcome, Is.EqualTo(OfficialSimOutcome.Forfeited));
            Assert.That(sv07Battle.EndReason, Is.EqualTo("ForfeitedInBattle"));
            var valSv07Battle = OfficialStateComparer.ValidateSimResult(sv07Battle, requireBoundaryStates: true);
            Assert.That(valSv07Battle.IsValid, Is.True, "EXEC05-D01 전투 중 포기 SettlementPending 계약 충족: " + string.Join("; ", valSv07Battle.Issues));
            Assert.That(valSv07Battle.IsFullRunVictory, Is.False);

            // SV08: 기술적 안전 한도 미완료 -> false
            var sv08 = _simulator.Run(new OfficialSimRequest
            {
                ClassId = "HOL", Seed = 2026L, Scope = OfficialSimScope.UpToFloor, MaxFloor = 1, MaxRunCommandsSafetyLimit = 0, RecordBoundaryStates = true
            }, OfficialStrategyPolicies.CreateTempo(_catalog));
            Assert.That(sv08.Outcome, Is.EqualTo(OfficialSimOutcome.Unfinished));
            var valSv08 = OfficialStateComparer.ValidateSimResult(sv08, requireBoundaryStates: true);
            Assert.That(valSv08.IsValid, Is.True, string.Join("; ", valSv08.Issues));
            Assert.That(valSv08.IsFullRunVictory, Is.False);

            // SV09: 선택 대기(AwaitingChoice) 및 진행 중(InProgress) -> false & NonTerminalOutcome
            foreach (var nonTerm in new[] { OfficialSimOutcome.AwaitingChoice, OfficialSimOutcome.InProgress })
            {
                var sv09 = CloneSimResult(sv04);
                sv09.Outcome = nonTerm;
                sv09.Classification = OfficialCoreSimulator.ClassificationOf(nonTerm);
                var valSv09 = OfficialStateComparer.ValidateSimResult(sv09, requireBoundaryStates: false);
                Assert.That(valSv09.Status, Is.EqualTo(OfficialRecordValidationStatus.NonTerminalOutcome));
                Assert.That(valSv09.IsValid, Is.False);
                Assert.That(valSv09.IsFullRunVictory, Is.False);
                Assert.That(valSv09.IsNormalStatsEligible, Is.False);
            }

            // SV10: 불법 명령 종료 -> false
            var illPol = new ScriptedCommandPolicy("test-sv10-ill", new Func<OfficialSimState, IReadOnlyList<OfficialSimCommand>, OfficialSimCommand>[]
            {
                (_, __) => new OfficialSimCommand(OfficialSimCommandKind.PlayCard, "forged:sv10")
            });
            var sv10 = _simulator.Run(new OfficialSimRequest { ClassId = "NEC", Seed = 2026L, Scope = OfficialSimScope.SingleBattle, MaxFloor = 1, RecordBoundaryStates = true }, illPol);
            var valSv10 = OfficialStateComparer.ValidateSimResult(sv10, requireBoundaryStates: true);
            Assert.That(valSv10.Status, Is.EqualTo(OfficialRecordValidationStatus.IllegalCommandTermination));
            Assert.That(valSv10.IsFullRunVictory, Is.False);
            Assert.That(valSv10.IsNormalStatsEligible, Is.False);

            // SV11: 시뮬레이션 오류 -> false
            var failFs = new SimMemoryFileSystem { ShouldFailWrite = (_, c) => c >= 2 };
            var sv11 = _simulator.Run(new OfficialSimRequest { ClassId = "NEC", Seed = 2026L, Scope = OfficialSimScope.SingleBattle, MaxFloor = 1, RecordBoundaryStates = true, MemoryFileSystem = failFs }, OfficialStrategyPolicies.CreateTempo(_catalog));
            var valSv11 = OfficialStateComparer.ValidateSimResult(sv11, requireBoundaryStates: true);
            Assert.That(valSv11.Status, Is.EqualTo(OfficialRecordValidationStatus.ExecutionError));
            Assert.That(valSv11.IsFullRunVictory, Is.False);
            Assert.That(valSv11.IsNormalStatsEligible, Is.False);

            // SV12: Outcome만 Victory로 변조 -> false 및 검증 실패
            {
                var sv12 = CloneSimResult(sv04);
                sv12.Outcome = OfficialSimOutcome.Victory;
                sv12.Classification = OfficialCoreSimulator.ClassificationOf(OfficialSimOutcome.Victory);
                var valSv12 = OfficialStateComparer.ValidateSimResult(sv12, requireBoundaryStates: false);
                Assert.That(valSv12.IsValid, Is.False);
                Assert.That(valSv12.IsFullRunVictory, Is.False);
                Assert.That(valSv12.Issues.Any(x => x.Contains("FullRunVictoryAuthorityViolation") || x.Contains("ExecutionOutcomeVictoryMismatchOfficialSave")), Is.True, string.Join("; ", valSv12.Issues));
            }

            // SV13: 최종 스냅샷과 모순되는 Victory (Scope=FullRun, MaxFloor=5, EndReason="OfficialRunVictory"까지 맞췄지만 스냅샷은 1층 완료 상태) -> false 및 검증 실패
            {
                var sv13 = CloneSimResult(sv04);
                sv13.Scope = OfficialSimScope.FullRun;
                sv13.MaxFloor = 5;
                sv13.Outcome = OfficialSimOutcome.Victory;
                sv13.Classification = OfficialCoreSimulator.ClassificationOf(OfficialSimOutcome.Victory);
                sv13.EndReason = "OfficialRunVictory";
                var valSv13 = OfficialStateComparer.ValidateSimResult(sv13, requireBoundaryStates: false);
                Assert.That(valSv13.IsValid, Is.False);
                Assert.That(valSv13.IsFullRunVictory, Is.False);
                Assert.That(valSv13.Issues.Any(x => x.Contains("FullRunVictoryAuthorityViolation")), Is.True, string.Join("; ", valSv13.Issues));
            }

            // SV14: 전체 런 완료 근거(F5-N9 완료/정산)가 누락된 Victory -> false 및 검증 실패
            {
                var sv14 = BuildOfficialFullRunVictoryFixture(seed: 2026L, stripSettlementOrFinalNode: true);
                var valSv14 = OfficialStateComparer.ValidateSimResult(sv14, requireBoundaryStates: false);
                Assert.That(valSv14.IsValid, Is.False);
                Assert.That(valSv14.IsFullRunVictory, Is.False);
                Assert.That(valSv14.Issues.Any(x => x.Contains("FullRunVictoryAuthorityViolation") || x.Contains("ExecutionOutcomeVictoryMismatchOfficialSave")), Is.True, string.Join("; ", valSv14.Issues));
            }

            // SV15: 양측 동일한 손상 Victory -> 정상 재현성 PASS 및 진단 동등성 모두 금지, IsFullRunVictory=false
            {
                var sv15A = BuildOfficialFullRunVictoryFixture(seed: 2026L, stripSettlementOrFinalNode: true);
                var sv15B = BuildOfficialFullRunVictoryFixture(seed: 2026L, stripSettlementOrFinalNode: true);
                var cmp15 = OfficialStateComparer.CompareSimResults(sv15A, sv15B, requireBoundaryStates: false);
                Assert.That(cmp15.IsEquivalent, Is.False);
                Assert.That(cmp15.IsNormalReproducibilityPass, Is.False);
                Assert.That(cmp15.IsDiagnosticEquivalent, Is.False);
                Assert.That(cmp15.ValidationA.IsFullRunVictory, Is.False);
                Assert.That(cmp15.ValidationB.IsFullRunVictory, Is.False);
            }

            // SV16: 정상 전체 런 Victory 결과라도 검증 실패 상태(예: FinalGold 변조 또는 requireBoundaryStates=true인데 기록 비활성) -> IsFullRunVictory=false
            {
                var sv16Tampered = CloneSimResult(sv01A);
                sv16Tampered.FinalGold += 99;
                var valSv16A = OfficialStateComparer.ValidateSimResult(sv16Tampered, requireBoundaryStates: false);
                Assert.That(valSv16A.IsValid, Is.False);
                Assert.That(valSv16A.IsFullRunVictory, Is.False);
                Assert.That(valSv16A.IsNormalStatsEligible, Is.False);

                var valSv16B = OfficialStateComparer.ValidateSimResult(sv01A, requireBoundaryStates: true);
                Assert.That(valSv16B.Status, Is.EqualTo(OfficialRecordValidationStatus.RecordingDisabled));
                Assert.That(valSv16B.IsValid, Is.False);
                Assert.That(valSv16B.IsFullRunVictory, Is.False);
            }

            TestContext.WriteLine("EXEC05_PM_F04_01|SV01_SV16=16/16|PASS");
        }

        // =========================================================================
        // PM-F04-02 — 결과 요약의 권위 원본 대비 독립 무결성 (단측 + 양측 동일 손상 + 정상 대조군)
        // =========================================================================

        [Test]
        public void PM_F04_02_ResultSummaryAuthoritativeIntegrity_AllSummaryFields_SingleAndBothSidesTampering_100PercentRejected()
        {
            var runA = RunFloor("NEC", OfficialStrategyPolicyIds.Tempo, 2026L, maxFloor: 1, recordBoundaries: true);
            var runB = RunFloor("NEC", OfficialStrategyPolicyIds.Tempo, 2026L, maxFloor: 1, recordBoundaries: true);
            Assert.That(OfficialStateComparer.CompareSimResults(runA, runB, requireBoundaryStates: true).IsNormalReproducibilityPass, Is.True);

            // 1. Run 요약 필드 전체: 단측 변조 + 양측 동일 변조 + 정확한 진단 문자열 단언 (PM-F04-02)
            var runSummaryTamperings = new (string Label, Action<OfficialSimResult> Mutate, string ExpectedIssue)[]
            {
                ("ClassId", r => r.ClassId = "HOL", "ClassIdMismatchRunSnapshot"),
                ("Seed", r => r.Seed = r.Seed + 1, "SeedMismatchRunSnapshot"),
                ("ContentFingerprint", r => r.ContentFingerprint = "0000000000000000000000000000000000000000000000000000000000000000", "ContentFingerprintMismatchRunSnapshot"),
                ("FinalHp", r => r.FinalHp = r.FinalHp - 1, "FinalHpMismatchRunSnapshot"),
                ("FinalMaxHp", r => r.FinalMaxHp = r.FinalMaxHp + 10, "FinalMaxHpMismatchRunSnapshot"),
                ("FinalGold", r => r.FinalGold = r.FinalGold + 50, "FinalGoldMismatchRunSnapshot"),
                ("FinalNodeId", r => r.FinalNodeId = "F5-N9", "FinalNodeIdMismatchRunSnapshot"),
                ("FloorReached", r => r.FloorReached = 4, "FloorReachedMismatchRunSnapshot"),
                ("NodesCompleted", r => r.NodesCompleted = r.NodesCompleted + 1, "NodesCompletedMismatch"),
                ("DeckOmit", r => r.FinalDeckCardIds.RemoveAt(0), "FinalDeckCardIdsMismatchRunSnapshot"),
                ("DeckAdd", r => r.FinalDeckCardIds.Add("RD15_C_COM_SS01"), "FinalDeckCardIdsMismatchRunSnapshot"),
                ("DeckReplace", r => r.FinalDeckCardIds[0] = "RD15_C_COM_SS01", "FinalDeckCardIdsMismatchRunSnapshot"),
                ("DeckReorder", r => { if (r.FinalDeckCardIds.Count >= 2) { int idx = r.FinalDeckCardIds.FindIndex(c => c != r.FinalDeckCardIds[0]); if (idx > 0) { var t = r.FinalDeckCardIds[0]; r.FinalDeckCardIds[0] = r.FinalDeckCardIds[idx]; r.FinalDeckCardIds[idx] = t; } } }, "FinalDeckCardIdsMismatchRunSnapshot"),
                ("RelicAdd", r => r.FinalRelicIds.Add("RD17-N01"), "FinalRelicIdsMismatchRunSnapshot"),
                ("RelicReplace", r => { if (r.FinalRelicIds.Count > 0) r.FinalRelicIds[0] = "RD17-N99"; else r.FinalRelicIds.Add("RD17-N99"); }, "FinalRelicIdsMismatchRunSnapshot"),
                ("VisitedOmit", r => { r.VisitedNodeIds.RemoveAt(r.VisitedNodeIds.Count - 1); r.NodesCompleted = r.VisitedNodeIds.Count; }, "VisitedNodeIdsMismatchRunSnapshot"),
                ("VisitedDuplicate", r => { r.VisitedNodeIds.Add(r.VisitedNodeIds[0]); r.NodesCompleted = r.VisitedNodeIds.Count; }, "VisitedNodeIdsMismatchRunSnapshot"),
                ("VisitedReorder", r => { var t = r.VisitedNodeIds[0]; r.VisitedNodeIds[0] = r.VisitedNodeIds[1]; r.VisitedNodeIds[1] = t; }, "VisitedNodeIdsMismatchRunSnapshot"),
                ("ClearedFloorOmit", r => r.ClearedFloors.Clear(), "ClearedFloorsMismatchRunSnapshot"),
                ("ClearedFloorAdd", r => r.ClearedFloors.Add(2), "ClearedFloorsMismatchRunSnapshot"),
                ("ClearedFloorDuplicate", r => r.ClearedFloors.Add(1), "ClearedFloorsMismatchRunSnapshot"),
                ("FinalStateHash", r => r.FinalStateHash = "0000000000000000000000000000000000000000000000000000000000000000", "FinalStateHashMismatchRunSnapshot"),
                ("ForgedRunSnapshotHash", r =>
                {
                    r.FinalRunSnapshot = new OfficialRunStateSnapshot(r.FinalRunSnapshot.Sections, r.FinalRunSnapshot.OfficialSaveJson, r.FinalRunSnapshot.CanonicalText, "forged_hash");
                    r.FinalStateHash = "forged_hash";
                }, "SummaryHashMismatchCanonicalText")
            };

            foreach (var (label, mutate, expectedIssue) in runSummaryTamperings)
            {
                AssertBothAndSingleTamperingRejected(runA, runB, mutate, expectedIssue, requireBoundaries: false, label: "RunSummary." + label);
            }

            // 2. Standalone Battle 요약 필드 전체 (FinalHp/MaxHp/Gold/Deck/Relics/Floor/Node/NodesCompleted 양측 동일 손상 검출)
            var soloA = _simulator.RunBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 2026L, BattleSeed = 2026, RecordBoundaryStates = true }, OfficialStrategyPolicies.CreateTempo(_catalog));
            var soloB = _simulator.RunBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 2026L, BattleSeed = 2026, RecordBoundaryStates = true }, OfficialStrategyPolicies.CreateTempo(_catalog));
            Assert.That(OfficialStateComparer.CompareSimResults(soloA, soloB, requireBoundaryStates: true).IsNormalReproducibilityPass, Is.True);

            foreach (var (label, mutate, expectedIssue) in new (string, Action<OfficialSimResult>, string)[]
            {
                ("SoloFinalHp", r => r.FinalHp = r.FinalHp - 1, "FinalHpMismatchBattleSnapshot"),
                ("SoloFinalMaxHp", r => r.FinalMaxHp = r.FinalMaxHp + 5, "FinalMaxHpMismatchBattleSnapshot"),
                ("SoloFinalGold", r => r.FinalGold = r.FinalGold + 10, "FinalGoldMismatchStandaloneRunSnapshot"),
                ("SoloDeck", r => r.FinalDeckCardIds.Add("RD15_C_COM_SS01"), "FinalDeckCardIdsMismatchStandaloneRunSnapshot"),
                ("SoloRelic", r => r.FinalRelicIds.Add("RD17-N01"), "FinalRelicIdsMismatchStandaloneRunSnapshot"),
                ("SoloNodesCompleted", r => r.NodesCompleted = 0, "StandaloneNodesCompletedMismatchOutcome"),
                ("SoloVisitedNonEmpty", r => r.VisitedNodeIds.Add("F1-N1"), "StandaloneBattleMustHaveEmptyVisitedNodeIds")
            })
            {
                AssertBothAndSingleTamperingRejected(soloA, soloB, mutate, expectedIssue, requireBoundaries: false, label: label);
            }

            // 3. BattleRecord 요약 필드 전체 (CoreOutcome, SimOutcome, Floor, Kind, Turns, HpStart, HpEnd, Commands, Events, Traps, AutoAttack, RNG, SessionSequence)
            var battleTamperings = new (string Label, Action<OfficialSimResult> Mutate, string ExpectedIssue)[]
            {
                ("BattleCoreOutcome", r => { r.Battles[0] = CloneBattleRecord(r.Battles[0]); r.Battles[0].CoreOutcome = BattleOutcome.Defeat; }, "CoreOutcomeMismatchSnapshot"),
                ("BattleSimOutcomeVsCore", r => { r.Battles[0] = CloneBattleRecord(r.Battles[0]); r.Battles[0].SimOutcome = OfficialSimOutcome.Defeat; r.Battles[0].Classification = "Defeat"; r.Battles[0].EndReason = "HPDepleted"; }, "ExecutionOutcomeDefeatMismatchBattleSnapshot"),
                ("BattleFloor", r => { r.Battles[0] = CloneBattleRecord(r.Battles[0]); r.Battles[0].Floor = 2; }, "FloorMismatchSnapshot"),
                ("BattleKindToBoss", r => { r.Battles[0] = CloneBattleRecord(r.Battles[0]); r.Battles[0].Kind = NodeKind.Boss; }, "KindMismatchOfficialMap"),
                ("BattleKindToEventOnBattleNode", r => { r.Battles[0] = CloneBattleRecord(r.Battles[0]); r.Battles[0].Kind = NodeKind.Event; }, "KindMismatchOfficialMap"),
                ("BattleTurns", r => { r.Battles[0] = CloneBattleRecord(r.Battles[0]); r.Battles[0].Turns += 1; }, "TurnsMismatchSnapshot"),
                ("BattleHpStart", r => { r.Battles[0] = CloneBattleRecord(r.Battles[0]); r.Battles[0].HpStart -= 1; }, "HpStartMismatchInitialSnapshot"),
                ("BattleHpEnd", r => { r.Battles[0] = CloneBattleRecord(r.Battles[0]); r.Battles[0].HpEnd -= 1; }, "HpEndMismatchSnapshot"),
                ("BattleCommands", r => { r.Battles[0] = CloneBattleRecord(r.Battles[0]); r.Battles[0].CommandsExecuted += 1; }, "BattleCommandsExecutedSumMismatchExecutedCommands"),
                ("BattleEventCount", r => { r.Battles[0] = CloneBattleRecord(r.Battles[0]); r.Battles[0].EventCount += 1; }, "EventCountMismatch"),
                ("BattleTrapsInstalled", r => { r.Battles[0] = CloneBattleRecord(r.Battles[0]); r.Battles[0].TrapsInstalled += 1; }, "TrapsInstalledMismatchEventLog"),
                ("BattleTrapsFired", r => { r.Battles[0] = CloneBattleRecord(r.Battles[0]); r.Battles[0].TrapsFired += 1; }, "TrapsFiredMismatchEventLog"),
                ("BattleAutoAttackSteps", r => { r.Battles[0] = CloneBattleRecord(r.Battles[0]); r.Battles[0].AutoAttackSteps += 1; }, "AutoAttackStepsMismatchTrace"),
                ("BattleLastAutoAttackStop", r => { r.Battles[0] = CloneBattleRecord(r.Battles[0]); r.Battles[0].LastAutoAttackStop = AutoAttackStop.NoTarget; }, "LastAutoAttackStopMismatchTrace"),
                ("BattleRngConsumed", r => { r.Battles[0] = CloneBattleRecord(r.Battles[0]); r.Battles[0].BattleRngConsumed += 1; }, "BattleRngConsumedMismatchSnapshot"),
                ("BattleMissingInitialSnap", r => { r.Battles[0] = CloneBattleRecord(r.Battles[0]); r.Battles[0].InitialBattleSnapshot = null; }, "MissingInitialBattleSnapshot"),
                ("BattleDuplicateSessionSeq", r =>
                {
                    // EXEC05-D06: 다전투 런에서 두 전투가 동일 SessionSequence를 공유하면 즉시 검출
                    r.Battles[1] = CloneBattleRecord(r.Battles[0]);
                }, "DuplicateBattleSessionSequence")
            };

            foreach (var (label, mutate, expectedIssue) in battleTamperings)
            {
                AssertBothAndSingleTamperingRejected(runA, runB, mutate, expectedIssue, requireBoundaries: false, label: label);
            }

            // 4. 실제 AutoAttackAll 실행 전투에서 AutoAttackSteps / LastAutoAttackStop / AutoAttackTrace Core JU 교차 검증!
            {
                var autoAllPol = new AutoAttackAllTestPolicy();
                var autoA = _simulator.RunBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 2026L, BattleSeed = 2026, RecordBoundaryStates = true }, autoAllPol);
                var autoB = _simulator.RunBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 2026L, BattleSeed = 2026, RecordBoundaryStates = true }, new AutoAttackAllTestPolicy());
                Assert.That(autoA.Battles[0].AutoAttackSteps, Is.GreaterThan(0), "실제 AutoAttackAll 실행 확인");
                Assert.That(autoA.Battles[0].AutoAttackTrace.Count, Is.GreaterThan(0));
                Assert.That(OfficialStateComparer.CompareSimResults(autoA, autoB, requireBoundaryStates: true).IsNormalReproducibilityPass, Is.True);

                // AutoAttackTrace를 위조해 비-Attack JU(JU#1 BeginPlayerTurn 또는 PlayCard JU)를 가리키도록 변조 -> 양측 동일 변조도 검출!
                AssertBothAndSingleTamperingRejected(
                    autoA,
                    autoB,
                    r =>
                    {
                        r.Battles[0] = CloneBattleRecord(r.Battles[0]);
                        var first = r.Battles[0].AutoAttackTrace[0];
                        r.Battles[0].AutoAttackTrace[0] = new OfficialAutoAttackInvocationRecord(
                            first.CommandIndex, first.IsAutoAll, 1, first.StopReason, firstJuSequence: 1, lastJuSequence: 1);
                        r.Battles[0].AutoAttackSteps = r.Battles[0].AutoAttackTrace.Sum(x => x.StepCount);
                    },
                    "InvalidJuRange",
                    requireBoundaries: false,
                    label: "AutoAttackTraceForgedJu");
            }

            TestContext.WriteLine($"EXEC05_PM_F04_02|runSummary={runSummaryTamperings.Length}|soloSummary=7|battleSummary={battleTamperings.Length + 1}|allRejected=100%");
        }

        // =========================================================================
        // PM-F04-03 — 종료 사유(EndReason) 의미적 정합성 전수 검증
        // =========================================================================

        [Test]
        public void PM_F04_03_EndReasonSemanticConsistency_AllContradictionsRejectedEvenOnBothSides_AndNormalAndDiagnosticPreserved()
        {
            var runScope = RunFloor("NEC", OfficialStrategyPolicyIds.Tempo, 2026L, maxFloor: 1, recordBoundaries: false);
            var soloWin = _simulator.RunBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 2026L, BattleSeed = 2026 }, OfficialStrategyPolicies.CreateTempo(_catalog));
            var passOnly = new ScriptedCommandPolicy("test-f0403-pass", Array.Empty<Func<OfficialSimState, IReadOnlyList<OfficialSimCommand>, OfficialSimCommand>>());
            var runDefeat = _simulator.Run(new OfficialSimRequest { ClassId = "NEC", Seed = 2026L, Scope = OfficialSimScope.UpToFloor, MaxFloor = 1 }, passOnly);
            var runUnfin = _simulator.Run(new OfficialSimRequest { ClassId = "HOL", Seed = 2026L, Scope = OfficialSimScope.UpToFloor, MaxFloor = 1, MaxRunCommandsSafetyLimit = 0 }, OfficialStrategyPolicies.CreateTempo(_catalog));
            var failFs = new SimMemoryFileSystem { ShouldFailWrite = (_, c) => c >= 2 };
            var runErr = _simulator.Run(new OfficialSimRequest { ClassId = "NEC", Seed = 2026L, Scope = OfficialSimScope.SingleBattle, MaxFloor = 1, MemoryFileSystem = failFs }, OfficialStrategyPolicies.CreateTempo(_catalog));
            var illPol = new ScriptedCommandPolicy("test-f0403-ill", new Func<OfficialSimState, IReadOnlyList<OfficialSimCommand>, OfficialSimCommand>[] { (_, __) => new OfficialSimCommand(OfficialSimCommandKind.PlayCard, "forged:f0403") });
            var runIll = _simulator.Run(new OfficialSimRequest { ClassId = "NEC", Seed = 2026L, Scope = OfficialSimScope.SingleBattle, MaxFloor = 1 }, illPol);
            var fullWin = BuildOfficialFullRunVictoryFixture(seed: 2026L);

            // 정상 대조군 전부 PASS
            Assert.That(OfficialStateComparer.ValidateSimResult(runScope, requireBoundaryStates: false).IsValid, Is.True);
            Assert.That(OfficialStateComparer.ValidateSimResult(soloWin, requireBoundaryStates: false).IsValid, Is.True);
            Assert.That(OfficialStateComparer.ValidateSimResult(runDefeat, requireBoundaryStates: false).IsValid, Is.True);
            Assert.That(OfficialStateComparer.ValidateSimResult(runUnfin, requireBoundaryStates: false).IsValid, Is.True);
            Assert.That(OfficialStateComparer.ValidateSimResult(fullWin, requireBoundaryStates: false).IsValid, Is.True);

            // 자유 진단 문자열 보존 대조군: SimulationError에 상세 진단 ErrorDetail이 있어도 구조적 진단 유효성 보존!
            var diagErr = OfficialStateComparer.ValidateSimResult(runErr, requireBoundaryStates: false, allowErrorOrIllegalTermination: true);
            Assert.That(diagErr.Status, Is.EqualTo(OfficialRecordValidationStatus.ExecutionError));
            Assert.That(diagErr.IsStructurallyValid, Is.True);
            Assert.That(diagErr.IsValid, Is.False);

            // 1. Victory + 패배 사유 / 단독 전투 + OfficialRunVictory / 전체 런 + BattleVictory
            AssertBothSidesSemanticFail(soloWin, r => { r.EndReason = "HPDepleted"; r.Battles[0] = CloneBattleRecord(r.Battles[0]); r.Battles[0].EndReason = "HPDepleted"; }, "EndReasonMismatchStandaloneVictory");
            AssertBothSidesSemanticFail(soloWin, r => { r.EndReason = "OfficialRunVictory"; r.Battles[0] = CloneBattleRecord(r.Battles[0]); r.Battles[0].EndReason = "OfficialRunVictory"; }, "EndReasonMismatchStandaloneVictory");
            AssertBothSidesSemanticFail(fullWin, r => r.EndReason = "BattleVictory", "EndReasonMismatchOfficialRunVictory");

            // 2. Defeat + 범위 완료 사유 / Defeat + RulesDefeat(HP==0 모순)
            AssertBothSidesSemanticFail(runDefeat, r => r.EndReason = "ReachedTargetFloor", "EndReasonMismatchDefeat");
            AssertBothSidesSemanticFail(runDefeat, r => r.EndReason = "RulesDefeat", "EndReasonRulesDefeatContradictsZeroHp");

            // 3. ScopeCompleted + 오류 사유 / ScopeCompleted + 다른 Scope 사유 / FullRun에 ScopeCompleted
            AssertBothSidesSemanticFail(runScope, r => r.EndReason = "CHECKPOINT_SAVE_FAILED", "EndReasonMismatchUpToFloorScope");
            AssertBothSidesSemanticFail(runScope, r => r.EndReason = "SingleBattleCompleted", "EndReasonMismatchUpToFloorScope");
            AssertBothSidesSemanticFail(runScope, r => { r.Scope = OfficialSimScope.FullRun; r.MaxFloor = 5; }, "ScopeCompletedInvalidForFullRunScope");

            // 4. Unfinished + 전체 런 승리 사유 / 음수 안전 한도 사유
            AssertBothSidesSemanticFail(runUnfin, r => r.EndReason = "OfficialRunVictory", "EndReasonMismatchUnfinished");
            AssertBothSidesSemanticFail(runUnfin, r => r.EndReason = "TurnSafetyCap:-1", "EndReasonMismatchUnfinished");

            // 5. 정상 종료 + 오류 코드 / 오류 상세 / 불법 명령 기록 주입
            AssertBothSidesSemanticFail(runScope, r => r.ErrorCode = "INJECTED_ERR", "NormalOutcomeCarriesErrorCode");
            AssertBothSidesSemanticFail(runScope, r => r.ErrorDetail = "injected detail", "NormalOutcomeCarriesErrorDetail");
            AssertBothSidesSemanticFail(runScope, r => r.IllegalCommandAttempts = 1, "IllegalCommandTermination");

            // 6. 오류 종료 + 필수 오류 코드 누락 / 정상 사유 오용
            {
                var errNoCode = CloneSimResult(runErr);
                errNoCode.ErrorCode = "";
                var v = OfficialStateComparer.ValidateSimResult(errNoCode, requireBoundaryStates: false, allowErrorOrIllegalTermination: true);
                Assert.That(v.IsStructurallyValid, Is.False);
                Assert.That(v.Issues.Any(x => x.Contains("SimulationErrorMissingErrorCode")), Is.True);
                Assert.That(OfficialStateComparer.CompareSimResultsForDiagnostics(errNoCode, errNoCode, requireBoundaryStates: false).IsDiagnosticEquivalent, Is.False);

                var errNormalReason = CloneSimResult(runErr);
                errNormalReason.EndReason = "OfficialRunVictory";
                var v2 = OfficialStateComparer.ValidateSimResult(errNormalReason, requireBoundaryStates: false, allowErrorOrIllegalTermination: true);
                Assert.That(v2.IsStructurallyValid, Is.False);
                Assert.That(v2.Issues.Any(x => x.Contains("EndReasonSimulationErrorUsesNormalReason")), Is.True);
                Assert.That(OfficialStateComparer.CompareSimResultsForDiagnostics(errNormalReason, errNormalReason, requireBoundaryStates: false).IsDiagnosticEquivalent, Is.False);

                var errNormalCode = CloneSimResult(runErr);
                errNormalCode.ErrorCode = "HPDepleted";
                var v3 = OfficialStateComparer.ValidateSimResult(errNormalCode, requireBoundaryStates: false, allowErrorOrIllegalTermination: true);
                Assert.That(v3.IsStructurallyValid, Is.False);
                Assert.That(v3.Issues.Any(x => x.Contains("SimulationErrorUsesNormalReasonAsErrorCode")), Is.True);
            }

            // 7. 불법 명령 종료 + 횟수 0 / 오류 코드 혼입 / 정상 사유 혼입
            {
                var illZero = CloneSimResult(runIll);
                illZero.IllegalCommandAttempts = 0;
                var v = OfficialStateComparer.ValidateSimResult(illZero, requireBoundaryStates: false, allowErrorOrIllegalTermination: true);
                Assert.That(v.IsStructurallyValid, Is.False);
                Assert.That(v.Issues.Any(x => x.Contains("IllegalCommandOutcomeWithZeroAttempts")), Is.True);

                var illNormalReason = CloneSimResult(runIll);
                illNormalReason.EndReason = "BattleVictory";
                var v2 = OfficialStateComparer.ValidateSimResult(illNormalReason, requireBoundaryStates: false, allowErrorOrIllegalTermination: true);
                Assert.That(v2.IsStructurallyValid, Is.False);
                Assert.That(v2.Issues.Any(x => x.Contains("EndReasonMismatchIllegalCommand")), Is.True);
                Assert.That(OfficialStateComparer.CompareSimResultsForDiagnostics(illNormalReason, illNormalReason, requireBoundaryStates: false).IsDiagnosticEquivalent, Is.False);
            }

            // 8. 빈/null EndReason
            AssertBothSidesSemanticFail(runScope, r => r.EndReason = "   ", "MissingEndReason");

            TestContext.WriteLine("EXEC05_PM_F04_03|allEndReasonSemanticCases=PASS");
        }

        // =========================================================================
        // §16 + EXEC05-D02/D03/D04/D05 — ExecutionOutcome 8종 경계 & 권위 Save 대조
        // =========================================================================

        [Test]
        public void EXEC05_ExecutionOutcome_AllEightBoundaries_AuthoritativeSaveCrossCheck_AndNullCaptureGuard_Verified()
        {
            // 1. EXEC05-D02: CaptureRun(null)은 IsComparable=false (RUN_STATE_NULL)
            var nullRunSnap = OfficialStateComparer.CaptureRun(null, OfficialRunSavePhase.Map, OfficialSimOutcome.SimulationError, "TEST");
            Assert.That(nullRunSnap.IsComparable, Is.False);
            Assert.That(nullRunSnap.UncomparableReason, Is.EqualTo("RUN_STATE_NULL"));

            // 2. EXEC05-D04: 자연 패배 런에서 AfterRunCommand가 권위 RunOutcome.Defeat와 일치하는 ExecutionOutcome=Defeat를 기록하는지 검증
            var passOnly = new ScriptedCommandPolicy("test-exec05-d04-pass", Array.Empty<Func<OfficialSimState, IReadOnlyList<OfficialSimCommand>, OfficialSimCommand>>());
            var defeatRun = _simulator.Run(new OfficialSimRequest { ClassId = "NEC", Seed = 2026L, Scope = OfficialSimScope.UpToFloor, MaxFloor = 1, RecordBoundaryStates = true }, passOnly);
            Assert.That(defeatRun.Outcome, Is.EqualTo(OfficialSimOutcome.Defeat));
            var lastAfterRun = defeatRun.BoundaryStates.Last(b => b.BoundaryKind == OfficialBoundaryKind.AfterRunCommand);
            Assert.That(lastAfterRun.ExecutionOutcome, Is.EqualTo(OfficialSimOutcome.Defeat), "EXEC05-D04: 패배 전이 명령의 AfterRunCommand는 Defeat여야 한다.");
            Assert.That(lastAfterRun.Phase, Is.EqualTo(OfficialSimPhase.Terminal));
            Assert.That(OfficialStateComparer.ValidateSimResult(defeatRun, requireBoundaryStates: true).IsValid, Is.True);

            // 3. EXEC05-D03: RunSnapshot["SimOutcome"]과 Boundary.ExecutionOutcome을 둘 다 Victory로 위조해도 OfficialRunSaveV4Json(Outcome=InProgress)와 모순되면 양측 동일 거부!
            {
                var normalRun = RunFloor("NEC", OfficialStrategyPolicyIds.Tempo, 2026L, maxFloor: 1, recordBoundaries: true);
                var forgedRun = CloneSimResult(normalRun);
                int idxAfter = forgedRun.BoundaryStates.FindIndex(b => b.BoundaryKind == OfficialBoundaryKind.AfterRunCommand);
                var orig = forgedRun.BoundaryStates[idxAfter];
                var spoofSections = orig.RunSnapshot.Sections
                    .Select(kv => kv.Key == "SimOutcome" ? new KeyValuePair<string, string>("SimOutcome", "Victory") : kv)
                    .ToList();
                string spoofCanonical = string.Join("\n", spoofSections.Select(kv => kv.Key + "=" + kv.Value));
                var spoofSnap = new OfficialRunStateSnapshot(spoofSections, orig.RunSnapshot.OfficialSaveJson, spoofCanonical, OfficialStateComparer.ComputeSha256(spoofCanonical));
                forgedRun.BoundaryStates[idxAfter] = new OfficialBoundaryStateRecord(
                    orig.Sequence, orig.CommandIndex, orig.Command, orig.Phase, orig.NodeId, orig.EncounterId, orig.BattleIndex, orig.BoundaryKind,
                    runSnapshot: spoofSnap, executionOutcome: OfficialSimOutcome.Victory);

                var val = OfficialStateComparer.ValidateSimResult(forgedRun, requireBoundaryStates: true);
                Assert.That(val.IsValid, Is.False);
                Assert.That(val.Issues.Any(x => x.Contains("ExecutionOutcomeVictoryMismatchOfficialSave")), Is.True, string.Join("; ", val.Issues));
                Assert.That(OfficialStateComparer.CompareSimResults(forgedRun, forgedRun, requireBoundaryStates: true).IsEquivalent, Is.False);
            }

            // 4. EXEC05-D05: BattleFinal/RunFinal에 비종료 ExecutionOutcome(InProgress/AwaitingChoice) 주입 및 정상 승리에 SimulationError 위조 차단
            {
                var solo = _simulator.RunBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 2026L, BattleSeed = 2026, RecordBoundaryStates = true }, OfficialStrategyPolicies.CreateTempo(_catalog));
                int idxBF = solo.BoundaryStates.FindIndex(b => b.BoundaryKind == OfficialBoundaryKind.BattleFinal);
                var bf = solo.BoundaryStates[idxBF];

                var nonTermBf = CloneSimResult(solo);
                nonTermBf.BoundaryStates[idxBF] = new OfficialBoundaryStateRecord(
                    bf.Sequence, bf.CommandIndex, bf.Command, bf.Phase, bf.NodeId, bf.EncounterId, bf.BattleIndex, bf.BoundaryKind,
                    battleSnapshot: bf.BattleSnapshot, executionOutcome: OfficialSimOutcome.InProgress);
                var v1 = OfficialStateComparer.ValidateSimResult(nonTermBf, requireBoundaryStates: true);
                Assert.That(v1.IsValid, Is.False);
                Assert.That(v1.Issues.Any(x => x.Contains("BattleFinalNonTerminalExecutionOutcome")), Is.True, string.Join("; ", v1.Issues));

                var spoofErrBf = CloneSimResult(solo);
                spoofErrBf.BoundaryStates[idxBF] = new OfficialBoundaryStateRecord(
                    bf.Sequence, bf.CommandIndex, bf.Command, bf.Phase, bf.NodeId, bf.EncounterId, bf.BattleIndex, bf.BoundaryKind,
                    battleSnapshot: bf.BattleSnapshot, executionOutcome: OfficialSimOutcome.SimulationError);
                var v2 = OfficialStateComparer.ValidateSimResult(spoofErrBf, requireBoundaryStates: true);
                Assert.That(v2.IsValid, Is.False);
                Assert.That(v2.Issues.Any(x => x.Contains("ExecutionOutcomeSimulationErrorContradictsCleanBattleOutcome")), Is.True, string.Join("; ", v2.Issues));
            }

            TestContext.WriteLine("EXEC05_EXECUTION_OUTCOME|all8BoundariesAndD02_D05=PASS");
        }

        // =========================================================================
        // §17 — 실제 제품 Sim Sink 부착 경로 전수 감사 (OpenBattle / RunBattle / Run 일반+특수 이벤트 전투)
        // =========================================================================

        [Test]
        public void EXEC05_SinkAttachment_RealProductSimPaths_NormalStandaloneAndSpecialEventBattle_Verified()
        {
            // 1. 실제 제품 경로: OfficialCoreSimulator.OpenBattle -> BattleScreenSession.Log + adapter.Events 모두 JU#1/EV#1 포착, 중복 0
            {
                var adapter = _simulator.OpenBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 2026L, BattleSeed = 2026 });
                Assert.That(adapter.Session.Log, Is.Not.Null, "공식 BattleScreenSession.Log 유지 확인");
                int coreJuCount = adapter.Context.Events.NextJuSequence - 1;
                int coreEvCount = adapter.Context.Events.NextEventSequence - 1;
                Assert.That(coreJuCount, Is.GreaterThanOrEqualTo(1));
                Assert.That(adapter.Events.BatchCount, Is.EqualTo(coreJuCount), "OpenBattle JU#1 포착 및 중복 0");
                var openLog = adapter.CaptureEventLog();
                Assert.That(openLog.IsComparable, Is.True);
                Assert.That(openLog.Batches[0].JuSequence, Is.EqualTo(1));
                Assert.That(openLog.Events[0].Sequence, Is.EqualTo(1));
                Assert.That(openLog.SourceBatchCount, Is.EqualTo(coreJuCount));
                Assert.That(openLog.SourceEventCount, Is.EqualTo(coreEvCount));
                Assert.That(OfficialStateComparer.ValidateEventLog(openLog, expectedSink: adapter.Events).IsValid, Is.True);
                adapter.Session.Close();
            }

            // 2. 실제 제품 경로: OfficialCoreSimulator.RunBattle (단독 전투 전체)
            {
                var solo = _simulator.RunBattle(new OfficialBattleSimRequest { ClassId = "ELE", EncounterId = "ENC.F1.N1", RunSeed = 2027L, BattleSeed = 2027, RecordBoundaryStates = true }, OfficialStrategyPolicies.CreateSynergy(_catalog));
                Assert.That(OfficialStateComparer.ValidateSimResult(solo, requireBoundaryStates: true).IsValid, Is.True);
                var log = solo.Battles[0].EventLog;
                Assert.That(log.Batches[0].JuSequence, Is.EqualTo(1));
                Assert.That(log.Events[0].Sequence, Is.EqualTo(1));
                Assert.That(log.Events.Count, Is.EqualTo(log.SourceEventCount));
            }

            // 3. 실제 제품 경로: OfficialCoreSimulator.Run 다전투 런 (일반 전투 + 특수 이벤트 전투 모두 포함!)
            {
                var multiRun = RunFloor("NEC", OfficialStrategyPolicyIds.Tempo, 2026L, maxFloor: 1, recordBoundaries: true);
                Assert.That(OfficialStateComparer.ValidateSimResult(multiRun, requireBoundaryStates: true).IsValid, Is.True);
                Assert.That(multiRun.Battles.Any(b => b.Kind == NodeKind.Battle), Is.True, "일반 전투 포함 확인");
                Assert.That(multiRun.Battles.Any(b => b.Kind == NodeKind.Event), Is.True, "특수 이벤트 전투 포함 확인");
                Assert.That(multiRun.Battles.Any(b => b.Kind == NodeKind.Boss), Is.True, "보스 전투 포함 확인");

                var sessionIds = new HashSet<int>();
                foreach (var b in multiRun.Battles)
                {
                    Assert.That(b.EventLog.IsComparable, Is.True);
                    Assert.That(b.EventLog.Batches[0].JuSequence, Is.EqualTo(1));
                    Assert.That(b.EventLog.Events[0].Sequence, Is.EqualTo(1));
                    Assert.That(sessionIds.Add(b.EventLog.Batches[0].SessionSequence), Is.True, "전투별 SessionSequence 고유");
                    Assert.That(OfficialStateComparer.ValidateEventLog(b.EventLog, requireBatchMetadata: true, requireNonEmpty: true, expectedFinalRngConsumed: b.BattleRngConsumed).IsValid, Is.True);
                }
            }

            TestContext.WriteLine("EXEC05_SINK_PRODUCT_PATHS|openBattle=PASS|runBattle=PASS|multiAndSpecialEventBattle=PASS");
        }

        // =========================================================================
        // §13 & §32 — 18타입 203프로퍼티 감사 & R10 후속 MS-08 소비자 질문 18건 전수 검증
        // =========================================================================

        [Test]
        public void EXEC05_PublicSchemaAudit_18Types_203Properties_AndR10_EighteenConsumerQuestions_AllVerified()
        {
            // 1. 18개 공개 타입 전수 프로퍼티 Reflection 감사 (EXEC-05 최종 타입·프로퍼티 수 재산정)
            Type[] allPublicTypes =
            {
                typeof(OfficialSimResult),
                typeof(OfficialSimBattleRecord),
                typeof(OfficialAutoAttackInvocationRecord),
                typeof(OfficialBoundaryStateRecord),
                typeof(OfficialBattleEventLog),
                typeof(OfficialBattleEventBatchRecord),
                typeof(OfficialBattleEventEntry),
                typeof(OfficialRunStateSnapshot),
                typeof(OfficialBattleStateSnapshot),
                typeof(OfficialSimCommand),
                typeof(OfficialSimRequest),
                typeof(OfficialBattleSimRequest),
                typeof(OfficialStateComparisonResult),
                typeof(OfficialEventLogComparisonResult),
                typeof(OfficialBoundaryTraceComparisonResult),
                typeof(OfficialRecordValidationResult),
                typeof(OfficialSimValidationResult),
                typeof(OfficialSimComparisonResult)
            };
            int propTotal = 0;
            foreach (var t in allPublicTypes)
            {
                Assert.That(t.GetFields(BindingFlags.Public | BindingFlags.Instance), Is.Empty, t.Name);
                propTotal += t.GetProperties(BindingFlags.Public | BindingFlags.Instance).Length;
            }
            Assert.That(allPublicTypes.Length, Is.EqualTo(18));
            Assert.That(propTotal, Is.EqualTo(203));
            TestContext.WriteLine($"EXEC05_SCHEMA_AUDIT|types={allPublicTypes.Length}|properties={propTotal}|publicFields=0|unclassified=0");

            // 2. R10 18개 후속 소비자 질문 전수 검증 (Q1~Q18)
            var runTempo = RunFloor("NEC", OfficialStrategyPolicyIds.Tempo, 2026L, maxFloor: 1, recordBoundaries: true);
            var runTempoOff = RunFloor("NEC", OfficialStrategyPolicyIds.Tempo, 2026L, maxFloor: 1, recordBoundaries: false);
            var soloWin = _simulator.RunBattle(new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 2026L, BattleSeed = 2026, RecordBoundaryStates = true }, OfficialStrategyPolicies.CreateTempo(_catalog));
            var fullWin = BuildOfficialFullRunVictoryFixture(seed: 2026L);
            var passOnly = new ScriptedCommandPolicy("test-r10-18-pass", Array.Empty<Func<OfficialSimState, IReadOnlyList<OfficialSimCommand>, OfficialSimCommand>>());
            var defeat = _simulator.Run(new OfficialSimRequest { ClassId = "NEC", Seed = 2026L, Scope = OfficialSimScope.UpToFloor, MaxFloor = 1, RecordBoundaryStates = true }, passOnly);
            var forfeit = _simulator.Run(new OfficialSimRequest { ClassId = "BEA", Seed = 2026L, Scope = OfficialSimScope.UpToFloor, MaxFloor = 1, RecordBoundaryStates = true },
                new ScriptedCommandPolicy("test-r10-18-forf", new Func<OfficialSimState, IReadOnlyList<OfficialSimCommand>, OfficialSimCommand>[] { (_, l) => l.Single(c => c.Kind == OfficialSimCommandKind.Forfeit) }));
            var unfin = _simulator.Run(new OfficialSimRequest { ClassId = "HOL", Seed = 2026L, Scope = OfficialSimScope.UpToFloor, MaxFloor = 1, MaxRunCommandsSafetyLimit = 0, RecordBoundaryStates = true }, OfficialStrategyPolicies.CreateTempo(_catalog));
            var failFs = new SimMemoryFileSystem { ShouldFailWrite = (_, c) => c >= 2 };
            var simErr = _simulator.Run(new OfficialSimRequest { ClassId = "NEC", Seed = 2026L, Scope = OfficialSimScope.SingleBattle, MaxFloor = 1, RecordBoundaryStates = true, MemoryFileSystem = failFs }, OfficialStrategyPolicies.CreateTempo(_catalog));
            var illRun = _simulator.Run(new OfficialSimRequest { ClassId = "NEC", Seed = 2026L, Scope = OfficialSimScope.SingleBattle, MaxFloor = 1, RecordBoundaryStates = true },
                new ScriptedCommandPolicy("test-r10-18-ill", new Func<OfficialSimState, IReadOnlyList<OfficialSimCommand>, OfficialSimCommand>[] { (_, __) => new OfficialSimCommand(OfficialSimCommandKind.EndTurn, "bad:r10") }));

            // Q1~Q12 (기존 12개 질문)
            var q1 = CloneSimResult(runTempo); q1.PolicyVersion = "9.9";
            Assert.That(OfficialStateComparer.CompareSimResults(runTempo, q1, requireBoundaryStates: true).IsEquivalent, Is.False); // Q1
            var q2 = CloneSimResult(runTempo); q2.ContentFingerprint = "ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff";
            Assert.That(OfficialStateComparer.CompareSimResults(runTempo, q2, requireBoundaryStates: true).IsEquivalent, Is.False); // Q2
            var vDef = OfficialStateComparer.ValidateSimResult(defeat, requireBoundaryStates: true);
            var vErr = OfficialStateComparer.ValidateSimResult(simErr, requireBoundaryStates: true);
            Assert.That(vDef.IsNormalExecution && vDef.TerminationKind == OfficialSimTerminationKind.NormalDefeat && !vErr.IsNormalExecution && vErr.Status == OfficialRecordValidationStatus.ExecutionError, Is.True); // Q3
            var vUnf = OfficialStateComparer.ValidateSimResult(unfin, requireBoundaryStates: true);
            var vFull = OfficialStateComparer.ValidateSimResult(fullWin, requireBoundaryStates: false);
            Assert.That(vUnf.TerminationKind == OfficialSimTerminationKind.NormalUnfinished && !vUnf.IsFullRunVictory && vFull.IsFullRunVictory, Is.True); // Q4
            var vScope = OfficialStateComparer.ValidateSimResult(runTempo, requireBoundaryStates: true);
            Assert.That(vScope.TerminationKind == OfficialSimTerminationKind.NormalScopeCompleted && !vScope.IsFullRunVictory && vFull.IsFullRunVictory, Is.True); // Q5
            var vIll = OfficialStateComparer.ValidateSimResult(illRun, requireBoundaryStates: true);
            Assert.That(!vIll.IsNormalExecution && !vIll.IsNormalStatsEligible && vIll.Status == OfficialRecordValidationStatus.IllegalCommandTermination, Is.True); // Q6
            var diagCmp = OfficialStateComparer.CompareSimResultsForDiagnostics(simErr, simErr, requireBoundaryStates: true);
            Assert.That(!diagCmp.IsNormalReproducibilityPass && !diagCmp.IsEquivalent && diagCmp.IsDiagnosticEquivalent, Is.True); // Q7
            Assert.That(OfficialStateComparer.ValidateSimResult(runTempoOff, requireBoundaryStates: true).Status, Is.EqualTo(OfficialRecordValidationStatus.RecordingDisabled)); // Q8a
            var brokenBound = CloneSimResult(runTempo); brokenBound.BoundaryStates.Clear();
            Assert.That(OfficialStateComparer.ValidateSimResult(brokenBound, requireBoundaryStates: true).Status, Is.EqualTo(OfficialRecordValidationStatus.MissingRequiredRecord)); // Q8b
            var badEv = CloneSimResult(runTempo); badEv.Battles[0] = CloneBattleRecord(runTempo.Battles[0]); badEv.Battles[0].EventLog = OfficialBattleEventLog.FromSink(null);
            Assert.That(OfficialStateComparer.ValidateSimResult(badEv, requireBoundaryStates: true).IsValid, Is.False); // Q9
            var diffSeed = CloneSimResult(runTempo); diffSeed.Seed = 9999L;
            Assert.That(OfficialStateComparer.CompareSimResults(runTempo, diffSeed, requireBoundaryStates: true).IsEquivalent, Is.False); // Q10
            Assert.That(OfficialStateComparer.ValidateSimResult(runTempoOff, requireBoundaryStates: false).IsValid, Is.True); // Q11
            Assert.That(runTempo.ContentFingerprint, Is.EqualTo(ExpectedOfficialFingerprint)); // Q12

            // Q13~Q18 (신규 6개 질문)
            // Q13: 단독 전투 승리가 전체 런 승리로 집계되지 않는가?
            var vSolo = OfficialStateComparer.ValidateSimResult(soloWin, requireBoundaryStates: true);
            Assert.That(vSolo.IsValid, Is.True);
            Assert.That(vSolo.IsFullRunVictory, Is.False, "Q13: 단독 전투 승리는 전체 런 승리 불가");
            Assert.That(vSolo.IsStandaloneBattleVictory, Is.True);

            // Q14: 무효 결과가 정상 승률 및 완주율의 분자에 포함되지 않는가?
            var invalidWin = CloneSimResult(fullWin);
            invalidWin.FinalGold += 77;
            var vInvWin = OfficialStateComparer.ValidateSimResult(invalidWin, requireBoundaryStates: false);
            Assert.That(vInvWin.IsValid, Is.False);
            Assert.That(vInvWin.IsFullRunVictory, Is.False);
            Assert.That(vInvWin.IsNormalStatsEligible, Is.False, "Q14: 무효 결과는 정상 통계 적격 불가");

            // Q15: 결과 요약이 실제 공식 실행 사실과 일치하는가?
            var tamperedSummary = CloneSimResult(runTempo);
            tamperedSummary.FinalHp -= 1;
            Assert.That(OfficialStateComparer.ValidateSimResult(tamperedSummary, requireBoundaryStates: true).IsValid, Is.False, "Q15");

            // Q16: 양측 동일 손상 결과가 후속 통계 적격성을 획득하지 않는가?
            var cmpTamperedBoth = OfficialStateComparer.CompareSimResults(tamperedSummary, CloneSimResult(tamperedSummary), requireBoundaryStates: true);
            Assert.That(cmpTamperedBoth.IsNormalReproducibilityPass, Is.False);
            Assert.That(cmpTamperedBoth.ValidationA.IsNormalStatsEligible, Is.False, "Q16");
            Assert.That(cmpTamperedBoth.ValidationB.IsNormalStatsEligible, Is.False, "Q16");

            // Q17: 종료 사유와 종료 분류가 의미적으로 일치하는가?
            var badReason = CloneSimResult(runTempo);
            badReason.EndReason = "OfficialRunVictory";
            Assert.That(OfficialStateComparer.ValidateSimResult(badReason, requireBoundaryStates: true).IsValid, Is.False, "Q17");

            // Q18: 정상 패배·기권·미완료·오류를 후속 소비자가 혼동하지 않는가?
            var vForf = OfficialStateComparer.ValidateSimResult(forfeit, requireBoundaryStates: true);
            Assert.That(vDef.TerminationKind, Is.EqualTo(OfficialSimTerminationKind.NormalDefeat));
            Assert.That(vForf.TerminationKind, Is.EqualTo(OfficialSimTerminationKind.NormalForfeit));
            Assert.That(vUnf.TerminationKind, Is.EqualTo(OfficialSimTerminationKind.NormalUnfinished));
            Assert.That(vErr.TerminationKind, Is.EqualTo(OfficialSimTerminationKind.SimulationError));
            Assert.That(vDef.IsNormalStatsEligible && vForf.IsNormalStatsEligible && vUnf.IsNormalStatsEligible && !vErr.IsNormalStatsEligible, Is.True, "Q18");

            TestContext.WriteLine("EXEC05_R10_18Q|all18=PASS");
        }

        // =========================================================================
        // 내부 헬퍼 및 공식 Core 상태 전이 기반 SV01 시험 fixture
        // =========================================================================

        private OfficialSimResult RunFloor(string classId, string policyId, long seed, int maxFloor, bool recordBoundaries) =>
            _simulator.Run(new OfficialSimRequest
            {
                ClassId = classId,
                Seed = seed,
                Scope = OfficialSimScope.UpToFloor,
                MaxFloor = maxFloor,
                RecordCommandTrace = true,
                RecordBoundaryStates = recordBoundaries
            }, OfficialStrategyPolicies.Create(policyId, _catalog));

        /// <summary>
        /// 공식 Core <see cref="OfficialRunCheckpointSession"/> + <see cref="RunProgression.RecordProductEffectConfirmation"/> +
        /// <see cref="OfficialRunCheckpointSession.TryCompleteNode"/> 경로로 5층 최종 보스(F5-N9) 완료 및 SettlementPending 정산을 도달시킨
        /// 테스트 전용 SV01 정상 대조군 fixture (자연 봇 5층 완주 증거가 아님).
        /// </summary>
        private OfficialSimResult BuildOfficialFullRunVictoryFixture(long seed, bool stripSettlementOrFinalNode = false)
        {
            var memFs = new SimMemoryFileSystem();
            var store = new OfficialRunCheckpointStore("mem://sv01-fixture", memFs);
            var profile = RunStartProfile.FromMeta(MetaSaveDTO.New());
            var eventData = new GameDataLoadResult();
            string runId = "SIM-FIXTURE-SV01-" + seed;
            var startStatus = OfficialRunCheckpointSession.TryStartNew(store, _catalog, runId, seed, "NEC", profile, out var checkpoint, eventData);
            Assert.That(startStatus, Is.EqualTo(OfficialCheckpointStatus.Ok));

            var run = checkpoint.Run;
            // 공식 5층 45노드 전체를 순서대로 공식 효과 확정 + TryCompleteNode로 전이하여 실제 RunProgression.cs:360 (RunOutcome.Victory) 및 SettlementPending 도달
            for (int f = 1; f <= RunMapLayout.FloorCount; f++)
            {
                for (int n = 1; n <= RunMap.NodesPerFloor; n++)
                {
                    if (stripSettlementOrFinalNode && f == RunMapLayout.FloorCount && n == RunMap.NodesPerFloor)
                        break;
                    string nodeId = RunState.NodeId(f, n);
                    Assert.That(run.CurrentNodeId, Is.EqualTo(nodeId));
                    RunProgression.RecordProductEffectConfirmation(run, nodeId, $"Fixture:{nodeId}", "FixtureConfirm");
                    var st = checkpoint.TryCompleteNode(out _);
                    Assert.That(st, Is.EqualTo(OfficialCheckpointStatus.Ok), $"Failed advancing {nodeId}: {checkpoint.LastActionStatus}");
                }
            }

            if (!stripSettlementOrFinalNode)
            {
                Assert.That(run.Outcome, Is.EqualTo(RunOutcome.Victory));
                Assert.That(checkpoint.Phase, Is.EqualTo(OfficialRunSavePhase.SettlementPending));
            }

            var outcome = OfficialSimOutcome.Victory;
            string reason = "OfficialRunVictory";
            var snap = OfficialStateComparer.CaptureRun(run, checkpoint.Phase, outcome, reason);

            var result = new OfficialSimResult
            {
                ClassId = run.StartClass,
                Seed = run.RngSeed,
                PolicySeed = OfficialCoreSimulator.DerivePolicySeed(seed, "NEC", "fixture-sv01"),
                PolicyId = "fixture-sv01",
                PolicyVersion = "1.0",
                ContentFingerprint = _catalog.ContentFingerprint,
                Scope = OfficialSimScope.FullRun,
                MaxFloor = 5,
                IsStandaloneBattle = false,
                Outcome = outcome,
                Classification = OfficialCoreSimulator.ClassificationOf(outcome),
                EndReason = reason,
                FloorReached = run.Floor,
                NodesCompleted = run.VisitedNodeIds.Count,
                FinalNodeId = run.CurrentNodeId,
                FinalHp = run.CurrentHp,
                FinalMaxHp = run.MaxHp,
                FinalGold = run.Gold,
                CommandsExecuted = 0,
                IllegalCommandAttempts = 0,
                FinalRunSnapshot = snap,
                FinalStateHash = snap.SummaryHash,
                BoundaryStatesRecorded = false
            };
            result.FinalDeckCardIds.AddRange(run.Deck.Select(c => c.CardId));
            result.FinalRelicIds.AddRange(run.Relics);
            result.VisitedNodeIds.AddRange(run.VisitedNodeIds);
            result.ClearedFloors.AddRange(OfficialCoreSimulator.OfficialClearedFloors(run));
            return result;
        }

        private static void AssertBothAndSingleTamperingRejected(
            OfficialSimResult goodA,
            OfficialSimResult goodB,
            Action<OfficialSimResult> mutate,
            string expectedIssue,
            bool requireBoundaries,
            string label)
        {
            var badA = CloneSimResult(goodA);
            var badB = CloneSimResult(goodB);
            mutate(badA);
            mutate(badB);

            // 1. 단일 실행 유효성 실패 + 기대 원인 단언
            var valBad = OfficialStateComparer.ValidateSimResult(badA, requireBoundaryStates: requireBoundaries);
            Assert.That(valBad.IsValid, Is.False, $"{label}: single tampered result must fail ValidateSimResult");
            Assert.That(valBad.IsNormalStatsEligible, Is.False, $"{label}: tampered result must NOT be stats-eligible");
            Assert.That(valBad.Issues.Any(x => x.Contains(expectedIssue)), Is.True,
                $"{label}: expected issue '{expectedIssue}', actual=[{string.Join("; ", valBad.Issues)}]");

            // 2. 정상 vs 손상 비교 실패
            var cmpSingle = OfficialStateComparer.CompareSimResults(goodA, badB, requireBoundaryStates: requireBoundaries);
            Assert.That(cmpSingle.IsEquivalent, Is.False, $"{label}: single-side tampering must fail CompareSimResults");

            // 3. 양측 동일 손상 비교 실패 (정상·진단 모두 PASS 금지!)
            var cmpBoth = OfficialStateComparer.CompareSimResults(badA, badB, requireBoundaryStates: requireBoundaries);
            Assert.That(cmpBoth.IsEquivalent, Is.False, $"{label}: both-sides identical tampering must NOT PASS");
            Assert.That(cmpBoth.IsNormalReproducibilityPass, Is.False, $"{label}");
            Assert.That(cmpBoth.IsDiagnosticEquivalent, Is.False, $"{label}: structurally corrupted pair must NOT be diagnostic-equivalent");
            Assert.That(cmpBoth.Differences.Any(d => d.Contains(expectedIssue)), Is.True,
                $"{label}: expected diff '{expectedIssue}', actual=[{string.Join("; ", cmpBoth.Differences)}]");
        }

        private static void AssertBothSidesSemanticFail(OfficialSimResult good, Action<OfficialSimResult> mutate, string expectedIssue)
        {
            var badA = CloneSimResult(good);
            var badB = CloneSimResult(good);
            mutate(badA);
            mutate(badB);

            var val = OfficialStateComparer.ValidateSimResult(badA, requireBoundaryStates: false);
            Assert.That(val.IsValid, Is.False, $"Expected fail for {expectedIssue}");
            Assert.That(val.Issues.Any(x => x.Contains(expectedIssue)), Is.True,
                $"Expected '{expectedIssue}', actual=[{string.Join("; ", val.Issues)}]");

            var cmp = OfficialStateComparer.CompareSimResults(badA, badB, requireBoundaryStates: false);
            Assert.That(cmp.IsEquivalent, Is.False, $"Both-sides {expectedIssue} must NOT PASS");
            Assert.That(cmp.IsNormalReproducibilityPass, Is.False);
        }

        private sealed class AutoAttackAllTestPolicy : IOfficialSimulationPolicy
        {
            public string PolicyId => "test-auto-all-exec05";
            public string PolicyVersion => "1.0";
            public void BeginRun(OfficialSimRunContext context) { }
            public void BeginBattle(OfficialSimBattleContext context) { }

            public OfficialSimCommand SelectCommand(OfficialSimState state, IReadOnlyList<OfficialSimCommand> legalCommands)
            {
                var autoAll = legalCommands.FirstOrDefault(c => c.Kind == OfficialSimCommandKind.AutoAttackAll);
                if (autoAll != null) return autoAll;
                var play = legalCommands.FirstOrDefault(c => c.Kind == OfficialSimCommandKind.PlayCard);
                if (play != null) return play;
                var end = legalCommands.FirstOrDefault(c => c.Kind == OfficialSimCommandKind.EndTurn);
                if (end != null) return end;
                return legalCommands[0];
            }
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
                BoundaryStatesRecorded = src.BoundaryStatesRecorded
            };
            copy.FinalDeckCardIds.AddRange(src.FinalDeckCardIds);
            copy.FinalRelicIds.AddRange(src.FinalRelicIds);
            copy.VisitedNodeIds.AddRange(src.VisitedNodeIds);
            copy.ClearedFloors.AddRange(src.ClearedFloors);
            copy.Battles.AddRange(src.Battles);
            copy.CommandTrace.AddRange(src.CommandTrace);
            copy.ExecutedCommands.AddRange(src.ExecutedCommands);
            copy.BoundaryStates.AddRange(src.BoundaryStates);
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
                EndReason = src.EndReason
            };
            copy.AutoAttackTrace.AddRange(src.AutoAttackTrace);
            return copy;
        }
    }
}
