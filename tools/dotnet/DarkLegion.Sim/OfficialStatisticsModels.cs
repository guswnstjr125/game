using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>시드 집합의 공식 용도 구분 (IMP-063 §8).</summary>
    public enum OfficialSeedSetKind
    {
        Explore = 0,
        Holdout = 1,
        TestOnly = 2,
        OfficialValidation = 3
    }

    /// <summary>시간 측정 출처 및 성격 구분 (IMP-063 §15.1, FV-17).</summary>
    public enum OfficialTimeKind
    {
        Unmeasured = 0,
        SimulatorWallClock = 1,
        SimulatorBattleWallClock = 2,
        SimulatorNonBattleWallClock = 3,
        HumanPlayTime = 4,
        AiGuiPlayTime = 5
    }

    /// <summary>인간 플레이어 숙련도 구분 (REVISION-DESIGN-01 §6.4.4, PM-F04).</summary>
    public enum OfficialHumanSkillTier
    {
        Unknown = 0,
        NoviceUnder3Runs = 1,
        ExperiencedAtLeast3F5Clears = 2
    }

    /// <summary>실행 결과의 실행 주체·근거 유형 (자연 봇 vs 시험 대조군 vs 인간/GUI).</summary>
    public enum OfficialRunSourceKind
    {
        NaturalBotSimulation = 0,
        PreparedTestFixture = 1,
        HumanPlay = 2,
        AiGuiPlay = 3
    }

    /// <summary>개별 통계 지표의 측정 상태 구분 (PM-F04).</summary>
    public enum OfficialMetricStatus
    {
        Computed = 0,
        Unmeasured = 1,
        NotApplicable = 2,
        InvalidMeasurement = 3
    }

    /// <summary>고정 시드 계획의 개별 실행 항목 (IMP-063 §8, PM-F03).</summary>
    public sealed class OfficialSeedPlanEntry
    {
        public string ClassId { get; }
        public long Seed { get; }
        public string PolicyId { get; }
        public OfficialSimScope Scope { get; }
        public int MaxFloor { get; }
        public OfficialSeedSetKind SeedSetKind { get; }
        public bool IsOfficialSeedSet { get; }
        public string ComparisonGroup { get; }
        public string IntentLabel { get; }

        public OfficialSeedPlanEntry(
            string classId,
            long seed,
            string policyId,
            OfficialSimScope scope = OfficialSimScope.FullRun,
            int maxFloor = 5,
            OfficialSeedSetKind seedSetKind = OfficialSeedSetKind.TestOnly,
            bool isOfficialSeedSet = false,
            string comparisonGroup = "default",
            string intentLabel = null)
        {
            ClassId = classId ?? string.Empty;
            Seed = seed;
            PolicyId = policyId ?? string.Empty;
            Scope = scope;
            MaxFloor = maxFloor;
            SeedSetKind = seedSetKind;
            IsOfficialSeedSet = isOfficialSeedSet;
            ComparisonGroup = string.IsNullOrWhiteSpace(comparisonGroup) ? "default" : comparisonGroup;
            IntentLabel = intentLabel ?? string.Empty;
        }

        public string CanonicalKey =>
            string.Format(
                CultureInfo.InvariantCulture,
                "{0}|{1}|{2}|{3}|{4}|{5}|{6}",
                ComparisonGroup,
                ClassId,
                PolicyId,
                Seed,
                (int)Scope,
                MaxFloor,
                (int)SeedSetKind);
    }

    /// <summary>고정 시드 및 홀드아웃 계획과 중복·혼입·범위 밖 검증 결과 (IMP-063 §8, PM-F03).</summary>
    public sealed class OfficialSeedPlan
    {
        public const long OfficialReferenceTuneSeedStart = 1L;
        public const long OfficialReferenceTuneSeedEnd = 5000L;
        public const long OfficialReferenceHoldoutSeedStart = 1_000_001L;
        public const long OfficialReferenceHoldoutSeedEnd = 1_005_000L;

        private static readonly HashSet<string> OfficialClassSet = new HashSet<string>(new[] { "BEA", "ELE", "HOL", "NEC" }, StringComparer.Ordinal);

        public string PlanId { get; }
        public bool IsOfficialValidationPlan { get; }
        public string Note { get; }
        public IReadOnlyList<OfficialSeedPlanEntry> Entries { get; }
        public IReadOnlyList<long> ExploreSeeds { get; }
        public IReadOnlyList<long> HoldoutSeeds { get; }
        public IReadOnlyList<long> OverlappingExploreHoldoutSeeds { get; }
        public IReadOnlyList<string> DuplicateEntryKeys { get; }
        public IReadOnlyList<string> OutOfRangeOfficialSeeds { get; }
        public IReadOnlyList<string> InvalidClassOrPolicyEntries { get; }
        public bool IsValid =>
            OverlappingExploreHoldoutSeeds.Count == 0
            && DuplicateEntryKeys.Count == 0
            && OutOfRangeOfficialSeeds.Count == 0
            && InvalidClassOrPolicyEntries.Count == 0;

        public OfficialSeedPlan(
            string planId,
            IEnumerable<OfficialSeedPlanEntry> entries,
            bool isOfficialValidationPlan = false,
            string note = null)
        {
            PlanId = string.IsNullOrWhiteSpace(planId) ? "unnamed-plan" : planId;
            IsOfficialValidationPlan = isOfficialValidationPlan;
            Note = note ?? (isOfficialValidationPlan ? "official-validation-seed-plan" : "test-seed-plan");

            var list = (entries ?? Array.Empty<OfficialSeedPlanEntry>())
                .Where(e => e != null)
                .OrderBy(e => e.ComparisonGroup, StringComparer.Ordinal)
                .ThenBy(e => e.ClassId, StringComparer.Ordinal)
                .ThenBy(e => e.PolicyId, StringComparer.Ordinal)
                .ThenBy(e => e.Seed)
                .ThenBy(e => (int)e.Scope)
                .ThenBy(e => e.MaxFloor)
                .ThenBy(e => (int)e.SeedSetKind)
                .ToArray();

            Entries = Array.AsReadOnly(list);

            var explore = new SortedSet<long>();
            var holdout = new SortedSet<long>();
            var seenKeys = new HashSet<string>(StringComparer.Ordinal);
            var dupKeys = new SortedSet<string>(StringComparer.Ordinal);
            var outOfRange = new SortedSet<string>(StringComparer.Ordinal);
            var invalidMeta = new SortedSet<string>(StringComparer.Ordinal);

            foreach (var entry in list)
            {
                if (!seenKeys.Add(entry.CanonicalKey))
                    dupKeys.Add(entry.CanonicalKey);
                if (entry.SeedSetKind == OfficialSeedSetKind.Explore)
                    explore.Add(entry.Seed);
                else if (entry.SeedSetKind == OfficialSeedSetKind.Holdout)
                    holdout.Add(entry.Seed);

                if (isOfficialValidationPlan)
                {
                    if (!OfficialClassSet.Contains(entry.ClassId))
                        invalidMeta.Add("NON_OFFICIAL_CLASS:" + entry.ClassId);
                    if (!OfficialStrategyPolicies.IsOfficialStrategyPolicyId(entry.PolicyId))
                        invalidMeta.Add("NON_OFFICIAL_POLICY:" + entry.PolicyId);
                    if (entry.SeedSetKind == OfficialSeedSetKind.Explore
                        && (entry.Seed < OfficialReferenceTuneSeedStart || entry.Seed > OfficialReferenceTuneSeedEnd))
                        outOfRange.Add("EXPLORE_OUT_OF_RANGE:" + entry.Seed);
                    if ((entry.SeedSetKind == OfficialSeedSetKind.Holdout || entry.SeedSetKind == OfficialSeedSetKind.OfficialValidation)
                        && (entry.Seed < OfficialReferenceHoldoutSeedStart || entry.Seed > OfficialReferenceHoldoutSeedEnd))
                        outOfRange.Add("HOLDOUT_OUT_OF_RANGE:" + entry.Seed);
                    if (entry.SeedSetKind == OfficialSeedSetKind.TestOnly)
                        outOfRange.Add("TEST_ONLY_SEED_IN_OFFICIAL_PLAN:" + entry.Seed);
                }
            }

            var overlap = new SortedSet<long>(explore);
            overlap.IntersectWith(holdout);

            ExploreSeeds = Array.AsReadOnly(explore.ToArray());
            HoldoutSeeds = Array.AsReadOnly(holdout.ToArray());
            OverlappingExploreHoldoutSeeds = Array.AsReadOnly(overlap.ToArray());
            DuplicateEntryKeys = Array.AsReadOnly(dupKeys.ToArray());
            OutOfRangeOfficialSeeds = Array.AsReadOnly(outOfRange.ToArray());
            InvalidClassOrPolicyEntries = Array.AsReadOnly(invalidMeta.ToArray());
        }

        public static OfficialSeedPlan CreateGrid(
            string planId,
            IEnumerable<string> classIds,
            IEnumerable<string> policyIds,
            IEnumerable<long> seeds,
            OfficialSimScope scope,
            int maxFloor,
            OfficialSeedSetKind seedSetKind,
            bool isOfficialSeedSet = false,
            string comparisonGroup = "default",
            string note = null)
        {
            var entries = new List<OfficialSeedPlanEntry>();
            foreach (string cls in (classIds ?? Array.Empty<string>()))
            {
                foreach (string pol in (policyIds ?? Array.Empty<string>()))
                {
                    foreach (long seed in (seeds ?? Array.Empty<long>()))
                    {
                        entries.Add(new OfficialSeedPlanEntry(
                            cls, seed, pol, scope, maxFloor, seedSetKind, isOfficialSeedSet, comparisonGroup));
                    }
                }
            }
            return new OfficialSeedPlan(planId, entries, isOfficialSeedSet, note);
        }
    }

    /// <summary>비결정적 실행 시간 및 결정적 라운드·명령 수 분리 기록 (IMP-063 §15.1, §24, PM-F04).</summary>
    public sealed class OfficialExecutionTimingRecord
    {
        public OfficialTimeKind TimeKind { get; }
        public OfficialHumanSkillTier HumanSkillTier { get; }
        public double? TotalElapsedMs { get; }
        public double? BattleElapsedMs { get; }
        public double? NonBattleElapsedMs { get; }
        public int? TotalRounds { get; }
        public int? TotalCommands { get; }

        public OfficialExecutionTimingRecord(
            OfficialTimeKind timeKind,
            double? totalElapsedMs = null,
            double? battleElapsedMs = null,
            double? nonBattleElapsedMs = null,
            int? totalRounds = null,
            int? totalCommands = null,
            OfficialHumanSkillTier humanSkillTier = OfficialHumanSkillTier.Unknown)
        {
            TimeKind = timeKind;
            HumanSkillTier = humanSkillTier;
            TotalElapsedMs = totalElapsedMs;
            BattleElapsedMs = battleElapsedMs;
            NonBattleElapsedMs = nonBattleElapsedMs;
            TotalRounds = totalRounds;
            TotalCommands = totalCommands;
        }
    }

    /// <summary>실제 인간 플레이 및 재미 평가 관측 1건 (PM-F04, RD-21 §20.3 M16).</summary>
    public sealed class OfficialHumanPlayObservation
    {
        public string SessionId { get; }
        public string ClassId { get; }
        public OfficialHumanSkillTier SkillTier { get; }
        public double ActiveBattleTimeMs { get; }
        public double ActiveNonBattleTimeMs { get; }
        public bool ClearedFloor5 { get; }
        public bool ReachedFloor1Boss { get; }
        public string FunEvaluationSummary { get; }

        public OfficialHumanPlayObservation(
            string sessionId,
            string classId,
            OfficialHumanSkillTier skillTier,
            double activeBattleTimeMs,
            double activeNonBattleTimeMs,
            bool clearedFloor5,
            bool reachedFloor1Boss,
            string funEvaluationSummary = null)
        {
            SessionId = sessionId ?? string.Empty;
            ClassId = classId ?? string.Empty;
            SkillTier = skillTier;
            ActiveBattleTimeMs = activeBattleTimeMs;
            ActiveNonBattleTimeMs = activeNonBattleTimeMs;
            ClearedFloor5 = clearedFloor5;
            ReachedFloor1Boss = reachedFloor1Boss;
            FunEvaluationSummary = funEvaluationSummary ?? string.Empty;
        }
    }

    /// <summary>카드 제시·선택 가능·선택·획득 관측 1건 (IMP-063 §11, PM-F04).</summary>
    public sealed class OfficialCardOfferObservation
    {
        public string CardId { get; }
        public bool WasEligible { get; }
        public bool WasPicked { get; }
        public bool WasAcquired { get; }
        public string SourceContext { get; }

        public OfficialCardOfferObservation(
            string cardId,
            bool wasEligible,
            bool wasPicked,
            bool wasAcquired,
            string sourceContext = null)
        {
            CardId = cardId ?? string.Empty;
            WasEligible = wasEligible;
            WasPicked = wasPicked;
            WasAcquired = wasAcquired;
            SourceContext = sourceContext ?? string.Empty;
        }
    }

    /// <summary>
    /// IMP-061A L01~L03 소비자 계약에 따라 원본 요청·정책·카탈로그·결과·비침습 텔레메트리를 함께 보존하는 통계 입력 봉투.
    /// </summary>
    public sealed class OfficialValidatedRunInput
    {
        public string RunTag { get; }
        public OfficialSimResult Result { get; }
        public OfficialSimRequest RunRequest { get; }
        public OfficialBattleSimRequest BattleRequest { get; }
        public IOfficialSimulationPolicy Policy { get; }
        public OfficialProductCatalog Catalog { get; }
        public OfficialSeedSetKind SeedSetKind { get; }
        public bool IsOfficialSeedSet { get; }
        public OfficialRunSourceKind SourceKind { get; }
        public string ComparisonGroup { get; }
        public OfficialExecutionTimingRecord Timing { get; }
        public IReadOnlyList<OfficialCardOfferObservation> CardOffers { get; }
        public IReadOnlyList<Tcr1BattleInput> Tcr1BattleInputs { get; }
        public Tcr1RunStrategyContext RunStrategyContext { get; }
        public OfficialRunTelemetry Telemetry { get; }
        public int ExpectedAutoAttackStepLimit { get; }

        public bool HasOriginalRequest => RunRequest != null || BattleRequest != null;

        public OfficialValidatedRunInput(
            OfficialSimResult result,
            OfficialSimRequest runRequest,
            IOfficialSimulationPolicy policy,
            OfficialProductCatalog catalog,
            OfficialSeedSetKind seedSetKind = OfficialSeedSetKind.TestOnly,
            bool isOfficialSeedSet = false,
            OfficialRunSourceKind sourceKind = OfficialRunSourceKind.NaturalBotSimulation,
            string comparisonGroup = "default",
            OfficialExecutionTimingRecord timing = null,
            IEnumerable<OfficialCardOfferObservation> cardOffers = null,
            IEnumerable<Tcr1BattleInput> tcr1BattleInputs = null,
            string runTag = null,
            OfficialRunTelemetry telemetry = null,
            Tcr1RunStrategyContext runStrategyContext = null,
            int? expectedAutoAttackStepLimit = null)
        {
            Result = result;
            RunRequest = runRequest;
            BattleRequest = null;
            Policy = policy;
            Catalog = catalog;
            SeedSetKind = seedSetKind;
            IsOfficialSeedSet = isOfficialSeedSet;
            SourceKind = sourceKind;
            ComparisonGroup = string.IsNullOrWhiteSpace(comparisonGroup) ? "default" : comparisonGroup;
            Timing = timing;
            Telemetry = telemetry;
            CardOffers = OfficialSimFreeze.List(cardOffers ?? (telemetry != null ? telemetry.CardOffers : null));
            Tcr1BattleInputs = OfficialSimFreeze.List(
                tcr1BattleInputs ?? (telemetry != null ? telemetry.Battles.Select(b => b.Tcr1Input) : null));
            RunStrategyContext = runStrategyContext ?? telemetry?.RunStrategyContext;
            RunTag = runTag ?? string.Empty;
            ExpectedAutoAttackStepLimit = expectedAutoAttackStepLimit ?? OfficialBattleSessionAdapter.AutoAttackStepSafetyLimit;
        }

        public OfficialValidatedRunInput(
            OfficialSimResult result,
            OfficialBattleSimRequest battleRequest,
            IOfficialSimulationPolicy policy,
            OfficialProductCatalog catalog,
            OfficialSeedSetKind seedSetKind = OfficialSeedSetKind.TestOnly,
            bool isOfficialSeedSet = false,
            OfficialRunSourceKind sourceKind = OfficialRunSourceKind.NaturalBotSimulation,
            string comparisonGroup = "default",
            OfficialExecutionTimingRecord timing = null,
            IEnumerable<OfficialCardOfferObservation> cardOffers = null,
            IEnumerable<Tcr1BattleInput> tcr1BattleInputs = null,
            string runTag = null,
            OfficialRunTelemetry telemetry = null,
            Tcr1RunStrategyContext runStrategyContext = null,
            int? expectedAutoAttackStepLimit = null)
        {
            Result = result;
            RunRequest = null;
            BattleRequest = battleRequest;
            Policy = policy;
            Catalog = catalog;
            SeedSetKind = seedSetKind;
            IsOfficialSeedSet = isOfficialSeedSet;
            SourceKind = sourceKind;
            ComparisonGroup = string.IsNullOrWhiteSpace(comparisonGroup) ? "default" : comparisonGroup;
            Timing = timing;
            Telemetry = telemetry;
            CardOffers = OfficialSimFreeze.List(cardOffers ?? (telemetry != null ? telemetry.CardOffers : null));
            Tcr1BattleInputs = OfficialSimFreeze.List(
                tcr1BattleInputs ?? (telemetry != null ? telemetry.Battles.Select(b => b.Tcr1Input) : null));
            RunStrategyContext = runStrategyContext ?? telemetry?.RunStrategyContext;
            RunTag = runTag ?? string.Empty;
            ExpectedAutoAttackStepLimit = expectedAutoAttackStepLimit ?? OfficialBattleSessionAdapter.AutoAttackStepSafetyLimit;
        }
    }

    /// <summary>단일 입력에 대한 IMP-061A L01~L03 소비자 검증 결과 (IMP-063 §6).</summary>
    public sealed class OfficialConsumerValidationReport
    {
        public bool HasOriginalRequest { get; }
        public OfficialSimValidationResult GeneralValidation { get; }
        public OfficialRecordValidationResult RequestValidation { get; }
        public OfficialSimUsageKind EffectiveUsageKind { get; }
        public bool IsAcceptedForOfficialStats { get; }
        public bool IsFullRunEligible { get; }
        public bool IsFullRunVictory { get; }
        public bool IsStandaloneBattleVictory { get; }
        public IReadOnlyList<string> RejectionReasons { get; }
        public string L02PolicyNote => "AutoAttackBlockAfter is excluded as an independent authoritative metric (IMP-061A L02).";
        public string L03PolicyNote => "SourceContentHash is used strictly for record corruption detection, not cryptographic security authentication (IMP-061A L03).";

        public OfficialConsumerValidationReport(
            bool hasOriginalRequest,
            OfficialSimValidationResult generalValidation,
            OfficialRecordValidationResult requestValidation,
            OfficialSimUsageKind effectiveUsageKind,
            bool isAcceptedForOfficialStats,
            bool isFullRunEligible,
            bool isFullRunVictory,
            bool isStandaloneBattleVictory,
            IEnumerable<string> rejectionReasons)
        {
            HasOriginalRequest = hasOriginalRequest;
            GeneralValidation = generalValidation;
            RequestValidation = requestValidation;
            EffectiveUsageKind = effectiveUsageKind;
            IsAcceptedForOfficialStats = isAcceptedForOfficialStats;
            IsFullRunEligible = isFullRunEligible;
            IsFullRunVictory = isFullRunVictory;
            IsStandaloneBattleVictory = isStandaloneBattleVictory;
            RejectionReasons = OfficialSimFreeze.List(rejectionReasons);
        }
    }

    /// <summary>모집단 및 분모 16종 + 미계획/Fixture/45노드 완료 분리 공개 요약 (IMP-063 §7.2~§7.3, PM-F03, PM-F04).</summary>
    public sealed class OfficialPopulationSummary
    {
        public int RequestedRuns { get; }
        public int ExecutedRuns { get; }
        public int ValidResults { get; }
        public int EligibleFullRuns { get; }
        public int FullRun45NodeCompletedRuns { get; }
        public int Wins { get; }
        public int Defeats { get; }
        public int Forfeits { get; }
        public int ScopedRuns { get; }
        public int StandaloneBattles { get; }
        public int TechnicalIncompletions { get; }
        public int Errors { get; }
        public int IllegalCommands { get; }
        public int Rejected { get; }
        public int MissingResults { get; }
        public int DuplicateResults { get; }
        public int UnplannedResults { get; }
        public int FixtureExcludedRuns { get; }
        public int Tcr1InvalidatedRuns { get; }
        public IReadOnlyDictionary<string, int> PerMetricDenominators { get; }

        public int MutuallyExclusiveClassificationTotal =>
            EligibleFullRuns + ScopedRuns + StandaloneBattles + TechnicalIncompletions
            + Errors + IllegalCommands + Rejected + Tcr1InvalidatedRuns + FixtureExcludedRuns;

        public double? ErrorRate => ExecutedRuns > 0
            ? (double)(Errors + IllegalCommands + Rejected + Tcr1InvalidatedRuns) / ExecutedRuns
            : (double?)null;

        public double? FullRun45NodeCompletionRate => EligibleFullRuns > 0
            ? (double)FullRun45NodeCompletedRuns / EligibleFullRuns
            : (double?)null;

        public bool IsMeasurementValid { get; }
        public IReadOnlyList<string> MeasurementInvalidationReasons { get; }

        public OfficialPopulationSummary(
            int requestedRuns,
            int executedRuns,
            int validResults,
            int eligibleFullRuns,
            int fullRun45NodeCompletedRuns,
            int wins,
            int defeats,
            int forfeits,
            int scopedRuns,
            int standaloneBattles,
            int technicalIncompletions,
            int errors,
            int illegalCommands,
            int rejected,
            int missingResults,
            int duplicateResults,
            int unplannedResults,
            int fixtureExcludedRuns,
            int tcr1InvalidatedRuns,
            IReadOnlyDictionary<string, int> perMetricDenominators,
            bool isMeasurementValid,
            IEnumerable<string> invalidationReasons)
        {
            RequestedRuns = requestedRuns;
            ExecutedRuns = executedRuns;
            ValidResults = validResults;
            EligibleFullRuns = eligibleFullRuns;
            FullRun45NodeCompletedRuns = fullRun45NodeCompletedRuns;
            Wins = wins;
            Defeats = defeats;
            Forfeits = forfeits;
            ScopedRuns = scopedRuns;
            StandaloneBattles = standaloneBattles;
            TechnicalIncompletions = technicalIncompletions;
            Errors = errors;
            IllegalCommands = illegalCommands;
            Rejected = rejected;
            MissingResults = missingResults;
            DuplicateResults = duplicateResults;
            UnplannedResults = unplannedResults;
            FixtureExcludedRuns = fixtureExcludedRuns;
            Tcr1InvalidatedRuns = tcr1InvalidatedRuns;

            var sortedDenoms = new SortedDictionary<string, int>(StringComparer.Ordinal);
            if (perMetricDenominators != null)
            {
                foreach (var kv in perMetricDenominators)
                    sortedDenoms[kv.Key] = kv.Value;
            }
            PerMetricDenominators = new ReadOnlyDictionary<string, int>(sortedDenoms);
            IsMeasurementValid = isMeasurementValid;
            MeasurementInvalidationReasons = OfficialSimFreeze.List(invalidationReasons);
        }
    }

    /// <summary>Wilson 95% 신뢰구간 계산 결과 (IMP-063 §10).</summary>
    public sealed class WilsonInterval
    {
        public const double Z95 = 1.959963984540054;

        public int Wins { get; }
        public int Trials { get; }
        public double Z { get; }
        public bool IsComputable { get; }
        public string UncomputableReason { get; }
        public double? RawRate { get; }
        public double? RawCenter { get; }
        public double? RawHalfWidth { get; }
        public double? RawLower { get; }
        public double? RawUpper { get; }
        public double? DisplayRatePercent { get; }
        public double? DisplayLowerPercent { get; }
        public double? DisplayUpperPercent { get; }

        public WilsonInterval(
            int wins,
            int trials,
            double z,
            bool isComputable,
            string uncomputableReason,
            double? rawRate,
            double? rawCenter,
            double? rawHalfWidth,
            double? rawLower,
            double? rawUpper)
        {
            Wins = wins;
            Trials = trials;
            Z = z;
            IsComputable = isComputable;
            UncomputableReason = uncomputableReason;
            RawRate = rawRate;
            RawCenter = rawCenter;
            RawHalfWidth = rawHalfWidth;
            RawLower = rawLower;
            RawUpper = rawUpper;
            DisplayRatePercent = rawRate.HasValue ? Math.Round(rawRate.Value * 100.0, 2, MidpointRounding.AwayFromZero) : (double?)null;
            DisplayLowerPercent = rawLower.HasValue ? Math.Round(rawLower.Value * 100.0, 2, MidpointRounding.AwayFromZero) : (double?)null;
            DisplayUpperPercent = rawUpper.HasValue ? Math.Round(rawUpper.Value * 100.0, 2, MidpointRounding.AwayFromZero) : (double?)null;
        }
    }

    /// <summary>CRN 대응 쌍 1건 (IMP-063 §9).</summary>
    public sealed class CrnPairObservation
    {
        public long Seed { get; }
        public string ClassId { get; }
        public string PolicyId { get; }
        public double ValueA { get; }
        public double ValueB { get; }
        public double Difference => ValueA - ValueB;

        public CrnPairObservation(long seed, string classId, string policyId, double valueA, double valueB)
        {
            Seed = seed;
            ClassId = classId ?? string.Empty;
            PolicyId = policyId ?? string.Empty;
            ValueA = valueA;
            ValueB = valueB;
        }
    }

    /// <summary>CRN 쌍대 비교 결과 (RD-21 §20.2, H-RUN-01, IMP-063 §9, PM-F03).</summary>
    public sealed class CrnComparisonReport
    {
        public string MetricName { get; }
        public string SampleUnit { get; }
        public string GroupALabel { get; }
        public string GroupBLabel { get; }
        public string IntendedDeltaDescription { get; }
        public int ValidPairCount { get; }
        public int MissingPairCount { get; }
        public int DuplicatePairCount { get; }
        public int IneligibleResultCount { get; }
        public int UncomparableSettingDriftCount { get; }
        public bool IsMeanComputable { get; }
        public bool IsSeComputable { get; }
        public double? MeanDifference { get; }
        public double? SampleStdDev { get; }
        public double? StandardError { get; }
        public string UncomputableReason { get; }
        public IReadOnlyList<CrnPairObservation> Pairs { get; }
        public IReadOnlyList<string> Diagnostics { get; }

        public CrnComparisonReport(
            string metricName,
            string sampleUnit,
            string groupALabel,
            string groupBLabel,
            string intendedDeltaDescription,
            int validPairCount,
            int missingPairCount,
            int duplicatePairCount,
            int ineligibleResultCount,
            int uncomparableSettingDriftCount,
            bool isMeanComputable,
            bool isSeComputable,
            double? meanDifference,
            double? sampleStdDev,
            double? standardError,
            string uncomputableReason,
            IEnumerable<CrnPairObservation> pairs,
            IEnumerable<string> diagnostics)
        {
            MetricName = metricName ?? string.Empty;
            SampleUnit = sampleUnit ?? string.Empty;
            GroupALabel = groupALabel ?? string.Empty;
            GroupBLabel = groupBLabel ?? string.Empty;
            IntendedDeltaDescription = intendedDeltaDescription ?? string.Empty;
            ValidPairCount = validPairCount;
            MissingPairCount = missingPairCount;
            DuplicatePairCount = duplicatePairCount;
            IneligibleResultCount = ineligibleResultCount;
            UncomparableSettingDriftCount = uncomparableSettingDriftCount;
            IsMeanComputable = isMeanComputable;
            IsSeComputable = isSeComputable;
            MeanDifference = meanDifference;
            SampleStdDev = sampleStdDev;
            StandardError = standardError;
            UncomputableReason = uncomputableReason;
            Pairs = OfficialSimFreeze.List(pairs);
            Diagnostics = OfficialSimFreeze.List(diagnostics);
        }
    }

    /// <summary>공식 카드별 제시·선택·실제 획득(경로별/제거 포함)·사용 및 관찰 기반 ΔWinRate 통계 (IMP-063 §11, PM-F04-R).</summary>
    public sealed class CardContributionStat
    {
        public string CardId { get; }
        public int OfferedCount { get; }
        public int EligibleOfferCount { get; }
        public int PickedCount { get; }
        public int AcquiredCount { get; }
        public int RewardAcquiredCount { get; }
        public int ShopAcquiredCount { get; }
        public int EventAcquiredCount { get; }
        public int RemovedAfterAcquisitionCount { get; }
        public int EndDeckCopyCount { get; }
        public int EverAcquiredRunCount { get; }
        public int EverAcquiredWinCount { get; }
        public int OwnedRunCount { get; }
        public int OwnedWinCount { get; }
        public int NotOwnedRunCount { get; }
        public int NotOwnedWinCount { get; }
        public int PlayedCount { get; }
        public bool IsPickRateComputable => EligibleOfferCount > 0;
        public double? PickRate => EligibleOfferCount > 0 ? (double)PickedCount / EligibleOfferCount : (double?)null;
        public bool IsPlayRateComputable => OwnedRunCount > 0;
        public double? PlayRatePerOwnedRun => OwnedRunCount > 0 ? (double)PlayedCount / OwnedRunCount : (double?)null;
        public double? OwnedWinRate => OwnedRunCount > 0 ? (double)OwnedWinCount / OwnedRunCount : (double?)null;
        public double? NotOwnedWinRate => NotOwnedRunCount > 0 ? (double)NotOwnedWinCount / NotOwnedRunCount : (double?)null;
        public double? EverAcquiredWinRate => EverAcquiredRunCount > 0 ? (double)EverAcquiredWinCount / EverAcquiredRunCount : (double?)null;
        public bool IsObservationalDeltaComputable => OwnedRunCount > 0 && NotOwnedRunCount > 0;
        public double? ObservationalDeltaWinRate =>
            IsObservationalDeltaComputable ? OwnedWinRate.Value - NotOwnedWinRate.Value : (double?)null;
        public string InferenceKind => "ObservationalOwnedVsNotOwned_NotCounterfactualCausal";
        public string UncomputableReason { get; }

        public CardContributionStat(
            string cardId,
            int offeredCount,
            int eligibleOfferCount,
            int pickedCount,
            int acquiredCount,
            int ownedRunCount,
            int ownedWinCount,
            int notOwnedRunCount,
            int notOwnedWinCount,
            int playedCount,
            string uncomputableReason,
            int rewardAcquiredCount = 0,
            int shopAcquiredCount = 0,
            int eventAcquiredCount = 0,
            int removedAfterAcquisitionCount = 0,
            int endDeckCopyCount = 0,
            int everAcquiredRunCount = 0,
            int everAcquiredWinCount = 0)
        {
            CardId = cardId ?? string.Empty;
            OfferedCount = offeredCount;
            EligibleOfferCount = eligibleOfferCount;
            PickedCount = pickedCount;
            AcquiredCount = acquiredCount;
            RewardAcquiredCount = rewardAcquiredCount;
            ShopAcquiredCount = shopAcquiredCount;
            EventAcquiredCount = eventAcquiredCount;
            RemovedAfterAcquisitionCount = removedAfterAcquisitionCount;
            EndDeckCopyCount = endDeckCopyCount;
            EverAcquiredRunCount = everAcquiredRunCount;
            EverAcquiredWinCount = everAcquiredWinCount;
            OwnedRunCount = ownedRunCount;
            OwnedWinCount = ownedWinCount;
            NotOwnedRunCount = notOwnedRunCount;
            NotOwnedWinCount = notOwnedWinCount;
            PlayedCount = playedCount;
            UncomputableReason = uncomputableReason;
        }
    }

    /// <summary>정규화 Shannon Entropy 및 HHI 다양성 지표 (RD-21 §20.2, IMP-063 §12).</summary>
    public sealed class DiversityMetrics
    {
        public const double OfficialLowEntropyAlertThreshold = 0.70;

        public string ScopeLabel { get; }
        public int CategoryCountK { get; }
        public int TotalObservations { get; }
        public int UnclassifiedCount { get; }
        public double? ProbabilitySum { get; }
        public bool IsEntropyComputable { get; }
        public bool IsHhiComputable { get; }
        public double? NormalizedEntropy { get; }
        public double? Hhi { get; }
        public bool LowEntropyAlert => IsEntropyComputable && NormalizedEntropy.Value < OfficialLowEntropyAlertThreshold;
        public string HhiSpikeNote => "HHI spike monitoring uses baseline comparison; no invented fixed HHI threshold.";
        public string UncomputableReason { get; }
        public IReadOnlyDictionary<string, double> CategoryProbabilities { get; }

        public DiversityMetrics(
            string scopeLabel,
            int categoryCountK,
            int totalObservations,
            int unclassifiedCount,
            double? probabilitySum,
            bool isEntropyComputable,
            bool isHhiComputable,
            double? normalizedEntropy,
            double? hhi,
            string uncomputableReason,
            IReadOnlyDictionary<string, double> categoryProbabilities)
        {
            ScopeLabel = scopeLabel ?? string.Empty;
            CategoryCountK = categoryCountK;
            TotalObservations = totalObservations;
            UnclassifiedCount = unclassifiedCount;
            ProbabilitySum = probabilitySum;
            IsEntropyComputable = isEntropyComputable;
            IsHhiComputable = isHhiComputable;
            NormalizedEntropy = normalizedEntropy;
            Hhi = hhi;
            UncomputableReason = uncomputableReason;

            var sortedProbs = new SortedDictionary<string, double>(StringComparer.Ordinal);
            if (categoryProbabilities != null)
            {
                foreach (var kv in categoryProbabilities)
                    sortedProbs[kv.Key] = kv.Value;
            }
            CategoryProbabilities = new ReadOnlyDictionary<string, double>(sortedProbs);
        }
    }

    /// <summary>동일 시드 대응 시작 유물 실험 관측 1건 (G0/G1/G2, PM-F05).</summary>
    public sealed class StartingRelicPairedSeedObservation
    {
        public long Seed { get; }
        public string ClassId { get; }
        public string PolicyId { get; }
        public string ContentFingerprint { get; }
        public bool G0Won { get; }
        public bool G1Won { get; }
        public bool G2Won { get; }
        public double? G0Rounds { get; }
        public double? G2Rounds { get; }
        /// <summary>각 군의 실제 실행 근거. 없으면 이 쌍은 점추정에만 쓰고 최종 판정에는 쓰지 못한다 (EXEC-03 PM-F05).</summary>
        public StartingRelicArmEvidence G0Evidence { get; }
        public StartingRelicArmEvidence G1Evidence { get; }
        public StartingRelicArmEvidence G2Evidence { get; }

        /// <summary>실제 실행 3건에서 관측을 만든다. 승패와 라운드를 손으로 적지 않는다.</summary>
        public static StartingRelicPairedSeedObservation FromRuns(OfficialValidatedRunInput g0, OfficialValidatedRunInput g1, OfficialValidatedRunInput g2)
        {
            var e0 = StartingRelicArmEvidence.From(g0);
            var e1 = StartingRelicArmEvidence.From(g1);
            var e2 = StartingRelicArmEvidence.From(g2);
            if (e0 == null || e1 == null || e2 == null) throw new ArgumentException("three executed runs are required");
            return new StartingRelicPairedSeedObservation(e2.Seed, e2.ClassId, e2.PolicyId, e2.ContentFingerprint, e0.Won, e1.Won, e2.Won,
                g0.Result.Battles.Sum(b => b.Turns), g2.Result.Battles.Sum(b => b.Turns), e0, e1, e2);
        }

        public StartingRelicPairedSeedObservation(
            long seed,
            string classId,
            string policyId,
            string contentFingerprint,
            bool g0Won,
            bool g1Won,
            bool g2Won,
            double? g0Rounds = null,
            double? g2Rounds = null,
            StartingRelicArmEvidence g0Evidence = null,
            StartingRelicArmEvidence g1Evidence = null,
            StartingRelicArmEvidence g2Evidence = null)
        {
            G0Evidence = g0Evidence;
            G1Evidence = g1Evidence;
            G2Evidence = g2Evidence;
            Seed = seed;
            ClassId = classId ?? string.Empty;
            PolicyId = policyId ?? string.Empty;
            ContentFingerprint = contentFingerprint ?? string.Empty;
            G0Won = g0Won;
            G1Won = g1Won;
            G2Won = g2Won;
            G0Rounds = g0Rounds;
            G2Rounds = g2Rounds;
        }
    }

    /// <summary>시작 유물 기여도 클래스별 요약 관측(점추정 전용 — 신뢰구간 검증 대체 불가, PM-F05).</summary>
    public sealed class StartingRelicClassObservation
    {
        public string ClassId { get; }
        public int WinsG0 { get; }
        public int TrialsG0 { get; }
        public int WinsG1 { get; }
        public int TrialsG1 { get; }
        public int WinsG2 { get; }
        public int TrialsG2 { get; }
        public double? AuxiliaryRoundReductionG2VsG0 { get; }

        public StartingRelicClassObservation(
            string classId,
            int winsG0, int trialsG0,
            int winsG1, int trialsG1,
            int winsG2, int trialsG2,
            double? auxiliaryRoundReductionG2VsG0 = null)
        {
            ClassId = classId ?? string.Empty;
            WinsG0 = winsG0;
            TrialsG0 = trialsG0;
            WinsG1 = winsG1;
            TrialsG1 = trialsG1;
            WinsG2 = winsG2;
            TrialsG2 = trialsG2;
            AuxiliaryRoundReductionG2VsG0 = auxiliaryRoundReductionG2VsG0;
        }
    }

    /// <summary>시작 유물 기여도 클래스별 산출 지표 + G2-G0 및 G2-G1 대응 신뢰구간 (PM-F05).</summary>
    public sealed class StartingRelicClassResult
    {
        public string ClassId { get; }
        public WilsonInterval WilsonG0 { get; }
        public WilsonInterval WilsonG1 { get; }
        public WilsonInterval WilsonG2 { get; }
        public double? WinRateG0 => WilsonG0.RawRate;
        public double? WinRateG1 => WilsonG1.RawRate;
        public double? WinRateG2 => WilsonG2.RawRate;
        public double? DeltaWG2MinusG0 { get; }
        public double? DeltaWG2MinusG0Se { get; }
        public double? DeltaWG2MinusG0CiLower { get; }
        public double? DeltaWG2MinusG0CiUpper { get; }
        public double? DeltaWG2MinusG1 { get; }
        public double? DeltaWG2MinusG1Se { get; }
        public double? DeltaWG2MinusG1CiLower { get; }
        public double? DeltaWG2MinusG1CiUpper { get; }
        public double? RelativePercent { get; }
        public double? RelativeCiLower { get; }
        public double? RelativeCiUpper { get; }
        public bool IsPositiveDeltaW => DeltaWG2MinusG0.HasValue && DeltaWG2MinusG0.Value > 0.0;
        public bool MeetsRelative90To110 { get; }
        public bool MeetsRelative90To110WithCi { get; }
        public double? AuxiliaryRoundReductionG2VsG0 { get; }

        public StartingRelicClassResult(
            string classId,
            WilsonInterval wilsonG0,
            WilsonInterval wilsonG1,
            WilsonInterval wilsonG2,
            double? deltaWG2MinusG0,
            double? deltaWG2MinusG1,
            double? relativePercent,
            double? auxiliaryRoundReductionG2VsG0,
            bool? meetsRelative90To110Override = null,
            double? deltaWG2MinusG0Se = null,
            double? deltaWG2MinusG0CiLower = null,
            double? deltaWG2MinusG0CiUpper = null,
            double? deltaWG2MinusG1Se = null,
            double? deltaWG2MinusG1CiLower = null,
            double? deltaWG2MinusG1CiUpper = null,
            double? relativeCiLower = null,
            double? relativeCiUpper = null,
            bool meetsRelative90To110WithCi = false)
        {
            ClassId = classId;
            WilsonG0 = wilsonG0;
            WilsonG1 = wilsonG1;
            WilsonG2 = wilsonG2;
            DeltaWG2MinusG0 = deltaWG2MinusG0;
            DeltaWG2MinusG0Se = deltaWG2MinusG0Se;
            DeltaWG2MinusG0CiLower = deltaWG2MinusG0CiLower;
            DeltaWG2MinusG0CiUpper = deltaWG2MinusG0CiUpper;
            DeltaWG2MinusG1 = deltaWG2MinusG1;
            DeltaWG2MinusG1Se = deltaWG2MinusG1Se;
            DeltaWG2MinusG1CiLower = deltaWG2MinusG1CiLower;
            DeltaWG2MinusG1CiUpper = deltaWG2MinusG1CiUpper;
            RelativePercent = relativePercent;
            RelativeCiLower = relativeCiLower;
            RelativeCiUpper = relativeCiUpper;
            AuxiliaryRoundReductionG2VsG0 = auxiliaryRoundReductionG2VsG0;
            MeetsRelative90To110 = meetsRelative90To110Override
                ?? (relativePercent.HasValue && relativePercent.Value >= 90.0 && relativePercent.Value <= 110.0);
            MeetsRelative90To110WithCi = meetsRelative90To110WithCi;
        }
    }

    /// <summary>시작 유물 기여도 전체 평가 보고 (PM-F05).</summary>
    public sealed class StartingRelicContributionReport
    {
        public const int RecommendedOfficialFullRuns = 60_000;
        public const double OfficialRelativeMinPercent = 90.0;
        public const double OfficialRelativeMaxPercent = 110.0;
        public const double OfficialMaxRatio = 1.22;

        public IReadOnlyList<StartingRelicClassResult> Classes { get; }
        public bool HasExact4OfficialClasses { get; }
        public bool IsPairedExperiment { get; }
        public int PairedSeedCount { get; }
        public double? MeanDeltaW { get; }
        public double? RatioMaxOverMin { get; }
        public double? RatioCiLower { get; }
        public double? RatioCiUpper { get; }
        public bool HasNonPositiveDeltaW { get; }
        public bool IsRatioComputable { get; }
        public bool MeetsRelativeRangePointEstimate { get; }
        public bool MeetsRatioPointEstimate { get; }
        public bool MeetsBothPointEstimateCriteria => HasExact4OfficialClasses && MeetsRelativeRangePointEstimate && MeetsRatioPointEstimate;
        /// <summary>지금 표본의 95% 구간이 두 조건 안에 드는지. 최종 판정이 아니다.</summary>
        public bool IsProvisionalCiSatisfied { get; }
        /// <summary>공식 최종 판정. <see cref="FinalVerdictBlockers"/>가 하나라도 있으면 false다.</summary>
        public bool IsOfficialConfidenceIntervalVerdictSatisfied { get; }
        public IReadOnlyList<string> FinalVerdictBlockers { get; }
        public string Status { get; }
        public string SampleContractNote => "Official recommendation: 4 classes x 3 policies x 5,000 runs = 60,000 runs; 2-stage paired measurement for CI verdict (RD-21 §20.2, FIX-B10/16/18).";
        public IReadOnlyList<string> Notes { get; }

        public StartingRelicContributionReport(
            IEnumerable<StartingRelicClassResult> classes,
            bool hasExact4OfficialClasses,
            bool isPairedExperiment,
            int pairedSeedCount,
            double? meanDeltaW,
            double? ratioMaxOverMin,
            double? ratioCiLower,
            double? ratioCiUpper,
            bool hasNonPositiveDeltaW,
            bool isRatioComputable,
            bool meetsRelativeRangePointEstimate,
            bool meetsRatioPointEstimate,
            bool isOfficialConfidenceIntervalVerdictSatisfied,
            string status,
            IEnumerable<string> notes,
            bool isProvisionalCiSatisfied = false,
            IEnumerable<string> finalVerdictBlockers = null)
        {
            IsProvisionalCiSatisfied = isProvisionalCiSatisfied;
            FinalVerdictBlockers = OfficialSimFreeze.List(finalVerdictBlockers);
            Classes = OfficialSimFreeze.List(classes);
            HasExact4OfficialClasses = hasExact4OfficialClasses;
            IsPairedExperiment = isPairedExperiment;
            PairedSeedCount = pairedSeedCount;
            MeanDeltaW = meanDeltaW;
            RatioMaxOverMin = ratioMaxOverMin;
            RatioCiLower = ratioCiLower;
            RatioCiUpper = ratioCiUpper;
            HasNonPositiveDeltaW = hasNonPositiveDeltaW;
            IsRatioComputable = isRatioComputable;
            MeetsRelativeRangePointEstimate = meetsRelativeRangePointEstimate;
            MeetsRatioPointEstimate = meetsRatioPointEstimate;
            IsOfficialConfidenceIntervalVerdictSatisfied = isOfficialConfidenceIntervalVerdictSatisfied;
            Status = status ?? string.Empty;
            Notes = OfficialSimFreeze.List(notes);
        }
    }

    /// <summary>다차원 집계 1개 축 항목 (IMP-063 §14).</summary>
    public sealed class MultiDimensionalStatSlice
    {
        public string Dimension { get; }
        public string Key { get; }
        public int TotalRuns { get; }
        public int EligibleFullRuns { get; }
        public int Wins { get; }
        public int Defeats { get; }
        public int Forfeits { get; }
        public int ScopedRuns { get; }
        public int StandaloneBattles { get; }
        public int TechnicalIncompletions { get; }
        public int ErrorsAndRejected { get; }
        public WilsonInterval FullRunWinRateWilson95 { get; }
        public double? AverageFloorReached { get; }
        public double? AverageNodesCompleted { get; }
        public double? AverageCommandsExecuted { get; }
        public double? AverageBattleTurns { get; }

        public MultiDimensionalStatSlice(
            string dimension, string key, int totalRuns, int eligibleFullRuns, int wins, int defeats, int forfeits,
            int scopedRuns, int standaloneBattles, int technicalIncompletions, int errorsAndRejected,
            WilsonInterval fullRunWinRateWilson95, double? averageFloorReached, double? averageNodesCompleted,
            double? averageCommandsExecuted, double? averageBattleTurns)
        {
            Dimension = dimension ?? string.Empty;
            Key = key ?? string.Empty;
            TotalRuns = totalRuns;
            EligibleFullRuns = eligibleFullRuns;
            Wins = wins;
            Defeats = defeats;
            Forfeits = forfeits;
            ScopedRuns = scopedRuns;
            StandaloneBattles = standaloneBattles;
            TechnicalIncompletions = technicalIncompletions;
            ErrorsAndRejected = errorsAndRejected;
            FullRunWinRateWilson95 = fullRunWinRateWilson95;
            AverageFloorReached = averageFloorReached;
            AverageNodesCompleted = averageNodesCompleted;
            AverageCommandsExecuted = averageCommandsExecuted;
            AverageBattleTurns = averageBattleTurns;
        }
    }

    /// <summary>층별 도달률·생존율·클리어율 집계.</summary>
    public sealed class FloorStatSlice
    {
        public int Floor { get; }
        public int ReachedRuns { get; }
        public int ClearedRuns { get; }
        public int DefeatedOnFloorRuns { get; }
        public int TotalBattles { get; }
        public int BattleWins { get; }
        public double? ReachRate { get; }
        public double? SurvivalRate { get; }

        public FloorStatSlice(int floor, int reachedRuns, int clearedRuns, int defeatedOnFloorRuns, int totalBattles, int battleWins, double? reachRate, double? survivalRate)
        {
            Floor = floor;
            ReachedRuns = reachedRuns;
            ClearedRuns = clearedRuns;
            DefeatedOnFloorRuns = defeatedOnFloorRuns;
            TotalBattles = totalBattles;
            BattleWins = battleWins;
            ReachRate = reachRate;
            SurvivalRate = survivalRate;
        }
    }

    /// <summary>보스별 조우·승리·실패 집계.</summary>
    public sealed class BossStatSlice
    {
        public string EncounterId { get; }
        public int Floor { get; }
        public int Encounters { get; }
        public int Wins { get; }
        public int Failures { get; }
        public int Unfinished { get; }
        public double? FailureRate => (Wins + Failures) > 0 ? (double)Failures / (Wins + Failures) : (double?)null;

        public BossStatSlice(string encounterId, int floor, int encounters, int wins, int failures, int unfinished)
        {
            EncounterId = encounterId;
            Floor = floor;
            Encounters = encounters;
            Wins = wins;
            Failures = failures;
            Unfinished = unfinished;
        }
    }

    /// <summary>공식 함정 10종별 집계 + 실제 획득·제거·종료 보유·발동 소요 라운드·한도 도달·미발동 (IMP-063 §15.2, PM-F04-R).</summary>
    public sealed class TrapStatEntry
    {
        public string CardId { get; }
        public string ClassId { get; }
        public int AcquiredCount { get; }
        public int EndDeckCopyCount { get; }
        public int RemovedAfterAcquisitionCount { get; }
        public int InstalledCount { get; }
        public int FiredCount { get; }
        public int UnfiredCount { get; }
        public int ExpiredCount { get; }
        public double? FireRate => InstalledCount > 0 ? (double)FiredCount / InstalledCount : (double?)null;
        public double? MeanRoundsToFire { get; }
        public int CapReachedRounds { get; }
        public int OwnedRuns { get; }
        public int OwnedWins { get; }
        public double? OwnedWinRate => OwnedRuns > 0 ? (double)OwnedWins / OwnedRuns : (double?)null;
        public long StrategyContributionHpUnits { get; }

        public TrapStatEntry(
            string cardId, string classId, int acquiredCount, int installedCount, int firedCount, int unfiredCount,
            int expiredCount, double? meanRoundsToFire, int capReachedRounds,
            int ownedRuns, int ownedWins, long strategyContributionHpUnits,
            int endDeckCopyCount = 0, int removedAfterAcquisitionCount = 0)
        {
            CardId = cardId;
            ClassId = classId;
            AcquiredCount = acquiredCount;
            EndDeckCopyCount = endDeckCopyCount;
            RemovedAfterAcquisitionCount = removedAfterAcquisitionCount;
            InstalledCount = installedCount;
            FiredCount = firedCount;
            UnfiredCount = unfiredCount;
            ExpiredCount = expiredCount;
            MeanRoundsToFire = meanRoundsToFire;
            CapReachedRounds = capReachedRounds;
            OwnedRuns = ownedRuns;
            OwnedWins = ownedWins;
            StrategyContributionHpUnits = strategyContributionHpUnits;
        }
    }

    /// <summary>공식 유물 16종별 보유와 실제 발동 분리 집계 (PM-F04).</summary>
    public sealed class RelicStatEntry
    {
        public string RelicId { get; }
        public string TierKind { get; }
        public int OwnedRuns { get; }
        public int OwnedWins { get; }
        public int ActualTriggerCount { get; }
        /// <summary>획득한 뒤의 전투 수 (EXEC-03 PM-F04 A).</summary>
        public int BattlesWithOwnership { get; }
        /// <summary>나중에 얻은 런에서 획득하기 전의 전투 수. 발동률에 넣지 않는다.</summary>
        public int PreAcquisitionBattles { get; }
        /// <summary>발동 조건이 실제로 생긴 기회 수. 단위는 <see cref="OpportunityUnit"/>.</summary>
        public int OpportunityBattles { get; }
        public int TriggeredBattles { get; }
        public string OpportunityUnit { get; }
        /// <summary>보유했지만 발동 조건이 한 번도 생기지 않은 전투 수.</summary>
        public int UntriggerableBattles => OpportunityUnit == "Battle" ? BattlesWithOwnership - OpportunityBattles : 0;
        public double? TriggerRate => OpportunityBattles > 0 ? (double)TriggeredBattles / OpportunityBattles : (double?)null;
        public double? OwnedWinRate => OwnedRuns > 0 ? (double)OwnedWins / OwnedRuns : (double?)null;

        public RelicStatEntry(string relicId, string tierKind, int ownedRuns, int ownedWins, int actualTriggerCount, int battlesWithOwnership,
            int preAcquisitionBattles, int opportunityBattles, int triggeredBattles, string opportunityUnit)
        {
            RelicId = relicId;
            TierKind = tierKind;
            OwnedRuns = ownedRuns;
            OwnedWins = ownedWins;
            ActualTriggerCount = actualTriggerCount;
            BattlesWithOwnership = battlesWithOwnership;
            PreAcquisitionBattles = preAcquisitionBattles;
            OpportunityBattles = opportunityBattles;
            TriggeredBattles = triggeredBattles;
            OpportunityUnit = opportunityUnit;
        }
    }

    /// <summary>전장 전체의 함정 설치 한도(3) 도달 (EXEC-03 PM-F04 C). 함정별 값은 <see cref="TrapStatEntry.CapReachedRounds"/>.</summary>
    public sealed class TrapFieldSummary
    {
        public int BattlesObserved { get; }
        public int BattlesWithTraps { get; }
        public int RoundsObserved { get; }
        public int CapReachedRounds { get; }
        public double? CapReachedRoundRate => RoundsObserved > 0 ? (double)CapReachedRounds / RoundsObserved : (double?)null;

        public TrapFieldSummary(int battlesObserved, int battlesWithTraps, int roundsObserved, int capReachedRounds)
        {
            BattlesObserved = battlesObserved;
            BattlesWithTraps = battlesWithTraps;
            RoundsObserved = roundsObserved;
            CapReachedRounds = capReachedRounds;
        }
    }

    /// <summary>시간 및 인간/GUI/시뮬레이터 플레이 유형·숙련도 분리 요약 (IMP-063 §15.1, PM-F04).</summary>
    public sealed class TimingAggregateSummary
    {
        public int TotalRuns { get; }
        public int SimulatorWallClockMeasuredRuns { get; }
        public int UnmeasuredRuns { get; }
        public int HumanPlayMeasuredRuns { get; }
        public int HumanNoviceRuns { get; }
        public int HumanExperiencedRuns { get; }
        public int AiGuiMeasuredRuns { get; }
        public double? MeanSimulatorWallClockMs { get; }
        public double? MeanBattleWallClockMs { get; }
        public double? MeanNonBattleWallClockMs { get; }
        public double? MeanHumanActiveBattleTimeMs { get; }
        public double? MeanHumanActiveNonBattleTimeMs { get; }
        public double? MeanRoundsPerRun { get; }
        public double? MeanCommandsPerRun { get; }
        public bool IncludesHumanPlayTime => HumanPlayMeasuredRuns > 0;
        public string SeparationContractNote => "Simulator wall-clock processing time is strictly separated from human active battle/non-battle time (Novice vs Experienced) and AI GUI time; unmeasured entries remain null.";

        public TimingAggregateSummary(
            int totalRuns,
            int simulatorWallClockMeasuredRuns,
            int unmeasuredRuns,
            int humanPlayMeasuredRuns,
            int humanNoviceRuns,
            int humanExperiencedRuns,
            int aiGuiMeasuredRuns,
            double? meanSimulatorWallClockMs,
            double? meanBattleWallClockMs,
            double? meanNonBattleWallClockMs,
            double? meanHumanActiveBattleTimeMs,
            double? meanHumanActiveNonBattleTimeMs,
            double? meanRoundsPerRun,
            double? meanCommandsPerRun)
        {
            TotalRuns = totalRuns;
            SimulatorWallClockMeasuredRuns = simulatorWallClockMeasuredRuns;
            UnmeasuredRuns = unmeasuredRuns;
            HumanPlayMeasuredRuns = humanPlayMeasuredRuns;
            HumanNoviceRuns = humanNoviceRuns;
            HumanExperiencedRuns = humanExperiencedRuns;
            AiGuiMeasuredRuns = aiGuiMeasuredRuns;
            MeanSimulatorWallClockMs = meanSimulatorWallClockMs;
            MeanBattleWallClockMs = meanBattleWallClockMs;
            MeanNonBattleWallClockMs = meanNonBattleWallClockMs;
            MeanHumanActiveBattleTimeMs = meanHumanActiveBattleTimeMs;
            MeanHumanActiveNonBattleTimeMs = meanHumanActiveNonBattleTimeMs;
            MeanRoundsPerRun = meanRoundsPerRun;
            MeanCommandsPerRun = meanCommandsPerRun;
        }
    }

    /// <summary>RD-21 §20.3 공식 측정 항목 16종 구조화 결과 (PM-F04).</summary>
    public sealed class Rd21MeasurementItemStatus
    {
        public int Number { get; }
        public string Code { get; }
        public string Name { get; }
        public string OfficialSection { get; }
        /// <summary>항목을 이루는 값들. 분자·분모·출처·미측정 이유는 값마다 따로 있다 (EXEC-03 PM-F04).</summary>
        public IReadOnlyList<Rd21Measurement> Measurements { get; }
        /// <summary>실제로 잰 값이 하나라도 있을 때만 Computed다.</summary>
        public OfficialMetricStatus Status { get; }
        public long EligibleDenominator => Measurements[0].Denominator ?? 0L;
        /// <summary>오류·무효·시험 대조군이라 모든 항목에서 뺀 런 수.</summary>
        public int IneligibleSampleCount { get; }
        public double? PrimaryNumericValue => Measurements[0].Value;
        /// <summary>공식 표본과 판정 기준이 모두 있어 결과를 판정에 쓸 수 있는지.</summary>
        public bool IsJudgeable { get; }
        public string JudgementNote { get; }
        public string DownstreamResponsibility { get; }

        public Rd21MeasurementItemStatus(
            int number, string code, string name, string officialSection, IEnumerable<Rd21Measurement> measurements,
            int ineligibleSampleCount, bool isJudgeable, string judgementNote, string downstreamResponsibility)
        {
            Number = number;
            Code = code;
            Name = name;
            OfficialSection = officialSection;
            Measurements = OfficialSimFreeze.List(measurements);
            if (Measurements.Count == 0) throw new ArgumentException("at least one measurement is required", nameof(measurements));
            Status = Measurements.Any(m => m.Status == OfficialMetricStatus.InvalidMeasurement) ? OfficialMetricStatus.InvalidMeasurement
                : Measurements.Any(m => m.Status == OfficialMetricStatus.Computed) ? OfficialMetricStatus.Computed
                : OfficialMetricStatus.Unmeasured;
            IneligibleSampleCount = ineligibleSampleCount;
            IsJudgeable = isJudgeable && Status == OfficialMetricStatus.Computed;
            JudgementNote = judgementNote ?? string.Empty;
            DownstreamResponsibility = downstreamResponsibility ?? string.Empty;
        }
    }

    /// <summary>비결정적 보고 메타데이터 (결정적 본문과 비교 범위 분리).</summary>
    public sealed class OfficialReportNonDeterministicMetadata
    {
        public string GeneratedUtcIso8601 { get; }
        public double? ReportBuildElapsedMs { get; }
        public TimingAggregateSummary WallClockSummary { get; }

        public OfficialReportNonDeterministicMetadata(
            string generatedUtcIso8601,
            double? reportBuildElapsedMs,
            TimingAggregateSummary wallClockSummary)
        {
            GeneratedUtcIso8601 = generatedUtcIso8601 ?? string.Empty;
            ReportBuildElapsedMs = reportBuildElapsedMs;
            WallClockSummary = wallClockSummary;
        }
    }

    /// <summary>통계 평가 요청 (IMP-063 §8~§16, §24, PM-F03~F05).</summary>
    public sealed class OfficialStatisticsEvaluationRequest
    {
        public string RequestId { get; set; } = "imp063-eval";
        public string ProductCommit { get; set; } = string.Empty;
        public OfficialProductCatalog Catalog { get; set; }
        public OfficialSeedPlan SeedPlan { get; set; }
        public IReadOnlyList<OfficialValidatedRunInput> Inputs { get; set; } = Array.Empty<OfficialValidatedRunInput>();
        public bool RequireBoundaryStates { get; set; } = false;
        /// <summary>기본값 true: 시험 대조군(PreparedTestFixture) 혼입 시 공식 분모에서 자동 제외하고 측정을 무효화한다 (PM-F03 fail-closed).</summary>
        public bool RequireOfficialNaturalBotOnly { get; set; } = true;
        public IReadOnlyList<StartingRelicClassObservation> StartingRelicObservations { get; set; }
        public IReadOnlyList<StartingRelicPairedSeedObservation> StartingRelicPairedObservations { get; set; }
        public IReadOnlyList<StartingRelicPairedSeedObservation> StartingRelicStage1Observations { get; set; }
        public StartingRelicStage2Plan StartingRelicStage2Plan { get; set; }
        public IReadOnlyList<CrnComparisonReport> CrnComparisons { get; set; }
        public IReadOnlyList<OfficialHumanPlayObservation> HumanPlayObservations { get; set; }
        public string ReproductionRecipe { get; set; } = string.Empty;
        /// <summary>런마다 판정이 끝난 직후 부른다. 대량 측정이 같은 판정을 두 번 하지 않고 런별 기록을 남기는 데 쓴다 (IMP-064).</summary>
        internal Action<OfficialStatisticsEngine.ProcessedRunRecord> RunProcessed { get; set; }
    }

    /// <summary>공식 통계·재현성·다차원 집계 최종 보고 (IMP-063 §24, PM-F03~F05, PM-F09).</summary>
    public sealed class OfficialStatisticsReport
    {
        public const string CurrentSchemaVersion = "imp063-stats-report-v3";

        public string RequestId { get; }
        public string SchemaVersion => CurrentSchemaVersion;
        public string ProductCommit { get; }
        public string ContentFingerprint { get; }
        public OfficialSeedPlan SeedPlan { get; }
        public OfficialPopulationSummary Population { get; }
        public WilsonInterval OverallFullRunWinRate { get; }
        public IReadOnlyList<OfficialConsumerValidationReport> InputValidations { get; }
        public IReadOnlyList<MultiDimensionalStatSlice> ByClass { get; }
        public IReadOnlyList<MultiDimensionalStatSlice> ByPolicy { get; }
        public IReadOnlyList<MultiDimensionalStatSlice> ByClassPolicy { get; }
        public IReadOnlyList<MultiDimensionalStatSlice> ByScope { get; }
        public IReadOnlyList<MultiDimensionalStatSlice> ByTerminationKind { get; }
        public IReadOnlyList<FloorStatSlice> ByFloor { get; }
        public IReadOnlyList<BossStatSlice> ByBoss { get; }
        public IReadOnlyList<CardContributionStat> ByCard { get; }
        public IReadOnlyList<RelicStatEntry> ByRelic { get; }
        public IReadOnlyList<TrapStatEntry> ByTrap { get; }
        public Tcr1AggregateSummary Tcr1Summary { get; }
        public DiversityMetrics CardSelectionDiversity { get; }
        public DiversityMetrics StrategyDiversity { get; }
        public StartingRelicContributionReport StartingRelicReport { get; }
        public IReadOnlyList<CrnComparisonReport> CrnComparisons { get; }
        public IReadOnlyList<Rd21MeasurementItemStatus> Rd21Items16 { get; }
        public bool IsStaticEvaluation => false;
        /// <summary>
        /// 실제 검증된 실행 근거에서 자동 도출되는 공식 대규모 측정 완료 여부 (PM-F03).
        /// 호출자 입력 플래그로 임의 설정할 수 없다.
        /// </summary>
        public bool IsOfficialLargeScaleMeasurement { get; }
        public bool IncludesHumanPlaytest { get; }
        public int HumanPlayObservationCount { get; }
        public int NaturalBotRunCount { get; }
        public int PreparedFixtureRunCount { get; }
        public int LongBattlesR20PlusCount { get; }
        public int TotalBattlesObserved { get; }
        public double? LongBattlesR20PlusRate => TotalBattlesObserved > 0 ? (double)LongBattlesR20PlusCount / TotalBattlesObserved : (double?)null;
        /// <summary>20라운드를 넘기고도 끝나지 않은 전투. 0.1% 초과 경보는 이 값에만 건다 (RD-21 §20.3 ⑫). 끝난 장기전은 통계일 뿐이다.</summary>
        public int UnfinishedR20PlusCount { get; }
        public double? UnfinishedR20PlusRate => TotalBattlesObserved > 0 ? (double)UnfinishedR20PlusCount / TotalBattlesObserved : (double?)null;
        public bool UnfinishedR20PlusAlert => UnfinishedR20PlusRate.HasValue && UnfinishedR20PlusRate.Value > 0.001;
        /// <summary>공식 60,000런 표본의 칸별 판정 (EXEC-03 PM-F03).</summary>
        public OfficialSampleReport SampleEligibility { get; }
        public TrapFieldSummary TrapField { get; }
        public string ReproductionRecipe { get; }
        public IReadOnlyList<string> LegacyCardIdRejections { get; }
        public OfficialReportNonDeterministicMetadata NonDeterministicMetadata { get; }

        public OfficialStatisticsReport(
            string requestId,
            string productCommit,
            string contentFingerprint,
            OfficialSeedPlan seedPlan,
            OfficialPopulationSummary population,
            WilsonInterval overallFullRunWinRate,
            IEnumerable<OfficialConsumerValidationReport> inputValidations,
            IEnumerable<MultiDimensionalStatSlice> byClass,
            IEnumerable<MultiDimensionalStatSlice> byPolicy,
            IEnumerable<MultiDimensionalStatSlice> byClassPolicy,
            IEnumerable<MultiDimensionalStatSlice> byScope,
            IEnumerable<MultiDimensionalStatSlice> byTerminationKind,
            IEnumerable<FloorStatSlice> byFloor,
            IEnumerable<BossStatSlice> byBoss,
            IEnumerable<CardContributionStat> byCard,
            IEnumerable<RelicStatEntry> byRelic,
            IEnumerable<TrapStatEntry> byTrap,
            Tcr1AggregateSummary tcr1Summary,
            DiversityMetrics cardSelectionDiversity,
            DiversityMetrics strategyDiversity,
            StartingRelicContributionReport startingRelicReport,
            IEnumerable<CrnComparisonReport> crnComparisons,
            IEnumerable<Rd21MeasurementItemStatus> rd21Items16,
            bool isOfficialLargeScaleMeasurement,
            bool includesHumanPlaytest,
            int humanPlayObservationCount,
            int naturalBotRunCount,
            int preparedFixtureRunCount,
            int longBattlesR20PlusCount,
            int totalBattlesObserved,
            string reproductionRecipe,
            IEnumerable<string> legacyCardIdRejections,
            OfficialReportNonDeterministicMetadata nonDeterministicMetadata,
            int unfinishedR20PlusCount,
            OfficialSampleReport sampleEligibility,
            TrapFieldSummary trapField)
        {
            UnfinishedR20PlusCount = unfinishedR20PlusCount;
            SampleEligibility = sampleEligibility;
            TrapField = trapField;
            RequestId = requestId ?? string.Empty;
            ProductCommit = productCommit ?? string.Empty;
            ContentFingerprint = contentFingerprint ?? string.Empty;
            SeedPlan = seedPlan;
            Population = population;
            OverallFullRunWinRate = overallFullRunWinRate;
            InputValidations = OfficialSimFreeze.List(inputValidations);
            ByClass = OfficialSimFreeze.List(byClass);
            ByPolicy = OfficialSimFreeze.List(byPolicy);
            ByClassPolicy = OfficialSimFreeze.List(byClassPolicy);
            ByScope = OfficialSimFreeze.List(byScope);
            ByTerminationKind = OfficialSimFreeze.List(byTerminationKind);
            ByFloor = OfficialSimFreeze.List(byFloor);
            ByBoss = OfficialSimFreeze.List(byBoss);
            ByCard = OfficialSimFreeze.List(byCard);
            ByRelic = OfficialSimFreeze.List(byRelic);
            ByTrap = OfficialSimFreeze.List(byTrap);
            Tcr1Summary = tcr1Summary;
            CardSelectionDiversity = cardSelectionDiversity;
            StrategyDiversity = strategyDiversity;
            StartingRelicReport = startingRelicReport;
            CrnComparisons = OfficialSimFreeze.List(crnComparisons);
            Rd21Items16 = OfficialSimFreeze.List(rd21Items16);
            IsOfficialLargeScaleMeasurement = isOfficialLargeScaleMeasurement;
            IncludesHumanPlaytest = includesHumanPlaytest;
            HumanPlayObservationCount = humanPlayObservationCount;
            NaturalBotRunCount = naturalBotRunCount;
            PreparedFixtureRunCount = preparedFixtureRunCount;
            LongBattlesR20PlusCount = longBattlesR20PlusCount;
            TotalBattlesObserved = totalBattlesObserved;
            ReproductionRecipe = reproductionRecipe ?? string.Empty;
            LegacyCardIdRejections = OfficialSimFreeze.List(legacyCardIdRejections);
            NonDeterministicMetadata = nonDeterministicMetadata;
        }
    }
}
