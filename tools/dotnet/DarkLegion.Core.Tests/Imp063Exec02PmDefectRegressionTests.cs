using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using DarkLegion.Core;
using DarkLegion.Sim;
using NUnit.Framework;

namespace DarkLegion.Core.Tests
{
    /// <summary>
    /// IMP-063 EXEC-02 PM-F01~09 결함 재발 방지·공식 계약 충족·Core 불변량 집중 회귀 시험 스위트.
    /// </summary>
    [TestFixture]
    [Category("IMP_063")]
    [Category("IMP_063_EXEC02")]
    public sealed class Imp063Exec02PmDefectRegressionTests
    {
        private const string ExpectedFingerprint = "fd181d9bdb3b74f484e44b53bf1b7a75fc44229db3be73a92ce3638597d5884b";

        private OfficialProductCatalog _catalog;
        private OfficialCoreSimulator _sim;

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            _catalog = DesignDataFiles.LoadOfficial();
            _sim = new OfficialCoreSimulator(_catalog);
        }

        // ---------- PM-F01: 실제 Core TCR-1 관측·반사실 v0..v3·불완전 귀속 무효화 ----------

        [Test]
        public void Exec02_PmF01_RealCoreTelemetryProducesValidTcr1AndRejectsIncompleteEventLogOnlyRuns()
        {
            var tempo = OfficialStrategyPolicies.CreateTempo(_catalog);
            var req = new OfficialSimRequest
            {
                ClassId = "NEC",
                Seed = 2026L,
                Scope = OfficialSimScope.SingleBattle,
                MaxFloor = 1
            };

            // 1. 실제 Core 관측자 경로(RunWithTelemetry)는 완전한 v0..v3 반사실과 HP/Shield 총량을 수집해 Check 1/2/독립검산 모두 통과한다.
            var resWithTel = _sim.RunWithTelemetry(req, tempo, out var tel);
            Assert.That(tel, Is.Not.Null);
            Assert.That(tel.Battles.Count, Is.GreaterThanOrEqualTo(1));
            Assert.That(tel.Battles[0].Tcr1Input.HasCompleteCounterfactuals, Is.True);

            var tcr1Valid = OfficialTcr1Engine.EvaluateRun(tel.Battles.Select(b => b.Tcr1Input), tel.RunStrategyContext);
            Assert.That(tcr1Valid.IsValid, Is.True, string.Join(";", tcr1Valid.Issues));
            Assert.That(tcr1Valid.AllBattlesHaveCompleteCounterfactuals, Is.True);
            Assert.That(tcr1Valid.AllBattlesPassedCheck1, Is.True);
            Assert.That(tcr1Valid.AllBattlesPassedCheck2, Is.True);
            Assert.That(tcr1Valid.AllBattlesPassedIndependentCrossCheck, Is.True);
            Assert.That(tcr1Valid.TotalContribution, Is.GreaterThan(0), "실제 전투에서 비영(non-zero) TCR-1 기여도가 산출되어야 한다");

            // 2. 관측자 없이 Bare Run()만 넘긴 경우: 이벤트 로그 단독 추정(HasCompleteCounterfactuals=false)은 반드시 무효화되어야 한다.
            var bareRes = _sim.Run(req, tempo);
            var repBare = OfficialStatisticsEngine.Evaluate(new OfficialStatisticsEvaluationRequest
            {
                RequestId = "pm-f01-bare-invalid",
                Catalog = _catalog,
                Inputs = new[] { new OfficialValidatedRunInput(bareRes, req, tempo, _catalog) }
            });
            Assert.That(repBare.Population.Tcr1InvalidatedRuns, Is.EqualTo(1), "반사실 누락 이벤트 로그 단독 귀속은 무효화되어야 한다");
            Assert.That(repBare.Population.ValidResults, Is.EqualTo(0));
            Assert.That(repBare.Population.IsMeasurementValid, Is.False);
            Assert.That(repBare.Tcr1Summary.InvalidatedRuns, Is.EqualTo(1));
            Assert.That(repBare.Tcr1Summary.AnyCheckMismatch, Is.True);

            // 3. 회복 보호 P(c) 및 피해 누락/출처 누락 부정 시험
            var healBattle = new Tcr1BattleInput(
                battleIndex: 0,
                encounterId: "ENC.F1.N1",
                totalEnemyLostHp: 10,
                totalEnemyShieldBroken: 0,
                damageRecords: new[] { new Tcr1DamageRecord(Tcr1Category.Magic, 10, 0, "RD15_C_HOL_SK01") },
                enemyAttackRecords: Array.Empty<Tcr1EnemyAttackRecord>(),
                healRecords: new[] { new Tcr1HealRecord(Tcr1Category.Magic, actualHeal: 6, sourceId: "RD15_C_HOL_SK02") });
            var healEval = OfficialTcr1Engine.EvaluateBattle(healBattle);
            Assert.That(healEval.IsValid, Is.True);
            Assert.That(healEval.ProtectionByCategory[Tcr1Category.Magic], Is.EqualTo(6));
            Assert.That(healEval.TotalByCategory[Tcr1Category.Magic], Is.EqualTo(16));

            var missingSourceBattle = new Tcr1BattleInput(
                0, "ENC.F1.N1", 10, 0,
                new[] { new Tcr1DamageRecord(Tcr1Category.Magic, 10, 0, "M") },
                Array.Empty<Tcr1EnemyAttackRecord>(),
                hasMissingSource: true);
            Assert.That(OfficialTcr1Engine.EvaluateBattle(missingSourceBattle).IsValid, Is.False);
        }

