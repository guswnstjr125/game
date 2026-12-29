using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace DarkLegion.Sim
{
    /// <summary>표본 1건이 공식 60,000런의 한 칸을 채울 수 있는지 정하는 사실들 (EXEC-03 PM-F03). 값은 실제 결과·요청·검증에서만 온다.</summary>
    public sealed class OfficialSampleFact
    {
        public string ComparisonGroup { get; }
        public string ClassId { get; }
        public string PolicyId { get; }
        public long Seed { get; }
        public OfficialSeedSetKind SeedSetKind { get; }
        public OfficialRunSourceKind SourceKind { get; }
        /// <summary>원본 요청 대조와 일반 검증을 통과한 완결 전체 런인지.</summary>
        public bool IsAcceptedFullRun { get; }
        public bool IsScopedRun { get; }
        public bool IsTcr1Invalid { get; }
        public string PolicyVersion { get; }
        /// <summary>클래스·정책·시드를 뺀 나머지 실행 설정. 한 표본 안에서 모두 같아야 한다.</summary>
        public string SettingsKey { get; }
        public string ContentFingerprint { get; }
        /// <summary>IMP-061A 사용 제한 L01~L03 위반. 비어 있어야 한다.</summary>
        public IReadOnlyList<string> UsageLimitViolations { get; }

        internal OfficialSampleFact(
            string comparisonGroup, string classId, string policyId, long seed, OfficialSeedSetKind seedSetKind, OfficialRunSourceKind sourceKind,
            bool isAcceptedFullRun, bool isScopedRun, bool isTcr1Invalid, string policyVersion, string settingsKey, string contentFingerprint,
            IEnumerable<string> usageLimitViolations = null)
        {
            ComparisonGroup = comparisonGroup ?? string.Empty;
            ClassId = classId ?? string.Empty;
            PolicyId = policyId ?? string.Empty;
            Seed = seed;
            SeedSetKind = seedSetKind;
            SourceKind = sourceKind;
            IsAcceptedFullRun = isAcceptedFullRun;
            IsScopedRun = isScopedRun;
            IsTcr1Invalid = isTcr1Invalid;
            PolicyVersion = policyVersion ?? string.Empty;
            SettingsKey = settingsKey ?? string.Empty;
            ContentFingerprint = contentFingerprint ?? string.Empty;
            UsageLimitViolations = OfficialSimFreeze.List(usageLimitViolations);
        }

        public static OfficialSampleFact From(OfficialValidatedRunInput input, OfficialConsumerValidationReport validation, bool isTcr1Invalid)
        {
            if (input == null) throw new ArgumentNullException(nameof(input));
            var s = input.Result?.AppliedSettings;
            bool accepted = validation != null && validation.IsAcceptedForOfficialStats && validation.IsFullRunEligible;
            return new OfficialSampleFact(
                input.ComparisonGroup,
                s?.ClassId ?? input.RunRequest?.ClassId ?? input.BattleRequest?.ClassId,
                s?.PolicyId ?? input.Policy?.PolicyId,
                s?.Seed ?? input.RunRequest?.Seed ?? input.BattleRequest?.RunSeed ?? 0L,
                input.SeedSetKind, input.SourceKind, accepted,
                validation != null && (validation.EffectiveUsageKind == OfficialSimUsageKind.ScopedRun || validation.EffectiveUsageKind == OfficialSimUsageKind.StandaloneBattle),
                isTcr1Invalid, s?.PolicyVersion, SettingsKeyOf(s), s?.ContentFingerprint, UsageLimitsOf(input, validation));
        }

        internal static string SettingsKeyOf(OfficialAppliedExecutionSettings s) => s == null
            ? string.Empty
            : string.Format(CultureInfo.InvariantCulture, "scope={0};maxFloor={1};battle={2};turns={3};actions={4};commands={5};autoSteps={6}",
                (int)s.Scope, s.MaxFloor, s.IsStandaloneBattle ? 1 : 0, s.BattleTurnLimit, s.ActionsPerTurnLimit, s.RunCommandLimit, s.AutoAttackStepLimit);

        /// <summary>
        /// L01: 원본 요청을 보존하고 그 요청과 대조해야 한다. L02: 자동 공격 뒤 차단 사유는 통계 근거가 아니며 전투 기록의 실제 원장이 근거다.
        /// L03: 사건 내용 해시는 손상 검출용이다. 해시가 맞는다는 사실이 원본 요청 대조를 대신할 수 없다.
        /// </summary>
        private static IEnumerable<string> UsageLimitsOf(OfficialValidatedRunInput input, OfficialConsumerValidationReport validation)
        {
            bool compared = validation?.RequestValidation != null && validation.RequestValidation.IsValid;
            if (!input.HasOriginalRequest) yield return "L01_ORIGINAL_REQUEST_MISSING";
            else if (!compared) yield return "L01_REQUEST_COMPARISON_FAILED";
            if (input.Result != null && input.Result.Battles.Any(b => b.EventLog == null))
                yield return "L02_BATTLE_EVENT_LEDGER_MISSING";
            if (!compared && input.Result != null && input.Result.Battles.Any(b => !string.IsNullOrEmpty(b.FinalStateHash)))
                yield return "L03_CONTENT_HASH_IS_NOT_PROVENANCE";
        }
    }

    /// <summary>클래스 1종 × 정책 1종 한 칸의 표본 판정.</summary>
    public sealed class OfficialSampleCell
    {
        public string ComparisonGroup { get; }
        public string ClassId { get; }
        public string PolicyId { get; }
        /// <summary>이 칸에서 적격인 서로 다른 홀드아웃 시드 수.</summary>
        public int EligibleSeeds { get; }
        /// <summary>같은 비교군의 모든 칸에 공통으로 있는 적격 시드 수 (공통 난수 대응).</summary>
        public int PairedSeeds { get; }
        public int RequiredSeeds => OfficialSampleReport.RequiredSeedsPerCell;
        public int MissingSeeds => Math.Max(0, RequiredSeeds - PairedSeeds);
        public int DuplicateSeeds { get; }
        public int ExploreRuns { get; }
        public int ScopedRuns { get; }
        public int RejectedRuns { get; }
        public bool IsSatisfied => PairedSeeds >= RequiredSeeds && DuplicateSeeds == 0;

        internal OfficialSampleCell(string comparisonGroup, string classId, string policyId, int eligibleSeeds, int pairedSeeds,
            int duplicateSeeds, int exploreRuns, int scopedRuns, int rejectedRuns)
        {
            ComparisonGroup = comparisonGroup;
            ClassId = classId;
            PolicyId = policyId;
            EligibleSeeds = eligibleSeeds;
            PairedSeeds = pairedSeeds;
            DuplicateSeeds = duplicateSeeds;
            ExploreRuns = exploreRuns;
            ScopedRuns = scopedRuns;
            RejectedRuns = rejectedRuns;
        }
    }

    /// <summary>공식 권고 표본(클래스 4 × 정책 3 × 5,000 = 60,000)의 칸별 판정 결과.</summary>
    public sealed class OfficialSampleReport
    {
        public const int RequiredSeedsPerCell = 5_000;
        public const string FormulaSource = "RD-21 §20.2 4 · REVISION-DESIGN-01 §6.4.4";

        public IReadOnlyList<OfficialSampleCell> Cells { get; }
        public int TotalEligibleRuns => Cells.Sum(c => c.EligibleSeeds);
        public int TotalPairedRuns => Cells.Sum(c => c.PairedSeeds);
        /// <summary>표본을 공식 측정으로 쓸 수 없는 이유. 모자란 칸도 여기 적는다.</summary>
        public IReadOnlyList<string> BlockingReasons { get; }
        public bool IsSatisfied => Cells.Count > 0 && BlockingReasons.Count == 0 && Cells.All(c => c.IsSatisfied);

        internal OfficialSampleReport(IEnumerable<OfficialSampleCell> cells, IEnumerable<string> blockingReasons)
        {
            Cells = OfficialSimFreeze.List(cells);
            BlockingReasons = OfficialSimFreeze.List(blockingReasons);
        }
    }

    /// <summary>
    /// 60,000런 합계가 아니라 12칸 각각을 본다. 한 칸의 초과가 다른 칸의 부족을 메우지 못하고, 탐색 시드는 확정 근거에 들어가지 않는다 (PM-F03).
    /// </summary>
    public static class OfficialSampleEligibility
    {
        public static OfficialSampleReport Evaluate(IEnumerable<OfficialSampleFact> facts, string expectedFingerprint)
        {
            var all = (facts ?? Array.Empty<OfficialSampleFact>()).Where(f => f != null).ToArray();
            var blocking = new SortedSet<string>(StringComparer.Ordinal);
            var cells = new List<OfficialSampleCell>();
            var classes = OfficialStatisticsEngine.OfficialClassIds;
            var policies = OfficialStrategyPolicyIds.All.OrderBy(p => p, StringComparer.Ordinal).ToArray();
            var groups = all.Select(f => f.ComparisonGroup).Distinct(StringComparer.Ordinal).OrderBy(g => g, StringComparer.Ordinal).ToArray();
            if (groups.Length == 0) groups = new[] { "default" };

            foreach (var f in all)
            {
                foreach (string v in f.UsageLimitViolations) blocking.Add("USAGE_LIMIT:" + v);
                if (f.SourceKind != OfficialRunSourceKind.NaturalBotSimulation) blocking.Add("NON_NATURAL_BOT_SOURCE:" + f.SourceKind);
                if (f.IsTcr1Invalid) blocking.Add("TCR1_INVALID_RUN_PRESENT");
                if (!classes.Contains(f.ClassId)) blocking.Add("NON_OFFICIAL_CLASS:" + f.ClassId);
                if (!OfficialStrategyPolicies.IsOfficialStrategyPolicyId(f.PolicyId)) blocking.Add("NON_OFFICIAL_POLICY:" + f.PolicyId);
                if (IsHoldout(f) && !InHoldoutRange(f.Seed)) blocking.Add("HOLDOUT_SEED_OUT_OF_RANGE");
                if (!string.Equals(f.ContentFingerprint, expectedFingerprint, StringComparison.Ordinal)) blocking.Add("CONTENT_FINGERPRINT_MISMATCH");
            }
            // 탐색 결과를 확정 근거에 섞지 않는다 (§6.4.4). 한 번이라도 섞이면 표본 전체를 확정에 쓰지 않는다.
            if (all.Any(f => !IsHoldout(f)) && all.Any(IsHoldout)) blocking.Add("EXPLORE_AND_HOLDOUT_MIXED");
            if (all.Select(f => f.SettingsKey).Distinct(StringComparer.Ordinal).Count() > 1) blocking.Add("RUN_SETTINGS_MISMATCH");
            foreach (var g in all.GroupBy(f => f.PolicyId, StringComparer.Ordinal))
                if (g.Select(f => f.PolicyVersion).Distinct(StringComparer.Ordinal).Count() > 1) blocking.Add("POLICY_VERSION_MISMATCH:" + g.Key);

            // 공통 난수: 모든 비교군·모든 칸에 똑같이 있는 시드만 대응 표본이다.
            var eligible = new Dictionary<string, HashSet<long>>(StringComparer.Ordinal);
            var duplicates = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (string group in groups)
                foreach (string cls in classes)
                    foreach (string pol in policies)
                    {
                        var seeds = new HashSet<long>();
                        var dup = new HashSet<long>();
                        foreach (var f in all.Where(f => InCell(f, group, cls, pol) && IsEligible(f, expectedFingerprint)))
                            if (!seeds.Add(f.Seed)) dup.Add(f.Seed);
                        seeds.ExceptWith(dup); // 어느 쪽이 맞는지 알 수 없으므로 둘 다 쓰지 않는다
                        eligible[Key(group, cls, pol)] = seeds;
                        duplicates[Key(group, cls, pol)] = dup.Count;
                    }
            HashSet<long> common = null;
            foreach (var seeds in eligible.Values)
            {
                if (common == null) common = new HashSet<long>(seeds);
                else common.IntersectWith(seeds);
            }

            foreach (string group in groups)
                foreach (string cls in classes)
                    foreach (string pol in policies)
                    {
                        string key = Key(group, cls, pol);
                        var rows = all.Where(f => InCell(f, group, cls, pol)).ToArray();
                        var cell = new OfficialSampleCell(group, cls, pol, eligible[key].Count, common.Count, duplicates[key],
                            rows.Count(f => !IsHoldout(f)), rows.Count(f => f.IsScopedRun),
                            rows.Count(f => IsHoldout(f) && !f.IsScopedRun && !IsEligible(f, expectedFingerprint)));
                        cells.Add(cell);
                        if (cell.DuplicateSeeds > 0) blocking.Add($"DUPLICATE_SEEDS:{key}:{cell.DuplicateSeeds}");
                        if (cell.EligibleSeeds < cell.RequiredSeeds) blocking.Add($"CELL_SHORT:{key}:{cell.EligibleSeeds}/{cell.RequiredSeeds}");
                        else if (!cell.IsSatisfied) blocking.Add($"CELL_NOT_PAIRED:{key}:{cell.PairedSeeds}/{cell.RequiredSeeds}");
                    }
            return new OfficialSampleReport(cells, blocking);
        }

        private static bool IsHoldout(OfficialSampleFact f) =>
            f.SeedSetKind == OfficialSeedSetKind.Holdout || f.SeedSetKind == OfficialSeedSetKind.OfficialValidation;

        private static bool InHoldoutRange(long seed) =>
            seed >= OfficialSeedPlan.OfficialReferenceHoldoutSeedStart && seed <= OfficialSeedPlan.OfficialReferenceHoldoutSeedEnd;

        private static bool IsEligible(OfficialSampleFact f, string fingerprint) =>
            f.IsAcceptedFullRun && !f.IsScopedRun && !f.IsTcr1Invalid && f.UsageLimitViolations.Count == 0
            && f.SourceKind == OfficialRunSourceKind.NaturalBotSimulation && IsHoldout(f) && InHoldoutRange(f.Seed)
            && string.Equals(f.ContentFingerprint, fingerprint, StringComparison.Ordinal);

        private static bool InCell(OfficialSampleFact f, string group, string cls, string pol) =>
            string.Equals(f.ComparisonGroup, group, StringComparison.Ordinal) && string.Equals(f.ClassId, cls, StringComparison.Ordinal)
            && string.Equals(f.PolicyId, pol, StringComparison.Ordinal);

        private static string Key(string group, string cls, string pol) => $"{group}|{cls}|{pol}";
    }
}
