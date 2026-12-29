using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using DarkLegion.Core;

namespace DarkLegion.Sim
{
    /// <summary>DL-HBE v1 공식 5개 Gate (RD-21 §3~§20, IMP-063 §23).</summary>
    public enum DlHbeGateId
    {
        G1 = 1,
        G2 = 2,
        G3 = 3,
        G4 = 4,
        G5 = 5
    }

    /// <summary>Gate별 구현·검증·실측 상태 구분 (IMP-063 §22).</summary>
    public enum DlHbeGateExecutionStatus
    {
        Implemented = 0,
        FunctionallyVerified = 1,
        StaticEvaluationCompleted = 2,
        OfficialMeasurementPending = 3,
        HumanPlaytestPending = 4,
        UncomputableOrFailed = 5
    }

    /// <summary>H-BUDGET-01 승패 우선 등급 (WIN &gt; ONGOING &gt; LOSS, IMP-063 §20).</summary>
    public enum DlHbeOutcomeRank
    {
        Loss = 0,
        Ongoing = 1,
        Win = 2
    }

    /// <summary>H-BUDGET-01 투자 회수 판정 상태 (미회수와 미관측 구분).</summary>
    public enum DlHbePaybackStatus
    {
        NoInitialLoss = 0,
        Recovered = 1,
        UnrecoveredWithinHorizon = 2,
        UnobservedBeyondHorizon = 3
    }

    /// <summary>공식 DL-HBE 17산식 메타데이터 1건 (IMP-063 §17, §23).</summary>
    public sealed class DlHbeFormulaMetadata
    {
        public string FormulaId { get; }
        public DlHbeGateId Gate { get; }
        public string OfficialSection { get; }
        public string Unit { get; }
        public string DataSource { get; }
        public bool ReusesOfficialCore { get; }
        public bool DependsOnRealRunMeasurement { get; }

        public DlHbeFormulaMetadata(
            string formulaId,
            DlHbeGateId gate,
            string officialSection,
            string unit,
            string dataSource,
            bool reusesOfficialCore,
            bool dependsOnRealRunMeasurement)
        {
            FormulaId = formulaId;
            Gate = gate;
            OfficialSection = officialSection;
            Unit = unit;
            DataSource = dataSource;
            ReusesOfficialCore = reusesOfficialCore;
            DependsOnRealRunMeasurement = dependsOnRealRunMeasurement;
        }
    }

    // ---------- Gate 1: H-STAT-01, H-STAT-02 ----------

    public sealed class HStat01PairRow
    {
        public string AllyMonsterId { get; }
        public string AllyClassId { get; }
        public string EnemyId { get; }
        public OfficialEnemyKind EnemyKind { get; }
        public int EnemyFloor { get; }
        public int DOut { get; }
        public int DIn { get; }
        public int NHits { get; }
        public int KHits { get; }

        public HStat01PairRow(string allyMonsterId, string allyClassId, string enemyId, OfficialEnemyKind enemyKind, int enemyFloor, int dOut, int dIn, int nHits, int kHits)
        {
            AllyMonsterId = allyMonsterId;
            AllyClassId = allyClassId;
            EnemyId = enemyId;
            EnemyKind = enemyKind;
            EnemyFloor = enemyFloor;
            DOut = dOut;
            DIn = dIn;
            NHits = nHits;
            KHits = kHits;
        }
    }

    public sealed class HStat01Result
    {
        public string FormulaId => "H-STAT-01";
        public int AllyCount { get; }
        public int EnemyCount { get; }
        public int PairCount => Pairs.Count;
        public bool UsesRealOfficialEnemiesOnly => true;
        public IReadOnlyList<HStat01PairRow> Pairs { get; }

        public HStat01Result(int allyCount, int enemyCount, IEnumerable<HStat01PairRow> pairs)
        {
            AllyCount = allyCount;
            EnemyCount = enemyCount;
            Pairs = OfficialSimFreeze.List(pairs);
        }
    }

    public sealed class HStat02SensitivityDelta
    {
        public string StatName { get; }
        public int Step { get; }
        public bool ClampedAtLowerBound { get; }
        public int DeltaDOut { get; }
        public int DeltaDIn { get; }
        public int DeltaNHits { get; }
        public int DeltaKHits { get; }

        public HStat02SensitivityDelta(string statName, int step, bool clampedAtLowerBound, int deltaDOut, int deltaDIn, int deltaNHits, int deltaKHits)
        {
            StatName = statName;
            Step = step;
            ClampedAtLowerBound = clampedAtLowerBound;
            DeltaDOut = deltaDOut;
            DeltaDIn = deltaDIn;
            DeltaNHits = deltaNHits;
            DeltaKHits = deltaKHits;
        }
    }

    public sealed class HStat02PairSensitivity
    {
        public string AllyMonsterId { get; }
        public string EnemyId { get; }
        public bool IsMinDamage1LockedOnOut { get; }
        public bool IsMinDamage1LockedOnIn { get; }
        public HStat02SensitivityDelta HpPlus1 { get; }
        public HStat02SensitivityDelta HpMinus1 { get; }
        public HStat02SensitivityDelta AtkPlus1 { get; }
        public HStat02SensitivityDelta AtkMinus1 { get; }
        public HStat02SensitivityDelta DefPlus1 { get; }
        public HStat02SensitivityDelta DefMinus1 { get; }

