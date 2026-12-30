using System;
using System.Collections.Generic;
using System.Linq;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>시작 유물 대응 비교의 한 실행(G0·G1·G2 중 하나)이 실제로 어떤 런이었는지 (EXEC-03 PM-F05).</summary>
    public sealed class StartingRelicArmEvidence
    {
        public string ClassId { get; }
        public string PolicyId { get; }
        public string PolicyVersion { get; }
        public long AppliedPolicySeed { get; }
        public long Seed { get; }
        public string SettingsKey { get; }
        public string ContentFingerprint { get; }
        public OfficialRunSourceKind SourceKind { get; }
        public OfficialSeedSetKind SeedSetKind { get; }
        public bool IsAcceptedFullRun { get; }
        public bool IsTcr1Valid { get; }
        public bool Won { get; }
        /// <summary>런을 시작할 때 실제로 가진 유물. 텔레메트리가 없거나 시작 유물 관측이 누락되면 null이고 근거로 쓸 수 없다 (EXEC-04 PM-F05-R).</summary>
        public IReadOnlyList<string> StartingRelicIds { get; }

        internal StartingRelicArmEvidence(string classId, string policyId, string policyVersion, long appliedPolicySeed, long seed, string settingsKey,
            string contentFingerprint, OfficialRunSourceKind sourceKind, OfficialSeedSetKind seedSetKind, bool isAcceptedFullRun, bool won,
            IEnumerable<string> startingRelicIds, bool isTcr1Valid = true)
        {
            ClassId = classId ?? string.Empty;
            PolicyId = policyId ?? string.Empty;
            PolicyVersion = policyVersion ?? string.Empty;
            AppliedPolicySeed = appliedPolicySeed;
            Seed = seed;
            SettingsKey = settingsKey ?? string.Empty;
            ContentFingerprint = contentFingerprint ?? string.Empty;
            SourceKind = sourceKind;
            SeedSetKind = seedSetKind;
            IsAcceptedFullRun = isAcceptedFullRun;
            IsTcr1Valid = isTcr1Valid;
            Won = won;
            StartingRelicIds = startingRelicIds == null ? null : OfficialSimFreeze.List(startingRelicIds);
        }

        public static StartingRelicArmEvidence From(OfficialValidatedRunInput run)
        {
            if (run == null) return null;
            var validation = OfficialStatisticsEngine.ValidateInput(run);
            var s = run.Result?.AppliedSettings;
            if (s == null) return null;
            bool tcr1Valid = OfficialStatisticsEngine.IsRunTcr1ValidAndBound(run, run.Catalog, out _, out _);
            bool bound = run.Telemetry != null
                && OfficialTcr1Engine.VerifyRunBinding(run.Result, run.Telemetry).Count == 0
                && OfficialTcr1Engine.VerifyRunTelemetryIntegrity(run.Result, run.Telemetry, run.Catalog).Count == 0
                && OfficialTcr1Engine.VerifyRunStrategyBinding(run.Result, run.Telemetry, run.RunStrategyContext, run.Catalog).Count == 0
                && run.Telemetry.HasObservedStartingRelics;
            return new StartingRelicArmEvidence(s.ClassId, s.PolicyId, s.PolicyVersion, s.AppliedPolicySeed, s.Seed, OfficialSampleFact.SettingsKeyOf(s),
                s.ContentFingerprint, run.SourceKind, run.SeedSetKind, validation.IsAcceptedForOfficialStats && validation.IsFullRunEligible,
                validation.IsFullRunVictory, bound ? run.Telemetry.StartingRelicIds : null, isTcr1Valid: tcr1Valid);
        }
    }

    /// <summary>
    /// 2단계 확인 표본의 계획 (RD-21 §20.2 4, PD-04 B). 크기는 1단계 공식 측정 뒤 MS-08에서 정하고 승인 근거를 남긴다. 여기서 만들어 내지 않는다.
    /// </summary>
    public sealed class StartingRelicStage2Plan
    {
        public int RequiredPairsPerClass { get; }
        public string ApprovalReference { get; }

        public StartingRelicStage2Plan(int requiredPairsPerClass, string approvalReference)
        {
            if (requiredPairsPerClass < 2) throw new ArgumentOutOfRangeException(nameof(requiredPairsPerClass));
            if (string.IsNullOrWhiteSpace(approvalReference)) throw new ArgumentException("approval reference required", nameof(approvalReference));
            RequiredPairsPerClass = requiredPairsPerClass;
            ApprovalReference = approvalReference;
        }
    }

    public static partial class OfficialStatisticsEngine
    {
        /// <summary>1단계 공식 규모: 정책마다 5,000쌍, 클래스마다 15,000쌍 (RD-21 §20.2 4).</summary>
        public const int StartingRelicStage1PairsPerPolicy = 5_000;

        private static readonly IReadOnlyDictionary<string, string> StarterByClass = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["NEC"] = RelicIds.StarterCrown, ["ELE"] = RelicIds.StarterCore, ["BEA"] = RelicIds.StarterToken, ["HOL"] = RelicIds.StarterScripture
        };

        private static readonly HashSet<string> NormalRelics = new HashSet<string>(
            RelicCatalog.CreateOfficial().All.Where(d => d.Category == RelicCategory.Normal).Select(d => d.Id), StringComparer.Ordinal);

        /// <summary>쌍 하나가 실제 G0/G1/G2 실행으로 뒷받침되지 않는 이유. 비어 있으면 근거가 있다.</summary>
        public static IReadOnlyList<string> VerifyStartingRelicEvidence(StartingRelicPairedSeedObservation row)
        {
            var issues = new List<string>();
            var arms = new[] { ("G0", row.G0Evidence, row.G0Won), ("G1", row.G1Evidence, row.G1Won), ("G2", row.G2Evidence, row.G2Won) };
            foreach (var (name, e, won) in arms)
            {
                if (e == null) { issues.Add(name + "_RUN_EVIDENCE_MISSING"); continue; }
                if (!e.IsAcceptedFullRun) issues.Add(name + "_NOT_AN_ACCEPTED_FULL_RUN");
                if (!e.IsTcr1Valid) issues.Add(name + "_TCR1_INVALID");
                if (e.SourceKind != OfficialRunSourceKind.NaturalBotSimulation) issues.Add(name + "_NOT_A_NATURAL_BOT_RUN");
                if (e.ClassId != row.ClassId || e.PolicyId != row.PolicyId || e.Seed != row.Seed) issues.Add(name + "_BELONGS_TO_ANOTHER_PAIR");
                if (e.ContentFingerprint != row.ContentFingerprint) issues.Add(name + "_FINGERPRINT_MISMATCH");
                if (e.Won != won) issues.Add(name + "_OUTCOME_DIFFERS_FROM_RUN");
                if (e.StartingRelicIds == null)
                {
                    issues.Add(name + "_STARTING_RELIC_OBSERVATION_MISSING");
                    continue;
                }
                bool relicOk = name == "G0" ? e.StartingRelicIds.Count == 0
                    : name == "G1" ? e.StartingRelicIds.Count == 1 && NormalRelics.Contains(e.StartingRelicIds[0])
                    : StarterByClass.TryGetValue(row.ClassId, out string starter) && e.StartingRelicIds.SequenceEqual(new[] { starter });
                if (!relicOk) issues.Add(name + "_STARTING_RELIC_MISMATCH");
            }
            var present = arms.Where(a => a.Item2 != null).Select(a => a.Item2).ToArray();
            if (present.Select(e => (e.SettingsKey, e.PolicyVersion, e.AppliedPolicySeed, e.SeedSetKind)).Distinct().Count() > 1) issues.Add("ARMS_RAN_WITH_DIFFERENT_SETTINGS");
            return issues;
        }

        /// <summary>
        /// 동일 시드 대응 관측에서 시작 유물 기여도의 점추정·잠정 신뢰구간·공식 최종 판정을 <b>서로 다른 값</b>으로 낸다 (EXEC-03 PM-F05).
        /// 최종 판정은 1단계 공식 규모, 승인된 2단계 표본 크기, 1단계와 겹치지 않는 확인 시드, 모든 쌍의 실제 실행 근거가 있어야만 가능하다.
        /// </summary>
        public static StartingRelicContributionReport EvaluateStartingRelicPaired(
            IEnumerable<StartingRelicPairedSeedObservation> pairedObservations,
            StartingRelicStage2Plan stage2Plan = null,
            IEnumerable<StartingRelicPairedSeedObservation> stage1Observations = null)
        {
            var obs = (pairedObservations ?? Array.Empty<StartingRelicPairedSeedObservation>()).Where(o => o != null).ToArray();
            if (obs.Length == 0)
                return new StartingRelicContributionReport(
                    Array.Empty<StartingRelicClassResult>(), false, true, 0,
                    null, null, null, null, false, false, false, false, false,
                    "UNMEASURED_PENDING_G0_G1_G2_EXPERIMENT", new[] { "No paired G0/G1/G2 observations supplied." });

            var notes = new List<string>();
            bool fpConsistent = obs.Select(o => o.ContentFingerprint).Distinct(StringComparer.Ordinal).Count() == 1;
            if (!fpConsistent) notes.Add("INCONSISTENT_CONTENT_FINGERPRINTS_IN_PAIRED_EXPERIMENT");

            var seen = new HashSet<string>(StringComparer.Ordinal);
            int dupCount = 0;
            var rows = new List<StartingRelicPairedSeedObservation>();
            foreach (var row in obs)
            {
                if (!OfficialClassSet.Contains(row.ClassId)) { notes.Add("NON_OFFICIAL_CLASS:" + row.ClassId); continue; }
                string key = $"{row.ClassId}|{PairKey(row)}";
                if (!seen.Add(key)) { dupCount++; notes.Add("DUPLICATE_PAIRED_SEED:" + key); continue; }
                rows.Add(row);
            }
            var byClass = OfficialClasses.ToDictionary(c => c, c => rows.Where(r => r.ClassId == c).OrderBy(PairKey, StringComparer.Ordinal).ToArray(), StringComparer.Ordinal);
            var present = OfficialClasses.Where(c => byClass[c].Length > 0).ToArray();
            bool hasExact4 = present.Length == OfficialClasses.Length;
            if (!hasExact4) notes.Add("MISSING_ONE_OR_MORE_OFFICIAL_4_CLASSES");

            // 대응 차이. 비율 판정은 십진수로 해서 경계값이 흔들리지 않게 한다.
            var d20 = present.ToDictionary(c => c, c => byClass[c].Select(r => (r.G2Won ? 1.0 : 0.0) - (r.G0Won ? 1.0 : 0.0)).ToArray(), StringComparer.Ordinal);
            var d21 = present.ToDictionary(c => c, c => byClass[c].Select(r => (r.G2Won ? 1.0 : 0.0) - (r.G1Won ? 1.0 : 0.0)).ToArray(), StringComparer.Ordinal);
            var exact = present.ToDictionary(c => c, c => (decimal)(byClass[c].Count(r => r.G2Won) - byClass[c].Count(r => r.G0Won)) / byClass[c].Length, StringComparer.Ordinal);
            double? Se(double[] diffs) => diffs.Length >= 2 ? PairedBinarySe(diffs, diffs.Average()) : (double?)null;
            bool allSe = hasExact4 && present.All(c => d20[c].Length >= 2);
            bool hasNonPositive = exact.Values.Any(v => v <= 0m);
            decimal? exactMean = present.Length > 0 ? exact.Values.Sum() / present.Length : (decimal?)null;
            bool ratioComputable = hasExact4 && !hasNonPositive;

            // 네 클래스가 같은 (정책, 시드)로 짝지어졌으면 쌍 단위로 선형화해 클래스 사이 상관까지 반영한다. 아니면 독립으로 더한다.
            bool blocked = hasExact4 && present.Skip(1).All(c => byClass[c].Select(PairKey).SequenceEqual(byClass[present[0]].Select(PairKey)));
            double SeOfLinear(IReadOnlyDictionary<string, double> weight)
            {
                if (!blocked) return Math.Sqrt(weight.Sum(w => Math.Pow(w.Value * Se(d20[w.Key]).Value, 2)));
                var combined = Enumerable.Range(0, d20[present[0]].Length).Select(i => weight.Sum(w => w.Value * d20[w.Key][i])).ToArray();
                return PairedBinarySe(combined, combined.Average());
            }

            var results = new List<StartingRelicClassResult>();
            foreach (string cls in present)
            {
                var own = byClass[cls];
                int n = own.Length;
                double delta = (double)exact[cls], delta21 = d21[cls].Average();
                double? se20 = Se(d20[cls]), se21 = Se(d21[cls]);
                double? rel = null, relLo = null, relHi = null;
                bool relPoint = false, relCi = false;
                if (ratioComputable)
                {
                    decimal exactRel = 100m * exact[cls] / exactMean.Value;
                    rel = (double)exactRel;
                    relPoint = exactRel >= 90m && exactRel <= 110m;
                    if (allSe)
                    {
                        // Rel = 100·Δc/M이고 M도 추정값이다. ∂Rel/∂Δj = (100/M)·(δcj − (Δc/M)/4).
                        double mean = (double)exactMean.Value;
                        double se = SeOfLinear(present.ToDictionary(j => j, j => 100.0 / mean * ((j == cls ? 1.0 : 0.0) - delta / mean / present.Length), StringComparer.Ordinal));
                        relLo = rel - WilsonInterval.Z95 * se;
                        relHi = rel + WilsonInterval.Z95 * se;
                        relCi = relLo.Value >= 90.0 && relHi.Value <= 110.0;
                    }
                }
                var rounds = own.Where(r => r.G0Rounds.HasValue && r.G2Rounds.HasValue).ToArray();
                results.Add(new StartingRelicClassResult(
                    cls, ComputeWilson95(own.Count(r => r.G0Won), n), ComputeWilson95(own.Count(r => r.G1Won), n), ComputeWilson95(own.Count(r => r.G2Won), n),
                    delta, delta21, rel, rounds.Length > 0 ? rounds.Average(r => r.G0Rounds.Value - r.G2Rounds.Value) : (double?)null,
                    meetsRelative90To110Override: relPoint,
                    deltaWG2MinusG0Se: se20, deltaWG2MinusG0CiLower: delta - WilsonInterval.Z95 * se20, deltaWG2MinusG0CiUpper: delta + WilsonInterval.Z95 * se20,
                    deltaWG2MinusG1Se: se21, deltaWG2MinusG1CiLower: delta21 - WilsonInterval.Z95 * se21, deltaWG2MinusG1CiUpper: delta21 + WilsonInterval.Z95 * se21,
                    relativeCiLower: relLo, relativeCiUpper: relHi, meetsRelative90To110WithCi: relCi));
            }

            double? ratio = null, ratioLo = null, ratioHi = null;
            bool ratioPoint = false, ratioCi = false;
            if (ratioComputable)
            {
                decimal exactRatio = exact.Values.Max() / exact.Values.Min();
                ratio = (double)exactRatio;
                ratioPoint = exactRatio <= 1.22m;
                if (allSe)
                {
                    string top = present.OrderByDescending(c => exact[c]).First(), low = present.OrderBy(c => exact[c]).First();
                    double SeRatio(string a, string b) => a == b ? 0.0 : SeOfLinear(new Dictionary<string, double>(StringComparer.Ordinal)
                    {
                        [a] = 1.0 / (double)exact[b], [b] = -(double)exact[a] / ((double)exact[b] * (double)exact[b])
                    });
                    ratioLo = Math.Max(1.0, ratio.Value - WilsonInterval.Z95 * SeRatio(top, low));
                    // 어느 두 클래스가 최대·최소인지도 불확실하다. 모든 짝의 상한 가운데 가장 큰 값을 쓴다.
                    ratioHi = present.SelectMany(a => present.Where(b => b != a).Select(b => (double)(exact[a] / exact[b]) + WilsonInterval.Z95 * SeRatio(a, b))).Max();
                    ratioCi = ratioHi.Value <= 1.22;
                }
            }
            else if (hasNonPositive) notes.Add("ABNORMAL_NON_POSITIVE_DELTA_W_DETECTED");

            // 불일치가 한 번도 바뀌지 않은 표본(분산 0)의 구간은 확실하다는 뜻이 아니라 구간을 낼 수 없다는 뜻이다.
            var degenerate = present.Where(c => Se(d20[c]) == 0.0).ToArray();
            foreach (string c in degenerate) notes.Add("DEGENERATE_ZERO_VARIANCE_SAMPLE:" + c);
            bool relAll = ratioComputable && results.All(r => r.MeetsRelative90To110);
            bool provisionalCi = fpConsistent && dupCount == 0 && ratioComputable && allSe && degenerate.Length == 0 && relAll && ratioPoint && ratioCi
                && results.All(r => r.MeetsRelative90To110WithCi);

            var blockers = FinalVerdictBlockers(rows, byClass, stage2Plan, stage1Observations);
            if (degenerate.Length > 0) blockers.Add("CONFIDENCE_INTERVAL_NOT_ESTIMABLE_ZERO_VARIANCE");
            bool final = provisionalCi && blockers.Count == 0;

            string status;
            if (!fpConsistent || dupCount > 0) status = "INVALID_PAIRED_EXPERIMENT_CONDITIONS";
            else if (!hasExact4) status = "INCOMPLETE_OR_INVALID_CLASS_SET";
            else if (hasNonPositive) status = "ABNORMAL_NON_POSITIVE_DELTA_W";
            else if (final) status = "OFFICIAL_CRITERIA_MET_WITH_PAIRED_CI";
            else if (provisionalCi) status = "PROVISIONAL_CI_MET_FINAL_VERDICT_NOT_ALLOWED";
            else if (relAll && ratioPoint) status = "POINT_ESTIMATE_MET_CI_NOT_YET_SATISFIED";
            else status = "POINT_ESTIMATE_NOT_MET";

            return new StartingRelicContributionReport(
                results, hasExact4, isPairedExperiment: true, pairedSeedCount: rows.Count,
                (double?)exactMean, ratio, ratioLo, ratioHi,
                hasNonPositive, ratioComputable, relAll, ratioPoint, final, status, notes,
                isProvisionalCiSatisfied: provisionalCi, finalVerdictBlockers: blockers);
        }

        private static string PairKey(StartingRelicPairedSeedObservation r) =>
            string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0}|{1:D20}", r.PolicyId, r.Seed);

        private static SortedSet<string> FinalVerdictBlockers(
            IReadOnlyList<StartingRelicPairedSeedObservation> rows, IReadOnlyDictionary<string, StartingRelicPairedSeedObservation[]> byClass,
            StartingRelicStage2Plan plan, IEnumerable<StartingRelicPairedSeedObservation> stage1Observations)
        {
            var blockers = new SortedSet<string>(StringComparer.Ordinal);
            void Evidence(string stage, IEnumerable<StartingRelicPairedSeedObservation> list)
            {
                foreach (var issue in list.SelectMany(VerifyStartingRelicEvidence).GroupBy(i => i, StringComparer.Ordinal)) blockers.Add($"{stage}:{issue.Key}:{issue.Count()}");
            }
            Evidence("STAGE2", rows);
            if (rows.Any(r => r.G2Evidence != null && r.G2Evidence.SeedSetKind != OfficialSeedSetKind.Holdout && r.G2Evidence.SeedSetKind != OfficialSeedSetKind.OfficialValidation))
                blockers.Add("STAGE2:NOT_CONFIRMATION_SEEDS");

            var stage1 = (stage1Observations ?? Array.Empty<StartingRelicPairedSeedObservation>()).Where(o => o != null).ToArray();
            if (stage1.Length == 0) blockers.Add("STAGE1_OFFICIAL_MEASUREMENT_MISSING");
            else
            {
                Evidence("STAGE1", stage1);
                var s1Seen = new HashSet<string>(StringComparer.Ordinal);
                int s1Dup = 0;
                foreach (var r in stage1)
                {
                    if (!OfficialClassSet.Contains(r.ClassId)) blockers.Add("STAGE1_NON_OFFICIAL_CLASS:" + r.ClassId);
                    if (!s1Seen.Add($"{r.ClassId}|{PairKey(r)}")) s1Dup++;
                }
                if (s1Dup > 0) blockers.Add($"STAGE1_DUPLICATE_PAIRS:{s1Dup}");
                foreach (string cls in OfficialClasses)
                    foreach (string pol in OfficialStrategyPolicyIds.All)
                    {
                        int n = stage1.Where(r => r.ClassId == cls && r.PolicyId == pol).Select(r => r.Seed).Distinct().Count();
                        if (n < StartingRelicStage1PairsPerPolicy) blockers.Add($"STAGE1_SHORT:{cls}|{pol}:{n}/{StartingRelicStage1PairsPerPolicy}");
                    }
                var used = new HashSet<long>(stage1.Select(r => r.Seed));
                if (rows.Any(r => used.Contains(r.Seed))) blockers.Add("STAGE2_REUSES_STAGE1_SEEDS");
                if (rows.Count > 0 && stage1.Any(r => r.ContentFingerprint != rows[0].ContentFingerprint)) blockers.Add("STAGE1_FINGERPRINT_DIFFERS");
            }

            if (plan == null) blockers.Add("STAGE2_SAMPLE_SIZE_NOT_DETERMINED_MS08");
            else
                foreach (string cls in OfficialClasses)
                {
                    if (byClass[cls].Length < plan.RequiredPairsPerClass) blockers.Add($"STAGE2_SHORT:{cls}:{byClass[cls].Length}/{plan.RequiredPairsPerClass}");
                    if (byClass[cls].GroupBy(r => r.PolicyId, StringComparer.Ordinal).Select(g => g.Count()).Distinct().Count() > 1
                        || OfficialStrategyPolicyIds.All.Any(p => byClass[cls].All(r => r.PolicyId != p)))
                        blockers.Add("STAGE2_POLICIES_NOT_BALANCED:" + cls);
                }
            return blockers;
        }
    }
}
