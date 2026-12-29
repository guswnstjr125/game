namespace DarkLegion.Core
{
    /// <summary>
    /// 비침습적 전투 피해 관측 스냅샷 (IMP-063 EXEC-02 §6.4).
    /// 실제 Core 계산·적용 직전/직후의 읽기 전용 값만 전달하며 게임 규칙·RNG·저장 DTO에 일절 영향을 주지 않는다.
    /// </summary>
    public readonly struct BattleDamageMeasurement
    {
        public int Turn { get; }
        public TeamType? SourceTeam { get; }
        public TeamType TargetTeam { get; }
        public bool TargetIsPlayer { get; }
        public bool TargetIsEnemy { get; }
        public bool TargetIsAllyMonster { get; }
        public BattleEventSource EventSource { get; }
        public string AttributionCardId { get; }
        public int BaseDamage { get; }
        public double Multiplier { get; }
        public bool IsCritical { get; }
        public bool AttackerWeak { get; }
        public int TargetBaseDef { get; }
        public int TargetExtraDef { get; }
        public bool TargetVulnerable { get; }
        public bool IgnoreDefense { get; }
        public float PenetrationRate { get; }
        public int FlatReduction { get; }
        public bool IsStatusTick { get; }
        public StatusType? DotType { get; }
        public bool IsEnemyAttack { get; }
        public bool IsCounter { get; }
        public bool IsReflect { get; }
        public bool IsArea { get; }
        public bool IsExecution { get; }
        public bool IgnoreShield { get; }
        public int PreHp { get; }
        public int PostHp { get; }
        public int PreShield { get; }
        public int PostShield { get; }
        public int CalculatedDamage { get; }

        public BattleDamageMeasurement(
            int turn,
            TeamType? sourceTeam,
            TeamType targetTeam,
            bool targetIsPlayer,
            bool targetIsEnemy,
            bool targetIsAllyMonster,
            BattleEventSource eventSource,
            string attributionCardId,
            int baseDamage,
            double multiplier,
            bool isCritical,
            bool attackerWeak,
            int targetBaseDef,
            int targetExtraDef,
            bool targetVulnerable,
            bool ignoreDefense,
            float penetrationRate,
            int flatReduction,
            bool isStatusTick,
            StatusType? dotType,
            bool isEnemyAttack,
            bool isCounter,
            bool isReflect,
            bool isArea,
            bool isExecution,
            bool ignoreShield,
            int preHp,
            int postHp,
            int preShield,
            int postShield,
            int calculatedDamage)
        {
            Turn = turn;
            SourceTeam = sourceTeam;
            TargetTeam = targetTeam;
            TargetIsPlayer = targetIsPlayer;
            TargetIsEnemy = targetIsEnemy;
            TargetIsAllyMonster = targetIsAllyMonster;
            EventSource = eventSource;
            AttributionCardId = attributionCardId ?? string.Empty;
            BaseDamage = baseDamage;
            Multiplier = multiplier;
            IsCritical = isCritical;
            AttackerWeak = attackerWeak;
            TargetBaseDef = targetBaseDef;
            TargetExtraDef = targetExtraDef;
            TargetVulnerable = targetVulnerable;
            IgnoreDefense = ignoreDefense;
            PenetrationRate = penetrationRate;
            FlatReduction = flatReduction;
            IsStatusTick = isStatusTick;
            DotType = dotType;
            IsEnemyAttack = isEnemyAttack;
            IsCounter = isCounter;
            IsReflect = isReflect;
            IsArea = isArea;
            IsExecution = isExecution;
            IgnoreShield = ignoreShield;
            PreHp = preHp;
            PostHp = postHp;
            PreShield = preShield;
            PostShield = postShield;
            CalculatedDamage = calculatedDamage;
        }
    }

    /// <summary>비침습적 회복 관측 스냅샷 (IMP-063 EXEC-02 §6.4).</summary>
    public readonly struct BattleHealMeasurement
    {
        public int Turn { get; }
        public TeamType TargetTeam { get; }
        public bool TargetIsPlayer { get; }
        public int ActualHeal { get; }
        public int Overflow { get; }
        public string SourceLabel { get; }

        public BattleHealMeasurement(int turn, TeamType targetTeam, bool targetIsPlayer, int actualHeal, int overflow, string sourceLabel)
        {
            Turn = turn;
            TargetTeam = targetTeam;
            TargetIsPlayer = targetIsPlayer;
            ActualHeal = actualHeal;
            Overflow = overflow;
            SourceLabel = sourceLabel ?? string.Empty;
        }
    }

    /// <summary>
    /// 공식 전투 비침습 측정 수신 인터페이스 (IMP-063 EXEC-02 §6.4).
    /// 기본값은 null이며, 부착 시에도 Core 상태·RNG·트리거 순서·저장 DTO를 변경하지 않는다.
    /// </summary>
    public interface IBattleMeasurementObserver
    {
        void OnDamageApplied(in BattleDamageMeasurement measurement);
        void OnHealApplied(in BattleHealMeasurement measurement);
        void OnRelicTriggered(string relicId, int turn);
        void OnEnemyActionCancelled(string enemyId, int expectedDamage, string reason, int turn);
    }
}
