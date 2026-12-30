namespace DarkLegion.Core
{
    /// <summary>측정용 효과 출처의 종류 (IMP-063 EXEC-03 PM-F01). 규칙 판정에는 쓰지 않는다.</summary>
    public enum BattleMeasurementSourceKind
    {
        /// <summary>확인되지 않은 출처. 측정 쪽은 이 값을 추정으로 바꾸지 않고 불완전으로 처리한다.</summary>
        Unknown = 0,
        TrapCard = 1,
        SkillCard = 2,
        AllyMonster = 3,
        Relic = 4,
        NodeBuff = 5,
        Enemy = 6,
        FloorDebuff = 7
    }

    /// <summary>피해·상태·Shield·DEF·회복을 만든 원천 (IMP-063 EXEC-03 PM-F01). 읽기 전용 측정 이름표다.</summary>
    public readonly struct BattleMeasurementSource
    {
        public BattleMeasurementSourceKind Kind { get; }
        /// <summary>카드 ID, 몬스터 정의 ID, 유물 ID 등 정적 ID.</summary>
        public string SourceId { get; }
        public int? EntitySequence { get; }
        public bool IsKnown => Kind != BattleMeasurementSourceKind.Unknown;

        public BattleMeasurementSource(BattleMeasurementSourceKind kind, string sourceId, int? entitySequence = null)
        {
            Kind = kind;
            SourceId = sourceId ?? string.Empty;
            EntitySequence = entitySequence;
        }

        internal static BattleMeasurementSource OfUnit(RuntimeUnit unit)
        {
            if (unit is RuntimeMonster && unit.Team == TeamType.Player)
                return new BattleMeasurementSource(BattleMeasurementSourceKind.AllyMonster, unit.DataId, unit.EntityId?.Sequence);
            if (unit is RuntimeEnemy)
                return new BattleMeasurementSource(BattleMeasurementSourceKind.Enemy, unit.DataId, unit.EntityId?.Sequence);
            return default(BattleMeasurementSource);
        }
    }

    /// <summary>유닛 상태 전이의 종류 (IMP-063 EXEC-03 PM-F01).</summary>
    public enum BattleStateChangeKind
    {
        /// <summary>관측 시작 또는 새 개체 ID 발급. After = 현재 HP, NormalShieldAfter·EnemyPhaseShieldAfter = 현재 Shield.</summary>
        UnitObserved = 0,
        HpChanged = 1,
        /// <summary>상태 스택·기간 또는 Shield의 실제 변화. 사유는 <see cref="BattleStateChange.Reason"/>.</summary>
        StatusChanged = 2,
        TimedDefenseGained = 3,
        TimedDefenseExpired = 4,
        PermanentDefenseGained = 5,
        /// <summary>부활·전투 종료로 상태를 모두 지웠다. Before = 지우기 직전 HP가 아니라 Shield 합계다.</summary>
        StatusesCleared = 6
    }

    /// <summary>
    /// 유닛의 실제 상태 전이 1건 (IMP-063 EXEC-03 PM-F01). 피해 측정값과 다른 경로(HP·Shield·상태 저장소)에서 나오므로
    /// 피해 귀속의 독립 검산에 쓴다.
    /// </summary>
    public readonly struct BattleStateChange
    {
        public int Turn { get; }
        public BattleStateChangeKind Kind { get; }
        public int UnitSequence { get; }
        public string UnitDataId { get; }
        public bool UnitIsPlayer { get; }
        public bool UnitIsEnemy { get; }
        public StatusType? Status { get; }
        public int Before { get; }
        public int After { get; }
        public int NormalShieldAfter { get; }
        public int EnemyPhaseShieldAfter { get; }
        /// <summary>New·Stack·Refresh·Consume·Decay·Expire·Absorb·Promote·Remove·DefinitionCap 또는 DEF 효과 ID.</summary>
        public string Reason { get; }
        public BattleMeasurementSource Source { get; }
        /// <summary>같은 증가에 다른 원천이 더한 몫 (RD17-N06의 Poison +1). 없으면 0.</summary>
        public int BonusAmount { get; }
        public BattleMeasurementSource BonusSource { get; }

        public BattleStateChange(
            int turn, BattleStateChangeKind kind, int unitSequence, string unitDataId, bool unitIsPlayer, bool unitIsEnemy,
            StatusType? status, int before, int after, int normalShieldAfter, int enemyPhaseShieldAfter, string reason,
            BattleMeasurementSource source, int bonusAmount = 0, BattleMeasurementSource bonusSource = default(BattleMeasurementSource))
        {
            Turn = turn;
            Kind = kind;
            UnitSequence = unitSequence;
            UnitDataId = unitDataId ?? string.Empty;
            UnitIsPlayer = unitIsPlayer;
            UnitIsEnemy = unitIsEnemy;
            Status = status;
            Before = before;
            After = after;
            NormalShieldAfter = normalShieldAfter;
            EnemyPhaseShieldAfter = enemyPhaseShieldAfter;
            Reason = reason ?? string.Empty;
            Source = source;
            BonusAmount = bonusAmount;
            BonusSource = bonusSource;
        }
    }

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
        /// <summary>피해를 낸 개체·맞은 개체의 전장 개체 순번. 개체가 없는 피해(함정·스킬)는 null.</summary>
        public int? SourceEntitySequence { get; }
        public int? TargetEntitySequence { get; }
        /// <summary>피해를 만든 원천 (IMP-063 EXEC-03 PM-F01).</summary>
        public BattleMeasurementSource EffectSource { get; }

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
            int calculatedDamage,
            int? sourceEntitySequence = null,
            int? targetEntitySequence = null,
            BattleMeasurementSource effectSource = default(BattleMeasurementSource))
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
            SourceEntitySequence = sourceEntitySequence;
            TargetEntitySequence = targetEntitySequence;
            EffectSource = effectSource;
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
        public int? TargetEntitySequence { get; }
        public BattleMeasurementSource EffectSource { get; }

        public BattleHealMeasurement(int turn, TeamType targetTeam, bool targetIsPlayer, int actualHeal, int overflow, string sourceLabel,
            int? targetEntitySequence = null, BattleMeasurementSource effectSource = default(BattleMeasurementSource))
        {
            Turn = turn;
            TargetTeam = targetTeam;
            TargetIsPlayer = targetIsPlayer;
            ActualHeal = actualHeal;
            Overflow = overflow;
            SourceLabel = sourceLabel ?? string.Empty;
            TargetEntitySequence = targetEntitySequence;
            EffectSource = effectSource;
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
        /// <summary>
        /// Core가 유물의 조건·한도·대상·적용 가능성을 모두 확인하고 효과를 넣기 직전 (IMP-063 EXEC-06 PM-R02).
        /// 관측자가 사건으로 다시 추정하지 않도록 판정한 곳에서 알린다. 실제 발동은 <see cref="OnRelicTriggered"/>가 따로 알린다.
        /// </summary>
        void OnRelicOpportunity(string relicId, int turn);
        /// <summary>유닛 HP·Shield·상태·DEF의 실제 전이 (IMP-063 EXEC-03 PM-F01).</summary>
        void OnStateChanged(in BattleStateChange change);
        /// <summary>전투 사건이 기록된 시점의 라운드. 사건 기록에는 라운드 칸이 없다 (IMP-063 EXEC-03 PM-F04).</summary>
        void OnEventRecorded(BattleEventRecord record, int turn);
        void OnEnemyActionCancelled(string enemyId, int expectedDamage, string reason, int turn);
    }
}