        // ---------- PM-F02: 비공식 70%/15% 제거 및 공식 §6.4.2·§6.4.5·§6.4.6 전략·이행 구간 분류 ----------

        [Test]
        public void Exec02_PmF02_OfficialPureTrapPureMagicAndTransitionRulesRejectNonOfficial70Percent15Percent()
        {
            // 1. 비공식 70%/15% 수치만으로 PureTrap / PureMagic 절대 분류 금지
            var map70_15_15 = new Dictionary<Tcr1Category, long>
            {
                [Tcr1Category.Trap] = 85, [Tcr1Category.Magic] = 10, [Tcr1Category.Summon] = 5, [Tcr1Category.Other] = 0
            };
            Assert.That(OfficialTcr1Engine.ClassifyRunStrategy(map70_15_15, 100), Is.EqualTo(Tcr1StrategyClass.TrapFocused));

            var map10_85_5 = new Dictionary<Tcr1Category, long>
            {
                [Tcr1Category.Trap] = 5, [Tcr1Category.Magic] = 85, [Tcr1Category.Summon] = 10, [Tcr1Category.Other] = 0
            };
            Assert.That(OfficialTcr1Engine.ClassifyRunStrategy(map10_85_5, 100), Is.EqualTo(Tcr1StrategyClass.MagicFocused));

            // 2. 시작 덱에 몬스터가 남아있는 전투는 마법 기여 100%여도 PureMagic이 아니라 TransitionToPureMagic(이행 구간)이며, 런은 MagicFocused다.
            var transitionCtx = new Tcr1BattleStrategyContext(
                battleIndex: 0, floor: 1,
                startDeckMonsterCount: 2, startDeckTrapCount: 0, startDeckDirectDamageSkillCount: 4,
                alliesOrTokensSummonedCount: 0, pursuingPureTrap: false, pursuingPureMagic: true);
            var pureCtx = new Tcr1BattleStrategyContext(
                battleIndex: 1, floor: 2,
                startDeckMonsterCount: 0, startDeckTrapCount: 0, startDeckDirectDamageSkillCount: 5,
                alliesOrTokensSummonedCount: 0, pursuingPureTrap: false, pursuingPureMagic: true);

            var runWithTransition = OfficialTcr1Engine.EvaluateRun(
                new[]
                {
                    new Tcr1BattleInput(0, "ENC.F1.N1", 10, 0, new[] { new Tcr1DamageRecord(Tcr1Category.Magic, 10, 0, "M") }, Array.Empty<Tcr1EnemyAttackRecord>(), strategyContext: transitionCtx),
                    new Tcr1BattleInput(1, "ENC.F2.N1", 20, 0, new[] { new Tcr1DamageRecord(Tcr1Category.Magic, 20, 0, "M") }, Array.Empty<Tcr1EnemyAttackRecord>(), strategyContext: pureCtx)
                },
                new Tcr1RunStrategyContext(0, 2, false, endDeckMonsterCount: 0, endDeckTotalCount: 8, battleContexts: new[] { transitionCtx, pureCtx }));

            Assert.That(runWithTransition.Battles[0].SegmentKind, Is.EqualTo(Tcr1BattleSegmentKind.TransitionToPureMagic));
            Assert.That(runWithTransition.Battles[1].SegmentKind, Is.EqualTo(Tcr1BattleSegmentKind.PureMagic));
            Assert.That(runWithTransition.TransitionBattleCount, Is.EqualTo(1));
            Assert.That(runWithTransition.PureMagicBattleCount, Is.EqualTo(1));
            Assert.That(runWithTransition.FirstPureFloor, Is.EqualTo(2));
            Assert.That(runWithTransition.StrategyClass, Is.EqualTo(Tcr1StrategyClass.MagicFocused), "이행 구간이 포함된 런 전체는 순수 마법 완주와 구분되어야 한다");

            // 3. 순수 함정(PureTrap)은 신규 몬스터 0 & 직접피해 스킬 0 & 비허용 보조 스킬 없음 & 모든 전투 PureTrap 충족 시에만 인정
            var pureTrapBattleCtx = new Tcr1BattleStrategyContext(0, 1, 0, 4, 0, 0, pursuingPureTrap: true);
            var trapBattle = new Tcr1BattleInput(0, "ENC.F1.N1", 15, 0, new[] { new Tcr1DamageRecord(Tcr1Category.Trap, 15, 0, "RD15_C_BEA_TR01") }, Array.Empty<Tcr1EnemyAttackRecord>(), strategyContext: pureTrapBattleCtx);
            var disallowedTrapRun = OfficialTcr1Engine.EvaluateRun(
                new[] { trapBattle },
                new Tcr1RunStrategyContext(0, 0, hasDisallowedSkillForPureTrap: true, 0, 6, new[] { pureTrapBattleCtx }));
            Assert.That(disallowedTrapRun.StrategyClass, Is.EqualTo(Tcr1StrategyClass.TrapFocused), "비허용 보조 스킬 보유 시 PureTrap 불가");

            var allowedTrapRun = OfficialTcr1Engine.EvaluateRun(
                new[] { trapBattle },
                new Tcr1RunStrategyContext(0, 0, hasDisallowedSkillForPureTrap: false, 0, 6, new[] { pureTrapBattleCtx }));
            Assert.That(allowedTrapRun.StrategyClass, Is.EqualTo(Tcr1StrategyClass.PureTrap));
            Assert.That(Tcr1RunStrategyContext.OfficialPureTrapAllowedSupportSkillIds.Count, Is.EqualTo(10));
        }

        // ---------- PM-F03: 미계획 런 검출·공식 시드 범위·CRN 정합성·Fixture 제외·Gate 5 자동 파생 ----------

