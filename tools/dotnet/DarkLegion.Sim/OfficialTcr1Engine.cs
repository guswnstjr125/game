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
        public int Turn { get; }
        /// <summary>전투 안의 관측 순번 (여러 함정이 한 사건에 반응해도 실제 처리 순서를 남긴다).</summary>
        public int Sequence { get; }

        public Tcr1DamageRecord(
            Tcr1Category category,
            int enemyHpLost,
            int enemyShieldBroken,
            string sourceId = null,
            bool isFifoStatusTick = false,
            string statusKind = null,
            int turn = 0,
            int sequence = 0)
        {
            Turn = turn;
            Sequence = sequence;
            Category = category;
            EnemyHpLost = enemyHpLost;
            EnemyShieldBroken = enemyShieldBroken;
            SourceId = sourceId ?? string.Empty;
            IsFifoStatusTick = isFifoStatusTick;
            StatusKind = statusKind ?? string.Empty;
        }
    }

    /// <summary>한 보호 단계(Weak·추가 DEF·고정 감소·Shield)를 원천별로 나눈 몫 1건 (EXEC-03 PM-F01).</summary>
    public sealed class Tcr1Allocation
    {
        public Tcr1Category Category { get; }
        public int Amount { get; }
        public string SourceId { get; }

        public Tcr1Allocation(Tcr1Category category, int amount, string sourceId)
        {
            Category = category;
            Amount = amount;
            SourceId = sourceId ?? string.Empty;
        }
    }

    /// <summary>
    /// 피해 측정값이 아니라 유닛의 HP·Shield 저장소에서 직접 센 전이 합계 (EXEC-03 PM-F01 독립 검산 기준).
    /// </summary>
    public sealed class Tcr1StateTransitionTotals
    {
        public int EnemyHpLost { get; }
        public int EnemyShieldAbsorbed { get; }
        public int AllyMonsterHpLost { get; }
        public int PlayerHpLost { get; }
        public int FriendlyShieldAbsorbed { get; }
        public int FriendlyHealed { get; }

        public Tcr1StateTransitionTotals(int enemyHpLost, int enemyShieldAbsorbed, int allyMonsterHpLost, int playerHpLost, int friendlyShieldAbsorbed, int friendlyHealed)
        {
            EnemyHpLost = enemyHpLost;
            EnemyShieldAbsorbed = enemyShieldAbsorbed;
            AllyMonsterHpLost = allyMonsterHpLost;
            PlayerHpLost = playerHpLost;
            FriendlyShieldAbsorbed = friendlyShieldAbsorbed;
            FriendlyHealed = friendlyHealed;
        }
    }

    /// <summary>이 관측이 어느 런의 어느 전투 기록인지 (EXEC-03 PM-F01). 다른 런의 전투 기록을 걸러 낸다.</summary>
    public sealed class Tcr1BattleIdentity
    {
        public string ClassId { get; }
        public long RunSeed { get; }
        public int BattleIndex { get; }
        public string EncounterId { get; }
        public int EventCount { get; }
        public long BattleRngConsumed { get; }
        public string FinalStateHash { get; }

        public Tcr1BattleIdentity(string classId, long runSeed, int battleIndex, string encounterId, int eventCount, long battleRngConsumed, string finalStateHash)
        {
            ClassId = classId ?? string.Empty;
            RunSeed = runSeed;
            BattleIndex = battleIndex;
            EncounterId = encounterId ?? string.Empty;
            EventCount = eventCount;
            BattleRngConsumed = battleRngConsumed;
            FinalStateHash = finalStateHash ?? string.Empty;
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
        /// <summary>단계별 원천 몫. null이면 단계의 단일 범주를 쓴다. 있으면 합이 그 단계의 몫과 같아야 한다 (검산 ②).</summary>
        public IReadOnlyList<Tcr1Allocation> WeakAllocations { get; }
        public IReadOnlyList<Tcr1Allocation> DefAllocations { get; }
        public IReadOnlyList<Tcr1Allocation> FixedRedAllocations { get; }
        public IReadOnlyList<Tcr1Allocation> ShieldAllocations { get; }
        /// <summary>몸으로 받은 피해를 소환 몫으로 세는지 (적의 공격과 상태만).</summary>
        public bool CountsBodyDamage { get; }
        public string SourceEnemyId { get; }
        public int Turn { get; }
        public int Sequence { get; }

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
            Tcr1Category bodyCategory = Tcr1Category.Summon,
            IEnumerable<Tcr1Allocation> weakAllocations = null,
            IEnumerable<Tcr1Allocation> defAllocations = null,
            IEnumerable<Tcr1Allocation> fixedRedAllocations = null,
            IEnumerable<Tcr1Allocation> shieldAllocations = null,
            bool countsBodyDamage = true,
            string sourceEnemyId = null,
            int turn = 0,
            int sequence = 0)
        {
            WeakAllocations = weakAllocations == null ? null : OfficialSimFreeze.List(weakAllocations);
            DefAllocations = defAllocations == null ? null : OfficialSimFreeze.List(defAllocations);
            FixedRedAllocations = fixedRedAllocations == null ? null : OfficialSimFreeze.List(fixedRedAllocations);
            ShieldAllocations = shieldAllocations == null ? null : OfficialSimFreeze.List(shieldAllocations);
            CountsBodyDamage = countsBodyDamage;
            SourceEnemyId = sourceEnemyId ?? string.Empty;
            Turn = turn;
            Sequence = sequence;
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
        /// <summary>상태 저장소에서 센 독립 합계. 공식 관측 경로는 반드시 채운다.</summary>
        public Tcr1StateTransitionTotals StateTransitions { get; }
        public Tcr1BattleIdentity Identity { get; }
        public bool IsBossBattle { get; }
        public bool? BattleWon { get; }
        /// <summary>관측자가 찾은 불완전 사유 (원천 불명, 짝 없는 HP 변화, 식 재현 실패 등). 하나라도 있으면 무효다.</summary>
        public IReadOnlyList<string> ObservationIssues { get; }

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
            Tcr1BattleStrategyContext strategyContext = null,
            Tcr1StateTransitionTotals stateTransitions = null,
            Tcr1BattleIdentity identity = null,
            bool isBossBattle = false,
            bool? battleWon = null,
            IEnumerable<string> observationIssues = null)
        {
            StateTransitions = stateTransitions;
            Identity = identity;
            IsBossBattle = isBossBattle;
            BattleWon = battleWon;
            ObservationIssues = OfficialSimFreeze.List(observationIssues);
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
        public bool IsBossBattle { get; }
        public bool? BattleWon { get; }
        public int Floor { get; }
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
            Tcr1BattleSegmentKind segmentKind = Tcr1BattleSegmentKind.Standard,
            bool isBossBattle = false,
            bool? battleWon = null,
            int floor = 0)
        {
            IsBossBattle = isBossBattle;
            BattleWon = battleWon;
            Floor = floor;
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

    /// <summary>한 런의 같은 구간(순수·이행·일반)에 속한 전투들의 실제 결과 (EXEC-03 PM-F02).</summary>
    public sealed class Tcr1SegmentSummary
    {
        public Tcr1BattleSegmentKind Kind { get; }
        public int BattleCount { get; }
        public int BattlesWon { get; }
        public int BossBattleCount { get; }
        public int BossBattlesWon { get; }
        public IReadOnlyDictionary<Tcr1Category, long> ContributionByCategory { get; }

        public Tcr1SegmentSummary(Tcr1BattleSegmentKind kind, IReadOnlyList<Tcr1BattleEvaluation> battles)
        {
            Kind = kind;
            BattleCount = battles.Count;
            BattlesWon = battles.Count(b => b.BattleWon == true);
            BossBattleCount = battles.Count(b => b.IsBossBattle);
            BossBattlesWon = battles.Count(b => b.IsBossBattle && b.BattleWon == true);
            var map = new Dictionary<Tcr1Category, long>();
            foreach (Tcr1Category c in Enum.GetValues(typeof(Tcr1Category))) map[c] = battles.Sum(b => b.TotalByCategory[c]);
            ContributionByCategory = new ReadOnlyDictionary<Tcr1Category, long>(map);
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
        /// <summary>보스전만 더한 범주별 기여 (§6.4.5 "보스전 값은 따로 한 번 더 적는다"). 런 합계에 이미 들어 있으므로 더하지 않는다.</summary>
        public IReadOnlyDictionary<Tcr1Category, long> BossContributionByCategory { get; }
        public int BossBattleCount { get; }
        /// <summary>순수 전략이 만들어진 전투 순번(0부터). 그 뒤 모든 전투가 같은 순수 구간이어야 한다. 만들어지지 않았으면 null.</summary>
        public int? StrategyFormationBattleIndex { get; }
        public int? StrategyFormationFloor { get; }
        /// <summary>이행 구간(순수 성립 이전 전투)만의 범주별 기여 (EXEC-04 PM-F02-R).</summary>
        public IReadOnlyDictionary<Tcr1Category, long> TransitionContributionByCategory { get; }
        /// <summary>순수 성립 이후 구간만의 범주별 기여 (이행 구간 제외, EXEC-04 PM-F02-R).</summary>
        public IReadOnlyDictionary<Tcr1Category, long> PostFormationPureContributionByCategory { get; }
        /// <summary>순수 성립 이후 구간의 보스전만의 범주별 기여 (EXEC-04 PM-F02-R).</summary>
        public IReadOnlyDictionary<Tcr1Category, long> PostFormationPureBossContributionByCategory { get; }
        public int PostFormationPureBattleCount { get; }
        public IReadOnlyList<Tcr1SegmentSummary> Segments { get; }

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
            IEnumerable<string> issues,
            int? strategyFormationBattleIndex = null)
        {
            var list = (battles ?? Array.Empty<Tcr1BattleEvaluation>()).ToArray();
            battles = list;
            var boss = new Tcr1SegmentSummary(Tcr1BattleSegmentKind.Standard, list.Where(b => b.IsBossBattle).ToArray());
            BossContributionByCategory = boss.ContributionByCategory;
            BossBattleCount = boss.BattleCount;
            StrategyFormationBattleIndex = strategyFormationBattleIndex;
            StrategyFormationFloor = strategyFormationBattleIndex.HasValue ? list[strategyFormationBattleIndex.Value].Floor : (int?)null;
            var postPureBattles = strategyFormationBattleIndex.HasValue
                ? list.Skip(strategyFormationBattleIndex.Value).ToArray()
                : Array.Empty<Tcr1BattleEvaluation>();
            var transitionBattles = strategyFormationBattleIndex.HasValue
                ? list.Take(strategyFormationBattleIndex.Value).ToArray()
                : list.Where(b => b.SegmentKind == Tcr1BattleSegmentKind.TransitionToPureTrap || b.SegmentKind == Tcr1BattleSegmentKind.TransitionToPureMagic).ToArray();
            TransitionContributionByCategory = new Tcr1SegmentSummary(Tcr1BattleSegmentKind.TransitionToPureTrap, transitionBattles).ContributionByCategory;
            PostFormationPureContributionByCategory = new Tcr1SegmentSummary(Tcr1BattleSegmentKind.PureTrap, postPureBattles).ContributionByCategory;
            PostFormationPureBossContributionByCategory = new Tcr1SegmentSummary(Tcr1BattleSegmentKind.PureTrap, postPureBattles.Where(b => b.IsBossBattle).ToArray()).ContributionByCategory;
            PostFormationPureBattleCount = postPureBattles.Length;
            Segments = OfficialSimFreeze.List(list.GroupBy(b => b.SegmentKind).OrderBy(g => (int)g.Key)
                .Select(g => new Tcr1SegmentSummary(g.Key, g.ToArray())));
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
        /// <summary>계산은 됐지만 공식 통계 입력이 아니어서 집계에서 뺀 런.</summary>
        public int ExcludedRuns { get; }
        public int UnclassifiableRuns => Strategies.Single(s => s.Strategy == Tcr1StrategyClass.Unclassifiable).TotalRuns;
        public int TotalTransitionBattles { get; }
        public int TotalPureTrapBattles { get; }
        public int TotalPureMagicBattles { get; }
        public int TotalCancelledAttacksReference { get; }
        public int TotalCancelledExpectedDamageReference { get; }
        public int TotalVulnerableAmplificationReference { get; }
        /// <summary>전략별 표본. 한 런은 한 전략에만 들어간다 (EXEC-03 PM-F02).</summary>
        public IReadOnlyList<Tcr1StrategyReport> Strategies { get; }
        /// <summary>포기하지 않은 적격 전체 런만 센 전략별 수.</summary>
        public IReadOnlyDictionary<Tcr1StrategyClass, int> StrategyCounts { get; }
        public IReadOnlyDictionary<Tcr1StrategyClass, int> StrategyWins { get; }
        public IReadOnlyDictionary<Tcr1Category, long> TotalContributionByCategory { get; }
        /// <summary>보스전만 더한 값. <see cref="TotalContributionByCategory"/>에 이미 들어 있다.</summary>
        public IReadOnlyDictionary<Tcr1Category, long> BossContributionByCategory { get; }
        public bool AnyCheckMismatch => InvalidatedRuns > 0;

        public Tcr1AggregateSummary(int evaluatedRuns, int validRuns, int invalidatedRuns, int excludedRuns,
            IEnumerable<Tcr1StrategyReport> strategies, IReadOnlyList<Tcr1RunEvaluation> runs)
        {
            EvaluatedRuns = evaluatedRuns;
            ValidRuns = validRuns;
            InvalidatedRuns = invalidatedRuns;
            ExcludedRuns = excludedRuns;
            Strategies = OfficialSimFreeze.List(strategies);
            StrategyCounts = new ReadOnlyDictionary<Tcr1StrategyClass, int>(Strategies.ToDictionary(s => s.Strategy, s => s.EligibleFullRuns));
            StrategyWins = new ReadOnlyDictionary<Tcr1StrategyClass, int>(Strategies.ToDictionary(s => s.Strategy, s => s.Wins));
            TotalTransitionBattles = runs.Sum(r => r.TransitionBattleCount);
            TotalPureTrapBattles = runs.Sum(r => r.PureTrapBattleCount);
            TotalPureMagicBattles = runs.Sum(r => r.PureMagicBattleCount);
            TotalCancelledAttacksReference = runs.Sum(r => r.CancelledAttacksReference);
            TotalCancelledExpectedDamageReference = runs.Sum(r => r.CancelledExpectedDamageReference);
            TotalVulnerableAmplificationReference = runs.Sum(r => r.VulnerableAmplificationReference);
            TotalContributionByCategory = SumOf(runs, r => r.TotalByCategory);
            BossContributionByCategory = SumOf(runs, r => r.BossContributionByCategory);
        }

        internal static IReadOnlyDictionary<Tcr1Category, long> SumOf(IReadOnlyList<Tcr1RunEvaluation> runs, Func<Tcr1RunEvaluation, IReadOnlyDictionary<Tcr1Category, long>> of)
        {
            var map = new Dictionary<Tcr1Category, long>();
            foreach (Tcr1Category c in Enum.GetValues(typeof(Tcr1Category))) map[c] = runs.Sum(r => of(r)[c]);
            return new ReadOnlyDictionary<Tcr1Category, long>(map);
        }
    }

    /// <summary>전략 하나의 표본과 결과 (EXEC-03 PM-F02). 포기한 런과 범위 제한 런은 승률·형성·구간 어디에도 섞지 않는다.</summary>
    public sealed class Tcr1StrategyReport
    {
        public Tcr1StrategyClass Strategy { get; }
        public int EligibleFullRuns { get; }
        public int Wins { get; }
        public int Forfeits { get; }
        public int ScopedOrStandaloneRuns { get; }
        public int TotalRuns => EligibleFullRuns + Forfeits + ScopedOrStandaloneRuns;
        /// <summary>순수 전략이 실제로 만들어진 적격 런과 만들어지지 않은 적격 런.</summary>
        public int FormedRuns { get; }
        public int UnformedRuns => EligibleFullRuns - FormedRuns;
        /// <summary>순수 구간이 시작된 전투 순번(1부터)의 평균과 가장 이른 층.</summary>
        public double? MeanFormationBattle { get; }
        public int? EarliestFormationFloor { get; }
        public IReadOnlyList<Tcr1SegmentSummary> Segments { get; }
        public int BossBattles { get; }
        /// <summary>런 전체 범주별 기여(이행+순수 포함). 하위 호환 별칭으로 <see cref="FullRunContributionByCategory"/>와 같다.</summary>
        public IReadOnlyDictionary<Tcr1Category, long> ContributionByCategory { get; }
        /// <summary>런 전체 범주별 기여(이행 구간 포함, EXEC-04 PM-F02-R).</summary>
        public IReadOnlyDictionary<Tcr1Category, long> FullRunContributionByCategory => ContributionByCategory;
        /// <summary>이행 구간(순수 성립 이전 전투)만의 범주별 기여 (EXEC-04 PM-F02-R).</summary>
        public IReadOnlyDictionary<Tcr1Category, long> TransitionContributionByCategory { get; }
        /// <summary>순수 성립 이후 구간만의 범주별 기여 (이행 구간 제외, EXEC-04 PM-F02-R).</summary>
        public IReadOnlyDictionary<Tcr1Category, long> PostFormationPureContributionByCategory { get; }
        /// <summary>순수 성립 이후 구간의 보스전 범주별 기여 (EXEC-04 PM-F02-R).</summary>
        public IReadOnlyDictionary<Tcr1Category, long> PostFormationPureBossContributionByCategory { get; }
        public int TransitionBattleCount { get; }
        public int PostFormationPureBattleCount { get; }
        public IReadOnlyDictionary<Tcr1Category, long> BossContributionByCategory { get; }

        public Tcr1StrategyReport(Tcr1StrategyClass strategy, int eligibleFullRuns, int wins, int forfeits, int scopedOrStandaloneRuns, IReadOnlyList<Tcr1RunEvaluation> eligibleRuns)
        {
            Strategy = strategy;
            EligibleFullRuns = eligibleFullRuns;
            Wins = wins;
            Forfeits = forfeits;
            ScopedOrStandaloneRuns = scopedOrStandaloneRuns;
            var formed = eligibleRuns.Where(r => r.StrategyFormationBattleIndex.HasValue).ToArray();
            FormedRuns = formed.Length;
            MeanFormationBattle = formed.Length > 0 ? formed.Average(r => r.StrategyFormationBattleIndex.Value + 1) : (double?)null;
            EarliestFormationFloor = formed.Length > 0 ? formed.Min(r => r.StrategyFormationFloor) : null;
            Segments = OfficialSimFreeze.List(eligibleRuns.SelectMany(r => r.Battles).GroupBy(b => b.SegmentKind).OrderBy(g => (int)g.Key)
                .Select(g => new Tcr1SegmentSummary(g.Key, g.ToArray())));
            BossBattles = eligibleRuns.Sum(r => r.BossBattleCount);
            ContributionByCategory = Tcr1AggregateSummary.SumOf(eligibleRuns, r => r.TotalByCategory);
            TransitionContributionByCategory = Tcr1AggregateSummary.SumOf(eligibleRuns, r => r.TransitionContributionByCategory);
            PostFormationPureContributionByCategory = Tcr1AggregateSummary.SumOf(eligibleRuns, r => r.PostFormationPureContributionByCategory);
            PostFormationPureBossContributionByCategory = Tcr1AggregateSummary.SumOf(eligibleRuns, r => r.PostFormationPureBossContributionByCategory);
            TransitionBattleCount = eligibleRuns.Sum(r => r.StrategyFormationBattleIndex.HasValue ? r.StrategyFormationBattleIndex.Value : r.TransitionBattleCount);
            PostFormationPureBattleCount = eligibleRuns.Sum(r => r.PostFormationPureBattleCount);
            BossContributionByCategory = Tcr1AggregateSummary.SumOf(eligibleRuns, r => r.BossContributionByCategory);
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
            foreach (string oi in input.ObservationIssues)
                issues.Add("TCR1_OBSERVATION_INCOMPLETE:" + oi);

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

                bool allocated = AddShare(protection, atk.WeakAllocations, atk.WeakCategory, weakShare)
                    & AddShare(protection, atk.DefAllocations, atk.DefCategory, defShare)
                    & AddShare(protection, atk.FixedRedAllocations, atk.FixedRedCategory, fixedRedShare)
                    & AddShare(protection, atk.ShieldAllocations, atk.ShieldCategory, shieldAbsorb);
                if (!allocated)
                {
                    check2 = false;
                    issues.Add($"TCR1_CHECK2_ALLOCATION_MISMATCH_AT_{i}(w={weakShare},d={defShare},f={fixedRedShare},sh={shieldAbsorb})");
                }
                if (atk.TargetIsAllyMonster && atk.CountsBodyDamage)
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

            VerifyStateTransitions(input, issues);
            var segmentKind = ClassifyBattleSegment(input.StrategyContext, damage, protection);
            int battleFloor = input.StrategyContext != null ? input.StrategyContext.Floor : 0;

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
                segmentKind: segmentKind,
                isBossBattle: input.IsBossBattle,
                battleWon: input.BattleWon,
                floor: battleFloor);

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
                    segmentKind: segmentKind,
                    isBossBattle: input.IsBossBattle,
                    battleWon: input.BattleWon,
                    floor: battleFloor);
            }

            return primary;
        }

        private static bool AddShare(Dictionary<Tcr1Category, long> map, IReadOnlyList<Tcr1Allocation> allocations, Tcr1Category single, int share)
        {
            if (allocations == null)
            {
                map[single] += share;
                return true;
            }
            long sum = 0;
            bool ok = true;
            foreach (var a in allocations)
            {
                if (a == null || a.Amount < 0 || string.IsNullOrWhiteSpace(a.SourceId)) { ok = false; continue; }
                map[a.Category] += a.Amount;
                sum += a.Amount;
            }
            return ok && sum == share;
        }

        /// <summary>
        /// 귀속 기록을 HP·Shield 저장소의 실제 전이 합계와 맞춰 본다 (EXEC-03 PM-F01). 두 값은 서로 다른 관측 경로에서 온다.
        /// </summary>
        private static void VerifyStateTransitions(Tcr1BattleInput input, List<string> issues)
        {
            var st = input.StateTransitions;
            if (st == null) return;
            void Same(string name, long attributed, long actual)
            {
                if (attributed != actual) issues.Add($"TCR1_STATE_TRANSITION_MISMATCH_{name}(attributed={attributed},actual={actual})");
            }
            var hits = input.EnemyAttackRecords.Where(a => a != null && !a.CancelledBeforeExecution).ToArray();
            long Lost(Tcr1EnemyAttackRecord a) => Math.Max(0, a.PreHp) - Math.Max(0, a.PostHp);
            Same("ENEMY_HP", input.DamageRecords.Where(r => r != null).Sum(r => (long)r.EnemyHpLost), st.EnemyHpLost);
            Same("ENEMY_SHIELD", input.DamageRecords.Where(r => r != null).Sum(r => (long)r.EnemyShieldBroken), st.EnemyShieldAbsorbed);
            Same("ALLY_HP", hits.Where(a => a.TargetIsAllyMonster).Sum(Lost), st.AllyMonsterHpLost);
            Same("PLAYER_HP", hits.Where(a => !a.TargetIsAllyMonster).Sum(Lost), st.PlayerHpLost);
            Same("FRIENDLY_SHIELD", hits.Sum(a => (long)a.PreShield - a.PostShield), st.FriendlyShieldAbsorbed);
            Same("HEAL", input.HealRecords.Where(h => h != null).Sum(h => (long)h.ActualHeal), st.FriendlyHealed);
        }

        /// <summary>
        /// 텔레메트리가 이 실행 결과의 전투들에서 나온 것인지 확인한다 (EXEC-03 PM-F01). 전투 수·순번·인카운터·사건 수·난수 소비·
        /// 최종 상태 해시가 모두 같아야 한다. 다른 런의 전투 기록을 섞으면 사유를 돌려준다.
        /// </summary>
        public static IReadOnlyList<string> VerifyRunBinding(OfficialSimResult result, OfficialRunTelemetry telemetry)
        {
            var issues = new List<string>();
            if (result == null || telemetry == null)
            {
                issues.Add("TCR1_TELEMETRY_OR_RESULT_MISSING");
                return issues;
            }
            if (telemetry.Battles.Count != result.Battles.Count)
                issues.Add($"TCR1_BATTLE_COUNT_MISMATCH(observed={telemetry.Battles.Count},recorded={result.Battles.Count})");
            for (int i = 0; i < Math.Min(telemetry.Battles.Count, result.Battles.Count); i++)
            {
                var id = telemetry.Battles[i]?.Tcr1Input?.Identity;
                var rec = result.Battles[i];
                if (id == null) { issues.Add($"TCR1_BATTLE_IDENTITY_MISSING_AT_{i}"); continue; }
                if (telemetry.Battles[i].Tcr1Input.StateTransitions == null) issues.Add($"TCR1_STATE_TRANSITIONS_MISSING_AT_{i}");
                if (id.BattleIndex != i || id.RunSeed != result.Seed || !string.Equals(id.ClassId, result.ClassId, StringComparison.Ordinal)
                    || !string.Equals(id.EncounterId, rec.EncounterId, StringComparison.Ordinal)
                    || id.EventCount != rec.EventCount || id.BattleRngConsumed != rec.BattleRngConsumed
                    || !string.Equals(id.FinalStateHash, rec.FinalStateHash ?? string.Empty, StringComparison.Ordinal))
                    issues.Add($"TCR1_BATTLE_IDENTITY_MISMATCH_AT_{i}(observed={id.ClassId}/{id.RunSeed}/{id.BattleIndex}/{id.EncounterId},recorded={result.ClassId}/{result.Seed}/{i}/{rec.EncounterId})");
            }
            return issues;
        }

        /// <summary>
        /// 별도로 전달된 <see cref="Tcr1RunStrategyContext"/>와 텔레메트리 내부 전략 컨텍스트가
        /// 실제 런 결과(<see cref="OfficialSimResult"/>)·전투 관측·카드 획득 장부와 일치하는지 검증한다 (EXEC-04 PM-F01-R, EXEC-05 수정군 A).
        /// 동일 객체 참조(<see cref="object.ReferenceEquals"/>)라도 권위 실행 기록과의 정합 검증을 생략하지 않는다.
        /// </summary>
        public static IReadOnlyList<string> VerifyRunStrategyBinding(
            OfficialSimResult result,
            OfficialRunTelemetry telemetry,
            Tcr1RunStrategyContext suppliedContext)
            => VerifyRunStrategyBinding(result, telemetry, suppliedContext, null);

        public static IReadOnlyList<string> VerifyRunStrategyBinding(
            OfficialSimResult result,
            OfficialRunTelemetry telemetry,
            Tcr1RunStrategyContext suppliedContext,
            OfficialProductCatalog catalog)
        {
            var issues = new List<string>();
            if (telemetry == null)
            {
                if (suppliedContext != null)
                    issues.Add("TCR1_STRATEGY_CONTEXT_WITHOUT_TELEMETRY");
                return issues;
            }
            var observed = telemetry.RunStrategyContext;
            if (observed == null)
            {
                if (suppliedContext != null)
                    issues.Add("TCR1_OBSERVED_STRATEGY_CONTEXT_MISSING");
                return issues;
            }

            // EXEC-05 수정군 A: 동일 객체 참조 여부와 무관하게 observed 자체를 권위 결과·전투·획득 장부와 먼저 대조한다.
            if (result != null)
            {
                if (observed.EndDeckTotalCount != result.FinalDeckCardIds.Count)
                    issues.Add($"TCR1_OBSERVED_END_DECK_TOTAL_MISMATCH(observed={observed.EndDeckTotalCount},recorded={result.FinalDeckCardIds.Count})");
                if (observed.EndDeckMonsterCount < 0 || observed.EndDeckMonsterCount > observed.EndDeckTotalCount)
                    issues.Add($"TCR1_OBSERVED_END_DECK_MONSTER_OUT_OF_RANGE(monsters={observed.EndDeckMonsterCount},total={observed.EndDeckTotalCount})");
                if (catalog != null)
                {
                    int actualEndMonsters = result.FinalDeckCardIds.Count(cid => catalog.Cards.Get(cid)?.Type == CardType.Monster);
                    if (observed.EndDeckMonsterCount != actualEndMonsters)
                        issues.Add($"TCR1_OBSERVED_END_DECK_MONSTER_MISMATCH(observed={observed.EndDeckMonsterCount},recorded={actualEndMonsters})");
                }
            }

            if (observed.BattleContexts.Count != telemetry.Battles.Count)
            {
                issues.Add($"TCR1_OBSERVED_BATTLE_CONTEXT_COUNT_MISMATCH(observed={observed.BattleContexts.Count},battles={telemetry.Battles.Count})");
            }
            else
            {
                for (int i = 0; i < telemetry.Battles.Count; i++)
                {
                    var ob = observed.BattleContexts[i];
                    var bt = telemetry.Battles[i]?.Tcr1Input?.StrategyContext;
                    if (ob == null || bt == null || !BattleStrategyContextsEqual(ob, bt))
                        issues.Add($"TCR1_OBSERVED_BATTLE_CONTEXT_MISMATCH_AT_{i}");
                    if (result != null && i < result.Battles.Count && ob != null && ob.Floor != result.Battles[i].Floor)
                        issues.Add($"TCR1_OBSERVED_BATTLE_FLOOR_MISMATCH_AT_{i}(observed={ob.Floor},recorded={result.Battles[i].Floor})");
                }
            }

            if (catalog != null)
            {
                var trapIds = OfficialBattleMeasurementCollector.BuildTrapCardIds(catalog);
                var directDamageSkillIds = OfficialBattleMeasurementCollector.BuildDirectDamageSkillIds(catalog);
                int expMonsters = 0, expDirectSkills = 0;
                bool expDisallowed = false;
                foreach (var acq in telemetry.CardAcquisitions)
                {
                    var def = catalog.Cards.Get(acq.CardId);
                    if (def == null) continue;
                    if (def.Type == CardType.Monster) expMonsters++;
                    else if (!trapIds.Contains(acq.CardId) && def.Type == CardType.Skill)
                    {
                        if (directDamageSkillIds.Contains(acq.CardId)) expDirectSkills++;
                        if (!Tcr1RunStrategyContext.OfficialPureTrapAllowedSupportSkillIds.Contains(acq.CardId)) expDisallowed = true;
                    }
                }
                if (observed.NewlyAcquiredMonsterCount != expMonsters
                    || observed.NewlyAcquiredDirectDamageSkillCount != expDirectSkills
                    || observed.HasDisallowedSkillForPureTrap != expDisallowed)
                {
                    issues.Add($"TCR1_OBSERVED_ACQUISITION_TALLY_MISMATCH(observed={observed.NewlyAcquiredMonsterCount}/{observed.NewlyAcquiredDirectDamageSkillCount}/{observed.HasDisallowedSkillForPureTrap},actual={expMonsters}/{expDirectSkills}/{expDisallowed})");
                }
            }

            if (suppliedContext == null || ReferenceEquals(suppliedContext, observed))
                return issues;

            if (suppliedContext.NewlyAcquiredMonsterCount != observed.NewlyAcquiredMonsterCount
                || suppliedContext.NewlyAcquiredDirectDamageSkillCount != observed.NewlyAcquiredDirectDamageSkillCount
                || suppliedContext.HasDisallowedSkillForPureTrap != observed.HasDisallowedSkillForPureTrap
                || suppliedContext.EndDeckMonsterCount != observed.EndDeckMonsterCount
                || suppliedContext.EndDeckTotalCount != observed.EndDeckTotalCount
                || suppliedContext.BattleContexts.Count != observed.BattleContexts.Count)
            {
                issues.Add("TCR1_RUN_STRATEGY_CONTEXT_MISMATCH");
                return issues;
            }
            for (int i = 0; i < observed.BattleContexts.Count; i++)
            {
                var a = suppliedContext.BattleContexts[i];
                var b = observed.BattleContexts[i];
                if (a == null || b == null || !BattleStrategyContextsEqual(a, b))
                    issues.Add($"TCR1_BATTLE_STRATEGY_CONTEXT_MISMATCH_AT_{i}");
            }
            return issues;
        }

        private static bool BattleStrategyContextsEqual(Tcr1BattleStrategyContext a, Tcr1BattleStrategyContext b) =>
            a.BattleIndex == b.BattleIndex
            && a.Floor == b.Floor
            && a.StartDeckMonsterCount == b.StartDeckMonsterCount
            && a.StartDeckTrapCount == b.StartDeckTrapCount
            && a.StartDeckDirectDamageSkillCount == b.StartDeckDirectDamageSkillCount
            && a.AlliesOrTokensSummonedCount == b.AlliesOrTokensSummonedCount
            && a.PursuingPureTrap == b.PursuingPureTrap
            && a.PursuingPureMagic == b.PursuingPureMagic;

        /// <summary>
        /// 관측 텔레메트리 전체(카드 획득·제거·방문 노드·실행 명령·최종 덱·시작 유물·이벤트)가
        /// 권위 실행 결과(<see cref="OfficialSimResult"/>)와 모순되지 않는지 검증한다 (EXEC-05 수정군 A).
        /// </summary>
        public static IReadOnlyList<string> VerifyRunTelemetryIntegrity(
            OfficialSimResult result,
            OfficialRunTelemetry telemetry,
            OfficialProductCatalog catalog = null)
        {
            var issues = new List<string>();
            if (result == null || telemetry == null)
                return issues;

            var reachableNodes = new HashSet<string>(result.VisitedNodeIds ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
            var commandsByNode = new Dictionary<string, HashSet<OfficialSimCommandKind>>(StringComparer.Ordinal);
            foreach (var b in result.Battles)
            {
                if (b.Floor > 0 && b.Node > 0)
                    reachableNodes.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture, "F{0}-N{1}", b.Floor, b.Node));
            }
            foreach (var ce in result.CommandExecutions)
            {
                if (!string.IsNullOrEmpty(ce.NodeId))
                {
                    reachableNodes.Add(ce.NodeId);
                    if (ce.Command != null)
                    {
                        if (!commandsByNode.TryGetValue(ce.NodeId, out var set))
                        {
                            set = new HashSet<OfficialSimCommandKind>();
                            commandsByNode[ce.NodeId] = set;
                        }
                        set.Add(ce.Command.Kind);
                    }
                }
            }

            if (result.IsStandaloneBattle)
            {
                if (telemetry.CardAcquisitions.Count > 0 || telemetry.CardRemovals.Count > 0)
                    issues.Add("TELEMETRY_STANDALONE_BATTLE_HAS_RUN_DECK_MUTATIONS");
            }
            else
            {
                foreach (var acq in telemetry.CardAcquisitions)
                {
                    if (!TryParseFloorFromNodeId(acq.NodeId, out int floor) || floor < 1 || floor > result.FloorReached)
                    {
                        issues.Add($"TELEMETRY_ACQUISITION_UNREACHED_FLOOR:{acq.NodeId}:{acq.CardId}");
                        continue;
                    }
                    if (!reachableNodes.Contains(acq.NodeId))
                    {
                        issues.Add($"TELEMETRY_ACQUISITION_UNVISITED_NODE:{acq.NodeId}:{acq.CardId}");
                        continue;
                    }
                    if (result.CommandExecutions.Count > 0 && !RouteMatchesExecutedCommands(acq.Route, isRemoval: false, commandsByNode, acq.NodeId))
                        issues.Add($"TELEMETRY_ACQUISITION_ROUTE_CONTRADICTS_COMMANDS:{acq.Route}:{acq.NodeId}:{acq.CardId}");
                }

                foreach (var rem in telemetry.CardRemovals)
                {
                    if (!TryParseFloorFromNodeId(rem.NodeId, out int floor) || floor < 1 || floor > result.FloorReached)
                    {
                        issues.Add($"TELEMETRY_REMOVAL_UNREACHED_FLOOR:{rem.NodeId}:{rem.CardId}");
                        continue;
                    }
                    if (!reachableNodes.Contains(rem.NodeId))
                    {
                        issues.Add($"TELEMETRY_REMOVAL_UNVISITED_NODE:{rem.NodeId}:{rem.CardId}");
                        continue;
                    }
                    if (result.CommandExecutions.Count > 0 && !RouteMatchesExecutedCommands(rem.Route, isRemoval: true, commandsByNode, rem.NodeId))
                        issues.Add($"TELEMETRY_REMOVAL_ROUTE_CONTRADICTS_COMMANDS:{rem.Route}:{rem.NodeId}:{rem.CardId}");
                }

                foreach (var ev in telemetry.Events)
                {
                    if (!TryParseFloorFromNodeId(ev.NodeId, out int floor) || floor < 1 || floor > result.FloorReached || !reachableNodes.Contains(ev.NodeId))
                        issues.Add($"TELEMETRY_EVENT_UNVISITED_NODE:{ev.NodeId}:{ev.EventId}");
                }

                // 덱 크기 산술 불변식: 시작 덱 + 획득 - 제거 == 최종 덱
                if (catalog != null && !string.IsNullOrEmpty(result.ClassId) && catalog.Classes.TryGetValue(result.ClassId, out var clsCfg))
                {
                    int expectedDeckCount = clsCfg.StartDeckSize + telemetry.CardAcquisitions.Count - telemetry.CardRemovals.Count;
                    if (expectedDeckCount != result.FinalDeckCardIds.Count)
                        issues.Add($"TELEMETRY_DECK_DELTA_MISMATCH(start={clsCfg.StartDeckSize},acq={telemetry.CardAcquisitions.Count},rem={telemetry.CardRemovals.Count},recorded={result.FinalDeckCardIds.Count})");
                }

                // 미제거 획득 카드는 최종 덱에 남아 있어야 한다.
                if (telemetry.CardAcquisitions.Count > 0)
                {
                    var removedIds = new HashSet<int>(telemetry.CardRemovals.Select(r => r.InstanceId));
                    foreach (var grp in telemetry.CardAcquisitions.Where(a => !removedIds.Contains(a.InstanceId)).GroupBy(a => a.CardId, StringComparer.Ordinal))
                    {
                        int finalCount = result.FinalDeckCardIds.Count(c => string.Equals(c, grp.Key, StringComparison.Ordinal));
                        if (finalCount < grp.Count())
                            issues.Add($"TELEMETRY_UNREMOVED_ACQUISITION_MISSING_FROM_FINAL_DECK:{grp.Key}(expected>={grp.Count()},recorded={finalCount})");
                    }
                }
            }

            // 시작 유물 관측과 권위 실행 결과(FinalRelicIds · 첫 전투 RelicIdsAtStart) 대조
            if (telemetry.HasObservedStartingRelics)
            {
                var finalRelicSet = new HashSet<string>(result.FinalRelicIds ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
                var startRelicSet = new HashSet<string>(telemetry.StartingRelicIds, StringComparer.Ordinal);
                foreach (string sr in startRelicSet)
                {
                    if (!finalRelicSet.Contains(sr))
                        issues.Add($"TELEMETRY_STARTING_RELIC_MISSING_FROM_FINAL_RELICS:{sr}");
                }

                if (telemetry.Battles.Count > 0 && telemetry.Battles[0] != null)
                {
                    var b0Set = new HashSet<string>(telemetry.Battles[0].RelicIdsAtStart ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
                    foreach (string sr in startRelicSet)
                    {
                        if (!b0Set.Contains(sr))
                            issues.Add($"TELEMETRY_STARTING_RELIC_MISSING_AT_FIRST_BATTLE:{sr}");
                    }
                    foreach (string br in b0Set)
                    {
                        if (!finalRelicSet.Contains(br))
                            issues.Add($"TELEMETRY_FIRST_BATTLE_RELIC_MISSING_FROM_FINAL_RELICS:{br}");
                    }

                    // 첫 전투가 F1-N1이거나 단독 전투이면 전투 전 유물 획득 기회가 없으므로 시작 유물 집합이 첫 전투 시작 유물과 정확히 일치해야 한다.
                    bool firstBattleBeforeAnyRelicNode = result.IsStandaloneBattle
                        || (result.Battles.Count > 0 && result.Battles[0].Floor == 1 && result.Battles[0].Node == 1);
                    if (firstBattleBeforeAnyRelicNode && !startRelicSet.SetEquals(b0Set))
                        issues.Add($"TELEMETRY_STARTING_RELIC_MISMATCH_WITH_FIRST_BATTLE(observed=[{string.Join(",", startRelicSet.OrderBy(x => x, StringComparer.Ordinal))}],firstBattle=[{string.Join(",", b0Set.OrderBy(x => x, StringComparer.Ordinal))}])");
                }
                else if (!result.IsStandaloneBattle && result.VisitedNodeIds.Count == 0 && !startRelicSet.SetEquals(finalRelicSet))
                {
                    issues.Add("TELEMETRY_STARTING_RELIC_MISMATCH_WITH_UNVISITED_RUN_FINAL_RELICS");
                }
            }

            return issues;
        }

        private static bool TryParseFloorFromNodeId(string nodeId, out int floor)
        {
            floor = 0;
            if (string.IsNullOrEmpty(nodeId) || nodeId[0] != 'F') return false;
            int dash = nodeId.IndexOf('-');
            if (dash <= 1) return false;
            return int.TryParse(nodeId.Substring(1, dash - 1), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out floor);
        }

        private static bool RouteMatchesExecutedCommands(
            string route,
            bool isRemoval,
            Dictionary<string, HashSet<OfficialSimCommandKind>> commandsByNode,
            string nodeId)
        {
            if (!commandsByNode.TryGetValue(nodeId, out var kinds)) return false;
            if (string.Equals(route, "Shop", StringComparison.Ordinal))
            {
                return isRemoval
                    ? (kinds.Contains(OfficialSimCommandKind.ShopRemoveCard) || kinds.Contains(OfficialSimCommandKind.ShopConfirmLethalRemove))
                    : kinds.Contains(OfficialSimCommandKind.ShopBuyOffer);
            }
            if (string.Equals(route, "BattleReward", StringComparison.Ordinal))
                return !isRemoval && kinds.Contains(OfficialSimCommandKind.ConfirmRewardCard);
            if (string.Equals(route, "SpecialEventReward", StringComparison.Ordinal))
                return !isRemoval && kinds.Contains(OfficialSimCommandKind.ConfirmSpecialRewardCard);
            if (string.Equals(route, "Event", StringComparison.Ordinal))
                return kinds.Contains(OfficialSimCommandKind.EventSelectOption)
                    || kinds.Contains(OfficialSimCommandKind.EventChooseCard)
                    || kinds.Contains(OfficialSimCommandKind.EventIntermediateChoice)
                    || kinds.Contains(OfficialSimCommandKind.EventConfirmLethal);
            return true;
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

                long[] stage = { c0 - c1, c1 - c2, c2 - c3, dSh };
                var parts = new[] { a.WeakAllocations, a.DefAllocations, a.FixedRedAllocations, a.ShieldAllocations };
                var fallback = new[] { a.WeakCategory, a.DefCategory, a.FixedRedCategory, a.ShieldCategory };
                for (int s = 0; s < 4; s++)
                {
                    if (parts[s] == null) { indP[(int)fallback[s]] += stage[s]; continue; }
                    long left = stage[s];
                    for (int k = 0; k < parts[s].Count; k++)
                    {
                        var p = parts[s][k];
                        if (p == null || p.Amount < 0 || string.IsNullOrWhiteSpace(p.SourceId)) { indCheck2 = false; continue; }
                        indP[(int)p.Category] += p.Amount;
                        left -= p.Amount;
                    }
                    if (left != 0) indCheck2 = false;
                }
                if (a.TargetIsAllyMonster && a.CountsBodyDamage)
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
            int? formation = FindPureFormation(battleEvals, runStrategyContext);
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
                issues,
                formation);
        }

        /// <summary>
        /// 순수 구간이 시작된 전투 순번 (EXEC-03 PM-F02). 끝까지 이어지는 같은 종류의 순수 전투 구간의 첫 전투다.
        /// 그 앞 전투는 이행 구간이고, 뒤에 순수가 아닌 전투가 하나라도 있으면 만들어지지 않은 것으로 본다.
        /// </summary>
        public static int? FindPureFormation(IReadOnlyList<Tcr1BattleEvaluation> battles, Tcr1RunStrategyContext runContext)
        {
            if (battles == null || battles.Count == 0 || runContext == null) return null;
            var kind = battles[battles.Count - 1].SegmentKind;
            if (kind != Tcr1BattleSegmentKind.PureTrap && kind != Tcr1BattleSegmentKind.PureMagic) return null;
            if (kind == Tcr1BattleSegmentKind.PureTrap && !AcquiredOnlyPureTrapCards(runContext)) return null;
            int first = battles.Count - 1;
            while (first > 0 && battles[first - 1].SegmentKind == kind) first--;
            return first;
        }

        private static bool AcquiredOnlyPureTrapCards(Tcr1RunStrategyContext runContext) =>
            runContext.NewlyAcquiredMonsterCount == 0
            && runContext.NewlyAcquiredDirectDamageSkillCount == 0
            && !runContext.HasDisallowedSkillForPureTrap;

        /// <summary>
        /// 공식 전략 분류 우선순위 (REVISION-DESIGN-01 EXEC-03 §6.4.2, §6.4.5, §6.4.6):
        /// ① PureTrap: 신규 획득 몬스터 0 &amp; 신규 직접피해 스킬 0 &amp; 비허용 보조 스킬 없음 &amp; 시작 덱 카드가 빠진 뒤 끝까지 순수 함정 구간.
        ///    앞의 이행 구간은 따로 표시하고 순수 구간의 결과만 순수 함정으로 집계한다 (§6.4.2, <see cref="Tcr1RunEvaluation.Segments"/>).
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
                int? formation = FindPureFormation(battles, runContext);
                if (formation.HasValue
                    && battles[formation.Value].SegmentKind == Tcr1BattleSegmentKind.PureTrap)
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
