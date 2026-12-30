using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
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

    /// <summary>Gate별 구현·검증·실측 상태 구분.</summary>
    public enum DlHbeGateExecutionStatus
    {
        Implemented = 0,
        FunctionallyVerified = 1,
        StaticEvaluationCompleted = 2,
        OfficialMeasurementPending = 3,
        HumanPlaytestPending = 4,
        UncomputableOrFailed = 5
    }

    /// <summary>H-BUDGET-01 승패 우선 등급 (WIN &gt; ONGOING &gt; LOSS; 오류·불법·관측 불완전은 Invalid로 정상 ONGOING과 분리).</summary>
    public enum DlHbeOutcomeRank
    {
        Invalid = -1,
        Loss = 0,
        Ongoing = 1,
        Win = 2
    }

    /// <summary>H-COMBAT-01 경계 스냅샷의 실행 적격성 구분 (EXEC-04 PM-F06-R, EXEC-05 수정군 C).</summary>
    public enum DlHbeHorizonExecutionStatus
    {
        Normal = 0,
        SimulationError = 1,
        IllegalCommand = 2,
        IncompleteObservation = 3,
        TechnicalSafetyCapAbort = 4,
        MissingHorizonBoundary = 5
    }

    /// <summary>H-BUDGET-01 투자 회수 판정 상태 (미회수와 미관측 구분).</summary>
    public enum DlHbePaybackStatus
    {
        NoInitialLoss = 0,
        Recovered = 1,
        UnrecoveredWithinHorizon = 2,
        UnobservedBeyondHorizon = 3
    }

    /// <summary>공식 저주 수명주기 유형 구분 (PM-F08, RD-21 §14).</summary>
    public enum HCurseLifecycleKind
    {
        BattleGeneratedAutoRemoved = 0,
        RunDeckPermanentUntilRemoved = 1
    }

    /// <summary>공식 DL-HBE 17산식 메타데이터 1건.</summary>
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
            string formulaId, DlHbeGateId gate, string officialSection, string unit,
            string dataSource, bool reusesOfficialCore, bool dependsOnRealRunMeasurement)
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
        /// <summary>실제 1층 적 5종(N11~N13, L1, B1) 기준 지배 목록 (F-1 참고선과 분리, PM-F08).</summary>
        public IReadOnlyList<HStat02DominanceAnomaly> RealFloor1EnemyDominance { get; }
        /// <summary>공식 RD-21 §6·§11 레거시 F-1 참고선(가상 적 E51: ATK 5, DEF 1) 기준 지배 목록.</summary>
        public IReadOnlyList<HStat02DominanceAnomaly> LegacyF1ReferenceDominance { get; }
        /// <summary>RD-15 F-1 식(B·N·L × E51·E73·E143) 지배 쌍 전체. 과거 참고선이며 Gate 판정에 쓰지 않는다 (RD-21 §6).</summary>
        public IReadOnlyList<HStat02F1DominancePair> F1FormulaDominance { get; }

        public HStat02Result(
            int minDamage1OutLockedPairs,
            int minDamage1InLockedPairs,
            IEnumerable<HStat02PairSensitivity> rows,
            IEnumerable<HStat02DominanceAnomaly> realEnemyDominanceAnomalies,
            IEnumerable<HStat02DominanceAnomaly> realFloor1EnemyDominance,
            IEnumerable<HStat02DominanceAnomaly> legacyF1ReferenceDominance,
            IEnumerable<HStat02F1DominancePair> f1FormulaDominance = null)
        {
            MinDamage1OutLockedPairs = minDamage1OutLockedPairs;
            MinDamage1InLockedPairs = minDamage1InLockedPairs;
            Rows = OfficialSimFreeze.List(rows);
            RealEnemyDominanceAnomalies = OfficialSimFreeze.List(realEnemyDominanceAnomalies);
            RealFloor1EnemyDominance = OfficialSimFreeze.List(realFloor1EnemyDominance);
            LegacyF1ReferenceDominance = OfficialSimFreeze.List(legacyF1ReferenceDominance);
            F1FormulaDominance = OfficialSimFreeze.List(f1FormulaDominance);
        }
    }

    // ---------- Gate 2: H-COMBAT-01, H-EFFECT-01, H-CLASS-01, H-ENEMY-01, H-BOSS-01, H-ENCOUNTER-01 ----------

    /// <summary>공식 성과 벡터 P* = (Res, D_off, K, S_def, Alive, S_pl) (RD-21 §7, PM-F06).</summary>
    public sealed class DlHbePerformanceVector
    {
        public DlHbeOutcomeRank Res { get; }
        public int DOff { get; }
        public int K { get; }
        /// <summary>생존 아군 잔존 HP + Shield 합계 (RD-21 §7).</summary>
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
        public DlHbeHorizonExecutionStatus ExecutionStatus { get; }
        public bool IsValidEvaluation => ExecutionStatus == DlHbeHorizonExecutionStatus.Normal && Performance.Res != DlHbeOutcomeRank.Invalid;
        public string ErrorDetail { get; }
        public DlHbePerformanceVector Performance { get; }
        public DlHbeResourceVector Resource { get; }
        public DlHbeAuxiliaryMetrics Auxiliary { get; }

        public HCombat01HorizonSnapshot(
            int horizon, bool frozenFromEarlyExit, int actualTerminalRound,
            DlHbePerformanceVector performance, DlHbeResourceVector resource, DlHbeAuxiliaryMetrics auxiliary,
            DlHbeHorizonExecutionStatus executionStatus = DlHbeHorizonExecutionStatus.Normal,
            string errorDetail = null)
        {
            Horizon = horizon;
            FrozenFromEarlyExit = frozenFromEarlyExit;
            ActualTerminalRound = actualTerminalRound;
            ExecutionStatus = executionStatus;
            ErrorDetail = errorDetail ?? string.Empty;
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
        public bool AllHorizonsValid => Horizons.Count > 0 && Horizons.All(h => h.IsValidEvaluation);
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
        /// <summary>기믹을 일으킨 실제 Core 전투와 전제를 뺀 대조 전투 (PM-F06).</summary>
        public HClass01GimmickEvidence Gimmick { get; }
        public HClass01GimmickEvidence GimmickNegativeControl { get; }
        /// <summary>전투가 오류 없이 끝났는가. 기믹이 확인됐다는 뜻이 아니다.</summary>
        public bool CoreBattleRanWithoutError => Gimmick != null && Gimmick.RanWithoutError;
        /// <summary>기믹이 실제로 일어나 결과가 맞고, 전제가 없는 전투에서는 일어나지 않았는가.</summary>
        public bool CoreLiveGimmickVerified => Gimmick != null && Gimmick.Verified && GimmickNegativeControl != null
            && GimmickNegativeControl.RanWithoutError && !GimmickNegativeControl.Occurred;
        public string CoreLiveGimmickEvidence => Gimmick == null ? string.Empty
            : Gimmick.Summary + ";negativeControlOccurred=" + (GimmickNegativeControl == null ? "NOT_RUN" : GimmickNegativeControl.Occurred.ToString());

        public HClass01ClassProfile(
            string classId, string startRelicId, int baseCrystal, int handLimit, int startDeckSize,
            int officialClassCardCount, int officialTopCardCount, string gimmickContractSummary,
            bool topC2ContractVerified, HClass01GimmickEvidence gimmick = null, HClass01GimmickEvidence gimmickNegativeControl = null)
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
            Gimmick = gimmick;
            GimmickNegativeControl = gimmickNegativeControl;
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
        /// <summary>대기열 적 HP 합계 (PM-F08: 초기+대기열 HP 분리 명시).</summary>
        public int QueueHp { get; }
        /// <summary>초기 배치 + 대기열 HP 합계 (RD-21 §16 층별 평균 편성 HP 기준).</summary>
        public int TotalHpBasePlusQueue => TotalHpBase + QueueHp;
        /// <summary>대기열 + 전투 한도 소환 적 총 HP.</summary>
        public int TotalHpSummon { get; }
        public int InitDpt { get; }
        public int PeakSimActions { get; }
        public int QueueWaveCount { get; }
        public IReadOnlyList<string> InteractionFlags { get; }

        public HEncounter01Row(
            string encounterId, OfficialEncounterKind kind, int floor,
            int totalHpBase, int queueHp, int totalHpSummon, int initDpt, int peakSimActions,
            int queueWaveCount, IEnumerable<string> interactionFlags)
        {
            EncounterId = encounterId;
            Kind = kind;
            Floor = floor;
            TotalHpBase = totalHpBase;
            QueueHp = queueHp;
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
        /// <summary>편성별 실제 Core 전투 1회 (PM-F06). 돌리지 않았으면 비어 있다.</summary>
        public IReadOnlyList<HEncounter01LiveRun> LiveRuns { get; }
        public string R10StallWatchNote => "R10 stall watch is a diagnostic monitor only; it is never implemented as a product turn cap or forced defeat.";

        public HEncounter01Result(IEnumerable<HEncounter01Row> encounters, IEnumerable<HEncounter01LiveRun> liveRuns = null)
        {
            Encounters = OfficialSimFreeze.List(encounters);
            LiveRuns = OfficialSimFreeze.List(liveRuns);
        }

        public HEncounter01Result WithLiveRuns(IEnumerable<HEncounter01LiveRun> liveRuns) => new HEncounter01Result(Encounters, liveRuns);
    }

    // ---------- Gate 3: H-BUDGET-01, H-SYNERGY-01, H-SYNERGY-02 ----------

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
        /// <summary>실제 Core 경로의 전투 시작 상태 지문. 손으로 넣은 후보는 빈 값.</summary>
        public string InitialStateHash { get; }

        public DlHbeBudgetCandidate(
            string pathId, int horizon, bool isLegalPath, bool containsTargetCard,
            DlHbePerformanceVector performance, DlHbeResourceVector resource,
            DlHbeAuxiliaryMetrics auxiliary = null, string slotPlacementSignature = null, string initialStateHash = null)
        {
            PathId = pathId ?? string.Empty;
            Horizon = horizon;
            IsLegalPath = isLegalPath;
            ContainsTargetCard = containsTargetCard;
            Performance = performance ?? throw new ArgumentNullException(nameof(performance));
            Resource = resource ?? throw new ArgumentNullException(nameof(resource));
            Auxiliary = auxiliary ?? new DlHbeAuxiliaryMetrics(0, 0, 0, 0, 0);
            SlotPlacementSignature = slotPlacementSignature ?? string.Empty;
            InitialStateHash = initialStateHash ?? string.Empty;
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
        public bool EvaluatedViaRealCorePaths { get; }
        public IReadOnlyDictionary<int, DlHbeParetoFrontier> AllowFrontiersByHorizon { get; }
        public IReadOnlyDictionary<int, DlHbeParetoFrontier> BanFrontiersByHorizon { get; }
        public int? HLoss { get; }
        public int? HPay { get; }
        public DlHbePaybackStatus PaybackStatus { get; }
        public bool IsExhaustiveSearch { get; }
        public string CompletenessDisclosure { get; }

        public HBudget01Result(
            string targetCardId, int crystalBudget,
            IReadOnlyDictionary<int, DlHbeParetoFrontier> allowFrontiersByHorizon,
            IReadOnlyDictionary<int, DlHbeParetoFrontier> banFrontiersByHorizon,
            int? hLoss, int? hPay, DlHbePaybackStatus paybackStatus,
            bool isExhaustiveSearch, string completenessDisclosure,
            bool evaluatedViaRealCorePaths = false)
        {
            TargetCardId = targetCardId ?? string.Empty;
            CrystalBudget = crystalBudget;
            EvaluatedViaRealCorePaths = evaluatedViaRealCorePaths;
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
        public bool EvaluatedViaRealCorePaths { get; }
        public bool IsDefined { get; }
        public string UndefinedReason { get; }
        public int? InteractionDOff { get; }
        public int? InteractionK { get; }
        public int? InteractionSDef { get; }
        public int? InteractionAlive { get; }
        public int? InteractionSPl { get; }
        public int? InteractionCCr { get; }
        public int? InteractionCCard { get; }
        public string OutcomeRankTuple { get; }

        public HSynergy01Result(
            string cardA, string cardB, int horizon, int crystalBudget, bool isDefined, string undefinedReason,
            int? interactionDOff, int? interactionK, int? interactionSDef, int? interactionAlive,
            int? interactionSPl, int? interactionCCr, int? interactionCCard, string outcomeRankTuple,
            bool evaluatedViaRealCorePaths = false)
        {
            CardA = cardA;
            CardB = cardB;
            Horizon = horizon;
            CrystalBudget = crystalBudget;
            EvaluatedViaRealCorePaths = evaluatedViaRealCorePaths;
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
        /// <summary>실제 Core를 상한보다 많이 밀어 본 관측 전체. 아래 값은 여기서 나온다.</summary>
        public IReadOnlyList<HSynergy02CapObservation> CapObservations { get; }
        public int? OfficialHandLimit => ObservedCap(DlHbeEvaluator.CapHand);
        public int? OfficialShieldCap => ObservedCap(DlHbeEvaluator.CapShield);
        public int? OfficialBurnCap => ObservedCap(DlHbeEvaluator.CapBurn);
        public int? OfficialPoisonCap => ObservedCap(DlHbeEvaluator.CapPoison);
        public int? OfficialFieldSlotCap => ObservedCap(DlHbeEvaluator.CapFieldSlots);
        public bool StarterRelicSelfRecursionBlocked => CapObservations.Any(o => o.CapId == DlHbeEvaluator.CapStarterRelic)
            && DlHbeEvaluator.FindCapViolations(CapObservations.Where(o => o.CapId == DlHbeEvaluator.CapStarterRelic)).Count == 0;

        /// <summary>Core가 실제로 멈춘 값. 관측하지 않았으면 null.</summary>
        private int? ObservedCap(string capId) => CapObservations.FirstOrDefault(o => o.CapId == capId)?.ObservedMaximum;

        public HSynergy02Result(
            int scannedCardCount, IEnumerable<string> costZeroCards, IEnumerable<string> drawPositiveCards,
            IEnumerable<string> crystalGainPositiveCards, IEnumerable<string> staticLoopRiskCandidates,
            IEnumerable<string> runtimeCapViolations, IEnumerable<HSynergy02CapObservation> capObservations = null)
        {
            ScannedCardCount = scannedCardCount;
            CostZeroCards = OfficialSimFreeze.List(costZeroCards);
            DrawPositiveCards = OfficialSimFreeze.List(drawPositiveCards);
            CrystalGainPositiveCards = OfficialSimFreeze.List(crystalGainPositiveCards);
            StaticLoopRiskCandidates = OfficialSimFreeze.List(staticLoopRiskCandidates);
            RuntimeCapViolations = OfficialSimFreeze.List(runtimeCapViolations);
            CapObservations = OfficialSimFreeze.List(capObservations);
        }
    }

    // ---------- Gate 4: H-RELIC-01, H-BUFF-01, H-CURSE-01, H-FLOOR-01, H-ECON-01 ----------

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
        public HCurseLifecycleKind LifecycleKind { get; }
        public bool EntersPermanentRunDeck => LifecycleKind == HCurseLifecycleKind.RunDeckPermanentUntilRemoved;
        public bool AutoRemovedAtBattleEnd => LifecycleKind == HCurseLifecycleKind.BattleGeneratedAutoRemoved;
        public string OnDrawEffect { get; }
        public int PlayCost { get; }
        public bool Playable { get; }
        public bool Exhaust { get; }
        public bool Ethereal { get; }
        public int ReferenceDeckSize { get; }
        public double? HandTax { get; }
        public double? ExpectedDrawsPerCycle { get; }
        public int? ShopRemovalGoldCost => EntersPermanentRunDeck ? 30 : (int?)null;
        public bool EventRemovalAvailable => EntersPermanentRunDeck;
        public bool RestPurifyAllowed => false;

        public HCurse01Entry(
            string curseId, HCurseLifecycleKind lifecycleKind, string onDrawEffect, int playCost,
            bool playable, bool exhaust, bool ethereal, int referenceDeckSize,
            double? handTax, double? expectedDrawsPerCycle)
        {
            CurseId = curseId;
            LifecycleKind = lifecycleKind;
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

    /// <summary>층별 위협(FloorVec) 대 공급(SupplyVec) 공식 E3 + BattleRewardEconomy 행 (PM-F08).</summary>
    public sealed class HFloor01Row
    {
        public int Floor { get; }
        /// <summary>층 5개 편성(N1·N2·N3·E1·B1) 초기+대기열 HP 평균 (E3: 20.4 / 42.6 / 59.2 / 70.6 / 84.0).</summary>
        public double MeanEncounterHp { get; }
        /// <summary>층 5개 편성 초기 배치 DPT 평균 (E3: 3.8 / 10.8 / 14.6 / 17.0 / 15.6).</summary>
        public double MeanInitDpt { get; }
        public string BossId { get; }
        public int BossHp { get; }
        public string BossGimmick { get; }
        /// <summary>해당 층 확정 전투 골드 (BattleRewardEconomy: 40 / 60 / 80 / 100 / 120G).</summary>
        public int FloorConfirmedBattleGold { get; }
        /// <summary>층별 누적 확정 전투 골드 (RD-21 §16: 40 / 100 / 180 / 280 / 400G).</summary>
        public int CumulativeGoldEstimate { get; }
        /// <summary>해당 층 P6 상점 도착 누적 골드 (1층 null, 2~5층: 88 / 164 / 260 / 376G).</summary>
        public int? ShopArrivalGoldP6 { get; }
        public int CumulativeDrafts { get; }
        public int CumulativeRelics { get; }
        public bool TopUnlockedOnFloor { get; }
        public string FloorHealRule { get; }

        public HFloor01Row(
            int floor, double meanEncounterHp, double meanInitDpt, string bossId, int bossHp, string bossGimmick,
            int floorConfirmedBattleGold, int cumulativeGoldEstimate, int? shopArrivalGoldP6,
            int cumulativeDrafts, int cumulativeRelics, bool topUnlockedOnFloor, string floorHealRule)
        {
            Floor = floor;
            MeanEncounterHp = meanEncounterHp;
            MeanInitDpt = meanInitDpt;
            BossId = bossId;
            BossHp = bossHp;
            BossGimmick = bossGimmick;
            FloorConfirmedBattleGold = floorConfirmedBattleGold;
            CumulativeGoldEstimate = cumulativeGoldEstimate;
            ShopArrivalGoldP6 = shopArrivalGoldP6;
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

    /// <summary>45노드 공식 상점 도착 시점 구매 가능성 분석 1건 (PM-F08).</summary>
    public sealed class HEcon01ShopArrivalCheck
    {
        public int Floor { get; }
        public int ArrivalGoldP6 { get; }
        public bool CanBuyRelicAndBuff85G => ArrivalGoldP6 >= 85;
        public bool CanBuyRelicAndRemove90G => ArrivalGoldP6 >= 90;
        public bool CanBuyCardAndRelic95G => ArrivalGoldP6 >= 95;
        public bool CanBuyFullShop150G => ArrivalGoldP6 >= 150;

        public HEcon01ShopArrivalCheck(int floor, int arrivalGoldP6)
        {
            Floor = floor;
            ArrivalGoldP6 = arrivalGoldP6;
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
        public int Total45NodeConfirmedBattleGold { get; }
        public IReadOnlyList<HEcon01ShopArrivalCheck> OfficialShopArrivals { get; }
        /// <summary>휴식 선택지별 전이 (회복·버프·정화). 카탈로그 없이 부르면 비어 있다.</summary>
        public IReadOnlyList<HEcon01RestOption> RestOptions { get; }
        /// <summary>이벤트 8종 × 선택지 × 분기 결과별 전이.</summary>
        public IReadOnlyList<HEcon01EventOutcome> EventOutcomes { get; }
        /// <summary>같은 이벤트 안에서 다른 선택지에 지배당하는 선택지.</summary>
        public IReadOnlyList<HEcon01EventDominance> EventDominance { get; }
        public string NoGoldHpExchangeRateNote => "Gold and HP are never combined using an arbitrary exchange rate (RD-21 §16, IMP-063 §21).";

        public HEcon01TransitionResult(
            int goldBefore, int goldIn, int goldOut, int goldAfter,
            int hpBefore, int maxHp, int healRequested, int actualHeal, int hpAfter, int shopTotalCost,
            int total45NodeConfirmedBattleGold = 400,
            IEnumerable<HEcon01ShopArrivalCheck> officialShopArrivals = null,
            IEnumerable<HEcon01RestOption> restOptions = null, IEnumerable<HEcon01EventOutcome> eventOutcomes = null,
            IEnumerable<HEcon01EventDominance> eventDominance = null)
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
            Total45NodeConfirmedBattleGold = total45NodeConfirmedBattleGold;
            OfficialShopArrivals = OfficialSimFreeze.List(officialShopArrivals);
            RestOptions = OfficialSimFreeze.List(restOptions);
            EventOutcomes = OfficialSimFreeze.List(eventOutcomes);
            EventDominance = OfficialSimFreeze.List(eventDominance);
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
            DlHbeGateId gate, IEnumerable<string> formulaIds,
            DlHbeGateExecutionStatus implementationStatus, DlHbeGateExecutionStatus evaluationStatus, string note)
        {
            Gate = gate;
            FormulaIds = OfficialSimFreeze.List(formulaIds);
            ImplementationStatus = implementationStatus;
            EvaluationStatus = evaluationStatus;
            Note = note ?? string.Empty;
        }
    }

    /// <summary>DL-HBE v1 공식 17산식·5Gate 통합 정적 평가 보고.</summary>
    public sealed class DlHbeFullEvaluationReport
    {
        public const string CurrentSchemaVersion = "imp063-dlhbe-v1-report-v3";

        public string SchemaVersion => CurrentSchemaVersion;
        public string ContentFingerprint { get; }
        public bool IsStaticEvaluation => true;
        public bool RepresentsActualProductWinRate => false;
        public IReadOnlyList<DlHbeFormulaMetadata> FormulaCatalog { get; }
        public IReadOnlyList<DlHbeGateSummary> Gates { get; }

        public HStat01Result HStat01 { get; }
        public HStat02Result HStat02 { get; }
        public HCombat01Result HCombat01 { get; }
        public HEffect01Result HEffect01 { get; }
        public HClass01Result HClass01 { get; }
        public HEnemy01Result HEnemy01 { get; }
        public HBoss01Result HBoss01 { get; }
        public HEncounter01Result HEncounter01 { get; }
        public HBudget01Result HBudget01 { get; }
        public HSynergy01Result HSynergy01 { get; }
        public HSynergy02Result HSynergy02 { get; }
        public HRelic01Result HRelic01 { get; }
        public HBuff01Result HBuff01 { get; }
        public HCurse01Result HCurse01 { get; }
        public HFloor01Result HFloor01 { get; }
        public HEcon01TransitionResult HEcon01 { get; }
        public HRun01Result HRun01 { get; }

        public DlHbeFullEvaluationReport(
            string contentFingerprint, IEnumerable<DlHbeFormulaMetadata> formulaCatalog, IEnumerable<DlHbeGateSummary> gates,
            HStat01Result hStat01, HStat02Result hStat02, HCombat01Result hCombat01, HEffect01Result hEffect01,
            HClass01Result hClass01, HEnemy01Result hEnemy01, HBoss01Result hBoss01, HEncounter01Result hEncounter01,
            HBudget01Result hBudget01, HSynergy01Result hSynergy01, HSynergy02Result hSynergy02,
            HRelic01Result hRelic01, HBuff01Result hBuff01, HCurse01Result hCurse01, HFloor01Result hFloor01,
            HEcon01TransitionResult hEcon01, HRun01Result hRun01)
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