        [Test]
        public void Exec02_PmF03_DetectsUnplannedRunsOutOfRangeOfficialSeedsCrnDriftAndAutoDerivesLargeScaleFlag()
        {
            var tempo = OfficialStrategyPolicies.CreateTempo(_catalog);

            // 1. 공식 시드 범위 검증: Explore 1..5000, Holdout 1,000,001..1,005,000 위반 검출
            var badOfficialPlan = new OfficialSeedPlan("bad-official", new[]
            {
                new OfficialSeedPlanEntry("NEC", 99999L, OfficialStrategyPolicyIds.Tempo, OfficialSimScope.FullRun, 5, OfficialSeedSetKind.Explore),
                new OfficialSeedPlanEntry("NEC", 500L, OfficialStrategyPolicyIds.Tempo, OfficialSimScope.FullRun, 5, OfficialSeedSetKind.Holdout),
                new OfficialSeedPlanEntry("INVALID_CLS", 1L, OfficialStrategyPolicyIds.Tempo, OfficialSimScope.FullRun, 5, OfficialSeedSetKind.Explore)
            }, isOfficialValidationPlan: true);
            Assert.That(badOfficialPlan.IsValid, Is.False);
            Assert.That(badOfficialPlan.OutOfRangeOfficialSeeds, Has.Some.Contains("EXPLORE_OUT_OF_RANGE"));
            Assert.That(badOfficialPlan.OutOfRangeOfficialSeeds, Has.Some.Contains("HOLDOUT_OUT_OF_RANGE"));
            Assert.That(badOfficialPlan.InvalidClassOrPolicyEntries, Has.Some.Contains("NON_OFFICIAL_CLASS"));

            // 2. 미계획 여분 런(UnplannedResults) 검출 -> 측정 무효화
            var plan = OfficialSeedPlan.CreateGrid(
                "planned-1", new[] { "NEC" }, new[] { OfficialStrategyPolicyIds.Tempo }, new[] { 2026L },
                OfficialSimScope.SingleBattle, 1, OfficialSeedSetKind.TestOnly, isOfficialSeedSet: false);
            var plannedRuns = OfficialStatisticsRunner.ExecuteSeedPlan(plan, _sim);
            var extraReq = new OfficialSimRequest { ClassId = "ELE", Seed = 2027L, Scope = OfficialSimScope.SingleBattle, MaxFloor = 1 };
            var extraRes = _sim.RunWithTelemetry(extraReq, tempo, out var extraTel);
            var extraInput = new OfficialValidatedRunInput(extraRes, extraReq, tempo, _catalog, telemetry: extraTel);

            var repUnplanned = OfficialStatisticsEngine.Evaluate(new OfficialStatisticsEvaluationRequest
            {
                RequestId = "pm-f03-unplanned",
                Catalog = _catalog,
                SeedPlan = plan,
                Inputs = new[] { plannedRuns[0], extraInput }
            });
            Assert.That(repUnplanned.Population.UnplannedResults, Is.EqualTo(1));
            Assert.That(repUnplanned.Population.IsMeasurementValid, Is.False);
            Assert.That(repUnplanned.Population.MeasurementInvalidationReasons, Has.Some.Contains("UNPLANNED_EXTRA_RESULTS_COUNT:1"));

            // 3. CRN 정책 버전/소스 유형/시드 불일치(Drift) 검출
            var v2Policy = new VersionedTempoPolicy(tempo, "9.9.9-drift");
            var req1 = new OfficialSimRequest { ClassId = "NEC", Seed = 2026L, Scope = OfficialSimScope.SingleBattle, MaxFloor = 1 };
            var rA = _sim.RunWithTelemetry(req1, tempo, out var tA);
            var rB = _sim.RunWithTelemetry(req1, v2Policy, out var tB);
            var inA = new OfficialValidatedRunInput(rA, req1, tempo, _catalog, telemetry: tA);
            var inB = new OfficialValidatedRunInput(rB, req1, v2Policy, _catalog, telemetry: tB);

            var crnVersionDrift = OfficialStatisticsEngine.CompareCrnInputs(
                "FinalHp", "ScopedRun", "A", "B", "Version drift",
                new[] { inA }, new[] { inB },
                (i, v) => i.Result.FinalHp,
                requireSamePolicyId: true,
                requireSamePolicyVersionAndSeed: true);
            Assert.That(crnVersionDrift.ValidPairCount, Is.EqualTo(0));
            Assert.That(crnVersionDrift.UncomparableSettingDriftCount, Is.EqualTo(1));
            Assert.That(crnVersionDrift.Diagnostics, Has.Some.Contains("UNINTENDED_SETTING_DRIFT"));

            // 4. 소규모 실행은 IsOfficialLargeScaleMeasurement를 절대 true로 위조할 수 없다 (증거 기반 자동 파생)
            var validSmallRep = OfficialStatisticsEngine.Evaluate(new OfficialStatisticsEvaluationRequest
            {
                RequestId = "pm-f03-small",
                Catalog = _catalog,
                SeedPlan = plan,
                Inputs = plannedRuns
            });
            Assert.That(validSmallRep.Population.IsMeasurementValid, Is.True);
            Assert.That(validSmallRep.IsOfficialLargeScaleMeasurement, Is.False);
        }

        // ---------- PM-F04: RD-21 §20.3 공식 16항목 전체 구조화·실제 오퍼/유물발동/인간플레이 분리 ----------