        public HStat02PairSensitivity(
            string allyMonsterId, string enemyId, bool isMinDamage1LockedOnOut, bool isMinDamage1LockedOnIn,
            HStat02SensitivityDelta hpPlus1, HStat02SensitivityDelta hpMinus1,
            HStat02SensitivityDelta atkPlus1, HStat02SensitivityDelta atkMinus1,
            HStat02SensitivityDelta defPlus1, HStat02SensitivityDelta defMinus1)
        {
            AllyMonsterId = allyMonsterId;
            EnemyId = enemyId;
            IsMinDamage1LockedOnOut = isMinDamage1LockedOnOut;
            IsMinDamage1LockedOnIn = isMinDamage1LockedOnIn;
            HpPlus1 = hpPlus1;
            HpMinus1 = hpMinus1;
            AtkPlus1 = atkPlus1;
            AtkMinus1 = atkMinus1;
            DefPlus1 = defPlus1;
            DefMinus1 = defMinus1;
        }
    }

    public sealed class HStat02DominanceAnomaly
    {
        public string DominatorMonsterId { get; }
        public string DominatedMonsterId { get; }
        public string Scope { get; }

        public HStat02DominanceAnomaly(string dominatorMonsterId, string dominatedMonsterId, string scope)
        {
            DominatorMonsterId = dominatorMonsterId;
            DominatedMonsterId = dominatedMonsterId;
            Scope = scope;
        }
    }

    public sealed class HStat02Result
    {
        public string FormulaId => "H-STAT-02";
        public int EvaluatedRowCount => Rows.Count;
        public int MinDamage1OutLockedPairs { get; }
        public int MinDamage1InLockedPairs { get; }
        public IReadOnlyList<HStat02PairSensitivity> Rows { get; }
        public IReadOnlyList<HStat02DominanceAnomaly> RealEnemyDominanceAnomalies { get; }
        public IReadOnlyList<HStat02DominanceAnomaly> LegacyF1ReferenceDominance { get; }

        public HStat02Result(
            int minDamage1OutLockedPairs,
            int minDamage1InLockedPairs,
            IEnumerable<HStat02PairSensitivity> rows,
            IEnumerable<HStat02DominanceAnomaly> realEnemyDominanceAnomalies,
            IEnumerable<HStat02DominanceAnomaly> legacyF1ReferenceDominance)
        {
            MinDamage1OutLockedPairs = minDamage1OutLockedPairs;
            MinDamage1InLockedPairs = minDamage1InLockedPairs;
            Rows = OfficialSimFreeze.List(rows);
            RealEnemyDominanceAnomalies = OfficialSimFreeze.List(realEnemyDominanceAnomalies);
            LegacyF1ReferenceDominance = OfficialSimFreeze.List(legacyF1ReferenceDominance);
        }
    }

    // ---------- Gate 2: H-COMBAT-01, H-EFFECT-01, H-CLASS-01, H-ENEMY-01, H-BOSS-01, H-ENCOUNTER-01 ----------

    /// <summary>공식 성과 벡터 P* = (Res, D_off, K, S_def, Alive, S_pl) (RD-21 §5, IMP-063 §19).</summary>
    public sealed class DlHbePerformanceVector
    {
        public DlHbeOutcomeRank Res { get; }
        public int DOff { get; }
        public int K { get; }
        public int SDef { get; }
        public int Alive { get; }
        public int SPl { get; }

        public DlHbePerformanceVector(DlHbeOutcomeRank res, int dOff, int k, int sDef, int alive, int sPl)
        {
            Res = res;
            DOff = dOff;
            K = k;
            SDef = sDef;
            Alive = alive;
            SPl = sPl;
        }
    }

    /// <summary>공식 자원 벡터 R* = (C_cr, C_card) (RD-21 §5, IMP-063 §19).</summary>
    public sealed class DlHbeResourceVector
    {
        public int CCr { get; }
        public int CCard { get; }

        public DlHbeResourceVector(int cCr, int cCard)
        {
            CCr = cCr;
            CCard = cCard;
        }
    }

    /// <summary>H-COMBAT-01 참고 지표 (Pareto 7성분에 넣지 않는다).</summary>
    public sealed class DlHbeAuxiliaryMetrics
    {
        public int CEx { get; }
        public int LRm { get; }
        public int SR { get; }
        public int SB { get; }
        public int REnd { get; }

        public DlHbeAuxiliaryMetrics(int cEx, int lRm, int sR, int sB, int rEnd)
        {
            CEx = cEx;
            LRm = lRm;
            SR = sR;
            SB = sB;
            REnd = rEnd;
        }
    }

    public sealed class HCombat01HorizonSnapshot
    {
        public int Horizon { get; }
        public bool FrozenFromEarlyExit { get; }
        public int ActualTerminalRound { get; }
        public DlHbePerformanceVector Performance { get; }
        public DlHbeResourceVector Resource { get; }
        public DlHbeAuxiliaryMetrics Auxiliary { get; }

        public HCombat01HorizonSnapshot(
            int horizon,
            bool frozenFromEarlyExit,
            int actualTerminalRound,
            DlHbePerformanceVector performance,
            DlHbeResourceVector resource,
            DlHbeAuxiliaryMetrics auxiliary)
        {
            Horizon = horizon;
            FrozenFromEarlyExit = frozenFromEarlyExit;
            ActualTerminalRound = actualTerminalRound;
            Performance = performance;
            Resource = resource;
            Auxiliary = auxiliary;
        }
    }

    public sealed class HCombat01Result
    {
        public string FormulaId => "H-COMBAT-01";
        public static readonly int[] OfficialHorizons = { 1, 3, 5, 10 };
        public string ClassId { get; }
        public string EncounterId { get; }
        public string PolicyId { get; }
        public int BattleSeed { get; }
        public bool ReusedOfficialCoreBattleContext => true;
        public IReadOnlyList<HCombat01HorizonSnapshot> Horizons { get; }

