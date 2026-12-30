using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;
using DarkLegion.Sim;
using NUnit.Framework;

namespace DarkLegion.Core.Tests
{
    [TestFixture]
    [Category("IMP_063")]
    public sealed class Imp063StatisticsAndConsumerTests
    {
        private OfficialProductCatalog _catalog;
        private OfficialCoreSimulator _sim;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            _catalog = DesignDataFiles.LoadOfficial();
            _sim = new OfficialCoreSimulator(_catalog);
        }

        // ---------- V01: IMP-061A L01~L03 소비자 검증 ----------

        [Test]
        public void V01_ConsumerContract_AcceptsValidRunWithBoundaryStatesOnAndOff()
        {
            foreach (bool recordBoundary in new[] { false, true })
            {
                var policy = OfficialStrategyPolicies.CreateTempo(_catalog);
                var req = new OfficialSimRequest
                {
                    ClassId = "NEC",
                    Seed = 2026L,
                    Scope = OfficialSimScope.SingleBattle,
                    MaxFloor = 1,
                    RecordCommandTrace = true,
                    RecordBoundaryStates = recordBoundary
                };
                var res = _sim.Run(req, policy);
                var input = new OfficialValidatedRunInput(res, req, policy, _catalog);

                var check = OfficialStatisticsEngine.ValidateInput(input, requireBoundaryStates: recordBoundary);
                Assert.That(check.HasOriginalRequest, Is.True);
                Assert.That(check.IsAcceptedForOfficialStats, Is.True, string.Join(";", check.RejectionReasons));
                Assert.That(check.GeneralValidation.IsValid, Is.True);
                Assert.That(check.RequestValidation.IsValid, Is.True);
                Assert.That(check.EffectiveUsageKind, Is.EqualTo(OfficialSimUsageKind.ScopedRun));
                Assert.That(check.L02PolicyNote, Does.Contain("AutoAttackBlockAfter"));
                Assert.That(check.L03PolicyNote, Does.Contain("corruption detection"));
            }
        }

        [Test]
        public void V01_ConsumerContract_RejectsMissingRequestAndMismatchedRequestDimensions()
        {
            var policy = OfficialStrategyPolicies.CreateTempo(_catalog);
            var req = new OfficialSimRequest
            {
                ClassId = "NEC",
                Seed = 2026L,
                Scope = OfficialSimScope.SingleBattle,
                MaxFloor = 1,
                MaxBattleTurnsSafetyLimit = 200
            };
            var res = _sim.Run(req, policy);

            // 1. 원본 요청 누락 (Result 자체는 정상이어도 거부)
            var missingReq = new OfficialValidatedRunInput(res, (OfficialSimRequest)null, policy, _catalog);
            var vMissing = OfficialStatisticsEngine.ValidateInput(missingReq);
            Assert.That(vMissing.IsAcceptedForOfficialStats, Is.False);
            Assert.That(vMissing.EffectiveUsageKind, Is.EqualTo(OfficialSimUsageKind.Rejected));
            Assert.That(vMissing.RejectionReasons, Has.Some.Contains("MISSING_ORIGINAL_REQUEST_L01"));

            // 2. 다른 시드 요청
            var wrongSeedReq = new OfficialSimRequest { ClassId = "NEC", Seed = 9999L, Scope = OfficialSimScope.SingleBattle, MaxFloor = 1 };
            Assert.That(OfficialStatisticsEngine.ValidateInput(new OfficialValidatedRunInput(res, wrongSeedReq, policy, _catalog)).EffectiveUsageKind, Is.EqualTo(OfficialSimUsageKind.Rejected));

            // 3. 다른 클래스 요청
            var wrongClassReq = new OfficialSimRequest { ClassId = "ELE", Seed = 2026L, Scope = OfficialSimScope.SingleBattle, MaxFloor = 1 };
            Assert.That(OfficialStatisticsEngine.ValidateInput(new OfficialValidatedRunInput(res, wrongClassReq, policy, _catalog)).EffectiveUsageKind, Is.EqualTo(OfficialSimUsageKind.Rejected));

            // 4. 다른 정책
            var otherPolicy = OfficialStrategyPolicies.CreateSurvive(_catalog);
            Assert.That(OfficialStatisticsEngine.ValidateInput(new OfficialValidatedRunInput(res, req, otherPolicy, _catalog)).EffectiveUsageKind, Is.EqualTo(OfficialSimUsageKind.Rejected));

            // 5. 다른 실행 범위
            var wrongScopeReq = new OfficialSimRequest { ClassId = "NEC", Seed = 2026L, Scope = OfficialSimScope.FullRun, MaxFloor = 5 };
            Assert.That(OfficialStatisticsEngine.ValidateInput(new OfficialValidatedRunInput(res, wrongScopeReq, policy, _catalog)).EffectiveUsageKind, Is.EqualTo(OfficialSimUsageKind.Rejected));

            // 6. 다른 안전 한도
            var wrongCapReq = new OfficialSimRequest { ClassId = "NEC", Seed = 2026L, Scope = OfficialSimScope.SingleBattle, MaxFloor = 1, MaxBattleTurnsSafetyLimit = 50 };
            Assert.That(OfficialStatisticsEngine.ValidateInput(new OfficialValidatedRunInput(res, wrongCapReq, policy, _catalog)).EffectiveUsageKind, Is.EqualTo(OfficialSimUsageKind.Rejected));

            // 7. 원본 요청 대조만 통과하도록 두고 일반 검증 손상 (FinalGold 위조) -> 거부
            res.FinalGold += 777;
            var tamperedInput = new OfficialValidatedRunInput(res, req, policy, _catalog);
            var vTampered = OfficialStatisticsEngine.ValidateInput(tamperedInput);
            Assert.That(vTampered.RequestValidation.IsValid, Is.True, "요청 대조 자체는 통과하는 조건 확인");
            Assert.That(vTampered.GeneralValidation.IsValid, Is.False, "일반 구조/의미 검증이 변조를 잡아야 한다");
            Assert.That(vTampered.IsAcceptedForOfficialStats, Is.False);
            Assert.That(vTampered.EffectiveUsageKind, Is.EqualTo(OfficialSimUsageKind.Rejected));
        }

