using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>
    /// IMP-063 공식 통계·재현성·검증 소비·다차원 집계·결정적 보고 엔진 (EXEC-02 PM-F01~F05, PM-F09 반영).
    /// </summary>
    public static partial class OfficialStatisticsEngine
    {
        private static readonly string[] OfficialClasses = { "BEA", "ELE", "HOL", "NEC" };
        private static readonly HashSet<string> OfficialClassSet = new HashSet<string>(OfficialClasses, StringComparer.Ordinal);

        // ---------- 1. IMP-061A L01~L03 소비자 검증 ----------

        public static OfficialConsumerValidationReport ValidateInput(
            OfficialValidatedRunInput input,
            bool requireBoundaryStates = false)
        {
            var rejections = new List<string>();
            if (input == null)
            {
                rejections.Add("INPUT_NULL");
                return new OfficialConsumerValidationReport(false, null, null, OfficialSimUsageKind.Rejected, false, false, false, false, rejections);
            }
            if (input.Result == null)
            {
                rejections.Add("SIM_RESULT_NULL");
                return new OfficialConsumerValidationReport(input.HasOriginalRequest, null, null, OfficialSimUsageKind.Rejected, false, false, false, false, rejections);
            }
            if (!input.HasOriginalRequest)
                rejections.Add("MISSING_ORIGINAL_REQUEST_L01");
            if (input.Policy == null)
                rejections.Add("MISSING_ORIGINAL_POLICY_L01");
            if (input.Catalog == null)
                rejections.Add("MISSING_OFFICIAL_CATALOG_L01");

            var generalStrict = OfficialStateComparer.ValidateSimResult(
                input.Result,
                requireBoundaryStates: requireBoundaryStates,
                allowErrorOrIllegalTermination: false);

            var generalDiag = OfficialStateComparer.ValidateSimResult(
                input.Result,
                requireBoundaryStates: requireBoundaryStates,
                allowErrorOrIllegalTermination: true);

            OfficialRecordValidationResult requestCheck = null;
            if (input.HasOriginalRequest && input.Policy != null && input.Catalog != null)
            {
                requestCheck = input.RunRequest != null
                    ? OfficialStateComparer.ValidateSimResultAgainstRequest(input.Result, input.RunRequest, input.Policy, input.Catalog)
                    : OfficialStateComparer.ValidateSimResultAgainstRequest(input.Result, input.BattleRequest, input.Policy, input.Catalog);

                if (!requestCheck.IsValid)
                {
                    foreach (string issue in requestCheck.Issues)
                        rejections.Add("REQUEST_MISMATCH:" + issue);
                }
            }

            if (generalStrict == null || !generalStrict.IsStructurallyValid)
            {
                if (generalStrict != null)
                {
                    foreach (string issue in generalStrict.Issues)
                        rejections.Add("GENERAL_VALIDATION:" + issue);
                }
            }

            bool requestValid = requestCheck != null && requestCheck.IsValid;
            if (!requestValid)
            {
                return new OfficialConsumerValidationReport(
                    input.HasOriginalRequest, generalStrict, requestCheck,
                    OfficialSimUsageKind.Rejected, false, false, false, false, rejections);
            }

            if (generalStrict.IsNormalStatsEligible && generalStrict.UsageKind != OfficialSimUsageKind.Rejected)
            {
                bool isFullRun = generalStrict.UsageKind == OfficialSimUsageKind.FullRun;
                return new OfficialConsumerValidationReport(
                    hasOriginalRequest: true,
                    generalValidation: generalStrict,
                    requestValidation: requestCheck,
                    effectiveUsageKind: generalStrict.UsageKind,
                    isAcceptedForOfficialStats: true,
                    isFullRunEligible: isFullRun,
                    isFullRunVictory: isFullRun && generalStrict.IsFullRunVictory,
                    isStandaloneBattleVictory: generalStrict.UsageKind == OfficialSimUsageKind.StandaloneBattle && generalStrict.IsStandaloneBattleVictory,
                    rejectionReasons: Array.Empty<string>());
            }

            if (generalDiag != null
                && generalDiag.IsStructurallyValid
                && (generalDiag.UsageKind == OfficialSimUsageKind.ErrorDiagnostic
                    || generalDiag.UsageKind == OfficialSimUsageKind.IllegalCommandDiagnostic))
            {
                if (rejections.Count == 0)
                    rejections.Add("NON_NORMAL_DIAGNOSTIC:" + generalDiag.UsageKind);
                return new OfficialConsumerValidationReport(
                    true, generalStrict, requestCheck, generalDiag.UsageKind, false, false, false, false, rejections);
            }

            if (rejections.Count == 0 && generalStrict != null)
            {
                foreach (string issue in generalStrict.Issues)
                    rejections.Add("GENERAL_VALIDATION:" + issue);
            }
            if (rejections.Count == 0)
                rejections.Add("REJECTED_UNCLASSIFIED");

            return new OfficialConsumerValidationReport(
                true, generalStrict, requestCheck, OfficialSimUsageKind.Rejected, false, false, false, false, rejections);
        }

        // ---------- 2. Wilson 95% 신뢰구간 ----------

        public static WilsonInterval ComputeWilson95(int wins, int trials, double z = WilsonInterval.Z95)
        {
            if (trials <= 0)
                return new WilsonInterval(wins, trials, z, false, "ZERO_OR_NEGATIVE_DENOMINATOR", null, null, null, null, null);
            if (wins < 0)
                return new WilsonInterval(wins, trials, z, false, "NEGATIVE_WINS", null, null, null, null, null);
            if (wins > trials)
                return new WilsonInterval(wins, trials, z, false, "WINS_EXCEED_TRIALS", null, null, null, null, null);
            if (double.IsNaN(z) || double.IsInfinity(z) || z <= 0.0)
                return new WilsonInterval(wins, trials, z, false, "INVALID_Z", null, null, null, null, null);

            double n = trials;
            double p = wins / n;
            double z2 = z * z;
            double denom = 1.0 + (z2 / n);
            double center = (p + (z2 / (2.0 * n))) / denom;
            double rad = (p * (1.0 - p) / n) + (z2 / (4.0 * n * n));
            if (rad < 0.0) rad = 0.0;
            double halfWidth = (z * Math.Sqrt(rad)) / denom;
            double lower = Math.Max(0.0, center - halfWidth);
            double upper = Math.Min(1.0, center + halfWidth);

            return new WilsonInterval(wins, trials, z, true, null, p, center, halfWidth, lower, upper);
        }

        // ---------- 3. CRN 쌍대 비교 (PM-F03 설정 드리프트·정책 버전/시드 검증 강화) ----------

        public static CrnComparisonReport ComputeCrnFromPairs(
            string metricName,
            string sampleUnit,
            string groupALabel,
            string groupBLabel,
            string intendedDeltaDescription,
            IEnumerable<CrnPairObservation> rawPairs,
            int missingPairs = 0,
            int duplicatePairs = 0,
            int ineligibleResults = 0,
            int settingDriftCount = 0,
            IEnumerable<string> extraDiagnostics = null)
        {
            var ordered = (rawPairs ?? Array.Empty<CrnPairObservation>())
                .Where(p => p != null)
                .OrderBy(p => p.ClassId, StringComparer.Ordinal)
                .ThenBy(p => p.PolicyId, StringComparer.Ordinal)
                .ThenBy(p => p.Seed)
                .ToArray();

            var diagnostics = new List<string>(extraDiagnostics ?? Array.Empty<string>());
            int n = ordered.Length;
            if (n == 0)
            {
                return new CrnComparisonReport(
                    metricName, sampleUnit, groupALabel, groupBLabel, intendedDeltaDescription,
                    0, missingPairs, duplicatePairs, ineligibleResults, settingDriftCount,
                    false, false, null, null, null, "ZERO_VALID_PAIRS", ordered, diagnostics);
            }

            double sum = 0.0;
            for (int i = 0; i < n; i++)
                sum += ordered[i].Difference;
            double mean = sum / n;

            if (n < 2)
            {
                diagnostics.Add("SE_REQUIRES_AT_LEAST_2_PAIRS");
                return new CrnComparisonReport(
                    metricName, sampleUnit, groupALabel, groupBLabel, intendedDeltaDescription,
                    n, missingPairs, duplicatePairs, ineligibleResults, settingDriftCount,
                    true, false, mean, null, null, "INSUFFICIENT_PAIRS_FOR_SE_N_LT_2", ordered, diagnostics);
            }

            double sqSum = 0.0;
            for (int i = 0; i < n; i++)
            {
                double diff = ordered[i].Difference - mean;
                sqSum += diff * diff;
            }
            double sampleStdDev = Math.Sqrt(sqSum / (n - 1));
            double se = sampleStdDev / Math.Sqrt(n);

            return new CrnComparisonReport(
                metricName, sampleUnit, groupALabel, groupBLabel, intendedDeltaDescription,
                n, missingPairs, duplicatePairs, ineligibleResults, settingDriftCount,
                true, true, mean, sampleStdDev, se, null, ordered, diagnostics);
        }

        public static CrnComparisonReport CompareCrnInputs(
            string metricName,
            string sampleUnit,
            string groupALabel,
            string groupBLabel,
            string intendedDeltaDescription,
            IEnumerable<OfficialValidatedRunInput> groupA,
            IEnumerable<OfficialValidatedRunInput> groupB,
            Func<OfficialValidatedRunInput, OfficialConsumerValidationReport, double?> metricSelector,
            bool requireSamePolicyId = true,
            bool requireSameContentFingerprint = true,
            bool requireBoundaryStates = false,
            bool requireSamePolicyVersionAndSeed = true,
            bool rejectFixtureMixing = true)
        {
            if (metricSelector == null) throw new ArgumentNullException(nameof(metricSelector));

            var diagnostics = new List<string>();
            int ineligible = 0;
            int duplicates = 0;
            int settingDrift = 0;

            var mapA = IndexCrnGroup(groupA, "A", requireSamePolicyId, requireBoundaryStates, ref ineligible, ref duplicates, diagnostics);
            var mapB = IndexCrnGroup(groupB, "B", requireSamePolicyId, requireBoundaryStates, ref ineligible, ref duplicates, diagnostics);

            var allKeys = new SortedSet<string>(mapA.Keys, StringComparer.Ordinal);
            allKeys.UnionWith(mapB.Keys);

            int missing = 0;
            var pairs = new List<CrnPairObservation>();

            foreach (string key in allKeys)
            {
                bool hasA = mapA.TryGetValue(key, out var itemA);
                bool hasB = mapB.TryGetValue(key, out var itemB);
                if (!hasA || !hasB)
                {
                    missing++;
                    diagnostics.Add($"MISSING_PAIR:{key}:hasA={hasA},hasB={hasB}");
                    continue;
                }

                if (rejectFixtureMixing && itemA.Input.SourceKind != itemB.Input.SourceKind)
                {
                    settingDrift++;
                    diagnostics.Add($"SOURCE_KIND_MISMATCH:{key}:{itemA.Input.SourceKind}_vs_{itemB.Input.SourceKind}");
                    continue;
                }

                var sA = itemA.Input.Result.AppliedSettings;
                var sB = itemB.Input.Result.AppliedSettings;
                bool policyDrift = requireSamePolicyId && requireSamePolicyVersionAndSeed
                    && (!string.Equals(sA.PolicyVersion, sB.PolicyVersion, StringComparison.Ordinal)
                        || sA.AppliedPolicySeed != sB.AppliedPolicySeed);

                if (sA.Scope != sB.Scope
                    || sA.MaxFloor != sB.MaxFloor
                    || sA.IsStandaloneBattle != sB.IsStandaloneBattle
                    || sA.BattleTurnLimit != sB.BattleTurnLimit
                    || sA.ActionsPerTurnLimit != sB.ActionsPerTurnLimit
                    || sA.RunCommandLimit != sB.RunCommandLimit
                    || policyDrift
                    || (requireSameContentFingerprint && !string.Equals(sA.ContentFingerprint, sB.ContentFingerprint, StringComparison.Ordinal)))
                {
                    settingDrift++;
                    diagnostics.Add($"UNINTENDED_SETTING_DRIFT:{key}");
                    continue;
                }

                double? valA = metricSelector(itemA.Input, itemA.Validation);
                double? valB = metricSelector(itemB.Input, itemB.Validation);
                if (!valA.HasValue || !valB.HasValue || double.IsNaN(valA.Value) || double.IsNaN(valB.Value))
                {
                    ineligible++;
                    diagnostics.Add($"UNCOMPUTABLE_METRIC_FOR_PAIR:{key}");
                    continue;
                }

                pairs.Add(new CrnPairObservation(
                    sA.Seed,
                    sA.ClassId,
                    requireSamePolicyId ? sA.PolicyId : $"{sA.PolicyId}_vs_{sB.PolicyId}",
                    valA.Value,
                    valB.Value));
            }

            return ComputeCrnFromPairs(
                metricName, sampleUnit, groupALabel, groupBLabel, intendedDeltaDescription,
                pairs, missing, duplicates, ineligible, settingDrift, diagnostics);
        }

        private sealed class IndexedCrnItem
        {
            public OfficialValidatedRunInput Input;
            public OfficialConsumerValidationReport Validation;
        }

        private static Dictionary<string, IndexedCrnItem> IndexCrnGroup(
            IEnumerable<OfficialValidatedRunInput> inputs,
            string sideLabel,
            bool includePolicyInKey,
            bool requireBoundaryStates,
            ref int ineligible,
            ref int duplicates,
            List<string> diagnostics)
        {
            var map = new Dictionary<string, IndexedCrnItem>(StringComparer.Ordinal);
            var duplicateKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var input in (inputs ?? Array.Empty<OfficialValidatedRunInput>()))
            {
                var val = ValidateInput(input, requireBoundaryStates);
                if (!val.IsAcceptedForOfficialStats)
                {
                    ineligible++;
                    diagnostics.Add($"INELIGIBLE_{sideLabel}:{string.Join(",", val.RejectionReasons)}");
                    continue;
                }
                var s = input.Result.AppliedSettings;
                string key = includePolicyInKey ? $"{s.ClassId}|{s.PolicyId}|{s.Seed}" : $"{s.ClassId}|{s.Seed}";
                if (map.ContainsKey(key) || duplicateKeys.Contains(key))
                {
                    duplicates++;
                    duplicateKeys.Add(key);
                    map.Remove(key);
                    diagnostics.Add($"DUPLICATE_{sideLabel}:{key}");
                    continue;
                }
                map[key] = new IndexedCrnItem { Input = input, Validation = val };
            }
            return map;
        }

        // ---------- 4. Entropy 및 HHI ----------

        public static DiversityMetrics ComputeDiversity(
            IReadOnlyDictionary<string, int> categoryCounts,
            int unclassifiedCount = 0,
            string scopeLabel = "diversity")
        {
            var sorted = new SortedDictionary<string, int>(StringComparer.Ordinal);
            if (categoryCounts != null)
            {
                foreach (var kv in categoryCounts)
                {
                    if (kv.Value < 0)
                        return new DiversityMetrics(scopeLabel, categoryCounts.Count, 0, unclassifiedCount, null, false, false, null, null, "NEGATIVE_CATEGORY_COUNT:" + kv.Key, null);
                    sorted[kv.Key ?? string.Empty] = kv.Value;
                }
            }

            int k = sorted.Count;
            int total = 0;
            foreach (var kv in sorted) total += kv.Value;

            if (k == 0)
                return new DiversityMetrics(scopeLabel, 0, total, unclassifiedCount, null, false, false, null, null, "ZERO_CATEGORIES_K_EQ_0", null);
            if (total == 0)
                return new DiversityMetrics(scopeLabel, k, 0, unclassifiedCount, null, false, false, null, null, "ZERO_OBSERVATIONS", null);

            var probs = new Dictionary<string, double>(StringComparer.Ordinal);
            double probSum = 0.0;
            double hhi = 0.0;
            double shannon = 0.0;

            foreach (var kv in sorted)
            {
                double p = (double)kv.Value / total;
                probs[kv.Key] = p;
                probSum += p;
                hhi += p * p;
                if (p > 0.0) shannon -= p * Math.Log(p);
            }

            if (k == 1)
            {
                return new DiversityMetrics(scopeLabel, k, total, unclassifiedCount, probSum, false, true, null, hhi, "SINGLE_CATEGORY_K_EQ_1_LN_K_ZERO", probs);
            }

            double hNorm = shannon / Math.Log(k);
            if (hNorm < 0.0 && hNorm > -1e-12) hNorm = 0.0;
            if (hNorm > 1.0 && hNorm < 1.0 + 1e-12) hNorm = 1.0;

            return new DiversityMetrics(scopeLabel, k, total, unclassifiedCount, probSum, true, true, hNorm, hhi, null, probs);
        }

        // ---------- 5. 시작 유물 기여도 G0/G1/G2 (PM-F05 공식 4클래스 검증 + 실제 대응 CI 산출) ----------

        /// <summary>클래스 요약 관측 기반 점추정 평가 (PM-F05: 공식 4클래스 중복·누락·비공식 검증, 요약 입력만으로 CI 합격 불가).</summary>
        public static StartingRelicContributionReport EvaluateStartingRelicContribution(
            IEnumerable<StartingRelicClassObservation> observations)
        {
            var obsList = (observations ?? Array.Empty<StartingRelicClassObservation>()).Where(o => o != null).ToArray();
            var notes = new List<string>();
            if (obsList.Length == 0)
            {
                return new StartingRelicContributionReport(
                    Array.Empty<StartingRelicClassResult>(), false, false, 0,
                    null, null, null, null, false, false, false, false, false,
                    "UNMEASURED_PENDING_G0_G1_G2_EXPERIMENT",
                    new[] { "No G0/G1/G2 starting relic observations supplied; official measurement pending downstream execution." });
            }

            var seenClasses = new HashSet<string>(StringComparer.Ordinal);
            bool hasDuplicateClass = false;
            bool hasNonOfficialClass = false;
            foreach (var o in obsList)
            {
                if (!OfficialClassSet.Contains(o.ClassId))
                {
                    hasNonOfficialClass = true;
                    notes.Add("NON_OFFICIAL_CLASS:" + o.ClassId);
                }
                if (!seenClasses.Add(o.ClassId))
                {
                    hasDuplicateClass = true;
                    notes.Add("DUPLICATE_CLASS:" + o.ClassId);
                }
            }

            bool hasExact4 = !hasDuplicateClass && !hasNonOfficialClass
                && seenClasses.Count == 4 && OfficialClasses.All(seenClasses.Contains);
            if (!hasExact4)
                notes.Add("INVALID_CLASS_SET_REQUIRES_EXACT_BEA_ELE_HOL_NEC");

            var ordered = obsList.OrderBy(o => o.ClassId, StringComparer.Ordinal).ToArray();
            var temp = new List<(StartingRelicClassObservation Obs, WilsonInterval W0, WilsonInterval W1, WilsonInterval W2, double? Delta20, double? Delta21, decimal? ExactDelta20)>();
            bool allDeltasComputable = true;
            bool hasNonPositive = false;

            foreach (var o in ordered)
            {
                var w0 = ComputeWilson95(o.WinsG0, o.TrialsG0);
                var w1 = ComputeWilson95(o.WinsG1, o.TrialsG1);
                var w2 = ComputeWilson95(o.WinsG2, o.TrialsG2);
                double? d20 = (w2.RawRate.HasValue && w0.RawRate.HasValue) ? w2.RawRate.Value - w0.RawRate.Value : (double?)null;
                double? d21 = (w2.RawRate.HasValue && w1.RawRate.HasValue) ? w2.RawRate.Value - w1.RawRate.Value : (double?)null;
                decimal? exactD20 = (w2.IsComputable && w0.IsComputable)
                    ? ((decimal)o.WinsG2 / o.TrialsG2) - ((decimal)o.WinsG0 / o.TrialsG0)
                    : (decimal?)null;
                if (!d20.HasValue || !exactD20.HasValue) allDeltasComputable = false;
                else if (exactD20.Value <= 0m) hasNonPositive = true;
                temp.Add((o, w0, w1, w2, d20, d21, exactD20));
            }

            double? meanDeltaW = allDeltasComputable && hasExact4 ? temp.Sum(t => t.Delta20.Value) / 4.0 : (double?)null;
            decimal? exactMeanDeltaW = allDeltasComputable && hasExact4 ? temp.Sum(t => t.ExactDelta20.Value) / 4m : (decimal?)null;
            bool meanPositive = exactMeanDeltaW.HasValue && exactMeanDeltaW.Value > 0m;

            var results = new List<StartingRelicClassResult>(temp.Count);
            foreach (var t in temp)
            {
                double? rel = null;
                bool meetsRelClass = false;
                if (t.ExactDelta20.HasValue && meanPositive && !hasNonPositive)
                {
                    decimal exactRel = 100m * t.ExactDelta20.Value / exactMeanDeltaW.Value;
                    rel = (double)exactRel;
                    meetsRelClass = exactRel >= 90m && exactRel <= 110m;
                }
                results.Add(new StartingRelicClassResult(
                    t.Obs.ClassId, t.W0, t.W1, t.W2, t.Delta20, t.Delta21, rel, t.Obs.AuxiliaryRoundReductionG2VsG0, meetsRelClass));
            }

            bool isRatioComputable = allDeltasComputable && hasExact4 && !hasNonPositive;
            double? ratio = null;
            bool meetsRatio = false;
            if (isRatioComputable)
            {
                decimal maxD = temp.Max(t => t.ExactDelta20.Value);
                decimal minD = temp.Min(t => t.ExactDelta20.Value);
                decimal exactRatio = maxD / minD;
                ratio = (double)exactRatio;
                meetsRatio = exactRatio <= 1.22m;
            }
            else if (hasNonPositive)
            {
                notes.Add("ABNORMAL_NON_POSITIVE_DELTA_W_DETECTED");
            }

            bool meetsRel = isRatioComputable && results.All(r => r.MeetsRelative90To110);
            notes.Add("SUMMARY_ONLY_INPUT_NO_PAIRED_CI: Official CI verdict requires paired per-seed G0/G1/G2 observations.");

            string status;
            if (!hasExact4) status = "INVALID_CLASS_SET";
            else if (!allDeltasComputable) status = "UNCOMPUTABLE_MISSING_DENOMINATOR";
            else if (hasNonPositive) status = "ABNORMAL_NON_POSITIVE_DELTA_W";
            else if (meetsRel && meetsRatio) status = "POINT_ESTIMATE_MET_CI_VERIFICATION_PENDING";
            else status = "POINT_ESTIMATE_NOT_MET";

            return new StartingRelicContributionReport(
                results, hasExact4, isPairedExperiment: false, pairedSeedCount: 0,
                meanDeltaW, ratio, null, null, hasNonPositive, isRatioComputable, meetsRel, meetsRatio,
                isOfficialConfidenceIntervalVerdictSatisfied: false,
                status: status, notes: notes);
        }

        private static double PairedBinarySe(double[] diffs, double mean)
        {
            double sq = 0.0;
            for (int i = 0; i < diffs.Length; i++)
            {
                double d = diffs[i] - mean;
                sq += d * d;
            }
            return Math.Sqrt(sq / (diffs.Length - 1)) / Math.Sqrt(diffs.Length);
        }

        // ---------- 6. 전체 통계·다차원 집계·보고 엔진 ----------

        public static OfficialStatisticsReport Evaluate(OfficialStatisticsEvaluationRequest request)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            var sw = Stopwatch.StartNew();

            var catalog = request.Catalog ?? DesignDataFiles.LoadOfficial();
            var officialCardSet = new HashSet<string>(catalog.OfficialCardIds, StringComparer.Ordinal);
            var officialTrapCards = catalog.OfficialCardIds
                .Select(id => catalog.Cards.Get(id))
                .Where(c => c != null && c.Trap != null)
                .OrderBy(c => c.Id, StringComparer.Ordinal)
                .ToArray();

            var rawInputs = (request.Inputs ?? Array.Empty<OfficialValidatedRunInput>()).ToArray();
            var orderedInputs = rawInputs
                .Select((inp, idx) => new { Input = inp, Key = BuildDeterministicSortKey(inp), OriginalIndex = idx })
                .OrderBy(x => x.Key, StringComparer.Ordinal)
                .ThenBy(x => x.OriginalIndex)
                .Select(x => x.Input)
                .ToArray();

            int requestedRuns = request.SeedPlan != null ? request.SeedPlan.Entries.Count : orderedInputs.Length;
            int executedRuns = orderedInputs.Length;

            // PM-F03: 시드 계획 대비 누락·중복·미계획(Unplanned) 추가 실행 검출
            int missingResults = 0;
            int duplicateResults = 0;
            int unplannedResults = 0;
            var invalidationReasons = new List<string>();
            if (request.SeedPlan != null)
            {
                if (!request.SeedPlan.IsValid)
                {
                    if (request.SeedPlan.OverlappingExploreHoldoutSeeds.Count > 0)
                        invalidationReasons.Add("SEED_PLAN_EXPLORE_HOLDOUT_OVERLAP:" + string.Join(",", request.SeedPlan.OverlappingExploreHoldoutSeeds));
                    if (request.SeedPlan.DuplicateEntryKeys.Count > 0)
                        invalidationReasons.Add("SEED_PLAN_DUPLICATE_ENTRIES:" + request.SeedPlan.DuplicateEntryKeys.Count);
                    if (request.SeedPlan.OutOfRangeOfficialSeeds.Count > 0)
                        invalidationReasons.Add("SEED_PLAN_OUT_OF_RANGE:" + string.Join(",", request.SeedPlan.OutOfRangeOfficialSeeds));
                    if (request.SeedPlan.InvalidClassOrPolicyEntries.Count > 0)
                        invalidationReasons.Add("SEED_PLAN_INVALID_CLASS_OR_POLICY:" + string.Join(",", request.SeedPlan.InvalidClassOrPolicyEntries));
                }

                var plannedKeys = new HashSet<string>(request.SeedPlan.Entries.Select(e => e.CanonicalKey), StringComparer.Ordinal);
                var observedKeyCounts = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var inp in orderedInputs)
                {
                    string k = BuildSeedPlanMatchKey(inp);
                    if (k == null) { unplannedResults++; continue; }
                    if (!plannedKeys.Contains(k))
                    {
                        unplannedResults++;
                        continue;
                    }
                    observedKeyCounts[k] = observedKeyCounts.TryGetValue(k, out int c) ? c + 1 : 1;
                }

                foreach (var entry in request.SeedPlan.Entries)
                {
                    if (!observedKeyCounts.TryGetValue(entry.CanonicalKey, out int count) || count == 0)
                        missingResults++;
                    else if (count > 1)
                        duplicateResults += (count - 1);
                }
            }
            else
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var inp in orderedInputs)
                {
                    string k = BuildSeedPlanMatchKey(inp);
                    if (k != null && !seen.Add(k))
                        duplicateResults++;
                }
            }

            if (missingResults > 0) invalidationReasons.Add($"MISSING_RESULTS_COUNT:{missingResults}");
            if (duplicateResults > 0) invalidationReasons.Add($"DUPLICATE_RESULTS_COUNT:{duplicateResults}");
            if (unplannedResults > 0) invalidationReasons.Add($"UNPLANNED_EXTRA_RESULTS_COUNT:{unplannedResults}");

            var validations = new List<OfficialConsumerValidationReport>(orderedInputs.Length);
            var processed = new List<ProcessedRunRecord>(orderedInputs.Length);
            var legacyCardRejections = new SortedSet<string>(StringComparer.Ordinal);

            int validResults = 0, eligibleFullRuns = 0, fullRun45Completed = 0;
            int wins = 0, defeats = 0, forfeits = 0, scopedRuns = 0, standaloneBattles = 0, technicalIncompletions = 0;
            int errors = 0, illegalCommands = 0, rejected = 0, tcr1Invalidated = 0, fixtureExcluded = 0;
            int naturalBotRuns = 0, preparedFixtureRuns = 0;
            int longBattlesR20Plus = 0, unfinishedR20Plus = 0, totalBattlesObserved = 0;

            bool requireNaturalOnly = request.RequireOfficialNaturalBotOnly || (request.SeedPlan != null && request.SeedPlan.IsOfficialValidationPlan);

            foreach (var inp in orderedInputs)
            {
                if (inp != null)
                {
                    if (inp.SourceKind == OfficialRunSourceKind.NaturalBotSimulation) naturalBotRuns++;
                    else if (inp.SourceKind == OfficialRunSourceKind.PreparedTestFixture) preparedFixtureRuns++;
                }

                var val = ValidateInput(inp, request.RequireBoundaryStates);
                validations.Add(val);

                // PM-F03: 공식 자연 봇 측정에 Fixture 혼입 차단
                if (requireNaturalOnly && inp != null && inp.SourceKind == OfficialRunSourceKind.PreparedTestFixture)
                {
                    fixtureExcluded++;
                    processed.Add(new ProcessedRunRecord { Input = inp, Validation = val, IsFixtureExcluded = true });
                    continue;
                }

                // PM-F01: 완전한 TCR-1 반사실/귀속 검증 (불완전 이벤트 로그 단독 경로는 무효화)
                Tcr1RunEvaluation tcr1 = null;
                bool tcr1Mismatch = false;
                if (inp != null && inp.Tcr1BattleInputs != null && inp.Tcr1BattleInputs.Count > 0)
                {
                    tcr1 = OfficialTcr1Engine.EvaluateRun(inp.Tcr1BattleInputs, inp.RunStrategyContext);
                    // EXEC-03 PM-F01: 텔레메트리가 바로 이 실행의 전투들에서 나왔을 때만 귀속을 인정한다.
                    if (!tcr1.IsValid || OfficialTcr1Engine.VerifyRunBinding(inp.Result, inp.Telemetry).Count > 0
                        || !inp.Tcr1BattleInputs.SequenceEqual(inp.Telemetry.Battles.Select(b => b.Tcr1Input)))
                        tcr1Mismatch = true;
                }
                else if (val.IsAcceptedForOfficialStats && inp.Result != null && inp.Result.Battles.Count > 0)
                {
                    // 관측자(반사실 v0..v3) 없이 이벤트 로그만 있는 경우: HasCompleteCounterfactuals=false -> 공식 TCR-1 무효화 (PM-F01)
                    tcr1 = OfficialTcr1Engine.ExtractEventLogAttribution(inp.Result, catalog, out bool hasFull);
                    if (!hasFull || !tcr1.IsValid)
                        tcr1Mismatch = true;
                }

                bool isTcr1InvalidatedRun = false;
                if (tcr1Mismatch)
                {
                    tcr1Invalidated++;
                    isTcr1InvalidatedRun = true;
                }
                else
                {
                    switch (val.EffectiveUsageKind)
                    {
                        case OfficialSimUsageKind.FullRun:
                            validResults++;
                            eligibleFullRuns++;
                            if (inp.Result.NodesCompleted >= 45) fullRun45Completed++;
                            if (val.IsFullRunVictory) wins++;
                            else if (inp.Result.Outcome == OfficialSimOutcome.Forfeited) forfeits++;
                            else defeats++;
                            break;
                        case OfficialSimUsageKind.ScopedRun:
                            validResults++;
                            scopedRuns++;
                            break;
                        case OfficialSimUsageKind.StandaloneBattle:
                            validResults++;
                            standaloneBattles++;
                            break;
                        case OfficialSimUsageKind.TechnicalIncompletion:
                            validResults++;
                            technicalIncompletions++;
                            break;
                        case OfficialSimUsageKind.ErrorDiagnostic:
                            errors++;
                            break;
                        case OfficialSimUsageKind.IllegalCommandDiagnostic:
                            illegalCommands++;
                            break;
                        default:
                            rejected++;
                            break;
                    }
                }

                if (inp != null && inp.Result != null)
                {
                    if (val.IsAcceptedForOfficialStats && !isTcr1InvalidatedRun)
                    {
                        foreach (var b in inp.Result.Battles)
                        {
                            totalBattlesObserved++;
                            if (b.Turns >= 20) longBattlesR20Plus++;
                            if (b.Turns >= 20 && b.SimOutcome == OfficialSimOutcome.Unfinished) unfinishedR20Plus++;
                        }
                    }
                    foreach (string cid in inp.Result.FinalDeckCardIds)
                    {
                        if (!string.IsNullOrEmpty(cid) && !officialCardSet.Contains(cid))
                            legacyCardRejections.Add("DECK_NON_OFFICIAL_CARD:" + cid);
                    }
                    foreach (var offer in inp.CardOffers)
                    {
                        if (!string.IsNullOrEmpty(offer.CardId) && !officialCardSet.Contains(offer.CardId))
                            legacyCardRejections.Add("OFFER_NON_OFFICIAL_CARD:" + offer.CardId);
                    }
                }

                processed.Add(new ProcessedRunRecord
                {
                    Input = inp,
                    Validation = val,
                    Tcr1 = tcr1,
                    IsTcr1Invalidated = isTcr1InvalidatedRun
                });
            }

            if (tcr1Invalidated > 0) invalidationReasons.Add($"TCR1_INVALIDATED_RUNS:{tcr1Invalidated}");
            if (fixtureExcluded > 0) invalidationReasons.Add($"FIXTURE_CONTAMINATION_EXCLUDED:{fixtureExcluded}");
            if (errors > 0) invalidationReasons.Add($"ERROR_DIAGNOSTIC_RUNS:{errors}");
            if (illegalCommands > 0) invalidationReasons.Add($"ILLEGAL_COMMAND_RUNS:{illegalCommands}");
            if (rejected > 0) invalidationReasons.Add($"REJECTED_RUNS:{rejected}");
            if (legacyCardRejections.Count > 0) invalidationReasons.Add($"LEGACY_CARD_ID_DETECTED:{legacyCardRejections.Count}");

            int totalErrorsAndInvalid = errors + illegalCommands + rejected + tcr1Invalidated + fixtureExcluded;
            bool isMeasurementValid = executedRuns > 0
                && totalErrorsAndInvalid == 0
                && missingResults == 0
                && duplicateResults == 0
                && unplannedResults == 0
                && legacyCardRejections.Count == 0
                && (request.SeedPlan == null || request.SeedPlan.IsValid);

            var perMetricDenoms = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["FullRunWinRate"] = eligibleFullRuns,
                ["FullRun45NodeCompletionRate"] = eligibleFullRuns,
                ["ValidResults"] = validResults,
                ["ExecutedRuns"] = executedRuns,
                ["RequestedRuns"] = requestedRuns,
                ["ScopedRuns"] = scopedRuns,
                ["StandaloneBattles"] = standaloneBattles,
                ["TechnicalIncompletions"] = technicalIncompletions,
                ["UnplannedResults"] = unplannedResults,
                ["FixtureExcludedRuns"] = fixtureExcluded,
                ["TotalBattlesObserved"] = totalBattlesObserved,
                ["Tcr1ValidRuns"] = processed.Count(p => p.Tcr1 != null && p.Tcr1.IsValid && p.Validation.IsAcceptedForOfficialStats && !p.IsFixtureExcluded)
            };

            var population = new OfficialPopulationSummary(
                requestedRuns, executedRuns, validResults, eligibleFullRuns, fullRun45Completed,
                wins, defeats, forfeits, scopedRuns, standaloneBattles, technicalIncompletions,
                errors, illegalCommands, rejected, missingResults, duplicateResults, unplannedResults,
                fixtureExcluded, tcr1Invalidated, perMetricDenoms, isMeasurementValid, invalidationReasons);

            var overallWinRate = ComputeWilson95(wins, eligibleFullRuns);

            var byClass = BuildSlices("Class", processed, p => p.ClassKey);
            var byPolicy = BuildSlices("Policy", processed, p => p.PolicyKey);
            var byClassPolicy = BuildSlices("ClassPolicy", processed, p => $"{p.ClassKey}|{p.PolicyKey}");
            var byScope = BuildSlices("Scope", processed, p => p.ScopeKey);
            var byTermination = BuildSlices("TerminationKind", processed, p => p.TerminationKey);

            var accepted = processed.Where(p => p.Validation.IsAcceptedForOfficialStats && !p.IsTcr1Invalidated && !p.IsFixtureExcluded).ToArray();
            var acceptedFullRuns = accepted.Where(p => p.Validation.IsFullRunEligible).ToArray();
            var humanObs = (request.HumanPlayObservations ?? Array.Empty<OfficialHumanPlayObservation>()).Where(h => h != null).ToArray();

            var byFloor = BuildFloorSlices(accepted);
            var byBoss = BuildBossSlices(accepted, catalog);
            var byCard = BuildCardStats(accepted, acceptedFullRuns, officialCardSet);
            var byRelic = BuildRelicStats(accepted, acceptedFullRuns, catalog);
            var byTrap = BuildTrapStats(accepted, acceptedFullRuns, officialTrapCards);
            var trapField = BuildTrapFieldSummary(accepted);
            var tcr1Summary = BuildTcr1Summary(processed);
            var timingSummary = BuildTimingSummary(accepted, humanObs);

            var cardPickCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var c in byCard)
                if (c.PickedCount > 0) cardPickCounts[c.CardId] = c.PickedCount;
            var cardDiversity = ComputeDiversity(cardPickCounts, 0, "CardSelectionDiversity");

            var strategyCountsForDiv = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var kv in tcr1Summary.StrategyCounts)
                if (kv.Key != Tcr1StrategyClass.Unclassifiable && kv.Value > 0) strategyCountsForDiv[kv.Key.ToString()] = kv.Value;
            var strategyDiversity = ComputeDiversity(strategyCountsForDiv, tcr1Summary.UnclassifiableRuns, "StrategyDiversity");

            var startingRelicReport = (request.StartingRelicPairedObservations != null && request.StartingRelicPairedObservations.Count > 0)
                ? EvaluateStartingRelicPaired(request.StartingRelicPairedObservations, request.StartingRelicStage2Plan, request.StartingRelicStage1Observations)
                : EvaluateStartingRelicContribution(request.StartingRelicObservations);

            // PM-F03: 공식 대규모 측정 완료 여부는 호출자 플래그가 아니라 실제 적격 근거에서만 도출
            // EXEC-03 PM-F03: 합계가 아니라 클래스 4종 × 정책 3종의 12칸이 각각 5,000개 대응 홀드아웃 시드를 채워야 한다.
            var sampleReport = OfficialSampleEligibility.Evaluate(
                processed.Where(p => p.Input != null).Select(p => OfficialSampleFact.From(p.Input, p.Validation, p.IsTcr1Invalidated)), catalog.ContentFingerprint);
            bool derivedOfficialLargeScale = isMeasurementValid
                && preparedFixtureRuns == 0
                && request.SeedPlan != null
                && request.SeedPlan.IsOfficialValidationPlan
                && request.SeedPlan.HoldoutSeeds.Count > 0
                && sampleReport.IsSatisfied;

            bool includesHuman = humanObs.Length > 0 || accepted.Any(p => p.Input.SourceKind == OfficialRunSourceKind.HumanPlay);
            var crnReports = request.CrnComparisons ?? Array.Empty<CrnComparisonReport>();
            var rd21Items = BuildRd21Items16(new Rd21Inputs
            {
                Population = population, Accepted = accepted, ByClass = byClass, ByFloor = byFloor, ByBoss = byBoss, ByCard = byCard, ByRelic = byRelic,
                StrategyDiversity = strategyDiversity, Tcr1 = tcr1Summary, StartingRelic = startingRelicReport, Crn = crnReports, Human = humanObs,
                Sample = sampleReport, Catalog = catalog
            });

            sw.Stop();
            var nonDetMeta = new OfficialReportNonDeterministicMetadata(
                DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
                sw.Elapsed.TotalMilliseconds,
                timingSummary);

            return new OfficialStatisticsReport(
                request.RequestId,
                request.ProductCommit,
                catalog.ContentFingerprint,
                request.SeedPlan,
                population,
                overallWinRate,
                validations,
                byClass, byPolicy, byClassPolicy, byScope, byTermination,
                byFloor, byBoss, byCard, byRelic, byTrap,
                tcr1Summary, cardDiversity, strategyDiversity, startingRelicReport,
                crnReports,
                rd21Items,
                derivedOfficialLargeScale,
                includesHuman,
                humanObs.Length,
                naturalBotRuns,
                preparedFixtureRuns,
                longBattlesR20Plus,
                totalBattlesObserved,
                request.ReproductionRecipe,
                legacyCardRejections,
                nonDetMeta,
                unfinishedR20Plus,
                sampleReport,
                trapField);
        }

        // ---------- 7. PM-F09 전체 결정적 JSON 보고 직렬화 ----------

        public static string ToCanonicalJson(OfficialStatisticsReport report, bool includeNonDeterministicMetadata = false)
        {
            if (report == null) throw new ArgumentNullException(nameof(report));
            using (var ms = new MemoryStream())
            {
                using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true }))
                {
                    w.WriteStartObject();
                    w.WriteString("schemaVersion", report.SchemaVersion);
                    w.WriteString("requestId", report.RequestId);
                    w.WriteString("productCommit", report.ProductCommit);
                    w.WriteString("contentFingerprint", report.ContentFingerprint);
                    w.WriteBoolean("isStaticEvaluation", report.IsStaticEvaluation);
                    w.WriteBoolean("isOfficialLargeScaleMeasurement", report.IsOfficialLargeScaleMeasurement);
                    w.WriteBoolean("includesHumanPlaytest", report.IncludesHumanPlaytest);
                    w.WriteNumber("humanPlayObservationCount", report.HumanPlayObservationCount);
                    w.WriteNumber("naturalBotRunCount", report.NaturalBotRunCount);
                    w.WriteNumber("preparedFixtureRunCount", report.PreparedFixtureRunCount);
                    w.WriteNumber("longBattlesR20PlusCount", report.LongBattlesR20PlusCount);
                    w.WriteNumber("totalBattlesObserved", report.TotalBattlesObserved);
                    WriteNullableDouble(w, "longBattlesR20PlusRate", report.LongBattlesR20PlusRate);
                    w.WriteNumber("unfinishedR20PlusCount", report.UnfinishedR20PlusCount);
                    WriteNullableDouble(w, "unfinishedR20PlusRate", report.UnfinishedR20PlusRate);
                    w.WriteBoolean("unfinishedR20PlusAlert", report.UnfinishedR20PlusAlert);
                    w.WriteString("reproductionRecipe", report.ReproductionRecipe);

                    // 시드 계획
                    w.WritePropertyName("seedPlan");
                    if (report.SeedPlan == null)
                    {
                        w.WriteNullValue();
                    }
                    else
                    {
                        w.WriteStartObject();
                        w.WriteString("planId", report.SeedPlan.PlanId);
                        w.WriteBoolean("isOfficialValidationPlan", report.SeedPlan.IsOfficialValidationPlan);
                        w.WriteBoolean("isValid", report.SeedPlan.IsValid);
                        w.WriteNumber("entryCount", report.SeedPlan.Entries.Count);
                        w.WriteNumber("exploreSeedCount", report.SeedPlan.ExploreSeeds.Count);
                        w.WriteNumber("holdoutSeedCount", report.SeedPlan.HoldoutSeeds.Count);
                        w.WriteNumber("overlapCount", report.SeedPlan.OverlappingExploreHoldoutSeeds.Count);
                        w.WriteNumber("duplicateEntryCount", report.SeedPlan.DuplicateEntryKeys.Count);
                        w.WriteNumber("outOfRangeOfficialSeedCount", report.SeedPlan.OutOfRangeOfficialSeeds.Count);
                        w.WriteEndObject();
                    }

                    // 공식 표본 12칸 판정
                    w.WritePropertyName("sampleEligibility");
                    w.WriteStartObject();
                    w.WriteString("formulaSource", OfficialSampleReport.FormulaSource);
                    w.WriteBoolean("isSatisfied", report.SampleEligibility.IsSatisfied);
                    w.WriteNumber("requiredSeedsPerCell", OfficialSampleReport.RequiredSeedsPerCell);
                    w.WriteNumber("totalEligibleRuns", report.SampleEligibility.TotalEligibleRuns);
                    w.WriteNumber("totalPairedRuns", report.SampleEligibility.TotalPairedRuns);
                    WriteStrings(w, "blockingReasons", report.SampleEligibility.BlockingReasons);
                    w.WritePropertyName("cells");
                    w.WriteStartArray();
                    foreach (var c in report.SampleEligibility.Cells)
                    {
                        w.WriteStartObject();
                        w.WriteString("comparisonGroup", c.ComparisonGroup);
                        w.WriteString("classId", c.ClassId);
                        w.WriteString("policyId", c.PolicyId);
                        w.WriteNumber("eligibleSeeds", c.EligibleSeeds);
                        w.WriteNumber("pairedSeeds", c.PairedSeeds);
                        w.WriteNumber("missingSeeds", c.MissingSeeds);
                        w.WriteNumber("duplicateSeeds", c.DuplicateSeeds);
                        w.WriteNumber("exploreRuns", c.ExploreRuns);
                        w.WriteNumber("scopedRuns", c.ScopedRuns);
                        w.WriteNumber("rejectedRuns", c.RejectedRuns);
                        w.WriteBoolean("isSatisfied", c.IsSatisfied);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                    w.WriteEndObject();

                    // 모집단·분모 전체
                    w.WritePropertyName("population");
                    w.WriteStartObject();
                    w.WriteNumber("requestedRuns", report.Population.RequestedRuns);
                    w.WriteNumber("executedRuns", report.Population.ExecutedRuns);
                    w.WriteNumber("validResults", report.Population.ValidResults);
                    w.WriteNumber("eligibleFullRuns", report.Population.EligibleFullRuns);
                    w.WriteNumber("fullRun45NodeCompletedRuns", report.Population.FullRun45NodeCompletedRuns);
                    WriteNullableDouble(w, "fullRun45NodeCompletionRate", report.Population.FullRun45NodeCompletionRate);
                    w.WriteNumber("wins", report.Population.Wins);
                    w.WriteNumber("defeats", report.Population.Defeats);
                    w.WriteNumber("forfeits", report.Population.Forfeits);
                    w.WriteNumber("scopedRuns", report.Population.ScopedRuns);
                    w.WriteNumber("standaloneBattles", report.Population.StandaloneBattles);
                    w.WriteNumber("technicalIncompletions", report.Population.TechnicalIncompletions);
                    w.WriteNumber("errors", report.Population.Errors);
                    w.WriteNumber("illegalCommands", report.Population.IllegalCommands);
                    w.WriteNumber("rejected", report.Population.Rejected);
                    w.WriteNumber("missingResults", report.Population.MissingResults);
                    w.WriteNumber("duplicateResults", report.Population.DuplicateResults);
                    w.WriteNumber("unplannedResults", report.Population.UnplannedResults);
                    w.WriteNumber("fixtureExcludedRuns", report.Population.FixtureExcludedRuns);
                    w.WriteNumber("tcr1InvalidatedRuns", report.Population.Tcr1InvalidatedRuns);
                    w.WriteNumber("mutuallyExclusiveTotal", report.Population.MutuallyExclusiveClassificationTotal);
                    WriteNullableDouble(w, "errorRate", report.Population.ErrorRate);
                    w.WriteBoolean("isMeasurementValid", report.Population.IsMeasurementValid);
                    w.WritePropertyName("invalidationReasons");
                    w.WriteStartArray();
                    foreach (string r in report.Population.MeasurementInvalidationReasons) w.WriteStringValue(r);
                    w.WriteEndArray();
                    w.WriteEndObject();

                    w.WritePropertyName("overallFullRunWinRate");
                    WriteWilson(w, report.OverallFullRunWinRate);

                    WriteSliceArray(w, "byClass", report.ByClass);
                    WriteSliceArray(w, "byPolicy", report.ByPolicy);
                    WriteSliceArray(w, "byClassPolicy", report.ByClassPolicy);
                    WriteSliceArray(w, "byScope", report.ByScope);
                    WriteSliceArray(w, "byTerminationKind", report.ByTerminationKind);

                    // 층별
                    w.WritePropertyName("byFloor");
                    w.WriteStartArray();
                    foreach (var f in report.ByFloor)
                    {
                        w.WriteStartObject();
                        w.WriteNumber("floor", f.Floor);
                        w.WriteNumber("reachedRuns", f.ReachedRuns);
                        w.WriteNumber("clearedRuns", f.ClearedRuns);
                        w.WriteNumber("defeatedOnFloorRuns", f.DefeatedOnFloorRuns);
                        w.WriteNumber("totalBattles", f.TotalBattles);
                        w.WriteNumber("battleWins", f.BattleWins);
                        WriteNullableDouble(w, "reachRate", f.ReachRate);
                        WriteNullableDouble(w, "survivalRate", f.SurvivalRate);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();

                    // 보스별
                    w.WritePropertyName("byBoss");
                    w.WriteStartArray();
                    foreach (var b in report.ByBoss)
                    {
                        w.WriteStartObject();
                        w.WriteString("encounterId", b.EncounterId);
                        w.WriteNumber("floor", b.Floor);
                        w.WriteNumber("encounters", b.Encounters);
                        w.WriteNumber("wins", b.Wins);
                        w.WriteNumber("failures", b.Failures);
                        w.WriteNumber("unfinished", b.Unfinished);
                        WriteNullableDouble(w, "failureRate", b.FailureRate);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();

                    // 카드별 ΔWinRate
                    w.WritePropertyName("byCard");
                    w.WriteStartArray();
                    foreach (var c in report.ByCard)
                    {
                        w.WriteStartObject();
                        w.WriteString("cardId", c.CardId);
                        w.WriteNumber("offeredCount", c.OfferedCount);
                        w.WriteNumber("eligibleOfferCount", c.EligibleOfferCount);
                        w.WriteNumber("pickedCount", c.PickedCount);
                        w.WriteNumber("acquiredCount", c.AcquiredCount);
                        w.WriteNumber("ownedRunCount", c.OwnedRunCount);
                        w.WriteNumber("notOwnedRunCount", c.NotOwnedRunCount);
                        w.WriteNumber("playedCount", c.PlayedCount);
                        WriteNullableDouble(w, "pickRate", c.PickRate);
                        WriteNullableDouble(w, "observationalDeltaWinRate", c.ObservationalDeltaWinRate);
                        w.WriteString("inferenceKind", c.InferenceKind);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();

                    // 유물 16종 (보유 + 실제 발동)
                    w.WritePropertyName("byRelic");
                    w.WriteStartArray();
                    foreach (var r in report.ByRelic)
                    {
                        w.WriteStartObject();
                        w.WriteString("relicId", r.RelicId);
                        w.WriteString("tierKind", r.TierKind);
                        w.WriteNumber("ownedRuns", r.OwnedRuns);
                        w.WriteNumber("actualTriggerCount", r.ActualTriggerCount);
                        w.WriteString("opportunityUnit", r.OpportunityUnit);
                        w.WriteNumber("battlesWithOwnership", r.BattlesWithOwnership);
                        w.WriteNumber("preAcquisitionBattles", r.PreAcquisitionBattles);
                        w.WriteNumber("untriggerableBattles", r.UntriggerableBattles);
                        w.WriteNumber("opportunities", r.OpportunityBattles);
                        w.WriteNumber("triggeredOpportunities", r.TriggeredBattles);
                        WriteNullableDouble(w, "triggerRate", r.TriggerRate);
                        WriteNullableDouble(w, "ownedWinRate", r.OwnedWinRate);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();

                    // 함정 10종
                    w.WritePropertyName("byTrap");
                    w.WriteStartArray();
                    foreach (var t in report.ByTrap)
                    {
                        w.WriteStartObject();
                        w.WriteString("cardId", t.CardId);
                        w.WriteString("classId", t.ClassId);
                        w.WriteNumber("acquiredCount", t.AcquiredCount);
                        w.WriteNumber("installedCount", t.InstalledCount);
                        w.WriteNumber("firedCount", t.FiredCount);
                        w.WriteNumber("unfiredCount", t.UnfiredCount);
                        w.WriteNumber("expiredCount", t.ExpiredCount);
                        WriteNullableDouble(w, "fireRate", t.FireRate);
                        WriteNullableDouble(w, "meanRoundsToFire", t.MeanRoundsToFire);
                        w.WriteNumber("capReachedRounds", t.CapReachedRounds);
                        w.WriteNumber("strategyContributionHpUnits", t.StrategyContributionHpUnits);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();

                    w.WritePropertyName("trapField");
                    w.WriteStartObject();
                    w.WriteNumber("battlesObserved", report.TrapField.BattlesObserved);
                    w.WriteNumber("battlesWithTraps", report.TrapField.BattlesWithTraps);
                    w.WriteNumber("roundsObserved", report.TrapField.RoundsObserved);
                    w.WriteNumber("capReachedRounds", report.TrapField.CapReachedRounds);
                    WriteNullableDouble(w, "capReachedRoundRate", report.TrapField.CapReachedRoundRate);
                    w.WriteEndObject();

                    // TCR-1 상세
                    w.WritePropertyName("tcr1Summary");
                    w.WriteStartObject();
                    w.WriteString("formulaId", report.Tcr1Summary.FormulaId);
                    w.WriteNumber("evaluatedRuns", report.Tcr1Summary.EvaluatedRuns);
                    w.WriteNumber("validRuns", report.Tcr1Summary.ValidRuns);
                    w.WriteNumber("invalidatedRuns", report.Tcr1Summary.InvalidatedRuns);
                    w.WriteNumber("unclassifiableRuns", report.Tcr1Summary.UnclassifiableRuns);
                    w.WriteNumber("totalTransitionBattles", report.Tcr1Summary.TotalTransitionBattles);
                    w.WriteNumber("totalPureTrapBattles", report.Tcr1Summary.TotalPureTrapBattles);
                    w.WriteNumber("totalPureMagicBattles", report.Tcr1Summary.TotalPureMagicBattles);
                    w.WriteNumber("cancelledAttacksReference", report.Tcr1Summary.TotalCancelledAttacksReference);
                    w.WriteNumber("cancelledExpectedDamageReference", report.Tcr1Summary.TotalCancelledExpectedDamageReference);
                    w.WriteNumber("vulnerableAmplificationReference", report.Tcr1Summary.TotalVulnerableAmplificationReference);
                    w.WriteBoolean("anyCheckMismatch", report.Tcr1Summary.AnyCheckMismatch);
                    w.WriteNumber("excludedRuns", report.Tcr1Summary.ExcludedRuns);
                    WriteCategories(w, "contributionByCategory", report.Tcr1Summary.TotalContributionByCategory);
                    WriteCategories(w, "bossContributionByCategory", report.Tcr1Summary.BossContributionByCategory);
                    w.WritePropertyName("strategies");
                    w.WriteStartArray();
                    foreach (var s in report.Tcr1Summary.Strategies)
                    {
                        w.WriteStartObject();
                        w.WriteString("strategy", s.Strategy.ToString());
                        w.WriteNumber("totalRuns", s.TotalRuns);
                        w.WriteNumber("eligibleFullRuns", s.EligibleFullRuns);
                        w.WriteNumber("wins", s.Wins);
                        w.WriteNumber("forfeits", s.Forfeits);
                        w.WriteNumber("scopedOrStandaloneRuns", s.ScopedOrStandaloneRuns);
                        w.WriteNumber("formedRuns", s.FormedRuns);
                        w.WriteNumber("unformedRuns", s.UnformedRuns);
                        WriteNullableDouble(w, "meanFormationBattle", s.MeanFormationBattle);
                        WriteNullableDouble(w, "earliestFormationFloor", s.EarliestFormationFloor);
                        w.WriteNumber("bossBattles", s.BossBattles);
                        WriteCategories(w, "contributionByCategory", s.ContributionByCategory);
                        WriteCategories(w, "bossContributionByCategory", s.BossContributionByCategory);
                        w.WritePropertyName("segments");
                        w.WriteStartArray();
                        foreach (var g in s.Segments)
                        {
                            w.WriteStartObject();
                            w.WriteString("kind", g.Kind.ToString());
                            w.WriteNumber("battles", g.BattleCount);
                            w.WriteNumber("battlesWon", g.BattlesWon);
                            w.WriteNumber("bossBattles", g.BossBattleCount);
                            w.WriteNumber("bossBattlesWon", g.BossBattlesWon);
                            WriteCategories(w, "contributionByCategory", g.ContributionByCategory);
                            w.WriteEndObject();
                        }
                        w.WriteEndArray();
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                    w.WritePropertyName("strategyCounts");
                    w.WriteStartObject();
                    foreach (var kv in report.Tcr1Summary.StrategyCounts.OrderBy(k => k.Key.ToString(), StringComparer.Ordinal))
                        w.WriteNumber(kv.Key.ToString(), kv.Value);
                    w.WriteEndObject();
                    w.WriteEndObject();

                    w.WritePropertyName("strategyDiversity");
                    WriteDiversity(w, report.StrategyDiversity);
                    w.WritePropertyName("cardSelectionDiversity");
                    WriteDiversity(w, report.CardSelectionDiversity);

                    // CRN 비교 상세
                    w.WritePropertyName("crnComparisons");
                    w.WriteStartArray();
                    foreach (var crn in report.CrnComparisons)
                    {
                        w.WriteStartObject();
                        w.WriteString("metricName", crn.MetricName);
                        w.WriteString("groupA", crn.GroupALabel);
                        w.WriteString("groupB", crn.GroupBLabel);
                        w.WriteNumber("validPairCount", crn.ValidPairCount);
                        w.WriteNumber("missingPairCount", crn.MissingPairCount);
                        w.WriteNumber("duplicatePairCount", crn.DuplicatePairCount);
                        w.WriteNumber("settingDriftCount", crn.UncomparableSettingDriftCount);
                        WriteNullableDouble(w, "meanDifference", crn.MeanDifference);
                        WriteNullableDouble(w, "sampleStdDev", crn.SampleStdDev);
                        WriteNullableDouble(w, "standardError", crn.StandardError);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();

                    // 시작 유물 G0/G1/G2 상세
                    w.WritePropertyName("startingRelicReport");
                    w.WriteStartObject();
                    w.WriteString("status", report.StartingRelicReport.Status);
                    w.WriteBoolean("hasExact4OfficialClasses", report.StartingRelicReport.HasExact4OfficialClasses);
                    w.WriteBoolean("isPairedExperiment", report.StartingRelicReport.IsPairedExperiment);
                    w.WriteNumber("pairedSeedCount", report.StartingRelicReport.PairedSeedCount);
                    WriteNullableDouble(w, "meanDeltaW", report.StartingRelicReport.MeanDeltaW);
                    WriteNullableDouble(w, "ratioMaxOverMin", report.StartingRelicReport.RatioMaxOverMin);
                    WriteNullableDouble(w, "ratioCiLower", report.StartingRelicReport.RatioCiLower);
                    WriteNullableDouble(w, "ratioCiUpper", report.StartingRelicReport.RatioCiUpper);
                    w.WriteBoolean("meetsRelativeRangePointEstimate", report.StartingRelicReport.MeetsRelativeRangePointEstimate);
                    w.WriteBoolean("meetsRatioPointEstimate", report.StartingRelicReport.MeetsRatioPointEstimate);
                    w.WriteBoolean("isOfficialConfidenceIntervalVerdictSatisfied", report.StartingRelicReport.IsOfficialConfidenceIntervalVerdictSatisfied);
                    w.WriteBoolean("isProvisionalCiSatisfied", report.StartingRelicReport.IsProvisionalCiSatisfied);
                    WriteStrings(w, "finalVerdictBlockers", report.StartingRelicReport.FinalVerdictBlockers);
                    WriteStrings(w, "notes", report.StartingRelicReport.Notes);
                    w.WriteString("sampleContractNote", report.StartingRelicReport.SampleContractNote);
                    w.WritePropertyName("classes");
                    w.WriteStartArray();
                    foreach (var sc in report.StartingRelicReport.Classes)
                    {
                        w.WriteStartObject();
                        w.WriteString("classId", sc.ClassId);
                        w.WriteNumber("pairs", sc.WilsonG2.Trials);
                        w.WriteNumber("winsG0", sc.WilsonG0.Wins);
                        w.WriteNumber("winsG1", sc.WilsonG1.Wins);
                        w.WriteNumber("winsG2", sc.WilsonG2.Wins);
                        WriteNullableDouble(w, "deltaWG2MinusG0Se", sc.DeltaWG2MinusG0Se);
                        WriteNullableDouble(w, "deltaWG2MinusG1Se", sc.DeltaWG2MinusG1Se);
                        WriteNullableDouble(w, "relativeCiLower", sc.RelativeCiLower);
                        WriteNullableDouble(w, "relativeCiUpper", sc.RelativeCiUpper);
                        w.WriteBoolean("meetsRelativePointEstimate", sc.MeetsRelative90To110);
                        w.WriteBoolean("meetsRelativeWithCi", sc.MeetsRelative90To110WithCi);
                        WriteNullableDouble(w, "deltaWG2MinusG0", sc.DeltaWG2MinusG0);
                        WriteNullableDouble(w, "deltaWG2MinusG0CiLower", sc.DeltaWG2MinusG0CiLower);
                        WriteNullableDouble(w, "deltaWG2MinusG0CiUpper", sc.DeltaWG2MinusG0CiUpper);
                        WriteNullableDouble(w, "deltaWG2MinusG1", sc.DeltaWG2MinusG1);
                        WriteNullableDouble(w, "deltaWG2MinusG1CiLower", sc.DeltaWG2MinusG1CiLower);
                        WriteNullableDouble(w, "deltaWG2MinusG1CiUpper", sc.DeltaWG2MinusG1CiUpper);
                        WriteNullableDouble(w, "relativePercent", sc.RelativePercent);
                        WriteNullableDouble(w, "auxiliaryRoundReductionG2VsG0", sc.AuxiliaryRoundReductionG2VsG0);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                    w.WriteEndObject();

                    // RD-21 공식 16종
                    w.WritePropertyName("rd21Items16");
                    w.WriteStartArray();
                    foreach (var item in report.Rd21Items16)
                    {
                        w.WriteStartObject();
                        w.WriteNumber("number", item.Number);
                        w.WriteString("code", item.Code);
                        w.WriteString("name", item.Name);
                        w.WriteString("officialSection", item.OfficialSection);
                        w.WriteString("status", item.Status.ToString());
                        w.WriteNumber("eligibleDenominator", item.EligibleDenominator);
                        w.WriteNumber("ineligibleSampleCount", item.IneligibleSampleCount);
                        WriteNullableDouble(w, "primaryNumericValue", item.PrimaryNumericValue);
                        w.WriteBoolean("isJudgeable", item.IsJudgeable);
                        w.WriteString("judgementNote", item.JudgementNote);
                        w.WritePropertyName("measurements");
                        w.WriteStartArray();
                        foreach (var m in item.Measurements)
                        {
                            w.WriteStartObject();
                            w.WriteString("id", m.Id);
                            w.WriteString("label", m.Label);
                            w.WriteString("observationSource", m.ObservationSource);
                            WriteNullableLong(w, "numerator", m.Numerator);
                            WriteNullableLong(w, "denominator", m.Denominator);
                            w.WriteNumber("excluded", m.Excluded);
                            WriteNullableDouble(w, "value", m.Value);
                            w.WriteString("status", m.Status.ToString());
                            if (m.UnmeasuredReason.Length > 0) w.WriteString("reason", m.UnmeasuredReason);
                            else w.WriteNull("reason");
                            w.WriteEndObject();
                        }
                        w.WriteEndArray();
                        w.WriteString("downstreamResponsibility", item.DownstreamResponsibility);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();

                    if (includeNonDeterministicMetadata && report.NonDeterministicMetadata != null)
                    {
                        w.WritePropertyName("nonDeterministicMetadata");
                        w.WriteStartObject();
                        w.WriteString("generatedUtcIso8601", report.NonDeterministicMetadata.GeneratedUtcIso8601);
                        WriteNullableDouble(w, "reportBuildElapsedMs", report.NonDeterministicMetadata.ReportBuildElapsedMs);
                        w.WriteEndObject();
                    }

                    w.WriteEndObject();
                }
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        // ---------- 내부 집계 헬퍼 ----------

        internal sealed class ProcessedRunRecord
        {
            public OfficialValidatedRunInput Input;
            public OfficialConsumerValidationReport Validation;
            public Tcr1RunEvaluation Tcr1;
            public bool IsTcr1Invalidated;
            public bool IsFixtureExcluded;

            public string ClassKey => Input?.Result?.AppliedSettings?.ClassId ?? Input?.Result?.ClassId ?? Input?.RunRequest?.ClassId ?? Input?.BattleRequest?.ClassId ?? "UNKNOWN";
            public string PolicyKey => Input?.Result?.AppliedSettings?.PolicyId ?? Input?.Result?.PolicyId ?? Input?.Policy?.PolicyId ?? "UNKNOWN";
            public string ScopeKey => Input?.Result?.AppliedSettings != null
                ? (Input.Result.AppliedSettings.IsStandaloneBattle ? "StandaloneBattle" : Input.Result.AppliedSettings.Scope.ToString())
                : (Input?.Result != null ? Input.Result.Scope.ToString() : "UNKNOWN");
            public string TerminationKey => Validation?.GeneralValidation != null
                ? Validation.GeneralValidation.TerminationKind.ToString()
                : "Rejected";
        }

        private static string BuildDeterministicSortKey(OfficialValidatedRunInput inp)
        {
            if (inp == null) return "~~~NULL";
            var s = inp.Result?.AppliedSettings;
            string cls = s?.ClassId ?? inp.RunRequest?.ClassId ?? inp.BattleRequest?.ClassId ?? "";
            string pol = s?.PolicyId ?? inp.Policy?.PolicyId ?? "";
            long seed = s?.Seed ?? inp.RunRequest?.Seed ?? inp.BattleRequest?.RunSeed ?? 0L;
            int scope = s != null ? (int)s.Scope : (inp.RunRequest != null ? (int)inp.RunRequest.Scope : 0);
            int mf = s?.MaxFloor ?? inp.RunRequest?.MaxFloor ?? 1;
            return string.Format(CultureInfo.InvariantCulture, "{0}|{1}|{2}|{3:D20}|{4}|{5}|{6}|{7}",
                inp.ComparisonGroup, cls, pol, seed, scope, mf, (int)inp.SeedSetKind, inp.RunTag);
        }

        private static string BuildSeedPlanMatchKey(OfficialValidatedRunInput inp)
        {
            if (inp == null) return null;
            if (inp.RunRequest != null)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0}|{1}|{2}|{3}|{4}|{5}|{6}",
                    inp.ComparisonGroup, inp.RunRequest.ClassId ?? "", inp.Policy?.PolicyId ?? "",
                    inp.RunRequest.Seed, (int)inp.RunRequest.Scope, inp.RunRequest.MaxFloor, (int)inp.SeedSetKind);
            }
            if (inp.BattleRequest != null)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0}|{1}|{2}|{3}|{4}|{5}|{6}",
                    inp.ComparisonGroup, inp.BattleRequest.ClassId ?? "", inp.Policy?.PolicyId ?? "",
                    inp.BattleRequest.RunSeed, (int)OfficialSimScope.SingleBattle, 1, (int)inp.SeedSetKind);
            }
            return null;
        }

        private static IReadOnlyList<MultiDimensionalStatSlice> BuildSlices(
            string dimension, List<ProcessedRunRecord> records, Func<ProcessedRunRecord, string> keySelector)
        {
            var groups = records.GroupBy(keySelector, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal);
            var list = new List<MultiDimensionalStatSlice>();
            foreach (var g in groups)
            {
                int total = 0, full = 0, wins = 0, defs = 0, forf = 0, scoped = 0, standalone = 0, unfin = 0, errRej = 0;
                double floorSum = 0, nodeSum = 0, cmdSum = 0, turnSum = 0;
                int normalMetricCount = 0, battleCountForTurns = 0;

                foreach (var p in g)
                {
                    total++;
                    if (p.IsTcr1Invalidated || p.IsFixtureExcluded || !p.Validation.IsAcceptedForOfficialStats)
                    {
                        errRej++;
                        continue;
                    }
                    normalMetricCount++;
                    floorSum += p.Input.Result.FloorReached;
                    nodeSum += p.Input.Result.NodesCompleted;
                    cmdSum += p.Input.Result.CommandsExecuted;
                    foreach (var b in p.Input.Result.Battles)
                    {
                        turnSum += b.Turns;
                        battleCountForTurns++;
                    }
                    switch (p.Validation.EffectiveUsageKind)
                    {
                        case OfficialSimUsageKind.FullRun:
                            full++;
                            if (p.Validation.IsFullRunVictory) wins++;
                            else if (p.Input.Result.Outcome == OfficialSimOutcome.Forfeited) forf++;
                            else defs++;
                            break;
                        case OfficialSimUsageKind.ScopedRun: scoped++; break;
                        case OfficialSimUsageKind.StandaloneBattle: standalone++; break;
                        case OfficialSimUsageKind.TechnicalIncompletion: unfin++; break;
                        default: errRej++; break;
                    }
                }

                list.Add(new MultiDimensionalStatSlice(
                    dimension, g.Key, total, full, wins, defs, forf, scoped, standalone, unfin, errRej,
                    ComputeWilson95(wins, full),
                    normalMetricCount > 0 ? floorSum / normalMetricCount : (double?)null,
                    normalMetricCount > 0 ? nodeSum / normalMetricCount : (double?)null,
                    normalMetricCount > 0 ? cmdSum / normalMetricCount : (double?)null,
                    battleCountForTurns > 0 ? turnSum / battleCountForTurns : (double?)null));
            }
            return list;
        }

        private static IReadOnlyList<FloorStatSlice> BuildFloorSlices(ProcessedRunRecord[] accepted)
        {
            var list = new List<FloorStatSlice>(5);
            int totalAcceptedRuns = accepted.Count(p => !p.Input.Result.IsStandaloneBattle);
            for (int f = 1; f <= 5; f++)
            {
                int reached = 0, cleared = 0, defeatedOnFloor = 0, battles = 0, battleWins = 0;
                foreach (var p in accepted)
                {
                    var r = p.Input.Result;
                    if (!r.IsStandaloneBattle)
                    {
                        if (r.FloorReached >= f) reached++;
                        if (r.ClearedFloors.Contains(f)) cleared++;
                        if (r.FloorReached == f && (r.Outcome == OfficialSimOutcome.Defeat || r.Outcome == OfficialSimOutcome.Forfeited))
                            defeatedOnFloor++;
                    }
                    foreach (var b in r.Battles)
                    {
                        if (b.Floor != f) continue;
                        battles++;
                        if (b.SimOutcome == OfficialSimOutcome.Victory) battleWins++;
                    }
                }
                double? reachRate = totalAcceptedRuns > 0 ? (double)reached / totalAcceptedRuns : (double?)null;
                double? survivalRate = reached > 0 ? (double)(reached - defeatedOnFloor) / reached : (double?)null;
                list.Add(new FloorStatSlice(f, reached, cleared, defeatedOnFloor, battles, battleWins, reachRate, survivalRate));
            }
            return list;
        }

        private static IReadOnlyList<BossStatSlice> BuildBossSlices(ProcessedRunRecord[] accepted, OfficialProductCatalog catalog)
        {
            var bossEncounters = catalog.Combat.Encounters
                .Where(e => e.Kind == OfficialEncounterKind.Boss)
                .OrderBy(e => e.Floor).ThenBy(e => e.Id, StringComparer.Ordinal).ToArray();

            var list = new List<BossStatSlice>(bossEncounters.Length);
            foreach (var enc in bossEncounters)
            {
                int count = 0, wins = 0, fails = 0, unfin = 0;
                foreach (var p in accepted)
                {
                    foreach (var b in p.Input.Result.Battles)
                    {
                        if (!string.Equals(b.EncounterId, enc.Id, StringComparison.Ordinal)) continue;
                        count++;
                        if (b.SimOutcome == OfficialSimOutcome.Victory) wins++;
                        else if (b.SimOutcome == OfficialSimOutcome.Defeat || b.SimOutcome == OfficialSimOutcome.Forfeited) fails++;
                        else unfin++;
                    }
                }
                list.Add(new BossStatSlice(enc.Id, enc.Floor, count, wins, fails, unfin));
            }
            return list;
        }

        private static IReadOnlyList<CardContributionStat> BuildCardStats(
            ProcessedRunRecord[] accepted, ProcessedRunRecord[] acceptedFullRuns, HashSet<string> officialCardSet)
        {
            var offered = new Dictionary<string, int>(StringComparer.Ordinal);
            var eligible = new Dictionary<string, int>(StringComparer.Ordinal);
            var picked = new Dictionary<string, int>(StringComparer.Ordinal);
            var acquired = new Dictionary<string, int>(StringComparer.Ordinal);
            var played = new Dictionary<string, int>(StringComparer.Ordinal);
            var ownedRuns = new Dictionary<string, int>(StringComparer.Ordinal);
            var ownedWins = new Dictionary<string, int>(StringComparer.Ordinal);

            foreach (var p in accepted)
            {
                foreach (var o in p.Input.CardOffers)
                {
                    if (!officialCardSet.Contains(o.CardId)) continue;
                    Inc(offered, o.CardId);
                    if (o.WasEligible) Inc(eligible, o.CardId);
                    if (o.WasPicked) Inc(picked, o.CardId);
                    if (o.WasAcquired) Inc(acquired, o.CardId);
                }

                foreach (var ce in p.Input.Result.CommandExecutions)
                {
                    if (ce.Command == null) continue;
                    if (ce.Command.Kind == OfficialSimCommandKind.PlayCard && !string.IsNullOrEmpty(ce.Command.CardId) && officialCardSet.Contains(ce.Command.CardId))
                        Inc(played, ce.Command.CardId);
                    else if ((ce.Command.Kind == OfficialSimCommandKind.ConfirmRewardCard || ce.Command.Kind == OfficialSimCommandKind.ConfirmSpecialRewardCard)
                        && !string.IsNullOrEmpty(ce.Command.TargetId) && officialCardSet.Contains(ce.Command.TargetId)
                        && p.Input.CardOffers.Count == 0)
                    {
                        Inc(picked, ce.Command.TargetId);
                        Inc(acquired, ce.Command.TargetId);
                    }
                }
            }

            int totalFullRuns = acceptedFullRuns.Length;
            int totalFullWins = acceptedFullRuns.Count(p => p.Validation.IsFullRunVictory);
            foreach (var p in acceptedFullRuns)
            {
                var distinctOwned = new HashSet<string>(p.Input.Result.FinalDeckCardIds.Where(officialCardSet.Contains), StringComparer.Ordinal);
                bool won = p.Validation.IsFullRunVictory;
                foreach (string cid in distinctOwned)
                {
                    Inc(ownedRuns, cid);
                    if (won) Inc(ownedWins, cid);
                }
            }

            var activeIds = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var d in new[] { offered, eligible, picked, acquired, played, ownedRuns })
                foreach (string k in d.Keys) activeIds.Add(k);

            var list = new List<CardContributionStat>(activeIds.Count);
            foreach (string cid in activeIds)
            {
                int off = Get(offered, cid), elig = Get(eligible, cid), pick = Get(picked, cid), acq = Get(acquired, cid);
                int ownR = Get(ownedRuns, cid), ownW = Get(ownedWins, cid), notOwnR = totalFullRuns - ownR, notOwnW = totalFullWins - ownW, pl = Get(played, cid);
                string reason = null;
                if (elig == 0 && (ownR == 0 || notOwnR == 0)) reason = "ZERO_ELIGIBLE_OFFERS_AND_MISSING_COMPARATOR_GROUP";
                else if (ownR == 0 || notOwnR == 0) reason = "ZERO_COMPARATOR_GROUP_FOR_DELTA_WINRATE";
                else if (elig == 0) reason = "ZERO_ELIGIBLE_OFFERS_FOR_PICK_RATE";

                list.Add(new CardContributionStat(cid, off, elig, pick, acq, ownR, ownW, notOwnR, notOwnW, pl, reason));
            }
            return list;
        }

        private static TimingAggregateSummary BuildTimingSummary(ProcessedRunRecord[] accepted, OfficialHumanPlayObservation[] humanObs)
        {
            int simMeasured = 0, unmeasured = 0, humanMeasured = humanObs.Length, aiGuiMeasured = 0;
            int novice = humanObs.Count(h => h.SkillTier == OfficialHumanSkillTier.NoviceUnder3Runs);
            int exp = humanObs.Count(h => h.SkillTier == OfficialHumanSkillTier.ExperiencedAtLeast3F5Clears);
            double simMsSum = 0, battleMsSum = 0, nonBattleMsSum = 0;
            int battleMsCount = 0, nonBattleMsCount = 0;
            double roundsSum = 0, cmdsSum = 0;
            int total = accepted.Length;

            foreach (var p in accepted)
            {
                var r = p.Input.Result;
                roundsSum += r.Battles.Sum(b => b.Turns);
                cmdsSum += r.CommandsExecuted;

                var t = p.Input.Timing;
                if (t == null || t.TimeKind == OfficialTimeKind.Unmeasured || !t.TotalElapsedMs.HasValue)
                {
                    unmeasured++;
                    continue;
                }
                if (t.TimeKind == OfficialTimeKind.HumanPlayTime)
                {
                    humanMeasured++;
                    if (t.HumanSkillTier == OfficialHumanSkillTier.NoviceUnder3Runs) novice++;
                    else if (t.HumanSkillTier == OfficialHumanSkillTier.ExperiencedAtLeast3F5Clears) exp++;
                }
                else if (t.TimeKind == OfficialTimeKind.AiGuiPlayTime)
                {
                    aiGuiMeasured++;
                }
                else
                {
                    simMeasured++;
                    simMsSum += t.TotalElapsedMs.Value;
                    if (t.BattleElapsedMs.HasValue) { battleMsSum += t.BattleElapsedMs.Value; battleMsCount++; }
                    if (t.NonBattleElapsedMs.HasValue) { nonBattleMsSum += t.NonBattleElapsedMs.Value; nonBattleMsCount++; }
                }
            }

            double? meanHumanBattle = humanObs.Length > 0 ? humanObs.Average(h => h.ActiveBattleTimeMs) : (double?)null;
            double? meanHumanNonBattle = humanObs.Length > 0 ? humanObs.Average(h => h.ActiveNonBattleTimeMs) : (double?)null;

            return new TimingAggregateSummary(
                total, simMeasured, unmeasured, humanMeasured, novice, exp, aiGuiMeasured,
                simMeasured > 0 ? simMsSum / simMeasured : (double?)null,
                battleMsCount > 0 ? battleMsSum / battleMsCount : (double?)null,
                nonBattleMsCount > 0 ? nonBattleMsSum / nonBattleMsCount : (double?)null,
                meanHumanBattle, meanHumanNonBattle,
                total > 0 ? roundsSum / total : (double?)null,
                total > 0 ? cmdsSum / total : (double?)null);
        }

        private static void WriteWilson(Utf8JsonWriter w, WilsonInterval wi)
        {
            w.WriteStartObject();
            w.WriteNumber("wins", wi.Wins);
            w.WriteNumber("trials", wi.Trials);
            w.WriteBoolean("isComputable", wi.IsComputable);
            if (wi.UncomputableReason != null) w.WriteString("uncomputableReason", wi.UncomputableReason);
            else w.WriteNull("uncomputableReason");
            WriteNullableDouble(w, "rawRate", wi.RawRate);
            WriteNullableDouble(w, "rawLower", wi.RawLower);
            WriteNullableDouble(w, "rawUpper", wi.RawUpper);
            WriteNullableDouble(w, "displayRatePercent", wi.DisplayRatePercent);
            WriteNullableDouble(w, "displayLowerPercent", wi.DisplayLowerPercent);
            WriteNullableDouble(w, "displayUpperPercent", wi.DisplayUpperPercent);
            w.WriteEndObject();
        }

        private static void WriteDiversity(Utf8JsonWriter w, DiversityMetrics d)
        {
            w.WriteStartObject();
            w.WriteString("scopeLabel", d.ScopeLabel);
            w.WriteNumber("categoryCountK", d.CategoryCountK);
            w.WriteNumber("totalObservations", d.TotalObservations);
            w.WriteNumber("unclassifiedCount", d.UnclassifiedCount);
            w.WriteBoolean("isEntropyComputable", d.IsEntropyComputable);
            w.WriteBoolean("isHhiComputable", d.IsHhiComputable);
            WriteNullableDouble(w, "normalizedEntropy", d.NormalizedEntropy);
            WriteNullableDouble(w, "hhi", d.Hhi);
            w.WriteBoolean("lowEntropyAlert", d.LowEntropyAlert);
            w.WriteEndObject();
        }

        private static void WriteSliceArray(Utf8JsonWriter w, string name, IReadOnlyList<MultiDimensionalStatSlice> slices)
        {
            w.WritePropertyName(name);
            w.WriteStartArray();
            foreach (var s in slices)
            {
                w.WriteStartObject();
                w.WriteString("key", s.Key);
                w.WriteNumber("totalRuns", s.TotalRuns);
                w.WriteNumber("eligibleFullRuns", s.EligibleFullRuns);
                w.WriteNumber("wins", s.Wins);
                w.WriteNumber("defeats", s.Defeats);
                w.WriteNumber("forfeits", s.Forfeits);
                w.WriteNumber("scopedRuns", s.ScopedRuns);
                w.WriteNumber("standaloneBattles", s.StandaloneBattles);
                w.WriteNumber("technicalIncompletions", s.TechnicalIncompletions);
                w.WriteNumber("errorsAndRejected", s.ErrorsAndRejected);
                w.WritePropertyName("winRateWilson95");
                WriteWilson(w, s.FullRunWinRateWilson95);
                w.WriteEndObject();
            }
            w.WriteEndArray();
        }

        private static void WriteStrings(Utf8JsonWriter w, string name, IEnumerable<string> values)
        {
            w.WritePropertyName(name);
            w.WriteStartArray();
            foreach (string v in values) w.WriteStringValue(v);
            w.WriteEndArray();
        }

        private static void WriteCategories(Utf8JsonWriter w, string name, IReadOnlyDictionary<Tcr1Category, long> map)
        {
            w.WritePropertyName(name);
            w.WriteStartObject();
            foreach (var kv in map.OrderBy(k => k.Key.ToString(), StringComparer.Ordinal)) w.WriteNumber(kv.Key.ToString(), kv.Value);
            w.WriteEndObject();
        }

        private static void WriteNullableLong(Utf8JsonWriter w, string name, long? value)
        {
            if (value.HasValue) w.WriteNumber(name, value.Value);
            else w.WriteNull(name);
        }

        private static void WriteNullableDouble(Utf8JsonWriter w, string name, double? value)
        {
            if (!value.HasValue || double.IsNaN(value.Value) || double.IsInfinity(value.Value))
                w.WriteNull(name);
            else
                w.WriteNumber(name, value.Value);
        }

        private static void Inc(Dictionary<string, int> dict, string key) =>
            dict[key] = dict.TryGetValue(key, out int c) ? c + 1 : 1;

        private static int Get(Dictionary<string, int> dict, string key) =>
            dict.TryGetValue(key, out int c) ? c : 0;

        public static IReadOnlyList<string> OfficialClassIds => OfficialClasses;
    }

    /// <summary>
    /// 실제 <see cref="OfficialCoreSimulator.RunWithTelemetry"/> 및 3종 전략 봇을 시드 계획대로 실행하고
    /// 원본 요청·정책·카탈로그·비침습 측정 텔레메트리(TCR-1 반사실 포함)를 보존한 <see cref="OfficialValidatedRunInput"/> 목록을 생성한다.
    /// </summary>
    public static class OfficialStatisticsRunner
    {
        public static IReadOnlyList<OfficialValidatedRunInput> ExecuteSeedPlan(
            OfficialSeedPlan plan,
            OfficialCoreSimulator simulator = null,
            Func<string, OfficialProductCatalog, IOfficialSimulationPolicy> policyFactory = null,
            bool recordBoundaryStates = false,
            bool measureWallClock = true,
            int maxBattleTurnsSafetyLimit = 200,
            int maxActionsPerTurnSafetyLimit = 200,
            int maxRunCommandsSafetyLimit = 20000)
        {
            if (plan == null) throw new ArgumentNullException(nameof(plan));
            var sim = simulator ?? new OfficialCoreSimulator();
            var factory = policyFactory ?? ((pid, cat) => OfficialStrategyPolicies.Create(pid, cat));

            var outputs = new List<OfficialValidatedRunInput>(plan.Entries.Count);
            foreach (var entry in plan.Entries)
            {
                var policy = factory(entry.PolicyId, sim.Catalog);
                var req = new OfficialSimRequest
                {
                    ClassId = entry.ClassId,
                    Seed = entry.Seed,
                    Scope = entry.Scope,
                    MaxFloor = entry.MaxFloor,
                    RecordCommandTrace = true,
                    RecordBoundaryStates = recordBoundaryStates,
                    MaxBattleTurnsSafetyLimit = maxBattleTurnsSafetyLimit,
                    MaxActionsPerTurnSafetyLimit = maxActionsPerTurnSafetyLimit,
                    MaxRunCommandsSafetyLimit = maxRunCommandsSafetyLimit
                };

                Stopwatch sw = measureWallClock ? Stopwatch.StartNew() : null;
                var result = sim.RunWithTelemetry(req, policy, out var telemetry);
                sw?.Stop();

                var timing = measureWallClock
                    ? new OfficialExecutionTimingRecord(
                        OfficialTimeKind.SimulatorWallClock,
                        totalElapsedMs: sw.Elapsed.TotalMilliseconds,
                        totalRounds: result.Battles.Sum(b => b.Turns),
                        totalCommands: result.CommandsExecuted)
                    : new OfficialExecutionTimingRecord(
                        OfficialTimeKind.Unmeasured,
                        totalElapsedMs: null,
                        totalRounds: result.Battles.Sum(b => b.Turns),
                        totalCommands: result.CommandsExecuted);

                outputs.Add(new OfficialValidatedRunInput(
                    result: result,
                    runRequest: req,
                    policy: policy,
                    catalog: sim.Catalog,
                    seedSetKind: entry.SeedSetKind,
                    isOfficialSeedSet: entry.IsOfficialSeedSet,
                    sourceKind: OfficialRunSourceKind.NaturalBotSimulation,
                    comparisonGroup: entry.ComparisonGroup,
                    timing: timing,
                    runTag: entry.CanonicalKey,
                    telemetry: telemetry));
            }
            return outputs;
        }
    }
}