        public HCombat01Result(string classId, string encounterId, string policyId, int battleSeed, IEnumerable<HCombat01HorizonSnapshot> horizons)
        {
            ClassId = classId;
            EncounterId = encounterId;
            PolicyId = policyId;
            BattleSeed = battleSeed;
            Horizons = OfficialSimFreeze.List(horizons);
        }
    }

    public sealed class HEffect01Result
    {
        public string FormulaId => "H-EFFECT-01";
        public int NormalAttackDamage { get; }
        public int CounterZeroAtkDamage { get; }
        public int CounterPositiveAtkDamage { get; }
        public int FixedReflectDamage { get; }
        public int ShieldAbsorbed { get; }
        public int HpDamageAfterShield { get; }
        public int ExecutionLostHp { get; }
        public int ExecutionShieldAbsorbed { get; }
        public int ActualHeal { get; }
        public int Overheal { get; }
        public int CumulativeBurnDamage { get; }
        public int CumulativePoisonDamage { get; }
        public bool WeakAppliesOnlyToUnitAttacks => true;

        public HEffect01Result(
            int normalAttackDamage, int counterZeroAtkDamage, int counterPositiveAtkDamage, int fixedReflectDamage,
            int shieldAbsorbed, int hpDamageAfterShield, int executionLostHp, int executionShieldAbsorbed,
            int actualHeal, int overheal, int cumulativeBurnDamage, int cumulativePoisonDamage)
        {
            NormalAttackDamage = normalAttackDamage;
            CounterZeroAtkDamage = counterZeroAtkDamage;
            CounterPositiveAtkDamage = counterPositiveAtkDamage;
            FixedReflectDamage = fixedReflectDamage;
            ShieldAbsorbed = shieldAbsorbed;
            HpDamageAfterShield = hpDamageAfterShield;
            ExecutionLostHp = executionLostHp;
            ExecutionShieldAbsorbed = executionShieldAbsorbed;
            ActualHeal = actualHeal;
            Overheal = overheal;
            CumulativeBurnDamage = cumulativeBurnDamage;
            CumulativePoisonDamage = cumulativePoisonDamage;
        }
    }

    public sealed class HClass01ClassProfile
    {
        public string ClassId { get; }
        public string StartRelicId { get; }
        public int BaseCrystal { get; }
        public int HandLimit { get; }
        public int StartDeckSize { get; }
        public int OfficialClassCardCount { get; }
        public int OfficialTopCardCount { get; }
        public string GimmickContractSummary { get; }
        public bool TopC2ContractVerified { get; }

        public HClass01ClassProfile(
            string classId, string startRelicId, int baseCrystal, int handLimit, int startDeckSize,
            int officialClassCardCount, int officialTopCardCount, string gimmickContractSummary, bool topC2ContractVerified)
        {
            ClassId = classId;
            StartRelicId = startRelicId;
            BaseCrystal = baseCrystal;
            HandLimit = handLimit;
            StartDeckSize = startDeckSize;
            OfficialClassCardCount = officialClassCardCount;
            OfficialTopCardCount = officialTopCardCount;
            GimmickContractSummary = gimmickContractSummary;
            TopC2ContractVerified = topC2ContractVerified;
        }
    }

    public sealed class HClass01Result
    {
        public string FormulaId => "H-CLASS-01";
        public IReadOnlyList<HClass01ClassProfile> Classes { get; }
        public int TotalFusionRecipes { get; }
        public int TotalEvolutionPaths { get; }
        public int TotalOfficialTraps { get; }
        public bool BeaEvolutionAutoHealIsZero => true;
        public int HolFullHpShieldBonus => 3;

        public HClass01Result(IEnumerable<HClass01ClassProfile> classes, int totalFusionRecipes, int totalEvolutionPaths, int totalOfficialTraps)
        {
            Classes = OfficialSimFreeze.List(classes);
            TotalFusionRecipes = totalFusionRecipes;
            TotalEvolutionPaths = totalEvolutionPaths;
            TotalOfficialTraps = totalOfficialTraps;
        }
    }

    public sealed class HEnemy01EtvRow
    {
        public string EnemyId { get; }
        public OfficialEnemyKind Kind { get; }
        public int Floor { get; }
        public int Hp { get; }
        public int Atk { get; }
        public int Def { get; }
        public int Hits { get; }
        public int DptNom { get; }
        public string FirstHitStatus { get; }
        public string SummonSpec { get; }
        public double MeanKHits { get; }
        public double ShareNLeq2 { get; }

        public HEnemy01EtvRow(
            string enemyId, OfficialEnemyKind kind, int floor, int hp, int atk, int def, int hits,
            int dptNom, string firstHitStatus, string summonSpec, double meanKHits, double shareNLeq2)
        {
            EnemyId = enemyId;
            Kind = kind;
            Floor = floor;
            Hp = hp;
            Atk = atk;
            Def = def;
            Hits = hits;
            DptNom = dptNom;
            FirstHitStatus = firstHitStatus ?? "None";
            SummonSpec = summonSpec ?? "None";
            MeanKHits = meanKHits;
            ShareNLeq2 = shareNLeq2;
        }
    }

    public sealed class HEnemy01EliteDeltaRow
    {
        public int Floor { get; }
        public string EliteEnemyId { get; }
        public double DeltaHp { get; }
        public double DeltaAtk { get; }
        public double DeltaDef { get; }
        public double DeltaDptNom { get; }
        public double DeltaMeanKHits { get; }
        public double DeltaShareNLeq2 { get; }