        // ---------- V02: 결과 분류 및 정확한 16종 분모 처리 ----------

        [Test]
        public void V02_ClassificationAndDenominators_SeparatesAll7UsageKindsAndZeroDenominator()
        {
            var tempo = OfficialStrategyPolicies.CreateTempo(_catalog);

            // 1. StandaloneBattle 승리 (절대 전체 런 승률 분모에 들어가면 안 됨)
            var bReq = new OfficialBattleSimRequest { ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 2026L, BattleSeed = 2026 };
            var bRes = _sim.RunBattleWithTelemetry(bReq, tempo, out var bTel);
            var standaloneInput = new OfficialValidatedRunInput(bRes, bReq, tempo, _catalog, telemetry: bTel);

            // 2. ScopedRun (단일 전투 범위 런)
            var sReq = new OfficialSimRequest { ClassId = "ELE", Seed = 2026L, Scope = OfficialSimScope.SingleBattle, MaxFloor = 1 };
            var sRes = _sim.RunWithTelemetry(sReq, tempo, out var sTel);
            var scopedInput = new OfficialValidatedRunInput(sRes, sReq, tempo, _catalog, telemetry: sTel);

            // 3. TechnicalIncompletion (안전 한도 도달 -> 패배로 분류 금지)
            var uReq = new OfficialSimRequest { ClassId = "BEA", Seed = 2026L, Scope = OfficialSimScope.FullRun, MaxFloor = 5, MaxRunCommandsSafetyLimit = 1 };
            var uRes = _sim.RunWithTelemetry(uReq, tempo, out var uTel);
            var techInput = new OfficialValidatedRunInput(uRes, uReq, tempo, _catalog, telemetry: uTel);

            // 4. Rejected (원본 요청 누락)
            var rejInput = new OfficialValidatedRunInput(sRes, (OfficialSimRequest)null, tempo, _catalog);

            var report = OfficialStatisticsEngine.Evaluate(new OfficialStatisticsEvaluationRequest
            {
                RequestId = "v02-mixed",
                Catalog = _catalog,
                Inputs = new[] { standaloneInput, scopedInput, techInput, rejInput }
            });

            Assert.That(report.Population.ExecutedRuns, Is.EqualTo(4));
            Assert.That(report.Population.StandaloneBattles, Is.EqualTo(1));
            Assert.That(report.Population.ScopedRuns, Is.EqualTo(1));
            Assert.That(report.Population.TechnicalIncompletions, Is.EqualTo(1));
            Assert.That(report.Population.Rejected, Is.EqualTo(1));
            Assert.That(report.Population.EligibleFullRuns, Is.EqualTo(0));
            Assert.That(report.Population.Defeats, Is.EqualTo(0), "기술적 미완료를 패배로 바꿔선 안 된다");
            Assert.That(report.Population.Wins, Is.EqualTo(0), "단독 전투 승리를 전체 런 승리로 세면 안 된다");
            Assert.That(report.Population.MutuallyExclusiveClassificationTotal, Is.EqualTo(4));
            Assert.That(report.OverallFullRunWinRate.IsComputable, Is.False, "분모 0은 계산 불가(N/A)");
            Assert.That(report.OverallFullRunWinRate.RawRate, Is.Null);
            Assert.That(report.Population.IsMeasurementValid, Is.False, "거부/오류 > 0이면 공식 측정 무효");
            Assert.That(report.Population.ErrorRate, Is.EqualTo(0.25).Within(1e-12));
        }

        // ---------- V03: 고정 시드, 홀드아웃, 중복 검출, 입력 순서 결정성 ----------