        [Test]
        public void Exec02_PmF04_All16Rd21ItemsStructuredWithLiveOffersRelicTriggersAndHumanSkillSeparation()
        {
            var plan = OfficialSeedPlan.CreateGrid(
                "pm-f04-16items", new[] { "BEA", "ELE", "HOL", "NEC" }, new[] { OfficialStrategyPolicyIds.Tempo }, new[] { 2026L },
                OfficialSimScope.UpToFloor, 1, OfficialSeedSetKind.TestOnly, isOfficialSeedSet: false);
            var runs = OfficialStatisticsRunner.ExecuteSeedPlan(plan, _sim);

            // 실제 보상 카드 제시와 유물 발동이 관측자/시뮬레이터에서 라이브 수집되는지 확인
            Assert.That(runs.Sum(r => r.CardOffers.Count), Is.GreaterThan(0), "실제 전투 보상 카드 제시가 라이브 수집되어야 한다");
            Assert.That(runs.Sum(r => r.Telemetry.Battles.Sum(b => b.RelicTriggerCounts.Values.Sum())), Is.GreaterThan(0), "실제 Core 유물 발동 횟수가 라이브 수집되어야 한다");

            var repNoHuman = OfficialStatisticsEngine.Evaluate(new OfficialStatisticsEvaluationRequest
            {
                RequestId = "pm-f04-no-human",
                Catalog = _catalog,
                SeedPlan = plan,
                Inputs = runs
            });

            Assert.That(repNoHuman.Rd21Items16.Count, Is.EqualTo(16));
            Assert.That(repNoHuman.Rd21Items16.Select(x => x.Number).ToArray(), Is.EqualTo(Enumerable.Range(1, 16).ToArray()));
            // M06 카드 제시·선택, M07 유물 실제 발동 분리 확인
            Assert.That(repNoHuman.ByCard.Sum(c => c.OfferedCount), Is.GreaterThan(0));
            Assert.That(repNoHuman.ByRelic.Sum(r => r.ActualTriggerCount), Is.GreaterThan(0));
            Assert.That(repNoHuman.ByRelic.Any(r => r.ActualTriggerCount > 0), Is.True);
            // M16 인간 플레이테스트 미제공 시 Unmeasured 명시
            var m16NoHuman = repNoHuman.Rd21Items16.Single(x => x.Number == 16);
            Assert.That(m16NoHuman.Status, Is.EqualTo(OfficialMetricStatus.Unmeasured));
            Assert.That(repNoHuman.IncludesHumanPlaytest, Is.False);

            // 실제 인간 플레이 관측 제공 시 Novice(<3런) vs Experienced(5층>=3회) 및 활성 전투/비전투 시간 분리
            var humanObs = new[]
            {
                new OfficialHumanPlayObservation("h-nov-1", "NEC", OfficialHumanSkillTier.NoviceUnder3Runs, 600_000, 240_000, clearedFloor5: false, reachedFloor1Boss: true, "Fun=7"),
                new OfficialHumanPlayObservation("h-exp-1", "ELE", OfficialHumanSkillTier.ExperiencedAtLeast3F5Clears, 900_000, 300_000, clearedFloor5: true, reachedFloor1Boss: true, "Fun=8")
            };
            var repWithHuman = OfficialStatisticsEngine.Evaluate(new OfficialStatisticsEvaluationRequest
            {
                RequestId = "pm-f04-with-human",
                Catalog = _catalog,
                SeedPlan = plan,
                Inputs = runs,
                HumanPlayObservations = humanObs
            });
            Assert.That(repWithHuman.IncludesHumanPlaytest, Is.True);
            Assert.That(repWithHuman.NonDeterministicMetadata.WallClockSummary.HumanNoviceRuns, Is.EqualTo(1));
            Assert.That(repWithHuman.NonDeterministicMetadata.WallClockSummary.HumanExperiencedRuns, Is.EqualTo(1));
            Assert.That(repWithHuman.NonDeterministicMetadata.WallClockSummary.MeanHumanActiveBattleTimeMs.Value, Is.EqualTo(750_000.0).Within(1e-9));
            Assert.That(repWithHuman.NonDeterministicMetadata.WallClockSummary.MeanHumanActiveNonBattleTimeMs.Value, Is.EqualTo(270_000.0).Within(1e-9));
            Assert.That(repWithHuman.Rd21Items16.Single(x => x.Number == 16).Status, Is.EqualTo(OfficialMetricStatus.Computed));
        }

        // ---------- PM-F05: 시작 유물 G0/G1/G2 공식 4클래스 검증 & 실제 대응 95% CI 산출 ----------