        public HEnemy01EliteDeltaRow(int floor, string eliteEnemyId, double deltaHp, double deltaAtk, double deltaDef, double deltaDptNom, double deltaMeanKHits, double deltaShareNLeq2)
        {
            Floor = floor;
            EliteEnemyId = eliteEnemyId;
            DeltaHp = deltaHp;
            DeltaAtk = deltaAtk;
            DeltaDef = deltaDef;
            DeltaDptNom = deltaDptNom;
            DeltaMeanKHits = deltaMeanKHits;
            DeltaShareNLeq2 = deltaShareNLeq2;
        }
    }

    public sealed class HEnemy01Result
    {
        public string FormulaId => "H-ENEMY-01";
        public IReadOnlyList<HEnemy01EtvRow> Enemies { get; }
        public IReadOnlyList<HEnemy01EliteDeltaRow> EliteDeltas { get; }

        public HEnemy01Result(IEnumerable<HEnemy01EtvRow> enemies, IEnumerable<HEnemy01EliteDeltaRow> eliteDeltas)
        {
            Enemies = OfficialSimFreeze.List(enemies);
            EliteDeltas = OfficialSimFreeze.List(eliteDeltas);
        }
    }

    public sealed class HBoss01StepProfile
    {
        public int Step { get; }
        public OfficialBossStepKind Kind { get; }
        public string ActionClass { get; }
        public string RangeType { get; }
        public int AreaDamage { get; }
        public string SpawnEnemyId { get; }
        public int SpawnCount { get; }
        public bool IsExecute { get; }
        public bool CreatesCurse { get; }

        public HBoss01StepProfile(int step, OfficialBossStepKind kind, string actionClass, string rangeType, int areaDamage, string spawnEnemyId, int spawnCount, bool isExecute, bool createsCurse)
        {
            Step = step;
            Kind = kind;
            ActionClass = actionClass ?? string.Empty;
            RangeType = rangeType ?? string.Empty;
            AreaDamage = areaDamage;
            SpawnEnemyId = spawnEnemyId;
            SpawnCount = spawnCount;
            IsExecute = isExecute;
            CreatesCurse = createsCurse;
        }
    }

    public sealed class HBoss01BossProfile
    {
        public string PatternId { get; }
        public string BossId { get; }
        public int Floor { get; }
        public int Hp { get; }
        public int Atk { get; }
        public int Def { get; }
        public OfficialBossPhaseMode PhaseMode { get; }
        public int Phase2HpThreshold { get; }
        public int Phase2AreaDamage { get; }
        public IReadOnlyList<int> ExecuteSteps { get; }
        public IReadOnlyList<HBoss01StepProfile> Steps { get; }

        public HBoss01BossProfile(
            string patternId, string bossId, int floor, int hp, int atk, int def,
            OfficialBossPhaseMode phaseMode, int phase2HpThreshold, int phase2AreaDamage,
            IEnumerable<int> executeSteps, IEnumerable<HBoss01StepProfile> steps)
        {
            PatternId = patternId;
            BossId = bossId;
            Floor = floor;
            Hp = hp;
            Atk = atk;
            Def = def;
            PhaseMode = phaseMode;
            Phase2HpThreshold = phase2HpThreshold;
            Phase2AreaDamage = phase2AreaDamage;
            ExecuteSteps = OfficialSimFreeze.List(executeSteps);
            Steps = OfficialSimFreeze.List(steps);
        }
    }

    public sealed class HBoss01Result
    {
        public string FormulaId => "H-BOSS-01";
        public IReadOnlyList<HBoss01BossProfile> Bosses { get; }

        public HBoss01Result(IEnumerable<HBoss01BossProfile> bosses)
        {
            Bosses = OfficialSimFreeze.List(bosses);
        }
    }

    public sealed class HEncounter01Row
    {
        public string EncounterId { get; }
        public OfficialEncounterKind Kind { get; }
        public int Floor { get; }
        public int TotalHpBase { get; }
        public int TotalHpSummon { get; }
        public int InitDpt { get; }
        public int PeakSimActions { get; }
        public int QueueWaveCount { get; }
        public IReadOnlyList<string> InteractionFlags { get; }

        public HEncounter01Row(
            string encounterId, OfficialEncounterKind kind, int floor,
            int totalHpBase, int totalHpSummon, int initDpt, int peakSimActions,
            int queueWaveCount, IEnumerable<string> interactionFlags)
        {
            EncounterId = encounterId;
            Kind = kind;
            Floor = floor;
            TotalHpBase = totalHpBase;
            TotalHpSummon = totalHpSummon;
            InitDpt = initDpt;
            PeakSimActions = peakSimActions;
            QueueWaveCount = queueWaveCount;
            InteractionFlags = OfficialSimFreeze.List(interactionFlags);
        }
    }

    public sealed class HEncounter01Result
    {
        public string FormulaId => "H-ENCOUNTER-01";
        public IReadOnlyList<HEncounter01Row> Encounters { get; }
        public string R10StallWatchNote => "R10 stall watch is a diagnostic monitor only; it is never implemented as a product turn cap or forced defeat.";

        public HEncounter01Result(IEnumerable<HEncounter01Row> encounters)
        {
            Encounters = OfficialSimFreeze.List(encounters);
        }
    }

    // ---------- Gate 3: H-BUDGET-01, H-SYNERGY-01, H-SYNERGY-02 ----------