        [Test]
        public void V03_SeedPlan_DetectsExploreHoldoutOverlapDuplicatesAndOrderInvariance()
        {
            var overlapPlan = new OfficialSeedPlan("overlap-test", new[]
            {
                new OfficialSeedPlanEntry("NEC", 101L, "bot-tempo", OfficialSimScope.SingleBattle, 1, OfficialSeedSetKind.Explore),
                new OfficialSeedPlanEntry("NEC", 101L, "bot-tempo", OfficialSimScope.SingleBattle, 1, OfficialSeedSetKind.Holdout),
                new OfficialSeedPlanEntry("NEC", 102L, "bot-tempo", OfficialSimScope.SingleBattle, 1, OfficialSeedSetKind.Explore),
                new OfficialSeedPlanEntry("NEC", 102L, "bot-tempo", OfficialSimScope.SingleBattle, 1, OfficialSeedSetKind.Explore)
            });

            Assert.That(overlapPlan.IsValid, Is.False);
            Assert.That(overlapPlan.OverlappingExploreHoldoutSeeds, Is.EqualTo(new[] { 101L }));
            Assert.That(overlapPlan.DuplicateEntryKeys.Count, Is.EqualTo(1));

            // 정상 계획에서 입력 순서를 뒤집어도 결정적 JSON은 바이트 단위로 완전 일치
            var cleanPlan = OfficialSeedPlan.CreateGrid(
                "order-test", new[] { "NEC", "ELE" }, new[] { OfficialStrategyPolicyIds.Tempo }, new[] { 2026L, 2027L },
                OfficialSimScope.SingleBattle, 1, OfficialSeedSetKind.TestOnly, isOfficialSeedSet: false);
            var runs = OfficialStatisticsRunner.ExecuteSeedPlan(cleanPlan, _sim);
            var reversed = runs.Reverse().ToArray();

            var repA = OfficialStatisticsEngine.Evaluate(new OfficialStatisticsEvaluationRequest
            {
                RequestId = "order-check",
                Catalog = _catalog,
                SeedPlan = cleanPlan,
                Inputs = runs
            });
            var repB = OfficialStatisticsEngine.Evaluate(new OfficialStatisticsEvaluationRequest
            {
                RequestId = "order-check",
                Catalog = _catalog,
                SeedPlan = cleanPlan,
                Inputs = reversed
            });

            Assert.That(repA.Population.IsMeasurementValid, Is.True);
            Assert.That(
                OfficialStatisticsEngine.ToCanonicalJson(repA, includeNonDeterministicMetadata: false),
                Is.EqualTo(OfficialStatisticsEngine.ToCanonicalJson(repB, includeNonDeterministicMetadata: false)));
        }

        // ---------- V04: CRN 쌍대 비교 ----------

        [Test]
        public void V04_CrnComparison_ExactHandCalculatedMeanStdDevSeAndEdgeCases()
        {
            // 알려진 차분 d_i = {2, 4, 6, 8} -> Mean = 5, s = sqrt((( -3)^2+(-1)^2+1^2+3^2)/3) = sqrt(20/3), SE = s/2
            var pairs = new[]
            {
                new CrnPairObservation(1, "NEC", "bot-tempo", 12, 10),
                new CrnPairObservation(2, "NEC", "bot-tempo", 14, 10),
                new CrnPairObservation(3, "NEC", "bot-tempo", 16, 10),
                new CrnPairObservation(4, "NEC", "bot-tempo", 18, 10)
            };
            var crn = OfficialStatisticsEngine.ComputeCrnFromPairs("Score", "Run", "A", "B", "Policy change", pairs);
            double expectedS = Math.Sqrt(20.0 / 3.0);
            double expectedSe = expectedS / 2.0;

            Assert.That(crn.ValidPairCount, Is.EqualTo(4));
            Assert.That(crn.IsMeanComputable, Is.True);
            Assert.That(crn.IsSeComputable, Is.True);
            Assert.That(crn.MeanDifference.Value, Is.EqualTo(5.0).Within(1e-12));
            Assert.That(crn.SampleStdDev.Value, Is.EqualTo(expectedS).Within(1e-12));
            Assert.That(crn.StandardError.Value, Is.EqualTo(expectedSe).Within(1e-12));

            // 방향 반전(B - A) = -5
            var revPairs = pairs.Select(p => new CrnPairObservation(p.Seed, p.ClassId, p.PolicyId, p.ValueB, p.ValueA)).ToArray();
            var crnRev = OfficialStatisticsEngine.ComputeCrnFromPairs("Score", "Run", "B", "A", "Reversed", revPairs);
            Assert.That(crnRev.MeanDifference.Value, Is.EqualTo(-5.0).Within(1e-12));

            // A vs A = 0
            var aaPairs = pairs.Select(p => new CrnPairObservation(p.Seed, p.ClassId, p.PolicyId, p.ValueA, p.ValueA)).ToArray();
            var crnAA = OfficialStatisticsEngine.ComputeCrnFromPairs("Score", "Run", "A", "A", "Identity", aaPairs);
            Assert.That(crnAA.MeanDifference.Value, Is.EqualTo(0.0).Within(1e-12));
            Assert.That(crnAA.StandardError.Value, Is.EqualTo(0.0).Within(1e-12));

            // n = 0 및 n = 1 경계
            var crn0 = OfficialStatisticsEngine.ComputeCrnFromPairs("Score", "Run", "A", "B", "Empty", Array.Empty<CrnPairObservation>());
            Assert.That(crn0.IsMeanComputable, Is.False);
            Assert.That(crn0.IsSeComputable, Is.False);

            var crn1 = OfficialStatisticsEngine.ComputeCrnFromPairs("Score", "Run", "A", "B", "Single", new[] { pairs[0] });
            Assert.That(crn1.IsMeanComputable, Is.True);
            Assert.That(crn1.MeanDifference.Value, Is.EqualTo(2.0).Within(1e-12));
            Assert.That(crn1.IsSeComputable, Is.False);
            Assert.That(crn1.StandardError, Is.Null);
        }

        // ---------- V05: Wilson 95% 신뢰구간 ----------

