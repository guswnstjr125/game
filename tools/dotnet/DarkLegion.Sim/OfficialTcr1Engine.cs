using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>공식 TCR-1 4개 기여 범주 (REVISION-DESIGN-01 EXEC-03 §6.4.5).</summary>
    public enum Tcr1Category
    {
        Trap = 0,
        Magic = 1,
        Summon = 2,
        Other = 3
    }

    /// <summary>공식 TCR-1 런 전략 분류 (REVISION-DESIGN-01 EXEC-03 §6.4.5).</summary>
    public enum Tcr1StrategyClass
    {
        Unclassifiable = 0,
        PureTrap = 1,
        PureMagic = 2,
        TrapFocused = 3,
        MagicFocused = 4,
        SummonFocused = 5,
        Hybrid = 6
    }

    /// <summary>TCR-1 적 피해 귀속 1건 (정수 1 HP 단위).</summary>
    public sealed class Tcr1DamageRecord
    {
        public Tcr1Category Category { get; }
        public int EnemyHpLost { get; }
        public int EnemyShieldBroken { get; }
        public string SourceId { get; }
        public bool IsFifoStatusTick { get; }
        public string StatusKind { get; }

        public Tcr1DamageRecord(
            Tcr1Category category,
            int enemyHpLost,
            int enemyShieldBroken,
            string sourceId = null,
            bool isFifoStatusTick = false,
            string statusKind = null)
        {
            Category = category;
            EnemyHpLost = enemyHpLost;
            EnemyShieldBroken = enemyShieldBroken;
            SourceId = sourceId ?? string.Empty;
            IsFifoStatusTick = isFifoStatusTick;
            StatusKind = statusKind ?? string.Empty;
        }
    }

    /// <summary>
    /// TCR-1 실행된 적 공격 1건의 4단계 절단 우선(cut-first) 보호 귀속 입력 (REVISION-DESIGN-01 EXEC-03 §6.4.5 FIX-01~04).
    /// <list type="bullet">
    /// <item>v0: Weak·추가DEF·FixedRed 미적용 피해</item>
    /// <item>v1: 실제 Weak 적용 피해</item>
    /// <item>v2: 실제 Weak + 추가 DEF 적용 피해</item>
    /// <item>v3: 실제 Weak + 추가 DEF + FixedRed(RD17-B01 등) 적용 피해</item>
    /// <item>cap = PreShield + max(PreHp, 0), u_k = min(max(v_k, 0), cap)</item>
    /// <item>Weak = u0 - u1, DEF = u1 - u2, FixedRed = u2 - u3</item>
    /// <item>처형(BP.BOSS.B4 3·6·9단계): LostHp = PreHp, ShieldAbsorb = 0, PreShield == PostShield, Weak=DEF=FixedRed=0</item>
    /// </list>
    /// </summary>
    public sealed class Tcr1EnemyAttackRecord
    {
        public int V0 { get; }
        public int V1 { get; }
        public int V2 { get; }
        public int V3 { get; }
        public int PreHp { get; }
        public int PostHp { get; }
        public int PreShield { get; }
        public int PostShield { get; }
        public bool IsExecution { get; }
        public bool TargetIsAllyMonster { get; }
        public bool CancelledBeforeExecution { get; }
        public Tcr1Category WeakCategory { get; }
        public Tcr1Category DefCategory { get; }
        public Tcr1Category FixedRedCategory { get; }
        public Tcr1Category ShieldCategory { get; }
        public Tcr1Category BodyCategory { get; }

        public Tcr1EnemyAttackRecord(
            int v0,
            int v1,
            int v2,
            int v3,
            int preHp,
            int postHp,
            int preShield,
            int postShield,
            bool isExecution = false,
            bool targetIsAllyMonster = true,
            bool cancelledBeforeExecution = false,
            Tcr1Category weakCategory = Tcr1Category.Magic,
            Tcr1Category defCategory = Tcr1Category.Magic,
            Tcr1Category fixedRedCategory = Tcr1Category.Other,
            Tcr1Category shieldCategory = Tcr1Category.Magic,
            Tcr1Category bodyCategory = Tcr1Category.Summon)
        {
            V0 = v0;
            V1 = v1;
            V2 = v2;
            V3 = v3;
            PreHp = preHp;
            PostHp = postHp;
            PreShield = preShield;
            PostShield = postShield;
            IsExecution = isExecution;
            TargetIsAllyMonster = targetIsAllyMonster;
            CancelledBeforeExecution = cancelledBeforeExecution;
            WeakCategory = weakCategory;
            DefCategory = defCategory;
            FixedRedCategory = fixedRedCategory;
            ShieldCategory = shieldCategory;
            BodyCategory = bodyCategory;
        }
    }

    /// <summary>TCR-1 참고 전용 보조 수치 (총 기여도·순위·분류에서 제외, §6.4.5).</summary>
    public sealed class Tcr1ReferenceMetrics
    {
        public int CancelledAttacks { get; }
        public int VulnerableAmplification { get; }

        public Tcr1ReferenceMetrics(int cancelledAttacks = 0, int vulnerableAmplification = 0)
        {
            CancelledAttacks = cancelledAttacks;
            VulnerableAmplification = vulnerableAmplification;
        }
    }

    /// <summary>전투 1건의 TCR-1 계산 입력.</summary>
    public sealed class Tcr1BattleInput
    {
        public int BattleIndex { get; }
        public string EncounterId { get; }
        public int TotalEnemyLostHp { get; }
        public int TotalEnemyShieldBroken { get; }
        public IReadOnlyList<Tcr1DamageRecord> DamageRecords { get; }
        public IReadOnlyList<Tcr1EnemyAttackRecord> EnemyAttackRecords { get; }
        public Tcr1ReferenceMetrics ReferenceMetrics { get; }
        public bool HasEmergencyStop { get; }
        public bool HasMissingSource { get; }

        public Tcr1BattleInput(
            int battleIndex,
            string encounterId,
            int totalEnemyLostHp,
            int totalEnemyShieldBroken,
            IEnumerable<Tcr1DamageRecord> damageRecords,
            IEnumerable<Tcr1EnemyAttackRecord> enemyAttackRecords,
            Tcr1ReferenceMetrics referenceMetrics = null,
            bool hasEmergencyStop = false,
            bool hasMissingSource = false)
        {
            BattleIndex = battleIndex;
            EncounterId = encounterId ?? string.Empty;
            TotalEnemyLostHp = totalEnemyLostHp;
            TotalEnemyShieldBroken = totalEnemyShieldBroken;
            DamageRecords = OfficialSimFreeze.List(damageRecords);
            EnemyAttackRecords = OfficialSimFreeze.List(enemyAttackRecords);
            ReferenceMetrics = referenceMetrics ?? new Tcr1ReferenceMetrics();
            HasEmergencyStop = hasEmergencyStop;
            HasMissingSource = hasMissingSource;
        }
    }

    /// <summary>전투 1건의 TCR-1 계산 및 독립 검산 결과.</summary>
    public sealed class Tcr1BattleEvaluation
    {
        public int BattleIndex { get; }
        public string EncounterId { get; }
        public IReadOnlyDictionary<Tcr1Category, long> DamageByCategory { get; }
        public IReadOnlyDictionary<Tcr1Category, long> ProtectionByCategory { get; }
        public IReadOnlyDictionary<Tcr1Category, long> TotalByCategory { get; }
        public bool CheckEquation1Passed { get; }
        public bool CheckEquation2Passed { get; }
        public bool IndependentCrossCheckPassed { get; }
        public bool IsValid => CheckEquation1Passed && CheckEquation2Passed && IndependentCrossCheckPassed && Issues.Count == 0;
        public Tcr1ReferenceMetrics ReferenceMetrics { get; }
        public IReadOnlyList<string> Issues { get; }

        public Tcr1BattleEvaluation(
            int battleIndex,
            string encounterId,
            IReadOnlyDictionary<Tcr1Category, long> damageByCategory,
            IReadOnlyDictionary<Tcr1Category, long> protectionByCategory,
            IReadOnlyDictionary<Tcr1Category, long> totalByCategory,
            bool checkEquation1Passed,
            bool checkEquation2Passed,
            bool independentCrossCheckPassed,
            Tcr1ReferenceMetrics referenceMetrics,
            IEnumerable<string> issues)
        {
            BattleIndex = battleIndex;
            EncounterId = encounterId ?? string.Empty;
            DamageByCategory = damageByCategory;
            ProtectionByCategory = protectionByCategory;
            TotalByCategory = totalByCategory;
            CheckEquation1Passed = checkEquation1Passed;
            CheckEquation2Passed = checkEquation2Passed;
            IndependentCrossCheckPassed = independentCrossCheckPassed;
            ReferenceMetrics = referenceMetrics ?? new Tcr1ReferenceMetrics();
            Issues = OfficialSimFreeze.List(issues);
        }
    }

    /// <summary>런 1건의 TCR-1 집계 및 전략 분류 결과.</summary>
    public sealed class Tcr1RunEvaluation
    {
        public string FormulaId => "TCR-1";
        public string FormulaSource => "REVISION-DESIGN-01 EXEC-03 §6.4.5 (commit f68bd396)";
        public string Unit => "IntegerHpUnit (1 HP = 1)";
        public IReadOnlyDictionary<Tcr1Category, long> DamageByCategory { get; }
        public IReadOnlyDictionary<Tcr1Category, long> ProtectionByCategory { get; }
        public IReadOnlyDictionary<Tcr1Category, long> TotalByCategory { get; }
        public IReadOnlyDictionary<Tcr1Category, double?> ShareByCategory { get; }
        public long TotalContribution { get; }
        public Tcr1StrategyClass StrategyClass { get; }
        public bool IsValid { get; }
        public bool AllBattlesPassedCheck1 { get; }
        public bool AllBattlesPassedCheck2 { get; }
        public bool AllBattlesPassedIndependentCrossCheck { get; }
        public int CancelledAttacksReference { get; }
        public int VulnerableAmplificationReference { get; }
        public IReadOnlyList<Tcr1BattleEvaluation> Battles { get; }
        public IReadOnlyList<string> Issues { get; }

        public Tcr1RunEvaluation(
            IReadOnlyDictionary<Tcr1Category, long> damageByCategory,
            IReadOnlyDictionary<Tcr1Category, long> protectionByCategory,
            IReadOnlyDictionary<Tcr1Category, long> totalByCategory,
            IReadOnlyDictionary<Tcr1Category, double?> shareByCategory,
            long totalContribution,
            Tcr1StrategyClass strategyClass,
            bool isValid,
            bool allBattlesPassedCheck1,
            bool allBattlesPassedCheck2,
            bool allBattlesPassedIndependentCrossCheck,
            int cancelledAttacksReference,
            int vulnerableAmplificationReference,
            IEnumerable<Tcr1BattleEvaluation> battles,
            IEnumerable<string> issues)
        {
            DamageByCategory = damageByCategory;
            ProtectionByCategory = protectionByCategory;
            TotalByCategory = totalByCategory;
            ShareByCategory = shareByCategory;
            TotalContribution = totalContribution;
            StrategyClass = strategyClass;
            IsValid = isValid;
            AllBattlesPassedCheck1 = allBattlesPassedCheck1;
            AllBattlesPassedCheck2 = allBattlesPassedCheck2;
            AllBattlesPassedIndependentCrossCheck = allBattlesPassedIndependentCrossCheck;
            CancelledAttacksReference = cancelledAttacksReference;
            VulnerableAmplificationReference = vulnerableAmplificationReference;
            Battles = OfficialSimFreeze.List(battles);
            Issues = OfficialSimFreeze.List(issues);
        }
    }

    /// <summary>전체 런에 대한 TCR-1 전략 분포 및 검산 요약.</summary>
    public sealed class Tcr1AggregateSummary
    {
        public string FormulaId => "TCR-1";
        public int EvaluatedRuns { get; }
        public int ValidRuns { get; }
        public int InvalidatedRuns { get; }
        public int UnclassifiableRuns { get; }
        public IReadOnlyDictionary<Tcr1StrategyClass, int> StrategyCounts { get; }
        public IReadOnlyDictionary<Tcr1StrategyClass, int> StrategyWins { get; }
        public IReadOnlyDictionary<Tcr1Category, long> TotalContributionByCategory { get; }
        public bool AnyCheckMismatch => InvalidatedRuns > 0;

        public Tcr1AggregateSummary(
            int evaluatedRuns,
            int validRuns,
            int invalidatedRuns,
            int unclassifiableRuns,
            IReadOnlyDictionary<Tcr1StrategyClass, int> strategyCounts,
            IReadOnlyDictionary<Tcr1StrategyClass, int> strategyWins,
            IReadOnlyDictionary<Tcr1Category, long> totalContributionByCategory)
        {
            EvaluatedRuns = evaluatedRuns;
            ValidRuns = validRuns;
            InvalidatedRuns = invalidatedRuns;
            UnclassifiableRuns = unclassifiableRuns;
            StrategyCounts = strategyCounts;
            StrategyWins = strategyWins;
            TotalContributionByCategory = totalContributionByCategory;
        }
    }

    /// <summary>
    /// 공식 TCR-1 전략 기여도 계산기 및 독립 검산기 (REVISION-DESIGN-01 EXEC-03 §6.4.5, IMP-063 §13).
    /// 동일 계산 함수를 두 번 부르지 않고, 독립 경로(<see cref="VerifyBattleIndependently"/>)에서 원시 전투 입력을
    /// 별도 알고리즘으로 재집계·검산하여 검산식 ①·② 및 범주 합계 일치를 확인한다.
    /// </summary>
    public static class OfficialTcr1Engine
    {
        private static readonly Tcr1Category[] AllCategories =
        {
            Tcr1Category.Trap, Tcr1Category.Magic, Tcr1Category.Summon, Tcr1Category.Other
        };

        /// <summary>단일 전투 TCR-1 기본 계산 + 독립 검산 실행.</summary>
        public static Tcr1BattleEvaluation EvaluateBattle(Tcr1BattleInput input)
        {
            if (input == null) throw new ArgumentNullException(nameof(input));

            var issues = new List<string>();
            if (input.HasEmergencyStop)
                issues.Add("TCR1_EMERGENCY_STOP_RUN_INVALID");
            if (input.HasMissingSource)
                issues.Add("TCR1_MISSING_SOURCE_ATTRIBUTION");

            var damage = CreateZeroMap();
            var protection = CreateZeroMap();

            // 1. D(c): 적에게 가한 실제 HP 손실 + 파괴된 적 Shield
            long sumD = 0;
            foreach (var rec in input.DamageRecords)
            {
                if (rec == null)
                {
                    issues.Add("TCR1_NULL_DAMAGE_RECORD");
                    continue;
                }
                if (rec.EnemyHpLost < 0 || rec.EnemyShieldBroken < 0)
                {
                    issues.Add("TCR1_NEGATIVE_DAMAGE_VALUE:" + rec.SourceId);
                    continue;
                }
                long amount = (long)rec.EnemyHpLost + rec.EnemyShieldBroken;
                damage[rec.Category] += amount;
                sumD += amount;
            }

            long expectedTotalEnemyDamage = (long)input.TotalEnemyLostHp + input.TotalEnemyShieldBroken;
            bool check1 = input.TotalEnemyLostHp >= 0
                && input.TotalEnemyShieldBroken >= 0
                && sumD == expectedTotalEnemyDamage;
            if (!check1)
                issues.Add($"TCR1_CHECK1_MISMATCH(sumD={sumD},expected={expectedTotalEnemyDamage})");

            // 2. P(c): 실행된 적 공격 4단계 절단 우선 귀속 + 처형 특수 규칙
            bool check2 = true;
            for (int i = 0; i < input.EnemyAttackRecords.Count; i++)
            {
                var atk = input.EnemyAttackRecords[i];
                if (atk == null)
                {
                    check2 = false;
                    issues.Add($"TCR1_NULL_ATTACK_RECORD_AT_{i}");
                    continue;
                }
                if (atk.CancelledBeforeExecution)
                {
                    // 취소된 공격은 실행되지 않았으므로 P(c) 미가산 (참고 수치로만 기록)
                    continue;
                }

                int preHpClamped = atk.PreHp > 0 ? atk.PreHp : 0;
                int postHpClamped = atk.PostHp > 0 ? atk.PostHp : 0;
                int lostHp = preHpClamped - postHpClamped;
                int shieldAbsorb = atk.PreShield - atk.PostShield;

                if (atk.IsExecution)
                {
                    bool execOk = lostHp == atk.PreHp
                        && atk.PreHp >= 0
                        && shieldAbsorb == 0
                        && atk.PreShield == atk.PostShield;
                    if (!execOk)
                    {
                        check2 = false;
                        issues.Add($"TCR1_CHECK2_EXECUTION_VIOLATION_AT_{i}");
                    }
                    else if (atk.TargetIsAllyMonster && lostHp > 0)
                    {
                        protection[atk.BodyCategory] += lostHp;
                    }
                    continue;
                }

                int cap = atk.PreShield + preHpClamped;
                int u0 = ClampCutFirst(atk.V0, cap);
                int u1 = ClampCutFirst(atk.V1, cap);
                int u2 = ClampCutFirst(atk.V2, cap);
                int u3 = ClampCutFirst(atk.V3, cap);

                int weakShare = u0 - u1;
                int defShare = u1 - u2;
                int fixedRedShare = u2 - u3;

                bool sharesNonNegative = weakShare >= 0 && defShare >= 0 && fixedRedShare >= 0
                    && shieldAbsorb >= 0 && lostHp >= 0;
                bool eqU0 = u0 == (weakShare + defShare + fixedRedShare + shieldAbsorb + lostHp);
                bool eqU3 = u3 == (shieldAbsorb + lostHp);

                if (!sharesNonNegative || !eqU0 || !eqU3)
                {
                    check2 = false;
                    issues.Add($"TCR1_CHECK2_ATTACK_MISMATCH_AT_{i}(u0={u0},u3={u3},w={weakShare},d={defShare},f={fixedRedShare},sh={shieldAbsorb},hp={lostHp})");
                    continue;
                }

                protection[atk.WeakCategory] += weakShare;
                protection[atk.DefCategory] += defShare;
                protection[atk.FixedRedCategory] += fixedRedShare;
                protection[atk.ShieldCategory] += shieldAbsorb;
                if (atk.TargetIsAllyMonster)
                    protection[atk.BodyCategory] += lostHp;
            }

            var total = CreateZeroMap();
            foreach (var c in AllCategories)
                total[c] = damage[c] + protection[c];

            var primary = new Tcr1BattleEvaluation(
                input.BattleIndex,
                input.EncounterId,
                new ReadOnlyDictionary<Tcr1Category, long>(damage),
                new ReadOnlyDictionary<Tcr1Category, long>(protection),
                new ReadOnlyDictionary<Tcr1Category, long>(total),
                check1,
                check2,
                independentCrossCheckPassed: true,
                input.ReferenceMetrics,
                issues);

            // 3. 완전히 독립된 교차 검산 경로 수행 (동일 함수 2회 호출 금지)
            bool crossOk = VerifyBattleIndependently(input, primary, out var crossIssues);
            if (!crossOk)
            {
                issues.AddRange(crossIssues);
                return new Tcr1BattleEvaluation(
                    input.BattleIndex,
                    input.EncounterId,
                    primary.DamageByCategory,
                    primary.ProtectionByCategory,
                    primary.TotalByCategory,
                    check1,
                    check2,
                    independentCrossCheckPassed: false,
                    input.ReferenceMetrics,
                    issues);
            }

            return primary;
        }

        /// <summary>
        /// 독립 검산 경로: 원시 <see cref="Tcr1BattleInput"/>에서 별도 누적·항등식 검증으로
        /// <paramref name="evaluated"/>의 범주별 D(c), P(c), C(c) 및 검산식 ①·②를 독립 재확인한다.
        /// </summary>
        public static bool VerifyBattleIndependently(
            Tcr1BattleInput raw,
            Tcr1BattleEvaluation evaluated,
            out IReadOnlyList<string> issues)
        {
            var err = new List<string>();
            if (raw == null || evaluated == null)
            {
                err.Add("TCR1_CROSSCHECK_NULL_INPUT");
                issues = OfficialSimFreeze.List(err);
                return false;
            }

            if (raw.HasEmergencyStop || raw.HasMissingSource)
            {
                if (evaluated.IsValid)
                    err.Add("TCR1_CROSSCHECK_INVALID_FLAG_IGNORED");
            }

            // 독립 경로 1: 원시 DamageRecords를 배열 인덱스로 직접 합산해 검산식 ①과 범주별 D(c) 대조
            long[] indD = new long[4];
            long totalHpFromRecords = 0;
            long totalShFromRecords = 0;
            for (int i = 0; i < raw.DamageRecords.Count; i++)
            {
                var r = raw.DamageRecords[i];
                if (r == null || r.EnemyHpLost < 0 || r.EnemyShieldBroken < 0)
                {
                    err.Add($"TCR1_CROSSCHECK_BAD_DAMAGE_RECORD_{i}");
                    continue;
                }
                indD[(int)r.Category] += (long)r.EnemyHpLost + r.EnemyShieldBroken;
                totalHpFromRecords += r.EnemyHpLost;
                totalShFromRecords += r.EnemyShieldBroken;
            }
            long expectedEnemyTotal = (long)raw.TotalEnemyLostHp + raw.TotalEnemyShieldBroken;
            long actualRecordsTotal = totalHpFromRecords + totalShFromRecords;
            bool indCheck1 = raw.TotalEnemyLostHp >= 0 && raw.TotalEnemyShieldBroken >= 0 && actualRecordsTotal == expectedEnemyTotal;
            if (indCheck1 != evaluated.CheckEquation1Passed)
                err.Add("TCR1_CROSSCHECK_CHECK1_DISAGREEMENT");

            // 독립 경로 2: 각 실행된 적 공격에 대해 독립적으로 u0..u3, 보호 합계, 불변식 검증
            long[] indP = new long[4];
            bool indCheck2 = true;
            foreach (var a in raw.EnemyAttackRecords)
            {
                if (a == null)
                {
                    indCheck2 = false;
                    continue;
                }
                if (a.CancelledBeforeExecution) continue;

                long preHp = Math.Max(0, a.PreHp);
                long postHp = Math.Max(0, a.PostHp);
                long dHp = preHp - postHp;
                long dSh = (long)a.PreShield - a.PostShield;

                if (a.IsExecution)
                {
                    if (a.PreHp < 0 || dHp != a.PreHp || dSh != 0 || a.PreShield != a.PostShield)
                    {
                        indCheck2 = false;
                        continue;
                    }
                    if (a.TargetIsAllyMonster)
                        indP[(int)a.BodyCategory] += dHp;
                    continue;
                }

                long cap = (long)a.PreShield + preHp;
                long c0 = Math.Min(Math.Max(0L, a.V0), cap);
                long c1 = Math.Min(Math.Max(0L, a.V1), cap);
                long c2 = Math.Min(Math.Max(0L, a.V2), cap);
                long c3 = Math.Min(Math.Max(0L, a.V3), cap);

                // 단조 비증가성(c0 >= c1 >= c2 >= c3) 및 정합 항등식 독립 검증
                if (c0 < c1 || c1 < c2 || c2 < c3 || dSh < 0 || dHp < 0 || c3 != dSh + dHp)
                {
                    indCheck2 = false;
                    continue;
                }
                long reduced = c0 - c3;
                if (reduced + dSh + dHp != c0)
                {
                    indCheck2 = false;
                    continue;
                }

                indP[(int)a.WeakCategory] += (c0 - c1);
                indP[(int)a.DefCategory] += (c1 - c2);
                indP[(int)a.FixedRedCategory] += (c2 - c3);
                indP[(int)a.ShieldCategory] += dSh;
                if (a.TargetIsAllyMonster)
                    indP[(int)a.BodyCategory] += dHp;
            }

            if (indCheck2 != evaluated.CheckEquation2Passed)
                err.Add("TCR1_CROSSCHECK_CHECK2_DISAGREEMENT");

            // 범주별 수치 일치 비교
            for (int c = 0; c < 4; c++)
            {
                var cat = (Tcr1Category)c;
                long evalD = evaluated.DamageByCategory.TryGetValue(cat, out long dv) ? dv : -1;
                long evalP = evaluated.ProtectionByCategory.TryGetValue(cat, out long pv) ? pv : -1;
                long evalT = evaluated.TotalByCategory.TryGetValue(cat, out long tv) ? tv : -1;
                if (indCheck1 && evalD != indD[c])
                    err.Add($"TCR1_CROSSCHECK_DAMAGE_DIFF_{cat}(eval={evalD},ind={indD[c]})");
                if (indCheck2 && evalP != indP[c])
                    err.Add($"TCR1_CROSSCHECK_PROTECTION_DIFF_{cat}(eval={evalP},ind={indP[c]})");
                if (evalT != evalD + evalP)
                    err.Add($"TCR1_CROSSCHECK_TOTAL_SUM_DIFF_{cat}");
            }

            issues = OfficialSimFreeze.List(err);
            return err.Count == 0;
        }

        /// <summary>런 전체 전투들에 대한 TCR-1 합산·검산·전략 분류 (REVISION-DESIGN-01 EXEC-03 §6.4.5).</summary>
        public static Tcr1RunEvaluation EvaluateRun(IEnumerable<Tcr1BattleInput> battleInputs)
        {
            var inputs = (battleInputs ?? Array.Empty<Tcr1BattleInput>()).ToArray();
            var battleEvals = new List<Tcr1BattleEvaluation>(inputs.Length);
            var issues = new List<string>();
            var runD = CreateZeroMap();
            var runP = CreateZeroMap();
            var runT = CreateZeroMap();
            bool allCheck1 = true;
            bool allCheck2 = true;
            bool allCross = true;
            int cancelledRef = 0;
            int vulnRef = 0;

            foreach (var bi in inputs)
            {
                var ev = EvaluateBattle(bi);
                battleEvals.Add(ev);
                if (!ev.CheckEquation1Passed) allCheck1 = false;
                if (!ev.CheckEquation2Passed) allCheck2 = false;
                if (!ev.IndependentCrossCheckPassed) allCross = false;
                if (!ev.IsValid)
                    issues.AddRange(ev.Issues.Select(x => $"Battle[{ev.BattleIndex}:{ev.EncounterId}]:{x}"));

                foreach (var c in AllCategories)
                {
                    runD[c] += ev.DamageByCategory[c];
                    runP[c] += ev.ProtectionByCategory[c];
                    runT[c] += ev.TotalByCategory[c];
                }
                cancelledRef += ev.ReferenceMetrics.CancelledAttacks;
                vulnRef += ev.ReferenceMetrics.VulnerableAmplification;
            }

            long grandTotal = runT.Values.Sum();
            var shares = new Dictionary<Tcr1Category, double?>();
            foreach (var c in AllCategories)
                shares[c] = grandTotal > 0 ? (double)runT[c] / grandTotal : (double?)null;

            bool isValid = allCheck1 && allCheck2 && allCross && issues.Count == 0;
            Tcr1StrategyClass strategyClass = ClassifyRunStrategy(runT, grandTotal);

            return new Tcr1RunEvaluation(
                new ReadOnlyDictionary<Tcr1Category, long>(runD),
                new ReadOnlyDictionary<Tcr1Category, long>(runP),
                new ReadOnlyDictionary<Tcr1Category, long>(runT),
                new ReadOnlyDictionary<Tcr1Category, double?>(shares),
                grandTotal,
                strategyClass,
                isValid,
                allCheck1,
                allCheck2,
                allCross,
                cancelledRef,
                vulnRef,
                battleEvals,
                issues);
        }

        /// <summary>
        /// 공식 전략 분류 우선순위 (§6.4.5):
        /// ① PureTrap (Trap >= 70% && Magic <= 15% && Summon <= 15%)
        /// ② PureMagic (Magic >= 70% && Trap <= 15% && Summon <= 15%)
        /// ③ TrapFocused / MagicFocused / SummonFocused (단일 엄격 최댓값이 Trap/Magic/Summon)
        /// ④ Hybrid (동률 또는 Other가 최댓값)
        /// 총 기여 합계 0이면 Unclassifiable.
        /// </summary>
        public static Tcr1StrategyClass ClassifyRunStrategy(IReadOnlyDictionary<Tcr1Category, long> totals, long grandTotal)
        {
            if (totals == null || grandTotal <= 0)
                return Tcr1StrategyClass.Unclassifiable;

            long trap = totals.TryGetValue(Tcr1Category.Trap, out long t) ? t : 0;
            long magic = totals.TryGetValue(Tcr1Category.Magic, out long m) ? m : 0;
            long summon = totals.TryGetValue(Tcr1Category.Summon, out long s) ? s : 0;
            long other = totals.TryGetValue(Tcr1Category.Other, out long o) ? o : 0;

            // 정수 교차 곱으로 부동소수점 경계 오차 방지: trap/total >= 0.70 <=> trap*100 >= total*70
            if (trap * 100 >= grandTotal * 70 && magic * 100 <= grandTotal * 15 && summon * 100 <= grandTotal * 15)
                return Tcr1StrategyClass.PureTrap;
            if (magic * 100 >= grandTotal * 70 && trap * 100 <= grandTotal * 15 && summon * 100 <= grandTotal * 15)
                return Tcr1StrategyClass.PureMagic;

            long maxVal = Math.Max(Math.Max(trap, magic), Math.Max(summon, other));
            int tieCount = 0;
            if (trap == maxVal) tieCount++;
            if (magic == maxVal) tieCount++;
            if (summon == maxVal) tieCount++;
            if (other == maxVal) tieCount++;

            if (tieCount > 1 || other == maxVal)
                return Tcr1StrategyClass.Hybrid;
            if (trap == maxVal)
                return Tcr1StrategyClass.TrapFocused;
            if (magic == maxVal)
                return Tcr1StrategyClass.MagicFocused;
            return Tcr1StrategyClass.SummonFocused;
        }

        /// <summary>
        /// 실제 <see cref="OfficialSimResult"/>의 권위 이벤트 로그에서 적 피해 귀속 기반 TCR-1 기본 분류를 추출한다.
        /// 이벤트 로그에 적 공격 v0~v3 반사실 분해가 없는 전투는 보호(P) 분해를 억지로 지어내지 않고
        /// <paramref name="hasFullAttackCounterfactuals"/>=false로 명시해 호출자가 정확히 구분하게 한다.
        /// </summary>
        public static Tcr1RunEvaluation ExtractEventLogAttribution(
            OfficialSimResult result,
            OfficialProductCatalog catalog,
            out bool hasFullAttackCounterfactuals)
        {
            hasFullAttackCounterfactuals = false;
            if (result == null) throw new ArgumentNullException(nameof(result));
            var trapIds = new HashSet<string>(
                catalog != null
                    ? catalog.OfficialCardIds.Where(id => catalog.Cards.Get(id)?.Trap != null)
                    : Array.Empty<string>(),
                StringComparer.Ordinal);

            var battleInputs = new List<Tcr1BattleInput>();
            for (int bIdx = 0; bIdx < result.Battles.Count; bIdx++)
            {
                var battle = result.Battles[bIdx];
                if (battle == null || battle.EventLog == null) continue;

                // 전투 내 카드 인스턴스 -> 공식 카드 ID 맵 구성
                var cardIdByInstance = new Dictionary<int, string>();
                foreach (var cmd in result.CommandExecutions)
                {
                    if (cmd.BattleIndex == bIdx && cmd.Command != null && cmd.Command.CardInstanceId > 0 && !string.IsNullOrEmpty(cmd.Command.CardId))
                        cardIdByInstance[cmd.Command.CardInstanceId] = cmd.Command.CardId;
                }

                var dmgRecords = new List<Tcr1DamageRecord>();
                int totalEnemyHpLost = 0;
                bool hasEmergency = false;

                foreach (var ev in battle.EventLog.Events)
                {
                    if (ev.Kind == BattleEventKind.EmergencyStopped)
                        hasEmergency = true;
                    if (ev.Kind != BattleEventKind.DamageApplied || !ev.DeltaValue.HasValue)
                        continue;

                    int delta = Math.Abs(ev.DeltaValue.Value);
                    if (delta <= 0) continue;

                    // 적이 피해를 입은 사건만 D(c)로 집계 (플레이어/아군 피격 제외: EnemyAction/Enemy 직격 구분)
                    if (ev.Source == BattleEventSource.EnemyAction)
                        continue;
                    // DetailCode 또는 Source로 범주 매핑
                    Tcr1Category cat = MapEventSourceToCategory(ev, cardIdByInstance, trapIds);
                    dmgRecords.Add(new Tcr1DamageRecord(cat, delta, 0, ev.DetailCode ?? ev.Source.ToString(), ev.Source == BattleEventSource.StatusTick));
                    totalEnemyHpLost += delta;
                }

                battleInputs.Add(new Tcr1BattleInput(
                    battleIndex: bIdx,
                    encounterId: battle.EncounterId,
                    totalEnemyLostHp: totalEnemyHpLost,
                    totalEnemyShieldBroken: 0,
                    damageRecords: dmgRecords,
                    enemyAttackRecords: Array.Empty<Tcr1EnemyAttackRecord>(),
                    referenceMetrics: new Tcr1ReferenceMetrics(),
                    hasEmergencyStop: hasEmergency,
                    hasMissingSource: false));
            }

            return EvaluateRun(battleInputs);
        }

        private static Tcr1Category MapEventSourceToCategory(
            OfficialBattleEventEntry ev,
            Dictionary<int, string> cardIdByInstance,
            HashSet<string> trapIds)
        {
            if (ev.Source == BattleEventSource.Trap)
                return Tcr1Category.Trap;
            if (ev.CardInstanceId.HasValue && cardIdByInstance.TryGetValue(ev.CardInstanceId.Value, out string cid) && trapIds.Contains(cid))
                return Tcr1Category.Trap;
            switch (ev.Source)
            {
                case BattleEventSource.DirectAttack:
                case BattleEventSource.Counter:
                case BattleEventSource.Reflect:
                case BattleEventSource.Summon:
                case BattleEventSource.Sacrifice:
                case BattleEventSource.Fusion:
                case BattleEventSource.Evolution:
                    return Tcr1Category.Summon;
                case BattleEventSource.Skill:
                case BattleEventSource.Area:
                case BattleEventSource.StatusTick:
                    return Tcr1Category.Magic;
                default:
                    return Tcr1Category.Other;
            }
        }

        private static int ClampCutFirst(int v, int cap)
        {
            if (v <= 0) return 0;
            return v > cap ? cap : v;
        }

        private static Dictionary<Tcr1Category, long> CreateZeroMap() =>
            new Dictionary<Tcr1Category, long>
            {
                [Tcr1Category.Trap] = 0L,
                [Tcr1Category.Magic] = 0L,
                [Tcr1Category.Summon] = 0L,
                [Tcr1Category.Other] = 0L
            };
    }
}