    /// <summary>동일 Crystal 예산 b 내 단일 합법 행동 경로 후보 (IMP-063 §20).</summary>
    public sealed class DlHbeBudgetCandidate
    {
        public string PathId { get; }
        public int Horizon { get; }
        public bool IsLegalPath { get; }
        public bool ContainsTargetCard { get; }
        public string SlotPlacementSignature { get; }
        public DlHbePerformanceVector Performance { get; }
        public DlHbeResourceVector Resource { get; }
        public DlHbeAuxiliaryMetrics Auxiliary { get; }

        public DlHbeBudgetCandidate(
            string pathId,
            int horizon,
            bool isLegalPath,
            bool containsTargetCard,
            DlHbePerformanceVector performance,
            DlHbeResourceVector resource,
            DlHbeAuxiliaryMetrics auxiliary = null,
            string slotPlacementSignature = null)
        {
            PathId = pathId ?? string.Empty;
            Horizon = horizon;
            IsLegalPath = isLegalPath;
            ContainsTargetCard = containsTargetCard;
            Performance = performance ?? throw new ArgumentNullException(nameof(performance));
            Resource = resource ?? throw new ArgumentNullException(nameof(resource));
            Auxiliary = auxiliary ?? new DlHbeAuxiliaryMetrics(0, 0, 0, 0, 0);
            SlotPlacementSignature = slotPlacementSignature ?? string.Empty;
        }
    }

    public sealed class DlHbeParetoFrontier
    {
        public int CrystalBudget { get; }
        public int Horizon { get; }
        public int TotalInputCandidates { get; }
        public int BudgetEligibleCandidates { get; }
        public int ExcludedOverBudgetOrIllegalCount { get; }
        public IReadOnlyList<DlHbeBudgetCandidate> Nondominated { get; }
        public bool IsExhaustiveOverAllLegalPaths { get; }
        public string SearchCompletenessNote { get; }

        public DlHbeParetoFrontier(
            int crystalBudget, int horizon, int totalInputCandidates, int budgetEligibleCandidates,
            int excludedOverBudgetOrIllegalCount, IEnumerable<DlHbeBudgetCandidate> nondominated,
            bool isExhaustiveOverAllLegalPaths, string searchCompletenessNote)
        {
            CrystalBudget = crystalBudget;
            Horizon = horizon;
            TotalInputCandidates = totalInputCandidates;
            BudgetEligibleCandidates = budgetEligibleCandidates;
            ExcludedOverBudgetOrIllegalCount = excludedOverBudgetOrIllegalCount;
            Nondominated = OfficialSimFreeze.List(nondominated);
            IsExhaustiveOverAllLegalPaths = isExhaustiveOverAllLegalPaths;
            SearchCompletenessNote = searchCompletenessNote ?? string.Empty;
        }
    }

    public sealed class HBudget01Result
    {
        public string FormulaId => "H-BUDGET-01";
        public string TargetCardId { get; }
        public int CrystalBudget { get; }
        public IReadOnlyDictionary<int, DlHbeParetoFrontier> AllowFrontiersByHorizon { get; }
        public IReadOnlyDictionary<int, DlHbeParetoFrontier> BanFrontiersByHorizon { get; }
        public int? HLoss { get; }
        public int? HPay { get; }
        public DlHbePaybackStatus PaybackStatus { get; }
        public bool IsExhaustiveSearch { get; }
        public string CompletenessDisclosure { get; }

        public HBudget01Result(
            string targetCardId,
            int crystalBudget,
            IReadOnlyDictionary<int, DlHbeParetoFrontier> allowFrontiersByHorizon,
            IReadOnlyDictionary<int, DlHbeParetoFrontier> banFrontiersByHorizon,
            int? hLoss,
            int? hPay,
            DlHbePaybackStatus paybackStatus,
            bool isExhaustiveSearch,
            string completenessDisclosure)
        {
            TargetCardId = targetCardId ?? string.Empty;
            CrystalBudget = crystalBudget;
            AllowFrontiersByHorizon = allowFrontiersByHorizon;
            BanFrontiersByHorizon = banFrontiersByHorizon;
            HLoss = hLoss;
            HPay = hPay;
            PaybackStatus = paybackStatus;
            IsExhaustiveSearch = isExhaustiveSearch;
            CompletenessDisclosure = completenessDisclosure ?? string.Empty;
        }
    }

    public sealed class HSynergy01Result
    {
        public string FormulaId => "H-SYNERGY-01";
        public string CardA { get; }
        public string CardB { get; }
        public int Horizon { get; }
        public int CrystalBudget { get; }
        public bool IsDefined { get; }
        public string UndefinedReason { get; }
        public int? InteractionDOff { get; }
        public int? InteractionK { get; }
        public int? InteractionSDef { get; }
        public int? InteractionAlive { get; }
        public int? InteractionSPl { get; }
        public int? InteractionCCr { get; }
        public int? InteractionCCard { get; }
        /// <summary>범주형 승패 튜플(Empty, A, B, AB). 임의 숫자로 환산하지 않는다.</summary>
        public string OutcomeRankTuple { get; }

        public HSynergy01Result(
            string cardA, string cardB, int horizon, int crystalBudget, bool isDefined, string undefinedReason,
            int? interactionDOff, int? interactionK, int? interactionSDef, int? interactionAlive,
            int? interactionSPl, int? interactionCCr, int? interactionCCard, string outcomeRankTuple)
        {
            CardA = cardA;
            CardB = cardB;
            Horizon = horizon;
            CrystalBudget = crystalBudget;
            IsDefined = isDefined;
            UndefinedReason = undefinedReason;
            InteractionDOff = interactionDOff;
            InteractionK = interactionK;
            InteractionSDef = interactionSDef;
            InteractionAlive = interactionAlive;
            InteractionSPl = interactionSPl;
            InteractionCCr = interactionCCr;
            InteractionCCard = interactionCCard;
            OutcomeRankTuple = outcomeRankTuple ?? string.Empty;
        }
    }