        [Test]
        public void V05_Wilson95_MatchesIndependentHandCalculationsAndHandlesBoundaries()
        {
            double z = 1.959963984540054;
            double z2 = z * z;

            // 0/10 (Wald면 [0,0]이지만 Wilson 상한 > 0)
            var w0 = OfficialStatisticsEngine.ComputeWilson95(0, 10);
            double expUpper0 = (z2 / 10.0) / (1.0 + z2 / 10.0);
            Assert.That(w0.IsComputable, Is.True);
            Assert.That(w0.RawLower.Value, Is.EqualTo(0.0).Within(1e-12));
            Assert.That(w0.RawUpper.Value, Is.EqualTo(expUpper0).Within(1e-12));
            Assert.That(w0.RawUpper.Value, Is.GreaterThan(0.27));

            // 10/10
            var wAll = OfficialStatisticsEngine.ComputeWilson95(10, 10);
            Assert.That(wAll.RawLower.Value, Is.EqualTo(1.0 - expUpper0).Within(1e-12));
            Assert.That(wAll.RawUpper.Value, Is.EqualTo(1.0).Within(1e-12));

            // 5/10 대칭
            var wHalf = OfficialStatisticsEngine.ComputeWilson95(5, 10);
            Assert.That(wHalf.RawCenter.Value, Is.EqualTo(0.5).Within(1e-12));
            Assert.That(wHalf.RawLower.Value + wHalf.RawUpper.Value, Is.EqualTo(1.0).Within(1e-12));

            // 소표본 n=1 및 대규모 n=10000
            var w1 = OfficialStatisticsEngine.ComputeWilson95(1, 1);
            Assert.That(w1.IsComputable, Is.True);
            Assert.That(w1.RawLower.Value, Is.GreaterThan(0.20));
            var wLarge = OfficialStatisticsEngine.ComputeWilson95(5000, 10000);
            Assert.That(wLarge.RawUpper.Value - wLarge.RawLower.Value, Is.LessThan(0.02));

            // 비정상 입력 거부
            Assert.That(OfficialStatisticsEngine.ComputeWilson95(0, 0).IsComputable, Is.False);
            Assert.That(OfficialStatisticsEngine.ComputeWilson95(-1, 10).IsComputable, Is.False);
            Assert.That(OfficialStatisticsEngine.ComputeWilson95(11, 10).IsComputable, Is.False);
        }

        // ---------- V06: 카드 기여도 및 선택 편중 ----------

        [Test]
        public void V06_CardStatistics_SeparatesOfferedPickedOwnedPlayedAndRejectsLegacyIds()
        {
            var policy = OfficialStrategyPolicies.CreateTempo(_catalog);
            var req = new OfficialSimRequest { ClassId = "NEC", Seed = 2026L, Scope = OfficialSimScope.SingleBattle, MaxFloor = 1 };
            var res = _sim.RunWithTelemetry(req, policy, out var tel);

            string officialCardA = _catalog.OfficialCardIds[0];
            string officialCardB = _catalog.OfficialCardIds[1];

            var offers = new[]
            {
                new OfficialCardOfferObservation(officialCardA, wasEligible: true, wasPicked: true, wasAcquired: true, "reward"),
                new OfficialCardOfferObservation(officialCardA, wasEligible: true, wasPicked: false, wasAcquired: false, "reward"),
                new OfficialCardOfferObservation(officialCardB, wasEligible: false, wasPicked: false, wasAcquired: false, "locked"),
                new OfficialCardOfferObservation("LEGACY_CARD_999", wasEligible: true, wasPicked: false, wasAcquired: false, "legacy-injected")
            };

            var report = OfficialStatisticsEngine.Evaluate(new OfficialStatisticsEvaluationRequest
            {
                RequestId = "v06-cards",
                Catalog = _catalog,
                Inputs = new[] { new OfficialValidatedRunInput(res, req, policy, _catalog, cardOffers: offers, telemetry: tel) }
            });

            // EXEC-06 PM-R01: 이 제시 목록은 실제 런에서 나온 것이 아니다. 공식 통계는 그 런을 받지 않고, 산식은 집계 경계에서 따로 확인한다.
            Assert.That(report.Population.Tcr1InvalidatedRuns, Is.EqualTo(1));
            Assert.That(report.ByCard, Is.Empty);
            var record = new OfficialStatisticsEngine.ProcessedRunRecord
            {
                Input = new OfficialValidatedRunInput(res, req, policy, _catalog, sourceKind: OfficialRunSourceKind.PreparedTestFixture, cardOffers: offers, telemetry: tel),
                Validation = new OfficialConsumerValidationReport(true, null, null, OfficialSimUsageKind.ScopedRun, true, false, false, false, null)
            };
            var byCard = OfficialStatisticsEngine.BuildCardStats(new[] { record }, Array.Empty<OfficialStatisticsEngine.ProcessedRunRecord>(),
                new HashSet<string>(_catalog.OfficialCardIds, StringComparer.Ordinal));

            var statA = byCard.Single(c => c.CardId == officialCardA);
            Assert.That(statA.OfferedCount, Is.EqualTo(2));
            Assert.That(statA.EligibleOfferCount, Is.EqualTo(2));
            Assert.That(statA.PickedCount, Is.EqualTo(1));
            Assert.That(statA.PickRate.Value, Is.EqualTo(0.5).Within(1e-12));
            Assert.That(statA.IsObservationalDeltaComputable, Is.False, "비교군(전체 런) 0이면 계산 불가");
            Assert.That(statA.InferenceKind, Does.Contain("Observational"));

            var statB = byCard.Single(c => c.CardId == officialCardB);
            Assert.That(statB.EligibleOfferCount, Is.EqualTo(0));
            Assert.That(statB.IsPickRateComputable, Is.False, "선택 기회 0은 선택 실패가 아니라 계산 불가");

            // 레거시 카드 ID 혼입 검출
            Assert.That(report.LegacyCardIdRejections, Has.Some.Contains("LEGACY_CARD_999"));
            Assert.That(report.Population.IsMeasurementValid, Is.False);
            Assert.That(byCard.Any(c => c.CardId == "LEGACY_CARD_999"), Is.False);
        }