        [Test]
        public void Exec02_PmF05_StartingRelicValidatesExact4OfficialClassesAndComputesRealPaired95Cis()
        {
            // 1. 중복 클래스·누락 클래스·비공식 클래스 거부 검증
            var dupClasses = new[]
            {
                new StartingRelicClassObservation("BEA", 400, 1000, 450, 1000, 500, 1000),
                new StartingRelicClassObservation("BEA", 400, 1000, 450, 1000, 500, 1000),
                new StartingRelicClassObservation("HOL", 400, 1000, 450, 1000, 500, 1000),
                new StartingRelicClassObservation("NEC", 400, 1000, 450, 1000, 500, 1000)
            };
            var repDup = OfficialStatisticsEngine.EvaluateStartingRelicContribution(dupClasses);
            Assert.That(repDup.HasExact4OfficialClasses, Is.False);
            Assert.That(repDup.Notes, Has.Some.Contains("DUPLICATE_CLASS:BEA"));
            Assert.That(repDup.Status, Is.EqualTo("INVALID_CLASS_SET"));

            var unknownClass = new[]
            {
                new StartingRelicClassObservation("BEA", 400, 1000, 450, 1000, 500, 1000),
                new StartingRelicClassObservation("ELE", 400, 1000, 450, 1000, 500, 1000),
                new StartingRelicClassObservation("HOL", 400, 1000, 450, 1000, 500, 1000),
                new StartingRelicClassObservation("FAKE_CLS", 400, 1000, 450, 1000, 500, 1000)
            };
            var repUnknown = OfficialStatisticsEngine.EvaluateStartingRelicContribution(unknownClass);
            Assert.That(repUnknown.HasExact4OfficialClasses, Is.False);

            // 2. 동일 시드 대응 관측 기반 실제 G2-G0 및 G2-G1 95% CI 산출 (충분 표본에서 CI 직접 통과)
            var paired = new List<StartingRelicPairedSeedObservation>();
            string[] classes = { "BEA", "ELE", "HOL", "NEC" };
            int n = 4000;
            foreach (string cls in classes)
            {
                for (int i = 1; i <= n; i++)
                {
                    bool g0 = i <= 1600;       // 40.0%
                    bool g1 = i <= 1800;       // 45.0%
                    bool g2 = i <= 2000;       // 50.0% -> Delta(G2-G0)=+10.0%, Delta(G2-G1)=+5.0% (동일 시드 단조 대응)
                    paired.Add(new StartingRelicPairedSeedObservation(
                        seed: i, classId: cls, policyId: OfficialStrategyPolicyIds.Tempo, contentFingerprint: ExpectedFingerprint,
                        g0Won: g0, g1Won: g1, g2Won: g2, g0Rounds: 20, g2Rounds: 18));
                }
            }

            var repPaired = OfficialStatisticsEngine.EvaluateStartingRelicPaired(paired);
            Assert.That(repPaired.HasExact4OfficialClasses, Is.True);
            Assert.That(repPaired.IsPairedExperiment, Is.True);
            Assert.That(repPaired.PairedSeedCount, Is.EqualTo(n * 4));
            Assert.That(repPaired.MeanDeltaW.Value, Is.EqualTo(0.10).Within(1e-12));
            Assert.That(repPaired.RatioMaxOverMin.Value, Is.EqualTo(1.0).Within(1e-12));
            Assert.That(repPaired.RatioCiLower.HasValue, Is.True);
            Assert.That(repPaired.RatioCiUpper.HasValue, Is.True);
            Assert.That(repPaired.MeetsRelativeRangePointEstimate, Is.True);
            Assert.That(repPaired.MeetsRatioPointEstimate, Is.True);
            // EXEC-03 PM-F05: 실행 근거도 1단계 측정도 없는 표본은 구간이 좋아도 공식 최종 판정이 아니다 (EXEC-02의 단언을 강화).
            Assert.That(repPaired.IsProvisionalCiSatisfied, Is.True);
            Assert.That(repPaired.IsOfficialConfidenceIntervalVerdictSatisfied, Is.False);
            Assert.That(repPaired.Status, Is.EqualTo("PROVISIONAL_CI_MET_FINAL_VERDICT_NOT_ALLOWED"));

            // 각 클래스별 G2-G0와 G2-G1 모두 실제 Paired SE & 95% CI 산출 확인
            foreach (var c in repPaired.Classes)
            {
                Assert.That(c.DeltaWG2MinusG0Se.HasValue, Is.True);
                Assert.That(c.DeltaWG2MinusG0CiLower.HasValue, Is.True);
                Assert.That(c.DeltaWG2MinusG0CiUpper.HasValue, Is.True);
                Assert.That(c.DeltaWG2MinusG1Se.HasValue, Is.True);
                Assert.That(c.DeltaWG2MinusG1CiLower.HasValue, Is.True);
                Assert.That(c.DeltaWG2MinusG1CiUpper.HasValue, Is.True);
                Assert.That(c.MeetsRelative90To110WithCi, Is.True);
                Assert.That(c.DeltaWG2MinusG1.Value, Is.EqualTo(0.05).Within(1e-12));
                Assert.That(c.AuxiliaryRoundReductionG2VsG0.Value, Is.EqualTo(2.0).Within(1e-12));
            }
        }

        // ---------- PM-F06: H-COMBAT-01 실제 Core P* (S_def, Alive, D_off) 및 H-CLASS-01 4클래스 라이브 기믹 ----------

        [Test]
        public void Exec02_PmF06_HCombat01UsesAuthoritativeCoreTelemetryAndHClass01VerifiesAll4LiveGimmicks()
        {
            var tempo = OfficialStrategyPolicies.CreateTempo(_catalog);
            var c01 = DlHbeEvaluator.EvaluateHCombat01(_sim, "NEC", "ENC.F1.N1", tempo, 2026L, 2026);
            Assert.That(c01.ReusedOfficialCoreBattleContext, Is.True);

            // 실제 h=1 전투 실행 시뮬레이션과 직접 대조해 D_off, K, S_def(생존 아군 HP+Shield), Alive, S_pl 정확 일치 확인
            var rawH1 = _sim.RunBattleWithTelemetry(new OfficialBattleSimRequest
            {
                ClassId = "NEC", EncounterId = "ENC.F1.N1", RunSeed = 2026L, BattleSeed = 2026,
                MaxBattleTurnsSafetyLimit = 1, MaxActionsPerTurnSafetyLimit = 100
            }, tempo, out var telH1);

            var snapH1 = c01.Horizons.Single(h => h.Horizon == 1);
            var bt1 = telH1.Battles[0];
            Assert.That(snapH1.Performance.DOff, Is.EqualTo(bt1.ActualEnemyEffectiveDamage));
            Assert.That(snapH1.Performance.K, Is.EqualTo(bt1.ActualEnemyKills));
            Assert.That(snapH1.Performance.SDef, Is.EqualTo(bt1.FinalAliveAlliesSDef), "S_def는 생존 아군 HP+Shield 합이어야 한다 (RD-21 §7)");
            Assert.That(snapH1.Performance.Alive, Is.EqualTo(bt1.FinalAliveAlliesCount));
            Assert.That(snapH1.Performance.SPl, Is.EqualTo(rawH1.FinalHp));

            // H-CLASS-01: 실제 Core 전투에서 4클래스(BEA/ELE/HOL/NEC) 모두 라이브 기믹 검증 확인
            var cl01 = DlHbeEvaluator.EvaluateHClass01(_catalog, _sim);
            Assert.That(cl01.Classes.Count, Is.EqualTo(4));
            Assert.That(cl01.Classes.All(c => c.CoreLiveGimmickVerified), Is.True, "4개 공식 클래스 모두 실제 Core 기믹이 검증되어야 한다");
            Assert.That(cl01.Classes.All(c => !string.IsNullOrEmpty(c.CoreLiveGimmickEvidence)), Is.True);
        }