    public sealed class HSynergy02Result
    {
        public string FormulaId => "H-SYNERGY-02";
        public int ScannedCardCount { get; }
        public IReadOnlyList<string> CostZeroCards { get; }
        public IReadOnlyList<string> DrawPositiveCards { get; }
        public IReadOnlyList<string> CrystalGainPositiveCards { get; }
        public IReadOnlyList<string> StaticLoopRiskCandidates { get; }
        public IReadOnlyList<string> RuntimeCapViolations { get; }
        public int OfficialHandLimit => 10;
        public int OfficialShieldCap => 99;
        public int OfficialBurnCap => 20;
        public int OfficialPoisonCap => 20;
        public int OfficialFieldSlotCap => 4;
        public bool StarterRelicSelfRecursionBlocked => true;

        public HSynergy02Result(
            int scannedCardCount,
            IEnumerable<string> costZeroCards,
            IEnumerable<string> drawPositiveCards,
            IEnumerable<string> crystalGainPositiveCards,
            IEnumerable<string> staticLoopRiskCandidates,
            IEnumerable<string> runtimeCapViolations)
        {
            ScannedCardCount = scannedCardCount;
            CostZeroCards = OfficialSimFreeze.List(costZeroCards);
            DrawPositiveCards = OfficialSimFreeze.List(drawPositiveCards);
            CrystalGainPositiveCards = OfficialSimFreeze.List(crystalGainPositiveCards);
            StaticLoopRiskCandidates = OfficialSimFreeze.List(staticLoopRiskCandidates);
            RuntimeCapViolations = OfficialSimFreeze.List(runtimeCapViolations);
        }
    }

    // ---------- Gate 4: H-RELIC-01, H-BUFF-01, H-CURSE-01, H-FLOOR-01, H-ECON-01 ----------

    public sealed class HRelic01Entry
    {
        public string RelicId { get; }
        public string PoolKind { get; }
        public IReadOnlyList<int> EligibleFloors { get; }
        public string LimitScope { get; }
        public int LimitCount { get; }
        public string TriggerEvent { get; }
        public string EffectKind { get; }
        public int EffectAmount { get; }
        public int EligibleOfficialCardCount { get; }
        public int EligibleOfficialEnemyCount { get; }
        public int DefaultCombatsRemaining { get; }
        public int HorizonMinTotal { get; }
        public int HorizonMaxTotal { get; }

        public HRelic01Entry(
            string relicId, string poolKind, IEnumerable<int> eligibleFloors, string limitScope, int limitCount,
            string triggerEvent, string effectKind, int effectAmount, int eligibleOfficialCardCount,
            int eligibleOfficialEnemyCount, int defaultCombatsRemaining, int horizonMinTotal, int horizonMaxTotal)
        {
            RelicId = relicId;
            PoolKind = poolKind;
            EligibleFloors = OfficialSimFreeze.List(eligibleFloors);
            LimitScope = limitScope ?? string.Empty;
            LimitCount = limitCount;
            TriggerEvent = triggerEvent ?? string.Empty;
            EffectKind = effectKind ?? string.Empty;
            EffectAmount = effectAmount;
            EligibleOfficialCardCount = eligibleOfficialCardCount;
            EligibleOfficialEnemyCount = eligibleOfficialEnemyCount;
            DefaultCombatsRemaining = defaultCombatsRemaining;
            HorizonMinTotal = horizonMinTotal;
            HorizonMaxTotal = horizonMaxTotal;
        }
    }

    public sealed class HRelic01Result
    {
        public string FormulaId => "H-RELIC-01";
        public int RelicCount => Relics.Count;
        public int ScannedCardCount { get; }
        public int ScannedEnemyCount { get; }
        public bool Nbp4OrderVerified { get; }
        public bool DeltaZeroLimitNonConsumptionVerified { get; }
        public IReadOnlyList<HRelic01Entry> Relics { get; }

        public HRelic01Result(int scannedCardCount, int scannedEnemyCount, bool nbp4OrderVerified, bool deltaZeroLimitNonConsumptionVerified, IEnumerable<HRelic01Entry> relics)
        {
            ScannedCardCount = scannedCardCount;
            ScannedEnemyCount = scannedEnemyCount;
            Nbp4OrderVerified = nbp4OrderVerified;
            DeltaZeroLimitNonConsumptionVerified = deltaZeroLimitNonConsumptionVerified;
            Relics = OfficialSimFreeze.List(relics);
        }
    }

    public sealed class HBuff01NodeExposure
    {
        public int Floor { get; }
        public int Position { get; }
        public string NodeKind { get; }
        public int CombatsIfDuration1 { get; }
        public int CombatsIfDuration2 { get; }
        public int CombatsIfDuration3 { get; }
        public double ExpectedCombats { get; }
        public double ZeroCombatProbability { get; }

        public HBuff01NodeExposure(int floor, int position, string nodeKind, int c1, int c2, int c3, double expectedCombats, double zeroCombatProbability)
        {
            Floor = floor;
            Position = position;
            NodeKind = nodeKind;
            CombatsIfDuration1 = c1;
            CombatsIfDuration2 = c2;
            CombatsIfDuration3 = c3;
            ExpectedCombats = expectedCombats;
            ZeroCombatProbability = zeroCombatProbability;
        }
    }