        // ---------- V07: Entropy 및 HHI ----------

        [Test]
        public void V07_DiversityMetrics_ExactUniformConcentratedSkewedBoundariesAndOrderInvariance()
        {
            // 균등 4범주: H_norm = 1.0, HHI = 0.25
            var uniform = OfficialStatisticsEngine.ComputeDiversity(
                new Dictionary<string, int> { ["A"] = 10, ["B"] = 10, ["C"] = 10, ["D"] = 10 },
                unclassifiedCount: 2,
                scopeLabel: "strategy");
            Assert.That(uniform.IsEntropyComputable, Is.True);
            Assert.That(uniform.NormalizedEntropy.Value, Is.EqualTo(1.0).Within(1e-12));
            Assert.That(uniform.Hhi.Value, Is.EqualTo(0.25).Within(1e-12));
            Assert.That(uniform.ProbabilitySum.Value, Is.EqualTo(1.0).Within(1e-12));
            Assert.That(uniform.LowEntropyAlert, Is.False);
            Assert.That(uniform.UnclassifiedCount, Is.EqualTo(2));

            // 단일 범주 집중 (p=0 항목 포함): H_norm = 0.0, HHI = 1.0, Alert = true
            var concentrated = OfficialStatisticsEngine.ComputeDiversity(
                new Dictionary<string, int> { ["A"] = 40, ["B"] = 0, ["C"] = 0, ["D"] = 0 });
            Assert.That(concentrated.NormalizedEntropy.Value, Is.EqualTo(0.0).Within(1e-12));
            Assert.That(concentrated.Hhi.Value, Is.EqualTo(1.0).Within(1e-12));
            Assert.That(concentrated.LowEntropyAlert, Is.True);

            // 편중 분포 (85/5/5/5): H_norm < 0.70 경보
            var skewedA = OfficialStatisticsEngine.ComputeDiversity(
                new Dictionary<string, int> { ["S1"] = 85, ["S2"] = 5, ["S3"] = 5, ["S4"] = 5 });
            var skewedB = OfficialStatisticsEngine.ComputeDiversity(
                new Dictionary<string, int> { ["S4"] = 5, ["S2"] = 5, ["S1"] = 85, ["S3"] = 5 });
            Assert.That(skewedA.LowEntropyAlert, Is.True);
            Assert.That(skewedA.NormalizedEntropy.Value, Is.EqualTo(skewedB.NormalizedEntropy.Value).Within(1e-15));
            Assert.That(skewedA.Hhi.Value, Is.EqualTo(skewedB.Hhi.Value).Within(1e-15));

            // K=0, K=1, 관측 0 경계
            Assert.That(OfficialStatisticsEngine.ComputeDiversity(new Dictionary<string, int>()).IsEntropyComputable, Is.False);
            var k1 = OfficialStatisticsEngine.ComputeDiversity(new Dictionary<string, int> { ["Only"] = 10 });
            Assert.That(k1.IsEntropyComputable, Is.False, "K=1은 ln(1)=0으로 계산 불가");
            Assert.That(k1.Hhi.Value, Is.EqualTo(1.0).Within(1e-12));
            Assert.That(OfficialStatisticsEngine.ComputeDiversity(new Dictionary<string, int> { ["A"] = 0, ["B"] = 0 }).IsEntropyComputable, Is.False);
        }

        // ---------- V08: TCR-1 공식 산식·독립 검산·런 무효 처리 ----------