        // ---------- PM-F07: SAMPLE_CARD/더미 제거, 실제 Core H-BUDGET-01/H-SYNERGY-01 및 h_pay 동률 비열위 ----------

        [Test]
        public void Exec02_PmF07_StaticGatesUseRealCoreBudgetAndSynergyPathsAndHPayIncludesExactTie()
        {
            var report = DlHbeEvaluator.EvaluateAllStaticGates(_catalog, _sim);

            // 1. SAMPLE_CARD 더미 완전 제거 및 실제 Core 경로 검증
            Assert.That(report.HBudget01.TargetCardId, Is.Not.EqualTo("SAMPLE_CARD"));
            Assert.That(_catalog.OfficialCardIds.Contains(report.HBudget01.TargetCardId), Is.True);
            Assert.That(report.HBudget01.EvaluatedViaRealCorePaths, Is.True);
            Assert.That(report.HBudget01.AllowFrontiersByHorizon.Count, Is.GreaterThanOrEqualTo(3));
            Assert.That(report.HBudget01.BanFrontiersByHorizon.Count, Is.GreaterThanOrEqualTo(3));

            Assert.That(report.HSynergy01.EvaluatedViaRealCorePaths, Is.True);
            Assert.That(report.HSynergy01.IsDefined, Is.True, report.HSynergy01.UndefinedReason);
            Assert.That(_catalog.OfficialCardIds.Contains(report.HSynergy01.CardA), Is.True);
            Assert.That(_catalog.OfficialCardIds.Contains(report.HSynergy01.CardB), Is.True);

            // 2. h_pay 동률(비열위) 회수 인정 검증 (RD-21 §10: ban이 allow를 지배하지 않으면 회수)
            var tieCands = new[]
            {
                // h=1: ban이 allow를 엄격 지배 -> h_loss = 1
                new DlHbeBudgetCandidate("ban_h1", 1, true, false, new DlHbePerformanceVector(DlHbeOutcomeRank.Ongoing, 8, 0, 2, 1, 80), new DlHbeResourceVector(1, 1)),
                new DlHbeBudgetCandidate("allow_h1", 1, true, true, new DlHbePerformanceVector(DlHbeOutcomeRank.Ongoing, 5, 0, 2, 1, 80), new DlHbeResourceVector(2, 2)),
                // h=3: allow와 ban이 완전 동률 -> ban이 allow를 지배하지 않으므로 h_pay = 3 (비열위 회수!)
                new DlHbeBudgetCandidate("ban_h3", 3, true, false, new DlHbePerformanceVector(DlHbeOutcomeRank.Ongoing, 15, 1, 4, 1, 75), new DlHbeResourceVector(2, 2)),
                new DlHbeBudgetCandidate("allow_h3", 3, true, true, new DlHbePerformanceVector(DlHbeOutcomeRank.Ongoing, 15, 1, 4, 1, 75), new DlHbeResourceVector(2, 2))
            };
            var budTie = DlHbeEvaluator.EvaluateHBudget01("TIE_PAYBACK_TEST", 3, tieCands, isExhaustiveSearch: true, horizons: new[] { 1, 3, 5 });
            Assert.That(budTie.HLoss, Is.EqualTo(1));
            Assert.That(budTie.HPay, Is.EqualTo(3), "RD-21 §10: exact tie는 비열위(non-inferior)이므로 h_pay로 인정되어야 한다");
            Assert.That(budTie.PaybackStatus, Is.EqualTo(DlHbePaybackStatus.Recovered));
        }

        // ---------- PM-F08: H-FLOOR-01(40..400G, P6 88..376G, E3 HP/DPT), H-ECON-01, H-STAT-02, H-RELIC-01, H-CURSE-01 ----------