    public sealed class HBuff01Result
    {
        public string FormulaId => "H-BUFF-01";
        public const double Prob1Node = 0.70;
        public const double Prob2Nodes = 0.25;
        public const double Prob3Nodes = 0.05;
        public IReadOnlyList<string> OfficialNodeBuffIds { get; }
        public IReadOnlyList<HBuff01NodeExposure> NodeExposures { get; }
        public bool AcquisitionNodeNotDeducted => true;
        public bool ClearedOnFloorTransition => true;

        public HBuff01Result(IEnumerable<string> officialNodeBuffIds, IEnumerable<HBuff01NodeExposure> nodeExposures)
        {
            OfficialNodeBuffIds = OfficialSimFreeze.List(officialNodeBuffIds);
            NodeExposures = OfficialSimFreeze.List(nodeExposures);
        }
    }

    public sealed class HCurse01Entry
    {
        public string CurseId { get; }
        public string OnDrawEffect { get; }
        public int PlayCost { get; }
        public bool Playable { get; }
        public bool Exhaust { get; }
        public bool Ethereal { get; }
        public int ReferenceDeckSize { get; }
        public double? HandTax { get; }
        public double? ExpectedDrawsPerCycle { get; }
        public int ShopRemovalGoldCost => 30;
        public bool EventRemovalAvailable => true;
        public bool RestPurifyAllowed => false;

        public HCurse01Entry(
            string curseId, string onDrawEffect, int playCost, bool playable, bool exhaust, bool ethereal,
            int referenceDeckSize, double? handTax, double? expectedDrawsPerCycle)
        {
            CurseId = curseId;
            OnDrawEffect = onDrawEffect;
            PlayCost = playCost;
            Playable = playable;
            Exhaust = exhaust;
            Ethereal = ethereal;
            ReferenceDeckSize = referenceDeckSize;
            HandTax = handTax;
            ExpectedDrawsPerCycle = expectedDrawsPerCycle;
        }
    }

    public sealed class HCurse01Result
    {
        public string FormulaId => "H-CURSE-01";
        public IReadOnlyList<HCurse01Entry> Curses { get; }

        public HCurse01Result(IEnumerable<HCurse01Entry> curses)
        {
            Curses = OfficialSimFreeze.List(curses);
        }
    }

    public sealed class HFloor01Row
    {
        public int Floor { get; }
        public double MeanEncounterHp { get; }
        public double MeanInitDpt { get; }
        public string BossId { get; }
        public int BossHp { get; }
        public string BossGimmick { get; }
        public int CumulativeGoldEstimate { get; }
        public int CumulativeDrafts { get; }
        public int CumulativeRelics { get; }
        public bool TopUnlockedOnFloor { get; }
        public string FloorHealRule { get; }

        public HFloor01Row(
            int floor, double meanEncounterHp, double meanInitDpt, string bossId, int bossHp, string bossGimmick,
            int cumulativeGoldEstimate, int cumulativeDrafts, int cumulativeRelics, bool topUnlockedOnFloor, string floorHealRule)
        {
            Floor = floor;
            MeanEncounterHp = meanEncounterHp;
            MeanInitDpt = meanInitDpt;
            BossId = bossId;
            BossHp = bossHp;
            BossGimmick = bossGimmick;
            CumulativeGoldEstimate = cumulativeGoldEstimate;
            CumulativeDrafts = cumulativeDrafts;
            CumulativeRelics = cumulativeRelics;
            TopUnlockedOnFloor = topUnlockedOnFloor;
            FloorHealRule = floorHealRule;
        }
    }

    public sealed class HFloor01Result
    {
        public string FormulaId => "H-FLOOR-01";
        public IReadOnlyList<HFloor01Row> Floors { get; }

        public HFloor01Result(IEnumerable<HFloor01Row> floors)
        {
            Floors = OfficialSimFreeze.List(floors);
        }
    }

    public sealed class HEcon01TransitionResult
    {
        public string FormulaId => "H-ECON-01";
        public const int ShopCardPrice = 35;
        public const int ShopRelicPrice = 60;
        public const int ShopBuffPrice = 25;
        public const int ShopRemovePrice = 30;

        public int GoldBefore { get; }
        public int GoldIn { get; }
        public int GoldOut { get; }
        public int GoldAfter { get; }
        public bool IsGoldValid => GoldAfter >= 0;
        public int HpBefore { get; }
        public int MaxHp { get; }
        public int HealRequested { get; }
        public int ActualHeal { get; }
        public int HpAfter { get; }
        public int ShopTotalCost { get; }
        public bool IsShopBudgetLegal => ShopTotalCost <= GoldBefore;
        public string NoGoldHpExchangeRateNote => "Gold and HP are never combined using an arbitrary exchange rate (RD-21 §16, IMP-063 §21).";

        public HEcon01TransitionResult(
            int goldBefore, int goldIn, int goldOut, int goldAfter,
            int hpBefore, int maxHp, int healRequested, int actualHeal, int hpAfter, int shopTotalCost)
        {
            GoldBefore = goldBefore;
            GoldIn = goldIn;
            GoldOut = goldOut;
            GoldAfter = goldAfter;
            HpBefore = hpBefore;
            MaxHp = maxHp;
            HealRequested = healRequested;
            ActualHeal = actualHeal;
            HpAfter = hpAfter;
            ShopTotalCost = shopTotalCost;
        }
    }

    // ---------- Gate 5: H-RUN-01 & 전체 보고 ----------

    public sealed class LegacyBepReferenceScore
    {
        public string CardId { get; }
        public double? BaseScoreB { get; }
        public double? EfficiencyE { get; }
        public double? PowerP { get; }
        public string Disclaimer => "LEGACY_REFERENCE_ONLY: B/E/P(c) must NEVER replace official win rate, Wilson 95% CI, CRN, or Pareto evaluation.";