        [Test]
        public void V08_Tcr1_ExactCutFirstExecutionClassificationAndMismatchInvalidation()
        {
            // 1. 정상 전투: 4단계 절단 우선(cap=9, v0=15,v1=12,v2=10,v3=8 -> u0..u2=9, u3=8 -> FixedRed=1, Shield=2, LostHp=6)
            //    + 처형(BP.BOSS.B4: preHp=12, postHp=0, preShield=5, postShield=5, isExecution=true -> Summon += 12)
            //    + 참고 수치(CancelledAttacks=2, VulnerableAmplification=4)는 총합/분류에서 제외
            var validBattle = new Tcr1BattleInput(
                battleIndex: 0,
                encounterId: "ENC.F4.B1",
                totalEnemyLostHp: 30,
                totalEnemyShieldBroken: 5,
                damageRecords: new[]
                {
                    new Tcr1DamageRecord(Tcr1Category.Trap, 25, 5, "RD15_C_BEA_TR01"),
                    new Tcr1DamageRecord(Tcr1Category.Magic, 5, 0, "RD15_C_ELE_SK01")
                },
                enemyAttackRecords: new[]
                {
                    new Tcr1EnemyAttackRecord(
                        v0: 15, v1: 12, v2: 10, v3: 8,
                        preHp: 7, postHp: 1, preShield: 2, postShield: 0,
                        isExecution: false, targetIsAllyMonster: true,
                        fixedRedCategory: Tcr1Category.Other, shieldCategory: Tcr1Category.Trap, bodyCategory: Tcr1Category.Summon),
                    new Tcr1EnemyAttackRecord(
                        v0: 0, v1: 0, v2: 0, v3: 0,
                        preHp: 12, postHp: 0, preShield: 5, postShield: 5,
                        isExecution: true, targetIsAllyMonster: true, bodyCategory: Tcr1Category.Summon)
                },
                referenceMetrics: new Tcr1ReferenceMetrics(cancelledAttacks: 2, vulnerableAmplification: 4));

            var runEval = OfficialTcr1Engine.EvaluateRun(new[] { validBattle });
            Assert.That(runEval.IsValid, Is.True);
            Assert.That(runEval.AllBattlesPassedCheck1, Is.True);
            Assert.That(runEval.AllBattlesPassedCheck2, Is.True);
            Assert.That(runEval.AllBattlesPassedIndependentCrossCheck, Is.True);
            // D: Trap=30, Magic=5; P: Trap(Shield)=2, Other(FixedRed)=1, Summon(Body 6+12)=18 -> Total: Trap=32, Magic=5, Summon=18, Other=1 (Grand=56)
            Assert.That(runEval.TotalByCategory[Tcr1Category.Trap], Is.EqualTo(32));
            Assert.That(runEval.TotalByCategory[Tcr1Category.Magic], Is.EqualTo(5));
            Assert.That(runEval.TotalByCategory[Tcr1Category.Summon], Is.EqualTo(18));
            Assert.That(runEval.TotalByCategory[Tcr1Category.Other], Is.EqualTo(1));
            Assert.That(runEval.TotalContribution, Is.EqualTo(56));
            Assert.That(runEval.StrategyClass, Is.EqualTo(Tcr1StrategyClass.TrapFocused));
            Assert.That(runEval.CancelledAttacksReference, Is.EqualTo(2));
            Assert.That(runEval.VulnerableAmplificationReference, Is.EqualTo(4));

            // 2. 전략 분류 우선순위 전체 검증 (PM-F02: 비공식 70%/15% 제거 -> 공식 덱·소환·기여 조건 기반 PureTrap/PureMagic + Focused/Hybrid/Unclassifiable)
            Assert.That(OfficialTcr1Engine.ClassifyRunStrategy(new Dictionary<Tcr1Category, long> { [Tcr1Category.Trap] = 70, [Tcr1Category.Magic] = 15, [Tcr1Category.Summon] = 15, [Tcr1Category.Other] = 0 }, 100), Is.EqualTo(Tcr1StrategyClass.TrapFocused), "비공식 70%/15% 규칙으로 PureTrap 분류 금지");
            Assert.That(OfficialTcr1Engine.ClassifyRunStrategy(new Dictionary<Tcr1Category, long> { [Tcr1Category.Trap] = 10, [Tcr1Category.Magic] = 75, [Tcr1Category.Summon] = 15, [Tcr1Category.Other] = 0 }, 100), Is.EqualTo(Tcr1StrategyClass.MagicFocused), "비공식 70%/15% 규칙으로 PureMagic 분류 금지");
            var pureTrapBattleCtx = new Tcr1BattleStrategyContext(0, 1, startDeckMonsterCount: 0, startDeckTrapCount: 3, startDeckDirectDamageSkillCount: 0, alliesOrTokensSummonedCount: 0, pursuingPureTrap: true);
            var pureTrapRun = OfficialTcr1Engine.EvaluateRun(
                new[] { new Tcr1BattleInput(0, "ENC.F1.N1", 20, 0, new[] { new Tcr1DamageRecord(Tcr1Category.Trap, 20, 0, "RD15_C_BEA_TR01") }, Array.Empty<Tcr1EnemyAttackRecord>(), strategyContext: pureTrapBattleCtx) },
                new Tcr1RunStrategyContext(newlyAcquiredMonsterCount: 0, newlyAcquiredDirectDamageSkillCount: 0, hasDisallowedSkillForPureTrap: false, endDeckMonsterCount: 0, endDeckTotalCount: 8, battleContexts: new[] { pureTrapBattleCtx }));
            Assert.That(pureTrapRun.StrategyClass, Is.EqualTo(Tcr1StrategyClass.PureTrap));
            var pureMagicBattleCtx = new Tcr1BattleStrategyContext(0, 1, startDeckMonsterCount: 0, startDeckTrapCount: 0, startDeckDirectDamageSkillCount: 4, alliesOrTokensSummonedCount: 0, pursuingPureMagic: true);
            var pureMagicRun = OfficialTcr1Engine.EvaluateRun(
                new[] { new Tcr1BattleInput(0, "ENC.F1.N1", 20, 0, new[] { new Tcr1DamageRecord(Tcr1Category.Magic, 20, 0, "RD15_C_ELE_SK01") }, Array.Empty<Tcr1EnemyAttackRecord>(), strategyContext: pureMagicBattleCtx) },
                new Tcr1RunStrategyContext(newlyAcquiredMonsterCount: 0, newlyAcquiredDirectDamageSkillCount: 3, hasDisallowedSkillForPureTrap: false, endDeckMonsterCount: 0, endDeckTotalCount: 8, battleContexts: new[] { pureMagicBattleCtx }));
            Assert.That(pureMagicRun.StrategyClass, Is.EqualTo(Tcr1StrategyClass.PureMagic));
            Assert.That(OfficialTcr1Engine.ClassifyRunStrategy(new Dictionary<Tcr1Category, long> { [Tcr1Category.Trap] = 50, [Tcr1Category.Magic] = 50, [Tcr1Category.Summon] = 0, [Tcr1Category.Other] = 0 }, 100), Is.EqualTo(Tcr1StrategyClass.Hybrid));
            Assert.That(OfficialTcr1Engine.ClassifyRunStrategy(new Dictionary<Tcr1Category, long> { [Tcr1Category.Trap] = 10, [Tcr1Category.Magic] = 10, [Tcr1Category.Summon] = 10, [Tcr1Category.Other] = 70 }, 100), Is.EqualTo(Tcr1StrategyClass.Hybrid));
            Assert.That(OfficialTcr1Engine.ClassifyRunStrategy(new Dictionary<Tcr1Category, long> { [Tcr1Category.Trap] = 0, [Tcr1Category.Magic] = 0, [Tcr1Category.Summon] = 0, [Tcr1Category.Other] = 0 }, 0), Is.EqualTo(Tcr1StrategyClass.Unclassifiable));

            // 3. 검산식 ① 불일치 주입 -> 런 무효 + 전체 측정 무효
            var mismatchBattle = new Tcr1BattleInput(
                0, "ENC.F1.N1", totalEnemyLostHp: 99, totalEnemyShieldBroken: 0,
                damageRecords: new[] { new Tcr1DamageRecord(Tcr1Category.Magic, 10, 0, "M") },
                enemyAttackRecords: Array.Empty<Tcr1EnemyAttackRecord>());
            var policy = OfficialStrategyPolicies.CreateTempo(_catalog);
            var req = new OfficialSimRequest { ClassId = "NEC", Seed = 2026L, Scope = OfficialSimScope.SingleBattle, MaxFloor = 1 };
            var res = _sim.Run(req, policy);

            var repInvalid = OfficialStatisticsEngine.Evaluate(new OfficialStatisticsEvaluationRequest
            {
                RequestId = "v08-mismatch",
                Catalog = _catalog,
                Inputs = new[] { new OfficialValidatedRunInput(res, req, policy, _catalog, tcr1BattleInputs: new[] { mismatchBattle }) }
            });
            Assert.That(repInvalid.Population.Tcr1InvalidatedRuns, Is.EqualTo(1));
            Assert.That(repInvalid.Population.IsMeasurementValid, Is.False);
            Assert.That(repInvalid.Tcr1Summary.AnyCheckMismatch, Is.True);

            // 4. 독립 검산 경로가 변조된 평가 결과를 직접 검출하는지 검증
            var forgedEval = new Tcr1BattleEvaluation(
                0, "ENC.F4.B1",
                new Dictionary<Tcr1Category, long> { [Tcr1Category.Trap] = 999, [Tcr1Category.Magic] = 0, [Tcr1Category.Summon] = 0, [Tcr1Category.Other] = 0 },
                runEval.Battles[0].ProtectionByCategory,
                runEval.Battles[0].TotalByCategory,
                true, true, true, validBattle.ReferenceMetrics, Array.Empty<string>());
            bool crossOk = OfficialTcr1Engine.VerifyBattleIndependently(validBattle, forgedEval, out var crossIssues);
            Assert.That(crossOk, Is.False);
            Assert.That(crossIssues, Has.Some.Contains("TCR1_CROSSCHECK_DAMAGE_DIFF_Trap"));
        }