        [Test]
        public void Exec02_PmF08_ExactOfficialEconomyE3FloorStatsRelicHorizonN05AndStat02BaselineSeparation()
        {
            // 1. H-FLOOR-01: Core BattleRewardEconomy와 100% 일치하는 확정 골드·P6 상점 도착 골드·E3 HP/DPT
            var fl01 = DlHbeEvaluator.EvaluateHFloor01(_catalog);
            Assert.That(fl01.Floors.Select(f => f.FloorConfirmedBattleGold).ToArray(), Is.EqualTo(new[] { 40, 60, 80, 100, 120 }));
            Assert.That(fl01.Floors.Select(f => f.CumulativeGoldEstimate).ToArray(), Is.EqualTo(new[] { 40, 100, 180, 280, 400 }));
            Assert.That(fl01.Floors.Select(f => f.ShopArrivalGoldP6).ToArray(), Is.EqualTo(new int?[] { null, 88, 164, 260, 376 }));
            Assert.That(fl01.Floors.Select(f => f.BossHp).ToArray(), Is.EqualTo(new[] { 28, 35, 40, 46, 55 }));

            double[] expMeanHp = { 20.4, 42.6, 57.4, 70.6, 84.0 };
            double[] expMeanDpt = { 3.8, 10.8, 14.6, 17.0, 15.6 };
            for (int i = 0; i < 5; i++)
            {
                Assert.That(fl01.Floors[i].MeanEncounterHp, Is.EqualTo(expMeanHp[i]).Within(1e-9), $"Floor {i + 1} MeanEncounterHp");
                Assert.That(fl01.Floors[i].MeanInitDpt, Is.EqualTo(expMeanDpt[i]).Within(1e-9), $"Floor {i + 1} MeanInitDpt");
            }

            // 2. H-ECON-01: 45노드 상점 도착 구매 가능성 (F2 P6=88G -> 85G 가능, 90G 불가)
            var ec = DlHbeEvaluator.EvaluateHEcon01(88, 0, 85, 70, 80, 10, shopCardsCount: 0, shopRelicsCount: 1, shopBuffsCount: 1, shopRemovesCount: 0, catalog: _catalog);
            Assert.That(ec.Total45NodeConfirmedBattleGold, Is.EqualTo(400));
            Assert.That(ec.OfficialShopArrivals.Count, Is.EqualTo(4));
            var f2Shop = ec.OfficialShopArrivals.Single(s => s.Floor == 2);
            Assert.That(f2Shop.ArrivalGoldP6, Is.EqualTo(88));
            Assert.That(f2Shop.CanBuyRelicAndBuff85G, Is.True);
            Assert.That(f2Shop.CanBuyRelicAndRemove90G, Is.False);
            var f3Shop = ec.OfficialShopArrivals.Single(s => s.Floor == 3);
            Assert.That(f3Shop.ArrivalGoldP6, Is.EqualTo(164));
            Assert.That(f3Shop.CanBuyFullShop150G, Is.True);

            // 3. H-STAT-02: 실제 25종 / 실제 1층 적 5종 / 레거시 참고선 E(5,1) 3계층 분리
            var s02 = DlHbeEvaluator.EvaluateHStat02(_catalog);
            Assert.That(s02.RealEnemyDominanceAnomalies.All(a => a.Scope == "RealEnemies25"), Is.True);
            Assert.That(s02.RealFloor1EnemyDominance.All(a => a.Scope == "RealFloor1Enemies"), Is.True);
            Assert.That(s02.LegacyF1ReferenceDominance.All(a => a.Scope == "LegacyF1_E51_ATK5_DEF1_ReferenceOnly"), Is.True);

            // 4. H-RELIC-01: 획득 층 매개변수에 따른 RelicHorizon 감소 검증 (F1: 25전투/보스 20전투 vs F3: 15전투/보스 10전투)
            var relF1 = DlHbeEvaluator.EvaluateHRelic01(_catalog, acquisitionFloor: 1);
            var relF3 = DlHbeEvaluator.EvaluateHRelic01(_catalog, acquisitionFloor: 3);
            var n05F1 = relF1.Relics.Single(r => r.RelicId == "RD17-N05");
            var n05F3 = relF3.Relics.Single(r => r.RelicId == "RD17-N05");
            Assert.That(n05F1.EligibleOfficialCardCount, Is.GreaterThan(0));
            Assert.That(n05F1.DefaultCombatsRemaining, Is.EqualTo(25));
            Assert.That(n05F3.DefaultCombatsRemaining, Is.EqualTo(15));
            Assert.That(relF1.Relics.Single(r => r.RelicId == "RD17-B01").DefaultCombatsRemaining, Is.EqualTo(20));
            Assert.That(relF3.Relics.Single(r => r.RelicId == "RD17-B01").DefaultCombatsRemaining, Is.EqualTo(10));
        }

        // ---------- PM-F09: 결정적 JSON 완전성(통계 16항목 + DL-HBE 17산식·5Gate 전체) ----------