        public LegacyBepReferenceScore(string cardId, double? baseScoreB, double? efficiencyE, double? powerP)
        {
            CardId = cardId;
            BaseScoreB = baseScoreB;
            EfficiencyE = efficiencyE;
            PowerP = powerP;
        }
    }

    public sealed class HRun01Result
    {
        public string FormulaId => "H-RUN-01";
        public OfficialStatisticsReport StatisticsReport { get; }
        public CrnComparisonReport PrimaryCrnReport { get; }
        public DlHbeGateExecutionStatus Gate5Status { get; }
        public bool OfficialFullScaleMeasurementCompleted { get; }
        public bool HumanPlaytestCompleted { get; }
        public string StatusNote { get; }

        public HRun01Result(
            OfficialStatisticsReport statisticsReport,
            CrnComparisonReport primaryCrnReport,
            DlHbeGateExecutionStatus gate5Status,
            bool officialFullScaleMeasurementCompleted,
            bool humanPlaytestCompleted,
            string statusNote)
        {
            StatisticsReport = statisticsReport;
            PrimaryCrnReport = primaryCrnReport;
            Gate5Status = gate5Status;
            OfficialFullScaleMeasurementCompleted = officialFullScaleMeasurementCompleted;
            HumanPlaytestCompleted = humanPlaytestCompleted;
            StatusNote = statusNote ?? string.Empty;
        }
    }

    public sealed class DlHbeGateSummary
    {
        public DlHbeGateId Gate { get; }
        public IReadOnlyList<string> FormulaIds { get; }
        public DlHbeGateExecutionStatus ImplementationStatus { get; }
        public DlHbeGateExecutionStatus EvaluationStatus { get; }
        public string Note { get; }

        public DlHbeGateSummary(
            DlHbeGateId gate,
            IEnumerable<string> formulaIds,
            DlHbeGateExecutionStatus implementationStatus,
            DlHbeGateExecutionStatus evaluationStatus,
            string note)
        {
            Gate = gate;
            FormulaIds = OfficialSimFreeze.List(formulaIds);
            ImplementationStatus = implementationStatus;
            EvaluationStatus = evaluationStatus;
            Note = note ?? string.Empty;
        }
    }

    /// <summary>DL-HBE v1 공식 17산식·5Gate 통합 정적 평가 보고 (IMP-063 §17~§24).</summary>
    public sealed class DlHbeFullEvaluationReport
    {
        public const string CurrentSchemaVersion = "imp063-dlhbe-v1-report";

        public string SchemaVersion => CurrentSchemaVersion;
        public string ContentFingerprint { get; }
        public bool IsStaticEvaluation => true;
        public bool RepresentsActualProductWinRate => false;
        public IReadOnlyList<DlHbeFormulaMetadata> FormulaCatalog { get; }
        public IReadOnlyList<DlHbeGateSummary> Gates { get; }

        // Gate 1
        public HStat01Result HStat01 { get; }
        public HStat02Result HStat02 { get; }
        // Gate 2
        public HCombat01Result HCombat01 { get; }
        public HEffect01Result HEffect01 { get; }
        public HClass01Result HClass01 { get; }
        public HEnemy01Result HEnemy01 { get; }
        public HBoss01Result HBoss01 { get; }
        public HEncounter01Result HEncounter01 { get; }
        // Gate 3
        public HBudget01Result HBudget01 { get; }
        public HSynergy01Result HSynergy01 { get; }
        public HSynergy02Result HSynergy02 { get; }
        // Gate 4
        public HRelic01Result HRelic01 { get; }
        public HBuff01Result HBuff01 { get; }
        public HCurse01Result HCurse01 { get; }
        public HFloor01Result HFloor01 { get; }
        public HEcon01TransitionResult HEcon01 { get; }
        // Gate 5
        public HRun01Result HRun01 { get; }

        public DlHbeFullEvaluationReport(
            string contentFingerprint,
            IEnumerable<DlHbeFormulaMetadata> formulaCatalog,
            IEnumerable<DlHbeGateSummary> gates,
            HStat01Result hStat01,
            HStat02Result hStat02,
            HCombat01Result hCombat01,
            HEffect01Result hEffect01,
            HClass01Result hClass01,
            HEnemy01Result hEnemy01,
            HBoss01Result hBoss01,
            HEncounter01Result hEncounter01,
            HBudget01Result hBudget01,
            HSynergy01Result hSynergy01,
            HSynergy02Result hSynergy02,
            HRelic01Result hRelic01,
            HBuff01Result hBuff01,
            HCurse01Result hCurse01,
            HFloor01Result hFloor01,
            HEcon01TransitionResult hEcon01,
            HRun01Result hRun01)
        {
            ContentFingerprint = contentFingerprint ?? string.Empty;
            FormulaCatalog = OfficialSimFreeze.List(formulaCatalog);
            Gates = OfficialSimFreeze.List(gates);
            HStat01 = hStat01;
            HStat02 = hStat02;
            HCombat01 = hCombat01;
            HEffect01 = hEffect01;
            HClass01 = hClass01;
            HEnemy01 = hEnemy01;
            HBoss01 = hBoss01;
            HEncounter01 = hEncounter01;
            HBudget01 = hBudget01;
            HSynergy01 = hSynergy01;
            HSynergy02 = hSynergy02;
            HRelic01 = hRelic01;
            HBuff01 = hBuff01;
            HCurse01 = hCurse01;
            HFloor01 = hFloor01;
            HEcon01 = hEcon01;
            HRun01 = hRun01;
        }
    }
}