        // ---------- V09: 다차원 집계·시간·함정 10종 ----------

        [Test]
        public void V09_MultiDimensionalAndTimeTrapSeparation_TotalsMatchAndNoFakeZeroTime()
        {
            var policy = OfficialStrategyPolicies.CreateTempo(_catalog);
            var req1 = new OfficialSimRequest { ClassId = "NEC", Seed = 2026L, Scope = OfficialSimScope.SingleBattle, MaxFloor = 1 };
            var req2 = new OfficialSimRequest { ClassId = "BEA", Seed = 2026L, Scope = OfficialSimScope.SingleBattle, MaxFloor = 1 };
            var r1 = _sim.RunWithTelemetry(req1, policy, out var tel1);
            var r2 = _sim.RunWithTelemetry(req2, policy, out var tel2);

            var in1 = new OfficialValidatedRunInput(r1, req1, policy, _catalog, timing: new OfficialExecutionTimingRecord(OfficialTimeKind.Unmeasured), telemetry: tel1);
            var in2 = new OfficialValidatedRunInput(r2, req2, policy, _catalog, timing: new OfficialExecutionTimingRecord(OfficialTimeKind.SimulatorWallClock, totalElapsedMs: 12.5), telemetry: tel2);

            var rep = OfficialStatisticsEngine.Evaluate(new OfficialStatisticsEvaluationRequest
            {
                RequestId = "v09-dims",
                Catalog = _catalog,
                Inputs = new[] { in1, in2 }
            });

            Assert.That(rep.ByClass.Sum(s => s.TotalRuns), Is.EqualTo(rep.Population.ExecutedRuns));
            Assert.That(rep.ByPolicy.Sum(s => s.TotalRuns), Is.EqualTo(rep.Population.ExecutedRuns));
            Assert.That(rep.ByClassPolicy.Sum(s => s.TotalRuns), Is.EqualTo(rep.Population.ExecutedRuns));
            Assert.That(rep.ByScope.Sum(s => s.TotalRuns), Is.EqualTo(rep.Population.ExecutedRuns));
            Assert.That(rep.ByTerminationKind.Sum(s => s.TotalRuns), Is.EqualTo(rep.Population.ExecutedRuns));
            Assert.That(rep.ByFloor.Count, Is.EqualTo(5));
            Assert.That(rep.ByBoss.Count, Is.EqualTo(5));
            Assert.That(rep.ByRelic.Count, Is.EqualTo(16));
            Assert.That(rep.ByTrap.Count, Is.EqualTo(10), "공식 함정 10종 정확 일치");
            Assert.That(rep.Rd21Items16.Count, Is.EqualTo(16), "RD-21 §20.3 공식 측정 항목 16종");

            // 시간 분리: 미측정 런을 0ms로 합산하지 않음
            var ts = rep.NonDeterministicMetadata.WallClockSummary;
            Assert.That(ts.UnmeasuredRuns, Is.EqualTo(1));
            Assert.That(ts.SimulatorWallClockMeasuredRuns, Is.EqualTo(1));
            Assert.That(ts.MeanSimulatorWallClockMs.Value, Is.EqualTo(12.5).Within(1e-12), "미측정 런을 0으로 넣으면 6.25가 되어 오류");
            Assert.That(ts.IncludesHumanPlayTime, Is.False);
            Assert.That(rep.IncludesHumanPlaytest, Is.False);
        }

