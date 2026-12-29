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
    /// IMP-063 공식 통계·재현성·검증 소비·다차원 집계·보고 엔진.
    /// <list type="bullet">
    /// <item>IMP-061A L01~L03 소비자 계약 강제 (<see cref="OfficialStateComparer.ValidateSimResult"/> + <see cref="OfficialStateComparer.ValidateSimResultAgainstRequest"/> 이중 검증).</item>
    /// <item>7종 <see cref="OfficialSimUsageKind"/> 및 16종 모집단/분모 완전 공개, 오류율 &gt; 0 또는 TCR-1 검산 불일치 시 공식 측정 무효화.</item>
    /// <item>고정 시드·홀드아웃, CRN 대응 비교, Wilson 95%, 카드 ΔWinRate, Entropy/HHI, TCR-1, 시작 유물 기여도, 다차원 집계 및 결정적 JSON 보고.</item>
    /// </list>
    /// </summary>
    public static class OfficialStatisticsEngine
    {
        private static readonly string[] OfficialClasses = { "BEA", "ELE", "HOL", "NEC" };

        // ---------- 1. IMP-061A L01~L03 소비자 검증 ----------

        /// <summary>
        /// 단일 실행 입력을 IMP-061A L01~L03 소비자 계약에 따라 검증한다.
        /// 일반 검증(<see cref="OfficialStateComparer.ValidateSimResult"/>)과
        /// 원본 요청 대조(<see cref="OfficialStateComparer.ValidateSimResultAgainstRequest"/>)를 모두 수행하며,
        /// 어느 한쪽이라도 실패하면 공식 통계 입력에서 제외한다(<see cref="OfficialSimUsageKind.Rejected"/>).
        /// </summary>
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

            // 1) 일반 구조·의미 검증 (정상 실행 기준 + 진단 분류 확인용)
            var generalStrict = OfficialStateComparer.ValidateSimResult(
                input.Result,
                requireBoundaryStates: requireBoundaryStates,
                allowErrorOrIllegalTermination: false);

            var generalDiag = OfficialStateComparer.ValidateSimResult(
                input.Result,
                requireBoundaryStates: requireBoundaryStates,
                allowErrorOrIllegalTermination: true);

            // 2) 원본 요청 대조 (절대 Result 요약값으로 요청을 재구성하지 않는다)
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

            // 오류/불법 명령 진단 결과인지 구조 검증으로 판별하되, 요청 대조가 실패하면 무조건 Rejected
            if (!requestValid)
            {
                return new OfficialConsumerValidationReport(
                    input.HasOriginalRequest,
                    generalStrict,
                    requestCheck,
                    OfficialSimUsageKind.Rejected,
                    isAcceptedForOfficialStats: false,
                    isFullRunEligible: false,
                    isFullRunVictory: false,
                    isStandaloneBattleVictory: false,
                    rejectionReasons: rejections);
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

            // 정상 실행이 아니지만 구조적으로 유효한 오류/불법 명령 진단인 경우 정확히 분류
            if (generalDiag != null
                && generalDiag.IsStructurallyValid
                && (generalDiag.UsageKind == OfficialSimUsageKind.ErrorDiagnostic
                    || generalDiag.UsageKind == OfficialSimUsageKind.IllegalCommandDiagnostic))
            {
                if (rejections.Count == 0)
                    rejections.Add("NON_NORMAL_DIAGNOSTIC:" + generalDiag.UsageKind);
                return new OfficialConsumerValidationReport(
                    hasOriginalRequest: true,
                    generalValidation: generalStrict,
                    requestValidation: requestCheck,
                    effectiveUsageKind: generalDiag.UsageKind,
                    isAcceptedForOfficialStats: false,
                    isFullRunEligible: false,
                    isFullRunVictory: false,
                    isStandaloneBattleVictory: false,
                    rejectionReasons: rejections);
            }

            if (rejections.Count == 0 && generalStrict != null)
            {
                foreach (string issue in generalStrict.Issues)
                    rejections.Add("GENERAL_VALIDATION:" + issue);
            }
            if (rejections.Count == 0)
                rejections.Add("REJECTED_UNCLASSIFIED");

            return new OfficialConsumerValidationReport(
                hasOriginalRequest: true,
                generalValidation: generalStrict,
                requestValidation: requestCheck,
                effectiveUsageKind: OfficialSimUsageKind.Rejected,
                isAcceptedForOfficialStats: false,
                isFullRunEligible: false,
                isFullRunVictory: false,
                isStandaloneBattleVictory: false,
                rejectionReasons: rejections);
        }

        // ---------- 2. Wilson 95% 신뢰구간 ----------

        /// <summary>
        /// 공식 Wilson score 95% 신뢰구간 계산 (IMP-063 §10, z = 1.959963984540054).
        /// Wald 정규 근사를 사용하지 않으며, n=0·음수·wins&gt;n은 계산 불가로 반환한다.
        /// </summary>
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

        // ---------- 3. CRN 쌍대 비교 ----------

        /// <summary>
        /// 원시 쌍대 관측값 목록에 대한 공식 CRN 통계 계산 (RD-21 §20.2, H-RUN-01, IMP-063 §9).
        /// 표본 표준편차는 n-1 분모, SE는 n&gt;=2에서만 계산한다.
        /// </summary>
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
                    isMeanComputable: false, isSeComputable: false,
                    meanDifference: null, sampleStdDev: null, standardError: null,
                    uncomputableReason: "ZERO_VALID_PAIRS",
                    pairs: ordered, diagnostics: diagnostics);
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
                    isMeanComputable: true, isSeComputable: false,
                    meanDifference: mean, sampleStdDev: null, standardError: null,
                    uncomputableReason: "INSUFFICIENT_PAIRS_FOR_SE_N_LT_2",
                    pairs: ordered, diagnostics: diagnostics);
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
                isMeanComputable: true, isSeComputable: true,
                meanDifference: mean, sampleStdDev: sampleStdDev, standardError: se,
                uncomputableReason: null,
                pairs: ordered, diagnostics: diagnostics);
        }

        /// <summary>
        /// 두 비교군 A/B의 <see cref="OfficialValidatedRunInput"/> 목록을 L01~L03 검증 후
        /// 동일 (Seed, ClassId, PolicyId)로 대응시켜 CRN 쌍대 비교를 수행한다.
        /// 의도된 비교 요인 외의 설정(Scope, MaxFloor, ContentFingerprint, SafetyLimit 등) 불일치는 비교 불가로 분리한다.
        /// </summary>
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
            bool requireBoundaryStates = false)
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

                // 의도되지 않은 설정 차이(Scope, MaxFloor, 안전 한도, 콘텐츠 지문 등) 검출
                var sA = itemA.Input.Result.AppliedSettings;
                var sB = itemB.Input.Result.AppliedSettings;
                if (sA.Scope != sB.Scope
                    || sA.MaxFloor != sB.MaxFloor
                    || sA.IsStandaloneBattle != sB.IsStandaloneBattle
                    || sA.BattleTurnLimit != sB.BattleTurnLimit
                    || sA.ActionsPerTurnLimit != sB.ActionsPerTurnLimit
                    || sA.RunCommandLimit != sB.RunCommandLimit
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
                metricName,
                sampleUnit,
                groupALabel,
                groupBLabel,
                intendedDeltaDescription,
                pairs,
                missingPairs: missing,
                duplicatePairs: duplicates,
                ineligibleResults: ineligible,
                settingDriftCount: settingDrift,
                extraDiagnostics: diagnostics);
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
                string key = includePolicyInKey
                    ? $"{s.ClassId}|{s.PolicyId}|{s.Seed}"
                    : $"{s.ClassId}|{s.Seed}";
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

        /// <summary>
        /// 정규화 Shannon Entropy (<c>H_norm = -sum(p_i * ln(p_i)) / ln(K)</c>) 및 HHI (<c>sum(p_i^2)</c>) 계산 (RD-21 §20.2, IMP-063 §12).
        /// 범주 순서를 정렬하여 순서 무관 결정성을 보장하며, K&lt;=1 또는 관측 0은 계산 불가로 반환한다.
        /// </summary>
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
                    {
                        return new DiversityMetrics(
                            scopeLabel, categoryCounts.Count, 0, unclassifiedCount, null,
                            false, false, null, null, "NEGATIVE_CATEGORY_COUNT:" + kv.Key, null);
                    }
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
                if (p > 0.0)
                    shannon -= p * Math.Log(p);
            }

            if (k == 1)
            {
                return new DiversityMetrics(
                    scopeLabel, k, total, unclassifiedCount, probSum,
                    isEntropyComputable: false,
                    isHhiComputable: true,
                    normalizedEntropy: null,
                    hhi: hhi,
                    uncomputableReason: "SINGLE_CATEGORY_K_EQ_1_LN_K_ZERO",
                    categoryProbabilities: probs);
            }

            double hNorm = shannon / Math.Log(k);
            // 부동소수점 반올림 경계 [0, 1] 보정 (음의 -0.0 제거)
            if (hNorm < 0.0 && hNorm > -1e-12) hNorm = 0.0;
            if (hNorm > 1.0 && hNorm < 1.0 + 1e-12) hNorm = 1.0;

            return new DiversityMetrics(
                scopeLabel, k, total, unclassifiedCount, probSum,
                isEntropyComputable: true,
                isHhiComputable: true,
                normalizedEntropy: hNorm,
                hhi: hhi,
                uncomputableReason: null,
                categoryProbabilities: probs);
        }

        // ---------- 5. 시작 유물 기여도 (G0/G1/G2) ----------

        /// <summary>
        /// 시작 유물 기여도 공식 산식 평가 (RD-21 §20.2, UD-02 A, UD-03 B, FIX-B10/16/18, IMP-063 §16).
        /// 두 판정 조건(모든 클래스 Relative 90~110% 및 Ratio &lt;= 1.22)을 독립 평가하며,
        /// DeltaW_c &lt;= 0이 하나라도 있으면 비율을 정상 양수로 처리하지 않고 이상/계산 불가로 분류한다.
        /// </summary>
        public static StartingRelicContributionReport EvaluateStartingRelicContribution(
            IEnumerable<StartingRelicClassObservation> observations)
        {
            var obsList = (observations ?? Array.Empty<StartingRelicClassObservation>())
                .Where(o => o != null)
                .OrderBy(o => o.ClassId, StringComparer.Ordinal)
                .ToArray();

            var notes = new List<string>();
            if (obsList.Length == 0)
            {
                return new StartingRelicContributionReport(
                    Array.Empty<StartingRelicClassResult>(),
                    null, null, false, false, false, false, false,
                    "UNMEASURED_PENDING_G0_G1_G2_EXPERIMENT",
                    new[] { "No G0/G1/G2 starting relic observations supplied; official measurement pending downstream execution." });
            }

            if (obsList.Length != 4)
                notes.Add($"EXPECTED_4_CLASSES_OBSERVED_{obsList.Length}");

            var temp = new List<(StartingRelicClassObservation Obs, WilsonInterval W0, WilsonInterval W1, WilsonInterval W2, double? Delta20, double? Delta21, decimal? ExactDelta20)>();
            bool allDeltasComputable = true;
            bool hasNonPositive = false;
            bool allCiVerified = obsList.Length == 4;

            foreach (var o in obsList)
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
                if (!o.ConfidenceIntervalVerified) allCiVerified = false;
                temp.Add((o, w0, w1, w2, d20, d21, exactD20));
            }

            double? meanDeltaW = allDeltasComputable && temp.Count > 0
                ? temp.Sum(t => t.Delta20.Value) / temp.Count
                : (double?)null;
            decimal? exactMeanDeltaW = allDeltasComputable && temp.Count > 0
                ? temp.Sum(t => t.ExactDelta20.Value) / temp.Count
                : (decimal?)null;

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

            bool isRatioComputable = allDeltasComputable && !hasNonPositive && temp.Count > 0;
            double? ratio = null;
            bool meetsRatio = false;
            if (isRatioComputable)
            {
                decimal maxD = temp.Max(t => t.ExactDelta20.Value);
                decimal minD = temp.Min(t => t.ExactDelta20.Value);
                decimal exactRatio = maxD / minD;
                ratio = (double)exactRatio;
                meetsRatio = results.Count == 4 && exactRatio <= 1.22m;
            }
            else if (hasNonPositive)
            {
                notes.Add("ABNORMAL_NON_POSITIVE_DELTA_W_DETECTED: ratio and positive relative check invalidated.");
            }

            bool meetsRel = isRatioComputable
                && results.Count == 4
                && results.All(r => r.MeetsRelative90To110);

            string status;
            if (!allDeltasComputable)
                status = "UNCOMPUTABLE_MISSING_DENOMINATOR";
            else if (hasNonPositive)
                status = "ABNORMAL_NON_POSITIVE_DELTA_W";
            else if (results.Count != 4)
                status = "INCOMPLETE_CLASS_COVERAGE";
            else if (meetsRel && meetsRatio && allCiVerified)
                status = "OFFICIAL_CRITERIA_MET_WITH_CI";
            else if (meetsRel && meetsRatio)
                status = "POINT_ESTIMATE_MET_CI_VERIFICATION_PENDING";
            else
                status = "POINT_ESTIMATE_NOT_MET";

            return new StartingRelicContributionReport(
                results,
                meanDeltaW,
                ratio,
                hasNonPositive,
                isRatioComputable,
                meetsRel,
                meetsRatio,
                isOfficialConfidenceIntervalVerdictSatisfied: meetsRel && meetsRatio && allCiVerified,
                status: status,
                notes: notes);
        }

        // ---------- 6. 전체 통계·다차원 집계·보고 엔진 ----------

        /// <summary>
        /// 실행 입력 집합을 L01~L03 소비자 검증 → 시드 계획 대조 → 분모/오류율 판정 →
        /// 카드/전략/TCR-1/함정/유물/층/보스/시간 다차원 집계 → 결정적 보고로 통합 산출한다.
        /// </summary>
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
            var officialTrapIdSet = new HashSet<string>(officialTrapCards.Select(c => c.Id), StringComparer.Ordinal);

            // 입력 순서 무관 결정성: 정렬 가능한 기준 키로 정규화 정렬
            var rawInputs = (request.Inputs ?? Array.Empty<OfficialValidatedRunInput>()).ToArray();
            var orderedInputs = rawInputs
                .Select((inp, idx) => new { Input = inp, Key = BuildDeterministicSortKey(inp), OriginalIndex = idx })
                .OrderBy(x => x.Key, StringComparer.Ordinal)
                .ThenBy(x => x.OriginalIndex)
                .Select(x => x.Input)
                .ToArray();

            int requestedRuns = request.SeedPlan != null ? request.SeedPlan.Entries.Count : orderedInputs.Length;
            int executedRuns = orderedInputs.Length;

            // 시드 계획 대비 누락·중복 검출
            int missingResults = 0;
            int duplicateResults = 0;
            var invalidationReasons = new List<string>();
            if (request.SeedPlan != null)
            {
                if (!request.SeedPlan.IsValid)
                {
                    if (request.SeedPlan.OverlappingExploreHoldoutSeeds.Count > 0)
                        invalidationReasons.Add("SEED_PLAN_EXPLORE_HOLDOUT_OVERLAP:" + string.Join(",", request.SeedPlan.OverlappingExploreHoldoutSeeds));
                    if (request.SeedPlan.DuplicateEntryKeys.Count > 0)
                        invalidationReasons.Add("SEED_PLAN_DUPLICATE_ENTRIES:" + request.SeedPlan.DuplicateEntryKeys.Count);
                }

                var observedKeyCounts = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var inp in orderedInputs)
                {
                    string k = BuildSeedPlanMatchKey(inp);
                    if (k == null) continue;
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
                // 시드 계획이 없을 때도 동일 (ComparisonGroup|Class|Policy|Seed|Scope|MaxFloor|SeedSetKind) 중복 검출
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var inp in orderedInputs)
                {
                    string k = BuildSeedPlanMatchKey(inp);
                    if (k != null && !seen.Add(k))
                        duplicateResults++;
                }
            }

            if (missingResults > 0)
                invalidationReasons.Add($"MISSING_RESULTS_COUNT:{missingResults}");
            if (duplicateResults > 0)
                invalidationReasons.Add($"DUPLICATE_RESULTS_COUNT:{duplicateResults}");

            var validations = new List<OfficialConsumerValidationReport>(orderedInputs.Length);
            var processed = new List<ProcessedRunRecord>(orderedInputs.Length);
            var legacyCardRejections = new SortedSet<string>(StringComparer.Ordinal);

            int validResults = 0;
            int eligibleFullRuns = 0;
            int wins = 0;
            int defeats = 0;
            int forfeits = 0;
            int scopedRuns = 0;
            int standaloneBattles = 0;
            int technicalIncompletions = 0;
            int errors = 0;
            int illegalCommands = 0;
            int rejected = 0;
            int tcr1Invalidated = 0;
            int naturalBotRuns = 0;
            int preparedFixtureRuns = 0;
            bool includesHuman = false;

            foreach (var inp in orderedInputs)
            {
                if (inp != null)
                {
                    if (inp.SourceKind == OfficialRunSourceKind.NaturalBotSimulation) naturalBotRuns++;
                    else if (inp.SourceKind == OfficialRunSourceKind.PreparedTestFixture) preparedFixtureRuns++;
                    else if (inp.SourceKind == OfficialRunSourceKind.HumanPlay) includesHuman = true;
                }

                var val = ValidateInput(inp, request.RequireBoundaryStates);
                validations.Add(val);

                // TCR-1 평가 (명시적 TCR-1 입력이 있으면 전체 검산, 없으면 이벤트 로그 기반 귀속 확인)
                Tcr1RunEvaluation tcr1 = null;
                bool tcr1Mismatch = false;
                if (inp != null && inp.Tcr1BattleInputs != null && inp.Tcr1BattleInputs.Count > 0)
                {
                    tcr1 = OfficialTcr1Engine.EvaluateRun(inp.Tcr1BattleInputs);
                    if (!tcr1.IsValid)
                        tcr1Mismatch = true;
                }
                else if (val.IsAcceptedForOfficialStats && inp.Result != null && inp.Result.Battles.Count > 0)
                {
                    tcr1 = OfficialTcr1Engine.ExtractEventLogAttribution(inp.Result, catalog, out _);
                    if (!tcr1.IsValid)
                        tcr1Mismatch = true;
                }

                // 배타적 최종 분류 확정
                OfficialSimUsageKind finalCategory = val.EffectiveUsageKind;
                bool isTcr1InvalidatedRun = false;

                if (tcr1Mismatch)
                {
                    tcr1Invalidated++;
                    isTcr1InvalidatedRun = true;
                }
                else
                {
                    switch (finalCategory)
                    {
                        case OfficialSimUsageKind.FullRun:
                            validResults++;
                            eligibleFullRuns++;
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

                // 레거시 카드 혼입 검사 (공식 192카드 외 ID 검출)
                if (inp != null && inp.Result != null)
                {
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

            if (tcr1Invalidated > 0)
                invalidationReasons.Add($"TCR1_CHECK_MISMATCH_INVALIDATED_RUNS:{tcr1Invalidated}");
            if (errors > 0)
                invalidationReasons.Add($"ERROR_DIAGNOSTIC_RUNS:{errors}");
            if (illegalCommands > 0)
                invalidationReasons.Add($"ILLEGAL_COMMAND_RUNS:{illegalCommands}");
            if (rejected > 0)
                invalidationReasons.Add($"REJECTED_RUNS:{rejected}");
            if (legacyCardRejections.Count > 0)
                invalidationReasons.Add($"LEGACY_CARD_ID_DETECTED:{legacyCardRejections.Count}");

            int totalErrorsAndInvalid = errors + illegalCommands + rejected + tcr1Invalidated;
            bool isMeasurementValid = executedRuns > 0
                && totalErrorsAndInvalid == 0
                && missingResults == 0
                && duplicateResults == 0
                && legacyCardRejections.Count == 0
                && (request.SeedPlan == null || request.SeedPlan.IsValid);

            var perMetricDenoms = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["FullRunWinRate"] = eligibleFullRuns,
                ["ValidResults"] = validResults,
                ["ExecutedRuns"] = executedRuns,
                ["RequestedRuns"] = requestedRuns,
                ["ScopedRuns"] = scopedRuns,
                ["StandaloneBattles"] = standaloneBattles,
                ["TechnicalIncompletions"] = technicalIncompletions,
                ["Tcr1ValidRuns"] = processed.Count(p => p.Tcr1 != null && p.Tcr1.IsValid && p.Validation.IsAcceptedForOfficialStats)
            };

            var population = new OfficialPopulationSummary(
                requestedRuns, executedRuns, validResults, eligibleFullRuns,
                wins, defeats, forfeits, scopedRuns, standaloneBattles,
                technicalIncompletions, errors, illegalCommands, rejected,
                missingResults, duplicateResults, tcr1Invalidated,
                perMetricDenoms, isMeasurementValid, invalidationReasons);

            var overallWinRate = ComputeWilson95(wins, eligibleFullRuns);

            // 다차원 집계: 클래스, 정책, 클래스×정책, 범위, 종료유형
            var byClass = BuildSlices("Class", processed, p => p.ClassKey);
            var byPolicy = BuildSlices("Policy", processed, p => p.PolicyKey);
            var byClassPolicy = BuildSlices("ClassPolicy", processed, p => $"{p.ClassKey}|{p.PolicyKey}");
            var byScope = BuildSlices("Scope", processed, p => p.ScopeKey);
            var byTermination = BuildSlices("TerminationKind", processed, p => p.TerminationKey);

            // 정상 수용 런 기반 층/보스/카드/유물/함정/TCR-1/시간 집계
            var accepted = processed.Where(p => p.Validation.IsAcceptedForOfficialStats && !p.IsTcr1Invalidated).ToArray();
            var acceptedFullRuns = accepted.Where(p => p.Validation.IsFullRunEligible).ToArray();

            var byFloor = BuildFloorSlices(accepted);
            var byBoss = BuildBossSlices(accepted, catalog);
            var byCard = BuildCardStats(accepted, acceptedFullRuns, officialCardSet);
            var byRelic = BuildRelicStats(acceptedFullRuns, catalog);
            var byTrap = BuildTrapStats(accepted, acceptedFullRuns, officialTrapCards, officialTrapIdSet);
            var tcr1Summary = BuildTcr1Summary(processed);
            var timingSummary = BuildTimingSummary(accepted);

            // 카드 선택 다양성 vs 전략 다양성 분리 계산
            var cardPickCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var c in byCard)
            {
                if (c.PickedCount > 0)
                    cardPickCounts[c.CardId] = c.PickedCount;
            }
            var cardDiversity = ComputeDiversity(cardPickCounts, unclassifiedCount: 0, scopeLabel: "CardSelectionDiversity");

            var strategyCountsForDiv = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var kv in tcr1Summary.StrategyCounts)
            {
                if (kv.Key != Tcr1StrategyClass.Unclassifiable && kv.Value > 0)
                    strategyCountsForDiv[kv.Key.ToString()] = kv.Value;
            }
            var strategyDiversity = ComputeDiversity(strategyCountsForDiv, tcr1Summary.UnclassifiableRuns, scopeLabel: "StrategyDiversity");

            var startingRelicReport = EvaluateStartingRelicContribution(request.StartingRelicObservations);
            var rd21Items = BuildRd21Items16(population, overallWinRate, byFloor, byBoss, accepted, strategyDiversity, startingRelicReport);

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
                byClass,
                byPolicy,
                byClassPolicy,
                byScope,
                byTermination,
                byFloor,
                byBoss,
                byCard,
                byRelic,
                byTrap,
                tcr1Summary,
                cardDiversity,
                strategyDiversity,
                startingRelicReport,
                rd21Items,
                request.IsOfficialLargeScaleMeasurement,
                includesHuman,
                naturalBotRuns,
                preparedFixtureRuns,
                request.ReproductionRecipe,
                legacyCardRejections,
                nonDetMeta);
        }

        // ---------- 7. 결정적 JSON 보고 직렬화 ----------

        /// <summary>
        /// 동일 입력 및 권위 결과에 대해 항상 바이트 단위로 동일한 결정적 JSON 보고를 생성한다 (IMP-063 §24).
        /// 비결정적 시간 메타데이터는 <paramref name="includeNonDeterministicMetadata"/>=true일 때만 별도 섹션에 포함한다.
        /// </summary>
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
                    w.WriteNumber("naturalBotRunCount", report.NaturalBotRunCount);
                    w.WriteNumber("preparedFixtureRunCount", report.PreparedFixtureRunCount);
                    w.WriteString("reproductionRecipe", report.ReproductionRecipe);

                    w.WritePropertyName("population");
                    w.WriteStartObject();
                    w.WriteNumber("requestedRuns", report.Population.RequestedRuns);
                    w.WriteNumber("executedRuns", report.Population.ExecutedRuns);
                    w.WriteNumber("validResults", report.Population.ValidResults);
                    w.WriteNumber("eligibleFullRuns", report.Population.EligibleFullRuns);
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

                    w.WritePropertyName("tcr1Summary");
                    w.WriteStartObject();
                    w.WriteString("formulaId", report.Tcr1Summary.FormulaId);
                    w.WriteNumber("evaluatedRuns", report.Tcr1Summary.EvaluatedRuns);
                    w.WriteNumber("validRuns", report.Tcr1Summary.ValidRuns);
                    w.WriteNumber("invalidatedRuns", report.Tcr1Summary.InvalidatedRuns);
                    w.WriteNumber("unclassifiableRuns", report.Tcr1Summary.UnclassifiableRuns);
                    w.WriteBoolean("anyCheckMismatch", report.Tcr1Summary.AnyCheckMismatch);
                    w.WriteEndObject();

                    w.WritePropertyName("strategyDiversity");
                    WriteDiversity(w, report.StrategyDiversity);

                    w.WritePropertyName("cardSelectionDiversity");
                    WriteDiversity(w, report.CardSelectionDiversity);

                    w.WritePropertyName("startingRelicReport");
                    w.WriteStartObject();
                    w.WriteString("status", report.StartingRelicReport.Status);
                    WriteNullableDouble(w, "meanDeltaW", report.StartingRelicReport.MeanDeltaW);
                    WriteNullableDouble(w, "ratioMaxOverMin", report.StartingRelicReport.RatioMaxOverMin);
                    w.WriteBoolean("meetsRelativeRangePointEstimate", report.StartingRelicReport.MeetsRelativeRangePointEstimate);
                    w.WriteBoolean("meetsRatioPointEstimate", report.StartingRelicReport.MeetsRatioPointEstimate);
                    w.WriteBoolean("isOfficialConfidenceIntervalVerdictSatisfied", report.StartingRelicReport.IsOfficialConfidenceIntervalVerdictSatisfied);
                    w.WriteEndObject();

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

        private sealed class ProcessedRunRecord
        {
            public OfficialValidatedRunInput Input;
            public OfficialConsumerValidationReport Validation;
            public Tcr1RunEvaluation Tcr1;
            public bool IsTcr1Invalidated;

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
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0}|{1}|{2}|{3:D20}|{4}|{5}|{6}|{7}",
                inp.ComparisonGroup, cls, pol, seed, scope, mf, (int)inp.SeedSetKind, inp.RunTag);
        }

        private static string BuildSeedPlanMatchKey(OfficialValidatedRunInput inp)
        {
            if (inp == null) return null;
            if (inp.RunRequest != null)
            {
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}|{1}|{2}|{3}|{4}|{5}|{6}",
                    inp.ComparisonGroup,
                    inp.RunRequest.ClassId ?? "",
                    inp.Policy?.PolicyId ?? "",
                    inp.RunRequest.Seed,
                    (int)inp.RunRequest.Scope,
                    inp.RunRequest.MaxFloor,
                    (int)inp.SeedSetKind);
            }
            if (inp.BattleRequest != null)
            {
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "{0}|{1}|{2}|{3}|{4}|{5}|{6}",
                    inp.ComparisonGroup,
                    inp.BattleRequest.ClassId ?? "",
                    inp.Policy?.PolicyId ?? "",
                    inp.BattleRequest.RunSeed,
                    (int)OfficialSimScope.SingleBattle,
                    1,
                    (int)inp.SeedSetKind);
            }
            return null;
        }

        private static IReadOnlyList<MultiDimensionalStatSlice> BuildSlices(
            string dimension,
            List<ProcessedRunRecord> records,
            Func<ProcessedRunRecord, string> keySelector)
        {
            var groups = records
                .GroupBy(keySelector, StringComparer.Ordinal)
                .OrderBy(g => g.Key, StringComparer.Ordinal);

            var list = new List<MultiDimensionalStatSlice>();
            foreach (var g in groups)
            {
                int total = 0, full = 0, wins = 0, defs = 0, forf = 0, scoped = 0, standalone = 0, unfin = 0, errRej = 0;
                double floorSum = 0, nodeSum = 0, cmdSum = 0, turnSum = 0;
                int normalMetricCount = 0;
                int battleCountForTurns = 0;

                foreach (var p in g)
                {
                    total++;
                    if (p.IsTcr1Invalidated || !p.Validation.IsAcceptedForOfficialStats)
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
                    dimension,
                    g.Key,
                    total,
                    full,
                    wins,
                    defs,
                    forf,
                    scoped,
                    standalone,
                    unfin,
                    errRej,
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
                .OrderBy(e => e.Floor)
                .ThenBy(e => e.Id, StringComparer.Ordinal)
                .ToArray();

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
            ProcessedRunRecord[] accepted,
            ProcessedRunRecord[] acceptedFullRuns,
            HashSet<string> officialCardSet)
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
                // 1) 명시적 제시/선택/획득 관측
                foreach (var o in p.Input.CardOffers)
                {
                    if (!officialCardSet.Contains(o.CardId)) continue;
                    Inc(offered, o.CardId);
                    if (o.WasEligible) Inc(eligible, o.CardId);
                    if (o.WasPicked) Inc(picked, o.CardId);
                    if (o.WasAcquired) Inc(acquired, o.CardId);
                }

                // 2) 실행 명령 근거에서 실제 PlayCard 사용 횟수 및 보상 선택 집계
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

            // 3) 적격 전체 런 기준 보유군 vs 비보유군 승률 (중복 인스턴스는 런당 1회 보유로 구분)
            int totalFullRuns = acceptedFullRuns.Length;
            int totalFullWins = acceptedFullRuns.Count(p => p.Validation.IsFullRunVictory);
            foreach (var p in acceptedFullRuns)
            {
                var distinctOwned = new HashSet<string>(
                    p.Input.Result.FinalDeckCardIds.Where(id => officialCardSet.Contains(id)),
                    StringComparer.Ordinal);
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
                int off = Get(offered, cid);
                int elig = Get(eligible, cid);
                int pick = Get(picked, cid);
                int acq = Get(acquired, cid);
                int ownR = Get(ownedRuns, cid);
                int ownW = Get(ownedWins, cid);
                int notOwnR = totalFullRuns - ownR;
                int notOwnW = totalFullWins - ownW;
                int pl = Get(played, cid);

                string reason = null;
                if (elig == 0 && (ownR == 0 || notOwnR == 0))
                    reason = "ZERO_ELIGIBLE_OFFERS_AND_MISSING_COMPARATOR_GROUP";
                else if (ownR == 0 || notOwnR == 0)
                    reason = "ZERO_COMPARATOR_GROUP_FOR_DELTA_WINRATE";
                else if (elig == 0)
                    reason = "ZERO_ELIGIBLE_OFFERS_FOR_PICK_RATE";

                list.Add(new CardContributionStat(cid, off, elig, pick, acq, ownR, ownW, notOwnR, notOwnW, pl, reason));
            }
            return list;
        }

        private static IReadOnlyList<RelicStatEntry> BuildRelicStats(ProcessedRunRecord[] acceptedFullRuns, OfficialProductCatalog catalog)
        {
            var owned = new Dictionary<string, int>(StringComparer.Ordinal);
            var wins = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var p in acceptedFullRuns)
            {
                bool won = p.Validation.IsFullRunVictory;
                foreach (string rid in p.Input.Result.FinalRelicIds.Distinct(StringComparer.Ordinal))
                {
                    Inc(owned, rid);
                    if (won) Inc(wins, rid);
                }
            }

            var list = new List<RelicStatEntry>();
            foreach (var row in catalog.Raw.Schema.RowsOf(SchemaTableNames.RelicDef).OrderBy(r => r.Str("id"), StringComparer.Ordinal))
            {
                string id = row.Str("id");
                string kind = row.Str("kind");
                list.Add(new RelicStatEntry(id, kind, Get(owned, id), Get(wins, id)));
            }
            return list;
        }

        private static IReadOnlyList<TrapStatEntry> BuildTrapStats(
            ProcessedRunRecord[] accepted,
            ProcessedRunRecord[] acceptedFullRuns,
            CardDefinition[] officialTrapCards,
            HashSet<string> officialTrapIdSet)
        {
            var acq = new Dictionary<string, int>(StringComparer.Ordinal);
            var inst = new Dictionary<string, int>(StringComparer.Ordinal);
            var fired = new Dictionary<string, int>(StringComparer.Ordinal);
            var expired = new Dictionary<string, int>(StringComparer.Ordinal);
            var ownR = new Dictionary<string, int>(StringComparer.Ordinal);
            var ownW = new Dictionary<string, int>(StringComparer.Ordinal);
            var contrib = new Dictionary<string, long>(StringComparer.Ordinal);

            foreach (var p in accepted)
            {
                foreach (string cid in p.Input.Result.FinalDeckCardIds)
                {
                    if (officialTrapIdSet.Contains(cid)) Inc(acq, cid);
                }

                // 전투 이벤트 로그에서 실제 TrapInstalled / TrapFired / TrapRemoved 집계
                foreach (var b in p.Input.Result.Battles)
                {
                    if (b.EventLog == null) continue;
                    var orderToCardId = new Dictionary<int, string>();
                    foreach (var ev in b.EventLog.Events)
                    {
                        if (ev.Kind == BattleEventKind.TrapInstalled && !string.IsNullOrEmpty(ev.DetailCode) && officialTrapIdSet.Contains(ev.DetailCode))
                        {
                            Inc(inst, ev.DetailCode);
                            if (ev.DeltaValue.HasValue) orderToCardId[ev.DeltaValue.Value] = ev.DetailCode;
                        }
                        else if (ev.Kind == BattleEventKind.TrapFired && !string.IsNullOrEmpty(ev.DetailCode))
                        {
                            string cardId = ev.DetailCode.Split(':')[0];
                            if (officialTrapIdSet.Contains(cardId)) Inc(fired, cardId);
                        }
                        else if (ev.Kind == BattleEventKind.TrapRemoved && string.Equals(ev.ResolutionReason, "Expired", StringComparison.Ordinal))
                        {
                            if (ev.DeltaValue.HasValue && orderToCardId.TryGetValue(ev.DeltaValue.Value, out string cid))
                                Inc(expired, cid);
                        }
                    }
                }

                if (p.Tcr1 != null && p.Tcr1.IsValid)
                {
                    foreach (var bi in p.Input.Tcr1BattleInputs)
                    {
                        foreach (var dr in bi.DamageRecords)
                        {
                            if (dr.Category == Tcr1Category.Trap && officialTrapIdSet.Contains(dr.SourceId))
                            {
                                contrib[dr.SourceId] = (contrib.TryGetValue(dr.SourceId, out long prev) ? prev : 0L)
                                    + dr.EnemyHpLost + dr.EnemyShieldBroken;
                            }
                        }
                    }
                }
            }

            foreach (var p in acceptedFullRuns)
            {
                bool won = p.Validation.IsFullRunVictory;
                foreach (string cid in p.Input.Result.FinalDeckCardIds.Where(officialTrapIdSet.Contains).Distinct(StringComparer.Ordinal))
                {
                    Inc(ownR, cid);
                    if (won) Inc(ownW, cid);
                }
            }

            var list = new List<TrapStatEntry>(officialTrapCards.Length);
            foreach (var t in officialTrapCards)
            {
                int iCount = Get(inst, t.Id);
                int fCount = Get(fired, t.Id);
                int eCount = Get(expired, t.Id);
                int unfired = Math.Max(0, iCount - fCount);
                long cVal = contrib.TryGetValue(t.Id, out long cv) ? cv : 0L;
                list.Add(new TrapStatEntry(t.Id, t.Class, Get(acq, t.Id), iCount, fCount, unfired, eCount, Get(ownR, t.Id), Get(ownW, t.Id), cVal));
            }
            return list;
        }

        private static Tcr1AggregateSummary BuildTcr1Summary(List<ProcessedRunRecord> processed)
        {
            int evaluated = 0, valid = 0, invalidated = 0, unclassifiable = 0;
            var counts = new Dictionary<Tcr1StrategyClass, int>();
            var wins = new Dictionary<Tcr1StrategyClass, int>();
            foreach (Tcr1StrategyClass sc in Enum.GetValues(typeof(Tcr1StrategyClass)))
            {
                counts[sc] = 0;
                wins[sc] = 0;
            }
            var totals = new Dictionary<Tcr1Category, long>
            {
                [Tcr1Category.Trap] = 0L,
                [Tcr1Category.Magic] = 0L,
                [Tcr1Category.Summon] = 0L,
                [Tcr1Category.Other] = 0L
            };

            foreach (var p in processed)
            {
                if (p.Tcr1 == null) continue;
                evaluated++;
                if (!p.Tcr1.IsValid)
                {
                    invalidated++;
                    continue;
                }
                if (!p.Validation.IsAcceptedForOfficialStats) continue;

                valid++;
                counts[p.Tcr1.StrategyClass]++;
                if (p.Validation.IsFullRunVictory)
                    wins[p.Tcr1.StrategyClass]++;
                if (p.Tcr1.StrategyClass == Tcr1StrategyClass.Unclassifiable)
                    unclassifiable++;
                foreach (var kv in p.Tcr1.TotalByCategory)
                    totals[kv.Key] += kv.Value;
            }

            return new Tcr1AggregateSummary(
                evaluated, valid, invalidated, unclassifiable,
                new ReadOnlyDictionary<Tcr1StrategyClass, int>(counts),
                new ReadOnlyDictionary<Tcr1StrategyClass, int>(wins),
                new ReadOnlyDictionary<Tcr1Category, long>(totals));
        }

        private static TimingAggregateSummary BuildTimingSummary(ProcessedRunRecord[] accepted)
        {
            int simMeasured = 0, unmeasured = 0, humanMeasured = 0, aiGuiMeasured = 0;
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

            return new TimingAggregateSummary(
                total,
                simMeasured,
                unmeasured,
                humanMeasured,
                aiGuiMeasured,
                simMeasured > 0 ? simMsSum / simMeasured : (double?)null,
                battleMsCount > 0 ? battleMsSum / battleMsCount : (double?)null,
                nonBattleMsCount > 0 ? nonBattleMsSum / nonBattleMsCount : (double?)null,
                total > 0 ? roundsSum / total : (double?)null,
                total > 0 ? cmdsSum / total : (double?)null);
        }

        private static IReadOnlyList<Rd21MeasurementItemStatus> BuildRd21Items16(
            OfficialPopulationSummary pop,
            WilsonInterval overallWin,
            IReadOnlyList<FloorStatSlice> floors,
            IReadOnlyList<BossStatSlice> bosses,
            ProcessedRunRecord[] accepted,
            DiversityMetrics strategyDiv,
            StartingRelicContributionReport starterRelic)
        {
            int deckRecycles = 0, handOverflows = 0, revives = 0, evolutions = 0, fusions = 0;
            foreach (var p in accepted)
            {
                foreach (var b in p.Input.Result.Battles)
                {
                    if (b.EventLog == null) continue;
                    foreach (var ev in b.EventLog.Events)
                    {
                        if (ev.Kind == BattleEventKind.DeckRecycled) deckRecycles++;
                        else if (ev.Kind == BattleEventKind.HandOverflow) handOverflows++;
                        else if (ev.Kind == BattleEventKind.Revived) revives++;
                        else if (ev.Kind == BattleEventKind.Evolved) evolutions++;
                        else if (ev.Kind == BattleEventKind.FusionExecuted) fusions++;
                    }
                }
            }

            return new[]
            {
                new Rd21MeasurementItemStatus(1, "M01", "전체 런 완료율", "Implemented", $"eligible={pop.EligibleFullRuns},wins={pop.Wins},rate={(overallWin.RawRate.HasValue ? overallWin.RawRate.Value.ToString("F4", CultureInfo.InvariantCulture) : "N/A")}"),
                new Rd21MeasurementItemStatus(2, "M02", "클래스별 승률", "Implemented", "Computed in ByClass slices with Wilson 95% CI"),
                new Rd21MeasurementItemStatus(3, "M03", "층별 도달률 및 생존율", "Implemented", $"floors={floors.Count}"),
                new Rd21MeasurementItemStatus(4, "M04", "보스별 실패율", "Implemented", $"bosses={bosses.Count}"),
                new Rd21MeasurementItemStatus(5, "M05", "덱 순환 및 손패 초과", "Implemented", $"recycles={deckRecycles},overflows={handOverflows}"),
                new Rd21MeasurementItemStatus(6, "M06", "TOP 사용 및 부활 연계", "Implemented", $"revives={revives}"),
                new Rd21MeasurementItemStatus(7, "M07", "카드 선택률 및 ΔWinRate", "Implemented", "Observational owned-vs-not-owned separated from causal"),
                new Rd21MeasurementItemStatus(8, "M08", "유물 발동률", "Implemented", "ByRelic + H-RELIC-01 static prescan"),
                new Rd21MeasurementItemStatus(9, "M09", "시작 유물 기여도", "Implemented", starterRelic.Status),
                new Rd21MeasurementItemStatus(10, "M10", "어린 늑대 진화 도달률", "Implemented", $"evolutionsObserved={evolutions}"),
                new Rd21MeasurementItemStatus(11, "M11", "ELE 융합 재료 생존율", "Implemented", $"fusionsObserved={fusions}"),
                new Rd21MeasurementItemStatus(12, "M12", "시너지 관련 지표", "Implemented", "Supported via H-SYNERGY-01 & H-SYNERGY-02"),
                new Rd21MeasurementItemStatus(13, "M13", "교착 및 무한 연쇄", "Implemented", $"technicalIncompletions={pop.TechnicalIncompletions}"),
                new Rd21MeasurementItemStatus(14, "M14", "이벤트 선택률 및 사망률", "Implemented", "Tracked from CommandExecutions & VisitedNodeIds"),
                new Rd21MeasurementItemStatus(15, "M15", "전략 다양성 (Entropy/HHI)", "Implemented", $"H_norm={(strategyDiv.NormalizedEntropy.HasValue ? strategyDiv.NormalizedEntropy.Value.ToString("F4", CultureInfo.InvariantCulture) : "N/A")}"),
                new Rd21MeasurementItemStatus(16, "M16", "공격력 민감도 평가 지원", "Implemented", "Supported via DL-HBE H-STAT-02 (±1 sensitivity)")
            };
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

        private static void WriteNullableDouble(Utf8JsonWriter w, string name, double? value)
        {
            if (!value.HasValue || double.IsNaN(value.Value) || double.IsInfinity(value.Value))
                w.WriteNull(name);
            else
                w.WriteNumber(name, value.Value);
        }

        private static void Inc(Dictionary<string, int> dict, string key)
        {
            dict[key] = dict.TryGetValue(key, out int c) ? c + 1 : 1;
        }

        private static int Get(Dictionary<string, int> dict, string key) =>
            dict.TryGetValue(key, out int c) ? c : 0;

        public static IReadOnlyList<string> OfficialClassIds => OfficialClasses;
    }

    /// <summary>
    /// 실제 <see cref="OfficialCoreSimulator"/> 및 3종 전략 봇을 시드 계획대로 실행하고
    /// 원본 요청·정책·카탈로그를 그대로 보존한 <see cref="OfficialValidatedRunInput"/> 목록을 생성하는 실행기 (IMP-063 §6, §8, §27).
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
                var result = sim.Run(req, policy);
                sw?.Stop();

                var timing = measureWallClock
                    ? new OfficialExecutionTimingRecord(
                        OfficialTimeKind.SimulatorWallClock,
                        totalElapsedMs: sw.Elapsed.TotalMilliseconds,
                        battleElapsedMs: null,
                        nonBattleElapsedMs: null,
                        totalRounds: result.Battles.Sum(b => b.Turns),
                        totalCommands: result.CommandsExecuted)
                    : new OfficialExecutionTimingRecord(
                        OfficialTimeKind.Unmeasured,
                        totalElapsedMs: null,
                        battleElapsedMs: null,
                        nonBattleElapsedMs: null,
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
                    runTag: entry.CanonicalKey));
            }
            return outputs;
        }
    }
}
