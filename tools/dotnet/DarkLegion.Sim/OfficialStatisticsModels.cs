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

    /// <summary>실행 결과의 실행 주체·근거 유형 (자연 봇 vs 시험 대조군 vs 인간/GUI).</summary>
    public enum OfficialRunSourceKind
    {
        NaturalBotSimulation = 0,
        PreparedTestFixture = 1,
        HumanPlay = 2,
        AiGuiPlay = 3
    }

    /// <summary>고정 시드 계획의 개별 실행 항목 (IMP-063 §8).</summary>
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

    /// <summary>고정 시드 및 홀드아웃 계획과 중복·혼입 검증 결과 (IMP-063 §8).</summary>
    public sealed class OfficialSeedPlan
    {
        /// <summary>공식 REVISION-DESIGN-01 §6.4.4 참고 튜닝 시드 시작값.</summary>
        public const long OfficialReferenceTuneSeedStart = 1L;
        /// <summary>공식 REVISION-DESIGN-01 §6.4.4 참고 튜닝 시드 종료값.</summary>
        public const long OfficialReferenceTuneSeedEnd = 5000L;
        /// <summary>공식 REVISION-DESIGN-01 §6.4.4 참고 홀드아웃 시드 시작값.</summary>
        public const long OfficialReferenceHoldoutSeedStart = 1_000_001L;
        /// <summary>공식 REVISION-DESIGN-01 §6.4.4 참고 홀드아웃 시드 종료값.</summary>
        public const long OfficialReferenceHoldoutSeedEnd = 1_005_000L;

        public string PlanId { get; }
        public bool IsOfficialValidationPlan { get; }
        public string Note { get; }
        public IReadOnlyList<OfficialSeedPlanEntry> Entries { get; }
        public IReadOnlyList<long> ExploreSeeds { get; }
        public IReadOnlyList<long> HoldoutSeeds { get; }
        public IReadOnlyList<long> OverlappingExploreHoldoutSeeds { get; }
        public IReadOnlyList<string> DuplicateEntryKeys { get; }
        public bool IsValid => OverlappingExploreHoldoutSeeds.Count == 0 && DuplicateEntryKeys.Count == 0;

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

            foreach (var entry in list)
            {
                if (!seenKeys.Add(entry.CanonicalKey))
                    dupKeys.Add(entry.CanonicalKey);
                if (entry.SeedSetKind == OfficialSeedSetKind.Explore)
                    explore.Add(entry.Seed);
                else if (entry.SeedSetKind == OfficialSeedSetKind.Holdout)
                    holdout.Add(entry.Seed);
            }

            var overlap = new SortedSet<long>(explore);
            overlap.IntersectWith(holdout);

            ExploreSeeds = Array.AsReadOnly(explore.ToArray());
            HoldoutSeeds = Array.AsReadOnly(holdout.ToArray());
            OverlappingExploreHoldoutSeeds = Array.AsReadOnly(overlap.ToArray());
            DuplicateEntryKeys = Array.AsReadOnly(dupKeys.ToArray());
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

    /// <summary>비결정적 실행 시간 및 결정적 라운드·명령 수 분리 기록 (IMP-063 §15.1, §24).</summary>
    public sealed class OfficialExecutionTimingRecord
    {
        public OfficialTimeKind TimeKind { get; }
        /// <summary>실제 측정된 전체 소요 시간(ms). 미측정이면 null (0으로 위조 금지).</summary>
        public double? TotalElapsedMs { get; }
        /// <summary>전투 구간 소요 시간(ms). 미측정이면 null.</summary>
        public double? BattleElapsedMs { get; }
        /// <summary>비전투 구간 소요 시간(ms). 미측정이면 null.</summary>
        public double? NonBattleElapsedMs { get; }
        public int? TotalRounds { get; }
        public int? TotalCommands { get; }

        public OfficialExecutionTimingRecord(
            OfficialTimeKind timeKind,
            double? totalElapsedMs = null,
            double? battleElapsedMs = null,
            double? nonBattleElapsedMs = null,
            int? totalRounds = null,
            int? totalCommands = null)
        {
            TimeKind = timeKind;
            TotalElapsedMs = totalElapsedMs;
            BattleElapsedMs = battleElapsedMs;
            NonBattleElapsedMs = nonBattleElapsedMs;
            TotalRounds = totalRounds;
            TotalCommands = totalCommands;
        }
    }

    /// <summary>카드 제시·선택 가능·선택·획득 관측 1건 (IMP-063 §11).</summary>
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
    /// IMP-061A L01~L03 소비자 계약에 따라 원본 요청·정책·카탈로그·결과를 함께 보존하는 통계 입력 봉투 (IMP-063 §6).
    /// <see cref="OfficialSimResult"/>의 요약값으로 원본 요청을 재구성하지 않는다.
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
            string runTag = null)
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
            CardOffers = OfficialSimFreeze.List(cardOffers);
            Tcr1BattleInputs = OfficialSimFreeze.List(tcr1BattleInputs);
            RunTag = runTag ?? string.Empty;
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
            string runTag = null)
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
            CardOffers = OfficialSimFreeze.List(cardOffers);
            Tcr1BattleInputs = OfficialSimFreeze.List(tcr1BattleInputs);
            RunTag = runTag ?? string.Empty;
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

    /// <summary>모집단 및 분모 16종 전체 공개 요약 (IMP-063 §7.2~§7.3).</summary>
    public sealed class OfficialPopulationSummary
    {
        public int RequestedRuns { get; }
        public int ExecutedRuns { get; }
        public int ValidResults { get; }
        public int EligibleFullRuns { get; }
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
        public int Tcr1InvalidatedRuns { get; }
        public IReadOnlyDictionary<string, int> PerMetricDenominators { get; }

        /// <summary>배타적 최종 분류 합계 = EligibleFullRuns + ScopedRuns + StandaloneBattles + TechnicalIncompletions + Errors + IllegalCommands + Rejected + Tcr1InvalidatedRuns.</summary>
        public int MutuallyExclusiveClassificationTotal =>
            EligibleFullRuns + ScopedRuns + StandaloneBattles + TechnicalIncompletions + Errors + IllegalCommands + Rejected + Tcr1InvalidatedRuns;

        /// <summary>실제 실행 모집단 대비 오류율. 0 초과면 공식 측정 전체 무효.</summary>
        public double? ErrorRate => ExecutedRuns > 0 ? (double)(Errors + IllegalCommands + Rejected + Tcr1InvalidatedRuns) / ExecutedRuns : (double?)null;

        public bool IsMeasurementValid { get; }
        public IReadOnlyList<string> MeasurementInvalidationReasons { get; }

        public OfficialPopulationSummary(
            int requestedRuns,
            int executedRuns,
            int validResults,
            int eligibleFullRuns,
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
            int tcr1InvalidatedRuns,
            IReadOnlyDictionary<string, int> perMetricDenominators,
            bool isMeasurementValid,
            IEnumerable<string> invalidationReasons)
        {
            RequestedRuns = requestedRuns;
            ExecutedRuns = executedRuns;
            ValidResults = validResults;
            EligibleFullRuns = eligibleFullRuns;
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

    /// <summary>Wilson 95% 신뢰구간 계산 결과 (IMP-063 §10). 계산 원값과 표시 반올림을 분리한다.</summary>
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

    /// <summary>CRN 쌍대 비교 결과 (RD-21 §20.2, H-RUN-01, IMP-063 §9).</summary>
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

    /// <summary>공식 카드별 선택·사용 및 관찰 기반 ΔWinRate 통계 (IMP-063 §11).</summary>
    public sealed class CardContributionStat
    {
        public string CardId { get; }
        public int OfferedCount { get; }
        public int EligibleOfferCount { get; }
        public int PickedCount { get; }
        public int AcquiredCount { get; }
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
            string uncomputableReason)
        {
            CardId = cardId ?? string.Empty;
            OfferedCount = offeredCount;
            EligibleOfferCount = eligibleOfferCount;
            PickedCount = pickedCount;
            AcquiredCount = acquiredCount;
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

    /// <summary>시작 유물 기여도 클래스별 비교 결과 (RD-21 §20.2, FIX-B10/16/18, IMP-063 §16).</summary>
    public sealed class StartingRelicClassObservation
    {
        public string ClassId { get; }
        public int WinsG0 { get; }
        public int TrialsG0 { get; }
        public int WinsG1 { get; }
        public int TrialsG1 { get; }
        public int WinsG2 { get; }
        public int TrialsG2 { get; }
        /// <summary>보조 지표: 평균 라운드 단축량 (승률 기여와 합산 금지).</summary>
        public double? AuxiliaryRoundReductionG2VsG0 { get; }
        public bool ConfidenceIntervalVerified { get; }

        public StartingRelicClassObservation(
            string classId,
            int winsG0, int trialsG0,
            int winsG1, int trialsG1,
            int winsG2, int trialsG2,
            double? auxiliaryRoundReductionG2VsG0 = null,
            bool confidenceIntervalVerified = false)
        {
            ClassId = classId ?? string.Empty;
            WinsG0 = winsG0;
            TrialsG0 = trialsG0;
            WinsG1 = winsG1;
            TrialsG1 = trialsG1;
            WinsG2 = winsG2;
            TrialsG2 = trialsG2;
            AuxiliaryRoundReductionG2VsG0 = auxiliaryRoundReductionG2VsG0;
            ConfidenceIntervalVerified = confidenceIntervalVerified;
        }
    }

    /// <summary>시작 유물 기여도 클래스별 산출 지표.</summary>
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
        public double? DeltaWG2MinusG1 { get; }
        public double? RelativePercent { get; }
        public bool IsPositiveDeltaW => DeltaWG2MinusG0.HasValue && DeltaWG2MinusG0.Value > 0.0;
        public bool MeetsRelative90To110 { get; }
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
            bool? meetsRelative90To110Override = null)
        {
            ClassId = classId;
            WilsonG0 = wilsonG0;
            WilsonG1 = wilsonG1;
            WilsonG2 = wilsonG2;
            DeltaWG2MinusG0 = deltaWG2MinusG0;
            DeltaWG2MinusG1 = deltaWG2MinusG1;
            RelativePercent = relativePercent;
            AuxiliaryRoundReductionG2VsG0 = auxiliaryRoundReductionG2VsG0;
            MeetsRelative90To110 = meetsRelative90To110Override
                ?? (relativePercent.HasValue && relativePercent.Value >= 90.0 && relativePercent.Value <= 110.0);
        }
    }

    /// <summary>시작 유물 기여도 전체 평가 보고 (IMP-063 §16).</summary>
    public sealed class StartingRelicContributionReport
    {
        public const int RecommendedOfficialFullRuns = 60_000;
        public const double OfficialRelativeMinPercent = 90.0;
        public const double OfficialRelativeMaxPercent = 110.0;
        public const double OfficialMaxRatio = 1.22;

        public IReadOnlyList<StartingRelicClassResult> Classes { get; }
        public double? MeanDeltaW { get; }
        public double? RatioMaxOverMin { get; }
        public bool HasNonPositiveDeltaW { get; }
        public bool IsRatioComputable { get; }
        public bool MeetsRelativeRangePointEstimate { get; }
        public bool MeetsRatioPointEstimate { get; }
        public bool MeetsBothPointEstimateCriteria => MeetsRelativeRangePointEstimate && MeetsRatioPointEstimate;
        public bool IsOfficialConfidenceIntervalVerdictSatisfied { get; }
        public string Status { get; }
        public string SampleContractNote => "Official recommendation: 4 classes x 3 policies x 5,000 runs = 60,000 runs; 2-stage paired measurement for CI verdict (RD-21 §20.2, FIX-B10/16/18).";
        public IReadOnlyList<string> Notes { get; }

        public StartingRelicContributionReport(
            IEnumerable<StartingRelicClassResult> classes,
            double? meanDeltaW,
            double? ratioMaxOverMin,
            bool hasNonPositiveDeltaW,
            bool isRatioComputable,
            bool meetsRelativeRangePointEstimate,
            bool meetsRatioPointEstimate,
            bool isOfficialConfidenceIntervalVerdictSatisfied,
            string status,
            IEnumerable<string> notes)
        {
            Classes = OfficialSimFreeze.List(classes);
            MeanDeltaW = meanDeltaW;
            RatioMaxOverMin = ratioMaxOverMin;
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
            string dimension,
            string key,
            int totalRuns,
            int eligibleFullRuns,
            int wins,
            int defeats,
            int forfeits,
            int scopedRuns,
            int standaloneBattles,
            int technicalIncompletions,
            int errorsAndRejected,
            WilsonInterval fullRunWinRateWilson95,
            double? averageFloorReached,
            double? averageNodesCompleted,
            double? averageCommandsExecuted,
            double? averageBattleTurns)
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

    /// <summary>층별 도달률·생존율·클리어율 집계 (IMP-063 §14).</summary>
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

    /// <summary>보스별 조우·승리·실패 집계 (IMP-063 §14).</summary>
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

    /// <summary>공식 함정 10종별 집계 (IMP-063 §15.2).</summary>
    public sealed class TrapStatEntry
    {
        public string CardId { get; }
        public string ClassId { get; }
        public int AcquiredCount { get; }
        public int InstalledCount { get; }
        public int FiredCount { get; }
        public int UnfiredCount { get; }
        public int ExpiredCount { get; }
        public int OwnedRuns { get; }
        public int OwnedWins { get; }
        public double? OwnedWinRate => OwnedRuns > 0 ? (double)OwnedWins / OwnedRuns : (double?)null;
        public long StrategyContributionHpUnits { get; }

        public TrapStatEntry(
            string cardId,
            string classId,
            int acquiredCount,
            int installedCount,
            int firedCount,
            int unfiredCount,
            int expiredCount,
            int ownedRuns,
            int ownedWins,
            long strategyContributionHpUnits)
        {
            CardId = cardId;
            ClassId = classId;
            AcquiredCount = acquiredCount;
            InstalledCount = installedCount;
            FiredCount = firedCount;
            UnfiredCount = unfiredCount;
            ExpiredCount = expiredCount;
            OwnedRuns = ownedRuns;
            OwnedWins = ownedWins;
            StrategyContributionHpUnits = strategyContributionHpUnits;
        }
    }

    /// <summary>공식 유물 16종별 보유·승률·발동 집계 (IMP-063 §14).</summary>
    public sealed class RelicStatEntry
    {
        public string RelicId { get; }
        public string TierKind { get; }
        public int OwnedRuns { get; }
        public int OwnedWins { get; }
        public double? OwnedWinRate => OwnedRuns > 0 ? (double)OwnedWins / OwnedRuns : (double?)null;

        public RelicStatEntry(string relicId, string tierKind, int ownedRuns, int ownedWins)
        {
            RelicId = relicId;
            TierKind = tierKind;
            OwnedRuns = ownedRuns;
            OwnedWins = ownedWins;
        }
    }

    /// <summary>시간 및 플레이 유형 분리 요약 (IMP-063 §15.1, FV-17).</summary>
    public sealed class TimingAggregateSummary
    {
        public int TotalRuns { get; }
        public int SimulatorWallClockMeasuredRuns { get; }
        public int UnmeasuredRuns { get; }
        public int HumanPlayMeasuredRuns { get; }
        public int AiGuiMeasuredRuns { get; }
        public double? MeanSimulatorWallClockMs { get; }
        public double? MeanBattleWallClockMs { get; }
        public double? MeanNonBattleWallClockMs { get; }
        public double? MeanRoundsPerRun { get; }
        public double? MeanCommandsPerRun { get; }
        public bool IncludesHumanPlayTime => HumanPlayMeasuredRuns > 0;
        public string SeparationContractNote => "Simulator wall-clock processing time is strictly separated from human play time and AI GUI time; unmeasured entries remain null.";

        public TimingAggregateSummary(
            int totalRuns,
            int simulatorWallClockMeasuredRuns,
            int unmeasuredRuns,
            int humanPlayMeasuredRuns,
            int aiGuiMeasuredRuns,
            double? meanSimulatorWallClockMs,
            double? meanBattleWallClockMs,
            double? meanNonBattleWallClockMs,
            double? meanRoundsPerRun,
            double? meanCommandsPerRun)
        {
            TotalRuns = totalRuns;
            SimulatorWallClockMeasuredRuns = simulatorWallClockMeasuredRuns;
            UnmeasuredRuns = unmeasuredRuns;
            HumanPlayMeasuredRuns = humanPlayMeasuredRuns;
            AiGuiMeasuredRuns = aiGuiMeasuredRuns;
            MeanSimulatorWallClockMs = meanSimulatorWallClockMs;
            MeanBattleWallClockMs = meanBattleWallClockMs;
            MeanNonBattleWallClockMs = meanNonBattleWallClockMs;
            MeanRoundsPerRun = meanRoundsPerRun;
            MeanCommandsPerRun = meanCommandsPerRun;
        }
    }

    /// <summary>RD-21 §20.3 공식 측정 항목 16종 지원 현황 1건 (IMP-063 §14).</summary>
    public sealed class Rd21MeasurementItemStatus
    {
        public int Number { get; }
        public string Code { get; }
        public string Name { get; }
        public string EngineSupportStatus { get; }
        public string ValueSummary { get; }

        public Rd21MeasurementItemStatus(int number, string code, string name, string engineSupportStatus, string valueSummary)
        {
            Number = number;
            Code = code;
            Name = name;
            EngineSupportStatus = engineSupportStatus;
            ValueSummary = valueSummary;
        }
    }

    /// <summary>비결정적 보고 메타데이터 (IMP-063 §24 — 결정적 본문과 비교 범위 분리).</summary>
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

    /// <summary>통계 평가 요청 (IMP-063 §8~§16, §24).</summary>
    public sealed class OfficialStatisticsEvaluationRequest
    {
        public string RequestId { get; set; } = "imp063-eval";
        public string ProductCommit { get; set; } = string.Empty;
        public OfficialProductCatalog Catalog { get; set; }
        public OfficialSeedPlan SeedPlan { get; set; }
        public IReadOnlyList<OfficialValidatedRunInput> Inputs { get; set; } = Array.Empty<OfficialValidatedRunInput>();
        public bool RequireBoundaryStates { get; set; } = false;
        public IReadOnlyList<StartingRelicClassObservation> StartingRelicObservations { get; set; }
        public bool IsOfficialLargeScaleMeasurement { get; set; } = false;
        public string ReproductionRecipe { get; set; } = string.Empty;
    }

    /// <summary>공식 통계·재현성·다차원 집계 최종 보고 (IMP-063 §24).</summary>
    public sealed class OfficialStatisticsReport
    {
        public const string CurrentSchemaVersion = "imp063-stats-report-v1";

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
        public IReadOnlyList<Rd21MeasurementItemStatus> Rd21Items16 { get; }
        public bool IsStaticEvaluation => false;
        public bool IsOfficialLargeScaleMeasurement { get; }
        public bool IncludesHumanPlaytest { get; }
        public int NaturalBotRunCount { get; }
        public int PreparedFixtureRunCount { get; }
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
            IEnumerable<Rd21MeasurementItemStatus> rd21Items16,
            bool isOfficialLargeScaleMeasurement,
            bool includesHumanPlaytest,
            int naturalBotRunCount,
            int preparedFixtureRunCount,
            string reproductionRecipe,
            IEnumerable<string> legacyCardIdRejections,
            OfficialReportNonDeterministicMetadata nonDeterministicMetadata)
        {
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
            Rd21Items16 = OfficialSimFreeze.List(rd21Items16);
            IsOfficialLargeScaleMeasurement = isOfficialLargeScaleMeasurement;
            IncludesHumanPlaytest = includesHumanPlaytest;
            NaturalBotRunCount = naturalBotRunCount;
            PreparedFixtureRunCount = preparedFixtureRunCount;
            ReproductionRecipe = reproductionRecipe ?? string.Empty;
            LegacyCardIdRejections = OfficialSimFreeze.List(legacyCardIdRejections);
            NonDeterministicMetadata = nonDeterministicMetadata;
        }
    }
}