        // ---------- V10: 시작 유물 기여도 (G0/G1/G2) ----------

        [Test]
        public void V10_StartingRelicContribution_IndependentGatesAndNonPositiveGuard()
        {
            // 1. 정상 통과(점추정 충족, CI 대기): DeltaW = {0.10, 0.105, 0.095, 0.10} -> Mean=0.10, Rel={100,105,95,100}, Ratio=1.10526 <= 1.22
            var passingObs = new[]
            {
                new StartingRelicClassObservation("BEA", 400, 1000, 450, 1000, 500, 1000, auxiliaryRoundReductionG2VsG0: 1.2),
                new StartingRelicClassObservation("ELE", 400, 1000, 455, 1000, 505, 1000, auxiliaryRoundReductionG2VsG0: 1.0),
                new StartingRelicClassObservation("HOL", 400, 1000, 445, 1000, 495, 1000, auxiliaryRoundReductionG2VsG0: 0.9),
                new StartingRelicClassObservation("NEC", 400, 1000, 460, 1000, 500, 1000, auxiliaryRoundReductionG2VsG0: 1.1)
            };
            var repPass = OfficialStatisticsEngine.EvaluateStartingRelicContribution(passingObs);
            Assert.That(repPass.MeanDeltaW.Value, Is.EqualTo(0.10).Within(1e-12));
            Assert.That(repPass.RatioMaxOverMin.Value, Is.EqualTo(0.105 / 0.095).Within(1e-12));
            Assert.That(repPass.MeetsRelativeRangePointEstimate, Is.True);
            Assert.That(repPass.MeetsRatioPointEstimate, Is.True);
            Assert.That(repPass.IsOfficialConfidenceIntervalVerdictSatisfied, Is.False, "점추정 충족과 CI 판정 분리");
            Assert.That(repPass.Status, Is.EqualTo("POINT_ESTIMATE_MET_CI_VERIFICATION_PENDING"));
            // G2 - G1 별도 보고 및 보조 라운드 단축 분리
            Assert.That(repPass.Classes.Single(c => c.ClassId == "NEC").DeltaWG2MinusG1.Value, Is.EqualTo(0.04).Within(1e-12));
            Assert.That(repPass.Classes.Single(c => c.ClassId == "BEA").AuxiliaryRoundReductionG2VsG0.Value, Is.EqualTo(1.2).Within(1e-12));

            // 2. Relative는 모두 [90,110]이지만 Ratio = 110/90 = 1.2222 > 1.22 -> 두 조건 독립 판정 검증
            var ratioFailObs = new[]
            {
                new StartingRelicClassObservation("BEA", 400, 1000, 450, 1000, 510, 1000), // 0.11 -> Rel 110%
                new StartingRelicClassObservation("ELE", 400, 1000, 450, 1000, 490, 1000), // 0.09 -> Rel 90%
                new StartingRelicClassObservation("HOL", 400, 1000, 450, 1000, 500, 1000), // 0.10 -> Rel 100%
                new StartingRelicClassObservation("NEC", 400, 1000, 450, 1000, 500, 1000)  // 0.10 -> Rel 100%
            };
            var repRatioFail = OfficialStatisticsEngine.EvaluateStartingRelicContribution(ratioFailObs);
            Assert.That(repRatioFail.MeetsRelativeRangePointEstimate, Is.True);
            Assert.That(repRatioFail.MeetsRatioPointEstimate, Is.False);
            Assert.That(repRatioFail.MeetsBothPointEstimateCriteria, Is.False);

            // 3. DeltaW_c <= 0 이상 상태 -> 양수 비율 계산 불가 처리
            var negObs = new[]
            {
                new StartingRelicClassObservation("BEA", 500, 1000, 480, 1000, 490, 1000), // -0.01
                new StartingRelicClassObservation("ELE", 400, 1000, 450, 1000, 500, 1000),
                new StartingRelicClassObservation("HOL", 400, 1000, 450, 1000, 500, 1000),
                new StartingRelicClassObservation("NEC", 400, 1000, 450, 1000, 500, 1000)
            };
            var repNeg = OfficialStatisticsEngine.EvaluateStartingRelicContribution(negObs);
            Assert.That(repNeg.HasNonPositiveDeltaW, Is.True);
            Assert.That(repNeg.IsRatioComputable, Is.False);
            Assert.That(repNeg.RatioMaxOverMin, Is.Null);
            Assert.That(repNeg.Status, Is.EqualTo("ABNORMAL_NON_POSITIVE_DELTA_W"));
        }
    }
}