        [Test]
        public void Exec02_PmF09_CanonicalJsonContainsAllRequiredOfficialSectionsAndIsByteDeterministic()
        {
            var plan = OfficialSeedPlan.CreateGrid(
                "pm-f09-json", new[] { "NEC", "BEA" }, new[] { OfficialStrategyPolicyIds.Tempo }, new[] { 2026L },
                OfficialSimScope.SingleBattle, 1, OfficialSeedSetKind.TestOnly, isOfficialSeedSet: false);
            var runs = OfficialStatisticsRunner.ExecuteSeedPlan(plan, _sim);
            var statsReport = OfficialStatisticsEngine.Evaluate(new OfficialStatisticsEvaluationRequest
            {
                RequestId = "pm-f09-stats",
                Catalog = _catalog,
                SeedPlan = plan,
                Inputs = runs
            });

            string statsJson1 = OfficialStatisticsEngine.ToCanonicalJson(statsReport, includeNonDeterministicMetadata: false);
            string statsJson2 = OfficialStatisticsEngine.ToCanonicalJson(statsReport, includeNonDeterministicMetadata: false);
            Assert.That(statsJson1, Is.EqualTo(statsJson2));

            using (var doc = JsonDocument.Parse(statsJson1))
            {
                var root = doc.RootElement;
                string[] requiredStatsProps =
                {
                    "schemaVersion", "requestId", "contentFingerprint", "isOfficialLargeScaleMeasurement",
                    "includesHumanPlaytest", "population", "overallFullRunWinRate", "byClass", "byPolicy",
                    "byClassPolicy", "byScope", "byTerminationKind", "byFloor", "byBoss", "byCard",
                    "byRelic", "byTrap", "tcr1Summary", "cardSelectionDiversity", "strategyDiversity",
                    "startingRelicReport", "crnComparisons", "rd21Items16"
                };
                foreach (string prop in requiredStatsProps)
                    Assert.That(root.TryGetProperty(prop, out _), Is.True, "통계 JSON 필수 필드 누락: " + prop);
                Assert.That(root.GetProperty("rd21Items16").GetArrayLength(), Is.EqualTo(16));
                Assert.That(root.GetProperty("byTrap").GetArrayLength(), Is.EqualTo(10));
                Assert.That(root.GetProperty("byRelic").GetArrayLength(), Is.EqualTo(16));
                Assert.That(root.GetProperty("byFloor").GetArrayLength(), Is.EqualTo(5));
                Assert.That(root.GetProperty("byBoss").GetArrayLength(), Is.EqualTo(5));
            }

            var dlReport = DlHbeEvaluator.EvaluateAllStaticGates(_catalog, _sim);
            string dlJson1 = DlHbeEvaluator.ToCanonicalJson(dlReport);
            string dlJson2 = DlHbeEvaluator.ToCanonicalJson(dlReport);
            Assert.That(dlJson1, Is.EqualTo(dlJson2));

            using (var doc = JsonDocument.Parse(dlJson1))
            {
                var root = doc.RootElement;
                string[] requiredDlRootProps =
                {
                    "schemaVersion", "contentFingerprint", "isStaticEvaluation", "representsActualProductWinRate",
                    "formulaCount", "gateCount", "gates", "formulas"
                };
                foreach (string prop in requiredDlRootProps)
                    Assert.That(root.TryGetProperty(prop, out _), Is.True, "DL-HBE JSON 루트 필수 필드 누락: " + prop);
                Assert.That(root.GetProperty("formulaCount").GetInt32(), Is.EqualTo(17));
                Assert.That(root.GetProperty("gates").GetArrayLength(), Is.EqualTo(5));

                var formulasEl = root.GetProperty("formulas");
                string[] required17Formulas =
                {
                    "H-STAT-01", "H-STAT-02", "H-COMBAT-01", "H-EFFECT-01", "H-CLASS-01", "H-ENEMY-01",
                    "H-BOSS-01", "H-ENCOUNTER-01", "H-BUDGET-01", "H-SYNERGY-01", "H-SYNERGY-02",
                    "H-RELIC-01", "H-BUFF-01", "H-CURSE-01", "H-FLOOR-01", "H-ECON-01", "H-RUN-01"
                };
                foreach (string fid in required17Formulas)
                    Assert.That(formulasEl.TryGetProperty(fid, out _), Is.True, "DL-HBE JSON 공식 산식 누락: " + fid);
            }
        }

        // ---------- Core 무침습 불변량 검증 (Observer=null vs Observer=attached 100% 동일 결과·RNG) ----------

        [Test]
        public void Exec02_CoreObserverInvariance_AttachedObserverProducesBitIdenticalCoreStateAndRngAcrossAll4Classes()
        {
            var tempo = OfficialStrategyPolicies.CreateTempo(_catalog);
            string[] classes = { "BEA", "ELE", "HOL", "NEC" };

            foreach (string cls in classes)
            {
                var req = new OfficialSimRequest
                {
                    ClassId = cls,
                    Seed = 2026L,
                    Scope = OfficialSimScope.UpToFloor,
                    MaxFloor = 1,
                    RecordCommandTrace = true,
                    RecordBoundaryStates = true
                };

                var bare = _sim.Run(req, tempo);
                var observed = _sim.RunWithTelemetry(req, tempo, out var tel);

                var cmp = OfficialStateComparer.CompareSimResults(bare, observed, requireBoundaryStates: true);
                Assert.That(cmp.IsEquivalent, Is.True, cls + ": " + string.Join("; ", cmp.Differences));
                Assert.That(observed.FinalStateHash, Is.EqualTo(bare.FinalStateHash), cls + " FinalStateHash must be identical");
                Assert.That(observed.CommandTrace, Is.EqualTo(bare.CommandTrace), cls + " CommandTrace must be identical");
                Assert.That(observed.Battles.Count, Is.EqualTo(bare.Battles.Count), cls);
                for (int i = 0; i < bare.Battles.Count; i++)
                    Assert.That(observed.Battles[i].BattleRngConsumed, Is.EqualTo(bare.Battles[i].BattleRngConsumed), $"{cls} Battle[{i}] RNG consumed");
                Assert.That(tel.Battles.Count, Is.EqualTo(observed.Battles.Count), cls);
                Assert.That(tel.Battles.All(b => b.Tcr1Input.HasCompleteCounterfactuals), Is.True, cls);
            }
        }

        private sealed class VersionedTempoPolicy : IOfficialSimulationPolicy
        {
            private readonly IOfficialSimulationPolicy _inner;
            public string PolicyId => _inner.PolicyId;
            public string PolicyVersion { get; }
            public VersionedTempoPolicy(IOfficialSimulationPolicy inner, string version) { _inner = inner; PolicyVersion = version; }
            public void BeginRun(OfficialSimRunContext context) => _inner.BeginRun(context);
            public void BeginBattle(OfficialSimBattleContext context) => _inner.BeginBattle(context);
            public OfficialSimCommand SelectCommand(OfficialSimState state, IReadOnlyList<OfficialSimCommand> legalCommands) => _inner.SelectCommand(state, legalCommands);
        }
    }
}
