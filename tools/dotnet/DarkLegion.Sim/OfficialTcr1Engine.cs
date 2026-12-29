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

    /// <summary>공식 TCR-1 런 전략 분류 (REVISION-DESIGN-01 EXEC-03 §6.4.2, §6.4.5, §6.4.6).</summary>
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

    /// <summary>전투 단위 순수/이행 구간 구분 (REVISION-DESIGN-01 EXEC-03 §6.4.2, §6.4.6).</summary>
    public enum Tcr1BattleSegmentKind
    {
        Standard = 0,
        PureTrap = 1,
        PureMagic = 2,
        TransitionToPureTrap = 3,
        TransitionToPureMagic = 4
    }

    /// <summary>
    /// 순수 전략 및 이행 구간 판정을 위한 전투별 덱·소환 컨텍스트 (§6.4.2, §6.4.6).
    /// 기여 비율만으로 순수 전략을 판정하지 않고 실제 시작 덱·소환·기여 근거를 함께 요구한다.
    /// </summary>
    public sealed class Tcr1BattleStrategyContext
    {
        public int BattleIndex { get; }
        public int Floor { get; }
        public int StartDeckMonsterCount { get; }
        public int StartDeckTrapCount { get; }
        public int StartDeckDirectDamageSkillCount { get; }
        public int AlliesOrTokensSummonedCount { get; }
        public bool PursuingPureTrap { get; }
        public bool PursuingPureMagic { get; }

        public Tcr1BattleStrategyContext(
            int battleIndex,
            int floor,
            int startDeckMonsterCount,
            int startDeckTrapCount,
            int startDeckDirectDamageSkillCount,
            int alliesOrTokensSummonedCount,
            bool pursuingPureTrap = false,
            bool pursuingPureMagic = false)
        {
            BattleIndex = battleIndex;
            Floor = floor;
            StartDeckMonsterCount = startDeckMonsterCount;
            StartDeckTrapCount = startDeckTrapCount;
            StartDeckDirectDamageSkillCount = startDeckDirectDamageSkillCount;
            AlliesOrTokensSummonedCount = alliesOrTokensSummonedCount;
            PursuingPureTrap = pursuingPureTrap;
            PursuingPureMagic = pursuingPureMagic;
        }
    }

    /// <summary>
    /// 런 전체 순수 전략 및 이행 구간 판정 컨텍스트 (§6.4.2, §6.4.6).
    /// 허용 보조 Skill(순수 함정): G04, G06, G07, G08, G14, G18, G19, G22, G23, COM_SS02.
    /// </summary>
    public sealed class Tcr1RunStrategyContext
    {
        public static readonly IReadOnlyCollection<string> OfficialPureTrapAllowedSupportSkillIds =
            new ReadOnlyCollection<string>(new[]
            {
                "RD15_C_G04", "RD15_C_G06", "RD15_C_G07", "RD15_C_G08", "RD15_C_G14",
                "RD15_C_G18", "RD15_C_G19", "RD15_C_G22", "RD15_C_G23", "RD15_C_COM_SS02"
            });

        public int NewlyAcquiredMonsterCount { get; }
        public int NewlyAcquiredDirectDamageSkillCount { get; }
        public bool HasDisallowedSkillForPureTrap { get; }
        public int EndDeckMonsterCount { get; }
        public int EndDeckTotalCount { get; }
        public IReadOnlyList<Tcr1BattleStrategyContext> BattleContexts { get; }

        public double? EndDeckMonsterRatio => EndDeckTotalCount > 0 ? (double)EndDeckMonsterCount / EndDeckTotalCount : (double?)null;

        public Tcr1RunStrategyContext(
            int newlyAcquiredMonsterCount,
            int newlyAcquiredDirectDamageSkillCount,
            bool hasDisallowedSkillForPureTrap,
            int endDeckMonsterCount,
            int endDeckTotalCount,
            IEnumerable<Tcr1BattleStrategyContext> battleContexts)
        {
            NewlyAcquiredMonsterCount = newlyAcquiredMonsterCount;
            NewlyAcquiredDirectDamageSkillCount = newlyAcquiredDirectDamageSkillCount;
            HasDisallowedSkillForPureTrap = hasDisallowedSkillForPureTrap;
            EndDeckMonsterCount = endDeckMonsterCount;
            EndDeckTotalCount = endDeckTotalCount;
            BattleContexts = OfficialSimFreeze.List(battleContexts);
        }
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

    /// <summary>TCR-1 회복 보호 기여 1건 (§6.4.5: 실제로 오른 HP, 상한 초과분 0).</summary>
    public sealed class Tcr1HealRecord
    {
        public Tcr1Category Category { get; }
        public int ActualHeal { get; }
        public string SourceId { get; }

        public Tcr1HealRecord(Tcr1Category category, int actualHeal, string sourceId = null)
        {
            Category = category;
            ActualHeal = actualHeal;
            SourceId = sourceId ?? string.Empty;
        }
    }

    /// <summary>
    /// TCR-1 실행된 적 공격 1건의 4단계 절단 우선(cut-first) 보호 귀속 입력 (REVISION-DESIGN-01 EXEC-03 §6.4.5 FIX-01~04).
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
        public int CancelledExpectedDamage { get; }
        public int VulnerableAmplification { get; }

        public Tcr1ReferenceMetrics(int cancelledAttacks = 0, int vulnerableAmplification = 0, int cancelledExpectedDamage = 0)
        {
            CancelledAttacks = cancelledAttacks;
            VulnerableAmplification = vulnerableAmplification;
            CancelledExpectedDamage = cancelledExpectedDamage;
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
        public IReadOnlyList<Tcr1HealRecord> HealRecords { get; }
        public Tcr1ReferenceMetrics ReferenceMetrics { get; }
        public bool HasEmergencyStop { get; }
        public bool HasMissingSource { get; }
        /// <summary>
        /// 실제 Core 관측 기반의 완전한 적 공격 반사실(v0..v3) 및 HP/Shield 대조 가능 여부 (PM-F01).
        /// false이면 불완전한 귀속으로 간주되어 반드시 무효 처리된다.
        /// </summary>
        public bool HasCompleteCounterfactuals { get; }
        public Tcr1BattleStrategyContext StrategyContext { get; }

        public Tcr1BattleInput(
            int battleIndex,
            string encounterId,
            int totalEnemyLostHp,
            int totalEnemyShieldBroken,
            IEnumerable<Tcr1DamageRecord> damageRecords,
            IEnumerable<Tcr1EnemyAttackRecord> enemyAttackRecords,
            Tcr1ReferenceMetrics referenceMetrics = null,
            bool hasEmergencyStop = false,
            bool hasMissingSource = false,
            bool hasCompleteCounterfactuals = true,
            IEnumerable<Tcr1HealRecord> healRecords = null,
            Tcr1BattleStrategyContext strategyContext = null)
        {
            BattleIndex = battleIndex;
            EncounterId = encounterId ?? string.Empty;
            TotalEnemyLostHp = totalEnemyLostHp;
            TotalEnemyShieldBroken = totalEnemyShieldBroken;
            DamageRecords = OfficialSimFreeze.List(damageRecords);
            EnemyAttackRecords = OfficialSimFreeze.List(enemyAttackRecords);
            HealRecords = OfficialSimFreeze.List(healRecords);
            ReferenceMetrics = referenceMetrics ?? new Tcr1ReferenceMetrics();
            HasEmergencyStop = hasEmergencyStop;
            HasMissingSource = hasMissingSource;
            HasCompleteCounterfactuals = hasCompleteCounterfactuals;
            StrategyContext = strategyContext;
        }
    }

    /// <summary>전투 1건의 TCR-1 계산·독립 검산 및 구간 분류 결과.</summary>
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
        public bool HasCompleteCounterfactuals { get; }
        public Tcr1BattleSegmentKind SegmentKind { get; }
        public bool IsValid => HasCompleteCounterfactuals && CheckEquation1Passed && CheckEquation2Passed && IndependentCrossCheckPassed && Issues.Count == 0;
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
            IEnumerable<string> issues,
            bool hasCompleteCounterfactuals = true,
            Tcr1BattleSegmentKind segmentKind = Tcr1BattleSegmentKind.Standard)
        {
            BattleIndex = battleIndex;
            EncounterId = encounterId ?? string.Empty;
            DamageByCategory = damageByCategory;
            ProtectionByCategory = protectionByCategory;
            TotalByCategory = totalByCategory;
            CheckEquation1Passed = checkEquation1Passed;
            CheckEquation2Passed = checkEquation2Passed;
            IndependentCrossCheckPassed = independentCrossCheckPassed;
            HasCompleteCounterfactuals = hasCompleteCounterfactuals;
            SegmentKind = segmentKind;
            ReferenceMetrics = referenceMetrics ?? new Tcr1ReferenceMetrics();
            Issues = OfficialSimFreeze.List(issues);
        }
    }

    /// <summary>런 1건의 TCR-1 집계 및 공식 전략·이행 구간 분류 결과.</summary>
    public sealed class Tcr1RunEvaluation
    {
        public string FormulaId => "TCR-1";
        public string FormulaSource => "REVISION-DESIGN-01 EXEC-03 §6.4.2, §6.4.5, §6.4.6 (commit f68bd396)";
        public string Unit => "IntegerHpUnit (1 HP = 1)";
        public IReadOnlyDictionary<Tcr1Category, long> DamageByCategory { get; }
        public IReadOnlyDictionary<Tcr1Category, long> ProtectionByCategory { get; }
        public IReadOnlyDictionary<Tcr1Category, long> TotalByCategory { get; }
        public IReadOnlyDictionary<Tcr1Category, double?> ShareByCategory { get; }
        public long TotalContribution { get; }
        public Tcr1StrategyClass StrategyClass { get; }
        public bool IsValid { get; }
        public bool AllBattlesHaveCompleteCounterfactuals { get; }
        public bool AllBattlesPassedCheck1 { get; }
        public bool AllBattlesPassedCheck2 { get; }
        public bool AllBattlesPassedIndependentCrossCheck { get; }
        public int TransitionBattleCount { get; }
        public int PureTrapBattleCount { get; }
        public int PureMagicBattleCount { get; }
        public int? FirstPureFloor { get; }
        public double? PureSegmentRatio { get; }
        public double? EndDeckMonsterRatio { get; }
        public int CancelledAttacksReference { get; }
        public int CancelledExpectedDamageReference { get; }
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
            bool allBattlesHaveCompleteCounterfactuals,
            bool allBattlesPassedCheck1,
            bool allBattlesPassedCheck2,
            bool allBattlesPassedIndependentCrossCheck,
            int transitionBattleCount,
            int pureTrapBattleCount,
            int pureMagicBattleCount,
            int? firstPureFloor,
            double? pureSegmentRatio,
            double? endDeckMonsterRatio,
            int cancelledAttacksReference,
            int cancelledExpectedDamageReference,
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
            AllBattlesHaveCompleteCounterfactuals = allBattlesHaveCompleteCounterfactuals;
            AllBattlesPassedCheck1 = allBattlesPassedCheck1;
            AllBattlesPassedCheck2 = allBattlesPassedCheck2;
            AllBattlesPassedIndependentCrossCheck = allBattlesPassedIndependentCrossCheck;
            TransitionBattleCount = transitionBattleCount;
            PureTrapBattleCount = pureTrapBattleCount;
            PureMagicBattleCount = pureMagicBattleCount;
            FirstPureFloor = firstPureFloor;
            PureSegmentRatio = pureSegmentRatio;
            EndDeckMonsterRatio = endDeckMonsterRatio;
            CancelledAttacksReference = cancelledAttacksReference;
            CancelledExpectedDamageReference = cancelledExpectedDamageReference;
            VulnerableAmplificationReference = vulnerableAmplificationReference;
            Battles = OfficialSimFreeze.List(battles);
            Issues = OfficialSimFreeze.List(issues);
        }
    }

    /// <summary>전체 런에 대한 TCR-1 전략 분포·이행 구간 및 검산 요약.</summary>
    public sealed class Tcr1AggregateSummary
    {
        public string FormulaId => "TCR-1";
        public int EvaluatedRuns { get; }
        public int ValidRuns { get; }
        public int InvalidatedRuns { get; }
        public int UnclassifiableRuns { get; }
        public int TotalTransitionBattles { get; }
        public int TotalPureTrapBattles { get; }
        public int TotalPureMagicBattles { get; }
        public int TotalCancelledAttacksReference { get; }
        public int TotalCancelledExpectedDamageReference { get; }
        public int TotalVulnerableAmplificationReference { get; }
        public IReadOnlyDictionary<Tcr1StrategyClass, int> StrategyCounts { get; }
        public IReadOnlyDictionary<Tcr1StrategyClass, int> StrategyWins { get; }
        public IReadOnlyDictionary<Tcr1Category, long> TotalContributionByCategory { get; }
        public bool AnyCheckMismatch => InvalidatedRuns > 0;

        public Tcr1AggregateSummary(
            int evaluatedRuns,
            int validRuns,
            int invalidatedRuns,
            int unclassifiableRuns,
            int totalTransitionBattles,
            int totalPureTrapBattles,
            int totalPureMagicBattles,
            int totalCancelledAttacksReference,
            int totalCancelledExpectedDamageReference,
            int totalVulnerableAmplificationReference,
            IReadOnlyDictionary<Tcr1StrategyClass, int> strategyCounts,
            IReadOnlyDictionary<Tcr1StrategyClass, int> strategyWins,
            IReadOnlyDictionary<Tcr1Category, long> totalContributionByCategory)
        {
            EvaluatedRuns = evaluatedRuns;
            ValidRuns = validRuns;
            InvalidatedRuns = invalidatedRuns;
            UnclassifiableRuns = unclassifiableRuns;
            TotalTransitionBattles = totalTransitionBattles;
            TotalPureTrapBattles = totalPureTrapBattles;
            TotalPureMagicBattles = totalPureMagicBattles;
            TotalCancelledAttacksReference = totalCancelledAttacksReference;
            TotalCancelledExpectedDamageReference = totalCancelledExpectedDamageReference;
            TotalVulnerableAmplificationReference = totalVulnerableAmplificationReference;
            StrategyCounts = strategyCounts;
            StrategyWins = strategyWins;
            TotalContributionByCategory = totalContributionByCategory;
        }
    }

    /// <summary>
    /// 공식 TCR-1 전략 기여도 계산기·독립 검산기 및 공식 순수/중심/혼합/이행 구간 분류기 (PM-F01, PM-F02).
    /// REVISION-DESIGN-01 EXEC-03 §6.4.2, §6.4.5, §6.4.6 원문을 정확히 적용한다.
    /// 비공식 70%/15% 순수 판정 기준은 완전히 제거되었다.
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
            if (!input.HasCompleteCounterfactuals)
                issues.Add("TCR1_INCOMPLETE_COUNTERFACTUALS_RUN_INVALID");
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
                if (string.IsNullOrWhiteSpace(rec.SourceId))
                {
                    issues.Add("TCR1_EMPTY_DAMAGE_SOURCE_ID");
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

            // 2. P(c): 실행된 적 공격 4단계 절단 우선 귀속 + 처형 특수 규칙 + 실제 회복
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
                    continue;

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

            foreach (var h in input.HealRecords)
            {
                if (h == null || h.ActualHeal < 0)
                {
                    issues.Add("TCR1_INVALID_HEAL_RECORD");
                    continue;
                }
                if (h.ActualHeal > 0)
                    protection[h.Category] += h.ActualHeal;
            }

            var total = CreateZeroMap();
            foreach (var c in AllCategories)
                total[c] = damage[c] + protection[c];

            var segmentKind = ClassifyBattleSegment(input.StrategyContext, damage, protection);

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
                issues,
                hasCompleteCounterfactuals: input.HasCompleteCounterfactuals,
                segmentKind: segmentKind);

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
                    issues,
                    hasCompleteCounterfactuals: input.HasCompleteCounterfactuals,
                    segmentKind: segmentKind);
            }

            return primary;
        }

        /// <summary>독립 검산 경로: 원시 입력에서 별도 누적·항등식 검증으로 범주별 D/P/C 및 검산식 ①·②를 독립 재확인한다.</summary>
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

            if ((raw.HasEmergencyStop || raw.HasMissingSource || !raw.HasCompleteCounterfactuals) && evaluated.IsValid)
                err.Add("TCR1_CROSSCHECK_INVALID_CONDITION_IGNORED");

            long[] indD = new long[4];
            long totalHpFromRecords = 0;
            long totalShFromRecords = 0;
            for (int i = 0; i < raw.DamageRecords.Count; i++)
            {
                var r = raw.DamageRecords[i];
                if (r == null || r.EnemyHpLost < 0 || r.EnemyShieldBroken < 0 || string.IsNullOrWhiteSpace(r.SourceId))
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

                if (c0 < c1 || c1 < c2 || c2 < c3 || dSh < 0 || dHp < 0 || c3 != dSh + dHp)
                {
                    indCheck2 = false;
                    continue;
                }
                if ((c0 - c3) + dSh + dHp != c0)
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

            foreach (var h in raw.HealRecords)
            {
                if (h == null || h.ActualHeal < 0)
                {
                    err.Add("TCR1_CROSSCHECK_BAD_HEAL_RECORD");
                    continue;
                }
                if (h.ActualHeal > 0)
                    indP[(int)h.Category] += h.ActualHeal;
            }

            if (indCheck2 != evaluated.CheckEquation2Passed)
                err.Add("TCR1_CROSSCHECK_CHECK2_DISAGREEMENT");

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

        /// <summary>
        /// 전투 단위 순수/이행 구간 판정 (REVISION-DESIGN-01 EXEC-03 §6.4.2, §6.4.6).
        /// 순수 마법: 전투 시작 덱 몬스터 0 &amp; 함정 0 &amp; 전장 소환(토큰 포함) 0 &amp; 소환 기여 0 &amp; 함정 기여 0.
        /// 순수 함정: 전투 시작 덱 몬스터 0 &amp; 직접 피해 스킬 0 &amp; 전장 소환 0 &amp; 소환 기여 0 &amp; 마법 직접 피해 0.
        /// </summary>
        public static Tcr1BattleSegmentKind ClassifyBattleSegment(
            Tcr1BattleStrategyContext ctx,
            IReadOnlyDictionary<Tcr1Category, long> damage,
            IReadOnlyDictionary<Tcr1Category, long> protection)
        {
            if (ctx == null) return Tcr1BattleSegmentKind.Standard;

            long trapD = damage[Tcr1Category.Trap];
            long trapP = protection[Tcr1Category.Trap];
            long magicD = damage[Tcr1Category.Magic];
            long summonTotal = damage[Tcr1Category.Summon] + protection[Tcr1Category.Summon];

            bool pureTrapCond = ctx.StartDeckMonsterCount == 0
                && ctx.StartDeckDirectDamageSkillCount == 0
                && ctx.AlliesOrTokensSummonedCount == 0
                && summonTotal == 0
                && magicD == 0
                && (trapD + trapP) > 0;
            if (pureTrapCond)
                return Tcr1BattleSegmentKind.PureTrap;

            bool pureMagicCond = ctx.StartDeckMonsterCount == 0
                && ctx.StartDeckTrapCount == 0
                && ctx.AlliesOrTokensSummonedCount == 0
                && summonTotal == 0
                && (trapD + trapP) == 0;
            if (pureMagicCond)
                return Tcr1BattleSegmentKind.PureMagic;

            if (ctx.PursuingPureTrap && (ctx.StartDeckMonsterCount > 0 || ctx.StartDeckDirectDamageSkillCount > 0))
                return Tcr1BattleSegmentKind.TransitionToPureTrap;

            if (ctx.PursuingPureMagic && (ctx.StartDeckMonsterCount > 0 || ctx.StartDeckTrapCount > 0))
                return Tcr1BattleSegmentKind.TransitionToPureMagic;

            return Tcr1BattleSegmentKind.Standard;
        }

        /// <summary>런 전체 전투들에 대한 TCR-1 합산·검산·공식 전략 분류 (§6.4.2, §6.4.5, §6.4.6).</summary>
        public static Tcr1RunEvaluation EvaluateRun(
            IEnumerable<Tcr1BattleInput> battleInputs,
            Tcr1RunStrategyContext runStrategyContext = null)
        {
            var inputs = (battleInputs ?? Array.Empty<Tcr1BattleInput>()).ToArray();
            var battleEvals = new List<Tcr1BattleEvaluation>(inputs.Length);
            var issues = new List<string>();
            var runD = CreateZeroMap();
            var runP = CreateZeroMap();
            var runT = CreateZeroMap();
            bool allComplete = true;
            bool allCheck1 = true;
            bool allCheck2 = true;
            bool allCross = true;
            int cancelledRef = 0;
            int cancelledDmgRef = 0;
            int vulnRef = 0;
            int transitionCount = 0;
            int pureTrapCount = 0;
            int pureMagicCount = 0;
            int? firstPureFloor = null;

            for (int i = 0; i < inputs.Length; i++)
            {
                var bi = inputs[i];
                var ev = EvaluateBattle(bi);
                battleEvals.Add(ev);
                if (!ev.HasCompleteCounterfactuals) allComplete = false;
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
                cancelledDmgRef += ev.ReferenceMetrics.CancelledExpectedDamage;
                vulnRef += ev.ReferenceMetrics.VulnerableAmplification;

                if (ev.SegmentKind == Tcr1BattleSegmentKind.PureTrap)
                {
                    pureTrapCount++;
                    int fl = bi.StrategyContext != null ? bi.StrategyContext.Floor : 0;
                    if (fl > 0 && (!firstPureFloor.HasValue || fl < firstPureFloor.Value)) firstPureFloor = fl;
                }
                else if (ev.SegmentKind == Tcr1BattleSegmentKind.PureMagic)
                {
                    pureMagicCount++;
                    int fl = bi.StrategyContext != null ? bi.StrategyContext.Floor : 0;
                    if (fl > 0 && (!firstPureFloor.HasValue || fl < firstPureFloor.Value)) firstPureFloor = fl;
                }
                else if (ev.SegmentKind == Tcr1BattleSegmentKind.TransitionToPureTrap
                    || ev.SegmentKind == Tcr1BattleSegmentKind.TransitionToPureMagic)
                {
                    transitionCount++;
                }
            }

            long grandTotal = runT.Values.Sum();
            var shares = new Dictionary<Tcr1Category, double?>();
            foreach (var c in AllCategories)
                shares[c] = grandTotal > 0 ? (double)runT[c] / grandTotal : (double?)null;

            bool isValid = allComplete && allCheck1 && allCheck2 && allCross && issues.Count == 0;
            Tcr1StrategyClass strategyClass = ClassifyRunStrategy(runT, grandTotal, battleEvals, runStrategyContext);
            double? pureRatio = battleEvals.Count > 0 ? (double)(pureTrapCount + pureMagicCount) / battleEvals.Count : (double?)null;

            return new Tcr1RunEvaluation(
                new ReadOnlyDictionary<Tcr1Category, long>(runD),
                new ReadOnlyDictionary<Tcr1Category, long>(runP),
                new ReadOnlyDictionary<Tcr1Category, long>(runT),
                new ReadOnlyDictionary<Tcr1Category, double?>(shares),
                grandTotal,
                strategyClass,
                isValid,
                allComplete,
                allCheck1,
                allCheck2,
                allCross,
                transitionCount,
                pureTrapCount,
                pureMagicCount,
                firstPureFloor,
                pureRatio,
                runStrategyContext?.EndDeckMonsterRatio,
                cancelledRef,
                cancelledDmgRef,
                vulnRef,
                battleEvals,
                issues);
        }

        /// <summary>
        /// 공식 전략 분류 우선순위 (REVISION-DESIGN-01 EXEC-03 §6.4.2, §6.4.5, §6.4.6):
        /// ① PureTrap: 모든 전투가 순수 함정 구간 충족 &amp; 신규 획득 몬스터 0 &amp; 신규 직접피해 스킬 0 &amp; 비허용 보조 스킬 없음.
        /// ② PureMagic: 모든 전투가 순수 마법 구간 충족 (전투 시작 덱 몬스터 0·함정 0·전장 소환 0·소환 기여 0·함정 기여 0).
        /// ③ 엄격 최댓값(정수 비교): TrapFocused / MagicFocused / SummonFocused.
        /// ④ Hybrid: 최댓값 동률 또는 Other가 최대.
        /// 합계 0이면 Unclassifiable.
        /// 비공식 70%/15% 기준은 절대 사용하지 않는다.
        /// </summary>
        public static Tcr1StrategyClass ClassifyRunStrategy(
            IReadOnlyDictionary<Tcr1Category, long> totals,
            long grandTotal,
            IReadOnlyList<Tcr1BattleEvaluation> battles = null,
            Tcr1RunStrategyContext runContext = null)
        {
            if (totals == null || grandTotal <= 0)
                return Tcr1StrategyClass.Unclassifiable;

            // ① 순수 함정: 실제 전투별 순수 함정 조건 + 런 획득 조건 모두 충족 시에만 인정
            if (battles != null && battles.Count > 0 && runContext != null)
            {
                bool allBattlesPureTrap = battles.All(b => b.SegmentKind == Tcr1BattleSegmentKind.PureTrap);
                bool runAcquisitionPureTrap = runContext.NewlyAcquiredMonsterCount == 0
                    && runContext.NewlyAcquiredDirectDamageSkillCount == 0
                    && !runContext.HasDisallowedSkillForPureTrap;
                if (allBattlesPureTrap && runAcquisitionPureTrap)
                    return Tcr1StrategyClass.PureTrap;

                // ② 순수 마법: 런의 모든 전투가 §6.4.6 순수 마법 조건(시작 덱 몬스터 0·함정 0·소환 0·소환/함정 기여 0) 충족 시에만 인정
                bool allBattlesPureMagic = battles.All(b => b.SegmentKind == Tcr1BattleSegmentKind.PureMagic);
                if (allBattlesPureMagic)
                    return Tcr1StrategyClass.PureMagic;
            }

            long trap = totals.TryGetValue(Tcr1Category.Trap, out long t) ? t : 0;
            long magic = totals.TryGetValue(Tcr1Category.Magic, out long m) ? m : 0;
            long summon = totals.TryGetValue(Tcr1Category.Summon, out long s) ? s : 0;
            long other = totals.TryGetValue(Tcr1Category.Other, out long o) ? o : 0;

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
        /// 관측자(반사실 v0..v3) 없이 이벤트 로그만으로 추출하려는 경로는 불완전(<c>HasCompleteCounterfactuals=false</c>)으로
        /// 명시 표시하여 공식 통계 정상 분모에 혼입되지 않도록 차단한다 (PM-F01).
        /// 실제 공식 통계에는 <see cref="OfficialBattleMeasurementCollector"/>가 수집한 완전한 <see cref="Tcr1BattleInput"/>을 사용한다.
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
                    if (ev.Source == BattleEventSource.EnemyAction)
                        continue;

                    Tcr1Category cat = MapEventSourceToCategory(ev, cardIdByInstance, trapIds);
                    dmgRecords.Add(new Tcr1DamageRecord(cat, delta, 0, ev.DetailCode ?? ev.Source.ToString(), ev.Source == BattleEventSource.StatusTick));
                    totalEnemyHpLost += delta;
                }

                // 반사실 v0..v3 및 적 Shield 변화가 없는 이벤트 로그 단독 경로는 HasCompleteCounterfactuals=false로 표시해 무효화한다 (PM-F01).
                battleInputs.Add(new Tcr1BattleInput(
                    battleIndex: bIdx,
                    encounterId: battle.EncounterId,
                    totalEnemyLostHp: totalEnemyHpLost,
                    totalEnemyShieldBroken: 0,
                    damageRecords: dmgRecords,
                    enemyAttackRecords: Array.Empty<Tcr1EnemyAttackRecord>(),
                    referenceMetrics: new Tcr1ReferenceMetrics(),
                    hasEmergencyStop: hasEmergency,
                    hasMissingSource: false,
                    hasCompleteCounterfactuals: false));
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
